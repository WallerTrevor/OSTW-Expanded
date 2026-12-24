"""Helpers for driving the editor page in headless Firefox (marionette.py), and a tiny check runner.

The page is opened with ?test, which exposes the editor's state as window.ostwEditor.
"""

import json
import os
import pathlib
import subprocess
import sys
import time
import traceback

HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import api  # noqa: E402
from marionette import Browser, MarionetteError, SCRATCH  # noqa: E402,F401

BUFFER = 'const s = window.ostwEditor; const b = s.buffers.get(s.current);'


def restart_server(target):
    """Restarts the test server on a project folder (ui-dev.sh) and gives back (base address, token)."""
    out = subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'restart', str(target)], capture_output=True, text=True, timeout=60)
    if 'http://127.0.0.1:' not in out.stdout:
        raise SystemExit('The server did not start:\n' + out.stdout + out.stderr)
    return api.address()


def write_project(name, files):
    """A fresh copy of a test project in the scratch folder: {relative path: text}. Gives back its folder."""
    folder = pathlib.Path(SCRATCH) / 'ui-test-projects' / name
    if folder.exists():
        subprocess.run(['rm', '-rf', str(folder)], check=True)
    for relative, text in files.items():
        path = folder / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text)
    return folder


class Editor:
    def __init__(self, browser):
        self.browser = browser

    def js(self, script, *args):
        return self.browser.js(script, *args)

    def wait(self, script, *args, timeout=30, message=None):
        return self.browser.wait(script, *args, timeout=timeout, message=message)

    def open(self, base, token):
        self.browser.go(f'{base}/?test#{token}')
        self.wait("return window.ostwEditor && window.ostwEditor.vocabulary && document.querySelector('#outline .outline-item')",
                  message='the editor to load')
        self.settle()

    def settle(self, timeout=60):
        """Waits until the open file is parsed and the compile has caught up with it."""
        self.wait(BUFFER + "return b && b.parse && b.parsedText === b.text && !s.compiling && s.compile && !document.querySelector('#main.busy')",
                  timeout=timeout, message='the editor to settle')
        time.sleep(0.15)

    def text(self):
        return self.js(BUFFER + 'return b.text;')

    def errors(self, timeout=60):
        """The compile's error messages, once it has compiled the files as they are now (an edit compiles after a delay)."""
        self.wait("""const s = window.ostwEditor;
            const key = s.entry + '\\n' + JSON.stringify([s.build?.symbols ?? [], s.build?.maps ?? []]) + '\\n' + [...s.buffers.values()].filter(b => b.text !== b.saved).map(b => b.path + '\\n' + b.text.length + '\\n' + b.text).join('\\n');
            return !s.compiling && s.compile && s.compile.key === key;""", timeout=timeout, message='the compile to catch up')
        return self.js("return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'error').map(d => d.message)")

    def outline(self, label):
        found = self.js("""const item = [...document.querySelectorAll('#outline .outline-item')].find(b => b.querySelector('.title > span').textContent.trim() === arguments[0]);
            if (!item) return false; item.click(); return true;""", label)
        if not found:
            raise MarionetteError('no outline item ' + label)
        time.sleep(0.1)

    def rows(self, selector='#main section.actions li.row .words'):
        return self.js("return [...document.querySelectorAll(arguments[0])].map(e => e.textContent)", selector)

    def condition_rows(self):
        return self.rows('#main section.conditions li.row .words')

    def click_row(self, text, selector='#main li.row'):
        found = self.js("""const row = [...document.querySelectorAll(arguments[1])].find(r => r.querySelector('.words')?.textContent === arguments[0]);
            if (!row) return false; row.click(); return true;""", text, selector)
        if not found:
            raise MarionetteError('no row ' + text)
        time.sleep(0.1)

    def help(self):
        return self.js("""const box = document.getElementById('help');
            return { name: box.querySelector('.help-name')?.textContent ?? null, doc: box.querySelector('.help-doc')?.textContent ?? null,
                     params: [...box.querySelectorAll('.help-params li')].map(li => li.textContent) };""")

    def click_button(self, label, within='#main'):
        found = self.js("""const button = [...document.querySelectorAll(arguments[1] + ' button')].find(b => b.textContent.trim() === arguments[0]);
            if (!button) return false; button.click(); return true;""", label, within)
        if not found:
            raise MarionetteError('no button ' + label)
        time.sleep(0.1)

    # ~ The picker ("+ Add action", "+ Add condition") ~

    def open_picker(self, label):
        self.click_button(label)
        self.wait("return document.getElementById('picker').open", message='the picker to open')

    def picker_groups(self):
        """{ group title: [entry names] } as the picker lists them now."""
        return self.js("""const groups = {}; let current = null;
            for (const li of document.querySelectorAll('#picker-list li')) {
              if (li.classList.contains('group')) { current = li.textContent; groups[current] = []; }
              else if (current && li.querySelector('button')) groups[current].push(li.querySelector('button').textContent);
            }
            return groups;""")

    def picker_search(self, text):
        self.js("const box = document.getElementById('picker-search'); box.value = arguments[0]; box.dispatchEvent(new Event('input'));", text)

    def picker_doc(self):
        return self.js("return document.getElementById('picker-doc').textContent")

    def hover_entry(self, name):
        self.js("""const button = [...document.querySelectorAll('#picker-list li button')].find(b => b.textContent === arguments[0]);
            button.dispatchEvent(new MouseEvent('mouseenter'));""", name)

    def pick(self, name):
        found = self.js("""const button = [...document.querySelectorAll('#picker-list li button')].find(b => b.textContent === arguments[0]);
            if (!button) return false; button.click(); return true;""", name)
        if not found:
            raise MarionetteError('no picker entry ' + name)
        self.settle()

    def close_picker(self):
        self.js("document.getElementById('picker').close()")

    # ~ Dialogs (askFields) ~

    def dialog_open(self):
        return self.js("return !!document.querySelector('dialog.ask-dialog[open]')")

    def wait_dialog(self):
        self.wait("return document.querySelector('dialog.ask-dialog[open]')", message='a dialog to open')

    def set_field(self, key, value):
        self.js("""const input = document.querySelector(`dialog.ask-dialog [data-key="${arguments[0]}"]`);
            input.value = arguments[1];
            input.dispatchEvent(new Event(input.tagName === 'SELECT' ? 'change' : 'input'));""", key, value)

    def field(self, key):
        """{ value, label, hidden, options (the choices offered while typing) } of a dialog field."""
        return self.js("""const input = document.querySelector(`dialog.ask-dialog [data-key="${arguments[0]}"]`);
            const label = input.closest('label');
            return { value: input.value, label: label?.querySelector('.ask-label')?.textContent ?? null,
                     hidden: !!label?.hidden || label?.offsetParent === null,
                     options: input.list ? [...input.list.options].map(option => option.value) : null };""", key)

    def dialog_problem(self):
        return self.js("const p = document.querySelector('dialog.ask-dialog[open] .ask-problem'); return p && !p.hidden ? p.textContent : null;")

    def dialog_ok(self):
        self.js("document.querySelector('dialog.ask-dialog[open] button[value=ok]').click()")
        time.sleep(0.2)

    def dialog_cancel(self):
        self.js("document.querySelector('dialog.ask-dialog[open] button[value=cancel]').click()")
        time.sleep(0.2)

    def toast(self):
        return self.js("const t = document.getElementById('toast'); return t && !t.hidden ? t.textContent : null;")

    def undo(self):
        self.js("document.getElementById('undo').click()")
        self.settle()

    def fatal(self):
        return self.js("const box = document.getElementById('fatal'); return box && !box.hidden ? box.textContent : null;")


