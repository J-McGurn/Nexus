export function jsonResponse(
  body: unknown,
  init: ResponseInit = {},
  contentType = 'application/json',
): Response {
  return new Response(JSON.stringify(body), {
    ...init,
    headers: { 'Content-Type': contentType, ...init.headers },
  });
}

export const healthyReport = {
  status: 'Healthy',
  checks: { database: 'Healthy' },
};

export const unavailableProblem = {
  type: 'https://tools.ietf.org/html/rfc9110#section-15.6.4',
  title: 'Service unavailable',
  status: 503,
  detail: 'A required dependency, such as the database, is not reachable.',
};
