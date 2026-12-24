# Deltin's Script To Workshop
<center>
<img src="https://i.imgur.com/38SWJCm.png" alt="" height="350"/>
<img src="https://i.imgur.com/hFdmeew.png" alt="" height="350"/>
</center>

Create a script that will be converted to an Overwatch Workshop.

[Wiki](https://github.com/ItsDeltin/Overwatch-Script-To-Workshop/wiki)

<details>
<summary><b>Built-in OSTW library</b></summary>

This fork comes with the [OSTW library](https://github.com/WallerTrevor/OSTW-library): over a thousand ready-made macros and methods (math, vectors, HUDs, bots, waves, shops, weapons and more). Import it from any script, wherever the script is saved:

```
import "!OSTW library/library.ostw";
```

The `!` makes the path start in the compiler's `Modules` folder. Importing the whole library is free: only the macros and methods you call end up in the workshop code. Dummy bot pathfinding is separate, because it adds rules and variables:

```
import "!OSTW library/pathfinding/maps/black-forest.ostw";
```

Every entry is listed in [`Modules/OSTW library/README.md`](Deltinteger/Deltinteger/Modules/OSTW%20library/README.md). To update the bundled copy from a clone of the library, run `sh update-ostw-library.sh`.

### Collections

The library has typed collections built on workshop arrays: `List<T>` (values in order), `Queue<T>` (first in, first out), `Set<T>` (each value once) and `Dictionary<K, V>` (a value for each key). A collection starts empty, and each use compiles to the array actions you would write by hand, with no hidden variables:

```
import "!OSTW library/library.ostw";

globalvar Queue<Vector> spawnPoints;
globalvar Dictionary<Player, Number> kills;
playervar Vector target;

rule: "Next spawn" Event.OngoingPlayer
{
    spawnPoints.Add(PositionOf(EventPlayer()));
    spawnPoints.TakeNext(target);
}

rule: "Count kills" Event.OnFinalBlow
{
    kills.Set(EventPlayer(), kills.ValueOf(EventPlayer()) + 1);
}
```

A collection can hold any value but a struct or another collection, and an array is kept as one value (a `List<Vector[]>` of paths). The members are listed in [`collections/collections.ostw`](Deltinteger/Deltinteger/Modules/OSTW%20library/collections/collections.ostw), and the visual editor shows them in workshop wording ("Add To Queue", "Value In Dictionary").

### Timers

The library's timers each keep one time in one variable, and nothing runs while they count: `Cooldown` is ready again some seconds after it starts, `Timer` counts down and then ends, and `Stopwatch` counts up. Each check compares the time kept with Total Time Elapsed, so a check works as a rule condition:

```
import "!OSTW library/library.ostw";

playervar Cooldown dash;
globalvar Timer round;
globalvar Stopwatch survived;

rule: "Dash" Event.OngoingPlayer
if (IsButtonHeld(EventPlayer(), Button.Ability1))
if (dash.IsReady)
{
    ApplyImpulse(EventPlayer(), FacingDirectionOf(EventPlayer()), 15, Relative.ToWorld, ContraryMotion.Cancel);
    dash.Start(4);
}

rule: "Start the round"
{
    round.Start(90);
    survived.Start();
}

rule: "Round over" if (round.HasEnded)
{
    survived.Stop();
    BigMessage(AllPlayers(), <"Survived <0>", survived.Text>);
}
```

Each use compiles to what you would write by hand: `dash.Start(4)` is `Set Player Variable(Event Player, dash_ReadyAt, Add(Total Time Elapsed, 4))`, and the condition `dash.IsReady` is `Total Time Elapsed >= Player Variable(Event Player, dash_ReadyAt)`. A cooldown starts ready, a timer stopped with no time left, and a stopwatch stopped at 0. A timer can be stopped and resumed (`Stop`, `Resume`) and given or taken time (`Add`). `Text` shows the time as a clock: "1:05" for a timer (rounded up, as countdowns are) and "1:05.3" for a stopwatch. It is spelled out in workshop elements each time it is used, about 80 for a timer and 115 for a stopwatch, so where elements are short, show the seconds (`round.Remaining`) instead. Arrays of them and class fields work too (`playervar Cooldown[] abilities;` then `abilities[2].Start(8);`). The members are listed in [`time/timers.ostw`](Deltinteger/Deltinteger/Modules/OSTW%20library/time/timers.ostw), and the visual editor shows them in workshop wording ("Start Cooldown", "Has Timer Ended").

### Nearest pools

A nearest pool is a fixed number of effects that shows each player the points that matter most to them, out of many more points than Overwatch could show at once: the nearest ones, or the ones in view. Each effect reads its slot from the pool of the player looking (`Local Player`), so one effect shows a different point to each player:

```
import "!OSTW library/library.ostw";

globalvar Vector[] lights;
globalvar Number loop;
playervar NearestPool glow;

rule: "Show the pool"
{
    LocalPlayer().glow.Show(loop, 64, Effect.Orb, Color.SkyBlue, 0.3);
}

rule: "Each player's nearest lights" Event.OngoingPlayer
if (glow.IsOutOfDate(EyePosition(EventPlayer()), 2))
{
    glow.ChooseNearest(lights, 64, EyePosition(EventPlayer()));
    Wait(0.1);
    LoopIfConditionIsTrue();
}
```

Choosing sorts the whole list (one `Sorted Array`), so choosing is what costs server load. The rule above chooses again only after the player moves 2 meters, and at most 10 times a second. `ChooseInView` and `ChooseNearestInView` choose by where the player looks instead; check them with `IsOutOfDateInView`, which counts turning too. A point that stays chosen keeps its effect, so effects don't jump between points when the order changes. That costs about 105 workshop elements per call. The `Sort...` methods (`SortNearest`, `SortInView`, `SortNearestInView`) skip it: slot 0 shows the first point, slot 1 the next, and so on, which suits effects that all look alike. A pool takes 5 player variables.

Points in a regular grid need no list and no choosing: `GridPointNear` (or `FlatGridPointNear`, for one layer) works out the point a slot shows from the player's position, inside the effect, so the server keeps nothing:

```
rule: "Sparkles around each player"
{
    for (loop = 0; 100; 1)
        CreateEffect(AllPlayers(), Effect.Sparkles, Color.White, FlatGridPointNear(PositionOf(LocalPlayer()), EvaluateOnce(loop),
            Vector(-100, 0, -100), 4, 50, 50, 10), 1, EffectRev.VisibleToPositionAndRadius);
}
```

That grid is 50 by 50 points, 4 meters apart, starting at (-100, 0, -100), and the 100 effects cover the 10 by 10 points around each player. When the player moves, only the effects whose points fall out of reach move, to the points coming into reach. The effects' positions use `Local Player`, so they are worked out for each player who sees them, and nothing is sorted; how many such effects a full lobby handles well hasn't been measured. The members are listed in [`effects/nearest.ostw`](Deltinteger/Deltinteger/Modules/OSTW%20library/effects/nearest.ostw).

</details>

<details>
<summary><b>Events</b></summary>

`event` names something that happens in a mode, and `on` adds actions that run when it happens. Fire an event by calling it like a method:

```
globalvar Number score;

# A zombie died: its killer gets points.
event ZombieKilled(Player killer, Number points = 10);

rule: "Kill" Event.OnFinalBlow
{
    ZombieKilled(EventPlayer(), 50);
}

on ZombieKilled
{
    score += points;
}

on ZombieKilled
{
    SmallMessage(killer, "Kill!");
}
```

An event can have any number of listeners, in any of the files the mode imports. Firing it runs them one after another, in the order the compiler reads them: the main file first, then the files it imports, each from the top down (the order rules run in). `return` ends one listener and the next one still runs. An event with no listeners compiles to nothing.

The compiler knows every listener, so nothing is registered while the game runs: firing an event puts its listeners' actions where it is fired. To keep a mode small when an event is fired in many places, give the event a subroutine name. Each firing is then one `Call Subroutine`:

```
event RoundStarted(Number round) "Round Started";
```

Parameters work like a method's: `ref`, `in` and default values. Each one is kept in a variable, except an `in` parameter (used as given) and a `ref` parameter (it changes the variable it was given, so a subroutine event cannot have one). A subroutine event keeps them in global variables, or in player variables when it says `playervar` before its subroutine name. `event` and `on` are keywords only at the top level of a file, so variables named `on` or `event` still work. The visual editor lists events and listeners in the outline, shows firing as "Fire ZombieKilled(…)", and offers it in the action picker.

</details>

<details>
<summary><b>Sequences</b></summary>

`sequence` declares actions that run over time once started: a burn that hurts a player every half second, a countdown, a boss's attack pattern. `Wait` in a sequence pauses only the sequence, not the rule that started it:

```
playervar Number health;

# Burns a player: damage every half second.
playervar sequence Burn(Number damage, Number ticks = 3)
{
    for (define tick = 0; tick < ticks; tick++)
    {
        health -= damage;
        Wait(0.5);
    }
}

rule: "Hit" Event.OnDamageTaken
{
    Burn.Start(EventPlayer(), 5);
}

rule: "Cleanse" Event.OngoingPlayer
if (IsCommunicating(EventPlayer(), Communication.NeedHealing))
{
    Burn.Stop(EventPlayer());
}

rule: "Burning" Event.OngoingPlayer
if (Burn.IsRunning(EventPlayer()))
{
    SmallMessage(EventPlayer(), "Burning!");
}
```

A `playervar` sequence runs on its own for each player. `Start`, `Stop` and `IsRunning` take the player first (`Start` and `Stop` also take an array of players), and `EventPlayer()` in its actions is that player. Without `playervar`, one runs for the whole game:

```
globalvar Number seconds;

sequence Countdown(Number from)
{
    for (seconds = from; seconds > 0; seconds--)
        Wait(1);
    BigMessage(AllPlayers(), "Go!");
}

rule: "Start" { Countdown.Start(10); }
```

`Start` runs the actions from the top, within a tick. Starting a sequence that is running starts it over, with the new values. `Stop` ends it, and so does `return` in it. `IsRunning` is true from `Start` until the actions finish or the sequence is stopped, so it works as a rule's condition. `Start` and `Stop` work from any rule (not a condition), for any player, and a sequence can start itself or another sequence. A sequence nothing starts compiles to nothing.

In the workshop a sequence is a subroutine plus a rule of its own: one rule per player for a `playervar` sequence, one rule for a global sequence. That rule waits for `Start` or `Stop`, then (re)starts the subroutine with `Start Rule`. `Start` and `Stop` only set the sequence's values and a state variable, so the sequence needs no checks between its actions to be stoppable. The cost is a state variable, about 20 elements for the rule, and the subroutine.

A `playervar` sequence keeps its parameters and local variables in player variables; a global sequence keeps them in global variables. Because they are stored, parameters can't be `ref` or `in`. The actions run in their own rule, so values only some events have, such as `Attacker()`, are errors in a sequence, and so is `EventPlayer()` in a global sequence.

`sequence` is a keyword only at the top level of a file. The visual editor lists sequences in the outline, with a page for each: whom it runs for, its values and its actions. A Start reads as "Start Burn(Event Player, 5, 3)", and the pickers offer Start, Stop and Is Running.

</details>

<details>
<summary><b>Machines</b></summary>

`machine` declares states that run one at a time: an enemy that idles, then chases, then attacks; a round that warms up, plays, then ends. Each state has its own actions. Entering a state runs them, and `GoTo` moves to another state:

```
playervar Number speed;

# Decides what an enemy does.
playervar machine Brain
{
    state Idle
    {
        speed = 0;
        Wait(2);
        GoTo(Chase);
    }

    state Chase
    {
        speed = 10;
        Wait(5);
        GoTo(Idle);
    }
    exit
    {
        SmallMessage(EventPlayer(), "Lost them");
    }
}

rule: "Spawned" Event.OngoingPlayer
{
    Brain.Start(EventPlayer());
}

rule: "Hurt" Event.OnDamageTaken
{
    Brain.GoTo(EventPlayer(), Brain.Chase);
}

rule: "Chasing" Event.OngoingPlayer
if (Brain.Current(EventPlayer()) == Brain.Chase)
{
    SmallMessage(EventPlayer(), "Chasing");
}
```

A `playervar` machine runs on its own for each player. `Start`, `GoTo`, `Stop`, `Current` and `IsRunning` take the player first (the three actions also take an array of players), and `EventPlayer()` in its states is that player. Without `playervar`, one runs for the whole game:

```
globalvar Number round;

machine Match
{
    state Warmup
    {
        Wait(30);
        GoTo(Playing);
    }

    state Playing
    {
        round += 1;
    }
}

rule: "Begin" { Match.Start(); }
```

- `Start` puts a machine in its first state. If it is running, it starts over.
- `GoTo` from a rule moves it to a state. The state it is in stops, that state's exit actions run, and the new state's actions start from the top. Going to the state it is already in does nothing; going to a state while it isn't running starts it there.
- Inside a state, `GoTo(Chase)` moves its own machine at once: the actions after it don't run, and going to the same state starts that state over. `Stop()` stops it the same way.
- `Stop` leaves the state it is in, running its exit actions, and the machine is then in no state.
- When a state's actions finish, or `return` ends them, the machine stays in that state until something moves it.
- `exit` actions go right after their state. They run when the machine leaves the state, before the next state's actions, and they can't change the state.

`Current` gives the state a machine is in, to compare with a state: `Brain.Current(EventPlayer()) == Brain.Chase`. While the machine isn't running it equals none of them. `IsRunning` is true from `Start` (or a `GoTo`) until `Stop`. Both work as rule conditions. A machine's name is also a type, so a variable can keep one of its states: `playervar Brain lastState = Brain.Idle;`.

In the workshop a machine is a subroutine and a rule of its own (one rule per player for a `playervar` machine), plus three variables: the state it should be in, the state whose actions run, and a request. `Start`, `GoTo` and `Stop` are two actions each: they set the state and the request. The rule sees the request and restarts the subroutine with `Start Rule`. The subroutine runs the old state's exit actions, then the new state's actions, each state in a branch of one If. A machine nothing starts or moves compiles to nothing.

`machine`, `state` and `exit` are keywords only where a machine is declared, so they still work as names elsewhere. The visual editor lists machines in the outline. Each machine has a page (whom it runs for, its states in order) and so does each state (its actions and exit actions). Rules read "Start Brain(Event Player)", "Brain Go To(Event Player, Brain.Chase)" and "Brain State(Event Player) == Brain.Chase". The pickers offer each of these, and a state's page offers "Go to …" and "Stop" for its own machine.

</details>

<details>
<summary><b>Interfaces</b></summary>

`interface` names methods that several classes have, each with actions of its own: a zombie and a barrel can both take damage. A class implements an interface by naming it after `:` and having each of its methods. Code can then keep any of those objects in a variable of the interface's type, and calling a method runs the one of the object's class:

```
# Anything that can be hurt.
interface Damageable
{
    void TakeDamage(Number amount);
    Number Health();
}

class Zombie : Damageable
{
    public Number health = 100;

    public void TakeDamage(Number amount) { health -= amount; }
    public Number Health() { return health; }
}

class Barrel : Damageable
{
    public Boolean exploded;

    public void TakeDamage(Number amount) { exploded = true; }
    public Number Health() { return exploded ? 0 : 1; }
}

globalvar Damageable[] targets;

rule: "Explosion"
{
    targets = [new Zombie(), new Barrel()];
    foreach (Damageable target in targets)
        target.TakeDamage(40);
}
```

- A class extends at most one class and implements any number of interfaces, in any order after `:`: `class Runner : Enemy, Damageable, Named`. A method it gets from the class it extends counts, and a class that extends it implements the interface too.
- Each method must be public, not static, and take the same parameters (types, `ref` and `in`) and give back the same type. When one is missing or differs, the error is on the interface's name after the class's `:`, and says what to add.
- An interface can include others: `interface Target : Damageable, Named { }` has their methods too, and an object kept in a `Target` variable can be given to a `Damageable` or a `Named` one.
- Only classes implement interfaces: not structs, and not classes with type arguments (a class that extends one can).
- An interface holds methods only: no variables, constructors or actions. `delete(target)` deletes the object, whatever its class.

```
interface Named { String Label(); }

interface Target : Damageable, Named { }

class Enemy
{
    public Number speed = 2;
    public void TakeDamage(Number amount) { speed += amount / 10; }
}

class Runner : Enemy, Target
{
    public Number Health() { return 100 - speed; }
    public String Label() { return "Runner"; }
}

rule: "Runners"
{
    Target runner = new Runner();
    runner.TakeDamage(20);
    Named named = runner;
    SmallMessage(AllPlayers(), named.Label());
    delete(runner);
}
```

There are no interfaces in the workshop. The compiler knows every class that implements one, so a call checks the class of the object (the class number OSTW keeps for each object) and skips to that class's actions, the way OSTW calls a virtual method. With one class, the call is that class's actions and nothing else; with none, it does nothing. A method with a subroutine name, `void TakeDamage(Number amount) "Take Damage";`, is compiled once as that subroutine and each call is a Call Subroutine. Without one, each call has the choice and the actions where it is.

A call generates actions, so it can't be in a rule's condition. A method that ends up calling itself through an interface needs a subroutine name, as with class methods.

`interface` is a keyword only where an interface is declared, so it still works as a name elsewhere. The visual editor lists interfaces under Advanced. An interface's page lists its methods (add, rename, delete), those of the interfaces it includes, and the classes that implement it with what each still needs: "Add missing methods" adds them with no actions yet. A class's page has an IMPLEMENTS card, where "+ Implement an interface" names one after the class's `:` and adds the methods it needs, and its methods say which interface they implement. Renaming an interface's method renames the classes' methods and every call too.

</details>

<details>
<summary><b>Properties</b></summary>

A property reads like a field, and assigning it runs actions: a health that stays from 0 to 100, a score that updates a HUD when it changes. `get:` is the value it gives when it is read, and `set` holds the actions that run when it is assigned, with the new value as `value`:

```
globalvar Number deaths;

class Zombie
{
    Number health = 100;

    # From 0 to 100. A zombie set to 0 dies.
    public Number Health
    {
        get: health;
        set
        {
            health = Min(Max(value, 0), 100);
            if (health == 0)
                deaths += 1;
        }
    }
}

globalvar Zombie zombie;

rule: "Hit"
{
    zombie = new Zombie();
    zombie.Health -= 30;
}
```

`=`, `+=`, `-=` and the other operators, `++` and `--` all run the set: `zombie.Health -= 30` sets it to what it was, less 30. The get is a value anywhere, rule conditions included (`if (zombie.Health < 50)`), and compiles as a macro does. A property can also be at the top of a file, where it is assigned by its name alone (`Number Score { get: score; set { score = Max(value, 0); } }`, then `Score += 10;`), or static in a class.

There are no properties in the workshop: assigning one puts its set's actions where it is assigned, as calling a method does. When the set reads `value` once, at its start (as above), the assigned value goes in its place, so `zombie.Health -= 30` compiles to what you would write by hand:

```
Set Global Variable At Index(_objectVariable_0, Global Variable(zombie), Min(Max(Subtract(Value In Array(Global Variable(_objectVariable_0), Global Variable(zombie)), 30), 0), 100));
If(Compare(Value In Array(Global Variable(_objectVariable_0), Global Variable(zombie)), ==, 0));
    Modify Global Variable(deaths, Add, 1);
End;
```

A set that reads `value` more than once, or after it has changed something, first keeps it in a variable, one for each place the property is assigned, as a method's parameter is. To share one variable, give the set a subroutine name, which compiles it once: `set "Set Zombie Health" { ... }`. Who can assign a property can be narrower than who can read it: `private set { ... }`. A property with only a get is a macro: `public Number Twice { get: health * 2; }` is `public Number Twice: health * 2;`. For now, a struct's property and a generic class's can't have a set, and a property with a set can't be virtual. The visual editor lists properties on the class page and opens a set's actions like a method's; assigning one reads "Modify Health(Global.zombie, Subtract, 30)".

</details>

<details>
<summary><b>Records</b></summary>

A record is a group of values that belong together and never change: `record Stats(Number Hp, Number Speed = 5);`. `new Stats(100)` makes one, with its values in order (`Speed` is 5 when left out; named values work too, as in `new Stats(Speed: 2, Hp: 50)`). `stats with { Hp = 50 }` makes a copy with some values changed, and `==` and `!=` compare every value:

```
# A zombie's stats.
record Stats(Number Hp, Number Speed = 5);

globalvar Stats stats;
globalvar Stats boss;

rule: "Start"
{
    stats = new Stats(100);
    boss = stats with { Hp = 500 };
}

rule: "Faster"
{
    stats = stats with { Speed = stats.Speed + 1 };
}

rule: "As strong as the boss" if (stats == boss)
{
    BigMessage(AllPlayers(), "As strong as the boss!");
}
```

A record is a struct, so it is a variable for each value (`stats_Hp` and `stats_Speed`). Its values can't be assigned one by one: `stats.Hp = 5` is an error that says to use `with`. That way a record changes only as a whole, through the variable that holds it. `with` is the struct literal `{Speed: stats.Speed + 1, ..stats}`, and assigning a copy to the variable it copies sets only what changes, so the "Faster" rule is the single action `Set Global Variable(stats_Speed, Add(Global Variable(stats_Speed), 1))`. `stats == boss` is `stats_Hp == boss_Hp && stats_Speed == boss_Speed`.

A record can have members after its values, as a struct can (`record Stats(Number Hp) { public Stats Healed: this with { Hp = 100 }; }`), type arguments (`record Pair<T>(T First, T Second);`), and other records as values. Arrays of records, player variables and class fields work as they do for structs, and `with` copies any struct. A value with a default is also where a variable of the record starts: `globalvar Stats stats;` starts with `Speed` at 5, which the "Initial Global" rule sets. The visual editor has a page for each record (its values, "+ Add value", its members) and shows a copy as "Global.stats with {Hp: 50}".

</details>

<details>
<summary><b>Switch expressions and complete switches</b></summary>

A switch expression picks a value: the result of the first arm whose value matches. `or` joins values, and `_` matches anything:

```
enum BossPart { Cannon, Shield, Core }

globalvar BossPart part;
globalvar Number damage;
globalvar Number heat;

rule: "Damage"
{
    damage = part switch { BossPart.Cannon => 10, BossPart.Shield or BossPart.Core => 20 };
    heat = part switch { BossPart.Core => heat * 2, _ => heat + 1 };
}

rule: "Hit"
{
    switch (part)
    {
        case BossPart.Cannon:
            damage += 5;
            break;
        case BossPart.Shield:
        case BossPart.Core:
            damage += 1;
            break;
    }
}
```

A switch expression is a value, so it works anywhere a value does, rule conditions included. In the workshop it is If-Then-Else, the last arm without a test when the arms handle everything: `heat = If-Then-Else(Compare(part, ==, 2), Multiply(heat, 2), Add(heat, 1))`. When the value is one of the project's enums, numbered 0, 1, 2... as enums are unless their members say otherwise, with three members or more, and every result is a constant, it is the lookup instead: `damage = Value In Array(Array(10, 20, 20), part)`. Every arm is worked out, whichever is chosen, so an arm can't run actions (a method with actions is an error that says to use a switch statement).

A switch over one of the project's enums must handle every member: a switch statement without a case for each member, or a `default`, is an error that names the missing members, and so is a switch expression without an arm for each, or `_`. A switch expression over anything else needs `_`. Workshop enums such as `Hero` are not checked: a switch picks a few heroes, and the others are meant to do nothing. Members that hold values are named by patterns, `Circle(radius)` (see Patterns and when in switches). In the visual editor, a switch that misses members has an "Add missing cases" button, and a switch expression reads "Switch(Global.part, BossPart.Cannon → 10, BossPart.Shield or BossPart.Core → 20)".

</details>

<details>
<summary><b>Null safety</b></summary>

`?` after a type says its values may be null: `playervar Player? target;`. Such a value must be checked before it is used as if it couldn't be, and the compiler warns where it isn't:

```
playervar Number marks;
playervar Player? target;

rule: "Mark the closest enemy" Event.OngoingPlayer
if (IsButtonHeld(EventPlayer(), Button.Interact))
{
    target = ClosestPlayerTo(PositionOf(EventPlayer()), OppositeTeamOf(TeamOf(EventPlayer())));
    if (target == null)
        return;
    target.marks += 1;
    SmallMessage(target, "Marked!");
}
```

Without the `if (target == null) return;`, `target.marks += 1` warns "target may be null here: check it first, as in if (target != null), or give a value for null, as in target ?? …". In the workshop, an action on a null player does nothing and a value read from one is 0, so `PositionOf(target)` sends a bot to the middle of the map. These are the mistakes the warning catches.

- **What is checked:** a variable, field or parameter declared with `?`, and what a method declared `Player? Find()` gives back. A warning comes when such a value is read through (`target.marks`, `zombie.Hurt()`), given to an action or a value that needs a player (`Teleport(target, …)`; `EntityExists(target)` and the like take null), or put where `?` isn't (a variable, a parameter, what a method gives back).
- **What counts as a check:** the block of `if (target != null)` (or `EntityExists(target)`, `IsAlive(target)`, `target` alone), the rest of the block after `if (target == null) return;` (or `break`, `continue`, `Abort()`, `Loop()`), the right of `target != null &&`, a branch of `target != null ? … : …`, the `else` of `if (target == null)`, and a rule whose conditions check it.
- **Assignments:** `target = EventPlayer()`, `new Zombie()` or a checked value say it isn't null. Any other value (`ClosestPlayerTo(…)`) says it may be again, and an assignment in a branch or a loop undoes a check after it.
- `target ?? HostPlayer()` is target, or the host when target is null: `If-Then-Else(Compare(target, !=, Null), target, Host Player)`. `target!` says target isn't null here, and is just `target` in the workshop.

Only players, classes and interfaces can be marked `?`. The checks are warnings, as in C#, so a check the compiler can't follow doesn't stop a mode from compiling. Code without `?` compiles and warns as it always did. The visual editor shows the warnings on rows, `?` in types, and "May be null" in "+ Add … variable".

</details>

<details>
<summary><b>Tags</b></summary>

A tag is a word with `@` before a `globalvar`, a `playervar` or a macro, that does a common workshop job for it:

```
enum Difficulty { Easy, Normal, VeryHard }

@Setting("Zombies", "Starting wave", min: 1, max: 50)
globalvar Number startWave = 1;
@Setting("Zombies", min: 0.5, max: 3)
globalvar Number goldScale = 1.0;
@Setting("Zombies")
globalvar Difficulty difficulty = Difficulty.Normal;

@Hud("Wave")
globalvar Number wave;
@Hud(location: Right) @Inspect
playervar Number gold;

rule: "Start"
{
    wave = startWave;
}

rule: "Reward" Event.OnFinalBlow
{
    gold += 10 * goldScale;
}
```

- **`@Setting("Category", "Name")`** makes the value a lobby setting, which the host can change in the lobby's Workshop settings; the value given is its default. A `Number` is Workshop Setting Integer between `min:` and `max:` (0 and 100 unless given), or Workshop Setting Real when one of its numbers is written with a point (`0.5`, `1.0`). A `Boolean` is a toggle, a `Hero` a choice of hero, and one of the project's enums a choice of its members ("Very Hard" for `VeryHard`). The name can be left out: it is then the variable's, in words (`goldScale` is "Gold Scale"). Settings are listed in the order they are declared, unless `order:` says otherwise. On a macro (`Number wavesToWin: 20;`) there is no variable: each use is the setting. The default must be written out, since the lobby makes the setting before the game starts.
- **`@Hud("Label")`** shows the value on the screen, "Wave: 3", in one HUD text made in the Initial Global rule and reevaluated, so it keeps up. For a player variable, each player sees their own (Local Player). `location:` is `Left` (the default), `Top` or `Right`.
- **`@Inspect`** logs each assignment in the code (`=`, `+=`, `++`...) to the Workshop Inspector: "wave = 3", and for a player variable the player's name, then ".gold = 10".

`@Hud` and `@Inspect` go on globalvars and playervars, and `@Setting` on macros outside classes too; a tag anywhere else, an unknown tag or a tag given twice is an error. In the visual editor, tags show as chips on the Variables page ("lobby setting", "on screen", "logged"), and a variable's "Tags…" adds, changes or takes them away.

</details>

<details>
<summary><b>Class modifiers</b></summary>

A class can be `abstract` or `sealed`, a method `abstract` or a `sealed override`, and a variable `readonly` or `const`:

```
const Number MaxZombies = 20;
readonly globalvar Number startWave = 1;

abstract class Enemy
{
    public readonly Number spawnTime;
    public Number health = 100;
    public const Number Bounty = 10;

    # How fast it moves: each kind of enemy says.
    public abstract Number Speed();
    public abstract void Attack(Player target);
}

class Zombie : Enemy
{
    public constructor()
    {
        spawnTime = TotalTimeElapsed();
    }

    public override Number Speed(): 4;
    public override void Attack(Player target) { Damage(target, null, 10); }
}

sealed class Runner : Enemy
{
    public sealed override Number Speed(): 9;
    public override void Attack(Player target) { Damage(target, null, 5); }
}
```

- **`abstract class Enemy`** can't be made with `new Enemy()`: code makes the classes that extend it, and keeps any of them in an `Enemy` variable. Only an abstract class has abstract methods.
- **`public abstract Number Speed();`** has no body. Each class that extends Enemy must override it, unless it is abstract too, and the compiler says which override is missing and how to write it. Calling `enemy.Speed()` runs the override of the object's class, as with `virtual`. When every override is a macro (`: 4;`), the call is a value with no actions, so it works in a rule's conditions. When only one class overrides it, the call goes straight to that override.
- **`sealed class Runner`** can't be extended, and a **`sealed override`** can't be overridden again by the classes below it.
- **`readonly`** goes on a field, a `globalvar` or a `playervar`. Only its starting value sets it, plus, for a field, the constructors of its class and of the classes that extend it (`spawnTime = TotalTimeElapsed();`, or `this.spawnTime`). Setting it anywhere else is an error. The constructors of the classes that extend it can set it because in OSTW, `new Zombie()` runs only Zombie's constructor, not Enemy's. For the same reason, a constructor in an abstract class never runs, and the compiler warns about one. A readonly struct field is set where the struct is made (`{ Position: ... }`).
- **`const`** is a value fixed when the code compiles: a number, string, `true` or `false`, enum member, or a Vector of those, or a sum of other consts. It takes no variable, and each use is its value, which the compiler adds up where it can (`MaxZombies * 2 + 1` is 41). A const field belongs to its class, so code reads it as `Enemy.Bounty`. A value worked out when the game starts (`TotalTimeElapsed()`, `HostPlayer()`) can't be const: use `readonly globalvar` for it.

The words are new only in these places, so old code that uses `abstract`, `sealed` or `readonly` as a name still compiles. In the visual editor:

- a class's head has a drop-down for class, abstract class or sealed class;
- a field's kind can be each object, readonly, static, static readonly, or const;
- an override's kind can be override or sealed override;
- an abstract class's "+ Add method" can add an abstract method;
- a class that lacks an abstract method's override says so, with "Override them";
- readonly and const show as chips on the Variables page.

</details>

<details>
<summary><b>Extension methods</b></summary>

`this` before a function's first parameter lets code call the function on a value of that parameter's type, as if the type had the method:

```
playervar Number score;
globalvar Number[] spawnTimes;

# Heals a player by an amount, and says so.
void Heal(this Player player, Number amount)
{
    Heal(player, null, amount);
    SmallMessage(player, <"+<0> health", amount>);
}

Number Doubled(this Number value): value * 2;
Number Latest(this Number[] times): LastOf(times);

rule: "Heal on spawn" Event.OngoingPlayer
{
    EventPlayer().Heal(50);
    score = score.Doubled().Doubled();
    score += spawnTimes.Latest();
}
```

- **`EventPlayer().Heal(50)` is the call `Heal(EventPlayer(), 50)`**, with the value before the dot given first. It compiles to the same workshop code, and the value before the dot is worked out once. `Heal(EventPlayer(), 50)` still works.
- **Where `this` goes:** only on the first parameter of a function or macro outside classes and structs, and not with `ref` or a default value. A method of a class or struct is already called on one of its objects. The compiler says what is wrong when `this` is anywhere else.
- **What it works on:** players, numbers and the other workshop types, the project's classes, structs and enums, and arrays. With a type argument, `T First<T>(this T[] list)` works on any array. Calls can be chained: `score.Doubled().Doubled()`. A value of a type the function doesn't take is an error: "Heal is called on a Player, not on a Number".
- **A type's own method wins.** When `Zombie` has a `Bite` method, `zombie.Bite(3)` calls that one, and the compiler warns where the extension method is declared: "Zombie already has Bite: target.Bite(…) calls that one, so call this one as Bite(target, …)".
- **Null safety:** on a `Player?`, a function whose first parameter is `this Player?` needs no check, and one whose first parameter is `this Player` warns as any other use does.

Subroutines and `async` work as they do for any function. In the visual editor:

- a row reads the way the workshop runs it, with the value first: "Heal(Event Player, 50)";
- the outline says what each one is called on ("on a Player");
- a function's page has a "Called:" drop-down: on a value (it adds `this`) or plainly only. Changing it to plainly only rewrites each call on a value as a plain call, across files, as one undo step;
- the picker lists them under "Functions on values".

</details>

<details>
<summary><b>Namespaces</b></summary>

A namespace keeps names apart, so two parts of a mode can each have a `count` or a `Spawn` of their own, and a project's own `Set` or `Clamp` doesn't clash with the library's. `namespace Name { ... }` puts what is inside in it; `namespace Name;` at the top of a file puts the whole file in it. Code outside writes the namespace's name first, and `using Name;` at the top of a file lets that file write the names alone:

```
import "!OSTW library/library.ostw";
import "effects.ostw";
using Shapes;

globalvar Number total;
globalvar Number clamped;
globalvar Library.Set<Number> sizes;

// The project's own Clamp: Clamp here is this one, Library.Clamp the library's.
Number Clamp(Number value): Min(value, 10);

namespace Shapes
{
    globalvar Number count;
    enum Kind { Circle, Square }

    # Fired when a shape is made.
    event Made(Kind kind);

    Number Area(Kind kind, Number size): kind == Kind.Circle ? size * size * 3 : size * size;

    namespace Round
    {
        Number Rim(Number size): size * 6;
    }
}

rule: "Make shapes" Event.OngoingPlayer
{
    total += Area(Kind.Square, 2);           // Shapes's, through "using Shapes;"
    total += Shapes.Round.Rim(1);            // a using doesn't bring the namespaces in it
    Shapes.count += 1;
    Effects.count += 1;                      // another namespace's count
    Made(Kind.Circle);
    clamped = Clamp(25) + Library.Clamp(25, 0, 5);
    sizes.Add(total);
}
```

`effects.ostw`:

```
// Everything in this file is in Effects.
namespace Effects;
using Shapes;

globalvar Number count;

on Made
{
    count += 1;
}

void Flash(this Player player)
{
    SmallMessage(player, "Flash");
}
```

- **Writing a name:** `Shapes.count`, `Shapes.Area(...)`, `Shapes.Kind.Circle`, `new Shapes.Box(4)` and types such as `Shapes.Box box` work anywhere. Inside the namespace (or a namespace in it), and in a file with `using Shapes;`, the name alone works too. A dotted name such as `namespace Shapes.Round` makes a namespace in a namespace.
- **The nearest name wins:** the namespace the code is in, then the ones around it, then the project's top level, then the file's usings (the first one first), then the library. The same name in two namespaces is two things, and doesn't conflict.
- **The library is the namespace `Library`.** Its names still work without `Library.`, but the project's own names come first: with its own `Clamp`, `Clamp(...)` is the project's and `Library.Clamp(...)` the library's; with its own `Set`, `Library.Set<Number>` is the library's collection. The library's own code never sees the project's names, so a project's `Clamp` can't change what the library does. Nothing changes in the library's files, and a project that has none of the library's names compiles exactly as before.
- **Everything can go in a namespace:** rules, variables, functions, classes, structs, enums, events and listeners, sequences, machines, interfaces, records, properties and extension methods. An extension method is called on a value only where its namespace is seen.
- **Warnings:** when two usings bring the same name ("Thing is in both Alpha and Beta: here it means Alpha's (its using comes first). Write Beta.Thing for the other"), and when a namespace has the name of a type, variable or function around it (then `Name.Something` reads that).
- **Limits:** player variables are read on players, so `EventPlayer().count` reads the `count` of any namespace. A listener names its event alone (`on Made`), so it goes in the event's namespace or in a file with a using of it. A using brings a namespace's names, not the namespaces in it (`Shapes.Round.Rim`, not `Round.Rim`). A project can't have a namespace called `Library`.

In the visual editor:

- the outline tags each item that is in a namespace with its name, and its page says "in namespace Shapes";
- a row reads a variable the way the code writes it ("Modify Global Variable(Shapes.count, Add, 1)"), and an event, sequence or machine by its whole name ("Fire Shapes.Made(Kind.Circle)");
- the picker writes a name alone where that reaches it ("Fire Made" inside Shapes or with its using) and with its namespace elsewhere ("Fire Shapes.Made"), and offers only the functions on values whose namespace the code sees;
- the Namespaces page of each file lists its namespaces (with Rename, which changes every file) and its usings (with "+ Add using" and Remove), and has "+ Add namespace";
- an item's page has "Move to namespace…" when its file has namespace blocks: it moves the item into one, or out of them.

</details>

<details>
<summary><b>Destructors and owned fields</b></summary>

A class can say what deleting one of its objects does. Its `destructor` runs actions, and each `owned` field's effect, text or other entity is destroyed, so a deleted object leaves nothing behind in the game:

```
globalvar Number zonesLeft;
globalvar Zone[] zones;

class Zone
{
    public Vector center;
    public Number size;
    protected owned Any ring;
    protected owned Any label;

    public constructor(Vector center, Number size)
    {
        this.center = center;
        this.size = size;
        ring = CreateEffect(AllPlayers(), Effect.Ring, Color.Red, center, size);
        label = CreateInWorldText(AllPlayers(), "Zone", center + Up() * 2);
        zonesLeft += 1;
    }

    # Runs when a Zone, or a BossZone, is deleted, while its fields can still be read.
    destructor()
    {
        zonesLeft -= 1;
        PlayEffect(AllPlayers(), PlayEffect.RingExplosion, Color.Red, center, size);
    }
}

class BossZone : Zone
{
    owned Any icon;

    public constructor(Vector center)
    {
        this.center = center;
        size = 10;
        ring = CreateEffect(AllPlayers(), Effect.Ring, Color.Purple, center, size);
        label = CreateInWorldText(AllPlayers(), "Boss zone", center + Up() * 2);
        icon = CreateIcon(AllPlayers(), center + Up() * 3, Icon.Skull);
        zonesLeft += 1;
    }

    destructor() "Boss zone cleanup"
    {
        BigMessage(AllPlayers(), "The boss zone is gone");
    }
}

rule: "Make zones"
{
    zones = [new Zone(Vector(0, 0, 0), 5), new BossZone(Vector(20, 0, 0))];
}

rule: "Remove the first zone" Event.OngoingPlayer
if (IsButtonHeld(EventPlayer(), Button.Interact))
if (CountOf(zones) > 0)
{
    delete zones[0];
    ModifyVariable(zones, Operation.RemoveFromArrayByIndex, 0);
}
```

- **What `delete` runs, in order:** the destructor of the object's class, then the destroy actions of its owned fields, then the same for the class it extends, and so on up. Then the object is deleted as before. Deleting a BossZone runs its destructor, then Destroy Icon, then Zone's destructor, Destroy Effect and Destroy In-World Text. The destructor runs while the object's fields can still be read (`center`, `size`).
- **Through a base class, an interface or `Any`:** delete runs the cleanup of the object's own class. When the classes the value can be have different cleanups, the delete checks the object's class first: an If when one cleanup covers some of them, a switch for several. An abstract class's destructor runs for the classes that extend it. A class with no destructor and no owned fields deletes exactly as before, and so does a class whose destructor is empty.
- **What an owned field can hold:** what these actions give back, destroyed with the matching action:
  - Create Effect, Create Beam Effect and Create Projectile Effect: Destroy Effect;
  - Create Icon, Create HUD Text, Create In-World Text, Create Progress Bar HUD Text and Create Progress Bar In-World Text: their Destroy actions;
  - Start Damage Over Time, Start Heal Over Time, Start Damage Modification, Start Healing Modification and Start Assist: their Stop actions;
  - Add Health Pool To Player: Remove Health Pool From Player;
  - Create Dummy Bot: Destroy Dummy Bot, only if the bot still exists, so it never removes another bot in that slot.
- **Setting an owned field:** set it with `=` and the create action itself (`ring = CreateEffect(...)`), in a constructor, a method or its starting value, or with `null`. Anything else is an error, and so are `+=` and `++`, and so is a create action of another kind. The compiler learns what the field holds from the create action, so a helper function that gives back an entity can't set it. A field that no create action sets gets a warning. If code destroys an owned entity itself, it should set the field to `null` afterwards, so delete doesn't destroy it again.
- **Where they go:** `owned` goes on a class's fields, not on a static field, a const, a macro, a property, an array, a struct's field or a global variable. A class has one destructor, with no parameters or modifiers, and a `#` comment before it shows when hovering over it. Structs and records have no destructor, as nothing deletes a value, and nor does an interface (the classes that implement it have theirs).
- **Cost:** a destructor compiles inline at each delete, or, with a subroutine name (`destructor() "Boss zone cleanup"`), as that subroutine. When a delete can be of several classes, each class's case has its whole chain, so a base class's part is repeated for each class that extends it: a subroutine name on the base destructor keeps that small. When a destructor runs and the deleted value isn't `this` or a local variable, the object is first kept in an extended variable, because the destructor could change what the value gives (`zones[0]` above). Without class generations, a delete with a cleanup also checks the object isn't deleted already, so deleting the same reference twice runs its cleanup once.
- **Limits:** `return` ends a destructor early, and what the owned fields hold is still destroyed. A destructor can delete objects of other classes, but not one that can be of its own class (directly, through a function, or through a base class, interface or `Any` value): that is recursion, which is an error.
- **Two fixes in OSTW's classes:** in a chain of three classes (`Tile : Square : Shape`), a field of the middle class and one of the last could share a variable, depending on which class code used first. Each class's fields now come after those of the classes it extends. And a `#` comment before a constructor was a parse error: now it documents the constructor as one does a method, shown when hovering over `new Zone(...)` and in signature help, with ``- `size`: ...`` lines for its parameters.

The words are new only in these places, so old code that uses `destructor` or `owned` as a name still compiles. In the visual editor:

- a class's page has a WHEN DELETED card: its destructor (Open, Delete), then a "Destroy Effect(ring)" row for each owned field, with what it holds ("holds an effect"), or a warning when no create action sets it yet;
- "+ Add destructor" adds one and opens it; the destructor's page lists its actions and says when they run;
- a field's kind can be owned or readonly owned. Making a field owned that code sets with something else asks first, and shows where.

</details>

<details>
<summary><b>Tuples and multiple returns</b></summary>

A tuple is several values as one, so a method can give back more than one. `(Vector at, Vector facing) SpawnFor(Team team)` gives back a position and a direction; `(at: v, facing: f)` or just `(v, f)` is the value it returns, and `spawn.at` reads one of them:

```
# Where a team spawns, and which way it faces.
(Vector at, Vector facing) SpawnFor(Team team)
{
    if (team == Team.Team1)
        return (at: Vector(-40, 0, 0), facing: Right());
    return (Vector(40, 0, 0), Left());
}

# Rings to stand in: where, and how big.
globalvar (Vector at, Number radius)[] zones = [(Vector(0, 0, 0), 5), (Vector(20, 0, 10), 8)];
playervar (Number now, Number best) streak;

rule: "Rings"
{
    foreach ((Vector at, Number radius) zone in zones)
        CreateEffect(AllPlayers(), Effect.Ring, Color.Red, zone.at, zone.radius);
}

rule: "Spawn" Event.OngoingPlayer
if (HasSpawned(EventPlayer()))
{
    define spawn = SpawnFor(TeamOf(EventPlayer()));
    Teleport(EventPlayer(), spawn.at);
    SetFacing(EventPlayer(), spawn.facing, Relative.ToWorld);
}

rule: "Elimination" Event.OnElimination
{
    streak.now += 1;
    if (streak.now > streak.best)
        streak.best = streak.now;
}

rule: "Died" Event.OnDeath
{
    streak.now = 0;
}

rule: "Five in a row" Event.OngoingPlayer
if (streak == (5, 5))
{
    BigMessage(EventPlayer(), "Five in a row!");
}
```

- **In the workshop:** a tuple is a variable for each value, named after it, as a struct is. `define spawn = SpawnFor(...)` is `spawn_at` and `spawn_facing`, the method gives them back in `returnValue_SpawnFor_at` and `returnValue_SpawnFor_facing`, and `zones` is two arrays, `zones_at` and `zones_radius`. `streak == (5, 5)` is `streak_now == 5 && streak_best == 5`, and `!=` is true when any value differs.
- **Types:** two values or more, of any type: numbers, vectors, players, arrays, structs, classes, other tuples and method types (`((Number) => Number add, Number start)`). `(Number, Vector)[]` is an array of tuples. One type in parentheses is still that type, `(Number)[]`, and `(Number, Number) => Number` is still a method type. A class field can be `readonly (Number, Number) spot`, and now `readonly (Number) => Number triple` too (before, `readonly` wasn't read before a method type).
- **Names:** they're optional. A value with no name is called by its position: `(Number, Vector) pair` has `pair.Item1` and `pair.Item2`. Values are kept by position, so a tuple fits any tuple with the same types in the same order, whatever the names: `(Number hp, Number shield) mine = Strongest();` works when Strongest gives back `(Number health, Number armor)`. A name in a tuple value that the tuple it goes into calls something else gets a warning: "The name hp isn't used: (Number health, Number armor) calls its 1st value health". Tuples and structs never fit each other, even with the same names.
- **Where they work:** as what a method gives back (subroutines and recursive methods too), and as parameters, variables (global, player, local, class fields, `readonly` ones, default values), arrays (`Filter`, `SortedArray`, `Map`, `foreach`, `IndexOf`, `Contains`, `ModAppend`), switch expressions, `? :`, generic methods (`T` is worked out from a tuple), extension methods, interface methods and event values. `SpawnFor(team).at` reads one value of a tuple a method gives back.
- **Errors:** a tuple of one value ("A tuple has two values or more"), two values with the same name, a `void` value, names in a method type's parameters, setting a value of a tuple a method gives back (`Strongest().health = 5`), and tuples of other types or lengths. `with` and the spread `{..value}` are for structs and records: for a tuple, write a new one.
- **Taking a tuple apart:** `(at, facing) = SpawnFor(team);` sets a variable for each value, and `define (at, facing) = SpawnFor(team);` makes new ones. See Destructuring, below.
- **A fix in how OSTW sets a struct:** it sets the values one by one, so a value that read one set before it got the new value. `range = (range.high, range.low)` gave both values the old high, `pair = {a: 5, b: pair.a}` gave `b` the new `a`, `stats with { Hp = stats.Speed, Speed = stats.Hp }` swapped nothing, and `pairs.ModRemoveByIndex(pairs.Length - 1)` removed the last `a` but the `b` before the last, so the arrays fell out of step. Now such a value is worked out into a variable first, which is one action more. A struct whose values don't read what is set before them compiles as before. This covers variables, array elements, class fields, player variables, appends, removes and a recursive method's parameters.
- **Fixes in OSTW's struct arrays,** found because a tuple array is one: storing a filtered or sorted struct array (`big = pairs.Filter(...)`) kept every element, and setting an array from a filter of itself (`pairs = pairs.Filter(...)`) changed the indexes while it was being set; indexing a filtered struct array gave the unfiltered element, and indexing a struct array that isn't a variable crashed the compiler; `foreach` over a filtered struct array went through the whole array; a `Map` that gives structs after a `Filter` or sort read its structs as indexes; the length of a `Map` that gives structs counted the lambda's first value (`pairs.Map(pair => {a: pair.b + 1, b: pair.a}).Length` was `Count Of(Add(Current Array Element, 1))`), which also broke a `Filter` or `foreach` after it, and the length of a `Slice` was the whole array's; a switch expression whose values are structs crashed; and `? :` between two struct arrays gave the first one's length and values. The emulator now knows Sorted Array, Is True For Any, Is True For All and Current Array Element.

In the visual editor, a tuple value reads as it is written, `Set Player Variable(Event Player, streak, (now: 0, best: 0))`, and the Variables page shows tuple types as they are written. The dialogs that ask for a type or parameters ("+ Add method", "+ Add constructor", interface methods, events) take tuple types, and a new method that gives back a tuple starts with `return (0, 0);`. The picker has a Tuples group: "Keep what SpawnFor gives back" (a new variable, named after the method), "Set Event Player.streak" for a tuple variable, "Set Event Player.streak.best" for one of its values, and "Compare Event Player.streak.best" in conditions.

</details>

<details>
<summary><b>Destructuring</b></summary>

Parentheses on the left of `=` take a tuple, or a record, apart: each value goes into its own variable. `(low, high) = (high, low);` swaps two variables, and `define (at, facing) = SpawnFor(team);` keeps what a method gives back in two new ones:

```
globalvar Number low = 10;
globalvar Number high = 2;
globalvar (Number id, Vector at)[] spots = [(1, Vector(0, 0, 0)), (2, Vector(20, 0, 10))];
record Stats(Number Health, Number Speed);
globalvar Stats tank = new Stats(150, 90);

(Vector at, Vector facing) SpawnFor(Team team)
{
    if (team == Team.Team1)
        return (Vector(-40, 0, 0), Right());
    return (Vector(40, 0, 0), Left());
}

rule: "Spawn" Event.OngoingPlayer
if (HasSpawned(EventPlayer()))
{
    define (at, facing) = SpawnFor(TeamOf(EventPlayer()));
    Teleport(EventPlayer(), at);
    SetFacing(EventPlayer(), facing, Relative.ToWorld);
    (Number health, Number speed) = tank;
    SetMaxHealth(EventPlayer(), health);
    SetMoveSpeed(EventPlayer(), speed);
}

rule: "Sort"
if (low > high)
{
    (low, high) = (high, low);
}

rule: "Rings"
{
    foreach ((Number id, Vector at) in spots)
        CreateEffect(AllPlayers(), Effect.Ring, Color.Red, at, id * 2);
}
```

- **New variables or ones that exist:** `(at, facing) = ...` sets variables that exist: locals, globals, player variables, class fields (`zombie.hp`), array elements (`list[i]`), a struct's values (`range.low`) and properties. `(Vector at, Vector facing) = ...` makes new local variables, and so does `define (at, facing) = ...`, which gives each the type of its value. They mix: `(Number hp, define shield, total) = ...` makes hp and shield and sets total. `_` skips a value, and `Number _` skips one whose type is checked.
- **Inside:** parentheses in the parentheses take a tuple in a tuple apart, `((x, y), size) = ...`, and a record's values come in the order it declares them, so `(Number health, Number speed) = tank;` above reads Health, then Speed.
- **Loops:** `foreach ((Number id, Vector at) in spots)` and `foreach (define (id, at) in spots)` take each value of an array apart. There is no variable for the whole value: the loop's index is named after the first new variable, and `id` reads `spots_id[id]` straight from the array. A `for` loop takes them apart in its start and its step: `for ((i, j) = (0, 10); i < j; (i, j) = (i + 1, j - 1))`.
- **All the values first:** every value is worked out before any variable is set, so `(low, high) = (high, low)` swaps. Then each variable is set in turn, left to right, with its own Set Variable action. A variable's index is read when it is set: `(i, list[i]) = (1, 5)` sets `list[1]`, as in Python and JavaScript.
- **In the workshop:** what a method gives back goes straight into the variables, `define (at, facing) = SpawnFor(...)` is two Set Variable actions, and no tuple variable is made. Only a value that reads a variable set before it in the same statement is worked out first into an extended variable, so a swap is 3 actions, one more than its two sets, and a 3-way rotation is 5. A value set to itself, `(x, y) = (x, 5)`, sets nothing. A property's set runs with its value, and since it could change anything, the values after it that aren't constants are worked out first.
- **Checks:** each value is checked as `=` checks it, and one going into a new variable with a type must be that type: "The 2nd value is a Vector, which can't go into b, a Number". The number of values must match ("(Number health, Vector at) has 2 values, not 3: give a variable for each, or _ to skip one"), only `=` takes a tuple apart (not `+=`), and only a tuple or a record can be taken apart. Null checks, owned fields (the create action written in the tuple value), `@Inspect` and a `#` comment before it work as they do for an assignment.
- **Fixes found on the way:** a `for` loop whose start was anything but a declaration or an assignment, such as `for (Reset(); i < 3; i++)`, dropped it without a word: now any statement starts a for loop. An owned field set with a create action only in a rule got the warning that no create action sets it. And `with` on a variable that doesn't exist gave a second error, "Any is neither".

In the visual editor, the statement reads "Set Global.low, Global.high = (Global.high, Global.low)", or "Define at, facing = SpawnFor(Team Of(Event Player))" when every variable is new. A new variable among ones that exist reads "fresh (new)". The new variables are the rule's local variables from then on, so a new tuple variable is offered in the picker's Tuples group ("Set corner", "Set corner.x"). A foreach reads "For Each((id, at) in Global.spots)". The picker's Tuples group has "Take apart what SpawnFor gives back", which adds `define (at, facing) = SpawnFor(...)` with a variable for each value: values with no name are value1, value2..., and a name the rule uses already gets a number.

</details>

<details>
<summary><b>Operators</b></summary>

A struct or a record can give operators, so code adds, scales and compares its values as it does numbers. With `Vec2 operator +(Vec2 left, Vec2 right)` in `Vec2`, `spot + step` adds two Vec2 values and `spot += step` moves `spot`:

```
# A point on the ground.
struct Vec2
{
    public Number X;
    public Number Y;

    public Vec2 operator +(Vec2 left, Vec2 right): {X: left.X + right.X, Y: left.Y + right.Y};
    public Vec2 operator -(Vec2 left, Vec2 right): {X: left.X - right.X, Y: left.Y - right.Y};
    public Vec2 operator *(Vec2 vector, Number scale): {X: vector.X * scale, Y: vector.Y * scale};
    public Vec2 operator *(Number scale, Vec2 vector): vector * scale;
    public Vec2 operator -(Vec2 value): {X: -value.X, Y: -value.Y};
    public Boolean operator ==(Vec2 left, Vec2 right): left.X == right.X && left.Y == right.Y;
}

globalvar Vec2 spot;
globalvar Vec2 step = {X: 1, Y: 0};
globalvar Vec2 goal = {X: 10, Y: 0};

rule: "Walk"
if (spot != goal)
{
    spot += step;
    Wait(1);
    LoopIfConditionIsTrue();
}

rule: "Turn back"
if (spot == goal)
{
    step = -step;
    goal = goal + 10 * step;
}
```

- **What an operator is:** a static method of its struct, named by its operator, whose values are the two sides (`left` and `right` above, but any names do). A value after `:` makes it a macro, so `spot += step` compiles to what would be written by hand, `spot_X = spot_X + step_X` and `spot_Y = spot_Y + step_Y`, with no variable or action of its own. A body in braces runs actions as a method's does and gives its value with `return`; it is inlined where it is used, so it can't be used in a condition or in a switch expression's arms.
- **Which:** `+ - * / % ^` and `== != < <= > >=` with two values, and `-value` and `!value` with one. One value must be the struct the operator is in; the other can be anything, on either side: `10 * step` above uses `*(Number, Vec2)`. `&&` and `||` can't be operators: they work out their right side only when they need it, and an operator works out both. Generic and single structs have them too (`struct Pair<T>`, `single struct Pair`).
- **Made from others:** `+=`, `-=`, `*=`, `/=`, `%=` and `^=` use the operator, when it gives the struct back: `spot += step` is `spot = spot + step`. `!=` is the opposite of `==` when only `==` is given (and `==` of `!=`), as `spot != goal` above; nothing else is made from another, so `<` doesn't come from `>=`. A record's own `==` replaces the one that compares every value.
- **Where:** in actions and conditions, a switch expression's patterns, a property's `+=`, array elements and player variables. Hover, go to definition and find uses work on an operator where it is used, and its declaration counts its uses. It can't be renamed: it isn't a name. `operator` is still a name everywhere else, for variables, parameters and methods.
- **Checks:** where it is declared: "An operator goes in the struct or record whose values it works on", "operator + takes two values, its left side and its right: (Vec2 left, Vec2 right)", "One of operator *'s values must be a Vec2, the struct it is in", values with no defaults and no `ref`, "operator / must give a value", not private, virtual or recursive, no two alike ("Vec2 already has an operator for Vec2 - Vec2: this one would never be used"), and no `this` in it ("An operator has no 'this': it works on its values, as left and right in Vec2 operator +(Vec2 left, Vec2 right)"). Where it is used: both sides' structs having one for the same values, in `spot * twice` or `spot *= twice` ("Both Vec2 and Scale have an operator * for these values: remove one of them"), one that uses Event Player in a rule without one ("The operator Vec2 + Vec2 uses a restricted value of type 'Event Player'."), one with a body in a condition ("The operator Vec2 + Vec2 runs actions (its body is a block), so it can't be used here: give it a value after ':' instead"), and a `+=` whose operator gives something else ("Operator '*=' cannot be applied to the types 'Vec2' and 'Vec2': Vec2 * Vec2 gives a Number, not a Vec2.").
- **Fixes found on the way:** `!spot` on a struct crashed the compiler, and `-spot` was taken for a Number. Without an operator, both now say "Operator '!' cannot be applied to the type 'Vec2'.", as `-` and `!` on a value that is only ever an action's setting, such as `Relative.ToWorld`, now do too (the compiler failed on that as well). An operator that couldn't be used also gave a second, misleading error where its value went ("Operator '=' cannot be applied to the types 'Vec2' and 'Any'"). `this` in a static method, or in a static variable's value, was accepted and then crashed the compiler; it now says why there is none ("Make is static, so it has no 'this': it belongs to Thing, not to one of its objects").

In the visual editor, a struct's or record's page has an OPERATORS card. It lists each operator as code uses it ("Vec2 + Vec2"), what it gives and its value, with Edit (Open for one with a body), Uses and Delete. "+ Add operator" asks for the operator, the types of its values and what it gives (a Boolean for a comparison), and writes a first value field by field, such as `{X: left.X + right.X, Y: left.Y + right.Y}`; a record without braces gets them. The picker's Operators group changes a struct variable with an operator ("Global.spot += Vec2") or, in conditions, compares one ("Global.spot == Vec2"). Hovering an operator in a rule says which one it runs ("Vec2's operator +: {X: left.X + right.X, Y: left.Y + right.Y}").

</details>

<details>
<summary><b>Generic constraints</b></summary>

A generic class, struct, record or method can say what its type parameters must be, with `where T : Damageable`. A `T` value then has the interface's methods, and a type given for `T` must implement it:

```
# Anything that can be hurt.
interface Damageable
{
    void TakeDamage(Number amount);
}

class Zombie : Damageable
{
    public Number Health = 100;
    public void TakeDamage(Number amount) { Health -= amount; }
}

class Turret : Damageable
{
    public Number Armor = 50;
    public void TakeDamage(Number amount) { Armor -= amount / 2; }
}

# A group of things that can be hurt.
class Pool<T> where T : Damageable
{
    public T[] Members = [];

    public void HitAll(Number amount)
    {
        foreach (T member in Members)
            member.TakeDamage(amount);
    }
}

# A method can have them too.
void HitEach<T>(T[] targets, Number amount) where T : Damageable
{
    foreach (T target in targets)
        target.TakeDamage(amount);
}

globalvar Pool<Zombie> horde;
globalvar Pool<Damageable> defenses;

rule: "Blast"
{
    horde = new Pool<Zombie>();
    horde.Members = [new Zombie(), new Zombie()];
    defenses = new Pool<Damageable>();
    defenses.Members = [new Zombie(), new Turret()];
    horde.HitAll(10);
    defenses.HitAll(10);
    HitEach(horde.Members, 5);
}
```

- **What a constraint is:** an interface, or a class of the project (one at most), after the type's name and the types it extends, or after a method's parameters (`void HitEach<T>(T[] targets) where T : Damageable`). One clause for each type parameter, which can name several types: `where T : Damageable, Healable`. Records have them after their values: `record Pair<T>(T Left, T Right) where T : Damageable;`.
- **What a `T` value has:** the methods of its interfaces, and the variables and methods of its class (which it can set: `member.Health -= 1`). It can be used where one of them is expected, as in `Damageable first = Members[0];` or a `Damageable` parameter.
- **What it compiles to:** the method of the class `T` is where the code is used. `horde.HitAll(10)` above runs Zombie's `TakeDamage` directly, with no switch, as `zombie.TakeDamage(10)` would; a class that extends Zombie and overrides it is switched on as usual. Only `T` as the interface itself, as in `defenses`, runs the interface's switch over every class that implements it. A type parameter given another one (a `Pool<T>` inside an `Outer<T>`) is followed to the type in use.
- **Checks:** a type given for `T` that doesn't fit, as a variable's type, in `new`, after `:` or worked out from a call ("Number can't be Pool's T: T must implement Damageable (where T : Damageable)"); another type parameter given without the same constraint ("T can't be Pool's T: T must implement Damageable, so Outer's T needs the same constraint (where T : Damageable)"); and what a clause can name ("Number can't be a constraint: a constraint is an interface or a class", "T can have one class as a constraint, and it has Enemy: a value can't be of two classes", "Wrong has no type parameter called Other: it has T", "T already has a where clause: put all of its types in one, as in where T : Damageable, Healable"). Calling a method on a `T` without a constraint says how it gets one: "...(T has no methods: a type parameter gets them from a constraint, as in where T : Damageable)". The check of a type given for `T` waits until every where clause is read, so a type can be used before it is declared.
- **Editor:** hovering a `T` says its constraints (`T : Damageable`), a generic method's hover ends with its where clause, `where` is shown as a keyword, and renaming the interface renames it in where clauses. `where` is still a name everywhere else.

In the visual editor, a generic class's, struct's, record's or method's page has a TYPE PARAMETERS card: each type parameter with its constraints as chips (× takes one away, and with the last the clause goes), what a type given for it must be, "+ Constraint" on each row and "+ Add constraint" under them, which ask for an interface or a class (only interfaces once it has a class). The header's badge shows the where clause (`<T> where T : Damageable`), a generic method's heading its type parameters (`Function: HitEach<T>(T[] targets)`), hovering a call through a `T` says which method runs, and the picker's "Methods of type parameters" group calls them on a field or parameter of type `T`.

</details>

<details>
<summary><b>Team variables</b></summary>

`teamvar` declares a variable with a value for each team, as `playervar` declares one with a value for each player. A team's value is read and set through a team, and in a rule for each player the name alone is the event player's team's:

```
# Points this round.
teamvar Number score;
# Each team starts with 3 lives.
teamvar Number lives = 3;

rule: "Kill"
Event.OnFinalBlow
{
    # The killer's team.
    score += 1;
}

rule: "Death"
Event.OnDeath
{
    # The victim's team.
    TeamOf(EventPlayer()).lives -= 1;
}

rule: "Win"
if (Team.Team1.score >= 20 || Team.Team2.score >= 20)
{
    DeclareTeamVictory(Team.Team1.score >= 20 ? Team.Team1 : Team.Team2);
}

rule: "Scoreboard"
{
    CreateHudText(AllPlayers(), <"Team 1: <0>   Team 2: <1>", Team.Team1.score, Team.Team2.score>, null, null, Location.Top, 0,
        Color.White, Color.White, Color.White, HudTextRev.VisibleToAndString, Spectators.DefaultVisibility);
}
```

- **What it is:** one global variable holding an array, Team 1's value first and Team 2's second. A starting value is each team's (`lives` above starts as `Array(3, 3)`), and a team variable can be of any type: a struct keeps an array for each of its fields, and an array starts as `[]` when it is given one, as any array variable does.
- **What it compiles to:** what would be written by hand. A team written out is its place: `Team.Team1.score` is `Global.score[0]`. Any other team is worked out where it is used, as `team == Team 2` (true is 1): `score += 1` above is `Global.score[Team Of(Event Player) == Team 2] += 1`. In a mode without teams every player's team is All Teams, which reads and writes Team 1's.
- **Where:** a team value can be written out (`Team.Team2.score`), come from a function (`TeamOf(player).score`, `winner.Opposite.score`), or be kept in a variable of type `Team`. Team variables work in conditions, functions, classes' methods and HUD texts.
- **Checks:** the name alone in a global rule ("The variable 'score' is a team variable, and a global rule has no event player whose team it could be: say whose, as in Team.Team1.score or TeamOf(player).score"), `Team.All.score` ("All Teams has no score: a team variable has a value for Team 1 and one for Team 2..."), a name team values have already ("Every team value has Score already (the team's score in the game): give the team variable another name"), and `teamvar` where it can't go: in a class or struct, on a parameter, a method or a rule's variable, with `globalvar` or `playervar`, on a macro, a property or a const, or with tags (a HUD text can show `Team.Team1.score` itself). `teamvar` is still a name everywhere else.
- **Editor:** hovering one says `teamvar Number score`, where its values are, and how code reaches a team's; `teamvar` is shown as a keyword.
- **Found on the way:** the emulator had no `Opposite Team Of`; it has now. Not fixed: a starting value that reads a variable declared after it crashes the compiler ("The variable second is not assigned to an index"), for `globalvar` as for `teamvar`.

In the visual editor, the Variables page has a TEAM table, with each team variable's type and starting value ("3, for each team") and "+ Add team variable", and the outline counts them ("2 global · 0 player · 2 team"). Rows read as the workshop runs them, `Set Global Variable At Index(score, 0, 0)`, `Modify Global Variable At Index(score, Team Of(Event Player) == Team 2, Add, 1)`, `Global.score[0]`, and hovering one says what a team variable is. The picker's Team variables group sets a team's value (`Team.Team1.score = 0`, the team to change), and in a rule for each player the event player's team's (`score += 1`); in conditions, it compares one.

</details>

<details>
<summary><b>Rules of a class</b></summary>

A class can have rules, which run by themselves for each of its objects, with `this` the object as in its methods. `rule every 0.25` is one rule that goes over all of them on that interval; `rule for drone`, where `playervar Drone drone;` holds a player's object, is a rule for each player whose `drone` holds one:

```
class Turret
{
    public Number Heat = 0;

    # One rule for every turret: each hot one cools, 4 times a second.
    rule every 0.25
    if (Heat > 0)
    {
        Heat -= 1;
    }
}

# Each player's drone.
playervar Drone drone;

class Drone
{
    public Number Fuel = 100;

    # A rule for each player whose drone holds one: Event Player is the player.
    rule: "Burn fuel" for drone every 1
    if (Fuel > 0)
    {
        Fuel -= 1;
        SmallMessage(EventPlayer(), <"Fuel: <0>", Fuel>);
    }

    rule: "Crash" for drone
    Event.OnDeath
    {
        Fuel = 0;
    }
}

globalvar Turret[] turrets;

rule: "Setup"
{
    turrets = [new Turret(), new Turret()];
    turrets[0].Heat = 10;
}

rule: "Launch"
Event.OngoingPlayer
{
    drone = new Drone();
}
```

- **Two kinds:** a rule over every object (`every` and how often) is one global rule however many objects there are: it has no Event Player, and its conditions are checked for each object. A rule for a player variable's object (`for` and the variable) is the workshop's own rule for each player: it can take an Event, a Team and a Player (Ongoing - Each Player by default), Event Player is the player, and with `every` it runs again while its conditions hold. Both run for the objects of the classes that extend the class too.
- **What it compiles to:** what would be written by hand. The rule over every Turret is `For Global Variable(TurretEach, 1, Count Of(Global._classIndexes), 1)`, an `If` on the object's class and the conditions, the actions, then `Wait(0.25, Ignore Condition)` and `Loop`; a wait in its actions holds up the objects after it, and `return` goes on to the next object. The rule for each player's drone has the object's class and the conditions as its conditions (`Global._classIndexes[Event Player.drone] == 1`, 1 being Drone's class ID here), then its actions, then `Wait(1, Ignore Condition)` and `Loop If Condition Is True`. A class the code never uses (no `new`, no variable of its type) has no rules in the workshop. A rule's name is optional: without one, it is named by its class and what it runs on ("Turret: every 0.25", "Drone: for drone").
- **Checks:** a rule over every object without an interval, or with an Event, Team or Player, or whose interval is a field (each object has its own, and the loop waits once for all of them); `for` a name that isn't a player variable, or one whose type can't hold the class's objects ("count holds a Number, which can't be a Drone: give it the type Drone, as in playervar Drone count;"); `Event.OngoingGlobal` on a rule for a player variable's object; a rule in a struct, a record or a class with type parameters; `for` and `every` on a rule outside a class; and Event Player in a rule over every object. `every` is still a name everywhere else.
- **Editor:** `for` and `every` are keywords there, `for drone` is a use of `drone` (renaming it renames it there too), and a `#` comment before a rule describes it, as one before a method does.

In the visual editor, a class's page has a RULES card: each rule with its comment and its name (or what it runs on), what it runs for and how often ("every 0.25 seconds, for each Turret", "for each player's drone · Player Died"), its conditions and actions, and Open, Disable and Delete. "+ Add rule" asks what it runs for (each object, or the object of each player variable that can hold one), how often and a name, and opens the new rule. A rule's page is a rule's, with a RUNS card in place of its event: what it runs for (changing it rewrites the rule's head; a rule over every object loses its Event, Team and Player), Every, and for a player variable's object its Event, Team and Player. Its conditions and actions read the class's fields as the object's, and the picker offers what has an event player only in a rule for each player.

</details>

<details>
<summary><b>Builds: #if lines and map builds</b></summary>

`#if`, `#elif`, `#else` and `#endif` lines choose the code a build compiles, as in C#. The build's symbols are kept in the project's ds.toml, with the maps it is for:

```toml
symbols = ["DEBUG"]
maps = ["Hanamura"]
```

```
globalvar Number score;
globalvar Number speed;

#if DEBUG
// Only in builds with DEBUG.
rule: "Debug HUD"
{
    CreateHudText(AllPlayers(), <"score: <0>", score>, null, null, Location.Left, 0, Color.White, Color.White, Color.White,
        HudTextRev.VisibleToAndString, Spectators.DefaultVisibility);
}
#endif

rule: "Setup"
{
#if DEBUG
    score = 100;
#elif TESTING
    score = 50;
#else
    score = 0;
#endif
    // In a build for Hanamura alone, this just sets speed to 1.2.
    speed = CurrentMap() switch { Map.Hanamura => 1.2, Map.Ilios => 1.5, _ => 1 };
}
```

- **#if lines:** a line starting with `#if`, `#elif`, `#else` or `#endif` (spaces before it are fine). A condition is symbol names with `!`, `&&`, `||` and parentheses (`#if DEBUG && !TESTING`); a symbol the build doesn't have is false, and names are case-sensitive. `#if false` leaves code out of every build. A `#` comment that starts with "if" stays a comment with a space after the `#` (`# if the player dies`), and so do `#ifdef` and an `#if` inside a `/* */` comment.
- **What it compiles to:** only the parts the build has. The rest is left out before the file is read, so it can hold anything, even code that doesn't compile yet, and every line keeps its place: errors and hovers point at the lines as written. Imported files are built with the same symbols, and an `import` can be under an `#if`.
- **Map builds:** `maps = ["Hanamura"]` builds for those maps alone, named as OSTW writes them (`Kings_Row`) or as the workshop does (`King's Row`). Every test of the current map is worked out: `CurrentMap() == Map.X` and `!=`, Array Contains and Index Of Array Value of the current map in a list of maps, and then what they decide: `!`, `&&`, `||`, `? :`, a `CurrentMap() switch`, an `if` (only the parts that can run stay) and a rule's conditions (a rule for other maps is left out, and a map test that holds is dropped). In a build for several maps, what all of them answer the same way is worked out too. The library's map data keeps only the built map's: its map tables go from 7401 characters to 254 in a build for Hanamura. `CurrentMap()` as a value stays as it is, and so does a condition written `true` or `false`. Without maps, nothing changes.
- **Checks:** a wrong `#if` line says what to write ("This #if has no #endif", "Expected ) to close the (", "Write #elif for another condition: #else takes none", "Expected && or || before 'player dies'. A comment that starts with 'if' needs a space after the #"...), and so does a map that isn't one ("'Hanamra' isn't a map: the build's maps are written as OSTW writes them, like Hanamura or Kings_Row").
- **VS Code:** open files are read with ds.toml's symbols, the lines the build leaves out are faded, and ds.toml offers `symbols` and `maps` while typing. Code an `#if` leaves out isn't checked, and renaming doesn't reach it.
- **Not changed:** compiling from the command line (`Deltinteger <file>`) reads no ds.toml, as before, so its builds have no symbols and are for every map.
- **Found on the way, not fixed:** `CompareMap(Map.Hanamura)` is an error ("Expected a map value.") in every build.

In the visual editor, the right panel has a Build box under Entry: each symbol the project's #if lines test, ticked when the build has it, "+ Symbol", and the maps ("Every map", or chips with × and "Add a map…"), kept in ds.toml. After a compile it says which rules a map build left out ("Left out 1 rule for other maps: On Ilios"), and the outline tags them "other maps". A rule's actions and conditions show their #if lines as rows ("#if DEBUG", built or left out) and the lines the build leaves out ("Lines 9–10 left out of this build (#if DEBUG)", with "Build with DEBUG"). A rule under an #if is tagged in the outline and on its page ("with DEBUG"), and a part left out at the top of a file is listed under "Left out of this build", with a page of its own. A class's page lists the #if parts between its members above its cards ("Lines 12–17 with DEBUG left out · public void Show()"). "#if…" on a rule and "#if" on an action put #if and #endif lines around it; "Every build" and "Remove #if" take them away, and Edit changes a condition. The picker's Maps group adds "The current map is …", "If on a map" and "Value for each map" (a switch over the build's maps).

</details>

<details>
<summary><b>Work spread over ticks: paced loops and work queues</b></summary>

A long loop, or a burst of work from many players at once, can do it all in one server tick and push the server load up. A pace after a loop's head spreads it over ticks: `4 per tick` does 4 passes, waits a tick, then does 4 more; `1 every 0.5` waits half a second between passes. A work queue is work any rule can add, done by a rule of its own a few at a time, first added first:

```
playervar Number gold;

# Gives a player gold, 2 players a tick.
workqueue Reward(Player player, Number amount) 2 per tick
{
    player.gold += amount;
    SmallMessage(player, <"+<0> gold", amount>);
}

rule: "Final blow"
Event.OnFinalBlow
{
    Reward.Add(EventPlayer(), 25);
}

rule: "Heal everyone"
{
    // 4 players, a tick's wait, 4 more...
    foreach (Player player in AllPlayers()) 4 per tick
    {
        Heal(player, null, 50);
    }
}

rule: "Busy"
if (Reward.Count > 10)
{
    SmallMessage(AllPlayers(), "Handing out gold...");
}
```

- **Paced loops:** `for`, `while` and `foreach` take a pace after their head: how many go in a batch, then `per tick` or `every` and the seconds. The count can be any number value (`CountOf(AllPlayers()) / 3 per tick`): one worked out as the game runs is rounded up, and is at least 1; one written as a number must be a whole number, 1 or more. The first batch runs at once, nothing waits after the last, and `continue` and `break` work as before. A foreach reads its array again on each pass, as it always has: when the array can change during the waits (a player leaving), copy it into a variable first.
- **What a paced loop compiles to:** a wait at the top of each pass but the first, `If(passes > 0 && passes % 4 == 0)`, `Wait(0.016, Ignore Condition)`, `End` (1 at a time needs no `%`; a count worked out as the game runs is `Max(Round To Integer(count, Up), 1)`). A foreach counts its passes with its own index, and so does `for (i = 0; n; 1)` with its variable. Other loops get a variable that counts them (`loopPasses`), set to 0 before the loop; in a recursive method each call has its own.
- **Work queues:** `workqueue Name(values) pace { actions }` at the top of a file or in a namespace; without a pace it goes 1 per tick. `Name.Add(values)` adds work from any rule, `Name.Count` is how much waits, and `Name.Clear()` drops it. The actions run once for each piece of work, first added first, in a rule of the queue's own: a wait in them pauses the queue, not the rule that added the work, and `return` goes on to the next piece.
- **What a work queue compiles to:** an array for each value (`RewardPlayer`, `RewardAmount`; a count, `TidyWaiting`, for a queue without values). Add sets a value at the end (`Global.RewardPlayer[Count Of(Global.RewardPlayer)] = …`, so an array or null takes one place), and Clear empties them. The rule "Work queue: Reward" is Ongoing - Global, with the condition `Count Of(Global.RewardPlayer) > 0`. It takes the first of each array into the values (`First Of`, then `Remove From Array By Index(…, 0)`) and runs the actions. For more than 1 at a time, that is inside `For Global Variable(RewardBatch, 0, 2, 1)`, with `Abort If Condition Is False` for when nothing is left. Then come `Wait(0.016, Ignore Condition)` (or the seconds) and `Loop If Condition Is True`. A queue nothing adds to has no rule and no variables.
- **Checks:** a count that isn't a whole number 1 or more, or isn't a number; a wait of 0 seconds or less; a pace with a word missing ("Write 'per tick', or 'every' and the seconds: 4 per tick, 1 every 0.5", "Write how many go between waits first"). For work queues: `playervar` ("A work queue is the game's: one rule takes its work. Give the player as a value instead"), a struct value, `ref` and `in` values, Event Player in its actions (its rule is the game's), a name that is taken (`Respawn` is a workshop action), a work queue in a class or struct, and Add or Clear in a condition. `per`, `tick`, `every` and `workqueue` are still names everywhere else.
- **VS Code:** `per`, `tick`, `every` and `workqueue` are colored as keywords. A work queue's name has a hover (its values, pace and what Add, Count and Clear do), go to definition, and rename.
- **Found on the way, not fixed:** `for (x = 2; 8; 2)` on a variable the workshop can't `For` over (an element of an array, as `slots[1]`, or a class's field) starts at 0 and steps by 1, whatever is written: only a plain variable gets `For Global Variable(x, 2, 8, 2)`.

In the visual editor, a loop's row shows its pace after its head ("For Each(player in All Players(All Teams)) · 4 per tick", "While(…) · 1 every 0.5 seconds"), and its Pace button sets it: never waiting (every pass at once), a tick between batches or some seconds, and how many go in a batch. The outline has a Work queues section with "+ Add work queue" (a name, the values each piece of work has, and how many go in a batch). A work queue's page shows its pace in its head and has a PACE card ("2 at a time, a tick apart", with Change), VALUES IT TAKES (rename each, or Change them), its ACTIONS, "Where it is used" and "Delete work queue". Its uses read as workshop actions on an array ("Add To Reward(Event Player, 25)", "Clear Reward", "Count Of(Reward)"), with help. The picker's Work queues group has "Add To …" and "Clear …" actions and "Work waits in …" conditions.

</details>

<details>
<summary><b>Declarative HUD and effects: shows</b></summary>

An effect, icon or text that should be there only while something holds usually takes a rule to make it, a variable for its ID (Last Created Entity), a rule to destroy it and, for each player, arrays and a rule for players who leave. A show is all of that in one place. It holds create actions, and the compiler keeps their IDs, destroys what they made when the condition stops holding or the player leaves, and makes it again when the condition holds again:

```
playervar Number shield;
globalvar Number round;

# A ring under each player while they have shields.
show ShieldRing for each player while (EventPlayer().shield > 0)
{
    CreateEffect(AllPlayers(), Effect.Ring, Color.SkyBlue, EventPlayer(), 2, EffectRev.VisibleToPositionAndRadius);
}

# The round, at the top, while a round is on.
show RoundText while (round > 0)
{
    CreateHudText(AllPlayers(), <"Round <0>", round>, null, null, Location.Top, 0, Color.White, Color.White, Color.White, HudTextRev.VisibleToAndString);
}

# Each player's name over their head, for as long as they are in the game.
show Nameplate for each player
{
    CreateInWorldText(AllPlayers(), EventPlayer(), EventPlayer(), 1, Clipping.ClipAgainstSurfaces, InworldTextRev.VisibleToPositionAndString);
}
```

- **Shows:** `show Name [for each player] [while (condition)] { create actions }` goes at the top of a file or in a namespace. Without `for each player` there is one for the game; without a condition it is always there. A show holds create actions only: `CreateEffect`, `CreateBeamEffect`, `CreateProjectileEffect`, `CreateIcon`, `CreateHudText`, `CreateInWorldText`, `CreateProgressBarHudText` and `CreateProgressBarInWorldText`.
- **When what it makes is there:** for the game with no condition, it is made once, when the game starts. For the game with a condition, it is made when the condition holds, destroyed when it stops, and made again when it holds again. For each player, it is made for each player while the condition holds for them, players who join later included, and destroyed when it stops holding or they leave. `while (IsAlive(EventPlayer()))` makes it go when the player dies and come back when they respawn.
- **What a show compiles to:** each show is a rule, "Show: ShieldRing". It is Ongoing - Global, or Ongoing - Each Player for `for each player`, and the show's condition is the rule's (a comparison is split, as in `Event Player.shield > 0`). For the game with no condition, the rule is just the create actions: nothing keeps their IDs or destroys them. With a condition, each ID is kept in a global variable (`Global.RoundText = Last Text ID`). The rule then has `Wait Until(!condition, 9999)`, the destroy actions and `Loop If Condition Is True`. For each player, each ID is appended to a global array (`ShieldRing`), beside an array of whose they are (`ShieldRingOwners`). The destroy finds the player's by `Index Of Array Value(Global.ShieldRingOwners, Event Player)` and removes them from both arrays. Initial Global sets those arrays to Empty Array first. A show with several create actions names its variables by kind: `DoorSignText`, `DoorSignIcon`, then `DoorSignIcon2` for a second icon.
- **Players who leave:** when any show is for each player, one more rule, "Show: a player left" (Player Left Match), runs through each such show's owners. For each owner who no longer exists (Entity Exists), it destroys what is theirs, then filters them out of the arrays.
- **Checks:** a statement that isn't a create action ("A show holds create actions only: ..."), Event Player in a show for the game (its rule is the game's), actions in the condition, a method with actions among them ("A show's condition is checked as the game runs, so it can't run actions"), a condition that is a constant, two shows with one name, a show in a class or struct, and `for` without `each player`. A show with nothing in it is a warning, and makes no rule. Another warning covers something seen by everyone (All Players, or all living, dead, on or off objective) whose reevaluation is written without Visible To. Its Visible To is worked out once, so players who join later wouldn't see it ("Players who join after it is made won't see it ..."). `show`, `each` and `player` are still names everywhere else, a type named `show` included.
- **VS Code:** `show`, `each` and `player` are colored as keywords. A show's name has a hover (its head, its `#` comment, when what it makes is there and what it makes) and can be renamed. Nothing else refers to a show by its name.
- **Found on the way, fixed:** `x++` and `x--` weren't counted as actions, though `x += 1` was. A method with `count++` in it could be used in a condition, a rule's or a show's, with no error, and its `++` silently became one of the rule's actions. It is now the same error as for other actions in a condition ("The function 'Bump' cannot be used in a condition because it generates actions.").
- **Not tried in Overwatch:** whether destroying a dummy bot fires Player Left Match. If it doesn't, what a show made for the bot stays until any player leaves: the cleanup checks every owner, whoever left.

In the visual editor, the outline has a Shows section: each show with whom it is for and while what ("each player · while EventPlayer().shield > 0", "the game · always"), and "+ Add show" (a name, the game or each player, and a condition, which can be left empty). A show's page has its name (click to rename), "for each player" or "for the game", its `#` comment and "Delete show". SHOWN FOR switches between each player and the whole game. WHILE shows its condition in workshop words, with Edit and Remove, or "Always: no condition." with "+ Add condition". WHAT IT SHOWS has its create actions. Its "+ Add what it shows" picker offers the eight create actions only, and in a show for the game their positions start at `Vector(0, 0, 0)`, since it has no Event Player. A note says when what it makes is there and names its rule in the workshop. The compiler's problems show on the row they are about.

</details>

<details>
<summary><b>Bit-packed flags and small numbers: @Packed</b></summary>

Workshop makers save variables by packing flags and small numbers into one variable. The Workshop has no bitwise operations, so that is done with arithmetic, which costs elements each time the value is read or set. `@Packed` does it for a variable you choose:

```
enum Weapon { Rifle, Cannon, Laser }

@Packed globalvar Boolean doorOpen;
@Packed globalvar Boolean bossAlive = true;
# Whole numbers from 0 to 15: 4 bits.
@Packed(0, 15) globalvar Number level = 1;
# From -8 to 7, kept as tilt + 8.
@Packed(-8, 7) globalvar Number tilt;
# One of the enum's 3 members: 2 bits.
@Packed globalvar Weapon weapon = Weapon.Cannon;
# Each player's: 1 bit and 10 bits of one player variable.
@Packed playervar Boolean hasKey;
@Packed(0, 1000) playervar Number coins;

rule: "Next level"
if (!bossAlive)
{
    doorOpen = true;
    level += 1;
    weapon = Weapon.Laser;
}

rule: "Coins"
Event.OnFinalBlow
{
    coins += 10;
}
```

- **What it holds:** `@Packed` goes on a `globalvar` or a `playervar`. A Boolean takes 1 bit. A Number takes its lowest and highest values, `@Packed(0, 15)`, and holds whole numbers from the one to the other (4 bits). One of the project's enums takes the bits its members' numbers need (2 bits for 3 members). A workshop variable holds 24 bits: a workshop number holds whole numbers exactly up to 16,777,215.
- **Where it goes:** packed variables are placed in the order they are declared. Each goes in the first shared variable of its kind (global or player) with bits enough left, from its lowest free bit. The shared variables are named `packed`, `packed2`... (`_packed` when the project has a variable named `packed`, which keeps its name).
- **What it compiles to:** what you would write by hand. `level` above is bits 2 to 5 of `packed`, so reading it is `Round To Integer(Global.packed / 4, Down) % 16`: no division for the lowest bits, no `%` for the highest, and `+` the lowest value when it isn't 0 (`- 8` for `tilt`). `=` adds the change in its place, in one action that leaves the others as they are: `level = 5` is `Modify Global Variable(packed, Add, (5 - Round To Integer(Global.packed / 4, Down) % 16) * 4)`. `+=` and `-=` add the value in its place, which for a number written out is one number: `level += 1` is `Modify Global Variable(packed, Add, 4)`. `*=`, `%=`, `^=` and `ModifyVariable` with Min or Max work out the new value and set it. A value set to itself sets nothing. A packed variable alone in its shared variable is set as a variable of its own. Starting values written out are added up into one `Set Global Variable(packed, …)` in the Initial Global or Initial Player rule; one worked out as the game runs, such as a lobby setting, is added in its own place.
- **Booleans:** a packed Boolean reads as 1 or 0, which the Workshop takes as true or false in conditions, `!`, `&&` and `==`. A `@Hud` text shows it as True or False.
- **A player picked at random:** `RandomValueInArray(AllPlayers()).hasKey = true` would pick twice, since `=` reads the player's bits again. The player is kept in an extended variable first (one for global rules and one for player rules). `+=` reads the player once, so it isn't kept.
- **What it costs:** each use costs elements a variable of its own doesn't, so packing is your choice. Hovering `@Packed` gives the cost of each use: for `level` above, reading it costs 8 more elements and `=` 13 more, while `+=` and `-=` cost nothing more with a number written out (3 more with a value worked out as the game runs). Pack flags and small numbers that change now and then, not a value read in a loop every tick. A packed variable with nothing beside it saves no variable, and its hover says so.
- **Checks:** a Number without its range; a range that isn't two whole numbers written out, the highest above the lowest; more than 24 bits; a range on a Boolean or an enum; an enum whose members aren't whole numbers; a type that can't be packed (a Vector, an array...). Then what needs a workshop variable of its own: `persist`, the extended collection (`!`), a variable number, or a link to a workshop variable. A starting value, or a number set with `=`, outside the range or with a fraction. `+=` or `-=` of a fraction, or of more than the range. `/=`, which can make a fraction ("write level = RoundDown(level / …) instead"). A lobby setting whose lowest and highest go past the range, or that has fractions. Chasing one, stopping a chase, a `for` loop counting in one, or handing one to a `ref` parameter, whose method uses it as a variable of its own ("'level' is packed: it is kept in a few bits of a workshop variable shared with others, and this needs a variable of its own"). And `@Packed` on a macro, a property, a `teamvar`, a class's field or a rule's variable.
- **Not packed:** a class's fields. Objects already share their fields' workshop variables, across classes.
- **VS Code:** hovering `@Packed` says where its bits are, which variable it shares and with whom, what it holds, how the workshop reads it, and what each use costs. The variable's own hover, where it is declared and where it is used, says it is packed.
- **Found on the way, fixed:** a `for` loop counting in a variable that needs a While loop (a class's field, an array's item) started at 0 whatever its start and went up by 1 whatever its step (upstream, since 2023): `for (box.count = 5; 8; 1)` ran 8 times, not 3. It now starts at its start and goes by its step, and with a negative step it goes down until it passes the stop, as the workshop's For does (a step worked out as the game runs is checked then). The emulator now counts true and false as 1 and 0 in arithmetic, compares a number with a Boolean by its truth (`1 == True`), and its For goes down for a negative step, as the Workshop does.
- **Found, not fixed (upstream):** `ChaseVariableAtRate(array[0], …)` and `ChaseVariableAtRate(obj.field, …)` compile, and chase the whole variable: the check meant to refuse them is never reached (since 2021). Fixing it would make `for` loops over a class's fields errors, and they work today. Packed variables have a check of their own.

In the visual editor, a packed variable has a "packed" chip on the Variables page, whose hover gives its bits and what each use costs. "Tags…" packs a Boolean, a Number or one of the project's enums ("Pack it into a few bits of a variable shared with other packed variables: saves variables, and each use costs a few elements more"). A Number gets the lowest and highest it holds: whole numbers, at most 24 bits, with its starting value and any lobby setting's range inside them. "Tags…" also changes a Number's range or unpacks a variable. The PACKED card shows each shared variable with a bar of its 24 bits, and each variable in it: its bits, what it holds, and the elements reading it, setting it and adding to it cost more than a variable of its own. Rows keep the variable's name (`Set Global Variable(level, 5)`), and hovering one says how the workshop reads or sets it and what that costs.

</details>

<details>
<summary><b>Compressed arrays: @Compressed</b></summary>

Big arrays written out cost elements: 2 for each number and 7 for each Vector. A string costs a few however long it is, so workshop makers keep map data as text and decompress it at the start of the game (the zombies mode's `local_compressor.py`, the pathfinder's baked nodes). `@Compressed` does it for an array you choose, and the source stays readable:

```
# Spawn points across the map, as written.
@Compressed globalvar Vector[] spawns = [Vector(12.5, 0, -40.25), Vector(13, 0.5, -38), Vector(-71.75, 3, 12), ...];
# Heights rounded to hundredths.
@Compressed(0.01) globalvar Number[] heights = [1.234, 5.678, 0.5, ...];

rule: "Start the round"
{
    WaitUntil(Decompressed(), 99999);
    StartGamemode();
}

rule: "Ready"
if (Decompressed())
{
    BigMessage(AllPlayers(), "Ready");
}
```

- **What it holds:** `@Compressed` goes on a `globalvar` whose value is an array written out, of numbers or of `Vector(…)`s of numbers written out (a value left out of a Vector is 0), all of one kind.
- **How it is kept:** each value comes back as written: each axis (a Number array has one; a Vector array x, y and z) is kept times the smallest number that makes all its values whole (4 for quarters, 100 for hundredths). Or `@Compressed(0.01)` rounds each value to the precision given (halves away from 0), and the hover says the most a value moves. Each axis is counted from its lowest value in base 1024: one character for values under 1024 apart, two under 1,048,576, three up to 16,777,215 (24 bits, which a workshop number holds exactly), and none when every value of the axis is the same. The characters are the 1024 of the zombies mode's alphabet, proven in game: no letters, digits, quotes, backslashes or braces, so the text is written as it is. A string holds 128 characters at most, the workshop's limit, with no item cut between two.
- **What it compiles to:** the rule "Decompress @Compressed arrays" (Ongoing - Global), after the Initial Global and Initial Player rules and before the project's. It sets a table of the characters (only the 128-character pieces the digits reach), then decompresses each compressed array in the order they are declared, one string a tick, so the server load doesn't spike. Mapped Array turns a string's items into values, each digit being `Index Of String Char(Global.DecompressTable, Char In String(Global.DecompressText, Current Array Element + 1))` (here an item's second character). Four Vectors of quarters and halves, 3 characters each, become `Global.spots = Mapped Array(Mapped Array(Array Slice(Global.DecompressRange, 0, 4), Current Array Index * 3), Vector((first - 15) / 4, (second - 5) / 2, third))`, where first, second and third stand for the item's three digits. An array of one string is Set to its values; a longer one starts empty, and a For loop appends each string's. The rule's variables (`DecompressTable`, `DecompressText`, `DecompressIndex`, `DecompressRange`) come after the project's.
- **Decompressed():** true once every compressed array is decompressed, after one tick for each string (and true when nothing is compressed). Until then the arrays are empty or part-filled, so rules that run at the start wait for it, as above. Its flag is a place in the extended collection, and with variables kept between games it starts false again in the Initial Global rule.
- **What it costs:** hovering `@Compressed` compares the elements. 100 Vectors of hundredths across a map cost 702 written out, and 128 compressed (their text and decompress code). 300 numbers under 1000 cost 602 written out, and 35 compressed. Every compressed array also shares the rule, the table and the flag: 8 elements with one piece of the table, up to 31 with all 8. An array too small to pay for its decompress code is warned of, and so are compressed arrays that together save less than they share. The counts are the compiler's element counter's, which counts a string as 2 elements: the game may count a few more for each string (not measured yet), so the compressed side may cost a little more in game.
- **Checks:** a `playervar` ("the array is the same for every player"), `persist`, or `@Setting` or `@Packed` beside it. A value that isn't an array written out, a value in it that isn't a number written out or a Vector of them (the error points at that value), numbers and Vectors mixed. A precision that isn't one (0.3, 2, 0: 1 must be a whole number of it). Values needing more than 10 decimals ("give @Compressed a precision, as in @Compressed(0.001)"), and values beyond 16,777,215, or more than that apart, with a precision or without. And `@Compressed` on a macro, a `teamvar`, a class's field or a rule's variable. An empty array is warned of and set as written.
- **Not covered:** arrays of arrays, strings, and arrays worked out as the game runs. Each compressed array has its own decompress code, so a few values cost more compressed than written out: the hover, the warnings and the editor say when.
- **Emulator:** it now runs String Length, Char In String, Index Of String Char (comparing characters one by one: a combining mark is a character of its own, as in the alphabet) and String Slice.
- **VS Code:** hovering `@Compressed` says how the array is kept (its strings, the characters an item takes, each axis's scale and range), how many ticks it takes, whether values move and by how much, and the elements written out against compressed. The variable's own hover, where it is declared and where it is used, says it is decompressed at the start of the game.

In the visual editor, a compressed array has a "compressed" chip on the Variables page, whose hover says how it is kept and what it costs. The COMPRESSED card lists the file's compressed arrays: what each holds and in how many strings, its values (as written, or rounded and by how much they move), and its elements written out, compressed and saved. Under it, what every compressed array shares, what they save together, and how many ticks Decompressed() takes. "Tags…" offers compressing only for an array the last compile says it would make smaller, with what it saves ("Compress it: keep the array as text, decompressed at the start of the game (saves 60 elements)"), and a precision to round to (blank keeps each value as written). It also changes the precision or takes the tag away. `Decompressed()` reads "Decompressed" in rows, with its help, and the picker offers "Wait until decompressed" as an action and "Decompressed" as a condition while the project has compressed arrays.

</details>

<details>
<summary><b>Rule templates</b></summary>

Modes often have rules that differ only in a few values: a buy rule for each hero of a shop, at its own spot and price, or a rule for each button of a menu. A rule template writes them once: `for … in [list]` after the rule's name makes a rule for each value of the list as the code compiles.

```
playervar Number money = 1000;

// A rule for each hero the shop sells: the same conditions, at a different spot and price.
rule: "Buy {hero}" for (hero, spot, price) in [
    (Hero.Ana, Vector(10, 0, 5), 500),
    (Hero.Mercy, Vector(-4, 0, 12), 750),
    (Hero.Reaper, Vector(3, 0, -20), 600)
]
Event.OngoingPlayer
if (IsButtonHeld(EventPlayer(), Button.Interact))
if (DistanceBetween(EventPlayer(), spot) < 2)
if (HeroOf(EventPlayer()) != hero)
if (EventPlayer().money >= price)
{
    EventPlayer().money -= price;
    ForcePlayerHero(EventPlayer(), hero);
}

// One name for each value, and a macro's list: "Pick Ability 1", "Pick Ability 2", "Pick Ultimate".
Button[] Picks: [Button.Ability1, Button.Ability2, Button.Ultimate];
playervar Button picked;

rule: "Pick" for button in Picks
Event.OngoingPlayer
if (IsButtonHeld(EventPlayer(), button))
{
    EventPlayer().picked = button;
}

// Team.team: each rule is for its team's players ("Spawn room Team 1", "Spawn room Team 2").
rule: "Spawn room" for (team, room) in [(Team.Team1, Vector(-60, 0, 0)), (Team.Team2, Vector(60, 0, 0))]
Team.team
if (DistanceBetween(EventPlayer(), room) < 8)
{
    Heal(EventPlayer(), null, 20);
    Wait(0.5);
    LoopIfConditionIsTrue();
}
```

- **What it holds:** the list is written out, or is a macro holding one (`Button[] Picks: [...]`, a class's static macro too), because the rules are made as the code compiles: a variable's array is only known as the game runs. Its values are what a condition can hold: workshop values (`Hero.Ana`, `Vector(10, 0, 5)`, `500`, `"Text"`), the project's enum members, tuples and records. `for button in …` gives each value one name; `for (hero, spot, price) in …` takes each value apart as `foreach` does, nested too (`for ((hero, price), spot) in …`), and `_` skips a part.
- **What it compiles to:** a rule for each value, in the list's order, each the rule you'd write by hand. A name reads its value as a macro does, so the value is written in wherever the name is used and nothing is kept in a variable. "Buy Ana" above has `Distance Between(Event Player, Vector(10, 0, 5)) < 2`, `Hero Of(Event Player) != Hero(Ana)` and `Event Player.money >= 500` among its conditions, and the actions `Event Player.money -= 500` and `Start Forcing Player To Be Hero(Event Player, Hero(Ana))`. The template's order number and `disabled` are every rule's: `disabled rule: "Off {n}" 5 for n in [1, 2]` makes two disabled rules, placed as its order says. A variable declared in the rule is each rule's own, as in rules written out one by one: 50 rules made with `Number left = ...;` in them use 50 workshop variables. One declared outside the rule (`playervar Number left;`) is shared by all of them, which is safe while no two of them keep a value in it across a Wait at the same time.
- **Names:** `{hero}` in the rule's name is replaced by that rule's value's words: a workshop enum member's name as the workshop writes it ("Ana", "Soldier: 76", "Primary Fire", "Team 1"), a project enum member's name, a number or a text as written, True or False. Any other value (a vector, a tuple taken whole, a call) gives its place in the list from 1 ("Spot 1", "Spot 2"). A name with no `{…}` gets the first value's words after it, so no two rules share a name: `rule: "Pick" for button in Picks` makes "Pick Ability 1". An empty name is the words alone. A `{…}` that isn't one of the template's names is kept as written, with a warning.
- **Team and Player:** `Team.team` and `Player.slot` take each rule's team or player from one of its names: teams (`Team.Team1`, `Team.Team2`, `Team.All`) for Team, and for Player heroes (`Hero.Ana`, a rule for whoever plays Ana) or a slot's number from 0 to 11 (Slot 0 to Slot 11). As a Team or Player written out does, they make the rules player rules (Ongoing - Each Player) when no Event is written. The Event and everything else are the same for every rule made, each with its own values.
- **Checks:** a list that isn't written out or a macro holding one ("A rule template makes its rules as the code compiles, so its list is written out: ..."), that isn't an array, or whose values run actions, read the template's own names, or are restricted where the rule runs (Event Player in a global rule). A name set in the rule ("The variable 'spot' cannot be set"); names that don't fit the values (`for (a, b) in [(1, 2, 3)]`: "(Number, Number, Number) has 3 values, not 2: give a variable for each, or _ to skip one", or a value that is neither a tuple nor a record); a value of the wrong type where a name is used; a name used outside its rule. `Team.team` whose values aren't teams, `Player.slot` whose values aren't heroes or slots from 0 to 11 ("Player.slot gives each rule the player its slot is: write it as a hero (Hero.Ana) or a slot's number from 0 to 11"), and either one with `Event.OngoingGlobal`. A template in a class ("A rule template goes at the top of a file: a class's rule runs for its objects instead (rule for self, rule every 0.25)"). An empty list makes no rules, with a warning.
- **Fixed on the way:** `new Thing()`, which makes a class's object with actions, compiled without an error in a condition, where no actions run: the condition read the object's place in the extended collection, which the rule's actions only set afterwards. It is now an error there and in a template's list ("new Thing() makes an object with actions, so it can't be where no actions run, as in a condition"). Starting values may still make one (`globalvar Thing[] all = [new Thing(), new Thing()];`), since actions set them.
- **Not covered:** a list worked out as the game runs (go over a variable's array in one rule instead), templates in a class, and an Event or other settings that differ from rule to rule, besides Team and Player.
- **VS Code:** a name's type is the list's values', and its hover says "A value of the template's list: each rule made has its own, written in where this name is used."; Go to definition goes to where the template gives it. `{hero}` in the rule's name is a use of `hero`: it has the same hover, and renaming `hero` renames it there too. The code lens over `rule` counts what all its rules cost together ("3 rules, 6 actions, … elements").

In the visual editor, a template's rule is tagged with how many rules it makes in the outline ("3 rules"), and its page has a MADE FOR EACH card after the EVENT card: a row for each value, with the name of the rule made for it (from the last compile) and its values, a column for each name ("Rule made · hero · spot · price"), the conditions and actions reading the names as they are written. A list written in the rule is edited there: "+ Add value" asks for a value for each name (one box each, written as code: Hero.Ana, 500, "Text", Vector(10, 0, 5)…), and each row has Edit, ↑, ↓ and Delete. A macro's list is shown, with "The values are those of the macro Picks: change them where it is declared." A plain rule's "For each…" asks for the names ("hero", or "hero, price" for several), writes `for hero in []` or `for (hero, price) in []` after its name, and says to add a value for each rule and to write `{hero}` in the name. The EVENT card's Team offers the template's names of teams ("Each rule's team") and Player its names of heroes or numbers, and the outline reads them ("Ongoing - Each Player · each rule's team"). The picker has "This rule's values": for a hero `Hero Of(Event Player) == hero` and `!=`, and Start Forcing Player To Be Hero; for a vector `Distance Between(Event Player, spot) < 2` and Teleport; for a button Is Button Held; for a text Small Message; and for any name a comparison.

</details>

<details>
<summary><b>Position, Direction and units</b></summary>

A Vector can be a place or a way to go, and a Number a time, a distance or an angle. The workshop doesn't tell them apart, so code that teleports a player to a direction, or waits for a distance, runs without a word. Position and Direction, kinds of Vector, and Seconds, Meters, Degrees and Radians, units of Number, say which a value is. They compile exactly as a Vector or a Number, and the compiler warns when a value of one kind is given where another goes.

```
globalvar Position home = Vector(0, 10, 0);
playervar Direction aim;
playervar Seconds since;
@Setting("Game", min: 1, max: 60) globalvar Seconds roundTime = 30;

Direction Away(Position from, Position place): DirectionTowards(place, from);

rule: "Aim" Event.OngoingPlayer
{
    aim = FacingDirectionOf(EventPlayer());
    since = TotalTimeElapsed();
    // A Position plus a Direction times a distance is a Position.
    Teleport(EventPlayer(), EyePosition(EventPlayer()) + aim * 5);
    ApplyImpulse(EventPlayer(), Away(PositionOf(EventPlayer()), home), 10, Relative.ToWorld, ContraryMotion.Cancel);
    // Warning: Teleport's Position takes a Position, and this is a Direction: the place a distance
    // that way is place + direction * distance, or write <Vector> before it to give it as it is
    Teleport(EventPlayer(), aim);
    // Warning: Wait's Time takes Seconds, and this is Meters: write <Number> before it to give it as it is
    Wait(DistanceBetween(EventPlayer(), home));
}
```

- **The kinds:** Position (a place, as Position Of gives) and Direction (a way to go, as Facing Direction Of gives) are Vectors. Seconds (a time, as Total Time Elapsed gives), Meters (a distance, as Distance Between gives), Degrees (an angle, as Horizontal Facing Angle Of gives) and Radians (an angle, as Arccosine In Radians gives) are Numbers. A variable, a field, a parameter, what a method gives back or a generic's type (`List<Position>`) can be one, as with any type.
- **The workshop's kinds:** the workshop's values give theirs. Position: Position Of, Eye Position, Nearest Walkable Position, Ray Cast Hit Position, Spawn Points (a Position[]), the objective's, flag's and payload's. Direction: Facing Direction Of, Direction Towards, Direction From Angles, Vector Towards, Velocity Of, Throttle Of, Up, Forward and the others, Normalize, Cross Product, Ray Cast Hit Normal, Event Direction. Seconds: Total Time Elapsed, Match Time, Ability Cooldown. Meters: Distance Between, Altitude Of. Degrees: the angle values, Arccosine In Degrees and the like. Radians: Arccosine, Arcsine and Arctangent In Radians. Its parameters take theirs. A vector parameter named for a place (Position, Center, Location, Start Position, Eye Position, …) takes a Position, and one named for a way (Direction, Facing, Relative Direction, Offset) a Direction. Wait's Time, Wait Until's Timeout, Set Status's Duration and the other times take Seconds; Players Within Radius's and Create Effect's Radius take Meters; Cosine From Degrees's Angle takes Degrees and Cosine From Radians's Radians. Distance Between takes either: the distance between two directions is how near a player aims. The members do too: `player.Position()` is a Position, `player.FacingDirection()` a Direction, `DistanceTo` Meters and `vector.HorizontalAngle` Degrees; `player.Teleport(…)` and `vector.DirectionTowards(…)` take a Position.
- **Kinds worked out:** a Position plus or minus a Direction is a Position, and a Position minus a Position the Direction between them. Two Directions added or taken from each other are a Direction, and a Direction times or divided by a number is a Direction: a distance or a speed that way. Seconds plus or minus Seconds are Seconds (and the same for each unit). `-direction` is a Direction and `-seconds` Seconds, while the other way from a place is no place. Either of two values (`cond ? a : b`, a switch's arms, an array's values) is their kind when they agree, a Vector or a Number when they don't. A `define` takes its first value's kind: after `define spot = PositionOf(EventPlayer());`, spot is a Position, so `spot = FacingDirectionOf(EventPlayer());` warns.
- **Plain values go anywhere:** a value with no kind (`Vector(0, 10, 0)`, `5`, a Vector variable) goes where any kind goes, and a value of any kind goes where a plain one does. What a plain value makes has no kind, since it could be any: a Position plus a Vector is a Vector, and Seconds times 2 or plus 1 a Number. So code written without kinds gets no warnings from them: only two different kinds warn. A pipe takes what any of its parts takes: `Position | Direction` either kind, `Player | Vector` any vector, and `Player | Position` a player or a Position.
- **Warnings, never errors:** a value of another kind given to a workshop action or value, a method, a variable (its starting value, `=`, a struct's or record's field, `foreach`, taking apart, a lambda's parameter) or given back. Each says how to get the right one where there is a way ("to aim at a place, give DirectionTowards(from, place)", "the place a distance that way is place + direction * distance", "radians * 57.2958 are degrees"), then the way that always works. `<Vector>` or `<Number>` before the value takes its kind off, or a variable is declared as a Vector or Number to hold either ("declare stops as Vector[] to hold either" for a value of an array). Two different units added, taken from each other or compared warn too ("This adds Meters to Seconds, which don't mix"), and so do `+=` and `-=` that would make a variable another kind ("spot holds a Position, and this makes it a Direction").
- **What it compiles to:** exactly what the Vector or Number would. A kind costs nothing in the workshop.
- **Overloads:** of two methods alike but for the kinds they take, `Go(Position place)` and `Go(Direction way)`, the one taking the value's kind is called.
- **Generics:** a `Box<Direction>` where a `Box<Position>` goes warns, and a tuple's values are checked one by one. Kinds make no new copy of generic code: `Box<Position>` and `Box<Vector>` share one.
- **A project's own names:** a project's own type, enum or variable named Position, Direction, Seconds, Meters, Degrees or Radians keeps the name, and compiles as it did: an `enum Direction` is the enum.
- **Lobby settings and packing:** a unit can be a `@Setting` and `@Packed` as a Number can.
- **Fixed on the way:** `-FacingDirectionOf(player)` was typed a Number, so it couldn't be given as a vector ("Cannot convert type 'Number' to 'Player | Vector'"): `-vector` is a Vector now, and a Direction for a Direction. Reading a member through a variable named like a type with no static members (a class's field named `Number`, read as `Number.Y`) crashed the compiler.
- **Not covered:** units of other things (speed, health), and units multiplied or divided (meters per second): a unit times or divided by a number is a plain Number.
- **VS Code:** a kind's hover says what it is ("A place in the world: a Vector, as Position Of gives and Teleport takes. …"), and the warnings show where the values are.

In the visual editor, the dialogs that ask for a type ("+ Add global variable", "+ Add field"…) offer the kinds while typing, and the new-variable dialog says what they are. A field of a kind starts as its Vector or Number does (`Vector(0, 0, 0)`, `0`). On the Variables page, a kind's type has a hover saying what it is ("Position: a place in the world, as Position Of gives. It is a Vector in the workshop; …"). "Tags…" makes a lobby setting of a unit and packs it as it does a Number, and the PACKED card gives its range. The warnings show on the rows. The picker's help for a workshop action or value says what kinds it takes and gives ("Position takes a Position.", "Gives Meters: a distance, as Distance Between gives.").

</details>

<details>
<summary><b>Packages: versions, ds.lock and costs</b></summary>

Code shared between modes (a library, pathfinding, a kit of turrets) is a package: a folder with a `package.toml` giving its name, its version, its layer and the most it costs. A project lists the packages it uses in ds.toml, with the versions it takes, and its files import them by name. `ds.lock` keeps the exact versions a build used, and each compile measures what importing each package adds.

```toml
# packages/turret-kit/package.toml
name = "turret-kit"
version = "1.4.0"
layer = "prefabs"              # std, systems or prefabs
entry = "turrets.ostw"         # what import "@turret-kit"; imports
description = "Turrets that track the nearest enemy."

[dependencies]
ostw-library = "^1.0"

[cost]                         # the most importing it adds
rules = 4
variables = 3
subroutines = 1
elements = 220
```

```toml
# ds.toml
[packages]
ostw-library = "^1.0"                                    # 1.0.0 or later, before 2.0.0
turret-kit = "~1.4"                                       # 1.4.0 or later, before 1.5.0
radar = { path = "../shared/radar", version = "^0.3" }   # a folder elsewhere
```

```
// main.ostw
import "@ostw-library";
import "@turret-kit";
import "@radar/sweep.ostw";   // one file of a package
```

- **Layers:** std, then systems, then prefabs. A std package adds nothing until its code is used (macros, methods, structs: the OSTW library). A systems package runs on its own, with rules and variables of its own (pathfinding). A prefab is a ready-made piece of a game built on them. A package uses only packages of its own layer or below: a std package listing a systems one is an error where the project imports it ("mathx is a std package, so it can't use radar, a systems package: a package uses only packages of its own layer or below (std, then systems, then prefabs)").
- **Where packages are found:** a folder ds.toml gives (`path`, the only one used for that name), the project's packages folder (`packages/<any folder>/package.toml`, so several versions can sit side by side; hidden folders are left out), and the packages that come with OSTW-Expanded: ostw-library 1.0.0 (std: the bundled library, so `import "@ostw-library";` imports what `import "!OSTW library/library.ostw";` does) and pathfinding 1.0.0 (systems). There is no registry and nothing is downloaded: a package is a folder you copy, or a git submodule.
- **Versions:** major.minor.patch, with requirements as Cargo has them: `^1.4` (or `1.4`: 1.4.0 or later, before 2.0.0), `~1.4` (before 1.5.0), `=1.4.2`, `>=1.2`, `<2`, `1.*`, `*`, or several joined by commas, all of which must hold. Before 1.0.0 a new minor version is a breaking one, so `^0.3` stops before 0.4.0. The project builds with one version of each package: the newest that every requirement takes (ds.toml's and each package's `[dependencies]`). Of two copies of the same version, ds.toml's folder comes first, then the project's, then the bundled one.
- **ds.lock:** written next to ds.toml. It holds each package's version, layer, where it was (`source`), a hash of its files (SHA-256; line endings, hidden files and packages inside it don't count) and the packages it uses. It is written only when asked: the editor's Lock, or `Deltinteger --lock [project folder]` (it finds the ds.toml at or above the folder). Compiling never writes it. A build keeps the locked versions while they suit ds.toml, even when a newer one is added. It warns when there is no lock yet, when a package's files changed since it was locked ("turret-kit 1.4.0's files changed since it was locked: it isn't the turret-kit ds.lock has. Lock again if the change is meant"), when the locked version is gone or doesn't suit ds.toml any more, when a package isn't locked yet, and when the lock has a package the project doesn't use any more. Keep ds.lock with the project.
- **What it costs:** after each build, the files of a package the project imports are compiled on their own, with the build's settings (symbols, maps, optimization). What the packages they use cost on their own is taken away. The result is the rules, workshop variables (global and player), subroutines and elements that importing it adds. That is checked against its `[cost]`, the most it may add. There is a warning for a package that doesn't state its cost (with the numbers to write), for one that adds more than it states ("turret-kit states it adds at most 4 rules, 3 variables, 1 subroutine and 220 elements, but importing it adds 5 rules (it states 4) in this build: update [cost] in its package.toml"), and for a std package that adds anything. A std package's `[cost]` may be left out: it is all 0. Calls to a package's code cost what they compile to, where they are, as any code does. A measured cost is kept between compiles until the package or the build changes. Pathfinding states 51 rules, 6 variables, 5 subroutines and 5,733 elements (every map, not optimized); a build for one map adds 11 rules and about 1,800 elements.
- **Checks:** these are errors where the package is imported:
  - a package.toml's problems: no name, version or layer; a name that isn't lowercase letters, digits, `-` and `_`; an entry outside its folder or not there; a `[cost]` missing a part; a std package stating a cost above 0;
  - ds.toml's problems: a requirement that isn't one ("\"latest\" isn't a version requirement: write one like \"^1.2\" (1.2.0 or later, before 2.0.0), …"), or a folder with no package.toml or with another package in it;
  - a package that isn't found ("There's no package called radar: OSTW looks in the project's packages folder (…) and the packages that come with OSTW-Expanded. Found: … For one elsewhere, give its folder in ds.toml: radar = { path = \"../radar\" }");
  - a package with no version that suits every requirement ("No version of radar here suits every package that uses it: the project asks for ^1.0 (1.0.0 or later, before 2.0.0); arena 1.0.0 asks for ^2.0 (2.0.0 or later, before 3.0.0). Here: 1.0.0 (in packages/radar)").

  These are warnings:
  - a package imported by name but not in ds.toml: it is used, and the warning says what to add;
  - a package importing another that its `[dependencies]` doesn't list (an error when the other's layer is higher);
  - a file of another copy of a package, imported by its path;
  - keys in a package.toml that OSTW doesn't use.
- **Not covered:** a registry, or downloading and publishing packages; two versions of one package in one build; what calls to a package's code cost (only what importing it adds).
- **VS Code:** the hover of an `@` import says what the package is (version, layer, description), where it is, how it stands with ds.lock, what importing it adds against what it states, and the packages it uses. Go to definition opens the file it imports, and ds.toml offers `packages` while typing.

In the visual editor, the Packages box on the right, under Build, lists the packages the build uses. Each has its version, its layer, what importing it adds, and a mark when it has something to look at. "+ Package" adds one: the dialog offers the packages found that ds.toml doesn't list, each with its newest version, layer and where it is. It adds `name = "^major.minor"` to ds.toml and imports the package in the open file, unless told not to. Lock (or "Lock again") is there when ds.lock is missing or out of date. The outline has a Packages section, whose page has a card for each package with:
- where it is from;
- the versions ds.toml takes, in words;
- who asks for it, and what it uses;
- how it stands with ds.lock;
- a table of what importing it adds next to what it states, with the parts over marked;
- its problems.

Each card has these buttons:
- "Import it in main.ostw";
- "Change versions" (also on a package that no version suits);
- "State this cost", for a package in the project folder that doesn't state its cost or adds more than it states: it writes the measured numbers into its package.toml's `[cost]`;
- "Take out".

The Imports page names each package import's package and what it adds.

</details>

<details>
<summary><b>Tests: test "..." { assert(...) }</b></summary>

A test checks the project's code by running it. It is a block of actions with checks in it, `assert(...)`. Each time the project compiles without errors, the compiler runs every test in the fork's emulator, with the project's rules. A check that fails is an error on it, with the values it had. Tests are never part of the workshop code.

```
globalvar Number score;
playervar Number coins = 10;

Number Double(Number value): value * 2;

void Reward(Player player, Number amount) "Reward"
{
    player.coins += amount;
}

# Checks doubling.
test "Double works"
{
    assert(Double(4) == 8, "Doubles");
}

test "Rewards" for 2 players
{
    Wait(0.1);
    Reward(HostPlayer(), 5);
    assert(HostPlayer().coins == 15);
}
```

- **Tests:** `test "name" [for 2 players] { actions }` goes at the top of a file or in a namespace. `assert(condition)` or `assert(condition, "what it checks")` checks a value; the game's own code can have them too (Asserts, below). In a test, `assert` is always this one, even in a project with an `assert` of its own. A test is a rule for the game, so Event Player can't be used in it. `test` is still a name everywhere else.
- **How a test runs:** each test runs on its own, in a new emulation. It has the project's rules, its own rule "Test: name" after them, and the players it asks for: Player 1 to Player N, Player 1 the host. The project's rules for each player run for each of them. It runs from the first tick until its actions end (it passed), a check fails, its own actions can't run, or it runs past 300 seconds of game time or 2,000,000 actions in all. `Wait` lets the project's rules run meanwhile: a tick is 0.016 seconds, so `Wait(1)` is 63 ticks.
- **When a check fails:** the error is on its condition: `Test "Double works" failed: value == 8 is false (value is 6)`. A message comes first: `Test "Sums" failed: Both are the same. first + 1 == second - 1 is false (first + 1 is 3, second - 1 is 2)`. A comparison (==, !=, <, <=, >, >=) tells the values of its sides. A side that is written out (`8`, `-1`, `(9)`, `"Red"`, `true`, `null`) isn't repeated. Numbers are told in full (`tenth + 0.2 is 0.30000000000000004`), text in quotes and players by name (`HostPlayer() is Player 1`). A comparison that isn't one workshop Compare, like a record's `==`, tells no values. A condition written over lines is told on one line. The first check that fails ends the test. A check in the game's code fails the test that runs it, with the error on that check (`Test "Damages" failed: Health can't go below zero. hp >= 0 is false (hp is -5)`); the game's rule goes on, and the test ends at the end of that tick.
- **How it can go:** passed; failed (a check, or its own loop that never waits: an error); didn't finish (an error); couldn't run, when its own actions use something the emulator can't work out or run (a warning: "Test \"Where\" couldn't run in the emulator: the emulator can't work out Position Of"); not run, when the project has errors or the compile only analyzes it.
- **What the emulator can't do:** it has no game world. Actions that only act on it (Teleport, Set Status, Play Effect, Set Match Time…) are left out. Those that change values it reads but can't run (the Chase actions, Stop Chasing, Remove Player) aren't left out: the test can't run. A project rule that reads something the emulator can't work out (Position Of, Server Load, Is Game In Progress…) stops on its own and the test goes on. Both are the test's notes, not problems: "Rule \"Each\" for Player 1 stopped in the emulator: the emulator can't work out Position Of.", with "(in its conditions)" or "(in the subroutine Track)" where that is where it stopped.
- **Added to the emulator for tests:** vector math (vector plus or minus vector, times or divided by a number or a vector), division and modulo by zero (0), Square Root, the sines, cosines and tangents and their arcs, Angle Difference, Up, Down, Left, Right, Forward and Backward, Distance Between, Magnitude Of, Normalize, Vector Towards, Direction Towards, Dot and Cross Product, Angle Between Vectors, String Contains, Replace and Split, Remove From Array, Randomized Array (the same order every run), Hero and Color values, Number Of Players (of All Teams: players have no team here), the Destroy All actions, and Stop All Damage Over Time and the like (when there are none to stop). Remove From Array of a value the array has more than once isn't worked out: whether the workshop removes every copy isn't known.
- **Never in the workshop code:** the build that makes the workshop code analyzes the tests (their errors, hovers and renames) after everything else, and what only tests use doesn't count there. A sequence or machine only a test starts, work only a test adds, a class only a test makes and types only a test uses aren't compiled. So the workshop code is the same, byte for byte, with and without tests.
- **What a test compiles to:** a second build, the test build, compiles the project with each test as a rule "Test: name" (Ongoing - Global), and that build is what runs. A comparison keeps its sides first, then checks them: `TestValues = Array(left, right)`, then `If(Not(Compare(TestValues[0], ==, TestValues[1])))`, which sets `TestFailed = Array(which check, message, TestValues[0], TestValues[1])` when no check has failed yet, and aborts. Any other condition is checked as it is. The game's checks compile the same way, without the abort.
- **What it costs:** running the tests compiles the project a second time. On the zombies mode (a 2–3 second compile), one test adds about 1.1–1.4 seconds: the second build and the emulation. A project without tests isn't compiled twice. The editor shows the time the tests took.
- **Packages:** a package's tests are its own. A project using the package neither analyzes nor runs them.
- **Checks:** two tests with one name, a test with no name, players other than 1 to 12, and `for` without a count and `players`.
- **VS Code:** `test` and `players` are colored as keywords. A code lens above each test says how it went ("Passed: 1.02 seconds of game time (64 ticks)", "Failed", "Not run: ..."), worded as in the editor. The hover of its name says how it went, the project's rules that stopped and what was left out.
- **Found on the way, fixed:** the compiler folded Angle Difference of two numbers without its sign: `AngleDifference(10, 350)` became 20, not -20. The workshop's is negative when the second angle is less (this is in upstream OSTW). The emulator also made `Team.All` a team named "All", while Team Of gave "All Teams", so the two never compared equal.
- **Not covered:** a game world (positions, health, line of sight) and teams for test players.

In the visual editor, the outline has a Tests section. Each test says how it went ("Passed · 2 players", "Failed", "Couldn't run", "Not run") and has a green dot when it passed. "+ Add test" asks for a name and its players. A test's page has:
- its name (click to rename), its players and "Delete test";
- RESULT: how it went and why ("Failed: score == 4 is false (score is 3). After 0.02 seconds of game time (1 tick)."), the check that failed marked below (or, for one in the game's code, a link to it: "The check that failed is in the game's code: main.ostw, line 13."), its notes, what was left out, its messages and logs, and how long running it took;
- PLAYERS: None to 12;
- ACTIONS: its checks read "Check Double(4) == 8 · \"Doubles\"", with the failed one marked. On a test's page, "+ Add action" offers "Check" and "Check, saying what it checks" under Tests (other pages offer the game's checks, under Checks).

The Compile box has a Tests line ("Tests: 3 passed, 1 failed") with the time they took. Copying to Overwatch says when a test failed. The workshop code is still copied, since tests aren't part of it.

</details>

<details>
<summary><b>Asserts: checks in debug builds</b></summary>

`assert(condition)` and `assert(condition, "what it checks")` work in the game's own code too: rules, functions, class methods, subroutines, sequences. A build with the symbol `DEBUG` (ds.toml's `symbols`, the ones #if lines test) checks each one where it is. A build without it leaves them out, condition and all, so the game you publish is the same as without them.

```
globalvar Number hp = 100;

void Heal(Number amount)
{
    hp += amount;
    assert(hp <= 100, "Healed past full");
}

rule: "Damage"
{
    hp -= 10;
    assert(hp >= 0, "Health can't go below zero");
}
```

- **A debug build** (`symbols = ["DEBUG"]` in ds.toml) compiles each one to what you'd write by hand. When the condition is false, the Inspector log and every player are told what failed, and the game goes on:
  ```
  If(Global.hp < 0);
      Log To Inspector(Custom String("Check failed: Health can't go below zero. hp >= 0 (hp is {0}) at main.ostw line 13", Global.hp));
      Small Message(All Players(All Teams), Custom String("Check failed: Health can't go below zero. hp >= 0 (hp is {0}) at main.ostw line 13", Global.hp));
  End;
  ```
- **The text:** "Check failed: ", the message as a sentence, the condition as written, the values of a comparison's sides, then the file and the line of `assert(`. A side written out (`0`, `"Turret"`) isn't repeated. The sides are read again for the text, in the same tick with no action between, so they have the values the condition had; a side that uses a random value (`RandomInteger(1, 6)`) isn't told, as read again it would be another value. A message worked out (`assert(hp >= 0, why)`) is a value in the text: "Check failed: {0}. hp >= 0 (hp is {1}) ...". A message of only spaces is no message.
- **As the workshop takes it:** `"` and `\` are escaped, braces become parentheses (`{` would read as a value), and a text longer than a custom string's 128 characters is cut into several, joined. A cut never splits an escape, and a value goes whole into the next string when it doesn't fit.
- **Conditions the compiler works out:** with the output optimized, they need no If. One that always holds (`assert(1 == 1)`) adds nothing. `assert(false, "Never here")` tells "Check failed: Never here at main.ostw line 3" each time it is reached, and `assert(false)` alone "Check failed: reached assert(false) at main.ostw line 3".
- **What it costs:** a check is 17 elements with one side told and a written message, 21 with both sides told or a worked-out message, compiled once for each call of the function it is in. VS Code's hover on `assert(...)` says "Checked in this build, which has DEBUG: 34 elements, compiled 2 times."
- **A release build** (without DEBUG) compiles nothing of it: not its condition, and nothing only it uses (a class it makes, a function only it calls, a lambda in it, a variable only it reads). The workshop code is the same, byte for byte, with and without the asserts. Its condition is still analyzed, for its errors, hovers and renames. VS Code shows the call faded ("Left out of this build: the game's asserts are checked in builds with DEBUG, which ds.toml's symbols set"), and its hover says "Left out of this build: it doesn't have DEBUG."
- **Tests check them in every build:** a check in the game's code that fails while a test runs fails that test, with the error on the check (see Tests). Its rule goes on; the test ends at the end of that tick.
- **A project's own assert:** a project with a function named `assert` keeps it: the game's code calls it, in every build, and nothing is left out. In a test, `assert` is always the built-in, so a test can't pass by calling the project's own.
- **Found on the way, fixed:** the emulator showed a custom string's `\"` and `\\` as written, not as the `"` and `\` the workshop shows (this is in upstream OSTW).
- **Not covered:** an `if` whose body is only checks keeps an empty `If` and `End` in a release build: `if (hp > 100) { assert(false, "Never here"); }` compiles to `If(Global.hp > 100); End;`.

In the visual editor, a check in the game's code reads "Check Global.hp >= 0 · Custom String("Health can't go below zero")", as in a test. In a build without DEBUG its row is faded and tagged "Not in this build"; with DEBUG the tag says what it adds: "Checked: 17 elements", "Checked: 34 elements, compiled 2 times" or "Checked: always true". The Build box offers DEBUG when the project has checks, and says "4 checks (assert) left out of this build: tick DEBUG to check them." or "4 checks (assert) checked in this build, which has DEBUG: 68 elements." "+ Add action" offers "Check" and "Check, saying what it checks" under Checks, unless the project has an `assert` of its own. The help says what a check does in each build.

</details>

<details>
<summary><b>Save codes: progress between games</b></summary>

The Workshop keeps nothing once a game ends, and players can't type text. A save code keeps the variables you choose in a short code. At the end of a game each player copies theirs down; in the next game they type it on a keypad of floating keys to get their progress back. A check in the code catches a mistyped character.

```
enum Weapon { Sword, Bow, Staff }
playervar Number level = 1;
playervar Number gold;
playervar Boolean beatBoss;
playervar Weapon weapon;
playervar Boolean[] quests;

# What each player keeps between games.
playervar savecode Progress
{
    level(1, 50);
    gold(0, 999999);
    beatBoss;
    weapon;
    quests[24];
}

rule: "Ask for a code" Event.OngoingPlayer
{
    Progress.AskForCode(EventPlayer());
}

rule: "Show the code" Event.OngoingPlayer
{
    CreateHudText(EventPlayer(), Header: Progress.Code(EventPlayer()), Location: Location.Right);
}

rule: "Interact, but not while typing" Event.OngoingPlayer
if (IsButtonHeld(EventPlayer(), Button.Interact))
if (!Progress.IsAsking(EventPlayer()))
{
    gold += 10;
    # A new code: the HUD text shows it.
    Progress.Code(EventPlayer());
}
```

- **Save codes:** `playervar savecode Name { … }` keeps each player's variables (playervars), and `savecode Name { … }` (or `globalvar savecode`) the game's (globalvars). It goes at the top of a file or in a namespace, and lists variables declared at the top of a file, in the order the code keeps them:
  - `level(1, 50);` keeps a Number as a whole number from the lowest to the highest (rounded, and kept within them, when the code is made). A `@Packed` Number can leave its range out: it has one already.
  - `beatBoss;` keeps a Boolean.
  - `weapon;` keeps one of the project's enums, whose members' numbers are whole and less than 16,777,216 apart.
  - `quests[24];` and `upgrades[10](0, 5);` keep the first values of an array of those kinds. A load sets the whole array to that many values.
- **Using it:**
  - `Progress.Code(player)` makes the player's code from their variables as they are now, and gives it. The game's save code takes no player. A code is kept (in `ProgressCode`) until the next one is made, so a HUD text showing `Progress.Code(EventPlayer())` shows the newest.
  - `Progress.AskForCode(player)` puts the keypad in front of a player. `Progress.IsAsking(player)` is true while it is open.
  - `Progress.Load(player, code)` checks a code given as text and, when it is right, sets the variables. It gives true when the code was right.
  - Making, loading and asking for a code are actions, so they can't be in conditions.
  - A `test` can make, load and ask for codes too. What only tests use is left out of the game's code.
- **The code:** its characters are `23456789CFGHJMPQRVWX`: no vowels (so no words), and none that look like another (0 and O, 1 and I, 5 and S…). A dash goes after every 4, for reading: `7C-HJ4M`. A load skips anything else, dashes and spaces included. Each value takes the bits its range needs, packed together, and digits of 0 at the end are left out. So a new player's code is 2 characters, and the example's longest is 17 (21 with dashes). Two of the characters check the rest: a code with a wrong character, or two side by side swapped, never loads. The check uses the save code's name, so another save code's codes don't fit.
- **The keypad:** 20 characters in four rows of five, with BACK and DONE below, float 3 meters in front of the player, 8 degrees apart. The key the player aims at is yellow, and Interact presses it. What they typed shows at the top of the screen. DONE loads the code and closes the keypad, or says the code is wrong and stays open; DONE with nothing typed just closes it. Each player asking sees one keypad, in front of them.
- **Interact in your own rules:** Interact also does what your rules make it do, so check `IsAsking` in them: `if (!Progress.IsAsking(EventPlayer()))`. It is true from AskForCode until Interact is let go after DONE. So neither the press that opens the keypad (it waits for a release before it types) nor the press that closes it reaches your rules.
- **Changing a save code later:** a code holds each value by its place. Adding variables at the end keeps codes made before working: the new values load at their lowest. Changing a range or the order, taking a variable out, or renaming the save code makes codes made before load wrong values, or not load at all.
- **What it compiles to:**
  - Two subroutines that every save code shares. "Save codes: make" turns `saveCodeValues` into the code's text, following the save code's spec array: `[check salt, most characters, span, count, span, count…]`. "Save codes: check" checks a text and works out its values.
  - Two subroutines for each save code. "Save code: Progress (code)" gathers its values and makes the code; "Save code: Progress (load)" checks a code and sets the variables.
  - The keypad's three rules, shared by every save code. The first makes its texts at the start (22 in-world texts and a HUD text, shown to the players asking). The second lets it work once Interact is let go, and the third handles each press.
  - Nothing is compiled until the game uses it: there is no keypad without AskForCode.
- **What it costs:** for the example above, its own two subroutines are 160 elements, the two shared ones 418, and the keypad 303. Save codes share up to 13 global variables and 3 player variables, and each has one more for its code (`ProgressCode`).
- **Checks:**
  - which variables it can keep: a playervar for a player's save code (a globalvar for the game's), not a team variable, a `@Compressed` array, a constant or a readonly one;
  - what they hold: a type it can't keep (a Vector, a String…), a Number without its range, a range given to a Boolean or an enum, a range that isn't two whole numbers written out with the highest above the lowest and within 16,777,216, an enum with no members or members that aren't whole numbers;
  - arrays: an array without a count, or a count on a value that isn't an array;
  - the list: a variable kept twice, or a save code that keeps nothing;
  - length: codes longer than 100 characters are an error (with dashes, a workshop string holds them), and longer than 40 a warning (long to type).
- **VS Code:** `savecode` is colored as a keyword. A save code's hover lists what it keeps of each variable and how long its codes get, and it can be renamed.
- **The emulator** now reads Is Button Held and the facing angles, so tests can press keys on the keypad.
- **Not tried in Overwatch:** the keypad's look. If a facing angle's sign is the other way round, the keys show upside down or mirrored (aiming still finds the key you see). The keys' size and spacing are untested, and so is whether Evaluate Once and Local Player work as planned in its texts.

In the visual editor, the outline has a Save codes section. Each save code says whose variables it keeps, how many, and how long its codes get ("each player · 5 variables · up to 17 characters"). "+ Add save code" asks for a name, each player's or the game's, and the first variable it keeps, with its range or count. A save code's page has:
- its name (click to rename: it warns that codes made before stop loading), each player or the game, its `#` comment, "Where it is used" and "Delete save code";
- KEEPS: its variables in the code's order, what it keeps of each ("1 to 50", "24 values, each true or false") and about how many characters each takes, with Change (a range or a count), Uses and Take out. "+ Add variable" offers the variables it can keep;
- CODES: the shortest and the longest code;
- IN THE GAME: whether rules show its codes and ask for them (and how to), and what it costs.

"+ Add action" offers "Show Progress code" (a HUD text of the code), "Ask for Progress code", "Make Progress code" and "Load Progress code" under Save codes, and "+ Add condition" offers "Progress keypad is open". Rows read "Ask For Progress Code(Event Player)" and "Progress Code(Event Player)".

</details>

<details>
<summary><b>Entity queries: Drone.All, Drone.Count, Drone.Where</b></summary>

Every class and interface can list its objects. There's no list to keep up to date: the compiler reads the slots objects already live in.

```
class Drone
{
    public Number Health = 100;
}
class FastDrone : Drone { }

rule: "Repair the weak ones"
if (Drone.Count > 0)
{
    foreach (Drone drone in Drone.Where(drone => drone.Health < 50))
        drone.Health = 100;
}

rule: "Clear the drones"
Event.OngoingPlayer
if (IsButtonHeld(EventPlayer(), Button.Ultimate))
{
    foreach (Drone drone in Drone.All)
        delete drone;
}
```

- **The queries:**
  - `Drone.All` gives every Drone that exists (made with `new` and not yet deleted) as a `Drone[]`.
  - `Drone.Count` gives how many there are. It counts them without making the list.
  - `Drone.Where(drone => drone.Health < 50)` gives the ones the condition is true for.
- **Whose objects:**
  - A class's queries include the objects of the classes that extend it: `Drone.All` has the FastDrones too, and `FastDrone.All` only the FastDrones.
  - An abstract class's objects are those of the classes that extend it.
  - An interface's are those of every class that implements it: `foreach (Damageable thing in Damageable.All) thing.Hurt(1);`.
- **Order:** they come in the order of their slots. A new object takes the first free slot, so it can come before older ones.
- **They're values:** they are worked out each time they are read, so a rule's condition can use them: `if (Drone.Count > 2)` is checked again as Drones come and go.
- **foreach works the list out once:** a foreach over `Drone.All` or `Drone.Where(…)` keeps the list in a variable when the loop starts. So deleting objects in the loop skips none, and changing what Where checks doesn't change which objects the loop goes over.
  - In a `recursive` method it doesn't: the list is worked out each pass, as loops there always were, so a call inside the loop can't change the caller's list. Deleting objects in such a loop can skip one.
- **Arrays have Where too:** `Where` is another name for `Filter` and `FilteredArray`. `Sort`, `Any` and `All` are other names for `SortedArray`, `IsTrueForAny` and `IsTrueForAll`. For example: `numbers.Where(number => number > 3)`.
- **A member of the class's own wins:** a class whose own member (or its parent's) is named `All`, `Count` or `Where` keeps it. `Counter.Count` stays Counter's own static Count, and Counter still has `All` and `Where`.
- **Not for generic classes:** `Box<T>` has no queries. They can't be set either: `Drone.All = list;` is an error.
- **A new error: a lambda's value read in an inner array function:**
  - An example: `Drone.Where(drone => Turret.Where(turret => turret.Target == drone).Length > 0)`.
  - The workshop has one Current Array Element, the innermost array function's. So inside the inner lambda, `drone` would compile to the Turret being checked, and the result would be wrong without any error.
  - Now it is an error: "drone can't be read inside this inner lambda: drone is the workshop's Current Array Element, and in here that is this array's value, not drone. Read drone outside the inner lambda (such as list.Contains(drone)), or use a loop".
  - What works instead: `Drone.Where(drone => Turret.All.Map(turret => turret.Target).Contains(drone))`. The same goes for an index, `(value, index) =>`, and for every array function, not only the queries. Upstream OSTW has the same problem.
- **What it compiles to:**
  - All for the example's Drone, whose class ID is 1 and FastDrone's 2: `Filtered Array(Mapped Array(Global._classIndexes, Current Array Index), Array Contains(Array(1, 2), Global._classIndexes[Current Array Element]))`. With one class ID it is a plain `== 1`.
  - Count: `Count Of(Filtered Array(Global._classIndexes, Array Contains(Array(1, 2), Current Array Element)))`.
  - Where puts its condition in the same Filtered Array with `And`, so it is still one Filtered Array.
  - With `track_class_generations` (ds.toml), a reference is `Vector(slot, generation, 0)`: All maps the slots to those, and Where filters them.
- **What it costs:** for one class ID, All is 13 elements, Count 9, and Where 14 plus its condition. With two class IDs, 16, 12 and 17. For a class that's never made, each query is 1 element: an empty array, or 0.
- **Found on the way, fixed:** with `track_class_generations` and `global_reference_validation`, a lambda over objects (`list.Filter(drone => drone.Health < 50)`) checked `drone` before the statement. There, outside any array, it read 0, and the check stopped the rule. Now a reference made from a lambda's value isn't checked before the statement. This is in upstream OSTW too.
- **Found on the way, not fixed:** the emulator (which runs `test` blocks) runs a `recursive` method that isn't a subroutine wrong. The method's calls Skip into and out of loops, and the emulator matches an End to the loop it last ran, not the one it closes, so a loop in such a method stops early in tests. The compiled code counts on End going back to the loop it closes. A recursive method with a subroutine name (`recursive void Visit(Number depth) "Visit"`) runs right.

In the visual editor:
- Queries read as workshop elements: "All Drones", "Number Of Drones" and "Filtered Array(All Drones, Current Array Element.Health < 50)".
- An array's Where, Map and Sort read as "Filtered Array(Global.numbers, Current Array Element > 3)", "Mapped Array(…, Current Array Element * Current Array Index)" and "Sorted Array(…)". The hover of Current Array Element names the lambda's value it stands for.
- Clicking a row that sets or loops over a query, or over an array function, shows its help.
- A class's page and an interface's have a QUERIES card. For each query it shows its code, its words, what it gives and what each use costs, with "Uses (n)" to list where the game uses it. The card also says whose objects they are ("They are the objects of Drones and FastDrones.") and which names the class's own members take.
- "+ Add action" offers "For each Drone", "Delete every Drone" and "For each Drone where …" under Objects. "+ Add condition" offers "Number Of Drones > 0" and "Any Drone where …".

</details>

<details>
<summary><b>Patterns and when in switches</b></summary>

In a switch over one of the project's enums whose members hold values, an arm or a case names a member and its values, and `when` adds a condition:

```
enum Shape { Circle(Number), Square(Number, Number), Empty }

globalvar Shape shape;
globalvar Number size;
globalvar Boolean ready;

rule: "Measure"
{
    size = shape switch
    {
        Circle(radius) when radius > 5 => radius * 2,
        Circle(radius) => radius,
        Square(_, 0) => 0,
        Shape.Square(width, height) => width * height,
        Empty => 0
    };
}

rule: "Grow"
if (ready)
{
    switch (shape)
    {
        case Circle(radius) when radius < 10:
            radius += 1;
            break;
        case Square(_, 0):
            SmallMessage(AllPlayers(), "A flat square");
            break;
        default:
            break;
    }
}
```

- **Patterns:**
  - `Circle(radius)` matches a Circle and names its value `radius`, for the arm's `when` and result (or the case's `when` and statements).
  - `_` skips a place. Any other value must be equal: `Square(_, 0)` matches the squares whose second value is 0.
  - The enum's name can be left out, as with `is`: `Circle(radius)` or `Shape.Circle(radius)`. It can also be written with its namespace: `Geo.Shape.Circle(radius)`.
  - A member alone, such as `Circle` or `Empty`, matches that member whatever its values. Fewer places than values leave the rest unread.
