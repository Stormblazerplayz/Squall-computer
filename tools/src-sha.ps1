# Writes <build folder>\src.sha: SHA-256 of next\src\*.cs in name order, leaving out BuildInfo.cs (stamp.ps1 rewrites it on every build,
# so with it in, no two builds would ever match). Squall compares next\build\src.sha with the src.sha beside it: equal means the C# didn't
# change, so the update only swaps web\ and reloads the page, with no restart (WebOnlyUpdate in App.cs).
#   powershell -NoProfile -ExecutionPolicy Bypass -File next\tools\src-sha.ps1 [-Build wip]
param([string]$Build = 'wip')
$n = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)   # the "next" folder
$ms = New-Object IO.MemoryStream
foreach ($f in Get-ChildItem "$n\src\*.cs" | Where-Object { $_.Name -ne 'BuildInfo.cs' } | Sort-Object Name) { $b = [IO.File]::ReadAllBytes($f.FullName); $ms.Write($b, 0, $b.Length) }
# one exe (1 Dec): the bundled files are part of the exe, so a page change changes this fingerprint too
if (Test-Path -LiteralPath "$n\$Build\one-exe.txt") { $b = [IO.File]::ReadAllBytes("$n\$Build\one-exe.txt"); $ms.Write($b, 0, $b.Length) }
$ms.Position = 0
$sha = ([Security.Cryptography.SHA256]::Create().ComputeHash($ms) | ForEach-Object { $_.ToString('x2') }) -join ''
[IO.File]::WriteAllText("$n\$Build\src.sha", $sha, (New-Object Text.ASCIIEncoding))
"src.sha $sha"
