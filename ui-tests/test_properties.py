"""The editor and properties (Type Name { get: value; set { ... } }): the wording of assigning one, the class page's
PROPERTIES card, a set's page, "+ Add property", and the Variables page's properties. Run: python3 test_properties.py
(it starts the test server itself, on a copy of its project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """globalvar Number deaths;
globalvar Number score;

# Never below 0.
Number Score
{
    get: score;
    set
    {
        score = Max(value, 0);
    }
}

Number Doubled: score * 2;

class Zombie
{
    Number health = 100;

    # From 0 to 100.
    public Number Health
    {
        get: health;
        private set "Set Zombie Health"
        {
            health = Min(Max(value, 0), 100);
            if (health == 0)
                deaths += 1;
        }
    }

    public Number Twice: health * 2;

    public void Hurt(Number amount)
    {
        Health -= amount;
    }
}

globalvar Zombie zombie;

rule: "Use"
{
    zombie = new Zombie();
    zombie.Hurt(30);
    Score = 5;
    Score += 2;
    Score++;
}
"""

ERRORS = "return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'error').map(d => d.message)"

checks = Checks('properties')


def card_heads(editor):
    return editor.js("return [...document.querySelectorAll('#main section.card .card-head')].map(e => e.firstChild.textContent)")


def card_rows(editor, head):
    """The text of each row of the card whose head starts with `head`, without its tools or drop-downs."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? [...card.querySelectorAll('li.row')].map(li => { const cells = li.querySelector('.enum-cells').cloneNode(true);
          cells.querySelectorAll('select').forEach(s => s.remove()); return cells.textContent; }) : null;""", head)


def row_tool(editor, head, name, tool):
    """Clicks a tool of the row (in the card whose head starts with `head`) whose name is `name`."""
    found = editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        const row = card && [...card.querySelectorAll('li.row')].find(r => r.querySelector('.enum-name .w-var, .enum-name .w-fn')?.textContent === arguments[1]);
        const button = row && [...row.querySelectorAll('.tools button')].find(b => b.textContent === arguments[2]);
        if (!button || button.disabled) return false; button.click(); return true;""", head, name, tool)
    if not found:
        raise RuntimeError(f'no {tool} for {name} in {head}')
    time.sleep(0.3)


def heading(editor):
    return editor.js("return document.querySelector('#main h1')?.textContent ?? null")


