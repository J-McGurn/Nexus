<#
.SYNOPSIS
    Verifies a backup by restoring it into a separate scratch database.

.DESCRIPTION
    Restores a backup from the git-ignored backups folder into a scratch database using pg_restore inside
    the PostgreSQL container, then compares the exact row count of every user table with the development
    database. Missing tables, extra tables and differing row counts all fail the verification.

    This script never writes to the development or test database. The scratch database name must start with
    "nexus_restore_" and must not match the development database, the test database or a system database.
    The development database is only read (a count(*) on each user table). The comparison assumes nothing
    else writes to the development database while the script runs.

    Exits with code 0 when the restore and verification succeed and 1 on any failure.

.PARAMETER BackupFile
    Backup file name (for example nexus-20261220-143000.dump) or a path to a file inside the backups folder.

.PARAMETER ScratchDatabase
    Name of the scratch database. Defaults to nexus_restore_check. An existing database with this name is dropped first.

.PARAMETER KeepScratch
    Keeps the scratch database after verification so it can be inspected. It is dropped by default.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\db\restore.ps1 -BackupFile nexus-20261220-143000.dump
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$BackupFile,

    [ValidatePattern('^nexus_restore_[a-z0-9_]+$')]
    [string]$ScratchDatabase = 'nexus_restore_check',

    [switch]$KeepScratch
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'common.ps1')

# Returns the backup file name after checking it exists inside the backups folder.
function Resolve-BackupFileName {
    param([Parameter(Mandatory = $true)][string]$Value)

    if (Test-Path -LiteralPath $Value) {
        $candidate = $Value
    }
    else {
        $candidate = Join-Path $script:BackupDirectory $Value
    }
    if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) {
        throw ('Backup file not found: {0}' -f $Value)
    }

    $fullPath = (Resolve-Path -LiteralPath $candidate).Path
    $backupsFolder = (Resolve-Path -LiteralPath $script:BackupDirectory).Path
    if ([System.IO.Path]::GetDirectoryName($fullPath) -ine $backupsFolder) {
        throw ('The backup file must be inside the backups folder: {0}' -f $backupsFolder)
    }

    $name = [System.IO.Path]::GetFileName($fullPath)
    if ($name -notmatch '^[A-Za-z0-9._-]+\.dump$') {
        throw ('Unsupported backup file name: {0}. Use letters, digits, dot, underscore and hyphen, ending in .dump.' -f $name)
    }
    return $name
}

# Returns an ordered dictionary of "schema.table" -> exact row count for every user table in a database.
# Uses count(*) on each table (via query_to_xml), so the counts are exact. Identifiers are quoted by format(%I).
function Get-TableRowCounts {
    param([Parameter(Mandatory = $true)][string]$Database)

    $sql = 'SELECT schemaname || $$.$$ || relname || $$=$$ || (xpath($$/row/c/text()$$, query_to_xml(format($$SELECT count(*) AS c FROM %I.%I$$, schemaname, relname), false, true, $$$$)))[1]::text FROM pg_stat_user_tables ORDER BY 1'
    $lines = @(Invoke-ContainerShell -Command (New-PsqlCommand -Database $Database -Sql $sql) -Capture)

    $counts = [ordered]@{}
    foreach ($line in $lines) {
        $text = ([string]$line).Trim()
        if ($text.Length -eq 0) {
            continue
        }
        $separator = $text.LastIndexOf('=')
        $rows = 0L
        if ($separator -lt 1 -or -not [long]::TryParse($text.Substring($separator + 1), [ref]$rows)) {
            throw ('Could not read a row count from database {0}: {1}' -f $Database, $text)
        }
        $counts[$text.Substring(0, $separator)] = $rows
    }
    return $counts
}

$scratchCreated = $false
$succeeded = $false

try {
    $backupName = Resolve-BackupFileName -Value $BackupFile
    Assert-DatabaseReady

    $developmentDatabase = Get-DevelopmentDatabaseName
    $protectedDatabases = @($developmentDatabase, 'nexus_test', 'postgres', 'template0', 'template1')
    if ($protectedDatabases -contains $ScratchDatabase) {
        throw ('Refusing to use protected database {0} as the scratch database.' -f $ScratchDatabase)
    }

    Write-Host ('Preparing scratch database {0} ...' -f $ScratchDatabase)
    Invoke-ContainerShell -Command ('dropdb -U $POSTGRES_USER --if-exists {0}' -f $ScratchDatabase)
    Invoke-ContainerShell -Command ('createdb -U $POSTGRES_USER {0}' -f $ScratchDatabase)
    $scratchCreated = $true

    Write-Host ('Restoring {0} into {1} ...' -f $backupName, $ScratchDatabase)
    Invoke-ContainerShell -Command ('pg_restore -U $POSTGRES_USER -d {0} --no-owner --exit-on-error /backups/{1}' -f $ScratchDatabase, $backupName)

    Write-Host 'Verifying the restored database (exact row count of every user table) ...'
    $sourceCounts = Get-TableRowCounts -Database $developmentDatabase
    $restoredCounts = Get-TableRowCounts -Database $ScratchDatabase

    $differences = New-Object System.Collections.Generic.List[string]
    foreach ($table in $sourceCounts.Keys) {
        if (-not $restoredCounts.Contains($table)) {
            $differences.Add(('{0}: present in the development database but missing from the restored database' -f $table))
        }
        elseif ($sourceCounts[$table] -ne $restoredCounts[$table]) {
            $differences.Add(('{0}: development has {1} row(s), restored has {2}' -f $table, $sourceCounts[$table], $restoredCounts[$table]))
        }
    }
    foreach ($table in $restoredCounts.Keys) {
        if (-not $sourceCounts.Contains($table)) {
            $differences.Add(('{0}: present in the restored database but not in the development database' -f $table))
        }
    }
    if ($differences.Count -gt 0) {
        throw ("Verification failed. The restored database differs from the development database:`n  - " + ($differences -join "`n  - "))
    }

    $totalRows = 0L
    foreach ($table in $restoredCounts.Keys) {
        $totalRows += $restoredCounts[$table]
    }

    $succeeded = $true
    Write-Host ('Restore verified: {0} table(s) and {1} row(s) match the development database.' -f $restoredCounts.Count, $totalRows) -ForegroundColor Green
    if ($restoredCounts.Count -eq 0) {
        Write-Host 'Note: the database has no tables, so only the restore mechanics were verified.' -ForegroundColor Yellow
    }
}
catch {
    Write-Host ('ERROR: {0}' -f $_.Exception.Message) -ForegroundColor Red
}

if ($scratchCreated) {
    if ($KeepScratch) {
        Write-Host ('Scratch database kept: {0}' -f $ScratchDatabase)
    }
    else {
        try {
            Invoke-ContainerShell -Command ('dropdb -U $POSTGRES_USER --if-exists {0}' -f $ScratchDatabase)
            Write-Host 'Scratch database removed.'
        }
        catch {
            Write-Host ('WARNING: could not remove scratch database {0}: {1}' -f $ScratchDatabase, $_.Exception.Message) -ForegroundColor Yellow
        }
    }
}

if (-not $succeeded) {
    Write-Host 'Restore verification FAILED.' -ForegroundColor Red
    exit 1
}
exit 0
