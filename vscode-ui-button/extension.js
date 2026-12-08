// The UI button: a "UI" button in the editor's title bar that opens the game mode of the .ostw file being edited in
// OSTW-Expanded's editor, in a VS Code tab. The compiler works out the game mode folder (the folder with the mode's
// ds.toml, or else the folder holding the file and everything it imports) and runs the editor's API
// (`Deltinteger --ui <file> --no-browser`). This extension shows the editor's page in a webview and passes its
// requests to the compiler.
//
// The files the page edits are VS Code's own documents: its changes are edits to them (undoable in the text editor
// too), typing in the text editor shows in the page, and Save saves the documents.
//
// Plain JavaScript with no dependencies, so there is no build step: package.py makes the .vsix.
'use strict';

const vscode = require('vscode');
const childProcess = require('child_process');
const crypto = require('crypto');
const fs = require('fs');
const http = require('http');
const path = require('path');

const SCRIPT = /\.(ostw|del|workshop)$/i;
// Files the page may change: the ones the compiler's editor saves.
const EDITABLE = /\.(ostw|del|lobby)$/i;
// How long typing in the text editor waits before the page is told: one update per pause, not per key.
const TYPING_PAUSE = 200;

/** The open editor tabs, one per game mode folder. Each has its own compiler process, stopped with the tab. */
const views = [];
let output;
let extensionContext;
let starting = false;

function activate(context) {
  extensionContext = context;
  output = vscode.window.createOutputChannel('OSTW UI');
  context.subscriptions.push(
    output,
    vscode.commands.registerCommand('ostwExpanded.openUi', openUi),
    vscode.workspace.onDidChangeTextDocument(event => views.forEach(view => view.documentChanged(event.document))),
    vscode.workspace.onDidSaveTextDocument(document => views.forEach(view => view.documentSaved(document))));
}

function deactivate() {
  for (const view of [...views]) view.panel.dispose();
}

/** The button: shows the editor for the file's game mode, starting it if it is not open yet. */
async function openUi(resource) {
  const uri = resource instanceof vscode.Uri ? resource : vscode.window.activeTextEditor?.document.uri;
  if (!uri || uri.scheme !== 'file' || !SCRIPT.test(uri.fsPath)) {
    vscode.window.showInformationMessage('Open an .ostw or .del file first: the UI opens on its game mode.');
    return;
  }
  const file = uri.fsPath;
  const open = views.find(view => isInside(file, view.server.root));
  if (open) {
    open.show(file);
    return;
  }
  if (starting) {
    vscode.window.showInformationMessage('The OSTW UI is starting.');
    return;
  }
  starting = true;
  try {
    const server = await vscode.window.withProgress(
      { location: vscode.ProgressLocation.Window, title: 'Starting the OSTW UI' }, () => start(file));
    if (server) views.push(new UiView(server));
  } finally {
    starting = false;
  }
}

/** An editor tab: the page in a webview, and the compiler process that answers it. */
class UiView {
  constructor(server) {
    this.server = server;
    // Files the page has read: their paths as the page writes them, and the text the page has for each.
    this.paths = new Map();
    this.texts = new Map();
    this.typingTimers = new Map();
    // Files the page changed while VS Code had no tab for them. VS Code opens a tab for every file with unsaved
    // changes; once the page saves the file, that tab is closed again, unless the user went to it.
    this.untabbed = new Set();
    // Edits and saves run one at a time, in the order the page sent them.
    this.queue = Promise.resolve();
    this.closed = false;

    this.panel = vscode.window.createWebviewPanel('ostwExpanded.ui', 'OSTW UI: ' + path.basename(server.root),
      vscode.ViewColumn.Active, {
        enableScripts: true,
        enableForms: true,
        // The page keeps its state (undo history, what is open) while another tab is in front.
        retainContextWhenHidden: true,
        localResourceRoots: [vscode.Uri.file(server.pageFolder)],
      });
    this.panel.webview.html = pageHtml(this.panel.webview, server.pageFolder);

    const watcher = vscode.workspace.createFileSystemWatcher(
      new vscode.RelativePattern(vscode.Uri.file(server.root), '**/*.{ostw,del,lobby}'));
    this.disposables = [
      watcher,
      watcher.onDidCreate(() => this.filesChanged()),
      watcher.onDidDelete(() => this.filesChanged()),
      watcher.onDidChange(uri => this.fileChangedOnDisk(uri.fsPath)),
      this.panel.webview.onDidReceiveMessage(message => this.receive(message)),
      vscode.window.tabGroups.onDidChangeTabs(event => {
        for (const tab of [...event.opened, ...event.changed]) {
          if (tab.isActive && tab.group.isActive && tab.input instanceof vscode.TabInputText) this.untabbed.delete(keyOf(tab.input.uri.fsPath));
        }
      }),
      this.panel.onDidDispose(() => this.close()),
    ];
    server.onStopped = message => this.post({ type: 'server-stopped', message });
  }

