using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

public class SliderScriptTests
{
    private const string Page = "<html><head><title>t</title></head><body><section class=\"mud-widget mud-widget-slider\" data-widget=\"slider\" data-mud=\"page-slider\" data-hold=\"6\" data-direction=\"auto\"><ol class=\"mud-anim-fallback\"><li><h3>x</h3></li></ol></section></body></html>";

    [Fact]
    public void A_page_with_a_slider_gets_the_script_in_its_head()
    {
        SliderScript.Needed(Page).ShouldBeTrue();
        var html = SliderScript.Inject(Page);
        html.ShouldContain("<script type=\"module\" src=\"" + SliderScript.Url + "\"></script>");
        html.IndexOf(SliderScript.Url, StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf("</head>", StringComparison.Ordinal));
    }

    [Fact]
    public void A_page_without_a_slider_needs_no_script() =>
        SliderScript.Needed("<html><body><ul><li>post</li></ul></body></html>").ShouldBeFalse();

    [Fact]
    public void The_list_policy_allows_only_the_sites_own_scripts()
    {
        SliderScript.ListCsp.ShouldContain("script-src 'self';");
        SliderScript.ListCsp.ShouldNotContain("unsafe-eval");
        DefaultTemplate.ListCsp.ShouldNotContain("script-src");
    }
}
