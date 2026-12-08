"""The editor and state machines: "playervar machine Brain { state Idle { ... } state Chase { ... } exit { ... } }",
states that run one at a time, and Brain.Start/GoTo/Stop/Current/IsRunning. Checks the outline, the machine and state
pages, the wording and help, the picker's Machines group and a state's own Go To and Stop, and adding, renaming,
moving and deleting machines, states and exit actions. Run: python3 test_machines.py (it starts the test server itself,
on a copy of its project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """globalvar Number round;
playervar Number speed;

# Decides what an enemy does.
playervar machine Brain
{
    # Waits for someone to come close.
    state Idle
    {
        speed = 0;
        Wait(1);
        GoTo(Chase);
    }

    state Chase
    {
        speed = 10;
        Wait(3);
        GoTo(Idle);
    }
    exit
    {
        speed = 5;
    }

    state Dead
    {
        Stop();
    }
}

machine Round
{
    state Warmup
    {
        round = 0;
        Wait(5);
        GoTo(Playing);
    }

    state Playing
    {
        round += 1;
    }
}

rule: "Spawned" Event.OngoingPlayer
{
    Brain.Start(EventPlayer());
    Brain.GoTo(EventPlayer(), Brain.Chase);
    Brain.Stop(EventPlayer());
}

rule: "Game"
{
    Round.Start();
    Round.GoTo(Round.Playing);
    Round.Stop();
}

rule: "Chasing" Event.OngoingPlayer
if (Brain.Current(EventPlayer()) == Brain.Chase)
if (Brain.IsRunning(EventPlayer()))
{
    SmallMessage(EventPlayer(), "Run!");
}
"""

checks = Checks('machines')


def outline_items(editor, section='Machines'):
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


def card_head(editor, head):
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? card.querySelector('.card-head').firstChild.textContent : null;""", head)


def card_rows(editor, head):
    """The text of each row of the card whose head starts with `head`."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? [...card.querySelectorAll('li.row')].map(li => li.textContent) : null;""", head)


def card_words(editor, head):
    """The wording of each action row of the card whose head starts with `head`."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? [...card.querySelectorAll('li.row .words')].map(e => e.textContent) : null;""", head)


def notes(editor):
    return editor.js("return [...document.querySelectorAll('#main .muted')].map(e => e.textContent).join(' | ')")


def runs_for(editor, value=None):
    """The "Runs for" choice of the open machine; with a value, chooses it."""
    if value is not None:
        editor.js("const select = document.querySelector('#main select[aria-label=\"Runs for\"]'); select.value = arguments[0]; select.dispatchEvent(new Event('change'));", value)
        editor.settle()
    return editor.js("return document.querySelector('#main select[aria-label=\"Runs for\"]')?.value ?? null")


def type_inline(editor, value):
    """Types into the open inline box (a rename) and presses Enter."""
    editor.js("""const box = document.querySelector('#main input.rename'); box.value = arguments[0];
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""", value)
    time.sleep(0.3)


def escape_inline(editor):
    editor.js("document.querySelector('#main input.rename').dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))")
    time.sleep(0.2)


def state_tool(editor, name, tool):
    """Clicks a tool (Open, Rename, ↑, ↓, Uses, Delete) of a state's row on its machine's page."""
    found = editor.js("""const row = [...document.querySelectorAll('#main li.row')].find(r => r.querySelector('.enum-name .w-enum')?.textContent === arguments[0]);
        const button = row && [...row.querySelectorAll('button')].find(b => b.textContent === arguments[1]);
        if (!button || button.disabled) return false; button.click(); return true;""", name, tool)
    if not found:
        raise RuntimeError(f'no {tool} for the state {name}')
    time.sleep(0.2)


def open_state(editor, machine, name):
    editor.outline(machine)
    state_tool(editor, name, 'Open')


def confirm(editor, value='delete'):
    editor.wait("return document.querySelector('dialog.ask-dialog[open]')", message='a question')
    message = editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")
    editor.js("document.querySelector(`dialog.ask-dialog[open] button[value=\"${arguments[0]}\"]`).click()", value)
    time.sleep(0.3)
    editor.settle()
    return message


