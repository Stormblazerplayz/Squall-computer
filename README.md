# Squall

A Windows app for running a team of Claude bots: chats with each bot and with the team, a To do list, a dashboard, split view and voice.
The bots run through Claude Code, which has to be installed and signed in.

This branch (`pc-source`) is the version that runs on Storm's main PC: build **2026.12.02.2121**. The `main` branch holds a separate copy of
the page with the phone link.

## Build it

Needs Windows with the .NET Framework 4 C# compiler (already part of Windows) and the WebView2 Runtime (already part of Windows 11).

1. Put `Microsoft.Web.WebView2.Core.dll` and `WebView2Loader.dll` in `lib\` (see [lib/README.md](lib/README.md)).
2. Run `build.cmd out`.

That makes `out\Squall.exe`, one file with the page and the starting team inside it.

## What is where

| Folder | What is in it |
|:--|:--|
| `src/` | The app itself (C#) |
| `web/` | The screen (HTML, CSS, JavaScript), packed into the exe |
| `default/` | The team a fresh copy starts with |
| `tools/` | Build, test, release and publish scripts |
| `tools/harness/` | Runs the page in headless Chrome for checks |

## Not in this copy

Chats, pictures, settings, keys, binaries and voice models. The Windows user folder name and one private project path are replaced.

Built by Storm with a team of Claude bots.