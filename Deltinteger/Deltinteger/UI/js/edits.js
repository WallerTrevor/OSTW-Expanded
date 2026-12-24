// Every change the Basic view makes is a text edit at the ranges the compiler reported. Each function takes the
// file's TextIndex and returns the new text. Statements, conditions and rules that sit on lines of their own are
// moved and deleted as whole lines, so the file keeps its layout.

import { replace, quote } from './text.js';

const STEP = '    ';

/** Applies several [start, end, insert] edits at once (positions in the original text). */
export function applyEdits(text, edits) {
  const sorted = [...edits].sort((a, b) => b[0] - a[0]);
  for (const [start, end, insert] of sorted) text = replace(text, start, end, insert);
  return text;
}

/**
 * The one edit ([start, end, insert]) that turns `before` into `after`, from what their starts and their ends share.
 * Edits worked out on the same text, in places apart from each other, can then be made together with applyEdits.
 */
export function diffEdit(before, after) {
  const shortest = Math.min(before.length, after.length);
  let start = 0;
  while (start < shortest && before[start] === after[start]) start++;
  let tail = 0;
  while (tail < shortest - start && before[before.length - 1 - tail] === after[after.length - 1 - tail]) tail++;
  return [start, before.length - tail, after.slice(start, after.length - tail)];
}

/**
 * The span of a statement or condition, including its # comment and its semicolon. When it has its lines to
 * itself, the span covers those whole lines (with the line break), so removing it leaves no gap.
 */
export function lineSpan(index, range, commentRange) {
  const first = commentRange ?? range;
  let start = index.offset(first[0], first[1]);
  let end = index.end(range);
  const text = index.text;
  // A statement's range stops before its semicolon.
  const afterSemicolon = /^[ \t]*;/.exec(text.slice(end, end + 40));
  if (afterSemicolon) end += afterSemicolon[0].length;

  const ownStart = index.startsLine(first[0], first[1]);
  const endLine = index.position(end)[0];
  const ownEnd = text.slice(end, index.lineEnd(endLine)).trim() === '';
  const whole = ownStart && ownEnd;
  if (whole) {
    start = index.lineStart(first[0]);
    end = index.lineEndWithBreak(endLine);
  }
  return { start, end, whole };
}

export function replaceRange(index, range, newText) {
  return replace(index.text, index.start(range), index.end(range), newText);
}

export function deleteSpan(index, range, commentRange) {
  const span = lineSpan(index, range, commentRange);
  return replace(index.text, span.start, span.end, '');
}

/** Swaps a statement with the sibling before (direction -1) or after (+1) it. */
export function moveStatement(index, statement, siblings, direction) {
  const position = siblings.indexOf(statement);
  const other = siblings[position + direction];
  if (position < 0 || !other) return null;
  const first = direction < 0 ? other : statement;
  const second = direction < 0 ? statement : other;
  const firstSpan = lineSpan(index, first.r, first.cmR);
  const secondSpan = lineSpan(index, second.r, second.cmR);
  if (!firstSpan.whole || !secondSpan.whole) return null;
  const text = index.text;
  return text.slice(0, firstSpan.start)
    + text.slice(secondSpan.start, secondSpan.end)
    + text.slice(firstSpan.end, secondSpan.start)
    + text.slice(firstSpan.start, firstSpan.end)
    + text.slice(secondSpan.end);
}

/** Indents every line of a snippet. */
function indentLines(snippet, indent, eol) {
  return snippet.split('\n').map(line => (line ? indent + line : line)).join(eol);
}

/**
 * A snippet as a statement: one-line code gets a semicolon, blocks (ending in a } on a line of its own) do not. One
 * line ending in a struct's {…}, "spot += {X: 0, Y: 0}", is not a block and gets one.
 */
function asStatement(snippet) {
  const trimmed = snippet.trimEnd();
  const block = trimmed.includes('\n') && trimmed.slice(trimmed.lastIndexOf('\n') + 1).trim() === '}';
  return block || trimmed.endsWith(';') ? trimmed : trimmed + ';';
}

/**
 * Inserts a statement into a block: after the given statement, or at the end of the block.
 * Returns the new text and the offset where the statement starts.
 */
export function insertStatement(index, block, afterStatement, snippet) {
  const eol = index.eol;
  const text = index.text;
  const statementText = asStatement(snippet);

  if (afterStatement) {
    const span = lineSpan(index, afterStatement.r, afterStatement.cmR);
    const indent = index.indentOf(afterStatement.r[0]);
    if (span.whole) {
      const insert = indentLines(statementText, indent, eol) + eol;
      return { text: replace(text, span.end, span.end, insert), at: span.end + indent.length };
    }
    const insert = eol + indentLines(statementText, indent, eol);
    return { text: replace(text, span.end, span.end, insert), at: span.end + eol.length + indent.length };
  }

  // The end of the block: just before its closing brace.
  const closeOffset = index.end(block.r) - 1;
  const closeLine = block.r[2];
  const last = (block.body || []).filter(Boolean).at(-1);
  const indent = last ? index.indentOf(last.r[0]) : index.indentOf(block.r[0]) + STEP;
  if (index.startsLine(closeLine, block.r[3] - 1)) {
    const lineStart = index.lineStart(closeLine);
    const insert = indentLines(statementText, indent, eol) + eol;
    return { text: replace(text, lineStart, lineStart, insert), at: lineStart + indent.length };
  }
  // "{ }" on one line.
  const closeIndent = index.indentOf(closeLine);
  const insert = eol + indentLines(statementText, indent, eol) + eol + closeIndent;
  const before = text.slice(0, closeOffset).replace(/[ \t]+$/, '');
  return { text: before + insert + text.slice(closeOffset), at: before.length + eol.length + indent.length };
}

// ~ Conditions ~

/**
 * Adds a condition after the rule's last one. With atBlock (the last one is inside an #if part), it goes on the line
 * before the rule's block instead, after the part.
 */
export function insertCondition(index, rule, expressionCode, { atBlock = false } = {}) {
  const eol = index.eol;
  const conditionText = `if (${expressionCode})`;
  const conditions = rule.conditions || [];
  const last = conditions.at(-1);
  if (last?.r && !atBlock) {
    const end = index.end(last.r);
    const indent = index.indentOf(last.r[0]);
    return replace(index.text, end, end, eol + indent + conditionText);
  }
  // No conditions yet: put it on the line before the rule's block.
  const block = rule.body;
  if (index.startsLine(block.r[0], block.r[1])) {
    const lineStart = index.lineStart(block.r[0]);
    return replace(index.text, lineStart, lineStart, index.indentOf(block.r[0]) + conditionText + eol);
  }
  const blockStart = index.start(block.r);
  return replace(index.text, blockStart, blockStart, conditionText + eol);
}

export function toggleConditionDisabled(index, condition) {
  if (condition.disabledR) {
    const start = index.start(condition.disabledR);
    let end = index.end(condition.disabledR);
    while (/[ \t]/.test(index.text[end] ?? '')) end++;
    return replace(index.text, start, end, '');
  }
  const start = index.start(condition.r);
  return replace(index.text, start, start, 'disabled ');
}

// ~ Rules ~

/** The lines a rule takes up, from "disabled"/"rule:" to its closing brace. */
export function ruleSpan(index, rule) {
  const firstRange = rule.disabledR ?? rule.ruleR ?? rule.r;
  return lineSpan(index, [firstRange[0], firstRange[1], rule.r[2], rule.r[3]], null);
}

export function ruleText(index, rule) {
  const span = ruleSpan(index, rule);
  return index.text.slice(span.start, span.end).replace(/(\r?\n)+$/, '');
}

export function deleteRules(index, rules) {
  return deleteBlocks(index, rules.map(rule => ruleSpan(index, rule)));
}

/**
 * Deletes top-level blocks (rules, enums...) given their spans from lineSpan. Each takes one blank line with it, so
 * deleting leaves no gap.
 */
