"""The editor and packages (Parse/Packages.cs, PackageUse.cs, UI Server/UiPackages.cs): the Packages box on the right
(each package with its version, layer and what importing it adds, and Lock), the outline's Packages section, the
Packages page's cards (where it is from, the versions ds.toml takes, the lock, what it adds against what it states, its
problems), "State this cost" writing the measured cost into a project package's package.toml, Lock writing ds.lock,
"Change versions" (also on a package no version of suits), "+ Package" adding one to ds.toml and importing it, "Import
it in main.ostw", "Take out", the Imports page naming a package's import, the help, and a layer a package can't use.
Run: python3 test_packages.py (it starts the test server itself, on copies of its projects in the scratch folder, and
stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

RADAR_TOML = """name = "radar"
version = "1.2.0"
layer = "systems"
entry = "radar.ostw"
description = "Pings nearby players."
"""

RADAR = """globalvar Number RadarPings;
playervar Boolean RadarOn;

rule: "Radar ping"
Event.OngoingPlayer
if (EventPlayer().RadarOn)
{
    RadarPings += 1;
    Wait(1);
    LoopIfConditionIsTrue();
}
"""

# A prefab using radar, stating less than it adds.
BEACON_TOML = """name = "beacon"
version = "2.0.1"
layer = "prefabs"
entry = "beacon.ostw"
description = "A light that turns on after a few pings."

[dependencies]
radar = "^1.0"

[cost]
rules = 1
variables = 0
subroutines = 0
elements = 5
"""

BEACON = """import "@radar";

globalvar Number BeaconCount;

rule: "Beacon lit"
if (RadarPings > 3)
{
    BeaconCount += 1;
    BigMessage(AllPlayers(), "Beacon lit");
}
"""

COMPASS_TOML = """name = "compass"
version = "0.3.0"
layer = "std"
entry = "compass.ostw"
description = "Directions in words."
"""

COMPASS = """String Heading(Player player): <"Facing <0>", FacingDirectionOf(player)>;
"""

MAIN = """import "@radar";

rule: "Start"
{
    SmallMessage(AllPlayers(), "Hi");
}
"""

# A std package listing a systems package it uses: a layer it can't use.
LOW_TOML = """name = "low"
version = "1.0.0"
layer = "std"
entry = "low.ostw"

[dependencies]
high = "^1.0"
"""

HIGH_TOML = """name = "high"
version = "1.0.0"
layer = "systems"
entry = "high.ostw"

[cost]
rules = 1
variables = 0
subroutines = 0
elements = 10
"""

HIGH = """rule: "High"
{
    SmallMessage(AllPlayers(), "High");
}
"""

LAYERS_MAIN = """import "@low";

rule: "Start"
{
    SmallMessage(AllPlayers(), "Hi");
}
"""

checks = Checks('packages')
folder = None


def wait_packages(editor, condition, message):
    """Waits until the last compile's packages (as `packages`) meet a condition, and the page has drawn them."""
    editor.wait("""const s = window.ostwEditor; const packages = s.compile?.packages ?? null;
        return !s.compiling && (""" + condition + ');', timeout=120, message=message)
    time.sleep(0.3)


def box(editor):
    """[[name, version, layer, what it adds, flag]] of the Packages box, with its buttons and notes."""
    return editor.js("""const box = document.querySelector('#status .packages-box');
        return box && { rows: [...box.querySelectorAll('.package-rows li')].map(li => [li.querySelector('.package-name').textContent,
                          li.querySelector('.package-row .muted').textContent, li.querySelector('.package-layer').textContent,
                          li.querySelector('.package-sub').textContent, li.querySelector('.package-flag')?.textContent.trim() ?? null,
                          li.querySelector('.package-flag')?.classList.contains('error') ? 'error' : li.querySelector('.package-flag') ? 'warning' : null]),
                 buttons: [...box.querySelectorAll('.package-buttons button')].map(b => b.textContent),
                 notes: [...box.querySelectorAll('.package-note')].map(p => p.textContent) };""")