def outline_and_wording(editor):
    checks.equal('the mode compiles', editor.errors(), [])
    checks.equal('the outline lists the machines', outline_items(editor), [
        ['Brain', 'MACHINE', 'Idle, Chase, Dead · each player'],
        ['Round', 'MACHINE', 'Warmup, Playing · the game'],
    ])
    editor.outline('Spawned')
    checks.equal('starting, moving and stopping read as Start, Go To and Stop', editor.rows(), [
        'Start Brain(Event Player)',
        'Brain Go To(Event Player, Brain.Chase)',
        'Stop Brain(Event Player)',
    ])
    checks.equal('a state reads as its machine\'s, like an enum\'s value', editor.js(
        "return [...document.querySelectorAll('#main section.actions li.row')][1].querySelector('.w-enum')?.textContent"), 'Brain.Chase')
    editor.click_row('Start Brain(Event Player)')
    shown = editor.help()
    checks.equal('help names it', shown['name'], 'Start Brain')
    checks.check('help gives its comment and what Start does', 'Decides what an enemy does.' in (shown['doc'] or '')
                 and 'Starts Brain for the player in Idle. If it is running, it starts over' in (shown['doc'] or ''), shown)
    checks.equal('help lists its player', shown['params'], ['player: Player, or an array of players'])
    editor.click_row('Brain Go To(Event Player, Brain.Chase)')
    shown = editor.help()
    checks.equal('help for Go To', [shown['name'], shown['params']],
                 ['Brain Go To', ['player: Player, or an array of players', "state: One of Brain's states: Idle, Chase, Dead"]])
    checks.check('it says what going to the same state does', 'Nothing changes if it is in that state already.' in (shown['doc'] or ''), shown)
    editor.click_row('Stop Brain(Event Player)')
    checks.equal('help for Stop', [editor.help()['name'], editor.help()['params']], ['Stop Brain', ['player: Player, or an array of players']])

    editor.outline('Game')
    checks.equal('a machine for the game takes no player', editor.rows(), ['Start Round', 'Round Go To(Round.Playing)', 'Stop Round'])
    editor.click_row('Round Go To(Round.Playing)')
    checks.equal('its help', editor.help()['params'], ["state: One of Round's states: Warmup, Playing"])

    editor.outline('Chasing')
    checks.equal('checking it reads as State and Is Running', editor.condition_rows(),
                 ['Brain State(Event Player)  ==  Brain.Chase', 'Brain Is Running(Event Player)  ==  True'])
    editor.click_row('Brain State(Event Player)  ==  Brain.Chase', '#main section.conditions li.row')
    shown = editor.help()
    checks.equal('help for Current', [shown['name'], shown['params']], ['Brain State', ['player: Player']])
    checks.check('it says how to compare it', 'Brain State(…) == Idle' in (shown['doc'] or ''), shown)
    editor.click_row('Brain Is Running(Event Player)  ==  True', '#main section.conditions li.row')
    checks.check('help for IsRunning', editor.help()['name'] == 'Brain Is Running' and 'True while Brain runs for the player' in (editor.help()['doc'] or ''), editor.help())


