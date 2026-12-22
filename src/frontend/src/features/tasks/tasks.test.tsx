import { screen, waitFor, within } from '@testing-library/react';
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
const table = () => screen.findByRole('table', { name: 'Tasks' });
const bodyRows = async () =>
  within(await table())
    .getAllByRole('row')
    .slice(1);
/** The text of one column, by its position, for every row. */
const column = async (index: number) =>
  (await bodyRows()).map(
    (row) => within(row).getAllByRole('cell')[index]!.textContent,
  );
const titles = () => column(1);
const heading = (name: string) =>
  screen.findByRole('heading', { level: 1, name });
const down = () => {
  throw new TypeError('Failed to fetch');
};
const daysFromToday = (days: number) => {
  const date = new Date();
  date.setDate(date.getDate() + days);
  return localToday(date);
};

describe('the tasks page', () => {
  it('shows loading, then an empty state with a way to create the first task', async () => {
    const api = setUp();
    const release = api.holdOnce('GET', /\/tasks\?/);
    renderApp('/tasks');

    expect(await screen.findByText('Loading tasks…')).toBeInTheDocument();
    await expectNoAccessibilityViolations();
    release();

    expect(
      await screen.findByText('You have no tasks yet'),
    ).toBeInTheDocument();
    expect(
      screen.getByRole('button', { name: 'Create task' }),
    ).toBeInTheDocument();
    expect(screen.getByText('0 tasks')).toBeInTheDocument();
    expect(document.title).toBe('Tasks · NEXUS');
    await expectNoAccessibilityViolations();
  });

  it('asks for open tasks in the default order, and says when there are only finished ones', async () => {
    const api = setUp();
    api.modules.addTask(me, { title: 'Done', status: 'done' });
    renderApp('/tasks');

    expect(
      await screen.findByText('You have no open tasks'),
    ).toBeInTheDocument();
    const [request] = api.matching('GET', /status=open/);
    expect(request!.path).toBe('/api/v1/tasks?status=open');
  });

  it('shows key, summary, project, status, priority and due date in a table', async () => {
    const api = setUp();
    const project = api.modules.addProject(me, { name: 'Website' });
    api.modules.addTask(me, {
      title: 'Late',
      dueDate: daysFromToday(-1),
      priority: 1,
      projectId: project.id,
    });
    api.modules.addTask(me, {
      title: 'Now',
      dueDate: daysFromToday(0),
      status: 'blocked',
      statusReason: 'x',
      statusBeforeBlock: 'toDo',
    });
    api.modules.addTask(me, { title: 'Undated', priority: 5 });
    api.modules.addTask(otherAccount.id, { title: 'Not mine' });
    renderApp('/tasks');

    const [late, now, undated] = await bodyRows();
    expect(
      within(await table())
        .getAllByRole('columnheader')
        .map((header) => header.textContent!.replace(/[▲▼]/, '')),
    ).toEqual(['Key', 'Summary', 'Project', 'Status', 'Priority', 'Due']);
    expect(late).toHaveTextContent('WEB-1');
    expect(late).toHaveTextContent('To do');
    expect(late).toHaveTextContent('P1');
    expect(late).toHaveTextContent('overdue');
    expect(
      within(late!).getByRole('link', { name: 'Website' }),
    ).toHaveAttribute('href', `/projects/${project.id}`);
    expect(now).toHaveTextContent('TASK-1');
    expect(now).toHaveTextContent('Blocked');
    expect(now).toHaveTextContent('today');
    expect(undated).toHaveTextContent('P5');
    expect(screen.getByText('3 tasks')).toBeInTheDocument();
    await expectNoAccessibilityViolations();
  });

  it('marks the default order on Priority, and sorts by any heading both ways', async () => {
    const user = userEvent.setup();
    const api = setUp();
    const web = api.modules.addProject(me, { name: 'Web', keyPrefix: 'WEB' });
    // WEB-1 to WEB-11, so that natural order shows: 3 before 11.
    for (let i = 1; i <= 11; i += 1) {
      api.modules.addTask(me, { title: `t${i}`, projectId: web.id });
    }
    api.modules.addTask(me, { title: 'urgent', priority: 1 });
    renderApp('/tasks');
    const header = (name: string) =>
      screen.getByRole('columnheader', { name: new RegExp(name) });
    await table();

    expect(header('Priority')).toHaveAttribute('aria-sort', 'ascending');
    expect(header('Key')).not.toHaveAttribute('aria-sort');
    expect((await column(0)).slice(0, 4)).toEqual([
      'TASK-1',
      'WEB-1',
      'WEB-2',
      'WEB-3',
    ]);
    expect((await column(0)).at(-1)).toBe('WEB-11');

    await user.click(screen.getByRole('button', { name: 'Key' }));
    expect(location()).toBe('/tasks?sort=key&direction=asc');
    await waitFor(() =>
      expect(header('Key')).toHaveAttribute('aria-sort', 'ascending'),
    );
    await user.click(screen.getByRole('button', { name: 'Key' }));
    expect(location()).toBe('/tasks?sort=key&direction=desc');
    await waitFor(async () => expect((await column(0))[0]).toBe('WEB-11'));
    expect(header('Key')).toHaveAttribute('aria-sort', 'descending');

    // From the default order, the Priority heading turns it around.
    await user.click(screen.getByRole('button', { name: 'Reset filters' }));
    await waitFor(() => expect(location()).toBe('/tasks'));
    await table();
    await user.click(screen.getByRole('button', { name: 'Priority' }));
    expect(location()).toBe('/tasks?sort=priority&direction=desc');

    for (const [button, sort] of [
      ['Summary', 'title'],
      ['Project', 'project'],
      ['Status', 'status'],
      ['Due', 'dueDate'],
    ]) {
      await user.click(await screen.findByRole('button', { name: button }));
      expect(location()).toBe(`/tasks?sort=${sort}&direction=asc`);
    }
  });

  it('keeps search, project and status in the address, with Cancelled and All', async () => {
    const user = userEvent.setup();
    const api = setUp();
    const project = api.modules.addProject(me, { name: 'Kitchen' });
    api.modules.addTask(me, { title: 'Open one', projectId: project.id });
    api.modules.addTask(me, {
      title: 'Dropped one',
      status: 'cancelled',
      statusReason: 'x',
    });
    renderApp('/tasks?page=4');
    await screen.findByRole('option', { name: 'Kitchen' });
    const choose = (label: string, value: string) =>
      user.selectOptions(screen.getByLabelText(label), value);

    expect(
      within(screen.getByLabelText('Status'))
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual([
      'Open',
      'To do',
      'In progress',
      'Blocked',
      'Done',
      'Cancelled',
      'All',
    ]);
    await choose('Status', 'cancelled');
    expect(location()).toBe('/tasks?status=cancelled');
    await waitFor(async () => expect(await titles()).toEqual(['Dropped one']));
    await choose('Status', 'all');
    await choose('Project', project.id);
    await user.type(screen.getByRole('searchbox'), 'kit-1{Enter}');
    expect(location()).toBe(
      `/tasks?status=all&projectId=${project.id}&q=kit-1`,
    );
    await waitFor(async () => expect(await titles()).toEqual(['Open one']));

    await user.clear(screen.getByRole('searchbox'));
    await user.type(screen.getByRole('searchbox'), 'zzz{Enter}');
    expect(
      await screen.findByText('No tasks match these filters'),
    ).toBeInTheDocument();
    await expectNoAccessibilityViolations();
    await user.click(screen.getByRole('button', { name: 'Reset filters' }));
    expect(location()).toBe('/tasks');
  });

  it('ignores values in the address that mean nothing', async () => {
    const api = setUp();
    renderApp('/tasks?status=open2&projectId=abc&sort=name&direction=up');

    await screen.findByText('You have no tasks yet');
    expect(screen.getByLabelText('Status')).toHaveValue('open');
    expect(screen.getByLabelText('Project')).toHaveValue('');
    expect(api.matching('GET', /\/tasks\?.*(projectId|sort=)/)).toHaveLength(0);
  });

  it('pages, keeping the paging control while the next page loads', async () => {
    const user = userEvent.setup();
    const api = setUp();
    for (let i = 0; i < 55; i += 1) {
      api.modules.addTask(me, { title: `T ${i}` });
    }
    renderApp('/tasks');
    await table();
    const next = screen.getByRole('button', { name: 'Next' });
    const release = api.holdOnce('GET', /page=2/);

    await user.click(next);

    expect(screen.getByText('Loading tasks…')).toBeInTheDocument();
    expect(next).toHaveFocus();
    release();
    await waitFor(async () => expect(await titles()).toHaveLength(5));
    expect(location()).toBe('/tasks?page=2');
  });

  it('shows a failure with a way to try again', async () => {
    const user = userEvent.setup();
    const api = setUp();
    api.modules.addTask(me, { title: 'Back' });
    api.once('GET', /\/tasks\?/, down);
    renderApp('/tasks');

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'The NEXUS API could not be reached.',
    );
    await user.click(screen.getByRole('button', { name: 'Try again' }));

    expect(await titles()).toEqual(['Back']);
  });

  it('creates a task with priority 3 by default, and with every field', async () => {
    const user = userEvent.setup();
    const api = setUp();
    const project = api.modules.addProject(me, { name: 'Kitchen' });
    api.modules.addProject(me, { name: 'Shelved', status: 'archived' });
    renderApp('/tasks');
    await screen.findByText('You have no tasks yet');
    await user.click(screen.getByRole('button', { name: 'Create task' }));
    const dialog = screen.getByRole('dialog', { name: 'New task' });
    await within(dialog).findByRole('option', { name: 'Kitchen' });
    expect(
      within(dialog).queryByRole('option', { name: /Shelved/ }),
    ).toBeNull();
    expect(within(dialog).getByLabelText('Priority')).toHaveValue('3');
    await expectNoAccessibilityViolations();

    await user.type(within(dialog).getByLabelText(/^Title/), 'Order tiles');
    await user.selectOptions(
      within(dialog).getByLabelText('Project'),
      project.id,
    );
    await user.selectOptions(within(dialog).getByLabelText('Priority'), '1');
    await user.type(within(dialog).getByLabelText('Start date'), '2030-05-01');
    await user.type(within(dialog).getByLabelText('Due date'), '2030-05-04');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create task' }),
    );

    expect(await screen.findByText('KIT-1 created.')).toBeInTheDocument();
    expect(await titles()).toEqual(['Order tiles']);
    expect(api.matching('POST', /\/tasks$/)[0]!.body).toEqual({
      title: 'Order tiles',
      description: null,
      projectId: project.id,
      priority: 1,
      startDate: '2030-05-01',
      dueDate: '2030-05-04',
    });
  });

  it('checks the dates, clears them and shows the server’s field messages', async () => {
    const user = userEvent.setup();
    const api = setUp();
    renderApp('/tasks');
    await screen.findByText('You have no tasks yet');
    await user.click(screen.getByRole('button', { name: 'Create task' }));
    const dialog = screen.getByRole('dialog', { name: 'New task' });
    const submit = () =>
      user.click(within(dialog).getByRole('button', { name: 'Create task' }));

    await submit();
    const title = within(dialog).getByLabelText(/^Title/);
    expect(title).toHaveAccessibleDescription('Enter a title.');
    await waitFor(() => expect(title).toHaveFocus());

    await user.type(title, 'x');
    await user.type(within(dialog).getByLabelText('Start date'), '2030-05-05');
    await user.type(within(dialog).getByLabelText('Due date'), '2030-05-04');
    await submit();
    expect(
      within(dialog).getByLabelText('Start date'),
    ).toHaveAccessibleDescription(
      'The start date must be on or before the due date.',
    );
    expect(api.matching('POST', /./)).toHaveLength(0);

    await user.click(
      within(dialog).getByRole('button', { name: 'Clear start date' }),
    );
    expect(within(dialog).getByLabelText('Start date')).toHaveValue('');
    expect(within(dialog).getByLabelText('Start date')).toHaveFocus();
    api.once('POST', /\/tasks$/, () =>
      jsonResponse(
        { errors: { projectId: ['Choose one of your projects.'] } },
        { status: 400 },
        'application/problem+json',
      ),
    );
    await submit();
    await waitFor(() =>
      expect(
        within(dialog).getByLabelText('Project'),
      ).toHaveAccessibleDescription('Choose one of your projects.'),
    );
    await expectNoAccessibilityViolations();
  });
});

