"""The editor and packed variables (@Packed, Packing.cs): the "packed" chip with its bits and costs, the PACKED card of the
Variables page (each shared variable, a bar of its 24 bits, and what each use of its variables costs), rows that keep the
variable's name with a hover saying how the workshop reads or sets it and what that costs, and "Tags…", which packs a
variable, changes its range and unpacks it. Run: python3 test_packed.py (it starts the test server itself, on a copy of
its project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """enum Weapon { Rifle, Cannon, Laser }

@Packed globalvar Boolean doorOpen;
@Packed(0, 15) globalvar Number level = 3;
@Packed globalvar Weapon weapon = Weapon.Cannon;
globalvar Number round;
globalvar Number lives = 20;
globalvar Vector spot;
@Packed(0, 7) playervar Number tier;
playervar Number gold;

rule: "Use"
{
    level = 5;
    level += 1;
    doorOpen = true;
    round = level;
}

rule: "Each" Event.OngoingPlayer
{
    tier = 2;
    tier++;
}
"""

checks = Checks('packed')

COSTS = "Each use costs elements a variable of its own doesn't: "


def row_of(editor, name):
    """The cells' text, the chips ([words, title]) and the tools of the variable's row."""
    return editor.js("""const row = [...document.querySelectorAll('#main tr')].find(tr => tr.children[0]?.firstChild?.textContent === arguments[0]);
        return row && { cells: [...row.children].map(td => td.textContent),
                        chips: [...row.querySelectorAll('.member-tag:not(.dead-tag)')].map(chip => [chip.textContent, chip.title]),
                        tools: [...row.querySelectorAll('.row-tools button')].map(button => button.textContent) };""", name)


def packed_card(editor):
    """The PACKED card: its head, and for each shared variable its name line, its bits bar ([class, flex, title]), its
    rows' cells and the titles of their read costs."""
    return editor.js("""const card = document.querySelector('#main .packed-card');
        return card && { head: card.querySelector('.card-head').textContent,
          shared: [...card.querySelectorAll('.packed-shared')].map(part => ({
            name: part.querySelector('.packed-name').textContent,
            bits: [...part.querySelectorAll('.packed-bits > span')].map(bar => [bar.className, bar.style.flexGrow, bar.title]),
            rows: [...part.querySelectorAll('tr')].slice(1).map(tr => [...tr.children].map(td => td.textContent)),
            reads: [...part.querySelectorAll('tr')].slice(1).map(tr => tr.children[3].title) })) };""")


def titles(editor):
    """[text, title] of each worded value with a title in the action rows."""
    return editor.js("return [...document.querySelectorAll('#main li.row .words [title], #main li.row .words[title]')].map(e => [e.textContent, e.title])")


def open_tags(editor, name):
    editor.outline('Global and player variables')
    editor.js("""const row = [...document.querySelectorAll('#main tr')].find(tr => tr.children[0]?.firstChild?.textContent === arguments[0]);
        [...row.querySelectorAll('.row-tools button')].find(button => button.textContent === 'Tags…').click();""", name)
    editor.wait_dialog()


def has_field(editor, key):
    return editor.js("return !!document.querySelector(`dialog.ask-dialog [data-key=\"${arguments[0]}\"]`)", key)


def checked(editor, key):
    return editor.js("return document.querySelector(`dialog.ask-dialog [data-key=\"${arguments[0]}\"]`).checked", key)


def check_box(editor, key, checked):
    editor.js("""const box = document.querySelector(`dialog.ask-dialog [data-key="${arguments[0]}"]`);
        box.checked = arguments[1]; box.dispatchEvent(new Event('change'));""", key, checked)


def save(editor):
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()


