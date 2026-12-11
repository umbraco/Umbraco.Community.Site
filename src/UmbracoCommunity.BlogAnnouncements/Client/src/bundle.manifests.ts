import { manifests as entrypoints } from "./entrypoints/manifest.js";
import { manifests as blogAnnouncements } from "./dashboards/blog-announcements/manifests.js";

export const manifests: Array<UmbExtensionManifest> = [
  ...entrypoints,
  ...blogAnnouncements,
];
