# Lists what goes INSIDE Squall.exe (Storm, 1 Dec: "Bro make it one exe for Squall"): the page files of web\ (backups and stray files stay
# out), the two WebView2 files and the starting team (default\team.json). Copies the page into <Out>\web (what the test reads there is what
# the exe holds), writes obj\bundle.rsp for csc, <Out>\one-exe.txt (every bundled file with its hash) and <Out>\build-stamp.txt.
# build.cmd runs it before the compiler. An exe built this way needs no web folder and no DLL beside it.
param([Parameter(Mandatory = $true)][string]$Out)
$ErrorActionPreference = 'Stop'
$n = Split-Path -Parent $PSScriptRoot                                   # the "next" folder
$web = Join-Path $n 'web'
$outDir = if ([IO.Path]::IsPathRooted($Out)) { $Out } else { [IO.Path]::GetFullPath((Join-Path $n $Out)) }
$outWeb = Join-Path $outDir 'web'
$obj = Join-Path $n 'obj'
New-Item -ItemType Directory -Force $outWeb, $obj | Out-Null
$types = '.html', '.js', '.css', '.json', '.svg', '.png', '.jpg', '.ico', '.woff', '.woff2', '.wav', '.mp3'
$page = @(Get-ChildItem -LiteralPath $web -File | Where-Object { $_.Length -gt 0 -and $types -contains $_.Extension -and $_.Name -notmatch '\.pre-|\.bak|\.broken' -and $_.Name -notlike '*[[]*' } | Sort-Object Name)
if (-not ($page.Name -contains 'index.html') -or -not ($page.Name -contains 'app.js')) { throw 'web\ has no index.html or app.js: nothing bundled' }
if ([IO.Path]::GetFullPath($outWeb).TrimEnd('\') -ne [IO.Path]::GetFullPath($web).TrimEnd('\')) {
  foreach ($f in $page) { Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $outWeb $f.Name) -Force }
}
$items = @()
foreach ($f in $page) { $items += , @((Join-Path $outWeb $f.Name), ('web/' + $f.Name)) }
foreach ($d in 'Microsoft.Web.WebView2.Core.dll', 'WebView2Loader.dll') { $items += , @((Join-Path $n "lib\$d"), "lib/$d") }
$items += , @((Join-Path $n 'default\team.json'), 'default/team.json')
$rsp = New-Object Collections.Generic.List[string]
$list = New-Object Collections.Generic.List[string]
# .NET, not Get-FileHash: Windows PowerShell started from PowerShell 7 (build.cmd from my shell) cannot find that one
$sha = [Security.Cryptography.SHA256]::Create()
foreach ($i in $items) {
  if (-not (Test-Path -LiteralPath $i[0])) { throw ('missing, so nothing bundled: ' + $i[0]) }
  $rsp.Add('/resource:"' + $i[0] + '",' + $i[1])
  $list.Add((-join ($sha.ComputeHash([IO.File]::ReadAllBytes($i[0])) | ForEach-Object { $_.ToString('x2') })) + '  ' + $i[1])
}
$utf8 = New-Object Text.UTF8Encoding $false
[IO.File]::WriteAllLines((Join-Path $obj 'bundle.rsp'), $rsp, $utf8)
[IO.File]::WriteAllLines((Join-Path $outDir 'one-exe.txt'), $list, $utf8)
$stamp = [regex]::Match([IO.File]::ReadAllText((Join-Path $n 'src\BuildInfo.cs')), 'Stamp = "([^"]+)"').Groups[1].Value
if ($stamp) { [IO.File]::WriteAllText((Join-Path $outDir 'build-stamp.txt'), $stamp, $utf8) }
"bundled $($items.Count) files ($([int](($items | ForEach-Object { (Get-Item -LiteralPath $_[0]).Length } | Measure-Object -Sum).Sum / 1KB)) KB) for build $stamp"
