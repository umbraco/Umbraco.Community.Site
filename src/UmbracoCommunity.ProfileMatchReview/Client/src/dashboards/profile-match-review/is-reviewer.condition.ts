import type { UmbControllerHost } from "@umbraco-cms/backoffice/controller-api";
import {
  UmbConditionConfigBase,
  UmbConditionControllerArguments,
  UmbExtensionCondition,
} from "@umbraco-cms/backoffice/extension-api";
import { UmbConditionBase } from "@umbraco-cms/backoffice/extension-registry";
import { getAccess } from "../../api/sdk.gen.js";

export const REVIEWER_CONDITION_ALIAS = "UmbracoCommunity.ProfileMatchReview.Condition.IsReviewer";

export type IsReviewerConditionConfig = UmbConditionConfigBase<typeof REVIEWER_CONDITION_ALIAS>;

/** True when the signed-in user is in the reviewer group. Any other failure is treated as no access. */
async function hasReviewAccess(): Promise<boolean> {
  try {
    // The entry point configures the API client. If this runs first, the request still goes to this server with the
    // session cookie (the client is generated with a relative base URL); any failure just hides the dashboard.
    // A 403 for a non-reviewer is expected; no notification is shown for it (the interceptors only show
    // notifications the server sends in the Umb-Notifications header).
    await getAccess();
    return true;
  } catch {
    return false;
  }
}

/** Permitted only when the server says the signed-in user is in the Profile match review group. */
export class IsReviewerCondition
  extends UmbConditionBase<IsReviewerConditionConfig>
  implements UmbExtensionCondition
{
  constructor(host: UmbControllerHost, args: UmbConditionControllerArguments<IsReviewerConditionConfig>) {
    super(host, args);
    void hasReviewAccess().then((permitted) => {
      this.permitted = permitted;
    });
  }
}

export { IsReviewerCondition as api };
