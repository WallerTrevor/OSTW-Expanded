// The OSTW library's collections (collections/collections.ostw): List, Queue, Set and Dictionary, generic structs
// kept in workshop arrays; and its timers (time/timers.ostw): Cooldown, Timer and Stopwatch, structs of one time each.
// Here they get workshop wording: "spawns.Add(v)" reads "Add To Queue(Global.spawns, v)" and "dash.Start(4)" reads
// "Start Cooldown(Global.dash, 4)", with help text and entries for "+ Add action" and "+ Add condition". The library
// is the source of truth: a member that is not listed here is shown as code. The code calls them all collections.

/**
 * Each kind, by its type name: how many types it takes (a timer takes none: "Cooldown", not "Cooldown<…>"), what it
 * is in words, the picker group and library module it belongs to, the fields that tell the library's from a type of
 * the project's own, what one starts as, and how "+ Add … variable" offers it.
 */
export const COLLECTIONS = {
  List: { args: 1, what: 'list', doc: 'Values in order, like an array that starts empty.',
    group: 'Collections', module: 'collections/collections.ostw', fields: ['Items'], startsAs: 'Empty', holds: 'A list: values in order' },
  Queue: { args: 1, what: 'queue', doc: 'Values that wait their turn: added at the back, taken from the front (first in, first out).',
    group: 'Collections', module: 'collections/collections.ostw', fields: ['Items'], startsAs: 'Empty', holds: 'A queue: values taken out in the order they came' },
  Set: { args: 1, what: 'set', doc: 'Values without repeats: adding a value it already holds changes nothing.',
    group: 'Collections', module: 'collections/collections.ostw', fields: ['Items'], startsAs: 'Empty', holds: 'A set: each value once' },
  Dictionary: { args: 2, what: 'dictionary', doc: 'Values found by a key: one value kept for each key.',
    group: 'Collections', module: 'collections/collections.ostw', fields: ['Keys', 'Values'], startsAs: 'Empty', holds: 'A dictionary: a value for each key' },
  Cooldown: { args: 0, what: 'cooldown', doc: 'Something that can\'t happen again for some seconds after it happens, such as an ability. It starts ready.',
    group: 'Timers', module: 'time/timers.ostw', fields: ['ReadyAt'], startsAs: 'Ready', holds: 'A cooldown: ready again some seconds after it starts' },
  Timer: { args: 0, what: 'timer', doc: 'A countdown that ends, and can be stopped, resumed, and given or taken time. It starts stopped, with no time left.',
    group: 'Timers', module: 'time/timers.ostw', fields: ['EndsAt'], startsAs: 'Stopped', holds: 'A timer: counts down, then ends' },
  Stopwatch: { args: 0, what: 'stopwatch', doc: 'Counts the seconds from Start, and can be stopped and resumed. It starts stopped, at 0.',
    group: 'Timers', module: 'time/timers.ostw', fields: ['StartedAt'], startsAs: 'Stopped at 0', holds: 'A stopwatch: counts up' },
};

/** The line that imports a kind's library module: import "!OSTW library/time/timers.ostw";. */
export function libraryImport(kind) {
  return `import "!OSTW library/${COLLECTIONS[kind].module}";`;
}

