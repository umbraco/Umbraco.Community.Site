export const manifests: Array<UmbExtensionManifest> = [
  {
    name: "Blog Announcements Entrypoint",
    alias: "UmbracoCommunity.BlogAnnouncements.Entrypoint",
    type: "backofficeEntryPoint",
    js: () => import("./entrypoint.js"),
  },
];
