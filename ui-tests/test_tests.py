"""The editor and tests (Parse/Tests.cs): 'test "Double works" { assert(Double(4) == 8); }', run in the fork's emulator
each time the project compiles. The outline's Tests section (how each went, a dot for those that passed), a test's page
(RESULT with why and its notes, PLAYERS, ACTIONS with checks worded "Check"), the picker offering a test's checks on its
page (a rule's are the game's: test_asserts.py), the help, the Compile box's Tests line, and adding, renaming, giving
players to and deleting tests; then the compiler's problems (names, players: assert outside a test is the game's own
check, not one) and how runs go wrong (a loop that never waits, a test that
never finishes, something the emulator can't work out). Run: python3 test_tests.py (it starts the test server itself,
on a copy of its project in the scratch folder, and stops it at the end).
"""

import sys
import time

import api
from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """globalvar Number score;
globalvar Number ticks;
playervar Number coins;

Number Double(Number value): value * 2;

void Reward(Player player, Number amount) "Reward"
{
    player.coins += amount;
}

rule: "Give coins"
Event.OngoingPlayer
{
    EventPlayer().coins = 10;
}

# Checks doubling.
test "Double works"
{
    assert(Double(4) == 8, "Doubles");
}

test "Rewards" for 2 players
{
    Wait(0.1);
    Reward(HostPlayer(), 5);
    assert(HostPlayer().coins == 15);
}

test "Broken"
{
    score = 3;
    assert(score == 4);
}

namespace Shapes
{
    test "In a namespace"
    {
        assert(true);
    }
}
"""

# The same project without its tests: the workshop code is the same.
WITHOUT_TESTS = MAIN[:MAIN.index('# Checks doubling.')]

# Runs that go wrong. "Cannot run" reads score, so dead code keeps what sets it: "Watch load" and the test's own set.
RUNS = """globalvar Number score;

rule: "Watch load"
{
    score = ServerLoad();
}

test "Never ends"
{
    while (true) { score += 1; }
}

test "Waits forever"
{
    WaitUntil(false, 99999);
}

test "Cannot run"
{
    score = PositionOf(HostPlayer()).X;
    assert(score == 0);
}

test "World" for 1 player
{
    Teleport(HostPlayer(), Vector(0, 0, 0));
    SmallMessage(AllPlayers(), "Hello");
    LogToInspector("Logged");
}
"""

# Mistakes the compiler finds: no test runs while there are any.
MISTAKES = """globalvar Number score;

rule: "Uses assert"
{
    assert(score == 0);
}

test "Twice"
{
}

test "Twice"
{
}

test "Too many" for 13 players
{
}
"""

BROKEN = 'Test "Broken" failed: score == 4 is false (score is 3)'
NEVER_ENDS = 'Test "Never ends" failed: it ran more than 1,000,000 actions in one tick (a loop that never waits), or started more than 200 subroutines in one another'
WAITS = 'Test "Waits forever" didn\'t finish: it was still running after 300 seconds of game time, which is as long as a test can run'
CANNOT_RUN = 'Test "Cannot run" couldn\'t run in the emulator: the emulator can\'t work out Position Of'
WATCH = 'Rule "Watch load" stopped in the emulator: the emulator can\'t work out Server Load.'
TAKEN = 'There is already a test named "Twice"'
TOO_MANY = 'A test has from 1 to 12 players, not 13: write nothing for one with none'
NOT_RUN = 'Not run: the project has errors, and tests run once it has none.'
PLAYER_CHOICES = ['None'] + ['1 player'] + [f'{count} players' for count in range(2, 13)]

checks = Checks('tests')


def outline_items(editor, section='Tests'):
    """[(title, tag, sub, passed dot)] of an outline section."""
    return editor.js("""const out = []; let inside = false;
        for (const element of document.querySelectorAll('#outline > *')) {
          if (element.matches('h2')) { inside = element.firstChild.textContent === arguments[0]; continue; }
          if (inside && element.matches('.outline-item'))
            out.push([element.querySelector('.title > span').textContent, element.querySelector('.kind-tag')?.textContent ?? null,
                      element.querySelector('.sub')?.textContent ?? null, !!element.querySelector('.dot.passed')]);
        }
        return out;""", section)


def heading(editor):
    return editor.js("return document.querySelector('#main h1')?.textContent ?? null")


def badge(editor):
    return editor.js("return document.querySelector('#main .rule-head .badge:not(.ns-badge)')?.textContent ?? null")


