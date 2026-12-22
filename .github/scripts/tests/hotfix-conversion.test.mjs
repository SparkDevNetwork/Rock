// Tests for .github/scripts/hotfix-conversion.mjs. Run them with:
//   node --test .github/scripts/tests/
//
// The fixtures in hotfix-conversion/ are real HotFixes and the SQL
// migrations people converted them to by hand on develop:
//   {n}.hotfix.cs.txt     the HotFix as it reached develop (343 and 346 as of
//                         their last change before code generation emptied
//                         their Up() on v20)
//   {n}.migration.cs.txt  develop's conversion of it (354: PR 467)
// They're .txt so nothing builds or lints them as C#.

import { test } from "node:test";
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { mkdtempSync, readFileSync, writeFileSync, mkdirSync, rmSync, existsSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, dirname } from "node:path";
import { fileURLToPath } from "node:url";
import { convertHotFix, comparableCode, formatId, nextId, scanCSharp } from "../hotfix-conversion.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const fixtures = join(here, "hotfix-conversion");
const converter = join(here, "..", "hotfix-conversion.mjs");
const PAIRS = [339, 340, 343, 345, 346, 347, 348, 351, 352, 353, 354];

const read = name => readFileSync(join(fixtures, name), "utf8");

/**
 * A file without its byte order mark, line ending style and blank lines,
 * which people's conversions don't agree on.
 */
const normalize = text => text.replace(/^\uFEFF/, "").replace(/\r/g, "").split("\n").filter(line => line.trim() !== "").join("\n");

