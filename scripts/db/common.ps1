# Shared helpers for the database backup and restore scripts. Dot-source this file; do not run it directly.
# Compatible with Windows PowerShell 5.1 and PowerShell 7. Keep this file ASCII-only.

Set-StrictMode -Version Latest

$script:RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script:BackupDirectory = Join-Path $script:RepoRoot 'backups'
$script:ServiceName = 'postgres'

# Runs "docker compose" against this repository's compose file and throws if the command fails.
function Invoke-Compose {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string[]]$ComposeArguments,
        [switch]$Capture
    )

    $dockerArguments = @('compose', '--project-directory', $script:RepoRoot) + $ComposeArguments
    if ($Capture) {
        $output = & docker @dockerArguments
    }
    else {
        & docker @dockerArguments | Out-Host
    }
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        throw ('docker {0} failed with exit code {1}.' -f ($dockerArguments -join ' '), $exitCode)
    }
    if ($Capture) {
        return $output
    }
}

# Runs a shell command inside the PostgreSQL container. The container shell expands variables such as
# $POSTGRES_USER, so no credentials are passed from the host. Throws if the command fails.
function Invoke-ContainerShell {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$Command,
        [switch]$Capture
    )

    $composeArguments = @('exec', '-T', $script:ServiceName, 'sh', '-c', $Command)
    if ($Capture) {
        return Invoke-Compose -ComposeArguments $composeArguments -Capture
    }
    Invoke-Compose -ComposeArguments $composeArguments
}

# Builds a psql command that runs one SQL statement quietly, with unaligned, tuples-only output.
function New-PsqlCommand {
    param(
        [Parameter(Mandatory = $true)][string]$Database,
        [Parameter(Mandatory = $true)][string]$Sql
    )

    if ($Sql.Contains("'")) {
        throw 'SQL passed to New-PsqlCommand must not contain single quotes.'
    }
    return ('psql -U $POSTGRES_USER -d {0} -tA -c ''{1}''' -f $Database, $Sql)
}

# Throws a clear error unless Docker is available and the PostgreSQL container is running and accepting connections.
function Assert-DatabaseReady {
    [CmdletBinding()]
    param()

    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
        throw 'Docker was not found. Install Docker Desktop and make sure it is on PATH.'
    }

    try {
        $running = @(Invoke-Compose -ComposeArguments @('ps', '--status', 'running', '--services') -Capture)
    }
    catch {
        throw ('Could not query Docker Compose. Is Docker Desktop running? ({0})' -f $_.Exception.Message)
    }
    if ($running -notcontains $script:ServiceName) {
        throw ('The "{0}" service is not running. Start it with: docker compose up -d' -f $script:ServiceName)
    }

    # Output is captured and discarded; a non-zero exit code still throws.
    Invoke-ContainerShell -Command 'pg_isready -U $POSTGRES_USER -d $POSTGRES_DB' -Capture | Out-Null
}

# Returns the name of the development database configured in the container.
function Get-DevelopmentDatabaseName {
    $name = @(Invoke-ContainerShell -Command 'printenv POSTGRES_DB' -Capture) | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($name)) {
        throw 'Could not read POSTGRES_DB from the container.'
    }
    return $name.Trim()
}
