export const manifests: Array<UmbExtensionManifest> = [
  {
    type: "propertyEditorUi",
    alias: "UmbracoCommunity.PropertyEditorUi.MapLocation",
    name: "Map location",
    element: () => import("./map-location-editor.element.js"),
    elementName: "map-location-editor",
    meta: {
      label: "Map location",
      icon: "icon-map-location",
      group: "pickers",
      propertyEditorSchemaAlias: "UmbracoCommunity.MapLocation",
    },
  },
];
