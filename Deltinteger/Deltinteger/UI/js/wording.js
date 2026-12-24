// Shows OSTW code in the wording of Overwatch's workshop editor: "ClosestPlayerTo(...)" becomes
// "Closest Player To(...)", "Button.PrimaryFire" becomes "Primary Fire", "score += 5" becomes
// "Modify Global Variable(score, Add, 5)". Parameters left out show their default value, greyed, like the
// in-game editor shows every parameter.

import { h, span } from './dom.js';
import { friendlyType, helpEntry, operationFor, parseCollectionType } from './collections.js';

const COMPARISONS = new Set(['==', '!=', '<', '<=', '>', '>=']);
const MODIFY_OPERATIONS = { '+=': 'Add', '-=': 'Subtract', '*=': 'Multiply', '/=': 'Divide', '%=': 'Modulo', '^=': 'Raise To Power' };
const MAX_CODE_SHOWN = 80;

/** Everything the workshop knows by name: values, actions and enumerators, looked up by their OSTW names. */
export class Vocabulary {
  constructor(elements) {
    this.values = elements.values;
    this.actions = elements.actions;
    this.byCode = new Map();
    for (const value of elements.values) this.byCode.set(value.code, value);
    for (const action of elements.actions) if (!this.byCode.has(action.code)) this.byCode.set(action.code, action);
    this.enums = new Map();
    for (const enumerator of elements.enums) {
      this.enums.set(enumerator.name, { ...enumerator, byCode: new Map(enumerator.members.map(member => [member.code, member])) });
    }
  }

  element(code) { return this.byCode.get(code); }

  /** A value by its workshop name ("Event Player"), for turning a parameter's default into code. */
  valueNamed(name) {
    this.byName ??= new Map(this.values.filter(value => !value.hidden).map(value => [value.name, value]));
    return this.byName.get(name);
  }

  enumMember(enumName, memberCode) { return this.enums.get(enumName)?.byCode.get(memberCode); }
}

/** The text shown for a parameter's default value. */
export function defaultText(parameter) {
  const value = parameter.def;
  if (value === null || value === undefined) return parameter.hasDefault ? 'Null' : '?';
  if (typeof value === 'boolean') return value ? 'True' : 'False';
  if (typeof value === 'number') return String(value);
  if (value === '@') return 'Custom String';
  if (value === 'Vector') return 'Vector(0, 0, 0)';
  if (value === 'Team') return 'All Teams';
  return value;
}

// ~ Namespaces: "Shapes.count", "Shapes.Moved(3)", "Shapes.Burn.Start(EventPlayer())" ~
// The project's events, sequences, machines, enums and global variables are known by their whole names: "Shapes.Moved"
// for one in namespace Shapes, "Moved" for one at a project's top level or the library's. Code writes the whole name, or
// the name alone from inside the namespace or in a file with "using Shapes;", as the compiler reads names
// (Parse/Namespaces.cs): the namespace the code is in (context.namespace) and those around it, then the top level, then
// the file's usings (context.usings).

/** The namespace a namespace is in: "Shapes" for "Shapes.Round", null for "Shapes". */
function outerNamespace(name) {
  const at = name.lastIndexOf('.');
  return at > 0 ? name.slice(0, at) : null;
}

/** The whole names code could mean by a name, nearest first: in Shapes.Round, Shapes.Round.Moved, Shapes.Moved, Moved,
 * then Used.Moved for each of the file's usings. */
export function namesFor(name, context) {
  const names = [];
  for (let ns = context?.namespace || null; ns; ns = outerNamespace(ns)) names.push(ns + '.' + name);
  names.push(name);
  for (const used of context?.usings || []) names.push(used + '.' + name);
  return names;
}

/** The whole name a name means among keys (a Map or Set of whole names), or null. */
export function wholeName(keys, name, context) {
  if (!keys?.size || typeof name !== 'string') return null;
  for (const whole of namesFor(name, context)) if (keys.has(whole)) return whole;
  return null;
}

/** What a name means in a map keyed by whole names, or undefined. */
export function lookup(map, name, context) {
  const whole = wholeName(map, name, context);
  return whole === null ? undefined : map.get(whole);
}

/** Whether code in the context sees a namespace's names without its name: in it or one in it, or with using. */
export function namespaceSeen(ns, context) {
  if (!ns) return true;
  for (let own = context?.namespace || null; own; own = outerNamespace(own)) if (own === ns) return true;
  return (context?.usings || []).includes(ns);
}

/** The name code in the context writes for one of a map's entries ({ name: its whole name, short, ns }): its name
 * alone where that finds it, else its whole name. */
export function writtenName(map, info, context) {
  if (!info?.ns || !info.short) return info?.name;
  return lookup(map, info.short, context) === info ? info.short : info.name;
}

/** The whole name of the namespace a name means where the code is (one in the namespace it is in or around it, or at
 * the top level), or null. A variable or a type of the name wins, as in the compiler. */
function namespaceNamed(name, context) {
  const symbols = context?.symbols;
  if (!symbols?.namespaces?.size || context.locals?.has(name)) return null;
  if (wholeName(symbols.globals, name, context) || symbols.players?.has(name) || wholeName(symbols.enums, name, context) || symbols.classFields?.has(name)) return null;
  for (let ns = context.namespace || null; ns; ns = outerNamespace(ns)) if (symbols.namespaces.has(ns + '.' + name)) return ns + '.' + name;
  return symbols.namespaces.has(name) ? name : null;
}

/**
 * A dot chain that starts with a namespace ("Shapes.Burn.Start(EventPlayer())") with the namespace folded into the name
 * after it (Shapes.Burn, then .Start(...)), so the rest of the wording finds it by its whole name the way it finds a
 * name without one. Any other node is given back as it is.
 */
export function unqualify(node, context) {
  if (node?.k !== 'dot' || !context?.symbols?.namespaces?.size) return node;
  // a.b.c is dot(dot(a, b), c): the dots from the first, and the name they start with.
  const dots = [];
  let first = node;
  while (first?.k === 'dot') { dots.unshift(first); first = first.left; }
  if (first?.k !== 'id' || first.index) return node;
  let ns = namespaceNamed(first.name, context);
  if (!ns) return node;
  let at = 0;
  // A namespace in it: Shapes.Round.
  for (; at < dots.length; at++) {
    const right = dots[at].right;
    if (right?.k !== 'id' || right.index || !context.symbols.namespaces.has(ns + '.' + right.name)) break;
    ns += '.' + right.name;
  }
  if (at >= dots.length) return node;
  const next = dots[at].right;
  const from = range => first.r && range ? [first.r[0], first.r[1], range[2], range[3]] : range;
  let folded;
  if (next?.k === 'id') folded = { ...next, name: ns + '.' + next.name, r: from(next.r) };
  else if (next?.k === 'call' && next.target?.k === 'id' && !next.target.index) {
    folded = { ...next, target: { ...next.target, name: ns + '.' + next.target.name, r: from(next.target.r) }, r: from(next.r) };
  } else return node;
  for (const dot of dots.slice(at + 1)) folded = { ...dot, left: folded };
  return folded;
}

function code(context, node) {
  let text = context.index.slice(node.r).replace(/\s+/g, ' ');
  if (text.length > MAX_CODE_SHOWN) text = text.slice(0, MAX_CODE_SHOWN) + '…';
  return span('w-code', text || node.k);
}

/** The expression in workshop wording, as DOM. */
export function expressionWords(node, context) {
  if (!node) return span('w-missing', 'missing');
  if (node.k === 'dot') node = unqualify(node, context);
  switch (node.k) {
    case 'call': return callWords(node, context);
    case 'id': return identifierWords(node, context);
    case 'dot': return dotWords(node, context);
    case 'binary': {
      const operator = node.op === '&&' ? 'And' : node.op === '||' ? 'Or' : node.op;
      return span('', expressionWords(node.left, context), h('span', { class: 'w-op', title: structOperatorTitle(node, context) }, ' ' + operator + ' '),
        expressionWords(node.right, context));
    }
    case 'unary':
      return node.op === '!'
        ? span('', h('span', { class: 'w-fn', title: structOperatorTitle(node, context) }, 'Not'), '(', expressionWords(node.value, context), ')')
        : span('', h('span', { class: 'w-op', title: structOperatorTitle(node, context) }, node.op), expressionWords(node.value, context));
    case 'ternary':
      return span('', span('w-fn', 'If-Then-Else'), '(', expressionWords(node.cond, context), ', ',
        expressionWords(node.then, context), ', ', expressionWords(node.else, context), ')');
    case 'number': return span('w-value', context.index.slice(node.r) || String(node.value));
    case 'string': return stringWords(node, context);
    case 'boolean': return span('w-value', node.value ? 'True' : 'False');
    case 'null': return span('w-value', 'Null');
    case 'this': return span('w-var', 'this');
    case 'root': return span('w-var', 'root');
    case 'group': return span('', '(', expressionWords(node.value, context), ')');
    // A tuple value: (5, Event Player), or with names, (health: 5, at: Event Player).
    case 'tuple':
      return span('', '(', join((node.values || []).map(value => value.name
        ? span('', span('w-arg-name', value.name + ': '), value.v ? expressionWords(value.v, context) : span('w-missing', '?'))
        : value.v ? expressionWords(value.v, context) : span('w-missing', '?'))), ')');
    case 'index': return span('', expressionWords(node.array, context), '[', expressionWords(node.index, context), ']');
    case 'array':
      if (!node.values) return span('', span('w-fn', 'Array'), '(', span('w-default', node.count.toLocaleString() + ' values'), ')');
      return span('', span('w-fn', 'Array'), '(', join(node.values.map(value => expressionWords(value, context))), ')');
    case 'new':
      return span('', span('w-user', 'new ' + (node.type || '')), '(', join((node.args || []).map(argument => argumentWords(argument, context))), ')');
    case 'cast': return expressionWords(node.value, context);
    // A value said not to be null: Global.boss!.
    case 'nonNull':
      return span('', expressionWords(node.value, context), span('w-op', '!'));
    // A switch expression: Switch(Global.part, BossPart.Cannon → 10, BossPart.Shield or BossPart.Core → 20, otherwise → 0).
    // Over an enum with values, arms name members and their values: Circle(radius) when radius > 5 → 2.
    case 'switchExpr': {
      const patternEnum = switchPatternEnum(node.value, (node.arms || []).flatMap(arm => arm.patterns || []), context);
      return span('', span('w-fn', 'Switch'), '(', expressionWords(node.value, context),
        (node.arms || []).map(arm => [', ',
          arm.discard ? span('w-default', 'otherwise') : (arm.patterns || []).map((pattern, i) => [i ? span('w-op', ' or ') : null, switchPatternWords(pattern, patternEnum, context)]),
          arm.guard ? [span('w-op', ' when '), expressionWords(arm.guard, context)] : null,
          span('w-op', ' → '), arm.result ? expressionWords(arm.result, context) : span('w-missing', '?')]), ')');
    }
    // A changed copy: Global.stats with {Hp: 50}.
    case 'with':
      return span('', expressionWords(node.source, context), span('w-op', ' with '), '{',
        join((node.changes || []).map(change => span('', span('w-var', change.name ?? '?'), ': ', change.v ? expressionWords(change.v, context) : span('w-missing', '?')))), '}');
    case 'missing': return span('w-missing', 'missing');
    default: return code(context, node);
  }
}

// ~ Switch patterns (SwitchPatterns.cs) ~
// In a switch over one of the project's enums whose members hold values, an arm or a case names a member and its
// values: Circle(radius), Shape.Square(_, 0). A name is given the value at its place, for the arm's 'when' and value (a
// case's 'when' and actions); '_' skips a place, worded "any"; anything else is a value it must equal. 'when' adds a
// condition. The words show the member as an enum's, and each name as the new name it is, its hover saying what it holds.

/** The project enum with values whose members a switch's arms or cases name, from the value's type, else from a pattern
 * that writes the enum's name: { name, short, holds } (holds: member → the types of its values), or null. */