  /** The button clicked again on a file of this folder: brings the tab forward and opens the file in it. */
  async show(file) {
    this.panel.reveal();
    let entries = null;
    try {
      entries = (await this.server.request('entries', { path: file })).entries;
    } catch (error) {
      output.appendLine('Could not work out the entry for ' + file + ': ' + error.message);
    }
    this.post({ type: 'open-file', path: file, entries });
  }

  close() {
    if (this.closed) return;
    this.closed = true;
    const index = views.indexOf(this);
    if (index >= 0) views.splice(index, 1);
    this.typingTimers.forEach(clearTimeout);
    clearTimeout(this.filesTimer);
    this.disposables.forEach(disposable => disposable.dispose());
    this.server.stop();
  }

  post(message) {
    if (!this.closed) this.panel.webview.postMessage(message).then(undefined, () => {});
  }

  async receive(message) {
    if (!message || message.type !== 'request') return;
    let reply;
    try {
      reply = { type: 'reply', id: message.id, result: await this.handle(message.method, message.params || {}) };
    } catch (error) {
      reply = { type: 'reply', id: message.id, error: error.message || String(error), status: error.status, data: error.data };
    }
    this.post(reply);
  }

  handle(method, params) {
    switch (method) {
      case 'api': return this.api(params.name, params.body || {});
      case 'read': return this.read(params.path);
      case 'edit': return this.enqueue(() => this.edit(params.changes || []));
      case 'save': return this.enqueue(() => this.save(params.paths || []));
      case 'create': return this.enqueue(() => this.create(params.path, params.text));
      case 'reveal': return this.reveal(params.path, params.range);
      case 'clipboard-read': return vscode.env.clipboard.readText();
      case 'clipboard-write': return vscode.env.clipboard.writeText(String(params.text ?? '')).then(() => true);
      case 'storage-get': return Promise.resolve(extensionContext.workspaceState.get('ostwUi.' + params.key) ?? null);
      case 'storage-set': return extensionContext.workspaceState.update('ostwUi.' + params.key, params.value).then(() => true);
      default: return Promise.reject(new Error('Unknown request: ' + method));
    }
  }

  enqueue(task) {
    const result = this.queue.then(task);
    this.queue = result.then(() => {}, () => {});
    return result;
  }

  /**
   * A call to the compiler. Compiling, finding uses and checking for problems also get the changes VS Code has
   * not saved in files the page has not opened, so they see what the text editors show.
   */
  async api(name, body) {
    const added = new Map();
    if (name === 'compile' || name === 'symbol' || name === 'diagnose') {
      body = { ...body, buffers: { ...(body.buffers || {}) } };
      const sent = new Set(Object.keys(body.buffers).map(keyOf));
      for (const document of vscode.workspace.textDocuments) {
        if (!document.isDirty || document.uri.scheme !== 'file' || !SCRIPT.test(document.fileName)) continue;
        const file = document.uri.fsPath;
        if (!isInside(file, this.server.root) || sent.has(keyOf(file))) continue;
        body.buffers[file] = document.getText();
        added.set(file, body.buffers[file]);
      }
    }
    const result = await this.server.request(name, body);
    // A rename (or a struct's new field) changes files the page has not opened from the texts that came with the
    // answer: for these files, the text VS Code has, and what is saved of it.
    if ((name === 'symbol' || name === 'diagnose') && added.size) {
      result.files = result.files || {};
      for (const [file, text] of added) {
        if (result.files[file]) continue;
        let saved = null, bom = false;
        try { ({ text: saved, bom } = readDisk(file)); } catch { /* not on disk: all of it is unsaved */ }
        result.files[file] = { text, bom, saved: saved ?? text };
      }
    }
    return result;
  }

