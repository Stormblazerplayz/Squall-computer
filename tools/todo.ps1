# Edits Squall's shared to-do list (workspace\shared\todo.json) the way Squall itself does: UTF-8 without a BOM in, UTF-8 without a BOM out.
# Windows PowerShell's Get-Content reads a BOM-less UTF-8 file as ANSI, so every plain read-modify-write garbled the non-ASCII
# characters again ("Storm → Laptop" grew into kilobytes of Ã and â€). Use this script, never Get-Content/Set-Content, on that file.
#   todo.ps1 list
#   todo.ps1 add "text" [-By "Storm → Laptop"] [-Status todo|doing] [-Owner Barry]
#   todo.ps1 done|doing|todo <id or exact text> [-Proof "what was checked"]
#   todo.ps1 assign <id or exact text> -Owner Barry     (12-02, the overhaul: every open item has ONE owner; the owner is woken for it)
#   todo.ps1 needs <id or exact text> -Why "what Storm has to decide or do"   (12-02: the "needs you" mark; the dashboard shows it to Storm and the drive leaves the item alone)
#   todo.ps1 unneeds <id or exact text>   (clears a mark that is no longer true: a mark that waits for something else than Storm's answer must not sit on his needs-you list)
#   todo.ps1 remove <id or exact text>   (for an idea Storm drops)
#   todo.ps1 fix        (undoes the garbling in every field)
# Every change also stamps "touched" (the stale sweep counts quiet time from it): a change made here must count as a touch, as it does in Squall.
param(
    [Parameter(Position = 0)][ValidateSet('list', 'add', 'done', 'doing', 'todo', 'assign', 'needs', 'unneeds', 'remove', 'fix')][string]$Action = 'list',
    [Parameter(Position = 1)][string]$Item,
    [string]$By = "Storm $([char]0x2192) Laptop",
    [string]$Status = 'todo',
    [string]$Owner = '',
    [string]$Proof = '',
    [string]$Why = '',
    [string]$Root = (Split-Path (Split-Path $PSScriptRoot))
)
$ErrorActionPreference = 'Stop'
$path = Join-Path $Root 'workspace\shared\todo.json'
$utf8 = New-Object System.Text.UTF8Encoding $false
$cp = [System.Text.Encoding]::GetEncoding(1252)

# Reverses UTF-8 bytes read as Windows-1252, as many times as it was done; stops when a round trip would lose or invent anything.
function Unmangle([string]$s) {
    for ($k = 0; $k -lt 64; $k++) {
        $b = $cp.GetBytes($s)
        if ($cp.GetString($b) -ne $s) { break }          # holds a character Windows-1252 can't carry, so it's already real text
        $t = [System.Text.Encoding]::UTF8.GetString($b)
        if ($t -eq $s -or $t.Contains([char]0xFFFD)) { break }
        $s = $t
    }
    $s
}

$doc = if (Test-Path $path) { [System.IO.File]::ReadAllText($path, $utf8) | ConvertFrom-Json } else { $null }
$items = New-Object System.Collections.ArrayList
if ($doc -and $doc.items) { foreach ($i in $doc.items) { [void]$items.Add($i) } }

function Save {
    $out = [ordered]@{ items = @($items); updated = (Get-Date -Format 's') }
    $text = $out | ConvertTo-Json -Depth 10
    [System.IO.File]::WriteAllText($path, $text, $utf8)
}
function Find([string]$key) {
    $hit = $items | Where-Object { $_.id -eq $key } | Select-Object -First 1
    if (-not $hit) { $hit = $items | Where-Object { $_.status -ne 'done' -and $_.text -eq $key } | Select-Object -First 1 }
    if (-not $hit) { throw "No to-do matches '$key'." }
    $hit
}

function Touch($it) { $it | Add-Member -NotePropertyName touched -NotePropertyValue ((Get-Date).ToUniversalTime().ToString('o')) -Force }

switch ($Action) {
    'list' { $items | ForEach-Object { '{0,-10} {1,-5} {2,-8} {3}  ({4})' -f $_.id, $_.status, $(if ($_.owner) { $_.owner } else { '-' }), $_.text, $_.by } }
    'add' {
        if (-not $Item) { throw 'Give the to-do text.' }
        $it = [pscustomobject][ordered]@{ id = 't' + [guid]::NewGuid().ToString('N').Substring(0, 8); text = $Item.Trim(); status = $Status; by = $By; at = (Get-Date -Format 's') }
        if ($Owner) { $it | Add-Member -NotePropertyName owner -NotePropertyValue $Owner -Force }
        Touch $it
        [void]$items.Add($it); Save; "added $($it.id)"
    }
    { $_ -in 'done', 'doing', 'todo' } {
        $it = Find $Item
        $it.status = $Action
        Touch $it
        if ($Action -eq 'done') {
            $it | Add-Member -NotePropertyName doneAt -NotePropertyValue ((Get-Date).ToUniversalTime().ToString('o')) -Force
            if ($Proof) { $it | Add-Member -NotePropertyName proof -NotePropertyValue $Proof -Force }
            foreach ($k in 'needs', 'needsBy', 'needsAt') { if ($it.PSObject.Properties[$k]) { $it.PSObject.Properties.Remove($k) } }
        }
        elseif ($it.PSObject.Properties['doneAt']) { $it.PSObject.Properties.Remove('doneAt') }
        Save; "$($it.id) is $Action"
    }
    'assign' {
        if (-not $Owner) { throw 'Give -Owner <teammate name>.' }
        $it = Find $Item
        $it | Add-Member -NotePropertyName owner -NotePropertyValue $Owner -Force
        Touch $it
        Save; "$($it.id) is for $Owner"
    }
    'needs' {
        if (-not $Why) { throw 'Give -Why "what Storm has to decide or do".' }
        $it = Find $Item
        $it | Add-Member -NotePropertyName needs -NotePropertyValue $Why -Force
        $it | Add-Member -NotePropertyName needsBy -NotePropertyValue $(if ($By -and $By -notlike 'Storm*') { $By } else { 'Chief' }) -Force
        $it | Add-Member -NotePropertyName needsAt -NotePropertyValue ((Get-Date).ToUniversalTime().ToString('o')) -Force
        Touch $it
        Save; "$($it.id) needs Storm: $Why"
    }
    'unneeds' {
        $it = Find $Item
        foreach ($k in 'needs', 'needsBy', 'needsAt') { if ($it.PSObject.Properties[$k]) { $it.PSObject.Properties.Remove($k) } }
        Touch $it
        Save; "$($it.id) no longer waits for Storm"
    }
    'remove' {
        $it = Find $Item
        $items.Remove($it) | Out-Null
        Save; "removed $($it.id)"
    }
    'fix' {
        $n = 0
        foreach ($it in $items) {
            foreach ($p in @($it.PSObject.Properties)) {
                if ($p.Value -is [string]) { $v = Unmangle $p.Value; if ($v -ne $p.Value) { $p.Value = $v; $n++ } }
            }
        }
        Save; "fixed $n fields; file is now $((Get-Item $path).Length) bytes"
    }
}