export function switchPatternEnum(value, patterns, context) {
  const all = context?.symbols?.enumHolds;
  if (!all?.size) return null;
  const type = typeOf(value, context);
  const whole = type ? wholeName(all, type, context)
    : patterns.map(pattern => unqualify(pattern, context)).map(pattern => pattern?.k === 'dot' && pattern.left?.k === 'id' ? wholeName(all, pattern.left.name, context) : null).find(Boolean);
  return whole ? { name: whole, short: whole.slice(whole.lastIndexOf('.') + 1), holds: all.get(whole) } : null;
}

/** The member a pattern names in a switch over the enum: { member, written, args } (written: the enum's name when the
 * pattern writes it, with its namespace if it is written with one; args: its places, [] for none), or null when it is a
 * value to compare with. */
export function memberPatternOf(node, patternEnum, context = null) {
  if (!patternEnum || !node) return null;
  // Geo.Shape.Circle(radius): the namespace folded into the enum's name.
  node = unqualify(node, context);
  let written = null, part = node;
  if (node.k === 'dot') {
    if (node.left?.k !== 'id' || node.left.index || (node.left.name !== patternEnum.short && node.left.name !== patternEnum.name)) return null;
    written = node.left.name;
    part = node.right;
  }
  const name = part?.k === 'call' ? (part.target?.k === 'id' ? part.target.name : null) : part?.k === 'id' && !part.index ? part.name : null;
  if (!name || !patternEnum.holds.has(name)) return null;
  return { member: name, written, args: part.k === 'call' ? part.args || [] : [] };
}

/** A place of a member pattern: { name } for a name, { any: true } for '_', or { value } for a value it must equal. */
export function patternPlace(argument) {
  const value = argument?.v;
  if (value?.k === 'id' && !value.index && !argument.name) return value.name === '_' ? { any: true } : { name: value.name };
  return { value };
}

const ORDINALS = ['first', 'second', 'third', 'fourth', 'fifth'];

/** A place of a member: "the Shape.Circle's value", "the Shape.Square's second value". */
function placeText(patternEnum, member, i) {
  const holds = patternEnum.holds.get(member) || [];
  return `the ${patternEnum.short}.${member}'s ${holds.length <= 1 ? 'value' : `${ORDINALS[i] ?? `${i + 1}th`} value`}`;
}

/** An arm's or a case's pattern: a member pattern's words over an enum with values, else the value's. */
function switchPatternWords(node, patternEnum, context) {
  const pattern = memberPatternOf(node, patternEnum, context);
  if (!pattern) return node ? expressionWords(node, context) : span('w-missing', '?');
  const holds = patternEnum.holds.get(pattern.member) || [];
  const member = span('w-enum', (pattern.written ? pattern.written + '.' : '') + pattern.member);
  member.title = pattern.args.some(argument => patternPlace(argument).value)
    ? `Matches ${article(`${patternEnum.short}.${pattern.member}`)} with the values given`
    : `Matches ${article(`${patternEnum.short}.${pattern.member}`)}${holds.length ? `, whatever its ${holds.length === 1 ? 'value' : 'values'}` : ''}`;
  if (!pattern.args.length) return member;
  return span('', member, '(', join(pattern.args.map((argument, i) => {
    const place = patternPlace(argument);
    if (place.any) return h('span', { class: 'w-default', title: `any: ${placeText(patternEnum, pattern.member, i)} isn't read` }, 'any');
    if (place.name) return h('span', { class: 'w-var', title: `${place.name}: ${placeText(patternEnum, pattern.member, i)}${holds[i] ? `, ${article(holds[i])}` : ''}` }, place.name);
    return place.value ? expressionWords(place.value, context) : span('w-missing', '?');
  })), ')');
}

/**
 * What an operator on a project struct's value runs (OperatorOverloads.cs): "Vec2's operator +: {X: left.X + right.X,
 * …}", shown on hover. Undefined for other operators, which do what the workshop's do.
 */
function structOperatorTitle(node, context) {
  const operators = context.symbols?.structOperators;
  if (!operators?.size) return undefined;
  const sides = node.k === 'unary' ? [node.value] : [node.left, node.right];
  for (const side of sides) {
    const type = side ? typeOf(side, context) : null;
    const found = type && (operators.get(type) || []).find(operator => operator.op === node.op && operator.params.length === sides.length);
    if (found) return `${type}'s operator ${node.op}${found.value ? `: ${found.value}` : ' (its actions run here)'}`;
  }
  return undefined;
}

function join(parts) {
  const result = [];
  parts.forEach((part, i) => { if (i > 0) result.push(', '); result.push(part); });
  return result;
}

function argumentWords(argument, context) {
  return argument.name
    ? span('', span('w-arg-name', argument.name + ': '), expressionWords(argument.v, context))
    : expressionWords(argument.v, context);
}

function callWords(node, context) {
  const target = node.target;
  const args = node.args || [];
  if (target?.k === 'id') {
    // In a machine's state: GoTo(Chase) and Stop() change its own machine.
    const inner = innerMachineUse(node, context);
    if (inner) return machineWords(inner, context);
    const fired = firedEvent(node, context);
    if (fired) return firedWords(fired, args, context);
    // One of the project's functions called on a value, called plainly: Heal(Event Player, 50). The workshop's
    // element of the name (its Heal) is the one meant when it takes that many values.
    const plain = plainExtension(target.name, args, context);
    if (plain) return extensionWords(plain, args, context);
    const element = context.vocabulary.element(target.name);
    if (element) return elementCallWords(element, args, context);
    // assert(condition, message) (Tests.cs, Asserts.cs): Check Double(4) == 8 · "Doubles".
    if (isAssert(node, context)) return assertWords(args, context);
    // Decompressed(): true once the @Compressed arrays are decompressed (Compression.cs).
    if (target.name === 'Decompressed' && !args.length) {
      const words = span('w-fn', 'Decompressed');
      words.title = DECOMPRESSED_HELP.doc;
      return words;
    }
    return span('', span('w-user', target.name), '(', join(args.map(argument => argumentWords(argument, context))), ')');
  }
  if (target?.k === 'dot') {
    const words = span('', dotWords(target, context), '(', join(args.map(argument => argumentWords(argument, context))), ')');
    // A method of a type parameter's constraint: say which method runs.
    const title = constrainedCallTitle(target, context);
    if (title) words.title = title;
    return words;
  }
  return span('', expressionWords(target, context), '(', join(args.map(argument => argumentWords(argument, context))), ')');
}

/**
 * A call through a value of a type parameter with constraints ("target.TakeDamage(5)" with where T : Damageable):
 * what it runs, for its hover, or undefined.
 */
function constrainedCallTitle(target, context) {
  const parameters = context.typeParameters;
  if (!parameters?.size || target.right?.k !== 'id') return undefined;
  const type = typeOf(target.left, context);
  const constraints = type ? parameters.get(type) : null;
  if (!constraints?.length) return undefined;
  const name = target.right.name;
  for (const constraint of constraints) {
    const info = context.symbols.interfaces?.get(constraint);
    if (info ? interfaceHas(info, name, context) : context.symbols.classMembers?.get(constraint)?.has(name)) {
      return info
        ? `${constraint}'s ${name}: it runs the ${name} of the class ${type} is where this runs (where ${type} : ${constraints.join(', ')})`
        : `${constraint}'s ${name}: ${type} is ${constraint} or a class that extends it (where ${type} : ${constraints.join(', ')})`;
    }
  }
  return undefined;
}

/** Whether an interface, or one it includes, has a method of the name. */
function interfaceHas(info, name, context, depth = 0) {
  if ((info.methods || []).some(method => method.name === name)) return true;
  return depth < 10 && (info.includes || []).some(included => {
    const other = context.symbols.interfaces?.get(included);
    return other ? interfaceHas(other, name, context, depth + 1) : false;
  });
}

/**
 * The project's event a call fires ("Scored(3)" fires the event Scored): { name, params, doc, listeners... } from
 * symbols().events, or null. A workshop element of the same name wins when the values given do not fit the event.
 */
export function firedEvent(node, context) {
  node = unqualify(node, context);
  if (node?.k !== 'call' || node.target?.k !== 'id') return null;
  const info = lookup(context?.symbols?.events, node.target.name, context);
  if (!info) return null;
  const params = info.params || [];
  const given = (node.args || []).length;
  const fits = given >= params.filter(parameter => !parameter.def).length && given <= params.length;
  return fits || !context.vocabulary.element(node.target.name) ? info : null;
}

/**
 * "(Event Player, 5, default)": the values given for parameters ({ name, def }), by position or by name, with those left
 * out shown as their defaults and extra ones after. Null when there are none.
 */
function valuesWords(params, args, context) {
  const given = new Array(params.length).fill(null);
  const extra = [];
  let position = 0;
  for (const argument of args) {
    const index = argument.name ? params.findIndex(parameter => parameter.name === argument.name) : position < params.length ? position++ : -1;
    if (index >= 0 && !given[index]) given[index] = argument; else extra.push(argument);
  }
  const parts = params.map((parameter, i) => given[i] ? expressionWords(given[i].v, context)
    : span('w-default', parameter.def && parameter.def !== 'default' ? parameter.def : parameter.def ? 'default' : '?'));
  for (const argument of extra) parts.push(argumentWords(argument, context));
  return params.length || extra.length ? span('', '(', join(parts), ')') : null;
}

/** "Fire Scored(3)": firing an event, with the values left out shown as their defaults. */
function firedWords(info, args, context) {
  return span('', span('w-fn', 'Fire'), ' ', span('w-user', info.name), valuesWords(info.params || [], args, context));
}

const SEQUENCE_MEMBERS = new Set(['Start', 'Stop', 'IsRunning']);

/**
 * A sequence's Start, Stop or IsRunning ("Burn.Start(EventPlayer(), 5)"): { info, member, args }, with info from
 * symbols().sequences ({ name, params, playervar, doc }), or null.
 */
export function sequenceUse(node, context) {
  node = unqualify(node, context);
  if (node?.k !== 'dot' || node.left?.k !== 'id' || node.left.index) return null;
  const right = node.right;
  if (right?.k !== 'call' || right.target?.k !== 'id' || !SEQUENCE_MEMBERS.has(right.target.name)) return null;
  // A local variable of that name hides the sequence.
  if (context?.locals?.has(node.left.name)) return null;
  const info = lookup(context?.symbols?.sequences, node.left.name, context);
  return info ? { info, member: right.target.name, args: right.args || [] } : null;
}

/** A sequence member's values: the player first, for a sequence that runs for each player, then Start's values. */
function sequenceParameters({ info, member }) {
  return [...(info.playervar ? [{ name: 'player' }] : []), ...(member === 'Start' ? info.params || [] : [])];
}

/** "Start Burn(Event Player, 5, default)", "Stop Burn(Event Player)", "Burn Is Running(Event Player)". */
function sequenceWords(use, context) {
  const values = valuesWords(sequenceParameters(use), use.args, context);
  if (use.member === 'IsRunning') return span('', span('w-user', use.info.name), ' ', span('w-fn', 'Is Running'), values);
  return span('', span('w-fn', use.member), ' ', span('w-user', use.info.name), values);
}

/** Help for a sequence's Start, Stop or IsRunning, in the shape of a workshop element's: { name, doc, params }. */
export function sequenceHelp(use) {
  const { info, member } = use;
  const forWhom = info.playervar ? ' for the player' : '';
  const doc = member === 'Start' ? `Starts ${info.name}${forWhom}: its actions run over time, from the top. If it is already running, it starts over.`
    : member === 'Stop' ? `Stops ${info.name}${forWhom}, if it is running.`
    : `True while ${info.name} runs${forWhom}: from when it is started until its actions finish or it is stopped.`;
  return {
    name: member === 'IsRunning' ? `${info.name} Is Running` : `${member} ${info.name}`,
    doc: [info.doc, doc].filter(Boolean).join(' '),
    params: sequenceParameters(use).map(parameter => ({
      name: parameter.name,
      doc: parameter.name === 'player' && !parameter.type
        ? (member === 'IsRunning' ? 'Player' : 'Player, or an array of players')
        : [friendlyType(parameter.type), parameter.def ? 'can be left out' : null].filter(Boolean).join(', '),
    })),
  };
}

