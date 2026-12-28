param([switch]$Clean)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$frameworkDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $frameworkDir 'csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    $frameworkDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
    $csc = Join-Path $frameworkDir 'csc.exe'
}
if (-not (Test-Path -LiteralPath $csc)) {
    throw 'csc.exe from .NET Framework 4.x was not found. Enable .NET Framework 4.8 first.'
}

$obj = Join-Path $root 'obj'
$src = Join-Path $root 'src'
$out = Join-Path $root 'EnglishReader.exe'
$log = Join-Path $obj 'build-log.txt'
if ($Clean -and (Test-Path -LiteralPath $obj)) { Remove-Item -LiteralPath $obj -Recurse -Force }
New-Item -ItemType Directory -Path $obj -Force | Out-Null

$sources = Get-ChildItem -LiteralPath $src -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }
if (-not $sources -or $sources.Count -eq 0) { throw 'No C# source files found in src.' }

$arguments = @(
    '/nologo',
    '/noconfig',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/debug-',
    '/codepage:65001',
    '/warn:4',
    '/utf8output',
    ('/win32manifest:' + (Join-Path $root 'app.manifest')),
    ('/out:' + $out),
    '/reference:System.dll',
    '/reference:System.Core.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Web.Extensions.dll',
    ('/reference:' + (Join-Path $frameworkDir 'WPF\System.Speech.dll'))
) + $sources

$quoted = $arguments | ForEach-Object {
    if ($_ -match '[\s"]') { '"' + ($_ -replace '"','\"') + '"' } else { $_ }
}
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $csc
$psi.Arguments = ($quoted -join ' ')
$psi.UseShellExecute = $false
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.CreateNoWindow = $true
$psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
$psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
$process = [System.Diagnostics.Process]::Start($psi)
$stdout = $process.StandardOutput.ReadToEnd()
$stderr = $process.StandardError.ReadToEnd()
$process.WaitForExit()
$text = ($stdout + "`r`n" + $stderr).Trim()
if ($text) { $text | Set-Content -LiteralPath $log -Encoding UTF8 } else { Set-Content -LiteralPath $log -Value 'Build succeeded with no diagnostics.' -Encoding UTF8 }
if ($stdout) { Write-Output $stdout.TrimEnd() }
if ($stderr) { Write-Output $stderr.TrimEnd() }
if ($process.ExitCode -ne 0) {
    Write-Output ("BUILD FAILED (exit " + $process.ExitCode + ")")
    exit $process.ExitCode
}
$info = Get-Item -LiteralPath $out
Write-Output ("BUILD OK: " + $out + " (" + $info.Length + " bytes)")