// The members, in workshop wording. `value` is the type a value gives (T is the collection's type, K and V a
// dictionary's key and value types); members without it are actions. A param is [name, doc, type], and may end with
// the code the picker starts it as. `condition: false` keeps a value out of "+ Add condition".
const INDEX = ['Index', 'A position in the list: 0 is the first.', 'Number'];
const SECONDS = doc => ['Seconds', doc, 'Number', '5'];
const OPERATIONS = {
  List: [
    { member: 'Add', name: 'Add To List', doc: 'Adds a value at the end of the list.', params: [['Value', 'The value to add.', 'T']] },
    { member: 'AddAll', name: 'Add Array To List', doc: 'Adds every value of an array at the end of the list, in order.', params: [['Values', 'The array whose values are added.', 'T[]']] },
    { member: 'Insert', name: 'Insert Into List', doc: 'Puts a value at a position in the list; the values from there on move up one.', params: [INDEX, ['Value', 'The value to put there.', 'T']] },
    { member: 'SetAt', name: 'Set List Value At Index', doc: 'Replaces the value at a position in the list.', params: [INDEX, ['Value', 'The new value.', 'T']] },
    { member: 'RemoveAt', name: 'Remove From List By Index', doc: 'Removes the value at a position; the values after it move down one.', params: [INDEX] },
    { member: 'Remove', name: 'Remove From List By Value', doc: 'Removes a value from the list.', params: [['Value', 'The value to remove.', 'T']] },
    { member: 'Clear', name: 'Clear List', doc: 'Removes every value from the list.', params: [] },
    { member: 'Count', name: 'Count Of', value: 'Number', doc: 'How many values the list holds.' },
    { member: 'IsEmpty', name: 'Is Empty', value: 'Boolean', doc: 'Whether the list holds no values.' },
    { member: 'First', name: 'First Of', value: 'T', doc: 'The first value in the list (null when it is empty).' },
    { member: 'Last', name: 'Last Of', value: 'T', doc: 'The last value in the list (null when it is empty).' },
    { member: 'RandomValue', name: 'Random Value In', value: 'T', doc: 'A random value from the list.' },
    { member: 'ValueAt', name: 'Value In List', value: 'T', doc: 'The value at a position in the list (null past the end).', params: [INDEX] },
    { member: 'IndexOf', name: 'Index Of List Value', value: 'Number', doc: 'Where a value is in the list (0 is the first), or -1 when it is not in it.', params: [['Value', 'The value to look for.', 'T']] },
    { member: 'Contains', name: 'List Contains', value: 'Boolean', doc: 'Whether the value is in the list.', params: [['Value', 'The value to look for.', 'T']] },
  ],
  Queue: [
    { member: 'Add', name: 'Add To Queue', doc: 'Adds a value at the back of the queue.', params: [['Value', 'The value to add.', 'T']] },
    { member: 'TakeNext', name: 'Take Next From Queue', doc: 'Takes the next value out of the queue (the one that has waited longest) and puts it in a variable.', params: [['Into', 'The variable that gets the value.', 'variable']] },
    { member: 'RemoveNext', name: 'Remove Next From Queue', doc: 'Takes the next value out of the queue without keeping it.', params: [] },
    { member: 'Remove', name: 'Remove From Queue', doc: 'Takes a value out of the queue, wherever it waits.', params: [['Value', 'The value to take out.', 'T']] },
    { member: 'Clear', name: 'Clear Queue', doc: 'Empties the queue.', params: [] },
    { member: 'Count', name: 'Count Of', value: 'Number', doc: 'How many values wait in the queue.' },
    { member: 'IsEmpty', name: 'Is Empty', value: 'Boolean', doc: 'Whether no value waits in the queue.' },
    { member: 'Next', name: 'Next In Queue', value: 'T', doc: 'The value that comes out next, without taking it out (null when the queue is empty).' },
    { member: 'Contains', name: 'Queue Contains', value: 'Boolean', doc: 'Whether the value waits in the queue.', params: [['Value', 'The value to look for.', 'T']] },
  ],
  Set: [
    { member: 'Add', name: 'Add To Set', doc: 'Adds a value, unless the set holds it already.', params: [['Value', 'The value to add.', 'T']] },
    { member: 'Remove', name: 'Remove From Set', doc: 'Removes a value from the set.', params: [['Value', 'The value to remove.', 'T']] },
    { member: 'Clear', name: 'Clear Set', doc: 'Removes every value from the set.', params: [] },
    { member: 'Count', name: 'Count Of', value: 'Number', doc: 'How many values the set holds.' },
    { member: 'IsEmpty', name: 'Is Empty', value: 'Boolean', doc: 'Whether the set holds no values.' },
    { member: 'RandomValue', name: 'Random Value In', value: 'T', doc: 'A random value from the set.' },
    { member: 'Contains', name: 'Set Contains', value: 'Boolean', doc: 'Whether the value is in the set.', params: [['Value', 'The value to look for.', 'T']] },
  ],
  Dictionary: [
    { member: 'Set', name: 'Set Dictionary Value', doc: 'Keeps a value for a key: replaces the value the key has, or adds the key.', params: [['Key', 'The key.', 'K'], ['Value', 'The value to keep for it.', 'V']] },
    { member: 'Remove', name: 'Remove From Dictionary', doc: 'Removes a key and its value.', params: [['Key', 'The key to remove.', 'K']] },
    { member: 'Clear', name: 'Clear Dictionary', doc: 'Removes every key and value.', params: [] },
    { member: 'Count', name: 'Count Of', value: 'Number', doc: 'How many keys the dictionary holds.' },
    { member: 'IsEmpty', name: 'Is Empty', value: 'Boolean', doc: 'Whether the dictionary holds no keys.' },
    { member: 'ValueOf', name: 'Value In Dictionary', value: 'V', doc: 'The value kept for a key (0 or null when the key is not in the dictionary).', params: [['Key', 'The key.', 'K']] },
    { member: 'ValueOf', name: 'Value In Dictionary Or Default', value: 'V', doc: 'The value kept for a key, or the default when the key is not in the dictionary.', params: [['Key', 'The key.', 'K'], ['Default', 'The value given when the key is not in the dictionary.', 'V']] },
    { member: 'Has', name: 'Dictionary Has Key', value: 'Boolean', doc: 'Whether the key is in the dictionary.', params: [['Key', 'The key to look for.', 'K']] },
    { member: 'KeyOf', name: 'Key Of Dictionary Value', value: 'K', doc: 'A key that has this value (null when no key has it).', params: [['Value', 'The value to look for.', 'V']] },
  ],
  Cooldown: [
    { member: 'Start', name: 'Start Cooldown', doc: 'Starts the cooldown again: it is ready in this many seconds.', params: [SECONDS('How long until it is ready again.')] },
    { member: 'Add', name: 'Add To Cooldown', doc: 'Adds seconds to the wait (a negative number takes them away, as cooldown reduction does). A ready cooldown starts again with that many seconds.', params: [SECONDS('The seconds to add: negative to take them away.')] },
    { member: 'Reset', name: 'Reset Cooldown', doc: 'Makes the cooldown ready now.', params: [] },
    { member: 'IsReady', name: 'Is Cooldown Ready', value: 'Boolean', doc: 'Whether the cooldown is ready: never started, reset, or started more than its seconds ago. As a rule\'s condition, the rule runs each time it becomes ready.' },
    { member: 'IsCoolingDown', name: 'Is Cooling Down', value: 'Boolean', doc: 'Whether the cooldown is not ready yet: it was started less than its seconds ago.' },
    { member: 'Remaining', name: 'Cooldown Time Left', value: 'Number', doc: 'The seconds until the cooldown is ready (0 when it is).' },
    { member: 'Charge', name: 'Cooldown Charge', value: 'Number', doc: 'How far the cooldown has come, from 0 (just started) to 1 (ready): for progress bars.', params: [SECONDS('The seconds it was started with.')] },
  ],
  Timer: [
    { member: 'Start', name: 'Start Timer', doc: 'Starts the timer counting down from this many seconds (over again, if it was running).', params: [SECONDS('The seconds it counts down from.')] },
    { member: 'Stop', name: 'Stop Timer', doc: 'Stops the timer counting down. It keeps the time it has left, and Resume Timer goes on from there.', params: [] },
    { member: 'Resume', name: 'Resume Timer', doc: 'Goes on counting down from the time the timer has left, after Stop Timer.', params: [] },
    { member: 'Add', name: 'Add Time To Timer', doc: 'Adds seconds to the time the timer has left, running or stopped (a negative number takes them away). An ended timer, or one never started, doesn\'t change.', params: [SECONDS('The seconds to add: negative to take them away.')] },
    { member: 'Reset', name: 'Reset Timer', doc: 'Stops the timer with no time left, as if it was never started.', params: [] },
    { member: 'IsRunning', name: 'Is Timer Running', value: 'Boolean', doc: 'Whether the timer is counting down.' },
    { member: 'IsStopped', name: 'Is Timer Stopped', value: 'Boolean', doc: 'Whether the timer is stopped: it isn\'t counting down and hasn\'t ended (stopped, never started, or reset).' },
    { member: 'HasEnded', name: 'Has Timer Ended', value: 'Boolean', doc: 'Whether the timer ran out of time. As a rule\'s condition, the rule runs each time the timer ends.' },
    { member: 'Remaining', name: 'Timer Time Left', value: 'Number', doc: 'The seconds the timer has left: going down while it runs, kept while it is stopped, 0 once it ended.' },
    { member: 'Text', name: 'Timer Text', value: 'String', condition: false, doc: 'The time the timer has left as a clock, "1:05", rounded up as countdowns are: for HUD text.' },
  ],
  Stopwatch: [
    { member: 'Start', name: 'Start Stopwatch', doc: 'Starts the stopwatch counting from 0.', params: [] },
    { member: 'Stop', name: 'Stop Stopwatch', doc: 'Stops the stopwatch. It keeps the time it counted, and Resume Stopwatch goes on from there.', params: [] },
    { member: 'Resume', name: 'Resume Stopwatch', doc: 'Goes on counting from the time the stopwatch counted, after Stop Stopwatch.', params: [] },
    { member: 'Reset', name: 'Reset Stopwatch', doc: 'Stops the stopwatch at 0.', params: [] },
    { member: 'IsRunning', name: 'Is Stopwatch Running', value: 'Boolean', doc: 'Whether the stopwatch is counting.' },
    { member: 'Elapsed', name: 'Stopwatch Time', value: 'Number', doc: 'The seconds the stopwatch has counted.' },
    { member: 'Text', name: 'Stopwatch Text', value: 'String', condition: false, doc: 'The time the stopwatch counted as a clock with tenths, "1:05.3": for HUD text.' },
  ],
};

