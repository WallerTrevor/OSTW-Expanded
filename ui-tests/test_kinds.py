"""The editor and kinds (Position and Direction over Vector, Seconds, Meters, Degrees and Radians over Number: Kinds.cs,
kinds.js): the Variables table's type hover saying what a kind is, the compiler's kind warnings on rows, the kinds
offered while typing a type ("+ Add global variable", "+ Add field") and what they start as, "Tags…" making a lobby
setting of Seconds or packing it as it would a Number, the PACKED card's range for one, the picker's note on what kinds
an action or value takes and gives, and a project's own type named like a kind (an enum Direction) keeping the name.
Run: python3 test_kinds.py (it starts the test server itself, on copies of its projects in the scratch folder, and
stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """globalvar Position home = Vector(0, 10, 0);
globalvar Position[] stops;
globalvar Seconds roundTime = 30;
@Packed globalvar Boolean doorOpen;
@Packed(0, 60) globalvar Seconds left = 10;
playervar Direction aim;
playervar Meters reach = 5;
playervar Number score;

struct Spot
{
    public Position Place;
}

rule: "Move" Event.OngoingPlayer
{
    Teleport(EventPlayer(), home);
    aim = FacingDirectionOf(EventPlayer());
    Teleport(EventPlayer(), aim);
    Wait(reach);
    ApplyImpulse(EventPlayer(), aim, 10, Relative.ToWorld, ContraryMotion.Cancel);
}
"""

# A project with an enum of its own named Direction: the name is the enum's.
OWN = """enum Direction { North, South }

globalvar Direction heading = Direction.North;
globalvar Position spot;