  /** A file's text: VS Code's document when it is open (with changes not saved yet), else the file on disk. */
  async read(pagePath) {
    const file = this.projectPath(pagePath);
    const document = findDocument(file);
    let text, bom = false, saved;
    if (document) {
      text = document.getText();
      saved = text;
      if (document.isDirty) {
        try { saved = readDisk(file).text; } catch { /* a new file: nothing saved yet */ }
      }
    } else {
      ({ text, bom } = readDisk(file));
      saved = text;
    }
    this.remember(pagePath, file, text);
    return { path: pagePath, text, bom, saved };
  }

  /**
   * The page changed files: [{ path, before, after }]. They change together or not at all (a rename spans
   * files), and only if VS Code still has the text the page changed. Otherwise the page gets VS Code's text.
   */
  async edit(changes) {
    const files = changes.map(change => this.projectPath(change.path));
    for (const file of files) {
      if (!EDITABLE.test(file)) throw new Error('The editor only changes .ostw, .del and .lobby files: ' + file);
    }
    const documents = [];
    for (const file of files) documents.push(await vscode.workspace.openTextDocument(vscode.Uri.file(file)));
    const refused = changes.filter((change, i) => documents[i].getText() !== change.before);
    if (refused.length) {
      changes.forEach((change, i) => this.sendText(change.path, documents[i]));
      return { refused: refused.map(change => change.path) };
    }
    for (const file of files) if (!hasTab(file)) this.untabbed.add(keyOf(file));
    const edit = new vscode.WorkspaceEdit();
    changes.forEach((change, i) => {
      const document = documents[i];
      const [start, end, inserted] = difference(change.before, change.after);
      edit.replace(document.uri, new vscode.Range(document.positionAt(start), document.positionAt(end)), inserted);
      this.remember(change.path, files[i], change.after);
    });
    // VS Code refuses an edit to a document that changed since it was read here (typing in the text editor).
    const applied = await vscode.workspace.applyEdit(edit);
    changes.forEach((change, i) => {
      // VS Code can also store the text a little differently (its line breaks): the page gets what it has.
      if (!applied || documents[i].getText() !== change.after) this.sendText(change.path, documents[i]);
    });
    if (applied) await this.saveUnchanged(documents);
    return { refused: applied ? [] : changes.map(change => change.path) };
  }

  /**
   * Documents whose text is back to what the file on disk has (an undo) are saved, which writes the same text: VS
   * Code would otherwise keep showing them as unsaved, though the page shows nothing to save.
   */
  async saveUnchanged(documents) {
    const saved = [];
    for (const document of documents) {
      let onDisk;
      try { onDisk = readDisk(document.uri.fsPath).text; } catch { continue; }
      if (document.getText() === onDisk && await document.save()) saved.push(document.uri.fsPath);
    }
    await this.closeUntabbed(saved);
  }

  /** Saves the documents of the files the page changed. */
  async save(pagePaths) {
    const saved = [], failed = [];
    for (const pagePath of pagePaths) {
      const document = findDocument(this.projectPath(pagePath));
      // save() is false when VS Code could not save (the file changed on disk too): VS Code says why.
      if (!document || (document.isDirty && !(await document.save()))) {
        failed.push(pagePath);
        continue;
      }
      saved.push({ path: pagePath, text: document.getText() });
    }
    await this.closeUntabbed(saved.map(entry => this.projectPath(entry.path)));
    return { saved, failed };
  }

  /** Closes the tabs VS Code opened only to show the page's unsaved changes in these files, now saved. */
  async closeUntabbed(files) {
    const keys = new Set(files.map(keyOf).filter(key => this.untabbed.has(key)));
    if (!keys.size) return;
    keys.forEach(key => this.untabbed.delete(key));
    const tabs = vscode.window.tabGroups.all.flatMap(group => group.tabs).filter(tab =>
      tab.input instanceof vscode.TabInputText && keys.has(keyOf(tab.input.uri.fsPath)) && !tab.isDirty && !tab.isActive);
    if (tabs.length) await vscode.window.tabGroups.close(tabs, true);
  }

