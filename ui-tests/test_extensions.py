"""The editor and extension methods: "void Heal(this Player player, Number amount)", called as EventPlayer().Heal(50).
Checks the outline ("on a Player"), the rows (Heal(Event Player, 50), the way the workshop runs it; a class's own
method wins), the help, the function page's "Called:" drop-down both ways (turning it off writes the calls on a value
as plain calls, across files, as one undo step), what it refuses, and the picker's "Functions on values" group.
Run: python3 test_extensions.py (it starts the test server itself, on a copy of its project in the scratch folder,
and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """import "helpers.ostw";

globalvar Number log;
globalvar Number[] values;
globalvar Zombie zombie;

class Zombie
{
    public Number health = 10;
    public void Bite(Number amount)
    {
        health -= amount;
    }
    public void Roar()
    {
        health += 1;
    }
}

# Heals a player by an amount.
void Heal(this Player player, Number amount)
{
    Heal(player, null, amount);
}

Number Doubled(this Number value): value * 2;

Number Plus(this Number value, Number more): value + more;

Boolean IsHealthy(this Player player): Health(player) > 50;

void Bite(this Zombie target, Number amount)
{
    target.health -= amount * 2;
}

void Hurt(Zombie target, Number amount)
{
    target.health -= amount;
}

void Roar(Zombie target)
{
    log += 1;
}

void Bump(ref Number counter)
{
    counter += 1;
}

void Wave(Number times = 1)
{
    log += times;
}

rule: "Heal on spawn"
Event.OngoingPlayer
{
    EventPlayer().Heal(50);
    Heal(EventPlayer(), 5);
    log = (log + 1).Doubled();
    log = log.Doubled().Doubled();
    zombie.Bite(3);
    Hurt(zombie, 2);
    log = log.Tripled();
}

rule: "Global"
{
    log = values.Total();
    log = log.Plus(log.Plus(2));
    log = log . Plus( 3 );
    if (HostPlayer().IsHealthy())
    {
        HostPlayer().Reset();
    }
}
"""

HELPERS = """# Three times a number.
Number Tripled(this Number value): value * 3;

Number Total(this Number[] numbers): numbers.Length;

void Reset(this Player player)
{
    log = log.Tripled();
}
"""

checks = Checks('extension methods')


def advanced(editor):
    """[(title, tag, sub)] of the outline's Advanced section."""
    return editor.js("""const out = []; let inside = false;
        for (const element of document.querySelectorAll('#outline > *')) {
          if (element.matches('h2')) { inside = element.firstChild.textContent === 'Advanced'; continue; }
          if (inside && element.matches('.outline-item'))
            out.push([element.querySelector('.title > span').textContent, element.querySelector('.kind-tag')?.textContent ?? null, element.querySelector('.sub')?.textContent ?? null]);
        }
        return out;""")


def heading(editor):
    return editor.js("return document.querySelector('#main h1')?.textContent ?? null")


def called(editor):
    """[the drop-down's value, its choices] on a function's page, or None."""
    return editor.js("const s = document.querySelector('#main select.called'); return s && [s.value, [...s.options].map(o => o.textContent)]")


def set_called(editor, value):
    editor.js("""const select = document.querySelector('#main select.called');
        select.value = arguments[0]; select.dispatchEvent(new Event('change'));""", value)
    time.sleep(0.3)


def notes(editor):
    return editor.js("return [...document.querySelectorAll('#main .class-note')].map(e => e.textContent)")


def open_file(editor, name):
    editor.js("""const select = document.getElementById('file-select');
        select.value = [...select.options].find(option => option.textContent.endsWith(arguments[0])).value;
        select.dispatchEvent(new Event('change'));""", name)
    editor.wait(f"return window.ostwEditor.current.endsWith('{name}')", message='the file to open')
    editor.settle()


def file_text(editor, name):
    return editor.js("""const s = window.ostwEditor;
        return [...s.buffers.values()].find(b => b.path.endsWith('/' + arguments[0]))?.text ?? null;""", name)


def wait_for_text(editor, piece, timeout=60):
    """Waits until the open file has `piece` in it (a change applies after the compiler checks it)."""
    editor.wait("const s = window.ostwEditor; return s.buffers.get(s.current).text.includes(arguments[0])", piece, timeout=timeout,
                message='the change ' + piece)
    editor.settle()


