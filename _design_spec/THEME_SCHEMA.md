# Domino Spark theme JSON schema (schema 1)

Themes are plain JSON documents parsed by `ThemeDefinition.FromJson`
(`Assets/Scripts/Meta/ThemeDefinition.cs`). Built-in themes live in
`Assets/Resources/Themes/*.json` and are loaded by `ThemeLibrary.EnsureLoaded()`.
A downloaded theme (phase 2) is installed with `ThemeLibrary.Register(json)`: the same
parser, so a new theme needs no app update. A theme with the same `id` and an equal or
higher `version` replaces the older one.

Unknown fields are ignored; missing fields fall back to the Juicy Toybox defaults, so
older apps can read newer themes as long as `schema` is not higher than they support.

| Field | Type | Meaning |
|---|---|---|
| `schema` | int | Schema version. Apps reject themes with a higher schema than `ThemeDefinition.SchemaVersion`. |
| `id` | string | Unique, stable id (`snake_case`). Saved in `PlayerProgress.SelectedTheme`. Required. |
| `name` | string | Display name in the THEMES picker. |
| `version` | int | Content version of this theme; higher replaces lower. |
| `price` | int | Price in coins. `0` = free. (All shipped themes are free.) |
| `palette` | object | Colours, as `#RRGGBB` or `#RRGGBBAA` strings (see below). |
| `material` | object | Material and lighting numbers (see below). |
| `style` | object | Choices from the built-in procedural presets (see below). |
| `post` | object | URP post-processing (see below). |
| `particleColors` | string[] | Colours used by sparks and confetti bursts. |
| `textures` | object[] | Optional texture overrides: `{ "slot", "url", "sha256" }`. |

## `palette`
| Key | Used for |
|---|---|
| `backgroundTop`, `backgroundBottom` | Studio backdrop gradient (camera background uses the bottom colour). |
| `frame` | Rounded tray frame under the board. |
| `tileA`, `tileB`, `tileSide` | Checkerboard tiles and their sides / dock shelf. |
| `slot`, `slotGlow` | Empty join slots and their highlight ring. |
| `abyss` | Chasm (void) cells. |
| `dominoBody`, `dominoPip`, `dominoPipGlow`, `dominoEdge` | Dominoes: body, pips, pip emission, hub posts. |
| `joinMetal`, `joinAccent` | Join bodies (springs, rails, overpass, turntable) and their glowing accents. |
| `emitterA`, `emitterB` | Start emitter crystal and the starter domino accent. |
| `goal` | Goal pedestals / crystals. |
| `polarityCyan`, `polarityCoral`, `polarityMagenta` | Prism / colour-locked goal colours 1, 2, 3 (magenta also tints portals). |
| `uiInk`, `uiInkSoft`, `uiCream` | Dark pills, secondary text, light cards and text. |
| `uiPrimary` | IGNITE and primary actions. |
| `uiGold` | Stars, coins, fever button, IGNITE rim. |
| `uiSuccess` | HINT and positive actions. |
| `uiInfo` | Informational accents. |
| `uiShop` | SHOP pill, section headers. |
| `uiMuted` | Disabled / empty stars. |
| `spark`, `confetti` | Topple sparks and celebration confetti. |
| `sun`, `ambientSky`, `ambientEquator`, `ambientGround` | Directional light colour and trilight ambient. |

## `material`
| Key | Range | Meaning |
|---|---|---|
| `dominoMetallic`, `dominoSmoothness` | 0-1 | Domino surface. |
| `dominoEmission` | 0-1 | Self-glow of the domino body. |
| `tileSmoothness` | 0-1 | Board tiles. |
| `joinMetallic`, `joinSmoothness` | 0-1 | Join bodies. |
| `joinEmission` | 0-2 | Glow strength of join accents. |
| `transparency` | 0-1 | Glass amount (overpass decks, capacitor domes). |
| `rimGlow` | 0-1 | Strength of additive rim / ring glows. |
| `sunIntensity`, `sunPitch`, `sunYaw` | | Directional light. |

## `style`
| Key | Values |
|---|---|
| `pipStyle` | `recessed_gold`, `neon_dot`, `etched_glass` |
| `tileBevel` | `soft`, `sharp`, `glass` |
| `joinLook` | `candy_gold`, `neon_tube`, `chrome_glass` |
| `pillShape` | `rounded`, `capsule`, `squircle` |

Unknown values fall back to the first value in each list.

## `post`
| Key | Meaning |
|---|---|
| `bloom`, `bloomThreshold` | URP Bloom intensity / threshold. |
| `vignette` | URP Vignette intensity. |
| `saturation`, `contrast` | URP Color Adjustments (-100..100). |

## `textures`
Optional. `slot` names a procedural texture to replace (`domino_face`, `background`,
`tile`). `url` is an HTTPS URL; `sha256` is the lowercase hex digest the download must
match before it is used. Phase 1 ships no textures and ignores this list; the downloader
(phase 2) must verify the digest and fall back to the procedural texture on mismatch.

## Minimal example
```json
{ "schema": 1, "id": "mint_dream", "name": "Mint Dream", "version": 1, "price": 0,
  "palette": { "tileA": "#9EE6C9", "tileB": "#7FD6B5", "dominoBody": "#FFFFFF" } }
```
