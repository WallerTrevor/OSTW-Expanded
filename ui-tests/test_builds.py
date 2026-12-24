"""The editor and builds (#if lines and map builds): the Build box on the right (symbols ticked, maps chosen, kept in
ds.toml), the rows of #if lines and of the lines a build leaves out among a rule's actions and conditions, the outline's
"Left out of this build" section and its page, the tags of rules only some builds compile, wrapping a rule or an action
in #if and taking it away, editing a condition, the picker's Maps group, a build changed in ds.toml elsewhere, and #if
lines between a class's members.
Run: python3 test_builds.py (it starts the test server itself, on a copy of its project in the scratch folder, and stops
it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """globalvar Number value;
globalvar Number other;
globalvar Number debugCount;

rule: "Start"
{
    value = 1;
#if DEBUG
    debugCount += 1;
    SmallMessage(AllPlayers(), "debug");
#else
    other = 2;
#endif
    # if nothing else, count it
    value += CurrentMap() switch { Map.Hanamura => 10, Map.Ilios => 20, _ => 0 };
    SmallMessage(
#if DEBUG
        AllPlayers(),
#else
        HostPlayer(),
#endif
        "hello");
}

#if DEBUG
rule: "Debug HUD"
{
    CreateHudText(AllPlayers(), "Debug");
}
#endif

rule: "Checked"
if (value > 0)
#if DEBUG
if (debugCount > 0)
#endif
{
    other = 1;
}

rule: "On Hanamura" if (CurrentMap() == Map.Hanamura)
{
    other = 5;
}

rule: "On Ilios" if (CurrentMap() == Map.Ilios)
{
    other = 6;
}

rule: "Moving"
{
    value = 2;
    other = 3;
}

rule: "Shown"
{
    SmallMessage(AllPlayers(), value + other);
}

class Turret
{
    public Number health;
#if DEBUG
    public void Show()
    {
        SmallMessage(AllPlayers(), "turret");
    }
#endif

#if DEBUG
    rule: "Debug tick" every 1
    {
        health += 1;
    }
#endif

    rule: "Wear" every 2
    {
        health -= 1;
    }
}
"""

checks = Checks('builds')
DS_TOML = None


def ds_toml():
    return DS_TOML.read_text() if DS_TOML.exists() else None


def row_texts(editor, section='actions'):
    """Each row of a card: an action's number and words, or an #if row's or a left-out row's words."""
    return editor.js("""return [...document.querySelectorAll(`#main section.${arguments[0]} li.row`)].map(li =>
        (li.classList.contains('build') ? '' : li.querySelector('.number').textContent + ' ') + li.querySelector('.words').textContent)""", section)


def card_heads(editor):
    return editor.js("return [...document.querySelectorAll('#main section.card .card-head')].map(e => e.firstChild.textContent)")


def outline_titles(editor, heading):
    """The titles of the outline's items under a heading, with their build tags."""
    return editor.js("""const headings = [...document.querySelectorAll('#outline .outline-heading')];
        const at = headings.find(h => h.firstChild.textContent === arguments[0]);
        if (!at) return null;
        const found = [];
        for (let node = at.nextElementSibling; node && !node.classList.contains('outline-heading'); node = node.nextElementSibling) {
          if (!node.classList.contains('outline-item')) continue;
          const tag = node.querySelector('.build-tag')?.textContent;
          found.push(node.querySelector('.title > span').textContent + (tag ? ' [' + tag + ']' : ''));
        }
        return found;""", heading)


def build_box(editor):
    """{ symbols: [[name, ticked]], maps: [names], select (its first option), notes }."""
    return editor.js("""const box = document.querySelector('#status .build-box');
        if (!box) return null;
        return { symbols: [...box.querySelectorAll('.build-symbol')].map(label => [label.textContent, label.querySelector('input').checked]),
                 maps: [...box.querySelectorAll('.build-map')].map(chip => chip.firstChild.textContent),
                 every: !!box.querySelector('.build-values > .muted'),
                 select: box.querySelector('select.build-add-map').options[0].textContent,
                 notes: [...box.querySelectorAll('.build-note')].map(p => p.textContent) };""")


def tick(editor, symbol):
    editor.js("""const input = document.querySelector(`#status .build-box input[data-symbol="${arguments[0]}"]`);
        input.checked = !input.checked; input.dispatchEvent(new Event('change'));""", symbol)
    settle_build(editor)