def card(editor, name):
    """A package's card on the Packages page: its head, facts, cost rows, note, problems and buttons."""
    return editor.js("""const card = document.querySelector(`#main .package-card[data-package="${arguments[0]}"]`);
        return card && { head: card.querySelector('.card-head').textContent,
                 about: card.querySelector('.card-body > .help-doc')?.textContent ?? null,
                 facts: [...card.querySelectorAll('.package-facts tr')].map(tr => [tr.children[0].textContent, tr.children[1].textContent]),
                 cost: [...card.querySelectorAll('.package-cost tr')].slice(1).map(tr => [...tr.children].map(cell => cell.textContent)),
                 over: [...card.querySelectorAll('.package-cost td.w-missing')].map(td => td.parentElement.dataset.cost),
                 note: card.querySelector('.package-cost-note')?.textContent ?? null,
                 problems: [...card.querySelectorAll('.package-problems .message')].map(m => [m.classList.contains('error') ? 'error' : 'warning', m.textContent]),
                 text: card.querySelector('.card-body > p.w-missing')?.textContent ?? null,
                 buttons: [...card.querySelectorAll('.package-buttons button')].map(b => b.textContent) };""", name)


def click_in(editor, selector, label):
    found = editor.js("""const button = [...document.querySelectorAll(arguments[0] + ' button')].find(b => b.textContent.trim() === arguments[1]);
        if (!button) return false; button.click(); return true;""", selector, label)
    checks.check(f'there is a "{label}" button', found, selector)
    time.sleep(0.2)
    return found


def read(relative):
    return (folder / relative).read_text()


def warnings(editor):
    return editor.js("return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'warning').map(d => d.message)")


def first_look(editor):
    wait_packages(editor, 'packages?.list?.[0]?.measured', 'radar to be measured')
    shown = box(editor)
    checks.equal('the box: radar, its version and layer, what importing it adds, and that it has something to look at', shown['rows'],
                 [['radar', '1.2.0', 'systems', 'adds 1 rule, 2 variables and 12 elements', '1 to look at', 'warning']])
    checks.equal('it can be locked, and another package added', shown['buttons'], ['+ Package', 'Lock'])
    found = warnings(editor)
    checks.contains('the compile says radar doesn\'t state its cost, with what it adds', found,
                    'radar doesn\'t state its cost: add [cost] to its package.toml. Importing it adds 1 rule, 2 variables and 12 elements in this build: '
                    'rules = 1, variables = 2, subroutines = 0, elements = 12')
    checks.check('and that the packages aren\'t locked yet', any(message.startswith('The project\'s packages aren\'t locked yet') for message in found), found)
    checks.equal('warnings, not errors', editor.errors(), [])

    outline = editor.js("""const heading = [...document.querySelectorAll('#outline .outline-heading')].find(h => h.firstChild.textContent === 'Packages');
        let item = heading?.nextElementSibling;
        return heading && [heading.children[1].textContent, item?.querySelector('.title > span').textContent, item?.querySelector('.sub')?.textContent,
                           !!item?.querySelector('.dot.warning')];""")
    checks.equal('the outline: a Packages section with its count, the versions, and a warning dot', outline,
                 ['1', 'Packages and their versions', 'radar 1.2.0', True])

    click_in(editor, '#status .packages-box', 'What is this?')
    shown = editor.help()
    checks.check('the help says what packages are', shown['name'] == 'Packages' and shown['doc'].startswith('A package is a folder of OSTW code with a package.toml'),
                 shown)


