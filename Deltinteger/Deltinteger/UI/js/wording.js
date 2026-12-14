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
    case 'switchExpr':
      return span('', span('w-fn', 'Switch'), '(', expressionWords(node.value, context),
        (node.arms || []).map(arm => [', ',
          arm.discard ? span('w-default', 'otherwise') : (arm.patterns || []).map((pattern, i) => [i ? span('w-op', ' or ') : null, expressionWords(pattern, context)]),
          span('w-op', ' → '), arm.result ? expressionWords(arm.result, context) : span('w-missing', '?')]), ')');
    // A changed copy: Global.stats with {Hp: 50}.
    case 'with':
      return span('', expressionWords(node.source, context), span('w-op', ' with '), '{',
        join((node.changes || []).map(change => span('', span('w-var', change.name ?? '?'), ': ', change.v ? expressionWords(change.v, context) : span('w-missing', '?')))), '}');
    case 'missing': return span('w-missing', 'missing');
    default: return code(context, node);
  }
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
    return span('', span('w-user', target.name), '(', join(args.map(argument => argumentWords(argument, context))), ')');
  }
  if (target?.k === 'dot') {
    return span('', dotWords(target, context), '(', join(args.map(argument => argumentWords(argument, context))), ')');
  }
  return span('', expressionWords(target, context), '(', join(args.map(argument => argumentWords(argument, context))), ')');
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
    for (const target of patternNews(statement.targets)) if (target.type && target.type !== 'define') types.set(target.name, target.type);
    for (const key of ['body', 'then', 'else', 'elseIfs', 'init', 'statements']) visit(statement[key]);
  };
  visit(body);
  return types;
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
      : lookup(symbols.globalTypes, node.name, context) ?? symbols.playerTypes?.get(node.name) ?? null;
    return withoutNull(indexedType(type, node.index));
  }
  if (node?.k === 'dot' && node.right?.k === 'id') {
    const leftType = node.left?.k === 'this' ? context.thisClass ?? null : typeOf(node.left, context);
    const fields = leftType ? symbols.classFields?.get(leftType) : null;
    if (fields) return withoutNull(indexedType(fields.get(node.right.name) ?? null, node.right.index));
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
  const local = context.locals?.has(node.name);
  // In a machine's state, its machine's states go by their names alone: GoTo(Chase).
  if (!local && !node.index && context.machine?.states.includes(node.name)) return span('w-enum', node.name);
  const scope = local ? null
    : wholeName(context.symbols.globals, node.name, context) ? 'Global.'
    : context.symbols.players.has(node.name) ? 'Event Player.' : null;
  const name = scope ? span('', span('w-scope', scope), span('w-var', node.name)) : span('w-var', node.name);
  if (!node.index) return name;
  return span('', name, node.index.map(index => ['[', expressionWords(index, context), ']']));
}

function dotWords(node, context) {
  // A sequence's Start, Stop or IsRunning: Start Burn(Event Player, 5).
  const sequence = sequenceUse(node, context);
  if (sequence) return sequenceWords(sequence, context);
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
  // Enumerator member: Button.PrimaryFire -> Primary Fire
  if (node.left?.k === 'id' && node.right?.k === 'id' && !node.left.index && !node.right.index) {
    const member = context.vocabulary.enumMember(node.left.name, node.right.name);
    if (member) return span('w-enum', member.name);
    // One of the project's own enums: BossPart.Cannon.
    if (lookup(context.symbols.enums, node.left.name, context)?.has(node.right.name)) {
      return span('w-enum', span('w-scope', node.left.name + '.'), node.right.name);
    }
  }
  // What follows the dot is a member of what is before it: EventPlayer().score is "Event Player.score", whose
  // score is not shown as a player variable of its own ("Event Player.Event Player.score").
  const right = node.right?.k === 'id'
    ? span('', span('w-var', node.right.name), (node.right.index || []).map(index => ['[', expressionWords(index, context), ']']))
    : expressionWords(node.right, context);
  return span('', expressionWords(node.left, context), '.', right);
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

  if (player) return { scope: 'Player', player, name, index };
  if (context.locals?.has(name)) return { scope: null, name, index };
  if (wholeName(context.symbols.globals, name, context)) return { scope: 'Global', name, index };
  if (context.symbols.players.has(name)) return { scope: 'Player', player: null, name, index };
  return { scope: null, name, index };
}

