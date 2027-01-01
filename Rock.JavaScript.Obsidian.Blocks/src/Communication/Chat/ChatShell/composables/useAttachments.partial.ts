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
// A message's files. Each file goes to the platform's storage before the message is sent: the
// platform first records the upload for the person and the room (begin), then the browser sends
// the bytes straight to Storage under the key begin answered, so no file passes through any
// server of ours. The send names the uploads, and the platform checks each against what begin
// recorded. Files wait in a tray per place a composer types into, uploading as they are picked,
// so the send itself never waits on bytes. Photos are always drawn again before they go, which
// is what strips their location, since a photo straight from a phone carries it. A video or a
// recording has its own such fields blanked in hiddenDetails.partial; every other file goes as it is.
//
// Reading a file needs a link the platform signs for the person, which it does only while they
// can read the message. The platform picks how long a link lasts, five minutes, so a link minted
// before a ban stops working soon after it; links are kept by file, and the files of every row on
// screen are signed again a minute before the end the platform answered, as many as go in a call.
//
// This lives apart from the sender because its lifetime is not a send's: a tray outlives the
// sends that take from it, and links outlive both.
import { InjectionKey, markRaw, nextTick, reactive, ref } from "vue";
import { failedWords, failureWords, finalWords, isConnectionCause } from "../errors.partial";
import { withoutHiddenDetails } from "../hiddenDetails.partial";
import { CallResult, PlatformCall } from "../platformCall.partial";
import { quoteGone, quoteWords } from "../heldMessage.partial";
import { AttachmentItem, ChatError, FailureWords, FileItem, GifItem, GifResult, isFileItem, PersonRow, QuotedMessage } from "../types.partial";
import { PageEventTargets } from "./useMarkRead.partial";
import { AttachmentTypes, PlatformLimits } from "./useSession.partial";
import { termsNeededCode } from "./useTerms.partial";

/* eslint-disable @typescript-eslint/naming-convention */
/** The platform's limits on files, as the token exchange answers them. */
export type AttachmentLimits = Pick<PlatformLimits, "attachment_max_bytes" | "attachment_max_files"> & AttachmentTypes;
/* eslint-enable @typescript-eslint/naming-convention */

/**
 * How a message of files or a GIF alone reads where only text is drawn: a quote, a list. The
 * platform's previews say the same, and the wire contract carries these words so the two cannot
 * drift; {count} and {name} are filled in. A GIF is the one word, never its title.
 */
export const attachmentPreviewWords = {
    photo: "Photo",
    photos: "{count} photos",
    file: "File: {name}",
    files: "{count} files",
    gif: "GIF",

    // a forward with no note of its own, which the platform's previews and push say the same way
    forward: "Forwarded a message"
};

/** Why a GIF and files cannot wait together: a message carries one or the other. */
const gifAloneNotice = "A GIF is sent on its own. Send it or remove it to add files.";
const filesAloneNotice = "A GIF is sent on its own. Send the files or remove them to add a GIF.";

/** Why no file goes in beside a chosen time: a scheduled message carries words alone. */
export const timedFilesNotice = "Clear the time to add a file.";

/** The bucket every chat file lives in. */
const bucket = "chat-attachments";

/** The platform's function that signs links, and how long before a link's end it is asked again. */
const signFunction = "chat-sign-attachment";
const linkRenewMs = 60 * 1000;

/** How long after a signing that failed as a whole its files are asked again. */
const linkRetryMs = 15 * 1000;

/** The most keys the platform signs in one call. */
const signBatch = 50;

/** A photo's longest side once drawn again, and the JPEG quality it is drawn at. */
const maxPhotoSide = 2048;
const photoQuality = 0.82;

/**
 * A photo's blurred preview: drawn within 16 pixels on its longest side, about 600 bytes as a
 * data URL (an estimate), and always under the platform's cap of 1,024 characters: one at the cap
 * refuses the whole upload, so it is left out instead. Its quality hardly shows once blurred.
 */
const previewSide = 16;
const previewQuality = 0.6;

/** A jpeg's own quality: its tables alone take most of the cap, so what the picture adds is kept small. */
const jpegPreviewQuality = 0.3;
const previewCap = 1024;

/** The one form a stored preview may take: a webp or jpeg as base64, never a link or an SVG. */
const previewForm = /^data:image\/(?:webp|jpeg);base64,[A-Za-z0-9+/]+={0,2}$/;

/**
 * Begin's record of an upload lasts two hours; a retry after most of that begins again rather
 * than sending to a key the platform may no longer take.
 */
const beginLifetimeMs = 110 * 60 * 1000;

/**
 * How long an upload's bytes may stop moving, or Storage stay silent after the last one, before
 * the upload is stopped, an estimate: a slow phone still moves bytes well inside it.
 */
const uploadStallMs = 30_000;

/**
 * The type each extension declares. The browser's own type is not trusted for these: Windows
 * with Excel reports a CSV as Excel's, Windows reports a zip under a type of its own that the
 * platform does not list, and a phone's HEIC photo often reports nothing. A .md or .log file is
 * plain text, which the platform saves under its own name.
 */
const extensionTypes: Record<string, string> = {
    jpg: "image/jpeg",
    jpeg: "image/jpeg",
    png: "image/png",
    gif: "image/gif",
    webp: "image/webp",
    heic: "image/heic",
    heif: "image/heic",
    pdf: "application/pdf",
    txt: "text/plain",
    md: "text/plain",
    log: "text/plain",
    csv: "text/csv",
    xls: "application/vnd.ms-excel",
    zip: "application/zip",
    webm: "video/webm",
    docx: "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
    xlsx: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    pptx: "application/vnd.openxmlformats-officedocument.presentationml.presentation",
    mp4: "video/mp4",
    mov: "video/quicktime",
    mp3: "audio/mpeg",
    m4a: "audio/mp4"
};

/** The photo types drawn again before they go, and what each becomes. A GIF goes as it is. */
const redrawnTypes: Record<string, { type: string, extension: string }> = {
    "image/jpeg": { type: "image/jpeg", extension: "jpg" },
    "image/webp": { type: "image/jpeg", extension: "jpg" },
    "image/heic": { type: "image/jpeg", extension: "jpg" },
    "image/png": { type: "image/png", extension: "png" }
};

const typeRefused = "This type of file can't be sent.";
const fileEmpty = "This file is empty.";
const photoUnreadable = "This photo can't be read in this browser. Save it as a JPEG and attach it again.";

// #region Words

/**
 * The words a message of files alone reads as.
 *
 * @param items The message's files, or nothing.
 *
 * @returns The words, or an empty string for no files.
 */
export function attachmentsPreview(items: AttachmentItem[] | null | undefined): string {
    if (!items || items.length === 0) {
        return "";
    }

    if (items[0].kind === "gif") {
        return attachmentPreviewWords.gif;
    }

    if (items.every(item => item.kind === "image")) {
        return items.length === 1 ? attachmentPreviewWords.photo : attachmentPreviewWords.photos.replace("{count}", String(items.length));
    }

    return items.length === 1
        ? attachmentPreviewWords.file.replace("{name}", isFileItem(items[0]) ? items[0].name : "")
        : attachmentPreviewWords.files.replace("{count}", String(items.length));
}

