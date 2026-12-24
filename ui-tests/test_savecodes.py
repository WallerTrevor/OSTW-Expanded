"""The editor and save codes (Parse/SaveCodes): "playervar savecode Progress { level(1, 50); beatBoss; quests[24]; }".
The outline's Save codes section, a save code's page (KEEPS, CODES, IN THE GAME), the wording of Code, Load, AskForCode
and IsAsking on rows and in the help panel, the picker's Save codes entries (actions and conditions, for each player and
for the game), adding, changing and taking out variables, adding, renaming and deleting save codes, and the compiler's
problems on the rows they are about. Run: python3 test_savecodes.py (it starts the test server itself, on a copy of its
project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """enum Weapon { Sword, Bow, Staff }
playervar Number level;
playervar Boolean beatBoss;
playervar Weapon weapon;
playervar Boolean[] quests;
playervar Number gold;
playervar Number[] upgrades;
globalvar Number worldTier;
globalvar Boolean bossDown;

# Each player's progress.
playervar savecode Progress
{
    level(1, 50);
    beatBoss;
    weapon;
    quests[24];
}

savecode World
{
    worldTier(0, 9);
}

namespace Shapes
{
    globalvar Number spins;

    savecode Spinner
    {
        spins(0, 99);
    }
}

rule: "Joined"
Event.OngoingPlayer
{
    Progress.AskForCode(EventPlayer());
}

rule: "Game over"
Event.OngoingPlayer
if (IsCommunicating(EventPlayer(), Communication.Hello))
{
    CreateHudText(EventPlayer(), Progress.Code(EventPlayer()), "Your save code", null, Location.Top);
}

rule: "Host"
{
    MinWait();
}
"""

# Mistakes, each with the start of the compiler's message, for the problems part.
MISTAKES = """playervar Number level;
playervar Number[] scores;
globalvar Number round;
playervar Vector spot;

playervar savecode Wrong
{
    level;
    round(0, 5);
    spot;
    scores(0, 9);
    missing;
}

playervar savecode Empty
{
}

playervar savecode Huge
{
    scores[40](0, 999);
}

savecode Wrong
{
    round(0, 5);
}

class Holder
{
    savecode Inside { }
}

rule: "Asking in a condition"
Event.OngoingPlayer
if (Huge.Code(EventPlayer()) == "")
{
    MinWait();
}
"""

NO_RANGE = "Give level's lowest and highest values, as in level(0, 100)"
GLOBAL_IN_PLAYER = "round is a globalvar, and Wrong keeps each player's variables"
VECTOR = 'spot holds a Vector: a save code keeps Booleans'
NO_LENGTH = 'scores is an array: give how many of its values the code keeps, as in scores[10]'
MISSING = 'There is no playervar named missing'
EMPTY = 'A save code keeps variables: list them in the order the code keeps them'
HUGE = "Huge's codes would be up to 102 characters"
TAKEN = "The definition 'Wrong' already exists in the current scope"
PLACEMENT = 'Save codes go at the top of a file, outside classes and structs'
IN_CONDITION = 'cannot be used in a condition because it generates actions'

checks = Checks('savecodes')


def outline_items(editor, section='Save codes'):
    """[(title, tag, sub)] of an outline section."""
    return editor.js("""const out = []; let inside = false;
        for (const element of document.querySelectorAll('#outline > *')) {
          if (element.matches('h2')) { inside = element.firstChild.textContent === arguments[0]; continue; }
          if (inside && element.matches('.outline-item'))
            out.push([element.querySelector('.title > span').textContent, element.querySelector('.kind-tag')?.textContent ?? null, element.querySelector('.sub')?.textContent ?? null]);
        }
        return out;""", section)


def heading(editor):
    return editor.js("return document.querySelector('#main h1')?.textContent ?? null")


def badge(editor):
    """The page's own badge: whose variables it keeps (not the one saying which namespace it is in)."""
    return editor.js("return document.querySelector('#main .rule-head .badge:not(.ns-badge)')?.textContent ?? null")


def ns_badge(editor):
    return editor.js("return document.querySelector('#main .rule-head .ns-badge')?.textContent ?? null")


def card(editor, head):
    """The text of the card whose head starts with `head`, or None."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? card.textContent : null;""", head)


