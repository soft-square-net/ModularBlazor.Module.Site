namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>
/// MudTail's page slider on a page that holds a Widgets <c>slider</c>: the widget writes a plain list inside
/// <c>data-mud="page-slider"</c>, and this adds the script that turns it into the slideshow. The script (with the GSAP
/// plugin chunks it loads next to itself) comes from UI.MudTail on the site's own host; a host without it, or a browser
/// without JavaScript, keeps the plain list. Not for AMP pages.
/// </summary>
public static class SliderScript
{
    public const string Url = "/_content/soft.square.net.UI.MudTail/js/plugins/mudtail.slider.site.js";

    /// <summary>A list page's policy when it holds a slider: <see cref="DefaultTemplate.ListCsp"/> plus its own script.</summary>
    public const string ListCsp = "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' https: http: data:; font-src 'self' data:; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    public static bool Needed(string html) => html.Contains("data-mud=\"page-slider\"", StringComparison.Ordinal);

    public static string Inject(string html) => PageInjection.InHead(html, "<script type=\"module\" src=\"" + Url + "\"></script>");
}
