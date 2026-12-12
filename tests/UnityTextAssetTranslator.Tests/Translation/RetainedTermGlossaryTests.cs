using System.Xml.Linq;
using UnityTextAssetTranslator.Translation;

namespace UnityTextAssetTranslator.Tests.Translation;

public sealed class RetainedTermGlossaryTests
{
    [Fact]
    public void Create_MatchesSheetsIgnoringCaseAndEntriesByExactName()
    {
        var source = new[]
        {
            Sheet("Strings", "<entry name=\"shared\">Pinmaster shell leaf</entry><entry name=\"CaseSensitive\">needle</entry><entry name=\"source-only\">ghost</entry>"),
            Sheet("SourceOnlySheet", "<entry name=\"orphan\">phantom</entry>")
        };
        var translated = new[]
        {
            Sheet("STRINGS", "<entry name=\"shared\">pinmasters SHELL</entry><entry name=\"casesensitive\">needle</entry><entry name=\"translated-only\">unpaired</entry>"),
            Sheet("TranslatedOnlySheet", "<entry name=\"other\">specter</entry>")
        };

        var result = RetainedTermGlossary.Create(source, translated);

        Assert.Equal(new[] { "pinmaster", "shell" }, result.Terms.OrderBy(term => term, StringComparer.Ordinal));
        Assert.Equal(1, result.MatchedSheetCount);
        Assert.Equal(2, result.MissingSheetCount);
        Assert.Equal(1, result.MatchedEntryCount);
        Assert.Equal(4, result.MissingEntryCount);
    }

    [Fact]
    public void Create_RecognizesRegularPluralFormsAndOrdinaryWordsAsWholeWords()
    {
        var source = new[]
        {
            Sheet("Strings", "<entry name=\"one\">Pinmaster pinmaster berry class tomato shell gate</entry>")
        };
        var translated = new[]
        {
            Sheet("strings", "<entry name=\"one\">PINMASTERS BERRIES CLASSES TOMATOES shell shellfish gated</entry>")
        };

        var result = RetainedTermGlossary.Create(source, translated);

        Assert.Equal(new[] { "berry", "class", "pinmaster", "shell", "tomato" },
            result.Terms.OrderBy(term => term, StringComparer.Ordinal));
        Assert.DoesNotContain("gate", result.Terms);
    }

    [Theory]
    [InlineData("shell2")]
    [InlineData("_shell_")]
    [InlineData("2shell")]
    [InlineData("éShell")]
    [InlineData("shell界")]
    [InlineData("shell١")]
    [InlineData("١shell")]
    [InlineData("shell\U000104A0")]
    [InlineData("\U000104A0shell")]
    [InlineData("shell\U00010400")]
    [InlineData("\U00010400shell")]
    public void Create_DoesNotExtractTermsEmbeddedInIdentifiers(string text)
    {
        var source = new[] { Sheet("Strings", $"<entry name=\"one\">{text}</entry>") };
        var translated = new[] { Sheet("strings", $"<entry name=\"one\">{text}</entry>") };

        var result = RetainedTermGlossary.Create(source, translated);

        Assert.Empty(result.Terms);
    }

    [Fact]
    public void Create_ExtractsTermsThatAppearAsWholeWords()
    {
        var source = new[] { Sheet("Strings", "<entry name=\"one\">shell</entry>") };
        var translated = new[] { Sheet("strings", "<entry name=\"one\">SHELL</entry>") };

        var result = RetainedTermGlossary.Create(source, translated);

        Assert.Equal(new[] { "shell" }, result.Terms);
    }

    [Theory]
    [InlineData("shell", "shells", "shell")]
    [InlineData("berry", "berries", "berry")]
    [InlineData("class", "classes", "class")]
    [InlineData("box", "boxes", "box")]
    [InlineData("buzz", "buzzes", "buzz")]
    [InlineData("match", "matches", "match")]
    [InlineData("brush", "brushes", "brush")]
    [InlineData("tomato", "tomatoes", "tomato")]
    [InlineData("berries", "berry", "berry")]
    [InlineData("classes", "class", "class")]
    [InlineData("tomatoes", "tomato", "tomato")]
    public void Create_NormalizesDocumentedRegularPluralForms(string sourceWord, string translatedWord, string expectedTerm)
    {
        var source = new[] { Sheet("Strings", $"<entry name=\"one\">{sourceWord}</entry>") };
        var translated = new[] { Sheet("strings", $"<entry name=\"one\">{translatedWord}</entry>") };

        var result = RetainedTermGlossary.Create(source, translated);

        Assert.Equal(new[] { expectedTerm }, result.Terms);
    }

    [Theory]
    [InlineData("gas", "gas", "gas")]
    [InlineData("news", "news", "news")]
    [InlineData("lens", "lens", "lens")]
    [InlineData("this", "this", "this")]
    [InlineData("bus", "bus", "bus")]
    [InlineData("gas", "gases", "gas")]
    [InlineData("news", "newses", "news")]
    [InlineData("lens", "lenses", "lens")]
    [InlineData("bus", "buses", "bus")]
    public void Create_PreservesSFinalSingularsAndMatchesTheirRegularPluralForms(
        string sourceWord,
        string translatedWord,
        string expectedTerm)
    {
        var source = new[] { Sheet("Strings", $"<entry name=\"one\">{sourceWord}</entry>") };
        var translated = new[] { Sheet("strings", $"<entry name=\"one\">{translatedWord}</entry>") };

        var result = RetainedTermGlossary.Create(source, translated);

        Assert.Equal(new[] { expectedTerm }, result.Terms);
    }

