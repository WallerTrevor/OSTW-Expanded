"""The editor and constraints on type parameters (class Pool<T> where T : Damageable): the TYPE PARAMETERS card of a
generic class's, struct's, record's and method's page, its "+ Constraint" dialog and the buttons that take one away,
the header's badge, a generic method's heading, the hover of a call through a T value, the picker's group of a T
value's methods, and a mistake's message on its row. Run: python3 test_constraints.py (it starts the test server itself,
on a copy of its project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """# Takes damage.
interface Damageable
{
    void TakeDamage(Number amount);
}

interface Healable
{
    void Heal(Number amount);
}

class Enemy
{
    public Number Health = 100;
}

class Zombie : Enemy, Damageable
{
    public void TakeDamage(Number amount)
    {
        Health -= amount;
    }
}

class Pool<T> where T : Damageable
{
    public T Leader;
    public T[] Items = [];

    public void HitAll(Number amount)
    {
        foreach (T item in Items)
            item.TakeDamage(amount);
        Leader.TakeDamage(amount);
    }
}

class Horde<T>
{
    public T[] Members = [];
}

struct Slot<T> where T : Damageable
{
    public T Item;
}

record Pair<T>(T Left, T Right);

void HitEach<T>(T[] targets) where T : Damageable
{
    foreach (T target in targets)
        target.TakeDamage(1);
}

void Touch<T>(T value)
{
}

globalvar Pool<Zombie> pool;
globalvar Zombie[] zombies;

rule: "Start"
{
    pool = new Pool<Zombie>();
    pool.HitAll(5);
    HitEach(zombies);
}
"""

# A where clause that names what can't be a constraint, and a type given for T that doesn't fit.
MISTAKES = """interface Damageable
{
    void TakeDamage(Number amount);
}

class Wrong<T> where T : Number
{
}

class Pool<T> where T : Damageable
{
}

