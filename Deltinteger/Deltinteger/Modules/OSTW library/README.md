# OSTW library

Reusable macros and methods for Overwatch Workshop modes written in OSTW, so common workshop logic becomes one line of new syntax.
1380 macros and methods in 87 modules.

## Using it

```
import "OSTW library/library.ostw";     // everything except pathfinding and the game kits
```

Pieces for specific kinds of games (tic-tac-toe and other board puzzles, cards, dice, turns, tag, capture the flag,
minigames, racing, a sports ball, platformer moves, music and rhythm games) are a separate repository, the OSTW game
kits. It imports this library from the folder next to it, so put both in the same parent folder as `OSTW library` and
`OSTW game kits` (clone this one with `git clone https://github.com/WallerTrevor/OSTW-library.git "OSTW library"` to get
that folder name). Then:

```
import "OSTW game kits/library.ostw";     // the game kits, plus everything above
```

Working modes that use them are in `examples/`. Between them they call every macro and method and use every constant in
the library and the game kits at least once. Five of them (`party-board`, `puzzle-arcade`, `party-rotation`,
`movement-lab` and `studio`) use the game kits, so they need the `OSTW game kits` folder next to this one. Each compiles on its own and stays under the workshop's element limit, and each is laid out for
Workshop Expanse: it imports a `.lobby` file next to it (mode name, description, game mode, and Workshop Expanse as the map),
which OSTW puts into the pasted settings. The labs are walk-around showcases: you start at (0, 0, 0), and stations stand in
a ring around you, each with live readouts on the left of your screen for whoever stands in it.

Labs:

- `math-lab.ostw`: core, math, random, time, arrays, state, vectors, paths, ballistics, collisions and bullets, in ten stations.
- `procedural-lab.ostw`: quaternions, noise and seeds, filters, bits, rope, animation and compression (every accuracy).
- `hero-lab.ostw`: players, heroes, abilities, powers, buffs, health and stats, with bots to try the powers and buffs on.
- `movement-lab.ostw`: input, movement, pads, combat, turrets and every camera, plus a side-scrolling platformer lane and a ball from the game kits.
- `ai-lab.ostw`: a network learning XOR, Q-learning, a rock-paper-scissors reader, a slot machine bandit and steering bots.
- `show-lab.ostw`: text, colors, HUD, effects, shapes and patterns.
- `studio.ostw`: every dev tool, and the game kits' music (a jukebox playing pitched beeps, chords, a rhythm game).

Games:

- `library-demo.ostw`: a skill-check minigame.
- `arena-demo.ostw`: free-for-all against hero bots on Workshop Expanse, or on Black Forest with pathfinding (bots roam and get unstuck with the pathfinding helpers).
- `party-rotation.ostw`: two teams play a race, king of the hill, capture the flag, hot potato, infection and elimination rounds. Uses match, rounds, scores, teams, objectives and settings, and the game kits' race, tag and flag.
- `bot-brawl.ostw`: co-op wave survival against hero bots that each fight with their own kit, with a bot squad on your side. Uses bots, bot AI, kits, squads, waves, difficulty settings and barriers.
- `party-board.ostw`: four party games picked by vote (dice race, card matching, reflex minigames, a blackjack line). Uses vote, queue and layout, and the game kits' turns, dice, cards and minigames.
- `puzzle-arcade.ostw`: five cabinets (Connect Four and tic-tac-toe against the CPU, sliding tiles, minesweeper, a skill-stop meter) and a prize wheel. Uses grid, shapes and ui, and the game kits' puzzles.
- `dungeon-crawl.ostw`: a co-op RPG with a town, shop, upgrade altar, an Elder with an intro cutscene, monster bots, loot, a boss and a treasure chest. Uses inventory, shop, loot, levels, upgrades, achievements, money, dialogue, cutscene, interact, pickups and rich text.
- `storm-royale.ostw`: free-for-all rounds with a shrinking storm, supply drops, lightning strips, spectating and a match report. Uses zones, spawn, spectate, streaks, feed, weather, map data, lobby and stats.
- `neural-evolution.ostw`: 6 bots each run by their own neural network; every 40 seconds the fittest two breed the next generation. Uses neural.
- `flowfield-horde.ostw`: zombie bots chase you through a grid scanned at runtime; Interact drops barricades they path around. Uses flow fields.
- `weapon-range.ostw`: a firing range with all 45 custom weapons, every kind of raw custom projectile, a projectile pool inspector, strafing target bots and a Mercy bot to heal. Uses weapons and custom projectiles.
- `bmpw-range.ostw`: arc projectiles at strafing target bots: one pool shared by every player, drawn as red spheres, Baptiste grenades and flying text, plus an invisible tracer, each reporting the player and the spot it hit. Uses arc projectiles (`projectiles/bmpw.ostw`).

The path is relative to the file that imports it, or you can use an absolute path. You can also import single modules,
like `import "OSTW library/hud/text.ostw";`. Importing everything costs nothing, because unused macros and methods add
nothing to the workshop output.

* **Macros** (`Type Name(params): expression;`) are pasted into your code where you use them. They add no variables and no actions.
* **Methods** (`void Name(...)`) are actions. Their parameters are `in` parameters, which are also pasted straight in, so they add no
  variables either, and HUD text or effects you pass in stay live.
