"""The editor and the OSTW library's collections (List, Queue, Set, Dictionary): their wording, help, picker
entries, the Variables page and "+ Add … variable". Run: python3 test_collections.py (it starts the test server
itself, on copies of its projects in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """import "!OSTW library/library.ostw";

globalvar Queue<Vector> spawns;
globalvar Dictionary<Player, Number> kills;
globalvar Set<Player> ready;
globalvar Number round;
playervar List<Number> scores;
playervar Vector target;

class Zombie
{
    public Queue<Vector> Path;

    public void Walk()
    {
        Path.Add(Vector(0, 0, 0));
        this.Path.RemoveNext();
    }
}

rule: "Collections" Event.OngoingPlayer
{
    Queue<Player> waiting;
    spawns.Add(Vector(1, 2, 3));
    spawns.TakeNext(EventPlayer().target);
    SmallMessage(AllPlayers(), spawns.Count);
    EventPlayer().scores.Add(5);
    scores.Insert(0, 7);
    kills.Set(EventPlayer(), kills.ValueOf(EventPlayer()) + 1);
    waiting.Add(EventPlayer());
    if (ready.Contains(EventPlayer()))
    {
        ready.Remove(EventPlayer());
    }
    Zombie zombie = new Zombie();
    zombie.Path.Add(PositionOf(EventPlayer()));
    define fallback = kills.ValueOf(EventPlayer(), -1);
}

rule: "Game"
{
    spawns.Clear();
}
"""

# A mode without the library, with a Queue of its own.
PLAIN = """// A mode without the library.
globalvar Number round;

struct Queue<T>
{
    public T Front;
}

globalvar Queue<Number> line = {Front: 0};