- **when:** a condition the arm or case needs too: `Circle(radius) when radius > 5`.
  - It works in every switch, over numbers and enums without values too: `level switch { 1 when ready => 10, _ => 0 }`.
  - `_ when ready => 3` is an arm for whatever is left, when ready.
  - An arm's condition ends at its `=>`, so `when ready => 1` isn't read as a lambda.
- **Handling every member:** an arm with `when`, or with a value to equal, handles only some of its member's values, so it doesn't count. The switch still needs an arm for the rest of that member, or `_`, and the error says which: "This switch doesn't handle Shape.Empty, or every Shape.Circle ('when' or a value to equal leaves some out): add an arm for each, or _ => …". The same goes for enums without values (`Mode.Easy when ready`), and `_ when …` isn't the `_` a switch needs either.
- **Names:**
  - An arm's names are its own, so two arms can both use `radius`.
  - A name can't be one already in use around the switch, as with `define`: `Circle(size)` with a global `size` is an error, "The definition 'size' already exists in the current scope".
  - In a switch statement over a variable, setting a name sets the variable's value: `radius += 1` above is `Modify Global Variable(shape_slot0, Add, 1)`. A switch expression's names can't be set, as nothing in an expression sets.
  - An arm with `or` can't give names: they'd have no value when its other pattern matched.
  - A case that gives names needs statements of its own, not shared with a case or default above it. A case before it that runs on into it, with no `break`, `return` or `continue`, is a warning.