def page(editor):
    editor.js("document.querySelector('#status .packages-box .package-row').click()")
    time.sleep(0.3)
    checks.equal('the box\'s row opens the Packages page', editor.js("return [window.ostwEditor.open.list, document.querySelector('#main h1')?.textContent]"),
                 ['packages', 'Packages'])
    shown = card(editor, 'radar')
    checks.equal('its card: name, version and layer', shown['head'], 'RADAR 1.2.0 · SYSTEMS')
    checks.equal('what the layer means, and its description', shown['about'],
                 'A systems package: runs on its own, with rules and variables of its own. Pings nearby players.')
    checks.equal('where it is from, the versions ds.toml takes, who asks for it and the lock', shown['facts'], [
        ['From', 'In packages/radar'], ['Versions', 'ds.toml takes ^1.0 (1.0.0 or later, before 2.0.0)'],
        ['Asked for by', 'the project (^1.0)'], ['ds.lock', 'Not locked']])
    checks.equal('what importing it adds, and nothing stated', shown['cost'],
                 [['Rules', '1', '—'], ['Variables', '2', '—'], ['Subroutines', '0', '—'], ['Elements', '12', '—']])
    checks.equal('its problem: it doesn\'t state its cost', [severity for severity, _ in shown['problems']], ['warning'])
    checks.equal('it can state its cost, change versions or be taken out (main.ostw imports it already)', shown['buttons'],
                 ['Change versions', 'State this cost', 'Take out'])
    checks.equal('the page says the packages aren\'t locked', editor.js("return [...document.querySelectorAll('#main > .page-problems .message.warning')].length"), 1)


def state_cost(editor):
    click_in(editor, '#main .package-card[data-package="radar"]', 'State this cost')
    wait_packages(editor, 'packages?.list?.[0]?.stated', 'radar\'s stated cost')
    checks.check('its package.toml has the cost', read('packages/radar/package.toml').endswith(
        '\n[cost]\nrules = 1\nvariables = 2\nsubroutines = 0\nelements = 12\n'), read('packages/radar/package.toml'))
    checks.equal('it says what it wrote', editor.toast(), 'Wrote 1 rule, 2 variables and 12 elements into radar\'s package.toml as its cost.')
    shown = card(editor, 'radar')
    checks.equal('the card has what it states next to what it adds', shown['cost'],
                 [['Rules', '1', '1'], ['Variables', '2', '2'], ['Subroutines', '0', '0'], ['Elements', '12', '12']])
    checks.equal('no problem, and nothing to state', [shown['problems'], 'State this cost' in shown['buttons']], [[], False])
    checks.lacks('the compile doesn\'t warn about its cost', [message[:30] for message in warnings(editor)], 'radar doesn\'t state its cost: ')


def lock(editor):
    click_in(editor, '#status .packages-box', 'Lock')
    wait_packages(editor, 'packages?.lockExists && packages.list[0].lockState === "locked"', 'the lock')
    checks.check('it says what it locked', (editor.toast() or '').startswith('Locked 1 package in ') and (editor.toast() or '').endswith('ds.lock: radar 1.2.0'),
                 editor.toast())
    text = read('ds.lock')
    checks.check('ds.lock has radar, its version, where it is and its hash',
                 '[[package]]\nname = "radar"\nversion = "1.2.0"\nlayer = "systems"\nsource = "packages/radar"\nhash = "sha256:' in text, text)
    shown = box(editor)
    checks.equal('the box: nothing to lock, and where the lock is', [shown['buttons'], shown['notes'], shown['rows'][0][4]],
                 [['+ Package'], ['Locked in ds.lock.'], None])
    checks.equal('the card says it is locked', card(editor, 'radar')['facts'][3], ['ds.lock', 'Locked in ds.lock'])
    checks.equal('no warnings left', warnings(editor), [])


