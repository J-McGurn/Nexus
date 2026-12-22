import { createContext, useContext } from 'react';
import type { Attachment } from '../api';

/** What the image and attachment blocks of a note need to know about its files. */
export interface FilesContextValue {
  noteId: string;
  attachments: readonly Attachment[];
  readOnly: boolean;
  /** Asks the user, then deletes the stored file and takes its blocks out of the text. */
  requestRemove: (attachmentId: string) => void;
}

export const FilesContext = createContext<FilesContextValue | null>(null);

export function useFiles(): FilesContextValue {
  const value = useContext(FilesContext);
  if (!value) throw new Error('A file block needs the files of its note.');
  return value;
}
