"""The editor and the game's checks (Parse/Asserts.cs): assert(condition, message) in a rule, a function... is worded
"Check" as in a test. A build without DEBUG leaves them out: their rows are faded, tagged "Not in this build", and the
Build box says how many and to tick DEBUG, which it offers. A build with DEBUG checks them: each row tells what it adds
("Checked: 17 elements", "compiled 2 times" in a function called twice, "always true"), and so does the Build box. The
picker offers checks on a rule's page ("Checks"), the help says what they do, a test that fails on one says where it is
and goes there, and a project with an assert of its own keeps it. Run: python3 test_asserts.py (it starts the test
server itself, on copies of its projects in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """globalvar Number hp = 5;
globalvar Number shield = 2;

void Heal(Number amount)
{
    hp += amount;
    assert(hp <= 100, "Healed past full");
}

rule: "Damage"
{
    hp -= 10;
    assert(hp >= 0, "Health can't go below zero");
    Heal(5);
    Heal(1);
}

rule: "Shield"
{
    assert(shield > 0);
    assert(1 == 1);
}
"""

# A test that runs the game: Damage's check fails it.
WITH_TEST = MAIN + """
test "Damages"
{
    Wait(0.1);
}
"""

# A project with an assert of its own: the name is its.
OWN = """globalvar Number hp = 5;
globalvar Number told;

void assert(Boolean condition, String message)
{
    if (!condition) { told += 1; SmallMessage(AllPlayers(), told); }
}

rule: "Own"
{
    assert(hp > 10, "Low");
}
"""

DAMAGE_CHECK = 'Check Global.hp  >=  0  ·  Custom String("Health can\'t go below zero")'
HEAL_CHECK = 'Check Global.hp  <=  100  ·  Custom String("Healed past full")'
LEFT_OUT_TITLE = 'Builds without the symbol DEBUG leave the game\'s checks out, condition and all. Tick DEBUG under Build to check them.'
DAMAGES = 'Test "Damages" failed: Health can\'t go below zero. hp >= 0 is false (hp is -5)'

checks = Checks('asserts')


def check_rows(editor):
    """[[words, its check tag, faded]] of the open page's action rows."""
    return editor.js("""return [...document.querySelectorAll('#main section.actions li.row')].map(li => [
        li.querySelector('.words')?.textContent ?? null, li.querySelector('.check-tag')?.textContent ?? null,
        li.classList.contains('check-left-out')]);""")


def tag_title(editor, words):
    return editor.js("""const row = [...document.querySelectorAll('#main section.actions li.row')].find(li => li.querySelector('.words')?.textContent === arguments[0]);
        return row?.querySelector('.check-tag')?.title ?? null;""", words)


def build_box(editor):
    """{ symbols: [[name, ticked]], checks: the checks line, or None }."""
    return editor.js("""const box = document.querySelector('#status .build-box');
        if (!box) return null;
        return { symbols: [...box.querySelectorAll('.build-symbol')].map(label => [label.textContent, label.querySelector('input').checked]),
                 symbolTitles: [...box.querySelectorAll('.build-symbol')].map(label => label.title),
                 checks: box.querySelector('.build-checks')?.textContent ?? null,
                 checksMuted: !!box.querySelector('.build-checks.muted') };""")


def tick(editor, symbol):
    editor.js("""const input = document.querySelector(`#status .build-box input[data-symbol="${arguments[0]}"]`);
        input.checked = !input.checked; input.dispatchEvent(new Event('change'));""", symbol)
    time.sleep(0.4)
    editor.settle()
    editor.errors()


def code(editor):
    return editor.js("return window.ostwEditor.compile.code ?? ''")


def type_code(editor, value):
    editor.js("""const box = document.querySelector('#main textarea.inline-edit'); box.value = arguments[0];
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""", value)
    time.sleep(0.3)


def wait_for(editor, test, piece, timeout=60):
    editor.wait("const s = window.ostwEditor; return s.buffers.get(s.current).text.includes(arguments[0]) === arguments[1]", piece, test,
                timeout=timeout, message=('the change ' if test else 'the removal of ') + piece)
    editor.settle()