def change_versions(editor):
    click_in(editor, '#main .package-card[data-package="radar"]', 'Change versions')
    editor.wait_dialog()
    checks.equal('it starts at what ds.toml takes', editor.field('text')['value'], '^1.0')
    editor.set_field('text', '~1.2')
    editor.dialog_ok()
    wait_packages(editor, 'packages?.list?.[0]?.requirement === "~1.2"', 'the new versions')
    checks.check('ds.toml takes ~1.2', 'radar = "~1.2"' in read('ds.toml'), read('ds.toml'))
    shown = card(editor, 'radar')
    checks.equal('the card says what that takes, and it is still locked', [shown['facts'][1], shown['facts'][3]],
                 [['Versions', 'ds.toml takes ~1.2 (1.2.0 or later, before 1.3.0)'], ['ds.lock', 'Locked in ds.lock']])

    click_in(editor, '#main .package-card[data-package="radar"]', 'Change versions')
    editor.wait_dialog()
    editor.set_field('text', 'one')
    editor.dialog_ok()
    editor.wait("const t = document.getElementById('toast'); return t && !t.hidden && t.textContent.includes('isn\\'t a version requirement')",
                message='the requirement\'s problem')
    checks.check('a requirement that isn\'t one is refused, saying how to write one', 'write one like "^1.2"' in (editor.toast() or ''), editor.toast())
    checks.check('and ds.toml is as it was', 'radar = "~1.2"' in read('ds.toml'), read('ds.toml'))

    click_in(editor, '#main .package-card[data-package="radar"]', 'Change versions')
    editor.wait_dialog()
    editor.set_field('text', '>=1.2, <2')
    editor.dialog_ok()
    wait_packages(editor, 'packages?.list?.[0]?.requirement === ">=1.2, <2"', 'the joined versions')
    checks.equal('several joined are said in the compiler\'s words', card(editor, 'radar')['facts'][1],
                 ['Versions', 'ds.toml takes >=1.2, <2 (1.2.0 or later, before 2.0.0)'])

    click_in(editor, '#main .package-card[data-package="radar"]', 'Change versions')
    editor.wait_dialog()
    editor.set_field('text', '=2.0')
    editor.dialog_ok()
    wait_packages(editor, 'packages?.failures?.length === 1', 'radar to be refused')
    checks.equal('the box: radar can\'t be used', box(editor)['notes'], ['radar: can\'t be used'])
    shown = card(editor, 'radar')
    checks.equal('its card says why, and offers to change the versions again', [shown['head'], shown['buttons']],
                 ['RADAR · CAN\'T BE USED', ['Change versions', 'Take out of ds.toml']])
    checks.check('no version here suits =2.0', (shown['text'] or '').startswith('No version of radar here suits every package that uses it: the project asks for =2.0'),
                 shown['text'])
    checks.check('the import is an error', any(message.startswith('No version of radar here suits') for message in editor.errors()), editor.errors())
    click_in(editor, '#main .package-card[data-package="radar"]', 'Change versions')
    editor.wait_dialog()
    checks.equal('it starts at =2.0', editor.field('text')['value'], '=2.0')
    editor.set_field('text', '^1.2')
    editor.dialog_ok()
    wait_packages(editor, 'packages?.list?.[0]?.requirement === "^1.2" && packages.failures.length === 0', 'radar back')
    checks.equal('radar is back, and still locked', [card(editor, 'radar')['head'], card(editor, 'radar')['facts'][3]],
                 ['RADAR 1.2.0 · SYSTEMS', ['ds.lock', 'Locked in ds.lock']])
    checks.equal('no errors', editor.errors(), [])


