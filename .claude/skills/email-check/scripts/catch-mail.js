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

// Catches the email that a local Rock site sends, and saves it instead of delivering it.
// It only accepts mail from this computer, and it has no way to send mail on.
//
// Usage:
//   node catch-mail.js [--port 2525] [--site http://localhost:6229] [--out .email-check]
//
// Run it in the background, and stop the process when you are done. It prints one line per email.
// See save-email.js for the files it saves.

"use strict";

const fs = require("fs");
const net = require("net");
const path = require("path");
const { defaultOutputFolder, parseOptions, saveEmail, summarize } = require("./save-email.js");

const defaultPort = 2525;
const daysToKeep = 7;

/**
 * Deletes saved emails that are more than a week old, because they can hold personal details.
 * Only folders that save-email.js made are touched.
 */
function deleteOldEmails(outputFolder) {
    if (!fs.existsSync(outputFolder)) {
        return;
    }

    const oldest = Date.now() - daysToKeep * 24 * 60 * 60 * 1000;

    for (const name of fs.readdirSync(outputFolder)) {
        const file = path.join(outputFolder, name, "message.eml");
        const isSavedEmail = /^\d{8}-\d{6}-\d{3,}$/.test(name) && fs.existsSync(file);

        if (isSavedEmail && fs.statSync(file).mtimeMs < oldest) {
            fs.rmSync(path.join(outputFolder, name), { recursive: true });
        }
    }
}

/**
 * Gets the address from a MAIL FROM or RCPT TO line.
 */
function getAddress(line) {
    const match = line.match(/<([^>]*)>/);
    return match ? match[1] : line.slice(line.indexOf(":") + 1).trim();
}

/**
 * Talks to one mail client, using the small part of SMTP that Rock needs.
 */
function handleConnection(socket, options) {
    let buffer = "";
    let isReadingMessage = false;
    let messageLines = [];
    let envelope = { from: "", to: [] };

    const reply = text => socket.write(`${text}\r\n`);

    const finishMessage = () => {
        const raw = messageLines.join("\r\n") + "\r\n";
        const messageEnvelope = envelope;

        isReadingMessage = false;
        messageLines = [];
        envelope = { from: "", to: [] };

        // Reply right away, so that reading pictures from the site does not hold up its sending.
        reply("250 Saved");

        saveEmail(raw, { ...options, envelope: messageEnvelope })
            .then(({ folder, email }) => console.log(summarize(folder, email)))
            .catch(error => console.error(`An email was not fully saved: ${error.stack}`));
    };

    const handleCommand = line => {
        switch (line.slice(0, 4).toUpperCase()) {
            case "EHLO":
                reply("250-email-check\r\n250 8BITMIME");
                break;

            case "MAIL":
                envelope = { from: getAddress(line), to: [] };
                reply("250 OK");
                break;

            case "RCPT":
                envelope.to.push(getAddress(line));
                reply("250 OK");
                break;

            case "DATA":
                isReadingMessage = true;
                reply("354 Send the message");
                break;

            case "RSET":
                envelope = { from: "", to: [] };
                reply("250 OK");
                break;

            case "HELO":
            case "NOOP":
                reply("250 OK");
                break;

            case "QUIT":
                reply("221 Bye");
                socket.end();
                break;

            default:
                reply("502 Not supported");
        }
    };

    const handleLine = line => {
        if (!isReadingMessage) {
            handleCommand(line);
        }
        else if (line === ".") {
            finishMessage();
        }
        else {
            // SMTP adds a dot to a line that starts with one.
            messageLines.push(line.startsWith(".") ? line.slice(1) : line);
        }
    };

    socket.setEncoding("latin1");
    socket.on("error", () => {
        // Intentionally ignored: a client that drops the connection does not affect the other emails.
    });
    socket.on("data", data => {
        const lines = (buffer + data).split("\r\n");
        buffer = lines.pop();
        lines.forEach(handleLine);
    });

    reply("220 email-check");
}

function main() {
    const options = parseOptions(process.argv.slice(2));
    const port = Number(options.port || defaultPort);

    options.out = path.resolve(options.out || defaultOutputFolder);
    deleteOldEmails(options.out);

    const server = net.createServer(socket => handleConnection(socket, options));

    server.on("error", error => {
        console.error(error.code === "EADDRINUSE" ? `Port ${port} is in use. Pick another one with --port.` : error.message);
        process.exitCode = 1;
    });

    server.listen(port, "127.0.0.1", () => {
        console.log(`Catching mail on 127.0.0.1:${port}. Saving to ${options.out}`);

        if (!options.site) {
            console.log("No --site was given, so pictures stored in Rock are not built in.");
        }
    });
}

main();
