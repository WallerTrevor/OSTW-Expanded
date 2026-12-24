"""The editor and entity queries (Parse/Types/Classes/EntityQueries.cs): Drone.All, Drone.Count and
Drone.Where(drone => drone.Health < 50), which every class and interface has, and arrays' Where, Map, Sort, Any and All.
The QUERIES card of a class's page and an interface's (code, words, what each gives, what a use costs, whose objects,
a member of the class's own that takes a name, the uses), the wording of queries and array functions on rows (All Drones,
Number Of Drones, Filtered Array(All Drones, Current Array Element.Health < 50)), their help, the picker's Objects
entries (actions and conditions, picked, compiled and undone), and the compiler's problems on the rows they are about.
Run: python3 test_queries.py (it starts the test server itself, on a copy of its project in the scratch folder, and stops
it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """class Drone
{
    public Number Health = 100;
    public Number Speed = 5;
}

class FastDrone : Drone { }

abstract class Shape { public Number Size; }
class Square : Shape { }

interface Damageable { void Hurt(Number amount); }
class Wall : Damageable
{
    public Number Cracks;
    public void Hurt(Number amount) { Cracks += 1; }
}

class Counter
{
    public static Number Count = 3;
}

class Box<T> { public T Value; }

namespace Fleet
{
    class Wing { public Number Span; }
}

globalvar Drone[] hurt;
globalvar Number[] numbers;
globalvar Number total;

rule: "Make"
{
    new Drone();
    new FastDrone();
    new Square();
    new Wall();
    new Fleet.Wing();
}

rule: "Queries"
{
    hurt = Drone.Where(drone => drone.Health < 50);
    total = Drone.Count;
    hurt = Drone.All;
    numbers = [1, 5, 9].Where(number => number > 3);
    numbers = numbers.Map((number, place) => number * place);
    numbers = numbers.SortedArray(number => -number);
    total = Fleet.Wing.Count;
}

rule: "Alarm"
if (Drone.Count > 2)
{
    total = Drone.All[0].Health;
}

rule: "Clean up"
if (Shape.Count > 0)
{
    foreach (Damageable thing in Damageable.All)
        thing.Hurt(1);
}
"""

# Mistakes, each with the start of the compiler's message, for the problems part.
MISTAKES = """class Drone { public Number Health = 100; }
class Box<T> { public T Value; }
globalvar Number[] numbers;
globalvar Drone[] list;
globalvar Number total;

rule: "Inner lambda"
{
    list = Drone.Where(drone => numbers.IsTrueForAny(number => number == drone.Health));
    numbers = numbers.Map((number, place) => numbers.Where(other => other > place).Length);
}

rule: "Setting"
{
    Drone.All = list;
    Drone.Count += 1;
    total = Box.Count;
}
"""

INNER_VALUE = ("drone can't be read inside this inner lambda: drone is the workshop's Current Array Element, and in here that is "
               "this array's value, not drone. Read drone outside the inner lambda (such as list.Contains(drone)), or use a loop")
INNER_INDEX = ("place can't be read inside this inner lambda: place is the workshop's Current Array Index, and in here that is "
               "this array's index, not place. Read place outside the inner lambda (such as list.Contains(place)), or use a loop")

checks = Checks('queries')


def heading(editor):
    return editor.js("return document.querySelector('#main h1')?.textContent ?? null")


def queries_card(editor):
    """The QUERIES card: [head, [(code · words, gives, about and cost, [buttons])], [notes]], or None."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith('QUERIES'));
        return card ? [card.querySelector('.card-head').firstChild.textContent,
          [...card.querySelectorAll('li.row')].map(row => [row.querySelector('.enum-name').textContent, row.querySelector('.member-type').textContent,
            row.querySelector('.enum-cells > .muted').textContent, [...row.querySelectorAll('button')].map(b => b.textContent)]),
          [...card.querySelectorAll('p')].map(p => p.textContent)] : null;""")


def card_heads(editor):
    return editor.js("return [...document.querySelectorAll('#main section.card .card-head')].map(head => head.firstChild.textContent)")


def query_button(editor, member, label):
    """Clicks a button of the QUERIES row of `member` (All, Count or Where)."""
    found = editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith('QUERIES'));
        const row = card && [...card.querySelectorAll('li.row')].find(r => r.querySelector('.w-code').textContent.split(/[.(]/)[1] === arguments[0]);
        const button = row && [...row.querySelectorAll('button')].find(b => b.textContent === arguments[1]);
        if (!button) return false; button.click(); return true;""", member, label)
    if not found:
        raise RuntimeError(f'no button {label} on the row {member}')
    time.sleep(0.3)


