# Claude AI / Claude Code Build Prompt — Domino Sparks UI Overhaul, Large Grids (7x12–11x16) & 10 New Interactive Joins

You are upgrading the existing Unity mobile game **Domino Sparks** (`DominoSpark` repository). Inspect the existing codebase first (`Assets/Scripts`, `Assets/Prefabs`, `Assets/Scenes`, `ProjectSettings`), preserve existing working save/level/ad systems, and implement all visual, UX, grid-scaling, and gameplay expansions specified below.

Reference the visual mockups and before-state screenshots included in this package:
- `images/mockups/01_ui_and_asset_style_variants.png` — Complete UI & Game Asset Style Spec (adopt **Variant 02: Juicy Toybox / Candy Craft** as the default visual theme; optionally unlock **Variant 01: Neon Electro-Pop** and **Variant 03: Glassmorphic Chrome** as purchasable themes in `SHOP`).
- `images/mockups/02_post_level_30_10_levels_spec.png` — Post-Level 30 Level Design Spec showing 10 showcase levels (Levels 31–102) with 5–10 interactive joins per level across Easy to Master difficulty.
- `images/mockups/03_board_7x12_level_36_mockup.png` — Mobile portrait layout & proportions for a **7x12** grid (Level 36, 6 joins, 3-piece dock).
- `images/mockups/04_board_9x14_level_68_mockup.png` — Mobile portrait layout & proportions for a **9x14** grid (Level 68, 8 joins, 4-piece dock).
- `images/mockups/05_board_11x16_level_96_mockup.png` — Mobile portrait layout & proportions for an **11x16** grid (Level 96, 10 joins, 5-piece dock).
- `images/reference_before/before_01_initial_dock_overlap.png` through `before_04_victory_modal.png` — Current build captures showing the exact bugs to eliminate.

---

## 1. Critical Bug Fixes (Must Fix First)

1. **Top HUD Overlap (`LEVEL` Badge vs. Coin Counter)**
   - *Current bug (`before_01`–`before_04`):* The dark coin pill overlaps the right edge of the white `LEVEL XX` card.
   - *Required fix:* Rebuild the top safe-area HUD bar using a `HorizontalLayoutGroup` (`Child Force Expand = false`, `Child Control Width/Height = true`, `Spacing = 12`, safe-area top inset applied) containing 5 cleanly separated elements matching `03_board_7x12_level_36_mockup.png`:
     1. Circular dark-navy Settings gear button (`64x64`)
     2. Dark-navy `LEVELS` pill button
     3. Centered white rounded `LEVEL {N}` badge with 3 inline star icons tucked neatly along its bottom border
     4. Dark-navy Coin pill (`[Gold Coin Icon] {formatted_coins}`)
     5. Vibrant purple `SHOP` pill button

2. **Unplaced Dock Pieces Toppling Before Placement**
   - *Current bug (`before_01`):* Unplaced pieces inside the bottom tray (`BRIDGES 0/3`) collapse/lean into each other due to active rigidbodies/colliders.
   - *Required fix:* Set `Rigidbody.isKinematic = true` and disable physics colliders on all dock/tray join items while unplaced. Display clean, upright, centered miniature 3D join previews in the bottom tray (`JOINS {placed}/{total}`), and only enable simulation physics once snapped onto a valid grid cell and `IGNITE` is pressed.

