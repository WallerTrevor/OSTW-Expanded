"""The editor and rules of a class (Parse/ObjectRules.cs): a class's RULES card (each rule with what it runs for, how
often, its conditions and actions), "+ Add rule", a rule's own page (RUNS: what it runs for, Every, and for a player
variable's object its Event, Team and Player; then its conditions and actions, worded with the class's fields), naming
it, changing what it runs for and how often, disabling and deleting it, and the compiler's problems on both pages.
Run: python3 test_object_rules.py (it starts the test server itself, on a copy of its project in the scratch folder,
and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """globalvar Number log;
teamvar Number kills;
playervar Drone drone;
playervar Turret carried;
playervar Number seen;

class Turret
{
    public Number Heat = 0;
    public Number Shots = 0;

    # Cools a hot turret.
    rule every 0.25
    if (Heat > 0)
    {
        Heat -= 1;
    }

    rule: "Count" every 1
    {
        Shots += 1;
    }
}

class Sentry : Turret
{
    public Number Scans = 0;
}

class Drone
{
    public Number Fuel = 10;

    rule for drone every 0.5
    if (Fuel > 0)
    {
        Fuel -= 1;
        seen += 1;
    }

    rule: "Crashed" for drone
    Event.OnDeath
    {
        Fuel = 0;
    }
}

class Plain
{
    public Number Size;
}

globalvar Turret turret;

rule: "Setup"
{
    turret = new Turret();
}

rule: "Pilot" Event.OngoingPlayer
{
    drone = new Drone();
}
"""

# Mistakes, each with the compiler's message, for the problems part.
MISTAKES = """playervar Number count;

class Wing
{
    public Number Lift;

    rule for missing
    {
        Lift = 1;
    }

    rule
    {
        Lift = 2;
    }

    rule every 1
    {
        Lift = count;
    }
}

globalvar Wing wing;

rule: "Setup"
{
    wing = new Wing();
}
"""

MISSING = "missing isn't a player variable: rule for missing runs for the object a player's missing holds, as in playervar Wing missing;"
NO_INTERVAL = "A rule over every Wing runs on an interval: rule every 0.25 { ... }, or rule for self { ... } for the object a player variable holds"
NO_PLAYER = "The variable 'count' is a player variable and no player was provided in a global rule."

checks = Checks('object-rules')


def rules_card(editor):
    """The RULES card: its head, each row's name and tags, the empty note and whether it offers "+ Add rule"; None without it."""
    return editor.js("""const card = document.querySelector('#main section.class-rules');
        if (!card) return null;
        const rows = [...card.querySelectorAll('li.row')];
        return {
          head: card.querySelector('.card-head').firstChild.textContent,
          names: rows.map(row => row.querySelector('.enum-name .w-fn').textContent),
          comments: rows.map(row => row.querySelector('.enum-name .comment')?.textContent ?? null),
          tags: rows.map(row => [...row.querySelectorAll('.member-tag')].map(tag => tag.textContent)),
          problems: rows.map(row => row.querySelector('.message')?.textContent ?? null),
          empty: card.querySelector('p.empty-note')?.textContent ?? null,
          add: [...card.querySelectorAll('button')].some(button => button.textContent === '+ Add rule'),
        };""")


def rule_tool(editor, number, label):
    """Clicks a tool (Open, Disable, Delete) of a row (from 1) of the RULES card."""
    found = editor.js("""const row = document.querySelectorAll('#main section.class-rules li.row')[arguments[0] - 1];
        const button = row && [...row.querySelectorAll('.tools button')].find(b => b.textContent === arguments[1]);
        if (!button) return false; button.click(); return true;""", number, label)
    if not found:
        raise RuntimeError(f'no tool {label} on rule {number}')
    time.sleep(0.2)


def heading(editor):
    return editor.js("return document.querySelector('#main .rule-head h1')?.textContent ?? null")


