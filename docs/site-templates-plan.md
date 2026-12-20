# Plan: a Site Templates module for the public site's pages

Status: decisions 1-6 accepted as recommended, 2026-12-20. No code yet. "View" means a Dynamic Fields **display**.

## The goal

Let editors decide how the public site's own pages are laid out: which blocks a page has, which posts each shows, through
which view, and where the widgets go.

## Today

- Module.Site draws the home, section, tag, author and post-kind pages with one built-in template: a heading, one list and
  a sidebar.
- Each list item is already drawn through a view. Content returns its HTML
  (`/api/content/public/lists/{language}…?display=&heading=`), but one setting, `Site:ListDisplay`, covers every list.
- Widgets sit in six fixed areas (`home.after-list`, `home.sidebar`, `section.sidebar`, `tag.sidebar`, `post.sidebar`,
  `post.after-body`).
- Designed posts are drawn by ContentDesigner.

So a template needs no new way to draw a view. It says **which lists to ask for, and where to put them**.

## Proposed shape

A new runtime module, `ModularBlazor.Module.SiteTemplates` (module id `sitetemplates`).

- It holds one **template per page kind** and tenant: `home`, `section`, `tag` first.
- A template is a list of **rows**. A row has one to three **regions**, each with a width in twelfths. On a phone, regions
  stack in order; the layout uses logical properties, so Arabic mirrors.
- A region is one of:

| Region | What it shows | Settings |
| --- | --- | --- |
| `main` | the page's own list, with paging (exactly one per template) | view, items per page |
| `posts` | a fixed list: latest, a section, a post kind or a concept | source, view, number of items, title per language |
| `widgets` | one of the Widgets module's existing areas of that page kind | area |
| `text` | a heading and plain text | title and text per language |

- Module.Site asks for the template once per page (`GET /api/sitetemplates/public/page?kind=&lang=`, anonymous), as it
  asks Widgets, then asks Content for each list and writes the HTML.
- **No module, no template or a failure: the page is byte for byte what it is today.**

The template never holds HTML, CSS or script. Text is encoded by Site.

## Decisions (accepted)

1. **Where it lives.** A new module. Not in Widgets (boxes, not page layout) and not in Site (which has no
   admin pages of its own for layout).
2. **How free the layout is.** Rows of one to three regions. A free grid or a drag-and-drop canvas costs much
   more and can come later on the same model.
3. **Saving.** Like Widgets, one versioned settings document per tenant, with history and restore. A save
   names the version it was based on. No draft and publish step at first: the preview comes before saving.
4. **Repeated posts.** A post shows once per page. `posts` regions skip what an earlier region showed.
5. **Page 2 and later.** Only `main` and the sidebar widgets; the other regions are for the first page.
6. **Designed posts.** Untouched. ContentDesigner stays in charge of them.

## Phases

One pull request each. The public site does not change until a tenant saves a template.

| Phase | Work | Done when |
| --- | --- | --- |
| 1. Module | New repository from `platform-module-ca`: model, validation, versions, admin API, public API, `sitetemplates.changed.v1` | API tests pass for every rule; the module installs into a running host |
| 2. Site draws it | Module.Site reads the template (fail open, cached, new cache stamp on the event) and draws home, section and tag pages | with no template, today's pages match byte for byte; Arabic and English golden pages for a template |
| 3. Editor | Admin pages: rows and regions as forms, view and source pickers, preview, history | an editor builds a home page without JSON; checked in the browser, right to left and on a phone |
| 4. More pages | Author and post-kind pages; then the post without a design | the same checks for each |

The Arabic demo gets the module after phase 3.

## Rules

- At most 12 regions per template and 20 items per `posts` region.
- A view a post kind lacks falls back to Content's starter view, as today.
- A source that no longer exists (a deleted section) leaves its region out; the rest of the page shows.
- Head values, feeds, breadcrumbs and canonical links stay as they are. The JSON-LD item list is the `main` list only.

## Risks

| Risk | Guard |
| --- | --- |
| Many list requests per page | the region limit, Site's existing cache, requests sent together |
| A slow or failing list | that region is left out; `main` failing answers as it does today |
| A view looks unstyled on a list page | check which display styles the site's own CSS carries before phase 2 |
| Two places set the sidebar | a template places Widgets' areas; it never holds widgets itself |

## To confirm while building

- Which view styles the built-in template's CSS and content security policy already allow.
- Whether Content's lists can exclude posts already shown, or Site must ask for extra items and drop repeats.
- Whether section and concept pickers can use the Taxonomies and Keywords lookups the admin pages already have.

Read from Module.Site `main` (`d2e4c49`): the README, `SitePages.ListPageAsync`, `IWidgetsSource`; Content's `ListPublic`;
Widgets' areas. Nothing was run.