rule: "Plain"
{
    round = 1;
}
"""

# A mode with no import and no variables yet.
EMPTY = """rule: "Start"
{
    Wait(1);
}
"""

checks = Checks('collections')


def wording(editor):
    editor.outline('Collections')
    checks.equal('rule rows read like workshop actions', editor.rows(), [
        'Define waiting (Queue of Player)',
        'Add To Queue(Global.spawns, Vector(1, 2, 3))',
        'Take Next From Queue(Global.spawns, Event Player.target)',
        'Small Message(All Players(All Teams), Count Of(Global.spawns))',
        'Add To List(Event Player.scores, 5)',
        'Insert Into List(Event Player.scores, 0, 7)',
        'Set Dictionary Value(Global.kills, Event Player, Value In Dictionary(Global.kills, Event Player) + 1)',
        'Add To Queue(waiting, Event Player)',
        'If(Set Contains(Global.ready, Event Player))',
        'Remove From Set(Global.ready, Event Player)',
        'End',
        'Define zombie = new Zombie()',
        'Add To Queue(zombie.Path, Position Of(Event Player))',
        'Define fallback = Value In Dictionary Or Default(Global.kills, Event Player, -1)',
    ])
    editor.outline('Game')
    checks.equal('a global rule', editor.rows(), ['Clear Queue(Global.spawns)'])
    # A class's own field, in its method, plain and through this.
    editor.outline('Zombie')
    checks.equal('a class field says what it holds', editor.js("return [...document.querySelectorAll('#main .w-type')].map(e => e.textContent)")[:1], ['Queue of Vector'])
    editor.js("""const row = [...document.querySelectorAll('#main li.row')].find(r => r.querySelector('.w-fn')?.textContent === 'Walk');
        [...row.querySelectorAll('button')].find(b => b.textContent === 'Open').click();""")
    time.sleep(0.2)
    checks.equal('a class method uses its field', editor.rows(), ['Add To Queue(Path, Vector(0, 0, 0))', 'Remove Next From Queue(this.Path)'])


def help_panel(editor):
    editor.outline('Collections')
    editor.click_row('Take Next From Queue(Global.spawns, Event Player.target)')
    shown = editor.help()
    checks.equal('help names the action', shown['name'], 'Take Next From Queue')
    checks.check('help says what it does', 'Takes the next value out of the queue' in (shown['doc'] or ''), shown)
    checks.equal('help lists the queue and the variable', [param.split(':')[0] for param in shown['params']], ['Queue', 'Into'])
    checks.check('help says what the queue holds', 'Queue of Vector' in shown['params'][0], shown['params'])
    editor.click_row('Define fallback = Value In Dictionary Or Default(Global.kills, Event Player, -1)')
    checks.equal('a value inside a define has no help of its own', editor.help()['name'], None)
    editor.click_row('Add To Queue(waiting, Event Player)')
    shown = editor.help()
    checks.equal('help for a local queue', shown['name'], 'Add To Queue')
    checks.check('help says the local queue holds players', 'Queue of Player' in shown['params'][0], shown['params'])


def variables_page(editor):
    editor.outline('Global and player variables')
    rows = editor.js("""return [...document.querySelectorAll('#main tr')].filter(tr => tr.querySelector('td'))
        .map(tr => [...tr.children].slice(0, 4).map(td => [...td.childNodes].filter(node => !node.classList?.contains('dead-tag')).map(node => node.textContent).join('')));""")
    checks.equal('variables say what they hold', rows, [
        ['spawns', 'Queue of Vector', '', 'Empty'],
        ['kills', 'Dictionary from Player to Number', '', 'Empty'],
        ['ready', 'Set of Player', '', 'Empty'],
        ['round', 'Number', '', '—'],
        ['scores', 'List of Number', '', 'Empty'],
        ['target', 'Vector', '', '—'],
    ])
    titles = editor.js("return [...document.querySelectorAll('#main tr td:nth-child(2)')].map(td => td.title)")
    checks.equal('the type as code is the tooltip', titles[:3], ['Queue<Vector>', 'Dictionary<Player, Number>', 'Set<Player>'])


def picker_actions(editor):
    editor.outline('Collections')
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    entries = groups.get('Collections', [])
    # Objects: the queries of the project's classes (test_queries.py).
    checks.equal('picker groups', list(groups), ['Control', 'Objects', 'Collections', 'Maps', 'Checks', 'Actions'])
    for name in ['Add To Queue (Global.spawns)', 'Take Next From Queue (Global.spawns)', 'Set Dictionary Value (Global.kills)',
                 'Remove From Dictionary (Global.kills)', 'Add To Set (Global.ready)', 'Insert Into List (Event Player.scores)',
                 'Add To Queue (waiting)', 'Clear Queue (waiting)']:
        checks.contains('picker offers ' + name, entries, name)
    checks.lacks('values are not actions', entries, 'Count Of (Global.spawns)')
    checks.equal('locals first', entries[0], 'Add To Queue (waiting)')
    editor.picker_search('take next')
    checks.equal('search finds it', editor.picker_groups().get('Collections'), ['Take Next From Queue (waiting)', 'Take Next From Queue (Global.spawns)'])
    editor.hover_entry('Take Next From Queue (Global.spawns)')
    checks.check('its doc', 'puts it in a variable' in editor.picker_doc() and 'Queue of Vector' in editor.picker_doc(), editor.picker_doc())
    checks.check('no stray null under the doc', not editor.picker_doc().endswith('null'), editor.picker_doc())
    before = editor.text()
    editor.pick('Take Next From Queue (Global.spawns)')
    checks.check('picks a variable of the queue\'s type', 'spawns.TakeNext(target);' in editor.text(), editor.text())
    checks.contains('its row', editor.rows(), 'Take Next From Queue(Global.spawns, Event Player.target)')
    editor.undo()
    checks.equal('undo takes it back', editor.text(), before)

    # Without a variable of the type to take into, the row opens to be finished.
    editor.open_picker('+ Add action')
    editor.pick('Take Next From Queue (waiting)')
    checks.check('a placeholder to replace', 'waiting.TakeNext(variableName);' in editor.text(), editor.text())
    checks.check('the row opens as code', editor.js("return !!document.querySelector('#main textarea.inline-edit')"))
    editor.js("const box = document.querySelector('#main textarea.inline-edit'); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));")
    editor.undo()

    editor.open_picker('+ Add action')
    editor.pick('Set Dictionary Value (Global.kills)')
    checks.check('a dictionary entry with placeholders', 'kills.Set(EventPlayer(), 0);' in editor.text(), editor.text())
    checks.contains('its row', editor.rows(), 'Set Dictionary Value(Global.kills, Event Player, 0)')
    editor.undo()
    checks.equal('back to the start', editor.text(), before)

    # A global rule has no event player: no player variables.
    editor.outline('Game')
    editor.open_picker('+ Add action')
    entries = editor.picker_groups().get('Collections', [])
    checks.contains('a global rule offers globals', entries, 'Clear Queue (Global.spawns)')
    checks.check('a global rule offers no player variables', not any('Event Player.' in entry for entry in entries), entries)
    editor.close_picker()


def picker_conditions(editor):
    editor.outline('Collections')
    before = editor.text()
    editor.open_picker('+ Add condition')
    entries = editor.picker_groups().get('Collections', [])
    for name in ['Is Empty (Global.spawns)', 'Count Of (Event Player.scores)', 'Dictionary Has Key (Global.kills)',
                 'Value In Dictionary Or Default (Global.kills)', 'Next In Queue (waiting)']:
        checks.contains('conditions offer ' + name, entries, name)
    checks.lacks('actions are not values', entries, 'Add To Queue (Global.spawns)')
    editor.pick('Is Empty (Global.spawns)')
    checks.check('a true-or-false value is the condition', 'spawns.IsEmpty' in editor.text() and 'spawns.IsEmpty ==' not in editor.text(), editor.text())
    checks.equal('its row', editor.condition_rows(), ['Is Empty(Global.spawns)  ==  True'])
    editor.open_picker('+ Add condition')
    editor.pick('Count Of (Event Player.scores)')
    checks.equal('a number is compared', editor.condition_rows(), ['Is Empty(Global.spawns)  ==  True', 'Count Of(Event Player.scores)  ==  0'])
    editor.click_row('Count Of(Event Player.scores)  ==  0', '#main section.conditions li.row')
    checks.equal('a condition\'s help', editor.help()['name'], 'Count Of')
    editor.undo()
    editor.undo()
    checks.equal('undo takes the conditions back', editor.text(), before)


def add_variables(editor):
    editor.outline('Global and player variables')
    before = editor.text()
    editor.click_button('+ Add global variable')
    editor.wait_dialog()
    checks.equal('one value at first', editor.field('holds')['value'], '')
    checks.equal('its type label', editor.field('type')['label'], 'Type')
    checks.check('no value type for one value', editor.field('valueType')['hidden'])
    checks.contains('arrays offered for one value', editor.field('type')['options'], 'Number[]')
    editor.set_field('holds', 'Queue')
    checks.equal('a queue\'s type label', editor.field('type')['label'], 'Type of its values')
    checks.check('no value type for a queue', editor.field('valueType')['hidden'])
    checks.contains('arrays offered for a queue (each kept as one value)', editor.field('type')['options'], 'Vector[]')
    checks.contains('classes offered for a queue', editor.field('type')['options'], 'Zombie')
    editor.set_field('holds', 'Dictionary')
    checks.equal('a dictionary\'s key label', editor.field('type')['label'], 'Key type')
    checks.check('a dictionary has a value type', not editor.field('valueType')['hidden'])
    editor.set_field('holds', 'Queue')

    editor.set_field('name', 'spawns')
    editor.set_field('type', 'Vector')
    editor.dialog_ok()
    checks.equal('a name in use is refused', editor.dialog_problem(), 'There is a variable called spawns already.')
    editor.set_field('name', 'paths')
    editor.set_field('type', 'Queue<Number>')
    editor.dialog_ok()
    checks.check('collections in collections are refused', 'other collections' in (editor.dialog_problem() or ''), editor.dialog_problem())
    editor.set_field('type', 'Vector')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')")
    editor.settle()
    text = editor.text()
    checks.check('the queue is declared after the last global',
                 'globalvar Number round;\nglobalvar Queue<Vector> paths;\nplayervar List<Number> scores;' in text, text[:400])
    checks.equal('the library is imported already: no new import', text.count('import '), 1)
    checks.check('it says what it added', 'Added paths, a Queue of Vector.' in (editor.toast() or ''), editor.toast())
    rows = editor.js("return [...document.querySelectorAll('#main tr')].map(tr => [...tr.children].slice(0, 4).map(td => td.textContent).join(' | '))")
    checks.contains('the page shows it', rows, 'paths | Queue of Vector |  | Empty')

    editor.click_button('+ Add player variable')
    editor.wait_dialog()
    editor.set_field('name', 'damage')
    editor.set_field('holds', 'Dictionary')
    editor.set_field('type', 'Player')
    editor.set_field('valueType', 'List<Number>[]')
    editor.dialog_ok()
    checks.check('arrays of collections are refused', (editor.dialog_problem() or '').startswith('Value type: a collection cannot hold'), editor.dialog_problem())
    editor.set_field('valueType', 'Number')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')")
    editor.settle()
    checks.check('the dictionary is declared after the last player variable',
                 'playervar Vector target;\nplayervar Dictionary<Player, Number> damage;\n' in editor.text(), editor.text()[:500])

    editor.click_button('+ Add global variable')
    editor.wait_dialog()
    editor.set_field('name', 'routes')
    editor.set_field('holds', 'List')
    editor.set_field('type', 'Vector[]')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')")
    editor.settle()
    checks.check('a list of arrays', 'globalvar List<Vector[]> routes;\n' in editor.text(), editor.text()[:500])

    editor.click_button('+ Add global variable')
    editor.wait_dialog()
    editor.set_field('name', 'anything')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')")
    editor.settle()
    checks.check('one value of any type is define', 'globalvar define anything;\n' in editor.text(), editor.text()[:500])
    editor.click_button('+ Add global variable')
    editor.wait_dialog()
    editor.set_field('name', 'wave')
    editor.set_field('type', 'Number')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')")
    editor.settle()
    checks.check('one value of a type', 'globalvar Number wave;\n' in editor.text(), editor.text()[:500])
    checks.equal('no problems', editor.js("return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'error').map(d => d.message)"), [])
    for _ in range(5):
        editor.undo()
    checks.equal('undo takes the five back', editor.text(), before)


def plain_project(editor):
    # The project's own Queue is not the library's: it is shown as written and cannot be added as a collection.
    editor.outline('Global and player variables')
    rows = editor.js("return [...document.querySelectorAll('#main tr')].filter(tr => tr.querySelector('td')).map(tr => tr.children[1].textContent)")
    checks.equal('a Queue of the project\'s own is shown as written', rows, ['Number', 'Queue<Number>'])
    editor.click_button('+ Add global variable')
    editor.wait_dialog()
    editor.set_field('name', 'waiting')
    editor.set_field('holds', 'Queue')
    editor.set_field('type', 'Number')
    editor.dialog_ok()
    checks.check('the library\'s Queue cannot be used by that name', 'declares a Queue type of its own' in (editor.dialog_problem() or ''), editor.dialog_problem())

    # A struct cannot be held: the dialog says so before the compiler would.
    editor.set_field('holds', 'List')
    editor.set_field('type', 'Queue<Number>')
    editor.dialog_ok()
    checks.check('the project\'s own Queue is a struct: refused', 'Queue is a struct' in (editor.dialog_problem() or ''), editor.dialog_problem())

    # A list needs the library: with no import yet, it goes at the top of the file.
    editor.set_field('type', 'String')
    editor.set_field('name', 'names')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    text = editor.text()
    checks.check('the import is added', text.startswith('import "!OSTW library/collections/collections.ostw";\n\n// A mode without the library.'), text[:200])
    checks.check('and the list', 'globalvar Queue<Number> line = {Front: 0};\nglobalvar List<String> names;\n' in text, text)
    checks.check('it says it imported them', 'import of the OSTW library’s collections' in (editor.toast() or ''), editor.toast())
    checks.equal('the mode compiles', editor.js("return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'error').map(d => d.message)"), [])
    editor.undo()
    checks.equal('one undo takes back both lines', editor.text(), PLAIN)


def empty_project(editor):
    editor.outline('Global and player variables')
    editor.click_button('+ Add player variable')
    editor.wait_dialog()
    editor.set_field('name', 'visited')
    editor.set_field('holds', 'Set')
    editor.set_field('type', 'Vector')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    checks.equal('a file with no imports or variables', editor.text(),
                 'import "!OSTW library/collections/collections.ostw";\n\nplayervar Set<Vector> visited;\n' + EMPTY)
    checks.equal('it compiles', editor.js("return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'error').map(d => d.message)"), [])
    editor.outline('Start')
    editor.open_picker('+ Add action')
    entries = editor.picker_groups().get('Collections', [])
    checks.check('a global rule offers no player collection', not entries, entries)
    editor.close_picker()


def main():
    main_folder = write_project('collections-main', {'main.ostw': MAIN})
    plain_folder = write_project('collections-plain', {'main.ostw': PLAIN})
    empty_folder = write_project('collections-empty', {'main.ostw': EMPTY})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(main_folder))
            checks.equal('the test mode compiles', editor.js("return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'error').map(d => d.message)"), [])
            for label, group in [('wording', wording), ('help', help_panel), ('variables page', variables_page),
                                 ('picker actions', picker_actions), ('picker conditions', picker_conditions), ('add variables', add_variables)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors (main)', editor.fatal(), None)
            editor.open(*restart_server(plain_folder))
            checks.run('plain project', lambda: plain_project(editor))
            editor.open(*restart_server(empty_folder))
            checks.run('empty project', lambda: empty_project(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'collections-last.png'))
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
