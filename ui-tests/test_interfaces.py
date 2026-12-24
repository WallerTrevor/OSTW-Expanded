"""The editor and interfaces: "interface Damageable { void TakeDamage(Number amount); Number Health(); }", methods that
the classes naming it after ':' ("class Zombie : Enemy, Damageable") each have. Checks the outline, the interface page
(its methods, the interfaces it includes, the classes that implement it and what each needs), the class page (the
IMPLEMENTS card, which interface a method implements, the class it extends among the names after ':'), and adding,
renaming and deleting interfaces and their methods, implementing an interface, adding the methods a class needs and
taking an interface out of a class. Run: python3 test_interfaces.py (it starts the test server itself, on a copy of its
project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """# Anything that can be hurt.
interface Damageable
{
    # Takes health away.
    void TakeDamage(Number amount);
    Number Health();
}

interface Named { String Label(); }

interface Target : Damageable, Named { }

class Enemy
{
    public Number speed = 2;
}

class Zombie : Enemy, Damageable
{
    public Number health = 100;

    public void TakeDamage(Number amount)
    {
        health -= amount;
    }

    public Number Health()
    {
        return health;
    }
}

class Barrel : Damageable
{
    public Number exploded;

    public void TakeDamage(Number amount)
    {
        exploded = 1;
    }
}

class Crate
{
    public Number wood = 3;
}

globalvar Damageable[] targets;

rule: "Hurt everything"
{
    targets = [new Zombie(), new Barrel()];
    foreach (Damageable target in targets)
        target.TakeDamage(10);
}
"""

BARREL_NEEDS = "Barrel doesn't implement Damageable.Health: add the method Number Health() { ... } to Barrel"

checks = Checks('interfaces')


def outline_items(editor, section='Advanced'):
    """[(title, tag, sub)] of an outline section."""
    return editor.js("""const out = []; let inside = false;
        for (const element of document.querySelectorAll('#outline > *')) {
          if (element.matches('h2')) { inside = element.firstChild.textContent === arguments[0]; continue; }
          if (inside && element.matches('.outline-item'))
            out.push([element.querySelector('.title > span').textContent, element.querySelector('.kind-tag')?.textContent ?? null, element.querySelector('.sub')?.textContent ?? null]);
        }
        return out;""", section)


def heading(editor):
    return editor.js("return document.querySelector('#main h1')?.textContent ?? null")


def badges(editor):
    return editor.js("return [...document.querySelectorAll('#main .rule-head .badge')].map(e => e.textContent)")


def card_heads(editor):
    return editor.js("return [...document.querySelectorAll('#main section.card .card-head')].map(e => e.firstChild.textContent)")


def card_rows(editor, head):
    """The text of each row of the card whose head starts with `head`, without its tools."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? [...card.querySelectorAll('li.row')].map(li => li.querySelector('.enum-cells').textContent) : null;""", head)


def notes(editor):
    return editor.js("return [...document.querySelectorAll('#main .muted, #main .empty-note')].map(e => e.textContent).join(' | ')")