def use_package(editor):
    before = editor.text()
    click_in(editor, '#status .packages-box', '+ Package')
    editor.wait_dialog()
    choices = editor.js("return [...document.querySelectorAll('dialog.ask-dialog[open] select[data-key=name] option')].map(o => [o.value, o.textContent])")
    checks.equal('the packages found that ds.toml doesn\'t list: the project\'s and those with OSTW-Expanded', [value for value, _ in choices],
                 ['beacon', 'compass', 'ostw-library', 'pathfinding'])
    checks.equal('each with its newest version, layer and where it is', choices[0][1],
                 'beacon 2.0.1 · prefabs · in packages/beacon — A light that turns on after a few pings.')
    checks.check('the bundled library is std', choices[2][1].startswith('ostw-library 1.0.0 · std · comes with OSTW-Expanded'), choices[2][1])
    checks.equal('it imports it in the open file unless told not to', editor.js("return document.querySelector('dialog.ask-dialog[open] [data-key=import]').checked"), True)
    editor.set_field('name', 'beacon')
    editor.dialog_ok()
    wait_packages(editor, 'packages?.list?.find(item => item.name === "beacon")?.measured', 'beacon to be measured')
    checks.check('ds.toml takes beacon ^2.0', 'beacon = "^2.0"' in read('ds.toml'), read('ds.toml'))
    checks.equal('main.ostw imports it after its other import', editor.text(), before.replace('import "@radar";\n', 'import "@radar";\nimport "@beacon";\n'))
    shown = card(editor, 'beacon')
    measured = editor.js("return window.ostwEditor.compile.packages.list.find(item => item.name === 'beacon').measured")
    checks.equal('beacon adds its own rule and variable, not radar\'s', [measured['rules'], measured['variables'], measured['subroutines']], [1, 1, 0])
    checks.equal('the card: a prefab that uses radar, not locked yet', [shown['head'], shown['facts'][2:]], ['BEACON 2.0.1 · PREFABS', [
        ['Asked for by', 'the project (^2.0)'], ['Uses', 'radar 1.2.0'], ['ds.lock', 'Not in ds.lock yet']]])
    checks.equal('the parts over what it states are marked', shown['over'], ['variables', 'elements'])
    checks.equal('and said', shown['problems'][-1], ['warning', f'beacon states it adds at most 1 rule and 5 elements, but importing it adds 1 variable (it states 0), '
                                                                f'{measured["elements"]} elements (it states 5) in this build: update [cost] in its package.toml'])
    checks.check('it can state the new cost', 'State this cost' in shown['buttons'], shown['buttons'])
    checks.equal('the box asks to lock again', box(editor)['buttons'], ['+ Package', 'Lock again'])
    checks.equal('radar is still asked for by the project, and now beacon too', card(editor, 'radar')['facts'][2],
                 ['Asked for by', 'the project (^1.2); beacon 2.0.1 (^1.0)'])


def imports_page(editor):
    editor.outline('Imported files')
    time.sleep(0.2)
    rows = editor.js("return [...document.querySelectorAll('#main tr.package-import')].map(tr => [tr.children[0].textContent, tr.children[1].textContent])")
    checks.equal('the Imports page names each package import\'s package', [row[0] for row in rows], ['@radar', '@beacon'])
    checks.equal('with what it adds', rows[0][1], 'Package radar 1.2.0, systems: adds 1 rule, 2 variables and 12 elements')
    editor.js("[...document.querySelectorAll('#main tr.package-import button')].find(b => b.textContent === '@beacon').click()")
    time.sleep(0.3)
    checks.equal('its link opens the Packages page', editor.js("return window.ostwEditor.open.list"), 'packages')


def import_here(editor):
    before = editor.text()
    editor.click_button('+ Use package', within='#outline')
    editor.wait_dialog()
    editor.set_field('name', 'compass')
    editor.js("const box = document.querySelector('dialog.ask-dialog[open] [data-key=import]'); box.checked = false; box.dispatchEvent(new Event('change'));")
    editor.dialog_ok()
    wait_packages(editor, 'packages?.list?.some(item => item.name === "compass")', 'compass')
    checks.equal('not imported: main.ostw is as it was', editor.text(), before)
    checks.check('ds.toml takes compass ^0.3', 'compass = "^0.3"' in read('ds.toml'), read('ds.toml'))
    rows = {row[0]: row for row in box(editor)['rows']}
    checks.equal('the box: compass isn\'t imported', rows['compass'][1:4], ['0.3.0', 'std', 'not imported'])
    editor.outline('Packages and their versions')
    shown = card(editor, 'compass')
    checks.equal('its card says it is measured once imported, and offers to import it', [shown['note'], shown['buttons'][0]],
                 ['Not imported yet: what it adds is measured once a file imports it.', 'Import it in main.ostw'])
    click_in(editor, '#main .package-card[data-package="compass"]', 'Import it in main.ostw')
    wait_packages(editor, 'packages?.list?.find(item => item.name === "compass")?.measured', 'compass to be measured')
    checks.equal('the import is added', editor.text(), before.replace('import "@beacon";\n', 'import "@beacon";\nimport "@compass";\n'))
    rows = {row[0]: row for row in box(editor)['rows']}
    checks.equal('a std package adds nothing', rows['compass'][3], 'adds nothing')
    checks.equal('its card says so', card(editor, 'compass')['note'],
                 'A std package adds nothing until its code is used. Calls to its code cost what they compile to, where they are.')
    editor.undo()
    checks.equal('undo takes the import out', editor.text(), before)


