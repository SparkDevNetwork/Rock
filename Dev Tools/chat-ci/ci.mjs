// Runs every chat gate locally, in the order .github/workflows/chat-ci.yml runs them, and stops at
// the first failure. Prints one line per gate with its wall time and a total, so the numbers can be
// recorded. The integration tests are not run here: they need a database and run nightly or on a
// label. Their project is compiled, as the workflow compiles it, so a change that breaks it fails
// here before the push.
//
// With --fast it runs what a change to the chat needs before a push to chat-platform: the four
// checks and the type check, then jest for only the chat specs related to the client files changed
// since the merge-base with origin/chat-platform (or the commit --base names), in a minute or two.
// The framework's types are built first only when the framework changed or none are built here,
// and the gates' own tests run only when a gate or the workflow changed. When C# changed it also
// builds the projects the full run builds and runs the chat unit tests, which takes minutes more,
// because nothing else compiles a change before it reaches the shared branch. A deleted file, and
// the name a moved one left, count as changed, so a branch that only deletes C# still builds it;
// jest is handed only the files that are still there. The rest is left to the workflow, which runs
// every gate on the push. Each gate is printed with why it was chosen.
//
// MSBuild is used when it is on the path, because that is what builds this solution in the
// pipeline; otherwise the .NET SDK builds the same project, which is the same compiler with a
// different front door.
//
//   node ci.mjs                       every gate
//   node ci.mjs --fast                the checks, the type check and the related chat specs
//   node ci.mjs --fast --base <ref>   measured from the merge-base with another commit
import { execFileSync, spawnSync } from 'node:child_process';
import { existsSync, realpathSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = fileURLToPath(new URL('.', import.meta.url));
const repoRoot = resolve(here, '../..');

const testProject = 'Rock.Tests/Rock.Tests.csproj';
// The unit test project does not reference the blocks project, so a chat block would
// otherwise never be compiled by this run.
const blocksProject = 'Rock.Blocks/Rock.Blocks.csproj';
// Compiled only; its tests need a database.
const integrationProject = 'Rock.Tests.Integration/Rock.Tests.Integration.csproj';
const chatTests = 'FullyQualifiedName~Communication.Chat.Platform';
// The chat card enables itself through the connected services provider Rock IQ and Knowledge Base
// also use, and their tests are what catches a change to it. None of them are in the chat
// namespace, so they get a run of their own rather than a wider filter that would stop meaning
// "chat".
//
// The full namespace, not a loose substring: "Configuration.ConnectedServices" on its own also
// matches the chat entry tests the run above already counts, and a floor set with those included
// would let real provider tests disappear unnoticed.
const connectedServicesTests = 'FullyQualifiedName~Rock.Tests.Configuration.ConnectedServices';
const clientProject = resolve(repoRoot, 'Rock.JavaScript.Obsidian.Blocks');
const frameworkProject = resolve(repoRoot, 'Rock.JavaScript.Obsidian');
const jestBin = resolve(clientProject, 'node_modules/jest/bin/jest.js');

// How many workers every jest run here starts. Jest's own answer is one per thread, and on a machine
// with many of them that takes all its memory, so specs time out that pass on their own.
const jestWorkers = '--maxWorkers=4';

// The chat specs as globs, the same set the full run names by folder below, so a run that picks
// the specs related to a change keeps to them: a related spec anywhere else is upstream Rock's,
// which neither run reaches.
const chatSpecGlobs = ['**/tests/Communication/Chat/**/?(*.)+(spec|test).ts', '**/tests/Administration/sparkConnectedServices?(*.)+(spec|test).ts', '**/tests/Administration/chatCard?(*.)+(spec|test).ts'];

// What every spec runs with: a change to one of these can fail any spec, and jest traces no spec
// back to it.
const JEST_SETUP = /^Rock\.JavaScript\.Obsidian\.Blocks\/(?:jest\.config\.js|package(?:-lock)?\.json|tsconfig[^/]*\.json|tests\/(?:setup\.ts|environment\.js|tsconfig\.json|shims-vue\.d\.ts|.*jest\.[^/]*config\.js))$/;

function has(command) {
  const probe = spawnSync(command, ['-version'], { stdio: 'ignore', shell: true });
  return probe.status === 0;
}

const referenceGate = {
  name: 'the chat files name nothing a reader here cannot open',
  cmd: process.execPath,
  args: ['check-references.mjs'],
  cwd: here,
};

const styleGate = {
  name: 'the chat components draw only from the token sheet, and hold no more style debt than recorded',
  cmd: process.execPath,
  args: ['check-styles.mjs'],
  cwd: here,
};

const partsGate = {
  name: 'every chat behaviour, type and value set keeps one home, with no more debt than recorded',
  cmd: process.execPath,
  args: ['check-parts.mjs'],
  cwd: here,
};

const contractGate = {
  name: "Rock's wire contract is the platform's bytes, when the platform's file is at hand",
  cmd: process.execPath,
  args: ['check-contract.mjs'],
  cwd: here,
};

const frameworkTypesGate = {
  // The type check reads the framework through its built declarations. The packages themselves
  // are installed once by hand here, where the pipeline installs them on every run.
  name: 'build the framework types',
  cmd: 'npm',
  args: ['run', 'build:types'],
  cwd: frameworkProject,
  shell: true,
};

const gateTestsGate = {
  name: 'the gates keep the shape the pipeline assumes',
  cmd: process.execPath,
  args: ['--test'],
  cwd: here,
};

const typeGate = {
  name: 'the chat client type-checks, templates included, and its bags match their declarations',
  cmd: process.execPath,
  args: ['check-types.mjs'],
  cwd: here,
};

const clientTestsGate = {
  name: 'client tests',
  cmd: 'npx',
  args: ['jest', jestWorkers, 'tests/Communication/Chat', 'tests/Administration/sparkConnectedServices', 'tests/Administration/chatCard'],
  cwd: clientProject,
  shell: true,
};

const zoneTestsGate = {
  name: 'client tests in a time zone with daylight saving',
  cmd: 'npx',
  args: ['jest', jestWorkers, '--config', 'tests/Communication/Chat/jest.zone.config.js'],
  cwd: clientProject,
  shell: true,
};

/**
 * The C# builds, every project the chat's C# lives in, so the full run and a fast run after a change
 * to C# compile the same set.
 *
 * @param {boolean} isMsbuildOnPath whether MSBuild builds them, as in the pipeline, or the .NET SDK
 */
function buildGates(isMsbuildOnPath) {
  return [
    isMsbuildOnPath
      ? {
          name: 'build the unit test project and what it depends on',
          cmd: 'msbuild',
          args: [testProject, '-restore', '/t:Build', '/p:Configuration=Debug', '/m', '/v:minimal', '/nologo'],
          cwd: repoRoot,
          shell: true,
        }
      : {
          name: 'build the unit test project and what it depends on (no msbuild on the path)',
          cmd: 'dotnet',
          args: ['build', testProject, '--configuration', 'Debug', '--verbosity', 'minimal'],
          cwd: repoRoot,
        },
    isMsbuildOnPath
      ? {
          name: 'build the blocks project, which holds the chat blocks',
          cmd: 'msbuild',
          args: [blocksProject, '-restore', '/t:Build', '/p:Configuration=Debug', '/m', '/v:minimal', '/nologo'],
          cwd: repoRoot,
          shell: true,
        }
      : {
          name: 'build the blocks project, which holds the chat blocks (no msbuild on the path)',
          cmd: 'dotnet',
          args: ['build', blocksProject, '--configuration', 'Debug', '--verbosity', 'minimal'],
          cwd: repoRoot,
        },
    isMsbuildOnPath
      ? {
          name: 'build the integration test project, compile only',
          cmd: 'msbuild',
          args: [integrationProject, '-restore', '/t:Build', '/p:Configuration=Debug', '/m', '/v:minimal', '/nologo'],
          cwd: repoRoot,
          shell: true,
        }
      : {
          name: 'build the integration test project, compile only (no msbuild on the path)',
          cmd: 'dotnet',
          args: ['build', integrationProject, '--configuration', 'Debug', '--verbosity', 'minimal'],
          cwd: repoRoot,
        },
  ];
}

const unitTestsGate = {
  name: 'unit tests',
  cmd: 'dotnet',
  args: [
    'test',
    testProject,
    '--no-build',
    '--filter',
    chatTests,
    '--logger',
    'trx;LogFileName=unit.trx',
    '--results-directory',
    'TestResults',
  ],
  cwd: repoRoot,
};

const unitTestsRanGate = {
  // A filter that matches nothing exits zero, so the run is accounted for from its own results.
  name: 'the unit run ran something',
  cmd: process.execPath,
  args: [resolve(here, 'assert-tests-ran.mjs'), 'TestResults/unit.trx', '--minimum', '1'],
  cwd: repoRoot,
};

const connectedServicesTestsGate = {
  name: 'connected services tests, the shared-provider tripwire',
  cmd: 'dotnet',
  args: [
    'test',
    testProject,
    '--no-build',
    '--filter',
    connectedServicesTests,
    '--logger',
    'trx;LogFileName=connected-services.trx',
    '--results-directory',
    'TestResults',
  ],
  cwd: repoRoot,
};

const connectedServicesRanGate = {
  // 78 is what that namespace holds today, measured: 59 provider tests and 19 encoder tests.
  name: 'the tripwire still has its tests',
  cmd: process.execPath,
  args: [resolve(here, 'assert-tests-ran.mjs'), 'TestResults/connected-services.trx', '--minimum', '78'],
  cwd: repoRoot,
};

/**
 * Every gate, in the workflow's order.
 *
 * @param {boolean} [isMsbuildOnPath] asked of the path when not given, which starts a process
 */
export function allGates(isMsbuildOnPath = has('msbuild')) {
  return [
    referenceGate,
    styleGate,
    partsGate,
    contractGate,
    frameworkTypesGate,
    gateTestsGate,
    typeGate,
    ...buildGates(isMsbuildOnPath),
    unitTestsGate,
    unitTestsRanGate,
    connectedServicesTestsGate,
    connectedServicesRanGate,
    clientTestsGate,
    zoneTestsGate,
  ];
}

/** A few paths and how many more, for a reason printed on one line. */
function some(paths) {
  return paths.length > 3 ? `${paths.slice(0, 3).join(', ')} and ${paths.length - 3} more` : paths.join(', ');
}

/** A path from the repository root as jest is handed it: absolute, with forward slashes. */
function forJest(path) {
  return resolve(repoRoot, path).replace(/\\/g, '/');
}

/**
 * The gates a fast run takes for a change, in order, each with why it was chosen: the four checks
 * and the type check always; the framework's types first when the framework changed or none are
 * built; the gates' own tests when a gate or the workflow changed; the C# builds, the chat unit tests
 * and their count when C# changed; jest for the chat specs related to the client files changed, or
 * for every chat spec when the framework or what every spec runs with changed, since jest maps only
 * the blocks project and traces no spec back to those.
 *
 * @param {{ changed: string[], deleted?: string[], hasFrameworkTypes: boolean, isMsbuildOnPath: () => boolean }} input
 *   the paths changed since the base, from the repository root, deleted ones included; those of them
 *   that are gone; whether the framework's declarations are built here; and whether MSBuild is on
 *   the path, asked only when C# changed
 * @returns {{ name: string, cmd: string, args: string[], cwd: string, shell?: boolean, why: string }[]}
 */
export function fastGates({ changed, deleted = [], hasFrameworkTypes, isMsbuildOnPath }) {
  const gates = [referenceGate, styleGate, partsGate, contractGate].map((gate) => ({ ...gate, why: 'always: it reads the chat files and builds nothing' }));

  // The blocks read the view models and the shared types from source, and the rest of the framework
  // through its built declarations.
  const frameworkSources = changed.filter((path) => path.startsWith('Rock.JavaScript.Obsidian/Framework/') && !/^Rock\.JavaScript\.Obsidian\/Framework\/(?:ViewModels|Types)\//.test(path));
  if (!hasFrameworkTypes) {
    gates.push({ ...frameworkTypesGate, why: 'the framework declarations the type check reads are not built in this checkout' });
  }
  else if (frameworkSources.length > 0) {
    gates.push({ ...frameworkTypesGate, why: `the framework changed: ${some(frameworkSources)}` });
  }

  const gateChanges = changed.filter((path) => path.startsWith('Dev Tools/chat-ci/') || path === '.github/workflows/chat-ci.yml');
  if (gateChanges.length > 0) {
    gates.push({ ...gateTestsGate, why: `a gate or the workflow changed: ${some(gateChanges)}` });
  }

  gates.push({ ...typeGate, why: 'always: the chat client type-checks, templates included' });

  // Any C# file or project, not only the chat's folders: the chat's C# reaches into upstream files
  // (save hooks, settings, the connected services provider), and a merge from upstream can break
  // the chat's compile. The connected services tripwire and the full client suites stay with the
  // workflow, which runs every gate on the push.
  const cSharp = changed.filter((path) => /\.(?:cs|csproj)$/i.test(path));
  if (cSharp.length > 0) {
    const why = `C# changed, and nothing else compiles it before it reaches chat-platform: ${some(cSharp)}`;
    gates.push(...[...buildGates(isMsbuildOnPath()), unitTestsGate, unitTestsRanGate].map((gate) => ({ ...gate, why })));
  }

  const untraced = changed.filter((path) => path.startsWith('Rock.JavaScript.Obsidian/') || JEST_SETUP.test(path));
  if (untraced.length > 0) {
    const why = `every chat spec: ${some(untraced)} changed, and jest traces no spec back to it`;
    gates.push({ ...clientTestsGate, why }, { ...zoneTestsGate, why });
    return gates;
  }

  // A file that is gone is left out, since jest traces nothing from it: a chat source still importing
  // it fails the type check above, and a spec still importing it fails the workflow's client run.
  const gone = new Set(deleted);
  const clientFiles = changed.filter((path) => /^Rock\.JavaScript\.Obsidian\.Blocks\/(?:src|tests)\//.test(path) && !gone.has(path));
  if (clientFiles.length > 0) {
    const why = `the chat specs related to the client files changed: ${some(clientFiles)}`;
    // A change whose files no spec imports passes with nothing to run.
    const related = ['--passWithNoTests', jestWorkers, '--findRelatedTests', ...clientFiles.map(forJest)];
    gates.push(
      {
        name: 'the chat specs related to the change',
        cmd: process.execPath,
        args: [jestBin, ...chatSpecGlobs.map((glob) => `--testMatch=${glob}`), ...related],
        cwd: clientProject,
        why,
      },
      {
        name: 'the chat specs related to the change, in a time zone with daylight saving',
        cmd: process.execPath,
        args: [jestBin, '--config', 'tests/Communication/Chat/jest.zone.config.js', ...related],
        cwd: clientProject,
        why,
      },
    );
  }

  return gates;
}

/**
 * The paths a change touched since the base, from the repository root: every one, a deleted file and
 * the name a moved file left included, since whatever still calls a deleted C# file no longer
 * compiles and a file moved out of the framework changes the framework; and those of them that are
 * gone, which no runner can be handed. Git would report a move under its new name alone.
 *
 * @param {string} base the commit the change is measured from
 * @param {string} [cwd] the repository to read: this one, unless a test hands it one of its own
 * @returns {{ changed: string[], deleted: string[] }}
 */
export function changedSince(base, cwd = repoRoot) {
  // Git reads the repository it is started in: a hook run from a worktree exports GIT_DIR, which
  // would win over cwd.
  const env = Object.fromEntries(Object.entries(process.env).filter(([name]) => !name.toUpperCase().startsWith('GIT_')));
  const names = (...filter) => execFileSync('git', ['diff', '--name-only', '-z', '--no-renames', ...filter, base], { cwd, env, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] })
    .split('\0')
    .filter(Boolean);
  return { changed: names(), deleted: names('--diff-filter=D') };
}

/**
 * The run's options: --fast, and --base with the commit a fast run is measured from. Anything else
 * is refused, so a mistyped option never starts every gate.
 *
 * @param {string[]} argv
 * @returns {{ fast: boolean, base: string }}
 */
export function parseOptions(argv) {
  const options = { fast: false, base: 'origin/chat-platform' };
  let isBaseNamed = false;

  for (let i = 0; i < argv.length; i += 1) {
    const arg = argv[i];
    if (arg === '--fast') {
      options.fast = true;
    }
    else if (arg === '--base') {
      const value = argv[i + 1];
      if (!value || value.startsWith('--')) {
        throw new Error('--base needs the commit to measure from');
      }
      options.base = value;
      isBaseNamed = true;
      i += 1;
    }
    else {
      throw new Error(`unknown option ${arg}; the options are --fast and --base <commit>`);
    }
  }

  if (isBaseNamed && !options.fast) {
    throw new Error('--base measures a fast run; add --fast');
  }

  return options;
}

/**
 * Runs the gates in order and stops at the first failure, printing each with its wall time.
 *
 * @param {{ name: string, cmd: string, args: string[], cwd: string, shell?: boolean }[]} gates
 * @returns {number} the exit status: 0 when every gate passed, else the failing gate's
 */
function runGates(gates) {
  let total = 0;

  for (const gate of gates) {
    const started = Date.now();
    // Only the commands that are shell scripts on Windows go through a shell: node's own path holds
    // a space, and a shell splits it.
    const result = spawnSync(gate.cmd, gate.args, { cwd: gate.cwd, stdio: 'inherit', shell: gate.shell === true });
    const seconds = ((Date.now() - started) / 1000).toFixed(1);
    total += Number(seconds);

    const status = result.status ?? 1;
    console.log(`${status === 0 ? 'ok  ' : 'FAIL'}  ${seconds}s  ${gate.name}`);

    if (status !== 0) {
      console.error(`\nstopped at: ${gate.name}`);
      return status;
    }
  }

  console.log(`\n${gates.length} chat gates passed in ${total.toFixed(1)}s`);
  return 0;
}

/**
 * Every gate, or with --fast the gates the change since the base needs, printed with why.
 *
 * @param {string[]} argv
 * @returns {number} the exit status
 */
function main(argv) {
  let options;
  try {
    options = parseOptions(argv);
  }
  catch (error) {
    console.error(`ci: ${error.message}`);
    return 2;
  }

  if (!options.fast) {
    return runGates(allGates());
  }

  const git = (...args) => execFileSync('git', args, { cwd: repoRoot, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
  let base;
  try {
    base = git('merge-base', 'HEAD', options.base).trim();
  }
  catch {
    console.error(`ci: no merge-base of HEAD and ${options.base}; fetch it, or name another commit with --base`);
    return 2;
  }

  const { changed, deleted } = changedSince(base);
  const gates = fastGates({ changed, deleted, hasFrameworkTypes: existsSync(resolve(frameworkProject, 'dist/Framework')), isMsbuildOnPath: () => has('msbuild') });

  console.log(`fast run: ${changed.length} files changed since ${base.slice(0, 10)}, the merge-base with ${options.base}; the workflow runs every gate on the push`);
  for (const gate of gates) {
    console.log(`  ${gate.name}\n      why: ${gate.why}`);
  }
  console.log('');

  return runGates(gates);
}

/**
 * Whether node was started on this file rather than a test importing it. Node runs a module from its
 * real path, so both sides are compared as real paths: started through a junction or a symbolic
 * link, the runner still runs its gates instead of exiting 0 with nothing run.
 */
function isStartedHere() {
  try {
    return realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url));
  }
  catch {
    // No such file: node was started on something else, such as a test runner.
    return false;
  }
}

if (isStartedHere()) {
  process.exit(main(process.argv.slice(2)));
}
