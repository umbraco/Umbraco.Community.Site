export const manifests: Array<UmbExtensionManifest> = [
  {
    name: "Umbraco Community Not Found Tracker Entrypoint",
    alias: "Umbraco.Community.NotFoundTracker.Entrypoint",
    type: "backofficeEntryPoint",
    js: () => import("./entrypoint.js"),
  },
];