- **What it compiles to:**
  - A pattern is the member's key compared, as `is` does it, And each value to equal, And the `when`: `And(Compare(Global Variable(shape), ==, 0), Compare(Global Variable(shape_slot0), >, 5))`.
  - A switch expression is If-Then-Else, as before. With `when`, a switch over an enum isn't the lookup.
  - A switch statement with patterns or `when` finds its case by its tests, in one action at the start. The "Grow" rule's is `Skip(Value In Array(Array(3, 0, 2), Add(Index Of Array Value(Array(<the Circle test>, <the flat Square test>), True), 1)))`. So a case's `when` can't run actions, as a switch expression's arms can't.
  - Without patterns or `when`, a switch statement is the jump table it always was. Zombies compiles exactly as before.
  - When a switch statement's value isn't a variable, and names read it later or it is random (`switch (RandomInteger(1, 3))`), it is kept in a variable first: `Set Global Variable(switchValue, Random Integer(1, 3))`. So every test and name sees the same value.
- **Where:** `single enum`s (whose values are an array), class fields, player variables (`EventPlayer().held`), members that hold a struct (`At(point) => point.X`), and rule conditions.
- **Found on the way, fixed:** a switch statement over a struct, such as an enum whose members hold values, with a case that is a value (`case saved:`), crashed the compiler. The workshop's == can't compare such values, so it is now an error: "A Shape can't be compared with a Shape". This is in upstream OSTW too.
- **Found on the way, not fixed:** a switch expression over a random value works it out again for each arm it tests. `RandomInteger(1, 3) switch { 1 => 10, 2 => 20, _ => 30 }` is `If-Then-Else(Compare(Random Integer(1, 3), ==, 1), 10, If-Then-Else(Compare(Random Integer(1, 3), ==, 2), 20, 30))`, so 30 comes 4 times in 9, not 1 in 3. A value can't keep anything in a variable, so keep the random value in one first.

