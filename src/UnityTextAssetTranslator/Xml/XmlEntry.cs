using System.Xml.Linq;

namespace UnityTextAssetTranslator.Xml;

public sealed record XmlEntry(int Index, XElement Element, IReadOnlyList<XmlEntryIdentity> Identity);

public sealed record XmlEntryIdentity(string ElementName, string AttributeName, string Value);
