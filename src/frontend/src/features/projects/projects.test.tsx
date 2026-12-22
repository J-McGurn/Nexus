import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { localToday } from '../../shared/dates';
import { expectNoAccessibilityViolations } from '../../test/axe';
import { defaultAccount, otherAccount, stubApi } from '../../test/fakeApi';
import { renderApp } from '../../test/renderApp';
import { jsonResponse } from '../../test/responses';

const me = defaultAccount.id;

function setUp() {
  return stubApi({ signedInAs: defaultAccount });
}

const location = () => screen.getByTestId('location').textContent;
const list = () => screen.findByRole('list', { name: 'Projects' });
const projectNames = async () =>
  within(await list())
    .getAllByRole('link')
    .map((link) => link.textContent);
const down = () => {
  throw new TypeError('Failed to fetch');
};

describe('the projects page', () => {
  it('shows loading, then an empty state that offers to create the first project', async () => {
    const api = setUp();
    const release = api.holdOnce('GET', /\/projects\?/);
    renderApp('/projects');

    expect(await screen.findByText('Loading projects…')).toBeInTheDocument();
    await expectNoAccessibilityViolations();
    release();

    expect(
      await screen.findByText('You have no projects yet'),
    ).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: 'New project' })).toHaveLength(
      2,
    );
    expect(document.title).toBe('Projects · NEXUS');
    await expectNoAccessibilityViolations();
  });

  it('lists active projects with progress, and says when none is active', async () => {
    const api = setUp();
    const project = api.modules.addProject(me, {
      name: 'Kitchen',
      description: 'New tiles',
    });
    api.modules.addTask(me, { title: 'a', projectId: project.id });
    api.modules.addTask(me, {
      title: 'b',
      projectId: project.id,
      status: 'done',
    });
    api.modules.addProject(me, { name: 'Old', status: 'archived' });
    api.modules.addProject(otherAccount.id, { name: 'Not mine' });
    renderApp('/projects');

    expect(await projectNames()).toEqual(['Kitchen']);
    expect(
      screen.getByText('1 of 2 tasks completed (50%)'),
    ).toBeInTheDocument();
    expect(
      screen.getByRole('progressbar', { name: 'Progress of Kitchen' }),
    ).toHaveAttribute('aria-valuenow', '50');
    expect(screen.getByText('1 project')).toBeInTheDocument();
    await expectNoAccessibilityViolations();
  });

  it('keeps the status, sort, direction and search in the address', async () => {
    const user = userEvent.setup();
    const api = setUp();
    api.modules.addProject(me, { name: 'Alpha' });
    api.modules.addProject(me, { name: 'Beta' });
    api.modules.addProject(me, { name: 'Gone', status: 'archived' });
    renderApp('/projects?page=7');
    await screen.findByLabelText('Status');

    await user.selectOptions(screen.getByLabelText('Status'), 'all');
    // Any change of filter goes back to the first page.
    expect(location()).toBe('/projects?status=all');
    await waitFor(async () =>
      expect(await projectNames()).toEqual(['Alpha', 'Beta', 'Gone']),
    );
    expect(within(await list()).getByText('Archived')).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Sort by'), 'created');
    expect(location()).toBe('/projects?status=all&sort=created');
    expect(screen.getByLabelText('Direction')).toHaveValue('desc');
    await user.selectOptions(screen.getByLabelText('Direction'), 'asc');
    expect(location()).toBe('/projects?status=all&sort=created&direction=asc');

    await user.type(screen.getByRole('searchbox'), 'bet{Enter}');
    expect(location()).toBe(
      '/projects?status=all&sort=created&direction=asc&q=bet',
    );
    await waitFor(async () => expect(await projectNames()).toEqual(['Beta']));
    expect(api.matching('GET', /q=bet/)).not.toHaveLength(0);
  });

  it('restores the filters from the address, and ignores values that mean nothing', async () => {
    const api = setUp();
    api.modules.addProject(me, { name: 'Gone', status: 'archived' });
    renderApp('/projects?status=archived&sort=nonsense&direction=desc');

    expect(await projectNames()).toEqual(['Gone']);
    expect(screen.getByLabelText('Status')).toHaveValue('archived');
    expect(screen.getByLabelText('Sort by')).toHaveValue('name');
    expect(api.matching('GET', /sort=name&direction=desc/)).toHaveLength(1);
  });

  it('has its own empty states for filters and searches', async () => {
    const user = userEvent.setup();
    const api = setUp();
    api.modules.addProject(me, { name: 'Old', status: 'archived' });
    renderApp('/projects');

    expect(
      await screen.findByText('You have no active projects'),
    ).toBeInTheDocument();
    await user.type(screen.getByRole('searchbox'), 'zzz{Enter}');
    expect(
      await screen.findByText('No projects match your search'),
    ).toBeInTheDocument();
  });

  it('pages through a long list and gives way to the last page when the page is past the end', async () => {
    const user = userEvent.setup();
    const api = setUp();
    for (let i = 0; i < 60; i += 1) {
      api.modules.addProject(me, {
        name: `P ${String(i).padStart(2, '0')}`,
      });
    }
    renderApp('/projects?page=9');

    await waitFor(() => expect(location()).toBe('/projects?page=2'));
    expect(await projectNames()).toHaveLength(10);
    await user.click(screen.getByRole('button', { name: 'Previous' }));
    expect(location()).toBe('/projects');
    await waitFor(async () => expect(await projectNames()).toHaveLength(50));
  });

  it('shows a failure with a way to try again', async () => {
    const user = userEvent.setup();
    const api = setUp();
    api.modules.addProject(me, { name: 'Back' });
    api.once('GET', /\/projects\?/, down);
    renderApp('/projects');

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'The NEXUS API could not be reached.',
    );
    await expectNoAccessibilityViolations();
    await user.click(screen.getByRole('button', { name: 'Try again' }));

    expect(await projectNames()).toEqual(['Back']);
  });

  it('creates a project and goes to its page', async () => {
    const user = userEvent.setup();
    const api = setUp();
    renderApp('/projects');
    await screen.findByText('You have no projects yet');

    await user.click(
      screen.getAllByRole('button', { name: 'New project' })[0]!,
    );
    const dialog = screen.getByRole('dialog', { name: 'New project' });
    await expectNoAccessibilityViolations();
    await user.type(within(dialog).getByLabelText(/^Name/), 'Garden');
    await user.type(within(dialog).getByLabelText('Description'), 'Beds');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create project' }),
    );

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Garden' }),
    ).toBeInTheDocument();
    expect(await screen.findByText('Project created.')).toBeInTheDocument();
    expect(api.matching('POST', /\/projects$/)[0]!.body).toEqual({
      name: 'Garden',
      description: 'Beds',
      keyPrefix: 'GAR',
      targetDate: null,
    });
  });

  it('links validation messages to their fields and sends nothing', async () => {
    const user = userEvent.setup();
    const api = setUp();
    renderApp('/projects');
    await screen.findByText('You have no projects yet');
    await user.click(
      screen.getAllByRole('button', { name: 'New project' })[0]!,
    );

    await user.click(screen.getByRole('button', { name: 'Create project' }));

    const name = screen.getByLabelText(/^Name/);
    expect(name).toHaveAttribute('aria-invalid', 'true');
    expect(name).toHaveAccessibleDescription('Enter a name.');
    await waitFor(() => expect(name).toHaveFocus());
    expect(api.matching('POST', /./)).toHaveLength(0);
    await expectNoAccessibilityViolations();
  });

  it('shows the server’s field messages and keeps what was typed when the network fails', async () => {
    const user = userEvent.setup();
    const api = setUp();
    renderApp('/projects');
    await screen.findByText('You have no projects yet');
    await user.click(
      screen.getAllByRole('button', { name: 'New project' })[0]!,
    );
    await user.type(screen.getByLabelText(/^Name/), 'Kept text');

    api.once('POST', /\/projects$/, () =>
      jsonResponse(
        { errors: { name: ['The name must not be that.'] } },
        { status: 400 },
        'application/problem+json',
      ),
    );
    await user.click(screen.getByRole('button', { name: 'Create project' }));
    await waitFor(() =>
      expect(screen.getByLabelText(/^Name/)).toHaveAccessibleDescription(
        'The name must not be that.',
      ),
    );

    api.once('POST', /\/projects$/, down);
    await user.click(screen.getByRole('button', { name: 'Create project' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'The NEXUS API could not be reached.',
    );
    expect(screen.getByLabelText(/^Name/)).toHaveValue('Kept text');
  });
});

