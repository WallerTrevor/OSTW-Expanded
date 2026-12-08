"""The editor and events: "event ZombieKilled(...);", its listeners ("on ZombieKilled { }") and firing it. Checks
the outline, the event and listener pages, the "Fire …" wording and help, the picker's Events group, and adding,
renaming, changing and deleting events and listeners. Run: python3 test_events.py (it starts the test server itself,
on a copy of its project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """import "rewards.ostw";

globalvar Number total;
globalvar Number[] order;

# A zombie died: its killer gets points.
event ZombieKilled(Player killer, Number points = 10);
event RoundStarted(Number round) "Round Started";
event Quiet();

rule: "Kill" Event.OnFinalBlow
{
    ZombieKilled(EventPlayer(), 50);
    ZombieKilled(EventPlayer());
    RoundStarted(2);
    Quiet();
}

rule: "Game"
{
    total = 0;
}

on ZombieKilled
{
    total += points;
    order.ModAppend(1);
}

on RoundStarted
{
    total = round;
    if (round > 5)
    {
        return;
    }
    Wait(1);
}
"""

REWARDS = """# Rewards for kills.
on ZombieKilled
{
    order.ModAppend(2);
    SmallMessage(killer, "Kill!");
}
"""

checks = Checks('events')


def outline_items(editor):
    """[(title, tag, sub)] of the outline's Events section."""
    return editor.js("""const out = []; let inEvents = false;
        for (const element of document.querySelectorAll('#outline > *')) {
          if (element.matches('h2')) { inEvents = element.firstChild.textContent === 'Events'; continue; }
          if (inEvents && element.matches('.outline-item'))
            out.push([element.querySelector('.title > span').textContent, element.querySelector('.kind-tag')?.textContent ?? null, element.querySelector('.sub')?.textContent ?? null]);
        }
        return out;""")


def heading(editor):
    return editor.js("return document.querySelector('#main h1')?.textContent ?? null")


def card_rows(editor, head):
    """The text of each row of the card whose head starts with `head`."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? [...card.querySelectorAll('li.row')].map(li => li.textContent) : null;""", head)


def notes(editor):
    return editor.js("return [...document.querySelectorAll('#main .muted')].map(e => e.textContent).join(' | ')")


def open_file(editor, name):
    editor.js("""const select = document.getElementById('file-select');
        select.value = [...select.options].find(option => option.textContent.endsWith(arguments[0])).value;
        select.dispatchEvent(new Event('change'));""", name)
    editor.wait(f"return window.ostwEditor.current.endsWith('{name}')", message='the file to open')
    editor.settle()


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
    checks.equal('the outline lists events and listeners', outline_items(editor), [
        ['ZombieKilled', 'EVENT', '(Player killer, Number points) · 2 listeners'],
        ['RoundStarted', 'EVENT', '(Number round) · 1 listener'],
        ['Quiet', 'EVENT', '() · 0 listeners'],
        ['On ZombieKilled', 'LISTENER', '2 actions'],
        ['On RoundStarted', 'LISTENER', '5 actions'],
    ])
    editor.outline('Kill')
    checks.equal('firing reads as Fire', editor.rows(), [
        'Fire ZombieKilled(Event Player, 50)',
        'Fire ZombieKilled(Event Player, 10)',
        'Fire RoundStarted(2)',
        'Fire Quiet',
    ])
    checks.equal('a value left out shows its default, greyed', editor.js(
        "return [...document.querySelectorAll('#main section.actions li.row')][1].querySelector('.w-default')?.textContent"), '10')
    editor.click_row('Fire ZombieKilled(Event Player, 50)')
    shown = editor.help()
    checks.equal('help names it', shown['name'], 'Fire ZombieKilled')
    checks.check('help gives its comment and its listeners', 'A zombie died: its killer gets points.' in (shown['doc'] or '')
                 and 'Runs the 2 listeners of ZombieKilled, one after another, here.' in (shown['doc'] or ''), shown)
    checks.equal('help lists its values', shown['params'], ['killer: Player', 'points: Number, can be left out'])
    editor.click_row('Fire RoundStarted(2)')
    checks.check('help says it calls a subroutine', 'by calling the subroutine "Round Started"' in (editor.help()['doc'] or ''), editor.help())
    editor.click_row('Fire Quiet')
    checks.check('help says nothing listens', 'Quiet has no listeners yet, so firing it does nothing.' in (editor.help()['doc'] or ''), editor.help())


