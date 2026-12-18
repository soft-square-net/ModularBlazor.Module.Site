using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

public class VideoScriptTests
{
    private const string Page = "<html><head><title>t</title></head><body><div data-mud=\"video\" data-src=\"/v.mp4\"></div></body></html>";

    [Fact]
    public void A_page_with_a_player_gets_the_script_in_its_head()
    {
        VideoScript.Needed(Page).ShouldBeTrue();
        var html = VideoScript.Inject(Page);
        html.ShouldContain("<script type=\"module\" src=\"" + VideoScript.Url + "\"></script>");
        html.IndexOf(VideoScript.Url, StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf("</head>", StringComparison.Ordinal));
    }

    [Fact]
    public void A_page_without_a_player_needs_none() =>
        VideoScript.Needed("<html><body><video src=\"/v.mp4\" controls></video></body></html>").ShouldBeFalse();
}
