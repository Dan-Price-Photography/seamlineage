'use strict';
// The Markdown job summary: text from workflow files and the allow-list must render as itself and never split a table cell.
// The expected strings were checked against GitHub's own renderer (POST /markdown, mode gfm), which renders job summaries.

const { test } = require('node:test');
const assert = require('node:assert/strict');
const { summary, markdownText, markdownCode } = require('../src/report');

test('summary text escapes the backslash first, so a backslash cannot undo the pipe escape', () => {
  assert.equal(markdownText('a|b'), 'a\\|b');
  assert.equal(markdownText('a\\b'), 'a\\\\b');
  assert.equal(markdownText('a\\|b'), 'a\\\\\\|b'); // renders a\|b
  assert.equal(markdownText('a\\'), 'a\\\\');
  assert.equal(markdownText('one\ntwo\r\nthree'), 'one two three');
});

test('summary text escapes the other punctuation Markdown would read as markup', () => {
  assert.equal(markdownText('*x* _y_ `z` <b> &amp; [l](u)'), '\\*x\\* \\_y\\_ \\`z\\` \\<b\\> \\&amp\\; \\[l\\]\\(u\\)');
  assert.equal(markdownText('${{ fromJSON(vars.LINUX_RUNNER) }}'), '\\$\\{\\{ fromJSON\\(vars\\.LINUX\\_RUNNER\\) \\}\\}');
  assert.equal(markdownText('plain words 123'), 'plain words 123');
});

test('summary code is a <code> element carrying the same escapes, which a backtick span would show literally', () => {
  assert.equal(markdownCode('a\\|b'), '<code>a\\\\\\|b</code>');
  assert.equal(markdownCode('a`b'), '<code>a\\`b</code>');
});

// A row's cell boundaries are its pipes with no backslash before them; GitHub reads `\|` as an escaped pipe whatever precedes it.
const cells = (row) => row.split(/(?<!\\)\|/).slice(1, -1).map((c) => c.trim());

test('a violation row keeps five cells whatever its file, job, detail and message hold', () => {
  const nasty = 'a|b\\|c\\\nd`e';
  const md = summary(
    { failing: [{ file: nasty, line: 3, job: nasty, rule: 'write-permission', detail: nasty, message: nasty }], allowed: [], unused: [], errors: [] },
    1,
  );
  const row = md.split('\n').find((l) => l.startsWith('| <code>'));
  const expected = 'a\\|b\\\\\\|c\\\\ d\\`e';
  assert.deepEqual(cells(row), [`<code>${expected}\\:3</code>`, `<code>${expected}</code>`, '`write-permission`', `<code>${expected}</code>`, expected]);
});

test('an allowed row and an unused entry escape the allow-list text too', () => {
  const md = summary(
    {
      failing: [],
      allowed: [{ file: 'w.yml', line: 1, job: 'j', rule: 'write-permission', detail: 'contents', reason: 'needs a|b\\' }],
      unused: [{ index: 0, workflow: 'x|y.yml', job: 'j\\', rule: 'write-permission', match: 'm|' }],
      errors: [{ file: 'e.yml', line: 2, message: 'bad: a|b' }],
    },
    1,
  );
  const row = md.split('\n').find((l) => l.startsWith('| <code>'));
  assert.deepEqual(cells(row), ['<code>w\\.yml\\:1</code>', '<code>j</code>', '`write-permission`', '<code>contents</code>', 'needs a\\|b\\\\']);
  assert.ok(md.includes('- `allow[0]` x\\|y\\.yml / j\\\\ / `write-permission` / <code>m\\|</code>: remove it, or fix its names'), md);
  assert.ok(md.includes('- <code>e\\.yml\\:2</code> bad\\: a\\|b'), md);
});