def ns_badge(editor):
    return editor.js("return document.querySelector('#main .rule-head .ns-badge')?.textContent ?? null")


def card(editor, head):
    """The text of the card whose head starts with `head`, or None."""
    return editor.js("""const card = [...document.querySelectorAll('#main section.card')].find(c => c.querySelector('.card-head')?.textContent.startsWith(arguments[0]));
        return card ? card.textContent : null;""", head)


def result(editor):
    """The RESULT card: { status line, details, notes (list items) }."""
    return editor.js("""const card = document.querySelector('#main section.test-result');
        if (!card) return null;
        return { line: card.querySelector('.test-status-line')?.textContent ?? card.querySelector('.empty-note')?.textContent ?? null,
                 tone: card.querySelector('.test-status')?.className ?? null,
                 details: [...card.querySelectorAll('.test-detail')].map(e => e.textContent),
                 notes: [...card.querySelectorAll('.test-notes')].map(e => e.textContent) };""")


def players(editor, value=None):
    """The PLAYERS choice ('0' to '12'), or chooses one."""
    if value is None:
        return editor.js("return document.querySelector('#main select[aria-label=\"Players\"]')?.value ?? null")
    editor.js("""const select = document.querySelector('#main select[aria-label="Players"]'); select.value = arguments[0];
        select.dispatchEvent(new Event('change'));""", value)
    time.sleep(0.3)


def player_choices(editor):
    return editor.js("return [...document.querySelectorAll('#main select[aria-label=\"Players\"] option')].map(o => o.textContent)")


def notes(editor):
    return editor.js("return [...document.querySelectorAll('#main .muted')].map(e => e.textContent).join(' | ')")


def status_line(editor):
    """The Compile box's Tests line: [words, time]."""
    return editor.js("return [...document.querySelectorAll('#status .tests-line > span')].map(e => e.textContent)")


def type_inline(editor, value):
    editor.js("""const box = document.querySelector('#main input.rename'); box.value = arguments[0];
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""", value)
    time.sleep(0.3)


def type_code(editor, value):
    editor.js("""const box = document.querySelector('#main textarea.inline-edit'); box.value = arguments[0];
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""", value)
    time.sleep(0.3)


def page_problems(editor):
    return editor.js("""return [...document.querySelectorAll('#main .page-problems .message')]
        .map(m => [m.classList.contains('warning') ? 'warning' : m.classList.contains('error') ? 'error' : m.className, m.textContent]);""")


def row_problems(editor, section='actions'):
    return editor.js("""return [...document.querySelectorAll(`#main section.${arguments[0]} li.row .message`)]
        .map(m => [m.closest('li.row').querySelector('.words')?.textContent ?? null,
                   m.classList.contains('warning') ? 'warning' : m.classList.contains('error') ? 'error' : m.className, m.textContent]);""", section)


def confirm(editor, value='delete'):
    editor.wait("return document.querySelector('dialog.ask-dialog[open]')", message='a question')
    message = editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")
    editor.js("document.querySelector(`dialog.ask-dialog[open] button[value=\"${arguments[0]}\"]`).click()", value)
    time.sleep(0.3)
    editor.settle()
    return message


def wait_for(editor, test, piece, timeout=60):
    editor.wait("const s = window.ostwEditor; return s.buffers.get(s.current).text.includes(arguments[0]) === arguments[1]", piece, test,
                timeout=timeout, message=('the change ' if test else 'the removal of ') + piece)
    editor.settle()


def answer_dialog(editor, fields):
    editor.wait_dialog()
    for key, value in fields.items():
        editor.set_field(key, value)
    editor.dialog_ok()
    return editor.dialog_problem()


def warnings(editor):
    editor.errors()
    return editor.js("return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'warning').map(d => d.message)")