export function deleteBlocks(index, spans) {
  const text = index.text;
  const ranges = spans.map(span => {
    let end = span.end;
    // Take the blank line after the block with it.
    const following = /^[ \t]*\r?\n/.exec(text.slice(end, end + 20));
    if (following && span.whole) end += following[0].length;
    return [span.start, end, span.whole];
  }).sort((a, b) => a[0] - b[0]);
  // Blocks next to each other become one range.
  const merged = [];
  for (const range of ranges) {
    const last = merged[merged.length - 1];
    if (last && range[0] <= last[1]) last[1] = Math.max(last[1], range[1]);
    else merged.push([...range]);
  }
  // Blocks at the end of the file have no blank line after them: take the one before them instead.
  const last = merged[merged.length - 1];
  if (last && last[2] && text.slice(last[1]).trim() === '') {
    const before = /\r?\n[ \t]*\r?\n$/.exec(text.slice(Math.max(0, last[0] - 20), last[0]));
    if (before) last[0] -= before[0].length - before[0].indexOf('\n') - 1;
  }
  return applyEdits(text, merged.map(([start, end]) => [start, end, '']));
}

export function newRule(eol, name, eventCode = 'OngoingGlobal') {
  return `rule: ${quote(name)}${eol}Event.${eventCode}${eol}{${eol}}`;
}

/** Inserts rule text after a rule (or at the end of the file), separated by a blank line. */
export function insertRules(index, afterRule, rulesText) {
  const eol = index.eol;
  const normalized = rulesText.replace(/\r?\n/g, eol).replace(/(\r?\n)+$/, '');
  if (afterRule) {
    const span = ruleSpan(index, afterRule);
    const at = span.whole ? span.end : index.end(afterRule.r);
    const insert = (span.whole ? eol : eol + eol) + normalized + (span.whole ? eol : '');
    return { text: replace(index.text, at, at, insert), at: at + (span.whole ? eol.length : eol.length * 2) };
  }
  const text = index.text.replace(/\s*$/, '');
  const separator = text.length ? eol + eol : '';
  return { text: text + separator + normalized + eol, at: text.length + separator.length };
}

export function toggleRuleDisabled(index, rule) {
  if (rule.disabledR) {
    const start = index.start(rule.disabledR);
    const end = rule.ruleR ? index.start(rule.ruleR) : index.end(rule.disabledR);
    return replace(index.text, start, end, '');
  }
  const start = index.start(rule.ruleR ?? rule.r);
  return replace(index.text, start, start, 'disabled ');
}

export function renameRule(index, rule, name) {
  return replaceRange(index, rule.nameR, quote(name));
}

/**
 * Sets the rule's Event, Team or Player. A null value removes the setting. Setting the event to
 * Ongoing - Global also removes Team and Player, which a global rule cannot have.
 */
export function setRuleSettings(index, rule, changes) {
  return applyEdits(index.text, ruleSettingEdits(index, rule, changes));
}

/** The edits ([start, end, insert]) that setRuleSettings makes. */
function ruleSettingEdits(index, rule, changes) {
  const eol = index.eol;
  const edits = [];
  const settings = rule.settings || [];
  // New ones go on lines of their own after the last, else after the rule's head: its name, or a class's rule's
  // "for self" and "every 0.25" (ObjectRules.cs), whichever is written last. They line up with "rule".
  const insertAfter = settings.at(-1)?.r ?? lastWritten(index, [rule.ruleR, rule.nameR, rule.forVarR, rule.everyR]);
  const insertAt = index.end(insertAfter);
  const indent = rule.ruleR ? index.indentOf(rule.ruleR[0]) : '';
  let pending = '';

  for (const [name, value] of Object.entries(changes)) {
    const existing = settings.find(setting => setting.name === name);
    if (existing && value === null) {
      const span = lineSpan(index, existing.r, null);
      edits.push(span.whole ? [span.start, span.end, ''] : withSpaceBefore(index, span));
    } else if (existing) {
      edits.push([index.start(existing.valueR), index.end(existing.valueR), value]);
    } else if (value !== null) {
      pending += eol + indent + `${name}.${value}`;
    }
  }
  if (pending) edits.push([insertAt, insertAt, pending]);
  return edits;
}

/** Of some ranges (missing ones skipped), the one that ends last. */
function lastWritten(index, ranges) {
  return ranges.filter(Boolean).reduce((last, range) => (index.end(range) > index.end(last) ? range : last));
}

/** The edit removing a span that shares its line with other code, with the spaces before it: "rule for self" keeps no gap. */
function withSpaceBefore(index, span) {
  let start = span.start;
  while (start > 0 && /[ \t]/.test(index.text[start - 1])) start--;
  return [start, span.end, ''];
}

// ~ Enums ~
// An enum's choices are a comma-separated list between braces: "enum Part { Cannon = 3, Wing = 4 }", usually one
// choice per line. Edits keep the file's style: its commas, its indentation, and choices on one line or several.

/** Offsets of an enum's "{" and "}" (-1 when the file does not have them yet). */
export function enumBraces(index, item) {
  const text = index.text;
  const end = index.end(item.r);
  const open = text.indexOf('{', index.end(item.nameR ?? item.r));
  const close = text[end - 1] === '}' ? end - 1 : -1;
  return { open: open >= 0 && open < end ? open : -1, close };
}

/** True when only whitespace comes between an offset and the end of its line. */
function restOfLineIsBlank(index, offset) {
  const line = index.position(offset)[0];
  return index.text.slice(offset, index.lineEnd(line)).trim() === '';
}

/** Adds a choice (OSTW code such as "Cannon = 3") after the enum's last choice. */
export function enumAddValue(index, item, code) {
  const text = index.text, eol = index.eol;
  const values = (item.values || []).filter(value => value.r);
  if (values.length) {
    const last = values[values.length - 1];
    const lastEnd = index.end(last.r);
    const comma = /^[ \t]*,/.exec(text.slice(lastEnd));
    const at = comma ? lastEnd + comma[0].length : lastEnd;
    // One choice per line: the new one goes on its own line, indented like the last.
    if (index.startsLine(last.r[0], last.r[1]) && restOfLineIsBlank(index, at)) {
      return replace(text, at, at, (comma ? '' : ',') + eol + index.indentOf(last.r[0]) + code + (comma ? ',' : ''));
    }
    // Choices on one line: "{ A, B }" becomes "{ A, B, C }".
    return replace(text, at, at, (comma ? ' ' : ', ') + code + (comma ? ',' : ''));
  }
  const { open, close } = enumBraces(index, item);
  if (open < 0 || close < 0) return null;
  const between = text.slice(open + 1, close);
  if (between.trim() !== '') return replace(text, open + 1, open + 1, ' ' + code + ' ');
  if (!between.includes('\n')) return replace(text, open + 1, close, ' ' + code + ' ');
  const indent = index.indentOf(index.position(open)[0]);
  return replace(text, open + 1, close, eol + indent + STEP + code + eol + indent);
}

/** Removes a choice and the comma that went with it. */
export function enumDeleteValue(index, item, valueIndex) {
  const text = index.text;
  const values = item.values || [];
  const value = values[valueIndex];
  let start = index.start(value.r), end = index.end(value.r);
  const comma = /^[ \t]*,/.exec(text.slice(end));
  if (!comma && valueIndex > 0) {
    // The last choice has no comma after it: remove the one before it instead, from the end of the choice
    // before, so the list does not end with a comma it did not have.
    return replace(text, index.end(values[valueIndex - 1].r), end, '');
  }
  if (comma) end += comma[0].length;
  if (index.startsLine(value.r[0], value.r[1]) && restOfLineIsBlank(index, end)) {
    start = index.lineStart(value.r[0]);
    end = index.lineEndWithBreak(index.position(end)[0]);
  } else {
    end += /^[ \t]*/.exec(text.slice(end))[0].length;
  }
  return replace(text, start, end, '');
}

/** Swaps a choice with the one before (direction -1) or after (+1) it. Commas and spacing stay where they are. */
export function enumMoveValue(index, item, valueIndex, direction) {
  const values = item.values || [];
  const other = values[valueIndex + direction];
  const value = values[valueIndex];
  if (!other || !value) return null;
  return applyEdits(index.text, [
    [index.start(value.r), index.end(value.r), index.slice(other.r)],
    [index.start(other.r), index.end(other.r), index.slice(value.r)],
  ]);
}