// ~ Work queues: "workqueue Reward(Player player, Number amount) 2 per tick { … }" (WorkSpread.cs) ~
// Work any rule adds (Reward.Add(EventPlayer(), 5)), done by a rule of the queue's own a few at a time, first added
// first; Reward.Count is how much waits and Reward.Clear() drops it. They read as workshop actions on an array: Add To
// Reward(Event Player, 5), Clear Reward, Count Of(Reward).

const WORK_QUEUE_CALLS = new Set(['Add', 'Clear']);

/**
 * A work queue's Add, Clear or Count ("Reward.Add(EventPlayer(), 5)", "Reward.Count"): { info, member, args }, with
 * info from symbols().workQueues ({ name, params, doc }), or null.
 */
export function workQueueUse(node, context) {
  node = unqualify(node, context);
  if (node?.k !== 'dot' || node.left?.k !== 'id' || node.left.index) return null;
  const right = node.right;
  let member, args = [];
  if (right?.k === 'call' && right.target?.k === 'id' && WORK_QUEUE_CALLS.has(right.target.name)) {
    member = right.target.name;
    args = right.args || [];
  } else if (right?.k === 'id' && right.name === 'Count' && !right.index) member = 'Count';
  else return null;
  // A local variable of that name hides the work queue.
  if (context?.locals?.has(node.left.name)) return null;
  const info = lookup(context?.symbols?.workQueues, node.left.name, context);
  return info ? { info, member, args } : null;
}

/** "Add To Reward(Event Player, 5)", "Clear Reward", "Count Of(Reward)". */
function workQueueWords(use, context) {
  const name = span('w-user', use.info.name);
  if (use.member === 'Add') return span('', span('w-fn', 'Add To'), ' ', name, valuesWords(use.info.params || [], use.args, context));
  if (use.member === 'Clear') return span('', span('w-fn', 'Clear'), ' ', name);
  return span('', span('w-fn', 'Count Of'), '(', name, ')');
}

/** Help for a work queue's Add, Clear or Count, in the shape of a workshop element's: { name, doc, params }. */
export function workQueueHelp(use) {
  const { info, member } = use;
  const doc = member === 'Add' ? `Adds work to ${info.name}: its actions run for these values after the work added before, a few at a time, so the server load stays down.`
    : member === 'Clear' ? `Drops the work waiting in ${info.name}. Work it has already taken goes on to its end.`
    : `How much work waits in ${info.name}: what was added and not taken yet.`;
  return {
    name: member === 'Add' ? `Add To ${info.name}` : member === 'Clear' ? `Clear ${info.name}` : `Count Of ${info.name}`,
    doc: [member === 'Add' ? info.doc : null, doc].filter(Boolean).join(' '),
    params: member === 'Add' ? (info.params || []).map(parameter => ({
      name: parameter.name,
      doc: [friendlyType(parameter.type), parameter.def ? 'can be left out' : null].filter(Boolean).join(', '),
    })) : [],
  };
}

// ~ Save codes: "playervar savecode Progress { level(1, 50); quests[24]; }" (SaveCodes/SaveCodes.cs) ~
// Variables kept between games in a code players copy down. Progress.Code(EventPlayer()) makes a player's code,
// Progress.Load(EventPlayer(), code) checks one and sets the variables, Progress.AskForCode(EventPlayer()) puts a keypad
// in front of the player and Progress.IsAsking(EventPlayer()) is true while it is open. They read as workshop elements:
// Progress Code(Event Player), Load Progress Code(Event Player, …), Ask For Progress Code(Event Player), Progress Keypad
// Open(Event Player).

const SAVE_CODE_MEMBERS = new Set(['Code', 'Load', 'AskForCode', 'IsAsking']);

/**
 * A save code's Code, Load, AskForCode or IsAsking ("Progress.Code(EventPlayer())"): { info, member, args }, with info
 * from symbols().saveCodes ({ name, playervar, doc }), or null.
 */
export function saveCodeUse(node, context) {
  node = unqualify(node, context);
  if (node?.k !== 'dot' || node.left?.k !== 'id' || node.left.index) return null;
  const right = node.right;
  if (right?.k !== 'call' || right.target?.k !== 'id' || !SAVE_CODE_MEMBERS.has(right.target.name)) return null;
  // A local variable of that name hides the save code.
  if (context?.locals?.has(node.left.name)) return null;
  const info = lookup(context?.symbols?.saveCodes, node.left.name, context);
  return info ? { info, member: right.target.name, args: right.args || [] } : null;
}

/** A save code member's values: the player for a player's save code, and always for the keypad; Load's code after it. */
function saveCodeParameters({ info, member }) {
  const player = info.playervar || member === 'AskForCode' || member === 'IsAsking';
  return [...(player ? [{ name: 'player' }] : []), ...(member === 'Load' ? [{ name: 'code' }] : [])];
}

/** "Progress Code(Event Player)", "Load Progress Code(Event Player, …)", "Ask For Progress Code(Event Player)",
 * "Progress Keypad Open(Event Player)". */
function saveCodeWords(use, context) {
  const name = span('w-user', use.info.name);
  const values = valuesWords(saveCodeParameters(use), use.args, context);
  switch (use.member) {
    case 'Code': return span('', name, ' ', span('w-fn', 'Code'), values);
    case 'Load': return span('', span('w-fn', 'Load'), ' ', name, ' ', span('w-fn', 'Code'), values);
    case 'AskForCode': return span('', span('w-fn', 'Ask For'), ' ', name, ' ', span('w-fn', 'Code'), values);
    default: return span('', name, ' ', span('w-fn', 'Keypad Open'), values);
  }
}

/** Help for a save code's Code, Load, AskForCode or IsAsking, in the shape of a workshop element's: { name, doc, params }. */
export function saveCodeHelp(use) {
  const { info, member } = use;
  const whose = info.playervar ? "the player's" : "the game's";
  const doc = member === 'Code'
    ? `Makes a code of ${whose} variables that ${info.name} keeps, as they are now, and gives it. It stays until the next one is made, so a HUD text showing it shows the newest.`
    : member === 'Load'
    ? `Checks a code and, when it is right, sets ${whose} variables that ${info.name} keeps from it. True when it was right: a code with a wrong character, or two swapped, never is.`
    : member === 'AskForCode'
    ? `Puts a keypad in front of the player: they aim at a key and press Interact. BACK takes the last character away and DONE loads the code, or says it is wrong.`
    : `True while the player has ${info.name}'s keypad open: until they press DONE. Interact types on it, so rules that use Interact can check this first.`;
  return {
    name: member === 'Code' ? `${info.name} Code` : member === 'Load' ? `Load ${info.name} Code`
      : member === 'AskForCode' ? `Ask For ${info.name} Code` : `${info.name} Keypad Open`,
    doc: [member === 'Code' || member === 'AskForCode' ? info.doc : null, doc].filter(Boolean).join(' '),
    params: saveCodeParameters(use).map(parameter => ({
      name: parameter.name,
      doc: parameter.name === 'player'
        ? (member === 'AskForCode' ? 'The player who types the code' : member === 'IsAsking' ? 'Player' : `The player whose code it is`)
        : 'String: the code, dashes and spaces skipped',
    })),
  };
}

// ~ Entity queries: "Drone.All", "Drone.Count", "Drone.Where(drone => drone.Health < 50)" (Types/Classes/EntityQueries.cs) ~
// Every class and interface has them: its objects that exist, in the order of their slots, made with a Filtered Array
// over the slots objects live in. They read as workshop elements: All Drones, Number Of Drones, and Where as the
// Filtered Array it is, Filtered Array(All Drones, Current Array Element.Health < 50). Arrays' Where (another name for
// Filter), Sort, Map, Any and All read as the workshop's array functions too: a lambda's value is Current Array
// Element, and its second value Current Array Index.

/** The workshop's array functions by the OSTW names that run them, with their element's code for help. */
const ARRAY_FUNCTIONS = new Map([
  ['FilteredArray', 'Filtered Array'], ['Filter', 'Filtered Array'], ['Where', 'Filtered Array'],
  ['SortedArray', 'Sorted Array'], ['Sort', 'Sorted Array'],
  ['Map', 'Mapped Array'],
  ['IsTrueForAny', 'Is True For Any'], ['Any', 'Is True For Any'],
  ['IsTrueForAll', 'Is True For All'], ['All', 'Is True For All'],
]);
const ARRAY_FUNCTION_CODES = new Map([['Filtered Array', 'FilteredArray'], ['Sorted Array', 'SortedArray'], ['Mapped Array', 'MappedArray'],
  ['Is True For Any', 'IsTrueForAny'], ['Is True For All', 'IsTrueForAll']]);

/** A type's name as many: Drone → Drones, Box → Boxes, Enemy → Enemies. A name in a namespace goes by its own. */
export function pluralName(type) {
  const name = type.slice(type.lastIndexOf('.') + 1);
  if (/(s|x|z|ch|sh)$/.test(name)) return name + 'es';
  if (/[^aeiouAEIOU]y$/.test(name)) return name.slice(0, -1) + 'ies';
  return name + 's';
}

/**
 * A query of a class or interface ("Drone.All", "Drone.Count", "Drone.Where(drone => …)"): { type, info, member, lambda },
 * info from symbols().queries ({ names, classes, elements, uses }), or null. A member of the class's own with the name
 * isn't one: the compile lists the queries each has.
 */
export function queryUse(node, context) {
  node = unqualify(node, context);
  if (node?.k !== 'dot' || node.left?.k !== 'id' || node.left.index) return null;
  const right = node.right;
  const where = right?.k === 'call' && right.target?.k === 'id' && right.target.name === 'Where';
  // All can be indexed: Drone.All[0].
  const member = where ? 'Where' : right?.k === 'id' && (right.name === 'All' || (right.name === 'Count' && !right.index)) ? right.name : null;
  if (!member || context?.locals?.has(node.left.name)) return null;
  const type = wholeName(context?.symbols?.queries, node.left.name, context);
  const info = type === null ? null : context.symbols.queries.get(type);
  if (!info?.names?.includes(member)) return null;
  return { type, info, member, lambda: where ? right.args?.[0]?.v ?? null : null, index: member === 'All' ? right.index ?? null : null };
}

/** Whose objects a type's queries give, as words: "Drones and FastDrones"; null when no class that can be made is one. */
function queryClassesWords(info) {
  const classes = (info.classes || []).map(pluralName);
  if (!classes.length) return null;
  return classes.length === 1 ? classes[0] : classes.slice(0, -1).join(', ') + ' and ' + classes.at(-1);
}

/** The hover of a query's words. */
function queryTitle(use) {
  const shown = use.type.slice(use.type.lastIndexOf('.') + 1);
  const classes = queryClassesWords(use.info);
  const elements = use.info.elements;
  const count = !elements ? null : use.member === 'Count' ? elements.count : use.member === 'All' ? elements.all : elements.where;
  const cost = count === null ? ''
    : ` Each use costs ${count} element${count === 1 ? '' : 's'}${use.member === 'Where' ? ", and the condition's" : ''}.`;
  const none = classes ? '' : ` No class that can be made is a ${shown}, so there are none.`;
  return (use.member === 'Count'
    ? `${use.type}.Count: how many ${shown} objects exist${classes ? ` (${classes})` : ''}, counted without making the list.`
    : use.member === 'All'
    ? `${use.type}.All: every ${shown} that exists${classes ? ` (${classes})` : ''}, in the order of their slots.`
    : `${use.type}.Where: the ${shown} objects the condition is true for, in the order of their slots, in one Filtered Array.`) + none + cost;
}