def settle_build(editor):
    """Waits for a build change: saved, the files parsed again, and compiled."""
    time.sleep(0.4)
    editor.settle()
    editor.errors()


def add_map(editor, code):
    editor.js("""const select = document.querySelector('#status .build-box select.build-add-map');
        select.value = arguments[0]; select.dispatchEvent(new Event('change'));""", code)
    settle_build(editor)


def row_button(editor, row_text, label, section='actions'):
    """Clicks a tool of the row whose words are row_text."""
    found = editor.js("""const row = [...document.querySelectorAll(`#main section.${arguments[2]} li.row`)].find(li => li.querySelector('.words').textContent === arguments[0]);
        if (!row) return 'no row';
        row.click();
        const button = [...row.querySelectorAll('.tools button')].find(b => b.textContent === arguments[1]);
        if (!button) return 'no button: ' + [...row.querySelectorAll('.tools button')].map(b => b.textContent).join(', ');
        button.click();
        return true;""", row_text, label, section)
    if found is not True:
        raise AssertionError(f'{row_text} / {label}: {found}')
    time.sleep(0.2)


def row_tools(editor, row_text, section='actions'):
    return editor.js("""const row = [...document.querySelectorAll(`#main section.${arguments[1]} li.row`)].find(li => li.querySelector('.words').textContent === arguments[0]);
        return row ? [...row.querySelectorAll('.tools button')].map(b => b.textContent) : null;""", row_text, section)


def without_debug(editor):
    """No ds.toml yet: the build has no symbols and is for every map."""
    box = build_box(editor)
    checks.equal('the Build box offers the symbol the #if lines test', box['symbols'], [['DEBUG', False]])
    checks.equal('every map', (box['maps'], box['every'], box['select']), ([], True, 'Build for one map…'))
    checks.equal('it says where it will be kept', box['notes'], ['Changing it makes ds.toml to keep it in.'])

    editor.outline('Start')
    checks.equal('actions and the #if lines between them', row_texts(editor), [
        '1 Set Global Variable(value, 1)',
        '#if DEBUG left out',
        'Lines 9–10 left out of this build (#if DEBUG)',
        '#else built',
        '2 Set Global Variable(other, 2)',
        '#endif',
        '3 Modify Global Variable(value, Add, Switch(Current Map, Hanamura → 10, Ilios → 20, otherwise → 0))',
        '4 Small Message(Host Player, Custom String("hello"))'])
    checks.equal('only actions are counted', card_heads(editor), ['EVENT', 'CONDITIONS (0)', 'ACTIONS (4)'])
    comment = editor.js("return [...document.querySelectorAll('#main section.actions li.row .comment')].map(e => e.textContent)")
    checks.equal('"# if" with a space stays a comment', comment, ['if nothing else, count it'])
    inside = editor.js("return [...document.querySelectorAll('#main section.actions li.row .build-tag')].map(e => e.textContent)")
    checks.equal('an #if inside one action marks it', inside, ['#if inside'])
    checks.equal('a left-out part offers the build that has it', row_tools(editor, 'Lines 9–10 left out of this build (#if DEBUG)'), ['Build with DEBUG', 'Show code'])
    checks.equal('an #if with an #else has no Remove', row_tools(editor, '#if DEBUG left out'), ['Edit'])

    editor.outline('Checked')
    checks.equal('conditions too', row_texts(editor, 'conditions'), ['1 Global.value  >  0', '#if DEBUG left out', 'Line 35 left out of this build (#if DEBUG)', '#endif'])
    checks.equal('the rules the build compiles', outline_titles(editor, 'Rules'), ['Start', 'Checked', 'On Hanamura', 'On Ilios', 'Moving', 'Shown'])
    checks.equal('the rule it leaves out', outline_titles(editor, 'Left out of this build'), ['Lines 26–29'])
    sub = editor.js("""return [...document.querySelectorAll('#outline .outline-item')].find(b => b.querySelector('.title > span').textContent === 'Lines 26–29').querySelector('.sub').textContent""")
    checks.equal('its first line', sub, 'rule: "Debug HUD"')

    editor.outline('Lines 26–29')
    page = editor.js("return document.getElementById('main').innerText")
    checks.check('its page says why', 'Left out of this build: lines 26–29' in page
                 and "These lines are built only with the symbol DEBUG, and this build doesn't have it." in page, page[:400])
    checks.check('and shows the code', 'CreateHudText(AllPlayers(), "Debug");' in page, page)

    editor.outline('Start')
    editor.click_row('#if DEBUG left out')
    help = editor.help()
    checks.equal('an #if row has help on builds', help['name'], 'Builds: #if lines and maps')
    checks.check('which says what #if does', help['doc'].startswith('Lines starting with #if, #elif, #else and #endif choose the code each build compiles.'), help['doc'])


