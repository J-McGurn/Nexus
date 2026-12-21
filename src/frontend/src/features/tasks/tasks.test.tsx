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
const list = () => screen.findByRole('list', { name: 'Tasks' });
const titles = async () =>
  within(await list())
    .getAllByRole('checkbox')
    .map((box) =>
      box.getAttribute('aria-label')!.replace(/^Mark | as completed$/g, ''),
    );
const box = (title: string) =>
  screen.getByRole('checkbox', { name: `Mark ${title} as completed` });
const down = () => {
  throw new TypeError('Failed to fetch');
};
const daysFromToday = (days: number) => {
  const date = new Date();
  date.setDate(date.getDate() + days);
  return localToday(date);
};

describe('the tasks page', () => {
  it('shows loading, then an empty state that offers to create the first task', async () => {
    const api = setUp();
    const release = api.holdOnce('GET', /\/tasks\?/);
    renderApp('/tasks');

    expect(await screen.findByText('Loading tasks…')).toBeInTheDocument();
    await expectNoAccessibilityViolations();
    release();

    expect(
      await screen.findByText('You have no tasks yet'),
    ).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: 'New task' })).toHaveLength(2);
    expect(screen.getByText('0 tasks')).toBeInTheDocument();
    expect(document.title).toBe('Tasks · NEXUS');
    await expectNoAccessibilityViolations();
  });

  it('asks for open tasks by due date, and says when there are only finished ones', async () => {
    const api = setUp();
    api.modules.addTask(me, { title: 'Done', status: 'completed' });
    renderApp('/tasks');

    expect(
      await screen.findByText('You have no open tasks'),
    ).toBeInTheDocument();
    expect(
      api.matching('GET', /status=open.*sort=dueDate&direction=asc/),
    ).toHaveLength(1);
  });

  it('shows each task with its priority, due date in words and project', async () => {
    const api = setUp();
    const project = api.modules.addProject(me, { name: 'Kitchen' });
    api.modules.addTask(me, {
      title: 'Late',
      dueDate: daysFromToday(-1),
      priority: 'high',
      projectId: project.id,
    });
    api.modules.addTask(me, { title: 'Now', dueDate: daysFromToday(0) });
    api.modules.addTask(me, { title: 'Undated' });
    api.modules.addTask(otherAccount.id, { title: 'Not mine' });
    renderApp('/tasks');

    expect(await titles()).toEqual(['Late', 'Now', 'Undated']);
    const [late, now, undated] = within(await list()).getAllByRole('listitem');
    expect(late).toHaveTextContent('High priority');
    expect(late).toHaveTextContent('Overdue');
    expect(
      within(late!).getByRole('link', { name: 'Kitchen' }),
    ).toHaveAttribute('href', `/projects/${project.id}`);
    expect(now).toHaveTextContent('Due today');
    expect(undated).not.toHaveTextContent('priority');
    expect(undated).not.toHaveTextContent('Due');
    expect(screen.getByText('3 tasks')).toBeInTheDocument();
    await expectNoAccessibilityViolations();
  });

  it('puts every control in the address and the request, going back to page 1', async () => {
    const user = userEvent.setup();
    const api = setUp();
    const project = api.modules.addProject(me, { name: 'Kitchen' });
    renderApp('/tasks?page=4');
    await screen.findByRole('option', { name: 'Kitchen' });

    const choose = (label: string, value: string) =>
      user.selectOptions(screen.getByLabelText(label), value);
    const lastList = () => api.matching('GET', /\/tasks\?status/).at(-1)!.path;
    await choose('Status', 'all');
    expect(location()).toBe('/tasks?status=all');
    await choose('Project', project.id);
    await choose('Priority', 'high');
    await choose('Due', 'overdue');
    await choose('Sort by', 'priority');
    expect(screen.getByLabelText('Direction')).toHaveValue('desc');
    await choose('Direction', 'asc');
    await user.type(screen.getByRole('searchbox'), 'tile{Enter}');

    expect(location()).toBe(
      `/tasks?status=all&projectId=${project.id}&priority=high&due=overdue&sort=priority&direction=asc&q=tile`,
    );
    await waitFor(() =>
      expect(lastList()).toBe(
        `/api/v1/tasks?status=all&projectId=${project.id}&priority=high&due=overdue&today=${localToday()}&q=tile&sort=priority&direction=asc`,
      ),
    );
    expect(
      await screen.findByText('No tasks match these filters'),
    ).toBeInTheDocument();
    await expectNoAccessibilityViolations();

    await user.click(screen.getByRole('button', { name: 'Reset filters' }));
    expect(location()).toBe('/tasks');
    expect(screen.getByRole('searchbox')).toHaveValue('');
    expect(screen.queryByRole('button', { name: 'Reset filters' })).toBeNull();
  });

  it('restores the filters from the address and ignores nonsense', async () => {
    const api = setUp();
    renderApp(
      '/tasks?status=completed&priority=urgent&projectId=abc&due=none&sort=title',
    );

    await screen.findByText('No tasks match these filters');
    expect(screen.getByLabelText('Status')).toHaveValue('completed');
    expect(screen.getByLabelText('Priority')).toHaveValue('any');
    expect(screen.getByLabelText('Project')).toHaveValue('');
    expect(screen.getByLabelText('Due')).toHaveValue('none');
    expect(screen.getByLabelText('Sort by')).toHaveValue('title');
    expect(api.matching('GET', /projectId|priority|today/)).toHaveLength(0);
  });

  it('names a chosen project that is beyond the first 200, and says the list is cut short', async () => {
    const api = setUp();
    for (let i = 0; i < 200; i += 1) {
      api.modules.addProject(me, { name: `A ${String(i).padStart(3, '0')}` });
    }
    const last = api.modules.addProject(me, { name: 'Zulu' });
    renderApp(`/tasks?projectId=${last.id}`);

    expect(
      await screen.findByRole('option', { name: 'Zulu' }),
    ).toBeInTheDocument();
    expect(screen.getByLabelText('Project')).toHaveValue(last.id);
    expect(screen.getByLabelText('Project')).toHaveAccessibleDescription(
      'Only the first 200 projects, by name, are listed.',
    );
  });

  it('completes a task from the keyboard, announces it and moves focus to the next one', async () => {
    const user = userEvent.setup();
    const api = setUp();
    api.modules.addTask(me, { title: 'First', dueDate: '2030-01-01' });
    api.modules.addTask(me, { title: 'Second', dueDate: '2030-01-02' });
    renderApp('/tasks');
    await list();

    box('First').focus();
    await user.keyboard(' ');

    expect(await screen.findByText('Task completed.')).toBeInTheDocument();
    await waitFor(async () => expect(await titles()).toEqual(['Second']));
    expect(box('Second')).toHaveFocus();
    expect(api.matching('POST', /\/complete$/)).toHaveLength(1);
    expect(screen.getByText('1 task')).toBeInTheDocument();

    await user.keyboard(' ');
    expect(
      await screen.findByText('You have no open tasks'),
    ).toBeInTheDocument();
  });

  it('keeps focus on a row when two tasks are completed in quick succession', async () => {
    const user = userEvent.setup();
    const api = setUp();
    api.modules.addTask(me, { title: 'One', dueDate: '2030-01-01' });
    api.modules.addTask(me, { title: 'Two', dueDate: '2030-01-02' });
    api.modules.addTask(me, { title: 'Three', dueDate: '2030-01-03' });
    renderApp('/tasks');
    await list();
    const release = api.holdOnce('POST', /\/complete$/);

    await user.click(box('One'));
    await user.click(box('Two'));
    await waitFor(async () => expect(await titles()).toEqual(['One', 'Three']));
    release();

    await waitFor(async () => expect(await titles()).toEqual(['Three']));
    expect(document.body).not.toHaveFocus();
  });

  it('reopens a completed task where completed ones are shown', async () => {
    const user = userEvent.setup();
    const api = setUp();
    api.modules.addTask(me, { title: 'Done', status: 'completed' });
    renderApp('/tasks?status=all');
    await list();
    expect(box('Done')).toBeChecked();
    expect(within(await list()).getByText('Completed')).toBeInTheDocument();

    await user.click(box('Done'));

    expect(await screen.findByText('Task reopened.')).toBeInTheDocument();
    await waitFor(() => expect(box('Done')).not.toBeChecked());
    expect(api.modules.tasks[0]!.status).toBe('open');
  });

  it('ignores a second press while pending, and reverts with an alert when it fails', async () => {
    const user = userEvent.setup();
    const api = setUp();
    api.modules.addTask(me, { title: 'Stubborn' });
    renderApp('/tasks');
    await list();
    let fail = () => {};
    api.once(
      'POST',
      /\/complete$/,
      () =>
        new Promise<Response>((_, reject) => {
          fail = () => reject(new TypeError('Failed to fetch'));
        }),
    );

    await user.click(box('Stubborn'));
    expect(box('Stubborn')).toBeChecked();
    expect(box('Stubborn')).toHaveAttribute('aria-disabled', 'true');
    await user.click(box('Stubborn'));
    expect(api.matching('POST', /complete|reopen/)).toHaveLength(1);
    fail();

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'The task could not be updated.',
    );
    expect(box('Stubborn')).not.toBeChecked();
    expect(box('Stubborn')).toHaveAttribute('aria-disabled', 'false');
  });

  it('pages, keeping the paging control in place while the next page loads', async () => {
    const user = userEvent.setup();
    const api = setUp();
    for (let i = 0; i < 55; i += 1) {
      api.modules.addTask(me, { title: `T ${i}` });
    }
    renderApp('/tasks?sort=created&direction=asc');
    await list();
    const next = screen.getByRole('button', { name: 'Next' });
    const release = api.holdOnce('GET', /page=2/);

    await user.click(next);

    expect(screen.getByText('Loading tasks…')).toBeInTheDocument();
    expect(next).toHaveFocus();
    release();
    await waitFor(async () => expect(await titles()).toHaveLength(5));
    expect(location()).toBe('/tasks?sort=created&direction=asc&page=2');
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
    await expectNoAccessibilityViolations();
    await user.click(screen.getByRole('button', { name: 'Try again' }));

    expect(await titles()).toEqual(['Back']);
  });

  it('creates a task with every field', async () => {
    const user = userEvent.setup();
    const api = setUp();
    const project = api.modules.addProject(me, { name: 'Kitchen' });
    api.modules.addProject(me, { name: 'Shelved', status: 'archived' });
    renderApp('/tasks');
    await screen.findByText('You have no tasks yet');
    await user.click(screen.getAllByRole('button', { name: 'New task' })[0]!);
    const dialog = screen.getByRole('dialog', { name: 'New task' });
    await within(dialog).findByRole('option', { name: 'Kitchen' });
    // Only active projects are offered to a new task.
    expect(
      within(dialog).queryByRole('option', { name: /Shelved/ }),
    ).toBeNull();
    await expectNoAccessibilityViolations();

    await user.type(within(dialog).getByLabelText(/^Title/), 'Order tiles');
    await user.selectOptions(
      within(dialog).getByLabelText('Project'),
      project.id,
    );
    await user.selectOptions(within(dialog).getByLabelText('Priority'), 'high');
    await user.type(within(dialog).getByLabelText('Due date'), '2030-05-04');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create task' }),
    );

    expect(await screen.findByText('Task created.')).toBeInTheDocument();
    expect(await titles()).toEqual(['Order tiles']);
    expect(api.matching('POST', /\/tasks$/)[0]!.body).toEqual({
      title: 'Order tiles',
      description: null,
      projectId: project.id,
      priority: 'high',
      dueDate: '2030-05-04',
    });
  });

  it('clears the due date, requires a title and shows a project problem on its field', async () => {
    const user = userEvent.setup();
    const api = setUp();
    renderApp('/tasks');
    await screen.findByText('You have no tasks yet');
    await user.click(screen.getAllByRole('button', { name: 'New task' })[0]!);
    const dialog = screen.getByRole('dialog', { name: 'New task' });

    await user.click(
      within(dialog).getByRole('button', { name: 'Create task' }),
    );
    const title = within(dialog).getByLabelText(/^Title/);
    expect(title).toHaveAccessibleDescription('Enter a title.');
    await waitFor(() => expect(title).toHaveFocus());
    expect(api.matching('POST', /./)).toHaveLength(0);

    await user.type(within(dialog).getByLabelText('Due date'), '2030-05-04');
    await user.click(
      within(dialog).getByRole('button', { name: 'Clear date' }),
    );
    expect(within(dialog).getByLabelText('Due date')).toHaveValue('');
    expect(within(dialog).getByLabelText('Due date')).toHaveFocus();

    await user.type(title, 'x');
    api.once('POST', /\/tasks$/, () =>
      jsonResponse(
        { errors: { projectId: ['Choose one of your projects.'] } },
        { status: 400 },
        'application/problem+json',
      ),
    );
    await user.click(
      within(dialog).getByRole('button', { name: 'Create task' }),
    );
    await waitFor(() =>
      expect(
        within(dialog).getByLabelText('Project'),
      ).toHaveAccessibleDescription('Choose one of your projects.'),
    );
    await expectNoAccessibilityViolations();
  });

  it('keeps the form usable when the projects cannot be loaded', async () => {
    const user = userEvent.setup();
    const api = setUp();
    api.modules.addProject(me, { name: 'Kitchen' });
    renderApp('/tasks');
    await screen.findByText('You have no tasks yet');
    api.once('GET', /\/projects\?/, down);

    await user.click(screen.getAllByRole('button', { name: 'New task' })[0]!);
    const dialog = screen.getByRole('dialog', { name: 'New task' });
    await user.click(
      await within(dialog).findByRole('button', {
        name: 'Try loading projects again',
      }),
    );

    expect(
      await within(dialog).findByRole('option', { name: 'Kitchen' }),
    ).toBeInTheDocument();
  });
});

