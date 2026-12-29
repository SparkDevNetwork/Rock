// <copyright>
// Copyright by the Spark Development Network
//
// Licensed under the Rock Community License (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
// http://www.rockrms.com/license
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
// </copyright>
//

// Points a test site's email at the mail catcher, and puts the old settings back afterward.
//
// Usage:
//   node mail-settings.js show    --server <sql server> --database <name>
//   node mail-settings.js point   --server <sql server> --database <name> [--port 2525] [--confirmed <name>]
//   node mail-settings.js restore --server <sql server> --database <name>
//
// The SQL server must be on this computer. When the database name does not start with "tmp-",
// "point" also needs --confirmed with the same name. Only pass it after the developer says yes.
//
// The old settings are saved in .email-check/mail-settings-<database>.json before anything changes.
// The SMTP password is never read or changed. Restart the site after "point" and "restore",
// because Rock keeps these settings in its cache.

"use strict";

const { spawnSync } = require("child_process");
const fs = require("fs");
const os = require("os");
const path = require("path");
const { defaultOutputFolder, parseOptions } = require("./save-email.js");

const emailMediumGuid = "5A653EBE-6803-44B4-85D2-FB7B8146D55D";
const smtpTransportGuid = "1FEF44B2-8685-4001-BE5B-8A059BC65430";

// #region SQL

/**
 * Formats a value as a SQL string.
 */
function toSqlString(value) {
    return `N'${String(value).replace(/'/g, "''")}'`;
}

/**
 * Runs SQL with the developer's Windows sign-in, and returns the output.
 */
function runSql(options, sql) {
    const result = spawnSync("sqlcmd", [
        "-S", options.server,
        "-d", options.database,
        "-E", "-C", "-I", "-b", "-x",
        "-f", "o:65001",
        "-y", "0",
        "-Q", `SET NOCOUNT ON; SET XACT_ABORT ON; ${sql}`
    ], { encoding: "utf8" });

    if (result.error) {
        throw new Error(`sqlcmd did not run: ${result.error.message}`);
    }

    if (result.status !== 0) {
        throw new Error(`SQL failed: ${(result.stderr + result.stdout).trim()}`);
    }

    return result.stdout.replace(/\r?\n/g, "").trim();
}

/**
 * Reads the email settings. A setting that still has its default value has no valueId.
 */
function readSettings(options) {
    const json = runSql(options, `
SELECT
    UPPER( CONVERT( NVARCHAR( 36 ), [e].[Guid] ) ) AS [entityTypeGuid],
    [a].[Key] AS [key],
    [a].[Id] AS [attributeId],
    [av].[Id] AS [valueId],
    ISNULL( [av].[Value], [a].[DefaultValue] ) AS [value]
FROM [Attribute] AS [a]
INNER JOIN [EntityType] AS [e] ON [e].[Id] = [a].[EntityTypeId]
LEFT JOIN [AttributeValue] AS [av] ON [av].[AttributeId] = [a].[Id] AND [av].[EntityId] = 0
WHERE ISNULL( [a].[EntityTypeQualifierColumn], '' ) = ''
    AND (
        ( [e].[Guid] = '${emailMediumGuid}' AND [a].[Key] IN ( 'Active', 'TransportContainer' ) )
        OR ( [e].[Guid] = '${smtpTransportGuid}' AND [a].[Key] IN ( 'Active', 'Server', 'Port', 'UserName', 'UseSSL' ) )
    )
ORDER BY [e].[Id], [a].[Key]
FOR JSON PATH, INCLUDE_NULL_VALUES;`);

    const settings = json ? JSON.parse(json) : [];

    if (settings.length !== 7) {
        throw new Error("This database does not have the normal Rock email settings. Open the Email medium and the SMTP transport once in Rock, then try again.");
    }

    return settings;
}

/**
 * Builds the SQL that sets a value, whether or not the setting has a row yet.
 */
function buildSetSql(attributeId, value) {
    return `
IF EXISTS ( SELECT 1 FROM [AttributeValue] WHERE [AttributeId] = ${Number(attributeId)} AND [EntityId] = 0 )
    UPDATE [AttributeValue] SET [Value] = ${toSqlString(value)}, [IsPersistedValueDirty] = 1 WHERE [AttributeId] = ${Number(attributeId)} AND [EntityId] = 0;
ELSE
    INSERT INTO [AttributeValue] ( [IsSystem], [AttributeId], [EntityId], [Value], [Guid], [IsPersistedValueDirty] )
    VALUES ( 0, ${Number(attributeId)}, 0, ${toSqlString(value)}, NEWID(), 1 );`;
}

/**
 * Runs statements so that all of them apply or none do.
 */
function runTransaction(options, statements) {
    runSql(options, `BEGIN TRANSACTION; ${statements.join("\n")} COMMIT TRANSACTION;`);
}

// #endregion SQL

// #region Commands

