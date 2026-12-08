"""Opens a copy of the zombies mode in the editor and draws every rule, subroutine and the Variables page of each of
its files, looking for editor errors and wording that should not happen. Run: python3 regress_zombies.py <copy of
"PvE 3.0 OSTW all maps"> (never the real folder: the editor only reads here, but tests work on copies).
"""
import json
import pathlib
import re
import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server

checks = Checks('zombies regression')
SUSPICIOUS = [
    (re.compile(r'Event Player\.Event Player\.'), 'a player variable shown with its scope twice'),
    (re.compile(r'Global\.\w+\.Global\.'), 'a global shown with its scope after a dot'),
    (re.compile(r'\bnull\b'), 'a lower-case null (a JavaScript null written as text)'),
    (re.compile(r'undefined|\[object '), 'JavaScript leaking into the page'),
]


def main(folder):
    entry = pathlib.Path(folder) / 'antarctic peninsula' / 'Main' / 'index.ostw'
    with Browser() as browser:
        editor = Editor(browser)
        editor.open(*restart_server(entry))
        editor.settle(timeout=180)
        errors = editor.js("return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'error').length")
        checks.equal('the copy compiles', errors, 0)
        files = editor.js("return window.ostwEditor.files.map(f => f.path).filter(p => /\\.ostw$/.test(p))")
        rows_seen = 0
        found = {}
        started = time.time()
        for path in files:
            editor.js("const select = document.getElementById('file-select'); select.value = arguments[0]; select.dispatchEvent(new Event('change'));", path)
            editor.wait("const s = window.ostwEditor; const b = s.buffers.get(s.current); return s.current === arguments[0] && b && b.parse && b.parsedText === b.text;", path, timeout=60)
            texts = editor.js("""
                const texts = [];
                const buttons = () => [...document.querySelectorAll('#outline .outline-item')];
                const count = buttons().length;
                for (let i = 0; i < count; i++) {
                  const button = buttons()[i];
                  if (!button) break;
                  button.click();
                  for (const words of document.querySelectorAll('#main .words, #main td, #main h1')) texts.push(words.textContent);
                }
                return texts;""")
            rows_seen += len(texts)
            for text in texts:
                # A struct value is shown as its code ({ Center: null, ... }), where null is OSTW's.
                text = re.sub(r'\{[^{}]*\}?', '{…}', text)
                for pattern, what in SUSPICIOUS:
                    if pattern.search(text):
                        found.setdefault(what, []).append(f'{pathlib.Path(path).name}: {text[:160]}')
        checks.check(f'drew {rows_seen} rows in {len(files)} files', rows_seen > 1000, rows_seen)
        for what, where in found.items():
            checks.check(what, False, json.dumps(where[:8], indent=1) + f' ({len(where)} in all)')
        checks.equal('no editor errors', editor.fatal(), None)
        print(f'{time.time() - started:.0f} s for {len(files)} files', flush=True)
    return checks.report()


if __name__ == '__main__':
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    sys.exit(0 if main(sys.argv[1]) else 1)
