'use strict';
// The runway-ship templates (.github/actions/runway-ship/templates/) are what an app repo copies, and its required workflow-guard
// check runs over them. Run the guard over every template as a private repository would, with the one allow-list entry the templates
// ship (runway-publish.workflow-guard.json): nothing may fail, the run must have no errors, and the entry must allow something, so
// neither a template nor the entry can drift (README "Templates" in runway-ship).

const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('fs');
const path = require('path');
const { runGuard } = require('../src/guard');

const TEMPLATES = path.join(__dirname, '..', '..', 'runway-ship', 'templates');
const CONFIG = path.join(TEMPLATES, 'runway-publish.workflow-guard.json');

function templates() {
  return fs
    .readdirSync(TEMPLATES)
    .filter((f) => f.endsWith('.yml'))
    .sort()
    .map((file) => ({ file, text: fs.readFileSync(path.join(TEMPLATES, file), 'utf8') }));
}

const brief = (vs) => vs.map((v) => `${v.file} ${v.job} ${v.rule} ${v.detail}`);

test('the runway-ship templates include the deploy, publish and app-deploy templates', () => {
  assert.deepEqual(
    templates().map((t) => t.file),
    ['runway-app-deploy.yml', 'runway-deploy.yml', 'runway-publish.yml'],
  );
});

test('every runway-ship template passes workflow-guard (private) with the shipped allow entry, which is used', () => {
  const config = JSON.parse(fs.readFileSync(CONFIG, 'utf8'));
  const result = runGuard({ files: templates(), config, visibility: 'private' });
  assert.deepEqual(result.errors, []);
  assert.deepEqual(brief(result.failing), []);
  assert.deepEqual(result.unused.map((e) => `${e.workflow} ${e.job} ${e.rule}`), []);
  assert.deepEqual(brief(result.allowed), [
    'runway-publish.yml ship untrusted-checkout ${{ github.event.workflow_run.head_sha }}',
  ]);
});

test('without the allow entry, only the publish ship checkout fails (untrusted-checkout)', () => {
  const result = runGuard({ files: templates(), config: undefined, visibility: 'private' });
  assert.deepEqual(result.errors, []);
  assert.deepEqual(brief(result.failing), [
    'runway-publish.yml ship untrusted-checkout ${{ github.event.workflow_run.head_sha }}',
  ]);
});

test('the deploy and publish templates pass workflow-guard as a public repository would, with the allow entry', () => {
  const config = JSON.parse(fs.readFileSync(CONFIG, 'utf8'));
  const files = templates().filter((t) => t.file !== 'runway-app-deploy.yml');
  const result = runGuard({ files, config, visibility: 'public' });
  assert.deepEqual(result.errors, []);
  assert.deepEqual(brief(result.failing), []);
  assert.deepEqual(result.unused, []);
});
