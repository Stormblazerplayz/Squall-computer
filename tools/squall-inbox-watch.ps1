# Squall -> this Claude Code session, with no helper session in between.
# Squall writes each message Storm types in a teammate's chat as a file in workspace\inbox\<Agent>\. This script is how that teammate's OWN
# session receives it. Both ways print ONE line per message, "SQUALL[id] from X in chat: text" (new lines in the text become " <br> "), and move
# the file to done\:
#   DOORBELL (-Ring): the way to listen (2 Dec, "Keep improving Squall messaging": "always on, always ready to receive"). Run it as a BACKGROUND
#     COMMAND: it has no time limit, waits quietly, prints every message that waits and ENDS, which wakes the session. The session reads the
#     output file, then starts the doorbell again FIRST. No 30-minute re-arm and no idle wake-ups.
#       powershell -NoProfile -ExecutionPolicy Bypass -File next\tools\squall-inbox-watch.ps1 -Agent Chief -Ring
#     Between two doorbells (and while the session works) a small hidden KEEPER keeps the heartbeat fresh, so Squall keeps showing the session as
#     listening and keeps queueing messages for it. The keeper stops when no doorbell or Monitor has beaten for 10 minutes (so a dead session
#     is shown as not listening within 10 minutes). If a Monitor is running too, the doorbell leaves each message to it for 5 seconds first.
#   MONITOR (no switch): run it as a Monitor tool, one event per message. The harness ends a Monitor after 30 minutes and it then has to be
#     started again by hand, which is why the doorbell is the way to listen.
#   -Ring -BellOnly: the first doorbell (1 Dec): rings and takes nothing, the session then starts a Monitor.
# Files in inbox\<Agent>\: .alive = what Squall reads (younger than 20 s = listening); .monitor / .ring / .keeper = a Monitor / doorbell / keeper runs.
# A message that arrived while nobody listened waits in the folder and is printed first. Squall's own notes (To do nudges, work timer, away, back)
# are only good for a few minutes: one older than 10 minutes is set aside as .stale.
param(
    [Parameter(Mandatory = $true)][string]$Agent,
    [string]$Root = 'C:\Users\you\Documents\Projects\Squall',
    [switch]$Ring,         # the doorbell: prints what waits and ends
    [switch]$BellOnly,     # with -Ring: the 1 Dec doorbell (rings, takes nothing)
    [switch]$Keep,         # the heartbeat keeper (the doorbell starts it by itself)
    [switch]$NoKeeper,     # the doorbell does not start a keeper
    [int]$Grace = 5,       # seconds a message waits for a running Monitor before the doorbell takes it
    [int]$KeepTtl = 600,   # the keeper stops this many seconds after the last doorbell or Monitor beat
    [int]$MaxHours = 8     # the doorbell ends by itself after this long, so a silent hang cannot go unnoticed
)
$ErrorActionPreference = 'Continue'
$Root = $Root.TrimEnd('\')
$utf8 = New-Object System.Text.UTF8Encoding $false
[Console]::OutputEncoding = $utf8
$dir = Join-Path (Join-Path $Root 'workspace\inbox') $Agent
$done = Join-Path $dir 'done'
New-Item -ItemType Directory -Force $dir, $done | Out-Null
$alive = Join-Path $dir '.alive'
$monF = Join-Path $dir '.monitor'
$ringF = Join-Path $dir '.ring'
$keepF = Join-Path $dir '.keeper'
$keepLog = Join-Path $dir 'keeper.log'
$stuck = @{}                    # printed, but could not be moved to done\ yet: never printed twice, moved again later
$script:items = @()
$me = '"' + $PSCommandPath + '"'

function Say($s) { [Console]::Out.WriteLine($s); [Console]::Out.Flush() }
function Touch($p) { try { [IO.File]::WriteAllText($p, (Get-Date).ToString('o'), $utf8) } catch { } }
function Beat { Touch $alive }
function AgeSec($p) { try { if (-not [IO.File]::Exists($p)) { return 1e9 }; return ((Get-Date).ToUniversalTime() - [IO.File]::GetLastWriteTimeUtc($p)).TotalSeconds } catch { return 1e9 } }
# minutes since Squall wrote the message (PowerShell 7 turns the time into a date by itself, Windows PowerShell leaves it as text)
function Age($m) { try { $at = if ($m.at -is [datetime]) { $m.at } else { [datetime]::Parse([string]$m.at, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind) }; return ((Get-Date).ToUniversalTime() - $at.ToUniversalTime()).TotalMinutes } catch { return 0 } }
function Waiting { try { return @([IO.Directory]::GetFiles($dir, '*.json') | Sort-Object) } catch { return @() } }
# the virus scanner can hold a new file for a moment: a read that fails is tried again before the message is given up
function ReadMsg($path) {
    $err = $null
    for ($i = 0; $i -lt 5; $i++) {
        try { $m = [IO.File]::ReadAllText($path, $utf8) | ConvertFrom-Json; if ($null -eq $m) { throw 'the message file is empty' }; return $m } catch { $err = $_; Start-Sleep -Milliseconds 250 }
    }
    throw $err
}
function MoveTo($f, $suffix) {
    for ($i = 0; $i -lt 6; $i++) {
        if (-not [IO.File]::Exists($f)) { return $true }
        try { Move-Item -LiteralPath $f -Destination (Join-Path $done ([IO.Path]::GetFileName($f) + $suffix)) -Force -ErrorAction Stop; return $true } catch { Start-Sleep -Milliseconds 200 }
    }
    return $false
}
# what one waiting file comes to: the line to print ($null = nothing to print) and where the file goes afterwards ('' = done\, .stale, .bad)
function Peek($f) {
    try {
        $m = ReadMsg $f
        if ([string]$m.from -ne 'Storm' -and (Age $m) -gt 10) { return @{ f = $f; line = $null; set = '.stale' } }
        $text = ([string]$m.text) -replace "`r?`n", ' <br> '
        return @{ f = $f; line = ("SQUALL[{0}] from {1} in {2}: {3}" -f $m.id, $m.from, $m.chat, $text); set = '' }
    } catch { return @{ f = $f; line = ("SQUALL-INBOX could not read {0}: {1}" -f [IO.Path]::GetFileName($f), $_.Exception.Message); set = '.bad' } }
}
function Put($it) { if (-not (MoveTo $it.f $it.set)) { $stuck[$it.f] = $it.set } }
function RetryStuck { foreach ($k in @($stuck.Keys)) { if (MoveTo $k $stuck[$k]) { $stuck.Remove($k) } } }
# the files the doorbell may take now: while a Monitor runs it gets the first $Grace seconds of every message
function Collect {
    $mon = (AgeSec $monF) -lt 8
    $list = New-Object System.Collections.ArrayList
    foreach ($f in (Waiting)) {
        if ($stuck.ContainsKey($f)) { continue }
        if ($mon -and (AgeSec $f) -lt $Grace) { continue }
        [void]$list.Add((Peek $f))
    }
    $script:items = $list
}
function WithLine { return @($script:items | Where-Object { $_.line }) }
function KeepNote($s) { try { if ((AgeSec $keepLog) -lt 1e8 -and (New-Object IO.FileInfo $keepLog).Length -gt 20000) { [IO.File]::Delete($keepLog) }; [IO.File]::AppendAllText($keepLog, ((Get-Date).ToString('s') + ' ' + $s + "`r`n"), $utf8) } catch { } }
# the first message must not pay for cold start-up work (on a busy PC the first ConvertFrom-Json alone took 2.3 s)
function Warm {
    try {
        $null = ('{"a":"2026-12-03T03:36:22.1234567Z"}' | ConvertFrom-Json)
        $null = [datetime]::Parse('2026-12-03T03:36:22.1234567Z', [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)
        $null = ("a`r`nb" -replace "`r?`n", ' <br> ')
        $null = ("SQUALL[{0}] from {1} in {2}: {3}" -f 'x', 'y', 'z', 'w')
    } catch { }
}
# a hidden keeper that outlives this doorbell: nothing of ours is attached to it (it gets its own pipes), so it can neither hold the harness nor show a window
function EnsureKeeper {
    if ($NoKeeper) { return }
    if ((AgeSec $keepF) -lt 8) { return }
    try {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = (Get-Process -Id $PID).Path
        $psi.Arguments = ('-NoProfile -ExecutionPolicy Bypass -File {0} -Agent {1} -Root "{2}" -Keep -KeepTtl {3}' -f $me, $Agent, $Root, $KeepTtl)
        $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
        $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
        [void][System.Diagnostics.Process]::Start($psi)
    } catch { }
}

# ---------- the keeper: only keeps .alive young ----------
if ($Keep) {
    $mtx = New-Object System.Threading.Mutex($false, ('Local\SquallKeeper-' + $Agent))
    $got = $false
    try { $got = $mtx.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $got = $true }
    if (-not $got) { exit 0 }
    $t0 = (Get-Date).ToUniversalTime()
    $why = 'ended'
    KeepNote ("keeper up (ttl {0} s)" -f $KeepTtl)
    try {
        while ($true) {
            Beat; Touch $keepF
            $last = $t0
            foreach ($p in @($monF, $ringF)) { try { if ([IO.File]::Exists($p)) { $w = [IO.File]::GetLastWriteTimeUtc($p); if ($w -gt $last) { $last = $w } } } catch { } }
            if (((Get-Date).ToUniversalTime() - $last).TotalSeconds -gt $KeepTtl) { $why = 'no doorbell or Monitor for ' + $KeepTtl + ' s'; break }
            Start-Sleep -Milliseconds 2000
        }
    } finally {
        KeepNote ('keeper ends: ' + $why)
        try { Remove-Item -LiteralPath $keepF -Force -ErrorAction SilentlyContinue } catch { }
        if ((AgeSec $monF) -gt 10 -and (AgeSec $ringF) -gt 10) { try { Remove-Item -LiteralPath $alive -Force -ErrorAction SilentlyContinue } catch { } }
        try { $mtx.ReleaseMutex() } catch { }
    }
    exit 0
}

# ---------- the doorbell ----------
if ($Ring) {
    $tick = 0
    if ($BellOnly) {
        Beat
        while ($true) {
            foreach ($f in (Waiting)) {
                $it = Peek $f
                if (-not $it.line -and $it.set -eq '.stale') { Put $it; continue }
                Say "SQUALL-DOORBELL: a message is waiting for $Agent. Start the inbox Monitor to receive it."
                exit 0
            }
            if (++$tick % 3 -eq 0) { Beat }
            Start-Sleep -Milliseconds 1000
        }
    }
    $t0 = Get-Date
    Beat; Touch $ringF
    Warm
    Say ("SQUALL-DOORBELL up for {0} at {1}: it prints the messages that wait and then ends; start it again at once when it does." -f $Agent, $t0.ToString('HH:mm:ss'))
    $again = 'powershell -NoProfile -ExecutionPolicy Bypass -File {0} -Agent {1} -Ring' -f $me, $Agent
    while ($true) {
        Collect
        if ($script:items.Count -gt 0) {
            if (@(WithLine).Count -gt 0) { Start-Sleep -Milliseconds 800; Collect }   # a burst comes out as ONE wake-up
            $lines = @(WithLine | ForEach-Object { $_.line })
            foreach ($l in $lines) { [Console]::Out.WriteLine($l) }
            [Console]::Out.Flush()
            foreach ($it in $script:items) { Put $it }                               # printed first, moved after: a death in between means twice, never zero times
            if ($lines.Count -gt 0) {
                Say ("SQUALL-DOORBELL: {0} message(s) above. This doorbell has ended: start it again FIRST (background): {1}" -f $lines.Count, $again)
                EnsureKeeper                                                         # the keeper bridges the time until the next doorbell (a no-op when one runs)
                exit 0
            }
        }
        if (++$tick % 3 -eq 0) { Beat; Touch $ringF }
        if ($tick -eq 2 -or $tick % 30 -eq 0) { EnsureKeeper }
        if ($tick % 30 -eq 0) { RetryStuck }
        if (((Get-Date) - $t0).TotalHours -ge $MaxHours) {
            Say ("SQUALL-DOORBELL: nothing came in {0} hours; this is the routine end. Start it again (background): {1}" -f $MaxHours, $again)
            exit 0
        }
        Start-Sleep -Milliseconds 1000
    }
}

# ---------- the Monitor ----------
Say "SQUALL-INBOX listening for $Agent (messages typed in Squall arrive here as SQUALL lines)"
$tick = 0
try {
    Beat; Touch $monF
    Warm
    while ($true) {
        foreach ($f in (Waiting)) {
            if ($stuck.ContainsKey($f)) { continue }
            $it = Peek $f
            if ($it.line) { Say $it.line }
            Put $it
        }
        if (++$tick % 3 -eq 0) { Beat; Touch $monF; RetryStuck }
        Start-Sleep -Milliseconds 1000
    }
} finally {
    try { Remove-Item -LiteralPath $monF -Force -ErrorAction SilentlyContinue } catch { }
    if ((AgeSec $keepF) -gt 8) { try { Remove-Item -LiteralPath $alive -Force -ErrorAction SilentlyContinue } catch { } }
}