def take_out(editor):
    editor.outline('Packages and their versions')
    click_in(editor, '#main .package-card[data-package="beacon"]', 'Take out')
    editor.wait("return document.querySelector('dialog.ask-dialog[open]')", message='the question')
    question = editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")
    checks.check('it asks first, saying the imports stay', 'The files that import it still do' in question, question)
    editor.js("document.querySelector('dialog.ask-dialog[open] button[value=remove]').click()")
    wait_packages(editor, '!packages?.list?.find(item => item.name === "beacon")?.declared', 'beacon to be taken out')
    checks.check('ds.toml doesn\'t list beacon', 'beacon' not in read('ds.toml'), read('ds.toml'))
    checks.contains('main.ostw still imports it, so the compile says to list it', warnings(editor),
                    'beacon isn\'t in ds.toml\'s [packages], so its version isn\'t checked or locked: add beacon = "^2.0" there')
    shown = card(editor, 'beacon')
    checks.equal('its card says its version isn\'t checked, and can\'t take it out again', [shown['facts'][1], 'Take out' in shown['buttons']],
                 [['Versions', 'Not in ds.toml: its version isn\'t checked or locked'], False])


def layers(editor):
    wait_packages(editor, 'packages?.list?.length === 2', 'the layers project')
    shown = box(editor)
    checks.equal('the box: high is measured, low has an error', [row[:3] + row[4:] for row in shown['rows']],
                 [['high', '1.0.0', 'systems', None, None], ['low', '1.0.0', 'std', '1 to look at', 'error']])
    message = ('low is a std package, so it can\'t use high, a systems package: a package uses only packages of its own layer or below '
               '(std, then systems, then prefabs)')
    checks.contains('the compile has the error', editor.errors(), message)
    editor.outline('Packages and their versions')
    checks.equal('its card has it, as an error', card(editor, 'low')['problems'], [['error', message]])
    checks.equal('and isn\'t measured while it has it', card(editor, 'low')['note'], 'Not measured while it has errors.')
    shown = card(editor, 'high')
    checks.equal('high, which only low uses: low gives its versions; it adds less than it states, and isn\'t offered for importing',
                 [shown['facts'][1], shown['facts'][2], shown['cost'][3], shown['buttons']],
                 [['Versions', 'Not in ds.toml: the packages that use it give the versions it takes'], ['Asked for by', 'low 1.0.0 (^1.0)'],
                  ['Elements', '5', '10'], []])
    checks.equal('the outline\'s dot is an error\'s', editor.js("""const heading = [...document.querySelectorAll('#outline .outline-heading')].find(h => h.firstChild.textContent === 'Packages');
        return !!heading.nextElementSibling.querySelector('.dot.error');"""), True)


def main():
    global folder
    folder = write_project('packages-main', {
        'ds.toml': '[packages]\nradar = "^1.0"\n', 'main.ostw': MAIN,
        'packages/radar/package.toml': RADAR_TOML, 'packages/radar/radar.ostw': RADAR,
        'packages/beacon/package.toml': BEACON_TOML, 'packages/beacon/beacon.ostw': BEACON,
        'packages/compass/package.toml': COMPASS_TOML, 'packages/compass/compass.ostw': COMPASS})
    layered = write_project('packages-layers', {
        'ds.toml': '[packages]\nlow = "^1.0"\n', 'main.ostw': LAYERS_MAIN,
        'packages/low/package.toml': LOW_TOML, 'packages/low/low.ostw': 'import "@high";\n',
        'packages/high/package.toml': HIGH_TOML, 'packages/high/high.ostw': HIGH})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            for label, group in [('first look', first_look), ('page', page), ('state cost', state_cost), ('lock', lock),
                                 ('change versions', change_versions), ('use package', use_package), ('imports page', imports_page),
                                 ('import here', import_here), ('take out', take_out)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
            editor.open(*restart_server(layered))
            checks.run('layers', lambda: layers(editor))
            checks.equal('no editor errors there either', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'packages-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
