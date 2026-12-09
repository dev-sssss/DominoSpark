# Domino Spark: design upgrades

The brief asked for a critical look at grid topology, chain timing, tile
interactions and camera framing, with the improvements built into the code.
This file records each change: the problem with the literal brief, what was
built instead, and where to find it.

## 1. Chain timing and simulation

### 1.1 A discrete causal graph instead of physics dominoes
**Problem.** A physics-engine cascade (rigid bodies knocking into each other)
is not deterministic across devices, frame rates or solver iterations. It can
stall halfway, double-hit, or jitter apart. That is fatal for a puzzle whose
levels promise exactly one correct answer.

**Upgrade.** The cascade is a deterministic directed graph, "Cascade Rules v1".
Toppling a tile schedules hits on the tiles its sides point at, a fixed number
of ticks later. Events run from an integer priority queue keyed
`tick * (cells * 16) + cell * 16 + code`, so the outcome is a pure function of
the board.
- A hard cap (`MaxTick = 400`) means it can never loop.
- Every failure gets a named reason: gate blocked, dead end, stone, fizzle,
  unreached or tick limit.

`Simulation/ChainReactionEngine.cs`, `Tools/generate_domino_levels.py`.

### 1.2 Two implementations held identical by hash
**Problem.** The level generator (Python) and the game (C#) must agree to the
event, or levels sold as solvable will not be.

**Upgrade.** Both implementations run the same rules. Every level stores an
FNV-1a hash of its solved event log, plus the event count, last tick and crown
tick. `Assets/Tests/ChainReactionTests.cs` replays all 1,000 levels in C# and
compares them. The editor menu *DominoSpark → Validate Level File* does the
same inside Unity.

### 1.3 Real rigid-body motion, applied kinematically
**Problem.** Discrete ticks on their own would look like a slideshow.

**Upgrade.** Each domino's fall solves the equation for a block pivoting
about its leading bottom edge:

`θ'' = 3g(H sinθ − T cosθ) / (2(H² + T²))`

It is integrated once with RK4 into a lookup table and applied as a quaternion
about that edge, so the domino never slides or interpenetrates.
- Each domino starts at the moment the wave reaches its position inside the
  tile, so a run looks like one continuous wave.
- The last domino of a run lies flatter (86°) than mid-run dominoes, which rest
  on their neighbour (66°).

`ToppleProfile`, `ToppleKinematics` (ChainReactionEngine.cs), `Gameplay/TileMechanism.cs`.

### 1.4 The whole cascade is known before it plays
Ignition simulates the full result first, then `Visuals/CascadeDirector.cs`
plays it like a script:
- Every tile's motion is scheduled up front against one cascade clock, so a slow
  frame cannot desynchronise neighbours.
- Sound, particles, haptics and camera cues fire as the clock passes them.
- A tap fast-forwards (×3.2).

### 1.5 Switch latency and gate semantics, defined and tested
**Problem.** "Switch before gate" is ambiguous at the boundary. What happens
when both are hit in the same tick? And what happens to a wave that reaches a
closed gate?

**Upgrade.**
- A switch toppled at tick `t` opens its colour's gates from tick `t + 1`. The
  boundary is inclusive and covered by parameterised tests in both languages.
- A blocked gate stays standing. Another path can still topple it after it
  opens, so loops and late arrivals behave consistently.
- The switch sends a visible energy arc to its gates, timed to land as they
  open, so players can read the cause and effect.

### 1.6 Fuse races: timing as the puzzle
**Problem.** With every tile on a one-tick delay, a gate trap is usually
trivially won or trivially lost. Wrong placements almost never fail *because*
of timing, so the switch-and-gate mechanic carried no tension (the first
generator measured zero gate traps).

**Upgrade.** A firecracker's 3-tick fuse is used as a deliberate delay piece.
From level 61 the generator builds races:
- The gate sits where its branch would arrive 1–3 ticks too early, unless the
  firecracker is placed on that branch.
- The fuse cell is always a gap, and the tray always contains an alternative
  piece that fits it.
- Wrong placements fail with *gate blocked*. The generator rejects any race
  that cannot produce that failure.

The shipped file has 476 race levels and 13,713 gate-blocked trap placements.

### 1.7 The crown always falls last
The generator places the golden crown strictly after every other target. The
slow-motion finale (timeScale 0.35 for 0.4 s of real time) can then trigger on
the crown's own fall, taken from the precomputed timeline, and it never cuts
off unfinished action.

## 2. Grid topology

### 2.1 One representation for every tile
Each cell carries a 4-bit side mask (N=1, E=2, S=4, W=8), and rotating means
rotating the bits. The same representation serves:
- the engine
- the generator
- the solver (piece class = kind + canonical mask, so identical pieces are not
  counted twice)
- the tray (tap to rotate)
- the visuals: straights, corner arcs, T-splits and crosses are laid out from
  the mask.

### 2.2 Dominoes topple from either end
**Problem.** Directional domino tiles make players fight arrows rather than
think about routing. A wrong-way straight is a frustrating, unreadable failure.

**Upgrade.** Domino runs are bidirectional: a wave enters from any connected
side and exits through the others. Direction exists only where it *is* the
mechanic (the starter and the booster), so rotation matters for routing
(straight vs corner orientation), not for guessing arrows.

### 2.3 Boards that use the screen
- Layouts grow as trees with openness weighting, so branches spread across the
  board instead of clumping.
- An adjacency rule stops unrelated runs from touching by accident.
- Boards are trimmed and edge-eroded to their content (minimum 5×6, largest
  shipped board 9×12), which suits a portrait phone.

### 2.4 Chasms are real cells
A chasm is a `Void` tile rendered as a dark abyss. A booster lands exactly two
cells along its launch direction, and a wave that runs into a chasm or off the
board *fizzles* with a named failure.

## 3. Tile interactions

### 3.1 TNT merged into the firecracker
**Problem.** Separate TNT barrels and firecrackers would be two explosives with
overlapping roles.

**Upgrade.** One firecracker tile does both jobs:
- Any wave lights it. Three ticks later it shatters every stone and crystal in
  its 3×3 neighbourhood, which is the brief's "clear a 3×3 cluster of heavy
  stones".
- One tick after that it pushes all four orthogonal neighbours outward.

It is a demolition charge and a four-way relay in one. Blast pushes skip empty
floor, chasms, stones and crystals, so explosions do not spray meaningless
fizzles.

### 3.2 An exact win condition
Targets are the starter, dominoes, boosters, switches, gates, firecrackers,
stones, crystals and the crown, plus every placed piece. A level is won only
when **all** of them clear in one ignition. This makes the brief's "100% of
target dominoes and crystals" exact, and it gives the fail screen a precise
"23/27 toppled (85%)".

### 3.3 Slots, decoys and the IGNITE button
- An unfilled slot behaves as empty floor, but IGNITE glows only once every
  slot is filled. An accidental early tap cannot cost a star.
- From level 90 the tray can hold a decoy piece. The solver still proves that
  exactly one placement clears the board, counting identical pieces as one
  class.

## 4. Level generation and verification

- **Exact lazy solver.** Instead of trying every placement (up to 107,520 on
  the hardest levels), the solver simulates until the wave first reaches an
  unfilled slot, then branches only over the distinct pieces that could go
  there. It is exact, it is cross-checked against brute force in the tests, and
  it proves uniqueness on all 1,000 levels in both Python and C#.
- **Traps fail safely.** Every wrong placement ends with a named reason; none
  hits the tick limit. Totals across the file:
  - 212k placements leave a slot unreached
  - 86k fizzle
  - 85k dead-end
  - 13.7k gate-blocked
  - 2.4k stone-blocked
  - 699 leave other targets unreached
- **Curve.**
  - Mechanics are introduced in order: single path (1–5), T-splits (6–10),
    boosters (11–20), gates (21–40), firecrackers (41–60), fuse races (61–70).
  - Gaps grow from 2 to 5.
  - Average difficulty rises from 2.9 (levels 1–100) to 8.0 (601–1000).

## 5. Camera framing

### 5.1 Orthographic and angled
**Problem.** A perspective isometric camera shrinks far slots and skews the
grid, so on a phone the finger lands on the wrong cell.

**Upgrade.** An orthographic camera pitched at 54° with no yaw. The grid stays
screen-aligned, every cell is the same size on screen, and the 3D read comes
from lighting, shadows and bevels.

### 5.2 Framing is solved, not tuned
`Visuals/CascadeCameraTracker.cs` projects the board's bounds into the camera's
rotation frame and solves the orthographic size and offset. The board lands
exactly in the part of the screen that the HUD, notch and home indicator leave
free. The HUD reports its real bar heights from the live canvas each frame.

### 5.3 A camera that leads the cascade
During a cascade, the camera frames the cells falling now *and* those that will
fall in the next four ticks, read from the precomputed result. It leans toward
the action but keeps the board in view, and when branches diverge across most
of the board it holds the full view steady. All smoothing runs on unscaled
time, so the slow-motion finale never makes the camera lag. Detonations add
Perlin "trauma" shake, and the crown gets a punch-in.

## 6. Input and feedback

- **A 3D tray.** Pieces sit on a shelf in the same world as the board, so a
  piece looks exactly as it will when placed, including its rotation.
- **Forgiving drag.**
  - The drag threshold scales with DPI.
  - A dragged piece floats slightly above the finger, so the finger never hides
    it.
  - Drops snap to the nearest slot within 0.75 cells, measured on the floor
    plane.
  - Dropping on an occupied slot swaps the pieces; a miss returns the piece to
    the tray.
- **Readable failure.**
  - The fail panel names the cause, e.g. "A RED laser gate was still closed…".
  - Unreached targets get a pulsing red ring, and the camera moves toward the
    failure.
  - Retry keeps the player's placement.

## 7. Juice and audio

- **Procedural audio.** Every sound is synthesised at start-up, so no audio
  files ship. The clack is a tuned, struck-wood tone.
- **A clack per tick, not per domino.** Consecutive ticks climb the major
  pentatonic scale (two octaves, then they cycle the top octave). Branches
  falling in the same tick add pentatonic chord tones, so a branching cascade
  sounds harmonic instead of like a machine gun.
- **Spark trails** fly from each falling tile to the tile it is about to hit,
  timed to arrive with the hit.
- **Haptics** are throttled per tick: light for clacks, medium for shatters,
  heavy for explosions and the crown.

## 8. Monetisation and meta

- **Place 1 Bridge** (rewarded) places a piece from the *verified* solution, in
  the right orientation, and locks it with a gold frame. Using it caps that
  clear at two stars, so three stars still mean the player solved it alone.
- **2× Fever** (rewarded) is offered only after a multi-branch clear, as the
  brief specifies, and once per clear.
- **Coins** scale with difficulty, branches and gates; replays pay a quarter.
  Coins unlock four domino sets (Ivory & Gold, Pastel Wood, Cyberpunk Neon,
  Obsidian Lava) and four board environments. A theme change only recolours
  shared materials, so it is instant.
- Ads sit behind `IAdService`; the shipped `StubAdService` always rewards.

## 9. Engineering

- **An engine-free simulation assembly** (`noEngineReferences`). The rules,
  solver and level parser compile and run under plain .NET, so the 27 C#
  tests also run with `dotnet test`, without a Unity install.
- **Material templates** are saved as assets by the scene builder, so URP keeps
  the shader variants that the runtime-generated materials need in player
  builds.
- **No imported assets.** Meshes, textures, UI sprites and sounds are all
  generated at runtime. The repository is code plus one JSON level file.
- **A runtime fallback.** Pressing Play in an empty scene builds the whole game,
  so the project runs before the scene has been authored.