In the visual editor:
- Arms and cases read with their patterns, `_` as "any": "Switch(Global.shape, Circle(radius) when radius > 5 → radius * 2, Shape.Square(width, any) → width, otherwise → 0)" and "Case(Circle(radius) when radius > 1)".
- Hovering a member says what it matches ("Matches a Shape.Square with the values given"), and hovering a name what it is given ("radius: the Shape.Circle's value, a Number").
- Clicking a switch, a case or a row with a switch expression shows help on its patterns and `when`. Edit on a case's row edits its pattern and its `when`.
- "Add missing cases" adds a case for each member not handled, or handled only in part, with a `_` for each value (`case Shape.Circle(_):`). It says to put a name in place of a `_` to read that value.
- Found on the way, fixed: "Add missing cases" didn't see a case written with the enum's namespace (`case Geo.Mode.Easy:`) and added it again. It also wrote the enum's name as its variable was declared, which a rule outside the namespace may not see. Now it writes the name as the rule sees it: `Geo.Shape.Empty`, or `Shape.Empty` with `using Geo;`.
- "+ Add action" has a Switches group. "Switch on Global.shape", for each variable of one of the project's enums (in a rule for each player, its player variables too), writes a switch with a case for each member, each with a `break`.

</details>

<details>
<summary><b>Dead code: what can never make a difference is left out</b></summary>