def runs(editor):
    """The RUNS card: what it runs for (the drop-down's value and choices), Every, the settings' values and its problems."""
    return editor.js("""const card = document.querySelector('#main section.class-rule-runs');
        if (!card) return null;
        const runsFor = card.querySelector('select.runs-for');
        const selects = [...card.querySelectorAll('select')].filter(s => s !== runsFor);
        return {
          runsFor: runsFor.value,
          choices: [...runsFor.options].map(o => o.textContent),
          every: card.querySelector('.every-value')?.textContent ?? null,
          settings: selects.map(s => s.closest('label').firstChild.textContent + ': ' + s.options[s.selectedIndex].textContent),
          problems: [...card.querySelectorAll('.page-problems .message')].map(m => m.textContent),
        };""")


def note(editor):
    return editor.js("return document.querySelector('#main .class-rule-note')?.textContent ?? null") or ''


def set_runs_for(editor, value):
    editor.js("""const select = document.querySelector('#main select.runs-for');
        select.value = arguments[0]; select.dispatchEvent(new Event('change'));""", value)
    time.sleep(0.3)


def set_setting(editor, label, value):
    found = editor.js("""const label = [...document.querySelectorAll('#main section.class-rule-runs label')].find(l => l.firstChild.textContent === arguments[0]);
        const select = label?.querySelector('select');
        if (!select) return false;
        select.value = arguments[1]; select.dispatchEvent(new Event('change')); return true;""", label, value)
    if not found:
        raise RuntimeError('no setting ' + label)
    time.sleep(0.3)


def type_into(editor, selector, value):
    """Types into the open box and presses Enter."""
    editor.wait("return document.querySelector(arguments[0])", selector, message='the box ' + selector)
    editor.js("""const box = document.querySelector(arguments[0]);
        box.value = arguments[1]; box.dispatchEvent(new Event('input'));
        box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""", selector, value)
    time.sleep(0.3)


def answer(editor, value):
    """Answers the open question with the button of that value; gives back the question's text."""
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


def class_page(editor):
    editor.outline('Turret')
    card = rules_card(editor)
    checks.check('the card', card is not None, card)
    checks.equal('its head', card['head'], 'RULES (2)')
    checks.equal('a rule without a name goes by what it runs on', card['names'], ['every 0.25', 'Count'])
    checks.equal("its '#' comment", card['comments'], ['Cools a hot turret.', None])
    checks.equal('what each runs for, how often, its conditions and actions', card['tags'], [
        ['every 0.25 seconds, for each Turret', '1 condition', '1 action'],
        ['every 1 second, for each Turret', '1 action']])
    checks.check('it offers + Add rule', card['add'], card)

    editor.outline('Drone')
    card = rules_card(editor)
    checks.equal("a player variable's object: its event, and again every", card['tags'], [
        ["for each player's drone · Ongoing - Each Player · again every 0.5 seconds", '1 condition', '2 actions'],
        ["for each player's drone · Player Died", '1 action']])
    checks.equal('named by the variable', card['names'], ['for drone', 'Crashed'])

    editor.outline('Plain')
    card = rules_card(editor)
    checks.equal('none', card['head'], 'RULES (0)')
    checks.check('the empty card says what a rule of a class is', (card['empty'] or '').startswith('None. A rule of Plain runs by itself for each Plain'), card['empty'])


