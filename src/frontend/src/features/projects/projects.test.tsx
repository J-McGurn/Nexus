import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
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
      status: 'completed',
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

  it('shows the project, its status, progress and tasks', async () => {
    const { api, project } = withProject();
    api.modules.addTask(me, { title: 'Measure', projectId: project.id });
    api.modules.addTask(me, { title: 'Elsewhere' });
    renderApp(`/projects/${project.id}`);

    await heading('Kitchen');
    expect(screen.getByText('Active')).toBeInTheDocument();
    expect(screen.getByText('New tiles')).toBeInTheDocument();
    const tasks = await screen.findByRole('list', { name: 'Tasks' });
    expect(within(tasks).getAllByRole('listitem')).toHaveLength(1);
    expect(within(tasks).queryByRole('link', { name: 'Kitchen' })).toBeNull();
    expect(document.title).toBe('Kitchen · NEXUS');
    await expectNoAccessibilityViolations();
  });

  it('edits the project and keeps the version up to date', async () => {
    const user = userEvent.setup();
    const { api, project } = withProject();
    renderApp(`/projects/${project.id}`);
    await heading('Kitchen');

    await user.click(screen.getByRole('button', { name: 'Edit' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit project' });
    const name = within(dialog).getByLabelText(/^Name/);
    expect(name).toHaveValue('Kitchen');
    await user.clear(name);
    await user.type(name, 'New kitchen');
    await user.click(
      within(dialog).getByRole('button', { name: 'Save changes' }),
    );

    await heading('New kitchen');
    expect(screen.getByText('Project saved.')).toBeInTheDocument();
    expect(api.matching('PUT', /\/projects\//)).toHaveLength(1);
  });

  it('explains a conflict and only replaces the typed text when asked', async () => {
    const user = userEvent.setup();
    const { api, project } = withProject();
    renderApp(`/projects/${project.id}`);
    await heading('Kitchen');
    await user.click(screen.getByRole('button', { name: 'Edit' }));
    const dialog = screen.getByRole('dialog', { name: 'Edit project' });
    const name = within(dialog).getByLabelText(/^Name/);
    await user.clear(name);
    await user.type(name, 'Mine');
    // Saved somewhere else while the dialog is open.
    project.name = 'Theirs';
    api.modules.touch(project);

    await user.click(
      within(dialog).getByRole('button', { name: 'Save changes' }),
    );

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'This project was changed elsewhere.',
    );
    expect(name).toHaveValue('Mine');
    await expectNoAccessibilityViolations();

    await user.click(
      within(dialog).getByRole('button', { name: 'Load the latest version' }),
    );
    await waitFor(() => expect(name).toHaveValue('Theirs'));
    await user.clear(name);
    await user.type(name, 'Agreed');
    await user.click(
      within(dialog).getByRole('button', { name: 'Save changes' }),
    );
    await heading('Agreed');
  });

  it('archives and unarchives, announcing each and keeping the focus', async () => {
    const user = userEvent.setup();
    const { project } = withProject();
    renderApp(`/projects/${project.id}`);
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
    expect(await screen.findByText('Active')).toBeInTheDocument();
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
      renderApp(`/projects/${project.id}`);
      await heading('Kitchen');

      await user.click(screen.getByRole('button', { name: 'Delete' }));
      const dialog = screen.getByRole('dialog', {
        name: 'Delete this project?',
      });
      expect(await within(dialog).findByText(text)).toBeInTheDocument();
      await expectNoAccessibilityViolations();
      await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));

      expect(api.matching('DELETE', /./)).toHaveLength(0);
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    },
  );

  it('deletes, returns to the list with a message and keeps the tasks', async () => {
    const user = userEvent.setup();
    const { api, project } = withProject();
    api.modules.addTask(me, { title: 'Survivor', projectId: project.id });
    renderApp(`/projects/${project.id}`);
    await heading('Kitchen');

    await user.click(screen.getByRole('button', { name: 'Delete' }));
    await user.click(screen.getByRole('button', { name: 'Delete project' }));

    expect(await screen.findByText('Project deleted.')).toBeInTheDocument();
    expect(location()).toBe('/projects');
    expect(api.modules.tasks).toMatchObject([
      { title: 'Survivor', projectId: null },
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
    renderApp(`/projects/${project.id}`);
    await heading('Kitchen');

    await user.click(screen.getByRole('button', { name: 'Delete' }));
    await user.click(screen.getByRole('button', { name: 'Delete project' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Try again.');
    await user.click(screen.getByRole('button', { name: 'Delete project' }));
    expect(await screen.findByText('Project deleted.')).toBeInTheDocument();
  });

  it('adds a task with this project chosen and updates the progress', async () => {
    const user = userEvent.setup();
    const { api, project } = withProject();
    renderApp(`/projects/${project.id}`);
    await heading('Kitchen');
    expect(
      await screen.findByText('This project has no tasks yet'),
    ).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Add task' }));
    const dialog = screen.getByRole('dialog', { name: 'New task' });
    expect(within(dialog).getByLabelText('Project')).toHaveValue(project.id);
    await user.type(within(dialog).getByLabelText(/^Title/), 'Order tiles');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create task' }),
    );

    expect(await screen.findByText('Task added.')).toBeInTheDocument();
    expect(
      await screen.findByText('0 of 1 task completed (0%)'),
    ).toBeInTheDocument();

    await user.click(
      screen.getByRole('checkbox', { name: 'Mark Order tiles as completed' }),
    );
    expect(
      await screen.findByText('1 of 1 task completed (100%)'),
    ).toBeInTheDocument();
    expect(
      await screen.findByText('This project has no open tasks'),
    ).toBeInTheDocument();
    expect(api.modules.tasks[0]!.projectId).toBe(project.id);

    await user.selectOptions(screen.getByLabelText('Show'), 'completed');
    expect(location()).toBe(`/projects/${project.id}?status=completed`);
    expect(
      await screen.findByRole('list', { name: 'Tasks' }),
    ).toHaveTextContent('Order tiles');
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
      expect(
        screen.getByRole('link', { name: 'Back to projects' }),
      ).toHaveAttribute('href', '/projects');
      await expectNoAccessibilityViolations();
    },
  );

  it('shows a failure with a way to try again', async () => {
    const user = userEvent.setup();
    const { api, project } = withProject();
    api.once('GET', /\/projects\/0/, down);
    renderApp(`/projects/${project.id}`);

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