/** "All Drones", "Number Of Drones", "Filtered Array(All Drones, Current Array Element.Health < 50)". */
export function queryWords(use, context) {
  const title = queryTitle(use);
  const many = pluralName(use.type);
  if (use.member === 'Count') return h('span', { class: 'w-fn', title }, `Number Of ${many}`);
  const all = h('span', { class: 'w-fn', title }, `All ${many}`);
  if (use.member === 'All') return use.index ? span('', all, use.index.map(index => ['[', expressionWords(index, context), ']'])) : all;
  return span('', h('span', { class: 'w-fn', title }, 'Filtered Array'), '(', all, ', ', lambdaWords(use.lambda, [use.type], context), ')');
}

/** Help for a query, in the shape of a workshop element's: { name, doc, params }. */
export function queryHelp(use) {
  const shown = use.type.slice(use.type.lastIndexOf('.') + 1);
  const many = pluralName(use.type);
  const classes = queryClassesWords(use.info);
  const whose = classes ? `They are ${classes}.` : `No class that can be made is a ${shown}, so there are none.`;
  const keep = 'A foreach over it works the list out once, so deleting them in the loop skips none.';
  if (use.member === 'Count') {
    return { name: `Number Of ${many}`, doc: `${use.type}.Count: how many ${shown} objects exist: made with new and not yet deleted. ${whose}`, params: [] };
  }
  if (use.member === 'All') {
    return { name: `All ${many}`, doc: `${use.type}.All: every ${shown} that exists, in the order of their slots: made with new and not yet deleted. ${whose} ${keep}`, params: [] };
  }
  return {
    name: `All ${many} Where`,
    doc: `${use.type}.Where: the ${shown} objects the condition is true for, in the order of their slots, in one Filtered Array. ${whose} ${keep}`,
    params: [{ name: 'condition', doc: `Whether to keep a ${shown}: its value, Current Array Element, is the ${shown} it is on` }],
  };
}

/** An array function with a lambda ("list.Where(value => value > 3)", "list.Map(value => value * 2)"): { name, array,
 * lambda, elementType }, or null. A value of a type with a method of that name of its own isn't one. */
export function arrayFunctionUse(node, context) {
  node = unqualify(node, context);
  if (node?.k !== 'dot' || node.right?.k !== 'call' || node.right.target?.k !== 'id') return null;
  const name = ARRAY_FUNCTIONS.get(node.right.target.name);
  const args = node.right.args || [];
  if (!name || args.length !== 1 || args[0].v?.k !== 'lambda' || args[0].name) return null;
  // A class's or interface's own: Drone.Where is a query, or the class's static method.
  if (node.left?.k === 'id' && !context?.locals?.has(node.left.name)
    && (context?.symbols?.classMembers?.has(node.left.name) || context?.symbols?.interfaces?.has(node.left.name))) return null;
  const type = typeOf(node.left, context);
  if (type && !type.endsWith('[]')) return null;
  return { name, array: node.left, lambda: args[0].v, elementType: type ? type.slice(0, -2) : null };
}

/** "Filtered Array(Global.list, Current Array Element > 3)". */
function arrayFunctionWords(use, context) {
  return span('', span('w-fn', use.name), '(', expressionWords(use.array, context), ', ', lambdaWords(use.lambda, [use.elementType], context), ')');
}

/** Help for an array function: the workshop element's. */
export function arrayFunctionHelp(use, vocabulary) {
  return vocabulary.element(ARRAY_FUNCTION_CODES.get(use.name)) ?? null;
}

/** A lambda's value as an array function works it out for each value: its first name is Current Array Element, its
 * second Current Array Index. `types` are the names' types, when known. A lambda with statements shows as code. */
function lambdaWords(lambda, types, context) {
  if (lambda?.k !== 'lambda' || !lambda.body) return lambda ? code(context, lambda) : span('w-missing', '?');
  const params = lambda.params || [];
  const arrayParams = new Map();
  const locals = new Set(context.locals || []);
  const localTypes = new Map(context.localTypes || []);
  params.forEach((name, i) => {
    if (!name) return;
    arrayParams.set(name, i === 0 ? 'Current Array Element' : 'Current Array Index');
    locals.add(name);
    const type = i === 0 ? types[0] : 'Number';
    if (type) localTypes.set(name, type); else localTypes.delete(name);
  });
  return expressionWords(lambda.body, { ...context, locals, localTypes, arrayParams });
}

/**
 * A loop's or a work queue's pace, as words after its head: " · 4 per tick", " · 1 every 0.5 seconds" (WorkSpread.cs).
 * Null when it has none.
 */
export function paceWords(pace, context) {
  if (!pace) return null;
  const count = pace.count && pace.count.k !== 'missing' ? expressionWords(pace.count, context) : span('w-missing', '?');
  const seconds = pace.every && pace.every.k !== 'missing' ? expressionWords(pace.every, context) : span('w-missing', '?');
  const one = pace.every?.k === 'number' && pace.every.value === 1;
  return span('w-pace', ' · ', count, pace.every ? [' every ', seconds, one ? ' second' : ' seconds'] : ' per tick');
}

// A machine is states that run one at a time: "playervar machine Brain { state Idle { … } state Chase { … } }". Rules
// start it (Brain.Start(EventPlayer())), move it (Brain.GoTo(EventPlayer(), Brain.Chase)), stop it and check it
// (Brain.Current(EventPlayer()) == Brain.Chase, Brain.IsRunning(EventPlayer())). Inside a state, GoTo(Chase) and Stop()
// change its own machine.

const MACHINE_MEMBERS = new Set(['Start', 'GoTo', 'Stop', 'Current', 'IsRunning']);

/**
 * A machine's member ("Brain.GoTo(EventPlayer(), Brain.Chase)"): { info, member, args }, or one of its states
 * ("Brain.Chase"): { info, state }, with info from symbols().machines ({ name, states, playervar, doc }). Else null.
 */
export function machineUse(node, context) {
  node = unqualify(node, context);
  if (node?.k !== 'dot' || node.left?.k !== 'id' || node.left.index) return null;
  // A local variable of that name hides the machine.
  if (context?.locals?.has(node.left.name)) return null;
  const info = lookup(context?.symbols?.machines, node.left.name, context);
  if (!info) return null;
  const right = node.right;
  if (right?.k === 'id' && !right.index && info.states.includes(right.name)) return { info, state: right.name };
  if (right?.k === 'call' && right.target?.k === 'id' && MACHINE_MEMBERS.has(right.target.name)) return { info, member: right.target.name, args: right.args || [] };
  return null;
}

/** In a machine's state (context.machine), its own GoTo(Chase) or Stop(): { info, member, args, inner: true }, or null. */
export function innerMachineUse(node, context) {
  const info = context?.machine;
  if (!info || node?.k !== 'call' || node.target?.k !== 'id' || node.target.index) return null;
  if (node.target.name !== 'GoTo' && node.target.name !== 'Stop') return null;
  return { info, member: node.target.name, args: node.args || [], inner: true };
}

/** A machine member's values: the player first, for a machine that runs for each player (not inside a state), then GoTo's state. */
function machineParameters({ info, member, inner }) {
  return [...(info.playervar && !inner ? [{ name: 'player' }] : []), ...(member === 'GoTo' ? [{ name: 'state' }] : [])];
}

/** How a machine member is named: "Start Brain", "Brain Go To", "Brain State"; inside a state "Go To" and "Stop Brain". */
function machineMemberName({ info, member, inner }) {
  if (member === 'GoTo') return inner ? 'Go To' : `${info.name} Go To`;
  if (member === 'Current') return `${info.name} State`;
  if (member === 'IsRunning') return `${info.name} Is Running`;
  return `${member} ${info.name}`;
}

/**
 * "Start Brain(Event Player)", "Brain Go To(Event Player, Chase)", "Stop Brain(Event Player)", "Brain State(Event
 * Player)", "Brain Is Running(Event Player)"; inside a state "Go To(Chase)" and "Stop Brain".
 */
function machineWords(use, context) {
  const values = valuesWords(machineParameters(use), use.args, context);
  const { info, member, inner } = use;
  if (member === 'Start' || member === 'Stop') return span('', span('w-fn', member), ' ', span('w-user', info.name), values);
  if (member === 'GoTo' && inner) return span('', span('w-fn', 'Go To'), values);
  return span('', span('w-user', info.name), ' ', span('w-fn', member === 'GoTo' ? 'Go To' : member === 'Current' ? 'State' : 'Is Running'), values);
}

/** A machine's state as a value: "Brain.Chase", the way the project's enums show. */
function machineStateWords(info, state) {
  return span('w-enum', span('w-scope', info.name + '.'), state);
}

/** Help for a machine's member, in the shape of a workshop element's: { name, doc, params }. */
export function machineHelp(use) {
  const { info, member, inner } = use;
  const forWhom = info.playervar && !inner ? ' for the player' : '';
  const first = info.states[0] ?? 'its first state';
  const doc = inner
    ? (member === 'GoTo'
      ? `Moves ${info.name} to the state now: this state's actions end here, its exit actions run, and the new state's actions start. Going to the state it is in starts it over.`
      : `Stops ${info.name}: this state's actions end here, and its exit actions run.`)
    : member === 'Start' ? `Starts ${info.name}${forWhom} in ${first}. If it is running, it starts over: the state it is in stops, and its exit actions run.`
    : member === 'GoTo' ? `Moves ${info.name}${forWhom} to the state: the state it is in stops, its exit actions run, and the new state's actions start. Nothing changes if it is in that state already. If it isn't running, it starts in that state.`
    : member === 'Stop' ? `Stops ${info.name}${forWhom}: the state it is in stops, and its exit actions run.`
    : member === 'Current' ? `The state ${info.name} is in${forWhom}, to compare with one of its states: ${info.name} State(…) == ${first}. No state while it isn't running.`
    : `True while ${info.name} runs${forWhom}: from Start or Go To until Stop.`;
  return {
    name: machineMemberName(use),
    doc: [info.doc, doc].filter(Boolean).join(' '),
    params: machineParameters(use).map(parameter => ({
      name: parameter.name,
      doc: parameter.name === 'state' ? `One of ${info.name}'s states: ${info.states.join(', ')}`
        : member === 'Current' || member === 'IsRunning' ? 'Player' : 'Player, or an array of players',
    })),
  };
}

/** Help for firing an event, in the shape of a workshop element's: { name, doc, params: [{ name, doc }] }. */
export function eventHelp(info) {
  const count = info.listeners?.length ?? 0;
  const runs = count === 0 ? `${info.name} has no listeners yet, so firing it does nothing.`
    : `Runs ${count === 1 ? `the listener of ${info.name}` : `the ${count} listeners of ${info.name}, one after another`}`
      + (info.subroutine ? `, by calling the subroutine "${info.subroutine}".` : ', here.');
  return {
    name: `Fire ${info.name}`,
    doc: [info.doc, runs].filter(Boolean).join(' '),
    params: (info.params || []).map(parameter => {
      const attrs = parameter.attrs || [];
      const notes = [friendlyType(parameter.type)];
      if (attrs.includes('ref')) notes.push('a variable: the listeners can change it');
      if (parameter.def) notes.push('can be left out');
      return { name: parameter.name, doc: notes.filter(Boolean).join(', ') };
    }),
  };
}

/** A workshop value or action with every parameter shown, as the in-game editor does. */
function elementCallWords(element, args, context) {
  const parameters = element.params || [];
  if (parameters.length === 0 && args.length === 0) return span('w-fn', element.name);

  // Match the arguments to parameters: positional ones first, then named ones ("TurnRate: 200").
  const given = new Array(parameters.length).fill(null);
  const extra = [];
  let position = 0;
  for (const argument of args) {
    if (argument.name) {
      const index = parameters.findIndex(parameter => parameter.name.replace(/ /g, '') === argument.name);
      if (index >= 0) given[index] = argument; else extra.push(argument);
    } else if (position < parameters.length) {
      given[position++] = argument;
    } else extra.push(argument);
  }

  const parts = parameters.map((parameter, i) =>
    given[i] ? expressionWords(given[i].v, context) : span('w-default', defaultText(parameter)));
  for (const argument of extra) parts.push(argumentWords(argument, context));
  return span('', span('w-fn', element.name), '(', join(parts), ')');
}

