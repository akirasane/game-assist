# Tasks

## 2026-12-07 — Lightweight always-on-top FPS + hardware overlay for games

- [x] Get PresentMon (FPS source) and verify its signature
- [x] Write the app (overlay, FPS, hardware sensors, tray menu, hotkeys, settings)
- [x] Install script
- [x] Build, self-test, visual check (without admin, without PresentMon)
- [ ] Verify live FPS in a real game (needs admin; running PresentMon was blocked in the agent session)
- [ ] Run install.ps1 and check "Start with Windows"

Next step: run `.\install.ps1` from an admin PowerShell, start a game, compare FPS with the game's own counter.
Optional: install the PawnIO driver (pawnio.eu) to get CPU temperature.

## 2026-12-07 — Show only in games

- [x] Detect games (fullscreen/borderless and drawing), Ctrl+Shift+F9 per-app choice, tray toggle
- [x] Build and self-test
- [ ] Verify in a real game (admin), including a windowed one marked with Ctrl+Shift+F9

## 2026-12-07 — Nicer overlay with animation and effects

- [x] Sensor readings as numbers
- [x] Card renderer: glow, graph, bars, temperature colors
- [x] Per-pixel transparent window, fade and smooth values
- [x] Build, self-test, preview image, check CPU use

## 2026-12-07 — GitHub repo, CI and automatic releases

- [x] README, .gitignore, workflow
- [x] Create private repo, commit, push
- [x] CI run passes and release is published

Still open: check live FPS in a real game with the new overlay (needs admin).

## 2026-12-07 — CLAUDE.md system map

- [x] Read docs, source, build and CI files
- [x] Check build and self-test commands
- [x] Write CLAUDE.md (not committed)

## 2026-12-07 — Kinetic typography redesign

- [x] Design boards (https://claude.ai/artifact/Taa32cLUUrfbkruXHW9RJ6), D chosen
- [x] Full, strip, mini, FPS-only layouts, low-FPS and move cards, panel-only opacity, tray menu
- [x] Build, self-test, preview images
- [x] Commit and push
- [ ] Check in a real game (admin)
