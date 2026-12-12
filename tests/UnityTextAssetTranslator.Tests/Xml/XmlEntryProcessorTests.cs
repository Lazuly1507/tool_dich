using System.Xml.Linq;
using UnityTextAssetTranslator.Xml;

namespace UnityTextAssetTranslator.Tests.Xml;

public sealed class XmlEntryProcessorTests
{
    [Fact]
    public void Select_UsesConfiguredXPathAndPreservesOrderedKeyIdentity()
    {
        var document = XDocument.Parse(
            """<root xmlns="urn:strings"><entry id="first">One</entry><entry key="second">Two</entry></root>""");

        var entries = XmlEntryProcessor.Select(document, "//*[local-name()='entry']");

        Assert.Equal(2, entries.Count);
        Assert.Equal(new[] { "first", "second" }, entries.SelectMany(entry => entry.Identity).Select(item => item.Value));
        Assert.Equal(new[] { "One", "Two" }, entries.Select(entry => entry.Element.Value));
    }

    [Fact]
    public void Select_RejectsInvalidXPathAndDefaultSelectorOnlyFindsEntryElements()
    {
        var document = XDocument.Parse("<root><entry>Text</entry><string>Metadata</string></root>");

        Assert.Single(XmlEntryProcessor.Select(document, XmlEntryProcessor.DefaultEntryXPath));
        Assert.Throws<XmlEntrySelectionException>(() => XmlEntryProcessor.Select(document, "["));
    }