def result_details(editor):
    return editor.js("return [...document.querySelectorAll('#main section.test-result .test-detail')].map(e => e.textContent)")


def row_problems(editor):
    return editor.js("""return [...document.querySelectorAll('#main section.actions li.row .message')]
        .map(m => [m.closest('li.row').querySelector('.words')?.textContent ?? null, m.textContent]);""")


def release(editor):
    checks.equal('no problems', editor.errors(), [])
    editor.outline('Damage')
    checks.equal("a check in a rule: worded Check, faded and tagged, as this build leaves it out", check_rows(editor)[1], [DAMAGE_CHECK, 'Not in this build', True])
    checks.equal('the other rows are as they were', [row[1:] for row in check_rows(editor) if row[0] != DAMAGE_CHECK], [[None, False]] * 3)
    checks.equal("the tag says why, and what to do", tag_title(editor, DAMAGE_CHECK), LEFT_OUT_TITLE)
    editor.outline('Heal')
    checks.equal("in a function too", check_rows(editor)[1], [HEAL_CHECK, 'Not in this build', True])
    box = build_box(editor)
    checks.equal('the Build box: DEBUG offered, not ticked, and the checks left out',
                 [box['symbols'], box['checks'], box['checksMuted']],
                 [[['DEBUG', False]], '4 checks (assert) left out of this build: tick DEBUG to check them.', True])
    checks.equal("DEBUG's title says what it does to them", box['symbolTitles'][0],
                 "This build doesn't have DEBUG: the lines after #if DEBUG are not built, and the game's 4 checks (assert) are left out.")
    checks.check('nothing of them in the workshop code', 'Check failed' not in code(editor) and 'Global.hp < 0' not in code(editor), code(editor)[:2000])

    # The help: what a check in the game's code does.
    editor.outline('Damage')
    editor.click_row(DAMAGE_CHECK)
    found = editor.help()
    checks.equal("the help's name", found['name'], 'Check (assert)')
    checks.check('the help says builds with DEBUG check it, and others leave it out',
                 'in builds with the symbol DEBUG' in (found['doc'] or '') and 'Builds without DEBUG leave it out' in (found['doc'] or ''), found['doc'])
    checks.equal('its values: the condition and the message', len(found['params']), 2)


def debug(editor):
    tick(editor, 'DEBUG')
    checks.equal('no problems with DEBUG', editor.errors(), [])
    box = build_box(editor)
    checks.equal('the Build box: DEBUG ticked, the checks checked, with what they add',
                 [box['symbols'], box['checks'], box['checksMuted']],
                 [[['DEBUG', True]], '4 checks (assert) checked in this build, which has DEBUG: 68 elements.', False])
    checks.equal("DEBUG's title", box['symbolTitles'][0],
                 "This build has DEBUG: the lines after #if DEBUG are built, and the game's 4 checks (assert) are checked.")
    editor.outline('Damage')
    checks.equal("a rule's check: what it adds", check_rows(editor)[1], [DAMAGE_CHECK, 'Checked: 17 elements', False])
    checks.check("the tag says what it does", (tag_title(editor, DAMAGE_CHECK) or '').startswith('This build has DEBUG, so it checks it'), tag_title(editor, DAMAGE_CHECK))
    editor.outline('Heal')
    checks.equal("a function's, called twice: compiled twice", check_rows(editor)[1], [HEAL_CHECK, 'Checked: 34 elements, compiled 2 times', False])
    checks.check("its tag says why", 'once for each call of the function' in (tag_title(editor, HEAL_CHECK) or ''), tag_title(editor, HEAL_CHECK))
    editor.outline('Shield')
    checks.equal("one the compiler works out: always true", check_rows(editor), [
        ["Check Global.shield  >  0", 'Checked: 17 elements', False], ['Check 1  ==  1', 'Checked: always true', False]])
    checks.check('the workshop code checks them, with the file and line',
                 'Check failed: Health can\'t go below zero. hp >= 0 (hp is {0}) at main.ostw line 13' in code(editor)
                 and 'Check failed: Healed past full. hp <= 100 (hp is {0}) at main.ostw line 7' in code(editor), code(editor)[:3000])

    # Editing the code: the tag waits for the compile, then tells the new cost.
    before = editor.text()
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.equal("a rule's picker offers checks", groups.get('Checks'), ['Check', 'Check, saying what it checks'])
    checks.check('and no test checks', 'Tests' not in groups, list(groups))
    editor.picker_search('assert')
    checks.equal('found as assert too', editor.picker_groups().get('Checks'), ['Check', 'Check, saying what it checks'])
    editor.hover_entry('Check, saying what it checks')
    checks.check('its help: DEBUG, and to change true', 'builds with the symbol DEBUG' in editor.picker_doc() and 'Change true to what should be true' in editor.picker_doc(), editor.picker_doc())
    editor.picker_search('')
    editor.pick('Check, saying what it checks')
    wait_for(editor, True, '    assert(1 == 1);\n    assert(true, "What it checks");\n}')
    editor.wait("return document.querySelector('#main textarea.inline-edit')", message='the new row to open as code')
    type_code(editor, 'assert(shield < 100, "Shield too high")')
    wait_for(editor, True, '    assert(shield < 100, "Shield too high");\n}')
    editor.errors()
    checks.equal('the new check, with its cost', check_rows(editor)[2], ['Check Global.shield  <  100  ·  Custom String("Shield too high")', 'Checked: 17 elements', False])
    checks.equal('the Build box counts it', build_box(editor)['checks'], '5 checks (assert) checked in this build, which has DEBUG: 85 elements.')
    editor.undo()
    editor.undo()
    checks.equal('undo', editor.text(), before)
    editor.errors()

    # Without DEBUG again: left out.
    tick(editor, 'DEBUG')
    editor.outline('Shield')
    checks.equal('unticked: left out again', check_rows(editor), [
        ["Check Global.shield  >  0", 'Not in this build', True], ['Check 1  ==  1', 'Not in this build', True]])


