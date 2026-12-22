import { NodeViewWrapper, type NodeViewProps } from '@tiptap/react';
import {
  useRef,
  useState,
  type PointerEvent as ReactPointerEvent,
} from 'react';
import { Button } from '../../../shared/ui/Button';
import { Icon } from '../../../shared/ui/Icon';
import { attachmentUrl } from '../api';
import { useFiles } from './filesContext';
import { clampWidth } from './imageWidth';

/**
 * An image in the text. Its width is a share of the text's width. When it is selected, it can be resized by dragging
 * its corner or with Shift and the arrow keys, and removed with the button on its other corner.
 */
export function ImageView({
  node,
  selected,
  editor,
  getPos,
  deleteNode,
}: NodeViewProps) {
  const { noteId, attachments, readOnly, requestRemove } = useFiles();
  const id = String(node.attrs.attachmentId);
  const attachment = attachments.find((item) => item.id === id);
  // While the corner is dragged, the width is only shown. The note changes once, when it is let go, so that one
  // resize is one step to undo.
  const [dragged, setDragged] = useState<number | null>(null);
  const width = dragged ?? (node.attrs.width as number | null);
  const frame = useRef<HTMLDivElement>(null);
  const image = useRef<HTMLImageElement>(null);

  // Setting the one attribute leaves the image selected.
  function setWidth(value: number) {
    const position = getPos();
    if (position === undefined) return;
    editor.commands.command(({ tr }) => {
      tr.setNodeAttribute(position, 'width', value);
      return true;
    });
  }

  function startResize(event: ReactPointerEvent<HTMLSpanElement>) {
    const container = frame.current?.parentElement?.clientWidth ?? 0;
    const from = image.current?.getBoundingClientRect().width ?? 0;
    if (!container || !from) return;
    event.preventDefault();
    const handle = event.currentTarget;
    handle.setPointerCapture(event.pointerId);
    const startX = event.clientX;
    let next: number | null = null;
    const move = (moved: PointerEvent) => {
      next = clampWidth(((from + moved.clientX - startX) / container) * 100);
      setDragged(next);
    };
    const end = (ended: PointerEvent) => {
      handle.removeEventListener('pointermove', move);
      handle.removeEventListener('pointerup', end);
      handle.removeEventListener('pointercancel', end);
      setDragged(null);
      if (ended.type === 'pointerup' && next !== null) setWidth(next);
    };
    handle.addEventListener('pointermove', move);
    handle.addEventListener('pointerup', end);
    handle.addEventListener('pointercancel', end);
  }

  if (!attachment) {
    return (
      <NodeViewWrapper className="note-file note-file--missing">
        <span>This image is no longer available.</span>
        {!readOnly && (
          <Button variant="quiet" onClick={deleteNode}>
            Take it out of the note
          </Button>
        )}
      </NodeViewWrapper>
    );
  }

  return (
    <NodeViewWrapper className="note-image-block">
      <div
        ref={frame}
        className={selected ? 'note-image note-image--selected' : 'note-image'}
        style={width ? { width: `${width}%` } : undefined}
      >
        <img
          ref={image}
          src={attachmentUrl(noteId, id)}
          alt={String(node.attrs.alt ?? attachment.fileName)}
          data-drag-handle
        />
        {selected && !readOnly && (
          <>
            <button
              type="button"
              className="note-image-remove"
              aria-label={`Remove image ${attachment.fileName}`}
              title="Remove image"
              contentEditable={false}
              onClick={() => requestRemove(id)}
            >
              <Icon name="close" />
            </button>
            <span
              className="note-image-handle"
              title="Drag to resize"
              aria-hidden="true"
              onPointerDown={startResize}
            />
          </>
        )}
      </div>
    </NodeViewWrapper>
  );
}
