"""The editor and rule templates (for … in [list], RuleTemplates.cs): the outline's count of the rules a template makes,
the MADE FOR EACH card (the rule made for each value, its values worded, + Add value, Edit, move and Delete, a macro's
list), the names in the rows, the Team and Player drop-downs offering those of a type they take, "For each…", which
makes a rule a template, and the picker's "This rule's values". Run: python3 test_templates.py (it starts the test
server itself, on a copy of its project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """playervar Number money = 1000;
globalvar Number total;
Button[] Buttons: [Button.Ability1, Button.Interact];

rule: "Buy {hero}" for (hero, spot, price) in [
    (Hero.Ana, Vector(10, 0, 5), 500),
    (Hero.Mercy, Vector(-4, 0, 12), 750)
]
Event.OngoingPlayer
if (DistanceBetween(EventPlayer(), spot) < 2)
if (EventPlayer().money >= price)
{
    EventPlayer().money -= price;
    ForcePlayerHero(EventPlayer(), hero);
}

rule: "Pressed" for button in Buttons
Event.OngoingPlayer
if (IsButtonHeld(EventPlayer(), button))
{
    total += 1;
}

rule: "Team {team}" for team in [Team.Team1, Team.Team2]
Team.team
{
    total += 2;
}

rule: "Plain"
{
    total = 0;
}
"""

checks = Checks('templates')

NOTE = ("A rule is made for each value of the list as the code compiles, as if each were written by hand: hero, spot and price are each "
        "rule's own, written in where its conditions and actions use them. {hero} in the rule's name is replaced by its value; with no {…}, "
        "the first value is added after the name.")


def outline_items(editor):
    """[title, tag, sub] of each rule in the outline."""
    return editor.js("""return [...document.querySelectorAll('#outline .outline-item')].map(b => [b.querySelector('.title > span').textContent,
        b.querySelector('.kind-tag')?.textContent ?? null, b.querySelector('.sub')?.textContent ?? null]).slice(0, 4);""")


def card(editor):
    """The MADE FOR EACH card: its head, its note(s), its rows' cells, their messages, and its buttons."""
    return editor.js("""const card = document.querySelector('#main section.template');
        return card && { head: card.querySelector('.card-head').textContent,
          notes: [...card.querySelectorAll(':scope > .template-note')].map(p => p.textContent),
          rows: [...card.querySelectorAll('li.row')].map(li => [...li.querySelectorAll('.enum-name, .template-value')].map(cell => cell.textContent)),
          titles: [...card.querySelectorAll('li.row')].map(li => [...li.querySelectorAll('.template-value')].map(cell => cell.title)),
          messages: [...card.querySelectorAll('.message')].map(m => m.textContent),
          errors: [...card.querySelectorAll('li.row')].map(li => li.classList.contains('has-error')),
          tools: [...card.querySelectorAll('li.row')].map(li => [...li.querySelectorAll('.tools button')].map(b => b.textContent + (b.disabled ? ' (off)' : ''))),
          empty: card.querySelector('.empty-note')?.textContent ?? null,
          add: !!card.querySelector('button.add-row') };""")


def row_tool(editor, row, label):
    editor.js("""const li = document.querySelectorAll('#main section.template li.row')[arguments[0]];
        [...li.querySelectorAll('.tools button')].find(b => b.textContent === arguments[1]).click();""", row, label)
    time.sleep(0.2)


def save(editor):
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()


def undo(editor, before):
    editor.undo()
    checks.equal('undo', editor.text(), before)
    checks.equal('it compiles again', editor.errors(), [])


def outline(editor):
    checks.equal('the outline counts the rules each template makes', outline_items(editor), [
        ['Buy {hero}', '2 rules', 'Ongoing - Each Player'],
        ['Pressed', '2 rules', 'Ongoing - Each Player'],
        ['Team {team}', '2 rules', "Ongoing - Each Player · each rule's team"],
        ['Plain', None, 'Ongoing - Global']])