class Checks:
    """Counts checks and prints the ones that fail, with what was expected and what came."""

    def __init__(self, name):
        self.name = name
        self.passed = 0
        self.failed = []

    def check(self, label, condition, detail=''):
        if condition:
            self.passed += 1
        else:
            self.failed.append(label)
            print(f'FAIL {label}' + (f'\n     {detail}' if detail else ''), flush=True)

    def equal(self, label, actual, expected):
        self.check(label, actual == expected, f'expected {json.dumps(expected)}\n     got      {json.dumps(actual)}')

    def contains(self, label, container, item):
        self.check(label, item in (container or []), f'{json.dumps(item)} not in {json.dumps(container)[:1500]}')

    def lacks(self, label, container, item):
        self.check(label, item not in (container or []), f'{json.dumps(item)} should not be in {json.dumps(container)[:1500]}')

    def run(self, label, function):
        """Runs a group of checks; an exception counts as one failure and the run goes on."""
        try:
            function()
        except Exception:
            self.failed.append(label + ' (crashed)')
            print(f'FAIL {label} crashed:\n' + traceback.format_exc(), flush=True)

    def report(self):
        total = self.passed + len(self.failed)
        print(f'{self.name}: {self.passed}/{total} passed' + ('' if not self.failed else f'; failed: {", ".join(self.failed)}'), flush=True)
        return not self.failed
