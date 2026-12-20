<#
.SYNOPSIS
    Creates a backup of the development database.

.DESCRIPTION
    Runs pg_dump inside the PostgreSQL container and writes a custom-format dump to the git-ignored
    backups folder in the repository root. The dump is then checked with pg_restore --list.
    Exits with code 0 on success and 1 on any failure. A partial backup file is removed on failure.

.PARAMETER FileName
    Name of the backup file, ending in .dump. Defaults to nexus-<yyyyMMdd-HHmmss>.dump.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\db\backup.ps1
#>
[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z0-9._-]+\.dump$')]
    [string]$FileName = ('nexus-{0}.dump' -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'common.ps1')

$backupPath = Join-Path $script:BackupDirectory $FileName
$succeeded = $false
$mayRemovePartialFile = $false

try {
    Assert-DatabaseReady

    if (-not (Test-Path -LiteralPath $script:BackupDirectory)) {
        New-Item -ItemType Directory -Path $script:BackupDirectory | Out-Null
    }
    if (Test-Path -LiteralPath $backupPath) {
        throw ('Backup file already exists: {0}' -f $backupPath)
    }

    # From here on, any file at this path was created by this run.
    $mayRemovePartialFile = $true
    Write-Host ('Creating backup {0} ...' -f $FileName)
    Invoke-ContainerShell -Command ('pg_dump -U $POSTGRES_USER -d $POSTGRES_DB --format=custom --file=/backups/{0}' -f $FileName)

    if (-not (Test-Path -LiteralPath $backupPath)) {
        throw 'pg_dump reported success but no backup file appeared in the backups folder.'
    }
    $sizeBytes = (Get-Item -LiteralPath $backupPath).Length
    if ($sizeBytes -le 0) {
        throw 'The backup file is empty.'
    }

    Write-Host 'Checking that the backup can be read ...'
    Invoke-ContainerShell -Command ('pg_restore --list /backups/{0} > /dev/null' -f $FileName)

    $succeeded = $true
    Write-Host ('Backup created: {0} ({1} bytes)' -f $backupPath, $sizeBytes) -ForegroundColor Green
}
catch {
    Write-Host ('ERROR: {0}' -f $_.Exception.Message) -ForegroundColor Red
}

if (-not $succeeded) {
    if ($mayRemovePartialFile -and (Test-Path -LiteralPath $backupPath)) {
        Remove-Item -LiteralPath $backupPath -Force
        Write-Host 'Removed the incomplete backup file.' -ForegroundColor Yellow
    }
    Write-Host 'Backup FAILED.' -ForegroundColor Red
    exit 1
}
exit 0