def machine_page(editor):
    editor.outline('Brain')
    checks.equal('heading', heading(editor), 'Machine: Brain')
    checks.equal('badge', badge(editor), 'for each player')
    checks.equal('it runs for each player', runs_for(editor), 'player')
    checks.check('it says what that means', 'Each player has their own Brain' in notes(editor), notes(editor))
    checks.check('its comment', 'Decides what an enemy does.' in editor.js("return document.querySelector('#main .help-doc')?.textContent ?? ''"), '')
    checks.equal('the states card', card_head(editor, 'STATES'), 'STATES (3)')
    states = card_rows(editor, 'STATES') or []
    checks.check('its states in order, the first marked', len(states) == 3 and states[0].startswith('1Waits for someone to come close.IdleStart begins here')
                 and states[1].startswith('2Chase') and states[2].startswith('3Dead'), states)
    checks.check('how many actions each has, and exit actions', len(states) == 3 and '3 actions · 1 exit action' in states[1] and '1 action' in states[2], states)
    checks.check('it says how a machine runs', 'It is in one state at a time. Start puts it in Idle' in notes(editor), notes(editor))

    editor.click_button('Where it is used')
    editor.wait("return document.querySelector('#help h2')?.textContent.startsWith('Where')", message='the uses')
    uses = editor.js("return [document.querySelector('#help h2').textContent, ...[...document.querySelectorAll('#help .use .text')].map(e => e.textContent)]")
    checks.check('where it is used: the rules', uses[0].startswith('Where Brain is used') and 'Brain.Start(EventPlayer());' in uses
                 and 'if (Brain.IsRunning(EventPlayer()))' in uses, uses)
    editor.click_button('Close', '#help')

    editor.outline('Round')
    checks.equal('the game\'s machine', [heading(editor), badge(editor), runs_for(editor)], ['Machine: Round', 'for the game', 'game'])
    checks.check('it says Event Player is not for it', 'Its states cannot use Event Player.' in notes(editor), notes(editor))


def state_page(editor):
    open_state(editor, 'Brain', 'Idle')
    checks.equal('a state\'s page', [heading(editor), badge(editor)], ['State: Brain.Idle', 'first: Start begins here'])
    checks.check('its comment', 'Waits for someone to come close.' in editor.js("return document.querySelector('#main .help-doc')?.textContent ?? ''"), '')
    checks.equal('its actions, its own Go To by the state\'s name', card_words(editor, 'ACTIONS'),
                 ['Set Player Variable(Event Player, speed, 0)', 'Wait(1, Ignore Condition)', 'Go To(Chase)'])
    editor.click_row('Go To(Chase)')
    shown = editor.help()
    checks.equal('help for its own Go To', [shown['name'], shown['params']], ['Go To', ["state: One of Brain's states: Idle, Chase, Dead"]])
    checks.check('it says the actions end there', "this state's actions end here" in (shown['doc'] or ''), shown)
    checks.equal('no exit actions yet', editor.js("return [...document.querySelectorAll('#main .empty-note')].map(e => e.textContent)"),
                 ['None: leaving Idle just ends its actions.'])
    checks.check('it says how a state runs', 'When Brain enters Idle, these actions run from the top' in notes(editor), notes(editor))

    editor.click_button('← Machine Brain')
    checks.equal('back to its machine', heading(editor), 'Machine: Brain')

    open_state(editor, 'Brain', 'Chase')
    checks.equal('the second state has no badge', [heading(editor), badge(editor)], ['State: Brain.Chase', None])
    checks.equal('its exit actions', [card_head(editor, 'EXIT ACTIONS'), card_words(editor, 'EXIT ACTIONS')],
                 ['EXIT ACTIONS (1)', ['Set Player Variable(Event Player, speed, 5)']])

    open_state(editor, 'Brain', 'Dead')
    checks.equal('its own Stop', card_words(editor, 'ACTIONS'), ['Stop Brain'])
    editor.click_row('Stop Brain')
    checks.equal('help for its own Stop', [editor.help()['name'], editor.help()['params']], ['Stop Brain', []])

    open_state(editor, 'Round', 'Warmup')
    checks.equal('a state of the game\'s machine', card_words(editor, 'ACTIONS'),
                 ['Set Global Variable(round, 0)', 'Wait(5, Ignore Condition)', 'Go To(Playing)'])

    open_state(editor, 'Brain', 'Chase')
    editor.click_button('Where it is used')
    editor.wait("return document.querySelector('#help h2')?.textContent.startsWith('Where')", message='the uses')
    uses = editor.js("return [document.querySelector('#help h2').textContent, ...[...document.querySelectorAll('#help .use .text')].map(e => e.textContent)]")
    checks.equal('where a state is used: inside the machine and out', uses,
                 ['Where Brain.Chase is used (3)', 'GoTo(Chase);', 'Brain.GoTo(EventPlayer(), Brain.Chase);', 'if (Brain.Current(EventPlayer()) == Brain.Chase)'])
    editor.click_button('Close', '#help')


