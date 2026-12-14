"""The editor and destructuring ((low, high) = (high, low), define (health, armor) = Strongest(5)): the rows' wording,
the new variables read as the rule's own, foreach taking each value apart, the picker's "Take apart what F gives back",
and editing, moving and deleting such a row. Run: python3 test_destructuring.py (it starts the test server itself, on a
copy of its project in the scratch folder, and stops it at the end).
"""

import sys

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """# Values that go together.
globalvar Number low;
globalvar Number high;
globalvar (Number, Vector)[] pairs = [(1, Vector(1, 0, 0)), (2, Vector(2, 0, 0))];
globalvar Number total;
playervar Number kills;

(Number health, Number armor) Strongest(Number bonus)
{
    return (health: 100 + bonus, armor: 50);
}

(Number, Vector) Spot()
{
    return (1, Vector(0, 0, 0));
}

rule: "Swap"
{
    (low, high) = (high, low);
    define (health, armor) = Strongest(5);
    (Number hp, Number shield) = Strongest(1);
    (Number fresh, low) = Strongest(2);
    ((low, _), high) = ((1, 2), 3);
    total = health + hp + fresh;
}

rule: "Each"
{
    foreach ((Number id, Vector at) in pairs)
        total += id;
}

rule: "Players"
Event.OngoingPlayer
{
    (kills, low) = (low, kills);
}

rule: "Typed"
{
    ((Number x, Number y) corner, Number depth) = ((1, 2), 3);
}
"""

checks = Checks('destructuring')


def escape_inline_edit(editor):
    """A picked entry that must be finished opens its row as code: close it (the code stays)."""
    editor.js("""const box = document.querySelector('#main textarea.inline-edit');
        if (box) box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));""")
    editor.settle()


def row_tool(editor, words, tool):
    """Clicks a tool (Edit, Move up, Move down, Delete) of the action row with these words."""
    found = editor.js("""const row = [...document.querySelectorAll('#main section.actions li.row')].find(r => r.querySelector('.words')?.textContent === arguments[0]);
        const button = row && [...row.querySelectorAll('.tools button')].find(b => b.textContent === arguments[1] || b.title === arguments[1]);
        if (!button) return false; button.click(); return true;""", words, tool)
    checks.check(f'the row {words} has {tool}', found)
    editor.settle()


def wording(editor):
    editor.outline('Swap')
    checks.equal('the rows', editor.rows(), [
        'Set Global.low, Global.high = (Global.high, Global.low)',
        'Define health, armor = Strongest(5)',
        'Define hp, shield = Strongest(1)',
        'Set fresh (new), Global.low = Strongest(2)',
        'Set (Global.low, _), Global.high = ((1, 2), 3)',
        'Set Global Variable(total, health + hp + fresh)',
    ])
    editor.outline('Each')
    checks.equal('foreach takes each value apart', editor.rows(), [
        'For Each((id, at) in Global.pairs)',
        'Modify Global Variable(total, Add, id)',
        'End',
    ])
    editor.outline('Players')
    checks.equal('player variables', editor.rows(), ['Set Event Player.kills, Global.low = (Global.low, Event Player.kills)'])
    editor.outline('Typed')
    checks.equal('a tuple kept whole in a new variable', editor.rows(), ['Define corner, depth = ((1, 2), 3)'])


