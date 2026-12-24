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

### Constraints

A generic class, struct, record or method can say what its type parameters must be (`class Pool<T> where T : Damageable`): a `T` value then has the interface's methods, and a type given for `T` must implement it.

- **TYPE PARAMETERS card.** The page of a class, struct or record with type parameters has the card first, before its fields (values); a generic method's page has it under its heading. Each row is one type parameter: its name, then its constraints as chips (the name opens the interface or class; × takes it away, and taking the last away takes the where clause with it), and what a type given for it must be ("A type given for T must implement Damageable and be Enemy or a class that extends it, and T's values have their methods."). Without one: "Any type. T's values have no methods of their own: a constraint gives them some." The compiler's words about a clause ("Number can't be a constraint: a constraint is an interface or a class") show on its row instead.
- **"+ Constraint".** On each row, and as "+ Add constraint" under the rows (which asks for the type parameter first when there are several). A dialog, "What must T be?", offers the project's interfaces, each with its methods, then its classes, without those it has; once it has a class, only interfaces. The edit adds the type to the parameter's where clause, or writes a clause after the others, after the type's name and what it extends (before its `{`), after a record's values, or after a method's `)`.
- **Headings.** The badge in a type's header shows its where clauses (`<T> where T : Damageable`), and a generic method's heading its type parameters (`Function: HitEach<T>(T[] targets)`, `Method: Pool.HitAll(...)` for a method of a generic class, whose type parameters are on the class's page).
- **Rows.** A call through a value of a constrained type parameter reads as written (`item.TakeDamage(amount)`), and hovering it says which method runs: "Damageable's TakeDamage: it runs the TakeDamage of the class T is where this runs (where T : Damageable)". A foreach's variable has its type for this, as a local does.
- **Picker.** On a method's page, the "Methods of type parameters" group offers each method of a field's or parameter's constraints, called on it ("Leader.TakeDamage (Damageable)", with its parameters' starting values). A foreach's variable is not offered: it exists only inside its loop, and the picker can add an action anywhere.
- **Export.** A class's, struct's, record's and function's item has `constraints` (each clause's `param`, `paramR`, `whereR`, `types` and `typesR`), and a function's `closeR`, its `)`, where a first clause goes.

### Team variables

`teamvar Number score;` has a value for each team, kept in one global variable: Team 1's at 0, Team 2's at 1. Code reaches a team's through a team (`Team.Team2.score`, `TeamOf(EventPlayer()).score`), or by the name alone in a rule for each player (the event player's team's).

- **Variables page.** A TEAM table after GLOBAL and PLAYER, with the note "A value for each team: Team 1's and Team 2's, in one global variable": name, type, ID and starting value (", for each team" after one), with Rename and Uses (no Tags: a team variable has none). "+ Add team variable" asks for the name and type as the others do, says what a team variable is, and writes `teamvar Type name;` after the file's last team variable. The outline's Variables item counts them: "2 global · 0 player · 2 team".
- **Rows.** As the workshop runs them: a team written out is its place (`Set Global Variable At Index(score, 0, 0)`, `Global.score[0]`), any other is worked out (`Global.score[Global.winner == Team 2]`), and the name alone is the event player's team's (`Modify Global Variable At Index(score, Team Of(Event Player) == Team 2, Add, 1)`, with Event Player greyed as given by default). Hovering one says "score is a team variable: one global variable, with Team 1's value at 0 and Team 2's at 1 (another team, as in a mode without teams, reads Team 1's)". A class's field of the same name stays a field.
- **Picker.** The Team variables group, for each team variable: in actions, "Team.Team1.score = Number" (the team and the value to change) and, in a rule for each player, "score = Number (the event player's team)" and, for a Number, "score += Number (the event player's team)"; in conditions, "Team.Team1.score == Number" and, in a rule for each player, "score == Number (the event player's team)".
- **Export.** A variable's `scope` is "team" for a teamvar; the compile lists `teams` by name, as `players`.

### Rules of a class

A class's rules run by themselves for each of its objects (`rule every 0.25 { ... }`: one global loop over them all; `rule for drone { ... }`: a rule for each player whose player variable `drone` holds one). In them `this` is the object, as in a method.

- **Class page.** A RULES card after METHODS ("Runs for · how often · its actions"): each rule's `#` comment and its name, or what it runs on when it has none ("every 0.25", "for drone", as the workshop names it after the class), with tags for what it runs for and how often ("every 0.25 seconds, for each Turret", "for each player's drone · Player Died · again every 0.5 seconds"), its conditions and its actions, "disabled" when it is, and Open, Disable and Delete. Each row shows the compiler's first problem inside it. Empty: "None. A rule of Turret runs by itself for each Turret: for all of them every few seconds, or for the one each player's player variable holds." A class with type parameters (which can't have rules) has no card unless it has rules already.
- **"+ Add rule".** Asks what it runs for ("Each Turret: one loop over them all, on an interval", or "The Turret in each player's carried" for each player variable whose type is the class, a class it extends or an interface it implements), Every (required for the loop; a player variable's can leave it empty and then runs each time its conditions become true; the label says which) and an optional name (the placeholder says what the workshop calls it without one). Without a player variable that can hold one, the dialog says to declare one, as in `playervar Turret turret;`. It writes the rule after the class's last rule (else after its methods, destructor, constructors or fields) and opens it.
- **Rule page.** "← Class Turret", then "Rule: " and its name (click to rename; an empty name takes it away, and the heading shows what it runs on, greyed), Disable and Delete rule, and its `#` comment. A note says how it runs, in the workshop's terms (one global loop with no Event Player, where a wait holds up the objects after it and return goes on to the next; or a rule for each player, with Event Player the player, running again while its conditions hold or each time they become true), and its name in the workshop. Then RUNS in place of a rule's EVENT: "Runs for" (each object, or each player variable that can hold one; one that can't is still shown, as written), Every (click to change; a loop keeps one), and for a player variable's object Event (no Ongoing - Global), Team and Player. Problems of the rule's head (what it runs for, how often, its event) show under it. Then CONDITIONS and ACTIONS as on a rule's page, with the class's fields read as the object's, and the picker offering what needs an event player only in a rule for each player.
- **Edits.** Changing what it runs for or how often writes the rule's head again (`rule`, its name, `for`, `every`, then any setting written among them); to the loop, its Event, Team and Player go (a toast says so). New settings go on lines of their own after the head, lined up with `rule`.
- **Export.** A class has `rules`, each a rule's export with `forR`, `forVar`, `forVarR`, `everyKeyR`, `every` and `everyR`, and its comment (`doc`, `cmR`); a problem in one opens its page.

### Builds

`#if DEBUG` … `#endif` lines choose the code a build compiles, from the build's symbols; a build for some maps works out every test of the current map and leaves out what is for other maps. Both are ds.toml's `symbols` and `maps`, which VS Code reads too. The page gets each file parsed as the build compiles it (the parse request sends the page's symbols), with the file's #if lines and the parts left out beside it.

- **Build box.** In the right panel under Entry: "Symbols", a checkbox for each symbol the project's #if lines test (and any the build has), "+ Symbol" (asks for a name: letters, digits and _); "Maps", "Every map" or a chip for each map with × ("Stop building for Hanamura"), and a drop-down of the other maps ("Build for one map…", then "Add a map…"). "Kept in ds.toml, which VS Code builds with too." (or "Changing it makes ds.toml to keep it in."). After a compile for some maps: "Left out 2 rules for other maps: …", with the names in its hover. "What is this?" shows the help on builds. A change writes ds.toml (each key replaced where it is, added before the first table, removed when empty), parses the files with #if lines again, keeps the open item open (found by its line: other items may come and go) and compiles. ds.toml changed elsewhere is noticed at the next compile, which says which build it compiled.
- **Rows.** Among a rule's actions and conditions (and a function's, a listener's, a sequence's, a state's), each #if, #elif, #else and #endif line is a row of its own, unnumbered and not counted: "#if DEBUG" with "built" or "left out", Edit (a dialog with the condition, the symbols offered) and, for an #if with nothing but its #endif, "Remove #if". Lines the build leaves out are one row: "Lines 9–10 left out of this build (#if DEBUG)", with "Build with DEBUG" (or "Build without DEBUG" for `#if !DEBUG` and the #else of `#if DEBUG`) and "Show code". An #if inside one action (between its values) tags it "#if inside" instead. A wrong #if line's problem is on its row. Clicking one shows the help on builds.
- **Tools.** "#if" on an action and "#if…" on a rule's page ask for a condition ("Build this action only with a symbol", the first symbol offered) and put `#if` and `#endif` lines around it, indented as it; a rule the build then leaves out opens its left-out page, and a toast says how to build it. "Every build" on the page of a rule with an #if and #endif right around it takes them away. ↑ and ↓ refuse to move an action past an #if line (it would change which builds have it). With an #if line chosen, "+ Add action" puts the new action first in its part; a new condition after a last one inside an #if part goes after the part.
- **Outline.** Items inside #if parts are tagged ("with DEBUG", "without DEBUG", "if A && B", joined with · when nested); rules a map build left out are tagged "other maps". Parts left out at the top of a file are listed under "Left out of this build": "Lines 26–29" with their first line ('rule: "Debug HUD"'). Their page says why ("These lines are built only with the symbol DEBUG, and this build doesn't have it."), with "Build with DEBUG", the code, and "Edit in Code view"; after a build that has them, the item they hold opens.
- **Inside a class.** The page of a class (a struct, record, enum, machine or interface) lists the #if parts between its members in an IN SOME BUILDS card above its cards, which show only what the build has: "Lines 12–17 with DEBUG left out · public void Show()", with "Build with DEBUG" and "Show code" (a part built: "built", and Show code). #if lines inside a method, rule or state are rows on its own page. A build change keeps a class's method, constructor or rule (a machine's state) open, found by its line; when the build leaves it out, the class opens.
- **Picker.** A Maps group: "If on a map" (`if (CurrentMap() == Map.Hanamura) { }`) and "Value for each map" (a switch with a line for each of the build's maps, or two to start from), and in conditions "The current map is …". Their help says a map build works the test out.
- **Export.** The parse has `directives`: `lines` (`k`, `cond`, `line`, `r`, `live` false when inside a part left out, `on` when the lines after it are built, `depth`, `names`), `leftOut` ([first, last] lines) and `symbols`. The API has `build` and `setbuild` ({symbols, maps, used, file, exists}); a compile has `leftOutRules` and `build`.

### Work spread over ticks

A loop's pace (`foreach (Player player in AllPlayers()) 4 per tick { ... }`, `while (...) 1 every 0.5`) makes it wait now and then, so a long loop doesn't do all its work in one server tick. A work queue (`workqueue Reward(Player player, Number amount) 2 per tick { ... }`) is work any rule adds (`Reward.Add(EventPlayer(), 25)`), done by a rule of its own a few at a time, first added first; `Reward.Count` is how much waits and `Reward.Clear()` drops it.

- **Loop rows.** A loop's row ends with its pace, greyed: "For Each(player in All Players(All Teams)) · 4 per tick", "While(Global.count < 10) · 1 every 0.5 seconds" ("1 second" for 1). Each loop row (for, while, foreach) has a Pace button after Edit: a dialog with Waits ("Never: every pass at once", "A tick (0.016 seconds) between batches", "Some seconds between batches"), "Passes in a batch" (4 to start with) and "Seconds between batches" (0.5), each shown only when its choice needs it. A count or seconds written as a number is checked (a whole number, 1 or more; more than 0 seconds); any other value is taken as code (the compiler rounds a count worked out as the game runs up, to at least 1). The pace is written right after the loop's head (before its body, braces or not), replaced where it is, or taken away with the spaces before it.
- **Outline.** A Work queues section after Machines, shown even when empty: each work queue with its values and pace ("(Player player, Number amount) · 2 per tick", "() · 1 per tick" when none is written), and "+ Add work queue". The dialog asks for a name (checked against work queues, sequences, machines, events, variables, types and the workshop's names: Respawn is an action), the values each piece of work has (not ref or in) and how many go in a batch, a tick apart (1 writes no pace). It writes the work queue after the file's last one outside a namespace (else its sequences, events, variables or imports) and opens it. New events, sequences and machines now go after the last one outside a namespace too.
- **Work queue page.** "Work queue: Reward" (click to rename; uses are renamed by the compiler, and so are its workshop variables, which take the name) with its pace as a badge, "Where it is used" and "Delete work queue" (it lists the uses first), and its `#` comment. PACE: "2 at a time, a tick apart" (or "0.5 seconds apart"), "None written, so 1 per tick." when none is, and Change (the Pace dialog without "Never"). VALUES IT TAKES: each value, its type and default ("Can be left out when adding work: then it is 5."), Rename, and Change for all of them. ACTIONS: its actions, in a rule of the game's (the picker offers no event player's things). A note: "These actions run once for each piece of work, first added first, in a rule of the work queue's own: Wait pauses the work queue, not the rule that added the work. Return ends one piece of work and goes on to the next. The rule is the game's, so its actions can't use Event Player: give the player as a value."
- **Wording.** Its uses read as actions on an array: "Add To Reward(Event Player, 25)" (values left out show their defaults), "Clear Reward", "Count Of(Reward)" (so "Count Of(Reward) > 8" in a condition). Clicking one shows its help: the work queue's comment and what Add does, with its values; "How much work waits in Reward: what was added and not taken yet."; "Drops the work waiting in Reward. Work it has already taken goes on to its end."
- **Picker.** A Work queues group: in actions "Add To Reward" (`Reward.Add(EventPlayer())`: each value that must be given gets a value to start from, Event Player for a player in a rule for each player) and "Clear Reward"; in conditions "Work waits in Reward" (`Reward.Count > 0`). A work queue in a namespace goes by its whole name from outside it ("Add To Shapes.Splash").
- **Export.** A loop (`while`, `for`, `foreach`) has `pace`: `r`, `count` (a value) and `every` (the seconds, a value, or null for a tick). A work queue is `k: "workqueue"` with `name`, `nameR`, `params`, `paramsR`, `workqueueR`, `pace`, `doc`, `cmR` and `body`; the compile lists `workQueues` by whole name (`name`, `ns`, `params`, `doc`, `file`).

### Shows

A show (`show ShieldRing for each player while (EventPlayer().shield > 0) { CreateEffect(...); }`) is effects, icons and texts that are there while a condition holds, for the game or for each player. The compiler keeps their IDs, destroys them when the condition stops holding or a player leaves, and makes them again when it holds again. A show holds create actions only.

- **Outline.** A Shows section after Work queues, shown even when empty: each show with whom it is for and while what ("each player · while EventPlayer().shield > 0", "the game · while round > 0", "the game · always"; a long condition is cut at 60 characters), and "+ Add show". The dialog asks for a name (checked against the project's shows, by whole name: one in a namespace doesn't take the name at the top), whom it is for ("Each player", to start with, or "The whole game") and a condition, which can be left empty (no `;`, `{` or `}`). It writes `show Glow for each player while (IsAlive(EventPlayer()))` and braces after the file's last show outside a namespace (else its work queues, sequences, events, variables or imports) and opens it.
- **Show page.** "Show: ShieldRing" (click to rename: nothing refers to a show by its name, so only its name changes), "for each player" or "for the game" as a badge, its `#` comment and "Delete show" (it asks first: "What it shows is then no longer made. Nothing refers to a show by its name, so nothing else breaks."; the `#` comment goes with it). The compiler's problems that no row holds (the empty show's warning, on its name) show at the top.
- **SHOWN FOR.** A drop-down: "Each player" or "The whole game", with what that means ("Each player has their own, made when they join: Event Player is that player, in the condition and in what it makes." / "One for the whole game. Neither the condition nor what it makes can use Event Player."). Changing it writes or takes away ` for each player` after the name. A toast says what changed, and for the game that anything using Event Player shows in Problems.
- **WHILE.** The condition in workshop words, as a rule's condition reads ("Event Player.shield  >  0", "Is Game In Progress  ==  True"), with Edit (as code, in place) and Remove (takes away ` while (...)`). Without one: "Always: no condition." and "+ Add condition". The condition picker ("Show it while") offers what a rule's condition picker does (Event Player's things only in a show for each player), and writes ` while (...)` after the name or after `for each player`.
- **WHAT IT SHOWS.** Its create actions as action rows (Edit, ↑ ↓, #if, Delete), counted in the head, or "Nothing yet: add an effect, an icon or a text." "+ Add what it shows" opens the picker ("Add what it shows") with only the eight create actions, under "Create actions", and no Control group. In a show for the game, a position whose default is Event Player is written out as `Vector(0, 0, 0)`, with the parameters before it (`CreateEffect(AllPlayers(), Effect.Sphere, Color.White, Vector(0, 0, 0))`). The picker now writes a color it has to write out as `Color.White`, the workshop's default, not `null`, wherever it is used.
- **Note.** When what it makes is there, as the compiler's hover says it ("Made once, when the game starts, and there for the whole game.", "Made for each player when they join, players who join later too, and destroyed when they leave.", ...), that the compiler keeps and destroys what it makes, that it holds create actions only, and "In the workshop: the rule Show: ShieldRing."
- **Problems.** On the row they are about: a statement that isn't a create action, Event Player in a show for the game, actions in the condition (on the WHILE row), and the warning for something seen by everyone whose Visible To isn't reevaluated.
- **Export.** A show is `k: "show"` with `name`, `nameR`, `showR`, `forEach` (true, or left out), `forR` (from `for` to `player`), `whileR`, `cond` (a value), `doc`, `cmR` and `body`; the compile lists `shows` by whole name (`name`, `ns`, `forEach`, `doc`, `file`).

### Packed variables

`@Packed globalvar Boolean doorOpen;`, `@Packed(0, 15) playervar Number level;` and `@Packed globalvar Weapon weapon;` keep each value in a few bits of a workshop variable shared with other packed variables (`packed`, `packed2`...). That saves variables, and each use costs elements: the Workshop has no bitwise operations, so a read is `Round To Integer(Global.packed / 2, Down) % 16`. The page shows that cost wherever a packed variable is.

- **Variables page.** A packed variable has a "packed" chip. Its hover is the tag as written, then where its bits are and what each use costs ("@Packed(0, 15): bits 1 to 4 of the global variable packed. Each use costs elements a variable of its own doesn't: reading it 8 more, = 13 more, += and -= none with a number written out (3 more with a value worked out as the game runs)").
- **PACKED card.** After GLOBAL, PLAYER and TEAM, when the file has packed variables that the last compile placed. The head is "PACKED (4)", with the note "Saves variables; each use costs the elements shown more than a variable of its own". Then one part for each shared variable that holds one of the file's packed variables: its name ("Global.packed · 7 of 24 bits used", and for one with a single variable ": nothing else is packed beside it yet, so packing saves no variable"). Under it, a bar of its 24 bits: each variable's bits in turn, then those free, each with a hover ("level: bits 1 to 4 of the global variable packed", "17 bits free"). Then a table of every variable in it, other files' included (with the file after the name): Name, Bits ("bit 0", "1 to 4"), Holds ("true or false", "0 to 15", "a Weapon"), Reading it ("8 more", with the read the workshop runs as its hover), Setting it (=) and Adding (+=, -=) ("none with a number written out, 3 more otherwise", "—" for a Boolean or an enum).
- **Tags….** For a globalvar or playervar of a Boolean, a Number or one of the project's enums (not persist, extended or with a variable number), a checkbox: "Pack it into a few bits of a variable shared with other packed variables: saves variables, and each use costs a few elements more". A Number also gets "Lowest it holds" and "Highest it holds" (0 and 15 to start with, or as written), shown while the box is checked. The dialog checks what the compiler would: whole numbers, the highest above the lowest, at most 16,777,215 (24 bits), a starting value written out inside them ("It starts as 20, which a packed number from 0 to 15 can't hold."), and a lobby setting's lowest and highest inside them, without a point. It writes `@Packed` or `@Packed(0, 15)` before the variable, changes the range in place, or takes the tag away. The toast adds "The PACKED card below shows its bits and what each use costs." when it packs one.
- **Rows.** Rows keep the variable's name (`Set Global Variable(level, 5)`, `Global.level`), and their hover says what the workshop runs and its cost. A read: "level is packed: bits 1 to 4 of the global variable packed. The workshop reads it as Round To Integer(Global.packed / 2, Down) % 16: 8 elements more than a variable of its own". `=`: "= adds the change to packed in its place, in one Modify that leaves the variables beside it as they are: 13 elements more than a variable of its own" (alone: "nothing else is packed beside it, so = sets packed"). `+=`, `-=`, `++` and `--`: "adds the value in its place, one number written out: no more elements than a variable of its own". `*=` and the others work out the new value from its bits and set it. A player variable on another player (`who.level`) has the same hovers; a class's field of the same name stays a field.
- **Export.** The compile lists `packed`: each shared variable, global ones first (`kind`, `name`, `used`), and its `vars` (`name`, the whole name for a global in a namespace; `type`, `offset`, `bits`, `min`, `max`, `read`, `alone`, `costs` {`read`, `set`, `add`}, `file`, `line`).

### Compressed arrays

`@Compressed globalvar Vector[] spots = [Vector(12.5, 0, -40.25), ...];` and `@Compressed(0.01) globalvar Number[] heights = [...];` keep an array written out as text in the workshop, and the rule "Decompress @Compressed arrays" decompresses it at the start of the game, one string a tick. A value written out costs 2 elements (a number) or 7 (a Vector), and a string a few however long it is. The page shows how each array is kept and what it saves, and "Tags…" offers compressing only where it saves elements.

- **Variables page.** A compressed array has a "compressed" chip. Its hover is the tag as written, then how the array is kept and what it costs ("@Compressed: 60 vectors in 2 strings of text, decompressed over 2 ticks. Written out: 422 elements. Compressed: 80 for its text and decompress code, plus what every compressed array shares (25).").
- **COMPRESSED card.** After PACKED, when the file has compressed arrays that the last compile worked out. The head is "COMPRESSED (2)", with the note "Kept as text, decompressed at the start: rules that run then wait for Decompressed()". A table of the file's compressed arrays: Name, Holds ("60 vectors in 2 strings of text, decompressed over 2 ticks"), Values ("as written", "rounded to 0.25 (moves 0.12 at most)", "rounded to 0.5 (none moves)"), Written out ("422 elements"), Compressed ("80") and Saves ("342", or "nothing" in the missing color). Under it, for the whole project: "Every compressed array shares 25 elements: the rule, the table of characters and Decompressed()'s flag. The 2 compressed arrays save 354 elements together, after what they share. Decompressed() is true after 3 ticks, one for each string." (or "Compressing saves nothing after what they share: write it out.").
- **Tags….** For a globalvar whose array written out the last compile says compressing would make smaller (its text and decompress code, plus what it adds to the code every compressed array shares, under the array written out), or one compressed already: a checkbox, "Compress it: keep the array as text, decompressed at the start of the game (saves 60 elements)", and while it is checked "Round each value to (blank keeps each as written)" (placeholder "such as 0.01"). An array too small to pay, a playervar, a persisted variable, a value that isn't an array written out or one tagged @Setting or @Packed gets no checkbox. Just after an edit the checkbox waits for the compile to catch up. The dialog checks the precision as the compiler does ("A precision is a number such as 0.5, 0.25, 0.1 or 0.01, which 1 is a whole number of (1 keeps whole numbers); leave it blank to keep each value as written."). It writes `@Compressed` or `@Compressed(0.01)` before the variable, changes the precision in place (the same precision changes nothing), or takes the tag away. The toast adds "The COMPRESSED card below shows its text and what it saves; rules that run at the start wait for Decompressed()." when it compresses one.
- **Decompressed().** Rows read it as "Decompressed" (`Wait Until(Decompressed, 99999)`, `Decompressed  ==  True`), with its hover and help panel ("True once every @Compressed array is decompressed. ..."). While the last compile has compressed arrays, the picker offers them under "Compressed arrays": "Wait until decompressed" as an action (`WaitUntil(Decompressed(), 99999);`) and "Decompressed" as a condition (`Decompressed()`), their docs saying how many ticks it takes.
- **Export.** The compile lists `compressed`, or leaves it out when nothing is compressed or could be: `ticks`, `shared`, `arrays` (`name`, the whole name for one in a namespace; `kept` {`items`, `kind` ("vectors" or "numbers"), `strings`, `itemLength`, and with a precision `precision` and `mostMoved`}; `written`, `own`, `file`, `line`) and `candidates` (`name`, `kept`, `written`, `own`, `sharedMore`, `saves`).

### Rule templates

`rule: "Buy {hero}" for (hero, spot, price) in [(Hero.Ana, Vector(10, 0, 5), 500), ...]` is written once and made into a rule for each value of the list as the code compiles ("Buy Ana", "Buy Mercy"), each value written in where its rule uses the names. The editor shows the rules a template makes and edits a list written in the rule like an enum's values.

- **Outline.** A template's rule has a tag with how many rules it makes ("2 rules"; "for each" for a macro's list until the compile has caught up), and its sub-heading words a name given as its Team or Player ("Ongoing - Each Player · each rule's team").
- **MADE FOR EACH card.** After the EVENT card on a template's page. The head is "MADE FOR EACH (2)", with the columns as its note ("Rule made · hero · spot · price"; a pattern's nested names are columns as written, `_` too). Under it: "A rule is made for each value of the list as the code compiles, as if each were written by hand: hero, spot and price are each rule's own, written in where its conditions and actions use them. {hero} in the rule's name is replaced by its value; with no {…}, the first value is added after the name." A row for each value: the name of the rule made for it (from the last compile, "…" until then), then its values worded, a tuple's parts each in its column (a value that isn't a tuple written out spans them), their code as the title. A problem inside a value is shown on its row, any other in the list under the rows. An empty list says "No values yet, so the template makes no rules."
- **Editing the list.** For a list written in the rule: "+ Add value" asks "Add a value: a rule is made for it", a box for each name with a placeholder of its type (Hero.Ana, Vector(0, 0, 0), 0), "Write it as code: Hero.Ana, 500, "Text", Vector(10, 0, 5)…", and "Write a value in each box." until each has one. It writes the boxes as a tuple, `(Hero.Ana, Vector(10, 0, 5), 500)` (one value alone for one name), after the last value, on a new line when the values are one to a line. Each row has Edit ("Change the value of rule 2", its parts in the boxes, or the whole value in one box when it isn't a tuple written out), ↑, ↓ and Delete, which move and delete as an enum's values do. A macro's list is shown without them: "The values are those of the macro Buttons: change them where it is declared." (or "The list is not written out here: change it in the code." when the compiler couldn't read it).
- **For each….** In the head of a rule that isn't a template (a class's rule has its own page, without it): "Make a rule for each value of a list" asks for the names ("hero, or hero, price for several"), checks them ("Give a name, or several with commas between them: hero, price.", "x-y can't be a name: use letters, digits and _, starting with a letter.", "rule is a word of the language: choose another name.", "hero is given twice."), and writes ` for hero in []` or ` for (hero, price) in []` after the rule's order number or name. The toast: "Add a value for each rule to make: each gives hero and price. Write {hero} in the rule's name to name each rule by its own."
- **EVENT card.** Team offers the template's names whose values are teams, and Player those of heroes or numbers ("Each rule's team"), besides the members; a name not compiled yet, or the one written, is offered too. Choosing one writes `Team.team`.
- **Rows and picker.** Conditions and actions read the names like a method's parameters (`Distance Between(Event Player, spot)  <  2`), with their types for the picker and the value boxes. The picker has "This rule's values" first: for a Hero name `Hero Of(Event Player) == hero` and `!=` as conditions and Start Forcing Player To Be Hero as an action; for a Vector `Distance Between(Event Player, spot) < 2` and Teleport; for a Button Is Button Held; for a String Small Message; and for every name `name == Type` (those with Event Player only in a rule that has one). Each doc says the name is "this rule's own value from the template's list".
- **Export.** A rule's `template`: `r`, `forR`, `name` and `nameR` for one name, or `targets` (as a destructuring's) and `patternR`; `inR`, `list`, and for a list written out `values` (`r`, and `parts` for a tuple). The compile lists `templates`: `file`, `line` and `character` of its `rule`, `names`, `types`, `macro` when a macro holds the list, and `rules` (`name`, and `team` or `player` when a name gives one).