describe('a project’s page', () => {
  function withProject() {
    const api = setUp();
    const project = api.modules.addProject(me, {
      name: 'Kitchen',
      description: 'New tiles',
    });
    return { api, project };
  }

  const heading = (name: string) =>
    screen.findByRole('heading', { level: 1, name });

  const open = (project: { id: string }, tab?: string) =>
    renderApp(`/projects/${project.id}${tab ? `?tab=${tab}` : ''}`);
  const figures = () => screen.getByRole('list', { name: 'Key figures' });
  const day = (offset: number) => {
    const date = new Date();
    date.setDate(date.getDate() + offset);
    return localToday(date);
  };

  it('says how many tasks need attention when not all are listed', async () => {
    const api = setUp();
    const project = api.modules.addProject(me, { name: 'Busy' });
    for (let number = 1; number <= 55; number += 1) {
      api.modules.addTask(me, {
        title: `Late ${number}`,
        projectId: project.id,
        dueDate: day(-1),
      });
    }
    open(project);

    expect(await screen.findByText('Showing 50 of 55.')).toBeInTheDocument();
  });

  it('says when a task added from the header is filtered out of the Tasks tab', async () => {
    const user = userEvent.setup();
    const api = setUp();
    const project = api.modules.addProject(me, { name: 'Kitchen' });
    renderApp(`/projects/${project.id}?tab=tasks&status=done`);
    await screen.findByText('No tasks match these filters');

    await user.click(screen.getByRole('button', { name: 'Add task' }));
    const dialog = screen.getByRole('dialog', { name: 'New task' });
    await user.type(within(dialog).getByLabelText(/^Title/), 'Hidden');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create task' }),
    );

    expect(
      await screen.findByText(/leave it out of this list/),
    ).toBeInTheDocument();
    // Leaving the tab forgets it.
    await user.click(screen.getByRole('tab', { name: 'Board' }));
    await user.click(screen.getByRole('tab', { name: /^Tasks/ }));
    await screen.findByRole('table', { name: 'Tasks' });
    expect(
      screen.queryByText(/leave it out of this list/),
    ).not.toBeInTheDocument();
  });

  it('shows the header, three key figures and the Overview', async () => {
    const { api, project } = withProject();
    api.modules.addTask(me, {
      title: 'Late',
      projectId: project.id,
      dueDate: day(-4),
      priority: 1,
    });
    api.modules.addTask(me, {
      title: 'Soon',
      projectId: project.id,
      dueDate: day(2),
      priority: 2,
    });
    api.modules.addTask(me, {
      title: 'Finished',
      projectId: project.id,
      status: 'done',
    });
    api.modules.addTask(me, {
      title: 'Far off',
      projectId: project.id,
      dueDate: day(40),
    });
    open(project);

    await heading('Kitchen');
    const cards = within(figures()).getAllByRole('listitem');
    expect(cards.map((card) => card.textContent)).toEqual([
      'Progress25%1 of 4 tasks done',
      'Overdue1Oldest 4 days late',
      'Due in 7 days11 at P1 or P2',
    ]);
    expect(api.matching('GET', /today=/)[0]!.path).toBe(
      `/api/v1/projects/${project.id}?today=${localToday()}`,
    );
    expect(
      screen.getByRole('tab', { name: 'Overview', selected: true }),
    ).toBeInTheDocument();
    const attention = await screen.findByRole('table', {
      name: 'Needs attention',
    });
    expect(
      within(attention)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['KIT-1 Late', 'KIT-2 Soon']);
    expect(screen.getByRole('tab', { name: 'Tasks3' })).toBeInTheDocument();
    expect(await screen.findByText('Created KIT-4')).toBeInTheDocument();
    expect(screen.getByText('Target date')).toBeInTheDocument();
    expect(document.title).toBe('Kitchen · NEXUS');
    await expectNoAccessibilityViolations();
  });

  it('keeps the tab in the address and moves between tabs with the keyboard', async () => {
    const user = userEvent.setup();
    const { project } = withProject();
    open(project, 'board');
    await heading('Kitchen');

    const board = screen.getByRole('tab', { name: 'Board' });
    expect(board).toHaveAttribute('aria-selected', 'true');
    board.focus();
    await user.keyboard('{ArrowRight}');
    expect(location()).toBe(`/projects/${project.id}?tab=tasks`);
    expect(screen.getByRole('tab', { name: /Tasks/ })).toHaveFocus();
    await user.keyboard('{End}');
    expect(location()).toBe(`/projects/${project.id}?tab=timeline`);
    await user.keyboard('{Home}');
    expect(location()).toBe(`/projects/${project.id}`);
  });

  it('lists the project’s tasks without a project column', async () => {
    const { api, project } = withProject();
    api.modules.addTask(me, { title: 'Inside', projectId: project.id });
    api.modules.addTask(me, { title: 'Outside' });
    open(project, 'tasks');

    const table = await screen.findByRole('table', { name: 'Tasks' });
    expect(within(table).getAllByRole('row')).toHaveLength(2);
    expect(
      within(table).queryByRole('columnheader', { name: 'Project' }),
    ).toBeNull();
    expect(screen.queryByLabelText('Project')).not.toBeInTheDocument();
    await expectNoAccessibilityViolations();
  });

  it('adds a task from the header, numbered with the prefix, and updates the figures', async () => {
    const user = userEvent.setup();
    const { api, project } = withProject();
    open(project);
    await heading('Kitchen');
    expect(
      await screen.findByText('Nothing is overdue or due this week'),
    ).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Add task' }));
    const dialog = screen.getByRole('dialog', { name: 'New task' });
    expect(within(dialog).getByLabelText('Project')).toHaveValue(project.id);
    await user.type(within(dialog).getByLabelText(/^Title/), 'Order tiles');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create task' }),
    );

    expect(await screen.findByText('KIT-1 added.')).toBeInTheDocument();
    expect(
      await screen.findByText('0 of 1 task done', { exact: false }),
    ).toBeInTheDocument();
    expect(api.modules.tasks[0]!.projectId).toBe(project.id);
  });

  it('shows four columns on the board, never cancelled tasks, with each card’s moves', async () => {
    const user = userEvent.setup();
    const { api, project } = withProject();
    const inProject = { projectId: project.id };
    api.modules.addTask(me, { title: 'Waiting', ...inProject });
    api.modules.addTask(me, {
      title: 'Stuck',
      status: 'blocked',
      statusBeforeBlock: 'inProgress',
      statusReason: 'Parts',
      ...inProject,
    });
    api.modules.addTask(me, {
      title: 'Dropped',
      status: 'cancelled',
      statusReason: 'x',
      ...inProject,
    });
    open(project, 'board');

    await screen.findByRole('region', { name: 'To do' });
    const columns = within(screen.getByRole('tabpanel')).getAllByRole('region');
    expect(columns.map((c) => c.getAttribute('aria-label'))).toEqual([
      'To do',
      'In progress',
      'Blocked',
      'Done',
    ]);
    const column = (name: string) => screen.getByRole('region', { name });
    expect(column('To do')).toHaveTextContent('Waiting');
    expect(column('Blocked')).toHaveTextContent('Parts');
    expect(column('Done')).toHaveTextContent('No tasks');
    expect(screen.queryByText('Dropped')).not.toBeInTheDocument();
    await expectNoAccessibilityViolations();

    await user.click(
      within(column('To do')).getByRole('button', {
        name: 'Next: In progress',
      }),
    );
    expect(
      await screen.findByText('KIT-1 moved to In progress.'),
    ).toBeInTheDocument();
    await waitFor(() =>
      expect(column('In progress')).toHaveTextContent('Waiting'),
    );
    // Focus follows the card to its new column.
    await waitFor(() =>
      expect(
        screen.getByRole('group', { name: 'Moves for KIT-1' }),
      ).toHaveFocus(),
    );
  });

  it('moves a card by dragging only when the workflow allows it', async () => {
    const { api, project } = withProject();
    api.modules.addTask(me, { title: 'Drag me', projectId: project.id });
    open(project, 'board');
    const column = (name: string) => screen.getByRole('region', { name });
    const card = async () =>
      (await screen.findByRole('link', { name: /Drag me/ })).closest('li')!;
    const drag = async (to: string) => {
      fireEvent.dragStart(await card());
      fireEvent.dragOver(column(to));
      fireEvent.drop(column(to));
    };

    await drag('Done');
    expect(
      await screen.findByText('KIT-1 cannot be moved from To do to Done.'),
    ).toBeInTheDocument();
    expect(column('To do')).toHaveTextContent('Drag me');
    expect(api.matching('POST', /moves/)).toHaveLength(0);

    await drag('In progress');
    await waitFor(() =>
      expect(column('In progress')).toHaveTextContent('Drag me'),
    );

    // Blocking needs a reason, so a drag asks for one, and dismissing leaves the card.
    await drag('Blocked');
    const dialog = screen.getByRole('dialog', { name: 'Block KIT-1' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Go back' }));
    expect(column('In progress')).toHaveTextContent('Drag me');
  });

  it('lists the notes the project applies to, set on them or on a folder', async () => {
    const { api, project } = withProject();
    const other = api.modules.addProject(me, { name: 'Garden' });
    const work = api.notes.addFolder(me, {
      name: 'Work',
      projectId: project.id,
    });
    api.notes.addNote(me, { title: 'Set here', projectId: project.id });
    api.notes.addNote(me, { title: 'Inherited', folderId: work.id });
    api.notes.addNote(me, {
      title: 'Opted out',
      folderId: work.id,
      mode: 'none',
    });
    api.notes.addNote(me, { title: 'Elsewhere', projectId: other.id });
    open(project, 'notes');

    const table = await screen.findByRole('table', { name: 'Notes' });
    expect(
      within(table)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Inherited', 'Set here']);
    expect(table).toHaveTextContent('Work');
    expect(screen.getAllByRole('tab').map((tab) => tab.textContent)).toEqual([
      'Overview',
      'Board',
      expect.stringMatching(/^Tasks/),
      'Notes',
      'Timeline',
    ]);
    await expectNoAccessibilityViolations();
  });

  it('says when a project has no notes', async () => {
    const { project } = withProject();
    open(project, 'notes');

    expect(
      await screen.findByText('This project has no notes'),
    ).toBeInTheDocument();
  });

  it('draws a bar for each dated task and lists the undated ones', async () => {
    const { api, project } = withProject();
    const inProject = { projectId: project.id };
    api.modules.addTask(me, {
      title: 'Late',
      dueDate: day(-2),
      startDate: day(-9),
      ...inProject,
    });
    api.modules.addTask(me, { title: 'Whenever', ...inProject });
    api.modules.addTask(me, {
      title: 'Dropped',
      dueDate: day(3),
      status: 'cancelled',
      statusReason: 'x',
      ...inProject,
    });
    open(project, 'timeline');

    const rows = await screen.findByRole('list', { name: 'Timeline' });
    expect(within(rows).getAllByRole('listitem')).toHaveLength(1);
    expect(rows).toHaveTextContent('overdue');
    expect(screen.getByRole('heading', { name: 'No due date' })).toBeVisible();
    expect(screen.getByRole('link', { name: /Whenever/ })).toBeInTheDocument();
    expect(screen.queryByText('Dropped')).not.toBeInTheDocument();
    await expectNoAccessibilityViolations();
  });

  it('edits the project, keeping a locked prefix, and sets a target date', async () => {
    const user = userEvent.setup();
    const { api, project } = withProject();
    api.modules.addTask(me, { title: 'x', projectId: project.id });
    open(project);
    await heading('Kitchen');

    await user.click(screen.getByRole('button', { name: 'Edit' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit project' });
    expect(within(dialog).getByLabelText('Key prefix')).toBeDisabled();
    await user.type(within(dialog).getByLabelText('Target date'), '2030-06-30');
    await user.click(
      within(dialog).getByRole('button', { name: 'Save changes' }),
    );

    expect(await screen.findByText('Project saved.')).toBeInTheDocument();
    expect(api.modules.projects[0]!.targetDate).toBe('2030-06-30');
    expect(api.modules.projects[0]!.keyPrefix).toBe('KIT');
  });

  it('explains a conflict and only replaces the typed text when asked', async () => {
    const user = userEvent.setup();
    const { api, project } = withProject();
    open(project);
    await heading('Kitchen');
    await user.click(screen.getByRole('button', { name: 'Edit' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit project' });
    const name = within(dialog).getByLabelText(/^Name/);
    await user.clear(name);
    await user.type(name, 'Mine');
    project.name = 'Theirs';
    api.modules.touch(project);

    await user.click(
      within(dialog).getByRole('button', { name: 'Save changes' }),
    );

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'This project was changed elsewhere.',
    );
    expect(name).toHaveValue('Mine');
    await user.click(
      within(dialog).getByRole('button', { name: 'Load the latest version' }),
    );
    await waitFor(() => expect(name).toHaveValue('Theirs'));
  });

  it('archives and unarchives, announcing each and keeping the focus', async () => {
    const user = userEvent.setup();
    const { project } = withProject();
    open(project);
    await heading('Kitchen');

    const button = screen.getByRole('button', { name: 'Archive' });
    button.focus();
    await user.keyboard('{Enter}');
    expect(await screen.findByText('Project archived.')).toBeInTheDocument();
    expect(await screen.findByText('Archived')).toBeInTheDocument();
    expect(button).toHaveTextContent('Unarchive');
    expect(button).toHaveFocus();
    await user.keyboard('{Enter}');
    expect(await screen.findByText('Project unarchived.')).toBeInTheDocument();
  });

  it.each([
    [0, 'It has no tasks.'],
    [1, 'Its 1 task will be kept and will no longer belong to a project.'],
    [3, 'Its 3 tasks will be kept and will no longer belong to a project.'],
  ])(
    'says what happens to %i tasks before deleting, and can be cancelled',
    async (count, text) => {
      const user = userEvent.setup();
      const { api, project } = withProject();
      for (let i = 0; i < count; i += 1) {
        api.modules.addTask(me, { title: `t${i}`, projectId: project.id });
      }
      open(project);
      await heading('Kitchen');

      await user.click(screen.getByRole('button', { name: 'Delete' }));
      const dialog = screen.getByRole('dialog', {
        name: 'Delete this project?',
      });
      expect(await within(dialog).findByText(text)).toBeInTheDocument();
      await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));

      expect(api.matching('DELETE', /./)).toHaveLength(0);
    },
  );

  it('deletes, returns to the list with a message and keeps the tasks', async () => {
    const user = userEvent.setup();
    const { api, project } = withProject();
    api.modules.addTask(me, { title: 'Survivor', projectId: project.id });
    open(project);
    await heading('Kitchen');

    await user.click(screen.getByRole('button', { name: 'Delete' }));
    await user.click(screen.getByRole('button', { name: 'Delete project' }));

    expect(await screen.findByText('Project deleted.')).toBeInTheDocument();
    expect(location()).toBe('/projects');
    expect(api.modules.tasks).toMatchObject([
      { title: 'Survivor', projectId: null, key: 'KIT-1' },
    ]);
    await waitFor(() => expect(screen.getByRole('main')).toHaveFocus());
  });

  it('keeps the dialog open and says to try again when the deletion loses a race', async () => {
    const user = userEvent.setup();
    const { api, project } = withProject();
    api.once('DELETE', /\/projects\//, () =>
      jsonResponse(
        { code: 'concurrency_conflict', title: 'Changed' },
        { status: 409 },
        'application/problem+json',
      ),
    );
    open(project);
    await heading('Kitchen');

    await user.click(screen.getByRole('button', { name: 'Delete' }));
    await user.click(screen.getByRole('button', { name: 'Delete project' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Try again.');
    await user.click(screen.getByRole('button', { name: 'Delete project' }));
    expect(await screen.findByText('Project deleted.')).toBeInTheDocument();
  });

  it.each(['a project that does not exist', 'another account’s project'])(
    'shows the same not-found page for %s',
    async (which) => {
      const api = setUp();
      const theirs = api.modules.addProject(otherAccount.id, {
        name: 'Secret',
      });
      renderApp(
        `/projects/${which.startsWith('another') ? theirs.id : 'does-not-exist'}`,
      );

      await heading('Project not found');
      expect(screen.queryByText('Secret')).not.toBeInTheDocument();
      await expectNoAccessibilityViolations();
    },
  );

  it('shows a failure with a way to try again', async () => {
    const user = userEvent.setup();
    const { api, project } = withProject();
    api.once('GET', /\/projects\/0/, down);
    open(project);

    expect(await screen.findByRole('alert')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Try again' }));
    await heading('Kitchen');
  });
});

describe('signing out', () => {
  it('sends an anonymous visitor to sign in', async () => {
    stubApi();
    renderApp('/projects');

    await screen.findByRole('heading', { level: 1, name: 'Sign in' });
    expect(location()).toBe('/sign-in?returnTo=%2Fprojects');
  });

  it('does so too when the session ends while using the page', async () => {
    const user = userEvent.setup();
    const api = setUp();
    renderApp('/projects');
    await screen.findByText('You have no projects yet');

    api.expireSession();
    await user.selectOptions(screen.getByLabelText('Status'), 'all');

    await screen.findByRole('heading', { level: 1, name: 'Sign in' });
  });
});