def scope(editor):
    before = editor.text()
    editor.outline('Round')
    runs_for(editor, 'player')
    checks.check('it becomes playervar', 'playervar machine Round' in editor.text(), editor.text())
    checks.check('its uses now need a player', any('player parameter is missing' in message for message in editor.errors()), editor.errors())
    checks.check('the toast says so', 'starting, moving, stopping or checking it says which player first' in (editor.toast() or ''), editor.toast())
    checks.equal('the badge follows', badge(editor), 'for each player')
    runs_for(editor, 'game')
    checks.equal('and back', editor.text(), before)

    editor.outline('Brain')
    runs_for(editor, 'game')
    checks.check('playervar goes', '\nmachine Brain\n' in editor.text(), editor.text())
    checks.check('its uses now give too many values', len(editor.errors()) >= 1, editor.errors())
    editor.undo()
    editor.undo()
    editor.undo()
    checks.equal('undo takes the three back', editor.text(), before)


def picker(editor):
    before = editor.text()
    editor.outline('Spawned')
    editor.open_picker('+ Add action')
    checks.equal('the Machines group', editor.picker_groups().get('Machines'), [
        'Start Brain', 'Brain go to Idle', 'Brain go to Chase', 'Brain go to Dead', 'Stop Brain',
        'Start Round', 'Round go to Warmup', 'Round go to Playing', 'Stop Round'])
    editor.hover_entry('Brain go to Dead')
    doc = editor.picker_doc()
    checks.check('its doc', 'Moves Brain for the Event Player to Dead' in doc and 'If it isn\'t running, it starts in Dead.' in doc, doc)
    editor.pick('Brain go to Dead')
    checks.check('moves it for the event player', '    Brain.Stop(EventPlayer());\n    Brain.GoTo(EventPlayer(), Brain.Dead);\n}' in editor.text(), editor.text())
    checks.equal('its row', editor.rows()[-1], 'Brain Go To(Event Player, Brain.Dead)')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo takes it back', editor.text(), before)

    # A rule for the game has no event player: the player starts as null, and the row opens to choose one.
    editor.outline('Game')
    editor.open_picker('+ Add action')
    editor.hover_entry('Start Brain')
    checks.check('the doc says to choose the player', 'Change null to the player it is for, or players.' in editor.picker_doc(), editor.picker_doc())
    editor.pick('Start Brain')
    checks.check('starts it for null', 'Brain.Start(null);' in editor.text(), editor.text())
    checks.check('the row opens for editing', editor.js("return !!document.querySelector('#main textarea.inline-edit')"), '')
    editor.js("document.querySelector('#main textarea.inline-edit').dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))")
    time.sleep(0.2)
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Chasing')
    editor.open_picker('+ Add condition')
    checks.equal('conditions: running, and in each state', editor.picker_groups().get('Machines'), [
        'Brain is running', 'Brain is in Idle', 'Brain is in Chase', 'Brain is in Dead',
        'Round is running', 'Round is in Warmup', 'Round is in Playing'])
    editor.pick('Round is in Playing')
    checks.check('the condition', 'if (Round.Current() == Round.Playing)' in editor.text(), editor.text())
    checks.equal('its row', editor.condition_rows()[-1], 'Round State  ==  Round.Playing')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # In a state: its own machine's Go To and Stop come first, and the machine is not offered again from outside.
    open_state(editor, 'Brain', 'Idle')
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.equal('this machine\'s group', groups.get('Brain (this machine)'), ['Go to Idle', 'Go to Chase', 'Go to Dead', 'Stop Brain'])
    checks.equal('it comes first, after If, While and the like', list(groups)[:2], ['Control', 'Brain (this machine)'])
    checks.equal('other machines only', groups.get('Machines'), ['Start Round', 'Round go to Warmup', 'Round go to Playing', 'Stop Round'])
    editor.pick('Go to Dead')
    checks.check('its own Go To', '        GoTo(Chase);\n        GoTo(Dead);\n    }' in editor.text(), editor.text())
    checks.equal('its row', card_words(editor, 'ACTIONS')[-1], 'Go To(Dead)')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # Exit actions cannot change the state, so they are not offered there.
    open_state(editor, 'Brain', 'Chase')
    editor.open_picker('+ Add exit action')
    checks.check('no Go To in exit actions', 'Brain (this machine)' not in editor.picker_groups(), editor.picker_groups())
    editor.close_picker()