describe('a task’s page', () => {
  function withTask() {
    const api = setUp();
    const project = api.modules.addProject(me, {
      name: 'Shelved',
      status: 'archived',
    });
    const task = api.modules.addTask(me, {
      title: 'Order tiles',
      description: 'Line one\nLine two',
      projectId: project.id,
      priority: 'medium',
      dueDate: '2030-05-04',
    });
    return { api, project, task };
  }

  const heading = (name: string) =>
    screen.findByRole('heading', { level: 1, name });

  it('shows the task, and completes and reopens it', async () => {
    const user = userEvent.setup();
    const { project, task } = withTask();
    renderApp(`/tasks/${task.id}`);

    await heading('Order tiles');
    expect(screen.getByText('Open')).toBeInTheDocument();
    expect(screen.getByText('Medium')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Shelved' })).toHaveAttribute(
      'href',
      `/projects/${project.id}`,
    );
    expect(document.title).toBe('Order tiles · NEXUS');
    await expectNoAccessibilityViolations();

    await user.click(screen.getByRole('button', { name: 'Complete' }));
    expect(await screen.findByText('Task completed.')).toBeInTheDocument();
    await user.click(await screen.findByRole('button', { name: 'Reopen' }));
    expect(await screen.findByText('Task reopened.')).toBeInTheDocument();
  });

  it('keeps an archived current project when the task is edited', async () => {
    const user = userEvent.setup();
    const { api, project, task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Order tiles');

    await user.click(screen.getByRole('button', { name: 'Edit' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit task' });
    expect(
      await within(dialog).findByRole('option', {
        name: 'Shelved (archived)',
      }),
    ).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Project')).toHaveValue(project.id);
    const title = within(dialog).getByLabelText(/^Title/);
    await user.clear(title);
    await user.type(title, 'Order more tiles');
    await user.click(
      within(dialog).getByRole('button', { name: 'Save changes' }),
    );

    await heading('Order more tiles');
    expect(screen.getByText('Task saved.')).toBeInTheDocument();
    expect(api.matching('PUT', /\/tasks\//)[0]!.body).toMatchObject({
      projectId: project.id,
      priority: 'medium',
      dueDate: '2030-05-04',
    });
  });

  it('explains a conflict and loads the latest version when asked', async () => {
    const user = userEvent.setup();
    const { api, task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Order tiles');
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
    expect(within(dialog).getByLabelText(/^Title/)).toHaveValue('Order tiles');
    // The page behind already shows the record as it is now, even if the dialog is cancelled.
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Theirs' }),
    ).toBeInTheDocument();
    await user.click(
      within(dialog).getByRole('button', { name: 'Load the latest version' }),
    );
    await waitFor(() =>
      expect(within(dialog).getByLabelText(/^Title/)).toHaveValue('Theirs'),
    );
    await user.click(
      within(dialog).getByRole('button', { name: 'Save changes' }),
    );
    await heading('Theirs');
  });

  it('deletes after confirmation and returns to the list with a message', async () => {
    const user = userEvent.setup();
    const { api, task } = withTask();
    renderApp(`/tasks/${task.id}`);
    await heading('Order tiles');

    await user.click(screen.getByRole('button', { name: 'Delete' }));
    const dialog = screen.getByRole('dialog', { name: 'Delete this task?' });
    expect(
      within(dialog).getByRole('button', { name: 'Cancel' }),
    ).toHaveFocus();
    await expectNoAccessibilityViolations();
    api.once('DELETE', /./, down);
    await user.click(
      within(dialog).getByRole('button', { name: 'Delete task' }),
    );
    expect(await within(dialog).findByRole('alert')).toBeInTheDocument();
    await user.click(
      within(dialog).getByRole('button', { name: 'Delete task' }),
    );

    expect(await screen.findByText('Task deleted.')).toBeInTheDocument();
    expect(location()).toBe('/tasks');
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
