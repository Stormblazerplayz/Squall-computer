# Stages next\web into next\wip\web, checks it, builds Squall.exe with it inside (one exe, 1 Dec), records the hashes and runs the full hidden self-test.
#   stage-test.ps1 -Name rel13 [-WhenQuiet]
# -WhenQuiet waits until the PC has been calm (under 55% busy for 20 s in a row, up to 15 minutes) before it starts: the test runs at idle priority while a game
# runs, so a loaded PC starves it and its timing checks fail (30 Nov: rel11 and rel12 died at 212 and 52 checks while a clean-up routine had the CPU at 100%).
# The hashes go to next\tested\tested-<Name>-hashes.json (NOT the temp folder: Storm's daily "Clear safe storage" routine empties it, 30 Nov 16:1x).
param([Parameter(Mandatory = $true)][string]$Name, [switch]$WhenQuiet, [string]$Priority = '')
$ErrorActionPreference = 'Stop'
$n = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$n = Join-Path $n 'next'
if (-not (Test-Path -LiteralPath (Join-Path $n 'web'))) { $n = Split-Path -Parent $PSScriptRoot; $n = Split-Path -Parent $n }
$web = Join-Path $n 'web'; $wip = Join-Path $n 'wip\web'
$tested = Join-Path $n 'tested'; New-Item -ItemType Directory -Path $tested -Force | Out-Null
$skip = { param($f) $f.Name -match '\.pre-|\.bak|\.broken' -or $f.Name -like '*[[]*' }
# 1. every page file of web goes into wip\web (backups, the broken-* copies and the stray empty file stay out)
$copied = @()
foreach ($f in Get-ChildItem -LiteralPath $web -File) {
  if (& $skip $f) { continue }
  $w = Join-Path $wip $f.Name
  if (-not (Test-Path -LiteralPath $w) -or (Get-FileHash -LiteralPath $f.FullName).Hash -ne (Get-FileHash -LiteralPath $w).Hash) { Copy-Item -LiteralPath $f.FullName -Destination $w -Force; $copied += $f.Name }
}
"copied into wip\web: " + ($(if ($copied.Count) { $copied -join ', ' } else { 'nothing' }))
# 2. syntax
& node --check (Join-Path $wip 'app.js'); if ($LASTEXITCODE -ne 0) { throw 'app.js has a syntax error' }
'node syntax OK'
# 3. web == wip\web for every page file
$bad = @()
foreach ($f in Get-ChildItem -LiteralPath $web -File) {
  if (& $skip $f) { continue }
  $w = Join-Path $wip $f.Name
  if (-not (Test-Path -LiteralPath $w) -or (Get-FileHash -LiteralPath $f.FullName).Hash -ne (Get-FileHash -LiteralPath $w).Hash) { $bad += $f.Name }
}
if ($bad.Count) { throw ('wip\web differs from web: ' + ($bad -join ', ')) }
'web == wip\web for every page file'
# 3b. one exe (1 Dec): the page is inside Squall.exe, so it is built here from exactly these files and the record carries the exe too
& (Join-Path $n 'build.cmd') wip; if ($LASTEXITCODE -ne 0) { throw 'build.cmd failed' }
& (Join-Path $n 'tools\src-sha.ps1') -Build wip
# 4. the hashes of what is tested (the install checks the page and the exe against these)
$rec = @(); foreach ($f in Get-ChildItem -LiteralPath $wip -Recurse -File) { $rec += [pscustomobject]@{ name = $f.FullName.Substring($wip.Length + 1); sha = (Get-FileHash -LiteralPath $f.FullName).Hash } }
$rec += [pscustomobject]@{ name = '..\Squall.exe'; sha = (Get-FileHash -LiteralPath (Join-Path $n 'wip\Squall.exe')).Hash }
$out = Join-Path $tested ("tested-$Name-hashes.json")
[IO.File]::WriteAllText($out, ($rec | ConvertTo-Json -Compress), (New-Object System.Text.UTF8Encoding $false))
"recorded $($rec.Count) files -> $out"
# 5. wait for a quiet PC
if ($WhenQuiet) {
  $calm = 0; $t0 = Get-Date
  while ($calm -lt 20 -and ((Get-Date) - $t0).TotalMinutes -lt 15) {
    $busy = (Get-Counter '\Processor(_Total)\% Processor Time' -ErrorAction SilentlyContinue).CounterSamples[0].CookedValue
    if ($busy -lt 55) { $calm += 2 } else { $calm = 0 }
    Start-Sleep -Seconds 2
  }
  "waited $([int]((Get-Date) - $t0).TotalSeconds) s for a quiet PC (calm $calm s)"
}
# 6. the full self-test (hidden, idle priority while a game runs)
& (Join-Path $n 'tools\run-selftest.ps1') -Name $Name -Build wip -Priority $Priority