def outline_and_rows(editor):
    checks.equal('the outline says what each is called on', advanced(editor), [
        ['Zombie', 'CLASS', None], ['Heal', 'FUNCTION', 'on a Player'], ['Doubled', 'MACRO', 'on a Number'], ['Plus', 'MACRO', 'on a Number'],
        ['IsHealthy', 'MACRO', 'on a Player'], ['Bite', 'FUNCTION', 'on a Zombie'], ['Hurt', 'FUNCTION', None], ['Roar', 'FUNCTION', None],
        ['Bump', 'FUNCTION', None], ['Wave', 'FUNCTION', None]])
    checks.equal('it compiles', editor.errors(), [])
    editor.outline('Heal on spawn')
    checks.equal('rows read as the workshop runs them, the value first', editor.rows(), [
        'Heal(Event Player, 50)',
        # Called plainly: the workshop's Heal takes three values, so two are the project's Heal.
        'Heal(Event Player, 5)',
        # Brackets around the value were for the dot.
        'Set Global Variable(log, Doubled(Global.log + 1))',
        'Set Global Variable(log, Doubled(Doubled(Global.log)))',
        # Zombie has a Bite of its own, which wins.
        'Global.zombie.Bite(3)',
        'Hurt(Global.zombie, 2)',
        # Declared in another file.
        'Set Global Variable(log, Tripled(Global.log))'])
    editor.click_row('Heal(Event Player, 50)')
    help_box = editor.help()
    checks.equal('the help names it', help_box['name'], 'Heal')
    checks.check('the help says what it is called on', 'Heals a player by an amount.' in (help_box['doc'] or '')
                 and "One of this project's functions, called on a Player" in (help_box['doc'] or ''), help_box['doc'])
    checks.equal('the help lists the value before the dot first', help_box['params'],
                 ['player: the Player it is called on: the value before the dot', 'amount: Number'])
    editor.outline('Global')
    checks.equal('in a rule of the game', editor.rows(), [
        'Set Global Variable(log, Total(Global.values))',
        'Set Global Variable(log, Plus(Global.log, Plus(Global.log, 2)))',
        'Set Global Variable(log, Plus(Global.log, 3))',
        'If(IsHealthy(Host Player))',
        'Reset(Host Player)',
        'End'])


def function_page(editor):
    editor.outline('Heal')
    checks.equal('the heading has this', heading(editor), 'Function: Heal(this Player player, Number amount)')
    checks.equal('called on a value', called(editor), ['value', ['Heal(player, amount)', 'player.Heal(amount)']])
    checks.equal('the note', notes(editor), ['Heal is called on a Player: player.Heal(amount) runs Heal(player, amount), '
                                             'with the value before the dot as player. Heal(player, amount) works too.'])
    editor.outline('Doubled')
    checks.equal('a macro has it too', called(editor), ['value', ['Doubled(value)', 'value.Doubled()']])
    editor.outline('Hurt')
    checks.equal('a plain function', called(editor), ['plain', ['Hurt(target, amount)', 'target.Hurt(amount)']])
    checks.equal('no note', notes(editor), [])
    editor.outline('Zombie')
    checks.equal('a class has no drop-down', called(editor), None)


def turn_on(editor):
    before = editor.text()
    editor.outline('Hurt')
    set_called(editor, 'value')
    wait_for_text(editor, 'void Hurt(this Zombie target, Number amount)')
    checks.equal('it says how to call it', editor.toast(), 'Hurt is called on a Zombie now: target.Hurt(amount). Hurt(target, amount) works too.')
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('the drop-down', called(editor)[0], 'value')
    checks.contains('the outline says so', advanced(editor), ['Hurt', 'FUNCTION', 'on a Zombie'])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # Zombie has a Roar of its own: zombie.Roar() still calls that one.
    editor.outline('Roar')
    set_called(editor, 'value')
    wait_for_text(editor, 'void Roar(this Zombie target)')
    checks.equal('it says the class has one', editor.toast(), 'Zombie already has Roar: target.Roar() calls that one, so call this one as Roar(target).')
    checks.equal('a warning is not an error', editor.errors(), [])
    warnings = editor.js("return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'warning').map(d => d.message)")
    checks.contains('and so does the compiler', warnings, 'Zombie already has Roar: target.Roar() calls that one, so call this one as Roar(target)')
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Bump')
    set_called(editor, 'value')
    checks.equal('a ref parameter is refused', editor.toast(),
                 "counter is ref, and the value a function is called on can't be: take ref away from counter first.")
    checks.equal('nothing changes', editor.text(), before)
    checks.equal('the drop-down goes back', called(editor)[0], 'plain')
    editor.outline('Wave')
    set_called(editor, 'value')
    checks.equal('a parameter with a default is refused', editor.toast(),
                 'times has a default value, and the value a function is called on is always given: take its default away first.')
    checks.equal('nothing changes', editor.text(), before)


