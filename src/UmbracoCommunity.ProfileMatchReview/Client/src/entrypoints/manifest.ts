export const manifests: Array<UmbExtensionManifest> = [
  {
    name: "Profile Match Review Entrypoint",
    alias: "UmbracoCommunity.ProfileMatchReview.Entrypoint",
    type: "backofficeEntryPoint",
    js: () => import("./entrypoint.js"),
  },
];
