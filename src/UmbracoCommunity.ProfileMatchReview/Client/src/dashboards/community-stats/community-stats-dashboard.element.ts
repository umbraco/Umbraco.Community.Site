import { LitElement, css, customElement, html, nothing, state } from "@umbraco-cms/backoffice/external/lit";
import { UmbElementMixin } from "@umbraco-cms/backoffice/element-api";
import type { UUISelectElement } from "@umbraco-cms/backoffice/external/uui";
import { getCommunityStats } from "../../api/sdk.gen.js";
import type { CommunityStatsMemberResponse as Member, CommunityStatsResponse as Stats } from "../../api/types.gen.js";
import { apiErrorMessage, apiErrorStatus } from "../profile-match-review/api-error.js";
import {
  type AnimalCount,
  type AnimalSort,
  type AnimalSortKey,
  type Audience,
  DEFAULT_ANIMAL_SORT,
  DEFAULT_AUDIENCE,
  GROWTH_START,
  UNKNOWN_ANIMAL_KIND,
  animalCounts,
  animalTypeCounts,
  audienceOptions,
  cardBuckets,
  cardUrlOf,
  filterMembers,
  firstCardSeries,
  formatDate,
  formatDateTime,
  formatDayMonth,
  formatTime,
  groupLabel,
  growthSeries,
  isAudience,
  nextAnimalSort,
  percent,
  plural,
  profileGroups,
  profileStateOf,
  profileUrlOf,
  sortAnimals,
  summarise,
} from "./community-stats.js";
import type { AxisTick, LineSeries } from "./line-chart.element.js";
import "./line-chart.element.js";
import "./bar-chart.element.js";

const AUDIENCE_STORAGE_KEY = "UmbracoCommunity.CommunityStats.Audience";

const PROFILES_COLOUR = "var(--uui-color-interactive, #3544b1)";
const PUBLIC_COLOUR = "var(--uui-color-positive, #0b8152)";

/** Up to `count` evenly spaced ticks across [from, to]. */
function evenTicks(from: number, to: number, count: number, label: (x: number) => string): AxisTick[] {
  if (to <= from) return [{ x: from, label: label(from) }];
  return Array.from({ length: count }, (_, i) => from + ((to - from) * i) / (count - 1)).map((x) => ({ x, label: label(x) }));
}

/**
 * Community stats: how many members have a profile, how many are public and how many made Umbraco Wrapped cards, live
 * from the site. The server sends every member profile (GET community-stats); filtering and counting happen here, in
 * `community-stats.ts`. Shown to the same reviewers as the Profile match review dashboard.
 */
@customElement("community-stats-dashboard")
export class CommunityStatsDashboardElement extends UmbElementMixin(LitElement) {
  @state() private stats?: Stats;
  @state() private loading = false;
  @state() private noAccess = false;
  @state() private error?: string;
  @state() private audience: Audience = DEFAULT_AUDIENCE;
  @state() private animalSort: AnimalSort = DEFAULT_ANIMAL_SORT;

  connectedCallback() {
    super.connectedCallback();
    const stored = localStorage.getItem(AUDIENCE_STORAGE_KEY);
    if (isAudience(stored)) this.audience = stored;
    void this.#load();
  }