def loop_page(editor):
    editor.outline('Turret')
    rule_tool(editor, 1, 'Open')
    checks.equal('the heading: no name', heading(editor), 'Rule: every 0.25')
    checks.equal("its '#' comment", editor.js("return document.querySelector('#main .help-doc')?.textContent ?? null"), 'Cools a hot turret.')
    checks.equal('back to the class', editor.js("return document.querySelector('#main .back-link')?.textContent ?? null"), '← Class Turret')
    text = note(editor)
    checks.check('the note says how it runs', text.startswith('Every 0.25 seconds, this rule goes over each Turret (and each Sentry, which extends it)'), text)
    checks.check('a global rule', 'it has no Event Player' in text, text)
    checks.check('its name in the workshop', 'In the workshop: Turret: every 0.25.' in text, text)
    shown = runs(editor)
    checks.equal('it runs for each Turret', shown['runsFor'], '')
    checks.equal("or a player variable's", shown['choices'], ['each Turret: one loop over them all', "the Turret in each player's carried"])
    checks.equal('every', shown['every'], '0.25 seconds')
    checks.equal('a loop has no event', shown['settings'], [])
    checks.equal('its condition', editor.condition_rows(), ['Heat  >  0'])
    checks.equal('its action, a change of the object\'s field', editor.rows(), ['Modify Variable(Heat, Subtract, 1)'])

    editor.open_picker('+ Add action')
    checks.equal("a global loop has no event player's team", editor.picker_groups().get('Team variables'), ['Team.Team1.kills = Number'])
    editor.close_picker()

    editor.click_button('← Class Turret')
    checks.equal('back on the class page', heading(editor), 'Class: Turret')


def player_page(editor):
    editor.outline('Drone')
    rule_tool(editor, 1, 'Open')
    checks.equal('the heading', heading(editor), 'Rule: for drone')
    text = note(editor)
    checks.check('the note', text.startswith("A rule for each player whose drone holds a Drone: this is that Drone, and Event Player the player. "
                                             'While its conditions hold, it runs again every 0.5 seconds.'), text)
    shown = runs(editor)
    checks.equal('it runs for drone', shown['runsFor'], 'drone')
    checks.equal('its event, team and player', shown['settings'], ['Event: Ongoing - Each Player', 'Team: All', 'Player: All'])
    checks.equal('its actions', len(editor.rows()), 2)
    events = editor.js("""const label = [...document.querySelectorAll('#main section.class-rule-runs label')].find(l => l.firstChild.textContent === 'Event');
        return [...label.querySelectorAll('option')].map(o => o.value);""")
    checks.lacks('no Ongoing - Global: it runs for each player', events, 'OngoingGlobal')

    editor.open_picker('+ Add action')
    checks.equal("a player's rule has the event player's team", editor.picker_groups().get('Team variables'), [
        'Team.Team1.kills = Number', "kills = Number (the event player's team)", "kills += Number (the event player's team)"])
    editor.close_picker()
    editor.open_picker('+ Add condition')
    checks.contains("its conditions too", editor.picker_groups().get('Team variables'), "kills == Number (the event player's team)")
    editor.close_picker()


def rename(editor):
    before = editor.text()
    editor.outline('Turret')
    rule_tool(editor, 1, 'Open')
    editor.js("document.querySelector('#main .rule-head h1').click()")
    type_into(editor, '#main .rule-head input.rename', 'Cool down')
    wait_for(editor, True, 'rule: "Cool down" every 0.25')
    checks.equal('the heading', heading(editor), 'Rule: Cool down')
    checks.check('its name in the workshop', 'In the workshop: Turret: Cool down.' in note(editor), note(editor))
    checks.equal('it compiles', editor.errors(), [])
    # No name: back to what it runs on.
    editor.js("document.querySelector('#main .rule-head h1').click()")
    type_into(editor, '#main .rule-head input.rename', '')
    wait_for(editor, False, 'Cool down')
    checks.equal('the name taken away', editor.text(), before)
    checks.equal('the heading', heading(editor), 'Rule: every 0.25')
    editor.undo()
    editor.undo()
    checks.equal('undo', editor.text(), before)


