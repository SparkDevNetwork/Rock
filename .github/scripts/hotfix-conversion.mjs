// Converts the HotFix plugin migrations a merge-up brings into develop into
// develop's SQL migrations (Rock.Data.Migrations), the same way a person does
// it with the conversion checklist in
// .claude/skills/migration/references/conversion-checklist.md.
//
// Develop runs only SQL migrations and has no Rock/Plugin/HotFixes folder.
// Older branches still add HotFixes there, so merging one of them into develop
// brings in a HotFix that nothing on develop runs: git usually reports a "file
// location" conflict and moves the file into Rock.Data.Migrations/Migrations,
// and the build and the stray-migration test fail. merge-up-lib.sh runs this
// in the middle of such a merge to convert each new HotFix in place.
//
// The conversion is mechanical and fails closed, because what it writes ships
// to public develop with no person editing it. Only a HotFix in the usual
// shape is converted: "using" lines for System, System.Linq, Rock.Model or
// Rock.Security only (no other namespace, no alias, no "using static"), one
// class, [MigrationNumber( n, "x.y" )], and a Down() that only calls methods
// nothing else uses (they go with it). Every name the class refers to (a
// call, a method passed as an argument, a property or constant read, a type,
// a keyword, including inside interpolation holes and lambdas) must be on
// the allowlist (see ALLOWED_USINGS and what follows it):
//   - Sql(), SqlScalar(), and the class's own methods and fields (called, or
//     passed as a method group)
//   - RockMigrationHelper methods develop still has, and named arguments
//   - its locals and parameters (never called, since a delegate could be
//     anything)
//   - string.Join(), string.Empty, int.MaxValue
//   - SystemGuid and SystemKey constants, Authorization, SpecialRole,
//     ConnectionWorkflowTriggerType and Rock.Enums.AI.Agent.ToolType values,
//     constants of another HotFix develop has converted, and
//     typeof( Rock.Jobs.X ).FullName
//   - members of a value: AsGuid, AsGuidOrNull, AsInteger, Replace, Select,
//     ToStringSafe and FullName
//   - new[] { }, new { }, new string[], new ArgumentOutOfRangeException()
//   - the keywords those HotFixes use (const, false, if, int, internal,
//     nameof, new, null, override, params, private, public, return, static,
//     string, throw, true, typeof, var, void)
// It also may not name System or global:: in the class, use @identifiers,
// have a backslash (a Unicode escape in a name) or a character that isn't
// ASCII outside strings and comments, call the result of an expression or
// an index ((f)( x ), x[0]( y )), set anything through a type, or use Rock.Plugin, resource scripts,
// System.Web, the file system, C# database work or #if. Raw string literals
// fail too. Anything else (this., foreach, dynamic, unsafe, delegates, Func,
// attributes, other types in casts or generic arguments) is left for a
// person, with the reason naming what stopped it.
//
// The conversion:
//   - ID: the UTC time the HotFix file was first committed on the branch being
//     merged (yyyyMMddHHmmss), moved on by a second while it collides.
//   - File: Rock.Data.Migrations/Migrations/Version {x.y}/{id}_{ClassName}.cs.
//   - Shell: file-scoped "namespace Rock.Data.Migrations;", internal class,
//     [SqlMigration( {id}, "{x.y}", ReplacesHotFixNumber = {n} )], one level
//     less indentation (never inside a multi-line string), Down() removed.
//   - Everything else (copyright header, usings, comments, engineering notes,
//     the Up() body and helper methods) is kept as it is, except that
//     Model.SpecialRole and Model.ConnectionWorkflowTriggerType lose their
//     "Model." (see QUALIFIED_ENUM) and "using Rock.Model;" is added.
//   - A HotFix develop already converted (a migration with the same
//     ReplacesHotFixNumber) is dropped instead, but only when the code of that
//     migration is the same as this conversion's, comments aside.
//
// Usage, inside a merge into develop that is still in progress:
//   node hotfix-conversion.mjs merge-step <from branch> <into branch> <out dir>
// Writes <out dir>/hotfixes.json and prints a summary. It changes the index
// and working files only when every new HotFix converts; otherwise it changes
// nothing and the JSON lists why each failed. Exits 0 either way; non-zero
// only on an unexpected error, which the caller treats as a failure too.
//
// The pure conversion (convertHotFix) is exported for the tests in
// .github/scripts/tests/hotfix-conversion.test.mjs.

import { execFileSync } from "node:child_process";
import { mkdirSync, writeFileSync, readFileSync, rmSync, existsSync } from "node:fs";
import { dirname, posix, resolve } from "node:path";
import { fileURLToPath } from "node:url";

export const HOTFIX_DIR = "Rock/Plugin/HotFixes";
export const MIGRATIONS_DIR = "Rock.Data.Migrations/Migrations";
export const MIGRATION_HELPER_PATH = "Rock/Data/MigrationHelper.cs";

// #region Lexer

const CODE = 0;
const STRING = 1;
const COMMENT = 2;

// The byte order mark some HotFix files start with.
const BOM = String.fromCharCode(0xFEFF);

/**
 * Marks every character of C# source as code, string or comment, and finds
 * the lines that start inside a string (only multi-line verbatim strings do).
 * Throws on syntax it doesn't understand (raw string literals, an unclosed
 * string or comment), so the caller fails closed.
 * @param {string} text The source.
 * @returns {{ kinds: Uint8Array, lineStartsInString: Set<number> }} The kind of each character, and the offsets of lines that start inside a string.
 */
