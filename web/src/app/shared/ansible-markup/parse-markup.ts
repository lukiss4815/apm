/** One piece of a description. Always rendered as text; only `link` has a (checked) address. */
export type MarkupToken =
  | { type: 'text' | 'code' | 'italic' | 'bold'; text: string }
  | { type: 'link'; text: string; href: string };

/**
 * Ansible markup markers (frontend.md §6). A marker counts only at a word boundary (`TMP(S)` is
 * text) and `RV` is listed before `V`. In `O V E RV` a backslash escapes the next character, as in
 * Ansible's own parser; the other markers end at the first `)`. No nested quantifiers on purpose.
 */
const MARKER =
  /(?<![\p{L}\p{N}_])(?:(?<semantic>RV|[OVE])\((?<escaped>(?:[^\\)]|\\.)+)\)|(?<format>[CMIBUL])\((?<plain>[^)]+)\))/gsu;

/** Unknown markers, unclosed markers and links that are not http/https stay plain text. */
export function parseMarkup(source: string): MarkupToken[] {
  const tokens: MarkupToken[] = [];
  let end = 0;
  for (const match of source.matchAll(MARKER)) {
    const { semantic, escaped, format, plain } = match.groups as Record<string, string | undefined>;
    const token: MarkupToken | null = semantic
      ? { type: 'code', text: (escaped ?? '').replace(/\\(.)/gsu, '$1') }
      : formatToken(format ?? '', plain ?? '');
    if (!token) {
      continue; // stays in the text before the next marker
    }
    pushText(tokens, source.slice(end, match.index));
    tokens.push(token);
    end = match.index + match[0].length;
  }
  pushText(tokens, source.slice(end));
  return tokens;
}

function pushText(tokens: MarkupToken[], text: string): void {
  if (text) {
    tokens.push({ type: 'text', text });
  }
}

function formatToken(marker: string, content: string): MarkupToken | null {
  switch (marker) {
    case 'I':
      return { type: 'italic', text: content };
    case 'B':
      return { type: 'bold', text: content };
    case 'U':
      return linkToken(content, content);
    case 'L': {
      const comma = content.lastIndexOf(',');
      return comma > 0 ? linkToken(content.slice(0, comma), content.slice(comma + 1)) : null;
    }
    default: // C, M
      return { type: 'code', text: content };
  }
}

/** Absolute http/https addresses only: `javascript:`, `data:`, `//host` and relative ones are none. */
function linkToken(text: string, address: string): MarkupToken | null {
  let url: URL;
  try {
    url = new URL(address.trim()); // not URL.parse: Safari has it only from 18
  } catch {
    return null;
  }
  return url.protocol === 'http:' || url.protocol === 'https:'
    ? { type: 'link', text: text.trim(), href: url.href }
    : null;
}
