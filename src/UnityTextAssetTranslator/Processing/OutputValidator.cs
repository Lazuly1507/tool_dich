using System.Xml.Linq;
using UnityTextAssetTranslator.Input;
using UnityTextAssetTranslator.Xml;

namespace UnityTextAssetTranslator.Processing;

public static class OutputValidator
{
    public static void Verify(
        TextAssetJsonDocument sourceJson,
        TextAssetJsonDocument outputJson,
        XDocument sourceXml,
        XDocument outputXml,
        string entryXPath)
    {
        ArgumentNullException.ThrowIfNull(sourceJson);
        ArgumentNullException.ThrowIfNull(outputJson);
        ArgumentNullException.ThrowIfNull(sourceXml);
        ArgumentNullException.ThrowIfNull(outputXml);

        if (!sourceJson.Name.Equals(outputJson.Name, StringComparison.Ordinal))
        {
            throw new OutputValidationException("Output changed the TextAsset sheet name.");
        }

        IReadOnlyList<XmlEntry> sourceEntries;
        IReadOnlyList<XmlEntry> outputEntries;
        try
        {
            sourceEntries = XmlEntryProcessor.Select(sourceXml, entryXPath);
            outputEntries = XmlEntryProcessor.Select(outputXml, entryXPath);
        }
        catch (XmlEntrySelectionException exception)
        {
            throw new OutputValidationException("Output entry structure could not be verified.", exception);
        }

        if (sourceEntries.Count != outputEntries.Count)
        {
            throw new OutputValidationException("Output entry count differs from the source.");
        }

        for (var index = 0; index < sourceEntries.Count; index++)
        {
            var sourceName = (string?)sourceEntries[index].Element.Attribute(XName.Get("name"));
            var outputName = (string?)outputEntries[index].Element.Attribute(XName.Get("name"));
            if (!string.Equals(sourceName, outputName, StringComparison.Ordinal))
            {
                throw new OutputValidationException("Output entry name sequence differs from the source.");
            }

            if (!sourceEntries[index].Identity.SequenceEqual(outputEntries[index].Identity))
            {
                throw new OutputValidationException("Output entry key/ID sequence differs from the source.");
            }
        }
    }
}
