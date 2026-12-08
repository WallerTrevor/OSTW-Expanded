"""The editor and sequences: "playervar sequence Burn(...) { ... }", actions that run over time once started, and
Burn.Start/Stop/IsRunning. Checks the outline, the sequence page, the "Start …" wording and help, the picker's
Sequences group, and adding, renaming, changing and deleting sequences. Run: python3 test_sequences.py (it starts the
test server itself, on a copy of its project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """globalvar Number total;
playervar Number health;

# Burns a player: damage every half second.
playervar sequence Burn(Number damage, Number ticks = 3)
{
    for (define tick = 0; tick < ticks; tick++)
    {
        health -= damage;
        Wait(0.5);
    }
}

sequence Countdown()
{
    total = 3;
    Wait(1);
    total = 2;
}

rule: "Hit" Event.OnDamageTaken
{
    Burn.Start(EventPlayer(), 5);
    Burn.Start(EventPlayer(), 2, 4);
    Burn.Stop(EventPlayer());
}

rule: "Round"
{
    Countdown.Start();
    Countdown.Stop();
}

rule: "Burning" Event.OngoingPlayer
if (Burn.IsRunning(EventPlayer()))
{
    SmallMessage(EventPlayer(), "Burning!");
}
"""

checks = Checks('sequences')


def outline_items(editor, section='Sequences'):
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
    return editor.js("return document.querySelector('#main .badge')?.textContent ?? null")


def card_rows(editor, head):
    """The text of each row of the card whose head starts with `head`."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? [...card.querySelectorAll('li.row')].map(li => li.textContent) : null;""", head)


def notes(editor):
    return editor.js("return [...document.querySelectorAll('#main .muted')].map(e => e.textContent).join(' | ')")


def runs_for(editor, value=None):
    """The "Runs for" choice of the open sequence; with a value, chooses it."""
    if value is not None:
        editor.js("const select = document.querySelector('#main select[aria-label=\"Runs for\"]'); select.value = arguments[0]; select.dispatchEvent(new Event('change'));", value)
        editor.settle()
    return editor.js("return document.querySelector('#main select[aria-label=\"Runs for\"]')?.value ?? null")


def type_inline(editor, value):
    """Types into the open inline box (a rename) and presses Enter."""
    editor.js("""const box = document.querySelector('#main input.rename'); box.value = arguments[0];
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""", value)
    time.sleep(0.3)


def confirm(editor, value='delete'):
    editor.wait("return document.querySelector('dialog.ask-dialog[open]')", message='a question')
    message = editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")
    editor.js("document.querySelector(`dialog.ask-dialog[open] button[value=\"${arguments[0]}\"]`).click()", value)
    time.sleep(0.3)
    editor.settle()
    return message


