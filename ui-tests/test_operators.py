"""The editor and operators of structs and records (public Vec2 operator +(Vec2 left, Vec2 right): {X: ..., Y: ...};):
the OPERATORS card of a struct's and a record's page, "+ Add operator" and what it checks, changing an operator's value,
its uses, deleting one, the page of an operator with actions, the picker's Operators group, and the hover that says
what an operator runs. Run: python3 test_operators.py (it starts the test server itself, on a copy of its project in the
scratch folder, and stops it at the end).
"""

import sys
import time

from uihelp import Browser, Checks, Editor, HERE, restart_server, write_project

MAIN = """# A point on the ground.
struct Vec2
{
    public Number X;
    public Number Y;

    # Adds two points.
    public Vec2 operator +(Vec2 left, Vec2 right): {X: left.X + right.X, Y: left.Y + right.Y};
    public Vec2 operator *(Number left, Vec2 right): {X: left * right.X, Y: left * right.Y};
    public Boolean operator ==(Vec2 left, Vec2 right): left.X == right.X && left.Y == right.Y;
    public Vec2 operator -(Vec2 value): {X: -value.X, Y: -value.Y};
    public Vec2 operator /(Vec2 left, Number right): {X: left.X / right, Y: left.Y / right};
    public Vec2 operator -(Vec2 left, Vec2 right)
    {
        return {X: left.X - right.X, Y: left.Y - right.Y};
    }
}

record Stats(Number Hp, Number Speed = 5);

globalvar Vec2 spot;
globalvar Vec2 step;
playervar Vec2 mine;
globalvar Stats stats;
globalvar Number count;

rule: "Move"
{
    spot = spot + step;
    spot += step;
    spot = 2 * spot;
    count = count + 1;
}

rule: "Back"
{
    spot = spot - step;
    spot = -spot;
}

rule: "Arrived" if (spot == step)
{
    spot = {X: 0, Y: 0};
}

rule: "Each player" Event.OngoingPlayer
{
    mine += step;
}
"""

ERRORS = "return window.ostwEditor.compile.diagnostics.filter(d => d.severity === 'error').map(d => d.message)"

# An operator row's shape ("Vec2 + Vec2"), without its doc comment.
SHAPE = "const shapeOf = li => [...li.querySelector('.operator-shape').childNodes].filter(n => !n.classList?.contains('comment')).map(n => n.textContent).join('');"

checks = Checks('operators')


def outline_items(editor, section='Advanced'):
    return editor.js("""const out = []; let inside = false;
        for (const element of document.querySelectorAll('#outline > *')) {
          if (element.matches('h2')) { inside = element.firstChild.textContent === arguments[0]; continue; }
          if (inside && element.matches('.outline-item'))
            out.push([element.querySelector('.title > span').textContent, element.querySelector('.kind-tag')?.textContent ?? null]);
        }
        return out;""", section)


def card_heads(editor):
    return editor.js("return [...document.querySelectorAll('#main section.card .card-head')].map(e => e.firstChild.textContent)")


def heading(editor):
    return editor.js("return document.querySelector('#main h1')?.textContent ?? null")


def operator_rows(editor):
    """The OPERATORS card: [shape, what it gives, its value] for each row."""
    return editor.js(SHAPE + """const card = document.querySelector('#main section.card.operators');
        return card ? [...card.querySelectorAll('li.row')].map(li => [shapeOf(li), li.querySelector('.member-type').textContent,
          li.querySelector('.member-value').textContent]) : null;""")


def operator_tool(editor, shape, label):
    """Clicks a tool (Edit, Open, Uses, Delete) of the operator row with that shape."""
    found = editor.js(SHAPE + """const card = document.querySelector('#main section.card.operators');
        const row = card && [...card.querySelectorAll('li.row')].find(li => shapeOf(li) === arguments[0]);
        const button = row && [...row.querySelectorAll('.tools button')].find(b => b.textContent === arguments[1]);
        if (!button) return false; button.click(); return true;""", shape, label)
    if not found:
        raise RuntimeError(f'no tool {label} on the operator {shape}')
    time.sleep(0.2)


