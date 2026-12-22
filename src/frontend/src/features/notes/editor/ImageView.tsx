import { NodeViewWrapper, type NodeViewProps } from '@tiptap/react';
import { useRef, type PointerEvent as ReactPointerEvent } from 'react';
import { Button } from '../../../shared/ui/Button';
import { attachmentUrl } from '../api';
import { useFiles } from './filesContext';
import { clampWidth, widthStep } from './imageWidth';

/**
 * An image in the text. Its width is a share of the text's width. When it is selected, it can be resized by dragging
 * its corner, with the buttons below it, or with Shift and the arrow keys.
 */
export function ImageView({
  node,
  selected,
  updateAttributes,
  deleteNode,
}: NodeViewProps) {
  const { noteId, attachments, readOnly, requestRemove } = useFiles();
  const id = String(node.attrs.attachmentId);
  const attachment = attachments.find((item) => item.id === id);
  const width = node.attrs.width as number | null;
  const frame = useRef<HTMLDivElement>(null);
  const image = useRef<HTMLImageElement>(null);

  function startResize(event: ReactPointerEvent<HTMLSpanElement>) {
    const container = frame.current?.parentElement?.clientWidth ?? 0;
    const from = image.current?.getBoundingClientRect().width ?? 0;
    if (!container || !from) return;
    event.preventDefault();
    const handle = event.currentTarget;
    handle.setPointerCapture(event.pointerId);
    const startX = event.clientX;
    const move = (moved: PointerEvent) => {
      updateAttributes({
        width: clampWidth(((from + moved.clientX - startX) / container) * 100),
      });
    };
    const end = () => {
      handle.removeEventListener('pointermove', move);
      handle.removeEventListener('pointerup', end);
      handle.removeEventListener('pointercancel', end);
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
          <span
            className="note-image-handle"
            aria-hidden="true"
            onPointerDown={startResize}
          />
        )}
      </div>
      {selected && !readOnly && (
        <div
          className="note-image-actions"
          role="group"
          aria-label={`Size of ${attachment.fileName}`}
          contentEditable={false}
        >
          <Button
            variant="quiet"
            onClick={() =>
              updateAttributes({
                width: clampWidth((width ?? 100) - widthStep),
              })
            }
          >
            Smaller
          </Button>
          <Button
            variant="quiet"
            onClick={() =>
              updateAttributes({
                width: clampWidth((width ?? 100) + widthStep),
              })
            }
          >
            Larger
          </Button>
          <Button variant="quiet" onClick={() => requestRemove(id)}>
            Remove image
          </Button>
        </div>
      )}
    </NodeViewWrapper>
  );
}
