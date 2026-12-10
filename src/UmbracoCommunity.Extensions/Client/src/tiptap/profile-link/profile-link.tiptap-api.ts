import { css } from "@umbraco-cms/backoffice/external/lit";
import { Mark, UmbTiptapExtensionApiBase } from "@umbraco-cms/backoffice/tiptap";

/** The data attribute that carries the linked member's key in the stored markup. */
export const PROFILE_LINK_ATTRIBUTE = "data-community-profile";

/**
 * A mark for a name that links to a community profile. Stored as
 * `<span data-community-profile="{memberKey}">Name</span>`: the key only, never the address, so the front end
 * decides when it renders whether the profile is still shown and what its address is.
 */
export const CommunityProfileMark = Mark.create({
  name: "communityProfile",
  // Above Umbraco's own span mark (50), so a span with our attribute is read as this mark, not a plain span.
  priority: 1000,
  // Typing straight after a linked name shouldn't extend the link.
  inclusive: false,

  addAttributes() {
    return {
      memberKey: {
        default: null,
        parseHTML: (element) => element.getAttribute(PROFILE_LINK_ATTRIBUTE),
        renderHTML: (attributes) =>
          attributes.memberKey ? { [PROFILE_LINK_ATTRIBUTE]: attributes.memberKey } : {},
      },
    };
  },

  parseHTML() {
    return [{ tag: `span[${PROFILE_LINK_ATTRIBUTE}]` }];
  },

  renderHTML({ HTMLAttributes }) {
    return ["span", HTMLAttributes, 0];
  },
});

export default class UmbracoCommunityProfileLinkTiptapApi extends UmbTiptapExtensionApiBase {
  getTiptapExtensions = () => [CommunityProfileMark];

  override getStyles = () => css`
    span[data-community-profile] {
      text-decoration: underline dashed;
      text-underline-offset: 3px;
    }
  `;
}
