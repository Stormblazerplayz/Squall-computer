# Runs Squall's staged self-test once (invisible test copy, never minimized) and prints the result.
#   powershell -NoProfile -ExecutionPolicy Bypass -File next\tools\run-selftest.ps1 -Name mytest -Build wip
#   -Quick: only checks that the page loads without a script error (40 s), for a page-only update. A full run is still best:
#   on 19 Oct a page-only update shipped untested and a stray // froze Storm's Squall at start.
# Run one at a time: a second test copy fights the first over the wip folder. Results land in %TEMP%\squall-selftest\<name>-<HHmm>.
param([string]$Name = 'selftest', [string]$Build = 'wip', [switch]$Quick, [string]$Priority = '')   # -Priority BelowNormal: when a loaded PC starves the Idle default (30 Nov: the PC at 100% CPU, the test never got a slice); a game at Normal priority still wins
$n = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)   # the "next" folder
$out = Join-Path (Join-Path $env:TEMP 'squall-selftest') ($Name + '-' + (Get-Date -Format 'HHmm'))
New-Item -ItemType Directory -Force $out | Out-Null
# nothing may slow a game: the test runs at low priority, and its children (Squall's test copy, WebView2, Whisper) inherit it
$game = @(Get-Process -Name RobloxPlayerBeta, eurotrucks2, amtrucks -ErrorAction SilentlyContinue).Count -gt 0
(Get-Process -Id $PID).PriorityClass = $(if ($Priority) { $Priority } elseif ($game) { 'Idle' } else { 'BelowNormal' })
if ($Priority) { "priority forced: $Priority" } elseif ($game) { 'a game is running: the test runs at idle priority' }
Copy-Item "$n\team.selftest.json" "$n\$Build\team.json" -Force   # every run starts from the clean test team
$t0 = Get-Date
$log = Join-Path $env:APPDATA 'Squall\squall-selftest.log'
$logStart = if (Test-Path $log) { (Get-Item $log).Length } else { 0 }
$p = Start-Process "$n\$Build\Squall.exe" -ArgumentList '--selftest', "`"$out`"" -PassThru
# a script error in the page stops everything at once, so look for one in the first 40 s
for ($k = 0; $k -lt 20 -and -not $p.HasExited; $k++) {
  Start-Sleep -Seconds 2
  if ((Test-Path $log) -and (Get-Item $log).Length -gt $logStart) {
    $fs = [IO.File]::Open($log, 'Open', 'Read', 'ReadWrite'); [void]$fs.Seek($logStart, 'Begin'); $sr = New-Object IO.StreamReader($fs); $new = $sr.ReadToEnd(); $sr.Close()
    $pe = ($new -split "`n") | Where-Object { $_ -match 'page error: Uncaught' } | Select-Object -First 1
    if ($pe) { try { $p.Kill() } catch {}; 'RESULT page script error: ' + $pe.Trim(); return }
  }
}
if ($Quick) { try { if (-not $p.HasExited) { $p.Kill() } } catch {}; 'RESULT page loads without script errors (quick check, 40 s)'; return }
if (-not $p.WaitForExit(2700000)) { $p.Kill(); 'stopped after 2700 s' }
'took {0:N0} s  ({1})' -f ((Get-Date) - $t0).TotalSeconds, $out
if (Test-Path "$out\selftest.json") {
  $j = Get-Content "$out\selftest.json" -Raw | ConvertFrom-Json
  'RESULT pass ' + @($j.checks | Where-Object { $_.ok }).Count + '/' + @($j.checks).Count + '  errors ' + @($j.errors).Count
  $j.checks | Where-Object { -not $_.ok } | ForEach-Object { 'FAIL ' + $_.name + ' [' + $_.info + ']' }
  @($j.errors) | Select-Object -First 5 | ForEach-Object { 'ERR ' + ($_ | Out-String).Trim() }
} else { 'RESULT no selftest.json' }