def with_debug(editor):
    editor.outline('Lines 26–29')
    editor.click_button('Build with DEBUG')
    settle_build(editor)
    checks.equal('the button ticks DEBUG', build_box(editor)['symbols'], [['DEBUG', True]])
    checks.equal('kept in ds.toml', ds_toml(), 'symbols = ["DEBUG"]\n')
    checks.equal('the note says so', build_box(editor)['notes'], ['Kept in ds.toml, which VS Code builds with too.'])
    checks.equal('the rule is built: tagged', outline_titles(editor, 'Rules'), ['Start', 'Debug HUD [with DEBUG]', 'Checked', 'On Hanamura', 'On Ilios', 'Moving', 'Shown'])
    checks.equal('nothing left out at the top', outline_titles(editor, 'Left out of this build'), None)
    checks.equal('the rule it held opens, built now', editor.js("return document.querySelector('#main .rule-head h1').textContent"), 'Rule: Debug HUD')

    editor.outline('Start')
    checks.equal('the other part is left out now', row_texts(editor), [
        '1 Set Global Variable(value, 1)',
        '#if DEBUG built',
        '2 Modify Global Variable(debugCount, Add, 1)',
        '3 Small Message(All Players(All Teams), Custom String("debug"))',
        '#else left out',
        'Line 12 left out of this build (#else of #if DEBUG)',
        '#endif',
        '4 Modify Global Variable(value, Add, Switch(Current Map, Hanamura → 10, Ilios → 20, otherwise → 0))',
        '5 Small Message(All Players(All Teams), Custom String("hello"))'])
    checks.equal('an #else part one symbol decides', row_tools(editor, 'Line 12 left out of this build (#else of #if DEBUG)'), ['Build without DEBUG', 'Show code'])
    checks.check('it compiles the DEBUG actions', 'Custom String("debug")' in editor.js("return window.ostwEditor.compile.code"))

    editor.outline('Checked')
    checks.equal('both conditions', row_texts(editor, 'conditions'), ['1 Global.value  >  0', '#if DEBUG built', '2 Global.debugCount  >  0', '#endif'])
    checks.equal('counted', card_heads(editor)[1], 'CONDITIONS (2)')

    editor.outline('Debug HUD')
    head = editor.js("return [...document.querySelectorAll('#main .rule-head .build-badge, #main .rule-head .build-button')].map(e => e.textContent)")
    checks.equal('a rule under #if: its tag and "Every build"', head, ['with DEBUG', 'Every build'])