def add_machine(editor):
    before = editor.text()
    editor.click_button('+ Add machine', '#outline')
    editor.wait_dialog()
    checks.equal('it runs for each player unless chosen', editor.field('scope')['value'], 'player')
    editor.set_field('states', 'Closed')
    for name, problem in [('Brain', 'There is already a machine called Brain. Pick another name.'),
                          ('round', 'There is already a variable called round. Pick another name.'),
                          ('Wait', 'The workshop already uses the name Wait. Pick another name.'),
                          ('Team', 'There is already a type called Team. Pick another name.')]:
        editor.set_field('name', name)
        editor.dialog_ok()
        checks.equal(f'the name {name} is refused', editor.dialog_problem(), problem)
    editor.set_field('name', 'Door')
    for states, problem in [('', 'Give it at least one state, such as Idle.'),
                            ('Closed, Closed', 'Door already has a state called Closed.'),
                            ('Closed, Start', "A state cannot be called Start: Door.Start is one of the machine's own."),
                            ('Closed, 2Open', 'Names use letters, digits and _, and do not start with a digit.')]:
        editor.set_field('states', states)
        editor.dialog_ok()
        checks.equal(f'the states "{states}" are refused', editor.dialog_problem(), problem)
    editor.set_field('states', 'Closed, Open')
    editor.set_field('scope', 'game')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')")
    editor.settle()
    checks.check('it goes after the last machine', '        round += 1;\n    }\n}\n\nmachine Door\n{\n    state Closed\n    {\n    }\n\n    state Open\n    {\n    }\n}\n\nrule: "Spawned"' in editor.text(), editor.text())
    checks.equal('its page opens', [heading(editor), badge(editor)], ['Machine: Door', 'for the game'])
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('the outline lists it', outline_items(editor)[-1], ['Door', 'MACHINE', 'Closed, Open · the game'])

    state_tool(editor, 'Open', 'Open')
    editor.open_picker('+ Add action')
    editor.pick('Go to Closed')
    checks.check('an action in a state', '    state Open\n    {\n        GoTo(Closed);\n    }' in editor.text(), editor.text())
    checks.equal('it compiles too', editor.errors(), [])
    editor.undo()
    editor.undo()
    checks.equal('undo takes both back', editor.text(), before)