* Because `in` arguments are pasted in, an argument is evaluated again every place it's used. Pass a stored value (not `RandomReal(...)`)
  when the same value has to be used twice, and pass a variable instead of a big expression to methods that use it many times
  (`DrawNumber` pastes its position into 21 beams: `DrawNumber(CurrentMapCenter(), 5)` is about 29,000 workshop elements, nearly
  Overwatch's whole limit, while `center = CurrentMapCenter();` then `DrawNumber(center, 5)` is about 2,400).
* `ref` parameters (loops, decoding, rich text setup) need a variable of your own: `DecodeTenthVectors(spawnSpots, loopCounter, table, data);`.
* Loop and work variables (`counter`, `loop`, `work`) are only used while a method runs, so one loop variable and one work variable
  can serve every method that never waits: all the projectile pools' `Show...` and `Step...` methods, for every pool in your mode.
  A method that waits keeps using its counter across the wait (the base1024 `Decode...` methods, `BuildFlowField`, `SpawnWave`), so
  give it one of its own, and don't share a counter with a loop of yours that waits.
* ⚠ marks macros that use `FilteredArray`, `SortedArray`, `MappedArray`, `IsTrueForAny` or `IsTrueForAll`. Overwatch won't let one of
  those go inside another's per-element condition, so don't use a ⚠ macro inside a `FilteredArray(..., condition)` and similar.
  Use it in a normal expression, or store it in a variable first.
* Names read like the workshop's own values and actions (see Naming below).
* Workshop axes: `Left()` is +X, `Up()` is +Y, `Forward()` is +Z.

## Naming

Names follow the workshop's own patterns, so they read like built-ins and are easy to guess:

* Values read like workshop values: `FlatDistanceBetween(a, b)` next to the built-in `DistanceBetween`, `ClosestEnemyTo(player)`,
  `HealthPercentOf(player)`, `NumberOfHumansOn(team)`, `SpotInFrontOf(player, 5)`.
* True/false values start with `Is`, `Has`, `Can`, `Are` and the like: `IsLowHealth(player)`, `HasEnoughPlayers(2)`,
  `CanAfford(money, price)`, `AreTeammates(a, b)`.
* Actions start with a verb, like workshop actions: `SetVelocity`, `CreateHeaderHudText`, `PlayExplosion`, `SpawnBot`,
  `FireRocketLauncher`, `FightAsReinhardt`.
* Names that already read like built-ins kept them: `RandomPointInCircle`, `VectorWithY`, `MapCenterOf`, `ArrayContainsAll`.
* No name is the same as a built-in's, because a macro with a built-in's name and parameters would quietly replace the
  built-in. For pi, use OSTW's built-in `Pi()`.
* If your mode declares its own macro or method with a library name and the same parameter types, OSTW stops with "already
  contains a definition": rename yours. With different parameters it's an overload and both work, except for methods with
  `ref` parameters (see below).

## Recipes

Common things to build, the pieces that do them, and the example that puts them together:

* **Enemy bots that hunt players.** `SpawnBot`, then each bot picks a target with `NearestTargetOf` (or `WeakestTargetOf`,
  `BiggestThreatTo`) and fights it with a hero kit (`FightAsReinhardt` and the other `FightAs...`) or with `FightTarget` and
  `KiteTargetSafely`; `UnstickBot` frees a stuck one. Around walls: pathfinding on the maps it knows (`StartPathfindingTo`,
  `IsPathfindingStuck`), or a flow field on any map (`ScanFlowField`, `WalkFlowField`). `bot-brawl`, `arena-demo`, `flowfield-horde`.
* **Waves of enemies.** `SpawnWave` and `IsWaveCleared`, with `WaveEnemyCount` and `ScaleWaveBots` making each wave harder;
  `FollowSpot` and `GuardPost` give the players a squad of allied bots. `bot-brawl`, `arena-demo`.
* **A weapon.** One call per shot from the weapons module (`TakeOverPrimaryFire`, then `FireRocketLauncher`, `FireShotgun`...).
  For what Overwatch's projectiles can't do, a custom projectile pool (`FireHomingProjectile`, `StepFlyingProjectiles`,
  `StepLandedProjectiles`); for many cheap shots that report what they hit, arc projectiles (`FireArcProjectile`,
  `StepArcProjectiles`, `FirstEndedArcProjectile`). `weapon-range`, `bmpw-range`.
* **Custom abilities.** `IsCustomAbilityReady`, `UseCustomAbility` and `ShowCustomAbilityHud` for the cooldown, and powers (`Blink`,
  `Grapple`, `SlamGround`...) and statuses (`Burn`, `Freeze`...) for what they do. `hero-lab`.
* **Movement.** `SetVelocity`, `Dash`, `Launch` and `KnockBack`, pads (`UseJumpPad`, `UseTeleporter`), and the game kits'
  platformer moves (`DoubleJump`, `WallJump`). `movement-lab`.
* **Inventory, shop and progression.** `AddToInventory`, or stacks with `AddToStack` and `TakeFromStack`; `BuyItem` at a counter;
  `RandomRarity` for loot; `AddXp`, `GiveMoney` and `BuyUpgrade`. `dungeon-crawl`.
* **Story.** `BeginCutscene`, camera shots (`HoldShot`, `PanCamera`) and `ShowTitleCard`, then `SayLine` and `AskChoice`. `dungeon-crawl`.
* **A round-based match.** `DisableBuiltInGameMode`, `StartNextRound`, `AddScore` and `EndMatchByPlayerScore`; a point with
  `CaptureStep` and `ShowObjective`; a shrinking storm with `StormRadius`, `ShowStorm` and `DamagePlayersInStorm`.
  `party-rotation`, `storm-royale`.
* **Menus, votes and HUDs.** `CreateMenuHud`, `CreateScoreboardHud`, `CastVote` and `WinningOption`, and text helpers like `TimeText`,
  `PluralText` and `BarText`. `party-board`, `show-lab`.
* **Board and party games** (game kits). `AdvanceTurn`, `RollDieAnimated`, `DrawCards` and `RunQuickTimeEvent`, and board puzzles
  like `TicTacToeWinner`. `party-board`, `puzzle-arcade`.
* **A mode with phases** (lobby, playing, results). `SetState`, `HasStateLasted` and `AdvanceState`. `math-lab`.
* **Bots that learn.** `RunNetwork` and `TrainNetwork` (neural networks), `ChosenAction` and `UpdateLearning` (Q-learning), and
  `SteeredVelocity` (steering). `ai-lab`, `neural-evolution`.

## OSTW 3.4 gotchas (found while building this)

* `x ^ 1` with a constant 1 crashes OSTW's optimizer ("An exception was thrown while translating"). The library avoids `^`
  where an exponent could be 1 (`PowerOfTen` is a lookup).
* Methods that wait (`ShowCountdown321`, `PlayFireworks`, `HoldBotButton`, `ShowFloatingText`) must be called from a rule that can wait.
  `async` only works on subroutines, not on these inline methods.
* In your own `in` methods: enum parameters like `Location` and `Icon` are always pasted in, but `Button`, `Hero`, `Team` and
  `Color` parameters need `in`, or OSTW makes a hidden variable for each.
* Values like `EventDamage()` used in a rule of the wrong event type are errors in a rule or inline method, but only warnings
  inside a subroutine.
* A method with `ref` parameters can't share its name with another method: OSTW crashes ("An exception was thrown while
  translating"). So don't name a method of your own after a library method that takes `ref` parameters, like `ShowFloatingText`.
* `single struct`s compile to plain arrays, which is how the projectile pools name their slots' fields at no cost, but OSTW 3.4
  crashes when a struct value goes into an untyped variable (or an `Any[]` one), or into a `? :` next to a number. The pools build
  slots with a static `Slot(...)` that returns a plain array instead. Setting one field in place, `pool[slot].Field = x`, makes
  OSTW add a hidden variable (`_arrayConstructor`), so the pools change fields with `MappedArray` and the `...Field` numbers.
* In a cast like `<ArcProjectile>pool[EvaluateOnce(counter)]`, OSTW can't work out `EvaluateOnce`'s type: write
  `EvaluateOnce<Number>(counter)`.
* OSTW works some functions out itself when their inputs are written in the code, and gets `HorizontalAngleFromDirection` wrong
  for `Forward()` (it gives 180, the same as for `Backward()`). So `YawOf(Forward())`, `TurnedFlatDirection(Forward(), 90)` and
  the like come out wrong with a direction written in the code: use one from the game or a variable, or write the angle (0 is
  forward).

## Advanced modules

The `ai/`, `math/quaternions`, `math/noise`, `math/filters`, `math/bits`, `physics/rope` and `animation/` modules go past everyday helpers:

* **Neural networks** (`ai/neural.ostw`): 2-layer networks (up to 8 inputs, hidden neurons and outputs) that run and learn in game, by
  backpropagation (`TrainNetwork`) or by evolution (`MutatedWeights`, `CrossedWeights`), plus ready-made bot senses and actions.
  `tools/neural_train.py` trains the same networks outside the game and prints the weights to paste in.
* **Learning** (`ai/learning.ostw`): Q-learning tables, pattern prediction (guess and counter a player's next move) and bandits (pick what works).
* **Flow fields** (`ai/flowfield.ostw`): pathfinding on any map, scanned in game with ray casts, with cells players can block.
* **Steering** (`ai/steering.ostw`): pursue, evade, orbit, wander, separation, wall avoidance and smooth turning velocities.
* **Quaternions**, **noise**, **filters** (Kalman, motion tracking and prediction), **bits** (pack flags and small numbers into
  one variable), **rope** (Verlet ropes and chains) and **animation** (springs, limbs that reach, walk cycles, curves through points).

The math behind them was checked outside the game: the training matches numerical gradients, a network learns XOR, quaternions match
the workshop's angles, a flow field solves a maze, and the rope keeps its length. Their behavior in Overwatch hasn't been tried yet.

## Weapons and custom projectiles

* **Weapons** (`weapons/weapons.ostw`): one call per shot. Guns (blaster, shotgun, burst, minigun, sniper, ricochet,
  fan, plasma, knockback), explosives (rocket, barrage, grenade launcher, mortar, vortex, graviton, fire wave), homing (homing
  missile, seeker, swarm), healing (launcher, seeker), bullet-hell patterns (nova, spiral, airstrike, meteor), and instant ones
  (hitscan, piercing railgun, laser, flamethrower, chain lightning, sword swing, shockwave). Most use Overwatch's own projectiles,
  so they're smooth and hit properly. Plus aiming, fire rate, ammo, reload, recoil and muzzle-flash helpers.
* **Custom projectiles** (`projectiles/custom.ostw`): a pool of projectiles the workshop moves itself, for what
  Overwatch's own can't do: homing that retargets, boomerangs, sticky bombs, cluster bombs, piercing shots, mines, gravity wells,
  orbiting blades, bouncing grenades and healing orbs. Each slot is drawn with a real projectile model (or a colored orb). Step a
  pool with `StepFlyingProjectiles` and `StepLandedProjectiles`, each in a rule of its own (each is about 1,300 elements).
  Hits are checked along the whole path a projectile moved each step, so fast ones can't skip through players.
* **Arc projectiles** (`projectiles/bmpw.ostw`, a rewrite of BMPW: see Credits): projectiles on fixed arcs that report the
  player and the spot they hit. Nothing has to move them (each slot's drawing follows its arc by itself), so stepping a pool
  with `StepArcProjectiles` only checks for hits: it looks ahead for walls half a second at a time and casts a ray for players
  only when one is close. One pool can mix looks: projectile models, effects and flying text.

Both pools' step methods run line for line in `tests/simulate.py` (see Testing): straight, homing and retargeting, bouncing,
boomerang, sticky on walls and players, cluster, piercing, mines, gravity wells, orbiters, healing and full pools for the custom
ones; walls hit at the right moment, falling shots, fast shots, near misses, moving barriers, big projectiles' edges and uneven
step timing for the arc ones. None of the three modules has been tried in Overwatch yet: `examples/weapon-range.ostw` and
`examples/bmpw-range.ostw` are the places to try them.

## Tools

`tools/` has the scripts that maintain the library: `compile.sh` (compile one file with the OSTW CLI), `libtools.py harness` (a test mode
that calls every macro and method), `libtools.py check` (finds nested array functions and the biggest rules in compiled code),
`libtools.py readme` (rewrites this README from the source comments) and `libtools.py structs` (checks that each `single struct`'s
fields, `Slot(...)` and `...Field` numbers are in the same order). `tests/` has the checks below.

## Testing

Three levels, from cheapest to most real:

* **Compiled.** The `libtools.py harness` mode calls every macro and method and has to compile with no nested array functions, and
  every example compiles too (between them they use everything).
* **Simulated.** `python3 tests/simulate.py` runs both projectile pools' step methods line for line in Python, in a small world of
  walls, a floor and players, through 26 scenarios. It checks the logic, not Overwatch: the world and its ray casts are modelled.
* **Run in Overwatch.** `python3 tests/selftest.py` writes `tests/self-test.ostw`, a mode that checks 358 results of the
  deterministic macros (math, random ranges, time, arrays, vectors, zones, paths, grids, bits, text, ballistics, collisions,
  filters, quaternions, inventory, projectiles, map data and every compression accuracy) inside Overwatch itself. Compile it from
  inside `tests/`, start it alone on Workshop Expanse, and read the HUD: the count passed, the first failures (all of them are
  in the Workshop Inspector), and Overwatch's own answers for the cross product and the angle of `Forward()`, which the vector
  and rotation math rely on. It hasn't been run yet.

## Pathfinding (separate)

`pathfinding/` holds the Floyd-Warshall pathfinding core and data for 41 maps (plus their Winter/Halloween/Lunar New Year versions).
It does add rules and variables, so it isn't in `library.ostw`. Import one map, or `pathfinding/maps/all-maps.ostw` for every map:

```
import "OSTW library/pathfinding/maps/black-forest.ostw";
...
StartPathfindingTo(bot, PositionOf(target));
```

## Compression

`compression/encode_base1024.py` packs positions or numbers into short strings for the `base1024-acc*.ostw` decoders:

```
python3 "OSTW library/compression/encode_base1024.py" 0.1 vectors "Vector(1, 2, 3), Vector(4.5, 6, -7)"
```

Paste the printed array into your code and read it with `TenthVectorAt(table, data, index)` (see `compression/base1024.ostw`).

## Credits

* Arc projectiles (`projectiles/bmpw.ostw`) are a rewrite of [Blockerman's Projectile Workshop](https://github.com/Blockerman101/blockermans-projectile-workshop)
  (BMPW) by Blockerman (also on [workshop.codes](https://workshop.codes/projectile-workshop)) as library functions with no rules or
  variables of their own. They keep its arcs, its look-ahead wall checks and its radius-shifted player rays. BMPW itself was built
  with architecture help from pharingwell.

## Module reference

<!-- module reference: generated by tools/libtools.py readme -->

### Basics

<details>
<summary><code>core/core.ostw</code> (3): Core: small building blocks the other modules use.</summary>

| | Name | Description |
|---|---|---|
|  | `AnyValue(Any value)` → Any | Passes a value through unchanged but typed as Any, for workshop tricks OSTW's type checker would reject (e.g. StringSplit on a player, a Number where a Player is expected). Compiles to exactly the value. |
|  | `ValueOrFallback(Any value, Any fallback)` → Any | The first value that isn't null/0/false: ValueOrFallback(savedSpawn, defaultSpawn). |
|  | `IsVector(Any value)` → Boolean | True if value is a vector, false if it's a number: vectors turn into text as "(x, y, z)". (The value - value != null trick doesn't work in OSTW 3.4: its optimizer turns value - value into 0.) |

</details>

<details>
<summary><code>math/math.ostw</code> (45): Math: clamping, mapping, rounding, wrapping and easing.</summary>

Macros only: no variables, and nothing is added to your mode unless you use it.

| | Name | Description |
|---|---|---|
|  | `Clamp(Number value, Number low, Number high)` → Number | value kept between low and high. |
|  | `Clamp01(Number value)` → Number | value kept between 0 and 1. |
|  | `Lerp(Number from, Number to, Number t)` → Number | Blend from -> to. t = 0 gives from, t = 1 gives to. |
|  | `InverseLerp(Number from, Number to, Number value)` → Number | Where value sits between from and to: 0 at from, 1 at to. |
|  | `Remap(Number value, Number fromLow, Number fromHigh, Number toLow, Number toHigh)` → Number | Re-scales value from one range to another, e.g. Remap(health, 0, 100, 0.5, 1.5). |
|  | `RemapClamped(Number value, Number fromLow, Number fromHigh, Number toLow, Number toHigh)` → Number | Remap, but never outside the target range. |
|  | `IsBetween(Number value, Number low, Number high)` → Boolean | True if value is between low and high (both included). |
|  | `IsApproximately(Number a, Number b, Number tolerance = 0.01)` → Boolean | True if a and b are within tolerance of each other. |
|  | `MovedTowards(Number current, Number target, Number maxStep)` → Number | current moved toward target by at most maxStep (never overshoots). |
|  | `RoundDown(Number value)` → Number | Rounds down to a whole number. |
|  | `RoundUp(Number value)` → Number | Rounds up to a whole number. |
|  | `RoundToNearest(Number value)` → Number | Rounds to the nearest whole number. |
|  | `PowerOfTen(Number n)` → Number | 10 to the power of n, for n = 0 to 7 (a lookup: faster than ^, and OSTW 3.4's optimizer crashes on "^ 1"). |
|  | `RoundToDecimals(Number value, Number decimals)` → Number | Rounds to that many decimals: RoundToDecimals(3.14159, 2) = 3.14. |
|  | `RoundToMultiple(Number value, Number step)` → Number | Rounded to the nearest multiple of step: RoundToMultiple(17, 5) = 15. |
|  | `PositiveModulo(Number value, Number divisor)` → Number | Modulo that never goes negative: PositiveModulo(-1, 4) = 3. |
|  | `WrappedBetween(Number value, Number low, Number high)` → Number | value looped into [low, high): WrappedBetween(370, 0, 360) = 10. |
|  | `NextIndex(Number index, Number count)` → Number | The next / previous index in a list of count items, looping around. |
|  | `PreviousIndex(Number index, Number count)` → Number | The index before index, wrapping from 0 back to count - 1. |
|  | `PingPong(Number value, Number length)` → Number | Goes 0 -> length -> 0 -> length... as value keeps going up (power meters, patrols). |
|  | `Sign(Number value)` → Number | -1, 0 or 1. |
|  | `Square(Number value)` → Number | value * value. |
|  | `Cube(Number value)` → Number | value * value * value. |
|  | `Hypotenuse(Number a, Number b)` → Number | The long side of a right triangle with sides a and b. |
|  | `AverageOf(Number a, Number b)` → Number | Halfway between a and b. |
|  | `Min3(Number a, Number b, Number c)` → Number | The smallest of three numbers. |
|  | `Max3(Number a, Number b, Number c)` → Number | The largest of three numbers. |
|  | `AsPercentOf(Number part, Number whole)` → Number | part as a percentage of whole. |
|  | `IsEven(Number value)` → Boolean | True for 0, 2, 4... |
|  | `IsOdd(Number value)` → Boolean | True for 1, 3, 5... |
|  | `DegreesToRadians(Number degrees)` → Number | Converts degrees to radians. |
|  | `RadiansToDegrees(Number radians)` → Number | Converts radians to degrees. |
|  | `Quotient(Number value, Number divisor)` → Number | How many whole times divisor fits into value: Quotient(17, 5) = 3. |
|  | `PercentOf(Number value, Number percent)` → Number | percent percent of value: PercentOf(200, 15) = 30. |
|  | `Exp(Number x)` → Number | e to the power of x. Don't pass a constant 1: OSTW 3.4's optimizer crashes on "^ 1". |
|  | `NaturalLog(Number value)` → Number | The natural logarithm (ln) of value, good to about 3 decimals. Overwatch has no log, so this uses (value ^ 0.0001 - 1) * 10000. |
|  | `RoughNaturalLog(Number value)` → Number | A rougher natural logarithm, good to about 2 decimals (the same trick with ^ 0.001). |
|  | `PreciseNaturalLog(Number value)` → Number | A more exact natural logarithm: NaturalLog plus one Newton step (about 3 times the elements). |
|  | `Logarithm(Number value, Number logBase = 10)` → Number | The logarithm of value in any base: Logarithm(1000) = 3, Logarithm(8, 2) = 3. |
|  | `SmoothStep(Number t)` → Number | Smooth start and end. |
|  | `EaseIn(Number t)` → Number | Starts slow, speeds up. |
|  | `EaseOut(Number t)` → Number | Starts fast, slows down. |
|  | `EaseInOut(Number t)` → Number | Slow, fast, slow (sine curve). |
|  | `EaseOutBack(Number t)` → Number | Overshoots a little past 1, then settles (pop-in UI, bouncy spawns). |

Constants: `EulersNumber` = 2.71828182845905

</details>

<details>
<summary><code>math/random.ostw</code> (15): Random: chances, random spots and directions.</summary>

Macros only. Each use rolls again, so store the result if you need the same value twice.

| | Name | Description |
|---|---|---|
|  | `RandomChance(Number percent)` → Boolean | True percent% of the time: RandomChance(25) is true about 1 in 4 times. |
|  | `RandomSign()` → Number | -1 or 1. |
|  | `RandomAround(Number center, Number spread)` → Number | A number within spread of center: RandomAround(10, 2) is 8 to 12. |
|  | `RandomIntegerExcept(Number low, Number high, Number skip)` → Number | A whole number from low to high, but never skip (e.g. a new random map spot that isn't the current one). skip must be between low and high. Uses one roll: counts 1 to (count - 1) steps on from skip, looping around. |
|  | `RandomFlatDirection()` → Vector | A random flat direction (no up/down). |
|  | `RandomDirection()` → Vector | A random direction in any way, up and down included. |
|  | `RandomDirectionNear(Vector direction, Number maxDegrees)` → Vector | A random direction within maxDegrees of a direction (spread, shotgun pellets). |
|  | `RandomPointInCircle(Vector center, Number radius)` → Vector | A random spot inside a flat circle (evenly spread, not bunched in the middle). |
|  | `RandomPointOnCircle(Vector center, Number radius)` → Vector | A random spot on the edge of a flat circle. |
|  | `RandomPointInRing(Vector center, Number inner, Number outer)` → Vector | A random spot in a flat ring between inner and outer radius. |
|  | `RandomPointInSphere(Vector center, Number radius)` → Vector | A random spot inside a sphere. |
|  | `RandomPointInBox(Vector corner1, Vector corner2)` → Vector | A random spot inside the box between two corners. |
|  | `RandomWalkableSpotNear(Vector center, Number radius)` → Vector | A random spot near center that players can actually stand on. |
| ⚠ | `RandomWeightedIndex(Number[] weights)` → Number | A random index, picked with chances in proportion to weights: RandomWeightedIndex([60, 30, 10]) is 0 60% of the time. (Each index gets a random key u ^ (1 / weight) and the biggest wins; weights of 0 never win.) |
| ⚠ | `RandomWeightedValue(Any[] values, Number[] weights)` → Any | A random value, picked with chances in proportion to weights. |

</details>

<details>
<summary><code>time/time.ostw</code> (20): Time: cooldowns, timers, progress and things that move with the clock.</summary>

Macros only. Store a time with  myTime = TotalTimeElapsed();  then ask these about it.

| | Name | Description |
|---|---|---|
|  | `TimeNow()` → Number | Seconds since the match started (the clock everything here uses). |
|  | `SecondsSince(Number time)` → Number | Seconds since time. |
|  | `SecondsUntil(Number time)` → Number | Seconds left until time (never below 0). |
|  | `HasPassed(Number time)` → Boolean | True once time has been reached. |
|  | `IsCooldownReady(Number lastUsedTime, Number cooldown)` → Boolean | True when at least cooldown seconds have passed since lastUsedTime. |
|  | `CooldownLeft(Number lastUsedTime, Number cooldown)` → Number | Seconds of cooldown left (0 when ready). |
|  | `CooldownCharge(Number lastUsedTime, Number cooldown)` → Number | How charged a cooldown is, 0 to 1 (1 = ready). Good for progress bars. |
|  | `TimeProgress(Number startTime, Number duration)` → Number | 0 at startTime, 1 after duration seconds, and stays at 1. Animate anything with it. |
|  | `TimeRemaining(Number startTime, Number duration)` → Number | Like TimeProgress, but counts down from 1 to 0. |
|  | `IsBlinkOn(Number secondsPerBlink = 0.5)` → Boolean | Flips between true and false every secondsPerBlink (flashing text, warnings). |
|  | `SineWave(Number secondsPerCycle = 1, Number offsetDegrees = 0)` → Number | A sine wave from -1 to 1 that repeats every secondsPerCycle. |
|  | `SineWave01(Number secondsPerCycle = 1, Number offsetDegrees = 0)` → Number | The same wave, from 0 to 1. |
|  | `OscillatingValue(Number low, Number high, Number secondsPerCycle = 1)` → Number | Goes smoothly between low and high and back, every secondsPerCycle (pulsing sizes, bobbing heights). |
|  | `CycleStep(Number stepCount, Number secondsPerStep = 0.25)` → Number | Counts 0, 1, 2 ... stepCount - 1 and loops, one step every secondsPerStep (animation frames, color cycles). |
|  | `TicksSince(Number start, Number interval)` → Number | How many intervals have passed since start (an event every interval seconds: compare with the last count). |
|  | `TimeUntilNextTick(Number start, Number interval)` → Number | Seconds until the next interval tick. |
|  | `WaitRandom(in Number minimum, in Number maximum)` → method | Waits a random time between minimum and maximum seconds (random events, bot reaction times). Waits. |
|  | `WaitWhileTrue(in Number seconds = 0.016)` → method | Waits seconds (one tick by default), but ends the rule there if its conditions stop being true. Waits. |
|  | `ChaseUpStep(ref Number value, in Number low, in Number high, in Number duration, in Number stepSeconds)` → method | One step of a duration-second climb from low to high: call it every stepSeconds and value rises to high, then stays there. |
|  | `ChaseDownStep(ref Number value, in Number low, in Number high, in Number duration, in Number stepSeconds)` → method | One step of a duration-second drop from high to low: call it every stepSeconds and value falls to low, then stays there. |

</details>

<details>
<summary><code>arrays/arrays.ostw</code> (25): Arrays: cycling through options, removing duplicates, set operations, min/max, random picks.</summary>

Macros only. Workshop arrays have no sum or range functions, so these cover the common gaps.

| | Name | Description |
|---|---|---|
|  | `IsArrayEmpty(Any[] array)` → Boolean | The array has no values. |
|  | `LastIndexOf(Any[] array)` → Number | The index of the last value (-1 if empty). |
|  | `WrappedValueInArray(Any[] array, Number index)` → Any | The value at index, wrapping around both ends (index -1 is the last value). |
|  | `FirstValuesOf(Any[] array, Number count)` → Any[] | The first count values. |
|  | `LastValuesOf(Any[] array, Number count)` → Any[] | The last count values. |
|  | `IndexArray(Number count)` → Number[] | [0, 1, 2, ... count - 1] (count up to 64), handy with MappedArray and FilteredArray. |
|  | `NextValueInArray(Any[] array, Any current)` → Any | The value after current, going back to the first after the last. |
|  | `PreviousValueInArray(Any[] array, Any current)` → Any | The value before current, going to the last before the first. |
|  | `RandomValuesInArray(Any[] array, Number count)` → Any[] | count different random values. |
| ⚠ | `MaxInArray(Any[] array)` → Any | The largest value. |
| ⚠ | `MinInArray(Any[] array)` → Any | The smallest value. |
| ⚠ | `CountOfValue(Any[] array, Any value)` → Number | How many times value appears. |
| ⚠ | `UniqueValuesOf(Any[] array)` → Any[] | Each value once, in the order they first appear. |
| ⚠ | `ValuesInBoth(Any[] first, Any[] second)` → Any[] | Values that are in both arrays. |
| ⚠ | `ValuesNotIn(Any[] first, Any[] second)` → Any[] | Values of first that aren't in second (RemoveFromArray does the same for single values). |
| ⚠ | `ArrayContainsAll(Any[] first, Any[] second)` → Boolean | Every value of second is also in first. |
|  | `SumArray(ref Number total, ref Number counter, in Number[] values)` → method | Adds up values into total. |
|  | `AverageArray(ref Number average, ref Number counter, in Number[] values)` → method | The average of values into average. |
| ⚠ | `ReversedArray(Any[] array)` → Any[] | The array back to front. |
| ⚠ | `RotatedArray(Any[] array, Number steps = 1)` → Any[] | The array shifted left by steps, wrapping around (rotate a turn order, cycle a playlist). |
| ⚠ | `ArrayWithoutIndex(Any[] array, Number index)` → Any[] | The array without the value at index. |
|  | `ArrayWithInsertedValue(Any[] array, Number index, Any value)` → Any[] | The array with value inserted at index. |
| ⚠ | `ArrayWithReplacedValue(Any[] array, Number index, Any value)` → Any[] | The array with the value at index replaced. |
| ⚠ | `FirstIndexWhere(Any[] array, Boolean condition)` → Number | The index of the first value meeting condition (use ArrayElement() in it), or -1. |
| ⚠ | `CountWhere(Any[] array, Boolean condition)` → Number | How many values meet condition (use ArrayElement() in it). |

</details>

<details>
<summary><code>state/state.ostw</code> (14): State: simple state machines made of two variables of yours: the current state (usually a number) and when it started (a TotalTimeElapsed() timestamp).</summary>

Give your states names with constants in your mode:  
&nbsp;&nbsp;&nbsp;&nbsp;Number Waiting: 0;   Number Fighting: 1;   Number Ended: 2;

| | Name | Description |
|---|---|---|
|  | `TimeInState(Number stateStart)` → Number | Seconds since the current state started. |
|  | `HasStateLasted(Number stateStart, Number seconds)` → Boolean | The current state has lasted at least seconds (a rule condition for timed changes). |
|  | `StateProgress(Number stateStart, Number duration)` → Number | How far through a state that lasts duration seconds, 0 to 1. |
|  | `StateTimeLeft(Number stateStart, Number duration)` → Number | Seconds left in a state that lasts duration seconds. |
|  | `HasJustEnteredState(Number stateStart, Number window = 0.1)` → Boolean | The state started within the last window seconds (one-time "on enter" effects inside looping rules). |
|  | `IsStateOneOf(Any state, Any[] states)` → Boolean | The state is one of these. |
|  | `StateName(Number state, String[] names)` → String | The state's name from a list of names (HUD, debugging). |
|  | `NextState(Number state, Number count)` → Number | The state after state when cycling through count states. |
|  | `SetState(ref Any state, ref Number stateStart, in Any newState)` → method | Switches to newState and restarts the state timer. |
|  | `SetStateIfDifferent(ref Any state, ref Number stateStart, in Any newState)` → method | Switches to newState only if it's not already in it (so the timer doesn't restart). |
|  | `AdvanceState(ref Number state, ref Number stateStart, in Number count)` → method | Moves on to the next of count states. |
|  | `SetStateAfter(ref Any state, ref Number stateStart, in Number seconds, in Any newState)` → method | Switches to newState once the current state has lasted seconds (call it in a loop). |
|  | `WaitThenSetState(ref Any state, ref Number stateStart, in Number seconds, in Any newState)` → method | Waits seconds, then switches to newState. Waits. |
|  | `ShowStateDebugHud(in Any viewer, in Number state, in Number stateStart, in String[] names)` → method | Shows the state's name and how long it has lasted on screen (debugging state machines). |

</details>

<details>
<summary><code>vectors/vectors.ostw</code> (29): Vectors: flat (top-down) math, directions, turning, blending.</summary>

Macros only. Overwatch axes: Left() = +X, Up() = +Y, Forward() = +Z.

| | Name | Description |
|---|---|---|
|  | `FlatVector(Vector v)` → Vector | The vector with its height (Y) set to 0. |
|  | `FlatDistanceBetween(Vector a, Vector b)` → Number | Distance between two spots, ignoring height (good for "is close enough" on stairs and slopes). |
|  | `FlatDirectionTowards(Vector from, Vector to)` → Vector | Direction from -> to, ignoring height (walking and throttle directions). |
|  | `HeightDifferenceBetween(Vector from, Vector to)` → Number | How much higher to is than from (negative = lower). |
|  | `VectorWithX(Vector v, Number x)` → Vector | The vector with its X replaced. |
|  | `VectorWithY(Vector v, Number y)` → Vector | The vector with its Y (height) replaced. |
|  | `VectorWithZ(Vector v, Number z)` → Vector | The vector with its Z replaced. |
|  | `MidpointBetween(Vector a, Vector b)` → Vector | Halfway between two spots. |
|  | `LerpVector(Vector from, Vector to, Number t)` → Vector | Blend from -> to. t = 0 gives from, t = 1 gives to. |
|  | `VectorMovedTowards(Vector from, Vector to, Number maxDistance)` → Vector | from moved toward to by at most maxDistance (never overshoots). |
|  | `VectorWithLength(Vector v, Number length)` → Vector | v pointing the same way with the given length. |
|  | `VectorWithMaxLength(Vector v, Number maxLength)` → Vector | v shortened to maxLength if it's longer (speed caps). |
|  | `VectorSnappedToGrid(Vector v, Number step)` → Vector | Each part rounded to the nearest multiple of step (build grids). |
|  | `YawOf(Vector direction)` → Number | Compass angle of a direction (the same angle DirectionFromAngles takes). |
|  | `PitchOf(Vector direction)` → Number | Up/down angle of a direction (negative = looking up). |
|  | `DirectionFromYaw(Number yaw)` → Vector | A flat direction from a compass angle. |
|  | `TurnedFlatDirection(Vector direction, Number degrees)` → Vector | A flat direction turned by degrees (keeps it flat). |
|  | `VectorRotatedAroundUp(Vector v, Number degrees)` → Vector | Any vector turned around the up axis by degrees, keeping its length and tilt. |
|  | `RightOf(Vector direction)` → Vector | Flat direction to the right / left of a direction (strafing, side offsets). |
|  | `LeftOf(Vector direction)` → Vector | The flat direction 90 degrees to the left of direction. |
|  | `AngleBetweenDirections(Vector a, Vector b)` → Number | Angle between two directions, 0 to 180 degrees. |
|  | `ReflectedVector(Vector v, Vector normal)` → Vector | v bounced off a surface with this normal (ricochets, bouncing balls). |
|  | `VectorProjectedOnto(Vector v, Vector onto)` → Vector | The part of v that goes along onto. |
|  | `VectorProjectedOnPlane(Vector v, Vector normal)` → Vector | v with the part going into a surface removed (sliding along walls and slopes). |
|  | `SpotInFrontOf(Player player = EventPlayer(), Number distance = 3)` → Vector | The spot distance meters in front of the player's eyes. |
|  | `SpotBehind(Player player = EventPlayer(), Number distance = 3)` → Vector | The spot distance meters behind the player (flat). |
|  | `FlatFacingDirectionOf(Player player = EventPlayer())` → Vector | The player's flat forward direction (where they look, without up/down). |
|  | `IsInFrontOf(Player player, Vector position)` → Boolean | True if position is in front of the player (within 90 degrees of where they look). |
|  | `IsBehind(Player player, Vector position)` → Boolean | True if position is behind the player. |

</details>

### Space

<details>
<summary><code>geometry/zones.ostw</code> (18): Zones: is a spot inside an area, closest points, keeping spots inside.</summary>

Macros only. "Circle" and "ring" zones are flat (height ignored).

| | Name | Description |
|---|---|---|
|  | `IsInsideCircle(Vector position, Vector center, Number radius)` → Boolean | Inside a flat circle (height ignored). |
|  | `IsInsideRing(Vector position, Vector center, Number innerRadius, Number outerRadius)` → Boolean | Between the inner and outer radius of a flat ring (height ignored). |
|  | `IsInsideSphere(Vector position, Vector center, Number radius)` → Boolean | Inside a ball of radius around center. |
|  | `IsInsideBox(Vector position, Vector corner1, Vector corner2)` → Boolean | Inside the box between two opposite corners (corners can be in any order). |
|  | `IsInsideCylinder(Vector position, Vector baseCenter, Number radius, Number height)` → Boolean | Inside a standing cylinder (capture points, elevators): flat circle plus a height range above its base. |
|  | `IsInsideCorridor(Vector position, Vector a, Vector b, Number halfWidth)` → Boolean | Inside a flat corridor halfWidth wide running from a to b (lanes, bridges, laser walls). |
|  | `ClosestPointOnSegment(Vector point, Vector a, Vector b)` → Vector | The spot on the line from a to b that's closest to point. |
|  | `DistanceToSegment(Vector point, Vector a, Vector b)` → Number | How far point is from the line from a to b. |
|  | `ClampedInsideBox(Vector position, Vector corner1, Vector corner2)` → Vector | position moved to the nearest spot inside the box. |
|  | `ClampedInsideCircle(Vector position, Vector center, Number radius)` → Vector | position moved to the nearest spot inside the flat circle (height unchanged). |
| ⚠ | `LivingPlayersInCircle(Vector center, Number radius, Team team = Team.All)` → Player[] | Living players of team inside a flat circle. |
| ⚠ | `LivingPlayersInBox(Vector corner1, Vector corner2, Team team = Team.All)` → Player[] | Living players of team inside a box (corners in any order). |
| ⚠ | `LivingPlayersInCylinder(Vector baseCenter, Number radius, Number height, Team team = Team.All)` → Player[] | Living players of team inside a standing cylinder. |
|  | `StormRadius(Number startTime, Number startRadius, Number endRadius, Number shrinkSeconds)` → Number | The storm's radius: from startRadius at startTime down to endRadius over shrinkSeconds. |
|  | `IsInStorm(Player player, Vector center, Number radius)` → Boolean | The player is outside the safe circle. |
| ⚠ | `PlayersInStorm(Vector center, Number radius)` → Player[] | Every living player outside the safe circle. |
|  | `DamagePlayersInStorm(in Vector center, in Number radius, in Number damage = 5)` → method | Damages everyone outside the safe circle (call it every second). |
|  | `ShowStorm(in Vector center, in Number radius, in Color color = Color.Purple)` → method | Shows the safe circle's edge, shrinking live with the radius you pass. |

</details>

<details>
<summary><code>geometry/paths.ostw</code> (18): Paths: curves, arcs, circles, formations and rails (payload tracks, flight paths).</summary>

Macros, plus one method that needs your own variables passed in (ref).  
t / progress go from 0 (start) to 1 (end). Pair them with TimeProgress(startTime, duration) from time.ostw.

| | Name | Description |
|---|---|---|
|  | `PointOnCurvedPath(Vector from, Vector to, Number t, Number bulge, Number wiggles = 1, Number loopSize = 0)` → Vector | A point on a curved flight path from -> to: bulge   = how far it swings to the side (negative = other side) wiggles = how many side-to-side swings (1 = one arc, 3 = zigzag) loopSize = a loop-the-loop that size in the middle (0 = none) |
|  | `PointOnArc(Vector from, Vector to, Number height, Number t)` → Vector | A jump arc from -> to that peaks height meters above the straight line (lobbed grenades, hops). |
|  | `PointOnBezier(Vector from, Vector control, Vector to, Number t)` → Vector | A smooth curve from -> to that bends toward control. |
|  | `PointOnCubicBezier(Vector from, Vector control1, Vector control2, Vector to, Number t)` → Vector | A smooth curve from -> to bent by two controls. |
|  | `PointOnCircle(Vector center, Number radius, Number degrees)` → Vector | The spot on a flat circle at a compass angle. |
|  | `PointOnOrbit(Vector center, Number radius, Number secondsPerLap, Number offsetDegrees = 0)` → Vector | A spot going around a circle once every secondsPerLap (orbiting pickups, patrolling bots). |
|  | `SpotSpreadAround(Vector center, Number index, Number count, Number radius)` → Vector | Spot number index of count, evenly spread around a circle (spawns, pickups, bot rings). |
|  | `SpotInGrid(Vector center, Number index, Number columns, Number spacing)` → Vector | Spot number index in a grid with columns per row, spacing apart, centered on center (enemy formations, seats). |
|  | `SwayOffset(Vector axis, Number amount, Number secondsPerCycle = 6)` → Vector | A side-to-side sway along axis, amount meters each way (formations, floating platforms). |
| ⚠ | `RailSegmentAt(Number[] distances, Number distance)` → Number | Which segment of the rail distance is on (0 = between the first and second point). |
| ⚠ | `PointOnRail(Vector[] points, Number[] distances, Number distance)` → Vector | The spot distance meters along the rail. |
| ⚠ | `RailDirectionAt(Vector[] points, Number[] distances, Number distance)` → Vector | The direction the rail is heading at distance. |
|  | `RailLength(Number[] distances)` → Number | The rail's total length. |
|  | `RailProgressAt(Number[] distances, Number distance)` → Number | How far along the rail, 0 to 1. |
|  | `BuildRailDistances(ref Number[] distances, ref Number counter, in Vector[] points)` → method | Fills distances for a rail. Pass your own variables: the array to fill and a spare number to count with. BuildRailDistances(myRailDistances, myLoopCounter, myRailPoints); |
|  | `PointOnLoopingLine(Vector from, Vector to, Number secondsPerTrip, Number offset = 0)` → Vector | A spot moving from one end to the other, then starting over (conveyor belts, traffic lanes to dodge). offset (0 to 1) spaces out several objects on the same lane. |
|  | `PointGoingBackAndForth(Vector from, Vector to, Number secondsPerTrip, Number offset = 0)` → Vector | A spot sliding back and forth between two ends (moving platforms, patrols). |
|  | `PointEasingBackAndForth(Vector from, Vector to, Number secondsPerTrip, Number offset = 0)` → Vector | The same, easing in and out at each end (smoother platforms and elevators). |

</details>

<details>
<summary><code>grid/grid.ostw</code> (11): Grids: boards for puzzle and board games (falling blocks, Connect 4, chess, minesweeper, tic-tac-toe).</summary>

Cells are numbered row by row from 0: index = row * columns + column. Rows count up from row 0.  
Store a board as one array with columns * rows values. Macros only.

| | Name | Description |
|---|---|---|
|  | `CellIndex(Number column, Number row, Number columns)` → Number | The array index of a cell. |
|  | `ColumnOfCell(Number index, Number columns)` → Number | The column of an array index. |
|  | `RowOfCell(Number index, Number columns)` → Number | The row of an array index. |
|  | `IsInsideGrid(Number column, Number row, Number columns, Number rows)` → Boolean | The cell is on the board. |
|  | `CellValue(Any[] board, Number column, Number row, Number columns)` → Any | The value in a cell of a board array. |
|  | `BoardRow(Any[] board, Number row, Number columns)` → Any[] | A row of a board as its own array. |
| ⚠ | `IsLineOf(Any[] board, Number columns, Number rows, Number column, Number row, Number stepColumn, Number stepRow, Number length, Any value)` → Boolean | length cells in a row all hold value, starting at (column, row) and stepping (stepColumn, stepRow): (1, 0) right, (0, 1) up, (1, 1) and (1, -1) diagonals. length up to 10. |
| ⚠ | `IsRowFull(Any[] board, Number row, Number columns)` → Boolean | Every cell of a row holds a value (line clears in falling-block games). |
|  | `CellPosition(Vector origin, Number column, Number row, Number cellSize, Vector rightAxis, Vector upAxis = Up())` → Vector | The world spot of a cell. origin is cell (0, 0); rightAxis/upAxis are the board's directions (standing board like Connect 4: a flat rightAxis and Up(); a floor board: two flat directions). |
|  | `CellAtPosition(Vector origin, Vector position, Number cellSize, Vector rightAxis, Vector upAxis = Up())` → Vector | The nearest cell to a world spot on the board, as Vector(column, row, 0) (what the player is aiming at, where a piece landed). |
|  | `RotatedPieceOffset(Vector offset, Number quarterTurns)` → Vector | A piece's block offset Vector(x, y, 0) turned counterclockwise by 90-degree steps (falling-block rotation). |

</details>

<details>
<summary><code>maps/mapdata.ostw</code> (19): Map data for the 41 maps that have pathfinding data (and their Winter/Halloween/Lunar New Year versions): a central walkable spot, the playable bounds, floor and ceiling heights, and 8 spread-out spawn spots.</summary>

Made from the pathfinding nodes, so every spot is somewhere a player can stand.  
Each macro looks the current map up, which is a lot of workshop elements: if you use them often, store  
MapDataIndex() in a variable once and use the ...Of(index) versions.  
Maps: Antarctic Peninsula, Ayutthaya, Black Forest, Busan, Castillo, Château Guillard, Circuit Royal, Colosseo, Dorado, Ecopoint: Antarctica, Eichenwalde, Esperança, Hanamura, Hanaoka, Havana, Hollywood, Horizon Lunar Colony, Junkertown, Kanezaka, King's Row, Lijiang Tower, Malevento, Midtown, Necropolis, Neon Junction, New Queen Street, Numbani, Oasis, Paraíso, Paris, Petra, Practice Range, Rialto, Route 66, Runasapi, Samoa, Shambali Monastery, Temple of Anubis, Throne of Anubis, Volskaya Industries, Watchpoint: Gibraltar.

| | Name | Description |
|---|---|---|
|  | `MapDataIndex()` → Number | Which map this is in the tables below (-1 if it's not one of them). |
|  | `HasMapData()` → Boolean | This map has data here. |
|  | `IsCurrentMap(Map whichMap)` → Boolean | True on whichMap: IsCurrentMap(Map.Hanamura). |
|  | `MapNameOf(Number index)` → String | The map's name for map index. |
|  | `MapCenterOf(Number index)` → Vector | A walkable spot near the middle of the map's main area, for map index. |
|  | `MapLowCornerOf(Number index)` → Vector | The lowest corner of the walkable area, for map index. |
|  | `MapHighCornerOf(Number index)` → Vector | The highest corner of the walkable area, for map index. |
|  | `MapRadiusOf(Number index)` → Number | How far the main area reaches from the center (flat meters), for map index. |
|  | `CurrentMapName()` → String | The current map's name. |
|  | `CurrentMapCenter()` → Vector | A walkable spot near the middle of the current map. |
|  | `CurrentMapLowCorner()` → Vector | The lowest corner of the current map's walkable area. |
|  | `CurrentMapHighCorner()` → Vector | The highest corner of the current map's walkable area. |
|  | `CurrentMapRadius()` → Number | How far the current map's main area reaches from its center. |
|  | `CurrentMapFloorHeight()` → Number | The lowest walkable height on the current map (below this, players have fallen out). |
|  | `CurrentMapCeilingHeight()` → Number | The highest walkable height on the current map. |
|  | `IsInsideMapBounds(Vector position, Number margin = 5)` → Boolean | The position is inside the current map's walkable bounds (plus margin meters). |
|  | `IsBelowMapFloor(Player player = EventPlayer(), Number margin = 10)` → Boolean | The player fell below the map. |
|  | `LoadMapSpawnSpots(ref Any spots)` → method | Fills spots with the current map's 8 spread-out spawn spots (falls back to the map's own spawn points on other maps). Two actions: it stores the map index in spots first so the map lookup only runs once. |
|  | `LoadMapHighGround(ref Any spots)` → method | Fills spots with 8 spread-out high places on the current map (the top quarter of walkable heights: snipers, kings of the hill). Empty on maps without data. Two actions, like LoadMapSpawnSpots. |

</details>

<details>
<summary><code>pads/pads.ostw</code> (8): Pads: jump pads, launch pads, dash pads and teleporters (parkour, arena and party modes).</summary>

| | Name | Description |
|---|---|---|
|  | `IsOnPad(Player player, Vector pad, Number radius = 1.5)` → Boolean | The player is standing on a pad. |
| ⚠ | `PlayersOnPad(Vector pad, Number radius = 1.5)` → Player[] | Living players standing on a pad. |
|  | `UseJumpPad(in Player player, in Number speed = 15)` → method | Bounces the player straight up. |
|  | `UseLaunchPad(in Player player, in Vector direction, in Number speed = 20)` → method | Launches the player in a direction (aim it up a bit to fly over gaps). |
|  | `UseDashPad(in Player player, in Number speed = 18)` → method | Shoots the player forward the way they face. |
|  | `UseTeleporter(in Player player, in Vector destination, in Vector lookAt)` → method | Teleports the player to destination, facing lookAt, with effects at both ends. |
|  | `ShowPad(in Vector pad, in Color color = Color.SkyBlue, in Number radius = 1.5, Icon icon = Icon.ArrowUp)` → method | Marks a pad: a ring, a pulse and an icon above it. |
|  | `ShowTeleporter(in Vector entry, in Vector exit, in Color color = Color.Violet)` → method | Marks both ends of a teleporter: rings and swirling orbs at the entry and a ring at the exit. |

</details>

<details>
<summary><code>interact/interact.ostw</code> (8): Interact: things players use by pressing Interact (doors, levers, generators, NPCs): range checks, prompts that show only to players close enough and looking, and hold-to-use bars.</summary>

| | Name | Description |
|---|---|---|
|  | `IsInInteractRange(Player player, Vector spot, Number radius = 2.5)` → Boolean | The player is within radius of spot. |
|  | `IsLookingToInteract(Player player, Vector spot, Number radius = 2.5, Number degrees = 30)` → Boolean | Near the spot and looking at it. |
|  | `IsInteractingWith(Player player, Vector spot, Number radius = 2.5)` → Boolean | Pressing Interact while near and looking at the spot (a rule condition). |
|  | `InteractHoldProgress(Number holdStart, Number holdSeconds = 2)` → Number | How far through a hold that started at holdStart, 0 to 1. |
| ⚠ | `PlayerUsingSpot(Vector spot, Number radius = 2.5)` → Player | The closest living player using the spot (near, looking, holding Interact), or null. |
|  | `ShowInteractPrompt(in Vector spot, in String action, in Number radius = 2.5)` → method | "Interact  Open the door" floating at the spot, only for players near it and looking at it. |
|  | `ShowInteractHoldBar(in Player player, in Number holdStart, in Number holdSeconds = 2, in String action = "Using")` → method | A bar filling while the player holds Interact (pass holdStart, a variable you set when they start holding). |
|  | `MarkInteractableSpot(in Vector spot, in Color color = Color.Yellow)` → method | Marks something usable: sparkles and a hand icon over it. |

</details>

<details>
<summary><code>pickups/pickups.ostw</code> (8): Pickups: health packs, ammo, ultimate charge and power-ups that respawn.</summary>

Each pickup keeps the time it was last  
taken in a variable of yours; it's back after respawnSeconds. Run its rule for players within reach.

| | Name | Description |
|---|---|---|
|  | `IsPickupAvailable(Number takenAt, Number respawnSeconds = 10)` → Boolean | The pickup has respawned. |
|  | `PickupRespawnTimeLeft(Number takenAt, Number respawnSeconds = 10)` → Number | Seconds until it respawns. |
| ⚠ | `PlayerTakingPickup(Vector position, Number radius = 1.5)` → Player | The closest living player close enough to take it, or null. |
|  | `ShowPickup(in Vector position, in Number takenAt, in Number respawnSeconds = 10, in Color color = Color.Green, Icon icon = Icon.Plus)` → method | Shows the pickup: an orb and an icon while it's there, a countdown while it respawns. |
|  | `TakeHealthPack(ref Number takenAt, in Player player, in Number amount = 75, in Number respawnSeconds = 10)` → method | A health pack: heals amount if it's there. |
|  | `TakeAmmoPack(ref Number takenAt, in Player player, in Number respawnSeconds = 10)` → method | An ammo pack: refills the clip if it's there. |
|  | `TakeUltimateChargePickup(ref Number takenAt, in Player player, in Number percent = 25, in Number respawnSeconds = 20)` → method | Ultimate charge: adds percent if it's there. |
|  | `TakePowerUp(ref Number takenAt, in Player player, in Number damagePercent = 150, in Number seconds = 8, in Number respawnSeconds = 30)` → method | A damage power-up for seconds, if it's there. Waits while it lasts. |

</details>

<details>
<summary><code>weather/weather.ostw</code> (5): Weather: atmosphere made from effects that follow each player (snow, embers, sandstorm, fog) and lightning flashes.</summary>

Lasting effects count toward Overwatch's 128-effect limit: one per player each.

| | Name | Description |
|---|---|---|
|  | `CreateSnow(in Player player, in Any visibleTo = AllPlayers(Team.All))` → method | Snowflakes drifting around a player (give it to every player for snowfall). |
|  | `CreateEmbers(in Player player, in Any visibleTo = AllPlayers(Team.All))` → method | Glowing embers around a player (fire levels, lava). |
|  | `CreateSandstorm(in Player player, in Any visibleTo = AllPlayers(Team.All))` → method | A dusty orange haze around a player. |
|  | `CreateFog(in Vector center, in Number radius = 20, in Any visibleTo = AllPlayers(Team.All))` → method | A gray fog bank over an area. |
|  | `PlayLightning(in Vector center, in Number radius = 40, in Any visibleTo = AllPlayers(Team.All))` → method | A lightning flash and thunder somewhere in the sky near center. |

</details>

### Players and heroes

<details>
<summary><code>players/players.ostw</code> (35): Players: humans vs bots, teams, enemies, closest players, player state.</summary>

Macros only. Works in team modes and free-for-all (in FFA everyone else is an enemy).  
Careful: macros that take a player and use FilteredArray/SortedArray (e.g. ClosestVisibleEnemyTo) shouldn't be passed  
ArrayElement() from another array function: Overwatch can't nest them.

| | Name | Description |
|---|---|---|
|  | `IsHuman(Player player = EventPlayer())` → Boolean | Not a dummy bot. |
| ⚠ | `HumansOnTeam(Team team = Team.All)` → Player[] | Real players on a team (no dummy bots). |
| ⚠ | `BotsOnTeam(Team team = Team.All)` → Player[] | Dummy bots on a team. |
| ⚠ | `LivingHumansOnTeam(Team team = Team.All)` → Player[] | Living human players on team. |
| ⚠ | `NumberOfHumansOn(Team team = Team.All)` → Number | How many human players are on team. |
| ⚠ | `NumberOfBotsOn(Team team = Team.All)` → Number | How many dummy bots are on team. |
| ⚠ | `SpawnedPlayersOnTeam(Team team = Team.All)` → Player[] | Players who have actually spawned in (not still picking a hero). |
| ⚠ | `LivingPlayersNear(Vector position, Number radius, Team team = Team.All)` → Player[] | Alive players near a spot (PlayersWithinRadius also counts dead players). |
|  | `AreEnemies(Player a, Player b)` → Boolean | True if a and b fight each other (different teams, or anyone else in free-for-all). |
|  | `AreTeammates(Player a, Player b)` → Boolean | True if a and b are on the same team (never in free-for-all). |
| ⚠ | `EnemiesOf(Player player = EventPlayer())` → Player[] | Living enemies of a player (works in free-for-all too). |
| ⚠ | `TeammatesOf(Player player = EventPlayer())` → Player[] | Living teammates of a player, not counting them (empty in free-for-all). |
|  | `TeamNumberOf(Team team)` → Number | 1 for Team 1, 2 for Team 2, 0 for free-for-all. |
|  | `TeamFromNumber(Number number)` → Team | Team.Team1 for 1, Team.Team2 for 2. |
|  | `TeamWithFewerPlayers()` → Team | The team with fewer players right now (Team 1 on a tie). For auto-balancing. |
| ⚠ | `ClosestPlayerIn(Player[] players, Vector position)` → Player | The player in the list closest to position. |
| ⚠ | `FarthestPlayerIn(Player[] players, Vector position)` → Player | The player in the list farthest from position. |
| ⚠ | `ClosestEnemyTo(Player player = EventPlayer())` → Player | The closest living enemy (works in free-for-all too). |
| ⚠ | `ClosestVisibleEnemyTo(Player player = EventPlayer(), Number range = 1000)` → Player | The closest enemy within range that the player can actually see. |
| ⚠ | `MostHurtTeammateOf(Player player = EventPlayer(), Number range = 30)` → Player | The most hurt teammate within range (healers, repair packs). Null if nobody is hurt. |
| ⚠ | `TopScorerIn(Player[] players = AllPlayers(Team.All))` → Player | The player with the highest score. |
|  | `RandomLivingPlayer(Team team = Team.All)` → Player | A random living player on team. |
|  | `IsMovingFasterThan(Player player = EventPlayer(), Number threshold = 0.5)` → Boolean | Moving faster than a slow walk. |
|  | `IsStandingStill(Player player = EventPlayer(), Number threshold = 0.5)` → Boolean | Barely moving. |
|  | `IsAirborne(Player player = EventPlayer())` → Boolean | Off the ground (jumping, falling, flying). |
|  | `HealthPercentOf(Player player = EventPlayer())` → Number | Health as 0-100. |
|  | `IsLowHealth(Player player = EventPlayer(), Number fraction = 0.35)` → Boolean | Health is at or below fraction of max. |
|  | `IsFullHealth(Player player = EventPlayer())` → Boolean | At full health. |
|  | `IsHostSpectating()` → Boolean | True while the host is spectating instead of playing. |
|  | `HeightAboveGround(Player player = EventPlayer())` → Number | How high the player is above the floor under them. |
|  | `PredictedPositionOf(Player player, Number seconds)` → Vector | Where the player will be in seconds if they keep moving the same way. |
|  | `SpotForSlot(Vector center, Player player = EventPlayer(), Number spacing = 1.5)` → Vector | A spot near center spread out by slot, so players spawning together don't stack (slot 0 stays in the middle). |
| ⚠ | `SafestSpot(Vector[] spots, Team enemyTeam)` → Vector | The spot farthest from the nearest living enemy (respawns, pickups). |
| ⚠ | `SpotNearTeam(Vector[] spots, Player player = EventPlayer())` → Vector | The spot closest to the player's living teammates (spawn near your team). |
| ⚠ | `PlayerInFrontOf(Player player = EventPlayer(), Number degrees = 30, Number range = 15)` → Player | The closest living player in the player's view within degrees and range (hot potato passing, tagging). |

</details>

<details>
<summary><code>players/heroes.ostw</code> (31): Heroes: roles, hero groups (snipers, hitscan, close range...), random heroes, names with icons, and forcing or limiting heroes.</summary>

Ability state is in abilities/state.ostw.  
The groups are judgment calls for bot and mode logic: edit them to taste.

| | Name | Description |
|---|---|---|
|  | `IsTankHero(Player player = EventPlayer())` → Boolean | On a tank hero. |
|  | `IsDamageHero(Player player = EventPlayer())` → Boolean | On a damage hero. |
|  | `IsSupportHero(Player player = EventPlayer())` → Boolean | On a support hero. |
|  | `IsOneOfHeroes(Player player, Hero[] heroes)` → Boolean | True if the player is on one of these heroes. |
|  | `IsPlayingHero(Hero hero, Player player = EventPlayer())` → Boolean | Playing hero, or Echo duplicating hero. |
|  | `RoleName(Hero hero)` → String | "Tank", "Damage" or "Support". |
|  | `AllSniperHeroes()` → Hero[] | Long-range precision heroes. |
|  | `AllHitscanHeroes()` → Hero[] | Heroes whose main weapon hits instantly (no travel time to lead). |
|  | `AllProjectileHeroes()` → Hero[] | Heroes whose main weapon fires travelling projectiles (bots have to lead these). |
|  | `AllCloseRangeHeroes()` → Hero[] | Heroes that fight up close. |
|  | `AllFlyingHeroes()` → Hero[] | Heroes that fly or hover. |
|  | `AllBarrierHeroes()` → Hero[] | Heroes that carry a barrier shield. |
|  | `AllMobileHeroes()` → Hero[] | Very mobile heroes (dashes, blinks, wall rides). |
|  | `IsHitscanHero(Player player = EventPlayer())` → Boolean | On one of the hitscan heroes. |
|  | `IsCloseRangeHero(Player player = EventPlayer())` → Boolean | On one of the close-range heroes. |
|  | `RandomHero()` → Hero | Any random hero. |
|  | `RandomTankHero()` → Hero | A random tank hero. |
|  | `RandomDamageHero()` → Hero | A random damage hero. |
|  | `RandomSupportHero()` → Hero | A random support hero. |
| ⚠ | `AllHeroesExcept(Hero[] excluded)` → Hero[] | Every hero except these (e.g. ban a few from a random-hero mode). |
| ⚠ | `RandomHeroExcept(Hero[] excluded)` → Hero | A random hero that is not one of these. |
|  | `RandomNewHeroFor(Player player = EventPlayer())` → Hero | A random hero that isn't the player's current one (hero roulette). |
|  | `NextHero(Hero hero)` → Hero | The next hero in the hero list (hero select menus). |
|  | `PreviousHero(Hero hero)` → Hero | The previous hero in the hero list. |
|  | `HeroNameWithIcon(Hero hero)` → String | "[icon] Ana" text. |
|  | `PlayerNameWithHeroIcon(Player player = EventPlayer())` → String | "[icon] PlayerName" text, with the icon of their hero. |
|  | `ForceHero(in Player player, in Hero hero)` → method | Makes the player play hero (and stay on it until ReleaseHero). |
|  | `ReleaseHero(in Player player)` → method | Lets the player pick heroes freely again. |
|  | `LimitHeroesTo(in Player player, in Hero[] heroes)` → method | Only lets the player pick from heroes. |
|  | `AllowAllHeroes(in Player player)` → method | Allows every hero again. |
|  | `SwapToRandomHero(in Player player)` → method | Swaps the player to a random different hero (hero roulette). |

</details>

<details>
<summary><code>abilities/state.ostw</code> (24): Abilities: what the player's abilities are doing, turning abilities and weapons on and off, and custom abilities with cooldowns of your own (store when each was last used in a variable).</summary>

| | Name | Description |
|---|---|---|
|  | `IsAbilityReady(Player player, Button button)` → Boolean | The ability on button is off cooldown. |
|  | `AbilityCooldownLeft(Player player, Button button)` → Number | Seconds until the ability is ready. |
|  | `IsUltimateReady(Player player = EventPlayer())` → Boolean | The player's ultimate is fully charged. |
|  | `IsUsingAnyAbility(Player player = EventPlayer())` → Boolean | The player is using an ability or their ultimate right now. |
|  | `IsAttacking(Player player = EventPlayer())` → Boolean | The player is shooting or meleeing right now. |
|  | `AbilityIconOf(Player player, Button button)` → String | The icon of one of the player's abilities, e.g. AbilityIconOf(EventPlayer(), Button.Ability1) for HUD hints. |
|  | `AbilityCooldownText(Player player, Button button)` → String | "Ready" or seconds left, for a HUD next to an ability icon. |
|  | `AbilityStatusText(Player player, Button button)` → String | "[icon] Ready" / "[icon] 4". |
|  | `IsCustomAbilityReady(Number lastUsed, Number cooldown)` → Boolean | A custom ability last used at lastUsed (a TotalTimeElapsed() timestamp) is ready again. |
|  | `CustomAbilityCooldownLeft(Number lastUsed, Number cooldown)` → Number | Seconds until it's ready. |
|  | `CustomAbilityChargePercent(Number lastUsed, Number cooldown)` → Number | How charged it is, 0 to 100 (for progress bars). |
|  | `CustomAbilityCooldownText(Number lastUsed, Number cooldown)` → String | "Ready" or seconds left. |
|  | `IsCustomAbilityPressed(Player player, Button button, Number lastUsed, Number cooldown)` → Boolean | The player is pressing button and the custom ability is ready (a rule condition for custom abilities). |
|  | `UseCustomAbility(ref Number lastUsed)` → method | Starts a custom ability's cooldown (stores now in lastUsed). |
|  | `ShowCustomAbilityHud(in Player player, in String name, in Button button, in Number lastUsed, in Number cooldown, in Number sortOrder = 0)` → method | Shows a custom ability as a progress bar that fills while it recharges: "F  Grapple  Ready". |
|  | `ResetAbilityCooldowns(in Player player)` → method | Puts both abilities (and alt-fire cooldowns) off cooldown. |
|  | `FillUltimate(in Player player)` → method | Fills the player's ultimate. |
|  | `DisableAllAbilities(in Player player)` → method | Turns off both abilities and the ultimate. |
|  | `EnableAllAbilities(in Player player)` → method | Turns both abilities and the ultimate back on. |
|  | `DisableWeapons(in Player player)` → method | Turns off shooting and melee. |
|  | `EnableWeapons(in Player player)` → method | Turns shooting and melee back on. |
|  | `LockEverything(in Player player)` → method | Turns off every ability, weapon, jump and crouch (for minigames where only movement counts). |
|  | `UnlockEverything(in Player player)` → method | Turns everything back on. |
|  | `RefillAmmo(in Player player)` → method | Refills the player's ammo (call it in a loop for infinite ammo). |

</details>

<details>
<summary><code>abilities/powers.ostw</code> (18): Powers: building blocks for custom abilities.</summary>

Pair them with a cooldown from abilities/state.ostw:  
&nbsp;&nbsp;&nbsp;&nbsp;rule: "Blink" Event.OngoingPlayer if (IsCustomAbilityPressed(EventPlayer(), Button.Ability1, blinkUsedAt, 4) == true)  
&nbsp;&nbsp;&nbsp;&nbsp;{ UseCustomAbility(blinkUsedAt); Blink(EventPlayer()); }  
Powers that last a while wait, so call them in a rule that can wait.

| | Name | Description |
|---|---|---|
|  | `EnemiesAround(Player player, Number radius)` → Player[] | Enemies within radius of the player who aren't behind walls (works in free-for-all too). |
|  | `Blink(in Player player, in Number distance = 8)` → method | Teleports the player up to distance meters the way they face (stopping at walls), Tracer-style. |
|  | `Leap(in Player player, in Number forward = 12, in Number up = 8)` → method | Leaps forward and up, Winston-style. |
|  | `Grapple(in Player player, in Number range = 25, in Number speed = 22)` → method | Pulls the player toward the spot they aim at, if it's within range (grappling hook). |
|  | `TeleportBehind(in Player player, in Player target, in Number distance = 2)` → method | Teleports behind a target, facing them (assassins). |
|  | `SlamGround(in Player player, in Number damage = 60, in Number radius = 6)` → method | Slams down to the ground, then damages enemies around the landing spot. Waits until landing. |
|  | `HealPulse(in Player player, in Number amount = 50, in Number radius = 6)` → method | Heals teammates around the player (and the player). |
|  | `DamageNova(in Player player, in Number damage = 60, in Number radius = 5)` → method | Damages enemies around the player. |
|  | `StunNova(in Player player, in Number seconds = 1, in Number radius = 6)` → method | Stuns enemies around the player. |
|  | `KnockDownNova(in Player player, in Number seconds = 1.5, in Number radius = 5)` → method | Knocks down enemies around the player. |
|  | `DropShieldBubble(ref Any effectId, ref Any modificationId, in Player player, in Number radius = 4, in Number seconds = 3, in Number damageTakenPercent = 50)` → method | A bubble where the player dropped it that cuts damage taken by teammates inside to damageTakenPercent. effectId and modificationId are variables of yours. Waits for seconds. |
|  | `Vanish(in Player player, in Number seconds = 3)` → method | Invisible to enemies for seconds. Waits. |
|  | `BoostSpeed(in Player player, in Number percent = 150, in Number seconds = 3)` → method | Faster for seconds. Waits. |
|  | `BoostDamage(in Player player, in Number percent = 150, in Number seconds = 4)` → method | More damage for seconds. Waits. |
|  | `Regenerate(in Player player, in Number healthPerSecond = 30, in Number seconds = 4)` → method | Heals over time. |
|  | `FireProjectile(ProjectileType type, in Player player, in Number damage = 50, in Number speed = 40, in Number explosionRadius = 0, in Number gravity = 0)` → method | Fires a projectile where the player aims (types: ProjectileType.PharahRocket, .GenjiShuriken, .MeiIcicle, .OrbProjectile...). |
|  | `FireRocket(in Player player, in Number damage = 80, in Number radius = 3, in Number speed = 35)` → method | Fires a rocket that explodes. |
|  | `FireHealingOrb(in Player player, in Number healing = 50, in Number speed = 30)` → method | Fires a healing orb that heals teammates it hits. |

</details>

<details>
<summary><code>buffs/buffs.ostw</code> (26): Buffs: custom buffs and debuffs with durations: damage and healing over time, crowd control, damage taken up or down, healing blocked, temporary shields and armor, reveals.</summary>

Built on Overwatch's statuses, health pools  
and damage modifications, so they stack and wear off the way Overwatch's own do.  
Ones that change a player's stats for a while wait, so call them in a rule that can wait (or a subroutine with async).

| | Name | Description |
|---|---|---|
|  | `Burn(in Player target, in Player attacker = null, in Number damagePerSecond = 20, in Number seconds = 3)` → method | Burns the target: damage every second plus the burning look. |
|  | `Poison(in Player target, in Player attacker = null, in Number damagePerSecond = 10, in Number seconds = 5)` → method | Poisons the target: damage every second with a green flash. |
|  | `GiveRegeneration(in Player target, in Player healer = null, in Number healingPerSecond = 20, in Number seconds = 5)` → method | Heals the target every second. |
|  | `Freeze(in Player target, in Player attacker = null, in Number seconds = 2)` → method | Frozen solid (Mei's freeze). |
|  | `Stun(in Player target, in Player attacker = null, in Number seconds = 1)` → method | Stunned: can't move or act. |
|  | `PutToSleep(in Player target, in Player attacker = null, in Number seconds = 3)` → method | Asleep until hit or the time runs out. |
|  | `Hack(in Player target, in Player attacker = null, in Number seconds = 2)` → method | Hacked: no abilities. |
|  | `KnockDown(in Player target, in Player attacker = null, in Number seconds = 1.5)` → method | Knocked down. |
|  | `Root(in Player target, in Player attacker = null, in Number seconds = 2)` → method | Rooted: can't move but can still shoot. |
|  | `Slow(in Player target, in Number percent = 50, in Number seconds = 3)` → method | Slowed to percent speed for seconds. Waits. |
|  | `MakeInvulnerable(in Player target, in Number seconds = 2)` → method | Takes no damage. |
|  | `MakeUnkillable(in Player target, in Number seconds = 2)` → method | Takes damage but can't die. |
|  | `PhaseOut(in Player target, in Number seconds = 1)` → method | Phased out: untouchable and can't act (Reaper's wraith). |
|  | `Cleanse(in Player target)` → method | Removes every crowd control status and stops damage over time. |
|  | `ModifyDamageTaken(ref Any modificationId, in Player target, in Number percent = 130, in Number seconds = 4)` → method | Takes percent damage for seconds (above 100 = vulnerable, below = armored). modificationId is a variable of yours. Waits. |
|  | `ModifyHealingTaken(ref Any modificationId, in Player target, in Number percent = 0, in Number seconds = 3)` → method | Receives percent healing for seconds (0 blocks healing, like Ana's grenade). modificationId is a variable of yours. Waits. |
|  | `ModifyDamageDealt(in Player target, in Number percent = 150, in Number seconds = 4)` → method | Deals percent damage for seconds. Waits. |
|  | `GiveTemporaryShields(ref Any poolId, in Player target, in Number amount = 100, in Number seconds = 5)` → method | Extra shields for seconds (they recharge like normal shields). poolId is a variable of yours. Waits. |
|  | `GiveTemporaryArmor(ref Any poolId, in Player target, in Number amount = 100, in Number seconds = 5)` → method | Extra armor for seconds. poolId is a variable of yours. Waits. |
|  | `Reveal(in Player target, in Any viewers, in Number seconds = 5, in Color color = Color.Red)` → method | Outlines the target through walls for viewers for seconds. Waits. |
|  | `IsBurning(Player player = EventPlayer())` → Boolean | Burning right now. |
|  | `IsDisabled(Player player = EventPlayer())` → Boolean | Can't act: stunned, asleep, frozen or knocked down. |
|  | `IsImmobile(Player player = EventPlayer())` → Boolean | Can't move: disabled or rooted. |
|  | `IsProtected(Player player = EventPlayer())` → Boolean | Can't be hurt or killed right now. |
|  | `StackedValue(Number base, Number stacks, Number perStack, Number maxStacks = 5)` → Number | A stacking value: base plus perStack for each stack, up to maxStacks. |
|  | `StatusText(Player player = EventPlayer())` → String | "Burning Frozen" style list of the player's statuses (HUD, debugging). |

</details>

<details>
<summary><code>health/health.ostw</code> (18): Health: exact health setting, armor and shield pools, lifesteal, assists and environmental kill credit.</summary>

| | Name | Description |
|---|---|---|
|  | `MissingHealth(Player player = EventPlayer())` → Number | Health missing from full. |
|  | `IsCriticalHealth(Player player = EventPlayer(), Number fraction = 0.25)` → Boolean | Below fraction of full health. |
|  | `ArmorOf(Player player = EventPlayer())` → Number | Armor left. |
|  | `ShieldsOf(Player player = EventPlayer())` → Number | Shields left. |
|  | `PlainHealthOf(Player player = EventPlayer())` → Number | Plain health left (not counting armor and shields). |
|  | `HealthBreakdownText(Player player = EventPlayer())` → String | "200 health  50 armor  25 shields". |
|  | `LifestealAmount(Number damage, Number percent = 20)` → Number | How much a lifesteal of percent heals for damage dealt. |
|  | `SetHealth(in Player player, in Number amount)` → method | Sets health to exactly amount. |
|  | `SetHealthPercent(in Player player, in Number percent)` → method | Sets health to percent of maximum. |
|  | `FillHealth(in Player player)` → method | Fills health to maximum. |
|  | `AddArmor(ref Any poolId, in Player player, in Number amount = 100)` → method | Gives the player extra armor (kept until removed). poolId is a variable of yours, for RemoveHealthPool. |
|  | `AddShields(ref Any poolId, in Player player, in Number amount = 100)` → method | Gives the player extra shields that recharge. |
|  | `AddExtraHealth(ref Any poolId, in Player player, in Number amount = 100)` → method | Gives the player extra plain health. |
|  | `RemoveHealthPool(in Any poolId)` → method | Removes a health pool made by AddArmor / Shields / Extra. |
|  | `RemoveAllHealthPools(in Player player)` → method | Removes every health pool the workshop gave the player. |
|  | `ApplyLifesteal(in Player attacker, in Number damage, in Number percent = 20)` → method | Heals the attacker for percent of damage dealt (call it in a Player Dealt Damage rule with EventDamage()). |
|  | `GiveAssist(ref Any assistId, in Any assisters, in Player target)` → method | Gives assisters assist credit when target dies. assistId is a variable of yours (stop it with StopAssist). |
|  | `CreditEnvironmentKill(in Player victim, in Player credited)` → method | Credits a player when victim dies to the environment (knocked off the map counts as their kill: sumo, knockback modes). |

</details>

<details>
<summary><code>health/streaks.ostw</code> (5): Streaks: kill streaks and multikills.</summary>

Keep a streak count, a multikill count and the last kill time in  
player variables of yours; call CountStreakKill in a Player Earned Elimination rule and EndStreak when they die.

| | Name | Description |
|---|---|---|
|  | `StreakName(Number streak)` → String | "Killing spree" at 3, "Rampage" at 5, "Unstoppable" at 7, "Legendary" at 10 ("" between). |
|  | `MultikillName(Number kills)` → String | "Double kill", "Triple kill", "Quad kill", "Team wipe" for 2, 3, 4, 5+ kills in quick succession ("" for 1). |
|  | `IsInMultikillWindow(Number lastKillTime, Number window = 3)` → Boolean | The last kill was within window seconds (the next one counts toward a multikill). |
|  | `CountStreakKill(ref Number streak, ref Number multikill, ref Number lastKillTime, in Player killer, in Number window = 3)` → method | Counts a kill: streak up, multikill up if quick enough, and announces streaks and multikills. |
|  | `EndStreak(ref Number streak, in Player victim, in Player killer)` → method | Ends a streak (call when the player dies), announcing who ended a big one. |

</details>

<details>
<summary><code>input/input.ostw</code> (15): Input: movement keys as directions, aiming, and button prompts.</summary>

Macros only.

| | Name | Description |
|---|---|---|
|  | `IsPressingMovement(Player player = EventPlayer(), Number deadzone = 0.2)` → Boolean | True while the player is pressing a movement key (or the stick is past the deadzone). |
|  | `ForwardInputOf(Player player = EventPlayer())` → Number | Forward/back input, -1 to 1. |
|  | `SidewaysInputOf(Player player = EventPlayer())` → Number | Sideways input, -1 to 1 (positive = left, Overwatch's Left() axis). |
|  | `ThrottleDirectionOf(Player player = EventPlayer())` → Vector | The flat world direction the movement keys point, relative to where the player looks (normal controls). |
|  | `ScreenThrottleDirectionOf(Player player = EventPlayer(), Number screenTurn = 0)` → Vector | The movement keys as a fixed screen direction for top-down cameras: W is always the same way, whatever way the player faces. If W doesn't point "up" on your camera, set screenTurn to 90, 180 or 270. |
|  | `AimPointOf(Player player = EventPlayer(), Number range = 100)` → Vector | The spot the player's crosshair is on (first wall or player hit), up to range meters away. |
|  | `PlayerUnderCrosshair(Player player = EventPlayer(), Number range = 100)` → Player | The player under the crosshair, or null. |
|  | `AimSurfaceNormalOf(Player player = EventPlayer(), Number range = 100)` → Vector | The direction the surface under the crosshair faces (place things flat on walls/floors). |
|  | `IsAimingAt(Player player, Vector position, Number maxDegrees = 10)` → Boolean | True if the crosshair is within maxDegrees of position (and the spot is in sight). |
|  | `IsAimingAtPlayer(Player player, Player target, Number maxDegrees = 5)` → Boolean | True if the crosshair is within maxDegrees of the target's head and they're in sight. |
|  | `ButtonPrompt(Button button, String action)` → String | "F Open the door" |
|  | `HoldPrompt(Button button, String action)` → String | "Hold F to open the door" |
|  | `PressPrompt(Button button, String action)` → String | "Press F to open the door" |
|  | `DisallowAllButtons(in Any players = EventPlayer())` → method | Turns off every button (Primary, Secondary, Ability 1 and 2, Ultimate, Interact, Jump, Melee, Reload, Crouch) for cutscenes and menus. |
|  | `AllowAllButtons(in Any players = EventPlayer())` → method | Gives back every button DisallowAllButtons took. |

</details>

### Physics and combat

<details>
<summary><code>physics/movement.ostw</code> (18): Movement: exact velocities, stopping, launching, knockback, pulls, drag and wind.</summary>

Methods use "in" parameters, so they add no variables: each argument is pasted straight in.  
That also means an argument is read again every time it's used, so pass a stored value  
(not RandomReal(...)) where the same value must be used twice, e.g. SetVelocity's velocity.

| | Name | Description |
|---|---|---|
|  | `SetVelocity(in Player player, in Vector velocity)` → method | Sets the player's velocity to exactly velocity, whatever they were doing. |
|  | `StopMomentum(in Player player = EventPlayer())` → method | Stops the player dead (all speed gone). |
|  | `StopHorizontalMomentum(in Player player = EventPlayer())` → method | Stops sideways movement but keeps falling/rising. |
|  | `StopFalling(in Player player = EventPlayer())` → method | Stops the player falling (keeps sideways movement). Does nothing while they're going up. |
|  | `AddVelocity(in Player player, in Vector direction, in Number speed)` → method | Adds speed in a direction on top of whatever they're doing. |
|  | `Launch(in Player player, in Vector direction, in Number speed)` → method | Launches the player in a direction at speed (cancels movement the other way first). |
|  | `LaunchUp(in Player player = EventPlayer(), in Number speed = 12)` → method | Launches the player straight up. |
|  | `KnockBack(in Player player, in Vector from, in Number speed = 10, in Number lift = 0.3)` → method | Knocks the player away from a spot (explosions, punches). lift tilts the push upward (0 = flat, 1 = 45 degrees). |
|  | `PullTowards(in Player player, in Vector point, in Number speed = 10)` → method | Pulls the player toward a spot (hooks, black holes). Call it repeatedly for a constant pull. |
|  | `Dash(in Player player = EventPlayer(), in Number speed = 15)` → method | Dashes the player forward the way they're looking (flat). |
|  | `DashInInputDirection(in Player player = EventPlayer(), in Number speed = 15)` → method | Dashes the player the way their movement keys point (or forward if they aren't pressing any). |
|  | `ApplyDrag(in Player player, in Number amount)` → method | Slows sideways movement by amount this step (rolling balls, ice). Never pushes backward. |
|  | `ApplyWind(in Player player, in Vector windPerSecond, in Number stepSeconds = 0.1)` → method | Pushes the player with wind: windPerSecond is the push per second, stepSeconds is how often you call it. |
|  | `TeleportFacing(in Player player, in Vector position, in Vector lookAt)` → method | Teleports the player and turns them to look at a spot. |
|  | `TeleportToWalkable(in Player player, in Vector position)` → method | Teleports the player to the closest spot near position they can stand on. |
|  | `FreezeMovement(in Player player, in Number seconds)` → method | Stops the player from moving for seconds (they can still look and shoot). |
|  | `LoftedVelocity(Vector direction, Number loftDegrees, Number speed)` → Vector | A launch velocity: the compass heading of direction, tilted loftDegrees up, at speed (golf clubs, catapults). |
|  | `JumpSpeedForHeight(Number height, Number gravity)` → Number | The upward speed needed to jump height meters with this gravity (meters per second squared). |

</details>

<details>
<summary><code>physics/collisions.ostw</code> (13): Collisions: bouncing off walls and balls hitting balls (pool, deflecting, volleyball, tennis).</summary>

Macros only. Feed the results into SetVelocity (physics/movement.ostw) or your own ball variables.

| | Name | Description |
|---|---|---|
|  | `BouncedVelocity(Vector velocity, Vector normal, Number bounciness = 1)` → Vector | A velocity bounced off a surface facing normal. bounciness 1 = perfect bounce, 0 = slide along the surface. |
|  | `BouncedVelocityWithFriction(Vector velocity, Vector normal, Number bounciness = 0.8, Number friction = 0.1)` → Vector | The same, also losing some sliding speed to friction (0 = none, 1 = stops sliding). |
|  | `WillHitSurface(Vector position, Vector velocity, Number stepSeconds = 0.016)` → Boolean | Something at position moving at velocity hits a wall within stepSeconds. |
|  | `SurfaceNormalAhead(Vector position, Vector velocity, Number stepSeconds = 0.016)` → Vector | The facing of the surface it would hit (pass to BouncedVelocity). |
|  | `AreBallsTouching(Vector positionA, Vector positionB, Number radiusA, Number radiusB)` → Boolean | Two balls are touching. |
|  | `AreApproaching(Vector positionA, Vector velocityA, Vector positionB, Vector velocityB)` → Boolean | They're moving toward each other (only bounce them then, or they stick together). |
|  | `VelocityAfterCollision(Vector positionA, Vector velocityA, Vector positionB, Vector velocityB, Number bounciness = 1)` → Vector | A's velocity after hitting B. For B's, swap the A and B arguments. bounciness 1 = perfect (pool), lower = softer. |
|  | `PushedApartPosition(Vector positionA, Vector positionB, Number radiusA, Number radiusB)` → Vector | Where A should move so two overlapping balls just touch (each moves half; swap the arguments for B). |
|  | `SideOfLine(Vector a, Vector b, Vector point)` → Number | Which side of the flat line a-b a point is on (positive one way, negative the other). |
|  | `HasCrossedLine(Vector previous, Vector current, Vector a, Vector b)` → Boolean | Something moving from previous to current crossed the flat line between a and b this step (goal lines, finish lines). |
|  | `HasDroppedBelow(Vector previous, Vector current, Number height)` → Boolean | It dropped below height this step. |
|  | `HasGoneThroughHoop(Vector previous, Vector current, Vector hoopCenter, Number radius)` → Boolean | It dropped down through a hoop (basketball): crossed the hoop's height within radius of its center. |
|  | `DeflectedVelocity(Vector velocity, Vector aimDirection, Number speedScale = 1)` → Vector | A deflected velocity: same speed, sent the way the deflector aims (deflect-back games). |

</details>

<details>
<summary><code>projectiles/ballistics.ostw</code> (11): Ballistics: leading moving targets, projectile drop, throw arcs.</summary>

Macros only. Bots use them to lead their shots (Hanzo, Torbjorn).  
gravity is in meters per second squared: pass the drop your projectile actually has.

| | Name | Description |
|---|---|---|
|  | `TravelTime(Number distance, Number speed)` → Number | Seconds for something at speed to cover distance. |
|  | `LeadAimPoint(Player target, Vector from, Number projectileSpeed)` → Vector | Where to aim so a projectile at projectileSpeed fired from 'from' meets a moving target's head. |
|  | `DropCompensation(Number distance, Number projectileSpeed, Number gravity)` → Number | How much higher to aim so a dropping projectile still lands on target. |
|  | `LeadAimPointWithDrop(Player target, Vector from, Number projectileSpeed, Number gravity)` → Vector | LeadAimPoint plus drop compensation: the full aim point for arcing, moving shots. |
|  | `ApexHeight(Number upwardSpeed, Number gravity)` → Number | The highest a throw/jump gets with this upward speed. |
|  | `ThrownPositionAt(Vector start, Vector velocity, Number gravity, Number seconds)` → Vector | Where a thrown thing is after seconds: started at start with velocity, pulled down by gravity. |
|  | `ThrownPositionWithWind(Vector start, Vector velocity, Number gravity, Vector wind, Number seconds)` → Vector | Where a shot is after seconds with wind pushing it (wind = sideways acceleration). |
|  | `LaunchSpeedForRange(Number range, Number gravity = 9.8, Number angleDegrees = 45)` → Number | The launch speed that lands range meters away (on flat ground) at angleDegrees. |
|  | `LowLaunchAngleForRange(Number range, Number speed, Number gravity = 9.8)` → Number | The low launch angle (degrees up) that lands range meters away at speed (0 if out of reach). |
|  | `HighLaunchAngleForRange(Number range, Number speed, Number gravity = 9.8)` → Number | The high (lobbed) launch angle for the same shot. |
|  | `FlightTime(Number speed, Number angleDegrees, Number gravity = 9.8)` → Number | Seconds in the air on flat ground at speed and angleDegrees. |

</details>

<details>
<summary><code>combat/combat.ostw</code> (7): Combat: damage falloff, vision cones and area effects (explosions, guards that spot you, stealth).</summary>

| | Name | Description |
|---|---|---|
|  | `FalloffDamage(Number distance, Number radius, Number maxDamage, Number minDamage = 0)` → Number | Damage that falls from maxDamage at the center to minDamage at the edge of radius, and 0 past it. |
|  | `IsInVisionCone(Player viewer, Player target, Number coneDegrees = 90, Number range = 30)` → Boolean | The viewer can see the target inside a cone (guards, cameras, stealth): within range, inside coneDegrees, nothing in the way. |
|  | `PlayersInBlast(Vector center, Number radius, Team team = Team.All)` → Player[] | Living players of team within radius of center that aren't behind walls. |
|  | `IsHitFromBehind(Player victim, Player attacker)` → Boolean | Hit from behind (backstabs): the attacker is behind the victim's facing. |
|  | `IsWorkshopEvent()` → Boolean | In a damage, healing or elimination rule: true when the workshop caused it (Damage(), Kill(), CreateProjectile()...) rather than a hero's ability. |
|  | `DealBlastDamage(in Vector center, in Number radius, in Number damage, in Player attacker = null, in Team team = Team.All)` → method | Damages everyone in the blast (not through walls) by the same amount, with an explosion effect. |
|  | `HealInRadius(in Vector center, in Number radius, in Number amount, in Team team = Team.All, in Player healer = null)` → method | Heals everyone of team in radius. |

</details>

<details>
<summary><code>combat/turrets.ostw</code> (6): Turrets: stationary guns that shoot the nearest enemy in sight (tower defense, base defense, traps).</summary>

Call StepTurret every shot interval from a loop rule.

| | Name | Description |
|---|---|---|
| ⚠ | `TurretTarget(Vector position, Team targetTeam, Number range = 25)` → Player | The closest living player of targetTeam within range that the turret can see, or null. |
| ⚠ | `TurretHasTarget(Vector position, Team targetTeam, Number range = 25)` → Boolean | The turret has someone to shoot. |
|  | `ShootFromTurret(in Vector position, in Player target, in Player owner = null, in Number damage = 15)` → method | Shoots a target: damage, a hit flash and a shot sound. |
|  | `StepTurret(in Vector position, in Team targetTeam, in Player owner = null, in Number range = 25, in Number damage = 15)` → method | One turret shot at the closest enemy in sight, if any. |
|  | `ShowTurret(in Vector position, in Color color = Color.Red)` → method | Draws the turret: an orb on a ring. |
|  | `ShowTurretSight(in Vector position, in Team targetTeam, in Number range = 25)` → method | A laser sight from the turret to whoever it's targeting. |

</details>

<details>
<summary><code>bullets/bullets.ostw</code> (14): Bullets: projectiles you simulate yourself, drawn with an effect and moved by a loop of yours: bouncing grenades, homing missiles, slow visible shots.</summary>

Keep each one's position, velocity and fire time  
in variables, then every stepSeconds: StepBullet(...) and check PlayerHitByBullet / WillBulletHitWall.  
(For simple straight shots, abilities/powers.ostw's FireProjectile uses Overwatch's own projectiles.)

| | Name | Description |
|---|---|---|
|  | `NextBulletPosition(Vector position, Vector velocity, Number stepSeconds = 0.05, Number gravity = 0)` → Vector | Where it will be after one step (gravity in m/s^2 pulls it down). |
|  | `NextBulletVelocity(Vector velocity, Number stepSeconds = 0.05, Number gravity = 0, Number drag = 0)` → Vector | Its velocity after one step (drag slows it, 0 = none). |
|  | `WillBulletHitWall(Vector position, Vector velocity, Number stepSeconds = 0.05)` → Boolean | It will hit a wall this step. |
|  | `BulletWallHitPoint(Vector position, Vector velocity, Number stepSeconds = 0.05)` → Vector | Where it hits the wall. |
|  | `PlayerHitByBullet(Vector position, Vector velocity, Player shooter, Number stepSeconds = 0.05)` → Player | The player it hits this step (exact hitboxes), or null. |
| ⚠ | `PlayerNearBullet(Vector position, Player shooter, Number radius = 1)` → Player | The closest player within radius of it (fat projectiles, explosions on contact), or null. |
|  | `HomingVelocity(Vector velocity, Vector position, Vector target, Number turn = 0.15)` → Vector | Its velocity turned a little toward target (homing missiles; turn 0 to 1 per step). |
|  | `IsBulletExpired(Number firedAt, Number lifetime = 3)` → Boolean | It's older than lifetime seconds. |
|  | `FireBullet(ref Vector position, ref Vector velocity, ref Number firedAt, in Player shooter, in Number speed = 40)` → method | Fires from the shooter's eyes the way they aim. |
|  | `StepBullet(ref Vector position, ref Vector velocity, in Number stepSeconds = 0.05, in Number gravity = 0, in Number drag = 0)` → method | Moves it one step. |
|  | `StepBouncingBullet(ref Vector position, ref Vector velocity, in Number stepSeconds = 0.05, in Number gravity = 15, in Number bounciness = 0.6)` → method | Moves it one step, bouncing off walls and floors (grenades). bounciness 1 = no speed lost. |
|  | `StepHomingBullet(ref Vector position, ref Vector velocity, in Vector target, in Number stepSeconds = 0.05, in Number turn = 0.15)` → method | Moves it one step while turning toward target (homing). |
|  | `ShowBullet(ref Any effectId, in Vector position, in Color color = Color.Orange, in Number size = 0.25)` → method | Draws it as a glowing orb that follows your position variable. effectId is a variable of yours. |
|  | `ExplodeBullet(in Any effectId, in Vector position, in Player shooter, in Number damage = 60, in Number radius = 4)` → method | Removes its orb and explodes, damaging everyone in radius. |

</details>

<details>
<summary><code>projectiles/custom.ostw</code> (50): Custom projectiles: projectiles the workshop moves itself, for what Overwatch's own projectiles can't do: homing missiles that pick a new target when theirs dies, boomerangs, sticky bombs, cluster bombs, piercing shots, mines, gravity wells, orbiting blades, bouncing grenades and healing orbs.</summary>

They live in a pool: one variable of yours with up  
to 64 slots. Draw the pool once with ShowProjectilePool (each slot shows a real projectile model that moves smoothly), and  
step it every 0.05 seconds with StepFlyingProjectiles and StepLandedProjectiles, each in a rule of its own (they're big,  
and Overwatch limits how much one rule can hold). Fire with the FireCustomProjectile... methods.  
&nbsp;&nbsp;&nbsp;&nbsp;pool = NewProjectilePool(16);  ShowProjectilePool(loop, pool, ProjectileType.PharahRocket);         (once)  
&nbsp;&nbsp;&nbsp;&nbsp;StepFlyingProjectiles(pool, loop, work);  Wait(0.05);  Loop();                                  (a rule of its own)  
&nbsp;&nbsp;&nbsp;&nbsp;StepLandedProjectiles(pool, loop, work);  Wait(0.05);  Loop();                                  (another rule)  
&nbsp;&nbsp;&nbsp;&nbsp;FireHomingProjectile(pool, EventPlayer());                                                      (when a player fires)  
Those are all variables of yours, and loop and work can be the same two for every Show... and Step... call in your  
mode, even across pools: none of them waits, so they never overlap. Use one pool per look (rockets in one, orbs in  
another). Each slot is a CustomProjectile (the struct below), or 0 when it's empty.

| | Name | Description |
|---|---|---|
| ⚠ | `NewProjectilePool(Number slots = 16)` → Any[] | A new pool with slots empty slots (up to 64). |
|  | `IsProjectileActive(Any[] pool, Number slot)` → Boolean | The slot is in use. |
| ⚠ | `FreeProjectileSlot(Any[] pool)` → Number | The first empty slot, or -1 when the pool is full. |
| ⚠ | `NumberOfActiveProjectiles(Any[] pool)` → Number | How many projectiles are flying (or waiting, like mines). |
|  | `ProjectilePosition(Any[] pool, Number slot)` → Vector | A projectile's position, velocity, owner and kind. |
|  | `ProjectileVelocity(Any[] pool, Number slot)` → Vector |  |
|  | `ProjectileOwner(Any[] pool, Number slot)` → Player |  |
|  | `ProjectileKind(Any[] pool, Number slot)` → Number |  |
|  | `ProjectileDrawPosition(Any[] pool, Number slot)` → Vector | Where to draw it right now: its last position moved on by its velocity since the last step, so it glides between steps. |
| ⚠ | `ProjectileWithField(Any[] slotData, Number field, Any value)` → Any[] | A slot with one field changed: field is CustomProjectile.KindField and so on. |
| ⚠ | `EnemiesNearSpot(Vector position, Player owner, Number radius)` → Player[] | The owner's living enemies whose bodies are within radius of a spot (everyone else in free-for-all). |
| ⚠ | `AlliesNearSpot(Vector position, Player owner, Number radius)` → Player[] | The owner's living teammates (not the owner) within radius of a spot. |
| ⚠ | `EnemiesAlongLine(Vector from, Vector to, Player owner, Number reach)` → Player[] | The owner's living enemies whose bodies are within reach of the line from one spot to another (what a fast projectile passed this step: checking only where it ended up lets it skip through players). |
| ⚠ | `AlliesAlongLine(Vector from, Vector to, Player owner, Number reach)` → Player[] | The same for the owner's teammates. |
| ⚠ | `NearestEnemyToSpot(Vector position, Player owner, Number range = 40)` → Player | The owner's enemy nearest a spot within range, or null. |
| ⚠ | `LockOnTargetOf(Player owner, Number maxDegrees = 25)` → Player | The enemy closest to the owner's crosshair within maxDegrees (a lock-on target), or null. |
|  | `FireCustomProjectile(ref Any[] pool, in Number kind, in Player owner, in Vector position, in Vector velocity, in Number amount = 40, in Number radius = 2, in Number lifetime = 4, in Any target = null, in Number extra = 0, in Number gravity = 0)` → method | Puts a projectile in the first empty slot (nothing happens when the pool is full). kind is a ProjectileKind... number; amount is damage (healing for healing orbs, per second for orbiters and gravity wells); radius is the blast radius (0 = only what it touches; an orbiter's orbit); extra depends on the kind (see the Fire methods below). |
|  | `FireStraightProjectile(ref Any[] pool, in Player owner, in Number speed = 30, in Number damage = 40, in Number radius = 2, in Number gravity = 0)` → method | A straight shot from the owner's eyes (give it gravity to make it arc). |
|  | `FireHomingProjectile(ref Any[] pool, in Player owner, in Number speed = 22, in Number damage = 50, in Number radius = 2, in Number turn = 0.12)` → method | A missile that locks onto the enemy nearest the crosshair and finds a new target if that one dies (turn: 0.05 lazy to 0.3 sharp). |
|  | `FireProjectileSwarm(ref Any[] pool, in Player owner, in Number count = 4, in Number speed = 18, in Number damage = 25, in Number turn = 0.15)` → method | A swarm of up to 4 homing missiles launched up and outward, each hunting the nearest enemy. |
|  | `FireBouncingProjectile(ref Any[] pool, in Player owner, in Number speed = 20, in Number damage = 60, in Number radius = 3, in Number bounces = 3)` → method | A grenade that bounces off walls bounces times, then goes off (or when it touches an enemy, or after 4 seconds). |
|  | `FireBoomerang(ref Any[] pool, in Player owner, in Number speed = 22, in Number damage = 40, in Number outSeconds = 0.8)` → method | A boomerang: flies out for outSeconds (or until it hits a wall), then comes back to the thrower, hurting each enemy it passes once. |
|  | `FireStickyBomb(ref Any[] pool, in Player owner, in Number speed = 28, in Number damage = 90, in Number radius = 3, in Number fuse = 1.5)` → method | A sticky bomb: sticks to the first wall or player it touches and goes off fuse seconds later. |
|  | `FireClusterBomb(ref Any[] pool, in Player owner, in Number speed = 24, in Number damage = 50, in Number radius = 3)` → method | A bomb that bursts into 4 bouncing bomblets where it lands. |
|  | `FirePiercingProjectile(ref Any[] pool, in Player owner, in Number speed = 40, in Number damage = 55)` → method | A fast shot that passes through enemies, hurting each one once, and stops at the first wall. |
|  | `ThrowMine(ref Any[] pool, in Player owner, in Number damage = 100, in Number radius = 3.5, in Number armedSeconds = 30)` → method | A mine thrown in an arc: it lands, waits up to armedSeconds, and goes off when an enemy steps near it. |
|  | `FireGravityWell(ref Any[] pool, in Player owner, in Number speed = 20, in Number damagePerSecond = 20, in Number radius = 6, in Number seconds = 3)` → method | A gravity well: where it lands (or hits someone) it drags enemies within radius toward its middle and hurts them (damagePerSecond) for seconds, then bursts. |
|  | `SpawnOrbitingProjectiles(ref Any[] pool, in Player owner, in Number count = 3, in Number damagePerSecond = 60, in Number radius = 2, in Number seconds = 8)` → method | Up to 4 blades that circle the owner at radius for seconds, hurting enemies they touch (damagePerSecond). |
|  | `FireHealingProjectile(ref Any[] pool, in Player owner, in Number speed = 22, in Number healing = 60, in Number radius = 3)` → method | A healing orb: heals the first teammate it touches, and every teammate within radius where it lands. |
|  | `LobProjectile(ref Any[] pool, in Player owner, in Vector spot, in Number damage = 70, in Number radius = 4)` → method | A shell lobbed at 45 degrees to land on a spot (a mortar; aim it at a spot such as where the owner looks). |
|  | `BurstProjectile(ref Any[] pool, in Number slot, ref Any work)` → method | Sets off the projectile in slot: a blast that hurts the owner's enemies within its radius (healing orbs heal teammates instead), then frees the slot. Cluster bombs throw 4 bouncing bomblets. work is a variable of yours. |
|  | `StepFlyingProjectiles(ref Any[] pool, ref Number counter, ref Any work, in Number stepSeconds = 0.05)` → method | Moves the projectiles that are flying by one step of stepSeconds: gravity, homing and boomerangs coming back, then what they hit (walls make bouncers bounce, sticky bombs stick and mines land; players get hit, stuck to or healed). Call it every stepSeconds from a rule or subroutine of its own; counter and work are variables of yours (the same ones as for your other Show... and Step... calls is fine: these methods never wait). |
|  | `StepLandedProjectiles(ref Any[] pool, ref Number counter, ref Any work, in Number stepSeconds = 0.05)` → method | Sets off projectiles whose time is up (or that hit something), fades out the rest, and runs orbiters and landed bombs: sticky bombs ride whoever they stuck to, mines wait for an enemy, gravity wells pull. Call it every stepSeconds from a rule or subroutine of its own; counter and work are variables of yours (the same ones StepFlyingProjectiles uses is fine). |
|  | `ShowProjectilePool(ref Number counter, in Any[] pool, ProjectileType type = ProjectileType.PharahRocket, in Number size = 0)` → method | Draws the pool once: one projectile model per slot that follows it smoothly, shown while the slot is in use. counter is a loop variable of yours; pass the pool as a variable so the models follow it. |
|  | `ShowProjectilePoolAsOrbs(ref Number counter, in Any[] pool, in Number size = 0.3)` → method | Draws the pool as glowing orbs colored by kind instead (a gravity well grows to show its pull). |
|  | `DetonateAllProjectiles(ref Any[] pool)` → method | Sets off every projectile in the pool at once (a detonator). |
|  | `DetonateOwnedProjectiles(ref Any[] pool, in Player owner)` → method | Sets off the owner's sticky bombs and mines (a detonator button). |
|  | `RemoveProjectile(ref Any[] pool, in Number slot)` → method | Removes one projectile without a blast. |
|  | `RemoveAllProjectiles(ref Any[] pool)` → method | Empties the pool without blasts. |

Constants: `ProjectileKindStraight` = 0, `ProjectileKindHoming` = 1, `ProjectileKindBouncing` = 2, `ProjectileKindBoomerang` = 3, `ProjectileKindSticky` = 4, `ProjectileKindCluster` = 5, `ProjectileKindPiercing` = 6, `ProjectileKindMine` = 7, `ProjectileKindGravityWell` = 8, `ProjectileKindOrbiter` = 9, `ProjectileKindHealing` = 10

</details>

<details>
<summary><code>projectiles/bmpw.ostw</code> (22): Arc projectiles: BMPW, Blockerman's Projectile Workshop (github.com/Blockerman101/blockermans-projectile-workshop, workshop.codes/projectile-workshop), rewritten as library functions with no rules or variables of their own.</summary>

Each projectile flies a fixed arc from its start, velocity and gravity, so nothing has to move it: its drawing follows  
the arc by itself, every frame. Checking what it hits is the only work. StepArcProjectiles looks ahead along each arc  
for walls half a second at a time, and casts a ray for players only when a target is close, so many projectiles stay  
cheap. When one ends, its slot keeps the player and the spot it hit.  
The projectiles live in a pool: one variable of yours with a slot per projectile.  
&nbsp;&nbsp;&nbsp;&nbsp;shots = NewArcProjectilePool(16);                                                    (once)  
&nbsp;&nbsp;&nbsp;&nbsp;ShowArcProjectilePoolAsEffect(loop, shots, Effect.Sphere, Color.Red);                (once)  
&nbsp;&nbsp;&nbsp;&nbsp;StepArcProjectiles(shots, loop, work);  Wait(0.08);  Loop();                         (a rule of its own)  
&nbsp;&nbsp;&nbsp;&nbsp;FireArcProjectile(shots, EventPlayer(), 40);                                         (when a player fires)  
then, in a rule with the condition FirstEndedArcProjectile(shots) >= 0, handle that slot (PlayerHitByArcProjectile,  
ArcProjectileHitPosition) and RemoveArcProjectile it. Those are all variables of yours, and loop and work can be the  
same two for every Show... and Step... call in your mode, even across pools: none of them waits, so they never  
overlap. A projectile's look is a number  
(0 by default) and each Show... call draws one look, so one pool can hold models, effects and text.  
Each slot is an ArcProjectile (the struct below), or 0 when it's empty.

| | Name | Description |
|---|---|---|
|  | `ArcPosition(Vector start, Vector velocity, Vector gravity, Number seconds)` → Vector | Where something is seconds after it left start with velocity, pulled by gravity (a vector, so it can pull any way). |
| ⚠ | `NewArcProjectilePool(Number slots = 16)` → Any[] | A new pool with slots empty slots. |
| ⚠ | `FreeArcProjectileSlot(Any[] pool)` → Number | The slot a new projectile gets: an empty one, or one whose projectile ended over a second ago. -1 when the pool is full. Read it just before firing to know which slot is yours. |
| ⚠ | `NumberOfFlyingArcProjectiles(Any[] pool)` → Number | How many projectiles are flying. |
|  | `IsArcProjectileFlying(Any[] pool, Number slot)` → Boolean | The projectile in slot is flying. |
|  | `HasArcProjectileEnded(Any[] pool, Number slot)` → Boolean | The projectile in slot has ended: it hit a player or a wall, its life ran out, or EndArcProjectile ended it. |
| ⚠ | `FirstEndedArcProjectile(Any[] pool)` → Number | The first slot whose projectile has ended and waits to be handled, or -1. |
|  | `ArcProjectilePositionAt(Any[] pool, Number slot, Number time)` → Vector | Where the projectile in slot is (or was, or will be) at time, a TotalTimeElapsed() moment: TotalTimeElapsed() + 0.5 is half a second from now. It follows the arc through walls, so it's for projectiles that are flying. |
|  | `PositionOfArcProjectile(Any[] pool, Number slot)` → Vector | Where the projectile in slot is now (where it ended, once it has). |
|  | `VelocityOfArcProjectile(Any[] pool, Number slot)` → Vector | Its velocity now: gravity bends it over time. |
|  | `PlayerHitByArcProjectile(Any[] pool, Number slot)` → Player | The player it hit, or null (it hit a wall, its life ran out or it was ended). |
|  | `ArcProjectileHitPosition(Any[] pool, Number slot)` → Vector | Where it ended: the spot where it hit a player or a wall, or where its life ran out. |
|  | `ShooterOfArcProjectile(Any[] pool, Number slot)` → Player | Who fired it. |
|  | `LaunchArcProjectile(ref Any[] pool, in Vector start, in Vector velocity, in Any targets, in Player shooter = null, in Number look = 0, in Vector gravity = Down() * 5, in Number radius = 0, in Number lifetime = 3)` → method | Puts a projectile in the first free slot (nothing happens when the pool is full): it flies from start with velocity, pulled by gravity, and can hit the players in targets. radius is for hits (0 = a thin ray); look picks the Show... call that draws it. |
|  | `FireArcProjectile(ref Any[] pool, in Player shooter, in Number speed = 20, in Number look = 0, in Vector gravity = Down() * 5, in Number radius = 0, in Number lifetime = 3)` → method | Fires a projectile from the shooter's eyes the way they face, at speed, able to hit their enemies. Big ones start a little out from the shooter. |
|  | `EndArcProjectile(ref Any[] pool, in Number slot)` → method | Ends the flying projectile in slot where it is now, with no player hit. |
|  | `RemoveArcProjectile(ref Any[] pool, in Number slot)` → method | Empties slot, once you've handled its ended projectile. |
|  | `StepArcProjectiles(ref Any[] pool, ref Number counter, ref Any work, in Number stepSeconds = 0.08)` → method | Checks the flying projectiles for what they hit, the way BMPW does. Walls: it looks ahead along each arc half a second at a time (big projectiles, radius 1 or more, also along three rays at their edge), and when a small one gets to a wall it saw, it looks again, since shields and barriers move. Players: when the nearest target is close, it casts a ray along the arc from a step ago to a step ahead, moved across its path toward that target's body by up to the projectile's radius. A hit ends the projectile (its drawing still flies on to the player). The rays are straight lines between points of the arc, so a steeply falling shot can land a little short of where its arc meets the floor. Call it every stepSeconds from a rule of its own; counter and work are variables of yours. |
|  | `StartArcProjectileClock(ref Number clock)` → method | A clock of yours for the drawings: it counts seconds like TotalTimeElapsed() but runs smoothly on players' screens (it's chased), so the projectiles fly smoothly every frame. Start it once; starting it again lines it back up. |
|  | `ShowArcProjectilePool(ref Number counter, in Any[] pool, ProjectileType model = ProjectileType.PharahRocket, in Number size = 0, in Number look = 0, in Number clock = TotalTimeElapsed(), in Any visibleTo = AllPlayers(Team.All), in Any friendlyTo = null)` → method | Draws the pool once: a projectile model per slot that flies its arc smoothly, shown while a projectile of this look is in the slot. size is the model's oversize. counter is a loop variable of yours; pass the pool (and the clock from StartArcProjectileClock, for the smoothest flight) as variables so the models follow them. |
|  | `ShowArcProjectilePoolAsEffect(ref Number counter, in Any[] pool, Effect effect = Effect.Sphere, in Color color = Color.Red, in Number size = 0.5, in Number look = 0, in Number clock = TotalTimeElapsed(), in Any visibleTo = AllPlayers(Team.All))` → method | Draws the pool's projectiles of this look as effects (spheres, orbs, rings...) of radius size instead. |
|  | `ShowArcProjectilePoolAsText(ref Number counter, in Any[] pool, in String text, in Color color = Color.White, in Number size = 2, in Number look = 0, in Number clock = TotalTimeElapsed(), in Any visibleTo = AllPlayers(Team.All))` → method | Draws the pool's projectiles of this look as flying text of scale size. |

</details>

<details>
<summary><code>weapons/weapons.ostw</code> (46): Weapons: ready-made guns, launchers and beams.</summary>

The projectile weapons use Overwatch's own projectiles (smooth,  
real hit detection, hero models); the beam and melee weapons use ray casts and hit at once. Call one when a player  
fires: on Primary Fire for single shots, or every 0.1 seconds while it's held for automatic weapons. Damage goes to  
the shooter's enemies (everyone else in free-for-all). TakeOverPrimaryFire stops a hero's own gun firing, so  
a custom weapon can replace it. For projectiles that home in on new targets, stick, split, pierce or orbit, see  
projectiles/custom.ostw.

| | Name | Description |
|---|---|---|
|  | `SpreadDirection(Player shooter, Number degrees)` → Vector | A random direction within degrees of where the shooter aims (spread for shotguns and miniguns). |
|  | `SpreadPatternDirection(Player shooter, Number degrees, Number angle)` → Vector | The shooter's aim pushed exactly degrees off center at angle around the crosshair (0 = right, going counterclockwise): fixed spread patterns like shotgun rings and crosses, where SpreadDirection is random. |
|  | `FanDirection(Player shooter, Number index, Number count, Number fanDegrees)` → Vector | Direction number index of count, fanned out evenly across fanDegrees around where the shooter aims (side to side). |
| ⚠ | `EnemyNearestCrosshair(Player shooter, Number maxDegrees = 25)` → Player | The enemy closest to the shooter's crosshair within maxDegrees (lock-on and seeking weapons), or null. |
|  | `ShooterAimPoint(Player shooter, Number range = 100)` → Vector | Where the shooter's aim meets a wall or a player, up to range meters. |
|  | `ShooterAimedPlayer(Player shooter, Number range = 100)` → Player | The player under the shooter's crosshair within range, or null. |
|  | `CanFireWeapon(Number lastShotTime, Number shotsPerSecond)` → Boolean | Enough time has passed since lastShotTime to fire again at shotsPerSecond. |
|  | `UseAmmo(ref Number ammo, ref Number lastShotTime)` → method | Uses one round: ammo goes down by one and lastShotTime becomes now (both variables of yours). |
|  | `ReloadWeapon(ref Number ammo, in Player player, in Number clipSize, in Number seconds = 1.5)` → method | Reloads after seconds: tells the player, waits, then fills ammo back to clipSize. Waits. |
|  | `TakeOverPrimaryFire(in Player player)` → method | Stops the hero's own gun from firing (Is Button Held still sees Primary Fire, so a custom weapon can use it). |
|  | `GiveBackPrimaryFire(in Player player)` → method | Gives the hero's own gun back. |
|  | `ApplyRecoil(in Player shooter, in Number degrees = 1.5)` → method | Kicks the shooter's view up by degrees (recoil). |
|  | `PlayMuzzleFlash(in Player shooter, in Color color = Color.Yellow)` → method | A flash at the muzzle, for everyone but the shooter (in front of the shooter's own camera it would cover their screen). |
|  | `FireBlaster(in Player shooter, in Number damage = 25, in Number speed = 40)` → method | One quick shot. |
|  | `FireShotgun(in Player shooter, in Number pellets = 8, in Number damagePerPellet = 9, in Number spreadDegrees = 7, in Number speed = 45)` → method | A spray of pellets in a cone (up to 12 pellets). |
|  | `FireBurst(in Player shooter, in Number shots = 3, in Number damage = 22, in Number delaySeconds = 0.07, in Number speed = 50)` → method | A burst of shots in a row (up to 5). Waits between shots. |
|  | `FireMinigun(in Player shooter, in Number damage = 8, in Number spreadDegrees = 3, in Number speed = 50)` → method | One shot of a minigun: a little spread each shot. Call it every 0.05 to 0.1 seconds while Primary Fire is held. |
|  | `FireSniper(in Player shooter, in Number damage = 110, in Number speed = 90)` → method | A fast, hard-hitting shot (icicle) for long range. |
|  | `FireRicochet(in Player shooter, in Number damage = 35, in Number bounces = 4, in Number speed = 35)` → method | A throwing star that bounces off walls up to bounces times. |
|  | `FireFan(in Player shooter, in Number count = 5, in Number damage = 25, in Number fanDegrees = 30, in Number speed = 35)` → method | Shots fanned out side to side (up to 9), like a throwing-star fan. |
|  | `FirePlasmaOrb(in Player shooter, in Number damage = 60, in Number radius = 2.5, in Number speed = 14, in Number size = 0.5)` → method | A slow, big glowing orb (size makes its hit area bigger). |
|  | `FireKnockbackCannon(in Player shooter, in Number damage = 15, in Number knockback = 20, in Number speed = 30)` → method | A shot that blasts whoever it hits away (knockback in meters per second). |
|  | `FireRocketLauncher(in Player shooter, in Number damage = 90, in Number radius = 3, in Number speed = 30, in Number knockback = 8)` → method | A rocket that explodes, knocking enemies back. |
|  | `FireRocketBarrage(in Player shooter, in Number rockets = 6, in Number damage = 35, in Number radius = 2, in Number delaySeconds = 0.12, in Number spreadDegrees = 6)` → method | A volley of rockets with a little spread (up to 8). Waits between rockets. |
|  | `FireGrenadeLauncher(in Player shooter, in Number damage = 70, in Number radius = 3, in Number speed = 22, in Number bounces = 2)` → method | A grenade that arcs and bounces off walls up to bounces times before it explodes. |
|  | `FireMortar(in Player shooter, in Vector spot, in Number damage = 80, in Number radius = 4)` → method | A shell lobbed high at 45 degrees to land on a spot (artillery). Aim it with a spot, for example ShooterAimPoint(shooter). |
|  | `FireVortex(in Player shooter, in Number damage = 50, in Number radius = 4, in Number speed = 16)` → method | A heavy orb that falls in an arc and bursts where it lands. |
|  | `FireGraviton(in Player shooter, in Number damage = 40, in Number radius = 5, in Number speed = 25)` → method | A graviton orb that implodes on impact. |
|  | `FireFlameWave(in Player shooter, in Number damage = 90, in Number speed = 25)` → method | A wave of fire that flies straight and explodes (fire strike). |
|  | `FireHomingMissile(in Player shooter, in Player target, in Number damage = 60, in Number radius = 2, in Number speed = 18, in Number homing = 0.6)` → method | A rocket that homes in on target (homing 0 to 1: how hard it turns). |
|  | `FireSeeker(in Player shooter, in Number damage = 60, in Number radius = 2, in Number speed = 20, in Number homing = 0.7, in Number maxDegrees = 25)` → method | A rocket that locks onto the enemy nearest the crosshair (within maxDegrees); flies straight when there's nobody. |
|  | `FireMissileSwarm(in Player shooter, in Player target, in Number missiles = 6, in Number damage = 25, in Number radius = 1.5, in Number delaySeconds = 0.08)` → method | A swarm of homing missiles (up to 8) launched up and outward, curving in on target. Waits between missiles. |
|  | `FireHealingLauncher(in Player shooter, in Number healing = 60, in Number radius = 3, in Number speed = 25)` → method | A grenade that heals allies where it bursts. |
|  | `FireHealingSeeker(in Player shooter, in Player ally, in Number healing = 40, in Number speed = 20)` → method | A healing orb that homes in on ally. |
|  | `FireNova(in Player owner, in Vector center, in Number count = 12, in Number damage = 20, in Number speed = 15)` → method | count shots in a flat ring around center, all at once (up to 16). |
|  | `FireSpiral(in Player owner, in Vector center, in Number arms = 4, in Number damage = 15, in Number speed = 12, in Number degreesPerSecond = 90)` → method | One turn of a spinning spiral: arms shots (up to 6) at angles that turn degreesPerSecond as time passes. Call it every 0.1 to 0.2 seconds for a bullet-hell spiral. |
|  | `CallAirstrike(in Player owner, in Vector spot, in Number shells = 8, in Number damage = 40, in Number radius = 3, in Number spread = 5, in Number height = 18)` → method | Shells falling from height onto random spots within spread of a spot (an airstrike; up to 10). Waits a little between shells. |
|  | `CallMeteor(in Player owner, in Vector spot, in Number damage = 150, in Number radius = 6, in Number height = 25)` → method | One huge orb dropped from height straight onto a spot (a meteor). |
|  | `FireHitscan(in Player shooter, in Number damage = 30, in Number range = 100)` → method | An instant shot at whoever is under the crosshair (hitscan), with a spark where it lands. |
|  | `FireRailgun(ref Any beamId, in Player shooter, in Number damage = 120, in Number range = 60, in Number width = 0.7)` → method | A piercing shot that hits every enemy within width of the aim line up to the first wall, with a beam that fades. beamId is a variable of yours. Waits 0.25 seconds (for the beam). |
|  | `FireLaser(ref Any beamId, in Player shooter, in Number damagePerSecond = 150, in Number range = 30, in Number stepSeconds = 0.1)` → method | A continuous laser: damages whoever it touches by damagePerSecond. Call it every stepSeconds while the trigger is held, and StopLaser when it's let go. beamId is a variable of yours (start it at 0). |
|  | `StopLaser(ref Any beamId)` → method | Turns the laser off. |
|  | `FireFlamethrower(in Player shooter, in Number damagePerSecond = 120, in Number range = 7, in Number coneDegrees = 25, in Number stepSeconds = 0.1)` → method | A flamethrower: burns enemies in a cone in front (coneDegrees wide each side) up to range. Call it every stepSeconds while held. |
|  | `FireChainLightning(ref Any[] chain, ref Any[] beams, in Player shooter, in Number damage = 40, in Number jumps = 3, in Number jumpRange = 8)` → method | Lightning that hits the enemy under the crosshair, then jumps to the nearest enemy it hasn't hit, up to jumps times (up to 4), each within jumpRange. chain and beams are variables of yours. Waits 0.3 seconds (for the beams). |
|  | `SwingMelee(in Player shooter, in Number damage = 60, in Number reach = 3, in Number coneDegrees = 70, in Number knockback = 6)` → method | A melee swing: hits every enemy in front within reach (coneDegrees each side) and knocks them the way the swing faces. |
|  | `FireShockwave(in Player shooter, in Number damage = 40, in Number radius = 7, in Number launch = 12)` → method | A ground slam: damages enemies within radius and launches them into the air. |

</details>

### Game flow

<details>
<summary><code>game/match.ostw</code> (14): Match: skip the setup phases, turn off Overwatch's own scoring and winning, run the clock, end the match.</summary>

Most custom modes start with: DisableBuiltInGameMode(); and a rule with condition IsMatchSettingUp() that runs SkipSetup().

| | Name | Description |
|---|---|---|
|  | `IsMatchSettingUp()` → Boolean | The match is still in hero assembly or the setup countdown. |
|  | `IsMatchPlaying()` → Boolean | The match is actually being played. |
|  | `MatchTimeText()` → String | The match timer as "4:59". |
|  | `SkipSetup()` → method | Skips hero assembly and the setup countdown so the game starts right away. |
|  | `DisableBuiltInGameMode(in Boolean keepMusic = false)` → method | Turns off Overwatch's own win conditions, scoring, announcer and (unless keepMusic) music, for modes that run their own. |
|  | `SetMatchMinutes(in Number minutes)` → method | Sets the match clock to minutes. |
|  | `PauseMatchClock()` → method | Stops the match clock. |
|  | `ResumeMatchClock()` → method | Restarts the match clock. |
|  | `EndMatchWithWinner(in Player player)` → method | Ends the match with a winning player (free-for-all). |
|  | `EndMatchWithWinningTeam(in Team team)` → method | Ends the match with a winning team. |
|  | `EndMatchInDraw()` → method | Ends the match as a draw. |
|  | `EndMatchByTeamScore()` → method | Ends the match: the team with the higher score wins, a tie is a draw. |
|  | `EndMatchByPlayerScore()` → method | Ends the match: the top scoring player wins. |
|  | `EndMatchInSlowMotion(in Player winner, in Number seconds = 2, in Number speedPercent = 25)` → method | A dramatic finish: slow motion and a big message for seconds, then the player wins. Waits. |

</details>

<details>
<summary><code>game/rounds.ostw</code> (16): Rounds: round timers, round numbers, elimination winners and breaks between rounds.</summary>

Keep a round number and the round's start time (TotalTimeElapsed()) in variables of your own.

| | Name | Description |
|---|---|---|
|  | `RoundTimeLeft(Number roundStart, Number roundLength)` → Number | Seconds left in a round that started at roundStart and lasts roundLength seconds. |
|  | `IsRoundOver(Number roundStart, Number roundLength)` → Boolean | The round's time is up. |
|  | `RoundProgress(Number roundStart, Number roundLength)` → Number | How far through the round we are, 0 to 1. |
|  | `RoundTimeText(Number roundStart, Number roundLength)` → String | "1:30" left in the round. |
|  | `RoundNumberText(Number round, Number totalRounds = 0)` → String | "Round 3" or "Round 3/5". |
|  | `IsLastRound(Number round, Number totalRounds)` → Boolean | This is the last round. |
|  | `IsTeamEliminated(Team team)` → Boolean | Every player of team is dead (and the team isn't empty). |
|  | `HasEliminationWinner()` → Boolean | One team has been wiped out. |
|  | `EliminationWinner()` → Team | The team still standing (Team.All while both are alive, or both died together). |
|  | `IsOneLeftStanding()` → Boolean | Free-for-all: one player (or nobody) is left alive. |
|  | `LastPlayerStanding()` → Player | Free-for-all: the last player alive. |
|  | `StartNextRound(ref Number round, ref Number roundStart, in Number totalRounds = 0)` → method | Starts the next round: counts round up, stamps roundStart, brings everyone back and shows "Round N". |
|  | `PauseBetweenRounds(in Number seconds = 5, in String text = "Next round starting")` → method | A break between rounds: everyone is frozen with a message for seconds (stops hero-swap bugs mid-round). Waits. |
|  | `AwardRoundToTeam(in Team team)` → method | Gives the round to a team: a point and a big message. |
|  | `AwardRoundToPlayer(in Player player)` → method | Gives the round to a player: a point and a big message. |
|  | `RespawnEveryone()` → method | Sends everyone back to their spawn rooms at full health. |

</details>

<details>
<summary><code>game/scores.ostw</code> (15): Scores: leaders, ranks, ties, score-to-win checks and score text, for players and teams.</summary>

| | Name | Description |
|---|---|---|
| ⚠ | `ScoreRanking(Player[] players = AllPlayers(Team.All))` → Player[] | Players sorted from the highest score to the lowest. |
| ⚠ | `LeadingPlayer(Player[] players = AllPlayers(Team.All))` → Player | The player with the highest score. |
| ⚠ | `HighestScore(Player[] players = AllPlayers(Team.All))` → Number | The highest score. |
| ⚠ | `ScoreRankOf(Player player, Player[] players = AllPlayers(Team.All))` → Number | The player's place: 1 = first (players tied share a place). |
| ⚠ | `ScoreRankText(Player player, Player[] players = AllPlayers(Team.All))` → String | "1st", "2nd"... for the player. |
| ⚠ | `IsTiedForFirst(Player[] players = AllPlayers(Team.All))` → Boolean | Two or more players share the top score. |
| ⚠ | `HasAnyoneReachedScore(Number target, Player[] players = AllPlayers(Team.All))` → Boolean | Someone has reached target points. |
|  | `ScoreLine(Player player)` → String | "Name  12". |
|  | `LeadingTeam()` → Team | The team ahead (Team.All when tied). |
|  | `HasTeamReachedScore(Number target)` → Boolean | A team has reached target points. |
|  | `TeamScoreGap()` → Number | How many points apart the teams are. |
|  | `TeamScoresText()` → String | "3 - 2". |
|  | `AddScore(in Player player, in Number points = 1)` → method | Adds points to a player and shows "+1" to them. |
|  | `AddTeamScore(in Team team, in Number points = 1)` → method | Adds points to a team. |
|  | `ResetAllScores()` → method | Sets every player and both teams back to 0. |

</details>

<details>
<summary><code>game/teams.ostw</code> (11): Teams: sizes, balance, wipes and names.</summary>

(Use OppositeTeamOf for the other team.)

| | Name | Description |
|---|---|---|
|  | `AliveCountOf(Team team)` → Number | Living players on team. |
|  | `BiggerTeam()` → Team | The bigger team (Team 1 when equal). |
|  | `SmallerTeam()` → Team | The smaller team (Team 1 when equal): where a new player should go. |
|  | `TeamSizeGap()` → Number | How many more players one team has. |
|  | `AreTeamsUneven(Number maxGap = 1)` → Boolean | The teams differ by more than maxGap players. |
| ⚠ | `PlayerToBalance()` → Player | A random human on the bigger team (who to move when balancing). |
|  | `TeamName(Team team)` → String | "Team 1", "Team 2" or "Everyone". |
|  | `TeamHasHero(Team team, Hero hero)` → Boolean | Someone on team is playing hero. |
|  | `IsTeamWiped(Team team)` → Boolean | Every player of team is dead (and the team isn't empty). |
|  | `SwapTeam(in Player player)` → method | Moves a player to the other team. |
|  | `BalanceTeams(in Number maxGap = 1)` → method | Moves one player from the bigger team to the smaller one when they differ by more than maxGap. |

</details>

<details>
<summary><code>game/lobby.ostw</code> (10): Lobby: humans vs bots, enough players to start, ready-up checks.</summary>

Ready-up: give players a player variable (playervar define ready;) and check  
DoAllPlayersMeet(AllHumans(), ArrayElement().ready).

| | Name | Description |
|---|---|---|
| ⚠ | `AllHumans()` → Player[] | Every human (not dummy bot) in the lobby. |
| ⚠ | `NumberOfHumans()` → Number | How many humans are in the lobby. |
| ⚠ | `HasEnoughPlayers(Number minimum = 2)` → Boolean | At least minimum humans are here. |
| ⚠ | `CountPlayersWhere(Player[] players, Boolean condition)` → Number | How many players meet condition (use ArrayElement() in it: CountPlayersWhere(AllHumans(), ArrayElement().ready)). |
| ⚠ | `DoAllPlayersMeet(Player[] players, Boolean condition)` → Boolean | Every player meets condition. |
|  | `ReadyText(Number ready, Number total)` → String | "Ready: 3/5". |
| ⚠ | `WaitingForPlayersText(Number minimum = 2)` → String | "Waiting for players (1/2)". |
|  | `IsHost(Player player = EventPlayer())` → Boolean | The player is the lobby host. |
|  | `WelcomePlayer(in Player player, in String modeName, in String tip)` → method | Greets a joining player: the mode's name big, a tip small. |
|  | `RemoveAllBots()` → method | Removes every dummy bot. |

</details>

<details>
<summary><code>game/spawn.ostw</code> (7): Spawning: where to (re)spawn, spawn protection and respawn times.</summary>

| | Name | Description |
|---|---|---|
|  | `RandomSpawnPoint(Team team = Team.All)` → Vector | A random spawn point of team's spawn rooms. |
| ⚠ | `SafestSpawnPoint(Team team, Team enemyTeam)` → Vector | The spawn point of team farthest from enemyTeam's nearest living player. |
|  | `SpawnSpotOnCircle(Vector center, Number radius, Player player = EventPlayer())` → Vector | A spot on a circle around center, different for each player slot (lining players up around an arena). |
|  | `RespawnAt(in Player player, in Vector position, in Vector lookAt)` → method | Brings the player back (if dead) at a spot, facing lookAt. |
|  | `RespawnAfter(in Player player, in Number seconds, in Vector position)` → method | Waits seconds, then brings the player back at a spot. Waits. |
|  | `GiveSpawnProtection(in Player player, in Number seconds = 2)` → method | Makes the player unkillable for a moment after spawning, with a glow while it lasts. Waits. |
|  | `SetRespawnTime(in Player player, in Number seconds)` → method | Sets how long the player waits to respawn. |

</details>

<details>
<summary><code>game/waves.ostw</code> (11): Waves: enemy counts and scaling for wave survival, tower defense and zombie modes.</summary>

Wave numbers start at 1.

| | Name | Description |
|---|---|---|
|  | `WaveEnemyCount(Number wave, Number base = 4, Number perWave = 2, Number max = 23)` → Number | Enemies in a wave: base, plus perWave more each wave, at most max (the lobby fits 23 dummy bots). |
|  | `WaveHealthScale(Number wave, Number growthPercent = 10)` → Number | A health multiplier that grows growthPercent per wave (1 = normal). |
|  | `WaveDamageScale(Number wave, Number growthPercent = 5)` → Number | A damage multiplier that grows growthPercent per wave. |
|  | `WaveSpawnDelay(Number wave, Number first = 2, Number minimum = 0.3, Number shrinkPerWave = 0.1)` → Number | Seconds between spawns, shrinking each wave down to a minimum. |
|  | `IsBossWave(Number wave, Number every = 5)` → Boolean | Every few waves is a boss wave. |
|  | `WaveText(Number wave, Number totalWaves = 0)` → String | "Wave 4" or "Wave 4/10". |
|  | `RandomWaveHero(Hero[] heroes, Number wave, Number wavesPerUnlock = 2)` → Hero | A hero for the wave: later waves unlock more of the list (order it easy to hard). |
|  | `WaveSpawnSpot(Vector[] spots, Number index)` → Vector | The spawn spot for enemy number index, cycling through the spots. |
|  | `IsWaveCleared(Team enemyTeam = Team.Team2)` → Boolean | No enemies of enemyTeam are left alive. |
|  | `SpawnWave(ref Number counter, in Number wave, in Hero[] heroes, in Team team, in Vector[] spots, in Number count, in Number delay = 0.2)` → method | Spawns count dummy bots for a wave (heroes picked for the wave), spread over spots. counter is a variable of yours. Waits. |
|  | `ScaleWaveBots(in Any bots, in Number wave, in Number healthGrowthPercent = 10, in Number damageGrowthPercent = 5)` → method | Scales a wave's bots: more health and damage each wave. |

</details>

<details>
<summary><code>game/objectives.ostw</code> (9): Objectives: capture points, generators, anything filled by standing on it.</summary>

Keep each objective's progress (0 to 100) in a variable of yours.

| | Name | Description |
|---|---|---|
| ⚠ | `PlayersOnPoint(Vector center, Number radius, Team team = Team.All)` → Player[] | Living players of team standing within radius of center. |
| ⚠ | `NumberOnPoint(Vector center, Number radius, Team team = Team.All)` → Number | How many of team are on the point. |
| ⚠ | `IsPointContested(Vector center, Number radius)` → Boolean | Both teams are on the point. |
| ⚠ | `TeamOnPoint(Vector center, Number radius)` → Team | The only team on the point (Team.All if nobody or both). |
|  | `ProgressAfterCaptureStep(Number progress, Number playersOnPoint, Number secondsToCapture, Number stepSeconds = 0.1, Number maxSpeedUp = 3)` → Number | Progress after one step: secondsToCapture with one player, faster with more (up to maxSpeedUp players). |
|  | `ProgressAfterDrainStep(Number progress, Number secondsToEmpty, Number stepSeconds = 0.1)` → Number | Progress after draining for one step. |
|  | `ProgressText(Number progress)` → String | "64%". |
|  | `CaptureStep(ref Number progress, in Vector center, in Number radius, in Team capturingTeam, in Number secondsToCapture = 20, in Number stepSeconds = 0.1)` → method | One step of capturing (call it every stepSeconds): fills while capturingTeam stands on the point alone, drains while nobody does. |
|  | `ShowObjective(in Vector center, in Number radius, in Number progress, in String name = "Capture the point", in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | Shows a point: a ring, an icon over it and a progress bar at the top of the screen. |

</details>

<details>
<summary><code>items/inventory.ostw</code> (18): Inventory: items kept in an array variable of yours (item ids: numbers, heroes, strings...), stacks (two arrays: ids and counts), and items lying in the world to pick up.</summary>

| | Name | Description |
|---|---|---|
|  | `InventoryHas(Any[] items, Any item)` → Boolean | The inventory holds item. |
| ⚠ | `InventoryCountOf(Any[] items, Any item)` → Number | How many of item the inventory holds. |
|  | `IsInventoryFull(Any[] items, Number capacity)` → Boolean | No room left. |
|  | `InventorySpaceLeft(Any[] items, Number capacity)` → Number | Free slots left. |
|  | `NextInventorySlot(Any[] items, Number slot)` → Number | The slot after slot, wrapping around (cycling a selected item). |
|  | `PreviousInventorySlot(Any[] items, Number slot)` → Number | The slot before slot, wrapping around. |
|  | `InventorySlotText(Any[] items, Number slot, String[] names)` → String | "Sword (2/5)": the name of the item in slot, from a names list indexed by item id. |
|  | `AddToInventory(ref Any[] items, in Any item)` → method | Adds an item. |
|  | `AddToInventoryIfRoom(ref Any[] items, in Any item, in Number capacity, in Player player = EventPlayer())` → method | Adds an item if there's room; tells the player when there isn't. |
|  | `RemoveOneFromInventory(ref Any[] items, in Any item)` → method | Removes one copy of item. |
|  | `RemoveInventorySlot(ref Any[] items, in Number slot)` → method | Removes the item in slot. |
|  | `RemoveAllFromInventory(ref Any[] items, in Any item)` → method | Removes every copy of item. |
|  | `StackCount(Any[] ids, Number[] counts, Any id)` → Number | How many of id the stacks hold. |
|  | `AddToStack(ref Any[] ids, ref Number[] counts, in Any id, in Number amount = 1)` → method | Adds amount of id (making a new stack if needed). |
|  | `TakeFromStack(ref Any[] ids, ref Number[] counts, in Any id, in Number amount = 1)` → method | Takes amount of id away (never below 0). |
| ⚠ | `DroppedItemInReach(Vector[] dropSpots, Player player = EventPlayer(), Number reach = 2)` → Number | The index of the dropped item within reach of the player (-1 if none). dropSpots is your array of drop positions. |
|  | `DropItem(ref Any[] dropItems, ref Vector[] dropSpots, ref Any[] dropEffects, ref Any[] dropTexts, in Any item, in String name, in Vector position, in Color color = Color.Yellow)` → method | Drops an item in the world: a glowing orb with its name. Keeps the item, spot, orb and label in four arrays of yours. |
|  | `PickUpItem(ref Any[] dropItems, ref Vector[] dropSpots, ref Any[] dropEffects, ref Any[] dropTexts, ref Any[] items, in Number dropIndex)` → method | Picks up the dropped item at dropIndex into items, removing its orb and label. |

</details>

<details>
<summary><code>items/shop.ostw</code> (11): Shop: prices, buying and selling with money kept in a variable of yours, and shop counters in the world.</summary>

| | Name | Description |
|---|---|---|
|  | `CanAfford(Number money, Number price)` → Boolean | Has enough money. |
|  | `ScaledPrice(Number basePrice, Number timesBought, Number growth = 1.3)` → Number | A price that grows each time it's bought (for example 50 * 1.3 ^ times bought). |
|  | `DiscountedPrice(Number price, Number percentOff)` → Number | A price with percentOff taken off. |
|  | `SellPrice(Number price, Number percent = 50)` → Number | What an item sells back for (percent of its price). |
|  | `PriceText(Number price, String currency = "gold")` → String | "150 gold". |
|  | `ShopItemLine(String name, Number price, Number money, String currency = "gold")` → String | "Sword  150 gold" plus "(can't afford)" when money is short. |
|  | `IsAtShopCounter(Player player, Vector counter, Number radius = 3)` → Boolean | The player is close enough to a shop counter. |
|  | `BuyItem(ref Number money, ref Any[] items, in Any item, in Number price, in Player buyer = EventPlayer())` → method | Buys item for price if money allows, with a sound and a message either way. |
|  | `SellItem(ref Number money, ref Any[] items, in Any item, in Number price, in Player seller = EventPlayer())` → method | Sells one item for price if the player has it. |
|  | `ShowShopCounter(in Vector position, in String name = "Shop", in Color color = Color.Yellow, in Any visibleTo = AllPlayers(Team.All))` → method | Marks a shop counter: a ring, a light beam and its name. |
|  | `ShowPriceTag(in Vector position, in String itemName, in Number price, in Any visibleTo = AllPlayers(Team.All))` → method | A floating price tag: "Sword" and "150 gold" under it. |

</details>

<details>
<summary><code>items/loot.ostw</code> (7): Loot: rarities (0 Common, 1 Uncommon, 2 Rare, 3 Epic, 4 Legendary), weighted loot rolls and treasure effects.</summary>

| | Name | Description |
|---|---|---|
|  | `RarityName(Number rarity)` → String | "Common", "Uncommon", "Rare", "Epic" or "Legendary". |
|  | `RarityColor(Number rarity)` → Color | White, green, blue, purple or orange. |
|  | `RarityHex(Number rarity)` → String | The same colors as hex for rich text (hud/richtext.ostw). |
| ⚠ | `RandomRarity(Number luck = 0)` → Number | A random rarity: 60% common, 25% uncommon, 10% rare, 4% epic, 1% legendary; luck shifts it toward rarer. |
|  | `LootDropSpot(Vector center, Number radius = 3)` → Vector | A walkable spot near center to drop loot on. |
|  | `PlayChestBurst(in Vector position)` → method | A treasure-chest burst: explosions, sparkles and sounds. |
|  | `ShowLootBeam(in Vector position, in Number rarity, in Any visibleTo = AllPlayers(Team.All))` → method | A light beam over loot in its rarity's color. |

</details>

<details>
<summary><code>progress/levels.ostw</code> (10): Levels: XP and levels from a single variable of yours holding total XP.</summary>

Each level needs base XP plus step more  
than the last (100, 150, 200... by default), so the level can be worked out from XP without storing it.

| | Name | Description |
|---|---|---|
|  | `XpForNextLevel(Number level, Number base = 100, Number step = 50)` → Number | XP needed to go from level to the next. |
|  | `TotalXpForLevel(Number level, Number base = 100, Number step = 50)` → Number | Total XP needed to reach level. |
|  | `LevelFromXp(Number xp, Number base = 100, Number step = 50)` → Number | The level for total xp (1 at 0 XP). |
|  | `XpIntoLevel(Number xp, Number base = 100, Number step = 50)` → Number | XP earned since reaching the current level. |
|  | `LevelProgress(Number xp, Number base = 100, Number step = 50)` → Number | How far to the next level, 0 to 1. |
|  | `LevelText(Number level)` → String | "Lv. 5". |
|  | `XpText(Number xp, Number base = 100, Number step = 50)` → String | "35/300 XP" toward the next level. |
|  | `PlayLevelUpEffect(in Player player, in Number newLevel)` → method | Celebrates reaching newLevel. |
|  | `AddXp(ref Number xp, in Player player, in Number amount, in Number base = 100, in Number step = 50)` → method | Adds XP and celebrates any level gained. xp is your variable. |
|  | `ShowLevelBar(in Player player, in Number xp, in Number base = 100, in Number step = 50, in Number sortOrder = 0)` → method | A level bar: "Lv. 5  35/300 XP". |

</details>

<details>
<summary><code>progress/upgrades.ostw</code> (6): Upgrades: buying stat levels with points kept in variables of yours (dungeon crawlers, roguelites, tower defense).</summary>

| | Name | Description |
|---|---|---|
|  | `UpgradeCost(Number level, Number base = 100, Number growth = 1.5)` → Number | The cost of the next level: base times growth for each level owned. |
|  | `UpgradeValue(Number level, Number base, Number perLevel)` → Number | A stat value at level: base plus perLevel for each level. |
|  | `IsUpgradeMaxed(Number level, Number maxLevel)` → Boolean | No more levels to buy. |
|  | `UpgradeLine(String name, Number level, Number maxLevel, Number cost)` → String | "Damage  3/5  (150)" or "Damage  MAX". |
|  | `BuyUpgrade(ref Number points, ref Number level, in Number maxLevel, in Number cost, in Player player = EventPlayer())` → method | Buys a level if there are enough points and it isn't maxed, with a sound and a message either way. |
|  | `ApplyUpgradeStats(in Player player, in Number damageLevel, in Number healthLevel, in Number speedLevel, in Number percentPerLevel = 10)` → method | Applies damage, health and speed levels as percent bonuses (percentPerLevel each). |

</details>

<details>
<summary><code>progress/achievements.ostw</code> (4): Achievements: goals with a counter and an unlocked flag of yours, announced once when reached.</summary>

| | Name | Description |
|---|---|---|
|  | `IsAchievementReached(Number value, Number goal)` → Boolean | The goal has been reached. |
|  | `AchievementProgressText(String name, Number value, Number goal)` → String | "Sharpshooter  7/10" or "Sharpshooter  done". |
|  | `CheckAchievement(ref Boolean unlocked, in Player player, in Number value, in Number goal, in String name)` → method | Unlocks the achievement the first time value reaches goal: a big message for the player and a note for everyone. |
|  | `ShowAchievementProgress(in Player player, in String name, in Number value, in Number goal, in Number sortOrder = 0)` → method | A progress bar toward the achievement, hidden once it's done. |

</details>

<details>
<summary><code>progress/stats.ostw</code> (25): Stats: the match stats Overwatch already tracks per player, with readable names, plus MVP picks.</summary>

| | Name | Description |
|---|---|---|
|  | `EliminationsOf(Player player = EventPlayer())` → Number | Eliminations. |
|  | `FinalBlowsOf(Player player = EventPlayer())` → Number | Final blows. |
|  | `DeathsOf(Player player = EventPlayer())` → Number | Deaths. |
|  | `DamageDealtBy(Player player = EventPlayer())` → Number | Damage dealt to heroes. |
|  | `DamageTakenBy(Player player = EventPlayer())` → Number | Damage taken. |
|  | `DamageBlockedBy(Player player = EventPlayer())` → Number | Damage blocked. |
|  | `HealingDealtBy(Player player = EventPlayer())` → Number | Healing dealt. |
|  | `AccuracyOf(Player player = EventPlayer())` → Number | Weapon accuracy, 0 to 100. |
|  | `SoloKillsOf(Player player = EventPlayer())` → Number | Solo kills. |
|  | `UltimatesUsedBy(Player player = EventPlayer())` → Number | Ultimates used. |
|  | `UltimatesEarnedBy(Player player = EventPlayer())` → Number | Ultimates earned. |
|  | `AllDamageDealtBy(Player player = EventPlayer())` → Number | All damage dealt (heroes, barriers, turrets...), where DamageDealtBy is hero damage only. |
|  | `EnvironmentalKillsOf(Player player = EventPlayer())` → Number | Environmental kills (knocked off ledges and into pits). |
|  | `BestMultikillOf(Player player = EventPlayer())` → Number | The best multikill (kills in quick succession). |
|  | `KillDeathRatioOf(Player player = EventPlayer())` → Number | Eliminations per death (2 decimals). |
|  | `StatSummaryText(Player player = EventPlayer())` → String | "12 elims  3 deaths  4,520 damage". |
| ⚠ | `TopDamageDealer(Player[] players = AllPlayers(Team.All))` → Player | The player with the most damage dealt. |
| ⚠ | `TopHealer(Player[] players = AllPlayers(Team.All))` → Player | The player with the most healing dealt. |
| ⚠ | `TopEliminator(Player[] players = AllPlayers(Team.All))` → Player | The player with the most eliminations. |
|  | `HeroAccuracyOf(Player player = EventPlayer())` → Number | Weapon accuracy on the hero they're playing now (AccuracyOf is the whole match). |
|  | `HeroHealingReceivedBy(Player player = EventPlayer())` → Number | Healing received while on the hero they're playing now. |
|  | `HeroSelfHealingOf(Player player = EventPlayer())` → Number | Healing done to themselves on the hero they're playing now. |
|  | `HeroCriticalHitAccuracyOf(Player player = EventPlayer())` → Number | Critical hit accuracy on the hero they're playing now, the same scale as AccuracyOf. |
|  | `HeroScopedAccuracyOf(Player player = EventPlayer())` → Number | Scoped accuracy (snipers) on the hero they're playing now, the same scale as AccuracyOf. |
|  | `HeroScopedCriticalHitAccuracyOf(Player player = EventPlayer())` → Number | Scoped critical hit accuracy on the hero they're playing now, the same scale as AccuracyOf. |

</details>

<details>
<summary><code>progress/money.ostw</code> (8): Money: currency in a variable of yours: rewards, income over time, interest and a money HUD.</summary>

| | Name | Description |
|---|---|---|
|  | `MoneyText(Number money, String symbol = "$")` → String | "$1,250" (symbol first). |
|  | `KillReward(Number streak = 0, Number base = 100, Number perStreak = 25)` → Number | A kill reward that grows with the killer's streak. |
|  | `InterestOn(Number money, Number percent = 10, Number cap = 500)` → Number | Interest on savings: percent of money, at most cap (between rounds). |
|  | `EvenShare(Number amount, Number players)` → Number | An even share of amount for players players. |
|  | `GiveMoney(ref Number money, in Player player, in Number amount, in String symbol = "$")` → method | Gives money with a "+$100" message and a ding. |
|  | `TakeMoney(ref Number money, in Number amount)` → method | Takes money (never below 0). |
|  | `AddIncomeStep(ref Number money, in Number perSecond, in Number stepSeconds = 1)` → method | Adds income for one step of stepSeconds (call it every stepSeconds). |
|  | `ShowMoneyHud(in Player player, in Number money, in String symbol = "$", in Number sortOrder = 0)` → method | Shows "$1,250" on the player's screen, live. |

</details>

<details>
<summary><code>modes/vote.ostw</code> (7): Vote: map, mode or kick votes.</summary>

Each player keeps their vote (an option number, or -1) in a player variable;  
pass it with ArrayElement(): VotesFor(AllPlayers(Team.All), 2, ArrayElement().vote).

| | Name | Description |
|---|---|---|
| ⚠ | `VotesFor(Player[] players, Number option, Number vote)` → Number | How many voted for option. |
| ⚠ | `NumberWhoVoted(Player[] players, Number vote)` → Number | How many have voted at all. |
| ⚠ | `HasEveryoneVoted(Player[] players, Number vote)` → Boolean | Everyone has voted. |
| ⚠ | `WinningOption(Player[] players, Number vote)` → Number | The winning option of up to 4 (ties go to the lower number). |
|  | `VoteOptionLine(Number option, String name, Number votes)` → String | "2. Lijiang Tower  (3)". |
|  | `CastVote(ref Number vote, in Player player, in Number option, in String optionName)` → method | Records a player's vote and confirms it. |
|  | `ShowVote(in Any viewer, in String title, in String[] options, in Player[] players, in Number vote)` → method | Shows a live vote: a title and up to 4 options with their counts. |

</details>

<details>
<summary><code>modes/queue.ostw</code> (8): Queue: waiting lines of players for duels and king-of-the-hill rotations (scrim lobbies, 1v1 modes).</summary>

The queue is an array variable of yours; the front is the next to play.

| | Name | Description |
|---|---|---|
|  | `PlaceInQueue(Player[] queue, Player player)` → Number | The player's place in line (1 = next, 0 = not in line). |
|  | `NextInQueue(Player[] queue)` → Player | Who plays next. |
|  | `QueuePlaceText(Player[] queue, Player player)` → String | "Queue: 3/6" or "Not in queue". |
|  | `JoinQueue(ref Any[] queue, in Player player)` → method | Adds a player to the back of the line (once). |
|  | `LeaveQueue(ref Any[] queue, in Player player)` → method | Takes a player out of the line. |
|  | `TakeNextFromQueue(ref Any[] queue, ref Any next)` → method | Takes the front player out of the line into next. |
|  | `SendToBackOfQueue(ref Any[] queue, in Player player)` → method | Sends a player (a duel's loser) to the back of the line. |
|  | `RemoveLeaversFromQueue(ref Any[] queue)` → method | Drops players who left the game from the line. |

</details>

<details>
<summary><code>settings/settings.ostw</code> (20): Settings: lobby options in the Workshop Settings menu, with readable names, plus ready-made ones for difficulty, rounds, scores, bots and player stats.</summary>

Pass plain values (text in quotes, numbers), not variables: Overwatch reads  
them when the lobby is made. Using the same category and name twice gives the same setting.

| | Name | Description |
|---|---|---|
|  | `NumberSetting(String category, String name, Number defaultValue, Number minimum, Number maximum, Number sortOrder = 0)` → Number | A number setting with decimals. |
|  | `WholeNumberSetting(String category, String name, Number defaultValue, Number minimum, Number maximum, Number sortOrder = 0)` → Number | A whole-number setting. |
|  | `SwitchSetting(String category, String name, Boolean defaultValue, Number sortOrder = 0)` → Boolean | An on/off setting. |
|  | `DifficultySetting()` → Number | "Easy", "Normal", "Hard" or "Insane": 0 to 3. |
|  | `DifficultyDamagePercent(Number difficulty)` → Number | Bot damage percent for a difficulty. |
|  | `DifficultyHealthPercent(Number difficulty)` → Number | Bot health percent for a difficulty. |
|  | `DifficultyAimPercent(Number difficulty)` → Number | Bot aim speed percent for a difficulty. |
|  | `ScoreToWinSetting(Number defaultValue = 10)` → Number | Points needed to win. |
|  | `RoundMinutesSetting(Number defaultValue = 5)` → Number | Round length in minutes. |
|  | `RoundsSetting(Number defaultValue = 3)` → Number | How many rounds. |
|  | `RespawnSecondsSetting(Number defaultValue = 5)` → Number | Respawn time in seconds. |
|  | `ShowHintsSetting()` → Boolean | Show tips on screen. |
|  | `BotCountSetting(Number defaultValue = 4)` → Number | How many bots to add (the lobby fits 23). |
|  | `MoveSpeedSetting(Number defaultValue = 100)` → Number | Player move speed percent. |
|  | `GravitySetting(Number defaultValue = 100)` → Number | Player gravity percent. |
|  | `DamageSetting(Number defaultValue = 100)` → Number | Player damage percent. |
|  | `HealthSetting(Number defaultValue = 100)` → Number | Player health percent. |
|  | `DebugSetting()` → Boolean | Debug mode (show dev tools). |
|  | `ApplyPlayerSettings(in Any players)` → method | Applies the Players settings (speed, gravity, damage, health) to players. |
|  | `ApplyDifficultySetting(in Any bots)` → method | Applies the Difficulty setting to bots (damage, health, aim speed). |

</details>

### Bots

<details>
<summary><code>bots/bots.ostw</code> (43): Bots: walking without pathfinding (wall, drop and low-wall checks), ray casts from the eyes to jump over things and to keep strafing bots off ledges, aiming, strafing, spawning and removing dummy bots.</summary>

Macros check the world; methods give orders. No variables (StrafeBotSafely takes one of yours). The lobby fits up to 23 dummy bots.  
  
Walking in a straight line but hopping over low things and stopping at ledges, every 0.2 seconds:  
&nbsp;&nbsp;&nbsp;&nbsp;WalkBotSafely(EventPlayer(), goal);  
or keep your own walking and add:  JumpBotIfNeeded(EventPlayer(), BotMoveDirection(EventPlayer()));  
Strafing in a fight without falling off the map (strafeSide is a player variable of yours), every 0.25 seconds:  
&nbsp;&nbsp;&nbsp;&nbsp;StrafeBotSafely(strafeSide, EventPlayer(), target);

| | Name | Description |
|---|---|---|
|  | `IsBotPathClear(Player bot, Vector direction, Number height = 0.6, Number distance = 2.5)` → Boolean | Nothing in the way for distance meters in direction, at height above the bot's feet (0.6 = knees, 1.9 = above the head). |
|  | `HasFloorAhead(Player bot, Vector direction, Number maxDrop = 2.5)` → Boolean | There's floor 2 meters ahead in direction, not a drop deeper than maxDrop. |
|  | `IsSafeAhead(Player bot, Vector direction)` → Boolean | Clear and with floor: safe to walk that way. |
|  | `CanHopOver(Player bot, Vector direction)` → Boolean | A low wall it can jump over: blocked at the knees but clear above the head. |
| ⚠ | `BotSteerDirection(Player bot, Vector direction, Number side = 1)` → Vector | The first safe way to walk: straight, then 45 and 90 degrees to one side, then the other side. 0 if boxed in. side is 1 or -1 (which side it tries first); flip it when the bot gets stuck so it tries the other way round. |
|  | `EyeHeightOf(Player bot)` → Number | How high the bot's eyes are above its feet (about 1.5 to 1.9 meters, depending on the hero; less while crouching). |
|  | `BotMoveDirection(Player bot)` → Vector | The flat direction the bot is trying to walk, from its throttle (a zero vector when it isn't walking). Better than its facing for these checks, since bots often look at a target while they walk somewhere else. If you know where you sent the bot, passing that direction (in a variable) instead is cheaper. |
|  | `ClearDistanceAhead(Player bot, Vector direction, Number height = 0.7, Number maxDistance = 10)` → Number | How far the bot can go in direction before something is in the way, at height above its feet (maxDistance when nothing is). |
|  | `HasHeadroom(Player bot, Number headroom = 1.2)` → Boolean | There's room to jump: nothing within headroom meters straight above the bot's eyes. |
|  | `CanSeeSpot(Player bot, Vector spot)` → Boolean | Nothing solid between the bot's eyes and a spot (goals, pickups, where it heard a shot). |
|  | `TopHeightAt(Player bot, Vector spot)` → Number | How tall whatever is at a spot is, measured from the bot's feet: a ray dropped straight down from eye height onto it. About 0 on flat floor, negative over a hole. |
|  | `EyeRayTarget(Player bot, Vector direction, Number distance = 1.5, Number height = 0.5)` → Vector | The spot the eye ray aims at: distance meters ahead in direction, height above the bot's feet (knee height by default). |
|  | `EyeRayHit(Player bot, Vector direction, Number distance = 1.5, Number height = 0.5)` → Vector | Where a ray from the bot's eyes down to that spot first hits something (the spot itself when nothing is in the way). |
|  | `IsEyeRayBlocked(Player bot, Vector direction, Number distance = 1.5, Number height = 0.5)` → Boolean | Something is in front of the bot: the eye ray stopped short of its spot. |
|  | `ObstacleHeight(Player bot, Vector direction, Number distance = 1.5, Number height = 0.5)` → Number | How tall the thing the eye ray hit is, from the bot's feet: where the ray touched it, or the top that a ray dropped onto it just past that point finds, whichever is higher. When nothing is in the way, the floor's height at the ray's spot (about 0). |
|  | `ShouldJump(Player bot, Vector direction, Number distance = 1.5, Number minHeight = 0.4, Number maxHeight = 1.2)` → Boolean | It should jump now to get over something in direction: the eye ray (or, for something right against the bot, a knee-high ray) finds a thing taller than a step (minHeight) but low enough to jump onto (maxHeight), and nothing blocks the way at eye height, so it isn't a wall. For a walking bot pass BotMoveDirection(bot). |
|  | `DownRayDirection(Vector direction, Number degreesDown = 45)` → Vector | The direction of a ray tipped degreesDown below level toward direction (45 = halfway between straight ahead and straight down). |
|  | `DownRayEnd(Player bot, Vector direction, Number degreesDown = 45, Number maxDrop = 1.5)` → Vector | Where that ray from the bot's eyes ends: just long enough to reach floor maxDrop below the bot's feet. At 45 degrees it meets flat floor about one eye height (1.6 m) away; a smaller angle looks farther ahead, a bigger one closer. |
|  | `DownRayHit(Player bot, Vector direction, Number degreesDown = 45, Number maxDrop = 1.5)` → Vector | Where the ray lands (its end, when it finds nothing). |
|  | `HasGroundAhead(Player bot, Vector direction, Number degreesDown = 45, Number maxDrop = 1.5)` → Boolean | There's ground to stand on that way: the ray from the eyes, tipped degreesDown, lands on floor no more than maxDrop below the bot's feet (a step or curb face counts; a wall or a steep slope doesn't). False at ledges, pits and the edges of the map. |
|  | `DropAhead(Player bot, Vector direction, Number degreesDown = 45, Number maxDrop = 1.5)` → Number | How far the ground drops that way, from the bot's feet down to where the ray lands (negative when it rises, like stairs going up; maxDrop when there's no ground in reach). |
|  | `IsAtLedge(Player bot, Number maxDrop = 1.5)` → Boolean | The bot is walking toward a ledge right now: no ground where its throttle is taking it. |
|  | `IsOverPit(Player bot, Number depth = 8)` → Boolean | Nothing under the bot for depth meters: it's over a pit or off the map (check it while it's in the air, to steer back or use a movement ability). |
|  | `IsSafeToMove(Player bot, Vector direction, Number degreesDown = 45, Number maxDrop = 1.5)` → Boolean | Safe to move that way: no wall within 2 meters at knee height, and ground where it's going (the eye ray tipped degreesDown). |
|  | `StrafeVector(Player bot, Player target, Number side, Number forward = 0)` → Vector | A flat strafe direction around target: to the bot's right (side 1) or left (side -1), with forward mixed in (1 = closing in, -1 = backing off, 0 = straight sideways). |
|  | `SafeStrafeSide(Player bot, Player target, Number side = 1, Number forward = 0)` → Number | Which way to strafe: side (1 = right, -1 = left) when that way is safe, else the other way when that one is, else 0 (hold still rather than fall). |
|  | `CanSeePlayer(Player bot, Player target)` → Boolean | The target is alive and nothing solid is between their eyes. |
|  | `BotAimPoint(Player bot, Player target, Number projectileSpeed = 0, Number gravity = 0)` → Vector | Where to aim at target: their head, led for projectiles (speed 0 = hitscan) and raised for gravity drop. |
|  | `BotAimDirection(Player bot, Player target, Number projectileSpeed = 0, Number gravity = 0)` → Vector | The facing direction for that aim. |
|  | `StrafeDirection(Player bot, Player target, Number secondsPerSwitch = 1.2)` → Vector | Sideways to the target, flipping every secondsPerSwitch (each bot flips at its own time), to strafe while fighting. |
| ⚠ | `HasRoomForBot(Number cap = 23)` → Boolean | True while the lobby has room for another dummy bot. |
|  | `SpawnBot(in Hero hero, in Team team, in Vector position, in Vector facing = Forward())` → method | Spawns a dummy bot in the first free slot. Use LastCreatedEntity() right after to get it. |
|  | `RemoveBot(in Player bot)` → method | Removes a dummy bot. |
|  | `TurnBotToward(in Player bot, in Vector position, in Number turnRate = 360)` → method | Keeps the bot turned toward a spot (re-aims as the spot moves). |
|  | `AimBotAt(in Player bot, in Player target, in Number projectileSpeed = 0, in Number gravity = 0, in Number turnRate = 360)` → method | Keeps the bot aimed at a player, leading and arcing for projectiles (Hanzo arrows: speed 110, gravity 9.8). |
|  | `WalkBot(in Player bot, in Vector direction, in Number speed = 1)` → method | Keeps the bot walking in a world direction. speed is 0 to 1. |
|  | `WalkBotTo(in Player bot, in Vector position, in Number stopDistance = 1)` → method | Keeps the bot walking straight to a spot, stopping within stopDistance (no pathfinding: open areas only). |
|  | `StopBot(in Player bot)` → method | Stops walking and turning. |
|  | `HoldBotButton(in Player bot, in Button button, in Number seconds)` → method | Holds a button for seconds (charging a bow, holding a shield). Waits, so call it in a rule that can wait. |
|  | `HopBotIfBlocked(in Player bot, in Vector direction)` → method | Jumps if a low wall is in the way of direction. |
|  | `JumpBotIfNeeded(in Player bot, in Vector direction, in Number distance = 1.5, in Number maxHeight = 1.2)` → method | Jumps when something it can get over is in the way (ShouldJump) and there's room above its head, so even a bot walking in a straight line hops over low walls and boxes. For a walking bot pass BotMoveDirection(bot). One check per call: call it every 0.1 to 0.25 seconds while the bot walks. |
|  | `WalkBotSafely(in Player bot, in Vector position, in Number stopDistance = 1, in Number maxDrop = 1.5)` → method | Walks straight toward a spot (no pathfinding), jumping over low things in the way and stopping at ledges instead of walking off them (the eye ray tipped 45 degrees down finds no ground). One order per call: call it every 0.1 to 0.25 seconds. |
|  | `StrafeBotSafely(ref Number side, in Player bot, in Player target, in Number forward = 0, in Number flipChance = 15)` → method | Strafes around target like a player dodging, without walking off ledges (the way a strafing player would): keeps going toward side (your variable: 1 = right, -1 = left), flips it now and then (flipChance percent per call) and whenever that way has a wall or no ground under it (the eye ray tipped 45 degrees down), and holds still if neither way is safe. forward mixes in closing in (1) or backing off (-1). One order per call: call it every 0.2 to 0.3 seconds while the bot fights. |

</details>

<details>
<summary><code>bots/ai.ostw</code> (33): Bot AI: picking targets, keeping the right distance, retreating, using abilities, difficulty.</summary>

Run a bot's brain in a loop rule (Event.OngoingPlayer with IsDummyBot) that waits ~0.2s per step.  
For hero-specific fighting, see bots/kits.ostw.

| | Name | Description |
|---|---|---|
| ⚠ | `NearestTargetOf(Player bot = EventPlayer(), Number range = 40)` → Player | The closest enemy the bot can see within range. |
| ⚠ | `WeakestTargetOf(Player bot = EventPlayer(), Number range = 40)` → Player | The visible enemy with the least health. |
| ⚠ | `HumanFirstTargetOf(Player bot = EventPlayer(), Number range = 40)` → Player | The closest visible enemy, humans before bots (so bots gang up on players, not each other). |
| ⚠ | `BiggestThreatTo(Player bot = EventPlayer(), Number range = 40)` → Player | The visible enemy aiming most directly at the bot. |
|  | `IsValidTarget(Player target)` → Boolean | The target is still worth chasing (exists and alive). |
| ⚠ | `IsUnderFire(Player bot = EventPlayer(), Number degrees = 8)` → Boolean | An enemy is shooting while aiming at the bot. |
|  | `PreferredRangeOf(Hero hero)` → Number | The distance a hero likes to fight from (close range 4, snipers 30, supports 14, others 16). |
|  | `IsWithinRange(Player bot, Player target, Number minimum, Number maximum)` → Boolean | Between minimum and maximum meters from the target. |
|  | `IsTooClose(Player bot, Player target)` → Boolean | Closer than the bot's hero likes. |
|  | `IsTooFar(Player bot, Player target)` → Boolean | Farther than the bot's hero likes. |
|  | `ProjectileSpeedOf(Hero hero)` → Number | Rough projectile speed of a hero's main weapon in m/s (0 = hitscan), for leading shots. Approximate: tune per mode. |
|  | `ProjectileGravityOf(Hero hero)` → Number | Rough projectile drop of a hero's main weapon (0 = flies straight). Approximate: tune per mode. |
|  | `ShouldRetreat(Player bot = EventPlayer(), Number healthFraction = 0.3)` → Boolean | Health is below healthFraction. |
|  | `RetreatSpot(Player bot, Player threat, Number distance = 10)` → Vector | A walkable spot distance meters directly away from a threat. |
|  | `FlankSpot(Player bot, Player target, Number distance = 8, Number side = 1)` → Vector | A walkable spot to the side of the target (side 1 or -1) for flanking. |
|  | `WantsUltimate(Player bot = EventPlayer(), Number enemiesNeeded = 2, Number radius = 10)` → Boolean | The ultimate is charged and enough enemies are close. |
|  | `KiteDirection(Player bot, Player target)` → Vector | Which way to move to keep the hero's preferred range: back off, close in, or strafe. |
|  | `SetBotDifficulty(in Player bot, in Number aimSpeedPercent = 100, in Number damagePercent = 100)` → method | Aim speed and damage as percents (lower = easier bots). |
|  | `FightTarget(in Player bot, in Player target, in Number projectileSpeed = 0, in Number gravity = 0)` → method | Aims at the target (leading projectiles) and holds primary fire. |
|  | `CeaseFire(in Player bot)` → method | Lets go of both fire buttons. |
|  | `KiteTarget(in Player bot, in Player target)` → method | Keeps moving to hold the hero's preferred range from the target. |
|  | `KiteTargetSafely(in Player bot, in Player target)` → method | KiteTarget with ledge checks: backs off when too close, closes in when too far and strafes in between, but only toward ground (the eye ray tipped 45 degrees down), trying the other strafe side before holding still. One order per call: call it every 0.2 to 0.3 seconds instead of KiteTarget. |
|  | `RetreatFrom(in Player bot, in Player threat)` → method | Runs directly away from a threat. |
|  | `WalkBotUpTo(in Player bot, in Player target, in Number reach = 2.5, in Number timeout = 5)` → method | Walks up to a target, stopping within reach (gives up after timeout seconds). Waits. |
|  | `UseAbilityIfReady(in Player bot, in Button button)` → method | Presses an ability button if it's off cooldown. |
|  | `UseUltimateIfWorthIt(in Player bot, in Number enemiesNeeded = 2, in Number radius = 10)` → method | Uses the ultimate when it's charged and enough enemies are close. |
|  | `DodgeJump(in Player bot)` → method | Jumps (dodging) if on the ground. |
|  | `SayVoiceLine(in Player bot, Communication type = Communication.Hello)` → method | Makes the bot say a voice line or ping (Communication.Hello, .GroupUp, .Thanks...). |
| ⚠ | `CanHearShots(Player bot = EventPlayer(), Number radius = 25)` → Boolean | An enemy within radius is shooting (bots hear gunfire through walls). |
| ⚠ | `LoudestEnemyNear(Player bot = EventPlayer(), Number radius = 25)` → Player | The closest enemy within radius that's shooting, or null. |
|  | `RememberSighting(ref Vector lastSeen, in Player bot, in Player target)` → method | Remembers where the target was last seen (call it each step). lastSeen is a variable of yours. |
|  | `Investigate(in Player bot, in Vector lastSeen)` → method | Walks to where the target was last seen (searching after losing sight). |
|  | `UnstickBot(in Player bot)` → method | Gets a stuck bot moving: a jump and a sidestep to a random side for half a second. Waits. |

</details>

<details>
<summary><code>bots/kits.ostw</code> (38): Bot kits: one fighting step per hero, plus a generic kit for any hero and a healer kit.</summary>

Call one every ~0.2 seconds from a loop rule with the bot and its current target:  
&nbsp;&nbsp;&nbsp;&nbsp;rule: "Reinhardt bots" Event.OngoingPlayer Player.Reinhardt if (IsDummyBot(EventPlayer()) == true)  
&nbsp;&nbsp;&nbsp;&nbsp;{ FightAsReinhardt(EventPlayer(), botTarget); Wait(0.2, WaitBehavior.IgnoreCondition); LoopIfConditionIsTrue(); }  
Pass the target as a variable (it's read many times per step).

| | Name | Description |
|---|---|---|
|  | `FightAsAnyHero(in Player bot, in Player target)` → method | Any hero: aims (leading projectiles), fires within range, uses abilities now and then, ults when it's worth it. |
|  | `HealAlly(in Player bot, in Player ally, in Button healButton = Button.PrimaryFire)` → method | A healer: looks at an ally and holds the button that heals (Mercy staff, Moira spray, Lucio...). |
|  | `FightAsReinhardt(in Player bot, in Player target)` → method | Reinhardt: Earthshatter up close, Charge when lined up on flat ground, Fire Strike at mid range, hammer up close, shield up while walking in under fire. |
|  | `FightAsTorbjorn(in Player bot, in Player target)` → method | Torbjorn: rivets at range, shotgun burst up close, turret now and then, Overload when hurt or close, Molten Core near enemies. |
|  | `FightAsHanzo(in Player bot, in Player target)` → method | Hanzo: Dragonstrike, Storm Arrows volleys up close, Sonic Arrow now and then, otherwise draw and loose. Waits about a second. |
|  | `FightAsBrigitte(in Player bot, in Player target)` → method | Brigitte: Repair Pack for a hurt teammate in sight, flail up close, shield under fire, Whip Shot at mid range, Rally near enemies. |
|  | `FightAsShooter(in Player bot, in Player target, in Number projectileSpeed = 0, in Number gravity = 0, in Number fireRange = 25, in Number ability1Range = 15, in Number ability2Range = 15, in Number ultEnemies = 2, in Number ultRadius = 12)` → method | The shared kit: aims (leading projectiles), holds primary within fireRange, uses Ability 1 / 2 within their ranges now and then (-1 = never), and ults when ultEnemies are within ultRadius (99 = never). |
|  | `FightAsAna(in Player bot, in Player target)` → method | Ana: scoped shots from range, Sleep Dart on divers, Biotic Grenade in close fights. |
|  | `FightAsAshe(in Player bot, in Player target)` → method | Ashe: aims down sights at range, Coach Gun away from divers, Dynamite at mid range, B.O.B. on groups. |
|  | `FightAsBaptiste(in Player bot, in Player target)` → method | Baptiste: burst fire, Regenerative Burst when hurt, Immortality Field when nearly dead, Amplification Matrix on groups. |
|  | `FightAsBastion(in Player bot, in Player target)` → method | Bastion: reconfigures to turret form at mid range while healthy, Tactical Grenade on targets. |
|  | `FightAsCassidy(in Player bot, in Player target)` → method | Cassidy: Combat Roll when shot at, Magnetic Grenade up close, Deadeye on groups (fires after charging). |
|  | `FightAsDva(in Player bot, in Player target)` → method | D.Va: Boosters to close in, Micro Missiles, Defense Matrix when shot at, Self-Destruct on groups. |
|  | `FightAsDoomfist(in Player bot, in Player target)` → method | Doomfist: Hand Cannon, Rocket Punch (charges then lets go) at mid range, Seismic Slam, Power Block when shot at. Waits up to a second. |
|  | `FightAsEcho(in Player bot, in Player target)` → method | Echo: Tri-Shot, Sticky Bombs at mid range, Flight now and then, Focusing Beam on weakened targets, Duplicate when charged. |
|  | `FightAsGenji(in Player bot, in Player target)` → method | Genji: shuriken, fan of blades up close, Swift Strike to finish weakened targets, Deflect when shot at, Dragonblade on groups. |
|  | `FightAsIllari(in Player bot, in Player target)` → method | Illari: Solar Rifle, Outburst away from divers, Healing Pylon now and then, Captive Sun on groups. |
|  | `FightAsJunkerQueen(in Player bot, in Player target)` → method | Junker Queen: Scattergun, Jagged Blade at mid range, Commanding Shout when hurt, Carnage up close, Rampage on groups. |
|  | `FightAsJunkrat(in Player bot, in Player target)` → method | Junkrat: arcing grenades, Concussion Mine set off next to targets, Steel Trap at his feet when rushed. Waits half a second for mines. |
|  | `FightAsKiriko(in Player bot, in Player target)` → method | Kiriko: Kunai at enemies, Protection Suzu when hurt, Kitsune Rush on groups. |
|  | `FightAsLucio(in Player bot, in Player target)` → method | Lucio: Sonic Amplifier, Soundwave up close, Amp It Up in fights, Sound Barrier when hurt. |
|  | `FightAsMauga(in Player bot, in Player target)` → method | Mauga: both chainguns, Overrun at mid range, Cardiac Overdrive when shot at, Cage Fight on groups. |
|  | `FightAsMei(in Player bot, in Player target)` → method | Mei: Endothermic Blaster up close, icicles at range, Cryo-Freeze when nearly dead, Ice Wall now and then, Blizzard on groups. |
|  | `FightAsMercy(in Player bot)` → method | Mercy: heals the most hurt teammate in range, Guardian Angel to faraway hurt teammates, Valkyrie when charged. |
|  | `FightAsMoira(in Player bot, in Player target)` → method | Moira: damage beam on enemies, heal spray on hurt teammates, Fade when nearly dead, Biotic Orb (damage) at enemies, Coalescence on groups. |
|  | `FightAsOrisa(in Player bot, in Player target)` → method | Orisa: Fusion Driver, Fortify when shot at, Javelin Spin up close, Energy Javelin at mid range, Terra Surge on groups. |
|  | `FightAsPharah(in Player bot, in Player target)` → method | Pharah: rockets from the air (hovers), Jump Jet now and then, Concussive Blast up close, Barrage on groups. |
|  | `FightAsReaper(in Player bot, in Player target)` → method | Reaper: shotguns up close, Wraith Form when nearly dead, Death Blossom on groups. |
|  | `FightAsRoadhog(in Player bot, in Player target)` → method | Roadhog: Scrap Gun, Chain Hook at mid range, Pig Pen up close, Take a Breather when hurt, Whole Hog on groups. |
|  | `FightAsSigma(in Player bot, in Player target)` → method | Sigma: Hyperspheres, Kinetic Grasp when shot at, Accretion at mid range, Gravitic Flux on groups. |
|  | `FightAsSoldier76(in Player bot, in Player target)` → method | Soldier: 76: Heavy Pulse Rifle, Helix Rockets, Sprint when far, Biotic Field when hurt, Tactical Visor with targets around. |
|  | `FightAsSojourn(in Player bot, in Player target)` → method | Sojourn: Railgun, charged shots at range, Power Slide now and then, Disruptor Shot, Overclock when charged. |
|  | `FightAsSymmetra(in Player bot, in Player target)` → method | Symmetra: Photon beam up close, orbs at range, Sentry Turrets near targets. |
|  | `FightAsTracer(in Player bot, in Player target)` → method | Tracer: Pulse Pistols up close, Blink to close in, Recall when nearly dead, Pulse Bomb point blank. |
|  | `FightAsWidowmaker(in Player bot, in Player target)` → method | Widowmaker: scoped shots at range, Grappling Hook away from divers, Venom Mine now and then, Infra-Sight when charged. |
|  | `FightAsWinston(in Player bot, in Player target)` → method | Winston: Tesla Cannon up close, Jump Pack onto targets, Barrier Projector when shot at, Primal Rage when hurt. |
|  | `FightAsZarya(in Player bot, in Player target)` → method | Zarya: Particle beam up close, grenades at range, Particle Barrier when shot at, Graviton Surge on groups. |
|  | `FightAsZenyatta(in Player bot, in Player target)` → method | Zenyatta: orbs at range, Orb of Discord on the target, Orb of Harmony on a hurt teammate, Transcendence when hurt. Waits a moment for harmony. |

</details>

<details>
<summary><code>squads/squads.ostw</code> (13): Squads: bots moving together: formations behind a leader, escorting, guarding and patrol routes.</summary>

Give each member a slot number (0, 1, 2...) and call the methods once; positions update on their own.

| | Name | Description |
|---|---|---|
|  | `WedgeSpot(Player leader, Number slot, Number spacing = 2)` → Vector | A wedge (V) behind the leader: slot 0 right, 1 left, 2 further right... |
|  | `LineSpot(Player leader, Number slot, Number spacing = 2)` → Vector | A row beside each other behind the leader. |
|  | `ColumnSpot(Player leader, Number slot, Number spacing = 2)` → Vector | Single file behind the leader. |
|  | `GuardCircleSpot(Vector center, Number slot, Number count, Number radius = 3)` → Vector | Spread around a point (guarding it). |
|  | `PatrolPoint(Vector[] route, Number index)` → Vector | Point number index of a patrol route, looping. |
|  | `PatrolPointBackAndForth(Vector[] route, Number index)` → Vector | Point number index of a patrol route, walking back and forth instead of looping. |
|  | `IsAtSpot(Player member, Vector spot, Number radius = 1.5)` → Boolean | The member is at (or close to) a spot. |
| ⚠ | `SquadMembersNear(Player leader, Number radius = 15)` → Player[] | Living teammates near the leader. |
|  | `FollowSpot(in Player member, in Vector spot)` → method | Keeps a bot walking to a formation spot (pass WedgeSpot(leader, slot) and it follows the leader), slowing as it arrives. |
|  | `FaceLikeLeader(in Player member, in Player leader)` → method | Keeps a bot facing the way the leader faces. |
|  | `Escort(in Player member, in Player vip, in Number distance = 3, in Number side = 1)` → method | Keeps a bot beside a player (side 1 right, -1 left), escorting them. |
|  | `PatrolStep(ref Number index, in Player member, in Vector[] route, in Number radius = 1.5)` → method | One patrol step (call it every second or so): walks to the current point, then on to the next. index is a variable of yours. |
|  | `GuardPost(in Player member, in Vector post, in Number leash = 10)` → method | Walks a bot back to its post when it wanders more than leash meters away. |

</details>

### Camera, HUD and story

<details>
<summary><code>camera/camera.ostw</code> (16): Camera: third person (with wall checks), top-down, orbiting.</summary>

Macros give camera spots; methods start the camera. No variables.  
Stop any of these with StopCamera(player).

| | Name | Description |
|---|---|---|
|  | `ThirdPersonWantedEye(Player player = EventPlayer(), Number distance = 4, Number height = 0.5, Number side = 0.8)` → Vector | Where a third-person camera wants to be: behind the player's eyes, a bit up and over the shoulder. |
|  | `ThirdPersonEye(Player player = EventPlayer(), Number distance = 4, Number height = 0.5, Number side = 0.8)` → Vector | The third-person camera spot, pulled in so it never goes through walls. |
|  | `ThirdPersonLookAt(Player player = EventPlayer(), Number range = 100)` → Vector | Where the third-person camera looks: exactly what the crosshair is on, so shots still go where you aim. |
|  | `StartThirdPersonCamera(in Player player = EventPlayer(), in Number distance = 4, in Number height = 0.5, in Number side = 0.8, in Number blendSpeed = 20)` → method | Starts an over-the-shoulder third-person camera. blendSpeed smooths the camera (0 = snap). |
|  | `TopDownEye(Vector center, Number height = 30)` → Vector | Straight above center. |
|  | `TopDownLookAt(Vector center, Vector screenUp = Forward())` → Vector | Looking straight down at center. screenUp is the world direction that points up on screen. |
|  | `StartTopDownCamera(in Player player, in Vector center, in Number height = 30, in Vector screenUp = Forward())` → method | Starts a fixed top-down camera over center (top-down and arcade modes). |
|  | `StartFollowingTopDownCamera(in Player player = EventPlayer(), in Number height = 20, in Number blendSpeed = 10)` → method | Starts a top-down camera that follows the player. |
|  | `OrbitEye(Vector center, Number radius = 15, Number height = 8, Number secondsPerLap = 20)` → Vector | A camera spot circling center once every secondsPerLap, height meters up. |
|  | `StartOrbitCamera(in Player player, in Vector center, in Number radius = 15, in Number height = 8, in Number secondsPerLap = 20)` → method | Starts a slow cinematic orbit around center (lobbies, victory screens, spectators). |
|  | `CameraShakeOffset(Number strength = 0.15, Number speed = 25)` → Vector | A shaky offset for the camera (explosions, earthquakes): add it to a camera's eye and look spots. |
|  | `SideScrollEye(Player player = EventPlayer(), Number distance = 12, Vector side = Left(), Number height = 1)` → Vector | The eye for a side-scrolling camera: distance meters off to side of the player. |
|  | `IsometricEye(Player player = EventPlayer(), Number distance = 20, Number yaw = 45, Number pitch = 35)` → Vector | The eye for an isometric camera: up and back at a fixed angle. |
|  | `ShakeCamera(in Player player, in Number strength = 0.15, in Number seconds = 0.5)` → method | Shakes the player's view for seconds, then gives it back. Waits. |
|  | `StartSideScrollCamera(in Player player, in Number distance = 12, in Vector side = Left(), in Number height = 1)` → method | A side-scrolling camera following the player (pair it with SnapToPlane). |
|  | `StartIsometricCamera(in Player player, in Number distance = 20, in Number yaw = 45, in Number pitch = 35)` → method | An isometric camera following the player. |

</details>

<details>
<summary><code>camera/cutscene.ostw</code> (12): Cutscenes: camera shots around players, smooth camera moves, and locking players while a scene plays.</summary>

The moves wait, so run them in a rule that can wait.

| | Name | Description |
|---|---|---|
|  | `OverShoulderShot(Player player, Number side = 0.8, Number distance = 2.5)` → Vector | Behind and to the side of a player's head. |
|  | `FaceShot(Player player, Number distance = 3)` → Vector | In front of a player, looking back at their face. |
|  | `LowAngleShot(Player player, Number distance = 4)` → Vector | Low in front of a player, looking up at them (heroic). |
|  | `TwoShotEye(Player first, Player second, Number distance = 6)` → Vector | To the side of two players, seeing both (conversations, duels). |
|  | `TwoShotLookAt(Player first, Player second)` → Vector | Where a two-shot looks: between the two. |
|  | `HoldShot(in Any viewer, in Vector eye, in Vector lookAt, in Number seconds = 2)` → method | Holds a still shot for seconds. |
|  | `PanCamera(in Any viewer, in Vector fromEye, in Vector toEye, in Vector lookAt, in Number seconds = 3)` → method | Moves the camera from one spot to another over seconds while looking at lookAt, easing in and out. |
|  | `LookAcross(in Any viewer, in Vector eye, in Vector fromLook, in Vector toLook, in Number seconds = 3)` → method | Keeps the camera still while its target slides from one spot to another (a slow look across a scene). |
|  | `CircleCameraAround(in Any viewer, in Vector center, in Number radius = 8, in Number height = 3, in Number seconds = 4, in Number degrees = 180, in Number startDegrees = 0)` → method | Circles around center by degrees over seconds, starting from startDegrees. |
|  | `ShowTitleCard(in Any viewer, in String title, in String subtitle, in Number seconds = 3)` → method | A title card: big title, small subtitle, held for seconds. |
|  | `BeginCutscene(in Any players)` → method | Freezes players for a scene: no moving or shooting, no HUD. |
|  | `EndCutscene(in Any players)` → method | Gives control back after a scene and returns the camera. |

</details>

<details>
<summary><code>spectate/spectate.ostw</code> (8): Spectate: death cameras, killcams, following other players, and overviews.</summary>

Cameras that last a while wait, so run them in a rule that can wait (a Player Died rule works).

| | Name | Description |
|---|---|---|
|  | `NextLivingToSpectate(Player current, Team team = Team.All)` → Player | The next living player of team after current (cycling who you spectate). |
|  | `SpectatePlayer(in Player viewer, in Player target, in Number distance = 4)` → method | Follows a player from behind (third person, never through walls). |
|  | `SpectateKiller(in Player victim, in Player killer, in Number seconds = 3)` → method | Death camera: from where the victim died, looks at their killer for seconds. Waits. |
|  | `ShowKillcam(in Player victim, in Player killer, in Number seconds = 3)` → method | Killcam: over the killer's shoulder for seconds. Waits. |
|  | `SpectateRandomLiving(ref Any target, in Player viewer, in Team team = Team.All)` → method | Follows a random living player of team other than the viewer (dead players in elimination modes). target is a variable of yours. |
|  | `ShowOverview(in Any viewers, in Vector center, in Number radius = 25, in Number height = 15)` → method | A slow overview circling a spot (between rounds, after the match). |
|  | `StopSpectating(in Any viewers)` → method | Gives the camera back. |
|  | `AllowSpectatingAll(in Any players, in Boolean allowed = true)` → method | Lets dead players spectate everyone (not just teammates), or stops it. |

</details>

<details>
<summary><code>ui/ui.ostw</code> (11): UI: in-world text and icons stuck to the player's screen, menus you aim at, and timing bars (skill checks, power meters).</summary>

Macros only.

| | Name | Description |
|---|---|---|
|  | `SpotOnScreen(Player player, Number right, Number up, Number distance = 3)` → Vector | The world spot that shows at (right, up) on the player's screen, distance meters in front of their eyes. right/up are meters at that distance (at distance 3, right 1 is about a quarter of the screen over). Wrap it in UpdateEveryFrame(...) for in-world text, icons and effects that stick to the screen. |
| ⚠ | `LookedAtSpot(Player player, Vector[] spots, Number maxDegrees = 10)` → Vector | Which of these spots the player is looking at (closest to the crosshair, within maxDegrees), or null. |
| ⚠ | `LookedAtIndex(Player player, Vector[] spots, Number maxDegrees = 10)` → Number | Its index in spots, or -1. |
|  | `CursorFromFacing(Player player, Number openYaw, Number openPitch, Number sensitivity = 0.05)` → Vector | A 2D cursor from how far the player has turned since the menu opened: Vector(x, y, 0), x to the right, y up. Save HorizontalFacingAngleOf and VerticalFacingAngleOf when the menu opens and pass them in. If it moves the wrong way on an axis, give that a negative sensitivity. |
|  | `IsCursorOver(Vector cursor, Vector center, Vector halfSize)` → Boolean | The cursor is over a button centered at center with halfSize = Vector(half width, half height, 0). |
|  | `ListIndexAt(Number cursorY, Number topY, Number itemHeight, Number count)` → Number | The item a vertical list's cursor is on: the list starts at topY going down, itemHeight apart. |
|  | `BouncingMeter(Number startTime, Number secondsPerSweep = 1)` → Number | A needle sweeping 0 -> 1 -> 0, one sweep per secondsPerSweep (power meters, golf swings). |
|  | `LoopingMeter(Number startTime, Number secondsPerLap = 1.2)` → Number | A needle going 0 -> 1 and starting over (skill-check dials). |
|  | `IsNeedleInZone(Number needle, Number zoneStart, Number zoneSize)` → Boolean | The needle is inside the target zone that starts at zoneStart and is zoneSize wide (0 to 1). |
|  | `MeterText(Number needle, Number length = 21)` → String | "---------&#124;---------": a text meter with the needle as "&#124;" (length up to 21 characters). |
|  | `SpinnerIndex(Number startTime, Number seconds, Number count, Number finalIndex, Number ticks = 30)` → Number | A slot-machine style index that ticks through count items, slowing to a stop after seconds (hero spinners, prize wheels). finalIndex is where it lands; save a random one when the spin starts. |

</details>

<details>
<summary><code>hud/text.ostw</code> (44): Text: numbers and values turned into display text for HUDs, messages and in-world text.</summary>

Macros only. Overwatch has no padding or number formatting, so these build it from small conditions.  
Only plain characters are used: symbols outside Overwatch's font show up as empty squares.

| | Name | Description |
|---|---|---|
|  | `TimeText(Number seconds)` → String | "1:05" from 65 seconds (anything below 0 shows 0:00). |
|  | `CountdownText(Number secondsLeft)` → String | A countdown that rounds up like real game timers: shows 1:00 until a full second has passed. |
|  | `TimeLeftText(Number endTime)` → String | The time left until a TotalTimeElapsed() timestamp, as a countdown: TimeLeftText(roundEndsAt). |
|  | `StopwatchText(Number seconds)` → String | "1:05.3" with tenths of a second (race times, best laps). |
|  | `SignedText(Number value)` → String | "+3", "-2" or "0". |
|  | `ScoreToParText(Number strokesOverPar)` → String | Golf-style score against par: "E" for even, else "+2" or "-1". |
|  | `ZeroPaddedText(Number value, Number digits = 2)` → String | "007" from 7 with 3 digits (whole numbers below 10 ^ digits, digits up to 7). The trick: add 10 ^ digits, drop the leading 1. |
|  | `DecimalText(Number value, Number decimals = 2)` → String | Always shows exactly that many decimals, rounded: DecimalText(3.1, 2) = "3.10", DecimalText(-0.456, 1) = "-0.5". |
|  | `PluralText(Number count, String singular, String plural)` → String | "1 coin" or "3 coins". |
|  | `OrdinalText(Number position)` → String | "1st", "2nd", "3rd", "4th", "11th", "22nd"... |
|  | `PercentText(Number fraction)` → String | "75%" from 0.75. |
|  | `OutOfText(Number current, Number total)` → String | "3/10". |
|  | `MetersText(Number meters)` → String | "12m" (rounded meters). |
|  | `SpeedText(Number metersPerSecond)` → String | "8.5 m/s". |
|  | `CooldownReadyText(Number secondsLeft)` → String | "Ready" or "3.2s" for an ability or item cooldown. |
|  | `HealthText(Player player = EventPlayer())` → String | "150/200" health. |
|  | `HexDigitText(Number value, Number place)` → String | One hex digit of value: the one for place (1, 16, 256, 4096, 65536 or 1048576). Used by HexText. |
|  | `HexText(Number value, Number digits = 2)` → String | A whole number from 0 to 16777215 as hex, zero padded to digits (1 to 6): HexText(255) = "FF", HexText(4095, 4) = "0FFF". |
|  | `HexCharValue(String hex, Number indexFromRight)` → Number | The value of the hex character indexFromRight places from the end of hex (0-9, A-F or a-f), or 0 past its start. Used by HexToNumber. |
|  | `HexToNumber(String hex)` → Number | A hex number (up to 6 digits, upper or lower case) as a number: HexToNumber("FF") = 255. Pass a variable: hex is read 18 times. |
|  | `TypewriterText(String text, Number startTime, Number charactersPerSecond = 30)` → String | Text that types itself out from startTime (a TotalTimeElapsed() timestamp), for dialogue boxes. |
|  | `NewLinesText(Number count)` → String | count empty lines (up to 20), to push HUD text further down the screen. |
|  | `HealthBarText(Player player = EventPlayer(), Number length = 10)` → String | A text health bar for over-head in-world text ("&#124;&#124;&#124;&#124;&#124;&#124;...."). |
|  | `AltFontText(Any text)` → String | text in Overwatch's other font: wrapped in invisible line-separator characters (U+2028), which switch the font. |
|  | `StringReplaceTwo(String text, String find1, String replace1, String find2, String replace2)` → String | text with two replacements made: every find1 becomes replace1, then every find2 becomes replace2. |
|  | `OnOffText(Boolean condition)` → String | "ON" or "OFF". |
|  | `YesNoText(Boolean condition)` → String | "Yes" or "No". |
|  | `BarText(Number fraction, Number length = 10)` → String | A text progress bar like "&#124;&#124;&#124;&#124;&#124;&#124;....". fraction is 0 to 1, length is up to 20 characters. |
|  | `PadRightText(String text, Number width)` → String | text with spaces after it up to width characters (lines up columns; width up to 30). |
|  | `PadLeftText(String text, Number width)` → String | text with spaces before it up to width characters. |
|  | `CenteredText(String text, Number width)` → String | text centered in width characters. |
|  | `TwoLinesText(String first, String second)` → String | Two lines. |
|  | `ThreeLinesText(String first, String second, String third)` → String | Three lines. |
|  | `ListLineText(Any[] array, Number index)` → String | "\n" and array[index] when the array is that long, or nothing. Used by ListText. |
|  | `ListText(Any[] array)` → String | array's values one per line, up to 15 ("Ana\nMercy\nLucio"). Pass a variable: the array is read about 30 times. |
|  | `ThousandsText(Number value)` → String | "12,345" (whole numbers below a million). |
|  | `ShortNumberText(Number value)` → String | "950", "1.2k", "3.4M". |
|  | `HoursMinutesSecondsText(Number seconds)` → String | "1:02:03" (hours, minutes, seconds). |
|  | `RankLineText(Number rank, Any name, Number score)` → String | "1. Name  120" for leaderboards. |
|  | `CompassHeadingText(Player player = EventPlayer())` → String | The compass heading the player faces: "N", "NE"... (N is the map's +Z direction). |
|  | `DirectionArrowText(Player player, Vector target)` → String | "^", "&lt;", ">" or "v": which way to turn to face a spot (HUD arrows toward objectives). |
|  | `DistanceToText(Player player, Vector target)` → String | "25m" from the player to a spot. |
|  | `LoadingDotsText(String text = "Loading", Number secondsPerDot = 0.4)` → String | "Loading", "Loading.", "Loading.." , "Loading..." animated (waiting screens). |
|  | `BlinkingText(String text, Number secondsPerBlink = 0.5)` → String | text that blinks on and off (warnings). |

</details>

<details>
<summary><code>hud/colors.ostw</code> (13): Colors: team colors, health gradients, warning timers, blinking, rainbow and custom RgbColor.</summary>

Macros only. Custom colors use 0-255 per channel.  
Tip: keep custom colors as Vector(red, green, blue) so they fit in arrays and can be faded.

| | Name | Description |
|---|---|---|
|  | `RgbColor(Number red, Number green, Number blue)` → Color | A custom color from red, green, blue (0-255). |
|  | `RgbaColor(Number red, Number green, Number blue, Number alpha)` → Color | A custom color with alpha (0 = see-through, 255 = solid). |
|  | `ColorFromVector(Vector rgb, Number alpha = 255)` → Color | A color stored as Vector(red, green, blue). |
|  | `FadedColor(Vector fromRGB, Vector toRGB, Number t)` → Color | Fades from one Vector(red, green, blue) color to another, t = 0 to 1. |
|  | `GrayColor(Number brightness)` → Color | Black (0) to white (1). |
|  | `TeamColor(Team team)` → Color | The team's own color, white for free-for-all. |
|  | `PlayerTeamColor(Player player = EventPlayer())` → Color | The color of the player's team. |
|  | `HealthColor(Number fraction)` → Color | Green when full, yellow at half, red when empty (smooth). fraction = 0 to 1. |
|  | `PlayerHealthColor(Player player = EventPlayer())` → Color | Green to red by the player's health. |
|  | `TimeLeftColor(Number secondsLeft, Number warnAt = 30, Number dangerAt = 10)` → Color | White normally, yellow from warnAt seconds left, red from dangerAt (timers). |
|  | `BlinkingColor(Color colorA, Color colorB = Color.White, Number secondsPerBlink = 0.5)` → Color | Flips between two colors (warnings, "pick me" items). |
|  | `RainbowColor(Number secondsPerCycle = 3, Number offsetDegrees = 0)` → Color | Cycles through every hue once per secondsPerCycle. |
|  | `PulsingColor(Vector rgb, Number secondsPerPulse = 1)` → Color | Pulses a Vector(red, green, blue) color between 60% and full brightness (glows, pickups). |

</details>

<details>
<summary><code>hud/hud.ostw</code> (14): HUD: one-line HUD text, titles, progress bars, timers, in-world text and icons.</summary>

Methods with "in" parameters: no variables, and anything you pass stays live  
(the HUD re-evaluates it like normal workshop HUD text).  
To remove one later, save LastTextID() (or LastCreatedEntity() for icons) right after the call.

| | Name | Description |
|---|---|---|
|  | `CreateHeaderHudText(in Any visibleTo, in String text, Location location = Location.Top, in Number sortOrder = 0, in Color color = Color.White)` → method | Big header text. |
|  | `CreateLineHudText(in Any visibleTo, in String text, Location location = Location.Left, in Number sortOrder = 0, in Color color = Color.White)` → method | Normal-size text. |
|  | `CreateSmallHudText(in Any visibleTo, in String text, Location location = Location.Left, in Number sortOrder = 0, in Color color = Color.White)` → method | Small text. |
|  | `CreateTitleHudText(in Any visibleTo, in String title, in String subtitle, Location location = Location.Top, in Number sortOrder = 0, in Color titleColor = Color.White, in Color subtitleColor = Color.White)` → method | A big title with a small line under it. |
|  | `CreateButtonHintHudText(in Any visibleTo, in Button button, in String action, Location location = Location.Right, in Number sortOrder = 0)` → method | "Press F to open the door", with the player's own keybind (each viewer sees their own key). |
|  | `CreateProgressBarHud(in Any visibleTo, in Number value, in String text, Location location = Location.Top, in Number sortOrder = 0, in Color color = Color.White)` → method | A progress bar. value is 0 to 100. |
|  | `CreateTimerHud(in Any visibleTo, in Number endTime, in String label = "Time left", Location location = Location.Top, in Number sortOrder = 0)` → method | "Time left: 1:05" counting down to a TotalTimeElapsed() timestamp; turns yellow at 30 seconds and red at 10. |
|  | `CreateWorldText(in Any visibleTo, in String text, in Vector position, in Number scale = 1.5, in Color color = Color.White)` → method | Text floating at a spot. |
|  | `CreateTextOverHead(in Any visibleTo, in String text, in Player player, in Number scale = 1.5, in Color color = Color.White)` → method | Text floating above a player's head, following them smoothly. |
|  | `CreateWorldMarker(in Any visibleTo, in Vector position, Icon icon = Icon.ArrowDown, in Color color = Color.White, in Boolean showOffscreen = true)` → method | An icon at a spot, shown at the screen edge when it's off screen (objectives, pickups). |
|  | `ShowFloatingText(ref Any textId, in Any visibleTo, in String text, in Vector position, in Number seconds = 1.5, in Color color = Color.White, in Number riseSpeed = 1)` → method | Text that floats up from a spot and disappears after seconds (damage numbers, "+100", pickups). textId is a variable of yours that holds the text while it shows. Waits, so call it in a rule that can wait (or async). |
|  | `ShowCountdown321(in Any visibleTo, in String finalText = "GO!")` → method | Big "3", "2", "1", "GO!" one second apart (waits 3 seconds, so call it in a rule that can wait). |
|  | `CreateCompassHud(in Player viewer, in Number sortOrder = -40)` → method | A compass at the top of the player's screen: the heading they face. |
|  | `CreateObjectiveMarker(in Any viewers, in Vector position, in String label, in Color color = Color.Yellow, Icon icon = Icon.ArrowDown)` → method | An objective marker: an icon on the spot and a label showing each viewer their own distance to it. |

</details>

<details>
<summary><code>hud/layout.ostw</code> (8): Layout: ready-made HUD blocks built from several HUD texts: menus, scoreboards, stat bars, player cards, controls lists and spacers.</summary>

Everything you pass stays live, so a menu follows your selected index variable.

| | Name | Description |
|---|---|---|
|  | `CreateMenuHud(in Any viewer, in String title, in String[] options, in Number selected, Location location = Location.Right, in Number sortStart = 0)` → method | A menu of up to 6 options with the selected one marked and yellow (point selected at a variable you change with buttons). 7 texts. |
|  | `CreateScoreboardHud(in Any viewer, in Player[] players = AllPlayers(Team.All), in String title = "Scores", Location location = Location.Right, in Number sortStart = 20)` → method | A live top-5 scoreboard: a title and "1. Name  12" lines, best first. 6 texts. |
|  | `CreateTeamScoresHud(in Any viewer = AllPlayers(Team.All), Location location = Location.Top, in Number sortOrder = -20)` → method | "Team 1  3 - 2  Team 2" at the top, in team colors. |
|  | `CreateStatBarHud(in Any viewer, in String label, in Number value, in Number maximum, in Color color = Color.SkyBlue, Location location = Location.Left, in Number sortOrder = 0)` → method | A labelled bar: "Shield  60/100". |
|  | `CreateTimerBarHud(in Any viewer, in Number endTime, in Number totalSeconds, in String label = "Time", Location location = Location.Top, in Number sortOrder = -15)` → method | A bar draining from full to empty until endTime (a TotalTimeElapsed() timestamp), with the time left. |
|  | `CreatePlayerCardHud(in Any viewer, in Player player, Location location = Location.Left, in Number sortOrder = 0)` → method | A player card: hero icon and name, health under it, in their team's color. |
|  | `CreateControlsHud(in Any viewer, in Button button1, in String action1, in Button button2, in String action2, in Button button3, in String action3, Location location = Location.Right, in Number sortStart = 40)` → method | Up to three control hints in a block: "Interact  open the door". |
|  | `CreateSpacerHud(in Any viewer, in Number lines = 3, Location location = Location.Top, in Number sortOrder = 0)` → method | Empty lines that push the HUD texts after it down. |

</details>

<details>
<summary><code>hud/richtext.ostw</code> (17): Rich text: colored words and game textures (icons) inside any HUD text, message or in-world text.</summary>

Overwatch's text supports tags like &lt;fgFF0000FF> (color) and &lt;tx...> (texture), but custom strings  
can't contain the "&lt;" character. This uses the "TX" trick (by Zezombye): a dummy bot's forced name hands back a "&lt;".  
  
Setup, once at the start of the game (needs one free dummy bot slot for a moment):  
&nbsp;&nbsp;&nbsp;&nbsp;globalvar define bracket;  
&nbsp;&nbsp;&nbsp;&nbsp;rule: "Rich text" { SetUpRichText(bracket); }  
Then:  SmallMessage(EventPlayer(), &lt;"&lt;0> wins!", ColoredText(bracket, "FFD700FF", "Gold")>);  
Colors are hex RRGGBBAA, e.g. "FF0000FF" red, "00FF00FF" green, "FFFFFF80" half-see-through white.

| | Name | Description |
|---|---|---|
|  | `SetUpRichText(ref Any bracket)` → method | Fills bracket with the "&lt;" character. Spawns a dummy bot for an instant and removes it again. |
|  | `ColorTag(Any bracket, String hexRGBA)` → String | Starts coloring everything after it. hexRGBA like "FF0000FF". |
|  | `ColoredText(Any bracket, String hexRGBA, String text)` → String | Text in a color, then back to white. |
|  | `TextureTag(Any bracket, String textureId)` → String | A game texture by its id, e.g. TextureTag(bracket, "0C0000000002A9FA"). Ids from the examples: C00000000004783, 0C0000000002A9FA, 0C0000000002A9F5, 0C0000000002E11D, 0C00000000017112, 0C0000000000906E. |
|  | `RedText(Any bracket, String text)` → String | Red text. |
|  | `GreenText(Any bracket, String text)` → String | Green text. |
|  | `BlueText(Any bracket, String text)` → String | Blue text. |
|  | `YellowText(Any bracket, String text)` → String | Yellow text. |
|  | `OrangeText(Any bracket, String text)` → String | Orange text. |
|  | `PurpleText(Any bracket, String text)` → String | Purple text. |
|  | `GrayText(Any bracket, String text)` → String | Gray text. |
|  | `RarityText(Any bracket, Number rarity, String text)` → String | text in its loot rarity's color (0 Common white, 1 Uncommon green, 2 Rare blue, 3 Epic purple, 4 Legendary orange). |
|  | `ColoredTeamName(Any bracket, Player player)` → String | The player's name in their team's color (blue Team 1, red Team 2, white free-for-all). |
|  | `ColoredHealthNumber(Any bracket, Player player)` → String | The player's health number, green / yellow / red by how hurt they are. |
|  | `KeyHintText(Any bracket, Button button, String action)` → String | "[F] open the door" with the key in yellow. |
|  | `DamageNumberText(Any bracket, Number amount)` → String | A red damage number: "-50". |
|  | `HealNumberText(Any bracket, Number amount)` → String | A green healing number: "+50". |

</details>

<details>
<summary><code>hud/feed.ostw</code> (6): Feed: kill feed lines and announcements (first blood, eliminations with hero and ability icons).</summary>

| | Name | Description |
|---|---|---|
|  | `KillFeedText(Player killer, Player victim)` → String | "[hero] Killer  >  [hero] Victim". |
|  | `KillFeedTextWithAbility(Player killer, Player victim, Button ability)` → String | "[hero] Killer [ability] [hero] Victim" (use EventAbility() in a final blow rule for the ability). |
|  | `HeadshotText(Boolean critical)` → String | "Headshot!" or "" (use EventWasCriticalHit() in a damage rule). |
|  | `AnnounceKill(in Player killer, in Player victim)` → method | Tells everyone about a kill. |
|  | `ShowKillFeed(ref Any textId, in Player killer, in Player victim, in Number seconds = 4)` → method | Shows the last kill at the top right for seconds. textId is a variable of yours. Waits. |
|  | `AnnounceFirstBlood(ref Boolean announced, in Player killer)` → method | Announces first blood once per match. announced is a variable of yours. |

</details>

<details>
<summary><code>story/dialogue.ostw</code> (7): Dialogue: speakers' lines that type themselves out, subtitles, choices and waiting for the player.</summary>

Lines that stay on screen wait, so run them in a rule that can wait.

| | Name | Description |
|---|---|---|
|  | `DialogueLine(String speaker, String text)` → String | "Speaker: text". |
|  | `DialogueReadSeconds(String text, Number charactersPerSecond = 40, Number pause = 1.5)` → Number | How long a line takes to type out and read. |
|  | `SayLine(ref Any textId, in Any viewer, in String speaker, in String text, in Number charactersPerSecond = 40, in Color speakerColor = Color.Yellow)` → method | A speaker's line at the top of the screen that types itself out, stays long enough to read, then goes away. textId is a variable of yours. Waits. |
|  | `SayLineOverHead(ref Any textId, in Any viewer, in Player speaker, in String text, in Number charactersPerSecond = 40)` → method | The same as a speech bubble over a speaker's head (NPCs, bots). Waits. |
|  | `ShowSubtitle(in Any viewer, in String speaker, in String text)` → method | A quick one-line subtitle (doesn't wait). |
|  | `AskChoice(ref Any textId, in Any viewer, in String question, in String answerA, in String answerB)` → method | A question with two answers on Primary and Secondary Fire. textId is a variable of yours (destroy it when they answer). |
|  | `WaitForInteract(in Player viewer, in Number timeout = 30)` → method | Waits until the viewer presses Interact (or timeout seconds), to step through a conversation. Waits. |

</details>

### Effects

<details>
<summary><code>effects/effects.ostw</code> (19): Effects: one-shot explosions, rings and sounds, plus lasting rings, beams, auras and outlines.</summary>

Methods with "in" parameters: no variables. visibleTo comes last and defaults to everyone.  
To remove a lasting effect later, save LastCreatedEntity() right after the call.

| | Name | Description |
|---|---|---|
|  | `PlayExplosion(in Vector position, in Number radius = 4, in Color color = Color.Orange, in Any visibleTo = AllPlayers(Team.All))` → method | A colored explosion with a boom. |
|  | `PlayBigExplosion(in Vector position, in Number radius = 15, in Any visibleTo = AllPlayers(Team.All))` → method | A huge explosion (D.Va self-destruct blast, shockwave and boom) for bosses and buildings. |
|  | `PlayShockwave(in Vector position, in Number radius = 8, in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | A flat ring blasting outward (landings, stomps, area attacks). |
|  | `PlayPickupFlash(in Vector position, in Color color = Color.Yellow, in Any visibleTo = AllPlayers(Team.All))` → method | A sparkly flash with a happy sound (pickups, points, checkpoints). |
|  | `PlayBadFlash(in Vector position, in Color color = Color.Purple, in Any visibleTo = AllPlayers(Team.All))` → method | A dark flash with a bad sound (traps, losing a life). |
|  | `PlayHitSound(in Player player = EventPlayer())` → method | A hit-marker sound only this player hears. |
|  | `PlayDingSound(in Player player = EventPlayer())` → method | A "ding" only this player hears (perfect timing, combo, score). |
|  | `PlayFireworks(in Vector position, in Any visibleTo = AllPlayers(Team.All))` → method | Five colorful bursts above a spot over about 1.5 seconds (wins, records). Waits, so call it in a rule that can wait. |
|  | `TeleportWithEffects(in Player player, in Vector position)` → method | Teleports a player with a vanish effect where they were and a reappear effect where they land. |
|  | `CreateRingEffect(in Vector position, in Number radius, in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | A ring on the ground (zones, capture points, arena edges). |
|  | `CreateSphereEffect(in Vector position, in Number radius, in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | A see-through sphere (bubbles, danger zones). |
|  | `CreateLightPillar(in Vector position, in Number radius = 1, in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | A tall beam of light (objectives, goals, holes in golf). |
|  | `CreateAura(in Player player, in Color color = Color.Yellow, in Number radius = 1, in Any visibleTo = AllPlayers(Team.All))` → method | A glowing aura that follows a player (power-ups, "it" player, boss). |
|  | `CreateBeamBetween(in Any from, in Any to, in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | A beam between two spots or players (links, tethers, lasers). |
|  | `OutlinePlayers(in Any players, in Any viewers, in Color color = Color.Red)` → method | Outlines players through walls for viewers (seekers, bosses, teammates in a dark map). |
|  | `PlayConfetti(in Vector position, in Any visibleTo = AllPlayers(Team.All))` → method | A burst of colored confetti (wins, birthdays, records). |
|  | `PlayDust(in Vector position, in Number radius = 1.5, in Any visibleTo = AllPlayers(Team.All))` → method | A puff of dust (landings, things hitting the ground). |
|  | `PlaySparks(in Vector position, in Color color = Color.Orange, in Any visibleTo = AllPlayers(Team.All))` → method | Sparks with a hit sound (metal hits, ricochets). |
|  | `PlayShieldBreak(in Player player, in Any visibleTo = AllPlayers(Team.All))` → method | A shield or armor breaking on a player. |

</details>

<details>
<summary><code>effects/shapes.ostw</code> (19): Shapes: lines, polygons, boxes, arrows, stars and live 7-segment numbers drawn with beam effects.</summary>

Every beam is one effect (Overwatch allows 128 effects at once), so the beam count is in each comment.  
Positions stay live: pass PositionOf(player) and the shape follows them. Flat shapes lie on the ground;  
turnDegrees spins them. Each shape pastes its position into every beam, so pass a variable (not a big lookup like  
CurrentMapCenter()) or the rule can blow past Overwatch's element limit. To remove one later, save LastCreatedEntity() after each beam (or use DestroyAllEffects).

| | Name | Description |
|---|---|---|
|  | `PolygonCorner(Vector center, Number radius, Number corner, Number corners, Number turnDegrees = 0)` → Vector | Corner number corner of a flat polygon with corners corners around center. |
|  | `UprightPoint(Vector origin, Vector facing, Number x, Number y)` → Vector | A spot on an upright shape facing facing: x to the right and y up, as seen by someone looking at its face. |
|  | `DrawLine(in Any from, in Any to, in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | One beam from one spot (or player) to another. |
|  | `DrawTriangle(in Vector center, in Number radius, in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All), in Number turnDegrees = 0)` → method | A flat triangle (3 beams). |
|  | `DrawSquare(in Vector center, in Number radius, in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All), in Number turnDegrees = 45)` → method | A flat square, radius from the center to a corner (4 beams). |
|  | `DrawHexagon(in Vector center, in Number radius, in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All), in Number turnDegrees = 0)` → method | A flat hexagon (6 beams). |
|  | `DrawCircle(in Vector center, in Number radius, in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | A flat circle made of 12 beams (a ring you can see from the side, unlike the Ring effect). |
|  | `DrawStar(in Vector center, in Number radius, in Color color = Color.Yellow, in Any visibleTo = AllPlayers(Team.All), in Number turnDegrees = 0)` → method | A flat five-point star (5 beams). |
|  | `DrawCross(in Vector center, in Number size = 1, in Color color = Color.Red, in Any visibleTo = AllPlayers(Team.All))` → method | A flat X (2 beams). |
|  | `DrawPlus(in Vector center, in Number size = 1, in Color color = Color.Green, in Any visibleTo = AllPlayers(Team.All))` → method | A flat + (2 beams). |
|  | `DrawArrow(in Vector from, in Vector to, in Number headSize = 1, in Color color = Color.Yellow, in Any visibleTo = AllPlayers(Team.All))` → method | An arrow from one spot to another with a head (3 beams). |
|  | `DrawRectangle(in Vector corner1, in Vector corner2, in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | The flat outline of a rectangle between two corners, at the height of corner1 (4 beams). |
|  | `DrawBox(in Vector corner1, in Vector corner2, in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | Every edge of a box between two opposite corners (12 beams). |
|  | `DrawUprightRing(in Vector center, in Vector facing, in Number radius = 2, in Color color = Color.SkyBlue, in Any visibleTo = AllPlayers(Team.All))` → method | An upright ring facing facing, like a portal or a hoop (12 beams). |
|  | `DrawDigit(in Vector position, in Number digit, in Number height = 1, in Vector facing = Forward(), in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | One upright 7-segment digit, live: change digit and the right segments show (7 beams). position is its bottom-left corner, facing the way its face points (toward the people reading it). |
|  | `DrawNumber(in Vector position, in Number number, in Number height = 1, in Vector facing = Forward(), in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | A live number from 0 to 999 as 7-segment digits (scoreboards, timers in the world). No leading zeros (21 beams). |
|  | `SegmentCharacterIndex(String character)` → Number | The 7-segment shape number for a character: digits and the letters A b C d E F H L O P S U r n t y (either case) and "-". Anything else is a blank (27). |
|  | `DrawCharacter(in Vector position, in String character, in Number height = 1, in Vector facing = Forward(), in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | One upright 7-segment character (digit or letter), live (7 beams). position is its bottom-left corner. Each beam shows when the character is in the list of characters that light that segment (either case). |
|  | `DrawWord(in Vector position, in String text, in Number height = 1, in Vector facing = Forward(), in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | Up to 4 upright 7-segment characters, like "GOAL" spelled "60AL" or "PLAY", "HELP", "LOSE" (28 beams). Big: about 20 KB of workshop text (each of its 28 beams checks its character). Give it a rule of its own, or split the word into DrawCharacter calls across rules (each letter: UprightPoint(position, facing, height * 0.75 * n, 0)). |

</details>

<details>
<summary><code>effects/patterns.ostw</code> (10): Patterns: lasting animated effects (orbiting orbs, pulses, beacons, radar sweeps, spirals) and attack telegraphs.</summary>

All animate on their own from TotalTimeElapsed(): no loops or variables, except telegraphs (they remove themselves).

| | Name | Description |
|---|---|---|
|  | `CreateOrbitingOrbs(in Any center, in Number radius = 1.5, in Number secondsPerLap = 2, in Color color = Color.Yellow, in Any visibleTo = AllPlayers(Team.All))` → method | Four orbs circling center (pickups, buffs, shrines). 4 effects. |
|  | `CreateBobbingOrb(in Vector position, in Number size = 0.5, in Number bobHeight = 0.4, in Number secondsPerBob = 1.5, in Color color = Color.Yellow, in Any visibleTo = AllPlayers(Team.All))` → method | An orb bobbing up and down (floating pickups). |
|  | `CreatePulsingSphere(in Any center, in Number minRadius = 1, in Number maxRadius = 2, in Number secondsPerPulse = 1.5, in Color color = Color.Red, in Any visibleTo = AllPlayers(Team.All))` → method | A see-through sphere that grows and shrinks. |
|  | `CreatePulsingRing(in Any center, in Number minRadius = 1, in Number maxRadius = 3, in Number secondsPerPulse = 1.5, in Color color = Color.White, in Any visibleTo = AllPlayers(Team.All))` → method | A ring on the ground that grows and shrinks. |
|  | `CreateBeacon(in Vector position, in Color color = Color.SkyBlue, in Any visibleTo = AllPlayers(Team.All))` → method | A beacon: a light beam with a pulsing ring around it (objectives, goals). 2 effects. |
|  | `CreateRainbowRing(in Any center, in Number radius = 3, in Number secondsPerCycle = 3, in Any visibleTo = AllPlayers(Team.All))` → method | A ring cycling through every color. |
|  | `CreateSparkles(in Player player, in Color color = Color.Yellow, in Number radius = 1, in Any visibleTo = AllPlayers(Team.All))` → method | Sparkles that follow a player (power-ups, VIPs). |
|  | `CreateRadarSweep(in Vector center, in Number radius = 6, in Number secondsPerLap = 3, in Color color = Color.Green, in Any visibleTo = AllPlayers(Team.All))` → method | A beam sweeping around center like a radar. |
|  | `CreateSpiral(in Vector baseCenter, in Number radius = 1, in Number height = 3, in Number secondsPerTurn = 1.5, in Color color = Color.Violet, in Any visibleTo = AllPlayers(Team.All))` → method | Three orbs spiralling up and down a column (portals, spawners). 3 effects. |
|  | `ShowTelegraph(ref Any outlineId, ref Any fillId, in Vector center, in Number radius, in Number seconds = 1.5, in Color color = Color.Red, in Any visibleTo = AllPlayers(Team.All))` → method | An attack telegraph: an outline of where it will hit and a ring that fills it over seconds, then both disappear. Hit the players inside right after it returns. outlineId and fillId are variables of yours. Waits. |

</details>

### Building and debugging

<details>
<summary><code>assets/barriers.ostw</code> (10): Barriers: invisible walls for arenas and no-go zones, and drawn walls to show where they are.</summary>

The workshop can't add real collision, so these push or snap players back every time they run;  
put them in a rule that loops (or an Ongoing - Each Player rule with a condition) for a solid wall.

| | Name | Description |
|---|---|---|
|  | `IsOutsideCircle(Vector position, Vector center, Number radius)` → Boolean | Outside a flat circle. |
|  | `IsOutsideBox(Vector position, Vector corner1, Vector corner2)` → Boolean | Outside a box. |
|  | `DistanceOutsideCircle(Vector position, Vector center, Number radius)` → Number | How far past the edge of the circle the position is (0 while inside). |
|  | `PushInsideCircle(in Player player, in Vector center, in Number radius, in Number strength = 8)` → method | Pushes the player back in when they're outside a circular arena. |
|  | `PushOutOfCircle(in Player player, in Vector center, in Number radius, in Number strength = 8)` → method | Pushes the player out when they're inside a circular no-go zone (spawn protection, boss rooms). |
|  | `SnapInsideCircle(in Player player, in Vector center, in Number radius)` → method | Teleports the player back to the edge when they leave a circle. |
|  | `SnapInsideBox(in Player player, in Vector corner1, in Vector corner2)` → method | Teleports the player back inside a box when they leave it (corners in any order). |
|  | `DrawWallLine(in Vector from, in Vector to, in Color color = Color.Red, in Any visibleTo = AllPlayers(Team.All))` → method | A wall line between two spots: beams at the floor and at head height. |
|  | `DrawWallRing(in Vector center, in Number radius, in Color color = Color.Red, in Any visibleTo = AllPlayers(Team.All))` → method | The edge of a circular arena: a ring on the ground. |
|  | `DrawWallBox(in Vector corner1, in Vector corner2, in Color color = Color.Red, in Any visibleTo = AllPlayers(Team.All))` → method | The outline of a box on the floor, at the height of corner1 (4 beams). |

</details>

<details>
<summary><code>dev tools/devtools.ostw</code> (22): Dev tools: see your position, facing, aim spot and server load while building a mode, and log spots to the Workshop Inspector to copy into code.</summary>

Remove the calls (or put them behind a "debug" setting) before publishing.

| | Name | Description |
|---|---|---|
|  | `VectorCodeText(Vector vector)` → String | "Vector(12.35, 1.2, -45.67)": paste-ready text for your code (2 decimals). |
|  | `PositionCodeText(Player player = EventPlayer())` → String | The player's position as paste-ready text. |
|  | `DebugFacingText(Player player = EventPlayer())` → String | "Facing 123.4, pitch -5.2" (horizontal and vertical facing angles). |
|  | `ServerLoadText()` → String | "Server load 40  avg 35  peak 80" (100+ means the server is struggling and the mode may crash). |
|  | `EntityCountText()` → String | "Effects 12  texts 30" (Overwatch caps these at 128 each). |
|  | `DebugSpeedText(Player player = EventPlayer())` → String | "Speed 5.2  flat 5  up 0.1" in meters per second (total, sideways and vertical). |
|  | `DebugAimText(Player player = EventPlayer())` → String | "Aim Vector(...)  normal Vector(...)": the spot under the crosshair and the way that surface faces. |
|  | `ShowPositionHud(in Player player = EventPlayer())` → method | Your position and facing on the left of your screen, live. |
|  | `ShowServerLoadHud(in Any visibleTo = HostPlayer())` → method | Server load and effect/text counts on the right of the screen. |
|  | `ShowDebugHud(in Player player = EventPlayer())` → method | Everything at once for one player: position and facing, aim spot and surface normal, speeds, and server load. |
|  | `ShowAimMarker(in Player player = EventPlayer())` → method | A red dot where you're aiming with its coordinates above it (for placing things). |
|  | `LogPosition(in Player player = EventPlayer())` → method | Logs "PlayerName: Vector(...)" to the Workshop Inspector, ready to copy. |
|  | `LogAimPoint(in Player player = EventPlayer())` → method | Logs the spot you're aiming at. |
|  | `TeleportToAim(in Player player = EventPlayer())` → method | Teleports you to where you're aiming (fast testing). |
|  | `MakeInvincible(in Player player = EventPlayer())` → method | Makes you unkillable while testing. |
|  | `DrawAxes(in Vector position, in Number size = 1)` → method | Draws X (red), Y (green) and Z (blue) axis lines at a spot (3 beams). |
|  | `ShowVelocityBeam(in Player player)` → method | A beam showing the way and speed the player is moving. |
|  | `ShowFacingBeam(in Player player)` → method | A beam showing where the player is facing. |
|  | `MarkSpot(in Vector position, in String label = "", in Color color = Color.Red)` → method | Marks a spot with an orb and a label (debugging positions). |
|  | `WatchValue(in Any viewer, in String label, in Any value, in Number sortOrder = 0)` → method | Shows any value live on screen: "label: value". |
|  | `LogValue(in String label, in Any value)` → method | Logs "label: value" to the Workshop Inspector. |
|  | `ThrowError(in String message, in Player player = EventPlayer())` → method | Stops the rule with an error: logs message to the Workshop Inspector, shows it to player and plays a loud sound. The rest of the rule's actions don't run. The sound is played 5 times because one is quiet even at a huge radius. |

</details>

### Advanced: learning AI, simulation and procedural math

<details>
<summary><code>ai/neural.ostw</code> (27): Neural networks: small feed-forward networks that run in the workshop and can learn while the game runs, by training on examples (backpropagation) or by evolving (copy the best bot's weights with small mutations).</summary>

A layer has up to 8 inputs and up to 8 neurons. Its weights are one flat array with 8 slots per neuron:  
the weight from input i into neuron n is at n * 8 + i (slots past your input count are simply unused).  
Biases are one number per neuron. A network is 2 layers: inputs -> hidden (tanh) -> outputs (tanh, -1 to 1).  
&nbsp;&nbsp;&nbsp;&nbsp;hiddenWeights = RandomWeights(6);  hiddenBiases = ZerosArray(6);      (6 hidden neurons)  
&nbsp;&nbsp;&nbsp;&nbsp;outputWeights = RandomWeights(3);  outputBiases = ZerosArray(3);      (3 outputs)  
&nbsp;&nbsp;&nbsp;&nbsp;RunNetwork(hidden, outputs, inputs, hiddenWeights, hiddenBiases, outputWeights, outputBiases);  
Pass variables as the arrays: the workshop can't put one array function inside another.  
tools/neural_train.py trains the same networks outside the game and prints the weights to paste in.

| | Name | Description |
|---|---|---|
|  | `Sigmoid(Number x)` → Number | S-curve from 0 to 1 (probabilities, on/off decisions). |
|  | `Tanh(Number x)` → Number | S-curve from -1 to 1 (the usual choice for hidden layers and signed outputs). |
|  | `Relu(Number x)` → Number | 0 below zero, x above (fast, but only for hidden layers). |
|  | `LeakyRelu(Number x, Number leak = 0.01)` → Number | ReLU that lets a little through below zero, so neurons can't get stuck at 0. |
|  | `Softsign(Number x)` → Number | A cheap S-curve from -1 to 1 without powers. |
|  | `SigmoidSlope(Number y)` → Number | How steep each activation is at output y (used in training). |
|  | `TanhSlope(Number y)` → Number |  |
|  | `ReluSlope(Number y)` → Number |  |
|  | `NeuronWeightedSum(Number[] inputs, Number[] weights, Number neuron, Number bias)` → Number | One neuron's weighted sum before its activation: its 8 weights times the inputs, plus bias. |
| ⚠ | `TanhLayer(Number[] inputs, Number[] weights, Number[] biases)` → Number[] | A tanh layer's outputs (one per bias). |
| ⚠ | `SigmoidLayer(Number[] inputs, Number[] weights, Number[] biases)` → Number[] | A sigmoid layer's outputs (0 to 1). |
| ⚠ | `ReluLayer(Number[] inputs, Number[] weights, Number[] biases)` → Number[] | A ReLU layer's outputs. |
| ⚠ | `LinearLayer(Number[] inputs, Number[] weights, Number[] biases)` → Number[] | A layer with no activation (raw scores). |
|  | `RunNetwork(ref Number[] hidden, ref Number[] outputs, in Number[] inputs, in Number[] hiddenWeights, in Number[] hiddenBiases, in Number[] outputWeights, in Number[] outputBiases)` → method | Runs the 2-layer network: hidden and outputs are variables of yours that receive each layer's results. |
| ⚠ | `RandomWeights(Number neurons, Number scale = 1)` → Number[] | Random starting weights for a layer of neurons (up to 8): neurons * 8 numbers between -scale and scale. |
| ⚠ | `ZerosArray(Number count)` → Number[] | count zeros (starting biases). |
| ⚠ | `BestOutput(Number[] outputs)` → Number | Which output is biggest (the action the network picks). |
|  | `NetworkError(Number[] outputs, Number[] targets)` → Number | How wrong the outputs are: the average squared difference from targets (up to 8 values; 0 = perfect). |
|  | `ScaledInput(Number value, Number low, Number high)` → Number | A reading squeezed into -1 to 1 from its usual range (networks learn best from small inputs). |
|  | `BackpropSum(Number[] outputWeights, Number[] outputErrors, Number input)` → Number | What the hidden neuron input gets blamed for: the output errors sent back through its weights. |
|  | `TrainNetwork(ref Number[] hidden, ref Number[] outputs, ref Number[] hiddenErrors, ref Number[] outputErrors, ref Number[] hiddenWeights, ref Number[] hiddenBiases, ref Number[] outputWeights, ref Number[] outputBiases, in Number[] inputs, in Number[] targets, in Number rate = 0.2)` → method | Trains the 2-layer network on one example: nudges every weight so the outputs for inputs move toward targets (-1 to 1). rate is how big the nudge is (0.05 to 0.5; 0.2 suits most). hidden, outputs, hiddenErrors and outputErrors are working variables of yours. Repeat over many examples (and many times); NetworkError shows how it's going. |
|  | `TrainLayer(ref Number[] outputs, ref Number[] errors, ref Number[] weights, ref Number[] biases, in Number[] inputs, in Number[] targets, in Number rate = 0.2)` → method | Trains a single tanh layer on one example (cheaper; learns simpler things). outputs and errors are working variables of yours. |
| ⚠ | `MutatedWeights(Number[] weights, Number amount = 0.3, Number mutationChance = 20)` → Number[] | The weights with some of them nudged: each changes with mutationChance percent, by up to amount either way. Give the next bot (or the next round) a mutated copy of the best one's weights. |
| ⚠ | `CrossedWeights(Number[] parentA, Number[] parentB)` → Number[] | Each weight from one parent or the other at random (breeding two good bots). |
| ⚠ | `BlendedWeights(Number[] a, Number[] b, Number t = 0.5)` → Number[] | Every weight t of the way from a to b (0.5 = halfway). |
|  | `BotSenses(Player bot, Player target)` → Number[] | 8 inputs a fighting bot can learn from, each -1 to 1 or 0 to 1: distance to target, target to the right (+) or left (-), how well it's aiming at the target, height difference, its own health, the target's health, whether it sees the target, and how well the target is aiming at it. |
|  | `ActOnNetworkOutputs(in Player bot, in Player target, in Number[] outputs)` → method | Moves a bot from network outputs (-1 to 1): outputs[0] toward (+) or away from (-) the target, outputs[1] strafe right (+) or left (-), outputs[2] above 0 shoots, outputs[3] above 0.5 jumps. Keeps it facing the target. Call it every 0.1 to 0.25 seconds. |

</details>

<details>
<summary><code>ai/learning.ostw</code> (18): Learning: game AI that gets better while people play.</summary>

Q-learning: a table of how good each action is in each situation, learned from rewards (bots that learn which  
tactic works where). Patterns: count what a player does after what, then guess their next move and counter it.  
Bandits: try options, keep score, and pick the winners more often (which attack, route or spawn works best).  
Tables are flat arrays of numbers in variables of yours: make them with CreateLearningTable (keep them under 1000 entries).

| | Name | Description |
|---|---|---|
|  | `CreateLearningTable(ref Number[] table, in Number size, in Number fill = 0)` → method | Fills table with size copies of fill (any size up to 1000: it doubles an 8-long array until it's big enough). For a Q-table, fill it with your biggest reward: untried actions then look good, so bots try everything early on. |
|  | `ValueBand(Number value, Number low, Number high, Number bands)` → Number | Which band a reading falls in, 0 to bands - 1, between low and high (turns distance or health into a small state number). |
|  | `CombinedState2(Number a, Number b, Number bCount)` → Number | One state number from two readings (a from 0 to its count - 1, b from 0 to bCount - 1). |
|  | `CombinedState3(Number a, Number b, Number c, Number bCount, Number cCount)` → Number | One state number from three readings. |
|  | `ActionValue(Number[] table, Number state, Number action, Number actions)` → Number | How good the table thinks action is in state (actions = how many actions there are). |
| ⚠ | `BestActionValue(Number[] table, Number state, Number actions)` → Number | The best value of any action in state. |
| ⚠ | `BestAction(Number[] table, Number state, Number actions)` → Number | The best action in state. |
| ⚠ | `ChosenAction(Number[] table, Number state, Number actions, Number explorePercent = 10)` → Number | The action to take: usually the best one, but a random one explorePercent of the time so it keeps trying new things. |
|  | `UpdateLearning(ref Number[] table, in Number state, in Number action, in Number reward, in Number nextState, in Number actions, in Number rate = 0.3, in Number discount = 0.9)` → method | Learns from one step: in state, taking action gave reward and led to nextState. rate (0.1 to 0.5) is how fast it learns, discount (0.8 to 0.95) how much future rewards count. |
|  | `UpdateLearningFinal(ref Number[] table, in Number state, in Number action, in Number reward, in Number actions, in Number rate = 0.3)` → method | Learns from the last step of a round (nothing comes after it). |
|  | `RecordPattern(ref Number[] counts, in Number previous, in Number next, in Number kinds)` → method | Counts that a player did next after previous (moves numbered 0 to kinds - 1). counts is your table of kinds * kinds. |
| ⚠ | `PredictedNextMove(Number[] counts, Number previous, Number kinds)` → Number | The move most likely to come after previous. |
|  | `PatternChance(Number[] counts, Number previous, Number next, Number kinds)` → Number | How likely next is after previous, 0 to 1 (up to 8 kinds of move). |
| ⚠ | `CounterMove(Number[] counts, Number previous, Number kinds, Number[] beats)` → Number | The move that beats the guessed one: beats[move] is the move that beats move (rock, paper, scissors = 0, 1, 2: beats = [1, 2, 0]). |
|  | `FadePatterns(ref Number[] counts, in Number keep = 0.9)` → method | Forgets slowly: every count scaled by keep, so new habits take over from old ones (call it now and then). |
| ⚠ | `BanditPick(Number[] totals, Number[] counts, Number explorePercent = 10)` → Number | The option with the best average reward so far (untried options first), or a random one explorePercent of the time. totals and counts are your arrays with one entry per option (make them with CreateLearningTable). |
|  | `RecordBanditReward(ref Number[] totals, ref Number[] counts, in Number option, in Number reward)` → method | Records how an option did (any number: damage done, seconds survived, 1 for a win). |
|  | `BanditAverage(Number[] totals, Number[] counts, Number option)` → Number | An option's average reward so far. |

</details>

<details>
<summary><code>ai/steering.ostw</code> (16): Steering: movement directions for bots, flying effects and homing things (classic steering behaviors).</summary>

Each gives a flat direction to walk (the ...3D ones point anywhere); feed it to WalkBot, a throttle or a velocity,  
and mix several with BlendedDirection (for example chase the player, but keep away from other bots and walls).

| | Name | Description |
|---|---|---|
|  | `SeekDirection(Vector from, Vector target)` → Vector | Straight toward target. |
|  | `FleeDirection(Vector from, Vector threat)` → Vector | Straight away from threat. |
|  | `ArriveDirection(Vector from, Vector target, Number slowRadius = 5)` → Vector | Toward target, shrinking to nothing as it arrives inside slowRadius (use the length as a throttle amount). |
|  | `PursueDirection(Vector from, Player target, Number speed = 5.5)` → Vector | Toward where target is heading (its position led by its velocity), not where it is now: catches players who run. |
|  | `EvadeDirection(Vector from, Player chaser, Number speed = 5.5)` → Vector | Away from where chaser is heading. |
|  | `OrbitDirection(Vector from, Vector center, Number radius, Number side = 1)` → Vector | Around center at radius (side 1 or -1 picks the way round), drifting in or out to stay on the circle. |
|  | `WanderDirection(Number seed, Number speed = 0.2)` → Vector | A direction that wanders smoothly on its own (each seed wanders differently). |
| ⚠ | `SeparationDirection(Vector from, Player[] others, Number radius = 3)` → Vector | Away from the closest of others within radius, stronger the closer it is (keeps bots from bunching up). 0 when nobody's close. |
|  | `CohesionDirection(Vector from, Player[] group)` → Vector | Toward the middle of up to 4 players (keeping a group together). |
|  | `AlignmentDirection(Player[] group)` → Vector | The way up to 4 players are moving on average (moving together like a flock). |
|  | `WallAvoidingDirection(Vector from, Vector direction, Number lookAhead = 4, Number height = 1)` → Vector | direction bent away from a wall that a ray lookAhead meters ahead (at height above from) runs into; unchanged when the way is clear. |
|  | `BlendedDirection(Vector a, Number aWeight, Vector b, Number bWeight)` → Vector | Two directions mixed by weight. |
|  | `BlendedDirection3(Vector a, Number aWeight, Vector b, Number bWeight, Vector c, Number cWeight)` → Vector | Three directions mixed by weight. |
|  | `SeekDirection3D(Vector from, Vector target)` → Vector | Straight toward target in 3D. |
|  | `PursueDirection3D(Vector from, Player target, Number speed = 20)` → Vector | Toward where target is heading, in 3D (homing missiles, drones). |
|  | `SteeredVelocity(Vector velocity, Vector direction, Number maxSpeed, Number maxTurn, Number seconds = 0.016)` → Vector | A velocity turned toward direction at maxSpeed, changing by at most maxTurn meters per second each second (things that can't turn on the spot: missiles, drones, cars). seconds is the time since the last call. |

</details>

<details>
<summary><code>ai/flowfield.ostw</code> (11): Flow fields: pathfinding on any map, worked out in game with no prepared data.</summary>

A grid of cells is laid over an  
area, ray casts find which cells you can stand in and which neighbours connect, then a distance field spreads out  
from a goal cell. Anything steps toward the goal by moving to the neighbour with the smallest distance (zombie  
hordes, tower defense lanes, bots on maps without pathfinding data). Players can block cells to change the paths.  
Cell index = column + row * columns; columns run along +X from origin, rows along +Z. Up to about 1000 cells.  
&nbsp;&nbsp;&nbsp;&nbsp;ScanFlowField(cells, linkRight, linkUp, origin, 30, 30, 2);                           (once)  
&nbsp;&nbsp;&nbsp;&nbsp;BuildFlowField(distances, loop, linkRight, linkUp, goalCell, 30, 80);                (when the goal moves)  
&nbsp;&nbsp;&nbsp;&nbsp;WalkFlowField(bot, cells, distances, linkRight, linkUp, origin, 30, 30, 2);          (every 0.25 seconds per walker)  
cells, linkRight, linkUp, distances and loop are variables of yours.

| | Name | Description |
|---|---|---|
|  | `FlowFieldCellCenter(Vector origin, Number cell, Number columns, Number cellSize)` → Vector | The middle of a cell on the grid (at origin's height). |
|  | `FlowFieldCellAt(Vector origin, Vector position, Number columns, Number rows, Number cellSize)` → Number | The cell under a world spot (clamped onto the grid). |
|  | `IsFlowFieldCellOpen(Vector[] cells, Vector origin, Number cell, Number columns, Number cellSize)` → Boolean | You can stand in the cell (its scanned ground spot is inside it). |
|  | `ScanFlowField(ref Vector[] cells, ref Number[] linkRight, ref Number[] linkUp, in Vector origin, in Number columns, in Number rows, in Number cellSize = 2, in Number maxClimb = 1.2)` → method | Scans the grid: cells gets each cell's ground spot (the nearest walkable spot to its middle), linkRight[cell] is 1 when you can walk from cell to the cell after it (+X), linkUp[cell] when you can walk to the cell above it (+Z). Neighbours connect when both are open, their heights differ by at most maxClimb and nothing blocks the way between them. Takes a few frames. |
|  | `SpreadFlowField(ref Number[] distances, in Number[] linkRight, in Number[] linkUp, in Number columns)` → method | One spreading pass of the distance field: each cell takes one more than its best connected neighbour (999 = not reached yet). BuildFlowField does many passes; call this one every tick to keep spreading a field a little at a time. |
|  | `BuildFlowField(ref Number[] distances, ref Number counter, in Number[] linkRight, in Number[] linkUp, in Number goalCell, in Number columns, in Number passes = 60)` → method | Builds the distance field to goalCell: 0 there, and the number of steps to it everywhere it can be reached within passes steps. counter is a loop variable of yours. Waits a frame every 8 passes, so call it from a rule that can wait. |
| ⚠ | `FlowFieldNextCell(Number[] distances, Number[] linkRight, Number[] linkUp, Number cell, Number columns)` → Number | The neighbouring cell to step to from cell (the one closest to the goal), or cell itself at the goal or when cut off. |
|  | `FlowFieldStepsAt(Number[] distances, Vector origin, Vector position, Number columns, Number rows, Number cellSize)` → Number | How many steps a spot is from the goal (999 = it can't get there). |
| ⚠ | `FlowFieldDirection(Vector[] cells, Number[] distances, Number[] linkRight, Number[] linkUp, Vector origin, Vector position, Number columns, Number rows, Number cellSize)` → Vector | The flat direction to walk from position toward the goal (toward the ground spot of the next cell). |
|  | `WalkFlowField(in Player bot, in Vector[] cells, in Number[] distances, in Number[] linkRight, in Number[] linkUp, in Vector origin, in Number columns, in Number rows, in Number cellSize)` → method | Walks a bot one step along the field and stops it at the goal (one order per call: call it every 0.25 seconds). |
|  | `BlockFlowFieldCell(ref Number[] linkRight, ref Number[] linkUp, in Number cell, in Number columns)` → method | Cuts a cell off from its neighbours (a wall or turret built on it); rebuild the distances afterwards. |

</details>

<details>
<summary><code>math/quaternions.ostw</code> (22): Quaternions: 3D rotations you can combine, blend and apply to positions (structures of effects that spin and tumble, orbiting cameras, turrets that aim smoothly).</summary>

A rotation is [w, Vector(x, y, z)]; keep rotations in  
variables, because each macro uses its rotation several times. Positive degrees turn the way the workshop's  
angles do: around Up() from Forward() toward Left(), and around Left() from Forward() toward down.

| | Name | Description |
|---|---|---|
|  | `IdentityRotation()` → Any[] | No rotation. |
|  | `RotationFromAxisAngle(Vector axis, Number degrees)` → Any[] | A turn of degrees around axis. |
|  | `RotationFromYawPitchRoll(Number yaw, Number pitch, Number roll = 0)` → Any[] | Yaw around Up(), then pitch (positive looks down, like VerticalFacingAngleOf), then roll around the facing direction. RotationFromYawPitchRoll(HorizontalFacingAngleOf(p), VerticalFacingAngleOf(p), 0) turns Forward() into p's facing. |
|  | `CombinedRotation(Any[] a, Any[] b)` → Any[] | Rotation b followed by rotation a. |
|  | `VectorRotatedBy(Any[] rotation, Vector v)` → Vector | A position (or direction) turned by the rotation, around the origin. |
|  | `InverseRotation(Any[] rotation)` → Any[] | The opposite rotation. |
|  | `NormalizedRotation(Any[] rotation)` → Any[] | The rotation scaled back to length 1 (do it now and then when you keep multiplying rotations). |
|  | `RotationDot(Any[] a, Any[] b)` → Number | How alike two rotations are (1 or -1 = the same, 0 = 180 degrees apart). |
|  | `RotationAngle(Any[] rotation)` → Number | How far the rotation turns, 0 to 360 degrees. |
|  | `RotationAxis(Any[] rotation)` → Vector | The axis it turns around. |
|  | `TurnedRotation(Any[] rotation, Vector axis, Number degrees)` → Any[] | The rotation turned a little more around a world axis (spinning: call it every tick with a small angle). |
|  | `BlendedRotation(Any[] a, Any[] b, Number t)` → Any[] | Partway from a to b (t from 0 to 1), the short way round. Quick; speed varies a little through the turn. |
|  | `SlerpedRotation(Any[] a, Any[] b, Number t)` → Any[] | Partway from a to b at an even speed (slerp), the short way round. |
|  | `RotationFromTo(Vector from, Vector to)` → Any[] | The shortest rotation that turns direction from into direction to. |
|  | `RotationFromAxes(Vector left, Vector up, Vector forward)` → Any[] | The rotation for a frame of three directions at right angles (left, up and forward, like a player's view). |
|  | `LookAtRotation(Vector forward, Vector up = Up())` → Any[] | The rotation that points Forward() along forward, keeping Up() as close to up as it can (aiming objects and camera rigs). |
|  | `ViewRotationOf(Player player)` → Any[] | A player's view as a rotation (Forward() becomes where they look). |
|  | `RotationForward(Any[] rotation)` → Vector | Where the rotation points Forward(), Up() and Left(). |
|  | `RotationUp(Any[] rotation)` → Vector |  |
|  | `RotationLeft(Any[] rotation)` → Vector |  |
|  | `LocalToWorldSpot(Vector origin, Any[] rotation, Vector local)` → Vector | A local offset (x left, y up, z forward) placed around origin with the rotation: build a shape once in local offsets, then turn it. |
|  | `WorldToLocalSpot(Vector origin, Any[] rotation, Vector world)` → Vector | A world spot as a local offset from origin with the rotation (the opposite of LocalToWorldSpot). |

</details>

<details>
<summary><code>math/noise.ostw</code> (17): Noise: repeatable randomness for procedural worlds.</summary>

Hashes give the same "random" number for the same input  
every time (stable random spots, seeded levels); smooth noise changes gradually over space or time (landscapes,  
wandering, gentle sway); the seed methods give a repeatable random sequence from a starting number.

| | Name | Description |
|---|---|---|
|  | `HashNoise(Number n)` → Number | For a number. |
|  | `HashNoise2D(Number x, Number y)` → Number | For two numbers (grid cells, coordinates). |
|  | `HashNoise3D(Vector position)` → Number | For a position. |
|  | `NoiseFadeCurve(Number t)` → Number | The ease curve smooth noise blends with: 0 to 1 for t from 0 to 1, flat at both ends. |
|  | `SmoothNoise(Number x)` → Number | Noise from 0 to 1 along a line: whole numbers are random points, and it eases smoothly between them. |
|  | `SignedNoise(Number x)` → Number | The same from -1 to 1 (offsets that go both ways). |
|  | `SmoothNoise2D(Number x, Number y)` → Number | Noise from 0 to 1 over a flat area (x and y are map coordinates divided by the size of the bumps). |
|  | `FractalNoise2D(Number x, Number y)` → Number | Three layers of SmoothNoise2D, each half as strong and twice as detailed: big shapes with smaller bumps on them (0 to about 1). |
|  | `TerrainNoiseHeight(Vector position, Number scale = 20, Number height = 5)` → Number | A landscape height at a spot: bumps about scale meters across, up to height meters tall. |
|  | `WanderingNoiseDirection(Number seed, Number speed = 0.2)` → Vector | A flat direction that wanders smoothly (roaming bots, drifting effects); give each user its own seed. |
|  | `NoiseDriftOffset(Number seed, Number amount = 1, Number speed = 0.5)` → Vector | A smooth random offset of up to amount on each axis (gentle camera sway, floating pickups, hovering drones). |
|  | `FlickerNoise(Number seed, Number speed = 4)` → Number | A flicker from 0 to 1 that never repeats exactly (torches, broken lights, power surges). |
|  | `StartSeedSequence(ref Number seed, in Number value)` → method | Starts a sequence: seed is a variable of yours, value any whole number (a level number, a code players type in). |
|  | `AdvanceSeed(ref Number seed)` → method | Moves the sequence on one step (call it before each number you take). |
|  | `SeedValue(Number seed)` → Number | The sequence's current number from 0 to 1. |
|  | `SeedInteger(Number seed, Number low, Number high)` → Number | The sequence's current whole number from low to high. |
|  | `SeedPointInCircle(Number seed, Vector center, Number radius)` → Vector | A spot in a circle picked by the sequence's current number. |

</details>

<details>
<summary><code>math/filters.ostw</code> (15): Filters: smoothing jittery numbers and positions, and predicting where things are going.</summary>

Smoothing, a Kalman filter, motion tracking with velocity and acceleration (leading shots at dodging players),  
hysteresis (on/off that doesn't flicker), dead zones, spike removal and running averages.

| | Name | Description |
|---|---|---|
|  | `SmoothedValue(Any previous, Any current, Number alpha = 0.2)` → Any | previous moved toward current by alpha (0 to 1): a simple smoother for numbers or vectors; call it at a steady rate. |
|  | `SmoothedValueOverTime(Any previous, Any current, Number sharpness, Number seconds)` → Any | The same, whatever the rate you call it at: seconds since the last call; sharpness 5 is smooth, 20 is snappy. |
|  | `ApplyKalmanFilter(ref Number estimate, ref Number variance, in Number measurement, in Number processNoise = 0.01, in Number measurementNoise = 1)` → method | Kalman filter for one jittery number: estimate and variance are variables of yours (start variance at 1). processNoise is how fast the real value can change, measurementNoise how noisy each reading is. |
|  | `ApplyKalmanFilterToVector(ref Vector estimate, ref Number variance, in Vector measurement, in Number processNoise = 0.01, in Number measurementNoise = 1)` → method | The same for positions (one variance for all three axes). |
|  | `TrackMotion(ref Any[] track, in Player player, in Number smoothing = 0.5)` → method | Tracks a player's motion: track is a variable of yours (start it at 0). It holds [position, smoothed velocity, smoothed acceleration, time]. Call it every 0.1 to 0.25 seconds; smoothing 0 to 1 (higher reacts faster). |
|  | `TrackPrediction(Any[] track, Number seconds)` → Vector | Where the tracked player will be in seconds, from their velocity and acceleration. |
|  | `TrackLeadAimPoint(Any[] track, Vector from, Number projectileSpeed)` → Vector | Where to aim a projectile of speed from from at the tracked player (two refining steps). |
|  | `TrackedVelocity(Any[] track)` → Vector | The tracked player's smoothed velocity. |
|  | `TrackedAcceleration(Any[] track)` → Vector | The tracked player's smoothed acceleration (big when they dodge or change direction). |
|  | `HysteresisState(Boolean state, Number value, Number onAbove, Number offBelow)` → Boolean | A steady on/off from a jittery number: turns on above onAbove and only turns off again below offBelow (state is its last value). |
|  | `WithDeadZone(Number value, Number zone)` → Number | 0 inside the dead zone (-zone to zone), the value outside it. |
|  | `MedianOf3(Number a, Number b, Number c)` → Number | The middle one of three readings: throws away a single spike. |
|  | `RateLimitedValue(Number previous, Number target, Number maxChange)` → Number | Moves from previous toward target by at most maxChange (no sudden jumps). |
|  | `RememberReading(ref Any[] history, in Any value, in Number count = 10)` → method | Adds a reading to history (a variable of yours), keeping only the last count (up to 10 for AverageOfReadings). |
|  | `AverageOfReadings(Any[] history)` → Any | The average of up to 10 remembered readings (numbers or vectors). |

</details>

<details>
<summary><code>math/bits.ostw</code> (13): Bits: on/off flags and small numbers packed into one number, to save variables (the workshop has 128 of each kind).</summary>

One number holds 24 bits safely (0 to 16,777,215): 24 flags, or for example 4 values of 0 to 63 (6 bits each)  
or 3 values of 0 to 255 (8 bits each). Bit 0 is the lowest. Macros only.

| | Name | Description |
|---|---|---|
|  | `BitValue(Number bit)` → Number | 2 to the power of bit (bit 0 to 23). |
|  | `IsBitOn(Number value, Number bit)` → Boolean | The bit is on. |
|  | `WithBitOn(Number value, Number bit)` → Number | value with the bit on. |
|  | `WithBitOff(Number value, Number bit)` → Number | value with the bit off. |
|  | `WithBitFlipped(Number value, Number bit)` → Number | value with the bit flipped. |
|  | `WithBit(Number value, Number bit, Boolean on)` → Number | value with the bit on (on = true) or off. |
| ⚠ | `NumberOfBitsOn(Number value)` → Number | How many of the lowest 24 bits are on. |
| ⚠ | `BitsToBooleans(Number value, Number count = 24)` → Boolean[] | The lowest count bits as true/false, bit 0 first. |
|  | `BitsFromBooleans(Any[] flags)` → Number | A number from up to 16 true/false flags (the first is bit 0). |
|  | `BitField(Number packed, Number field, Number bitsPerField)` → Number | Field number field of packed, each field bitsPerField bits wide (field 0 is the lowest). |
|  | `WithBitField(Number packed, Number field, Number bitsPerField, Number value)` → Number | packed with one field changed to value (0 up to 2 ^ bitsPerField - 1). |
|  | `PackedNumbers(Number[] values, Number bitsPerField)` → Number | Up to 6 small numbers packed into one (keep fields times bitsPerField at 24 or less). |
| ⚠ | `UnpackedNumbers(Number packed, Number count, Number bitsPerField)` → Number[] | The first count fields back as an array. |

</details>

<details>
<summary><code>physics/rope.ostw</code> (10): Rope: Verlet physics for ropes, chains, grappling lines, tails and swinging bridges, kept in arrays of points.</summary>

points and previous are variables of yours. Each tick: StepRope, then ConstrainRope a few times (more = stiffer),  
and draw it once with ShowRope (the beams follow the points). Up to 64 points.  
&nbsp;&nbsp;&nbsp;&nbsp;points = NewRope(start, end, 12);  previous = points;  ShowRope(loop, points, Color.Yellow);  
&nbsp;&nbsp;&nbsp;&nbsp;StepRope(points, previous);  ConstrainRope(points, length / 12, EyePosition(EventPlayer()), anchor, true);  (every tick)

| | Name | Description |
|---|---|---|
| ⚠ | `NewRope(Vector start, Vector end, Number segments)` → Vector[] | segments + 1 points in a straight line from start to end. |
|  | `RopeCorrection(Vector point, Vector neighbour, Number length)` → Vector | Half of the move that brings point back to length from neighbour (each end of a segment moves half). |
|  | `StepRope(ref Vector[] points, ref Vector[] previous, in Number gravity = 9.8, in Number damping = 0.99, in Number stepSeconds = 0.016)` → method | One physics step: every point keeps moving the way it was going (Verlet), slowed by damping and pulled down by gravity. previous ends up holding the positions before the step. |
|  | `ConstrainRope(ref Vector[] points, in Number segmentLength, in Vector start, in Vector end, in Boolean pinEnd = true)` → method | Pulls neighbouring points back to segmentLength apart (one pass: call it 3 to 8 times a step). The first point is pinned to start; the last one is pinned to end when pinEnd is true, and hangs free when it's false. |
|  | `KeepRopeAbove(ref Vector[] points, in Number height)` → method | Keeps every point at height or above (a floor the rope can't sink through). |
|  | `CollideRope(ref Vector[] points, in Vector[] previous)` → method | Stops points going through walls and floors: each point stops where a ray from its last spot to its new one hits something. Call it after StepRope (previous holds the last spots then). One ray per point, so keep ropes short when you use it. |
|  | `ShowRope(ref Number counter, in Vector[] points, in Color color = Color.White)` → method | Draws the rope: one beam per segment that follows the points live. counter is a loop variable of yours; pass points as a variable. |
|  | `RopeTautness(Vector[] points, Number segmentLength)` → Number | How straight and stretched the rope is: the distance between its ends over its full length (1 = pulled tight). |
|  | `IsRopeTaut(Vector[] points, Number segmentLength, Number slack = 0.05)` → Boolean | The rope is pulled tight (within slack): time to pull what's on the end (grappling hooks, tethers). |
|  | `RopeEnd(Vector[] points)` → Vector | The point at the free end. |

</details>

<details>
<summary><code>animation/animation.ostw</code> (14): Animation: procedural motion for things built from effects and for cameras.</summary>

Springs that follow a target smoothly (or with a bouncy wobble), two-part limbs that reach for a spot (inverse  
kinematics), feet that find the ground and step in a walk cycle, smooth curves through a list of points, and  
bounce and elastic easing. Spring state is a variable of yours holding [value, velocity]; start it as [start, 0]  
(for positions [start, Vector(0, 0, 0)]).

| | Name | Description |
|---|---|---|
|  | `StepSpring(ref Any[] state, in Any target, in Number smoothTime = 0.3, in Number stepSeconds = 0.016)` → method | Moves state's value smoothly toward target, slowing as it arrives without overshooting (smooth cameras and HUD numbers). smoothTime is about how long it takes; stepSeconds is the time between calls. Works for numbers and vectors. |
|  | `StepWobble(ref Any[] state, in Any target, in Number stiffness = 200, in Number damping = 10, in Number stepSeconds = 0.016)` → method | A bouncy spring that overshoots and wobbles before it settles (jelly, antennas, recoil): stiffness 100 to 400, damping 5 to 20. |
|  | `SpringValue(Any[] state)` → Any | A spring's current value. |
|  | `LimbJoint(Vector origin, Vector target, Number upperLength, Number lowerLength, Vector bendToward)` → Vector | The joint (elbow or knee) of a two-part limb from origin that reaches for target, bending toward bendToward. upperLength is origin to joint, lowerLength joint to tip. If target is out of reach the limb points straight at it. |
|  | `LimbTip(Vector origin, Vector target, Number totalLength)` → Vector | Where a limb of totalLength from origin ends up when it reaches for target (target itself when it's in reach). |
|  | `FootSpot(Vector spot, Number reach = 3)` → Vector | Where a foot lands under a spot: a ray down onto the ground (the spot itself over a hole). |
|  | `CyclePhase(Number cyclesPerSecond = 1, Number offset = 0)` → Number | How far through a repeating cycle it is now, 0 to 1 (give the other leg an offset of 0.5). |
|  | `FootStepPosition(Vector home, Vector forward, Number stride, Number phase, Number height = 0.4)` → Vector | A foot in a walk cycle: during the first half of phase it lifts and swings forward along forward, during the second half it stays down and slides back (the body moving over it). home is the foot's middle spot, stride the step length. |
|  | `PointOnSmoothCurve(Vector[] points, Number t)` → Vector | A smooth curve that passes through every point of points (Catmull-Rom); t from 0 at the first point to 1 at the last. |
|  | `SmoothCurveDirection(Vector[] points, Number t)` → Vector | The direction along that curve at t (to face where a ride or a camera rail is going). |
|  | `EaseBounce(Number t)` → Number | Bounces into place like a dropped ball, 0 to 1 over t from 0 to 1. |
|  | `EaseElastic(Number t)` → Number | Snaps past 1 and wobbles back like a spring, 0 to 1 over t from 0 to 1. |
|  | `EasePulse(Number t)` → Number | One smooth bump: 0 at t = 0, 1 at t = 0.5, 0 again at t = 1 (pulses, hops, flashes). |
|  | `DirectionTurnedToward(Vector current, Vector target, Number maxDegrees)` → Vector | A direction turned toward target by at most maxDegrees (turrets, heads and eyes that turn at a limited speed). |

</details>

### Compression

<details>
<summary><code>compression/base1024.ostw</code> (5): Base 1024: packs lots of numbers and vectors into short strings, 1 character = 1024 possible values.</summary>

Uses the same 1024-character table as the pathfinding data. Encode with encode_base1024.py.  
  
The table is 1024 characters, so store it in a variable ONCE and pass that variable in:  
&nbsp;&nbsp;&nbsp;&nbsp;globalvar define base1024Table;  
&nbsp;&nbsp;&nbsp;&nbsp;base1024Table = Base1024Table();  
Clear it afterwards (base1024Table = 0;) if you only decode at the start.  
  
Encoded data is an array of strings (each 128 characters or less, Overwatch's string limit).  
The base1024-acc*.ostw files read numbers and vectors at different accuracies:  
&nbsp;&nbsp;&nbsp;&nbsp;acc0_25  quarters      vectors 4 characters, -1024 to 1023.75 per axis  
&nbsp;&nbsp;&nbsp;&nbsp;acc0_1   tenths        vectors 5 characters, -3276.8 to 3276.7 per axis  
&nbsp;&nbsp;&nbsp;&nbsp;acc0_01  hundredths    vectors 6 characters, -5242.88 to 5242.87 per axis (same as pathfinding nodes)  
&nbsp;&nbsp;&nbsp;&nbsp;acc0_001 thousandths   vectors 7 characters, -4194.304 to 4194.303 per axis  
Every decoded value is exact: the math never goes above 2^24, so nothing gets rounded.

| | Name | Description |
|---|---|---|
|  | `Base1024Table()` → String | The 1024-character table. Store it in a variable once (see above), never pass this macro straight into the others. |
|  | `Base1024Digit(String table, String text, Number index)` → Number | The value of one character, 0 to 1023. |
|  | `Base1024Pair(String table, String text, Number index)` → Number | Two characters as one whole number, 0 to 1048575. |
|  | `Base1024Triple(String table, String text, Number index)` → Number | Three characters as one whole number, 0 to 16777215 (the encoder keeps the first character under 16). |
|  | `Base1024ItemCount(String[] data, Number perString, Number charactersEach)` → Number | How many items of charactersEach are in the data (every string but the last is full, holding perString items). |

</details>

<details>
<summary><code>compression/base1024-acc0_25.ostw</code> (6): Quarters: 0.25 accuracy.</summary>

Best for rough spots: spawn points, pickups, prop and effect positions.  
Vectors: 4 characters each, 32 per string, -1024 to 1023.75 per axis.  
Numbers: 2 characters each, 64 per string, -131072 to 131071.75.  
Make the data with:  python3 encode_base1024.py 0.25 vectors "Vector(1, 2, 3), Vector(4, 5, 6)"  
&nbsp;&nbsp;&nbsp;&nbsp;or:  python3 encode_base1024.py 0.25 numbers "1, 2.5, -3"  
table is your stored Base1024Table() variable (see base1024.ostw). index starts at 0.

| | Name | Description |
|---|---|---|
|  | `QuarterVectorAt(String table, String[] data, Number index)` → Vector | The vector at index. |
|  | `NumberOfQuarterVectors(String[] data)` → Number | How many vectors the data holds. |
|  | `QuarterNumberAt(String table, String[] data, Number index)` → Number | The number at index. |
|  | `NumberOfQuarterNumbers(String[] data)` → Number | How many numbers the data holds. |
|  | `DecodeQuarterVectors(ref Vector[] output, ref Number counter, in String table, in String[] data)` → method | Decodes every vector into output (a variable you own), using counter (another variable) for the loop. Pauses a tick every 25 vectors so big data doesn't spike the server. |
|  | `DecodeQuarterNumbers(ref Number[] output, ref Number counter, in String table, in String[] data)` → method | Decodes every number into output, the same way. |

</details>

<details>
<summary><code>compression/base1024-acc0_1.ostw</code> (6): Tenths: 0.1 accuracy.</summary>

Best for most map positions.  
Vectors: 5 characters each, 25 per string, -3276.8 to 3276.7 per axis.  
Numbers: 2 characters each, 64 per string, -52428.8 to 52428.7.  
Make the data with:  python3 encode_base1024.py 0.1 vectors "Vector(1, 2, 3), Vector(4, 5, 6)"  
&nbsp;&nbsp;&nbsp;&nbsp;or:  python3 encode_base1024.py 0.1 numbers "1, 2.5, -3"  
table is your stored Base1024Table() variable (see base1024.ostw). index starts at 0.

| | Name | Description |
|---|---|---|
|  | `TenthVectorAt(String table, String[] data, Number index)` → Vector | The vector at index. |
|  | `NumberOfTenthVectors(String[] data)` → Number | How many vectors the data holds. |
|  | `TenthNumberAt(String table, String[] data, Number index)` → Number | The number at index. |
|  | `NumberOfTenthNumbers(String[] data)` → Number | How many numbers the data holds. |
|  | `DecodeTenthVectors(ref Vector[] output, ref Number counter, in String table, in String[] data)` → method | Decodes every vector into output (a variable you own), using counter (another variable) for the loop. Pauses a tick every 25 vectors so big data doesn't spike the server. |
|  | `DecodeTenthNumbers(ref Number[] output, ref Number counter, in String table, in String[] data)` → method | Decodes every number into output, the same way. |

</details>

<details>
<summary><code>compression/base1024-acc0_01.ostw</code> (6): Hundredths: 0.01 accuracy (the pathfinding node format).</summary>

Best for precise positions: parkour checkpoints, node graphs.  
Vectors: 6 characters each, 21 per string, -5242.88 to 5242.87 per axis.  
Numbers: 2 characters each, 64 per string, -5242.88 to 5242.87.  
Make the data with:  python3 encode_base1024.py 0.01 vectors "Vector(1, 2, 3), Vector(4, 5, 6)"  
&nbsp;&nbsp;&nbsp;&nbsp;or:  python3 encode_base1024.py 0.01 numbers "1, 2.5, -3"  
table is your stored Base1024Table() variable (see base1024.ostw). index starts at 0.

| | Name | Description |
|---|---|---|
|  | `HundredthVectorAt(String table, String[] data, Number index)` → Vector | The vector at index. |
|  | `NumberOfHundredthVectors(String[] data)` → Number | How many vectors the data holds. |
|  | `HundredthNumberAt(String table, String[] data, Number index)` → Number | The number at index. |
|  | `NumberOfHundredthNumbers(String[] data)` → Number | How many numbers the data holds. |
|  | `DecodeHundredthVectors(ref Vector[] output, ref Number counter, in String table, in String[] data)` → method | Decodes every vector into output (a variable you own), using counter (another variable) for the loop. Pauses a tick every 25 vectors so big data doesn't spike the server. |
|  | `DecodeHundredthNumbers(ref Number[] output, ref Number counter, in String table, in String[] data)` → method | Decodes every number into output, the same way. |

</details>

<details>
<summary><code>compression/base1024-acc0_001.ostw</code> (6): Thousandths: 0.001 accuracy.</summary>

Best for exact positions and directions, small precise numbers.  
Vectors: 7 characters each, 18 per string, -4194.304 to 4194.303 per axis.  
Numbers: 3 characters each, 42 per string, -8388.608 to 8388.607.  
Make the data with:  python3 encode_base1024.py 0.001 vectors "Vector(1, 2, 3), Vector(4, 5, 6)"  
&nbsp;&nbsp;&nbsp;&nbsp;or:  python3 encode_base1024.py 0.001 numbers "1, 2.5, -3"  
table is your stored Base1024Table() variable (see base1024.ostw). index starts at 0.

| | Name | Description |
|---|---|---|
|  | `ThousandthVectorAt(String table, String[] data, Number index)` → Vector | The vector at index. |
|  | `NumberOfThousandthVectors(String[] data)` → Number | How many vectors the data holds. |
|  | `ThousandthNumberAt(String table, String[] data, Number index)` → Number | The number at index. |
|  | `NumberOfThousandthNumbers(String[] data)` → Number | How many numbers the data holds. |
|  | `DecodeThousandthVectors(ref Vector[] output, ref Number counter, in String table, in String[] data)` → method | Decodes every vector into output (a variable you own), using counter (another variable) for the loop. Pauses a tick every 25 vectors so big data doesn't spike the server. |
|  | `DecodeThousandthNumbers(ref Number[] output, ref Number counter, in String table, in String[] data)` → method | Decodes every number into output, the same way. |

</details>

### Pathfinding (import it separately)

<details>
<summary><code>pathfinding/pathfinding.ostw</code> (15): Pathfinding: dummy bots walk anywhere on a map using precomputed paths (Floyd-Warshall).</summary>

  
Use it by importing a map file (each one brings this core with it):  
&nbsp;&nbsp;&nbsp;&nbsp;import "OSTW library/pathfinding/maps/black-forest.ostw";  
or every map at once:  
&nbsp;&nbsp;&nbsp;&nbsp;import "OSTW library/pathfinding/maps/all-maps.ostw";  
Then:  
&nbsp;&nbsp;&nbsp;&nbsp;StartPathfindingTo(bot, destination);   // walks there, re-routing on its own; again any time to change it  
&nbsp;&nbsp;&nbsp;&nbsp;StopPathfinding(bot);  
Wait for IsPathfindingReady() before the first StartPathfindingTo (the data unpacks over a few seconds at the start).  
  
This module has variables (it has to): globals _extendedGlobalCollection, pfI1, pfI2, pfHop, _arrayConstructor  
and player variable _extendedPlayerCollection. Don't use those names in your mode.

| | Name | Description |
|---|---|---|
|  | `IsPathfindingReady()` → Boolean | True once the map data has finished unpacking. |
|  | `PathNodes()` → Vector[] | Every node (walkable spot) on this map. |
|  | `NumberOfPathNodes()` → Number | How many nodes this map has. |
|  | `PathNode(Number node)` → Vector | The spot of node number node. |
| ⚠ | `NearestPathNode(Vector position)` → Number | The node closest to a spot. |
|  | `PathAreaOf(Number node)` → Number | Which connected area a node is in. Nodes in different areas can't reach each other (e.g. a separate spawn room). |
| ⚠ | `AreInSamePathArea(Vector a, Vector b)` → Boolean | Two spots are in the same walkable area. |
| ⚠ | `NextPathNode(Number fromNode, Number goalNode)` → Number | The next node on the shortest path from one node to another. |
|  | `RandomPathSpot()` → Vector | A random walkable spot on the map, or one within radius of position (roaming, spawn points). |
| ⚠ | `RandomPathSpotNear(Vector position, Number radius)` → Vector | A random walkable spot within radius of position. |
|  | `IsPathfinding(Player player = EventPlayer())` → Boolean | The player is currently pathfinding / where to / has been stuck for 2 seconds. |
|  | `PathfindingDestination(Player player = EventPlayer())` → Vector | Where the player is pathfinding to. |
|  | `IsPathfindingStuck(Player player = EventPlayer())` → Boolean | The pathfinding player has been stuck for about 2 seconds. |
|  | `StartPathfindingTo(in Player player, in Vector destination)` → method | Sends a bot (or a player with forced throttle) walking to destination along the paths. |
|  | `StopPathfinding(in Player player)` → method | Stops it. |

</details>