globalvar Pool<Number> numbers;
"""

checks = Checks('constraints')


def heading(editor):
    return editor.js("return document.querySelector('#main h1')?.textContent ?? null")


def card_heads(editor):
    return editor.js("return [...document.querySelectorAll('#main section.card .card-head')].map(e => e.firstChild.textContent)")


def badges(editor):
    return editor.js("return [...document.querySelectorAll('#main .rule-head .badge')].map(e => e.textContent)")


def parameter_rows(editor):
    """The TYPE PARAMETERS card: [name, its constraints (the chips), the rest of the row's words] for each row."""
    return editor.js("""const card = document.querySelector('#main section.card.type-parameters');
        return card ? [...card.querySelectorAll('li.row')].map(li => [li.querySelector('.enum-name').textContent,
          [...li.querySelectorAll('.constraint-chip button.link')].map(b => b.textContent),
          [...li.querySelectorAll('.enum-cells > .muted, .constraint-list > .muted, .message')].map(e => e.textContent.trim()).join(' ')]) : null;""")


def add_constraint(editor, param, choice):
    """Clicks "+ Constraint" on the type parameter's row and answers the dialog with the choice; gives back what it offered."""
    editor.js("""const card = document.querySelector('#main section.card.type-parameters');
        const row = [...card.querySelectorAll('li.row')].find(li => li.querySelector('.enum-name').textContent === arguments[0]);
        [...row.querySelectorAll('.tools button')].find(b => b.textContent === '+ Constraint').click();""", param)
    editor.wait_dialog()
    offered = editor.js("return [...document.querySelectorAll('dialog.ask-dialog [data-key=\"type\"] option')].map(o => o.value)")
    message = editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")
    if choice is None:
        editor.dialog_cancel()
    else:
        editor.set_field('type', choice)
        editor.dialog_ok()
        editor.settle()
    return offered, message


def remove_constraint(editor, param, type_name):
    found = editor.js("""const card = document.querySelector('#main section.card.type-parameters');
        const row = [...card.querySelectorAll('li.row')].find(li => li.querySelector('.enum-name').textContent === arguments[0]);
        const chip = row && [...row.querySelectorAll('.constraint-chip')].find(c => c.querySelector('button.link').textContent === arguments[1]);
        if (!chip) return false; chip.querySelector('.constraint-remove').click(); return true;""", param, type_name)
    if not found:
        raise RuntimeError(f'no constraint {type_name} on {param}')
    editor.settle()


def wait_for(editor, piece, present=True, timeout=60):
    editor.wait("const s = window.ostwEditor; return s.buffers.get(s.current).text.includes(arguments[0]) === arguments[1]", piece, present,
                timeout=timeout, message=('the change ' if present else 'the removal of ') + piece)
    editor.settle()


def open_method(editor, class_name, method_name):
    """Opens a method's page from its class's page."""
    editor.outline(class_name)
    found = editor.js("""const row = [...document.querySelectorAll('#main section.card li.row')].find(li => li.textContent.includes(arguments[0] + '('));
        const button = row && [...row.querySelectorAll('.tools button')].find(b => b.textContent === 'Open');
        if (!button) return false; button.click(); return true;""", method_name)
    if not found:
        raise RuntimeError(f'no method {method_name} to open')
    time.sleep(0.2)
    editor.settle()


def class_page(editor):
    editor.outline('Pool')
    checks.equal('its heading', heading(editor), 'Class: Pool')
    checks.contains('the badge says the where clause', badges(editor), '<T> where T : Damageable')
    heads = card_heads(editor)
    checks.check('TYPE PARAMETERS comes before FIELDS', 'TYPE PARAMETERS (1)' in heads and heads.index('TYPE PARAMETERS (1)') < heads.index('FIELDS (2)'), heads)
    checks.equal('T, what it must be, and what its values have', parameter_rows(editor),
                 [['T', ['Damageable'], "A type given for T must implement Damageable, and T's values have its methods."]])
    editor.outline('Zombie')
    checks.lacks('a class without type parameters has no card', card_heads(editor), 'TYPE PARAMETERS (1)')


def add_and_remove(editor):
    editor.outline('Horde')
    before = editor.text()
    checks.equal('none yet: any type', parameter_rows(editor),
                 [['T', [], "Any type. T's values have no methods of their own: a constraint gives them some."]])
    # The card's own button: Horde has one type parameter, so it asks only what T must be.
    editor.click_button('+ Add constraint')
    editor.wait_dialog()
    checks.check('it asks what T must be', 'What must T be?' in editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent"))
    editor.dialog_cancel()
    offered, message = add_constraint(editor, 'T', 'Damageable')
    checks.equal('interfaces first, then the classes', offered, ['Damageable', 'Healable', 'Enemy', 'Horde', 'Pool', 'Zombie'])
    checks.check('the dialog says what a constraint does', 'must then implement the interface, or be the class or extend it' in message, message)
    wait_for(editor, 'class Horde<T> where T : Damageable\n{')
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('the row', parameter_rows(editor)[0][1], ['Damageable'])
    checks.check('the toast', 'A type given for T must implement Damageable now' in (editor.toast() or ''), editor.toast())

    offered, _ = add_constraint(editor, 'T', 'Enemy')
    checks.lacks('what it has is not offered again', offered, 'Damageable')
    wait_for(editor, 'class Horde<T> where T : Damageable, Enemy\n{')
    checks.equal('a class too', parameter_rows(editor),
                 [['T', ['Damageable', 'Enemy'], "A type given for T must implement Damageable and be Enemy or a class that extends it, and T's values have their methods."]])
    offered, _ = add_constraint(editor, 'T', None)
    checks.equal('one class at most: only interfaces now', offered, ['Healable'])

    remove_constraint(editor, 'T', 'Damageable')
    wait_for(editor, 'class Horde<T> where T : Enemy\n{')
    checks.check('the toast', 'T no longer has to implement Damageable' in (editor.toast() or ''), editor.toast())
    remove_constraint(editor, 'T', 'Enemy')
    wait_for(editor, 'class Horde<T>\n{')
    checks.equal('the last one takes the clause with it', editor.text(), before)
    editor.undo()
    checks.check('undo brings it back', 'class Horde<T> where T : Enemy\n{' in editor.text(), editor.text()[600:800])
    editor.undo()
    editor.undo()
    editor.undo()
    checks.equal('undo, each step', editor.text(), before)


def struct_and_record(editor):
    editor.outline('Slot')
    checks.equal('a struct has the card', parameter_rows(editor), [['T', ['Damageable'], "A type given for T must implement Damageable, and T's values have its methods."]])
    checks.contains('and the badge', badges(editor), '<T> where T : Damageable')
    editor.outline('Pair')
    before = editor.text()
    checks.equal('a record too', parameter_rows(editor)[0][:2], ['T', []])
    add_constraint(editor, 'T', 'Damageable')
    wait_for(editor, 'record Pair<T>(T Left, T Right) where T : Damageable;')
    checks.equal('after its values', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def function_page(editor):
    editor.outline('HitEach')
    checks.equal('its heading has its type parameter', heading(editor), 'Function: HitEach<T>(T[] targets)')
    checks.equal('and the card', parameter_rows(editor), [['T', ['Damageable'], "A type given for T must implement Damageable, and T's values have its methods."]])
    before = editor.text()
    remove_constraint(editor, 'T', 'Damageable')
    wait_for(editor, 'void HitEach<T>(T[] targets)\n{')
    errors = editor.errors()
    checks.check('without it, T has no methods: the message says how it gets them', any(
        'T has no methods: a type parameter gets them from a constraint, as in where T : Damageable' in error for error in errors), errors)
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Touch')
    add_constraint(editor, 'T', 'Healable')
    wait_for(editor, 'void Touch<T>(T value) where T : Healable\n{')
    checks.equal('after its parameters', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def method_page(editor):
    open_method(editor, 'Pool', 'HitAll')
    checks.equal('its heading', heading(editor), 'Method: Pool.HitAll(Number amount)')
    checks.lacks("the class's type parameters are on the class's page", card_heads(editor), 'TYPE PARAMETERS (1)')
    titled = editor.js("return [...document.querySelectorAll('#main section.actions li.row .words [title]')].map(e => [e.textContent, e.title])")
    calls = [title for text, title in titled if text.startswith('item.TakeDamage') or text.startswith('Leader.TakeDamage')]
    checks.equal('each call through a T says what it runs', calls, [
        "Damageable's TakeDamage: it runs the TakeDamage of the class T is where this runs (where T : Damageable)"] * 2)


def picker(editor):
    open_method(editor, 'Pool', 'HitAll')
    before = editor.text()
    editor.open_picker('+ Add action')
    entries = editor.picker_groups().get('Methods of type parameters')
    # Not item: a foreach's variable exists only inside its loop.
    checks.equal("each T value's methods, from its constraint", entries, ['Leader.TakeDamage (Damageable)'])
    editor.hover_entry('Leader.TakeDamage (Damageable)')
    doc = editor.picker_doc()
    checks.check('its help says which method runs', "Damageable's TakeDamage, on Leader, a T: it runs the TakeDamage of the class T is where this runs." in doc, doc)
    editor.pick('Leader.TakeDamage (Damageable)')
    editor.js("""const box = document.querySelector('#main textarea.inline-edit');
        if (box) box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));""")
    editor.settle()
    checks.check('it adds the call', 'Leader.TakeDamage(0);' in editor.text(), editor.text()[500:900])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Start')
    editor.open_picker('+ Add action')
    checks.equal('not in a rule: nothing there is a T', editor.picker_groups().get('Methods of type parameters'), None)
    editor.close_picker()


def mistakes(editor):
    editor.outline('Wrong')
    checks.equal("the compiler's words on the row", parameter_rows(editor),
                 [['T', [], 'Number can\'t be a constraint: a constraint is an interface or a class']])
    checks.contains('a type given that does not fit', editor.errors(), "Number can't be Pool's T: T must implement Damageable (where T : Damageable)")


def main():
    folder = write_project('constraints-main', {'main.ostw': MAIN})
    wrong = write_project('constraints-mistakes', {'main.ostw': MISTAKES})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            checks.equal('the test mode compiles', editor.errors(), [])
            for label, group in [('class page', class_page), ('add and remove', add_and_remove), ('struct and record', struct_and_record),
                                 ('function page', function_page), ('method page', method_page), ('picker', picker)]:
                checks.run(label, lambda: group(editor))
            editor.open(*restart_server(wrong))
            checks.run('mistakes', lambda: mistakes(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'constraints-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
