import { REVIEWER_CONDITION_ALIAS } from "../profile-match-review/is-reviewer.condition.js";

export const manifests: Array<UmbExtensionManifest> = [
  {
    type: "dashboard",
    name: "Community Stats Dashboard",
    alias: "UmbracoCommunity.ProfileMatchReview.CommunityStatsDashboard",
    elementName: "community-stats-dashboard",
    js: () => import("./community-stats-dashboard.element.js"),
    weight: 3,
    meta: {
      label: "Community stats",
      pathname: "community-stats",
    },
    conditions: [
      {
        alias: "Umb.Condition.SectionAlias",
        match: "Umb.Section.Members",
      },
      {
        alias: REVIEWER_CONDITION_ALIAS,
      },
    ],
  },
];