/**
 * Determines if a SQL server name means this computer.
 */
function isLocalServer(server) {
    const host = server.replace(/^(?:tcp|np|lpc):/i, "").split(/[\\,]/)[0].trim().toLowerCase();
    return [".", "(local)", "(localdb)", "localhost", "127.0.0.1", "::1", os.hostname().toLowerCase()].includes(host);
}

/**
 * Describes the settings in a few lines. The user name is not shown.
 */
function describe(settings) {
    const get = (guid, key) => settings.find(s => s.entityTypeGuid === guid && s.key === key).value || "";
    const isSmtp = get(emailMediumGuid, "TransportContainer").toUpperCase() === smtpTransportGuid;

    return [
        `Email medium active: ${get(emailMediumGuid, "Active")}`,
        `Transport: ${isSmtp ? "SMTP" : get(emailMediumGuid, "TransportContainer") || "(none)"}`,
        `SMTP active: ${get(smtpTransportGuid, "Active")}`,
        `SMTP server: ${get(smtpTransportGuid, "Server") || "(none)"}:${get(smtpTransportGuid, "Port")}, SSL: ${get(smtpTransportGuid, "UseSSL")}`
    ].join("\n");
}

/**
 * Points the site's email at the catcher.
 */
function point(options, backupFile) {
    if (!options.database.toLowerCase().startsWith("tmp-") && options.confirmed !== options.database) {
        throw new Error(`"${options.database}" does not have a test database name. Ask the developer if it is OK to change its email settings. After they say yes, run this again with --confirmed "${options.database}".`);
    }

    if (fs.existsSync(backupFile)) {
        throw new Error(`The old settings are already saved in ${backupFile}. Run "restore" first, so that they are not lost.`);
    }

    const settings = readSettings(options);
    const newValues = {
        [emailMediumGuid]: { Active: "True", TransportContainer: smtpTransportGuid.toLowerCase() },
        // With no user name, Rock does not sign in, so the saved password is never sent.
        [smtpTransportGuid]: { Active: "True", Server: "127.0.0.1", Port: String(Number(options.port || 2525)), UserName: "", UseSSL: "False" }
    };

    fs.mkdirSync(path.dirname(backupFile), { recursive: true });
    fs.writeFileSync(backupFile, JSON.stringify({ server: options.server, database: options.database, settings }, null, 2) + "\n", { flag: "wx" });

    try {
        runTransaction(options, settings.map(s => buildSetSql(s.attributeId, newValues[s.entityTypeGuid][s.key])));
    }
    catch (error) {
        // Nothing changed, so there is nothing to put back.
        fs.unlinkSync(backupFile);
        throw error;
    }

    console.log(describe(readSettings(options)));
    console.log("\nRestart the site so that Rock reads the new settings. Run \"restore\" when you are done.");
}

/**
 * Puts the old settings back, and checks that they match.
 */
function restore(options, backupFile) {
    if (!fs.existsSync(backupFile)) {
        throw new Error(`There are no saved settings at ${backupFile}. Nothing was changed.`);
    }

    const backup = JSON.parse(fs.readFileSync(backupFile, "utf8"));

    runTransaction(options, backup.settings.map(s => s.valueId
        ? buildSetSql(s.attributeId, s.value ?? "")
        : `DELETE FROM [AttributeValue] WHERE [AttributeId] = ${Number(s.attributeId)} AND [EntityId] = 0;`));

    const current = readSettings(options);
    const different = backup.settings.filter(s => {
        const now = current.find(c => c.attributeId === s.attributeId);
        return (now.value ?? "") !== (s.value ?? "") || !!now.valueId !== !!s.valueId;
    });

    if (different.length > 0) {
        throw new Error(`These settings do not match the saved ones: ${different.map(s => s.key).join(", ")}. The saved settings are still in ${backupFile}.`);
    }

    fs.unlinkSync(backupFile);
    console.log(describe(current));
    console.log("\nThe old settings are back. Restart the site so that Rock reads them.");
}

// #endregion Commands

function main() {
    const options = parseOptions(process.argv.slice(2));
    const command = options._[0];

    if (!["show", "point", "restore"].includes(command) || typeof options.server !== "string" || typeof options.database !== "string") {
        throw new Error("Usage: node mail-settings.js show|point|restore --server <sql server> --database <name> [--port 2525] [--confirmed <name>]");
    }

    if (!isLocalServer(options.server)) {
        throw new Error(`"${options.server}" is not on this computer. This script only changes local test sites.`);
    }

    const backupFile = path.resolve(defaultOutputFolder, `mail-settings-${options.database.replace(/[^\w.-]/g, "_")}.json`);

    if (command === "show") {
        console.log(describe(readSettings(options)));
    }
    else if (command === "point") {
        point(options, backupFile);
    }
    else {
        restore(options, backupFile);
    }
}

try {
    main();
}
catch (error) {
    console.error(error.message);
    process.exitCode = 1;
}
