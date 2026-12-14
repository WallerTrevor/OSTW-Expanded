# Workshop View: a workshop-style visual editor for OSTW in VS Code

**Status:** draft design, not started. Last updated 2026-12-02.

## Summary

The Workshop View is a second editor for OSTW files inside VS Code. It is laid out like the in-game Workshop editor: a list of rules, and for each rule an event, conditions and actions, with values chosen from searchable pickers. Unlike the in-game editor, it also edits OSTW's own features: classes, structs, enums, functions, imports and the bundled library.

The OSTW text stays the source of truth. The view reads a structured model of the file from the language server and changes the file through small text edits, so the text editor, undo, git and the compiler all keep working.

## Goals

- Build rules the in-game way: pick an event, add conditions and actions, and fill in values from pickers that only offer what fits.
- Edit what the in-game editor can't: classes, structs, enums, functions, subroutines, imports and the bundled library.
- Stay in sync with the text editor, both ways, as you type.
- Work on projects that span many files.
- Never lose or reformat code the user didn't touch.

## Non-goals

- Replacing the text editor. The view is optional and opens through "Open With…".
- A new file format. Everything is stored as normal OSTW code.
- Copying the game's look. The layout follows the workshop's structure, but the colors, icons and fonts are the extension's own, with no game art or assets.
- Running or previewing the game mode.

## Background: how the pieces fit today

- The VS Code extension (`overwatch-script-to-workshop/`, TypeScript) runs the compiler as a language server. It starts the program named in the `ostw.deltintegerPath` setting with `--langserver` and talks to it over standard input and output, using the Language Server Protocol.
- The language server (`Deltinteger/Deltinteger/Language Server/`) already provides completion, signature help, hover, rename, go to definition, references, code lenses and document symbols. They're in `Handlers/`.
- `Deltinteger/Deltinteger/Elements.json` lists every workshop action, value and enumerator. Each entry has its name, return type, documentation and parameters, and each parameter has a type, a default value and documentation. That's the same information the in-game pickers show.
- The extension can already:
  - copy the compiled workshop code (`ostw.copyWorkshopCode`)
  - decompile workshop code from the clipboard (`ostw.decompile.clipboard`)
  - show the compiled output in a virtual document (`workshopPanelProvider.ts`)

  It has no webviews (web-page panels) yet.
- The view edits OSTW rules, which look like this:

```
rule: "Players start in the middle"
Event.OngoingPlayer
if (IsDummyBot(EventPlayer()) == false)
if (IsAlive(EventPlayer()) == true)
{
    Teleport(EventPlayer(), Vector(0, 0, 0));
}
```

## Design decisions

1. **Text is the source of truth.** The view is a VS Code *custom text editor* over the same document. Each UI action becomes a minimal text edit, so undo and redo, unsaved-change tracking, saving, git and the compiler work unchanged. Users can switch between the text and the view at any time.
2. **It ships inside the existing OSTW extension** and reuses its language server connection, instead of being a separate extension.
3. **The language server owns the structure.** It already parses and analyzes the code, so the view asks it for a model and for edits instead of parsing OSTW again in TypeScript.
4. **Nothing is ever hidden.** Code without a visual form is shown as an inline code box with normal completion and diagnostics, so every file can be opened and nothing is lost.
5. **Original styling.** It follows VS Code's colors by default and offers an optional workshop-style palette.

## User experience

### Layout

- **Sidebar.** Rules, Subroutines, Global Variables and Player Variables, as in the game. Added sections:
  - Classes, Structs and Enums
  - Functions
  - Imports and Library
- **Main panel.** The selected rule, class or function.
- **Toolbar:**
  - Add Rule
  - Copy to Overwatch
  - Paste from Overwatch
  - an element count meter
  - an error count

### Rule editor

- Rule name, and event, team and player dropdowns.
- **Conditions:** one row per condition, showing value, comparison, value.
- **Actions:** one row per action. Expanding an action shows its parameters, and nested values are indented under their parameter.
- Comments on rules and actions, and disable toggles. See Risks and open questions for how disabling is stored.
- Drag to reorder, and copy and paste of rules and actions.

### Value picker

- A searchable dropdown that only lists values that fit the slot's type.
- **Entries come from:**
  - workshop values in `Elements.json`
  - variables in scope
  - user functions
  - library macros
  - enum constants and literals
- Each entry shows its documentation on hover. Choosing one adds its own parameter slots.

### Classes and functions

- **Class editor:**
  - name and base class
  - fields, each with a type, a name and a default value set with the picker
  - constructors
  - methods, each laid out like a small rule: its signature on top and an action list below
  - access, static, virtual and override toggles. A member without an access word shows the compiler's default:
    public for a method (and a macro with parameters), private for a field (and a macro without them). Choosing the
    default for a member without the word changes nothing; choosing another writes the word, and asking for less
    access first lists the uses that would break.
- **Struct and enum editors** follow the same pattern.
- **Function editor:**
  - name
  - parameters, each with a type and a default
  - return type
  - kind: macro, void, subroutine or recursive
  - the body as an action list
- **Using classes and functions:**
  - User functions appear in the action and value pickers under "Custom", with parameter slots taken from their signatures.
  - `new ClassName(...)` appears as "Create ClassName".
  - Member access such as `player.Health.Add(5)` is built as a chain: pick the object, then the member. The compiler already splits dotted expressions into parts this way (`Parse/ExpressionTree.cs`).
