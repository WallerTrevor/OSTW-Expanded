"""The editor and shows (Parse/Shows.cs): "show ShieldRing for each player while (EventPlayer().shield > 0) { create
actions }". The outline's Shows section, a show's page (SHOWN FOR, WHILE, WHAT IT SHOWS, when what it makes is there),
the picker offering only create actions (a game show's positions as Vector(0, 0, 0)), the condition picker, and adding,
renaming, changing and deleting shows; then the compiler's problems on the rows they are about. Run:
python3 test_shows.py (it starts the test server itself, on a copy of its project in the scratch folder, and stops it at
the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """globalvar Number round;
playervar Number shield;

# A ring around each player while they have shields.
show ShieldRing for each player while (EventPlayer().shield > 0)
{
    CreateEffect(AllPlayers(), Effect.Ring, Color.SkyBlue, EventPlayer(), 2, EffectRev.VisibleToPositionAndRadius);
    CreateIcon(AllPlayers(), EventPlayer(), Icon.Halo, IconRev.VisibleToAndPosition);
}

show RoundText while (round > 0)
{
    CreateHudText(AllPlayers(), <"Round <0>", round>, null, null, Location.Top, 0, Color.White, Color.White, Color.White, HudTextRev.VisibleToAndString);
}

show Banner
{
    CreateInWorldText(AllPlayers(), "Welcome", Vector(0, 5, 0), 2);
}

namespace Shapes
{
    show Marker for each player
    {
        CreateIcon(AllPlayers(), EventPlayer(), Icon.Warning);
    }
}

rule: "Start"
{
    round = 1;
}
"""

# Mistakes, each with the start of the compiler's message, for the problems part.
MISTAKES = """globalvar Number round;

show Wrong
{
    CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
    SmallMessage(AllPlayers(), "Hi");
}

show Lonely
{
}

show GameOnly
{
    CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, EventPlayer(), 1);
}

show Acting while (CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1) != null)
{
    CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
}

show Joiners for each player
{
    CreateIcon(AllPlayers(), EventPlayer(), Icon.Warning, IconRev.Position);
}

show Wrong
{
    CreateEffect(AllPlayers(), Effect.Ring, Color.Red, Vector(0, 0, 0), 1);
}

class Holder
{
    show Inside { }
}
"""

ONLY_CREATES = 'A show holds create actions only'
EMPTY = 'Lonely shows nothing: add a create action, such as CreateEffect or CreateHudText'
EVENT_PLAYER = "A restricted value of type 'Event Player' cannot be called in this rule."
CONDITION = "A show's condition is checked as the game runs, so it can't run actions"
JOINERS = "Players who join after it is made won't see it"
TAKEN = 'There is already a show named Wrong'
PLACEMENT = 'Shows go at the top of a file, outside classes and structs'

CREATES = ['Create Beam Effect', 'Create Effect', 'Create HUD Text', 'Create Icon', 'Create In-World Text',
           'Create Progress Bar HUD Text', 'Create Progress Bar In-World Text', 'Create Projectile Effect']

checks = Checks('shows')


def outline_items(editor, section='Shows'):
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
    """The page's own badge: whom the show is for (not the one saying which namespace it is in)."""
    return editor.js("return document.querySelector('#main .rule-head .badge:not(.ns-badge)')?.textContent ?? null")


def ns_badge(editor):
    return editor.js("return document.querySelector('#main .rule-head .ns-badge')?.textContent ?? null")


def card(editor, head):
    """The text of the card whose head starts with `head`, or None."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? card.textContent : null;""", head)


def card_button(editor, head, label):
    """Clicks a button of the card whose head starts with `head`."""
    found = editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        const button = card && [...card.querySelectorAll('button')].find(b => b.textContent === arguments[1]);
        if (!button) return false; button.click(); return true;""", head, label)
    if not found:
        raise RuntimeError(f'no button {label} in the card {head}')
    time.sleep(0.2)


def card_buttons(editor, head):
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? [...card.querySelectorAll('button')].map(b => b.textContent) : null;""", head)


def notes(editor):
    return editor.js("return [...document.querySelectorAll('#main .muted')].map(e => e.textContent).join(' | ')")


def shown_for(editor, value=None):
    """The SHOWN FOR choice ('player' or 'game'), or chooses one."""
    if value is None:
        return editor.js("return document.querySelector('#main select[aria-label=\"Shown for\"]')?.value ?? null")
    editor.js("""const select = document.querySelector('#main select[aria-label="Shown for"]'); select.value = arguments[0];
        select.dispatchEvent(new Event('change'));""", value)
    time.sleep(0.3)


