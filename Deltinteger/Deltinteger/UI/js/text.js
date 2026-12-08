// Text helpers. The compiler reports positions as [startLine, startCharacter, endLine, endCharacter], counted from 0.
// The editor never rewrites a whole file: every change replaces one span of text, so comments, spacing and
// line endings everywhere else stay exactly as the user wrote them.

export class TextIndex {
  constructor(text) {
    this.text = text;
    this.starts = [0];
    for (let i = 0; i < text.length; i++) if (text.charCodeAt(i) === 10) this.starts.push(i + 1);
    this.eol = text.includes('\r\n') ? '\r\n' : '\n';
  }

  get lineCount() { return this.starts.length; }

  offset(line, character) {
    if (line >= this.starts.length) return this.text.length;
    return Math.min(this.starts[line] + character, this.lineEnd(line));
  }

  start(range) { return this.offset(range[0], range[1]); }
  end(range) { return this.offset(range[2], range[3]); }
  slice(range) { return range ? this.text.slice(this.start(range), this.end(range)) : ''; }

  /** Offset of the line's first character. */
  lineStart(line) { return this.starts[Math.min(line, this.starts.length - 1)]; }

  /** Offset just before the line's line break. */
  lineEnd(line) {
    if (line + 1 >= this.starts.length) return this.text.length;
    let end = this.starts[line + 1] - 1;
    if (end > 0 && this.text[end - 1] === '\r') end--;
    return end;
  }

  /** Offset after the line's line break (the start of the next line). */
  lineEndWithBreak(line) {
    return line + 1 >= this.starts.length ? this.text.length : this.starts[line + 1];
  }

  lineText(line) { return this.text.slice(this.lineStart(line), this.lineEnd(line)); }

  /** The whitespace at the start of a line. */
  indentOf(line) { return /^[ \t]*/.exec(this.lineText(line))[0]; }

  /** True when only whitespace comes before the position on its line. */
  startsLine(line, character) { return this.lineText(line).slice(0, character).trim() === ''; }

  /** The line and character of an offset. */
  position(offset) {
    let low = 0, high = this.starts.length - 1;
    while (low < high) {
      const middle = (low + high + 1) >> 1;
      if (this.starts[middle] <= offset) low = middle; else high = middle - 1;
    }
    return [low, offset - this.starts[low]];
  }
}

export function replace(text, start, end, insert) {
  return text.slice(0, start) + insert + text.slice(end);
}

/** True when position a ([line, character]) comes before or at b. */
export function before(a0, a1, b0, b1) {
  return a0 < b0 || (a0 === b0 && a1 <= b1);
}

/** True when the range contains the position. */
export function contains(range, line, character) {
  return range && before(range[0], range[1], line, character) && before(line, character, range[2], range[3]);
}

/** Quotes text as an OSTW string literal. */
export function quote(text) {
  return '"' + text.replace(/\\/g, '\\\\').replace(/"/g, '\\"') + '"';
}

/** The text of an OSTW string literal without its quotes. */
export function unquote(literal) {
  if (!literal) return '';
  return literal.replace(/^@?"/, '').replace(/"$/, '').replace(/\\(["\\])/g, '$1');
}
