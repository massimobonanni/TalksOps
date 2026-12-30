$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repositoryRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$fixture = Join-Path ([System.IO.Path]::GetTempPath()) "TalksOps.PackageVersion.Tests.$([guid]::NewGuid().ToString('N'))"
$hookDirectory = Join-Path (Join-Path $fixture 'scripts') 'azd'
$hook = Join-Path $hookDirectory 'set-package-version.ps1'
$variableNames = @('AZURE_ENV_NAME', 'MAJOR_VERSION', 'PACKAGE_DATE', 'PACKAGE_REVISION')
$originalValues = @{}
foreach ($name in $variableNames) {
    $originalValues[$name] = [Environment]::GetEnvironmentVariable($name)
}

$global:TalksOpsPackageVersionTestState = @{
    Clock = [datetimeoffset]::Parse('2027-01-06T00:30:00+02:00')
    Arguments = @()
    ExitCode = 0
}

function Get-Date {
    return $global:TalksOpsPackageVersionTestState.Clock
}

function azd {
    $global:TalksOpsPackageVersionTestState.Arguments = @($args)
    $global:LASTEXITCODE = $global:TalksOpsPackageVersionTestState.ExitCode
}

$cases = @(
    @{ Name = 'first-package'; Values = @{}; Version = '1.2701.5.1'; Display = '1.2701.05.1' }
    @{ Name = 'same-day'; Values = @{ PACKAGE_DATE = '20270105'; PACKAGE_REVISION = '8' }; Version = '1.2701.5.9'; Display = '1.2701.05.9' }
    @{ Name = 'new-day'; Values = @{ PACKAGE_DATE = '20270104'; PACKAGE_REVISION = '65534' }; Version = '1.2701.5.1'; Display = '1.2701.05.1' }
    @{ Name = 'new-year'; Values = @{ PACKAGE_DATE = '20261231'; PACKAGE_REVISION = '7'; MAJOR_VERSION = '2' }; Version = '2.2701.5.1'; Display = '2.2701.05.1' }
    @{ Name = 'other-environment'; Values = @{ AZURE_ENV_NAME = 'other-env'; MAJOR_VERSION = '3' }; Version = '3.2701.5.1'; Display = '3.2701.05.1' }
    @{ Name = 'last-revision'; Values = @{ PACKAGE_DATE = '20270105'; PACKAGE_REVISION = '65533'; MAJOR_VERSION = '65534' }; Version = '65534.2701.5.65534'; Display = '65534.2701.05.65534' }
    @{ Name = 'bad-major'; Values = @{ MAJOR_VERSION = 'abc' }; Error = 'MAJOR_VERSION' }
    @{ Name = 'negative-major'; Values = @{ MAJOR_VERSION = '-1' }; Error = 'MAJOR_VERSION' }
    @{ Name = 'major-overflow'; Values = @{ MAJOR_VERSION = '65535' }; Error = 'MAJOR_VERSION' }
    @{ Name = 'integer-overflow'; Values = @{ MAJOR_VERSION = '99999999999999999999' }; Error = 'MAJOR_VERSION' }
    @{ Name = 'partial-state'; Values = @{ PACKAGE_DATE = '20270105' }; Error = 'PACKAGE_DATE and PACKAGE_REVISION' }
    @{ Name = 'missing-date'; Values = @{ PACKAGE_REVISION = '1' }; Error = 'PACKAGE_DATE and PACKAGE_REVISION' }
    @{ Name = 'bad-date'; Values = @{ PACKAGE_DATE = '20270230'; PACKAGE_REVISION = '1' }; Error = 'PACKAGE_DATE and PACKAGE_REVISION' }
    @{ Name = 'bad-revision'; Values = @{ PACKAGE_DATE = '20270105'; PACKAGE_REVISION = '0' }; Error = 'PACKAGE_DATE and PACKAGE_REVISION' }
    @{ Name = 'future-date'; Values = @{ PACKAGE_DATE = '20270106'; PACKAGE_REVISION = '1' }; Error = 'in the future' }
    @{ Name = 'exhausted-revision'; Values = @{ PACKAGE_DATE = '20270105'; PACKAGE_REVISION = '65534' }; Error = 'limit of 65534' }
    @{ Name = 'invalid-environment'; Values = @{ AZURE_ENV_NAME = '..' }; Error = 'AZURE_ENV_NAME' }
    @{ Name = 'azd-failure'; Values = @{}; ExitCode = 1; Error = 'Reserving the package revision' }
)

try {
    New-Item -ItemType Directory -Path $hookDirectory -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path (Join-Path (Join-Path $repositoryRoot 'scripts') 'azd') 'set-package-version.ps1') -Destination $hook

    foreach ($case in $cases) {
        foreach ($name in $variableNames) {
            [Environment]::SetEnvironmentVariable($name, $null)
        }

        $env:AZURE_ENV_NAME = $case.Name
        foreach ($name in $case.Values.Keys) {
            [Environment]::SetEnvironmentVariable($name, $case.Values[$name])
        }

        $global:TalksOpsPackageVersionTestState.Arguments = @()
        $global:TalksOpsPackageVersionTestState.ExitCode = [int]$case['ExitCode']
        $versionFile = Join-Path (Join-Path (Join-Path $fixture '.azure') $env:AZURE_ENV_NAME) 'package-version.props'
        $errorMessage = $null
        try {
            & $hook | Out-Null
        }
        catch {
            $errorMessage = $_.Exception.Message
        }

        if ($case.ContainsKey('Error')) {
            if (!$errorMessage -or !$errorMessage.Contains($case.Error)) {
                throw "$($case.Name): expected error '$($case.Error)', got '$errorMessage'."
            }
            if ((Test-Path -LiteralPath $versionFile) -or
                ($case.Name -ne 'azd-failure' -and $global:TalksOpsPackageVersionTestState.Arguments.Count -ne 0)) {
                throw "$($case.Name): a rejected reservation must not generate properties or update AZD."
            }
        }
        else {
            if ($errorMessage) {
                throw "$($case.Name): unexpected failure: $errorMessage"
            }

            [xml]$properties = Get-Content -LiteralPath $versionFile -Raw
            foreach ($property in @('Version', 'AssemblyVersion', 'FileVersion')) {
                if ($properties.Project.PropertyGroup.$property -ne $case.Version) {
                    throw "$($case.Name): $property must be $($case.Version)."
                }
            }
            if ($properties.Project.PropertyGroup.InformationalVersion -ne $case.Display) {
                throw "$($case.Name): display version must be $($case.Display)."
            }

            $revision = $case.Version.Split('.')[-1]
            $expectedArguments = @('env', 'set', 'PACKAGE_DATE=20270105', "PACKAGE_REVISION=$revision",
                '--environment', $env:AZURE_ENV_NAME, '--cwd', $fixture, '--no-prompt')
            if (($global:TalksOpsPackageVersionTestState.Arguments -join '|') -ne ($expectedArguments -join '|')) {
                throw "$($case.Name): unexpected AZD reservation arguments: $($global:TalksOpsPackageVersionTestState.Arguments)"
            }
        }

        Write-Output "Passed: $($case.Name)"
    }

    Write-Output "All $($cases.Count) package-version tests passed."
}
finally {
    foreach ($name in $variableNames) {
        [Environment]::SetEnvironmentVariable($name, $originalValues[$name])
    }
    if (Test-Path -LiteralPath $fixture) {
        Remove-Item -LiteralPath $fixture -Recurse -Force
    }
    Remove-Variable -Name TalksOpsPackageVersionTestState -Scope Global
}
