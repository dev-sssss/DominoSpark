# Domino Sparks — Expansion & UI Overhaul Pack

## Contents
- `CLAUDE_BUILD_PROMPT.md` — Complete, self-contained implementation prompt for Claude AI / Claude Code.
- `LEVEL_BLUEPRINTS_31_TO_102.json` — Structured data for grid size tiers (`7x12`, `9x14`, `11x16`) and the 10 showcase levels (Levels 31–102).
- `images/mockups/` — High-resolution visual specifications:
  - `01_ui_and_asset_style_variants.png` — UI & Asset Style Variants (Juicy Toybox, Neon Electro-Pop, Glassmorphic Chrome)
  - `02_post_level_30_10_levels_spec.png` — 10 Post-Level 30 Level Specs (5–10 Interactive Joins)
  - `03_board_7x12_level_36_mockup.png` — 7x12 Mobile Grid Mockup (Level 36)
  - `04_board_9x14_level_68_mockup.png` — 9x14 Mobile Grid Mockup (Level 68)
  - `05_board_11x16_level_96_mockup.png` — 11x16 Mobile Grid Mockup (Level 96)
- `images/reference_before/` — Before-state captures of Level 72 showing the HUD overlap and dock physics issues fixed in this spec.

## How to Use with Claude AI / Claude Code
1. Unzip this archive into your `DominoSpark` Unity project root (or a `_design_spec/` folder inside the repo).
2. Open Claude Code CLI or Claude Desktop pointed at your `DominoSpark` repository.
3. Instruct Claude:
   > `Read _design_spec/CLAUDE_BUILD_PROMPT.md, inspect all images in _design_spec/images/ and _design_spec/LEVEL_BLUEPRINTS_31_TO_102.json, and implement all changes cleanly across the DominoSpark Unity project.`