export function scanCSharp(text) {
    const kinds = new Uint8Array(text.length);
    const lineStartsInString = new Set();
    // Each entry: { mode: "code" | "hole" | "string" | "verbatim", interpolated, depth }.
    const stack = [{ mode: "code", depth: 0 }];
    const n = text.length;
    let i = 0;

    const mark = (from, to, kind) => {
        for (let k = from; k < to; k++) {
            kinds[k] = kind;
            if (text[k] === "\n" && kind === STRING && k + 1 < n) {
                lineStartsInString.add(k + 1);
            }
        }
    };

    while (i < n) {
        const top = stack[stack.length - 1];
        const ch = text[i];

        if (top.mode === "code" || top.mode === "hole") {
            // A preprocessor line (#region text can hold anything). The
            // directive itself stays code, so the checks still see it.
            if (ch === "#" && /(^|\n)[ \t]*$/.test(text.slice(Math.max(0, i - 200), i))) {
                let end = text.indexOf("\n", i);
                end = end < 0 ? n : end;
                const directive = /^#\s*\w*/.exec(text.slice(i, end))[0].length;
                mark(i, i + directive, CODE);
                mark(i + directive, end, COMMENT);
                i = end;
                continue;
            }
            if (text.startsWith("//", i)) {
                let end = text.indexOf("\n", i);
                end = end < 0 ? n : end;
                mark(i, end, COMMENT);
                i = end;
                continue;
            }
            if (text.startsWith("/*", i)) {
                const end = text.indexOf("*/", i + 2);
                if (end < 0) {
                    throw new Error("a block comment is never closed");
                }
                mark(i, end + 2, COMMENT);
                i = end + 2;
                continue;
            }
            if (text.startsWith("\"\"\"", i) || text.startsWith("$$", i)) {
                throw new Error("it uses a raw string literal, which the converter doesn't read");
            }
            const prefix = /^(\$@|@\$|\$|@)?"/.exec(text.slice(i, i + 3));
            if (prefix) {
                mark(i, i + prefix[0].length, STRING);
                stack.push({
                    mode: prefix[0].includes("@") ? "verbatim" : "string",
                    interpolated: prefix[0].includes("$")
                });
                i += prefix[0].length;
                continue;
            }
            if (ch === "'") {
                let end = i + 1;
                if (text[end] === "\\") {
                    end += 2;
                    while (end < n && text[end] !== "'" && text[end] !== "\n") {
                        end++;
                    }
                }
                else {
                    end++;
                }
                if (text[end] !== "'") {
                    throw new Error("a character literal is never closed");
                }
                mark(i, end + 1, STRING);
                i = end + 1;
                continue;
            }
            if (top.mode === "hole") {
                if (ch === "{") {
                    top.depth++;
                }
                else if (ch === "}") {
                    if (top.depth === 0) {
                        stack.pop();
                        mark(i, i + 1, STRING);
                        i++;
                        continue;
                    }
                    top.depth--;
                }
            }
            kinds[i] = CODE;
            i++;
            continue;
        }

        // Inside a string literal.
        if (top.mode === "string") {
            if (ch === "\\") {
                mark(i, i + 2, STRING);
                i += 2;
                continue;
            }
            if (ch === "\n") {
                throw new Error("a string literal is never closed");
            }
        }
        if (ch === "\"") {
            if (top.mode === "verbatim" && text[i + 1] === "\"") {
                mark(i, i + 2, STRING);
                i += 2;
                continue;
            }
            mark(i, i + 1, STRING);
            stack.pop();
            i++;
            continue;
        }
        if (top.interpolated && (text.startsWith("{{", i) || text.startsWith("}}", i))) {
            mark(i, i + 2, STRING);
            i += 2;
            continue;
        }
        if (top.interpolated && ch === "{") {
            mark(i, i + 1, STRING);
            stack.push({ mode: "hole", depth: 0 });
            i++;
            continue;
        }
        mark(i, i + 1, STRING);
        i++;
    }

    if (stack.length !== 1) {
        throw new Error("a string literal is never closed");
    }

    return { kinds, lineStartsInString };
}

// What each string literal character becomes in the code-only copy: not
// code, not a space, so a literal still reads as a value ("x".Trim()).
const STRING_MARK = String.fromCharCode(1);

/**
 * The source with every comment blanked out and every string literal
 * replaced by STRING_MARK (newlines kept), so checks only ever look at code.
 * @param {string} text The source.
 * @param {Uint8Array} kinds The kinds from scanCSharp.
 * @returns {string} Code only.
 */
function codeOnly(text, kinds) {
    let out = "";
    for (let i = 0; i < text.length; i++) {
        if (kinds[i] === CODE || text[i] === "\n") {
            out += text[i];
        }
        else {
            out += kinds[i] === STRING && text[i] !== "\r" ? STRING_MARK : " ";
        }
    }
    return out;
}

// #endregion Lexer

// #region Checks

