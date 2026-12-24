"""The editor and compressed arrays (@Compressed, Compression.cs): the "compressed" chip with how the array is kept and
what it costs, the COMPRESSED card of the Variables page (each array, its text, its values and its elements written out
and compressed, and what every compressed array shares), Decompressed() in rows and the help panel, the picker's
"Compressed arrays" entries, and "Tags…", which offers compressing only where it saves elements, takes a precision,
changes it and uncompresses. Run: python3 test_compressed.py (it starts the test server itself, on a copy of its project
in the scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project


def number(value):
    """A number as it is written in the code: 2 and 2.5, not 2.0."""
    return str(int(value)) if value == int(value) else repr(value)


# 60 spots of quarters and halves (3 characters an item, 42 items a string: 2 strings), 30 heights rounded to quarters
# (1 string), 40 waves written out that compressing would make smaller, and arrays it wouldn't.
SPOTS = [(-12.5 + index * 3.25, 4 + (index % 5) * 0.5, 100 - index * 2.75) for index in range(60)]
HEIGHTS = [round(1 + index * 0.37, 2) for index in range(30)]
WAVES = [10 + index * 5 for index in range(40)]

MAIN = f"""@Compressed globalvar Vector[] spots = [{', '.join(f'Vector({number(x)}, {number(y)}, {number(z)})' for x, y, z in SPOTS)}];
@Compressed(0.25) globalvar Number[] heights = [{', '.join(number(height) for height in HEIGHTS)}];
globalvar Number[] waves = [{', '.join(str(wave) for wave in WAVES)}];
globalvar Number[] few = [1, 2, 3];
globalvar Number round;
playervar Number[] marks = [{', '.join(str(wave) for wave in WAVES)}];

rule: "Start"
{{
    WaitUntil(Decompressed(), 99999);
    round = CountOf(spots);
}}

rule: "Ready"
if (Decompressed())
{{
    round = 1;
}}
"""

checks = Checks('compressed')

NOTE = 'Kept as text, decompressed at the start: rules that run then wait for Decompressed()'
HELP = ('True once every @Compressed array is decompressed. The rule "Decompress @Compressed arrays" decompresses them at the start of the game, '
        'one string of text a tick; until then they are empty or part-filled, so rules that run at the start wait for it. True when nothing is compressed.')
ABOUT = ('The @Compressed arrays are decompressed at the start of the game, one string of text a tick (3 ticks): until then they are empty or '
         'part-filled.')


def compiled(editor):
    """What the last compile says of the compressed arrays: { ticks, shared, arrays, candidates }."""
    return editor.js('return window.ostwEditor.compile.compressed')


def row_of(editor, name):
    """The cells' text, the chips ([words, title]) and the tools of the variable's row."""
    return editor.js("""const row = [...document.querySelectorAll('#main tr')].find(tr => tr.children[0]?.firstChild?.textContent === arguments[0]);
        return row && { cells: [...row.children].map(td => td.textContent),
                        chips: [...row.querySelectorAll('.member-tag:not(.dead-tag)')].map(chip => [chip.textContent, chip.title]),
                        tools: [...row.querySelectorAll('.row-tools button')].map(button => button.textContent) };""", name)


def compressed_card(editor):
    """The COMPRESSED card: its head, its rows' cells and what every compressed array shares."""
    return editor.js("""const card = document.querySelector('#main .compressed-card');
        return card && { head: card.querySelector('.card-head').textContent,
          rows: [...card.querySelectorAll('tr')].slice(1).map(tr => [...tr.children].map(td => td.textContent)),
          shared: card.querySelector('.compressed-shared').textContent };""")


def titles(editor, selector='#main li.row'):
    """[text, title] of each worded value with a title in the rows."""
    return editor.js("return [...document.querySelectorAll(arguments[0] + ' .words [title]')].map(e => [e.textContent, e.title])", selector)


def open_tags(editor, name):
    editor.outline('Global and player variables')
    editor.js("""const row = [...document.querySelectorAll('#main tr')].find(tr => tr.children[0]?.firstChild?.textContent === arguments[0]);
        [...row.querySelectorAll('.row-tools button')].find(button => button.textContent === 'Tags…').click();""", name)
    editor.wait_dialog()


def has_field(editor, key):
    return editor.js("return !!document.querySelector(`dialog.ask-dialog [data-key=\"${arguments[0]}\"]`)", key)


def checked(editor, key):
    return editor.js("return document.querySelector(`dialog.ask-dialog [data-key=\"${arguments[0]}\"]`).checked", key)


def box_label(editor, key):
    """The words beside a check box of the dialog."""
    return editor.js("return document.querySelector(`dialog.ask-dialog [data-key=\"${arguments[0]}\"]`).closest('label').textContent", key)


def check_box(editor, key, value):
    editor.js("""const box = document.querySelector(`dialog.ask-dialog [data-key="${arguments[0]}"]`);
        box.checked = arguments[1]; box.dispatchEvent(new Event('change'));""", key, value)


