import type { JSONContent } from '@tiptap/core';

/* Small operations on a document as JSON. */

const fileNodeTypes = ['image', 'attachment'];

export const isFileNode = (type: string | undefined) =>
  type !== undefined && fileNodeTypes.includes(type);

/** A text that is the same for two documents that are the same, whatever the order of their keys. */
export function canonical(value: unknown): string {
  return JSON.stringify(value, (_key, item: unknown) =>
    item !== null && typeof item === 'object' && !Array.isArray(item)
      ? Object.fromEntries(
          Object.entries(item as Record<string, unknown>).sort(([a], [b]) =>
            a < b ? -1 : 1,
          ),
        )
      : item,
  );
}

export const sameContent = (a: JSONContent, b: JSONContent) =>
  canonical(a) === canonical(b);

/** The attachments that a document shows or names. */
export function referencedIds(content: JSONContent): Set<string> {
  const ids = new Set<string>();
  const stack: JSONContent[] = [content];
  while (stack.length > 0) {
    const node = stack.pop()!;
    if (isFileNode(node.type) && typeof node.attrs?.attachmentId === 'string') {
      ids.add(node.attrs.attachmentId);
    }
    stack.push(...(node.content ?? []));
  }
  return ids;
}

const emptyParagraph: JSONContent = { type: 'paragraph' };

/** The document without the images and attachment blocks that `keep` refuses. */
export function withoutFiles(
  content: JSONContent,
  keep: (attachmentId: string) => boolean,
): JSONContent {
  // A document is at most 30 levels deep, which the server enforces.
  const walk = (node: JSONContent): JSONContent | null => {
    if (isFileNode(node.type)) {
      return keep(String(node.attrs?.attachmentId)) ? node : null;
    }
    if (!node.content) return node;
    const children = node.content
      .map(walk)
      .filter((child): child is JSONContent => child !== null);
    return { ...node, content: children };
  };
  const result = walk(content)!;
  return result.content && result.content.length > 0
    ? result
    : { ...result, content: [emptyParagraph] };
}

const blockTypes = ['paragraph', 'heading'];

/** The text of a document, for keeping what a user typed when another version replaces it. */
export function plainText(content: JSONContent): string {
  const lines: string[] = [];
  let line = '';
  const walk = (node: JSONContent) => {
    if (node.type === 'text') line += node.text ?? '';
    if (node.type === 'hardBreak') line += '\n';
    for (const child of node.content ?? []) walk(child);
    if (blockTypes.includes(node.type ?? '')) {
      lines.push(line);
      line = '';
    }
  };
  walk(content);
  return lines.join('\n').trimEnd();
}
