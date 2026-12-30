$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$environmentName = $env:AZURE_ENV_NAME
if ([string]::IsNullOrWhiteSpace($environmentName) -or $environmentName -notmatch '^[A-Za-z0-9][A-Za-z0-9_.-]*$') {
    throw 'A valid AZURE_ENV_NAME is required. Run this script through the AZD prepackage hook.'
}

$major = 1
if (![string]::IsNullOrEmpty($env:MAJOR_VERSION)) {
    if ($env:MAJOR_VERSION -notmatch '^[0-9]+$' -or
        ![int]::TryParse($env:MAJOR_VERSION, [ref]$major) -or $major -gt 65534) {
        throw 'MAJOR_VERSION must be an integer between 0 and 65534.'
    }
}

$culture = [System.Globalization.CultureInfo]::InvariantCulture
$now = (Get-Date).ToUniversalTime()
$packageDate = $now.ToString('yyyyMMdd', $culture)
$previousDateText = $env:PACKAGE_DATE
$previousRevisionText = $env:PACKAGE_REVISION
$revision = 1

if (![string]::IsNullOrEmpty($previousDateText) -or ![string]::IsNullOrEmpty($previousRevisionText)) {
    $previousDate = [datetime]::MinValue
    $previousRevision = 0
    if (![datetime]::TryParseExact($previousDateText, 'yyyyMMdd', $culture,
            [System.Globalization.DateTimeStyles]::None, [ref]$previousDate) -or
        [string]::IsNullOrEmpty($previousRevisionText) -or
        $previousRevisionText -notmatch '^[0-9]+$' -or
        ![int]::TryParse($previousRevisionText, [ref]$previousRevision) -or
        $previousRevision -lt 1 -or $previousRevision -gt 65534) {
        throw 'PACKAGE_DATE and PACKAGE_REVISION must contain a valid yyyyMMdd date and a revision between 1 and 65534, or both be unset.'
    }

    if ($previousDate.Date -gt $now.Date) {
        throw 'PACKAGE_DATE is in the future. Check the UTC clock and AZD environment state before packaging.'
    }

    if ($previousDateText -eq $packageDate) {
        if ($previousRevision -eq 65534) {
            throw 'The daily packaging revision has reached the assembly version limit of 65534.'
        }

        $revision = $previousRevision + 1
    }
}

$yearMonth = $now.ToString('yyMM', $culture)
$version = "$major.$([int]$yearMonth).$($now.Day).$revision"
$displayVersion = "$major.$yearMonth.$($now.ToString('dd', $culture)).$revision"
$projectRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$environmentDirectory = Join-Path (Join-Path $projectRoot '.azure') $environmentName
$versionFile = Join-Path $environmentDirectory 'package-version.props'

# Reserve the revision before building; a failed package deliberately consumes it.
azd env set "PACKAGE_DATE=$packageDate" "PACKAGE_REVISION=$revision" --environment $environmentName --cwd $projectRoot --no-prompt
if ($LASTEXITCODE -ne 0) {
    throw "Reserving the package revision in AZD environment '$environmentName' failed."
}

New-Item -ItemType Directory -Path $environmentDirectory -Force | Out-Null
@"
<Project>
  <PropertyGroup>
    <Version>$version</Version>
    <AssemblyVersion>$version</AssemblyVersion>
    <FileVersion>$version</FileVersion>
    <InformationalVersion>$displayVersion</InformationalVersion>
    <IncludeSourceRevisionInInformationalVersion>false</IncludeSourceRevisionInInformationalVersion>
  </PropertyGroup>
</Project>
"@ | Set-Content -LiteralPath $versionFile -Encoding utf8

Write-Output "Reserved package version $displayVersion for AZD environment '$environmentName'."