def outline_and_pages(editor, folder):
    checks.equal('the failing test is the one error', editor.errors(), [BROKEN])
    checks.equal('the outline lists the tests: how each went, a dot for those that passed', outline_items(editor), [
        ['Double works', 'TEST', 'Passed', True],
        ['Rewards', 'TEST', 'Passed · 2 players', True],
        ['Broken', 'TEST', 'Failed', False],
        ['In a namespace', 'TEST', 'Passed', True]])
    words, seconds = status_line(editor)
    checks.equal("the Compile box's Tests line", words, 'Tests: 3 passed, 1 failed')
    checks.check('with the time running them took', seconds.endswith(' s'), seconds)

    code = editor.js("return window.ostwEditor.compile.code")
    checks.check('the workshop code has no test rules', code and 'Test:' not in code and 'TestFailed' not in code and 'TestValues' not in code, code)
    entry = str(folder / 'main.ostw')
    without = api.compile_file(entry, {entry: WITHOUT_TESTS})
    checks.equal('it is the code of the project without its tests', code, without['code'])
    checks.equal('which has none', without['tests'], [])

    editor.outline('Double works')
    checks.equal('the heading, and no players', [heading(editor), badge(editor), ns_badge(editor)], ['Test: Double works', 'no players', None])
    checks.equal("its '#' comment", editor.js("return document.querySelector('#main .help-doc')?.textContent ?? null"), 'Checks doubling.')
    found = result(editor)
    checks.equal('RESULT: passed, in its time', [found['line'], found['tone']], ['Passed in 0.02 seconds of game time (1 tick).', 'test-status passed'])
    checks.check('and what running it took', len(found['details']) == 1 and found['details'][0].startswith('Running it took ') and found['details'][0].endswith(' ms.'), found)
    checks.equal('its check, worded "Check", with its message', editor.rows(), ['Check Double(4)  ==  8  ·  Custom String("Doubles")'])
    checks.check('the card counts it', (card(editor, 'ACTIONS') or '').startswith('ACTIONS (1)'), card(editor, 'ACTIONS'))
    checks.equal('PLAYERS: none', [players(editor), player_choices(editor)], ['0', PLAYER_CHOICES])
    checks.check('which says what that means', "Nobody is in the game: the project's rules for each player don't run." in (card(editor, 'PLAYERS') or ''), card(editor, 'PLAYERS'))
    checks.check('when it runs', "Each time the project compiles without errors, this test runs in the fork's emulator with the project's rules" in notes(editor), notes(editor))
    checks.check('and that it is never in the workshop code', 'In the workshop: nothing. Tests are never part of the workshop code.' in notes(editor), notes(editor))

    editor.click_row('Check Double(4)  ==  8  ·  Custom String("Doubles")')
    found = editor.help()
    checks.equal("a check's help", [found['name'], found['params']], ['Check (assert)', [
        'Condition: What should be true here. A comparison (==, !=, <, <=, >, >=) tells the values of its sides when it fails.',
        'Message: What it checks, said when it fails. Can be left out.']])
    checks.check('which says it fails the test there', found['doc'].startswith("Fails the test here when the value isn't true"), found['doc'])
    editor.click_button('What is this?')
    found = editor.help()
    checks.equal("the RESULT card's help: tests", found['name'], 'Tests')
    checks.check('what a test is', found['doc'].startswith("A test checks the project's code"), found['doc'])
    checks.check('and the rest', 'The emulator has no game world' in editor.js("return document.getElementById('help').textContent"), editor.js("return document.getElementById('help').textContent"))

    editor.outline('Rewards')
    checks.equal('a test with players', [heading(editor), badge(editor), players(editor)], ['Test: Rewards', 'for 2 players', '2'])
    checks.check('who they are', 'Player 1 to Player 2 are in the game from the start, Player 1 the host' in (card(editor, 'PLAYERS') or ''), card(editor, 'PLAYERS'))
    checks.equal('its actions: the project\'s code, then a check', editor.rows(), ['Wait(0.1, Ignore Condition)', 'Reward(Host Player, 5)', 'Check Host Player.coins  ==  15'])
    checks.equal('it ran for its ticks', result(editor)['line'], 'Passed in 0.13 seconds of game time (8 ticks).')

    editor.outline('Broken')
    found = result(editor)
    checks.equal('RESULT: failed, why, and after what time', [found['line'], found['tone']],
                 ['Failed: score == 4 is false (score is 3). After 0.02 seconds of game time (1 tick).', 'test-status failed'])
    checks.equal('the check that failed is said', found['details'][0], 'The check that failed is marked below.')
    checks.equal('the error is on its row', row_problems(editor), [['Check Global.score  ==  4', 'error', BROKEN]])
    checks.equal('none on the page', page_problems(editor), [])

    editor.outline('In a namespace')
    checks.equal('in a namespace', [heading(editor), ns_badge(editor), badge(editor)], ['Test: In a namespace', 'in namespace Shapes', 'no players'])
    checks.equal('a check of a value that is no comparison', editor.rows(), ['Check True  ==  True'])


