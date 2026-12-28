using System.Globalization;
using System.Net;
using System.Text;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>
/// The layouts a template's list may have (<c>block</c>, the contract with the SiteTemplates module). The site draws them
/// itself from each post's title, summary, picture and date, so every post looks alike whatever its kind's displays are.
/// No script: the strips scroll by themselves.
/// </summary>
public static class ListBlocks
{
    public const string Lead = "lead", List = "list", Digest = "digest", Cards = "cards", Feature = "feature", Carousel = "carousel", Reel = "reel";

    public static bool IsKnown(string? block) => block is Lead or List or Digest or Cards or Feature or Carousel or Reel;

    /// <summary>Its first post is shown large: it should have a picture, and gets its pick of the row's posts.</summary>
    public static bool Opens(string? block) => block is Lead or Digest or Feature;

    /// <summary>How many more posts than it shows such a block looks through for one with a picture.</summary>
    public const int PictureReach = 12;

    /// <summary>The posts with a picture first, each group in its own order, among the first the block may take.</summary>
    public static IEnumerable<SiteListEntry> Order(string? block, IEnumerable<SiteListEntry> posts, int limit)
    {
        if (!Opens(block)) return posts;
        var near = posts.Take(limit + PictureReach).ToList();
        // One story moves to the front; the others stay in the list's order.
        return near.FindIndex(p => p.Image is not null) is > 0 and var i ? near.Skip(i).Take(1).Concat(near.Where((_, n) => n != i)) : near;
    }

    public const string Css =
        ".site-template{--site-gap:1.5rem}" +
        ".sb{font-family:var(--site-sans)}.sb :is(h2,h3){font-family:var(--site-display);font-weight:700;margin:0}" +
        ".sb a{color:inherit;text-decoration:none}.sb a:hover{color:var(--site-brand)}.sb p{margin:0;color:var(--site-muted);font-size:.9375rem;line-height:1.75}" +
        ".sb article{display:flex;flex-direction:column;gap:.5rem;min-width:0}.sb ul{list-style:none;margin:0;padding:0}" +
        ".sb time{color:var(--site-muted);font-size:.8125rem;line-height:1.55}" +
        ".sb-pic{display:block;background:var(--site-band);overflow:hidden}.sb-pic img{display:block;width:100%;height:100%;object-fit:cover}" +
        ".sb-1x1{aspect-ratio:1}.sb-4x3{aspect-ratio:4/3}.sb-16x9{aspect-ratio:16/9}" +
        ".sb-t{font-size:1.25rem;line-height:1.5}.sb-s{font-size:1.125rem;line-height:1.55}.sb-l{font-size:1.875rem;line-height:1.35}" +
        ".sb-xl{font-size:clamp(1.625rem,1.2rem + 1.6vw,2.25rem);line-height:1.3}" +
        ".sb>h2.sb-head{border-block-start:3px solid var(--site-ink);padding-block:.75rem 1rem;font:700 1rem/1.4 var(--site-sans)}" +
        ".sb-head a::after{content:' ›'}" +
        ".sb-rows>li{padding-block:1rem;border-block-end:1px solid var(--site-line)}.sb-rows>li:last-child{border-block-end:0}" +
        ".sb-list>.sb-rows>li:first-child{padding-block-start:0}" +
        ".sb-lead p{font-size:1.0625rem}" +
        ".sb-grid{display:grid;gap:var(--site-gap);grid-template-columns:repeat(auto-fill,minmax(min(12.5rem,100%),1fr))}" +
        ".sb-wide{display:grid;gap:var(--site-gap);align-items:start}.sb-more{display:grid;gap:.75rem;padding-block-start:1rem}" +
        ".sb-more li{border-block-start:1px solid var(--site-line);padding-block-start:.75rem;font-weight:600;line-height:1.6}" +
        ".sb-line{display:flex;gap:var(--site-gap);overflow-x:auto;scroll-snap-type:x proximity;padding-block-end:.75rem;scrollbar-width:thin;scrollbar-color:currentColor transparent}" +
        ".sb-line>li{flex:0 0 min(15rem,75vw);scroll-snap-align:start}.sb-reel .sb-line>li{flex-basis:min(17.5rem,80vw)}" +
        // The dark band reaches the window's edges without widening the page.
        ".sb-reel{background:var(--site-dark);color:var(--site-on-dark);padding-block:1.5rem;box-shadow:0 0 0 100vmax var(--site-dark);clip-path:inset(0 -100vmax)}" +
        ".sb-reel>h2.sb-head{border-color:currentColor}.sb-reel :is(p,time){color:inherit;opacity:.8}.sb-reel a:hover{color:inherit;text-decoration:underline}" +
        ".sb-reel .sb-pic{background:#2b323a}" +
        "@media (min-width:48rem){.site-w12>.sb .sb-wide,.site-w11>.sb .sb-wide,.site-w10>.sb .sb-wide,.site-w9>.sb .sb-wide,.site-w8>.sb .sb-wide" +
        "{grid-template-columns:minmax(0,1.6fr) minmax(0,1fr)}" +
        // A lead alone in its row (a section with one story) stands beside its picture, which would else fill the screen.
        ".site-w12>.sb-lead>article:has(>.sb-pic){display:grid;grid-template:auto auto 1fr/minmax(0,1.6fr) minmax(0,1fr);column-gap:var(--site-gap)}" +
        ".site-w12>.sb-lead>article>.sb-pic{grid-row:1/span 3}" +
        // On a wide screen the lead story stands between its neighbors; on a phone it comes first.
        "}@media (max-width:47.99rem){.site-region:has(>.sb-lead){order:-1}}" +
        ".site-sr{position:absolute;width:1px;height:1px;overflow:hidden;clip-path:inset(50%);white-space:nowrap}";