// ~ Rule templates ~
// A rule template's list (RuleTemplates.cs) is written like an enum's choices: values with commas between them, in
// brackets, "for hero in [Hero.Ana, Hero.Mercy]", on one line or one value per line. The same edits keep its style.

/** Adds a value at the end of a template's list written out ([] gets its first). */
export function templateAddValue(index, template, code) {
  if ((template.values || []).some(value => value.r)) return enumAddValue(index, template, code);
  const list = template.list;
  if (list?.k !== 'array' || !list.r) return null;
  return replace(index.text, index.start(list.r) + 1, index.end(list.r) - 1, code);
}

/** Removes a value of a template's list and the comma that went with it. */
export function templateDeleteValue(index, template, valueIndex) {
  return enumDeleteValue(index, template, valueIndex);
}

/** Swaps a value of a template's list with the one before (-1) or after (+1) it. */
export function templateMoveValue(index, template, valueIndex, direction) {
  return enumMoveValue(index, template, valueIndex, direction);
}

/**
 * Makes a rule a template with an empty list: "for hero in []" after its name (and its order), or
 * "for (hero, price) in []" for several names. Its values are added after.
 */
export function makeTemplate(index, rule, names) {
  const after = rule.orderR ?? rule.nameR;
  if (!after || !names.length) return null;
  const at = index.end(after);
  const head = names.length === 1 ? names[0] : `(${names.join(', ')})`;
  return replace(index.text, at, at, ` for ${head} in []`);
}

/** Sets a choice's value ("= 3"), or removes it when code is empty so the choice is numbered by its position. */
export function enumSetValue(index, value, code) {
  const text = index.text;
  if (value.valueR) {
    if (code) return replaceRange(index, value.valueR, code);
    let start = text.lastIndexOf('=', index.start(value.valueR) - 1);
    while (start > 0 && /[ \t]/.test(text[start - 1])) start--;
    return replace(text, start, index.end(value.valueR), '');
  }
  if (!code) return null;
  const at = index.end(value.r);
  return replace(text, at, at, ' = ' + code);
}

export function newEnum(eol, name) {
  return `enum ${name}${eol}{${eol}}`;
}

/** Inserts a top-level block (an enum...) after another item, or at the end of the file, set off by blank lines. */
export function insertBlock(index, afterRange, blockText) {
  const eol = index.eol;
  const normalized = blockText.replace(/\r?\n/g, eol).replace(/(\r?\n)+$/, '');
  if (afterRange) {
    const span = lineSpan(index, afterRange, null);
    const at = span.whole ? span.end : index.end(afterRange);
    const insert = (span.whole ? eol : eol + eol) + normalized + (span.whole ? eol : '');
    return replace(index.text, at, at, insert);
  }
  const text = index.text.replace(/\s*$/, '');
  return text + (text.length ? eol + eol : '') + normalized + eol;
}

/** Deletes a top-level declaration (an enum, a struct...), and the blank line that went with it. */
export function deleteDeclaration(index, item) {
  return deleteBlocks(index, [lineSpan(index, item.r, null)]);
}

// ~ Structs ~
// A struct is a set of named fields, one declaration per line: "struct BankTier { public Number Cost; ... }". Code
// makes a value of it with {Cost: 10, InterestRate: 2}, which must give every field, so adding or deleting a field
// also changes those values.

/** A struct's fields: the members each value of the struct holds (not static members or macros). */
export function structFields(item) {
  return (item.members || []).filter(member => member.k === 'var' && !member.macro && !(member.attrs || []).includes('static'));
}

/** Adds a field ("public Number Cost;") on a line of its own after the struct's last field, or first in its braces. */
export function structAddField(index, item, code) {
  const text = index.text, eol = index.eol;
  const last = structFields(item).at(-1);
  if (last) {
    const span = lineSpan(index, last.r, last.cmR);
    if (span.whole) return replace(text, span.end, span.end, index.indentOf(last.r[0]) + code + eol);
    return replace(text, span.end, span.end, ' ' + code);
  }
  const { open, close } = enumBraces(index, item);
  if (open < 0 || close < 0) return null;
  const braceLine = index.position(open)[0];
  const indent = index.indentOf(braceLine);
  const firstMember = (item.members || [])[0];
  const memberIndent = firstMember && index.startsLine(firstMember.r[0], firstMember.r[1]) ? index.indentOf(firstMember.r[0]) : indent + STEP;
  const between = text.slice(open + 1, close);
  if (!between.trim()) {
    if (!between.includes('\n')) return replace(text, open + 1, close, ' ' + code + ' ');
    return replace(text, open + 1, close, eol + memberIndent + code + eol + indent);
  }
  if (restOfLineIsBlank(index, open + 1)) {
    const at = index.lineEndWithBreak(braceLine);
    return replace(text, at, at, memberIndent + code + eol);
  }
  return replace(text, open + 1, open + 1, ' ' + code);
}

/** The edit ([start, end, '']) that removes a field: its lines (with its # comment), or just it on a shared line. */
export function structFieldRemoval(index, field) {
  const span = lineSpan(index, field.r, field.cmR);
  let end = span.end;
  if (!span.whole) end += /^[ \t]*/.exec(index.text.slice(end))[0].length;
  return [span.start, end, ''];
}

/** Swaps a field with the one before (direction -1) or after (+1) it. Null unless both have their lines to themselves. */
export function structMoveField(index, item, fieldIndex, direction) {
  const fields = structFields(item);
  return moveStatement(index, fields[fieldIndex], fields, direction);
}

export function newStruct(eol, name, fieldCode) {
  return `struct ${name}${eol}{${eol}${STEP}${fieldCode}${eol}}`;
}

/**
 * Where an expression starting at `start` ends: the offset of the first "," or closing bracket outside brackets,
 * strings and comments. -1 when it runs into a ";" or the end of the text first.
 */
function expressionEnd(text, start) {
  let depth = 0;
  for (let i = start; i < text.length; i++) {
    const char = text[i];
    if (char === '"' || char === "'") {
      for (i++; i < text.length && text[i] !== char; i++) if (text[i] === '\\') i++;
    } else if (char === '/' && text[i + 1] === '/') {
      i = text.indexOf('\n', i);
      if (i < 0) return -1;
    } else if (char === '/' && text[i + 1] === '*') {
      i = text.indexOf('*/', i + 2);
      if (i < 0) return -1;
      i++;
    } else if ('([{'.includes(char)) depth++;
    else if (')]}'.includes(char)) {
      if (depth === 0) return i;
      depth--;
    } else if (depth === 0 && char === ',') return i;
    else if (depth === 0 && char === ';') return -1;
  }
  return -1;
}

/** The offset after the last character before `offset` that is not a space or line break. */
function trimBack(text, offset) {
  while (offset > 0 && /\s/.test(text[offset - 1])) offset--;
  return offset;
}

/**
 * The edit that adds "Name: value" (code) to a struct value ({Cost: 10, InterestRate: 2}) whose "}" is at closeRange.
 * A value written one entry per line gets the new entry on a line of its own. Null when no "}" is there.
 */
export function structValueAddition(index, closeRange, code) {
  const text = index.text;
  const close = index.start(closeRange);
  if (text[close] !== '}') return null;
  const at = trimBack(text, close);
  if (text[at - 1] === '{') return [at, at, code];
  const lastLine = index.position(at - 1)[0];
  const ownLine = index.startsLine(closeRange[0], closeRange[1]);
  const separator = ownLine ? index.eol + index.indentOf(lastLine) : ' ';
  if (text[at - 1] === ',') return [at, at, separator + code + ','];
  return [at, at, ',' + separator + code];
}

/**
 * The edit that removes "Name: value" from a struct value, given where Name is ({Cost: 10} names Cost). Null when the
 * name there is not a key of a struct value (a use like tier.Cost), or where its value ends cannot be told.
 */
