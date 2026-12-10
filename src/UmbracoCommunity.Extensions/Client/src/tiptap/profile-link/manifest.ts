export const manifests: Array<UmbExtensionManifest> = [
  {
    type: "modal",
    alias: "UmbracoCommunity.Modal.ProfileLinkPicker",
    name: "Community Profile Link Picker Modal",
    element: () => import("./profile-link-picker.modal.element.js"),
  },
  {
    type: "tiptapExtension",
    alias: "UmbracoCommunity.Tiptap.ProfileLink",
    name: "Community Profile Link Tiptap Extension",
    api: () => import("./profile-link.tiptap-api.js"),
    meta: {
      icon: "icon-user",
      label: "Community profile link",
      group: "#tiptap_extGroup_interactive",
    },
  },
  {
    type: "tiptapToolbarExtension",
    kind: "button",
    alias: "UmbracoCommunity.Tiptap.Toolbar.ProfileLink",
    name: "Community Profile Link Tiptap Toolbar Extension",
    api: () => import("./profile-link.tiptap-toolbar-api.js"),
    forExtensions: ["UmbracoCommunity.Tiptap.ProfileLink"],
    meta: {
      alias: "communityProfile",
      icon: "icon-user",
      label: "Link to community profile",
    },
  },
];