def keeps(editor):
    """[(name, what it keeps, [messages])] of the KEEPS card's rows."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith('KEEPS'));
        return card ? [...card.querySelectorAll('li.row')].map(row => [row.querySelector('.enum-name').textContent, row.querySelector('.enum-value').textContent,
          [...row.querySelectorAll('.message')].map(m => (m.classList.contains('warning') ? 'warning: ' : 'error: ') + m.textContent)]) : null;""")


def row_button(editor, name, label):
    """Clicks a button of the KEEPS row whose variable is `name`."""
    found = editor.js("""const row = [...document.querySelectorAll('#main section.card li.row')].find(r => r.querySelector('.enum-name .w-var')?.textContent === arguments[0]);
        const button = row && [...row.querySelectorAll('button')].find(b => b.textContent === arguments[1]);
        if (!button) return false; button.click(); return true;""", name, label)
    if not found:
        raise RuntimeError(f'no button {label} on the row {name}')
    time.sleep(0.2)


def row_buttons(editor, name):
    return editor.js("""const row = [...document.querySelectorAll('#main section.card li.row')].find(r => r.querySelector('.enum-name .w-var')?.textContent === arguments[0]);
        return row ? [...row.querySelectorAll('button')].map(b => b.textContent) : null;""", name)


def notes(editor):
    return editor.js("return [...document.querySelectorAll('#main .muted')].map(e => e.textContent).join(' | ')")


def type_inline(editor, value):
    """Types into the open rename box and presses Enter."""
    editor.js("""const box = document.querySelector('#main input.rename'); box.value = arguments[0];
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""", value)
    time.sleep(0.3)


def page_problems(editor):
    """[(severity, message)] of the problems no row holds."""
    return editor.js("""return [...document.querySelectorAll('#main .page-problems .message')]
        .map(m => [m.classList.contains('warning') ? 'warning' : m.classList.contains('error') ? 'error' : m.className, m.textContent]);""")


def question(editor):
    editor.wait("return document.querySelector('dialog.ask-dialog[open]')", message='a question')
    return editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")


def answer(editor, value):
    """Clicks the open question's button with the value."""
    editor.js("document.querySelector(`dialog.ask-dialog[open] button[value=\"${arguments[0]}\"]`).click()", value)
    time.sleep(0.3)
    editor.settle()


def wait_for(editor, test, piece, timeout=60):
    """Waits until the file has (or lacks) `piece`: a change applies after the compiler checks it."""
    editor.wait("const s = window.ostwEditor; return s.buffers.get(s.current).text.includes(arguments[0]) === arguments[1]", piece, test,
                timeout=timeout, message=('the change ' if test else 'the removal of ') + piece)
    editor.settle()


def choices(editor, key):
    """The [value, label] choices of a dialog's drop-down."""
    return editor.js("""const select = document.querySelector(`dialog.ask-dialog [data-key="${arguments[0]}"]`);
        return [...select.options].map(option => [option.value, option.textContent]);""", key)


def shown(editor, *keys):
    """Which of the dialog's fields show."""
    return [key for key in keys if not editor.field(key)['hidden']]


def warnings(editor):
    """The compile's warning messages (errors() waits for the compile first)."""
    editor.errors()
    return editor.js("return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'warning').map(d => d.message)")


def open_rule(editor, name):
    editor.outline(name)
    editor.settle()