def maps(editor):
    add_map(editor, 'Hanamura')
    box = build_box(editor)
    checks.equal('a map chosen', (box['maps'], box['every'], box['select']), (['Hanamura'], False, 'Add a map…'))
    checks.equal('kept with the symbols', ds_toml(), 'symbols = ["DEBUG"]\nmaps = ["Hanamura"]\n')
    checks.equal('the rules for other maps it left out', box['notes'][0], 'Left out 1 rule for other maps: On Ilios')
    checks.equal('tagged in the outline', outline_titles(editor, 'Rules'), ['Start', 'Debug HUD [with DEBUG]', 'Checked', 'On Hanamura', 'On Ilios [other maps]', 'Moving', 'Shown'])
    editor.outline('On Ilios')
    checks.equal('and on its page', editor.js("return [...document.querySelectorAll('#main .rule-head .build-badge')].map(e => e.textContent)"), ['other maps'])
    code = editor.js("return window.ostwEditor.compile.code")
    checks.check('the map\'s value is worked out', 'Modify Global Variable(value, Add, 10);' in code, code[:1500])
    checks.check('no rule for Ilios', 'On Ilios' not in code)

    add_map(editor, 'Ilios')
    checks.equal('two maps', build_box(editor)['maps'], ['Hanamura', 'Ilios'])
    checks.equal('nothing left out for two', build_box(editor)['notes'][0], 'Kept in ds.toml, which VS Code builds with too.')
    editor.js("[...document.querySelectorAll('#status .build-map')].find(chip => chip.firstChild.textContent === 'Ilios').querySelector('button').click()")
    settle_build(editor)
    checks.equal('× takes a map away', build_box(editor)['maps'], ['Hanamura'])

    editor.outline('Moving')
    editor.open_picker('+ Add action')
    checks.equal('the picker\'s Maps group', editor.picker_groups().get('Maps'), ['If on a map', 'Value for each map'])
    editor.hover_entry('Value for each map')
    checks.check('it says what a map build does with it', 'leaves out what is for other maps' in editor.picker_doc(), editor.picker_doc())
    before = editor.text()
    editor.pick('Value for each map')
    checks.check('a switch over the build\'s maps', '    variableName = CurrentMap() switch\n    {\n        Map.Hanamura => 0,\n        _ => 0\n    };\n' in editor.text(), editor.text()[-300:])
    editor.undo()
    checks.equal('undo', editor.text(), before)
    editor.open_picker('+ Add condition')
    checks.equal('a condition for the map', editor.picker_groups().get('Maps'), ['The current map is …'])
    editor.pick('The current map is …')
    checks.check('it tests the build\'s map', 'rule: "Moving"\nif (CurrentMap() == Map.Hanamura)\n{' in editor.text(), editor.text()[-200:])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()

    editor.js("document.querySelector('#status .build-map button').click()")
    settle_build(editor)
    checks.equal('every map again', ds_toml(), 'symbols = ["DEBUG"]\n')


def wrap_and_unwrap(editor):
    editor.outline('Moving')
    before = editor.text()
    editor.click_button('#if…')
    editor.wait_dialog()
    checks.equal('the dialog offers the symbols', (editor.field('cond')['value'], editor.field('cond')['options']), ('DEBUG', ['DEBUG']))
    editor.set_field('cond', 'DEBUG + 1')
    editor.dialog_ok()
    checks.equal('a condition is checked', editor.dialog_problem(), 'Use symbol names, ! (not), && (and), || (or) and parentheses, like DEBUG && !TESTING.')
    editor.set_field('cond', 'TESTING')
    editor.dialog_ok()
    editor.settle()
    checks.check('the rule is wrapped', '#if TESTING\nrule: "Moving"\n{\n    value = 2;\n    other = 3;\n}\n#endif\n' in editor.text(), editor.text()[-120:])
    checks.equal('the build leaves it out: its page opens', editor.js("return window.ostwEditor.open.list"), 'leftout')
    checks.equal('the toast says how to build it', editor.toast(), 'This build leaves it out: tick TESTING under Build to build it.')
    checks.equal('the new symbol is offered', build_box(editor)['symbols'], [['DEBUG', True], ['TESTING', False]])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Moving')
    editor.click_button('#if…')
    editor.wait_dialog()
    editor.dialog_ok()
    editor.settle()
    checks.check('wrapped with DEBUG, which the build has', '#if DEBUG\nrule: "Moving"' in editor.text())
    head = editor.js("return [...document.querySelectorAll('#main .rule-head .build-badge, #main .rule-head .build-button')].map(e => e.textContent)")
    checks.equal('the rule stays open, tagged', head, ['with DEBUG', 'Every build'])
    editor.click_button('Every build')
    editor.settle()
    checks.equal('"Every build" takes the lines away', editor.text(), before)

    # An action.
    row_button(editor, 'Set Global Variable(other, 3)', '#if')
    editor.wait_dialog()
    editor.set_field('cond', '!DEBUG')
    editor.dialog_ok()
    editor.settle()
    checks.check('the action is wrapped, indented as it', '    value = 2;\n    #if !DEBUG\n    other = 3;\n    #endif\n}' in editor.text(), editor.text()[-120:])
    checks.equal('its rows', row_texts(editor), ['1 Set Global Variable(value, 2)', '#if !DEBUG left out', 'Line 55 left out of this build (#if !DEBUG)', '#endif'])
    checks.equal('a simple #if can be removed', row_tools(editor, '#if !DEBUG left out'), ['Edit', 'Remove #if'])
    checks.equal('"Build without"', row_tools(editor, 'Line 55 left out of this build (#if !DEBUG)'), ['Build without DEBUG', 'Show code'])
    row_button(editor, '#if !DEBUG left out', 'Remove #if')
    editor.settle()
    checks.equal('Remove #if keeps the action', editor.text(), before)