def type_inline(editor, value):
    """Types into the open rename box and presses Enter."""
    editor.js("""const box = document.querySelector('#main input.rename'); box.value = arguments[0];
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""", value)
    time.sleep(0.3)


def type_code(editor, value):
    """Types into the open code box (Edit) and presses Enter."""
    editor.js("""const box = document.querySelector('#main textarea.inline-edit'); box.value = arguments[0];
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""", value)
    time.sleep(0.3)


def page_problems(editor):
    """[(severity, message)] of the problems no row holds."""
    return editor.js("""return [...document.querySelectorAll('#main .page-problems .message')]
        .map(m => [m.classList.contains('warning') ? 'warning' : m.classList.contains('error') ? 'error' : m.className, m.textContent]);""")


def row_problems(editor, section='actions'):
    """[(row words, severity, message)] of the problems on the rows of a card (actions or conditions)."""
    return editor.js("""return [...document.querySelectorAll(`#main section.${arguments[0]} li.row .message`)]
        .map(m => [m.closest('li.row').querySelector('.words')?.textContent ?? null,
                   m.classList.contains('warning') ? 'warning' : m.classList.contains('error') ? 'error' : m.className, m.textContent]);""", section)


def confirm(editor, value='delete'):
    editor.wait("return document.querySelector('dialog.ask-dialog[open]')", message='a question')
    message = editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")
    editor.js("document.querySelector(`dialog.ask-dialog[open] button[value=\"${arguments[0]}\"]`).click()", value)
    time.sleep(0.3)
    editor.settle()
    return message


def wait_for(editor, test, piece, timeout=60):
    """Waits until the file has (or lacks) `piece`: a change applies after the compiler checks it."""
    editor.wait("const s = window.ostwEditor; return s.buffers.get(s.current).text.includes(arguments[0]) === arguments[1]", piece, test,
                timeout=timeout, message=('the change ' if test else 'the removal of ') + piece)
    editor.settle()


def answer_dialog(editor, fields):
    """Fills the open dialog's fields ({key: value}, in order) and confirms it; gives back its problem, if it stays open."""
    editor.wait_dialog()
    for key, value in fields.items():
        editor.set_field(key, value)
    editor.dialog_ok()
    return editor.dialog_problem()


def warnings(editor):
    """The compile's warning messages (errors() waits for the compile first)."""
    editor.errors()
    return editor.js("return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'warning').map(d => d.message)")


def outline_and_pages(editor):
    checks.equal('the mode compiles', editor.errors(), [])
    checks.equal('the outline lists the shows: whom for, and while what', outline_items(editor), [
        ['ShieldRing', 'SHOW', 'each player · while EventPlayer().shield > 0'],
        ['RoundText', 'SHOW', 'the game · while round > 0'],
        ['Banner', 'SHOW', 'the game · always'],
        ['Marker', 'SHOW', 'each player · always']])

    editor.outline('ShieldRing')
    checks.equal('the heading and whom it is for', [heading(editor), badge(editor), ns_badge(editor)], ['Show: ShieldRing', 'for each player', None])
    checks.equal("its '#' comment", editor.js("return document.querySelector('#main .help-doc')?.textContent ?? null"),
                 'A ring around each player while they have shields.')
    checks.equal('SHOWN FOR: each player', shown_for(editor), 'player')
    checks.check('which says what that means', 'Each player has their own, made when they join: Event Player is that player' in (card(editor, 'SHOWN FOR') or ''),
                 card(editor, 'SHOWN FOR'))
    checks.equal('WHILE: its condition, in workshop words', editor.condition_rows(), ['Event Player.shield  >  0'])
    checks.equal('which can be edited or taken away', card_buttons(editor, 'WHILE'), ['Edit', 'Remove'])
    checks.equal('WHAT IT SHOWS: its create actions', editor.rows(), [
        'Create Effect(All Players(All Teams), Ring, Sky Blue, Event Player, 2, Visible To Position and Radius)',
        'Create Icon(All Players(All Teams), Event Player, Halo, Visible To And Position, Color, True)'])
    checks.check('the card counts them', (card(editor, 'WHAT IT SHOWS') or '').startswith('WHAT IT SHOWS (2)'), card(editor, 'WHAT IT SHOWS'))
    checks.check('when they are there', 'Made for each player while the condition holds for them, players who join later too: destroyed when it stops holding or they leave, and made again when it holds again.'
                 in notes(editor), notes(editor))
    checks.check('that the compiler keeps and destroys them', 'The compiler keeps what each create action makes and destroys it itself' in notes(editor), notes(editor))
    checks.check('and its rule in the workshop', 'In the workshop: the rule Show: ShieldRing.' in notes(editor), notes(editor))

    editor.outline('RoundText')
    checks.equal('a show for the game', [heading(editor), badge(editor), shown_for(editor)], ['Show: RoundText', 'for the game', 'game'])
    checks.check('which cannot use Event Player', 'Neither the condition nor what it makes can use Event Player.' in (card(editor, 'SHOWN FOR') or ''), card(editor, 'SHOWN FOR'))
    checks.equal('its condition reads a global variable', editor.condition_rows(), ['Global.round  >  0'])
    checks.check('made again when the condition holds again', 'Made when the condition holds, destroyed when it stops holding, and made again when it holds again.' in notes(editor), notes(editor))

    editor.outline('Banner')
    checks.equal('no condition: always', [card(editor, 'WHILE'), card_buttons(editor, 'WHILE')], ['WHILEAlways: no condition.+ Add condition', ['+ Add condition']])
    checks.check('made once', 'Made once, when the game starts, and there for the whole game.' in notes(editor), notes(editor))

    editor.outline('Marker')
    checks.equal('in a namespace', [heading(editor), ns_badge(editor), badge(editor)], ['Show: Marker', 'in namespace Shapes', 'for each player'])
    checks.check('made when players join, destroyed when they leave', 'Made for each player when they join, players who join later too, and destroyed when they leave.' in notes(editor), notes(editor))


