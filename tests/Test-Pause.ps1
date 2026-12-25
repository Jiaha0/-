<#
.SYNOPSIS
    Test the tray and shortcut handoff on x64 Windows with .NET Framework.
.DESCRIPTION
    Builds a temporary test program from src/Main.cs and src/Hotkey.cs.
    Uses two short-lived test processes and Ctrl+Alt+Shift+F23. No key
    presses, screen capture, application startup, or registry writes.
.EXAMPLE
    .\tests\Test-Pause.ps1
#>
[CmdletBinding()]
param([string]$SourceDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'src'))

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The x64 .NET Framework C# compiler was not found.'
}
$src = (Resolve-Path -LiteralPath $SourceDir).ProviderPath
$source = Get-Content -LiteralPath (Join-Path $src 'Main.cs') -Raw -Encoding UTF8
$hotkey = Get-Content -LiteralPath (Join-Path $src 'Hotkey.cs') -Raw -Encoding UTF8

# Compile only the tray class. PauseTests.cs supplies the non-visual dependencies.
$start = $source.IndexOf('internal sealed class Tray', [StringComparison]::Ordinal)
$end = $source.IndexOf('internal static class Images', [StringComparison]::Ordinal)
if ($start -lt 0 -or $end -le $start) { throw 'Cannot locate Tray in Main.cs.' }
$tray = $source.Substring($start, $end - $start)
if ($tray -match 'Registry\.|SetValue\(|File\.Write|System\.Windows\.Forms\.(NotifyIcon|MessageBox)') {
    throw 'The tray code has changed. Check test isolation before continuing.'
}
$tray = "using System; using System.Drawing; using System.Windows.Forms; namespace QuickSnip { $tray }"

# Use unique names, preserving the leading W checked by the process scanner.
$id = [Guid]::NewGuid().ToString('N').Substring(0, 8)
$first = "WqsA$id"
$second = "WqsB$id"
$hotkey = $hotkey.Replace('"Weixin', '"' + $first).Replace('"WeChat', '"' + $second)
$hotkey = $hotkey.Replace('Modifiers = 0x4001;', 'Modifiers = 0x4007;')
$hotkey = $hotkey.Replace('Key = 0x41;', 'Key = 0x86;')
if ($hotkey -match '"Weixin|"WeChat|0x4001;|0x41;' -or
    !$hotkey.Contains('Modifiers = 0x4007;') -or !$hotkey.Contains('Key = 0x86;') -or
    !$hotkey.Contains("$first.exe") -or !$hotkey.Contains("$second.exe")) {
    throw 'Cannot isolate the test shortcut or process names.'
}

$dir = Join-Path $PSScriptRoot ".pause-$id"
$trayFile = Join-Path $dir 'Tray.cs'
$keyFile = Join-Path $dir 'Hotkey.cs'
$testFile = Join-Path $PSScriptRoot 'PauseTests.cs'
$icon = Join-Path $src 'QuickSnip.ico'
$runner = Join-Path $dir 'PauseTests.exe'
$peerA = Join-Path $dir "$first.exe"
$peerB = Join-Path $dir "$second.exe"
New-Item -ItemType Directory -Path $dir | Out-Null
try {
    Set-Content -LiteralPath $trayFile -Encoding UTF8 -Value $tray
    Set-Content -LiteralPath $keyFile -Encoding UTF8 -Value $hotkey
    $options = '/nologo', '/langversion:5', '/codepage:65001', '/target:exe', '/platform:x64', '/optimize+'
    & $compiler @options "/win32icon:$icon" "/out:$runner" $keyFile $trayFile $testFile
    if ($LASTEXITCODE -ne 0) { throw 'Could not build the pause tests.' }
    Copy-Item -LiteralPath $runner -Destination $peerA
    Copy-Item -LiteralPath $runner -Destination $peerB
    & $runner $peerA $peerB
    if ($LASTEXITCODE -ne 0) { throw 'Pause tests failed.' }
} finally {
    # Delete only files this run generated. Never recursively delete a directory.
    foreach ($file in $trayFile, $keyFile, $runner, $peerA, $peerB) {
        if (Test-Path -LiteralPath $file -PathType Leaf) { Remove-Item -LiteralPath $file }
    }
    [IO.Directory]::Delete($dir)
}