  /** Writes a new file (Paste in), or replaces an existing one's text. */
  async create(pagePath, text) {
    const file = this.projectPath(pagePath);
    if (!EDITABLE.test(file)) throw new Error('The editor only writes .ostw, .del and .lobby files.');
    const document = findDocument(file);
    if (document) {
      const edit = new vscode.WorkspaceEdit();
      edit.replace(document.uri, new vscode.Range(document.positionAt(0), document.positionAt(document.getText().length)), String(text));
      if (!(await vscode.workspace.applyEdit(edit)) || !(await document.save())) throw new Error('VS Code did not write ' + path.basename(file) + '.');
    } else {
      await vscode.workspace.fs.writeFile(vscode.Uri.file(file), Buffer.from(String(text), 'utf8'));
    }
    return true;
  }

  /** Opens a file in VS Code's text editor beside this tab, selecting a range [line, character, line, character]. */
  async reveal(pagePath, range) {
    const document = await vscode.workspace.openTextDocument(vscode.Uri.file(this.projectPath(pagePath)));
    const selection = Array.isArray(range) && range.length === 4 && range.every(number => Number.isInteger(number) && number >= 0)
      ? new vscode.Range(range[0], range[1], range[2], range[3]) : undefined;
    const editor = await vscode.window.showTextDocument(document, { viewColumn: vscode.ViewColumn.Beside, selection });
    if (selection) editor.revealRange(selection, vscode.TextEditorRevealType.InCenterIfOutsideViewport);
    return true;
  }

  remember(pagePath, file, text) {
    this.paths.set(keyOf(file), pagePath);
    this.texts.set(keyOf(file), text);
  }

  /** Tells the page a document's text, and that it is saved when VS Code has no unsaved changes in it. */
  sendText(pagePath, document) {
    const text = document.getText();
    this.texts.set(keyOf(document.uri.fsPath), text);
    this.post({ type: 'doc-changed', path: pagePath, text, saved: document.isDirty ? undefined : text });
  }

  documentChanged(document) {
    if (document.uri.scheme !== 'file') return;
    const key = keyOf(document.uri.fsPath);
    if (!this.paths.has(key)) return;
    clearTimeout(this.typingTimers.get(key));
    this.typingTimers.set(key, setTimeout(() => {
      this.typingTimers.delete(key);
      // The page's own edits come back here too: they change nothing for it. Typing in the file's tab makes the
      // tab the user's: it stays open.
      if (document.getText() === this.texts.get(key)) return;
      this.untabbed.delete(key);
      this.sendText(this.paths.get(key), document);
    }, TYPING_PAUSE));
  }

  documentSaved(document) {
    if (document.uri.scheme !== 'file') return;
    const key = keyOf(document.uri.fsPath);
    if (this.paths.has(key)) this.post({ type: 'saved', path: this.paths.get(key), text: document.getText() });
  }

  /** A file changed on disk (another program, a git checkout). Open documents follow by themselves. */
  fileChangedOnDisk(file) {
    const key = keyOf(file);
    if (!this.paths.has(key) || findDocument(file)) return;
    let text;
    try { ({ text } = readDisk(file)); } catch { return; }
    if (text === this.texts.get(key)) return;
    this.texts.set(key, text);
    this.post({ type: 'doc-changed', path: this.paths.get(key), text, saved: text });
  }

  filesChanged() {
    clearTimeout(this.filesTimer);
    this.filesTimer = setTimeout(() => this.post({ type: 'files-changed' }), 300);
  }

  /** A path from the page, which must be inside the folder this tab is on (as the compiler's editor checks). */
  projectPath(pagePath) {
    if (typeof pagePath !== 'string' || !pagePath) throw new Error('No file given.');
    const file = path.resolve(this.server.root, pagePath);
    if (!isInside(file, this.server.root)) throw new Error('The editor can only open files inside the project folder.');
    return file;
  }
}

/** The editor's page with its files loaded from VS Code's addresses for them, and only those allowed to run. */
function pageHtml(webview, folder) {
  const nonce = crypto.randomBytes(18).toString('base64');
  let html = fs.readFileSync(path.join(folder, 'index.html'), 'utf8');
  html = html.replace(/\b(src|href)="(?![a-z][a-z0-9+.-]*:|#|\/)([^"]+)"/gi, (whole, attribute, relative) =>
    `${attribute}="${webview.asWebviewUri(vscode.Uri.file(path.join(folder, relative)))}"`);
  html = html.replace(/<script\b/gi, `<script nonce="${nonce}"`);
  const policy = [
    "default-src 'none'",
    `img-src ${webview.cspSource} data:`,
    `style-src ${webview.cspSource} 'unsafe-inline'`,
    `font-src ${webview.cspSource}`,
    `script-src 'nonce-${nonce}' ${webview.cspSource}`,
  ].join('; ');
  html = html.replace(/<head>/i, `<head>\n<meta http-equiv="Content-Security-Policy" content="${policy}">`);
  // Automated tests read the page's state.
  if (process.env.OSTW_UI_TEST === '1') html = html.replace(/<html\b/i, '<html data-test="1"');
  return html;
}