def variables_page(editor):
    editor.outline('Global and player variables')
    time.sleep(0.2)
    checks.equal('a packed number: its chip says where its bits are and what each use costs', row_of(editor, 'level')['chips'], [[
        'packed', '@Packed(0, 15): bits 1 to 4 of the global variable packed. ' + COSTS
        + 'reading it 8 more, = 13 more, += and -= none with a number written out (3 more with a value worked out as the game runs)']])
    checks.equal('a packed Boolean: no += to cost', row_of(editor, 'doorOpen')['chips'], [[
        'packed', '@Packed: bit 0 of the global variable packed. ' + COSTS + 'reading it 3 more, = 5 more']])
    checks.equal('a variable that is not packed has no chip', row_of(editor, 'round')['chips'], [])

    card = packed_card(editor)
    checks.check('the PACKED card counts the packed variables and says what packing trades',
                 card and card['head'] == 'PACKED (4)Saves variables; each use costs the elements shown more than a variable of its own',
                 card and card['head'])
    shared, player = card['shared']
    checks.equal('the shared global variable and its bits in use', shared['name'], 'Global.packed · 7 of 24 bits used')
    checks.equal('its bar: each variable\'s bits, then those free', shared['bits'], [
        ['packed-bit-0', '1', 'doorOpen: bit 0 of the global variable packed'],
        ['packed-bit-1', '4', 'level: bits 1 to 4 of the global variable packed'],
        ['packed-bit-0', '2', 'weapon: bits 5 to 6 of the global variable packed'],
        ['packed-free', '17', '17 bits free']])
    checks.equal('its rows: bits, what each holds and what each use costs', shared['rows'], [
        ['doorOpen', 'bit 0', 'true or false', '3 more', '5 more', '—'],
        ['level', '1 to 4', '0 to 15', '8 more', '13 more', 'none with a number written out, 3 more otherwise'],
        ['weapon', '5 to 6', 'a Weapon', '5 more', '10 more', '—']])
    checks.equal('a read cost\'s title is the read the workshop runs', shared['reads'], [
        'The workshop reads it as Global.packed % 2',
        'The workshop reads it as Round To Integer(Global.packed / 2, Down) % 16',
        'The workshop reads it as Round To Integer(Global.packed / 32, Down)'])
    checks.equal('a variable alone in its shared variable: it saves none yet, and costs nothing', [player['name'], player['rows']], [
        'Event Player.packed · 3 of 24 bits used: nothing else is packed beside it yet, so packing saves no variable',
        [['tier', '0 to 2', '0 to 7', 'none', 'none', 'none']]])


def wording(editor):
    editor.outline('Use')
    checks.equal('rows keep the packed variable\'s name', editor.rows(), [
        'Set Global Variable(level, 5)',
        'Modify Global Variable(level, Add, 1)',
        'Set Global Variable(doorOpen, True)',
        'Set Global Variable(round, Global.level)'])
    hovers = titles(editor)
    checks.contains('= says it adds the change in its place, and its cost', hovers, [
        'Set Global Variable(level, 5)',
        'level is packed (bits 1 to 4 of the global variable packed): = adds the change to packed in its place, in one Modify that leaves the '
        'variables beside it as they are: 13 elements more than a variable of its own'])
    checks.contains('+= of a number written out costs nothing more', hovers, [
        'Modify Global Variable(level, Add, 1)',
        'level is packed (bits 1 to 4 of the global variable packed): += adds the value in its place, one number written out: no more elements '
        'than a variable of its own'])
    checks.contains('a read says what the workshop runs', hovers, [
        'Global.level',
        'level is packed: bits 1 to 4 of the global variable packed. The workshop reads it as Round To Integer(Global.packed / 2, Down) % 16: '
        '8 elements more than a variable of its own'])
    editor.outline('Each')
    checks.equal('a player variable\'s rows', editor.rows(), [
        'Set Player Variable(Event Player, tier, 2)',
        'Modify Player Variable(Event Player, tier, Add, 1)'])
    hovers = titles(editor)
    checks.contains('alone, = sets the shared variable', hovers, [
        'Set Player Variable(Event Player, tier, 2)',
        'tier is packed (bits 0 to 2 of the player variable packed): nothing else is packed beside it, so = sets packed, no more elements '
        'than a variable of its own'])
    checks.contains('++ adds 1 in its place', hovers, [
        'Modify Player Variable(Event Player, tier, Add, 1)',
        'tier is packed (bits 0 to 2 of the player variable packed): += adds the value in its place, one number written out: no more elements '
        'than a variable of its own'])


