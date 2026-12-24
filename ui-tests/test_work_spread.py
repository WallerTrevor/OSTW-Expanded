"""The editor and work spread over ticks (Parse/WorkSpread.cs): a loop's pace ("foreach (...) 4 per tick", "1 every 0.5")
shown on its row and set, changed or taken away with its Pace button; and work queues ("workqueue Reward(Player player)
2 per tick { ... }", Reward.Add/Clear/Count): the outline, the wording and help of their uses, a work queue's page (PACE,
VALUES IT TAKES, ACTIONS), the picker's Work queues group, and adding, renaming, changing and deleting them. Run:
python3 test_work_spread.py (it starts the test server itself, on a copy of its project in the scratch folder, and stops
it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """globalvar Number[] values;
globalvar Number total;
globalvar Number count;
playervar Number bonus;

# Gives a player their reward, a few players a tick.
workqueue Reward(Player player, Number amount = 5) 2 per tick
{
    player.bonus += amount;
}

workqueue Tidy()
{
    total = 0;
}

namespace Shapes
{
    workqueue Splash(Number color) 1 every 0.5
    {
        total += color;
    }
}

rule: "Paced"
{
    foreach (Number value in values) 4 per tick
    {
        total += value;
    }
    while (count < 10) 1 every 0.5
    {
        count += 1;
    }
    for (count = 0; 8; 1)
    {
        total += count;
    }
    foreach (Player player in AllPlayers()) SmallMessage(player, "Hi");
}

rule: "Hand out" Event.OngoingPlayer
{
    Reward.Add(EventPlayer(), 10);
    Tidy.Add();
    Shapes.Splash.Add(3);
    if (Reward.Count > 4) Tidy.Clear();
}

rule: "Busy"
if (Reward.Count > 8)
{
    Tidy.Clear();
}
"""

# Mistakes, each with the start of the compiler's message, for the problems part.
MISTAKES = """struct Spot { public Vector At; }
globalvar Number[] values;

playervar workqueue Mine(Number amount)
{
}

workqueue Spots(Spot spot)
{
}

workqueue Uses()
{
    SmallMessage(EventPlayer(), "Hi");
}

rule: "Go"
{
    foreach (Number value in values) 0 per tick
    {
        Uses.Add();
    }
}
"""

PLAYERVAR = "A work queue is the game's: one rule takes its work"
STRUCT = "A work queue's value can't be a struct"
EVENT_PLAYER = "A restricted value of type 'Event Player' cannot be called in this rule."
COUNT = "How many go between waits: a whole number, 1 or more"

checks = Checks('work-spread')


def outline_items(editor, section='Work queues'):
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
    """The page's own badge: a work queue's pace (not the one saying which namespace it is in)."""
    return editor.js("return document.querySelector('#main .rule-head .badge:not(.ns-badge)')?.textContent ?? null")


def ns_badge(editor):
    return editor.js("return document.querySelector('#main .rule-head .ns-badge')?.textContent ?? null")


def card(editor, head):
    """The text of the card whose head starts with `head`, or None."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? card.textContent : null;""", head)


def card_rows(editor, head):
    """The text of each row of the card whose head starts with `head`."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? [...card.querySelectorAll('li.row')].map(li => li.textContent) : null;""", head)


