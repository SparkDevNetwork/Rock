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

// Takes pictures of a saved email in Chrome or Edge, at desktop and phone widths.
// This checks the layout only. It does not show what the Gmail or Outlook apps do to an email.
//
// Usage:
//   node view-in-browser.js <email folder>
//
// Saves message-desktop.png and message-phone.png in the email's folder. Needs Node 22 or later.
// Set CHROME_PATH if the browser is not in a normal place.

"use strict";

const { spawn } = require("child_process");
const fs = require("fs");
const os = require("os");
const path = require("path");
const { pathToFileURL } = require("url");

// The phone view is not "mobile", because that makes the browser lay out an email with no viewport tag
// at 980 pixels, as it does for an old website. Email apps use the width of the phone.
const views = [
    { name: "desktop", width: 1024, height: 800, deviceScaleFactor: 1, mobile: false },
    { name: "phone", width: 390, height: 844, deviceScaleFactor: 2, mobile: false }
];

// Chrome cannot save a picture much taller than this.
const maxPictureHeight = 16000;

/**
 * Finds Chrome or Edge on this computer.
 */
function findBrowser() {
    const windowsFolders = [process.env.ProgramFiles, process.env["ProgramFiles(x86)"], process.env.LOCALAPPDATA].filter(Boolean);
    const candidates = [
        process.env.CHROME_PATH,
        ...windowsFolders.map(f => path.join(f, "Google", "Chrome", "Application", "chrome.exe")),
        ...windowsFolders.map(f => path.join(f, "Microsoft", "Edge", "Application", "msedge.exe")),
        "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
        "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge",
        "/usr/bin/google-chrome",
        "/usr/bin/chromium",
        "/usr/bin/chromium-browser"
    ];
    const browser = candidates.find(c => c && fs.existsSync(c));

    if (!browser) {
        throw new Error("Chrome or Edge was not found. Set CHROME_PATH to the browser.");
    }

    return browser;
}

const wait = milliseconds => new Promise(resolve => setTimeout(resolve, milliseconds));

/**
 * Starts a hidden browser with an empty profile, and connects to its page.
 */
async function openBrowser(profileFolder) {
    const browser = spawn(findBrowser(), [
        "--headless=new",
        "--disable-gpu",
        "--no-first-run",
        "--hide-scrollbars",
        "--remote-debugging-port=0",
        `--user-data-dir=${profileFolder}`,
        "about:blank"
    ], { stdio: "ignore" });

    const portFile = path.join(profileFolder, "DevToolsActivePort");
    let page;

    for (let i = 0; i < 100 && !page; i++) {
        await wait(150);

        try {
            const port = fs.readFileSync(portFile, "utf8").split("\n")[0].trim();
            const pages = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
            page = pages.find(p => p.type === "page");
        }
        catch {
            // Intentionally ignored: the browser is still starting.
        }
    }

    if (!page) {
        browser.kill();
        throw new Error("The browser did not start.");
    }

    const socket = new WebSocket(page.webSocketDebuggerUrl);
    await new Promise((resolve, reject) => {
        socket.onopen = resolve;
        socket.onerror = () => reject(new Error("Could not connect to the browser."));
    });

    const waiting = new Map();
    let onLoad = null;
    let lastId = 0;

    socket.onmessage = event => {
        const data = JSON.parse(event.data);

        if (data.method === "Page.loadEventFired" && onLoad) {
            onLoad();
        }

        const request = waiting.get(data.id);

        if (request) {
            waiting.delete(data.id);

            if (data.error) {
                request.reject(new Error(data.error.message));
            }
            else {
                request.resolve(data.result);
            }
        }
    };

    const send = (method, params = {}) => new Promise((resolve, reject) => {
        waiting.set(++lastId, { resolve, reject });
        socket.send(JSON.stringify({ id: lastId, method, params }));
    });

    const navigate = async url => {
        const loaded = new Promise(resolve => {
            onLoad = resolve;
        });
        await send("Page.navigate", { url });
        // A picture on another site can hang, so do not wait for it forever.
        await Promise.race([loaded, wait(15000)]);
    };

    const close = async () => {
        const closed = new Promise(resolve => browser.once("exit", resolve));
        await send("Browser.close").catch(() => browser.kill());
        await Promise.race([closed, wait(5000)]);
    };

    return { send, navigate, close };
}

async function main() {
    const folder = process.argv[2];

    if (!folder || !fs.existsSync(path.join(folder, "message.html"))) {
        throw new Error("Usage: node view-in-browser.js <email folder>");
    }

    if (typeof WebSocket === "undefined") {
        throw new Error("This script needs Node 22 or later.");
    }

    const profileFolder = fs.mkdtempSync(path.join(os.tmpdir(), "email-check-"));

    try {
        const browser = await openBrowser(profileFolder);

        try {
            await browser.send("Page.enable");
            // Email apps never run scripts, so do not run them here.
            await browser.send("Emulation.setScriptExecutionDisabled", { value: true });

            for (const view of views) {
                const { name, ...metrics } = view;
                await browser.send("Emulation.setDeviceMetricsOverride", metrics);
                await browser.navigate(pathToFileURL(path.resolve(folder, "message.html")).href);

                const { cssContentSize } = await browser.send("Page.getLayoutMetrics");
                const width = Math.ceil(Math.max(cssContentSize.width, view.width));
                const height = Math.ceil(Math.min(cssContentSize.height, maxPictureHeight / view.deviceScaleFactor));
                const picture = await browser.send("Page.captureScreenshot", {
                    format: "png",
                    captureBeyondViewport: true,
                    clip: { x: 0, y: 0, width, height, scale: 1 }
                });
                const file = path.join(folder, `message-${name}.png`);

                fs.writeFileSync(file, Buffer.from(picture.data, "base64"));
                console.log(`${file} | ${view.width} wide, ${Math.ceil(cssContentSize.height)} tall`);

                if (width > view.width) {
                    console.log(`  The email is ${width} wide, so a person has to scroll sideways.`);
                }

                if (height < Math.floor(cssContentSize.height)) {
                    console.log(`  The email is too tall for one picture. The picture stops at ${height}.`);
                }
            }
        }
        finally {
            await browser.close();
        }
    }
    finally {
        fs.rmSync(profileFolder, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 });
    }
}

main().catch(error => {
    console.error(error.message);
    process.exitCode = 1;
});
