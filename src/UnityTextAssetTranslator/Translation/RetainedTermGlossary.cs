using System.Collections.Frozen;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace UnityTextAssetTranslator.Translation;

public sealed record ReferenceSheet(string Name, XDocument Document);

public sealed record GlossaryBuildResult(
    IReadOnlySet<string> Terms,
    int MatchedSheetCount,
    int MatchedEntryCount,
    int MissingSheetCount,
    int MissingEntryCount);

public sealed class RetainedTermGlossaryException : InvalidOperationException
{
    public RetainedTermGlossaryException(string message) : base(message)
    {
    }
}

public static class RetainedTermGlossary
{
    private static readonly Regex EnglishWordPattern = new("[A-Za-z]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static GlossaryBuildResult Create(
        IReadOnlyCollection<ReferenceSheet> sourceSheets,
        IReadOnlyCollection<ReferenceSheet> translatedSheets)
    {
        var sourceByName = IndexSheets(sourceSheets);
        var translatedByName = IndexSheets(translatedSheets);
        var matchedSheetCount = 0;
        var matchedEntryCount = 0;
        var missingEntryCount = 0;
        var terms = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (sheetName, sourceSheet) in sourceByName)
        {
            if (!translatedByName.TryGetValue(sheetName, out var translatedSheet))
            {
                continue;
            }

            matchedSheetCount++;
            var sourceEntries = IndexEntries(sourceSheet.Document);
            var translatedEntries = IndexEntries(translatedSheet.Document);
            var alignedNames = sourceEntries.Keys.Intersect(translatedEntries.Keys, StringComparer.Ordinal).ToArray();
            matchedEntryCount += alignedNames.Length;
            missingEntryCount += sourceEntries.Keys.Except(translatedEntries.Keys, StringComparer.Ordinal).Count();
            missingEntryCount += translatedEntries.Keys.Except(sourceEntries.Keys, StringComparer.Ordinal).Count();

            foreach (var entryName in alignedNames)
            {
                AddRetainedTerms(sourceEntries[entryName].Value, translatedEntries[entryName].Value, terms);
            }
        }

        var missingSheetCount = sourceByName.Keys.Except(translatedByName.Keys, StringComparer.OrdinalIgnoreCase).Count()
            + translatedByName.Keys.Except(sourceByName.Keys, StringComparer.OrdinalIgnoreCase).Count();

