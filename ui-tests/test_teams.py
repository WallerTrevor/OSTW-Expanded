"""The editor and team variables (teamvar Number score;): the TEAM table of the Variables page and "+ Add team
variable", the outline's count, rows worded as the workshop runs them (Set Global Variable At Index(score, 0, 0)) with
the hover that says what a team variable is, and the picker's Team variables group in rules for each player and in
global rules. Run: python3 test_teams.py (it starts the test server itself, on a copy of its project in the scratch
folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """teamvar Number score;
teamvar Number lives = 3;
globalvar Number total;
globalvar Team winner;

rule: "Start"
{
    Team.Team1.score = 0;
    Team.Team2.score = 0;
    winner = Team.Team2;
    total = Team.Team1.score + winner.score;
}

rule: "Scored" Event.OnFinalBlow
{
    score += 1;
    TeamOf(EventPlayer()).lives -= 1;
}

rule: "Won" if (Team.Team1.score >= 10)
{
    BigMessage(AllPlayers(), "Team 1 wins");
}
"""

checks = Checks('teams')


def card_heads(editor):
    return editor.js("return [...document.querySelectorAll('#main section.card .card-head')].map(e => e.firstChild.textContent)")


def table_rows(editor, head):
    """The rows of a Variables table: [name, type, starts as]."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head').firstChild.textContent.startsWith(arguments[0]));
        return card ? [...card.querySelectorAll('tr')].slice(1).map(tr => [...tr.querySelectorAll('td')].slice(0, 4).map(td => td.textContent.trim()))
          .map(cells => [cells[0], cells[1], cells[3]]) : null;""", head)


def outline_sub(editor, title):
    return editor.js("""const item = [...document.querySelectorAll('#outline .outline-item')].find(b => b.querySelector('.title > span').textContent.trim() === arguments[0]);
        return item?.querySelector('.sub')?.textContent ?? null;""", title)


def titles(editor):
    """[text, title] of each worded value with a title in the action and condition rows."""
    return editor.js("return [...document.querySelectorAll('#main li.row .words [title], #main li.row .words[title]')].map(e => [e.textContent, e.title])")


def variables_page(editor):
    editor.outline('Global and player variables')
    time.sleep(0.2)
    heads = card_heads(editor)
    checks.equal('a table for each kind', heads[:3], ['GLOBAL (2)', 'PLAYER (0)', 'TEAM (2)'])
    note = editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head').firstChild.textContent.startsWith('TEAM'));
        return card?.querySelector('.card-note')?.textContent ?? null;""")
    checks.equal('the team table says what one is', note, "A value for each team: Team 1's and Team 2's, in one global variable")
    checks.equal('its rows, with a starting value for each team', table_rows(editor, 'TEAM'), [['score', 'Number', '—'], ['lives', 'Number', '3, for each team']])
    checks.equal('the outline counts them', outline_sub(editor, 'Global and player variables'), '2 global · 0 player · 2 team')
    tools = editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head').firstChild.textContent.startsWith('TEAM'));
        return [...card.querySelectorAll('tr')].slice(1).map(tr => [...tr.querySelectorAll('.row-tools button')].map(b => b.textContent));""")
    checks.equal('no Tags: a team variable has none', tools, [['Rename', 'Uses'], ['Rename', 'Uses']])


def add_team_variable(editor):
    editor.outline('Global and player variables')
    before = editor.text()
    editor.click_button('+ Add team variable')
    editor.wait_dialog()
    message = editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")
    checks.check('the dialog says what a team variable is', 'A team variable has a value for each team, kept in one global variable' in message, message)
    editor.set_field('name', 'score')
    editor.set_field('type', 'Number')
    editor.dialog_ok()
    checks.equal('a name that is taken', editor.dialog_problem(), 'There is a variable called score already.')
    editor.set_field('name', 'kills')
    editor.dialog_ok()
    editor.settle()
    checks.check('after the other team variables', 'teamvar Number lives = 3;\nteamvar Number kills;\nglobalvar Number total;' in editor.text(), editor.text()[:200])
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('the table has it', [row[0] for row in table_rows(editor, 'TEAM')], ['score', 'lives', 'kills'])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def wording(editor):
    editor.outline('Start')
    checks.equal('a team written out is its place; any other is worked out', editor.rows(), [
        'Set Global Variable At Index(score, 0, 0)',
        'Set Global Variable At Index(score, 1, 0)',
        'Set Global Variable(winner, Team 2)',
        'Set Global Variable(total, Global.score[0] + Global.score[Global.winner == Team 2])',
    ])
    hover = "score is a team variable: one global variable, with Team 1's value at 0 and Team 2's at 1 (another team, as in a mode without teams, reads Team 1's)"
    checks.contains('the hover says what a team variable is', titles(editor), ['Set Global Variable At Index(score, 0, 0)', hover])
    checks.contains('a read too', titles(editor), ['Global.score[0]', hover])
    editor.outline('Scored')
    checks.equal("alone, in a rule for each player, the event player's team's", editor.rows(), [
        'Modify Global Variable At Index(score, Team Of(Event Player) == Team 2, Add, 1)',
        'Modify Global Variable At Index(lives, Team Of(Event Player) == Team 2, Subtract, 1)',
    ])
    editor.outline('Won')
    checks.equal('in a condition', editor.condition_rows(), ['Global.score[0]  >=  10'])


def picker(editor):
    # The compile of the file as it is now (the names it knows come from it too).
    editor.errors()
    editor.outline('Scored')
    before = editor.text()
    editor.open_picker('+ Add action')
    entries = editor.picker_groups().get('Team variables')
    checks.equal("each team variable: a team's, and the event player's team's", entries, [
        'Team.Team1.lives = Number', "lives = Number (the event player's team)", "lives += Number (the event player's team)",
        'Team.Team1.score = Number', "score = Number (the event player's team)", "score += Number (the event player's team)"])
    editor.hover_entry('Team.Team1.score = Number')
    doc = editor.picker_doc()
    checks.check('its help says what it is and what to change', 'score is a team variable: a value for each team' in doc
                 and 'Change Team.Team1 to the team: Team.Team2, TeamOf(EventPlayer()), or a Team variable.' in doc, doc)
    editor.pick("score += Number (the event player's team)")
    editor.js("""const box = document.querySelector('#main textarea.inline-edit');
        if (box) box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));""")
    editor.settle()
    checks.check('it adds the change', '    score += 1;\n}' in editor.text(), editor.text()[200:500])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Start')
    editor.open_picker('+ Add action')
    checks.equal("a global rule has no event player's team", editor.picker_groups().get('Team variables'), ['Team.Team1.lives = Number', 'Team.Team1.score = Number'])
    editor.close_picker()
    editor.outline('Won')
    editor.open_picker('+ Add condition')
    checks.equal('conditions compare a team\'s', editor.picker_groups().get('Team variables'), ['Team.Team1.lives == Number', 'Team.Team1.score == Number'])
    editor.close_picker()


def main():
    folder = write_project('teams-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            checks.equal('the test mode compiles', editor.errors(), [])
            for label, group in [('variables page', variables_page), ('add team variable', add_team_variable), ('wording', wording), ('picker', picker)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'teams-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