/** Names a rule or subroutine defines for itself, so they are not mistaken for a global or player variable. */
export function localNames(body, parameters = []) {
  const names = new Set(parameters.map(parameter => parameter.name).filter(Boolean));
  const visit = statement => {
    if (!statement || typeof statement !== 'object') return;
    if (Array.isArray(statement)) { statement.forEach(visit); return; }
    if ((statement.k === 'define' || statement.k === 'foreach') && statement.name) names.add(statement.name);
    // A tuple taken apart into new variables: define (health, at) = Find(), foreach ((Number id, Vector at) in pairs).
    for (const target of patternNews(statement.targets)) names.add(target.name);
    for (const key of ['body', 'then', 'else', 'elseIfs', 'init', 'statements']) visit(statement[key]);
  };
  visit(body);
  return names;
}

/** The new variables a tuple taken apart makes (Destructuring.cs), in its parentheses and the ones in them. */
export function patternNews(targets) {
  const news = [];
  const visit = list => {
    for (const target of list || []) {
      if (target?.k === 'new' && target.name) news.push(target);
      else if (target?.k === 'nested') visit(target.targets);
    }
  };
  visit(targets);
  return news;
}

/**
 * The types a rule or subroutine gives its own names ("Queue<Player> waiting;", a parameter "Number amount"), so a
 * collection kept in one reads like the others. A name declared without a type (define) is not in it.
 */
export function localTypes(body, parameters = []) {
  const types = new Map();
  for (const parameter of parameters) if (parameter?.name && parameter.type) types.set(parameter.name, parameter.type);
  const visit = statement => {
    if (!statement || typeof statement !== 'object') return;
    if (Array.isArray(statement)) { statement.forEach(visit); return; }
    if (statement.k === 'define' && statement.name && statement.type && statement.type !== 'define') types.set(statement.name, statement.type);
    // A foreach's variable: foreach (T item in Items).
    if (statement.k === 'foreach' && statement.name && statement.type && statement.type !== 'define') types.set(statement.name, statement.type);
    for (const target of patternNews(statement.targets)) if (target.type && target.type !== 'define') types.set(target.name, target.type);
    for (const key of ['body', 'then', 'else', 'elseIfs', 'init', 'statements']) visit(statement[key]);
  };
  visit(body);
  return types;
}

/** The names of a body's foreach variables: they exist only inside their loops. */
export function loopVariables(body) {
  const names = new Set();
  const visit = statement => {
    if (!statement || typeof statement !== 'object') return;
    if (Array.isArray(statement)) { statement.forEach(visit); return; }
    if (statement.k === 'foreach' && statement.name) names.add(statement.name);
    for (const key of ['body', 'then', 'else', 'elseIfs', 'init', 'statements']) visit(statement[key]);
  };
  visit(body);
  return names;
}

/** A type without its '?' (may be null): a Zombie? holds Zombie objects. */
function withoutNull(type) {
  return typeof type === 'string' ? type.replace(/\?$/, '') : type;
}

/** The type of a value in an array of `type`, once for each index: a Cooldown[] at [2] is a Cooldown. */
function indexedType(type, index) {
  if (!index?.length || !type) return type;
  let result = type.trim();
  for (let count = 0; count < index.length; count++) {
    const element = /^(.*?)\s*\[\s*\]$/s.exec(result);
    if (!element) return null;
    result = element[1];
  }
  return result;
}

/**
 * The declared type of a variable an expression names, or null when the editor cannot tell: a local, a global or
 * player variable ("scores", "EventPlayer().scores"), or a field of an object of one of the project's classes. A
 * value in an array is the array's type without its [] ("abilities[2]" of a Cooldown[] is a Cooldown).
 */
export function typeOf(node, context) {
  const symbols = context.symbols;
  node = unqualify(node, context);
  // A value said not to be null is its value.
  if (node?.k === 'nonNull') return typeOf(node.value, context);
  if (node?.k === 'id') {
    const type = context.locals?.has(node.name) ? context.localTypes?.get(node.name) ?? null
      : lookup(symbols.globalTypes, node.name, context) ?? symbols.playerTypes?.get(node.name) ?? symbols.teamTypes?.get(node.name) ?? null;
    return withoutNull(indexedType(type, node.index));
  }
  if (node?.k === 'dot' && node.right?.k === 'id') {
    const leftType = node.left?.k === 'this' ? context.thisClass ?? null : typeOf(node.left, context);
    const fields = leftType ? symbols.classFields?.get(leftType) : null;
    if (fields) return withoutNull(indexedType(fields.get(node.right.name) ?? null, node.right.index));
    // A team's value of a team variable (TeamVariables.cs).
    if (symbols.teamTypes?.has(node.right.name) && teamVariableOn(node.left, node.right.name, context)) return withoutNull(indexedType(symbols.teamTypes.get(node.right.name), node.right.index));
    // Something that is not an object of a project class, such as Event Player or a Player: the name is a player
    // variable.
    return !leftType || leftType === 'Player' ? withoutNull(indexedType(symbols.playerTypes?.get(node.right.name) ?? null, node.right.index)) : null;
  }
  return null;
}

/** The collection (List, Queue, Set or Dictionary) or timer (Cooldown, Timer, Stopwatch) an expression names: { kind,
 * args }, or null. */
export function collectionOf(node, context) {
  return parseCollectionType(typeOf(node, context), context.symbols.notCollections);
}

/** A collection's or timer's member in use ("spawns.Add(v)", "spawns.Count", "dash.Start(4)"): { collection,
 * operation, args }, or null. */
export function collectionUse(node, context) {
  node = unqualify(node, context);
  if (node?.k !== 'dot') return null;
  const right = node.right;
  const called = right?.k === 'call' && right.target?.k === 'id';
  if (!called && !(right?.k === 'id' && !right.index)) return null;
  const collection = collectionOf(node.left, context);
  if (!collection) return null;
  const args = called ? right.args || [] : [];
  const operation = operationFor(collection.kind, called ? right.target.name : right.name, called, args.length);
  return operation ? { collection, operation, args } : null;
}

// An extension method is one of the project's functions whose first parameter is "this": "void Heal(this Player player,
// Number amount)". Code calls it on a value, EventPlayer().Heal(50), which is the call Heal(EventPlayer(), 50): a row
// shows it so, the way the workshop runs it, with the value it is called on first.

/** Whether one of an extension method's overloads takes this many values, counting the one it is called on. */
function takesCount(info, count) {
  const parameters = [info.thisName, ...(info.params || [])];
  const required = 1 + (info.params || []).filter(parameter => !parameter.def).length;
  return count >= required && count <= parameters.length;
}

/**
 * An extension method called on a value ("EventPlayer().Heal(50)"): { info, args }, with info from
 * symbols().extensions ({ name, thisType, thisName, params, ret, doc }), or null. A method the value's class has of
 * the name wins, as it does in the compiler.
 */
export function extensionUse(node, context) {
  node = unqualify(node, context);
  if (node?.k !== 'dot') return null;
  const right = node.right;
  if (right?.k !== 'call' || right.target?.k !== 'id') return null;
  const overloads = seenExtensions(right.target.name, context);
  if (!overloads?.length) return null;
  const type = node.left?.k === 'this' ? context.thisClass ?? null : typeOf(node.left, context);
  if (type && context.symbols.classMembers?.get(type)?.has(right.target.name)) return null;
  const args = right.args || [];
  const fits = info => takesCount(info, args.length + 1);
  const info = overloads.find(candidate => fits(candidate) && type && withoutNull(candidate.thisType) === type)
    ?? overloads.find(fits) ?? overloads[0];
  return { info, args };
}

/** An extension method called plainly ("Heal(EventPlayer(), 50)"): its info, when the project's function takes that many
 * values and the workshop's element of the name (if any) doesn't. Else null. */
function plainExtension(name, args, context) {
  const overloads = seenExtensions(name, context);
  if (!overloads?.length || args.length === 0) return null;
  const info = overloads.find(candidate => takesCount(candidate, args.length));
  if (!info) return null;
  const element = context.vocabulary.element(name);
  const elementTakes = element?.params?.length ?? -1;
  return element && elementTakes === args.length ? null : info;
}

/** An extension method's overloads that code in the context can call: those whose namespace it sees, the nearest
 * first (the one in its own namespace before one at the top level). */
function seenExtensions(name, context) {
  const overloads = (context?.symbols?.extensions?.get(name) || []).filter(info => namespaceSeen(info.ns, context));
  if (overloads.length < 2) return overloads;
  // How near each is: its namespace's place in the order the code reads names from (namesFor's).
  const order = namesFor('', context);
  const distance = info => order.indexOf(info.ns ? info.ns + '.' : '');
  return [...overloads].sort((a, b) => distance(a) - distance(b));
}

/** "Heal(Event Player, 50)": an extension method's call, the value it is called on first. */
function extensionWords(info, args, context) {
  const parameters = [{ name: info.thisName }, ...(info.params || [])];
  return span('', span('w-user', info.name), valuesWords(parameters, args, context) ?? '()');
}

/** "a Player", "an Enemy". */
export function article(word) {
  return (/^[aeiou]/i.test(word || '') ? 'an ' : 'a ') + word;
}

/** Help for an extension method's call, in the shape of a workshop element's: { name, doc, params }. */
export function extensionHelp(info) {
  const type = friendlyType(info.thisType);
  return {
    name: info.name,
    doc: [info.doc, `One of this project's functions, called on ${article(type)}: in value.${info.name}(…), ${info.thisName} is the value before the dot.`]
      .filter(Boolean).join(' '),
    params: [
      { name: info.thisName, doc: `the ${type} it is called on: the value before the dot` },
      ...(info.params || []).map(parameter => ({ name: parameter.name, doc: [friendlyType(parameter.type), parameter.def ? 'can be left out' : null].filter(Boolean).join(', ') })),
    ],
  };
}

/** "<0> points", score  reads as the workshop's  Custom String("{0} points", Global.score). */
function stringWords(node, context) {
  const text = (node.text || '""').replace(/<(\d)>/g, '{$1}');
  const formats = (node.formats || []).map(format => [', ', expressionWords(format, context)]);
  return span('', span('w-fn', node.localized ? 'String' : 'Custom String'), '(', span('w-string', text), formats, ')');
}

/** A variable the way the in-game editor writes it: "Global.Score" or "Event Player.Score". */
function identifierWords(node, context) {
  // A name of an array function's lambda: the value the workshop is on.
  const element = context.arrayParams?.get(node.name);
  if (element) {
    const name = h('span', { class: 'w-fn', title: element.endsWith('Index')
      ? `${node.name}: the index of the value the array function is on, from 0` : `${node.name}: the value the array function is on` }, element);
    return node.index ? span('', name, node.index.map(index => ['[', expressionWords(index, context), ']'])) : name;
  }
  // A team variable alone, in a rule for each player, is the event player's team's (TeamVariables.cs).
  if (isTeamVariable(node.name, context)) return teamVariableWords(node.name, null, node.index, context);
  const local = context.locals?.has(node.name);
  // In a machine's state, its machine's states go by their names alone: GoTo(Chase).
  if (!local && !node.index && context.machine?.states.includes(node.name)) return span('w-enum', node.name);
  const global = local ? null : wholeName(context.symbols.globals, node.name, context);
  const scope = local ? null
    : global ? 'Global.'
    : context.symbols.players.has(node.name) ? 'Event Player.' : null;
  const name = scope ? span('', span('w-scope', scope), span('w-var', node.name)) : span('w-var', node.name);
  // A packed variable (Packing.cs): its hover says how the workshop reads it, and what that costs.
  const packed = global ? context.symbols.packedGlobals?.get(global) : scope ? context.symbols.packedPlayers?.get(node.name) : null;
  if (packed) name.title = packedReadTitle(node.name, packed);
  if (!node.index) return name;
  return span('', name, node.index.map(index => ['[', expressionWords(index, context), ']']));
}