### Kinds

`globalvar Position home;`, `playervar Seconds since;`: Position and Direction are kinds of Vector, and Seconds, Meters, Degrees and Radians units of Number. Each compiles as its Vector or Number, and the compiler warns when a value of one kind is given where another goes (Parse/Kinds.cs). The editor offers the kinds as types and says what each is. It starts, packs and makes settings of them as of their Vector or Number, and the picker says what kinds the workshop's actions and values take and give (kinds.js).

- **Types.** The fields that ask for a type ("+ Add global variable" and the other new-variable dialogs, "+ Add field", the others using the type list) offer Position, Direction, Seconds, Meters, Degrees and Radians while typing, after the usual types. The new-variable dialog's note adds "A Position or a Direction is a Vector, and Seconds, Meters, Degrees or Radians a Number: the compiler warns when a value of another kind is given to it." A struct's new field of a kind starts as its Vector or Number does (`Vector(0, 0, 0)`, `0`, `[]` for an array), in the values made so far too, and so does a parameter's starting code and a method stub's return value.
- **Variables page.** A kind's type cell has the hover "Position: a place in the world, as Position Of gives. It is a Vector in the workshop; the compiler warns when a value of another kind is given to it, and a plain Vector goes anywhere." An array of one says so: "Position[]: each value is a place in the world, as Position Of gives. It is a Vector[] in the workshop; …". Any other type keeps the type as its hover.
- **Tags….** A unit is a number setting (lowest and highest) and packs as a Number does (a range, += costs, "0 to 60" in the PACKED card's Holds). Position and Direction are Vectors: no setting, and no packing.
- **Rows.** The compiler's kind warnings show on the rows as any warning does ("Teleport's Position takes a Position, and this is a Direction: the place a distance that way is place + direction * distance, or write <Vector> before it to give it as it is").
- **Picker.** The help of a workshop action or value ends with the kinds it gives and takes, as "Gives a Direction: a way to go, as Facing Direction Of gives. Start Pos takes a Position, End Pos a Position. The compiler warns when a value of another kind is given; a plain Vector or Number goes anywhere." One with no kinds has none. A rule template's entries for a vector name (Distance Between, Teleport) are offered for a Position name too.
- **A project's own names.** A type or enum of the project named like a kind (an `enum Direction`) is the project's own: its type has no kind hover, and it starts, packs and makes settings as itself.
- **Export.** In the vocabulary, a workshop value that gives a kind has `kind` ("Position", "Seconds"), and each parameter that takes one has its `kind`.

### Packages

A package is a folder of OSTW code with a `package.toml` giving its name, its version, its layer (std, then systems, then prefabs), its entry and the most it costs. ds.toml's `[packages]` lists the packages a project uses and the versions it takes, files import them with `import "@name";`, and `ds.lock` keeps the exact versions a build used (Parse/Packages.cs). Each compile measures what importing each package adds against what it states (Parse/PackageUse.cs). The editor shows the packages a compile used, and adds them, locks them, changes their versions and writes their measured cost (UI Server/UiPackages.cs).

- **Packages box.** It is on the right, under Build. A row for each package the build uses shows its name, version and a layer chip (std, systems, prefabs, each its own color), "adds 1 rule, 2 variables and 12 elements" (or "not imported", or "not measured"), and "1 to look at" when it has problems (red for an error). It ends with "+ Package", and Lock (or "Lock again" once ds.lock exists) when ds.lock is missing, out of date or lacks a package ds.toml asks for; once locked, it says "Locked in ds.lock.". A package that can't be used is "radar: can't be used", with the reason as its hover. "What is this?" opens the help on packages: what one is and where they are found, the layers, `[packages]` and `@` imports, Lock, and what costs measure.
- **Outline.** The outline has a Packages section with its count, an item "Packages and their versions" ("radar 1.2.0, beacon 2.0.1", with a dot for its problems), and "+ Use package". It is there even with no packages, for the button.
- **Packages page.** The page starts with what packages are and a warning when they aren't locked yet. It has a card for each package, headed "RADAR 1.2.0 · SYSTEMS":
  - what the layer means, and its description;
  - From ("In packages/radar", "Comes with OSTW-Expanded");
  - Versions: "ds.toml takes ^1.0 (1.0.0 or later, before 2.0.0)". For one only other packages use, it is "Not in ds.toml: the packages that use it give the versions it takes"; for one imported by name alone, "…its version isn't checked or locked";
  - Asked for by ("the project (^1.2); beacon 2.0.1 (^1.0)") and Uses;
  - ds.lock ("Locked in ds.lock", "Changed since it was locked", "ds.lock has 1.1.0", "Not in ds.lock yet", "Not locked");
  - a cost table, "Importing it adds" next to "It states at most", with the parts over in red;
  - a note: "Not imported yet: what it adds is measured once a file imports it.", "Not measured while it has errors.", or that calls to its code cost what they compile to;
  - its problems, the compiler's own: its layer, its notes, the lock, and its cost.

  A package that can't be used has a card "RADAR · CAN'T BE USED" with the compiler's reason.
- **Buttons.** Each card has:
  - "Import it in main.ostw", for a package ds.toml lists that the open file doesn't import. It adds `import "@radar";` after the file's imports;
  - "Change versions": asks for a requirement (starting at ds.toml's), says how to write one and what the build uses, and writes it into ds.toml. One that isn't a requirement is refused, saying how to write one. It is on a package that can't be used too, since a requirement no version suits is the usual reason;
  - "State this cost", for a package in the project folder, measured, not std, that doesn't state its cost or adds more than it states (one may state more, as its most over every map). It writes the measured numbers into its package.toml's `[cost]`;
  - "Take out" (danger): it asks first and says the imports stay, then takes the package out of ds.toml.

  "+ Package" (and "+ Use package") asks with a drop-down of the packages found that ds.toml doesn't list, as "beacon 2.0.1 · prefabs · in packages/beacon — A light that turns on after a few pings." A checkbox, "Import it in main.ostw", is on by default. The package is added as `name = "^major.minor"` of its newest version. Lock writes ds.lock and says what it locked ("Locked 1 package in …/ds.lock: radar 1.2.0"). Every change compiles again.
- **ds.toml edits.** Adding, changing and taking out keep the rest of ds.toml as it is. They write into `[packages]` (made when missing, with the file), into an inline table (keeping its `path`), or into a `[packages.name]` table. A path package's versions are changed in ds.toml by hand.
- **Imports page.** An `@` import's row is a link to the Packages page, with "Package radar 1.2.0, systems: adds 1 rule, 2 variables and 12 elements".
- **Export.** The compile result has `packages`:
  - `file`, `lockFile`, `lockExists`;
  - `problems`, the lock's warnings;
  - `failures`: name, problem, and whether and how ds.toml declares it;
  - `list`, with for each package: name, version, layer, meaning, description, where and whereInWords, source, manifest, entry, declared, requirement, requirementWords (the compiler's "1.2.0 or later, before 2.0.0"), path, requiredBy, uses, `stated` and `measured` ({rules, variables, subroutines, elements, globals, players, words}), measureProblem, lockState, lockedVersion, imported, and `problems` ({severity, message}).

  The API also has `packages` (what ds.toml declares and every version of every package found, for the dialog), `setpackage` {name, requirement or null}, `lock`, and `statecost` {name, cost}.

### Tests

A test is a block of actions with checks, `test "Double works" for 2 players { assert(Double(4) == 8); }`. Each time the project compiles without errors, the compiler runs every test in the fork's emulator with the project's rules (Parse/Tests.cs). A check that fails is an error on it, with the values it had; tests are never part of the workshop code. The editor shows how each went and words checks as "Check".

- **Outline.** A Tests section after Shows, with its count. Each test is an item with the tag TEST and how it went: "Passed · 2 players", "Failed", "Didn't finish", "Couldn't run", "Not run", or "Runs when the project compiles" before the first compile has it. One that passed has a green dot; a failed one has the red dot of its error. "+ Add test" is there even with no tests.
- **Test page.** The heading "Test: Double works" (click to rename), a badge ("for 2 players", "no players"), "Delete test", and its `#` comment. Then:
  - RESULT, with "What is this?". The status word is colored: green Passed, red Failed and Didn't finish, amber Couldn't run, grey Not run. Then why, without the test's name ("Failed: score == 4 is false (score is 3). After 0.02 seconds of game time (1 tick)."). A test that didn't finish says its time once, in its reason. Below it, as they apply: "The check that failed is marked below.", or for a check in the game's code "The check that failed is in the game's code: main.ostw, line 13.", the place a link that opens its page at its row; Notes, the project's rules that stopped in the emulator; "Left out, as the emulator has no game world: Teleport."; "Messages and logs:" (Small Message, Big Message and Log To Inspector, in monospace); and "Running it took 3 ms." ("…, when the project last compiled" when the code changed since). Before the tests ran: "It runs when the project compiles.";
  - PLAYERS: a drop-down from None to 12 players, with what that means ("Player 1 to Player 2 are in the game from the start, Player 1 the host: …", or "Nobody is in the game: the project's rules for each player don't run."). A count over 12 (an error) is kept, as "13 players: too many";
  - ACTIONS (n): the rows, a rule's, with "+ Add action". A failed check's error is on its row, and the test's other errors (a loop that never waits, didn't finish, couldn't run) are on the page;
  - a note: when it runs, that Wait lets the project's rules run, and "In the workshop: nothing. Tests are never part of the workshop code."
- **Checks.** On a test's page, `assert(cond, message)` reads "Check" and the condition as a rule's condition reads, then the message: "Check Double(4)  ==  8  ·  Custom String("Doubles")", "Check True  ==  True". Its help is "Check (assert)", with its condition and message. Elsewhere `assert` is the game's check (Checks (asserts), below). The picker's "Tests" group comes after Control, on a test's page only. It offers "Check" (`assert(true)`) and "Check, saying what it checks" (`assert(true, "What it checks")`). Both open the new row as code, to change `true`; "assert" finds them too.
- **Dialogs.** "+ Add test" asks for a name ("Name: what it checks") and players (None to 12). It goes after the file's last test outside a namespace, else at the end of the file. A name is refused when empty, when another test has it (tests are named across the project), or when it has `"` or `\`. Renaming refuses the same names. Delete asks first ("Its actions and checks go with it. Tests are never part of the workshop code, so the workshop code stays the same."). The players drop-down writes, changes or takes away "for N players" after the name.
- **Compile box.** A Tests line under the errors line: "Tests: 3 passed, 1 failed" (red and bold when one failed or didn't finish), with the time the tests took (the test build and the emulations), part of the compile's time. Copying to Overwatch says "1 test failed: see Problems." and still copies: the workshop code doesn't have the tests.
- **Help.** "What is this?" on RESULT opens Tests: what a test is, how it runs, what a failed check says, what the emulator can't do, and that running tests compiles the project a second time.
- **Export.** The syntax export has `{ k: "test", r, name, nameR, testR, players, forR, doc, cmR, body }`; `players` is the count written, or null. The compile result has `tests`, in the order they are written: name, ns, players, asserts (its checks' count), file, line, and `status` ("passed", "failed", "didNotFinish", "couldNotRun", "notRun"; null before they ran), message, ticks, seconds, ms, stopped, leftOut, log, and `failed` ({file, r, game}: the check that failed, and whether it is in the game's code). It also has `testsMilliseconds`.

### Checks (asserts)

`assert(cond, message)` in the game's own code (a rule, a function, a class's method, a sequence...) is a check the game makes in builds with the symbol DEBUG, and that builds without it leave out, condition and all (Parse/Asserts.cs). The editor words it as in a test and says, on its row and in the Build box, whether this build checks it and what it adds.

- **Rows.** "Check Global.hp  >=  0  ·  Custom String("Health can't go below zero")", as on a test's page. In a build without DEBUG the row's words are faded and it has a build tag, "Not in this build" (title: "Builds without the symbol DEBUG leave the game's checks out, condition and all. Tick DEBUG under Build to check them."). In a build with DEBUG the tag says what it adds, from the last compile when it is current: "Checked: 17 elements", "Checked: 34 elements, compiled 2 times" (in a function called twice: "It is compiled once for each call of the function it is in."), "Checked: always true" (the compiler works it out, so it adds nothing), or "Checked" alone when nothing runs it or the code changed since. A row is matched to the compile's check by its file and where `assert(` starts.
- **Build box.** When the project has checks, DEBUG is among the symbols even when no #if tests it, and a line under the maps says "4 checks (assert) left out of this build: tick DEBUG to check them." (grey) or "4 checks (assert) checked in this build, which has DEBUG: 68 elements.". DEBUG's title adds ", and the game's 4 checks (assert) are checked." (or "left out").
- **Picker.** On a page that isn't a test's, "+ Add action" has a "Checks" group at the end: "Check" (`assert(true)`) and "Check, saying what it checks" (`assert(true, "What it checks")`), whose help says builds with DEBUG check it and others leave it out. Both open the new row as code; "assert" finds them too.
- **Help.** A check's help is "Check (assert)": it checks the value in builds with DEBUG, tells the Inspector log and every player when it is false, with the values of a comparison's sides and the line, and the game goes on; builds without DEBUG leave it out; tests check it too. The Build help says the same in a paragraph.
- **A project's own assert.** When the project has an `assert` of its own, the name is its: the game's calls are worded as written, with no tag, and the picker has no Checks group. On a test's page `assert` is still the built-in.
- **Export.** The compile result has `asserts`: `checked` (the build has DEBUG), `count` (the game's checks), `elements` (what they add in all), `own` (the project has an assert of its own), and `list`, each {file, r (the call, assert(...) whole), compiled (times), elements}.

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