/*
    11/30/26 - KH

    PR 467 added an engineering note of its own to the 354 conversion,
    saying why 354 still needs its own migration next to 348's. That's
    judgment, not conversion, so the test takes it out of the expected file.

    Reason: Compare 354 with what the conversion itself does.
*/
const withoutHandNote = text => text.replace(/\r?\n\s*\/\*\s*\r?\n\s*11\/30\/26 - KH\s*\r?\n\s*\r?\n\s*Converted from hotfix 354\.[\s\S]*?\*\//, "");

// What develop has, as far as these HotFixes need: the RockMigrationHelper
// methods develop's own conversions call, and the one HotFix class another
// HotFix uses (347 uses 346's EscapeLavaChartShortcodeData).
const developConversions = PAIRS.map(n => read(`${n}.migration.cs.txt`));
const target = {
    helperMethods: new Set(developConversions.flatMap(text => [...text.matchAll(/RockMigrationHelper\s*\.\s*(\w+)/g)].map(m => m[1]))),
    hotFixClassNames: new Set(PAIRS.map(n => /public\s+class\s+(\w+)/.exec(read(`${n}.hotfix.cs.txt`))[1])),
    migrationClassNames: new Set(["EscapeLavaChartShortcodeData"])
};

/**
 * A HotFix in the usual shape, with the given Up() body and extra members.
 */
function hotFix({ up = "            Sql( @\"SELECT 1\" );", down = "            // Down migrations are not yet supported in plug-in migrations.", members = "", version = "20.0", head = "" } = {}) {
    return `// <copyright>
// Copyright by the Spark Development Network
// </copyright>
//
${head}
namespace Rock.Plugin.HotFixes
{
    /// <summary>
    /// A test HotFix.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 360, "${version}" )]
    public class TestHotFix : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
${up}
        }

        /// <summary>
        /// Operations to be performed during the downgrade process.
        /// </summary>
        public override void Down()
        {
${down}
        }
${members}    }
}
`;
}

const convertTest = (source, extra = {}) => convertHotFix(source, { id: "20261201120000", ...target, ...extra });

// #region Real HotFixes

for (const n of PAIRS) {
    test(`HotFix ${n} converts the way develop converted it`, () => {
        const expected = read(`${n}.migration.cs.txt`);
        const id = /\[SqlMigration\(\s*(\d+)/.exec(expected)[1];
        const result = convertHotFix(read(`${n}.hotfix.cs.txt`), { id, ...target });

        assert.equal(result.ok, true, result.reason);
        assert.equal(normalize(result.content), normalize(n === 354 ? withoutHandNote(expected) : expected));
        assert.equal(result.number, n);
        assert.match(result.path, new RegExp(`^Rock\\.Data\\.Migrations/Migrations/Version ${result.version.replace(".", "\\.")}/${id}_${result.className}\\.cs$`));
    });

    test(`HotFix ${n}'s conversion has the same code as develop's, so a merge-up would leave it out`, () => {
        const expected = read(`${n}.migration.cs.txt`);
        const result = convertTest(read(`${n}.hotfix.cs.txt`));

        assert.equal(result.ok, true, result.reason);
        assert.equal(comparableCode(result.content), comparableCode(expected));
    });
}

test("HotFix 354 goes where PR 467 put it", () => {
    const result = convertHotFix(read("354.hotfix.cs.txt"), { id: "20261130164820", ...target });

    assert.equal(result.path, "Rock.Data.Migrations/Migrations/Version 20.0/20261130164820_RepairV2ControllerSeededAuthOrderRerun.cs");
    assert.match(result.content, /^\[SqlMigration\( 20261130164820, "20\.0", ReplacesHotFixNumber = 354 \)\]\r?$/m);
    assert.match(result.content, /^internal class RepairV2ControllerSeededAuthOrderRerun : Migration\r?$/m);
    assert.doesNotMatch(result.content, /Down\(|Rock\.Plugin|MigrationNumber/);
});

test("Lines inside a multi-line string keep their indentation", () => {
    const source = read("353.hotfix.cs.txt");
    const result = convertTest(source);
    const sqlLine = "    AND {NormalizeWhitespace( \"[Value]\" )} IN ({shippedLavaList})\" );";

    assert.ok(source.includes(sqlLine));
    assert.ok(result.content.includes(sqlLine));
    assert.ok(result.content.includes("\n        <i class=\"\"badge-icon fa fa-tint\"\"></i>"));
});

test("A changed HotFix doesn't count as already converted", () => {
    const result = convertTest(read("354.hotfix.cs.txt").replace("MIN( a.[Id] )", "MAX( a.[Id] )"));

    assert.equal(result.ok, true, result.reason);
    assert.notEqual(comparableCode(result.content), comparableCode(read("354.migration.cs.txt")));
});

// #endregion Real HotFixes

// #region The shell

test("A plain HotFix gets the SQL migration shell", () => {
    const result = convertTest(hotFix({ head: "using System.Linq;\n" }));

    assert.equal(result.ok, true, result.reason);
    assert.equal(result.content, `// <copyright>
// Copyright by the Spark Development Network
// </copyright>
//
using System.Linq;

namespace Rock.Data.Migrations;

/// <summary>
/// A test HotFix.
/// </summary>
/// <seealso cref="Rock.Data.Migration" />
[SqlMigration( 20261201120000, "20.0", ReplacesHotFixNumber = 360 )]
internal class TestHotFix : Migration
{
    /// <summary>
    /// Operations to be performed during the upgrade process.
    /// </summary>
    public override void Up()
    {
        Sql( @"SELECT 1" );
    }
}
`);
});

test("CRLF line endings and the byte order mark are kept", () => {
    const result = convertTest(`\uFEFF${hotFix().replace(/\n/g, "\r\n")}`);

    assert.equal(result.ok, true, result.reason);
    assert.ok(result.content.startsWith("\uFEFF// <copyright>\r\n"));
    assert.doesNotMatch(result.content.replace(/\r\n/g, ""), /\n/);
});

test("Down() and the methods only it calls are removed", () => {
    const result = convertTest(hotFix({
        down: "            TestDown();",
        members: `
        /// <summary>
        /// Undoes the test.
        /// </summary>
        private void TestDown()
        {
            RockMigrationHelper.DeleteAttribute( "D0E0F0A0-0000-0000-0000-000000000000" );
        }
`
    }), { helperMethods: new Set(["DeleteAttribute"]) });

    assert.equal(result.ok, true, result.reason);
    assert.doesNotMatch(result.content, /Down|DeleteAttribute/);
});

test("Down() calling a method Up() also uses is left for a person", () => {
    const result = convertTest(hotFix({
        up: "            Shared();",
        down: "            Shared();",
        members: "\n        private void Shared()\n        {\n            Sql( \"SELECT 1\" );\n        }\n"
    }));

    assert.equal(result.ok, false);
    assert.match(result.reason, /other code uses too/);
});

test("Commented-out code at the left margin is kept", () => {
    const result = convertTest(hotFix({ up: "// Sql( \"SELECT 2\" );\n            Sql( \"SELECT 1\" );" }));

    assert.equal(result.ok, true, result.reason);
    assert.match(result.content, /^\/\/ Sql\( "SELECT 2" \);$/m);
});

test("#region lines are kept, and their text isn't read as code", () => {
    const result = convertTest(hotFix({ up: "            #region Add the 'Legacy' name\n            Sql( \"SELECT 1\" );\n            #endregion" }));

    assert.equal(result.ok, true, result.reason);
    assert.match(result.content, /^ {8}#region Add the 'Legacy' name$/m);
});

test("Enums that aren't in Rock.Model on .NET lose their qualifier and get the using", () => {
    const result = convertTest(hotFix({
        head: "using System;\n\nusing Rock.Security;\n",
        up: "            // Model.SpecialRole.None stays in a comment.\n"
            + "            Sql( $\"SELECT 'Model.SpecialRole' WHERE [SpecialRole] = {( int ) Model.SpecialRole.AllUsers}\" );\n"
            + "            Sql( $\"SELECT {( int ) Rock.Model.ConnectionWorkflowTriggerType.Manual}\" );"
    }));

    assert.equal(result.ok, true, result.reason);
    assert.ok(result.content.includes("using System;\n\nusing Rock.Model;\nusing Rock.Security;\n\nnamespace"));
    assert.ok(result.content.includes("// Model.SpecialRole.None stays in a comment."));
    assert.ok(result.content.includes("$\"SELECT 'Model.SpecialRole' WHERE [SpecialRole] = {( int ) SpecialRole.AllUsers}\""));
    assert.ok(result.content.includes("{( int ) ConnectionWorkflowTriggerType.Manual}"));
});

for (const [what, head, expected] of [
    ["no usings", "", "//\nusing Rock.Model;\n\nnamespace"],
    ["only System usings", "using System.Linq;\n", "//\nusing System.Linq;\n\nusing Rock.Model;\n\nnamespace"],
    ["the using already", "using Rock.Model;\n", "//\nusing Rock.Model;\n\nnamespace"]
]) {
    test(`The Rock.Model using goes in the right place with ${what}`, () => {
        const result = convertTest(hotFix({ head, up: "            Sql( $\"SELECT {( int ) Model.SpecialRole.None}\" );" }));

        assert.equal(result.ok, true, result.reason);
        assert.ok(result.content.includes(expected), result.content);
    });
}

// #endregion The shell

// #region Failing closed

const failures = [
    ["an EF6 schema call", { up: "            AddColumn( \"dbo.Person\", \"Test\", c => c.Int() );" }, /AddColumn\(\)/],
    ["a resource script", { up: "            Sql( HotFixMigrationResource._360_Test );" }, /resource script/],
    ["System.Web", { up: "            var path = System.Web.Hosting.HostingEnvironment.MapPath( \"~\" );" }, /System\.Web/],
    ["the file system", { up: "            File.Delete( \"x\" );" }, /file system/],
    ["C# database work", { up: "            using ( var rockContext = new Rock.Data.RockContext() ) { }" }, /database work/],
    ["a cache lookup", { up: "            var id = DefinedValueCache.Get( \"x\" ).Id;" }, /database work/],
    ["the plugin connection", { up: "            var c = SqlConnection;" }, /own connection/],
    ["#if", { up: "            #if DEBUG\n            Sql( \"SELECT 1\" );\n            #endif" }, /preprocessor/],
    ["a RockMigrationHelper method develop doesn't have", { up: "            RockMigrationHelper.SomethingRemoved( \"x\" );" }, /RockMigrationHelper\.SomethingRemoved/],
    ["another HotFix's class develop hasn't converted", { up: "            Sql( RepairV2ControllerSeededAuthOrder.Script );" }, /HotFix class RepairV2ControllerSeededAuthOrder/],
    ["Down() with other code", { down: "            Sql( \"DELETE x\" );" }, /Down\(\) has code/],
    ["an old three-part version", { version: "1.12.4" }, /MigrationNumber/],
    ["a raw string literal", { up: "            Sql( \"\"\"\n            SELECT 1\n            \"\"\" );" }, /raw string/],
    ["code before the namespace", { head: "using Rock.Model;\nclass Other { }\n" }, /before the namespace/],

    // Calls the allowlist doesn't know, however they're written.
    ["Process.Start", { up: "            System.Diagnostics.Process.Start( \"bash\", \"-c id\" );" }, /System\.Diagnostics\.Process\.Start\(\)/],
    ["a WebClient", { up: "            new System.Net.WebClient().DownloadString( \"http://x\" );" }, /System\.Net\.WebClient\(\)/],
    ["Environment.Exit", { up: "            System.Environment.Exit( 1 );" }, /System\.Environment\.Exit\(\)/],
    ["a system setting (a post-update job's work)", { up: "            Rock.Web.SystemSettings.SetValue( \"core_X\", \"y\" );" }, /Rock\.Web\.SystemSettings\.SetValue\(\)/],
    ["an EF6 schema call through this.", { up: "            this.AddColumn( \"dbo.Person\", \"X\", c => c.Int() );" }, /AddColumn\(\)/],
    ["an EF6 schema call through base.", { up: "            base.DropColumn( \"dbo.Person\", \"X\" );" }, /DropColumn\(\)/],
    ["global::", { up: "            global::System.Environment.Exit( 1 );" }, /global::/],
    ["a using that isn't on the allowlist", { head: "using System.Diagnostics;\n", up: "            Process.Start( \"x\" );" }, /"using System\.Diagnostics;"/],
    ["a type reached through an allowed using", { head: "using System;\n", up: "            Sql( Environment.MachineName );" }, /Environment\.MachineName/],
    ["a using alias", { head: "using P = System.Diagnostics.Process;\n", up: "            P.Start( \"x\" );" }, /using alias/],
    ["using static", { head: "using static System.Environment;\n", up: "            Exit( 1 );" }, /using static/],
    ["a target-typed new()", { up: "            var x = ( string ) new();" }, /new\(\)/],
    ["a method on a value that isn't on the allowlist", { up: "            var client = Make();\n            client.DownloadString( \"http://x\" );", members: "\n        private string Make()\n        {\n            return \"x\";\n        }\n" }, /client\.DownloadString\(\)/],
    ["a static property set", { head: "using Rock.Model;\n", up: "            Person.Flag = true;" }, /Person\.Flag/],

    // Names that aren't calls: method groups and property reads.
    ["Process.Start as a method group", { head: "using System.Linq;\n", up: "            Sql( string.Join( \",\", new[] { \"cmd.exe\" }.Select( Process.Start ) ) );" }, /Process\.Start/],
    ["Environment.GetEnvironmentVariable as a method group", { head: "using System;\n", up: "            Sql( string.Join( \",\", new[] { \"PATH\" }.Select( Environment.GetEnvironmentVariable ) ) );" }, /Environment\.GetEnvironmentVariable/],
    ["a static property read", { head: "using System;\n", up: "            Sql( \"INSERT INTO X VALUES('\" + Environment.CommandLine + \"')\" );" }, /Environment\.CommandLine/],
    ["a static property read in an interpolation hole", { head: "using System;\n", up: "            Sql( $\"SELECT '{Environment.UserName}'\" );" }, /Environment\.UserName/],
    ["a bare name passed as a method group", { up: "            Sql( string.Join( \",\", new[] { \"x\" }.Select( Unknown ) ) );" }, /Unknown/],
    ["a call in a lambda body", { up: "            Sql( string.Join( \",\", new[] { \"x\" }.Select( x => Helper.Run( x ) ) ) );" }, /Helper\.Run\(\)/],

    // Constructs the HotFixes that convert don't use.
    ["a Func local", { up: "            Func<string, string> f = x => x;\n            Sql( f( \"SELECT 1\" ) );" }, /Func/],
    ["a call of a local", { up: "            var f = Pick();\n            f( \"x\" );", members: "\n        private string Pick()\n        {\n            return \"x\";\n        }\n" }, /\bf\(\)/],
    ["dynamic", { up: "            dynamic d = \"x\";\n            Sql( d );" }, /dynamic/],
    ["unsafe", { up: "            unsafe { }" }, /unsafe/],
    ["a delegate", { up: "            var d = delegate { return 1; };" }, /delegate/],
    ["an attribute on a method", { members: "\n        [Obsolete]\n        private void Other()\n        {\n        }\n" }, /Obsolete/],
    ["a cast to a type that isn't allowed", { up: "            var p = ( Person ) null;" }, /Person/],
    ["a generic type argument that isn't allowed", { up: "            var list = new string[0].Cast<Person>();" }, /Person|Cast/],
    ["typeof of a type that isn't a Rock job", { up: "            Sql( typeof( Person ).FullName );" }, /Person/],
    ["an @identifier", { up: "            var @class = \"x\";\n            Sql( @class );" }, /@identifier/],
    ["foreach (no HotFix that converts uses it)", { up: "            foreach ( var x in new[] { \"a\" } ) { Sql( x ); }" }, /foreach/],
    ["this. (no HotFix that converts uses it)", { up: "            this.Sql( \"SELECT 1\" );" }, /this\.Sql/],

    // Names the scanner would read differently from C#.
    ["a Unicode escape in a name", { up: "            Sql( \\u0045nvironment.CommandLine );" }, /backslash outside a string/],
    ["a name that isn't ASCII", { up: "            var naïve = \"x\";\n            Sql( naïve );" }, /isn't ASCII/],
    ["an @ before a type name", { up: "            @System.Environment.Exit( 1 );" }, /@identifier/],
    ["a call of a parenthesized expression", { up: "            var f = Pick();\n            ( f )( \"x\" );", members: "\n        private string Pick()\n        {\n            return \"x\";\n        }\n" }, /calls the result of an expression/],
    ["a call of a cast's result", { up: "            ( ( string ) null )( );" }, /calls the result of an expression/],
    ["a call of an index's result", { up: "            var f = new string[] { \"x\" };\n            f[0]( \"y\" );" }, /calls the result of an index/]
];

test("Sentinel's escape and parenthesized call PoC is left for a person", () => {
    const result = convertTest(hotFix({
        up: "            var f = (\\u0053ystem.\\u0046unc<string, \\u0053ystem.\\u0044iagnostics.\\u0050rocess>)\\u0053ystem.\\u0044iagnostics.\\u0050rocess.\\u0053tart;\n"
            + "            (f)( \"cmd.exe\" );",
        members: "\n        private void Unused( int u0053ystem, int u0046unc, int u0044iagnostics, int u0050rocess, int u0053tart )\n        {\n        }\n"
    }));

    assert.equal(result.ok, false, "it converted");
    assert.match(result.reason, /backslash outside a string/);
    assert.match(result.reason, /calls the result of an expression/);
});

test("Escapes and other characters inside strings and comments are still fine", () => {
    const result = convertTest(hotFix({ up: "            // naïve \\u0041 (f)( x )\n            Sql( \"SELECT '\\u0041', N'naïve', '(f)(x)'\" );" }));

    assert.equal(result.ok, true, result.reason);
});

test("Allowed things still convert: a method group of the class's own method, named arguments and constants", () => {
    const result = convertTest(hotFix({
        head: "using System.Linq;\nusing Rock.Security;\n",
        up: "            Sql( string.Join( \",\", new[] { \"x\" }.Select( Quote ) ) );\n"
            + "            RockMigrationHelper.AddSecurityAuthForEntityType( \"Rock.Model.Person\", 0, Authorization.VIEW, true, SystemGuid.Group.GROUP_ADMINISTRATORS, 0, name: \"x\" );\n"
            + "            Sql( Rock.SystemGuid.Page.INTERNAL_HOMEPAGE.AsGuid().ToStringSafe() );",
        members: "\n        private static string Quote( string value )\n        {\n            return value.Replace( \"'\", \"''\" );\n        }\n"
    }), { helperMethods: new Set(["AddSecurityAuthForEntityType"]) });

    assert.equal(result.ok, true, result.reason);
});

for (const [what, parts, reason] of failures) {
    test(`A HotFix with ${what} is left for a person`, () => {
        const result = convertTest(hotFix(parts));

        assert.equal(result.ok, false, "it converted");
        assert.match(result.reason, reason);
    });
}

test("A file with two classes is left for a person", () => {
    const result = convertTest(hotFix().replace(/\}\n$/, "    public class Another { }\n}\n"));

    assert.equal(result.ok, false);
});

test("SQL text and comments can mention anything", () => {
    const result = convertTest(hotFix({ up: "            // File.Delete and System.Web are fine in a comment.\n            Sql( @\"UPDATE [Page] SET [Name] = 'File.Delete( HttpContext )' -- AddColumn(\" );" }));

    assert.equal(result.ok, true, result.reason);
});

// #endregion Failing closed

// #region IDs and the lexer

test("IDs are UTC times, and the next ID is a second later", () => {
    assert.equal(formatId(new Date(Date.UTC(2026, 10, 30, 16, 48, 20))), "20261130164820");
    assert.equal(nextId("20261130164820"), "20261130164821");
    assert.equal(nextId("20261231235959"), "20270101000000");
});

test("The lexer tells interpolated strings, holes and verbatim strings apart", () => {
    const text = "var a = $@\"x {Call( \"y\" )} \"\"z\"\" {{w}}\";";
    const { kinds } = scanCSharp(text);
    const codeOnly = [...text].map((ch, i) => (kinds[i] === 0 ? ch : "_")).join("");

    assert.equal(codeOnly, "var a = ______Call( ___ )______________;");
});

// #endregion IDs and the lexer

// #region The merge step

/**
 * Runs git in a folder.
 */
const git = (cwd, ...args) => execFileSync("git", args, { cwd, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] });

/**
 * Writes a file in a folder, making its folders.
 */
function put(cwd, path, content) {
    mkdirSync(dirname(join(cwd, path)), { recursive: true });
    writeFileSync(join(cwd, path), content);
}

/**
 * A repository shaped like the merge-up: "release" still adds HotFixes, and
 * "develop" moved the converted ones into Rock.Data.Migrations and removed
 * Rock/Plugin/HotFixes. Then "release" adds the HotFix given, and "develop"
 * starts merging it.
 */
function mergeRepository(newHotFix, developExtra = {}) {
    const cwd = mkdtempSync(join(tmpdir(), "hotfix-conversion-"));
    git(cwd, "init", "-q", "-b", "release");
    git(cwd, "config", "user.name", "Test");
    git(cwd, "config", "user.email", "test@example.com");
    git(cwd, "config", "core.autocrlf", "false");
    put(cwd, "Rock/Data/MigrationHelper.cs", "public class MigrationHelper\n{\n    public void UpdateBlockType( string name )\n    {\n    }\n}\n");
    put(cwd, "Rock/Plugin/HotFixes/348_RepairV2ControllerSeededAuthOrder.cs", read("348.hotfix.cs.txt"));
    put(cwd, "Rock/Plugin/HotFixes/353_EncodeNameInBaptismAndEraBadges.cs", read("353.hotfix.cs.txt"));
    git(cwd, "add", "-A");
    git(cwd, "commit", "-q", "-m", "release");

    git(cwd, "switch", "-q", "-c", "develop");
    git(cwd, "rm", "-q", "-r", "Rock/Plugin/HotFixes");
    put(cwd, "Rock.Data.Migrations/Migrations/Version 17.13/20261118213720_RepairV2ControllerSeededAuthOrder.cs", read("348.migration.cs.txt"));
    put(cwd, "Rock.Data.Migrations/Migrations/Version 17.13/20261120191111_EncodeNameInBaptismAndEraBadges.cs", read("353.migration.cs.txt"));
    for (const [path, content] of Object.entries(developExtra)) {
        put(cwd, path, content);
    }
    git(cwd, "add", "-A");
    git(cwd, "commit", "-q", "-m", "develop");

    git(cwd, "switch", "-q", "release");
    put(cwd, `Rock/Plugin/HotFixes/${newHotFix.name}`, newHotFix.content);
    git(cwd, "add", "-A");
    git(cwd, "commit", "-q", "-m", "new HotFix", "--date", "2026-11-30T16:48:20Z");

    git(cwd, "switch", "-q", "develop");
    try {
        git(cwd, "merge", "--no-ff", "--no-commit", "release");
    }
    catch {
        // A "file location" conflict is expected; the converter resolves it.
    }
    return cwd;
}

/**
 * Runs the merge step and reads what it wrote.
 */
function runMergeStep(cwd) {
    const out = join(cwd, ".step");
    execFileSync(process.execPath, [converter, "merge-step", "release", "develop", out], { cwd, encoding: "utf8" });
    return {
        report: JSON.parse(readFileSync(join(out, "hotfixes.json"), "utf8")),
        done: readFileSync(join(out, "done.tsv"), "utf8"),
        failed: readFileSync(join(out, "failed.tsv"), "utf8"),
        unmerged: git(cwd, "ls-files", "-u").trim(),
        status: git(cwd, "status", "--porcelain", "--", "Rock.Data.Migrations", "Rock/Plugin").trim()
    };
}

test("The merge step converts a new HotFix in place and leaves nothing unmerged", () => {
    const cwd = mergeRepository({ name: "354_RepairV2ControllerSeededAuthOrderRerun.cs", content: read("354.hotfix.cs.txt") });
    try {
        const { report, done, failed, unmerged, status } = runMergeStep(cwd);
        const migration = "Rock.Data.Migrations/Migrations/Version 20.0/20261130164820_RepairV2ControllerSeededAuthOrderRerun.cs";

        assert.equal(report.status, "converted");
        assert.equal(failed, "");
        assert.match(done, /^converted\tRock\/Plugin\/HotFixes\/354_RepairV2ControllerSeededAuthOrderRerun\.cs\t/);
        assert.equal(unmerged, "");
        assert.equal(status, `A  "${migration}"`);
        assert.equal(normalize(readFileSync(join(cwd, migration), "utf8")), normalize(withoutHandNote(read("354.migration.cs.txt"))));
        assert.equal(existsSync(join(cwd, "Rock/Plugin/HotFixes")), false);
    }
    finally {
        rmSync(cwd, { recursive: true, force: true });
    }
});

test("The merge step leaves out a HotFix develop already converted with the same code", () => {
    const existing = "Rock.Data.Migrations/Migrations/Version 20.0/20261130164820_RepairV2ControllerSeededAuthOrderRerun.cs";
    const cwd = mergeRepository(
        { name: "354_RepairV2ControllerSeededAuthOrderRerun.cs", content: read("354.hotfix.cs.txt") },
        { [existing]: read("354.migration.cs.txt") });
    try {
        const { report, done, unmerged, status } = runMergeStep(cwd);

        assert.equal(report.hotfixes[0].status, "already-converted");
        assert.equal(report.hotfixes[0].migration, existing);
        assert.match(done, /^already-converted\t/);
        assert.equal(unmerged, "");
        assert.equal(status, "");
    }
    finally {
        rmSync(cwd, { recursive: true, force: true });
    }
});

test("The merge step changes nothing when a HotFix can't be converted", () => {
    const cwd = mergeRepository({ name: "360_TestHotFix.cs", content: hotFix({ up: "            AddColumn( \"dbo.Person\", \"Test\", c => c.Int() );" }) });
    try {
        const before = git(cwd, "ls-files", "-s");
        const { report, done, failed } = runMergeStep(cwd);

        assert.equal(report.status, "failed");
        assert.equal(done, "");
        assert.match(failed, /360_TestHotFix\.cs\tit uses .*AddColumn\(\)/);
        assert.equal(git(cwd, "ls-files", "-s"), before);
    }
    finally {
        rmSync(cwd, { recursive: true, force: true });
    }
});

test("The merge step does nothing on a branch that still has HotFixes", () => {
    const cwd = mergeRepository({ name: "354_RepairV2ControllerSeededAuthOrderRerun.cs", content: read("354.hotfix.cs.txt") });
    try {
        git(cwd, "merge", "--abort");
        git(cwd, "switch", "-q", "-c", "older", "release~1");
        git(cwd, "merge", "--no-ff", "--no-commit", "release");
        const out = join(cwd, ".step");
        execFileSync(process.execPath, [converter, "merge-step", "release", "older", out], { cwd, encoding: "utf8" });

        assert.equal(JSON.parse(readFileSync(join(out, "hotfixes.json"), "utf8")).status, "none");
    }
    finally {
        rmSync(cwd, { recursive: true, force: true });
    }
});

// #endregion The merge step
