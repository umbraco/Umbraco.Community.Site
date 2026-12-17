# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

This is the Umbraco Community Website - a replacement for [community.umbraco.com](https://community.umbraco.com). It's a **multi-tenant** ASP.NET Core application built on Umbraco CMS with a Vite-powered frontend, featuring Sessionize event integration and aggregated community content feeds (blog posts, calendar). (Release tracking used to live here too but has been extracted to a separate releases site.)

**Multi-tenancy**: The site runs multiple tenants from a single Umbraco instance, each with its own root content node. All content lookups (e.g., site settings, 404 pages, navigation) must be resolved **relative to the current request's content tree** — never assume a single root or use hardcoded paths. Traverse ancestors or use the current request's root node to find tenant-specific content.

## Documentation

The repo carries a small library of conceptual and operational docs alongside the code:

- **[docs/primers/](docs/primers/)** — concept-oriented overviews that give the lay of the land for an area (frontend, backend, multi-tenancy, backoffice, caching, integrations, content modelling, and SEO are all written). Start with [`getting-started.md`](docs/primers/getting-started.md) if you're new to the codebase.
- **[docs/tutorials/](docs/tutorials/)** — short, focused deep dives on specific problems we've hit and how we solved them. Split into [`foundations/`](docs/tutorials/foundations/) (standalone patterns) and [`refinements/`](docs/tutorials/refinements/) (improvements layered on a foundation).
- **[docs/BUILDING_PAGES.md](docs/BUILDING_PAGES.md)** and **[docs/BUILDING_BLOCKS.md](docs/BUILDING_BLOCKS.md)** — how-tos for adding new pages and content blocks.
- **[docs/LESSONS_LEARNED.md](docs/LESSONS_LEARNED.md)** — workflow gotchas (Umbraco upgrades, schema management, urgent fixes).
- **[CODE_CONVENTIONS.md](CODE_CONVENTIONS.md)** and **[ACCESSIBILITY.md](ACCESSIBILITY.md)** — coding standards and WCAG conformance notes.

Planned-but-unwritten primers or tutorials live as stub files directly under the relevant folder — a `> **Status:** Planned` callout at the top plus a "what this will cover" sketch (e.g. `docs/tutorials/foundations/postcss-mixin-for-design-tokens.md`). When picking one up to write, expand the existing stub in place rather than creating a new file.

## Solution Structure

The solution consists of 10 projects (uses Central Package Management via `Directory.Packages.props`):

- **UmbracoCommunity.Web.UI** - Main web application (startup project)
- **UmbracoCommunity.Web** - Core business logic, features, controllers, view models
- **UmbracoCommunity.StaticAssets** - Frontend assets built with Vite (TypeScript, Lit web components)
- **UmbracoCommunity.Extensions** - Umbraco backoffice extensions (Razor Class Library with TypeScript client in `Client/` folder)
- **UmbracoCommunity.BlockRestrictions** - Block-level content restrictions (Razor Class Library with EF Core migrations and backoffice client in `Client/` folder)
- **Umbraco.Community.NotFoundTracker** - 404 tracking with ignore rules and a dashboard (Razor Class Library with EF Core migrations and backoffice client in `Client/` folder)
- **UmbracoCommunity.BlogAnnouncements** - Discord blog-post announcement pipeline (detection, delivery, tracking store) and its dashboard (Razor Class Library with EF Core migrations and backoffice client in `Client/` folder). The dashboard's *Suppress* action (Posts tab or post details; `PUT` / `DELETE posts/{id}/suppression`) sets a post to `Suppressed`: never announced, and hidden from the community blogs RSS feed, the Community Blog Posts block and site search through `ISuppressedBlogPosts` (a set of post ids cached for 1 minute, updated at once on the instance that changed it, failing open if the store can't be read). `CommunityBlogsService.GetData()` leaves suppressed posts out while the caches/disk file/search index keep them, and `SearchService` drops them by result id. Unsuppress restores `Announced` (if it was announced) or `SkippedTooOld`, never `Pending`. It doesn't delete a message already posted to Discord. A post can have several authors (`CommunityBlogPost.Authors`, from the feed's `authors` array, falling back to its single `author`; older disk cache files load the same way): the block shows up to three overlapping avatars (initials when there's none, then a "+N" bubble) and every name, linked when it has a profile URL; RSS gets one `dc:creator` each, search indexes every name, and Discord gets "A, B & C" with the first author's avatar and link. A post from a shared blog (e.g. 24 Days In Umbraco) also carries its `source` (`CommunityBlogPost.Source`, dropped without a name, its URL kept only when it's an absolute http(s) URL; null for personal blogs and in older cache files): the card's meta line ends "· in {name}" (linked when there's a URL), the feed preview shows it as plain text, RSS gets a `<source url=…>` only when there's a URL, search indexes the name, and Discord ignores it. Detection also ignores a known URL under a new id
- **UmbracoCommunity.MeetBooking** - Umbraco Forms workflow type that provisions a Google Meet for approved community meeting requests via the community Apps Script in `tools/meet-booking-apps-script/` (Razor Class Library, no client; see its README and `docs/plans/2026-09-03-community-meet-booking-design.md`)
- **UmbracoCommunity.ActiveCampaign** - Umbraco Forms workflow type (*Subscribe to ActiveCampaign*) that adds form submitters to an ActiveCampaign list via the v3 REST API; subscribes immediately (no double opt-in), so forms need a consent checkbox (Razor Class Library, no client; see its README)
- **UmbracoCommunity.SearchTracker** - Logs site-search terms per tenant as daily counts and shows them in a *Search Terms* Content dashboard (Razor Class Library with EF Core migrations and backoffice client in `Client/` folder; see its README)

### Key Directories in UmbracoCommunity.Web

- **Features/** - Self-contained feature modules (Sessionize, Feeds, Mvp, Seed) with their own controllers, models, and infrastructure
- **Controllers/** - MVC controllers organized by type:
  - `Controllers/Api/` - API controllers (inherit from `ControllerBase`, have `[ApiController]` attribute)
  - `Controllers/Render/` - Umbraco render controllers (inherit from `RenderController`)
  - Root folder - Plain MVC controllers (inherit from `Controller`)
- **Models/** - View models, content models, and published content models
  - `Models/Api/` - DTOs for API request/response objects
  - `Models/Pages/` - Page view models
  - `Models/ContentModels/` - Block/element content models (e.g., `CardsBlock`, `TextBlock`, `VideoBlock`)
  - `Models/ViewModels/` - View models for components (`Components/`), blocks (`Blocks/`), and properties (`Properties/`)
  - `Models/ServiceModels/` - Service-layer models (e.g., `SitemapElement`)
  - `Models/PublishedModels/` - Auto-generated (do not edit)
- **ViewModelBuilders/** - Convert IPublishedContent to view models
  - `ViewModelBuilders/Pages/` - Page-specific view model builders
  - `ViewModelBuilders/Components/` - Component view model builders (Menu, Footer)
  - `ViewModelBuilders/Schema/` - SEO schema builders (`ArticleSchemaBuilder`, `BreadcrumbSchemaBuilder`, `OrganizationSchemaBuilder`)
- **Services/** - Application services (`ContentDataService`, `ContentContextService`, `ISeoDataService`/`SeoDataService`)
- **ViewComponents/** - ASP.NET Core View Components for layout concerns (MetaTags, Menu, Footer, Favicon)
- **Routing/** - Custom routing (e.g., `CommunitySitePageNotFoundResolver` for tenant-aware 404s, `DocumentationContentFinder`)
- **Extensions/** - Extension methods for ASP.NET Core builders, Umbraco helpers, CSP, and HTML helpers
- **Middleware/** - Custom middleware (CSP handling)
- **Utilities/** - Helper classes (`StringUtilities`, `UrlUtilities`)
- **Helpers/** - Domain helpers (ColourHelper, CountryFlagHelper, VideoHelper)
- **TagHelpers/** - Custom tag helpers (SvgTagHelper)
- **Vite/** - Vite integration helpers and tag helpers, including `NonceTagHelper`

## Development Setup

### Running the Application

The development environment requires two processes running simultaneously:

1. **Backend (Umbraco CMS)**:
   ```bash
   cd src/UmbracoCommunity.Web.UI
   dotnet run
   ```

2. **Frontend (Vite dev server)** - in a separate terminal:
   ```bash
   cd src/UmbracoCommunity.StaticAssets
   npm run dev
   ```
   If missing components: `npm ci`

The Vite dev server runs on port 5123 and provides HMR for frontend assets.

### Configuration

- Default config: `src/UmbracoCommunity.Web.UI/appsettings.Development.json`
- Local overrides: Create `appsettings.Local.json` (gitignored) for API keys and connection strings
- Default database: SQLite (`umbraco/Data/Umbraco.sqlite.db`)
- Unattended install credentials: community@umbraco.com / community!

### Building

```bash
# Build entire solution
dotnet build

# Build frontend assets (production)
cd src/UmbracoCommunity.StaticAssets
npm run build

# Build for cloud deployment (copies files via devops/copy-for-cloud.js)
npm run build:for:cloud

# Build Extensions backoffice client (separate build)
cd src/UmbracoCommunity.Extensions/Client
npm run build

# Build NotFoundTracker backoffice client (separate build)
cd src/Umbraco.Community.NotFoundTracker/Client
npm run build
```

### Testing

Frontend tests use Vitest:

```bash
cd src/UmbracoCommunity.StaticAssets

# Run tests
npm run test

# Run tests with UI
npm run test:ui

# Run tests with coverage
npm run test:coverage
```

Test files are colocated with components (`.test.ts` suffix).

Backend tests live in `tests/*.Tests` (xUnit + Moq, run with `dotnet test`). Assert with xUnit's own `Assert` (expected value first); don't add FluentAssertions back, as version 8 needs a paid licence.

**Visual regression** (local only): `tests/visual/` is a Playwright harness that screenshots and dumps computed styles for a fixed list of Community and Codegarden pages at 375/768/1280/1440px. Run `npm run baseline` before a CSS change and `npm run compare` after it (needs the site running). See [`tests/visual/README.md`](tests/visual/README.md).

## Architecture Patterns

### Pages (Document Types)

Each Umbraco page follows this structure:
1. **Document Type** - created in Umbraco backoffice
2. **Controller** - route hijacking (in `Controllers/`)
3. **View Model** - inherits from `PageViewModelBase` (in `Models/Pages/`)
4. **View Model Builder** - converts IPublishedContent to view model (in `ViewModelBuilders/Pages/`)
5. **View** - Razor template (in `UmbracoCommunity.Web.UI/Views/`)

See `docs/BUILDING_PAGES.md` for detailed instructions.

### Content Blocks

Reusable components using Umbraco's Block List / Block Grid editor:
1. **Element Type** - Umbraco content structure (the block's properties)
2. **Settings Type** - optional configuration (often composing `ISettingsColour`, `ISettingsBlockId`)
3. **Content Model** - the Models Builder published model; optionally extended by a hand-written partial in `Models/ContentModels/` for view-only helpers (e.g. `IdHash`, computed properties)
4. **View** - Razor partial in `Views/Partials/Blocks/{Alias}.cshtml` inheriting `BlockGridItem<TContent, TSettings>` and binding the content/settings models directly (there is **no** per-block view model or view-model builder)

See `docs/BUILDING_BLOCKS.md` for detailed instructions.

### Frontend Assets

Located in `src/UmbracoCommunity.StaticAssets/src/`:
- **components/** - Lit web components (including `sessionize/` for event components, `form/` for form enhancements like `<dc-form-steps>`, `image-slider/` for drag-to-scroll image slider, `video-hero/` for the background-video hero)
- **entrypoints/** - Vite entry points (files starting with `_*.ts`)
- **css/** - PostCSS stylesheets with custom rhythm mixin system
- **services/** - Frontend services (fetch, logging, project/user services, sessionize service)
- **integrations/** - Small `script-loader`-based elements for injecting third-party scripts
- **models/** - TypeScript data models
- **types/** - TypeScript type definitions
- **util/** - Utility functions
- **assets/** - Static assets (images, map pins)
- **svg/** - SVG icon modules (arrows, close, grid, lucide icons)
- **plugins/** - Vite plugins
- **test/** - Test utilities

Built assets go to:
- Frontend: `dist/` → copied to `../UmbracoCommunity.Web.UI/wwwroot/assets/` for production, referenced in views

Backoffice extensions are **not** built from this project. Each lives in its own Vite project (`UmbracoCommunity.Extensions/Client/`, `UmbracoCommunity.BlockRestrictions/Client/`, `Umbraco.Community.NotFoundTracker/Client/`) and emits to its own `App_Plugins/<Name>/` folder.

**Design tokens** (`src/css/root.css`): type scale (`--font-size-display-*`, `--line-height-*`, `--font-weight-*`), responsive heading and block-title tokens (`--font-size-h1`…`h4`, `--block-title-*`, `--block-subtitle-*`, redefined per breakpoint in `root.css`), radii (`--radius-card`, `--radius-pill`) and `--measure`. Prefer a token over a literal, and change a size per breakpoint by redefining the token rather than adding a `@media` override in a block. Tokens are runtime custom properties (`preserve: true` in `vite.config.ts`), so they can be overridden in a scope. Dark-background blocks set `--block-heading-color` on their `.bg-dark` rule instead of re-colouring `.block-title`/`.block-subtitle` themselves. Files that use `@media (--sm)` etc. must `@import` `base/media-queries.css` first.

**Tenant themes**: `<body>` carries `data-site` set to the request root's doc type alias (`home` or `eventsHome`, via `ContentContextService.SiteAlias`). Codegarden-only styling goes in `css/themes/codegarden.css` as token overrides under `[data-site="eventsHome"]`, which keeps Community untouched.

**PostCSS Rhythm System**: Custom mixin (`postcss-rhythm.mixin.ts`) generates spacing utility classes like `.pt-md`, `.m-xs`, `.mx-lg` based on CSS custom properties with modifiers: `-xxs`, `-xs`, `-sm`, (default), `-md`, `-lg`, `-xl`, `-0`.

**Dialog System** (`src/components/dialog/`):
- `dialog-base.element.ts` - Base class for modal dialogs
- `dialog.handler.ts` - Opens/closes dialogs, manages body scroll lock with scrollbar width compensation to prevent content jump

**Text Link Animation**: Inline text links within block content have an animated pink highlight (background-gradient that grows from a 2px underline to full highlight on hover). Defined globally in `typography.css`, scoped to text-only links via `:not(:has(img, svg, picture, video, div))`.

**SVG Style Scoping**: Illustrator-exported SVGs ship an inline `<style>` block with auto-generated class names (`.st0`–`.stN`). Inline `<style>` is document-scoped (not SVG-scoped), so without intervention those class rules leak across every SVG on the page and the last-defined `.st0` rule wins for *all* SVGs. The `<svg-src>` TagHelper (`UmbracoCommunity.Web/TagHelpers/SvgTagHelper.cs`) handles this automatically: it derives a deterministic scope class from the media path, adds it to the `<svg>` element, and prefixes every selector inside the SVG's `<style>` block with that class. The scoped output is cached in Umbraco's `RuntimeCache` for 60 minutes keyed by media path, so repeat renders skip the file read, sanitisation, parse, and selector-prefix work. External CSS that targets `.stN` (e.g. the hero-mode logo overrides in `header.css`) still works because it sits outside the SVG and the scoping only adds specificity to the *internal* rules.

### Models Builder

Models are generated in **SourceCodeManual** mode (development) / **Nothing** mode (production):
- Namespace: `UmbracoCommunity.Web.Models.PublishedModels`
- Directory: `src/UmbracoCommunity.Web/Models/PublishedModels/`
- After creating document types in backoffice, manually generate models
- **Never hardcode a content type alias as a string literal** (e.g. `"accountPage"`, `c.ContentType.Alias.Equals("searchPage")`). Always reference the generated model's `ModelTypeAlias` constant (e.g. `AccountPage.ModelTypeAlias`) so a doc type alias rename is a compile error, not a silent runtime failure. This is the existing convention throughout the codebase (`Settings.ModelTypeAlias`, `ImageBlock.ModelTypeAlias`, etc.) — apply it everywhere content type aliases are compared, including in Razor views.

## Key Features

### Sessionize Integration

Located in `Features/Sessionize/`, this feature integrates with the Sessionize platform for event management:

**Backend Components:**
- **Configuration**: `RegisterSessionize.cs` - Composer that registers options and API client
- **API Client**: `SessionizeApiClient.cs` - Service with caching for fetching sessions, speakers, schedules
- **API Controller**: `SessionizeApiController.cs` - REST endpoints at `/api/sessionize`
- **Models**: `SessionizeAllData`, `SessionizeSchedule`, `SessionizeSession`, `SessionizeSpeaker`, `SessionizeQuestion`, `SessionizeQuestionAnswer`

**Speaker Pronouns**: Pronouns are extracted from Sessionize's `questionAnswers` data. The top-level `questions` array is used to find the "Pronouns" question ID (resolved once and cached on `SessionizeAllData.PronounsQuestionId`), then each speaker's `questionAnswers` is checked for a matching answer. Pronouns are displayed in the speakers grid, speaker dialog, and session dialog.

**API Endpoints** (`/api/sessionize`):
- `GET /sessions` - All sessions
- `GET /sessions/{sessionId}` - Specific session
- `GET /speakers` - All speakers
- `GET /speakers/{speakerId}` - Specific speaker
- `GET /schedule` - Grid schedule by date/time/room
- `GET /categories` - Event categories

**Frontend Components** (`src/UmbracoCommunity.StaticAssets/src/components/sessionize/`):
- `sessionize-program.element.ts` - Program grid display with deep linking support, a sticky filter bar and a timeline/mobile list (see below)
- `program-dropdown.element.ts` - `<dc-program-dropdown>`, the multi-select dropdown used by the program's filter bar and mobile Filters sheet
- `sessionize-speakers.element.ts` - Speakers grid with filtering
- `sessionize-session-dialog.element.ts` - Session details modal with social sharing
- `sessionize-speaker-dialog.element.ts` - Speaker details modal

**Program filter bar & timeline** (#423, colours are placeholders until Marketing approves them):
- A sticky bar holds the day, In person / Streamed (Sessionize's free-ticket flag), Topics (category tags) and Audience (business/technical) dropdowns, the session count and the timezone chip. Below 1024px the timeline is replaced by a list and the filters move into a Filters sheet that reuses `<dc-program-dropdown>`. Filters are OR within a category and AND across categories.
- The bar is bright blue at rest and when stuck; the header is flat once scrolled on this page only (`css/layout/header.css`), and `main:has(dc-sessionize-program)` clips horizontal overflow (`css/base/base.css`).
- **Compact hours**: full-height hours (260px) are the 09:00–18:00 Copenhagen block expressed in the selected timezone; every other hour is compact (110px). The offset is taken per event day (not today) so daylight saving is right for June, and the block wraps past midnight, so Sydney and Tokyo get two full-height stretches. Applies to every timezone, with no special case.
- A session whose end falls at or before its start in the selected timezone is treated as ending the next day (the grid extends past 24:00).
- Short cards (20–30 min) are compact and show topic tags only while a filter is active. Activity and break cards without a speaker don't reserve the footer height that keeps speaker names aligned on talk cards.

**Session Sharing & Deep Linking:**
- URLs support `?session={sessionId}` parameter for direct session linking
- When visiting a URL with session parameter, page scrolls to program and opens session dialog
- Session dialog includes share buttons for LinkedIn, Bluesky, Mastodon, and copy link
- Server-side Open Graph tags are generated for shared session URLs via `SeoDataService.ApplySessionOpenGraphOverridesAsync`
- Social platforms receive session-specific `og:title`, `og:description`, and `og:url` meta tags

**Configuration** (in `appsettings.json`):
```json
"Sessionize": {
  "EventId": "",
  "BaseUrl": "https://sessionize.com/api/v2/",
  "CacheDurationInMinutes": 60
}
```

### Digital Signage

A standalone kiosk view of the Sessionize program for big screens at the venue. The full-screen page intentionally bypasses the usual site chrome.

**Document type & template**:
- `digitalSignagePage` doctype (model: `DigitalSignagePage`) — separate from `contentPage`, composed of `ICompositionContentBlocks` + `ICompositionPageConfiguration` only (no banner, no SEO).
- `Views/digitalSignagePage.cshtml` — `Layout = null`, inherits `UmbracoViewPage<DigitalSignagePage>` directly (no view-model/controller/builder — same pattern as `PageNotFound.cshtml`).
- Editors add `ProgramFeatureBlock` entries to the page's `ContentBlocks` to drive what shows.

**`ProgramFeatureBlock`** (`Views/Partials/Blocks/ProgramFeatureBlock.cshtml`) — picks one of three nested config element types via its `programConfiguration` BlockListItem:
- `CurrentSessionConfig` — current + next per room. The most-used; drives the signage layout.
- `HighlightedSessionsConfig` — explicit session ids picked by the editor.
- `SessionsConfig` — day/room/tag filter intersection.

**`ProgramSessionResolver`** (`Features/Sessionize/Infrastructure/`) — scoped service wrapping `SessionizeApiClient`. Three methods (`ResolveCurrentAsync` / `ResolveHighlightedAsync` / `ResolveFilteredAsync`). Sessionize stores timestamps as UTC; the resolver converts to `Europe/Copenhagen` via the public static `ToEventTime(DateTime)` helper before all comparisons and before display formatting, so a session at `2026-06-11T11:45:00Z` renders as `13:45` on the card. `ResolveCurrentAsync` takes an optional `nowOverride` for the `?signage-now=` testing flow.

**Layout** (`StaticAssets/src/css/pages/digital-signage.css`, `entrypoints/_digital-signage.ts`):
- Codegarden palette override at `:root` (overrides `--color-page-surface`, `--color-identity-orange/yellow`, etc. for the signage scope only).
- Single-room (one room in `CurrentSessionConfig.Rooms`): card pins via `position: fixed; inset: 2rem`, hero-scale typography via `:has(> :only-child)` selectors; current pill features a navy + pink corner triangle motif (inline SVG via `data:` URL, polygons inset via `content-box` padding so the gap shows the pill background — which adapts automatically to the cream `is-empty` variant).
- Multi-room (2-4 rooms): rooms container pins via `inset: 2rem` and tiles cards in a grid sized by `:has(.dc-program-rooms > :nth-child(N):last-child)` (2 → side-by-side, 3 → three cols, 4 → 2×2). Multi-room mode hides the logo and clock, and skips the triangle motif (too busy).
- Card header is a flex row: logo (single-room only, from `Site Settings → HeaderLogo`), room name, clock — all DOM siblings inside the card, not separate fixed-positioned bits.

**Testing the clock rollover**: `?signage-now=2026-06-11T09:55` on the page URL simulates that wall-clock time. The signage JS rebuilds the URL with the *current* simulated time on each 60s poll, so as time progresses past a session boundary the SSR'd state updates accordingly. The clock element is rebound after each poll because the polling swap replaces it.

### Block Restrictions

Located in `UmbracoCommunity.BlockRestrictions/`, this package restricts which block types are available per document type, with content tree inheritance. See [`src/UmbracoCommunity.BlockRestrictions/README.md`](src/UmbracoCommunity.BlockRestrictions/README.md) for full documentation.

**Backend:**
- **Composer**: `BlockRestrictionComposer.cs` - Registers EF Core DbContext, Swagger docs, migration hosted service, and scoped services
- **Service**: `BlockRestrictionService.cs` - Core business logic: resolves restrictions by walking the content tree (ancestor inheritance), caches results, syncs rules to JSON files for version control, zip export/import
- **Infrastructure**: EF Core DbContext (`BlockRestrictionDbContext`), data store (`BlockRestrictionStore`), migration hosted service, file service (`BlockRestrictionFileService`)
- **Controllers**: `BlockRestrictionApiController.cs` — Backoffice Management API endpoints (secured with Umbraco backoffice auth via `[Authorize(Policy = AuthorizationPolicies.SectionAccessContent)]`)
- **Models**: Response/request DTOs in `Models/` — `AllowedBlocksResponse`, `BlockRestrictionFileModel`, `FileImportModels`, etc.

**Frontend (`Client/`):**
- **Property editors**: `BlockGridRestricted` and `BlockListRestricted` — custom property editor UIs that wrap the native Umbraco block editors with restriction filtering
- **Workspace view**: "Blocks" tab on Document Type workspace for configuring restrictions per document type
- **Dashboard**: "Block Restrictions" section under Settings > Advanced for file import/export, zip export/import, and DB sync
- **Clipboard translators**: Copy/paste support between restricted and native block editors
- **API client**: generated by @hey-api/openapi-ts into `Client/src/api/` (`npm run generate-client` with the site running; request/response types come from the controller's `[ProducesResponseType]` attributes, errors are `Problem(...)`), authenticated once by a backoffice entry point (`authContext.configureClient(client)`); elements call the generated SDK directly. Generated without a base URL, since Umbraco 19.0.0-rc2 doesn't wait for the entry point's `onInit` before loading other extensions

**Key concepts:**
- Rules are set per document type and inherited by descendant content nodes in the tree
- Fail-open design: no restrictions = all blocks allowed
- Rules are persisted to both database and JSON files (for version control portability)
- Zip export/import enables portable rule bundles for cloud-hosted environments without direct filesystem access
- Custom property editor UIs: `BlockGridRestricted` and `BlockListRestricted`

**API endpoints** (base: `/umbraco/umbracocommunityblockrestrictions/api/v1`):
- `GET allowed-blocks/{nodeKey}` — resolve effective restrictions for a content node
- `GET/PUT/DELETE rules/{docTypeKey}` — CRUD for restriction rules
- `GET element-types` — list all element types
- `GET block-data-types` — list restricted block data types
- `GET file-import/preview` — preview file-to-DB diff
- `POST file-import/apply` — apply file import to DB
- `POST file-import/export-rule/{docTypeKey}` — export single DB rule to disk
- `GET file-import/export-db` — download all DB rules as zip
- `GET file-import/export-files` — download all disk files as zip
- `POST file-import/upload` — upload zip of rule files to disk

### Backoffice Extensions

Located in `UmbracoCommunity.Extensions/`, provides custom Umbraco backoffice functionality:

**API Controllers** (`Controllers/`):
- Blog article creation
- External member groups (`ExternalMemberGroupsApiController`, Members section access): `GET`/`PUT members/{memberKey}/external-groups` — read and replace the member groups of a lightweight external member (logic in `UmbracoCommunity.Web/Features/Members/Groups/ExternalMemberGroupService.cs`)
- YouTube video picker (`YouTubeVideoApiController`): `GET youtube/preview`, `POST youtube/posters`, `GET youtube/posters/{mediaKey}` (see "YouTube Videos" below)

**Backoffice Dashboards** (`Client/src/dashboards/`):
- Sessionize dashboard

**Property Editors** (`Client/src/property-editors/`):
- Event schedule (`Umbraco.Plain.Json` schema)
- YouTube video picker (`UmbracoCommunity.YouTubeVideo` schema, see "YouTube Videos" below)

The API client in `Client/src/api/` is generated: run `npm run generate-client` with the site running after changing a controller, rather than editing it by hand. It is set up once, in the backoffice entry point (`Client/src/entry-point.ts`, `authContext.configureClient(client)`), so elements call the generated functions directly; they throw on an error response, with the body normalised to ProblemDetails by the backoffice's interceptors. Those interceptors replace every 403 and 404 body, and keep a 400/409/5xx body only when it has `type`, `title` and `status`, so controllers return errors with `Problem(title:, detail:, statusCode:)`, never `new ProblemDetails { … }`.

**Workspace Views** (`Client/src/workspace-views/`):
- "Groups" tab on the member workspace, shown only for external-only members via the `UmbracoCommunity.Condition.IsExternalMember` condition (`Client/src/conditions/`, observes the member workspace context's `kind`). Umbraco 18.3 shows an external member's groups read-only and its Management API refuses to update external members, so this is the only way to assign/remove groups (e.g. "Early access") from the backoffice.
- Entry point (`Client/src/entry-point.ts`) lowers the Umbraco Forms member "Forms" tab (weight 750) to 400 so the member workspace opens on "Info" (500), then Forms, then our "Groups" tab (250). It re-registers the Forms manifest (`Forms.WorkspaceView.Member.Forms`) with a new weight, so revisit it if Forms renames that alias.

The Extensions project has its own TypeScript/Vite build in `Client/` with output to `wwwroot/App_Plugins/UmbracoCommunityExtensions/`.

### Title Beside Content

The *Settings - intro layout* composition (`settingsIntroLayout`, toggle `introBesideContent` "Title beside content") lets editors put a block's title in a left column (⅓) beside its content (⅔). It's on the Text, Call to action, Accordion and Form block settings only. The tile grid uses a title tile instead (see Tile Grid Block). Other blocks that fill the width (boxes, events, cards) deliberately don't get it.

- `BlockIntroExtensions.IntroLayoutClass` adds `intro-beside` when the toggle is on and the block has a title or subtitle; `Views/Partials/Components/BlockIntro.cshtml` renders the shared `.block-intro`. Text blocks compose `contentBlockIntro` too, so they have a Title and Subtitle; blocks saved before that, with no title, still split off a *leading heading* in the rich text (`SplitLeadingHeading`) when the toggle is on.
- `css/blocks/block-intro.css`: `.block-intro` / `.block-body` are `display: contents` by default, so the stacked layout is unchanged. The grid only applies from `--md`, and only to blocks directly in `.dc-block-list` (not paired rows).
- The title's cap height lines up with the first line of the content: both are trimmed with `text-box: trim-start cap alphabetic`, and the first FAQ item and the form lose their top padding. Firefox ignores `text-box`, so it's a few px off there.
- The toggle has no effect on Image blocks yet.
- *Content block tagline* (`contentBlockTagline`, `IContentBlockTagline`) adds an optional small uppercase label above the title (`.block-tagline` in `typography.css`). It's a separate composition because Banner and Slider blocks already have their own `tagline` property. Only the Accordion block uses it so far; `BlockIntro.cshtml` renders it for any block that composes it.

### Side-by-side Block Rows

`ParseBlockGrid` groups consecutive content blocks into one `BlockGridRow` until their column spans add up to 12, and multi-block rows render with `Views/Partials/BlockRows/{row.Alias}.cshtml` (`ImageTextRow`, `TextRow`, `ImageRow`, `FormTextRow`, `AccordionImageRow`).

- Text, Image, Image with overlay, Form and Accordion blocks can be 4, 6, 8 or 12 columns wide in the ROOT and General content block grids (#287), so editors can pair them as 6 + 6, 4 + 8 or 8 + 4.
- Each row child gets `style="--row-span: {ColumnSpan}"`. From `--md` the row CSS (`image-and-text-block.css`, `faqs-and-image-block.css`) uses it as the flex-grow, so the widths follow the spans. Below `--md` the blocks stack as before.
- A block that isn't paired, for example a lone 8-column block followed by a 12, still renders full width.

### Stepped Forms

The form block supports an optional multi-step mode via the `EnableSteppedForm` toggle on `SettingsFormBlock`. When enabled, `FormBlock.cshtml` wraps the form in a `<dc-form-steps>` web component (`src/UmbracoCommunity.StaticAssets/src/components/form/form-steps.element.ts`) that:
- Converts Umbraco Forms field groups (`.umbraco-forms-fieldset`) into navigable steps
- Adds Previous/Next buttons and a step indicator
- Validates required fields per step before advancing (supports text, checkbox, radio, and `data-val-required` attributes)
- Uses a MutationObserver to handle async rendering from `<umb-forms-render>`

### Slider Block

The slider block (`SliderBlock`) is a container block that holds nested slide items rendered as a horizontally-scrollable carousel. It supports two slide item types: `SlideItemBlockWithTag` (text tag + title + content) and `SlideItemBlockWithIcon` (icon image + title + content).

**Frontend Components** (`src/UmbracoCommunity.StaticAssets/src/components/sliders/`):
- `dc-slider.element.ts` — Core slider with touch drag-to-scroll (follows finger, snaps to nearest slide on release), hover zone navigation on desktop, and explicit arrow button support. Reused by the Blog Showcase Block — its `closest()` lookup matches both `.dc-slider-block` and `.dc-blog-showcase-block`, and the `has-buttons` class on either ancestor opts into explicit-button mode.
- `dc-slider-controls.element.ts` — Progress bar indicator with zero-padded position labels (`01`...`06`) and a sliding pill showing current position. Hidden when explicit arrow buttons are displayed (`has-buttons` variant)

**Slide item theming** — slides support per-item background colour, background image, or no background (defaults to blue overlay). When the parent slider block has a dark background, slides without their own background render as white cards with blue text. Icon images are inverted to white via CSS filter when the slide background is dark, except on white cards inside dark blocks.

**CSS** (`src/UmbracoCommunity.StaticAssets/src/css/blocks/sliders/`):
- `slider-block.css` — Main slider layout, slide item cards, hover zones, arrow buttons, and breakpoint overrides (mobile-first → `--sm` → `--md` → `--lg` → `--xl`)
- `box-slider.css` / `box-slider-item.css` — Box slider variant styles
- `link-slider.css` / `link-slider-item.css` — Link slider variant styles

**Backoffice preview** — slide items don't have dedicated views under `Views/BlockPreviewApi/BlockGrid/`; they fall back to `Views/Partials/Blocks/SlideItemBlockWithTag.cshtml` / `SlideItemBlockWithIcon.cshtml` via the BlockPreview `ViewLocations` chain in `appsettings.json`. Backoffice-specific slider styles in `wwwroot/css/styles.css` mirror the frontend dark/light theming logic.

### Hero Banner with Image Slider

A hero block combining CTA-style text content with a horizontally-scrollable image gallery.

**Content Properties** (`HeroBannerWithImageSlider`):
- `Headline` (string, max 40 chars) — Main heading
- `Tagline` (string) — Small uppercase label above headline
- `BodyText` (IHtmlEncodedString) — Rich text body content
- `CallToActionLinks` (IEnumerable\<Link\>, max 2) — CTA buttons (Blue + TransparentBlue themes)
- `SliderImages` (IEnumerable\<MediaWithCrops\>) — Images for the slider

**Settings** (`SettingsHeroBannerWithImageSlider`):
- `AutoSlideImages` (bool) — Toggle automatic scrolling of images

**Frontend Component** (`src/UmbracoCommunity.StaticAssets/src/components/image-slider/dc-image-slider.element.ts`):
- `<dc-image-slider>` — Provides mouse drag-to-scroll; touch scrolling handled natively via CSS overflow
- `auto-slide` HTML attribute enables automatic scrolling with infinite loop (cloned children with seamless scroll reset)
- Uses `requestAnimationFrame` + `IntersectionObserver` — pauses when off-screen, during drag/touch, while hovered or while focus is inside it, or when the tab is hidden
- Respects `prefers-reduced-motion: reduce`
- Optional pause/play toggle: a `<button data-image-slider-toggle aria-controls="{slider id}" hidden>` anywhere on the page. The slider unhides it only while auto-sliding and swaps its `aria-label` / `is-paused` class. Loop clones are `aria-hidden` and `inert`, so links in them aren't focusable
- Optional arrows: `<button data-image-slider-action="prev|next" aria-controls="{slider id}" hidden>`. The slider unhides them only when it isn't auto-sliding (setting off, or reduced motion), scrolls one image per click and disables each arrow at its end
- The loop clones the images on both sides of the originals and keeps the scroll position within the original set, so the area left of the first image (e.g. a carousel's start padding) shows the previous images rather than an empty gap
- When the images fit inside the slider's padding box (checked on load and resize), it adds `is-static`: no auto-slide, drag, toggle or arrows, and the clones are hidden

**CSS** (`src/UmbracoCommunity.StaticAssets/src/css/blocks/hero-image-slider-block.css`):
- Text styling matches the Call to Action block (centred, same responsive font sizes)
- The shared `dc-image-slider` rules (full-viewport breakout via `width: 100vw; margin-left: calc(50% - 50vw)`, image heights per breakpoint) live in `css/blocks/image-slider.css`
- Uses design system variables from `root.css`

### Image Carousel Block

A standalone image slider for content blocks (`imageCarouselBlock`): the slider from the hero above, without its text. It's allowed in the ROOT content block grid and in the `eventsHome` Block Restrictions rule (Codegarden only).

**Content** (`ImageCarouselBlock`, composes `IContentBlockIntro` for the usual `Title` / `Subtitle`, rendered above the slider): `Images` (required Block List, *Image carousel items* data type, minimum 5 so a looping carousel doesn't look sparse) of `ImageCarouselItem`s:
- `Image` (required), `AltText` (falls back to the media item's name), `Title` (max 40), `Text` (max 255) and `Link` (max 1), all optional
- The content-model partial (`Models/ContentModels/ImageCarouselBlock.cs`) adds `IdHash` and `Items` (items that have an image)

**Settings** (`SettingsImageCarouselBlock`, composes `ISettingsBlockId` + `ISettingsColour`):
- `AutoSlideImages` uses the *On Off Toggle (default on)* data type, so new blocks auto-slide until an editor switches it off
- `ImageSpacing` (*Radio button list - small, medium or large*): `small` (or nothing picked) keeps the slider's normal gap, `medium` is about a tenth of an image's width and `large` about a fifth (`dc-image-carousel--spacing-*` in the view and CSS, which compare these exact values)

**View** (`Views/Partials/Blocks/ImageCarouselBlock.cshtml`):
- Reuses `<dc-image-slider>`; an item with a link renders as an `<a>` (image + caption), otherwise as a `<figure>` with a `<figcaption>`
- Below the slider, right-aligned to the content width: the pause/play toggle when auto-slide is on (WCAG 2.2.2), otherwise previous/next arrows (the shared `.slider-arrow-btn` style from the Slider block)
- A background colour turns the block into a full-width band; dark colours switch the captions and controls to white

**CSS** (`css/blocks/image-carousel-block.css`):
- The block keeps the normal content width. The slider still spans the viewport, but `padding-inline: calc(50vw - 50%)` puts the first image (and, at the end, the last one) on the content edge, so images scroll off the page from there
- The background band reaches the viewport edges with `box-shadow: 0 0 0 100vmax` + `clip-path: inset(0 -100vmax)`, without moving the block out of the content width
- An item's `Title` sits in a blue (`--color-blue`, the footer colour) band across the bottom of the image (`.dc-image-carousel__media`, two lines at most); its `Text` is a small muted caption underneath, kept to the image's width (`width: 0; min-width: 100%`) so it wraps under its image

**Backoffice preview** (`Views/BlockPreviewApi/BlockGrid/ImageCarouselBlock.cshtml`, styles in `wwwroot/css/styles.css`): image thumbnails with their titles, plus pills for the image count, auto-slide state, image spacing and number of linked images, with the thumbnails spaced to match. Inside the block editor each item in the Images list previews with `Views/BlockPreviewApi/BlockList/ImageCarouselItem.cshtml` (thumbnail, title or image name, text, link).

### Persona Picker Block

A generic block (`personaPickerBlock`) where visitors pick who they are from a dropdown and get content written for them: a pitch, reasons, testimonials and an email to send. Built for Codegarden's *Convince your boss* page, so it's only in the `eventsHome` Block Restrictions rule for now.

**Content** (`PersonaPickerBlock`, composes `IContentBlockIntro`): `Personas` (required Block List, *Personas*), plus optional `SelectLabel`, `ReasonsHeading`, `TestimonialsHeading`, `EmailHeading` (each falls back to the Convince your boss wording via the `Resolved…` helpers in `Models/ContentModels/PersonaPickerBlock.cs`) and `Footnote`. Settings (`SettingsPersonaPickerBlock`): `ISettingsBlockId` + `ISettingsColour`.

**Persona** (`Persona`): `PersonaName`, `RoleGroup` (optional, *Dropdown - persona groups*: a fixed list, *My role* / *My Codegarden experience*, so editors can't invent new groups; `RoleGroups()` collects personas into one `<optgroup>` per group in first-seen order (ungrouped personas get no heading), whose label is the item's value, so renaming an item in the data type leaves existing personas on the old text until they're re-picked), `Pitch`, `Reasons` (generic *Title and text items (max 4)* Block List of `TitleAndTextItem`, sized for the 2×2 grid), `Testimonials` (*Testimonial picker (max 4)*, also sized for the 2-column grid), `EmailSubject`, `EmailBody` (plain text, one full email per persona so editors can change each one).

**Testimonials live in the Umbraco 19 Library**: `Testimonial` is an element type with *Allow in Library* on (`Quote`, `PersonName`, `JobTitle`, `Company`), and personas pick them with the Element Picker data type *Testimonial picker (max 4)* (`IEnumerable<IPublishedElement>`, filtered with `OfType<Testimonial>()`). One quote can serve several personas. Keep Codegarden's in the Library's *Codegarden → Testimonials* folder; the Library is shared by all sites, so a user group's *element start node* can limit editors to their site's folder (the picker respects it, as *Ignore user start nodes* is off). Getting the quoted person's permission is the events team's process; the code shows every picked testimonial.

**View** (`Views/Partials/Blocks/PersonaPickerBlock.cshtml`): server-renders every persona as a `<section data-persona="{slug}">` (slugs from `PersonaName`, de-duplicated). The dropdown (`data-persona-field`) is only rendered with more than one persona and starts `hidden`. With more than one persona, every persona except `DefaultPersona` (the first in dropdown order) is rendered `hidden` so the block doesn't flash every persona before the script runs; a `<noscript>` style shows them all again without JavaScript. Empty reasons/testimonials/email sections are left out. The email has *Copy email* (hidden until JS) and an *Open in your email app* `mailto:` link (CRLF line breaks, encoded server-side).

**Behaviour** (`components/persona-picker/dc-persona-picker.element.ts`): unhides the dropdown, shows one persona at a time and keeps the choice in `?persona=` with `history.replaceState`, so a link opens on that persona (unknown values fall back to the first). Copy uses `util/clipboard.ts` and announces the result in a `role="status"` region.

**CSS** (`css/blocks/persona-picker-block.css`): white cards on the page surface; reasons and quotes are one column below `--sm`, two from `--sm`. It resets the global italic `figcaption` style for the quote attribution.

**Backoffice preview**: the block shows the title, the dropdown label and a card per persona with reason/testimonial counts (`Views/BlockPreviewApi/BlockGrid/PersonaPickerBlock.cshtml`); `Persona` and `TitleAndTextItem` list items have their own previews in `Views/BlockPreviewApi/BlockList/`. Styles in `wwwroot/css/styles.css`.

### Steps Block

A row of 2–6 steps on a line, each a card with a marker (`stepsBlock`, #374). Built for the Codegarden Award page's timeline, generic enough for any process or roadmap. Only in the `eventsHome` Block Restrictions rule for now.

**Content** (`StepsBlock`, composes `IContentBlockTagline` + `IContentBlockIntro`): `Steps` (required Block List, *Step items*, 2–6) and an optional rich-text `Footnote`. **Step** (`StepItem`): `StepTitle` (max 40), `Label` (falls back to `Date` formatted *d MMMM yyyy*, rendered in a `<time>`), `Text`, `Icon`, `Link`. The partial (`Models/ContentModels/StepsBlock.cs`) adds `Items` (steps with a title, capped at `MaxSteps`), `ShowsNumbers(settings)` and `StepItem.ResolvedLabel`.

**Settings**: per step (`SettingsStepItem`) `Highlight` (navy card, pink marker; any step) and `DashedLine` (the line *leading into* this step is dashed; ignored on the first). Nothing changes with today's date: solid, dashed and highlighted are exactly what the editor set. Block (`SettingsStepsBlock`): `ISettingsBlockId` + `ISettingsColour`, `Markers` (*Radio button list - numbers or none*: `numbers` default, `none` = a dot). A step with an `Icon` always shows the icon. The view compares these exact values.

**Layout** (`Views/Partials/Blocks/StepsBlock.cshtml`, `css/blocks/steps-block.css`, no JavaScript): an `<ol>` (numbers are `aria-hidden`). Below `--md` the steps stack with a vertical line left of the cards; from `--md` one column per step (`--step-count`) with a horizontal line, drawn as an `::after` segment per step so each can be dashed (`.dc-step:has(+ .dc-step--dashed)`). With 5–6 steps `--md` wraps to 3 per row without the line; only 5 steps return to a single row with the line at `--lg` (6 stay as two rows of three). On dark backgrounds cards stay white, the line goes pink and a highlighted card turns pink.

**Backoffice preview**: no BlockGrid view, so BlockPreview falls back to the front-end partial; steps in the edit dialog use `Views/BlockPreviewApi/BlockList/StepItem.cshtml`. Styles in `wwwroot/css/styles.css`.

### Grouped List Block

Rows in one or more titled groups: a label on the left (with an optional running number), a large title with optional logo, link and small text on the right (`groupedListBlock`, #374). The Award page's winners list is one use (*category → winner, by agency*); sponsors by tier or speakers by track fit too. Only in the `eventsHome` Block Restrictions rule for now.

**Content** (`GroupedListBlock`, composes `IContentBlockTagline` + `IContentBlockIntro`): `Groups` (required Block List, *Grouped list groups*), `HighlightLabel` (max 40), `HighlightNumber`, `CallToActionLink` (single link, a blue button, white on dark). The big highlight number shows when `HighlightNumber` or `HighlightLabel` has text; with only a label, the number is the total row count (`ResolvedHighlightNumber`), so it stays right as rows change. **Group** (`GroupedListGroup`): `GroupTitle` (optional; no heading or rule without one), `Items` (required Block List, *Grouped list items*, shown as "Rows"). **Row** (`GroupedListItem`): `Label`, `ItemTitle` (required), `Text`, `Link`, `Logo` (decorative, fixed height; on dark backgrounds it sits on a small white tile).

**Settings** (`SettingsGroupedListBlock`): `ISettingsBlockId` + `ISettingsColour`, `Numbering` (*Radio button list - numbering*: `none` / `continuous` / `per-group`, zero-padded). `NumberedGroups(settings)` works out each group's start number; for *continuous* later groups get `<ol start="…">` so assistive tech hears the real numbers (the visible padded number is `aria-hidden`). The view compares these exact values.

**Layout** (`Views/Partials/Blocks/GroupedListBlock.cshtml`, `css/blocks/grouped-list-block.css`, no JavaScript): group headings are `h3` with a rule in the accent colour (blue, pink on dark); from `--md` each row is a ⅓ / ⅔ grid, below it stacks.

**Backoffice preview**: no BlockGrid view (falls back to the front-end partial); in the edit dialog groups use `BlockList/GroupedListGroup.cshtml` and rows `BlockList/GroupedListItem.cshtml`. Styles in `wwwroot/css/styles.css`.

### YouTube Videos

All YouTube input goes through the **YouTube video picker** data type (schema `UmbracoCommunity.YouTubeVideo`, UI `UmbracoCommunity.PropertyEditorUi.YouTubeVideo`). The **Video** block (`youTubeVideoBlock` + `settingsYouTubeVideoBlock`) uses it, and new video-based blocks should too.

**Editor flow**: paste a link → the picker calls `GET youtube/preview`, which returns the oEmbed title/author and up to four stills (YouTube's thumbnail plus its three auto-generated frames, `maxres*` falling back to `sd*`/`hq*`) → picking a still calls `POST youtube/posters`, which downloads it into the Media library at `Video thumbnails/<site root name>/` (reusing an earlier import by name). Users limited to media start nodes (e.g. Codegarden editors) get it in `<start folder>/Video thumbnails/` instead, using the start folder named after the site, else their first one; users with no folder start node can't import. Editors can also choose any image from the Media library. Stills are only shown in the backoffice (it has no CSP); the front end serves the imported image, so visitors never load anything from YouTube until they press play.

**Server** (`UmbracoCommunity.Web/Features/YouTube/`):
- `YouTubeVideoPropertyEditor` (schema, reports the poster as a media reference for "Used by"), `YouTubeVideoValue` (stored JSON: `url`, `videoId`, `title`, `posterKey`), `YouTubeVideoValueConverter` → `YouTubeVideo` (`EmbedUrl` on youtube-nocookie with any `?t=` start time, `WatchUrl`, `Poster`)
- `YouTubeVideoValueConnector` makes Umbraco Deploy bring the poster media along
- `YouTubePosterService` only fetches `i.ytimg.com` images for an 11-character video id and a fixed list of variants, so it can't be pointed at other URLs
- Link parsing lives in `VideoHelper.GetYouTubeVideoId` (`watch?v=`, `youtu.be`, `/shorts/`, `/live/`, `/embed/`); the picker relies on the preview endpoint rather than parsing links itself

**Picker element** (`Extensions/Client/src/property-editors/youtube-video/`): the page key for the site folder is resolved like Umbraco's own dynamic root resolver: `UMB_CONTENT_WORKSPACE_CONTEXT` with `passContextAliasMatches: true` (skips past block workspaces, so it works inside blocks too), and for a page that isn't saved yet the page it's created under, from `UMB_PARENT_ENTITY_CONTEXT`. v19 made the workspace's `getParentUnique()` internal, so don't go back to it.

**Legacy Video block**: the old `videoBlock` ("Video (legacy)", link picker + thumbnail) is kept in the "Legacy" block group so existing videos keep rendering and stay editable. It can't simply be removed from the block editors or restricted — Umbraco then marks existing instances invalid (see the Block Restrictions notes). Instead `LegacyVideoBlockGuard` refuses any save that *adds* a legacy video block (compared by block key against the saved version).

**Rendering**: `Views/Partials/Blocks/YouTubeVideoBlock.cshtml` renders `<dc-video-picker-youtube>` (the legacy block uses it too), which loads nothing from YouTube until the poster is played. Browsers (Chrome included) often ignore `autoplay=1` in an embed, leaving a second click on YouTube's own play button, so on click the component calls `playYouTube()` (`youtube-player.ts`, also used by the Video showcase), which loads YouTube's IFrame Player API once per page (`youtube-api.ts`), creates the player on youtube-nocookie and calls `playVideo()` on ready. Only if YouTube reports `onAutoplayBlocked` (sound refused) and the video still isn't playing 750 ms later (YouTube can report a block for its own autoplay attempt even when playback then goes ahead with sound) does it mute and play, and then it shows a "Turn sound on" button over the player (`.dc-youtube-unmute`, `css/elements/youtube-unmute.css`), which unmutes through the API and removes itself; it also goes if the visitor unmutes with YouTube's own control. If the API can't load it falls back to a plain `autoplay=1` iframe. The poster is cropped to the block's Format (16:9 or 4:3).

### Map location picker

The **Map location** property editor (schema `UmbracoCommunity.MapLocation`, UI `UmbracoCommunity.PropertyEditorUi.MapLocation`) picks one point on the map. It's built for the Codegarden map block (`docs/plans/2026-12-10-codegarden-map-design.md`) but is generic.

- **Editor** (`Extensions/Client/src/property-editors/map-location/`):
  - Paste a Google Maps link or coordinates (`parse-location.ts`, Vitest tests, `npm test`), or click the map, or drag the pin. Nothing is fetched from Google.
  - Short `maps.app.goo.gl` links get a message asking for the full address.
  - The map is MapLibre + our own PMTiles (`/map/copenhagen.pmtiles`, see `tools/map-tiles/`), framed by the tile file's own bounds; a point outside them is kept with a warning.
  - MapLibre's CSS is injected into the shadow root (`?inline`). The worker URL relies on `base: "./"` in the Extensions `vite.config.ts`.
- **Server** (`UmbracoCommunity.Web/Features/Maps/`):
  - `MapLocationPropertyEditor` validates the value and stores it as `{ "lat": …, "lng": … }`, rounded to 6 decimals (`MapLocationValue`).
  - `MapLocationValueConverter` returns a `MapPoint` (`Latitude`, `Longitude`, `Coordinates`, `GoogleDirectionsUrl`).
- **Map block** (`mapBlock` + `settingsMapBlock`): in the ROOT content block grid and the `eventsHome` Block Restrictions rule only. The look follows the prototype artifact *Getting around Codegarden – map prototype*.
  - Content: tagline, title and subtitle, `Locations` ("Places", *Map location items*, min 1) and `ListHeading` ("Places" when empty).
  - Each `MapLocation`: `LocationName`, `Category` (*Dropdown - map location categories*: `main-venue`, `venue`, `food`, `social`, `hotel`, `transport`, `parking`, `other`; the view compares these exact values, an unknown one counts as `other`), `Point`, `Address`, `Description`, `Image`, `Link`.
  - Settings: `ISettingsBlockId`, `ISettingsColour`, `MapHeight` (`medium` / `tall`).
  - The partial (`Models/ContentModels/MapBlock.cs`) adds `Items` (places with a name and a point), `Groups` (places by category in dropdown order, numbered 01, 02… across groups, each with a unique slug from its name, Danish letters spelled out), `ResolvedListHeading` and `IsTall(settings)`.
  - View (`Views/Partials/Blocks/MapBlock.cshtml`, `css/blocks/map-block.css`): the server-rendered list of places, grouped by category, with address, description, image, link and *Get directions* (Google Maps, new tab). It works without JavaScript and is the accessible alternative to the map. Each place is `li#place-{slug}` with `data-place`, `data-category`, `data-lat` and `data-lng` for the map component to pick up.
  - Map (`<dc-map>`, `components/map/`): wraps the block and, near the viewport, lazy-loads MapLibre (`map-renderer.ts`, its own chunk) with the PMTiles tiles, fitting every place.
    - Pins are numbered `<button>`s with a name label (labels hide below zoom 13.5 and flip left near the right edge); only pins inside the map are tab stops. Gestures are `cooperativeGestures`.
    - Places out of view get pills on the map edge (arrow, name, distance), measured from the selected place, else the middle of the map. Pills close together merge into one "Name +N" pill, which zooms to fit its places; never stack or nudge them instead.
    - Place names in the list become buttons (`aria-expanded`). Selecting a pin or a place highlights both (`is-selected`, pins `aria-pressed`), zooms in (16.5), fills the building it's in (or the nearest within about 12 m) in navy under the labels, announces it in `[data-map-status]` and keeps `?place={slug}` with `history.replaceState`. From `--md` the place expands in the list (walking time from the main venue, address, description, links); below it a card under the map shows the same and gets focus. Escape, or selecting it again, clears it and returns focus.
    - *Back to {main venue}* (shown once the map has moved away or another place is selected) selects the main venue. A footer says what distances are measured from and links to the selection (or the main venue) in Google Maps.
    - Every camera move goes through one helper that jumps instead of animating under `prefers-reduced-motion`. Focus rings use `--focus-outline-color` (white on dark backgrounds).
    - If WebGL or the tiles fail, `is-enhanced` is removed and the plain list stays as it is.

### Video Hero

A full-width banner block (`heroBannerWithVideo`) that sits behind the site header and plays a muted, looping background video. It's allowed in the ROOT banner block grid and in the `home` / `eventsHome` Block Restrictions rules.

**Content Properties** (`HeroBannerWithVideo`):
- `Tagline`, `Headline` (max 40 chars, rendered as the page `h1`), `BodyText`, `CallToActionLinks` (max 2, White + Transparent button themes)
- `Video` (Video media type, required) and `MobileVideo` (optional; phones without one get the poster only)
- `PosterImage` (required; crops `desktop` 1920×1080, `desktopSmall` 1280×720, `mobile` 828×1472, preloaded per breakpoint)
- `VideoAltText` (optional): describes the video for screen readers. It becomes the poster `<img>`'s alt (the `<video>` stays `aria-hidden`, and the poster is always there); empty = decorative

**Settings** (`SettingsHeroBannerWithVideo`, Contentment Data List dropdowns):
- `TextAlignment`: `Centre` (default) / `Left`
- `HeroHeight`: `100%` / `90%` (default) / `70%` of the screen
- The view compares these exact strings, so renaming an item value in the backoffice needs a matching change in `HeroBannerWithVideo.cshtml`

**Header hero mode**: `ContentContextService.HasFullWidthHero` adds `hero-full-width` to `<body>` when the page's first banner block is a Video hero. In hero mode `.nav-header` is `position: fixed` (so the hero starts at the top of the page) and the logo, nav and focus ring are white until `body.scroll`. Hero-mode rules live in `header.css` / `header-mobile.css`. Once scrolled the header must look exactly like other pages, so don't add hero-specific scrolled padding or widths.

**Frontend component** (`components/video-hero/dc-video-hero.element.ts`):
- `<dc-video-hero>` reads `data-video` / `data-mobile-video` and picks a source with `(max-width: 767px)`. The `<video>` is `preload="none"` with no `src` until JS sets one, so it never competes with the poster
- Fades the video in on `playing`, and pauses it when off-screen or when the tab is hidden
- `prefers-reduced-motion` or Save-Data: no autoplay; the toggle starts as "Play"
- The pause/play button is required for WCAG 2.2.2. It's hidden when there's no source or the video errors (the poster stays)

**CSS** (`css/blocks/video-hero-block.css`):
- The overlay is never lighter than 55% black, which keeps white text at ≥ 4.5:1 even over a white frame. Don't lighten it to make videos "pop"
- The headline font size is capped at `11vw` so long words fit at 320px
- The content keeps bottom padding clear of the toggle

**Video size limit**: `Constants.Media.MaxHeroVideoBytes` (10 MB) is shared by the preview and `Notifications/HeroVideoSizeValidationHandler`.
- The handler cancels both `ContentSavingNotification` and `ContentPublishingNotification`. Umbraco 18's **Save and publish** goes through `UpdateAndPublishDocumentController`, which a saving-only check doesn't stop
- Persisted block values store a media picker value as a serialised JSON *string*, while editor payloads send an array; the handler parses both

**Backoffice preview** (`Views/BlockPreviewApi/BlockGrid/HeroBannerWithVideo.cshtml`, styles in `wwwroot/css/styles.css`): shows the poster under the same overlay, the text and CTAs, plus pills with each video's name and size. A video over the limit gets a pink `is-warning` pill. New preview views need a rebuild before BlockPreview picks them up.

### Blog Showcase Block

A block that surfaces recent articles from the tenant's Blog page, with optional category/tag filters and a switch between grid and slider layouts.

**Content Properties** (`BlogShowcaseBlock`):
- `Title` / `Subtitle` — via `IContentBlockIntro` mixin
- `BlogCategoryFilter` (IEnumerable\<IPublishedContent\>) — Optional category filter (content picker)
- `BlogTagFilter` (List\<string\>) — Optional tag filter
- `NumberOfPostsToShow` (int) — Defaults to 3, capped at 12 (see `ResolvedNumberOfPostsToShow`)

**Settings** (`SettingsBlogShowcaseBlock`, mixes in `ISettingsBlockId` + `ISettingsColour`):
- `PostDisplay` (dropdown: "Grid" / "Slider") — Layout mode
- `BlockId` — Anchor id (from `ISettingsBlockId`)
- `BackgroundColour` — Block background (from `ISettingsColour`)

**Service** (`Services/BlogService.cs`):
- `GetRecentArticles(currentPage, categoryKeys?, tags?, count)` — Resolves the tenant's `Blog` page via `currentPage.Root().DescendantsOrSelf<Blog>()` and returns its descendants ordered by publish/create date, with optional category/tag filtering.
- `GetBlogPage(currentPage)` — Returns the resolved `Blog` page (used by the partial to render the "Read more on the blog" CTA link).

**View** (`Views/Partials/Blocks/BlogShowcaseBlock.cshtml`):
- Inherits `BlockGridItem<BlogShowcaseBlock, SettingsBlogShowcaseBlock>`
- Card markup is extracted into a `void RenderCard(Article)` local function inside `@functions { ... }` (codebase convention) so grid and slider modes share the same card output
- Slider mode reuses the `<dc-slider>` web component (`.slides-wrapper > .slides > div` structure) and adds `has-buttons` to opt into the explicit-button code path; desktop arrows render inside the intro, mobile arrows inside the slider — same SVG/`data-slider-action` markup as the slider block
- "Read more on the blog" CTA renders as a plain right-aligned text link below the cards (picks up the global `#main-content a:not(.btn)` pink-underline animation)

**CSS** (`src/UmbracoCommunity.StaticAssets/src/css/blocks/blog-showcase-block.css`):
- `.dc-blog-showcase-block--grid` / `--slider` modifiers select between layouts
- Slider variant defines `--blog-showcase-slide-width` per breakpoint (1 / 2 / 3 cards + 20% peek at base / `--sm` / `--md`), with column-gap of `var(--unit)`
- Card hover uses an internal image zoom (`__media img` → `scale(1.06)`) instead of card-level `transform: scale()`, so the slides-wrapper's `overflow: hidden` doesn't clip the rounded corners
- `has-bg` / `bg-dark` rules mirror the slider block's pattern; backoffice preview rules in `wwwroot/css/styles.css` are kept in sync

### Tile Grid Block

A grid of tiles of different sizes (stats, text, images, a button), laid out by the editor. Allowed on `eventsHome` (Codegarden) only.

**Content** (`TileGridBlock`): `Title` / `Subtitle` (`IContentBlockIntro`), `Tiles` (Block Grid "Tile grid tiles", 12 columns, `TileGridItem` and `TileGridTitle`). Editors set each tile's width (3 / 4 / 6 / 8 / 12 columns) and height (1 or 2 rows) with Block Grid's own resizing.

**Title tile** (`TileGridTitle`, composes `IContentBlockIntro`, `Views/Partials/Blocks/TileGridTitle.cshtml`): a title and subtitle editors can place among the tiles, for example a 4-column title beside two rows of tiles. It has no background or padding, so it lines up with the tiles and with titles beside content (same size, left-aligned, cap height trimmed). Full width below `--md`. The block's own `Title` / `Subtitle` still render centred above the grid.

**Tile** (`TileGridItem` + `SettingsTileGridTile`): `TileContent` is a Block List ("Tile content items") of `EyebrowBlock` (small uppercase label), `StatBlock` (`Number`, `Label`, `LabelBesideNumber`), and the existing `TextBlock`, `ImageBlock`, `IconBlock` and `CallToActionLinkBlock`. `TileContent` is optional. Settings: `BackgroundColour` (`ISettingsColour`), `BackgroundImage` with `BackgroundImagePosition` (`fill` / `right` / `bottom-right`) and `BackgroundImageAltText`, and `ContentAlignment` (`top` / `bottom` / `spread`). The view compares those exact values, so renaming an item value in the backoffice needs a matching change in `TileGridItem.cshtml`.

**Layout** (`css/blocks/tile-grid-block.css`): tiles get their spans as `--tile-columns` / `--tile-rows` style properties. Below `--sm` tiles of 3 columns or fewer (e.g. stats) are half width and the rest full width (`--tile-columns-xs`, set in the view), with a lower minimum height; at `--sm` tiles up to 6 columns are half width and wider ones full width (`--tile-columns-sm`, set in the view); from `--md` the real spans and row spans apply. `spread` uses `space-between`, so put a label first and a stat or footnote last (an Eyebrow block works as a footnote). A `fill` image under text gets a 55% black overlay and white text so the text stays readable. A tile with a background image and no content is an image-only tile: the image always fills it, with no overlay, and its `BackgroundImageAltText` setting becomes the image's alt text (empty = decorative). *Right half* and *Bottom right* images sit beside the text only from `--md` on tiles at least 6 columns wide (`dc-tile--wide-md`); otherwise they stack under it. A tile whose colour (white when it has none) is too close to the block's to tell apart (`ColourHelper.ContrastRatio` under 1.1) gets `dc-tile--outlined`, a faint blue border (white on dark colours); the block passes its colour to the tiles as `ViewData["TileGridBackground"]`. The nested tile preview in the block's edit dialog doesn't get that colour, so it shows no outline.

**Content partials**: `StatBlock`, `EyebrowBlock` and `IconBlock` render from `Views/Partials/Blocks/`, which the tile and the BlockPreview `ViewLocations` fallback both use. The button is `Views/Partials/Components/CallToActionLink.cshtml` (model: link, text, colour), shared with the rich text editor's CTA. An Image block honours *Image is circular*.

**Backoffice preview**: the block and tiles render through their front-end partials. Styles in `wwwroot/css/styles.css`.

### Video Showcase Block

A Codegarden-only block (in the `eventsHome` Block Restrictions rule) for surfacing past talks from YouTube, with a link out to more on the channel.

**Content** (`VideoShowcaseBlock`): `Title` / `Subtitle` (`IContentBlockIntro`), `Videos` (Block List of `VideoShowcaseItem`, 1–6), `MoreVideosLink` (optional). Each `VideoShowcaseItem` has `Video` (YouTube video picker), `Speaker`, `Edition`, `Description`. The partial in `Models/ContentModels/VideoShowcaseBlock.cs` adds `PlayableVideos` (skips items without a video, caps at `MaxVideos` = 6), `IsGrid(settings)`, `HasPlaylistOnLeft(settings)` and the item `Byline`.

**Settings** (`SettingsVideoShowcaseBlock`, with `ISettingsBlockId` + `ISettingsColour`): `Layout`, `list` (default) or `grid`; `PlaylistPosition` (generic "Radio button list - left or right" data type), `right` (default) or `left`, list layout only.

**Layouts** (`Views/Partials/Blocks/VideoShowcaseBlock.cshtml`, `css/blocks/video-showcase-block.css`): the block has no surface of its own; only the editor's Background colour (`has-bg`) gives it one, and videos never get their own colours (one pink accent for the play button and current number). "More on YouTube" is a pill row inside the component.
- List: player panel plus playlist from `--md` (`--playlist-left` modifier swaps the columns), with Previous/Next buttons; below `--md` it's an accordion where the open item is filled solid and its header closes it again (side by side, the first video reopens if none is open). Items use `display: contents` on desktop, and the open panel spans `grid-row: 1 / -1` over `repeat(var(--video-count), auto) 1fr` rows and stretches, so its footer (watch link + arrows) lines up with the "More" link in the last `1fr` row.
- Grid: a plain card grid (1 / 2 / 3 columns); each card's title link (stretched over the card) opens a native `<dialog>` rendered once per block, which plays the video with a "02 / 06" count and Previous / Up next buttons (thumbnail + title) to step through the videos as a playlist. The next video starts when one ends (`playYouTube`'s `onEnded`). The dialog is full screen below `--sm`, and its player is capped at `52dvh` tall so the playlist row stays on screen. Card data for the dialog lives in `data-*` attributes on each `data-showcase-item`.

**Behaviour** (`components/video-showcase/dc-video-showcase.element.ts`): enhances the server-rendered markup through `data-showcase-*` hooks (`item`, `trigger`, `panel`, `player`, `play`, `step`; grid: `open`, `dialog`, `dialog-*`, `close`). Closing the dialog stops the video, unlocks scrolling (`body.dialog-open`) and puts focus back on the card last played. Posters are links to YouTube; the element plays them in place through `playYouTube()` (`components/video-pickers/youtube-player.ts`, shared with `<dc-video-picker-youtube>`), so nothing loads from YouTube until a poster is played. Only one video on the page plays at a time, across showcases.

**Backoffice preview**: the block renders a summary card (layout, title, video thumbnails); items use `Views/BlockPreviewApi/BlockList/VideoShowcaseItem.cshtml`. Styles in `wwwroot/css/styles.css`.

### Timeline Block

A roadmap-style block for surfacing phased goals/milestones. Editors create one or more `TimelineEntryBlock` children (each representing a phase label such as "Now", "Next", "Future"), each containing a list of `TimelineGoalBlock` items with a title, optional rich text, and optional tags.

**Content Properties** (`TimelineBlock`):
- `Title` / `Subtitle` — via `IContentBlockIntro` mixin
- `TimelineEntries` (BlockGridModel) — ordered list of `TimelineEntryBlock` children

**Entry** (`TimelineEntryBlock`):
- `EntryTitle` — phase label (rendered as a centred pill on the vertical road line)
- `TimelineGoalItems` (BlockListModel) — ordered list of `TimelineGoalBlock` children

**Goal** (`TimelineGoalBlock`):
- `GoalTitle` (string) — card heading
- `GoalDescription` (IHtmlEncodedString) — optional rich text body
- `GoalTags` (List\<string\>) — optional tag pills; also drive the filter dropdown

**Frontend** (`src/UmbracoCommunity.StaticAssets/src/components/timeline/dc-timeline.element.ts`):
- `<dc-timeline>` — lightweight custom element; wires the `[data-timeline-filter]` select to show/hide `.dc-timeline-goal` cards by `data-tags` attribute

**Layout** (`src/UmbracoCommunity.StaticAssets/src/css/blocks/timeline-block.css`):
- Mobile: single column, no road line
- `--sm`+: vertical pink center line (`::before` on `.dc-timeline`), goals in a 2-column CSS grid (`grid-column: 1` / `2`), pink connector lines (`::after` / `::before` on goal cards) bridging each card to the road. Left connectors attach at `top: 1.5rem`, right connectors at `top: 3.5rem` so they don't join the road at the same point.
- First goal in each entry always starts left (the `goalIndex` counter resets to 0 inside the `@for` loop, not outside it)

**Backoffice preview** (`Views/BlockPreviewApi/BlockGrid/TimelineEntryBlock.cshtml`):
- Renders a single entry (not the full block); always 2-column grid in the preview column, no road line or filter

### Rich Text Editor Style Menu

A custom tiptap toolbar extension is defined in `App_Plugins/RichtextStyles/umbraco-package.json`. It provides a "Richtext styles" dropdown with grouped options for headings, inline formatting, blocks, and lists (including condensed list variants that apply a `no-margin` class to `ol`/`ul` tags).

### Member Authentication (GitHub OAuth)

Community members sign in exclusively via GitHub OAuth — no username/password login. The flow is implemented on top of Umbraco's built-in external login infrastructure.

**Files:**
- `Features/Members/RegisterGitHubAuth.cs` — `IComposer` that registers the GitHub OAuth handler via `AddMemberExternalLogins` / `AddOAuth<GitHubAuthenticationOptions, GitHubAuthenticationHandler>`. Must use `AddOAuth` (not `AddRemoteScheme`) so `OAuthPostConfigureOptions` runs and initialises `StateDataFormat` — using `AddRemoteScheme` directly causes a `NullReferenceException` in `OAuthHandler.BuildChallengeUrl`.
- `Features/Members/GitHubExternalLoginProviderOptions.cs` — configures Umbraco auto-linking with `ExternalOnly = true`: new members are created as Umbraco's [lightweight external members](https://docs.umbraco.com/umbraco-cms/reference/security/lightweight-external-members) (a row in `umbracoExternalMember`, no content node or member-type properties — profile data lives in `MemberProfileStore`, keyed by the member `Key`), auto-approved, added to the `Community Members` group, auto-linked on each sign-in. The `communityMember` alias is still passed to the constructor (required) but unused for external members. For external members Umbraco overwrites `UserName` with the *email* just before `OnExternalLogin`, so that callback must keep setting `UserName` back to the GitHub handle (everything keys off `UserName` = handle). The `OnCreatingTicket` handler in `RegisterGitHubAuth` fetches the member's primary verified email from the GitHub API (the OAuth `email` scope only exposes the public profile email; the `/user/emails` endpoint is needed for private addresses).
- `Features/Members/Migration/ExternalMemberMigrationService.cs` — conversion of existing content-based `communityMember`s to external members, keeping each member's `Key` (so `MemberProfileStore` rows, avatars and the GitHub login link stay attached) and groups. **Runs automatically once per start-up** via `ExternalMemberMigrationStartupJob` (an `IRecurringBackgroundJob`, ~30s after boot, only on the `SchedulingPublisher`/`Single` server role, cross-instance guarded by `ExternalMemberMigrationLease` — a short-lived claim in `umbracoKeyValue` taken under Umbraco's `KeyValues` distributed lock). Switch it off with `ExternalMemberMigration:RunOnStartup = false` (default `true` in `appsettings.json`); once every environment has run it, the job, service and endpoints can be deleted. Manual endpoints remain: `GET /umbraco/umbracocommunityextensions/api/v1/members/external-migration/plan` (dry run) and `POST .../members/external-migration/run?confirm=true[&limit=N]` on `ExternalMemberMigrationApiController` (Extensions project, Members section access, needs a backoffice bearer token). Skips members without a GitHub login, with backoffice comments or property values, or whose key already exists as an external member. Logins are re-saved *after* the swap transaction commits, because Umbraco's `DeleteExternalLoginsOnMemberDeletedHandler` runs post-commit and would wipe them. Until it's run, existing members keep signing in as content members (their login link resolves to the content member first); ExternalOnly only affects newly created members.
- `Features/Members/EarlyAccessLoginHandler.cs` — `MemberLoginSuccessNotification` handler (registered in `RegisterGitHubAuth`) that adds an external member to the `Early access` group on sign-in when their handle (`UserName`, case-insensitive) is listed in the *latest* year of `Features/Mvp/Data/mvp.json`, or when the external content platform marks them as a teammate (`isTeammate` on the profile lookup; the lookup waits at most 4 seconds and a failure just means "not this time"). Add-only: it never removes the group, since editors can also grant it by hand from the Groups tab.
- **Member API gotcha**: `IMemberManager.IsMemberAuthorizedAsync` `int.Parse`s the identity `Id`, which is a GUID for external members, so it throws for them. Check groups with `IMemberManager.GetRolesAsync(member)` instead (as `ProfileAccessService` does). To *change* an external member's groups in the backoffice, use the member's "Member groups" tab (see Backoffice Extensions); Umbraco's own Info view shows them read-only. `GetCurrentMemberAsync`, `GetRolesAsync`, `FindByLoginAsync`, `IsLoggedIn` and `IMemberSignInManager.SignOutAsync` handle both kinds.
- **Forum badges** (`Features/Profiles/ForumBadges/`): the account page's *Forum badges* panel (`<dc-profile-badges-editor>`, `components/profile/`, `css/elements/profile-badges-editor.css`) lists the member's Umbraco forum (Discourse) badges with a checkbox each; the chosen ones (at most `ForumBadgeService.MaxShown` = 8) show as a row of chips under the link pills in the profile hero (`_ProfileHero.cshtml`, `ProfileHeroViewModel.Badges`), on the public profile and live in the account page header; the row is left out when none are chosen, and the compact bar doesn't show it. Each chip links to the badge's page on the forum (`ForumBadge.Url` → `ForumProfileUrl.BadgeUrl`: `https://forum.umbraco.com/badges/{id}/{slug}`, built from the numeric id and a plain slug from `BadgeSlug`, the forum's own slug or one made from the name, never from a forum-supplied URL), opened in a new tab with `rel="noopener noreferrer"`; the url travels in `ProfileBadge.Url` / the API's `url`, so `dc-account-profile-hero` renders the same anchor live. The forum account comes only from the member's own forum link under *Feeds & links* (`ForumProfileUrl.FindUsername`: the first non-removed `https://forum.umbraco.com/u/{username}` link, shown ones before hidden ones, trailing path/query/fragment ignored, username checked by `IsValidUsername`: letters, digits, `._-`, max 60). There is deliberately no fallback to the GitHub handle: forum usernames can differ, and a same-named stranger's badges must never show. `ForumBadgeService.GetMemberBadgesAsync` is the one place this is resolved, for the API, `MemberProfileDataProvider` and so `AccountProfileIdentityService`. `ForumBadgeClient` (typed `HttpClient`, fixed `https://forum.umbraco.com/`, 4s timeout, no redirects) reads the anonymous public `user-badges/{username}.json` and caches per username in `IMemoryCache` (1 hour, failures 5 minutes); any failure is logged and returned as *unavailable*, never thrown. Badge pictures (`image_url`, often a forum-relative `/uploads/...` path) only reach the browser through the feed-submission image proxy; a badge with only a FontAwesome icon name gets the lucide *award* icon (`Views/Partials/Icons/Award.cshtml` / `iconAward`). Choices are stored in `MemberProfileEntity.ShownForumBadgeIds` (JSON column, migration `AddShownForumBadges`); `MemberProfileDataProvider` fills `CommunityProfile.Badges` with the chosen badges the member still holds, and only asks the forum when some are chosen. API: `GET`/`PUT /api/profile/badges` (`ProfileBadgesApiController`, current member, antiforgery; ids the member doesn't hold are dropped, more than 8 is a 400, an unreachable forum a 503). Statuses: `ok`, `noForumLink` (the panel explains how to add the link, linking to `#feeds`), `notFound` (no forum user by that name) and `unavailable`; with no badges it says *no badges yet*. The panel reloads on `dc-member-feeds-changed` and re-announces the shown badges, so adding, changing or removing the forum link updates the header row; chosen ids the new account doesn't hold are ignored, not deleted.
- **GitHub activity** (#357): merged pull requests and issues opened come from the content platform's `pullrequests` / `issues` activity groups (`CommunityProfile.PullRequests` / `Issues`, `ProfileGitHubItem` with the `owner/repo` from the URL via `ProfileActivityService.GitHubRepository`). Each is its own timeline section and dropdown option; pull requests show in Highlights, issues don't (`ProfileTimelineEntry.IsOutsideHighlights`, also covering routine releases). The 12-month counts (merged PRs, issues, issue comments, reviews) come exact from `GET profiles/{id}/github-stats?from=&to=` (`IProfileSyncClient.GetGitHubStatsAsync`); comments and reviews are only counted (`ProfileActivityGraph.IssueCommentsKey` / `ReviewsKey`, dropped with the Issues / Pull requests section via `SectionOf`). If that endpoint fails, PR/issue counts fall back to the listed items and comments/reviews are left out; a failing GitHub group logs a warning and leaves the rest of the profile's activity intact.
- **Package releases**: the platform sends one `packages` activity per release, with the version only in its NuGet address (`https://www.nuget.org/packages/{id}/{version}`, read by `PackageReleases.IdOf` / `VersionOf`) and never the version before it. So `ProfileActivityService` asks NuGet for each package's versions (`IPackageVersionLookup` / `NuGetVersionLookup`, `api.nuget.org/v3-flatcontainer/{id}/index.json`, cached a week, 15 minutes when NuGet can't be reached, at most 40 packages per profile). A release of the package's first listed version is a *new package* (`ProfilePackage.IsNew`, label "New package"); a stable release whose major number is higher than that of every stable version below it (4.2.1 → 5.0.0, 0.9 → 1.0) is a *major release* (`PackageReleases.IsMajorRelease`, `ProfilePackage.IsMajor`, label "v5.0.0, major release" via `ProfileTimeline.ReleaseMeta`). Pre-releases are never major and don't count as earlier versions (6.0.0-beta isn't one, 6.0.0 after it is); the first stable after only pre-releases isn't one; versions are compared by number, so a fix to an older line released after a newer major is routine; an unreadable version, or a package NuGet doesn't know, is routine. Both kinds are highlights (`ProfileTimelineEntry.IsHighlightRelease`), and so is a package's listing on the Umbraco Marketplace (a Packages item linking to `marketplace.umbraco.com/package/{id}`, `PackageReleases.IsMarketplaceListing` / `ProfileTimelineEntry.IsMarketplaceListing`), as a package is listed only once; every other release is routine (`IsRoutineRelease`), shown only under *Packages*. The account page's Timeline panel gets the same label and flags through `ProfileDisplayItem`.
- **Highlight choices**: the timeline's *Highlights* view (no type picked) is, by default, everything except routine package releases and issues. On the account page's *Timeline* panel (`dc-profile-display-editor`, *Highlights* fieldset) a member can tick the sections it's made of instead, and add single items with *Add to highlights* / *Remove from highlights* next to *Hide* and *Pin*. One rule for both pages: `ProfileHighlights.IsHighlight`, used by `ProfileTimeline.IsShown` and mirrored by `isHighlight` in `profile-display.service.ts`. Stored as `MemberProfileEntity.HighlightSections` (JSON, null = default) and `HighlightedActivityIds` (migration `AddProfileHighlightChoices`), carried as `CommunityProfile.HighlightChoices`, saved through `PUT /api/profile/highlights` (`ProfileHighlightsApiController`, antiforgery, `[RequireMemberArea]`, same access as the display choices; body `{ sections, itemIds }`, at most 500 ids) and read with `GET /api/profile/display` (`highlights`, with `defaultSections`). Packages come in two boxes: *New packages and major releases* (`ProfileHighlights.PackageHighlightReleases`, `packages-highlights`) and *Every package release* (`packages`, routine releases too), so the default is exactly `ProfileHighlights.DefaultSections` and shows as ticked boxes; *Reset to default* saves null. An empty list is kept: no section, only the single items. A single item is in the highlights whatever its section, but a hidden item or section stays hidden (`ProfileDisplay.Apply` runs first), and ids no longer in the activity are ignored. With only one section there's no type filter, so everything shows and the editor offers no highlight choices. The editor's own Highlights view follows each change straight away, and `saveHighlights` announces `dc-profile-highlights-changed` on `window`. These choices only change the member's own profile.
- **Full-history timeline**: the profile itself holds each platform group's last 12 months plus its newest items (`ItemsPerSection`), which is what the activity summary and graph, the Community activity feed and counts keep using. The timeline (public profile, every view, Highlights included) and the account page's Timeline editor instead page over the member's **full history**: `ProfileActivityService.GetFullActivityAsync` merges the held items with a cached copy of everything older (`ProfileHistory.Merge`: one item per activity id, per address for meet-ups/packages/PRs/issues (a meet-up as its most notable action), per name for Codegardens). Only groups that may have more are fetched (`CommunityProfile.PartialGroups`: the platform gave a full `limit`), never Social (cross-post judging only covers held posts) or Other (added by hand, always held). **Load guards**: a page request never walks the history. If it isn't cached, the page pages over the held items and `ProfileHistoryFillQueue` (singleton, one entry per handle) gets a fill, worked by `ProfileHistoryFillService` (hosted, every server, at most 2 members at once) through `ProfileActivityService.FillHistoryAsync`: `GET profiles/{id}/activities?group=&limit=100&to=&cursor=` (`IProfileSyncClient.GetActivitiesPageAsync`, `to` = 12 months ago + 7 days overlap) followed to the end, 250 ms between requests, 5-minute timeout, one Information log line per fill (requests, items, duration; no handle). The copy (`ProfileHistorySnapshot`, runtime cache `ProfileActivityHistory:{handle}`) is fresh for 24 h and kept 7 days: a stale copy is still used while a refill is queued. A fill that fails or times out keeps what it got (or the older copy if that had more) and is retried after `FailureCacheMinutes`. Bots (`SearchClient.IsBot`) queue nothing. `ProfileActivityService.ClearCaches` (account deletion, and a paused member's lookups resuming through a link or activity they add) drops it; removed links (rejected sources), hidden items and other choices need no refill, as they are applied after the cache on every request. Pages: the usual `?page=` numbered pager (30 a page, `ProfileTimeline.PageSize`), keeping `type` and other keys. The editor (`dc-profile-display-editor`) gets everything from `GET /api/profile/display` (which waits up to 5 s for a first fill, then says `isLoadingOlderActivity` and the editor shows a note) and pages it client-side with the same pager markup (buttons; focus moves to the *Your activity* heading, the page is announced). Hide, pin and add-to-highlights work for any item; pins are checked against the full history. The pager styles live in `css/elements/profile-timeline.css`, shared by both pages.
- **Events attended**: the platform's `events` activity group (attendance at every event Umbraco imports: Codegarden, Umbraco DK Festival and others; one item per event, in person winning over online, type `event:attended:in_person` / `event:attended:online`, the event name as title, no link; fetched as `ProfileActivityService.EventsGroup`, which is not a section in `PlatformActivityGroups`) becomes `CommunityProfile.EventsAttended` (`ProfileEventAttendance`), shown in the *Events* section (`PlatformActivityGroups.Meetups`) with the meet-ups: same timeline section and dropdown option, counted in the summary's "events", switched off with Events on the Timeline panel, hidden per event by its own id, in Highlights. `events` includes everything the platform's older `codegarden` group returns, so never ask for both (Codegarden would show twice). Each entry is "Attended {event}" with *In person* / *Online* as meta (`ProfileTimelineEntry.IsEventAttended`). Codegarden items (`platform: "codegarden"`, `ProfileEventAttendance.IsCodegarden`) keep the ticket icon (`codegarden`) and the pinned label *Codegarden*; every other event (`platform: "event"`) gets a calendar icon (`attended`) and the label *Event* (the icon is per entry, so the account page gets it too). They're the one kind of item, with talks at Umbraco's events, that needs no URL (`ProfileActivityService.Usable`), so `ProfileFeaturedItem.Url` is nullable and a pinned one renders its title without a link; `ProfileFeatured.EventKind` tells a pinned Events item without a link apart (a meet-up needs a link to be pinned): a loaded talk or event by id, a kept copy by its text ("Spoke at …" is a talk, "Attended Codegarden …" a Codegarden, anything else an event). `ProfileDisplay.StoredChoices` drops stored section keys that no longer exist (e.g. the old `codegarden` one), so saving choices again doesn't fail. A failing `events` fetch logs a warning and leaves the rest intact, like the GitHub groups.
- **Talks at Umbraco's events** (#367): the platform's `talks` activity group (talks given at events Umbraco organises, imported from their Sessionize programmes; type `event:spoke`, the session title as `title`, "Spoke at {event}" as `summary`, dated on the event day, never a link or picture; fetched as `ProfileActivityService.TalksGroup`, not a section in `PlatformActivityGroups`) becomes `CommunityProfile.EventTalks` (`ProfileEventTalk`; not the older `ProfileTalk`, which only dummy data uses). Like events attended it sits in the *Events* section beside the meet-up talks: same timeline section and dropdown option, counted in the summary's "events", switched off with Events, hidden or pinned one at a time, in Highlights and the Community activity block ("gave a talk"), fetched for the full history, and its failing logs a warning and leaves the rest intact. Each entry is the session title with "Spoke at …" as meta and the talk icon (`ProfileTimelineEntry.IsEventTalk`, also `IsTalk`, so Umbraco Wrapped counts it as a talk given); pinned, it's labelled *Talk* (`ProfileFeatured.IsEventTalk`: a loaded talk, or a kept copy without a link whose meta starts "Spoke at ").
- **uProfiles**: the uProfile articles on umbraco.com that feature a member (Umbraco's community spotlight) come from the platform's profile lookup (`uprofiles`: `title`, `url`, `publishedAt`; `PlatformProfile.UProfiles`), not from an activity group, so the whole list always comes with the profile and the full-history fill needs nothing for them. They become `CommunityProfile.UProfiles` (`ProfileUProfile`, newest first, one per address) and sit in the *Blog posts* section with no section or toggle of their own, like Codegarden in Events: hidden with that section or one by one, pinnable, in Highlights and the Community activity block. They have no platform id, so `ProfileUProfile.ActivityIdFor` makes one from the address (`uprofile:` + a hash), and `ProfileUProfile.IsActivityId` is how every place tells them from posts (`ProfileTimelineEntry.IsUProfile`, pinned copies, feed rows). Each shows with the meta "Featured in uProfile" and a sparkles icon (`uprofile`, in `_KindIcon.cshtml` and `profile-kind-icons.ts`); a pin is labelled *uProfile*, and the feed says "was featured in uProfile" in an entry of its own. They are about the member, not by them, so they never count as blog posts: not in the Blog count (`ActivityCounts` only counts platform blog items), the activity summary (`ProfileActivityGraph.Summarise` skips them), the Wrapped numbers, or the Wrapped prompt's "wrote blog posts" (it says they were featured instead). The profile directory's last-active date does count them.
- **No activity found**: when the content platform has nothing for a member (it finds them by GitHub handle only, so someone not active on GitHub has no platform profile), the profile page's Timeline says so (`CommunityProfilePageViewModel.HasNoActivity`: enriched sections shown, not still building, and `ProfileTimeline.Entries` of the activity *before* the member's own choices is empty, so hiding everything doesn't count). Visitors get *No community activity to show yet.*; the owner, and the account page's Timeline panel instead of its pins/sections/timeline (`dc-profile-display-editor`, when no section has items), get *We haven't found any activity for you yet* with *Add your links* (`#feeds`) and *Add activity* (`#add-activity`); styles `.profile-no-activity` in `css/elements/profile-timeline.css`. Links a member adds are **not** sent to the platform yet (`PlatformProfileSyncClient.Notify*` only log) and a link is a claim, not proof of identity, so connecting such a member's activity is a manual check for now, until a verifier exists.
- **Profile addresses** (`Features/Profiles/Slugs/`): a profile's URL is `/{profile page}/{MemberProfileEntity.Slug}`, which starts as the GitHub handle and the member can change on the account page's *Profile* panel (`<dc-profile-address-editor>`, `PUT /api/profile/slug`; GitHub's username rules via `ProfileSlug`, chosen slugs stored lower-case). `GitHubHandle` stays the internal key for everything else (activity, matches, MVP years, badges, `IProfileDataProvider.GetProfileAsync`, `CommunityProfile.Handle`); `CommunityProfileContentFinder` turns the URL segment into the handle via `MemberProfileStore.ResolveSlugAsync` (current slug first, then handles). The handle 301s straight to the *current* slug, one hop however often it changed, and only for shown profiles; that's the only redirect. An address a member moves away from is freed at once (no history is kept), so anyone can take it and old links to it stop leading to them. An address is taken when another member has it as their slug or their GitHub handle (no check against GitHub itself); handles stay reserved to their owner. A member who joins with a handle that is already someone's address gets `{handle}-2` etc. and `SlugNeedsChoosing`, and the editor asks them to choose (saving the stand-in keeps it); conflicts beyond that are handled by contacting us. Badge evidence URLs use the handle for that reason: it always redirects to its owner. Open Badges verifiers fetch the hosted assertion JSON, not the evidence link, so the redirect doesn't affect verification.
- `Controllers/LoginController.cs` — single `POST /logout` action; calls `IMemberSignInManager.SignOutAsync()` which clears all four Umbraco auth cookies (member, external login, 2FA, 2FA remember-me). Plain `HttpContext.SignOutAsync()` is not sufficient.
- `Middleware/OnboardingRedirectMiddleware.cs` + `Features/Profiles/ProfileAutoOnboardingService.cs` — automatic onboarding. The first page request from a signed-in member whose profile isn't `Completed` (no row, `NotStarted` or `InProgress`) sets the profile up and 302s them straight to the tenant's `AccountPage` (`GetSingletonPage<AccountPage>()`, no `returnUrl`; no redirect when the request is already the account page or the tenant has none). Setup: get-or-create the `MemberProfileStore` row, fetch the GitHub profile once (`GitHubProfileClient`, cached via `SetGitHubDefaultsAsync`), write the GitHub name (`member.Name`, else the handle), company and bio as the member's *own* `DisplayNameOverride` / `Headline` / `Bio` (`FillMissingProfileTextAsync`, only fields still null, so earlier edits survive), then `CompleteOnboardingAsync`. `IsProfileVisible` is left alone, so profiles stay hidden until the member shows them. A failed GitHub call still completes with the name; any failure is logged and the request continues. Completed members cost one profile lookup per page request. Non-page requests (`/umbraco`, `/media`, `/api/`, `/logout`, static files) are skipped.
- `Controllers/Render/OnboardingPageController.cs` + `Views/OnboardingPage.cshtml` (+ `css/pages/onboarding-page.css`) — where every GitHub sign-in starts: the header's *Sign in* and a profile's *claim this profile* are links to the tenant's onboarding page with `?returnUrl=` (`SignInLinks.ToOnboarding`, local paths only; no onboarding page = no sign-in button/link). Anonymous visitors get *Create your profile* (a required, never pre-ticked *I have read and agree to the privacy policy* checkbox, linking to `privacy-policy/` under the tenant root, + *Sign up with GitHub*) and a secondary *Already have a profile? Sign in with GitHub* (no checkbox); signed-in members are redirected to the local `returnUrl`, else their account page. Both forms post (antiforgery) to `POST /signin/github` (`Controllers/GitHubSignInController.cs`, attribute-routed like `/logout`; the onboarding page's key in a hidden field gives the tenant). A sign-up without `privacyConsent=true` goes back with `?signup=consent-required#create-profile`; with it, a Data Protection–protected, 15-minute, HttpOnly/Secure/SameSite=Lax cookie (`Features/Members/SignUp/PrivacyConsentCookie`) holds the time and policy version (the `privacy-policy` page's `UpdateDate`, ISO 8601 UTC, via `IPrivacyPolicyVersionProvider`; null without the page). A plain sign-in deletes any such cookie. Both then make the same challenge as Umbraco's `UmbExternalLogin.ExternalLogin` (callback = its `ExternalLoginCallback` through a `ufprt` on the onboarding page, which auto-links/creates the member and redirects to the return URL). **No member is created without agreement** (`SignUpGate`): the GitHub handler's `OnTicketReceived` refuses a sign-in with no member for that GitHub login or email and no valid consent cookie, before the external cookie is written (so no member, login row or profile row), and redirects to the onboarding page with `?signup=no-profile#create-profile` ("We couldn't find a profile for this GitHub account…", sign-up section highlighted, return URL kept); as a safety net `OnAutoLinking` (wrapped in a `PostConfigure` of the GitHub `MemberExternalLoginProviderOptions`) throws for a new member without the cookie. Existing members, pre-policy ones included, just sign in and are never asked. `PrivacyConsentLoginHandler` (`MemberLoginSuccessNotification`) stores the agreement in `MemberProfileEntity.PrivacyPolicyAcceptedUtc` / `PrivacyPolicyVersion` (migration `AddPrivacyPolicyAgreement`; creates the row with `GetOrStartOnboardingAsync` for new members, so auto-onboarding then sends them to their account page; every sign-up overwrites it with the latest) and deletes the cookie; failures are logged, never block sign-in. The account page's Profile panel shows *Agreed to the privacy policy on DD-MM-YYYY*. Account deletion deletes it with the profile row. The old onboarding wizard and its `POST /api/profile/onboarding/start|complete` endpoints are gone; the doc type's `devRelContactForm` property is no longer rendered. If automatic setup failed, the account page's *Profile* panel says so and asks the member to reload (the middleware retries on every page request); it never links to the onboarding page.
- `Controllers/Render/AccountPageController.cs` — renders the member's own account page; redirects unauthenticated visitors to `/`. Pulls the member via `IMemberManager.GetCurrentMemberAsync()` and constructs the avatar URL as `https://github.com/{username}.png`.
- `Views/AccountPage.cshtml` + `css/pages/account-page.css` + `entrypoints/_accountpage.ts` — account page view and styles: a header that previews the public profile hero (the shared `Views/Partials/Profiles/_ProfileHero.cshtml` + `css/elements/profile-hero.css`, also used by `CommunityProfilePage.cshtml`; identity and shown forum badges from `AccountProfileIdentityService.GetHeaderAsync`: the same `IProfileDataProvider` data plus MVP years), with the handle, email, a *View public profile* button and a note while the profile is hidden. `<dc-account-profile-hero>` keeps it live: the services announce changes on `window` (`dc-member-feeds-changed` from `MemberFeedsService`, `dc-profile-details-changed` / `dc-profile-visibility-changed` from `ProfileOnboardingService`, `dc-profile-badges-changed` from `ProfileBadgesService`, like the avatar's `dc-profile-avatar-changed`), so a link added anywhere (e.g. *Add to my links* on a link we found, which `dc-feed-manager` also picks up) shows as a pill straight away. `dc-feed-manager` has no plain Remove: a link only comes off through *This isn't me* in the row's edit mode, whose confirmation calls `DELETE /api/member-feeds/{id}`, which removes the link *and* rejects its address as a source (`ProfileLinkMatchingService.RejectSourceAsync`), so activity found through it stops showing and it is never suggested again (suggestions skip removed links too); adding it back by hand takes back the member's own rejection (`UndoMemberRejectionAsync`), not one made in the match review dashboard. Then a side menu (`<dc-account-nav>`, `components/account/`) with one panel open at a time — `#profile`, `#timeline`, `#add-activity`, `#feeds`, `#badges`, `#mvp-badge` (only those the member is offered; *Badges* once onboarding is done). The Timeline choices (hide, pin, highlights), *Add activity* and link matching/suggestions are offered to every signed-in member (`ProfileAccessService.CanChooseProfileDisplayAsync` / `CanAddActivityAsync` / `CanMatchLinksAsync`); only the member area itself is limited to Early access while sign-in is off — and sign-out at the bottom of the menu. The URL hash picks the panel (a hash naming something inside a panel opens that panel, and any closed `<details>` it names or sits in); without JavaScript all panels show and the menu links are in-page anchors. Below `--md` the menu is a grid of tiles (two columns, three from `--sm`; an odd last tile spans the row) so every section is in view without scrolling sideways, the open one filled blue with a pink edge (`aria-current="page"`), and sign-out is a small link under it; choosing a tile moves focus to the panel's heading and, when the panel starts in the lower half of the screen (or above it), scrolls it into view (smooth unless reduced motion). The *Timeline* panel's `dc-profile-display-editor` draws the member's items as the public profile timeline does, with the shared `css/elements/profile-timeline.css` and `components/profile/profile-timeline-entry.ts` (kind icons in `svg/profile-kind-icons.ts`, kept in sync with `_KindIcon.cshtml`); `GET /api/profile/display` carries each item's timeline details (icon, url, meta, card, month, order) built with `ProfileTimeline` / `ProfileTimelinePreviewService`. Reorderable lists (feeds, pins) share `components/sortable/sortable-list.ts` + `css/elements/sortable.css` (grab handle, up/down buttons, drop line).
- **Profile pictures are resized at display time** (#399): timeline card pictures, pinned items, the community activity block and the add-activity editor serve the stored copies (`ProfileTimelineImageStore`, `ProfileActivityImageStore`, under `/media/`) through signed ImageSharp URLs from `IMediaImageResizer` (`Services/MediaImageResizer.cs`, wrapping `IImageUrlGenerator`: `rmode=min` so nothing is enlarged, WebP except for GIF/WebP, SVGs and non-`/media/` addresses unchanged), at the sizes in `ProfileImageSizes`. The stored copies and the addresses saved in the database stay full size; views resize with `@inject IMediaImageResizer`, and `ProfileDisplayApiController` / `ProfileActivityEntryApiController` hand out resized addresses (the client never sends them back). A timeline card's `data-full-src` keeps the full picture for the enlarge dialog.
- **Delete account** (not a menu item: a quiet `<details id="delete-account">` in the Profile panel's footer, after an `<hr>` and the *Agreed to the privacy policy* line, revealing `<dc-account-delete>` from `components/account/`): the member types their GitHub handle (case-insensitive, a leading `@` allowed; the button is `aria-disabled` until it matches) and `DELETE /api/profile/account` (`AccountDeletionApiController`, antiforgery, body `{ confirmation }`, re-checked server-side with `AccountDeletionService.ConfirmationMatches`) runs `AccountDeletionService`, signs them out with `IMemberSignInManager.SignOutAsync()` and returns 204; the page then `location.replace`s to the tenant's home (`AccountPageViewModel.HomeUrl`). Order: a `DeletedAccounts` note first (handle, `PlatformProfileId`, date; nothing else, upserted per handle), then the profile row and its links, pins, added activity, link matches and season cards in one `SaveChanges` (`MemberProfileStore.DeleteAsync`; children deleted explicitly, not left to cascades); if either fails nothing else happens and the API returns 500 with the member still signed in. Then the Umbraco member (`IExternalMemberService.DeleteAsync`, which takes groups and logins, or `IMemberService.Delete` for a not-yet-migrated content member), `DeleteUserLogins` again and a check none are left, a second profile delete (in case a concurrent page request auto-onboarded them again or a season card being drawn was stored), the avatar media item, the activity pictures (`ProfileActivityImageStore`), the activity caches and the season cards' cached share images; failures there are logged and the result is `DeletedWithProblems` (still 204). Shared per-address data (`ProfileTimelinePreviews`, `SocialPostJudgments`, timeline picture copies) stays. The external content platform is **not** told, and Forms entries / ActiveCampaign are out of scope: moderators see the notes in the *Profile match review* dashboard's *Deleted accounts* tab (`DeletedAccountsApiController`: `GET deleted-accounts`, `DELETE deleted-accounts/{id}`), remove the person from the platform by hand, then press *Done, remove record*. A profile URL with no profile (never set up, hidden, or deleted) renders the claim page with status 404. **Re-joining starts empty:** a profile created (`MemberProfileStore.GetOrStartOnboardingAsync`, the only place rows are made) for a handle still in `DeletedAccounts` gets `MemberProfileEntity.PlatformLookupPaused`. The registered `IProfileSyncClient` is `PausableProfileSyncClient` (wrapping `PlatformProfileSyncClient`), which for a paused handle — or one with no profile row yet but a `DeletedAccounts` note, as during sign-in — sends nothing and answers "nothing found" (no platform profile, so no activity/forum stats/platform MVP years/link suggestions; no link checks, no last-synced, notifications skipped; the early-access teammate check counts as no). GitHub defaults are unaffected. The pause ends when the member adds a link (`MemberFeedsApiController.Add` → `ResumePlatformLookupAsync`, clearing the activity cache) or activity by hand (`MemberActivityEntryStore.AddAsync`, same save; `ActivityEntryChange.ResumedPlatformLookup`); clearing the `DeletedAccounts` note doesn't end it.
- **Name, headline and bio are the member's own text, with no fallbacks** (`MemberProfileEntity.DisplayNameOverride` / `Headline` / `Bio`). GitHub only supplies the starting values, copied in once at onboarding; after that nothing ever falls back to the cached `GitHubBio` / `GitHubCompany` (kept on the row, never shown) and the Profile panel's `dc-profile-details-editor` has no placeholders, "use GitHub" or "don't show" controls for these fields (the photo's *Use GitHub photo* is a separate thing). The name is required: `PUT /api/profile/display-name` returns 400 for empty/whitespace, `ProfileOnboardingService.updateDisplayName` refuses it without a request, and the editor marks the field `aria-invalid` with an inline message and disables Save. `PUT headline` / `PUT bio` accept empty text, stored as null, and a null headline or bio simply isn't shown (profile hero, account header live via `dc-profile-details-changed`, `ProfileSeo.Description`). `ProfileDetailsResponse` is just `{ displayName, headline, bio }`. Migration `CopyGitHubTextIntoOwnProfileText` copied the cached GitHub company/bio/name into still-null own fields once, so profiles kept what the old fallback showed; for completed profiles whose GitHub values were never fetched, the account page runs `GitHubProfileDefaultsService.BackfillFromGitHubOnceAsync` (one fetch per member, fills only still-null headline/bio, failures logged).

**OAuth flow:**
1. The header's *Sign in* links to the onboarding page, whose forms POST to `/signin/github` (`GitHubSignInController`), which challenges `UmbracoMembers.GitHub` exactly as Umbraco's `UmbExternalLoginController.ExternalLogin` does.
2. GitHub calls back to `/signin-github`; `SignUpGate` (in `OnTicketReceived`) stops a sign-up without agreement there.
3. `UmbExternalLoginController.ExternalLoginCallback` (via `ufprt` on the onboarding page) auto-links or creates the member, signs them in and redirects to the return URL.

**Header integration:**
- `MenuViewModelBuilder` checks `HttpContext.User.Identity.IsAuthenticated` via `IHttpContextAccessor` and — when signed in — populates `MemberDisplayName` and `MemberAvatarUrl` from the current user's claims.
- `Menu.cshtml` renders a *Sign in* link to the tenant's onboarding page with the current page as `returnUrl` (signed-out; hidden when the tenant has no onboarding page) or a circular avatar with a hover dropdown showing the display name, *Your account*, *Your Umbraco Wrapped* and sign out (signed-in; the links are the shared `Views/Shared/Components/Menu/_MemberLinks.cshtml`). The mobile header hides `.nav-end`, so the open burger menu ends with an account section (`nav-account`, `RenderMobileAccount` in `Menu.cshtml`, styles in `header-mobile.css`, hidden on desktop): the avatar and name with the same links, or the same *Sign in* link, under the same rules. *Your Umbraco Wrapped* (`MenuViewModel.WrappedUrl`, the account page + `#season-card`) shows only while a season is open to the member and the member area is open for them (`SeasonCardInvitations.ForMenuAsync`); until they have made a card that season (`HasNewWrapped`) it gets a "New" pill and a pink dot sits on the avatar and the burger button (`.member-new-dot`, navy edge + white ring, `aria-hidden`), with ", new: Umbraco Wrapped" added to those buttons' accessible names (`MenuViewModel.MemberAccountLabel`). The `enableMemberSignIn` toggle on the tenant's Settings node controls visibility of both states. While it's off, anyone can still sign up or sign in through the onboarding page, but the member area is closed to members outside the `Early access` group (`Features/Members/MemberAreaAccess.cs`): `OnboardingRedirectMiddleware` doesn't set up their profile, the account page only says profiles aren't open yet (plus sign-out and *Delete my account*), and the profile APIs marked `[RequireMemberArea]` (everything under `/api/profile` and `/api/member-feeds` except account deletion) answer 403. The APIs have no tenant, so for them it's open when any tenant has sign-in on. Their profiles don't exist either: `MemberProfileDataProvider` returns none for a closed member (owner included, `MemberAreaAccess.IsOpenForMemberAsync`, also any-tenant), so the profile URL is the same 404 claim page as a profile never set up, and the profile directory leaves them out (`VisibleProfilesService`).

**Configuration:**
```json
// appsettings.Local.json (gitignored — never commit)
"GitHub": {
  "ClientId": "<your-app-client-id>",
  "ClientSecret": "<your-app-client-secret>"
}
```
The GitHub OAuth App's callback URL must be set to `https://<host>/signin-github`. If `ClientId` or `ClientSecret` is missing the composer early-returns and GitHub auth is simply not registered (safe for environments without credentials).

### Profile directory

A page per tenant listing the community profiles, searchable and filterable, each card linking to the profile (`communityDirectoryPage`, model `CommunityDirectoryPage`).

- **Who's listed** comes from `Features/Profiles/VisibleProfilesService.cs`, the one rule for listing profiles: the tenant lists profiles (`ProfileTenant.ListsProfiles`: `showEnrichedProfileSections` on and a `CommunityProfilePage`), the profile finished onboarding and is shown (`MemberProfileStore.ListVisibleAsync`; a deleted account has no row), and with sign-in off on the tenant, only Early access members (`MemberAreaAccess`). It returns `VisibleProfile` (member key, handle, slug, name, headline, avatar media key, last change), ordered by name. Hidden, closed and deleted profiles are never listed or counted. Use it for anything new that lists profiles (the site search checks its hits with `ListByMemberKeysAsync`). Profiles are not in the XML sitemap (`SitemapController`), as there will be too many; search engines find them through the directory.
- **Members can stay out of the directory** while keeping a public profile: *List me in the community directory* on the account page's *Your public profile* section (a second switch in `dc-profile-visibility-toggle`, only when the tenant has a directory page; `PUT /api/profile/directory-listing`, `MemberProfileEntity.IsListedInDirectory`, on by default, migration `AddListedInDirectory`). The directory, the site search and the Community activity block read it (`VisibleProfile.IsListedInDirectory`, filtered in `ProfileDirectoryService`, `ProfileSearchService` and `ProfileFeedService`, so it's out of the cards, the count, directory searches, the site search's *People* and the activity feed); the profile page itself is unchanged.
- **Search** (`?q=`) runs in the database: every word must appear in the name (`DisplayNameOverride`, else `DisplayName`), address (`Slug`), GitHub handle or headline, case-insensitive; a leading `@` is ignored. A GitHub name the member has replaced isn't searched.
- **MVP badges** on the cards (current and past MVPs, by `ProfileMvp.Resolve` with the MVP list in the repo only: asking the external content platform for every profile would cost a request each), so a member only the platform knows as an MVP shows as one on their profile but not here. No filters: ones that need activity (packages, talks) aren't there yet. No counts by activity.
- **Order: most recently active first.** `ProfileRecencyService.GetLastActiveAsync` (`Features/Profiles/Feed/`) gives each listed member's last-active date: their newest item in the Community activity block's `ProfileFeedItems` table (any activity, issues and routine package releases included, not only what the feed shows) that `ProfileFeed.IsShown` lets through with their current choices (hidden sections and items, rejected sources, suppressed blog posts, withdrawn added activity), not dated in the future. `ProfileFeedStore.ListNewestPerSectionAsync` picks the newest 3 per member and section in the database (`ROW_NUMBER`, helped by the `MemberKey, Group, DateUtc` index from migration `AddProfileFeedRecencyIndex`), reading only the columns `IsShown` needs, and the result is cached in `IMemoryCache` for 10 minutes; `ProfileFeedJob` clears it after each run on its own server, other servers pick up changes when it expires. Choices, suppressed posts and shown added activity are read fresh on every request. All of a member's items are read only when none of their cached ones is shown, so nothing hidden ever moves a profile up. Equally recent members, and those with no shown activity (after the active ones), stay by name. It's *when*, never *how much*: a portfolio, not a scoreboard. New activity moves a profile up once `ProfileFeedJob` has stored it (every 30 minutes; up to 10 more on other servers); hiding something takes effect at once.
- `ProfileDirectoryService` searches, orders and pages (24 per page, `?page=`, kept in range); `CommunityDirectoryPageController` + `CommunityDirectoryPageViewModelBuilder` build the page, `Views/CommunityDirectoryPage.cshtml` renders it, with an empty state (no profiles at all) and a no-results state. Canonical and prev/next links come from `SeoDataService`'s usual `?page=` handling; the page is `noindex` until the tenant has `showEnrichedProfileSections` on.
- The search is a plain GET form, so it works without JavaScript. `<dc-profile-directory>` (`components/profile-directory/`) refreshes the results as the visitor types (300 ms after they stop): it fetches the page for the new query, swaps in `[data-directory-results]`, updates the address with `history.replaceState` and announces the count in a `role="status"` region. If the fetch fails it loads the page normally. Styles in `css/pages/profile-directory.css`.

### Profile links in rich text

Editors link a name to a community profile with the person button in the shared *Richtext editor* data type (Tiptap mark + picker in `Extensions/Client/src/tiptap/profile-link/`, API `CommunityProfilePickerApiController`). Server code in `Features/Profiles/RichTextLinks/`.

- **Every rich text property goes through it.** `RichTextProfileLinkValueConverter` takes over from Umbraco's `RteBlockRenderingValueConverter` (found by type scanning, no `DefaultPropertyValueConverter` attribute) and delegates to it, only rewriting the profile marks.
- **Stored as** `<span data-community-profile="{member key}">name</span>`, turned at render time into a link with the photo and hover-card `data-card-*` attributes, or into plain text. Anything reading the raw value (Delivery API, plain-text outputs) gets the span itself.
- **Who can be linked** is decided per request, like the directory: `VisibleProfilesService` on the page's tenant plus the directory opt-out. Hiding or unlisting a profile turns its links into plain text at once; saving a page with such links gives a warning (`RichTextProfileLinkSaveWarningHandler`), never a block.
- **Block previews differ on purpose**: under `IsBlockPreviewRequest()` (which is why the Web project references BlockPreview) links that won't show get `dc-profile-link-missing`, styled only in `wwwroot/css/styles.css`.
- **Styles live twice**: `css/elements/profile-link.css` (+ `profile-link-card.css`) for the site, `wwwroot/css/styles.css` for previews. Change both.

### Community activity block

A full-width wall of what people in the community have been up to lately, with one card swapped every few seconds (`communityActivityBlock` + `settingsCommunityActivityBlock`). Editors put it on an ordinary content page, so a community hub can be built from blocks. It's in the ROOT block grid and the `home` Block Restrictions rule only. Code in `Features/Profiles/Feed/`.

- **Filling it**: `ProfileFeedJob` (recurring, every 30 minutes, first run 3 minutes after start-up, `Single`/`SchedulingPublisher` only) goes through the finished, shown profiles (`MemberProfileStore.ListVisibleAsync`). It reads each one's activity exactly as their profile timeline does (`ProfileActivityService.EnrichAsync`, cached per member, then `ProfileTimeline.Entries`). It stores the items `ProfileFeed.IsStored` lets in (any activity with an activity id and title, never Discord messages; LinkedIn posts are in, as they show on the profile, and a cross-post shows once, linking to a copy that isn't on LinkedIn when there is one, see `ProfileTimeline.MergeCrossPosts`), through `ProfileFeedStore.SyncMemberAsync`, in the `ProfileFeedItems` table (`ProfileFeedItemEntity`: member key, activity id, section, icon, title, url, meta, own picture, date, first seen, `InFeed`; unique per member + activity id; migrations `AddProfileFeedItems`, `StoreAllProfileActivity`). `InFeed` marks what `ProfileFeed.IsIncluded` puts in the feed; the rest (issues, routine releases) is only there for the profile directory's order, and `ProfileFeedStore.ListAsync` reads only `InFeed` rows. New activity shows within one run. Items that left a member's activity are deleted, but only:
  - when the external content platform loaded, so an outage never empties the feed;
  - in sections that still have items;
  - back to the oldest current item. Older items fall out of the platform's window; they weren't removed.

  A member whose social posts are still being judged for cross-posts is skipped until the next run.
  It waits `ProfileFeedJob.ProfileSpacing` (1 s) between profiles, so a run with nothing cached (after a restart or deploy) stays under the content platform's rate limit; a profile that hits it isn't loaded that run.
  Each run also fetches previews for the member's feed items from the last 60 days (`CommunityActivityPictureService.WarmUpDays`) through `ProfileTimelinePreviewService.AddCardsAsync`, a few per member per run, newest first, so their cards get pictures.
- **What's in it** follows the Highlights rule (`!ProfileTimelineEntry.IsOutsideHighlights`, so no issues and no routine releases). An item also needs a title and an activity id, and is never a Discord message. The member's own Highlights choices don't apply.
- **Visibility is checked when the feed is read, never trusted from the table** (`ProfileFeedService.GetPageAsync` + `ProfileFeed.IsShown`, on every page request; nothing is cached). An item shows only when:
  - its profile is one `VisibleProfilesService` lists for the tenant and is listed in the directory;
  - the member doesn't work at Umbraco HQ (`VisibleProfile.IsTeammate`, from `MemberProfileEntity.IsTeammate`, migration `AddTeammateAndFeedPreviewSource`). `ProfileFeedJob` records it on each run, via `MemberProfileStore.SetTeammateAsync`: HQ when the member is in the **Umbraco HQ** member group (`Features/Members/HqMemberGroup`, the same group Community stats uses; editors tick it on the member's Groups tab for HQ people the platform doesn't know), else the content platform's `isTeammate` (`CommunityProfile.IsTeammate`). With the platform down and the member not in the group, or the group unreadable, what was known is kept. New HQ profiles, and group changes, take effect on the next run (up to 30 minutes);
  - the member hasn't hidden its section or the item;
  - its source isn't one the member rejected;
  - it isn't a suppressed community blog post (`ISuppressedBlogPosts`);
  - if added by hand, it's still verified;
  - it isn't dated after today.

  So hiding a profile, a section or an item takes it out at once. Deleting the account deletes the member's feed rows with the profile (`MemberProfileStore.DeleteAsync`).
- **Grouping**: one entry per person + section + UTC day ("merged 4 pull requests", `ProfileFeed.Group` / `Summary`), shown as one card linking to the person's profile and the entry's first item (with "and N more" for the rest). There are no counts across people and no ordering by amount: it's a feed, not a leaderboard.
- **Content**: `Title`/`Subtitle` (`contentBlockIntro`) `NumberOfEntries`, how many cards are on screen at once (empty or 0 = 10, at most `CommunityActivityWall.MaxVisible`, `VisibleFor`); whatever it says, the view reads the 100 newest cards (about 5–6 days) (`CommunityActivityWall.MaxCards`, through `Pool`), so there are always cards waiting to swap in, and `IncludedSections` (*Include*), the sections to show (none ticked = all), e.g. all but blog posts on a page that already lists them. Its data type, *Checkbox list - community activity sections*, is a Contentment Data List on our own data source `CommunityActivitySectionsDataSource`, which offers the sections that have items in `ProfileFeedItems` (`ProfileFeedStore.ListSections`), labelled and ordered as on the profile page; `ProfileFeedService.GetPageAsync(onlySections:)` filters on them in the database. **Settings**: `ISettingsBlockId` (checked by `CommunityActivityWall.SafeAnchor`, as it goes in the block's `<style>`) + `ISettingsColour`. The old `ShowLoadMore` toggle is still on the settings type but ignored; remove it in the backoffice.
- **View** (`Views/Partials/Blocks/CommunityActivityBlock.cshtml`, `css/blocks/community-activity-block.css`): a full-width wall of cards (`width: 100vw` breakout, grid capped at 120rem), one card per entry (`Views/Partials/Profiles/_ActivityCard.cshtml`): a picture from `CommunityActivityPictureService` (only what this site already holds, never fetched on a page request: per item, the member's own picture, else our copy of its thumbnail (`ProfileFeedItem.PreviewSourceUrl`, e.g. a video's), else our copy of its page's share image kept by `ProfileTimelinePreviewStore`, unless 3 or more kept pages share that image (`CommunityActivityPictureService.SiteWideImageMinPages`: a site's default such as the forum logo, NuGet's package icon or a meet-up group's photo; the list is cached an hour)), shown whole (`object-fit: contain`, so logos and share images with text aren't cut off) over a blurred copy of itself, or a tinted panel with the section's icon (`CommunityActivityWall.ToneOf`, one identity colour per section), the person's avatar overlapping it like the blog cards (linking to their profile, out of the tab order and hidden from screen readers, as the name is the same link), "**Name** published a blog post", the first item's title (and "and N more"), then the section and day (*Today*, *Yesterday* or DD-MM-YYYY). Cards have a fixed height, so a swap never moves the page. Columns go 1 / 2 (`--sm`) / 3 (`--md`) / 4 (`--lg`) / 5 (`--xxl`), always two rows from `--sm` (three cards on a phone): the server renders up to 10 (`CommunityActivityWall.MaxVisible`, fewer when *Number of entries* says so) in `[data-activity-slot]`s, the newest with a topic and person of their own first (`CommunityActivityWall.TopicOf`: section + first item's address, or title without one, so four people at one event make one card on screen; one busy person doesn't take up a row), then new topics by anyone; two cards about one thing are never on screen together, so with fewer topics than slots fewer cards show, and CSS hides the slots beyond the rows; the rest go in a `<template data-activity-pool>`. The links in a card only get the pink highlight on hover.
- **Swapping** (`<dc-community-activity>`, `components/community-activity/`): every 4 seconds (`data-interval` overrides) one card in a random visible slot (never the one swapped last) is swapped for a waiting one with one of four transitions (`transitions` in the element: focus, flip, slide, pop; random, never the same twice in a row, recorded on the slot as `data-activity-transition`), then glows pink briefly (`is-arriving`). Waiting cards are the pool plus those in slots the screen is too narrow to show, minus any whose `data-activity-topic` is on another card on screen; of those, cards of someone not on screen (`data-activity-person`) are preferred, else of someone not in a slot right beside, above or below; then cards not shown yet go first, then a random one of the half shown longest ago, so everything comes round. It waits up to 1.5 s for the incoming card's pictures. It pauses while hovered, while focus is inside, off screen and in a hidden tab. A pause/play button (WCAG 2.2.2) shows only when there is something to swap in; with `prefers-reduced-motion` the wall starts paused and swaps without animation once played. Swaps aren't announced. Without JavaScript, and in the backoffice preview (`is-preview`: no breakout, no pool, no pause button), the newest cards just stay; the preview's card styles are a copy in `wwwroot/css/styles.css`, so change both.
- There's no RSS feed for it. Nothing shows until the tenant lists profiles (`ProfileTenant.ListsProfiles`).

### Site Search

The nav search icon is wired to a `SearchPage` doc type backed by Umbraco's Examine published-content index (`Umb_PublishedContent`, resolved through `IActiveIndexManager`). A typed `SearchService` (`Services/SearchService.cs`) queries the index with multi-tenant scoping — results are filtered to descendants of the current request's content root, so search on Site A doesn't leak Site B hits. The index also holds member-protected pages, so only hits whose stored `Sys_Protection` is public are returned. Fields are named `Field_{alias}_{kind}` (see `PublishedContentIndexFields`), and block editors index their text already extracted. HTML is stripped from excerpts before display. The render controller (`Controllers/Render/SearchPageController.cs`) hands the results off to a `SearchPageViewModel` for the `SearchPage.cshtml` view to render.

- **Matching:** `SearchQueryBuilder` turns the query into words (letters/digits only, filler words dropped, accents folded) and builds a Lucene `NativeQuery` matching each word exactly, by its root (`speaking` → `speak*`) and, on title-like fields, with small typos. Titles are weighted 3×. The raw query text never reaches Lucene; queries with no usable words fall back to `ManagedQuery`.
- **People:** on the Community site only (root `Home`, like community blog posts) and only when the tenant lists profiles, a *People* group of up to 6 matching community profiles (avatar, name, "Community profile", headline, linking to the profile) sits above the page results on page 1, outside their count and paging (`Features/Profiles/Search/`). Only the profile's **name** is searched: a dedicated Examine index (`CommunityProfilesIndex`, one entry per profile keyed by member key, holding only the name; accent-folding analyzer) queried with the same `SearchQueryBuilder` matching. The index only finds candidates: `ProfileSearchService` checks every hit against `VisibleProfilesService.ListByMemberKeysAsync` plus the directory opt-out, and renders from the database, so hiding a profile, closing the member area or deleting the account takes it out of search at once on every server. Examine indexes are per server: `CommunityProfilesIndexer.RefreshAsync` updates the entry on the server where the name, visibility or directory choice changed (`ProfileApiController`; `AccountDeletionService` removes it), and `CommunityProfilesIndexJob` rebuilds the whole index 20 s after start-up and every 10 minutes on **every** server, so a rename or newly shown profile can take up to 10 minutes to be found on another server. A search that only finds people isn't "no results" (no AI suggestions, "No pages match" instead), and the search term log gets a total that includes them.
- **Searchable pages:** `IPublishedContent.IsSearchable()` (`Extensions/PublishedContentExtensions.cs`) is the one definition, shared by search and suggestions.
- **Suggestions:** with 0 keyword results the page shows up to 4 AI-matched pages; with 1–3, a "Related results" section of up to 3 more. Both come from `ContentSuggestionService` (Umbraco.AI.Search, also behind the 404 page's suggestions via `PageNotFoundSuggestionService`), rendered with `Views/Partials/Components/PageSuggestions.cshtml` and `dc-page-suggestions` styles. Paid lookups are cached per tenant/query and limited by `SuggestionBudget` (no bots, 20/hour per visitor, 60/minute site-wide). Suggestions need a default *Embedding* profile and a built AI index; the Google and Anthropic Umbraco.AI providers are chat-only, so use OpenAI, Microsoft Foundry or Amazon.

See [`docs/tutorials/foundations/site-search-with-examine-externalindex.md`](docs/tutorials/foundations/site-search-with-examine-externalindex.md) for the full walkthrough.

**Search term logging** (`UmbracoCommunity.SearchTracker`): on page 1 of a search, `SearchPageController` calls `ISearchTermRecorder.Record(root.Key, query, total, HttpContext)`. The recorder drops bots, repeat searches and floods, normalises the term (lower-cased, emails and long numbers masked) and queues it; a background writer adds it to one row per site/day/term (`SearchTrackerTermDaily`). No IP, user agent or member id is stored, and a retention sweep deletes rows older than `SearchTracker:RetentionDays` (default 365). The *Search Terms* dashboard in the Content section scopes sites by the user's start nodes. See [`src/UmbracoCommunity.SearchTracker/README.md`](src/UmbracoCommunity.SearchTracker/README.md).

### Vite Integration

Custom Vite integration for Umbraco:
- Manifest-based asset loading in development and production
- Helper in `Vite/` directory for generating script/style tags
- PostCSS with custom rhythm mixin for consistent spacing
- Single build target here: the public website (`npm run build`). Backoffice extensions build separately, from each `*/Client/` Vite project (library mode, externalising `@umbraco/*`)

### SEO and Schema Markup

The site implements structured data using Schema.NET for better search engine visibility:

**Schema Builders** (`ViewModelBuilders/Schema/`):
- `OrganizationSchemaBuilder` - Builds Organization schema from site settings (multi-tenant configurable, falls back to Umbraco defaults)
- `ArticleSchemaBuilder` - Builds Article schema for blog posts with headline, datePublished, dateModified, author, image, publisher
- `BreadcrumbSchemaBuilder` - Builds BreadcrumbList schema from content hierarchy

**Meta Tags** (`Views/Shared/Components/MetaTags/MetaTags.cshtml`):
- Title format: `Page Title | Site Name` (page-first for better SERP visibility)
- Open Graph tags: og:title, og:description, og:type, og:site_name, og:locale, og:image, og:url
- Twitter Cards: summary_large_image format
- Canonical URLs with pagination support (prev/next links)
- Robots meta tag with configurable directives per page

**Configuration**: Organization data is tenant-configurable via `SocialSettings` document type (OrganisationName, OrganisationUrl, OrganisationLogo). Falls back to Umbraco defaults if not configured.

### Web Bot Auth Key Directory

`GET /.well-known/http-message-signatures-directory` publishes the Ed25519 public key (JWKS) that Umbraco's crawler signs its requests with, so Cloudflare can verify it as a known bot. The response itself is signed (RFC 9421: `tag="http-message-signatures-directory"`, covered `"@authority";req` and `"content-digest"`, `alg="ed25519"`, `keyid` = JWK thumbprint, `created`/`expires`), freshly on each request with a 5-minute lifetime and `Cache-Control: max-age=60`.

- `Features/WebBotAuth/KeyDirectoryService.cs` (signing, BouncyCastle, as .NET has no Ed25519), `Controllers/WebBotAuthDirectoryController.cs`, route in `UmbracoEndpointBuilderContextExtensions`.
- Config: `WebBotAuth:SigningPrivateKey` = the PKCS8 PEM private key from the Sphere repo's `generate-crawler-signing-key.ts` (same key the crawler uses as `CRAWLER_SIGNING_PRIVATE_KEY`). A secret: `appsettings.Local.json` locally, an environment variable / Cloud secret in deployed environments, never committed. With no key the endpoint returns 404; an invalid key is logged (never the key) and also gives 404.
- Optional: `WebBotAuth:SignatureLifetimeSeconds` (300), `WebBotAuth:CacheMaxAgeSeconds` (60).
- **Our own outgoing requests use the same key.** `WebBotAuthSigningHandler` (on `LinkPreviewHttpClient` and `FeedSubmissionImageProxyHttpClient`) signs each request like the crawler does: covered `"@authority"` and `"signature-agent"`, `tag="web-bot-auth"`, a nonce, 60 s expiry, `Signature-Agent` = `WebBotAuth:KeyDirectoryUrl` (default the Live directory URL), user agent `WebBotAuthIdentity.UserAgent` (the crawler's). Without a key requests go out unsigned. This is what gets member link previews and icons past Cloudflare's 403 for Azure addresses. To check it works, filter the Log Viewer on `Host`: a failed preview or proxied image logs `(signed|unsigned[, Cloudflare ray …][, blocked by Cloudflare: challenge])` (`WebBotAuthDiagnostics.Describe`), a page read through Cloudflare logs `Link preview for {Host} read through Cloudflare (signed, Cloudflare ray …)`, and the first use logs whether signing is on, with the key id and directory URL.
- The response also carries `Content-Digest: sha-256=:…:` (RFC 9530) over the body; Cloudflare's `http-signature-directory` validator (crates.io) requires it and checks the signature covers it. `@authority;req` is accepted on responses. Re-run that tool against the live URL after changing anything here.

### Open Badges (Umbraco MVP badge)

MVPs (by `ProfileMvp.Resolve`, the same platform-years-else-`mvp.json` rule as the profile's MVP pill), current and past, get an "MVP badges" section on the account page with one download per MVP year that is issued (past years are expired): an Open Badges 2.0 PNG with the assertion JSON baked into an `openbadges` iTXt chunk (`PngBadgeBaker`, by hand), for uploading to Sessionize. Code in `Features/OpenBadges/`; public JSON-LD at `/badges/issuer.json`, `/badges/mvp/{year}.json`, `/badges/assertions/{id}.json` and artwork at `/badges/mvp/{year}.png` (all `ExternalApi` output-cached), member-only download at `/account/badges/umbraco-mvp-{year}.png` (routes in `UseApplicationEndpoints`). No table: the assertion id is `base64url("{handle}:{year}" + emailHash + HMAC)` signed with `OpenBadges:SigningKey` (a secret, ≥32 chars, Local.json / environment only; without it every endpoint 404s and the section is hidden; rotating it breaks issued badges). Recipient is the member's email (their GitHub primary verified address, `member.Email`), as Sessionize connects badges by email: `type: email`, `hashed: true`, `identity` = `sha256$` + hex SHA-256 of the lowercased address with the salt appended (`OpenBadgeRecipient`), salt derived from the key, handle and year (`MvpBadgeTokenService.Salt`), never the plain address; no email, no badge. `OpenBadges:AlwaysEligibleEmails` lists the only exceptions to the MVP rule (staff test accounts get the current MVP year, the newest in `mvp.json`). The profile URL is the assertion's `evidence` (left out on a site without a profile page); the MVP year runs June to June, so `issuedOn` = 1 June of the MVP year; there is deliberately no `expires` (an MVP year stays true, and Sessionize hides expired badges), so past years verify like the current one. Artwork: a designed embedded `Features/OpenBadges/Assets/mvp-{year}.png` wins (only 2026); any other year is composed at runtime from `mvp-template.png` (2026 with the year covered) and `mvp-digits.png` (0–9 in Lato Bold 51px `#283A87`, equal-width digits) with ImageSharp `DrawImage`. Badges are issued from `OpenBadges:FirstMvpYear` (2007) to the current MVP year (newest in `mvp.json`, or the calendar's June-to-June year when newer, so a new year appears on 1 June), resized to `OpenBadges:ImageSize` (400). See [`docs/tutorials/foundations/open-badges-mvp.md`](docs/tutorials/foundations/open-badges-mvp.md).

### Umbraco Wrapped (season cards)

Members see this feature as **Umbraco Wrapped** (menu item, headings, messages, share page "{Name}'s Umbraco Wrapped {year}", share links under `/wrapped/`); the code (`SeasonCard*`, `Features/SeasonCards/`), the `SeasonCards` table, the `SeasonCard` config section, the `api/profile/season-card` route, the `#season-card` account panel anchor and the AI profile alias `season-card` keep the season card names. A season is named after the year it starts in, so the default season (1 December 2026 to 31 January 2027) is Umbraco Wrapped 2026, the year being wrapped.

A signed-in member can have an AI-drawn "season card": an animal that suits them, a line about why, a short personal story and a flat SVG drawing. Code in `Features/SeasonCards/`; on by default, with the season dates deciding when members can make cards. `SeasonCard:Enabled` is only an emergency off switch (e.g. `SeasonCard__Enabled=false` on an environment, no deploy needed). No `SeasonCard` options are in a committed settings file, so every value below is a code default in `SeasonCardOptions`.

- **When**: the season runs `StartMonth`/`StartDay` to `EndMonth`/`EndDay` (default 1 December to 31 January, `Europe/Copenhagen`); members of the `LateAccessGroupName` group ("Season card access") get the latest season outside it.
- **Up to three per season, owner only**: `POST /api/profile/season-card` (`SeasonCardApiController`, antiforgery, always the signed-in member) makes their next card and returns `{ card, cardsLeft }`; once they have made `MaxCardsPerSeason` (3) it answers 409 *You've made all 3 of your Umbraco Wrapped cards for this year.*, other refusals 400 with a message. Cards are never replaced or removed. Each card has a place `Number` 1–3 (unique per member and season, so two servers can't both make the same card; the loser gets the winner's card back) and is made under a per-member lock. Only the member sees their cards, on the account page's *Umbraco Wrapped* panel (`SeasonCardPanelService`, `Views/Partials/Components/SeasonCardPanel.cshtml`, `<dc-season-card>` in `components/season-card/`), newest first, each with its own Share button. The list follows a container query on the section (one column, two from 36rem, three from 57rem), and the card scales its type and spacing with its own width (`cqi` clamps) from about 310px up to its full 26rem, the size it keeps on the share page. The make button counts down (*Make another card — 2 left*), focus moves to the new card's Share button and a `role="status"` line announces it.
- **Keeps drawing when the member leaves**: the API passes the app's stopping token, not the request's, so leaving or reloading the page doesn't stop the card (each model call is still bounded by `GenerationTimeoutSeconds`); a request to a gone client returns an empty result. A request that had to wait for the member's lock while another drew gets that card back if one was stored meanwhile, so pressing the button again doesn't use up a second card. While a card is drawing on this server (`SeasonCardService.IsDrawing`, in memory) the panel says *Your new card is still being drawn* instead of the button; another server doesn't know, but there the unique place number still lets only one of two concurrent cards be saved.
- **Sharing**: each card has an unguessable share id; its share page is `{tenant root}/wrapped/{shareId}` (`SeasonCardContentFinder`, `Views/SeasonCard.cshtml`) and its share image `/wrapped/{shareId}.png` (`SeasonCardImageController`, output-cached and tagged with `SeasonCardRoutes.ImageCacheTag`). The image is a plain endpoint without an Umbraco context, so it only reads the card and whether the profile is shown (`SeasonCardService.GetShareImageSvgAsync`, `MemberProfileDataProvider.IsShownToVisitors`), never the profile itself (resolving an uploaded photo there would fail). The share page: across the top the photo beside the name (one h1 "{Name}'s Umbraco Wrapped {year}" with only the name visible), then the h2 "Umbraco Wrapped: {year} in numbers" ("Umbraco Wrapped {year}" without numbers); below that, from `--md`, the card on the left and big coloured number tiles on the right, then the profile link; stacked on phones in that order. `SeasonCardYearStats.Columns`/`LastSpan`/`FillsCardHeight` lay the tiles out so every row is full (up to three in one row of squares; 4–6 in two columns and 7+ in three, stretched to the card's height, the last tile spanning what is left of its row); without numbers the page is narrower and centred. The numbers (`SeasonCardYearStats`, via `SeasonCardService.GetYearStatsAsync`) count the timeline entries an anonymous visitor to the profile page sees (`ISeasonCardProfileSource.GetVisitorActivityAsync`: hidden profile, sections not open to visitors or a timeline still being built mean no numbers; the member's hidden sections and items are left out), dated in the card's season year, with the profile page's labels and icons (`ProfileActivityGraph.Summarise`). The activity only reaches back 12 months, so they cover the part of the year inside that window; forum replies have no dates, so they show the profile's 12-month total (the activity summary's figure, same gates) on a tile labelled *forum replies in the last 12 months*, in the profile page's place for them, also when the year has no dated activity. Visitors only ever see a card through its link; both are not found while the member's profile is hidden.
- **The model**: told only what the member's public profile shows a visitor (`ISeasonCardProfileSource`), prompt in `SeasonCardPrompt`, the card is about the season year: `SeasonCardPromptInput.From(…, seasonYear)` only samples activity dated in that year or later, and a quiet year (fewer than 6 items) gets at most 5 earlier items marked *background only*, which the instructions say never to present as this year's or build the card around; structured answer `SeasonCardDraft` (the model writes a `plan` for the drawing before the `svg`; the plan is never stored, shown or logged). Every answer is checked and the SVG rebuilt through an allowlist (`SeasonCardSvgSanitizer`) before anything is stored; a failed or invalid answer is asked for once more. A later card is told the animals of the member's earlier cards that season (`SeasonCardPromptInput.ExistingAnimals`, outside the `<profile>` block) and an answer repeating one (trimmed, ignoring case) counts as invalid. The model also gives the animal's kind (`animalKind`), one of the fixed `SeasonCardAnimalKinds.All` (bird, cat family, spider and scorpion…), stored as `SeasonCardEntity.AnimalKind` (migration `AddSeasonCardAnimalKind`; the cards made before it were given theirs by hand, by animal name, with a one-off query on live) for the Community stats dashboard; any other answer is stored as null, never a reason to redraw, and kinds are added rather than renamed, as stored cards keep the old name. For variety across members, each card also suggests a random group of animals to look in first (`SeasonCardAnimalGroups`, 36 groups by habitat, region and family, `ISeasonCardAnimalGroupPicker`), and the instructions steer away from the most common picks (meerkat, owl, fox…). Every new card hides a small Umbraco "U": the model only answers where (`logo`: centre, size, palette colour); the code (`SeasonCardLogo`) clamps it (14–30 wide, whole on the canvas; default spot bottom-right), swaps a colour that wouldn't show for a palette colour measured against the rendered drawing, and appends the official letterform as the drawing's last path, so the page, panel and share image all show it. Logs never carry profile text or the prompt. Cards use the Umbraco.AI chat profile with alias `season-card` (`SeasonCardPrompt.ProfileAlias`) when it exists, otherwise the default chat profile, so cards can have their own model without changing the default other features use (`SeasonCardProfileLookup`, cached a minute, so a new profile is picked up without a restart). Recommended profile: Claude Opus 5.5, max tokens 16000, no system prompt, no temperature (Opus 5.5 rejects it), no contexts or guardrails. `GenerationTimeoutSeconds` (100) gives up on one model call: calls measured at up to about a minute, and two attempts must fit inside Azure's ~230 s request limit.
- **Share button**: uses the browser's share sheet when there is one; otherwise it copies the link and the card turns over (3D, a crossfade with reduced motion) to a back saying *Link copied* with an *Open my Wrapped page* button to the card's share page (#436), then turns back after 5 seconds (`COPIED_RESET_MS`, paused while the pointer is over the card or focus is in it), on a click on the back or on Escape (focus then goes back to Share); the copy is announced through the visually hidden status line, and the back is `inert` while the card faces up. A failed copy shows *Couldn't copy the link* under the button.
- **Inviting others** (`SeasonCardInvitations`): at the top of the share page, above the member, a compact strip asks *What community animal are you?* (a paragraph, not a heading, as it comes before the h1) (`SeasonCardPageViewModel.CallToAction`, `.dc-season-card-cta` in `css/pages/season-card.css`). A signed-in member gets *Make my card* to their account page + `#season-card` while a season is open to them (late access included), the member area is open for them and they haven't made a card this season yet (the same cached check as the header's marker); a visitor gets *Sign up to make yours* (the onboarding page's `#create-profile`) and *I already have a profile* (the onboarding page), both with `returnUrl` = the account page path + `#season-card`, only while the season is open, `enableMemberSignIn` is on and the tenant has both pages (`SeasonCardAccessService.CurrentSeasonYear`, no late access). Outside that, nothing. The fragment survives: it is encoded in the query, in `LocalReturnUrl`, and inside the encrypted `ufprt` callback, and the auto-onboarding redirect leaves a request for the account page alone. The header's *Your Umbraco Wrapped* link and its "new" marker come from the same class (see Header integration). Whether a member has a card this season (`SeasonCardService.HasCardAsync`, `SeasonCardStore.AnyAsync`) is read on every page they view, cached 2 minutes per member and season in the runtime cache, set to true when a card is stored on this server (another server's marker goes when its cache expires); a failure is logged and shows no marker.
- **Account deletion**: `MemberProfileStore.DeleteAsync` deletes the member's cards (by member key) in the same transaction as the profile, and `AccountDeletionService` evicts each card's cached share image.

### Community stats dashboard

A *Community stats* dashboard in the Members section (`UmbracoCommunity.ProfileMatchReview`, manifest `pathname: "community-stats"`), for the same people as *Profile match review* (the `profileMatchReviewers` user group and administrators, same reviewer condition). It shows profile growth and Umbraco Wrapped uptake live, replacing the hand-exported SQL.

- **Data**: `GET /umbraco/profilematchreview/api/v1/community-stats` (`CommunityStatsApiController`, not cached) returns one row per `MemberProfiles` row: handle, slug, created / onboarding completed (UTC), shown, listed in the directory, MVP and HQ status, the profile's name (own name, else GitHub's), and the Umbraco Wrapped cards (number, animal, kind, share id, time) made in the latest season that has started (`SeasonCardSeason.LatestSeasonYear`), read in two queries by `CommunityStatsStore`. No emails. Also the newest MVP year, the Community tenant's profile page URL and Wrapped share-page base (`CommunityProfilePageUrl`: the `CommunityProfilePage` under the `Home` root, and `/wrapped/` under that root) and how many HQ statuses are still unknown.
- **MVP** is `current` / `past` / `no` from the MVP list in the repo (`ProfileMvp.Resolve` without platform years), never asking the platform per member.
- **HQ** (`CommunityStatsGroups.HqStatusOf`) = in the **Umbraco HQ** member group (`CommunityStatsGroups.HqMemberGroupName`, created by its Deploy artifact like *Early access*; editors tick it on the member's Groups tab for HQ accounts the platform doesn't know), or marked a teammate by the external content platform (`IProfileSyncClient.FindProfileAsync` → `IsTeammate`, through `PausableProfileSyncClient`). Group membership is read per member with `IExternalMemberService.GetRolesAsync` (there's no bulk lookup), skipped entirely while the group doesn't exist. Teammate answers come from `TeammateStatusCache` (singleton, `IMemoryCache`): kept 24 hours, a failure 15 minutes (as *unknown*, not *no*); missing ones are asked at most 4 at a time site-wide, 5 seconds each, and a request waits at most 10 seconds for them. Lookups still running then carry on in the background (not tied to the request; stopped only at shutdown), and the response's `hqPending` / `hqFailed` make the dashboard say HQ status is still being checked. Unknown counts as not HQ in the filters and charts; the table shows "(HQ?)". The UI says "HQ status", never the platform's name.
- **UI** (`Client/src/dashboards/community-stats/`): filtering and counting are in the browser, in plain functions (`community-stats.ts`); the charts are hand-rolled SVG Lit elements (`line-chart.element.ts`, `bar-chart.element.ts`, `role="img"` + `aria-label`, the members table as the text alternative). A *Who to count* select (everyone; no HQ; no current MVPs; no MVPs at all; community only = no HQ and no current MVPs, kept in `localStorage`) applies to everything except *Who has a profile*, which counts everyone once in the order HQ → current MVP → past MVP → community. Growth runs from 25-11-2026 by UTC day (earlier test profiles are the starting value; a profile counts as public from the day it was made, as when it went public isn't stored); first cards and the table's *Joined* are Copenhagen time. *Wrapped animals* lists every animal with its kind and card count (sortable by name or cards); the members table has the handle (linking to the profile) and name in their own columns and links each of their cards, labelled with its animal, to the card's share page (plain text while the profile isn't public, as the page is a 404 then); *Kinds of Wrapped animals* groups them by the kind stored with each card (`SeasonCards.AnimalKind`, see Umbraco Wrapped); cards without one show under *Unknown*.

### Security Headers

Uses `Joonasw.AspNetCore.SecurityHeaders` for CSP and security headers:
- Custom CSP builder extensions in `Extensions/CspBuilderExtensions.cs`
- Nonce-based script security via `NonceTagHelper`
- CSP can be disabled per-request via `DisableCspMiddleware`
- HSTS enabled with preload and 1-year max age
- Permissions-Policy configured in `Extensions/WebApplicationExtensions.cs` (includes `clipboard-write=(self)` for share functionality, and delegates `autoplay`, `encrypted-media`, `fullscreen` and `picture-in-picture` to `www.youtube-nocookie.com` / `www.youtube.com`; without that, Chrome only lets YouTube embeds play muted)

## Key Dependencies

Versions are deliberately **not** listed here — they go stale faster than this file
gets updated. Read them from the manifests instead:

- **Backend** — [`Directory.Packages.props`](./Directory.Packages.props) (Central Package Management, so every version for every project lives in that one file)
- **Frontend** — the `package.json` of the relevant Vite project (`UmbracoCommunity.StaticAssets`, or a `*/Client/` backoffice project)

**Backend:**
- Umbraco CMS on .NET
- Entity Framework Core (SQLite + SQL Server providers)
- Joonasw.AspNetCore.SecurityHeaders - Security headers middleware
- Schema.NET - Structured data/schema markup
- Umbraco.Community.BlockPreview - Block preview in backoffice
- Umbraco.Community.Contentment - Extended content editors

**Frontend:**
- Lit - Web components framework
- Zod - TypeScript schema validation
- Vite - Build tool and dev server
- Vitest - Testing framework
- PostCSS with custom rhythm mixin system

## Code Conventions

See [CODE_CONVENTIONS.md](./CODE_CONVENTIONS.md) for detailed coding standards, naming conventions, and architectural patterns used in this project.

## Accessibility

See [ACCESSIBILITY.md](./ACCESSIBILITY.md) for accessibility standards, implementation details, and WCAG conformance information.

## Important Notes

- **Multi-tenant**: Always resolve content (settings, 404 pages, navigation) relative to the current request's root node — never assume a single root or use hardcoded content paths
- **Git branch**: Main branch is `develop` (not main/master)
- **Database**: Uses Entity Framework Core with SQLite/SQL Server support
- **Security**: Never commit `appsettings.Local.json` - it's gitignored for secrets
- **Frontend dev**: Always run both dotnet and npm dev servers for full HMR experience
- **Models**: Remember to manually generate Models Builder classes after backoffice changes
- **ViewComponents over filters**: Layout concerns (menu, footer, meta tags, favicon) are handled by ViewComponents, not action filter attributes
- **Output Caching**: API endpoints use `[OutputCache]` with policy names from `OutputCachePolicies` class
- **Upgrade Tool**: Use `tools/upgrade-umbraco/` for package version upgrades

## Pending follow-ups

Check intermittently and clear as conditions become true. Nothing outstanding right now — both former entries here (documentation repository links; the article contributors mechanism) turned out to already be resolved on inspection: `DocumentationService.DefaultRepositoryUrl` already defaults to a live, public GitHub URL (`https://github.com/umbraco/Umbraco.Community.Site/blob/develop`), so `ClassifyRelativeLink`'s inert-`<code>` fallback is currently unreachable; and `generate-doc-contributors.js` already attributes per-file from `git log --follow --no-merges`, not "who merged".
