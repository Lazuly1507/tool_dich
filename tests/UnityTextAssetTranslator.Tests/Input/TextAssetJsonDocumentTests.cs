using System.Text.Json.Nodes;
using UnityTextAssetTranslator.Input;

namespace UnityTextAssetTranslator.Tests.Input;

public sealed class TextAssetJsonDocumentTests
{
    [Fact]
    public void WithScript_ChangesOnlyMScriptAndRetainsOtherJsonValues()
    {
        const string source = """{"m_Name":"EN_UI","m_Script":"old","other":{"enabled":true,"ids":[1,2]},"array":["a","b"]}""";
        var document = TextAssetJsonDocument.Parse(source);

        var updatedJson = JsonNode.Parse(document.WithScript("new"))!.AsObject();

        Assert.Equal("EN_UI", document.Name);
        Assert.Equal("new", updatedJson["m_Script"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"enabled":true,"ids":[1,2]}"""), updatedJson["other"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""["a","b"]"""), updatedJson["array"]));
    }

    [Theory]
    [InlineData("""{"m_Script":"value"}""")]
    [InlineData("""{"m_Name":"sheet"}""")]
    [InlineData("""[]""")]
    public void Parse_RejectsMissingOrInvalidRequiredFields(string json)
    {
        Assert.Throws<TextAssetJsonException>(() => TextAssetJsonDocument.Parse(json));
    }
}
