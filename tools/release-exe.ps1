# Stages the tested wip build, installs it over the running Squall (graceful close) and records it. For a build whose exe CHANGED (C# in next\src);
# a page-only update is page-install.ps1. Run ONCE, after the full self-test of exactly this wip build passed.
#   release-exe.ps1 -Tests "self-test N/N, Uno checks 849/849" -SummaryFile bullets.txt [-WindowState Normal|Minimized] [-HashFile tested-hashes.json]
# What it does: checks the page in wip equals web (and the recorded hashes when -HashFile is given), stages wip -> build (never team.json),
# starts tools\apply-update.ps1 (it waits for Squall to close, backs up exe + web + src to backups\<old build>, copies, starts the new Squall),
# writes ready.json (the card text the new Squall shows once) and closes Squall the way the X button does.
param(
  [Parameter(Mandatory = $true)][string]$Tests,
  [Parameter(Mandatory = $true)][string]$SummaryFile,
  [string]$WindowState = 'Normal',
  [string]$HashFile = '',
  [int]$SquallPid = 0
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$next = Join-Path $root 'next'
$utf8 = New-Object System.Text.UTF8Encoding $false
if ($SquallPid -le 0) { $SquallPid = (Get-Process -Name Squall | Where-Object { $_.Path -eq (Join-Path $root 'Squall.exe') } | Select-Object -First 1).Id }
"squall pid: $SquallPid"
foreach ($f in 'app.js', 'wall.css', 'sidebar.css', 'index.html') { if ((Get-FileHash -LiteralPath (Join-Path $next "web\$f")).Hash -ne (Get-FileHash -LiteralPath (Join-Path $next "wip\web\$f")).Hash) { throw "wip\web\${f} differs from web\${f} (not the tested page)" } }
if ($HashFile) {
  $rec = Get-Content -LiteralPath $HashFile -Raw | ConvertFrom-Json
  foreach ($r in $rec) { if ((Get-FileHash -LiteralPath (Join-Path $next ('wip\web\' + $r.name))).Hash -ne $r.sha) { throw ('wip\web\' + $r.name + ' is not the tested page') } }
  "tested page verified: $(@($rec).Count) files"
}
$stamp = (Get-Item (Join-Path $next 'wip\Squall.exe')).LastWriteTime.ToString('yyyy.MM.dd.HHmm')
# the stamp compiled into the exe (tools\bundle.ps1 writes it): the card and the "Updated" note match on it
$sf = Join-Path $next 'wip\build-stamp.txt'
if (Test-Path -LiteralPath $sf) { $stamp = (Get-Content -LiteralPath $sf -Raw).Trim() }
$old = 'unknown'
try { $old = [string]((Get-Content -LiteralPath (Join-Path $next 'applied.json') -Raw | ConvertFrom-Json).build) } catch { }
"old build: $old  new build: $stamp"
if ((Get-Content -LiteralPath (Join-Path $next 'wip\src.sha') -Raw).Trim() -eq (Get-Content -LiteralPath (Join-Path $root 'src.sha') -Raw).Trim()) { throw 'wip\src.sha equals the live src.sha: the exe did not change, use page-install.ps1' }
# 1. stage (never team.json)
robocopy (Join-Path $next 'wip') (Join-Path $next 'build') /MIR /XF team.json /XD workspace /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE)" }
$h1 = (Get-FileHash -LiteralPath (Join-Path $next 'wip\Squall.exe')).Hash; $h2 = (Get-FileHash -LiteralPath (Join-Path $next 'build\Squall.exe')).Hash
if ($h1 -ne $h2) { throw 'staged exe differs from wip' }
"staged: next\build = wip ($h1)"
# plain .NET strings: Get-Content strings carry PSPath/PSDrive/... properties and ConvertTo-Json writes them as OBJECTS (the update card then said "[object Object]", 30 Nov)
$summary = @([IO.File]::ReadAllLines($SummaryFile, [Text.Encoding]::UTF8) | Where-Object { $_.Trim() } | ForEach-Object { [string]::new($_.ToCharArray()) })
# 2. the installer waits for Squall to close, backs up and copies, then starts the new one
$args2 = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $next 'tools\apply-update.ps1'), '-Root', $root, '-ProcessId', $SquallPid, '-OldBuild', $old, '-WindowState', $WindowState)
$ap = Start-Process -FilePath 'powershell.exe' -ArgumentList $args2 -WindowStyle Hidden -PassThru
"apply-update started (pid $($ap.Id))"
# 3. the card text the new Squall shows once; written right after the close so the old page cannot start its own update
$ready = [ordered]@{ build = $stamp; tests = $Tests; at = (Get-Date -Format 'yyyy-MM-ddTHH:mm:ss'); summary = $summary }
$p = Get-Process -Id $SquallPid -ErrorAction SilentlyContinue
if ($p) { [void]$p.CloseMainWindow(); 'close requested' }
[IO.File]::WriteAllText((Join-Path $next 'ready.json'), ($ready | ConvertTo-Json -Depth 4), $utf8)
'ready.json written'
