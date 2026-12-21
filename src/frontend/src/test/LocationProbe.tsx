import { useLocation } from 'react-router';

/** Shows where the router is, so that tests can check redirects. */
export function LocationProbe() {
  const { pathname, search } = useLocation();
  return (
    <div data-testid="location" hidden>
      {pathname}
      {search}
    </div>
  );
}
