// Export the Jam score as offline, typed data for the Quest player.
import { writeFileSync, readFileSync } from 'node:fs';
import { passages } from './lesson-two.mjs';

const literal = JSON.stringify;
const rows = passages.map(p => {
  const changes = p.chart.map(c => 'new Change(' + c.at + 'f, ' + literal(c.name) + ')');
  const events = p.events.map(e => '                new NoteEvent(' + [e.at+'f', e.dur+'f', e.hand === 'L', ...e.notes].join(', ') + ')');
  return '        new Passage(' + literal(p.name) + ',\n            new[] { ' + changes.join(', ') + ' },\n            new[] {\n' + events.join(',\n') + '\n            })';
});
const source = '// Generated from Tools/lesson-two.mjs by Tools/export-lesson-two.mjs.\ninternal static partial class LessonTwoScore\n{\n    internal static readonly Passage[] Passages = {\n' + rows.join(',\n') + '\n    };\n}\n';
const path = new URL('../Assets/Scripts/LessonTwoData.cs', import.meta.url);
if (process.argv.includes('--check')) {
  if (readFileSync(path, 'utf8') !== source) throw Error('Quest Lesson 2 differs from the Jam score');
} else writeFileSync(path, source);
