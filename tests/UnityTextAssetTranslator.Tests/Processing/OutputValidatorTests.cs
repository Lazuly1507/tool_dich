using System.Xml.Linq;
using UnityTextAssetTranslator.Input;
using UnityTextAssetTranslator.Processing;
using UnityTextAssetTranslator.Xml;

namespace UnityTextAssetTranslator.Tests.Processing;

public sealed class OutputValidatorTests
{
    [Fact]
    public void Verify_AcceptsSameEntryCountAndOrderedIdentity()
    {
        var sourceJson = TextAssetJsonDocument.Parse("""{"m_Name":"EN_UI","m_Script":"source"}""");
        var outputJson = TextAssetJsonDocument.Parse("""{"m_Name":"EN_UI","m_Script":"output"}""");
        var sourceXml = XDocument.Parse("<root><entry id=\"1\">Source</entry><entry key=\"2\">More</entry></root>");
        var outputXml = XDocument.Parse("<root><entry id=\"1\">Translated</entry><entry key=\"2\">More</entry></root>");

        OutputValidator.Verify(sourceJson, outputJson, sourceXml, outputXml, "//entry");
    }

    [Fact]
    public void Verify_RejectsChangedEntryCountOrKeyIdSequence()
    {
        var sourceJson = TextAssetJsonDocument.Parse("""{"m_Name":"EN_UI","m_Script":"source"}""");
        var matchingJson = TextAssetJsonDocument.Parse("""{"m_Name":"EN_UI","m_Script":"output"}""");
        var wrongSheetJson = TextAssetJsonDocument.Parse("""{"m_Name":"OTHER","m_Script":"output"}""");
        var sourceXml = XDocument.Parse("<root><entry id=\"1\">Source</entry><entry key=\"2\">More</entry></root>");
        var missingXml = XDocument.Parse("<root><entry id=\"1\">Translated</entry></root>");
        var wrongIdentityXml = XDocument.Parse("<root><entry id=\"1\">Translated</entry><entry key=\"3\">More</entry></root>");

        Assert.Throws<OutputValidationException>(() =>
            OutputValidator.Verify(sourceJson, wrongSheetJson, sourceXml, sourceXml, "//entry"));
        Assert.Throws<OutputValidationException>(() =>
            OutputValidator.Verify(sourceJson, matchingJson, sourceXml, missingXml, "//entry"));
        Assert.Throws<OutputValidationException>(() =>
            OutputValidator.Verify(sourceJson, matchingJson, sourceXml, wrongIdentityXml, "//entry"));
    }

    [Fact]
    public void Verify_RejectsChangedOrReorderedEntryNames()
    {
        var sourceJson = TextAssetJsonDocument.Parse("""{"m_Name":"EN_UI","m_Script":"source"}""");
        var outputJson = TextAssetJsonDocument.Parse("""{"m_Name":"EN_UI","m_Script":"output"}""");
        var sourceXml = XDocument.Parse(
            "<root><entry name=\"first\">One</entry><entry name=\"second\">Two</entry></root>");
        var changedNameXml = XDocument.Parse(
            "<root><entry name=\"changed\">One</entry><entry name=\"second\">Two</entry></root>");
        var reorderedNamesXml = XDocument.Parse(
            "<root><entry name=\"second\">One</entry><entry name=\"first\">Two</entry></root>");

        Assert.Throws<OutputValidationException>(() =>
            OutputValidator.Verify(sourceJson, outputJson, sourceXml, changedNameXml, "//entry"));
        Assert.Throws<OutputValidationException>(() =>
            OutputValidator.Verify(sourceJson, outputJson, sourceXml, reorderedNamesXml, "//entry"));
    }
}
