import { useEditorState, type Editor } from '@tiptap/react';
import { useEffect, useRef, type KeyboardEvent, type ReactNode } from 'react';
import { Icon, type IconName } from '../../../shared/ui/Icon';
import { blockFontSize, stepFontSize } from './fontSize';
import { maxTableColumns, maxTableRows } from './schema';

interface NoteToolbarProps {
  editor: Editor;
  disabled: boolean;
  onLink: () => void;
  onImage: () => void;
  onFile: () => void;
}

/** The size of the table that holds the selection, or null outside a table. */
function tableAt(editor: Editor) {
  const { $from } = editor.state.selection;
  for (let depth = $from.depth; depth > 0; depth -= 1) {
    const node = $from.node(depth);
    if (node.type.name === 'table') {
      return { rows: node.childCount, columns: node.child(0).childCount };
    }
  }
  return null;
}

const headingLevel = (editor: Editor) =>
  editor.isActive('heading')
    ? (editor.getAttributes('heading').level as number)
    : null;

/**
 * The formatting controls. Those that do not apply where the caret is are disabled rather than hidden, and toggles
 * say whether they are on. The arrow keys move between them, so that the toolbar is one stop in the tab order.
 */
export function NoteToolbar({
  editor,
  disabled,
  onLink,
  onImage,
  onFile,
}: NoteToolbarProps) {
  const state = useEditorState({
    editor,
    selector: ({ editor: current }) => ({
      bold: current.isActive('bold'),
      italic: current.isActive('italic'),
      underline: current.isActive('underline'),
      strike: current.isActive('strike'),
      link: current.isActive('link'),
      paragraph: current.isActive('paragraph'),
      h1: current.isActive('heading', { level: 1 }),
      h2: current.isActive('heading', { level: 2 }),
      h3: current.isActive('heading', { level: 3 }),
      bullet: current.isActive('bulletList'),
      ordered: current.isActive('orderedList'),
      tasks: current.isActive('taskList'),
      center: current.isActive({ textAlign: 'center' }),
      right: current.isActive({ textAlign: 'right' }),
      table: tableAt(current),
      size:
        (current.getAttributes('fontSize').size as number | undefined) ??
        blockFontSize(headingLevel(current)),
      baseSize: blockFontSize(headingLevel(current)),
      undo: current.can().undo(),
      redo: current.can().redo(),
    }),
  });
  const bar = useRef<HTMLDivElement>(null);

  const buttons = () => [
    ...(bar.current?.querySelectorAll<HTMLButtonElement>(
      'button:not(:disabled)',
    ) ?? []),
  ];

  // One button is in the tab order: the one last used, or the first that can be.
  useEffect(() => {
    const all = [...(bar.current?.querySelectorAll('button') ?? [])];
    const current =
      all.find((button) => button.tabIndex === 0 && !button.disabled) ??
      all.find((button) => !button.disabled);
    for (const button of all) button.tabIndex = button === current ? 0 : -1;
  });

  function moveFocus(event: KeyboardEvent) {
    const all = buttons();
    const at = all.indexOf(document.activeElement as HTMLButtonElement);
    if (at < 0) return;
    const next = {
      ArrowRight: (at + 1) % all.length,
      ArrowLeft: (at - 1 + all.length) % all.length,
      Home: 0,
      End: all.length - 1,
    }[event.key];
    if (next === undefined) return;
    event.preventDefault();
    for (const button of all) button.tabIndex = -1;
    all[next]!.tabIndex = 0;
    all[next]!.focus();
  }

  const chain = () => editor.chain().focus();

  const button = (
    label: string,
    content: ReactNode,
    action: () => void,
    options: { pressed?: boolean; off?: boolean; wide?: boolean } = {},
  ) => (
    <button
      type="button"
      className={options.wide ? 'note-tool note-tool--wide' : 'note-tool'}
      aria-label={label}
      title={label}
      aria-pressed={options.pressed}
      disabled={disabled || options.off}
      // The selection in the text stays while the button is clicked.
      onMouseDown={(event) => event.preventDefault()}
      onClick={action}
    >
      {content}
    </button>
  );
  const icon = (name: IconName) => <Icon name={name} />;

  const table = state.table;
  const smaller = stepFontSize(state.size, -1);
  const larger = stepFontSize(state.size, 1);
  // The size the block has anyway needs no mark.
  const resize = (size: number) =>
    size === state.baseSize
      ? chain().unsetMark('fontSize').run()
      : chain().setMark('fontSize', { size }).run();
  return (
    // The toolbar pattern: the container handles the arrow keys for the buttons in it.
    <div
      ref={bar}
      className="note-toolbar"
      role="toolbar"
      aria-label="Formatting"
      onKeyDown={moveFocus}
    >
      <div className="note-tool-group">
        {button('Undo', icon('undo'), () => chain().undo().run(), {
          off: !state.undo,
        })}
        {button('Redo', icon('redo'), () => chain().redo().run(), {
          off: !state.redo,
        })}
      </div>
      <div className="note-tool-group">
        {button(
          'Decrease font size',
          icon('textSmaller'),
          () => resize(smaller!),
          {
            off: smaller === null,
          },
        )}
        <span className="note-font-size" title="Font size">
          <span className="visually-hidden">Font size </span>
          {state.size}
        </span>
        {button(
          'Increase font size',
          icon('textLarger'),
          () => resize(larger!),
          {
            off: larger === null,
          },
        )}
      </div>
      <div className="note-tool-group">
        {button('Bold', <b>B</b>, () => chain().toggleBold().run(), {
          pressed: state.bold,
        })}
        {button('Italic', <i>I</i>, () => chain().toggleItalic().run(), {
          pressed: state.italic,
        })}
        {button('Underline', <u>U</u>, () => chain().toggleUnderline().run(), {
          pressed: state.underline,
        })}
        {button('Strikethrough', <s>S</s>, () => chain().toggleStrike().run(), {
          pressed: state.strike,
        })}
      </div>
      <div className="note-tool-group">
        {button(
          'Text (paragraph)',
          'Text',
          () => chain().setParagraph().run(),
          {
            pressed: state.paragraph,
            wide: true,
          },
        )}
        {([1, 2, 3] as const).map((level) => (
          <span key={level}>
            {button(
              `H${level} (heading ${level})`,
              `H${level}`,
              () => chain().toggleHeading({ level }).run(),
              { pressed: state[`h${level}`] },
            )}
          </span>
        ))}
      </div>
      <div className="note-tool-group">
        {button(
          'Bulleted list',
          icon('bulletList'),
          () => chain().toggleBulletList().run(),
          { pressed: state.bullet },
        )}
        {button(
          'Numbered list',
          icon('numberedList'),
          () => chain().toggleOrderedList().run(),
          { pressed: state.ordered },
        )}
        {button(
          'Checklist',
          icon('checklist'),
          () => chain().toggleTaskList().run(),
          { pressed: state.tasks },
        )}
      </div>
      <div className="note-tool-group">
        {button(
          'Insert table',
          icon('table'),
          () =>
            chain()
              .insertTable({ rows: 3, cols: 3, withHeaderRow: true })
              .run(),
          { off: table !== null },
        )}
        {button('Add row', '+ Row', () => chain().addRowAfter().run(), {
          off: !table || table.rows >= maxTableRows,
          wide: true,
        })}
        {button(
          'Add column',
          '+ Column',
          () => chain().addColumnAfter().run(),
          { off: !table || table.columns >= maxTableColumns, wide: true },
        )}
        {button('Delete row', '− Row', () => chain().deleteRow().run(), {
          off: !table,
          wide: true,
        })}
        {button(
          'Delete column',
          '− Column',
          () => chain().deleteColumn().run(),
          { off: !table, wide: true },
        )}
        {button(
          'Delete table',
          'Delete table',
          () => chain().deleteTable().run(),
          { off: !table, wide: true },
        )}
      </div>
      <div className="note-tool-group">
        {button('Link', icon('link'), onLink, { pressed: state.link })}
      </div>
      <div className="note-tool-group">
        {button(
          'Align left',
          icon('alignLeft'),
          () => chain().setTextAlign('left').run(),
          { pressed: !state.center && !state.right },
        )}
        {button(
          'Align centre',
          icon('alignCenter'),
          () => chain().setTextAlign('center').run(),
          { pressed: state.center },
        )}
        {button(
          'Align right',
          icon('alignRight'),
          () => chain().setTextAlign('right').run(),
          { pressed: state.right },
        )}
      </div>
      <div className="note-tool-group">
        {button('Insert image', icon('image'), onImage)}
        {button('Attach file', icon('attachment'), onFile)}
      </div>
    </div>
  );
}