/** Splits "Player, Number[]" at its top-level commas: "Dictionary<A<B, C>, D>" has two type args, not three. */
function splitTypeArgs(text) {
  const parts = [];
  let depth = 0, start = 0;
  for (let i = 0; i < text.length; i++) {
    const character = text[i];
    if (character === '<' || character === '(') depth++;
    else if (character === '>' || character === ')') depth--;
    else if (character === ',' && depth === 0) { parts.push(text.slice(start, i).trim()); start = i + 1; }
  }
  parts.push(text.slice(start).trim());
  return parts;
}

/**
 * "Queue<Vector>" gives { kind: 'Queue', args: ['Vector'] }, and "Cooldown" { kind: 'Cooldown', args: [] }; anything
 * that is not one collection (an array of them included, "List<Number>[]") gives null. `notCollections` names
 * collection types the project declares itself.
 */
export function parseCollectionType(type, notCollections = null) {
  // Library.Set<Number> is the library's Set, even in a project that has a Set of its own.
  const library = /^\s*Library\s*\.\s*(\w.*)$/s.exec(type || '');
  if (library) return parseCollectionType(library[1], null);
  const bare = /^\s*(\w+)\s*$/.exec(type || '');
  if (bare) return COLLECTIONS[bare[1]]?.args === 0 && !notCollections?.has(bare[1]) ? { kind: bare[1], args: [] } : null;
  const match = /^\s*(\w+)\s*<(.*)>\s*$/s.exec(type || '');
  if (!match || !COLLECTIONS[match[1]] || notCollections?.has(match[1])) return null;
  const args = splitTypeArgs(match[2]);
  if (args.length !== COLLECTIONS[match[1]].args || args.some(arg => !arg)) return null;
  return { kind: match[1], args };
}

