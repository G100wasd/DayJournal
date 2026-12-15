#Requires -Version 5.1
param(
    [ValidateSet("All","Run","Preview","Interaction","Performance","Acceptance","Bookmarks","Midnight","Import","Typography","Portable","Display")]
    [string] $Mode = 'All',
    [ValidateRange(0,99)][int] $Display = 0,
    [switch] $UseBuiltLibrary
)
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop' -or [Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    $parameters = @('-NoLogo','-NoProfile','-STA','-NonInteractive','-File',$PSCommandPath,'-Mode',$Mode,'-Display',$Display)
    if ($UseBuiltLibrary) { $parameters += '-UseBuiltLibrary' }
    & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" @parameters
    exit $LASTEXITCODE
}
try {
    $workspace = Split-Path -Parent $PSScriptRoot
    . (Join-Path $workspace 'Build.ps1')
    if (-not $UseBuiltLibrary) { Build-DayJournal -Tests }
    if ($Display -and $Mode -eq 'Portable') {
        throw 'Use -Mode Display with a monitor number for a non-activating EXE test.'
    }
    if ($Mode -eq "All") {
        # WPF needs a fresh Application/Dispatcher lifetime for each independent scenario.
        $windowsPS = Join-Path $env:SystemRoot "System32\WindowsPowerShell\v1.0\powershell.exe"
        $passes = 0
        foreach ($suite in @("Run","Interaction","Acceptance","Bookmarks","Midnight","Import","Typography")) {
            Write-Host "[$suite]"
            $report = & $windowsPS -NoLogo -NoProfile -NonInteractive -STA -File $PSCommandPath -Mode $suite -Display $Display -UseBuiltLibrary
            if ($LASTEXITCODE -ne 0) { throw "Failed suite $suite" }
            $report | Write-Output
            $passes += @($report | Where-Object { $_ -match '^PASS  ' }).Count
        }
        Write-Output "All suites passed. Total checks $passes"
        exit 0
    }
    $runner = Join-Path $PSScriptRoot 'bin\Release\Runner'
    $program = Join-Path $runner 'DayJournal.exe'
    if ($Display) {
        $published = Join-Path $workspace 'release\DayJournal.exe'
        if ((Get-FileHash -LiteralPath $program).Hash -ne (Get-FileHash -LiteralPath $published).Hash) {
            throw 'The EXE and the test build differ. Rebuild the release first.'
        }
        $program = $published
    }
    [void][Reflection.Assembly]::LoadFrom($program)
    [void][Reflection.Assembly]::LoadFrom((Join-Path $runner 'DayJournal.Tests.dll'))
    [DayJournal.Tests.Check]::MonitorNumber = $Display
    [DayJournal.Tests.Check]::$Mode($workspace)
}
catch {
    [Console]::Error.WriteLine($_.Exception.ToString())
    exit 1
}
