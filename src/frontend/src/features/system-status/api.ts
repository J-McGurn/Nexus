import { getJson } from '../../shared/api/http';

/** Response of `GET /api/v1/health`. */
export interface HealthReport {
  status: string;
  checks: Record<string, string>;
}

export function parseHealthReport(body: unknown): HealthReport {
  if (typeof body !== 'object' || body === null) {
    throw new Error('The health report is not an object.');
  }
  const { status, checks } = body as { status?: unknown; checks?: unknown };
  if (
    typeof status !== 'string' ||
    typeof checks !== 'object' ||
    checks === null
  ) {
    throw new Error('The health report is missing its status or checks.');
  }

  const parsedChecks: Record<string, string> = {};
  for (const [name, value] of Object.entries(checks)) {
    if (typeof value !== 'string') {
      throw new Error(`The health check "${name}" is not a string.`);
    }
    parsedChecks[name] = value;
  }
  return { status, checks: parsedChecks };
}

export function fetchHealth(signal?: AbortSignal): Promise<HealthReport> {
  return getJson('/api/v1/health', parseHealthReport, signal);
}
