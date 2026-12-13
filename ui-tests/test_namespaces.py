"""The editor and namespaces: "namespace Shapes { ... }", Shapes.count, Shapes.Moved(3), "using Tools;" and the library's
own namespace, Library (Library.Set<Number> next to a project's own Set).
Checks the outline (each item in a namespace is tagged with it), the rows (whole names where code writes them, the
names alone inside the namespace or with a using), the picker (Shapes.Moved from outside, Moved inside; only the
functions on values whose namespace the code sees), the Namespaces page (its namespaces and usings; adding and
removing a using, adding a namespace, renaming one across files), moving an item into a namespace and out again, a
listener's page, and classes that name an interface with its namespace ("class Box : Shapes.Hurtable").
Run: python3 test_namespaces.py (it starts the test server itself, on a copy of its project in the scratch folder,
and stops it at the end).
"""

import sys
import time

from uihelp import BUFFER, Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """import "!OSTW library/library.ostw";
import "shapes.ostw";
using Tools;

globalvar Number log;
globalvar Number count;
globalvar Set mine;
globalvar Library.Set<Number> seen;

struct Set
{
    public Number value;
}

rule: "Outside"
Event.OngoingGlobal
{
    Shapes.count = 5;
    count = 2;
    Shapes.Moved(3);
    Shapes.Pulse.Start();
    log = Shapes.Hue.Blue;
    Shapes.sizes[1] = 4;
    Shapes.Brain.Start(HostPlayer());
    Mark(1);
    seen.Add(7);
}

rule: "Players"
Event.OngoingPlayer
{
    EventPlayer().Polish(2);
}

namespace Tools
{
    void Mark(Number amount)
    {
        log += amount;
    }

    void Polish(this Player player, Number amount)
    {
        log += amount;
    }
}
"""

SHAPES = """namespace Shapes
{
    globalvar Number count;
    globalvar Number[] sizes;

    enum Hue
    {
        Red,
        Blue
    }

    # Fired when a shape moves.
    event Moved(Number amount);

    on Moved
    {
        count += amount;
    }

    globalvar sequence Pulse()
    {
        count += 1;
        Wait(1);
        count += 1;
    }

    playervar machine Brain
    {
        state Idle
        {
            Wait(1);
            GoTo(Chase);
        }
        state Chase
        {
        }
    }

    void Grow(this Player player, Number amount)
    {
        count += amount;
    }

    rule: "Inside"
    Event.OngoingPlayer
    {
        count = 1;
        Moved(2);
        Pulse.Start();
        log = Hue.Red;
        EventPlayer().Grow(1);
    }
}
"""

checks = Checks('namespaces')


def open_file(editor, name):
    path = editor.js("return window.ostwEditor.files.map(f => f.path).find(p => p.endsWith('/' + arguments[0]))", name)
    editor.js("const select = document.getElementById('file-select'); select.value = arguments[0]; select.dispatchEvent(new Event('change'));", path)
    editor.wait(BUFFER + "return s.current === arguments[0] && b && b.parse && b.parsedText === b.text;", path)
    time.sleep(0.2)


def outline_tags(editor):
    """{ title: namespace tag } for the outline's items that have one."""
    return editor.js("""const out = {};
        for (const item of document.querySelectorAll('#outline .outline-item')) {
          const tag = item.querySelector('.ns-tag');
          if (tag) out[item.querySelector('.title > span').textContent] = tag.textContent;
        }
        return out;""")


def heading_badges(editor):
    return editor.js("return [...document.querySelectorAll('#main .rule-head .badge')].map(b => b.textContent)")


def card_rows(editor, head):
    """The text of each table row of the card whose head starts with `head`."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? [...card.querySelectorAll('tr')].map(tr => [...tr.querySelectorAll('td')].map(td => td.textContent.trim()).filter(Boolean).join(' | ')) : null;""", head)