def uses_list(editor):
    return editor.js("""return [document.querySelector('#help h2')?.textContent ?? null,
        ...[...document.querySelectorAll('#help .use')].map(e => [e.querySelector('.text').textContent, e.querySelector('.where').textContent])]""")


def word_title(editor, words, text):
    """The hover of the first .w-fn span reading `text` in the row whose words are `words`."""
    return editor.js("""const row = [...document.querySelectorAll('#main li.row')].find(r => r.querySelector('.words')?.textContent === arguments[0]);
        const found = row && [...row.querySelectorAll('.words .w-fn')].find(e => e.textContent === arguments[1]);
        return found ? found.title : null;""", words, text)


def row_problems(editor, section='actions'):
    """[(row words, severity, message)] of the problems on the rows of a card (actions or conditions)."""
    return editor.js("""return [...document.querySelectorAll(`#main section.${arguments[0]} li.row .message`)]
        .map(m => [m.closest('li.row').querySelector('.words')?.textContent ?? null,
                   m.classList.contains('warning') ? 'warning' : m.classList.contains('error') ? 'error' : m.className, m.textContent]);""", section)


def escape_edit(editor):
    """Closes the row opened for editing after a pick, as it is."""
    checks.check('the row opens for editing', editor.js("return !!document.querySelector('#main textarea.inline-edit')"))
    editor.js("document.querySelector('#main textarea.inline-edit')?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))")
    time.sleep(0.2)
    editor.settle()


def open_rule(editor, name):
    editor.outline(name)
    editor.settle()


NOTE = ('They are worked out each time they are read, from the slots objects live in. A foreach over {0}.All or {0}.Where(…) works '
        'the list out once, so deleting them in the loop skips none.')


