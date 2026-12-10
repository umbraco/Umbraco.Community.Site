import { UMB_CONTENT_WORKSPACE_CONTEXT } from "@umbraco-cms/backoffice/content";
import { UMB_DOCUMENT_ENTITY_TYPE } from "@umbraco-cms/backoffice/document";
import { UMB_PARENT_ENTITY_CONTEXT } from "@umbraco-cms/backoffice/entity";
import { umbOpenModal } from "@umbraco-cms/backoffice/modal";
import { UmbTiptapToolbarElementApiBase } from "@umbraco-cms/backoffice/tiptap";
import type { Editor } from "@umbraco-cms/backoffice/tiptap";
import { PROFILE_LINK_PICKER_MODAL } from "./profile-link-picker.modal-token.js";

const MARK = "communityProfile";

/**
 * The rich text editor's "Link to community profile" button: opens the profile picker for the selected text (or the
 * linked name the cursor is in) and adds, changes or removes the `communityProfile` mark.
 */
export default class UmbracoCommunityProfileLinkToolbarApi extends UmbTiptapToolbarElementApiBase {
  override async execute(editor?: Editor) {
    if (!editor) return;

    const editing = editor.isActive(MARK);
    if (editing) {
      // Select the whole linked name, so a change or removal covers all of it.
      editor.chain().focus().extendMarkRange(MARK).run();
    }

    const { from, to } = editor.state.selection;
    const text = editor.state.doc.textBetween(from, to, " ").trim();
    const currentMemberKey = editing ? (editor.getAttributes(MARK).memberKey as string | undefined) : undefined;

    const value = await umbOpenModal(this, PROFILE_LINK_PICKER_MODAL, {
      data: { text, contentKey: await this.#contentKey(), currentMemberKey },
    }).catch(() => undefined);
    if (!value) return;

    const chain = editor.chain().focus().setTextSelection({ from, to });
    if ("remove" in value) {
      chain.unsetMark(MARK).run();
    } else {
      chain.setMark(MARK, { memberKey: value.memberKey }).run();
    }
  }

  override isDisabled(editor?: Editor) {
    // Needs selected text to link, unless the cursor is in an existing link (then it changes or removes it).
    return !editor || (editor.state.selection.empty && !editor.isActive(MARK));
  }

  /**
   * The page whose site decides which profiles can be linked, found as the YouTube video picker does:
   * `passContextAliasMatches` skips past block workspaces to the page's, and a page that isn't saved yet doesn't exist
   * on the server, so the page it's created under is used.
   */
  async #contentKey(): Promise<string | undefined> {
    const workspace = await this.getContext(UMB_CONTENT_WORKSPACE_CONTEXT, { passContextAliasMatches: true }).catch(
      () => undefined,
    );
    if (!workspace || workspace.getEntityType() !== UMB_DOCUMENT_ENTITY_TYPE) return undefined;
    if (!workspace.getIsNew()) return workspace.getUnique() ?? undefined;

    // The parent context starts out undefined while the page's structure loads; asPromise waits for the real value.
    const parentContext = await this.getContext(UMB_PARENT_ENTITY_CONTEXT).catch(() => undefined);
    const observer = this.observe(parentContext?.parent, () => {});
    const parent = await observer?.asPromise();
    observer?.destroy();
    return parent?.unique ?? undefined;
  }
}
