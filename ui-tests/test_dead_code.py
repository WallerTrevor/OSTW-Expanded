"""The editor and dead code (Parse/DeadCode.cs): what can never make a difference to the game is left out of the workshop
code. The Build box has a "Dead code" line: a "Leave out" box (ds.toml's remove_dead_code) and what this build left out,
with "See what", which opens the Dead code page: a card for each kind, each row a link to where the code says it. The
outline tags a rule that never runs and a subroutine never called; the Variables page tags a variable never used or always
0; a part of an if that never runs is faded, its If tagged. A rule written with no actions (a title) stays. Unticking
"Leave out" writes remove_dead_code = false to ds.toml, and the workshop code has it all again; a change made to ds.toml
elsewhere counts too. Run: python3 test_dead_code.py (it starts the test server itself, on a copy of its project in the
scratch folder, and stops it at the end).
"""

import pathlib
import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """globalvar Number shown;
globalvar Number unused;
globalvar Number never;
globalvar Number mode;

rule: "Made by the Turret team"
{
}

rule: "Go"
{
    unused = 1;
    mode = 2;
    shown = never + 3;
    if (mode == 5)
    {
        SmallMessage(AllPlayers(), 1);
    }
    else
    {
        SmallMessage(AllPlayers(), shown);
    }
}

rule: "Never"
if (mode == 5)
{
    SmallMessage(AllPlayers(), 2);
}

void Helper() "Helper sub"
{
    SmallMessage(AllPlayers(), 3);
}
"""

SUMMARY = '2 variables never used, 1 variable always 0, 1 rule that never runs, 1 branch that never runs, 1 subroutine never called'

checks = Checks('dead code')


def build_line(editor):
    """The Build box's dead code line: { ticked, words, see }."""
    return editor.js("""const line = document.querySelector('#status .build-box .build-dead-code');
        if (!line) return null;
        return { ticked: line.querySelector('input.dead-code-toggle').checked, title: line.querySelector('label').title,
                 words: line.querySelector('.build-dead-words')?.textContent ?? null, see: !!line.querySelector('button.dead-code-open') };""")


def outline_tags(editor):
    """{ outline title: its dead code tag } for the items that have one."""
    return editor.js("""const tags = {};
        for (const item of document.querySelectorAll('#outline .outline-item')) {
            const tag = item.querySelector('.dead-tag');
            if (tag) tags[item.querySelector('.title > span').textContent.trim()] = [tag.textContent, tag.title];
        }
        return tags;""")


def dead_rows(editor):
    """[[words, faded, tag]] of the open page's action rows."""
    return editor.js("""return [...document.querySelectorAll('#main section.actions li.row')].map(li => [
        li.querySelector('.words')?.textContent ?? null, li.classList.contains('dead-branch'), li.querySelector('.dead-tag')?.textContent ?? null]);""")


def code(editor):
    return editor.js("return window.ostwEditor.compile.code ?? ''")


def toggle(editor, within='#status .build-box'):
    """Clicks "Leave out", then waits for ds.toml to change and the compile after it."""
    before = editor.js("return window.ostwEditor.build.deadCode")
    editor.js("""const input = document.querySelector(arguments[0] + ' input.dead-code-toggle');
        input.checked = !input.checked; input.dispatchEvent(new Event('change'));""", within)
    editor.wait("const s = window.ostwEditor; return s.build.deadCode === arguments[0] && s.compile?.deadCode?.on === arguments[0] && s.compile.key && !s.compiling",
                not before, timeout=60, message='the build and the compile to change')
    editor.settle()


def ds_toml(folder):
    path = folder / 'ds.toml'
    return path.read_text() if path.exists() else None