    /// <summary>A list in one of the layouts; <paramref name="more"/> is the list's own page, linked from its heading.</summary>
    public static void Write(StringBuilder html, string block, string? title, string? more, IReadOnlyList<SiteListEntry> posts, string culture)
    {
        if (posts.Count == 0) return;
        html.Append("<section class=\"sb sb-").Append(block).Append('"');
        if (title is not null) html.Append(" aria-label=\"").Append(Encode(title)).Append('"');
        html.Append('>');
        if (title is not null)
        {
            html.Append("<h2 class=\"sb-head\">");
            if (more is not null) html.Append("<a href=\"").Append(Encode(more)).Append("\">").Append(Encode(title)).Append("</a>");
            else html.Append(Encode(title));
            html.Append("</h2>");
        }
        var level = title is null ? 2 : 3;
        switch (block)
        {
            case Lead:
                Story(html, posts[0], level, "4:3", "sb-xl", 720, culture);
                if (posts.Count > 1) Rows(html, posts.Skip(1), level, false, culture);
                break;
            case List:
                Rows(html, posts, level, true, culture);
                break;
            case Digest:
                Story(html, posts[0], level, "4:3", "sb-t", 360, culture);
                if (posts.Count > 1) Rows(html, posts.Skip(1), level, false, culture);
                break;
            case Feature:
                html.Append("<div class=\"sb-wide\">");
                Picture(html, posts[0], "16:9", 800);
                html.Append("<div>");
                Story(html, posts[0], level, null, "sb-l", 0, culture);
                if (posts.Count > 1)
                {
                    html.Append("<ul class=\"sb-more\">");
                    foreach (var post in posts.Skip(1)) { html.Append("<li>"); Link(html, post); html.Append("</li>"); }
                    html.Append("</ul>");
                }
                html.Append("</div></div>");
                break;
            default:
                html.Append(block == Cards ? "<ul class=\"sb-grid\">" : "<ul class=\"sb-line\">");
                foreach (var post in posts)
                {
                    html.Append("<li>");
                    Story(html, post, level, block switch { Cards => "4:3", Carousel => "1:1", _ => "16:9" }, "sb-s", 320, culture, summary: block == Cards);
                    html.Append("</li>");
                }
                html.Append("</ul>");
                break;
        }
        html.Append("</section>");
    }

    private static void Rows(StringBuilder html, IEnumerable<SiteListEntry> posts, int level, bool summary, string culture)
    {
        html.Append("<ul class=\"sb-rows\">");
        foreach (var post in posts)
        {
            html.Append("<li>");
            Story(html, post, level, null, summary ? "sb-t" : "sb-s", 0, culture, summary);
            html.Append("</li>");
        }
        html.Append("</ul>");
    }

    private static void Story(StringBuilder html, SiteListEntry post, int level, string? crop, string size, int width, string culture, bool summary = true)
    {
        html.Append("<article>");
        if (crop is not null) Picture(html, post, crop, width);
        html.Append("<h").Append(level).Append(" class=\"").Append(size).Append("\">");
        Link(html, post);
        html.Append("</h").Append(level).Append('>');
        if (summary && post.Summary is { Length: > 0 } words) html.Append("<p>").Append(Encode(words)).Append("</p>");
        html.Append("<time datetime=\"").Append(post.PublishedAt.ToString("yyyy-MM-ddTHH:mm:ssK", CultureInfo.InvariantCulture)).Append("\">")
            .Append(Encode(Date(post.PublishedAt, culture))).Append("</time></article>");
    }

    private static void Link(StringBuilder html, SiteListEntry post) =>
        html.Append("<a href=\"").Append(Encode(SiteAddress.Encode(post.Path))).Append("\">").Append(Encode(post.Title)).Append("</a>");

    /// <summary>The post's picture in a crop. The headline beside it is the link that is read out, so this one is hidden from it.</summary>
    private static void Picture(StringBuilder html, SiteListEntry post, string crop, int width)
    {
        if (post.Image is not { } image) return;
        html.Append("<a class=\"sb-pic sb-").Append(crop.Replace(':', 'x')).Append("\" href=\"").Append(Encode(SiteAddress.Encode(post.Path)))
            .Append("\" tabindex=\"-1\" aria-hidden=\"true\"><img src=\"").Append(Encode(image.At(crop, width))).Append('"');
        if (image.SrcSet(crop) is { } set)
            html.Append(" srcset=\"").Append(Encode(set)).Append("\" sizes=\"(min-width:48rem) ").Append(width).Append("px, 100vw\"");
        html.Append(width >= 720 ? "" : " loading=\"lazy\"").Append(" decoding=\"async\" alt=\"\"></a>");
    }

    /// <summary>"26 December 2026" in the page's language. Arabic is Egypt's: other regions' Arabic may count another calendar.</summary>
    private static string Date(DateTimeOffset at, string culture)
    {
        try
        {
            var info = CultureInfo.GetCultureInfo(culture is "ar" ? "ar-EG" : culture);
            return at.ToString("d MMMM yyyy", info.DateTimeFormat.Calendar is GregorianCalendar ? info : CultureInfo.InvariantCulture);
        }
        catch (CultureNotFoundException)
        {
            return at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
