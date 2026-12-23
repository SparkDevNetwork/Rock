// Comments explain in place. This gate fails when a chat file refers to planning material that
// lives outside this repository: decision, guardrail or open-item numbers (D-12, G-03, BP-07,
// SY-17), work-item, fix-pass, findings and design pick ids (P0-S1, M0-S4, FP-W1, J-08, E1-A),
// the planning file names, section signs, or the lane names the plan gave the two syncs. A reader
// of this repository has none of those to open, so the reason belongs in the comment itself.
//
// It scans the chat paths rather than every tracked file, because this is a branch of Rock and
// almost nothing in it is ours to hold to this rule. The gate skips itself and its test, which
// hold the patterns as data, and skips binaries and the lockfile.
//
//   node check-references.mjs             checks every chat file this branch tracks
//   node check-references.mjs --path <f>  checks one file, which is how the test proves it bites
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const repoRoot = fileURLToPath(new URL('../../', import.meta.url));

// Where the chat platform's own code lives. A path listed here that holds nothing yet costs
// nothing; a path missing from here is a file the gate never reads.
//
// Three folders are shared with the chat that already shipped in Rock, which this work neither
// touches nor references: Rock.Blocks/Communication/Chat, Rock.ViewModels/Blocks/Communication/Chat
// and Rock.JavaScript.Obsidian.Blocks/src/Communication/Chat all hold files that are not ours. They
// are deliberately absent below. When a file of ours lands in one of them it is named here by its
// own path, so the rule never fires on somebody else's prose.
export const CHAT_PATHS = [
  'Rock/Communication/Chat/Platform/',
  // Shared with upstream, and named here because this work wrote a chat comment into it.
  'Rock/Rock.csproj',
  'Rock/Plugin/HotFixes/323_AddChatPeopleGroup.cs',
  'Rock/SystemKey/SystemSetting.cs',
  // Named one by one because the three folders they sit in are shared with the chat that
  // already shipped, and those files are not ours to read.
  'Rock.Blocks/Communication/Chat/ChatConfiguration.cs',
  'Rock.ViewModels/Blocks/Communication/Chat/ChatConfiguration/',
  'Rock.JavaScript.Obsidian.Blocks/src/Communication/Chat/chatConfiguration.obs',
  'Rock.JavaScript.Obsidian.Blocks/src/Communication/Chat/ChatConfiguration/',
  'Rock.JavaScript.Obsidian/Framework/ViewModels/Blocks/Communication/Chat/ChatConfiguration/',
  'Rock/Jobs/ChatPlatform',
  // The mobile app's chat routes, beside the chat controller that already shipped.
  'Rock.Rest/v2/ChatController.Mobile.cs',
  'Rock.ViewModels/Rest/Chat/',
  // Sync Now, which both chat blocks share. The button and its behaviour sit with the framework's
  // internal controls because the two blocks are in separate TypeScript projects.
  'Rock.ViewModels/Blocks/Communication/Chat/ChatSyncNow/',
  'Rock.JavaScript.Obsidian/Framework/ViewModels/Blocks/Communication/Chat/ChatSyncNow/',
  'Rock.JavaScript.Obsidian/Framework/Controls/Internal/chatSyncNowButton.obs',
  'Rock.JavaScript.Obsidian/Framework/Controls/Internal/ChatSyncNow/',
  // Group Type Detail is upstream's block; these are the files this work wrote chat comments into.
  'Rock.Blocks/Group/GroupTypeDetail.cs',
  'Rock.ViewModels/Blocks/Group/GroupTypeDetail/GroupTypeDetailOptionsBag.cs',
  'Rock.JavaScript.Obsidian/Framework/ViewModels/Blocks/Group/GroupTypeDetail/groupTypeDetailOptionsBag.d.ts',
  'Rock.JavaScript.Obsidian.Blocks/src/Group/GroupTypeDetail/viewPanel.partial.obs',
  'Rock.JavaScript.Obsidian.Blocks/src/Group/GroupTypeDetail/editPanel.partial.obs',
  // Enabling chat goes through the connected services provider Rock already had, so these are
  // upstream files this work wrote chat comments into, plus the chat card beside Rock IQ's.
  'Rock/Configuration/IInitializationSettings.cs',
  'Rock/Configuration/InitializationSettings.cs',
  'Rock/Configuration/WebFormsInitializationSettings.cs',
  'Rock/Configuration/ConnectedServices/ConnectedServicesProvider.cs',
  'Rock.Blocks/Administration/SparkConnectedServices.cs',
  'Rock.ViewModels/Blocks/Administration/SparkConnectedServices/ChatConfigurationBag.cs',
  'Rock.ViewModels/Blocks/Administration/SparkConnectedServices/InitializationBag.cs',
  'Rock.JavaScript.Obsidian/Framework/ViewModels/Blocks/Administration/SparkConnectedServices/chatConfigurationBag.d.ts',
  'Rock.JavaScript.Obsidian/Framework/ViewModels/Blocks/Administration/SparkConnectedServices/chatSetupBag.d.ts',
  'Rock.JavaScript.Obsidian/Framework/ViewModels/Blocks/Administration/SparkConnectedServices/chatSetupOptionsBag.d.ts',
  'Rock.JavaScript.Obsidian/Framework/ViewModels/Blocks/Administration/SparkConnectedServices/chatSetupPreviewBag.d.ts',
  'Rock.JavaScript.Obsidian/Framework/ViewModels/Blocks/Administration/SparkConnectedServices/initializationBag.d.ts',
  'Rock.JavaScript.Obsidian.Blocks/src/Administration/sparkConnectedServices.obs',
  'Rock.JavaScript.Obsidian.Blocks/src/Administration/SparkConnectedServices/chat.partial.obs',
  'Rock.JavaScript.Obsidian.Blocks/src/Administration/SparkConnectedServices/chatSetup.partial.obs',
  'Rock.JavaScript.Obsidian.Blocks/src/Administration/SparkConnectedServices/chatViewModel.partial.ts',
  'Rock.JavaScript.Obsidian.Blocks/tests/Administration/',
  // The Chat Bots page, a block of its own built from the chat shell's parts.
  'Rock.JavaScript.Obsidian.Blocks/src/Communication/Chat/chatBots.obs',
  'Rock.JavaScript.Obsidian.Blocks/src/Communication/Chat/ChatBots/',
  // The chat shell, which holds the chat client's own source.
  'Rock.JavaScript.Obsidian.Blocks/src/Communication/Chat/ChatShell/',
  'Rock.JavaScript.Obsidian.Blocks/tests/Communication/Chat/',
  'Rock.Tests/Communication/Chat/',
  'Rock.Tests.Integration/Communication/Chat/',
  'Dev Tools/chat-ci/',
  '.github/workflows/chat-ci.yml',
];