def event_page(editor):
    editor.outline('ZombieKilled')
    checks.equal('event page heading', heading(editor), 'Event: ZombieKilled')
    values = card_rows(editor, 'VALUES IT PASSES') or []
    checks.check('its values, in order', len(values) == 2 and values[0].startswith('1killer Player') and values[1].startswith('2points Number'), values)
    checks.check('a value with a default says so', len(values) == 2 and 'Can be left out when firing: then it is 10.' in values[1], values)
    listeners = card_rows(editor, 'LISTENERS') or []
    checks.equal('two listeners', len(listeners), 2)
    checks.check('this file first, then the imported file', len(listeners) == 2 and 'this file, line 24' in listeners[0] and 'rewards.ostw, line 2' in listeners[1], listeners)
    checks.equal('it runs where it is fired', editor.js("return document.querySelector('#main select[aria-label=Runs]').value"), 'inline')
    checks.check('an inline event says where its actions go', 'Each firing gets its own copy of the listeners\' actions.' in notes(editor), notes(editor))

    editor.click_button('Where it is fired')
    editor.wait("return document.querySelector('#help h2')?.textContent.startsWith('Where')", message='the uses')
    checks.equal('where it is fired: the two firings, not the listeners',
                 editor.js("return [document.querySelector('#help h2').textContent, ...[...document.querySelectorAll('#help .use .text')].map(e => e.textContent)]"),
                 ['Where ZombieKilled is fired (2)', 'ZombieKilled(EventPlayer(), 50);', 'ZombieKilled(EventPlayer());'])
    editor.click_button('Close', '#help')

    # The second listener, in the imported file, opens from the list.
    editor.js("[...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head').textContent.startsWith('LISTENERS')).querySelectorAll('li.row')[1].click()")
    editor.wait("return window.ostwEditor.current.endsWith('rewards.ostw')", message='the imported file to open')
    editor.settle()
    checks.equal('the imported listener opens', heading(editor), 'On ZombieKilled')
    checks.check('it runs second', 'Runs 2nd of its 2 listeners.' in notes(editor), notes(editor))
    checks.contains('its actions use the event\'s values', editor.rows(), 'Small Message(killer, Custom String("Kill!"))')
    checks.equal('the outline of the imported file', outline_items(editor), [['On ZombieKilled', 'LISTENER', '2 actions']])
    editor.click_button('Event ZombieKilled')
    editor.wait("return window.ostwEditor.current.endsWith('main.ostw')", message='the main file to open')
    editor.settle()
    checks.equal('back to the event', heading(editor), 'Event: ZombieKilled')

    editor.outline('RoundStarted')
    checks.check('a subroutine event says so', 'calls the subroutine "Round Started"' in notes(editor), notes(editor))
    checks.equal('its badge', editor.js("return document.querySelector('#main .badge')?.textContent"), 'subroutine "Round Started"')
    checks.equal('it runs in a subroutine', editor.js("return document.querySelector('#main select[aria-label=Runs]').value"), 'subroutine')


