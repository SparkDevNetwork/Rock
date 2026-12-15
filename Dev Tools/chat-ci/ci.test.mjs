// Before a push to chat-platform the fast run (node ci.mjs --fast) runs what a change to the chat
// needs in a minute or two, and the workflow runs every gate on the push. Which gates a change
// selects is decided from the changed paths alone, so these cases need no build, and only the few
// that read a change from git make a throwaway repository of their own: the checks and the type
// check always, the framework's types and the gates' own tests only when what they read changed,
// the C# builds and the chat unit tests only when C# changed, and jest only for the client specs
// related to the client files changed.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmdirSync, rmSync, symlinkSync, unlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

import { allGates, changedSince, fastGates, parseOptions } from './ci.mjs';

const repoRoot = fileURLToPath(new URL('../../', import.meta.url));
const here = resolve(fileURLToPath(new URL('.', import.meta.url)));

const chatSource = 'Rock.JavaScript.Obsidian.Blocks/src/Communication/Chat/ChatShell/components/messageFeed.partial.obs';
const chatSpec = 'Rock.JavaScript.Obsidian.Blocks/tests/Communication/Chat/ChatShell/components/messageFeed.spec.ts';
const chatServer = 'Rock/Communication/Chat/Platform/Sync/ChatSyncHelper.cs';
const chatNotes = 'Rock/Communication/Chat/Platform/CLAUDE.md';

const fast = (changed, hasFrameworkTypes = true) => fastGates({ changed, hasFrameworkTypes, isMsbuildOnPath: () => false });
const names = (gates) => gates.map((gate) => gate.name);
const argsOf = (gates) => gates.flatMap((gate) => gate.args);
/** A gate as the run starts it, without the reason a fast run gives it. */
const command = ({ why, ...gate }) => gate;
const isCSharp = (gate) => ['msbuild', 'dotnet'].includes(gate.cmd) || gate.args.some((arg) => arg.endsWith('assert-tests-ran.mjs'));

/** Paths as the fast run hands them to jest: absolute, with forward slashes. */
const absolute = (path) => resolve(repoRoot, path).replace(/\\/g, '/');

/**
 * What the fast run reads as changed in a throwaway repository: the files committed as the base,
 * then the change a branch makes to its working tree.
 *
 * @param {Record<string, string>} files the base's paths and contents
 * @param {(git: (...args: string[]) => string, repo: string) => void} change
 */
function changedInRepository(files, change) {
  const repo = mkdtempSync(join(tmpdir(), 'chat-ci-changed-'));
  // A throwaway repository's own author, so the fixture never depends on the machine's git setup,
  // and none of the GIT_ variables a hook exports: inside the push hook, GIT_DIR names the pushing
  // worktree's repository, and the fixture's commits would land there.
  const outside = Object.fromEntries(Object.entries(process.env).filter(([name]) => !name.toUpperCase().startsWith('GIT_')));
  const env = { ...outside, GIT_AUTHOR_NAME: 'fixture', GIT_AUTHOR_EMAIL: 'fixture@example.invalid', GIT_COMMITTER_NAME: 'fixture', GIT_COMMITTER_EMAIL: 'fixture@example.invalid' };
  const git = (...args) => {
    const run = spawnSync('git', args, { cwd: repo, encoding: 'utf8', env });
    assert.equal(run.status, 0, `git ${args.join(' ')}: ${run.stderr}`);
    return run.stdout.trim();
  };

  try {
    git('init', '-q');
    for (const [path, text] of Object.entries(files)) {
      mkdirSync(join(repo, dirname(path)), { recursive: true });
      writeFileSync(join(repo, path), text);
    }
    git('add', '.');
    git('-c', 'commit.gpgsign=false', 'commit', '-q', '-m', 'base');
    const base = git('rev-parse', 'HEAD');
    change(git, repo);
    return changedSince(base, repo);
  }
  finally {
    rmSync(repo, { recursive: true, force: true });
  }
}