def outline_and_pages(editor):
    checks.equal('the mode compiles', editor.errors(), [])
    checks.equal('the outline lists the save codes: whose, how many variables, how long their codes get', outline_items(editor), [
        ['Progress', 'SAVE CODE', 'each player · 4 variables · up to 11 characters'],
        ['World', 'SAVE CODE', 'the game · 1 variable · up to 3 characters'],
        ['Spinner', 'SAVE CODE', 'the game · 1 variable · up to 4 characters']])

    editor.outline('Progress')
    checks.equal('the heading and whose it keeps', [heading(editor), badge(editor), ns_badge(editor)], ['Save code: Progress', 'each player', None])
    checks.equal("its '#' comment", editor.js("return document.querySelector('#main .help-doc')?.textContent ?? null"), "Each player's progress.")
    checks.equal('KEEPS: its variables in order, what of each, and about how many characters each takes', keeps(editor), [
        ['level', '1 to 50 · about 1.3 characters', []],
        ['beatBoss', 'true or false · about 0.2 characters', []],
        ['weapon', 'a Weapon · about 0.4 characters', []],
        ['quests[24]', '24 values, each true or false · about 5.6 characters', []]])
    checks.check('the card counts them', (card(editor, 'KEEPS') or '').startswith('KEEPS (4)'), card(editor, 'KEEPS'))
    checks.equal('a range or a count can be changed; a Boolean or an enum only taken out', [row_buttons(editor, 'level'), row_buttons(editor, 'beatBoss'),
                 row_buttons(editor, 'weapon'), row_buttons(editor, 'quests')],
                 [['Change', 'Uses', 'Take out'], ['Uses', 'Take out'], ['Uses', 'Take out'], ['Change', 'Uses', 'Take out']])
    checks.check('adding at the end keeps codes working; other changes do not', 'Add variables at the end: codes made before still load, with the new ones at their lowest.'
                 in notes(editor) and 'renaming the save code makes codes made before load wrong values, or not at all.' in notes(editor), notes(editor))
    codes = card(editor, 'CODES') or ''
    checks.check('CODES: from 2 characters to the most', codes.startswith('CODES2 to 11 characters'), codes)
    checks.check('the lowest and the highest values\' codes', 'With every value at its lowest the code is J2, and with every value at its highest FRXX-9PG3-5H4.' in codes, codes)
    checks.check('and the check', 'a code with a wrong character, or two side by side swapped, never loads.' in codes, codes)
    checks.check('not long: no warning', 'Long to type' not in codes, codes)
    game = card(editor, 'IN THE GAME') or ''
    checks.check('IN THE GAME: it shows codes', 'Shows codesA rule makes codes (Progress.Code(EventPlayer())).' in game, game)
    checks.check('and asks for them', 'Asks for codesA rule puts the keypad in front of a player (Progress.AskForCode).' in game, game)
    checks.check('what that costs', 'Its own two subroutines: ' in game and 'Shared by every save code: ' in game and 'The keypad, shared too: ' in game, game)

    editor.outline('World')
    checks.equal("the game's", [heading(editor), badge(editor)], ['Save code: World', 'the game'])
    checks.equal('its variable', keeps(editor), [['worldTier', '0 to 9 · about 0.8 characters', []]])
    game = card(editor, 'IN THE GAME') or ''
    checks.check('nothing shows its codes: how to', 'Shows no codes yet' in game and '"Show World code" shows the code to copy down.' in game, game)
    checks.check('nor asks for them', 'Asks for no codes yet' in game and '"Ask for World code" lets them type it on a keypad.' in game, game)
    checks.check('so it costs nothing', 'Nothing until the game makes, loads or asks for its codes.' in game, game)

    editor.outline('Spinner')
    checks.equal('in a namespace', [heading(editor), ns_badge(editor), badge(editor)], ['Save code: Spinner', 'in namespace Shapes', 'the game'])
    checks.equal('its variable, by its name alone', keeps(editor), [['spins', '0 to 99 · about 1.5 characters', []]])


def wording(editor):
    open_rule(editor, 'Joined')
    checks.equal('AskForCode reads as a workshop action', editor.rows(), ['Ask For Progress Code(Event Player)'])
    editor.click_row('Ask For Progress Code(Event Player)')
    found = editor.help()
    checks.equal('its help: its name', found['name'], 'Ask For Progress Code')
    checks.check('what it does', (found['doc'] or '').startswith("Each player's progress. Puts a keypad in front of the player: they aim at a key and press Interact."), found['doc'])
    checks.equal('and its value', found['params'], ['player: The player who types the code'])

    open_rule(editor, 'Game over')
    rows = editor.rows()
    checks.check('Code reads as a value', len(rows) == 1 and rows[0].startswith('Create HUD Text(Event Player, Progress Code(Event Player), Custom String("Your save code")'), rows)