def access_of(editor, head, name):
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        const row = card && [...card.querySelectorAll('li.row')].find(r => r.querySelector('.enum-name .w-var')?.textContent === arguments[1]);
        return row?.querySelector('select.access')?.value ?? null;""", head, name)


def wording(editor):
    editor.outline('Use')
    rows = editor.rows()
    for row in ['Set Score(5)', 'Modify Score(Add, 2)', 'Modify Score(Add, 1)']:
        checks.contains('a property assigned reads as its set: ' + row, rows, row)
    editor.click_row('Modify Score(Add, 2)')
    shown = editor.help()
    checks.equal('help names it', shown['name'], 'Modify Score')
    checks.check('help has the property\'s doc and says the set runs', 'Never below 0.' in (shown['doc'] or '') and 'Runs the set of the property Score' in (shown['doc'] or ''), shown)
    checks.equal('help lists what it takes', [param.split(':')[0] for param in shown['params']], ['Operation', 'Value'])


def class_page(editor):
    editor.outline('Zombie')
    checks.contains('a properties card', card_heads(editor), 'PROPERTIES (2)')
    rows = card_rows(editor, 'PROPERTIES')
    checks.equal('its rows', rows, [
        'From 0 to 100.Healthsubroutine "Set Zombie Health"Numberget healthset (private)',
        'TwicemacroNumberget health * 2no set',
    ])
    checks.equal('who can use them', [access_of(editor, 'PROPERTIES', 'Health'), access_of(editor, 'PROPERTIES', 'Twice')], ['public', 'public'])
    checks.check('no other members left over', not any(head.startswith('OTHER') for head in card_heads(editor)), card_heads(editor))

    # A method assigning it, in its class.
    editor.js("""const row = [...document.querySelectorAll('#main li.row')].find(r => r.querySelector('.w-fn')?.textContent === 'Hurt');
        [...row.querySelectorAll('button')].find(b => b.textContent === 'Open').click();""")
    time.sleep(0.3)
    checks.equal('in its class, the object is this one', editor.rows(), ['Modify Health(Subtract, amount)'])


def set_page(editor):
    editor.outline('Zombie')
    row_tool(editor, 'PROPERTIES', 'Health', 'Open set')
    checks.equal('the set\'s heading', heading(editor), 'Property: Zombie.Health (set)')
    checks.check('it says when it runs', 'These actions run when Health is assigned' in editor.js("return document.querySelector('#main').textContent"))
    rows = editor.rows()
    checks.equal('its actions', len(rows), 4)
    checks.check('value reads as a value of its own', 'value' in rows[0], rows)
    before = editor.text()
    editor.open_picker('+ Add action')
    editor.picker_search('wait')
    editor.pick('Wait')
    editor.settle()
    checks.check('an action goes in the set', 'deaths += 1;\n            Wait(' in editor.text() or 'Wait(' in editor.text().split('private set')[1].split('public Number Twice')[0], editor.text())
    editor.undo()
    checks.equal('undo takes it back', editor.text(), before)
    editor.js("[...document.querySelectorAll('#main button.back-link')].find(b => b.textContent.includes('Class Zombie')).click()")
    time.sleep(0.3)
    checks.equal('back to the class', heading(editor), 'Class: Zombie')


def add_property(editor):
    editor.outline('Zombie')
    before = editor.text()
    editor.click_button('+ Add property')
    editor.wait_dialog()
    editor.set_field('name', 'Health')
    editor.dialog_ok()
    checks.check('a name in use is refused', (editor.dialog_problem() or '') != '', editor.dialog_problem())
    editor.set_field('name', 'Armor')
    editor.set_field('field', 'Armor')
    editor.dialog_ok()
    checks.check('the field needs a name of its own', 'The field needs a name of its own' in (editor.dialog_problem() or ''), editor.dialog_problem())
    editor.set_field('field', '')
    editor.set_field('setAccess', 'private')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    text = editor.text()
    checks.check('the field is added with the others', '    Number health = 100;\n    Number armor;\n' in text, text)
    checks.check('the property after the properties', 'public Number Twice: health * 2;\n\n    public Number Armor\n    {\n        get: armor;\n        private set\n        {\n            armor = value;\n        }\n    }\n' in text, text)
    checks.equal('its set opens', heading(editor), 'Property: Zombie.Armor (set)')
    checks.equal('no problems', editor.errors(), [])
    editor.undo()
    checks.equal('one undo takes both back', editor.text(), before)

    # A field by that name already: the property uses it.
    editor.outline('Zombie')
    editor.click_button('+ Add property')
    editor.wait_dialog()
    editor.set_field('name', 'Hp')
    editor.set_field('field', 'health')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    checks.equal('no second field', editor.text().count('Number health'), 1)
    checks.check('over the field it has', 'get: health;' in editor.text().split('public Number Hp')[1], editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before)


def change_member(editor):
    editor.outline('Zombie')
    before = editor.text()
    row_tool(editor, 'PROPERTIES', 'Health', 'Rename')
    editor.js("""const box = document.querySelector('#main input.rename'); box.value = 'Vitality';
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""")
    time.sleep(0.5)
    editor.settle()
    text = editor.text()
    checks.check('a rename renames the property and where it is assigned', 'public Number Vitality' in text and 'Vitality -= amount;' in text and 'Number Health' not in text and 'Health -=' not in text, text)
    editor.undo()
    checks.equal('undo', editor.text(), before)
    editor.outline('Zombie')
    editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith('PROPERTIES'));
        const row = [...card.querySelectorAll('li.row')].find(r => r.querySelector('.enum-name .w-var')?.textContent === 'Twice');
        const select = row.querySelector('select.access'); select.value = 'private'; select.dispatchEvent(new Event('change'));""")
    time.sleep(0.5)
    editor.settle()
    checks.check('a property made private', '    private Number Twice: health * 2;\n' in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before)


def variables_page(editor):
    editor.outline('Global and player variables')
    checks.contains('a properties card', card_heads(editor), 'PROPERTIES (2)')
    checks.equal('the file\'s properties', card_rows(editor, 'PROPERTIES'), ['Never below 0.ScoreNumberget Global.scoreset', 'DoubledmacroNumberget Global.score * 2no set'])
    checks.check('no other table for them', not any(head.startswith('OTHER') for head in card_heads(editor)), card_heads(editor))
    row_tool(editor, 'PROPERTIES', 'Score', 'Open set')
    checks.equal('its set', heading(editor), 'Property: Score (set)')
    checks.equal('its actions', editor.rows(), ['Set Global Variable(score, Max(value, 0))'])
    editor.js("[...document.querySelectorAll('#main button.back-link')].find(b => b.textContent.includes('Variables')).click()")
    time.sleep(0.3)
    checks.equal('back to the variables', heading(editor), 'Variables')


def main():
    folder = write_project('properties-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            checks.equal('the test mode compiles', editor.js(ERRORS), [])
            for label, group in [('wording', wording), ('class page', class_page), ('set page', set_page), ('add property', add_property),
                                 ('rename and access', change_member), ('variables page', variables_page)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'properties-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