def undo(editor, before):
    """Undoes, checks the text is as it was, and waits for the compile: Tags… offers compressing from the last one."""
    editor.undo()
    checks.equal('undo', editor.text(), before)
    checks.equal('it compiles again', editor.errors(), [])


def save(editor):
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    editor.settle()


def variables_page(editor):
    editor.outline('Global and player variables')
    time.sleep(0.2)
    info = compiled(editor)
    spots, heights = info['arrays']
    shared = info['shared']
    # Written out: the Set and its array (2), and a Vector 7 elements (itself and 3 numbers of 2), a number 2.
    checks.equal('the elements written out', [spots['written'], heights['written']], [60 * 7 + 2, 30 * 2 + 2])
    checks.equal('how each is kept', [spots['kept'], heights['kept']], [
        {'items': 60, 'kind': 'vectors', 'strings': 2, 'itemLength': 3},
        {'items': 30, 'kind': 'numbers', 'strings': 1, 'itemLength': 1, 'precision': '0.25', 'mostMoved': 0.12}])
    checks.check('compressing saves elements', spots['own'] < spots['written'] and heights['own'] < heights['written'], info)
    checks.equal('one tick a string', info['ticks'], 3)

    checks.equal('a compressed array: its chip says how it is kept and what it costs', row_of(editor, 'spots')['chips'], [[
        'compressed', f'@Compressed: 60 vectors in 2 strings of text, decompressed over 2 ticks. Written out: 422 elements. '
        f'Compressed: {spots["own"]} for its text and decompress code, plus what every compressed array shares ({shared}).']])
    checks.equal('with a precision', row_of(editor, 'heights')['chips'], [[
        'compressed', f'@Compressed(0.25): 30 numbers in 1 string of text, decompressed over 1 tick. Written out: 62 elements. '
        f'Compressed: {heights["own"]} for its text and decompress code, plus what every compressed array shares ({shared}).']])
    checks.equal('an array written out has no chip', row_of(editor, 'waves')['chips'], [])

    card = compressed_card(editor)
    checks.check('the COMPRESSED card counts the compressed arrays and says when they are ready', card and card['head'] == 'COMPRESSED (2)' + NOTE,
                 card and card['head'])
    checks.equal('its rows: what each holds, its values, and its elements written out and compressed', card['rows'], [
        ['spots', '60 vectors in 2 strings of text, decompressed over 2 ticks', 'as written', '422 elements', str(spots['own']),
         str(422 - spots['own'])],
        ['heights', '30 numbers in 1 string of text, decompressed over 1 tick', 'rounded to 0.25 (moves 0.12 at most)', '62 elements',
         str(heights['own']), str(62 - heights['own'])]])
    saved = 422 - spots['own'] + 62 - heights['own'] - shared
    checks.equal('what they share, and what they save after it', card['shared'],
                 f'Every compressed array shares {shared} elements: the rule, the table of characters and Decompressed()\'s flag. '
                 f'The 2 compressed arrays save {saved} elements together, after what they share. Decompressed() is true after 3 ticks, one for each string.')


def wording(editor):
    editor.outline('Start')
    checks.equal('Decompressed() in an action', editor.rows(), ['Wait Until(Decompressed, 99999)', 'Set Global Variable(round, Count Of(Global.spots))'])
    checks.contains('its title says what it is', titles(editor), ['Decompressed', HELP])
    editor.outline('Ready')
    checks.equal('as the condition', editor.condition_rows(), ['Decompressed  ==  True'])
    editor.click_row('Decompressed  ==  True', '#main section.conditions li.row')
    checks.equal('the help panel', [editor.help()['name'], editor.help()['doc']], ['Decompressed', HELP])


def picker(editor):
    editor.outline('Start')
    before = editor.text()
    editor.open_picker('+ Add action')
    groups = editor.picker_groups()
    checks.equal('an action waits for it', groups.get('Compressed arrays'), ['Wait until decompressed'])
    editor.hover_entry('Wait until decompressed')
    checks.equal('its doc', editor.picker_doc().endswith('Waits until every compressed array is decompressed. ' + ABOUT), True)
    editor.pick('Wait until decompressed')
    checks.check('it waits', before.replace('    round = CountOf(spots);\n', '    round = CountOf(spots);\n    WaitUntil(Decompressed(), 99999);\n') == editor.text(),
                 editor.text())
    checks.equal('its row', editor.rows()[-1], 'Wait Until(Decompressed, 99999)')
    checks.equal('it compiles', editor.errors(), [])
    undo(editor, before)

    editor.outline('Ready')
    editor.open_picker('+ Add condition')
    checks.equal('a condition', editor.picker_groups().get('Compressed arrays'), ['Decompressed'])
    editor.hover_entry('Decompressed')
    checks.check('its doc', editor.picker_doc().endswith('True once every compressed array is decompressed. ' + ABOUT), editor.picker_doc())
    editor.pick('Decompressed')
    checks.equal('it is a condition', editor.condition_rows(), ['Decompressed  ==  True', 'Decompressed  ==  True'])
    checks.equal('it compiles', editor.errors(), [])
    undo(editor, before)


