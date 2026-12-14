"""The editor and destructors (Parse/Destructors.cs): a class's WHEN DELETED card (its destructor, then what its owned
fields hold, with the action delete destroys each with), "+ Add destructor", the destructor's own page, deleting it, and
"owned" in the kind drop-down of a class's fields (not a struct's). Run: python3 test_destructors.py (it starts the test
server itself, on a copy of its project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """globalvar Number log;

class Zone
{
    public Number size;
    owned Any glow;
    owned Any label;
    owned Any marker;

    # Makes a zone.
    public constructor(Number size)
    {
        this.size = size;
        glow = CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), size);
        label = CreateHudText(AllPlayers(), "zone");
    }

    # Logs the zone's size.
    destructor()
    {
        log = log * 10 + size;
    }
}

class Trap
{
    public Number damage;
    owned Any ring;

    public constructor()
    {
        ring = CreateEffect(AllPlayers(), Effect.Sphere, Color.Blue, Vector(0, 0, 0), 3);
    }
}

class BigTrap : Trap
{
    public Number radius;
}

struct Spot
{
    public Vector at;
}

globalvar Zone zone;
globalvar Trap trap;

rule: "Use"
{
    zone = new Zone(3);
    trap = new Trap();
    delete zone;
    delete trap;
}
"""

checks = Checks('destructors')

TRAP_DESTRUCTOR = """        ring = CreateEffect(AllPlayers(), Effect.Sphere, Color.Blue, Vector(0, 0, 0), 3);
    }

    destructor()
    {
    }
}"""


def deleted_card(editor):
    """The WHEN DELETED card: its rows' text, its tags, whether it has "+ Add destructor", and its note; None without it."""
    return editor.js("""const card = document.querySelector('#main section.deleted-card');
        if (!card) return null;
        const rows = [...card.querySelectorAll('li.row')];
        return {
          head: card.querySelector('.card-head')?.textContent,
          // A row's words without its tags: "destructor()", "Destroy Effect(glow)".
          rows: rows.map(row => { const name = row.querySelector('.enum-name').cloneNode(true); name.querySelectorAll('.member-tag').forEach(tag => tag.remove()); return name.textContent; }),
          tags: rows.map(row => [...row.querySelectorAll('.member-tag')].map(tag => tag.textContent)),
          warned: rows.map(row => !!row.querySelector('.member-tag.warn')),
          add: [...card.querySelectorAll('button')].some(button => button.textContent === '+ Add destructor'),
          note: card.querySelector('p.class-note')?.textContent ?? null,
          empty: card.querySelector('p.empty-note')?.textContent ?? null,
        };""")


def field_kinds(editor):
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith('FIELDS'));
        const out = {};
        for (const row of card ? card.querySelectorAll('li.row') : []) {
          const name = row.querySelector('.enum-name .w-var')?.textContent;
          if (name) out[name] = row.querySelector('select.kind')?.value;
        }
        return out;""")


def kind_choices(editor, name):
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith('FIELDS'));
        const row = card && [...card.querySelectorAll('li.row')].find(r => r.querySelector('.enum-name .w-var')?.textContent === arguments[0]);
        return row && [...row.querySelector('select.kind').options].map(o => o.value);""", name)


def set_kind(editor, name, kind):
    found = editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith('FIELDS'));
        const row = card && [...card.querySelectorAll('li.row')].find(r => r.querySelector('.enum-name .w-var')?.textContent === arguments[0]);
        const select = row?.querySelector('select.kind');
        if (!select) return false;
        select.value = arguments[1]; select.dispatchEvent(new Event('change')); return true;""", name, kind)
    if not found:
        raise RuntimeError(f'no kind drop-down for {name}')
    time.sleep(0.3)


def destructor_tool(editor, label):
    """Clicks a tool (Open, Delete) of the destructor's row."""
    found = editor.js("""const button = [...document.querySelectorAll('#main section.deleted-card li.destructor-row .tools button')].find(b => b.textContent === arguments[0]);
        if (!button) return false; button.click(); return true;""", label)
    if not found:
        raise RuntimeError('no destructor tool ' + label)
    time.sleep(0.2)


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


