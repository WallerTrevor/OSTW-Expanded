"""The editor and class modifiers: abstract and sealed classes (the drop-down in a class's head), abstract methods
(shown without actions, "Override them" for a class that lacks them, "+ Add method" offering abstract), sealed
overrides, and readonly and const fields and variables. Run: python3 test_class_modifiers.py (it starts the test server
itself, on a copy of its project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """abstract class Enemy
{
    public Number health = 100;
    public readonly Number maxHealth = 100;
    public const Number Limit = 20;
    public Number damage = 10;
    public abstract Number Speed();
    public abstract void Attack(Player target);

    public constructor()
    {
        maxHealth = 100;
    }
}

class Zombie : Enemy
{
    public override Number Speed()
    {
        return 5;
    }

    public override void Attack(Player target)
    {
        health -= 1;
        Damage(target, null, damage);
    }
}

class Runner : Enemy
{
    public sealed override Number Speed()
    {
        return 9;
    }
}

sealed class Boss
{
    public Number phase;
}

globalvar readonly Number startWave = 1;
const Number MaxZombies = 20;
globalvar Enemy enemy;

rule: "Use"
{
    enemy = new Zombie();
    enemy.Attack(HostPlayer());
}
"""

checks = Checks('class modifiers')

# Runner doesn't override Attack yet: the project's one error, until "Override it" adds it.
RUNNER_ERROR = ("Runner doesn't override Enemy.Attack, which is abstract: add public override void Attack(Player target) { ... } to Runner,"
                " or make Runner abstract")


def card_kinds(editor, head):
    """{member name: its kind, as its drop-down or text shows it} in the card whose head starts with `head`."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        const out = {};
        for (const row of card ? card.querySelectorAll('li.row') : []) {
          const name = row.querySelector('.enum-name .w-fn, .enum-name .w-var')?.textContent;
          const kind = row.querySelector('select.kind')?.value ?? row.querySelector('.kind-text')?.textContent;
          if (name) out[name] = kind;
        }
        return out;""", head)


def row_tools(editor, head, name):
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        const row = card && [...card.querySelectorAll('li.row')].find(r => r.querySelector('.enum-name .w-fn, .enum-name .w-var')?.textContent === arguments[1]);
        return row && [...row.querySelectorAll('.tools button')].map(b => b.textContent);""", head, name)


def row_tags(editor, head, name):
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        const row = card && [...card.querySelectorAll('li.row')].find(r => r.querySelector('.enum-name .w-fn, .enum-name .w-var')?.textContent === arguments[1]);
        return row && [...row.querySelectorAll('.member-tag')].map(t => t.textContent);""", head, name)


def set_kind(editor, head, name, kind):
    """Picks `kind` in the kind drop-down of the member `name` (in the card whose head starts with `head`)."""
    found = editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        const row = card && [...card.querySelectorAll('li.row')].find(r => r.querySelector('.enum-name .w-fn, .enum-name .w-var')?.textContent === arguments[1]);
        const select = row?.querySelector('select.kind');
        if (!select) return false;
        select.value = arguments[2]; select.dispatchEvent(new Event('change')); return true;""", head, name, kind)
    if not found:
        raise RuntimeError(f'no kind drop-down for {name} in {head}')
    time.sleep(0.3)


def class_kind(editor):
    return editor.js("return document.querySelector('#main .rule-head select.class-kind')?.value ?? null")


def set_class_kind(editor, kind):
    editor.js("""const select = document.querySelector('#main .rule-head select.class-kind');
        select.value = arguments[0]; select.dispatchEvent(new Event('change'));""", kind)
    time.sleep(0.3)


def answer(editor, value):
    """Answers the open question with the button of that value; gives back the question's text."""
    editor.wait("return document.querySelector('dialog.ask-dialog[open]')", message='a question')
    message = editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")
    editor.js("document.querySelector(`dialog.ask-dialog[open] button[value=\"${arguments[0]}\"]`).click()", value)
    time.sleep(0.3)
    editor.settle()
    return message


def wait_for_text(editor, piece, timeout=60):
    """Waits until the file has `piece` in it (a change applies after the compiler checks it)."""
    editor.wait("const s = window.ostwEditor; return s.buffers.get(s.current).text.includes(arguments[0])", piece, timeout=timeout,
                message='the change ' + piece)
    editor.settle()


def note(editor, selector):
    return editor.js("return document.querySelector(arguments[0])?.textContent ?? null", selector)