def card_button(editor, head, label, row=None):
    """Clicks a button in the card whose head starts with `head` (in its row whose text starts with `row`)."""
    found = editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        if (!card) return false;
        const scope = arguments[2] === null ? card : [...card.querySelectorAll('tr')].find(tr => tr.textContent.trim().startsWith(arguments[2]));
        const button = scope && [...scope.querySelectorAll('button')].find(b => b.textContent.trim() === arguments[1]);
        if (!button) return false; button.click(); return true;""", head, label, row)
    if not found:
        raise RuntimeError(f'no button {label} in {head}')
    time.sleep(0.15)


def outline_and_rows(editor):
    open_file(editor, 'shapes.ostw')
    tags = outline_tags(editor)
    checks.equal('the rule in Shapes is tagged', tags.get('Inside'), 'Shapes')
    checks.equal('the event is tagged', tags.get('Moved'), 'Shapes')
    checks.equal('the sequence is tagged', tags.get('Pulse'), 'Shapes')
    checks.equal('the machine is tagged', tags.get('Brain'), 'Shapes')
    checks.equal('the enum is tagged', tags.get('Hue'), 'Shapes')
    editor.outline('Inside')
    checks.contains('the rule page says its namespace', heading_badges(editor), 'in namespace Shapes')
    rows = editor.rows()
    checks.equal('inside Shapes, its names alone', rows, [
        'Set Global Variable(count, 1)',
        'Fire Shapes.Moved(2)',
        'Start Shapes.Pulse',
        'Set Global Variable(log, Hue.Red)',
        'Grow(Event Player, 1)',
    ])

    open_file(editor, 'main.ostw')
    checks.equal('nothing at the top level is tagged', {k: v for k, v in outline_tags(editor).items() if k in ('Outside', 'Players')}, {})
    editor.outline('Outside')
    checks.equal('no namespace badge at the top level', [b for b in heading_badges(editor) if 'namespace' in b], [])
    rows = editor.rows()
    checks.equal('outside, whole names', rows, [
        'Set Global Variable(Shapes.count, 5)',
        'Set Global Variable(count, 2)',
        'Fire Shapes.Moved(3)',
        'Start Shapes.Pulse',
        'Set Global Variable(log, Shapes.Hue.Blue)',
        'Set Global Variable At Index(Shapes.sizes, 1, 4)',
        'Start Shapes.Brain(Host Player)',
        'Mark(1)',
        'Add To Set(Global.seen, 7)',
    ])
    editor.outline('Players')
    checks.equal('a function on values from a using', editor.rows(), ['Polish(Event Player, 2)'])
    editor.click_row('Polish(Event Player, 2)')
    checks.equal('its help', editor.help()['name'], 'Polish')
    checks.equal('the project compiles', editor.errors(), [])


def picker(editor):
    open_file(editor, 'main.ostw')
    editor.outline('Outside')
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.contains('outside, the event by its whole name', groups.get('Events'), 'Fire Shapes.Moved')
    checks.contains('outside, the sequence by its whole name', groups.get('Sequences'), 'Start Shapes.Pulse')
    checks.contains('outside, the machine by its whole name', groups.get('Machines'), 'Start Shapes.Brain')
    functions = groups.get('Functions on values') or []
    checks.check('a using brings its functions on values', any(name.startswith('Polish') for name in functions), functions)
    checks.check('not those of a namespace it does not use', not any(name.startswith('Grow') for name in functions), functions)
    editor.pick('Fire Shapes.Moved')
    checks.check('picking it writes its whole name', 'Shapes.Moved(0);' in editor.text(), editor.text())
    checks.equal('and it compiles', editor.errors(), [])
    editor.undo()

    open_file(editor, 'shapes.ostw')
    editor.outline('Inside')
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.contains('inside, the event by its name alone', groups.get('Events'), 'Fire Moved')
    checks.contains('inside, the sequence by its name alone', groups.get('Sequences'), 'Start Pulse')
    functions = groups.get('Functions on values') or []
    checks.check('its own namespace’s functions on values', any(name.startswith('Grow') for name in functions), functions)
    checks.check('not those of a namespace it does not see', not any(name.startswith('Polish') for name in functions), functions)
    editor.pick('Start Pulse')
    checks.check('picking it writes its name alone', editor.text().count('Pulse.Start();') == 2, editor.text())
    checks.equal('and it compiles', editor.errors(), [])
    editor.undo()


def listener_page(editor):
    open_file(editor, 'shapes.ostw')
    editor.outline('On Moved')
    checks.contains('the listener goes to its event', editor.js("return [...document.querySelectorAll('#main .head-tools button')].map(b => b.textContent)"), 'Event Shapes.Moved')
    options = editor.js("return [...document.querySelectorAll('#main select[aria-label=Event] option')].map(o => o.textContent)")
    checks.equal('it can listen to the events its namespace sees, by their names', options, ['Moved'])


def namespaces_page(editor):
    open_file(editor, 'main.ostw')
    editor.outline('Namespaces and usings')
    checks.equal('the page', editor.js("return document.querySelector('#main h1').textContent"), 'Namespaces and usings')
    checks.equal('its namespaces', card_rows(editor, 'NAMESPACES IN THIS FILE'), ['Tools | 2 items | Rename'])
    checks.equal('its usings', card_rows(editor, 'USINGS'), ['using Tools | this file writes Tools’s names alone | Remove'])
    project = card_rows(editor, 'IN THE PROJECT') or []
    checks.check('the project’s namespaces', any(row.startswith('Shapes |') for row in project) and any(row.startswith('Tools |') for row in project), project)

    # Adding a using: a dialog choosing from the namespaces it doesn't use yet.
    card_button(editor, 'USINGS', '+ Add using')
    editor.wait_dialog()
    choices = editor.js("return [...document.querySelectorAll('dialog.ask-dialog [data-key=name] option')].map(o => o.value)")
    checks.check('it offers Shapes and Library, not Tools', 'Shapes' in choices and 'Library' in choices and 'Tools' not in choices, choices)
    editor.set_field('name', 'Shapes')
    editor.dialog_ok()
    editor.settle()
    checks.check('the using goes after the others', 'using Tools;\nusing Shapes;\n' in editor.text(), editor.text()[:200])
    checks.equal('the page lists it', card_rows(editor, 'USINGS')[1], 'using Shapes | this file writes Shapes’s names alone | Remove')
    # Both Shapes and the top level have count: the top level's wins, and it compiles.
    checks.equal('it compiles with the using', editor.errors(), [])
    card_button(editor, 'USINGS', 'Remove', 'using Shapes')
    editor.settle()
    checks.check('removing it takes its line', 'using Shapes' not in editor.text() and 'using Tools;\n\nglobalvar' in editor.text(), editor.text()[:200])

    # Adding a namespace block.
    editor.click_button('+ Add namespace')
    editor.wait_dialog()
    editor.set_field('name', 'Library')
    editor.dialog_ok()
    checks.check('Library is refused', 'Library' in (editor.dialog_problem() or ''), editor.dialog_problem())
    editor.set_field('name', 'Extra')
    editor.dialog_ok()
    editor.settle()
    checks.check('the block goes at the end', editor.text().endswith('namespace Extra\n{\n}\n'), editor.text()[-80:])
    checks.equal('the page lists it', card_rows(editor, 'NAMESPACES IN THIS FILE')[1], 'Extra | 0 items | Rename')
    editor.undo()


def rename_namespace(editor):
    open_file(editor, 'shapes.ostw')
    editor.outline('Namespaces and usings')
    card_button(editor, 'NAMESPACES IN THIS FILE', 'Rename', 'Shapes')
    editor.js("const box = document.querySelector('#main input.rename'); box.value = 'Forms'; box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));")
    editor.wait("return !document.querySelector('#main.busy') && window.ostwEditor.buffers.get(window.ostwEditor.current).text.startsWith('namespace Forms')", timeout=120)
    editor.settle()
    main_text = editor.js("return [...window.ostwEditor.buffers.values()].find(b => b.path.endsWith('/main.ostw')).text")
    checks.check('every use in the other file is renamed', 'Forms.count = 5;' in main_text and 'Forms.Hue.Blue' in main_text and 'Shapes' not in main_text, main_text[:600])
    checks.equal('it compiles after the rename', editor.errors(), [])
    editor.undo()
    main_text = editor.js("return [...window.ostwEditor.buffers.values()].find(b => b.path.endsWith('/main.ostw')).text")
    checks.check('one undo takes it back from both files', editor.text().startswith('namespace Shapes') and 'Shapes.count = 5;' in main_text, main_text[:300])


def move_item(editor):
    open_file(editor, 'main.ostw')
    editor.outline('Players')
    editor.click_button('Move to namespace…')
    editor.wait_dialog()
    editor.set_field('to', '0')
    editor.dialog_ok()
    editor.settle()
    text = editor.text()
    checks.check('the rule moves into the block, indented', '    rule: "Players"\n    Event.OngoingPlayer\n    {\n        EventPlayer().Polish(2);\n    }\n}' in text, text[-500:])
    checks.check('its old place is gone', text.count('rule: "Players"') == 1, text)
    checks.contains('its page says its namespace', heading_badges(editor), 'in namespace Tools')
    checks.equal('it still compiles', editor.errors(), [])
    # And out again, to after the block.
    editor.click_button('Move to namespace…')
    editor.wait_dialog()
    editor.set_field('to', '')
    editor.dialog_ok()
    editor.settle()
    text = editor.text()
    checks.check('out again: after the block, not indented', text.endswith('}\n\nrule: "Players"\nEvent.OngoingPlayer\n{\n    EventPlayer().Polish(2);\n}\n'), text[-300:])
    checks.equal('no namespace badge out of it', [b for b in heading_badges(editor) if 'namespace' in b], [])
    editor.undo()
    editor.undo()


def broken_using(editor):
    open_file(editor, 'main.ostw')
    editor.js("document.getElementById('mode-code').click()")
    editor.js("""const area = document.getElementById('code-text');
        area.value = area.value.replace('using Tools;', 'using Tools;\\nusing Nowhere;'); area.dispatchEvent(new Event('input'));""")
    editor.js("document.getElementById('mode-basic').click()")
    editor.settle()
    checks.contains('the compiler says there is no such namespace', editor.errors(), "There's no namespace called Nowhere")
    marked = editor.js("""const item = [...document.querySelectorAll('#outline .outline-item')].find(b => b.querySelector('.title > span').textContent === 'Namespaces and usings');
        return !!item?.querySelector('.dot.error');""")
    checks.check('the outline marks the Namespaces page', marked)
    editor.outline('Namespaces and usings')
    checks.check('the page shows the problem', "There's no namespace called Nowhere" in (editor.js("return document.querySelector('#main .page-problems')?.textContent ?? ''")), '')
    editor.undo()
    checks.equal('undone', editor.errors(), [])


INTERFACES = """namespace Shapes
{
    # Anything that can be hurt.
    interface Hurtable
    {
        void Hurt(Number amount);
        Number Health();
    }

    class Rock
    {
        public Number size = 1;
    }
}

