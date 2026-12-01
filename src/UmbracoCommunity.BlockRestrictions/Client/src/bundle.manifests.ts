/**
 * Bundle entry point — aggregates all extension manifests for the Umbraco backoffice.
 *
 * Umbraco discovers this file via the umbraco-package.json manifest in the
 * public/ folder, which points to the built output of this entry point.
 * All extension types (entry point, workspace views, property editors, dashboards)
 * are collected here and exported as a single array.
 */
import { manifests as entrypoints } from "./entrypoints/manifest.js";
import { manifests as workspaceViews } from "./workspace-views/manifest.js";
import { manifests as propertyEditors } from "./property-editors/manifest.js";
import { manifests as dashboards } from "./dashboards/manifest.js";

export const manifests: Array<UmbExtensionManifest> = [
  ...entrypoints,
  ...workspaceViews,
  ...propertyEditors,
  ...dashboards,
];
