"""The editor and switches: a switch expression's wording, and "Add missing cases" on a switch statement over one of the
project's enums that misses members. Run: python3 test_switches.py (it starts the test server itself, on a copy of its
project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """enum BossPart { Cannon, Shield, Core }

globalvar BossPart part;
globalvar Number damage;

rule: "Use"
{
    damage = part switch { BossPart.Cannon => 10, BossPart.Shield or BossPart.Core => 20 };
    damage = damage switch { 10 => 1, _ => 2 };
    switch (part)
    {
        case BossPart.Cannon:
            damage = 1;
            break;
    }
    switch (part)
    {
        case BossPart.Core:
            damage = 3;
            break;
        default:
            break;
    }
}
"""

checks = Checks('switches')


def switch_tools(editor):
    """The tools of each Switch row."""
    return editor.js("""return [...document.querySelectorAll('#main section.actions li.row')]
        .filter(row => row.querySelector('.words')?.textContent.startsWith('Switch('))
        .map(row => [...row.querySelectorAll('.tools button')].map(b => b.textContent));""")


def wording(editor):
    editor.outline('Use')
    rows = editor.rows()
    checks.equal('a switch expression in words', rows[0], 'Set Global Variable(damage, Switch(Global.part, BossPart.Cannon → 10, BossPart.Shield or BossPart.Core → 20))')
    checks.equal('with otherwise', rows[1], 'Set Global Variable(damage, Switch(Global.damage, 10 → 1, otherwise → 2))')


def missing_cases(editor):
    editor.outline('Use')
    editor.errors()
    problems = editor.js("return [...document.querySelectorAll('#main .message.error')].map(e => e.textContent)")
    checks.contains("the switch says what it doesn't handle", problems, "This switch doesn't handle BossPart.Shield and BossPart.Core: add a case for each, or a default")
    tools = switch_tools(editor)
    checks.check('the switch that misses members offers to add them', 'Add missing cases' in tools[0], tools)
    checks.check('the switch with a default does not', 'Add missing cases' not in tools[1], tools)
    before = editor.text()
    editor.js("""const row = [...document.querySelectorAll('#main section.actions li.row')].find(r => r.querySelector('.words')?.textContent.startsWith('Switch('));
        [...row.querySelectorAll('.tools button')].find(b => b.textContent === 'Add missing cases').click();""")
    time.sleep(0.5)
    editor.settle()
    text = editor.text()
    checks.check('a case for each, before the switch ends, indented like the others',
                 '            break;\n        case BossPart.Shield:\n            break;\n        case BossPart.Core:\n            break;\n    }\n    switch (part)' in text, text)
    checks.equal('the switch is complete', editor.errors(), [])
    checks.check('it says what it added', 'Added 2 cases for BossPart.Shield, BossPart.Core' in (editor.toast() or ''), editor.toast())
    editor.undo()
    checks.equal('undo takes them back', editor.text(), before)


def main():
    folder = write_project('switches-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            for label, group in [('wording', wording), ('missing cases', missing_cases)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'switches-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
