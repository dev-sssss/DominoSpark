# Domino Spark Juicy kit: locked rules

Theme: Juicy Toybox only. Models are made in Blender by script and exported as FBX with one base-colour texture each (ambient occlusion baked in).

## Size and placement
- 1 unit = 1 tile. Tiles are 0.96 x 0.96 with a 0.04 gap.
- Tile height is 0.30. A piece placed on a tile has its pivot at its bottom centre and sits at height 0.30.
- North is +Z in Unity. Rotatable pieces are modelled facing north and rotated in 90 degree steps.
- Abyss tiles are open pits 1 x 1, from height 0.30 down to -0.70.
- The bridge deck sits exactly at height 0.30 so it reads as part of the board.

## Build order (each group approved before the next)
1. Tiles: blue and green (checker colours) APPROVED. Rock and abyss parked for later.
2. Board border APPROVED: Border_Edge (1 tile long), Border_Corner, and Board_Floor (1 x 1 slab under each tile), repeated to fit 5x9 up to 11x16.
   Edge pivot is on the grid boundary line, modelled on the south side; corner pivot is on the grid corner, modelled south-west. Rotate in 90 degree steps for the other sides.
3. Domino APPROVED: one model (Domino.fbx, 0.44 wide, 0.80 tall, 0.12 thick, ivory with gold pips). No group models: the game places three copies per tile from domino_layouts.json (straight: 0.31 apart; curve: on a quarter circle from the south edge to the east edge), rotated in 90 degree steps. Each domino is its own object so it topples on its own.
4. Joins <- current (built, waiting for approval). One FBX each: Join_Splitter2, Join_TriFork, Join_Bomb, Join_Spring, Join_Overpass, Join_Capacitor, Join_Portal, Join_Overdrive, Join_Pulse, Join_Turntable, Bridge_Blue, Bridge_Green. No prism.
   - Each fits inside 0.86 x 0.86, pivot bottom centre, sits on the tile top (0.30), faces north.
   - Exception: Bridge_* sits at the cell base (0) on an abyss cell; its deck top is level with the tiles and uses the tile colour (blue or green to match the checker).
   - Joins carry no dominoes; the game places dominoes around them.
   - All joins share one palette of materials (M_Gold, M_Ivory, M_Cream, M_Coral, M_CyanGlow, M_CoralGlow, M_Glass, M_BlackGloss, M_Copper, M_Purple, M_Red, M_Silver, M_OrangeGlow, M_Navy, M_TileBlue, M_TileGreen); colours and settings are in joins.py. Shared materials let Unity draw them together.
5. Level pieces (built with the joins, waiting for approval): Piece_Start (blue crystal), Piece_Goal (coral diamond), Piece_Slot (empty join slot marker).
6. Assemble level 36 from the kit in Unity and check on the emulator.

## Decisions
- Blue and green are only the checker colours.
- Dominoes are always placed three at a time, straight or curved.
- Modelling method: Blender (option B).

## Plug and play per theme (locked)
- The game looks up every piece in this order: `Resources/Kit/<themeId>/<Name>`, then the default kit `Resources/Kit/<Name>`, then the old procedural shape.
- Juicy Toybox always uses the kit. Any other theme switches to the kit as soon as its own `Kit/<themeId>/` folder holds one model.
- To restyle one join for one theme, export that one FBX (same name, same rules above) into `Kit/<themeId>/`. Nothing else changes. Textures follow the same lookup (`T_<Name>.png`).
- Levels never change for a reskin: a level only stores piece types, positions and rotations.