def condition(editor):
    before = editor.text()
    editor.outline('ShieldRing')
    card_button(editor, 'WHILE', 'Edit')
    type_code(editor, 'EventPlayer().shield > 5')
    wait_for(editor, True, 'show ShieldRing for each player while (EventPlayer().shield > 5)\n{')
    checks.equal('the row follows', editor.condition_rows(), ['Event Player.shield  >  5'])
    checks.equal('the outline follows', outline_items(editor)[0], ['ShieldRing', 'SHOW', 'each player · while EventPlayer().shield > 5'])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    card_button(editor, 'WHILE', 'Remove')
    wait_for(editor, True, 'show ShieldRing for each player\n{')
    checks.equal('no condition now', card(editor, 'WHILE'), 'WHILEAlways: no condition.+ Add condition')
    checks.equal('the outline follows', outline_items(editor)[0], ['ShieldRing', 'SHOW', 'each player · always'])
    checks.check('so does when it is there', 'Made for each player when they join' in notes(editor), notes(editor))
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('RoundText')
    card_button(editor, 'WHILE', 'Remove')
    wait_for(editor, True, 'show RoundText\n{')
    checks.equal('a game show without one', outline_items(editor)[1], ['RoundText', 'SHOW', 'the game · always'])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Banner')
    editor.open_picker('+ Add condition')
    checks.equal("the picker's title", editor.js("return document.getElementById('picker-title').textContent"), 'Show it while')
    groups = editor.picker_groups()
    checks.check('it offers values, not actions', 'Values' in groups and 'Control' not in groups and 'Is Game In Progress' in groups['Values'], list(groups))
    editor.pick('Is Game In Progress')
    wait_for(editor, True, 'show Banner while (IsGameInProgress())\n{')
    checks.equal('the condition, as the workshop words a condition', editor.condition_rows(), ['Is Game In Progress  ==  True'])
    checks.equal('the outline follows', outline_items(editor)[2], ['Banner', 'SHOW', 'the game · while IsGameInProgress()'])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # In a namespace, after "for each player".
    editor.outline('Marker')
    editor.open_picker('+ Add condition')
    editor.pick('Is Alive')
    wait_for(editor, True, 'show Marker for each player while (IsAlive())\n    {')
    checks.equal('the condition', editor.condition_rows(), ['Is Alive(Event Player)  ==  True'])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def for_whom(editor):
    before = editor.text()
    editor.outline('ShieldRing')
    shown_for(editor, 'game')
    wait_for(editor, True, 'show ShieldRing while (EventPlayer().shield > 0)\n{')
    checks.equal('for the game now', [badge(editor), shown_for(editor)], ['for the game', 'game'])
    checks.check('the toast says what breaks', (editor.toast() or '').startswith('ShieldRing is shown for the whole game now.'), editor.toast())
    errors = editor.errors()
    checks.check('its uses of Event Player are errors now', len(errors) >= 2 and all(message == EVENT_PLAYER for message in errors), errors)
    checks.check('on its condition and its actions', any(problem[2] == EVENT_PLAYER for problem in row_problems(editor, 'conditions'))
                 and any(problem[2] == EVENT_PLAYER for problem in row_problems(editor)), [row_problems(editor, 'conditions'), row_problems(editor)])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Banner')
    shown_for(editor, 'player')
    wait_for(editor, True, 'show Banner for each player\n{')
    checks.equal('for each player now', [badge(editor), shown_for(editor)], ['for each player', 'player'])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('RoundText')
    shown_for(editor, 'player')
    wait_for(editor, True, 'show RoundText for each player while (round > 0)\n{')
    checks.equal('before its condition', outline_items(editor)[1], ['RoundText', 'SHOW', 'each player · while round > 0'])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def picker(editor):
    before = editor.text()
    editor.outline('Banner')
    editor.open_picker('+ Add what it shows')
    checks.equal("the picker's title", editor.js("return document.getElementById('picker-title').textContent"), 'Add what it shows')
    checks.equal('create actions only', editor.picker_groups(), {'Create actions': CREATES})
    editor.picker_search('beam')
    checks.equal('searching them', editor.picker_groups(), {'Create actions': ['Create Beam Effect']})
    editor.picker_search('')
    editor.pick('Create Effect')
    checks.check('a game show has no Event Player: the position is a vector, and the color White', 'CreateInWorldText(AllPlayers(), "Welcome", Vector(0, 5, 0), 2);\n'
                 '    CreateEffect(AllPlayers(), Effect.Sphere, Color.White, Vector(0, 0, 0));\n}' in editor.text(), editor.text())
    checks.equal('its row', editor.rows()[1:], ['Create Effect(All Players(All Teams), Sphere, White, Vector(0, 0, 0), 0, Visible To Position and Radius)'])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Marker')
    editor.open_picker('+ Add what it shows')
    editor.pick('Create Effect')
    checks.check("each player's: the defaults, Event Player's position among them", '        CreateIcon(AllPlayers(), EventPlayer(), Icon.Warning);\n        CreateEffect();\n    }' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # After the chosen row.
    editor.outline('ShieldRing')
    editor.click_row('Create Effect(All Players(All Teams), Ring, Sky Blue, Event Player, 2, Visible To Position and Radius)')
    editor.open_picker('+ Add what it shows')
    editor.pick('Create HUD Text')
    rows = editor.rows()
    checks.check('the new one goes after the chosen row', len(rows) == 3 and rows[1].startswith('Create HUD Text(') and rows[2].startswith('Create Icon('), rows)
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def add(editor):
    before = editor.text()
    editor.click_button('+ Add show', '#outline')
    editor.wait_dialog()
    checks.equal('for each player unless changed', editor.field('for')['value'], 'player')
    for name, problem in [('', 'Give the show a name.'),
                          ('ShieldRing', 'There is already a show called ShieldRing. Pick another name.'),
                          ('2fast', 'Names use letters, digits and _, and do not start with a digit.'),
                          ('rule', '"rule" is a word OSTW uses itself. Pick another name.')]:
        editor.set_field('name', name)
        editor.dialog_ok()
        checks.equal(f'the name {name!r} is refused', editor.dialog_problem(), problem)
    problem = answer_dialog(editor, {'name': 'Glow', 'condition': 'IsAlive(EventPlayer()); Wait(1)'})
    checks.equal('more than a value is refused', problem, 'The condition is one value, such as IsAlive(EventPlayer()): no ; { or }.')
    editor.set_field('condition', 'IsAlive(EventPlayer())')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')")
    wait_for(editor, True, 'show Glow for each player while (IsAlive(EventPlayer()))\n')
    checks.check('it goes after the last show outside a namespace', '"Welcome", Vector(0, 5, 0), 2);\n}\n\nshow Glow for each player while (IsAlive(EventPlayer()))\n{\n}\n\nnamespace Shapes'
                 in editor.text(), editor.text())
    checks.equal('its page opens', [heading(editor), badge(editor), editor.condition_rows()], ['Show: Glow', 'for each player', ['Is Alive(Event Player)  ==  True']])
    checks.contains('it shows nothing yet: a warning', warnings(editor), 'Glow shows nothing: add a create action, such as CreateEffect or CreateHudText')
    checks.equal('on its page', page_problems(editor), [['warning', 'Glow shows nothing: add a create action, such as CreateEffect or CreateHudText']])
    checks.equal('and the empty card says so', editor.js("return document.querySelector('#main section.actions .empty-note')?.textContent ?? null"),
                 'Nothing yet: add an effect, an icon or a text.')
    checks.contains('the outline lists it', outline_items(editor), ['Glow', 'SHOW', 'each player · while IsAlive(EventPlayer())'])
    editor.open_picker('+ Add what it shows')
    editor.pick('Create Icon')
    checks.check('a create action in it', 'show Glow for each player while (IsAlive(EventPlayer()))\n{\n    CreateIcon();\n}' in editor.text(), editor.text())
    found = warnings(editor)
    checks.equal('no warning now', [found, page_problems(editor)], [[], []])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    editor.undo()
    checks.equal('undo takes both back', editor.text(), before)
    editor.errors()

    # For the game, always.
    editor.click_button('+ Add show', '#outline')
    problem = answer_dialog(editor, {'name': 'Halo', 'for': 'game'})
    checks.equal('no problem', problem, None)
    wait_for(editor, True, 'show Halo\n{\n}')
    checks.equal('its page', [heading(editor), badge(editor), card(editor, 'WHILE')], ['Show: Halo', 'for the game', 'WHILEAlways: no condition.+ Add condition'])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def rename(editor):
    before = editor.text()
    editor.outline('ShieldRing')
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'RoundText')
    checks.equal('a name in use is refused', editor.toast(), 'There is already a show called RoundText. Pick another name.')
    checks.equal('nothing changed', editor.text(), before)
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Barrier')
    wait_for(editor, True, 'show Barrier for each player while')
    checks.equal('its heading', heading(editor), 'Show: Barrier')
    checks.equal('the outline follows', outline_items(editor)[0][0], 'Barrier')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # In a namespace, a name is the namespace's: Marker can be a top-level show's name too.
    editor.outline('Banner')
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Marker')
    wait_for(editor, True, 'show Marker\n{')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def delete(editor):
    before = editor.text()
    editor.outline('ShieldRing')
    editor.click_button('Delete show')
    message = confirm(editor)
    checks.check('it says what deleting does', 'What it shows is then no longer made.' in message, message)
    checks.check("the show is gone, with its '#' comment", 'show ShieldRing' not in editor.text() and 'A ring around each player' not in editor.text()
                 and editor.text().startswith('globalvar Number round;\nplayervar Number shield;\n\nshow RoundText'), editor.text())
    checks.equal('the outline drops it', [item[0] for item in outline_items(editor)], ['RoundText', 'Banner', 'Marker'])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Banner')
    editor.click_button('Delete show')
    confirm(editor, 'cancel')
    checks.equal('cancel keeps it', editor.text(), before)


