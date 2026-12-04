// Backslash-u-0-0-3-c: how JSON spells a less-than sign without using one.
const LESS_THAN_ESCAPED = String.fromCharCode(92) + 'u003c';

/**
 * Serialises structured data for a <script type="application/ld+json"> tag.
 *
 * JSON.stringify leaves "<" alone, so a title or description containing "</script>"
 * would close the tag early and the rest would run as markup. Writing "<" as its
 * unicode escape keeps the JSON identical in meaning and impossible to break out of.
 */
export function jsonLdHtml(data: unknown): string {
  return JSON.stringify(data).replace(/</g, LESS_THAN_ESCAPED);
}