def picker(editor):
    editor.outline('Swap')
    before = editor.text()
    editor.open_picker('+ Add action')
    entries = editor.picker_groups().get('Tuples', [])
    for name in ['Take apart what Strongest gives back', 'Take apart what Spot gives back', 'Keep what Strongest gives back']:
        checks.contains('picker offers ' + name, entries, name)
    editor.hover_entry('Take apart what Strongest gives back')
    doc = editor.picker_doc()
    checks.check('its doc names the new variables, not taken in this rule', 'keeps each in a new variable of its own: health2 (Number), armor2 (Number)' in doc and 'bonus' in doc, doc)
    editor.pick('Take apart what Strongest gives back')
    checks.check('a new variable for each value, its parameter to change', 'define (health2, armor2) = Strongest(0);' in editor.text(), editor.text())
    checks.check('the row opens to be finished', editor.js("return !!document.querySelector('#main textarea.inline-edit')"))
    escape_inline_edit(editor)
    checks.equal('it compiles', editor.errors(), [])
    checks.contains('its row', editor.rows(), 'Define health2, armor2 = Strongest(0)')
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.open_picker('+ Add action')
    editor.pick('Take apart what Spot gives back')
    checks.check('values without names', 'define (value1, value2) = Spot();' in editor.text(), editor.text())
    escape_inline_edit(editor)
    checks.equal('it compiles too', editor.errors(), [])
    editor.undo()
    checks.equal('undo again', editor.text(), before)

    # Another rule has none of those names yet.
    editor.outline('Each')
    before = editor.text()
    editor.open_picker('+ Add action')
    editor.pick('Take apart what Strongest gives back')
    checks.check('the tuple\'s own names', 'define (health, armor) = Strongest(0);' in editor.text(), editor.text())
    escape_inline_edit(editor)
    checks.equal('it compiles in the other rule', editor.errors(), [])
    editor.undo()
    checks.equal('undo in the other rule', editor.text(), before)

    # A new variable given a tuple type is one of the rule's tuples.
    editor.outline('Typed')
    editor.open_picker('+ Add action')
    entries = editor.picker_groups().get('Tuples', [])
    for name in ['Set corner', 'Set corner.x', 'Set corner.y']:
        checks.contains('a typed new variable offers ' + name, entries, name)
    checks.lacks('a Number is no tuple', entries, 'Set depth')
    editor.close_picker()

    # Conditions don't take values apart.
    editor.outline('Swap')
    editor.open_picker('+ Add condition')
    checks.lacks('no take apart in conditions', editor.picker_groups().get('Tuples', []), 'Take apart what Strongest gives back')
    editor.close_picker()


def row_tools(editor):
    editor.outline('Swap')
    before = editor.text()
    swap = 'Set Global.low, Global.high = (Global.high, Global.low)'
    row_tool(editor, swap, 'Edit')
    code = editor.js("return document.querySelector('#main textarea.inline-edit')?.value")
    checks.equal('the row opens as its code', code, '(low, high) = (high, low)')
    editor.js("""const box = document.querySelector('#main textarea.inline-edit'); box.value = '(high, low) = (low, 5)';
        box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""")
    editor.settle()
    checks.check('the edit is in the code', '    (high, low) = (low, 5);\n' in editor.text(), editor.text())
    checks.equal('the edited row', editor.rows()[0], 'Set Global.high, Global.low = (Global.low, 5)')
    checks.equal('the edit compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo the edit', editor.text(), before)

    row_tool(editor, swap, 'Move down')
    checks.equal('moved below the next row', editor.rows()[:2], ['Define health, armor = Strongest(5)', swap])
    checks.check('the code moved with its semicolon', '    define (health, armor) = Strongest(5);\n    (low, high) = (high, low);\n' in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo the move', editor.text(), before)

    row_tool(editor, 'Define hp, shield = Strongest(1)', 'Delete')
    checks.check('deleted, its semicolon too', '(Number hp, Number shield)' not in editor.text() and ';;' not in editor.text(), editor.text())
    checks.check('its names are missing now', any('hp' in error for error in editor.errors()), editor.errors())
    editor.undo()
    checks.equal('undo the delete', editor.text(), before)
    checks.equal('it compiles again', editor.errors(), [])


def main():
    folder = write_project('destructuring-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            checks.equal('the test project compiles', editor.errors(), [])
            for label, group in [('wording', wording), ('picker', picker), ('row tools', row_tools)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'destructuring-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