def heading(editor):
    return editor.js("return document.querySelector('#main .rule-head h1')?.textContent ?? null")


def warnings(editor):
    editor.errors()
    return editor.js("return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'warning').map(d => d.message)")


def class_page(editor):
    editor.outline('Zone')
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('owned in the kind drop-down', field_kinds(editor), {'size': '', 'glow': 'owned', 'label': 'owned', 'marker': 'owned'})
    card = deleted_card(editor)
    checks.check('the card', card is not None and card['head'].startswith('WHEN DELETED'), card)
    checks.equal('the destructor first, then the owned fields in order', card['rows'],
                 ['destructor()', 'Destroy Effect(glow)', 'Destroy HUD Text(label)', 'Destroy(marker)'])
    checks.equal('what each holds', card['tags'],
                 [['1 action'], ['holds an effect'], ['holds a HUD text'], ['no create action sets it yet']])
    checks.equal('the one no create action sets is a warning', card['warned'], [False, False, False, True])
    checks.check('no second destructor to add', not card['add'], card)
    checks.check('the note says the order', 'its destructor runs first, while its fields can still be read, then what its owned fields hold is destroyed.'
                 in (card['note'] or ''), card['note'])
    checks.contains('the compiler warns of it too', warnings(editor),
                    "marker is owned, but no create action sets it, so delete has nothing to destroy: set it with one, such as marker = CreateEffect(...)")

    editor.outline('Trap')
    card = deleted_card(editor)
    checks.equal('a class without a destructor', card['rows'], ['Destroy Effect(ring)'])
    checks.check('offers one', card['add'], card)

    editor.outline('BigTrap')
    card = deleted_card(editor)
    checks.equal('a class with nothing of its own', card['rows'], [])
    checks.check('runs what the class it extends does', (card['empty'] or '').startswith('Nothing of its own: deleting a BigTrap does what Trap does when deleted.'), card['empty'])

    editor.outline('Spot')
    checks.equal('a struct is never deleted', deleted_card(editor), None)
    checks.equal('and its fields have no kinds to make owned', editor.js("return document.querySelectorAll('#main select.kind').length"), 0)


def destructor_page(editor):
    editor.outline('Zone')
    destructor_tool(editor, 'Open')
    checks.equal('the heading', heading(editor), 'Destructor: when a Zone is deleted')
    checks.equal('its comment', editor.js("return document.querySelector('#main .help-doc')?.textContent ?? null"), "Logs the zone's size.")
    note = editor.js("return document.querySelector('#main .destructor-note')?.textContent ?? null") or ''
    checks.check('the note', 'These actions run when code deletes a Zone (delete zone;), or an object of a class that extends it, while its fields can still be read'
                 in note, note)
    checks.equal('its actions', len(editor.rows()), 1)
    checks.check('the action', 'log' in editor.rows()[0], editor.rows())
    back = editor.js("return document.querySelector('#main .back-link')?.textContent ?? null")
    checks.equal('back to the class', back, '← Class Zone')
    editor.click_button('← Class Zone')
    checks.check('back on the class page', deleted_card(editor) is not None, heading(editor))


