"""Who can use a class's members on its page: public, protected or private, as the compiler has it when the member
doesn't say (a method is public, a field private). Run: python3 test_access.py (it starts the test server itself, on a
copy of its project in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """class Zombie
{
    Number armor = 5;
    public Number health = 100;
    protected Number speed;

    void Heal()
    {
        armor = 5;
    }

    private void Rot()
    {
    }

    Number Scaled(Number by): armor * by;

    public virtual void Hit(Number amount)
    {
        health -= amount;
    }
}

class Boss : Zombie
{
    public void Rage()
    {
        speed = 10;
    }
}

globalvar Zombie zombie;
globalvar Number read;

rule: "Use"
{
    zombie = new Zombie();
    zombie.Heal();
    read = zombie.Scaled(2);
    read = zombie.health;
}
"""

ERRORS = "return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'error').map(d => d.message)"

checks = Checks('access')


def card_access(editor, head):
    """{member name: the access its drop-down shows} in the card whose head starts with `head`."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        const out = {};
        for (const row of card ? card.querySelectorAll('li.row') : []) {
          const name = row.querySelector('.enum-name .w-fn, .enum-name .w-var')?.textContent;
          const access = row.querySelector('select.access')?.value ?? row.querySelector('.access-text:not(.kind-text)')?.textContent;
          if (name) out[name] = access;
        }
        return out;""", head)


def set_access(editor, head, name, access):
    """Picks `access` in the drop-down of the member `name` (in the card whose head starts with `head`)."""
    found = editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        const row = card && [...card.querySelectorAll('li.row')].find(r => r.querySelector('.enum-name .w-fn, .enum-name .w-var')?.textContent === arguments[1]);
        const select = row?.querySelector('select.access');
        if (!select) return false;
        select.value = arguments[2]; select.dispatchEvent(new Event('change')); return true;""", head, name, access)
    if not found:
        raise RuntimeError(f'no access drop-down for {name} in {head}')
    time.sleep(0.3)


def answer(editor, value):
    """Answers the open question with the button of that value; gives back the question's text."""
    editor.wait("return document.querySelector('dialog.ask-dialog[open]')", message='a question')
    message = editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")
    editor.js("document.querySelector(`dialog.ask-dialog[open] button[value=\"${arguments[0]}\"]`).click()", value)
    time.sleep(0.3)
    editor.settle()
    return message


def class_page(editor):
    editor.outline('Zombie')
    checks.equal('fields: private without a word, as written otherwise', card_access(editor, 'FIELDS'),
                 {'armor': 'private', 'health': 'public', 'speed': 'protected'})
    checks.equal('methods: public without a word, a macro with parameters too', card_access(editor, 'METHODS'),
                 {'Heal': 'public', 'Rot': 'private', 'Scaled': 'public', 'Hit': 'public'})
    title = editor.js("return document.querySelector('#main select.access').title")
    checks.check('the drop-down says what no word means', 'Without the word, a method is public and a field private.' in title, title)


def inherited(editor):
    editor.outline('Boss')
    checks.equal('what Boss gets from Zombie, with who can use it', card_access(editor, 'FROM Zombie'), {
        'armor': 'private', 'health': 'public', 'speed': 'protected',
        'Heal': 'public', 'Rot': 'private', 'Scaled': 'public', 'Hit': 'public'})

    # A public method without the word is still Boss's: its name is taken.
    editor.click_button('+ Add method')
    editor.wait_dialog()
    editor.set_field('name', 'Heal')
    editor.dialog_ok()
    checks.equal('a method Boss gets is refused', editor.dialog_problem(), 'Boss already gets Heal from Zombie. Pick another name.')
    editor.set_field('name', 'Hit')
    editor.dialog_ok()
    checks.check('a virtual one points to Override', 'use Override' in (editor.dialog_problem() or ''), editor.dialog_problem())
    editor.dialog_cancel()

    before = editor.text()
    editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith('FROM Zombie'));
        const row = [...card.querySelectorAll('li.row')].find(r => r.querySelector('.enum-name .w-fn')?.textContent === 'Hit');
        [...row.querySelectorAll('.tools button')].find(b => b.textContent === 'Override').click();""")
    time.sleep(0.3)
    editor.settle()
    checks.check('an override keeps the access', 'public override void Hit(Number amount)' in editor.text(), editor.text())
    editor.undo()
    checks.equal('undo takes it back', editor.text(), before)


def change_access(editor):
    editor.outline('Zombie')
    before = editor.text()

    # Heal is public without the word: making it private asks, because the rule uses it.
    set_access(editor, 'METHODS', 'Heal', 'private')
    message = answer(editor, 'cancel')
    checks.check('making a used method private asks first', 'Make Zombie.Heal private?' in message and 'zombie.Heal();' in message, message)
    checks.equal('cancel changes nothing', editor.text(), before)
    checks.equal('and the drop-down goes back', card_access(editor, 'METHODS')['Heal'], 'public')
    set_access(editor, 'METHODS', 'Heal', 'protected')
    message = answer(editor, 'change')
    checks.check('protected asks too', 'Make Zombie.Heal protected?' in message, message)
    checks.check('the word is written', '    protected void Heal()\n' in editor.text(), editor.text())
    checks.equal('it shows', card_access(editor, 'METHODS')['Heal'], 'protected')
    checks.check('and the compiler says where it broke', any('Heal' in error for error in editor.errors()), editor.errors())
    editor.undo()
    checks.equal('undo takes it back', editor.text(), before)

    # A method nothing outside uses: no question.
    set_access(editor, 'METHODS', 'Rot', 'public')
    checks.check('a written word is replaced', '    public void Rot()\n' in editor.text(), editor.text())
    editor.undo()
    set_access(editor, 'METHODS', 'Scaled', 'private')
    message = answer(editor, 'change')
    checks.check('a macro with parameters is public too', 'Make Zombie.Scaled private?' in message, message)
    checks.check('its word is written', '    private Number Scaled(Number by): armor * by;\n' in editor.text(), editor.text())
    editor.undo()

    # armor is private without the word: making it public adds the word, with no question.
    set_access(editor, 'FIELDS', 'armor', 'public')
    checks.check('a field made public', '    public Number armor = 5;\n' in editor.text(), editor.text())
    checks.check('no question for more access', not editor.dialog_open())
    editor.undo()
    checks.equal('back to the start', editor.text(), before)
    checks.equal('no problems', editor.errors(), [])


def main():
    folder = write_project('access-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            checks.equal('the test mode compiles', editor.js(ERRORS), [])
            for label, group in [('class page', class_page), ('inherited', inherited), ('change access', change_access)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'access-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