  async #load() {
    this.loading = true;
    this.error = undefined;
    try {
      this.stats = (await getCommunityStats()).data;
      this.noAccess = false;
    } catch (e) {
      if (apiErrorStatus(e) === 403) {
        this.noAccess = true;
      } else {
        this.error = apiErrorMessage(e);
      }
    } finally {
      this.loading = false;
    }
  }

  #onAudienceChange(event: Event) {
    const value = (event.target as UUISelectElement).value;
    if (!isAudience(value)) return;
    this.audience = value;
    localStorage.setItem(AUDIENCE_STORAGE_KEY, value);
  }

  render() {
    if (this.noAccess) {
      return html`<uui-box headline="Community stats">
        <p>This dashboard is for members of the Profile match review user group.</p>
      </uui-box>`;
    }

    if (!this.stats) {
      return html`
        ${this.error ? html`<uui-box headline="Community stats"><p>${this.error}</p>${this.#renderRefresh()}</uui-box>` : nothing}
        ${this.loading
          ? html`<div class="loading"><uui-loader></uui-loader> Loading the numbers; checking HQ status can take a few seconds.</div>`
          : nothing}
      `;
    }

    const stats = this.stats;
    const members = filterMembers(stats.members, this.audience);
    const summary = summarise(members);
    const animals = animalCounts(members);

    return html`
      <div class="header">
        <p class="headline">
          ${plural(summary.profiles, "profile", "profiles")} so far, ${summary.publicProfiles.toLocaleString("en-GB")} of them
          public. ${plural(summary.makers, "member has", "members have")} made
          ${plural(summary.cards, "Umbraco Wrapped card", "Umbraco Wrapped cards")}.
        </p>
        <div class="controls">
          <uui-label for="audience">Who to count</uui-label>
          <uui-select
            id="audience"
            label="Who to count"
            .options=${audienceOptions(stats.currentMvpYear).map((o) => ({
              name: o.label,
              value: o.value,
              selected: o.value === this.audience,
            }))}
            @change=${this.#onAudienceChange}
          ></uui-select>
          ${this.#renderRefresh()}
        </div>
      </div>
      ${this.error ? html`<uui-box class="notice"><p>${this.error}</p></uui-box>` : nothing}
      ${this.#renderHqNotice(stats)}
      ${this.#renderTiles(summary, stats.seasonYear)}
      <div class="grid">
        <div class="wide growth-and-members">
          <uui-box headline="Profile growth">${this.#renderGrowth(members)}</uui-box>
          <uui-box headline="Members" class="members">${this.#renderTable(members, stats)}</uui-box>
        </div>
        <uui-box headline="Members by number of Wrapped cards">${this.#renderCardBuckets(members, stats.seasonYear)}</uui-box>
        <uui-box headline="Who has a profile">${this.#renderProfileGroups(stats.members)}</uui-box>
        <uui-box headline="Members making their first Wrapped card" class="wide">${this.#renderFirstCards(members)}</uui-box>
        <uui-box headline="Kinds of Wrapped animals" class="wide">${this.#renderAnimalTypes(animals, stats)}</uui-box>
        <uui-box headline="Wrapped animals" class="wide">${this.#renderAnimals(animals, stats)}</uui-box>
      </div>
      <p class="note">To count someone as HQ, add them to the Umbraco HQ member group on their Groups tab.</p>
    `;
  }

  #renderRefresh() {
    return html`<uui-button
      look="secondary"
      label="Refresh"
      .state=${this.loading ? "waiting" : undefined}
      ?disabled=${this.loading}
      @click=${() => this.#load()}
    ></uui-button>`;
  }

  #renderHqNotice(stats: Stats) {
    if (!stats.hqPending && !stats.hqFailed) return nothing;
    return html`<p class="hq-notice" role="status">
      ${stats.hqPending
        ? html`HQ status is still being checked for ${plural(stats.hqPending, "member", "members")}; refresh in a minute.`
        : nothing}
      ${stats.hqFailed
        ? html`HQ status couldn't be checked for ${plural(stats.hqFailed, "member", "members")}; it's checked again after 15 minutes.`
        : nothing}
      Until then they count as not HQ.
    </p>`;
  }

  #renderTiles(summary: ReturnType<typeof summarise>, seasonYear: number) {
    const tiles: Array<{ label: string; value: string }> = [
      { label: "Profiles", value: summary.profiles.toLocaleString("en-GB") },
      { label: "Public profiles", value: summary.publicProfiles.toLocaleString("en-GB") },
      { label: `Members who made a Wrapped card (${seasonYear})`, value: summary.makers.toLocaleString("en-GB") },
      { label: "Profiles that made at least one card", value: percent(summary.makerShare) },
      { label: "Wrapped cards made", value: summary.cards.toLocaleString("en-GB") },
      {
        label: "Cards per member who made one (max 3)",
        value: summary.cardsPerMaker.toLocaleString("en-GB", { minimumFractionDigits: 1, maximumFractionDigits: 1 }),
      },
    ];
    return html`<ul class="tiles">
      ${tiles.map((t) => html`<li class="tile"><span class="value">${t.value}</span><span class="label">${t.label}</span></li>`)}
    </ul>`;
  }

  #renderGrowth(members: Member[]) {
    const points = growthSeries(members, Date.now());
    const series: LineSeries[] = [
      { label: "Profiles", color: PROFILES_COLOUR, points: points.map((p) => ({ x: p.day, y: p.profiles })) },
      { label: "Public profiles", color: PUBLIC_COLOUR, points: points.map((p) => ({ x: p.day, y: p.publicProfiles })) },
    ];
    const first = points[0];
    const last = points.at(-1)!;
    const ticks = evenTicks(first.day, last.day, Math.min(points.length, 7), (x) => formatDayMonth(x, "UTC"))
      // Snap ticks to whole days, so a tick never names a day the line has no point for.
      .map((t) => ({ ...t, x: points.reduce((a, p) => (Math.abs(p.day - t.x) < Math.abs(a - t.x) ? p.day : a), first.day) }))
      .map((t) => ({ ...t, label: formatDayMonth(t.x, "UTC") }));
    return html`
      <community-stats-line-chart
        .series=${series}
        .ticks=${ticks}
        .formatX=${(x: number) => formatDate(x, "UTC")}
        label="Profile growth since ${formatDate(GROWTH_START, "UTC")}: ${last.profiles} profiles and ${last.publicProfiles} public profiles by ${formatDate(last.day, "UTC")}, from ${first.profiles} and ${first.publicProfiles}."
      ></community-stats-line-chart>
      <p class="caption">Running totals by day (UTC) from ${formatDate(GROWTH_START, "UTC")}; earlier test profiles are in the starting value. A profile counts as public from the day it was made.</p>
    `;
  }

  #renderCardBuckets(members: Member[], seasonYear: number) {
    const buckets = cardBuckets(members);
    return html`
      <community-stats-bar-chart
        .bars=${buckets.map((b) => ({
          label: plural(b.cards, "card", "cards"),
          value: b.members,
          valueText: plural(b.members, "member", "members"),
          muted: b.cards === 0,
        }))}
        label="Members by number of Umbraco Wrapped cards in ${seasonYear}: ${buckets
          .map((b) => `${b.cards} cards, ${b.members} members`)
          .join("; ")}."
      ></community-stats-bar-chart>
      <p class="caption">Cards made in the ${seasonYear} season.</p>
    `;
  }

  #renderProfileGroups(all: Member[]) {
    const groups = profileGroups(all);
    return html`
      <community-stats-bar-chart
        .bars=${groups.map((g) => ({
          label: g.group,
          value: g.members,
          valueText: `${g.members.toLocaleString("en-GB")} (${percent(g.share)})`,
        }))}
        label="Who has a profile: ${groups.map((g) => `${g.group} ${g.members} (${percent(g.share)})`).join(", ")}."
      ></community-stats-bar-chart>
      <p class="caption">
        Everyone, whatever "Who to count" says; each member counted once, in this order. MVP status comes from the MVP
        list in the site; HQ status from the community platform's teammates plus the Umbraco HQ member group.
      </p>
    `;
  }

  #renderFirstCards(members: Member[]) {
    const points = firstCardSeries(members);
    if (points.length === 0) {
      return html`<p class="empty">Nobody has made a Wrapped card yet.</p>`;
    }
    const from = points[0].time;
    const to = Math.max(Date.now(), points.at(-1)!.time);
    const spansDays = to - from > 2 * 24 * 60 * 60 * 1000;
    const tickLabel = (x: number) => (spansDays ? formatDayMonth(x) : formatTime(x));
    return html`
      <community-stats-line-chart
        step
        .series=${[{ label: "Members", color: PROFILES_COLOUR, points: points.map((p) => ({ x: p.time, y: p.members })) }]}
        .domain=${[from, to]}
        .ticks=${evenTicks(from, to, 6, tickLabel)}
        .formatX=${formatDateTime}
        label="Members making their first Wrapped card: ${points.length} members between ${formatDateTime(from)} and ${formatDateTime(
          points.at(-1)!.time,
        )}."
      ></community-stats-line-chart>
      <p class="caption">Running total of members whose first card was made, Copenhagen time.</p>
    `;
  }

  /**
   * A member's card as a link to its share page, or just the animal while the member's profile isn't public (the share
   * page is a 404 then; the Profile column says so).
   */
  #renderCardLink(member: Member, card: Member["cards"][number], stats: Stats, text: string) {
    const url = cardUrlOf(member, card, stats.wrappedUrl);
    return url
      ? html`<a href=${url} target="_blank" rel="noopener noreferrer" title="Card ${card.number}: ${card.animalName}">${text}</a>`
      : html`${text}`;
  }

  #renderSortHeader(key: AnimalSortKey, label: string, className = "") {
    const sorted = this.animalSort.key === key ? this.animalSort.direction : undefined;
    return html`<th scope="col" class=${className} aria-sort=${sorted ?? "none"}>
      <button
        type="button"
        class="sort"
        @click=${() => (this.animalSort = nextAnimalSort(this.animalSort, key))}
      >
        ${label}<span class="sort-icon" aria-hidden="true">${sorted === "ascending" ? "▲" : sorted === "descending" ? "▼" : "↕"}</span>
      </button>
    </th>`;
  }

  #renderAnimals(animals: AnimalCount[], stats: Stats) {
    if (animals.length === 0) return html`<p class="empty">Nobody has made a Wrapped card yet.</p>`;
    const unique = animals.filter((a) => a.members === 1).length;
    const sorted = sortAnimals(animals, this.animalSort);
    return html`
      <p class="summary">
        ${plural(animals.length, "different animal", "different animals")};
        ${plural(unique, "of them was", "of them were")} given to only one member.
      </p>
      <div class="table-scroll" tabindex="0" role="region" aria-label="Wrapped animals">
        <table>
          <thead>
            <tr>
              ${this.#renderSortHeader("animal", "Animal")}
              <th scope="col">Kind</th>
              ${this.#renderSortHeader("cards", "Cards", "number")}
            </tr>
          </thead>
          <tbody>
            ${sorted.map(
              (a) => html`<tr>
                <td>${a.animal}</td>
                <td>${a.kind}</td>
                <td class="number">${a.cards.length}</td>
              </tr>`,
            )}
          </tbody>
        </table>
      </div>
      <p class="caption">
        Cards made in the ${stats.seasonYear} season by the members "Who to count" selects. Click a column to sort; sort
        Cards low to high to find the rare ones. The Members table links to each card.
      </p>
    `;
  }

  #renderAnimalTypes(animals: AnimalCount[], stats: Stats) {
    if (animals.length === 0) return html`<p class="empty">Nobody has made a Wrapped card yet.</p>`;
    const types = animalTypeCounts(animals);
    const max = Math.max(...types.map((t) => t.cards));
    return html`
      <div class="table-frame">
        <table>
          <thead>
            <tr>
              <th scope="col">Kind</th>
              <th scope="col" class="number">Cards</th>
              <th scope="col" class="number">Members</th>
              <th scope="col">Animals</th>
            </tr>
          </thead>
          <tbody>
            ${types.map(
              (t) => html`<tr>
                <td>${t.type}</td>
                <td class="number">
                  <span class="bar" style="--share: ${t.cards / max}" aria-hidden="true"></span>${t.cards}
                </td>
                <td class="number">${t.members}</td>
                <td class="wrap">
                  ${t.animals.map((a, i) => html`${i ? ", " : nothing}${a.animal}${a.cards.length > 1 ? ` (${a.cards.length})` : nothing}`)}
                </td>
              </tr>`,
            )}
          </tbody>
        </table>
      </div>
      <p class="caption">
        Most cards first. The kind is chosen with the animal when a card is made; "${UNKNOWN_ANIMAL_KIND}" holds cards
        that have none. Cards made in the ${stats.seasonYear} season by the members "Who to count" selects.
      </p>
    `;
  }

  #renderTable(members: Member[], stats: Stats) {
    if (members.length === 0) return html`<p class="empty">No members to show.</p>`;
    return html`
      <div class="table-scroll" tabindex="0" role="region" aria-label="Members">
        <table>
          <thead>
            <tr>
              <th scope="col">Member</th>
              <th scope="col">Name</th>
              <th scope="col">Group</th>
              <th scope="col">Joined</th>
              <th scope="col">Profile</th>
              <th scope="col" class="number">Wrapped cards</th>
              <th scope="col">Cards</th>
            </tr>
          </thead>
          <tbody>
            ${members.map((m) => {
              const url = profileUrlOf(m, stats.profilePageUrl);
              return html`<tr>
                <td>
                  ${url
                    ? html`<a href=${url} target="_blank" rel="noopener noreferrer">@${m.handle}</a>`
                    : html`@${m.handle}`}
                </td>
                <td>${m.name}</td>
                <td>${groupLabel(m)}</td>
                <td>${formatDateTime(Date.parse(m.createdUtc))}</td>
                <td>${profileStateOf(m)}</td>
                <td class="number">${m.wrappedCards}</td>
                <td class="wrap">
                  ${(m.cards ?? []).map(
                    (card, i) => html`${i ? ", " : nothing}${this.#renderCardLink(m, card, stats, card.animalName)}`,
                  )}
                </td>
              </tr>`;
            })}
          </tbody>
        </table>
      </div>
      <p class="caption">Newest first. Joined is Copenhagen time.</p>
    `;
  }

  static styles = css`
    :host {
      display: block;
      padding: var(--uui-size-space-5, 18px);
    }
    .loading {
      display: flex;
      align-items: center;
      gap: var(--uui-size-space-3, 9px);
      color: var(--uui-color-text-alt, #515054);
    }
    .header {
      display: flex;
      flex-wrap: wrap;
      align-items: flex-end;
      justify-content: space-between;
      gap: var(--uui-size-space-4, 12px);
      margin-bottom: var(--uui-size-space-4, 12px);
    }
    .headline {
      margin: 0;
      max-width: 48rem;
      font-size: var(--uui-type-h5-size, 15px);
      font-weight: 700;
    }
    .controls {
      display: flex;
      align-items: center;
      gap: var(--uui-size-space-3, 9px);
    }
    .notice {
      margin-bottom: var(--uui-size-space-4, 12px);
    }
    .hq-notice {
      margin: 0 0 var(--uui-size-space-4, 12px);
      padding: var(--uui-size-space-3, 9px) var(--uui-size-space-4, 12px);
      border-left: 4px solid var(--uui-color-warning, #fbd142);
      background: var(--uui-color-surface, #fff);
    }
    .tiles {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(10rem, 1fr));
      gap: var(--uui-size-space-4, 12px);
      margin: 0 0 var(--uui-size-space-4, 12px);
      padding: 0;
      list-style: none;
    }
    .tile {
      display: flex;
      flex-direction: column;
      gap: var(--uui-size-space-1, 3px);
      padding: var(--uui-size-space-4, 12px);
      background: var(--uui-color-surface, #fff);
      border-radius: var(--uui-border-radius, 3px);
      box-shadow: var(--uui-shadow-depth-1, 0 1px 3px rgba(0, 0, 0, 0.12));
    }
    .tile .value {
      font-size: 1.75rem;
      font-weight: 700;
      line-height: 1.1;
    }
    .tile .label {
      color: var(--uui-color-text-alt, #515054);
      font-size: var(--uui-type-small-size, 12px);
    }
    .grid {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: var(--uui-size-space-4, 12px);
    }
    .grid .wide {
      grid-column: 1 / -1;
    }
    /* The growth chart only needs part of the width; the members table sits beside it on wide screens. */
    .growth-and-members {
      display: grid;
      grid-template-columns: minmax(0, 1fr);
      gap: var(--uui-size-space-4, 12px);
    }
    @media (min-width: 1200px) {
      .growth-and-members {
        grid-template-columns: minmax(0, 2fr) minmax(0, 3fr);
      }
      .members .table-scroll {
        max-height: 24rem;
      }
    }
    @media (max-width: 900px) {
      .grid {
        grid-template-columns: minmax(0, 1fr);
      }
    }
    .caption,
    .note,
    .empty {
      margin: var(--uui-size-space-3, 9px) 0 0;
      color: var(--uui-color-text-alt, #515054);
      font-size: var(--uui-type-small-size, 12px);
    }
    .note {
      margin-top: var(--uui-size-space-4, 12px);
    }
    .table-scroll {
      max-height: 32rem;
      overflow: auto;
      border: 1px solid var(--uui-color-border, #d8d7d9);
      border-radius: var(--uui-border-radius, 3px);
    }
    .table-frame {
      overflow-x: auto;
      border: 1px solid var(--uui-color-border, #d8d7d9);
      border-radius: var(--uui-border-radius, 3px);
    }
    .table-scroll:focus-visible {
      outline: 2px solid var(--uui-color-focus, #3879ff);
      outline-offset: 2px;
    }
    table {
      width: 100%;
      border-collapse: collapse;
      font-size: var(--uui-type-small-size, 12px);
    }
    th,
    td {
      padding: var(--uui-size-space-2, 6px) var(--uui-size-space-3, 9px);
      text-align: left;
      border-bottom: 1px solid var(--uui-color-divider, #e9e9eb);
      white-space: nowrap;
    }
    thead th {
      position: sticky;
      top: 0;
      z-index: 1;
      background: var(--uui-color-surface-alt, #f3f3f5);
    }
    .number {
      text-align: right;
    }
    td.wrap {
      white-space: normal;
      min-width: 16rem;
    }
    .summary {
      margin: 0 0 var(--uui-size-space-3, 9px);
    }
    th .sort {
      display: inline-flex;
      align-items: center;
      gap: var(--uui-size-space-2, 6px);
      padding: 0;
      border: 0;
      background: none;
      font: inherit;
      font-weight: 700;
      color: inherit;
      cursor: pointer;
    }
    th.number .sort {
      flex-direction: row-reverse;
    }
    th .sort:focus-visible {
      outline: 2px solid var(--uui-color-focus, #3879ff);
      outline-offset: 2px;
    }
    .bar {
      display: inline-block;
      width: calc(var(--share, 0) * 6rem);
      height: 0.6em;
      margin-inline-end: var(--uui-size-space-2, 6px);
      border-radius: 2px;
      background: var(--uui-color-interactive, #3544b1);
    }
    .sort-icon {
      font-size: 0.75em;
      color: var(--uui-color-text-alt, #515054);
    }
  `;
}

export default CommunityStatsDashboardElement;

declare global {
  interface HTMLElementTagNameMap {
    "community-stats-dashboard": CommunityStatsDashboardElement;
  }
}