- Rename, Go to Definition and Find References from the sidebar reuse the existing language server handlers.

### Collections

The OSTW library's `List<T>`, `Queue<T>`, `Set<T>` and `Dictionary<K, V>` (`collections/collections.ostw`) are generic structs over workshop arrays. The editor treats them as workshop-style values:

- **Types in words.** The Variables page, class and struct fields and local definitions say "Queue of Vector" or "Dictionary from Player to Number"; the tooltip keeps the code type. A collection with no starting value shows as "Empty".
- **Rows.** A member call reads like a workshop action, with the collection as its first value: `spawns.Add(v)` is "Add To Queue(Global.spawns, v)", `kills.ValueOf(p)` is "Value In Dictionary(Global.kills, p)". The help panel explains the member and its values. The wording table is `UI/js/collections.js`; a member it does not list is shown as code.
- **Pickers.** "+ Add action" and "+ Add condition" get a Collections group with the members of each collection in scope: the rule's own, the globals and, in a rule that runs for each player, the event player's. Values a member needs start as the workshop would start them, and "Take Next From Queue" takes into a variable of the queue's type when there is one.
- **"+ Add … variable"** asks what the variable holds: one value, a list, a queue, a set or a dictionary, and its types. It refuses structs and collections as the values, as the compiler does; an array is fine (the compiler keeps it as one value). When the mode does not have the collections yet (the compiler is asked), the import is added with the variable, in one undo step.
- The editor finds a variable's type from its declaration in the project's files: locals, parameters, global and player variables, and class fields (including `this.Field` and `object.Field`). A project with its own type called `List`, `Queue`, `Set` or `Dictionary` (one without the library's `Items`, or `Keys` and `Values`) keeps its own meaning.

### Timers

The OSTW library's `Cooldown`, `Timer` and `Stopwatch` (`time/timers.ostw`) are structs of one time each, compared with Total Time Elapsed. The editor treats them like the collections, from the same table (`UI/js/collections.js`, whose code calls them all collections):

- **Rows.** `dash.Start(4)` reads "Start Cooldown(Event Player.dash, 4)", `round.HasEnded` reads "Has Timer Ended(Global.round)", and a rule condition `dash.IsReady` reads "Is Cooldown Ready(Event Player.dash) == True". A timer in an array or in a class field reads the same way ("Start Cooldown(Global.waves[2], 10)", "Stop Timer(Global.turret.Reload)"), because the editor's type lookup sees through array indexes (for collections too).
- **Variables page.** The type is the name ("Cooldown"). One with no starting value starts as "Ready", "Stopped" or "Stopped at 0".
- **Pickers.** A Timers group, after Collections, with each timer in scope. Seconds start as 5. The text members ("Timer Text", "Stopwatch Text") are not offered as conditions.
- **"+ Add … variable"** offers a cooldown, a timer and a stopwatch, with no type to choose. When the mode does not have them, it adds `import "!OSTW library/time/timers.ostw";` with the variable. A project with its own `Timer` (one without the library's `EndsAt`; `ReadyAt` for Cooldown, `StartedAt` for Stopwatch) keeps its own meaning, as for collections.

### Events

`event Name(…);` declares an event, `on Name { … }` a listener, and `Name(…)` fires it (see the README). The editor shows them like this:

- **Outline.** An Events section lists the file's events and listeners, with "+ Add event" and "+ Add listener":
  - each event (EVENT) shows its values and how many listeners it has;
  - each listener (LISTENER) shows how many actions it has.
- **Event page.**
  - Rename goes through the compiler, so the firings and listeners in every file change with it.
  - The values it passes: rename one, or change them all at once.
  - Its listeners, in the order they run. A listener in a file the compiled mode does not import is greyed out.
  - "How it runs": where it is fired, or in a subroutine (this asks for the subroutine's name).
  - "Where it is fired" lists its uses without its listeners.
  - Delete lists the firings first. The listeners stay, and show as errors.
- **Listener page.**
  - Its event, as a drop-down: choosing another moves the listener to that event.
  - Its place among the event's listeners.
  - The event's values, which its actions use by name.
  - Its actions, edited like a rule's.
- **Rows and pickers.**
  - Firing reads as "Fire ZombieKilled(Event Player, 50)"; values left out show their defaults, greyed out. The help panel describes the listeners and values.
  - "+ Add action" gets an Events group with "Fire X". Each value starts as the workshop would start it: Event Player in a rule that runs for each player, null otherwise. A `ref` value starts as `variableName`, and the row opens for editing.
- The compile result carries:
  - `events`: each event's values, subroutine, comment and listeners. Events declared in imported files outside the folder are known too.
  - `fileOrder`: the order the compiler read the files in.

### Sequences

`sequence Name(…) { … }` declares actions that run over time, and `Name.Start(…)`, `Name.Stop(…)` and `Name.IsRunning(…)` control and check it (see the README). A `playervar` sequence takes the player first. The editor shows them like this:

- **Outline.** A Sequences section lists the file's sequences (SEQUENCE) with their values and whom they run for ("each player" or "the game"), and has "+ Add sequence". The add dialog asks for the name, whom it runs for and its values.
- **Sequence page.**
  - Rename goes through the compiler, so every Start, Stop and IsRunning in every file changes with it.
  - "Runs for": each player or the whole game. Changing it adds or removes `playervar`. The uses then need a player, or have one too many; they show in Problems until fixed.
  - The values it takes: rename one, or change them all at once. `ref` and `in` are refused, because a sequence keeps its values in variables.
  - Its actions, edited like a rule's. In a sequence that runs for each player, player variables are the player's own.
  - "Where it is used" lists its Start, Stop and IsRunning uses. Delete lists them first; they then show as errors.
- **Rows and pickers.**
  - Starting reads as "Start Burn(Event Player, 5, 3)", stopping as "Stop Burn(Event Player)", checking as "Burn Is Running(Event Player)". Values left out show their defaults, greyed out. The help panel says what each does.
  - "+ Add action" gets a Sequences group with "Start X" and "Stop X"; "+ Add condition" gets "X is running". The player starts as Event Player in a rule that runs for each player. Elsewhere it starts as null, and the row opens so a player can be chosen.
- The compile result carries `sequences`: each sequence's values, whether it is `playervar`, and its comment, including sequences in imported files outside the folder.

### Machines

`machine Name { state A { … } state B { … } exit { … } }` declares states that run one at a time. `Name.Start(…)`, `Name.GoTo(…, Name.B)` and `Name.Stop(…)` change it, `Name.Current(…)` and `Name.IsRunning(…)` check it, and inside a state `GoTo(B)` and `Stop()` change its own machine (see the README). A `playervar` machine takes the player first. The editor shows them like this:

- **Outline.** A Machines section lists the file's machines (MACHINE) with their states and whom they run for ("Idle, Chase · each player"), and has "+ Add machine". The add dialog asks for the name, whom it runs for and its states, as a list ("Idle, Chase, Attack"). A state can't be named Start, GoTo, Stop, Current or IsRunning.
- **Machine page.**
  - Rename goes through the compiler, so every use in every file changes with it, `Brain.Chase` included.
  - "Runs for": each player or the whole game. Changing it adds or removes `playervar`, as for sequences.
  - Its states in order, the first marked "Start begins here". Each row has its action counts and its problems, and Open, Rename, ↑ ↓ (the first state is where Start begins), Uses and Delete. "+ Add state" stays open for the next name. The last state can't be deleted.
  - "Where it is used" and Delete work as for sequences. Uses inside the machine go with it, so Delete doesn't list them.
- **State page.** It opens from the machine's page, with a link back.
  - Its actions, edited like a rule's. Its own `GoTo(Chase)` reads "Go To(Chase)" and `Stop()` reads "Stop Brain".
  - Its exit actions, in a card of their own: "+ Add exit actions" adds an empty `exit { }` after the state's block, and Remove takes it away (asking first when it has actions).
  - "+ Add action" in a state's actions offers a group for its own machine first: "Go to …" each state, and "Stop Brain". Exit actions don't get that group, because they can't change the state.
- **Rows and pickers.**
  - Starting reads as "Start Brain(Event Player)", moving as "Brain Go To(Event Player, Brain.Chase)", stopping as "Stop Brain(Event Player)". Checking reads as "Brain State(Event Player)" and "Brain Is Running(Event Player)". A state reads like an enum's value, "Brain.Chase". The help panel says what each does.
  - "+ Add action" gets a Machines group with "Start X", "X go to S" for each state, and "Stop X". "+ Add condition" gets "X is running" and "X is in S" (`X.Current(…) == X.S`). The player starts as for sequences. A machine's own states leave it out of the Machines group, since they change it with "Go to …" instead.
- The compile result carries `machines`: each machine's states in order, whether it is `playervar`, and its comment, including machines in imported files outside the folder.

### Interfaces

`interface Name [: Other, …] { Type Method(parameters) ["Subroutine"]; … }` names methods that classes implement, and a class names the interfaces it implements after its `:`, next to the class it extends (see the README). The editor shows them like this:

- **Outline.** Interfaces are in Advanced (INTERFACE), with their methods and the classes that implement them ("2 methods · 3 classes"). "+ Add interface" asks for a name and adds an empty interface after the file's last interface (else its last class).
- **Interface page.**
  - Rename goes through the compiler, so every use changes with it: class heads, variables, the interfaces that include it.
  - "includes X" badges open the interfaces it includes, and a "FROM X" card lists each one's methods.
  - Its methods, each with its comment, parameters and what it gives back. Rename goes through the compiler, which links the classes' methods to the interface's, so they and every call are renamed together. Delete lists the calls first and says the classes keep their methods.
  - "+ Add method" asks for the name, parameters and what it gives back, and can add the method, with no actions, to the classes in the file that implement the interface, in the same step (one undo).
  - CLASSES lists the classes that implement it (or an interface including it), with what each still needs, and "Add missing methods".
- **Class page.**
  - The name after `:` that is not an interface is the class it extends ("extends Enemy").
  - IMPLEMENTS lists the interfaces it names. Each row says whether it has their methods: the compiler's message when there is one (it covers a method that is static, private or gives back another type), else what is missing. Its tools are "Add missing methods" (each with no actions yet: when it adds one, that method opens; when it adds several, the class page stays open), Open and Remove (takes the name out of the `:` list; the methods stay).
  - "+ Implement an interface" offers the interfaces it doesn't implement yet, with their methods, and adds the name and, unless unticked, the methods it needs, in one step.
  - A method that implements one says so: "implements Damageable".
- Calls through an interface read like other method calls ("target.TakeDamage(10)").
- The compile result carries `interfaces`: each interface's own methods (name, return type, parameters, subroutine), the interfaces it includes, the classes that name it, its comment and its file, including interfaces in imported files outside the folder. The parse gives each interface with its methods and ranges, and each class's `:` and the range of each name after it, for the edits.

### Properties

A property (`public Number Health { get: health; set { ... } }`) reads like a field; assigning it runs its set.

- **Class page.** A PROPERTIES card, after FIELDS: name, type, "get" and its value in words, "set" (with its access when it says one, `private set`) or "no set", and who can use it. A macro without parameters is listed here too, tagged "macro", as a property with a get only. Tools: Open set, Rename (the compiler's rename: uses and assignments follow), Uses, Delete.
- **A set's page.** "Open set" (or double-clicking the name) opens the set's actions like a method's: "Property: Zombie.Health (set)", a note saying when it runs, and `value` among the locals.
- **"+ Add property"** asks for the name, type, the field it keeps its value in (the name in lowercase when left empty; added with the fields when the class has none by that name), who can use it and who can assign it. It writes `get: field;` and a set that assigns the field, in one undo step, and opens the set.
- **Rows.** Assigning a property reads as its set, with the object as the first value: `zombie.Health -= 30` is "Modify Health(Global.zombie, Subtract, 30)", `Score = 5` is "Set Score(5)", and in its own class `Health -= amount` is "Modify Health(Subtract, amount)". The help panel gives the property's doc and says the set runs.
- **Variables page.** Properties at the top of a file have a PROPERTIES card of their own, with Open set and Uses.
- The editor knows a property from the parse (a `var` with `macro` and `property`: getR, setR, setAccess, subroutine, setBody). Symbols carry each class's properties (with those it inherits) and the top level's, for the wording.

### Records

A record (`record Stats(Number Hp, Number Speed = 5);`) is a struct whose values never change; code makes one with `new Stats(100)` and a changed copy with `stats with { Hp = 50 }`.

- **Outline.** Records are under Advanced, tagged RECORD.
- **Record page.** "Record: Stats" (click to rename), Find uses and Delete record. A VALUES card lists each value with its type and what it is when left out ("needed" when it has no default); Rename uses the compiler's rename, so uses and the keys of `with { ... }` follow, and Uses lists them. "+ Add value" asks for a name, a type and the value when left out, and puts `, Number Armor = 0` before the record's ')', so `new Stats(...)` calls without it keep working. A MEMBERS card lists macros and methods, which are edited in the code for now. A note says how code makes one, copies one, and compares two.
- **Rows.** `new Stats(100)` reads as written; a copy reads "Global.stats with {Hp: 500}".
- The parse marks a record's class item with `record` (keywordR, openR, closeR) and each value's member with `recordField`. The compiler makes the record a struct, so the struct symbols (fields and types) cover records too.

### Switches

- **Switch expressions** read as one value: "Switch(Global.part, BossPart.Cannon → 10, BossPart.Shield or BossPart.Core → 20, otherwise → 0)". The parse exports them as `k: "switchExpr"`, with `value` and `arms` (`patterns`, `discard`, `result`).
- **Complete switches.** A switch statement over one of the project's enums that misses members shows the compiler's message on its row ("This switch doesn't handle BossPart.Shield and BossPart.Core…") and an "Add missing cases" tool. The tool adds `case BossPart.Shield: break;` for each missing member before the switch's `}`, indented like its other cases, in one undo step. The editor works out the missing members itself, from the enum's members (the symbols) and the cases' values, and offers the tool only when the compiler reports the switch.

### Null safety

- Types keep their `?` ("Player?" on the Variables page and in class fields): the parse slices types from the source.
- The compiler's warnings ("target may be null here: check it first…") show on the rows they are about, like other problems.
- `value ?? fallback` reads as written, and `value!` as the value with a "!" after it (export `k: "nonNull"`).
- "+ Add … variable" has "May be null" for one value: it declares `Player? name;`, and is refused for a type that can't be null (Player, the project's classes and interfaces can).
- The editor's type lookup ignores a trailing `?`, so collections, timers and properties read the same through a `Zombie?`.

### Tags

- **Variables page.** A variable's tags show as chips after its name: "lobby setting" (`@Setting`), "on screen" (`@Hud`), "logged" (`@Inspect`); each chip's title is the tag as written. A setting's "Starts as" reads "1, or what the lobby sets".
- **"Tags…"** (globalvars, playervars, and macros that can be lobby settings) opens one dialog: "Show it on the screen" with a label (the name in words) and where (Left, Top, Right); "Log each change to the Workshop Inspector"; and, for a Number, Boolean, Hero or one of the project's enums, "A lobby setting" with a category, a name, and for a Number the lowest and highest values. Saving adds the tags after the others, before `globalvar`, rewrites the ones that changed (a setting keeps its `order:`), and takes away the ones unchecked, with their line when alone on it; one undo step.
- The parse exports each declaration's tags as `tags: [{ name, r }]`; the editor slices their text from the source, and reads a tag's strings and named values (`min: 1`, `location: Top`) from that text to fill the dialog.

### Class modifiers

- **Class head.** A drop-down after the name: class, abstract class, sealed class. Leaving abstract is refused while the class has abstract methods, and sealed is refused while classes extend it (a toast names them). Other changes are checked by compiling first, and when they would add errors (making a class that code makes with `new` abstract, for example), a dialog lists the errors and asks.
- **Head problems.** The compiler's errors about the class itself (a missing override, extending a sealed class) show under the head. No row holds them.
- **Missing overrides.** A class that doesn't override an abstract method it gets shows a note listing them ("Enemy.Attack(Player target)") with "Override it" / "Override them". The button adds each override with an empty body, or `return` of a starting value. "FROM Enemy" tags the row "Zombie must override it". A method a nearer class sealed has no Override, and is tagged "sealed further down".
- **Fields.** The kind drop-down is: each Zombie, each Zombie readonly, static, static readonly, const. It writes the words after the access word, in that order, and takes away the ones not chosen. const is refused for a field with no starting value. Like the class head, a change is checked first and asks when it breaks code (readonly on a field a method sets).
- **Methods.** An abstract method's kind is the text "abstract", and it has no Open (there is no body to open). An override's kind is a drop-down: override or sealed override. "+ Add method" on an abstract class offers "Abstract", refused for private, and writes `public abstract void Roar();` with no block.
- **"+ Add class"** leaves sealed classes out of Extends, and refuses one typed in. After adding a class that extends an abstract one, the toast says how many methods it must override.
- **Variables page.** readonly and const show as chips after the name. Top-level macros and consts are listed in the last table.
- The parse exports a class's `modifier` ("abstract" or "sealed") with `modifierR` and `keywordR` (the `class` word), so the drop-down can replace, add or take away the word. Methods and fields carry the new words in `attrs`/`attrsR`.

### Extension methods

- **Rows.** A call on a value reads the way the workshop runs it, with the value first: `EventPlayer().Heal(50)` is "Heal(Event Player, 50)", `(log + 1).Doubled()` is "Doubled(Global.log + 1)" (the brackets were for the dot). A plain call `Heal(EventPlayer(), 5)` reads as the project's Heal too, when the workshop's Heal can't take that many values. When the value's class has a member of that name (`zombie.Bite(3)`), the row reads as that member, as the compiler calls it. The help names the function and lists the value before the dot first ("player: the Player it is called on: the value before the dot").
- **Outline.** An extension method is tagged FUNCTION or MACRO as before, with "on a Player" under its name.
- **Function page.** The heading shows `this`, and a top-level function with a parameter has "Called:" with a drop-down: `Heal(player, amount)` or `player.Heal(amount)`. Choosing the second adds `this ` before the first parameter. This is refused for a ref parameter or one with a default, is checked by compiling first, and when the type has a member of that name the toast says that member is what `player.Heal()` calls. Choosing the first finds every call through the compiler's links, writes each call on a value as a plain call (`log.Doubled().Doubled()` becomes `Doubled(Doubled(log))`), and takes `this` away. This works across files, as one undo step, and is refused when a call is in a file outside the folder.
- **Picker.** "Functions on values" lists them: actions offer those with actions (not macros), and conditions offer those that give a value (a Boolean is the condition; others are compared, and the row opens to change what with). The value starts as Event Player for a Player in a rule for each player, else null or a starting value in brackets (`(0).Doubled()`), and the row opens to choose it.
- The compile result exports `extensions` (by name: each overload's `thisType`, `thisName`, `params`, `ret`, `macro`, `subroutine`, `doc`, `file`, `line`), so ones declared outside the folder count. The parse exports each parameter's `attrsR`, so the `this` word can be taken away. The rewrite is `plainCalls` in `edits.js`, which works on the file's parse and the links' name ranges.

### Namespaces

- **Whole names.** The editor knows the project's events, sequences, machines, enums and global variables by their whole names: "Shapes.Moved" for one in namespace Shapes, "Moved" for one at the top level or the library's. wording.js reads names the way the compiler does (`namesFor`): the namespace the code is in and those around it, then the top level, then the file's usings. A dot chain that starts with a namespace (`Shapes.Burn.Start(...)`) has the namespace folded into the name after it (`unqualify`), so the rest of the wording finds it as it finds a name without one. A local, a variable or a type of the same name wins, as in the compiler.
- **Rows.** A variable reads as written: "Set Global Variable(Shapes.count, 5)" outside Shapes, "Set Global Variable(count, 1)" inside it. An event, sequence or machine reads by its whole name, wherever it is written: "Fire Shapes.Moved(3)", "Start Shapes.Pulse". A project's own enum reads as written ("Shapes.Hue.Blue", "Hue.Red"). `Library.Set<Number>` is the library's collection even in a project that has a Set of its own.
- **Outline and pages.** An item in a namespace has a tag with the namespace's name after its kind tag, and its page a badge "in namespace Shapes". The Variables page tags a variable in a namespace the same way.
- **Picker.** An event, sequence or machine is written by its name alone where that name reaches it (inside its namespace, or with a using of it) and by its whole name elsewhere (`writtenName`). "Functions on values" lists only the extension methods whose namespace the code sees, the nearest first.
- **Classes and interfaces** keep their names alone on the pages, as before: after a class's ':', `Shapes.Hurtable` is the interface Hurtable, so the class page lists it under IMPLEMENTS (not as the class it extends) and the interface page lists the class. "+ Implement an interface" writes `Shapes.Hurtable` for a class that doesn't see Shapes, and `Hurtable` for one inside it or in a file with its using.
- **Listeners.** A listener names its event alone, so its page offers the events its namespace sees, and "+ Add listener" from an event in a namespace puts the listener right after the event (in its namespace). The listener's "Event …" button names the event's whole name.
- **Namespaces page.** Each file has "Namespaces and usings" in the outline (always shown, for adding the first). The page lists the file's namespaces (whole file or the number of items in each; Rename renames the last part of the name through the compiler's links, across files, as one undo step), its usings ("+ Add using" offers the namespaces it doesn't use yet, Library included; Remove takes the line away), and every namespace of the project with where it is first written. "+ Add namespace" adds an empty block at the end of the file and refuses Library. A broken using marks the outline entry and shows on the page.
- **Move to namespace.** On an item's page in a file with namespace blocks, "Move to namespace…" moves the item's lines (its doc comment too) into a block, as the block's last item, re-indented, or out of the blocks it is in, to just after the outermost. It refuses an item that shares its lines with other code.
- The parse exports `itemNs` (the namespace of each item, by its place in `items`), `namespaces` (each written namespace: whole `name`, `r`, `keywordR`, `nameR`, `fileScoped`, `openR`, `closeR`, `doc`) and `usings` (`name`, `r`, `nameR`). The compile result keys `events`, `sequences` and `machines` by whole name, with `name` (alone) and `ns`; gives each extension method overload and interface its `ns`; keys global variables and enums in a namespace by whole name; and exports `namespaces` (whole `name`, `file`, `line`, and `lib` for the library's).

### Destructors

- **WHEN DELETED card.** A class's page has it after CONSTRUCTORS (a struct's and a record's have none: nothing deletes a value). It lists what delete runs, in order: the destructor's row ("destructor()", its subroutine name, how many actions, Open and Delete; double-click opens it), then a row for each owned field in the order of the fields, "Destroy Effect(ring)" with what it holds ("holds an effect"). A field no create action sets reads "Destroy(marker)" with a warning tag, "no create action sets it yet". The note under the rows says the order, and that the class it extends does its own after. Without a destructor the card has "+ Add destructor". With neither, it says delete leaves the effects and texts the object made, or, for a class that extends another, that deleting one does what that class does.
- **Destructor page.** It opens like a constructor: "Destructor: when a Zone is deleted", the back link to the class, the `#` comment if there is one, a note on when its actions run, and its actions. It has no "Called:" row.
- **"+ Add destructor"** writes `destructor()` with an empty block after the constructors (else the fields), and opens it. Delete asks first ("What its owned fields hold is still destroyed") and takes away its `#` comment and a blank line with it.
- **Constructor comments.** A `#` comment before a constructor (a parse error before) shows on the constructor's page, and deleting the constructor takes it away too. The parse exports each constructor's `doc` and `cmR`.
- **Field kinds.** A class field's kind drop-down adds owned and readonly owned. Making a field owned is checked by compiling first, like readonly: a field code sets with something other than a create action breaks, so a dialog lists where and asks. The toast says delete now destroys what it holds.
- The parse exports a class's `destructor` (`r`, `keyR`, `subroutine`, `body`, `doc`, `cmR`), or null. The compile result exports `owned`, keyed by "Class.field" (with the namespace first for one in a namespace): each field's `kind` ("an effect") and `destroy` ("Destroy Effect"), or nulls when no create action sets it.

### Tuples

A tuple type (`(Number health, Vector at)`, or `(Number, Vector)` with values called Item1, Item2...) lets a method give back more than one value. Values are kept by position, so names don't change which tuples fit.

- **Rows.** A tuple value reads as written: "Set Global Variable(range, (2, 9))", and with names, "(who: Event Player, hits: 1)", the names marked as a named argument's are. `==` on tuples is a plain comparison: "Global.range  ==  (2, 9)". The parse exports a tuple value as `k: "tuple"`, with `values` (`name`, `nameR`, `v`).
- **Types.** The Variables page and other type columns show a tuple type as written. Dialogs that read parameters (`readParameters`: "+ Add method", "+ Add constructor", interface methods, events, sequences) take tuple types, arrays of them and names with a namespace (`Shapes.Circle`). They compare types with `typeKey`, which ignores spacing and a tuple's names: "(Number x, Number y)" and "(Number,Number)" are one type, so a constructor that takes either is refused when the other exists. A new value of a tuple type starts as a value for each of its types (`startingValue`, `tupleStart`): a new method that gives back `(Number health, Number armor)` starts with `return (0, 0);`.
- **Picker.** The Tuples group lists, in actions: "Keep what Strongest gives back" for each top-level function that gives back a tuple (`define strongest = Strongest(0);`, a number after the name when it is taken, the row opened to change what it is given); "Set Global.range" for each tuple variable (local, global, and player in a rule for each player); and "Set Global.range.low" for each of its values. Conditions get "Compare Global.range.low". A Player value starts as Event Player in a rule for each player. Each opens its row, to change the starting values.
- The symbols keep `tupleFunctions` (non-extension functions whose `ret` is a tuple type). `tupleElements(type)` reads a tuple type's values as `{ type, name }`, with ItemN for a value with no name.

### Destructuring

Parentheses on the left of `=` take a tuple or a record apart: `(low, high) = (high, low);` sets variables that exist, `define (health, armor) = Strongest(5);` and `(Number hp, Number shield) = ...` make new ones, `_` skips a value, and `foreach ((Number id, Vector at) in pairs)` takes each value of an array apart.

- **Rows.** "Set Global.low, Global.high = (Global.high, Global.low)"; "Define health, armor = Strongest(5)" when every variable is new or skipped. A new variable among ones that exist reads "fresh (new)", a skipped value reads `_`, and parentheses in the parentheses stay: "Set (Global.low, _), Global.high = ((1, 2), 3)". A foreach reads "For Each((id, at) in Global.pairs)". The rows have the usual tools (Edit, Move, Delete, undo), and their code moves and goes with its semicolon.
- **Export.** The parse exports the statement as `k: "destructure"` with `targets`, `define` (true after `define (`), `op` and `value`, and a foreach with `targets` and `define`. Each target is `{k: "nested", targets}`, `{k: "skip", type}`, `{k: "new", name, nameR, type}` (type null for `define`), or `{k: "set", e}`. `patternNews(targets)` gives the new names.
- **Local variables.** The new names are the rule's local variables after the row (`localNames`); those with a written type are typed ones too (`localTypes`), so a new tuple variable is offered in the Tuples group ("Set corner", "Set corner.x"). A name after `define` has no type in the editor, which doesn't work types out.
- **Picker.** In actions, the Tuples group has "Take apart what Strongest gives back" after each "Keep what Strongest gives back": `define (health, armor) = Strongest(0);`, a variable for each value, named after it (value1, value2... for a value with no name), with a number after a name the rule, the globals or the player variables use already. Its doc lists the new variables with their types, then the parameters to change. Conditions don't get it.

### Operators

A struct or a record can give operators (`public Vec2 operator +(Vec2 left, Vec2 right): {X: left.X + right.X, Y: left.Y + right.Y};`): code then uses `spot + step`, `spot += step`, `2 * spot`, `-spot` and `spot == goal` as it does with numbers.

- **Operators card.** A struct's and a record's page has an OPERATORS card after its fields (values) and before its other members, which no longer list operators. Each row shows the operator as code uses it ("Vec2 + Vec2", "-Vec2", "Number * Vec2"), with the types in type colour and the operator in operator colour, what it gives, and its value: the code after `:` (double-click or Edit changes it in place; an empty value is refused) or an "actions" link for a body, which Open also follows. Uses lists where it is used (`+=` counts as a use of `+`), and Delete asks first, with its uses, as deleting a method does. An operator's comment shows above its row. The columns are a grid, so they line up whatever the value's length. With no operators, the card says what one would do ("No operators yet: with +, code could add two Vec2 values as it adds numbers, a + b."); with some, a note under it says how code uses them, that a body can't be used in a condition, and that `+=` and `!=` come from `+` and `==`.
- **"+ Add operator".** A dialog: the operator (a drop-down of the 12 two-value operators, then "-value (the negative)" and "!value (not)"), its left and right value's types (the right one is hidden for a one-value operator, and the left is then called Value), and what it gives. Gives follows the operator (a Boolean for a comparison or `!value`, the struct otherwise) until it is typed in. It refuses a missing type, a type with `;`, `{`, `}` or `=` in it, values none of which is the struct ("One of the values must be a Vec2: an operator works on the struct it is in."), and an operator the struct has for those values already ("Vec2 already has Vec2 + Vec2."). It writes `public Gives operator op(Left left, Right right): value;` after the last operator, else after the last member, with a first value made field by field: `{X: left.X + right.X, Y: left.Y + right.Y}` for math giving the struct (`new Stats(...)` in a record), `left.X == right.X && left.Y == right.Y` for `==` (`||` of `!=` for `!=`), the first field for an order or for math that gives something else (`left.X < right.X`), and `{X: -value.X, Y: -value.Y}` for -value and `!value.X && !value.Y` for !value. The first operator and one after an operator with a body are set off by a blank line. A record written with `;` and no members gets braces, each on a line of its own. A toast says what was added and that its value can be changed.
- **Operator page.** An operator with a body opens as a function page, "Operator: Vec2 - Vec2 gives a Vec2", with a back link to its struct, and a note: its actions run each time code uses it, left and right (or value) are its sides, return gives what it is, and it can't be used in a condition.
- **Picker.** The Operators group offers, for each struct variable (the rule's locals, globals, and the event player's in a rule for each player) whose struct has an operator with it on the left: in actions, "Global.spot += Vec2" for each math operator that gives the struct back (`spot += {X: 0, Y: 0}`, opened to be finished); in conditions, "Global.spot == Vec2" for each comparison with a value after `:` (`spot == {X: 0, Y: 0}`). The doc names the operator and its value.
- **Rows.** Operators read as written ("Set Global Variable(spot, Global.spot + Global.step)", "Modify Global Variable(spot, Add, Global.step)", "-Global.spot"), and hovering the operator, the Add of a `+=`, or the `==` of a condition says which operator of which struct runs: "Vec2's operator +: {X: left.X + right.X, Y: left.Y + right.Y}", or "(its actions run here)" for one with a body.
- **Export.** The parse marks an operator's function item with `operator` (true), its symbol as `name`, `operatorR` (the word 'operator'), and, for any function, `macroValueR`, the range of the value after `:`. The symbols keep each struct's operators (`structOperators`: op, the types of its values, what it gives, its value, whether it has a body) for the picker and the hovers.
- **Fixed on the way.** A picked entry ending in a struct's `{…}` got no `;`: a snippet is now a block only when it ends with a `}` on a line of its own.

### Projects with many files

OSTW projects often import dozens of files. A project view lists the rules from every file in the project, grouped by file. Each edit goes to the file its block came from.

## Architecture

### Language server (C#)

New custom requests, next to the existing handlers:

| Request | Returns |
|---|---|
| `ostw/workshopModel` | The structured model of a document or of the whole project, built from the latest compile |
| `ostw/elementCatalog` | The actions, values and enumerators from `Elements.json`, with names in the `ostw.outputLanguage` language |
| `ostw/scopeItems` | The variables, functions, classes and macros valid at a position, reusing the completion and signature-help code |
| `ostw/applyIntent` | A workspace edit that carries out one UI intent with the smallest possible text change |

Sketch of the model. Every node carries a stable id and its source range:

```
Document
  rules[]:     Rule { name, event, team, player, disabled, conditions[]: Expression, actions[]: Statement }
  variables[]: Variable { scope: global | player, name, type, initialValue?: Expression }
  classes[], structs[]: TypeDecl { name, base?, fields[], constructors[], methods[]: Function }
  enums[]:     Enum { name, members[] }
  functions[]: Function { name, kind, parameters[], returnType, body[]: Statement }
  imports[]:   Import { path }

Statement:  ActionCall | Assignment | If | Loop | Return | Raw
Expression: ElementCall | UserCall | MemberChain | New | Variable | Literal | Operator | Raw
```

`Raw` nodes hold code that the view shows as a code box. Element calls and user calls record what they resolved to (a catalog entry or a declaration), so the view can show parameter names, types and documentation.

**Intents:**
- insert, delete and move
- replace an expression, and set a parameter
- rename
- add a rule, class, function, field or parameter
- change the event, team or player
- toggle disabled

The server turns each intent into an edit of the affected node's range only. It prints new code in one consistent style and leaves everything else byte for byte unchanged.

### Extension (TypeScript, `overwatch-script-to-workshop/src/`)

- **The editor itself.** A `CustomTextEditorProvider` registered for OSTW files (`.ostw`, `.del`) as "Workshop View". It's optional, opens through "Open With…" or a command, and works side by side with the text editor.
- **Message passing:** webview ⇄ extension ⇄ language client.
- **Sync.** When the document changes or a compile finishes, the extension requests the model again (debounced) and re-renders. Expanded rules and the selection are kept by node id.
- **Diagnostics** from the language server are shown on the matching blocks, by source range.
- **Copy to / Paste from Overwatch** reuse the existing compile-output and decompiler commands.

### Front end

- A small web framework (Svelte, Preact or Lit), bundled with the extension.
- VS Code theme variables by default, an optional workshop-style palette, and codicons for icons.
- Only the visible part of long lists is drawn, so files with thousands of actions stay responsive.

## Matching the in-game editor

- [ ] Event, team and player selection
- [ ] Conditions and actions with nested value pickers
- [ ] Global and player variables, including initial values
- [ ] Subroutines
- [ ] Comments on rules and actions
- [ ] Disabling a rule or an action
- [ ] Copy and paste of rules and actions; Paste from Overwatch; Copy to Overwatch
- [ ] Drag to reorder, collapse all, search, keyboard shortcuts
- [ ] Element count meter (the extension already has an element count code lens)
- [ ] Warnings near Overwatch's per-rule size limit (the game reports a 97 KB cap)
- [ ] Later: a lobby settings panel and a workshop log panel (the extension already reads workshop logs)

## Phases

| Phase | Scope | Done when |
|---|---|---|
| 1. Read-only view | The model request and the custom editor, showing rules with their conditions and actions | Every file in `Examples/` and the bundled library opens without errors, and text edits show up in the view within a second |
| 2. Workshop editing | Pickers, adding, removing and reordering, events, variables, Copy to / Paste from Overwatch | A rule built entirely in the view compiles to the same output as the same rule written by hand |
| 3. Functions and subroutines | The function editor, and calls in the pickers | Functions can be declared, edited and called from the view |
| 4. Classes, structs and enums | Type editors, member chains, "Create" | The library's classes open and edit correctly |
| 5. Library and project tools | Library browser, element meter, project view, settings | Projects with dozens of files can be browsed and edited |
| 6. Polish | Speed, keyboard and screen reader support, tests | The checks under Testing pass |

Phase 1 answers most of the technical questions (model size, refresh speed, keeping state across edits) before any editing work starts.

## Testing

- **Round trip.** Opening any example or library file in the view and saving it without changes must leave the file byte-identical.
- **Edit tests.** Apply intents to sample files, then compare both the resulting text and the compiled workshop output with expected results.
- **Model tests** in `Deltinteger.Tests` for the new requests.
- **Performance.** Model request and render times on the largest projects.

## Risks and open questions

- **Which constructs get a visual form?** Candidates are loops, switch, lambdas, string interpolation and ternaries; the rest stay as code boxes.
- **Edits must never reformat untouched code,** and new code needs one consistent printed style.
- **How are disabled rules and actions stored?** The parser has a `disabled` keyword; check which constructs it covers before relying on it.
- **Speed on very large projects.** The model's size and how quickly it refreshes need measuring. The compiler speed work makes a full recompile after each edit practical.
- **Keeping node ids stable across edits,** so the view keeps the selection and which rules are expanded.
- **The extension source may be out of date.** This repo's extension `package.json` says 3.13.0, lower than the published extension (3.14.1). Check whether upstream's published source differs before starting.

## Building and installing for testing

- Building the extension needs Node.js and npm.
- Package it with `vsce package` and install the `.vsix` with `code --install-extension <file>.vsix`. Disable the marketplace version of the extension while testing.
- Build the language server with `sh install-local.sh`, and select it with the `ostw.deltintegerPath` setting.
