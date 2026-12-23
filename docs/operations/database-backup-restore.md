# Database backup and restore

Backups of the development database are created with `pg_dump`, and verified with `pg_restore`. Both tools run inside the PostgreSQL container, so no PostgreSQL client tools are installed on the host. The client version always matches the server, because both come from the same image.

Backups are manual. Scheduled or automated backups are not implemented.

Note attachments are stored in the database, so a backup includes them, and grows with them.

Where Google Calendar is connected, a backup also holds the mirrored events, any changes not yet sent to Google and the Google token in encrypted form. The key that decrypts the token is configuration and not in the backup: keep it apart from the backups. A restore without it keeps the events, and Google has to be connected again. See [Google Calendar setup](google-calendar-setup.md).

## Where backups are stored

Backups are written to the `backups/` folder in the repository root. The folder is git-ignored. The container sees it as `/backups`.

Backup files contain database contents, which may include personal data. Do not commit them, share them or store them in a synced folder.

## Prerequisites

- The database is running and healthy. See [Local database](local-database.md).
- Windows PowerShell 5.1 or PowerShell 7. The commands below set the execution policy for the single process only; no system setting changes.

## Create a backup

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\db\backup.ps1
```

The script:

1. Checks that Docker and the `postgres` service are running and accepting connections.
2. Runs `pg_dump` in custom format into `backups/nexus-<yyyyMMdd-HHmmss>.dump`.
3. Checks that the file exists, is not empty, and can be read with `pg_restore --list`.

It exits with code 0 on success. On any failure it prints the reason, removes the incomplete file it created, and exits with code 1. It never overwrites an existing backup file.

Use `-FileName <name>.dump` to choose a different name.

## Verify a backup

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\db\restore.ps1 -BackupFile nexus-20261220-143000.dump
```

The script:

1. Creates a scratch database named `nexus_restore_check`, dropping any earlier database of that name.
2. Restores the backup into it with `pg_restore --exit-on-error`.
3. Compares the exact row count of every user table in the scratch database with the development database. A missing table, an extra table or any difference in row count fails the verification, and the differences are listed.
4. Drops the scratch database. Use `-KeepScratch` to keep it for inspection, and `-ScratchDatabase nexus_restore_<name>` to choose another name.

It exits with code 0 when the restore and verification succeed, and with code 1 on any failure.

### What the restore script never does

- It never writes to the development database or the `nexus_test` database. The development database is only read, to count the rows of each table.
- It refuses any scratch database name that does not start with `nexus_restore_`, and any name that matches the development, test or system databases.
- It only accepts files from the `backups/` folder.

The scripts do not restore over the development database.

## Verification depth

The verification compares row counts per table. It does not compare column values, indexes, constraints or sequences. It assumes nothing else writes to the development database while it runs, because the comparison is made against the live database.

While the database contains no tables, a successful run shows that the backup can be created, read and restored, and the script says so, but the comparison itself is empty.

## Scripts

| File | Purpose |
|---|---|
| `scripts/db/backup.ps1` | Create and check a backup |
| `scripts/db/restore.ps1` | Restore a backup into a scratch database and verify it |
| `scripts/db/common.ps1` | Shared helpers: Docker checks, command execution and exit-code handling |
