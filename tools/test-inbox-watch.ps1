# Checks of squall-inbox-watch.ps1 (doorbell, Monitor, keeper) on a THROWAWAY folder: hidden, no sound, nothing of Storm's inbox is touched.
#   pwsh -NoProfile -File next\tools\test-inbox-watch.ps1        (about 3 minutes; prints PASS/FAIL lines and a total)
# It runs at BelowNormal priority (the children inherit it) and waits for each doorbell to say it is up before it drops a message, so a busy
# PC (a game at 100% CPU: cold PowerShell start-up took 2-4 s) slows it down but does not fail it.
# -Editions 5.1 -SkipSlow -Priority Normal: only the fast cases, under Windows PowerShell 5.1, with children at normal priority. A game at 100% CPU starves
# BelowNormal children for a minute (the first run of 12-02 lost its first two cases that way: no output in 60 s, later cases fine).
param([string]$Script = 'C:\Users\you\Documents\Projects\Squall\next\tools\squall-inbox-watch.ps1',
      [string]$Work = (Join-Path ([IO.Path]::GetTempPath()) 'squall-inbox-test'),
      [string[]]$Editions = @('5.1', '7'), [switch]$SkipSlow, [string]$Priority = 'BelowNormal')
$ErrorActionPreference = 'Stop'
try { (Get-Process -Id $PID).PriorityClass = $Priority } catch { }
$utf8 = New-Object System.Text.UTF8Encoding $false
$ps51 = 'C:\WINDOWS\System32\WindowsPowerShell\v1.0\powershell.exe'
$ps7 = (Get-Process -Id $PID).Path
$script:pass = 0; $script:fail = 0; $script:procs = @()
function Ok($name, $cond, $detail) { if ($cond) { $script:pass++; Write-Output "PASS $name" } else { $script:fail++; Write-Output "FAIL $name :: $detail" } }
function Agent($n) {
    $d = Join-Path $Work ('workspace\inbox\' + $n)
    if ($d.StartsWith($Work) -and (Test-Path -LiteralPath $d)) { Remove-Item -LiteralPath $d -Recurse -Force }
    New-Item -ItemType Directory -Force (Join-Path $d 'done') | Out-Null
    return $d
}
function Drop($dir, $from, $text, [double]$ageMin = 0) {
    $id = 'm' + [Guid]::NewGuid().ToString('N').Substring(0, 6)
    $m = [ordered]@{ id = $id; at = [DateTime]::UtcNow.AddMinutes(-$ageMin).ToString('o'); from = $from; chat = 'dm:Test'; text = $text }
    [IO.File]::WriteAllText((Join-Path $dir ([DateTime]::UtcNow.Ticks.ToString() + '-' + $id + '.json')), ($m | ConvertTo-Json -Compress), $utf8)
    return $id
}
function Run($agent, $exe, [string[]]$more, $out) {
    $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"' + $Script + '"'), '-Agent', $agent, '-Root', ('"' + $Work + '"')) + $more
    $p = Start-Process -FilePath $exe -ArgumentList $a -WindowStyle Hidden -PassThru -RedirectStandardOutput $out -RedirectStandardError ($out + '.err')
    $script:procs += $p
    return $p
}
# the output file is held open by the child: read it with sharing
function Text($f) {
    try { $fs = [IO.File]::Open($f, 'Open', 'Read', 'ReadWrite'); try { return (New-Object IO.StreamReader($fs, $utf8)).ReadToEnd() } finally { $fs.Dispose() } } catch { return '' }
}
function AgeSec($p) { if (-not (Test-Path -LiteralPath $p)) { return 1e9 }; return ((Get-Date).ToUniversalTime() - (Get-Item -LiteralPath $p).LastWriteTimeUtc).TotalSeconds }
function Done($d, $pat) { return @(Get-ChildItem -LiteralPath (Join-Path $d 'done') -Filter $pat -ErrorAction SilentlyContinue).Count }
function Keepers { return @(Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -and $_.CommandLine -like '*squall-inbox-watch*' -and $_.CommandLine -like '*-Keep *' -and $_.CommandLine -like ('*' + $Work + '*') }) }
# true when the child has printed its "up" / "listening" line (it is warm and in its loop)
function WaitUp($o, $p, $what) { $sw = [Diagnostics.Stopwatch]::StartNew(); while ($sw.Elapsed.TotalSeconds -lt 60 -and -not $p.HasExited) { if ((Text $o).Contains($what)) { return $true }; Start-Sleep -Milliseconds 200 }; return (Text $o).Contains($what) }
New-Item -ItemType Directory -Force $Work | Out-Null

