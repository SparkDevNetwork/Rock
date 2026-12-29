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

// Turns one email (.eml) into files an agent or a person can check.
//
// Usage:
//   node save-email.js <file.eml> [--site <url>] [--out <folder>]
//   node save-email.js list [--out <folder>] [--to <text>] [--subject <text>] [--problems]
//
// Each email gets its own folder (default: .email-check/<id>) with:
//   message.eml                   Exactly what was sent. Never changed.
//   message.json                  Addresses, subject, links, images, HTML, plain text, and problems.
//   message.html                  The HTML with its pictures built in. Opens in any browser.
//   message-embedded-images.eml   The email with its pictures built in. Opens without the site.
//
// --site is the address of the running Rock site. Pictures stored in Rock are read only from there.
// Links are never requested, because an unsubscribe link can work on the first request.

"use strict";

const crypto = require("crypto");
const fs = require("fs");
const path = require("path");

const defaultOutputFolder = ".email-check";

// Gmail cuts off the HTML after about this many bytes.
const gmailClipBytes = 102 * 1024;

const imageTimeoutMilliseconds = 20000;
const maxCachedImages = 50;

// Paths that Rock itself serves. An email uses the public address of the organization for these,
// and on a test site that address does not point at the test site.
const rockImagePathPattern = /^\/(?:(?:GetImage|GetFile|GetAvatar|GetAsset|GetQRCode)\.ashx|Assets\/|Content\/|Themes\/|Styles\/)/i;

