import { manifests as dashboards } from "./dashboards/manifest.js";
import { manifests as conditions } from "./conditions/manifest.js";
import { manifests as entityActions } from "./entity-actions/manifest.js";
import { manifests as propertyEditors } from "./property-editors/manifest.js";
import { manifests as workspaceViews } from "./workspace-views/manifest.js";
import { manifests as profileLink } from "./tiptap/profile-link/manifest.js";

// Job of the bundle is to collate all the manifests from different parts of the extension and load other manifests
// We load this bundle from umbraco-package.json
export const manifests: Array<UmbExtensionManifest> = [
  {
    type: "backofficeEntryPoint",
    alias: "UmbracoCommunity.EntryPoint",
    name: "Umbraco Community Extensions Entry Point",
    js: () => import("./entry-point.js"),
  },
  ...dashboards,
  ...conditions,
  ...entityActions,
  ...propertyEditors,
  ...workspaceViews,
  ...profileLink,
];
