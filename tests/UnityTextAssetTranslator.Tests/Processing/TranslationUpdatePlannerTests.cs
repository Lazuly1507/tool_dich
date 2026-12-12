using System.Xml.Linq;
using UnityTextAssetTranslator.Processing;

namespace UnityTextAssetTranslator.Tests.Processing;

public sealed class TranslationUpdatePlannerTests
{
    [Fact]
    public void Create_ReusesPriorTranslationWhenInnerXmlIsExactlyUnchanged()
    {
        var plan = CreatePlan(
            "<root><entry name=\"a\">Use <em>{0}</em> now</entry></root>",
            "<root><entry name=\"a\">Use <em>{0}</em> now</entry></root>",
            "<root><entry name=\"a\">Dùng <em>{0}</em> ngay</entry></root>");

        var entry = Assert.Single(plan.Entries);
        Assert.True(entry.ReuseTranslation);
        Assert.Equal("Dùng <em>{0}</em> ngay", entry.ReusableInnerXml);
        Assert.Equal(1, plan.ReusedCount);
        Assert.Equal(0, plan.RemovedCount);
    }

    [Fact]
    public void Create_DoesNotReusePriorTranslationThatChangedProtectedContent()
    {
        var plan = CreatePlan(
            "<root><entry name=\"a\">Hello {0} <b>there</b></entry></root>",
            "<root><entry name=\"a\">Hello {0} <b>there</b></entry></root>",
            "<root><entry name=\"a\">Xin chào <b>đó</b></entry></root>");

        Assert.False(Assert.Single(plan.Entries).ReuseTranslation);
        Assert.Equal(0, plan.ReusedCount);
    }

    [Theory]
    [InlineData("Hello", "Hello!")]
    [InlineData("Hello {0}", "Hello {1}")]
    [InlineData("Hello <b>there</b>", "Hello <i>there</i>")]
    [InlineData("Hello there", "Hello  there")]
    public void Create_DoesNotReuseWhenSourceInnerXmlChanges(string oldText, string currentText)
    {
        var plan = CreatePlan(
            $"<root><entry name=\"a\">{currentText}</entry></root>",
            $"<root><entry name=\"a\">{oldText}</entry></root>",
            "<root><entry name=\"a\">Bản dịch cũ</entry></root>");

        Assert.False(Assert.Single(plan.Entries).ReuseTranslation);
        Assert.Equal(0, plan.ReusedCount);
    }

    [Fact]
    public void Create_TranslatesEntriesMissingFromOldSourceOrOldTranslation()
    {
        var plan = CreatePlan(
            "<root><entry name=\"new\">New text</entry><entry name=\"missing-translation\">Known text</entry></root>",
            "<root><entry name=\"missing-translation\">Known text</entry><entry name=\"removed\">Old text</entry></root>",
            "<root/>");

        Assert.All(plan.Entries, entry => Assert.False(entry.ReuseTranslation));
        Assert.Equal(1, plan.RemovedCount);
    }

    [Fact]
    public void Create_MatchesEntryNamesOrdinally()
    {
        var plan = CreatePlan(
            "<root><entry name=\"Entry\">Current text</entry></root>",
            "<root><entry name=\"entry\">Current text</entry></root>",
            "<root><entry name=\"entry\">Old translation</entry></root>");

        Assert.False(Assert.Single(plan.Entries).ReuseTranslation);
        Assert.Equal(1, plan.RemovedCount);
    }

    [Theory]
    [InlineData("<root><entry name=\"a\">One</entry><entry name=\"a\">Two</entry></root>", "<root/>", "<root/>")]
    [InlineData("<root><entry>Unnamed</entry></root>", "<root/>", "<root/>")]
    [InlineData("<root/>", "<root><entry name=\"a\">One</entry><entry name=\"a\">Two</entry></root>", "<root/>")]
    [InlineData("<root/>", "<root/>", "<root><entry name=\"a\">One</entry><entry name=\"a\">Two</entry></root>")]
    [InlineData("<root/>", "<root><entry>Unnamed</entry></root>", "<root/>")]
    public void Create_RejectsMissingOrDuplicateEntryNames(string current, string oldSource, string oldTranslated)
    {
        Assert.Throws<TranslationUpdateException>(() =>
            CreatePlan(current, oldSource, oldTranslated));
    }

    [Fact]
    public void Create_CountsOldSourceEntriesAbsentFromCurrentSourceAsRemoved()
    {
        var plan = CreatePlan(
            "<root><entry name=\"keep\">Same</entry></root>",
            "<root><entry name=\"keep\">Same</entry><entry name=\"deleted-1\">Old</entry><entry name=\"deleted-2\">Old</entry></root>",
            "<root><entry name=\"keep\">Dịch</entry></root>");

        Assert.Equal(2, plan.RemovedCount);
    }

    private static TranslationUpdatePlan CreatePlan(string current, string oldSource, string oldTranslated) =>
        TranslationUpdatePlanner.Create(
            XDocument.Parse(current, LoadOptions.PreserveWhitespace),
            XDocument.Parse(oldSource, LoadOptions.PreserveWhitespace),
            XDocument.Parse(oldTranslated, LoadOptions.PreserveWhitespace),
            "//entry");

}
