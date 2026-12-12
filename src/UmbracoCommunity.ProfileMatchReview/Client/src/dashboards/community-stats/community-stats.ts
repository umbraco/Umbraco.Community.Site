import type { CommunityStatsCardResponse as Card, CommunityStatsMemberResponse as Member } from "../../api/types.gen.js";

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

/**
 * A Wrapped card's share page, or null when the site has no share pages or the member's profile isn't public (the share
 * page is not found then).
 */
export function cardUrlOf(member: Member, card: Card, wrappedUrl: string | null): string | null {
  if (!wrappedUrl || !isPublic(member) || !card.shareId) return null;
  return `${wrappedUrl.replace(/\/+$/, "")}/${encodeURIComponent(card.shareId)}`;
}

/** The kind for cards that have none stored (made before kinds were, or the model gave none of the known kinds). */
export const UNKNOWN_ANIMAL_KIND = "Unknown";

export interface AnimalCount {
  /** The animal as first written on a card. */
  animal: string;
  /** Its kind, as stored with its cards (the first card that has one), else UNKNOWN_ANIMAL_KIND. */
  kind: string;
  /** How many members got it (a member counts once, however many of their cards have it). */
  members: number;
  /** Every card with it, oldest first; its length is how many cards have it. */
  cards: Array<{ member: Member; card: Card }>;
}

/** The same animal however it's capitalised or spaced: "Snow  leopard" and "snow leopard" are one. */
const animalKey = (name: string) => name.trim().replace(/\s+/g, " ").toLocaleLowerCase("en-GB");

/** Every animal on the members' cards, with its cards and how many members got it. */
export function animalCounts(members: readonly Member[]): AnimalCount[] {
  const byAnimal = new Map<
    string,
    { animal: string; kind: string | null; memberHandles: Set<string>; cards: AnimalCount["cards"] }
  >();
  for (const member of members) {
    for (const card of member.cards ?? []) {
      const key = animalKey(card.animalName);
      if (!key) continue;
      let entry = byAnimal.get(key);
      if (!entry) {
        entry = { animal: card.animalName.trim().replace(/\s+/g, " "), kind: null, memberHandles: new Set(), cards: [] };
        byAnimal.set(key, entry);
      }
      entry.kind ??= card.animalKind?.trim() || null;
      entry.memberHandles.add(member.handle);
      entry.cards.push({ member, card });
    }
  }
  return [...byAnimal.values()].map((e) => ({
    animal: e.animal,
    kind: e.kind ?? UNKNOWN_ANIMAL_KIND,
    members: e.memberHandles.size,
    cards: e.cards.sort((a, b) => Date.parse(a.card.createdUtc) - Date.parse(b.card.createdUtc)),
  }));
}

export interface AnimalTypeCount {
  /** The kind of animal (see AnimalCount.kind). */
  type: string;
  /** How many cards have an animal of this kind. */
  cards: number;
  /** How many members got one (once each). */
  members: number;
  /** The animals of this kind, most cards first. */
  animals: AnimalCount[];
}

/**
 * The animals grouped by kind (bird, spider and scorpion…), most cards first, then by name; animals whose cards
 * have no kind (UNKNOWN_ANIMAL_KIND) always come last.
 */
export function animalTypeCounts(animals: readonly AnimalCount[]): AnimalTypeCount[] {
  const byType = new Map<string, { animals: AnimalCount[]; handles: Set<string> }>();
  for (const animal of animals) {
    const type = animal.kind;
    let entry = byType.get(type);
    if (!entry) {
      entry = { animals: [], handles: new Set() };
      byType.set(type, entry);
    }
    entry.animals.push(animal);
    for (const { member } of animal.cards) entry.handles.add(member.handle);
  }
  return [...byType.entries()]
    .map(([type, e]) => ({
      type,
      cards: e.animals.reduce((sum, a) => sum + a.cards.length, 0),
      members: e.handles.size,
      animals: sortAnimals(e.animals, DEFAULT_ANIMAL_SORT),
    }))
    .sort(
      (a, b) =>
        Number(a.type === UNKNOWN_ANIMAL_KIND) - Number(b.type === UNKNOWN_ANIMAL_KIND) ||
        b.cards - a.cards ||
        a.type.localeCompare(b.type, "en-GB"),
    );
}

export type AnimalSortKey = "animal" | "cards";
export type SortDirection = "ascending" | "descending";
export interface AnimalSort {
  key: AnimalSortKey;
  direction: SortDirection;
}

/** Most cards first, so the default view shows the favourites; ties by name. */
export const DEFAULT_ANIMAL_SORT: AnimalSort = { key: "cards", direction: "descending" };

const byName = (a: AnimalCount, b: AnimalCount) => a.animal.localeCompare(b.animal, "en-GB", { sensitivity: "base" });

/** Sorted by name or by how many cards have it; equal counts are always by name, A to Z. */
export function sortAnimals(animals: readonly AnimalCount[], sort: AnimalSort): AnimalCount[] {
  const sign = sort.direction === "ascending" ? 1 : -1;
  return [...animals].sort((a, b) =>
    sort.key === "animal" ? sign * byName(a, b) : sign * (a.cards.length - b.cards.length) || byName(a, b),
  );
}

/** Clicking a column: the other way round on the sorted column, else that column in its natural first order. */
export function nextAnimalSort(current: AnimalSort, key: AnimalSortKey): AnimalSort {
  if (current.key === key) return { key, direction: current.direction === "ascending" ? "descending" : "ascending" };
  return { key, direction: key === "animal" ? "ascending" : "descending" };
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