export function structValueRemoval(index, keyRange) {
  const text = index.text;
  const keyStart = index.start(keyRange), keyEnd = index.end(keyRange);
  const before = trimBack(text, keyStart);
  const opener = text[before - 1];
  const colon = /^\s*:/.exec(text.slice(keyEnd));
  if ((opener !== '{' && opener !== ',') || !colon) return null;
  const end = expressionEnd(text, keyEnd + colon[0].length);
  if (end < 0) return null;
  const valueEnd = trimBack(text, end);
  if (text[end] === ',') {
    // More entries follow: remove this one with its comma, as whole lines when it has its lines to itself.
    let removeEnd = end + 1;
    const keyLine = keyRange[0];
    const commaLine = index.position(end)[0];
    if (index.startsLine(keyLine, keyRange[1]) && restOfLineIsBlank(index, removeEnd)) {
      return [index.lineStart(keyLine), index.lineEndWithBreak(commaLine), ''];
    }
    removeEnd += /^[ \t]*/.exec(text.slice(removeEnd))[0].length;
    return [keyStart, removeEnd, ''];
  }
  if (text[end] !== '}') return null;
  // The last entry: remove the comma before it, so the value does not end with a comma it did not have.
  if (opener === ',') return [before - 1, valueEnd, ''];
  return [keyStart, valueEnd, ''];
}

// ~ Classes ~
// A class has fields, one declaration per line, then constructors and methods: blocks set off by blank lines.
// "class Weapon { public Number Ammo = 30; public constructor(in Number ammo) {…} public void Fire() {…} }". Code
// makes an object with new Weapon(…), which names no fields, so adding or deleting a field changes no other code.

/** A class's fields: its variables, static ones included (not macros). */
export function classFields(item) {
  return (item.members || []).filter(member => member.k === 'var' && !member.macro);
}

/** A class's methods: its functions, macros included. */
export function classMethods(item) {
  return (item.members || []).filter(member => member.k === 'function');
}

/** The indent a class's members have: the first member's, else one step more than the class's "{". */
function memberIndent(index, item, open) {
  const first = [...(item.members || []), ...(item.constructors || []), ...(item.destructor ? [item.destructor] : []), ...(item.rules || [])].filter(member => member.r)
    .sort((a, b) => index.start(a.r) - index.start(b.r))[0];
  if (first && index.startsLine(first.r[0], first.r[1])) return index.indentOf(first.r[0]);
  return index.indentOf(index.position(open)[0]) + STEP;
}

/**
 * Inserts a member (OSTW code, one line or several) into a class: after `after` (a member or constructor), or
 * first inside its braces when `after` is null. A block (a method or constructor) is set off by blank lines; a field
 * goes on the line after the one before it. Returns the new text and the offset where the member starts, or null when
 * the place shares its line with other code.
 */
export function insertMember(index, item, after, code, block) {
  const text = index.text, eol = index.eol;
  const { open, close } = enumBraces(index, item);
  if (open < 0 || close < 0) return null;
  const indent = memberIndent(index, item, open);
  const lines = indentLines(code.replace(/\r\n/g, '\n'), indent, eol);
  const insert = (at, lead, trail) => ({ text: replace(text, at, at, lead + lines + trail), at: at + lead.length + indent.length });
  if (after) {
    const span = lineSpan(index, after.r, after.cmR);
    if (!span.whole) return null;
    if (!block) return insert(span.end, '', eol);
    // A blank line before the block, and one after it unless a blank line or the class's "}" follows already.
    const spaced = /^[ \t]*(\r?\n|})/.test(text.slice(span.end));
    return insert(span.end, eol, eol + (spaced ? '' : eol));
  }
  const braceIndent = index.indentOf(index.position(open)[0]);
  // An empty class: "{ }" or "{" and "}" on lines of their own.
  if (!text.slice(open + 1, close).trim()) {
    return { text: replace(text, open + 1, close, eol + lines + eol + braceIndent), at: open + 1 + eol.length + indent.length };
  }
  if (!restOfLineIsBlank(index, open + 1)) return null;
  // Members follow: the new one goes first, set off from them by a blank line unless it and they are fields.
  const at = index.lineEndWithBreak(index.position(open)[0]);
  const next = at + /^\s*/.exec(text.slice(at))[0].length;
  const nextIsField = classFields(item).some(field => index.start(field.cmR ?? field.r) === next);
  const blankAfter = (block || !nextIsField) && !/^[ \t]*\r?\n/.test(text.slice(at));
  return insert(at, '', eol + (blankAfter ? eol : ''));
}

/** Adds a field after the class's last field, or first in the class. */
export function classAddField(index, item, code) {
  return insertMember(index, item, classFields(item).at(-1) ?? null, code, false);
}

/** The member a new block of a kind goes after: the last of its kind, else the last of the kinds that come before it. */
function lastOf(index, groups) {
  for (const group of groups) {
    const placed = group.filter(member => member.r);
    if (placed.length) return placed.reduce((last, member) => (index.start(member.r) > index.start(last.r) ? member : last));
  }
  return null;
}

/** Adds a constructor after the last constructor, else after the fields, else first in the class. */
export function classAddConstructor(index, item, code) {
  return insertMember(index, item, lastOf(index, [item.constructors || [], classFields(item)]), code, true);
}

/** Adds the destructor (Destructors.cs) after the constructors, else after the fields, else first in the class. */
export function classAddDestructor(index, item, code) {
  return insertMember(index, item, lastOf(index, [item.constructors || [], classFields(item)]), code, true);
}

/** Adds a method after the last method, else after the destructor, the constructors or the fields, else first in the class. */
export function classAddMethod(index, item, code) {
  return insertMember(index, item, lastOf(index, [classMethods(item), item.destructor ? [item.destructor] : [], item.constructors || [], classFields(item)]), code, true);
}

// ~ A class's rules ~
// A class's rule runs for each of its objects (ObjectRules.cs): "rule every 0.25 { ... }" goes over all of them on an
// interval, and "rule for self { ... }" runs for the object a player's self holds, as a rule for each player that can
// take an Event, a Team and a Player. Its name is optional: rule: "Cool down" every 0.25 { ... }.

/** Adds a rule (code) after the class's last rule, else after its methods, destructor, constructors or fields. */
export function classAddRule(index, item, code) {
  return insertMember(index, item, lastOf(index, [item.rules || [], classMethods(item), item.destructor ? [item.destructor] : [],
    item.constructors || [], classFields(item)]), code, true);
}

/** A new class's rule, with no actions yet: rule: "Cool down" for self every 0.5 { }. name, forVar and every are optional. */
export function newClassRule(name, forVar, every) {
  return newMethod('rule' + (name ? `: ${quote(name)}` : '') + (forVar ? ` for ${forVar}` : '') + (every ? ` every ${every}` : ''));
}

/** Names a class's rule: rule every 1 becomes rule: "Cool down" every 1. An empty name takes its name away. */
export function nameClassRule(index, rule, name) {
  if (rule.nameR) {
    if (name) return replaceRange(index, rule.nameR, quote(name));
    // The ':' and the name, which follow "rule".
    return replace(index.text, index.end(rule.ruleR), index.end(rule.nameR), '');
  }
  if (!name) return index.text;
  const at = index.end(rule.ruleR);
  return replace(index.text, at, at, `: ${quote(name)}`);
}

/**
 * Changes what a class's rule runs for and how often: forVar is a player variable's name ("rule for self"), or null for
 * each of the class's objects (one loop, "rule every 0.25"), which has no Event, Team or Player: those go. every is
 * the seconds as code, or null for none. Left out (undefined), either stays as it is. The rule's head is written
 * again: rule, its name, for, every, then any setting written among them.
 */
export function setClassRuleHead(index, rule, { forVar, every } = {}) {
  const written = range => (range ? index.slice(range) : null);
  forVar = forVar === undefined ? written(rule.forVarR) : forVar;
  every = every === undefined ? written(rule.everyR) : every;
  const start = index.start(rule.ruleR);
  const end = index.end(lastWritten(index, [rule.ruleR, rule.nameR, rule.forVarR, rule.everyR]));
  const settings = rule.settings || [];
  const among = settings.filter(setting => index.start(setting.r) >= start && index.end(setting.r) <= end);
  const head = 'rule' + (rule.nameR ? ': ' + written(rule.nameR) : '') + (forVar ? ` for ${forVar}` : '') + (every ? ` every ${every}` : '')
    + (forVar ? among.map(setting => ' ' + written(setting.r)).join('') : '');
  const edits = [[start, end, head]];
  if (!forVar) {
    for (const setting of settings.filter(setting => !among.includes(setting))) {
      const span = lineSpan(index, setting.r, null);
      edits.push(span.whole ? [span.start, span.end, ''] : withSpaceBefore(index, span));
    }
  }
  return applyEdits(index.text, edits);
}

