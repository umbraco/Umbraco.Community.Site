# Map block (Codegarden map)

Source: [umbraco/Umbraco.Community.Site#433](https://github.com/umbraco/Umbraco.Community.Site/issues/433). Events want an explorable map of the places around Codegarden (venue, parties, hotels, parking, food). Editors pick the places in the backoffice, and visitors can pan and zoom instead of looking at a zoomed-out picture.

**Constraint: no cookies and no third-party requests.** Visitors must not need to accept anything for the map to work. That rules out the Google Maps JS API and embeds on the front end, as well as public tile servers (each tile request sends the visitor's IP to a third party). Everything the map loads comes from our own site.

## 1. Approach

| Piece | Choice | Why |
|---|---|---|
| Renderer | [MapLibre GL JS](https://maplibre.org/), bundled by Vite | Open source (BSD), vector maps, full control over styling, built-in `cooperativeGestures` (two fingers to pan on mobile, Ctrl+scroll to zoom on desktop) |
| Map data | A [PMTiles](https://docs.protomaps.com/pmtiles/) extract of the area around the venue, built from [Protomaps](https://protomaps.com/) OpenStreetMap basemaps | One static file served by us; MapLibre reads it with HTTP range requests through the `pmtiles` protocol. No tile server, no API key |
| Fonts and icons | Glyphs and sprite sheet self-hosted next to the tiles | MapLibre otherwise fetches them from a CDN |
| Style | A Protomaps basemap style, recoloured with the Codegarden tokens | Gives the pink look in the mocks and lets us turn the flag the right way |
| Directions | Plain "Get directions" link per place to `https://www.google.com/maps/dir/?api=1&destination={lat},{lng}` | Nothing loads from Google until the visitor clicks, and then it's Google's own site |

OpenStreetMap data is ODbL: the map must show "© OpenStreetMap contributors" (MapLibre's attribution control does this from the style).

### Alternatives considered

- **Google Maps JS API or embed.** Needs consent (cookies and an IP sent to Google) and a fallback for visitors who decline. The Cookiebot banner isn't authorised for our domains yet (see `Constants.Security.cs`), so the consent-gated tags have never fired. Rejected.
- **Public OSM or commercial tile servers.** Third-party requests per tile, and the OSM tile usage policy doesn't allow production use like this. Rejected.
- **An illustrated map image with positioned pins** (like the 2026 map or Irina's version). No third parties, but not explorable, and it needs redrawing per year. Kept in mind as a possible second mode, not built now.

## 2. Backoffice: Map location property editor

The issue suggests a Google Maps input. Editors are the only users of this editor, so consent isn't the issue, but a Google Maps picker still needs an API key with billing. The only Umbraco package for it, `Our.Umbraco.GMaps`, supports Umbraco `[18.0.1, 19.0.0)` (NuGet, 18.2.1), so it doesn't install on 19.0.0. `Bergmania.OpenStreetMap` (8.2.0) exists too; whether it supports 19 isn't verified, and it would bring its own tile source.

Instead, add our own property editor to the Extensions project, like the YouTube video picker:

- Schema `UmbracoCommunity.MapLocation`, UI `UmbracoCommunity.PropertyEditorUi.MapLocation` (`Extensions/Client/src/property-editors/map-location/`)
- **Paste field**: accepts a Google Maps link (the `@lat,lng` and `!3d…!4d…` forms, and `?q=lat,lng`) or plain coordinates (`55.3959, 10.3883`, what Google Maps copies on right-click). Editors find a place in Google Maps as usual and paste it in. Parsing happens in the element; nothing is fetched from Google
- **Map preview**: the same MapLibre + PMTiles setup as the front end, with a draggable pin to fine-tune the point and click-to-place
- Stored JSON: `{ "lat": 55.3959, "lng": 10.3883 }`, validated server-side (lat −90…90, lng −180…180, 6 decimals)
- Value converter → `MapPoint` (record with `Latitude`, `Longitude`, `GoogleDirectionsUrl`)
- Data type: *Map location* (generic name, reusable outside Codegarden)

**Built (17-12-2026)**, step 3:

- Links prefer the place pin (`!3d…!4d…`), then `q`, `query`, `ll`, `destination` and `center`, then the viewport `@lat,lng`
- Short links (`maps.app.goo.gl`) can't be read without fetching them, so they get a message asking for the full address
- The map starts on the PMTiles file's own centre and bounds, so it follows whatever area the tiles cover. A point outside it is kept, with a warning
- The MapLibre CSS goes into the element's shadow root (`?inline`)
- The editor loads lazily: 1.5 MB (360 kB gzipped) plus the 521 kB worker
- The Extensions Vite build now has `base: "./"`, so the worker URL resolves under `App_Plugins`
- Tests: 20 Vitest tests for parsing (`npm test` in `Extensions/Client`) and 17 xUnit tests for `MapLocationValue`
- Paste, click, drag, clear and the outside-area warning were checked by mounting the element in the backoffice. The *Map location* data type came with the content model (step 4)

## 3. Content model

### `MapBlock` (content, composes `IContentBlockTagline` + `IContentBlockIntro`)

| Property | Type | Notes |
|---|---|---|
| `Locations` | *Map location items* (Block List of `MapLocation`, min 1) | Required, shown as "Places" |
| `ListHeading` | Textstring, optional | Heading over the place list ("Places"); a default when empty |

### `MapLocation` (element)

| Property | Type | Notes |
|---|---|---|
| `LocationName` | *Text string (max 60)* | Required, shown as "Name" |
| `Category` | *Dropdown - map location categories* (Contentment, starts empty) | Required. `main-venue`, `venue`, `food`, `social`, `hotel`, `transport`, `parking`, `other`; sets pin icon and the list grouping. The view compares these exact values |
| `Point` | *Map location* | Required, shown as "Location" |
| `Address` | Textarea, optional | One line per row; shown in the panel |
| `Description` | Rich text (minimal), optional | |
| `Image` | Image Media Picker, optional | Shown in the panel |
| `Link` | Multi URL picker, max 1, optional | "Read more" |

### `SettingsMapBlock`

- `ISettingsBlockId`, `ISettingsColour`
- `MapHeight`: *Radio button list - medium or tall* (`medium` / `tall`; nothing picked = medium)

The initial view fits all pins (`fitBounds` with padding). No stored zoom level, so adding a far-away hotel just widens the view.

Allowed in the ROOT content block grid (Basic blocks group) and the `eventsHome` Block Restrictions rule only, at first.

The content-model partial (`Models/ContentModels/MapBlock.cs`) adds `IdHash`, `Items` (places with a name and a point), `ResolvedListHeading` and `IsTall(settings)`.

## 4. Front end

**Server-rendered first** (`Views/Partials/Blocks/MapBlock.cshtml`): a list of places grouped by category, each with name, address, description, image, link and "Get directions". This is the no-JavaScript version and the accessible alternative to the map, and it's what search engines see.

**`<dc-map>`** (`components/map/`) enhances it:

- Lazy-loads MapLibre and the `pmtiles` protocol (dynamic `import()`) when the block comes near the viewport, so pages without a map pay nothing
- Each pin is an HTML marker rendered as a `<button>` with the place name as its accessible name, so pins are reachable by keyboard
- Selecting a pin or a list item highlights both, flies the map to it and opens the details:
  - **Desktop** (from `--md`): list in a side panel, details replace the list with a Back button (as in the desktop mocks)
  - **Mobile**: map on top, details in a card under the map (as in the mobile mocks)
- `cooperativeGestures: true`, so page scroll isn't trapped on mobile; MapLibre shows the "use two fingers" hint
- `?place={slug}` deep link, kept with `history.replaceState`, like the persona picker
- Focus moves to the details heading on selection and back to the pin/list item on Back; selection is announced in a `role="status"` region
- `prefers-reduced-motion`: jump instead of fly
- If WebGL or the tile file fails, the list stays as it is (no broken map box)

CSS in `css/blocks/map-block.css`, Codegarden pin and map colours as token overrides.

**CSP**: MapLibre's worker is self-hosted: `maplibre-gl-worker.mjs?worker&url` passed to `setWorkerUrl(new URL(workerUrl, import.meta.url).href)`. Production needs no change: the worker is a same-origin file under `/assets/`, and with no `worker-src` the browser falls back to `script-src 'self'`. Development adds `worker-src 'self' blob: localhost:*`, because the worker comes from the Vite dev server. No new external hosts.

## 5. Map data

- `tools/map-tiles/`: a README with the `pmtiles extract` command for a Protomaps daily build and bounding box (venue area + margin, capped max zoom), and `fetch-assets.mjs` for glyphs and sprites. Everything goes in `UmbracoCommunity.Web.UI/wwwroot/map/`, served as plain static files
- The extract is re-run by hand when the area changes (e.g. a new venue city); it's a static file in the repo
- **To verify in the spike**: file size for the area at max zoom 15–16 (expected a few MB to tens of MB, not measured yet); that range requests work for static files on Umbraco Cloud through any CDN in front of it; whether the file belongs in the repo or in Git LFS

### Spike results (16-12-2026)

**Go.** The map renders from our own files with no third-party requests, keyboard-reachable `<button>` markers and cooperative gestures.

- **Size**: Odense centre to Odense Congress Center (`10.33,55.355,10.45,55.425`) at max zoom 15 is 6.5 MB (210 tiles); glyphs and sprites add 0.6 MB. Zoom 15 overzooms cleanly to about 17 at the venue. Small enough for the repo, no LFS
- **First load** in the spike: about 500 kB from `/map/` (5 range requests, 272 kB of tiles), plus the lazy-loaded JS: renderer chunk 1.16 MB, worker 521 kB, CSS 72 kB (before compression). Pages without a map load none of it
- **Range requests** work locally: `206`, `Accept-Ranges`, ETag. `.pmtiles` and `.pbf` need content types (`Features/Maps/RegisterMaps.cs`, a `PostConfigure<StaticFileOptions>`, as Umbraco calls `UseStaticFiles` itself). **Still to check on Umbraco Cloud and its CDN** after the first deploy
- **Vite**: `optimizeDeps.include` for the three packages (dev 504s otherwise); `worker.format: "es"` and an `experimental.renderBuiltUrl` that makes the worker URL relative, because built files are served from `/assets/`, not the root
- **Libraries**: maplibre-gl 6.22, pmtiles 4.5, @protomaps/basemaps 5.7 (all BSD-3-Clause), style `namedFlavor("light")`, English labels. OSM attribution shows in the compact attribution control
- **Licences**: glyphs are OFL; the icons are MIT (derived from Mapzen's tangrams/icons), notice kept in `wwwroot/map/sprites/LICENSE.md`; the style design is CC0. Only the OSM attribution must be visible
- **Not checked**: a full production build served by the site

### Area and test places (17-12-2026)

- The map is centred on **Copenhagen**: Øksnehallen in Kødbyen, Vesterbro (55.6697, 12.5606). The Odense tiles were for the spike only. Now `copenhagen.pmtiles`: `12.53,55.655,12.60,55.69` at max zoom 15 is 4.4 MB (86 tiles), from Kødbyen to the old town
- Test places come from the *Getting around Codegarden – map prototype* artifact (https://claude.ai/artifact/8nN8pweLhM9DmWtaqhJmN4). The initial view fits the five around the venue; Central Station and the tattoo shop sit further out

| Place | Category | Address | Lat, lng |
|---|---|---|---|
| Øksnehallen | Venue (main) | Halmtorvet 11, 1700 København V | 55.6697, 12.5606 |
| Copenhagen Conference | Venue | Tietgensgade 65, 1704 København V | 55.67069, 12.5636 |
| Warpigs | Food | Flæsketorvet 25-37, 1711 København V | 55.6676, 12.5608 |
| Hart Bakery | Food | Høkerboderne 17, 1712 København V | 55.6683, 12.5594 |
| Ismageriet | Food | Flæsketorvet 45, 1711 København V | 55.6671, 12.5619 |
| Central Station | Transport ("Start here") | Bernstorffsgade 16, 1577 København V | 55.6727, 12.5647 |
| Tattoo shop | Other | Klosterstræde 22, 1157 København K | 55.6788, 12.5763 |

## 6. Breakdown

1. **Spike**: extract tiles for the venue area, render with MapLibre in a scratch page, check size, range requests on Cloud, CSP (worker) and rough styling. Go/no-go for the approach
2. **Tile tooling**: `tools/map-tiles/` script + README, glyphs and sprites, attribution
3. **Map location property editor** (Extensions): paste parsing (with unit tests), map preview with draggable pin, schema, value converter, `MapPoint`
4. **Content model**: `MapBlock`, `MapLocation`, `SettingsMapBlock`, data types, Block Restrictions rule, models
5. **Server-rendered view**: place list, directions links, backoffice previews (block + `BlockList/MapLocation.cshtml`)
6. **`<dc-map>` component**: lazy loading, markers as buttons, selection, panel/card, deep link, cooperative gestures, tests
7. **Map style**: Codegarden colours, category pins, label density
8. **Accessibility and QA**: keyboard, screen reader, reduced motion, mobile scroll behaviour, failure fallback; visual regression baseline
9. **Docs**: CLAUDE.md block section, `docs/BUILDING_BLOCKS.md` if the editor pattern is new

1 blocks the rest. After it, 2, 3 and 4–5 can run in parallel; 6 needs 2 and 4.

## 7. Open questions

- Is the area fixed (Copenhagen) or should a tile file be pickable per block? Proposed: one file per site for now
- Who supplies the places list and pictures for 2027?
- Do we want the illustrated map as a later option, or is the vector map enough?