const tagPattern = /<(a|area|img)\b((?:[^>"']|"[^"]*"|'[^']*')*)>/gi;
const imageUrlPattern = /(<img\b(?:[^>"']|"[^"]*"|'[^']*')*?\ssrc\s*=\s*|\sbackground\s*=\s*)("[^"]*"|'[^']*')/gi;
const cssImageUrlPattern = /url\(\s*(&quot;|["']?)([^"')]+?)\1\s*\)/gi;

// One send often goes to many people, and every copy has the same pictures.
const imageCache = new Map();

// #region Reading MIME

/**
 * Splits raw MIME text into its header text and its body.
 */
function splitHeaderAndBody(raw) {
    const gap = raw.match(/\r?\n\r?\n/);

    if (!gap) {
        return { headerText: raw, body: "" };
    }

    return { headerText: raw.slice(0, gap.index), body: raw.slice(gap.index + gap[0].length) };
}

/**
 * Decodes bytes with a named character set, and falls back to UTF-8 when the name is unknown.
 */
function decodeBytes(bytes, charset) {
    try {
        return new TextDecoder(charset || "utf-8").decode(bytes);
    }
    catch {
        return new TextDecoder("utf-8").decode(bytes);
    }
}

/**
 * Decodes quoted-printable text to bytes.
 */
function decodeQuotedPrintable(text) {
    const joined = text.replace(/[ \t]+(?=\r?$)/gm, "").replace(/=\r?\n/g, "");
    return Buffer.from(joined.replace(/=([0-9A-Fa-f]{2})/g, (_, hex) => String.fromCharCode(parseInt(hex, 16))), "latin1");
}

/**
 * Decodes one encoded word, such as =?utf-8?Q?Caf=C3=A9?=, to its character set and bytes.
 */
function decodeEncodedWord(charset, encoding, text) {
    const bytes = encoding.toLowerCase() === "b"
        ? Buffer.from(text, "base64")
        : Buffer.from(text.replace(/_/g, " ").replace(/=([0-9A-Fa-f]{2})/g, (_, hex) => String.fromCharCode(parseInt(hex, 16))), "latin1");

    return { charset: charset.split("*")[0].toLowerCase(), bytes };
}

/**
 * Decodes the encoded words in a header. A character can be split across two words, so neighbors
 * with the same character set are joined as bytes before they are decoded.
 */
function decodeHeaderValue(value) {
    const text = value.replace(/\r?\n(?=[ \t])/g, "").replace(/(\?=)\s+(?==\?)/g, "$1");

    return text.replace(/(?:=\?[^?\s]+\?[BbQq]\?[^?]*\?=)+/g, run => {
        const words = [...run.matchAll(/=\?([^?\s]+)\?([BbQq])\?([^?]*)\?=/g)].map(m => decodeEncodedWord(m[1], m[2], m[3]));
        let result = "";

        for (let i = 0; i < words.length;) {
            const charset = words[i].charset;
            const group = [];

            while (i < words.length && words[i].charset === charset) {
                group.push(words[i++].bytes);
            }

            result += decodeBytes(Buffer.concat(group), charset);
        }

        return result;
    });
}

/**
 * Reads header text into a list, in the order the headers were sent.
 */
function parseHeaders(headerText) {
    return (headerText.match(/^[^\s:]+:.*(?:\r?\n[ \t].*)*/gm) || []).map(raw => {
        const colon = raw.indexOf(":");
        // Bytes above 127 are UTF-8 when a sender skips the encoded word format.
        const value = decodeBytes(Buffer.from(raw.slice(colon + 1), "latin1"), "utf-8");
        return { name: raw.slice(0, colon), value: decodeHeaderValue(value).trim(), raw: raw.replace(/\r$/, "") };
    });
}

/**
 * Gets a header's value, or an empty string.
 */
function getHeader(headers, name) {
    const header = headers.find(h => h.name.toLowerCase() === name.toLowerCase());
    return header ? header.value : "";
}

/**
 * Gets a parameter from a header value, such as the boundary of a Content-Type.
 */
function getParameter(value, name) {
    const match = value.match(new RegExp(`;\\s*${name}(?:\\*0)?\\*?\\s*=\\s*(?:"([^"]*)"|([^;\\s]+))`, "i"));

    if (!match) {
        return "";
    }

    const text = match[1] ?? match[2];
    const extended = text.match(/^[\w-]+'[^']*'(.*)$/);

    try {
        return extended ? decodeURIComponent(extended[1]) : text;
    }
    catch {
        return text;
    }
}

/**
 * Reads a MIME part and everything inside it.
 */
function parsePart(raw) {
    const { headerText, body } = splitHeaderAndBody(raw);
    const headers = parseHeaders(headerText);
    const contentTypeHeader = getHeader(headers, "Content-Type") || "text/plain";
    const disposition = getHeader(headers, "Content-Disposition");
    const boundary = getParameter(contentTypeHeader, "boundary");
    const part = {
        raw,
        headers,
        contentType: contentTypeHeader.split(";")[0].trim().toLowerCase(),
        charset: getParameter(contentTypeHeader, "charset"),
        fileName: getParameter(disposition, "filename") || getParameter(contentTypeHeader, "name"),
        contentId: getHeader(headers, "Content-ID").replace(/^<|>$/g, ""),
        isAttachment: /^attachment/i.test(disposition),
        parts: []
    };

    if (part.contentType.startsWith("multipart/") && boundary) {
        // The first piece is the text before the first boundary, and the piece after the closing
        // boundary starts with "--". Neither one is a part.
        const pieces = ("\r\n" + body).split("\r\n--" + boundary);

        for (const piece of pieces.slice(1)) {
            if (piece.startsWith("--")) {
                break;
            }

            part.parts.push(parsePart(piece.replace(/^[ \t]*\r\n/, "")));
        }

        return part;
    }

    const encoding = getHeader(headers, "Content-Transfer-Encoding").toLowerCase();

    if (encoding === "base64") {
        part.bytes = Buffer.from(body, "base64");
    }
    else if (encoding === "quoted-printable") {
        part.bytes = decodeQuotedPrintable(body);
    }
    else {
        part.bytes = Buffer.from(body, "latin1");
    }

    return part;
}

/**
 * Lists every part that holds content, at any depth.
 */
function flattenParts(part) {
    if (part.parts.length > 0) {
        return part.parts.flatMap(flattenParts);
    }

    return part.bytes ? [part] : [];
}

// #endregion Reading MIME

// #region Reading HTML

/**
 * Decodes the HTML entities that show up in addresses and attribute values.
 */
function decodeEntities(text) {
    const named = { amp: "&", quot: "\"", apos: "'", lt: "<", gt: ">", nbsp: " " };

    return text.replace(/&(?:#x([0-9a-f]+)|#(\d+)|(amp|quot|apos|lt|gt|nbsp));/gi, (all, hex, decimal, name) => {
        if (name) {
            return named[name.toLowerCase()];
        }

        const code = parseInt(hex || decimal, hex ? 16 : 10);
        return code <= 0x10FFFF ? String.fromCodePoint(code) : all;
    });
}

/**
 * Removes HTML comments. This also removes content that only Outlook reads.
 */
function removeComments(html) {
    return html.replace(/<!--[\s\S]*?-->/g, "");
}

/**
 * Reads the attributes of a tag. An attribute that is missing is undefined.
 */
function parseAttributes(text) {
    const attributes = {};

    for (const match of text.matchAll(/([^\s=/"'>]+)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+)))?/g)) {
        attributes[match[1].toLowerCase()] ??= decodeEntities(match[2] ?? match[3] ?? match[4] ?? "");
    }

    return attributes;
}

/**
 * Gets the text a person would read, with tags removed.
 */
function toText(html) {
    const body = removeComments(html).replace(/<(style|script|head)\b[\s\S]*?<\/\1>/gi, " ");
    return decodeEntities(body.replace(/<[^>]+>/g, " ")).replace(/\s+/g, " ").trim();
}

/**
 * Lists the links and images in the HTML.
 */
function readHtml(html) {
    const markup = removeComments(html);
    const links = [];
    const images = [];

    for (const match of markup.matchAll(tagPattern)) {
        const attributes = parseAttributes(match[2]);

        if (match[1].toLowerCase() === "img") {
            images.push({ src: attributes.src ?? "", alt: attributes.alt ?? null, width: attributes.width ?? null, height: attributes.height ?? null });
            continue;
        }

        // An anchor with a name or an id and no href is a place to jump to, not a link.
        const isJumpTarget = attributes.href === undefined && (attributes.name !== undefined || attributes.id !== undefined);

        if (isJumpTarget) {
            continue;
        }

        const rest = markup.slice(match.index + match[0].length);
        const inner = rest.slice(0, Math.max(rest.search(/<\/a\s*>/i), 0));
        const innerImage = inner.match(/<img\b((?:[^>"']|"[^"]*"|'[^']*')*)>/i);
        const text = toText(inner) || (innerImage && parseAttributes(innerImage[1]).alt) || "";

        links.push({ href: attributes.href ?? "", text });
    }

    return { links, images };
}

// #endregion Reading HTML

// #region Pictures

/**
 * Finds where to read a picture from. Returns null for a picture that should stay a link.
 */
function getImageAddress(source, site) {
    if (!site || /^(?:data|cid):/i.test(source)) {
        return null;
    }

    const siteAddress = new URL(site);
    let address;

    try {
        address = new URL(source, siteAddress);
    }
    catch {
        return null;
    }

    // Only the test site is asked for pictures. A request to another site could count as an open.
    const isServedByRock = address.host === siteAddress.host || rockImagePathPattern.test(address.pathname);

    return isServedByRock ? new URL(address.pathname + address.search, siteAddress).href : null;
}

/**
 * Reads one picture from the test site.
 */
async function fetchImage(address) {
    try {
        const response = await fetch(address, { signal: AbortSignal.timeout(imageTimeoutMilliseconds) });
        const contentType = (response.headers.get("content-type") || "").split(";")[0].trim().toLowerCase();

        if (!response.ok) {
            return { error: `HTTP ${response.status}` };
        }

        if (!contentType.startsWith("image/")) {
            return { error: `the site returned ${contentType || "no content type"}, not a picture` };
        }

        return { contentType, bytes: Buffer.from(await response.arrayBuffer()) };
    }
    catch (error) {
        return { error: error.cause?.code || error.message };
    }
}

/**
 * Reads one picture from the test site, and reuses it for the other copies of the same email.
 */
async function getImage(address) {
    if (!imageCache.has(address)) {
        if (imageCache.size >= maxCachedImages) {
            imageCache.clear();
        }

        imageCache.set(address, fetchImage(address));
    }

    const image = await imageCache.get(address);

    // Try again next time, because the picture or the site may be fixed by then.
    if (image.error) {
        imageCache.delete(address);
    }

    return image;
}

/**
 * Replaces each picture address in the HTML. The callback returns the new address, or null to keep it.
 */
function replaceImageUrls(html, getReplacement) {
    return html
        .replace(imageUrlPattern, (all, start, quoted) => {
            const replacement = getReplacement(decodeEntities(quoted.slice(1, -1)).trim());
            return replacement ? `${start}"${replacement}"` : all;
        })
        .replace(cssImageUrlPattern, (all, _quote, source) => {
            const replacement = getReplacement(decodeEntities(source).trim());
            return replacement ? `url(${replacement})` : all;
        });
}

/**
 * Reads every picture in the HTML that can be built in. Returns a map of source to picture.
 */
async function loadImages(html, parts, site) {
    const sources = new Set();

    replaceImageUrls(html, source => {
        sources.add(source);
        return null;
    });

    const images = new Map();

    await Promise.all([...sources].map(async source => {
        if (/^cid:/i.test(source)) {
            const part = parts.find(p => p.contentId && p.contentId === source.slice(4));
            images.set(source, part ? { contentType: part.contentType, bytes: part.bytes } : { error: "no attached picture has this id" });
            return;
        }

        const address = getImageAddress(source, site);

        if (address) {
            images.set(source, await getImage(address));
        }
    }));

    return images;
}

// #endregion Pictures

// #region Checks

/**
 * Gets the host name of a web address, or null when the address is not valid.
 */
function getHost(address) {
    try {
        return new URL(address.trim()).hostname;
    }
    catch {
        return null;
    }
}

/**
 * Finds common problems. Each one has a code, a level, a plain message, and what was found.
 */
function findProblems(email, imageErrors) {
    const problems = [];
    const add = (code, level, message, found = []) => problems.push({ code, level, message, found: [...new Set(found)].slice(0, 10) });
    const addWhenFound = (code, level, message, found) => {
        if (found && found.length > 0) {
            add(code, level, message, found);
        }
    };

    const allText = [email.subject, removeComments(email.html), email.plainText].join("\n");

    addWhenFound("lava-not-resolved", "error", "Lava or a placeholder was sent as plain text.",
        allText.match(/\{\{[^}]{0,120}\}{0,2}|\{%[^%]{0,120}(?:%\})?|\[\[\s*\w+\s*\]\]/g));
    addWhenFound("lava-error", "error", "The email contains a Lava error message.",
        allText.match(/(?:Lava|Liquid)(?: Processing)? error:[^<\r\n]{0,160}/gi));

    if (!email.subject.trim()) {
        add("subject-missing", "error", "The subject is empty.");
    }

    const describe = links => links.map(l => `${l.href || "(no address)"}${l.text ? ` [${l.text.slice(0, 60)}]` : ""}`);
    const isEmpty = link => !link.href.trim() || /^(?:#|javascript:)/i.test(link.href.trim());
    const isLava = link => /\{\{|\{%/.test(link.href);
    const otherLinks = email.links.filter(l => !isEmpty(l) && !isLava(l));
    const webLinks = otherLinks.filter(l => /^https?:/i.test(l.href.trim()));

    addWhenFound("link-empty", "error", "A link goes nowhere.", describe(email.links.filter(isEmpty)));
    addWhenFound("link-relative", "error", "A link has no website address, so it fails in an email.",
        describe(otherLinks.filter(l => !/^[a-z][a-z0-9+.-]*:/i.test(l.href.trim()))));
    addWhenFound("link-not-valid", "error", "A link address is not valid.",
        describe(webLinks.filter(l => getHost(l.href) === null)));
    addWhenFound("link-localhost", "warning", "A link points at this computer. This can be normal on a test site.",
        describe(webLinks.filter(l => /^(?:localhost$|127\.|\[::1\])/.test(getHost(l.href) || ""))));
    addWhenFound("link-sample-address", "warning", "A link uses a sample address. This can be normal on a test site.",
        describe(webLinks.filter(l => /(?:^|\.)(?:example\.(?:com|org|net)|organization\.com)$/i.test(getHost(l.href) || ""))));

    addWhenFound("image-no-alt", "warning", "An image has no alt text. Use an empty alt only for decoration.",
        email.images.filter(i => i.alt === null).map(i => i.src));
    addWhenFound("image-no-source", "error", "An image has no address.",
        email.images.filter(i => !i.src.trim()).map(i => `alt: ${i.alt}`));
    addWhenFound("image-not-loaded", "error", "An image could not be read.", imageErrors);

    if (email.html && !email.plainText) {
        add("plain-text-missing", "warning", "There is no plain text version.");
    }
    else if (/you cannot view the contents of this email as it contains formatting/i.test(email.plainText.replace(/\s+/g, " "))) {
        add("plain-text-is-default", "info", "The plain text version is only Rock's default notice, not the content of the email.");
    }

    if (email.isBulk && !email.links.some(l => /unsubscribe/i.test(`${l.href} ${l.text}`))) {
        add("unsubscribe-missing", "error", "This is a bulk email with no unsubscribe link.");
    }

    if (email.htmlBytes > gmailClipBytes) {
        add("html-too-large", "warning", "The HTML is over 102 KB, so Gmail cuts it off.", [`${Math.round(email.htmlBytes / 1024)} KB`]);
    }

    return problems;
}

// #endregion Checks

// #region Writing files

/**
 * Formats bytes as base64 in lines of 76 characters.
 */
function toBase64Lines(bytes) {
    return bytes.toString("base64").replace(/.{76}(?=.)/g, "$&\r\n");
}

/**
 * Builds a multipart section from parts that are already raw MIME text.
 */
function buildMultipart(subtype, parts) {
    const boundary = `email-check-${crypto.randomUUID()}`;
    const sections = parts.map(p => `--${boundary}\r\n${p.replace(/\r\n$/, "")}\r\n`).join("");

    return `Content-Type: multipart/${subtype}; boundary="${boundary}"\r\n\r\n${sections}--${boundary}--\r\n`;
}

/**
 * Determines if a part is a picture that the HTML shows, rather than an attachment.
 */
function isInlinePicture(part, html) {
    return !!part.contentId && html.includes(`cid:${part.contentId}`);
}

/**
 * Builds the copy of the email that carries its own pictures. The headers stay as they were sent.
 */
function buildEmbeddedEmail(root, html, htmlPart, plainPart, images) {
    const pictures = [];
    const contentIds = new Map();
    const newHtml = replaceImageUrls(html, source => {
        const image = images.get(source);

        if (!image?.bytes) {
            return null;
        }

        if (!contentIds.has(source)) {
            const name = `image${contentIds.size + 1}`;
            const fileName = `${name}.${image.contentType.split("/")[1].replace(/\W.*$/, "")}`;

            contentIds.set(source, `${name}@email-check`);
            pictures.push([
                `Content-Type: ${image.contentType}; name="${fileName}"`,
                "Content-Transfer-Encoding: base64",
                `Content-ID: <${name}@email-check>`,
                `Content-Disposition: inline; filename="${fileName}"`,
                "",
                toBase64Lines(image.bytes)
            ].join("\r\n"));
        }

        return `cid:${contentIds.get(source)}`;
    });

    let content = `Content-Type: text/html; charset=utf-8\r\nContent-Transfer-Encoding: base64\r\n\r\n${toBase64Lines(Buffer.from(newHtml, "utf8"))}\r\n`;

    if (pictures.length > 0) {
        content = buildMultipart("related", [content, ...pictures]);
    }

    if (plainPart) {
        content = buildMultipart("alternative", [plainPart.raw, content]);
    }

    const attachments = flattenParts(root).filter(p => p !== htmlPart && p !== plainPart && !isInlinePicture(p, html));

    if (attachments.length > 0) {
        content = buildMultipart("mixed", [content, ...attachments.map(p => p.raw)]);
    }

    const headers = root.headers.filter(h => !/^(?:MIME-Version|Content-.*)$/i.test(h.name)).map(h => h.raw);

    return [...headers, "MIME-Version: 1.0", content].join("\r\n");
}

/**
 * Builds the HTML with its pictures inside it. An email with only plain text becomes a simple page.
 */
function buildViewableHtml(html, plainText, images) {
    if (!html) {
        const text = plainText.replace(/&/g, "&amp;").replace(/</g, "&lt;");
        return `<!DOCTYPE html><html><head><meta charset="utf-8"></head><body><pre style="white-space: pre-wrap;">${text}</pre></body></html>`;
    }

    return replaceImageUrls(html, source => {
        const image = images.get(source);
        return image?.bytes ? `data:${image.contentType};base64,${image.bytes.toString("base64")}` : null;
    });
}

/**
 * Creates a new folder for one email. The name never uses text from the email.
 */
function createEmailFolder(outputFolder) {
    const pad = (value, length = 2) => String(value).padStart(length, "0");
    const now = new Date();
    const date = `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}`;
    const time = `${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`;

    fs.mkdirSync(outputFolder, { recursive: true });

    for (let number = 1; ; number++) {
        const id = `${date}-${time}-${pad(number, 3)}`;
        const folder = path.join(outputFolder, id);

        try {
            fs.mkdirSync(folder);
            return { id, folder };
        }
        catch (error) {
            if (error.code !== "EEXIST") {
                throw error;
            }
        }
    }
}

/**
 * Saves one email in every format and returns its record.
 *
 * raw is the email as a latin1 string, so that each character is one byte.
 * options.envelope holds the addresses the mail server was given, which include any Bcc.
 */
async function saveEmail(raw, options = {}) {
    const { id, folder } = createEmailFolder(options.out || defaultOutputFolder);

    // Write this first, so the email is kept even if a later step fails.
    fs.writeFileSync(path.join(folder, "message.eml"), raw, "latin1");

    const root = parsePart(raw);
    const parts = flattenParts(root);
    const htmlPart = parts.find(p => p.contentType === "text/html" && !p.isAttachment);
    const plainPart = parts.find(p => p.contentType === "text/plain" && !p.isAttachment);
    const html = htmlPart ? decodeBytes(htmlPart.bytes, htmlPart.charset) : "";
    const plainText = plainPart ? decodeBytes(plainPart.bytes, plainPart.charset).trim() : "";
    const images = await loadImages(html, parts, options.site);
    const header = name => getHeader(root.headers, name);

    const email = {
        id,
        savedAt: new Date().toISOString(),
        subject: header("Subject"),
        from: header("From"),
        replyTo: header("Reply-To"),
        to: header("To"),
        cc: header("Cc"),
        envelope: options.envelope || null,
        communicationRecipientGuid: header("communication_recipient_guid") || null,
        // Rock adds this header to bulk email.
        isBulk: !!header("List-Unsubscribe"),
        htmlBytes: htmlPart ? htmlPart.bytes.length : 0,
        problems: [],
        attachments: parts
            .filter(p => p !== htmlPart && p !== plainPart && !isInlinePicture(p, html))
            .map(p => ({ fileName: p.fileName, contentType: p.contentType, bytes: p.bytes.length })),
        ...readHtml(html),
        headers: root.headers.map(h => ({ name: h.name, value: h.value })),
        plainText,
        html
    };

    const imageErrors = [...images].filter(([, image]) => image.error).map(([source, image]) => `${source} (${image.error})`);
    email.problems = findProblems(email, imageErrors);

    const embeddedEmail = htmlPart ? buildEmbeddedEmail(root, html, htmlPart, plainPart, images) : raw;

    // The byte order mark tells a browser that the file is UTF-8, even when the HTML does not say so.
    fs.writeFileSync(path.join(folder, "message.html"), "\uFEFF" + buildViewableHtml(html, plainText, images));
    fs.writeFileSync(path.join(folder, "message-embedded-images.eml"), embeddedEmail, "latin1");

    // Write this last. When it exists, every other file is ready.
    fs.writeFileSync(path.join(folder, "message.json"), JSON.stringify(email, null, 2) + "\n");

    return { folder, email };
}

// #endregion Writing files

// #region Command line

/**
 * Builds the one-line summary that the scripts print for an email.
 */
function summarize(folder, email) {
    const recipients = email.envelope?.to?.join(", ") || email.to;
    const problems = email.problems.filter(p => p.level !== "info").map(p => p.code);

    return [folder, recipients, email.subject || "(no subject)", problems.join(", ") || "no problems"].join(" | ");
}

/**
 * Reads options such as "--site http://localhost:6229" from the command line.
 */
function parseOptions(args) {
    const options = { _: [] };

    for (let i = 0; i < args.length; i++) {
        if (!args[i].startsWith("--")) {
            options._.push(args[i]);
        }
        else if (args[i + 1] === undefined || args[i + 1].startsWith("--")) {
            options[args[i].slice(2)] = true;
        }
        else {
            options[args[i].slice(2)] = args[++i];
        }
    }

    return options;
}

/**
 * Lists the saved emails, newest first.
 */
function listEmails(options) {
    const outputFolder = options.out || defaultOutputFolder;
    const isMatch = (value, text) => !text || value.toLowerCase().includes(String(text).toLowerCase());
    const ids = fs.existsSync(outputFolder) ? fs.readdirSync(outputFolder).sort().reverse() : [];

    for (const id of ids) {
        const folder = path.join(outputFolder, id);
        const file = path.join(folder, "message.json");

        if (!fs.existsSync(file)) {
            continue;
        }

        const email = JSON.parse(fs.readFileSync(file, "utf8"));
        const recipients = [email.to, email.cc, ...(email.envelope?.to || [])].join(" ");
        const hasProblems = email.problems.some(p => p.level !== "info");

        if (isMatch(recipients, options.to) && isMatch(email.subject, options.subject) && (!options.problems || hasProblems)) {
            console.log(summarize(folder, email));
        }
    }
}

async function main() {
    const options = parseOptions(process.argv.slice(2));

    if (options._[0] === "list") {
        listEmails(options);
        return;
    }

    if (options._.length !== 1) {
        throw new Error("Usage: node save-email.js <file.eml> [--site <url>] [--out <folder>]\n       node save-email.js list [--to <text>] [--subject <text>] [--problems]");
    }

    const { folder, email } = await saveEmail(fs.readFileSync(options._[0], "latin1"), options);
    console.log(summarize(folder, email));
}

if (require.main === module) {
    main().catch(error => {
        console.error(error.message);
        process.exitCode = 1;
    });
}

// #endregion Command line

module.exports = { defaultOutputFolder, parseOptions, saveEmail, summarize };
