using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>The lead image holds its place before it loads: its size from the page's JSON-LD, else a 16:9 box.</summary>
public sealed class LeadImageSpaceTests
{
    private static string Page(string img, string ld = "") =>
        "<!doctype html><html><head>" + ld + "</head><body><article>" + img + "<p>text</p></article></body></html>";

    private const string Lead = "<img data-df-role=\"lead-image\" src=\"https://cdn.example/f/1.jpg\" alt=\"x\" loading=\"eager\">";

    private const string Ld = "<script type=\"application/ld+json\">{\"@type\":\"NewsArticle\",\"image\":[{\"@type\":\"ImageObject\","
                             + "\"url\":\"https://cdn.example/f/1.jpg\",\"width\":1200,\"height\":675}]}</script>";

    [Fact]
    public void Size_comes_from_the_JSON_LD_image_of_the_same_file()
    {
        var html = PageInjection.WithLeadImageSpace(Page(Lead, Ld));

        html.ShouldContain("width=\"1200\" height=\"675\"");
        html.ShouldContain("style=\"max-width:100%;height:auto\"");
    }

    [Fact]
    public void Size_matches_by_path_so_a_relative_src_finds_its_absolute_JSON_LD_url()
    {
        var img = "<img data-df-role=\"lead-image\" src=\"/f/1.jpg?w=800\" alt=\"x\" />";
        var ld = Ld.Replace("https://cdn.example/f/1.jpg", "https://news.example/f/1.jpg");

        var html = PageInjection.WithLeadImageSpace(Page(img, ld));

        html.ShouldContain("width=\"1200\" height=\"675\"");
        html.ShouldContain(" />");
    }

    [Fact]
    public void Without_a_known_size_a_16_9_box_is_reserved()
    {
        var html = PageInjection.WithLeadImageSpace(Page(Lead));

        html.ShouldContain("style=\"" + PageInjection.LeadImageFallbackStyle + "\"");
        html.ShouldNotContain("width=\"");
    }

    [Fact]
    public void A_different_file_in_the_JSON_LD_is_not_taken_for_the_image()
    {
        var html = PageInjection.WithLeadImageSpace(Page(Lead, Ld.Replace("1.jpg", "2.jpg")));

        html.ShouldContain(PageInjection.LeadImageFallbackStyle);
        html.ShouldNotContain("height=\"675\"");
    }

    [Fact]
    public void An_existing_style_is_kept()
    {
        var img = "<img data-df-role=\"lead-image\" src=\"/a.jpg\" style=\"border-radius:4px\">";

        var html = PageInjection.WithLeadImageSpace(Page(img));

        html.ShouldContain("style=\"" + PageInjection.LeadImageFallbackStyle + ";border-radius:4px\"");
    }

    [Theory]
    [InlineData("<img data-df-role=\"lead-image\" src=\"/a.jpg\" width=\"600\" height=\"400\">")]
    [InlineData("<img data-df-role=\"lead-image\" src=\"/a.jpg\" height=\"400\">")]
    [InlineData("<img src=\"/a.jpg\" alt=\"an avatar\">")]
    public void An_image_with_a_size_and_an_image_that_is_not_the_lead_are_left_alone(string img)
    {
        var page = Page(img, Ld);

        PageInjection.WithLeadImageSpace(page).ShouldBe(page);
    }

    [Fact]
    public void A_page_without_a_lead_image_or_with_broken_JSON_LD_is_unchanged_or_gets_the_box()
    {
        var plain = Page("<p>no image</p>");
        PageInjection.WithLeadImageSpace(plain).ShouldBe(plain);

        PageInjection.WithLeadImageSpace(Page(Lead, "<script type=\"application/ld+json\">{broken</script>"))
            .ShouldContain(PageInjection.LeadImageFallbackStyle);
    }
}