    [Fact]
    public void ProtectedContent_RestoresTagsPlaceholdersEntitiesAndWhitespaceExactly()
    {
        var document = XDocument.Parse(
            """<root><entry id="ui">Hello {0} <b color="red">brave</b> &amp; world %s&#xA;</entry></root>""",
            LoadOptions.PreserveWhitespace);
        var entry = XmlEntryProcessor.Select(document, "//entry").Single();
        var protectedContent = ProtectedContent.Prepare(entry.Element);

        Assert.Contains("Hello", protectedContent.ProtectedText, StringComparison.Ordinal);
        Assert.Contains("brave", protectedContent.ProtectedText, StringComparison.Ordinal);
        Assert.DoesNotContain("<b", protectedContent.ProtectedText, StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", protectedContent.ProtectedText, StringComparison.Ordinal);
        Assert.DoesNotContain("%s", protectedContent.ProtectedText, StringComparison.Ordinal);

        var translated = protectedContent.ProtectedText.Replace("Hello", "Hola", StringComparison.Ordinal)
            .Replace("brave", "valiente", StringComparison.Ordinal)
            .Replace("world", "mundo", StringComparison.Ordinal);
        var restored = ProtectedContent.Restore(translated, protectedContent);
        XmlEntryProcessor.Apply(entry.Element, restored);

        var updatedEntry = document.Descendants("entry").Single();
        Assert.Equal(new[] { "id:ui" }, XmlEntryProcessor.GetIdentity(updatedEntry).Select(item => $"{item.AttributeName}:{item.Value}"));
        Assert.Equal("red", updatedEntry.Element("b")!.Attribute("color")!.Value);
        Assert.Contains("{0}", updatedEntry.Value, StringComparison.Ordinal);
        Assert.Contains("%s", updatedEntry.Value, StringComparison.Ordinal);
        Assert.Contains("Hola", updatedEntry.Value, StringComparison.Ordinal);
        Assert.Contains("valiente", updatedEntry.Value, StringComparison.Ordinal);
        Assert.Contains("mundo", updatedEntry.Value, StringComparison.Ordinal);
        Assert.EndsWith("\n", updatedEntry.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void ProtectedContent_RetainsTermsCaseInsensitivelyIncludingSupportedPluralForms()
    {
        var entry = XElement.Parse("<entry>Pinmaster pinmaster PINMASTER pinmasters; party parties; box boxes; dish dishes; hero heroes.</entry>");
        var terms = new[] { "pinmaster", "party", "box", "dish", "hero" };

        var prepared = ProtectedContent.Prepare(entry, terms);

        Assert.Equal(12, prepared.Tokens.Count(token => token.Kind == ProtectedTokenKind.RetainedTerm));
        Assert.DoesNotContain("Pinmaster", prepared.ProtectedText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("parties", prepared.ProtectedText, StringComparison.OrdinalIgnoreCase);

        var restored = ProtectedContent.Restore(prepared.ProtectedText, prepared);
        XmlEntryProcessor.Apply(entry, restored);

        Assert.Equal("Pinmaster pinmaster PINMASTER pinmasters; party parties; box boxes; dish dishes; hero heroes.", entry.Value);

        var overlappingTerms = ProtectedContent.Prepare(
            XElement.Parse("<entry>pin master</entry>"),
            new[] { "pin", "pin master" });
        Assert.Equal("pin master", Assert.Single(overlappingTerms.Tokens).Original);
    }

    [Fact]
    public void ProtectedContent_RetainedTermsRespectWordBoundariesAndPreserveXmlTokens()
    {
        var entry = XElement.Parse(
            "<entry>spindle pin {0} &amp; <b>PIN</b><![CDATA[Pin\npin]]></entry>",
            LoadOptions.PreserveWhitespace);
        var prepared = ProtectedContent.Prepare(entry, new[] { "pin" });

        Assert.Contains("spindle", prepared.ProtectedText, StringComparison.Ordinal);
        Assert.Equal(4, prepared.Tokens.Count(token => token.Kind == ProtectedTokenKind.RetainedTerm));
        Assert.Contains(prepared.Tokens, token => token.Kind == ProtectedTokenKind.Placeholder);
        Assert.Contains(prepared.Tokens, token => token.Kind == ProtectedTokenKind.Entity);
        Assert.Contains(prepared.Tokens, token => token.Kind == ProtectedTokenKind.Markup);
        Assert.Contains(prepared.Tokens, token => token.Kind == ProtectedTokenKind.CDataStart);
        Assert.Contains(prepared.Tokens, token => token.Kind == ProtectedTokenKind.CDataEnd);
        Assert.Contains(prepared.Tokens, token => token.Kind == ProtectedTokenKind.Control);

        var restored = ProtectedContent.Restore(prepared.ProtectedText, prepared);
        XmlEntryProcessor.Apply(entry, restored);

        Assert.Equal("spindle pin {0} & PINPin\npin", entry.Value);
        Assert.Equal("b", Assert.Single(entry.Elements()).Name.LocalName);
    }

    [Fact]
    public void ProtectedContent_RejectsMissingDuplicatedOrReorderedTokens()
    {
        var entry = XElement.Parse("<entry>First {0}<b>bold</b> last</entry>");
        var protectedContent = ProtectedContent.Prepare(entry);
        var firstMarker = protectedContent.Tokens[0].Marker;

        Assert.Throws<ProtectedContentException>(() =>
            ProtectedContent.Restore(protectedContent.ProtectedText.Replace(firstMarker, string.Empty, StringComparison.Ordinal), protectedContent));
        Assert.Throws<ProtectedContentException>(() =>
            ProtectedContent.Restore(protectedContent.ProtectedText + firstMarker, protectedContent));

        var reversed = string.Concat(protectedContent.Tokens.Reverse().Select(token => token.Marker));
        Assert.Throws<ProtectedContentException>(() => ProtectedContent.Restore(reversed, protectedContent));
    }

    [Fact]
    public void ProtectedContent_SkipsEntriesContainingOnlyPlaceholdersAndControls()
    {
        var entry = XElement.Parse("<entry>{0}\n%s</entry>");

        var prepared = ProtectedContent.Prepare(entry);

        Assert.False(prepared.HasTranslatableText);
    }

    [Fact]
    public void ProtectedContent_TranslatesEscapedMarkupTextWithoutCreatingMarkup()
    {
        var entry = XElement.Parse("<entry>&lt;color=#fff&gt;Welcome&lt;/color&gt;</entry>");
        var prepared = ProtectedContent.Prepare(entry);

        Assert.Contains("Welcome", prepared.ProtectedText, StringComparison.Ordinal);
        Assert.DoesNotContain("color", prepared.ProtectedText, StringComparison.Ordinal);
        var restored = ProtectedContent.Restore(
            prepared.ProtectedText.Replace("Welcome", "Bienvenido", StringComparison.Ordinal),
            prepared);
        XmlEntryProcessor.Apply(entry, restored);

        Assert.Empty(entry.Elements());
        Assert.Equal("<color=#fff>Bienvenido</color>", entry.Value);
        Assert.Contains("&lt;color=#fff&gt;", entry.ToString(SaveOptions.DisableFormatting), StringComparison.Ordinal);
    }

    [Fact]
    public void ProtectedContent_PreservesMarkupUsingNamespacePrefixDeclaredOnAncestor()
    {
        var document = XDocument.Parse(
            """<root xmlns:p="urn:ui"><entry><p:emphasis>Hello</p:emphasis> world</entry></root>""");
        var entry = XmlEntryProcessor.Select(document, "//*[local-name()='entry']").Single().Element;
        var prepared = ProtectedContent.Prepare(entry);

        var restored = ProtectedContent.Restore(
            prepared.ProtectedText.Replace("Hello", "Hola", StringComparison.Ordinal),
            prepared);
        XmlEntryProcessor.Apply(entry, restored);

        var emphasis = Assert.Single(entry.Elements());
        Assert.Equal(XName.Get("emphasis", "urn:ui"), emphasis.Name);
        Assert.Equal("Hola world", entry.Value);
    }

    [Fact]
    public void Apply_ResolvesInheritedNamespacePrefixesInRestoredMarkup()
    {
        var document = XDocument.Parse("""<root xmlns:p="urn:ui"><entry>Original</entry></root>""");
        var entry = document.Root!.Element("entry")!;

        XmlEntryProcessor.Apply(entry, "<p:emphasis>Hola</p:emphasis>");

        Assert.Equal(XName.Get("emphasis", "urn:ui"), Assert.Single(entry.Elements()).Name);
        Assert.Equal("Hola", entry.Value);
    }

    [Fact]
    public void ProtectedContent_TranslatesCDataTextAndRetainsCDataWrapper()
    {
        var entry = XElement.Parse("<entry><![CDATA[Hello {0}]]></entry>");
        var prepared = ProtectedContent.Prepare(entry);
        var translated = prepared.ProtectedText.Replace("Hello", "Hola", StringComparison.Ordinal);

        XmlEntryProcessor.Apply(entry, ProtectedContent.Restore(translated, prepared));

        var cdata = Assert.IsType<XCData>(Assert.Single(entry.Nodes()));
        Assert.Equal("Hola {0}", cdata.Value);
    }

    [Fact]
    public void ProtectedContent_UsesStableMarkersForCacheableText()
    {
        var entry = XElement.Parse("<entry>Text {0}</entry>");

        var first = ProtectedContent.Prepare(entry);
        var second = ProtectedContent.Prepare(entry);

        Assert.Equal(first.ProtectedText, second.ProtectedText);
        Assert.Equal(first.Tokens.Select(token => token.Marker), second.Tokens.Select(token => token.Marker));
    }

    [Fact]
    public void Apply_EscapesProviderMarkupAsTextRatherThanAddingXmlElements()
    {
        var entry = XElement.Parse("<entry>Text</entry>");
        var prepared = ProtectedContent.Prepare(entry);

        var restored = ProtectedContent.Restore("<unsafe>text</unsafe>", prepared);
        XmlEntryProcessor.Apply(entry, restored);

        Assert.Empty(entry.Elements());
        Assert.Equal("<unsafe>text</unsafe>", entry.Value);
    }
}
