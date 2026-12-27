<#
.SYNOPSIS
Builds the deploy package for a Windows/IIS host: the API with the web app inside it, and the database script.
.DESCRIPTION
Writes to artifacts/deploy:
  site/          the content of the site's root folder (the API, web.config and webapp/ with the Angular build)
  site.zip       the same, ready to upload and unzip into the site's root
  database.sql   the idempotent database script; run it with sqlcmd -I -b before starting the new version
The package holds no secrets: settings come from the host's environment variables.
Works in Windows PowerShell 5.1 and PowerShell 7. See docs/deployment/MONSTERASP.md.
.PARAMETER SelfContained
Brings the .NET runtime along, for a host whose ASP.NET Core 10.0 runtime is older than 10.0.13.
.PARAMETER SkipRestore
Skips `npm ci`, when the packages are already installed.
#>
[CmdletBinding()]
param(
    [switch]$SelfContained,
    [switch]$SkipRestore
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$apiProject = Join-Path $repositoryRoot 'src/CoachHub.API/CoachHub.API.csproj'
$infrastructureProject = Join-Path $repositoryRoot 'src/CoachHub.Infrastructure/CoachHub.Infrastructure.csproj'
$clientRoot = Join-Path $repositoryRoot 'client/coachhub-web'
$browserBuild = Join-Path $clientRoot 'dist/coachhub-web/browser'
$output = Join-Path $repositoryRoot 'artifacts/deploy'
$site = Join-Path $output 'site'

# Fails on the exit code only, as in Verify-Release.ps1: Windows PowerShell turns stderr output into errors.
function Invoke-Native([string]$description, [scriptblock]$command) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $command
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previous
    }
    if ($exitCode -ne 0) {
        throw "$description failed with exit code $exitCode."
    }
}

Push-Location $repositoryRoot
try {
    if (Test-Path $output) {
        Remove-Item -LiteralPath $output -Recurse -Force
    }
    New-Item -ItemType Directory -Path $output -Force | Out-Null

    Push-Location $clientRoot
    try {
        if (-not $SkipRestore) {
            Invoke-Native 'Angular dependency restore' { npm ci --no-audit --prefer-offline }
        }
        Invoke-Native 'Angular production build' { npm run build }
    }
    finally {
        Pop-Location
    }

    $bundled = $SelfContained.IsPresent.ToString().ToLowerInvariant()
    Invoke-Native 'API publish' {
        dotnet publish $apiProject --configuration Release --runtime win-x64 --self-contained $bundled --output $site
    }

    # Development settings and API documentation files have no use on the host.
    Get-ChildItem -LiteralPath $site -File |
        Where-Object { $_.Name -eq 'appsettings.Development.json' -or $_.Extension -eq '.pdb' -or $_.Name -like 'CoachHub.*.xml' } |
        Remove-Item -Force

    # The only folder the API serves (WebAppHosting): the browser build and nothing else.
    Copy-Item -LiteralPath $browserBuild -Destination (Join-Path $site 'webapp') -Recurse

    Invoke-Native 'Database script' {
        dotnet ef migrations script --idempotent --project $infrastructureProject --configuration Release --output (Join-Path $output 'database.sql')
    }

    # The filtered indexes need quoted identifiers, which sqlcmd turns off unless it is given -I.
    $scriptPath = Join-Path $output 'database.sql'
    $script = "SET QUOTED_IDENTIFIER ON;`nGO`n" + [System.IO.File]::ReadAllText($scriptPath)
    [System.IO.File]::WriteAllText($scriptPath, $script, (New-Object System.Text.UTF8Encoding $true))

    # The app's policy allows scripts from its own files only, so a page with an inline script would not start.
    $index = Get-Content -Raw (Join-Path $site 'webapp/index.html')
    if ($index -match '<script(?![^>]*\ssrc=)') {
        throw 'The web app''s index.html has an inline script, which its content security policy blocks.'
    }
    foreach ($required in 'web.config', 'CoachHub.API.dll', 'appsettings.json', 'webapp/index.html') {
        if (-not (Test-Path (Join-Path $site $required))) {
            throw "The package has no $required."
        }
    }

    # .NET's own zip: Compress-Archive in Windows PowerShell 5.1 writes backslashes into the entry names.
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zipPath = Join-Path $output 'site.zip'
    $zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        Get-ChildItem -LiteralPath $site -Recurse -File | ForEach-Object {
            $name = $_.FullName.Substring($site.Length + 1).Replace('\', '/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $_.FullName, $name) | Out-Null
        }
    }
    finally {
        $zip.Dispose()
    }

    Write-Host "Deploy package ready in $output" -ForegroundColor Green
}
finally {
    Pop-Location
}
