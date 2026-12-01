export const manifests: Array<UmbExtensionManifest> = [
  {
    name: "Search Tracker Entrypoint",
    alias: "UmbracoCommunity.SearchTracker.Entrypoint",
    type: "backofficeEntryPoint",
    js: () => import("./entrypoint.js"),
  },
];