def states(editor):
    before = editor.text()
    editor.outline('Round')
    editor.click_button('+ Add state')
    type_inline(editor, 'Warmup')
    checks.equal('a state name in use is refused', editor.toast(), 'Round already has a state called Warmup.')
    type_inline(editor, 'GoTo')
    checks.equal('a member\'s name is refused', editor.toast(), "A state cannot be called GoTo: Round.GoTo is one of the machine's own.")
    type_inline(editor, 'Over')
    editor.settle()
    checks.check('the state goes last', '        round += 1;\n    }\n\n    state Over\n    {\n    }\n}' in editor.text(), editor.text())
    checks.check('the box stays open for the next', editor.js("return !!document.querySelector('#main input.rename')"), '')
    escape_inline(editor)
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # Renaming a state renames it everywhere: its machine's GoTo(Playing) and the rules' Round.Playing.
    editor.outline('Round')
    state_tool(editor, 'Playing', 'Rename')
    type_inline(editor, 'Live')
    editor.settle()
    text = editor.text()
    checks.check('the state and its uses are renamed', 'state Live\n' in text and 'GoTo(Live);' in text and 'Round.GoTo(Round.Live);' in text and 'Playing' not in text, text)
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # Moving: the first state is where Start begins.
    editor.outline('Round')
    state_tool(editor, 'Playing', '↑')
    editor.settle()
    text = editor.text()
    checks.check('the states swap', text.index('state Playing') < text.index('state Warmup'), text)
    checks.equal('the toast says where Start begins', editor.toast(), 'Start now begins in Playing.')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # Exit actions: added after the state's block, then removed.
    open_state(editor, 'Round', 'Warmup')
    editor.click_button('+ Add exit actions')
    editor.settle()
    checks.check('an empty exit block after the state', '        GoTo(Playing);\n    }\n    exit\n    {\n    }\n\n    state Playing' in editor.text(), editor.text())
    checks.equal('its card', card_head(editor, 'EXIT ACTIONS'), 'EXIT ACTIONS (0)')
    checks.equal('it compiles', editor.errors(), [])
    editor.click_button('Remove')
    editor.settle()
    checks.equal('removing empty exit actions asks nothing', editor.text(), before)

    open_state(editor, 'Brain', 'Chase')
    editor.click_button('Remove')
    message = confirm(editor, 'remove')
    checks.check('it asks first when they have actions', 'Its exit action is deleted too.' in message, message)
    checks.check('the exit actions are gone', 'speed = 5;' not in editor.text() and '        GoTo(Idle);\n    }\n\n    state Dead' in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # Deleting states.
    editor.outline('Brain')
    state_tool(editor, 'Dead', 'Delete')
    message = confirm(editor)
    checks.check('nothing uses Dead', 'Nothing uses it.' in message, message)
    checks.check('the state is gone, and the blank line before it', 'state Dead' not in editor.text() and '        speed = 5;\n    }\n}' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    state_tool(editor, 'Chase', 'Delete')
    message = confirm(editor, 'cancel')
    checks.check('its uses are listed, without its own', 'It is used in 3 places' in message, message)
    checks.equal('cancel keeps it', editor.text(), before)

    editor.outline('Round')
    state_tool(editor, 'Warmup', 'Delete')
    message = confirm(editor)
    checks.check('deleting the first says where Start begins then', 'Start then begins in Playing.' in message, message)
    state_tool(editor, 'Playing', 'Delete')
    checks.equal('the last state cannot be deleted', editor.toast(), 'Round needs a state. Delete the machine instead.')
    editor.undo()
    checks.equal('undo', editor.text(), before)


def rename_machine(editor):
    before = editor.text()
    editor.outline('Brain')
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Round')
    checks.equal('a name in use is refused', editor.toast(), 'There is already a machine called Round. Pick another name.')
    checks.equal('nothing changed', editor.text(), before)
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Mind')
    editor.settle()
    text = editor.text()
    checks.check('the machine and all its uses are renamed', 'playervar machine Mind\n' in text and 'Mind.Start(EventPlayer());' in text
                 and 'Mind.GoTo(EventPlayer(), Mind.Chase);' in text and 'Mind.Current(EventPlayer()) == Mind.Chase' in text
                 and 'Mind.IsRunning(' in text and 'Brain' not in text, text)
    checks.equal('the outline follows', outline_items(editor)[0][0], 'Mind')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # From a state's page.
    open_state(editor, 'Brain', 'Idle')
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Waiting')
    editor.settle()
    checks.check('the state is renamed with its use', 'state Waiting\n' in editor.text() and 'GoTo(Waiting);' in editor.text(), editor.text())
    checks.equal('its page stays open', heading(editor), 'State: Brain.Waiting')
    editor.undo()
    checks.equal('undo', editor.text(), before)


def delete(editor):
    before = editor.text()
    editor.outline('Round')
    editor.click_button('Delete machine')
    message = confirm(editor)
    checks.check('it lists its uses', 'It is used in' in message and 'Round.Start();' in message, message)
    checks.check('the machine is gone', 'machine Round' not in editor.text() and 'Round.Start();' in editor.text(), editor.text())
    checks.check('its uses are now errors', len(editor.errors()) >= 1, editor.errors())
    checks.equal('the outline drops it', [item[0] for item in outline_items(editor)], ['Brain'])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Brain')
    editor.click_button('Delete machine')
    confirm(editor, 'cancel')
    checks.equal('cancel keeps it', editor.text(), before)


def main():
    folder = write_project('machines-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            for label, group in [('outline and wording', outline_and_wording), ('machine page', machine_page), ('state page', state_page),
                                 ('runs for', scope), ('picker', picker), ('add', add_machine), ('states', states),
                                 ('rename', rename_machine), ('delete', delete)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'machines-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
