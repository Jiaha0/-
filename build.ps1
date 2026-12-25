param([string] $WixBin = $env:WIX, [switch] $AppOnly)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
  $csc = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
  New-Item -ItemType Directory -Path 'build','downloads' -Force | Out-Null
  $source = 'Main.cs','Snip.cs','Bar.cs','Marks.cs','Hotkey.cs','Pin.cs' | ForEach-Object { Join-Path 'src' $_ }
  & $csc /nologo /langversion:5 /codepage:65001 /target:winexe /platform:x64 /optimize+ /win32icon:src\QuickSnip.ico '/out:build\截图.exe' $source
  if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
  if ($AppOnly) { return }
  if (-not $WixBin) { throw 'Specify -WixBin with the location of WiX 3.14.1.' }
  if (Test-Path (Join-Path $WixBin 'bin\candle.exe')) { $WixBin = Join-Path $WixBin 'bin' }
  & (Join-Path $WixBin 'candle.exe') -nologo -arch x64 -out build\QuickSnip.wixobj installer\QuickSnip.wxs
  if ($LASTEXITCODE -ne 0) { throw 'WiX compilation failed.' }
  & (Join-Path $WixBin 'light.exe') -nologo -ext WixUIExtension -cultures:zh-cn -spdb -out downloads\QuickSnip-1.1.1-x64.msi build\QuickSnip.wixobj
  if ($LASTEXITCODE -ne 0) { throw 'MSI linking failed.' }
} finally { Pop-Location }
