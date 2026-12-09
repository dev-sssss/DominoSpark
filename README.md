# Domino Spark

A chain-reaction puzzle game for Android and iOS, built in Unity 6 (URP). Each
level is an angled 3D board of domino runs, spring boosters, firecrackers,
colour switches and laser gates, with two to five gaps. Drag bridge pieces from
the tray into the glowing slots, tap a piece to rotate it, then press
**IGNITE**. A level clears only when every domino, crystal and piece falls in
one uninterrupted cascade, ending with the golden crown.

Everything is generated at runtime: meshes, textures, UI sprites and sound. The
project is source code plus one JSON file of 1,000 verified levels.

See [DESIGN_UPGRADES.md](DESIGN_UPGRADES.md) for the design analysis and the
changes made to the original brief.

## Running it

1. Install **Unity 6000.0 LTS** (the project was authored against 6000.0.23f1)
   with Android and/or iOS build support.
2. In Unity Hub choose **Add → Add project from disk** and select this
   `DominoSpark` folder. Unity resolves the packages in `Packages/manifest.json`
   (URP 17, uGUI, Test Framework) and creates the remaining project settings.
3. Run the menu **DominoSpark → Build Complete Scene**. It:
   - creates and assigns a URP asset if the project has none, or tunes the
     existing one;
   - saves material templates, so builds keep the shader variants, and a
     bloom/tonemapping profile under `Assets/Settings/`;
   - sets the player settings: product name "Domino Spark", bundle id
     `in.co.sssss.dominospark`, portrait, linear colour, IL2CPP and ARM64 on
     Android;
   - saves `Assets/Scenes/DominoSpark.unity` with the camera, sun, volume,
     event system and every manager wired, and adds it to the build settings.
4. Press **Play**. (Play in an empty, unsaved scene also works: a runtime
   bootstrap builds the same world.)

Other menus:
- **DominoSpark → Validate Level File** replays every level's solution in C#,
  compares the result with the generator's hash, and re-proves that each
  solution is unique.
- **DominoSpark → Reset Saved Progress** clears the saved progress.

### Controls

| Action | Input |
|---|---|
| Place a bridge | Drag it from the tray onto a glowing slot (dropping on a filled slot swaps) |
| Take a bridge back | Drag it off the board |
| Rotate | Tap a piece in the tray or on the board |
| Return all bridges | RESET |
| Start the cascade | IGNITE (glows once every slot is filled) |
| Speed up | Tap during the cascade |

Input goes through the legacy Input Manager by default. If the Input System
package is installed and enabled, `PointerInput` and the UI event system switch
to it automatically (asmdef version define `DOMINO_INPUT_SYSTEM`).

## Cascade Rules v1

These rules are implemented twice, in `Tools/generate_domino_levels.py` and
`Assets/Scripts/Simulation/ChainReactionEngine.cs`. Tests keep the two
identical.

**Grid**
- Cell index is `y * width + x`. Row `y = 0` is the south edge, nearest the
  camera.
- Directions are N=0 (+y), E=1 (+x), S=2, W=3.
- A tile's connected sides are a 4-bit mask (bit = 1 << dir). Rotating
  clockwise is `((m << 1) | (m >> 3)) & 0xF`.

**Tiles**

| Code | Tile | Behaviour |
|---|---|---|
| `S` | Starter | Ignited at tick 0. Topples toward its one output side. |
| `D` | Domino (straight, corner, T-split, cross) | Enter from any connected side; outputs are the other connected sides, one tick later. A hit on an unconnected side is a **dead end**. |
| `B` | Booster | Accepts only a wave travelling in its launch direction. Strikes the cell two steps along it, two ticks later (it crosses a one-cell chasm). |
| `W` | Switch (colour 0–3) | Behaves like a domino. Toppled at tick `t`, it opens every gate of its colour from tick `t + 1`. |
| `G` | Laser gate (colour 0–3) | Behaves like a domino once open. A hit while closed is **blocked**: the gate stays standing and can be toppled later. |
| `F` | Firecracker | A hit from any side lights it. Three ticks later it detonates: stones and crystals in its 3×3 shatter, and one tick after that every orthogonal neighbour (except empty floor, chasm, stone and crystal) is pushed outward. |
| `X` | Heavy stone | Stops a wave. Only a blast clears it. |
| `C` | Crystal | Shatters when hit. |
| `K` | Golden crown | Topples when hit. The generator always makes it the last target to fall. |
| `.` | Empty floor | A wave arriving here **fizzles**. So does a wave that leaves the board. |
| `_` | Chasm | Same as empty floor, drawn as an abyss. |
| `?` | Bridge slot | Takes a tray piece. An unfilled slot acts as empty floor. |

**Events and timing**
- Events run in strict `(tick, cell, code)` order from an integer priority
  queue, with a hard cap of 400 ticks.
- A level is solved when every target clears: starter, dominoes, boosters,
  switches, gates, firecrackers, stones, crystals, crown and placed pieces.
- A failure reports the first fizzle, or else the first blocked, dead-end or
  stone hit at a cell that never cleared, or else "unreached".

### Level file

`Assets/Resources/Levels/domino_levels.json` starts with a header (format,
version, seed, count, and the rule constants, which the game checks at load).
After the header comes one level per line:

