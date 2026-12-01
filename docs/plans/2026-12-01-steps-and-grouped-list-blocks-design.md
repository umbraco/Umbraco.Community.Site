# Steps block and Grouped list block

Source: [umbraco/Umbraco.Community.Site#374](https://github.com/umbraco/Umbraco.Community.Site/issues/374) (Award page). The issue asks for an awards *timeline* and a *winners list*. Both are specced here as generic blocks, with the Award page as their first use, so they can serve other pages (how-it-works, CFP dates, sponsor tiers, speaker lists, credits) without new code.

## 1. Steps block (`stepsBlock`)

A short, ordered sequence of steps shown side by side, each with a marker (number or icon) joined by a line and a card underneath. Mobile stacks them.

**Why not the existing Timeline block?** `timelineBlock` is a vertical roadmap: phase pills with several goal cards each, tags and a filter. This is a flat, horizontal list of 2–6 single cards. Different model and layout, so a separate block rather than a settings switch on Timeline.

### Content (`StepsBlock`)

| Property | Type | Notes |
|---|---|---|
| `Tagline` | `IContentBlockTagline` | "The road to the stage" |
| `Title` / `Subtitle` | `IContentBlockIntro` | "From submission to spotlight" |
| `Steps` | Block List of `StepItem`, min 2, max 6 | |
| `Footnote` | Rich text (minimal toolbar, links) | Optional line under the steps (as in the mockup) |

### Step (`StepItem` + `SettingsStepItem`)

| Property | Type | Notes |
|---|---|---|
| `Label` | Textstring | Small tag on the card. Free text, so it can be a date ("10 February 2027"), "Spring 2027", "Week 1" or empty |
| `Date` | Date picker, optional | If set, rendered as `<time datetime>` and used as the label when `Label` is empty (written out in full, `d MMMM yyyy`) |
| `StepTitle` | Textstring, max 40 | "Submissions open" |
| `Text` | Textarea, max ~140 | One short line |
| `Icon` | Media picker (SVG/image), optional | Replaces the number in the marker (the trophy) |
| `Link` | Multi URL picker, max 1, optional | Makes the card title a link |

Settings (`SettingsStepItem`):

- `Highlight` (toggle, generic *On Off Toggle*): navy card, pink marker. Any step can be highlighted, not only the last; the Award page highlights the Award Show.
- `DashedLine` (toggle, off by default): draws the line *leading into* this step dashed instead of solid. In the mockup the line from step 3 to the Award Show is dashed, so the Award Show step has it on. Ignored on the first step (no line leads into it).

### Settings (`SettingsStepsBlock`)

- `ISettingsBlockId`, `ISettingsColour` (light grey on the Award page)
- `Markers`: *Numbers* (default) / *None* (a small dot on the line instead of a number). A step with an `Icon` always shows the icon

Nothing on the block changes by itself with today's date: what is solid, dashed or highlighted is exactly what the editor set on each step.

### Markup and layout

- `<ol class="dc-steps">` with one `<li>` per step, so screen readers announce "list, 4 items" and the order. The visible number is `aria-hidden`; an icon marker is decorative
- From `--md`: one column per step (`grid-template-columns: repeat(var(--step-count), 1fr)`), markers on a horizontal line drawn per step (a connector on each `<li>` after the first, so each segment can be solid or dashed; `dc-step--dashed` from the `DashedLine` setting). With 5–6 steps, `--md` wraps to 3 per row without the line; the line only shows from `--lg`
- Below `--md`: stacked, markers on a vertical line to the left of the cards
- Highlighted card: `--color-blue` background, white text, pink marker; label tag inverts. Dark block backgrounds keep cards white (as the Slider block does)
- Files: `Views/Partials/Blocks/StepsBlock.cshtml`, `css/blocks/steps-block.css`, no JavaScript

### Backoffice preview

The block has no BlockGrid preview view: BlockPreview falls back to the front-end partial. Each step in the edit dialog uses `Views/BlockPreviewApi/BlockList/StepItem.cshtml` (title, label, and pills for highlight, dashed line, icon and link). Styles in `wwwroot/css/styles.css`.

## 2. Grouped list block (`groupedListBlock`)

A list of rows in one or more titled groups. Each row has a label on the left (with an optional running number) and a prominent name plus a smaller line on the right. Mobile stacks each row.

Award winners are one use: *category → winner, client*. Others: *sponsor tier → sponsor*, *track → speaker, talk*, *role → person, company*, *year → event, city*.

### Content (`GroupedListBlock`)

| Property | Type | Notes |
|---|---|---|
| `Tagline` | `IContentBlockTagline` | Small label above the title |
| `Title` / `Subtitle` | `IContentBlockIntro` | "Meet the 2026 winners", intro |
| `HighlightNumber` | Textstring, optional | The big pink number. Left empty, it shows the total number of rows across all groups (10 on the Award page), so it stays right when winners are added or removed. Fill it in only to override |
| `HighlightLabel` | Textstring, max 40, optional | The words beside the number, "awards, one stage". The highlight only shows when this has text, so blocks that don't want it leave it empty |
| `Groups` | Block List of `GroupedListGroup`, min 1 | |
| `CallToActionLink` | Single URL picker, optional | "Read the 2026 winners post". A blue button, white on dark backgrounds |

### Group (`GroupedListGroup`)

| Property | Type | Notes |
|---|---|---|
| `GroupTitle` | Textstring, optional | "Solution Awards". Without one the rows render with no heading or rule |
| `Items` | Block List of `GroupedListItem`, min 1 | |

### Row (`GroupedListItem`)

| Property | Type | Notes |
|---|---|---|
| `Label` | Textstring | "Best Umbraco Package", pink |
| `ItemTitle` | Textstring | "Block Filter", large |
| `Text` | Textstring, optional | "by Kraftvaerk" |
| `Link` | Multi URL picker, max 1, optional | Links the title (winner's site or case study) |
| `Logo` | Media picker (image/SVG), optional | Small logo beside the title (fixed height, width follows the logo). Decorative (`alt=""`) since the name is right next to it. On a dark background it sits on a small white rounded tile so dark logos stay visible |

### Settings (`SettingsGroupedListBlock`)

- `ISettingsBlockId`, `ISettingsColour` (navy on the Award page; dark colours switch to white titles, pink labels and rules)
- `Numbering`: *None* / *Continuous* (01–10 across groups, as in the mockup) / *Per group* (restart at 01). Zero-padded to two digits
- Values compared as exact strings in the view, like the Video showcase settings

### Markup and layout

- Each group: `<h3>` + a 1 px pink rule, then `<ol>` (or `<ul>` with *None*). For *Continuous*, the second group's `<ol start="9">` keeps the real numbers for assistive tech; the visible zero-padded number is `aria-hidden`
- Heading level: group headings are one below the block title (`h2` → `h3`)
- From `--md`: each row is a two-column grid (label column ~⅓, title ⅔), number and label in pink on the left, a thin divider between rows
- Below `--md`: number, label, then title and text stacked
- Files: `Views/Partials/Blocks/GroupedListBlock.cshtml`, `css/blocks/grouped-list-block.css`, `Models/ContentModels/GroupedListBlock.cs` (`IdHash`, a `NumberedGroups()` helper that works out each group's start number, `ResolvedHighlightNumber` = `HighlightNumber` or the row count), no JavaScript

### Backoffice preview

The block has no BlockGrid preview view: BlockPreview falls back to the front-end partial. In the edit dialog groups use `BlockList/GroupedListGroup.cshtml` (title, row count, first rows) and rows `BlockList/GroupedListItem.cshtml` (logo, title, label, text). Styles in `wwwroot/css/styles.css`.

## Shared

- Data types reused: *On Off Toggle*, CTA links, media picker. New ones named generically: *Radio button list - numbers or none* (`numbers` / `none`), *Radio button list - numbering* (`none` / `continuous` / `per-group`), *Step items* (2–6), *Grouped list groups*, *Grouped list items*
- Block Restrictions: add both to the `eventsHome` rule first (Award page is Codegarden); nothing in either is Codegarden-specific, so `home` can follow
- Content modelling doc and `CLAUDE.md` get a section each once built

## Decisions

- Names *Steps* and *Grouped list* agreed.
- Solid/dashed lines and the highlighted step are set explicitly per step; nothing is worked out from dates.
- Rows get an optional link and logo.
- The highlight number defaults to the row count and can be overridden; its label is editor text.