def compress_an_array(editor):
    before = editor.text()
    candidate = next(info for info in compiled(editor)['candidates'] if info['name'] == 'waves')
    checks.equal('compressing waves would save elements: written out 82', [candidate['written'], candidate['sharedMore']], [82, 0])
    open_tags(editor, 'waves')
    checks.equal('Tags… offers it, with what it saves', [box_label(editor, 'compressed'), checked(editor, 'compressed')],
                 [f'Compress it: keep the array as text, decompressed at the start of the game (saves {candidate["saves"]} elements)', False])
    checks.check('the precision waits for the box', editor.field('precision')['hidden'])
    check_box(editor, 'compressed', True)
    checks.equal('then it shows, blank: each value as written', [editor.field('precision')['hidden'], editor.field('precision')['value']], [False, ''])
    for bad in ['1.5', '0.3', '0', '-0.5', 'half']:
        editor.set_field('precision', bad)
        editor.dialog_ok()
        checks.check(f'{bad} is no precision', (editor.dialog_problem() or '').startswith('A precision is a number such as 0.5, 0.25, 0.1 or 0.01'),
                     editor.dialog_problem())
    editor.set_field('precision', '')
    save(editor)
    waves = 'globalvar Number[] waves = [10, 15,'
    checks.check('the tag goes before the variable', '\n@Compressed ' + waves in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('it says what it did, and where it is shown', editor.toast(),
                 'waves is compressed. The COMPRESSED card below shows its text and what it saves; rules that run at the start wait for Decompressed().')
    editor.outline('Global and player variables')
    time.sleep(0.2)
    card = compressed_card(editor)
    checks.equal('the card has it', [card['head'][:len('COMPRESSED (3)')], [row[0] for row in card['rows']]], ['COMPRESSED (3)', ['spots', 'heights', 'waves']])
    checks.equal('saving what Tags… said', card['rows'][2][3:], ['82 elements', str(candidate['own']), str(82 - candidate['own'])])
    undo(editor, before)

    open_tags(editor, 'waves')
    check_box(editor, 'compressed', True)
    editor.set_field('precision', '0.5')
    save(editor)
    checks.check('with a precision', '\n@Compressed(0.5) ' + waves in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    undo(editor, before)


def change_and_uncompress(editor):
    before = editor.text()
    open_tags(editor, 'heights')
    checks.equal('a compressed array is checked, its precision as written', [checked(editor, 'compressed'), editor.field('precision')['value'],
                                                                            editor.field('precision')['hidden']], [True, '0.25', False])
    checks.equal('no savings said for one compressed already', box_label(editor, 'compressed'),
                 'Compress it: keep the array as text, decompressed at the start of the game')
    editor.set_field('precision', '')
    save(editor)
    checks.check('each value as written', '\n@Compressed globalvar Number[] heights = [' in editor.text(), editor.text())
    checks.equal('it compiles', editor.errors(), [])
    editor.outline('Global and player variables')
    time.sleep(0.2)
    checks.equal('the card says so', compressed_card(editor)['rows'][1][2], 'as written')
    undo(editor, before)

    open_tags(editor, 'heights')
    editor.set_field('precision', '0.25')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    checks.equal('the same precision changes nothing', editor.toast(), 'Nothing changed.')

    open_tags(editor, 'spots')
    check_box(editor, 'compressed', False)
    checks.check('unchecked, the precision hides', editor.field('precision')['hidden'])
    save(editor)
    checks.check('uncompressed, its line is the variable alone', editor.text().startswith('globalvar Vector[] spots = [Vector(') and '@Compressed globalvar Vector' not in editor.text(),
                 editor.text()[:200])
    checks.check('it says so', 'spots has no tags now' in (editor.toast() or ''), editor.toast())
    checks.equal('it compiles', editor.errors(), [])
    editor.outline('Global and player variables')
    time.sleep(0.2)
    card = compressed_card(editor)
    checks.equal('the card keeps the other', [card['head'][:len('COMPRESSED (1)')], [row[0] for row in card['rows']]], ['COMPRESSED (1)', ['heights']])
    checks.check('and spots is offered now', 'spots' in [info['name'] for info in compiled(editor)['candidates']], compiled(editor))
    undo(editor, before)


def what_can_be_compressed(editor):
    open_tags(editor, 'few')
    checks.check('an array too small to pay for its decompress code isn\'t offered', not has_field(editor, 'compressed') and not has_field(editor, 'precision'))
    editor.dialog_cancel()
    open_tags(editor, 'marks')
    checks.check('nor a playervar', not has_field(editor, 'compressed'))
    editor.dialog_cancel()
    open_tags(editor, 'round')
    checks.check('nor a number', not has_field(editor, 'compressed'))
    editor.dialog_cancel()
    checks.equal('the candidates are those that save', [info['name'] for info in compiled(editor)['candidates']], ['waves'])


def main():
    folder = write_project('compressed-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            checks.equal('the project compiles', editor.errors(), [])
            for label, group in [('variables page', variables_page), ('wording', wording), ('picker', picker),
                                 ('compress an array', compress_an_array), ('change and uncompress', change_and_uncompress),
                                 ('what can be compressed', what_can_be_compressed)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'compressed-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