try {
    foreach ($ed in @(@{ n = '5.1'; exe = $ps51 }, @{ n = '7'; exe = $ps7 }) | Where-Object { $Editions -contains $_.n }) {
        $L = 'PS' + $ed.n; $exe = $ed.exe
        # T1: a message and a stale note are already waiting
        $d = Agent "t1-$L"; $o = Join-Path $Work "t1-$L.out"
        $id1 = Drop $d 'Storm' "first line`nsecond line"; $idS = Drop $d 'Squall' 'old note' 15
        $p = Run "t1-$L" $exe @('-Ring', '-NoKeeper') $o; $ended = $p.WaitForExit(60000); $txt = Text $o
        Ok "$L T1 the doorbell takes what waits and ends with exit 0" ($ended -and $p.ExitCode -eq 0) "ended=$ended exit=$($p.ExitCode)"
        Ok "$L T1 the line is the Monitor's format, a new line becomes ' <br> '" ($txt.Contains("SQUALL[$id1] from Storm in dm:Test: first line <br> second line")) $txt
        Ok "$L T1 the stale note is not printed, but set aside as .stale" ((-not $txt.Contains($idS)) -and (Done $d "*$idS*.stale") -eq 1) $txt
        Ok "$L T1 Storm's file is in done\ and the inbox is empty" ((Done $d "*$id1*.json") -eq 1 -and @(Get-ChildItem -LiteralPath $d -Filter *.json).Count -eq 0) ''
        Ok "$L T1 the last line tells the session to start the doorbell again" ($txt -match 'start it again FIRST') $txt

        # T2: a message arrives while it waits (the delay counts from the drop, the doorbell is warm)
        $d = Agent "t2-$L"; $o = Join-Path $Work "t2-$L.out"
        $p = Run "t2-$L" $exe @('-Ring', '-NoKeeper') $o; $up = WaitUp $o $p 'SQUALL-DOORBELL up'; Start-Sleep -Milliseconds 1500
        $still = -not $p.HasExited; $sw = [Diagnostics.Stopwatch]::StartNew(); $id = Drop $d 'Storm' 'hello'; $ended = $p.WaitForExit(30000); $sw.Stop()
        Ok "$L T2 it waits quietly, then delivers a new message within 5 s" ($up -and $still -and $ended -and $sw.Elapsed.TotalSeconds -lt 5 -and (Text $o).Contains("SQUALL[$id] from Storm")) "up=$up still=$still ended=$ended s=$($sw.Elapsed.TotalSeconds)"

        # T3: three messages in a burst come out as ONE wake-up, in order
        $d = Agent "t3-$L"; $o = Join-Path $Work "t3-$L.out"
        $p = Run "t3-$L" $exe @('-Ring', '-NoKeeper') $o; $up = WaitUp $o $p 'SQUALL-DOORBELL up'; Start-Sleep -Milliseconds 1500
        $a = Drop $d 'Storm' 'one'; Start-Sleep -Milliseconds 150; $b = Drop $d 'Storm' 'two'; Start-Sleep -Milliseconds 150; $c = Drop $d 'Storm' 'three'
        $ended = $p.WaitForExit(30000); $txt = Text $o
        $ia = $txt.IndexOf("SQUALL[$a]"); $ib = $txt.IndexOf("SQUALL[$b]"); $ic = $txt.IndexOf("SQUALL[$c]")
        Ok "$L T3 a burst of 3 is one delivery in the order sent" ($up -and $ended -and $ia -ge 0 -and $ib -gt $ia -and $ic -gt $ib -and $txt.Contains('3 message(s) above')) $txt

        # T6: a file that is not JSON is reported and set aside as .bad
        $d = Agent "t6-$L"; $o = Join-Path $Work "t6-$L.out"
        [IO.File]::WriteAllText((Join-Path $d '1-bad.json'), '{not json', $utf8)
        $p = Run "t6-$L" $exe @('-Ring', '-NoKeeper') $o; $ended = $p.WaitForExit(60000); $txt = Text $o
        Ok "$L T6 an unreadable file is reported and set aside as .bad" ($ended -and $txt.Contains('could not read 1-bad.json') -and (Done $d '1-bad.json.bad') -eq 1) $txt

        # T7: a file the scanner holds for a moment is read again, not given up (the lock starts now and lasts 2.5 s; the doorbell reads for 1.25 s after its first try)
        $d = Agent "t7-$L"; $o = Join-Path $Work "t7-$L.out"
        $p = Run "t7-$L" $exe @('-Ring', '-NoKeeper') $o; $up = WaitUp $o $p 'SQUALL-DOORBELL up'; Start-Sleep -Milliseconds 1200
        $id = Drop $d 'Storm' 'held'; $f = (Get-ChildItem -LiteralPath $d -Filter *.json | Select-Object -First 1).FullName
        $fs = $null; try { $fs = [IO.File]::Open($f, 'Open', 'Read', 'None') } catch { }
        Start-Sleep -Milliseconds 700; if ($fs) { $fs.Dispose() }
        $ended = $p.WaitForExit(30000); $txt = Text $o
        Ok "$L T7 a briefly locked message is delivered, not lost to .bad" ($up -and $ended -and $txt.Contains("SQUALL[$id] from Storm in dm:Test: held") -and (Done $d '*.bad') -eq 0) "locked=$([bool]$fs) $txt"

        # T11: the Monitor prints the same line and moves the file
        $d = Agent "t11-$L"; $o = Join-Path $Work "t11-$L.out"
        $id = Drop $d 'Storm' "m`nn"
        $p = Run "t11-$L" $exe @() $o; $got = WaitUp $o $p "SQUALL[$id]"; Start-Sleep -Milliseconds 3500
        $txt = Text $o; $mon = AgeSec (Join-Path $d '.monitor'); $al = AgeSec (Join-Path $d '.alive')
        Ok "$L T11 the Monitor prints the line, moves the file and keeps .monitor and .alive young" ($got -and $txt.Contains("SQUALL[$id] from Storm in dm:Test: m <br> n") -and (Done $d "*$id*.json") -eq 1 -and $mon -lt 6 -and $al -lt 6) "mon=$mon alive=$al $txt"
        Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue

        # T12: the old bell rings and takes nothing
        $d = Agent "t12-$L"; $o = Join-Path $Work "t12-$L.out"
        $id = Drop $d 'Storm' 'bell'
        $p = Run "t12-$L" $exe @('-Ring', '-BellOnly') $o; $ended = $p.WaitForExit(60000); $txt = Text $o
        Ok "$L T12 -BellOnly rings and leaves the message in the inbox" ($ended -and $txt.Contains('Start the inbox Monitor') -and @(Get-ChildItem -LiteralPath $d -Filter *.json).Count -eq 1) $txt
    }

    # ---- only under Windows PowerShell 5.1 (the Monitor's own host), the slow ones ----
    if (-not $SkipSlow) {
    $exe = $ps51; $L = 'PS5.1'

    # T4: a running Monitor gets the first 4 s of every message
    $d = Agent 't4'; $o = Join-Path $Work 't4.out'; $mf = Join-Path $d '.monitor'
    [IO.File]::WriteAllText($mf, 'x', $utf8)
    $p = Run 't4' $exe @('-Ring', '-NoKeeper', '-Grace', '4') $o
    $sw0 = [Diagnostics.Stopwatch]::StartNew(); while ($sw0.Elapsed.TotalSeconds -lt 60 -and -not (Text $o).Contains('SQUALL-DOORBELL up')) { [IO.File]::WriteAllText($mf, 'x', $utf8); Start-Sleep -Milliseconds 300 }
    $sw = [Diagnostics.Stopwatch]::StartNew(); $idA = $null; $idB = $null; $tA = 0; $tB = 0; $quietAt8 = $false
    while ($sw.Elapsed.TotalSeconds -lt 30 -and -not $p.HasExited) {
        [IO.File]::WriteAllText($mf, 'x', $utf8)
        $t = $sw.Elapsed.TotalSeconds
        if ($t -gt 1.0 -and -not $idA) { $idA = Drop $d 'Storm' 'for the monitor'; $tA = $t }
        if ($idA -and $t -gt $tA + 1.5 -and $t -lt 8) { Get-ChildItem -LiteralPath $d -Filter "*$idA*.json" | ForEach-Object { Move-Item -LiteralPath $_.FullName -Destination (Join-Path $d 'done') -Force } }
        if ($t -ge 8 -and -not $idB) { $idB = Drop $d 'Storm' 'the monitor ignores this'; $tB = $t; $quietAt8 = -not $p.HasExited }
        Start-Sleep -Milliseconds 300
    }
    $took = $sw.Elapsed.TotalSeconds - $tB; $txt = Text $o
    Ok "$L T4 the doorbell left message A to the live Monitor and printed only B, about 4 s after B came" ($quietAt8 -and $p.HasExited -and $took -ge 3.5 -and $took -lt 12 -and $txt.Contains("SQUALL[$idB]") -and -not $txt.Contains("SQUALL[$idA]")) "quiet=$quietAt8 exited=$($p.HasExited) took=$took $txt"
    if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }

    # T5: it keeps .alive and .ring young while it waits
    $d = Agent 't5'; $o = Join-Path $Work 't5.out'
    $p = Run 't5' $exe @('-Ring', '-NoKeeper') $o; $up = WaitUp $o $p 'SQUALL-DOORBELL up'; Start-Sleep -Seconds 9
    $al = AgeSec (Join-Path $d '.alive'); $rg = AgeSec (Join-Path $d '.ring')
    Ok "$L T5 .alive and .ring stay younger than 5 s while it waits (Squall needs under 20 s)" ($up -and $al -lt 5 -and $rg -lt 5 -and -not $p.HasExited) "up=$up alive=$al ring=$rg exited=$($p.HasExited)"
    Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue

    # T8: the keeper outlives the doorbell, keeps .alive young, and stops after its TTL
    $d = Agent 't8'; $o = Join-Path $Work 't8.out'
    $id = Drop $d 'Storm' 'keeper'
    $p = Run 't8' $exe @('-Ring', '-KeepTtl', '12') $o; $ended = $p.WaitForExit(60000)
    $sw = [Diagnostics.Stopwatch]::StartNew(); while ($sw.Elapsed.TotalSeconds -lt 40 -and (Keepers).Count -eq 0) { Start-Sleep -Milliseconds 300 }
    Start-Sleep -Milliseconds 2500
    $k1 = Keepers; $kAge = AgeSec (Join-Path $d '.keeper'); $al = AgeSec (Join-Path $d '.alive')
    Ok "$L T8 the doorbell ended, one hidden keeper is still there and .alive is young" ($ended -and $k1.Count -eq 1 -and $kAge -lt 6 -and $al -lt 6) "ended=$ended keepers=$($k1.Count) keeperAge=$kAge alive=$al"
    $sw = [Diagnostics.Stopwatch]::StartNew(); while ($sw.Elapsed.TotalSeconds -lt 90 -and (Keepers).Count -gt 0) { Start-Sleep -Seconds 1 }
    Start-Sleep -Milliseconds 500
    $log = Text (Join-Path $d 'keeper.log')
    Ok "$L T8 the keeper stops after its ttl and takes .alive and .keeper with it" ((Keepers).Count -eq 0 -and -not (Test-Path (Join-Path $d '.alive')) -and -not (Test-Path (Join-Path $d '.keeper')) -and $log.Contains('no doorbell or Monitor')) "left=$((Keepers).Count) log=$log"

    # T9: a doorbell that finds a young .keeper starts no second keeper
    $d = Agent 't9'; $o = Join-Path $Work 't9.out'
    [IO.File]::WriteAllText((Join-Path $d '.keeper'), 'x', $utf8)
    $id = Drop $d 'Storm' 'has keeper'
    $p = Run 't9' $exe @('-Ring', '-KeepTtl', '12') $o; $ended = $p.WaitForExit(60000); Start-Sleep -Seconds 6
    Ok "$L T9 with a young .keeper no new keeper is started" ($ended -and (Keepers).Count -eq 0) "ended=$ended keepers=$((Keepers).Count)"

    # T10: only one keeper per agent
    $d = Agent 't10'; [IO.File]::WriteAllText((Join-Path $d '.ring'), 'x', $utf8)
    $k1 = Run 't10' $exe @('-Keep', '-KeepTtl', '60') (Join-Path $Work 't10a.out')
    $sw = [Diagnostics.Stopwatch]::StartNew(); while ($sw.Elapsed.TotalSeconds -lt 40 -and -not (Test-Path (Join-Path $d '.keeper'))) { Start-Sleep -Milliseconds 300 }
    $k2 = Run 't10' $exe @('-Keep', '-KeepTtl', '60') (Join-Path $Work 't10b.out'); $second = $k2.WaitForExit(60000)
    Ok "$L T10 a second keeper for the same agent ends at once, the first keeps running" ($second -and -not $k1.HasExited) "second=$second first-exited=$($k1.HasExited)"
    Stop-Process -Id $k1.Id -Force -ErrorAction SilentlyContinue
    }   # end of the slow section
}
finally {
    foreach ($p in $script:procs) { try { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } } catch { } }
    foreach ($k in (Keepers)) { try { Stop-Process -Id $k.ProcessId -Force -ErrorAction SilentlyContinue } catch { } }
}
Write-Output ("RESULT {0} passed, {1} failed" -f $script:pass, $script:fail)
