# Map tiles

The map block serves everything from `src/UmbracoCommunity.Web.UI/wwwroot/map/`: no third-party requests.

| File | What it is |
| --- | --- |
| `copenhagen.pmtiles` | Vector tiles for central Copenhagen (OpenStreetMap data, ODbL) |
| `fonts/` | Noto Sans glyphs (OFL, licence in `fonts/OFL.txt`) |
| `sprites/` | Protomaps `light` map icons, derived from Mapzen's [tangrams/icons](https://github.com/tangrams/icons) (MIT, licence in `sprites/LICENSE.md`) |

## Re-extracting the tiles

Needs the [pmtiles CLI](https://github.com/protomaps/go-pmtiles/releases) (v1.31.2 was used). Pick a daily build from [maps.protomaps.com/builds](https://maps.protomaps.com/builds/):

```powershell
pmtiles extract https://build.protomaps.com/20261216.pmtiles src/UmbracoCommunity.Web.UI/wwwroot/map/copenhagen.pmtiles --bbox=12.53,55.655,12.60,55.69 --maxzoom=15
```

The bounding box is `west,south,east,north`. The current one covers Kødbyen (the venue), Central Station and the old town; about 4.4 MB. Widen it if a new place falls outside.

## Fonts and sprites

```powershell
node tools/map-tiles/fetch-assets.mjs
```

Downloads them from [protomaps/basemaps-assets](https://github.com/protomaps/basemaps-assets), pinned to a commit in the script.
