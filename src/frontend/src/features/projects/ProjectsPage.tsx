import { useCallback, useEffect, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { useApiResource } from '../../shared/api/useApiResource';
import { totalPages } from '../../shared/api/paging';
import { formatInstant } from '../../shared/dates';
import { changeParams, readChoice, readPage } from '../../shared/listParams';
import { Button } from '../../shared/ui/Button';
import { EmptyState } from '../../shared/ui/EmptyState';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { Pagination } from '../../shared/ui/Pagination';
import { ProgressBar } from '../../shared/ui/ProgressBar';
import { SearchForm, searchMaxLength } from '../../shared/ui/SearchForm';
import { SelectField } from '../../shared/ui/SelectField';
import { StatusBadge } from '../../shared/ui/StatusBadge';
import { useAnnouncement } from '../../shared/useAnnouncement';
import {
  listProjects,
  progressText,
  type Project,
  type ProjectListRequest,
  type ProjectSort,
  type ProjectStatusFilter,
  type SortDirection,
} from './api';
import { ProjectFormDialog } from './ProjectFormDialog';
import './Projects.css';

const statuses: readonly ProjectStatusFilter[] = ['active', 'archived', 'all'];
const sorts: readonly ProjectSort[] = ['name', 'created', 'updated'];
const directions: readonly SortDirection[] = ['asc', 'desc'];
const defaultDirections: Record<ProjectSort, SortDirection> = {
  name: 'asc',
  created: 'desc',
  updated: 'desc',
};

export function ProjectsPage() {
  const [params, setParams] = useSearchParams();
  const navigate = useNavigate();
  const [announcement] = useAnnouncement();
  const [creating, setCreating] = useState(false);

  const status = readChoice(params, 'status', statuses, 'active');
  const sort = readChoice(params, 'sort', sorts, 'name');
  const direction = readChoice(
    params,
    'direction',
    directions,
    defaultDirections[sort],
  );
  const search = (params.get('q') ?? '').trim().slice(0, searchMaxLength);
  const page = readPage(params);
  const filtered = status !== 'active' || search !== '';

  const request: ProjectListRequest = {
    status,
    sort,
    direction,
    search: search || undefined,
    page,
  };
  const projects = useApiResource(
    `projects ${JSON.stringify(request)}`,
    async (signal) => {
      const result = await listProjects(request, signal);
      // Tell "no projects at all" apart from "no active projects".
      let hasAny = result.totalCount > 0 || filtered;
      if (!hasAny) {
        const all = await listProjects(
          { status: 'all', sort: 'name', direction: 'asc', pageSize: 1 },
          signal,
        );
        hasAny = all.totalCount > 0;
      }
      return { ...result, hasAny };
    },
  );

  const change = useCallback(
    (changes: Record<string, string | null>) =>
      setParams((current) => changeParams(current, changes)),
    [setParams],
  );
  const goToPage = useCallback(
    (next: number) => change({ page: next > 1 ? String(next) : null }),
    [change],
  );

  const loaded =
    projects.state.kind === 'success' ? projects.state.value : null;
  const shown = loaded ?? projects.lastValue;
  const total =
    projects.state.kind === 'error' || !shown ? null : shown.totalCount;

  // A page that no longer exists gives way to the last one.
  const pastTheEnd =
    loaded !== null &&
    loaded.items.length === 0 &&
    loaded.totalCount > 0 &&
    page > 1;
  const lastPage = shown ? totalPages(shown) : 1;
  useEffect(() => {
    if (pastTheEnd) goToPage(lastPage);
  }, [pastTheEnd, lastPage, goToPage]);

  return (
    <>
      <title>Projects · NEXUS</title>
      <div className="page-header">
        <h1>Projects</h1>
        <Button onClick={() => setCreating(true)}>New project</Button>
      </div>
      <p role="status" className="announcement muted">
        {announcement}
      </p>

      <SearchForm
        label="Search project names"
        value={search}
        onSearch={(value) => change({ q: value })}
      />
      <div className="filters">
        <SelectField
          label="Status"
          value={status}
          onChange={(event) =>
            change({
              status:
                event.target.value === 'active' ? null : event.target.value,
            })
          }
        >
          <option value="active">Active</option>
          <option value="archived">Archived</option>
          <option value="all">All</option>
        </SelectField>
        <SelectField
          label="Sort by"
          value={sort}
          onChange={(event) =>
            change({
              sort: event.target.value === 'name' ? null : event.target.value,
              direction: null,
            })
          }
        >
          <option value="name">Name</option>
          <option value="created">Recently created</option>
          <option value="updated">Recently updated</option>
        </SelectField>
        <SelectField
          label="Direction"
          value={direction}
          onChange={(event) =>
            change({
              direction:
                event.target.value === defaultDirections[sort]
                  ? null
                  : event.target.value,
            })
          }
        >
          <option value="asc">Ascending</option>
          <option value="desc">Descending</option>
        </SelectField>
      </div>
      <div className="section-header results-summary">
        <p role="status" className="muted">
          {total === null
            ? ''
            : `${total} ${total === 1 ? 'project' : 'projects'}`}
        </p>
      </div>

      {projects.state.kind === 'loading' && (
        <LoadingState label="Loading projects…" />
      )}
      {projects.state.kind === 'error' && (
        <FormAlert>
          <p>{projects.state.message}</p>
          <Button variant="quiet" onClick={projects.reload}>
            Try again
          </Button>
        </FormAlert>
      )}
      {loaded && loaded.items.length === 0 && !pastTheEnd && (
        <NoProjects
          status={status}
          searching={search !== ''}
          hasAny={loaded.hasAny}
          onCreate={() => setCreating(true)}
        />
      )}
      {loaded && loaded.items.length > 0 && (
        <ul className="record-list" aria-label="Projects">
          {loaded.items.map((project) => (
            <ProjectRow key={project.id} project={project} />
          ))}
        </ul>
      )}
      {shown && projects.state.kind !== 'error' && (
        <Pagination
          page={page}
          pageSize={shown.pageSize}
          totalCount={shown.totalCount}
          onChange={goToPage}
        />
      )}

      <ProjectFormDialog
        open={creating}
        onClose={() => setCreating(false)}
        onSaved={(project) => {
          setCreating(false);
          void navigate(`/projects/${project.id}`, {
            state: { message: 'Project created.' },
          });
        }}
      />
    </>
  );
}

function ProjectRow({ project }: { project: Project }) {
  return (
    <li className="record">
      <div className="record-body">
        <Link className="record-title" to={`/projects/${project.id}`}>
          {project.name}
        </Link>
        {project.description && (
          <p className="record-summary">{project.description}</p>
        )}
        <div className="project-progress">
          <ProgressBar
            label={`Progress of ${project.name}`}
            percent={project.progress.percent}
            text={progressText(project.progress)}
          />
        </div>
        <p className="record-meta">
          {project.status === 'archived' && (
            <StatusBadge label="Archived" icon="archive" />
          )}
          <span>Updated {formatInstant(project.updatedUtc)}</span>
        </p>
      </div>
    </li>
  );
}

function NoProjects({
  status,
  searching,
  hasAny,
  onCreate,
}: {
  status: ProjectStatusFilter;
  searching: boolean;
  hasAny: boolean;
  onCreate: () => void;
}) {
  if (searching) {
    return <EmptyState title="No projects match your search" icon="empty" />;
  }
  if (status === 'archived') {
    return <EmptyState title="No archived projects" icon="empty" />;
  }
  if (status === 'active' && hasAny) {
    return (
      <EmptyState title="You have no active projects" icon="empty">
        Choose Archived or All under Status to see the others.
      </EmptyState>
    );
  }
  return (
    <EmptyState
      title="You have no projects yet"
      icon="empty"
      action={<Button onClick={onCreate}>New project</Button>}
    />
  );
}
