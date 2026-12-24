"""The editor and the OSTW library's timers (Cooldown, Timer, Stopwatch): their wording, help, picker entries, the
Variables page and "+ Add … variable". Run: python3 test_timers.py (it starts the test server itself, on copies of its
projects in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """import "!OSTW library/library.ostw";

globalvar Timer round;
globalvar Stopwatch race;
globalvar Cooldown[] waves;
globalvar Player boss;
playervar Cooldown dash;
playervar Number score;

class Turret
{
    public Timer Reload;
}

globalvar Turret turret;

rule: "Dash" Event.OngoingPlayer if (dash.IsReady)
{
    Cooldown shield;
    dash.Start(4);
    EventPlayer().dash.Add(-1);
    shield.Start(8);
    SmallMessage(EventPlayer(), dash.Remaining);
    waves[2].Start(10);
    turret.Reload.Stop();
    boss.dash.Reset();
}

rule: "Round" if (round.HasEnded)
{
    race.Stop();
    SmallMessage(AllPlayers(), race.Text);
    round.Reset();
}
"""

# A mode with a Timer of its own, and the library's timers imported.
OWN = """import "!OSTW library/time/timers.ostw";

class Timer
{
    public Number Seconds;

    public void Begin(Number seconds)
    {
        Seconds = seconds;
    }
}

globalvar Timer clock;
globalvar Cooldown blast;

