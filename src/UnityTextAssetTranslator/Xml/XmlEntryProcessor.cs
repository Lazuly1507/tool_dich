using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;

namespace UnityTextAssetTranslator.Xml;

public static class XmlEntryProcessor
{
    public const string DefaultEntryXPath = "//entry";

    public static IReadOnlyList<XmlEntry> Select(XDocument document, string entryXPath)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(entryXPath);

        List<XElement> elements;
        try
        {
            elements = document.XPathSelectElements(entryXPath).ToList();
        }
        catch (XPathException exception)
        {
            throw new XmlEntrySelectionException("Entry XPath is invalid.", exception);
        }
        catch (ArgumentException exception)
        {
            throw new XmlEntrySelectionException("Entry XPath is invalid.", exception);
        }

        if (elements.Any(element => elements.Any(other =>
                !ReferenceEquals(element, other) && element.Ancestors().Contains(other))))
        {
            throw new XmlEntrySelectionException("Entry XPath selected overlapping nested entries.");
        }

        return elements
            .Select((element, index) => new XmlEntry(index + 1, element, GetIdentity(element)))
            .ToArray();
    }

    public static IReadOnlyList<XmlEntryIdentity> GetIdentity(XElement entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.DescendantsAndSelf()
            .SelectMany(element => element.Attributes()
                .Where(attribute => attribute.Name.LocalName.Equals("key", StringComparison.OrdinalIgnoreCase) ||
                                    attribute.Name.LocalName.Equals("id", StringComparison.OrdinalIgnoreCase))
                .Select(attribute => new XmlEntryIdentity(
                    element.Name.ToString(),
                    attribute.Name.ToString(),
                    attribute.Value)))
            .ToArray();
    }

    public static void Apply(XElement entry, string restoredInnerXml)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(restoredInnerXml);

        XElement wrapper;
        try
        {
            wrapper = ProtectedContent.ParseInnerXml(entry, restoredInnerXml);
        }
        catch (XmlException exception)
        {
            throw new ProtectedContentException("Translated entry content is not valid XML.", exception);
        }

        entry.RemoveNodes();
        foreach (var node in wrapper.Nodes().ToArray())
        {
            node.Remove();
            entry.Add(node);
        }
    }
}
