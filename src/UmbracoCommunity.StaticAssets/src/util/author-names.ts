/**
 * Joins author names the way the site lists them: "A", "A & B", "A, B & C".
 * Returns an empty string when there are no names.
 */
export function joinAuthorNames(names: readonly string[]): string {
  if (names.length <= 1) {
    return names[0] ?? "";
  }

  return `${names.slice(0, -1).join(", ")} & ${names[names.length - 1]}`;
}

/** A card shows at most this many author avatars; more authors get a "+N" bubble. */
export const MAX_AUTHOR_AVATARS = 3;

/**
 * Up to two letters standing in for a missing avatar: the first letters of the first and last
 * words ("Bernadet Goey" → "BG", "Dutch Umbraco Alliance" → "DA", "Kim" → "K").
 */
export function authorInitials(name: string): string {
  const words = name
    .split(/\s+/)
    .filter((word) => word && /[\p{L}\p{N}]/u.test(word[0]));
  if (words.length === 0) {
    return name.trim().slice(0, 1).toUpperCase();
  }

  const first = words[0][0].toUpperCase();
  return words.length === 1 ? first : first + words[words.length - 1][0].toUpperCase();
}
