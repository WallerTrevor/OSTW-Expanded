"""The editor and null safety: types with '?' on the Variables page, the compiler's warnings on rows, the wording of
'??' and '!', and "May be null" in "+ Add … variable". Run: python3 test_nulls.py (it starts the test server itself, on a
copy of its project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """playervar Number score;
playervar Player? target;
globalvar Player? boss;

rule: "Use" Event.OngoingPlayer
{
    target.score += 1;
    if (target != null)
        target.score += 2;
    Teleport(boss ?? HostPlayer(), Vector(0, 0, 0));
    boss!.score = 1;
}
"""

checks = Checks('nulls')


def variables_page(editor):
    editor.outline('Global and player variables')
    rows = editor.js("return [...document.querySelectorAll('#main tr')].filter(tr => tr.querySelector('td')).map(tr => [...tr.children].slice(0, 2).map(td => [...td.childNodes].filter(node => !node.classList?.contains('dead-tag')).map(node => node.textContent).join('')))")
    checks.contains('a global that may be null', rows, ['boss', 'Player?'])
    checks.contains('a player variable that may be null', rows, ['target', 'Player?'])


def rows_and_warnings(editor):
    editor.outline('Use')
    editor.errors()
    time.sleep(0.3)
    rows = editor.js("""return [...document.querySelectorAll('#main section.actions li.row')].map(row => [row.querySelector('.words')?.textContent,
        [...row.querySelectorAll('.message.warning')].map(m => m.textContent)]);""")
    checks.equal('the unchecked use has the warning', rows[0][1], ['target may be null here: check it first, as in if (target != null), or give a value for null, as in target ?? …'])
    checks.check('the checked use has none', all(not row[1] for row in rows[1:]), rows)
    words = [row[0] for row in rows]
    checks.contains('?? reads as written', words, 'Teleport(Global.boss ?? Host Player, Vector(0, 0, 0))')
    checks.check('! shows after the value', any('Global.boss!' in (word or '') for word in words), words)


def add_variable(editor):
    editor.outline('Global and player variables')
    before = editor.text()
    editor.click_button('+ Add player variable')
    editor.wait_dialog()
    editor.set_field('name', 'enemy')
    editor.set_field('type', 'Number')
    editor.js("const box = document.querySelector('dialog.ask-dialog [data-key=\"nullable\"]'); box.checked = true; box.dispatchEvent(new Event('change'));")
    editor.dialog_ok()
    checks.check("a Number can't be marked may be null", 'Only a Player, a class or an interface' in (editor.dialog_problem() or ''), editor.dialog_problem())
    editor.set_field('type', 'Player')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    checks.check('the variable is declared with ?', 'playervar Player? enemy;\n' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def main():
    folder = write_project('nulls-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            for label, group in [('variables page', variables_page), ('rows and warnings', rows_and_warnings), ('add variable', add_variable)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'nulls-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
