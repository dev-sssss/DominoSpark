# Phase 1 progress (expansion & UI overhaul)

Branch: `feat/expansion-ui-overhaul`. Resume from the first unchecked item.

## Checklist
- [x] 1.1 Top HUD rebuilt with HorizontalLayoutGroup (gear / LEVELS / LEVEL badge + stars / coins / SHOP), coins formatted `N0`
- [x] 1.2 Dock pieces: kinematic/no solid colliders (`TrayDragController.MakeStatic`), upright 0.78x miniatures, full size once placed
- [x] 1.3 Bottom bar RESET / IGNITE (gold rim, muted until ready, `TAP TO SPEED UP` = 2x during cascade) / HINT, `JOINS n/m`
- [x] 1.4 Fever: `RewardCalculator.FeverBonus` adds exactly one base payout (total 2x), button hidden once claimed, centred `[coin] +N` row
- [x] 2 Join architecture: rules v2 in `ChainReactionEngine.cs` and `generate_domino_levels.py` (identical), tests in `Assets/Tests/JoinMechanicsTests.cs` + `Tools/test_domino_joins.py`
- [x] 3 Tap-to-select + tap-to-place, drag with lifted piece + slot highlight ring, tap placed piece to rotate; camera fit already derives from HUD fractions/safe area/aspect
- [x] 4 Themes: `ThemeDefinition`/`ThemeLibrary` (Assets/Scripts/Meta/ThemeDefinition.cs), 3 free JSON themes in `Assets/Resources/Themes/`, THEMES picker in SHOP + Settings, live recolour of board/joins/UI/post
- [ ] 4b `_design_spec/THEME_SCHEMA.md`
- [ ] 5 Generator: tiers (7x12 / 9x14 / 11x16), new-join decorations, 10 showcase levels, regenerate 500 levels (format version 2)
- [ ] 6 Verification: EditMode tests, APK build, emulator play-test + screenshots in `_design_spec/verification/`

## Decisions
- Spec joins mapped onto existing pieces: Bridge/Path = straight domino, Splitter = T-split domino, Bomb = firecracker,
  **Corner = corner domino** (already a rotatable tray piece), **Tri-Fork = cross domino** (entering any arm fires the other three).
  The other 8 are new tile kinds: Spring `J`, Overpass `O`, Capacitor `Y`, Portal `P`, Prism `R`, Overdrive `V`, Cracked stone `Q`, Pulse `U`, Turntable `T`.
- Rules v2 (both implementations): wave flags (polarity 2 bits + overdrive bit) live in bits 4-6 of the queue code
  (CODES 16 -> 128); with flags 0 the event order is unchanged, so every v1 level keeps its hash.
  Spring: 3 cells, delay 2. Capacitor: delay 9 ticks (~1.2 s at 0.13 s/tick). Portal: pair = same colour digit; partner fires its mask side 1 tick later.
  Prism: sets polarity = colour; Crystal with colour != 0 only shatters for a matching polarity (else Blocked). Overdrive: charges wave; Cracked stone
  is broken (and passed straight) by a charged wave, which spends the charge; blasts also break it. Pulse: also pushes the left/right
  neighbours in the wave's travel direction. Turntable: straight pass, then rotates 90 deg; max 2 passes. Overpass: one pass per axis.
- Portals and prisms carry a colour, which tray pieces do not have, so they are board fixtures; tray joins are springs, capacitors,
  overpasses, overdrives, pulses, turntables plus the classic pieces.
- Level file loader accepts rules version 1 and 2.
- Themes are all free (owner decision). Picking a theme resets the per-part shop skins to "use theme"; buying/equipping a domino set or board in
  SHOP still overrides that part. New save field `SelectedTheme` (no existing key renamed).
- UI theming: `UiPalette` is now mutable; `UiTheming.Remap` tags each Graphic with its palette role and recolours it on theme change.
- Hints are rewarded-ad based (existing PlaceBridge flow), so the AD badge is always shown on HINT.
- Blueprint says levels 48/55 are 9x14; owner tiers (31-55 = 7x12) win.

## Known issues / notes