def card_button(editor, head, label):
    """Clicks a button of the card whose head starts with `head`."""
    found = editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        const button = card && [...card.querySelectorAll('button')].find(b => b.textContent === arguments[1]);
        if (!button) return false; button.click(); return true;""", head, label)
    if not found:
        raise RuntimeError(f'no button {label} in the card {head}')
    time.sleep(0.2)


def row_tool(editor, start, label):
    """Clicks a tool of the action row whose words start with `start`."""
    found = editor.js("""const row = [...document.querySelectorAll('#main section.actions li.row')].find(r => r.querySelector('.words')?.textContent.startsWith(arguments[0]));
        const button = row && [...row.querySelectorAll('.tools button')].find(b => b.textContent === arguments[1]);
        if (!button) return false; button.click(); return true;""", start, label)
    if not found:
        raise RuntimeError(f'no tool {label} on the row {start}')
    time.sleep(0.2)


def row_tools(editor, start):
    return editor.js("""const row = [...document.querySelectorAll('#main section.actions li.row')].find(r => r.querySelector('.words')?.textContent.startsWith(arguments[0]));
        return row ? [...row.querySelectorAll('.tools button')].map(b => b.textContent) : null;""", start)


def notes(editor):
    return editor.js("return [...document.querySelectorAll('#main .muted')].map(e => e.textContent).join(' | ')")


def choices(editor, key):
    return editor.js("return [...document.querySelector(`dialog.ask-dialog [data-key=\"${arguments[0]}\"]`).options].map(o => o.value)", key)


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


def outline_and_wording(editor):
    checks.equal('the mode compiles', editor.errors(), [])
    checks.equal('the outline lists the work queues', outline_items(editor), [
        ['Reward', 'WORK QUEUE', '(Player player, Number amount) · 2 per tick'],
        ['Tidy', 'WORK QUEUE', '() · 1 per tick'],
        ['Splash', 'WORK QUEUE', '(Number color) · 1 every 0.5']])

    editor.outline('Paced')
    rows = editor.rows()
    checks.contains("a foreach's pace follows its head", rows, 'For Each(value in Global.values) · 4 per tick')
    checks.check("a while's: some seconds", any(row.startswith('While(') and row.endswith(' · 1 every 0.5 seconds') for row in rows), rows)
    checks.contains('a loop without one has none', rows, 'For Global Variable(count, 0, 8, 1)')
    checks.check('a loop whose action has no braces is still a loop', any(row.startswith('For Each(player in All Players') for row in rows)
                 and any(row.startswith('Small Message(') for row in rows), rows)
    checks.equal('each loop has a Pace button', row_tools(editor, 'For Global Variable(count')[:2], ['Edit', 'Pace'])
    checks.check('other actions do not', 'Pace' not in (row_tools(editor, 'Small Message(') or ['Pace']), row_tools(editor, 'Small Message('))

    editor.outline('Hand out')
    checks.equal('its uses read as workshop actions', editor.rows(), [
        'Add To Reward(Event Player, 10)', 'Add To Tidy', 'Add To Shapes.Splash(3)', 'If(Count Of(Reward) > 4)', 'Clear Tidy', 'End'])
    editor.click_row('Add To Reward(Event Player, 10)')
    shown = editor.help()
    checks.equal('the help names it', shown['name'], 'Add To Reward')
    checks.check("the help gives the work queue's comment and what Add does", (shown['doc'] or '').startswith(
        'Gives a player their reward, a few players a tick. Adds work to Reward: its actions run for these values after the work added before'), shown['doc'])
    checks.check('and its values', len(shown['params']) == 2 and 'player' in shown['params'][0] and 'can be left out' in shown['params'][1], shown['params'])
    editor.outline('Busy')
    checks.equal('Count in a condition', editor.condition_rows(), ['Count Of(Reward)  >  8'])
    editor.click_row('Count Of(Reward)  >  8', '#main section.conditions li.row')
    shown = editor.help()
    checks.equal('Count', [shown['name'], shown['doc']], ['Count Of Reward', 'How much work waits in Reward: what was added and not taken yet.'])
    editor.outline('Hand out')
    editor.click_row('Clear Tidy')
    shown = editor.help()
    checks.equal('Clear', [shown['name'], shown['doc']], ['Clear Tidy', 'Drops the work waiting in Tidy. Work it has already taken goes on to its end.'])


def loop_pace(editor):
    editor.outline('Paced')
    before = editor.text()

    row_tool(editor, 'For Global Variable(count', 'Pace')
    editor.wait_dialog()
    checks.equal('a loop without a pace never waits', editor.field('wait')['value'], 'none')
    checks.equal('a loop can do every pass at once', choices(editor, 'wait'), ['none', 'tick', 'every'])
    checks.equal('nothing else to give then', [editor.field('count')['hidden'], editor.field('seconds')['hidden']], [True, True])
    editor.set_field('wait', 'tick')
    checks.equal('waiting a tick asks how many', [editor.field('count')['hidden'], editor.field('seconds')['hidden']], [False, True])
    checks.equal('4 to start with', editor.field('count')['value'], '4')
    for count in ['0', '2.5', '']:
        editor.set_field('count', count)
        editor.dialog_ok()
        checks.check(f'the count {count!r} is refused', (editor.dialog_problem() or '').startswith(
            'How many go in a batch is a whole number' if count else 'Give how many go in a batch'), editor.dialog_problem())
    editor.set_field('count', '3')
    editor.dialog_ok()
    wait_for(editor, True, 'for (count = 0; 8; 1) 3 per tick\n    {')
    checks.contains('the row shows it', editor.rows(), 'For Global Variable(count, 0, 8, 1) · 3 per tick')
    checks.equal('it compiles', editor.errors(), [])

    row_tool(editor, 'For Global Variable(count', 'Pace')
    editor.wait_dialog()
    checks.equal('the dialog starts with the pace', [editor.field('wait')['value'], editor.field('count')['value']], ['tick', '3'])
    editor.set_field('wait', 'every')
    checks.equal('waiting some seconds asks how long', [editor.field('seconds')['hidden'], editor.field('seconds')['value']], [False, '0.5'])
    problem = answer_dialog(editor, {'seconds': '0'})
    checks.equal('no wait at all is refused', problem, 'A wait lasts more than 0 seconds: 0.016 is a tick.')
    editor.set_field('seconds', '1')
    editor.dialog_ok()
    wait_for(editor, True, 'for (count = 0; 8; 1) 3 every 1\n    {')
    checks.contains('one second', editor.rows(), 'For Global Variable(count, 0, 8, 1) · 3 every 1 second')
    checks.equal('it compiles', editor.errors(), [])

    row_tool(editor, 'For Global Variable(count', 'Pace')
    answer_dialog(editor, {'wait': 'none'})
    wait_for(editor, False, '3 every 1')
    checks.equal('never waiting takes it away', editor.text(), before)

    # Any value can be the count.
    row_tool(editor, 'For Global Variable(count', 'Pace')
    answer_dialog(editor, {'wait': 'tick', 'count': 'CountOf(values) / 2'})
    wait_for(editor, True, 'for (count = 0; 8; 1) CountOf(values) / 2 per tick')
    checks.check('a value as the count', any(row.startswith('For Global Variable(count, 0, 8, 1) · Count Of(Global.values)') and row.endswith('2 per tick')
                                             for row in editor.rows()), editor.rows())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # A loop whose action has no braces: the pace goes between the head and the action.
    row_tool(editor, 'For Each(player in All Players', 'Pace')
    answer_dialog(editor, {'wait': 'tick', 'count': '2'})
    wait_for(editor, True, 'foreach (Player player in AllPlayers()) 2 per tick SmallMessage(player, "Hi");')
    checks.check('its row', any(row.startswith('For Each(player in All Players') and row.endswith(' · 2 per tick') for row in editor.rows()), editor.rows())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # The paced foreach: taken away.
    row_tool(editor, 'For Each(value', 'Pace')
    editor.wait_dialog()
    checks.equal('its pace', [editor.field('wait')['value'], editor.field('count')['value']], ['tick', '4'])
    answer_dialog(editor, {'wait': 'none'})
    wait_for(editor, True, 'foreach (Number value in values)\n    {')
    checks.contains('its row', editor.rows(), 'For Each(value in Global.values)')
    editor.undo()

    # The while's: cancel keeps it.
    row_tool(editor, 'While(', 'Pace')
    editor.wait_dialog()
    checks.equal('its pace', [editor.field('wait')['value'], editor.field('count')['value'], editor.field('seconds')['value']], ['every', '1', '0.5'])
    editor.dialog_cancel()
    checks.equal('cancel changes nothing', editor.text(), before)


def queue_page(editor):
    editor.outline('Reward')
    checks.equal('the heading and its pace', [heading(editor), badge(editor)], ['Work queue: Reward', '2 per tick'])
    checks.equal("its '#' comment", editor.js("return document.querySelector('#main .help-doc')?.textContent ?? null"),
                 'Gives a player their reward, a few players a tick.')
    pace = card(editor, 'PACE') or ''
    checks.check('PACE says how fast', '2 at a time, a tick apart' in pace and 'Its rule takes a batch of work, waits, then takes another' in pace, pace)
    values = card_rows(editor, 'VALUES IT TAKES') or []
    checks.check('its values, in order', len(values) == 2 and values[0].startswith('1player Player') and values[1].startswith('2amount Number'), values)
    checks.check('a value with a default says so', len(values) == 2 and 'Can be left out when adding work: then it is 5.' in values[1], values)
    rows = editor.rows()
    checks.check('its action, with its values read as its own', len(rows) == 1 and 'amount' in rows[0] and 'Global.amount' not in rows[0], rows)
    checks.check('it says how it runs', 'These actions run once for each piece of work, first added first' in notes(editor), notes(editor))
    checks.check('and that Event Player is not for it', "its actions can't use Event Player: give the player as a value." in notes(editor), notes(editor))

    editor.click_button('Where it is used')
    editor.wait("return document.querySelector('#help h2')?.textContent.startsWith('Where')", message='the uses')
    uses = editor.js("return [document.querySelector('#help h2').textContent, ...[...document.querySelectorAll('#help .use .text')].map(e => e.textContent)]")
    checks.check('where it is used: adding work and counting it', uses[0] == 'Where Reward is used (3)' and 'Reward.Add(EventPlayer(), 10);' in uses
                 and any(use.startswith('if (Reward.Count > 4)') for use in uses) and 'if (Reward.Count > 8)' in uses, uses)
    editor.click_button('Close', '#help')

    editor.outline('Tidy')
    checks.equal('no pace written', [heading(editor), badge(editor)], ['Work queue: Tidy', '1 per tick'])
    pace = card(editor, 'PACE') or ''
    checks.check('PACE says it is 1 per tick', '1 at a time, a tick apart' in pace and 'None written, so 1 per tick.' in pace, pace)
    checks.equal('no values', editor.js("return [...document.querySelectorAll('#main .empty-note')].map(e => e.textContent)"),
                 ['None: every piece of work is the same, and the work queue counts how many wait.'])

    editor.outline('Splash')
    checks.equal('in a namespace', [heading(editor), ns_badge(editor), badge(editor)], ['Work queue: Splash', 'in namespace Shapes', '1 every 0.5'])
    checks.check('some seconds apart', '1 at a time, 0.5 seconds apart' in (card(editor, 'PACE') or ''), card(editor, 'PACE'))

    editor.outline('Reward')
    editor.open_picker('+ Add action')
    checks.equal('its own actions can add work too', editor.picker_groups().get('Work queues'), [
        'Add To Reward', 'Clear Reward', 'Add To Shapes.Splash', 'Clear Shapes.Splash', 'Add To Tidy', 'Clear Tidy'])
    editor.close_picker()


def queue_pace(editor):
    before = editor.text()
    editor.outline('Reward')
    card_button(editor, 'PACE', 'Change')
    editor.wait_dialog()
    checks.equal('a work queue always waits', choices(editor, 'wait'), ['tick', 'every'])
    checks.equal('the dialog starts with its pace', [editor.field('wait')['value'], editor.field('count')['value']], ['tick', '2'])
    answer_dialog(editor, {'count': '3', 'wait': 'every', 'seconds': '1'})
    wait_for(editor, True, 'workqueue Reward(Player player, Number amount = 5) 3 every 1\n{')
    checks.equal('the badge follows', badge(editor), '3 every 1')
    checks.check('so does PACE', '3 at a time, 1 second apart' in (card(editor, 'PACE') or ''), card(editor, 'PACE'))
    checks.equal('the outline follows', outline_items(editor)[0], ['Reward', 'WORK QUEUE', '(Player player, Number amount) · 3 every 1'])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Tidy')
    card_button(editor, 'PACE', 'Change')
    editor.wait_dialog()
    checks.equal('1 per tick to start with', [editor.field('wait')['value'], editor.field('count')['value']], ['tick', '1'])
    answer_dialog(editor, {'count': '4'})
    wait_for(editor, True, 'workqueue Tidy() 4 per tick\n{')
    checks.equal('the badge', badge(editor), '4 per tick')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def picker(editor):
    editor.outline('Hand out')
    before = editor.text()
    editor.open_picker('+ Add action')
    checks.equal('the Work queues group', editor.picker_groups().get('Work queues'), [
        'Add To Reward', 'Clear Reward', 'Add To Shapes.Splash', 'Clear Shapes.Splash', 'Add To Tidy', 'Clear Tidy'])
    editor.hover_entry('Add To Reward')
    doc = editor.picker_doc()
    checks.check('its doc', 'Adds work: Reward' in doc and 'It takes player (Player), amount (Number).' in doc, doc)
    editor.pick('Add To Reward')
    checks.check('the event player, and the value with a default left out', 'Reward.Add(EventPlayer());' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    editor.open_picker('+ Add action')
    editor.pick('Clear Shapes.Splash')
    checks.check('by its whole name', 'Shapes.Splash.Clear();' in editor.text(), editor.text())
    checks.contains('its row', editor.rows(), 'Clear Shapes.Splash')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.open_picker('+ Add condition')
    checks.equal('conditions: work waiting', editor.picker_groups().get('Work queues'), [
        'Work waits in Reward', 'Work waits in Shapes.Splash', 'Work waits in Tidy'])
    editor.pick('Work waits in Tidy')
    checks.check('the condition', 'if (Tidy.Count > 0)' in editor.text(), editor.text())
    checks.contains('its row', editor.condition_rows(), 'Count Of(Tidy)  >  0')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def add_queue(editor):
    before = editor.text()
    editor.click_button('+ Add work queue', '#outline')
    editor.wait_dialog()
    checks.equal('1 per tick unless changed', editor.field('count')['value'], '1')
    for name, problem in [('Reward', 'There is already a work queue called Reward. Pick another name.'),
                          ('total', 'There is already a variable called total. Pick another name.'),
                          ('Respawn', 'The workshop already uses the name Respawn. Pick another name.')]:
        editor.set_field('name', name)
        editor.dialog_ok()
        checks.equal(f'the name {name} is refused', editor.dialog_problem(), problem)
    problem = answer_dialog(editor, {'name': 'Wave', 'params': 'ref Vector at'})
    checks.equal('ref values are refused', problem, 'A work queue keeps its values in arrays while they wait, so they cannot be ref or in.')
    problem = answer_dialog(editor, {'params': 'Vector at', 'count': '0'})
    checks.equal('a batch of none is refused', problem, 'Pieces of work in a batch is a whole number, 1 or more.')
    editor.set_field('count', '2')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')")
    wait_for(editor, True, 'workqueue Wave(Vector at) 2 per tick\n')
    checks.check('it goes after the last work queue outside a namespace', '    total = 0;\n}\n\nworkqueue Wave(Vector at) 2 per tick\n{\n}\n\nnamespace Shapes' in editor.text(), editor.text())
    checks.equal('its page opens', [heading(editor), ns_badge(editor), badge(editor)], ['Work queue: Wave', None, '2 per tick'])
    editor.open_picker('+ Add action')
    editor.pick('Clear Tidy')
    checks.check('an action in it', 'workqueue Wave(Vector at) 2 per tick\n' in editor.text() and 'Tidy.Clear();' in editor.text(), editor.text())
    checks.equal('its row', editor.rows(), ['Clear Tidy'])
    checks.equal('it compiles', editor.errors(), [])
    checks.contains('the outline lists it', outline_items(editor), ['Wave', 'WORK QUEUE', '(Vector at) · 2 per tick'])
    editor.undo()
    editor.undo()
    checks.equal('undo takes both back', editor.text(), before)
    editor.errors()

    # 1 at a time writes no pace.
    editor.click_button('+ Add work queue', '#outline')
    problem = answer_dialog(editor, {'name': 'Surge'})
    checks.equal('no problem', problem, None)
    wait_for(editor, True, 'workqueue Surge()\n')
    checks.equal('its badge', badge(editor), '1 per tick')
    editor.undo()
    checks.equal('undo', editor.text(), before)


def rename_and_change(editor):
    before = editor.text()
    editor.outline('Reward')
    for name, problem in [('Tidy', 'There is already a work queue called Tidy. Pick another name.'),
                          ('Respawn', 'The workshop already uses the name Respawn. Pick another name.')]:
        editor.js("document.querySelector('#main h1').click()")
        time.sleep(0.2)
        type_inline(editor, name)
        checks.equal(f'the name {name} is refused', editor.toast(), problem)
        checks.equal('nothing changed', editor.text(), before)
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Prize')
    wait_for(editor, True, 'workqueue Prize(')
    text = editor.text()
    checks.check('the work queue and all its uses are renamed', 'Prize.Add(EventPlayer(), 10);' in text and 'if (Prize.Count > 4)' in text
                 and 'if (Prize.Count > 8)' in text and 'Reward' not in text, text)
    checks.equal('the outline follows', outline_items(editor)[0][0], 'Prize')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # A value's name.
    editor.outline('Reward')
    editor.js("""const row = [...document.querySelectorAll('#main li.row')].find(r => r.querySelector('.w-var')?.textContent === 'amount');
        [...row.querySelectorAll('button')].find(b => b.textContent === 'Rename').click();""")
    time.sleep(0.2)
    type_inline(editor, 'gold')
    wait_for(editor, True, 'Number gold = 5')
    checks.check('the value and its use are renamed', 'Reward(Player player, Number gold = 5)' in editor.text() and 'player.bonus += gold;' in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # The values themselves.
    editor.outline('Reward')
    card_button(editor, 'VALUES IT TAKES', 'Change')
    problem = answer_dialog(editor, {'params': 'in Player player'})
    checks.equal('in values are refused', problem, 'A work queue keeps its values in arrays while they wait, so they cannot be ref or in.')
    editor.set_field('params', 'Player player')
    editor.dialog_ok()
    wait_for(editor, True, 'workqueue Reward(Player player) 2 per tick')
    checks.check('adding work with the old values is now an error', len(editor.errors()) >= 1, editor.errors())
    editor.undo()
    checks.equal('undo', editor.text(), before)


def delete(editor):
    before = editor.text()
    editor.outline('Tidy')
    editor.click_button('Delete work queue')
    message = confirm(editor)
    checks.check('it lists its uses', 'It is used in 3 places' in message and 'Tidy.Add();' in message, message)
    checks.check('the work queue is gone', 'workqueue Tidy' not in editor.text() and 'Tidy.Add();' in editor.text(), editor.text())
    checks.check('its uses are now errors', len(editor.errors()) >= 1, editor.errors())
    checks.equal('the outline drops it', [item[0] for item in outline_items(editor)], ['Reward', 'Splash'])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Tidy')
    editor.click_button('Delete work queue')
    confirm(editor, 'cancel')
    checks.equal('cancel keeps it', editor.text(), before)


def problems(editor):
    errors = editor.errors()
    for start in [PLAYERVAR, STRUCT, EVENT_PLAYER, COUNT]:
        checks.check('the problem ' + start, any(message.startswith(start) for message in errors), errors)
    editor.outline('Uses')
    found = editor.js("return [...document.querySelectorAll('#main section.actions li.row.has-error .message')].map(m => m.textContent)")
    checks.equal("Event Player shows on the work queue's action", found, [EVENT_PLAYER])
    editor.outline('Go')
    found = editor.js("return [...document.querySelectorAll('#main section.actions li.row.has-error .message')].map(m => m.textContent)")
    checks.check("a pace's problem shows on its loop", len(found) == 1 and found[0].startswith(COUNT), found)


def main():
    folder = write_project('work-spread-main', {'main.ostw': MAIN})
    mistakes = write_project('work-spread-mistakes', {'main.ostw': MISTAKES})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            for label, group in [('outline and wording', outline_and_wording), ('loop pace', loop_pace), ('work queue page', queue_page),
                                 ('work queue pace', queue_pace), ('picker', picker), ('add', add_queue),
                                 ('rename and change', rename_and_change), ('delete', delete)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(mistakes / 'main.ostw'))
            checks.run('problems', lambda: problems(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'work-spread-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