def add_destructor(editor):
    before = editor.text()
    editor.outline('Trap')
    editor.click_button('+ Add destructor')
    wait_for(editor, True, TRAP_DESTRUCTOR)
    checks.check('it goes after the constructor', TRAP_DESTRUCTOR in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('it opens the new destructor', heading(editor), 'Destructor: when a Trap is deleted')
    checks.check('it says so', 'Added a destructor to Trap' in (editor.toast() or ''), editor.toast())
    checks.equal('no actions yet', editor.rows(), [])
    editor.click_button('← Class Trap')
    card = deleted_card(editor)
    checks.equal('the card has it', card['rows'], ['destructor()', 'Destroy Effect(ring)'])
    checks.equal('with no actions', card['tags'][0], ['0 actions'])
    checks.check('and offers no other', not card['add'], card)
    editor.undo()
    checks.equal('undo', editor.text(), before)


def delete_destructor(editor):
    before = editor.text()
    editor.outline('Zone')
    destructor_tool(editor, 'Delete')
    message = answer(editor, 'cancel')
    checks.check('it asks first', 'Delete the destructor of Zone?' in message and 'What its owned fields hold is still destroyed.' in message, message)
    checks.equal('cancel changes nothing', editor.text(), before)
    destructor_tool(editor, 'Delete')
    answer(editor, 'delete')
    wait_for(editor, False, 'destructor()')
    checks.check('the destructor goes, with its blank line', '        label = CreateHudText(AllPlayers(), "zone");\n    }\n}' in editor.text(), editor.text())
    checks.check('and its comment', "Logs the zone's size." not in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    card = deleted_card(editor)
    checks.equal('the owned fields stay', card['rows'], ['Destroy Effect(glow)', 'Destroy HUD Text(label)', 'Destroy(marker)'])
    checks.check('one can be added again', card['add'], card)
    editor.undo()
    checks.equal('undo', editor.text(), before)


def constructor_tool(editor, label):
    """Clicks a tool (Open, Delete) of the first constructor's row."""
    found = editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith('CONSTRUCTORS'));
        const button = card && [...card.querySelectorAll('li.row .tools button')].find(b => b.textContent === arguments[0]);
        if (!button) return false; button.click(); return true;""", label)
    if not found:
        raise RuntimeError('no constructor tool ' + label)
    time.sleep(0.2)


def constructor_comment(editor):
    # A '#' comment before a constructor was a parse error in OSTW: now it is the constructor's documentation.
    before = editor.text()
    editor.outline('Zone')
    constructor_tool(editor, 'Open')
    checks.equal('the constructor page', heading(editor), 'Constructor: new Zone(Number size)')
    checks.equal('shows its comment', editor.js("return document.querySelector('#main .help-doc')?.textContent ?? null"), 'Makes a zone.')
    editor.click_button('← Class Zone')
    constructor_tool(editor, 'Delete')
    answer(editor, 'delete')
    wait_for(editor, False, 'public constructor(Number size)')
    checks.check('deleting it takes its comment', '# Makes a zone.' not in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before)


def owned_kind(editor):
    before = editor.text()
    editor.outline('Trap')
    checks.contains('a class offers owned', kind_choices(editor, 'damage'), 'owned')
    checks.contains('and readonly owned', kind_choices(editor, 'damage'), 'readonly owned')
    # Nothing sets damage: owned only warns, so it changes without asking.
    set_kind(editor, 'damage', 'owned')
    wait_for(editor, True, 'public owned Number damage;')
    checks.check('it says so', 'Trap.damage is owned: deleting a Trap destroys what it holds.' in (editor.toast() or ''), editor.toast())
    checks.equal('it compiles', editor.errors(), [])
    card = deleted_card(editor)
    checks.equal('the card has it, in the fields\' order, warned', [card['rows'], card['warned']], [['Destroy(damage)', 'Destroy Effect(ring)'], [True, False]])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # The constructor sets size to a number: owned breaks it, so the editor asks first.
    editor.outline('Zone')
    set_kind(editor, 'size', 'owned')
    message = answer(editor, 'cancel')
    checks.check('a field set to a number asks first', 'Make Zone.size each Zone, owned?' in message and 'this.size = size;' in message
                 and 'Deleting a Zone then destroys what size holds.' in message, message)
    checks.equal('cancel changes nothing', editor.text(), before)
    checks.equal('the drop-down goes back', field_kinds(editor)['size'], '')

    set_kind(editor, 'glow', '')
    wait_for(editor, True, '    Any glow;')
    checks.check('owned goes', 'owned Any glow' not in editor.text(), editor.text())
    checks.equal('the card loses it', deleted_card(editor)['rows'], ['destructor()', 'Destroy HUD Text(label)', 'Destroy(marker)'])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def main():
    folder = write_project('destructors-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            for label, group in [('class page', class_page), ('destructor page', destructor_page), ('add destructor', add_destructor),
                                 ('delete destructor', delete_destructor), ('owned kind', owned_kind), ('constructor comment', constructor_comment)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'destructors-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