def picker(editor):
    before = editor.text()
    editor.outline('Double works')
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.equal("the picker offers checks on a test's page, first after Control", [list(groups)[:2], groups.get('Tests')], [['Control', 'Tests'], ['Check', 'Check, saying what it checks']])
    editor.picker_search('assert')
    checks.equal('found as assert too', editor.picker_groups().get('Tests'), ['Check', 'Check, saying what it checks'])
    editor.hover_entry('Check')
    checks.check('its help says to change true', 'Change true to what should be true' in editor.picker_doc(), editor.picker_doc())
    editor.picker_search('')
    editor.pick('Check')
    checks.check('assert(true) after the last action', '    assert(Double(4) == 8, "Doubles");\n    assert(true);\n}' in editor.text(), editor.text())
    editor.wait("return document.querySelector('#main textarea.inline-edit')", message='the new row to open as code')
    type_code(editor, 'assert(Double(5) == 10)')
    wait_for(editor, True, '    assert(Double(5) == 10);\n}')
    checks.equal('its row', editor.rows()[1:], ['Check Double(5)  ==  10'])
    checks.equal('it passes: the one error is still Broken\'s', editor.errors(), [BROKEN])
    editor.undo()
    editor.undo()
    checks.equal('undo', editor.text(), before)
    editor.errors()

    editor.outline('Double works')
    editor.open_picker('+ Add action')
    editor.pick('Check, saying what it checks')
    checks.check('with a message to change', '    assert(true, "What it checks");\n}' in editor.text(), editor.text())
    editor.wait("return document.querySelector('#main textarea.inline-edit')", message='the new row to open as code')
    type_code(editor, 'assert(Double(1) == 3, "One doubled")')
    wait_for(editor, True, 'assert(Double(1) == 3, "One doubled");')
    failure = 'Test "Double works" failed: One doubled. Double(1) == 3 is false (Double(1) is 2)'
    checks.equal('it fails: the message, then the values', sorted(editor.errors()), sorted([BROKEN, failure]))
    checks.equal('on its row', row_problems(editor), [['Check Double(1)  ==  3  ·  Custom String("One doubled")', 'error', failure]])
    checks.equal('the outline follows', outline_items(editor)[0], ['Double works', 'TEST', 'Failed', False])
    checks.equal('and the Tests line', status_line(editor)[0], 'Tests: 2 passed, 2 failed')
    editor.undo()
    editor.undo()
    checks.equal('undo', editor.text(), before)
    editor.errors()

    # Outside a test, the picker's checks are the game's (Asserts.cs, test_asserts.py), not a test's.
    editor.outline('Give coins')
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.equal("a rule's picker has the game's checks, not a test's", ['Tests' in groups, groups.get('Checks')], [False, ['Check', 'Check, saying what it checks']])
    editor.close_picker()