3. **Bottom Action Bar & Ad Helper Clarity**
   - *Required fix:* Match the 3-button bottom bar in `03_board_7x12_level_36_mockup.png`:
     - Left: Dark-navy `RESET` button (returns placed dock joins to the tray and resets simulation state).
     - Center: Large coral-orange button with gold rim (`IGNITE` when ready; muted/disabled until required joins are placed; switches to `TAP TO SPEED UP` (`2x` simulation timescale) during active cascade).
     - Right: Mint-green `HINT` button (with subtle ad/hint badge when free hints are depleted; auto-places 1 valid join from the player's dock into its solution cell with a highlight pulse).

4. **Victory Modal `2x FEVER COINS [AD]` Math & Layout**
   - *Current bug (`before_04`):* Base level coins are credited immediately when `CASCADE COMPLETE!` opens.
   - *Required fix:* Ensure tapping `2x FEVER COINS [AD]` awards **only an additional `1x` base payout** (so total earned equals `2x`, never `3x`), disables/hides the ad button once claimed, and centers the `[Coin Icon] +{amount}` row horizontally.

---

## 2. Visual Overhaul — Juicy Toybox / Candy Craft Theme

Upgrade materials, lighting, shaders, and procedural 3D meshes to match `01_ui_and_asset_style_variants.png` (Variant 02) and `03_board_7x12_level_36_mockup.png`:
- **Backdrop & Board Frame:** Warm sand-peach studio gradient background (`#F4CFA8` to `#E6B587`) with soft directional drop shadow under a rounded terracotta/coral-wood outer tray frame (`#C87A5A`).
- **Checkerboard Grid Tiles:** Low-contrast matte teal-mint checkerboard tiles (`#66B8AA` and `#4FA194`) with subtle rounded bevels and clean hairline gaps so even an `11x16` grid remains airy and readable.
- **Dominoes:** Smooth beveled ivory-cream dominoes (`#F7F0DF`) with recessed metallic-gold pips, soft contact shadows, and warm golden-orange spark bursts (`ParticleSystem`) on each topple impact.
- **Start Emitters & Goal Pedestals:**
  - Start emitters: Beveled square pedestals with glowing faceted crystal emitters (Cyan `#38D6FF` and Coral `#FF5E5B`).
  - Goal pedestals: Glowing coral-red faceted diamond pedestals (`#FF4D4D`) that erupt with celebration sparks/confetti when struck by a valid wave.
- **Optional Shop Themes:** Wire **Neon Electro-Pop** (Variant 01) and **Glassmorphic Chrome** (Variant 03) from `01_ui_and_asset_style_variants.png` into `SHOP` as unlockable board/domino skins using existing coin currency.

---

## 3. Dynamic Mobile Grid Scaling (`7x12` to `11x16`)

Replace fixed small boards with a dynamic grid controller (`GridBoardController`) supporting:
- **Levels 1–30:** Compact onboarding grids (`5x9` to `6x10`) using the initial 3 core joins (`Bridge/Path`, `Splitter`, `Bomb`).
- **Levels 31–55:** **`7x12`** grids (7 columns x 12 rows) — 5 to 6 interactive joins per level (`03_board_7x12_level_36_mockup.png`).
- **Levels 56–80:** **`9x14`** grids (9 columns x 14 rows) — 7 to 8 interactive joins per level (`04_board_9x14_level_68_mockup.png`).
- **Levels 81–100+:** **`11x16`** grids (11 columns x 16 rows) — 8 to 10 interactive joins per level (`05_board_11x16_level_96_mockup.png`).

**Responsive Camera Framing & Touch Ergonomics:**
- Auto-compute camera distance / FOV / orthographic size from `(gridWidth, gridHeight)` and screen aspect ratio (`9:16`, `9:19.5`, `9:21`) so the board consistently occupies **~70–74% of vertical screen height**, centered cleanly between the top HUD bar and bottom dock tray with zero clipping on notched/punch-hole phones.
- Implement tap-to-select + tap-to-place **and** drag-and-drop with a ghost preview tile + cell highlight ring so placing joins on `11x16` grids is effortless with one thumb.
- Tapping an already-placed rotatable join (e.g., Corner Join, Splitter, Spring Ramp, Turntable) rotates it 90° clockwise with a snappy tween and directional arrow preview.

---

## 4. Expand Join System: 10 New Interactive Join Types (13 Total)

Refactor join handling into an extensible `JoinBase` / `IJoinNode` component architecture + `JoinDefinitionSO` ScriptableObjects. Keep the existing 3 joins (**Straight Bridge/Path**, **2-Way Path Splitter**, **Bomb**) and implement all **10 new joins** shown in `02_post_level_30_10_levels_spec.png`:

1. **Corner / Elbow Join (`CornerJoin`)**
   - Curved track rail with glowing directional chevrons; bends an incoming topple wave **90° left or right**. Rotatable in 90° increments prior to `IGNITE`.
2. **Spring Ramp / Catapult (`SpringRampJoin`)**
   - Coiled gold spring / angled launch ramp that launches the lead domino / kinetic spark **2 to 3 tiles forward** in a parabolic arc, clearing chasms, unbuildable voids, or stone blockers. Show a dotted parabolic landing indicator when selected/placed.
3. **Overpass / Crossover Join (`OverpassJoin`)**
   - Elevated translucent glass-and-gold arched bridge over a recessed ground channel. Allows two perpendicular domino waves to cross the exact same `(x, y)` cell independently without colliding or triggering each other.
4. **Capacitor / Delay Join (`CapacitorJoin`)**
   - Glass-domed induction coil node. Absorbs an incoming topple wave, fills a radial progress ring over **`1.2 seconds`**, and then discharges the outgoing wave forward—enabling synchronized dual-switch triggers and hazard timing.
5. **Warp Portal Pair (`WarpPortalJoin`)**
   - Linked pair of swirling purple vortex pads (`Portal A` <-> `Portal B`) connected by a faint particle tether. When a wave enters Portal A, momentum emerges instantaneously from Portal B in Portal B's exit orientation across disconnected grid islands.
6. **Color / Polarity Prism (`ColorPrismJoin`)**
   - Faceted crystal prism that refracts an incoming wave and converts its spark polarity to a target color (`Cyan`, `Coral`, `Magenta`). Color-locked gates and color-matched diamond goals only activate when struck by a matching polarity wave.
7. **Overdrive / Fever Rail (`OverdriveRailJoin`)**
   - Gold-and-lightning accelerator rail that boosts wave propagation speed to **`2.0x`** and grants high kinetic impulse (`isOverdriveCharged = true`), allowing the wave to smash through cracked stone barriers that stop standard dominoes.
8. **Pulse / Shockwave Join (`PulseShockwaveJoin`)**
   - Emits a non-destructive lateral magnetic shockwave **1 tile left and 1 tile right** upon impact, toppling parallel domino lines separated by thin walls without destroying adjacent tiles.
9. **Turntable / Dual-Phase Join (`TurntableJoin`)**
   - Circular brass-and-cyan gear dial supporting **two passes**: the first incoming wave crosses straight ahead and triggers a snappy 90° mechanical rotation, allowing a second returning wave to cross perpendicular across the same tile.
10. **Tri-Fork Splitter (`TriForkSplitterJoin`)**
    - Upgraded 3-way glowing Y/trident hub that splits one incoming topple wave into **three** simultaneous outgoing branches (left, straight, and right).

---

## 5. Level Blueprints (Levels 31–102) & Procedural Generator

Ingest `LEVEL_BLUEPRINTS_31_TO_102.json` included in this ZIP to build the 10 showcase milestone levels (Levels 31, 35, 42, 48, 55, 64, 72, 81, 90, 102) matching `02_post_level_30_10_levels_spec.png`, and extend the procedural level generator for Levels 31–1000+:
- **Solvability Verification:** Every generated level must run a headless/deterministic simulation check verifying that placing the dock's `K` joins in their target slots activates 100% of required diamond goal pedestals within timeout.
- **Difficulty Curve:** Scale board dimensions (`7x12` -> `9x14` -> `11x16`), active join count (`5` -> `10`), and mechanic combinations smoothly across level bands.

---

## 6. Verification & Build Checklist

1. Confirm zero compiler errors or missing prefab/material references across all scenes.
2. Disable `Development Build` when producing release builds (or keep clean HUD overlays without watermark overlap).
3. Test on Android portrait aspect ratios (`1080x2400` / `9:20` and `1080x1920` / `9:16`):
   - Verify top HUD (`Settings`, `LEVELS`, `LEVEL XX`, `Coins`, `SHOP`) has zero text/pill overlap.
   - Verify dock pieces stand upright at `JOINS 0/N` and place/rotate smoothly on `7x12`, `9x14`, and `11x16` boards.
   - Play-test showcase levels for all 10 new join mechanics and capture emulator verification screenshots.
