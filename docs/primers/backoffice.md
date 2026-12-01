---
tags: [primer, backoffice, extensions, app-plugins, vite]
---

# Backoffice extensions primer

The [frontend primer](frontend.md) covers the public site and deliberately punts on the *backoffice* — the Umbraco admin UI at `/umbraco`. This repo ships four separate backoffice extension codebases, and this primer threads them together: how an extension reaches the backoffice at all (the App_Plugins manifest), how individual pieces of UI register themselves, how those pieces talk to the secured C# APIs behind them, and why each one is its own little Vite project rather than part of the public-site build.

> Just looking for the folder map? Skip to [Where things live](#where-things-live).

## Four packages, same shape

The backoffice code lives in four Razor Class Libraries, each with a `Client/` folder holding its own TypeScript/Vite project:

| Package | What its backoffice UI does | Built output (`App_Plugins/…`) |
| --- | --- | --- |
| [`UmbracoCommunity.Extensions`](../../src/UmbracoCommunity.Extensions/Client/) | Sessionize dashboard, snapshot-export dashboard, the blog-article entity action, and the event-schedule property editor | `UmbracoCommunityExtensions/` |
| [`UmbracoCommunity.BlockRestrictions`](../../src/UmbracoCommunity.BlockRestrictions/Client/) | The "Blocks" workspace tab on document types, the restricted Block Grid/List property editors, and the file-import dashboard | `UmbracoCommunityBlockRestrictions/` |
| [`Umbraco.Community.NotFoundTracker`](../../src/Umbraco.Community.NotFoundTracker/Client/) | The 404 Tracker dashboard with hit-list and ignore-rule tabs and their modals | `UmbracoCommunityNotFoundTracker/` |
| [`UmbracoCommunity.BlogAnnouncements`](../../src/UmbracoCommunity.BlogAnnouncements/Client/) | The Blog Announcements dashboard — posts/runs/settings tabs and a post-details modal for the Discord announcement pipeline | `UmbracoCommunityBlogAnnouncements/` |
| [`UmbracoCommunity.SearchTracker`](../../src/UmbracoCommunity.SearchTracker/Client/) | The Search Terms dashboard — most-searched and no-result terms per site, with daily trends | `UmbracoCommunitySearchTracker/` |

They don't share a build, a `package.json`, or a `node_modules`. Each is self-contained. That's deliberate — see [Why a separate Vite project each](#why-a-separate-vite-project-each) below. The pay-off is that the four follow an almost identical shape, so once you've read one `Client/` folder you can find your way around the others.

## How an extension reaches the backoffice

Umbraco discovers backoffice extensions through a **`umbraco-package.json`** manifest. The flow is short:

```
public/umbraco-package.json   ← Umbraco reads this at boot
  → declares one "bundle" extension pointing at a built .js file
    → that .js exports a `manifests` array
      → which registers every dashboard, property editor, workspace view, …
```

Each package's manifest declares exactly one extension — a **bundle** — that points at the built JS:

```json
{
  "id": "UmbracoCommunity.BlockRestrictions",
  "name": "Block Restrictions",
  "extensions": [
    {
      "type": "bundle",
      "alias": "UmbracoCommunity.BlockRestrictions.Bundle",
      "name": "Block Restrictions Bundle",
      "js": "/App_Plugins/UmbracoCommunityBlockRestrictions/block-restrictions.js"
    }
  ]
}
```

A *bundle* is the recommended pattern: rather than list every extension in JSON, you point at one JS entry point that registers them all in code. That entry point is **`src/bundle.manifests.ts`**. In the larger packages its job is just to collate the per-area manifest arrays into one exported array (smaller ones declare a manifest or two inline instead):

```ts
import { manifests as workspaceViews } from "./workspace-views/manifest.js";
import { manifests as propertyEditors } from "./property-editors/manifest.js";
import { manifests as dashboards } from "./dashboards/manifest.js";

export const manifests: Array<UmbExtensionManifest> = [
  ...workspaceViews,
  ...propertyEditors,
  ...dashboards,
];
```

The `umbraco-package.json` lives in `Client/public/`, so Vite copies it to the output folder verbatim alongside the built JS. (The `.csproj` keeps the whole `Client/` folder out of NuGet packaging but explicitly re-includes `umbraco-package.json` so the solution can see it.)

## Registering a piece of UI

Every dashboard, property editor, and workspace view is one entry in a `manifest.ts` array. The shape is consistent — a `type`, a globally-unique `alias`, the custom element it renders, a lazy `js` import, a `meta` block, and the `conditions` that decide where it shows up. A dashboard manifest is the clearest example:

```ts
{
  type: "dashboard",
  alias: "Umbraco.Community.NotFoundTracker.Dashboard",
  name: "404 Tracker",
  elementName: "not-found-tracker-dashboard",
  js: () => import("./dashboards/not-found-tracker-dashboard.element.js"),
  meta: { label: "404 Tracker", pathname: "not-found-tracker" },
  conditions: [
    { alias: "Umb.Condition.SectionAlias", match: "Umb.Section.Content" },
  ],
}
```

A few things worth internalising from that one object:

- **`js` is a lazy import**, not an eager one. The element module loads only when Umbraco actually needs to render it, which keeps the initial backoffice bundle small.
- **`conditions` are how you scope an extension.** `Umb.Condition.SectionAlias` pins a dashboard to a section (Content, Settings, …); `Umb.Condition.WorkspaceAlias` (used by the Block Restrictions "Blocks" tab) pins a workspace view to `Umb.Workspace.DocumentType` so it doesn't appear on Media or Member types. Conditions can also be custom — Extensions ships an [`is-blog-node` condition](../../src/UmbracoCommunity.Extensions/Client/src/conditions/) that gates the "create blog article" entity action.
- **`alias` must be globally unique** across every extension in the backoffice, hence the reverse-DNS-ish prefixes (`UmbracoCommunity.*`, `Umbraco.Community.NotFoundTracker.*`).

The extension `type`s in use across the four packages: `dashboard`, `workspaceView`, `propertyEditorUi`, `propertyContext`, `propertyAction`, `clipboardCopy`/`clipboardPastePropertyValueTranslator`, `entityAction`, `condition`, and `modal`. The [Umbraco extension-types docs](https://docs.umbraco.com/umbraco-cms/customizing/extending-overview/extension-types) list the full catalogue; these are the ones this repo actually reaches for.

> Wrapping a native editor is rarely one manifest. The restricted Block Grid/List editors need *six* manifests each (the editor UI, plus clipboard + sort-mode contexts, plus copy/paste/sort actions) and a set of clipboard value translators, because the native block editor's own contexts are filtered by `forPropertyEditorUis` and won't load for a custom UI alias. That whole dance is its own story — see the [wrapping-the-native-block-editor tutorial](../tutorials/refinements/wrapping-umbraco-native-block-editor.md).

## The design system and element shape

Backoffice UI is built with **`@umbraco-cms/backoffice`** — Umbraco's own design system and component library. It re-exports Lit (so you author standard web components) plus a large library of `<uui-*>` components, contexts, and mixins. Two conventions show up everywhere:

- Components extend `LitElement` wrapped in **`UmbElementMixin`**. The mixin plugs the element into Umbraco's **context API** — a dependency-injection-style system where services are *published* onto a parent element and *consumed* by descendants, rather than imported as singletons.
- You obtain a service by **consuming its context token**: `consumeContext(TOKEN, callback)` invokes the callback (now, or later, whenever the service becomes available up the tree) with the resolved service, for example the document workspace or the current entity.

```ts
import { LitElement, html, customElement } from "@umbraco-cms/backoffice/external/lit";
import { UmbElementMixin } from "@umbraco-cms/backoffice/element-api";
import { UMB_ENTITY_CONTEXT } from "@umbraco-cms/backoffice/entity";

@customElement("block-grid-restricted")
export class BlockGridRestrictedElement extends UmbElementMixin(LitElement) {
  constructor() {
    super();
    this.consumeContext(UMB_ENTITY_CONTEXT, (context) => {
      if (!context) return;                              // also called with undefined on disconnect
      this.observe(context.unique, (unique) => { /* load restrictions for this node */ });
    });
  }
}
```

The `if (!context) return` guard matters: the callback also fires with `undefined` when the element disconnects. Elements don't consume `UMB_AUTH_CONTEXT` to call our own APIs any more; that's done once, in the entry point (next section).

Note the Lit import path: most backoffice elements import from `@umbraco-cms/backoffice/external/lit` rather than the bare `lit` package the public site uses, because the backoffice provides Lit at runtime and elements should share that one instance instead of bundling their own. (A few elements in this repo still import bare `lit`; prefer the `/external/lit` path in new code.)

## Talking to the C# APIs

Most of these extensions are a thin UI over a secured backoffice API controller (e.g. `BlockRestrictionApiController`, routed under `/umbraco/.../api/v1` and guarded by `[Authorize(Policy = …)]`). Every `Client/` project calls its controller the same way, following Umbraco 19's extension template.

**The client is generated.** Each project has a `@hey-api/openapi-ts` client in `src/api/`, generated from that project's own OpenAPI document. Run `npm run generate-client` with the site running after you change a controller; the generator empties `src/api/` on every run, so never edit it by hand (anything you write around it, such as error formatting, goes outside `src/api/`). The settings live in `scripts/generate-openapi.js`:

- `throwOnError: true` and `responseStyle: 'fields'`: an SDK call returns `{ data }` on success and throws the error body otherwise, like the backoffice's own HTTP client.
- `baseUrl: false`: the client uses relative URLs (see the gotcha below).

**It's configured once, in a `backofficeEntryPoint`.** The entry point's `onInit` hands the generated client to the auth context:

```ts
// src/entrypoints/entrypoint.ts
import type { UmbEntryPointOnInit } from "@umbraco-cms/backoffice/extension-api";
import { UMB_AUTH_CONTEXT } from "@umbraco-cms/backoffice/auth";
import { client } from "../api/client.gen.js";

export const onInit: UmbEntryPointOnInit = async (host) => {
  const authContext = await host.getContext(UMB_AUTH_CONTEXT);
  authContext?.configureClient(client);
};
```

`configureClient` sets the base URL and `credentials`, so the request carries the backoffice session cookie (v19 signs backoffice users in with a cookie, so there's no token to attach), and binds the backoffice's default response interceptors: a 401 asks the user to sign in again and then retries the request if it was a GET (other methods aren't retried; the user gets a "Some actions were not completed" warning and has to try again), 403s and 404s are handled, and server notifications show as toasts. Elements then just call the SDK: `const { data } = await getSites();`. They don't consume `UMB_AUTH_CONTEXT` or call `client.setConfig`.

> **Gotcha: the backoffice doesn't wait for `onInit`.** Umbraco 19.0.0-rc2 creates the entry-point initialiser and renders straight away; only `appEntryPoint`s are awaited (the template's comment says otherwise). An element can therefore send a request before `configureClient` has run. That's why the generator uses `baseUrl: false`: such a request goes to a relative URL on the same server with the session cookie, and only misses the interceptors for that moment.

> **Gotcha: the interceptors rewrite error bodies.** Every 403 and 404 body is replaced with a generic ProblemDetails, and a 400, 409 or 5xx body is only kept if it has `type`, `title` *and* `status` (`isProblemDetailsLike`). That shapes the server code:
> - A message an editor must read goes on a 400 or 409 built with `Problem(title:, detail:, statusCode:)`; `ProblemDetailsFactory` sets `type`. `BadRequest(new ProblemDetails { Title, Detail })` serialises without `type`, so it's thrown away.
> - Expected outcomes ("no rule yet", "nothing found") are ordinary 200 responses with a body that says so, not 404s, and not empty 204s, which the generated client turns into `{}`.
> - Every action declares `[ProducesResponseType]`, so the generated types are real rather than `unknown`.

→ The secured-API side — routing under `/umbraco`, the `AuthorizationPolicies` you decorate with and OpenAPI registration — is covered by the [backoffice Management API tutorial](../tutorials/foundations/backoffice-management-api-with-auth-policies.md).

## Why a separate Vite project each

Each `Client/` builds in Vite's **library mode** rather than the public site's app/manifest mode:

```ts
// vite.config.ts — BlockRestrictions (the others differ only in names + externals)
export default defineConfig({
  build: {
    lib: {
      entry: "src/bundle.manifests.ts",
      formats: ["es"],
      fileName: "block-restrictions",
    },
    outDir: "../wwwroot/App_Plugins/UmbracoCommunityBlockRestrictions",
    emptyOutDir: true,
    rollupOptions: { external: [/^@umbraco/, /^lit/] },
  },
});
```

The two lines that matter:

- **`outDir`** writes straight into the package's own `wwwroot/App_Plugins/<Name>/`. No copy step, no manifest hand-off — the bundle lands exactly where Umbraco looks for it.
- **`rollupOptions.external`** tells Rollup *not* to bundle those packages — emit bare `import` statements for them and assume the host provides them at runtime. The backoffice ships its own copy of `@umbraco/*` (and Lit) and exposes them through its **import map** (the browser feature that resolves a bare specifier like `lit` to a real URL). Bundling them would ship a second copy and, worse, a second Lit instance that doesn't share the backoffice's reactive context. The exact list varies by package — BlockRestrictions externalises `@umbraco` and `lit`; Extensions externalises only `@umbraco` (its elements import Lit through `@umbraco-cms/backoffice`, so it's already covered); NotFoundTracker and BlogAnnouncements each externalise `@umbraco-cms/backoffice` only.

Why not fold this into the public-site `StaticAssets` build? Because the two targets barely overlap: the backoffice has different module-loading conventions, host-provided `@umbraco/*`, no manifest/HMR story, and a different externalisation list. The repo *did* once build the backoffice from `StaticAssets` behind a `BUILD_TARGET` switch and the gymnastics weren't worth it; each client is small enough to own its toolchain cleanly.

## Building

The backoffice clients are **not** built by `dotnet build` — there's no MSBuild target invoking npm, so you build them by hand when you've changed backoffice TypeScript:

```bash
cd src/UmbracoCommunity.Extensions/Client        # or BlockRestrictions / NotFoundTracker / BlogAnnouncements
npm ci          # first time only
npm run build   # tsc type-check, then vite build → ../wwwroot/App_Plugins/<Name>/
```

`npm run watch` (where present) does `tsc && vite build --watch` for an edit-rebuild loop. There's no HMR for the backoffice — after a rebuild, hard-refresh the `/umbraco` tab to pick up the new bundle. The built output under each package's `wwwroot/App_Plugins/<Name>/` is **gitignored**, not committed — so anything that packages or deploys a backoffice package has to run the npm build first to produce the bundle the RCL then ships as a static web asset.

## Where things live

A `Client/` folder follows this layout (Block Restrictions shown — the others are subsets of the same):

| Path | What's in it |
| --- | --- |
| `public/umbraco-package.json` | The manifest Umbraco reads; declares the bundle. Copied to output verbatim |
| `src/bundle.manifests.ts` | Bundle entry point — collates every area's `manifests` array |
| `src/<area>/manifest.ts` | Per-area registrations (`dashboards/`, `property-editors/`, `workspace-views/`, `entity-actions/`, `conditions/`) |
| `src/<area>/*.element.ts` | The Lit web components those manifests point at |
| `src/entrypoints/` | The `backofficeEntryPoint` that configures the API client (Extensions: `src/entry-point.ts`) |
| `src/api/` | The generated API client (`*.gen.ts`); regenerate with `npm run generate-client`, never edit |
| `src/**/*.test.ts` | Vitest tests, colocated (BlockRestrictions tests its clipboard translators here) |
| `vite.config.ts` / `tsconfig.json` | Library-mode build config; TS targets `@umbraco-cms/backoffice/extension-types` |
| `../wwwroot/App_Plugins/<Name>/` | Build output — the committed bundle Umbraco serves |

## Related docs

- **[`src/UmbracoCommunity.BlockRestrictions/README.md`](../../src/UmbracoCommunity.BlockRestrictions/README.md)** — the deepest worked example of a backoffice package end to end (property editors, workspace view, dashboard, EF Core migrations, dual DB/JSON persistence).
- **[Backend primer](backend.md)** — the C# side these clients call into: controllers, composers, services.
- **[Frontend primer](frontend.md)** — the public-site Vite project, for contrast with the backoffice builds.
- **[`docs/BUILDING_BLOCKS.md`](../BUILDING_BLOCKS.md)** — adding a content block (the *content* side; this primer is the *editor-UI* side).

For *why* specific backoffice pieces are shaped the way they are — wrapping the native block editor, the secured Management API — see the [tutorials suite](../tutorials/README.md).

Hopefully that's enough to find your way around the admin side — happy extending!