/** How to run the compiler: the OSTW extension's own setting, so the button and the language server use the same one. */
function compilerCommand() {
  const configured = String(vscode.workspace.getConfiguration('ostw').get('deltintegerPath') || '').trim();
  if (!configured) {
    vscode.window.showErrorMessage('The UI button needs "ostw.deltintegerPath" set to an OSTW-Expanded compiler.', 'Open Settings')
      .then(choice => choice && vscode.commands.executeCommand('workbench.action.openSettings', 'ostw.deltintegerPath'));
    return null;
  }
  if (fs.existsSync(configured) && fs.statSync(configured).isFile()) {
    if (!fs.existsSync(path.join(path.dirname(configured), 'UI', 'index.html'))) {
      vscode.window.showErrorMessage('The compiler in "ostw.deltintegerPath" has no UI. The button needs an OSTW-Expanded '
        + 'build that includes the editor: ' + configured);
      return null;
    }
    return { file: configured };
  }
  // A command line, which the OSTW extension runs through the shell (ostw.deltintegerShell).
  return { line: configured };
}

/** Starts the compiler's editor on the game mode of `file`. Resolves to the server, or null after saying what went wrong. */
function start(file) {
  const command = compilerCommand();
  if (!command) return Promise.resolve(null);
  const args = ['--ui', file, '--no-browser'];
  const options = { cwd: path.dirname(file) };
  let child;
  try {
    child = command.file
      ? childProcess.spawn(command.file, args, options)
      // `exec` makes the shell become the compiler, so stopping it stops the compiler.
      : childProcess.spawn((process.platform === 'win32' ? '' : 'exec ') + command.line + ' ' + args.map(quote).join(' '),
        { ...options, shell: true });
  } catch (error) {
    vscode.window.showErrorMessage('The OSTW UI did not start: ' + error.message);
    return Promise.resolve(null);
  }
  output.appendLine(`Starting the OSTW editor for ${file}`);

  return new Promise(resolve => {
    let printed = '';
    let server = null;
    let settled = false;
    const finish = (result, problem) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      if (problem) {
        stopProcess(child);
        vscode.window.showErrorMessage('The OSTW UI did not start: ' + problem, 'Show Output')
          .then(choice => choice && output.show());
      }
      resolve(result);
    };
    const timer = setTimeout(() => finish(null, 'it printed no address within a minute.'), 60000);

    child.stdout.on('data', chunk => {
      printed += chunk;
      output.append(String(chunk));
      if (server) return;
      const root = /Project folder: (.+?)\r?\n/.exec(printed);
      const page = /Page files: (.+?)\r?\n/.exec(printed);
      const address = /Open: http:\/\/127\.0\.0\.1:(\d+)\/#([0-9a-f]+)/.exec(printed);
      if (!root || !address) return;
      // Compilers from before the VS Code tab do not print where the page is: next to the compiler.
      const pageFolder = page ? page[1] : command.file ? path.join(path.dirname(command.file), 'UI') : null;
      if (!pageFolder || !fs.existsSync(path.join(pageFolder, 'index.html'))) {
        finish(null, 'this compiler is too old to show the UI in VS Code. Run install-local.sh in OSTW-Expanded again.');
        return;
      }
      server = new Server(root[1], pageFolder, Number(address[1]), address[2], child);
      finish(server);
    });
    child.stderr.on('data', chunk => output.append(String(chunk)));
    child.on('error', error => finish(null, error.message));
    child.on('exit', code => {
      output.appendLine(`The OSTW editor for ${file} stopped${code === null ? '' : ` (exit code ${code})`}.`);
      if (server) server.exited();
      const lines = printed.trim().split(/\r?\n/);
      finish(null, lines[lines.length - 1] || 'it stopped right away.');
    });
  });
}

/** A running compiler editor: the folder it is on, and its API. */
class Server {
  constructor(root, pageFolder, port, token, child) {
    Object.assign(this, { root, pageFolder, port, token, child });
    this.running = true;
    this.onStopped = null;
  }