def pack_a_number(editor):
    before = editor.text()
    open_tags(editor, 'gold')
    checks.check('a number can be packed', has_field(editor, 'packed') and not checked(editor, 'packed'), editor.field('packed'))
    checks.check('its range waits for the box', editor.field('low')['hidden'] and editor.field('high')['hidden'])
    check_box(editor, 'packed', True)
    checks.equal('the range starts as 0 to 15', [editor.field('low')['value'], editor.field('high')['value']], ['0', '15'])
    editor.set_field('high', '-1')
    editor.dialog_ok()
    checks.equal('the highest must be above the lowest', editor.dialog_problem(), 'The highest value it holds must be above the lowest.')
    editor.set_field('high', '9.5')
    editor.dialog_ok()
    checks.check('whole numbers only', 'A packed number holds whole numbers' in (editor.dialog_problem() or ''), editor.dialog_problem())
    editor.set_field('high', '20000000')
    editor.dialog_ok()
    checks.check('24 bits at most', '16,777,215 (24 bits)' in (editor.dialog_problem() or ''), editor.dialog_problem())
    editor.set_field('high', '1000')
    save(editor)
    checks.check('the tag goes before the variable', '@Packed(0, 1000) playervar Number gold;\n' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    checks.check('it says what it did, and where the cost is shown',
                 'gold is packed into bits of a shared variable. The PACKED card below shows its bits and what each use costs.' in (editor.toast() or ''),
                 editor.toast())
    editor.outline('Global and player variables')
    time.sleep(0.2)
    player = packed_card(editor)['shared'][1]
    checks.equal('it joins tier in the shared player variable', [player['name'], [row[:3] for row in player['rows']]], [
        'Event Player.packed · 13 of 24 bits used',
        [['tier', '0 to 2', '0 to 7'], ['gold', '3 to 12', '0 to 1000']]])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def starting_value(editor):
    before = editor.text()
    open_tags(editor, 'lives')
    check_box(editor, 'packed', True)
    editor.dialog_ok()
    checks.equal('its starting value must fit', editor.dialog_problem(), 'It starts as 20, which a packed number from 0 to 15 can’t hold.')
    editor.set_field('high', '31')
    save(editor)
    checks.check('packed from 0 to 31', '@Packed(0, 31) globalvar Number lives = 20;' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def change_and_unpack(editor):
    before = editor.text()
    open_tags(editor, 'level')
    checks.equal('the range as written', [editor.field('low')['value'], editor.field('high')['value']], ['0', '15'])
    check_box(editor, 'setting', True)
    editor.set_field('category', 'Arena')
    editor.set_field('max', '100')
    editor.dialog_ok()
    checks.equal('a lobby setting must stay in its range', editor.dialog_problem(),
                 'The lobby setting goes from 0 to 100: keep it within what the packed variable holds, 0 to 15.')
    editor.set_field('max', '7.5')
    editor.dialog_ok()
    checks.check('and be whole numbers', 'without a point' in (editor.dialog_problem() or ''), editor.dialog_problem())
    editor.set_field('max', '31')
    editor.set_field('high', '31')
    save(editor)
    checks.check('the range changes in place, the setting is added',
                 '@Packed(0, 31) @Setting("Arena", "Level", min: 0, max: 31) globalvar Number level = 3;' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    open_tags(editor, 'doorOpen')
    checks.check('a packed Boolean is checked, with no range', checked(editor, 'packed') and not has_field(editor, 'low'))
    check_box(editor, 'packed', False)
    save(editor)
    checks.check('unpacked, its line is the variable alone', '\nglobalvar Boolean doorOpen;\n' in editor.text() and '@Packed globalvar Boolean' not in editor.text(), editor.text())
    checks.check('it says so', 'doorOpen has no tags now' in (editor.toast() or ''), editor.toast())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def what_can_be_packed(editor):
    open_tags(editor, 'weapon')
    checks.check('one of the project\'s enums can be packed, with no range', checked(editor, 'packed') and not has_field(editor, 'low'))
    editor.dialog_cancel()
    open_tags(editor, 'spot')
    checks.check('a Vector can\'t be packed', not has_field(editor, 'packed'))
    editor.dialog_cancel()


def main():
    folder = write_project('packed-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            for label, group in [('variables page', variables_page), ('wording', wording), ('pack a number', pack_a_number),
                                 ('starting value', starting_value), ('change and unpack', change_and_unpack), ('what can be packed', what_can_be_packed)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'packed-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