describe('creating a task that the list leaves out', () => {
  async function create(user: ReturnType<typeof userEvent.setup>) {
    await user.click(screen.getByRole('button', { name: 'Create task' }));
    const dialog = screen.getByRole('dialog', { name: 'New task' });
    await user.type(within(dialog).getByLabelText(/^Title/), 'Hidden');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create task' }),
    );
  }
  const leftOut = /leave it out of this list/;

  it('says so, with a link to it, until the filters change', async () => {
    const user = userEvent.setup();
    setUp();
    renderApp('/tasks?status=done');
    await screen.findByText('No tasks match these filters');

    await create(user);

    expect(await screen.findByText(leftOut)).toHaveTextContent(
      'TASK-1 created.',
    );
    expect(screen.getByRole('link', { name: 'TASK-1' })).toBeInTheDocument();
    await expectNoAccessibilityViolations();
    await user.selectOptions(screen.getByLabelText('Status'), 'all');
    await table();
    expect(screen.queryByText(leftOut)).not.toBeInTheDocument();
  });

  it('says nothing when the new task is in the list', async () => {
    const user = userEvent.setup();
    setUp();
    renderApp('/tasks');
    await screen.findByText('You have no tasks yet');

    await create(user);

    await table();
    expect(screen.queryByText(leftOut)).not.toBeInTheDocument();
  });
});

