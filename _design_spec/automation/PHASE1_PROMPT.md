FIRST: open `_design_spec/PROGRESS.md`. If it has an `OWNER FEEDBACK` section with unchecked items (F1-F6), they are the top priority: the owner judged the build visually and found it lacking. Do them before anything else, verify them with emulator screenshots compared against the mockups, and tick them off.

Read `_design_spec/CLAUDE_BUILD_PROMPT.md`, inspect all images in `_design_spec/images/` (open every PNG with
your Read tool and study it: the mockups are the visual target, and the `reference_before` captures show the bugs to
remove), read `_design_spec/LEVEL_BLUEPRINTS_31_TO_102.json`, and implement all of the changes cleanly across the
DominoSpark Unity project.

Context you need about this repo (inspect the code to confirm):
- All visuals, UI and audio are generated in code (`Assets/Scripts/Visuals`, `Assets/Scripts/UI/UiKit.cs` and
  `DominoHUD.cs`, `Assets/Scripts/Audio`). There are no imported art assets, and the scene is rebuilt by
  `Assets/Scripts/Editor/DominoSceneBuilder.cs`. Keep this procedural approach: build the Juicy Toybox look, the 13
  join meshes, the pedestals, emitters and particle effects procedurally (meshes, materials, gradients, URP
  lighting and post-processing). Do not depend on downloading assets.
- Cascade rules are implemented twice and must stay identical: `Tools/generate_domino_levels.py` (the generator and
  solver) and `Assets/Scripts/Simulation/ChainReactionEngine.cs` (the runtime). `domino_levels.json` levels carry
  `expect.hash`, and the existing tests check that both implementations agree. Every new join type must be
  implemented in both, with tests for each mechanic.
- Levels live in `Assets/Resources/Levels/domino_levels.json` (currently 1000 levels, format
  `domino-spark-levels`, version 1). The new joins and larger grids need a level format version bump. Keep the
  runtime able to load the old format. Owner's decision: the app ships exactly 500 built-in levels. Regenerate
  the level file with the extended generator to contain levels 1-500: 1-30 use the onboarding tier, 31-55 use
  7x12, 56-80 use 9x14, and 81-500 use 11x16, with the 10 showcase levels at their milestone ids. Every level
  must pass the deterministic solvability check (unique solution, 100% of goals reached). Levels after 500 will
  only arrive over the air (phase 2). If a saved game points past level 500, clamp it to the last available level
  instead of crashing.
- The existing mechanics (bridges, splitters, boosters, firecrackers, colour switches, laser gates, crowns) must keep
  working. Map the spec's `Bridge/Path`, `Splitter` and `Bomb` onto the existing pieces where they are the same
  thing instead of duplicating them.
- Ads go through `Assets/Scripts/Meta/AdService.cs` (simulated in development builds). Fix the 2x FEVER COINS payout
  so the total earned is exactly 2x.
- Apply the top HUD, dock and tray, bottom bar (RESET / IGNITE / HINT) and victory modal fixes exactly as the spec
  describes, using `before_01`-`before_04` as the defects and `03`-`05` as the target layout.

Order of work:
1. The critical bug fixes (spec section 1).
2. The join architecture and the 10 new joins, in both the simulation and the generator, with tests.
3. Dynamic grid scaling and camera framing (section 3), including tap-to-place plus drag with a ghost preview.
4. Themes (owner's decision, overrides spec section 2's "purchasable" wording): build all three themes, Juicy
   Toybox (the default), Neon Electro-Pop and Glassmorphic Chrome, to the full quality of the mockup, and make all
   of them FREE and selectable at any time from a THEMES picker (reachable from SHOP and from settings, with a live
   preview). The choice is saved and applied instantly to the board, tiles, dominoes, joins, pedestals, background,
   lighting, particles and the whole UI.
   Make themes data-driven so that new themes can later be downloaded without an app update: define a serializable
   `ThemeDefinition` (id, name, version, price in coins with 0 = free, palette for every board, domino, UI and FX
   colour, background gradient, material parameters such as metallic, smoothness, emission, transparency and
   rim glow, a choice from built-in style presets such as pip style, tile bevel, join look and UI pill shape, particle
   colours, post-processing settings, and optional texture references by URL plus sha256). Every visual reads from
   the active `ThemeDefinition`, with no hard-coded theme colours left. Ship the three built-in themes as JSON files
   in `Assets/Resources/Themes/`, loaded through the same loader that will later read downloaded themes. Document
   the theme JSON schema in `_design_spec/THEME_SCHEMA.md`.
5. The level generator extension, the 10 showcase levels, and regenerating the level file (section 5).
6. Verification (section 6): EditMode tests green, the headless Android APK builds with zero errors, and then
   install it on the emulator and play-test levels 1, 31, 36, 48, 64, 68, 72, 81, 90, 96 and 102. To reach high
   levels quickly, add a development-only level-jump option in the existing LEVELS panel or settings. Save
   screenshots in `_design_spec/verification/` (`level_XX.png`) and record any remaining issues in PROGRESS.md.

Budget: this whole phase has only about $38 of API spend, so work economically. Read large files in parts, avoid
re-reading files you already know, build the APK at most twice (once mid-way to catch errors, once at the end), and
run the slow level regeneration once. If the money runs short, finish the items in the order above and record in
PROGRESS.md what is left.

When everything in the spec is implemented, the APK builds cleanly, and the verification screenshots exist, add the
line `PHASE1_DONE` at the very end of `_design_spec/PROGRESS.md` and commit. Do not write that line before then.