function setWords(verb, target, extra, context) {
  const described = variableTarget(target, context);
  if (!described || !described.scope) {
    return span('', span('w-fn', verb === 'Set' ? 'Set Variable' : 'Modify Variable'), '(', expressionWords(target, context), ', ', extra, ')');
  }
  const parts = [];
  if (described.scope === 'Player') parts.push(described.player ? expressionWords(described.player, context) : span('w-default', 'Event Player'), ', ');
  parts.push(span('w-var', described.name), ', ');
  if (described.index) parts.push(expressionWords(described.index, context), ', ');
  return span('', span('w-fn', `${verb} ${described.scope} Variable${described.index ? ' At Index' : ''}`), '(', parts, extra, ')');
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
      if (statement.op === '=') return setWords('Set', statement.target, expressionWords(statement.value, context), context);
      const operation = MODIFY_OPERATIONS[statement.op];
      // spot += step on a struct with an operator + runs that operator: its hover says so, as on spot + step.
      const modifyTitle = operation && structOperatorTitle({ k: 'binary', op: statement.op.slice(0, -1), left: statement.target, right: statement.value }, context);
      if (operation) return setWords('Modify', statement.target, [h('span', { class: 'w-enum', title: modifyTitle }, operation), ', ', expressionWords(statement.value, context)], context);
      return span('', expressionWords(statement.target, context), span('w-op', ' ' + statement.op + ' '), expressionWords(statement.value, context));
    }
    case 'increment': {
      const property = propertyTarget(statement.target, context);
      const change = [span('w-enum', statement.dec ? 'Subtract' : 'Add'), ', ', span('w-value', '1')];
      return property ? propertyWords(property, 'Modify', change, context) : setWords('Modify', statement.target, change, context);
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
        rows.push({ statement, depth, parentBody, words: span('', span('w-fn', 'While'), '(', expressionWords(statement.cond, context), ')'), editRange: statement.cond?.r });
        add(statement.body, depth + 1);
        rows.push({ depth, structure: true, end: true, words: span('w-fn', 'End') });
        return;
      case 'for': {
        rows.push({ statement, depth, parentBody, words: forWords(statement, context), editRange: forHeaderRange(statement) });
        add(statement.body, depth + 1);
        rows.push({ depth, structure: true, end: true, words: span('w-fn', 'End') });
        return;
      }
      case 'foreach': {
        // Each value taken apart: For Each((id, at) in Global.pairs).
        const each = statement.targets ? patternWords(statement.targets, context, false, true) : span('w-var', statement.name || '?');
        rows.push({ statement, depth, parentBody, words: span('', span('w-fn', 'For Each'), '(', each, span('w-op', ' in '), expressionWords(statement.of, context), ')'), editRange: statement.of?.r });
        add(statement.body, depth + 1);
        rows.push({ depth, structure: true, end: true, words: span('w-fn', 'End') });
        return;
      }
      case 'switch':
        rows.push({ statement, depth, parentBody, words: span('', span('w-fn', 'Switch'), '(', expressionWords(statement.value, context), ')'), editRange: statement.value?.r });
        for (const child of statement.body || []) {
          if (child?.k === 'case') {
            rows.push({ depth: depth + 1, structure: true, range: child.r, editRange: child.value?.r,
              words: child.isDefault ? span('w-fn', 'Default') : span('', span('w-fn', 'Case'), '(', expressionWords(child.value, context), ')') });
          } else add(child, depth + 2, statement.body);
        }
        rows.push({ depth, structure: true, end: true, words: span('w-fn', 'End') });
        return;
      default:
        rows.push({ statement, depth, parentBody, words: statementWords(statement, context), editRange: statement.r });
    }
  };
  add(block, 0, null);
  return rows;
}

/**
 * The workshop element a row mainly uses, for the help panel. A collection's member gives its help in the same
 * shape ({ name, doc, params }) when `context` (the row's, for its local variables) is given.
 */
export function mainElement(node, vocabulary, context = null) {
  let expression = node;
  if (node?.k === 'expr') expression = node.e;
  if (context) {
    // Assigning a property runs its set.
    const property = (node?.k === 'assign' || node?.k === 'increment') ? propertyTarget(node.target, context) : null;
    if (property) return propertyHelp(property, node.k === 'assign' && node.op === '=' ? 'Set' : 'Modify');
    let value = expression;
    if (value?.k === 'binary' && COMPARISONS.has(value.op)) value = value.left;
    value = unqualify(value, context);
    const use = collectionUse(value, context);
    if (use) return helpEntry(use.operation, use.collection);
    const sequence = sequenceUse(value, context);
    if (sequence) return sequenceHelp(sequence);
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
  if (expression?.k === 'call' && expression.target?.k === 'id') return vocabulary.element(expression.target.name);
  return null;
}

export { h };
