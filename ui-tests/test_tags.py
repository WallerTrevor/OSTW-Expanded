"""The editor and tags (@Setting, @Hud, @Inspect): chips on the Variables page, and "Tags…", which adds, changes and
takes away a variable's tags. Run: python3 test_tags.py (it starts the test server itself, on a copy of its project in the
scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """enum Difficulty { Easy, Normal, Hard }

@Setting("Zombies", "Starting wave", min: 1, max: 50, order: 3)
globalvar Number startWave = 1;
@Hud("Wave") @Inspect
globalvar Number wave;
playervar Number gold;
globalvar Difficulty difficulty = Difficulty.Normal;
Vector spot: Vector(0, 0, 0);

rule: "Use"
{
    wave = startWave;
}
"""

checks = Checks('tags')


def row_of(editor, name):
    """The cells' text, the chips ([words, tag as written]) and the tools of the variable's row."""
    return editor.js("""const row = [...document.querySelectorAll('#main tr')].find(tr => tr.children[0]?.firstChild?.textContent === arguments[0]);
        return row && { cells: [...row.children].map(td => td.textContent),
                        chips: [...row.querySelectorAll('.member-tag')].map(chip => [chip.textContent, chip.title]),
                        tools: [...row.querySelectorAll('.row-tools button')].map(button => button.textContent) };""", name)


def open_tags(editor, name):
    editor.outline('Global and player variables')
    editor.js("""const row = [...document.querySelectorAll('#main tr')].find(tr => tr.children[0]?.firstChild?.textContent === arguments[0]);
        [...row.querySelectorAll('.row-tools button')].find(button => button.textContent === 'Tags…').click();""", name)
    editor.wait_dialog()


def check_box(editor, key, checked):
    editor.js("""const box = document.querySelector(`dialog.ask-dialog [data-key="${arguments[0]}"]`);
        box.checked = arguments[1]; box.dispatchEvent(new Event('change'));""", key, checked)


def save(editor):
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()


def variables_page(editor):
    editor.outline('Global and player variables')
    start = row_of(editor, 'startWave')
    checks.equal('a setting has its chip, whose title is the tag as written', start['chips'],
                 [['lobby setting', '@Setting("Zombies", "Starting wave", min: 1, max: 50, order: 3)']])
    checks.check('a setting starts as its value, or what the lobby sets', start['cells'][3] == '1, or what the lobby sets', start['cells'])
    checks.equal('a variable on the screen and logged', row_of(editor, 'wave')['chips'], [['on screen', '@Hud("Wave")'], ['logged', '@Inspect']])
    checks.contains('a variable has "Tags…"', row_of(editor, 'gold')['tools'], 'Tags…')
    checks.lacks('a macro that cannot be a setting has no "Tags…"', (row_of(editor, 'spot') or {'tools': []})['tools'], 'Tags…')


def add_tags(editor):
    before = editor.text()
    open_tags(editor, 'gold')
    checks.check('the HUD fields wait for the box', editor.field('label')['hidden'] and editor.field('location')['hidden'])
    check_box(editor, 'hud', True)
    checks.equal('the label is the name in words', editor.field('label')['value'], 'Gold')
    editor.set_field('location', 'Right')
    check_box(editor, 'inspect', True)
    save(editor)
    checks.check('the tags go before the variable', '@Hud("Gold", location: Right) @Inspect playervar Number gold;\n' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    checks.check('it says what it did', 'gold is on the screen and logged to the Workshop Inspector' in (editor.toast() or ''), editor.toast())
    editor.undo()
    checks.equal('undo', editor.text(), before)


def change_setting(editor):
    before = editor.text()
    open_tags(editor, 'startWave')
    checks.equal('the category as written', editor.field('category')['value'], 'Zombies')
    checks.equal('the name as written', editor.field('settingName')['value'], 'Starting wave')
    checks.equal('the lowest as written', editor.field('min')['value'], '1')
    editor.set_field('max', '0')
    editor.dialog_ok()
    checks.equal('the lowest above the highest', editor.dialog_problem(), 'The lowest value is above the highest.')
    editor.set_field('max', '99')
    save(editor)
    checks.check('the setting changes, and keeps its order:', '@Setting("Zombies", "Starting wave", min: 1, max: 99, order: 3)\nglobalvar Number startWave = 1;' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def remove_tag(editor):
    before = editor.text()
    open_tags(editor, 'wave')
    checks.check('the HUD fields show for a variable on the screen', not editor.field('label')['hidden'], editor.field('label'))
    check_box(editor, 'hud', False)
    save(editor)
    checks.check('the tag goes, the other stays', '@Inspect\nglobalvar Number wave;' in editor.text(), editor.text())
    editor.undo()
    open_tags(editor, 'wave')
    check_box(editor, 'hud', False)
    check_box(editor, 'inspect', False)
    save(editor)
    checks.check('with both gone, so is their line', '\nglobalvar Number wave;\nplayervar Number gold;' in editor.text() and '@Inspect' not in editor.text(), editor.text())
    checks.check('it says so', 'wave has no tags now' in (editor.toast() or ''), editor.toast())
    editor.undo()
    checks.equal('undo', editor.text(), before)


def enum_setting(editor):
    before = editor.text()
    open_tags(editor, 'difficulty')
    check_box(editor, 'setting', True)
    checks.check('an enum setting has no lowest or highest', not editor.js("return !!document.querySelector('dialog.ask-dialog [data-key=\"min\"]')"))
    editor.dialog_ok()
    checks.check('the category is needed', 'Give the category' in (editor.dialog_problem() or ''), editor.dialog_problem())
    editor.set_field('category', 'Zombies')
    save(editor)
    checks.check('a choice of the enum\'s members', '@Setting("Zombies", "Difficulty") globalvar Difficulty difficulty = Difficulty.Normal;' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def main():
    folder = write_project('tags-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            for label, group in [('variables page', variables_page), ('add tags', add_tags), ('change a setting', change_setting),
                                 ('remove a tag', remove_tag), ('enum setting', enum_setting)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'tags-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
