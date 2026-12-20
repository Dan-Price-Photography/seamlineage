'use strict';
// Every action and reusable workflow in this repo must load in GitHub. An unquoted description with a comma inside a flow
// mapping ("{ description: The diff base, or all., value: … }") is valid YAML, so the guard's parser accepts it, but the comma
// splits off a key GitHub's metadata schema rejects ("Unexpected value 'or all.'"), and every caller fails at load. This test
// reads each input and output the way GitHub does and allows only the keys its schema knows.

const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('fs');
const path = require('path');
const YAML = require('yaml');

const ROOT = path.resolve(__dirname, '..', '..', '..', '..');
const KEYS = {
  actionInputs: ['description', 'required', 'default', 'deprecationMessage'],
  actionOutputs: ['description', 'value'],
  callInputs: ['description', 'required', 'default', 'type'],
  callOutputs: ['description', 'value'],
};

function files(dir, pick) {
  if (!fs.existsSync(dir)) return [];
  return fs.readdirSync(dir, { withFileTypes: true }).flatMap((e) => {
    const full = path.join(dir, e.name);
    if (e.isDirectory()) return e.name === 'node_modules' ? [] : files(full, pick);
    return pick(e.name) ? [full] : [];
  });
}

function problemsOf(file, sections) {
  const problems = [];
  for (const [kind, section] of sections) {
    for (const [name, entry] of Object.entries(section || {})) {
      if (entry === null || typeof entry !== 'object') continue;
      for (const [key, value] of Object.entries(entry)) {
        if (!KEYS[kind].includes(key)) problems.push(`${path.relative(ROOT, file)}: ${name} has unknown key '${key}' (quote a description that holds a comma)`);
        else if (value === null) problems.push(`${path.relative(ROOT, file)}: ${name}.${key} is empty`);
      }
    }
  }
  return problems;
}

test('every action input and output names only keys GitHub knows', () => {
  const actions = files(path.join(ROOT, '.github', 'actions'), (n) => n === 'action.yml' || n === 'action.yaml');
  assert.ok(actions.length > 0, 'no action.yml found: the scan read nothing');
  const problems = actions.flatMap((file) => {
    const doc = YAML.parse(fs.readFileSync(file, 'utf8')) || {};
    return problemsOf(file, [['actionInputs', doc.inputs], ['actionOutputs', doc.outputs]]);
  });
  assert.deepEqual(problems, []);
});

test('every reusable workflow input and output names only keys GitHub knows', () => {
  const workflows = files(path.join(ROOT, '.github', 'workflows'), (n) => /\.ya?ml$/.test(n));
  const problems = workflows.flatMap((file) => {
    const call = (YAML.parse(fs.readFileSync(file, 'utf8')) || {}).on?.workflow_call;
    return call ? problemsOf(file, [['callInputs', call.inputs], ['callOutputs', call.outputs]]) : [];
  });
  assert.deepEqual(problems, []);
});

test('the scan catches an unquoted comma in a flow mapping', () => {
  const doc = YAML.parse("outputs:\n  base: { description: The diff base, or all., value: x }\n");
  assert.deepEqual(problemsOf(path.join(ROOT, 'x.yml'), [['actionOutputs', doc.outputs]]),
    ["x.yml: base has unknown key 'or all.' (quote a description that holds a comma)"]);
});
