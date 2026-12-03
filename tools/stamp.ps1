# Writes src\BuildInfo.cs with a build stamp like 2026.10.16.2215 (date plus time), the team's version style.
$s = (Get-Date).ToString('yyyy.MM.dd.HHmm')
[IO.File]::WriteAllText((Join-Path $PSScriptRoot '..\src\BuildInfo.cs'), "namespace Squall { static class BuildInfo { public const string Stamp = `"$s`"; } }")
"build $s"