/**
 * A quoted message as the one line every quote draws: the composer's strip, the quote over a
 * message and the forward dialog's original. For one that is gone, the sentence that says so. Else
 * its words as its body draws them, its files, or the forward's words, in the order the platform's
 * previews read a message.
 *
 * @param message The quoted message as held or as the platform sends it.
 *
 * @returns The line.
 */
export function quoteLine(message: Pick<QuotedMessage, "body" | "pieces" | "attachments" | "deleted_at" | "visibility" | "blocked">): string {
    // A message withdrawn has no words or files either, so it is told from a forward first.
    const gone = quoteGone(message);
    if (gone) {
        return gone.text;
    }

    // A message holds words, files or a forwarded copy; a quote carries the first two and never
    // the third, so one with neither is a forward sent with no note, which says so rather than
    // drawing blank.
    return quoteWords(message) || attachmentsPreview(message.attachments) || attachmentPreviewWords.forward;
}

/**
 * A file's size as a person writes it.
 *
 * @param bytes The size in bytes.
 *
 * @returns "812 bytes", "2 KB" or "1.3 MB".
 */
export function formatFileSize(bytes: number): string {
    if (bytes < 1024) {
        return `${bytes} bytes`;
    }

    if (bytes < 1024 * 1024) {
        return `${Math.round(bytes / 1024)} KB`;
    }

    const megabytes = bytes / (1024 * 1024);
    return `${megabytes >= 10 ? Math.round(megabytes) : Number(megabytes.toFixed(1))} MB`;
}

// #endregion Words

// #region Types and photos

/**
 * The type a file is declared as: its extension's, else the type the browser reported, bare. A
 * type with parameters would be stored with them and refused at the send, so none goes.
 *
 * @param name The file's name.
 * @param reported The type the browser reported, which may be empty.
 *
 * @returns The bare type, or an empty string where nothing says.
 */
export function declaredType(name: string, reported: string): string {
    const dot = name.lastIndexOf(".");
    const extension = dot > 0 ? name.slice(dot + 1).toLowerCase() : "";

    return extensionTypes[extension] ?? reported.split(";")[0].trim().toLowerCase();
}

/** A decoded image: its size after its orientation, and what a canvas draws it from. */
export type DecodedImage = { width: number, height: number, source: CanvasImageSource, close?: () => void };

/** How photos are read and drawn again; the browser's own unless a test stands in. */
export type ImageCodec = {
    /** Decodes a photo upright, or rejects where this browser cannot read it. */
    decode: (blob: Blob) => Promise<DecodedImage>;

    /** Draws a decoded photo at a size into a new file of a type. */
    encode: (image: DecodedImage, width: number, height: number, type: string, quality: number | undefined) => Promise<Blob>;

    /**
     * Draws a decoded photo at a size into a data URL of a type; a browser that cannot write the
     * type writes a PNG, as a canvas does.
     */
    encodeUrl: (image: DecodedImage, width: number, height: number, type: string, quality: number | undefined) => Promise<string>;
};

/** A canvas holding a decoded photo drawn at a size, ready to write as a type. */
function canvasOf(image: DecodedImage, width: number, height: number, type: string): HTMLCanvasElement {
    const canvas = document.createElement("canvas");
    canvas.width = width;
    canvas.height = height;
    const context = canvas.getContext("2d");
    if (!context) {
        throw new Error("no canvas");
    }

    // A JPEG has no transparency, so a transparent WebP is laid on white first, else it turns
    // black. The white is one pixel of full channels stretched over the canvas: a matte for the
    // photo's bytes, not a colour of the chat's, which only the token sheet names.
    if (type === "image/jpeg") {
        const matte = document.createElement("canvas");
        matte.width = 1;
        matte.height = 1;
        const pixel = matte.getContext("2d");
        const full = pixel?.createImageData(1, 1);
        if (pixel && full) {
            full.data.fill(255);
            pixel.putImageData(full, 0, 0);
            context.drawImage(matte, 0, 0, width, height);
        }
    }
    context.drawImage(image.source, 0, 0, width, height);
    return canvas;
}

/** The browser's decoder and canvas. Drawing to a canvas carries none of the photo's metadata. */
export const browserImageCodec: ImageCodec = {
    decode: async (blob: Blob): Promise<DecodedImage> => {
        const bitmap = await createImageBitmap(blob, { imageOrientation: "from-image" });
        return { width: bitmap.width, height: bitmap.height, source: bitmap, close: () => bitmap.close() };
    },

    encode: (image, width, height, type, quality) => new Promise((resolve, reject) => {
        canvasOf(image, width, height, type).toBlob(blob => blob ? resolve(blob) : reject(new Error("not encoded")), type, quality);
    }),

    encodeUrl: async (image, width, height, type, quality) => canvasOf(image, width, height, type).toDataURL(type, quality)
};

/** A file ready to begin: what it is declared as and the bytes that go. */
type PreparedFile = {
    blob: Blob;
    name: string;
    type: string;
    kind: FileItem["kind"];
    width: number | null;
    height: number | null;

    /** A photo's blurred preview; null for a GIF, a file, or a photo whose preview could not be made. */
    preview: string | null;
};

/**
 * Whether a value is a stored preview in the one form one may take, so nothing else a message
 * carries is ever drawn as one.
 */
export function isStoredPreview(value: string | null | undefined): value is string {
    return typeof value === "string" && value.length < previewCap && previewForm.test(value);
}

/**
 * A canvas's jpeg without the colour profile and Exif browsers write into it: a preview needs
 * neither, and either takes the smallest picture past the cap. Its segments are walked to the
 * scan, and the application ones dropped but the two that say how its colours are read.
 *
 * @param url The jpeg as the canvas wrote it, a data URL.
 *
 * @returns The same picture, or what was given where it does not read as a jpeg.
 */
function withoutMetadata(url: string): string {
    const comma = url.indexOf(",") + 1;
    const bytes = atob(url.slice(comma));
    let kept = bytes.slice(0, 2);
    let at = 2;
    while (bytes.charCodeAt(at) === 0xff) {
        const marker = bytes.charCodeAt(at + 1);
        // the scan, which runs to the end
        if (marker === 0xda) {
            return url.slice(0, comma) + btoa(kept + bytes.slice(at));
        }

        const end = at + 2 + bytes.charCodeAt(at + 2) * 256 + bytes.charCodeAt(at + 3);
        const isMetadata = marker > 0xe0 && marker <= 0xef && marker !== 0xee;
        kept += isMetadata ? "" : bytes.slice(at, end);
        at = end;
    }
    return url;
}

/**
 * Draws a photo's blurred preview from the photo already decoded, so it is made of the canvas's
 * pixels and never of a thumbnail the file carries: a webp, or a jpeg where this browser cannot
 * write webp (its canvas writes a PNG instead). A preview that fails, is a PNG or reaches the cap
 * is left out, since a preview the platform refuses would refuse the photo with it.
 */
