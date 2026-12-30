// The chat's program is most of what a first visit downloads, so its built files are minified, and
// a stack line somebody sends is read through the source map beside them. Nothing else of the
// blocks build may change for it: the rest is Rock's.
import assert from 'node:assert/strict';
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { join, resolve, sep } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const blocksPackage = fileURLToPath(new URL('../../Rock.JavaScript.Obsidian.Blocks', import.meta.url));
const chatFolder = resolve(blocksPackage, 'src/Communication/Chat') + sep;
const require = createRequire(join(blocksPackage, 'build/blocks-build.js'));
const { defineBuilders, defineScriptFileBuilder } = require('@sparkdevnetwork/obsidian-build-tools/dist/lib.js');
const { builders } = require('./blocks-build.js');

const inputOf = (spec) => resolve(spec.input ?? spec.configuration.source);
const isMinified = (spec) => Boolean(spec.options?.minify ?? spec.configuration?.minify);

/** Builds one file as the blocks build defines it, into a folder of its own, and answers its text and its map. */
async function build(name) {
  const { spec } = builders.find((builder) => inputOf(builder.spec).endsWith(name));
  const folder = mkdtempSync(join(tmpdir(), 'chat-built-'));
  try {
    const output = join(folder, 'built.js');
    await defineScriptFileBuilder(spec.input, output, { ...spec.options, copy: undefined }).build();
    return {
      code: readFileSync(output, 'utf8'),
      map: existsSync(`${output}.map`) ? JSON.parse(readFileSync(`${output}.map`, 'utf8')) : null,
    };
  }
  finally {
    rmSync(folder, { recursive: true, force: true });
  }
}

test('a chat file is built minified, with its source map beside it', async () => {
  const { code, map } = await build(join('Chat', 'chatView.obs'));
  const lines = code.trimEnd().split('\n');

  assert.match(code, /^System\.register\(\["/, 'the loader and the test page read the imports from the first call');
  assert.equal(lines.length, 2, 'the program is one line and the name of its map');
  assert.equal(lines[1], '//# sourceMappingURL=built.js.map');
  assert.ok(map, 'no source map was written');
  assert.ok(map.sources.some((source) => source.endsWith('chatView.obs')), 'the map does not name the source');
  assert.ok(map.sourcesContent.every((text) => typeof text === 'string'), 'the map does not hold the source');
});

test('the chat is minified whole, and nothing else is', () => {
  const wrong = builders.filter(({ spec }) => isMinified(spec) !== inputOf(spec).startsWith(chatFolder));

  assert.deepEqual(wrong.map(({ spec }) => inputOf(spec)), []);
  assert.ok(builders.some(({ spec }) => inputOf(spec).startsWith(chatFolder)), 'the build holds no chat file');
});

test('the build writes the files the shared command would, each once and to the same places', () => {
  const config = require('../obsidian.config.json');
  const shared = defineBuilders(resolve(blocksPackage, config.source), resolve(blocksPackage, 'dist'), {
    copy: config.destination,
    staticFiles: config.staticFiles,
  });
  const place = ({ spec }) => {
    const copy = spec.options?.copy ?? spec.configuration?.copy;
    return `${inputOf(spec)} to ${resolve(spec.output ?? spec.configuration.destination)} and ${resolve(blocksPackage, copy)}`;
  };

  assert.deepEqual(builders.map(place).sort(), shared.map(place).sort());
});
