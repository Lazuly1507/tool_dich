using System.Xml.Linq;
using UnityTextAssetTranslator.Xml;

namespace UnityTextAssetTranslator.Processing;

public sealed record TranslationUpdateEntry(
    XmlEntry CurrentEntry,
    string? ReusableInnerXml,
    bool ReuseTranslation);

public sealed record TranslationUpdatePlan(
    IReadOnlyList<TranslationUpdateEntry> Entries,
    int ReusedCount,
    int RemovedCount);

public sealed class TranslationUpdateException : InvalidOperationException
{
    public TranslationUpdateException(string message) : base(message)
    {
    }
}

public static class TranslationUpdatePlanner
{
    public static TranslationUpdatePlan Create(
        XDocument currentSource,
        XDocument oldSource,
        XDocument oldTranslated,
        string entryXPath,
        IReadOnlyCollection<string>? retainedTerms = null)
    {
        ArgumentNullException.ThrowIfNull(currentSource);
        ArgumentNullException.ThrowIfNull(oldSource);
        ArgumentNullException.ThrowIfNull(oldTranslated);

        var selectedCurrentEntries = XmlEntryProcessor.Select(currentSource, entryXPath);
        var currentEntries = IndexEntries(selectedCurrentEntries);
        var oldSourceEntries = IndexEntries(XmlEntryProcessor.Select(oldSource, entryXPath));
        var oldTranslatedEntries = IndexEntries(XmlEntryProcessor.Select(oldTranslated, entryXPath));
        var plannedEntries = new List<TranslationUpdateEntry>(selectedCurrentEntries.Count);
        var reusedCount = 0;

        foreach (var currentEntry in selectedCurrentEntries)
        {
            var name = GetEntryName(currentEntry.Element);
            oldSourceEntries.TryGetValue(name, out var previousSource);
            oldTranslatedEntries.TryGetValue(name, out var previousTranslation);
            var sourceMatches = previousSource is not null &&
                previousTranslation is not null &&
                InnerXmlEquals(currentEntry.Element, previousSource.Element);
            var reuseTranslation = false;
            string? reusableInnerXml = null;
            if (sourceMatches)
            {
                if (TryRestorePreviousTranslation(
                        currentEntry.Element,
                        previousTranslation!.Element,
                        retainedTerms ?? Array.Empty<string>(),
                        out var restoredInnerXml))
                {
                    reusableInnerXml = restoredInnerXml;
                    reuseTranslation = true;
                }
            }

            if (reuseTranslation)
            {
                reusedCount++;
            }

            plannedEntries.Add(new TranslationUpdateEntry(
                currentEntry,
                reusableInnerXml,
                reuseTranslation));
        }

        var removedCount = oldSourceEntries.Keys.Except(currentEntries.Keys, StringComparer.Ordinal).Count();
        return new TranslationUpdatePlan(plannedEntries, reusedCount, removedCount);
    }

    private static Dictionary<string, XmlEntry> IndexEntries(IReadOnlyList<XmlEntry> entries)
    {
        var indexed = new Dictionary<string, XmlEntry>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var name = GetEntryName(entry.Element);
            if (string.IsNullOrWhiteSpace(name) || !indexed.TryAdd(name, entry))
            {
                throw new TranslationUpdateException(
                    "Update entries must have unique, non-empty unnamespaced names.");
            }
        }

        return indexed;
    }

    private static string GetEntryName(XElement entry) =>
        (string?)entry.Attribute(XName.Get("name")) ?? string.Empty;

    private static bool InnerXmlEquals(XElement left, XElement right)
    {
        var leftNodes = left.Nodes().ToArray();
        var rightNodes = right.Nodes().ToArray();
        return leftNodes.Length == rightNodes.Length &&
            leftNodes.Zip(rightNodes).All(pair => XNode.DeepEquals(pair.First, pair.Second));
    }

    private static bool TryRestorePreviousTranslation(
        XElement currentSource,
        XElement previousTranslation,
        IReadOnlyCollection<string> retainedTerms,
        out string restoredInnerXml)
    {
        restoredInnerXml = string.Empty;
        try
        {
            var protectedSource = ProtectedContent.Prepare(currentSource, retainedTerms);
            var protectedTranslation = ProtectedContent.Prepare(previousTranslation, retainedTerms);
            var alignedText = protectedTranslation.ProtectedText;
            var sourceTokenIndex = 0;
            foreach (var translatedToken in protectedTranslation.Tokens)
            {
                if (translatedToken.Kind == ProtectedTokenKind.Control)
                {
                    if (sourceTokenIndex < protectedSource.Tokens.Count &&
                        protectedSource.Tokens[sourceTokenIndex].Kind == ProtectedTokenKind.Control &&
                        protectedSource.Tokens[sourceTokenIndex].Original.Equals(
                            translatedToken.Original,
                            StringComparison.Ordinal))
                    {
                        alignedText = alignedText.Replace(
                            translatedToken.Marker,
                            protectedSource.Tokens[sourceTokenIndex].Marker,
                            StringComparison.Ordinal);
                        sourceTokenIndex++;
                    }
                    else
                    {
                        alignedText = alignedText.Replace(
                            translatedToken.Marker,
                            translatedToken.Original,
                            StringComparison.Ordinal);
                    }

                    continue;
                }

                if (sourceTokenIndex >= protectedSource.Tokens.Count)
                {
                    return false;
                }

                var sourceToken = protectedSource.Tokens[sourceTokenIndex];
                if (sourceToken.Kind != translatedToken.Kind ||
                    !sourceToken.Original.Equals(translatedToken.Original, StringComparison.Ordinal))
                {
                    return false;
                }

                alignedText = alignedText.Replace(
                    translatedToken.Marker,
                    sourceToken.Marker,
                    StringComparison.Ordinal);
                sourceTokenIndex++;
            }

            if (sourceTokenIndex != protectedSource.Tokens.Count)
            {
                return false;
            }

            restoredInnerXml = ProtectedContent.Restore(alignedText, protectedSource);
            return true;
        }
        catch (ProtectedContentException)
        {
            return false;
        }
    }
}
