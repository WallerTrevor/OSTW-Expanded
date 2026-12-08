"""The editor and records (record Stats(Number Hp, Number Speed = 5);): the outline, the record page, "+ Add value",
renaming a value, and the wording of new and 'with'. Run: python3 test_records.py (it starts the test server itself,
on a copy of its project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """# A zombie's stats.
record Stats(Number Hp, Number Speed = 5)
{
    public Stats Healed: this with { Hp = 100 };
}

globalvar Stats stats;
globalvar Stats boss;

rule: "Start"
{
    stats = new Stats(100);
    boss = stats with { Hp = 500 };
}

rule: "Faster"
{
    stats = stats with { Speed = stats.Speed + 1 };
}

rule: "As strong" if (stats == boss)
{
    stats = stats.Healed;
}
"""

ERRORS = "return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'error').map(d => d.message)"

checks = Checks('records')


def outline_items(editor, section='Advanced'):
    return editor.js("""const out = []; let inside = false;
        for (const element of document.querySelectorAll('#outline > *')) {
          if (element.matches('h2')) { inside = element.firstChild.textContent === arguments[0]; continue; }
          if (inside && element.matches('.outline-item'))
            out.push([element.querySelector('.title > span').textContent, element.querySelector('.kind-tag')?.textContent ?? null]);
        }
        return out;""", section)


def card_heads(editor):
    return editor.js("return [...document.querySelectorAll('#main section.card .card-head')].map(e => e.firstChild.textContent)")


def card_rows(editor, head):
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? [...card.querySelectorAll('li.row')].map(li => li.querySelector('.enum-cells').textContent) : null;""", head)


def heading(editor):
    return editor.js("return document.querySelector('#main h1')?.textContent ?? null")


def outline(editor):
    checks.contains('the record is in the outline', outline_items(editor), ['Stats', 'RECORD'])


def record_page(editor):
    editor.outline('Stats')
    checks.equal('its heading', heading(editor), 'Record: Stats')
    checks.equal('its values: type and the value when left out', card_rows(editor, 'VALUES'), ['HpNumberneeded', 'SpeedNumber5'])
    checks.contains('its members', card_heads(editor), 'MEMBERS (1)')
    note = editor.js("return document.querySelector('#main .enum-note')?.textContent ?? ''")
    checks.check('it says how code makes one and copies one', 'new Stats(…, …)' in note and 'value with { Hp = … }' in note, note)


def add_value(editor):
    editor.outline('Stats')
    before = editor.text()
    editor.click_button('+ Add value')
    editor.wait_dialog()
    editor.set_field('name', 'Hp')
    editor.dialog_ok()
    checks.equal('a name in use is refused', editor.dialog_problem(), 'Stats has a value called Hp already.')
    editor.set_field('name', 'Armor')
    editor.set_field('value', '2')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    checks.check('the value goes at the end of the parentheses', 'record Stats(Number Hp, Number Speed = 5, Number Armor = 2)' in editor.text(), editor.text()[:200])
    checks.equal('new Stats(100) still compiles', editor.errors(), [])
    checks.equal('the page shows it', card_rows(editor, 'VALUES')[-1], 'ArmorNumber2')
    editor.undo()
    checks.equal('undo takes it back', editor.text(), before)


def rename_value(editor):
    editor.outline('Stats')
    before = editor.text()
    editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith('VALUES'));
        const row = [...card.querySelectorAll('li.row')].find(r => r.querySelector('.w-var')?.textContent === 'Speed');
        [...row.querySelectorAll('.tools button')].find(b => b.textContent === 'Rename').click();""")
    time.sleep(0.3)
    editor.js("""const box = document.querySelector('#main input.rename'); box.value = 'Pace';
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""")
    time.sleep(0.5)
    editor.settle()
    text = editor.text()
    checks.check("the value and its uses are renamed, the copy's key too", 'Number Pace = 5' in text and 'stats with { Pace = stats.Pace + 1 }' in text and 'Speed' not in text, text)
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def wording(editor):
    editor.outline('Start')
    checks.equal('new and a copy', editor.rows(), ['Set Global Variable(stats, new Stats(100))', 'Set Global Variable(boss, Global.stats with {Hp: 500})'])
    editor.outline('Faster')
    checks.equal('a copy of itself', editor.rows(), ['Set Global Variable(stats, Global.stats with {Speed: Global.stats.Speed + 1})'])
    editor.outline('As strong')
    checks.equal('== on records', editor.condition_rows(), ['Global.stats  ==  Global.boss'])


def main():
    folder = write_project('records-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            checks.equal('the test mode compiles', editor.js(ERRORS), [])
            for label, group in [('outline', outline), ('record page', record_page), ('add value', add_value), ('rename value', rename_value), ('wording', wording)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'records-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