def outline_and_wording(editor):
    checks.equal('the mode compiles', editor.errors(), [])
    checks.equal('the outline lists the sequences', outline_items(editor), [
        ['Burn', 'SEQUENCE', '(Number damage, Number ticks) · each player'],
        ['Countdown', 'SEQUENCE', '() · the game'],
    ])
    editor.outline('Hit')
    checks.equal('starting and stopping read as Start and Stop', editor.rows(), [
        'Start Burn(Event Player, 5, 3)',
        'Start Burn(Event Player, 2, 4)',
        'Stop Burn(Event Player)',
    ])
    checks.equal('a value left out shows its default, greyed', editor.js(
        "return [...document.querySelectorAll('#main section.actions li.row')][0].querySelector('.w-default')?.textContent"), '3')
    editor.click_row('Start Burn(Event Player, 5, 3)')
    shown = editor.help()
    checks.equal('help names it', shown['name'], 'Start Burn')
    checks.check('help gives its comment and what Start does', 'Burns a player: damage every half second.' in (shown['doc'] or '')
                 and 'Starts Burn for the player: its actions run over time, from the top. If it is already running, it starts over.' in (shown['doc'] or ''), shown)
    checks.equal('help lists its values', shown['params'], ['player: Player, or an array of players', 'damage: Number', 'ticks: Number, can be left out'])
    editor.click_row('Stop Burn(Event Player)')
    checks.equal('help for Stop', [editor.help()['name'], editor.help()['params']], ['Stop Burn', ['player: Player, or an array of players']])

    editor.outline('Round')
    checks.equal('a sequence for the game takes no player', editor.rows(), ['Start Countdown', 'Stop Countdown'])
    editor.click_row('Start Countdown')
    checks.check('its help', 'Starts Countdown: its actions run over time' in (editor.help()['doc'] or ''), editor.help())

    editor.outline('Burning')
    checks.equal('checking it reads as Is Running', editor.condition_rows(), ['Burn Is Running(Event Player)  ==  True'])
    editor.click_row('Burn Is Running(Event Player)  ==  True', '#main section.conditions li.row')
    shown = editor.help()
    checks.equal('help for IsRunning', [shown['name'], shown['params']], ['Burn Is Running', ['player: Player']])
    checks.check('it says when it is true', 'True while Burn runs for the player' in (shown['doc'] or ''), shown)


def sequence_page(editor):
    editor.outline('Burn')
    checks.equal('heading', heading(editor), 'Sequence: Burn')
    checks.equal('badge', badge(editor), 'for each player')
    checks.equal('it runs for each player', runs_for(editor), 'player')
    checks.check('it says what that means', 'Each player has their own Burn' in notes(editor), notes(editor))
    values = card_rows(editor, 'VALUES IT TAKES') or []
    checks.check('its values, in order', len(values) == 2 and values[0].startswith('1damage Number') and values[1].startswith('2ticks Number'), values)
    checks.check('a value with a default says so', len(values) == 2 and 'Can be left out when starting it: then it is 3.' in values[1], values)
    rows = editor.rows()
    checks.equal('its actions: the loop, its two actions and End', len(rows), 4)
    checks.check('its values read as its own, not as variables', any('damage' in row for row in rows) and not any('Global.damage' in row for row in rows), rows)
    checks.check('the wait', any(row.startswith('Wait(0.5') for row in rows), rows)
    checks.check('it says how it runs', 'Starting it runs these actions from the top, on their own' in notes(editor), notes(editor))

    editor.click_button('Where it is used')
    editor.wait("return document.querySelector('#help h2')?.textContent.startsWith('Where')", message='the uses')
    checks.equal('where it is used: its three actions and the condition',
                 editor.js("return [document.querySelector('#help h2').textContent, ...[...document.querySelectorAll('#help .use .text')].map(e => e.textContent)]"),
                 ['Where Burn is used (4)', 'Burn.Start(EventPlayer(), 5);', 'Burn.Start(EventPlayer(), 2, 4);', 'Burn.Stop(EventPlayer());', 'if (Burn.IsRunning(EventPlayer()))'])
    editor.click_button('Close', '#help')

    editor.outline('Countdown')
    checks.equal('the game\'s sequence', [heading(editor), badge(editor), runs_for(editor)], ['Sequence: Countdown', 'for the game', 'game'])
    checks.check('it says Event Player is not for it', 'Its actions cannot use Event Player.' in notes(editor), notes(editor))
    checks.equal('no values', editor.js("return [...document.querySelectorAll('#main .empty-note')].map(e => e.textContent)"), ['None: starting it gives it no values.'])
    checks.equal('its actions', editor.rows(), ['Set Global Variable(total, 3)', 'Wait(1, Ignore Condition)', 'Set Global Variable(total, 2)'])


