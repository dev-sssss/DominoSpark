FIRST: open `_design_spec/PROGRESS.md`. If it has an `OWNER FEEDBACK` section with unchecked items (F1-F6), they are the top priority: the owner judged the build visually and found it lacking. Do them before anything else, verify them with emulator screenshots compared against the mockups, and tick them off.

Phase 2: over-the-air level packs. Make the game pick up new levels from the internet without an app update.

Read `_design_spec/PROGRESS.md` first. Phase 1 (UI overhaul, new joins, large grids) should already be done. If
`PHASE1_DONE` is missing, note it in PROGRESS.md and still do this phase on top of whatever is there.

The hosting service will be built later (S3 + CloudFront behind `sssss.co.in`). Your job is the game side, plus a
publishing tool and a written contract that the service will implement exactly.

## Contract (implement exactly; record it in `_design_spec/LEVEL_SERVICE_CONTRACT.md`)
- Base URL: `https://sssss.co.in/domino-spark/levels/`. Keep it in one place
  (`RemoteLevelConfig`, a ScriptableObject or a static class). In Development builds it can be overridden by the
  launch argument `-levelsBaseUrl <url>` (on Android, passed through the `unity` intent extra) or a PlayerPrefs key,
  so it can be tested against a local server.
- `GET {base}manifest.json` returns:
  ```json
  {
    "schema": 1,
    "game": "domino-spark",
    "updatedAt": "2026-12-11T00:00:00Z",
    "minAppVersion": "1.0.0",
    "packs": [
      {
        "id": "pack-0001",
        "firstLevel": 501,
        "lastLevel": 600,
        "levelFormatVersion": 2,
        "url": "packs/pack-0001.json",
        "sha256": "<hex of the pack file bytes>",
        "bytes": 123456
      }
    ],
    "retiredPacks": []
  }
  ```
  `url` is relative to the base URL (an absolute https URL must also work). The manifest is served with a short cache
  (`Cache-Control: max-age=300`) and an ETag. Pack files are immutable (a new version means a new id) and are
  cached long-term.
- A pack file uses the same schema as `Assets/Resources/Levels/domino_levels.json` (`format`, `version`, `rules`,
  `levels`) and contains only levels `firstLevel..lastLevel`, with ids continuing after the 500 bundled levels.

## Client behaviour (Unity, `UnityWebRequest`, no new third-party packages)
- Check on app start and whenever the player is within 20 levels of the last available level, at most once every
  6 hours unless the manifest's ETag changed. Send `If-None-Match`; use a 10 s timeout; never block or slow
  gameplay; work fully offline.
- For each pack the player does not have yet, skip it if `levelFormatVersion` is newer than this build's engine
  supports or `minAppVersion` is above `Application.version`. Otherwise download it, verify the byte length and
  sha256, parse it, and validate EVERY level by replaying its solution through `ChainReactionEngine` against
  `expect.hash` (reuse the existing validator). Reject the whole pack on any failure and log why.
- Store accepted packs atomically (write a temp file, then rename) in `Application.persistentDataPath/remote_levels/`,
  load them on start, and merge them after the bundled levels in the level repository. Level select, progress,
  stars and the "last level" logic must see the new levels. Ids already present in the bundle are never overridden.
  `retiredPacks` are removed from disk and hidden.
- Make sure the Android build has internet permission. Do not enable cleartext HTTP in release builds. Development
  builds may allow it, for local testing only.
- Unit tests (EditMode) for: manifest parsing, version gating, hash mismatch rejection, invalid-level rejection, merge
  ordering, and offline fallback (use an injectable HTTP interface with a fake implementation).

## Over-the-air themes (same service, same rules)
Phase 1 made themes data-driven (`ThemeDefinition`, JSON in `Assets/Resources/Themes/`, schema in
`_design_spec/THEME_SCHEMA.md`). Extend the manifest with a `themes` array:
```json
"themes": [
  { "id": "sunset-arcade", "version": 1, "themeSchema": 1, "minAppVersion": "1.0.0",
    "url": "themes/sunset-arcade-v1.json", "sha256": "<hex>", "bytes": 4567,
    "assets": [ { "url": "themes/sunset-arcade-v1/bg.png", "sha256": "<hex>", "bytes": 81234 } ] }
],
"retiredThemes": []
```
- Download new or updated themes (a higher `version` for the same id) and their optional textures. Verify the sizes
  and sha256 values, reject an unknown `themeSchema`, validate every field (colours parse, values are within safe
  ranges, presets exist), and store everything atomically in `Application.persistentDataPath/remote_themes/`.
  Downloaded themes appear in the THEMES picker next to the built-in ones (free when `price` is 0, otherwise
  unlockable with coins). If the active theme is retired, missing or broken, fall back to Juicy Toybox without
  crashing.
- Theme textures are limited to PNG/JPG of at most 2048 px and 2 MB each, loaded with `ImageConversion.LoadImage`.
  Code, shaders and asset bundles are never downloaded.
- Add EditMode tests for theme parsing, validation and fallback. Extend `Tools/publish_level_pack.py` (or add
  `Tools/publish_theme.py`) to publish a theme JSON with its assets into `Build/levels_cdn/themes/` and update the
  manifest. Publish one sample remote theme (an original fourth palette) so the service can be tested end to end,
  and verify on the emulator that it downloads and can be selected (`_design_spec/verification/ota_theme_*.png`).
- Document the themes part of the contract in `_design_spec/LEVEL_SERVICE_CONTRACT.md`.

## Publishing tool (for the service we will build next)
- `Tools/publish_level_pack.py`: takes a level range (and optionally generates new levels with the existing generator
  continuing after the current last id), writes `Build/levels_cdn/packs/pack-XXXX.json` and an updated
  `Build/levels_cdn/manifest.json` with sha256 and byte counts, and validates the output with the Python simulator.
  Generate the first over-the-air pack, exactly 100 new levels (501-600, the 11x16 tier, the same difficulty curve
  continuing), into `Build/levels_cdn/` (it is git-ignored). Also keep a copy of that pack and its manifest in
  `LevelPacks/` (committed) so the service can be
  tested with real files. Document the upload layout (S3 key structure and the cache headers per file) in the
  contract file.

## Verify
- EditMode tests pass, and the headless APK builds cleanly.
- On the emulator: serve `Build/levels_cdn/` with `python3 -m http.server 8765` and `adb reverse tcp:8765 tcp:8765`,
  launch the Development APK with `-levelsBaseUrl http://127.0.0.1:8765/`, confirm the pack downloads, is validated
  and appears in level select, and that level 501 is playable. Save screenshots to
  `_design_spec/verification/ota_*.png`. Stop the HTTP server afterwards.

Budget: this phase has only about $12 of API spend. Work economically, and build the APK once at the end.

When done, add the line `PHASE2_DONE` at the very end of `_design_spec/PROGRESS.md` and commit.