/** A type in words: "Queue of Vector", "Dictionary from Player to Number"; "define" is Any; other types are as written. */
export function friendlyType(type, notCollections = null) {
  if (!type || type === 'define') return 'Any';
  const collection = parseCollectionType(type, notCollections);
  if (!collection) return type;
  if (!collection.args.length) return collection.kind;
  const [first, second] = collection.args.map(arg => friendlyType(arg, notCollections));
  return collection.kind === 'Dictionary' ? `Dictionary from ${first} to ${second}` : `${collection.kind} of ${first}`;
}

/** The type a member's T, K or V stands for in this collection. */
export function concreteType(type, collection) {
  const [first, second] = collection.args;
  const map = collection.kind === 'Dictionary' ? { K: first, V: second } : { T: first };
  return (type || '').replace(/\b[TKV]\b/g, letter => map[letter] ?? letter);
}

/** The members of a kind of collection, for the picker. */
export function operationsOf(kind) {
  return OPERATIONS[kind] || [];
}

/**
 * The member a use names: a property (no args) or a method with that many args. Null for a member not listed here.
 * `called` is false for "spawns.Count" and true for "spawns.Add(...)".
 */
export function operationFor(kind, member, called, argCount = 0) {
  const candidates = (OPERATIONS[kind] || []).filter(operation => operation.member === member);
  if (!called) return candidates.find(operation => !operation.params) ?? null;
  return candidates.find(operation => operation.params?.length === argCount) ?? null;
}

/** A collection's type as code: "Dictionary<Player, Number>", "Cooldown". */
export function typeText(collection) {
  return collection.args.length ? `${collection.kind}<${collection.args.join(', ')}>` : collection.kind;
}

/** A member as the help panel shows workshop elements: { name, doc, params: [{ name, doc }] }, the collection first. */
export function helpEntry(operation, collection) {
  const what = COLLECTIONS[collection.kind].what;
  return {
    name: operation.name,
    doc: operation.doc,
    params: [
      { name: collection.kind, doc: `The ${what}: a variable that holds a ${friendlyType(typeText(collection))}.` },
      ...(operation.params || []).map(([name, doc]) => ({ name, doc })),
    ],
    collection: true,
  };
}
