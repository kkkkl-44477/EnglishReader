# Builds the acceptance helper programs under tests\ (output: tests\*.exe, not committed).
# Needs the same environment as build.ps1: the C# compiler shipped with .NET Framework 4.x.
# Keep this file ASCII-only: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.
$ErrorActionPreference = 'Stop'
$tests = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $tests

$frameworkDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $frameworkDir 'csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    $frameworkDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
    $csc = Join-Path $frameworkDir 'csc.exe'
}
if (-not (Test-Path -LiteralPath $csc)) {
    throw 'csc.exe from .NET Framework 4.x was not found. Enable .NET Framework 4.8 first.'
}

$appSources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
if ($appSources.Count -eq 0) { throw 'No C# source files found in src.' }

$commonRefs = @(
    '/reference:System.dll',
    '/reference:System.Core.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll'
)
$appRefs = $commonRefs + @(
    '/reference:System.Web.Extensions.dll',
    ('/reference:' + (Join-Path $frameworkDir 'WPF\System.Speech.dll'))
)

function Build-Exe([string]$name, [string]$entry, [string[]]$sources, [string[]]$refs) {
    $out = Join-Path $tests ($name + '.exe')
    $arguments = @(
        '/nologo', '/noconfig', '/target:exe', '/platform:anycpu', '/optimize+', '/debug-',
        '/codepage:65001', '/warn:4', '/utf8output'
    )
    if ($entry) { $arguments += ('/main:' + $entry) }
    $arguments += @(('/out:' + $out)) + $refs + $sources
    & $csc @arguments
    if ($LASTEXITCODE -ne 0) { throw ("Failed to build " + $name + ".exe (csc exit " + $LASTEXITCODE + ")") }
    $info = Get-Item -LiteralPath $out
    Write-Output ("BUILD OK: " + $name + ".exe (" + $info.Length + " bytes)")
}

# Runner and SettingsPreview reference the app sources; /main picks the entry point.
Build-Exe 'Runner' 'EnglishReaderTests.Runner' ($appSources + @((Join-Path $tests 'Runner.cs'))) $appRefs
Build-Exe 'SettingsPreview' 'EnglishReader.SettingsPreview' ($appSources + @((Join-Path $tests 'SettingsPreview.cs'))) $appRefs

# The remaining helpers are standalone.
foreach ($name in @('UiFixture', 'HotkeyTrigger', 'ScrollPopup', 'ScreenGrab')) {
    Build-Exe $name '' @((Join-Path $tests ($name + '.cs'))) $commonRefs
}