async function drawPreview(image: DecodedImage, codec: ImageCodec): Promise<string | null> {
    const scale = previewSide / Math.max(image.width, image.height);
    const width = Math.max(1, Math.round(image.width * scale));
    const height = Math.max(1, Math.round(image.height * scale));

    try {
        let url = await codec.encodeUrl(image, width, height, "image/webp", previewQuality);
        if (!url.startsWith("data:image/webp;")) {
            url = withoutMetadata(await codec.encodeUrl(image, width, height, "image/jpeg", jpegPreviewQuality));
        }

        return isStoredPreview(url) ? url : null;
    }
    catch {
        return null;
    }
}

/**
 * Readies a picked file: typed, a photo drawn again within the longest side, a GIF measured, a
 * video or a recording without the fields that name its place, device and author.
 *
 * @returns The file, or the words it is refused with.
 */
async function prepare(file: File, limits: AttachmentLimits, codec: ImageCodec): Promise<PreparedFile | FailureWords> {
    // Said at once in its own words rather than as a failure from the platform later.
    if (file.size === 0) {
        return finalWords(fileEmpty);
    }

    const type = declaredType(file.name, file.type);
    const redrawn = redrawnTypes[type];
    if (!redrawn && !limits.attachment_types.includes(type)) {
        return finalWords(typeRefused);
    }

    if (!type.startsWith("image/")) {
        // one too large is refused by its size, so nothing in it is read
        const blob = file.size > limits.attachment_max_bytes ? file : await withoutHiddenDetails(file, type);
        return { blob, name: file.name, type, kind: "file", width: null, height: null, preview: null };
    }

    let image: DecodedImage;
    try {
        image = await codec.decode(file);
    }
    catch {
        return finalWords(photoUnreadable);
    }

    try {
        // A GIF goes as it is, with no preview: its still is KLIPY's or its own first frame.
        if (!redrawn) {
            return { blob: file, name: file.name, type, kind: "image", width: image.width, height: image.height, preview: null };
        }

        if (!limits.attachment_types.includes(redrawn.type)) {
            return finalWords(typeRefused);
        }

        const scale = Math.min(1, maxPhotoSide / Math.max(image.width, image.height));
        const width = Math.max(1, Math.round(image.width * scale));
        const height = Math.max(1, Math.round(image.height * scale));
        const blob = await codec.encode(image, width, height, redrawn.type, redrawn.type === "image/jpeg" ? photoQuality : undefined);
        const dot = file.name.lastIndexOf(".");
        const name = `${dot > 0 ? file.name.slice(0, dot) : file.name}.${redrawn.extension}`;
        const preview = await drawPreview(image, codec);

        return { blob, name, type: redrawn.type, kind: "image", width, height, preview };
    }
    catch {
        return finalWords(photoUnreadable);
    }
    finally {
        image.close?.();
    }
}

// #endregion Types and photos

// #region Trays

/** One file in a tray, as the strip over the composer draws it. */
export type TrayFile = {
    /** This page's own id for the file, until begin gives it an upload. */
    localId: string;
    name: string;
    kind: FileItem["kind"];
    type: string;
    size: number;
    width: number | null;
    height: number | null;

    /** A photo's local copy, drawn before anything is uploaded; null for a file. */
    localCopyUrl: string | null;
    status: "preparing" | "uploading" | "uploaded" | "failed";

    /** How much of the file Storage has taken, from 0 to 1. */
    progress: number;

    /** Why it failed, with whether another try can pass; null unless failed. */
    failure: FailureWords | null;
    uploadId: string | null;
    key: string | null;
};

/** The files waiting to go with a place's next send. */
export type AttachmentTray = {
    /** In the order picked. */
    files: TrayFile[];

    /**
     * What the tray said about the box's last act, such as files past the most a message carries
     * or a GIF taken out. It ends at the box's next act: a send, a change of its text or its time,
     * or the box leaving its place.
     */
    notice: string | null;

    /** Ends the notice, as the box acts again. */
    endNotice: () => void;

    /** Adds picked files, each uploading at once. */
    add: (files: File[]) => void;

    /** Takes a file out, ending its upload if still going; one already made is left for storage to sweep. */
    remove: (localId: string) => void;

    /** Tries a failed file again. */
    retry: (localId: string) => void;

    /** The GIF waiting to go with the next send, with its token; null for none. */
    gif: GifItem | null;

    /** Puts a picked GIF in the tray, in place of one already there. */
    stageGif: (result: GifResult) => void;

    /** Takes the GIF out. */
    removeGif: (notice?: string) => void;
};

/**
 * Takes files picked, dropped or pasted at a box: into its tray, or where a time is chosen for its
 * message, which then carries none, the tray says why.
 *
 * @param tray The box's tray.
 * @param files The files.
 * @param isTimed Whether a time is chosen for the box's message.
 */
export function takeFiles(tray: AttachmentTray, files: File[], isTimed: boolean): void {
    if (isTimed) {
        tray.notice = timedFilesNotice;
    }
    else {
        tray.add(files);
    }
}

/**
 * Whether files can be offered: the platform answered its limits for them. A platform that has
 * not, or a session not started, answers none, and nothing is offered rather than guessed at.
 *
 * @param limits The platform's limits.
 *
 * @returns True when a file could be taken.
 */
export function canAttach(limits: AttachmentLimits): boolean {
    return limits.attachment_max_files > 0 && limits.attachment_max_bytes > 0 && limits.attachment_types.length > 0;
}

/**
 * Whether a tray's media can go: a GIF, or files every one of which is up. A file still going, or
 * failed, holds the send.
 *
 * @param tray The tray.
 *
 * @returns True when the tray holds a GIF, or files each of which is uploaded.
 */
export function isTrayReady(tray: AttachmentTray): boolean {
    if (tray.gif) {
        return true;
    }

    return tray.files.length > 0 && tray.files.every(file => file.status === "uploaded");
}

// #endregion Trays

/** A file's link: to draw it, and to download it under its name; or that it may not be read. */
export type AttachmentLink = { url: string | null, downloadUrl: string | null, isUnavailable: boolean };

/** The session's links, kept by file. */
export type AttachmentLinks = {
    /**
     * Keeps files linked while a row draws them: each without a good link is signed now, in one
     * call with every other file asked for in the same moment, and signed again shortly before
     * its link ends, until the row lets go by calling what this answers.
     */
    subscribe: (items: AttachmentItem[]) => () => void;

    /** A file's link, read reactively; null until signed, and once it has ended. */
    linkOf: (item: AttachmentItem) => AttachmentLink | null;

    /**
     * What a photo draws from: the address it was first drawn from, a renewed link or not, until
     * no row draws it or that address fails. Read reactively; null until there is one.
     */
    photoOf: (item: FileItem) => string | null;

    /**
     * A photo's address failed to load: it draws from its link if that is another address, else
     * from the next one signed. Answers whether there was another.
     */
    photoFailed: (item: FileItem) => boolean;

    /** Whether a file's link has time left to be followed. */
    isFresh: (item: AttachmentItem) => boolean;

    /**
     * A file's link with time left to be followed, signed afresh when the one held is near its
     * end; null when no such link can be had now, as when the signing fails or there is no session.
     */
    fresh: (item: AttachmentItem) => Promise<AttachmentLink | null>;
    download: (item: FileItem, anchor?: HTMLAnchorElement) => Promise<void>;

    /** Puts a photo on the clipboard, whole, for pasting elsewhere; how it went is said in a notice. */
    copyPhoto: (item: FileItem) => Promise<void>;
};