def left_out(editor):
    checks.equal('no problems', editor.errors(), [])
    line = build_line(editor)
    saved = editor.js("return window.ostwEditor.compile.deadCode.saved")
    checks.check('it saves some elements', saved > 0, saved)
    checks.equal('the Build box: "Leave out" ticked, what it left out, and "See what"', line,
                 {'ticked': True, 'title': line['title'], 'words': f'Leaves out {saved} elements: {SUMMARY}.', 'see': True})
    checks.check("the box's title says what it does and where it is kept", 'remove_dead_code' in line['title'] and 'never used' in line['title'], line['title'])

    # The outline: the rule that never runs and the subroutine never called are tagged; the title isn't.
    tags = outline_tags(editor)
    checks.equal('tagged in the outline', sorted(tags), ['Helper sub', 'Never'])
    checks.equal("the rule's tag, and its title (VS Code's hint)", tags['Never'],
                 ['never runs', "Never runs: a condition of it is never true, so it is left out of the workshop code (ds.toml's remove_dead_code)"])
    checks.equal("the subroutine's", tags['Helper sub'][0], 'never called')
    code_now = code(editor)
    checks.check('the title rule stays, empty', 'rule("Made by the Turret team")' in code_now, code_now[:1500])
    checks.check('the rule that never runs and the subroutine are left out',
                 'rule("Never")' not in code_now and 'Helper sub' not in code_now and 'unused' not in code_now, code_now[:1500])
    checks.check('never reads 0: shown = 3', 'Set Global Variable(shown, 3);' in code_now, code_now[:1500])

    # The rule's rows: the part of the if that never runs is faded, its If tagged.
    editor.outline('Go')
    rows = dead_rows(editor)
    faded = [row for row in rows if row[1]]
    checks.equal('two rows faded: the If and the action in its part', len(faded), 2)
    checks.check('the If row is tagged "never runs"', faded and faded[0][0].startswith('If') and faded[0][2] == 'never runs', faded)
    checks.check("the else's rows aren't faded", not any(row[1] for row in rows if row[0] and ('Else' in row[0] or 'shown' in row[0])), rows)

    # The Variables page: a tag on each variable left out.
    editor.js("""const item = [...document.querySelectorAll('#outline .outline-item')].find(b => b.textContent.includes('Global and player variables')); item.click();""")
    time.sleep(0.2)
    chips = editor.js("""const chips = {};
        for (const row of document.querySelectorAll('#main table tr')) {
            const tag = row.querySelector('.dead-tag');
            if (tag) chips[row.querySelector('td').childNodes[0].textContent.trim()] = [tag.textContent, tag.title];
        }
        return chips;""")
    # mode was only read by the tests worked out: it isn't used either.
    checks.equal('variables tagged: never used, always 0', {name: chip[0] for name, chip in chips.items()},
                 {'unused': 'never used', 'never': 'always 0', 'mode': 'never used'})
    checks.check("a tag's title says why", 'its sets are left out' in chips.get('unused', ['', ''])[1], chips)

    # The Dead code page, from "See what".
    editor.click_button('See what', within='#status')
    editor.wait("return document.querySelector('#main h1')?.textContent === 'Dead code'", message='the Dead code page')
    cards = editor.js("""return [...document.querySelectorAll('#main section.dead-code-card')].map(card => [card.dataset.kind,
        [...card.querySelectorAll('.dead-code-name')].map(name => name.textContent)]);""")
    checks.equal('a card for each kind, with what it left out', cards, [
        ['unused', ['unused', 'mode']], ['unset', ['never']], ['never runs', ['Never']], ['branch', ['if (mode == 5)']], ['uncalled', ['Helper']]])
    total = editor.js("return document.querySelector('#main .dead-code-total')?.textContent")
    checks.check('the page says what it saved', total and total.startswith(f'This build leaves out {saved} elements (') and SUMMARY in total, total)
    # A link goes there: the rule that never runs.
    editor.js("""const link = [...document.querySelectorAll('#main .dead-code-link')].find(link => link.textContent === 'Never'); link.click();""")
    editor.wait("return document.querySelector('#main h1')?.textContent.includes('Never')", message="the rule's page")
    checks.check("the link opens the rule's page", True)

    # The help.
    editor.js("""[...document.querySelectorAll('#status .build-box button.link')].find(b => b.textContent === 'What is this?').click();""")
    time.sleep(0.2)
    help_text = editor.js("return document.getElementById('help').textContent")
    checks.check('the Build help says what dead code is', 'Dead code: what can never make a difference to the game is left out' in help_text, help_text[-600:])


def left_in(editor, folder):
    toggle(editor)
    checks.equal('unticked: ds.toml says so', 'remove_dead_code = false' in (ds_toml(folder) or ''), True)
    line = build_line(editor)
    checks.equal('the Build box: left in', [line['ticked'], line['words'], line['see']], [False, 'Left in: the workshop code has all that is compiled.', False])
    code_now = code(editor)
    checks.check('the workshop code has it all', 'Set Global Variable(unused, 1);' in code_now and 'rule("Never")' in code_now and 'Helper sub' in code_now, code_now[:1500])
    checks.equal('no tags in the outline', outline_tags(editor), {})
    editor.outline('Go')
    checks.check('no faded rows', not any(row[1] for row in dead_rows(editor)), dead_rows(editor))

    toggle(editor)
    checks.check('ticked again: the key is taken out of ds.toml', 'remove_dead_code' not in (ds_toml(folder) or ''), ds_toml(folder))
    checks.equal('left out again', build_line(editor)['ticked'], True)
    checks.check('the workshop code leaves it out again', 'unused' not in code(editor), code(editor)[:1500])

    # A change made to ds.toml elsewhere (VS Code's text editor) counts at the next compile.
    (folder / 'ds.toml').write_text('remove_dead_code = false\n')
    # Any compile reads ds.toml: one after an edit and its undo.
    editor.outline('Go')
    editor.open_picker('+ Add action')
    editor.pick('Wait')
    editor.undo()
    editor.wait("const s = window.ostwEditor; return s.build.deadCode === false && s.compile?.deadCode?.on === false && !s.compiling",
                timeout=60, message='the editor to read ds.toml again')
    checks.equal('the box follows ds.toml', build_line(editor)['ticked'], False)


def main():
    folder = write_project('dead-code', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            checks.run('left out', lambda: left_out(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            checks.run('left in', lambda: left_in(editor, folder))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'dead-code-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