def edit_condition(editor):
    editor.outline('Start')
    before = editor.text()
    row_button(editor, '#if DEBUG built', 'Edit')
    editor.wait_dialog()
    checks.equal('the condition to change', editor.field('cond')['value'], 'DEBUG')
    editor.set_field('cond', 'DEBUG && !TESTING')
    editor.dialog_ok()
    editor.settle()
    checks.check('changed', '#if DEBUG && !TESTING\n    debugCount += 1;' in editor.text())
    checks.equal('still built', row_texts(editor)[1], '#if DEBUG && !TESTING built')
    row_button(editor, '#if DEBUG && !TESTING built', 'Edit')
    editor.wait_dialog()
    editor.set_field('cond', 'DEBUG &&')
    editor.dialog_ok()
    editor.settle()
    problem = editor.js("""const row = [...document.querySelectorAll('#main section.actions li.row.build')].find(li => li.querySelector('.words').textContent.startsWith('#if DEBUG &&'));
        return row ? [row.classList.contains('has-error'), row.querySelector('.message')?.textContent] : null;""")
    checks.equal('a broken condition: its problem on its row', problem, [True, 'Expected a symbol at the end of the condition'])
    editor.undo()
    editor.undo()
    checks.equal('undo', editor.text(), before)


def moving_and_adding(editor):
    editor.outline('Start')
    before = editor.text()
    row_button(editor, 'Set Global Variable(value, 1)', '↓')
    checks.equal('an #if line is in the way of a move', editor.toast(),
                 'An #if line is in the way: moving the action past it would change the builds that compile it. Move it in the code instead.')
    checks.equal('nothing moved', editor.text(), before)

    editor.click_row('#if DEBUG built')
    editor.open_picker('+ Add action')
    editor.pick('Wait')
    checks.check('a new action goes first in the chosen part', '#if DEBUG\n    Wait(' in editor.text(), editor.text()[60:260])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Checked')
    editor.open_picker('+ Add condition')
    editor.pick('The current map is …')
    checks.check('a new condition goes after an #if part around the last one',
                 'if (debugCount > 0)\n#endif\nif (CurrentMap() == Map.Hanamura)\n{' in editor.text(), editor.text()[600:900])
    editor.undo()
    checks.equal('undo', editor.text(), before)


def changed_elsewhere(editor):
    DS_TOML.write_text('symbols = ["TESTING"]\n')
    # Any compile reads ds.toml: one after an edit and its undo.
    editor.outline('Moving')
    editor.open_picker('+ Add action')
    editor.pick('Wait')
    editor.undo()
    editor.wait("return JSON.stringify(window.ostwEditor.build.symbols) === '[\"TESTING\"]'", message='the build to be read again')
    settle_build(editor)
    checks.equal('the Build box follows ds.toml', build_box(editor)['symbols'], [['DEBUG', False], ['TESTING', True]])
    checks.equal('and the files: Debug HUD is left out again', outline_titles(editor, 'Left out of this build'), ['Lines 26–29'])
    checks.equal('the rule that was open stays open, though the rules before it changed',
                 editor.js("return document.querySelector('#main .rule-head h1').textContent"), 'Rule: Moving')
    tick(editor, 'TESTING')
    checks.equal('unticking the last symbol empties ds.toml', ds_toml(), '')


def open_class_rule(editor, name):
    """Opens a class's rule from its RULES card."""
    found = editor.js("""const row = [...document.querySelectorAll('#main section.class-rules li.row')].find(li => li.querySelector('.w-fn')?.textContent === arguments[0]);
        if (!row) return false;
        [...row.querySelectorAll('.tools button')].find(b => b.textContent === 'Open').click();
        return true;""", name)
    if found is not True:
        raise AssertionError('no class rule ' + name)
    editor.settle()


def page_title(editor):
    return editor.js("return document.querySelector('#main .rule-head h1').textContent")


