#Requires -Version 5.1
param([switch] $Rebuild)

# Local .NET Framework reference assemblies and desktop SDK only. No package feeds.
function Build-DayJournal {
    param([switch] $Tests, [switch] $Force)

    $rebuild = [bool]$Force
    $project = Join-Path $PSScriptRoot 'src\DayJournal.csproj'
    $output = Join-Path $PSScriptRoot 'src\bin\Release\Desktop\DayJournal.exe'
    if ($Tests) {
        $project = Join-Path $PSScriptRoot 'tests\DayJournal.Tests.csproj'
        $Force = $true
    }
    if (-not $Force -and (Test-Path -LiteralPath $output -PathType Leaf)) {
        $timestamp = (Get-Item -LiteralPath $output).LastWriteTimeUtc
        $license = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE') -ErrorAction Stop
        $newer = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Recurse -File |
            Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and
                $_.Extension -in '.cs','.xaml','.csproj','.png','.ico','.manifest' -and $_.LastWriteTimeUtc -gt $timestamp } |
            Select-Object -First 1
        if (-not $newer -and $license.LastWriteTimeUtc -le $timestamp) { return }
    }

    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
    $env:DOTNET_NOLOGO = '1'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:MSBuildEnableWorkloadResolver = 'false'
    $env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.local\build'
    $env:NUGET_PACKAGES = Join-Path $PSScriptRoot '.local\packages'
    $originalTemp = $env:TEMP
    $originalTmp = $env:TMP
    Push-Location -LiteralPath $PSScriptRoot
    try {
        $env:TEMP = Join-Path $PSScriptRoot '.local\tmp'
        $env:TMP = $env:TEMP
        [void][System.IO.Directory]::CreateDirectory($env:TEMP)
        $vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
        $engine = $null
        if (Test-Path -LiteralPath $vswhere) {
            $engine = & $vswhere -latest -products '*' -version '[17.0,)' -requires Microsoft.Component.MSBuild -find 'MSBuild\Current\Bin\MSBuild.exe' |
                Select-Object -First 1
        }
        $target = if ($rebuild) { 'Rebuild' } else { 'Build' }
        $options = @($project, '-nologo', '-restore', "-target:$target", '-verbosity:minimal', '-property:Configuration=Release', '-property:UseSharedCompilation=false', '-nr:false')
        $built = $false
        $lines = @()
        if ($engine -and (Test-Path -LiteralPath $engine)) {
            $lines = & $engine @options
            $built = $LASTEXITCODE -eq 0
        }
        if (-not $built) {
            $dotnet = Get-Command dotnet.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($dotnet) {
                $lines = & $dotnet.Source msbuild @options
                $built = $LASTEXITCODE -eq 0
            }
        }
        if (-not $built -or -not (Test-Path -LiteralPath $output)) {
            throw ("Day Journal requires a .NET SDK (9/10) and .NET Framework 4.8 Developer Pack." +
                [Environment]::NewLine + (($lines | Select-Object -Last 18) -join [Environment]::NewLine))
        }
        $lines | Write-Host
    }
    finally {
        $env:TEMP = $originalTemp
        $env:TMP = $originalTmp
        Pop-Location
    }
}

function Publish-DayJournal {
    param([switch] $Force)
    Build-DayJournal -Force:$Force
    $source = Join-Path $PSScriptRoot 'src\bin\Release\Desktop\DayJournal.exe'
    $release = Join-Path $PSScriptRoot 'release'
    [void][System.IO.Directory]::CreateDirectory($release)
    $target = Join-Path $release 'DayJournal.exe'
    $digest = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
    if (-not (Test-Path -LiteralPath $target -PathType Leaf) -or
        $digest -ne (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash) {
        Copy-Item -LiteralPath $source -Destination $target -Force -ErrorAction Stop
    }
    if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $digest) {
        throw 'The published DayJournal.exe does not match the build output.'
    }
    Write-Host "Ready: $target"
}

if ($MyInvocation.InvocationName -ne '.') {
    $ErrorActionPreference = 'Stop'
    Publish-DayJournal -Force:$Rebuild
}
