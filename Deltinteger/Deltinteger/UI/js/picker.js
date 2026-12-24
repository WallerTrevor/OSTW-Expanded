// The searchable list used by "+ Add action" and "+ Add condition", like the in-game editor's action and value
// lists. Picking an entry gives back the OSTW code to insert.

import { h, clear } from './dom.js';
import { kindNote } from './kinds.js';

const picker = () => document.getElementById('picker');

/** Code for a parameter with no default: something that compiles and is easy to spot and change. */
export function placeholder(parameter, vocabulary) {
  const choices = vocabulary.enums.get(parameter.type)?.members;
  if (choices?.length) return `${parameter.type}.${choices[0].code}`;
  const type = (parameter.type || '').toLowerCase();
  if (type.includes('number')) return '0';
  if (type.includes('boolean')) return 'true';
  if (type.includes('string')) return '"Text"';
  if (type.includes('vector')) return 'Vector(0, 0, 0)';
  return 'null';
}

/** A parameter's default written as OSTW code, the way the in-game editor fills in a new action. */
function defaultCode(parameter, vocabulary) {
  const value = parameter.def;
  if (!parameter.hasDefault || value === null || value === undefined) return placeholder(parameter, vocabulary);
  if (typeof value === 'number') return String(value);
  if (typeof value === 'boolean') return String(value);
  if (value === '@') return '"Text"';
  // A color's default is the workshop's Color(White).
  if (value === 'Color' && (parameter.type || '').toLowerCase().includes('color')) return 'Color.White';
  const member = vocabulary.enums.get(parameter.type)?.members.find(candidate => candidate.name === value);
  if (member) return `${parameter.type}.${member.code}`;
  const element = vocabulary.valueNamed(value);
  if (element) return `${element.code}()`;
  return placeholder(parameter, vocabulary);
}

/**
 * OSTW code for calling an element. Parameters after the last one that must be given are left out (the compiler
 * fills in their defaults); the ones before it are written out with their defaults. parameterCode gives other code for a
 * parameter, or null for its default: one it changes is written out too.
 */
export function callCode(element, vocabulary, parameterCode = null) {
  const parameters = element.params || [];
  let lastWritten = -1;
  parameters.forEach((parameter, i) => {
    if ((!parameter.hasDefault && !parameter.variableReference) || parameterCode?.(parameter) != null) lastWritten = i;
  });
  const args = parameters.slice(0, lastWritten + 1).map(parameter => parameterCode?.(parameter) ?? defaultCode(parameter, vocabulary));
  return `${element.code}(${args.join(', ')})`;
}

/** Values the workshop only allows in some events, as the compiler reports them. */
const RESTRICTED = {
  'Attacker': 'Only works in rules whose event is about damage, final blows, deaths or eliminations.',
  'Healer': 'Only works in rules whose event is about healing.',
  'Ability': 'Only works in rules whose event is about damage.',
  'Event Player': 'Only works in rules that run for each player.',
};

function controlEntries(mode) {
  if (mode !== 'action') return [];
  return [
    { control: true, name: 'If', doc: 'Runs the actions inside only when the condition is true. Ends with End.', code: 'if (true)\n{\n}' },
    { control: true, name: 'While', doc: 'Repeats the actions inside while the condition is true.', code: 'while (true)\n{\n    Wait(0.25);\n}' },
    { control: true, name: 'Set Variable', doc: 'Stores a value in a variable. Change "variableName" to one of your variables.', code: 'variableName = 0', editAfter: true },
    { control: true, name: 'Define Local Variable', doc: 'Creates a variable that only exists inside this rule (OSTW).', code: 'define localName = 0', editAfter: true },
  ];
}

/**
 * Opens the picker. mode is "action" or "condition". onPick receives { code, editAfter, element }. `groups` are more
 * entries to offer before the workshop's own, as [{ title, entries }]: each entry { name, doc, code, editAfter }.
 * `only` limits the workshop's own to those workshop names (a show's create actions), with no control entries, listed
 * under `listTitle`; `title` is the dialog's. `parameterCode` gives other code for a parameter (callCode).
 */