rule: "Turn"
{
    heading = Direction.South;
}
"""

checks = Checks('kinds')

ABOUT = {
    'Position': 'Position: a place in the world, as Position Of gives. It is a Vector in the workshop; the compiler warns when a value of another '
                'kind is given to it, and a plain Vector goes anywhere.',
    'Seconds': 'Seconds: a time, as Total Time Elapsed gives. It is a Number in the workshop; the compiler warns when a value of another kind is '
               'given to it, and a plain Number goes anywhere.',
    'Direction': 'Direction: a way to go, as Facing Direction Of gives. It is a Vector in the workshop; the compiler warns when a value of another '
                 'kind is given to it, and a plain Vector goes anywhere.',
    'Meters': 'Meters: a distance, as Distance Between gives. It is a Number in the workshop; the compiler warns when a value of another kind is '
              'given to it, and a plain Number goes anywhere.',
}
WARNS = 'The compiler warns when a value of another kind is given; a plain Vector or Number goes anywhere.'
KINDS = ['Position', 'Direction', 'Seconds', 'Meters', 'Degrees', 'Radians']


def type_cells(editor):
    """[name, type, the type's hover] of each variable row of the Variables page."""
    editor.outline('Global and player variables')
    time.sleep(0.2)
    return editor.js("""return [...document.querySelectorAll('#main tr')].filter(tr => tr.querySelector('td') && tr.children[1])
        .map(tr => [tr.children[0].firstChild?.textContent ?? '', tr.children[1].textContent, tr.children[1].title]);""")


def open_tags(editor, name):
    editor.outline('Global and player variables')
    editor.js("""const row = [...document.querySelectorAll('#main tr')].find(tr => tr.children[0]?.firstChild?.textContent === arguments[0]);
        [...row.querySelectorAll('.row-tools button')].find(button => button.textContent === 'Tags…').click();""", name)
    editor.wait_dialog()


def has_field(editor, key):
    return editor.js("return !!document.querySelector(`dialog.ask-dialog [data-key=\"${arguments[0]}\"]`)", key)


def check_box(editor, key, checked):
    editor.js("""const box = document.querySelector(`dialog.ask-dialog [data-key="${arguments[0]}"]`);
        box.checked = arguments[1]; box.dispatchEvent(new Event('change'));""", key, checked)


def save(editor):
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()


def undo(editor, before):
    editor.undo()
    checks.equal('undo', editor.text(), before)


def variables_page(editor):
    cells = type_cells(editor)
    for name, kind in [('home', 'Position'), ('roundTime', 'Seconds'), ('aim', 'Direction'), ('reach', 'Meters')]:
        checks.contains(f'a {kind} variable: its type, and a hover saying what the kind is', cells, [name, kind, ABOUT[kind]])
    checks.contains('an array of a kind: each value is one, and the array a Vector[]', cells, ['stops', 'Position[]',
                    'Position[]: each value is a place in the world, as Position Of gives. It is a Vector[] in the workshop; the compiler warns '
                    'when a value of another kind is given to it, and a plain Vector[] goes anywhere.'])
    checks.contains('another type\'s hover is the type', cells, ['score', 'Number', 'Number'])


def rows_and_warnings(editor):
    editor.outline('Move')
    editor.errors()
    time.sleep(0.3)
    rows = editor.js("""return [...document.querySelectorAll('#main section.actions li.row')].map(row => [row.querySelector('.words')?.textContent,
        [...row.querySelectorAll('.message.warning')].map(m => m.textContent)]);""")
    checks.equal('a Direction where a Position goes, and Meters where Seconds go, warn: each says how to fix it', rows, [
        ['Teleport(Event Player, Global.home)', []],
        ['Set Player Variable(Event Player, aim, Facing Direction Of(Event Player))', []],
        ['Teleport(Event Player, Event Player.aim)', ["Teleport's Position takes a Position, and this is a Direction: the place a distance that way "
                                                      "is place + direction * distance, or write <Vector> before it to give it as it is"]],
        ['Wait(Event Player.reach, Ignore Condition)', ["Wait's Time takes Seconds, and this is Meters: write <Number> before it to give it as it is"]],
        ['Apply Impulse(Event Player, Event Player.aim, 10, To World, Cancel Contrary Motion)', []]])
    checks.equal('warnings are not errors: it compiles', editor.errors(), [])


def add_variable(editor):
    editor.outline('Global and player variables')
    before = editor.text()
    editor.click_button('+ Add global variable')
    editor.wait_dialog()
    message = editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")
    checks.check('the dialog says what the kinds are', 'A Position or a Direction is a Vector, and Seconds, Meters, Degrees or Radians a Number: '
                 'the compiler warns when a value of another kind is given to it.' in message, message)
    options = editor.field('type')['options'] or []
    checks.equal('the kinds are offered while typing the type', [option for option in options if option in KINDS], KINDS)
    editor.set_field('name', 'spawn')
    editor.set_field('type', 'Position')
    save(editor)
    checks.check('a Position global is declared', 'globalvar Position spawn;' in editor.text(), editor.text()[:300])
    checks.equal('it compiles', editor.errors(), [])
    checks.contains('its row has the kind\'s hover', type_cells(editor), ['spawn', 'Position', ABOUT['Position']])
    undo(editor, before)


def add_field(editor):
    editor.outline('Spot')
    before = editor.text()
    editor.click_button('+ Add field')
    editor.wait_dialog()
    checks.check('the struct\'s field types offer the kinds', all(kind in (editor.field('type')['options'] or []) for kind in KINDS),
                 editor.field('type')['options'])
    starts = []
    for kind in ['Position', 'Seconds', 'Direction[]', 'Number']:
        editor.set_field('type', kind)
        starts.append([kind, editor.field('value')['value']])
    checks.equal('a kind starts as its Vector or Number does', starts,
                 [['Position', 'Vector(0, 0, 0)'], ['Seconds', '0'], ['Direction[]', '[]'], ['Number', '0']])
    editor.set_field('name', 'Wait')
    editor.set_field('type', 'Seconds')
    save(editor)
    checks.check('the field is added', 'public Seconds Wait;' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    undo(editor, before)


def tags(editor):
    before = editor.text()
    open_tags(editor, 'roundTime')
    checks.check('Seconds can be a lobby setting', has_field(editor, 'setting'))
    check_box(editor, 'setting', True)
    checks.check('a number setting, with a lowest and a highest', has_field(editor, 'min') and has_field(editor, 'max'))
    editor.set_field('category', 'Game')
    editor.set_field('min', '1')
    editor.set_field('max', '60')
    save(editor)
    checks.check('a setting of Seconds is a number setting', '@Setting("Game", "Round Time", min: 1, max: 60) globalvar Seconds roundTime = 30;' in editor.text(),
                 editor.text()[:300])
    checks.equal('it compiles', editor.errors(), [])
    undo(editor, before)

    open_tags(editor, 'reach')
    checks.check('Meters can be packed, as a Number can', has_field(editor, 'packed'))
    check_box(editor, 'packed', True)
    checks.equal('with a range', [editor.field('low')['value'], editor.field('high')['value']], ['0', '15'])
    editor.set_field('high', '100')
    save(editor)
    checks.check('it is packed', '@Packed(0, 100) playervar Meters reach = 5;' in editor.text(), editor.text()[:400])
    checks.equal('it compiles', editor.errors(), [])
    undo(editor, before)

    open_tags(editor, 'home')
    checks.check('a Position can\'t be packed, as a Vector can\'t', not has_field(editor, 'packed'))
    editor.dialog_cancel()


def packed_card(editor):
    editor.outline('Global and player variables')
    time.sleep(0.2)
    rows = editor.js("""const card = document.querySelector('#main .packed-card');
        return card && [...card.querySelectorAll('.packed-shared tr')].slice(1).map(tr => [...tr.children].map(td => td.textContent));""")
    # left is the last in the shared variable: reading it needs no % (as weapon in test_packed.py).
    checks.equal('Seconds packed: the range it holds, and += costs as a Number\'s', rows, [
        ['doorOpen', 'bit 0', 'true or false', '3 more', '5 more', '—'],
        ['left', '1 to 6', '0 to 60', '5 more', '10 more', 'none with a number written out, 3 more otherwise']])


def picker(editor):
    editor.outline('Move')
    editor.open_picker('+ Add action')
    notes = {}
    for search, name in [('Teleport', 'Teleport'), ('Wait', 'Wait'), ('Create Effect', 'Create Effect'), ('Apply Impulse', 'Apply Impulse'), ('Heal', 'Heal')]:
        editor.picker_search(search)
        time.sleep(0.1)
        editor.hover_entry(name)
        notes[name] = editor.js("return document.querySelector('#picker-doc .kinds')?.textContent ?? null")
    checks.equal('an action\'s kinds: what each parameter takes', notes, {
        'Teleport': 'Position takes a Position. ' + WARNS,
        'Wait': 'Time takes Seconds. ' + WARNS,
        'Create Effect': 'Position takes a Position, Radius Meters. ' + WARNS,
        'Apply Impulse': 'Direction takes a Direction. ' + WARNS,
        'Heal': None})
    editor.close_picker()

    editor.open_picker('+ Add condition')
    notes = {}
    for search, name in [('Position Of', 'Position Of'), ('Direction Towards', 'Direction Towards'), ('Total Time Elapsed', 'Total Time Elapsed'),
                         ('Arccosine In Radians', 'Arccosine In Radians'), ('Distance Between', 'Distance Between')]:
        editor.picker_search(search)
        time.sleep(0.1)
        editor.hover_entry(name)
        notes[name] = editor.js("return document.querySelector('#picker-doc .kinds')?.textContent ?? null")
    checks.equal('a value\'s kind: what it gives, and what it takes', notes, {
        'Position Of': 'Gives a Position: a place in the world, as Position Of gives. ' + WARNS,
        'Direction Towards': 'Gives a Direction: a way to go, as Facing Direction Of gives. Start Pos takes a Position, End Pos a Position. ' + WARNS,
        'Total Time Elapsed': 'Gives Seconds: a time, as Total Time Elapsed gives. ' + WARNS,
        'Arccosine In Radians': 'Gives Radians: an angle, as Arccosine In Radians gives. ' + WARNS,
        'Distance Between': 'Gives Meters: a distance, as Distance Between gives. ' + WARNS})
    editor.close_picker()


def own_names(editor):
    cells = type_cells(editor)
    checks.contains('an enum Direction of the project\'s own: its hover is the type', cells, ['heading', 'Direction', 'Direction'])
    checks.contains('the other kinds are still kinds', cells, ['spot', 'Position', ABOUT['Position']])
    before = editor.text()
    open_tags(editor, 'heading')
    check_box(editor, 'setting', True)
    checks.check('its setting is a choice of the enum\'s members, not a number', not has_field(editor, 'min'))
    editor.set_field('category', 'Game')
    save(editor)
    checks.check('the setting is written', '@Setting("Game", "Heading") globalvar Direction heading = Direction.North;' in editor.text(), editor.text()[:300])
    checks.equal('it compiles', editor.errors(), [])
    undo(editor, before)


def main():
    folder = write_project('kinds-main', {'main.ostw': MAIN})
    own = write_project('kinds-own', {'main.ostw': OWN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            for label, group in [('variables page', variables_page), ('rows and warnings', rows_and_warnings), ('add variable', add_variable),
                                 ('add field', add_field), ('tags', tags), ('packed card', packed_card), ('picker', picker)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(own))
            checks.equal('the project with its own Direction compiles', editor.errors(), [])
            checks.run('own names', lambda: own_names(editor))
            checks.equal('no editor errors there either', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'kinds-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
