import { Link } from 'react-router';
import { useApiResource } from '../../shared/api/useApiResource';
import { formatDateTime } from '../../shared/dates';
import { Button } from '../../shared/ui/Button';
import { DataTable, type Column } from '../../shared/ui/DataTable';
import { EmptyState } from '../../shared/ui/EmptyState';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { getTree, type NoteSummary, type NoteTree } from '../notes/api';
import { buildTree, folderPathText } from '../notes/treeModel';
import type { Project } from './api';

/**
 * The notes that the project applies to, the last changed first. The server says which project applies to each note,
 * whether it was set on the note or comes from a folder above it.
 */
export function ProjectNotes({ project }: { project: Project }) {
  const tree = useApiResource(`project notes ${project.id}`, getTree);

  if (tree.state.kind === 'loading') {
    return <LoadingState label="Loading the notes…" />;
  }
  if (tree.state.kind === 'error') {
    return (
      <FormAlert>
        <p>{tree.state.message}</p>
        <Button variant="quiet" onClick={tree.reload}>
          Try again
        </Button>
      </FormAlert>
    );
  }
  return <NoteList projectId={project.id} tree={tree.state.value} />;
}

function NoteList({ projectId, tree }: { projectId: string; tree: NoteTree }) {
  const notes = tree.notes
    .filter((note) => note.projectAssociation.effective.projectId === projectId)
    .sort((a, b) => Date.parse(b.updatedUtc) - Date.parse(a.updatedUtc));

  if (notes.length === 0) {
    return (
      <EmptyState title="This project has no notes" icon="notes">
        Associate a note, or a folder of notes, with this project to see it
        here.
      </EmptyState>
    );
  }

  const model = buildTree(tree);
  const columns: Column<NoteSummary>[] = [
    {
      key: 'title',
      header: 'Note',
      cell: (note) => <Link to={`/notes/${note.id}`}>{note.title}</Link>,
    },
    {
      key: 'folder',
      header: 'Folder',
      cell: (note) => folderPathText(model, note.id) || 'Top level',
    },
    {
      key: 'updated',
      header: 'Last modified',
      cell: (note) => formatDateTime(note.updatedUtc),
    },
  ];

  return (
    <DataTable
      label="Notes"
      columns={columns}
      rows={notes}
      rowKey={(note) => note.id}
    />
  );
}