/*
    11/30/26 - KH

    Each of these marks code the checklist says must not carry over as it is
    (EF6 schema calls, resource scripts, file system, System.Web, C# database
    work, the plugin connection) or that the plugin base class has and the SQL
    migration base class doesn't. Only code is searched, never strings or
    comments, so SQL text and engineering notes can say anything.

    Reason: Leave every HotFix that needs judgment to a person.
*/
const FORBIDDEN_CODE = [
    [/\bRock\.Plugin\b/, "it refers to Rock.Plugin, which develop's SQL migrations can't use"],
    [/\bHotFixMigrationResource\b|\bRockMigrationSQL\b/, "it runs a resource script, which has to become a .sql file run by SqlResource()"],
    [/\bSystem\.Web\b|\bHostingEnvironment\b|\bHttpContext\b|\bMapPath\b/, "it uses System.Web, which can't carry over"],
    [/\bSystem\.IO\b|\bFile\s*\.|\bDirectory\s*\.|\bPath\s*\./, "it uses the file system, which can't carry over"],
    [/\bRockContext\b|\bDbService\b|\b\w*Service\s*[<(.]|\b\w+Cache\s*\./, "it does C# database work, which has to move to a post-update job"],
    [/\bSqlConnection\b|\bSqlTransaction\b|\bSqlCommand\b/, "it uses the plugin migration's own connection"],
    [/^\s*#(?!region\b|endregion\b)/m, "it has a preprocessor directive such as #if"],
    [/\bDown\s*\(/, "it calls Down()"]
];

// What the SQL migration base class offers that a HotFix may call unqualified.
const BASE_MEMBERS = new Set(["Sql", "SqlScalar"]);

/**
 * Lists every name the class's code refers to, as chains: "a.b.c" with
 * what starts it and what follows it. Every identifier in the code is in
 * exactly one chain, so nothing (a call, a method group passed as an
 * argument, a property read, a type in a declaration, cast or generic
 * argument) goes unchecked. Interpolation holes are code, so they're in here
 * too.
 * @param {string} code The class (code only, see codeOnly).
 * @returns {{ parts: string[], start: "root" | "value", before: string, after: string, at: number }[]} Each chain. "root" starts with a name; "value" starts with a member of a literal, a call's result or an index ("x".Trim(), Foo().Bar). before and after are the code characters next to it (spaces skipped).
 */
export function findReferences(code) {
    const refs = [];
    const n = code.length;
    const isSpace = ch => ch === " " || ch === "\t" || ch === "\r" || ch === "\n";
    const isIdStart = ch => ch !== undefined && /[A-Za-z_]/.test(ch);
    const skipSpace = k => {
        while (k < n && isSpace(code[k])) {
            k++;
        }
        return k;
    };

    // One chain: a name, then ".name", "?.name" or "::name" as long as they go.
    const readChain = k => {
        const parts = [];
        let end = k;
        while (true) {
            let j = end;
            while (j < n && /\w/.test(code[j])) {
                j++;
            }
            parts.push(code.slice(end, j));
            end = j;
            let next = skipSpace(j);
            if (code[next] === "?" && code[next + 1] === ".") {
                next++;
            }
            const separator = code[next] === "." ? 1 : code[next] === ":" && code[next + 1] === ":" ? 2 : 0;
            const following = skipSpace(next + separator);
            if (separator === 0 || !isIdStart(code[following])) {
                break;
            }
            end = following;
        }
        return { parts, end };
    };

    let i = 0;
    let before = "";
    while (i < n) {
        const ch = code[i];
        if (isSpace(ch)) {
            i++;
            continue;
        }
        // A number (its members are a value's: 1.ToString()).
        if (/\d/.test(ch)) {
            while (i < n && (/\w/.test(code[i]) || (code[i] === "." && /\d/.test(code[i + 1] ?? "")))) {
                i++;
            }
            before = "0";
            continue;
        }
        const memberAccess = ch === "." || (ch === "?" && code[i + 1] === ".");
        if (memberAccess && isIdStart(code[skipSpace(i + (ch === "?" ? 2 : 1))])) {
            const start = skipSpace(i + (ch === "?" ? 2 : 1));
            const { parts, end } = readChain(start);
            refs.push({ parts, start: "value", before, after: code[skipSpace(end)] ?? "", at: start });
            i = end;
            before = "a";
            continue;
        }
        if (isIdStart(ch)) {
            const { parts, end } = readChain(i);
            refs.push({ parts, start: "root", before, after: code[skipSpace(end)] ?? "", at: i });
            i = end;
            before = "a";
            continue;
        }
        before = ch;
        i++;
    }

    return refs;
}

/**
 * The names the class's code declares as locals, parameters, lambda
 * parameters and foreach variables. By C# naming they start with a lower
 * case letter; anything else isn't counted, so it has to pass as something
 * else or fails.
 * @param {string} code The class (code only).
 * @returns {Set<string>} The names.
 */
export function findDeclaredNames(code) {
    const names = new Set();
    // "var x", "string x", "List<string> x", "string[] x", "Guid? x", then
    // "=", ";", ",", ")" or "in".
    for (const m of code.matchAll(/\b[A-Za-z_][\w.]*(?:<[\w<>,\s.?[\]]*>)?(?:\s*\[\s*\])*\??\s+([a-z_]\w*)\s*(?=[=;,)]|in\b)/g)) {
        names.add(m[1]);
    }
    // Lambda parameters: "x =>" and "( x, y ) =>".
    for (const m of code.matchAll(/\b([a-z_]\w*)\s*=>/g)) {
        names.add(m[1]);
    }
    for (const m of code.matchAll(/\(([\w\s,]*)\)\s*=>/g)) {
        for (const name of m[1].split(",").map(part => part.trim().split(/\s+/).pop())) {
            if (/^[a-z_]\w*$/.test(name ?? "")) {
                names.add(name);
            }
        }
    }
    return names;
}

/*
    11/30/26 - KH

    The allowlist. A converted HotFix ships to public develop with no person
    editing it, so every name its code refers to (a call, a method passed as
    an argument, a property or constant read, a type, a keyword) must be one
    of these, and anything else leaves the HotFix for a person. The lists are
    exactly what the HotFixes that convert use (HotFix 280 and later, and the
    ones in the tests), not everything that would be safe. Add to them only
    when a real HotFix needs it, and only pure things (no I/O, no database
    work, no process or environment, no static state).

    Reason: Fail closed on anything a person hasn't seen in a HotFix before.
*/

// The usings a HotFix may have.
const ALLOWED_USINGS = new Set(["System", "System.Linq", "Rock.Model", "Rock.Security"]);

// The C# keywords the class may use. ("region" and "endregion" only follow a
// "#"; any other directive fails in FORBIDDEN_CODE.)
const ALLOWED_KEYWORDS = new Set([
    "const", "false", "if", "int", "internal", "nameof", "new", "null", "override", "params", "private", "public",
    "return", "static", "string", "throw", "true", "typeof", "var", "void", "region", "endregion"
]);

// Names read or called through a type, by their full text.
const ALLOWED_TYPE_MEMBERS = new Set(["string.Join", "string.Empty", "int.MaxValue"]);

// Constants and enum values, by the start of their text. Members after a
// constant are a value's (SystemGuid.Page.X.AsGuid()).
const ALLOWED_CONSTANTS = [
    /^(Rock\.)?SystemGuid\.\w+\.\w+/,
    /^Rock\.SystemKey\.\w+\.\w+/,
    /^((Rock\.)?Security\.)?Authorization\.\w+/,
    /^((Rock\.)?Model\.)?SpecialRole\.\w+/,
    /^((Rock\.)?Model\.)?ConnectionWorkflowTriggerType\.\w+/,
    /^(Rock\.)?Enums\.AI\.Agent\.ToolType\.\w+/
];

/*
    12/22/26 - CLAUDE

    These enums are in Rock.Model on .NET Framework but in Rock.Enums.[Domain]
    on .NET, where Rock.Data.Migrations finds them through global usings. The
    short name with "using Rock.Model;" compiles on both. "Model.SpecialRole"
    fails the .NET build.

    Reason: A converted migration must compile on .NET Framework and .NET.
*/
const QUALIFIED_ENUM = /(?<![\w.])(?:Rock\s*\.\s*)?Model\s*\.\s*(?=(?:SpecialRole|ConnectionWorkflowTriggerType)\b)/g;

// A Rock job's type, only as typeof( Rock.Jobs.X ).FullName.
const ALLOWED_TYPEOF = /^Rock\.Jobs\.\w+$/;

// Types that may be created with "new", besides new[] { }, new { } and new
// string[].
const ALLOWED_NEW_TYPES = new Set(["ArgumentOutOfRangeException"]);

// Members of a value (a local, a parameter, a field of the class, a literal,
// a constant or a call's result): string and LINQ helpers, Rock's conversion
// extensions, and a type's name.
const ALLOWED_VALUE_MEMBERS = new Set(["AsGuid", "AsGuidOrNull", "AsInteger", "Replace", "Select", "ToStringSafe", "FullName"]);

// Code only the header may have: the class names types by short names from
// its usings, never through System or global::, and has no @identifiers.
const FORBIDDEN_IN_BODY = [
    [/\bSystem\s*\./, "it names a System type in full"],
    [/\bglobal\s*::/, "it uses global::"],
    [/@/, "it has an @identifier"],
    // A name the scanner can't follow: what it would call is unchecked.
    [/\)\s*\(/, "it calls the result of an expression, such as (f)( x ) or a cast's result"],
    [/\]\s*\(/, "it calls the result of an index, such as x[0]( y )"]
];

/*
    12/1/26 - KH

    C# reads "System" as the name System, and lets names hold letters
    from any language. The scanner only knows ASCII names, so it would read
    the escape as punctuation and a different name. Outside strings and
    comments, the code may only have ASCII characters and no backslash.

    Reason: Every name the allowlist judges is the name C# compiles.
*/
const FORBIDDEN_CHARACTERS = [
    [/\\/, "it has a backslash outside a string (a Unicode escape in a name)"],
    [/[^\x00-\x7F]/, "it has a character that isn't ASCII outside a string or comment"]
];

/**
 * Judges every name the class refers to against the allowlists.
 * @param {string} code The class (code only).
 * @param {object} target What develop has (see convertHotFix).
 * @param {Set<string>} ownMethods The class's own methods.
 * @param {Set<string>} ownValues The class's own fields and constants.
 * @returns {Set<string>} What isn't allowed, as written in the code.
 */
function findDisallowedReferences(code, target, ownMethods, ownValues) {
    const locals = findDeclaredNames(code);
    const disallowed = new Set();
    const valueMembersAllowed = members => members.every(member => ALLOWED_VALUE_MEMBERS.has(member));

    for (const ref of findReferences(code)) {
        const parts = ref.parts;
        const text = parts.join(".");
        const called = ref.after === "(";
        const preceding = code.slice(Math.max(0, ref.at - 20), ref.at);
        let allowed = false;

        if (ref.start === "value") {
            allowed = valueMembersAllowed(parts);
        }
        else if (parts[0] === "RockMigrationHelper") {
            allowed = parts.length === 2 && called && target.helperMethods.has(parts[1]);
        }
        else if (parts.length === 1 && (BASE_MEMBERS.has(parts[0]) || ownMethods.has(parts[0]))) {
            // Called, or passed as a method group (.Select( OwnMethod )).
            allowed = true;
        }
        else if (ownValues.has(parts[0]) || locals.has(parts[0])) {
            // A local can't be called (a delegate could be anything).
            allowed = !(parts.length === 1 && called) && valueMembersAllowed(parts.slice(1));
        }
        else if (parts.length === 1 && ref.after === ":" && (ref.before === "(" || ref.before === ",")) {
            // A named argument: RockMigrationHelper.X( name: "..." ).
            allowed = true;
        }
        else if (parts.length === 1 && ALLOWED_KEYWORDS.has(parts[0])) {
            // new() constructs whatever the target type is.
            allowed = !(parts[0] === "new" && called);
        }
        else if (parts.length === 1 && ALLOWED_NEW_TYPES.has(parts[0])) {
            allowed = called && /\bnew\s*$/.test(preceding);
        }
        else if (ALLOWED_TYPE_MEMBERS.has(text)) {
            allowed = true;
        }
        else if (ALLOWED_TYPEOF.test(text)) {
            allowed = /\btypeof\s*\(\s*$/.test(preceding) && ref.after === ")";
        }
        else if (parts.length === 2 && target.migrationClassNames.has(parts[0]) && target.hotFixClassNames.has(parts[0]) && !called) {
            // A constant of another HotFix that develop has converted.
            allowed = true;
        }
        else {
            const constant = ALLOWED_CONSTANTS.map(pattern => pattern.exec(text)).find(Boolean);
            if (constant && (text.length === constant[0].length || text[constant[0].length] === ".")) {
                const used = constant[0].split(".").length;
                allowed = !(parts.length === used && called) && valueMembersAllowed(parts.slice(used));
            }
        }

        if (!allowed) {
            disallowed.add(`${text}${called ? "()" : ""}`);
        }
    }

    return disallowed;
}

/**
 * Finds why a HotFix can't be converted as it is, if anything.
 * @param {string} header The code before the namespace (code only).
 * @param {string} code The class (code only).
 * @param {object} target What develop has (see convertHotFix).
 * @param {string} className The HotFix class's name.
 * @returns {string[]} The reasons, empty when it can be converted.
 */
function findProblems(header, code, target, className) {
    const problems = [];

    for (const [pattern, reason] of FORBIDDEN_CODE) {
        if (pattern.test(header + code) && !problems.includes(reason)) {
            problems.push(reason);
        }
    }
    for (const [pattern, reason] of FORBIDDEN_IN_BODY) {
        if (pattern.test(code)) {
            problems.push(reason);
        }
    }
    for (const [pattern, reason] of FORBIDDEN_CHARACTERS) {
        if (pattern.test((header + code).replaceAll(STRING_MARK, ""))) {
            problems.push(reason);
        }
    }

    // Methods the class declares itself.
    const ownMethods = new Set();
    for (const m of code.matchAll(/\b(?:private|protected|internal|public)\s+(?:static\s+|override\s+|virtual\s+)*[\w<>[\],.?\s]+?\s+(\w+)\s*\(/g)) {
        ownMethods.add(m[1]);
    }

    // The class's own fields and constants.
    const ownValues = new Set([...code.matchAll(/\b(?:private|protected|internal|public)\s+(?:static\s+|readonly\s+|const\s+)*[\w<>[\],.?]+\s+(\w+)\s*(?:=|;|\{)/g)].map(m => m[1]));

    // Every name the code refers to must be on the allowlist above. Anything
    // else came from the plugin base class (EF6 schema calls such as
    // AddColumn) or reaches something a migration mustn't.
    const disallowed = findDisallowedReferences(code, target, ownMethods, ownValues);
    if (disallowed.size > 0) {
        problems.push(`it uses ${[...disallowed].sort().join(", ")}, which the converter doesn't allow (see the allowlist in hotfix-conversion.mjs)`);
    }

    // Setting something through a type (a static property or field) is
    // state outside the migration. Only the class's own fields and locals
    // may be set.
    for (const m of code.matchAll(/(?<![\w.])((\w+)(?:\s*\.\s*\w+)+)\s*(?:[-+*/%&|^]?=(?![=>])|\+\+|--)/g)) {
        const root = m[2];
        if (root !== "this" && !ownValues.has(root) && !/^[a-z_]/.test(root)) {
            problems.push(`it sets ${m[1].replace(/\s+/g, "")}, which is outside the migration`);
            break;
        }
    }

    // Every RockMigrationHelper method must still exist on develop.
    const missingHelpers = new Set();
    for (const m of code.matchAll(/\bRockMigrationHelper\s*\.\s*(\w+)/g)) {
        if (!target.helperMethods.has(m[1])) {
            missingHelpers.add(m[1]);
        }
    }
    if (missingHelpers.size > 0) {
        problems.push(`it calls RockMigrationHelper.${[...missingHelpers].sort().join(", RockMigrationHelper.")}, which develop's MigrationHelper doesn't have`);
    }

    // Another HotFix's class only works when develop has a converted
    // migration with that name.
    const missingClasses = new Set();
    for (const name of target.hotFixClassNames) {
        if (name === className || !new RegExp(`\\b${name}\\b`).test(code)) {
            continue;
        }
        if (!target.migrationClassNames.has(name)) {
            missingClasses.add(name);
        }
    }
    if (missingClasses.size > 0) {
        problems.push(`it uses the HotFix class ${[...missingClasses].sort().join(", ")}, which develop has no converted migration for`);
    }

    return problems;
}

// #endregion Checks

// #region Conversion

/**
 * Splits text into lines that keep their line endings.
 * @param {string} text The text.
 * @returns {{ text: string, offset: number }[]} Each line and where it starts.
 */
function splitLines(text) {
    const lines = [];
    let offset = 0;
    while (offset < text.length) {
        const end = text.indexOf("\n", offset);
        const next = end < 0 ? text.length : end + 1;
        lines.push({ text: text.slice(offset, next), offset });
        offset = next;
    }
    return lines;
}

/**
 * Strips a line's ending.
 * @param {string} line The line.
 * @returns {string} The line without "\r\n" or "\n".
 */
const bare = line => line.replace(/\r?\n$/, "");

/**
 * Finds the one method in a class body whose declaration line matches, with
 * its doc comment and one blank line next to it, so it can be removed. Only
 * the usual layout is understood: the braces on their own lines, at the
 * member's indentation.
 * @param {{ text: string, code: string }[]} body The class's lines, members indented by 4.
 * @param {RegExp} declaration Matches the declaration line (code only).
 * @param {string} description The method, for the reason when it isn't found.
 * @returns {{ from: number, to: number, open: number, close: number } | string} The lines to remove (from inclusive, to exclusive) and the brace lines, or why it can't.
 */
function findMember(body, declaration, description) {
    const matches = body
        .map((line, index) => (declaration.test(bare(line.code)) ? index : -1))
        .filter(index => index >= 0);
    if (matches.length !== 1) {
        return `it doesn't have exactly one ${description}`;
    }
    const at = matches[0];
    if (bare(body[at + 1]?.text ?? "") !== "    {") {
        return "a method's opening brace isn't on the line after it";
    }
    let close = at + 2;
    while (close < body.length && bare(body[close].text) !== "    }") {
        close++;
    }
    if (close >= body.length) {
        return "a method's closing brace wasn't found";
    }
    let from = at;
    while (from > 0 && /^\s{4}(\/\/\/|\[)/.test(bare(body[from - 1].text))) {
        from--;
    }
    let to = close + 1;
    if (from > 0 && bare(body[from - 1].text).trim() === "") {
        from--;
    }
    else if (to < body.length && bare(body[to].text).trim() === "") {
        to++;
    }
    return { from, to, open: at + 1, close };
}

/**
 * Removes the "Model." qualifier from the enums that aren't in Rock.Model on
 * .NET. Strings and comments aren't changed.
 * @param {{ text: string, code: string }} line The line, as text and code only.
 * @returns {string} The line's text without the qualifiers.
 */
function unqualifyEnums(line) {
    let result = "";
    let from = 0;
    for (const match of line.code.matchAll(QUALIFIED_ENUM)) {
        result += line.text.slice(from, match.index);
        from = match.index + match[0].length;
    }
    return result + line.text.slice(from);
}

/**
 * Adds "using Rock.Model;" to the header lines when it isn't there, before
 * "using Rock.Security;" and in its own group after the System usings.
 * @param {string[]} headerLines The lines before the namespace, with no blank lines at the end.
 * @param {string} eol The file's line ending.
 */
function addModelUsing(headerLines, eol) {
    if (headerLines.some(line => /^\s*using\s+Rock\.Model\s*;/.test(line))) {
        return;
    }
    const securityIndex = headerLines.findIndex(line => /^\s*using\s+Rock\.Security\s*;/.test(line));
    if (securityIndex >= 0) {
        headerLines.splice(securityIndex, 0, `using Rock.Model;${eol}`);
        return;
    }
    if (headerLines.length > 0 && /^\s*using\b/.test(headerLines[headerLines.length - 1])) {
        headerLines.push(eol);
    }
    headerLines.push(`using Rock.Model;${eol}`);
}

/**
 * Converts one HotFix into develop's SQL migration format.
 * @param {string} source The HotFix file's content.
 * @param {object} options What the conversion needs.
 * @param {string} options.id The 14-digit migration ID.
 * @param {Set<string>} options.helperMethods The public method names of develop's MigrationHelper.
 * @param {Set<string>} options.hotFixClassNames Every HotFix class name on the branch being merged.
 * @param {Set<string>} options.migrationClassNames Every class name in develop's Rock.Data.Migrations.
 * @returns {{ ok: true, number: number, version: string, className: string, path: string, content: string } | { ok: false, reason: string }} The converted migration, or why it can't be converted.
 */
export function convertHotFix(source, options) {
    try {
        return convert(source, options);
    }
    catch (e) {
        return { ok: false, reason: `the converter couldn't read it: ${e.message}` };
    }
}

/**
 * The conversion itself; throws on anything unexpected.
 * @param {string} source The HotFix file's content.
 * @param {object} options See convertHotFix.
 * @returns {object} See convertHotFix.
 */
function convert(source, options) {
    const fail = reason => ({ ok: false, reason });
    const hasBom = source.startsWith(BOM);
    const text = hasBom ? source.slice(1) : source;
    const eol = text.includes("\r\n") ? "\r\n" : "\n";
    const { kinds, lineStartsInString } = scanCSharp(text);
    const code = codeOnly(text, kinds);
    const lines = splitLines(text);
    const codeLines = splitLines(code);

    // The namespace: exactly "namespace Rock.Plugin.HotFixes", a block, and
    // nothing after it.
    const namespaceLines = codeLines
        .map((line, index) => ({ line: bare(line.text), index }))
        .filter(entry => /^\s*namespace\b/.test(entry.line));
    if (namespaceLines.length !== 1 || !/^namespace\s+Rock\.Plugin\.HotFixes\s*$/.test(namespaceLines[0].line)) {
        return fail("it isn't in a single \"namespace Rock.Plugin.HotFixes\" block");
    }
    const namespaceIndex = namespaceLines[0].index;
    const openIndex = namespaceIndex + 1;
    if (openIndex >= lines.length || bare(lines[openIndex].text).trim() !== "{") {
        return fail("the namespace's opening brace isn't on the line after it");
    }
    let closeIndex = lines.length - 1;
    while (closeIndex > openIndex && bare(lines[closeIndex].text).trim() === "") {
        closeIndex--;
    }
    if (bare(lines[closeIndex].text) !== "}") {
        return fail("the file doesn't end with the namespace's closing brace");
    }

    // Before the namespace: only comments, usings and blank lines.
    for (let index = 0; index < namespaceIndex; index++) {
        const line = bare(codeLines[index].text).trim();
        // A plain "using Namespace;" only: an alias or "using static" would
        // let a call look like one the allowlist knows.
        if (/^using\s+(static\b|\w+\s*=)/.test(line)) {
            return fail(`line ${index + 1} is a using alias or "using static", which the converter doesn't allow`);
        }
        const using = /^using\s+([\w.]+)\s*;$/.exec(line);
        if (line !== "" && !using) {
            return fail(`line ${index + 1} before the namespace isn't a comment or a using`);
        }
        if (using && !ALLOWED_USINGS.has(using[1])) {
            return fail(`it has "using ${using[1]};", which the converter doesn't allow (only ${[...ALLOWED_USINGS].join(", ")})`);
        }
    }

    // One level less indentation inside the namespace, except on lines that
    // start inside a multi-line string, whose text must not change.
    const inner = [];
    for (let index = openIndex + 1; index < closeIndex; index++) {
        const line = lines[index];
        if (lineStartsInString.has(line.offset)) {
            inner.push({ text: line.text, code: codeLines[index].text, inString: true });
            continue;
        }
        const content = bare(line.text);
        const ending = line.text.slice(content.length);
        if (content.trim() === "") {
            inner.push({ text: ending, code: ending, inString: false });
        }
        else if (content.startsWith("    ")) {
            inner.push({ text: line.text.slice(4), code: codeLines[index].text.slice(4), inString: false });
        }
        else if (bare(codeLines[index].text).trim() === "") {
            // Only a comment (often commented-out code at the left margin):
            // loses what indentation it has, up to one level.
            const cut = /^ {0,4}/.exec(content)[0].length;
            inner.push({ text: line.text.slice(cut), code: codeLines[index].text.slice(cut), inString: false });
        }
        else {
            return fail(`line ${index + 1} isn't indented inside the namespace`);
        }
    }

    // Inside the namespace: the class's doc comment, [MigrationNumber], the
    // class, and nothing else.
    let at = 0;
    while (at < inner.length && bare(inner[at].text).trim() === "") {
        at++;
    }
    const docStart = at;
    while (at < inner.length && /^\/\/\//.test(bare(inner[at].text))) {
        at++;
    }
    const docLines = inner.slice(docStart, at).map(line => line.text.replace("<seealso cref=\"Rock.Plugin.Migration\" />", "<seealso cref=\"Rock.Data.Migration\" />"));

    // Matched on the text, since the code-only copy blanks out the version
    // string. A line that starts inside a string is never the attribute.
    const attribute = at < inner.length && !inner[at].inString ? /^\[MigrationNumber\(\s*(\d+)\s*,\s*"(\d+\.\d+)"\s*\)\]\s*$/.exec(bare(inner[at].text)) : null;
    if (!attribute) {
        return fail("the line after the class's doc comment isn't [MigrationNumber( n, \"x.y\" )]");
    }
    const number = Number(attribute[1]);
    const version = attribute[2];
    at++;

    const classLine = at < inner.length ? /^public\s+class\s+(\w+)\s*:\s*(?:Rock\.Plugin\.)?Migration\s*$/.exec(bare(inner[at].code)) : null;
    if (!classLine) {
        return fail("the line after [MigrationNumber] isn't \"public class {Name} : Migration\"");
    }
    const className = classLine[1];
    at++;

    if (at >= inner.length || bare(inner[at].text) !== "{") {
        return fail("the class's opening brace isn't on the line after it");
    }
    let classEnd = inner.length - 1;
    while (classEnd > at && bare(inner[classEnd].text).trim() === "") {
        classEnd--;
    }
    if (bare(inner[classEnd].text) !== "}") {
        return fail("the class isn't the last thing in the namespace");
    }

    // The class's braces must close only at its last line, or something else
    // (another class) shares the namespace.
    let depth = 0;
    for (let index = at; index <= classEnd; index++) {
        for (const ch of inner[index].code) {
            if (ch === "{") {
                depth++;
            }
            else if (ch === "}") {
                depth--;
                if (depth === 0 && index !== classEnd) {
                    return fail("the file has more than one type in it");
                }
            }
        }
    }
    if (depth !== 0) {
        return fail("the class's braces don't match");
    }

    let body = inner.slice(at + 1, classEnd);

    // Remove Down() and the methods only it used (SQL migrations have no
    // Down). Its body may hold comments, the plugin base's "not yet
    // supported" note, and calls of the class's own methods, each one
    // removed too when nothing else calls it.
    const down = findMember(body, /^\s{4}public\s+override\s+void\s+Down\s*\(\s*\)\s*$/, "\"public override void Down()\"");
    if (typeof down === "string") {
        return fail(down);
    }
    const downCalls = [];
    for (let index = down.open + 1; index < down.close; index++) {
        const statement = bare(body[index].code).trim();
        if (statement === "") {
            continue;
        }
        // Checked on the code and on the text, since the code-only copy
        // blanks out string arguments.
        const call = /^(\w+)\s*\(\s*\)\s*;$/.exec(statement);
        if (!call || !/^\s*\w+\s*\(\s*\)\s*;/.test(bare(body[index].text)) || BASE_MEMBERS.has(call[1])) {
            return fail("Down() has code other than calls of the class's own methods");
        }
        downCalls.push(call[1]);
    }
    const removals = [down];
    for (const name of downCalls) {
        const method = findMember(body, new RegExp(`^\\s{4}(?:private|protected|internal)\\s+void\\s+${name}\\s*\\(\\s*\\)\\s*$`), `private void ${name}() method`);
        if (typeof method === "string") {
            return fail(`Down() calls ${name}(), and ${method.replace("it doesn't", "the class doesn't")}`);
        }
        const elsewhere = body.some((line, index) => (index < method.from || index >= method.to) && (index < down.from || index >= down.to) && new RegExp(`\\b${name}\\b`).test(line.code));
        if (elsewhere) {
            return fail(`Down() calls ${name}(), which other code uses too`);
        }
        const calls = body.slice(method.open + 1, method.close).some(line => /(?<![.\w])\w+\s*\(/.test(line.code.replace(/\bRockMigrationHelper\s*\.\s*\w+\s*\(|\bSql(?:Scalar)?\s*\(/g, "")));
        if (calls) {
            return fail(`Down() calls ${name}(), which calls other methods of the class`);
        }
        removals.push(method);
    }
    const removed = new Set(removals.flatMap(member => Array.from({ length: member.to - member.from }, (_, k) => member.from + k)));
    body = body.filter((_, index) => !removed.has(index));

    // Up() must still be there.
    if (!body.some(line => /^\s{4}public\s+override\s+void\s+Up\s*\(\s*\)\s*$/.test(bare(line.code)))) {
        return fail("it doesn't have \"public override void Up()\"");
    }

    const problems = findProblems(
        codeLines.slice(0, namespaceIndex).map(line => line.text).join(""),
        body.map(line => line.code).join(""),
        options,
        className);
    if (problems.length > 0) {
        return fail(problems.join("; "));
    }

    // The header as it is, then the namespace: straight after the copyright
    // comment, or after one blank line when the header ends with usings, the
    // way develop's migrations are laid out.
    const headerLines = lines.slice(0, namespaceIndex).map(line => line.text);
    while (headerLines.length > 0 && bare(headerLines[headerLines.length - 1]).trim() === "") {
        headerLines.pop();
    }
    const bodyText = body.map(line => line.text).join("");
    const convertedBody = body.map(unqualifyEnums).join("");
    if (convertedBody !== bodyText) {
        addModelUsing(headerLines, eol);
    }
    const endsWithUsing = headerLines.length > 0 && /^\s*using\b/.test(headerLines[headerLines.length - 1]);
    const header = headerLines.join("") + (endsWithUsing ? eol : "");
    const content = (hasBom ? BOM : "")
        + header
        + `namespace Rock.Data.Migrations;${eol}`
        + eol
        + docLines.join("")
        + `[SqlMigration( ${options.id}, "${version}", ReplacesHotFixNumber = ${number} )]${eol}`
        + `internal class ${className} : Migration${eol}`
        + `{${eol}`
        + convertedBody
        + `}${eol}`;

    return {
        ok: true,
        number,
        version,
        className,
        path: `${MIGRATIONS_DIR}/Version ${version}/${options.id}_${className}.cs`,
        content
    };
}

/**
 * A migration's code with comments, the whitespace between code, and its
 * [SqlMigration] ID left out, to tell whether two conversions of the same
 * HotFix do the same thing. String text (the SQL) is kept exactly, except for
 * line endings, which depend on how the file was checked out.
 * @param {string} source A migration file's content.
 * @returns {string} The code to compare.
 */
export function comparableCode(source) {
    const text = source.replace(new RegExp(`^${BOM}`), "").replace(/\r\n/g, "\n");
    const { kinds } = scanCSharp(text);
    let out = "";
    for (let i = 0; i < text.length; i++) {
        if (kinds[i] === STRING || (kinds[i] === CODE && !/\s/.test(text[i]))) {
            out += text[i];
        }
    }
    return out.replace(/\[SqlMigration\(\d+,/, "[SqlMigration(,");
}

// #endregion Conversion

// #region Merge step

/**
 * Runs git and returns its output.
 * @param {string[]} args The arguments.
 * @param {number[]} ok Exit codes that aren't an error.
 * @returns {string} Standard output.
 */
function git(args, ok = [0]) {
    try {
        return execFileSync("git", args, { encoding: "utf8", maxBuffer: 1 << 28, stdio: ["ignore", "pipe", "pipe"] });
    }
    catch (e) {
        if (ok.includes(e.status)) {
            return e.stdout || "";
        }
        throw e;
    }
}

/**
 * The 14-digit time (UTC) the file was first committed on the branch.
 * @param {string} ref The branch.
 * @param {string} path The file.
 * @returns {string} yyyyMMddHHmmss, or "" when it can't be found.
 */
function firstCommitTime(ref, path) {
    const out = git(["log", ref, "--diff-filter=A", "--format=%at", "--", path]).trim().split("\n").filter(Boolean);
    if (out.length === 0) {
        return "";
    }
    return formatId(new Date(Number(out[out.length - 1]) * 1000));
}

/**
 * Formats a time as a 14-digit migration ID, in UTC.
 * @param {Date} date The time.
 * @returns {string} yyyyMMddHHmmss.
 */
export function formatId(date) {
    return date.toISOString().replace(/[-:T]/g, "").slice(0, 14);
}

/**
 * The next second after a 14-digit migration ID.
 * @param {string} id The ID.
 * @returns {string} The ID one second later.
 */
export function nextId(id) {
    const date = new Date(Date.UTC(+id.slice(0, 4), +id.slice(4, 6) - 1, +id.slice(6, 8), +id.slice(8, 10), +id.slice(10, 12), +id.slice(12, 14)));
    return formatId(new Date(date.getTime() + 1000));
}

/**
 * Reads what develop has that the conversion depends on.
 * @param {string} into The branch being merged into.
 * @param {string} from The branch being merged.
 * @returns {object} The target description used by convertHotFix and the merge step.
 */
function readTarget(into, from) {
    const files = git(["ls-tree", "-r", "--name-only", into, "--", `${MIGRATIONS_DIR}/`]).split("\n").filter(Boolean);
    const migrationClassNames = new Set();
    const replaced = new Map();
    for (const line of git(["grep", "-h", "-E", "^[[:space:]]*(internal|public)[[:space:]]+([[:alpha:]]+[[:space:]]+)*class[[:space:]]+[[:alnum:]_]+", into, "--", "Rock.Data.Migrations/"], [0, 1]).split("\n")) {
        const m = /class\s+(\w+)/.exec(line);
        if (m) {
            migrationClassNames.add(m[1]);
        }
    }
    for (const line of git(["grep", "-E", "ReplacesHotFixNumber[[:space:]]*=[[:space:]]*[0-9]+", into, "--", `${MIGRATIONS_DIR}/`], [0, 1]).split("\n")) {
        const m = /^[^:]+:(.+?):.*ReplacesHotFixNumber\s*=\s*(\d+)/.exec(line);
        if (m) {
            replaced.set(Number(m[2]), m[1]);
        }
    }
    const helperMethods = new Set();
    const helper = git(["show", `${into}:${MIGRATION_HELPER_PATH}`]);
    for (const m of helper.matchAll(/\bpublic\s+(?:static\s+)?[\w<>[\],.?\s]+?\s+(\w+)\s*\(/g)) {
        helperMethods.add(m[1]);
    }
    const hotFixClassNames = new Set();
    for (const line of git(["grep", "-h", "-E", "^[[:space:]]*public[[:space:]]+class[[:space:]]+[[:alnum:]_]+[[:space:]]*:[[:space:]]*(Rock\\.Plugin\\.)?Migration([^[:alnum:]_]|$)", from, "--", `${HOTFIX_DIR}/`], [0, 1]).split("\n")) {
        const m = /class\s+(\w+)/.exec(line);
        if (m) {
            hotFixClassNames.add(m[1]);
        }
    }
    const ids = new Set(files.map(f => /\/(\d{14})[_-][^/]*$/.exec(f)?.[1]).filter(Boolean));
    return { files, ids, migrationClassNames, replaced, helperMethods, hotFixClassNames };
}

/**
 * Converts the new HotFixes in a merge of <from> into <into> that is still in
 * progress. See the top of this file.
 * @param {string} from The branch being merged.
 * @param {string} into The branch being merged into.
 * @param {string} outDir Where to write hotfixes.json and the files for the explanation.
 * @returns {object} The report also written to hotfixes.json.
 */
function mergeStep(from, into, outDir) {
    const report = { status: "none", hotfixes: [] };
    mkdirSync(outDir, { recursive: true });
    const save = () => {
        writeFileSync(`${outDir}/hotfixes.json`, JSON.stringify(report, null, 2));
        // The same as tab-separated lines for merge-up-lib.sh (see
        // mu_convert_hotfixes there): what failed, or what was done.
        const tsv = rows => rows.map(row => `${row.map(value => String(value ?? "").replace(/[\t\r\n]+/g, " ")).join("\t")}\n`).join("");
        const failed = report.hotfixes.filter(entry => entry.status === "failed");
        writeFileSync(`${outDir}/failed.tsv`, tsv(failed.map(entry => [entry.landed?.[0] ?? entry.hotfix, entry.reason])));
        writeFileSync(`${outDir}/done.tsv`, failed.length > 0 ? "" : tsv(report.hotfixes.map(entry => [
            entry.status, entry.hotfix, entry.landed?.[0], entry.migration, entry.number, entry.version, entry.id, entry.sourceCopy, entry.output
        ])));
    };

    // Only a branch that runs SQL migrations and has no HotFixes.
    const intoHasMigrations = git(["ls-tree", "--name-only", into, "--", MIGRATIONS_DIR]).trim() !== "";
    const intoHasHotFixes = git(["ls-tree", "--name-only", into, "--", HOTFIX_DIR]).trim() !== "";
    if (!intoHasMigrations || intoHasHotFixes) {
        save();
        return report;
    }

    // HotFix files the branch being merged added since the two last met.
    const base = git(["merge-base", into, from]).trim();
    const added = git(["diff", "--name-only", "--no-renames", "--diff-filter=A", base, from, "--", `${HOTFIX_DIR}/`]).split("\n").filter(Boolean);
    if (added.length === 0) {
        save();
        return report;
    }

    // Where each one is now: still under Rock/Plugin/HotFixes, or moved by
    // git's directory rename detection, in any stage.
    const index = git(["ls-files", "-s"]).split("\n").filter(Boolean).map(line => {
        const tab = line.indexOf("\t");
        return { stage: line.slice(0, tab).split(" ")[2], path: line.slice(tab + 1) };
    });

    const target = readTarget(into, from);
    let nextFreeId = null;
    const usedIds = new Set(target.ids);

    for (const path of added.sort()) {
        const name = posix.basename(path);
        const entry = { hotfix: path, landed: [...new Set(index.filter(e => posix.basename(e.path) === name && (e.path.startsWith(`${HOTFIX_DIR}/`) || e.path.startsWith(`${MIGRATIONS_DIR}/`))).map(e => e.path))] };
        report.hotfixes.push(entry);

        if (!name.endsWith(".cs")) {
            entry.status = "failed";
            entry.reason = "it's a HotFix resource file, which has to become a .sql file run by SqlResource()";
            continue;
        }
        if (entry.landed.length === 0) {
            entry.status = "failed";
            entry.reason = "the merge didn't put it anywhere the converter looks";
            continue;
        }
        if (entry.landed.length > 1) {
            entry.status = "failed";
            entry.reason = `git put it in more than one place (${entry.landed.join(", ")})`;
            continue;
        }

        const source = git(["show", `${from}:${path}`]);
        writeFileSync(`${outDir}/hotfix-${report.hotfixes.length}.source.cs`, source);

        let id = firstCommitTime(from, path);
        if (!/^\d{14}$/.test(id)) {
            entry.status = "failed";
            entry.reason = "the commit that added it couldn't be found";
            continue;
        }
        // HotFixes from one commit share a time. Each gets a later ID than
        // the one before, so they run in HotFix number order, as the plugin
        // runner ran them.
        if (nextFreeId && id < nextFreeId) {
            id = nextFreeId;
        }
        while (usedIds.has(id)) {
            id = nextId(id);
        }

        const result = convertHotFix(source, { id, ...target });
        if (!result.ok) {
            entry.status = "failed";
            entry.reason = result.reason;
            continue;
        }
        Object.assign(entry, { number: result.number, version: result.version, className: result.className });

        // Already converted on develop: drop the incoming copy, but only when
        // that conversion does the same thing.
        const existing = target.replaced.get(result.number);
        if (existing) {
            const existingSource = git(["show", `${into}:${existing}`]);
            if (comparableCode(existingSource) === comparableCode(result.content)) {
                Object.assign(entry, { status: "already-converted", migration: existing });
            }
            else {
                entry.status = "failed";
                entry.reason = `\`${into}\` already converted HotFix ${result.number} as \`${existing}\`, and its code is different from this HotFix's, so a person has to bring them together`;
            }
            continue;
        }

        if (target.migrationClassNames.has(result.className)) {
            entry.status = "failed";
            entry.reason = `\`${into}\` already has a migration class named ${result.className}`;
            continue;
        }

        usedIds.add(id);
        nextFreeId = nextId(id);
        Object.assign(entry, { status: "converted", id, migration: result.path });
        writeFileSync(`${outDir}/hotfix-${report.hotfixes.length}.migration.cs`, result.content);
        entry.output = `${outDir}/hotfix-${report.hotfixes.length}.migration.cs`;
        entry.sourceCopy = `${outDir}/hotfix-${report.hotfixes.length}.source.cs`;
    }

    if (report.hotfixes.some(entry => entry.status === "failed")) {
        report.status = "failed";
        save();
        return report;
    }

    // Every one converted: apply them all.
    for (const entry of report.hotfixes) {
        for (const landed of entry.landed) {
            git(["rm", "-q", "-f", "--cached", "--", landed]);
            if (existsSync(landed)) {
                rmSync(landed);
            }
        }
        if (entry.status === "converted") {
            mkdirSync(dirname(entry.migration), { recursive: true });
            writeFileSync(entry.migration, readFileSync(entry.output));
            git(["add", "--", entry.migration]);
        }
    }
    report.status = "converted";
    save();
    return report;
}

// #endregion Merge step

if (process.argv[1] && fileURLToPath(import.meta.url) === resolve(process.argv[1])) {
    const [command, from, into, outDir] = process.argv.slice(2);
    if (command !== "merge-step" || !from || !into || !outDir) {
        console.error("Usage: node hotfix-conversion.mjs merge-step <from> <into> <out dir>");
        process.exit(2);
    }
    const report = mergeStep(from, into, outDir);
    for (const entry of report.hotfixes) {
        console.log(`${entry.hotfix}: ${entry.status}${entry.migration ? ` (${entry.migration})` : ""}${entry.reason ? `: ${entry.reason}` : ""}`);
    }
    console.log(`HotFix conversion: ${report.status}`);
}
