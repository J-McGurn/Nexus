import { NodeViewWrapper, type NodeViewProps } from '@tiptap/react';
import { Button } from '../../../shared/ui/Button';
import { Icon } from '../../../shared/ui/Icon';
import { useFiles } from './filesContext';
import { AttachmentDetails, AttachmentLinks } from '../AttachmentItem';

/** A file in the text, shown as a block with its name, type and size, and what can be done with it. */
export function FileBlockView({ node, selected, deleteNode }: NodeViewProps) {
  const { noteId, attachments, readOnly, requestRemove } = useFiles();
  const id = String(node.attrs.attachmentId);
  const attachment = attachments.find((item) => item.id === id);

  return (
    <NodeViewWrapper
      className={selected ? 'note-file note-file--selected' : 'note-file'}
      data-drag-handle
    >
      <Icon name="attachment" />
      {attachment ? (
        <>
          <AttachmentDetails attachment={attachment} />
          <div className="note-file-actions">
            <AttachmentLinks noteId={noteId} attachment={attachment} />
            {!readOnly && (
              <Button
                variant="quiet"
                aria-label={`Remove ${attachment.fileName}`}
                onClick={() => requestRemove(id)}
              >
                Remove
              </Button>
            )}
          </div>
        </>
      ) : (
        <>
          <span className="note-file-name">
            This file is no longer available.
          </span>
          {!readOnly && (
            <Button variant="quiet" onClick={deleteNode}>
              Take it out of the note
            </Button>
          )}
        </>
      )}
    </NodeViewWrapper>
  );
}
