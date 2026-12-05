# LAIR

LAIR is a Godot 4.7 .NET project. The current build provides the launchable game scene, data-driven battlefield, run lifecycle, simulation speeds, timer, diagnostic HUD, moving Basic Angel placeholders, and the first Wall-pressure combat loop.

## Run the project

1. Open this directory with the Godot 4.7 .NET editor.
2. Build the C# project if the editor requests it.
3. Press **F5** to run the configured main scene, `res://Scenes/Game.tscn`. Use **F6** only when `Game.tscn` is the current editor scene.

The battlefield faces east: the Lair, Wall, and future Skeleton origin are in the west. The field is built at its full length from the first second — Basic Angels descend from above the far eastern edge and march the whole road in, so the approach is already populated before the camera can see it. Destroying the Wall triggers Game Over. Future Cultists, Inquisitors, and Crusaders use a separate off-screen eastern approach, marching in at ground level. Soul Density — the count of living undead, one per undead — drives the camera: at 50 undead the camera pulls back to Battle scale, at 200 to War scale, and it only ever pulls back. Warrior Skeletons no longer rise on a trickle: production replaced it. The Bone Mine works from the first second — a Skeletal Miner's cycle is the mining itself — every five seconds he comes up with a gathered load of 20 bones and deposits it into the Pile himself, so the count rises the moment the load is complete (field bones are the ones that reach the Pile only when a rat hauls them in) — and the Necromancer spends the Pile through a Raise queue: orders are paid when placed, worked one at a time in the order given (a Lesser Skeleton takes five seconds), and the finished skeleton rises at the gate. The HUD carries the buttons: Warrior Skeleton 20, Archer Skeleton 25, Spearguard Skeleton 30, and Miner 150 for another miner (each miner adds his own deposit every five seconds). The run still starts with three Warriors already raised. Raised skeletons advance to the camera's hold line — the middle of the current framing — holding there and stepping a short way past it to meet whatever has nearly arrived, so the fight stays on screen; when Soul Density pulls the camera back, the line moves east with the view. Every living one feeds Soul Density. (The trickle is a stand-in — the Necromancer's Raise queue replaces it when production lands.) A run lasts twenty minutes. The Scourge bar fills across those twenty minutes (the HUD shows it as a percentage and a violet bar); the angel schedule escalates in phases at 5, 10, and 15 minutes; and when the bar is full, God descends — 4,250 Health of him. The run starts with three Warrior Skeletons already raised. Killing God wins the run (the HUD banners it: THE LAIR STANDS); the Wall reaching zero still ends it. The economy runs underneath: every angel that dies pays its Sheet drops — bones to the one Pile, souls, and experience — and every resource collection rolls d12 + the Necromancer's Luck (12+ doubles, 24+ triples, 36+ quadruples; experience never rolls). Experience is his alone: it levels him, three trait points a level, never mixed with resources. A destroyed skeleton returns half its raising cost in bones to the Pile. The HUD carries a resources row (bones, souls, his level and XP). Souls bank the moment an enemy dies; bones do not — they drop where the enemy fell (a destroyed skeleton drops half its raising cost the same way) and lie there until a Scavenger Rat hauls them to the Pile at the gate. Rats arrive on their own cooldown, carry one load at a time, and a load they were carrying drops where they fall. The Luck roll for bones happens at delivery. Combat runs whole on the Echelon pipeline: every fighter carries an AP pool that regenerates its maximum divided by five per second and pays it for attacks; a d12 + bonus must beat the target's Armor, a natural 12 that hits explodes and crits add damage dice; damage meets Shield first (one point cancels a whole hit, refreshing five seconds after it is spent), then Damage Reduction, then Resistance halves what is left. Warriors swing their axes on that clock; angels hunt on the march — one that comes within reach of a skeleton, or of a rat crossing its road, leaves the road to fight it — and an angel that reaches the Wall settles against it wherever it stands and attacks it there. Nothing moves in lanes or holds an assigned spot: angels come down scattered along the eastern sky, march west, and attack the point of the Wall nearest where they came down — the same nearest-thing rule the skeletons follow — so crowding at the Wall is real crowding, bodies against bodies. The Necromancer himself is in the run now: his block is built by the creation rule — 12 points placed across the seven BLIGHTs (the current build runs a drafted spread: Brawn 1, Luck 2, Intellect 4, Guts 0, Hardiness 3, Tact 0, Speed 2) — his Mana starts at 30 and fills once per run, with no regeneration or kill returns until traits unlock them, his spells cast from his own AP (10 + Speed) and key off his Intellect, and the economy's Luck rolls use his real Luck. The HUD carries his row: a Mana / AP / Luck Surge readout and buttons for Soul Blast, Bone Wall, Undead Explosion, Grasps of the Ancient, Reanimated Surge, and the Luck Surge (a pool equal to his Luck, refilled each run; spending one gives every living creature under his command advantage on its next attack). His spells resolve through the same pipeline as everything else — Shield answers first, then the target's save (Potency is half his Intellect, written as the letter I), a pass halves the damage, then Damage Reduction and Resistance — and his necrotic magic never harms his own undead. He has no Health in the game: he is never a thing on the map, so nothing can hit him; the Wall's health is the health that matters, and it is listed. Dying (or winning) raises a RESTART RUN button on the end banner, so a run is restartable by touch. The defenses stand: the Wall itself now stands on the Necromancer — its health is 50 x his Hardiness (150 under the drafted spread), its Armor is 6 + his Hardiness, angels attacking it resolve their real attacks against that Armor, and a melee attacker that hits it takes its spikes, damage equal to his Brawn. The four towers stand entirely on their own blocks and are bought from the Pile (permanent, like everything that is not him): the Soul Dart fires 2d12 + Intellect on its AP; the Plague Censer's aura pulses every three seconds — a failed Hardiness save poisons for three ticks of 1d12 + Tact, a pass halves one; the Frost Obelisk's aura deals 1d12 + Guts and drains 3 AP on a failed save; the Bone Catapult works a three-step cycle (aim, reload, fire, 10 AP a step) and lobs 15d12 + Guts with a 15-foot splash. The Bone Ballista (5d12 + Guts, maximum one) mounts on the Wall itself, and Wall Archers (20 bones each, the Archer's stats at 120 feet, impossible to hit — they are part of the Wall) line its top. The HUD carries a defenses row with every price.

## Controls

| Control | Keyboard | HUD |
|---|---|---|
| Pause or resume | `Esc` or `P` | **Pause/Resume** |
| Slower simulation speed | `-` | **Slow**, **Normal**, **Fast Forward**, or **Double Fast Forward** |
| Faster simulation speed | `=` | **Slow**, **Normal**, **Fast Forward**, or **Double Fast Forward** |
| Restart run | `R` | — |
| Enter debug Game Over | `G` | — |
| Exit | `F10` | — |

Selecting a speed while paused resumes the run at that speed. The run timer measures simulation time, so it follows the selected multiplier and stops while Paused or in Game Over.

## Authoritative data

- `Data/Battlefields/default_battlefield.json` — field geometry, Wall/Lair placement, labels, and battlefield presentation.
- `Data/Run/default_run_settings.json` — speed profiles and lifecycle input-action names.
- `Data/Hud/default_run_hud.json` — HUD layout, text, dimensions, and colors.
- `Data/Enemies/default_enemy_catalog.json` — enemy archetypes, movement/body configuration, collision, and placeholder presentation.
- `Data/Spawning/default_enemy_spawn_plan.json` — spawn cadence, escalation phases, entry sources, and routes.
- `Data/Defenses/default_wall.json` — Wall identity, integrity, and hit-feedback presentation.
- `Data/Testing/enemy_stress_lab.json` — development-only Stress Lab populations, stream behavior, metrics, and UI presentation.

Scene files define composition, JSON defines content and presentation, and C# loads, validates, and applies the data.

## Stage 1.1 acceptance

Run the permanent headless acceptance suite from PowerShell and provide the Godot 4.7 .NET console executable:

```powershell
.\Tests\Run-Stage11Acceptance.ps1 -GodotExecutable 'C:\Path\To\Godot_v4.7-stable_mono_console.exe'
```

The runner builds the project, launches `res://Tests/Scenes/Stage11Acceptance.tscn`, and requires the `STAGE_1_1_ACCEPTANCE_PASS` marker. The acceptance scene is development-only and is not referenced by the production game scene.

Run the Chunk 6 enemy-entry and movement acceptance suite with:

```powershell
.\Tests\Run-Chunk6Acceptance.ps1 -GodotExecutable 'C:\Path\To\Godot_v4.7-stable_mono_console.exe'
```

This suite requires the `CHUNK_6_ACCEPTANCE_PASS` marker and verifies both production entry-source implementations, spawning, collision, movement, freeform Wall arrival (each angel makes for the Wall point nearest its landing), lifecycle freezing, and restart cleanup.

Run the permanent high-population navigation benchmark with:

```powershell
.\Tests\Run-EnemyStressAcceptance.ps1 -GodotExecutable 'C:\Path\To\Godot_v4.7-stable_mono_console.exe'
```

It executes uncapped fixed-step scenarios with 100, 250, and 500 real enemy bodies, reports average frame cost and maximum collision recovery overlap, and fails if movement stalls, crowd penetration becomes excessive, or average simulation cost exceeds the configured 30 FPS safety threshold.

## Visual enemy Stress Lab

Open `res://Tests/Scenes/EnemyStressLab.tscn` and press **F6**, or launch it from PowerShell:

```powershell
.\Tests\Run-EnemyStressLab.ps1 -GodotExecutable 'C:\Path\To\Godot_v4.7-stable_mono_console.exe' -Count 500
```

The development-only panel can clear and stream 100, 250, or 500 Basic Angels rapidly through the real Heaven portals. It displays spawned, moving, and waiting populations together with approximate FPS, frame time, and maximum observed overlap. The normal HUD controls pause and simulation speed. This scene disables production spawning and Wall attacks and is never part of `Game.tscn`.

Run the Chunk 7 Wall-combat acceptance suite with:

```powershell
.\Tests\Run-Chunk7Acceptance.ps1 -GodotExecutable 'C:\Path\To\Godot_v4.7-stable_mono_console.exe'
```

## Current boundaries

The Basic Angel currently uses a compact radius of 3; the intended smallest future unit size is radius 2 for Cultists. Angels attack the Wall through a centralized placeholder cadence whenever no skeleton is blocking them. The build intentionally does not include human enemies, projectiles (they land with the first ranged unit), attack animation, Wall upgrades, resources, pits, towers, spells, skill trees, achievements, persistence, or final visual art. God currently fights as a very large angel — his phases, beams, the Silence, and the Flood are their own later box.