def scope(editor):
    before = editor.text()
    editor.outline('Countdown')
    runs_for(editor, 'player')
    checks.check('it becomes playervar', 'playervar sequence Countdown()' in editor.text(), editor.text())
    checks.check('its uses now need a player', any('player parameter is missing' in message for message in editor.errors()), editor.errors())
    checks.check('the toast says so', 'starting, stopping or checking it says which player first' in (editor.toast() or ''), editor.toast())
    checks.equal('the badge follows', badge(editor), 'for each player')
    runs_for(editor, 'game')
    checks.equal('and back', editor.text(), before)

    editor.outline('Burn')
    runs_for(editor, 'game')
    checks.check('playervar goes', '\nsequence Burn(Number damage' in editor.text(), editor.text())
    checks.check('its uses now give too many values', len(editor.errors()) >= 1, editor.errors())
    editor.undo()
    editor.undo()
    editor.undo()
    checks.equal('undo takes the three back', editor.text(), before)


def picker(editor):
    editor.outline('Hit')
    before = editor.text()
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.equal('the Sequences group', groups.get('Sequences'), ['Start Burn', 'Stop Burn', 'Start Countdown', 'Stop Countdown'])
    editor.hover_entry('Start Burn')
    doc = editor.picker_doc()
    checks.check('its doc', 'Runs its actions over time for the Event Player, from the top.' in doc and 'It takes damage (Number), ticks (Number).' in doc, doc)
    editor.pick('Start Burn')
    checks.check('starts it for the event player, leaving the default out', '    Burn.Stop(EventPlayer());\n    Burn.Start(EventPlayer(), 0);\n}' in editor.text(), editor.text())
    checks.equal('its row', editor.rows()[-1], 'Start Burn(Event Player, 0, 3)')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo takes it back', editor.text(), before)

    # A rule for the game has no event player: the player starts as null, and the row opens to choose one.
    editor.outline('Round')
    editor.open_picker('+ Add action')
    editor.hover_entry('Stop Burn')
    checks.check('the doc says to choose the player', 'Change null to the player it is for, or players.' in editor.picker_doc(), editor.picker_doc())
    editor.pick('Stop Burn')
    checks.check('stops it for null', 'Burn.Stop(null);' in editor.text(), editor.text())
    checks.check('the row opens for editing', editor.js("return !!document.querySelector('#main textarea.inline-edit')"), '')
    editor.js("document.querySelector('#main textarea.inline-edit').dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))")
    time.sleep(0.2)
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Burning')
    editor.open_picker('+ Add condition')
    checks.equal('conditions offer Is Running', editor.picker_groups().get('Sequences'), ['Burn is running', 'Countdown is running'])
    editor.pick('Countdown is running')
    checks.check('the condition', 'if (Countdown.IsRunning())' in editor.text(), editor.text())
    checks.equal('its row', editor.condition_rows()[-1], 'Countdown Is Running  ==  True')
    editor.undo()
    checks.equal('undo', editor.text(), before)


def add_sequence(editor):
    before = editor.text()
    editor.click_button('+ Add sequence', '#outline')
    editor.wait_dialog()
    checks.equal('it runs for each player unless chosen', editor.field('scope')['value'], 'player')
    for name, problem in [('Burn', 'There is already a sequence called Burn. Pick another name.'),
                          ('total', 'There is already a variable called total. Pick another name.'),
                          ('Wait', 'The workshop already uses the name Wait. Pick another name.')]:
        editor.set_field('name', name)
        editor.dialog_ok()
        checks.equal(f'the name {name} is refused', editor.dialog_problem(), problem)
    editor.set_field('name', 'Pulse')
    editor.set_field('params', 'ref Number times')
    editor.dialog_ok()
    checks.equal('ref values are refused', editor.dialog_problem(), 'A sequence keeps its values in variables, so they cannot be ref or in.')
    editor.set_field('params', 'Number times')
    editor.set_field('scope', 'game')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')")
    editor.settle()
    checks.check('it goes after the last sequence', '    total = 2;\n}\n\nsequence Pulse(Number times)\n{\n}\n\nrule: "Hit"' in editor.text(), editor.text())
    checks.equal('its page opens', [heading(editor), badge(editor)], ['Sequence: Pulse', 'for the game'])
    editor.open_picker('+ Add action')
    editor.pick('Start Countdown')
    checks.check('an action in it', 'sequence Pulse(Number times)\n{\n    Countdown.Start();\n}' in editor.text(), editor.text())
    checks.equal('its row', editor.rows(), ['Start Countdown'])
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('the outline lists it', outline_items(editor)[-1], ['Pulse', 'SEQUENCE', '(Number times) · the game'])
    editor.undo()
    editor.undo()
    checks.equal('undo takes both back', editor.text(), before)


