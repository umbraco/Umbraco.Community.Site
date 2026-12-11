import type { UmbControllerHost } from "@umbraco-cms/backoffice/controller-api";
import {
  UmbConditionConfigBase,
  UmbConditionControllerArguments,
  UmbExtensionCondition,
} from "@umbraco-cms/backoffice/extension-api";
import { UmbConditionBase } from "@umbraco-cms/backoffice/extension-registry";
import { UMB_ENTITY_CONTEXT } from "@umbraco-cms/backoffice/entity";
import { UMB_DOCUMENT_ENTITY_TYPE } from "@umbraco-cms/backoffice/document";
import { isBlogNode } from "../api/index.js";

export const IS_BLOG_NODE_CONDITION_ALIAS =
  "UmbracoCommunity.Condition.IsBlogNode";

export type IsBlogNodeConditionConfig =
  UmbConditionConfigBase<typeof IS_BLOG_NODE_CONDITION_ALIAS>;

/**
 * A condition that checks if the current entity is a Blog document type.
 * The API client is configured once, in the entry point. Umbraco doesn't wait for that before loading
 * conditions, but an earlier request still works: it goes to a relative URL with the session cookie.
 */
export class IsBlogNodeCondition
  extends UmbConditionBase<IsBlogNodeConditionConfig>
  implements UmbExtensionCondition
{
  constructor(
    host: UmbControllerHost,
    args: UmbConditionControllerArguments<IsBlogNodeConditionConfig>
  ) {
    super(host, args);

    this.consumeContext(UMB_ENTITY_CONTEXT, (entityContext) => {
      if (!entityContext) {
        this.permitted = false;
        return;
      }

      // Only check blog status for content documents, not document types
      // in the Settings section. getEntityType() returns 'document' for
      // content nodes and 'document-type' for document types in Settings.
      const entityType = entityContext.getEntityType();
      if (entityType !== UMB_DOCUMENT_ENTITY_TYPE) {
        this.permitted = false;
        return;
      }

      this.observe(
        entityContext.unique,
        async (unique) => {
          if (!unique) {
            this.permitted = false;
            return;
          }

          await this.#checkIsBlog(unique);
        },
        "uniqueObserver"
      );
    });
  }

  async #checkIsBlog(nodeKey: string): Promise<void> {
    try {
      const { data } = await isBlogNode({ path: { nodeKey } });
      this.permitted = data === true;
    } catch {
      this.permitted = false;
    }
  }
}

// Declare the Condition Configuration Type in the global UmbExtensionConditionConfigMap interface
declare global {
  interface UmbExtensionConditionConfigMap {
    IsBlogNodeConditionConfig: IsBlogNodeConditionConfig;
  }
}

export { IsBlogNodeCondition as api };