class Box : Shapes.Hurtable
{
    public Number broken;

    public void Hurt(Number amount)
    {
        broken = 1;
    }
}

class Ball : Shapes.Hurtable
{
    public Number health = 5;

    public void Hurt(Number amount)
    {
        health -= amount;
    }

    public Number Health()
    {
        return health;
    }
}

class Crate
{
    public Number wood = 3;
}

globalvar Shapes.Hurtable[] things;

rule: "Go"
{
    things = [new Box(), new Ball()];
    foreach (Shapes.Hurtable thing in things)
        thing.Hurt(1);
}
"""

BOX_NEEDS = "Box doesn't implement Hurtable.Health: add the method Number Health() { ... } to Box"


def list_rows(editor, head):
    """The text of each list row of the card whose head starts with `head`, without its tools."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? [...card.querySelectorAll('li.row')].map(li => li.querySelector('.enum-cells').textContent) : null;""", head)


def list_row_tool(editor, head, name, tool):
    """Clicks a tool of the list row named `name` in the card whose head starts with `head`."""
    found = editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        const row = card && [...card.querySelectorAll('li.row')].find(r => r.querySelector('.enum-name .link, .enum-name .w-type')?.textContent === arguments[1]);
        const button = row && [...row.querySelectorAll('.tools button')].find(b => b.textContent === arguments[2]);
        if (!button || button.disabled) return false; button.click(); return true;""", head, name, tool)
    if not found:
        raise RuntimeError(f'no {tool} for {name} in {head}')
    time.sleep(0.3)


def dialog_choices(editor, key):
    return editor.js("""const input = document.querySelector(`dialog.ask-dialog [data-key="${arguments[0]}"]`);
        return input ? [...input.options].map(option => [option.value, option.textContent]) : null;""", key)


def qualified_interfaces(editor):
    """Classes that name an interface with its namespace: the pages know it is the interface, not a class extended."""
    folder = write_project('namespaces-interfaces', {'main.ostw': INTERFACES})
    editor.open(*restart_server(folder / 'main.ostw'))
    checks.equal('the compiler reads it', editor.errors(), [BOX_NEEDS])
    editor.outline('Box')
    checks.equal('Shapes.Hurtable is not a class Box extends', heading_badges(editor), [])
    checks.equal('it is what Box implements', list_rows(editor, 'IMPLEMENTS'), ['Hurtable' + BOX_NEEDS])
    editor.outline('Hurtable')
    checks.equal('the interface lists the classes that name it with its namespace', list_rows(editor, 'CLASSES'),
                 ['BallHas every method.', 'BoxNeeds Health().'])
    before = editor.text()
    list_row_tool(editor, 'CLASSES', 'Box', 'Add missing methods')
    editor.settle()
    checks.check('Add missing methods', 'public Number Health()\n    {\n        return 0;\n    }' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Crate')
    editor.click_button('+ Implement an interface')
    editor.wait_dialog()
    checks.equal('outside Shapes, the dialog names it with its namespace', dialog_choices(editor, 'name'),
                 [['Hurtable', 'Shapes.Hurtable: Hurt(Number amount), Health()']])
    editor.dialog_ok()
    editor.settle()
    checks.check('and writes it so', 'class Crate : Shapes.Hurtable\n' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [BOX_NEEDS])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Rock')
    editor.click_button('+ Implement an interface')
    editor.wait_dialog()
    checks.equal('inside Shapes, its name alone', dialog_choices(editor, 'name'), [['Hurtable', 'Hurtable: Hurt(Number amount), Health()']])
    editor.dialog_ok()
    editor.settle()
    checks.check('written alone', '    class Rock : Hurtable\n' in editor.text(), editor.text())
    checks.equal('it compiles too', editor.errors(), [BOX_NEEDS])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def main():
    folder = write_project('namespaces-main', {'main.ostw': MAIN, 'shapes.ostw': SHAPES})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            for label, group in [('outline and rows', outline_and_rows), ('picker', picker), ('listener page', listener_page),
                                 ('namespaces page', namespaces_page), ('rename namespace', rename_namespace), ('move item', move_item),
                                 ('broken using', broken_using), ('interfaces named with their namespace', qualified_interfaces)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'namespaces-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
