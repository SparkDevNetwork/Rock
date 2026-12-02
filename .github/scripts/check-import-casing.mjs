// Checks that every import in the JavaScript projects uses the exact casing
// of the file it imports. Windows and macOS file systems ignore case, so an
// import of "./WorkFlow/foo" finds "Workflow/foo.ts" there and the build
// passes. Linux file systems are case sensitive, so the same build fails.
// This check finds those imports on any OS, so they are caught before a
// Linux build is.
//
// It reads the files tracked by git in the projects below and checks:
//   - import / export ... from, import(), require() with a relative path
//     or an @Obsidian/ path (which maps to Rock.JavaScript.Obsidian/Framework).
//   - Sass @import / @use / @forward with a relative path.
// Each path is resolved the way the bundlers do (extensions, index files,
// Sass partials) against the exact paths git has. An import that resolves
// only when case is ignored is reported with the casing it should have.
// Imports of packages and of files git doesn't have (build output) are
// skipped.
//
// Usage: node .github/scripts/check-import-casing.mjs [--fix]
// Exits 1 if any import is wrong. On GitHub Actions each problem is also
// written as an error annotation on the importing line. --fix rewrites the
// imports to the casing of the files they resolve to. It leaves the files
// generated from Rock.ViewModels alone: their imports come from the C#
// namespaces, so fix the namespace and run Rock.CodeGeneration instead.

import { execFileSync } from "node:child_process";
import { readFileSync, writeFileSync } from "node:fs";
import path from "node:path";

const PROJECTS = [
    "Rock.JavaScript.Obsidian",
    "Rock.JavaScript.Obsidian.Blocks",
    "Rock.JavaScript.Obsidian.Reporting",
    "Rock.JavaScript",
    "Rock.JavaScript.EditorJs",
    "Rock.Frontend.Styles"
];

const OBSIDIAN_ALIAS = "@Obsidian/";
const OBSIDIAN_FRAMEWORK = "Rock.JavaScript.Obsidian/Framework/";
const GENERATED_VIEW_MODELS = "Rock.JavaScript.Obsidian/Framework/ViewModels/";

const SCRIPT_EXTENSIONS = [".ts", ".tsx", ".js", ".cjs", ".mjs", ".d.ts", ".obs", ".vue", ".json"];
const STYLE_EXTENSIONS = [".scss", ".sass", ".css"];
const SCRIPT_FILE = /\.(ts|tsx|js|cjs|mjs|obs|vue)$/;
const STYLE_FILE = /\.(scss|sass|obs|vue)$/;