        return new GlossaryBuildResult(
            terms.ToFrozenSet(StringComparer.Ordinal),
            matchedSheetCount,
            matchedEntryCount,
            missingSheetCount,
            missingEntryCount);
    }

    private static Dictionary<string, ReferenceSheet> IndexSheets(IReadOnlyCollection<ReferenceSheet> sheets)
    {
        if (sheets is null)
        {
            throw new RetainedTermGlossaryException("Reference sheet collections cannot be null.");
        }

        var indexed = new Dictionary<string, ReferenceSheet>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in sheets)
        {
            if (sheet is null || string.IsNullOrWhiteSpace(sheet.Name) || sheet.Document is null)
            {
                throw new RetainedTermGlossaryException("Reference sheets must have a name and XML document.");
            }

            if (!indexed.TryAdd(sheet.Name, sheet))
            {
                throw new RetainedTermGlossaryException("Duplicate reference sheet names were found.");
            }
        }

        return indexed;
    }

    private static Dictionary<string, XElement> IndexEntries(XDocument document)
    {
        var indexed = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var entry in document.Descendants(XName.Get("entry")))
        {
            var name = (string?)entry.Attribute(XName.Get("name"));
            if (string.IsNullOrWhiteSpace(name) || !indexed.TryAdd(name, entry))
            {
                throw new RetainedTermGlossaryException("Reference entries must have unique, non-empty unnamespaced names.");
            }
        }

        return indexed;
    }

    private static void AddRetainedTerms(string sourceText, string translatedText, ISet<string> terms)
    {
        var sourceWordsByForm = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (Match sourceMatch in EnglishWordPattern.Matches(sourceText))
        {
            if (!IsWholeWordMatch(sourceText, sourceMatch))
            {
                continue;
            }

            var sourceWord = sourceMatch.Value.ToLowerInvariant();
            foreach (var form in GetWordForms(sourceWord))
            {
                if (!sourceWordsByForm.TryGetValue(form, out var words))
                {
                    words = new HashSet<string>(StringComparer.Ordinal);
                    sourceWordsByForm.Add(form, words);
                }

                words.Add(sourceWord);
            }
        }

        foreach (Match translatedMatch in EnglishWordPattern.Matches(translatedText))
        {
            if (!IsWholeWordMatch(translatedText, translatedMatch))
            {
                continue;
            }

            var translatedWord = translatedMatch.Value.ToLowerInvariant();
            var matchingSourceWords = GetWordForms(translatedWord)
                .Where(sourceWordsByForm.ContainsKey)
                .SelectMany(form => sourceWordsByForm[form])
                .Distinct(StringComparer.Ordinal);

            foreach (var sourceWord in matchingSourceWords)
            {
                var canonicalTerm = GetCanonicalCandidates(sourceWord)
                    .Intersect(GetCanonicalCandidates(translatedWord), StringComparer.Ordinal)
                    .FirstOrDefault();
                if (canonicalTerm is not null)
                {
                    terms.Add(canonicalTerm);
                }
            }
        }
    }

    private static bool IsWholeWordMatch(string text, Match match) =>
        (match.Index == 0 || !IsTermWordCharacterBefore(text, match.Index)) &&
        (match.Index + match.Length == text.Length || !IsTermWordCharacterAt(text, match.Index + match.Length));

    private static bool IsTermWordCharacterBefore(string text, int index)
    {
        var precedingIndex = index - 1;
        if (char.IsLowSurrogate(text[precedingIndex]) &&
            precedingIndex > 0 &&
            char.IsHighSurrogate(text[precedingIndex - 1]))
        {
            precedingIndex--;
        }

        return IsTermWordCharacterAt(text, precedingIndex);
    }

    private static bool IsTermWordCharacterAt(string text, int index) =>
        Rune.TryGetRuneAt(text, index, out var rune) &&
        (Rune.IsLetterOrDigit(rune) || rune.Value == '_');

    private static IReadOnlySet<string> GetWordForms(string word)
    {
        var forms = new HashSet<string>(StringComparer.Ordinal) { word };
        var canonicalTerms = GetCanonicalCandidates(word);
        forms.UnionWith(canonicalTerms);
        foreach (var canonicalTerm in canonicalTerms)
        {
            forms.UnionWith(GetRegularPluralForms(canonicalTerm));
        }

        return forms;
    }

    /// <summary>
    /// Supports consonant+y to ies, endings s/x/z/ch/sh to es, and s as the default.
    /// Words ending in o additionally accept es. Irregular plurals (such as wolf/wolves)
    /// and other spelling changes are intentionally not inferred.
    /// </summary>
    private static IEnumerable<string> GetRegularPluralForms(string singular)
    {
        if (singular.Length == 0)
        {
            yield break;
        }

        if (singular.Length > 1 && singular[^1] == 'y' && IsConsonant(singular[^2]))
        {
            yield return string.Concat(singular.AsSpan(0, singular.Length - 1), "ies");
            yield break;
        }

        if (singular.EndsWith("s", StringComparison.Ordinal) ||
            singular.EndsWith("x", StringComparison.Ordinal) ||
            singular.EndsWith("z", StringComparison.Ordinal) ||
            singular.EndsWith("ch", StringComparison.Ordinal) ||
            singular.EndsWith("sh", StringComparison.Ordinal))
        {
            yield return string.Concat(singular, "es");
            yield break;
        }

        yield return string.Concat(singular, "s");
        if (singular.EndsWith("o", StringComparison.Ordinal))
        {
            yield return string.Concat(singular, "es");
        }
    }

    private static IReadOnlyList<string> GetCanonicalCandidates(string word)
    {
        var lower = word.ToLowerInvariant();
        var candidates = new List<string> { NormalizeTerm(lower) };

        if (lower.Length > 3 && lower.EndsWith("es", StringComparison.Ordinal))
        {
            var stem = lower[..^2];
            if (stem.EndsWith("s", StringComparison.Ordinal) ||
                stem.EndsWith("x", StringComparison.Ordinal) ||
                stem.EndsWith("z", StringComparison.Ordinal) ||
                stem.EndsWith("ch", StringComparison.Ordinal) ||
                stem.EndsWith("sh", StringComparison.Ordinal) ||
                stem.EndsWith("o", StringComparison.Ordinal))
            {
                candidates.Add(stem);
            }
        }

        return candidates.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static string NormalizeTerm(string word)
    {
        var lower = word.ToLowerInvariant();
        if (lower.Length > 3 && lower.EndsWith("ies", StringComparison.Ordinal) && IsConsonant(lower[^4]))
        {
            return string.Concat(lower.AsSpan(0, lower.Length - 3), "y");
        }

        if (lower.Length > 3 && lower.EndsWith("es", StringComparison.Ordinal))
        {
            var singularCandidate = lower[..^2];
            if (singularCandidate.EndsWith("ss", StringComparison.Ordinal) ||
                singularCandidate.EndsWith("x", StringComparison.Ordinal) ||
                singularCandidate.EndsWith("z", StringComparison.Ordinal) ||
                singularCandidate.EndsWith("ch", StringComparison.Ordinal) ||
                singularCandidate.EndsWith("sh", StringComparison.Ordinal) ||
                singularCandidate.EndsWith("us", StringComparison.Ordinal) ||
                singularCandidate.EndsWith("o", StringComparison.Ordinal))
            {
                return singularCandidate;
            }
        }

        if (lower.Length > 2 && lower.EndsWith("s", StringComparison.Ordinal) &&
            !lower.EndsWith("ss", StringComparison.Ordinal) &&
            !lower.EndsWith("us", StringComparison.Ordinal) &&
            !lower.EndsWith("is", StringComparison.Ordinal) &&
            !lower.EndsWith("as", StringComparison.Ordinal) &&
            lower is not ("news" or "lens"))
        {
            return lower[..^1];
        }

        return lower;
    }

    private static bool IsConsonant(char character) =>
        character is >= 'a' and <= 'z' && character is not ('a' or 'e' or 'i' or 'o' or 'u');
}