export function openPicker({ mode, vocabulary, onPick, groups = [], only = null, title = null, listTitle = null, parameterCode = null }) {
  const dialog = picker();
  const search = document.getElementById('picker-search');
  const list = document.getElementById('picker-list');
  const doc = document.getElementById('picker-doc');
  document.getElementById('picker-title').textContent = title ?? (mode === 'condition' ? 'Add condition' : 'Add action');

  const elements = (mode === 'condition' ? vocabulary.values : vocabulary.actions)
    .filter(element => !element.hidden && (!only || only.includes(element.name)))
    .sort((a, b) => a.name.localeCompare(b.name));
  const control = only ? [] : controlEntries(mode);
  let shown = [];
  let selected = 0;

  const entryCode = entry => {
    if (entry.control || entry.custom) return entry.code;
    const call = callCode(entry, vocabulary, parameterCode);
    if (mode !== 'condition') return call;
    return entry.type === 'boolean' ? call : `${call} == 0`;
  };

  const describe = entry => {
    clear(doc);
    if (!entry) return;
    const limit = RESTRICTED[entry.restricted];
    // append() would write a null as the text "null".
    doc.append(h('div', { class: 'help-name' }, entry.name), h('p', { class: 'help-doc' }, entry.doc || ''));
    if (limit) doc.append(h('p', { class: 'help-doc limit' }, limit));
    // The kinds it takes and gives: Teleport's Position takes a Position (kinds.js).
    const kinds = entry.control || entry.custom ? null : kindNote(entry);
    if (kinds) doc.append(h('p', { class: 'help-doc kinds' }, kinds));
  };

  const pick = entry => {
    dialog.close();
    onPick({ code: entryCode(entry), editAfter: entry.editAfter || false, element: entry.control || entry.custom ? null : entry });
  };
  const extra = groups.map(group => ({ ...group, entries: group.entries.map(entry => ({ ...entry, custom: true })) }));

  const render = () => {
    const query = search.value.trim().toLowerCase();
    const matches = entry => !query || entry.name.toLowerCase().includes(query) || (entry.code || '').toLowerCase().includes(query);
    const rank = entry => (entry.name.toLowerCase().startsWith(query) ? 0 : 1);
    const controlShown = control.filter(matches);
    const extraShown = extra.map(group => ({ title: group.title, entries: group.entries.filter(matches).sort((a, b) => rank(a) - rank(b)) }));
    const elementShown = elements.filter(matches).sort((a, b) => rank(a) - rank(b));
    shown = [...controlShown, ...extraShown.flatMap(group => group.entries), ...elementShown];
    selected = Math.min(selected, Math.max(0, shown.length - 1));
    clear(list);
    let position = 0;
    const addGroup = (title, entries) => {
      if (!entries.length) return;
      list.append(h('li', { class: 'group' }, title));
      for (const entry of entries) {
        const mine = position++;
        list.append(h('li', null, h('button', {
          type: 'button',
          class: mine === selected ? 'on' : '',
          onclick: () => pick(entry),
          onmouseenter: () => describe(entry),
          onfocus: () => describe(entry),
        }, entry.name, RESTRICTED[entry.restricted] ? h('span', { class: 'limit-tag' }, ' (some events)') : null)));
      }
    };
    addGroup('Control', controlShown);
    for (const group of extraShown) addGroup(group.title, group.entries);
    addGroup(listTitle ?? (mode === 'condition' ? 'Values' : 'Actions'), elementShown);
    if (!shown.length) list.append(h('li', { class: 'empty-note' }, 'Nothing matches.'));
    describe(shown[selected]);
    list.querySelector('button.on')?.scrollIntoView({ block: 'nearest' });
  };

  search.value = '';
  search.oninput = () => { selected = 0; render(); };
  search.onkeydown = event => {
    if (event.key === 'ArrowDown') { selected = Math.min(selected + 1, shown.length - 1); render(); event.preventDefault(); }
    else if (event.key === 'ArrowUp') { selected = Math.max(selected - 1, 0); render(); event.preventDefault(); }
    else if (event.key === 'Enter') { if (shown[selected]) pick(shown[selected]); event.preventDefault(); }
  };
  render();
  dialog.showModal();
  search.focus();
}
