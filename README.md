![SeneaL PoV Chest Count](https://cdn.hexium.gg/upload/3511/images/a48048460284042effa94dd6.png)

# SeneaL PoV Chest Count

> **Unofficial sub mod** by Valheim_Senfdeckel. It is not part of Path of Valheiman and is not made, supported or endorsed by treextr or by the authors of the other mods it works with.

Small client fix for **SeneaL UI** together with **Path of Valheiman 6.0.16** (also tested with **7.0.2 beta**): the material counter in SeneaL UI's crafting and building windows now counts the chests that PoV lets you craft from.

## The problem

PoV lets you use materials from nearby chests through several talents, per recipe or building piece. SeneaL UI 1.2.10 only knows the older talent, treats the chests as locked and shows "have 0", even though crafting works.

## What it does

- Adds the materials PoV would use (nearby chests and PoV's pockets) to SeneaL UI's counter, but only where PoV allows chests for that recipe and SeneaL UI is not counting chests itself.
- Only changes what is shown. Crafting itself is unchanged.
- Cached per frame. If something goes wrong it turns itself off for the session and writes a log line.
- Does nothing if SeneaL UI or PoV is missing.

## Installation

Install with a mod manager (for example Gale), or put the DLL into `BepInEx/plugins/Valheim_Senfdeckel-SeneaL_PoV_Chest_Count/`.

**Client only.** Not needed on the server.

## Configuration

None.

## Compatibility

- Made for SeneaL UI 1.2.10 and Path of Valheiman 6.0.16 (Valheim 1.0.32). It reads internal names of both mods; after an update of either mod it may no longer be needed, or it switches itself off.
- **Path of Valheiman 7.0.2 (beta): tested in game.** PoV 7 is not on Hexium yet, so the dependency still points to 6.0.16; if you play the beta, install PoV 7 yourself.
- **SeneaL PoV Bridge 4.9.0** (for PoV 7) contains the same fix as its part `ChestCount`. Do not run both together: read from the code of both, the chest stock would then be counted twice. With Bridge 4.9.0, remove this mod or switch that Bridge part off.

## Credits

- [SeneaL UI](https://valheim.hexium.gg/mods/seneaL/SeneaL_UI) by seneaL and [Path of Valheiman](https://valheim.hexium.gg/mods/treextr/PathOfValheiman) by treextr. This is an **unofficial fix**, not affiliated with or endorsed by either author. It ships no code or graphics of either mod.
- Icon rendered with the author's own tools.

## Download

Releases are on Hexium: https://valheim.hexium.gg/mods/Valheim_Senfdeckel/SeneaL_PoV_Chest_Count

## Building

C# 5, compiled with `csc` from .NET Framework 4 by the `Build-*.ps1` script in this repository. The script expects a
local Valheim dedicated server with BepInEx (and Path of Valheiman where needed) in a `server` folder next to the
`Tools` folder this project came from; adjust the paths to build elsewhere. Offline tests, where present, are in `test/`.

## License

All rights reserved. The source is published for reading and reference; no permission is granted to copy, modify or
redistribute it. See `LICENSE`.