rule: "Own"
{
    clock = new Timer();
    clock.Begin(5);
    blast.Start(3);
}
"""

# A mode with no import and no variables yet.
EMPTY = """rule: "Start"
{
    Wait(1);
}
"""

ERRORS = "return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'error').map(d => d.message)"

checks = Checks('timers')


def wording(editor):
    editor.outline('Dash')
    checks.equal('rule rows read like workshop actions', editor.rows(), [
        'Define shield (Cooldown)',
        'Start Cooldown(Event Player.dash, 4)',
        'Add To Cooldown(Event Player.dash, -1)',
        'Start Cooldown(shield, 8)',
        'Small Message(Event Player, Cooldown Time Left(Event Player.dash))',
        'Start Cooldown(Global.waves[2], 10)',
        'Stop Timer(Global.turret.Reload)',
        'Reset Cooldown(Global.boss.dash)',
    ])
    checks.equal('the condition reads like one', editor.condition_rows(), ['Is Cooldown Ready(Event Player.dash)  ==  True'])
    editor.outline('Round')
    checks.equal('a global rule', editor.rows(), [
        'Stop Stopwatch(Global.race)',
        'Small Message(All Players(All Teams), Stopwatch Text(Global.race))',
        'Reset Timer(Global.round)',
    ])
    checks.equal('its condition', editor.condition_rows(), ['Has Timer Ended(Global.round)  ==  True'])


def help_panel(editor):
    editor.outline('Dash')
    editor.click_row('Start Cooldown(Event Player.dash, 4)')
    shown = editor.help()
    checks.equal('help names the action', shown['name'], 'Start Cooldown')
    checks.check('help says what it does', 'ready in this many seconds' in (shown['doc'] or ''), shown)
    checks.equal('help lists the cooldown and the seconds', [param.split(':')[0] for param in shown['params']], ['Cooldown', 'Seconds'])
    checks.check('help says what the variable holds', 'a variable that holds a Cooldown.' in shown['params'][0], shown['params'])
    editor.click_row('Is Cooldown Ready(Event Player.dash)  ==  True', '#main section.conditions li.row')
    shown = editor.help()
    checks.equal('a condition\'s help', shown['name'], 'Is Cooldown Ready')
    checks.check('it says how a rule uses it', 'runs each time it becomes ready' in (shown['doc'] or ''), shown)
    editor.click_row('Stop Timer(Global.turret.Reload)')
    checks.equal('help for a class field\'s timer', editor.help()['name'], 'Stop Timer')
    editor.click_row('Start Cooldown(Global.waves[2], 10)')
    checks.equal('help for a cooldown in an array', editor.help()['name'], 'Start Cooldown')


def variables_page(editor):
    editor.outline('Global and player variables')
    rows = editor.js("""return [...document.querySelectorAll('#main tr')].filter(tr => tr.querySelector('td'))
        .map(tr => [...tr.children].slice(0, 4).map(td => [...td.childNodes].filter(node => !node.classList?.contains('dead-tag')).map(node => node.textContent).join('')));""")
    checks.equal('variables say what they are and how they start', rows, [
        ['round', 'Timer', '', 'Stopped'],
        ['race', 'Stopwatch', '', 'Stopped at 0'],
        ['waves', 'Cooldown[]', '', '—'],
        ['boss', 'Player', '', '—'],
        ['turret', 'Turret', '', '—'],
        ['dash', 'Cooldown', '', 'Ready'],
        ['score', 'Number', '', '—'],
    ])


def picker_actions(editor):
    editor.outline('Dash')
    before = editor.text()
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    entries = groups.get('Timers', [])
    # Objects: the queries of the project's classes (test_queries.py).
    checks.equal('picker groups', list(groups), ['Control', 'Objects', 'Timers', 'Maps', 'Checks', 'Actions'])
    for name in ['Start Cooldown (shield)', 'Start Timer (Global.round)', 'Stop Timer (Global.round)', 'Resume Timer (Global.round)',
                 'Add Time To Timer (Global.round)', 'Reset Timer (Global.round)', 'Start Stopwatch (Global.race)',
                 'Stop Stopwatch (Global.race)', 'Resume Stopwatch (Global.race)', 'Reset Stopwatch (Global.race)',
                 'Start Cooldown (Event Player.dash)', 'Add To Cooldown (Event Player.dash)', 'Reset Cooldown (Event Player.dash)']:
        checks.contains('picker offers ' + name, entries, name)
    checks.lacks('values are not actions', entries, 'Timer Time Left (Global.round)')
    checks.equal('locals first', entries[0], 'Start Cooldown (shield)')
    checks.check('no entries for an array or a class field', not any('waves' in entry or 'turret' in entry for entry in entries), entries)
    editor.picker_search('start cooldown')
    checks.equal('search finds it', editor.picker_groups().get('Timers'), ['Start Cooldown (shield)', 'Start Cooldown (Event Player.dash)'])
    editor.hover_entry('Start Cooldown (Event Player.dash)')
    checks.check('its doc', 'ready in this many seconds' in editor.picker_doc() and 'is a Cooldown' in editor.picker_doc(), editor.picker_doc())
    editor.pick('Start Cooldown (Event Player.dash)')
    checks.check('seconds start as 5', 'dash.Start(5);' in editor.text(), editor.text())
    checks.contains('its row', editor.rows(), 'Start Cooldown(Event Player.dash, 5)')
    editor.undo()
    checks.equal('undo takes it back', editor.text(), before)

    editor.open_picker('+ Add action')
    editor.pick('Stop Timer (Global.round)')
    checks.check('an action without values', 'round.Stop();' in editor.text(), editor.text())
    checks.contains('its row', editor.rows(), 'Stop Timer(Global.round)')
    editor.undo()
    checks.equal('back to the start', editor.text(), before)

    # A global rule has no event player: no player variables.
    editor.outline('Round')
    editor.open_picker('+ Add action')
    entries = editor.picker_groups().get('Timers', [])
    checks.contains('a global rule offers globals', entries, 'Start Stopwatch (Global.race)')
    checks.check('a global rule offers no player variables', not any('Event Player.' in entry for entry in entries), entries)
    editor.close_picker()


def picker_conditions(editor):
    editor.outline('Dash')
    before = editor.text()
    editor.open_picker('+ Add condition')
    entries = editor.picker_groups().get('Timers', [])
    for name in ['Is Cooldown Ready (shield)', 'Is Cooling Down (Event Player.dash)', 'Cooldown Charge (Event Player.dash)',
                 'Has Timer Ended (Global.round)', 'Is Timer Running (Global.round)', 'Timer Time Left (Global.round)',
                 'Is Stopwatch Running (Global.race)', 'Stopwatch Time (Global.race)']:
        checks.contains('conditions offer ' + name, entries, name)
    checks.lacks('actions are not values', entries, 'Start Timer (Global.round)')
    checks.lacks('text is not offered as a condition', entries, 'Timer Text (Global.round)')
    checks.lacks('nor the stopwatch\'s', entries, 'Stopwatch Text (Global.race)')
    editor.pick('Has Timer Ended (Global.round)')
    checks.check('a true-or-false value is the condition', 'round.HasEnded)' in editor.text() or 'round.HasEnded\n' in editor.text(), editor.text())
    checks.equal('its row', editor.condition_rows(), ['Is Cooldown Ready(Event Player.dash)  ==  True', 'Has Timer Ended(Global.round)  ==  True'])
    editor.open_picker('+ Add condition')
    editor.pick('Cooldown Charge (Event Player.dash)')
    checks.check('a number is compared, its seconds starting as 5', 'dash.Charge(5) == 0' in editor.text(), editor.text())
    checks.contains('its row', editor.condition_rows(), 'Cooldown Charge(Event Player.dash, 5)  ==  0')
    editor.undo()
    editor.undo()
    checks.equal('undo takes the conditions back', editor.text(), before)


def add_variables(editor):
    editor.outline('Global and player variables')
    before = editor.text()
    editor.click_button('+ Add player variable')
    editor.wait_dialog()
    kinds = editor.js("return [...document.querySelector('dialog.ask-dialog [data-key=\"holds\"]').options].map(o => o.value)")
    checks.equal('the kinds offered', kinds, ['', 'List', 'Queue', 'Set', 'Dictionary', 'Cooldown', 'Timer', 'Stopwatch'])
    checks.check('the message says how they start', 'a cooldown starts ready' in editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent"))
    editor.set_field('holds', 'Cooldown')
    checks.check('a cooldown has no type to choose', editor.field('type')['hidden'])
    checks.check('nor a value type', editor.field('valueType')['hidden'])
    editor.set_field('holds', 'Queue')
    checks.check('a queue has its type again', not editor.field('type')['hidden'])
    editor.set_field('holds', 'Cooldown')
    editor.set_field('name', 'dash')
    editor.dialog_ok()
    checks.equal('a name in use is refused', editor.dialog_problem(), 'There is a variable called dash already.')
    editor.set_field('name', 'blink')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    text = editor.text()
    checks.check('the cooldown is declared after the last player variable',
                 'playervar Number score;\nplayervar Cooldown blink;\n' in text, text[:500])
    checks.equal('the library is imported already: no new import', text.count('import '), 1)
    checks.check('it says what it added', 'Added blink, a Cooldown.' in (editor.toast() or ''), editor.toast())
    rows = editor.js("return [...document.querySelectorAll('#main tr')].map(tr => [...tr.children].slice(0, 4).map(td => [...td.childNodes].filter(node => !node.classList?.contains('dead-tag')).map(node => node.textContent).join('')).join(' | '))")
    checks.contains('the page shows it', rows, 'blink | Cooldown |  | Ready')
    checks.equal('no problems', editor.js(ERRORS), [])
    editor.undo()
    checks.equal('undo takes it back', editor.text(), before)


def own_timer(editor):
    # The project's own Timer is not the library's: it is shown as written, its calls are code, and the library's
    # Timer cannot be added by that name. Its Cooldown is still the library's.
    editor.outline('Own')
    rows = editor.rows()
    checks.check('the own Timer\'s method is not worded as the library\'s', not any('Timer' in row for row in rows[1:2]), rows)
    checks.contains('the library\'s Cooldown still is', rows, 'Start Cooldown(Global.blast, 3)')
    editor.outline('Global and player variables')
    rows = editor.js("return [...document.querySelectorAll('#main tr')].filter(tr => tr.querySelector('td')).map(tr => [...tr.children].slice(0, 4).map(td => [...td.childNodes].filter(node => !node.classList?.contains('dead-tag')).map(node => node.textContent).join('')))")
    checks.equal('the own Timer starts as nothing in particular', rows, [['clock', 'Timer', '', '—'], ['blast', 'Cooldown', '', 'Ready']])
    editor.click_button('+ Add global variable')
    editor.wait_dialog()
    editor.set_field('name', 'countdown')
    editor.set_field('holds', 'Timer')
    editor.dialog_ok()
    checks.check('the library\'s Timer cannot be used by that name', 'declares a Timer type of its own' in (editor.dialog_problem() or ''), editor.dialog_problem())
    editor.dialog_cancel()
    checks.equal('the mode compiles', editor.js(ERRORS), [])


def empty_project(editor):
    editor.outline('Global and player variables')
    editor.click_button('+ Add global variable')
    editor.wait_dialog()
    editor.set_field('name', 'countdown')
    editor.set_field('holds', 'Timer')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    checks.equal('a file with no imports or variables', editor.text(),
                 'import "!OSTW library/time/timers.ostw";\n\nglobalvar Timer countdown;\n' + EMPTY)
    checks.check('it says it imported them', 'import of the OSTW library’s timers' in (editor.toast() or ''), editor.toast())
    checks.equal('it compiles', editor.js(ERRORS), [])

    # A stopwatch needs no second import; a list needs the collections.
    editor.click_button('+ Add global variable')
    editor.wait_dialog()
    editor.set_field('name', 'lap')
    editor.set_field('holds', 'Stopwatch')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    checks.equal('the timers are imported already', editor.text().count('import '), 1)
    editor.click_button('+ Add global variable')
    editor.wait_dialog()
    editor.set_field('name', 'laps')
    editor.set_field('holds', 'List')
    editor.set_field('type', 'Number')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    checks.equal('the collections import goes after the timers one', editor.text(),
                 'import "!OSTW library/time/timers.ostw";\nimport "!OSTW library/collections/collections.ostw";\n\n'
                 'globalvar Timer countdown;\nglobalvar Stopwatch lap;\nglobalvar List<Number> laps;\n' + EMPTY)
    checks.equal('it all compiles', editor.js(ERRORS), [])

    editor.outline('Start')
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.equal('both groups, collections first', [title for title in groups if title in ('Collections', 'Timers')], ['Collections', 'Timers'])
    checks.contains('the new timer is offered', groups.get('Timers', []), 'Start Timer (Global.countdown)')
    editor.close_picker()


def main():
    main_folder = write_project('timers-main', {'main.ostw': MAIN})
    own_folder = write_project('timers-own', {'main.ostw': OWN})
    empty_folder = write_project('timers-empty', {'main.ostw': EMPTY})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(main_folder))
            checks.equal('the test mode compiles', editor.js(ERRORS), [])
            for label, group in [('wording', wording), ('help', help_panel), ('variables page', variables_page),
                                 ('picker actions', picker_actions), ('picker conditions', picker_conditions), ('add variables', add_variables)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors (main)', editor.fatal(), None)
            editor.open(*restart_server(own_folder))
            checks.equal('the own-Timer mode compiles', editor.js(ERRORS), [])
            checks.run('own timer', lambda: own_timer(editor))
            editor.open(*restart_server(empty_folder))
            checks.run('empty project', lambda: empty_project(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'timers-last.png'))
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