def problems(editor):
    errors = editor.errors()
    for start in [ONLY_CREATES, EVENT_PLAYER, CONDITION, TAKEN, PLACEMENT]:
        checks.check('the problem ' + start, any(message.startswith(start) for message in errors), errors)
    found = warnings(editor)
    for start in [EMPTY, JOINERS]:
        checks.check('the warning ' + start, any(message.startswith(start) for message in found), found)

    editor.outline('Wrong')
    found = row_problems(editor)
    checks.check('a show holds create actions only: on the action', len(found) == 1 and found[0][0].startswith('Small Message(')
                 and found[0][1] == 'error' and found[0][2].startswith(ONLY_CREATES), found)
    editor.outline('Lonely')
    checks.equal('an empty show: a warning on the page', page_problems(editor), [['warning', EMPTY]])
    editor.outline('GameOnly')
    found = row_problems(editor)
    checks.check('Event Player in a game show: on the action', len(found) == 1 and found[0][2] == EVENT_PLAYER, found)
    editor.outline('Acting')
    found = row_problems(editor, 'conditions')
    checks.check('a condition with actions: on the condition', len(found) == 1 and found[0][2] == CONDITION, found)
    editor.outline('Joiners')
    found = row_problems(editor)
    checks.check("seen by all, but Visible To isn't reevaluated: a warning on the action", len(found) == 1 and found[0][1] == 'warning'
                 and found[0][2].startswith(JOINERS), found)


def main():
    folder = write_project('shows-main', {'main.ostw': MAIN})
    mistakes = write_project('shows-mistakes', {'main.ostw': MISTAKES})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            for label, group in [('outline and pages', outline_and_pages), ('condition', condition), ('for whom', for_whom),
                                 ('picker', picker), ('add', add), ('rename', rename), ('delete', delete)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(mistakes / 'main.ostw'))
            checks.run('problems', lambda: problems(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'shows-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
