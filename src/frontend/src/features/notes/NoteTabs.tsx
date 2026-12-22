import { useEffect, useRef, type KeyboardEvent } from 'react';
import { Button } from '../../shared/ui/Button';
import { Icon } from '../../shared/ui/Icon';

export interface NoteTab {
  id: string;
  title: string;
  /** The note's folders, as words. Empty at the root. */
  location: string;
  unsaved: boolean;
}

interface NoteTabsProps {
  tabs: readonly NoteTab[];
  activeId: string | null;
  onSelect: (id: string) => void;
  onClose: (id: string) => void;
}

/**
 * The open notes. Each has a button that shows it and one that closes it. The arrow keys move along them, and Delete
 * closes the one that has the focus.
 */
export function NoteTabs({ tabs, activeId, onSelect, onClose }: NoteTabsProps) {
  const list = useRef<HTMLUListElement>(null);
  const titles = tabs.map((tab) => tab.title);

  useEffect(() => {
    list.current
      ?.querySelector('[aria-current="page"]')
      ?.scrollIntoView?.({ block: 'nearest', inline: 'nearest' });
  }, [activeId]);

  function onKeyDown(event: KeyboardEvent, id: string) {
    const buttons = [
      ...list.current!.querySelectorAll<HTMLButtonElement>('.note-tab-name'),
    ];
    const at = buttons.indexOf(event.currentTarget as HTMLButtonElement);
    if (event.key === 'Delete') {
      event.preventDefault();
      (buttons[at + 1] ?? buttons[at - 1])?.focus();
      onClose(id);
    } else if (event.key === 'ArrowRight' || event.key === 'ArrowLeft') {
      const next = buttons[at + (event.key === 'ArrowRight' ? 1 : -1)];
      if (!next) return;
      event.preventDefault();
      next.focus();
    }
  }

  return (
    <nav className="note-tabs" aria-label="Open notes">
      <ul ref={list}>
        {tabs.map((tab) => {
          // Two notes with the same title are told apart by their folder.
          const twin = titles.filter((title) => title === tab.title).length > 1;
          return (
            <li
              key={tab.id}
              className={
                tab.id === activeId ? 'note-tab note-tab--active' : 'note-tab'
              }
            >
              <button
                type="button"
                className="note-tab-name"
                aria-current={tab.id === activeId ? 'page' : undefined}
                title={`${tab.location || 'Top level'} / ${tab.title}`}
                onClick={() => onSelect(tab.id)}
                onKeyDown={(event) => onKeyDown(event, tab.id)}
              >
                <span className="note-tab-title">{tab.title}</span>
                {twin && (
                  <span className="note-tab-folder">
                    {tab.location || 'Top level'}
                  </span>
                )}
                {tab.unsaved && (
                  <>
                    <span className="note-tab-dot" aria-hidden="true" />
                    <span className="visually-hidden">(unsaved changes)</span>
                  </>
                )}
              </button>
              <Button
                variant="quiet"
                className="note-tab-close"
                aria-label={`Close ${tab.title}`}
                onClick={() => onClose(tab.id)}
              >
                <Icon name="close" />
              </Button>
            </li>
          );
        })}
      </ul>
    </nav>
  );
}