def how_it_runs(editor):
    before = editor.text()
    editor.outline('ZombieKilled')
    editor.js("const select = document.querySelector('#main select[aria-label=Runs]'); select.value = 'subroutine'; select.dispatchEvent(new Event('change'));")
    editor.wait_dialog()
    checks.equal('the subroutine is named after the event', editor.field('name')['value'], 'ZombieKilled')
    editor.set_field('name', 'Zombie "Killed"')
    editor.dialog_ok()
    checks.equal('no quotes in the name', editor.dialog_problem(), 'A subroutine name cannot have " or \\ in it.')
    editor.set_field('name', 'Zombie Killed')
    editor.dialog_ok()
    editor.settle()
    checks.check('the event gets a subroutine name', 'event ZombieKilled(Player killer, Number points = 10) "Zombie Killed";' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('the badge', editor.js("return document.querySelector('#main .badge')?.textContent"), 'subroutine "Zombie Killed"')
    code = editor.js("return window.ostwEditor.compile.code")
    checks.check('one subroutine rule, called from the rule', 'rule("Zombie Killed")' in code and code.count('Call Subroutine(ZombieKilled)') == 2, code[-1500:])
    editor.js("const select = document.querySelector('#main select[aria-label=Runs]'); select.value = 'inline'; select.dispatchEvent(new Event('change'));")
    editor.settle()
    checks.equal('and back to where it is fired', editor.text(), before)
    editor.outline('RoundStarted')
    editor.js("const select = document.querySelector('#main select[aria-label=Runs]'); select.value = 'inline'; select.dispatchEvent(new Event('change'));")
    editor.settle()
    checks.check('a subroutine event made inline', 'event RoundStarted(Number round);' in editor.text(), editor.text())
    editor.undo()
    editor.undo()
    editor.undo()
    checks.equal('undo takes the three back', editor.text(), before)

    # A ref value cannot be kept in a subroutine.
    editor.outline('Quiet')
    editor.click_button('Change')
    editor.wait_dialog()
    editor.set_field('params', 'ref Number amount')
    editor.dialog_ok()
    editor.settle()
    changed = editor.text()
    editor.js("const select = document.querySelector('#main select[aria-label=Runs]'); select.value = 'subroutine'; select.dispatchEvent(new Event('change'));")
    time.sleep(0.3)
    checks.check('a ref value keeps it out of a subroutine', 'cannot run in one while amount is ref' in (editor.toast() or ''), editor.toast())
    checks.equal('nothing changed', editor.text(), changed)
    checks.equal('the choice goes back', editor.js("return document.querySelector('#main select[aria-label=Runs]').value"), 'inline')
    editor.undo()
    checks.equal('undo', editor.text(), before)


def listener_page(editor):
    editor.outline('On ZombieKilled')
    checks.equal('listener heading', heading(editor), 'On ZombieKilled')
    checks.equal('its event is chosen', editor.js("return document.querySelector('#main select[aria-label=Event]').value"), 'ZombieKilled')
    checks.check('it runs first', 'Runs 1st of its 2 listeners.' in notes(editor), notes(editor))
    values = card_rows(editor, 'VALUES FROM THE EVENT') or []
    checks.check('it lists the event\'s values', len(values) == 2 and values[0].startswith('1killer') and values[1].startswith('2points'), values)
    rows = editor.rows()
    checks.check('the event\'s values read as the listener\'s own', len(rows) == 2 and 'points' in rows[0] and 'Global.points' not in rows[0], rows)
    checks.check('it says what Return does', 'Return ends this listener early; the next one still runs.' in notes(editor), notes(editor))

    editor.outline('On RoundStarted')
    checks.check('the only listener', 'Its only listener.' in notes(editor), notes(editor))
    checks.equal('If and End are rows', len(editor.rows()), 5)

    # Choosing another event moves the listener there.
    before = editor.text()
    editor.js("const select = document.querySelector('#main select[aria-label=Event]'); select.value = 'Quiet'; select.dispatchEvent(new Event('change'));")
    editor.settle()
    checks.check('the listener now listens to Quiet', 'on Quiet\n{\n    total = round;' in editor.text(), editor.text())
    checks.check('its use of round is now an error', any('round' in message for message in editor.errors()), editor.errors())
    editor.undo()
    checks.equal('undo moves it back', editor.text(), before)


def picker(editor):
    editor.outline('Kill')
    before = editor.text()
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.equal('the Events group', groups.get('Events'), ['Fire Quiet', 'Fire RoundStarted', 'Fire ZombieKilled'])
    checks.equal('events come first', list(groups)[:2], ['Control', 'Events'])
    editor.hover_entry('Fire ZombieKilled')
    doc = editor.picker_doc()
    checks.check('its doc', 'Runs its 2 listeners.' in doc and 'It passes killer (Player), points (Number).' in doc, doc)
    editor.pick('Fire ZombieKilled')
    checks.check('fires with the event player and leaves the default out', '    Quiet();\n    ZombieKilled(EventPlayer());\n}' in editor.text(), editor.text())
    checks.equal('its row', editor.rows()[-1], 'Fire ZombieKilled(Event Player, 10)')
    editor.undo()
    checks.equal('undo takes it back', editor.text(), before)

    # A global rule has no event player.
    editor.outline('Game')
    editor.open_picker('+ Add action')
    editor.pick('Fire ZombieKilled')
    checks.check('a global rule fires with null', 'ZombieKilled(null);' in editor.text(), editor.text())
    editor.undo()
    editor.open_picker('+ Add action')
    editor.pick('Fire RoundStarted')
    checks.check('a number starts as 0', 'RoundStarted(0);' in editor.text(), editor.text())
    editor.undo()
    checks.equal('back to the start', editor.text(), before)


def add_event_and_listener(editor):
    before = editor.text()
    editor.click_button('+ Add event', '#outline')
    editor.wait_dialog()
    editor.set_field('name', 'Quiet')
    editor.dialog_ok()
    checks.equal('a name in use is refused', editor.dialog_problem(), 'There is already an event called Quiet. Pick another name.')
    editor.set_field('name', 'Wait')
    editor.dialog_ok()
    checks.equal('a workshop name is refused', editor.dialog_problem(), 'The workshop already uses the name Wait. Pick another name.')
    editor.set_field('name', 'Scored')
    editor.set_field('params', 'amount')
    editor.dialog_ok()
    checks.check('values need a type', (editor.dialog_problem() or '').startswith('"amount" is not a parameter'), editor.dialog_problem())
    editor.set_field('params', 'Player scorer, Number amount')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')")
    editor.settle()
    checks.check('it goes after the last event', 'event Quiet();\n\nevent Scored(Player scorer, Number amount);\n\nrule: "Kill"' in editor.text(), editor.text())
    checks.equal('its page opens', heading(editor), 'Event: Scored')
    checks.equal('no listeners yet', editor.js("return [...document.querySelectorAll('#main .empty-note')].map(e => e.textContent)"),
                 ['None yet: firing it does nothing until it has a listener.'])

    editor.click_button('+ Add listener')
    editor.settle()
    checks.check('the listener goes after the last listener', editor.text().endswith('    Wait(1);\n}\n\non Scored\n{\n}\n'), editor.text()[-200:])
    checks.equal('its page opens', heading(editor), 'On Scored')
    editor.open_picker('+ Add action')
    editor.pick('Fire Quiet')
    checks.check('an action in the listener', 'on Scored\n{\n    Quiet();\n}' in editor.text(), editor.text()[-200:])
    checks.equal('its row', editor.rows(), ['Fire Quiet'])
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('the outline counts it', outline_items(editor)[3], ['Scored', 'EVENT', '(Player scorer, Number amount) · 1 listener'])

    # "+ Add listener" in the outline asks which event.
    editor.click_button('+ Add listener', '#outline')
    editor.wait_dialog()
    checks.equal('it offers the events', editor.js("return [...document.querySelector('dialog.ask-dialog [data-key=event]').options].map(o => o.value)"),
                 ['Quiet', 'RoundStarted', 'Scored', 'ZombieKilled'])
    editor.set_field('event', 'Quiet')
    editor.dialog_ok()
    editor.settle()
    checks.check('a listener of Quiet', editor.text().endswith('on Scored\n{\n    Quiet();\n}\n\non Quiet\n{\n}\n'), editor.text()[-200:])
    checks.equal('the Quiet event counts it', [item for item in outline_items(editor) if item[0] == 'Quiet'], [['Quiet', 'EVENT', '() · 1 listener']])
    for _ in range(4):
        editor.undo()
    checks.equal('undo takes all four back', editor.text(), before)


def rename_and_change(editor):
    before_main = editor.text()
    editor.outline('ZombieKilled')
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'ZombieDied')
    editor.settle()
    text = editor.text()
    checks.check('the event and its firings are renamed', 'event ZombieDied(' in text and text.count('ZombieDied(EventPlayer()') == 2 and 'on ZombieDied' in text, text)
    checks.equal('the outline follows', outline_items(editor)[0][0], 'ZombieDied')
    open_file(editor, 'rewards.ostw')
    checks.check('the listener in the other file too', editor.text().startswith('# Rewards for kills.\non ZombieDied\n'), editor.text())
    editor.undo()
    checks.check('undo takes back both files', editor.text() == REWARDS, editor.text())
    open_file(editor, 'main.ostw')
    checks.equal('the main file too', editor.text(), before_main)

    # A value's name.
    editor.outline('ZombieKilled')
    editor.js("""const row = [...document.querySelectorAll('#main li.row')].find(r => r.querySelector('.w-var')?.textContent === 'points');
        [...row.querySelectorAll('button')].find(b => b.textContent === 'Rename').click();""")
    time.sleep(0.2)
    type_inline(editor, 'score')
    editor.settle()
    checks.check('the value and its uses in listeners', 'Number score = 10' in editor.text() and 'total += score;' in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before_main)

    # The values themselves.
    editor.outline('Quiet')
    editor.click_button('Change')
    editor.wait_dialog()
    editor.set_field('params', 'Number level')
    editor.dialog_ok()
    editor.settle()
    checks.check('the values change', 'event Quiet(Number level);' in editor.text(), editor.text())
    checks.check('the firing without the value is now an error', len(editor.errors()) >= 1, editor.errors())
    editor.click_button('Change')
    editor.wait_dialog()
    checks.equal('the dialog starts with the values', editor.field('params')['value'], 'Number level')
    editor.set_field('params', '')
    editor.dialog_ok()
    editor.settle()
    checks.equal('and back to none', editor.text(), before_main)
    editor.undo()
    editor.undo()
    checks.equal('undo', editor.text(), before_main)