def cards(editor):
    checks.equal('the mode compiles', editor.errors(), [])

    editor.outline('Drone')
    checks.equal('a class: QUERIES, with each query as code and as words, what it gives, what a use costs, and its uses', queries_card(editor), [
        'QUERIES (3)',
        [['Drone.All  ·  All Drones', 'Drone[]', 'Every Drone that exists, in the order of their slots. 16 elements each use.', ['Uses (2)']],
         ['Drone.Count  ·  Number Of Drones', 'Number', 'How many there are. 12 elements each use.', ['Uses (2)']],
         ['Drone.Where(drone => drone.Health < 50)  ·  Filtered Array(All Drones, …)', 'Drone[]',
          "The ones the condition is true for, drone being each Drone. 17 elements and the condition's each use.", ['Uses (1)']]],
        ['They are the objects of Drones and FastDrones.', NOTE.format('Drone')]])

    editor.outline('FastDrone')
    found = queries_card(editor) or [None, [], []]
    checks.equal('a class that extends: its own, cheaper (one class ID)', [row[2] for row in found[1]], [
        'Every FastDrone that exists, in the order of their slots. 13 elements each use.', 'How many there are. 9 elements each use.',
        "The ones the condition is true for, fastDrone being each FastDrone. 14 elements and the condition's each use."])
    checks.equal("Where's example uses its parent's Number field", found[1][2][0] if len(found[1]) > 2 else None,
                 'FastDrone.Where(fastDrone => fastDrone.Health < 50)  ·  Filtered Array(All FastDrones, …)')
    checks.equal('only its own objects: no note of whose', found[2], [NOTE.format('FastDrone')])

    editor.outline('Shape')
    found = queries_card(editor) or [None, [], []]
    checks.equal('an abstract class: its objects are those of the classes that extend it', found[2], ['They are the objects of Squares.', NOTE.format('Shape')])
    checks.equal('and it has all three', [row[0].split('  ·  ')[0] for row in found[1]], ['Shape.All', 'Shape.Count', 'Shape.Where(shape => shape.Size < 50)'])

    editor.outline('Counter')
    found = queries_card(editor) or [None, [], []]
    checks.equal('a class with a member named Count: that is its own', found[0], 'QUERIES (2)')
    checks.equal('All and Where stay; no Number field but the static Count: != null', [row[0] for row in found[1]], [
        'Counter.All  ·  All Counters', 'Counter.Where(counter => counter != null)  ·  Filtered Array(All Counters, …)'])
    checks.equal("never made: one element (an empty array), said as one", [row[2] for row in found[1]], [
        'Every Counter that exists, in the order of their slots. 1 element each use.',
        "The ones the condition is true for, counter being each Counter. 1 element and the condition's each use."])
    checks.contains('the card says why Count is missing', found[2], 'Counter has a member named Count of its own (or its parent\'s), so Counter.Count is that.')

    editor.outline('Damageable')
    checks.equal("an interface's page: QUERIES after the classes that implement it", card_heads(editor)[-2:], ['CLASSES (1)', 'QUERIES (3)'])
    found = queries_card(editor) or [None, [], []]
    checks.equal('its objects are those of the classes that implement it', found[2], ['They are the objects of Walls.', NOTE.format('Damageable')])
    checks.equal("no Number field to start Where from: != null", found[1][2][0] if len(found[1]) > 2 else None,
                 'Damageable.Where(damageable => damageable != null)  ·  Filtered Array(All Damageables, …)')
    checks.equal('the foreach uses All', [row[3] for row in found[1]], [['Uses (1)'], ['Uses (0)'], ['Uses (0)']])

    editor.outline('Wing')
    found = queries_card(editor) or [None, [], []]
    checks.equal("a namespace's class: by its name, as its page shows it", [row[0] for row in found[1]], [
        'Wing.All  ·  All Wings', 'Wing.Count  ·  Number Of Wings', 'Wing.Where(wing => wing.Span < 50)  ·  Filtered Array(All Wings, …)'])
    checks.equal('its uses: Fleet.Wing.Count', [row[3] for row in found[1]], [['Uses (0)'], ['Uses (1)'], ['Uses (0)']])

    editor.outline('Box')
    checks.equal('a generic class has none', queries_card(editor), None)


def uses(editor):
    editor.outline('Drone')
    query_button(editor, 'All', 'Uses (2)')
    checks.equal('the uses of Drone.All, by their lines', uses_list(editor), [
        'Uses of Drone.All (2)', ['hurt = Drone.All;', 'main.ostw · line 48'], ['total = Drone.All[0].Health;', 'main.ostw · line 58']])
    editor.js("document.querySelectorAll('#help .use')[1].click()")
    time.sleep(0.4)
    editor.settle()
    checks.equal('a use opens its rule', heading(editor), 'Rule: Alarm')
    editor.click_button('Close', '#help')

    editor.outline('Drone')
    query_button(editor, 'Count', 'Uses (2)')
    checks.equal('the uses of Drone.Count: a condition too', uses_list(editor), [
        'Uses of Drone.Count (2)', ['total = Drone.Count;', 'main.ostw · line 47'], ['if (Drone.Count > 2)', 'main.ostw · line 56']])
    editor.click_button('Close', '#help')

    editor.outline('Square')
    query_button(editor, 'Where', 'Uses (0)')
    checks.equal('none: said so', [uses_list(editor), editor.js("return document.querySelector('#help .help-doc')?.textContent ?? null")],
                 [['Uses of Square.Where (0)'], "The game doesn't use it."])
    editor.click_button('Close', '#help')


