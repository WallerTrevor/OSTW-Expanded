// Position and Direction over Vector, Seconds, Meters, Degrees and Radians over Number (Parse/Kinds.cs). A kind is its
// Vector or Number in the workshop: the editor starts, packs and makes settings of one as it would its Vector or
// Number. The compiler warns when a value of one kind is given where another goes; a plain Vector or Number goes
// anywhere.

/** Each kind: what it is of, and how the editor words a value of it. */
export const KINDS = {
  Position: { base: 'Vector', words: 'a Position', about: 'a place in the world, as Position Of gives' },
  Direction: { base: 'Vector', words: 'a Direction', about: 'a way to go, as Facing Direction Of gives' },
  Seconds: { base: 'Number', words: 'Seconds', about: 'a time, as Total Time Elapsed gives' },
  Meters: { base: 'Number', words: 'Meters', about: 'a distance, as Distance Between gives' },
  Degrees: { base: 'Number', words: 'Degrees', about: 'an angle, as Horizontal Facing Angle Of gives' },
  Radians: { base: 'Number', words: 'Radians', about: 'an angle, as Arccosine In Radians gives' },
};

/**
 * Vector for Position and Direction, Number for the units, Vector[] for Position[]; any other type as it is. A
 * project can declare a type of one of these names (an enum Direction): then the name is its own (notKinds).
 */
export function baseType(type, notKinds = null) {
  const match = /^\s*(\w+)\s*((?:\[\s*\]\s*)*)$/.exec(type || '');
  if (!match || !KINDS[match[1]] || notKinds?.has(match[1])) return type;
  return KINDS[match[1]].base + match[2].replace(/\s/g, '');
}

/** The picker's note on what kinds a workshop action or value takes and gives: "Gives a Position. Position takes a
 * Position, Direction a Direction." Null when it has none. */
export function kindNote(element) {
  const takes = (element.params || []).filter(parameter => KINDS[parameter.kind]);
  const parts = [];
  if (KINDS[element.kind]) parts.push(`Gives ${KINDS[element.kind].words}: ${KINDS[element.kind].about}.`);
  if (takes.length) parts.push(takes.map((parameter, i) => `${parameter.name} ${i === 0 ? 'takes ' : ''}${KINDS[parameter.kind].words}`).join(', ') + '.');
  if (!parts.length) return null;
  return `${parts.join(' ')} The compiler warns when a value of another kind is given; a plain Vector or Number goes anywhere.`;
}