  /** Calls the compiler's editor API, the way its page does in a browser. */
  request(name, body) {
    if (!this.running) return Promise.reject(new Error(STOPPED));
    return new Promise((resolve, reject) => {
      const data = JSON.stringify(body ?? {});
      const outgoing = http.request({
        host: '127.0.0.1', port: this.port, path: '/api/' + name, method: 'POST',
        headers: { 'Content-Type': 'application/json', 'Content-Length': Buffer.byteLength(data), 'X-OSTW-Token': this.token },
      }, response => {
        const chunks = [];
        response.on('data', chunk => chunks.push(chunk));
        response.on('end', () => {
          let answer;
          try {
            answer = JSON.parse(Buffer.concat(chunks).toString('utf8'));
          } catch {
            reject(new Error(`The compiler sent a reply the editor could not read (${response.statusCode}).`));
            return;
          }
          if (response.statusCode === 200) {
            resolve(answer);
            return;
          }
          const error = new Error(answer.error || `Request failed (${response.statusCode}).`);
          error.status = response.statusCode;
          error.data = answer;
          reject(error);
        });
      });
      outgoing.on('error', error => reject(new Error(this.running ? 'The editor lost its connection to the compiler: ' + error.message : STOPPED)));
      outgoing.end(data);
    });
  }

  exited() {
    if (!this.running) return;
    this.running = false;
    if (this.onStopped) this.onStopped(STOPPED);
  }

  stop() {
    this.running = false;
    stopProcess(this.child);
  }
}

const STOPPED = 'The compiler behind this tab stopped, so the editor cannot compile or read files. Close the tab and '
  + 'click UI again. Changes made here are in VS Code\'s documents, so nothing is lost.';

function stopProcess(child) {
  if (!child.pid || child.exitCode !== null || child.signalCode !== null) return;
  // On Windows a shell's children outlive it, so stop the whole tree.
  if (process.platform === 'win32') childProcess.spawn('taskkill', ['/pid', String(child.pid), '/t', '/f']);
  else child.kill();
}

function hasTab(file) {
  const key = keyOf(file);
  return vscode.window.tabGroups.all.some(group => group.tabs.some(tab =>
    tab.input instanceof vscode.TabInputText && keyOf(tab.input.uri.fsPath) === key));
}

function findDocument(file) {
  const key = keyOf(file);
  return vscode.workspace.textDocuments.find(document => document.uri.scheme === 'file' && keyOf(document.uri.fsPath) === key);
}

/** A file's text without its byte order mark, and whether it had one. */
function readDisk(file) {
  const bytes = fs.readFileSync(file);
  const bom = bytes.length >= 3 && bytes[0] === 0xef && bytes[1] === 0xbb && bytes[2] === 0xbf;
  return { text: bytes.toString('utf8', bom ? 3 : 0), bom };
}

/** The part of `before` that `after` replaces: [start, end, inserted text]. */
function difference(before, after) {
  let start = 0;
  while (start < before.length && start < after.length && before[start] === after[start]) start++;
  let end = 0;
  while (end < before.length - start && end < after.length - start
    && before[before.length - 1 - end] === after[after.length - 1 - end]) end++;
  // Never split a "\r\n" or a character made of two halves (an emoji).
  while (start > 0 && splits(before, start)) start--;
  while (end > 0 && splits(before, before.length - end)) end--;
  return [start, before.length - end, after.slice(start, after.length - end)];
}

function splits(text, offset) {
  const previous = text.charCodeAt(offset - 1), next = text.charCodeAt(offset);
  return (previous === 13 && next === 10) || (previous >= 0xd800 && previous <= 0xdbff && next >= 0xdc00 && next <= 0xdfff);
}

/** Paths compared the way the system compares them. */
function keyOf(file) {
  const resolved = path.resolve(file);
  return process.platform === 'win32' || process.platform === 'darwin' ? resolved.toLowerCase() : resolved;
}

function isInside(file, folder) {
  const relative = path.relative(folder, file);
  return relative !== '' && !relative.startsWith('..') && !path.isAbsolute(relative);
}

function quote(argument) {
  return process.platform === 'win32'
    ? '"' + argument.replace(/"/g, '""') + '"'
    : "'" + argument.replace(/'/g, "'\\''") + "'";
}

module.exports = { activate, deactivate, difference };
