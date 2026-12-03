# Installs a tested PAGE-ONLY update (the exe is the one already running) the way Squall's own in-place update does (App.cs ApplyWebOnly),
# then restarts Squall gracefully so the new page loads. Run ONCE, after the full self-test of exactly this page passed.
#   page_install.ps1 -Build 2026.11.30.0715 -Tests "self-test N/N ..." -SummaryFile bullets.txt [-WindowState Normal|Minimized] [-HashFile tested-hashes.json]
param(
  [Parameter(Mandatory = $true)][string]$Build,
  [Parameter(Mandatory = $true)][string]$Tests,
  [Parameter(Mandatory = $true)][string]$SummaryFile,
  [string]$WindowState = 'Normal',
  [string]$HashFile = ''
)
$ErrorActionPreference = 'Stop'
$root = 'C:\Users\you\Documents\Projects\Squall'
$next = Join-Path $root 'next'
$utf8 = New-Object System.Text.UTF8Encoding $false; if (Test-Path -LiteralPath (Join-Path $next 'wip\one-exe.txt')) { throw 'Squall is one exe now (1 Dec): the page is inside it, so every update goes through release-exe.ps1' }
$sq = Get-Process -Name Squall -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $root 'Squall.exe') } | Select-Object -First 1
if (-not $sq) { throw 'Squall is not running from its folder' }
$SquallPid = $sq.Id
"squall pid: $SquallPid"

# the staged exe must be the running exe's C# (same src.sha), or this is not a page-only update
$wipSha = (Get-Content -LiteralPath (Join-Path $next 'wip\src.sha') -Raw).Trim()
$liveSha = (Get-Content -LiteralPath (Join-Path $root 'src.sha') -Raw).Trim()
if ($wipSha -ne $liveSha) { throw 'wip\src.sha differs from the live src.sha: this is not a page-only update' }
if ((Get-FileHash -LiteralPath (Join-Path $next 'wip\Squall.exe')).Hash -ne (Get-FileHash -LiteralPath (Join-Path $root 'Squall.exe')).Hash) { throw 'wip\Squall.exe is not the running exe' }

# the page being staged is exactly the page that was tested (hashes recorded when the test started)
if ($HashFile) {
  $rec = Get-Content -LiteralPath $HashFile -Raw | ConvertFrom-Json
  foreach ($r in $rec) {
    $p = Join-Path $next ('wip\web\' + $r.name)
    if ((Get-FileHash -LiteralPath $p).Hash -ne $r.sha) { throw ('wip\web\' + $r.name + ' is not the tested page') }
  }
  "tested page verified: $(@($rec).Count) files"
}

# 1. stage (never team.json)
robocopy (Join-Path $next 'wip') (Join-Path $next 'build') /MIR /XF team.json /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE)" }
if ((Get-FileHash -LiteralPath (Join-Path $next 'wip\Squall.exe')).Hash -ne (Get-FileHash -LiteralPath (Join-Path $next 'build\Squall.exe')).Hash) { throw 'staged exe differs from wip' }
"staged: next\build = wip"

# 2. the card text the new Squall shows once
# plain .NET strings: Get-Content strings carry PSPath/PSDrive/... properties and ConvertTo-Json writes them as OBJECTS (the update card then said "[object Object]", 30 Nov)
$summary = @([IO.File]::ReadAllLines($SummaryFile, [Text.Encoding]::UTF8) | Where-Object { $_.Trim() } | ForEach-Object { [string]::new($_.ToCharArray()) })
$old = 'unknown'
try { $old = [string]((Get-Content -LiteralPath (Join-Path $next 'applied.json') -Raw | ConvertFrom-Json).build) } catch { }
$ready = [ordered]@{ build = $Build; tests = $Tests; at = (Get-Date -Format 'yyyy-MM-ddTHH:mm:ss'); summary = $summary }
"old build: $old  new build: $Build"

# 3. close Squall the way the X button does (it saves its state on the way out), wait for it
[void]$sq.CloseMainWindow()
if (-not $sq.WaitForExit(60000)) { throw 'Squall did not close within 60 s, nothing was changed' }
'squall closed'
[IO.File]::WriteAllText((Join-Path $next 'ready.json'), ($ready | ConvertTo-Json -Depth 4), $utf8)

# 4. put the page in place (the old one backed up first), the way ApplyWebOnly does
$web = Join-Path $root 'web'
$staged = Join-Path $next 'build\web'
$backup = Join-Path $root ('backups\' + $old + '-web')
if (Test-Path -LiteralPath $backup) { $backup = $backup + '-' + (Get-Date -Format 'HHmmss') }
New-Item -ItemType Directory -Path $backup -Force | Out-Null
Copy-Item -Path (Join-Path $web '*') -Destination $backup -Recurse -Force
Copy-Item -Path (Join-Path $staged '*') -Destination $web -Recurse -Force
# the write was refused right after Squall closed (30 Nov 07:04, and again 15:43: "Access ... build.txt is denied", gone after a few seconds to a minute): try for a minute.
# If it never lets go, Squall is still started (the app must not stay closed) and the build file is left for a later hand write.
$wrote = $false
for ($k = 0; $k -lt 40 -and -not $wrote; $k++) {
  try { [IO.File]::WriteAllText((Join-Path $web 'build.txt'), $Build, $utf8); $wrote = $true } catch { [Threading.Thread]::Sleep(1500) }
}
$rec2 = [ordered]@{ build = $Build; from = $old; at = (Get-Date -Format 'yyyy-MM-ddTHH:mm:ss'); shown = $false; inPlace = $true }
[IO.File]::WriteAllText((Join-Path $next 'applied.json'), ($rec2 | ConvertTo-Json -Compress), $utf8)
if ($wrote) { "page installed (backup: $backup)" } else { "WARNING: the page is installed (backup: $backup) but webuild.txt could not be written after 60 s: Squall starts anyway; write the build into webuild.txt by hand once it lets go" }

# 5. start Squall again
Start-Process -FilePath (Join-Path $root 'Squall.exe') -WorkingDirectory $root -WindowStyle $WindowState
"started Squall ($WindowState)"
