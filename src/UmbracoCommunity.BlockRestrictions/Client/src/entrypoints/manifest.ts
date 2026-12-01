export const manifests: Array<UmbExtensionManifest> = [
  {
    name: "Block Restrictions Entrypoint",
    alias: "UmbracoCommunity.BlockRestrictions.Entrypoint",
    type: "backofficeEntryPoint",
    js: () => import("./entrypoint.js"),
  },
];
