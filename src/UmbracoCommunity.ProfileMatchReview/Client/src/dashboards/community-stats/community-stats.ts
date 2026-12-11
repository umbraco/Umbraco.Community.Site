import type { CommunityStatsMemberResponse as Member } from "../../api/types.gen.js";

// Filtering and counting for the Community stats dashboard. Plain functions, no Lit, so the numbers can be checked on
// their own. The server returns every member profile; everything here runs in the browser.

/** Who the dashboard counts (everything except the "Who has a profile" chart, which always counts everyone). */
export type Audience = "everyone" | "no-hq" | "no-current-mvp" | "no-mvp" | "community";

export const DEFAULT_AUDIENCE: Audience = "everyone";

/** The choices of the "Who to count" select, in order. */
export function audienceOptions(currentMvpYear: number | null): Array<{ value: Audience; label: string }> {
  return [
    { value: "everyone", label: "Everyone" },
    { value: "no-hq", label: "Everyone, excluding HQ members" },
    { value: "no-current-mvp", label: currentMvpYear ? `Excluding current MVPs (${currentMvpYear})` : "Excluding current MVPs" },
    { value: "no-mvp", label: "Excluding all MVPs, current and past" },
    { value: "community", label: "Community only: no HQ, no current MVPs" },
  ];
}

export function isAudience(value: unknown): value is Audience {
  return audienceOptions(null).some((option) => option.value === value);
}

/** HQ only when known: a member whose HQ status is still unknown is counted as not HQ. */
export const isHq = (member: Member) => member.hq === "Yes";

/** Set up and shown to visitors. */
export const isPublic = (member: Member) => member.onboardingCompletedUtc !== null && member.isProfileVisible;

export function filterMembers(members: readonly Member[], audience: Audience): Member[] {
  switch (audience) {
    case "no-hq":
      return members.filter((m) => !isHq(m));
    case "no-current-mvp":
      return members.filter((m) => m.mvp !== "Current");
    case "no-mvp":
      return members.filter((m) => m.mvp === "No");
    case "community":
      return members.filter((m) => !isHq(m) && m.mvp !== "Current");
    default:
      return [...members];
  }
}

export interface StatsSummary {
  profiles: number;
  publicProfiles: number;
  /** Members who made at least one Wrapped card. */
  makers: number;
  cards: number;
  /** makers / profiles, 0 without profiles. */
  makerShare: number;
  /** cards / makers, 0 without makers. */
  cardsPerMaker: number;
}

export function summarise(members: readonly Member[]): StatsSummary {
  const makers = members.filter((m) => m.wrappedCards > 0).length;
  const cards = members.reduce((sum, m) => sum + m.wrappedCards, 0);
  return {
    profiles: members.length,
    publicProfiles: members.filter(isPublic).length,
    makers,
    cards,
    makerShare: members.length ? makers / members.length : 0,
    cardsPerMaker: makers ? cards / makers : 0,
  };
}

/** How many members made 0, 1, 2 and 3 cards (anything above 3 counts as 3). */
export function cardBuckets(members: readonly Member[]): Array<{ cards: number; members: number }> {
  const counts = [0, 0, 0, 0];
  for (const m of members) counts[Math.min(3, Math.max(0, m.wrappedCards))]++;
  return counts.map((count, cards) => ({ cards, members: count }));
}

const DAY = 24 * 60 * 60 * 1000;

/** Midnight UTC of the day the timestamp falls on. */
export const utcDay = (time: number) => Math.floor(time / DAY) * DAY;

/** Profile growth starts here; profiles made before it (tests) are in the starting values. */
export const GROWTH_START = Date.UTC(2026, 10, 25);

export interface GrowthPoint {
  /** Midnight UTC of the day. */
  day: number;
  profiles: number;
  publicProfiles: number;
}

/**
 * Running totals of profiles and public profiles at the end of each UTC day from `start` to the day of
 * `now`. A profile counts as public from the day it was made (when it was made public isn't known).
 */
export function growthSeries(members: readonly Member[], now: number, start = GROWTH_START): GrowthPoint[] {
  const first = utcDay(start);
  const last = Math.max(first, utcDay(now));
  const created = members.map((m) => ({ time: Date.parse(m.createdUtc), isPublic: isPublic(m) }));
  const points: GrowthPoint[] = [];
  for (let day = first; day <= last; day += DAY) {
    const end = day + DAY;
    const upToDay = created.filter((c) => c.time < end);
    points.push({ day, profiles: upToDay.length, publicProfiles: upToDay.filter((c) => c.isPublic).length });
  }
  return points;
}

