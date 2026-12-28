# ModularBlazor.Module.Site

[العربية](README.ar.md)

Site: the public website of a [ModularBlazor](https://github.com/soft-square-net/ModularBlazor.Platform) tenant, as a
runtime module. Pages are rendered on the server as plain HTML: no Blazor, no sign-in, no client module.

## What it serves

Paths as a reader sees them on the site's host name:

| Path | Answer |
| --- | --- |
| `/` | 301 to the default language's home, `/{language}/`. The default is the first language of Module.Seo's profile, else `Site:DefaultCulture`. On a language's own host, that language. Never by the reader's IP or browser |
| `/{language}/` | The **home page** of a language: Content's latest posts in the site's template |
| `/{language}/{term-slug}` | A **section page**: the posts of a term. A term asked by its id gets a 301 to its slug. A section or tag with no posts is a 404, but a section in the site's menu answers with a page that says it has no posts yet (`noindex`, no feeds) |
| `/{language}/tags/{slug}` | A **tag page**: the posts about a concept. The prefix is Module.Seo's `tagPrefix` (`/tags` without Seo) |
| `/{language}/authors/{address}` | An **author's page**: photo, biography and links of an author published under Content's Authors, then the posts whose byline is theirs. 404 for any other address; another of the author's names moves (301) to the record's address. No feed, widgets or Module.Seo head values yet. A section or post address prefix named `authors` would be shadowed by it. Set `Content:Render:AuthorUrlTemplate` to `https://{your-site}/{language}/authors/{slug}` so bylines link here. Needs a Module.Content with `/public/lists/{language}/authors/{slug}` |
| `/{language}/{urlPrefix}` | A **post kind's page** ("Recipes"): the posts of a content type that has a list page (Content types in Module.Content), titled with the kind's name in the language, else English, else its key. A section, tag or author page with posts at the same address wins. A kind with no posts is a 404. No feed or widgets. From `/api/content/public/kinds` and `/api/content/public/lists/{language}?kind={key}`; with a Module.Content that has no `kinds` endpoint the site is as before. A change of a kind's settings shows after `Site:CacheSeconds` |
| `/{language}/{prefix}/{slug}` | The published post at that address. The prefix may hold slashes. Matching is exact, case included. 301 when the address moved, 410 when the post was taken down, 404 otherwise |
| `/amp/{language}/{prefix}/{slug}` | The post's AMP page when Seo's `amp` is on; otherwise 301 to the post. The old `/amp/{publicId}/{slug}` gets a 301 to the post (or its AMP page) |
| `/robots.txt`, `/sitemap*.xml`, `/.well-known/tdmrep.json`, `/llms.txt`, `/{language}/[{section}/ or tags/{slug}/]feed.xml` and `atom.xml` | **Forwarded to Module.Seo**, its body, type and `Cache-Control` kept. Without Seo: the module's own plain sitemap and robots.txt, and 404 for the rest |
| `/{path}?format={key}` | The post in one of the site's [reader formats](#reader-formats): a variant, `noindex` |
| `/site-formats.js` | The reader-side format chooser |
| `/newsletter`, `/newsletter/confirm`, `/newsletter/unsubscribe`, `/newsletter/ad-id` (also under `/ar/…`, `/en/…`) | The [newsletter pages](#newsletter-sign-up) of the Audience service. While `Site:Audience:Enabled` is off these are ordinary addresses of the site (a section or post called `newsletter` is served there, else 404) |
| `/preview/{secret}` | A post's working copy for someone with a preview link made in Content (48 lowercase hex characters; anything else, and any unknown, ended or revoked one, is 404). Never cached, `noindex`, no referrer; Content unreachable: 503 |
| `/ads.txt`, `/app-ads.txt` | The tenant's ads.txt, from the [Ads Server](#display-ads), on any of its hosts; 404 without it |

The folder is written one way: the language in lower case, the home page with its slash and every other page without
one; other spellings get a 301. A language the site does not have is not a folder (404). `?lang=` on a page asks for
that language: 301 to its address, or to the home page in that language. List pages take `?page=2` (`?page=1` gets a
301 to the page without it; a page past the last is a 404).

### Site pages

The home, section and tag pages are drawn by the site's template with each item's HTML from Content's lists
(`/api/content/public/lists/{language}[/terms/{id} | /concepts/{slug}]`, display `Site:ListDisplay`, `Site:ListPageSize`
per page).

- **Head values** (title, description, `noindex` of a thin tag) come from Module.Seo's `head.json`. Without Seo, or
  when it fails, the site writes `{name} – Page N – {site name}`.
- **Every page of a list is its own canonical**, with the page number in its title and `rel="prev"`/`rel="next"` links.
- **One header, footer and theme on every page** (`SiteFrame`): lists, posts (designed ones too), tournament and module pages.
  The header has the site's name (the publication profile's, else the home page's title), the page's other languages, and a
  menu. The menu is the one made in Module.SiteTemplates ("Main menu"): sections in the editor's order, their sub-sections in a
  dropdown (opened by pointing or by its button, without a script). Until one is made it is the sections the home template
  shows as titled `posts` regions of a `term`. The colors follow the reader's light or
  dark setting. AMP pages and a post's reader formats have none; `Site:PostFrame` = `false` leaves it off post pages, for
  designs that hold their own header.
- **Blocks:** a list region of a template may have a `block`: `lead`, `list`, `digest`, `cards`, `feature`, `carousel` or
  `reel` (Module.SiteTemplates' README says what each shows). The site draws them from each post's title, summary, date and
  lead picture, in the crop the block needs, not from its display, and without a script. A `lead`, `feature` or `digest`
  opens with the newest story that has a picture (within the next 12) and picks before its neighbors in the row. A
  section's block with too few new posts shows again what the page already had.
- **Breadcrumbs** on list pages and on every post page, designed or default: shown (a `nav` after `<body>`) and as
  `BreadcrumbList` JSON-LD. A post's trail is Home › its section (from its category) › the post. The section is also
  written as `articleSection` into each article of a designed page's JSON-LD that has none.
- **Authors:** a post without a design shows its authors under the title, each linked to `/{language}/authors/{slug}`, and
  names them with those addresses in its JSON-LD (Content's `authors`; an older Content sends none, and there is no line).
  A designed page links its byline itself (`ContentDesigner:AuthorUrlTemplate`).
- **One JSON-LD script per post page**, in the `<head>` of the web page and of the AMP page alike
  (`<script type="application/ld+json">`; AMP allows it as a non-executable script). The designed article
  (ContentDesigner / DynamicFields' `PageHead`) and the trail are written as one `@graph` in the place of the article's
  script; a block that is not JSON stays as it was. The site fills in what the design lacks and never replaces what it
  has: the `publisher` (`NewsMediaOrganization` with `@id` `{origin}/#publisher`, name, other name, `logo` and `sameAs` from
  Module.Seo's publication profile in the page's language, `profile.json`), `dateModified` (when the version readers see
  went live, if not before `datePublished`), `inLanguage`, `articleSection`. A page the site writes itself (no design)
  gets an `Article` from the post's own headline, summary, address, language and date, with no author or image made up.
  The post's keywords are written whole, on every kind of post (Content's `concepts`): each of `keywords` is a `DefinedTerm`,
  each of `about` and `mentions` a `Thing`, with `name` and `alternateName` in the page's language, `url` (its tag page) and
  `sameAs`. The post is `isPartOf` its section's page (a `CollectionPage`, from Content's `categoryTermId`), an article's
  `articleSection` is that section's name in the page's language, and each `author` gets the address, biography
  (`description`), photo and profiles (`sameAs`) of their page. A name the design wrote becomes its concept's object, an object the design wrote gets only what it lacks, and
  words that are no concept stay.
  No `null`, empty string, empty list or empty object is written; letters (Arabic) are written as they are; `<`, `>`, `&`
  and U+2028/U+2029 are escaped, so no value can end the script.
- **JSON-LD**: `WebSite` and the publisher (`NewsMediaOrganization`) and an `ItemList` on the home page;
  `CollectionPage` with its `ItemList` on section and tag pages, `about` the concept on a tag page (with its type and
  `sameAs`).
- `<link rel="alternate">` to the page's RSS and Atom feeds, when Module.Seo is active.
- The home page links its other languages (`hreflang`, `x-default` to `/`). Section, tag, author and post kind pages link theirs
  in the header's language switcher only, for each language that has the page. The switcher keeps the site's order of languages.

Limits: the publisher's logo and `sameAs` need a Module.Seo that answers `profile.json` (older ones: the publisher is
the design's own, or the name and address only); section and tag pages have no `hreflang`, since they list other posts in each language, not translations; the JSON-LD
shapes mirror DynamicFields.Rendering's `SiteJsonLd` until a release of that package carries them.

### Module.Seo

The module reads Module.Seo's anonymous site API (`/api/seo/site/settings.json`, `redirects.json`, `head.json` and
the crawl files) with `X-Tenant`, like Content. A plain 404 there, or a 401 (those routes are anonymous, and the
platform answers an unmapped `/api` route with 401), means Seo is not active for the tenant, and the site works on its
own settings. ContentDesigner's render is read the same way: either answer means there is no design.

On every page it serves, the site puts the language folder in the keyword links to tag pages (`/tags/{slug}`, as
Content renders them, becomes `/{language}/tags/{slug}`). A keyword link an editor made in the text is stored as
`/tags/{id}`, whatever the tenant's prefix: it becomes `/{language}{tagPrefix}/{id}`, which redirects to the keyword's
current slug, so it outlives a renamed keyword. Without tag pages only its words are shown. `/tags/{id}` and
`{tagPrefix}/{slug}` asked for without a language redirect to the tag page in the default (or the host's) language. A page's `Content-Language` is its own `<html lang>`; other
answers have none.

- **Manual redirects** from `redirects.json` (301, 302 or 410), matched by path, or by path and query when the
  rule has one, before anything else. A target that is neither a site path nor an `http(s)` address is ignored.
- **Hosts**: a page of a language on another host than that language's host goes there (301, path and query kept); any
  other host goes to the primary host. Crawl files are served on each of the site's hosts. Nothing moves while Seo
  names no primary host.
- **AMP off** (Seo's `amp`, and always without Seo): `/amp/…` gets a 301 to the page, and pages have no `amphtml`
  link, designed pages included. **AMP on**: every post page links `/amp/{language}/…`; a designed page's own
  `amphtml` link (ContentDesigner may still write `/amp/{publicId}/{slug}`) is replaced.
- **Indexable off** (the environment's `IEnvironmentIndexing`, or Seo's `indexable`): every answer has
  `X-Robots-Tag: noindex`, pages a robots `noindex` meta and a "staging" ribbon (not AMP pages), and robots.txt is
  `Disallow: /`.
- Settings are cached for `CacheSeconds`; redirects, head values and crawl files under the settings' `version`, so a
  new version drops them. When Seo fails, its last known settings are used and it is asked again after 10 seconds;
  with none known, crawl files answer 503 and pages use the site's own settings.

**Only published data.** The module reads the anonymous APIs of Content (`/api/content/public`) and ContentDesigner
(`/api/contentdesigner/render`). It sends the tenant in `X-Tenant`: no token, no cookie, nothing else from the
reader's request. All reads go through `ISiteSource` (UseCases/Sources). `ContentSiteSource` implements it. The
interface is shaped so that an implementation over a Readers API can replace it.

## The page of a post

1. The published design from ContentDesigner, served as the renderer wrote it.
2. When the renderer answers 404 (no published design, or ContentDesigner is not installed): the **default template**.
   It is responsive, in the post's language (right to left for Arabic and other such languages), with canonical and
   AMP links.
3. Any other renderer answer, or an unreachable renderer, is a **503** that nothing caches. It is never replaced by
   the default template.

The default template encodes every value. Formatted text goes through an allow-list sanitizer: no scripts, styles,
event handlers, images or embeds, and only `http`, `https` and `mailto` links. A published document comes without its
field definitions, so the template shows only what is surely text: headline, summary, date, the standard body fields
(`body`, `articleBody`, `text`, `reviewBody`, `recipeInstructions`, `transcript`, `backstory`), any other value that
holds markup, and the text of blocks (heading, text, quote, paragraph). **It does not show images, media or other
plain values** (names, choices, ids). Publish a design for those. The AMP form of the default template has not been
checked with the AMP validator.

The post's language is the one Content resolved its address in. Its other translations' addresses are its
`hreflang` alternates, and the default template links them in a language switcher.

## Pages per view

A design can have a page for each view (the renderer's `X-Design-Outputs` is not `responsive`). The address stays the same for every device (dynamic serving, no `m.` addresses, one canonical link):

- The view comes from the client hint `Sec-CH-UA-Mobile` (`?1`: Mobile). A tablet's or desktop's user agent tells Tablet from Desktop, and stands in for the hint where it is absent. Nothing known: Desktop. Pages answer `Accept-CH: Sec-CH-UA-Mobile`.
- Site first asks for the page without `view` (a responsive page, or the base Mobile page). Only when the design has per-view outputs and the device is Tablet or Desktop does it ask again with `view=tablet|desktop`. A responsive design costs one request, and its pages send no extra `Vary`.
- A page that depends on the device sends `Vary: Sec-CH-UA-Mobile, User-Agent`.
- Each view is its own entry in the cache; a `contentdesigner.design-*` event renews the stamp and so retires them all.
- The AMP page keeps its own address and does not depend on the device.

## Reader formats

A **format** is another arrangement of the same post: a page display of the post's kind in DynamicFields, `full`
(Standard, the post's own page) or `full-{name}`: the starters are `full-visual`, `full-skim`, `full-long-read` and
`full-listen` (Personalized Formatter F3).

**Every page is served as the post's own page.** Search engines, readers without JavaScript and any cache get the
same canonical HTML: no cookie, no `Vary` on anything new, no user-agent sniffing. A small script on the page
(`/site-formats.js`, no Blazor, about 3 KB gzipped) may then swap in another format, fetched from the post's own
address with `?format={key}`, after the page loaded. Only the post is swapped: the trail,
the ads and the related posts around it stay. AMP pages are never personalized.

**A variant** (`?format=`) is Content's public render with that display (`/api/content/public/{publicId}/render?display=`),
answered with `X-Robots-Tag: noindex` and a `noindex` meta; its canonical link stays the post's address. It is cached
like every other answer (the format is part of the key). `format=full` redirects to the post; a key the site does not
allow is 404. An allowed key the post's kind has no display for is **204** (no content): the script keeps the post's page.

**Modes**, per tenant, set in Module.Readers (Site settings, "Reader formats") and sent in
`readers.site-settings-changed.v1`. The site keeps its own copy per tenant (table `format_policies`) until it reads from
Readers; without one, `Site:Formats:*` apply.

| Mode | What the page does |
| --- | --- |
| `off` | No script. Every reader gets the post's page |
| `contextual` (default) | Chooses from the device class (viewport width), the language and the post's features baked into the page (kind, words, images, galleries, videos, audio). Nothing is stored in the browser, nothing is sent, nothing is asked |
| `personalized` | Asks first, in Arabic or English (a bar at the bottom). Until the reader answers, the post's page stays. "No": contextual. "Yes": also a profile in `localStorage` (per format: views and completions; reading depth), and the tenant's exploration share of views shows another allowed format. A "Reading preferences" button at the end of the page opens the choice again, with "Clear my preferences" |
| `measure` | As personalized; a consented browser also sends one beacon a view to Readers (`Site:Formats:BeaconUrl`): `{ publicId, format, device, depthBucket, completed }`, no id. Without consent nothing is sent. The browser keeps what was agreed to: a reader who said "Yes" while the question did not name the counts (the site was `personalized`, or had no `BeaconUrl`) is asked about the counts alone, and nothing is sent until the answer. "No" to that keeps the local profile and sends nothing |

On the default template the page's Content-Security-Policy then also allows the module's own script, the variants'
stylesheets, fonts, images and media, and (measure only) the beacon's origin. Designed pages carry no policy of the site.

## Video player

A post page (web, never AMP) whose HTML has a video shown "as video-player" (`data-mud="video"`, written by
DynamicFields' renderer) gets one module script in its head, MudTail's video player, site edition, served by
UI.MudTail: `/_content/soft.square.net.UI.MudTail/js/plugins/mudtail.video.site.js`. The site's own page's policy then
allows `'self'` scripts and `https:` media. Without that script (an older host) the page keeps the browser's player.
An HLS or DASH stream from another host is not covered by that policy's `connect-src`.

## Display ads

A tenant with the **Ads Server** (`ModularBlazor.Modules.Ads.Server`) gets Google Ad Manager display ads on its post
pages (the web page, never the AMP page). For each page Site asks the Ads Server
`GET /api/ads/public/page?post={publicId}&section={termId}&lang={language}&tags={tag}&tags={tag}` (anonymous, `X-Tenant`; `section` is the
post's category term, left out without one; `tags` are the post's tags, see below) and, when the answer has ads, adds to the page after everything else:

- in the head: the answer as an inert JSON block, `<script type="application/json" id="mud-ads-config">` (escaped, so no
  value can end it); Google's consent tool (`https://fundingchoicesmessages.google.com/i/pub-…?ers=1`, async) when the config's
  `cmp` is `google` with a publisher id; and MudTail's ads plugin, site edition, as a module script
  (`Site:Ads:PluginUrl`), which loads GPT, waits for consent and fills the slots;
- empty slots, `<div class="mud-ad" data-mud="ad-slot" data-ad-id="{id}"></div>`: the `top-banner` after the article's
  `<h1>` (designed pages: after the breadcrumbs at the start of the body); each `in-article` slot after its `after`-th
  paragraph of the page's first `<article>` (the site's own date line and summary not counted), never after the last
  paragraph; the `mobile-anchor` before `</body>`. Other slot types are left out.

The Ads Server answers a 404 problem when the page has no ads (ads off, the section off, the post on its ads-off list);
then, and when the config says `enabled: false`, the page is unchanged. **Ads fail open**: without the Ads Server (404
or 401 at its route), or when it fails, the page is served exactly as without ads, never a 503. After a failure the
page's last answer on this replica is used (none: no ads) and the Ads Server is asked again after 10 seconds. Answers
are cached like Content's (`Site:CacheSeconds`, not dropped by publication events: an ads-off change shows within
that time).

While ads show, the default template's Content-Security-Policy changes to the nonce-based one Google's Publisher Tag
supports (`AdsInjection.Csp`), with a fresh nonce on each response: scripts run when they carry the nonce or are loaded by
one that does (`'strict-dynamic'`; `'unsafe-inline'` and `https:` are there only for browsers without it), and
`'unsafe-eval'` is allowed. Connections and frames go to any https host, images and media to the site and any https host:
Google's ad hosts change, so there is no list of them. The reader-formats beacon and the Prebid Server's origin are added
to `connect-src` (below). Without ads the policy is unchanged. Designed pages carry no policy of the site.

**`/ads.txt` and `/app-ads.txt`** are the Ads Server's `GET /api/ads/public/ads.txt`, its type and `Cache-Control`
kept, on every host of the tenant without a redirect (crawlers read them per host). 404 without the Ads Server; when it
fails, its last answer on this replica, else 503 (crawlers keep the file they have).

**Header bidding (Prebid).** When the Ads Server's page config has a `prebid` block, the page's script calls these paths on the site's
own origin, which Site forwards to the tenant's Ads Server (`/api/ads/public/…`, with `X-Tenant`) and answers with its status, body,
`Cache-Control` and `Vary`: `GET /_ads/floors` (the floors for the viewer's pricing tier), `GET /_ads/currency.json` and
`POST /_ads/analytics` (a sampled auction report, at most 8 KB, sent on as JSON). Only these paths are forwarded (with the house ones below); the
reader's cookies and other headers are not, only the CDN's country header (`Site:Ads:ForwardHeaders`, which the floors depend on).
Without an Ads Server, or with `Site:Ads:Enabled` off: 404; an Ads Server that fails: 503. The page's policy lists our Prebid
Server's origin (`prebid.pbsUrl`) in `connect-src`, for one that is not https.

**House ads.** Three more calls go the same way, for the Ads Server's own campaigns (sponsorships and house CPM campaigns):
`POST /_ads/house` (which slots of the page show a house ad; the Ads Server answers `private, no-store`, kept, with its `Vary`),
`POST /_ads/house-events` (the `shown` and `click` counts, sent with `sendBeacon`; its 204 passes through) and
`GET /_ads/media/{id}` (a house creative's picture). The two posts are at most 8 KB (413). The picture's id is a whole number from 1
up (`{id:int}`); any other address is not forwarded and answers 404. A picture is passed on as bytes with its own content type,
`Cache-Control` and `Vary`. The Ads Server may answer a picture with a redirect (to Storage's public address): the site follows it
on the server, only when it points to the gateway's own origin (`Site:ApiBaseUrl`: same scheme, host and port), up to three
times. When Storage's public address (`/api/storage/public/…`) itself redirects to the store that holds the file (S3 and the like),
the reader gets that 302 with Storage's `Cache-Control` (`no-store` without one), as for the pictures of an article; the site never
asks the store itself. Any other target answers 502. The country header is passed as for the floors,
the reader's cookies are not. The default page policy already allows what they need (`img-src 'self'` and `connect-src 'self'`).

**Ads in videos.** On a page with ads, each [video player](#video-player) gets the address of its ad plan and of its report, so the Ads
Server decides which ads play in it. Nothing plays until **Video ads** is turned on in the Ads Server (off by default: the plan's answer is then
204, no ads), and a page without ads (so also a site without the Ads Server) keeps its players and its policy exactly as they were.

- `data-ad-plan-src` is `/_ads/plan?section=&lang=&post=&duration=&page=`: the post's section term, language and public id, the page's https
  address, and the video's length when the page's JSON-LD gives it (`VideoObject` with the same `contentUrl` and an ISO 8601 `duration`).
  Without a length the Ads Server uses its rules for a video of unknown length. A video with its own ad plan (`adPlan` or `adPlanSrc` in its
  inline options, which the video editor saves) keeps it.
- `data-report-url` is `/_ads/video-events`. Without consent the player reports only the impressions and clicks of our own ads.
- One small script passes the viewer's answer in the consent tool (IAB TCF, `__tcfapi`) to the players, and again when it changes (`setConsent`). Google's
  video ads need the consent its own ads need (vendor 755, purpose 1, and 2, 7, 9 and 10 by consent or legitimate interest), or a tool that says GDPR
  does not apply. No consent tool, or no answer yet, is no consent: our own ads still play.

Two calls go to the Ads Server like the ones above: `GET /_ads/plan`, with only the plan's own parameters (`section`, `lang`, `post`, `duration`,
`device`, `page`) and the country header; its 204 passes through and every answer is `private, no-store`. And `POST /_ads/video-events`, at most 32 KB (413).

The tags the Ads Server gets (for the contextual signals it gives the bidders) are the names of the tag pages the post links to with its keyword links, at most 10, each cut to 40 characters, without empty or repeated ones (and none: no `tags` at all). They are part of the page's cache key, so an edit of the post's tags is used by the next answer.

## Templates

A tenant with the **SiteTemplates module** (`ModularBlazor.Module.SiteTemplates`) lays out its home, section, tag, author and post
kind pages, and posts without a design, as rows of regions: the page's own list (on a post page, the article), fixed lists (latest, a section, a post kind, a concept or the page's own posts), the Widgets areas and
plain text. Site asks for the template once per page and Content for each list.

- **No template, no change:** without the module or a template for that kind of page, the page is byte for byte the
  built-in one. `Site:Templates:Enabled` (`false`) turns templates off.
- **A post shows once:** a list skips what a region above it showed.
- **The page's own posts** (source `page`): one template serves every section, so a list can take the newest posts of the
  section, topic, author or post kind the reader is on. It takes them from the first page of the main list, which then
  goes on without them; a section with few posts may leave the main list empty, and its row out.
- **A section's own template:** a section can have one instead of the default of all section pages. The module answers with all of
  them at once, so there is still one request, kept per language. A sub-section uses the default, not its section's.
- **Page 2 and later** keep the main list and the sidebar areas.
- **Fail open:** a failing module leaves its last answer or the built-in page; a fixed list that fails, is empty or whose
  section or concept is gone leaves its region out, and the rest of its row takes the space.
- With a template, a Widgets area shows only where the template places it.
- **Author and post kind pages** have no widget areas. An author's photo, biography and links stay above the rows.
- **A post without a design:** other lists never repeat the post itself; its AMP page keeps one column, and a designed
  post keeps its design.

## Tournaments

A tenant with the **Tournament module** (`ModularBlazor.Module.Tournament`) can show its published tournaments. Off by default:
`Site:Tournaments:Enabled=true`. Three pages, in the language folder like the other lists (`Site:Tournaments:Prefix`, default `tournaments`):

| Address | Page |
|---|---|
| `/{lang}/tournaments[?page=]` | the published tournaments, 20 a page |
| `/{lang}/tournaments/{id}` | one tournament: table(s), knockout bracket, fixtures and teams |
| `/{lang}/tournaments/{id}/teams/{teamId}` | a team's place and matches |
| `/{lang}/tournaments/{id}/matches/{number}` | one match: teams, score, kickoff, goals and cards, with its own `SportsEvent` data; the score of each match on the tournament page links here |

Site reads the module's anonymous `GET /api/tournament/public/tournaments[/{id}[/teams/{teamId}|/matches/{number}]]?lang=&digits=` (tenant in `X-Tenant`)
and wraps its finished HTML in a page: right to left for Arabic (logical CSS only, so tables and the bracket mirror), no script, the
page's own CSP. A fragment that could run script is dropped, as with widgets. Team names in the fragments become links to the team page, and the score of a match whose two teams are known links to its match page (a bye or a match still waiting for its teams has none).
**Match reports.** A post at an address under `Site:Tournaments:ReportPrefix` (default `match-reports`, the URL prefix of the
`post.match-report` kind; empty switches it off) shows a small card at the top of its page: the two teams with the score and the
tournament as a link to its page. The site asks the Tournament module for the match that links the post (one extra request on
those pages only); when the module does not know the post or cannot answer, the page is shown without the card. Not on AMP pages.

`Site:Tournaments:ArabicDigits=true` asks for Arabic-Indic digits on Arabic pages. A draft, an unknown id or a missing module is a 404;
a module that fails is a 503. Answers are revalidated every time (a result must show at once). A tournament page carries JSON-LD: a schema.org `SportsEvent` (name, sport, start and end date, language, address) and a `BreadcrumbList`; each match the module has scheduled (a kickoff, both teams known; at most 200 a page) is a `SportsEvent` of its own, with `homeTeam`, `awayTeam`, `startDate` (UTC) and the tournament as `superEvent`; a match without a kickoff has none. A module without the `matches` field (an older one) gives the page as before. Sitemap entries for tournaments are written by Module.Seo.

## Module pages (any module)

A module with an anonymous public API can have pages on the site without Site knowing it. Off until configured, one entry per module:

```json
"Site": { "ModulePages": { "realestate": { "Enabled": true, "Prefix": "properties", "Api": "api/realestate/public/pages",
  "Titles": { "ar": "العقارات", "en": "Properties" } } } }
```

Every address `/{lang}/{prefix}[/…]` (any depth, `?page=` and the module's own query) is answered by
`GET {Api}?lang=&base=&path=&page=&query=` (tenant in `X-Tenant`; `base` is the folder, `/ar/properties`, for the addresses in the HTML; `path` is what follows the prefix, `query` the query without `lang` and `page`).
The module answers JSON: `{ title, description?, section?, html, canonical?, previous?, next?, noindex?, breadcrumbs?: [{ name, path }], jsonLd?: [ object ] }`.
Addresses in it are relative to the folder (`/12`, `?page=2`); anything with a scheme, a host or `//` refuses the page. Site draws the frame
(language, direction, head, canonical, previous/next links, a `BreadcrumbList`, the module's JSON-LD with `<` escaped), no script, the page's own
CSP, revalidated every time. HTML that could run script is refused; a plain `<form method="get" action="/…">` to the site is allowed (a search; an optional `class="…"` and `id="…"` after the action, no other attribute), and the page may show images from the site and https. A 404 (or 401) from the module is a 404, anything else that is not 200 is a 503.
The address is canonical or redirected (`/EN/Properties/` → `/en/properties`). Tournaments keep their own, older pages.

**Forms that post** (`"AcceptForms": true` on the module's entry; off by default). The module's HTML may then hold
`<form method="post" action="{folder}/…">`, an address inside its own folder and nothing else (`formaction` and the like stay refused).
Site accepts `POST /{lang}/{prefix}/…` only as a plain `application/x-www-form-urlencoded` form from the site's own pages (a browser's `Origin` or
`Sec-Fetch-Site` naming another site: 403), at most 16 KB, 30 fields, 64 characters a name, 2000 a value (over: 400, nothing cut), and forwards it to
`POST {Api}?lang=&base=&path=` with the JSON body `{ "fields": { "name": "value" } }`, tenant in `X-Tenant`. **Nothing else of the reader's request goes
along**: no cookies, no headers, no address. The module answers a page in the same JSON, plus an optional `status` (200, 400, 429 or 503): a
thank-you page, or the form again with what to fix. The answer is never cached and never indexed (`noindex`); 404 or 401 from the module is a 404, any
other status than 200 from it a 503. Spam (a hidden field, a cap per hour) is the module's to handle: Site keeps no state.

## Widgets

A tenant with the **Widgets module** (`ModularBlazor.Module.Widgets`) gets boxes in its pages: a sidebar on the home, section, tag and
post pages, a list after the home page's posts, and a list (such as related posts) after a post's body. For each page Site asks the
module `GET /api/widgets/public/page?kind={home|section|tag|post}&lang=&post=&section=` (anonymous, `X-Tenant`) and gets finished,
script-free HTML fragments for the page's areas (`home.sidebar`, `home.after-list`, `section.sidebar`, `tag.sidebar`, `post.sidebar`,
`post.after-body`). The module's settings (which widgets, in which areas) are its own; Site only places them.

- **The site's own pages** (home, section, tag, and a post without a design) get two columns from 48rem up (the sidebar is the
  second column; below that it follows the content), with logical properties, so Arabic mirrors. The CSS is added only to a page
  that has widgets: **a page without widgets is byte for byte the page without the module.**
- **A designed post** keeps its design. Where the design has a `widget-area` block for `post.sidebar` or `post.after-body`
  (`<div class="mud-widget-area" data-widget-area="…">`), that area's widgets go there; a block whose area has none is taken
  out. Without an `after-body` block, `post.after-body` goes just before `</body>`, unless the design already lists related
  posts (Module.Seo's `seo-related`, the designer's `related-links` block or a `data-widget="related"` widget). A sidebar
  shows only where the design has its block.
- **The AMP page** keeps one column: only `post.after-body`, never the sidebar (a design's sidebar block is taken out).
- **Every fragment is checked here** whatever the module sent: one with a script, style, frame, form, comment, event handler or
  `javascript:` address, or over 20,000 characters, is dropped.
- **Widgets fail open**, like ads: without the module (404 or 401 at its route), with `Site:Widgets:Enabled` off, or when it fails,
  the page is served as without widgets, never a 503. After a failure the page's last answer on this replica is used (none: no
  widgets) and the module is asked again after 10 seconds. Answers are cached like Content's, and `widgets.changed.v1` gives the
  tenant a new stamp, so a change shows at once.

## Newsletter sign-up

With the **Audience service** (`ModularBlazor.Module.Audience`) and `Site:Audience:Enabled` a tenant's site has four server-rendered pages, in Arabic or English
(the folder, else the browser's language), never indexed, never cached, with `Referrer-Policy: no-referrer` and a Content-Security-Policy
of their own (`default-src 'none'`, the page's one script by nonce, `connect-src 'self'`):

- `/newsletter`: the sign-up form. **Two separate boxes, neither ticked**: the newsletter, and (only after the first is ticked) the use
  of the email as an anonymous ad ID (UID2). The texts are read from the service (`GET /api/audience/public/wording`), so a reader
  agrees to exactly what the service records; the form sends back the wording `version` it showed and the service refuses (409) an older one.
  The answer is always "check your email", whether or not the address was known.
- `/newsletter/confirm?token=`: the link of the confirmation mail. **A button, not the page load**, so a mail scanner that opens links
  confirms nobody.
- `/newsletter/unsubscribe?token=`: the footer link of every mail: unsubscribe, or only stop the ad ID.
- `/newsletter/ad-id?token=`: stop using the email as an ad ID only. Both opt-out pages link to the UID2 operator's opt-out page
  (`Site:Audience:Uid2OptOutUrl`) when it is set.

The pages' script calls the site's own origin: `POST /_audience/subscribe` and `GET /_audience/confirm`, `POST /_audience/unsubscribe`,
`POST /_audience/withdraw-ad-id` (the last three with `?token=`), which Site forwards to the Audience service with `X-Tenant`. Only
those four paths; the reader's cookies and other headers are not sent, only the reader's address in `Site:Audience:ClientIpHeader`
(the last `X-Forwarded-For` entry, else the connection's) for the service's per-client limit; set the same header name in the service's
`Audience:ClientIpHeader` and let your front end strip it from outside requests. A sign-up is at most 2 KB (413). Nothing is cached and
nothing is logged here: no email, no token. **Ad-ID record:** when the ad-ID box was ticked the page's script keeps, in the browser's `localStorage` (`mudtail.audience.v1`, first-party), the base64 SHA-256 of the normalised email as `pending`; it becomes `active` only when the confirmation on this same browser succeeds with the ad-ID consent, and the unsubscribe/withdraw buttons delete it and any stored UID2 token. The hash is made in the browser and is sent to no server of ours; MudTail's ads plugin reads the record. A confirmation opened on another device finds no pending record and so makes no ad ID. After a confirmation, an opt-out or a withdrawal the page fires the DOM events
`audience:confirmed` (`{ newsletter, adId, wordingVersion }`), `audience:unsubscribed` and `audience:ad-id-withdrawn`, for the page's
ad-ID script (the MudTail wiring of the next change) to start or clear its identifier.

While it is on, the pages' addresses win over a section or post called `newsletter`. The feature is **off until `Site:Audience:Enabled` is `true`**, and should stay off until the consent wording (a draft in the Audience
module) has been approved by a lawyer. Without the Audience service the sign-up page and the four calls answer 404; a service that fails: 503.

## Gateway and tenants

The platform needs no route at the root. The gateway rewrites the **site's host names** to this module:

| On the site host | Goes to |
| --- | --- |
| `/_content/**` | unchanged, to the WebApi (the stylesheets designed pages link; see [below](#stylesheets-of-designed-pages)) |
| `/api/storage/public/**` | unchanged, to the WebApi (public images of designed pages) |
| `/api/storage/links/**` | unchanged, to the WebApi. On Storage's local disk, a public image redirects to this path on the same host name |
| everything else, `/{path}` | the WebApi at `/api/site/web/{path}`, query kept |

On every site route the gateway **removes a client's `X-Tenant` header**, so the host name alone chooses the tenant. It
keeps `X-Forwarded-Host` and `X-Forwarded-Proto` (YARP's default). Do not expose other `/api` routes on a site host
unless you mean to. In YARP's Aspire configuration:

```csharp
yarp.AddRoute("/{**catch-all}", webApi).WithMatchHosts(siteHosts).WithOrder(-1)
    .WithTransformPathPrefix("/api/site/web")
    .WithTransformRequestHeaderRemove("X-Tenant");
yarp.AddRoute("/_content/{**catch-all}", webApi).WithMatchHosts(siteHosts).WithOrder(-2);
foreach (var path in new[] { "/api/storage/public/{**catch-all}", "/api/storage/links/{**catch-all}" })
    yarp.AddRoute(path, webApi).WithMatchHosts(siteHosts).WithOrder(-2)
        .WithTransformRequestHeaderRemove("X-Tenant");
```

**The order values must stay below every other route's.** A route without an order has order 0, and the lower order
wins even over a route that names a host. With positive orders next to the platform's `/{**catch-all}`, no site route
is used: pages answer 401 and the whole WebApi is reachable on the site's host name.

Public images need Module.Storage with
[pull request 6](https://github.com/soft-square-net/ModularBlazor.Module.Storage/pull/6). Earlier versions redirect
readers to the host name the WebApi replica saw, which behind a gateway is an internal one.

Add each site host name to its tenant's **Hosts** on the Tenants page. The platform resolves the tenant from that.
Links inside the default template are paths from the site's root, so they work on every host name.

### Stylesheets of designed pages

ContentDesigner's default `Stylesheets` are `/_content/soft.square.net.UI.MudTail/css/...`. From Platform
1.0.0-preview.17 the **WebApi serves them**: `/_content/{packageId}/**` answers anonymously with the files of the
active version of a public client module, UI.MudTail among them. Send `/_content/**` on the site hosts to the WebApi
unchanged (above), to the pool that runs the client-modules module; another pool answers 401 there. Nothing is copied
by hand: uploading or rolling back UI.MudTail on the `/client-modules` page changes the sites' stylesheets at once.

With Platform 1.0.0-preview.11 to .16, the Blazor web client host serves the two default stylesheets instead: route
`/_content/soft.square.net.UI.MudTail/css/**` on the site hosts to it. That copy is deprecated and goes in a later
release. Details: the platform's hosting guide, "Public site stylesheets".

To check a site, request both default stylesheets on a site host without signing in: each answers `200` with
`Content-Type: text/css`.

### Stylesheets of list pages

Pages that list posts (home, section, tag, author and post kind pages, and a post laid out by a template) load the same two
stylesheets (`Site:ListStylesheets`), so a list display's spacing, sizes, colors and columns show there as on a designed
post. Each list item is a `data-mb-page` of its own: a card's columns follow the width of the card, not of the window. The
site's own style comes after them and keeps the page's fonts, width and light or dark background; on a dark page it also
gives the theme's colors dark values. Without the stylesheets (an empty setting, or a host that does not serve them) the
lists keep the site's plain look.

### A newspaper's own look

`Site:BrandFolder` names a folder on the host's disk with one folder per tenant (its id). Every page that has the site's
header shows what is there; each file is optional, and a change shows on the next page:

| File | Shown |
| --- | --- |
| `logo.svg` (or `.png`, `.webp`) | Before the site's name in the header. An SVG may follow the reader's dark setting itself (`prefers-color-scheme`) |
| `logo-dark.svg` (or `.png`, `.webp`) | In the footer, which is always dark; without it, `logo` |
| `favicon.svg` (or `.png`, `.ico`) | The browser tab's icon |
| `brand.css` | Loaded after the page's own styles, so it wins. Set `--site-brand`, `--site-sans`, `--site-display`, `--mud-palette-primary` and their dark values there |

The files are served at `/_brand/{file}` on the site's hosts, so `brand.css` names its fonts and pictures by file name alone
(`.css`, `.svg`, `.png`, `.webp`, `.ico`, `.woff2`). The site's name comes from Module.Seo's publication profile. AMP pages,
error pages and posts with `Site:PostFrame` = `false` have no brand. With several replicas, each needs the folder.

### Other settings for designed pages

- `ContentDesigner:SiteBaseUrl`: the site's address, `{tenant}` allowed ([canonical links](#canonical-links)).
- `ContentDesigner:AssetUrlTemplate`: `/api/storage/public/{tenant}/{id}`, with the images in a public Storage folder.
  Anyone who has a file's id can read it there, even before the post is published.
- `ContentDesigner:ServiceAuthority`, `ServiceClientId` and `ServiceClientSecret`, and in **each tenant** a
  `dynamicfields.read` grant for that client: needed for JSON-LD on public pages.

## Settings

Set them on the Host Modules page.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Site:ApiBaseUrl` | empty | The gateway's address, for Content and ContentDesigner. **Required**: pages answer 503 until it is set. It must not be a site host name |
| `Site:PublicBaseUrl` | empty | The site's absolute address for the sitemap and robots.txt, and its port for the absolute links on Module.Seo's primary host; `{tenant}` is replaced. Empty: the request's host when it is one of the tenant's hosts, else the tenant's first host |
| `Site:ReadersApiUrl` | empty | The Readers service's address. When set, the site's hosts answer `/.well-known/assetlinks.json` and `/.well-known/apple-app-site-association` from it, with the host in `X-Readers-Site` and no redirect, so the site's links open in its apps (Readers' `Readers:Apps:{tenant}`). Empty: both answer 404 |
| `Site:DefaultCulture` | `en` | The default language without Module.Seo; also the language of error pages when the browser names none |
| `Site:Languages` | `en,ar` | The site's languages (folders) without Module.Seo |
| `Site:ListDisplay` | `card` | The display Content renders list items in |
| `Site:ListStylesheets` | MudTail's core and editorial CSS | The stylesheets of the pages that list posts, comma separated; empty: none. Paths on the site's own host ([below](#stylesheets-of-list-pages)) |
| `Site:PostFrame` | `true` | Post pages have the site's header, footer and dark colors |
| `Site:BrandFolder` | empty | A full path on the host's disk: the [brand](#a-newspapers-own-look) of each tenant is in `{folder}/{tenant id}`. Empty: the plain look |
| `Site:ListPageSize` | `20` | Posts per list page |
| `Site:CacheSeconds` | `60` | How long an answer is kept at most. `0` turns the cache off |
| `Site:StampCheckSeconds` | `2` | How often each replica looks for a publication change |
| `Site:CacheSizeMegabytes` | `64` | The cache's size limit (read at start) |
| `Site:BrowserCacheSeconds` | `0` | `0`: browsers and CDNs check every time (ETag, 304). Above it, they may serve a page that long after a takedown |
| `Site:RequestTimeoutSeconds` | `10` | For Content and ContentDesigner (read at start) |
| `Site:Formats:Consent` | `contextual` | The reader-formats mode of a tenant Module.Readers sent none for: `off`, `contextual`, `personalized`, `measure` |
| `Site:Formats:Exploration` | `10` | Percent of consented readers shown another allowed format (0 to 50), for such a tenant |
| `Site:Formats:Allowed` | the five starters | Format keys, separated by commas, for such a tenant |
| `Site:Formats:BeaconUrl` | empty | Readers' beacon, e.g. `https://readers.example.com/v1/formats/beacon`. Empty: nothing is ever sent |
| `Site:Tournaments:Enabled` | `false` | `true`: the [tournament pages](#tournaments) (`Prefix` `tournaments`, `ArabicDigits` `false`) |
| `Site:Widgets:Enabled` | `true` | `false`: no tenant's pages show [widgets](#widgets), whatever its Widgets module says |
| `Site:Templates:Enabled` | `true` | `false`: every page keeps the built-in layout, whatever the SiteTemplates module says |
| `Site:Ads:Enabled` | `true` | `false`: no tenant's post pages show [ads](#display-ads), whatever its Ads Server says (`/ads.txt` is still served) |
| `Site:Ads:PluginUrl` | `/_content/soft.square.net.UI.MudTail/js/plugins/mudtail.ads.site.js` | MudTail's ads plugin (site edition). A path on the site (`/…`) only: the policy allows `'self'`; anything else is ignored |
| `Site:Audience:Enabled` | `false` | Turns the [newsletter pages](#newsletter-sign-up) and their four calls on. Keep it off until the consent wording is approved |
| `Site:Audience:ClientIpHeader` | `X-Client-IP` | The header the reader's address is sent in to the Audience service (its `Audience:ClientIpHeader` must be the same). Empty: not sent |
| `Site:Audience:PrivacyUrl` | empty | The privacy policy linked from the form: a site path (`/privacy`) or an https address. Empty: no link |
| `Site:Audience:Uid2OptOutUrl` | empty | The UID2 operator's opt-out page, linked from the opt-out pages (https). Empty: no link |
| `Site:Ads:ForwardHeaders` | `CF-IPCountry`, `CloudFront-Viewer-Country`, `X-Vercel-IP-Country`, `X-Country-Code`, `X-Geo-Country` | Request headers passed on to the Ads Server with the header-bidding calls (the viewer's country); nothing else of the request is |

## Caching

Answers (addresses, redirects, "not here", rendered views, "no design", sitemap pages) are cached in memory, apart per
tenant and language. Each tenant has one **stamp** in the module's database, and the stamp is part of every cache key.
`content.post-published.v1`, `content.post-updated.v1`, `content.post-unpublished.v1` and
`contentdesigner.design-*.v1` and `dynamicfields.display-published.v1` (Content draws lists and formats with those
displays) give the tenant a new stamp, and so does `readers.site-settings-changed.v1` when its reader formats change. That retires everything of the tenant at once, including
redirect sources and the sitemap.

- **Several replicas:** only one replica of a pool receives each event. The stamp is in the database, so the others see
  it within `StampCheckSeconds`.
- **A lost or late event:** an answer lives at most `CacheSeconds`.
- **A stamp that cannot be read:** the cache is bypassed.
- Failures are not cached, and an expired answer is never served when the source fails.

ContentDesigner also caches rendered pages (`ContentDesigner:RenderCacheMinutes`, 10 by default). It announces no
event for edits to a block template or for setting changes, so those can take that long. Versions before
[ContentDesigner pull request 17](https://github.com/soft-square-net/ModularBlazor.Module.ContentDesigner/pull/17)
may also keep a new translation or address that long. A takedown is never delayed: ContentDesigner asks Content first.

The module also records which posts were taken down, so that their AMP addresses answer 410. A post taken down before
the module was installed answers 404 there. Its page address still answers 410, because Content knows it.

## Canonical links

The default template's canonical link is the post's address on the site, and its AMP link (only when AMP is on) is
`/amp` followed by that address. A designed page carries ContentDesigner's own links. With ContentDesigner pull request 17,
set `ContentDesigner:SiteBaseUrl` to the site's address and both point here. Earlier versions link to the APIs.

## Layout and building

```
src/WebApi.Modules.Site.Core/             the cache stamp and the takedown record
src/WebApi.Modules.Site.UseCases/         ISiteSource, the cache, the pages, the default template, the sitemap, the event handler
src/WebApi.Modules.Site.Infrastructure/   the Content source over HTTP, SiteDbContext, tenant migrations (four providers)
src/WebApi.Modules.Site.Web/              IRuntimeModule and the anonymous routes: the pages (GET and HEAD /api/site/web/{**path}),
                                          /api/site/web/_ads/* and /api/site/web/_audience/*
tests/                                    unit tests (UseCases) and integration tests (SQLite, a fake gateway, a test server)
```

The platform packages come from the soft-square-net GitHub Packages feed. Restoring them needs a personal access token
(classic) with `read:packages` in the environment variable `GITHUB_PACKAGES_TOKEN`. The platform version is pinned in
`global.json`: 1.0.0-preview.20 or later, for `IEnvironmentIndexing`.

```bash
dotnet build ModularBlazor.Module.Site.slnx
```

```bash
dotnet test ModularBlazor.Module.Site.slnx
```

After a model change, add a migration for every provider with the platform's script:

```powershell
./src/WebApi/scripts/Add-Migration.ps1 -Project <this repo>/src/WebApi.Modules.Site.Infrastructure -Name <Name> -MigrationsDir Data/Migrations -Namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Data.Migrations
```

## Installing

Zip the build output of `WebApi.Modules.Site.Web` (`bin/Release/net10.0`). Upload it on the Host Modules page and
activate it: the tenant migration `Initial` runs per tenant. Then set `Site:ApiBaseUrl`, give the tenants their site
host names and add the gateway routes above. Content must be installed; ContentDesigner is optional. For local
development, load the build folder with `Modules:Local:site`.