    [Fact]
    public void Create_DoesNotInferIrregularPluralForms()
    {
        var source = new[] { Sheet("Strings", "<entry name=\"one\">wolf</entry>") };
        var translated = new[] { Sheet("strings", "<entry name=\"one\">wolves</entry>") };

        var result = RetainedTermGlossary.Create(source, translated);

        Assert.Empty(result.Terms);
    }
    [Fact]
    public void Create_UsesOnlyEntryTextAndDoesNotExtractIdentityOrMarkup()
    {
        var source = new[]
        {
            Sheet("Strings", "<entry name=\"identityword\"><PageMarkup attributeword=\"valueword\"/>shell</entry>")
        };
        var translated = new[]
        {
            Sheet("strings", "<entry name=\"identityword\"><PageMarkup attributeword=\"valueword\"/>SHELL</entry>")
        };

        var result = RetainedTermGlossary.Create(source, translated);

        Assert.Equal(new[] { "shell" }, result.Terms);
    }

    [Fact]
    public void Create_CountsMissingSheetsAndEntriesWithoutCombiningDifferentEntryNames()
    {
        var source = new[]
        {
            Sheet("Strings", "<entry name=\"Same\">matched</entry><entry name=\"Missing\">source orphan</entry>"),
            Sheet("SourceOnly", "<entry name=\"entry\">source file orphan</entry>")
        };
        var translated = new[]
        {
            Sheet("strings", "<entry name=\"Same\">matched</entry><entry name=\"missing\">different identity</entry>"),
            Sheet("TranslatedOnly", "<entry name=\"entry\">translated file orphan</entry>")
        };

        var result = RetainedTermGlossary.Create(source, translated);

        Assert.Equal(1, result.MatchedSheetCount);
        Assert.Equal(2, result.MissingSheetCount);
        Assert.Equal(1, result.MatchedEntryCount);
        Assert.Equal(2, result.MissingEntryCount);
        Assert.Equal(new[] { "matched" }, result.Terms);
    }

    [Fact]
    public void Create_RejectsDuplicateSheetNamesWithSanitizedError()
    {
        var source = new[]
        {
            Sheet("PrivateSheet", "<entry name=\"a\">PrivateTerm</entry>"),
            Sheet("privatesheet", "<entry name=\"b\">SecretText</entry>")
        };
        var translated = new[] { Sheet("PrivateSheet", "<entry name=\"a\">PrivateTerm</entry>") };

        AssertSanitized(() => RetainedTermGlossary.Create(source, translated),
            "PrivateSheet", "PrivateTerm", "SecretText");
    }

    [Fact]
    public void Create_RejectsDuplicateEntryNamesInParticipatingSheetsWithSanitizedError()
    {
        var source = new[]
        {
            Sheet("PrivateSheet", "<entry name=\"duplicate\">FirstSecret</entry><entry name=\"duplicate\">SecondSecret</entry>")
        };
        var translated = new[] { Sheet("PrivateSheet", "<entry name=\"duplicate\">TranslatedSecret</entry>") };

        AssertSanitized(() => RetainedTermGlossary.Create(source, translated),
            "PrivateSheet", "duplicate", "FirstSecret", "SecondSecret", "TranslatedSecret");
    }

    [Fact]
    public void Create_RejectsMissingEntryNamesInParticipatingSheetsWithSanitizedError()
    {
        var source = new[] { Sheet("PrivateSheet", "<entry>SourceSecret</entry>") };
        var translated = new[] { Sheet("PrivateSheet", "<entry name=\"named\">TranslatedSecret</entry>") };

        AssertSanitized(() => RetainedTermGlossary.Create(source, translated),
            "PrivateSheet", "SourceSecret", "TranslatedSecret");
    }

    [Fact]
    public void Create_IgnoresEntryIdentityProblemsInSheetsWithoutCounterparts()
    {
        var source = new[] { Sheet("Strings", "<entry name=\"one\">hello</entry>"), Sheet("Orphan", "<entry>secret</entry>") };
        var translated = new[] { Sheet("strings", "<entry name=\"one\">hello</entry>") };

        var result = RetainedTermGlossary.Create(source, translated);

        Assert.Equal(1, result.MissingSheetCount);
        Assert.Equal(new[] { "hello" }, result.Terms);
    }

    private static ReferenceSheet Sheet(string name, string entries) =>
        new(name, XDocument.Parse($"<root>{entries}</root>"));

    private static void AssertSanitized(Action action, params string[] sensitiveValues)
    {
        var exception = Assert.Throws<RetainedTermGlossaryException>(action);

        foreach (var value in sensitiveValues)
        {
            Assert.DoesNotContain(value, exception.Message, StringComparison.OrdinalIgnoreCase);
        }
    }
}


