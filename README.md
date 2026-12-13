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

A switch over one of the project's enums must handle every member: a switch statement without a case for each member, or a `default`, is an error that names the missing members, and so is a switch expression without an arm for each, or `_`. A switch expression over anything else needs `_`. Workshop enums such as `Hero` are not checked: a switch picks a few heroes, and the others are meant to do nothing. In the visual editor, a switch that misses members has an "Add missing cases" button, and a switch expression reads "Switch(Global.part, BossPart.Cannon → 10, BossPart.Shield or BossPart.Core → 20)".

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
<summary><b>Examples</b></summary>

[Lava](https://github.com/ItsDeltin/Lava): A collection of minigames including soccer, volleyball, and a randomly generated maze.

</details>
