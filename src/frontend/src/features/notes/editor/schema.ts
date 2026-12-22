import { Extension, Mark, Node, type Extensions } from '@tiptap/core';
import Link from '@tiptap/extension-link';
import { TaskItem, TaskList } from '@tiptap/extension-list';
import { TableKit, TableCell, TableHeader } from '@tiptap/extension-table';
import TextAlign from '@tiptap/extension-text-align';
import { Fragment, Slice, type Node as DocumentNode } from '@tiptap/pm/model';
import { NodeSelection, Plugin } from '@tiptap/pm/state';
import { ReactNodeViewRenderer } from '@tiptap/react';
import StarterKit from '@tiptap/starter-kit';
import { isFileNode } from '../content';
import { FileBlockView } from './FileBlockView';
import { fontSizes } from './fontSize';
import { ImageView } from './ImageView';
import { clampWidth, widthStep } from './imageWidth';
import { isAllowedLink } from './links';

/*
 * The editor's schema: exactly what the server accepts. What is pasted in is reduced to it, so that a paste can never
 * leave a note that cannot be saved.
 */

export const maxTableRows = 50;
export const maxTableColumns = 10;
export const maxListDepth = 4;

export interface SchemaHooks {
  /** Whether a file belongs to the note. */
  holds: (attachmentId: string) => boolean;
  /** Told when a paste held files of another note, which were left out. */
  onForeignFiles: () => void;
  /** Told when a change was left out because it made a table larger than a note can hold. */
  onTableTooLarge: () => void;
  onEditLink: () => void;
}

const NoteImage = Node.create({
  name: 'image',
  group: 'block',
  atom: true,
  draggable: true,

  addAttributes() {
    return {
      attachmentId: {
        default: null,
        parseHTML: (element) => element.getAttribute('data-attachment-id'),
        renderHTML: (attributes) => ({
          'data-attachment-id': attributes.attachmentId as string,
        }),
      },
      alt: {
        default: null,
        parseHTML: (element) =>
          element.getAttribute('alt')?.slice(0, 200) || null,
      },
      width: {
        default: null,
        parseHTML: (element) => {
          const width = Number(element.getAttribute('data-width'));
          return width ? clampWidth(width) : null;
        },
        renderHTML: (attributes) =>
          attributes.width ? { 'data-width': String(attributes.width) } : {},
      },
    };
  },

  // Only an image of a note. A picture from a web page has no attachment and is left out.
  parseHTML: () => [{ tag: 'img[data-attachment-id]' }],
  renderHTML: ({ HTMLAttributes }) => ['img', HTMLAttributes],

  addNodeView: () => ReactNodeViewRenderer(ImageView),

  addKeyboardShortcuts() {
    const resize = (by: number) => () => {
      const { selection } = this.editor.state;
      if (
        !(selection instanceof NodeSelection) ||
        selection.node.type.name !== 'image'
      ) {
        return false;
      }
      const width = (selection.node.attrs.width as number | null) ?? 100;
      return this.editor.commands.command(({ tr }) => {
        tr.setNodeAttribute(selection.from, 'width', clampWidth(width + by));
        tr.setSelection(NodeSelection.create(tr.doc, selection.from));
        return true;
      });
    };
    return {
      'Shift-ArrowRight': resize(widthStep),
      'Shift-ArrowLeft': resize(-widthStep),
    };
  },
});

const NoteFile = Node.create({
  name: 'attachment',
  group: 'block',
  atom: true,
  draggable: true,

  addAttributes() {
    return {
      attachmentId: {
        default: null,
        parseHTML: (element) => element.getAttribute('data-attachment-id'),
        renderHTML: (attributes) => ({
          'data-attachment-id': attributes.attachmentId as string,
        }),
      },
    };
  },

  parseHTML: () => [{ tag: 'div[data-attachment-id]' }],
  renderHTML: ({ HTMLAttributes }) => ['div', HTMLAttributes],
  addNodeView: () => ReactNodeViewRenderer(FileBlockView),
});

/** Text given a size of its own. Only a size from the list is read back, so a pasted page cannot bring others. */
const NoteFontSize = Mark.create({
  name: 'fontSize',

  addAttributes() {
    return {
      size: {
        default: null,
        parseHTML: (element) => Number(element.getAttribute('data-font-size')),
        renderHTML: (attributes) => ({
          'data-font-size': String(attributes.size),
          style: `font-size: ${(attributes.size as number) / 16}rem`,
        }),
      },
    };
  },

  parseHTML: () => [
    {
      tag: 'span[data-font-size]',
      getAttrs: (element) =>
        fontSizes.includes(Number(element.getAttribute('data-font-size')))
          ? null
          : false,
    },
  ],
  renderHTML: ({ HTMLAttributes }) => ['span', HTMLAttributes, 0],
});

/** A link keeps its address and nothing else that a pasted page might give it. */
const NoteLink = Link.extend({
  addAttributes() {
    const fixed = (value: string | null) => ({
      default: value,
      parseHTML: () => value,
    });
    return {
      ...this.parent?.(),
      target: fixed('_blank'),
      rel: fixed('noopener noreferrer nofollow'),
      class: fixed(null),
      title: fixed(null),
    };
  },
}).configure({
  openOnClick: false,
  autolink: true,
  linkOnPaste: true,
  isAllowedUri: (url) => isAllowedLink(url),
  shouldAutoLink: (url) => isAllowedLink(url),
});