def card_note(editor):
    return editor.js("""const card = document.querySelector('#main section.card.operators');
        return [card?.querySelector('.empty-note')?.textContent ?? null, card?.nextElementSibling?.matches('p.enum-note') ? card.nextElementSibling.textContent : null];""")


def answer(editor, value):
    """Answers the open question with the button of that value; gives back the question's text."""
    editor.wait("return document.querySelector('dialog.ask-dialog[open]')", message='a question')
    message = editor.js("return document.querySelector('dialog.ask-dialog[open]').textContent")
    editor.js("document.querySelector(`dialog.ask-dialog[open] button[value=\"${arguments[0]}\"]`).click()", value)
    time.sleep(0.3)
    editor.settle()
    return message


def wait_for(editor, test, piece, timeout=60):
    """Waits until the file has (or lacks) `piece`: a change applies after the compiler checks it."""
    editor.wait("const s = window.ostwEditor; return s.buffers.get(s.current).text.includes(arguments[0]) === arguments[1]", piece, test,
                timeout=timeout, message=('the change ' if test else 'the removal of ') + piece)
    editor.settle()


def escape_inline_edit(editor):
    """A picked entry that must be finished opens its row as code: close it (the code stays)."""
    editor.js("""const box = document.querySelector('#main textarea.inline-edit');
        if (box) box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));""")
    editor.settle()


def titles(editor, selector):
    """[text, title] of each word with a title in the rows."""
    return editor.js("return [...document.querySelectorAll(arguments[0])].map(e => [e.textContent, e.title])", selector)


def outline(editor):
    items = outline_items(editor)
    checks.contains('the struct is in the outline', items, ['Vec2', 'STRUCT'])
    checks.contains('the record too', items, ['Stats', 'RECORD'])


def struct_page(editor):
    editor.outline('Vec2')
    checks.equal('its heading', heading(editor), 'Struct: Vec2')
    heads = card_heads(editor)
    checks.equal('fields, then operators: they are not other members', heads, ['FIELDS (2)', 'OPERATORS (6)'])
    checks.equal('each operator: how code uses it, what it gives and its value', operator_rows(editor), [
        ['Vec2 + Vec2', 'Vec2', '{X: left.X + right.X, Y: left.Y + right.Y}'],
        ['Number * Vec2', 'Vec2', '{X: left * right.X, Y: left * right.Y}'],
        ['Vec2 == Vec2', 'Boolean', 'left.X == right.X && left.Y == right.Y'],
        ['-Vec2', 'Vec2', '{X: -value.X, Y: -value.Y}'],
        ['Vec2 / Number', 'Vec2', '{X: left.X / right, Y: left.Y / right}'],
        ['Vec2 - Vec2', 'Vec2', 'actions'],
    ])
    comment = editor.js("return document.querySelector('#main section.card.operators li.row .operator-shape .comment')?.textContent ?? null")
    checks.equal("an operator's comment shows on its row", comment, 'Adds two points.')
    tools = editor.js(SHAPE + """const card = document.querySelector('#main section.card.operators');
        return [...card.querySelectorAll('li.row')].map(li => [shapeOf(li), [...li.querySelectorAll('.tools button')].map(b => b.textContent)]);""")
    checks.equal('a value is edited here, actions are opened', [tools[0], tools[5]],
                 [['Vec2 + Vec2', ['Edit', 'Uses', 'Delete']], ['Vec2 - Vec2', ['Open', 'Uses', 'Delete']]])
    empty, note = card_note(editor)
    checks.equal('no empty note', empty, None)
    checks.check('the note says how code uses them', note is not None and "a + b, with a Vec2 for a, runs Vec2's own +." in note
                 and '!= is the opposite of == when only == is given' in note, note)


def record_page(editor):
    editor.outline('Stats')
    checks.equal('its heading', heading(editor), 'Record: Stats')
    checks.contains('an OPERATORS card', card_heads(editor), 'OPERATORS (0)')
    empty, note = card_note(editor)
    checks.equal('none yet', empty, 'No operators yet: with +, code could add two Stats values as it adds numbers, a + b.')
    checks.equal('no note without operators', note, None)


