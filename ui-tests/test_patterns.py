"""The editor and patterns in switches (Parse/SwitchPatterns.cs): in a switch over one of the project's enums whose members
hold values, arms and cases name a member and its values (Circle(radius), Shape.Square(_, 0)), and 'when' adds a
condition. Their wording on rows (Case(Circle(radius) when radius > 1), Switch(Global.shape, … → …), '_' as any and
otherwise), the hovers of members and names, the help of a switch, a case and a switch expression, editing a case with its
'when', "Add missing cases" (a case with 'when' or a value to equal handles only some, and a member that holds values gets
a place for each), the picker's Switches entries, the compiler's problems on the rows they are about, and an enum in a
namespace (Geo.Shape.Circle(radius); the cases added and picked are written with the namespace).
Run: python3 test_patterns.py (it starts the test server itself, on copies of its projects in the scratch folder, and
stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """enum Shape { Circle(Number), Square(Number, Number), Empty }
enum Mode { Easy, Normal, Hard }
globalvar Shape shape;
globalvar Mode mode;
globalvar Number size;
globalvar Boolean ready;
playervar Shape held;

rule: "Measure"
{
    size = shape switch { Circle(radius) when radius > 5 => radius * 2, Shape.Square(width, _) => width, Empty => 0, _ => 1 };
    size = shape switch { Square(_, 0) or Square(0, _) => 1, _ => 0 };
    size = mode switch { Mode.Easy when ready => 1, Mode.Normal => 2, _ when ready => 3, _ => 0 };
}

rule: "Cases"
{
    switch (shape)
    {
        case Circle(radius) when radius > 1:
            size = radius;
            break;
        case Shape.Square(_, 0):
            break;
        default:
            break;
    }
}

rule: "Plain"
{
    switch (mode)
    {
        case Mode.Easy:
            size = 1;
            break;
        default:
            break;
    }
}

rule: "Player"
Event.OngoingPlayer
{
    held = Shape.Empty;
}
"""

MISSING = """enum Shape { Circle(Number), Square(Number, Number), Empty }
enum Mode { Easy, Normal, Hard }
globalvar Shape shape;
globalvar Mode mode;
globalvar Boolean ready;
globalvar Number size;

rule: "Shapes"
{
    switch (shape)
    {
        case Circle(radius) when radius > 1:
            size = radius;
            break;
        case Shape.Square(_, 0):
            break;
        case Square(width, height):
            break;
    }
}

rule: "Modes"
{
    switch (mode)
    {
        case Mode.Easy when ready:
            break;
        case Mode.Hard:
            break;
    }
}
"""

MISTAKES = """enum Shape { Circle(Number), Square(Number, Number), Empty }
globalvar Shape shape;
globalvar Number size;
Number Hit() { size += 1; return size; }

rule: "Arms"
{
    size = shape switch { Circel(radius) => 1, _ => 0 };
    size = shape switch { Circle(radius, extra) => 1, _ => 0 };
    size = shape switch { Circle(radius) or Square(radius, _) => radius, _ => 0 };
    size = shape switch { Circle(radius) when Hit() > 0 => 1, _ => 0 };
}

rule: "Cases"
{
    switch (shape)
    {
        case Circle(radius):
            size = radius;
        case Square(width, height):
            size = width;
            break;
        case Empty:
        case Shape.Circle(across):
            break;
    }
}
"""

NAMESPACED = """namespace Geo
{
    enum Shape { Circle(Number), Square(Number, Number), Empty }
    enum Mode { Easy, Normal, Hard }
}
globalvar Geo.Shape shape;
globalvar Geo.Mode mode;
globalvar Number size;