/** Cells are never merged, and hold text only. Alignment is set on the paragraphs in them. */
const cellAttributes = () => {
  const fixed = (value: number | null) => ({
    default: value,
    parseHTML: () => value,
  });
  return {
    colspan: fixed(1),
    rowspan: fixed(1),
    colwidth: fixed(null),
    align: fixed(null),
  };
};
const NoteTableCell = TableCell.extend({
  content: 'paragraph+',
  addAttributes: cellAttributes,
});
const NoteTableHeader = TableHeader.extend({
  content: 'paragraph+',
  addAttributes: cellAttributes,
});

/** Characters that the server refuses, which text copied from elsewhere can carry. */
const withoutControlCharacters = (text: string) =>
  // eslint-disable-next-line no-control-regex
  text.replace(/[\u0000-\u0008\u000b-\u001f]/g, (c) => (c === '\r' ? c : ''));

const NotePaste = Extension.create<{ hooks: SchemaHooks | null }>({
  name: 'notePaste',
  addOptions: () => ({ hooks: null }),
  addProseMirrorPlugins() {
    const { hooks } = this.options;
    const own = (fragment: Fragment): Fragment => {
      const kept: DocumentNode[] = [];
      fragment.forEach((node) => {
        if (
          isFileNode(node.type.name) &&
          !hooks!.holds(String(node.attrs.attachmentId))
        ) {
          hooks!.onForeignFiles();
          return;
        }
        kept.push(node.isLeaf ? node : node.copy(own(node.content)));
      });
      return Fragment.fromArray(kept);
    };
    return [
      new Plugin({
        props: {
          transformPastedText: withoutControlCharacters,
          transformPastedHTML: (html) =>
            withoutControlCharacters(html).replace(
              /(<ol\b[^>]*?)\stype=("[^"]*"|'[^']*'|[^\s>]+)/gi,
              '$1',
            ),
          transformPasted: (slice) =>
            new Slice(own(slice.content), slice.openStart, slice.openEnd),
        },
      }),
    ];
  },
});

/** How many rows and columns the tables of a document have beyond their limits. */
function tableExcess(document: DocumentNode): number {
  let excess = 0;
  document.descendants((node) => {
    if (node.type.name !== 'table') return !node.isTextblock;
    let columns = 0;
    node.forEach((row) => {
      columns = Math.max(columns, row.childCount);
    });
    excess += Math.max(0, node.childCount - maxTableRows);
    excess += Math.max(0, columns - maxTableColumns);
    return false;
  });
  return excess;
}

/** Keeps lists and tables within their limits, and adds the two shortcuts the editor's parts do not have. */
const NoteKeys = Extension.create<{ hooks: SchemaHooks | null }>({
  name: 'noteKeys',
  // Before the list and table keys.
  priority: 1000,
  addOptions: () => ({ hooks: null }),
  addProseMirrorPlugins() {
    const { hooks } = this.options;
    return [
      new Plugin({
        // A paste or a drop can bring a large table, or grow the one that pasted cells land in. Such a change is
        // left out whole. One that does not add to the excess passes, so that a table can still be made smaller.
        filterTransaction: (transaction, state) => {
          if (!transaction.docChanged) return true;
          const excess = tableExcess(transaction.doc);
          if (excess === 0 || excess <= tableExcess(state.doc)) return true;
          hooks?.onTableTooLarge();
          return false;
        },
      }),
    ];
  },
  addKeyboardShortcuts() {
    return {
      Tab: () => {
        const { $from } = this.editor.state.selection;
        let depth = 0;
        for (let level = $from.depth; level > 0; level -= 1) {
          const node = $from.node(level);
          const name = node.type.name;
          if (name === 'listItem' || name === 'taskItem') depth += 1;
          if (name === 'table' && node.childCount >= maxTableRows) {
            // Tab in the last cell would add a row beyond the limit.
            const row = $from.index(level);
            const cell = $from.index(level + 1);
            if (
              row === node.childCount - 1 &&
              cell === node.child(row).childCount - 1
            ) {
              return true;
            }
          }
        }
        return depth >= maxListDepth;
      },
      'Mod-k': () => {
        this.options.hooks?.onEditLink();
        return true;
      },
      'Mod-Shift-x': () => this.editor.commands.toggleStrike(),
    };
  },
});

export function noteExtensions(hooks: SchemaHooks): Extensions {
  return [
    StarterKit.configure({
      blockquote: false,
      code: false,
      codeBlock: false,
      horizontalRule: false,
      link: false,
      // It would change a note just by opening it. The gap cursor allows typing after a table or an image.
      trailingNode: false,
      heading: { levels: [1, 2, 3] },
    }),
    NoteLink,
    NoteFontSize,
    TableKit.configure({
      table: { resizable: false },
      tableCell: false,
      tableHeader: false,
    }),
    NoteTableCell,
    NoteTableHeader,
    TaskList,
    TaskItem.configure({
      nested: true,
      a11y: {
        checkboxLabel: (node) => `Done: ${node.textContent || 'empty item'}`,
      },
    }),
    TextAlign.configure({
      types: ['heading', 'paragraph'],
      alignments: ['left', 'center', 'right'],
    }),
    NoteImage,
    NoteFile,
    NotePaste.configure({ hooks }),
    NoteKeys.configure({ hooks }),
  ];
}
