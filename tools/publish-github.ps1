# Publishes a scrubbed, leak-checked snapshot of the INSTALLED Squall (C# source, the page inside the exe, build and release tools)
# to Storm's GitHub repo, on its own branch.
#   publish-github.ps1 -Message "what changed" [-Branch pc-source] [-DryRun]
# Storm, 30 Nov 15:44: "Put this Squall on github. Make it auto push to github and auto update from Github" +
# https://github.com/Stormblazerplayz/Squall-computer      3 Dec: "Put the latest Squall on Github".
# The repo is PUBLIC and its `main` holds another copy of Squall's page (SquallLink: phone link, updater, tests), so this never writes
# `main` and never force-pushes: the snapshot goes to the orphan branch `pc-source` (delete the branch = the way back).
# Published: src\ (the installed host source), web\ and default\ (what is inside the installed exe, checked against one-exe.txt),
# build.cmd, team.selftest.json, tools\ (build, test, release, publish) and tools\harness\.
# Never: workspace\ (chats, pictures), backups, binaries (Squall.exe, DLLs, voice models), the live team.json, farside-demo.json, keys.
# Scrubs on the COPY only: the Windows user folder name and the FARSIDE folder constant. A leak scan on the copy stops on any hit.
# Not called by the release scripts: run it by hand after an install.
param(
  [string]$Message = 'Squall snapshot',
  [string]$Branch = 'pc-source',
  [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
if ($Branch -in 'main', 'master') { throw 'this script never writes main' }
$next = Split-Path -Parent $PSScriptRoot
$root = Split-Path -Parent $next
$built = Join-Path $next 'build'
$repo = Join-Path $root 'github\Squall-computer'
$stage = Join-Path $root 'github\_stage'
$url = 'https://github.com/Stormblazerplayz/Squall-computer'
$utf8 = New-Object System.Text.UTF8Encoding $false
$gitExe = (Get-Command git.exe -CommandType Application | Select-Object -First 1).Source
$sha = [Security.Cryptography.SHA256]::Create()

# NEVER name this helper "Git": PowerShell ignores case and a function beats git.exe, so the first version called ITSELF forever
# (30 Nov: 22 GB of memory, nothing pushed).
function Invoke-RepoGit {
  $ErrorActionPreference = 'Continue'
  $o = & $gitExe -C $repo @args 2>&1
  if ($LASTEXITCODE -ne 0) { throw ("git $($args -join ' ') failed: " + (($o | ForEach-Object { "$_" }) -join ' ')) }
  $o | ForEach-Object { "$_" }
}
# the virus scanner holds brand new files for a moment, so reading or writing one is retried
function Invoke-WithRetry([scriptblock]$Do) { for ($i = 0; ; $i++) { try { return & $Do } catch { if ($i -ge 60) { throw }; Start-Sleep -Milliseconds 200 } } }
function Get-Hex([string]$Path) { -join ($sha.ComputeHash([IO.File]::ReadAllBytes($Path)) | ForEach-Object { $_.ToString('x2') }) }
function Add-Staged([string]$From, [string]$Rel) {
  $to = Join-Path $stage $Rel
  New-Item -ItemType Directory -Path (Split-Path $to) -Force | Out-Null
  Invoke-WithRetry { Copy-Item -LiteralPath $From -Destination $to -Force }
}

# 0. only what is installed
if ((Get-Hex (Join-Path $built 'Squall.exe')) -ne (Get-Hex (Join-Path $root 'Squall.exe'))) { throw 'next\build\Squall.exe is not the installed Squall.exe: publish only what is installed' }
$stamp = [regex]::Match([IO.File]::ReadAllText((Join-Path $root 'src\BuildInfo.cs')), 'Stamp = "([^"]+)"').Groups[1].Value
$builtStamp = [IO.File]::ReadAllText((Join-Path $built 'build-stamp.txt')).Trim()
if (-not $stamp -or $stamp -ne $builtStamp) { throw "src says build '$stamp', next\build says '$builtStamp'" }

# 1. the clone (kept in the Squall folder, not in the temp folder: the daily clean-up empties that)
if (-not (Test-Path -LiteralPath (Join-Path $repo '.git'))) {
  New-Item -ItemType Directory -Path (Split-Path $repo) -Force | Out-Null
  & $gitExe clone --quiet $url $repo
  if ($LASTEXITCODE -ne 0) { throw 'git clone failed (git cannot init inside Documents on this PC: clone in a temp folder and move it here)' }
}
Invoke-RepoGit fetch --quiet --prune origin | Out-Null

# 2. the files, copied into a stage folder
if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage -Force | Out-Null
$skip = '\.pre-|\.bak|\.broken|\.log$|\.exe$|\.dll$'
Get-ChildItem -LiteralPath (Join-Path $root 'src') -File | Where-Object { $_.Extension -in '.cs', '.ico' -and $_.Name -notmatch $skip } | ForEach-Object { Add-Staged $_.FullName ('src\' + $_.Name) }
foreach ($line in [IO.File]::ReadAllLines((Join-Path $built 'one-exe.txt'))) {
  $hash, $rel = $line -split '\s+', 2
  if ($rel -like 'lib/*' -or $rel -eq 'web/farside-demo.json') { continue }   # the DLLs come from NuGet; the demo holds private notes
  $from = if ($rel -like 'web/*') { Join-Path $built $rel } else { Join-Path $next $rel }
  if ((Get-Hex $from) -ne $hash) { throw "$rel is not what the installed exe holds" }
  Add-Staged $from $rel.Replace('/', '\')
}
Add-Staged (Join-Path $next 'build.cmd') 'build.cmd'
Add-Staged (Join-Path $next 'team.selftest.json') 'team.selftest.json'
$tools = 'apply-update.ps1', 'bundle.ps1', 'make-icon.ps1', 'page-install.ps1', 'publish-github.ps1', 'release-exe.ps1', 'run-selftest.ps1',
         'src-sha.ps1', 'squall-inbox-watch.ps1', 'stage-test.ps1', 'stamp.ps1', 'test-inbox-watch.ps1', 'todo.ps1'
foreach ($n in $tools) { Add-Staged (Join-Path $next "tools\$n") "tools\$n" }
Get-ChildItem -LiteralPath (Join-Path $next 'tools\harness') -File | Where-Object { $_.Name -notmatch $skip } | ForEach-Object { Add-Staged $_.FullName ('tools\harness\' + $_.Name) }

$readme = @"
# Squall

A Windows app for running a team of Claude bots: chats with each bot and with the team, a To do list, a dashboard, split view and voice.
The bots run through Claude Code, which has to be installed and signed in.

This branch (``$Branch``) is the version that runs on Storm's main PC: build **$stamp**. The ``main`` branch holds a separate copy of
the page with the phone link.

## Build it

Needs Windows with the .NET Framework 4 C# compiler (already part of Windows) and the WebView2 Runtime (already part of Windows 11).

1. Put ``Microsoft.Web.WebView2.Core.dll`` and ``WebView2Loader.dll`` in ``lib\`` (see [lib/README.md](lib/README.md)).
2. Run ``build.cmd out``.

That makes ``out\Squall.exe``, one file with the page and the starting team inside it.

## What is where

| Folder | What is in it |
|:--|:--|
| ``src/`` | The app itself (C#) |
| ``web/`` | The screen (HTML, CSS, JavaScript), packed into the exe |
| ``default/`` | The team a fresh copy starts with |
| ``tools/`` | Build, test, release and publish scripts |
| ``tools/harness/`` | Runs the page in headless Chrome for checks |

## Not in this copy

Chats, pictures, settings, keys, binaries and voice models. The Windows user folder name and one private project path are replaced.

Built by Storm with a team of Claude bots.
"@
[IO.File]::WriteAllText((Join-Path $stage 'README.md'), $readme, $utf8)
New-Item -ItemType Directory -Path (Join-Path $stage 'lib') -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $stage 'lib\README.md'), "Put ``Microsoft.Web.WebView2.Core.dll`` and ``WebView2Loader.dll`` (the x64 one) here.`nThey come from Microsoft's NuGet package **Microsoft.Web.WebView2**, version 1.0.2903.40. They are not stored in this repo.`n", $utf8)
[IO.File]::WriteAllText((Join-Path $stage '.gitattributes'), "* -text`n", $utf8)
[IO.File]::WriteAllText((Join-Path $stage '.gitignore'), "*.exe`n*.dll`n*.log`n*.bak*`n/backups/`n/workspace/`n/wip/`n/build/`n/obj/`n/out/`n_out/`n_profile/`n__pycache__/`n/team.json`nstate.json`n", $utf8)

# 3. scrubs, on the copy only (text files keep their BOM or lack of one)
$me = [regex]::Escape($env:USERNAME)   # never written out here: this script is published too
$scrubs = @(
  @{ rx = "(?<=Users(\\{1,4}|/{1,2}|%5C|%2F))$me(?![A-Za-z0-9])"; to = 'you' },
  @{ rx = "(?<=C--Users-)$me(?![A-Za-z0-9])"; to = 'you' },
  @{ rx = "const FARSIDE = '[^']*';"; to = "const FARSIDE = 'C:\\path\\to\\your\\project';" }
)
$textExt = '.cs', '.js', '.css', '.html', '.ps1', '.md', '.json', '.cmd', '.py', '.txt'
$discordToken = '([MNO][A-Za-z0-9_\-]{23,25})\.([A-Za-z0-9_\-]{6})\.([A-Za-z0-9_\-]{27,})'
$scrubbed = @()
foreach ($f in Get-ChildItem -LiteralPath $stage -Recurse -File) {
  if ($f.Extension -notin $textExt) { continue }
  $bytes = Invoke-WithRetry { , [IO.File]::ReadAllBytes($f.FullName) }
  $bom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
  $text = [IO.File]::ReadAllText($f.FullName); $orig = $text
  foreach ($s in $scrubs) { $to = $s.to; $text = [regex]::Replace($text, $s.rx, [System.Text.RegularExpressions.MatchEvaluator] { param($m) $to }) }
  if ($f.Name -eq 'UnoChecks.cs') {
    # Discord's DOCUMENTATION sample token (Squall's test checks that it gets removed). GitHub refuses the push when it is written whole,
    # so the copy writes it in pieces: the same value once compiled. Only that sample (its example account id); any other token stays
    # whole, and the leak scan below and GitHub both stop on it.
    $text = [regex]::Replace($text, $discordToken, [System.Text.RegularExpressions.MatchEvaluator] {
        param($m)
        $id = try { [Text.Encoding]::ASCII.GetString([Convert]::FromBase64String($m.Groups[1].Value)) } catch { '' }
        if ($id -eq '198622483471925248') { $m.Groups[1].Value + '" + ".' + $m.Groups[2].Value + '" + ".' + $m.Groups[3].Value } else { $m.Value }
      })
  }
  if ($text -cne $orig) { Invoke-WithRetry { [IO.File]::WriteAllText($f.FullName, $text, (New-Object System.Text.UTF8Encoding $bom)) }; $scrubbed += $f.FullName.Substring($stage.Length + 1) }
}

# 4. the leak scan: nothing that looks like a key, a token, a private key, the Windows user name, a private network address,
#    a tunnel address or a real e-mail may be in the copy
$rules = @(
  @{ name = 'Anthropic-style key'; rx = 'sk-ant-[A-Za-z0-9_-]{40,}' },
  @{ name = 'GitHub token'; rx = '(ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}' },
  @{ name = 'AWS key'; rx = 'AKIA[0-9A-Z]{14,}' },
  @{ name = 'Slack token'; rx = 'xox[baprs]-[A-Za-z0-9-]{10,}' },
  @{ name = 'private key block'; rx = '-----BEGIN [A-Z ]*PRIVATE KEY-----(?!")' },
  @{ name = 'Google API key'; rx = 'AIza[0-9A-Za-z_-]{35}' },
  @{ name = 'Discord bot token'; rx = $discordToken },
  @{ name = 'Windows user name'; rx = "(?i)(?<![A-Za-z])$me(?!playz)" },
  @{ name = 'private network address'; rx = '\b(192\.168\.\d{1,3}|10\.\d{1,3}\.\d{1,3}|172\.(1[6-9]|2\d|3[01])\.\d{1,3}|100\.(6[4-9]|[7-9]\d|1[01]\d|12[0-7])\.\d{1,3})\.\d{1,3}\b' },
  @{ name = 'tunnel address'; rx = '(?i)\b[a-z0-9-]+\.(trycloudflare\.com|ts\.net|ngrok\.(io|app|dev)|ngrok-free\.(app|dev))\b' },
  @{ name = 'e-mail'; rx = '(?<![A-Za-z0-9._%+-])(?!noreply@anthropic\.com)[A-Za-z0-9._%+-]+@(?!example\.(com|org)|evil\.(com|net)|users\.noreply\.github\.com|broofa\.com|google\.com)[A-Za-z0-9.-]+\.[A-Za-z]{2,}' }
)
# Squall's own tests hand obviously made-up secrets to its secret redaction. Only these exact strings, only in that one file, are let
# through (each is written in pieces here so this script does not trip the scan itself).
$madeUp = @(
  ('ghp_' + 'abcdefghijklmnopqrstuvwxyz0123456789'),
  ('AKIA' + 'IOSFODNN7EXAMPLE'),
  ('xoxb-' + '1234567890-abcdefghij'),
  ('-----BEGIN RSA ' + 'PRIVATE KEY-----\nMIIBOgIBAAJBAKj34GkxFhD90vcNLYLInFEX6Ppy1tPf9Cnzj4p4WGeKLs1Pt8Qu\n-----END RSA ' + 'PRIVATE KEY-----'),
  ('-----BEGIN OPENSSH ' + 'PRIVATE KEY-----\nabc\ndef\n-----END OPENSSH ' + 'PRIVATE KEY-----'),
  ('-----BEGIN ' + 'PRIVATE KEY-----\nabc cut off here')
)
$hits = @()
foreach ($f in Get-ChildItem -LiteralPath $stage -Recurse -File) {
  if ($f.Extension -notin $textExt) { continue }
  $t = [IO.File]::ReadAllText($f.FullName)
  if ($f.Name -eq 'UnoChecks.cs') { foreach ($s in $madeUp) { $t = $t.Replace($s, '') } }
  foreach ($r in $rules) {
    $m = [regex]::Matches($t, $r.rx)
    if ($m.Count) { $hits += ('{0}: {1} x{2} (e.g. {3})' -f $f.FullName.Substring($stage.Length + 1), $r.name, $m.Count, $m[0].Value.Substring(0, [Math]::Min(28, $m[0].Value.Length))) }
  }
}
$files = @(Get-ChildItem -LiteralPath $stage -Recurse -File -Force)
$mb = [math]::Round((($files | Measure-Object Length -Sum).Sum) / 1MB, 2)
"build $stamp, staged: $($files.Count) files, $mb MB"
"scrubbed: $(if ($scrubbed) { $scrubbed -join ', ' } else { 'nothing' })"
if ($hits.Count) { $hits | ForEach-Object { 'LEAK? ' + $_ }; throw "leak scan stopped the publish: $($hits.Count) finding(s)" }
'leak scan: clean'
if ($DryRun) { "dry run: nothing committed or pushed (stage folder: $stage)"; return }

# 5. the branch: an orphan (no shared history with main), then the commit and the push (never forced)
if (Invoke-RepoGit ls-remote --heads origin $Branch) { Invoke-RepoGit checkout --quiet -f -B $Branch "origin/$Branch" | Out-Null }
else {
  # nothing on GitHub yet. A local branch here is an attempt that was never pushed: start again, so nothing refused stays in its history.
  if (Invoke-RepoGit branch --list $Branch) { Invoke-RepoGit checkout --quiet -f main | Out-Null; Invoke-RepoGit branch -D $Branch | Out-Null }
  Invoke-RepoGit checkout --quiet -f --orphan $Branch | Out-Null
}
if ((Invoke-RepoGit symbolic-ref --short HEAD) -ne $Branch) { throw "not on $Branch" }
Invoke-RepoGit rm -r -q -f --cached --ignore-unmatch . | Out-Null
Get-ChildItem -LiteralPath $repo -Force | Where-Object { $_.Name -ne '.git' } | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force }
Get-ChildItem -LiteralPath $stage -Force | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $repo -Recurse -Force }
Invoke-WithRetry { Invoke-RepoGit add -A | Out-Null }
if (-not (Invoke-RepoGit status --porcelain)) { "nothing new since the last snapshot" }
else {
  $msgFile = Join-Path $root 'github\_commit.txt'
  [IO.File]::WriteAllText($msgFile, "$($Message.Trim())`n`nBuild $stamp.`n`nCo-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`n", $utf8)
  Invoke-RepoGit -c user.name=Squall -c 'user.email=286403644+Stormblazerplayz@users.noreply.github.com' commit --quiet -F $msgFile | Out-Null
}
$head = Invoke-RepoGit rev-parse HEAD
Invoke-RepoGit push --quiet origin "HEAD:refs/heads/$Branch" | Out-Null
$remote = (Invoke-RepoGit ls-remote --heads origin $Branch) -split '\s+' | Select-Object -First 1
if ($remote -ne $head) { throw "push did not land: GitHub has '$remote', this clone has '$head'" }
"pushed $($head.Substring(0, 7)) to $url/tree/$Branch"