def uses(editor):
    editor.outline('Vec2')
    operator_tool(editor, 'Vec2 + Vec2', 'Uses')
    editor.wait("return document.querySelector('#help h2')?.textContent.startsWith('Uses of')", message='the uses')
    checks.equal('the uses of +, with +=', editor.js("return document.querySelector('#help h2').textContent"), 'Uses of Vec2 + Vec2 (3)')
    checks.equal('where, with a player variable', editor.js("return [...document.querySelectorAll('#help button.use .text')].map(e => e.textContent.trim())"),
                 ['spot = spot + step;', 'spot += step;', 'mine += step;'])
    operator_tool(editor, 'Number * Vec2', 'Uses')
    editor.wait("return document.querySelector('#help h2')?.textContent.startsWith('Uses of Number')", message='the uses of *')
    checks.equal('the struct on the right', editor.js("return [...document.querySelectorAll('#help button.use .text')].map(e => e.textContent.trim())"),
                 ['spot = 2 * spot;'])
    operator_tool(editor, 'Vec2 == Vec2', 'Uses')
    editor.wait("return document.querySelector('#help h2')?.textContent.startsWith('Uses of Vec2 ==')", message='the uses of ==')
    checks.equal('a condition', editor.js("return [...document.querySelectorAll('#help button.use .text')].map(e => e.textContent.trim())"),
                 ['rule: "Arrived" if (spot == step)'])
    editor.click_button('Close', '#help')