function dotWords(node, context) {
  // A sequence's Start, Stop or IsRunning: Start Burn(Event Player, 5).
  const sequence = sequenceUse(node, context);
  if (sequence) return sequenceWords(sequence, context);
  // A work queue's Add, Clear or Count: Add To Reward(Event Player, 5).
  const queue = workQueueUse(node, context);
  if (queue) return workQueueWords(queue, context);
  // A save code's Code, Load, AskForCode or IsAsking: Ask For Progress Code(Event Player).
  const saveCode = saveCodeUse(node, context);
  if (saveCode) return saveCodeWords(saveCode, context);
  // A class's or interface's query: All Drones, Number Of Drones, Filtered Array(All Drones, …).
  const query = queryUse(node, context);
  if (query) return queryWords(query, context);
  // A machine's Start, GoTo, Stop, Current or IsRunning, or one of its states: Brain Go To(Event Player, Brain.Chase).
  const machine = machineUse(node, context);
  if (machine) return machine.state ? machineStateWords(machine.info, machine.state) : machineWords(machine, context);
  // A collection's member, as a workshop element whose first value is the collection: Add To Queue(Global.spawns, v).
  const use = collectionUse(node, context);
  if (use) {
    const parts = [expressionWords(node.left, context), ...use.args.map(argument => argumentWords(argument, context))];
    return span('', span('w-fn', use.operation.name), '(', join(parts), ')');
  }
  // One of the project's functions called on a value, as the workshop runs it, the value first: Heal(Event Player, 50).
  const extension = extensionUse(node, context);
  if (extension) {
    // Its brackets were for the dot: (a + b).Doubled() reads Doubled(a + b).
    const value = node.left?.k === 'group' && node.left.value ? node.left.value : node.left;
    return extensionWords(extension.info, [{ v: value }, ...extension.args], context);
  }
  // An array function with a lambda: Filtered Array(Global.list, Current Array Element > 3).
  const arrayFunction = arrayFunctionUse(node, context);
  if (arrayFunction) return arrayFunctionWords(arrayFunction, context);
  // Enumerator member: Button.PrimaryFire -> Primary Fire
  if (node.left?.k === 'id' && node.right?.k === 'id' && !node.left.index && !node.right.index) {
    const member = context.vocabulary.enumMember(node.left.name, node.right.name);
    if (member) return span('w-enum', member.name);
    // One of the project's own enums: BossPart.Cannon.
    if (lookup(context.symbols.enums, node.left.name, context)?.has(node.right.name)) {
      return span('w-enum', span('w-scope', node.left.name + '.'), node.right.name);
    }
  }
  // A team's value of a team variable: Team.Team1.score is Global.score[0] (TeamVariables.cs).
  if (node.right?.k === 'id' && teamVariableOn(node.left, node.right.name, context)) return teamVariableWords(node.right.name, node.left, node.right.index, context);
  // What follows the dot is a member of what is before it: EventPlayer().score is "Event Player.score", whose
  // score is not shown as a player variable of its own ("Event Player.Event Player.score").
  const right = node.right?.k === 'id'
    ? span('', span('w-var', node.right.name), (node.right.index || []).map(index => ['[', expressionWords(index, context), ']']))
    : expressionWords(node.right, context);
  const words = span('', expressionWords(node.left, context), '.', right);
  // A method of a type parameter's constraint (where T : Damageable): its hover says which method runs.
  if (node.right?.k === 'call' && node.right.target?.k === 'id') {
    const title = constrainedCallTitle({ left: node.left, right: node.right.target }, context);
    if (title) words.title = title;
  }
  // A packed player variable on a player (Packing.cs): its hover says how the workshop reads it.
  const packed = node.right?.k === 'id' ? packedOn(node.left, node.right.name, context) : null;
  if (packed) words.title = packedReadTitle(node.right.name, packed);
  return words;
}

// ~ Statements and conditions ~

/** A condition as the in-game editor shows it: "Value  ==  Value". */
export function conditionWords(node, context) {
  if (node?.k === 'binary' && COMPARISONS.has(node.op)) {
    return span('', expressionWords(node.left, context), h('span', { class: 'w-op', title: structOperatorTitle(node, context) }, '  ' + node.op + '  '),
      expressionWords(node.right, context));
  }
  return span('', expressionWords(node, context), span('w-op', '  ==  '), span('w-value', 'True'));
}

/** Describes what an assignment changes, in workshop terms. */
function variableTarget(target, context) {
  // name, name[index], player.name, player.name[index], and Shapes.name (a global variable in namespace Shapes)
  let player = null, name = null, index = null;
  let node = target;
  if (node?.k === 'index') { index = node.index; node = node.array; }
  node = unqualify(node, context);
  if (node?.k === 'id') {
    name = node.name;
    if (node.index?.length === 1) index = node.index[0];
  } else if (node?.k === 'dot' && node.right?.k === 'id') {
    player = node.left;
    name = node.right.name;
    if (node.right.index?.length === 1) index = node.right.index[0];
  } else return null;

  // A team variable: Set Global Variable At Index(score, its team's place, ...) (TeamVariables.cs).
  if (player ? teamVariableOn(player, name, context) : isTeamVariable(name, context)) {
    return { scope: 'Global', name, index: null, teamIndex: teamIndexWords(player, context), extraIndex: index, team: true };
  }
  if (player) return { scope: 'Player', player, name, index };
  if (context.locals?.has(name)) return { scope: null, name, index };
  if (wholeName(context.symbols.globals, name, context)) return { scope: 'Global', name, index };
  if (context.symbols.players.has(name)) return { scope: 'Player', player: null, name, index };
  return { scope: null, name, index };
}

/** Set Global Variable(score, 5), Modify Player Variable(Event Player, score, Add, 1)... `change` is the assignment as
 * code writes it ({ op: '+=', value }), for a packed variable's hover. */
function setWords(verb, target, extra, context, change = null) {
  const described = variableTarget(target, context);
  if (!described || !described.scope) {
    return span('', span('w-fn', verb === 'Set' ? 'Set Variable' : 'Modify Variable'), '(', expressionWords(target, context), ', ', extra, ')');
  }
  const parts = [];
  if (described.scope === 'Player') parts.push(described.player ? expressionWords(described.player, context) : span('w-default', 'Event Player'), ', ');
  parts.push(span('w-var', described.name), ', ');
  if (described.index) parts.push(expressionWords(described.index, context), ', ');
  // A team variable's place, and an index into its value (Team.Team1.kills[0]) as code writes it.
  if (described.teamIndex) parts.push(described.teamIndex, ', ');
  if (described.extraIndex) parts.push(span('w-code', '[…]'), ', ');
  const words = span('', span('w-fn', `${verb} ${described.scope} Variable${described.index || described.teamIndex ? ' At Index' : ''}`), '(', parts, extra, ')');
  if (described.team) words.title = teamTitle(described.name);
  // A packed variable (Packing.cs): its hover says how the workshop sets it, and what that costs.
  const packed = described.index || described.team || !change ? null
    : described.scope === 'Global' ? lookup(context.symbols.packedGlobals, described.name, context)
    : described.player ? packedOn(described.player, described.name, context) : context.symbols.packedPlayers?.get(described.name);
  if (packed) words.title = packedSetTitle(described.name, packed, change.op, change.value);
  return words;
}

// ~ Team variables (TeamVariables.cs) ~
// "teamvar Number score;" is one global variable with a value for each team, Team 1's at 0 and Team 2's at 1. Rows read
// as the workshop runs them: Global.score[0], Modify Global Variable At Index(score, Team Of(Event Player) == Team 2, Add, 1).

/** Whether a name alone is a team variable here (not a local of the same name). */
function isTeamVariable(name, context) {
  return !context.locals?.has(name) && !!context.symbols.teams?.has(name);
}

/** Whether value.name is a team variable: the name is one, and the value isn't an object with a member of that name. */
function teamVariableOn(value, name, context) {
  if (!context.symbols.teams?.has(name)) return false;
  const type = value?.k === 'this' ? context.thisClass ?? null : typeOf(value, context);
  return !(type && type !== 'Team' && context.symbols.classMembers?.get(type)?.has(name));
}

/** Team.Team1 or Team.Team2: 'Team1' or 'Team2'. Else null. */
function writtenTeam(node, context) {
  node = node && unqualify(node, context);
  return node?.k === 'dot' && node.left?.k === 'id' && node.left.name === 'Team' && node.right?.k === 'id' && !node.right.index
    && (node.right.name === 'Team1' || node.right.name === 'Team2') ? node.right.name : null;
}

/** A team's place: 0 for Team.Team1, 1 for Team.Team2, else "team == Team 2" (true is 1). Without a team, the event
 * player's. */
function teamIndexWords(team, context) {
  const written = writtenTeam(team, context);
  if (written) return span('w-value', written === 'Team1' ? '0' : '1');
  const teamWords = team ? expressionWords(team, context) : span('', span('w-fn', 'Team Of'), '(', span('w-default', 'Event Player'), ')');
  return span('', teamWords, span('w-op', ' == '), span('w-enum', 'Team 2'));
}

function teamTitle(name) {
  return `${name} is a team variable: one global variable, with Team 1's value at 0 and Team 2's at 1 (another team, as in a mode without teams, reads Team 1's)`;
}

/** A team's value of a team variable: Global.score[0]. */
function teamVariableWords(name, team, index, context) {
  const words = span('', span('w-scope', 'Global.'), span('w-var', name), '[', teamIndexWords(team, context), ']',
    (index || []).map(part => ['[', expressionWords(part, context), ']']));
  words.title = teamTitle(name);
  return words;
}

// ~ Packed variables (Packing.cs) ~
// "@Packed(0, 15) globalvar Number level;" keeps level in a few bits of a workshop variable shared with other packed
// variables. Rows keep its name, and their hover says how the workshop reads or sets it and the elements that costs
// (from the last compile: symbols.packedGlobals by whole name, symbols.packedPlayers by name).

/** The packed player variable value.name is, or null: the name is one, and the value isn't an object with a member of
 * that name. */
function packedOn(value, name, context) {
  const info = context.symbols.packedPlayers?.get(name);
  if (!info) return null;
  const type = value?.k === 'this' ? context.thisClass ?? null : typeOf(value, context);
  return type && type !== 'Player' && context.symbols.classMembers?.get(type)?.has(name) ? null : info;
}

/** "bits 1 to 4 of the global variable packed". */
export function packedPlaceWords(info) {
  const bits = info.bits === 1 ? `bit ${info.offset}` : `bits ${info.offset} to ${info.offset + info.bits - 1}`;
  return `${bits} of the ${info.storage.kind} variable ${info.storage.name}`;
}

function moreElements(count) {
  return count === 0 ? 'no more elements' : `${count} element${count === 1 ? '' : 's'} more`;
}

/** A read's hover: where its bits are, and the read the workshop runs. */
export function packedReadTitle(name, info) {
  const short = name.slice(name.lastIndexOf('.') + 1);
  return `${short} is packed: ${packedPlaceWords(info)}. The workshop reads it as ${info.read}: ${moreElements(info.costs.read)} than a variable of its own`;
}

/** An assignment's hover: how the workshop sets it, and what that costs. A number written out added or taken away is one
 * number in its place, costing nothing more. */