def made_for_each(editor):
    editor.outline('Buy {hero}')
    found = card(editor)
    checks.equal('the card counts the rules and names its columns', found['head'], 'MADE FOR EACH (2)Rule made · hero · spot · price')
    checks.equal('it says what a template is', found['notes'], [NOTE])
    checks.equal('a row for each value: the rule made, and its values worded', found['rows'], [
        ['Buy Ana', 'Ana', 'Vector(10, 0, 5)', '500'],
        ['Buy Mercy', 'Mercy', 'Vector(-4, 0, 12)', '750']])
    checks.equal('each value\'s title is its code', found['titles'], [['Hero.Ana', 'Vector(10, 0, 5)', '500'], ['Hero.Mercy', 'Vector(-4, 0, 12)', '750']])
    checks.equal('its tools', found['tools'], [['Edit', '↑ (off)', '↓', 'Delete'], ['Edit', '↑', '↓ (off)', 'Delete']])
    checks.check('values written in the rule can be added', found['add'])

    checks.equal('the names in the conditions', editor.condition_rows(),
                 ['Distance Between(Event Player, spot)  <  2', 'Event Player.money  >=  price'])
    checks.equal('and in the actions', editor.rows(), ['Modify Player Variable(Event Player, money, Subtract, price)',
                                                       'Start Forcing Player To Be Hero(Event Player, hero)'])


def add_a_value(editor):
    editor.outline('Buy {hero}')
    before = editor.text()
    editor.click_button('+ Add value')
    editor.wait_dialog()
    checks.equal('a box for each name, with its type\'s starting value', [
        [editor.field(key)['label'], editor.js("return document.querySelector(`dialog.ask-dialog [data-key='${arguments[0]}']`).placeholder", key)]
        for key in ['v0', 'v1', 'v2']], [['hero', 'Hero.Ana'], ['spot', 'Vector(0, 0, 0)'], ['price', '0']])
    editor.set_field('v0', 'Hero.Reinhardt')
    editor.set_field('v1', 'Vector(1, 2, 3)')
    editor.dialog_ok()
    checks.equal('each box needs a value', editor.dialog_problem(), 'Write a value in each box.')
    editor.set_field('v2', '300')
    save(editor)
    checks.equal('it goes on its own line after the last', editor.text(), before.replace(
        '    (Hero.Mercy, Vector(-4, 0, 12), 750)\n]', '    (Hero.Mercy, Vector(-4, 0, 12), 750),\n    (Hero.Reinhardt, Vector(1, 2, 3), 300)\n]'))
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('a rule is made for it', card(editor)['rows'][-1], ['Buy Reinhardt', 'Reinhardt', 'Vector(1, 2, 3)', '300'])
    checks.equal('the outline counts it', outline_items(editor)[0][1], '3 rules')
    undo(editor, before)


def edit_move_delete(editor):
    editor.outline('Buy {hero}')
    before = editor.text()
    row_tool(editor, 0, 'Edit')
    editor.wait_dialog()
    checks.equal('Edit fills the boxes with the value\'s parts', [editor.field(key)['value'] for key in ['v0', 'v1', 'v2']],
                 ['Hero.Ana', 'Vector(10, 0, 5)', '500'])
    editor.set_field('v2', '450')
    save(editor)
    checks.equal('it changes the value', editor.text(), before.replace('(Hero.Ana, Vector(10, 0, 5), 500)', '(Hero.Ana, Vector(10, 0, 5), 450)'))
    checks.equal('the row shows it', card(editor)['rows'][0], ['Buy Ana', 'Ana', 'Vector(10, 0, 5)', '450'])
    undo(editor, before)

    row_tool(editor, 0, '↓')
    editor.settle()
    checks.equal('↓ swaps two values, and the rules made', editor.text(), before.replace(
        '(Hero.Ana, Vector(10, 0, 5), 500),\n    (Hero.Mercy, Vector(-4, 0, 12), 750)', '(Hero.Mercy, Vector(-4, 0, 12), 750),\n    (Hero.Ana, Vector(10, 0, 5), 500)'))
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('the rows follow', [row[0] for row in card(editor)['rows']], ['Buy Mercy', 'Buy Ana'])
    undo(editor, before)

    row_tool(editor, 1, 'Delete')
    editor.settle()
    checks.equal('Delete takes the value away with its comma and line', editor.text(),
                 before.replace('(Hero.Ana, Vector(10, 0, 5), 500),\n    (Hero.Mercy, Vector(-4, 0, 12), 750)\n', '(Hero.Ana, Vector(10, 0, 5), 500)\n'))
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('one rule is left', [row[0] for row in card(editor)['rows']], ['Buy Ana'])
    undo(editor, before)

    # A value of the wrong type: its row says so.
    row_tool(editor, 1, 'Edit')
    editor.wait_dialog()
    editor.set_field('v2', '"free"')
    save(editor)
    editor.errors()
    editor.settle()
    found = card(editor)
    checks.equal('the row of a value with a problem shows it', [found['errors'], len(found['messages']) > 0], [[False, True], True])
    undo(editor, before)