// import x from "a"; export { x } from "a"; import "a"; import("a"); require("a")
const SCRIPT_IMPORT = /(?:\bfrom\s*|\bimport\s*\(?\s*|\brequire\s*\(\s*)(["'])([^"'\n]+)\1/g;
// @import "a", "b"; @use "a" as b; @forward "a"
const STYLE_IMPORT = /@(?:import|use|forward)\s+((?:["'][^"'\n]+["']\s*,?\s*)+)/g;
const QUOTED = /["']([^"'\n]+)["']/g;

const root = execFileSync("git", ["rev-parse", "--show-toplevel"], { encoding: "utf8" }).trim();

// Every path git tracks, plus every folder above them, so "./Controls"
// resolving to a folder index can be checked too.
const exactPaths = new Set();
const pathsByLowerCase = new Map();

for (const file of execFileSync("git", ["ls-files", "-z"], { cwd: root, encoding: "utf8", maxBuffer: 1 << 28 }).split("\0")) {
    if (!file) {
        continue;
    }

    for (let entry = file; entry !== "."; entry = path.posix.dirname(entry)) {
        if (exactPaths.has(entry)) {
            break;
        }

        exactPaths.add(entry);
        pathsByLowerCase.set(entry.toLowerCase(), entry);
    }
}

/**
 * Gets the paths a script import could resolve to, in the order a bundler
 * tries them.
 */
function getScriptCandidates(target) {
    const candidates = [target];

    for (const extension of SCRIPT_EXTENSIONS) {
        candidates.push(target + extension);
    }

    // ESM style "./foo.js" that points at "./foo.ts".
    if (/\.js$/.test(target)) {
        candidates.push(target.replace(/\.js$/, ".ts"));
    }

    for (const extension of SCRIPT_EXTENSIONS) {
        candidates.push(`${target}/index${extension}`);
    }

    return candidates;
}

/**
 * Gets the paths a Sass import could resolve to: the file, its partial
 * (leading underscore), with each extension, and a folder's index.
 */
function getStyleCandidates(target) {
    const folder = path.posix.dirname(target);
    const name = path.posix.basename(target);
    const candidates = [target];

    for (const extension of STYLE_EXTENSIONS) {
        candidates.push(`${folder}/${name}${extension}`);
        candidates.push(`${folder}/_${name}${extension}`);
    }

    for (const extension of STYLE_EXTENSIONS) {
        candidates.push(`${target}/index${extension}`);
        candidates.push(`${target}/_index${extension}`);
    }

    return candidates;
}

/**
 * Turns an import specifier into a repository path, or null when it is not
 * a path this check knows how to resolve (a package, a URL).
 */
function getTargetPath(file, specifier) {
    if (specifier.startsWith(OBSIDIAN_ALIAS)) {
        return OBSIDIAN_FRAMEWORK + specifier.substring(OBSIDIAN_ALIAS.length);
    }

    if (specifier.startsWith("./") || specifier.startsWith("../")) {
        return path.posix.normalize(path.posix.join(path.posix.dirname(file), specifier));
    }

    return null;
}

/**
 * Checks one import. Returns the path it should use when it only resolves
 * with case ignored, otherwise null.
 */
function findCasingProblem(candidates) {
    const existing = candidates.filter(candidate => !candidate.startsWith("../"));

    if (existing.some(candidate => exactPaths.has(candidate))) {
        return null;
    }

    for (const candidate of existing) {
        const actual = pathsByLowerCase.get(candidate.toLowerCase());

        if (actual) {
            return actual;
        }
    }

    return null;
}

/**
 * Gets the line number (1 based) of a character offset in some text.
 */
function getLineNumber(text, offset) {
    let line = 1;

    for (let i = 0; i < offset; i++) {
        if (text.charCodeAt(i) === 10) {
            line++;
        }
    }

    return line;
}

const files = execFileSync("git", ["ls-files", "-z", "--", ...PROJECTS], { cwd: root, encoding: "utf8", maxBuffer: 1 << 28 })
    .split("\0")
    .filter(file => file && !file.includes("/node_modules/") && (SCRIPT_FILE.test(file) || STYLE_FILE.test(file)));

const problems = [];

for (const file of files) {
    const text = readFileSync(path.join(root, file), "utf8");
    const imports = [];

    if (SCRIPT_FILE.test(file)) {
        for (const match of text.matchAll(SCRIPT_IMPORT)) {
            imports.push({ specifier: match[2], offset: match.index, getCandidates: getScriptCandidates });
        }
    }

    if (STYLE_FILE.test(file)) {
        for (const match of text.matchAll(STYLE_IMPORT)) {
            for (const quoted of match[1].matchAll(QUOTED)) {
                imports.push({ specifier: quoted[1], offset: match.index, getCandidates: getStyleCandidates });
            }
        }
    }

    for (const { specifier, offset, getCandidates } of imports) {
        const target = getTargetPath(file, specifier);

        if (!target) {
            continue;
        }

        const actual = findCasingProblem(getCandidates(target));

        if (actual) {
            problems.push({ file, line: getLineNumber(text, offset), specifier, actual });
        }
    }
}

/**
 * Gets the specifier with each of its path segments in the casing of the
 * file it resolves to. Segments are matched from the end, and a segment
 * matches the part of the real name it is in (so "foo" in "_foo.scss").
 */
function getFixedSpecifier(specifier, actual) {
    const segments = specifier.split("/");
    const actualSegments = actual.split("/");
    let actualIndex = actualSegments.length - 1;

    for (let i = segments.length - 1; i >= 0 && actualIndex >= 0; i--) {
        const segment = segments[i];

        if (segment === "." || segment === ".." || segment === "@Obsidian") {
            break;
        }

        // Skip a folder index the specifier leaves out ("./Controls" -> "Controls/index.ts").
        let position = actualSegments[actualIndex].toLowerCase().indexOf(segment.toLowerCase());
        if (position < 0 && actualIndex > 0) {
            actualIndex--;
            position = actualSegments[actualIndex].toLowerCase().indexOf(segment.toLowerCase());
        }

        if (position < 0) {
            return null;
        }

        segments[i] = actualSegments[actualIndex].substring(position, position + segment.length);
        actualIndex--;
    }

    return segments.join("/");
}

const isFixing = process.argv.includes("--fix");
const fixedFiles = new Map();

for (const problem of problems) {
    const message = `"${problem.specifier}" does not match the casing of ${problem.actual}`;

    console.log(`${problem.file}:${problem.line}: ${message}`);

    if (process.env.GITHUB_ACTIONS) {
        console.log(`::error file=${problem.file},line=${problem.line}::${message}`);
    }

    const isGenerated = problem.file.startsWith(GENERATED_VIEW_MODELS);
    const fixed = isFixing && !isGenerated ? getFixedSpecifier(problem.specifier, problem.actual) : null;

    if (fixed) {
        const text = fixedFiles.get(problem.file) ?? readFileSync(path.join(root, problem.file), "utf8");

        fixedFiles.set(problem.file, text.split(`"${problem.specifier}"`).join(`"${fixed}"`).split(`'${problem.specifier}'`).join(`'${fixed}'`));
    }
}

for (const [file, text] of fixedFiles) {
    writeFileSync(path.join(root, file), text);
}

console.log(`Checked ${files.length} files: ${problems.length} import${problems.length === 1 ? "" : "s"} with the wrong casing.`);

if (isFixing) {
    console.log(`Fixed imports in ${fixedFiles.size} files. Run again to check what is left.`);
}

process.exitCode = problems.length > 0 && !isFixing ? 1 : 0;