function packedSetTitle(name, info, op, value) {
  const short = name.slice(name.lastIndexOf('.') + 1);
  const start = `${short} is packed (${packedPlaceWords(info)})`;
  if (op === '/=') return `${start}, so it holds whole numbers: /= could make a fraction, and is an error. Round the value down and set it with =`;
  if (op === '=') {
    return info.alone ? `${start}: nothing else is packed beside it, so = sets ${info.storage.name}, ${moreElements(info.costs.set)} than a variable of its own`
      : `${start}: = adds the change to ${info.storage.name} in its place, in one Modify that leaves the variables beside it as they are: ${moreElements(info.costs.set)} than a variable of its own`;
  }
  if (op === '+=' || op === '-=') {
    const writtenOut = value?.k === 'number';
    return `${start}: ${op} ${op === '+=' ? 'adds' : 'takes away'} the value in its place${writtenOut ? ', one number written out' : ''}: ${moreElements(writtenOut ? 0 : info.costs.add)} than a variable of its own`;
  }
  return `${start}: ${op} works out the new value from its bits and sets it: ${moreElements(info.costs.read + info.costs.set)} than a variable of its own`;
}

/**
 * The property an assignment's target names, when it is one: { info, object } (object is the expression before the
 * dot, or null for "Health" alone in its class, or a property at the top of a file). Null for a variable.
 */
export function propertyTarget(target, context) {
  const symbols = context.symbols;
  if (target?.k === 'id' && !target.index) {
    if (context.locals?.has(target.name)) return null;
    const own = context.thisClass ? symbols.classProperties?.get(context.thisClass)?.get(target.name) : null;
    const info = own ?? symbols.topProperties?.get(target.name);
    return info ? { info, object: null } : null;
  }
  if (target?.k === 'dot' && target.right?.k === 'id' && !target.right.index) {
    // An object of a class ("zombie.Health", "this.Health"), or the class itself for a static one ("Wave.Count").
    const left = target.left;
    const leftType = left?.k === 'this' ? context.thisClass ?? null
      : typeOf(left, context) ?? (left?.k === 'id' && !left.index && symbols.classProperties?.has(left.name) ? left.name : null);
    const info = leftType ? symbols.classProperties?.get(leftType)?.get(target.right.name) : null;
    return info ? { info, object: left } : null;
  }
  return null;
}

/** A property assignment as the help panel shows workshop elements: { name, doc, params }. */
function propertyHelp(property, verb) {
  const { name, doc } = property.info;
  return {
    name: `${verb} ${name}`,
    doc: (doc ? doc + ' ' : '') + `Runs the set of the property ${name}, with the new value as value`
      + (verb === 'Modify' ? `: ${name} worked out with the operation and the value.` : '.'),
    params: [
      ...(property.object ? [{ name: 'Object', doc: `What ${name} belongs to.` }] : []),
      ...(verb === 'Modify' ? [{ name: 'Operation', doc: `How the value changes ${name}.` }] : []),
      { name: 'Value', doc: verb === 'Modify' ? `The value the operation uses with ${name}.` : `The new value of ${name}.` },
    ],
  };
}

/** "Set Health(Global.zombie, 50)": a property's set, as a workshop action whose first value is the object. */
function propertyWords(property, verb, rest, context) {
  const parts = [property.object ? [expressionWords(property.object, context), ', '] : null, rest];
  return span('', span('w-fn', `${verb} ${property.info.name}`), '(', parts, ')');
}

/** The text between a for loop's parentheses. */
function forHeaderRange(statement) {
  const first = statement.init?.r, last = statement.iter?.r ?? statement.cond?.r;
  return first && last ? [first[0], first[1], last[2], last[3]] : null;
}

/**
 * OSTW's workshop-style loop, "for (i = 0; 10; 1)", reads like the workshop's For Global Variable(i, 0, 10, 1).
 * A C-style loop ("for (define i = 0; i < 10; i++)") is shown as written.
 */
function forWords(statement, context) {
  const { init, cond, iter } = statement;
  if (iter?.k === 'expr' && (init?.k === 'assign' && init.op === '=' || init?.k === 'define')) {
    const target = init.k === 'assign' ? variableTarget(init.target, context) : { scope: null, name: init.name };
    const parts = [];
    if (target?.scope === 'Player') parts.push(target.player ? expressionWords(target.player, context) : span('w-default', 'Event Player'), ', ');
    parts.push(span('w-var', target?.name ?? '?'), ', ',
      init.value ? expressionWords(init.value, context) : span('w-missing', '?'), ', ',
      cond ? expressionWords(cond, context) : span('w-missing', '?'), ', ',
      expressionWords(iter.e, context));
    return span('', span('w-fn', target?.scope ? `For ${target.scope} Variable` : 'For Variable'), '(', parts, ')');
  }
  const header = [init, cond, iter].map(part => part ? context.index.slice(part.r) : '').join('; ');
  return span('', span('w-fn', 'For'), '(', span('w-code', header), ')');
}

/** Every target of a tuple taken apart, those in its inner parentheses too. */
function patternTargets(targets) {
  return (targets || []).flatMap(target => target?.k === 'nested' ? patternTargets(target.targets) : target ? [target] : []);
}

/** Where a tuple's values go, in words: "health, at", "Global.a, (Global.b, _)". A new variable among ones that exist
 * says "(new)" after it. */
function patternWords(targets, context, markNew, parentheses) {
  const parts = (targets || []).map(target => {
    switch (target?.k) {
      case 'new': return markNew ? span('', span('w-var', target.name), span('w-default', ' (new)')) : span('w-var', target.name);
      case 'set': return expressionWords(target.e, context);
      case 'skip': return span('w-default', '_');
      case 'nested': return patternWords(target.targets, context, markNew, true);
      default: return span('w-missing', '?');
    }
  });
  return parentheses ? span('', '(', join(parts), ')') : span('', join(parts));
}

/** Words for one statement that is a single action (not a block). */
export function statementWords(statement, context) {
  switch (statement.k) {
    case 'expr': return expressionWords(statement.e, context);
    case 'assign': {
      // A property runs its set: Set Health(Global.zombie, 50), Modify Health(Global.zombie, Subtract, 30).
      const property = propertyTarget(statement.target, context);
      if (property && (statement.op === '=' || MODIFY_OPERATIONS[statement.op])) {
        return propertyWords(property, statement.op === '=' ? 'Set' : 'Modify',
          [statement.op === '=' ? null : [span('w-enum', MODIFY_OPERATIONS[statement.op]), ', '], expressionWords(statement.value, context)], context);
      }
      const change = { op: statement.op, value: statement.value };
      if (statement.op === '=') return setWords('Set', statement.target, expressionWords(statement.value, context), context, change);
      const operation = MODIFY_OPERATIONS[statement.op];
      // spot += step on a struct with an operator + runs that operator: its hover says so, as on spot + step.
      const modifyTitle = operation && structOperatorTitle({ k: 'binary', op: statement.op.slice(0, -1), left: statement.target, right: statement.value }, context);
      if (operation) return setWords('Modify', statement.target, [h('span', { class: 'w-enum', title: modifyTitle }, operation), ', ', expressionWords(statement.value, context)], context, change);
      return span('', expressionWords(statement.target, context), span('w-op', ' ' + statement.op + ' '), expressionWords(statement.value, context));
    }
    case 'increment': {
      const property = propertyTarget(statement.target, context);
      const change = [span('w-enum', statement.dec ? 'Subtract' : 'Add'), ', ', span('w-value', '1')];
      return property ? propertyWords(property, 'Modify', change, context)
        : setWords('Modify', statement.target, change, context, { op: statement.dec ? '-=' : '+=', value: { k: 'number', value: 1 } });
    }
    // A tuple taken apart: "Define health, at = Find()" makes new variables, "Set Global.a, Global.b = (Global.b,
    // Global.a)" sets ones that exist; with both, the new ones say so.
    case 'destructure': {
      const all = patternTargets(statement.targets);
      const making = all.length > 0 && all.every(target => target.k === 'new' || target.k === 'skip');
      return span('', span('w-fn', making ? 'Define' : 'Set'), ' ', patternWords(statement.targets, context, !making, false),
        span('w-op', ` ${statement.op || '='} `), statement.value ? expressionWords(statement.value, context) : span('w-missing', '?'));
    }
    case 'define': {
      // A collection says what it holds, and a timer what it is: "Define waiting (Queue of Player)", "(Cooldown)".
      const collection = parseCollectionType(statement.type, context.symbols.notCollections);
      return span('', span('w-fn', 'Define'), ' ', span('w-var', statement.name || '?'),
        collection ? span('w-type', ` (${friendlyType(statement.type, context.symbols.notCollections)})`) : null,
        statement.value ? [span('w-op', ' = '), expressionWords(statement.value, context)] : null);
    }
    case 'return': return span('', span('w-fn', 'Return'), statement.value ? [' ', expressionWords(statement.value, context)] : null);
    case 'break': return span('w-fn', 'Break');
    case 'continue': return span('w-fn', 'Continue');
    case 'delete': return span('', span('w-fn', 'Delete'), '(', expressionWords(statement.value, context), ')');
    case 'missing': return span('w-missing', 'missing action');
    default: return code(context, statement);
  }
}

/**
 * Flattens a block into the rows the in-game editor would show: nested actions are indented, and blocks
 * get If / Else If / Else / End rows. Each row keeps its statement so it can be edited, moved or deleted.
 */
export function actionRows(block, context) {
  const rows = [];
  const add = (statement, depth, parentBody) => {
    if (!statement) return;
    switch (statement.k) {
      case 'block':
        for (const child of statement.body || []) add(child, depth, statement.body);
        return;
      case 'if':
        rows.push({ statement, depth, parentBody, words: span('', span('w-fn', 'If'), '(', expressionWords(statement.cond, context), ')'), editRange: statement.cond?.r });
        add(statement.then, depth + 1);
        for (const elseIf of statement.elseIfs || []) {
          rows.push({ depth, structure: true, words: span('', span('w-fn', 'Else If'), '(', expressionWords(elseIf.cond, context), ')'), editRange: elseIf.cond?.r, range: elseIf.r });
          add(elseIf.then, depth + 1);
        }
        if (statement.else) {
          rows.push({ depth, structure: true, words: span('w-fn', 'Else'), range: statement.else.r });
          add(statement.else.then, depth + 1);
        }
        rows.push({ depth, structure: true, end: true, words: span('w-fn', 'End') });
        return;
      case 'while':
        rows.push({ statement, depth, parentBody, words: span('', span('w-fn', 'While'), '(', expressionWords(statement.cond, context), ')', paceWords(statement.pace, context)), editRange: statement.cond?.r });
        add(statement.body, depth + 1);
        rows.push({ depth, structure: true, end: true, words: span('w-fn', 'End') });
        return;
      case 'for': {
        rows.push({ statement, depth, parentBody, words: span('', forWords(statement, context), paceWords(statement.pace, context)), editRange: forHeaderRange(statement) });
        add(statement.body, depth + 1);
        rows.push({ depth, structure: true, end: true, words: span('w-fn', 'End') });
        return;
      }
      case 'foreach': {
        // Each value taken apart: For Each((id, at) in Global.pairs).
        const each = statement.targets ? patternWords(statement.targets, context, false, true) : span('w-var', statement.name || '?');
        rows.push({ statement, depth, parentBody, words: span('', span('w-fn', 'For Each'), '(', each, span('w-op', ' in '), expressionWords(statement.of, context), ')', paceWords(statement.pace, context)), editRange: statement.of?.r });
        add(statement.body, depth + 1);
        rows.push({ depth, structure: true, end: true, words: span('w-fn', 'End') });
        return;
      }
      case 'switch': {
        rows.push({ statement, depth, parentBody, words: span('', span('w-fn', 'Switch'), '(', expressionWords(statement.value, context), ')'), editRange: statement.value?.r });
        // Over an enum with values, cases name members and their values: Case(Circle(radius) when radius > 5).
        const cases = (statement.body || []).filter(child => child?.k === 'case' && !child.isDefault);
        const patternEnum = switchPatternEnum(statement.value, cases.map(child => child.value), context);
        for (const child of statement.body || []) {
          if (child?.k === 'case') {
            // Editing a case edits its pattern and its 'when'.
            const editRange = child.guard?.r && child.value?.r ? [child.value.r[0], child.value.r[1], child.guard.r[2], child.guard.r[3]] : child.value?.r;
            rows.push({ depth: depth + 1, structure: true, range: child.r, editRange, helpNode: { k: 'caseHelp', node: child, of: statement },
              words: child.isDefault ? span('w-fn', 'Default') : span('', span('w-fn', 'Case'), '(', switchPatternWords(child.value, patternEnum, context),
                child.guard ? [span('w-op', ' when '), expressionWords(child.guard, context)] : null, ')') });
          } else add(child, depth + 2, statement.body);
        }
        rows.push({ depth, structure: true, end: true, words: span('w-fn', 'End') });
        return;
      }
      default:
        rows.push({ statement, depth, parentBody, words: statementWords(statement, context), editRange: statement.r });
    }
  };
  add(block, 0, null);
  return rows;
}