test('a fast run always takes the four checks and the type check, and builds or tests no C# when no C# changed', () => {
  const gates = fast([chatNotes]);
  const text = gates.map((gate) => `${gate.cmd} ${gate.args.join(' ')}`).join('\n');

  for (const script of ['check-references.mjs', 'check-styles.mjs', 'check-parts.mjs', 'check-contract.mjs', 'check-types.mjs']) {
    assert.ok(gates.some((gate) => gate.args.includes(script)), `${script} is not run`);
  }
  assert.doesNotMatch(text, /msbuild|dotnet/, 'the fast run builds or tests C#');
  assert.doesNotMatch(text, /jest/, 'a change with no client file runs client specs');
});

test('a change to C# builds the three projects and runs the chat unit tests and their count, the same gates the full run takes', () => {
  // Nothing else compiles the change before it reaches chat-platform, where every lane rebases on it.
  for (const changed of [chatServer, 'Rock/Rock.csproj', 'Rock.Tests/Communication/Chat/Platform/Sync/ChatSyncHelperTests.cs']) {
    for (const isMsbuildOnPath of [true, false]) {
      const gates = fastGates({ changed: [chatSource, changed], hasFrameworkTypes: true, isMsbuildOnPath: () => isMsbuildOnPath });
      const full = allGates(isMsbuildOnPath).filter(isCSharp);
      // The three builds (the unit test, blocks and integration test projects), the chat unit tests
      // and the check that they ran; the connected services tripwire after them is left to the
      // workflow.
      const expected = full.slice(0, 5);

      assert.deepEqual(gates.filter(isCSharp).map(command), expected, `${changed}, msbuild ${isMsbuildOnPath}`);
      assert.ok(argsOf(expected).includes('FullyQualifiedName~Communication.Chat.Platform'), 'the chat unit tests are not among them');
      assert.ok(!argsOf(gates).includes('FullyQualifiedName~Rock.Tests.Configuration.ConnectedServices'), 'the tripwire runs in a fast run');
      for (const gate of gates.filter(isCSharp)) {
        assert.match(gate.why, /C# changed/, `${gate.name} does not say why`);
      }

      // In the workflow's order: after the type check, before jest.
      const at = (predicate) => gates.findIndex(predicate);
      assert.ok(at((gate) => gate.args.includes('check-types.mjs')) < at(isCSharp), 'C# is built before the type check');
      assert.ok(gates.findLastIndex(isCSharp) < at((gate) => gate.args.includes('--findRelatedTests')), 'C# is built after jest');
    }
  }
});

test('a branch that only deletes a C# file still builds the three projects and runs the chat unit tests', () => {
  // Whatever still calls a deleted file no longer compiles, so deleting C# changes C# as much as an
  // edit does.
  const touched = changedInRepository({ [chatServer]: 'namespace Rock.Communication.Chat.Platform.Sync;\n' }, (git) => git('rm', '-q', chatServer));
  assert.deepEqual(touched.changed, [chatServer], 'the deleted file is not among the changed paths');

  const gates = fastGates({ ...touched, hasFrameworkTypes: true, isMsbuildOnPath: () => false });
  assert.deepEqual(gates.filter(isCSharp).map(command), allGates(false).filter(isCSharp).slice(0, 5));
});

test('a file moved out of the framework still counts as a change to the framework, by the name it left', () => {
  // Git reports a move under its new name alone unless told otherwise, and the old one is where the
  // framework lost it.
  const framework = 'Rock.JavaScript.Obsidian/Framework/Utility/chatTime.ts';
  const moved = 'Rock.JavaScript.Obsidian.Blocks/src/Communication/Chat/chatTime.ts';
  const touched = changedInRepository({ [framework]: 'export const zone = "UTC";\n' }, (git, repo) => {
    mkdirSync(join(repo, dirname(moved)), { recursive: true });
    git('mv', framework, moved);
  });
  assert.ok(touched.changed.includes(framework), `the name the file left is not among the changed paths: ${touched.changed.join(', ')}`);

  const gates = fastGates({ ...touched, hasFrameworkTypes: true, isMsbuildOnPath: () => false });
  assert.ok(argsOf(gates).includes('build:types'), 'the framework types are not rebuilt');
  assert.ok(argsOf(gates).includes('tests/Communication/Chat'), 'the chat specs do not run whole');
});

test('the changed paths come from the repository handed, even inside a hook that names its own in GIT_DIR', () => {
  // A push from a worktree runs the hook with GIT_DIR set, and git reads that repository over the
  // one it is started in, so the fast run's own tests would fail inside the hook.
  const saved = process.env.GIT_DIR;
  process.env.GIT_DIR = join(tmpdir(), 'chat-ci-no-such-repository');
  try {
    const touched = changedInRepository({ [chatServer]: 'namespace Rock.Communication.Chat.Platform.Sync;\n' }, (git) => git('rm', '-q', chatServer));
    assert.deepEqual(touched.changed, [chatServer]);
  }
  finally {
    if (saved === undefined) {
      delete process.env.GIT_DIR;
    }
    else {
      process.env.GIT_DIR = saved;
    }
  }
});

test('jest is never handed a file the change deleted, since nothing can be traced from a file that is gone', () => {
  const related = (gates) => gates.filter((gate) => gate.args.includes('--findRelatedTests'));
  const gates = related(fastGates({ changed: [chatSource, chatSpec], deleted: [chatSpec], hasFrameworkTypes: true, isMsbuildOnPath: () => false }));

  assert.equal(gates.length, 2);
  for (const gate of gates) {
    assert.ok(gate.args.includes(absolute(chatSource)), `${gate.name} is not handed the changed source`);
    assert.ok(!gate.args.includes(absolute(chatSpec)), `${gate.name} is handed the deleted spec`);
  }
  assert.equal(related(fastGates({ changed: [chatSpec], deleted: [chatSpec], hasFrameworkTypes: true, isMsbuildOnPath: () => false })).length, 0);
});

test('a change without C# never asks whether MSBuild is on the path, which starts a process', () => {
  const gates = fastGates({
    changed: [chatSource, chatNotes],
    hasFrameworkTypes: true,
    isMsbuildOnPath: () => {
      throw new Error('asked whether MSBuild is on the path');
    },
  });

  assert.equal(gates.filter(isCSharp).length, 0);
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

test('every jest run keeps to the same few workers, the whole suite as the related specs', () => {
  // Left to itself jest starts one worker per thread. Nineteen of them took a 32 GB machine's memory,
  // and a spec that passes in 80 s timed out.
  const runsJest = (gate) => gate.args.includes('jest') || gate.args.some((arg) => /jest\.js$/.test(arg));
  const jest = [...allGates(true), ...fast([chatSource])].filter(runsJest);

  assert.equal(jest.length, 4, names(jest).join(', '));
  for (const gate of jest) {
    assert.ok(gate.args.includes('--maxWorkers=4'), `${gate.name} starts a worker for every thread`);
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

test('started through a junction or a symbolic link, the runner still runs, rather than exiting 0 with nothing run', () => {
  // Node runs a module from its real path, so a check comparing the path the runner was started on
  // with the module's own sees two paths for one file. The unknown option shows that it ran.
  const dir = mkdtempSync(join(tmpdir(), 'chat-ci-link-'));
  const link = join(dir, 'chat-ci');
  symlinkSync(here, link, 'junction');
  try {
    const run = spawnSync(process.execPath, [join(link, 'ci.mjs'), '--fsat'], { encoding: 'utf8' });

    assert.equal(run.status, 2, `exit ${run.status}, printed: ${run.stdout}${run.stderr}`);
    assert.match(run.stderr, /--fsat/);
  }
  finally {
    // The link alone is removed, never recursively, which could follow it into this folder.
    try {
      unlinkSync(link);
    }
    catch {
      rmdirSync(link);
    }
    rmdirSync(dir);
  }
});
