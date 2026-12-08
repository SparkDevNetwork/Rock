// Before a push to chat-platform the fast run (node ci.mjs --fast) runs what a change to the chat
// needs in a minute or two, and the workflow runs every gate on the push. Which gates a change
// selects is decided from the changed paths alone, so these cases need no build and no git: the
// checks and the type check always, the framework's types and the gates' own tests only when what
// they read changed, and jest only for the client specs related to the client files changed.
import assert from 'node:assert/strict';
import { resolve } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

import { fastGates, parseOptions } from './ci.mjs';

const repoRoot = fileURLToPath(new URL('../../', import.meta.url));

const chatSource = 'Rock.JavaScript.Obsidian.Blocks/src/Communication/Chat/ChatShell/components/messageFeed.partial.obs';
const chatSpec = 'Rock.JavaScript.Obsidian.Blocks/tests/Communication/Chat/ChatShell/components/messageFeed.spec.ts';
const chatServer = 'Rock/Communication/Chat/Platform/Sync/ChatSyncHelper.cs';

const fast = (changed, hasFrameworkTypes = true) => fastGates({ changed, hasFrameworkTypes });
const names = (gates) => gates.map((gate) => gate.name);
const argsOf = (gates) => gates.flatMap((gate) => gate.args);

/** Paths as the fast run hands them to jest: absolute, with forward slashes. */
const absolute = (path) => resolve(repoRoot, path).replace(/\\/g, '/');

test('a fast run always takes the four checks and the type check, and builds or tests no C#', () => {
  const gates = fast([chatServer]);
  const text = gates.map((gate) => `${gate.cmd} ${gate.args.join(' ')}`).join('\n');

  for (const script of ['check-references.mjs', 'check-styles.mjs', 'check-parts.mjs', 'check-contract.mjs', 'check-types.mjs']) {
    assert.ok(gates.some((gate) => gate.args.includes(script)), `${script} is not run`);
  }
  assert.doesNotMatch(text, /msbuild|dotnet/, 'the fast run builds or tests C#');
  assert.doesNotMatch(text, /jest/, 'a change with no client file runs client specs');
});

test('every gate a fast run takes says why', () => {
  for (const gate of fast([chatSource, 'Dev Tools/chat-ci/check-styles.mjs'], false)) {
    assert.ok(typeof gate.why === 'string' && gate.why.length > 0, `${gate.name} has no reason`);
  }
});

test("the framework's types are built only when the framework changed or none are built", () => {
  const builds = (gates) => argsOf(gates).includes('build:types');

  assert.equal(builds(fast([chatSource])), false, 'built for a change that does not touch the framework');
  assert.equal(builds(fast(['Rock.JavaScript.Obsidian/Framework/Controls/Internal/chatSyncNowButton.obs'])), true, 'not built for a framework change');
  assert.equal(builds(fast([chatSource], false)), true, 'not built where no declarations are built');
  // The blocks read the view models and the shared types from source, not from the built declarations.
  assert.equal(builds(fast(['Rock.JavaScript.Obsidian/Framework/ViewModels/Blocks/Communication/Chat/ChatConfiguration/chatConfigurationBag.d.ts'])), false);
});

test("the gates' own tests run only when a gate or the workflow changed", () => {
  const testsGates = (gates) => gates.some((gate) => gate.args.includes('--test'));

  assert.equal(testsGates(fast([chatSource])), false);
  assert.equal(testsGates(fast(['Dev Tools/chat-ci/check-styles.mjs'])), true);
  assert.equal(testsGates(fast(['.github/workflows/chat-ci.yml'])), true);
});

test('jest is handed only the client files the change touched, and picks among the chat specs', () => {
  const gates = fast([chatSource, chatSpec, chatServer]);
  const related = gates.filter((gate) => gate.args.includes('--findRelatedTests'));

  // The main run and the run in a zone with daylight saving.
  assert.equal(related.length, 2);
  for (const gate of related) {
    assert.ok(gate.args.includes(absolute(chatSource)), `${gate.name} is not handed the changed source`);
    assert.ok(gate.args.includes(absolute(chatSpec)), `${gate.name} is not handed the changed spec`);
    assert.ok(!gate.args.some((arg) => arg.includes('ChatSyncHelper')), `${gate.name} is handed a C# file`);
    // A change whose related files hold no spec passes with nothing to run.
    assert.ok(gate.args.includes('--passWithNoTests'), `${gate.name} fails when nothing is related`);
  }
  const [main, zone] = related;
  // Related specs outside the chat's folders are upstream Rock's, which the full run never runs either.
  assert.ok(main.args.some((arg) => arg.startsWith('--testMatch=') && arg.includes('tests/Communication/Chat/')), 'the main run is not held to the chat specs');
  assert.ok(main.args.some((arg) => arg.startsWith('--testMatch=') && arg.includes('tests/Administration/sparkConnectedServices')), 'the main run leaves out the chat card');
  assert.ok(zone.args.includes('tests/Communication/Chat/jest.zone.config.js'), 'the zone run does not use its own config');
});

test('a change to the framework or to what every spec runs with runs the whole chat suite', () => {
  // Jest maps only the blocks project, so the specs a framework file reaches cannot be traced from it.
  for (const changed of ['Rock.JavaScript.Obsidian/Framework/Controls/Internal/ChatSyncNow/syncNow.partial.ts', 'Rock.JavaScript.Obsidian.Blocks/tests/setup.ts', 'Rock.JavaScript.Obsidian.Blocks/jest.config.js']) {
    const gates = fast([changed]);
    const jest = gates.filter((gate) => gate.args.includes('jest') || gate.args.some((arg) => /jest\.js$/.test(arg)));

    assert.ok(jest.length === 2, `${changed}: ${names(jest).join(', ')}`);
    assert.ok(jest.every((gate) => !gate.args.includes('--findRelatedTests')), `${changed} runs only related specs`);
    assert.ok(argsOf(jest).includes('tests/Communication/Chat'), `${changed} does not run the chat specs whole`);
  }
});

test('the fast run is measured from the merge-base with origin/chat-platform unless --base names another', () => {
  assert.deepEqual(parseOptions([]), { fast: false, base: 'origin/chat-platform' });
  assert.deepEqual(parseOptions(['--fast']), { fast: true, base: 'origin/chat-platform' });
  assert.deepEqual(parseOptions(['--fast', '--base', 'abc123']), { fast: true, base: 'abc123' });
});

test('an option the run does not know is refused, rather than running every gate', () => {
  assert.throws(() => parseOptions(['--fsat']), /--fsat/);
  assert.throws(() => parseOptions(['--base', 'abc123']), /--fast/);
  assert.throws(() => parseOptions(['--fast', '--base']), /--base/);
});
