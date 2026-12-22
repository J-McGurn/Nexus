import { lazy, Suspense } from 'react';
import { Route, Routes } from 'react-router';
import { AuthLayout } from '../features/auth/AuthLayout';
import { AuthProvider } from '../features/auth/AuthProvider';
import { RegisterPage } from '../features/auth/RegisterPage';
import { RequireAuth } from '../features/auth/RequireAuth';
import { SignInPage } from '../features/auth/SignInPage';
// Held for as long as the page is, and saves before signing out, so it is not part of the page loaded on demand.
import '../features/notes/sessionStore';
import { AccountAppearanceProvider } from '../features/preferences/AccountAppearanceProvider';
import { ProjectDetailPage } from '../features/projects/ProjectDetailPage';
import { ProjectsPage } from '../features/projects/ProjectsPage';
import { TaskPage } from '../features/tasks/TaskPage';
import { TasksPage } from '../features/tasks/TasksPage';
import { LoadingState } from '../shared/ui/LoadingState';
import { HomePage } from '../pages/HomePage';
import { NotFoundPage } from '../pages/NotFoundPage';
import { AppShell } from './AppShell';
import { FocusOnNavigation } from './FocusOnNavigation';

// The editor is by far the largest part of the application, so it is loaded when Notes is first opened.
const NotesPage = lazy(async () => ({
  default: (await import('../features/notes/NotesPage')).NotesPage,
}));

export function App() {
  return (
    <AuthProvider>
      <AccountAppearanceProvider>
        <Routes>
          <Route element={<AuthLayout />}>
            <Route path="sign-in" element={<SignInPage />} />
            <Route path="register" element={<RegisterPage />} />
          </Route>
          <Route element={<RequireAuth />}>
            <Route element={<AppShell />}>
              <Route index element={<HomePage />} />
              <Route path="tasks" element={<TasksPage />} />
              <Route path="tasks/:taskId" element={<TaskPage />} />
              <Route
                path="notes/:noteId?"
                element={
                  <Suspense fallback={<LoadingState label="Loading notes…" />}>
                    <NotesPage />
                  </Suspense>
                }
              />
              <Route path="projects" element={<ProjectsPage />} />
              <Route
                path="projects/:projectId"
                element={<ProjectDetailPage />}
              />
              <Route path="*" element={<NotFoundPage />} />
            </Route>
          </Route>
        </Routes>
        <FocusOnNavigation />
      </AccountAppearanceProvider>
    </AuthProvider>
  );
}