def add_operator(editor):
    editor.outline('Vec2')
    before = editor.text()
    editor.click_button('+ Add operator')
    editor.wait_dialog()
    checks.equal('it starts at +', editor.field('op')['value'], '+')
    checks.equal('it offers the operators a struct can have', editor.js("return [...document.querySelector('dialog.ask-dialog [data-key=op]').options].map(o => o.value)"),
                 ['+', '-', '*', '/', '%', '^', '==', '!=', '<', '<=', '>', '>=', '-value', '!value'])
    checks.equal('two values that start as Vec2', [editor.field('left')['label'], editor.field('left')['value'], editor.field('right')['hidden'], editor.field('right')['value']],
                 ['Left value', 'Vec2', False, 'Vec2'])
    checks.equal('it gives a Vec2', editor.field('gives')['value'], 'Vec2')
    editor.set_field('op', '-value')
    checks.equal('-value takes one value', [editor.field('left')['label'], editor.field('right')['hidden']], ['Value', True])
    editor.dialog_ok()
    checks.equal('one it has already', editor.dialog_problem(), 'Vec2 already has -Vec2.')
    editor.set_field('op', '==')
    checks.equal('a comparison gives a Boolean', editor.field('gives')['value'], 'Boolean')
    checks.equal('two values again', [editor.field('left')['label'], editor.field('right')['hidden']], ['Left value', False])
    editor.dialog_ok()
    checks.equal('== it has already', editor.dialog_problem(), 'Vec2 already has Vec2 == Vec2.')
    editor.set_field('op', '<')
    editor.set_field('left', 'Number')
    editor.set_field('right', 'Number')
    editor.dialog_ok()
    checks.equal('one value must be the struct', editor.dialog_problem(), 'One of the values must be a Vec2: an operator works on the struct it is in.')
    editor.set_field('left', '')
    editor.dialog_ok()
    checks.equal('each value needs a type', editor.dialog_problem(), 'Give each value a type, and what it gives, such as Number or Vec2.')
    editor.set_field('left', 'Vec2;')
    editor.dialog_ok()
    checks.equal('a type is a name', editor.dialog_problem(), 'Vec2; is not a type: a type is a name such as Number, Vector or Vec2.')
    editor.set_field('left', 'Vec2')
    editor.set_field('right', 'Vec2')
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    line = 'public Boolean operator <(Vec2 left, Vec2 right): left.X < right.X;'
    wait_for(editor, True, line)
    checks.check('it goes after the last operator, a blank line after its actions',
                 '        return {X: left.X - right.X, Y: left.Y - right.Y};\n    }\n\n    ' + line + '\n}' in editor.text(), editor.text()[:900])
    checks.equal('it compiles', editor.errors(), [])
    checks.check('it says what it wrote', 'Added Vec2 < Vec2. Its value is field by field' in (editor.toast() or ''), editor.toast())
    checks.equal('the card shows it', operator_rows(editor)[-1], ['Vec2 < Vec2', 'Boolean', 'left.X < right.X'])
    editor.undo()
    checks.equal('undo takes it back', editor.text(), before)

    # Gives typed by hand stays as typed when the operator changes.
    editor.click_button('+ Add operator')
    editor.wait_dialog()
    editor.set_field('op', '%')
    editor.set_field('right', 'Number')
    editor.set_field('gives', 'Number')
    editor.set_field('op', '^')
    checks.equal('a type given by hand stays', editor.field('gives')['value'], 'Number')
    editor.dialog_ok()
    wait_for(editor, True, 'public Number operator ^(Vec2 left, Number right): left.X ^ right;')
    checks.check('one-line operators follow each other', 'left.Y - right.Y};\n    }\n\n    public Number operator ^' in editor.text(), editor.text()[:900])
    checks.equal('it compiles too', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.click_button('+ Add operator')
    editor.wait_dialog()
    editor.dialog_cancel()
    checks.equal('cancel changes nothing', editor.text(), before)


def add_to_record(editor):
    editor.outline('Stats')
    before = editor.text()
    editor.click_button('+ Add operator')
    editor.wait_dialog()
    checks.equal('the record is each value', [editor.field('left')['value'], editor.field('right')['value'], editor.field('gives')['value']],
                 ['Stats', 'Stats', 'Stats'])
    editor.dialog_ok()
    editor.wait("return !document.querySelector('dialog.ask-dialog[open]')", timeout=60)
    wait_for(editor, True, 'operator +(Stats left, Stats right)')
    checks.check('a record without braces gets them, the operator made with new', 'record Stats(Number Hp, Number Speed = 5)\n{\n'
                 '    public Stats operator +(Stats left, Stats right): new Stats(left.Hp + right.Hp, left.Speed + right.Speed);\n}\n' in editor.text(),
                 editor.text()[700:1200])
    checks.equal('it compiles', editor.errors(), [])
    checks.check('value by value', 'Its value is value by value' in (editor.toast() or ''), editor.toast())
    checks.equal('the record page shows it', operator_rows(editor), [['Stats + Stats', 'Stats', 'new Stats(left.Hp + right.Hp, left.Speed + right.Speed)']])

    # With braces, the next goes inside them.
    editor.click_button('+ Add operator')
    editor.wait_dialog()
    editor.set_field('op', '!value')
    checks.equal('!value gives a Boolean', editor.field('gives')['value'], 'Boolean')
    editor.dialog_ok()
    wait_for(editor, True, 'public Boolean operator !(Stats value): !value.Hp && !value.Speed;')
    checks.check('after the first', 'left.Speed + right.Speed);\n    public Boolean operator !(Stats value): !value.Hp && !value.Speed;\n}' in editor.text(),
                 editor.text()[700:1300])
    checks.equal('it compiles too', editor.errors(), [])
    editor.undo()
    editor.undo()
    checks.equal('undo, twice', editor.text(), before)


def edit_value(editor):
    editor.outline('Vec2')
    before = editor.text()
    operator_tool(editor, 'Number * Vec2', 'Edit')
    value = editor.js("return document.querySelector('#main section.card.operators input.rename')?.value ?? null")
    checks.equal('it edits the value as written', value, '{X: left * right.X, Y: left * right.Y}')
    editor.js("""const box = document.querySelector('#main section.card.operators input.rename'); box.value = '{X: left * right.X, Y: right.Y};';
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""")
    wait_for(editor, True, 'public Vec2 operator *(Number left, Vec2 right): {X: left * right.X, Y: right.Y};')
    checks.check('a ; typed after it is not doubled', 'right.Y};;' not in editor.text())
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('the row shows it', operator_rows(editor)[1], ['Number * Vec2', 'Vec2', '{X: left * right.X, Y: right.Y}'])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    # Double-clicking the value edits it too; an empty value is refused.
    editor.js("""const card = document.querySelector('#main section.card.operators');
        card.querySelectorAll('li.row')[0].querySelector('.member-value .w-code').dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));""")
    time.sleep(0.3)
    editor.js("""const box = document.querySelector('#main section.card.operators input.rename'); box.value = '  ';
        box.dispatchEvent(new Event('input')); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));""")
    time.sleep(0.3)
    checks.equal('an empty value is refused', editor.toast(), 'An operator needs a value: what it gives.')
    checks.equal('nothing changed', editor.text(), before)


def delete_operator(editor):
    editor.outline('Vec2')
    before = editor.text()
    operator_tool(editor, 'Vec2 == Vec2', 'Delete')
    message = answer(editor, 'cancel')
    checks.check('a used one says where', 'Delete Vec2 == Vec2?' in message and 'It is used in 1 place.' in message
                 and 'rule: "Arrived" if (spot == step)' in message, message)
    checks.equal('cancel keeps it', editor.text(), before)
    operator_tool(editor, 'Vec2 / Number', 'Delete')
    message = answer(editor, 'delete')
    checks.check('an unused one', 'Delete Vec2 / Number?' in message and 'Nothing uses it.' in message, message)
    wait_for(editor, False, 'operator /')
    checks.equal('its line goes', editor.text(), before.replace('    public Vec2 operator /(Vec2 left, Number right): {X: left.X / right, Y: left.Y / right};\n', ''))
    checks.equal('it compiles', editor.errors(), [])
    checks.equal('it says so', editor.toast(), 'Deleted Vec2 / Number from Vec2. Undo brings it back.')
    checks.contains('the card counts it', card_heads(editor), 'OPERATORS (5)')
    editor.undo()
    checks.equal('undo brings it back', editor.text(), before)


def block_operator(editor):
    editor.outline('Vec2')
    operator_tool(editor, 'Vec2 - Vec2', 'Open')
    editor.settle()
    checks.equal('its page', editor.js("return document.querySelector('#main .rule-head h1')?.textContent ?? null"), 'Operator: Vec2 - Vec2 gives a Vec2')
    checks.equal('back to its struct', editor.js("return document.querySelector('#main .back-link')?.textContent ?? null"), '← Struct Vec2')
    note = editor.js("return document.querySelector('#main .operator-note')?.textContent ?? ''")
    checks.check('the note: its sides and return', 'These actions run each time code uses Vec2 - Vec2: left and right are its two sides, and return gives what it is.' in note
                 and "it can't be used in a condition" in note, note)
    checks.equal('its actions', len(editor.rows()), 1)
    editor.js("document.querySelector('#main .back-link').click()")
    time.sleep(0.2)
    checks.equal('back', heading(editor), 'Struct: Vec2')
    editor.js("""const card = document.querySelector('#main section.card.operators');
        [...card.querySelectorAll('li.row')].at(-1).querySelector('.member-value button.link').click();""")
    time.sleep(0.2)
    checks.equal("the 'actions' link opens it too", editor.js("return document.querySelector('#main .rule-head h1')?.textContent ?? null"), 'Operator: Vec2 - Vec2 gives a Vec2')


def picker(editor):
    editor.outline('Move')
    before = editor.text()
    editor.open_picker('+ Add action')
    entries = editor.picker_groups().get('Operators')
    checks.equal("each struct variable, with each of its operators that gives one from one", sorted(entries or []), sorted([
        'Global.spot += Vec2', 'Global.spot /= Number', 'Global.spot -= Vec2', 'Global.step += Vec2', 'Global.step /= Number', 'Global.step -= Vec2']))
    editor.hover_entry('Global.spot += Vec2')
    doc = editor.picker_doc()
    checks.check('its help says which operator', "Sets Global.spot to Global.spot + a Vec2, with Vec2's operator + ({X: left.X + right.X, Y: left.Y + right.Y})." in doc, doc)
    editor.pick('Global.spot += Vec2')
    checks.check('the row opens to be finished', editor.js("return !!document.querySelector('#main textarea.inline-edit')"))
    escape_inline_edit(editor)
    checks.check('it adds a change with +=', '    spot += {X: 0, Y: 0};\n}' in editor.text(), editor.text()[1000:1400])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.open_picker('+ Add condition')
    entries = editor.picker_groups().get('Operators')
    checks.equal('conditions compare with ==, not with +', sorted(entries or []), ['Global.spot == Vec2', 'Global.step == Vec2'])
    editor.pick('Global.spot == Vec2')
    checks.check('a condition', 'spot == {X: 0, Y: 0}' in editor.text(), editor.text()[1000:1400])
    checks.equal('it compiles', editor.errors(), [])
    editor.undo()
    checks.equal('undo', editor.text(), before)

    editor.outline('Each player')
    editor.open_picker('+ Add action')
    entries = editor.picker_groups().get('Operators') or []
    checks.contains("a player's variable in a rule for each player", entries, 'Event Player.mine += Vec2')
    editor.close_picker()
    editor.outline('Move')
    editor.open_picker('+ Add action')
    checks.lacks('not in a global rule', editor.picker_groups().get('Operators') or [], 'Event Player.mine += Vec2')
    editor.close_picker()


def wording(editor):
    editor.outline('Move')
    checks.equal('+, += and * with the struct on the right', editor.rows(), [
        'Set Global Variable(spot, Global.spot + Global.step)', 'Modify Global Variable(spot, Add, Global.step)',
        'Set Global Variable(spot, 2 * Global.spot)', 'Set Global Variable(count, Global.count + 1)'])
    plus = "Vec2's operator +: {X: left.X + right.X, Y: left.Y + right.Y}"
    checks.equal("each says which operator it runs; a number's + does not", titles(editor, '#main section.actions li.row .words [title]'),
                 [[' + ', plus], ['Add', plus], [' * ', "Vec2's operator *: {X: left * right.X, Y: left * right.Y}"]])
    editor.outline('Back')
    checks.equal('- and -value', editor.rows(), ['Set Global Variable(spot, Global.spot - Global.step)', 'Set Global Variable(spot, -Global.spot)'])
    checks.equal('an operator with actions, and one value', titles(editor, '#main section.actions li.row .words [title]'),
                 [[' - ', "Vec2's operator - (its actions run here)"], ['-', "Vec2's operator -: {X: -value.X, Y: -value.Y}"]])
    editor.outline('Arrived')
    checks.equal('== in a condition', editor.condition_rows(), ['Global.spot  ==  Global.step'])
    checks.equal('it says so too', titles(editor, '#main section.conditions li.row .words [title]'),
                 [['  ==  ', "Vec2's operator ==: left.X == right.X && left.Y == right.Y"]])
    editor.outline('Each player')
    checks.equal("a player's variable", editor.rows(), ['Modify Player Variable(Event Player, mine, Add, Global.step)'])
    checks.equal('its += too', titles(editor, '#main section.actions li.row .words [title]'), [['Add', plus]])


def main():
    folder = write_project('operators-main', {'main.ostw': MAIN})
    with Browser() as browser:
        editor = Editor(browser)
        try:
            editor.open(*restart_server(folder))
            checks.equal('the test mode compiles', editor.js(ERRORS), [])
            for label, group in [('outline', outline), ('struct page', struct_page), ('record page', record_page), ('uses', uses),
                                 ('add operator', add_operator), ('add to a record', add_to_record), ('edit value', edit_value),
                                 ('delete operator', delete_operator), ('operator with actions', block_operator), ('picker', picker),
                                 ('wording', wording)]:
                checks.run(label, lambda: group(editor))
            checks.equal('no editor errors', editor.fatal(), None)
        finally:
            browser.screenshot(str(HERE / '.run' / 'operators-last.png'))
            import subprocess
            subprocess.run(['sh', str(HERE / 'ui-dev.sh'), 'stop'])
    return checks.report()


if __name__ == '__main__':
    sys.exit(0 if main() else 1)