def picker(editor):
    before = editor.text()
    open_rule(editor, 'Joined')
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.equal('the Save codes group: what to do with each', groups.get('Save codes'), [
        'Show Progress code', 'Ask for Progress code', 'Make Progress code', 'Load Progress code',
        'Show Shapes.Spinner code', 'Ask for Shapes.Spinner code', 'Make Shapes.Spinner code', 'Load Shapes.Spinner code',
        'Show World code', 'Ask for World code', 'Make World code', 'Load World code'])
    editor.hover_entry('Show Progress code')
    checks.check('its doc', editor.picker_doc().startswith("Show Progress code") or "Makes the Event Player's code and shows it in a HUD text to them" in editor.picker_doc(), editor.picker_doc())
    editor.pick('Show Progress code')
    checks.check('a HUD text of the code, to the Event Player, at the top', 'Progress.AskForCode(EventPlayer());\n    CreateHudText(EventPlayer(), Progress.Code(EventPlayer()), "Your save code: write it down for next time", null, Location.Top);\n}'
                 in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.open_picker('+ Add action')
    editor.pick('Ask for World code')
    checks.check("anyone can type the game's code: here the Event Player", 'Progress.AskForCode(EventPlayer());\n    World.AskForCode(EventPlayer());\n}' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()

    editor.open_picker('+ Add action')
    editor.pick('Make Shapes.Spinner code')
    checks.check("the game's code takes no player; a namespace's save code by its whole name", '    Shapes.Spinner.Code();\n}' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()

    editor.open_picker('+ Add action')
    editor.pick('Load Progress code')
    checks.check('Load: the player and a code to change', '    Progress.Load(EventPlayer(), "2222");\n}' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.open_picker('+ Add condition')
    groups = editor.picker_groups()
    checks.equal('conditions: whether a keypad is open', groups.get('Save codes'), ['Progress keypad is open', 'Shapes.Spinner keypad is open', 'World keypad is open'])
    editor.pick('Progress keypad is open')
    checks.check('the condition', 'rule: "Joined"\nEvent.OngoingPlayer\nif (Progress.IsAsking(EventPlayer()))\n{' in editor.text(), editor.text())
    checks.equal('it reads so', editor.condition_rows(), ['Progress Keypad Open(Event Player)  ==  True'])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # A rule for the game: no Event Player.
    open_rule(editor, 'Host')
    editor.open_picker('+ Add action')
    editor.pick('Ask for World code')
    checks.check("the game's code: the host types it", '    MinWait();\n    World.AskForCode(HostPlayer());\n}' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    editor.open_picker('+ Add action')
    editor.pick('Show World code')
    checks.check("the game's code to everyone", '    CreateHudText(AllPlayers(), World.Code(), "Your save code: write it down for next time", null, Location.Top);\n}' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    editor.open_picker('+ Add action')
    editor.pick('Ask for Progress code')
    checks.check("a player's code: null, to change", '    Progress.AskForCode(null);\n}' in editor.text(), editor.text())
    checks.check('the row opens for editing', editor.js("return !!document.querySelector('#main textarea.inline-edit')"))
    editor.js("document.querySelector('#main textarea.inline-edit')?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))")
    time.sleep(0.2)
    editor.undo()
    checks.equal('undo', editor.text(), before)


def add_variable(editor):
    before = editor.text()
    editor.outline('Progress')
    editor.click_button('+ Add variable')
    editor.wait_dialog()
    checks.equal('the playervars it can keep and does not yet', choices(editor, 'variable'), [['gold', 'gold (Number)'], ['upgrades', 'upgrades (Number[])']])
    checks.equal('a Number asks for its range', shown(editor, 'count', 'min', 'max'), ['min', 'max'])
    editor.set_field('min', '5')
    editor.set_field('max', '2')
    editor.dialog_ok()
    checks.equal('a range the wrong way round is refused', editor.dialog_problem(), 'The highest value must be above the lowest.')
    editor.set_field('max', '1.5')
    editor.dialog_ok()
    checks.equal('as is a fraction', editor.dialog_problem(), 'The lowest and highest values are whole numbers, such as 0 and 100.')
    editor.set_field('min', '0')
    editor.set_field('max', '999999')
    editor.dialog_ok()
    wait_for(editor, True, '    quests[24];\n    gold(0, 999999);\n}')
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('its row, last', keeps(editor)[-1], ['gold', '0 to 999,999 · about 4.6 characters', []])
    checks.check('the codes get longer', (card(editor, 'CODES') or '').startswith('CODES2 to 16 characters'), card(editor, 'CODES'))
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.click_button('+ Add variable')
    editor.wait_dialog()
    editor.set_field('variable', 'upgrades')
    checks.equal('an array of Numbers asks for its count and its range', shown(editor, 'count', 'min', 'max'), ['count', 'min', 'max'])
    editor.set_field('min', '0')
    editor.set_field('max', '5')
    editor.dialog_ok()
    checks.equal('a count is needed', editor.dialog_problem(), 'How many of its values the code keeps is a whole number from 1 to 1000.')
    editor.set_field('count', '10')
    editor.dialog_ok()
    wait_for(editor, True, '    quests[24];\n    upgrades[10](0, 5);\n}')
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('its row', keeps(editor)[-1], ['upgrades[10]', '10 values, each 0 to 5 · about 6 characters', []])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('World')
    editor.click_button('+ Add variable')
    editor.wait_dialog()
    checks.equal("the game's: its globalvars (not another namespace's)", choices(editor, 'variable'), [['bossDown', 'bossDown (Boolean)']])
    checks.equal('a Boolean asks for nothing more', shown(editor, 'count', 'min', 'max'), [])
    editor.dialog_ok()
    wait_for(editor, True, '    worldTier(0, 9);\n    bossDown;\n}')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def change_and_take_out(editor):
    before = editor.text()
    editor.outline('Progress')
    row_button(editor, 'level', 'Change')
    editor.wait_dialog()
    checks.equal('a Number: its range, as written', [shown(editor, 'count', 'min', 'max'), editor.field('min')['value'], editor.field('max')['value']], [['min', 'max'], '1', '50'])
    checks.check('it warns about codes made before', 'Codes made before this change can load wrong values, or not at all' in question(editor), question(editor))
    editor.set_field('max', '99')
    editor.dialog_ok()
    wait_for(editor, True, '    level(1, 99);\n')
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('its row', keeps(editor)[0], ['level', '1 to 99 · about 1.5 characters', []])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    row_button(editor, 'quests', 'Change')
    editor.wait_dialog()
    checks.equal('an array of Booleans: its count', [shown(editor, 'count', 'min', 'max'), editor.field('count')['value']], [['count'], '24'])
    editor.set_field('count', '30')
    editor.dialog_ok()
    wait_for(editor, True, '    quests[30];\n')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    row_button(editor, 'beatBoss', 'Take out')
    message = question(editor)
    checks.check('it asks first, and says the variable stays', 'The variable stays; codes stop keeping it.' in message, message)
    answer(editor, 'cancel')
    checks.equal('cancel keeps it', editor.text(), before)
    row_button(editor, 'beatBoss', 'Take out')
    question(editor)
    answer(editor, 'remove')
    wait_for(editor, False, '    beatBoss;\n')
    checks.check('the line goes', '    level(1, 50);\n    weapon;\n' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('the rows follow', [row[0] for row in keeps(editor)], ['level', 'weapon', 'quests[24]'])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def add_save_code(editor):
    before = editor.text()
    editor.click_button('+ Add save code', '#outline')
    editor.wait_dialog()
    checks.equal("each player's unless changed", editor.field('whose')['value'], 'player')
    checks.equal('every playervar it can keep', [value for value, _ in choices(editor, 'variable')], ['beatBoss', 'gold', 'level', 'quests', 'upgrades', 'weapon'])
    for name, problem in [('', 'Give the save code a name.'),
                          ('Progress', 'There is already a save code called Progress. Pick another name.'),
                          ('Weapon', 'There is already a type called Weapon. Pick another name.'),
                          ('gold', 'There is already a variable called gold. Pick another name.'),
                          ('2fast', 'Names use letters, digits and _, and do not start with a digit.')]:
        editor.set_field('name', name)
        editor.dialog_ok()
        checks.equal(f'the name {name!r} is refused', editor.dialog_problem(), problem)
    editor.set_field('name', 'Bank')
    editor.set_field('variable', 'gold')
    editor.set_field('min', '0')
    editor.set_field('max', '100000')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')")
    wait_for(editor, True, 'playervar savecode Bank\n{\n    gold(0, 100000);\n}')
    checks.check('it goes after the last save code outside a namespace', 'savecode World\n{\n    worldTier(0, 9);\n}\n\nplayervar savecode Bank\n{\n    gold(0, 100000);\n}\n\nnamespace Shapes'
                 in editor.text(), editor.text())
    checks.equal('its page opens', [heading(editor), badge(editor)], ['Save code: Bank', 'each player'])
    checks.equal('it compiles', editor.errors(), [])
    checks.contains('the outline lists it', outline_items(editor), ['Bank', 'SAVE CODE', 'each player · 1 variable · up to 6 characters'])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.click_button('+ Add save code', '#outline')
    editor.wait_dialog()
    editor.set_field('whose', 'game')
    checks.equal("the game's: its globalvars at the top level", choices(editor, 'variable'), [['bossDown', 'bossDown (Boolean)'], ['worldTier', 'worldTier (Number)']])
    checks.equal('a Boolean first: nothing more to ask', shown(editor, 'count', 'min', 'max'), [])
    editor.set_field('variable', 'worldTier')
    checks.equal('a Number: its range', shown(editor, 'count', 'min', 'max'), ['min', 'max'])
    editor.set_field('variable', 'bossDown')
    editor.set_field('name', 'Flags')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')")
    wait_for(editor, True, '\n\nsavecode Flags\n{\n    bossDown;\n}')
    checks.equal('its page', [heading(editor), badge(editor)], ['Save code: Flags', 'the game'])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def rename(editor):
    before = editor.text()
    editor.outline('Progress')
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'World')
    checks.equal('a name in use is refused', editor.toast(), 'There is already a save code called World. Pick another name.')
    checks.equal('nothing changed', editor.text(), before)
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Journey')
    message = question(editor)
    checks.check('it warns that codes made before stop loading', "Its name goes into its codes' check, so codes made before the rename don't load after it." in message, message)
    answer(editor, 'cancel')
    checks.equal('cancel keeps the name', editor.text(), before)
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Journey')
    question(editor)
    answer(editor, 'rename')
    wait_for(editor, True, 'playervar savecode Journey\n')
    checks.check('its uses follow', 'Journey.AskForCode(EventPlayer());' in editor.text() and 'Journey.Code(EventPlayer())' in editor.text() and 'Progress.' not in editor.text(), editor.text())
    checks.equal('its heading', heading(editor), 'Save code: Journey')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def delete(editor):
    before = editor.text()
    editor.outline('World')
    editor.click_button('Delete save code')
    message = question(editor)
    checks.check('nothing uses it; its variables stay', 'Nothing uses it.' in message and 'The variables it keeps stay.' in message, message)
    answer(editor, 'delete')
    checks.check('it is gone', 'savecode World' not in editor.text() and 'globalvar Number worldTier;' in editor.text(), editor.text())
    checks.equal('the outline drops it', [item[0] for item in outline_items(editor)], ['Progress', 'Spinner'])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Progress')
    editor.click_button('Delete save code')
    message = question(editor)
    checks.check('its uses are named', 'It is used in 2 places.' in message, message)
    answer(editor, 'cancel')
    checks.equal('cancel keeps it', editor.text(), before)


def problems(editor):
    errors = editor.errors()
    for start in [NO_RANGE, GLOBAL_IN_PLAYER, VECTOR, NO_LENGTH, MISSING, EMPTY, HUGE, TAKEN, PLACEMENT]:
        checks.check('the problem ' + start, any(message.startswith(start) for message in errors), errors)
    checks.check('the problem ' + IN_CONDITION, any(IN_CONDITION in message for message in errors), errors)

    editor.outline('Wrong')
    rows = keeps(editor)
    checks.equal('each entry: its row', [row[0] for row in rows], ['level', 'round', 'spot', 'scores', 'missing'])
    for row, start in zip(rows, [NO_RANGE, GLOBAL_IN_PLAYER, VECTOR, NO_LENGTH, MISSING]):
        checks.check(f'{row[0]}: its problem on its row', len(row[2]) == 1 and row[2][0].startswith('error: ' + start), row)
    checks.equal('no code: no CODES card', card(editor, 'CODES'), None)
    editor.outline('Empty')
    found = page_problems(editor)
    checks.check('an empty save code: on the page', len(found) == 1 and found[0][0] == 'error' and found[0][1].startswith(EMPTY), found)
    checks.equal('and the card says so', editor.js("return document.querySelector('#main section.card .empty-note')?.textContent ?? null"),
                 'Nothing yet: add the variables its codes keep.')
    editor.outline('Huge')
    found = page_problems(editor)
    checks.check('too long: on the page', len(found) == 1 and found[0][1].startswith(HUGE), found)


def main():
    folder = write_project('savecodes-main', {'main.ostw': MAIN})
    mistakes = write_project('savecodes-mistakes', {'main.ostw': MISTAKES})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            for label, group in [('outline and pages', outline_and_pages), ('wording', wording), ('picker', picker),
                                 ('add a variable', add_variable), ('change and take out', change_and_take_out),
                                 ('add a save code', add_save_code), ('rename', rename), ('delete', delete)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(mistakes / 'main.ostw'))
            checks.run('problems', lambda: problems(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'savecodes-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