def tests(editor):
    errors = editor.errors()
    checks.equal('the test fails on the game\'s check', errors, [DAMAGES])
    editor.outline('Damage')
    checks.equal("the error is on the check's row, in the rule", row_problems(editor), [[DAMAGE_CHECK, DAMAGES]])
    checks.equal('still faded: the build leaves it out, the tests check it', check_rows(editor)[1][1:], ['Not in this build', True])
    editor.outline('Damages')
    checks.contains("the test's RESULT says where the check is", result_details(editor), "The check that failed is in the game's code: main.ostw, line 13.")
    checks.check("not 'marked below'", not any('marked below' in detail for detail in result_details(editor)), result_details(editor))
    editor.click_button('main.ostw, line 13')
    editor.wait("return document.querySelector('#main h1')?.textContent.includes('Damage') && !document.querySelector('#main h1')?.textContent.includes('Damages')",
                message="the rule's page")
    time.sleep(0.2)
    checks.equal('the link opens the rule, at the check', editor.js("return document.querySelector('#main li.row.active .words')?.textContent ?? null"), DAMAGE_CHECK)


def own(editor):
    checks.equal('no problems', editor.errors(), [])
    editor.outline('Own')
    rows = check_rows(editor)
    checks.check("the project's own assert is worded as a call of it, with no tag", len(rows) == 1 and not rows[0][0].startswith('Check') and rows[0][1:] == [None, False], rows)
    editor.open_picker('+ Add action')
    checks.check('the picker has no checks: the name is the project\'s', 'Checks' not in editor.picker_groups(), list(editor.picker_groups()))
    editor.close_picker()
    box = build_box(editor)
    checks.equal('the Build box has no checks line, and offers no DEBUG', [box['checks'], box['symbols']], [None, []])
    checks.check('its own is compiled', 'told' in code(editor), code(editor)[:2000])


def main():
    folder = write_project('asserts-main', {'main.ostw': MAIN})
    with_test = write_project('asserts-test', {'main.ostw': WITH_TEST})
    own_folder = write_project('asserts-own', {'main.ostw': OWN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            checks.run('release', lambda: release(editor))
            checks.run('debug', lambda: debug(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(with_test / 'main.ostw'))
            checks.run('tests', lambda: tests(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(own_folder / 'main.ostw'))
            checks.run('own assert', lambda: own(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'asserts-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