// ~ Operators ~
// A struct's or record's operator (OperatorOverloads.cs): "public Vec2 operator +(Vec2 left, Vec2 right): {X: …};", a
// member whose name is the operator. Code then uses it as + is used for numbers: spot + step.

/** A struct's or record's operators. */
export function typeOperators(item) {
  return (item.members || []).filter(member => member.k === 'function' && member.operator);
}

/**
 * Adds an operator (code on one line) after the type's last operator, else after its last member, else first in its
 * braces. A record without braces ("record Stats(Number Hp);") gets them. Returns the new text, or null when the place
 * shares its line with other code.
 */
export function typeAddOperator(index, item, code) {
  const text = index.text, eol = index.eol;
  const end = index.end(item.r);
  if (item.record) {
    // A record's members follow its values: a "{" before them would be found in a value's {…}.
    const afterValues = item.record.closeR ? index.end(item.record.closeR) : index.end(item.nameR ?? item.r);
    const open = text.indexOf('{', afterValues);
    if (open < 0 || open >= end) {
      // No members yet: the ';' after the values becomes braces around the operator, each on a line of its own.
      const semicolon = text.lastIndexOf(';', end - 1);
      if (semicolon < afterValues) return null;
      const indent = index.indentOf(index.position(index.start(item.r))[0]);
      return replace(text, semicolon, semicolon + 1, `${eol}${indent}{${eol}${indent}${STEP}${code}${eol}${indent}}`);
    }
  }
  const members = (item.members || []).filter(member => member.r && !member.recordField)
    .sort((a, b) => index.start(a.r) - index.start(b.r));
  const operators = typeOperators(item);
  const after = operators.at(-1) ?? members.at(-1) ?? null;
  // The first operator is set off from the members before it by a blank line, as one after an operator with actions
  // is; the others follow on the next line.
  return insertMember(index, item, after, code, !operators.length || !!after?.body)?.text ?? null;
}

/**
 * Deletes a block member (a method or constructor) with one blank line beside it, so no gap is left: the blank line
 * after it, or the one before it when it is last in the class.
 */
export function deleteMember(index, member) {
  const text = index.text;
  const span = lineSpan(index, member.r, member.cmR);
  let { start, end } = span;
  if (!span.whole) return replace(text, start, end + /^[ \t]*/.exec(text.slice(end))[0].length, '');
  const following = /^[ \t]*\r?\n/.exec(text.slice(end));
  if (following) end += following[0].length;
  else {
    const before = /\r?\n[ \t]*\r?\n$/.exec(text.slice(Math.max(0, start - 20), start));
    if (before) start -= before[0].length - before[0].indexOf('\n') - 1;
  }
  return replace(text, start, end, '');
}

