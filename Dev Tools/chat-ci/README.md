# chat-ci

The gates for the chat platform code on this branch. `.github/workflows/chat-ci.yml` runs them on a
pull request; `ci.mjs` runs the same ones locally, in the same order, and stops at the first
failure.

```
npm ci
node ci.mjs                  every gate, with a wall time per gate
node ci.mjs --fast           before a push: the checks, the type check, the related chat specs, and the C# builds and unit tests when C# changed
npm run check:references     just the reference gate
npm run check:styles         just the style gate
npm run check:parts          just the parts gate
npm run check:types          just the type gate
npm test                     the gates' own tests
```

`check-references.mjs` refuses a chat file that cites planning material kept outside this
repository: a decision or work-item number, a planning file name, a section sign. A reader here
cannot open any of those, so the reason belongs in the comment itself. It reads a named list of
chat paths rather than everything tracked, because this is a branch of Rock and almost none of the
tree is subject to that rule. Three folders are shared with the chat that already shipped in Rock;
they are deliberately absent from the list, and a chat file landing in one of them is named there
individually.

`check-styles.mjs` refuses a chat component that holds a color, a duration or a curve of its own:
a hex, `rgb()`, `rgba()`, `hsl()`, `hsla()` or named color, a number of `ms` or `s`, or `cubic-bezier()`,
in a style block, an inline style or a style written from script. The chat draws all of those from
its token sheet, `RockWeb/Styles/Blocks/Communication/Chat/chat.css`, so dark mode and a church's color reach every screen; that
sheet and `brand.partial.ts`, which computes the church color's tokens, are the two files exempt.
It also refuses a rule outside the icon component, the token sheet included, that sets an icon's
width, height or stroke width: such a rule weighs the same as the icon's own and wins or loses by the
order the built styles load in, so a caller sets `--chat-ic-size` or `--chat-ic-stroke` on what holds the icon instead.
Its rules S1 to S12 hold styles to their three homes: the token sheet, a part's own file, a
screen's layout.

`check-parts.mjs` holds every behaviour (P1 to P15), type (T1) and set of allowed values (T2) to
one home. Each rule's reason sits once, in its script's rule list, and a failure prints it.

Both are ratchets on `known-debt.json` (see `known-debt.mjs`): a file may keep its recorded count
and no more, the change that removes a finding lowers the count (`--record` rewrites a script's
counts), and the file may only fall against the commit a run builds on. Each run prints its table,
and the workflow writes it to the step summary.

Commits reach `chat-platform` by a direct push and a newer push cancels a running workflow, so a
push is checked locally first. `node ci.mjs --fast` runs the four checks and the type check, then
jest for only the chat specs related to the client files changed since the merge-base with
`origin/chat-platform` (`--base <commit>` names another), in a minute or two. It builds the
framework's types only when the framework changed or none are built, runs the gates' own tests only
when a gate or the workflow changed, and runs every chat spec when the framework or what every spec
runs with changed, since jest traces no spec back to those. When a C# file or project changed it
also runs the full run's three builds, the chat unit tests and the check that they ran, which takes
minutes more, because nothing else compiles a change before it reaches `chat-platform`. A deleted
file, and the name a moved one left, count as changed, so a branch that only deletes a C# file still
builds; jest is handed only the files that are still there. Each gate is printed with why it was
chosen. The connected services tripwire and the full client suites are left
to the workflow, which runs every gate on the push. On
`chat-platform` the ratchets compare the debt file with the remote's tip and require every count to
be exact; a push to it from another branch is held the same way with `CHAT_DEBT_LANDING=1` and
`CHAT_DEBT_BASE` set to the tip it replaces.

`check-types.mjs` runs the blocks package's own `vue-tsc` over Rock's Communication project,
templates included, and fails on an error in a chat file; an error in any other file there is
upstream Rock's, so it is printed as a note and does not fail. Each run proves it checked: it
writes two probe files with one known error each, a script and a template, into
`Rock.JavaScript.Obsidian.Blocks/dist/.chat-type-probe/` with a config that extends the project's,
and passes only if both errors are reported and every chat file is in the program; anything that
stops tsc checking (a syntax error anywhere, an option it no longer accepts, a crash) fails it,
printing what the checker said. It passes `--noCheck false`, so no config can turn checking off. A
declaration error in a chat file (TS4xxx) is not reported: tsc computes those only when no other
error exists. It reads the framework through its built declarations, so `npm run build:types` in
`Rock.JavaScript.Obsidian` runs first. Its second half holds each chat view model bag in C# to its TypeScript declaration by member name, both ways,
counting inherited members and Rock's camelCase as the declaration generator does: a member that
exists only in C# is read by nothing typed, so the type check alone cannot see it.

`built-files.test.mjs`, one of the gates' own tests, holds the blocks build to what the chat asks of it: it builds a chat file and fails unless it is minified with its source map beside it, and fails when any other block is minified or the build writes other files than Rock's shared command would. The folders minified are the `minify` list in `Rock.JavaScript.Obsidian.Blocks/obsidian.config.json`. Build with `npm run build` there: `npx obsidian-build` does not know that list and writes the chat unminified.

`check-contract.mjs` fails when Rock's vendored wire contract differs by a byte from the platform's, read from `CHAT_PLATFORM_CONTRACT` or else a platform checkout beside this repository; with neither, it says it skipped and passes.

`ci.mjs` builds the unit test project and what it depends on, rather than the solution: the point is
to prove the chat code compiles and its own tests run. It uses MSBuild when it is on the path and
the .NET SDK otherwise.

`assert-tests-ran.mjs` reads a test run's own results file and refuses a run that executed fewer
tests than asked for. It exists because `dotnet test --filter` prints "No test matches the given
testcase filter" and exits zero, so a renamed namespace or a moved folder would otherwise leave a
pipeline green having run nothing. Neither `TreatNoTestsAsError` nor `VSTestTreatNoTestsAsError`
changes that exit code here, and one of this folder's own tests measures it rather than trusting
it.

The integration suite is not part of either run. It needs a database and takes minutes, so it waits
for the `run-integration` label on a pull request.
