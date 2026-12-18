namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>
/// MudTail's video player on a post page: a display that shows a video "as video-player" writes a plain video inside
/// <c>data-mud="video"</c>, and this adds the script that turns it into the player (ads included). The script comes from
/// UI.MudTail on the site's own host; a host without it keeps the browser's player. Not for AMP pages.
/// </summary>
public static class VideoScript
{
    public const string Url = "/_content/soft.square.net.UI.MudTail/js/plugins/mudtail.video.site.js";

    public static bool Needed(string html) => html.Contains("data-mud=\"video\"", StringComparison.Ordinal);

    public static string Inject(string html) => PageInjection.InHead(html, "<script type=\"module\" src=\"" + Url + "\"></script>");
}