With `optimize_output` on (it is by default), the workshop code leaves out what can never make a difference to the game. It is worked out on the whole program once it is compiled, the compiler's own variables and rules included. `remove_dead_code = false` in ds.toml leaves it all in.

```
globalvar Number mode;
globalvar Number unused;
globalvar Number never;
globalvar Boolean doorOpen;

rule: "Start"
{
    mode = 2;
    unused = 5;
    doorOpen = false;
    SmallMessage(AllPlayers(), never + 3);
    if (mode == 5)
    {
        SmallMessage(AllPlayers(), "Hard mode");
    }
}

rule: "Door message"
if (doorOpen == 1)
{
    SmallMessage(AllPlayers(), "The door is open");
}

void Unused() "Unused sub"
{
    SmallMessage(AllPlayers(), 1);
}
```

This is 40 elements with it left in and 5 with it left out: one rule with one action, `Small Message(All Players(All Teams), 3);`. `mode` is only ever 0 or 2, so `mode == 5` is never true and the if goes. Then nothing reads `mode`, so its set goes too. `doorOpen` is only ever 0 or False, so "Door message" never runs. `never` is never set, so it is 0 and `never + 3` is 3. Nothing calls `Unused`.

- **What is left out:**
  - A variable that is set but never used: what sets it, and what only its value reads (in `x = y + 1` with x never used, y isn't used either). It isn't declared, and the variables after it close up, unless one is given its place (`globalvar Number x 5;`), which keeps every place as it is.
  - A variable never set, or set only to 0, is 0 where it is used, and what that works out to is worked out.
  - A test of variables that are only ever set to a few values is worked out when every value gives the same answer. The values are 0 at the start, and the numbers, `true` or `false` that sets give it. A Boolean and a number are compared only where every way the game might compare them agrees: `1 == true` and `false == 0` are worked out, `2 == true` and `false < 1` are left to the game. A rule condition always true goes; a rule with one never true is left out. An if keeps the parts that can run; a while, Skip If, Abort If or Loop If never true goes.
  - A test worked out picks its value (`flag ? 7 : 8` is 8 when flag is only ever false). In a test, `False || x` and `True && x` are `x`.
  - A subroutine nothing calls, and a call of a subroutine left with nothing in it.
  - Tidied after: an if with nothing in any part, a skip over no actions, an Abort at the end of a rule (not a subroutine's: that one ends the rule that called it), and a rule left with no actions.
  - What one finds takes away uses others had, so it is all done again until nothing changes. A skip over actions left out skips fewer, and a switch's cases still start where they did.
- **What stays as it is:**
  - A rule written with no actions: a title, or credits ("Made by …").
  - A disabled rule, or one with a disabled condition or action, and all it names: the workshop may turn it on.
  - A set whose value has a lobby setting (`WorkshopSettingInteger(...)`), and what it reads, even when nothing uses the variable: the setting still shows in the lobby. A setting in code that never runs, or one that works out to a number (a setting times a variable always 0), is left out with it.
  - A For loop's variable: the loop counts with it.
  - A rule whose skips count with a variable (one that calls a recursive function) keeps all its actions. Its tests and its uses of variables always 0 are still worked out.
  - A part of an if that a skip lands inside: the skip runs what it lands on.
  - With `reset_nonpersistent`, variables needn't start at 0, so no value is worked out. Sets never used still go.
  - A package's measured cost (see Packages) is what it adds with nothing left out: what a project leaves out of it is the project's own.
- **Zombies:** 24,855 elements with it left in, 24,485 with it left out (370 fewer), 309 rules to 306, and the same 421 problems. The differences were checked by hand. Every program the unit tests compile was also run in the emulator both ways, and what the game shows was the same. What it found:
  - "565 door message" never runs: it tests `doormessage == 1`, and `doormessage` is only ever set to false.
  - The bots' ability rule reads `abilityTable`, `rrentEnemyIndex` and `buttons`, and none of them is ever set. Its `abilityFlag` is always 0, so that rule never presses an ability button.
  - `extraPlayerVar` is never set, so the "+" in-world text that tests `extraPlayerVar[17] == 2` never shows. `fallDamageOffsetTable`, `swap` (read by the hero swap subroutine) and `CameraDistanceFactor` are never set either. `doorzone1count1` is set only to 0 on Antarctic Peninsula.
  - Nothing calls the two follower attack subroutines, and 26 variables are set but never read.
  - The pass takes about 0.1 to 0.3 s of a zombies compile.
- **Found on the way, fixed:**
  - The optimizer folded `5 / 0` to Infinity and `5 % 0` to NaN, where the workshop (and the emulator) give 0. It folded `1 % x` to 1, which is wrong when x is 1, 0 or 0.5. This is in upstream OSTW too.
  - An `else if` or an `else` had no range in the code (the parser never ended their nodes), so nothing could point at the whole part. Each part now starts at its `else`. This is in upstream OSTW too.
  - The visual editor's compile used none of ds.toml's settings but its symbols, maps and packages. Now it uses `optimize_output`, `remove_dead_code` and `reset_nonpersistent` too, as VS Code's build does.
- **Not covered:**
  - A variable's values are worked out for the whole program, not along each rule. One set to 5 in one rule is 0 or 5 everywhere, even right after the set.
  - A set of a value worked out while the game runs (`x = y + 1`) means x may hold anything.
  - A switch statement's jump isn't worked out: a switch over a variable always 0 keeps its jump table.
  - In a rule that keeps all its actions, a set of a variable never used stays, though what it reads may be left out elsewhere: `unused = source` there becomes `unused = 0` when `source` is left out.

VS Code fades what is left out, with a hint that says why, such as "Never runs: a condition of it is never true, so it is left out of the workshop code (ds.toml's remove_dead_code)". A variable always 0 gets a hint, but isn't faded: its uses are still there, as 0. The code lens over a rule counts what is left of it, or says "left out: never runs or does nothing".

In the visual editor:
- The Build box has a "Dead code" line. Its "Leave out" box is ds.toml's `remove_dead_code`: unticking it writes `remove_dead_code = false`, and ticking it takes the line out. Next to it, what this build leaves out: "Leaves out 35 elements: 3 variables never used, 1 variable always 0, 1 rule that never runs, 1 branch that never runs, 1 subroutine never called." Otherwise it says "Left in: the workshop code has all that is compiled." or "Needs optimize_output on in ds.toml."
- "See what" opens the Dead code page. It says the total ("This build leaves out 35 elements (40 → 5): …"), then has a card for each kind. Each row is a link to where the code says it. The compiler's own variables left out are named after the cards.
- The outline tags a rule that never runs ("never runs") and a subroutine never called ("never called"). The Variables page tags a variable "never used" or "always 0". A part of an if that never runs is faded, its If row tagged "never runs". Each tag's hover says why, as VS Code's hint does.
- The Build help says what dead code is, what stays, and where the setting is kept.

</details>

<details>
<summary><b>Examples</b></summary>

[Lava](https://github.com/ItsDeltin/Lava): A collection of minigames including soccer, volleyball, and a randomly generated maze.

</details>
