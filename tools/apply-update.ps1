# Applies the staged Squall build. Waits for the running Squall to close, backs up the files it replaces
# (Squall.exe, the DLLs, web\ and src\) into backups\<old build>\, copies next\build (exe and DLLs), next\web and next\src
# into the Squall folder, and starts Squall again. team.json is never copied, and if a copy fails the backup is put back.
# A one-exe build (next\build\one-exe.txt, 1 Dec) copies only the exe and src; the old DLLs and web\ move into the backup.
# Every step goes to %APPDATA%\Squall\update.log and to the output. -DryRun prints the plan and changes nothing.
# Squall starts this from its "Restart" button on the update chip; it never applies an update by itself.
param(
  [Parameter(Mandatory = $true)][string]$Root,
  [int]$ProcessId = 0,
  [string]$OldBuild = 'unknown',
  [switch]$Minimized,
  [string]$WindowState = '',
  [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
$logDir = Join-Path $env:APPDATA 'Squall'
if (-not (Test-Path $logDir)) { try { New-Item -ItemType Directory -Path $logDir -Force | Out-Null } catch { } }
$logFile = Join-Path $logDir 'update.log'
$tag = ''
if ($DryRun) { $tag = ' (dry run)' }

function Say([string]$text) {
  $line = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + '  ' + $text
  Write-Output $line
  if (-not $DryRun) { try { Add-Content -Path $logFile -Value $line -Encoding UTF8 } catch { } }
}

$stageBuild = Join-Path $Root 'next\build'
$stageWeb = Join-Path $Root 'next\build\web'   # the tested copy (next\web may already hold newer, untested work)
$stageSrc = Join-Path $Root 'next\src'
$oneExe = Test-Path (Join-Path $stageBuild 'one-exe.txt')   # the page and the WebView2 files are inside the exe (1 Dec): no web folder or DLL beside it
$exe = Join-Path $Root 'Squall.exe'
$oldExe = Join-Path $Root 'Tempest.exe'   # the app's name until 19 Oct 2026: moved into the backup once Squall.exe is in
$backup = Join-Path $Root ('backups\' + $OldBuild)
if (Test-Path $backup) { $backup = $backup + '-' + (Get-Date -Format 'HHmmss') }

$style = 'Normal'
if ($WindowState -ne '') { $style = $WindowState } elseif ($Minimized) { $style = 'Minimized' }
function StartSquall() {
  if ($DryRun) { Say ('start: ' + $exe + ' (' + $style + ', not started in a dry run)'); return }
  if (-not (Test-Path $exe)) { Say ('start: no ' + $exe); return }
  Say ('start: ' + $exe + ' (' + $style + ')')
  Start-Process -FilePath $exe -WorkingDirectory $Root -WindowStyle $style
}

Say ('update: old build ' + $OldBuild + ', folder ' + $Root + $tag)

# 1. the staged build has to be there before Squall is touched
$needed = @((Join-Path $stageBuild 'Squall.exe'), $stageSrc)
if (-not $oneExe) { $needed += $stageWeb }
foreach ($n in $needed) {
  if (-not (Test-Path $n)) { Say ('stop: missing ' + $n + ', so nothing was changed'); exit 1 }
}

# 2. wait for the running Squall to close (it saves its state on the way out)
if ($ProcessId -gt 0) {
  $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
  if ($p) {
    Say ('wait: Squall (pid ' + $ProcessId + ') is closing')
    if (-not $DryRun) {
      if (-not $p.WaitForExit(60000)) { Say 'stop: Squall did not close within 60 s, so nothing was changed'; exit 1 }
    }
  }
  Say ('wait: pid ' + $ProcessId + ' has closed')
}

# 3. back up what gets replaced
function Backup-Item([string]$path) {
  if (-not (Test-Path $path)) { Say ('backup skipped (not there): ' + $path); return }
  Say ('backup ' + (Split-Path $path -Leaf) + ' -> ' + $backup)
  if (-not $DryRun) {
    if (-not (Test-Path $backup)) { New-Item -ItemType Directory -Path $backup -Force | Out-Null }
    Copy-Item -Path $path -Destination $backup -Recurse -Force
  }
}
try {
  Backup-Item $exe
  Backup-Item $oldExe
  # one exe: the DLLs and web\ are moved (not copied) into the backup once the new exe is in (step 4)
  if (-not $oneExe) {
    Get-ChildItem -Path $Root -Filter '*.dll' -File | ForEach-Object { Backup-Item $_.FullName }
    Backup-Item (Join-Path $Root 'web')
  }
  Backup-Item (Join-Path $Root 'src')
  # src.sha too (4 Nov 2026): a failed update used to leave the NEW src.sha beside the OLD exe, so the old exe restarted, called the staged build "page only", applied just its page and recorded it as installed
  Backup-Item (Join-Path $Root 'src.sha')
}
catch {
  # nothing has been changed yet: Squall must not be left closed (1 Dec: a held file stopped the backup and the app stayed shut)
  Say ('error: the backup failed (' + $_.Exception.Message + '), so nothing was changed')
  StartSquall
  exit 1
}

# 4. copy the staged build in (exe and DLLs from next\build, then the web and src folders)
function Copy-Staged([string]$from, [string]$to) {
  Say ('copy ' + $from + ' -> ' + $to)
  if (-not $DryRun) { Copy-Item -Path $from -Destination $to -Force }
}
function Copy-Folder([string]$from, [string]$to) {
  Say ('copy ' + $from + ' -> ' + $to)
  if (-not $DryRun) {
    if (-not (Test-Path $to)) { New-Item -ItemType Directory -Path $to -Force | Out-Null }
    Copy-Item -Path (Join-Path $from '*') -Destination $to -Recurse -Force
  }
}
# a loose file the new exe carries inside itself now goes into the backup. A folder still held for a moment after the close is retried;
# if it never lets go it stays (harmless: the new exe does not use it)
function Move-Away([string]$path) {
  if (-not (Test-Path $path)) { return }
  Say ('move ' + (Split-Path $path -Leaf) + ' -> ' + $backup + ' (it is inside Squall.exe now)')
  if ($DryRun) { return }
  if (-not (Test-Path $backup)) { New-Item -ItemType Directory -Path $backup -Force | Out-Null }
  $why = ''
  for ($k = 0; $k -lt 30; $k++) {
    try { Move-Item -Path $path -Destination (Join-Path $backup (Split-Path $path -Leaf)) -Force; return }
    catch { $why = $_.Exception.Message; Start-Sleep -Seconds 2 }
  }
  Say ('note: ' + (Split-Path $path -Leaf) + ' stays where it is (' + $why + ')')
}
$applied = $true
try {
  Get-ChildItem -Path $stageBuild -File | Where-Object { $_.Extension -eq '.exe' -or (-not $oneExe -and $_.Extension -eq '.dll') } | ForEach-Object {
    Copy-Staged $_.FullName (Join-Path $Root $_.Name)
  }
  if (-not $oneExe) { Copy-Folder $stageWeb (Join-Path $Root 'web') }
  Copy-Folder $stageSrc (Join-Path $Root 'src')
  # the C# fingerprint of the build now running: a later build with the same one updates in place, without a restart (App.cs WebOnlyUpdate)
  $sha = Join-Path $stageBuild 'src.sha'
  if (Test-Path $sha) { Copy-Staged $sha (Join-Path $Root 'src.sha') }
  $webBuild = Join-Path $Root 'web\build.txt'
  # cosmetic: a stale stamp there is never newer than the new exe's, so a failure here must not undo a good update (4 Nov 2026: "Stream was not readable" from Set-Content did exactly that)
  if (-not $oneExe -and (Test-Path $webBuild) -and -not $DryRun) { try { [IO.File]::WriteAllText($webBuild, ''); Say 'emptied web\build.txt (the exe carries the build stamp again)' } catch { Say ('note: could not empty web\build.txt (' + $_.Exception.Message + '); harmless, the new exe is newer than the stamp in it') } }
  Say 'skip team.json (never copied by an update)'
  if ((Test-Path $oldExe) -and (Test-Path $exe) -and -not $DryRun) { Move-Item -Path $oldExe -Destination (Join-Path $backup 'Tempest.exe') -Force; Say 'moved the old Tempest.exe into the backup (the app is Squall.exe now)' }
  if ($oneExe) {
    Get-ChildItem -Path $Root -Filter '*.dll' -File | ForEach-Object { Move-Away $_.FullName }
    Move-Away (Join-Path $Root 'web')
  }
}
catch {
  $applied = $false
  Say ('error: ' + $_.Exception.Message)
  Say 'restore: putting the backed-up files back'
  if (-not $DryRun) {
    try {
      Get-ChildItem -Path $backup -File -ErrorAction SilentlyContinue | ForEach-Object { Copy-Item -Path $_.FullName -Destination $Root -Force }
      if (Test-Path (Join-Path $backup 'web')) { New-Item -ItemType Directory -Path (Join-Path $Root 'web') -Force | Out-Null; Copy-Item -Path (Join-Path $backup 'web\*') -Destination (Join-Path $Root 'web') -Recurse -Force }
      if (Test-Path (Join-Path $backup 'src')) { Copy-Item -Path (Join-Path $backup 'src\*') -Destination (Join-Path $Root 'src') -Recurse -Force }
      Say 'restore: done'
    }
    catch { Say ('restore failed: ' + $_.Exception.Message + ' (the backup is in ' + $backup + ')') }
  }
}

# 5. record what was applied (Squall shows "Updated to build X" once), then start Squall again in the window state it had
if ($applied -and -not $DryRun) {
  $newBuild = ''
  try { $newBuild = [string]((Get-Content (Join-Path $Root 'next\ready.json') -Raw | ConvertFrom-Json).build) } catch { }
  if ($newBuild -ne '') {
    $rec = @{ build = $newBuild; from = $OldBuild; at = (Get-Date -Format 'yyyy-MM-ddTHH:mm:ss'); shown = $false }
    Set-Content -Path (Join-Path $Root 'next\applied.json') -Value ($rec | ConvertTo-Json -Compress) -Encoding UTF8
    Say ('applied: build ' + $newBuild + ' recorded in next\applied.json')
  } else { Say 'applied: could not read the new build stamp, so nothing was recorded' }
}
if ($applied -and $DryRun) { Say 'applied: would record the new build in next\applied.json' }
StartSquall
if ($applied) { Say 'update: done' } else { Say 'update: the old build was put back' }