```json
{"id": 64, "w": 5, "h": 9, "difficulty": 4,
 "rows": ["S11D50..."],
 "slots": [{"x": 0, "y": 4}, ...],
 "tray": [{"k": "D", "m": 12}, {"k": "F", "m": 15}, ...],
 "solution": [{"slot": 0, "tray": 1, "m": 3}, ...],
 "branches": 2, "boosters": 0, "firecrackers": 1,
 "gates": [{"c": 0, "switchTick": 9, "gateTick": 11, "slack": 2}],
 "fuseRace": true,
 "expect": {"targets": 27, "lastTick": 18, "crownTick": 18, "events": 31, "hash": 123456789},
 "analysis": {"placements": 96, "nodes": 41, "solutions": 1, "traps": {...}}}
```

The values above are illustrative. Each row holds 3 characters per cell: kind
code, mask in hex, colour digit.

## Tools and tests

Everything below runs without Unity.

```bash
cd Tools
python3 generate_domino_levels.py              # regenerate all 1,000 levels (multi-process)
python3 generate_domino_levels.py --verify     # re-check the shipped file
python3 generate_domino_levels.py --show 64    # print a level and its solution as text
python3 -m pytest -q test_domino_solver.py     # rules, solver and file tests
```

```bash
cd Tools/dotnet-tests
dotnet test                                    # the C# engine tests (Assets/Tests) on plain .NET
```

The same `ChainReactionTests.cs` also runs in Unity's Test Runner (EditMode).
It covers:
- switch-before-gate timing at the inclusive boundary
- blocked-gate re-entry
- the firecracker blast
- the 100% clear requirement
- determinism
- hash parity with the generator on all 1,000 levels
- solution uniqueness on all 1,000 levels
- topple kinematics

The generator and its tests need only standard-library Python 3. The tests are `unittest`-based, so `python3 -m unittest test_domino_solver` works without pytest.

### What the shipped level file contains

| | |
|---|---|
| Levels | 1,000, each proven to have exactly one valid tray placement |
| Gaps | 2 (39 levels), 3 (213), 4 (373), 5 (375) |
| Levels with laser gates | 948 |
| Fuse-race levels | 476 |
| Multi-branch levels | 984 |
| Levels with a decoy tray piece | 608 |
| Average difficulty (1–10) | 2.9 for levels 1–100, rising to 8.0 for levels 601–1000 |
| Largest board | 9 × 12 |

## Code map

```
Assets/Scripts/
  Simulation/            engine-free assembly (also compiles under plain .NET)
    BoardModel.cs          directions, tiles, board, tray pieces, level definition
    ChainReactionEngine.cs Cascade Rules v1, event log, topple ODE + quaternion pivot
    CascadeSolver.cs       exact lazy-DFS uniqueness solver, placement counting
    LevelJson.cs           level file parser (dependency-free JSON)
  Gameplay/
    BoardGridManager.cs    cell <-> world mapping, floor, tiles, slots
    TileMechanism.cs       one tile's dominoes/parts and their event-driven motion
    TrayDragController.cs  3D tray, drag/swap/rotate, rewarded auto-place
    PointerInput.cs        mouse/touch, legacy or Input System
    DominoLevelController.cs game loop, rewards, ads, themes, settings
    DominoWorldFactory.cs  builds camera, sun, volume and managers (editor and runtime)
  Visuals/
    ProceduralDominoBuilder.cs beveled dominoes, switches, gates, boosters... + theme materials
    CascadeDirector.cs     plays a CascadeResult: timeline, cues, slow motion
    CascadeCameraTracker.cs orthographic fit, predictive follow, shake
    CascadeFx.cs           spark trails, explosions, shards, rubble, confetti, switch arcs
  Audio/ProceduralDominoAudio.cs  synthesised sounds, pentatonic clack ladder
  UI/UiKit.cs, UI/DominoHUD.cs    runtime uGUI: HUD, win/fail/shop/settings/levels panels
  Meta/                  progress (PlayerPrefs JSON), rewards, themes, haptics, IAdService
  Editor/DominoSceneBuilder.cs    DominoSpark menu
Assets/Tests/ChainReactionTests.cs
Tools/generate_domino_levels.py, Tools/test_domino_solver.py, Tools/dotnet-tests/
```

## Shipping notes

- **Ads.** `StubAdService` simulates a rewarded view and always rewards.
  Implement `IAdService` with your mediation SDK (AdMob, AppLovin MAX, LevelPlay)
  and assign it to `DominoLevelController.Ads` before `Start`. The placements
  are `place_bridge` and `fever_2x`.
- **Haptics.** On Android 8+ (API 26), short `VibrationEffect` one-shots are
  sent through JNI with an amplitude per strength. On older Android devices and
  on iOS, only heavy events vibrate (via `Handheld.Vibrate`, which is a long
  buzz). A native iOS Taptic plugin can replace that branch.
- **Progress** is saved as JSON in PlayerPrefs under `domino_spark_progress_v1`.
- **Verification status.**
  - The simulation, solver and level file are covered by the Python and C#
    test suites above, which pass.
  - The Unity scripts (runtime and editor) were compile-checked outside Unity
    against Unity 2021.3 reference assemblies, with stand-ins for the URP
    types they use, for editor, Android and iOS defines.
  - Not compile-checked: the Unity 6-only branches (`#if
    UNITY_2022_2_OR_NEWER` / `UNITY_2023_1_OR_NEWER`) and the Input System
    path.
  - Open the project in Unity 6 and play through a few levels before release.
