"""The editor and tuples ((Number health, Number armor) Strongest() gives back two values): their wording, the Variables
page, the picker's Tuples group, and "+ Add method" / "+ Add constructor" with tuple types. Run: python3 test_tuples.py
(it starts the test server itself, on a copy of its project in the scratch folder, and stops it at the end).
"""

import sys

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """# Values that go together.
globalvar (Number low, Number high) range = (2, 9);
globalvar (Number, Vector) spot;
playervar (Player who, Number hits) lastHit;
globalvar ((Number) => Number add, Number start) step;

(Number health, Number armor) Strongest(Number bonus)
{
    return (health: 100 + bonus, armor: 50);
}

class Zombie
{
    public Number Health;

    public constructor((Number, Number) at)
    {
        Health = at.Item1;
    }
}

rule: "Start"
{
    range = (2, 9);
    define best = Strongest(5);
    spot = (best.health, Vector(1, 2, 3));
    (Number x, Number y) corner = (1, 2);
}

rule: "Named"
Event.OngoingPlayer
{
    lastHit = (who: EventPlayer(), hits: 1);
}

rule: "Same range" if (range == (2, 9))
{
    range.low = 3;
}
"""

checks = Checks('tuples')


def picker_entries(editor, label):
    editor.open_picker(label)
    entries = editor.picker_groups().get('Tuples', [])
    return entries


def escape_inline_edit(editor):
    """A picked entry that must be finished opens its row as code: close it (the code stays)."""
    editor.js("""const box = document.querySelector('#main textarea.inline-edit');
        if (box) box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));""")
    editor.settle()


def wording(editor):
    editor.outline('Start')
    rows = editor.rows()
    checks.equal('a tuple value', rows[0], 'Set Global Variable(range, (2, 9))')
    checks.equal('a value of the tuple a function gives back', rows[2], 'Set Global Variable(spot, (best.health, Vector(1, 2, 3)))')
    editor.outline('Named')
    checks.equal('named values', editor.rows(), ['Set Player Variable(Event Player, lastHit, (who: Event Player, hits: 1))'])
    names = editor.js("return [...document.querySelectorAll('#main section.actions li.row .words .w-arg-name')].map(e => e.textContent)")
    checks.equal('the names are marked as names, as named arguments are', names, ['who: ', 'hits: '])
    editor.outline('Same range')
    checks.equal('== on tuples', editor.condition_rows(), ['Global.range  ==  (2, 9)'])


def variables_page(editor):
    editor.outline('Global and player variables')
    rows = editor.js("""return [...document.querySelectorAll('#main tr')].filter(tr => tr.querySelector('td'))
        .map(tr => [...tr.children].slice(0, 2).map(td => td.textContent));""")
    checks.equal('tuple types as written', rows, [
        ['range', '(Number low, Number high)'],
        ['spot', '(Number, Vector)'],
        ['step', '((Number) => Number add, Number start)'],
        ['lastHit', '(Player who, Number hits)'],
    ])