def players_choice(editor):
    before = editor.text()
    editor.outline('Rewards')
    players(editor, '3')
    wait_for(editor, True, 'test "Rewards" for 3 players\n{')
    checks.equal('3 players now', [badge(editor), players(editor)], ['for 3 players', '3'])
    checks.equal('the outline follows', outline_items(editor)[1][:3], ['Rewards', 'TEST', 'Passed · 3 players'])
    checks.equal('it still passes', editor.errors(), [BROKEN])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    players(editor, '1')
    wait_for(editor, True, 'test "Rewards" for 1 player\n{')
    checks.equal('one player: "player"', [badge(editor), players(editor)], ['for 1 player', '1'])
    checks.check('who that is', 'Player 1 is in the game from the start' in (card(editor, 'PLAYERS') or ''), card(editor, 'PLAYERS'))
    editor.undo()
    checks.equal('undo', editor.text(), before)

    players(editor, '0')
    wait_for(editor, True, 'test "Rewards"\n{')
    checks.equal('none: taken away', [badge(editor), players(editor)], ['no players', '0'])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Double works')
    players(editor, '2')
    wait_for(editor, True, 'test "Double works" for 2 players\n{')
    checks.equal('given to a test with none', [badge(editor), outline_items(editor)[0][:3]], ['for 2 players', ['Double works', 'TEST', 'Passed · 2 players']])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def add(editor):
    before = editor.text()
    editor.click_button('+ Add test', '#outline')
    editor.wait_dialog()
    checks.equal('no players unless chosen', editor.field('players')['value'], '0')
    for name, problem in [('', 'Give the test a name: what it checks.'),
                          ('Double works', 'There is already a test called "Double works". Pick another name.'),
                          ('In a namespace', 'There is already a test called "In a namespace". Pick another name.'),
                          ('Say "hi"', 'A test\'s name can\'t have " or \\ in it.')]:
        editor.set_field('name', name)
        editor.dialog_ok()
        checks.equal(f'the name {name!r} is refused', editor.dialog_problem(), problem)
    editor.set_field('name', 'Score adds')
    editor.set_field('players', '2')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')")
    wait_for(editor, True, 'test "Score adds" for 2 players\n')
    checks.check('it goes after the last test outside a namespace', '    assert(score == 4);\n}\n\ntest "Score adds" for 2 players\n{\n}\n\nnamespace Shapes'
                 in editor.text(), editor.text())
    checks.equal('its page opens', [heading(editor), badge(editor), players(editor)], ['Test: Score adds', 'for 2 players', '2'])
    checks.equal('the empty card says what to do', editor.js("return document.querySelector('#main section.actions .empty-note')?.textContent ?? null"),
                 "No actions yet: use the project's code, then check what should be true.")
    checks.equal('the toast', editor.toast(), 'Added test "Score adds". Add what it does, then Check what should be true.')
    checks.equal('an empty test passes', editor.errors(), [BROKEN])
    checks.contains('the outline lists it', outline_items(editor), ['Score adds', 'TEST', 'Passed · 2 players', True])
    editor.open_picker('+ Add action')
    editor.pick('Check')
    editor.wait("return document.querySelector('#main textarea.inline-edit')", message='the new row to open as code')
    type_code(editor, 'assert(score == 0, "Starts at 0")')
    wait_for(editor, True, 'test "Score adds" for 2 players\n{\n    assert(score == 0, "Starts at 0");\n}')
    checks.equal('its check', editor.rows(), ['Check Global.score  ==  0  ·  Custom String("Starts at 0")'])
    checks.equal('which passes', [editor.errors(), result(editor)['line']], [[BROKEN], 'Passed in 0.02 seconds of game time (1 tick).'])
    checks.equal('the Tests line counts it', status_line(editor)[0], 'Tests: 4 passed, 1 failed')
    editor.undo()
    editor.undo()
    editor.undo()
    checks.equal('undo takes all three back', editor.text(), before)
    editor.errors()


def rename(editor):
    before = editor.text()
    editor.outline('Double works')
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Broken')
    checks.equal('a name in use is refused', editor.toast(), 'There is already a test called "Broken". Pick another name.')
    checks.equal('nothing changed', editor.text(), before)
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Quote " me')
    checks.equal('a quote is refused', editor.toast(), 'A test\'s name can\'t have " or \\ in it.')
    checks.equal('nothing changed', editor.text(), before)
    editor.js("document.querySelector('#main h1').click()")
    time.sleep(0.2)
    type_inline(editor, 'Doubling')
    wait_for(editor, True, '# Checks doubling.\ntest "Doubling"\n{')
    checks.equal('its heading', heading(editor), 'Test: Doubling')
    checks.equal('it compiles', editor.errors(), [BROKEN])
    checks.equal('the outline follows, and it still passes', outline_items(editor)[0], ['Doubling', 'TEST', 'Passed', True])
    checks.equal('its result follows the name', result(editor)['line'], 'Passed in 0.02 seconds of game time (1 tick).')
    editor.undo()
    checks.equal('undo', editor.text(), before)


def delete(editor):
    before = editor.text()
    editor.outline('Double works')
    editor.click_button('Delete test')
    message = confirm(editor)
    checks.check('it says what deleting does', 'Its actions and checks go with it.' in message and 'the workshop code stays the same' in message, message)
    checks.check("the test is gone, with its '#' comment", 'test "Double works"' not in editor.text() and 'Checks doubling' not in editor.text(), editor.text())
    checks.equal('the outline drops it', [item[0] for item in outline_items(editor)], ['Rewards', 'Broken', 'In a namespace'])
    checks.equal('the toast', editor.toast(), 'Deleted test "Double works". Undo brings it back.')
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Broken')
    editor.click_button('Delete test')
    confirm(editor)
    checks.equal('without the failing test, no errors', editor.errors(), [])
    checks.equal('and all pass', status_line(editor)[0], 'Tests: 3 passed')
    editor.undo()
    checks.equal('undo', editor.text(), before)
    checks.equal('it fails again', editor.errors(), [BROKEN])

    editor.outline('Rewards')
    editor.click_button('Delete test')
    confirm(editor, 'cancel')
    checks.equal('cancel keeps it', editor.text(), before)