describe('the full task view', () => {
  function withTask() {
    const api = setUp();
    const project = api.modules.addProject(me, { name: 'Website' });
    const task = api.modules.addTask(me, {
      title: 'Map URLs',
      description: 'Line one\nLine two',
      projectId: project.id,
      priority: 1,
      dueDate: '2030-05-04',
    });
    return { api, project, task };
  }

  const moves = () => screen.getByRole('group', { name: 'Moves for WEB-1' });
  const press = (user: ReturnType<typeof userEvent.setup>, name: string) =>
    user.click(within(moves()).getByRole('button', { name }));

  it('has breadcrumbs above the title, beside the app navigation', async () => {
    const { project, task } = withTask();
    renderApp(`/tasks/${task.id}`);

    await heading('Map URLs');
    expect(
      screen.getByRole('navigation', { name: 'Primary' }),
    ).toBeInTheDocument();
    expect(screen.getAllByRole('main')).toHaveLength(1);
    const crumbs = screen.getByRole('navigation', { name: 'Breadcrumb' });
    expect(
      within(crumbs)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual(['Website', 'Tasks', 'WEB-1']);
    expect(within(crumbs).getByRole('link', { name: 'Tasks' })).toHaveAttribute(
      'href',
      `/projects/${project.id}?tab=tasks`,
    );
    expect(
      within(screen.getByRole('group', { name: 'Task actions' }))
        .getAllByRole('button')
        .map((button) => button.textContent),
    ).toEqual(['Edit', 'Share', 'Delete']);
    expect(screen.getByText('P1 · Highest')).toBeInTheDocument();
    expect(document.title).toBe('WEB-1 Map URLs · NEXUS');
    await expectNoAccessibilityViolations();
  });

  it('returns to the list it was opened from after deleting', async () => {
    const user = userEvent.setup();
    const api = setUp();
    api.modules.addTask(me, { title: 'Here', status: 'done' });
    renderApp('/tasks?status=done');

    await user.click(await screen.findByRole('link', { name: 'Here' }));
    await heading('Here');
    expect(screen.getByRole('main')).toHaveFocus();
    await user.click(screen.getByRole('button', { name: 'Delete' }));
    await user.click(screen.getByRole('button', { name: 'Delete task' }));

    await heading('Tasks');
    expect(location()).toBe('/tasks?status=done');
    expect(screen.getByRole('main')).toHaveFocus();
  });

  it('offers exactly the moves of each status, with Previous disabled on a new task', async () => {
    const user = userEvent.setup();
    const { task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Map URLs');
    const offered = () =>
      within(moves())
        .getAllByRole('button')
        .map((button) => button.textContent);

    expect(offered()).toEqual(['Next: In progress', 'Previous', 'More']);
    expect(
      within(moves()).getByRole('button', { name: 'Previous' }),
    ).toHaveAttribute('aria-disabled', 'true');
    await press(user, 'More');
    expect(offered()).toEqual([
      'Next: In progress',
      'Previous',
      'More',
      'Block',
      'Cancel',
    ]);
    await user.keyboard('{Escape}');
    expect(within(moves()).getByRole('button', { name: 'More' })).toHaveFocus();
    expect(offered()).toHaveLength(3);

    await press(user, 'Next: In progress');
    expect(
      await screen.findByText('WEB-1 moved to In progress.'),
    ).toBeInTheDocument();
    await waitFor(() =>
      expect(offered()).toEqual(['Next: Done', 'Previous: To do', 'More']),
    );

    await press(user, 'Next: Done');
    await waitFor(() => expect(offered()).toEqual(['Previous: In progress']));
    // The button that was used is gone, so the focus goes to the controls.
    await waitFor(() => expect(moves()).toHaveFocus());

    await press(user, 'Previous: In progress');
    await waitFor(() => expect(offered()).toContain('Previous: To do'));
  });

  it('asks for a reason to block, shows it, and unblocks', async () => {
    const user = userEvent.setup();
    const { api, task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Map URLs');

    await press(user, 'More');
    await press(user, 'Block');
    const dialog = screen.getByRole('dialog', { name: 'Block WEB-1' });
    await user.click(
      within(dialog).getByRole('button', { name: 'Block task' }),
    );
    const reason = within(dialog).getByLabelText(/What is it waiting for/);
    expect(reason).toHaveAccessibleDescription('Say why.');
    expect(api.matching('POST', /moves/)).toHaveLength(0);
    await expectNoAccessibilityViolations();

    await user.type(reason, 'Waiting for DNS');
    await user.click(
      within(dialog).getByRole('button', { name: 'Block task' }),
    );

    expect(
      await screen.findByText('Reason: Waiting for DNS', {
        selector: '.task-aside p',
      }),
    ).toBeInTheDocument();
    expect(api.matching('POST', /moves/)[0]!.body).toEqual({
      move: 'block',
      reason: 'Waiting for DNS',
    });
    await press(user, 'Previous: To do');
    await waitFor(() => expect(api.modules.tasks[0]!.status).toBe('toDo'));
    expect(api.modules.tasks[0]!.statusReason).toBeNull();
  });

  it('leaves the task alone when the reason dialog is dismissed', async () => {
    const user = userEvent.setup();
    const { api, task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Map URLs');

    await press(user, 'More');
    await press(user, 'Cancel');
    const dialog = screen.getByRole('dialog', { name: 'Cancel WEB-1' });
    await user.click(within(dialog).getByRole('button', { name: 'Go back' }));

    expect(api.matching('POST', /moves/)).toHaveLength(0);
  });

  it('says when a move is no longer possible and reads the task again', async () => {
    const user = userEvent.setup();
    const { api, task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Map URLs');
    // Moved somewhere else in the meantime.
    task.status = 'done';
    api.modules.touch(task);

    await press(user, 'Next: In progress');

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'That move is not possible',
    );
    await waitFor(() =>
      expect(
        within(moves()).getByRole('button', { name: 'Previous: In progress' }),
      ).toBeInTheDocument(),
    );
  });

  it('copies a link to the task', async () => {
    const user = userEvent.setup();
    const { task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Map URLs');

    await user.click(screen.getByRole('button', { name: 'Share' }));

    expect(await screen.findByText('Link copied.')).toBeInTheDocument();
    expect(await navigator.clipboard.readText()).toBe(
      `${window.location.origin}/tasks/${task.id}`,
    );
  });

  it('shows comments and changes together and apart, by keyboard', async () => {
    const user = userEvent.setup();
    const { api, task } = withTask();
    api.modules.addComment(task, 'First thought');
    renderApp(`/tasks/${task.id}`);
    await heading('Map URLs');
    await press(user, 'Next: In progress');
    const tabs = screen.getByRole('tablist', {
      name: 'Comments and activity',
    });
    const entries = (name: string) => screen.findByRole('list', { name });

    await waitFor(async () => {
      const all = within(await entries('All')).getAllByRole('listitem');
      expect(all).toHaveLength(3);
      expect(all[0]).toHaveTextContent('Change');
      expect(all[0]).toHaveTextContent('Start: To do → In progress');
      expect(all[1]).toHaveTextContent('Comment');
      expect(all[2]).toHaveTextContent('Created “Map URLs” in Website');
    });

    within(tabs).getByRole('tab', { name: 'All' }).focus();
    await user.keyboard('{ArrowRight}');
    expect(within(tabs).getByRole('tab', { name: 'Comments' })).toHaveFocus();
    expect(
      within(await entries('Comments')).getAllByRole('listitem'),
    ).toHaveLength(1);
    await user.keyboard('{ArrowRight}');
    expect(
      within(await entries('Activity')).getAllByRole('listitem'),
    ).toHaveLength(2);
    expect(screen.getByLabelText('Add a comment')).not.toBeVisible();
    await expectNoAccessibilityViolations();
  });

  it('shows previous and new values of an edit', async () => {
    const user = userEvent.setup();
    const { task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Map URLs');

    await user.click(screen.getByRole('button', { name: 'Edit' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    await user.selectOptions(within(dialog).getByLabelText('Priority'), '4');
    await user.click(
      within(dialog).getByRole('button', { name: 'Save changes' }),
    );
    await screen.findByText('Task saved.');
    await user.click(screen.getByRole('tab', { name: 'Activity' }));

    const change = (
      await screen.findByRole('list', { name: 'Activity' })
    ).querySelector('del')!.parentElement!;
    expect(change).toHaveTextContent('Priority: from P1 → to P4');
  });

  it('adds, edits and deletes a comment', async () => {
    const user = userEvent.setup();
    const { api, task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Map URLs');
    await user.click(screen.getByRole('tab', { name: 'Comments' }));
    expect(await screen.findByText('No comments yet')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Add comment' }));
    expect(screen.getByLabelText('Add a comment')).toHaveAccessibleDescription(
      'Enter a comment.',
    );
    await user.type(screen.getByLabelText('Add a comment'), 'Hello');
    await user.click(screen.getByRole('button', { name: 'Add comment' }));
    expect(await screen.findByText('Comment added.')).toBeInTheDocument();
    expect(screen.getByLabelText('Add a comment')).toHaveValue('');

    await user.click(
      await screen.findByRole('button', { name: /^Edit comment from/ }),
    );
    const field = screen.getByLabelText('Edit comment');
    expect(field).toHaveFocus();
    await user.clear(field);
    await user.type(field, 'Changed');
    await user.click(screen.getByRole('button', { name: 'Save comment' }));
    expect(await screen.findByText('Comment saved.')).toBeInTheDocument();
    expect(await screen.findByText(/· edited/)).toBeInTheDocument();
    await waitFor(() =>
      expect(
        screen.getByRole('button', { name: /^Edit comment from/ }),
      ).toHaveFocus(),
    );

    await user.click(
      screen.getByRole('button', { name: /^Delete comment from/ }),
    );
    await expectNoAccessibilityViolations();
    await user.click(screen.getByRole('button', { name: 'Delete comment' }));
    expect(await screen.findByText('Comment deleted.')).toBeInTheDocument();
    expect(await screen.findByText('No comments yet')).toBeInTheDocument();
    expect(api.modules.comments).toHaveLength(0);
  });

  it('opens the workflow, describes it in words, and closes again', async () => {
    const user = userEvent.setup();
    const { task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Map URLs');

    await user.click(screen.getByRole('button', { name: 'View workflow' }));
    const dialog = screen.getByRole('dialog', { name: 'Task workflow' });
    expect(within(dialog).getByRole('img')).toHaveAccessibleName(
      /Tasks move down from To do, to In progress, to Done/,
    );
    await expectNoAccessibilityViolations();
    await user.click(within(dialog).getByRole('button', { name: 'Close' }));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('never saves a comment edit over a change made elsewhere', async () => {
    const user = userEvent.setup();
    const { api, task } = withTask();
    const comment = api.modules.addComment(task, 'Original');
    renderApp(`/tasks/${task.id}`);
    await user.click(
      await screen.findByRole('button', { name: /^Edit comment from/ }),
    );
    await user.clear(screen.getByLabelText('Edit comment'));
    await user.type(screen.getByLabelText('Edit comment'), 'My draft');
    comment.text = 'Theirs';
    api.modules.touch(comment);

    const save = () =>
      user.click(screen.getByRole('button', { name: 'Save comment' }));
    await save();
    // The newer text is shown beside the draft, and saving again is still refused.
    expect(await screen.findByText('Theirs')).toBeInTheDocument();
    await save();
    await waitFor(() =>
      expect(api.matching('PUT', /comments/)).toHaveLength(2),
    );
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'changed elsewhere',
    );
    expect(comment.text).toBe('Theirs');
    expect(screen.getByLabelText('Edit comment')).toHaveValue('My draft');
    await expectNoAccessibilityViolations();

    // Starting again from the newer text can save.
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    await user.click(
      screen.getByRole('button', { name: /^Edit comment from/ }),
    );
    expect(screen.getByLabelText('Edit comment')).toHaveValue('Theirs');
    await save();
    await waitFor(() =>
      expect(screen.queryByLabelText('Edit comment')).not.toBeInTheDocument(),
    );
  });

  it('keeps comment drafts while the activity tabs change', async () => {
    const user = userEvent.setup();
    const { api, task } = withTask();
    api.modules.addComment(task, 'Original');
    renderApp(`/tasks/${task.id}`);
    await user.click(
      await screen.findByRole('button', { name: /^Edit comment from/ }),
    );
    await user.type(screen.getByLabelText('Edit comment'), ' and more');
    await user.type(screen.getByLabelText('Add a comment'), 'Half written');

    await user.click(screen.getByRole('tab', { name: 'Activity' }));
    await user.click(screen.getByRole('tab', { name: 'Comments' }));

    expect(screen.getByLabelText('Add a comment')).toHaveValue('Half written');
    expect(await screen.findByLabelText('Edit comment')).toHaveValue(
      'Original and more',
    );
    // A restored edit does not take the focus from the tab.
    expect(screen.getByRole('tab', { name: 'Comments' })).toHaveFocus();
  });

  it('keeps the page and the draft when reading a moved task again fails', async () => {
    const user = userEvent.setup();
    const { api, task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Map URLs');
    await user.type(screen.getByLabelText('Add a comment'), 'Half written');
    api.once('GET', new RegExp(`/tasks/${task.id}$`), down);

    await press(user, 'Next: In progress');

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'The latest changes could not be loaded.',
    );
    expect(screen.getByLabelText('Add a comment')).toHaveValue('Half written');
    await user.click(screen.getByRole('button', { name: 'Try again' }));
    await waitFor(() =>
      expect(screen.queryByRole('alert')).not.toBeInTheDocument(),
    );
    expect(
      within(moves()).getByRole('button', { name: 'Next: Done' }),
    ).toBeInTheDocument();
  });

  it('explains a conflict when editing and loads the latest version', async () => {
    const user = userEvent.setup();
    const { api, task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Map URLs');
    await user.click(screen.getByRole('button', { name: 'Edit' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    task.title = 'Theirs';
    api.modules.touch(task);

    await user.click(
      within(dialog).getByRole('button', { name: 'Save changes' }),
    );

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'This task was changed elsewhere.',
    );
    await heading('Theirs');
    await user.click(
      within(dialog).getByRole('button', { name: 'Load the latest version' }),
    );
    await waitFor(() =>
      expect(within(dialog).getByLabelText(/^Title/)).toHaveValue('Theirs'),
    );
  });

  it('deletes after confirmation and returns with a message', async () => {
    const user = userEvent.setup();
    const { api, project, task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Map URLs');

    await user.click(screen.getByRole('button', { name: 'Delete' }));
    const dialog = screen.getByRole('dialog', { name: 'Delete this task?' });
    expect(
      within(dialog).getByRole('button', { name: 'Cancel' }),
    ).toHaveFocus();
    await user.click(
      within(dialog).getByRole('button', { name: 'Delete task' }),
    );

    expect(await screen.findByText('WEB-1 deleted.')).toBeInTheDocument();
    expect(location()).toBe(`/projects/${project.id}?tab=tasks`);
    expect(api.modules.tasks).toHaveLength(0);
  });

  it.each(['a task that does not exist', 'another account’s task'])(
    'shows the same not-found page for %s',
    async (which) => {
      const api = setUp();
      const theirs = api.modules.addTask(otherAccount.id, { title: 'Secret' });
      renderApp(
        `/tasks/${which.startsWith('another') ? theirs.id : 'does-not-exist'}`,
      );

      await heading('Task not found');
      expect(screen.queryByText('Secret')).not.toBeInTheDocument();
      await expectNoAccessibilityViolations();
    },
  );
});
