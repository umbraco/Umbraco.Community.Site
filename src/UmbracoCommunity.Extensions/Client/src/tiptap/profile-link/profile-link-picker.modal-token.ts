import { UmbModalToken } from "@umbraco-cms/backoffice/modal";

export interface ProfileLinkPickerModalData {
  /** The text being linked, shown in the headline. */
  text: string;
  /** The page being edited (or, while it's unsaved, the page it's created under): its site decides which profiles can be linked. */
  contentKey?: string;
  /** The member the text already links to, when changing an existing link. */
  currentMemberKey?: string;
}

/** The chosen member, or `remove` to take the link off. */
export type ProfileLinkPickerModalValue = { memberKey: string } | { remove: true };

export const PROFILE_LINK_PICKER_MODAL = new UmbModalToken<ProfileLinkPickerModalData, ProfileLinkPickerModalValue>(
  "UmbracoCommunity.Modal.ProfileLinkPicker",
  { modal: { type: "sidebar", size: "small" } },
);