def delete(editor):
    before = editor.text()
    editor.outline('On RoundStarted')
    editor.click_button('Delete listener')
    message = confirm(editor)
    checks.check('it says what stops running', 'Its 5 actions will no longer run when RoundStarted is fired.' in message, message)
    checks.check('the listener is gone', 'on RoundStarted' not in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Quiet')
    editor.click_button('Delete event')
    message = confirm(editor)
    checks.check('it lists the firing', 'It is used in 1 place' in message and 'Quiet();' in message, message)
    checks.check('the event is gone', 'event Quiet();' not in editor.text() and 'Quiet();' in editor.text(), editor.text())
    checks.check('its firing is now an error', len(editor.errors()) >= 1, editor.errors())
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('ZombieKilled')
    editor.click_button('Delete event')
    message = confirm(editor, 'cancel')
    checks.check('it says the listeners stay', 'Its 2 listeners stay, and show as errors until deleted or moved to another event.' in message, message)
    checks.check('it does not count listeners as uses', 'It is used in 2 places' in message, message)
    checks.equal('cancel keeps it', editor.text(), before)


def main():
    folder = write_project('events-main', {'main.ostw': MAIN, 'rewards.ostw': REWARDS})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            if not editor.js("return window.ostwEditor.current").endswith('main.ostw'):
                open_file(editor, 'main.ostw')
            for label, group in [('outline and wording', outline_and_wording), ('event page', event_page), ('listener page', listener_page),
                                 ('how it runs', how_it_runs), ('picker', picker), ('add', add_event_and_listener), ('rename and change', rename_and_change), ('delete', delete)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'events-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