def rename_and_change(editor):
    before = editor.text()
    editor.outline('Burn')
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Countdown')
    checks.equal('a name in use is refused', editor.toast(), 'There is already a sequence called Countdown. Pick another name.')
    checks.equal('nothing changed', editor.text(), before)
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Scorch')
    editor.settle()
    text = editor.text()
    checks.check('the sequence and all its uses are renamed', 'playervar sequence Scorch(' in text and text.count('Scorch.Start(') == 2
                 and 'Scorch.Stop(' in text and 'Scorch.IsRunning(' in text and 'Burn.' not in text and 'Burn(' not in text, text)
    checks.equal('the outline follows', outline_items(editor)[0][0], 'Scorch')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # A value's name.
    editor.outline('Burn')
    editor.js("""const row = [...document.querySelectorAll('#main li.row')].find(r => r.querySelector('.w-var')?.textContent === 'damage');
        [...row.querySelectorAll('button')].find(b => b.textContent === 'Rename').click();""")
    time.sleep(0.2)
    type_inline(editor, 'amount')
    editor.settle()
    checks.check('the value and its use are renamed', 'Burn(Number amount, Number ticks = 3)' in editor.text() and 'health -= amount;' in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # The values themselves.
    editor.outline('Countdown')
    editor.click_button('Change')
    editor.wait_dialog()
    editor.set_field('params', 'in Number from')
    editor.dialog_ok()
    checks.equal('in values are refused', editor.dialog_problem(), 'A sequence keeps its values in variables, so they cannot be ref or in.')
    editor.set_field('params', 'Number from')
    editor.dialog_ok()
    editor.settle()
    checks.check('the values change', 'sequence Countdown(Number from)' in editor.text(), editor.text())
    checks.check('starting it without the value is now an error', any('from parameter is missing' in message for message in editor.errors()), editor.errors())
    editor.click_button('Change')
    editor.wait_dialog()
    checks.equal('the dialog starts with the values', editor.field('params')['value'], 'Number from')
    editor.set_field('params', '')
    editor.dialog_ok()
    editor.settle()
    checks.equal('and back to none', editor.text(), before)
    editor.undo()
    editor.undo()
    checks.equal('undo', editor.text(), before)


def delete(editor):
    before = editor.text()
    editor.outline('Countdown')
    editor.click_button('Delete sequence')
    message = confirm(editor)
    checks.check('it lists its uses', 'It is used in 2 places' in message and 'Countdown.Start();' in message, message)
    checks.check('the sequence is gone', 'sequence Countdown' not in editor.text() and 'Countdown.Start();' in editor.text(), editor.text())
    checks.check('its uses are now errors', len(editor.errors()) >= 1, editor.errors())
    checks.equal('the outline drops it', [item[0] for item in outline_items(editor)], ['Burn'])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Burn')
    editor.click_button('Delete sequence')
    confirm(editor, 'cancel')
    checks.equal('cancel keeps it', editor.text(), before)


def main():
    folder = write_project('sequences-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            for label, group in [('outline and wording', outline_and_wording), ('sequence page', sequence_page), ('runs for', scope),
                                 ('picker', picker), ('add', add_sequence), ('rename and change', rename_and_change), ('delete', delete)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'sequences-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