def picker_actions(editor):
    editor.outline('Start')
    before = editor.text()
    entries = picker_entries(editor, '+ Add action')
    for name in ['Keep what Strongest gives back', 'Set Global.range', 'Set Global.range.low', 'Set Global.range.high',
                 'Set Global.spot', 'Set Global.spot.Item1', 'Set Global.spot.Item2', 'Set corner', 'Set corner.x',
                 'Set Global.step.add', 'Set Global.step.start']:
        checks.contains('picker offers ' + name, entries, name)
    checks.check('a global rule offers no player variables', not any('Event Player.' in entry for entry in entries), entries)
    checks.lacks('values are not compared in actions', entries, 'Compare Global.range.low')
    editor.hover_entry('Keep what Strongest gives back')
    doc = editor.picker_doc()
    checks.check('its doc says what it keeps', 'gives back 2 values' in doc and 'strongest.health, strongest.armor' in doc and 'bonus' in doc, doc)
    editor.hover_entry('Set Global.range.low')
    checks.check('a value\'s doc', 'low, a Number' in editor.picker_doc() and 'The others keep theirs' in editor.picker_doc(), editor.picker_doc())

    editor.pick('Keep what Strongest gives back')
    checks.check('a new variable for what it gives back, its parameter to change', 'define strongest = Strongest(0);' in editor.text(), editor.text())
    checks.check('the row opens to be finished', editor.js("return !!document.querySelector('#main textarea.inline-edit')"))
    escape_inline_edit(editor)
    checks.equal('it compiles', editor.errors(), [])
    entries = picker_entries(editor, '+ Add action')
    editor.pick('Keep what Strongest gives back')
    checks.check('a name not taken yet', 'define strongest2 = Strongest(0);' in editor.text(), editor.text())
    escape_inline_edit(editor)
    checks.equal('the second compiles', editor.errors(), [])
    editor.undo()
    editor.undo()
    checks.equal('undo takes both back', editor.text(), before)

    for name, code in [('Set Global.range', 'range = (0, 0);'), ('Set Global.range.low', 'range.low = 0;'),
                       ('Set Global.spot', 'spot = (0, Vector(0, 0, 0));'), ('Set Global.spot.Item2', 'spot.Item2 = Vector(0, 0, 0);'),
                       ('Set corner.y', 'corner.y = 0;')]:
        editor.open_picker('+ Add action')
        editor.pick(name)
        checks.check(name + ' puts in ' + code, code in editor.text(), editor.text())
        escape_inline_edit(editor)
        checks.equal(name + ' compiles', editor.errors(), [])
        editor.undo()
        checks.equal(name + ' undo', editor.text(), before)

    # A rule that runs for each player offers the player variables, with a player to start a Player value.
    editor.outline('Named')
    before = editor.text()
    entries = picker_entries(editor, '+ Add action')
    for name in ['Set Event Player.lastHit', 'Set Event Player.lastHit.who', 'Set Global.range']:
        checks.contains('a player rule offers ' + name, entries, name)
    editor.pick('Set Event Player.lastHit')
    checks.check('a player starts as Event Player', 'lastHit = (EventPlayer(), 0);' in editor.text(), editor.text())
    escape_inline_edit(editor)
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def picker_conditions(editor):
    editor.outline('Same range')
    before = editor.text()
    entries = picker_entries(editor, '+ Add condition')
    for name in ['Compare Global.range.low', 'Compare Global.range.high', 'Compare Global.spot.Item2']:
        checks.contains('conditions offer ' + name, entries, name)
    checks.lacks('conditions don\'t set', entries, 'Set Global.range')
    checks.lacks('conditions don\'t keep', entries, 'Keep what Strongest gives back')
    editor.pick('Compare Global.range.low')
    escape_inline_edit(editor)
    checks.equal('the condition', editor.condition_rows(), ['Global.range  ==  (2, 9)', 'Global.range.low  ==  0'])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def add_method(editor):
    before = editor.text()
    editor.outline('Zombie')
    editor.click_button('+ Add method')
    editor.wait_dialog()
    editor.set_field('name', 'Weakest')
    editor.set_field('params', '(Number, Number) pair, (Player who, Vector at)[] hits')
    editor.set_field('returns', '(Number health, Number armor)')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    text = editor.text()
    checks.check('tuple parameters and a tuple given back',
                 'public (Number health, Number armor) Weakest((Number, Number) pair, (Player who, Vector at)[] hits)' in text, text)
    checks.check('it starts by giving back a value for each', 'return (0, 0);' in text, text)
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def add_constructor(editor):
    before = editor.text()
    editor.outline('Zombie')
    editor.click_button('+ Add constructor')
    editor.wait_dialog()
    editor.set_field('params', '(Number x, Number y) spot')
    editor.dialog_ok()
    checks.equal('the names of a tuple\'s values don\'t make another type', editor.dialog_problem(),
                 'Zombie already has a constructor that takes these types of values.')
    editor.set_field('params', '(Number, Number, Number) spot')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    checks.check('three values are another type', 'public constructor((Number, Number, Number) spot)' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def main():
    folder = write_project('tuples-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            checks.equal('the test project compiles', editor.errors(), [])
            for label, group in [('wording', wording), ('variables page', variables_page), ('picker actions', picker_actions),
                                 ('picker conditions', picker_conditions), ('add method', add_method), ('add constructor', add_constructor)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'tuples-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
