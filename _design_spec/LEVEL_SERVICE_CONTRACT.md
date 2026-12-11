# Domino Spark level & theme service contract (v1)

The game downloads new levels and themes from a static file service without an app
update. The service is plain static hosting (S3 + CloudFront behind `sssss.co.in`);
there is no API server. This document is the contract the service implements exactly.

Game side: `Assets/Scripts/Meta/Remote/` (`RemoteLevelConfig`, `RemoteManifest`,
`RemoteContentService`, `RemoteContentManager`, `ThemeValidator`) and
`Assets/Scripts/Simulation/LevelPackValidation.cs`.
Publishing: `Tools/publish_level_pack.py`, `Tools/publish_theme.py`.
Sample files: `LevelPacks/` (committed copy of what goes on the CDN).

## 1. Base URL

```
https://sssss.co.in/domino-spark/levels/
```

Defined once in `RemoteLevelConfig.DefaultBaseUrl`. Development builds only may
override it with the launch argument `-levelsBaseUrl <url>` (Android:
`adb shell am start -n in.co.sssss.dominospark/com.unity3d.player.UnityPlayerGameActivity -e unity "-levelsBaseUrl http://127.0.0.1:8765/"`)
or the PlayerPrefs string `domino_spark_levels_base_url`. Release builds ignore both,
and only ever use `https://`. Plain `http://` is allowed in Development builds only
(`PlayerSettings.insecureHttpOption = DevelopmentOnly`).

## 2. Files and S3 layout

All keys are under the prefix `domino-spark/levels/` of the bucket behind `sssss.co.in`.

| S3 key | Content-Type | Cache-Control | Notes |
|---|---|---|---|
| `domino-spark/levels/manifest.json` | `application/json` | `public, max-age=300` | Mutable. Must send an `ETag` and honour `If-None-Match` with `304 Not Modified` (S3/CloudFront do this by default). |
| `domino-spark/levels/packs/pack-XXXX.json` | `application/json` | `public, max-age=31536000, immutable` | Immutable. A changed pack is published under a new id. |
| `domino-spark/levels/themes/<id>-v<version>.json` | `application/json` | `public, max-age=31536000, immutable` | Immutable; a new theme version gets a new file name. |
| `domino-spark/levels/themes/<id>-v<version>/<file>.png\|.jpg` | `image/png` / `image/jpeg` | `public, max-age=31536000, immutable` | Theme textures. |

Upload order: packs and theme files first, the manifest last (so the manifest never
points at a missing file). Invalidate only `manifest.json` on CloudFront (or rely on
the 300 s max-age). Gzip/brotli transfer encoding is fine: sizes and hashes are of the
decoded file bytes. Serve over HTTPS only (TLS 1.2+); CORS is not needed.

## 3. Manifest (`GET {base}manifest.json`)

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
      "minAppVersion": "1.0.0",
      "url": "packs/pack-0001.json",
      "sha256": "<lower-case hex sha256 of the pack file bytes>",
      "bytes": 141208
    }
  ],
  "retiredPacks": [],
  "themes": [
    { "id": "sunset-arcade", "version": 1, "themeSchema": 1, "minAppVersion": "1.0.0",
      "url": "themes/sunset-arcade-v1.json", "sha256": "<hex>", "bytes": 1965,
      "assets": [ { "url": "themes/sunset-arcade-v1/bg.png", "sha256": "<hex>", "bytes": 83204 } ] }
  ],
  "retiredThemes": []
}
```

Rules (the client enforces all of them):

- `schema` must be `1` and `game` must be `"domino-spark"`, otherwise the whole manifest is ignored.
- `minAppVersion` (manifest level, and optionally per pack/theme): dotted numeric version
  compared with the app's `Application.version`; content above the app version is skipped.
- `id` (packs and themes): `^[a-z0-9][a-z0-9_-]{0,47}$`. Pack ids are `pack-0001`, `pack-0002`, ... in level order.
- `url`: relative to the base URL (no leading slash needed) or an absolute `https://` URL.
- `sha256`: 64 lower-case hex digits of the exact file bytes; `bytes`: exact length.
  A mismatch rejects the download (retried on a later check, since it may be a transfer problem).
- Packs: `firstLevel..lastLevel` are contiguous and continue after the previous pack
  (the bundle holds 1-500). At most 2000 levels and 16 MB per pack.
  `levelFormatVersion` is the pack file's `version` field; this build supports `2`; newer packs are skipped.
- Themes: `themeSchema` must be `1` (others are skipped). Theme JSON at most 64 KB;
  at most 4 assets, each a `.png`/`.jpg`/`.jpeg` file of at most 2 MB and 2048x2048 px.
  Theme ids must not collide with the built-in ids `juicy_toybox`, `neon_electro_pop`, `glassmorphic_chrome`.
  A new `version` for the same `id` replaces the installed one.
- `retiredPacks` / `retiredThemes`: ids the client deletes from disk and hides. Do not
  reuse a retired id. Retiring a pack hides its levels after the next app start (progress
  and stars stay saved); later packs are not shown while there is a gap in the level ids.