def row_tool(editor, head, name, tool):
    """Clicks a tool of the row (in the card whose head starts with `head`) whose name is `name`."""
    found = editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        const row = card && [...card.querySelectorAll('li.row')].find(r => {
          const name = r.querySelector('.enum-name .w-fn, .enum-name .link, .enum-name .w-type');
          return name && name.textContent === arguments[1];
        });
        const button = row && [...row.querySelectorAll('.tools button')].find(b => b.textContent === arguments[2]);
        if (!button || button.disabled) return false; button.click(); return true;""", head, name, tool)
    if not found:
        raise RuntimeError(f'no {tool} for {name} in {head}')
    time.sleep(0.3)


def type_inline(editor, value):
    """Types into the open inline box (a rename) and presses Enter."""
    editor.js("""const box = document.querySelector('#main input.rename'); box.value = arguments[0];
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""", value)
    time.sleep(0.3)


def confirm(editor, value='delete'):
    editor.wait("return document.querySelector('dialog.ask-dialog[open]')", message='a question')
    message = editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")
    editor.js("document.querySelector(`dialog.ask-dialog[open] button[value=\"${arguments[0]}\"]`).click()", value)
    time.sleep(0.3)
    editor.settle()
    return message


def field_label(editor, key):
    return editor.js("""const input = document.querySelector(`dialog.ask-dialog [data-key="${arguments[0]}"]`);
        return input?.closest('label')?.textContent ?? null;""", key)


def choices(editor, key):
    return editor.js("""const input = document.querySelector(`dialog.ask-dialog [data-key="${arguments[0]}"]`);
        return input ? [...input.options].map(option => [option.value, option.textContent]) : null;""", key)


def set_checkbox(editor, key, value):
    editor.js("""const box = document.querySelector(`dialog.ask-dialog [data-key="${arguments[0]}"]`);
        box.checked = arguments[1]; box.dispatchEvent(new Event('change'));""", key, value)


def outline(editor):
    checks.equal('the mode has the one mistake', editor.errors(), [BARREL_NEEDS])
    checks.equal('Advanced lists the interfaces with their methods and classes', outline_items(editor), [
        ['Damageable', 'INTERFACE', '2 methods · 2 classes'],
        ['Named', 'INTERFACE', '1 method · 0 classes'],
        ['Target', 'INTERFACE', '0 methods · 0 classes'],
        ['Enemy', 'CLASS', None],
        ['Zombie', 'CLASS', None],
        ['Barrel', 'CLASS', None],
        ['Crate', 'CLASS', None],
    ])
    checks.check('the class with the mistake is marked', editor.js("""return [...document.querySelectorAll('#outline .outline-item')]
        .find(b => b.querySelector('.title > span').textContent === 'Barrel').querySelector('.dot.error') !== null"""))
    checks.check('Advanced has "+ Add interface"', editor.js(
        "return [...document.querySelectorAll('#outline .outline-add')].some(b => b.textContent === '+ Add interface')"))
    editor.outline('Hurt everything')
    checks.equal('a call through an interface reads like a method call', editor.rows(),
                 ['Set Global Variable(targets, Array(new Zombie(), new Barrel()))', 'For Each(target in Global.targets)', 'target.TakeDamage(10)', 'End'])


def interface_page(editor):
    editor.outline('Damageable')
    checks.equal('heading', heading(editor), 'Interface: Damageable')
    checks.equal('its comment', editor.js("return document.querySelector('#main .help-doc')?.textContent"), 'Anything that can be hurt.')
    # QUERIES: Damageable.All, Count and Where (test_queries.py).
    checks.equal('cards', card_heads(editor), ['METHODS (2)', 'CLASSES (2)', 'QUERIES (3)'])
    checks.equal('its methods, with their comments and what they give back', card_rows(editor, 'METHODS'),
                 ['Takes health away.TakeDamage(Number amount)void', 'Health()Number'])
    checks.equal('the classes that implement it, and what each needs', card_rows(editor, 'CLASSES'),
                 ['BarrelNeeds Health().', 'ZombieHas every method.'])
    checks.check('how code uses it', 'calls damageable.TakeDamage(…): that runs the method of the object\'s class' in notes(editor), notes(editor))

    editor.outline('Target')
    checks.equal('an interface that includes others', badges(editor), ['includes Damageable', 'includes Named'])
    checks.equal('their methods are listed too', card_heads(editor), ['METHODS (0)', 'FROM Damageable (2)', 'FROM Named (1)', 'CLASSES (0)', 'QUERIES (3)'])
    checks.equal('the included methods', card_rows(editor, 'FROM Named'), ['Label()String'])
    checks.check('no class implements it', 'No class implements Target yet, so calling its methods does nothing.' in notes(editor), notes(editor))
    editor.click_button('includes Named')
    checks.equal('a badge opens the included interface', heading(editor), 'Interface: Named')


def class_page(editor):
    editor.outline('Zombie')
    checks.equal('the class it extends is the name after \':\' that is not an interface', badges(editor), ['extends Enemy'])
    checks.equal('its methods say which interface they implement', card_rows(editor, 'METHODS'), [
        'TakeDamage(Number amount)implements Damageablevoidnormalvirtualstaticpublicprotectedprivate',
        'Health()implements DamageableNumbernormalvirtualstaticpublicprotectedprivate'])
    checks.equal('IMPLEMENTS', card_rows(editor, 'IMPLEMENTS'), ['DamageableHas its 2 methods.'])
    checks.contains('what it gets from Enemy is still listed', card_heads(editor), 'FROM Enemy (1)')

    editor.outline('Barrel')
    checks.equal('a missing method shows on its interface\'s row, in the compiler\'s words', card_rows(editor, 'IMPLEMENTS'), ['Damageable' + BARREL_NEEDS])

    editor.outline('Crate')
    checks.equal('a class without interfaces', card_rows(editor, 'IMPLEMENTS'), [])
    checks.check('it can implement one', editor.js("return [...document.querySelectorAll('#main button.add-row')].some(b => b.textContent === '+ Implement an interface')"))


def add_missing(editor):
    before = editor.text()
    editor.outline('Barrel')
    row_tool(editor, 'IMPLEMENTS', 'Damageable', 'Add missing methods')
    editor.settle()
    checks.check('the method it needs is added after its last, with no actions', """        exploded = 1;
    }

    public Number Health()
    {
        return 0;
    }
}""" in editor.text(), editor.text())
    checks.equal('the mistake is gone', editor.errors(), [])
    checks.equal('the method opens', heading(editor), 'Method: Barrel.Health()')
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # From the interface's page.
    editor.outline('Damageable')
    row_tool(editor, 'CLASSES', 'Barrel', 'Add missing methods')
    editor.settle()
    checks.check('the interface\'s page adds them too', 'public Number Health()' in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before)


def implement(editor):
    before = editor.text()
    editor.outline('Crate')
    editor.click_button('+ Implement an interface')
    editor.wait_dialog()
    checks.equal('it offers the interfaces, with their methods', choices(editor, 'name'), [
        ['Damageable', 'Damageable: TakeDamage(Number amount), Health()'],
        ['Named', 'Named: Label()'],
        ['Target', 'Target: TakeDamage(Number amount), Health(), Label()'],
    ])
    editor.set_field('name', 'Named')
    editor.dialog_ok()
    editor.settle()
    checks.check('the interface goes after its name and its method in its body', """class Crate : Named
{
    public Number wood = 3;

    public String Label()
    {
        return "";
    }
}""" in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [BARREL_NEEDS])
    checks.equal('its row', card_rows(editor, 'IMPLEMENTS'), ['NamedHas its method.'])
    checks.equal('the method says so', card_rows(editor, 'METHODS'), ['Label()implements NamedStringnormalvirtualstaticpublicprotectedprivate'])
    editor.undo()
    checks.equal('one undo takes both back', editor.text(), before)

    # An interface that includes others: their methods too. Without the methods: only the name.
    editor.outline('Crate')
    editor.click_button('+ Implement an interface')
    editor.wait_dialog()
    editor.set_field('name', 'Target')
    editor.dialog_ok()
    editor.settle()
    text = editor.text()
    checks.check('the methods of the interfaces it includes', 'class Crate : Target' in text and 'public void TakeDamage(Number amount)\n    {\n    }' in text
                 and 'public Number Health()' in text and 'public String Label()' in text, text)
    checks.equal('it compiles', editor.errors(), [BARREL_NEEDS])
    editor.outline('Target')
    checks.equal('the interface lists it', card_rows(editor, 'CLASSES'), ['CrateHas every method.'])
    editor.undo()

    editor.outline('Crate')
    editor.click_button('+ Implement an interface')
    editor.wait_dialog()
    editor.set_field('name', 'Named')
    set_checkbox(editor, 'stubs', False)
    editor.dialog_ok()
    editor.settle()
    checks.check('only the name', 'class Crate : Named\n{\n    public Number wood = 3;\n}' in editor.text(), editor.text())
    checks.equal('the row says what is missing', card_rows(editor, 'IMPLEMENTS')[0].startswith('Named'), True)
    checks.contains('and the compiler too', editor.errors(), "Crate doesn't implement Named.Label: add the method String Label() { ... } to Crate")
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Zombie')
    editor.click_button('+ Implement an interface')
    editor.wait_dialog()
    checks.equal('only the interfaces it does not implement yet', [value for value, _ in choices(editor, 'name')], ['Named', 'Target'])
    editor.dialog_cancel()


def remove(editor):
    before = editor.text()
    editor.outline('Zombie')
    row_tool(editor, 'IMPLEMENTS', 'Damageable', 'Remove')
    editor.settle()
    checks.check('the last of several goes with its comma', 'class Zombie : Enemy\n{' in editor.text(), editor.text())
    checks.check('its methods stay', 'public Number Health()' in editor.text())
    checks.equal('the class still extends Enemy', badges(editor), ['extends Enemy'])
    editor.undo()

    editor.outline('Barrel')
    row_tool(editor, 'IMPLEMENTS', 'Damageable', 'Remove')
    editor.settle()
    checks.check('the only one goes with the \':\'', 'class Barrel\n{' in editor.text(), editor.text())
    checks.equal('the class has no interface now', card_rows(editor, 'IMPLEMENTS'), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def add_interface(editor):
    before = editor.text()
    editor.click_button('+ Add interface', within='#outline')
    editor.wait_dialog()
    editor.set_field('name', 'Zombie')
    editor.dialog_ok()
    checks.equal('a name in use', editor.dialog_problem(), 'There is already a type called Zombie. Pick another name.')
    editor.set_field('name', 'Spawner')
    editor.dialog_ok()
    editor.settle()
    checks.check('it goes after the last interface', 'interface Target : Damageable, Named { }\n\ninterface Spawner\n{\n}\n\nclass Enemy' in editor.text(), editor.text())
    checks.equal('its page opens', heading(editor), 'Interface: Spawner')

    editor.click_button('+ Add method')
    editor.wait_dialog()
    checks.equal('no class to add it to', editor.js("return !!document.querySelector('dialog.ask-dialog [data-key=stubs]')"), False)
    editor.set_field('name', 'Spawn')
    editor.set_field('returns', 'Vector')
    editor.dialog_ok()
    editor.settle()
    checks.check('the method', 'interface Spawner\n{\n    Vector Spawn();\n}' in editor.text(), editor.text())
    checks.equal('its row', card_rows(editor, 'METHODS'), ['Spawn()Vector'])
    checks.equal('it compiles', editor.errors(), [BARREL_NEEDS])
    editor.undo()
    editor.undo()
    checks.equal('undo', editor.text(), before)


def add_method(editor):
    before = editor.text()
    editor.outline('Damageable')
    editor.click_button('+ Add method')
    editor.wait_dialog()
    editor.set_field('name', 'TakeDamage')
    editor.set_field('params', 'Number hits')
    editor.dialog_ok()
    checks.equal('the same method twice', editor.dialog_problem(), 'Damageable already has a method TakeDamage that takes these types of values.')
    editor.set_field('name', 'Heal')
    editor.set_field('params', 'ref Number amount')
    checks.equal('it offers to add it to the classes', field_label(editor, 'stubs'), 'Add it to Barrel and Zombie too, with no actions yet')
    editor.dialog_ok()
    editor.settle()
    text = editor.text()
    checks.check('the method goes after the last', '    Number Health();\n    void Heal(ref Number amount);\n}' in text, text)
    checks.equal('the classes get it', text.count('public void Heal(ref Number amount)\n    {\n    }'), 2)
    checks.equal('it compiles: they have it', editor.errors(), [BARREL_NEEDS])
    checks.equal('its row', card_rows(editor, 'METHODS')[-1], 'Heal(ref Number amount)void')
    editor.undo()
    checks.equal('one undo takes it all back', editor.text(), before)

    editor.click_button('+ Add method')
    editor.wait_dialog()
    editor.set_field('name', 'Heal')
    set_checkbox(editor, 'stubs', False)
    editor.dialog_ok()
    editor.settle()
    checks.equal('without them the classes need it', card_rows(editor, 'CLASSES'), ['BarrelNeeds Health(), Heal().', 'ZombieNeeds Heal().'])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def rename(editor):
    before = editor.text()
    editor.outline('Damageable')
    row_tool(editor, 'METHODS', 'TakeDamage', 'Rename')
    type_inline(editor, 'Hurt')
    editor.settle()
    text = editor.text()
    checks.equal('the method, the classes\' methods and the call are renamed', [text.count('Hurt('), text.count('TakeDamage')], [4, 0])
    checks.check('the call', 'target.Hurt(10);' in text, text)
    checks.equal('it compiles', editor.errors(), [BARREL_NEEDS])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Damageable')
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Zombie')
    checks.equal('a name in use is refused', editor.text(), before)
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Hurtable')
    editor.settle()
    text = editor.text()
    checks.equal('the interface is renamed everywhere', [text.count('Hurtable'), text.count('Damageable')], [6, 0])
    checks.equal('it compiles', editor.errors(), ["Barrel doesn't implement Hurtable.Health: add the method Number Health() { ... } to Barrel"])
    checks.equal('the outline', [item[0] for item in outline_items(editor)][:3], ['Hurtable', 'Named', 'Target'])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def delete(editor):
    before = editor.text()
    editor.outline('Damageable')
    row_tool(editor, 'METHODS', 'Health', 'Delete')
    message = confirm(editor)
    checks.check('nothing calls it, and the classes keep theirs', 'Nothing calls it. The classes that implement Damageable keep their Health.' in message, message)
    checks.check('it is gone', '    Number Health();\n' not in editor.text() and 'public Number Health()' in editor.text(), editor.text())
    checks.equal('Barrel has all it needs now', editor.errors(), [])
    editor.undo()

    editor.outline('Damageable')
    row_tool(editor, 'METHODS', 'TakeDamage', 'Delete')
    message = confirm(editor, 'cancel')
    checks.check('its call is listed', 'It is called in 1 place' in message and 'target.TakeDamage(10);' in message, message)
    checks.equal('cancel keeps it', editor.text(), before)

    editor.outline('Named')
    editor.click_button('Delete interface')
    message = confirm(editor)
    checks.check('it lists its uses', 'It is used in 1 place' in message and 'interface Target : Damageable, Named' in message, message)
    checks.check('the interface is gone', 'interface Named' not in editor.text(), editor.text())
    checks.equal('the outline drops it', [item[0] for item in outline_items(editor)][:3], ['Damageable', 'Target', 'Enemy'])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def main():
    folder = write_project('interfaces-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            for label, group in [('outline', outline), ('interface page', interface_page), ('class page', class_page),
                                 ('add missing methods', add_missing), ('implement', implement), ('remove', remove),
                                 ('add interface', add_interface), ('add method', add_method), ('rename', rename), ('delete', delete)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'interfaces-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
