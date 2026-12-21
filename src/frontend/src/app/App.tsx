import { Route, Routes } from 'react-router';
import { AppearanceProvider } from '../shared/appearance/AppearanceProvider';
import { HomePage } from '../pages/HomePage';
import { NotFoundPage } from '../pages/NotFoundPage';
import { AppShell } from './AppShell';

export function App() {
  return (
    <AppearanceProvider>
      <Routes>
        <Route element={<AppShell />}>
          <Route index element={<HomePage />} />
          <Route path="*" element={<NotFoundPage />} />
        </Route>
      </Routes>
    </AppearanceProvider>
  );
}
