using soft.square.net.WebApi.Modules.Site.UseCases.Ads;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>The post's tags as the Ads Server is asked for them: at most 10, trimmed, no empty ones or duplicates, each at most 40 characters.</summary>
public sealed class AdsTagsTests
{
    [Fact]
    public void TagsAreTrimmedAndEmptyOnesAndCaseInsensitiveDuplicatesAreDropped()
    {
        AdsPageQuery.Clean(["  Metro ", "", "   ", null, "metro", "METRO", "Cairo", "cairo "]).ShouldBe(["Metro", "Cairo"]);
    }

    [Fact]
    public void AtMostTenTagsAreKeptTheFirstOnes()
    {
        AdsPageQuery.Clean(Enumerable.Range(1, 15).Select(i => "tag" + i)).ShouldBe(Enumerable.Range(1, 10).Select(i => "tag" + i));
        // Duplicates do not take a place.
        AdsPageQuery.Clean(Enumerable.Range(1, 12).Select(i => "a").Concat(Enumerable.Range(1, 10).Select(i => "t" + i))).Count.ShouldBe(10);
    }

    [Fact]
    public void EachTagIsCutToFortyCharactersWithoutSplittingACharacter()
    {
        var long40 = new string('x', 40);
        AdsPageQuery.Clean([long40 + "yyyy"]).ShouldBe([long40]);
        // A surrogate pair that would straddle the cut goes whole.
        var emoji = new string('x', 39) + "😀";
        AdsPageQuery.Clean([emoji]).ShouldBe([new string('x', 39)]);
        AdsPageQuery.Clean([new string('ا', 45)]).ShouldHaveSingleItem().Length.ShouldBe(40);
    }

    [Fact]
    public void AQueryHasNoTagsByDefault() => new AdsPageQuery("p1", null, "en").Tags.ShouldBeEmpty();

    [Fact]
    public void KeywordLinksUnderALanguageFolderAreTagsToo()
    {
        const string html = "<a class=\"keyword-link\" href=\"/en/tags/metro\">Metro</a><a class=\"keyword-link\" href=\"/en/other/x\">Other</a>";

        PageInjection.KeywordTags(html, "/tags").ShouldBe(["Metro"]);
        PageInjection.KeywordTags(html, null).ShouldBeEmpty();
    }
}