/** The edit ([start, end, '']) that removes a field. A field first in its class takes the blank line after it along. */
export function classFieldRemoval(index, field) {
  const [start, end] = structFieldRemoval(index, field);
  const text = index.text;
  if (/\{[ \t]*\r?\n$/.test(text.slice(Math.max(0, start - 20), start))) {
    const blank = /^[ \t]*\r?\n/.exec(text.slice(end));
    if (blank) return [start, end + blank[0].length, ''];
  }
  return [start, end, ''];
}

/** Swaps a field with the one before (direction -1) or after (+1) it. Null unless both have their lines to themselves. */
export function classMoveField(index, item, fieldIndex, direction) {
  const fields = classFields(item);
  return moveStatement(index, fields[fieldIndex], fields, direction);
}

/** Where a member's own code starts: after its # comment. */
function memberStart(index, member) {
  // After its comment and its tags (@Hud): its words (globalvar, public...) come next.
  const before = member.tags?.at(-1)?.r ?? member.cmR;
  if (!before) return index.start(member.r);
  const end = index.end(before);
  return end + /^\s*/.exec(index.text.slice(end))[0].length;
}

/**
 * Sets a variable's tags. `wanted` maps a tag's name (Setting, Hud, Inspect) to its text (`@Hud("Wave")`) or to null to
 * take it away; a name left out is kept as it is. A new tag goes after the others, before the variable's words; a tag
 * alone on its line goes with its line. Null when nothing changes.
 */
export function setTags(index, variable, wanted) {
  const text = index.text;
  const changes = [];
  let added = '';
  for (const [name, tag] of Object.entries(wanted)) {
    const existing = (variable.tags || []).find(given => given.name === name);
    if (existing && tag) {
      if (text.slice(index.start(existing.r), index.end(existing.r)) !== tag) changes.push([index.start(existing.r), index.end(existing.r), tag]);
    } else if (existing) changes.push(tagRemoval(index, existing));
    else if (tag) added += tag + ' ';
  }
  if (added) {
    const at = memberStart(index, variable);
    changes.push([at, at, added]);
  }
  return changes.length ? applyEdits(text, changes) : null;
}

/** The edit taking a tag away: its line when it is alone there, else the tag and the spaces on one side of it. */
function tagRemoval(index, tag) {
  const text = index.text;
  const start = index.start(tag.r), end = index.end(tag.r);
  const lineStart = text.lastIndexOf('\n', start - 1) + 1;
  const spacesAfter = /^[ \t]*/.exec(text.slice(end))[0].length;
  const endsLine = /^[ \t]*(\r?\n|$)/.test(text.slice(end));
  if (/^[ \t]*$/.test(text.slice(lineStart, start)) && endsLine) {
    const lineBreak = /^[ \t]*(\r?\n)?/.exec(text.slice(end))[0].length;
    return [lineStart, end + lineBreak, ''];
  }
  if (endsLine) {
    let from = start;
    while (from > lineStart && /[ \t]/.test(text[from - 1])) from--;
    return [from, end + spacesAfter, ''];
  }
  return [start, end + spacesAfter, ''];
}

/**
 * Sets who can use a member: "public", "protected" or "private". A member without the word has `implied` access (a
 * method's is public, a field's private), so choosing that changes nothing. Null when nothing changes.
 */
export function setAccess(index, member, access, implied = 'private') {
  if (member.accessR) return replaceRange(index, member.accessR, access);
  if (access === implied) return null;
  const at = memberStart(index, member);
  return replace(index.text, at, at, access + ' ');
}

/**
 * Changes a member's kind word ("static" or "virtual"): `from` becomes `to`, `to` is added (after "public",
 * "protected" or "private" when there is one), or `from` is taken away when `to` is null. Null when nothing changes.
 */
export function setKindWord(index, member, from, to) {
  const text = index.text;
  const at = from ? (member.attrs || []).indexOf(from) : -1;
  const range = at >= 0 ? member.attrsR?.[at] : null;
  if (from && !range) return null;
  if (range && to) return replaceRange(index, range, to);
  if (range) {
    const end = index.end(range);
    return replace(text, index.start(range), end + /^[ \t]*/.exec(text.slice(end))[0].length, '');
  }
  if (!to) return null;
  const after = member.accessR ? index.end(member.accessR) : -1;
  const position = after >= 0 ? after + /^[ \t]*/.exec(text.slice(after))[0].length : memberStart(index, member);
  return replace(text, position, position, to + ' ');
}

/**
 * Sets which of `words` (static, readonly, const...) a member has: those in `wanted`, in the order of `words`, after its
 * public, protected or private (else first). The others of `words` it has go. Null when nothing changes.
 */
export function setModifiers(index, member, words, wanted) {
  const text = index.text;
  const attrs = member.attrs || [];
  const want = words.filter(word => wanted.includes(word));
  if (attrs.filter(word => words.includes(word)).join(' ') === want.join(' ')) return null;
  const changes = [];
  for (let i = 0; i < attrs.length; i++) {
    if (!words.includes(attrs[i])) continue;
    const range = member.attrsR?.[i];
    if (!range) return null;
    const end = index.end(range);
    changes.push([index.start(range), end + /^[ \t]*/.exec(text.slice(end))[0].length, '']);
  }
  if (want.length) {
    const after = member.accessR ? index.end(member.accessR) : -1;
    const position = after >= 0 ? after + /^[ \t]*/.exec(text.slice(after))[0].length : memberStart(index, member);
    // After the removals in the list: one may start where this goes, and applyEdits keeps the order of equal starts.
    changes.push([position, position, want.join(' ') + ' ']);
  }
  return applyEdits(text, changes);
}

/** Sets the word before a class's 'class': "abstract", "sealed", or '' for neither. Null when nothing changes. */
export function setClassModifier(index, item, word) {
  const text = index.text;
  if ((item.modifier ?? '') === word) return null;
  if (item.modifierR) {
    if (word) return replaceRange(index, item.modifierR, word);
    const end = index.end(item.modifierR);
    return replace(text, index.start(item.modifierR), end + /^[ \t]*/.exec(text.slice(end))[0].length, '');
  }
  if (!item.keywordR) return null;
  const at = index.start(item.keywordR);
  return replace(text, at, at, word + ' ');
}

/** Sets the value a field starts with ("= 30"), or removes it when code is empty. Null when nothing changes. */
export function setFieldValue(index, field, code) {
  const text = index.text;
  if (field.valueR) {
    if (code) return replaceRange(index, field.valueR, code);
    let start = text.lastIndexOf('=', index.start(field.valueR) - 1);
    while (start > 0 && /[ \t]/.test(text[start - 1])) start--;
    return replace(text, start, index.end(field.valueR), '');
  }
  if (!code || !field.nameR) return null;
  const at = index.end(field.nameR);
  return replace(text, at, at, ' = ' + code);
}

export function newClass(eol, name, base = '') {
  return `class ${name}${base ? ' : ' + base : ''}${eol}{${eol}}`;
}

/** A method with an empty body: "public void Name(params) { }", or one returning `returnCode` when it returns a value. */
/**
 * A new property over a field: "public Number Health { get: health; set { health = value; } }", laid out on lines.
 * setAccess ("private", "protected" or '') is who can assign it, when not whoever can use it.
 */
export function newProperty(head, field, setAccess = '') {
  return `${head}\n{\n${STEP}get: ${field};\n${STEP}${setAccess ? setAccess + ' ' : ''}set\n${STEP}{\n${STEP}${STEP}${field} = value;\n${STEP}}\n}`;
}

/**
 * Adds a case for each name (BossPart.Shield) before a switch statement's '}', each with a break, indented like its
 * other cases. Null when the switch's '}' is not where its range ends.
 */
export function switchAddCases(index, statement, names) {
  const text = index.text, eol = index.eol;
  const close = index.end(statement.r) - 1;
  if (text[close] !== '}') return null;
  const closeLine = index.position(close)[0];
  const braceIndent = index.indentOf(closeLine);
  const firstCase = (statement.body || []).find(child => child?.k === 'case' && child.r);
  const caseIndent = firstCase ? index.indentOf(firstCase.r[0]) : braceIndent + STEP;
  const lines = names.map(name => `${caseIndent}case ${name}:${eol}${caseIndent}${STEP}break;${eol}`).join('');
  if (index.startsLine(closeLine, close - index.lineStart(closeLine))) {
    const at = index.lineStart(closeLine);
    return replace(text, at, at, lines);
  }
  return replace(text, close, close, eol + lines + braceIndent);
}

/** A class's properties: its declarations with a get (macros without parameters too). */
export function classProperties(item) {
  return (item.members || []).filter(member => member.k === 'var' && member.macro);
}

/** Adds a property after the last property, else after the fields, else first in the class. */
export function classAddProperty(index, item, code) {
  return insertMember(index, item, lastOf(index, [classProperties(item), classFields(item)]), code, true);
}

export function newMethod(head, returnCode = null) {
  return `${head}\n{\n${returnCode ? STEP + 'return ' + returnCode + ';\n' : ''}}`;
}

// ~ Interfaces ~
// An interface is methods without bodies, one per line: "interface Damageable { void TakeDamage(Number amount); }". A
// class names the interfaces it implements after ':', next to the class it extends: "class Zombie : Enemy, Damageable".

/** A new interface with no methods yet. */
export function newInterface(eol, name) {
  return `interface ${name}${eol}{${eol}}`;
}

/** Adds a method (code such as "void Heal(Number amount);") on the line after the interface's last method, or first in it. */
export function interfaceAddMethod(index, item, code) {
  const methods = (item.methods || []).filter(method => method.r);
  return insertMember(index, { ...item, members: methods, constructors: [] }, methods.at(-1) ?? null, code, false);
}

/** Adds a type to those a class names after ':': "class Zombie : Enemy" becomes "class Zombie : Enemy, Damageable". */
export function classAddInherited(index, item, name) {
  const written = (item.inheritsR || []).filter(Boolean);
  if (written.length) {
    const at = index.end(written.at(-1));
    return replace(index.text, at, at, ', ' + name);
  }
  // None yet: " : Damageable" goes after the class's name (and its type parameters), before its "{".
  const { open } = enumBraces(index, item);
  if (open < 0) return null;
  let at = open;
  while (at > 0 && /\s/.test(index.text[at - 1])) at--;
  return replace(index.text, at, at, ' : ' + name);
}

/** Removes the type at position `i` of those a class names after ':', with its comma, or with the ':' when it is the only one. */
export function classRemoveInherited(index, item, i) {
  const written = item.inheritsR || [];
  if (!written[i] || written.some(range => !range)) return null;
  const text = index.text;
  if (written.length === 1) {
    if (!item.inheritR) return null;
    let start = index.start(item.inheritR);
    while (start > 0 && /[ \t]/.test(text[start - 1])) start--;
    return replace(text, start, index.end(written[0]), '');
  }
  // The first goes with the comma after it; any other with the comma before it.
  if (i === 0) return replace(text, index.start(written[0]), index.start(written[1]), '');
  return replace(text, index.end(written[i - 1]), index.end(written[i]), '');
}

// ~ Machines ~
// A machine is states, each a block set off by blank lines inside the machine's braces, with its exit actions right
// after its block: "machine Brain { state Idle { … } state Chase { … } exit { … } }".

// ~ Save codes ~
// A save code lists the variables it keeps, an entry a line: "playervar savecode Progress { level(1, 50); quests[24]; }".

/** A save code's entry: "level(1, 50);", "beatBoss;", "quests[24];" or "upgrades[10](0, 5);". */
export function saveCodeEntry(name, count = null, min = null, max = null) {
  return `${name}${count ? `[${count}]` : ''}${min !== null && min !== undefined ? `(${min}, ${max})` : ''};`;
}

/** A new save code keeping one variable: "playervar savecode Progress { level(1, 50); }", or the game's without playervar. */
export function newSaveCode(eol, name, playervar, entryCode) {
  return `${playervar ? 'playervar ' : ''}savecode ${name}${eol}{${eol}${STEP}${entryCode}${eol}}`;
}

/** Adds an entry on a line of its own after the save code's last, or first in its braces, as a struct's field goes. */
export function saveCodeAddEntry(index, item, code) {
  const entries = (item.entries || []).filter(entry => entry.r).map(entry => ({ k: 'var', r: entry.r }));
  return structAddField(index, { r: item.r, nameR: item.nameR, members: entries }, code);
}

/** A new machine with empty states: "playervar machine Brain { state Idle { } state Chase { } }". */
export function newMachine(eol, name, playervar, stateNames) {
  const states = stateNames.map(state => `${STEP}state ${state}${eol}${STEP}{${eol}${STEP}}`).join(eol + eol);
  return `${playervar ? 'playervar ' : ''}machine ${name}${eol}{${eol}${states}${eol}}`;
}

/** Adds an empty state after the machine's last state, or first inside its braces. Returns { text, at } or null. */
export function machineAddState(index, item, name) {
  const states = (item.states || []).filter(state => state.r);
  return insertMember(index, { ...item, members: states, constructors: [] }, states.at(-1) ?? null, `state ${name}\n{\n}`, true);
}

/** Gives a state exit actions: an empty "exit { }" on the lines after its block. Returns { text, at }. */
export function machineAddExit(index, state) {
  const eol = index.eol;
  const end = index.end(state.body.r);
  const indent = index.indentOf(state.body.r[0]);
  const insert = `${eol}${indent}exit${eol}${indent}{${eol}${indent}}`;
  return { text: replace(index.text, end, end, insert), at: end + eol.length + indent.length };
}

/** Removes a state's exit actions: the word exit and its block. */
export function machineRemoveExit(index, state) {
  return replace(index.text, index.end(state.body.r), index.end(state.exitBody.r), '');
}

// ~ Constraints ~
// A type parameter's constraints are a where clause: "class Pool<T> where T : Damageable", after the type's name and
// what it extends, and after a method's parameters, "void HitAll<T>(T[] targets) where T : Damageable"
// (GenericConstraints.cs).

/** Gives a type parameter one more constraint: added to its where clause, or a new clause after the others, else after
 * the type's name and what it extends (before its "{", or a record's values), or after a method's ")". */
export function addConstraint(index, item, param, typeName) {
  const clauses = (item.constraints || []).filter(clause => clause.typesR?.length && clause.typesR.every(Boolean));
  const own = clauses.find(clause => clause.param === param);
  if (own) {
    const at = index.end(own.typesR.at(-1));
    return replace(index.text, at, at, ', ' + typeName);
  }
  let at;
  if (clauses.length) at = index.end(clauses.at(-1).typesR.at(-1));
  else if (item.k === 'function') {
    if (!item.closeR) return null;
    at = index.end(item.closeR);
  } else if (item.record) {
    if (!item.record.closeR) return null;
    at = index.end(item.record.closeR);
  } else {
    const { open } = enumBraces(index, item);
    if (open < 0) return null;
    at = open;
    while (at > 0 && /\s/.test(index.text[at - 1])) at--;
  }
  return replace(index.text, at, at, ` where ${param} : ${typeName}`);
}

/** Takes the constraint at position `i` from a type parameter's where clause, with its comma, or the whole clause when
 * it is the only one. */
export function removeConstraint(index, item, param, i) {
  const clause = (item.constraints || []).find(clause => clause.param === param);
  const written = clause?.typesR || [];
  if (!written[i] || written.some(range => !range)) return null;
  const text = index.text;
  if (written.length === 1) {
    if (!clause.whereR) return null;
    let start = index.start(clause.whereR);
    while (start > 0 && /[ \t]/.test(text[start - 1])) start--;
    return replace(text, start, index.end(written[0]), '');
  }
  // The first goes with the comma after it; any other with the comma before it.
  if (i === 0) return replace(text, index.start(written[0]), index.start(written[1]), '');
  return replace(text, index.end(written[i - 1]), index.end(written[i]), '');
}

// ~ Extension methods ~
// "void Heal(this Player player, Number amount)" is also called on a value: player.Heal(5) is Heal(player, 5). Taking
// "this" away leaves only the plain call, so the calls on a value are written as plain calls first.

/** The whole first word of a parameter list to take out: "this" and the spaces after it, as [start, end]. */
export function wordAndSpaces(index, range) {
  const text = index.text;
  let end = index.end(range);
  while (end < text.length && (text[end] === ' ' || text[end] === '\t')) end++;
  return [index.start(range), end];
}

/**
 * Turns calls of an extension method on a value ("player.Heal(5)", "(a + b).Doubled()") into plain calls ("Heal(player,
 * 5)", "Doubled(a + b)"), in a file's text, for the method's name at `ranges` (the compiler's links to it). A call
 * inside the value or the values given is turned too: log.Doubled().Doubled() is Doubled(Doubled(log)). `extra` edits
 * ([start, end, insert], outside those calls) are made with them. Returns { text, count, missed }: count is how many
 * calls changed, and missed the ranges right after a dot that the parse did not show as calls (left as they were).
 */
export function plainCalls(index, parse, ranges, extra = []) {
  const text = index.text;
  const wanted = new Set(ranges.map(range => index.start(range)));
  const spots = extra.map(([start, end, insert]) => ({ start, end, rewrite: () => insert }));
  const matched = new Set();
  let count = 0;
  const visit = node => {
    if (Array.isArray(node)) { node.forEach(visit); return; }
    if (!node || typeof node !== 'object') return;
    const call = node.right;
    if (node.k === 'dot' && node.r && call?.k === 'call' && call.r && call.target?.k === 'id' && call.target.r && wanted.has(index.start(call.target.r))) {
      // A value in brackets goes in without them: (a + b).Doubled() is Doubled(a + b).
      const value = node.left?.k === 'group' && node.left.value?.r ? node.left.value : node.left;
      const open = text.indexOf('(', index.end(call.target.r));
      if (value?.r && open >= 0 && open < index.end(call.r)) {
        const spot = { start: index.start(node.r), end: index.end(node.r) };
        const hasValues = (call.args || []).length > 0;
        spot.rewrite = () => {
          const rest = within(open + 1, spot.end);
          return text.slice(index.start(call.r), open + 1) + within(index.start(value.r), index.end(value.r))
            + (hasValues ? ', ' + rest.replace(/^[ \t]+/, '') : rest);
        };
        spots.push(spot);
        matched.add(index.start(call.target.r));
        count++;
      }
    }
    for (const child of Object.values(node)) if (child && typeof child === 'object') visit(child);
  };
  // The text from start to end with the outermost spots inside it rewritten (which rewrite those inside them).
  const within = (start, end) => {
    const inside = spots.filter(spot => spot.start >= start && spot.end <= end);
    const outermost = inside.filter(spot => !inside.some(other => other !== spot && other.start <= spot.start && other.end >= spot.end))
      .sort((a, b) => a.start - b.start);
    let result = '', at = start;
    for (const spot of outermost) {
      result += text.slice(at, spot.start) + spot.rewrite();
      at = spot.end;
    }
    return result + text.slice(at, end);
  };
  visit(parse?.items ?? []);
  // A use right after a dot is a call on a value: one the parse did not show would break once "this" goes.
  const missed = ranges.filter(range => {
    const start = index.start(range);
    if (matched.has(start)) return false;
    let at = start - 1;
    while (at >= 0 && /\s/.test(text[at])) at--;
    return text[at] === '.';
  });
  return { text: within(0, text.length), count, missed };
}

// ~ Namespaces ~
// "namespace Shapes { ... }" keeps the names in it apart from the rest of the project; "using Shapes;" at the top of a
// file lets that file write them without "Shapes.".

/** Adds "using Name;" on a line of its own: after the line of `afterRange` (the file's last using or import), or first
 * in the file. */
export function addUsing(index, afterRange, name) {
  const eol = index.eol, text = index.text, line = `using ${name};`;
  if (!afterRange) return line + eol + (text.trim() ? eol : '') + text.replace(/^(\r?\n)+/, '');
  const span = lineSpan(index, afterRange, null);
  if (span.whole && span.end > 0 && text[span.end - 1] === '\n') return replace(text, span.end, span.end, line + eol);
  return replace(text, span.end, span.end, eol + line);
}

/** Removes a using's line. */
export function removeUsing(index, using) {
  return deleteSpan(index, using.r, null);
}

/** A namespace block to add at the end of the file. */
export function newNamespace(eol, name) {
  return `namespace ${name}${eol}{${eol}}`;
}

/** The first line of an item, its doc comment (# or // lines just above it) included. */
function itemFirstLine(index, item) {
  let first = [item.cmR, item.disabledR, item.ruleR, item.r].filter(Boolean)
    .reduce((earliest, range) => (range[0] < earliest[0] || (range[0] === earliest[0] && range[1] < earliest[1]) ? range : earliest));
  let line = first[0];
  while (line > 0 && /^\s*(#|\/\/)/.test(index.lineText(line - 1))) line--;
  return [line, line === first[0] ? first[1] : index.indentOf(line).length];
}

/**
 * Moves a top-level item (a rule, an event, a class...) into a namespace block, as its last item (`into`: { keywordR,
 * closeR }), or out of the blocks it is in, to just after the outermost of them (`into` null, `outermost` that block).
 * Its lines (its doc comment's too) are indented for where they go. Null when the item doesn't have its lines to itself.
 */
export function moveToNamespace(index, item, into, outermost = null) {
  const text = index.text, eol = index.eol;
  const [firstLine, firstCharacter] = itemFirstLine(index, item);
  const span = lineSpan(index, [firstLine, firstCharacter, item.r[2], item.r[3]], null);
  if (!span.whole || (!into && !outermost)) return null;
  const lines = text.slice(span.start, span.end).replace(/(\r?\n)+$/, '').split(/\r?\n/);
  const oldIndent = index.indentOf(firstLine);
  const indent = into ? index.indentOf(into.keywordR[0]) + STEP : index.indentOf(outermost.keywordR[0]);
  const moved = lines.map(line => !line.trim() ? '' : line.startsWith(oldIndent) ? indent + line.slice(oldIndent.length) : indent + line.trimStart()).join(eol);

  let at, insert;
  if (into) {
    const closeLine = into.closeR[0];
    if (index.startsLine(closeLine, into.closeR[1])) {
      // Before the line of its closing brace, after a blank line unless it is empty.
      at = index.lineStart(closeLine);
      const previous = closeLine > 0 ? index.lineText(closeLine - 1).trim() : '';
      insert = (previous === '' || previous.endsWith('{') ? '' : eol) + moved + eol;
    } else {
      at = index.start(into.closeR);
      insert = eol + moved + eol + index.indentOf(into.keywordR[0]);
    }
  } else {
    at = index.lineEndWithBreak(outermost.closeR[2]);
    insert = at === text.length && !text.endsWith('\n') ? eol + eol + moved : eol + moved + eol;
  }
  // The blank line after it goes with it.
  let end = span.end;
  const following = /^[ \t]*\r?\n/.exec(text.slice(end, end + 20));
  if (following && at !== end) end += following[0].length;
  return applyEdits(text, [[span.start, end, ''], [at, at, insert]]);
}

// ~ Builds: #if, #elif, #else and #endif lines ~
// A directive is a line of its own, '#' first: #if DEBUG keeps the lines up to its #endif in builds with DEBUG only.

/**
 * Puts lines first..last between "#if condition" and "#endif", indented like the first of them: the lines are then
 * built only when the condition holds.
 */
export function wrapInIf(index, first, last, condition) {
  const indent = index.indentOf(first);
  const eol = index.eol;
  const afterLast = index.lineEndWithBreak(last);
  // The last line of the file may have no line break after it.
  const closing = afterLast === index.text.length && index.lineEnd(last) === afterLast
    ? eol + indent + '#endif'
    : indent + '#endif' + eol;
  return applyEdits(index.text, [
    [index.lineStart(first), index.lineStart(first), indent + '#if ' + condition + eol],
    [afterLast, afterLast, closing],
  ]);
}

/**
 * Inserts a statement on a line of its own right after `line` (an #if, #elif or #else line), so it goes into that
 * line's part. Returns the new text and the offset where the statement starts.
 */
export function insertStatementAfterLine(index, line, indent, snippet) {
  const eol = index.eol;
  const at = index.lineEndWithBreak(line);
  // The last line of the file may have no line break after it.
  const atEnd = at === index.text.length && index.lineEnd(line) === at;
  const insert = (atEnd ? eol : '') + indentLines(asStatement(snippet), indent, eol) + (atEnd ? '' : eol);
  return { text: replace(index.text, at, at, insert), at: at + (atEnd ? eol.length : 0) + indent.length };
}

/** Removes whole lines (an #if and its #endif), leaving the lines between them in every build. */
export function removeLines(index, lines) {
  return applyEdits(index.text, lines.map(line => [index.lineStart(line), index.lineEndWithBreak(line), '']));
}

/** Gives an #if or #elif line a new condition. `directive` is the line as the compiler reports it ({ k, r }). */
export function setDirectiveCondition(index, directive, condition) {
  return replace(index.text, index.start(directive.r), index.end(directive.r), '#' + directive.k + ' ' + condition);
}

// ~ Work spread: paces ~
// A loop's pace goes after its head, "foreach (Player player in AllPlayers()) 4 per tick { … }", and a work queue's
// after its values, "workqueue Reward(Player player) 2 per tick { … }" (WorkSpread.cs): either way, right before the
// body.

/** A pace as code: "4 per tick", or "1 every 0.5" when `every` (the seconds, as code) is given. */
export function paceCode(count, every = null) {
  return every ? `${count} every ${every}` : `${count} per tick`;
}

/**
 * Sets a loop's or a work queue's pace: `code` ("4 per tick") replaces the one written, or goes in right after the
 * head's ")"; null takes it away, with the spaces before it. Null when there is no body to write it before.
 */
export function setPace(index, item, code) {
  const text = index.text;
  if (item.pace?.r) {
    if (code) return replaceRange(index, item.pace.r, code);
    let start = index.start(item.pace.r);
    while (start > 0 && (text[start - 1] === ' ' || text[start - 1] === '\t')) start--;
    return replace(text, start, index.end(item.pace.r), '');
  }
  if (!code) return text;
  if (!item.body?.r) return null;
  const bodyStart = index.start(item.body.r);
  // Back over the spaces and line breaks before the body to the head's ")". A comment between them leaves the pace
  // just before the body.
  let at = bodyStart;
  while (at > 0 && /\s/.test(text[at - 1])) at--;
  if (text[at - 1] === ')') return replace(text, at, at, ' ' + code);
  return replace(text, bodyStart, bodyStart, code + ' ');
}

// ~ Shows (Parse/Shows.cs): "show ShieldRing for each player while (EventPlayer().shield > 0) { … }" ~

/**
 * Sets a show's condition to code, written as "while (code)" after its name, or after "for each player". Null takes the
 * condition away, from the space before "while" to the ")" before the body: then it is always there. Null back when
 * the head can't be read.
 */
export function setShowCondition(index, show, code) {
  const text = index.text;
  if (show.whileR) {
    if (!show.body?.r) return null;
    // Back over the spaces and line breaks before the body to the condition's ")".
    let end = index.start(show.body.r);
    while (end > 0 && /\s/.test(text[end - 1])) end--;
    if (text[end - 1] !== ')') return null;
    let start = index.start(show.whileR);
    if (code !== null) return replace(text, start, end, `while (${code})`);
    while (start > 0 && (text[start - 1] === ' ' || text[start - 1] === '\t')) start--;
    return replace(text, start, end, '');
  }
  if (code === null) return text;
  const after = show.forR ?? show.nameR;
  if (!after) return null;
  const at = index.end(after);
  return replace(text, at, at, ` while (${code})`);
}

/** Makes a show the game's (false) or each player's (true): writes " for each player" after its name, or takes it away. */
/**
 * Gives a test its players: "for 2 players" after its name, or nothing for none (Tests.cs). `test` is the test as the
 * syntax export gives it ({ nameR, forR }). Null when its name can't be found.
 */
export function setTestPlayers(index, test, count) {
  const text = index.text;
  const words = count ? ` for ${count} player${count === 1 ? '' : 's'}` : '';
  if (test.forR) {
    let start = index.start(test.forR);
    while (start > 0 && (text[start - 1] === ' ' || text[start - 1] === '\t')) start--;
    return replace(text, start, index.end(test.forR), words);
  }
  if (!count) return text;
  if (!test.nameR) return null;
  const at = index.end(test.nameR);
  return replace(text, at, at, words);
}

export function setShowForEach(index, show, forEach) {
  const text = index.text;
  if (forEach) {
    if (show.forR) return text;
    if (!show.nameR) return null;
    const at = index.end(show.nameR);
    return replace(text, at, at, ' for each player');
  }
  if (!show.forR) return text;
  let start = index.start(show.forR);
  while (start > 0 && (text[start - 1] === ' ' || text[start - 1] === '\t')) start--;
  return replace(text, start, index.end(show.forR), '');
}