def every(editor):
    before = editor.text()
    editor.outline('Turret')
    rule_tool(editor, 1, 'Open')
    editor.click_button('0.25 seconds')
    type_into(editor, '#main .class-rule-runs input.rename', '0.5')
    wait_for(editor, True, '    rule every 0.5\n')
    checks.equal('every', runs(editor)['every'], '0.5 seconds')
    checks.equal('it compiles', editor.errors(), [])
    # A loop needs one.
    editor.click_button('0.5 seconds')
    type_into(editor, '#main .class-rule-runs input.rename', '')
    checks.check('a loop keeps its interval', 'runs on an interval' in (editor.toast() or ''), editor.toast())
    checks.check('unchanged', '    rule every 0.5\n' in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # A player variable's can do without: it runs when its conditions become true.
    editor.outline('Drone')
    rule_tool(editor, 1, 'Open')
    editor.click_button('0.5 seconds')
    type_into(editor, '#main .class-rule-runs input.rename', '')
    wait_for(editor, True, '    rule for drone\n')
    checks.equal('not again', runs(editor)['every'], 'not again')
    checks.check('the note', 'It runs each time its conditions become true.' in note(editor), note(editor))
    checks.equal('it compiles', editor.errors(), [])
    editor.click_button('not again')
    type_into(editor, '#main .class-rule-runs input.rename', '2')
    wait_for(editor, True, '    rule for drone every 2\n')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    editor.undo()
    checks.equal('undo', editor.text(), before)


def runs_for(editor):
    before = editor.text()
    # To a player variable's object: one that holds a Turret.
    editor.outline('Turret')
    rule_tool(editor, 2, 'Open')
    set_runs_for(editor, 'carried')
    wait_for(editor, True, 'rule: "Count" for carried every 1')
    shown = runs(editor)
    checks.equal('it runs for carried', shown['runsFor'], 'carried')
    checks.equal('with an event now', shown['settings'], ['Event: Ongoing - Each Player', 'Team: All', 'Player: All'])
    checks.equal('it compiles', editor.errors(), [])
    # Its event, written after its head and lined up with it.
    set_setting(editor, 'Event', 'OnDeath')
    wait_for(editor, True, 'rule: "Count" for carried every 1\n    Event.OnDeath\n    {')
    set_setting(editor, 'Team', 'Team2')
    wait_for(editor, True, '    Event.OnDeath\n    Team.Team2\n    {')
    checks.equal('it compiles', editor.errors(), [])
    # Back to the loop: no event.
    set_runs_for(editor, '')
    wait_for(editor, True, 'rule: "Count" every 1\n    {')
    checks.check('it says the event went', 'its Event, Team and Player are gone' in (editor.toast() or ''), editor.toast())
    checks.equal('the file as it was', editor.text(), before)
    checks.equal('it compiles', editor.errors(), [])
    for _ in range(4):
        editor.undo()
    checks.equal('undo', editor.text(), before)

    # A player variable's with an event, to the loop: its event goes, and it gets an interval.
    editor.outline('Drone')
    rule_tool(editor, 2, 'Open')
    set_runs_for(editor, '')
    wait_for(editor, True, 'rule: "Crashed" every 1\n    {')
    checks.equal('a loop', runs(editor)['settings'], [])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def add_rule(editor):
    before = editor.text()
    editor.outline('Plain')
    editor.click_button('+ Add rule')
    editor.wait_dialog()
    message = editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")
    checks.check('the dialog says how to run one for a player', 'declare a player variable that holds it, as in playervar Plain plain;' in message, message)
    choices = editor.js("return [...document.querySelector('dialog.ask-dialog [data-key=runs]').options].map(o => o.textContent)")
    checks.equal('no player variable holds a Plain', choices, ['Each Plain: one loop over them all, on an interval'])
    editor.set_field('every', '')
    editor.dialog_ok()
    checks.equal('a loop needs an interval', editor.dialog_problem(), 'A rule over every Plain runs on an interval: give it one, such as 0.25.')
    editor.set_field('every', '2')
    editor.set_field('name', 'Grow')
    editor.dialog_ok()
    wait_for(editor, True, 'rule: "Grow" every 2')
    checks.check('after its field', '    public Number Size;\n\n    rule: "Grow" every 2\n    {\n    }\n}' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('it opens the new rule', heading(editor), 'Rule: Grow')
    checks.check('it says so', 'Added a rule to Plain' in (editor.toast() or ''), editor.toast())
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # For a player variable's object, after the class's last rule.
    editor.outline('Drone')
    editor.click_button('+ Add rule')
    editor.wait_dialog()
    checks.equal('a loop needs an interval', editor.field('every')['label'], 'Every (seconds)')
    editor.set_field('runs', 'drone')
    checks.equal("a player variable's can do without", editor.field('every')['label'], 'Every (seconds; empty: it runs each time its conditions become true)')
    editor.set_field('every', '')
    placeholder = editor.js("return document.querySelector('dialog.ask-dialog [data-key=name]').placeholder")
    checks.equal('its name in the workshop without one', placeholder, 'Empty: "Drone: for drone" in the workshop')
    editor.dialog_ok()
    wait_for(editor, True, '        Fuel = 0;\n    }\n\n    rule for drone\n    {\n    }\n}')
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('it opens it', heading(editor), 'Rule: for drone')
    editor.undo()
    checks.equal('undo', editor.text(), before)


def disable_delete(editor):
    before = editor.text()
    editor.outline('Turret')
    rule_tool(editor, 1, 'Disable')
    wait_for(editor, True, '    disabled rule every 0.25\n')
    checks.contains('the row says so', rules_card(editor)['tags'][0], 'disabled')
    checks.equal('it compiles', editor.errors(), [])
    rule_tool(editor, 1, 'Enable')
    wait_for(editor, False, 'disabled rule')
    checks.equal('enabled again', editor.text(), before)

    rule_tool(editor, 2, 'Delete')
    question = answer(editor, 'delete')
    checks.check('it asks', 'Delete the rule Count of Turret?' in question, question)
    wait_for(editor, False, 'rule: "Count"')
    checks.equal('the card', rules_card(editor)['names'], ['every 0.25'])
    checks.check('and the blank line before it', '        Heat -= 1;\n    }\n}' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # From its page: back to the class's.
    rule_tool(editor, 2, 'Open')
    editor.click_button('Delete rule')
    answer(editor, 'delete')
    wait_for(editor, False, 'rule: "Count"')
    checks.equal('back on the class page', heading(editor), 'Class: Turret')
    editor.undo()
    checks.equal('undo', editor.text(), before)


def problems(editor):
    checks.equal('the mistakes', sorted(editor.errors()), sorted([MISSING, NO_INTERVAL, NO_PLAYER]))
    editor.outline('Wing')
    card = rules_card(editor)
    checks.equal('each row shows its own', card['problems'], [MISSING, NO_INTERVAL, NO_PLAYER])
    rule_tool(editor, 1, 'Open')
    shown = runs(editor)
    checks.equal('the head problem is in RUNS', shown['problems'], [MISSING])
    checks.equal('a variable that is not one is still shown, as the one chosen', shown['runsFor'], 'missing')
    # A problem in the list opens the rule.
    editor.click_button('← Class Wing')
    editor.js("""const button = [...document.querySelectorAll('#help button.problem, #problems button.problem, button.problem')].find(b => b.textContent.includes("no player was provided"));
        button?.click();""")
    time.sleep(0.3)
    found = editor.js("return document.querySelector('#main section.actions li.row.has-error .message')?.textContent ?? null")
    checks.equal('the problem opens the rule, at its row', found, NO_PLAYER)


def main():
    folder = write_project('object-rules-main', {'main.ostw': MAIN})
    mistakes = write_project('object-rules-mistakes', {'main.ostw': MISTAKES})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            checks.equal('the test mode compiles', editor.errors(), [])
            for label, group in [('class page', class_page), ('loop page', loop_page), ('player page', player_page), ('rename', rename),
                                 ('every', every), ('runs for', runs_for), ('add rule', add_rule), ('disable and delete', disable_delete)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(mistakes))
            checks.run('problems', lambda: problems(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'object-rules-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