const SKIP = new Set([
  'Dev Tools/chat-ci/check-references.mjs',
  'Dev Tools/chat-ci/check-references.test.mjs',
  'Dev Tools/chat-ci/package-lock.json',
]);

const BINARY = /\.(png|jpe?g|gif|ico|woff2?|ttf|otf|pdf|zip|wasm|dll|exe)$/i;

export const PATTERNS = [
  // Decision numbers pass three digits, so the count is open ended.
  { name: 'decision, guardrail or open-item number', re: /\b(?:D|BP|G|SY|OQ)-\d+\b/ },
  // Phase work items (P0-S1) and mobile work items (M0-S4) share one shape.
  { name: 'work-item id', re: /\b[PM]\d{1,2}-S\d{1,2}\b/ },
  // A fix pass is named by its milestone (FP-W1). Three-letter families are not matched
  // generally, because that shape also spells UTF-16 and ISO-8859-1.
  { name: 'fix-pass id', re: /\bFP-W\d{1,2}\b/ },
  // The findings list and the design picks name a row or a variant the same way (J-08, A-22,
  // E1-A). Specs carried them in comments, so a cell's reason was a code only the ledger could
  // read. One or two capitals and two digits, or a capital, a digit and a pick letter; the
  // numbered families above are matched by their own pattern and left out here.
  { name: 'finding or design pick id', re: /\b(?!(?:D|BP|G|SY|OQ)-)[A-Z]{1,2}-\d{2}\b|\b[A-Z]\d-[A-Z]\b/ },
  {
    name: 'planning file name',
    re: /\b(?:STRUCTURE|PHASES|DECISIONS|OPEN|GUARDRAILS|EVIDENCE|PROVENANCE)\.md\b/,
  },
  { name: 'planning folder', re: /\bdocs\/(?:planes|slices|archive|context|product|evidence|schema)\b/ },
  { name: 'section sign', re: /§/ },
  // The two syncs were planned as lanes. The code calls them the immediate sync and the full sync,
  // so the planning names never reach a reader here: spaced in prose, joined in an identifier.
  { name: 'planning name for a sync', re: /\blane[ _-]?[ab]\b/i },
  { name: 'planning name for a sync', re: /\b[Ll]ane[AB](?![a-z])/ },
];

/**
 * Finds every reference in one file's text.
 *
 * @param {string} relPath the path to name in the report
 * @param {string} text the file's contents
 * @returns {string[]} one line per hit, with the line number and what matched
 */
export function scan(relPath, text) {
  const hits = [];

  text.split(/\r?\n/).forEach((line, index) => {
    for (const { name, re } of PATTERNS) {
      const match = re.exec(line);
      if (match) hits.push(`${relPath}:${index + 1}: ${name} "${match[0]}"`);
    }
  });

  return hits;
}

/**
 * The chat files this branch tracks.
 *
 * @returns {string[]} repository-relative paths
 */
export function chatFiles() {
  const out = execFileSync('git', ['ls-files', '-z', '--', ...CHAT_PATHS], {
    cwd: repoRoot,
    encoding: 'utf8',
  });

  return out
    .split('\0')
    .filter(Boolean)
    .filter((file) => !SKIP.has(file) && !BINARY.test(file));
}

const args = process.argv.slice(2);
const invokedDirectly = process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url);

if (invokedDirectly) {
  const pathFlag = args.indexOf('--path');
  const files = pathFlag >= 0 && args[pathFlag + 1] ? [args[pathFlag + 1]] : chatFiles();

  const hits = [];
  for (const file of files) {
    const absolute = resolve(repoRoot, file);
    let text;
    try {
      text = readFileSync(absolute, 'utf8');
    } catch {
      continue;
    }
    hits.push(...scan(file, text));
  }

  if (hits.length > 0) {
    console.error('references to documents outside this repository:');
    for (const hit of hits) console.error(`  ${hit}`);
    console.error('\nState the reason in the comment itself. A reader here cannot open any of these.');
    process.exit(1);
  }

  console.log(`no references to documents outside this repository: ${files.length} chat files checked`);
}