/**
 * Whether the browser can hold a picture on the clipboard, which only a secure page may ask.
 *
 * @returns True where a photo's Copy can work.
 */
export function canCopyPhotos(): boolean {
    return typeof ClipboardItem !== "undefined" && !!navigator.clipboard?.write;
}

/**
 * Whether a browser tab shows a file itself, by its declared type; any other it would only
 * download. The desktop app opens no files, so there it is never so.
 *
 * @param item The file.
 *
 * @returns True where Open can work.
 */
export function canOpenFile(item: FileItem): boolean {
    return !window.rockChatDesktop && /^(application\/pdf|text\/plain|video\/.+|audio\/.+)$/.test(item.type);
}

/** Files for the session: each place's tray and every message's links. */
export type Attachments = {
    /** Whether any place's tray holds a file or a GIF. */
    readonly hasFiles: boolean;

    /** The tray of a place a composer types into, made the first time it is asked for. */
    trayFor: (placeKey: string, channelId: string) => AttachmentTray;

    /** Takes a place's files for its send, emptying the tray; null unless every one is up. */
    take: (placeKey: string) => AttachmentItem[] | null;

    /** Return uploads without sending their bytes a second time. */
    restore: (placeKey: string, items: AttachmentItem[]) => void;

    /** What waits in a conversation's trays was put there for these people, and stays theirs until it is sent or taken out. */
    keepFor: (channelId: string, people: PersonRow[]) => void;

    /** The people a send's files or GIF are for and nobody else, where they were kept so. */
    peopleOf: (items: AttachmentItem[]) => PersonRow[] | undefined;

    /** Uploads files again from the copies kept, under new uploads; null when any cannot be. */
    reupload: (channelId: string, items: AttachmentItem[]) => Promise<AttachmentItem[] | null>;

    /**
     * The local copy of a photo this person sent from this page, which it draws from until the
     * last row that drew it lets go, so its link landing changes nothing on screen.
     */
    localCopyOf: (id: string) => string | null;
    links: AttachmentLinks;

    /** Lets go of the bytes kept for a send's files, once the platform has stored the message. */
    release: (items: AttachmentItem[]) => void;

    /** Ends every upload and renewal and lets every local copy go; nothing is written after. */
    stop: () => void;
};

/** What attachments reach outside themselves. */
export type AttachmentDependencies = {
    isPostingLocked?: (channelId: string) => boolean;

    /** Why the person cannot write in a room now, as one who left it or may not post there, so a file for it could never go; null where they can. */
    whyClosed?: (channelId: string) => string | null;

    /** Files were picked for a room the person cannot write in, and none was taken. */
    onRefused?: (why: string) => void;

    /** Asks a person who has not agreed to the chat terms; whether they are asked, so nothing is uploaded and the file waits for Try again. */
    asksTerms?: () => boolean;
    fetch: (url: string, init: RequestInit) => Promise<Response>;
    onDownloadFailed: () => void;
    onPhotoCopied?: (isCopied: boolean) => void;
    onPostingClosed?: (channelId: string, error: ChatError) => void;

    /** Calls a platform function, as every other call does. */
    call: (name: string, args: Record<string, unknown>) => Promise<CallResult>;

    /** Calls one of the platform's own functions with a fresh token, as the GIF search does. */
    callFunction: PlatformCall["callFunction"];
    projectUrl: string;
    publishableKey: string;

    /** The person's platform token, read at each request. */
    currentToken: () => string | null;

    /** A fresh request for an upload, the browser's own unless a test stands in; one has progress where fetch has none. */
    newRequest?: () => XMLHttpRequest;
    limits: () => AttachmentLimits;
    codec?: ImageCodec;
    objectUrls?: { create: (blob: Blob) => string, revoke: (url: string) => void };
    now?: () => number;

    /** The browser's timers unless a test stands in, for renewing links before they end. */
    timers?: { set: (run: () => void, ms: number) => unknown, clear: (handle: unknown) => void };

    /**
     * The page, whose coming back into view renews what the timers could not while the browser
     * held them back in a hidden tab or the computer slept.
     */
    document?: PageEventTargets["document"];
};

/** What a row and the viewer read: local copies and the session's links. */
export type AttachmentViews = Pick<Attachments, "localCopyOf" | "links">;

/** Where a row finds the session's attachment views, provided once by the chat. */
export const attachmentViewsKey: InjectionKey<AttachmentViews> = Symbol("chat-attachment-views");

/**
 * What a photo draws from: the person's own copy where this page sent it, else its link.
 *
 * @param views The session's links, or null outside the chat.
 * @param item The photo.
 * @param isPending Whether its message is still being sent, when no link is asked.
 *
 * @returns The address, or null until one is signed.
 */
export function photoSource(views: AttachmentViews | null, item: FileItem, isPending: boolean): string | null {
    return views?.localCopyOf(item.id) ?? (isPending ? null : views?.links.photoOf(item)) ?? null;
}

/** How a download link behaves, for every place that draws one: a message's card, the viewer, the files list. */
export type FileDownloads = {
    /**
     * A download link is given a fresh link as the person's pointer, focus or touch reaches it, so
     * whatever gesture follows (a click, a new tab, the context menu) opens a link with its time
     * ahead of it, opened by the browser itself.
     */
    renew: (item: FileItem) => void;

    follow: (event: MouseEvent, item: FileItem) => void;
};

/**
 * Keep native gestures and the desktop's same-anchor replay. Check plain browser presses before navigation.
 *
 * @param views The session's links, or null outside the chat, where nothing is linked.
 * @param isPending Whether the files are still being sent, when no link is asked.
 *
 * @returns The part's renew and follow.
 */
export function useFileDownloads(views: AttachmentViews | null, isPending: () => boolean = () => false): FileDownloads {
    function renew(item: FileItem): void {
        if (views && !isPending() && !views.links.isFresh(item)) {
            void views.links.fresh(item);
        }
    }

    function follow(event: MouseEvent, item: FileItem): void {
        const anchor = event.currentTarget;
        if (!views || isPending() || !(anchor instanceof HTMLAnchorElement)
            || (event.type === "auxclick" && event.button !== 1)) {
            return;
        }

        const isPlainClick = event.type === "click" && event.button === 0
            && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey;
        if ((!isPlainClick || window.rockChatDesktop) && views.links.linkOf(item)?.downloadUrl) {
            return;
        }
        event.preventDefault();
        if (!isPlainClick) {
            return renew(item);
        }
        void views.links.download(item, anchor);
    }

    return { renew, follow };
}

/* eslint-disable @typescript-eslint/naming-convention */
/** What an upload's record is answered with by begin. */
type BeginAnswer = { upload_id?: string, key?: string };

/** What the signing function answers: how long its links last, in seconds, and each file's link. */
type SignAnswer = { expires_in?: unknown, links?: unknown };
/* eslint-enable @typescript-eslint/naming-convention */