def runs(editor):
    checks.equal('a loop that never waits and a test that never finishes are errors', sorted(editor.errors()), sorted([NEVER_ENDS, WAITS]))
    checks.equal("a test the emulator can't run is a warning", warnings(editor), [CANNOT_RUN])
    checks.equal('the outline says how each went', outline_items(editor), [
        ['Never ends', 'TEST', 'Failed', False],
        ['Waits forever', 'TEST', "Didn't finish", False],
        ['Cannot run', 'TEST', "Couldn't run", False],
        ['World', 'TEST', 'Passed · 1 player', True]])
    checks.equal('and the Tests line', status_line(editor)[0], "Tests: 1 passed, 1 failed, 1 didn't finish, 1 couldn't run")

    editor.outline('Never ends')
    found = result(editor)
    checks.equal('RESULT: why it failed', [found['line'], found['tone']], [
        'Failed: it ran more than 1,000,000 actions in one tick (a loop that never waits), or started more than 200 subroutines in one another. '
        'After 0.02 seconds of game time (1 tick).', 'test-status failed'])
    checks.equal("the project's rule that stopped is a note", found['notes'], ['Notes:' + WATCH])
    checks.equal('the error is on the page: no check failed', page_problems(editor), [['error', NEVER_ENDS]])

    editor.outline('Waits forever')
    found = result(editor)
    checks.equal('RESULT: it ran out of time, said once', found['line'],
                 "Didn't finish: it was still running after 300 seconds of game time, which is as long as a test can run.")

    editor.outline('Cannot run')
    found = result(editor)
    checks.equal("RESULT: what the emulator can't work out", [found['line'], found['tone']],
                 ["Couldn't run: the emulator can't work out Position Of. After 0.02 seconds of game time (1 tick).", 'test-status warning'])
    checks.equal('a warning on the page', page_problems(editor), [['warning', CANNOT_RUN]])

    editor.outline('World')
    found = result(editor)
    checks.equal('it passes', found['line'], 'Passed in 0.02 seconds of game time (1 tick).')
    checks.equal('its notes: the rule that stopped, and its messages and logs', found['notes'], ['Notes:' + WATCH, 'Messages and logs:HelloLogged'])
    checks.contains('what the emulator left out', found['details'], 'Left out, as the emulator has no game world: Teleport.')
    checks.equal('no problems', [page_problems(editor), row_problems(editor)], [[], []])


def mistakes(editor):
    errors = editor.errors()
    for message in [TAKEN, TOO_MANY]:
        checks.contains('the problem ' + message[:40], errors, message)
    checks.equal('assert in a rule is no problem: the game\'s own check', [message for message in errors if 'assert' in message], [])
    checks.equal('no test runs while there are errors', outline_items(editor), [
        ['Twice', 'TEST', 'Not run', False], ['Twice', 'TEST', 'Not run', False], ['Too many', 'TEST', 'Not run · 13 players', False]])
    checks.equal('the Tests line', status_line(editor)[0], 'Tests: 3 not run')
    editor.outline('Too many')
    found = result(editor)
    checks.equal('RESULT says why', [found['line'], found['tone'], found['details']], [NOT_RUN, 'test-status not-run', []])
    checks.equal('too many players, as written', [badge(editor), players(editor), player_choices(editor)[-1]], ['for 13 players', '13', '13 players: too many'])
    editor.outline('Uses assert')
    checks.equal("assert in a rule: the game's check, worded Check, with no problem", [editor.rows(), row_problems(editor)], [['Check Global.score  ==  0'], []])


def main():
    folder = write_project('tests-main', {'main.ostw': MAIN})
    wrong_runs = write_project('tests-runs', {'main.ostw': RUNS})
    wrong = write_project('tests-mistakes', {'main.ostw': MISTAKES})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder / 'main.ostw'))
            for label, group in [('outline and pages', lambda: outline_and_pages(editor, folder)), ('picker', lambda: picker(editor)),
                                 ('players', lambda: players_choice(editor)), ('add', lambda: add(editor)),
                                 ('rename', lambda: rename(editor)), ('delete', lambda: delete(editor))]:
                checks.run(label, group)
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(wrong_runs / 'main.ostw'))
            checks.run('runs that go wrong', lambda: runs(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(wrong / 'main.ostw'))
            checks.run('mistakes', lambda: mistakes(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'tests-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