rule: "Whole names"
{
    size = shape switch { Geo.Shape.Circle(radius) when radius > 2 => radius, Geo.Shape.Square(width, _) => width, _ => 0 };
    switch (shape)
    {
        case Geo.Shape.Circle(radius):
            size = radius;
            break;
    }
    switch (mode)
    {
        case Geo.Mode.Easy:
            break;
    }
}
"""

OR_NAMES = "An arm with 'or' can't give names: they'd have no value when its other pattern matched. Give each pattern its own arm"
RUNS_ON = "The case before this one runs on into it, with no break: its names would be read from the other case's member. End that case with break"
SHARED = ('A case that gives names needs statements of its own: the case or default before it shares them, and the names would have no '
          'values when that one is chosen')

checks = Checks('patterns')


def open_rule(editor, name):
    editor.outline(name)
    editor.settle()


def titles(editor, words):
    """[(text, hover)] of the spans with a hover in the row whose words are `words`."""
    return editor.js("""const row = [...document.querySelectorAll('#main li.row')].find(r => r.querySelector('.words')?.textContent === arguments[0]);
        return row ? [...row.querySelectorAll('.words span[title]')].map(e => [e.textContent, e.title]) : null;""", words)


def row_tools(editor, words):
    return editor.js("""const row = [...document.querySelectorAll('#main section.actions li.row')].find(r => r.querySelector('.words')?.textContent === arguments[0]);
        return row ? [...row.querySelectorAll('.tools button')].map(b => b.textContent) : null;""", words)


def row_problems(editor):
    """[(row words, severity, message)] of the problems on the action rows."""
    return editor.js("""return [...document.querySelectorAll('#main section.actions li.row .message')]
        .map(m => [m.closest('li.row').querySelector('.words')?.textContent ?? null,
                   m.classList.contains('warning') ? 'warning' : m.classList.contains('error') ? 'error' : m.className, m.textContent]);""")


def click_tool(editor, words, tool):
    found = editor.js("""const row = [...document.querySelectorAll('#main section.actions li.row')].find(r => r.querySelector('.words')?.textContent === arguments[0]);
        const button = row && [...row.querySelectorAll('.tools button')].find(b => b.textContent === arguments[1]);
        if (!button) return false; button.click(); return true;""", words, tool)
    if not found:
        raise RuntimeError(f'no tool {tool} on the row {words}')
    time.sleep(0.5)
    editor.settle()


SHAPE_ARMS = 'Set Global Variable(size, Switch(Global.shape, Circle(radius) when radius > 5 → radius * 2, Shape.Square(width, any) → width, Shape.Empty → 0, otherwise → 1))'
SHAPE_ARMS_SHORT = SHAPE_ARMS.replace('Shape.Empty', 'Empty')


def wording(editor):
    checks.equal('the mode compiles', editor.errors(), [])
    open_rule(editor, 'Measure')
    rows = editor.rows()
    checks.equal('arms name members and their values, with when; _ is any, and otherwise', rows, [
        SHAPE_ARMS_SHORT,
        'Set Global Variable(size, Switch(Global.shape, Square(any, 0) or Square(0, any) → 1, otherwise → 0))',
        'Set Global Variable(size, Switch(Global.mode, Mode.Easy when Global.ready → 1, Mode.Normal → 2, otherwise when Global.ready → 3, otherwise → 0))'])
    found = titles(editor, rows[0]) or []
    checks.equal('hovers: a member says what it matches, a name what it is given, any what is not read', found, [
        ['Circle', 'Matches a Shape.Circle, whatever its value'],
        ['radius', "radius: the Shape.Circle's value, a Number"],
        ['Shape.Square', 'Matches a Shape.Square, whatever its values'],
        ['width', "width: the Shape.Square's first value, a Number"],
        ['any', "any: the Shape.Square's second value isn't read"],
        ['Empty', 'Matches a Shape.Empty']])
    found = titles(editor, rows[1]) or []
    checks.equal('a member with a value to equal says so', found[0] if found else None, ['Square', 'Matches a Shape.Square with the values given'])

    open_rule(editor, 'Cases')
    checks.equal('cases name members and their values, with when', editor.rows(), [
        'Switch(Global.shape)', 'Case(Circle(radius) when radius > 1)', 'Set Global Variable(size, radius)', 'Break',
        'Case(Shape.Square(any, 0))', 'Break', 'Default', 'Break', 'End'])
    open_rule(editor, 'Plain')
    checks.equal('a switch over an enum without values reads as before', editor.rows()[:2], ['Switch(Global.mode)', 'Case(Mode.Easy)'])


def helps(editor):
    open_rule(editor, 'Measure')
    rows = editor.rows()
    editor.click_row(rows[0])
    found = editor.help()
    checks.equal('a switch expression with names and when: its help says what they do', [found['name'], found['doc']], ['Switch',
        "Gives the value of the first arm that matches the value: an arm gives values to compare with (or between them), and otherwise "
        "matches any value. Circle(radius) matches a Shape.Circle and names its value radius, for the arm's when and value. any skips a "
        "place; a value in one must be equal. when adds a condition the arm needs too, so it handles only some of what it names: the "
        "switch still needs an arm for the rest, or otherwise. Every arm is worked out, whichever is chosen, so none can run actions: for "
        "actions, use a switch statement."])
    editor.click_row(rows[2])
    found = editor.help()
    checks.check('over an enum without values: no names to tell of', 'names its' not in found['doc'] and 'when adds a condition' in found['doc'], found['doc'])

    open_rule(editor, 'Cases')
    editor.click_row('Switch(Global.shape)')
    checks.equal('a switch statement whose cases name members: the workshop tests each', editor.help()['doc'],
                 "Runs the actions of the first case that matches the value, or of Default when none does, until a break. Its cases name "
                 "members or have when, so the workshop finds the case by testing each in turn, in one action at the start: Index Of Array "
                 "Value(Array(each case's test), True).")
    editor.click_row('Case(Circle(radius) when radius > 1)')
    found = editor.help()
    checks.equal("a case's help: what it matches, its names, its when", [found['name'], found['doc']], ['Case',
        "Runs the actions below it when the value matches, until a break: without one they run on into the next case. Circle(radius) "
        "matches a Shape.Circle and names its value radius, for its when and its actions. When the switch is over a variable, setting a "
        "name sets the variable's value. when adds a condition it needs too. Every case's test is worked out at the start of the "
        "switch, so a when can't run actions."])
    editor.click_row('Case(Shape.Square(any, 0))')
    checks.equal('a case with a value to equal', editor.help()['doc'],
                 "Runs the actions below it when the value matches, until a break: without one they run on into the next case. "
                 "Shape.Square(any, …) matches a Shape.Square with the values given. any skips a place; a value in one must be equal.")
    editor.click_row('Default')
    checks.equal('the default', [editor.help()['name'], editor.help()['doc']], ['Default', 'Runs the actions below it when no case matches the value, until a break.'])

    open_rule(editor, 'Plain')
    editor.click_row('Switch(Global.mode)')
    checks.equal('a plain switch: the workshop finds the case by the value', editor.help()['doc'],
                 "Runs the actions of the first case that matches the value, or of Default when none does, until a break. The workshop "
                 "finds the case by the value, in one action at the start: Index Of Array Value(Array(each case's value), the value).")


def editing(editor):
    open_rule(editor, 'Cases')
    before = editor.text()
    editor.js("""const row = [...document.querySelectorAll('#main li.row')].find(r => r.querySelector('.words')?.textContent === 'Case(Circle(radius) when radius > 1)');
        row.querySelector('.words').dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));""")
    editor.wait("return document.querySelector('#main textarea.inline-edit')", message='the case to open as code')
    checks.equal('editing a case edits its pattern and its when', editor.js("return document.querySelector('#main textarea.inline-edit').value"),
                 'Circle(radius) when radius > 1')
    editor.js("""const box = document.querySelector('#main textarea.inline-edit'); box.value = arguments[0];
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""", 'Shape.Circle(across) when across > 9')
    time.sleep(0.4)
    editor.settle()
    checks.check('the case changes in the code', 'case Shape.Circle(across) when across > 9:' in editor.text(), editor.text())
    checks.equal('its row reads the new case', editor.rows()[1], 'Case(Shape.Circle(across) when across > 9)')
    checks.check('the statement after it now reads a name that is gone', 'size = radius;' in editor.text())
    checks.contains('so the compiler says so', editor.errors(), 'The variable radius does not exist in the current scope.')
    editor.undo()
    checks.equal('undo takes it back', editor.text(), before)


def picker(editor):
    open_rule(editor, 'Measure')
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.equal('a switch on each variable of one of the project\'s enums; no player variable in a rule for everyone', groups.get('Switches'),
                 ['Switch on Global.shape', 'Switch on Global.mode'])
    editor.hover_entry('Switch on Global.shape')
    checks.equal('its help', editor.picker_doc(),
                 "Switch on Global.shapeRuns the actions of the case for the member Global.shape is: a case for each of Shape's 3 members, each "
                 "with a break. Add each case's actions. A member that holds values has a place for each, _: put a name in one to read that "
                 "value, as case Shape.Circle(value): does. For a case that needs more, add when and a condition after it.")
    editor.hover_entry('Switch on Global.mode')
    checks.check('an enum without values: no places', 'place for each' not in editor.picker_doc(), editor.picker_doc())
    before = editor.text()
    editor.pick('Switch on Global.shape')
    text = editor.text()
    checks.check('it writes a switch with a case for each member, a place for each value',
                 '    switch (shape)\n    {\n        case Shape.Circle(_):\n            break;\n        case Shape.Square(_, _):\n            break;\n'
                 '        case Shape.Empty:\n            break;\n    }\n' in text, text)
    checks.equal('which compiles: it handles every member', editor.errors(), [])
    checks.equal('its rows', editor.rows()[-8:], ['Switch(Global.shape)', 'Case(Shape.Circle(any))', 'Break', 'Case(Shape.Square(any, any))', 'Break',
                                                 'Case(Shape.Empty)', 'Break', 'End'])
    editor.undo()
    checks.equal('undo takes it back', editor.text(), before)

    open_rule(editor, 'Player')
    editor.open_picker('+ Add action')
    checks.equal('in a rule for each player, its player variables too', editor.picker_groups().get('Switches'),
                 ['Switch on Global.shape', 'Switch on Global.mode', 'Switch on Event Player.held'])
    editor.pick('Switch on Event Player.held')
    checks.check('by its name alone', '    switch (held)\n    {\n        case Shape.Circle(_):' in editor.text(), editor.text()[-300:])
    checks.equal('which compiles', editor.errors(), [])
    editor.undo()


def missing_cases(editor):
    errors = editor.errors()
    checks.contains("a switch with a case with when, and one with a value to equal: it doesn't handle every one of those", errors,
                    "This switch doesn't handle Shape.Empty, or every Shape.Circle ('when' or a value to equal leaves some out): add a case for each, or a default")
    checks.contains('an enum without values: a case with when is some of a member too', errors,
                    "This switch doesn't handle Mode.Normal, or every Mode.Easy ('when' or a value to equal leaves some out): add a case for each, or a default")
    open_rule(editor, 'Shapes')
    checks.check('the switch offers to add them', 'Add missing cases' in (row_tools(editor, 'Switch(Global.shape)') or []), row_tools(editor, 'Switch(Global.shape)'))
    before = editor.text()
    click_tool(editor, 'Switch(Global.shape)', 'Add missing cases')
    checks.check('a case for the member only some cases handle, and the missing one; a place for each value',
                 '        case Square(width, height):\n            break;\n        case Shape.Circle(_):\n            break;\n        case Shape.Empty:\n            break;\n    }' in editor.text(),
                 editor.text())
    checks.equal('it says what it added, and how to read a value', editor.toast(),
                 'Added 2 cases for Shape.Circle(_), Shape.Empty. Each does nothing yet: add its actions. Put a name in place of a _ to read that value.')
    # The other switch's problem comes back with the compile of the new text.
    editor.errors()
    open_rule(editor, 'Modes')
    click_tool(editor, 'Switch(Global.mode)', 'Add missing cases')
    checks.check('an enum without values: the member with when, and the missing one',
                 '        case Mode.Hard:\n            break;\n        case Mode.Easy:\n            break;\n        case Mode.Normal:\n            break;\n    }' in editor.text(),
                 editor.text())
    checks.equal('every switch is complete', editor.errors(), [])
    editor.undo()
    editor.undo()
    checks.equal('undo takes them back', editor.text(), before)


def problems(editor):
    errors = editor.errors()
    for message in ['Shape has no member called Circel', 'Shape.Circle holds 1 value: this pattern gives 2', OR_NAMES,
                    "A switch expression's arms can't run actions: every arm is worked out, whichever is chosen. Use a switch statement", SHARED]:
        checks.contains('the compiler: ' + message[:40], errors, message)
    open_rule(editor, 'Arms')
    found = row_problems(editor)
    rows = editor.rows()
    checks.equal('each on its row', [[row, severity, message] for row, severity, message in found], [
        [rows[0], 'error', 'Shape has no member called Circel'],
        [rows[1], 'error', 'Shape.Circle holds 1 value: this pattern gives 2'],
        [rows[2], 'error', OR_NAMES], [rows[2], 'error', OR_NAMES],
        [rows[3], 'error', "A switch expression's arms can't run actions: every arm is worked out, whichever is chosen. Use a switch statement"]])
    checks.equal('a misspelled member reads as the call it would be', rows[0], 'Set Global Variable(size, Switch(Global.shape, Circel(radius) → 1, otherwise → 0))')
    open_rule(editor, 'Cases')
    found = row_problems(editor)
    checks.equal('a case run into, and one sharing statements: on their case rows', found, [
        ['Case(Square(width, height))', 'warning', RUNS_ON], ['Case(Shape.Circle(across))', 'error', SHARED]])


def namespaces(editor):
    open_rule(editor, 'Whole names')
    rows = editor.rows()
    checks.equal('a pattern with the namespace reads as one', rows[0],
                 'Set Global Variable(size, Switch(Global.shape, Geo.Shape.Circle(radius) when radius > 2 → radius, Geo.Shape.Square(width, any) → width, otherwise → 0))')
    checks.equal('and a case', rows[2], 'Case(Geo.Shape.Circle(radius))')
    checks.equal('the switches miss members', len([error for error in editor.errors() if error.startswith("This switch doesn't handle")]), 2)
    before = editor.text()
    click_tool(editor, 'Switch(Global.shape)', 'Add missing cases')
    checks.check('the cases it adds are written with the namespace, as the rule is outside it',
                 '        case Geo.Shape.Square(_, _):\n            break;\n        case Geo.Shape.Empty:\n            break;\n    }' in editor.text(), editor.text())
    editor.errors()
    click_tool(editor, 'Switch(Global.mode)', 'Add missing cases')
    checks.check('a member written with the namespace is handled: only the others are added',
                 '        case Geo.Mode.Easy:\n            break;\n        case Geo.Mode.Normal:\n            break;\n        case Geo.Mode.Hard:\n            break;\n    }' in editor.text(), editor.text())
    checks.equal('every switch is complete', editor.errors(), [])
    editor.undo()
    editor.undo()
    checks.equal('undo takes them back', editor.text(), before)
    editor.open_picker('+ Add action')
    editor.pick('Switch on Global.shape')
    checks.check('the picker writes the namespace too', '    switch (shape)\n    {\n        case Geo.Shape.Circle(_):' in editor.text(), editor.text()[-400:])
    checks.equal('which compiles', [error for error in editor.errors() if "doesn't handle" not in error], [])
    editor.undo()


def main():
    folder = write_project('patterns-main', {'main.ostw': MAIN})
    missing = write_project('patterns-missing', {'main.ostw': MISSING})
    mistakes = write_project('patterns-mistakes', {'main.ostw': MISTAKES})
    namespaced = write_project('patterns-namespaced', {'main.ostw': NAMESPACED})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            for label, group in [('wording', wording), ('help', helps), ('editing', editing), ('picker', picker)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(missing / 'main.ostw'))
            checks.run('missing cases', lambda: missing_cases(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(mistakes / 'main.ostw'))
            checks.run('problems', lambda: problems(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(namespaced / 'main.ostw'))
            checks.run('namespaces', lambda: namespaces(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'patterns-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
