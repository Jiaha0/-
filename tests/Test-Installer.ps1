# Run only on a disposable Windows runner, never against a user's working copy.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This test requires a GitHub-hosted Windows runner.'
}
$msi = (Resolve-Path 'downloads\QuickSnip-1.1.1-x64.msi').Path
$path = Join-Path $env:LOCALAPPDATA 'Programs\QuickSnip\截图.exe'
$menu = Join-Path ([Environment]::GetFolderPath('Programs')) '截图.lnk'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function Get-SnipStartup {
    if (Test-Path -LiteralPath $run) { (Get-Item -LiteralPath $run).GetValue('截图') }
}
function Invoke-InstallerCheck([string]$action) {
    $log = Join-Path $env:RUNNER_TEMP "quick-snip-$action.log"
    $params = '/{0} "{1}" /qn /norestart /L*v "{2}"' -f $action,$msi,$log
    $p = Start-Process -FilePath 'msiexec.exe' -ArgumentList $params -Wait -PassThru -WindowStyle Hidden
    if ($p.ExitCode -ne 0) {
        Select-String -LiteralPath $log -Pattern 'Return value 3' -Context 6,0
        throw "Windows Installer failed with exit code $($p.ExitCode)."
    }
}
if ((Test-Path -LiteralPath $path) -or (Test-Path -LiteralPath $menu) -or (Get-SnipStartup)) { throw 'Test environment is not empty.' }
Invoke-InstallerCheck 'i'
try {
    if ((Get-FileHash -LiteralPath $path).Hash -ne (Get-FileHash -LiteralPath 'build\截图.exe').Hash) { throw 'Installed file differs.' }
    if ((Get-SnipStartup) -ne ('"' + $path + '" --startup')) { throw 'Invalid startup registration.' }
    if (!(Test-Path -LiteralPath $menu)) { throw 'Cannot find the Start menu shortcut.' }
  # The scripting host's shortcut API is sensitive to the system ANSI codepage.
  # Read the Unicode path through the Windows shell, including on English hosts.
  $shell = New-Object -ComObject Shell.Application
  $folder = $shell.NameSpace((Split-Path -Parent $menu))
  $link = $folder.ParseName((Split-Path -Leaf $menu))
  $target = $link.GetLink.Path
  Write-Host "Start menu target = $target, expected = $path"
  if (!$target -or !(Test-Path -LiteralPath $target -PathType Leaf)) { throw 'Broken shortcut target.' }
  if (![IO.File]::Exists($path) -or !((Get-Item -LiteralPath $target).FullName -eq (Get-Item -LiteralPath $path).FullName)) {
    throw 'Unexpected shortcut target.'
  }
    Write-Host 'Verified executable, startup command and Start menu shortcut.'
} finally {
    Invoke-InstallerCheck 'x'
}
if ((Test-Path -LiteralPath $path) -or (Test-Path -LiteralPath $menu) -or (Get-SnipStartup)) { throw 'Removal incomplete.' }
Write-Host 'Verified removal.'