def abstract_class_page(editor):
    editor.outline('Enemy')
    checks.equal('the head says abstract', class_kind(editor), 'abstract')
    checks.equal('field kinds', card_kinds(editor, 'FIELDS'), {'health': '', 'maxHealth': 'readonly', 'Limit': 'const', 'damage': ''})
    kinds = card_kinds(editor, 'METHODS')
    checks.equal('abstract methods show their kind as text', [kinds.get('Speed'), kinds.get('Attack')], ['abstract', 'abstract'])
    checks.lacks('an abstract method has no Open', row_tools(editor, 'METHODS', 'Speed'), 'Open')
    checks.lacks('the kind is not a tag too', row_tags(editor, 'METHODS', 'Speed') or [], 'abstract')
    checks.equal('an abstract class owes no overrides', note(editor, '#main .needs-overrides'), None)
    bottom = note(editor, '#main .enum-note') or ''
    checks.check('the note says code makes the classes that extend it', 'Enemy is abstract: code doesn\'t make one itself' in bottom, bottom)


def missing_overrides(editor):
    editor.outline('Runner')
    checks.equal('it compiles with only the missing override', editor.errors(), [RUNNER_ERROR])
    owed = note(editor, '#main .needs-overrides') or ''
    checks.check('the page says what it must override', 'Runner gets an abstract method it must override: Enemy.Attack(Player target).' in owed, owed)
    problem = note(editor, '#main .page-problems') or ''
    checks.check("the compiler's error shows under the head", "Runner doesn't override Enemy.Attack" in problem, problem)
    checks.contains('the inherited row says so', row_tags(editor, 'FROM Enemy', 'Attack'), 'Runner must override it')
    checks.equal('a sealed override', card_kinds(editor, 'METHODS'), {'Speed': 'sealed'})
    before = editor.text()
    editor.click_button('Override it', '#main .needs-overrides')
    wait_for_text(editor, 'void Attack(Player target)\n    {\n    }')
    checks.check('it adds the override with no actions', 'public override void Attack(Player target)\n    {\n    }' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    checks.check('it says what it added', 'Added Attack to Runner' in (editor.toast() or ''), editor.toast())
    editor.undo()
    checks.equal('undo', editor.text(), before)


def class_kinds(editor):
    before = editor.text()
    editor.outline('Enemy')
    set_class_kind(editor, '')
    checks.check('an abstract class with abstract methods stays abstract', 'Speed, Attack are abstract' in (editor.toast() or ''), editor.toast())
    checks.equal('and nothing changes', editor.text(), before)
    checks.equal('the drop-down goes back', class_kind(editor), 'abstract')
    set_class_kind(editor, 'sealed')
    checks.check('a class that others extend is not sealed', 'Runner, Zombie extend Enemy' in (editor.toast() or ''), editor.toast())
    checks.equal('nothing changes', editor.text(), before)

    editor.outline('Zombie')
    set_class_kind(editor, 'sealed')
    wait_for_text(editor, 'sealed class Zombie : Enemy')
    checks.equal('sealing a class nobody extends', editor.errors(), [RUNNER_ERROR])
    checks.check('it says so', 'Zombie is sealed' in (editor.toast() or ''), editor.toast())
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # The rule makes a Zombie: an abstract Zombie breaks it, so the editor asks first.
    editor.outline('Zombie')
    set_class_kind(editor, 'abstract')
    message = answer(editor, 'cancel')
    checks.check('making a class that code makes abstract asks first', 'Make Zombie an abstract class?' in message and 'new Zombie()' in message, message)
    checks.equal('cancel changes nothing', editor.text(), before)
    set_class_kind(editor, 'abstract')
    answer(editor, 'change')
    checks.check('change anyway writes it', 'abstract class Zombie : Enemy' in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Boss')
    checks.equal('a sealed class', class_kind(editor), 'sealed')
    set_class_kind(editor, '')
    wait_for_text(editor, '\nclass Boss\n')
    checks.check('the word goes', 'sealed class Boss' not in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before)


def field_kinds(editor):
    before = editor.text()
    editor.outline('Enemy')
    set_kind(editor, 'FIELDS', 'damage', 'const')
    wait_for_text(editor, 'public const Number damage = 10;')
    checks.equal('a const field compiles', editor.errors(), [RUNNER_ERROR])
    checks.check('it says how code uses it', 'Enemy.damage is const' in (editor.toast() or ''), editor.toast())
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # Zombie.Attack sets health: readonly breaks it, so the editor asks.
    editor.outline('Enemy')
    set_kind(editor, 'FIELDS', 'health', 'readonly')
    message = answer(editor, 'cancel')
    checks.check('a readonly field that code sets asks first', 'Make Enemy.health each Enemy, readonly?' in message and 'health -= 1;' in message
                 and 'Only its starting value and the constructors of Enemy and the classes that extend it can set a readonly field.' in message, message)
    checks.equal('cancel changes nothing', editor.text(), before)
    checks.equal('the drop-down goes back', card_kinds(editor, 'FIELDS')['health'], '')

    set_kind(editor, 'FIELDS', 'damage', 'static readonly')
    wait_for_text(editor, 'public static readonly Number damage = 10;')
    checks.check('static and readonly together, in order', 'public static readonly Number damage = 10;' in editor.text(), editor.text())
    editor.undo()

    set_kind(editor, 'FIELDS', 'maxHealth', '')
    wait_for_text(editor, '    public Number maxHealth = 100;')
    checks.check('readonly goes', 'readonly Number maxHealth' not in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Boss')
    set_kind(editor, 'FIELDS', 'phase', 'const')
    checks.check('a const needs its value', 'A const needs its value: give Boss.phase a starting value first' in (editor.toast() or ''), editor.toast())
    checks.equal('nothing changes', editor.text(), before)


def sealed_overrides(editor):
    before = editor.text()
    editor.outline('Zombie')
    checks.equal('overrides have the drop-down', card_kinds(editor, 'METHODS'), {'Speed': '', 'Attack': ''})
    set_kind(editor, 'METHODS', 'Speed', 'sealed')
    wait_for_text(editor, 'public sealed override Number Speed()')
    checks.check('it says so', "the classes that extend Zombie can't override it again" in (editor.toast() or ''), editor.toast())
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Runner')
    set_kind(editor, 'METHODS', 'Speed', '')
    wait_for_text(editor, '    public override Number Speed()')
    checks.check('sealed goes', 'sealed override' not in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo', editor.text(), before)


def add_abstract_method(editor):
    before = editor.text()
    editor.outline('Zombie')
    editor.click_button('+ Add method')
    editor.wait_dialog()
    kinds = editor.js("return [...document.querySelector('dialog.ask-dialog [data-key=\"kind\"]').options].map(o => o.value)")
    checks.lacks('a class that is not abstract has no abstract methods', kinds, 'abstract')
    editor.dialog_cancel()

    editor.outline('Enemy')
    editor.click_button('+ Add method')
    editor.wait_dialog()
    kinds = editor.js("return [...document.querySelector('dialog.ask-dialog [data-key=\"kind\"]').options].map(o => o.value)")
    checks.contains('an abstract class offers abstract', kinds, 'abstract')
    editor.set_field('name', 'Roar')
    editor.set_field('kind', 'abstract')
    editor.set_field('access', 'private')
    editor.dialog_ok()
    checks.check('a private abstract method is refused', 'must see an abstract method' in (editor.dialog_problem() or ''), editor.dialog_problem())
    editor.set_field('access', 'public')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    checks.check('it adds the method without a body', 'public abstract void Roar();' in editor.text(), editor.text())
    checks.check('it says who must override it', 'Runner, Zombie must override it' in (editor.toast() or ''), editor.toast())
    errors = editor.errors()
    checks.check('the classes that extend Enemy must override it', any("Zombie doesn't override Enemy.Roar" in error for error in errors), errors)
    editor.undo()
    checks.equal('undo', editor.text(), before)


def add_class(editor):
    before = editor.text()
    editor.click_button('+ Add class', '#outline')
    editor.wait_dialog()
    checks.lacks('a sealed class is not offered to extend', editor.field('base')['options'], 'Boss')
    checks.contains('an abstract one is', editor.field('base')['options'], 'Enemy')
    editor.set_field('name', 'Crawler')
    editor.set_field('base', 'Boss')
    editor.dialog_ok()
    checks.equal('a sealed class cannot be extended', editor.dialog_problem(), 'Boss is sealed: no class can extend it.')
    editor.set_field('base', 'Enemy')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()
    checks.check('it says what the class must override', 'It must override 2 abstract methods of Enemy' in (editor.toast() or ''), editor.toast())
    owed = note(editor, '#main .needs-overrides') or ''
    checks.check('the new class owes both', 'Enemy.Speed' in owed and 'Enemy.Attack' in owed, owed)
    editor.click_button('Override them', '#main .needs-overrides')
    wait_for_text(editor, 'public override void Attack(Player target)\n    {\n    }\n}')
    checks.check('both overrides, Speed giving back a number', 'public override Number Speed()\n    {\n        return 0;\n    }' in editor.text(), editor.text())
    editor.undo()
    editor.undo()
    checks.equal('undo', editor.text(), before)


def variables_page(editor):
    editor.outline('Global and player variables')
    chips = editor.js("""const out = {};
        for (const tr of document.querySelectorAll('#main tr')) {
          const name = tr.children[0]?.firstChild?.textContent;
          if (name) out[name] = [...tr.querySelectorAll('.member-tag')].map(chip => chip.textContent);
        }
        return out;""")
    checks.equal('a readonly variable', chips.get('startWave'), ['readonly'])
    checks.equal('a const', chips.get('MaxZombies'), ['const'])
    checks.equal('a plain one', chips.get('enemy'), [])


def main():
    folder = write_project('class-modifiers-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            for label, group in [('abstract class page', abstract_class_page), ('missing overrides', missing_overrides),
                                 ('class kinds', class_kinds), ('field kinds', field_kinds), ('sealed overrides', sealed_overrides),
                                 ('add abstract method', add_abstract_method), ('add class', add_class), ('variables page', variables_page)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'class-modifiers-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