// ~ Checks: assert (Tests.cs, Asserts.cs) ~
// assert(condition, message) checks a value. In a test, the test fails there, with an error on the row, when it isn't
// true. In the game's code, builds with DEBUG check it: a false one is told in the Inspector log and to every player, and
// builds without DEBUG leave it out. The editor words it "Check": Check Double(4) == 8 · "Doubles".

const ASSERT_PARAMS = [
  { name: 'Condition', doc: 'What should be true here. A comparison (==, !=, <, <=, >, >=) tells the values of its sides when it fails.' },
  { name: 'Message', doc: 'What it checks, said when it fails. Can be left out.' },
];

/** Help for a test's check (assert), in the shape of a workshop element's. */
export const ASSERT_HELP = {
  name: 'Check (assert)',
  doc: 'Fails the test here when the value isn\'t true: the error goes on this row, with the values of a comparison\'s sides, and the test stops. '
    + 'Tests run in the fork\'s emulator when the project compiles, and are never part of the workshop code.',
  params: ASSERT_PARAMS,
};

/** Help for a check (assert) in the game's code (Asserts.cs). */
export const GAME_ASSERT_HELP = {
  name: 'Check (assert)',
  doc: 'Checks that the value is true here, in builds with the symbol DEBUG (ticked under Build): when it isn\'t, it says so in the Inspector log and to every player, '
    + 'with the values of a comparison\'s sides and the line, and the game goes on. Builds without DEBUG leave it out, condition and all: it costs nothing there. '
    + 'Tests check it too: when it isn\'t true, the test that ran it fails.',
  params: ASSERT_PARAMS,
};

/** Whether a node is assert(...): always on a test's page; elsewhere, unless the project has an assert of its own, which
 * is then the one the name calls. */
export function isAssert(node, context) {
  return node?.k === 'call' && node.target?.k === 'id' && node.target.name === 'assert' && (!!context?.test || !context?.ownAssert);
}

/** The help for a check, a test's or the game's. */
export function assertHelp(context) {
  return context?.test ? ASSERT_HELP : GAME_ASSERT_HELP;
}

/** Check Double(4) == 8 · "Doubles": the condition as a rule's condition reads, then the message, if given. */
function assertWords(args, context) {
  const condition = args.find(argument => argument.name === 'condition') ?? args.find(argument => !argument.name);
  const message = args.find(argument => argument.name === 'message') ?? args.filter(argument => !argument.name)[1];
  return span('', h('span', { class: 'w-fn', title: assertHelp(context).doc }, 'Check'), ' ',
    condition?.v ? conditionWords(condition.v, context) : span('w-missing', '?'),
    message?.v ? [span('w-op', '  ·  '), expressionWords(message.v, context)] : null);
}

/** Help for Decompressed(), in the shape of a workshop element's (Compression.cs). */
export const DECOMPRESSED_HELP = {
  name: 'Decompressed',
  doc: 'True once every @Compressed array is decompressed. The rule "Decompress @Compressed arrays" decompresses them at the start of the game, '
    + 'one string of text a tick; until then they are empty or part-filled, so rules that run at the start wait for it. True when nothing is compressed.',
  params: [],
};

// ~ Switch help ~

/** "a", "a and b", "a, b and c". */
function andList(names) {
  return names.length < 2 ? names.join('') : `${names.slice(0, -1).join(', ')} and ${names.at(-1)}`;
}

/** A member pattern among patterns, for help: { words: "Circle(radius)", what: "a Shape.Circle", names: " and names its
 * value radius" }; the first that gives a name, else the first. Null when none is a member pattern. */
function patternExample(patterns, patternEnum, context) {
  const found = patterns.map(pattern => memberPatternOf(pattern, patternEnum, context)).filter(Boolean);
  const pattern = found.find(each => each.args.some(argument => patternPlace(argument).name)) ?? found[0];
  if (!pattern) return null;
  const places = pattern.args.map(patternPlace);
  const words = `${pattern.written ? pattern.written + '.' : ''}${pattern.member}${places.length ? `(${places.map(place => place.name ?? (place.any ? 'any' : '…')).join(', ')})` : ''}`;
  const holds = patternEnum.holds.get(pattern.member) || [];
  const named = places.map((place, i) => place.name ? { name: place.name, i } : null).filter(Boolean);
  const names = !named.length ? ''
    : named.length === holds.length ? ` and names its ${holds.length === 1 ? 'value' : 'values'} ${andList(named.map(each => each.name))}`
    : ` and names its ${andList(named.map(each => `${ORDINALS[each.i] ?? `${each.i + 1}th`} value ${each.name}`))}`;
  const what = article(`${patternEnum.short}.${pattern.member}`) + (places.some(place => place.value) ? ' with the values given' : '');
  return { words, what, names, places };
}

/** Help for a switch expression (SwitchExpressions.cs, SwitchPatterns.cs): { name, doc }. */
export function switchHelp(node, context) {
  const arms = node.arms || [];
  const patterns = arms.flatMap(arm => arm.patterns || []);
  const example = patternExample(patterns, switchPatternEnum(node.value, patterns, context), context);
  const parts = ['Gives the value of the first arm that matches the value: an arm gives values to compare with (or between them), and otherwise matches any value.'];
  if (example) parts.push(`${example.words} matches ${example.what}${example.names}${example.names ? ', for the arm\'s when and value' : ''}. any skips a place; a value in one must be equal.`);
  if (arms.some(arm => arm.guard)) parts.push('when adds a condition the arm needs too, so it handles only some of what it names: the switch still needs an arm for the rest, or otherwise.');
  parts.push('Every arm is worked out, whichever is chosen, so none can run actions: for actions, use a switch statement.');
  return { name: 'Switch', doc: parts.join(' ') };
}

/** Help for a switch statement's row. */
function switchStatementHelp(node, context) {
  const cases = (node.body || []).filter(child => child?.k === 'case' && !child.isDefault);
  const patternEnum = switchPatternEnum(node.value, cases.map(each => each.value), context);
  const tests = cases.some(child => child.guard) || cases.some(child => memberPatternOf(child.value, patternEnum, context));
  return { name: 'Switch', doc: 'Runs the actions of the first case that matches the value, or of Default when none does, until a break.'
    + (tests ? ' Its cases name members or have when, so the workshop finds the case by testing each in turn, in one action at the start: Index Of Array Value(Array(each case\'s test), True).'
      : ' The workshop finds the case by the value, in one action at the start: Index Of Array Value(Array(each case\'s value), the value).') };
}

/** Help for a case's row: what it matches, its names, its when. */
function caseHelp(caseNode, switchNode, context) {
  if (caseNode.isDefault) return { name: 'Default', doc: 'Runs the actions below it when no case matches the value, until a break.' };
  const cases = (switchNode.body || []).filter(child => child?.k === 'case' && !child.isDefault).map(child => child.value);
  const example = patternExample([caseNode.value], switchPatternEnum(switchNode.value, cases, context), context);
  const parts = ['Runs the actions below it when the value matches, until a break: without one they run on into the next case.'];
  if (example) {
    parts.push(`${example.words} matches ${example.what}${example.names}${example.names ? ', for its when and its actions. When the switch is over a variable, setting a name sets the variable\'s value' : ''}.`);
    if (example.places.some(place => !place.name)) parts.push('any skips a place; a value in one must be equal.');
  }
  if (caseNode.guard) parts.push('when adds a condition it needs too. Every case\'s test is worked out at the start of the switch, so a when can\'t run actions.');
  return { name: 'Case', doc: parts.join(' ') };
}

/**
 * The workshop element a row mainly uses, for the help panel. A collection's member gives its help in the same
 * shape ({ name, doc, params }) when `context` (the row's, for its local variables) is given.
 */
export function mainElement(node, vocabulary, context = null) {
  // A switch statement's row, or one of its cases' (SwitchPatterns.cs).
  if (node?.k === 'caseHelp') return caseHelp(node.node, node.of, context);
  if (node?.k === 'switch') return switchStatementHelp(node, context);
  let expression = node;
  if (node?.k === 'expr') expression = node.e;
  if (context) {
    // Assigning a property runs its set.
    const property = (node?.k === 'assign' || node?.k === 'increment') ? propertyTarget(node.target, context) : null;
    if (property) return propertyHelp(property, node.k === 'assign' && node.op === '=' ? 'Set' : 'Modify');
    // A query or an array function set to a variable ("hurt = Drone.Where(…)") or looped over ("foreach (… in
    // Drone.All)"): the row's words are mostly its.
    const inner = node?.k === 'assign' ? node.value : node?.k === 'foreach' ? node.of : null;
    if (inner) {
      const query = queryUse(inner, context);
      if (query) return queryHelp(query);
      const arrayFunction = arrayFunctionUse(inner, context);
      if (arrayFunction) return arrayFunctionHelp(arrayFunction, vocabulary);
      if (inner.k === 'switchExpr') return switchHelp(inner, context);
    }
    let value = expression;
    if (value?.k === 'binary' && COMPARISONS.has(value.op)) value = value.left;
    value = unqualify(value, context);
    if (value?.k === 'switchExpr') return switchHelp(value, context);
    const use = collectionUse(value, context);
    if (use) return helpEntry(use.operation, use.collection);
    if (isAssert(value, context)) return assertHelp(context);
    const sequence = sequenceUse(value, context);
    if (sequence) return sequenceHelp(sequence);
    const queue = workQueueUse(value, context);
    if (queue) return workQueueHelp(queue);
    const saveCode = saveCodeUse(value, context);
    if (saveCode) return saveCodeHelp(saveCode);
    const query = queryUse(value, context);
    if (query) return queryHelp(query);
    const arrayFunction = arrayFunctionUse(value, context);
    if (arrayFunction) return arrayFunctionHelp(arrayFunction, vocabulary);
    const machine = machineUse(value, context) ?? innerMachineUse(value, context);
    if (machine?.member) return machineHelp(machine);
    const extension = extensionUse(value, context)?.info
      ?? (value?.k === 'call' && value.target?.k === 'id' ? plainExtension(value.target.name, value.args || [], context) : null);
    if (extension) return extensionHelp(extension);
  }
  else if (node?.k === 'assign') return vocabulary.element(node.op === '=' ? 'SetGlobalVariable' : 'ModifyGlobalVariable')
    ?? vocabulary.actions.find(action => action.name === (node.op === '=' ? 'Set Global Variable' : 'Modify Global Variable'));
  if (expression?.k === 'binary' && COMPARISONS.has(expression.op)) expression = expression.left;
  const fired = context ? firedEvent(expression, context) : null;
  if (fired) return eventHelp(fired);
  if (expression?.k === 'call' && expression.target?.k === 'id') {
    if (expression.target.name === 'Decompressed' && !expression.args?.length && !vocabulary.element('Decompressed')) return DECOMPRESSED_HELP;
    return vocabulary.element(expression.target.name);
  }
  return null;
}

export { h };
