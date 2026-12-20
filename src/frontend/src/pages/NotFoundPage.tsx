import { Link } from 'react-router';

export function NotFoundPage() {
  return (
    <>
      <title>Page not found · NEXUS</title>
      <h1>Page not found</h1>
      <p>The page you asked for does not exist.</p>
      <p>
        <Link to="/">Go to the home page</Link>
      </p>
    </>
  );
}