/** Each member's first Wrapped card, oldest first, with how many members had made their first card by then. */
export function firstCardSeries(members: readonly Member[]): Array<{ time: number; members: number }> {
  return members
    .filter((m) => m.firstWrappedCardUtc !== null)
    .map((m) => Date.parse(m.firstWrappedCardUtc!))
    .sort((a, b) => a - b)
    .map((time, index) => ({ time, members: index + 1 }));
}

export type ProfileGroup = "HQ" | "Current MVP" | "Past MVP" | "Community";

/** The one group a member counts in on "Who has a profile": HQ, then current MVP, then past MVP, else community. */
export function profileGroupOf(member: Member): ProfileGroup {
  if (isHq(member)) return "HQ";
  if (member.mvp === "Current") return "Current MVP";
  if (member.mvp === "Past") return "Past MVP";
  return "Community";
}

/** Every member counted once, by `profileGroupOf`, in that order. */
export function profileGroups(members: readonly Member[]): Array<{ group: ProfileGroup; members: number; share: number }> {
  const groups: ProfileGroup[] = ["HQ", "Current MVP", "Past MVP", "Community"];
  return groups.map((group) => {
    const count = members.filter((m) => profileGroupOf(m) === group).length;
    return { group, members: count, share: members.length ? count / members.length : 0 };
  });
}

/** The table's Group column: "HQ", "Current MVP", "HQ, Past MVP", … else "Community", with "(HQ?)" while HQ is unknown. */
export function groupLabel(member: Member): string {
  const parts: string[] = [];
  if (isHq(member)) parts.push("HQ");
  if (member.mvp === "Current") parts.push("Current MVP");
  if (member.mvp === "Past") parts.push("Past MVP");
  const label = parts.length ? parts.join(", ") : "Community";
  return member.hq === "Unknown" ? `${label} (HQ?)` : label;
}

export type ProfileState = "Public" | "Hidden" | "Not set up";

export function profileStateOf(member: Member): ProfileState {
  if (member.onboardingCompletedUtc === null) return "Not set up";
  return member.isProfileVisible ? "Public" : "Hidden";
}

/** The member's public profile, or null when it isn't public or the site has no profile page. */
export function profileUrlOf(member: Member, profilePageUrl: string | null): string | null {
  if (!profilePageUrl || !isPublic(member) || !member.slug) return null;
  return `${profilePageUrl.replace(/\/+$/, "")}/${encodeURIComponent(member.slug)}/`;
}

const TIME_ZONE = "Europe/Copenhagen";

function parts(time: number, timeZone: string, withTime: boolean): Record<string, string> {
  const format = new Intl.DateTimeFormat("en-GB", {
    timeZone,
    day: "2-digit",
    month: "2-digit",
    year: "numeric",
    ...(withTime ? { hour: "2-digit", minute: "2-digit", hourCycle: "h23" } : {}),
  });
  return Object.fromEntries(format.formatToParts(new Date(time)).map((p) => [p.type, p.value]));
}

/** DD-MM-YYYY, in Copenhagen time unless another zone is given (e.g. "UTC" for UTC days). */
export function formatDate(time: number, timeZone = TIME_ZONE): string {
  const p = parts(time, timeZone, false);
  return `${p.day}-${p.month}-${p.year}`;
}

/** DD-MM-YYYY HH:mm in Copenhagen time. */
export function formatDateTime(time: number): string {
  const p = parts(time, TIME_ZONE, true);
  return `${p.day}-${p.month}-${p.year} ${p.hour}:${p.minute}`;
}

/** DD-MM in Copenhagen time, for chart ticks. */
export function formatDayMonth(time: number, timeZone = TIME_ZONE): string {
  const p = parts(time, timeZone, false);
  return `${p.day}-${p.month}`;
}

/** HH:mm in Copenhagen time, for chart ticks. */
export function formatTime(time: number): string {
  const p = parts(time, TIME_ZONE, true);
  return `${p.hour}:${p.minute}`;
}

/** "1 member" / "2 members". */
export const plural = (count: number, one: string, many: string) => `${count.toLocaleString("en-GB")} ${count === 1 ? one : many}`;

/** A share as a whole percentage, e.g. "42%". */
export const percent = (share: number) => `${Math.round(share * 100)}%`;
