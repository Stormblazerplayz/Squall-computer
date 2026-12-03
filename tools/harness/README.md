# Squall page harness

Renders Squall's REAL page (`next\web`) in headless Chrome with a stub host, clicks through it and measures it. About 15 seconds per run, no Squall process,
nothing on Storm's screen. Built 30 Nov 2026 after Storm's "STOP MAKING STUFF CUTOFF": it reproduced the cut-off Settings buttons exactly (10 of them) before the fix
and showed 0 after it.

```
python make_harness.py <out-dir> <probe.js>        # copies next\web + a stub host + the probe into <out-dir>
python run_probe.py <out-dir> [shot.png] 900 881    # runs it, prints the probe's report, saves a picture of the end state
```

900 x 881 is Storm's real window (900 x 768 in `window.json`; the page sees about 884 x 730). Use `<out-dir>` under `tools\harness\_out\` (git-ignored).

| Probe | What it finds |
| --- | --- |
| `probe_sweep.js` | opens every dialog, menu and panel and reports text cut by a box, text ending in "...", and controls sticking out of the box that clips them |
| `probe_prompts.js` | the bot System prompt editor, Settings > Bot prompts, the per-bot Model picker and the live model picker (set `window.__keepEditor = true` first to stop with the editor open) |
| `probe_orb.js` | the header orb: how many audio nodes the page makes when the pill opens, closes and when only its step changes |

The page gives the probe its internals through a seam (`window.__squallHarness` in `app.js`, inert unless a harness defines it): `S`, `renderChatHead`, `openChat`,
`addMessage`, `sfx` and a few more. The stub records `teamSetFlag`, `inboxPut` and `closeWarm` calls and counts audio nodes. A headless browser has no speakers: it shows
what the page ASKED the audio engine for, not what Storm hears.

Writing a probe: append findings to `<pre id="__report">` (see any probe) and call nothing that needs the real host; add more stub answers to `make_harness.py`.
Never keep these files in the temp folder: Storm's daily "Clear safe storage" routine empties it.