def wording(editor):
    open_rule(editor, 'Queries')
    checks.equal('queries and array functions read as workshop elements', editor.rows(), [
        'Set Global Variable(hurt, Filtered Array(All Drones, Current Array Element.Health < 50))',
        'Set Global Variable(total, Number Of Drones)',
        'Set Global Variable(hurt, All Drones)',
        'Set Global Variable(numbers, Filtered Array(Array(1, 5, 9), Current Array Element > 3))',
        'Set Global Variable(numbers, Mapped Array(Global.numbers, Current Array Element * Current Array Index))',
        'Set Global Variable(numbers, Sorted Array(Global.numbers, -Current Array Element))',
        'Set Global Variable(total, Number Of Wings)'])
    first = 'Set Global Variable(hurt, Filtered Array(All Drones, Current Array Element.Health < 50))'
    checks.equal('the hover of All Drones: whose and the cost', word_title(editor, first, 'All Drones'),
                 "Drone.Where: the Drone objects the condition is true for, in the order of their slots, in one Filtered Array. Each use costs 17 elements, and the condition's.")
    checks.equal('the hover of Current Array Element: the name it stands for', word_title(editor, first, 'Current Array Element'),
                 'drone: the value the array function is on')
    checks.equal('and of Current Array Index', word_title(
        editor, 'Set Global Variable(numbers, Mapped Array(Global.numbers, Current Array Element * Current Array Index))', 'Current Array Index'),
        'place: the index of the value the array function is on, from 0')
    checks.equal('Number Of Drones: how many, and the cost', word_title(editor, 'Set Global Variable(total, Number Of Drones)', 'Number Of Drones'),
                 'Drone.Count: how many Drone objects exist (Drones and FastDrones), counted without making the list. Each use costs 12 elements.')

    editor.click_row(first)
    found = editor.help()
    checks.equal("a Where set to a variable: the query's help", found['name'], 'All Drones Where')
    checks.equal('what it is', found['doc'], 'Drone.Where: the Drone objects the condition is true for, in the order of their slots, in one Filtered Array. '
                 'They are Drones and FastDrones. A foreach over it works the list out once, so deleting them in the loop skips none.')
    checks.equal('its condition', found['params'], ['condition: Whether to keep a Drone: its value, Current Array Element, is the Drone it is on'])
    editor.click_row('Set Global Variable(hurt, All Drones)')
    checks.equal('All: its help', editor.help()['name'], 'All Drones')
    editor.click_row('Set Global Variable(numbers, Mapped Array(Global.numbers, Current Array Element * Current Array Index))')
    checks.equal("an array's Map: the workshop's Mapped Array", editor.help()['name'], 'Mapped Array')
    editor.click_row('Set Global Variable(numbers, Filtered Array(Array(1, 5, 9), Current Array Element > 3))')
    checks.equal("an array's Where: Filtered Array", editor.help()['name'], 'Filtered Array')

    open_rule(editor, 'Alarm')
    checks.equal('in a condition: Number Of Drones', editor.condition_rows(), ['Number Of Drones  >  2'])
    checks.equal('All indexed', editor.rows(), ['Set Global Variable(total, All Drones[0].Health)'])
    editor.click_row('Number Of Drones  >  2')
    found = editor.help()
    checks.equal("the condition's help", [found['name'], found['doc']], [
        'Number Of Drones', 'Drone.Count: how many Drone objects exist: made with new and not yet deleted. They are Drones and FastDrones.'])

    open_rule(editor, 'Clean up')
    checks.equal('an abstract class in a condition', editor.condition_rows(), ['Number Of Shapes  >  0'])
    checks.equal("a foreach over an interface's All", editor.rows()[0], 'For Each(thing in All Damageables)')
    editor.click_row('For Each(thing in All Damageables)')
    found = editor.help()
    checks.equal("the foreach's help: the query's", found['name'], 'All Damageables')
    checks.check('whose', (found['doc'] or '').startswith('Damageable.All: every Damageable that exists, in the order of their slots: made with new and not yet deleted. They are Walls.'),
                 found['doc'])