def part_lines(first_text, nth=0):
    """The lines (1-based) of the #if part whose first line is first_text: from it to the line before its #endif."""
    lines = MAIN.split('\n')
    first = [i for i, line in enumerate(lines) if line.strip() == first_text][nth]
    last = next(i for i in range(first, len(lines)) if lines[i].strip() == '#endif') - 1
    return f'Lines {first + 1}–{last + 1}'


def inside_a_class(editor):
    """#if lines between a class's members: listed above its cards, which show the build's members, and a build change
    keeps a class's rule open though the rules before it come and go."""
    if dict(build_box(editor)['symbols']).get('DEBUG'):
        tick(editor, 'DEBUG')
    show = part_lines('public void Show()')
    debug_tick = part_lines('rule: "Debug tick" every 1')
    editor.outline('Turret')
    heads = card_heads(editor)
    checks.equal('the #if parts among the members come before the cards', heads[:2], ['IN SOME BUILDS (2)', 'FIELDS (1)'])
    checks.check('the cards have what this build has', 'METHODS (0)' in heads and 'RULES (1)' in heads, heads)
    checks.equal('each part: its lines, which builds have it, this one, its first line', row_texts(editor, 'inner-build'), [
        f'{show} with DEBUG left out · public void Show()',
        f'{debug_tick} with DEBUG left out · rule: "Debug tick" every 1'])
    checks.equal('a part left out offers the build that has it', row_tools(editor, f'{show} with DEBUG left out · public void Show()', 'inner-build'),
                 ['Build with DEBUG', 'Show code'])

    row_button(editor, f'{show} with DEBUG left out · public void Show()', 'Build with DEBUG', 'inner-build')
    settle_build(editor)
    checks.equal('Build with DEBUG keeps it in ds.toml', ds_toml(), 'symbols = ["DEBUG"]\n')
    checks.equal('the class stays open', page_title(editor), 'Class: Turret')
    heads = card_heads(editor)
    checks.check('its cards have the parts now', 'METHODS (1)' in heads and 'RULES (2)' in heads, heads)
    checks.equal('built parts have no build button', [row_texts(editor, 'inner-build'), row_tools(editor, f'{show} with DEBUG built · public void Show()', 'inner-build')], [
        [f'{show} with DEBUG built · public void Show()', f'{debug_tick} with DEBUG built · rule: "Debug tick" every 1'], ['Show code']])

    open_class_rule(editor, 'Wear')
    checks.equal('a class rule after one under #if', (page_title(editor), editor.js('return window.ostwEditor.open.crule')), ('Rule: Wear', 1))
    checks.equal('a class rule\'s page has no IN SOME BUILDS card', editor.js("return document.querySelectorAll('#main section.inner-build').length"), 0)
    tick(editor, 'DEBUG')
    checks.equal('without DEBUG: the same rule stays open, now the first', (page_title(editor), editor.js('return window.ostwEditor.open.crule')), ('Rule: Wear', 0))
    tick(editor, 'DEBUG')
    checks.equal('with DEBUG again: still the same rule', (page_title(editor), editor.js('return window.ostwEditor.open.crule')), ('Rule: Wear', 1))

    editor.outline('Turret')
    open_class_rule(editor, 'Debug tick')
    checks.equal('the rule under #if', page_title(editor), 'Rule: Debug tick')
    tick(editor, 'DEBUG')
    checks.equal('a build that leaves the open rule out opens its class', (page_title(editor), editor.js('return window.ostwEditor.open.crule ?? null')),
                 ('Class: Turret', None))
    checks.equal('no symbols left', ds_toml(), '')
    checks.equal('no editor errors after the build changes', editor.errors(), [])


def main():
    global DS_TOML
    folder = write_project('builds-main', {'main.ostw': MAIN})
    DS_TOML = folder / 'ds.toml'
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            checks.equal('the test mode compiles', editor.errors(), [])
            for label, group in [('without DEBUG', without_debug), ('with DEBUG', with_debug), ('maps', maps),
                                 ('wrap and unwrap', wrap_and_unwrap), ('edit a condition', edit_condition),
                                 ('moving and adding', moving_and_adding), ('changed elsewhere', changed_elsewhere),
                                 ('inside a class', inside_a_class)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'builds-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
