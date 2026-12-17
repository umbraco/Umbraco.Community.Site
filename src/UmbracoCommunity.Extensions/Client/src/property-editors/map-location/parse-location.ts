export interface MapLocation {
  lat: number;
  lng: number;
}

export type ParseResult =
  | { ok: true; location: MapLocation }
  | { ok: false; reason: "empty" | "short-link" | "out-of-range" | "unrecognised" };

const NUMBER = String.raw`[-+]?\d{1,3}(?:\.\d+)?`;
const PAIR = new RegExp(String.raw`^(${NUMBER})\s*[,;\s]\s*(${NUMBER})$`);
const PLACE = new RegExp(String.raw`!3d(${NUMBER})!4d(${NUMBER})`);
const VIEWPORT = new RegExp(String.raw`@(${NUMBER}),(${NUMBER})`);
const QUERY_KEYS = ["q", "query", "ll", "destination", "center"];
const SHORT_HOSTS = ["maps.app.goo.gl", "goo.gl"];

export function isInRange({ lat, lng }: MapLocation): boolean {
  return Number.isFinite(lat) && Number.isFinite(lng) && Math.abs(lat) <= 90 && Math.abs(lng) <= 180;
}

export function roundLocation({ lat, lng }: MapLocation): MapLocation {
  const round = (n: number) => Math.round(n * 1e6) / 1e6;
  return { lat: round(lat), lng: round(lng) };
}

function fromMatch(match: RegExpMatchArray | null): MapLocation | null {
  return match ? { lat: Number(match[1]), lng: Number(match[2]) } : null;
}

function fromUrl(url: URL): MapLocation | null {
  const path = decodeURIComponent(url.pathname + url.hash);
  const place = fromMatch(path.match(PLACE)) ?? fromMatch(decodeURIComponent(url.search).match(PLACE));
  if (place) return place;
  for (const key of QUERY_KEYS) {
    const value = url.searchParams.get(key)?.trim();
    const pair = value ? fromMatch(value.match(PAIR)) : null;
    if (pair) return pair;
  }
  return fromMatch(path.match(VIEWPORT));
}

function toUrl(text: string): URL | null {
  if (!/^(https?:\/\/|www\.|maps\.|goo\.gl)/i.test(text)) return null;
  try {
    return new URL(/^https?:\/\//i.test(text) ? text : `https://${text}`);
  } catch {
    return null;
  }
}

export function parseLocation(input: string): ParseResult {
  const text = input.trim();
  if (!text) return { ok: false, reason: "empty" };

  const url = toUrl(text);
  if (url && SHORT_HOSTS.includes(url.hostname.toLowerCase())) return { ok: false, reason: "short-link" };

  const location = url ? fromUrl(url) : fromMatch(text.match(PAIR));
  if (!location) return { ok: false, reason: "unrecognised" };
  if (!isInRange(location)) return { ok: false, reason: "out-of-range" };
  return { ok: true, location: roundLocation(location) };
}
