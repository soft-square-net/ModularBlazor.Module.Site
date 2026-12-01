# ModularBlazor.Module.Site

[العربية](README.ar.md)

Site: the public website of a [ModularBlazor](https://github.com/soft-square-net/ModularBlazor.Platform) tenant, as a
runtime module. Pages are rendered on the server as plain HTML: no Blazor, no sign-in, no client module.

## What it serves

Paths as a reader sees them on the site's host name:

| Path | Answer |
| --- | --- |
| `/{prefix}/{slug}` | The published post at that address. The prefix may hold slashes. Matching is exact, case included. 301 when the address moved, 410 when the post was taken down, 404 otherwise |
| `/amp/{publicId}/{slug}` | The post's AMP page. `slug` is the last segment of that language's address. The slug decides the language. An earlier or wrong slug gets a 301 to the right one |
| `/sitemap.xml` | Every published address, with `hreflang` alternates. Above 500 posts it is an index of `/sitemap-1.xml`, `/sitemap-2.xml`, ... |
| `/robots.txt` | Allows everything and names the sitemap |

`?lang=` asks for a language. It is kept on redirects. An address needs a prefix and a slug, so `/` is a 404: the
module has no home or section pages. A post prefix of `amp` clashes with the AMP route for addresses of exactly three
segments.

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

The site does not learn a post's own language from Content. It uses the translation that was served. Otherwise it
picks one that fits the script of the text: `Site:DefaultCulture` when that is written in the same direction, else
Arabic or English. A left-to-right post that is not in the default language is therefore labelled with the default
one.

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
| `Site:PublicBaseUrl` | empty | The site's absolute address for the sitemap and robots.txt; `{tenant}` is replaced. Empty: the request's host when it is one of the tenant's hosts, else the tenant's first host |
| `Site:DefaultCulture` | `en` | See above; also the language of error pages when the browser names none |
| `Site:CacheSeconds` | `60` | How long an answer is kept at most. `0` turns the cache off |
| `Site:StampCheckSeconds` | `2` | How often each replica looks for a publication change |
| `Site:CacheSizeMegabytes` | `64` | The cache's size limit (read at start) |
| `Site:BrowserCacheSeconds` | `0` | `0`: browsers and CDNs check every time (ETag, 304). Above it, they may serve a page that long after a takedown |
| `Site:RequestTimeoutSeconds` | `10` | For Content and ContentDesigner (read at start) |

## Caching

Answers (addresses, redirects, "not here", rendered views, "no design", sitemap pages) are cached in memory, apart per
tenant and language. Each tenant has one **stamp** in the module's database, and the stamp is part of every cache key.
`content.post-published.v1`, `content.post-updated.v1`, `content.post-unpublished.v1` and
`contentdesigner.design-*.v1` give the tenant a new stamp. That retires everything of the tenant at once, including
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

The default template's canonical link is the post's address on the site, and its AMP link is
`/amp/{publicId}/{slug}`. A designed page carries ContentDesigner's own links. With ContentDesigner pull request 17,
set `ContentDesigner:SiteBaseUrl` to the site's address and both point here. Earlier versions link to the APIs.

## Layout and building

```
src/WebApi.Modules.Site.Core/             the cache stamp and the takedown record
src/WebApi.Modules.Site.UseCases/         ISiteSource, the cache, the pages, the default template, the sitemap, the event handler
src/WebApi.Modules.Site.Infrastructure/   the Content source over HTTP, SiteDbContext, tenant migrations (four providers)
src/WebApi.Modules.Site.Web/              IRuntimeModule and the one anonymous route, GET and HEAD /api/site/web/{**path}
tests/                                    unit tests (UseCases) and integration tests (SQLite, a fake gateway, a test server)
```

The platform packages come from the soft-square-net GitHub Packages feed. Restoring them needs a personal access token
(classic) with `read:packages` in the environment variable `GITHUB_PACKAGES_TOKEN`. The platform version is pinned in
`global.json`.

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
