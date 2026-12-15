#Requires -Version 5.1
[CmdletBinding()]
param(
    [string] $OpenFile = $env:DAYJOURNAL_OPEN,
    [switch] $SkipAnimation,
    [switch] $Rebuild
)
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop' -or [Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    $parameters = @('-NoLogo', '-NoProfile', '-NonInteractive', '-STA', '-File', $PSCommandPath)
    if ($OpenFile) { $parameters += @('-OpenFile',$OpenFile) }
    if ($SkipAnimation) { $parameters += '-SkipAnimation' }
    if ($Rebuild) { $parameters += '-Rebuild' }
    & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" @parameters
    exit $LASTEXITCODE
}
try {
    $file = Join-Path $PSScriptRoot 'release\DayJournal.exe'
    if ($Rebuild -or -not (Test-Path -LiteralPath $file -PathType Leaf)) {
        & (Join-Path $PSScriptRoot 'Build.ps1') -Rebuild:$Rebuild
    }
    $options = @()
    if ($SkipAnimation) { $options += '--skip-animation' }
    if ($OpenFile) { $options += $OpenFile }
    & $file @options
}
catch {
    Add-Type -AssemblyName PresentationFramework
    $details = $_.Exception.GetBaseException().Message
    [void][System.Windows.MessageBox]::Show($details,'Day Journal','OK','Error')
    exit 1
}
