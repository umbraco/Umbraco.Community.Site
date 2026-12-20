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

/**
 * Pauses before each retry of the access check. Only a 403 means "not a reviewer"; anything else (a 401 while the
 * backoffice is still setting up the API client or refreshing its token, a 5xx or timeout during a database hiccup,
 * no response at all) is worth asking again, as the condition is only evaluated once per page load and a wrong "no"
 * would hide both dashboards until a full reload.
 */
const RETRY_DELAYS_MS = [1000, 3000, 8000];

type AccessAnswer = "allowed" | "denied" | "unknown";

async function askAccess(): Promise<{ answer: AccessAnswer; status?: number }> {
  try {
    const { response } = await getAccess({ throwOnError: false });
    if (response?.ok) return { answer: "allowed", status: response.status };
    if (response?.status === 403) return { answer: "denied", status: 403 };
    return { answer: "unknown", status: response?.status };
  } catch {
    return { answer: "unknown" };
  }
}

const wait = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

/** True when the server says the signed-in user is in the reviewer group, retrying anything but a clear answer. */
async function hasReviewAccess(): Promise<boolean> {
  let last = await askAccess();
  for (const delay of RETRY_DELAYS_MS) {
    if (last.answer !== "unknown") break;
    await wait(delay);
    last = await askAccess();
  }
  if (last.answer === "unknown") {
    console.warn(
      `[Profile match review] Could not check review access (${last.status ?? "no response"}); ` +
        "the Profile match review and Community stats dashboards are hidden. Reload the page to try again.",
    );
  }
  return last.answer === "allowed";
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