def macro_list(editor):
    editor.outline('Pressed')
    found = card(editor)
    checks.equal('a macro\'s list: the rules made, from the compile', found['rows'], [['Pressed Ability 1'], ['Pressed Interact']])
    checks.equal('its values are changed where the macro is', found['notes'][-1], "The values are those of the macro Buttons: change them where it is declared.")
    checks.check('nothing to add here', not found['add'])
    checks.equal('the name in a condition', editor.condition_rows(), ['Is Button Held(Event Player, button)  ==  True'])


def settings(editor):
    offered = """return [...document.querySelectorAll('#main .settings-row select')].map(select =>
        [...select.options].filter(option => option.textContent.startsWith("Each rule's")).map(option => option.textContent));"""
    editor.outline('Buy {hero}')
    checks.equal('each drop-down offers the names it can take: Player heroes and numbers, Team none of these', editor.js(offered),
                 [[], [], ["Each rule's hero", "Each rule's price"]])
    editor.outline('Team {team}')
    before = editor.text()
    selects = editor.js("""return [...document.querySelectorAll('#main .settings-row select')].map(select => [select.value,
        [...select.options].filter(option => option.value === 'team').map(option => option.textContent)]);""")
    checks.equal('the Team drop-down offers the template\'s team, and Player doesn\'t', selects,
                 [['OngoingPlayer', []], ['team', ["Each rule's team"]], ['All', []]])
    editor.js("""const select = document.querySelectorAll('#main .settings-row select')[1];
        select.value = 'Team1'; select.dispatchEvent(new Event('change'));""")
    editor.settle()
    checks.equal('choosing a team writes it', editor.text(), before.replace('Team.team\n', 'Team.Team1\n'))
    checks.equal('it compiles', editor.errors(), [])
    editor.js("""const select = document.querySelectorAll('#main .settings-row select')[1];
        select.value = 'team'; select.dispatchEvent(new Event('change'));""")
    editor.settle()
    checks.equal('choosing the name writes it back', editor.text(), before)
    checks.equal('the rules made in the card', [row[0] for row in card(editor)['rows']], ['Team Team 1', 'Team Team 2'])