def turn_off(editor):
    before = editor.text()
    editor.outline('Doubled')
    set_called(editor, 'plain')
    wait_for_text(editor, 'Number Doubled(Number value): value * 2;')
    text = editor.text()
    checks.check('a value in brackets goes in without them', '    log = Doubled(log + 1);\n' in text, text)
    checks.check('a call on a call', '    log = Doubled(Doubled(log));\n' in text, text)
    checks.equal('it says how many', editor.toast(), 'Doubled is called plainly now: 3 calls on a value became Doubled(value).')
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('the drop-down', called(editor)[0], 'plain')
    editor.outline('Heal on spawn')
    checks.equal('the rows read the same', editor.rows()[2:4],
                 ['Set Global Variable(log, Doubled(Global.log + 1))', 'Set Global Variable(log, Doubled(Doubled(Global.log)))'])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Plus')
    set_called(editor, 'plain')
    wait_for_text(editor, 'Number Plus(Number value, Number more): value + more;')
    text = editor.text()
    checks.check('a call among the values given', '    log = Plus(log, Plus(log, 2));\n' in text, text)
    checks.check('spaces around the dot', '    log = Plus(log, 3 );\n' in text, text)
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # Tripled is declared in helpers.ostw and called on a value in both files: both change, as one step.
    open_file(editor, 'helpers.ostw')
    helpers = editor.text()
    editor.outline('Tripled')
    set_called(editor, 'plain')
    wait_for_text(editor, 'Number Tripled(Number value): value * 3;')
    checks.check('its own file', '    log = Tripled(log);\n' in editor.text(), editor.text())
    checks.check('the file that imports it', '    log = Tripled(log);\n}' in (file_text(editor, 'main.ostw') or ''), file_text(editor, 'main.ostw'))
    checks.equal('it says so', editor.toast(), 'Tripled is called plainly now: 2 calls on a value became Tripled(value), across files. '
                                               'Undo takes it back from all of them.')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo takes back its file', editor.text(), helpers)
    checks.equal('and the other', file_text(editor, 'main.ostw'), before)
    open_file(editor, 'main.ostw')


def picker(editor):
    before = editor.text()
    editor.outline('Heal on spawn')
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.equal('actions offer those with actions', groups.get('Functions on values'), ['Bite (on a Zombie)', 'Heal (on a Player)', 'Reset (on a Player)'])
    editor.hover_entry('Heal (on a Player)')
    doc = editor.picker_doc()
    checks.check('its doc', 'Heals a player by an amount.' in doc and 'called on a Player: here the Event Player.' in doc
                 and 'It also takes amount (Number).' in doc, doc)
    editor.pick('Heal (on a Player)')
    checks.check('called on the event player', '    log = log.Tripled();\n    EventPlayer().Heal(0);\n}' in editor.text(), editor.text())
    checks.equal('its row', editor.rows()[-1], 'Heal(Event Player, 0)')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.open_picker('+ Add condition')
    checks.equal('conditions offer those that give a value', editor.picker_groups().get('Functions on values'),
                 ['Doubled (on a Number)', 'IsHealthy (on a Player)', 'Plus (on a Number)', 'Total (on a Number[])', 'Tripled (on a Number)'])
    editor.pick('IsHealthy (on a Player)')
    checks.check('a Boolean is the condition', 'EventPlayer().IsHealthy()' in editor.text() and 'IsHealthy() ==' not in editor.text(), editor.text())
    checks.contains('its row', editor.condition_rows(), 'IsHealthy(Event Player)  ==  True')
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # A rule of the game has no event player: the value starts as null, and the row opens to choose one.
    editor.outline('Global')
    editor.open_picker('+ Add action')
    editor.hover_entry('Heal (on a Player)')
    checks.check('the doc says to choose one', 'Change null to the Player it is called on.' in editor.picker_doc(), editor.picker_doc())
    editor.pick('Heal (on a Player)')
    checks.check('called on null', 'null.Heal(0);' in editor.text(), editor.text())
    checks.check('the row opens for editing', editor.js("return !!document.querySelector('#main textarea.inline-edit')"), '')
    editor.js("document.querySelector('#main textarea.inline-edit').dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))")
    time.sleep(0.2)
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.open_picker('+ Add condition')
    editor.pick('Doubled (on a Number)')
    checks.check('a number goes in brackets and is compared', '(0).Doubled() == 0' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.js("const box = document.querySelector('#main textarea.inline-edit'); if (box) box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))")
    time.sleep(0.2)
    editor.undo()
    checks.equal('undo', editor.text(), before)


def plain_calls_helper(editor):
    """edits.plainCalls on its own: a use right after a dot that the parse does not show as a call is reported and
    left as it is (taking "this" away would break it), and a plain call is not."""
    result = editor.browser.js_async("""
        const edits = await import('./js/edits.js');
        const { TextIndex } = await import('./js/text.js');
        const dotted = edits.plainCalls(new TextIndex('log = b.Name(1);'), { items: [] }, [[0, 8, 0, 12]]);
        const plain = edits.plainCalls(new TextIndex('log = Name(b, 1);'), { items: [] }, [[0, 6, 0, 10]]);
        return [dotted.text, dotted.count, dotted.missed, plain.missed];""")
    checks.equal('a call the parse does not show is reported and left', result, ['log = b.Name(1);', 0, [[0, 8, 0, 12]], []])


def main():
    folder = write_project('extensions-main', {'main.ostw': MAIN, 'helpers.ostw': HELPERS})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            if not editor.js("return window.ostwEditor.current").endswith('main.ostw'):
                open_file(editor, 'main.ostw')
            for label, group in [('outline and rows', outline_and_rows), ('function page', function_page), ('turn on', turn_on),
                                 ('turn off', turn_off), ('picker', picker), ('plain calls helper', plain_calls_helper)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'extensions-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