def picker(editor):
    before = editor.text()
    open_rule(editor, 'Make')
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.equal('the Objects group: for each type, a loop, deleting them all, and a loop over some', groups.get('Objects'), [
        'For each Counter', 'Delete every Counter', 'For each Counter where …',
        'For each Damageable', 'Delete every Damageable', 'For each Damageable where …',
        'For each Drone', 'Delete every Drone', 'For each Drone where …',
        'For each FastDrone', 'Delete every FastDrone', 'For each FastDrone where …',
        'For each Fleet.Wing', 'Delete every Fleet.Wing', 'For each Fleet.Wing where …',
        'For each Shape', 'Delete every Shape', 'For each Shape where …',
        'For each Square', 'Delete every Square', 'For each Square where …',
        'For each Wall', 'Delete every Wall', 'For each Wall where …'])
    editor.hover_entry('Delete every Drone')
    checks.equal('its doc', editor.picker_doc().endswith('Deletes each Drone that exists. The list is worked out once, so none is skipped.'), True)
    editor.pick('Delete every Drone')
    checks.check('a foreach over All that deletes each', '    new Fleet.Wing();\n    foreach (Drone drone in Drone.All)\n        delete drone;\n}' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('it reads so', editor.rows()[-3:], ['For Each(drone in All Drones)', 'Delete(drone)', 'End'])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.open_picker('+ Add action')
    editor.pick('For each Fleet.Wing')
    checks.check("a namespace's class by its whole name", '    foreach (Fleet.Wing wing in Fleet.Wing.All)\n    {\n    }\n}' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()

    editor.open_picker('+ Add action')
    editor.pick('For each FastDrone where …')
    escape_edit(editor)
    checks.check("Where, starting from a Number field (its parent's)",
                 '    foreach (FastDrone fastDrone in FastDrone.Where(fastDrone => fastDrone.Health < 50))\n    {\n    }\n}' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()

    editor.open_picker('+ Add action')
    editor.pick('Delete every Damageable')
    checks.check("an interface's objects deleted", '    foreach (Damageable damageable in Damageable.All)\n        delete damageable;\n}' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.open_picker('+ Add condition')
    groups = editor.picker_groups()
    checks.equal('conditions: whether one exists, and whether one the condition is true for does', groups.get('Objects'), [
        'Any Counter where …',
        'Number Of Damageables > 0', 'Any Damageable where …',
        'Number Of Drones > 0', 'Any Drone where …',
        'Number Of FastDrones > 0', 'Any FastDrone where …',
        'Number Of Fleet.Wings > 0', 'Any Fleet.Wing where …',
        'Number Of Shapes > 0', 'Any Shape where …',
        'Number Of Squares > 0', 'Any Square where …',
        'Number Of Walls > 0', 'Any Wall where …'])
    editor.pick('Number Of Drones > 0')
    checks.check('the condition', 'rule: "Make"\nif (Drone.Count > 0)\n{' in editor.text(), editor.text())
    checks.equal('it reads so', editor.condition_rows(), ['Number Of Drones  >  0'])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.open_picker('+ Add condition')
    editor.pick('Any Square where …')
    checks.check('Where with a count', 'rule: "Make"\nif (Square.Where(square => square.Size < 50).Length > 0)\n{' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def problems(editor):
    errors = editor.errors()
    checks.contains('an outer value read in an inner lambda', errors, INNER_VALUE)
    checks.contains('an outer index too', errors, INNER_INDEX)
    open_rule(editor, 'Inner lambda')
    found = row_problems(editor)
    # Inside the inner lambda Current Array Element is the inner array's value: the outer one keeps its name.
    checks.equal('each on its row, where the outer value keeps its name', [[row, severity] for row, severity, _ in found], [
        ['Set Global Variable(list, Filtered Array(All Drones, Is True For Any(Global.numbers, Current Array Element == drone.Health)))', 'error'],
        ['Set Global Variable(numbers, Mapped Array(Global.numbers, Filtered Array(Global.numbers, Current Array Element > place).Length))', 'error']])
    checks.equal('with the messages', [message for _, _, message in found], [INNER_VALUE, INNER_INDEX])

    open_rule(editor, 'Setting')
    found = row_problems(editor)
    checks.equal('setting a query, and a generic class: on their rows', [row for row, _, _ in found], [
        'Set Player Variable(Drone, All, Global.list)', 'Modify Player Variable(Drone, Count, Add, 1)', 'Set Global Variable(total, Box.Count)'])
    checks.equal('their messages', [message for _, _, message in found], [
        "The variable 'All' cannot be set", "The variable 'Count' cannot be set", "No variable by the name of 'Count' exists in the current scope."])


def main():
    folder = write_project('queries-main', {'main.ostw': MAIN})
    mistakes = write_project('queries-mistakes', {'main.ostw': MISTAKES})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            for label, group in [('cards', cards), ('uses', uses), ('wording', wording), ('picker', picker)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(mistakes / 'main.ostw'))
            checks.run('problems', lambda: problems(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'queries-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