def make_for_each(editor):
    editor.outline('Plain')
    before = editor.text()
    checks.check('a plain rule has no card', card(editor) is None)
    editor.click_button('For each…')
    editor.wait_dialog()
    for names, problem in [('1x', "1x can't be a name: use letters, digits and _, starting with a letter."),
                           ('hero, hero', 'hero is given twice.'),
                           ('for', 'for is a word of the language: choose another name.'),
                           ('hero,', 'Give a name, or several with commas between them: hero, price.')]:
        editor.set_field('names', names)
        editor.dialog_ok()
        checks.equal(f'"{names}" is refused', editor.dialog_problem(), problem)
    editor.set_field('names', 'amount')
    save(editor)
    checks.equal('it writes the head after the name, with an empty list', editor.text(), before.replace('rule: "Plain"\n', 'rule: "Plain" for amount in []\n'))
    checks.equal('it says what to do next', editor.toast(),
                 "Add a value for each rule to make: each gives amount. Write {amount} in the rule's name to name each rule by its own.")
    editor.errors()
    editor.settle()
    found = card(editor)
    checks.equal('the card: no values, and the warning', [found['head'], found['empty'], found['messages']],
                 ['MADE FOR EACH (0)Rule made · amount', 'No values yet, so the template makes no rules.', ['The list is empty, so this template makes no rules']])
    editor.click_button('+ Add value')
    editor.wait_dialog()
    checks.equal('one box when there is one name', editor.field('v0')['label'], None)
    editor.set_field('v0', '5')
    save(editor)
    checks.equal('the first value goes between the brackets', editor.text(), before.replace('rule: "Plain"\n', 'rule: "Plain" for amount in [5]\n'))
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('the rule made', card(editor)['rows'], [['Plain 5', '5']])
    checks.equal('the outline counts it', outline_items(editor)[3][:2], ['Plain', '1 rule'])

    editor.click_button('+ Add value')
    editor.wait_dialog()
    editor.set_field('v0', '7')
    save(editor)
    checks.equal('a second goes after it on the line', editor.text(), before.replace('rule: "Plain"\n', 'rule: "Plain" for amount in [5, 7]\n'))
    editor.undo()
    editor.undo()
    undo(editor, before)

    # Several names: the values are tuples.
    editor.click_button('For each…')
    editor.wait_dialog()
    editor.set_field('names', 'hero, price')
    save(editor)
    checks.equal('several names are taken apart', editor.text(), before.replace('rule: "Plain"\n', 'rule: "Plain" for (hero, price) in []\n'))
    editor.errors()
    editor.click_button('+ Add value')
    editor.wait_dialog()
    editor.set_field('v0', 'Hero.Ana')
    editor.set_field('v1', '500')
    save(editor)
    checks.equal('a value is a tuple', editor.text(), before.replace('rule: "Plain"\n', 'rule: "Plain" for (hero, price) in [(Hero.Ana, 500)]\n'))
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('the rule made', card(editor)['rows'], [['Plain Ana', 'Ana', '500']])
    editor.undo()
    undo(editor, before)


def picker(editor):
    editor.outline('Buy {hero}')
    before = editor.text()
    editor.open_picker('+ Add condition')
    checks.equal("the picker's conditions with the names", editor.picker_groups().get("This rule's values"), [
        'Hero Of(Event Player) == hero', 'Hero Of(Event Player) != hero', 'hero == Hero',
        'Distance Between(Event Player, spot) < 2', 'spot == Vector', 'price == Number'])
    editor.hover_entry('Hero Of(Event Player) != hero')
    checks.equal('its doc', editor.picker_doc().endswith("hero is this rule's own value from the template's list: each rule made has its own, "
                                                         "written in where the rule uses hero. True while the event player doesn't play it."), True)
    editor.pick('Hero Of(Event Player) != hero')
    checks.equal('it is a condition', editor.condition_rows()[-1], 'Hero Of(Event Player)  !=  hero')
    checks.check('written with the name', 'if (HeroOf(EventPlayer()) != hero)' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    undo(editor, before)

    editor.open_picker('+ Add action')
    checks.equal('and its actions', editor.picker_groups().get("This rule's values"), [
        'Start Forcing Player To Be Hero(Event Player, hero)', 'Teleport(Event Player, spot)'])
    editor.close_picker()

    editor.outline('Plain')
    editor.open_picker('+ Add condition')
    checks.check('a plain rule has none', "This rule's values" not in editor.picker_groups())
    editor.close_picker()


def main():
    folder = write_project('templates-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            checks.equal('the project compiles', editor.errors(), [])
            for label, group in [('outline', outline), ('made for each', made_for_each), ('add a value', add_a_value),
                                 ('edit, move and delete', edit_move_delete), ('a macro\'s list', macro_list), ('settings', settings),
                                 ('for each', make_for_each), ('picker', picker)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'templates-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
