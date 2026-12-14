// The OSTW-Expanded editor. The files on disk stay the source of truth: the Basic view shows them the way
// Overwatch's workshop editor would, and every change it makes is a text edit the Code view shows too.

import { initToken, api } from './api.js';
import { inVsCode, request, onHostMessage } from './host.js';
import { TextIndex, contains, before } from './text.js';
import { h, clear, span } from './dom.js';
import { Vocabulary, actionRows, article, conditionWords, expressionWords, mainElement, localNames, localTypes, lookup, namespaceSeen, typeOf, writtenName } from './wording.js';
import * as edits from './edits.js';
import { openPicker, placeholder } from './picker.js';
import { COLLECTIONS, concreteType, friendlyType, libraryImport, operationsOf, parseCollectionType } from './collections.js';

const $ = id => document.getElementById(id);
const COMPILE_DELAY = 1200;
const CODE_PARSE_DELAY = 350;
const ELEMENT_LIMIT = 32768;

const state = {
  session: null,
  vocabulary: null,
  files: [],
  buffers: new Map(),
  current: null,
  entry: null,
  mode: 'basic',
  open: { list: 'rules', ordinal: 0 },
  highlighted: new Set(),
  activeRow: null,
  editing: null,
  afterParse: null,
  compact: false,
  search: '',
  compile: null,
  compiling: false,
  compileQueued: false,
  projectSymbols: new Map(),
  // Counts changes to projectSymbols, so symbols() knows when to look again.
  symbolsVersion: 0,
  // One history for every file, so a change that spans files (a rename) undoes in one step.
  // Each step: { label, changes: [{ path, before, after }] }.
  history: { undo: [], redo: [] },
  // Typing in the Code view since its last pause: { path, before }.
  codeEdit: null,
  // The last "find uses" answer, shown in the right panel: { title, links }.
  uses: null,
  // A position to select the row of on the next render (after clicking a problem or a use): [line, character].
  reveal: null,
  // What is being typed into a text box of the Basic view: { key, value, start, end }. The view is rebuilt on
  // every render (a compile finishing renders too), so the box is drawn again from this.
  draft: null,
};

// Automated tests open the page with ?test (in VS Code: the extension marks the page) to read the editor's state.
if (new URLSearchParams(location.search).has('test') || document.documentElement.dataset.test === '1') window.ostwEditor = state;

// ~ Startup ~

// js/errors.js shows uncaught errors; this shows a failed promise the same way.
window.addEventListener('unhandledrejection', event => showFatal(describeError(event.reason)));

/** An error's message and where it happened. Firefox leaves the message out of `stack`; Chrome starts with it. */
function describeError(error) {
  if (!error || typeof error !== 'object') return String(error);
  const head = String(error);
  const stack = error.stack || '';
  return stack.startsWith(head) ? stack : head + (stack ? '\n' + stack : '');
}

function showFatal(message) {
  const box = $('fatal');
  box.hidden = false;
  box.textContent = 'Something went wrong in the editor:\n' + message;
}

function toast(message, milliseconds = 4000) {
  const box = $('toast');
  box.textContent = message;
  box.hidden = false;
  clearTimeout(toast.timer);
  toast.timer = setTimeout(() => { box.hidden = true; }, milliseconds);
}

async function start() {
  if (!initToken()) {
    clear($('main')).append(h('div', { class: 'sealed' },
      h('strong', null, 'Open the editor from the compiler'),
      h('p', null, 'Run "Deltinteger --ui <your project folder>" and open the address it prints.')));
    return;
  }
  if (inVsCode) listenToVsCode();
  const [session, elements] = await Promise.all([api('session'), api('elements')]);
  state.session = session;
  state.vocabulary = new Vocabulary(elements);
  state.files = session.files;
  // Opened on a file (VS Code's UI button): compile a game mode that uses the file. A remembered entry is kept when
  // it is one of those.
  const modes = session.initialEntries ?? [];
  const remembered = await loadEntryChoice();
  state.entry = (remembered && (!modes.length || modes.includes(remembered)) ? remembered : null)
    ?? modes[0] ?? remembered ?? session.initialFile ?? guessEntry(session.files) ?? session.files[0]?.path ?? null;
  wireUp();
  const first = session.initialFile ?? state.entry ?? session.files[0]?.path;
  if (!first || !(await openFile(first))) render();
  scheduleCompile(0);
  collectProjectSymbols();
}

function guessEntry(files) {
  const candidates = files.filter(file => /(^|\/)(index|main)\.(ostw|del)$/i.test(file.rel));
  candidates.sort((a, b) => a.rel.split('/').length - b.rel.split('/').length);
  return candidates[0]?.path ?? null;
}

// The file to compile is remembered per project folder: by VS Code for its tab, by the browser otherwise.
function entryKey() { return 'ostw-ui-entry:' + state.session.root; }
async function loadEntryChoice() {
  let saved = null;
  try {
    saved = inVsCode ? await request('storage-get', { key: entryKey() }) : localStorage.getItem(entryKey());
  } catch { /* nothing remembered */ }
  return saved && state.files.some(file => file.path === saved) ? saved : null;
}
function saveEntryChoice(entry) {
  if (inVsCode) request('storage-set', { key: entryKey(), value: entry }).catch(() => {});
  else localStorage.setItem(entryKey(), entry);
}

// ~ Inside VS Code ~
// The extension sends what changes outside this page: a file edited in VS Code's text editor (or undone, or
// reverted there), a save, files added or removed, or the UI button clicked again on another file.

let started = null;

function listenToVsCode() {
  const after = handler => message => { (started ?? Promise.resolve()).then(() => handler(message)).catch(error => showFatal(describeError(error))); };
  onHostMessage('doc-changed', after(onDocChanged));
  onHostMessage('saved', after(({ path, text }) => {
    const buffer = state.buffers.get(path);
    if (!buffer) return;
    buffer.saved = text;
    renderTopbar();
  }));
  onHostMessage('open-file', after(async ({ path, entries }) => {
    if (entries?.length && !entries.includes(state.entry)) {
      state.entry = entries[0];
      saveEntryChoice(state.entry);
      scheduleCompile(0);
    }
    if (!state.files.some(file => file.path === path)) state.files = (await api('files')).files;
    await openFile(path);
  }));
  onHostMessage('files-changed', after(async () => {
    state.files = (await api('files')).files;
    for (const path of state.projectSymbols.keys()) if (!state.files.some(file => file.path === path)) state.projectSymbols.delete(path);
    state.symbolsVersion++;
    render();
    collectProjectSymbols();
  }));
  onHostMessage('server-stopped', ({ message }) => showFatal(message));
}

/** A file changed in VS Code. `saved` comes with it when VS Code has no unsaved changes in the file. */
async function onDocChanged({ path, text, saved }) {
  const buffer = state.buffers.get(path);
  if (!buffer) {
    // A file this page has not opened: only the names it declares matter.
    if (/\.(ostw|del)$/i.test(path)) {
      try { rememberSymbols(path, await api('parse', { text })); } catch { return; }
      render();
    }
    return;
  }
  if (saved !== undefined) buffer.saved = saved;
  if (buffer.text === text) { renderTopbar(); return; }
  // This page's undo steps for the file were made on text that is gone.
  const keep = step => !step.changes.some(change => change.path === path);
  state.history.undo = state.history.undo.filter(keep);
  state.history.redo = state.history.redo.filter(keep);
  if (state.codeEdit?.path === path) {
    clearTimeout(codeTimer);
    codeTimer = null;
    state.codeEdit = null;
  }
  await setTexts([[buffer, text]], null, { fromVsCode: true });
}

/**
 * Sends the page's changes to VS Code, in order. VS Code refuses a change made to text it no longer has (the
 * file was edited in its text editor meanwhile); it then sends the file's text back, and the page shows that.
 */
let vsCodeEdits = Promise.resolve();
function sendToVsCode(changes) {
  vsCodeEdits = vsCodeEdits.then(() => request('edit', { changes })).then(result => {
    if (result?.refused?.length) {
      toast(`${result.refused.map(relative).join(', ')} changed in VS Code meanwhile, so the editor's last change was not made there.`, 8000);
    }
  }, error => toast('VS Code did not take the change: ' + error.message, 8000));
  return vsCodeEdits;
}

/** VS Code keeps one kind of line break per file, so text sent to it uses the file's. */
function sameLineBreaks(text, oldText) {
  if (!/\n/.test(oldText)) return text;
  return oldText.includes('\r\n') ? text.replace(/\r?\n/g, '\r\n') : text.replace(/\r\n/g, '\n');
}

function writeClipboard(text) {
  return inVsCode ? request('clipboard-write', { text }) : navigator.clipboard.writeText(text);
}

/** Opens a file in VS Code's text editor beside this tab, at a range ([line, character, line, character]). */
function revealInVsCode(path, range) {
  if (!path) return;
  request('reveal', { path, range: range ?? null }).catch(error => toast('Could not open the file in VS Code: ' + error.message, 8000));
}

// ~ Files and buffers ~

function relative(path) {
  const known = state.files.find(file => file.path === path);
  if (known) return known.rel;
  if (!state.session) return path;
  // Outside the project folder: named from it, the way an import names it ("../== Corelogic/file.ostw").
  const rootParts = state.session.root.split(/[\\/]/).filter(Boolean);
  const parts = path.split(/[\\/]/).filter(Boolean);
  let same = 0;
  while (same < rootParts.length && same < parts.length - 1 && rootParts[same] === parts[same]) same++;
  return same ? '../'.repeat(rootParts.length - same) + parts.slice(same).join('/') : path;
}

/** The deepest folder that holds the project folder and all the files, or null when only the drive does. */
function folderHolding(files) {
  const separator = state.session.root.includes('\\') ? '\\' : '/';
  let common = state.session.root.split(/[\\/]/);
  for (const file of files) {
    const folders = file.split(/[\\/]/).slice(0, -1);
    let same = 0;
    while (same < common.length && same < folders.length && common[same] === folders[same]) same++;
    common = common.slice(0, same);
  }
  return common.filter(Boolean).length ? common.join(separator) : null;
}

/**
 * The editor's copy of a file. `saved` is the text on disk as last read or saved. Inside VS Code, `text` is the
 * text of VS Code's document, which can have changes VS Code has not saved yet.
 */
function makeBuffer(path, text, bom, saved = text) {
  const buffer = { path, text, saved, bom, index: new TextIndex(text), parse: null, parsedText: null, parseVersion: 0 };
  state.buffers.set(path, buffer);
  return buffer;
}

/** A file's text: { text, bom, saved? }. Inside VS Code, the text of its document there when it is open. */
function readFile(path) {
  return inVsCode ? request('read', { path }) : api('read', { path });
}

/** Opens a file in the editor. When it cannot be read (deleted, outside the folder), says why and returns false. */
async function openFile(path) {
  let buffer = state.buffers.get(path);
  if (!buffer) {
    let file;
    try {
      file = await readFile(path);
    } catch (error) {
      toast(`Could not open ${path ? relative(path) : 'that file'}: ${error.message}`, 8000);
      render(); // puts the file menu back on the open file
      return false;
    }
    buffer = state.buffers.get(path) ?? makeBuffer(path, file.text, file.bom, file.saved ?? file.text);
  }
  state.current = path;
  state.open = { list: 'rules', ordinal: 0 };
  state.highlighted.clear();
  state.activeRow = null;
  stopEditing();
  if (buffer.parsedText !== buffer.text) await reparse(buffer);
  // A file without rules opens on what it does have: subroutines, then classes and the like, then its variables
  // or imports.
  const lists = outlineOf(buffer);
  const first = ['rules', 'subroutines', 'events', 'sequences', 'machines', 'advanced', 'variables', 'imports'].find(list => lists[list].length);
  if (first) state.open = { list: first, ordinal: 0 };
  render();
  return true;
}

function currentBuffer() { return state.buffers.get(state.current); }
function ready(buffer) { return buffer && buffer.parse && buffer.parsedText === buffer.text; }
function isDirty(buffer) { return buffer.text !== buffer.saved; }

async function reparse(buffer) {
  const version = ++buffer.parseVersion;
  const text = buffer.text;
  const result = await api('parse', { text });
  if (version !== buffer.parseVersion) return;
  buffer.parse = result;
  buffer.parsedText = text;
  rememberSymbols(buffer.path, result);
}

/** Replaces a file's text with an edit's result: undoable, reparsed, and compiled a moment later. */
async function applyText(buffer, newText, afterParse = null) {
  return applyChanges([{ buffer, text: newText }], { afterParse });
}

/**
 * Changes one or more files as one step: undone and redone together. `changes` is [{ buffer, text }].
 * Returns false when nothing changed.
 */
async function applyChanges(changes, { label = '', afterParse = null } = {}) {
  const real = changes.filter(change => typeof change.text === 'string' && change.text !== change.buffer.text);
  if (!real.length) return false;
  pushHistory({ label, changes: real.map(change => ({ path: change.buffer.path, before: change.buffer.text, after: change.text })) });
  await setTexts(real.map(change => [change.buffer, change.text]), afterParse);
  return true;
}

function pushHistory(step) {
  state.history.undo.push(step);
  if (state.history.undo.length > 300) state.history.undo.shift();
  state.history.redo = [];
}

async function setText(buffer, newText, afterParse = null) {
  await setTexts([[buffer, newText]], afterParse);
}

/**
 * Sets files' text ([[buffer, text]...]) without touching the history, then reparses and recompiles. Inside VS
 * Code the change goes to VS Code's documents too, unless it came from there (`fromVsCode`).
 */
async function setTexts(pairs, afterParse = null, { fromVsCode = false } = {}) {
  const changes = [];
  for (const [buffer, newText] of pairs) {
    const text = inVsCode && !fromVsCode ? sameLineBreaks(newText, buffer.text) : newText;
    if (inVsCode && !fromVsCode && text !== buffer.text) changes.push({ path: buffer.path, before: buffer.text, after: text });
    buffer.text = text;
    buffer.index = new TextIndex(text);
  }
  if (changes.length) sendToVsCode(changes);
  state.afterParse = afterParse;
  state.editing = null;
  state.draft = null;
  renderBusy(true);
  try {
    await Promise.all(pairs.map(([buffer]) => reparse(buffer)));
  } finally {
    renderBusy(false);
  }
  render();
  scheduleCompile();
}

function renderBusy(busy) { $('main').classList.toggle('busy', busy); }

async function undo() { await stepHistory(state.history.undo, state.history.redo, 'before', 'Undid'); }
async function redo() { await stepHistory(state.history.redo, state.history.undo, 'after', 'Redid'); }

async function stepHistory(from, to, side, verb) {
  if (codeTimer) flushCodeEdits();
  const step = from.pop();
  if (!step) return;
  to.push(step);
  const pairs = step.changes.map(change => [state.buffers.get(change.path), change[side]]).filter(([buffer]) => buffer);
  // A step that changed one other file opens that file, so the undo can be seen.
  if (step.changes.length === 1 && step.changes[0].path !== state.current) await openFile(step.changes[0].path);
  await setTexts(pairs);
  if (step.changes.length > 1) toast(`${verb}: ${step.label || 'a change'} (${step.changes.length} files).`);
}

async function saveAll() {
  if (inVsCode) return saveInVsCode();
  let count = 0;
  for (const buffer of state.buffers.values()) {
    if (!isDirty(buffer)) continue;
    const text = buffer.text;
    try {
      await api('write', { path: buffer.path, text, bom: buffer.bom, expect: buffer.saved });
    } catch (error) {
      if (!error.data?.changedOnDisk) throw error;
      const answer = await ask({
        title: `${relative(buffer.path)} changed on disk`,
        message: 'Another program (VS Code?) changed this file since the editor opened it. Save the editor\'s version over it?',
        buttons: [{ label: 'Leave the file', value: 'leave', autofocus: true }, { label: 'Save over it', value: 'save', class: 'danger' }],
      });
      if (answer !== 'save') continue;
      await api('write', { path: buffer.path, text, bom: buffer.bom });
    }
    buffer.saved = text;
    count++;
  }
  render();
  toast(count ? `Saved ${count} file${count === 1 ? '' : 's'}.` : 'Nothing saved.');
}

/** Saves VS Code's documents for the files changed here, the same as saving them in VS Code. */
async function saveInVsCode() {
  const dirty = [...state.buffers.values()].filter(isDirty);
  if (!dirty.length) { toast('Nothing saved.'); return; }
  const result = await request('save', { paths: dirty.map(buffer => buffer.path) });
  for (const { path, text } of result.saved) {
    const buffer = state.buffers.get(path);
    if (buffer) buffer.saved = text;
  }
  render();
  const count = result.saved.length;
  if (result.failed.length) {
    toast(`Saved ${count} file${count === 1 ? '' : 's'}. VS Code did not save ${result.failed.map(relative).join(', ')}: see its message.`, 10000);
  } else toast(`Saved ${count} file${count === 1 ? '' : 's'}.`);
}

// ~ Symbols: which names are global and player variables, across the project ~

function rememberSymbols(path, parse) {
  // The namespace each item is written in ("Shapes"), as the compiler read it: none at a file's top level.
  (parse.items || []).forEach((item, i) => { if (item && parse.itemNs?.[i]) item.ns = parse.itemNs[i]; });
  const globals = [], players = [], enums = [], types = [], structs = [], classes = [], variableTypes = [], events = [], listeners = [], sequences = [], machines = [], interfaces = [], properties = [];
  const extensions = [], structMembers = [], tupleFunctions = [], structOperators = [];
  for (const item of parse.items || []) {
    // One in a namespace is known by its whole name, Shapes.Moved, and short is its name alone (wording.js: namespaces).
    const name = wholeItemName(item), named = { name, short: item?.name, ns: item?.ns ?? null };
    if (isExtension(item)) extensions.push({ ...extensionInfo(item), ns: item.ns ?? null });
    // A function that gives back a tuple: the picker keeps its values in a variable.
    else if (item?.k === 'function' && item.name && tupleElements(item.ret)) tupleFunctions.push({ ...named, ret: item.ret, params: item.params || [], doc: item.doc ?? null });
    if (item?.k === 'interface' && item.name) { types.push(name); interfaces.push({ ...interfaceInfo(item), ns: item.ns ?? null }); }
    if (item?.k === 'machine' && item.name) machines.push({ ...named, states: (item.states || []).map(machineState => machineState.name).filter(Boolean), playervar: !!item.playervar, doc: item.doc ?? null, r: item.r });
    if (item?.k === 'sequence' && item.name) sequences.push({ ...named, params: item.params || [], playervar: !!item.playervar, doc: item.doc ?? null, r: item.r });
    if (item?.k === 'event' && item.name) events.push({ ...named, params: item.params || [], subroutine: item.subroutine ?? null, doc: item.doc ?? null, r: item.r });
    // The event a listener listens to is found from the namespace it is in.
    if (item?.k === 'listener' && item.name) listeners.push({ name: item.name, ns: item.ns ?? null, r: item.r, nameR: item.nameR });
    if (item?.k === 'enum' && item.name) enums.push([name, (item.values || []).map(value => value.name)]);
    if (item?.k === 'class' && item.name) types.push(name);
    if (item?.k === 'class' && item.kind === 'struct' && item.name) structs.push([name, edits.structFields(item).map(field => [field.name, field.type])]);
    if (item?.k === 'class' && item.kind === 'struct' && item.name) structMembers.push([name, (item.members || []).filter(member => !member.operator).map(member => member.name).filter(Boolean)]);
    // A struct's or record's operators (OperatorOverloads.cs): the picker offers spot += … and spot == … with them.
    if (item?.k === 'class' && item.kind === 'struct' && item.name && edits.typeOperators(item).length) structOperators.push([name, edits.typeOperators(item).map(operatorInfo)]);
    // Not spread: classInfo's base and interfaces are worked out when asked, once every file's interfaces are known.
    if (item?.k === 'class' && item.kind === 'class' && item.name) classes.push(Object.assign(classInfo(item), { ns: item.ns ?? null }));
    if (item?.k !== 'var') continue;
    if (isProperty(item)) properties.push(propertyInfo(item));
    // A player variable is read on players by its name alone, whatever namespace it is in.
    if (item.scope === 'global') globals.push(name);
    else if (item.scope === 'player') players.push(item.name);
    if (item.scope && item.name && item.type) variableTypes.push([item.scope === 'global' ? name : item.name, item.type, item.scope]);
  }
  // The file's usings and the namespaces it writes, by their whole names.
  const usings = (parse.usings || []).map(using => using.name).filter(Boolean);
  const namespaces = (parse.namespaces || []).map(written => written.name).filter(Boolean);
  state.projectSymbols.set(path, { globals, players, enums, types, structs, classes, variableTypes, events, listeners, sequences, machines, interfaces, properties,
    extensions, structMembers, tupleFunctions, structOperators, usings, namespaces });
  state.symbolsVersion++;
}

/** An item's name with its namespace before it ("Shapes.Moved"), or its name alone at a file's top level. */
function wholeItemName(item) {
  return item?.name && item.ns ? `${item.ns}.${item.name}` : item?.name;
}

/** An extension method: a function outside classes and structs whose first parameter is "this" ("void Heal(this Player
 * player, Number amount)"), so code also calls it on a value, EventPlayer().Heal(50). */
function isExtension(item) {
  return item?.k === 'function' && !!item.name && !!item.params?.[0]?.attrs?.includes('this');
}

/** What rows and the picker need to know of an extension method: { name, thisType, thisName, params (those after the
 * one it is called on), ret (null for void), macro, subroutine, doc, r }. */
function extensionInfo(item) {
  const [first, ...rest] = item.params;
  return { name: item.name, thisType: first.type ?? null, thisName: first.name ?? 'value',
    params: rest.map(parameter => ({ name: parameter.name, type: parameter.type ?? null, def: parameter.def ?? null })),
    ret: item.ret && item.ret !== 'void' ? item.ret : null, macro: !!item.macro, subroutine: item.subroutine ?? null, doc: item.doc ?? null, r: item.r };
}

/**
 * A property ("Number Health { get: health; set { ... } }") or a macro without parameters ("Number Twice: health * 2;"),
 * which is a property with a get only: a value worked out each time it is read.
 */
function isProperty(member) {
  return member?.k === 'var' && !!member.macro && !!member.name;
}

/** What other pages need to know of a property: { name, type, set, setAccess, doc }. */
function propertyInfo(member) {
  return { name: member.name, type: member.type ?? null, set: !!member.property?.setR, setAccess: member.property?.setAccess ?? null,
    doc: member.cm ?? null };
}

// symbols() is asked for on every row drawn: it is worked out again only when a file's symbols or the compile change.
let symbolsMemo = null;
function symbols() {
  if (symbolsMemo?.compile === state.compile && symbolsMemo.version === state.symbolsVersion) return symbolsMemo.value;
  const value = collectSymbols();
  symbolsMemo = { compile: state.compile, version: state.symbolsVersion, value };
  return value;
}

function collectSymbols() {
  // The last compile knows every variable and enum, imported libraries included; the project's own files fill
  // in until it finishes and add names typed since.
  const globals = new Set(state.compile?.globals || []), players = new Set(state.compile?.players || []);
  const enums = new Map(Object.entries(state.compile?.enums || {}).map(([name, members]) => [name, new Set(members)]));
  // The types the project's files declare their variables with (the compile does not say), and its classes' fields.
  const globalTypes = new Map(), playerTypes = new Map(), classes = new Map(), structs = new Map(), declared = new Set();
  const topProperties = new Map(), structMembers = new Map();
  for (const entry of state.projectSymbols.values()) {
    for (const info of entry.properties || []) topProperties.set(info.name, info);
    entry.globals.forEach(name => globals.add(name));
    entry.players.forEach(name => players.add(name));
    for (const [name, members] of entry.enums || []) enums.set(name, new Set(members));
    for (const [name, type, scope] of entry.variableTypes || []) (scope === 'global' ? globalTypes : playerTypes).set(name, type);
    // A class in a namespace goes by its name alone and by its whole name: code declares its objects either way.
    for (const info of entry.classes || []) { classes.set(info.name, info); if (info.ns) classes.set(`${info.ns}.${info.name}`, info); }
    for (const [name, fields] of entry.structs || []) structs.set(name, fields);
    for (const [name, members] of entry.structMembers || []) { structMembers.set(name, members); if (name.includes('.')) structMembers.set(name.slice(name.lastIndexOf('.') + 1), members); }
    (entry.types || []).forEach(name => declared.add(name));
  }
  const classFields = new Map();
  for (const name of classes.keys()) {
    const fields = new Map();
    // Its own fields, then those of the classes it extends that are not hidden by its own.
    for (let info = classes.get(name), depth = 0; info && depth < 20; info = classes.get(info.base), depth++) {
      for (const field of info.fields || []) if (!fields.has(field.name) && field.type) fields.set(field.name, field.type);
    }
    classFields.set(name, fields);
  }
  const classProperties = new Map();
  for (const name of classes.keys()) {
    const properties = new Map();
    for (let info = classes.get(name), depth = 0; info && depth < 20; info = classes.get(info.base), depth++) {
      for (const property of info.properties || []) if (!properties.has(property.name)) properties.set(property.name, property);
    }
    classProperties.set(name, properties);
  }
  // The names a class (with those of the classes it extends) or a struct has members of: value.Name() calls its own
  // Name, never an extension method of that name.
  const classMembers = new Map();
  for (const name of classes.keys()) {
    const members = new Set();
    for (let info = classes.get(name), depth = 0; info && depth < 20; info = classes.get(info.base), depth++) {
      for (const member of [...info.fields || [], ...info.properties || [], ...info.methods || []]) members.add(member.name);
    }
    classMembers.set(name, members);
  }
  for (const [name, members] of structMembers) classMembers.set(name, new Set(members));
  // A project can declare a List or a Timer of its own: then that name is not the library's. A copy of the library in
  // the project is still the library's (its List keeps Items, its Dictionary Keys and Values, its Timer EndsAt).
  const notCollections = new Set();
  for (const [name, info] of Object.entries(COLLECTIONS)) {
    if (!declared.has(name)) continue;
    const fields = (structs.get(name) || []).map(([field]) => field);
    if (!info.fields.every(field => fields.includes(field))) notCollections.add(name);
  }
  // Every namespace's whole name ("Shapes", "Shapes.Round"), the library's included: Shapes.count is the count in Shapes.
  const namespaces = new Set((state.compile?.namespaces || []).map(info => info.name));
  for (const entry of state.projectSymbols.values()) {
    for (const name of entry.namespaces || []) {
      // "namespace Shapes.Round" makes Shapes too.
      for (let part = name; part; part = part.includes('.') ? part.slice(0, part.lastIndexOf('.')) : null) namespaces.add(part);
    }
  }
  // The functions that give back tuples, by their whole names.
  const tupleFunctions = new Map();
  for (const entry of state.projectSymbols.values()) for (const info of entry.tupleFunctions || []) tupleFunctions.set(info.name, info);
  // Each struct's operators, by its name and (in a namespace) its whole name.
  const structOperators = new Map();
  for (const entry of state.projectSymbols.values()) {
    for (const [name, operators] of entry.structOperators || []) {
      structOperators.set(name, operators);
      if (name.includes('.')) structOperators.set(name.slice(name.lastIndexOf('.') + 1), operators);
    }
  }
  return { globals, players, enums, globalTypes, playerTypes, classFields, classProperties, classMembers, topProperties, notCollections,
    events: collectEvents(), sequences: collectSequences(), machines: collectMachines(), interfaces: collectInterfaces(),
    extensions: collectExtensions(), namespaces, tupleFunctions, structOperators };
}

/**
 * The project's extension methods by name, each name's overloads in a list: { name, thisType, thisName, params, ret,
 * macro, subroutine, doc, path }. The compile knows every one, imports from outside the folder included; the folder's
 * files give their own as typed since.
 */
function collectExtensions() {
  const extensions = new Map();
  const add = info => extensions.set(info.name, [...extensions.get(info.name) ?? [], info]);
  for (const [name, overloads] of Object.entries(state.compile?.extensions || {})) {
    for (const info of overloads) {
      if (!state.projectSymbols.has(info.file)) add({ name, thisType: info.thisType ?? null, thisName: info.thisName ?? 'value', params: info.params || [],
        ret: info.ret ?? null, macro: !!info.macro, subroutine: info.subroutine ?? null, doc: info.doc ?? null, path: info.file ?? null, outside: true,
        ns: info.ns ?? null });
    }
  }
  for (const [path, entry] of state.projectSymbols) for (const info of entry.extensions || []) add({ ...info, path });
  return extensions;
}

/**
 * The project's interfaces by name: { name, includes, methods, doc, path }, methods being their own ({ name, ret,
 * params, subroutine, doc }). The compile knows every interface, imports from outside the folder included; the
 * folder's files add those typed since.
 */
function collectInterfaces() {
  const interfaces = new Map();
  for (const [name, info] of Object.entries(state.compile?.interfaces || {})) {
    interfaces.set(name, { name, includes: info.includes || [], methods: info.methods || [], doc: info.doc ?? null, path: info.file ?? null, ns: info.ns ?? null });
  }
  for (const [path, entry] of state.projectSymbols) {
    for (const info of entry.interfaces || []) interfaces.set(info.name, { ...info, path });
  }
  return interfaces;
}

// interfaceNames() is asked for by every class's base, so it is worked out again only when the files or the compile change.
let interfaceNamesMemo = null;
/** The names of the project's interfaces: after a class's ':', these are what it implements, and any other name is the class it extends. */
function interfaceNames() {
  if (interfaceNamesMemo?.compile === state.compile && interfaceNamesMemo.version === state.symbolsVersion) return interfaceNamesMemo.value;
  const value = new Set(Object.keys(state.compile?.interfaces || {}));
  for (const entry of state.projectSymbols.values()) for (const info of entry.interfaces || []) value.add(info.name);
  interfaceNamesMemo = { compile: state.compile, version: state.symbolsVersion, value };
  return value;
}

/**
 * The project's sequences by whole name ("Burn", or "Shapes.Burn" in namespace Shapes): { name, short, ns, params,
 * playervar, doc, path }. The compile knows every sequence, imports from outside the folder included; the folder's
 * files add those typed since.
 */
function collectSequences() {
  const sequences = new Map();
  for (const [name, info] of Object.entries(state.compile?.sequences || {})) {
    sequences.set(name, { name, short: info.name ?? name, ns: info.ns ?? null, params: info.params || [], playervar: !!info.playervar, doc: info.doc ?? null, path: info.file ?? null });
  }
  for (const [path, entry] of state.projectSymbols) {
    for (const info of entry.sequences || []) sequences.set(info.name, { ...info, path });
  }
  return sequences;
}

/**
 * The project's machines by whole name: { name, short, ns, states, playervar, doc, path }, states being their names in
 * order. The compile knows every machine, imports from outside the folder included; the folder's files add those typed
 * since.
 */
function collectMachines() {
  const machines = new Map();
  for (const [name, info] of Object.entries(state.compile?.machines || {})) {
    machines.set(name, { name, short: info.name ?? name, ns: info.ns ?? null, states: info.states || [], playervar: !!info.playervar, doc: info.doc ?? null, path: info.file ?? null });
  }
  for (const [path, entry] of state.projectSymbols) {
    for (const info of entry.machines || []) machines.set(info.name, { ...info, path });
  }
  return machines;
}

/**
 * The project's events by whole name ("Scored", or "Shapes.Scored" in namespace Shapes): { name, short, ns, params,
 * subroutine, doc, path, listeners }. The compile knows every event,
 * imports from outside the folder included; the folder's files add those typed since. `listeners` are where the
 * event's listeners are, { path, line, r, nameR }, in the order they run: the folder's files as typed, sorted by the
 * order the compiler reads the files (rules run in that order too), then those in files outside the folder ({ path,
 * line, outside }). `line` is the line of the event's name after "on". A listener in a file the compiled mode does not
 * read is notCompiled.
 */
function collectEvents() {
  const events = new Map();
  const order = state.compile?.fileOrder || [];
  for (const [name, info] of Object.entries(state.compile?.events || {})) {
    events.set(name, { name, short: info.name ?? name, ns: info.ns ?? null, params: info.params || [], subroutine: info.subroutine ?? null, doc: info.doc ?? null, path: info.file ?? null,
      listeners: (info.listeners || []).filter(listener => !state.projectSymbols.has(listener.file)).map(listener => ({ path: listener.file, line: listener.line, outside: true })) });
  }
  for (const [path, entry] of state.projectSymbols) {
    for (const info of entry.events || []) events.set(info.name, { ...info, path, listeners: events.get(info.name)?.listeners ?? [] });
  }
  const inside = [];
  for (const [path, entry] of state.projectSymbols) {
    for (const listener of entry.listeners || []) inside.push({ name: listener.name, ns: listener.ns ?? null, usings: entry.usings, path, r: listener.r, nameR: listener.nameR });
  }
  const rank = path => { const at = order.indexOf(path); return at < 0 ? order.length : at; };
  inside.sort((a, b) => rank(a.path) - rank(b.path) || a.r[0] - b.r[0]);
  for (const listener of inside) {
    // "on Scored" in namespace Shapes listens to Shapes.Scored, as the compiler finds it.
    const info = lookup(events, listener.name, { namespace: listener.ns, usings: listener.usings });
    if (!info) continue;
    // A file the compiled mode does not read never runs its listeners.
    info.listeners = [...info.listeners.filter(other => !other.outside),
      { path: listener.path, r: listener.r, nameR: listener.nameR, line: listener.nameR?.[0] ?? listener.r[0], notCompiled: order.length > 0 && !order.includes(listener.path) },
      ...info.listeners.filter(other => other.outside)];
  }
  return events;
}

/** Reads every project file once in the background, so variables declared in other files show correctly. */
async function collectProjectSymbols() {
  for (const file of state.files) {
    if (state.projectSymbols.has(file.path) || !/\.(ostw|del)$/i.test(file.path)) continue;
    try {
      const { text } = await readFile(file.path);
      rememberSymbols(file.path, await api('parse', { text }));
    } catch { /* an unreadable file just adds no names */ }
  }
  render();
}

// ~ Names: where they are used, and renaming them everywhere ~

// Words OSTW keeps for itself (from its lexer); a name cannot be one of them.
const KEYWORDS = new Set(['is', 'import', 'for', 'while', 'foreach', 'in', 'rule', 'disabled', 'true', 'false', 'null', 'if',
  'else', 'break', 'continue', 'return', 'switch', 'case', 'default', 'class', 'struct', 'enum', 'new', 'delete', 'define',
  'void', 'public', 'private', 'protected', 'static', 'override', 'virtual', 'recursive', 'globalvar', 'playervar',
  'persist', 'ref', 'this', 'root', 'async', 'constructor', 'as', 'type', 'single', 'const', 'json', 'variables',
  'subroutines', 'settings']);

/** Why a name cannot be used, or null when it can. */
function nameProblem(name) {
  if (!/^[A-Za-z_][A-Za-z0-9_]*$/.test(name)) return 'Names use letters, digits and _, and do not start with a digit.';
  if (KEYWORDS.has(name)) return `"${name}" is a word OSTW uses itself. Pick another name.`;
  return null;
}

/**
 * Asks the compiler where the name declared or used at a range (in a file the editor has open) is declared and
 * used: in every file of every mode in the project folder that can see it. Can take a few seconds.
 */
async function findUses(buffer, range, name) {
  const texts = {};
  for (const open of state.buffers.values()) texts[open.path] = open.text;
  toast(`Finding where ${name} is used…`, 120000);
  renderBusy(true);
  try {
    const result = await api('symbol', { path: buffer.path, line: range[0], ch: range[1], buffers: texts, entry: state.entry });
    return { ...result, sent: texts };
  } finally {
    renderBusy(false);
    $('toast').hidden = true;
  }
}

/** Said when the compiler could not place a name (an error in its file, or a kind of name it does not track). */
const USES_UNKNOWN = 'The compiler could not find where it is used (an error in the file can cause this), so the editor could not check.';

/** The places that use a name, without the place that declares it. */
function usesOnly(result) {
  return (result.links || []).filter(link => !link.decl);
}

function describeUse(link) {
  return `${relative(link.path)}, line ${link.r[0] + 1}: ${link.line}`;
}

/**
 * Renames what is declared at `range` (named oldName) to newName in every place the compiler links to it, across
 * files, as one undoable step. `what` names it in messages ("BossPart.Cannon"). Returns true when it renamed.
 */
async function renameSymbol(buffer, range, oldName, newName, what = oldName) {
  newName = newName.trim();
  if (!newName || newName === oldName) { render(); return false; }
  const problem = nameProblem(newName);
  if (problem) { toast(problem, 6000); render(); return false; }
  const result = await findUses(buffer, range, oldName);
  const stop = async (title, message, items) => {
    await ask({ title, message, items, buttons: [{ label: 'OK', value: 'ok', autofocus: true }] });
    render();
    return false;
  };
  if (result.outside?.length) {
    const holder = folderHolding(result.outside);
    return stop(`${what[0].toUpperCase() + what.slice(1)} is also used outside this folder`,
      'The editor only changes files inside the folder it was opened on, so renaming here would break the files below. '
      + (holder ? `To rename it everywhere, open the editor on ${holder}, which holds them all.`
        : 'To rename it everywhere, open the editor on a folder that holds them all.'),
      result.outside.map(relative));
  }
  if (result.unexpected?.length || (result.found && result.name !== oldName)) {
    return stop('Rename stopped', `The compiler pointed at text that is not "${oldName}", so nothing was changed. `
      + 'Rename it in the Code view instead.', result.unexpected || []);
  }
  // Every declaration links to itself, so finding nothing means the compiler could not place the name: renaming only
  // the declaration could break uses it did not see.
  if (!result.found) {
    return stop('Rename stopped', `The compiler could not find ${what}, so the editor cannot tell where it is used and `
      + 'changed nothing. Fix the errors in the file first, or rename it in the Code view.', []);
  }
  const links = result.links;
  // The compiler must have read what the editor still shows.
  for (const [path, text] of Object.entries(result.sent)) {
    if (state.buffers.get(path)?.text !== text) return stop('Rename stopped', 'A file changed while the uses were being found. Try again.', []);
  }

  const byFile = new Map();
  for (const link of links) {
    if (!byFile.has(link.path)) byFile.set(link.path, []);
    byFile.get(link.path).push(link.r);
  }
  const changes = [];
  for (const [path, ranges] of byFile) {
    let target = state.buffers.get(path);
    if (!target) {
      const file = result.files?.[path];
      if (!file) return stop('Rename stopped', `Could not read ${relative(path)}, so nothing was changed.`, []);
      target = makeBuffer(path, file.text, file.bom, file.saved ?? file.text);
    }
    const index = target.index;
    changes.push({ buffer: target, text: edits.applyEdits(target.text, ranges.map(r => [index.start(r), index.end(r), newName])) });
  }
  state.uses = null;
  await applyChanges(changes, { label: `renaming ${what} to ${newName}` });
  const files = changes.length;
  toast(`Renamed ${what} to ${newName} in ${links.length} place${links.length === 1 ? '' : 's'}`
    + (files > 1 ? ` across ${files} files. Save keeps the change in all of them; Undo takes it back from all of them.` : '.'), 8000);
  return true;
}

/**
 * Looks up where a name is used and lists the places in the right panel. `except` is a range of the file to leave
 * out: an override's own name, which the compiler links to the method it overrides. `skip` leaves out the links it
 * says yes to; `heading` and `empty` replace "Uses of …" and "Nothing uses it".
 */
async function showUses(buffer, range, name, title = name, { except = null, skip = null, heading = null, empty = null } = {}) {
  const result = await findUses(buffer, range, name);
  const links = usesOnly(result).filter(link => !(except && link.path === buffer.path && String(link.r) === String(except)) && !(skip && skip(link)));
  state.uses = { title, links, searched: result.searched?.length ?? 0, unknown: !result.found, heading, empty };
  render();
}

// ~ Compiling ~

function scheduleCompile(delay = COMPILE_DELAY) {
  clearTimeout(scheduleCompile.timer);
  scheduleCompile.timer = setTimeout(compileNow, delay);
}

function compileInputs() {
  const buffers = {};
  for (const buffer of state.buffers.values()) if (isDirty(buffer)) buffers[buffer.path] = buffer.text;
  return buffers;
}

function inputsKey(buffers) {
  return state.entry + '\n' + Object.entries(buffers).map(([path, text]) => path + '\n' + text.length + '\n' + text).join('\n');
}

async function compileNow() {
  if (!state.entry) return null;
  if (state.compiling) { state.compileQueued = true; return null; }
  state.compiling = true;
  renderStatus();
  const buffers = compileInputs();
  const key = inputsKey(buffers);
  try {
    const result = await api('compile', { entry: state.entry, buffers });
    state.compile = { ...result, key };
  } catch (error) {
    state.compile = { error: error.message, diagnostics: [], key };
  } finally {
    state.compiling = false;
  }
  if (state.compileQueued) {
    state.compileQueued = false;
    scheduleCompile(0);
  }
  render();
  return state.compile;
}

function compileIsCurrent() {
  return state.compile && !state.compiling && state.compile.key === inputsKey(compileInputs());
}

async function copyToOverwatch() {
  if (!state.entry) { toast('Choose the file to compile first (Entry, on the right).'); return; }
  let result = compileIsCurrent() ? state.compile : null;
  if (!result) {
    toast('Compiling…', 60000);
    while (state.compiling) await new Promise(resolve => setTimeout(resolve, 200));
    result = compileIsCurrent() ? state.compile : await compileNow();
  }
  if (!result || result.error) { toast(result?.error || 'Could not compile.'); return; }
  if (!result.code) {
    const count = (result.diagnostics || []).filter(diagnostic => diagnostic.severity === 'error').length;
    toast(result.crash ? 'The compiler crashed. See Problems.' : `Fix ${count} error${count === 1 ? '' : 's'} first. See Problems on the right.`);
    return;
  }
  try {
    await writeClipboard(result.code);
    toast(`Copied (${result.elementCount.toLocaleString()} elements). In Overwatch, open the Workshop and click Paste Rule.`, 7000);
  } catch {
    toast('Compiled. Click Copy to Overwatch again to copy it.', 6000);
  }
}

// ~ Pasting workshop code ~

function looksLikeWorkshop(text) {
  return /^\s*(settings|variables|subroutines|actions|conditions)\s*\{/m.test(text) || /^\s*(disabled\s+)?rule\s*\(\s*"/m.test(text);
}

/** Reads the clipboard, or asks the user to paste into a box when the browser does not allow reading it. */
function askForPaste(title) {
  return new Promise(resolve => {
    const area = h('textarea', { rows: 12, style: 'width:100%', placeholder: 'Paste here (Ctrl+V)' });
    const dialog = h('dialog', { class: 'paste-dialog', style: 'width:min(640px,94vw);background:var(--panel);color:var(--text);border:1px solid var(--line);border-radius:8px' },
      h('form', { method: 'dialog', style: 'display:flex;flex-direction:column;gap:8px' },
        h('strong', null, title), area,
        h('div', { style: 'display:flex;gap:8px;justify-content:flex-end' },
          h('button', { value: 'cancel' }, 'Cancel'),
          h('button', { value: 'ok', class: 'primary' }, 'Use this'))));
    dialog.addEventListener('close', () => {
      resolve(dialog.returnValue === 'ok' ? area.value : null);
      dialog.remove();
    });
    document.body.append(dialog);
    dialog.showModal();
    area.focus();
  });
}

/**
 * A small dialog: a title, a message, an optional list (uses, files...), and buttons ({ label, value, class,
 * autofocus }). Resolves to the value of the button clicked, or null when it is closed with Esc.
 */
function ask({ title, message = '', items = [], buttons }) {
  return new Promise(resolve => {
    const shown = items.slice(0, 40);
    const dialog = h('dialog', { class: 'ask-dialog', 'aria-label': title },
      h('form', { method: 'dialog' },
        h('strong', null, title),
        message ? h('p', null, message) : null,
        shown.length ? h('ul', { class: 'ask-items' }, shown.map(item => h('li', null, item)),
          items.length > shown.length ? h('li', { class: 'muted' }, `and ${items.length - shown.length} more`) : null) : null,
        h('div', { class: 'ask-buttons' }, buttons.map(button =>
          h('button', { value: button.value, class: button.class || '', autofocus: button.autofocus || false }, button.label)))));
    dialog.addEventListener('close', () => {
      resolve(dialog.returnValue || null);
      dialog.remove();
    });
    document.body.append(dialog);
    dialog.showModal();
  });
}

/**
 * A dialog asking for a few lines of text. `fields` are { key, label, value, placeholder, list, hidden }, where list is
 * the choices offered while typing; a field with `choices` ([value, label] pairs) is a drop-down instead, and one with
 * `checkbox: true` a checkbox (its value true or false). A hidden field starts hidden (onInput can show it). `check(values)` says what is wrong with the answers, shown in
 * the dialog, or returns null; `onInput(key, inputs)` runs as a box changes. Resolves to { key: text } when
 * confirmed, or null when cancelled. Pages inside VS Code cannot use the browser's prompt(), so the editor always
 * asks with this.
 */
function askFields({ title, message = '', fields, okLabel = 'OK', check = null, onInput = null }) {
  return new Promise(resolve => {
    const inputs = {};
    const lists = [];
    const problem = h('p', { class: 'ask-problem', role: 'alert', hidden: true });
    const boxes = fields.map(field => {
      const changed = () => { problem.hidden = true; onInput?.(field.key, inputs); };
      if (field.checkbox) {
        const box = inputs[field.key] = h('input', { type: 'checkbox', class: 'ask-check', checked: !!field.value, dataset: { key: field.key } });
        box.addEventListener('change', changed);
        return h('label', { class: 'ask-check-field', hidden: field.hidden }, box, span('', field.label));
      }
      let input;
      if (field.choices) {
        input = h('select', { class: 'ask-input', 'aria-label': field.label ?? title, dataset: { key: field.key } },
          field.choices.map(([value, label]) => h('option', { value, selected: value === (field.value ?? '') }, label)));
        input.addEventListener('change', changed);
      } else {
        const listId = field.list ? 'ask-list-' + field.key : null;
        if (field.list) lists.push(h('datalist', { id: listId }, field.list.map(choice => h('option', { value: choice }))));
        input = h('input', {
          type: 'text', class: 'ask-input', value: field.value ?? '', placeholder: field.placeholder ?? '', spellcheck: false,
          autocomplete: 'off', list: listId, 'aria-label': field.label ?? title, dataset: { key: field.key },
        });
        input.addEventListener('input', changed);
      }
      inputs[field.key] = input;
      return fields.length > 1 ? h('label', { class: 'ask-field', hidden: field.hidden }, span('ask-label', field.label), input) : input;
    });
    const dialog = h('dialog', { class: 'ask-dialog', 'aria-label': title },
      h('form', { method: 'dialog' },
        h('strong', null, title),
        message ? h('p', null, message) : null,
        boxes, lists, problem,
        h('div', { class: 'ask-buttons' },
          h('button', { value: 'cancel' }, 'Cancel'),
          h('button', { value: 'ok', class: 'primary' }, okLabel))));
    const values = () => Object.fromEntries(Object.entries(inputs).map(([key, input]) => [key, input.type === 'checkbox' ? input.checked : input.value]));
    // Confirming checks the answers first, and keeps the dialog open to say what is wrong.
    const confirm = () => {
      const wrong = check?.(values());
      if (wrong) {
        problem.textContent = wrong;
        problem.hidden = false;
        return;
      }
      dialog.close('ok');
    };
    dialog.querySelector('form').addEventListener('submit', event => {
      if (event.submitter?.value === 'ok') { event.preventDefault(); confirm(); }
    });
    // Enter confirms: a form's Enter would press its first button, Cancel.
    for (const input of Object.values(inputs)) {
      input.addEventListener('keydown', event => {
        if (event.key === 'Enter') { event.preventDefault(); confirm(); }
      });
    }
    dialog.addEventListener('close', () => {
      resolve(dialog.returnValue === 'ok' ? values() : null);
      dialog.remove();
    });
    document.body.append(dialog);
    dialog.showModal();
    const first = inputs[fields[0].key];
    first.focus();
    first.select?.();
  });
}

/** A dialog asking for one line of text (a name). Resolves to what was typed, or null when it is cancelled. */
async function askText({ title, message = '', value = '', placeholder = '', okLabel = 'OK' }) {
  const answer = await askFields({ title, message, okLabel, fields: [{ key: 'text', value, placeholder }] });
  return answer ? answer.text : null;
}

async function readClipboard(title) {
  try {
    const text = inVsCode ? await request('clipboard-read') : await navigator.clipboard.readText();
    if (text) return text;
  } catch { /* fall back to a paste box */ }
  return askForPaste(title);
}

async function pasteIn() {
  const text = await askForPaste('Paste workshop code copied from Overwatch (in the Workshop: Copy Settings or select rules and Copy)');
  if (!text) return;
  const result = await api('decompile', { text });
  if (!result.ostw) { toast('Could not read that workshop code. ' + (result.problem || '')); return; }
  let name = (await askText({ title: 'Name for the new file', message: 'The file goes in the project folder.', value: 'imported.ostw', okLabel: 'Create' }))?.trim();
  if (!name) return;
  if (!/\.(ostw|del)$/i.test(name)) name += '.ostw';
  const path = state.session.root.replace(/\/$/, '') + '/' + name.replace(/^\/+/, '');
  // Paths are compared loosely so a Windows path with either slash still counts as the same file.
  const loose = text => text.replace(/\\/g, '/').toLowerCase();
  const existing = state.files.find(file => loose(file.path) === loose(path));
  if (existing) {
    const answer = await ask({ title: `${name} already exists`, message: 'Replace what is in it with the pasted code?',
      buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: 'Replace it', value: 'replace', class: 'danger' }] });
    if (answer !== 'replace') return;
  }
  if (inVsCode) await request('create', { path: existing?.path ?? path, text: result.ostw });
  else await api('write', { path: existing?.path ?? path, text: result.ostw });
  state.files = (await api('files')).files;
  const written = state.files.find(file => loose(file.path) === loose(path))?.path ?? path;
  state.buffers.delete(written);
  await openFile(written);
  toast('Imported into ' + name + '.');
}

// ~ Outline: what the open file contains ~

function outlineOf(buffer) {
  const lists = { rules: [], subroutines: [], events: [], sequences: [], machines: [], variables: [], imports: [], advanced: [] };
  for (const item of buffer?.parse?.items || []) {
    if (!item) continue;
    if (item.k === 'rule') lists.rules.push(item);
    else if (item.k === 'function' && item.subroutine) lists.subroutines.push(item);
    else if (item.k === 'event' || item.k === 'listener') lists.events.push(item);
    else if (item.k === 'sequence') lists.sequences.push(item);
    else if (item.k === 'machine') lists.machines.push(item);
    else if (item.k === 'var') lists.variables.push(item);
    else if (item.k === 'import') lists.imports.push(item);
    else lists.advanced.push(item);
  }
  return lists;
}

function openItem(lists) {
  const { list, ordinal, member, ctor, dtor, set } = state.open;
  // A property at the top of a file: its set (set is its place among the file's variables).
  if (list === 'variables' && set !== undefined) {
    const property = lists.variables[set];
    return property?.property?.setBody ? setPage(property) : { page: 'variables' };
  }
  if (list === 'variables' || list === 'imports' || list === 'namespaces') return { page: list };
  const item = lists[list]?.[ordinal];
  if (!item) return null;
  if (member !== undefined && item.k === 'machine') return item.states?.[member] ? { ...item.states[member], machine: item, index: member } : item;
  if (member !== undefined) {
    const found = item.members?.[member];
    if (set && found?.property?.setBody) return setPage(found);
    return found ?? item;
  }
  // A constructor opens like a method: its actions are its body.
  if (ctor !== undefined) {
    const found = item.constructors?.[ctor];
    return found ? { ...found, k: 'function', name: item.name, ctor: true } : item;
  }
  // So does the destructor, which delete runs.
  if (dtor !== undefined) return item.destructor ? { ...item.destructor, k: 'function', name: item.name, dtor: true } : item;
  return item;
}

/** A property's set, opened like a method: its actions, with value (the new value) as a parameter. */
function setPage(property) {
  return { k: 'function', name: property.name, body: property.property.setBody, params: [{ type: property.type, name: 'value' }],
    r: property.r, doc: property.cm ?? null, attrs: [], propertySet: true, subroutine: property.property.subroutine ?? null };
}

function eventSummary(rule) {
  const vocabulary = state.vocabulary;
  const get = name => rule.settings?.find(setting => setting.name === name)?.value;
  const event = get('Event') ?? (get('Team') || get('Player') ? 'OngoingPlayer' : 'OngoingGlobal');
  const eventName = vocabulary.enumMember('Event', event)?.name ?? event;
  const parts = [eventName];
  const team = get('Team'), player = get('Player');
  if (team && team !== 'All') parts.push(vocabulary.enumMember('Team', team)?.name ?? team);
  if (player && player !== 'All') parts.push(vocabulary.enumMember('Player', player)?.name ?? player);
  return parts.join(' · ');
}

// ~ Problems ~

function problemsFor(path) {
  const found = [];
  const buffer = state.buffers.get(path);
  if (buffer?.parse?.errors) for (const error of buffer.parse.errors) found.push({ file: path, message: error.message, severity: 'error', r: error.r });
  for (const diagnostic of state.compile?.diagnostics || []) {
    if (diagnostic.file !== path) continue;
    if (diagnostic.severity !== 'error' && diagnostic.severity !== 'warning') continue;
    if (found.some(other => other.message === diagnostic.message && String(other.r) === String(diagnostic.r))) continue;
    found.push(diagnostic);
  }
  return found;
}

/** Selects the innermost row containing state.reveal, the place a problem or a use was clicked. */
function revealRow(rows) {
  if (!state.reveal) return;
  const [found] = assignProblems([{ r: state.reveal }], rows).keys();
  state.reveal = null;
  if (found) {
    state.activeRow = found.key;
    state.scrollToActive = true;
  }
}

function problemsInside(problems, range) {
  return range ? problems.filter(problem => problem.r && contains(range, problem.r[0], problem.r[1])) : [];
}

/** Gives each problem to the innermost row that contains it. */
function assignProblems(problems, rows) {
  const byRow = new Map();
  for (const problem of problems) {
    let best = null;
    for (const row of rows) {
      const range = row.range;
      if (!range || !contains(range, problem.r[0], problem.r[1])) continue;
      if (!best || before(best.range[0], best.range[1], range[0], range[1])) best = row;
    }
    if (best) {
      if (!byRow.has(best)) byRow.set(best, []);
      byRow.get(best).push(problem);
    }
  }
  return byRow;
}

// ~ Rendering ~

function context(buffer, locals = null, { types = null, thisClass = null, machine = null, namespace = undefined } = {}) {
  return { vocabulary: state.vocabulary, index: buffer.index, symbols: symbols(), locals, localTypes: types, thisClass, machine,
    // The namespace the code is in (the open item's, unless given) and the file's usings: how it reaches names.
    namespace: namespace !== undefined ? namespace : openRootItem(buffer)?.ns ?? null,
    usings: (buffer.parse?.usings || []).map(using => using.name).filter(Boolean) };
}

/** The item at the top of the file that is open: a rule, a class (for one of its methods), an event... */
function openRootItem(buffer) {
  const { list, ordinal } = state.open || {};
  return list === 'variables' || list === 'imports' || list === 'namespaces' ? null : outlineOf(buffer)[list]?.[ordinal] ?? null;
}

function render() {
  selectInsertedRow();
  syncCodeView();
  renderTopbar();
  renderOutline();
  if (state.mode === 'basic') {
    renderMain();
    focusInlineEditor($('main'));
    if (state.scrollToActive) {
      state.scrollToActive = false;
      $('main').querySelector('li.row.active')?.scrollIntoView({ block: 'center' });
    }
    state.reveal = null;
  }
  renderStatus();
  renderProblems();
  renderHelp();
}

function renderTopbar() {
  const select = $('file-select');
  const current = state.current;
  clear(select);
  for (const file of state.files) {
    const buffer = state.buffers.get(file.path);
    select.append(h('option', { value: file.path, selected: file.path === current }, (buffer && isDirty(buffer) ? '● ' : '') + file.rel));
  }
  const anyDirty = [...state.buffers.values()].some(isDirty);
  $('dirty-flag').hidden = !anyDirty;
  $('undo').disabled = !state.history.undo.length;
  $('redo').disabled = !state.history.redo.length;
  $('mode-basic').classList.toggle('on', state.mode === 'basic');
  $('mode-code').classList.toggle('on', state.mode === 'code');
}

function outlineButton({ title, sub, selected, highlighted, disabled, problems, tag, ns, onclick }) {
  const severity = problems?.some(problem => problem.severity === 'error') ? 'error' : problems?.length ? 'warning' : null;
  return h('button', {
    type: 'button',
    class: ['outline-item', selected && 'selected', highlighted && 'highlighted', disabled && 'disabled'].filter(Boolean).join(' '),
    onclick,
  },
  h('span', { class: 'title' }, h('span', null, title), tag ? span('kind-tag', tag) : null,
    ns ? h('span', { class: 'ns-tag', title: `In namespace ${ns}` }, ns) : null, severity ? span('dot ' + severity) : null),
  sub && !state.compact ? span('sub', sub) : null);
}

function renderOutline() {
  const outline = clear($('outline'));
  const buffer = currentBuffer();
  if (!buffer?.parse) { outline.append(h('p', { class: 'empty-note' }, 'Loading…')); return; }
  const lists = outlineOf(buffer);
  const problems = problemsFor(buffer.path);
  const query = state.search.toLowerCase();
  const matches = item => !query || (item.name || '').toLowerCase().includes(query) || buffer.index.slice(item.r).toLowerCase().includes(query);

  const section = (heading, count, children) => {
    outline.append(h('h2', { class: 'outline-heading' }, span('', heading), span('', String(count))));
    if (children.length) outline.append(...children);
    else outline.append(h('p', { class: 'empty-note' }, query ? 'No matches.' : 'None.'));
  };

  section('Rules', lists.rules.length, lists.rules.map((rule, ordinal) => matches(rule) ? outlineButton({
    title: rule.name ?? '(no name)',
    sub: eventSummary(rule), ns: rule.ns,
    selected: state.open.list === 'rules' && state.open.ordinal === ordinal,
    highlighted: state.highlighted.has(ordinal),
    disabled: !!rule.disabledR,
    problems: problemsInside(problems, rule.r),
    onclick: event => {
      if (event.ctrlKey || event.metaKey || event.shiftKey) {
        if (state.highlighted.has(ordinal)) state.highlighted.delete(ordinal); else state.highlighted.add(ordinal);
      } else {
        state.highlighted.clear();
        select({ list: 'rules', ordinal });
        return;
      }
      render();
    },
  }) : null).filter(Boolean));

  if (lists.subroutines.length) section('Subroutines', lists.subroutines.length, lists.subroutines.map((item, ordinal) => matches(item) ? outlineButton({
    title: item.subroutine, sub: item.name + '()', ns: item.ns, selected: state.open.list === 'subroutines' && state.open.ordinal === ordinal,
    problems: problemsInside(problems, item.r), onclick: () => select({ list: 'subroutines', ordinal }),
  }) : null).filter(Boolean));

  // Events and their listeners. Shown even when empty, for its "+ Add …" buttons.
  outline.append(h('h2', { class: 'outline-heading' }, span('', 'Events'), span('', String(lists.events.length))));
  outline.append(...lists.events.map((item, ordinal) => matches(item) ? outlineButton({
    title: item.k === 'event' ? item.name ?? '(no name)' : 'On ' + (item.name ?? '?'),
    tag: item.k === 'event' ? 'EVENT' : 'LISTENER', ns: item.ns,
    sub: item.k === 'event' ? eventOutlineSummary(item) : actionCountText(item.body),
    selected: state.open.list === 'events' && state.open.ordinal === ordinal,
    problems: problemsInside(problems, item.r), onclick: () => select({ list: 'events', ordinal }),
  }) : null).filter(Boolean));
  outline.append(h('div', { class: 'outline-adds' },
    h('button', { type: 'button', class: 'outline-add', onclick: () => addEvent(buffer) }, '+ Add event'),
    h('button', { type: 'button', class: 'outline-add', onclick: () => addListener(buffer) }, '+ Add listener')));

  // Sequences: actions that run over time once started. Shown even when empty, for its "+ Add sequence" button.
  outline.append(h('h2', { class: 'outline-heading' }, span('', 'Sequences'), span('', String(lists.sequences.length))));
  outline.append(...lists.sequences.map((item, ordinal) => matches(item) ? outlineButton({
    title: item.name ?? '(no name)', tag: 'SEQUENCE', sub: sequenceOutlineSummary(item), ns: item.ns,
    selected: state.open.list === 'sequences' && state.open.ordinal === ordinal,
    problems: problemsInside(problems, item.r), onclick: () => select({ list: 'sequences', ordinal }),
  }) : null).filter(Boolean));
  outline.append(h('div', { class: 'outline-adds' },
    h('button', { type: 'button', class: 'outline-add', onclick: () => addSequence(buffer) }, '+ Add sequence')));

  // Machines: states that run one at a time. Shown even when empty, for its "+ Add machine" button.
  outline.append(h('h2', { class: 'outline-heading' }, span('', 'Machines'), span('', String(lists.machines.length))));
  outline.append(...lists.machines.map((item, ordinal) => matches(item) ? outlineButton({
    title: item.name ?? '(no name)', tag: 'MACHINE', sub: machineOutlineSummary(item), ns: item.ns,
    selected: state.open.list === 'machines' && state.open.ordinal === ordinal,
    problems: problemsInside(problems, item.r), onclick: () => select({ list: 'machines', ordinal }),
  }) : null).filter(Boolean));
  outline.append(h('div', { class: 'outline-adds' },
    h('button', { type: 'button', class: 'outline-add', onclick: () => addMachine(buffer) }, '+ Add machine')));

  outline.append(h('h2', { class: 'outline-heading' }, span('', 'Variables'), span('', String(lists.variables.length))));
  outline.append(outlineButton({ title: 'Global and player variables', sub: describeVariables(lists.variables), selected: state.open.list === 'variables', onclick: () => select({ list: 'variables', ordinal: 0 }) }));

  if (lists.imports.length) {
    outline.append(h('h2', { class: 'outline-heading' }, span('', 'Imports'), span('', String(lists.imports.length))));
    outline.append(outlineButton({ title: 'Imported files', sub: lists.imports.map(item => item.file).join(', ').slice(0, 80), selected: state.open.list === 'imports', onclick: () => select({ list: 'imports', ordinal: 0 }) }));
  }

  // The file's namespaces and usings. Shown even when it has none, for adding them.
  const written = buffer.parse.namespaces || [], usings = buffer.parse.usings || [];
  outline.append(h('h2', { class: 'outline-heading' }, span('', 'Namespaces'), span('', String(written.length))));
  outline.append(outlineButton({ title: 'Namespaces and usings', sub: namespacesSummary(written, usings), selected: state.open.list === 'namespaces',
    problems: [...written, ...usings].flatMap(part => problemsInside(problems, part.keywordR ?? part.r)),
    onclick: () => select({ list: 'namespaces', ordinal: 0 }) }));

  // Enums, classes, structs and other code. Shown even when empty, for its "+ Add …" buttons.
  outline.append(h('h2', { class: 'outline-heading' }, span('', 'Advanced'), span('', String(lists.advanced.length))));
  outline.append(...lists.advanced.map((item, ordinal) => matches(item) ? outlineButton({
    title: item.name ?? kindName(item), tag: kindName(item).toUpperCase(), ns: item.ns,
    sub: item.k === 'interface' ? interfaceOutlineSummary(item) : isExtension(item) ? `on ${article(friendlyType(item.params[0].type ?? 'value'))}` : null,
    selected: state.open.list === 'advanced' && state.open.ordinal === ordinal,
    problems: problemsInside(problems, item.r), onclick: () => select({ list: 'advanced', ordinal }),
  }) : null).filter(Boolean));
  outline.append(h('div', { class: 'outline-adds' },
    h('button', { type: 'button', class: 'outline-add', onclick: () => addEnum(buffer) }, '+ Add enum'),
    h('button', { type: 'button', class: 'outline-add', onclick: () => addStruct(buffer) }, '+ Add struct'),
    h('button', { type: 'button', class: 'outline-add', onclick: () => addClass(buffer) }, '+ Add class'),
    h('button', { type: 'button', class: 'outline-add', onclick: () => addInterface(buffer) }, '+ Add interface')));
}

function describeVariables(variables) {
  const globals = variables.filter(variable => variable.scope === 'global').length;
  const players = variables.filter(variable => variable.scope === 'player').length;
  return `${globals} global · ${players} player`;
}

function kindName(item) {
  switch (item.k) {
    case 'class': return item.record ? 'record' : item.kind === 'struct' ? 'struct' : 'class';
    case 'enum': return 'enum';
    case 'function': return item.macro ? 'macro' : 'function';
    case 'macroVar': return 'macro';
    case 'event': return 'event';
    case 'listener': return 'listener';
    case 'sequence': return 'sequence';
    case 'machine': return 'machine';
    case 'machineState': return 'state';
    case 'interface': return 'interface';
    case 'typeAlias': return 'type';
    case 'vanillaRule': return 'workshop rule';
    case 'vanillaVariables': return 'workshop variables';
    case 'vanillaSettings': return 'workshop settings';
    default: return item.k;
  }
}

function select(open) {
  state.open = open;
  state.activeRow = null;
  stopEditing();
  render();
  $('main').scrollTop = 0;
}

function renderMain() {
  const main = clear($('main'));
  const buffer = currentBuffer();
  if (!buffer) { main.append(h('p', { class: 'empty-note' }, 'This project has no .ostw files yet. Use Paste in to import a mode from Overwatch.')); return; }
  if (!buffer.parse) { main.append(h('p', { class: 'empty-note' }, 'Loading…')); return; }
  const lists = outlineOf(buffer);
  const item = openItem(lists);
  const problems = problemsFor(buffer.path);

  if (!item) {
    main.append(h('div', { class: 'sealed' }, h('strong', null, lists.rules.length ? 'Choose a rule on the left.' : 'This file has no rules yet.'),
      h('p', null, 'Use "+ Add rule" to make one.')));
    return;
  }
  if (item.page === 'variables') return renderVariables(main, buffer, lists.variables);
  if (item.page === 'imports') return renderImports(main, buffer, lists.imports);
  if (item.page === 'namespaces') return renderNamespaces(main, buffer);
  renderItem(main, buffer, item, problems);
  namespaceHead(main, buffer, openRootItem(buffer));
}

function renderItem(main, buffer, item, problems) {
  if (item.k === 'rule') return renderRule(main, buffer, item, problems);
  if (item.k === 'function') return renderFunction(main, buffer, item, problems);
  if (item.k === 'class') return item.record ? renderRecord(main, buffer, item, problems) : item.kind === 'struct' ? renderStruct(main, buffer, item) : renderClass(main, buffer, item, problems);
  if (item.k === 'enum') return renderEnum(main, buffer, item);
  if (item.k === 'event') return renderEvent(main, buffer, item, problems);
  if (item.k === 'listener') return renderListener(main, buffer, item, problems);
  if (item.k === 'sequence') return renderSequence(main, buffer, item, problems);
  if (item.k === 'machine') return renderMachine(main, buffer, item, problems);
  if (item.k === 'machineState') return renderMachineState(main, buffer, item, problems);
  if (item.k === 'interface') return renderInterface(main, buffer, item, problems);
  return renderSealed(main, buffer, item, kindName(item));
}

// ~ A rule ~

function renderRule(main, buffer, rule, problems) {
  const ruleContext = context(buffer, localNames(rule.body), { types: localTypes(rule.body) });

  // Name, editable in place.
  const nameHeading = state.editing === 'rule-name'
    ? h('input', {
        class: 'rename', value: draftValue('rule-name', rule.name ?? ''), 'aria-label': 'Rule name',
        'data-autofocus': 'rule-name', 'data-select': 'all',
        oninput: event => trackDraft('rule-name', event.target),
        onkeyup: event => trackDraft('rule-name', event.target),
        onkeydown: event => {
          if (event.key === 'Enter') commitRename(buffer, rule, event.target.value);
          if (event.key === 'Escape') { stopEditing(); render(); }
        },
        // A box removed by a re-render also loses focus: only a real blur commits.
        onblur: event => { if (event.target.isConnected && state.editing === 'rule-name') commitRename(buffer, rule, event.target.value); },
      })
    : h('h1', { title: 'Click to rename', onclick: () => startEditing('rule-name') }, 'Rule: ', rule.name ?? '(no name)');
  main.append(h('div', { class: 'rule-head' }, nameHeading, rule.disabledR ? span('badge off', 'Disabled') : null));

  main.append(h('section', { class: 'card' }, h('div', { class: 'card-head' }, 'EVENT'), settingsRow(buffer, rule)));

  const conditionRows = (rule.conditions || []).map((condition, i) => ({ condition, range: condition.r, key: 'c' + i }));
  const actionList = actionRows(rule.body, ruleContext).map(row => ({ ...row, range: row.statement?.r ?? row.range, key: rowKey(buffer, row) }));
  const assigned = assignProblems(problemsInside(problems, rule.r), [...conditionRows, ...actionList]);
  revealRow([...conditionRows, ...actionList]);

  const conditionsCard = h('section', { class: 'card conditions' },
    h('div', { class: 'card-head' }, `CONDITIONS (${conditionRows.length})`),
    h('ul', { class: 'rows' }, conditionRows.map((row, i) => conditionRow(buffer, rule, row, i, ruleContext, assigned.get(row)))),
    h('button', { type: 'button', class: 'add-row', onclick: () => addCondition(buffer, rule, ruleContext) }, '+ Add condition'));

  const actionsCard = h('section', { class: 'card actions' },
    h('div', { class: 'card-head' }, `ACTIONS (${actionList.length})`),
    actionList.length ? h('ul', { class: 'rows' }, numberedRows(actionList).map(row => actionRow(buffer, rule.body, row, ruleContext, assigned.get(row))))
      : h('p', { class: 'empty-note' }, 'No actions yet.'),
    h('button', { type: 'button', class: 'add-row', onclick: () => addAction(buffer, rule.body, actionList, ruleContext, { playerVariables: !ruleIsGlobal(rule), eventPlayer: !ruleIsGlobal(rule) }) }, '+ Add action'));

  main.append(h('div', { class: 'columns' }, conditionsCard, actionsCard));
}

function commitRename(buffer, rule, name) {
  stopEditing();
  if (name === rule.name || !rule.nameR) { render(); return; }
  applyText(buffer, edits.renameRule(buffer.index, rule, name));
}

function rowKey(buffer, row) {
  const range = row.statement?.r ?? row.range ?? row.editRange;
  return range ? 'a' + buffer.index.start(range) + (row.structure ? 's' : '') + (row.end ? 'e' : '') : null;
}

/** Numbers the rows in place: they stay the same objects, which the problem lookup is keyed by. */
function numberedRows(rows) {
  rows.forEach((row, i) => { row.number = i + 1; });
  return rows;
}

function settingsRow(buffer, rule) {
  const vocabulary = state.vocabulary;
  const current = name => rule.settings?.find(setting => setting.name === name)?.value;
  const event = current('Event') ?? (current('Team') || current('Player') ? 'OngoingPlayer' : 'OngoingGlobal');
  const isGlobal = ruleIsGlobal(rule);

  const dropdown = (label, enumName, value, onchange, filter = () => true) => h('label', null, label,
    h('select', { onchange: event => onchange(event.target.value) },
      (vocabulary.enums.get(enumName)?.members || []).filter(filter).map(member =>
        h('option', { value: member.code, selected: member.code === value }, member.name))));

  const change = changes => applyText(buffer, edits.setRuleSettings(buffer.index, rule, changes));
  return h('div', { class: 'settings-row' },
    dropdown('Event', 'Event', event, value => change(value === 'OngoingGlobal' ? { Event: value, Team: null, Player: null } : { Event: value }),
      member => member.code !== 'Subroutine'),
    isGlobal ? null : dropdown('Team', 'Team', current('Team') ?? 'All', value => change({ Team: value === 'All' ? null : value })),
    isGlobal ? null : dropdown('Player', 'Player', current('Player') ?? 'All', value => change({ Player: value === 'All' ? null : value })));
}

function conditionRow(buffer, rule, row, i, ruleContext, rowProblems) {
  const condition = row.condition;
  const editing = state.editing === row.key;
  const words = editing ? inlineEditor(buffer, condition.e?.r ?? condition.r) : h('span', { class: 'words', ondblclick: () => startEditing(row.key) }, conditionWords(condition.e, ruleContext));
  return h('li', {
    class: ['row', state.activeRow === row.key && 'active', rowProblems && 'has-error', condition.disabledR && 'disabled'].filter(Boolean).join(' '),
    onclick: () => activate(row.key, condition.e, ruleContext),
  },
  span('number', String(i + 1)),
  h('div', { class: 'words-wrap' },
    condition.cm ? span('comment', condition.cm) : null, words, problemMessages(rowProblems)),
  editing ? null : h('span', { class: 'tools' },
    h('button', { type: 'button', onclick: () => startEditing(row.key) }, 'Edit'),
    h('button', { type: 'button', onclick: () => applyText(buffer, edits.toggleConditionDisabled(buffer.index, condition)) }, condition.disabledR ? 'Enable' : 'Disable'),
    h('button', { type: 'button', class: 'danger', onclick: () => applyText(buffer, edits.deleteSpan(buffer.index, condition.r, condition.cmR)) }, 'Delete')));
}

function actionRow(buffer, block, row, ruleContext, rowProblems) {
  const statement = row.statement;
  const editing = state.editing === row.key && row.editRange;
  const words = editing ? inlineEditor(buffer, row.editRange)
    : h('span', { class: 'words', ondblclick: () => row.editRange && startEditing(row.key) }, row.words);
  const tools = [];
  if (!editing) {
    if (row.editRange) tools.push(h('button', { type: 'button', onclick: () => startEditing(row.key) }, 'Edit'));
    if (statement && row.parentBody) {
      tools.push(h('button', { type: 'button', title: 'Move up', 'aria-label': 'Move up', onclick: () => move(buffer, statement, row.parentBody, -1) }, '↑'));
      tools.push(h('button', { type: 'button', title: 'Move down', 'aria-label': 'Move down', onclick: () => move(buffer, statement, row.parentBody, 1) }, '↓'));
    }
    if (statement) tools.push(h('button', { type: 'button', class: 'danger', onclick: () => applyText(buffer, edits.deleteSpan(buffer.index, statement.r, statement.cmR)) }, 'Delete'));
    // A switch over one of the project's enums that the compiler says misses members: add a case for each.
    const missing = statement?.k === 'switch' && rowProblems?.some(problem => problem.message.startsWith("This switch doesn't handle"))
      ? missingCases(statement, ruleContext) : [];
    if (missing.length) {
      tools.unshift(h('button', { type: 'button', title: missing.join(', '), onclick: () => addMissingCases(buffer, statement, missing) }, 'Add missing cases'));
    }
  }
  return h('li', {
    class: ['row', row.structure && 'structure', state.activeRow === row.key && 'active', rowProblems && 'has-error'].filter(Boolean).join(' '),
    style: `padding-left:${12 + row.depth * 22}px`,
    onclick: () => activate(row.key, statement, ruleContext),
  },
  span('number', String(row.number)),
  h('div', { class: 'words-wrap' }, statement?.cm ? span('comment', statement.cm) : null, words, problemMessages(rowProblems)),
  tools.length ? h('span', { class: 'tools' }, tools) : null);
}

/** The members of the project enum a switch statement is over that no case names: ["BossPart.Shield", …]. */
function missingCases(statement, nodeContext) {
  const body = statement.body || [];
  if (body.some(child => child?.k === 'case' && child.isDefault)) return [];
  const type = typeOf(statement.value, nodeContext);
  const members = type ? nodeContext?.symbols?.enums?.get(type) : null;
  if (!members) return [];
  const named = new Set(body.filter(child => child?.k === 'case' && !child.isDefault)
    .map(child => child.value?.k === 'dot' && child.value.left?.k === 'id' && child.value.left.name === type && child.value.right?.k === 'id' ? child.value.right.name : null)
    .filter(Boolean));
  return [...members].filter(member => !named.has(member)).map(member => `${type}.${member}`);
}

async function addMissingCases(buffer, statement, names) {
  const text = edits.switchAddCases(buffer.index, statement, names);
  if (!text) { toast('Could not find where this switch ends. Add the cases in the code.', 6000); return; }
  await applyText(buffer, text);
  toast(`Added ${names.length === 1 ? 'a case' : names.length + ' cases'} for ${names.join(', ')}. Each does nothing yet: add its actions.`, 6000);
}

function problemMessages(problems) {
  return (problems || []).map(problem => span('message ' + problem.severity, problem.message));
}

function activate(key, node, nodeContext = null) {
  if (state.activeRow === key) return;
  state.activeRow = key;
  state.activeNode = node;
  // The row's context says what its names are (a local collection...), for the help panel.
  state.activeContext = nodeContext;
  if (state.editing && state.editing !== key) stopEditing();
  render();
}

function startEditing(key) {
  if (state.editing !== key) state.draft = null;
  if (!/^(rule-name|enum-|struct-|class-|event-|sequence-|machine-|state-|interface-|namespace-)/.test(key)) state.activeRow = key;
  state.editing = key;
  render();
}

function stopEditing() {
  state.editing = null;
  state.draft = null;
}

// ~ Text boxes in the Basic view ~
// The Basic view is rebuilt on every render, so what is typed into a box is kept in state.draft and put back,
// with the caret, when the box is drawn again.

function trackDraft(key, element) {
  state.draft = { key, value: element.value, start: element.selectionStart, end: element.selectionEnd };
}

function draftValue(key, original) {
  return state.draft?.key === key ? state.draft.value : original;
}

/**
 * Focuses the open text box after a render. A box being typed in keeps its caret; a box just opened gets its
 * text selected (data-select="all") or the caret at the end. Focus elsewhere (the search box...) is left alone.
 */
function focusInlineEditor(container) {
  const target = container.querySelector('[data-autofocus]');
  if (!target) return;
  const active = document.activeElement;
  if (active && active !== document.body && active !== target && !container.contains(active)) return;
  const draft = state.draft?.key === target.dataset.autofocus ? state.draft : null;
  if (active !== target) target.focus();
  if (draft) target.setSelectionRange(draft.start ?? target.value.length, draft.end ?? target.value.length);
  else if (target.dataset.select === 'all') target.select();
  else target.setSelectionRange(target.value.length, target.value.length);
}

/**
 * A one-line box that confirms with Enter and cancels with Esc. Clicking elsewhere leaves it open: confirming
 * can change many files (a rename), so it never happens by accident.
 */
function inlineInput({ key, value, label, placeholder = '', onCommit, select = true, list = null }) {
  return h('input', {
    class: 'rename', value: draftValue(key, value), 'aria-label': label, placeholder, spellcheck: false, list, autocomplete: 'off',
    title: 'Enter to confirm, Esc to cancel', 'data-autofocus': key, 'data-select': select ? 'all' : null,
    oninput: event => trackDraft(key, event.target),
    onkeyup: event => trackDraft(key, event.target),
    onclick: event => event.stopPropagation(),
    onkeydown: event => {
      if (event.key === 'Enter') {
        event.preventDefault();
        const typed = event.target.value;
        stopEditing();
        onCommit(typed);
      } else if (event.key === 'Escape') {
        stopEditing();
        render();
      }
    },
  });
}

function inlineEditor(buffer, range) {
  const original = buffer.index.slice(range);
  const key = state.editing;
  const commit = value => {
    stopEditing();
    if (value === original) { render(); return; }
    applyText(buffer, edits.replaceRange(buffer.index, range, value));
  };
  return h('textarea', {
    class: 'inline-edit', rows: Math.min(8, original.split('\n').length), spellcheck: false, value: draftValue(key, original),
    'aria-label': 'Edit as code', 'data-autofocus': key,
    oninput: event => trackDraft(key, event.target),
    onkeyup: event => trackDraft(key, event.target),
    onkeydown: event => {
      if (event.key === 'Enter' && !event.shiftKey) { event.preventDefault(); commit(event.target.value); }
      else if (event.key === 'Escape') { stopEditing(); render(); }
    },
    // A box removed by a re-render also loses focus: only a real blur commits.
    onblur: event => { if (event.target.isConnected && state.editing === key) commit(event.target.value); },
  });
}

async function move(buffer, statement, siblings, direction) {
  const text = edits.moveStatement(buffer.index, statement, siblings.filter(Boolean), direction);
  if (text) await applyText(buffer, text);
}

/** A rule that runs once for the whole game, not for each player: player variables need a player there. */
function ruleIsGlobal(rule) {
  const setting = name => rule.settings?.find(entry => entry.name === name)?.value;
  return (setting('Event') ?? (setting('Team') || setting('Player') ? 'OngoingPlayer' : 'OngoingGlobal')) === 'OngoingGlobal';
}

/**
 * The picker's entries for the collections and timers a rule or subroutine can use: its own, the globals and (with
 * playerVariables) the event player's, in the groups Collections and Timers. Actions for "+ Add action", values for
 * "+ Add condition". In a rule that runs for each player (eventPlayer), a player value starts as Event Player.
 */
function collectionEntries(mode, nodeContext, { playerVariables = true, eventPlayer = false } = {}) {
  const known = nodeContext.symbols;
  const locals = nodeContext.locals ?? new Set();
  const variables = [...(nodeContext.localTypes || [])].map(([name, type]) => ({ name, type, shown: name }));
  for (const [name, type] of known.globalTypes) if (!locals.has(name)) variables.push({ name, type, shown: 'Global.' + name });
  if (playerVariables) for (const [name, type] of known.playerTypes) if (!locals.has(name)) variables.push({ name, type, shown: 'Event Player.' + name });

  // A value for a parameter: what the workshop would start it as, and for "into" a variable of the right type.
  const holding = type => variables.find(variable => variable.type === type && !parseCollectionType(variable.type, known.notCollections))?.name;
  const valueCode = type => startingCode(type, known, eventPlayer);

  const groups = new Map();
  for (const variable of variables) {
    const collection = parseCollectionType(variable.type, known.notCollections);
    if (!collection) continue;
    const group = COLLECTIONS[collection.kind].group;
    if (!groups.has(group)) groups.set(group, []);
    const entries = groups.get(group);
    for (const operation of operationsOf(collection.kind)) {
      if ((mode === 'condition') !== !!operation.value || (mode === 'condition' && operation.condition === false)) continue;
      let mustEdit = false;
      const args = (operation.params || []).map(([, , type, start]) => {
        if (start !== undefined) return start;
        if (type !== 'variable') return valueCode(concreteType(type, collection));
        const into = holding(collection.args[0]);
        if (!into) mustEdit = true;
        return into ?? 'variableName';
      });
      const use = operation.params ? `${variable.name}.${operation.member}(${args.join(', ')})` : `${variable.name}.${operation.member}`;
      const valueType = operation.value ? concreteType(operation.value, collection) : null;
      entries.push({
        name: `${operation.name} (${variable.shown})`,
        doc: `${operation.doc} ${variable.shown} is a ${friendlyType(variable.type, known.notCollections)}.`
          + (mustEdit ? ` Change "variableName" to the variable that gets the value.` : ''),
        code: mode === 'condition' && valueType !== 'Boolean' ? `${use} == ${valueCode(valueType)}` : use,
        editAfter: mustEdit,
      });
    }
  }
  return ['Collections', 'Timers'].filter(title => groups.get(title)?.length).map(title => ({ title, entries: groups.get(title) }));
}

/**
 * The picker's tuple entries: keeping what a function of the project gives back in a new variable, or taking it apart
 * into one for each value (Destructuring.cs), then setting a tuple variable or one of its values, or comparing one of its
 * values (Tuples.cs).
 */
function tupleEntries(mode, nodeContext, { playerVariables = true, eventPlayer = false } = {}) {
  const known = nodeContext.symbols;
  const locals = nodeContext.locals ?? new Set();
  const entries = [];
  const listed = elements => elements.map(element => `${element.name} (${typeName(element.type)})`).join(', ');
  if (mode === 'action') {
    for (const info of known.tupleFunctions.values()) {
      if (!namespaceSeen(info.ns, nodeContext)) continue;
      const elements = tupleElements(info.ret);
      // A new local variable, named after the function: Strongest gives strongest, or strongest2 when that is taken.
      const base = lowerFirst(info.short ?? info.name);
      let name = base;
      for (let number = 2; locals.has(name) || known.globals.has(name) || known.players.has(name); number++) name = base + number;
      const required = (info.params || []).filter(parameter => !parameter.def);
      entries.push({
        name: `Keep what ${info.short ?? info.name} gives back`,
        doc: [info.doc, `Runs ${info.short ?? info.name}, which gives back ${elements.length} values, and keeps them in a new variable, ${name}:`
          + ` ${elements.map(element => `${name}.${element.name}`).join(', ')}.`,
          required.length ? `Change the values it is given: ${required.map(parameter => parameter.name).join(', ')}.` : null].filter(Boolean).join(' '),
        code: `define ${name} = ${info.short ?? info.name}(${required.map(parameter => tupleStart(parameter.type, known, eventPlayer)).join(', ')})`,
        editAfter: true,
      });
      // Or each value in a new variable of its own, named as the tuple names it (Destructuring.cs): define (health, at) = F().
      const chosen = new Set();
      const names = elements.map((element, i) => {
        const wanted = /^Item\d+$/.test(element.name) ? `value${i + 1}` : element.name;
        let free = wanted;
        for (let number = 2; locals.has(free) || known.globals.has(free) || known.players.has(free) || chosen.has(free); number++) free = wanted + number;
        chosen.add(free);
        return free;
      });
      entries.push({
        name: `Take apart what ${info.short ?? info.name} gives back`,
        doc: [info.doc, `Runs ${info.short ?? info.name}, which gives back ${elements.length} values, and keeps each in a new variable of its own:`
          + ` ${names.map((name, i) => `${name} (${typeName(elements[i].type)})`).join(', ')}.`,
          required.length ? `Change the values it is given: ${required.map(parameter => parameter.name).join(', ')}.` : null].filter(Boolean).join(' '),
        code: `define (${names.join(', ')}) = ${info.short ?? info.name}(${required.map(parameter => tupleStart(parameter.type, known, eventPlayer)).join(', ')})`,
        editAfter: true,
      });
    }
  }
  const variables = [...(nodeContext.localTypes || [])].map(([name, type]) => ({ name, type, shown: name }));
  for (const [name, type] of known.globalTypes) if (!locals.has(name)) variables.push({ name, type, shown: 'Global.' + name });
  if (playerVariables) for (const [name, type] of known.playerTypes) if (!locals.has(name)) variables.push({ name, type, shown: 'Event Player.' + name });
  for (const variable of variables) {
    const elements = tupleElements(variable.type);
    if (!elements) continue;
    if (mode === 'action') {
      entries.push({
        name: `Set ${variable.shown}`,
        doc: `Sets every value of ${variable.shown}, a tuple: ${listed(elements)}.`,
        code: `${variable.name} = ${tupleStart(variable.type, known, eventPlayer)}`,
        editAfter: true,
      });
    }
    for (const element of elements) {
      const value = `${variable.name}.${element.name}`;
      entries.push(mode === 'action'
        ? { name: `Set ${variable.shown}.${element.name}`, doc: `Sets one value of ${variable.shown}: ${element.name}, ${article(typeName(element.type))}. The others keep theirs.`,
          code: `${value} = ${tupleStart(element.type, known, eventPlayer)}`, editAfter: true }
        : { name: `Compare ${variable.shown}.${element.name}`, doc: `Compares one value of ${variable.shown}: ${element.name}, ${article(typeName(element.type))}.`,
          code: `${value} == ${tupleStart(element.type, known, eventPlayer)}`, editAfter: true });
    }
  }
  return entries.length ? [{ title: 'Tuples', entries }] : [];
}

/** Code for a value of a type to start with, a tuple being a value for each of its types: "(0, Vector(0, 0, 0))". */
function tupleStart(type, known, eventPlayer, depth = 0) {
  const elements = tupleElements(type);
  return elements && depth < 4 ? `(${elements.map(element => tupleStart(element.type, known, eventPlayer, depth + 1)).join(', ')})` : startingCode(type, known, eventPlayer);
}

/** Code for a value of a type to start a parameter with: what the workshop would start it as. In a rule that runs for
 * each player (eventPlayer), a player starts as Event Player. */
function startingCode(type, known, eventPlayer) {
  if (/\[\]$/.test(type)) return '[]';
  // Not the workshop's Player enum (Player.All is a rule's setting, not a player).
  if (type === 'Player') return eventPlayer ? 'EventPlayer()' : 'null';
  const members = known.enums.get(type);
  if (members?.size) return `${type}.${[...members][0]}`;
  return placeholder({ type }, state.vocabulary);
}

/**
 * The picker's "Fire …" entries, one for each event of the project. The parameters start as the workshop would start
 * them; a ref parameter needs a variable, so it starts as "variableName" and the row opens for editing.
 */
function eventEntries(nodeContext, { eventPlayer = false } = {}) {
  const known = nodeContext.symbols;
  const events = [...known.events.values()].sort((a, b) => a.name.localeCompare(b.name));
  if (!events.length) return [];
  return [{ title: 'Events', entries: events.map(info => {
    // Its name alone where the code's namespace sees it, else Shapes.Scored.
    const name = writtenName(known.events, info, nodeContext);
    const required = (info.params || []).filter(parameter => !parameter.def);
    const needsVariable = required.some(parameter => (parameter.attrs || []).includes('ref'));
    const args = required.map(parameter => (parameter.attrs || []).includes('ref') ? 'variableName' : startingCode(parameter.type, known, eventPlayer));
    return {
      name: `Fire ${name}`,
      doc: [info.doc, listenerSentence(info), info.params?.length ? `It passes ${info.params.map(parameter => `${parameter.name} (${typeName(parameter.type)})`).join(', ')}.` : null,
        needsVariable ? 'Change "variableName" to the variable its listeners may change.' : null].filter(Boolean).join(' '),
      code: `${name}(${args.join(', ')})`,
      editAfter: needsVariable,
    };
  }) }];
}

/**
 * The picker's entries for the project's sequences: "Start …" and "Stop …" actions, or "… is running" conditions. A
 * sequence that runs for each player first takes the player: Event Player in a rule for each player, elsewhere null,
 * and then the row opens for editing to choose one.
 */
function sequenceEntries(mode, nodeContext, { eventPlayer = false } = {}) {
  const known = nodeContext.symbols;
  const sequences = [...known.sequences.values()].sort((a, b) => a.name.localeCompare(b.name));
  if (!sequences.length) return [];
  const entries = [];
  for (const info of sequences) {
    const name = writtenName(known.sequences, info, nodeContext);
    const choosePlayer = info.playervar && !eventPlayer;
    const player = info.playervar ? [eventPlayer ? 'EventPlayer()' : 'null'] : [];
    const forWhom = info.playervar && eventPlayer ? ' for the Event Player' : '';
    const pick = choosePlayer ? 'Change null to the player it is for.' : null;
    if (mode === 'condition') {
      entries.push({
        name: `${name} is running`,
        doc: [`True while ${name} runs${forWhom}: from Start until its actions finish or it is stopped.`, pick].filter(Boolean).join(' '),
        code: `${name}.IsRunning(${player.join(', ')})`,
        editAfter: choosePlayer,
      });
      continue;
    }
    const required = (info.params || []).filter(parameter => !parameter.def);
    const args = [...player, ...required.map(parameter => startingCode(parameter.type, known, eventPlayer))];
    entries.push({
      name: `Start ${name}`,
      doc: [info.doc, `Runs its actions over time${forWhom}, from the top. If it is already running, it starts over.`,
        info.params?.length ? `It takes ${info.params.map(parameter => `${parameter.name} (${typeName(parameter.type)})`).join(', ')}.` : null,
        pick ? pick.replace('it is for.', 'it is for, or players.') : null].filter(Boolean).join(' '),
      code: `${name}.Start(${args.join(', ')})`,
      editAfter: choosePlayer,
    });
    entries.push({
      name: `Stop ${name}`,
      doc: [`Stops ${name}${forWhom}, if it is running.`, pick ? pick.replace('it is for.', 'it is for, or players.') : null].filter(Boolean).join(' '),
      code: `${name}.Stop(${player.join(', ')})`,
      editAfter: choosePlayer,
    });
  }
  return [{ title: 'Sequences', entries }];
}

/**
 * The picker's entries for the project's machines: "Start …", "… go to …" and "Stop …" actions, or "… is running" and
 * "… is in …" conditions. A machine that runs for each player first takes the player, as a sequence does. A machine's
 * own states (nodeContext.machine) leave it out: ownMachineEntries change it from there.
 */
function machineEntries(mode, nodeContext, { eventPlayer = false } = {}) {
  const known = nodeContext.symbols;
  const machines = [...known.machines.values()].filter(info => info.name !== nodeContext.machine?.name).sort((a, b) => a.name.localeCompare(b.name));
  if (!machines.length) return [];
  const entries = [];
  for (const info of machines) {
    const machineName = writtenName(known.machines, info, nodeContext);
    const choosePlayer = info.playervar && !eventPlayer;
    const player = info.playervar ? [eventPlayer ? 'EventPlayer()' : 'null'] : [];
    const forWhom = info.playervar && eventPlayer ? ' for the Event Player' : '';
    const pick = choosePlayer ? 'Change null to the player it is for.' : null;
    const pickMany = choosePlayer ? 'Change null to the player it is for, or players.' : null;
    const sentence = (...parts) => parts.filter(Boolean).join(' ');
    if (mode === 'condition') {
      entries.push({
        name: `${machineName} is running`,
        doc: sentence(`True while ${machineName} runs${forWhom}: from Start or Go To until Stop.`, pick),
        code: `${machineName}.IsRunning(${player.join(', ')})`,
        editAfter: choosePlayer,
      });
      for (const name of info.states) entries.push({
        name: `${machineName} is in ${name}`,
        doc: sentence(`True while ${machineName}${forWhom} is in ${name}.`, pick),
        code: `${machineName}.Current(${player.join(', ')}) == ${machineName}.${name}`,
        editAfter: choosePlayer,
      });
      continue;
    }
    entries.push({
      name: `Start ${machineName}`,
      doc: sentence(info.doc, `Starts ${machineName}${forWhom} in ${info.states[0] ?? 'its first state'}. If it is running, it starts over: the state it is in stops, and its exit actions run.`, pickMany),
      code: `${machineName}.Start(${player.join(', ')})`,
      editAfter: choosePlayer,
    });
    for (const name of info.states) entries.push({
      name: `${machineName} go to ${name}`,
      doc: sentence(`Moves ${machineName}${forWhom} to ${name}: the state it is in stops, its exit actions run, and ${name}'s actions start. `
        + `Nothing changes if it is in ${name} already. If it isn't running, it starts in ${name}.`, pickMany),
      code: `${machineName}.GoTo(${[...player, `${machineName}.${name}`].join(', ')})`,
      editAfter: choosePlayer,
    });
    entries.push({
      name: `Stop ${machineName}`,
      doc: sentence(`Stops ${machineName}${forWhom}: the state it is in stops, and its exit actions run.`, pickMany),
      code: `${machineName}.Stop(${player.join(', ')})`,
      editAfter: choosePlayer,
    });
  }
  return [{ title: 'Machines', entries }];
}

/** In a state's actions, the picker's entries that change its own machine: "Go to …" each state, and "Stop …". */
function ownMachineEntries(nodeContext) {
  const own = nodeContext.machine;
  if (!own) return [];
  return [{ title: `${own.name} (this machine)`, entries: [
    ...own.states.map(name => ({
      name: `Go to ${name}`,
      doc: `Moves ${own.name} to ${name} now: this state's actions end here, its exit actions run, and ${name}'s actions start. Going to the state it is in starts it over.`,
      code: `GoTo(${name})`,
    })),
    { name: `Stop ${own.name}`, doc: `Stops ${own.name}: this state's actions end here, and its exit actions run.`, code: 'Stop()' },
  ] }];
}

/** "Runs its 2 listeners." */
function listenerSentence(info) {
  const count = info.listeners?.length ?? 0;
  return count === 0 ? 'It has no listeners yet, so firing it does nothing.' : `Runs its ${count === 1 ? 'listener' : count + ' listeners'}.`;
}

/**
 * The picker's entries for the project's functions called on a value ("EventPlayer().Heal(50)"), under "Functions on
 * values". An action calls one that has actions; a condition uses one that gives a value back (one that gives a
 * Boolean is the condition, another is compared). The value starts as the workshop would start it: Event Player for a
 * Player in a rule for each player, else null or a starting value, and then the row opens for editing to choose one.
 */
function extensionEntries(mode, nodeContext, { eventPlayer = false } = {}) {
  const known = nodeContext.symbols;
  const entries = [];
  for (const overloads of known.extensions.values()) {
    for (const info of overloads) {
      if (mode === 'condition' ? !info.ret : info.macro) continue;
      // One in a namespace is called on a value only where that namespace's names are seen.
      if (!namespaceSeen(info.ns, nodeContext)) continue;
      const type = info.thisType ?? 'value';
      // A Player? starts as a Player does.
      const start = startingCode(type.replace(/\?$/, ''), known, eventPlayer);
      // 0.Doubled() would read as a number: (0).Doubled().
      const value = /^[-\d.]/.test(start) ? `(${start})` : start;
      const required = (info.params || []).filter(parameter => !parameter.def);
      const call = `${value}.${info.name}(${required.map(parameter => startingCode(parameter.type, known, eventPlayer)).join(', ')})`;
      const choose = start !== 'EventPlayer()';
      const compared = mode === 'condition' && info.ret !== 'Boolean';
      entries.push({
        name: `${info.name} (on ${article(friendlyType(type))})`,
        doc: [info.doc, `One of this project's functions, called on ${article(friendlyType(type))}${choose ? '' : ': here the Event Player'}.`,
          info.params?.length ? `It also takes ${info.params.map(parameter => `${parameter.name} (${typeName(parameter.type)})`).join(', ')}.` : null,
          compared ? `It gives ${article(typeName(info.ret))}: change what it is compared with.` : null,
          choose ? `Change ${start} to the ${friendlyType(type)} it is called on.` : null].filter(Boolean).join(' '),
        code: compared ? `${call} == ${startingCode(info.ret, known, eventPlayer)}` : call,
        editAfter: choose || compared,
      });
    }
  }
  entries.sort((a, b) => a.name.localeCompare(b.name));
  return entries.length ? [{ title: 'Functions on values', entries }] : [];
}

function addCondition(buffer, rule, nodeContext) {
  openPicker({
    mode: 'condition', vocabulary: state.vocabulary,
    groups: [...sequenceEntries('condition', nodeContext, { eventPlayer: !ruleIsGlobal(rule) }),
      ...machineEntries('condition', nodeContext, { eventPlayer: !ruleIsGlobal(rule) }),
      ...extensionEntries('condition', nodeContext, { eventPlayer: !ruleIsGlobal(rule) }),
      ...collectionEntries('condition', nodeContext, { playerVariables: !ruleIsGlobal(rule), eventPlayer: !ruleIsGlobal(rule) }),
      ...tupleEntries('condition', nodeContext, { playerVariables: !ruleIsGlobal(rule), eventPlayer: !ruleIsGlobal(rule) }),
      ...operatorEntries('condition', nodeContext, { playerVariables: !ruleIsGlobal(rule) })],
    onPick: ({ code }) => applyText(buffer, edits.insertCondition(buffer.index, rule, code)),
  });
}

function addAction(buffer, block, rows, nodeContext, { playerVariables = true, eventPlayer = false, ownMachine = false } = {}) {
  const active = rows.find(row => row.key === state.activeRow && row.statement && row.parentBody);
  openPicker({
    mode: 'action', vocabulary: state.vocabulary,
    groups: [...(ownMachine ? ownMachineEntries(nodeContext) : []),
      ...eventEntries(nodeContext, { eventPlayer }), ...sequenceEntries('action', nodeContext, { eventPlayer }),
      ...machineEntries('action', nodeContext, { eventPlayer }), ...extensionEntries('action', nodeContext, { eventPlayer }),
      ...collectionEntries('action', nodeContext, { playerVariables, eventPlayer }),
      ...tupleEntries('action', nodeContext, { playerVariables, eventPlayer }),
      ...operatorEntries('action', nodeContext, { playerVariables })],
    onPick: ({ code, editAfter }) => {
      const result = edits.insertStatement(buffer.index, block, active?.statement ?? null, code);
      applyText(buffer, result.text, { selectAt: result.at, edit: editAfter });
    },
  });
}

// ~ Subroutines, functions, classes, enums ~

function renderFunction(main, buffer, item, problems) {
  const { list, ordinal, member, ctor, dtor } = state.open;
  const owner = list === 'advanced' && (member !== undefined || ctor !== undefined || dtor !== undefined) ? outlineOf(buffer).advanced[ordinal] : null;
  const locals = localNames(item.body, item.params || []);
  const types = localTypes(item.body, item.params || []);
  // Inside a class, its fields are the class's own (Ammo is this object's Ammo), not global variables.
  if (owner) {
    for (const name of classFieldNames(owner)) locals.add(name);
    for (const [name, type] of symbols().classFields.get(owner.name) || []) if (!types.has(name)) types.set(name, type);
  }
  const functionContext = context(buffer, locals, { types, thisClass: owner?.name ?? null });
  const parameters = (item.params || []).map(parameter => `${(parameter.attrs || []).includes('this') ? 'this ' : ''}${parameter.type ? parameter.type + ' ' : ''}${parameter.name}`).join(', ');
  const heading = item.propertySet ? `Property: ${owner ? owner.name + '.' : ''}${item.name} (set)`
    : item.operator ? `Operator: ${operatorShape(item)}${item.ret ? ` gives ${article(typeName(item.ret))}` : ''}`
    : item.ctor ? `Constructor: new ${item.name}(${parameters})`
    : item.dtor ? `Destructor: when a ${item.name} is deleted`
    : owner ? `${item.macro ? 'Macro' : 'Method'}: ${owner.name}.${item.name}(${parameters})`
    : item.subroutine ? `Subroutine: ${item.subroutine}` : `${item.macro ? 'Macro' : 'Function'}: ${item.name}(${parameters})`;
  const tags = [...(item.attrs || []), ...(owner && item.subroutine ? [`subroutine "${item.subroutine}"`] : [])];
  if (owner) {
    main.append(h('button', { type: 'button', class: 'back-link', onclick: () => select({ list: 'advanced', ordinal }) },
      `← ${owner.kind === 'struct' ? 'Struct' : 'Class'} ${owner.name}`));
  }
  else if (item.propertySet) {
    main.append(h('button', { type: 'button', class: 'back-link', onclick: () => select({ list: 'variables', ordinal: 0 }) }, '← Variables'));
  }
  main.append(h('div', { class: 'rule-head' }, h('h1', null, heading), tags.length ? span('badge', tags.join(' ')) : null));
  if (item.doc) main.append(h('p', { class: 'help-doc' }, item.doc));
  if (item.propertySet) {
    main.append(h('p', { class: 'muted class-note' },
      `These actions run when ${item.name} is assigned: with =, with +=, -= and the like, and with ++ and --. value is the new value.`));
  }
  if (item.dtor && owner) main.append(h('p', { class: 'muted class-note destructor-note' }, deletedNote(owner, true)));
  if (item.operator) {
    const names = (item.params || []).map(parameter => parameter.name).filter(Boolean);
    main.append(h('p', { class: 'muted class-note operator-note' },
      `These actions run each time code uses ${operatorShape(item)}: ${names.join(' and ')} ${names.length === 1 ? 'is the value' : 'are its two sides'}, and return gives what it is. `
      + 'As actions, it can\'t be used in a condition: an operator with a value after : instead can.'));
  }
  if (!owner && !item.ctor && !item.dtor && !item.propertySet) renderCalled(main, buffer, item);
  if (!item.body && (item.attrs || []).includes('abstract')) {
    main.append(h('p', { class: 'muted class-note' },
      `${item.name} is abstract: it has no actions here. Each class that extends ${owner?.name ?? 'its class'} overrides it with its own, and running ${item.name} runs the one of the object's class.`));
    return;
  }
  if (!item.body) return renderSealed(main, buffer, item, 'macro');

  const rows = actionRows(item.body, functionContext).map(row => ({ ...row, range: row.statement?.r ?? row.range, key: rowKey(buffer, row) }));
  const assigned = assignProblems(problemsInside(problems, item.r), rows);
  revealRow(rows);
  main.append(h('section', { class: 'card actions' },
    h('div', { class: 'card-head' }, `ACTIONS (${rows.length})`),
    rows.length ? h('ul', { class: 'rows' }, numberedRows(rows).map(row => actionRow(buffer, item.body, row, functionContext, assigned.get(row))))
      : h('p', { class: 'empty-note' }, 'No actions yet.'),
    h('button', { type: 'button', class: 'add-row', onclick: () => addAction(buffer, item.body, rows, functionContext) }, '+ Add action')));
}

// ~ Called on a value ~
// A function outside classes and structs can also be called on a value of its first parameter's type: with "this"
// before that parameter, "void Heal(this Player player, Number amount)" is called as EventPlayer().Heal(50), which runs
// Heal(Event Player, 50). The workshop has no such thing: it is only another way to write the call.

/** "Heal(player, amount)" or "player.Heal(amount)": how a call of the function reads. */
function callShapes(item) {
  const names = (item.params || []).map(parameter => parameter.name);
  return { plain: `${item.name}(${names.join(', ')})`, onValue: `${names[0]}.${item.name}(${names.slice(1).join(', ')})` };
}

/** "Called: Heal(player, amount) | player.Heal(amount)", for a function outside classes and structs with a parameter. */
function renderCalled(main, buffer, item) {
  const first = item.params?.[0];
  if (!first?.name || !item.name) return;
  const on = isExtension(item);
  const { plain, onValue } = callShapes(item);
  main.append(h('div', { class: 'called-row' },
    h('label', null, span('muted', 'Called: '),
      h('select', {
        class: 'kind called', 'aria-label': `How ${item.name} is called`,
        title: `${onValue} is another way to write ${plain}: the value before the dot is ${first.name}.`,
        onchange: event => setCalledOnValue(buffer, item, event.target.value === 'value'),
      },
      h('option', { value: 'plain', selected: !on }, plain),
      h('option', { value: 'value', selected: on }, onValue)))));
  if (on) {
    const type = friendlyType(first.type ?? 'value');
    main.append(h('p', { class: 'muted class-note' },
      `${item.name} is called on ${article(type)}: ${onValue} runs ${plain}, with the value before the dot as ${first.name}. ${plain} works too.`));
  }
}

/** Makes a function called on a value ("this" before its first parameter), or called plainly only. */
async function setCalledOnValue(buffer, item, on) {
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); render(); return; }
  const first = item.params[0];
  const { plain, onValue } = callShapes(item);
  if (on) {
    if ((first.attrs || []).includes('ref')) {
      toast(`${first.name} is ref, and the value a function is called on can't be: take ref away from ${first.name} first.`, 9000);
      render(); return;
    }
    if (first.def) {
      toast(`${first.name} has a default value, and the value a function is called on is always given: take its default away first.`, 9000);
      render(); return;
    }
    const at = buffer.index.start(first.r);
    const text = edits.applyEdits(buffer.text, [[at, at, 'this ']]);
    const done = await changeChecked(buffer, text, `Call ${item.name} on a value?`, `Checking what calling ${item.name} on a value would change…`);
    if (!done) return;
    const type = first.type ?? 'value';
    toast(symbols().classMembers.get(type.replace(/\?$/, ''))?.has(item.name)
      ? `${type} already has ${item.name}: ${onValue} calls that one, so call this one as ${plain}.`
      : `${item.name} is called on ${article(friendlyType(type))} now: ${onValue}. ${plain} works too.`, 8000);
    return;
  }
  const thisR = first.attrsR?.[(first.attrs || []).indexOf('this')];
  if (!thisR || !item.nameR) { toast('Could not find where to change this. Change it in the code.', 6000); render(); return; }
  const stop = async (title, message, items = []) => {
    await ask({ title, message, items, buttons: [{ label: 'OK', value: 'ok', autofocus: true }] });
    render();
  };
  const result = await findUses(buffer, item.nameR, item.name);
  if (result.outside?.length) {
    const holder = folderHolding(result.outside);
    return stop(`${item.name} is also used outside this folder`,
      `The editor only changes files inside the folder it was opened on, and the calls on a value below would have to become ${plain}. `
      + (holder ? `To change them all, open the editor on ${holder}, which holds them all.` : 'To change them all, open the editor on a folder that holds them all.'),
      result.outside.map(relative));
  }
  if (!result.found || result.unexpected?.length || result.name !== item.name) {
    return stop('Nothing changed', `The compiler could not find where ${item.name} is called, so the editor can't write the calls on a value as ${plain}. `
      + 'Fix the errors in the file first, or change it in the Code view.');
  }
  for (const [path, sentText] of Object.entries(result.sent)) {
    if (state.buffers.get(path)?.text !== sentText) return stop('Nothing changed', 'A file changed while the calls were being found. Try again.');
  }
  const byFile = new Map([[buffer.path, []]]);
  for (const link of usesOnly(result)) byFile.set(link.path, [...byFile.get(link.path) ?? [], link.r]);
  const changes = [];
  let count = 0;
  for (const [path, ranges] of byFile) {
    const target = changeTarget(path, result.files);
    if (!target) return stop('Nothing changed', `Could not read ${relative(path)}, so nothing was changed.`);
    const open = state.buffers.get(path);
    const parse = open && ready(open) ? open.parse : await api('parse', { text: target.text });
    const index = open ? open.index : new TextIndex(target.text);
    const extra = path === buffer.path ? [[...edits.wordAndSpaces(index, thisR), '']] : [];
    const changed = edits.plainCalls(index, parse, ranges, extra);
    if (changed.missed.length) {
      const one = changed.missed.length === 1;
      return stop('Nothing changed', `The editor could not read ${one ? 'a call' : 'some calls'} of ${item.name} on a value, so it changed nothing. `
        + `Write ${one ? 'it' : 'them'} as ${plain} in the Code view first.`, changed.missed.map(range => `${relative(path)}, line ${range[0] + 1}`));
    }
    count += changed.count;
    if (changed.text !== target.text) changes.push({ ...target, text: changed.text });
  }
  if (changedSince(result.sent).length) return stop('Nothing changed', 'A file changed meanwhile. Try again.');
  state.uses = null;
  await applyChanges(asChanges(changes), { label: `calling ${item.name} plainly` });
  toast(count ? `${item.name} is called plainly now: ${count} call${count === 1 ? '' : 's'} on a value became ${plain}`
    + (changes.length > 1 ? ', across files. Undo takes it back from all of them.' : '.')
    : `${item.name} is called plainly now. Nothing called it on a value.`, 8000);
}

// ~ A class ~
// A class describes objects: "class Weapon { public Number Ammo = 30; public void Fire() {…} }". Code makes one with
// new Weapon(…), which runs a constructor, and uses it as weapon.Ammo and weapon.Fire(). A class can extend another
// ("class Shotgun : Weapon"): a Shotgun then has Weapon's fields and methods too, and can override the methods Weapon
// marks virtual.

const ACCESS = ['public', 'protected', 'private'];
const ACCESS_RANK = { public: 0, protected: 1, private: 2 };
// The words that make a member static (one for the whole class) or virtual (a subclass can override it).
const KINDS = ['static', 'virtual'];

/** A member's kind word: "static", "virtual", or '' for neither. */
function kindOf(member) {
  return KINDS.find(word => (member.attrs || []).includes(word)) ?? '';
}

// The words of a field's kind: static (one for the whole class), readonly (set by its starting value and the class's
// constructors only), owned (delete destroys the entity it holds) and const (a value known when the code compiles,
// with no variable).
const FIELD_WORDS = ['static', 'readonly', 'owned', 'const'];

/** A field's kind: '', "readonly", "owned", "readonly owned", "static", "static readonly" or "const". */
function fieldKindOf(field) {
  const attrs = field.attrs || [];
  return attrs.includes('const') ? 'const' : FIELD_WORDS.filter(word => attrs.includes(word)).join(' ');
}

/** The choices of a field's kind, for a drop-down. */
function fieldKindChoices(item) {
  return [['', `each ${item.name}`], ['readonly', `each ${item.name}, readonly`], ['owned', `each ${item.name}, owned`],
    ['readonly owned', `each ${item.name}, readonly, owned`], ['static', 'static'], ['static readonly', 'static, readonly'], ['const', 'const']];
}

function isAbstract(member) { return (member.attrs || []).includes('abstract'); }

/** Whether a class that extends this method's class can override it: a virtual or abstract method, or an override not
 * sealed. */
function overridable(method) {
  const attrs = method.attrs || [];
  return !method.macro && !attrs.includes('static') && !attrs.includes('sealed')
    && (attrs.includes('virtual') || attrs.includes('abstract') || attrs.includes('override'));
}

/**
 * The abstract methods a class gets and neither it nor a class between it and the method's class overrides:
 * [{ from, method }], nearest class first. None for an abstract class, which needs no body for them.
 */
function missingOverrides(item) {
  if (item.modifier === 'abstract') return [];
  const done = new Set(edits.classMethods(item).map(method => method.name + '(' + (method.params || []).map(parameter => parameter.type).join(', ') + ')'));
  const missing = [];
  for (const { name, info } of ancestors(item)) {
    if (!info) break;
    for (const method of info.methods) {
      const key = `${method.name}(${method.types})`;
      if (isAbstract(method) && !done.has(key)) missing.push({ from: name, method });
    }
    for (const method of info.methods) if (!isAbstract(method)) done.add(`${method.name}(${method.types})`);
  }
  return missing;
}

/** Who can use a member: "public", "protected" or "private", from its word or else as the compiler has it. */
function accessOf(member) {
  return (member.attrs || []).find(attr => ACCESS.includes(attr)) ?? impliedAccess(member);
}

/**
 * Who can use a member that has no word for it, as the compiler has it: a method (and a macro with parameters) is
 * public, a field (and a macro without them) private.
 */
function impliedAccess(member) {
  return member.k === 'function' ? 'public' : 'private';
}

/** The choices of who can use a member of a class, for a drop-down. */
function accessChoices(item) {
  return [['public', 'public: any code'], ['protected', `protected: ${item.name} and the classes that extend it`], ['private', `private: only ${item.name}`]];
}

/** The types a class names after ':', by name without their type arguments ("Box<String>" is Box) or namespace
 * ("Shapes.Damageable" is Damageable: the pages know classes and interfaces by their names alone). */
function inheritedNames(item) {
  return (item.inherits || []).map(text => (text ?? '').replace(/<[\s\S]*$/, '').replace(/^[\s\S]*\./, '').trim());
}

/**
 * The class a class extends, by name without its type arguments, or null. The other names after its ':' are the
 * interfaces it implements: "class Zombie : Damageable, Enemy" extends Enemy.
 */
function baseName(item) {
  return inheritedNames(item).find(name => name && !interfaceNames().has(name)) ?? null;
}

/** The interfaces a class names after ':', in order. */
function implementedNames(item) {
  return inheritedNames(item).filter(name => interfaceNames().has(name));
}

/**
 * What tells two methods with a name apart, as an interface matches a class's method to its own: the types of their
 * parameters, with their ref and in. "TakeDamage(Number)", "Heal(ref Number)".
 */
function signatureKey(name, params) {
  return name + '(' + (params || []).map(parameter => [...(parameter.attrs || []).filter(attr => attr === 'ref' || attr === 'in'),
    (parameter.type ?? '').replace(/\s+/g, '')].join(' ')).join(', ') + ')';
}

/** "in Number amount, Player target": parameters as code. */
function parametersText(params) {
  return (params || []).map(parameter => [...(parameter.attrs || []), parameter.type, parameter.name].filter(Boolean).join(' ')).join(', ');
}

/** What the class pages need to know of a class declared in a file (kept for every file read). */
function classInfo(item) {
  // k tells a method from a field, which have different access when they don't say (accessOf).
  const member = member => ({ k: member.k, name: member.name, type: member.type, attrs: member.attrs || [] });
  const inherits = inheritedNames(item);
  return {
    name: item.name,
    // "abstract", "sealed" or null: the word before 'class'.
    modifier: item.modifier ?? null,
    inherits,
    // Worked out when asked: whether a name after ':' is an interface or the class it extends can depend on a file
    // read later.
    get base() { return inherits.find(name => name && !interfaceNames().has(name)) ?? null; },
    get interfaces() { return inherits.filter(name => interfaceNames().has(name)); },
    fields: edits.classFields(item).map(member),
    properties: (item.members || []).filter(isProperty).map(propertyInfo),
    methods: edits.classMethods(item).map(method => ({
      ...member(method), ret: method.ret ?? 'void', macro: !!method.macro,
      params: parametersText(method.params), types: (method.params || []).map(parameter => parameter.type).join(', '),
      key: signatureKey(method.name, method.params),
    })),
  };
}

/** What other pages need to know of an interface declared in a file: { name, includes, methods, doc, r }. */
function interfaceInfo(item) {
  return {
    name: item.name,
    includes: inheritedNames(item).filter(Boolean),
    methods: (item.methods || []).filter(method => method.name).map(method => ({
      name: method.name, ret: method.ret ?? 'void', params: method.params || [], subroutine: method.subroutine ?? null, doc: method.doc ?? null,
    })),
    doc: item.doc ?? null,
    r: item.r,
  };
}

/** A class the folder's files declare: { path, name, base, fields, methods }, or null. The open file is looked in first. */
function classSummary(name) {
  const own = state.projectSymbols.get(state.current)?.classes?.find(info => info.name === name);
  if (own) return { ...own, path: state.current };
  for (const [path, entry] of state.projectSymbols) {
    const found = entry.classes?.find(info => info.name === name);
    if (found) return { ...found, path };
  }
  return null;
}

/** The classes a class extends, nearest first: [{ name, info }], where info is null for a class declared elsewhere. */
function ancestors(item) {
  const chain = [];
  const seen = new Set([item.name]);
  let base = baseName(item);
  while (base && !seen.has(base) && chain.length < 20) {
    seen.add(base);
    const info = classSummary(base);
    chain.push({ name: base, info });
    base = info?.base ?? null;
  }
  return chain;
}

/** The project's classes that extend a class directly. */
function subclassesOf(name) {
  const found = new Set();
  for (const entry of state.projectSymbols.values()) for (const info of entry.classes || []) if (info.base === name) found.add(info.name);
  return [...found].sort();
}

/** The names a class's methods use for its fields: its own, and those it gets from the classes it extends. */
function classFieldNames(item) {
  const names = new Set(edits.classFields(item).map(field => field.name));
  for (const { info } of ancestors(item)) for (const field of info?.fields || []) names.add(field.name);
  return names;
}

/** Why a member of a class cannot have this name, or null: another member has it, or a class it extends does. */
function memberNameProblem(item, name, ignore = null) {
  const problem = fieldNameProblem(item, name, ignore);
  if (problem) return problem;
  // A private member stays in its class, so a class that extends it can use the name.
  for (const { name: baseClass, info } of ancestors(item)) {
    if (info?.fields.some(field => field.name === name && accessOf(field) !== 'private')) return `${item.name} already gets ${name} from ${baseClass}. Pick another name.`;
    const method = info?.methods.find(other => other.name === name && accessOf(other) !== 'private');
    if (method) {
      return `${item.name} already gets ${name} from ${baseClass}.` + (overridable(method) ? ` To change what it does for a ${item.name}, use Override in the list of what ${item.name} gets from ${baseClass}.` : ' Pick another name.');
    }
  }
  return null;
}

/** Splits code at the commas that are not inside brackets: "Box<A, B> box, Number n" is two parts. The > of a method
 * type's => closes nothing: "(Number) => Number add, Number start" is two parts too. */
function splitTopLevel(code) {
  const parts = [];
  let depth = 0, start = 0;
  for (let i = 0; i < code.length; i++) {
    const char = code[i];
    if ('<([{'.includes(char)) depth++;
    else if ('>)]}'.includes(char) && !(char === '>' && code[i - 1] === '=')) depth--;
    else if (char === ',' && depth === 0) { parts.push(code.slice(start, i)); start = i + 1; }
  }
  parts.push(code.slice(start));
  return parts.map(part => part.trim());
}

/** The parameters typed for a new method or constructor: { types, problem }. Empty text is no parameters. */
function readParameters(code) {
  code = code.trim().replace(/\s+/g, ' ');
  if (!code) return { code, types: '', problem: null };
  const types = [], names = new Set();
  for (const part of splitTopLevel(code)) {
    // A type: a name (in a namespace: Shapes.Circle), maybe with type arguments, or a tuple: (Number, Vector).
    const match = /^(?:(?:in|ref) )?((?:\(.*\)|[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*(?: ?<.*>)?)(?: ?\[\])*) ([A-Za-z_]\w*)(?: ?= ?\S.*)?$/.exec(part);
    if (!match) return { code, types, problem: `"${part}" is not a parameter: write its type and then its name, such as Number amount.` };
    const problem = nameProblem(match[2]);
    if (problem) return { code, types, problem };
    if (names.has(match[2])) return { code, types, problem: `Two parameters are called ${match[2]}.` };
    names.add(match[2]);
    types.push(typeKey(match[1]));
  }
  return { code, types: types.join(', '), problem: null };
}

/**
 * A type's text the same however it is spaced, and whatever a tuple calls its values: "(Number health, Vector at)" and
 * "(Number,Vector)" are one type to the compiler, as are "Box<A, B>" and "Box<A,B>".
 */
function typeKey(type) {
  return (type || '').replace(/\s+/g, ' ')
    // A tuple's names: the word after a whole type ("Box<A, B> pair,"), but not the type after a method type's =>.
    .replace(/(?<=[\w>\])])(?<!=>) [A-Za-z_]\w*(?= ?[,)])/g, '')
    .replace(/ ?([<>\[\](),]) ?/g, '$1');
}

/** The class named `name` in the open file, as last read, with its place in the outline: { item, ordinal }. */
function classNamed(buffer, name) {
  const advanced = outlineOf(buffer).advanced;
  const ordinal = advanced.findIndex(item => item.k === 'class' && item.name === name);
  return ordinal < 0 ? null : { item: advanced[ordinal], ordinal };
}

/** The method ({ member }) or constructor ({ ctor }) of a class that holds a range, or {} when neither does. */
function blockAt(item, range) {
  const inside = block => block.r && block.body && contains(block.r, range[0], range[1]);
  const member = (item.members || []).findIndex(other => other.k === 'function' && inside(other));
  if (member >= 0) return { member };
  const ctor = (item.constructors || []).findIndex(inside);
  if (ctor >= 0) return { ctor };
  return item.destructor && inside(item.destructor) ? { dtor: 0 } : {};
}

/** Opens the method or constructor of a class that starts at an offset (one just added), else the class. */
function openBlockAt(buffer, className, offset) {
  const found = classNamed(buffer, className);
  if (!found) return;
  const [line, character] = buffer.index.position(offset);
  select({ list: 'advanced', ordinal: found.ordinal, ...blockAt(found.item, [line, character]) });
}

/** Opens a class's page, in whichever of the folder's files declares it. */
async function openClass(name) {
  const info = classSummary(name);
  if (!info) { toast(`${name} is not declared in this folder's files.`, 6000); return; }
  if (info.path !== state.current && !(await openFile(info.path))) return;
  const found = classNamed(currentBuffer(), name);
  if (found) select({ list: 'advanced', ordinal: found.ordinal });
}

/** A problem shown in a method's or constructor's row: the first, and how many more there are. */
function problemSummary(problems) {
  if (!problems?.length) return null;
  const first = problems[0];
  return span('message ' + first.severity, problems.length === 1 ? first.message : `${first.message} (and ${problems.length - 1} more: open it to see them)`);
}

function renderClass(main, buffer, item, problems) {
  // A class the parser could not read a name for (still being typed) is shown as code.
  if (!item.name || !item.nameR) return renderSealed(main, buffer, item, 'class');
  const fields = edits.classFields(item);
  const methods = edits.classMethods(item);
  const properties = (item.members || []).filter(isProperty);
  const constructors = item.constructors || [];
  const others = (item.members || []).filter(member => !fields.includes(member) && !methods.includes(member) && !properties.includes(member));
  const base = baseName(item);
  const title = state.editing === 'class-name'
    ? inlineInput({ key: 'class-name', value: item.name, label: 'Class name', onCommit: name => renameType(buffer, item, name) })
    : h('h1', { title: 'Click to rename', onclick: () => startEditing('class-name') }, 'Class: ', item.name);
  main.append(h('div', { class: 'rule-head' }, title,
    item.generics?.length ? span('badge', `<${item.generics.join(', ')}>`) : null,
    classKindSelect(buffer, item),
    base ? h('button', { type: 'button', class: 'badge badge-link', title: `Open ${base}`, onclick: () => openClass(base) }, 'extends ' + item.inherits[inheritedNames(item).indexOf(base)]) : null,
    h('span', { class: 'head-tools' },
      h('button', { type: 'button', onclick: () => showUses(buffer, item.nameR, item.name, item.name) }, 'Find uses'),
      h('button', { type: 'button', class: 'danger', onclick: () => deleteType(buffer, item, 'class') }, 'Delete class'))));
  if (item.doc) main.append(h('p', { class: 'help-doc' }, item.doc));
  const subclasses = subclassesOf(item.name);
  if (subclasses.length) {
    main.append(h('p', { class: 'muted class-note' }, 'Extended by ',
      subclasses.map((name, i) => [i ? ', ' : '', h('button', { type: 'button', class: 'link', onclick: () => openClass(name) }, name)]), '.'));
  }

  // Each problem goes to the field, constructor or method it is in.
  const rows = [
    ...fields.map((field, i) => ({ key: 'f' + i, range: field.r })),
    ...properties.map((property, i) => ({ key: 'p' + i, range: property.r })),
    ...constructors.map((ctor, i) => ({ key: 'k' + i, range: ctor.r })),
    ...(item.destructor ? [{ key: 'd', range: item.destructor.r }] : []),
    ...methods.map((method, i) => ({ key: 'm' + i, range: method.r })),
    ...implementedNames(item).map((name, i) => ({ key: 'n' + i, range: item.inheritsR?.[inheritedNames(item).indexOf(name)] ?? null })),
  ];
  const inside = problemsInside(problems, item.r);
  const assigned = assignProblems(inside, rows);
  const problemsOf = key => assigned.get(rows.find(row => row.key === key));
  revealRow(rows);
  // The class's own problems, which no row holds: what it extends, its words, the overrides it lacks.
  const ownProblems = inside.filter(problem => ![...assigned.values()].some(list => list.includes(problem)));
  if (ownProblems.length) main.append(h('div', { class: 'page-problems' }, problemMessages(ownProblems)));
  const missing = missingOverrides(item);
  if (missing.length) {
    main.append(h('p', { class: 'class-note needs-overrides' },
      `${item.name} gets ${missing.length === 1 ? 'an abstract method' : 'abstract methods'} it must override: `,
      missing.map(({ from, method }, i) => [i ? ', ' : '', span('w-fn', `${from}.${method.name}`), `(${method.params})`]), '. ',
      h('button', { type: 'button', onclick: () => addMissingOverrides(buffer, item) }, missing.length === 1 ? 'Override it' : 'Override them')));
  }
  // The interface methods each of its methods is, by their parameters: "implements Damageable".
  const implementing = new Map();
  for (const name of implementedNames(item)) {
    for (const method of interfaceMethodsOf(name)) {
      const key = signatureKey(method.name, method.params);
      implementing.set(key, [...new Set([...(implementing.get(key) || []), method.from])]);
    }
  }

  main.append(h('datalist', { id: 'class-types' }, typeChoices(buffer).map(choice => h('option', { value: choice }))));
  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `FIELDS (${fields.length})`, span('card-note', 'Type · starts as · kind · who can use it')),
    fields.length ? h('ul', { class: 'rows enum-rows class-rows' }, fields.map((field, i) => classFieldRow(buffer, item, field, i, fields.length, problemsOf('f' + i))))
      : h('p', { class: 'empty-note' }, 'No fields yet.'),
    h('button', { type: 'button', class: 'add-row', onclick: () => addClassField(buffer, item) }, '+ Add field')));

  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `PROPERTIES (${properties.length})`, span('card-note', 'Type · get · set · who can use it')),
    properties.length ? h('ul', { class: 'rows enum-rows class-rows' }, properties.map((property, i) => propertyRow(buffer, item, property, i, problemsOf('p' + i))))
      : h('p', { class: 'empty-note' }, `None. A property reads like a field, worked out when read (get), and can run actions when assigned (set).`),
    h('button', { type: 'button', class: 'add-row', onclick: () => addProperty(buffer, item) }, '+ Add property')));

  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `CONSTRUCTORS (${constructors.length})`),
    constructors.length ? h('ul', { class: 'rows enum-rows class-rows' }, constructors.map((ctor, i) => constructorRow(buffer, item, ctor, i, problemsOf('k' + i))))
      : h('p', { class: 'empty-note' }, item.modifier === 'abstract' ? 'None.' : `None: code makes a ${item.name} with new ${item.name}().`),
    h('button', { type: 'button', class: 'add-row', onclick: () => addConstructor(buffer, item) }, '+ Add constructor')));

  // What delete runs: a class's destructor and owned fields (a struct is a value, which nothing deletes).
  if (item.kind === 'class') main.append(deletedCard(buffer, item, fields, problemsOf('d')));

  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `METHODS (${methods.length})`, span('card-note', 'Gives back · kind · who can use it')),
    methods.length ? h('ul', { class: 'rows enum-rows class-rows' }, methods.map((method, i) => methodRow(buffer, item, method, i, problemsOf('m' + i),
      implementing.get(signatureKey(method.name, method.params)))))
      : h('p', { class: 'empty-note' }, 'No methods yet.'),
    h('button', { type: 'button', class: 'add-row', onclick: () => addMethod(buffer, item) }, '+ Add method')));

  renderImplements(main, buffer, item, problemsOf);
  renderInherited(main, buffer, item, methods);

  if (others.length) {
    main.append(h('section', { class: 'card' },
      h('div', { class: 'card-head' }, `OTHER MEMBERS (${others.length})`),
      h('div', { class: 'card-body' }, h('table', { class: 'table' },
        h('tr', null, h('th', null, 'Name'), h('th', null, 'Kind'), h('th', null, 'Type')),
        others.map(member => h('tr', null, h('td', null, member.name ?? ''), h('td', null, 'other'), h('td', null, typeName(member.type))))))));
    main.append(h('div', { class: 'sealed' }, h('strong', null, 'These are edited in the code.'), codeButton(buffer, item.r)));
  }

  const object = item.name[0].toLowerCase() + item.name.slice(1);
  const uses = `${object}.${fields.find(field => !(field.attrs || []).includes('static'))?.name ?? 'Field'} and ${object}.${methods[0]?.name ?? 'Method'}()`;
  main.append(h('p', { class: 'muted enum-note' },
    (item.modifier === 'abstract'
      ? `${item.name} is abstract: code doesn't make one itself, but makes the classes that extend it, and can keep any of them in a ${item.name} variable to use it as ${uses}.`
      : `Code makes a ${item.name} with new ${item.name}(…) and uses it as ${uses}.`)
    + (item.modifier === 'sealed' ? ` ${item.name} is sealed: no class can extend it.` : '')
    + ' Renaming the class or a member changes it everywhere it is used, in every file.'));
}

/** A drop-down of the class's kind: a change writes "abstract" or "sealed" before 'class', or takes it away. */
function classKindSelect(buffer, item) {
  return h('select', {
    class: 'kind class-kind', 'aria-label': `Kind of class ${item.name}`,
    title: `abstract: code makes only the classes that extend ${item.name}, which override its abstract methods · sealed: no class can extend ${item.name}`,
    onchange: event => setClassKind(buffer, item, event.target.value),
  }, [['', 'class'], ['abstract', 'abstract class'], ['sealed', 'sealed class']].map(([word, label]) =>
    h('option', { value: word, selected: word === (item.modifier ?? '') }, label)));
}

async function setClassKind(buffer, item, word) {
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); render(); return; }
  const subclasses = subclassesOf(item.name);
  if (word === 'sealed' && subclasses.length) {
    toast(`${subclasses.join(', ')} ${subclasses.length === 1 ? 'extends' : 'extend'} ${item.name}, and no class can extend a sealed one.`, 9000);
    render(); return;
  }
  const abstractMethods = edits.classMethods(item).filter(isAbstract).map(method => method.name);
  if (item.modifier === 'abstract' && abstractMethods.length) {
    toast(`${abstractMethods.join(', ')} ${abstractMethods.length === 1 ? 'is' : 'are'} abstract, and only an abstract class has abstract methods. Give ${abstractMethods.length === 1 ? 'it a body' : 'them bodies'} first, or keep ${item.name} abstract.`, 9000);
    render(); return;
  }
  const text = edits.setClassModifier(buffer.index, item, word);
  if (text === null) { toast('Could not find where to write this. Change it in the code.', 6000); render(); return; }
  const done = await changeChecked(buffer, text, `Make ${item.name} ${word ? (word === 'abstract' ? 'an abstract' : 'a sealed') + ' class' : 'a class that is neither abstract nor sealed'}?`,
    `Checking what making ${item.name} ${word || 'a plain class'} would change…`,
    word === 'abstract' ? ` Code can't make a ${item.name} itself with new ${item.name}(): it makes the classes that extend it.` : '');
  if (done) toast(word === 'abstract' ? `${item.name} is abstract: code makes the classes that extend it. Its methods can now be abstract.`
    : word === 'sealed' ? `${item.name} is sealed: no class can extend it.` : `${item.name} is neither abstract nor sealed now.`, 6000);
}

/**
 * Makes a change after checking what it breaks: when it adds errors (or the compiler could not tell), asks first, with
 * where. Resolves to whether the change was made.
 */
async function changeChecked(buffer, text, title, checking, note = '') {
  const before = openTexts();
  const check = await problemsAdded(buffer, text, checking);
  if (changedSince(before).length) { toast('A file changed while the editor was checking. Try again.', 6000); render(); return false; }
  if (!check || check.added.length) {
    const count = check?.added.length ?? 0;
    const answer = await ask({
      title,
      message: (!check ? 'The editor could not check what this would break.'
        : `This breaks ${count} place${count === 1 ? '' : 's'}: ${count === 1 ? 'it shows' : 'they show'} as errors until changed.`) + note,
      items: (check?.added || []).map(problem => `${relative(problem.file)}, line ${problem.r[0] + 1}: ${lineOf(problem.file, check.files, problem.r[0])} (${problem.message})`),
      buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: 'Change anyway', value: 'change', class: 'danger' }],
    });
    if (answer !== 'change') { render(); return false; }
  }
  if (changedSince(before).length) { toast('A file changed meanwhile. Try again.', 6000); render(); return false; }
  await applyText(buffer, text);
  return true;
}

/** Adds overrides of the abstract methods a class gets and doesn't override yet, with no actions. */
async function addMissingOverrides(buffer, item) {
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = classNamed(buffer, item.name)?.item ?? item;
  const missing = missingOverrides(fresh);
  if (!missing.length) { toast(`${item.name} overrides every abstract method it gets.`); return; }
  const stubs = missing.map(({ method }) => edits.newMethod(`${accessOf(method)} override ${method.ret} ${method.name}(${method.params})`, method.ret === 'void' ? null : startingValue(method.ret)));
  const result = edits.classAddMethod(buffer.index, fresh, stubs.join('\n\n'));
  if (!result) { toast('Could not find where the methods of this class go. Add them in the code.', 6000); return; }
  await applyText(buffer, result.text);
  if (missing.length === 1) openBlockAt(buffer, item.name, result.at);
  toast(`Added ${missing.map(({ method }) => method.name).join(', ')} to ${item.name}, with no actions yet. ${missing.length === 1 ? 'Add its actions here.' : 'Open each to add its actions.'}`, 8000);
}

/**
 * The interfaces a class implements, each with the methods it still needs, and a button to implement another. Not
 * shown in a project without interfaces, unless the class names one that is not declared.
 */
function renderImplements(main, buffer, item, problemsOf) {
  const names = implementedNames(item);
  if (!names.length && !symbols().interfaces.size) return;
  const rows = names.map((name, i) => {
    const key = 'n' + i;
    const rowProblems = problemsOf('n' + i);
    const missing = missingMethods(item.name, name);
    const count = interfaceMethodsOf(name).length;
    const position = inheritedNames(item).indexOf(name);
    return h('li', {
      class: ['row', state.activeRow === key && 'active', rowProblems && 'has-error'].filter(Boolean).join(' '),
      onclick: () => activate(key, null),
    },
    span('number', String(i + 1)),
    h('div', { class: 'enum-cells' },
      h('span', { class: 'enum-name' }, h('button', { type: 'button', class: 'link', title: `Open ${name}`, onclick: event => { event.stopPropagation(); openInterface(name); } }, name)),
      // The compiler's words when it has some (they say what is wrong with a method it has too), else what is missing.
      rowProblems ? problemMessages(rowProblems)
        : missing.length ? span('message error', 'Needs ' + missing.map(methodText).join(', ') + '.')
        : span('muted', count === 1 ? 'Has its method.' : `Has its ${count} methods.`)),
    h('span', { class: 'tools' },
      missing.length ? rowTool('Add missing methods', () => addMissingMethods(item.name, name)) : null,
      rowTool('Open', () => openInterface(name)),
      rowTool('Remove', () => removeImplemented(buffer, item, position), { class: 'danger', disabled: position < 0 })));
  });
  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `IMPLEMENTS (${names.length})`, span('card-note', `Code can keep a ${item.name} in a variable of these types and call their methods on it`)),
    rows.length ? h('ul', { class: 'rows enum-rows class-rows' }, rows) : h('p', { class: 'empty-note' }, 'No interfaces.'),
    h('button', { type: 'button', class: 'add-row', onclick: () => implementInterface(buffer, item) }, '+ Implement an interface')));
}

/** A drop-down of who can use a member: a change rewrites its public, protected or private. */
function accessSelect(buffer, item, member) {
  return h('select', {
    class: 'access', 'aria-label': `Who can use ${member.name}`,
    title: 'public: any code · protected: this class and the classes that extend it · private: only this class. Without the word, a method is public and a field private.',
    onclick: event => event.stopPropagation(),
    onchange: event => setMemberAccess(buffer, item, member, event.target.value),
  }, ACCESS.map(level => h('option', { value: level, selected: level === accessOf(member) }, level)));
}

/**
 * A drop-down of a member's kind (`choices` are [word, label]): a change adds, swaps or takes away its "static" or
 * "virtual".
 */
function kindSelect(buffer, item, member, choices) {
  return h('select', {
    class: 'kind', 'aria-label': `Kind of ${member.name}`,
    title: 'static: one for the whole class, used as ' + item.name + '.' + member.name + ' · virtual: a class that extends ' + item.name + ' can override it',
    onclick: event => event.stopPropagation(),
    onchange: event => setMemberKind(buffer, item, member, event.target.value),
  }, choices.map(([word, label]) => h('option', { value: word, selected: word === kindOf(member) }, label)));
}

/** A drop-down of a field's kind: one for each object or static, readonly or not, or const. */
function fieldKindSelect(buffer, item, field) {
  return h('select', {
    class: 'kind', 'aria-label': `Kind of ${field.name}`,
    title: `static: one for the whole class, used as ${item.name}.${field.name} · readonly: only its starting value and the constructors of ${item.name} and the classes that extend it set it`
      + ` · owned: it holds an effect, text or other entity that a create action made, and deleting the ${item.name} destroys it`
      + ` · const: a value fixed when the code compiles, which uses no variable`,
    onclick: event => event.stopPropagation(),
    onchange: event => setFieldKind(buffer, item, field, event.target.value),
  }, fieldKindChoices(item).map(([kind, label]) => h('option', { value: kind, selected: kind === fieldKindOf(field) }, label)));
}

async function setFieldKind(buffer, item, field, kind) {
  const current = fieldKindOf(field);
  if (kind === current) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); render(); return; }
  const what = `${item.name}.${field.name}`;
  if (kind === 'const' && !field.valueR) {
    toast(`A const needs its value: give ${what} a starting value first (Value), as in const Number MaxZombies = 20;`, 8000);
    render(); return;
  }
  const text = edits.setModifiers(buffer.index, field, FIELD_WORDS, kind.split(' ').filter(Boolean));
  if (text === null) { render(); return; }
  const wasStatic = current === 'const' || current.includes('static'), isStatic = kind === 'const' || kind.includes('static');
  const label = fieldKindChoices(item).find(([word]) => word === kind)?.[1] ?? kind;
  const done = await changeChecked(buffer, text, `Make ${what} ${label}?`, `Checking what making ${what} ${label} would change…`,
    (kind.includes('readonly') && !current.includes('readonly') ? ` Only its starting value and the constructors of ${item.name} and the classes that extend it can set a readonly field.` : '')
    + (kind.includes('owned') && !current.includes('owned') ? ` Deleting a ${item.name} then destroys what ${field.name} holds. Set it with a create action, such as ${field.name} = CreateEffect(…), or with null.` : '')
    + (kind === 'const' ? ' A const is a value fixed when the code compiles: nothing can set it, and its value can use only numbers, text, enums and other consts.' : '')
    + (isStatic && !wasStatic ? ` Code uses it through the class (${what}), not through one ${item.name}.` : '')
    + (wasStatic && !isStatic ? ` Code then uses ${field.name} through one ${item.name}, not through the class.` : ''));
  if (!done) return;
  if (kind === 'const') toast(`${what} is const: code uses its value as ${what}, and it takes no variable.`, 6000);
  else if (kind.includes('owned') && !current.includes('owned')) toast(`${what} is owned: deleting a ${item.name} destroys what it holds.`, 6000);
  else if (kind.includes('readonly')) toast(`${what} is readonly: only its starting value and the constructors of ${item.name} and the classes that extend it set it.`, 6000);
}

/** A drop-down of an override's kind: an override, or a sealed one that no class past this one can override again. */
function overrideKindSelect(buffer, item, method) {
  const sealed = (method.attrs || []).includes('sealed');
  return h('select', {
    class: 'kind', 'aria-label': `Kind of ${method.name}`,
    title: `sealed: the classes that extend ${item.name} can't override ${method.name} again`,
    onclick: event => event.stopPropagation(),
    onchange: event => setOverrideSealed(buffer, item, method, event.target.value === 'sealed'),
  }, [['', 'override'], ['sealed', 'sealed override']].map(([word, label]) => h('option', { value: word, selected: (word === 'sealed') === sealed }, label)));
}

async function setOverrideSealed(buffer, item, method, sealed) {
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); render(); return; }
  const text = edits.setModifiers(buffer.index, method, ['sealed'], sealed ? ['sealed'] : []);
  if (text === null) { render(); return; }
  const what = `${item.name}.${method.name}`;
  const done = await changeChecked(buffer, text, sealed ? `Seal ${what}?` : `Unseal ${what}?`, `Checking what ${sealed ? 'sealing' : 'unsealing'} ${what} would change…`,
    sealed ? ` The classes that extend ${item.name} can't override ${method.name} again.` : '');
  if (done) toast(sealed ? `${what} is sealed: the classes that extend ${item.name} can't override it again.` : `The classes that extend ${item.name} can override ${method.name} again.`, 6000);
}

/** A row's buttons. They act on the row without selecting it first. */
function rowTool(label, action, extra = {}) {
  return h('button', { type: 'button', ...extra, onclick: event => { event.stopPropagation(); action(); } }, label);
}

function classFieldRow(buffer, item, field, i, count, rowProblems) {
  const key = 'f' + i;
  const nameCell = state.editing === 'class-field:' + i
    ? inlineInput({ key: 'class-field:' + i, value: field.name, label: 'Field name', onCommit: name => renameClassMember(buffer, item, field, name) })
    : h('span', { class: 'w-var', ondblclick: () => startEditing('class-field:' + i) }, field.name);
  const typeCell = state.editing === 'class-type:' + i
    ? inlineInput({ key: 'class-type:' + i, value: buffer.index.slice(field.typeR), label: 'Field type', list: 'class-types',
        onCommit: type => setStructFieldType(buffer, field, type) })
    : h('span', { class: 'w-type', ondblclick: () => field.typeR && startEditing('class-type:' + i) }, typeName(field.type));
  const valueCell = state.editing === 'class-value:' + i
    ? inlineInput({ key: 'class-value:' + i, value: field.valueR ? buffer.index.slice(field.valueR) : '', label: 'Starting value',
        placeholder: 'Empty: no starting value', onCommit: code => setClassFieldValue(buffer, field, code) })
    : h('span', { class: 'starts-as', ondblclick: () => startEditing('class-value:' + i) },
        field.value ? expressionWords(field.value, context(buffer)) : span('w-default', '—'));
  return h('li', {
    class: ['row', state.activeRow === key && 'active', rowProblems && 'has-error'].filter(Boolean).join(' '),
    onclick: () => activate(key, null),
  },
  span('number', String(i + 1)),
  h('div', { class: 'enum-cells' },
    h('span', { class: 'enum-name' }, field.cm ? span('comment', field.cm) : null, nameCell),
    h('span', { class: 'member-type' }, typeCell),
    h('span', { class: 'member-value' }, valueCell),
    fieldKindSelect(buffer, item, field),
    accessSelect(buffer, item, field),
    problemMessages(rowProblems)),
  h('span', { class: 'tools' },
    rowTool('Rename', () => startEditing('class-field:' + i)),
    rowTool('Type', () => startEditing('class-type:' + i), { disabled: !field.typeR }),
    rowTool('Value', () => startEditing('class-value:' + i)),
    rowTool('↑', () => moveClassField(buffer, item, i, -1), { title: 'Move up', 'aria-label': 'Move up', disabled: i === 0 }),
    rowTool('↓', () => moveClassField(buffer, item, i, 1), { title: 'Move down', 'aria-label': 'Move down', disabled: i === count - 1 }),
    rowTool('Uses', () => showUses(buffer, field.nameR, field.name, `${item.name}.${field.name}`)),
    rowTool('Delete', () => deleteClassField(buffer, item, i), { class: 'danger' })));
}

/**
 * A property: its name, type, get (the value worked out when it is read) and set (whether assigning it runs actions,
 * and who can). "Open set" opens the set's actions; a macro without parameters is a property with a get only.
 */
function propertyRow(buffer, item, property, i, rowProblems) {
  const key = 'p' + i;
  const memberIndex = item.members.indexOf(property);
  const set = property.property?.setR ? property.property : null;
  const openSet = () => select({ list: 'advanced', ordinal: state.open.ordinal, member: memberIndex, set: true });
  const nameCell = state.editing === 'class-property:' + i
    ? inlineInput({ key: 'class-property:' + i, value: property.name, label: 'Property name', onCommit: name => renameClassMember(buffer, item, property, name) })
    : h('span', { class: 'w-var', ondblclick: set ? openSet : () => startEditing('class-property:' + i), title: set ? 'Double-click to open its set' : null }, property.name);
  const tags = (property.attrs || []).filter(attr => !ACCESS.includes(attr));
  if (!property.property) tags.push('macro');
  if (set?.subroutine) tags.push(`subroutine "${set.subroutine}"`);
  return h('li', {
    class: ['row', state.activeRow === key && 'active', rowProblems && 'has-error'].filter(Boolean).join(' '),
    onclick: () => activate(key, null),
  },
  span('number', String(i + 1)),
  h('div', { class: 'enum-cells' },
    h('span', { class: 'enum-name' }, property.cm ? span('comment', property.cm) : null, nameCell, tags.map(tag => span('member-tag', tag))),
    h('span', { class: 'member-type' }, span('w-type', typeName(property.type))),
    h('span', { class: 'member-value' }, span('muted', 'get '), property.value ? expressionWords(property.value, classContext(buffer, item)) : span('w-missing', '?')),
    h('span', { class: 'member-set' }, set ? ['set', set.setAccess ? span('access-text', ` (${set.setAccess})`) : null] : span('muted', 'no set')),
    accessSelect(buffer, item, property),
    problemSummary(rowProblems)),
  h('span', { class: 'tools' },
    set ? rowTool('Open set', openSet) : null,
    rowTool('Rename', () => startEditing('class-property:' + i)),
    rowTool('Uses', () => showUses(buffer, property.nameR, property.name, `${item.name}.${property.name}`)),
    rowTool('Delete', () => deleteMethod(buffer, item, property), { class: 'danger' })));
}

/** The context code inside a class is read in: its fields are its own, not global variables. */
function classContext(buffer, item) {
  const types = new Map(symbols().classFields.get(item.name) || []);
  return context(buffer, classFieldNames(item), { types, thisClass: item.name });
}

function constructorRow(buffer, item, ctor, i, rowProblems) {
  const key = 'k' + i;
  const open = () => select({ list: 'advanced', ordinal: state.open.ordinal, ctor: i });
  return h('li', {
    class: ['row', state.activeRow === key && 'active', rowProblems && 'has-error'].filter(Boolean).join(' '),
    onclick: () => activate(key, null),
  },
  span('number', String(i + 1)),
  h('div', { class: 'enum-cells' },
    h('span', { class: 'enum-name', ondblclick: open, title: 'Double-click to open' },
      span('w-fn', `new ${item.name}`), '(', span('w-arg-name', parametersText(ctor.params)), ')',
      ctor.subroutine ? span('member-tag', `subroutine "${ctor.subroutine}"`) : null),
    problemSummary(rowProblems)),
  h('span', { class: 'tools' },
    rowTool('Open', open),
    rowTool('Uses', () => showUses(buffer, ctor.keyR, 'constructor', `new ${item.name}(${parametersText(ctor.params)})`)),
    rowTool('Delete', () => deleteConstructor(buffer, item, i), { class: 'danger' })));
}

function methodRow(buffer, item, method, i, rowProblems, interfaces = null) {
  const key = 'm' + i;
  const memberIndex = item.members.indexOf(method);
  const open = () => select({ list: 'advanced', ordinal: state.open.ordinal, member: memberIndex });
  const overrides = (method.attrs || []).includes('override');
  // An abstract method has no actions to open: the classes that extend its class give theirs.
  const abstract = isAbstract(method);
  const tags = (method.attrs || []).filter(attr => !ACCESS.includes(attr) && !KINDS.includes(attr) && !['override', 'abstract', 'sealed'].includes(attr));
  if (method.macro) tags.push('macro');
  if (method.subroutine) tags.push(`subroutine "${method.subroutine}"`);
  if (interfaces?.length) tags.push('implements ' + interfaces.join(', '));
  const nameCell = state.editing === 'class-method:' + i
    ? inlineInput({ key: 'class-method:' + i, value: method.name, label: 'Method name', onCommit: name => renameClassMember(buffer, item, method, name) })
    : abstract ? h('span', { class: 'w-fn', title: `Abstract: each class that extends ${item.name} gives its actions` }, method.name)
    : h('span', { class: 'w-fn', ondblclick: open, title: 'Double-click to open' }, method.name);
  return h('li', {
    class: ['row', state.activeRow === key && 'active', rowProblems && 'has-error'].filter(Boolean).join(' '),
    onclick: () => activate(key, null),
  },
  span('number', String(i + 1)),
  h('div', { class: 'enum-cells' },
    h('span', { class: 'enum-name' }, method.doc ? span('comment', method.doc) : null, nameCell, '(', span('w-arg-name', parametersText(method.params)), ')',
      tags.map(tag => span('member-tag', tag))),
    h('span', { class: 'member-type' }, span('w-type', method.ret ?? 'void')),
    // An override takes its kind from the method it overrides, and can be sealed.
    abstract ? span('access-text kind-text', 'abstract')
      : overrides ? overrideKindSelect(buffer, item, method)
      : kindSelect(buffer, item, method, [['', 'normal'], ['virtual', 'virtual'], ['static', 'static']]),
    accessSelect(buffer, item, method),
    problemSummary(rowProblems)),
  h('span', { class: 'tools' },
    abstract ? null : rowTool('Open', open),
    rowTool('Rename', () => startEditing('class-method:' + i)),
    rowTool('Uses', () => showUses(buffer, method.nameR, method.name, `${item.name}.${method.name}`, { except: method.nameR })),
    rowTool('Delete', () => deleteMethod(buffer, item, method), { class: 'danger' })));
}

/** What a class gets from the classes it extends, with Override for the methods it can override. */
function renderInherited(main, buffer, item, methods) {
  const overridden = new Set(methods.map(method => method.name + '(' + (method.params || []).map(parameter => parameter.type).join(', ') + ')'));
  const needed = new Set(missingOverrides(item).map(({ from, method }) => `${from}.${method.name}(${method.types})`));
  // The methods a nearer class sealed: no class past it can override them again.
  const sealed = new Set();
  for (const { name, info } of ancestors(item)) {
    if (!info) {
      main.append(h('p', { class: 'muted class-note' }, `${name} is not declared in this folder's files, so what ${item.name} gets from it is not listed here.`));
      return;
    }
    const fieldRows = info.fields.map(field => h('li', { class: 'row' },
      h('div', { class: 'enum-cells' },
        h('span', { class: 'enum-name' }, span('w-var', field.name), field.attrs.includes('static') ? span('member-tag', 'static') : null),
        h('span', { class: 'member-type' }, span('w-type', typeName(field.type))),
        span('access-text', accessOf(field)))));
    const methodRows = info.methods.map(method => {
      const key = `${method.name}(${method.types})`;
      const canOverride = overridable(method) && !sealed.has(key);
      const done = overridden.has(key);
      const needs = needed.has(`${name}.${key}`);
      return h('li', { class: 'row' + (needs ? ' needs-override' : '') },
        h('div', { class: 'enum-cells' },
          h('span', { class: 'enum-name' }, span('w-fn', method.name), '(', span('w-arg-name', method.params), ')',
            method.attrs.filter(attr => !ACCESS.includes(attr)).map(attr => span('member-tag', attr)), method.macro ? span('member-tag', 'macro') : null,
            done ? span('member-tag on', `overridden in ${item.name}`) : null,
            needs ? span('member-tag warn', `${item.name} must override it`) : null,
            sealed.has(key) && !done ? span('member-tag', 'sealed further down') : null),
          h('span', { class: 'member-type' }, span('w-type', method.ret)),
          span('access-text', accessOf(method))),
        canOverride && !done ? h('span', { class: 'tools' }, rowTool('Override', () => overrideMethod(buffer, item, method))) : null);
    });
    main.append(h('section', { class: 'card inherited' },
      h('div', { class: 'card-head' }, `FROM ${name} (${info.fields.length + info.methods.length})`,
        h('button', { type: 'button', class: 'link card-link', onclick: () => openClass(name) }, 'Open ' + name)),
      fieldRows.length || methodRows.length ? h('ul', { class: 'rows enum-rows class-rows' }, fieldRows, methodRows)
        : h('p', { class: 'empty-note' }, `${name} has no fields or methods.`)));
    for (const method of info.methods) if (method.attrs.includes('sealed')) sealed.add(`${method.name}(${method.types})`);
  }
}

async function renameType(buffer, item, name) {
  name = name.trim();
  if (name && name !== item.name && typeNames(buffer).has(name)) {
    toast(`There is already a type called ${name}. Pick another name.`, 6000);
    render();
    return;
  }
  await renameSymbol(buffer, item.nameR, item.name, name, item.name);
}

async function renameClassMember(buffer, item, member, name) {
  name = name.trim();
  if (name && name !== member.name) {
    const problem = memberNameProblem(item, name, member);
    if (problem) { toast(problem, 8000); render(); return; }
  }
  await renameSymbol(buffer, member.nameR, member.name, name, `${item.name}.${member.name}`);
}

async function setClassFieldValue(buffer, field, code) {
  code = code.trim().replace(/\s*\n\s*/g, ' ');
  if (code.includes(';')) { toast('A starting value is one value, such as 30 or Vector(0, 0, 0), without ";".', 6000); render(); return; }
  const text = edits.setFieldValue(buffer.index, field, code);
  if (text === null) { render(); return; }
  await applyText(buffer, text);
}

/** The text of a line of a file: the editor's copy, else the text the compiler's answer brought. */
function lineOf(path, files, line) {
  const text = state.buffers.get(path)?.text ?? files?.[path]?.text;
  return text?.split(/\r?\n/)[line]?.trim() ?? '';
}

async function setMemberAccess(buffer, item, member, access) {
  const what = `${item.name}.${member.name}`;
  const current = accessOf(member);
  if (access === current) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); render(); return; }
  const text = edits.setAccess(buffer.index, member, access, impliedAccess(member));
  if (text === null) { render(); return; }
  if (ACCESS_RANK[access] > ACCESS_RANK[current]) {
    // Fewer places may use it now: the compiler says which uses that breaks.
    const before = openTexts();
    const result = await diagnoseWith(buffer, text, `Checking where ${what} is used…`);
    if (changedSince(before).length) { toast('A file changed while the editor was checking. Try again.', 6000); render(); return; }
    const label = /^'(.*)' is inaccessable due to its access level\.$/;
    const breaks = (result?.diagnostics || []).filter(problem => {
      const found = label.exec(problem.message);
      return found && new RegExp(`(^|\\W)${member.name}(\\W|$)`).test(found[1]);
    });
    if (!result || breaks.length) {
      const who = access === 'protected' ? `${item.name} and the classes that extend it` : item.name;
      const answer = await ask({
        title: `Make ${what} ${access}?`,
        message: !result ? `The editor could not check where ${what} is used: code outside ${who} that uses it would show errors.`
          : `Code outside ${who} uses it in ${breaks.length} place${breaks.length === 1 ? '' : 's'}. Making it ${access} breaks ${breaks.length === 1 ? 'that place' : 'them'}: they show as errors until changed.`,
        items: breaks.map(problem => `${relative(problem.file)}, line ${problem.r[0] + 1}: ${lineOf(problem.file, result.files, problem.r[0])}`),
        buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: `Make it ${access} anyway`, value: 'change', class: 'danger' }],
      });
      if (answer !== 'change') { render(); return; }
    }
    if (changedSince(before).length) { toast('A file changed meanwhile. Try again.', 6000); render(); return; }
  }
  await applyText(buffer, text);
}

/**
 * The errors `text` (in place of the file's text) would add, in every mode that uses the file: { added, files }, or
 * null when the compiler could not tell. Errors already there are left out.
 */
async function problemsAdded(buffer, text, message) {
  const now = await diagnoseWith(buffer, buffer.text, message);
  const then = now && await diagnoseWith(buffer, text, message);
  if (!now || !then) return null;
  const key = problem => problem.file + '\n' + problem.message;
  const counts = new Map();
  for (const problem of now.diagnostics) if (problem.severity === 'error') counts.set(key(problem), (counts.get(key(problem)) ?? 0) + 1);
  const added = [];
  for (const problem of then.diagnostics) {
    if (problem.severity !== 'error') continue;
    const left = counts.get(key(problem)) ?? 0;
    if (left > 0) counts.set(key(problem), left - 1);
    else added.push(problem);
  }
  return { added, files: { ...now.files, ...then.files } };
}

async function setMemberKind(buffer, item, member, kind) {
  const current = kindOf(member);
  if (kind === current) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); render(); return; }
  const text = edits.setKindWord(buffer.index, member, current || null, kind || null);
  if (text === null) { render(); return; }
  const what = `${item.name}.${member.name}`;
  const becomes = kind || (member.k === 'var' ? `one for each ${item.name}` : 'a normal method');
  const before = openTexts();
  const check = await problemsAdded(buffer, text, `Checking what making ${what} ${kind || 'normal'} would change…`);
  if (changedSince(before).length) { toast('A file changed while the editor was checking. Try again.', 6000); render(); return; }
  if (!check || check.added.length) {
    const count = check?.added.length ?? 0;
    const answer = await ask({
      title: `Make ${what} ${becomes}?`,
      message: !check ? 'The editor could not check what this would break.'
        : `This breaks ${count} place${count === 1 ? '' : 's'}: ${count === 1 ? 'it shows' : 'they show'} as errors until changed.`
          + (kind === 'static' ? ` Code uses a static member through the class (${what}), not through one ${item.name}.` : '')
          + (current === 'static' ? ` Code then uses ${member.name} through one ${item.name}, not through the class.` : '')
          + (current === 'virtual' ? ` Methods that override ${member.name} need it to stay virtual.` : ''),
      items: (check?.added || []).map(problem => `${relative(problem.file)}, line ${problem.r[0] + 1}: ${lineOf(problem.file, check.files, problem.r[0])} (${problem.message})`),
      buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: 'Change anyway', value: 'change', class: 'danger' }],
    });
    if (answer !== 'change') { render(); return; }
  }
  if (changedSince(before).length) { toast('A file changed meanwhile. Try again.', 6000); render(); return; }
  await applyText(buffer, text);
}

async function moveClassField(buffer, item, i, direction) {
  const fields = edits.classFields(item);
  const j = i + direction;
  if (j < 0 || j >= fields.length) return;
  const text = edits.classMoveField(buffer.index, item, i, direction);
  if (!text) { toast('These fields share a line. Move them in the code.', 6000); return; }
  state.activeRow = 'f' + j;
  await applyText(buffer, text);
}

/**
 * Asks before deleting something, listing where it is used (from findUses). `note` adds what else happens.
 * Resolves to true when the user confirms.
 */
async function confirmDelete(title, result, uses, note = '') {
  const message = [
    !result.found ? USES_UNKNOWN
      : uses.length ? `It is used in ${uses.length} place${uses.length === 1 ? '' : 's'}. Deleting it breaks ${uses.length === 1 ? 'that place' : 'them'}: they show as errors until changed.`
      : 'Nothing uses it.',
    note,
  ].filter(Boolean).join(' ');
  const answer = await ask({ title, message, items: uses.map(describeUse),
    buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: uses.length || !result.found ? 'Delete anyway' : 'Delete', value: 'delete', class: 'danger' }] });
  return answer === 'delete';
}

async function deleteClassField(buffer, item, i) {
  const field = edits.classFields(item)[i];
  const before = buffer.text;
  const result = await findUses(buffer, field.nameR, field.name);
  if (!(await confirmDelete(`Delete ${item.name}.${field.name}?`, result, usesOnly(result)))) { render(); return; }
  if (buffer.text !== before) { toast('The file changed meanwhile. Try again.'); return; }
  state.activeRow = null;
  await applyText(buffer, edits.applyEdits(buffer.text, [edits.classFieldRemoval(buffer.index, field)]));
  toast(`Deleted ${item.name}.${field.name}. Undo brings it back.`);
}

async function deleteMethod(buffer, item, method) {
  const what = `${item.name}.${method.name}`;
  const before = buffer.text;
  let confirmed;
  if ((method.attrs || []).includes('override')) {
    // Its uses are the uses of the method it overrides, which keep working without it.
    confirmed = (await ask({
      title: `Delete ${what}?`,
      message: `It overrides the ${method.name} of the class ${item.name} extends. Without it, a ${item.name} runs that ${method.name} instead, so no code breaks.`,
      buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: 'Delete', value: 'delete', class: 'danger' }],
    })) === 'delete';
  } else {
    const result = await findUses(buffer, method.nameR, method.name);
    const uses = usesOnly(result);
    const overrides = uses.filter(link => /\boverride\b/.test(link.line)).length;
    confirmed = await confirmDelete(`Delete ${what}?`, result, uses,
      overrides ? `${overrides === 1 ? 'One class overrides' : `${overrides} classes override`} it: ${overrides === 1 ? 'that override breaks' : 'those overrides break'} too.` : '');
  }
  if (!confirmed) { render(); return; }
  if (buffer.text !== before) { toast('The file changed meanwhile. Try again.'); return; }
  state.activeRow = null;
  await applyText(buffer, edits.deleteMember(buffer.index, method));
  toast(`Deleted ${what}. Undo brings it back.`);
}

// ~ When deleted (Destructors.cs) ~
// delete runs a class's destructor while the object's fields can still be read, then destroys what its owned fields
// hold (an effect, a text...), then the class it extends does the same.

/** What the compile learned an owned field holds: { kind: "an effect", destroy: "Destroy Effect" }, with null values
 * when no create action sets it; undefined before a compile. */
function ownedInfo(item, field) {
  return state.compile?.owned?.[`${wholeItemName(item)}.${field.name}`];
}

/** When delete runs the destructor, and what follows: on the class's page, or on the destructor's. */
function deletedNote(item, onDestructor) {
  const base = baseName(item);
  const then = `then what its owned fields hold is destroyed${base ? `, then ${base} does what it does when deleted` : ''}.`;
  return onDestructor
    ? `These actions run when code deletes a ${item.name} (delete ${lowerFirst(item.name)};), or an object of a class that extends it, while its fields can still be read: ${then}`
    : `When code deletes a ${item.name} (delete ${lowerFirst(item.name)};), its destructor runs first, while its fields can still be read, ${then} A class that extends ${item.name} does its own first.`;
}

function lowerFirst(name) {
  return name ? name[0].toLowerCase() + name.slice(1) : name;
}

/** The card of what delete runs for a class's objects: its destructor and its owned fields' destroy actions. */
function deletedCard(buffer, item, fields, rowProblems) {
  const owned = fields.filter(field => (field.attrs || []).includes('owned'));
  const destructor = item.destructor;
  const base = baseName(item);
  const rows = [destructor ? destructorRow(buffer, item, destructor, rowProblems) : null, ...owned.map((field, i) => ownedRow(item, field, i + (destructor ? 2 : 1)))].filter(Boolean);
  const how = 'A destructor runs actions when it is deleted; an owned field\'s entity is destroyed.';
  return h('section', { class: 'card deleted-card' },
    h('div', { class: 'card-head' }, 'WHEN DELETED', span('card-note', 'What delete runs, in order')),
    rows.length ? h('ul', { class: 'rows enum-rows class-rows' }, rows)
      // A class that extends another still runs what that one does when deleted.
      : h('p', { class: 'empty-note' }, base
        ? `Nothing of its own: deleting a ${item.name} does what ${base} does when deleted. ${how}`
        : `Nothing: delete frees the ${item.name}, and the effects and texts it made stay. ${how}`),
    rows.length ? h('p', { class: 'muted class-note' }, deletedNote(item, false)) : null,
    destructor ? null : h('button', { type: 'button', class: 'add-row', onclick: () => addDestructor(buffer, item) }, '+ Add destructor'));
}

function destructorRow(buffer, item, destructor, rowProblems) {
  const open = () => select({ list: 'advanced', ordinal: state.open.ordinal, dtor: 0 });
  const count = destructor.body?.body?.length ?? 0;
  return h('li', {
    class: ['row', 'destructor-row', state.activeRow === 'd' && 'active', rowProblems && 'has-error'].filter(Boolean).join(' '),
    onclick: () => activate('d', null),
  },
  span('number', '1'),
  h('div', { class: 'enum-cells' },
    h('span', { class: 'enum-name', ondblclick: open, title: 'Double-click to open' },
      span('w-fn', 'destructor'), '()',
      destructor.subroutine ? span('member-tag', `subroutine "${destructor.subroutine}"`) : null,
      span('member-tag', count === 1 ? '1 action' : `${count} actions`)),
    problemSummary(rowProblems)),
  h('span', { class: 'tools' },
    rowTool('Open', open),
    rowTool('Delete', () => deleteDestructor(buffer, item), { class: 'danger' })));
}

/** An owned field, as delete destroys it: "Destroy Effect(glow)", with what it holds. */
function ownedRow(item, field, number) {
  const info = ownedInfo(item, field);
  const holds = info === undefined ? span('member-tag', 'compiling…')
    : info.kind ? span('member-tag', `holds ${info.kind}`)
    : h('span', { class: 'member-tag warn owned-unset', title: `Set it with one, such as ${field.name} = CreateEffect(…): delete then destroys what it holds.` }, 'no create action sets it yet');
  return h('li', { class: 'row owned-row' },
    span('number', String(number)),
    h('div', { class: 'enum-cells' },
      h('span', { class: 'enum-name' }, span('w-fn', info?.destroy ?? 'Destroy'), '(', span('w-var', field.name), ')', holds)));
}

async function addDestructor(buffer, item) {
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = classNamed(buffer, item.name)?.item ?? item;
  if (fresh.destructor) { toast(`${item.name} already has a destructor.`); return; }
  const result = edits.classAddDestructor(buffer.index, fresh, edits.newMethod('destructor()'));
  if (!result) { toast('Could not find where the destructor of this class goes. Add it in the code.', 6000); return; }
  await applyText(buffer, result.text);
  openBlockAt(buffer, item.name, result.at);
  toast(`Added a destructor to ${item.name}: delete runs its actions. Add them here.`);
}

async function deleteDestructor(buffer, item) {
  const destructor = item.destructor;
  const before = buffer.text;
  const answer = await ask({
    title: `Delete the destructor of ${item.name}?`,
    message: `delete then runs no actions of its own for a ${item.name}. What its owned fields hold is still destroyed.`,
    buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: 'Delete', value: 'delete', class: 'danger' }] });
  if (answer !== 'delete') { render(); return; }
  if (buffer.text !== before) { toast('The file changed meanwhile. Try again.'); return; }
  state.activeRow = null;
  await applyText(buffer, edits.deleteMember(buffer.index, destructor));
  toast(`Deleted the destructor. Undo brings it back.`);
}

async function deleteConstructor(buffer, item, i) {
  const ctor = item.constructors[i];
  const before = buffer.text;
  const result = await findUses(buffer, ctor.keyR, `new ${item.name}`);
  const last = item.constructors.length === 1;
  if (!(await confirmDelete(`Delete the constructor new ${item.name}(${parametersText(ctor.params)})?`, result, usesOnly(result),
    last ? `Without a constructor, code makes a ${item.name} with new ${item.name}().` : ''))) { render(); return; }
  if (buffer.text !== before) { toast('The file changed meanwhile. Try again.'); return; }
  state.activeRow = null;
  await applyText(buffer, edits.deleteMember(buffer.index, ctor));
  toast(`Deleted the constructor. Undo brings it back.`);
}

async function addClassField(buffer, item) {
  const answer = await askFields({
    title: `Add a field to ${item.name}`,
    message: `Each ${item.name} keeps its own value of a field. A static field is one value for the whole class instead, used as ${item.name}.Name.`,
    okLabel: 'Add field',
    fields: [
      { key: 'name', label: 'Name', placeholder: 'Ammo' },
      { key: 'type', label: 'Type', value: 'Number', list: typeChoices(buffer) },
      { key: 'value', label: 'Starts as (optional)', placeholder: 'Empty: no starting value' },
      { key: 'access', label: 'Who can use it', value: 'public', choices: accessChoices(item) },
      { key: 'static', label: `Static: one value for the whole class, not one per ${item.name}`, checkbox: true },
    ],
    check: ({ name, type, value }) => (name.trim() ? memberNameProblem(item, name.trim()) : 'Give the field a name.') ?? typeProblem(type.trim())
      ?? (value.includes(';') ? 'A starting value is one value, such as 30, without ";".' : null),
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = classNamed(buffer, item.name)?.item ?? item;
  const name = answer.name.trim(), value = answer.value.trim().replace(/\s*\n\s*/g, ' ');
  const code = `${answer.access} ${answer.static ? 'static ' : ''}${answer.type.trim()} ${name}${value ? ' = ' + value : ''};`;
  const result = edits.classAddField(buffer.index, fresh, code);
  if (!result) { toast('Could not find where the fields of this class go. Add the field in the code.', 6000); return; }
  await applyText(buffer, result.text);
  const added = classNamed(buffer, item.name);
  if (added) {
    const [line, character] = buffer.index.position(result.at);
    const i = edits.classFields(added.item).findIndex(field => contains(field.r, line, character));
    if (i >= 0) { state.activeRow = 'f' + i; render(); }
  }
  toast(`Added ${item.name}.${name}.`);
}

async function addMethod(buffer, item) {
  const object = item.name[0].toLowerCase() + item.name.slice(1);
  const answer = await askFields({
    title: `Add a method to ${item.name}`,
    message: `A method is actions a ${item.name} can run: code runs it as ${object}.Name(…). Add its actions on its page, like a subroutine's.`,
    okLabel: 'Add method',
    fields: [
      { key: 'name', label: 'Name', placeholder: 'Reload' },
      { key: 'params', label: 'Parameters (optional)', placeholder: 'Number amount, Player target' },
      { key: 'returns', label: 'Gives back (void: nothing)', value: 'void', list: ['void', ...typeChoices(buffer)] },
      { key: 'access', label: 'Who can use it', value: 'public', choices: accessChoices(item) },
      { key: 'kind', label: 'Kind', value: '', choices: [
        ['', `Normal: runs for one ${item.name}`],
        ['virtual', `Virtual: classes that extend ${item.name} can override it`],
        ['static', `Static: runs for the whole class, as ${item.name}.Name()`],
        // Only an abstract class has abstract methods.
        ...(item.modifier === 'abstract' ? [['abstract', `Abstract: no actions here; each class that extends ${item.name} gives its own`]] : []),
      ] },
    ],
    check: ({ name, params, returns, access, kind }) => (name.trim() ? memberNameProblem(item, name.trim()) : 'Give the method a name.')
      ?? readParameters(params).problem ?? (returns.trim() === 'void' || !returns.trim() ? null : typeProblem(returns.trim()))
      ?? (kind === 'abstract' && access === 'private' ? `The classes that extend ${item.name} must see an abstract method: make it public or protected.` : null),
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = classNamed(buffer, item.name)?.item ?? item;
  const name = answer.name.trim(), returns = answer.returns.trim() || 'void';
  const head = `${answer.access} ${answer.kind ? answer.kind + ' ' : ''}${returns} ${name}(${readParameters(answer.params).code})`;
  const abstract = answer.kind === 'abstract';
  const result = edits.classAddMethod(buffer.index, fresh, abstract ? head + ';' : edits.newMethod(head, returns === 'void' ? null : startingValue(returns)));
  if (!result) { toast('Could not find where the methods of this class go. Add the method in the code.', 6000); return; }
  await applyText(buffer, result.text);
  if (abstract) {
    const subclasses = subclassesOf(item.name);
    toast(`Added abstract ${item.name}.${name}. ${subclasses.length ? `${subclasses.join(', ')} must override it: their pages have Override them.` : `Each class that extends ${item.name} overrides it.`}`, 8000);
    return;
  }
  openBlockAt(buffer, item.name, result.at);
  toast(`Added ${item.name}.${name}. Add its actions here.`);
}

async function addProperty(buffer, item) {
  const fieldFor = name => name ? name[0].toLowerCase() + name.slice(1) : '';
  const answer = await askFields({
    title: `Add a property to ${item.name}`,
    message: `A property reads like a field, and assigning it runs its set: actions that can check the new value, or do more (a health that stays from 0 to 100, a score that updates a HUD). It keeps its value in a field.`,
    okLabel: 'Add property',
    fields: [
      { key: 'name', label: 'Name', placeholder: 'Health' },
      { key: 'type', label: 'Type', value: 'Number', list: typeChoices(buffer) },
      { key: 'field', label: 'Keeps its value in the field (empty: the name, lowercase)', placeholder: 'health' },
      { key: 'access', label: 'Who can use it', value: 'public', choices: accessChoices(item) },
      { key: 'setAccess', label: 'Who can assign it', value: '', choices: [['', 'Whoever can use it'],
        ['protected', `protected: ${item.name} and the classes that extend it`], ['private', `private: only ${item.name}`]] },
    ],
    check: ({ name, type, field }) => {
      name = name.trim();
      if (!name) return 'Give the property a name.';
      const problem = memberNameProblem(item, name) ?? typeProblem(type.trim());
      if (problem) return problem;
      const fieldName = field.trim() || fieldFor(name);
      if (fieldName === name) return `The field needs a name of its own, such as ${fieldFor(name) !== name ? fieldFor(name) : '_' + name}.`;
      const own = edits.classFields(item).find(other => other.name === fieldName);
      if (own) return own.type && own.type !== type.trim() ? `${item.name} has a field ${fieldName} of type ${own.type}: give the property that type, or another field.` : null;
      return nameProblem(fieldName) ?? memberNameProblem(item, fieldName);
    },
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = classNamed(buffer, item.name)?.item ?? item;
  const name = answer.name.trim(), type = answer.type.trim();
  const fieldName = answer.field.trim() || fieldFor(name);
  const head = `${answer.access} ${type} ${name}`;
  const result = edits.classAddProperty(buffer.index, fresh, edits.newProperty(head, fieldName, answer.setAccess));
  if (!result) { toast('Could not find where the properties of this class go. Add the property in the code.', 6000); return; }
  let text = result.text;
  // A new field, with the others: both edits are worked out on the file as it is, then made together (one undo).
  const needsField = !edits.classFields(fresh).some(field => field.name === fieldName);
  if (needsField) {
    const added = edits.classAddField(buffer.index, fresh, `${type} ${fieldName};`);
    if (!added) { toast('Could not find where the fields of this class go. Add the property in the code.', 6000); return; }
    const original = buffer.text;
    text = edits.applyEdits(original, [edits.diffEdit(original, result.text), edits.diffEdit(original, added.text)]);
  }
  await applyText(buffer, text);
  // Open its set, to add what it does.
  const now = classNamed(buffer, item.name);
  const memberIndex = now?.item.members?.findIndex(member => isProperty(member) && member.name === name) ?? -1;
  if (now && memberIndex >= 0) select({ list: 'advanced', ordinal: now.ordinal, member: memberIndex, set: true });
  toast(`Added ${item.name}.${name}${needsField ? `, kept in the field ${fieldName}` : ''}. Add what its set does here.`, 6000);
}

async function addConstructor(buffer, item) {
  const answer = await askFields({
    title: `Add a constructor to ${item.name}`,
    message: `A constructor runs when code makes a ${item.name} with new ${item.name}(…), with the values given there as its parameters. Its actions usually set the fields.`,
    okLabel: 'Add constructor',
    fields: [{ key: 'params', label: 'Parameters (optional)', placeholder: 'Number ammo' }],
    check: ({ params }) => {
      const read = readParameters(params);
      if (read.problem) return read.problem;
      const same = (item.constructors || []).some(ctor => (ctor.params || []).map(parameter => typeKey(parameter.type)).join(', ') === read.types);
      return same ? `${item.name} already has a constructor that takes ${read.types ? 'these types of values' : 'no values'}.` : null;
    },
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = classNamed(buffer, item.name)?.item ?? item;
  const result = edits.classAddConstructor(buffer.index, fresh, edits.newMethod(`public constructor(${readParameters(answer.params).code})`));
  if (!result) { toast('Could not find where the constructors of this class go. Add it in the code.', 6000); return; }
  await applyText(buffer, result.text);
  openBlockAt(buffer, item.name, result.at);
  toast(`Added a constructor to ${item.name}. Add its actions here.`);
}

/** Adds a method that overrides one the class gets from a class it extends, and opens it. */
async function overrideMethod(buffer, item, method) {
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = classNamed(buffer, item.name)?.item ?? item;
  const access = accessOf(method);
  const head = `${access} override ${method.ret} ${method.name}(${method.params})`;
  const result = edits.classAddMethod(buffer.index, fresh, edits.newMethod(head, method.ret === 'void' ? null : startingValue(method.ret)));
  if (!result) { toast('Could not find where the methods of this class go. Add the method in the code.', 6000); return; }
  await applyText(buffer, result.text);
  openBlockAt(buffer, item.name, result.at);
  toast(`A ${item.name} now runs these actions for ${method.name} instead.`, 6000);
}

async function addClass(buffer) {
  if (!buffer) return;
  // A sealed class can't be extended, so it isn't offered.
  const classes = [...new Set([...state.projectSymbols.values()].flatMap(entry => (entry.classes || []).filter(info => info.modifier !== 'sealed').map(info => info.name)))].sort();
  const answer = await askFields({
    title: 'New class',
    message: 'A class describes objects that keep their own values (fields) and can run actions (methods), such as each player\'s weapon. Add its fields and methods on its page.',
    okLabel: 'Add class',
    fields: [
      { key: 'name', label: 'Class name', placeholder: 'Weapon' },
      { key: 'base', label: 'Extends (optional): a class whose fields and methods it gets too', list: classes },
    ],
    check: ({ name, base }) => {
      name = name.trim(); base = base.trim();
      if (!name) return 'Give the class a name.';
      const problem = nameProblem(name);
      if (problem) return problem;
      if (typeNames(buffer).has(name)) return `There is already a type called ${name}. Pick another name.`;
      if (base && !/^[A-Za-z_]\w*(\s*<.+>)?$/.test(base)) return 'Extends names one class, such as Weapon.';
      if (base === name) return 'A class cannot extend itself.';
      if (base && classSummary(base.replace(/<[\s\S]*$/, '').trim())?.modifier === 'sealed') return `${base} is sealed: no class can extend it.`;
      return null;
    },
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const name = answer.name.trim();
  const lastClass = outlineOf(buffer).advanced.filter(item => item.k === 'class').at(-1);
  await applyText(buffer, edits.insertBlock(buffer.index, lastClass?.r ?? null, edits.newClass(buffer.index.eol, name, answer.base.trim())));
  const found = classNamed(buffer, name);
  if (found) select({ list: 'advanced', ordinal: found.ordinal });
  const owed = found ? missingOverrides(found.item).length : 0;
  toast(`Added class ${name}. Add its fields and methods here.`
    + (owed ? ` It must override ${owed === 1 ? 'an abstract method' : owed + ' abstract methods'} of ${answer.base.trim()}: Override ${owed === 1 ? 'it' : 'them'} adds ${owed === 1 ? 'it' : 'them'}.` : ''), 8000);
}

// ~ Interfaces ~
// An interface names methods that several classes have: "interface Damageable { void TakeDamage(Number amount); }". A
// class implements it by naming it after ':' ("class Zombie : Damageable") and having each of its methods, with actions
// of its own. Code can keep any of those objects in a Damageable variable, and target.TakeDamage(10) runs the
// TakeDamage of the class the object is: the compiler knows every class, so the call checks the object's class.

/** "2 methods · 3 classes": an interface's methods and the classes that implement it, for the outline. */
function interfaceOutlineSummary(item) {
  const methods = (item.methods || []).filter(method => method.name).length;
  const classes = item.name ? implementersOf(item.name).length : 0;
  return `${methods === 1 ? '1 method' : methods + ' methods'} · ${classes === 1 ? '1 class' : classes + ' classes'}`;
}

/** The interfaces an interface includes, and those they include, each once and not itself: names in the order met. */
function includedInterfaces(name) {
  const interfaces = symbols().interfaces;
  const found = [];
  const queue = [...(interfaces.get(name)?.includes || [])];
  while (queue.length && found.length < 50) {
    const next = queue.shift();
    if (next === name || found.includes(next)) continue;
    found.push(next);
    queue.push(...(interfaces.get(next)?.includes || []));
  }
  return found;
}

/** An interface's methods, then those of the interfaces it includes: [{ ...method, from }], each signature once. */
function interfaceMethodsOf(name) {
  const interfaces = symbols().interfaces;
  const methods = [], keys = new Set();
  for (const interfaceName of [name, ...includedInterfaces(name)]) {
    for (const method of interfaces.get(interfaceName)?.methods || []) {
      const key = signatureKey(method.name, method.params);
      if (keys.has(key)) continue;
      keys.add(key);
      methods.push({ ...method, from: interfaceName });
    }
  }
  return methods;
}

/** "TakeDamage(Number amount)": a method's name and parameters, as a message names it. */
function methodText(method) {
  return `${method.name}(${parametersText(method.params)})`;
}

/**
 * The methods of an interface (and of those it includes) that a class does not have, counting what it gets from the
 * classes it extends. A class declared outside the folder, or extending one, is not checked here (the compile is).
 */
function missingMethods(className, interfaceName) {
  const have = new Set();
  const seen = new Set();
  for (let name = className; name && !seen.has(name);) {
    seen.add(name);
    const info = classSummary(name);
    if (!info) return [];
    for (const method of info.methods) if (!method.macro) have.add(method.key);
    name = info.base;
  }
  return interfaceMethodsOf(interfaceName).filter(method => !have.has(signatureKey(method.name, method.params)));
}

/**
 * The classes that implement an interface, by name: those naming it, or an interface that includes it, after their
 * ':'. The folder's files as typed, then the compile's for classes declared outside the folder. A class that extends
 * one of them implements it too, through it, and is not listed.
 */
function implementersOf(name) {
  const interfaces = symbols().interfaces;
  const including = new Set([name]);
  for (let grew = true; grew;) {
    grew = false;
    for (const info of interfaces.values()) {
      if (!including.has(info.name) && info.includes.some(included => including.has(included))) { including.add(info.name); grew = true; }
    }
  }
  const found = new Set();
  for (const entry of state.projectSymbols.values()) {
    for (const info of entry.classes || []) if ((info.inherits || []).some(inherited => including.has(inherited))) found.add(info.name);
  }
  for (const interfaceName of including) {
    for (const className of state.compile?.interfaces?.[interfaceName]?.implementers || []) if (!classSummary(className)) found.add(className);
  }
  return [...found].sort();
}

/** The interface named `name` in the open file, as last read, with its place in the outline: { item, ordinal }. */
function interfaceNamed(buffer, name) {
  const advanced = outlineOf(buffer).advanced;
  const ordinal = advanced.findIndex(item => item.k === 'interface' && item.name === name);
  return ordinal < 0 ? null : { item: advanced[ordinal], ordinal };
}

/** Opens an interface's page, in whichever of the folder's files declares it. */
async function openInterface(name) {
  const path = symbols().interfaces.get(name)?.path;
  if (!path || !state.projectSymbols.has(path)) { toast(`${name} is not declared in this folder's files.`, 6000); return; }
  if (path !== state.current && !(await openFile(path))) return;
  const found = interfaceNamed(currentBuffer(), name);
  if (found) select({ list: 'advanced', ordinal: found.ordinal });
}

function renderInterface(main, buffer, item, problems) {
  // An interface the parser could not read a name for (still being typed) is shown as code.
  if (!item.name || !item.nameR) return renderSealed(main, buffer, item, 'interface');
  const methods = (item.methods || []).filter(method => method.name && method.nameR);
  const title = state.editing === 'interface-name'
    ? inlineInput({ key: 'interface-name', value: item.name, label: 'Interface name', onCommit: name => renameType(buffer, item, name) })
    : h('h1', { title: 'Click to rename', onclick: () => startEditing('interface-name') }, 'Interface: ', item.name);
  main.append(h('div', { class: 'rule-head' }, title,
    inheritedNames(item).filter(Boolean).map(name => h('button', { type: 'button', class: 'badge badge-link', title: `Open ${name}`, onclick: () => openInterface(name) }, 'includes ' + name)),
    h('span', { class: 'head-tools' },
      h('button', { type: 'button', onclick: () => showUses(buffer, item.nameR, item.name, item.name) }, 'Find uses'),
      h('button', { type: 'button', class: 'danger', onclick: () => deleteType(buffer, item, 'interface') }, 'Delete interface'))));
  if (item.doc) main.append(h('p', { class: 'help-doc' }, item.doc));

  // Each problem goes to the method it is in.
  const rows = methods.map((method, i) => ({ key: 'i' + i, range: method.r }));
  const assigned = assignProblems(problemsInside(problems, item.r), rows);
  revealRow(rows);

  main.append(h('datalist', { id: 'class-types' }, typeChoices(buffer).map(choice => h('option', { value: choice }))));
  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `METHODS (${methods.length})`, span('card-note', 'Gives back · each class that implements it has these, with its own actions')),
    methods.length ? h('ul', { class: 'rows enum-rows class-rows' }, methods.map((method, i) => interfaceMethodRow(buffer, item, method, i, assigned.get(rows[i]))))
      : h('p', { class: 'empty-note' }, 'No methods yet.'),
    h('button', { type: 'button', class: 'add-row', onclick: () => addInterfaceMethod(buffer, item) }, '+ Add method')));

  // The methods of the interfaces it includes: the classes need those too.
  for (const name of includedInterfaces(item.name)) {
    const info = symbols().interfaces.get(name);
    if (!info) {
      main.append(h('p', { class: 'muted class-note' }, `${name} is not an interface this project declares, so its methods are not listed here.`));
      continue;
    }
    main.append(h('section', { class: 'card inherited' },
      h('div', { class: 'card-head' }, `FROM ${name} (${info.methods.length})`,
        h('button', { type: 'button', class: 'link card-link', onclick: () => openInterface(name) }, 'Open ' + name)),
      info.methods.length ? h('ul', { class: 'rows enum-rows class-rows' }, info.methods.map(method => h('li', { class: 'row' },
        h('div', { class: 'enum-cells' },
          h('span', { class: 'enum-name' }, span('w-fn', method.name), '(', span('w-arg-name', parametersText(method.params)), ')',
            method.subroutine ? span('member-tag', `subroutine "${method.subroutine}"`) : null),
          h('span', { class: 'member-type' }, span('w-type', method.ret ?? 'void'))))))
        : h('p', { class: 'empty-note' }, `${name} has no methods.`)));
  }

  // The classes that implement it, and what each still needs.
  const classes = implementersOf(item.name);
  const classRows = classes.map(className => {
    const declared = !!classSummary(className);
    const missing = missingMethods(className, item.name);
    return h('li', { class: 'row' },
      h('div', { class: 'enum-cells' },
        h('span', { class: 'enum-name' }, declared ? h('button', { type: 'button', class: 'link', title: `Open ${className}`, onclick: () => openClass(className) }, className) : span('w-type', className)),
        missing.length ? span('message error', 'Needs ' + missing.map(methodText).join(', ') + '.')
          : span('muted', declared ? 'Has every method.' : 'Declared outside this folder.')),
      h('span', { class: 'tools' },
        missing.length ? rowTool('Add missing methods', () => addMissingMethods(className, item.name)) : null,
        declared ? rowTool('Open', () => openClass(className)) : null));
  });
  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `CLASSES (${classes.length})`, span('card-note', 'The classes that implement it')),
    classRows.length ? h('ul', { class: 'rows enum-rows class-rows' }, classRows)
      : h('p', { class: 'empty-note' }, `No class implements ${item.name} yet, so calling its methods does nothing. Use "+ Implement an interface" on a class's page.`)));

  const variable = item.name[0].toLowerCase() + item.name.slice(1);
  main.append(h('p', { class: 'muted enum-note' },
    `Code keeps any of these objects in a ${item.name} variable and calls ${variable}.${methods[0]?.name ?? 'Method'}(…): that runs the method of the object's class.`
    + ' Renaming the interface or one of its methods changes it everywhere it is used, in every class that implements it.'));
}

function interfaceMethodRow(buffer, item, method, i, rowProblems) {
  const key = 'i' + i;
  const nameCell = state.editing === 'interface-method:' + i
    ? inlineInput({ key: 'interface-method:' + i, value: method.name, label: 'Method name', onCommit: name => renameInterfaceMethod(buffer, item, method, name) })
    : h('span', { class: 'w-fn', ondblclick: () => startEditing('interface-method:' + i), title: 'Double-click to rename' }, method.name);
  return h('li', {
    class: ['row', state.activeRow === key && 'active', rowProblems && 'has-error'].filter(Boolean).join(' '),
    onclick: () => activate(key, null),
  },
  span('number', String(i + 1)),
  h('div', { class: 'enum-cells' },
    h('span', { class: 'enum-name' }, method.doc ? span('comment', method.doc) : null, nameCell, '(', span('w-arg-name', parametersText(method.params)), ')',
      method.subroutine ? span('member-tag', `subroutine "${method.subroutine}"`) : null),
    h('span', { class: 'member-type' }, span('w-type', method.ret ?? 'void')),
    problemMessages(rowProblems)),
  h('span', { class: 'tools' },
    rowTool('Rename', () => startEditing('interface-method:' + i)),
    rowTool('Uses', () => showUses(buffer, method.nameR, method.name, `${item.name}.${method.name}`)),
    rowTool('Delete', () => deleteInterfaceMethod(buffer, item, method), { class: 'danger' })));
}

async function addInterface(buffer) {
  if (!buffer) return;
  const answer = await askFields({
    title: 'New interface',
    message: 'An interface names methods that several classes have, each with its own actions, such as TakeDamage for zombies and for barrels. '
      + 'Code can keep any of those objects in a variable of the interface\'s type and call the methods on it. Add its methods on its page.',
    okLabel: 'Add interface',
    fields: [{ key: 'name', label: 'Interface name', placeholder: 'Damageable' }],
    check: ({ name }) => {
      name = name.trim();
      if (!name) return 'Give the interface a name.';
      return nameProblem(name) ?? (typeNames(buffer).has(name) ? `There is already a type called ${name}. Pick another name.` : null);
    },
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const name = answer.name.trim();
  // After the file's last interface, else after its last class, else at its end.
  const advanced = outlineOf(buffer).advanced;
  const after = advanced.filter(item => item.k === 'interface').at(-1) ?? advanced.filter(item => item.k === 'class').at(-1);
  await applyText(buffer, edits.insertBlock(buffer.index, after?.r ?? null, edits.newInterface(buffer.index.eol, name)));
  const found = interfaceNamed(buffer, name);
  if (found) select({ list: 'advanced', ordinal: found.ordinal });
  toast(`Added interface ${name}. Add its methods here.`, 6000);
}

/** The code of a method with no actions yet that implements an interface's method, for a class. */
function stubFor(method) {
  const returns = method.ret ?? 'void';
  return edits.newMethod(`public ${returns} ${method.name}(${parametersText(method.params)})`, returns === 'void' ? null : startingValue(returns));
}

/**
 * Adds a method to an interface. The classes in this file that implement it can get it too, with no actions yet, in
 * the same step: they need it.
 */
async function addInterfaceMethod(buffer, item) {
  const variable = item.name[0].toLowerCase() + item.name.slice(1);
  const classes = implementersOf(item.name).filter(className => classNamed(buffer, className));
  const answer = await askFields({
    title: `Add a method to ${item.name}`,
    message: `Each class that implements ${item.name} needs this method, with its own actions. Code calls it as ${variable}.Name(…), and that runs the method of the object's class.`,
    okLabel: 'Add method',
    fields: [
      { key: 'name', label: 'Name', placeholder: 'TakeDamage' },
      { key: 'params', label: 'Parameters (optional)', placeholder: 'Number amount' },
      { key: 'returns', label: 'Gives back (void: nothing)', value: 'void', list: ['void', ...typeChoices(buffer)] },
      ...(classes.length ? [{ key: 'stubs', checkbox: true, value: true,
        label: `Add it to ${classes.length === 1 ? classes[0] : classes.slice(0, -1).join(', ') + ' and ' + classes.at(-1)} too, with no actions yet` }] : []),
    ],
    check: ({ name, params, returns }) => {
      name = name.trim();
      if (!name) return 'Give the method a name.';
      const problem = nameProblem(name) ?? readParameters(params).problem ?? (returns.trim() === 'void' || !returns.trim() ? null : typeProblem(returns.trim()));
      if (problem) return problem;
      const read = readParameters(params);
      const same = interfaceMethodsOf(item.name).find(method => method.name === name && (method.params || []).map(parameter => typeKey(parameter.type)).join(', ') === read.types);
      return same ? `${same.from} already has a method ${name} that takes ${read.types ? 'these types of values' : 'no values'}.` : null;
    },
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = interfaceNamed(buffer, item.name)?.item ?? item;
  const name = answer.name.trim(), returns = answer.returns.trim() || 'void';
  const params = readParameters(answer.params).code;
  const added = edits.interfaceAddMethod(buffer.index, fresh, `${returns} ${name}(${params});`);
  if (!added) { toast('Could not find where the methods of this interface go. Add the method in the code.', 6000); return; }
  const before = buffer.text;
  const changes = [edits.diffEdit(before, added.text)];
  const stubbed = [];
  if (answer.stubs) {
    // The parameters as the parser reads them: what a class's method needs to match.
    const method = { name, ret: returns, params: splitTopLevel(params).filter(Boolean).map(part => {
      const words = part.replace(/\s*=.*$/, '').split(/\s+/);
      return { attrs: ['ref', 'in'].includes(words[0]) ? [words[0]] : null, type: words.slice(['ref', 'in'].includes(words[0]) ? 1 : 0, -1).join(' '), name: words.at(-1) };
    }) };
    for (const className of classes) {
      if (missingMethods(className, item.name).length && classSummary(className)?.methods.some(other => other.key === signatureKey(name, method.params))) continue;
      const result = edits.classAddMethod(buffer.index, classNamed(buffer, className).item, stubFor(method));
      if (!result) continue;
      changes.push(edits.diffEdit(before, result.text));
      stubbed.push(className);
    }
  }
  await applyText(buffer, edits.applyEdits(before, changes));
  toast(stubbed.length ? `Added ${item.name}.${name}, and a ${name} with no actions to ${stubbed.join(', ')}: give ${stubbed.length === 1 ? 'it' : 'each'} its actions on ${stubbed.length === 1 ? 'its class\'s' : 'their classes\''} page.`
    : `Added ${item.name}.${name}. Each class that implements ${item.name} needs it now: "Add missing methods" on their pages adds it.`, 9000);
}

async function renameInterfaceMethod(buffer, item, method, name) {
  name = name.trim();
  if (name && name !== method.name) {
    const types = (method.params || []).map(parameter => parameter.type).join(', ');
    const same = interfaceMethodsOf(item.name).find(other => other.name === name && (other.params || []).map(parameter => parameter.type).join(', ') === types);
    if (same) { toast(`${same.from} already has a method ${name} that takes the same values. Pick another name.`, 8000); render(); return; }
  }
  // The compiler links the classes' methods to the interface's, so they are renamed with it.
  await renameSymbol(buffer, method.nameR, method.name, name, `${item.name}.${method.name}`);
}

/** Deletes a method of an interface once the user has seen where it is called. The classes keep their methods. */
async function deleteInterfaceMethod(buffer, item, method) {
  const before = buffer.text;
  const result = await findUses(buffer, method.nameR, method.name);
  const uses = usesOnly(result);
  const answer = await ask({
    title: `Delete ${item.name}.${method.name}?`,
    message: (!result.found ? USES_UNKNOWN + ' '
      : uses.length ? `It is called in ${uses.length} place${uses.length === 1 ? '' : 's'}. A call on a ${item.name} breaks: it shows as an error until changed. ` : 'Nothing calls it. ')
      + `The classes that implement ${item.name} keep their ${method.name}.`,
    items: uses.map(describeUse),
    buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: uses.length || !result.found ? 'Delete anyway' : 'Delete', value: 'delete', class: 'danger' }],
  });
  if (answer !== 'delete') { render(); return; }
  if (buffer.text !== before) { toast('The file changed meanwhile. Try again.'); return; }
  await applyText(buffer, edits.deleteSpan(buffer.index, method.r, method.cmR));
  toast(`Deleted ${item.name}.${method.name}. Undo brings it back.`);
}

/** Names an interface after a class's ':', and gives the class the methods it needs, with no actions yet, in one step. */
async function implementInterface(buffer, item) {
  const have = new Set(implementedNames(item));
  const choices = [...symbols().interfaces.keys()].filter(name => !have.has(name)).sort();
  if (!choices.length) {
    toast(symbols().interfaces.size ? `${item.name} already implements every interface.` : 'This project has no interfaces yet. Use "+ Add interface" to make one.', 6000);
    return;
  }
  if (item.generics?.length) { toast(`${item.name} has type arguments, so it can't implement an interface.`, 6000); return; }
  // An interface in a namespace the class doesn't see (from its own namespace, or with a using) is named with it.
  const classContext = context(buffer, null, { namespace: item.ns ?? null });
  const written = name => {
    const ns = symbols().interfaces.get(name)?.ns;
    return ns && !namespaceSeen(ns, classContext) ? `${ns}.${name}` : name;
  };
  const describe = name => {
    const methods = interfaceMethodsOf(name);
    return methods.length ? `${written(name)}: ${methods.map(methodText).join(', ')}`.slice(0, 120) : `${written(name)}: no methods yet`;
  };
  const answer = await askFields({
    title: `Implement an interface in ${item.name}`,
    message: `A class that implements an interface has each of its methods, with its own actions. Code can then keep a ${item.name} in a variable of the interface's type and call those methods on it.`,
    okLabel: 'Implement',
    fields: [
      { key: 'name', label: 'Interface', value: choices[0], choices: choices.map(name => [name, describe(name)]) },
      { key: 'stubs', label: 'Add the methods it needs, with no actions yet', checkbox: true, value: true },
    ],
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = classNamed(buffer, item.name)?.item ?? item;
  const named = edits.classAddInherited(buffer.index, fresh, written(answer.name));
  if (!named) { toast(`Could not find where ${item.name} names its types. Add ": ${written(answer.name)}" after its name in the code.`, 6000); return; }
  const before = buffer.text;
  const changes = [edits.diffEdit(before, named)];
  const missing = answer.stubs ? missingMethods(item.name, answer.name) : [];
  if (missing.length) {
    const result = edits.classAddMethod(buffer.index, fresh, missing.map(stubFor).join('\n\n'));
    if (result) changes.push(edits.diffEdit(before, result.text));
  }
  await applyText(buffer, edits.applyEdits(before, changes));
  toast(missing.length ? `${item.name} implements ${answer.name} now. Added ${missing.map(method => method.name).join(', ')} with no actions: give ${missing.length === 1 ? 'it' : 'them'} actions here.`
    : `${item.name} implements ${answer.name} now.`, 9000);
}

/** Gives a class the methods of an interface it is missing, with no actions yet, and opens it (or the method, if one). */
async function addMissingMethods(className, interfaceName) {
  const info = classSummary(className);
  if (!info) { toast(`${className} is not declared in this folder's files.`, 6000); return; }
  if (info.path !== state.current && !(await openFile(info.path))) return;
  const buffer = currentBuffer();
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const found = classNamed(buffer, className);
  const missing = missingMethods(className, interfaceName);
  if (!found || !missing.length) { toast(`${className} has every method of ${interfaceName}.`); return; }
  const result = edits.classAddMethod(buffer.index, found.item, missing.map(stubFor).join('\n\n'));
  if (!result) { toast('Could not find where the methods of this class go. Add them in the code.', 6000); return; }
  await applyText(buffer, result.text);
  if (missing.length === 1) openBlockAt(buffer, className, result.at);
  else select({ list: 'advanced', ordinal: classNamed(buffer, className)?.ordinal ?? found.ordinal });
  toast(`Added ${missing.map(method => method.name).join(', ')} to ${className}, with no actions yet. ${missing.length === 1 ? 'Add its actions here.' : 'Open each to add its actions.'}`, 8000);
}

/** Takes an interface out of a class's ':' list. The class keeps its methods. */
async function removeImplemented(buffer, item, position) {
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = classNamed(buffer, item.name)?.item ?? item;
  const name = inheritedNames(fresh)[position];
  const result = edits.classRemoveInherited(buffer.index, fresh, position);
  if (!result) { toast(`Could not take ${name} out here. Change what ${item.name} names after ':' in the code.`, 6000); return; }
  await applyText(buffer, result);
  toast(`${item.name} no longer implements ${name}, and keeps its methods. Code that keeps a ${item.name} in a ${name} variable shows as an error until changed. Undo brings it back.`, 10000);
}

// ~ An enum ~
// An enum is a list of named choices: "enum BossPart { Cannon = 3, Wing = 4 }", used in code as BossPart.Cannon.
// Each choice stands for a value, usually a number: the one after "=", or its position when it has none.

/** The value behind each choice: { auto, number, text }. number is null when the value is not a plain number. */
function enumNumbers(buffer, item) {
  return (item.values || []).map((value, position) => {
    if (!value.valueR) return { auto: true, number: position, text: String(position) };
    const text = buffer.index.slice(value.valueR).trim();
    return { auto: false, number: /^-?\d+(\.\d+)?$/.test(text) ? Number(text) : null, text };
  });
}

function renderEnum(main, buffer, item) {
  const values = item.values || [];
  const numbers = enumNumbers(buffer, item);
  const title = state.editing === 'enum-name'
    ? inlineInput({ key: 'enum-name', value: item.name, label: 'Enum name',
        onCommit: name => renameSymbol(buffer, item.nameR, item.name, name, item.name) })
    : h('h1', { title: 'Click to rename', onclick: () => startEditing('enum-name') }, 'Enum: ', item.name);
  main.append(h('div', { class: 'rule-head' }, title,
    item.generics ? span('badge', `<${item.generics.join(', ')}>`) : null,
    h('span', { class: 'head-tools' },
      h('button', { type: 'button', onclick: () => showUses(buffer, item.nameR, item.name, item.name) }, 'Find uses'),
      h('button', { type: 'button', class: 'danger', onclick: () => deleteType(buffer, item, 'enum') }, 'Delete enum'))));
  if (item.doc) main.append(h('p', { class: 'help-doc' }, item.doc));

  // Two choices with the same number cannot be told apart.
  const sameNumber = numbers.map((number, i) => number.number === null ? -1
    : numbers.findIndex((other, j) => j !== i && other.number === number.number));

  const rows = values.map((value, i) => enumRow(buffer, item, value, i, numbers[i], sameNumber[i] >= 0 ? values[sameNumber[i]].name : null));
  const adding = state.editing === 'enum-add';
  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `CHOICES (${values.length})`, span('card-note', 'Value')),
    values.length ? h('ul', { class: 'rows enum-rows' }, rows) : h('p', { class: 'empty-note' }, 'No choices yet.'),
    adding
      ? h('div', { class: 'add-choice' }, inlineInput({ key: 'enum-add', value: '', label: 'New choice', select: false,
          placeholder: 'Name of the new choice, then Enter (Esc when done)', onCommit: name => addEnumValue(buffer, item, name) }))
      : h('button', { type: 'button', class: 'add-row', onclick: () => startEditing('enum-add') }, '+ Add choice')));
  main.append(h('p', { class: 'muted enum-note' },
    `Code uses a choice as ${item.name}.${values[0]?.name ?? 'Choice'}. Renaming a choice or the enum changes it everywhere it is used, in every file.`));
}

function enumRow(buffer, item, value, i, number, duplicateOf) {
  const key = 'v' + i;
  const nameCell = state.editing === 'enum-value:' + i
    ? inlineInput({ key: 'enum-value:' + i, value: value.name, label: 'Choice name',
        onCommit: name => renameSymbol(buffer, value.nameR, value.name, name, `${item.name}.${value.name}`) })
    : h('span', { class: 'w-var', ondblclick: () => startEditing('enum-value:' + i) }, value.name);
  const valueCell = state.editing === 'enum-number:' + i
    ? inlineInput({ key: 'enum-number:' + i, value: value.valueR ? buffer.index.slice(value.valueR) : '', label: 'Value',
        placeholder: `Empty: numbered by position (${i})`, onCommit: code => setEnumValue(buffer, item, i, code) })
    : number.auto ? span('w-default', `${number.text} (by position)`)
    : span(number.number === null ? 'w-code' : 'w-value', number.text);
  const tool = (label, action, extra = {}) => h('button', { type: 'button', ...extra,
    onclick: event => { event.stopPropagation(); action(); } }, label);
  return h('li', {
    class: ['row', state.activeRow === key && 'active', duplicateOf && 'has-error'].filter(Boolean).join(' '),
    onclick: () => activate(key, null),
  },
  span('number', String(i + 1)),
  h('div', { class: 'enum-cells' },
    h('span', { class: 'enum-name' }, value.doc ? span('comment', value.doc) : null, nameCell,
      value.holds?.length ? span('muted', ` carries ${value.holds.join(', ')}`) : null),
    h('span', { class: 'enum-value' }, valueCell),
    duplicateOf ? span('message error', `Same value as ${duplicateOf}: code cannot tell them apart.`) : null),
  h('span', { class: 'tools' },
    tool('Rename', () => startEditing('enum-value:' + i)),
    tool('Value', () => startEditing('enum-number:' + i)),
    tool('↑', () => moveEnumValue(buffer, item, i, -1), { title: 'Move up', 'aria-label': 'Move up', disabled: i === 0 }),
    tool('↓', () => moveEnumValue(buffer, item, i, 1), { title: 'Move down', 'aria-label': 'Move down', disabled: i === (item.values.length - 1) }),
    tool('Uses', () => showUses(buffer, value.nameR, value.name, `${item.name}.${value.name}`)),
    tool('Delete', () => deleteEnumValue(buffer, item, i), { class: 'danger' })));
}

/** Names already taken by types: the workshop's enums and the project's enums, structs and classes. */
function typeNames(buffer) {
  const names = new Set([...state.vocabulary.enums.keys(), ...symbols().enums.keys()]);
  for (const item of outlineOf(buffer).advanced) if (item.name) names.add(item.name);
  for (const entry of state.projectSymbols.values()) (entry.types || []).forEach(name => names.add(name));
  // A machine is a type too: its states are values of it. So is an interface.
  for (const name of symbols().machines.keys()) names.add(name);
  for (const name of symbols().interfaces.keys()) names.add(name);
  return names;
}

async function addEnum(buffer) {
  const name = ((await askText({ title: 'New enum', message: 'Name it with letters, digits and _, for example BossPart.', placeholder: 'BossPart', okLabel: 'Add enum' })) || '').trim();
  if (!name) return;
  const problem = nameProblem(name);
  if (problem) { toast(problem, 6000); return; }
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  if (typeNames(buffer).has(name)) { toast(`There is already a type called ${name}. Pick another name.`, 6000); return; }
  const lastEnum = outlineOf(buffer).advanced.filter(item => item.k === 'enum').at(-1);
  await applyText(buffer, edits.insertBlock(buffer.index, lastEnum?.r ?? null, edits.newEnum(buffer.index.eol, name)));
  const ordinal = outlineOf(buffer).advanced.findIndex(item => item.k === 'enum' && item.name === name);
  if (ordinal >= 0) select({ list: 'advanced', ordinal });
  startEditing('enum-add');
}

async function addEnumValue(buffer, item, name) {
  name = name.trim();
  if (!name) { render(); return; }
  const problem = nameProblem(name);
  if (problem) { toast(problem, 6000); startEditing('enum-add'); return; }
  if ((item.values || []).some(value => value.name === name)) { toast(`${item.name} already has a choice called ${name}.`); startEditing('enum-add'); return; }
  // Where the choices have set numbers (or there are none yet), the new one gets the next number, so moving
  // choices around later never changes what they mean. Where they are all numbered by position, it is too.
  const numbers = enumNumbers(buffer, item);
  const set = numbers.filter(number => !number.auto);
  let code = name;
  if (!numbers.length || (set.length && set.every(number => number.number !== null))) {
    const next = numbers.length ? Math.floor(Math.max(...numbers.map(number => number.number))) + 1 : 0;
    code = `${name} = ${next}`;
  }
  const text = edits.enumAddValue(buffer.index, item, code);
  if (!text) { toast('Could not find the braces of this enum. Add the choice in the Code view.'); return; }
  await applyText(buffer, text);
  startEditing('enum-add');
}

async function setEnumValue(buffer, item, i, code) {
  const text = edits.enumSetValue(buffer.index, item.values[i], code.trim());
  if (text === null) { render(); return; }
  await applyText(buffer, text);
}

async function moveEnumValue(buffer, item, i, direction) {
  const values = item.values || [];
  const j = i + direction;
  if (j < 0 || j >= values.length) return;
  const numbers = enumNumbers(buffer, item);
  if (numbers[i].auto || numbers[j].auto) {
    const answer = await ask({
      title: 'Moving changes a value',
      message: `Choices without a set value are numbered by their position, so moving ${values[i].name} changes its value`
        + ` (and ${values[j].name}'s). Code that uses the names keeps working. Values kept elsewhere, such as arrays`
        + ' listed in the same order, would change meaning. To avoid this, give the choices values first.',
      buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: 'Move', value: 'move' }],
    });
    if (answer !== 'move') return;
  }
  const text = edits.enumMoveValue(buffer.index, item, i, direction);
  state.activeRow = 'v' + j;
  await applyText(buffer, text);
}

async function deleteEnumValue(buffer, item, i) {
  const value = item.values[i];
  const before = buffer.text;
  const result = await findUses(buffer, value.nameR, value.name);
  const uses = usesOnly(result);
  const numbers = enumNumbers(buffer, item);
  const shifts = numbers.slice(i + 1).some(number => number.auto);
  if (uses.length || shifts || !result.found) {
    const message = [
      !result.found ? USES_UNKNOWN
        : uses.length ? `It is used in ${uses.length} place${uses.length === 1 ? '' : 's'}. Deleting it breaks ${uses.length === 1 ? 'that place' : 'them'}: they show as errors until changed.` : 'Nothing uses it.',
      shifts ? 'The choices after it that have no set value move down a number.' : '',
    ].join(' ');
    const answer = await ask({ title: `Delete ${item.name}.${value.name}?`, message, items: uses.map(describeUse),
      buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: uses.length || !result.found ? 'Delete anyway' : 'Delete', value: 'delete', class: 'danger' }] });
    if (answer !== 'delete') { render(); return; }
  }
  if (buffer.text !== before) { toast('The file changed meanwhile. Try again.'); return; }
  state.activeRow = null;
  await applyText(buffer, edits.enumDeleteValue(buffer.index, item, i));
  toast(`Deleted ${item.name}.${value.name}. Undo brings it back.`);
}

/** Deletes a whole enum or struct (`word` names which) once the user has seen where it is used. */
async function deleteType(buffer, item, word) {
  const before = buffer.text;
  const result = await findUses(buffer, item.nameR, item.name);
  const uses = usesOnly(result);
  const answer = await ask({
    title: `Delete ${word} ${item.name}?`,
    message: !result.found ? USES_UNKNOWN
      : uses.length ? `It is used in ${uses.length} place${uses.length === 1 ? '' : 's'}. Deleting it breaks ${uses.length === 1 ? 'that place' : 'them'}: they show as errors until changed.`
      : 'Nothing uses it.',
    items: uses.map(describeUse),
    buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: uses.length || !result.found ? 'Delete anyway' : 'Delete', value: 'delete', class: 'danger' }],
  });
  if (answer !== 'delete') { render(); return; }
  if (buffer.text !== before) { toast('The file changed meanwhile. Try again.'); return; }
  await applyText(buffer, edits.deleteDeclaration(buffer.index, item));
  const lists = outlineOf(buffer);
  const first = ['rules', 'subroutines', 'events', 'sequences', 'machines', 'advanced', 'variables', 'imports'].find(list => lists[list].length);
  select({ list: first ?? 'rules', ordinal: 0 });
  toast(`Deleted ${word} ${item.name}. Undo brings it back.`);
}

// ~ Events ~
// An event names something that happens in the mode: "event ZombieKilled(Player killer, Number points);". Actions fire
// it as if calling a subroutine, ZombieKilled(EventPlayer(), 50), and that runs each of its listeners ("on
// ZombieKilled { … }"), one after another, in the order the compiler reads them: the main file first, then the files
// it imports, each from the top down. The compiler knows every listener, so firing an event puts their actions where
// it is fired, or, for an event given a subroutine name, calls that one subroutine.

/** "(Player killer) · 2 listeners": an event's parameters and listeners, for the outline. */
function eventOutlineSummary(item) {
  const count = symbols().events.get(wholeItemName(item))?.listeners.length ?? 0;
  return `(${parametersText(item.params)}) · ${count === 1 ? '1 listener' : count + ' listeners'}`;
}

/** How many rows a block's actions take, as its page counts them: an If and its End are two. */
function countActions(statement) {
  if (!statement) return 0;
  const sum = (list, each) => (list || []).reduce((total, child) => total + each(child), 0);
  switch (statement.k) {
    case 'block': return sum(statement.body, countActions);
    case 'if': return 2 + countActions(statement.then) + sum(statement.elseIfs, elseIf => 1 + countActions(elseIf.then))
      + (statement.else ? 1 + countActions(statement.else.then) : 0);
    case 'while': case 'for': case 'foreach': return 2 + countActions(statement.body);
    case 'switch': return 2 + sum(statement.body, child => child?.k === 'case' ? 1 : countActions(child));
    default: return 1;
  }
}

function actionCountText(block) {
  const count = countActions(block);
  return count === 1 ? '1 action' : `${count} actions`;
}

/** "Number points", "ref Number damage (changes reach the variable it was fired with)": a parameter in words. */
function eventParameterNote(parameter) {
  const attrs = parameter.attrs || [];
  if (attrs.includes('ref')) return 'Changing it in a listener changes the variable the event was fired with.';
  if (attrs.includes('in')) return 'Not kept in a variable: each use works the value out again from what was given.';
  return parameter.def ? `Can be left out when firing: then it is ${parameter.def === 'default' ? 'its default' : parameter.def}.` : '';
}

/** Why an event cannot be called `name`, or null. `ignore` is the event being renamed. */
function eventNameProblem(name, ignore = null) {
  if (!name) return 'Give the event a name.';
  const problem = nameProblem(name);
  if (problem) return problem;
  if (name !== ignore && symbols().events.has(name)) return `There is already an event called ${name}. Pick another name.`;
  if (symbols().machines.has(name)) return `There is already a machine called ${name}. Pick another name.`;
  if (state.vocabulary.element(name)) return `The workshop already uses the name ${name}. Pick another name.`;
  return null;
}

/** The events a listener can name from where `seenFrom` (a context) is: those its name alone finds there. */
function listenableEvents(seenFrom) {
  const events = symbols().events;
  return [...events.values()].filter(info => writtenName(events, info, seenFrom) === (info.short ?? info.name));
}

/** Opens the page of an event or listener, in its own file if it is another file of the folder. */
async function openEventItem(path, find, what) {
  if (path && path !== state.current) {
    if (!state.files.some(file => file.path === path)) { toast(`${what} is in ${relative(path)}, outside this folder.`, 6000); return; }
    if (!(await openFile(path))) return;
  }
  const ordinal = outlineOf(currentBuffer()).events.findIndex(find);
  if (ordinal >= 0) select({ list: 'events', ordinal });
  else toast(`Could not find ${what}.`);
}

function renderEvent(main, buffer, item, problems) {
  const info = symbols().events.get(wholeItemName(item));
  const listeners = info?.listeners ?? [];
  const title = state.editing === 'event-name'
    ? inlineInput({ key: 'event-name', value: item.name ?? '', label: 'Event name', onCommit: name => renameEvent(buffer, item, name) })
    : h('h1', { title: 'Click to rename', onclick: () => startEditing('event-name') }, 'Event: ', item.name ?? '(no name)');
  main.append(h('div', { class: 'rule-head' }, title,
    item.subroutine ? span('badge', `subroutine "${item.subroutine}"`) : null,
    h('span', { class: 'head-tools' },
      item.nameR ? h('button', { type: 'button', onclick: () => showFires(buffer, item, listeners) }, 'Where it is fired') : null,
      h('button', { type: 'button', class: 'danger', onclick: () => deleteEvent(buffer, item, listeners) }, 'Delete event'))));
  if (item.doc) main.append(h('p', { class: 'help-doc' }, item.doc));
  const eventProblems = problemsInside(problems, item.r);
  if (eventProblems.length) main.append(h('div', { class: 'page-problems' }, problemMessages(eventProblems)));

  // What the event passes to its listeners: their names are how the listeners' actions use them.
  const params = item.params || [];
  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `VALUES IT PASSES (${params.length})`,
      h('button', { type: 'button', onclick: () => changeEventParameters(buffer, item) }, 'Change')),
    params.length ? h('ul', { class: 'rows enum-rows' }, params.map((parameter, i) => {
      const key = 'event-param:' + i;
      const nameCell = state.editing === key && parameter.nameR
        ? inlineInput({ key, value: parameter.name, label: 'Value name',
            onCommit: name => renameSymbol(buffer, parameter.nameR, parameter.name, name, `${item.name}'s ${parameter.name}`) })
        : h('span', { class: 'w-var', ondblclick: () => parameter.nameR && startEditing(key) }, parameter.name);
      return h('li', { class: 'row' },
        span('number', String(i + 1)),
        h('div', { class: 'enum-cells' },
          h('span', { class: 'enum-name' }, nameCell, span('muted', ' ' + [...(parameter.attrs || []), typeName(parameter.type)].join(' '))),
          h('span', { class: 'muted' }, eventParameterNote(parameter))),
        h('span', { class: 'tools' },
          parameter.nameR ? h('button', { type: 'button', onclick: event => { event.stopPropagation(); startEditing(key); } }, 'Rename') : null));
    })) : h('p', { class: 'empty-note' }, 'None: firing it passes nothing.')));

  // Its listeners, in the order they run.
  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `LISTENERS (${listeners.length})`, span('card-note', 'Run in this order')),
    listeners.length ? h('ul', { class: 'rows' }, listeners.map((listener, i) => {
      const here = listener.path === buffer.path;
      return h('li', { class: ['row', listener.notCompiled && 'disabled'].filter(Boolean).join(' '),
        onclick: () => listener.outside ? toast(`That listener is in ${relative(listener.path)}, outside this folder.`, 6000)
          : openEventItem(listener.path, other => other.k === 'listener' && other.nameR?.[0] === listener.nameR?.[0], 'that listener') },
      span('number', String(i + 1)),
      h('div', { class: 'words-wrap' },
        h('span', { class: 'words' }, span('w-fn', 'On'), ' ', span('w-user', item.name)),
        span('muted', ` ${here ? 'this file' : relative(listener.path)}, line ${listener.line + 1}`
          + (listener.notCompiled ? ' · not run: the compiled mode does not import this file' : ''))));
    })) : h('p', { class: 'empty-note' }, 'None yet: firing it does nothing until it has a listener.'),
    h('button', { type: 'button', class: 'add-row', onclick: () => addListener(buffer, item.name, item.ns ? item : null) }, '+ Add listener')));

  // Where the listeners' actions go: where it is fired, or in one subroutine each firing calls.
  main.append(h('section', { class: 'card' }, h('div', { class: 'card-head' }, 'HOW IT RUNS'),
    h('div', { class: 'settings-row' },
      h('label', null, 'Runs', h('select', { 'aria-label': 'Runs', onchange: event => setEventSubroutine(buffer, item, event.target.value === 'subroutine') },
        h('option', { value: 'inline', selected: !item.subroutine }, 'Where it is fired'),
        h('option', { value: 'subroutine', selected: !!item.subroutine }, 'In a subroutine'))),
      span('muted', item.subroutine
        ? `Each firing calls the subroutine "${item.subroutine}", which runs the listeners. Fewer elements when it is fired in many places.`
        : 'Each firing gets its own copy of the listeners\' actions. Simple, but a mode that fires it in many places grows with each.'))));

  main.append(h('p', { class: 'muted enum-note' },
    'Listeners run in the order the compiler reads them: the main file first, then the files it imports, each from the top down.'));
}

/** Makes an event run its listeners in a subroutine (asking its name), or where it is fired. */
async function setEventSubroutine(buffer, item, use) {
  if (use === !!item.subroutine) return;
  const changes = (item.params || []).find(parameter => (parameter.attrs || []).includes('ref'));
  if (use && changes) {
    toast(`A subroutine cannot change the variable it was given, so ${item.name} cannot run in one while ${changes.name} is ref.`, 8000);
    render();
    return;
  }
  let name = null;
  if (use) {
    const answer = await askFields({
      title: `Run ${item.name} in a subroutine`,
      message: 'The workshop lists the subroutine by this name. Each firing then calls it instead of repeating the listeners\' actions.',
      okLabel: 'Use a subroutine',
      fields: [{ key: 'name', label: 'Subroutine name', value: item.name }],
      check: ({ name }) => !name.trim() ? 'Give the subroutine a name.' : /["\\]/.test(name) ? 'A subroutine name cannot have " or \\ in it.' : null,
    });
    if (!answer) { render(); return; }
    name = answer.name.trim();
  }
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); render(); return; }
  const fresh = outlineOf(buffer).events.find(other => other.k === 'event' && other.name === item.name);
  const text = buffer.text;
  // Between the ")" that closes its values and its ";": nothing, or the subroutine's name (and globalvar or playervar).
  const close = fresh?.nameR ? text.indexOf(')', buffer.index.end(fresh.paramsR ?? fresh.nameR)) : -1;
  const semicolon = close < 0 ? -1 : text.indexOf(';', close);
  if (semicolon < 0 || semicolon > buffer.index.end(fresh.r)) { toast('Could not find the end of the event. Change it in the code.'); render(); return; }
  await applyText(buffer, edits.applyEdits(text, [[close + 1, semicolon, use ? ` "${name}"` : '']]));
}

/** Lists where an event is fired in the right panel: its uses, without its listeners. */
function showFires(buffer, item, listeners) {
  return showUses(buffer, item.nameR, item.name, item.name, {
    skip: link => listeners.some(listener => listener.path === link.path && listener.line === link.r[0]),
    heading: `Where ${item.name} is fired`, empty: 'Nothing fires it yet',
  });
}

async function renameEvent(buffer, item, name) {
  name = name.trim();
  if (name === item.name) { render(); return; }
  const problem = eventNameProblem(name, item.name);
  if (problem) { toast(problem, 6000); render(); return; }
  await renameSymbol(buffer, item.nameR, item.name, name, `event ${item.name}`);
}

/** Changes the values an event passes. Places that fire it then need to give the new values: Problems lists them. */
async function changeEventParameters(buffer, item) {
  const current = item.paramsR ? buffer.index.slice(item.paramsR) : '';
  const answer = await askFields({
    title: `Values ${item.name} passes`,
    message: `Each is a type and a name, such as Player killer, Number points. Its listeners use them by name. `
      + 'Changing them can break the places that fire it or the listeners that use them: those show in Problems until changed.',
    okLabel: 'Change',
    fields: [{ key: 'params', label: 'Values (empty for none)', value: current, placeholder: 'Player killer, Number points' }],
    check: ({ params }) => readParameters(params).problem,
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = outlineOf(buffer).events.find(other => other.k === 'event' && other.name === item.name);
  if (!fresh?.nameR) { toast('Could not find the event. Change it in the code.'); return; }
  const code = readParameters(answer.params).code;
  const text = buffer.text;
  let start, end;
  if (fresh.paramsR) { start = buffer.index.start(fresh.paramsR); end = buffer.index.end(fresh.paramsR); }
  else {
    // No values yet: between its brackets.
    const open = text.indexOf('(', buffer.index.end(fresh.nameR));
    const close = open < 0 ? -1 : text.indexOf(')', open);
    if (close < 0 || text.slice(open + 1, close).trim()) { toast('Could not find the brackets of the event. Change it in the code.'); return; }
    start = open + 1; end = close;
  }
  if (text.slice(start, end) === code) return;
  await applyText(buffer, edits.applyEdits(text, [[start, end, code]]));
}

async function deleteEvent(buffer, item, listeners) {
  const before = buffer.text;
  const result = item.nameR ? await findUses(buffer, item.nameR, item.name) : { found: false, links: [] };
  const fires = usesOnly(result).filter(link => !listeners.some(listener => listener.path === link.path && listener.line === link.r[0]));
  const note = listeners.length
    ? `Its ${listeners.length === 1 ? 'listener stays, and shows as an error' : listeners.length + ' listeners stay, and show as errors'} until deleted or moved to another event.`
    : '';
  if (!(await confirmDelete(`Delete event ${item.name}?`, result, fires, note))) { render(); return; }
  if (buffer.text !== before) { toast('The file changed meanwhile. Try again.'); return; }
  await applyText(buffer, edits.deleteDeclaration(buffer.index, item));
  const lists = outlineOf(buffer);
  const first = ['rules', 'subroutines', 'events', 'sequences', 'machines', 'advanced', 'variables', 'imports'].find(list => lists[list].length);
  select({ list: first ?? 'rules', ordinal: 0 });
  toast(`Deleted event ${item.name}. Undo brings it back.`);
}

async function addEvent(buffer) {
  const answer = await askFields({
    title: 'New event',
    message: 'An event names something that happens in the mode, such as ZombieKilled. Actions fire it, and that runs '
      + 'each of its listeners: actions written for it with "+ Add listener", in this file or any other.',
    okLabel: 'Add event',
    fields: [
      { key: 'name', label: 'Name', placeholder: 'ZombieKilled' },
      { key: 'params', label: 'Values it passes to its listeners (optional)', placeholder: 'Player killer, Number points' },
    ],
    check: ({ name, params }) => eventNameProblem(name.trim()) ?? readParameters(params).problem,
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const name = answer.name.trim();
  const lists = outlineOf(buffer);
  // After the file's last event, else after its variables, so it reads before the rules that fire it.
  const after = lists.events.filter(item => item.k === 'event').at(-1) ?? lists.variables.at(-1) ?? lists.imports.at(-1) ?? null;
  await applyText(buffer, edits.insertBlock(buffer.index, after?.r ?? null, `event ${name}(${readParameters(answer.params).code});`));
  const ordinal = outlineOf(buffer).events.findIndex(item => item.k === 'event' && item.name === name);
  if (ordinal >= 0) select({ list: 'events', ordinal });
  toast(`Added event ${name}. Add a listener to say what happens when it is fired.`, 6000);
}

/** Adds a listener of an event (asked for when not given) after the file's last event or listener. */
async function addListener(buffer, eventName = null, afterItem = null) {
  if (!symbols().events.size) { toast('Add an event first: a listener runs when its event is fired.', 6000); return; }
  // It goes after the file's last event or listener (or after afterItem, its event), so in that one's namespace: it can
  // listen to the events seen there.
  const where = context(buffer, null, { namespace: (afterItem ?? outlineOf(buffer).events.at(-1))?.ns ?? null });
  const events = listenableEvents(where).sort((a, b) => a.name.localeCompare(b.name));
  const elsewhere = symbols().events.size - events.length;
  const usingNote = elsewhere ? ` Events in another namespace need "using" first: add one on the Namespaces page.` : '';
  if (!events.length) { toast(`This file sees no events.${usingNote}`, 8000); return; }
  let name = eventName;
  if (!name) {
    const answer = await askFields({
      title: 'New listener',
      message: 'A listener is actions that run each time its event is fired. An event can have any number of listeners, in any file: they run one after another.' + usingNote,
      okLabel: 'Add listener',
      fields: [{ key: 'event', label: 'Event', value: events[0].short ?? events[0].name, choices: events.map(info => [info.short ?? info.name, `${info.name}(${parametersText(info.params)})`]) }],
    });
    if (!answer) return;
    name = answer.event;
  }
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const lists = outlineOf(buffer);
  const after = (afterItem && lists.events.find(other => String(other.r) === String(afterItem.r))) ?? lists.events.at(-1) ?? null;
  await applyText(buffer, edits.insertBlock(buffer.index, after?.r ?? null, `on ${name}\n{\n}`));
  // It went right after `after`.
  select({ list: 'events', ordinal: lists.events.indexOf(after) + 1 });
  toast(`Added a listener of ${name}. Add the actions it runs when ${name} is fired.`, 6000);
}

async function deleteListener(buffer, item) {
  const count = countActions(item.body);
  if (count) {
    const answer = await ask({
      title: `Delete this listener of ${item.name}?`,
      message: `Its ${count === 1 ? 'action' : count + ' actions'} will no longer run when ${item.name} is fired.`,
      buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: 'Delete', value: 'delete', class: 'danger' }],
    });
    if (answer !== 'delete') { render(); return; }
  }
  await applyText(buffer, edits.deleteDeclaration(buffer.index, item));
  const lists = outlineOf(buffer);
  const first = ['rules', 'subroutines', 'events', 'sequences', 'machines', 'advanced', 'variables', 'imports'].find(list => lists[list].length);
  select({ list: first ?? 'rules', ordinal: 0 });
  toast(`Deleted the listener of ${item.name}. Undo brings it back.`);
}

function renderListener(main, buffer, item, problems) {
  const events = symbols().events;
  // "on Scored" listens to the Scored its namespace sees.
  const seenFrom = context(buffer, null, { namespace: item.ns ?? null });
  const info = lookup(events, item.name, seenFrom);
  const parameters = info?.params || [];
  const listenerContext = context(buffer, localNames(item.body, parameters), { types: localTypes(item.body, parameters) });
  main.append(h('div', { class: 'rule-head' }, h('h1', null, 'On ', item.name ?? '?'),
    h('span', { class: 'head-tools' },
      info ? h('button', { type: 'button', onclick: () => openEventItem(info.path, other => other.k === 'event' && wholeItemName(other) === info.name, `event ${info.name}`) }, `Event ${info.name}`) : null,
      h('button', { type: 'button', class: 'danger', onclick: () => deleteListener(buffer, item) }, 'Delete listener'))));
  if (item.doc) main.append(h('p', { class: 'help-doc' }, item.doc));

  // Which event it listens to. Choosing another moves it there: its actions then run when that one is fired. A listener
  // names its event alone, so these are the events its namespace sees.
  const names = listenableEvents(seenFrom).map(event => event.short ?? event.name).sort();
  const position = info?.listeners.findIndex(listener => listener.path === buffer.path && listener.line === item.nameR?.[0]) ?? -1;
  main.append(h('section', { class: 'card' }, h('div', { class: 'card-head' }, 'RUNS WHEN FIRED'),
    h('div', { class: 'settings-row' },
      h('label', null, 'Event', h('select', {
        'aria-label': 'Event', onchange: event => item.nameR && applyText(buffer, edits.replaceRange(buffer.index, item.nameR, event.target.value)),
      }, [...(info ? [] : [h('option', { value: item.name ?? '', selected: true }, `${item.name ?? '?'} (no such event)`)]),
        ...names.map(name => h('option', { value: name, selected: name === item.name }, name))])),
      info ? span('muted', position >= 0 && info.listeners.length > 1
        ? `Runs ${ordinalWord(position + 1)} of its ${info.listeners.length} listeners.` : info.listeners.length > 1 ? '' : 'Its only listener.') : null)));

  // The values the event passes, which its actions use by name.
  if (parameters.length) {
    main.append(h('section', { class: 'card' }, h('div', { class: 'card-head' }, `VALUES FROM THE EVENT (${parameters.length})`),
      h('ul', { class: 'rows enum-rows' }, parameters.map((parameter, i) => h('li', { class: 'row' },
        span('number', String(i + 1)),
        h('div', { class: 'enum-cells' },
          h('span', { class: 'enum-name' }, span('w-var', parameter.name), span('muted', ' ' + [...(parameter.attrs || []), typeName(parameter.type)].join(' '))),
          h('span', { class: 'muted' }, eventParameterNote(parameter))))))));
  }

  const rows = actionRows(item.body, listenerContext).map(row => ({ ...row, range: row.statement?.r ?? row.range, key: rowKey(buffer, row) }));
  const assigned = assignProblems(problemsInside(problems, item.r), rows);
  const outside = problemsInside(problems, item.r).filter(problem => ![...assigned.values()].some(list => list.includes(problem)));
  if (outside.length) main.append(h('div', { class: 'page-problems' }, problemMessages(outside)));
  revealRow(rows);
  if (item.body) main.append(h('section', { class: 'card actions' },
    h('div', { class: 'card-head' }, `ACTIONS (${rows.length})`),
    rows.length ? h('ul', { class: 'rows' }, numberedRows(rows).map(row => actionRow(buffer, item.body, row, listenerContext, assigned.get(row))))
      : h('p', { class: 'empty-note' }, 'No actions yet.'),
    h('button', { type: 'button', class: 'add-row', onclick: () => addAction(buffer, item.body, rows, listenerContext) }, '+ Add action')));
  main.append(h('p', { class: 'muted enum-note' }, `These actions run where ${item.name} is fired, after the listeners before this one. Return ends this listener early; the next one still runs.`));
}

/** 1 → "1st", 2 → "2nd"… */
function ordinalWord(number) {
  const tens = number % 100;
  const suffix = tens >= 11 && tens <= 13 ? 'th' : ({ 1: 'st', 2: 'nd', 3: 'rd' })[number % 10] ?? 'th';
  return number + suffix;
}

// ~ Sequences ~
// A sequence is actions that run over time once started: "playervar sequence Burn(Number damage) { … Wait(0.5); … }".
// Actions start it (Burn.Start(EventPlayer(), 5)), stop it (Burn.Stop(EventPlayer())) and check it
// (Burn.IsRunning(EventPlayer())). A playervar sequence runs for each player on its own; without playervar, one runs
// for the whole game. In the workshop it is a subroutine, started by a rule of its own, so Wait in it only pauses it.

/** "(Number damage) · each player": a sequence's values and whom it runs for, for the outline. */
function sequenceOutlineSummary(item) {
  return `(${parametersText(item.params)}) · ${item.playervar ? 'each player' : 'the game'}`;
}

/** Why a sequence cannot be called `name`, or null. `ignore` is the sequence being renamed. */
function sequenceNameProblem(name, ignore = null) {
  if (!name) return 'Give the sequence a name.';
  const problem = nameProblem(name);
  if (problem) return problem;
  if (name === ignore) return null;
  const known = symbols();
  if (known.sequences.has(name)) return `There is already a sequence called ${name}. Pick another name.`;
  if (known.machines.has(name)) return `There is already a machine called ${name}. Pick another name.`;
  if (known.events.has(name)) return `There is already an event called ${name}. Pick another name.`;
  if (known.globals.has(name) || known.players.has(name)) return `There is already a variable called ${name}. Pick another name.`;
  if (known.enums.has(name)) return `There is already an enum called ${name}. Pick another name.`;
  if (state.vocabulary.element(name)) return `The workshop already uses the name ${name}. Pick another name.`;
  return null;
}

/** Why typed values cannot be a sequence's, or null: as a method's, but kept in variables, so not ref or in. */
function sequenceParametersProblem(code) {
  const read = readParameters(code);
  if (read.problem) return read.problem;
  if (/(^|,)\s*(ref|in)\s/.test(read.code)) return 'A sequence keeps its values in variables, so they cannot be ref or in.';
  return null;
}

function renderSequence(main, buffer, item, problems) {
  const params = item.params || [];
  const forEachPlayer = !!item.playervar;
  const sequenceContext = context(buffer, localNames(item.body, params), { types: localTypes(item.body, params) });
  const title = state.editing === 'sequence-name'
    ? inlineInput({ key: 'sequence-name', value: item.name ?? '', label: 'Sequence name', onCommit: name => renameSequence(buffer, item, name) })
    : h('h1', { title: 'Click to rename', onclick: () => startEditing('sequence-name') }, 'Sequence: ', item.name ?? '(no name)');
  main.append(h('div', { class: 'rule-head' }, title,
    span('badge', forEachPlayer ? 'for each player' : 'for the game'),
    h('span', { class: 'head-tools' },
      item.nameR ? h('button', { type: 'button', onclick: () => showUses(buffer, item.nameR, item.name, item.name,
        { heading: `Where ${item.name} is used`, empty: 'Nothing starts it yet' }) }, 'Where it is used') : null,
      h('button', { type: 'button', class: 'danger', onclick: () => deleteSequence(buffer, item) }, 'Delete sequence'))));
  if (item.doc) main.append(h('p', { class: 'help-doc' }, item.doc));

  // One for each player, or one for the game: Start, Stop and IsRunning take a player first for the first.
  main.append(h('section', { class: 'card' }, h('div', { class: 'card-head' }, 'RUNS FOR'),
    h('div', { class: 'settings-row' },
      h('label', null, 'Runs for', h('select', { 'aria-label': 'Runs for', onchange: event => setSequenceScope(buffer, item, event.target.value === 'player') },
        h('option', { value: 'player', selected: forEachPlayer }, 'Each player'),
        h('option', { value: 'game', selected: !forEachPlayer }, 'The whole game'))),
      span('muted', forEachPlayer
        ? `Each player has their own ${item.name}, running on its own: starting or stopping it says which player (or players), and Event Player in its actions is that player.`
        : `One ${item.name} runs for the whole game. Its actions cannot use Event Player.`))));

  // The values Start gives it: its actions use them by name.
  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `VALUES IT TAKES (${params.length})`,
      h('button', { type: 'button', onclick: () => changeSequenceParameters(buffer, item) }, 'Change')),
    params.length ? h('ul', { class: 'rows enum-rows' }, params.map((parameter, i) => {
      const key = 'sequence-param:' + i;
      const nameCell = state.editing === key && parameter.nameR
        ? inlineInput({ key, value: parameter.name, label: 'Value name',
            onCommit: name => renameSymbol(buffer, parameter.nameR, parameter.name, name, `${item.name}'s ${parameter.name}`) })
        : h('span', { class: 'w-var', ondblclick: () => parameter.nameR && startEditing(key) }, parameter.name);
      return h('li', { class: 'row' },
        span('number', String(i + 1)),
        h('div', { class: 'enum-cells' },
          h('span', { class: 'enum-name' }, nameCell, span('muted', ' ' + typeName(parameter.type))),
          h('span', { class: 'muted' }, parameter.def ? `Can be left out when starting it: then it is ${parameter.def === 'default' ? 'its default' : parameter.def}.` : '')),
        h('span', { class: 'tools' },
          parameter.nameR ? h('button', { type: 'button', onclick: event => { event.stopPropagation(); startEditing(key); } }, 'Rename') : null));
    })) : h('p', { class: 'empty-note' }, 'None: starting it gives it no values.')));

  const rows = actionRows(item.body, sequenceContext).map(row => ({ ...row, range: row.statement?.r ?? row.range, key: rowKey(buffer, row) }));
  const assigned = assignProblems(problemsInside(problems, item.r), rows);
  const outside = problemsInside(problems, item.r).filter(problem => ![...assigned.values()].some(list => list.includes(problem)));
  if (outside.length) main.append(h('div', { class: 'page-problems' }, problemMessages(outside)));
  revealRow(rows);
  if (item.body) main.append(h('section', { class: 'card actions' },
    h('div', { class: 'card-head' }, `ACTIONS (${rows.length})`),
    rows.length ? h('ul', { class: 'rows' }, numberedRows(rows).map(row => actionRow(buffer, item.body, row, sequenceContext, assigned.get(row))))
      : h('p', { class: 'empty-note' }, 'No actions yet.'),
    h('button', { type: 'button', class: 'add-row', onclick: () => addAction(buffer, item.body, rows, sequenceContext, { playerVariables: forEachPlayer, eventPlayer: forEachPlayer }) }, '+ Add action')));
  main.append(h('p', { class: 'muted enum-note' },
    'Starting it runs these actions from the top, on their own: Wait pauses them, not the rule that started it. Starting it '
    + 'again while it runs starts it over; stopping it ends it, and so does Return.'));
}

/** Makes a sequence run for each player (playervar) or once for the game. Its Start, Stop and IsRunning then take a
 * player first, or no longer do: those uses show in Problems until changed. */
async function setSequenceScope(buffer, item, forEachPlayer) {
  if (forEachPlayer === !!item.playervar) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); render(); return; }
  const fresh = outlineOf(buffer).sequences.find(other => other.name === item.name);
  if (!fresh?.sequenceR) { toast('Could not find the sequence. Change it in the code.'); render(); return; }
  // Replaces "playervar " or "globalvar " before the word sequence, or adds "playervar ".
  const start = buffer.index.start(fresh.scopeR ?? fresh.sequenceR);
  const end = buffer.index.start(fresh.sequenceR);
  await applyText(buffer, edits.applyEdits(buffer.text, [[start, end, forEachPlayer ? 'playervar ' : '']]));
  toast(forEachPlayer
    ? `${item.name} now runs for each player: starting, stopping or checking it says which player first.`
    : `${item.name} now runs once for the game: starting, stopping or checking it no longer takes a player.`, 8000);
}

async function renameSequence(buffer, item, name) {
  name = name.trim();
  if (name === item.name) { render(); return; }
  const problem = sequenceNameProblem(name, item.name);
  if (problem) { toast(problem, 6000); render(); return; }
  await renameSymbol(buffer, item.nameR, item.name, name, `sequence ${item.name}`);
}

/** Changes the values a sequence takes. Places that start it then need to give the new values: Problems lists them. */
async function changeSequenceParameters(buffer, item) {
  const current = item.paramsR ? buffer.index.slice(item.paramsR) : '';
  const answer = await askFields({
    title: `Values ${item.name} takes`,
    message: 'Each is a type and a name, such as Number damage, Number seconds. Starting it gives them; its actions use them by name. '
      + 'Changing them can break the places that start it or the actions that use them: those show in Problems until changed.',
    okLabel: 'Change',
    fields: [{ key: 'params', label: 'Values (empty for none)', value: current, placeholder: 'Number damage, Number seconds' }],
    check: ({ params }) => sequenceParametersProblem(params),
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = outlineOf(buffer).sequences.find(other => other.name === item.name);
  if (!fresh?.nameR) { toast('Could not find the sequence. Change it in the code.'); return; }
  const code = readParameters(answer.params).code;
  const text = buffer.text;
  let start, end;
  if (fresh.paramsR) { start = buffer.index.start(fresh.paramsR); end = buffer.index.end(fresh.paramsR); }
  else {
    // No values yet: between its brackets.
    const open = text.indexOf('(', buffer.index.end(fresh.nameR));
    const close = open < 0 ? -1 : text.indexOf(')', open);
    if (close < 0 || text.slice(open + 1, close).trim()) { toast('Could not find the brackets of the sequence. Change it in the code.'); return; }
    start = open + 1; end = close;
  }
  if (text.slice(start, end) === code) return;
  await applyText(buffer, edits.applyEdits(text, [[start, end, code]]));
}

async function deleteSequence(buffer, item) {
  const before = buffer.text;
  const result = item.nameR ? await findUses(buffer, item.nameR, item.name) : { found: false, links: [] };
  if (!(await confirmDelete(`Delete sequence ${item.name}?`, result, usesOnly(result)))) { render(); return; }
  if (buffer.text !== before) { toast('The file changed meanwhile. Try again.'); return; }
  await applyText(buffer, edits.deleteDeclaration(buffer.index, item));
  const lists = outlineOf(buffer);
  const first = ['rules', 'subroutines', 'events', 'sequences', 'machines', 'advanced', 'variables', 'imports'].find(list => lists[list].length);
  select({ list: first ?? 'rules', ordinal: 0 });
  toast(`Deleted sequence ${item.name}. Undo brings it back.`);
}

async function addSequence(buffer) {
  const answer = await askFields({
    title: 'New sequence',
    message: 'A sequence is actions that run over time once started, such as a burn that hurts a player every half second, '
      + 'or a countdown. Wait pauses them. Rules start it, stop it and check whether it is running.',
    okLabel: 'Add sequence',
    fields: [
      { key: 'name', label: 'Name', placeholder: 'Burn' },
      { key: 'scope', label: 'Runs for', value: 'player', choices: [['player', 'Each player, on their own'], ['game', 'The whole game, once at a time']] },
      { key: 'params', label: 'Values starting it gives it (optional)', placeholder: 'Number damage, Number seconds' },
    ],
    check: ({ name, params }) => sequenceNameProblem(name.trim()) ?? sequenceParametersProblem(params),
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const name = answer.name.trim();
  const lists = outlineOf(buffer);
  // After the file's last sequence, else its events or variables, so it reads before the rules that start it.
  const after = lists.sequences.at(-1) ?? lists.events.at(-1) ?? lists.variables.at(-1) ?? lists.imports.at(-1) ?? null;
  const scope = answer.scope === 'player' ? 'playervar ' : '';
  await applyText(buffer, edits.insertBlock(buffer.index, after?.r ?? null, `${scope}sequence ${name}(${readParameters(answer.params).code})\n{\n}`));
  const ordinal = outlineOf(buffer).sequences.findIndex(item => item.name === name);
  if (ordinal >= 0) select({ list: 'sequences', ordinal });
  toast(`Added sequence ${name}. Add its actions, with waits between them, then start it from a rule with "Start ${name}".`, 8000);
}

// ~ Machines ~
// A machine is states that run one at a time: "playervar machine Brain { state Idle { … } state Chase { … } exit { … } }".
// Start puts it in its first state; Go To moves it to another, from a rule (Brain.GoTo(EventPlayer(), Brain.Chase)) or
// from inside a state (GoTo(Chase)); Stop ends it. Entering a state runs that state's actions from the top, on their own
// (Wait pauses only them); leaving it ends them and runs its exit actions. A playervar machine runs for each player on
// its own; without playervar, one runs for the whole game. In the workshop it is a subroutine, started by a rule of its
// own, and a variable or two holding the state it is in.

/** "Idle, Chase, Attack · each player": a machine's states and whom it runs for, for the outline. */
function machineOutlineSummary(item) {
  const names = (item.states || []).map(machineState => machineState.name ?? '?');
  return `${names.join(', ') || 'no states'} · ${item.playervar ? 'each player' : 'the game'}`;
}

/** What the wording and picker know of a machine on its pages: { name, states, playervar, doc }. */
function machineInfo(item) {
  return { name: wholeItemName(item), short: item.name, ns: item.ns ?? null, states: (item.states || []).map(machineState => machineState.name).filter(Boolean), playervar: !!item.playervar, doc: item.doc ?? null };
}

/** Why a machine cannot be called `name`, or null. `ignore` is the machine being renamed. */
function machineNameProblem(buffer, name, ignore = null) {
  if (!name) return 'Give the machine a name.';
  const problem = nameProblem(name);
  if (problem) return problem;
  if (name === ignore) return null;
  const known = symbols();
  if (known.machines.has(name)) return `There is already a machine called ${name}. Pick another name.`;
  if (known.sequences.has(name)) return `There is already a sequence called ${name}. Pick another name.`;
  if (known.events.has(name)) return `There is already an event called ${name}. Pick another name.`;
  if (known.globals.has(name) || known.players.has(name)) return `There is already a variable called ${name}. Pick another name.`;
  if (typeNames(buffer).has(name)) return `There is already a type called ${name}. Pick another name.`;
  if (state.vocabulary.element(name)) return `The workshop already uses the name ${name}. Pick another name.`;
  return null;
}

/** The members every machine has, which its states cannot be called: Brain.Start is not a state. */
const MACHINE_MEMBER_NAMES = ['Start', 'GoTo', 'Stop', 'Current', 'IsRunning'];

/** Why a state of `machineName` cannot be called `name`, or null. `taken` are its other states' names. */
function stateNameProblem(machineName, name, taken) {
  if (!name) return 'Give the state a name.';
  const problem = nameProblem(name);
  if (problem) return problem;
  if (MACHINE_MEMBER_NAMES.includes(name)) return `A state cannot be called ${name}: ${machineName}.${name} is one of the machine's own.`;
  if (taken.includes(name)) return `${machineName} already has a state called ${name}.`;
  return null;
}

/** "Idle, Chase" → ['Idle', 'Chase']. */
function splitNames(text) {
  return text.split(',').map(name => name.trim()).filter(Boolean);
}

/** Why typed state names ("Idle, Chase, Attack") cannot be a new machine's, or null. */
function stateNamesProblem(machineName, text) {
  const names = splitNames(text);
  if (!names.length) return 'Give it at least one state, such as Idle.';
  for (let i = 0; i < names.length; i++) {
    const problem = stateNameProblem(machineName || 'The machine', names[i], names.slice(0, i));
    if (problem) return problem;
  }
  return null;
}

function renderMachine(main, buffer, item, problems) {
  const forEachPlayer = !!item.playervar;
  const states = item.states || [];
  const title = state.editing === 'machine-name'
    ? inlineInput({ key: 'machine-name', value: item.name ?? '', label: 'Machine name', onCommit: name => renameMachine(buffer, item, name) })
    : h('h1', { title: 'Click to rename', onclick: () => startEditing('machine-name') }, 'Machine: ', item.name ?? '(no name)');
  main.append(h('div', { class: 'rule-head' }, title,
    span('badge', forEachPlayer ? 'for each player' : 'for the game'),
    h('span', { class: 'head-tools' },
      item.nameR ? h('button', { type: 'button', onclick: () => showUses(buffer, item.nameR, item.name, item.name,
        { heading: `Where ${item.name} is used`, empty: 'Nothing starts it yet' }) }, 'Where it is used') : null,
      h('button', { type: 'button', class: 'danger', onclick: () => deleteMachine(buffer, item) }, 'Delete machine'))));
  if (item.doc) main.append(h('p', { class: 'help-doc' }, item.doc));

  // One for each player, or one for the game: Start, GoTo, Stop, Current and IsRunning take a player first for the first.
  main.append(h('section', { class: 'card' }, h('div', { class: 'card-head' }, 'RUNS FOR'),
    h('div', { class: 'settings-row' },
      h('label', null, 'Runs for', h('select', { 'aria-label': 'Runs for', onchange: event => setMachineScope(buffer, item, event.target.value === 'player') },
        h('option', { value: 'player', selected: forEachPlayer }, 'Each player'),
        h('option', { value: 'game', selected: !forEachPlayer }, 'The whole game'))),
      span('muted', forEachPlayer
        ? `Each player has their own ${item.name}, in a state of its own: starting, moving or stopping it says which player (or players), and Event Player in its states is that player.`
        : `One ${item.name} runs for the whole game. Its states cannot use Event Player.`))));

  // Problems that are not in one of its states: in its name, say.
  const own = problemsInside(problems, item.r);
  const outside = own.filter(problem => !states.some(machineState => machineState.r && contains(machineState.r, problem.r[0], problem.r[1])));
  if (outside.length) main.append(h('div', { class: 'page-problems' }, problemMessages(outside)));

  // Its states in order: Start puts it in the first.
  const adding = state.editing === 'machine-add-state';
  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `STATES (${states.length})`),
    states.length ? h('ul', { class: 'rows enum-rows' }, states.map((machineState, i) =>
      machineStateRow(buffer, item, machineState, i, machineState.r ? problemsInside(own, machineState.r) : [])))
      : h('p', { class: 'empty-note' }, 'No states yet: it needs one.'),
    adding
      ? h('div', { class: 'add-choice' }, inlineInput({ key: 'machine-add-state', value: '', label: 'New state', select: false,
          placeholder: 'Name of the new state, then Enter (Esc when done)', onCommit: name => addState(buffer, item, name) }))
      : h('button', { type: 'button', class: 'add-row', onclick: () => startEditing('machine-add-state') }, '+ Add state')));
  main.append(h('p', { class: 'muted enum-note' },
    `It is in one state at a time. Start puts it in ${states[0]?.name ?? 'its first state'}; Go To moves it to another, from a rule or from inside a state. `
    + 'Entering a state runs its actions from the top, on their own: Wait pauses them, not the rule that moved it. Leaving the state ends them and runs its exit actions. '
    + 'When a state\'s actions finish, it stays in that state until something moves it.'));
}

function machineStateRow(buffer, item, machineState, i, rowProblems) {
  const key = 's' + i;
  const count = (item.states || []).length;
  const open = () => select({ list: 'machines', ordinal: state.open.ordinal, member: i });
  const nameCell = state.editing === 'state-name:' + i
    ? inlineInput({ key: 'state-name:' + i, value: machineState.name ?? '', label: 'State name', onCommit: name => renameState(buffer, item, i, name) })
    : h('span', { class: 'w-enum', ondblclick: open, title: 'Double-click to open' }, machineState.name ?? '?');
  const counts = [machineState.body ? actionCountText(machineState.body) : null,
    machineState.exitBody ? `${actionCountText(machineState.exitBody).replace('action', 'exit action')}` : null].filter(Boolean).join(' · ');
  return h('li', {
    class: ['row', state.activeRow === key && 'active', rowProblems.length && 'has-error'].filter(Boolean).join(' '),
    onclick: () => activate(key, null),
  },
  span('number', String(i + 1)),
  h('div', { class: 'enum-cells' },
    h('span', { class: 'enum-name' }, machineState.doc ? span('comment', machineState.doc) : null, nameCell,
      i === 0 ? span('member-tag', 'Start begins here') : null),
    h('span', { class: 'muted' }, counts),
    problemSummary(rowProblems)),
  h('span', { class: 'tools' },
    rowTool('Open', open),
    rowTool('Rename', () => startEditing('state-name:' + i), { disabled: !machineState.nameR }),
    rowTool('↑', () => moveState(buffer, item, i, -1), { title: 'Move up', 'aria-label': 'Move up', disabled: i === 0 }),
    rowTool('↓', () => moveState(buffer, item, i, 1), { title: 'Move down', 'aria-label': 'Move down', disabled: i === count - 1 }),
    rowTool('Uses', () => showUses(buffer, machineState.nameR, machineState.name, `${item.name}.${machineState.name}`), { disabled: !machineState.nameR }),
    rowTool('Delete', () => deleteState(buffer, item, i), { class: 'danger' })));
}

/** A state's page: its actions, then its exit actions. `item` is the state, with its machine and its place in it. */
function renderMachineState(main, buffer, item, problems) {
  const machine = item.machine;
  const info = machineInfo(machine);
  const forEachPlayer = info.playervar;
  const ordinal = state.open.ordinal;
  const fullName = `${machine.name}.${item.name ?? '?'}`;
  main.append(h('button', { type: 'button', class: 'back-link', onclick: () => select({ list: 'machines', ordinal }) }, `← Machine ${machine.name}`));
  const title = state.editing === 'state-page-name'
    ? inlineInput({ key: 'state-page-name', value: item.name ?? '', label: 'State name', onCommit: name => renameState(buffer, machine, item.index, name) })
    : h('h1', { title: 'Click to rename', onclick: () => startEditing('state-page-name') }, 'State: ', fullName);
  main.append(h('div', { class: 'rule-head' }, title,
    item.index === 0 ? span('badge', 'first: Start begins here') : null,
    h('span', { class: 'head-tools' },
      item.nameR ? h('button', { type: 'button', onclick: () => showUses(buffer, item.nameR, item.name, fullName,
        { heading: `Where ${fullName} is used`, empty: 'Nothing goes to it yet' }) }, 'Where it is used') : null,
      h('button', { type: 'button', class: 'danger', onclick: () => deleteState(buffer, machine, item.index) }, 'Delete state'))));
  if (item.doc) main.append(h('p', { class: 'help-doc' }, item.doc));

  const rowsOf = (body, bodyContext) => body ? actionRows(body, bodyContext).map(row => ({ ...row, range: row.statement?.r ?? row.range, key: rowKey(buffer, row) })) : [];
  const actionsContext = context(buffer, localNames(item.body), { types: localTypes(item.body), machine: info });
  const exitContext = context(buffer, localNames(item.exitBody), { types: localTypes(item.exitBody), machine: info });
  const rows = rowsOf(item.body, actionsContext);
  const exitRows = rowsOf(item.exitBody, exitContext);
  const own = item.r ? problemsInside(problems, item.r) : [];
  const assigned = assignProblems(own, [...rows, ...exitRows]);
  const outside = own.filter(problem => ![...assigned.values()].some(list => list.includes(problem)));
  if (outside.length) main.append(h('div', { class: 'page-problems' }, problemMessages(outside)));
  revealRow([...rows, ...exitRows]);
  const options = { playerVariables: forEachPlayer, eventPlayer: forEachPlayer };

  if (item.body) main.append(h('section', { class: 'card actions' },
    h('div', { class: 'card-head' }, `ACTIONS (${rows.length})`),
    rows.length ? h('ul', { class: 'rows' }, numberedRows(rows).map(row => actionRow(buffer, item.body, row, actionsContext, assigned.get(row))))
      : h('p', { class: 'empty-note' }, 'No actions yet.'),
    h('button', { type: 'button', class: 'add-row', onclick: () => addAction(buffer, item.body, rows, actionsContext, { ...options, ownMachine: true }) }, '+ Add action')));

  // What runs when it leaves this state: the word exit and its block, right after the state's block.
  main.append(h('section', { class: 'card actions' },
    h('div', { class: 'card-head' }, item.exitBody ? `EXIT ACTIONS (${exitRows.length})` : 'EXIT ACTIONS',
      item.exitBody ? h('button', { type: 'button', onclick: () => removeExit(buffer, machine, item.index) }, 'Remove') : null),
    item.exitBody
      ? [exitRows.length ? h('ul', { class: 'rows' }, numberedRows(exitRows).map(row => actionRow(buffer, item.exitBody, row, exitContext, assigned.get(row))))
          : h('p', { class: 'empty-note' }, 'No exit actions yet.'),
        h('button', { type: 'button', class: 'add-row', onclick: () => addAction(buffer, item.exitBody, exitRows, exitContext, options) }, '+ Add exit action')]
      : [h('p', { class: 'empty-note' }, `None: leaving ${item.name ?? 'it'} just ends its actions.`),
        h('button', { type: 'button', class: 'add-row', onclick: () => addExit(buffer, machine, item.index) }, '+ Add exit actions')]));
  main.append(h('p', { class: 'muted enum-note' },
    `When ${machine.name} enters ${item.name ?? 'this state'}, these actions run from the top, on their own: Wait pauses them, not what moved it. `
    + 'Go To moves it to another state and ends them there; when they finish, or Return ends them, it stays in this state until something moves it. '
    + 'Exit actions run when it leaves, before the next state\'s actions start. They cannot change the state.'));
}

/** Makes a machine run for each player (playervar) or once for the game. Its members then take a player first, or no
 * longer do: those uses show in Problems until changed. */
async function setMachineScope(buffer, item, forEachPlayer) {
  if (forEachPlayer === !!item.playervar) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); render(); return; }
  const fresh = outlineOf(buffer).machines.find(other => other.name === item.name);
  if (!fresh?.machineR) { toast('Could not find the machine. Change it in the code.'); render(); return; }
  // Replaces "playervar " or "globalvar " before the word machine, or adds "playervar ".
  const start = buffer.index.start(fresh.scopeR ?? fresh.machineR);
  const end = buffer.index.start(fresh.machineR);
  await applyText(buffer, edits.applyEdits(buffer.text, [[start, end, forEachPlayer ? 'playervar ' : '']]));
  toast(forEachPlayer
    ? `${item.name} now runs for each player: starting, moving, stopping or checking it says which player first.`
    : `${item.name} now runs once for the game: starting, moving, stopping or checking it no longer takes a player.`, 8000);
}

async function renameMachine(buffer, item, name) {
  name = name.trim();
  if (name === item.name) { render(); return; }
  const problem = machineNameProblem(buffer, name, item.name);
  if (problem) { toast(problem, 6000); render(); return; }
  await renameSymbol(buffer, item.nameR, item.name, name, `machine ${item.name}`);
}

async function renameState(buffer, machine, i, name) {
  const machineState = machine.states?.[i];
  name = name.trim();
  if (!machineState || name === machineState.name) { render(); return; }
  const problem = stateNameProblem(machine.name, name, machine.states.filter((_, other) => other !== i).map(other => other.name));
  if (problem) { toast(problem, 6000); render(); return; }
  if (!machineState.nameR) { toast('Could not find the state. Rename it in the code.'); render(); return; }
  await renameSymbol(buffer, machineState.nameR, machineState.name, name, `${machine.name}.${machineState.name}`);
}

/** Swaps a state with the one before (-1) or after (+1) it. The first state is where Start begins. */
async function moveState(buffer, item, i, direction) {
  const states = (item.states || []).filter(machineState => machineState.r);
  const text = states.length === (item.states || []).length ? edits.moveStatement(buffer.index, states[i], states, direction) : null;
  if (!text) { toast('Could not move it: each state needs its lines to itself. Move it in the code.'); return; }
  await applyText(buffer, text);
  if (i + direction === 0) toast(`Start now begins in ${states[i].name}.`);
}

async function deleteMachine(buffer, item) {
  const before = buffer.text;
  const result = item.nameR ? await findUses(buffer, item.nameR, item.name) : { found: false, links: [] };
  // Uses inside the machine go with it.
  const uses = usesOnly(result).filter(link => !(link.path === buffer.path && contains(item.r, link.r[0], link.r[1])));
  if (!(await confirmDelete(`Delete machine ${item.name}?`, result, uses))) { render(); return; }
  if (buffer.text !== before) { toast('The file changed meanwhile. Try again.'); return; }
  await applyText(buffer, edits.deleteDeclaration(buffer.index, item));
  const lists = outlineOf(buffer);
  const first = ['rules', 'subroutines', 'events', 'sequences', 'machines', 'advanced', 'variables', 'imports'].find(list => lists[list].length);
  select({ list: first ?? 'rules', ordinal: 0 });
  toast(`Deleted machine ${item.name}. Undo brings it back.`);
}

async function deleteState(buffer, machine, i) {
  const machineState = machine.states?.[i];
  if (!machineState?.r) return;
  if (machine.states.length === 1) { toast(`${machine.name} needs a state. Delete the machine instead.`, 6000); return; }
  const before = buffer.text;
  const result = machineState.nameR ? await findUses(buffer, machineState.nameR, machineState.name) : { found: false, links: [] };
  // Uses inside the state go with it.
  const uses = usesOnly(result).filter(link => !(link.path === buffer.path && contains(machineState.r, link.r[0], link.r[1])));
  const note = i === 0 ? `Start then begins in ${machine.states[1].name}.` : '';
  if (!(await confirmDelete(`Delete state ${machine.name}.${machineState.name}?`, result, uses, note))) { render(); return; }
  if (buffer.text !== before) { toast('The file changed meanwhile. Try again.'); return; }
  state.activeRow = null;
  await applyText(buffer, edits.deleteMember(buffer.index, machineState));
  const ordinal = outlineOf(buffer).machines.findIndex(other => other.name === machine.name);
  select({ list: 'machines', ordinal: Math.max(0, ordinal) });
  toast(`Deleted state ${machine.name}.${machineState.name}. Undo brings it back.`);
}

async function addMachine(buffer) {
  const answer = await askFields({
    title: 'New machine',
    message: 'A machine is states that run one at a time, such as an enemy that is Idle, then Chases, then Attacks. Each state '
      + 'has its own actions. Rules start it, move it to another state and check which state it is in.',
    okLabel: 'Add machine',
    fields: [
      { key: 'name', label: 'Name', placeholder: 'Brain' },
      { key: 'scope', label: 'Runs for', value: 'player', choices: [['player', 'Each player, on their own'], ['game', 'The whole game']] },
      { key: 'states', label: 'Its states (it starts in the first)', placeholder: 'Idle, Chase, Attack' },
    ],
    check: ({ name, states }) => machineNameProblem(buffer, name.trim()) ?? stateNamesProblem(name.trim(), states),
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const name = answer.name.trim();
  const lists = outlineOf(buffer);
  // After the file's last machine, else its sequences, events or variables, so it reads before the rules that start it.
  const after = lists.machines.at(-1) ?? lists.sequences.at(-1) ?? lists.events.at(-1) ?? lists.variables.at(-1) ?? lists.imports.at(-1) ?? null;
  const code = edits.newMachine(buffer.index.eol, name, answer.scope === 'player', splitNames(answer.states));
  await applyText(buffer, edits.insertBlock(buffer.index, after?.r ?? null, code));
  const ordinal = outlineOf(buffer).machines.findIndex(item => item.name === name);
  if (ordinal >= 0) select({ list: 'machines', ordinal });
  toast(`Added machine ${name}. Open its states to give them actions, then start it from a rule with "Start ${name}".`, 8000);
}

async function addState(buffer, item, name) {
  name = name.trim();
  if (!name) { render(); return; }
  const problem = stateNameProblem(item.name, name, (item.states || []).map(other => other.name));
  if (problem) { toast(problem, 6000); startEditing('machine-add-state'); return; }
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = outlineOf(buffer).machines.find(other => other.name === item.name);
  const result = fresh ? edits.machineAddState(buffer.index, fresh, name) : null;
  if (!result) { toast('Could not find where to add it. Add it in the code.'); render(); return; }
  await applyText(buffer, result.text);
  // Open for the next one: Esc when done.
  startEditing('machine-add-state');
}

/** The state `i` of the machine called `name`, as the file reads now. */
function freshState(buffer, name, i) {
  return outlineOf(buffer).machines.find(other => other.name === name)?.states?.[i] ?? null;
}

async function addExit(buffer, machine, i) {
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = freshState(buffer, machine.name, i);
  if (!fresh?.body?.r || fresh.exitBody) { toast('Could not find the state. Change it in the code.'); return; }
  await applyText(buffer, edits.machineAddExit(buffer.index, fresh).text);
}

async function removeExit(buffer, machine, i) {
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = freshState(buffer, machine.name, i);
  if (!fresh?.body?.r || !fresh.exitBody?.r) { toast('Could not find the exit actions. Change them in the code.'); return; }
  const count = countActions(fresh.exitBody);
  if (count) {
    const before = buffer.text;
    const answer = await ask({ title: `Remove the exit actions of ${machine.name}.${fresh.name}?`,
      message: count === 1 ? 'Its exit action is deleted too.' : `Its ${count} exit actions are deleted too.`,
      buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: 'Remove', value: 'remove', class: 'danger' }] });
    if (answer !== 'remove') { render(); return; }
    if (buffer.text !== before) { toast('The file changed meanwhile. Try again.'); return; }
  }
  await applyText(buffer, edits.machineRemoveExit(buffer.index, fresh));
}

// ~ A struct ~
// A struct is a set of named fields: "struct BankTier { public Number Cost; public Number InterestRate; }". Code
// makes a value of it with {Cost: 10, InterestRate: 2}, which gives every field, and reads one as tier.Cost. So
// adding or deleting a field also changes each {…} that makes one, in every file.

/**
 * The value a new field gets in the struct values that already exist: zero, empty, an enum's first choice, or for
 * a struct type a value of it made the same way ({Amount: 0}), which null cannot stand for.
 */
function startingValue(type, depth = 0) {
  type = type.trim();
  if (/\[\]$/.test(type)) return '[]';
  // A tuple: a value for each of its types, "(0, Vector(0, 0, 0))". The names are the type's.
  const tuple = tupleElements(type);
  if (tuple && depth < 4) return `(${tuple.map(element => startingValue(element.type, depth + 1)).join(', ')})`;
  const simple = { Number: '0', Boolean: 'false', String: '""', Vector: 'Vector(0, 0, 0)' }[type];
  if (simple) return simple;
  const choices = symbols().enums.get(type);
  if (choices?.size) return `${type}.${[...choices][0]}`;
  const fields = structFieldsNamed(type);
  if (fields?.length && depth < 4) return `{${fields.map(([name, fieldType]) => `${name}: ${startingValue(fieldType ?? '', depth + 1)}`).join(', ')}}`;
  return 'null';
}

/**
 * The values of a tuple type: "(Number health, Vector)" gives [{ type: 'Number', name: 'health' }, { type: 'Vector',
 * name: 'Item2' }], a value with no name being called by its position. Null for another type.
 */
function tupleElements(type) {
  type = (type || '').trim();
  if (!type.startsWith('(') || !type.endsWith(')') || closingParenthesis(type) !== type.length - 1) return null;
  const parts = splitTopLevel(type.slice(1, -1));
  if (parts.length < 2) return null;
  // "Box<A, B> pair": the name is the last word, after a whole type (not the type after a method type's =>).
  return parts.map((part, i) => {
    const named = /^(.*[\w>\])])\s+([A-Za-z_]\w*)$/s.exec(part);
    return named && !/=>\s*$/.test(named[1]) ? { type: named[1], name: named[2] } : { type: part, name: `Item${i + 1}` };
  });
}

/** Where the parenthesis that opens `text` closes, or -1. */
function closingParenthesis(text) {
  let depth = 0;
  for (let i = 0; i < text.length; i++) {
    if (text[i] === '(') depth++;
    else if (text[i] === ')' && --depth === 0) return i;
  }
  return -1;
}

/** A project struct's fields as [name, type] pairs, or null when no project file declares a struct of that name. */
function structFieldsNamed(name) {
  for (const entry of state.projectSymbols.values()) {
    const found = (entry.structs || []).find(([structName]) => structName === name);
    if (found) return found[1];
  }
  return null;
}

/** The types offered while typing a field's type: the usual ones, then the project's own structs, classes and enums. */
function typeChoices(buffer) {
  const common = ['Number', 'Boolean', 'String', 'Vector', 'Player', 'Any', 'Number[]', 'Vector[]', 'Player[]'];
  const own = new Set();
  for (const item of outlineOf(buffer).advanced) if ((item.k === 'class' || item.k === 'enum') && item.name) own.add(item.name);
  for (const entry of state.projectSymbols.values()) {
    (entry.types || []).forEach(name => own.add(name));
    for (const [name] of entry.enums || []) own.add(name);
  }
  return [...common, ...[...own].filter(name => !common.includes(name)).sort()];
}

/** Why text cannot be a field's type, or null. */
function typeProblem(type) {
  if (!type) return 'Give the field a type, such as Number, Vector or one of your structs.';
  if (/[;{}=\n]/.test(type)) return 'A type is a name such as Number, Vector or Number[].';
  return null;
}

/** Why a field cannot have this name, or null. */
function fieldNameProblem(item, name, ignore = null) {
  if (!name) return 'Give the field a name.';
  const problem = nameProblem(name);
  if (problem) return problem;
  if ((item.members || []).some(member => member !== ignore && member.name === name)) return `${item.name} already has a member called ${name}.`;
  return null;
}

function renderStruct(main, buffer, item) {
  const fields = edits.structFields(item);
  const ordinal = state.open.ordinal;
  const others = (item.members || []).map((member, memberIndex) => ({ member, memberIndex })).filter(({ member }) => !fields.includes(member) && !member.operator);
  const title = state.editing === 'struct-name'
    ? inlineInput({ key: 'struct-name', value: item.name, label: 'Struct name', onCommit: name => renameType(buffer, item, name) })
    : h('h1', { title: 'Click to rename', onclick: () => startEditing('struct-name') }, 'Struct: ', item.name);
  main.append(h('div', { class: 'rule-head' }, title,
    item.single ? h('span', { class: 'badge', title: 'A single struct: each value is one array of its fields, in the order below.' }, 'single') : null,
    item.generics?.length ? span('badge', `<${item.generics.join(', ')}>`) : null,
    h('span', { class: 'head-tools' },
      h('button', { type: 'button', onclick: () => showUses(buffer, item.nameR, item.name, item.name) }, 'Find uses'),
      h('button', { type: 'button', class: 'danger', onclick: () => deleteType(buffer, item, 'struct') }, 'Delete struct'))));
  if (item.doc) main.append(h('p', { class: 'help-doc' }, item.doc));

  main.append(h('datalist', { id: 'struct-types' }, typeChoices(buffer).map(choice => h('option', { value: choice }))));
  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `FIELDS (${fields.length})`, span('card-note', 'Type')),
    fields.length ? h('ul', { class: 'rows enum-rows' }, fields.map((field, i) => structFieldRow(buffer, item, field, i, fields.length)))
      : h('p', { class: 'empty-note' }, 'No fields yet: a struct needs at least one.'),
    h('button', { type: 'button', class: 'add-row', onclick: () => addStructField(buffer, item) }, '+ Add field')));

  const example = fields.slice(0, 3).map(field => `${field.name}: …`).join(', ') + (fields.length > 3 ? ', …' : '');
  main.append(h('p', { class: 'muted enum-note' },
    `Code makes a ${item.name} with {${example}}, giving every field, and reads one as value.${fields[0]?.name ?? 'Field'}. `
    + `Renaming a field changes it everywhere it is used, in every file. Adding or deleting one also changes each {…} that makes a ${item.name}.`));
  renderOperators(main, buffer, item);

  if (!others.length) return;
  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `OTHER MEMBERS (${others.length})`),
    h('div', { class: 'card-body' }, h('table', { class: 'table' },
      h('tr', null, h('th', null, 'Name'), h('th', null, 'Kind'), h('th', null, 'Type')),
      others.map(({ member, memberIndex }) => h('tr', null,
        h('td', null, member.k === 'function' && member.body
          ? h('button', { type: 'button', class: 'link', onclick: () => select({ list: 'advanced', ordinal, member: memberIndex }) }, member.name + '()')
          : member.name),
        h('td', null, member.k === 'function' ? (member.macro ? 'macro' : 'method') : member.macro || member.k === 'macroVar' ? 'macro' : 'static value'),
        h('td', null, member.k === 'function' ? (member.ret ?? '') : typeName(member.type))))))));
  main.append(h('div', { class: 'sealed' }, h('strong', null, 'Methods and other members are edited in the Code view for now.'),
    h('p', null, 'Methods open like subroutines: click one above.'), codeButton(buffer, item.r)));
}

// ~ A record ~
// A record is a struct of values that never change: "record Stats(Number Hp, Number Speed = 5);". Code makes one with
// new Stats(100) (Speed is 5 when left out), a changed copy with "stats with { Hp = 50 }", and compares two with ==.

/** A record's values: its fields, made from what its parentheses hold. */
function recordValues(item) {
  return (item.members || []).filter(member => member.recordField);
}

function renderRecord(main, buffer, item, problems) {
  const values = recordValues(item);
  const ordinal = state.open.ordinal;
  const others = (item.members || []).map((member, memberIndex) => ({ member, memberIndex })).filter(({ member }) => !member.recordField && !member.operator);
  const title = state.editing === 'record-name'
    ? inlineInput({ key: 'record-name', value: item.name, label: 'Record name', onCommit: name => renameType(buffer, item, name) })
    : h('h1', { title: 'Click to rename', onclick: () => startEditing('record-name') }, 'Record: ', item.name);
  main.append(h('div', { class: 'rule-head' }, title,
    item.generics?.length ? span('badge', `<${item.generics.join(', ')}>`) : null,
    h('span', { class: 'head-tools' },
      h('button', { type: 'button', onclick: () => showUses(buffer, item.nameR, item.name, item.name) }, 'Find uses'),
      h('button', { type: 'button', class: 'danger', onclick: () => deleteType(buffer, item, 'record') }, 'Delete record'))));
  if (item.doc) main.append(h('p', { class: 'help-doc' }, item.doc));

  const rows = values.map((value, i) => ({ key: 'v' + i, range: value.r }));
  const assigned = assignProblems(problemsInside(problems, item.r), rows);
  const recordContext = context(buffer);
  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `VALUES (${values.length})`, span('card-note', 'Type · when left out')),
    values.length ? h('ul', { class: 'rows enum-rows class-rows' }, values.map((value, i) => {
      const key = 'v' + i;
      const nameCell = state.editing === 'record-value:' + i
        ? inlineInput({ key: 'record-value:' + i, value: value.name, label: 'Value name', onCommit: name => renameStructField(buffer, item, value, name) })
        : h('span', { class: 'w-var', ondblclick: () => startEditing('record-value:' + i) }, value.name);
      const rowProblems = assigned.get(rows[i]);
      return h('li', { class: ['row', state.activeRow === key && 'active', rowProblems && 'has-error'].filter(Boolean).join(' '), onclick: () => activate(key, null) },
        span('number', String(i + 1)),
        h('div', { class: 'enum-cells' },
          h('span', { class: 'enum-name' }, value.cm ? span('comment', value.cm) : null, nameCell),
          h('span', { class: 'member-type' }, span('w-type', typeName(value.type))),
          h('span', { class: 'member-value' }, value.value ? expressionWords(value.value, recordContext) : span('w-default', 'needed')),
          problemSummary(rowProblems)),
        h('span', { class: 'tools' },
          rowTool('Rename', () => startEditing('record-value:' + i)),
          rowTool('Uses', () => showUses(buffer, value.nameR, value.name, `${item.name}.${value.name}`))));
    })) : h('p', { class: 'empty-note' }, 'No values yet: a record needs at least one.'),
    h('button', { type: 'button', class: 'add-row', onclick: () => addRecordValue(buffer, item) }, '+ Add value')));

  const first = values[0]?.name ?? 'Value';
  main.append(h('p', { class: 'muted enum-note' },
    `Code makes a ${item.name} with new ${item.name}(${values.map(value => '…').join(', ')}), its values in order, and a changed copy with `
    + `copy = value with { ${first} = … }. Its values can't be assigned one by one, and == compares every value. Renaming a value changes it everywhere it is used.`));
  renderOperators(main, buffer, item);

  if (!others.length) return;
  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `MEMBERS (${others.length})`),
    h('div', { class: 'card-body' }, h('table', { class: 'table' },
      h('tr', null, h('th', null, 'Name'), h('th', null, 'Kind'), h('th', null, 'Type')),
      others.map(({ member, memberIndex }) => h('tr', null,
        h('td', null, member.k === 'function' && member.body
          ? h('button', { type: 'button', class: 'link', onclick: () => select({ list: 'advanced', ordinal, member: memberIndex }) }, member.name + '()')
          : member.name),
        h('td', null, member.k === 'function' ? (member.macro ? 'macro' : 'method') : member.macro || member.k === 'macroVar' ? 'macro' : 'static value'),
        h('td', null, member.k === 'function' ? (member.ret ?? '') : typeName(member.type))))))));
  main.append(h('div', { class: 'sealed' }, h('strong', null, 'Members are edited in the Code view for now.'), codeButton(buffer, item.r)));
}

/** "+ Add value": a value at the end of the parentheses, with the value it has when left out, so new Name(…) still works. */
async function addRecordValue(buffer, item) {
  const answer = await askFields({
    title: `Add a value to ${item.name}`,
    message: `Each ${item.name} has its own. Code that makes one with new ${item.name}(…) without it gets the value given here.`,
    okLabel: 'Add value',
    fields: [
      { key: 'name', label: 'Name', placeholder: 'Armor' },
      { key: 'type', label: 'Type', value: 'Number', list: typeChoices(buffer) },
      { key: 'value', label: 'When left out', value: '0' },
    ],
    check: ({ name, type, value }) => {
      name = name.trim();
      if (!name) return 'Give the value a name.';
      if (recordValues(item).some(other => other.name === name)) return `${item.name} has a value called ${name} already.`;
      return nameProblem(name) ?? typeProblem(type.trim()) ?? (value.trim() ? null : 'Give it a value for when it is left out, such as 0.');
    },
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = outlineOf(buffer).advanced.find(other => other.k === 'class' && other.name === item.name) ?? item;
  if (!fresh.record?.closeR) { toast('Could not find where the values of this record go. Add it in the code.', 6000); return; }
  const at = buffer.index.start(fresh.record.closeR);
  const code = `${recordValues(fresh).length ? ', ' : ''}${answer.type.trim()} ${answer.name.trim()} = ${answer.value.trim()}`;
  await applyText(buffer, edits.applyEdits(buffer.text, [[at, at, code]]));
  toast(`Added ${item.name}.${answer.name.trim()}.`);
}

// ~ Operators ~
// A struct or record can give operators (OperatorOverloads.cs): "public Vec2 operator +(Vec2 left, Vec2 right): {X:
// left.X + right.X, Y: left.Y + right.Y};" makes spot + step work on two Vec2 values, compiled as if written field by
// field. One value is the struct; the other can be anything, on either side (2 * spot). +=, -= and the others use the
// operator, and != is the opposite of == when only == is given.

/** The operators "+ Add operator" offers: [choice, label]. -value and !value take one value. */
const OPERATOR_CHOICES = [
  ['+', '+ (add)'], ['-', '- (subtract)'], ['*', '* (multiply)'], ['/', '/ (divide)'], ['%', '% (remainder)'], ['^', '^ (raise to a power)'],
  ['==', '== (the same)'], ['!=', '!= (not the same)'], ['<', '< (less than)'], ['<=', '<= (at most)'], ['>', '> (more than)'], ['>=', '>= (at least)'],
  ['-value', '-value (the negative)'], ['!value', '!value (not)'],
];
const OPERATOR_MATH = new Set(['+', '-', '*', '/', '%', '^']);
const OPERATOR_COMPARE = new Set(['==', '!=', '<', '<=', '>', '>=']);

/** What the picker and other pages need of an operator: { op, params (types), ret, value (a value after :), block }. */
function operatorInfo(member) {
  return { op: member.name, params: (member.params || []).map(parameter => parameter.type ?? null), ret: member.ret ?? null,
    value: member.macroValue ?? null, block: !!member.body };
}

/** How code uses an operator: "Vec2 + Vec2", "-Vec2". */
function operatorShape(member) {
  const types = (member.params || []).map(parameter => typeName(parameter.type) || '?');
  return types.length === 1 ? member.name + types[0] : `${types[0] ?? '?'} ${member.name} ${types[1] ?? '?'}`;
}

/** The OPERATORS card of a struct's or record's page: each operator, what it gives and its value, and "+ Add operator". */
function renderOperators(main, buffer, item) {
  const ordinal = state.open.ordinal;
  const operators = (item.members || []).map((member, memberIndex) => ({ member, memberIndex })).filter(({ member }) => member.operator);
  main.append(h('section', { class: 'card operators' },
    h('div', { class: 'card-head' }, `OPERATORS (${operators.length})`, span('card-note', 'Gives · value')),
    operators.length ? h('ul', { class: 'rows enum-rows class-rows' }, operators.map(({ member, memberIndex }, i) => operatorRow(buffer, item, member, i, () => select({ list: 'advanced', ordinal, member: memberIndex }))))
      : h('p', { class: 'empty-note' }, `No operators yet: with +, code could add two ${item.name} values as it adds numbers, a + b.`),
    h('button', { type: 'button', class: 'add-row', onclick: () => addOperator(buffer, item) }, '+ Add operator')));
  if (!operators.length) return;
  const first = operators[0].member;
  const use = (first.params || []).length === 1 ? `${first.name}a` : `a ${first.name} b`;
  main.append(h('p', { class: 'muted enum-note' },
    `Code uses an operator as it uses one for numbers: ${use}, with ${article(item.name)} for a, runs ${item.name}'s own ${first.name}. `
    + 'A value after : is worked out where it is used, as if written there; an operator with actions runs them each time, so it can\'t be used in a condition. '
    + '+=, -= and the others use the operator, and != is the opposite of == when only == is given.'));
}

function operatorRow(buffer, item, member, i, open) {
  const key = 'o' + i;
  const editing = state.editing === 'operator-value:' + i;
  const shape = operatorShape(member);
  const value = member.body
    ? h('button', { type: 'button', class: 'link', onclick: event => { event.stopPropagation(); open(); } }, 'actions')
    : editing
      ? inlineInput({ key: 'operator-value:' + i, value: member.macroValueR ? buffer.index.slice(member.macroValueR) : '', label: 'Value',
          onCommit: text => setOperatorValue(buffer, member, text) })
      : member.macroValue ? h('span', { class: 'w-code', ondblclick: () => member.macroValueR && startEditing('operator-value:' + i) }, member.macroValue)
      : span('w-missing', 'no value');
  const types = (member.params || []).map(parameter => span('w-type', typeName(parameter.type) || '?'));
  return h('li', { class: ['row', state.activeRow === key && 'active'].filter(Boolean).join(' '), onclick: () => activate(key, null) },
    span('number', String(i + 1)),
    h('div', { class: 'enum-cells' },
      h('span', { class: 'enum-name operator-shape', title: `${shape}: ${item.name}'s operator ${member.name}` }, member.doc ? span('comment', member.doc) : null,
        types.length === 1 ? [span('w-op', member.name), types[0]] : [types[0], span('w-op', ` ${member.name} `), types[1]]),
      h('span', { class: 'member-type' }, member.ret ? span('w-type', typeName(member.ret)) : span('w-missing', 'nothing')),
      h('span', { class: 'member-value' }, value)),
    h('span', { class: 'tools' },
      member.body ? rowTool('Open', open) : rowTool('Edit', () => startEditing('operator-value:' + i), { disabled: !member.macroValueR }),
      rowTool('Uses', () => showUses(buffer, member.nameR, shape)),
      rowTool('Delete', () => deleteOperator(buffer, item, member), { class: 'danger' })));
}

/** A first value for a new operator, made field by field: {X: left.X + right.X, Y: left.Y + right.Y} for +,
 * left.X == right.X && left.Y == right.Y for ==. An order (<) compares the first field. */
function operatorValue(item, op, leftType, rightType, gives) {
  const fields = (item.record ? recordValues(item) : edits.structFields(item)).map(field => field.name);
  const own = type => type === item.name;
  const make = parts => item.record ? `new ${item.name}(${parts.join(', ')})` : `{${fields.map((field, i) => `${field}: ${parts[i]}`).join(', ')}}`;
  if (op === '-value') return own(gives) ? make(fields.map(field => `-value.${field}`)) : `-value.${fields[0]}`;
  if (op === '!value') return fields.map(field => `!value.${field}`).join(' && ');
  const pair = field => [own(leftType) ? `left.${field}` : 'left', own(rightType) ? `right.${field}` : 'right'];
  if (op === '==') return fields.map(field => pair(field).join(' == ')).join(' && ');
  if (op === '!=') return fields.map(field => pair(field).join(' != ')).join(' || ');
  if (OPERATOR_MATH.has(op) && own(gives)) return make(fields.map(field => pair(field).join(` ${op} `)));
  return pair(fields[0]).join(` ${op} `);
}

/** "+ Add operator": which operator, the types of its values and what it gives; the editor writes a first value. */
async function addOperator(buffer, item) {
  const kind = item.record ? 'record' : 'struct';
  if (!(item.record ? recordValues(item) : edits.structFields(item)).length) {
    toast(`Give ${item.name} a ${item.record ? 'value' : 'field'} first: an operator works on them.`, 6000);
    return;
  }
  const usual = op => OPERATOR_COMPARE.has(op) || op === '!value' ? 'Boolean' : item.name;
  let givesTyped = false;
  const symbolOf = op => op === '-value' ? '-' : op === '!value' ? '!' : op;
  const answer = await askFields({
    title: `Add an operator to ${item.name}`,
    message: `Code then uses it as it uses the operator for numbers: with +, a + b adds two ${item.name} values. `
      + `The editor writes a first value for it, ${kind === 'record' ? 'value by value' : 'field by field'}: change it in the code if it should do something else.`,
    okLabel: 'Add operator',
    fields: [
      { key: 'op', label: 'Operator', value: '+', choices: OPERATOR_CHOICES },
      { key: 'left', label: 'Left value', value: item.name, list: typeChoices(buffer) },
      { key: 'right', label: 'Right value', value: item.name, list: typeChoices(buffer) },
      { key: 'gives', label: 'Gives', value: item.name, list: typeChoices(buffer) },
    ],
    onInput: (key, inputs) => {
      const one = inputs.op.value.endsWith('value');
      inputs.right.closest('label').hidden = one;
      inputs.left.closest('label').querySelector('.ask-label').textContent = one ? 'Value' : 'Left value';
      if (key === 'gives') givesTyped = true;
      else if (key === 'op' && !givesTyped) inputs.gives.value = usual(inputs.op.value);
    },
    check: ({ op, left, right, gives }) => {
      const one = op.endsWith('value');
      const types = one ? [left.trim()] : [left.trim(), right.trim()];
      if (types.some(type => !type) || !gives.trim()) return `Give each value a type, and what it gives, such as Number or ${item.name}.`;
      const wrong = [...types, gives.trim()].find(type => typeProblem(type));
      if (wrong !== undefined) return `${wrong} is not a type: a type is a name such as Number, Vector or ${item.name}.`;
      if (!types.includes(item.name)) return one ? `The value must be a ${item.name}: an operator works on the ${kind} it is in.`
        : `One of the values must be a ${item.name}: an operator works on the ${kind} it is in.`;
      const symbol = symbolOf(op);
      const same = edits.typeOperators(item).find(member => member.name === symbol && (member.params || []).length === types.length
        && member.params.every((parameter, i) => parameter.type === types[i]));
      if (same) return `${item.name} already has ${operatorShape(same)}.`;
      return null;
    },
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = outlineOf(buffer).advanced.find(other => other.k === 'class' && other.name === item.name) ?? item;
  const one = answer.op.endsWith('value');
  const symbol = symbolOf(answer.op);
  const left = answer.left.trim(), right = answer.right.trim(), gives = answer.gives.trim();
  const parameters = one ? `${left} value` : `${left} left, ${right} right`;
  const code = `public ${gives} operator ${symbol}(${parameters}): ${operatorValue(fresh, answer.op, left, right, gives)};`;
  const text = edits.typeAddOperator(buffer.index, fresh, code);
  if (!text) { toast(`Could not find where the members of ${item.name} go. Add the operator in the Code view.`, 6000); return; }
  await applyText(buffer, text);
  const shape = one ? `${symbol}${left}` : `${left} ${symbol} ${right}`;
  toast(`Added ${shape}. Its value is ${kind === 'record' ? 'value by value' : 'field by field'}: change it on this page or in the code.`, 6000);
}

/** A new value for an operator with a value after :. */
async function setOperatorValue(buffer, member, text) {
  text = text.trim().replace(/;\s*$/, '');
  if (!member.macroValueR || text === buffer.index.slice(member.macroValueR)) { render(); return; }
  if (!text) { toast('An operator needs a value: what it gives.', 6000); render(); return; }
  await applyText(buffer, edits.replaceRange(buffer.index, member.macroValueR, text));
}

async function deleteOperator(buffer, item, member) {
  const shape = operatorShape(member);
  const before = buffer.text;
  const result = await findUses(buffer, member.nameR, shape);
  if (!(await confirmDelete(`Delete ${shape}?`, result, usesOnly(result)))) { render(); return; }
  if (buffer.text !== before) { toast('The file changed meanwhile. Try again.'); return; }
  state.activeRow = null;
  await applyText(buffer, edits.deleteMember(buffer.index, member));
  toast(`Deleted ${shape} from ${item.name}. Undo brings it back.`);
}

/**
 * The picker's Operators group, for variables of structs with operators: "Global.spot += …" (an action) changes spot
 * with Vec2's +, and "Global.spot == …" (a condition) compares with its ==. A struct's operators take the struct on
 * the left here; the value on the right starts as the type's starting value.
 */
function operatorEntries(mode, nodeContext, { playerVariables = true } = {}) {
  const known = nodeContext.symbols;
  const locals = nodeContext.locals ?? new Set();
  const entries = [];
  const variables = [...(nodeContext.localTypes || [])].map(([name, type]) => ({ name, type, shown: name }));
  for (const [name, type] of known.globalTypes) if (!locals.has(name)) variables.push({ name, type, shown: 'Global.' + name });
  if (playerVariables) for (const [name, type] of known.playerTypes) if (!locals.has(name)) variables.push({ name, type, shown: 'Event Player.' + name });
  for (const variable of variables) {
    for (const operator of known.structOperators?.get(variable.type) || []) {
      const [left, right] = operator.params;
      if (operator.params.length !== 2 || left !== variable.type) continue;
      const how = `${variable.type}'s operator ${operator.op}${operator.value ? ` (${operator.value})` : ''}`;
      if (mode === 'action' && OPERATOR_MATH.has(operator.op) && operator.ret === variable.type) {
        entries.push({
          name: `${variable.shown} ${operator.op}= ${typeName(right)}`,
          doc: `Sets ${variable.shown} to ${variable.shown} ${operator.op} ${article(typeName(right))}, with ${how}. Change the ${typeName(right)} it is given.`,
          code: `${variable.name} ${operator.op}= ${startingValue(right ?? '')}`,
          editAfter: true,
        });
      }
      if (mode === 'condition' && OPERATOR_COMPARE.has(operator.op) && !operator.block) {
        entries.push({
          name: `${variable.shown} ${operator.op} ${typeName(right)}`,
          doc: `Compares ${variable.shown} with ${article(typeName(right))}, with ${how}. Change the ${typeName(right)} it is compared with.`,
          code: `${variable.name} ${operator.op} ${startingValue(right ?? '')}`,
          editAfter: true,
        });
      }
    }
  }
  return entries.length ? [{ title: 'Operators', entries }] : [];
}

function structFieldRow(buffer, item, field, i, count) {
  const key = 'f' + i;
  const nameCell = state.editing === 'struct-field:' + i
    ? inlineInput({ key: 'struct-field:' + i, value: field.name, label: 'Field name', onCommit: name => renameStructField(buffer, item, field, name) })
    : h('span', { class: 'w-var', ondblclick: () => startEditing('struct-field:' + i) }, field.name);
  const typeCell = state.editing === 'struct-type:' + i
    ? inlineInput({ key: 'struct-type:' + i, value: buffer.index.slice(field.typeR), label: 'Field type', list: 'struct-types',
        onCommit: type => setStructFieldType(buffer, field, type) })
    : h('span', { class: 'w-type', ondblclick: () => field.typeR && startEditing('struct-type:' + i) }, typeName(field.type));
  const tool = (label, action, extra = {}) => h('button', { type: 'button', ...extra,
    onclick: event => { event.stopPropagation(); action(); } }, label);
  return h('li', {
    class: ['row', state.activeRow === key && 'active'].filter(Boolean).join(' '),
    onclick: () => activate(key, null),
  },
  span('number', String(i + 1)),
  h('div', { class: 'enum-cells' },
    h('span', { class: 'enum-name' }, field.cm ? span('comment', field.cm) : null, nameCell),
    h('span', { class: 'enum-value' }, typeCell)),
  h('span', { class: 'tools' },
    tool('Rename', () => startEditing('struct-field:' + i)),
    tool('Type', () => startEditing('struct-type:' + i), { disabled: !field.typeR }),
    tool('↑', () => moveStructField(buffer, item, i, -1), { title: 'Move up', 'aria-label': 'Move up', disabled: i === 0 }),
    tool('↓', () => moveStructField(buffer, item, i, 1), { title: 'Move down', 'aria-label': 'Move down', disabled: i === count - 1 }),
    tool('Uses', () => showUses(buffer, field.nameR, field.name, `${item.name}.${field.name}`)),
    tool('Delete', () => deleteStructField(buffer, item, i), { class: 'danger' })));
}

async function renameStructField(buffer, item, field, name) {
  name = name.trim();
  if (name && name !== field.name) {
    const problem = fieldNameProblem(item, name, field);
    if (problem) { toast(problem, 6000); render(); return; }
  }
  await renameSymbol(buffer, field.nameR, field.name, name, `${item.name}.${field.name}`);
}

async function setStructFieldType(buffer, field, type) {
  type = type.trim();
  if (!field.typeR || type === buffer.index.slice(field.typeR)) { render(); return; }
  const problem = typeProblem(type);
  if (problem) { toast(problem, 6000); render(); return; }
  await applyText(buffer, edits.replaceRange(buffer.index, field.typeR, type));
}

/** The text of every file the editor has open. */
function openTexts() {
  const texts = {};
  for (const open of state.buffers.values()) texts[open.path] = open.text;
  return texts;
}

/**
 * Asks the compiler for the problems every mode that uses the file would have with `text` in place of its text (the
 * other files as the editor has them). Null when it could not tell.
 */
async function diagnoseWith(buffer, text, message) {
  toast(message, 120000);
  renderBusy(true);
  try {
    return await api('diagnose', { path: buffer.path, buffers: { ...openTexts(), [buffer.path]: text }, entry: state.entry });
  } catch {
    return null;
  } finally {
    renderBusy(false);
    $('toast').hidden = true;
  }
}

/** The file paths whose text changed since `texts` (from openTexts) was taken. */
function changedSince(texts) {
  return Object.entries(texts).filter(([path, text]) => state.buffers.get(path)?.text !== text).map(([path]) => path);
}

/**
 * The editor's copy of a file to change, and the text to change: an open file's, else the text that came with the
 * compiler's answer (a file not open yet), else null when the file cannot be changed (outside the folder).
 */
function changeTarget(path, files) {
  const open = state.buffers.get(path);
  if (open) return { buffer: open, text: open.text };
  const file = files?.[path];
  return file ? { buffer: null, path, file, text: file.text } : null;
}

/** Turns changes from changeTarget into applyChanges' { buffer, text }, opening the files that are not open yet. */
function asChanges(changes) {
  return changes.map(change => ({ buffer: change.buffer ?? makeBuffer(change.path, change.file.text, change.file.bom, change.file.saved ?? change.file.text), text: change.text }));
}

async function addStructField(buffer, item) {
  let valueTyped = false;
  const answer = await askFields({
    title: `Add a field to ${item.name}`,
    message: `Each place that makes a ${item.name} ({…}) must give every field, so the editor adds the new field to them, with the value below.`,
    okLabel: 'Add field',
    fields: [
      { key: 'name', label: 'Name', placeholder: 'Damage' },
      { key: 'type', label: 'Type', value: 'Number', list: typeChoices(buffer) },
      { key: 'value', label: `Its value in the ${item.name} values made so far`, value: '0' },
    ],
    onInput: (key, inputs) => {
      if (key === 'value') valueTyped = true;
      else if (key === 'type' && !valueTyped) inputs.value.value = startingValue(inputs.type.value);
    },
    check: ({ name, type, value }) => fieldNameProblem(item, name.trim()) ?? typeProblem(type.trim())
      ?? (value.trim() ? null : 'Give the value those places get, such as 0 or null.'),
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const name = answer.name.trim(), type = answer.type.trim(), value = answer.value.trim().replace(/\s*\n\s*/g, ' ');
  const text = edits.structAddField(buffer.index, item, `public ${type} ${name};`);
  if (!text) { toast('Could not find the braces of this struct. Add the field in the Code view.'); return; }

  // The compiler finds the values that lack the new field, in every mode that uses this file.
  const before = openTexts();
  const result = await diagnoseWith(buffer, text, `Finding where ${item.name} values are made…`);
  if (changedSince(before).length) { toast('A file changed while the editor was checking. Try again.', 6000); return; }

  const lacking = (result?.diagnostics || []).filter(problem => problem.message.startsWith('Missing struct values') && problem.message.includes(`'${name}'`));
  const byFile = new Map([[buffer.path, []]]);
  for (const problem of lacking) {
    if (!byFile.has(problem.file)) byFile.set(problem.file, []);
    byFile.get(problem.file).push(problem.r);
  }
  const changes = [];
  const unchanged = [];
  let filled = 0;
  for (const [path, ranges] of byFile) {
    const target = path === buffer.path ? { buffer, text } : changeTarget(path, result?.files);
    if (!target) { unchanged.push(path); continue; }
    const index = new TextIndex(target.text);
    const additions = ranges.map(range => edits.structValueAddition(index, range, `${name}: ${value}`)).filter(Boolean);
    filled += additions.length;
    changes.push({ ...target, original: target.text, text: edits.applyEdits(target.text, additions) });
  }
  // The struct's own file always changes; another file only when a value in it got the field.
  const files = changes.filter((change, position) => position === 0 || change.text !== change.original).length;
  state.activeRow = 'f' + edits.structFields(item).length;
  await applyChanges(asChanges(changes), { label: `adding ${item.name}.${name}` });
  let message = `Added ${item.name}.${name}.`;
  if (!result) message += ` The editor could not check where ${item.name} values are made: any that lack ${name} show as errors.`;
  else if (filled) {
    message = `Added ${item.name}.${name}, and gave it ${value} in the ${filled} place${filled === 1 ? '' : 's'} that make${filled === 1 ? 's' : ''} a ${item.name}`
      + (files > 1 ? `, across ${files} files.` : '.');
  }
  if (unchanged.length) message += ` Files outside this folder were not changed: ${unchanged.map(relative).join(', ')}.`;
  toast(message + ' Undo takes it all back.', 9000);
}

async function moveStructField(buffer, item, i, direction) {
  const fields = edits.structFields(item);
  const j = i + direction;
  if (j < 0 || j >= fields.length) return;
  if (item.single) {
    const answer = await ask({
      title: 'Moving changes the order of the array',
      message: `${item.name} is a single struct: each value is one array of its fields, in order, so moving ${fields[i].name}`
        + ` swaps its place with ${fields[j].name}. Code that names the fields keeps working. Code that reads the array by`
        + ' position, such as a number index or a function that builds the array, would change meaning.',
      buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: 'Move', value: 'move' }],
    });
    if (answer !== 'move') return;
  }
  const text = edits.structMoveField(buffer.index, item, i, direction);
  if (!text) { toast('These fields share a line. Move them in the Code view.', 6000); return; }
  state.activeRow = 'f' + j;
  await applyText(buffer, text);
}

async function deleteStructField(buffer, item, i) {
  const fields = edits.structFields(item);
  const field = fields[i];
  if (fields.length === 1) {
    await ask({ title: `${item.name} needs a field`, message: `${field.name} is the only field of ${item.name}, and a struct needs at least one.`
      + ' Add another field first, or delete the whole struct.', buttons: [{ label: 'OK', value: 'ok', autofocus: true }] });
    return;
  }
  const before = buffer.text;
  const result = await findUses(buffer, field.nameR, field.name);
  // The places that make a value ({Cost: 10}) lose the field with it; other uses (tier.Cost) break.
  const removals = new Map();
  const breaks = [];
  for (const link of usesOnly(result)) {
    const target = changeTarget(link.path, result.files);
    const removal = target && edits.structValueRemoval(new TextIndex(result.sent[link.path] ?? target.text), link.r);
    if (!removal) { breaks.push(link); continue; }
    if (!removals.has(link.path)) removals.set(link.path, { target, edits: [] });
    removals.get(link.path).edits.push(removal);
  }
  const valueCount = [...removals.values()].reduce((sum, entry) => sum + entry.edits.length, 0);
  const shifted = item.single && i < fields.length - 1;
  const message = [
    !result.found ? USES_UNKNOWN
      : breaks.length ? `It is used in ${breaks.length} place${breaks.length === 1 ? '' : 's'}. Deleting it breaks ${breaks.length === 1 ? 'that place' : 'them'}: they show as errors until changed.`
      : 'Nothing reads or sets it.',
    valueCount ? `It is also taken out of the ${valueCount} place${valueCount === 1 ? '' : 's'} that make${valueCount === 1 ? 's' : ''} a ${item.name} ({${field.name}: …}).` : '',
    shifted ? `${item.name} is a single struct, so the fields after ${field.name} move down a place in its arrays.` : '',
  ].filter(Boolean).join(' ');
  const answer = await ask({ title: `Delete ${item.name}.${field.name}?`, message, items: breaks.map(describeUse),
    buttons: [{ label: 'Cancel', value: 'cancel', autofocus: true }, { label: breaks.length || !result.found ? 'Delete anyway' : 'Delete', value: 'delete', class: 'danger' }] });
  if (answer !== 'delete') { render(); return; }
  if (buffer.text !== before || changedSince(result.sent).length) { toast('A file changed meanwhile. Try again.'); return; }

  const own = removals.get(buffer.path)?.edits ?? [];
  removals.delete(buffer.path);
  const changes = [{ buffer, text: edits.applyEdits(buffer.text, [edits.structFieldRemoval(buffer.index, field), ...own]) }];
  for (const { target, edits: fileEdits } of removals.values()) changes.push({ ...target, text: edits.applyEdits(target.text, fileEdits) });
  state.activeRow = null;
  await applyChanges(asChanges(changes), { label: `deleting ${item.name}.${field.name}` });
  toast(`Deleted ${item.name}.${field.name}${valueCount ? ` and took it out of ${valueCount} ${item.name} value${valueCount === 1 ? '' : 's'}` : ''}. Undo brings it back.`, 8000);
}

async function addStruct(buffer) {
  if (!buffer) return;
  const answer = await askFields({
    title: 'New struct',
    message: 'A struct keeps values that belong together, such as a shop item\'s cost and stock. It starts with one field; add more on its page.',
    okLabel: 'Add struct',
    fields: [
      { key: 'name', label: 'Struct name', placeholder: 'ShopItem' },
      { key: 'field', label: 'First field', placeholder: 'Cost' },
      { key: 'type', label: 'Its type', value: 'Number', list: typeChoices(buffer) },
    ],
    check: ({ name, field, type }) => {
      name = name.trim();
      if (!name) return 'Give the struct a name.';
      const problem = nameProblem(name);
      if (problem) return problem;
      if (typeNames(buffer).has(name)) return `There is already a type called ${name}. Pick another name.`;
      return fieldNameProblem({ name, members: [] }, field.trim()) ?? typeProblem(type.trim());
    },
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const name = answer.name.trim();
  const lastStruct = outlineOf(buffer).advanced.filter(item => item.k === 'class' && item.kind === 'struct').at(-1);
  const block = edits.newStruct(buffer.index.eol, name, `public ${answer.type.trim()} ${answer.field.trim()};`);
  await applyText(buffer, edits.insertBlock(buffer.index, lastStruct?.r ?? null, block));
  const ordinal = outlineOf(buffer).advanced.findIndex(item => item.k === 'class' && item.name === name);
  if (ordinal >= 0) select({ list: 'advanced', ordinal });
  toast(`Added struct ${name}. Code makes one with {${answer.field.trim()}: …}.`, 6000);
}

/**
 * A type in words: "define" declares a variable that can hold anything, which the workshop just calls a variable,
 * and a collection says what it holds ("Queue of Vector").
 */
function typeName(type) {
  return friendlyType(type, symbols().notCollections);
}

function renderVariables(main, buffer, variables) {
  const variableContext = context(buffer);
  const notCollections = variableContext.symbols.notCollections;
  main.append(h('div', { class: 'rule-head' }, h('h1', null, 'Variables'), span('muted', relative(buffer.path))));
  // Properties at the top of the file have a card of their own. A variable that is neither global nor player has no
  // scope at all (the server leaves nulls out), so it goes in the last table.
  const inTable = (variable, scope) => (variable.scope ?? null) === scope && !(!scope && isProperty(variable));
  const table = scope => h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `${scope === 'global' ? 'GLOBAL' : scope === 'player' ? 'PLAYER' : 'OTHER'} (${variables.filter(variable => inTable(variable, scope)).length})`,
      scope ? h('button', { type: 'button', onclick: () => addVariable(buffer, scope) }, `+ Add ${scope} variable`) : null),
    h('div', { class: 'card-body' }, h('table', { class: 'table' },
      h('tr', null, h('th', null, 'Name'), h('th', null, 'Type'), h('th', null, 'ID'), h('th', null, 'Starts as'), h('th', null, '')),
      variables.filter(variable => inTable(variable, scope)).map(variable => {
        const key = 'var:' + wholeItemName(variable);
        // One in a namespace: its value reads that namespace's names alone.
        const valueContext = variable.ns ? context(buffer, null, { namespace: variable.ns }) : variableContext;
        const what = `${scope === 'player' ? 'player' : scope === 'global' ? 'global' : ''} variable ${variable.name}`.trim();
        return h('tr', null,
          h('td', { class: 'w-var' }, state.editing === key && variable.nameR
            ? inlineInput({ key, value: variable.name, label: 'Variable name', onCommit: name => renameSymbol(buffer, variable.nameR, variable.name, name, what) })
            : [variable.name, ...wordChips(variable), ...tagChips(buffer, variable),
              variable.ns ? h('span', { class: 'ns-tag', title: `In namespace ${variable.ns}: code elsewhere writes ${variable.ns}.${variable.name}` }, variable.ns) : null]),
          h('td', { class: 'muted', title: variable.type && variable.type !== 'define' ? variable.type : null }, friendlyType(variable.type, notCollections)),
          h('td', { class: 'muted' }, variable.id ?? ''),
          // A collection without a value of its own starts empty, not as 0; a cooldown starts ready.
          h('td', null, variable.value ? expressionWords(variable.value, valueContext)
            : span('muted', COLLECTIONS[parseCollectionType(variable.type, notCollections)?.kind]?.startsAs ?? '—'),
            hasTag(variable, 'Setting') ? span('muted', ', or what the lobby sets') : null),
          h('td', { class: 'row-tools' }, variable.nameR ? [
            h('button', { type: 'button', onclick: () => startEditing(key) }, 'Rename'),
            h('button', { type: 'button', onclick: () => showUses(buffer, variable.nameR, variable.name, variable.name) }, 'Uses'),
            canTag(variable) ? h('button', { type: 'button', onclick: () => editTags(buffer, variable) }, 'Tags…') : null] : null));
      }))));
  main.append(table('global'), table('player'));
  const properties = variables.filter(variable => !variable.scope && isProperty(variable));
  if (properties.length) main.append(topPropertiesCard(buffer, properties, variables, variableContext));
  if (variables.some(variable => inTable(variable, null))) main.append(table(null));
}

/** The properties at the top of a file: name, type, get and set ("Open set" opens its actions). */
function topPropertiesCard(buffer, properties, variables, variableContext) {
  return h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `PROPERTIES (${properties.length})`, span('card-note', 'Type · get · set')),
    h('ul', { class: 'rows enum-rows class-rows' }, properties.map((property, i) => {
      const set = property.property?.setR ? property.property : null;
      const openSet = () => select({ list: 'variables', ordinal: 0, set: variables.indexOf(property) });
      return h('li', { class: 'row' },
        span('number', String(i + 1)),
        h('div', { class: 'enum-cells' },
          h('span', { class: 'enum-name' }, property.cm ? span('comment', property.cm) : null,
            h('span', { class: 'w-var', ondblclick: set ? openSet : null, title: set ? 'Double-click to open its set' : null }, property.name),
            property.property ? null : span('member-tag', 'macro'), set?.subroutine ? span('member-tag', `subroutine "${set.subroutine}"`) : null),
          h('span', { class: 'member-type' }, span('w-type', typeName(property.type))),
          h('span', { class: 'member-value' }, span('muted', 'get '), property.value ? expressionWords(property.value, variableContext) : span('w-missing', '?')),
          h('span', { class: 'member-set' }, set ? 'set' : span('muted', 'no set'))),
        h('span', { class: 'tools' },
          set ? rowTool('Open set', openSet) : null,
          rowTool('Uses', () => showUses(buffer, property.nameR, property.name, property.name))));
    })));
}

// Tags before a variable (Tags.cs): what each does, as the Variables page says it.
const TAG_WORDS = { Setting: 'lobby setting', Hud: 'on screen', Inspect: 'logged' };

function hasTag(variable, name) {
  return (variable.tags || []).some(tag => tag.name === name);
}

/** readonly and const as chips: what can set the variable. */
function wordChips(variable) {
  const titles = { readonly: 'Only its starting value sets it', const: 'A value fixed when the code compiles: nothing sets it, and it takes no variable' };
  return (variable.attrs || []).filter(word => titles[word]).map(word => h('span', { class: 'member-tag', title: titles[word] }, word));
}

/** The variable's tags as chips; each one's title is the tag as written. */
function tagChips(buffer, variable) {
  return (variable.tags || []).filter(tag => TAG_WORDS[tag.name]).map(tag =>
    h('span', { class: 'member-tag', title: buffer.text.slice(buffer.index.start(tag.r), buffer.index.end(tag.r)) }, TAG_WORDS[tag.name]));
}

/** A name in words, as the compiler shows it in the lobby and on the screen: startWave is "Start Wave", maxHP "Max HP". */
function nameWords(name) {
  let words = '';
  for (let i = 0; i < name.length; i++) {
    const letter = name[i];
    if (letter === '_') { words += ' '; continue; }
    const upper = /[A-Z]/.test(letter);
    if (i > 0 && upper && (/[a-z0-9]/.test(name[i - 1]) || (/[A-Z]/.test(name[i - 1]) && /[a-z]/.test(name[i + 1] ?? '')))) words += ' ';
    words += words === '' || words.endsWith(' ') ? letter.toUpperCase() : letter;
  }
  return words.split(' ').filter(Boolean).join(' ');
}

/** What kind of lobby setting a variable of this type makes: 'number', 'other' (a Boolean, a Hero, an enum), or null. */
function settingKindOf(type) {
  if (type === 'Number') return 'number';
  if (type === 'Boolean' || type === 'Hero') return 'other';
  for (const entry of state.projectSymbols.values()) if ((entry.enums || []).some(([name]) => name === type)) return 'other';
  return null;
}

/** "Tags…" is for globalvars and playervars, and for macros that can be lobby settings. */
function canTag(variable) {
  return !isProperty(variable) && (variable.scope || (variable.macro && settingKindOf((variable.type || '').trim())));
}

/** A tag's values as written: its strings in order, and its named values (min: 1, location: Top). */
function tagValues(text) {
  const strings = [...text.matchAll(/"((?:[^"\\]|\\.)*)"/g)].map(match => match[1]);
  const named = Object.fromEntries([...text.replace(/"(?:[^"\\]|\\.)*"/g, '""').matchAll(/(\w+)\s*:\s*(?:Location\.)?(-?[\w.]+)/g)]
    .map(match => [match[1], match[2]]));
  return { strings, named };
}

/** "Tags…": shows the variable on the screen (@Hud), logs its changes (@Inspect), makes it a lobby setting (@Setting). */
async function editTags(buffer, variable) {
  const written = name => {
    const tag = (variable.tags || []).find(given => given.name === name);
    return tag ? buffer.text.slice(buffer.index.start(tag.r), buffer.index.end(tag.r)) : null;
  };
  const setting = written('Setting'), hud = written('Hud'), inspect = written('Inspect');
  const settingValues = tagValues(setting ?? ''), hudValues = tagValues(hud ?? '');
  const words = nameWords(variable.name);
  const kind = settingKindOf((variable.type || '').trim());
  const fields = [];
  if (variable.scope) fields.push(
    { key: 'hud', label: variable.scope === 'player' ? 'Show it on the screen: each player sees their own' : 'Show it on the screen, to everyone', checkbox: true, value: !!hud },
    { key: 'label', label: 'Label', value: hudValues.strings[0] ?? words, hidden: !hud },
    { key: 'location', label: 'Where', value: hudValues.named.location ?? 'Left', choices: [['Left', 'Left'], ['Top', 'Top'], ['Right', 'Right']], hidden: !hud },
    { key: 'inspect', label: 'Log each change to the Workshop Inspector', checkbox: true, value: !!inspect });
  if (kind) fields.push(
    { key: 'setting', label: 'A lobby setting: the host can change what it starts as', checkbox: true, value: !!setting },
    { key: 'category', label: 'Category', value: settingValues.strings[0] ?? '', placeholder: 'The game mode’s name', hidden: !setting },
    { key: 'settingName', label: 'Name in the lobby', value: settingValues.strings[1] ?? words, hidden: !setting });
  if (kind === 'number') fields.push(
    { key: 'min', label: 'Lowest', value: settingValues.named.min ?? '0', hidden: !setting },
    { key: 'max', label: 'Highest', value: settingValues.named.max ?? '100', hidden: !setting });
  const show = (inputs, keys, visible) => { for (const key of keys) if (inputs[key]) inputs[key].closest('label').hidden = !visible; };
  const answer = await askFields({
    title: `Tags of ${variable.name}`,
    message: 'Tags do common workshop jobs for a variable. A lobby setting written with a point (1.0) can take values between whole numbers.',
    okLabel: 'Save',
    fields,
    onInput: (key, inputs) => {
      if (key === 'hud') show(inputs, ['label', 'location'], inputs.hud.checked);
      if (key === 'setting') show(inputs, ['category', 'settingName', 'min', 'max'], inputs.setting.checked);
    },
    check: answer => {
      const quoted = value => /["\\]/.test(value);
      if (answer.hud && (!answer.label.trim() || quoted(answer.label))) return 'Give the label in words, without " or \\.';
      if (!answer.setting) return null;
      if (!answer.category.trim() || quoted(answer.category)) return 'Give the category the setting goes in, such as the game mode’s name, without " or \\.';
      if (!answer.settingName.trim() || quoted(answer.settingName)) return 'Give the setting a name, without " or \\.';
      if (kind !== 'number') return null;
      const number = /^-?\d+(\.\d+)?$/;
      if (!number.test(answer.min.trim()) || !number.test(answer.max.trim())) return 'The lowest and highest values are numbers, such as 0 and 100.';
      if (Number(answer.min) > Number(answer.max)) return 'The lowest value is above the highest.';
      return null;
    },
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }

  // A tag that is kept as it was keeps its text (and anything else written in it, such as order:).
  const wanted = {};
  if (kind) {
    const same = setting && answer.category === settingValues.strings[0] && answer.settingName === (settingValues.strings[1] ?? words)
      && (kind !== 'number' || (answer.min.trim() === (settingValues.named.min ?? '0') && answer.max.trim() === (settingValues.named.max ?? '100')));
    const order = settingValues.named.order ? `, order: ${settingValues.named.order}` : '';
    wanted.Setting = !answer.setting ? null : same ? setting
      : `@Setting("${answer.category.trim()}", "${answer.settingName.trim()}"${kind === 'number' ? `, min: ${answer.min.trim()}, max: ${answer.max.trim()}` : ''}${order})`;
  }
  if (variable.scope) {
    const same = hud && answer.label === (hudValues.strings[0] ?? words) && answer.location === (hudValues.named.location ?? 'Left');
    wanted.Hud = !answer.hud ? null : same ? hud : `@Hud("${answer.label.trim()}"${answer.location === 'Left' ? '' : `, location: ${answer.location}`})`;
    wanted.Inspect = answer.inspect ? inspect ?? '@Inspect' : null;
  }
  const text = edits.setTags(buffer.index, variable, wanted);
  if (text === null) { toast('Nothing changed.'); return; }
  await applyText(buffer, text);
  const said = [answer.hud && 'on the screen', answer.inspect && 'logged to the Workshop Inspector', answer.setting && 'a lobby setting'].filter(Boolean);
  toast(said.length ? `${variable.name} is ${said.join(', ').replace(/, ([^,]*)$/, ' and $1')}.` : `${variable.name} has no tags now.`, 6000);
}

// What "+ Add … variable" offers a variable to hold: one value, or one of the library's collections or timers.
const HOLDS = [['', 'One value'], ...Object.entries(COLLECTIONS).map(([kind, info]) => [kind, info.holds])];

/** Whether a variable of this type can be marked '?' (may be null): a Player, one of the project's classes, an interface. */
function canBeNullType(type) {
  const base = type.replace(/\?$/, '');
  if (base === 'Player') return true;
  for (const entry of state.projectSymbols.values()) if ((entry.classes || []).some(info => info.name === base)) return true;
  return interfaceNames().has(base);
}

/** The types a collection can hold: the usual ones (arrays too: each is kept as one value), not structs. */
function elementTypeChoices(buffer) {
  const structs = new Set();
  for (const entry of state.projectSymbols.values()) for (const [name] of entry.structs || []) structs.add(name);
  return typeChoices(buffer).filter(type => !structs.has(type.replace(/(\[\])+$/, '')) && !COLLECTIONS[type]);
}

/** Why a collection cannot hold this type, or null. The compiler refuses the same, with its own words. */
function elementTypeProblem(type, label) {
  const problem = typeProblem(type);
  if (problem) return `${label}: ${problem}`;
  const held = parseCollectionType(type.replace(/(\s*\[\s*\])+$/, ''), symbols().notCollections);
  if (held?.args.length) return `${label}: a collection cannot hold other collections. Use a class that keeps one.`;
  // Point, Point[] and a generic struct's Pair<Number> are all structs, and so are the library's timers (Cooldown).
  const base = type.replace(/(\s*\[\s*\])+$/, '').replace(/\s*<.*>\s*$/s, '');
  if (held || structFieldsNamed(base)) return `${label}: ${base} is a struct, and a collection holds values that are not structs (Number, Player, Vector, a class...).`;
  return null;
}

/** An edit putting a line at `at`, a line's start; after a line that has no line break, one comes first. */
function lineInsertion(index, at, line) {
  const needsBreak = at > 0 && index.text[at - 1] !== '\n';
  return [at, at, (needsBreak ? index.eol : '') + line + index.eol];
}

/** An edit adding a line that declares a variable after the file's other variables (or its imports). */
function variableInsertion(buffer, scope, line) {
  const { variables, imports } = outlineOf(buffer);
  const index = buffer.index;
  const last = variables.filter(variable => variable.scope === scope).at(-1) ?? variables.at(-1) ?? imports.at(-1);
  return lineInsertion(index, last ? edits.lineSpan(index, last.r, null).end : 0, line);
}

/** An edit adding the import of a collection's (or timer's) library module after the file's imports, or at its top. */
function collectionsImportInsertion(buffer, kind) {
  const index = buffer.index;
  const last = outlineOf(buffer).imports.at(-1);
  if (!last) return [0, 0, libraryImport(kind) + index.eol + index.eol];
  // After the whole line of the last import (its range need not cover the line).
  return lineInsertion(index, index.lineEndWithBreak(index.position(index.end(last.r))[0]), libraryImport(kind));
}

async function addVariable(buffer, scope) {
  const kindLabel = holds => holds === 'Dictionary' ? 'Key type' : holds ? 'Type of its values' : 'Type';
  // A cooldown, timer or stopwatch holds no values: it has no type to choose.
  const typeless = holds => COLLECTIONS[holds]?.args === 0;
  const answer = await askFields({
    title: `New ${scope} variable`,
    message: `Name it with letters, digits and _ only. A list, queue, set or dictionary starts empty${scope === 'player' ? ', one for each player' : ''}; a cooldown starts ready, and a timer or stopwatch stopped; Any holds any value.`,
    okLabel: 'Add variable',
    fields: [
      { key: 'name', label: 'Name' },
      { key: 'holds', label: 'Holds', value: '', choices: HOLDS },
      { key: 'type', label: kindLabel(''), value: 'Any', list: typeChoices(buffer) },
      { key: 'valueType', label: 'Value type', value: 'Number', list: elementTypeChoices(buffer), hidden: true },
      { key: 'nullable', label: 'May be null: code must check it before using it (Player?)', checkbox: true },
    ],
    onInput: (key, inputs) => {
      if (key !== 'holds') return;
      const holds = inputs.holds.value;
      inputs.nullable.closest('label').hidden = !!holds;
      inputs.type.closest('label').querySelector('.ask-label').textContent = kindLabel(holds);
      inputs.type.closest('label').hidden = typeless(holds);
      inputs.valueType.closest('label').hidden = holds !== 'Dictionary';
      // The choices offered while typing: a collection holds single values.
      const list = inputs.type.list;
      if (list) list.replaceChildren(...(holds ? elementTypeChoices(buffer) : typeChoices(buffer)).map(choice => h('option', { value: choice })));
    },
    check: ({ name, holds, type, valueType, nullable }) => {
      name = name.trim();
      if (!name) return 'Give the variable a name.';
      if (!holds && nullable && !canBeNullType(type.trim())) return 'Only a Player, a class or an interface can be null and be checked: give it one of those types.';
      const problem = nameProblem(name);
      if (problem) return problem;
      const known = symbols();
      if (outlineOf(buffer).variables.some(variable => variable.name === name) || known.globals.has(name) || known.players.has(name)) {
        return `There is a variable called ${name} already.`;
      }
      if (!holds) return typeProblem(type.trim());
      if (known.notCollections.has(holds)) return `This project declares a ${holds} type of its own, so the OSTW library's ${holds} cannot be used by that name. Pick another kind, or rename that type.`;
      if (typeless(holds)) return null;
      return elementTypeProblem(type.trim(), kindLabel(holds)) ?? (holds === 'Dictionary' ? elementTypeProblem(valueType.trim(), 'Value type') : null);
    },
  });
  if (!answer) return;
  // The file can change while the dialog is open (in VS Code's text editor): place the line in the file as it is now.
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const name = answer.name.trim(), holds = answer.holds, type = answer.type.trim();
  const declared = !holds ? (type === 'Any' ? 'define' : answer.nullable && !type.endsWith('?') ? type + '?' : type)
    : typeless(holds) ? holds
    : holds === 'Dictionary' ? `Dictionary<${type}, ${answer.valueType.trim()}>` : `${holds}<${type}>`;
  const original = buffer.text;
  const declaration = variableInsertion(buffer, scope, `${scope === 'global' ? 'globalvar' : 'playervar'} ${declared} ${name};`);
  let text = edits.applyEdits(original, [declaration]);

  // A collection needs the library's collections, and a timer its timers: the compiler says whether the mode has them.
  let imported = false;
  const group = holds ? COLLECTIONS[holds].group.toLowerCase() : null;
  if (holds) {
    const before = openTexts();
    const result = await diagnoseWith(buffer, text, `Checking that the mode has ${group}…`);
    if (changedSince(before).length) { toast('A file changed while the editor was checking. Try again.', 6000); return; }
    const moduleFile = COLLECTIONS[holds].module.split('/').pop();
    const missing = result
      ? (result.diagnostics || []).some(problem => problem.file === buffer.path && problem.message.includes(`No types by the name of '${holds}'`))
      : !original.includes(moduleFile) && !/!OSTW library\/library\.ostw/.test(original);
    if (missing) {
      text = edits.applyEdits(original, [declaration, collectionsImportInsertion(buffer, holds)]);
      imported = true;
    }
  }
  await applyText(buffer, text);
  const what = holds ? friendlyType(declared) : `${scope} variable`;
  toast(holds
    ? `Added ${name}, a ${what}${imported ? `, and the import of the OSTW library’s ${group}` : ''}. Its actions are in "+ Add action".`
    : `Added ${what} ${name}.`, 6000);
}

// ~ Namespaces: names kept apart, and usings ~
// "namespace Shapes { ... }" (or "namespace Shapes;" for a whole file) keeps the names in it apart from the rest of the
// project: other code writes Shapes.Draw(), Shapes.count, new Shapes.Circle(). "using Shapes;" at the top of a file lets
// that file write them alone. The bundled library is in the namespace Library: a project's own Set or Clamp is the one
// its code means, and Library.Set the library's.

/** "using Shapes · namespace Geometry", for the outline. */
function namespacesSummary(written, usings) {
  const parts = [...usings.map(using => `using ${using.name}`), ...written.map(ns => `namespace ${ns.name}`)];
  return parts.length ? parts.join(' · ').slice(0, 80) : 'None';
}

/** The namespace blocks of a file ("namespace Shapes { ... }"): where items can be moved. */
function namespaceBlocks(buffer) {
  return (buffer.parse?.namespaces || []).filter(ns => !ns.fileScoped && ns.keywordR && ns.openR && ns.closeR);
}

/** On an item's page: the namespace it is in, and a way to move it to another of the file's namespace blocks. */
function namespaceHead(main, buffer, root) {
  const head = main.querySelector('.rule-head');
  if (!root || !head) return;
  const blocks = namespaceBlocks(buffer);
  if (root.ns) head.querySelector('h1, input')?.after(h('span', { class: 'badge ns-badge', title: `Code elsewhere writes ${root.ns}.${root.name ?? 'Name'}, or uses it after "using ${root.ns};"` }, `in namespace ${root.ns}`));
  if (!blocks.length || !root.r) return;
  let tools = head.querySelector('.head-tools');
  if (!tools) head.append(tools = h('span', { class: 'head-tools' }));
  tools.prepend(h('button', { type: 'button', onclick: () => moveItemToNamespace(buffer, root) }, 'Move to namespace…'));
}

function renderNamespaces(main, buffer) {
  const written = buffer.parse.namespaces || [], usings = buffer.parse.usings || [];
  const problems = problemsFor(buffer.path);
  const items = Object.values(outlineOf(buffer)).flat();
  main.append(h('div', { class: 'rule-head' }, h('h1', null, 'Namespaces and usings'),
    h('span', { class: 'head-tools' }, h('button', { type: 'button', onclick: () => addNamespace(buffer) }, '+ Add namespace'))));
  main.append(h('p', { class: 'help-doc' }, 'A namespace keeps its names apart from the rest of the project, so two parts of a mode can each have '
    + 'a Spawn or a Set of their own. Code outside a namespace writes its name first: Shapes.Draw(), Shapes.count. A using '
    + 'at the top of a file lets that file write them alone. The OSTW library is in the namespace Library: when the '
    + 'project has a Set of its own, Library.Set is the library’s.'));

  const pageProblems = [...written, ...usings].flatMap(part => problemsInside(problems, part.keywordR ?? part.r));
  if (pageProblems.length) main.append(h('div', { class: 'page-problems' }, problemMessages(pageProblems)));

  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `NAMESPACES IN THIS FILE (${written.length})`),
    written.length ? h('table', { class: 'table' }, written.map((ns, i) => {
      const key = 'namespace-name:' + i;
      const own = ns.name.split('.').at(-1);
      const count = items.filter(item => item.ns === ns.name).length;
      const nameCell = state.editing === key && ns.nameR
        ? inlineInput({ key, value: own, label: 'Namespace name', onCommit: name => renameNamespace(buffer, ns, name) })
        : h('span', { class: 'w-scope ns-name', ondblclick: () => ns.nameR && startEditing(key) }, ns.name);
      return h('tr', null, h('td', null, nameCell),
        h('td', { class: 'muted' }, ns.fileScoped ? 'the whole file' : `${count} item${count === 1 ? '' : 's'}`),
        h('td', null, ns.nameR ? h('button', { type: 'button', onclick: () => startEditing(key) }, 'Rename') : null));
    })) : h('p', { class: 'empty-note' }, 'None: this file’s names are at the project’s top level.')));

  main.append(h('section', { class: 'card' },
    h('div', { class: 'card-head' }, `USINGS (${usings.length})`, h('button', { type: 'button', onclick: () => addUsingTo(buffer) }, '+ Add using')),
    usings.length ? h('table', { class: 'table' }, usings.map(using => h('tr', null,
      h('td', null, span('w-fn', 'using '), span('w-scope', using.name)),
      h('td', { class: 'muted' }, `this file writes ${using.name}’s names alone`),
      h('td', null, h('button', { type: 'button', class: 'danger', onclick: () => removeUsingFrom(buffer, using) }, 'Remove')))))
      : h('p', { class: 'empty-note' }, 'None.')));

  // Every namespace of the project, for reference.
  const all = (state.compile?.namespaces || []).filter(info => !info.lib);
  if (all.length) {
    main.append(h('section', { class: 'card' },
      h('div', { class: 'card-head' }, `IN THE PROJECT (${all.length})`),
      h('table', { class: 'table' }, all.map(info => h('tr', null, h('td', null, span('w-scope', info.name)),
        h('td', { class: 'muted' }, info.file ? `${relative(info.file)}, line ${info.line + 1}` : ''))))));
  }
}

/** The namespaces a file could add a using of: the project's (and Library), except those it uses or is in already. */
function usingChoices(buffer) {
  const used = new Set((buffer.parse?.usings || []).map(using => using.name));
  const own = new Set((buffer.parse?.namespaces || []).filter(ns => ns.fileScoped).map(ns => ns.name));
  return [...symbols().namespaces].filter(name => !used.has(name) && !own.has(name)).sort((a, b) => a.localeCompare(b));
}

async function addUsingTo(buffer) {
  const choices = usingChoices(buffer);
  if (!choices.length) {
    toast(symbols().namespaces.size ? 'This file already has a using of every namespace.' : 'This project has no namespaces yet. Use "+ Add namespace" to make one.', 6000);
    return;
  }
  const answer = await askFields({
    title: 'Add a using',
    message: 'This file can then write the namespace’s names alone: Draw() for Shapes.Draw(). When two of its usings have a name, the first one’s wins.',
    okLabel: 'Add using',
    fields: [{ key: 'name', label: 'Namespace', value: choices[0], choices: choices.map(name => [name, name]) }],
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const after = (buffer.parse.usings || []).at(-1)?.r ?? outlineOf(buffer).imports.at(-1)?.r ?? null;
  await applyText(buffer, edits.addUsing(buffer.index, after, answer.name));
  toast(`Added using ${answer.name}.`);
}

async function removeUsingFrom(buffer, using) {
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  await applyText(buffer, edits.removeUsing(buffer.index, using));
  toast(`Removed using ${using.name}. Code that wrote its names alone needs ${using.name}. before them: Problems lists it. Undo brings it back.`, 8000);
}

async function addNamespace(buffer) {
  const answer = await askFields({
    title: 'New namespace',
    message: 'A block at the end of this file. Move items into it with "Move to namespace…" on their pages. Name it with letters, digits and _, for example Shapes.',
    okLabel: 'Add namespace',
    fields: [{ key: 'name', label: 'Name', value: '', placeholder: 'Shapes' }],
    check: ({ name }) => namespaceNameProblem(name.trim()),
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const name = answer.name.trim();
  await applyText(buffer, edits.insertBlock(buffer.index, null, edits.newNamespace(buffer.index.eol, name)));
  toast(`Added namespace ${name}. Move items into it with "Move to namespace…" on their pages.`, 6000);
}

/** Why a new namespace can't be called `name`, or null. */
function namespaceNameProblem(name) {
  if (!name) return 'Give the namespace a name.';
  const problem = nameProblem(name);
  if (problem) return problem;
  if (name === 'Library') return 'Library is the OSTW library’s namespace. Pick another name.';
  return null;
}

async function renameNamespace(buffer, ns, name) {
  name = name.trim();
  const own = ns.name.split('.').at(-1);
  if (name === own) { render(); return; }
  const problem = namespaceNameProblem(name);
  if (problem) { toast(problem, 6000); render(); return; }
  // The last part of its name: Round in "namespace Shapes.Round".
  const range = [ns.nameR[2], ns.nameR[3] - own.length, ns.nameR[2], ns.nameR[3]];
  await renameSymbol(buffer, range, own, name, `namespace ${ns.name}`);
}

/** Moves an item at the top of the file into one of its namespace blocks, or out of them. */
async function moveItemToNamespace(buffer, item) {
  const blocks = namespaceBlocks(buffer);
  const inside = blocks.filter(block => contains(block.r, item.r[0], item.r[1]));
  const outermost = inside.length ? inside.reduce((outer, block) => (contains(outer.r, block.r[0], block.r[1]) ? outer : block)) : null;
  const top = (buffer.parse.namespaces || []).find(ns => ns.fileScoped)?.name ?? null;
  const current = inside.length ? inside.reduce((inner, block) => (contains(inner.r, block.r[0], block.r[1]) ? block : inner)) : null;
  const choices = [...(inside.length ? [['', top ? `${top} (the whole file’s)` : 'None: the file’s top level']] : []),
    ...blocks.filter(block => block !== current).map(block => [String(blocks.indexOf(block)), block.name])];
  if (!choices.length) { toast('This file has no other namespace to move it to.'); return; }
  const what = item.name ?? kindName(item);
  // Code doesn't name a rule or a listener: those run the same, and read the names of the namespace they are in.
  const named = item.k !== 'rule' && item.k !== 'listener';
  const answer = await askFields({
    title: `Move ${what} to a namespace`,
    message: named
      ? `Code elsewhere then writes ${current ? 'its new' : 'the'} namespace’s name before ${what}, or has a using of it. Problems lists anything that needs changing; Undo moves it back.`
      : `It runs the same, and its code can then write that namespace’s names alone. Problems lists anything that needs changing; Undo moves it back.`,
    okLabel: 'Move',
    fields: [{ key: 'to', label: 'Namespace', value: choices[0][0], choices }],
  });
  if (!answer) return;
  if (!ready(buffer)) { toast('The file is still being read. Try again in a moment.'); return; }
  const fresh = Object.values(outlineOf(buffer)).flat().find(other => String(other.r) === String(item.r)) ?? item;
  const into = answer.to === '' ? null : blocks[Number(answer.to)];
  const text = edits.moveToNamespace(buffer.index, fresh, into, into ? null : outermost);
  if (text === null) { toast('It shares its lines with other code, so it can’t be moved here. Move it in the code.', 6000); return; }
  await applyText(buffer, text);
  // Its page again, wherever it is now.
  const lists = outlineOf(buffer);
  for (const [list, found] of Object.entries(lists)) {
    const ordinal = found.findIndex(other => other.k === item.k && other.name === item.name && (other.ns ?? null) === (into?.name ?? (top && !into ? top : null)));
    if (ordinal >= 0 && list !== 'variables' && list !== 'imports') { select({ list, ordinal }); break; }
  }
  toast(`Moved ${what} to ${into ? `namespace ${into.name}` : top ?? 'the file’s top level'}.`, 6000);
}

function renderImports(main, buffer, imports) {
  main.append(h('div', { class: 'rule-head' }, h('h1', null, 'Imported files')));
  const folder = buffer.path.slice(0, buffer.path.lastIndexOf('/'));
  main.append(h('section', { class: 'card' }, h('div', { class: 'card-body' }, h('table', { class: 'table' },
    imports.map(item => {
      const name = (item.file || '').replace(/^"|"$/g, '');
      const resolved = name.startsWith('!') ? null : normalizePath(folder + '/' + name);
      const inProject = resolved && state.files.some(file => file.path === resolved);
      return h('tr', null, h('td', null, inProject
        ? h('button', { type: 'button', class: 'link', onclick: () => openFile(resolved) }, name)
        : name), h('td', { class: 'muted' }, name.startsWith('!') ? 'Comes with OSTW-Expanded' : inProject ? '' : 'Outside the project folder'));
    })))));
}

function normalizePath(path) {
  const parts = [];
  for (const part of path.split('/')) {
    if (part === '..') parts.pop();
    else if (part !== '.' && part !== '') parts.push(part);
  }
  return '/' + parts.join('/');
}

function renderSealed(main, buffer, item, label) {
  main.append(h('div', { class: 'sealed' },
    h('strong', null, `${item.name ?? label}`), h('p', null, `This ${label} is written in code. Edit it in the Code view.`),
    h('pre', { class: 'code-excerpt' }, buffer.index.slice(item.r)), codeButton(buffer, item.r)));
}

function codeButton(buffer, range) {
  return h('button', { type: 'button', onclick: () => showCode(range) }, inVsCode ? 'Edit in the text editor' : 'Edit in Code view');
}

// ~ Right panel ~

function renderStatus() {
  const status = clear($('status'));
  status.append(h('h2', null, 'Compile'));
  status.append(h('label', { class: 'field', style: 'margin-bottom:8px' }, 'Entry',
    h('select', { onchange: event => { state.entry = event.target.value; saveEntryChoice(state.entry); scheduleCompile(0); } },
      state.files.filter(file => /\.(ostw|del)$/i.test(file.path)).map(file => h('option', { value: file.path, selected: file.path === state.entry }, file.rel)))));
  const result = state.compile;
  if (state.compiling) status.append(h('div', { class: 'status-line' }, span('', 'Compiling…'), span('muted', '')));
  if (!result) return;
  if (result.error) { status.append(h('div', { class: 'status-line' }, span('w-missing', result.error))); return; }
  const errors = result.diagnostics.filter(diagnostic => diagnostic.severity === 'error').length;
  const warnings = result.diagnostics.filter(diagnostic => diagnostic.severity === 'warning').length;
  if (result.code) {
    const share = Math.min(1, result.elementCount / ELEMENT_LIMIT);
    status.append(h('div', { class: 'status-line' }, span('', 'Elements'), span('', `${result.elementCount.toLocaleString()} of ${ELEMENT_LIMIT.toLocaleString()}`)),
      h('div', { class: 'meter' }, h('span', { class: share > 0.9 ? 'high' : '', style: `width:${(share * 100).toFixed(1)}%` })));
  }
  status.append(h('div', { class: 'status-line' },
    span(errors ? 'w-missing' : 'muted', result.crash ? 'The compiler crashed.' : errors ? `${errors} error${errors === 1 ? '' : 's'}` : 'No errors'),
    span('muted', `${warnings} warning${warnings === 1 ? '' : 's'} · ${(result.milliseconds / 1000).toFixed(1)} s`)));
  if (!compileIsCurrent() && !state.compiling) status.append(h('div', { class: 'muted', style: 'font-size:12px;margin-top:4px' }, 'Changed since: compiling again shortly.'));
}

function renderProblems() {
  const box = clear($('problems'));
  const paths = new Set([state.current, ...(state.compile?.diagnostics || []).map(diagnostic => diagnostic.file)]);
  const all = [];
  for (const path of paths) if (path) for (const problem of problemsFor(path)) all.push(problem);
  box.append(h('h2', null, `Problems (${all.length})`));
  if (state.compile?.crash) box.append(h('pre', { class: 'code-excerpt' }, state.compile.crash.slice(0, 2000)));
  if (!all.length) { box.append(h('p', { class: 'muted', style: 'margin:0' }, 'None.')); return; }
  all.sort((a, b) => (a.file === state.current ? 0 : 1) - (b.file === state.current ? 0 : 1) || (a.severity === 'error' ? 0 : 1) - (b.severity === 'error' ? 0 : 1));
  for (const problem of all.slice(0, 200)) {
    box.append(h('button', { type: 'button', class: 'problem ' + problem.severity, onclick: () => goToProblem(problem) },
      span('text', problem.message), span('where', `${relative(problem.file)} · line ${problem.r[0] + 1}`)));
  }
}

async function goToProblem(problem) {
  if (problem.file !== state.current) {
    if (!state.files.some(file => file.path === problem.file)) { toast('That file is outside the project folder.'); return; }
    if (!(await openFile(problem.file))) return;
  }
  const buffer = currentBuffer();
  const lists = outlineOf(buffer);
  for (const [list, items] of Object.entries(lists)) {
    const ordinal = items.findIndex(item => item.r && contains(item.r, problem.r[0], problem.r[1]));
    if (ordinal < 0) continue;
    state.reveal = [problem.r[0], problem.r[1]];
    if (list === 'variables' || list === 'imports') select({ list, ordinal: 0 });
    else if (list === 'advanced' && !['function', 'class', 'enum'].includes(items[ordinal].k)) { showCode(problem.r); return; }
    else select({ list, ordinal, ...(items[ordinal].k === 'class' ? blockAt(items[ordinal], problem.r) : {}) });
    return;
  }
  showCode(problem.r);
}

function renderHelp() {
  const box = clear($('help'));
  if (state.uses) {
    const { title, links, searched, unknown, heading, empty } = state.uses;
    box.append(h('h2', null, `${heading ?? `Uses of ${title}`} (${unknown ? '?' : links.length})`));
    if (unknown) box.append(h('p', { class: 'help-doc' }, USES_UNKNOWN));
    else if (!links.length) box.append(h('p', { class: 'help-doc' }, `${empty ?? 'Nothing uses it'}${searched > 1 ? ` in the ${searched} modes that can see it` : ''}.`));
    // One entry per line: the links come sorted, so uses on the same line are next to each other.
    const lines = [];
    for (const link of links) {
      const last = lines.at(-1);
      if (last && last.link.path === link.path && last.link.r[0] === link.r[0]) last.count++;
      else lines.push({ link, count: 1 });
    }
    for (const { link, count } of lines.slice(0, 300)) {
      box.append(h('button', { type: 'button', class: 'problem use', onclick: () => goToProblem({ file: link.path, r: link.r }) },
        span('text', link.line),
        span('where', `${relative(link.path)} · line ${link.r[0] + 1}${count > 1 ? ` · ${count} uses` : ''}`)));
    }
    box.append(h('button', { type: 'button', class: 'close-uses', onclick: () => { state.uses = null; renderHelp(); } }, 'Close'));
    return;
  }
  box.append(h('h2', null, 'Help'));
  const element = state.activeNode ? mainElement(state.activeNode, state.vocabulary, state.activeContext) : null;
  if (!element) {
    box.append(h('p', { class: 'help-doc' }, 'Click an action or condition to see what it does. Double-click to edit it as code. Ctrl+click rules to highlight several.'));
    return;
  }
  box.append(h('div', { class: 'help-name' }, element.name), h('p', { class: 'help-doc' }, element.doc || ''));
  if (element.params?.length) box.append(h('ul', { class: 'help-params' },
    element.params.map(parameter => h('li', null, h('b', null, parameter.name), parameter.doc ? ': ' + parameter.doc : ''))));
}

// ~ Code view ~

function showCode(range) {
  if (inVsCode) { revealInVsCode(state.current, range); return; }
  setMode('code');
  if (!range) return;
  const buffer = currentBuffer();
  const area = $('code-text');
  const start = buffer.index.start(range);
  const end = buffer.index.end(range);
  area.focus();
  area.setSelectionRange(start, end);
  const lineHeight = 20;
  area.scrollTop = Math.max(0, range[0] * lineHeight - area.clientHeight / 3);
}

function setMode(mode) {
  const buffer = currentBuffer();
  // Inside VS Code, Code opens the file in VS Code's text editor beside this tab, at what is open here.
  if (inVsCode && mode === 'code') {
    const item = buffer?.parse ? openItem(outlineOf(buffer)) : null;
    revealInVsCode(state.current, item?.r ?? null);
    return;
  }
  if (state.mode === 'code' && mode === 'basic') flushCodeEdits();
  state.mode = mode;
  $('main').hidden = mode !== 'basic';
  $('code-view').hidden = mode !== 'code';
  if (mode === 'code' && buffer) {
    $('code-text').value = codeViewText(buffer);
    state.codePath = state.current;
    renderGutter(buffer.index.lineCount);
  }
  render();
}

function renderGutter(count) {
  const numbers = [];
  for (let i = 1; i <= count; i++) numbers.push(i);
  $('code-gutter').textContent = numbers.join('\n');
}

let codeTimer = null;
function onCodeInput() {
  const buffer = currentBuffer();
  if (!buffer) return;
  // Typing until a pause is one undo step: it starts from the text before the first key.
  if (!state.codeEdit) state.codeEdit = { path: buffer.path, before: buffer.text };
  renderGutter($('code-text').value.split('\n').length);
  clearTimeout(codeTimer);
  codeTimer = setTimeout(flushCodeEdits, CODE_PARSE_DELAY);
}

function flushCodeEdits() {
  clearTimeout(codeTimer);
  codeTimer = null;
  const buffer = currentBuffer();
  const typed = state.codeEdit;
  state.codeEdit = null;
  if (!buffer) return;
  const text = textFromCodeView(buffer, $('code-text').value);
  if (text === buffer.text) return;
  pushHistory({ label: 'Typing', changes: [{ path: buffer.path, before: typed?.path === buffer.path ? typed.before : buffer.text, after: text }] });
  setText(buffer, text);
}

/** A text box always uses "\n" line breaks, whatever the file uses. */
function codeViewText(buffer) {
  return buffer.text.replace(/\r\n/g, '\n');
}

/**
 * The file's text after typing in the Code view. Only the part that changed is replaced, and its line breaks
 * are written the way the file writes them, so a CRLF file stays CRLF and nothing else in it moves.
 */
function textFromCodeView(buffer, value) {
  const shown = codeViewText(buffer);
  if (value === shown) return buffer.text;
  let start = 0;
  while (start < value.length && start < shown.length && value[start] === shown[start]) start++;
  let end = 0;
  while (end < value.length - start && end < shown.length - start
    && value[value.length - 1 - end] === shown[shown.length - 1 - end]) end++;
  const inserted = value.slice(start, value.length - end).replace(/\n/g, buffer.index.eol);
  const from = fileOffset(buffer.text, start), to = fileOffset(buffer.text, shown.length - end);
  return buffer.text.slice(0, from) + inserted + buffer.text.slice(to);
}

/** Where a position in the Code view's text is in the file's text, which may have "\r\n" line breaks. */
function fileOffset(text, viewOffset) {
  let index = 0;
  for (let shown = 0; shown < viewOffset && index < text.length; shown++) {
    if (text[index] === '\r' && text[index + 1] === '\n') index++;
    index++;
  }
  return index;
}

// ~ Rule toolbar ~

function targetRules(buffer) {
  const rules = outlineOf(buffer).rules;
  const ordinals = state.highlighted.size ? [...state.highlighted] : state.open.list === 'rules' ? [state.open.ordinal] : [];
  return ordinals.map(ordinal => rules[ordinal]).filter(Boolean);
}

function wireUp() {
  $('file-select').addEventListener('change', event => openFile(event.target.value));
  $('undo').addEventListener('click', undo);
  $('redo').addEventListener('click', redo);
  $('save').addEventListener('click', saveAll);
  $('copy-overwatch').addEventListener('click', copyToOverwatch);
  $('paste-in').addEventListener('click', pasteIn);
  $('mode-basic').addEventListener('click', () => setMode('basic'));
  $('mode-code').addEventListener('click', () => setMode('code'));
  if (inVsCode) $('mode-code').title = 'Open this file in VS Code\'s text editor, beside this tab';
  $('search').addEventListener('input', event => { state.search = event.target.value; renderOutline(); });
  $('code-text').addEventListener('input', onCodeInput);
  $('code-text').addEventListener('scroll', event => { $('code-gutter').scrollTop = event.target.scrollTop; });
  $('code-text').addEventListener('keydown', event => {
    if (event.key === 'Tab') {
      event.preventDefault();
      const area = event.target;
      area.setRangeText('    ', area.selectionStart, area.selectionEnd, 'end');
      onCodeInput();
    }
  });

  $('highlight-all').addEventListener('click', () => {
    const buffer = currentBuffer();
    if (!buffer?.parse) return;
    const count = outlineOf(buffer).rules.length;
    if (state.highlighted.size === count) state.highlighted.clear();
    else for (let i = 0; i < count; i++) state.highlighted.add(i);
    render();
  });
  $('collapse-all').addEventListener('click', event => {
    state.compact = !state.compact;
    event.target.textContent = state.compact ? 'Expand all' : 'Collapse all';
    renderOutline();
  });
  $('copy-rules').addEventListener('click', async () => {
    const buffer = currentBuffer();
    if (!ready(buffer)) return;
    const rules = targetRules(buffer);
    if (!rules.length) { toast('Choose a rule first.'); return; }
    const text = rules.map(rule => edits.ruleText(buffer.index, rule)).join(buffer.index.eol + buffer.index.eol);
    await writeClipboard(text);
    toast(`Copied ${rules.length} rule${rules.length === 1 ? '' : 's'}.`);
  });
  $('paste-rules').addEventListener('click', async () => {
    const buffer = currentBuffer();
    if (!ready(buffer)) return;
    let text = await readClipboard('Paste rules (OSTW code, or workshop code copied from Overwatch)');
    if (!text) return;
    if (looksLikeWorkshop(text)) {
      const result = await api('decompile', { text });
      if (!result.ostw) { toast('Could not read that workshop code. ' + (result.problem || '')); return; }
      text = result.ostw;
    }
    const after = targetRules(buffer).at(-1) ?? outlineOf(buffer).rules.at(-1) ?? null;
    const result = edits.insertRules(buffer.index, after, text);
    await applyText(buffer, result.text);
    toast('Pasted.');
  });
  $('disable-rule').addEventListener('click', async () => {
    const buffer = currentBuffer();
    if (!ready(buffer)) return;
    const rules = targetRules(buffer).sort((a, b) => b.r[0] - a.r[0]);
    if (!rules.length) { toast('Choose a rule first.'); return; }
    // Later rules first, so the earlier rules' positions stay valid.
    let text = buffer.text;
    for (const rule of rules) text = edits.toggleRuleDisabled(new TextIndex(text), rule);
    await applyText(buffer, text);
  });
  $('delete-rule').addEventListener('click', async () => {
    const buffer = currentBuffer();
    if (!ready(buffer)) return;
    const rules = targetRules(buffer);
    if (!rules.length) { toast('Choose a rule first.'); return; }
    state.highlighted.clear();
    await applyText(buffer, edits.deleteRules(buffer.index, rules));
    state.open = { list: 'rules', ordinal: Math.max(0, state.open.ordinal - (rules.length > 1 ? 0 : 1)) };
    render();
    toast(`Deleted ${rules.length} rule${rules.length === 1 ? '' : 's'}. Undo brings ${rules.length === 1 ? 'it' : 'them'} back.`);
  });
  $('add-rule').addEventListener('click', async () => {
    const buffer = currentBuffer();
    if (!ready(buffer)) return;
    const rules = outlineOf(buffer).rules;
    const after = state.open.list === 'rules' ? rules[state.open.ordinal] ?? rules.at(-1) : rules.at(-1);
    const result = edits.insertRules(buffer.index, after ?? null, edits.newRule(buffer.index.eol, 'New rule'));
    const ordinal = after ? rules.indexOf(after) + 1 : 0;
    await applyText(buffer, result.text);
    state.highlighted.clear();
    state.open = { list: 'rules', ordinal };
    state.editing = 'rule-name';
    render();
  });

  document.addEventListener('keydown', event => {
    const typing = /^(INPUT|TEXTAREA|SELECT)$/.test(document.activeElement?.tagName);
    const control = event.ctrlKey || event.metaKey;
    if (control && event.key.toLowerCase() === 's') { event.preventDefault(); if (state.mode === 'code') flushCodeEdits(); saveAll(); }
    else if (!typing && control && event.key.toLowerCase() === 'z' && !event.shiftKey) { event.preventDefault(); undo(); }
    else if (!typing && control && (event.key.toLowerCase() === 'y' || (event.key.toLowerCase() === 'z' && event.shiftKey))) { event.preventDefault(); redo(); }
  });
  // Inside VS Code the changes are in VS Code's documents, which VS Code asks about itself.
  if (!inVsCode) window.addEventListener('beforeunload', event => {
    if ([...state.buffers.values()].some(isDirty)) event.preventDefault();
  });
}

/** After an action is inserted and the file is parsed again, selects it (and opens it for editing if asked). */
function selectInsertedRow() {
  const pending = state.afterParse;
  const buffer = currentBuffer();
  if (!pending || pending.selectAt === undefined || !ready(buffer)) return;
  state.afterParse = null;
  const key = 'a' + pending.selectAt;
  state.activeRow = key;
  if (pending.edit) state.editing = key;
}

/** Keeps the Code view showing the open file, unless the user is in the middle of typing in it. */
function syncCodeView() {
  if (state.mode !== 'code') return;
  const buffer = currentBuffer();
  const area = $('code-text');
  if (!buffer || codeTimer) return;
  const shown = codeViewText(buffer);
  if (state.codePath !== state.current || area.value !== shown) {
    area.value = shown;
    state.codePath = state.current;
    renderGutter(buffer.index.lineCount);
  }
}

started = start();
started.catch(error => showFatal(describeError(error)));
