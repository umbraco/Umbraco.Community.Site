/** AnnouncementStatus byte values (see Models/Entities/AnnouncementStatus.cs). */
export const enum PostStatus {
  Pending = 0,
  Announced = 1,
  SkippedTooOld = 2,
  Suppressed = 3,
  Failed = 4,
  Claimed = 5,
}

/** AnnouncementTrigger byte values (see Models/Entities/AnnouncementTrigger.cs). */
export const enum AnnouncementTrigger {
  Auto = 0,
  Repost = 1,
  PostNow = 2,
  Backfill = 3,
  Reset = 4,
  Suppress = 5,
  Unsuppress = 6,
}

export const STATUS_LABELS: Record<number, string> = {
  [PostStatus.Pending]: "Pending",
  [PostStatus.Announced]: "Announced",
  [PostStatus.SkippedTooOld]: "Skipped (too old)",
  [PostStatus.Suppressed]: "Suppressed",
  [PostStatus.Failed]: "Failed",
  [PostStatus.Claimed]: "In flight",
};

// uui-tag colours: positive (green), warning (amber), danger (red), default (grey).
export function statusColor(status: number): "positive" | "warning" | "danger" | "default" {
  switch (status) {
    case PostStatus.Announced:
      return "positive";
    case PostStatus.Pending:
    case PostStatus.Claimed:
      return "warning";
    case PostStatus.Failed:
      return "danger";
    default:
      return "default"; // SkippedTooOld, Suppressed
  }
}

export const TRIGGER_LABELS: Record<number, string> = {
  [AnnouncementTrigger.Auto]: "Auto",
  [AnnouncementTrigger.Repost]: "Repost",
  [AnnouncementTrigger.PostNow]: "Post now",
  [AnnouncementTrigger.Backfill]: "Backfill",
  [AnnouncementTrigger.Reset]: "Reset",
  [AnnouncementTrigger.Suppress]: "Suppress",
  [AnnouncementTrigger.Unsuppress]: "Unsuppress",
};

/** Confirmation text shared by the posts tab and the details modal. */
export const SUPPRESS_CONFIRM = {
  headline: "Suppress this post?",
  content:
    "Hide this post from the community blog listings, RSS feed and search? It won't be announced on Discord. This doesn't delete any message already posted to Discord.",
  confirmLabel: "Suppress",
} as const;

export const UNSUPPRESS_CONFIRM = {
  headline: "Unsuppress this post?",
  content:
    "Show this post in the community blog listings, RSS feed and search again? It won't be posted to Discord automatically; use Post now if you want to announce it.",
  confirmLabel: "Unsuppress",
} as const;

/**
 * Parses a server timestamp defensively: the API stores UTC, so a string without an explicit
 * timezone designator is treated as UTC (browsers would otherwise parse it as local time).
 */
export function parseServerDate(iso: string): Date {
  const hasZone = /[zZ]$|[+-]\d{2}:\d{2}$/.test(iso);
  return new Date(hasZone ? iso : `${iso}Z`);
}

/** e.g. "3 days ago", "just now". Returns "" for null or undefined. */
export function relativeTime(iso: string | null | undefined): string {
  if (!iso) return "";
  const then = parseServerDate(iso).getTime();
  const diffMs = Date.now() - then;
  const sec = Math.round(diffMs / 1000);
  if (sec < 60) return "just now";
  const min = Math.round(sec / 60);
  if (min < 60) return `${min} minute${min === 1 ? "" : "s"} ago`;
  const hr = Math.round(min / 60);
  if (hr < 24) return `${hr} hour${hr === 1 ? "" : "s"} ago`;
  const days = Math.round(hr / 24);
  if (days < 30) return `${days} day${days === 1 ? "" : "s"} ago`;
  const months = Math.round(days / 30);
  if (months < 12) return `${months} month${months === 1 ? "" : "s"} ago`;
  const years = Math.round(months / 12);
  return `${years} year${years === 1 ? "" : "s"} ago`;
}

export function absoluteTime(iso: string | null | undefined): string {
  return iso ? parseServerDate(iso).toLocaleString() : "";
}
