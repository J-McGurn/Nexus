import { spawnSync } from 'node:child_process';
import path from 'node:path';

/**
 * Applies the migrations to the isolated end-to-end database, with the EF Core tool from the repository's tool
 * manifest. The connection string reaches the tool as an environment variable, and is never put on a command line.
 * The application itself never migrates a database at startup.
 */
export default function globalSetup() {
  const repositoryRoot = path.resolve(
    import.meta.dirname,
    '..',
    '..',
    '..',
    '..',
  );
  const options = {
    cwd: repositoryRoot,
    stdio: 'inherit',
    env: {
      ...process.env,
      ConnectionStrings__Nexus: process.env.NEXUS_E2E_CONNECTION,
    },
  } as const;

  const restore = spawnSync('dotnet', ['tool', 'restore'], options);
  const update = spawnSync(
    'dotnet',
    [
      'ef',
      'database',
      'update',
      '--project',
      'src/backend/Nexus.Infrastructure',
      '--startup-project',
      'src/backend/Nexus.Api',
    ],
    options,
  );
  if (restore.status !== 0 || update.status !== 0) {
    throw new Error(
      'The migrations could not be applied to the end-to-end database.',
    );
  }
}
