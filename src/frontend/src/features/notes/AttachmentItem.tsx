import { attachmentUrl, sizeText, type Attachment } from './api';

const extensionOf = (name: string) => {
  const dot = name.lastIndexOf('.');
  return dot < 0 ? 'File' : name.slice(dot + 1).toUpperCase();
};

export function AttachmentDetails({ attachment }: { attachment: Attachment }) {
  return (
    <span className="note-file-details">
      <span className="note-file-name">{attachment.fileName}</span>
      <span className="muted">
        {extensionOf(attachment.fileName)} · {sizeText(attachment.sizeBytes)}
      </span>
    </span>
  );
}

/** An image can be opened in a new tab. Any file can be downloaded: NEXUS never runs one. */
export function AttachmentLinks({
  noteId,
  attachment,
}: {
  noteId: string;
  attachment: Attachment;
}) {
  return (
    <>
      {attachment.kind === 'image' && (
        <a
          href={attachmentUrl(noteId, attachment.id)}
          target="_blank"
          rel="noopener noreferrer"
          aria-label={`Open ${attachment.fileName} in a new tab`}
        >
          Open
        </a>
      )}
      <a
        href={attachmentUrl(noteId, attachment.id, true)}
        download={attachment.fileName}
        aria-label={`Download ${attachment.fileName}`}
      >
        Download
      </a>
    </>
  );
}
