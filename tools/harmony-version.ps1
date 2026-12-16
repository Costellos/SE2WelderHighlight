# Decides which Harmony (Lib.Harmony on NuGet) to build with. Prints one line: <version>|<where it came from>
# First match wins:
#   1. -Version <x.y.z>                  one build only (run-game.ps1 / package.ps1 -HarmonyVersion)
#   2. HarmonyVersion environment variable
#   3. Harmony.local.props               this machine's saved choice (git-ignored), see -Save
#   4. the 0Harmony.dll of the SE2Online enabled in the SE2 Plugin Loader
#   5. the default in SE2WelderHighlight.csproj
#   harmony-version.ps1 -Save 2.3.6      always use 2.3.6 on this machine
#   harmony-version.ps1 -Save auto       forget the saved choice and follow SE2Online again
param([string]$Version, [string]$Save)
$ErrorActionPreference = "Stop"

$repo = Split-Path $PSScriptRoot -Parent
$localProps = Join-Path $repo "Harmony.local.props"
$csproj = Join-Path $repo "SE2WelderHighlight.csproj"

function Assert-Version([string]$v, [string]$source) {
    if ($v -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "Not a Harmony version: '$v' (from $source). Expected something like 2.4.2." }
}

function Read-Property([string]$path) {
    $m = [regex]::Match([IO.File]::ReadAllText($path), '<HarmonyVersion[^>]*>\s*([^<\s]+)\s*</HarmonyVersion>')
    if ($m.Success) { return $m.Groups[1].Value }
}

function Find-SE2OnlineHarmony {
    $loader = Join-Path $env:APPDATA "SpaceEngineers2\PluginLoader"
    $dirs = @()
    try {
        $config = Get-Content (Join-Path $loader "config.json") -Raw | ConvertFrom-Json
        $dirs += @($config.enabled) | Where-Object { $_ -like "*\Y51_SE2Online.dll" } | ForEach-Object { Split-Path $_ -Parent }
    } catch { }   # no loader, or a config we can't read
    $dirs += Join-Path $loader "Plugins\se2online"   # where the loader installs the catalog version
    foreach ($dir in $dirs) {
        $dll = Join-Path $dir "0Harmony.dll"
        if (Test-Path $dll) {
            $i = (Get-Item $dll).VersionInfo
            return [pscustomobject]@{ Version = "$($i.FileMajorPart).$($i.FileMinorPart).$($i.FileBuildPart)"; Path = $dll }
        }
    }
}

if ($Save -eq "auto") {
    if (Test-Path $localProps) { Remove-Item $localProps }
} elseif ($Save) {
    Assert-Version $Save "-Save"
    [IO.File]::WriteAllText($localProps, "<Project><PropertyGroup><HarmonyVersion>$Save</HarmonyVersion></PropertyGroup></Project>", [Text.UTF8Encoding]::new($false))
}

if ($Version) { $result = $Version; $source = "-HarmonyVersion" }
elseif ($env:HarmonyVersion) { $result = $env:HarmonyVersion; $source = "HarmonyVersion environment variable" }
elseif (Test-Path $localProps) { $result = Read-Property $localProps; $source = "Harmony.local.props" }
elseif ($online = Find-SE2OnlineHarmony) { $result = $online.Version; $source = "SE2Online, $($online.Path)" }
else { $result = Read-Property $csproj; $source = "project default" }

Assert-Version $result $source
"$result|$source"
