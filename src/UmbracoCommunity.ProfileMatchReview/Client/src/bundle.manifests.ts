import { manifests as entrypoints } from "./entrypoints/manifest.js";
import {
  conditionManifests,
  manifests as profileMatchReview,
} from "./dashboards/profile-match-review/manifests.js";

export const manifests: Array<UmbExtensionManifest> = [
  ...entrypoints,
  ...conditionManifests,
  ...profileMatchReview,
];