- Unknown extra fields are ignored, so the manifest can grow compatibly.

## 4. Pack file

Same schema as `Assets/Resources/Levels/domino_levels.json`:

```json
{
  "format": "domino-spark-levels",
  "version": 2,
  "seed": 53473,
  "count": 100,
  "rules": { "version": 2, "dominoDelay": 1, "boosterDelay": 2, "fuseDelay": 3, "blastDelay": 1, "switchLatency": 1, "maxTick": 400, "springDelay": 2, "springDist": 3, "capacitorDelay": 9, "warpDelay": 1 },
  "levels": [ { "id": 501, ... }, ..., { "id": 600, ... } ]
}
```

It contains exactly levels `firstLevel..lastLevel` in id order. The client rejects the
whole pack if: the file does not parse; `version` is unsupported; the `rules` differ from
the build's cascade rules; any id is out of sequence; or any level's recorded solution,
replayed through `ChainReactionEngine`, does not clear the board with exactly
`expect.hash` / `expect.events`. A pack whose content fails validation is remembered by
its sha256 and never downloaded again.

## 5. Theme file

A theme document as described in `_design_spec/THEME_SCHEMA.md` (`schema` 1). Its
`id` and `version` must equal the manifest entry. Texture references:

```json
"textures": [ { "slot": "background", "url": "themes/sunset-arcade-v1/bg.png", "sha256": "<hex>" } ]
```

`url` must be one of the manifest entry's `assets` urls (and `sha256`, when present,
must match). Supported slots: `background` (replaces the table gradient behind the
board). Validation: every palette colour parses as `#RGB[A]`/`#RRGGBB[AA]`; numbers are
within safe ranges (metallic/smoothness/transparency/vignette 0..1, emissions and
rimGlow 0..4, sunIntensity 0..4, sunPitch -90..90, sunYaw -360..360, bloom 0..5,
bloomThreshold 0..2, saturation/contrast -100..100); style values are built-in presets
(`pipStyle`: recessed_gold|neon_dot|etched_glass, `tileBevel`: soft|sharp|glass,
`joinLook`: candy_gold|neon_tube|chrome_glass, `pillShape`: rounded|capsule|squircle);
`name` 1-32 characters; `price` 0..100000 coins (0 = free, otherwise bought with coins
in the THEMES picker). Images are checked for a PNG/JPEG signature and size and decoded
with `ImageConversion.LoadImage`. Code, shaders and asset bundles are never downloaded.

## 6. Client behaviour (for reference)

- Checks on app start and when the player starts a level within 20 levels of the last
  available level, at most once every 6 hours (Development builds with a base-URL
  override also check on every start). Sends `If-None-Match` with the last ETag;
  `304` re-uses the cached manifest (so a transiently failed download is retried).
  10 s timeout for the manifest, 30 s for pack/asset files. Offline or failed checks
  do not start the 6 hour throttle and never block gameplay.
- Downloads run as coroutines; pack validation runs on a worker thread.
- Accepted files are written to a temp file and renamed (`*.tmp` → final) in
  `Application.persistentDataPath/remote_levels/<packId>.json`; themes are written to
  `remote_themes/<id>.partial/` and renamed to `remote_themes/<id>/`.
  `remote_state.json` keeps the ETag, last check time, cached manifest and rejected hashes.
- On start the installed packs are merged after the bundled levels (bundle ids are never
  overridden; only levels that continue the id sequence are added). Level select,
  progress, stars and "next level" see them; a player who had cleared the old last level
  gets the first new one unlocked.
- If the active theme is retired, missing or broken, the game falls back to Juicy Toybox.

## 7. Publishing

```bash
# levels: generate the next 100 with the generator, verify with the Python simulator, write pack + manifest
python3 Tools/publish_level_pack.py --first 601 --last 700 --generate
# themes: validate a theme folder (theme.json + textures) and publish it
python3 Tools/publish_theme.py path/to/theme-folder
python3 Tools/publish_theme.py --retire some-theme
# upload (manifest last)
aws s3 sync Build/levels_cdn/packs  s3://<bucket>/domino-spark/levels/packs  --cache-control "public, max-age=31536000, immutable" --content-type application/json
aws s3 sync Build/levels_cdn/themes s3://<bucket>/domino-spark/levels/themes --cache-control "public, max-age=31536000, immutable"
aws s3 cp   Build/levels_cdn/manifest.json s3://<bucket>/domino-spark/levels/manifest.json --cache-control "public, max-age=300" --content-type application/json
```

`Build/levels_cdn/` is git-ignored; `LevelPacks/` holds a committed copy of pack-0001
(levels 501-600, 11x16 tier), the sample theme `sunset-arcade` v1 and their manifest.

Local test: `cd Build/levels_cdn && python3 -m http.server 8765`, `adb reverse tcp:8765 tcp:8765`,
launch a Development build with `-levelsBaseUrl http://127.0.0.1:8765/`.