/** One file's link as the signing function answers it: Storage's relative link, or why there is none. */
type SignedLink = { path?: string, signedURL?: string | null, error?: string | null };

/**
 * Reads the signing function's answer: how long its links last and each file's link. Anything
 * else is a call that failed as a whole.
 *
 * @param data The answer's body.
 *
 * @returns The links and their length, or null.
 */
function signAnswerOf(data: unknown): { expiresInSeconds: number, links: SignedLink[] } | null {
    const body = data as SignAnswer | null;
    if (typeof body?.expires_in !== "number" || body.expires_in <= 0 || !Array.isArray(body.links)) {
        return null;
    }

    return { expiresInSeconds: body.expires_in, links: body.links as SignedLink[] };
}

/** A file held back until the person has agreed to the chat terms and presses Try again. */
const notUploaded = failedWords("Not uploaded.");

/** A file kept for the session once uploaded: its bytes, so it can be uploaded again. */
type KeptFile = { blob: Blob, item: FileItem, file: TrayFile, channelId: string };

/**
 * Creates the session's attachments.
 *
 * @param dependencies What attachments reach outside themselves.
 *
 * @returns The trays, the links and the session's own files.
 */
export function createAttachments(dependencies: AttachmentDependencies): Attachments {
    const projectUrl = dependencies.projectUrl.replace(/\/+$/, "");

    // Where a file's bytes are sent. A hosted project's own address holds them back until it has
    // them all, and an upload that takes longer than the platform token lives is then refused, so
    // they go to Storage's address instead. Any other address has no second one. The person's token
    // goes there, so all of the host has to be one supabase-js knows as hosted.
    const uploadUrl = projectUrl.replace(/^(https?:\/\/[^./]+)\.(supabase\.(?:co|in|red))(?=[:/]|$)/i, "$1.storage.$2");

    const codec = dependencies.codec ?? browserImageCodec;
    const objectUrls = dependencies.objectUrls ?? { create: (blob: Blob) => URL.createObjectURL(blob), revoke: (url: string) => URL.revokeObjectURL(url) };
    const now = dependencies.now ?? ((): number => Date.now());
    const newRequest = dependencies.newRequest ?? ((): XMLHttpRequest => new XMLHttpRequest());
    const timers = dependencies.timers ?? {
        set: (run: () => void, ms: number): unknown => setTimeout(run, ms),
        clear: (handle: unknown): void => clearTimeout(handle as ReturnType<typeof setTimeout>)
    };

    // Once stopped, every await that resumes leaves without writing, and nothing new starts.
    let isStopped = false;

    const trays = new Map<string, AttachmentTray>();

    /** How many trays there are, so whoever asks whether any holds a file looks again as one is added. */
    const trayCount = ref(0);

    // Per tray file, what is not drawn: its bytes, its room, when begin recorded it, and its
    // upload while one is going, so taking the file out ends it.
    const pending = new Map<string, { blob: Blob, preview: string | null, channelId: string, begunAt: number, request: XMLHttpRequest | null }>();

    // Every upload going, from a tray or sent again, so stopping ends them all.
    const uploading = new Set<XMLHttpRequest>();

    // The person's own uploads by id, to upload again while the send is unconfirmed, and the local
    // copy of each photo until nothing draws it.
    const kept = new Map<string, KeptFile>();
    const localCopies = reactive(new Map<string, string>());

    // The people a file or a GIF is for and nobody else, by its own id in the tray.
    const keptFor = new Map<string, PersonRow[]>();
    let localIds = 0;

    // #region Uploading

    /** Records uploads for files in a room; the answer is in the files' order. */
    async function begin(channelId: string, files: PreparedFile[]): Promise<{ ok: true, uploads: Array<{ uploadId: string, key: string }> } | { ok: false, failure: FailureWords }> {
        const result = await dependencies.call("chat_attachment_begin", {
            p_channel_id: channelId,
            // A preview goes only where one was made, so a GIF's and a file's entries are as before.
            p_files: files.map(file => ({ name: file.name, type: file.type, size: file.blob.size, width: file.width, height: file.height, ...(file.preview ? { preview: file.preview } : {}) }))
        });
        // A begin that may have met the connection says the chip's own words, as an upload cut
        // short does; the whole chat's words are the strip's, and a chip has no room for them.
        if (!result.ok) {
            if (result.error.code === "authz.leaders_only") {
                dependencies.onPostingClosed?.(channelId, result.error);
            }
            if (result.error.code === termsNeededCode) {
                return { ok: false, failure: notUploaded };
            }
            return { ok: false, failure: isConnectionCause(result.error) ? failedWords("Couldn't upload.") : failureWords(result.error) };
        }

        const answers = Array.isArray(result.data) ? result.data as BeginAnswer[] : [];
        const uploads = answers.map(answer => ({ uploadId: answer.upload_id ?? "", key: answer.key ?? "" }));
        if (uploads.length !== files.length || uploads.some(upload => !upload.uploadId || !upload.key)) {
            return { ok: false, failure: failedWords("Couldn't upload.") };
        }

        return { ok: true, uploads };
    }

    /**
     * Whether Storage refused an upload because its key already holds a file. Begin makes each key
     * for one upload, so the file there is this one, from an earlier try whose answer was lost; the
     * send checks its size and type against begin's record all the same.
     */
    function isAlreadyStored(request: XMLHttpRequest): boolean {
        if (request.status === 409) {
            return true;
        }

        try {
            const body = JSON.parse(request.responseText) as { statusCode?: string } | null;
            return body?.statusCode === "409";
        }
        catch {
            // not Storage's error body, so not its answer for a stored key
            return false;
        }
    }

    /** Sends bytes to Storage under a key, telling progress as it goes; the request is held where asked. */
    function upload(key: string, blob: Blob, type: string, onProgress: (fraction: number) => void, holder?: { request: XMLHttpRequest | null }): Promise<boolean> {
        const token = dependencies.currentToken();
        if (!token) {
            return Promise.resolve(false);
        }

        return new Promise(resolve => {
            const request = newRequest();
            uploading.add(request);
            if (holder) {
                holder.request = request;
            }
            // No upload waits forever: bytes that stop moving while they send, or Storage silent
            // after the last byte, stop the request, which fails as one not reached.
            let stall: ReturnType<typeof setTimeout> | undefined;
            const waitForProgress = (): void => {
                clearTimeout(stall);
                stall = setTimeout(() => request.abort(), uploadStallMs);
            };
            const finish = (isUp: boolean): void => {
                clearTimeout(stall);
                uploading.delete(request);
                if (holder?.request === request) {
                    holder.request = null;
                }
                resolve(isUp);
            };
            request.open("POST", `${uploadUrl}/storage/v1/object/${bucket}/${key}`);
            request.setRequestHeader("apikey", dependencies.publishableKey);
            request.setRequestHeader("Authorization", `Bearer ${token}`);
            // A key is taken once; a second upload to it is refused rather than replacing the first.
            request.setRequestHeader("x-upsert", "false");
            // Bare, never with parameters, which Storage would keep and the send would refuse.
            request.setRequestHeader("content-type", type);
            request.setRequestHeader("cache-control", "max-age=3600");
            request.upload.onprogress = event => {
                waitForProgress();
                if (event.lengthComputable && event.total > 0) {
                    onProgress(event.loaded / event.total);
                }
            };
            request.onload = () => finish((request.status >= 200 && request.status < 300) || isAlreadyStored(request));
            request.onerror = () => finish(false);
            request.onabort = () => finish(false);
            request.send(blob);
            waitForProgress();
        });
    }

    /** Begins a tray file where it has no live record, then uploads it. */
    async function send(tray: AttachmentTray, file: TrayFile): Promise<void> {
        const held = pending.get(file.localId);
        if (!held) {
            return;
        }

        file.status = "uploading";
        file.failure = null;
        file.progress = 0;

        const isBegun = !!file.key && now() - held.begunAt < beginLifetimeMs;
        if (!isBegun) {
            const begun = await begin(held.channelId, [{ blob: held.blob, name: file.name, type: file.type, kind: file.kind, width: file.width, height: file.height, preview: held.preview }]);
            if (isStopped || !tray.files.includes(file)) {
                return;
            }
            if (!begun.ok) {
                file.status = "failed";
                file.failure = begun.failure;
                return;
            }
            file.uploadId = begun.uploads[0].uploadId;
            file.key = begun.uploads[0].key;
            held.begunAt = now();
        }

        const isUp = await upload(file.key as string, held.blob, file.type, fraction => file.progress = fraction, held);
        if (isStopped || !tray.files.includes(file)) {
            return;
        }
        if (!isUp) {
            file.status = "failed";
            file.failure = failedWords("Couldn't upload.");
            return;
        }

        file.progress = 1;
        file.status = "uploaded";
    }

    /** Readies a picked file in its tray row, then sends it, unless the person was asked for the terms as they picked it. */
    async function start(tray: AttachmentTray, file: TrayFile, picked: File, channelId: string, isAsked: boolean): Promise<void> {
        const limits = dependencies.limits();
        const prepared = await prepare(picked, limits, codec);
        if (isStopped || !tray.files.includes(file)) {
            return;
        }

        if ("alone" in prepared) {
            file.status = "failed";
            file.failure = prepared;
            return;
        }

        file.name = prepared.name;
        file.type = prepared.type;
        file.kind = prepared.kind;
        file.width = prepared.width;
        file.height = prepared.height;
        file.size = prepared.blob.size;
        if (prepared.blob.size > limits.attachment_max_bytes) {
            file.status = "failed";
            file.failure = finalWords(`Files can be up to ${formatFileSize(limits.attachment_max_bytes)}.`);
            return;
        }

        if (prepared.kind === "image") {
            file.localCopyUrl = objectUrls.create(prepared.blob);
        }
        pending.set(file.localId, { blob: markRaw(prepared.blob), preview: prepared.preview, channelId, begunAt: 0, request: null });
        if (isAsked) {
            file.status = "failed";
            file.failure = notUploaded;
            return;
        }
        await send(tray, file);
    }

    function makeTray(channelId: string): AttachmentTray {
        const tray: AttachmentTray = reactive({
            files: [],
            notice: null,
            endNotice: (): void => {
                tray.notice = null;
            },
            add: (picked: File[]): void => {
                const why = dependencies.whyClosed?.(channelId);
                if (why) {
                    dependencies.onRefused?.(why);
                    return;
                }
                // one or the other goes with a message, so a GIF waiting turns files away
                if (tray.gif) {
                    tray.notice = gifAloneNotice;
                    return;
                }

                const isAsked = dependencies.asksTerms?.() ?? false;
                const room = Math.max(0, dependencies.limits().attachment_max_files - tray.files.length);
                tray.notice = picked.length > room ? `A message can carry up to ${dependencies.limits().attachment_max_files} files.` : null;

                for (const one of picked.slice(0, room)) {
                    tray.files.push({
                        localId: `file-${++localIds}`,
                        name: one.name,
                        kind: "file",
                        type: declaredType(one.name, one.type),
                        size: one.size,
                        width: null,
                        height: null,
                        localCopyUrl: null,
                        status: "preparing",
                        progress: 0,
                        failure: null,
                        uploadId: null,
                        key: null
                    });
                    // the row read back is the reactive one, so the strip follows every change
                    void start(tray, tray.files[tray.files.length - 1], one, channelId, isAsked);
                }
            },
            remove: (localId: string): void => {
                const index = tray.files.findIndex(file => file.localId === localId);
                if (index < 0) {
                    return;
                }
                const [file] = tray.files.splice(index, 1);
                pending.get(localId)?.request?.abort();
                pending.delete(localId);
                if (file.localCopyUrl) {
                    objectUrls.revoke(file.localCopyUrl);
                }
                tray.notice = null;
            },
            retry: (localId: string): void => {
                const file = tray.files.find(f => f.localId === localId);
                if (file?.status === "failed" && file.failure?.canRetry && !dependencies.isPostingLocked?.(channelId) && !dependencies.asksTerms?.()) {
                    void send(tray, file);
                }
            },
            gif: null,
            stageGif: (result: GifResult): void => {
                if (tray.files.length > 0) {
                    tray.notice = filesAloneNotice;
                    return;
                }

                // The id is this page's own until the platform mints the stored message's.
                tray.gif = {
                    id: `gif-${++localIds}`,
                    kind: "gif",
                    slug: result.slug,
                    title: result.title,
                    url: result.url,
                    still: result.still,
                    width: result.width,
                    height: result.height,
                    token: result.token
                };
                tray.notice = null;
            },
            removeGif: (notice?: string): void => {
                tray.gif = null;
                tray.notice = notice ?? null;
            }
        }) as AttachmentTray;

        return tray;
    }

    // #endregion Uploading

    // #region Links

    // Each file's link by id, with when it ends; reactive, so a row draws its file once signed.
    const links = reactive(new Map<string, { link: AttachmentLink, endsAt: number }>());

    // The moment links were last judged by, moved on as a watched link is renewed or ends, so a
    // row reading a link follows it past its end though time itself is not reactive.
    const clock = ref(now());

    // The files rows on screen draw, each with how many rows draw it; only these are renewed.
    const watched = new Map<string, { item: FileItem, count: number }>();

    // The address each watched photo draws from, and those whose address failed with no other to take.
    const drawnFrom = reactive(new Map<string, string>());
    const failedPhotos = new Set<string>();

    // When a file whose signing failed as a whole may be asked again.
    const retryAt = new Map<string, number>();
    const asked = new Map<string, FileItem>();

    // The signing each file is in while it is out, which a click wanting a fresh link waits on
    // rather than asking Storage again.
    const inFlight = new Map<string, Promise<void>>();
    let isFlushQueued = false;

    // The one timer for the next moment a watched file needs anything.
    let wake: unknown = null;

    function isFresh(id: string): boolean {
        const held = links.get(id);
        return !!held && held.endsAt - linkRenewMs > now();
    }

    /** Gives a photo its link to draw from, unless it draws from an address that works. */
    function drawFrom(id: string, link: AttachmentLink): void {
        if (link.isUnavailable || !link.url) {
            drawnFrom.delete(id);
        }
        else if (failedPhotos.delete(id) || !drawnFrom.has(id)) {
            drawnFrom.set(id, link.url);
        }
    }

    /**
     * Lets go of what files no row draws any more were drawn from. A row drawn again in the same
     * moment, as its message changes or its list is drawn anew, still has them; a copy whose send
     * is not stored yet stays for its row and its Try again.
     */
    function letGoUndrawn(ids: string[]): void {
        for (const id of ids.filter(id => !watched.has(id))) {
            drawnFrom.delete(id);
            failedPhotos.delete(id);
            const copy = localCopies.get(id);
            if (copy && !kept.has(id)) {
                localCopies.delete(id);
                objectUrls.revoke(copy);
            }
        }
    }

    /** Asks for each file without a good link and not already being signed, together in a moment. */
    function ask(items: FileItem[]): void {
        for (const item of items) {
            if (!isFresh(item.id) && !inFlight.has(item.id)) {
                asked.set(item.id, item);
            }
        }

        if (asked.size > 0 && !isFlushQueued && !isStopped) {
            isFlushQueued = true;
            queueMicrotask(() => void flush());
        }
    }

    /** Signs every key asked for in this moment, fifty to a call. */
    async function flush(): Promise<void> {
        isFlushQueued = false;
        if (isStopped) {
            return;
        }
        const items = Array.from(asked.values());
        asked.clear();

        const batches: FileItem[][] = [];
        for (let i = 0; i < items.length; i += signBatch) {
            batches.push(items.slice(i, i + signBatch));
        }

        await Promise.all(batches.map(sign));
        schedule();
    }

    /** Signs files together, each held as being signed until its link is written. */
    function sign(items: FileItem[]): Promise<void> {
        const signing = requestLinks(items).finally(() => {
            items.forEach(item => {
                if (inFlight.get(item.id) === signing) {
                    inFlight.delete(item.id);
                }
            });
        });
        items.forEach(item => inFlight.set(item.id, signing));
        return signing;
    }

    /** Asks the platform for files' links and writes what it answers. */
    async function requestLinks(items: FileItem[]): Promise<void> {
        const startedAt = now();

        // The keys alone: the platform decides how long a link lasts, never the browser.
        const result = await dependencies.callFunction(signFunction, { paths: items.map(item => item.key) });
        const answer = result.ok ? signAnswerOf(result.data) : null;

        if (isStopped) {
            return;
        }

        // A call that failed as a whole leaves its files' links as they were, asked again shortly.
        if (!answer) {
            items.forEach(item => retryAt.set(item.id, now() + linkRetryMs));
            return;
        }

        // Counted from when the call began, so the time it took never stretches a link past its end.
        const endsAt = startedAt + answer.expiresInSeconds * 1000;
        const byPath = new Map(answer.links.map(entry => [entry.path, entry]));
        for (const item of items) {
            retryAt.delete(item.id);
            const signed = byPath.get(item.key);
            if (!signed?.signedURL || signed.error) {
                const none = { url: null, downloadUrl: null, isUnavailable: true };
                links.set(item.id, { link: none, endsAt });
                drawFrom(item.id, none);
                continue;
            }

            const url = `${projectUrl}/storage/v1${signed.signedURL}`;
            // Storage names the download only when asked; a file always downloads under its own name.
            const downloadUrl = `${url}${url.includes("?") ? "&" : "?"}download=${encodeURIComponent(item.name)}`;
            const link = { url, downloadUrl, isUnavailable: false };
            links.set(item.id, { link, endsAt });
            drawFrom(item.id, link);
        }
    }

    /**
     * Sets the one timer for the next moment a watched file needs anything: its link signed again
     * a minute before its end, or once a failed signing may be tried again; or its link ending,
     * which moves the clock so the rows drawing it see it gone.
     */
    function schedule(): void {
        if (wake !== null) {
            timers.clear(wake);
            wake = null;
        }
        if (isStopped) {
            return;
        }

        const at = now();
        let next = Number.POSITIVE_INFINITY;
        for (const id of watched.keys()) {
            // its answer schedules again
            if (inFlight.has(id) || asked.has(id)) {
                continue;
            }
            const held = links.get(id);
            next = Math.min(next, Math.max(held ? held.endsAt - linkRenewMs : at, retryAt.get(id) ?? 0));
            if (held && held.endsAt > at) {
                next = Math.min(next, held.endsAt);
            }
        }

        if (next !== Number.POSITIVE_INFINITY) {
            wake = timers.set(onWake, Math.max(0, next - at));
        }
    }

    /**
     * Moves the clock and asks for every watched link that is due: at the timer, or as the page
     * comes back into view, when a timer the browser held back may not have run.
     */
    function onWake(): void {
        const at = now();
        clock.value = at;
        ask(Array.from(watched.values(), entry => entry.item).filter(item => (retryAt.get(item.id) ?? 0) <= at));
        schedule();
    }

    function onVisibility(): void {
        if (dependencies.document?.visibilityState === "visible" && !isStopped) {
            onWake();
        }
    }

    dependencies.document?.addEventListener("visibilitychange", onVisibility);

    const waiting = new Set<string>();
    const linkCache: AttachmentLinks = {
        async copyPhoto(item) {
            // A clipboard takes a picture as a PNG. It is handed the photo while it is still being
            // read, since Safari lets only the press itself write.
            const png = (async (): Promise<Blob> => {
                const url = (await linkCache.fresh(item))?.url;
                const response = url ? await dependencies.fetch(url, { method: "GET" }) : null;
                if (!response?.ok) {
                    throw new Error("not read");
                }

                const image = await codec.decode(await response.blob());
                try {
                    return await codec.encode(image, image.width, image.height, "image/png", undefined);
                }
                finally {
                    image.close?.();
                }
            })();
            const isCopied = await navigator.clipboard.write([new ClipboardItem({ "image/png": png })]).then(() => true, () => false);
            if (!isStopped) {
                dependencies.onPhotoCopied?.(isCopied);
            }
        },
        async download(item, anchor) {
            if (waiting.has(item.id)) {
                return;
            }
            waiting.add(item.id);
            try {
                const url = (anchor && linkCache.linkOf(item)?.downloadUrl) || (await linkCache.fresh(item))?.downloadUrl;
                if (!url || (!window.rockChatDesktop && !await dependencies.fetch(url, { method: "HEAD", cache: "no-store" })
                    .then(response => response.ok, () => false))) {
                    return dependencies.onDownloadFailed();
                }
                if (window.rockChatDesktop && anchor) {
                    await nextTick();
                    return anchor.click();
                }
                // The row may have gone or changed while Storage answered. Replay only the checked URL.
                const link = Object.assign(document.createElement("a"), { href: url, rel: "noopener" });
                // Desktop intercepts clicks on the page. Keep browser replays out of a long press's release handler.
                if (window.rockChatDesktop) {
                    document.body.appendChild(link);
                }
                link.click();
                link.remove();
            }
            finally {
                waiting.delete(item.id);
            }
        },

        subscribe: (drawn: AttachmentItem[]): (() => void) => {
            // a GIF is KLIPY's media, linked as it was stored, never signed by us
            const items = drawn.filter(isFileItem);
            if (isStopped || items.length === 0) {
                return () => undefined;
            }

            for (const item of items) {
                watched.set(item.id, { item, count: (watched.get(item.id)?.count ?? 0) + 1 });
                const link = linkCache.linkOf(item);
                if (link && !drawnFrom.has(item.id)) {
                    drawFrom(item.id, link);
                }
            }
            ask(items);
            schedule();

            let isReleased = false;
            return (): void => {
                if (isReleased) {
                    return;
                }
                isReleased = true;
                for (const item of items) {
                    const entry = watched.get(item.id);
                    if (entry && entry.count > 1) {
                        entry.count--;
                    }
                    else {
                        watched.delete(item.id);
                    }
                }
                queueMicrotask(() => letGoUndrawn(items.map(item => item.id)));
                schedule();
            };
        },

        linkOf: (item: AttachmentItem): AttachmentLink | null => {
            if (!isFileItem(item)) {
                return null;
            }

            // read so a row follows the clock past a link's end
            void clock.value;
            const held = links.get(item.id);
            return held && held.endsAt > now() ? held.link : null;
        },

        photoOf: (item: FileItem): string | null => drawnFrom.get(item.id) ?? linkCache.linkOf(item)?.url ?? null,

        photoFailed: (item: FileItem): boolean => {
            const current = linkCache.linkOf(item)?.url;
            if (current && drawnFrom.has(item.id) && current !== drawnFrom.get(item.id)) {
                drawnFrom.set(item.id, current);
                return true;
            }

            failedPhotos.add(item.id);
            return false;
        },

        isFresh: (item: AttachmentItem): boolean => isFileItem(item) && isFresh(item.id),

        fresh: async (item: AttachmentItem): Promise<AttachmentLink | null> => {
            if (isStopped || !isFileItem(item)) {
                return null;
            }
            if (!isFresh(item.id)) {
                // a signing already out for the file, a row's or another click's, is shared
                await (inFlight.get(item.id) ?? sign([item]));
                schedule();
            }

            // a signing that failed as a whole left the old link, which is not what was asked for
            return !isStopped && isFresh(item.id) ? linkCache.linkOf(item) : null;
        }
    };

    // #endregion Links

    return {
        get hasFiles() {
            return trayCount.value > 0 && Array.from(trays.values()).some(tray => tray.files.length > 0 || !!tray.gif);
        },

        trayFor: (placeKey: string, channelId: string): AttachmentTray => {
            let tray = trays.get(placeKey);
            if (!tray) {
                tray = makeTray(channelId);
                trays.set(placeKey, tray);
                trayCount.value = trays.size;
            }
            return tray;
        },

        take: (placeKey: string): AttachmentItem[] | null => {
            const tray = trays.get(placeKey);
            // a send is the box's next act whatever it carries, so the notice ends before the
            // media is read, as a send of text alone takes nothing
            tray?.endNotice();
            if (!tray || !isTrayReady(tray)) {
                return null;
            }

            if (tray.gif) {
                const gif = tray.gif;
                tray.gif = null;
                return [gif];
            }

            const items = tray.files.map((file): FileItem => {
                const held = pending.get(file.localId);
                const item: FileItem = {
                    id: file.uploadId as string,
                    key: file.key as string,
                    kind: file.kind,
                    name: file.name,
                    size: file.size,
                    type: file.type,
                    width: file.width,
                    height: file.height,
                    // The sender's own message draws the preview its readers get, from the first frame.
                    ...(held?.preview ? { preview: held.preview } : {})
                };
                if (held) {
                    kept.set(item.id, { blob: held.blob, item, file, channelId: held.channelId });
                }
                if (file.localCopyUrl) {
                    localCopies.set(item.id, file.localCopyUrl);
                }
                pending.delete(file.localId);
                return item;
            });
            tray.files.splice(0);

            return items;
        },

        restore: (placeKey, items) => {
            const tray = trays.get(placeKey);
            if (!tray) {
                return;
            }

            for (const item of items) {
                if (item.kind === "gif") {
                    tray.gif ??= item;
                    continue;
                }
                const held = kept.get(item.id);
                if (held) {
                    kept.delete(item.id);
                    localCopies.delete(item.id);
                    const file = held.file;
                    file.uploadId = item.id;
                    file.key = item.key;
                    pending.set(file.localId, { blob: held.blob, preview: item.preview ?? null, channelId: held.channelId, begunAt: now(), request: null });
                    tray.files.push(file);
                }
            }
        },

        keepFor: (channelId, people) => {
            for (const [place, tray] of trays) {
                if (place === channelId || place.startsWith(`${channelId}/`)) {
                    const ids = tray.files.map(file => file.localId).concat(tray.gif?.id ?? []);
                    // the first people stand, as they do for words
                    ids.filter(id => !keptFor.has(id)).forEach(id => keptFor.set(id, people));
                }
            }
        },

        peopleOf: items => items.map(item => keptFor.get(kept.get(item.id)?.file.localId ?? item.id)).find(people => people),

        reupload: async (channelId: string, carried: AttachmentItem[]): Promise<AttachmentItem[] | null> => {
            // only files are uploaded, so only a send of files has anything to upload again
            const items = carried.filter(isFileItem);
            const copies = items.map(item => kept.get(item.id));
            if (items.length !== carried.length || copies.some(copy => !copy)) {
                return null;
            }

            const files = (copies as KeptFile[]).map(({ blob, item }) => ({ blob, name: item.name, type: item.type, kind: item.kind, width: item.width ?? null, height: item.height ?? null, preview: item.preview ?? null }));
            const begun = await begin(channelId, files);
            if (isStopped || !begun.ok) {
                return null;
            }

            const renewed = items.map((item, index) => ({ ...item, id: begun.uploads[index].uploadId, key: begun.uploads[index].key }));
            const sent = await Promise.all(renewed.map((item, index) => upload(item.key, files[index].blob, item.type, () => undefined)));
            if (isStopped || sent.some(isUp => !isUp)) {
                return null;
            }

            // The files move to their new uploads; the old ones are never sent.
            renewed.forEach((item, index) => {
                kept.delete(items[index].id);
                kept.set(item.id, { ...copies[index] as KeptFile, item });
                const copy = localCopies.get(items[index].id);
                if (copy) {
                    localCopies.delete(items[index].id);
                    localCopies.set(item.id, copy);
                }
            });
            return renewed;
        },

        localCopyOf: (id: string): string | null => localCopies.get(id) ?? null,

        links: linkCache,

        release: (items: AttachmentItem[]): void => {
            items.forEach(item => kept.delete(item.id));
        },

        stop: (): void => {
            isStopped = true;
            dependencies.document?.removeEventListener("visibilitychange", onVisibility);
            Array.from(uploading).forEach(request => request.abort());
            uploading.clear();
            schedule();
            asked.clear();
            watched.clear();

            const urls = new Set(localCopies.values());
            trays.forEach(tray => tray.files.forEach(file => {
                if (file.localCopyUrl) {
                    urls.add(file.localCopyUrl);
                }
            }));
            urls.forEach(url => objectUrls.revoke(url));
            localCopies.clear();
            drawnFrom.clear();
            failedPhotos.clear();
            links.clear();
            kept.clear();
            pending.clear();
        }
    };
}
