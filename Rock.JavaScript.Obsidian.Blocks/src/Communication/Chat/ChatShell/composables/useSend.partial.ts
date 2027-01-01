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
// Sending. A message shows at once as the person's own pending row and becomes a timeline
// message when the platform confirms it with its id. A failed send keeps its text on the row so
// the person can send it again; nothing typed is lost to a failure. Each row's identifier goes
// with every try as the send's key, so a retry after a lost confirmation is answered with the
// message the first try posted rather than posting it twice; the live echo of a confirmed send
// is matched by its id. A send into a public or pinned room the person has not joined is refused
// until they join, which is Rock's door, so the sender joins through it and sends again under the
// same key. A reply names its root and whether it is also sent to the conversation, and a quote the
// message it quotes; the row keeps both so every try sends the same message, since the platform
// compares a retry with the key's first try. A reply shown only in its thread never enters the
// conversation's timeline. The send's key travels on every copy of the message, the answer, the
// live copy and each page, so the feeds draw the row and whichever copy arrives as one message,
// and whichever copy lands first settles the send: its row goes and the send resolves, even when
// the answer is lost. A key stands for one text from its first try, since that try may have been
// stored with its answer lost; changed words are a new message under a new key. Once stopped,
// nothing more is sent, a wait to send again sends nothing, and no answer still on its way
// reaches the screen. Each conversation, its threads included, sends one message at a time in the
// order written, so two quick messages on a slow line reach everybody in that order. The rows show
// at once; only the next one's way out waits for the answer to the one before. A forward goes at
// once: its dialog can still be cancelled, and no device keeps its note while it would wait.
import { onBeforeUnmount, reactive, Ref, shallowReactive, watch } from "vue";
import { AttachmentItem, ChatError, DisplayPiece, FailureWords, isFileItem, isGifItem, MessageBlock, PendingMessage, PersonRow, QuotedMessage, QuoteKind, RoomKind, SidebarRow, TimelineMessage } from "../types.partial";
import { sendingQuietMs, sentHoldMs } from "../feedLayout.partial";
import { tokenDuration } from "../ui/brand.partial";
import { failureWords, finalRefusals, finalWords, inRoomKind, isConnectionCause, isRefusedForGood, messageElsewhere, messageForError, readOnlySentence, unavailableCode, unavailableSentence } from "../errors.partial";
import { Timelines } from "./useHistory.partial";
import { maskHeld, MessageMask, sendKey } from "../heldMessage.partial";
import { layOnQuote } from "../revisions.partial";
import type { MessageMotion } from "../messageMotion.partial";
import { ChatSettings } from "./useSession.partial";
import type { Attachments } from "./useAttachments.partial";
import { Drafts, joined, SavedSend } from "./useDrafts.partial";
import { draftWords } from "../messageCopy.partial";
import { Terms, termsNeededCode } from "./useTerms.partial";
import { KeptEdit, quoteKey } from "./useMessageActions.partial";

/** What Rock's Join door answers. */
export type JoinResult = {
    code?: string | null;
    message?: string | null;
    isPending: boolean;
};

/** The refusal of a send into a room the person may join and has not. */
const joinRequiredCode = "authz.join_required";

/** The refusal of a send naming an upload the platform no longer holds. */
const attachmentMissingCode = "rpc.attachment_missing";

/** The refusal of a GIF in a church that has GIFs off, which hides them at once. */
const gifsOffCode = "rpc.gifs_off";

/** The refusal of a GIF whose signed token ran out before the send, which only a new pick can mend. */
const badGifCode = "rpc.bad_gif";

/** The refusal of a send that named its people, into a conversation that holds others by now. */
export const peopleChangedCode = "rpc.people_changed";

/** What the tray says when a send's GIF expired, which the client knows how to mend: pick it again. */
const expiredGifNotice = "That GIF expired. Pick it again to send it.";

/**
 * An expired GIF needs another pick. A late posting refusal needs a durable draft,
 * since a locked box cannot retry and the person needs to copy the words. Words for people the
 * conversation no longer holds alone go back to those people's draft.
 *
 * @param error The refusal.
 *
 * @returns The tray's notice, or null.
 */
function handBackNotice(error: ChatError): string | null {
    if (error.code === "authz.leaders_only" || error.code === peopleChangedCode) {
        return messageForError(error);
    }

    return error.code === badGifCode ? expiredGifNotice : null;
}

/** A try that reached nothing: a call that threw, or one a stopped sender never made. */
const notSent: Extract<SendResult, { ok: false }> = { ok: false, error: { code: "rpc.transport", severity: "failed" } };

/**
 * How many times a send waits and tries again while a join is still reaching the platform, after
 * the first send that follows the join: five sends in all.
 */
const joinWaits = 4;

/**
 * Whether a failed send can never pass on another try.
 *
 * @param error The failure that ended the try.
 * @param isFirstMessage Whether the row is a direct message's first message.
 *
 * @returns True when the row should offer Delete alone.
 */
export function isFinalRefusal(error: ChatError, isFirstMessage: boolean): boolean {
    // A conversation just started may not be on the platform yet, so "not a member" there can
    // still pass once it arrives.
    if (isFirstMessage && error.code === "authz.not_member") {
        return false;
    }

    // Read only and maintenance are not final: the box is closed until the service opens, and
    // the message can then be tried again.
    return isRefusedForGood(error);
}

/**
 * Why a try failed, in words the person can read, or null where nothing was said. A refusal for
 * good always has its sentence; a failure that may be the connection says nothing of its own,
 * since the whole chat's one connection state explains it; any other failure says only what the
 * server wrote for it, or that the session ended.
 *
 * @param error The failure that ended the try.
 * @param isFinal Whether the same text can only be refused again.
 *
 * @returns The words, or null.
 */
function failureReason(error: ChatError, isFinal: boolean): FailureWords | null {
    if (isFinal) {
        return finalWords(messageForError(error));
    }

    if (isConnectionCause(error)) {
        return null;
    }

    return error.text || error.severity === "session" ? failureWords(error) : null;
}

/** What the strip over a composer says for the person's failed sends in the place it types into. */
export type SendFailure = {
    /**
     * How many sends failed there that can still go. A send refused for good says why on its own
     * row and is deleted there, so the strip never counts it; at none the strip is not drawn.
     */
    count: number;

    /**
     * Why, or null where nothing was said: the newest of those sends' reasons. Each message's own
     * reason is also on its Not sent marker.
     */
    reason: FailureWords | null;

    /** Whether any of them can be tried again, which is whenever any is counted. */
    canRetry: boolean;

    /**
     * Every failed send's key there, oldest first, refused ones included, so the box whose place
     * holds a failure can tell it is the one to say it as it happens.
     */
    localIds: string[];
};

/**
 * The latest send to fail: its key, how many failures the sender has had, so each is news once,
 * its row's words, and whether its row says them. Such a one draws no strip, so the box whose
 * place holds it says it from here, in the words its row shows.
 */
export type SendFailureNews = {
    localId: string;
    count: number;

    /** The row's own words for why, where any were said. */
    reason: string | null;

    /** Whether its row says it, so it is said aloud from the row's words rather than the strip's. */
    isRefused: boolean;
};

/**
 * The sends that failed, oldest first, refused for good or not.
 *
 * @param rows The pending and failed sends in one place, oldest first.
 *
 * @returns The failed ones, oldest first.
 */
export function failedSends(rows: PendingMessage[]): PendingMessage[] {
    return rows.filter(row => row.status === "failed");
}

/**
 * Whether a failed send says why on its own row, so nothing else repeats it: one refused for good,
 * and one refused for the chat terms, whose row offers to read them.
 *
 * @param row The failed send.
 *
 * @returns True when its row draws the sentence.
 */
export function isSaidOnRow(row: PendingMessage): boolean {
    return !!row.refusal || row.errorCode === termsNeededCode;
}

/**
 * The sends a strip speaks for: every failed one whose own row does not, oldest first, so Try again
 * lands them in the order they were written and Delete drops only those. The others keep their
 * row and sentence until their own marker sends or deletes them.
 *
 * @param rows The pending and failed sends in one place, oldest first.
 *
 * @returns The ones to send again or drop.
 */
export function retryableSends(rows: PendingMessage[]): PendingMessage[] {
    return failedSends(rows).filter(row => !isSaidOnRow(row));
}

/**
 * What the strip over a composer says, from the person's sends in the place its box types into.
 *
 * @param rows The pending and failed sends there, oldest first.
 *
 * @returns The strip's words, or null while nothing failed.
 */
export function sendFailure(rows: PendingMessage[]): SendFailure | null {
    const failed = failedSends(rows);
    if (failed.length === 0) {
        return null;
    }

    const retryable = retryableSends(rows);

    return {
        count: retryable.length,
        // one that only waited behind a failure was never asked, so it has no answer to give a reason
        reason: retryable.filter(row => !row.isUntried).pop()?.reason ?? null,
        canRetry: retryable.length > 0,
        localIds: failed.map(row => row.localId)
    };
}

/**
 * Whether the conversation draws a send: every message, and a reply only when it was also sent
 * there. The thread draws its replies whatever they chose.
 *
 * @param row The send.
 *
 * @returns True when the conversation's feed draws it.
 */
export function isInConversation(row: PendingMessage): boolean {
    return typeof row.parentId !== "number" || row.isShownInChannel === true;
}

/**
 * Whether the conversation's strip speaks for a send: each one the conversation draws, except a
 * reply whose thread is open in the drawer, which speaks for it there. One failure has one strip,
 * so it is said once and its Delete is in one place.
 *
 * @param row The send.
 * @param openThreadRootId The root of the thread open in the drawer, or null while none is.
 *
 * @returns True when the conversation's strip holds it.
 */
export function isOwnedByConversation(row: PendingMessage, openThreadRootId: number | null): boolean {
    return isInConversation(row) && (openThreadRootId === null || row.parentId !== openThreadRootId);
}

/** The person's own words that chat could not place, for one notice to give back. */
export type WordsBack = {
    sentence: string;

    /** All of them as they read, oldest first; blank for files alone. */
    words: string;
};

/** How much of a message its notice shows, enough to know it by. */
const knownByLength = 32;

/** What a person wrote that a notice tells of. */
export type OwnWords = "message" | "edit";

/** One message or edit by its first words, or several by their number. */
function named(what: OwnWords, texts: string[]): string {
    if (texts.length > 1) {
        return `${texts.length} ${what}s`;
    }
    const text = texts[0].replace(/\s+/g, " ").trim();
    // by whole characters, so an emoji is never cut in two, and by whole words where there are any
    const characters = Array.from(text);
    const start = characters.length > knownByLength ? `${characters.slice(0, knownByLength + 1).join("").replace(/\s\S*$/, "")}…` : text;
    return start ? `your ${what} “${start}”` : `your ${what}`;
}

/** What a send or an edit says that reached the platform after its room was lost to the person. */
export function placedSentence(what: OwnWords, words: string): string {
    return capitalized(`${named(what, [words])} was ${what === "message" ? "sent" : "saved"}.`);
}

function capitalized(sentence: string): string {
    return sentence.charAt(0).toUpperCase() + sentence.slice(1);
}

/**
 * What a person is told of their words whose room is lost to them, and the words themselves: their
 * own alone, never what they quoted.
 *
 * @param rows Their sends there that failed, oldest first.
 * @param edits Their edits there not saved.
 * @param notes Their notes to messages forwarded from there, in no conversation.
 *
 * @returns The notice's sentence and the words, or null with nothing to give back.
 */
export function wordsBack(rows: PendingMessage[], edits: KeptEdit[], notes: string[]): WordsBack | null {
    // A row read back from the device never heard its answer, whatever it is refused for since.
    const isAnswered = (row: PendingMessage): boolean => !!row.isUntried || row.startedAt !== undefined && row.errorCode !== null && !isConnectionCause({ code: row.errorCode, severity: "failed" });
    const sent = [
        ...rows.map(row => ({ words: draftWords(row.body, row.mentions ?? []), isKnown: isAnswered(row) })),
        ...notes.map(words => ({ words, isKnown: true }))
    ];
    const changed = edits.map(edit => ({ words: draftWords(edit.text, edit.pieces ?? []), isKnown: !edit.isUnsure }));
    const wordsOf = (some: typeof sent, isKnown: boolean): string[] => some.filter(one => one.isKnown === isKnown).map(one => one.words);
    const [refused, unknown, unsaved, unsure] = [wordsOf(sent, true), wordsOf(sent, false), wordsOf(changed, true), wordsOf(changed, false)];
    const sentences = [
        refused.length ? `${named("message", refused)} ${refused.length > 1 ? "weren't" : "wasn't"} sent.` : "",
        unknown.length ? `couldn't confirm that ${named("message", unknown)} ${unknown.length > 1 ? "were" : "was"} sent.` : "",
        unsaved.length ? `${named("edit", unsaved)} ${unsaved.length > 1 ? "weren't" : "wasn't"} saved.` : "",
        unsure.length ? `couldn't confirm that ${named("edit", unsure)} ${unsure.length > 1 ? "were" : "was"} saved.` : ""
    ].filter(sentence => sentence);

    return sentences.length ? { sentence: sentences.map(capitalized).join(" "), words: joined(...[...sent, ...changed].map(one => one.words)) } : null;
}

/** What the platform's send answers. */
export type SendResult =
    | { ok: true, id: number, createdAt: string, isDeleted?: boolean, notice?: string | null, pieces?: DisplayPiece[] | null, blocks?: MessageBlock[] | null, attachments?: AttachmentItem[] | null }
    | { ok: false, error: ChatError };

/**
 * Whether the composer takes a message in this service state. The database refuses a write in
 * read only and maintenance whatever the client does; closing the composer only saves the
 * person typing something that cannot be sent.
 *
 * @param serviceState The service state from the settings.
 *
 * @returns True when a message can be written.
 */
export function isComposerOpen(serviceState: string): boolean {
    return serviceState !== "read_only" && serviceState !== "maintenance";
}

/**
 * Why the person cannot post in a room, which locks its composer; null where they can. In the
 * server's words, but for a direct message whose people cannot be written to. Refreshed service
 * settings can close every composer before its sidebar row catches up. The join bar and
 * maintenance keep their own sentences.
 *
 * @param row The room's sidebar row, or null with no room.
 * @param service The latest service state and its banner, including for a new conversation.
 *
 * @returns The sentence, or null.
 */
export function lockedReason(row: Pick<SidebarRow, "can_post" | "can_post_code" | "can_post_reason"> | null, service?: ChatSettings["service"]): string | null {
    const code = row?.can_post_code ?? null;
    if (code === unavailableCode) {
        return unavailableSentence;
    }

    if (row?.can_post === false && code !== "authz.join_required" && code !== "rpc.maintenance") {
        return row.can_post_reason?.trim() || (code === "rpc.read_only" ? readOnlySentence : "You can't post in this conversation.");
    }

    return service?.state === "read_only" ? service.banner?.trim() || readOnlySentence : null;
}

/** What stands in the reply box's place in a thread whose first message was deleted, which the platform takes no reply to. */
export const closedThreadSentence = "The first message was deleted, so this thread takes no more replies.";

/**
 * What the composer's box holds after it hands its text over. A failed ordinary send keeps its
 * text on its own row with a retry, so the box empties; a draft's first message has no row in a
 * feed yet, so the box keeps it while the shell says so.
 *
 * @param text The text handed over.
 * @param isTextKept Whether the shell keeps it in the box.
 *
 * @returns The text left in the box.
 */
export function textAfterSend(text: string, isTextKept: boolean): string {
    return isTextKept ? text : "";
}

/** Shown when a browser cannot make a send key no one else could guess, so nothing was sent. */
export const noKeySentence = "This browser cannot send messages securely. Try a current browser.";

/**
 * Whether this browser can make a send key. Without one a send makes no row, so the text has
 * nowhere to wait but the composer's box.
 *
 * @returns True when the browser has a cryptographic generator.
 */
export function canMakeSendKey(): boolean {
    const crypto = globalThis.crypto;
    return typeof crypto?.randomUUID === "function" || typeof crypto?.getRandomValues === "function";
}

/**
 * A fresh identifier for a pending row. It is also the send's key, which the platform stores as
 * a UUID and every copy of the message carries, live copies included, so other members of the
 * room see it. Only the browser's cryptographic generator makes one: a key anyone could predict
 * would let them take a person's next key first.
 *
 * @returns A version 4 UUID, or null when the browser has no cryptographic generator.
 */
export function newLocalId(): string | null {
    const crypto = globalThis.crypto;
    if (typeof crypto?.randomUUID === "function") {
        return sendKey(crypto.randomUUID());
    }

    if (typeof crypto?.getRandomValues !== "function") {
        return null;
    }

    const bytes = crypto.getRandomValues(new Uint8Array(16));
    // The version and variant bits of a version 4 UUID, as RFC 9562 sets them.
    bytes[6] = (bytes[6] & 0x0f) | 0x40;
    bytes[8] = (bytes[8] & 0x3f) | 0x80;
    const hex = Array.from(bytes, b => b.toString(16).padStart(2, "0")).join("");

    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

/**
 * The send's arguments for what a message carries: a GIF goes as the token the platform's search
 * signed it with, which the platform builds the stored GIF from; files go as their uploads.
 *
 * @param items What the message carries, or nothing.
 *
 * @returns The arguments to add to the send's own.
 */
export function mediaArgs(items: AttachmentItem[] | undefined): Record<string, unknown> {
    const gif = items?.find(isGifItem);
    if (gif?.token) {
        return { p_gif: gif.token };
    }

    const files = items?.filter(isFileItem) ?? [];
    return files.length > 0 ? { p_attachments: files.map(file => file.id) } : {};
}

/**
 * What a message carries as the timeline keeps it: a GIF without the token it was sent with,
 * which is the sender's alone and of no use once the message is stored.
 */
function storedMedia(items: AttachmentItem[]): AttachmentItem[] {
    return items.map(item => {
        if (!isGifItem(item) || item.token === undefined) {
            return item;
        }

        const { token: _token, ...stored } = item;
        return stored;
    });
}

/** A reply's place: the root it answers, and whether it is also sent to the conversation. */
export type ReplyTarget = {
    parentId: number;
    isShownInChannel: boolean;
};

/**
 * How a send's quote crosses from another room, a forward or a reply in a direct message, with the
 * original as its card draws it: the platform lets a quote with a kind name a message outside the
 * room, and the row draws the original at once from what the person saw.
 */
export type QuoteCrossing = {
    kind: QuoteKind;
    quoted: QuotedMessage;

    /** The original's room, which a quote waiting in a box is read again from. */
    channelId?: string;
};

/** What the sender reaches outside itself. */
export type SenderDependencies = {
    drafts?: Drafts;

    /** The files and GIFs in the boxes, which are for the same people as the words beside them. */
    media?: Pick<Attachments, "keepFor" | "peopleOf">;

    /**
     * Sends a text message to a channel, with the key that makes a retry safe, as a reply when one
     * is named, quoting a message when one is named, carrying the files uploaded for it, and
     * naming how the quote crossed from another room when it did, and the people it is only for
     * when New message sent it.
     */
    send: (channelId: string, body: string, key?: string, reply?: ReplyTarget, quotedMessageId?: number, attachments?: AttachmentItem[], quoteKind?: QuoteKind, people?: PersonRow[]) => Promise<SendResult>;

    /**
     * Uploads a send's files again when the platform no longer holds an upload, answering the
     * files under their new uploads, or null when they could not be. Without it the refusal stands.
     */
    reupload?: (channelId: string, attachments: AttachmentItem[]) => Promise<AttachmentItem[] | null>;

    /** The timelines a confirmed message is put into. */
    timelines: Pick<Timelines, "upsert" | "copies" | "revisions">;

    /** What the reader may see of a message, applied to the quotes rows carry. */
    mask: MessageMask;
    threadCopy?: (channelId: string, id: number) => TimelineMessage | undefined;

    /** A confirmed reply, for the open thread to put in place without waiting for its live copy. */
    onReplyConfirmed?: (channelId: string, message: TimelineMessage) => void;

    /**
     * Rock's Join door, for a send refused until the person joins a public or pinned room.
     * Without it the refusal stands.
     */
    join?: (channelId: string) => Promise<JoinResult>;

    /** Whether the page knows, as they press Send, that the person is not in a room: only what a guest writes may join it. */
    isKnownGuest?: (channelId: string) => boolean;

    /**
     * Waits before a send is tried again while a join is still reaching the platform; a short
     * doubling wait by default.
     */
    waitBeforeResend?: (attempt: number) => Promise<void>;

    /**
     * The message whose quote a place's send just took, as held, read as the send's row goes up so
     * the row draws its quote at once. Without it the quote waits for the platform's copy.
     */
    quoteTaken?: (channelId: string, parentId: number | undefined) => TimelineMessage | undefined;

    /**
     * The time of the newest message held where a send's row is drawn, in epoch milliseconds, or
     * null where none is: the conversation, and a reply's open thread. A send refused for good is
     * stamped with it, so its row stays where it failed. Without it the row stays last.
     */
    newestHeldAt?: (channelId: string, parentId: number | undefined) => number | null;

    /**
     * The mention pieces of the chips in a place's box as it is sent, read as the send's row goes
     * up so the row draws each chip's look. Without it a mention is drawn as plain text.
     */
    mentionsTyped?: (channelId: string, parentId: number | undefined) => readonly DisplayPiece[];

    /** The person sending, as the platform knows them. */
    personAliasGuid: string;

    /**
     * The save of a status choice of hers still being saved, or null with none: a message waits
     * for it, so it never carries the status she just left. The status settings bound the wait.
     * Without it a send waits for nothing.
     */
    statusSaving?: () => Promise<void> | null;

    /**
     * What kind of room a channel is, where the shell knows, so a refusal is worded for a person,
     * a group or a channel. Without it, or for a room it does not know, the server's words stand.
     */
    roomKind?: (channelId: string) => RoomKind | null | undefined;

    /** Lets go of what a refusal for the chat terms says, once the person has agreed to them. */
    untilAgreed?: Terms["untilAgreed"];

    /**
     * A send was refused by something about the room itself, one of the contract's room refusals,
     * which closes the room to posting. The shell writes it into the room's posting fields, the
     * ones the sidebar read owns, so the composer locks at once and the next read replaces it.
     */
    onRoomRefused?: (channelId: string, error: ChatError) => void;

    /** A fresh identifier for a pending row, a UUID, since it is also the send's key; null when none can be made. */
    newLocalId: () => string | null;

    /** Told of each new send as its row is put up, so the row rises once and no copy of its message rises again. Required, so a store wired without the record does not compile rather than losing every motion. */
    motion: Pick<MessageMotion, "sent">;

    /** The platform refused a GIF because the church has GIFs off, which hides them at once. */
    onGifsOff?: () => void;

    /** The platform's own answer that a send is stored, before any other copy of it arrived. */
    onStored?: (row: PendingMessage) => void;

    /**
     * Returns a refused send to the box that supplied it and drops its pending row.
     */
    onHandBack?: (row: PendingMessage, notice: string) => void;
};

/** How one try of a message that is tried again on its own is sent. */
export type SendTry = {
    /** An existing conversation must open before its message can leave. */
    opening?: Promise<boolean>;

    /** The people it is for and nobody else, which the platform holds it to. */
    people?: PersonRow[];

    /** The row every try shares, so they carry one key and the person sees one message. */
    localId: string;

    /** False while another try is still to come, so a failure keeps the row sending. */
    isLast: boolean;
};

/** A forward keeps its own failed row, including confirmation by a later live copy. */
export type ForwardSendResult = { ok: true } | {
    ok: false;
    text: string | null;
    error?: ChatError;
    key?: string;
    isConfirmed?: () => boolean;
};

/** Another send than the ordinary one, and the thread it answers, or null. */
export type PreparedSend = { rootId: number | null, send: () => Promise<SendResult> };

/** How words another box holds went, by the platform's own answer. */
export type PreparedSendResult = { ok: true } | { ok: false, error: ChatError };

/** The sender a shell holds. */
export type Sender = {
    /** Whether any room still has an unconfirmed send, including one waiting for retry. */
    readonly hasPending: boolean;

    /** Whether a send still unconfirmed carries files, which only this page holds. */
    readonly hasFiles: boolean;

    /** Whether a row ever took this send, even if it has since landed or been discarded. */
    hasQueued: (localId: string) => boolean;

    /** The person's pending and failed rows in a channel, oldest first. */
    pending: (channelId: string) => PendingMessage[];

    /** The unsent rows that draw a quote, a forward's among them. */
    quoting: () => PendingMessage[];

    /** The failed rows asked for, oldest first. A forward's note stays the forward dialog's. */
    failedRows: (isAsked: (row: PendingMessage) => boolean) => PendingMessage[];

    /** The conversations holding a message that failed and has not gone since. It changes only as one of them comes or goes, so no other send redraws the list. */
    readonly notSentIn: ReadonlySet<string>;

    /** The people the words in a conversation's box are for and nobody else, or undefined where they are for whoever is there. */
    peopleFor: (channelId: string) => PersonRow[] | undefined;

    /** A guest who joined a room is leaving it: what they wrote there before never puts them back. */
    endGuest: (channelId: string) => void;

    /**
     * Sends a message. Resolves true as soon as any copy of it reaches the page, or the platform
     * answers it. Blank text sends nothing. A try names the row it shares with the message's other
     * tries, and sends that row's own text whatever text it is given; a reply names its root, and
     * a quote the message it quotes. A quote that crosses from another room names how, and is a
     * message with no text of its own: a forward's note is optional.
     */
    send: (channelId: string, body: string, attempt?: SendTry, reply?: ReplyTarget, quotedMessageId?: number, attachments?: AttachmentItem[], crossing?: QuoteCrossing, onQueued?: () => void) => Promise<boolean>;

    /** Returns this attempt's outcome even when another send fails in the same room. */
    sendForward: (channelId: string, note: string, originalId: number, crossing: QuoteCrossing, key?: string) => Promise<ForwardSendResult>;

    /**
     * Sends words another box holds, under the key it keeps for them. They are posted only once the
     * platform answers so: a copy on the page may be other words another window sent. A refused
     * send leaves no row, since its words go back to that box. A message the person's own AI
     * prepared names the thread it answers and the platform's own send of it.
     */
    sendPrepared: (channelId: string, body: string, key: string, by?: PreparedSend, people?: PersonRow[]) => Promise<PreparedSendResult>;

    /**
     * Sends failed rows again, oldest first, each in its turn in its conversation, so they land in
     * the order they were written. Every one shows as sending at once. A row refused for good, or
     * not failed, is left out. Resolves true when every one went, false when one failed or none
     * could go.
     */
    retryAll: (localIds: string[]) => Promise<boolean>;

    /** The latest send to fail, or null before any has. */
    lastFailure: () => SendFailureNews | null;

    /** Drops a failed row. */
    discard: (localId: string) => void;

    /**
     * A copy of a message reached the page: put in a timeline, or in the open thread. One sent
     * under a key of this session settles that send.
     */
    landed: (message: Pick<TimelineMessage, "id" | "client_key">) => void;

    /**
     * Another tab changed the messages of a place that have not gone: one that failed there shows
     * here too, and one sent or deleted there goes from here.
     */
    follow: (place: string, sends: SavedSend[]) => void;

    /** Takes nothing more to send; what was already taken still goes. */
    close: () => void;

    /** Ends every send for good: nothing more goes out, and nothing still on its way is written. */
    stop: () => void;
};

/**
 * Creates the sender.
 *
 * @param dependencies What the sender reaches outside itself.
 *
 * @returns The sender.
 */
export function createSender(dependencies: SenderDependencies): Sender {
    const rows = reactive<PendingMessage[]>([]) as PendingMessage[];
    // Every key this session sent under, kept for the session, so any copy of one of its messages settles its send.
    const sentKeys = new Set<string>();
    dependencies.drafts?.unsent().forEach(saved => restore(saved));

    /** Puts up a message the device holds that did not go, from before this page or from another tab still open. */
    function restore(saved: SavedSend, isFromOtherTab = false): void {
        const { localId, channelId, body, parentId, isShownInChannel, quotedMessageId, quoteKind, mentions, people, isGuest } = saved;
        const row: PendingMessage = {
            localId, channelId, body, parentId, isShownInChannel, quotedMessageId, quoteKind, mentions, people,
            status: "failed", errorCode: null,
            ...(isGuest ? { isGuest } : {}),
            ...(isFromOtherTab ? { isFromOtherTab } : {})
        };
        if (saved.refusal) {
            Object.assign(row, refusedAs(saved.refusal), { startedAt: saved.at, anchorAt: saved.anchorAt });
        }
        else if (saved.hadMedia) {
            // A caption must never travel alone in place of the message the person submitted.
            row.errorCode = attachmentMissingCode;
            row.refusal = { code: attachmentMissingCode, severity: "failed" };
            row.reason = finalWords(isFromOtherTab
                ? "The file is in another tab. Try again there, or remove this and attach it again."
                : "A file didn't finish uploading. Remove it and attach it again.");
        }
        rows.push(row);
        sentKeys.add(localId);
    }

    /** What a row refused for good says of it. */
    function refusedAs(refusal: ChatError): Pick<PendingMessage, "errorCode" | "refusal" | "reason"> {
        return { errorCode: refusal.code, refusal, reason: failureReason(refusal, true) ?? undefined };
    }

    /** Drops a failed row another tab sent or deleted, true where one did. */
    function dropIfGone(row: PendingMessage): boolean {
        if (dependencies.drafts?.holdsSend(row) ?? true) {
            return false;
        }
        const index = rows.indexOf(row);
        if (index >= 0) {
            rows.splice(index, 1);
        }
        return true;
    }

    const failures = reactive<{ last: SendFailureNews | null }>({ last: null });

    const notSentIn = shallowReactive(new Set<string>());
    // a forward's note is the forward dialog's to say
    const stopWatchingFailures = watch(() => new Set(rows.filter(row => (row.status === "failed" || row.isRetry) && row.quoteKind !== "forward").map(row => row.channelId)), now => {
        notSentIn.forEach(channelId => now.has(channelId) || notSentIn.delete(channelId));
        now.forEach(channelId => notSentIn.add(channelId));
    }, { flush: "sync", immediate: true });

    // A row carries its own copy of the quote, since a read may replace the message it came from.
    const { revisions } = dependencies.timelines;
    revisions.register(dependencies.mask, (_channelId, id) => {
        for (const row of rows) {
            if (row.quoted?.id === id) {
                row.quoted = layOnQuote(revisions.ledger, row.quoted);
            }
        }
    },
    // a row is the person's own words, which wait for them whatever becomes of the room
    () => { },
    () => maskHeld(rows.flatMap(row => row.quoted ?? []), dependencies.mask));

    // The id each key's message landed under. A key in here is posted, whatever an answer still
    // on its way says: the answer may have been lost, or refused a replay of a different text.
    const landedKeys = new Map<string, number>();

    // The try in flight under each key, ended the moment a copy of its message lands.
    const inFlight = new Map<string, () => void>();

    // The last send in each conversation's line, while any is out: the next one waits for it.
    const lines = new Map<string, Promise<unknown>>();

    // The turn each row in a line has now, waiting or out. One whose message landed, whose line
    // stopped or that was tried again since has lost the turn it waited for, and does not go in it.
    const turns = new Map<PendingMessage, { isOut: boolean }>();
    const waitBeforeResend = dependencies.waitBeforeResend
        ?? ((attempt: number): Promise<void> => new Promise(resolve => setTimeout(resolve, 250 * 2 ** attempt)));

    let isStopped = false;

    // Whether nothing more is taken to send, though what was taken may still go.
    let isClosed = false;

    /**
     * Sends a row's text once, under its key, after a status choice of hers still being saved;
     * a stopped sender sends nothing.
     */
    async function sendOnce(row: PendingMessage, send = (): Promise<SendResult> => sendRow(row)): Promise<SendResult> {
        if (isStopped) {
            return notSent;
        }

        // the platform reads her status as the message arrives, so a choice she just made goes first
        const statusSaving = dependencies.statusSaving?.();
        if (statusSaving) {
            await statusSaving;
            if (isStopped) {
                return notSent;
            }
        }

        // A send that rejects is a failure like any other, so its row ends failed with a Retry
        // and a Discard rather than sending for good.
        try {
            return await send();
        }
        catch {
            return notSent;
        }
    }

    /** The ordinary send of a row. */
    function sendRow(row: PendingMessage): Promise<SendResult> {
        // read off the row, so a retry sends the same reply the first try did
        const reply = typeof row.parentId === "number" ? { parentId: row.parentId, isShownInChannel: row.isShownInChannel === true } : undefined;
        if (row.people) {
            return dependencies.send(row.channelId, row.body, row.localId, reply, row.quotedMessageId, row.attachments, row.quoteKind, row.people);
        }
        if (row.quoteKind) {
            return dependencies.send(row.channelId, row.body, row.localId, reply, row.quotedMessageId, row.attachments, row.quoteKind);
        }
        if (row.attachments?.length) {
            return dependencies.send(row.channelId, row.body, row.localId, reply, row.quotedMessageId, row.attachments);
        }
        return typeof row.quotedMessageId === "number"
            ? dependencies.send(row.channelId, row.body, row.localId, reply, row.quotedMessageId)
            : dependencies.send(row.channelId, row.body, row.localId, reply);
    }

    /**
     * The people a send is for and nobody else. What stood in the box as such a send was refused is
     * for its people, and while a row that names its people is unsent, so is what is written after it.
     * Another tab may hold that row or have had it refused, so the device is asked where nothing here says.
     */
    function peopleFor(channelId: string, parentId?: number, attachments: AttachmentItem[] = [], attempt?: SendTry): PersonRow[] | undefined {
        const own = attempt ? attempt.people : dependencies.drafts?.of(quoteKey(channelId, parentId)).people ?? dependencies.media?.peopleOf(attachments);
        return own ?? rows.find(row => row.channelId === channelId && row.people && !row.refusal)?.people
            ?? dependencies.drafts?.peopleWaiting(channelId, parentId);
    }

    /** The person was in the room since: nothing written there before joins them again. */
    function endGuest(channelId: string): void {
        rows.filter(row => row.channelId === channelId).forEach(row => delete row.isGuest);
    }

    /**
     * Joins the row's room through Rock and sends again under the same key. A join Rock made
     * but the platform has not taken yet is refused as not joined, so the send waits and tries
     * again a few times before the row fails.
     */
    async function joinAndResend(row: PendingMessage, join: (channelId: string) => Promise<JoinResult>): Promise<SendResult> {
        let joined: JoinResult;
        try {
            joined = await join(row.channelId);
        }
        catch {
            return { ok: false, error: { code: "door.unreachable", severity: "failed" } };
        }

        if (joined.code !== "ok") {
            return { ok: false, error: { code: joined.code ?? "door.unavailable", severity: "permission", text: joined.message ?? null } };
        }

        // in the room now, so whoever is refused as out of it again was taken out or left
        endGuest(row.channelId);

        let result = await sendOnce(row);
        for (let attempt = 0; attempt < joinWaits && !result.ok && result.error.code === joinRequiredCode; attempt++) {
            await waitBeforeResend(attempt);
            result = await sendOnce(row);
        }

        return result;
    }

    /**
     * Lets a row go once its message is on the page, naming the id it became, since the row's
     * going is the only sign of which message it became.
     */
    function settle(row: PendingMessage, messageId: number): void {
        row.confirmedId = messageId;
        const index = rows.indexOf(row);
        if (index >= 0) {
            rows.splice(index, 1);
            dependencies.drafts?.updateSend(row, "remove");
        }
    }

    /**
     * Sets a row to sending, stamping when. A row already sending keeps its stamp, since a retry
     * queue marks every row at once and each then waits its turn to be delivered.
     */
    function markSending(row: PendingMessage): void {
        if (row.status !== "sending" || row.startedAt === undefined) {
            row.startedAt = Date.now();
        }
        if (row.status === "failed") {
            row.isRetry = true;
        }
        row.status = "sending";
    }

    /** Runs a send once those ahead of it in its conversation are done, with none ahead at once; null when it lost its turn meanwhile. */
    async function inTurn<T>(row: PendingMessage, run: () => Promise<T>): Promise<T | null> {
        const turn = { isOut: false };
        turns.set(row, turn);
        const start = async (): Promise<T | null> => {
            if (turns.get(row) !== turn) {
                return null;
            }
            turn.isOut = true;
            return run();
        };
        const ahead = lines.get(row.channelId);
        // another tab may have deleted it while it waited
        const startWaiting = async (): Promise<T | null> => dropIfGone(row) ? null : start();
        const done = ahead ? ahead.then(startWaiting, startWaiting) : start();
        lines.set(row.channelId, done);
        try {
            return await done;
        }
        finally {
            if (turns.get(row) === turn) {
                turns.delete(row);
            }
            if (lines.get(row.channelId) === done) {
                lines.delete(row.channelId);
            }
        }
    }

    /**
     * Sends a row's text, in its turn unless it is in no line, and settles the row at whichever
     * comes first: the answer, or a copy of its message landing, which also lets the next one go.
     * The answer still goes on after a copy settled the row, so what only it carries, the server's
     * notice, reaches the message.
     */
    async function deliver(row: PendingMessage, isLast = true, opening?: Promise<boolean>, isInLine = true): Promise<boolean> {
        if (isStopped) {
            return false;
        }

        markSending(row);
        let endTry!: () => void;
        const copyLanded = new Promise<boolean>(resolve => endTry = () => resolve(true));
        inFlight.set(row.localId, endTry);

        const go = (): Promise<boolean> => Promise.race([tryRow(row, isLast, opening), copyLanded]);

        try {
            return await Promise.race([isInLine ? inTurn(row, go) : go(), copyLanded]) === true;
        }
        finally {
            // a later try under the same key has its own
            if (inFlight.get(row.localId) === endTry) {
                inFlight.delete(row.localId);
            }
        }
    }

    /** One try of a row whose turn it is. */
    async function tryRow(row: PendingMessage, isLast: boolean, opening?: Promise<boolean>): Promise<boolean> {
        row.errorCode = null;
        delete row.isUntried;
        delete row.refusal;
        delete row.anchorAt;
        delete row.reason;

        try {
            return await answer(row, isLast, opening);
        }
        catch (error) {
            console.error("Chat error completing a send", error);
            // A copy may already have settled this try. Otherwise keep the original key
            // for Retry, since the server may have accepted the message before we failed.
            if (landedKeys.has(row.localId)) {
                return true;
            }
            if (!isStopped && isLast && row.status === "sending") {
                row.status = "failed";
                tellFailure(row);
            }
            return false;
        }
    }

    /**
     * Tell the strip once the row has its failure words. Unless it was refused for good, the rows
     * waiting behind it stand as failed with it: sent now, they would land ahead of it. The device
     * keeps each as failed, with what a refusal for good said, so every tab and the next page show it.
     */
    function tellFailure(row: PendingMessage): void {
        if (!row.refusal && turns.get(row)?.isOut) {
            for (const [waiting, turn] of turns) {
                if (waiting.channelId === row.channelId && !turn.isOut) {
                    turns.delete(waiting);
                    waiting.status = "failed";
                    if (!dropIfGone(waiting)) {
                        dependencies.drafts?.updateSend(waiting, "keep");
                    }
                }
            }
        }
        if (dropIfGone(row)) {
            return;
        }
        dependencies.drafts?.updateSend(row, "keep");
        failures.last = { localId: row.localId, count: (failures.last?.count ?? 0) + 1, reason: row.reason?.alone ?? null, isRefused: isSaidOnRow(row) };
    }

    /** Sends a row's text and settles the row by the platform's answer. */
    async function answer(row: PendingMessage, isLast: boolean, opening?: Promise<boolean>): Promise<boolean> {
        // The row already owns the words while the conversation opens. A failed open
        // leaves the same failed row as a request that never reached the platform.
        let result = opening && !await opening ? notSent : await sendOnce(row);
        // Joining is for a message still to be sent, by a person who chose to write in a room they were not in.
        if (!result.ok && result.error.code === joinRequiredCode && dependencies.join && row.isGuest && !isStopped && !landedKeys.has(row.localId)) {
            result = await joinAndResend(row, dependencies.join);
        }

        // Stopped while a try or a wait was out: whatever it answered, nothing more is sent or written.
        if (isStopped) {
            return false;
        }

        // The platform no longer holds an upload, so nothing was stored: the files go up again
        // from the copies kept, and the message goes once more under its key with the new ones.
        if (!result.ok && result.error.code === attachmentMissingCode && row.attachments?.length && dependencies.reupload) {
            const renewed = await dependencies.reupload(row.channelId, row.attachments);
            if (renewed) {
                row.attachments = renewed;
                result = await sendOnce(row);
            }
        }

        if (isStopped) {
            return false;
        }

        if (landedKeys.has(row.localId)) {
            if (result.ok) {
                confirm(row, result);
            }
            return true;
        }

        if (!result.ok) {
            // Another try is coming on its own, so the row is not offered for a retry yet.
            if (!isLast) {
                return false;
            }
            if (result.error.code === gifsOffCode) {
                dependencies.onGifsOff?.();
            }
            row.status = "failed";
            row.errorCode = result.error.code;
            // The hand-back drops the row, so no news may name it: it comes before the failure is told.
            if (finalRefusals.roomRefusals.includes(result.error.code)) {
                dependencies.onRoomRefused?.(row.channelId, inRoomKind(result.error, dependencies.roomKind?.(row.channelId)));
            }
            if (result.error.code === peopleChangedCode && row.people) {
                // What she wrote meanwhile was for the same people: she has yet to be told of the others.
                dependencies.drafts?.keepFor(row);
                dependencies.media?.keepFor(row.channelId, row.people);
            }
            // Another tab sent or deleted it meanwhile, so nothing here is left to say or give back.
            if (dropIfGone(row)) {
                return false;
            }
            // The forward dialog owns its note and keeps it on refusal.
            // New message takes words alone, so a file, a quote or a reply for people since joined stays a row.
            const isKept = row.quoteKind === "forward" || result.error.code === peopleChangedCode && (!!row.attachments?.length || row.parentId !== undefined || row.quotedMessageId !== undefined);
            const notice = dependencies.onHandBack && !isKept ? handBackNotice(result.error) : null;
            if (notice !== null) {
                dependencies.onHandBack?.(row, notice);
                return false;
            }
            // The kind of room is stamped as the row ends, the one moment the refusal is in hand,
            // so the row, the strip and the toast all word it for that kind.
            const error = inRoomKind(result.error, dependencies.roomKind?.(row.channelId));
            const isFinal = isFinalRefusal(error, row.isFirstMessage === true);
            if (isFinal) {
                row.refusal = error;
                // It can never go, so it keeps its place in time from here on; a row that can
                // still go stays last, so no message landing mid-try or Try again moves it.
                if (dependencies.newestHeldAt) {
                    row.anchorAt = dependencies.newestHeldAt(row.channelId, row.parentId ?? undefined) ?? 0;
                }
            }
            const reason = failureReason(error, isFinal);
            if (reason) {
                row.reason = reason;
            }
            if (error.code === termsNeededCode) {
                // from then on it stands as any other not sent
                dependencies.untilAgreed?.(() => {
                    row.errorCode = null;
                    delete row.reason;
                });
            }
            tellFailure(row);
            return false;
        }

        confirm(row, result);
        return true;
    }

    /** Puts the message the platform answered on the page in its row's place. */
    function confirm(row: PendingMessage, result: Extract<SendResult, { ok: true }>): void {
        // A page or live copy may already reflect an edit or deletion. Only the notice is new.
        if (landedKeys.has(row.localId)) {
            if (result.notice && result.id === landedKeys.get(row.localId)) {
                const held = dependencies.timelines.copies(row.channelId, result.id);
                const thread = dependencies.threadCopy?.(row.channelId, result.id);
                for (const copy of thread ? held.concat(thread) : held) {
                    copy.notice = result.notice;
                }
            }
            return;
        }

        // Deleted elsewhere since a first try whose answer was lost: nobody is shown it any more,
        // so its row goes and no message takes its place.
        if (result.isDeleted) {
            dependencies.onStored?.(row);
            landed({ id: result.id, client_key: row.localId });
            return;
        }

        // The confirmed message goes in before the row comes out, so the person never sees
        // their message disappear between the two.
        const isReply = typeof row.parentId === "number";
        const confirmed: TimelineMessage = {
            id: result.id,
            ...(isReply ? { parent_id: row.parentId, shown_in_channel: row.isShownInChannel === true } : {}),
            // named at once with the preview taken with it, so the quote never reads as gone
            // before the live copy brings the platform's preview
            ...(typeof row.quotedMessageId === "number" ? { quoted_message_id: row.quotedMessageId } : {}),
            ...(row.quoted ? { quoted: row.quoted } : {}),
            person_alias_guid: dependencies.personAliasGuid,
            sender_listed: true,
            message_type: "text",
            // blank text with files is stored as no text
            body: row.body.trim() === "" ? null : row.body,
            // the pieces the server built, so a mention shows as one before the event arrives
            pieces: result.pieces ?? null,
            blocks: result.blocks ?? null,
            // the files as stored, under the keys the platform answered
            ...(row.attachments?.length ? { attachments: storedMedia(result.attachments ?? row.attachments) } : {}),
            created_at: result.createdAt,
            notice: result.notice ?? null,
            client_key: row.localId
        };
        if (isReply) {
            dependencies.onReplyConfirmed?.(row.channelId, confirmed);
        }
        // a reply shown only in its thread is the thread's, never a row of the conversation
        if (!isReply || row.isShownInChannel === true) {
            dependencies.timelines.upsert(row.channelId, confirmed);
        }

        dependencies.onStored?.(row);

        // Where the timelines and the thread report what lands this has settled already; it is
        // said here too, so a send with no thread open to hold its reply still settles.
        landed(confirmed);
    }

    /** A copy of a message reached the page; one of this session's sends settles. */
    function landed(message: Pick<TimelineMessage, "id" | "client_key">): void {
        const key = sendKey(message.client_key);
        if (key) {
            dependencies.drafts?.landed(key);
        }
        if (isStopped || !key || !sentKeys.has(key)) {
            return;
        }

        if (!landedKeys.has(key)) {
            landedKeys.set(key, message.id);
        }
        const row = rows.find(r => r.localId === key);
        if (row) {
            settle(row, message.id);
            // a prepared message still asks, since the copy may be other words under its key
            if (!row.isPrepared && !turns.get(row)?.isOut) {
                turns.delete(row);
            }
        }
        inFlight.get(key)?.();
    }

    const sender: Sender = {
        get hasPending() { return rows.length > 0; },
        get hasFiles() { return rows.some(row => !!row.attachments?.length); },
        hasQueued: localId => sentKeys.has(localId),

        pending: (channelId: string): PendingMessage[] => rows.filter(row => row.channelId === channelId),

        quoting: () => rows.filter(row => row.quoted),

        failedRows: isAsked => failedSends(rows).filter(row => row.quoteKind !== "forward" && isAsked(row)),

        notSentIn,

        peopleFor: channelId => peopleFor(channelId),

        endGuest,

        send: async (channelId: string, body: string, attempt?: SendTry, reply?: ReplyTarget, quotedMessageId?: number, attachments?: AttachmentItem[], crossing?: QuoteCrossing, onQueued?: () => void): Promise<boolean> => {
            // files alone are a message, and so is a message carried from another room; blank text alone is nothing
            if (isClosed || (body.trim() === "" && !attachments?.length && !crossing)) {
                return false;
            }

            // The key a caller kept is matched in the case the sender stores it in.
            const attemptKey = sendKey(attempt?.localId);

            // A key already on the page is posted; another try would only ask for it again.
            if (attemptKey && landedKeys.has(attemptKey)) {
                return true;
            }

            // A later try sends the same row again with its own text: the first try may have been
            // stored with its answer lost, and other words under its key would be refused or posted
            // beside it. A row the person discarded in the meantime is gone, and its key still
            // keeps a repeat from posting twice.
            const earlier = attemptKey ? rows.find(r => r.localId === attemptKey) : undefined;
            if (earlier) {
                return deliver(earlier, attempt?.isLast, undefined, earlier.quoteKind !== "forward");
            }

            // Nothing is sent without a key no one else could guess.
            const localId = attemptKey ?? sendKey(dependencies.newLocalId());
            if (!localId) {
                return false;
            }
            dependencies.motion.sent(localId, quoteKey(channelId, reply?.parentId));

            // The box's original comes back with the words. A crossing carries the preview frozen
            // when the person chose it, whose author may have been blocked since.
            const inBox = typeof quotedMessageId === "number" ? dependencies.quoteTaken?.(channelId, reply?.parentId) : undefined;
            const taken = inBox?.id === quotedMessageId ? inBox : undefined;
            const preview = crossing?.quoted ?? (taken ? quotePreview(taken) : undefined);
            const quoted = preview && dependencies.mask(layOnQuote(revisions.ledger, preview));
            const mentions = dependencies.mentionsTyped?.(channelId, reply?.parentId) ?? [];

            const people = peopleFor(channelId, reply?.parentId, attachments, attempt);

            rows.push(reactive({
                localId,
                channelId,
                body,
                status: "sending",
                errorCode: null,
                startedAt: Date.now(),
                isUntried: true,
                ...(dependencies.isKnownGuest?.(channelId) ? { isGuest: true } : {}),
                ...(quoted ? { quoted } : {}),
                ...(taken ? { quotedMessage: taken } : {}),
                // A forward supplies its own key even on the first try.
                ...(people ? { people } : {}),
                ...(attempt && !attempt.opening && crossing?.kind !== "forward" ? { isFirstMessage: true } : {}),
                ...(reply ? { parentId: reply.parentId, isShownInChannel: reply.isShownInChannel } : {}),
                ...(typeof quotedMessageId === "number" ? { quotedMessageId } : {}),
                ...(crossing ? { quoteKind: crossing.kind, quoteChannelId: crossing.channelId } : {}),
                ...(mentions.length ? { mentions: [...mentions] } : {}),
                ...(attachments?.length ? { attachments } : {})
            }));

            // The row shows as sending while it waits its turn.
            const row = rows[rows.length - 1];
            sentKeys.add(localId);
            try {
                // Store the handoff before clearing the box, so a later write from another tab survives.
                dependencies.drafts?.updateSend(row, attempt ? "keep" : "submit");
            }
            catch (error) {
                console.error("Chat error saving a pending message", error);
            }
            // The row owns the send now. Neither storage nor clearing the box can cancel it.
            try {
                onQueued?.();
            }
            catch (error) {
                console.error("Chat error clearing the message box", error);
            }
            return deliver(row, attempt?.isLast, attempt?.opening, crossing?.kind !== "forward");
        },

        sendForward: async (channelId, note, originalId, crossing, key) => {
            const localId = sendKey(key ?? dependencies.newLocalId());
            if (!localId) {
                return { ok: false, text: noKeySentence };
            }
            const sent = await sender.send(channelId, note, { localId, isLast: true }, undefined, originalId, undefined, crossing);
            if (sent || landedKeys.has(localId)) {
                return { ok: true };
            }
            const row = rows.find(one => one.localId === localId);
            if (!row) {
                return { ok: false, text: null };
            }
            return {
                ok: false,
                key: localId,
                text: row.refusal?.code === unavailableCode ? messageElsewhere(row.refusal) : row.reason?.alone ?? null,
                error: row.refusal ?? { code: row.errorCode ?? "rpc.transport", severity: "failed" },
                isConfirmed: () => row.confirmedId !== undefined
            };
        },

        sendPrepared: async (channelId, body, key, by, people) => {
            const localId = sendKey(key);
            if (isClosed || !localId) {
                return notSent;
            }

            const row = reactive<PendingMessage>({
                localId, channelId, body,
                status: "sending", errorCode: null, startedAt: Date.now(),
                isPrepared: true,
                ...(people ? { people } : {}),
                ...(typeof by?.rootId === "number" ? { parentId: by.rootId, isShownInChannel: false } : {})
            });
            dependencies.motion.sent(localId, quoteKey(channelId, by?.rootId ?? undefined));
            rows.push(row);
            sentKeys.add(localId);

            const result = await inTurn(row, async () => {
                const answered = await sendOnce(row, by?.send);
                // Posted, with its answer lost: asked again, the platform says whether these were the words.
                return !answered.ok && isConnectionCause(answered.error) && landedKeys.has(localId) ? sendOnce(row, by?.send) : answered;
            }) ?? notSent;
            if (isStopped) {
                return notSent;
            }
            if (result.ok) {
                confirm(row, result);
                return { ok: true };
            }

            const index = rows.indexOf(row);
            if (index >= 0) {
                rows.splice(index, 1);
            }
            const roomKind = dependencies.roomKind?.(channelId);
            if (finalRefusals.roomRefusals.includes(result.error.code)) {
                dependencies.onRoomRefused?.(channelId, inRoomKind(result.error, roomKind));
            }
            return { ok: false, error: inRoomKind(result.error, roomKind) };
        },

        retryAll: async (localIds: string[]): Promise<boolean> => {
            // read in the rows' own order, which is the order they were written
            const keys = new Set(localIds.map(sendKey));
            const queue = rows.filter(r => keys.has(r.localId) && r.status === "failed" && !r.refusal).filter(row => !dropIfGone(row));
            if (isClosed || queue.length === 0) {
                return false;
            }

            // Each waiting row keeps its last reason until its own try clears it.
            const sent = await Promise.all(queue.map(row => deliver(row)));
            return sent.every(isSent => isSent);
        },

        lastFailure: (): SendFailureNews | null => failures.last,

        discard: (localId: string): void => {
            const index = rows.findIndex(r => r.localId === sendKey(localId) && r.status === "failed");
            if (index >= 0) {
                dependencies.drafts?.updateSend(rows[index], "remove");
                rows.splice(index, 1);
            }
        },

        landed,

        follow: (place, sends): void => {
            if (isStopped) {
                return;
            }
            rows.filter(row => row.status === "failed" && quoteKey(row.channelId, row.parentId) === place).forEach(dropIfGone);
            for (const saved of sends) {
                const row = rows.find(one => one.localId === saved.localId);
                sentKeys.add(saved.localId);
                if (row) {
                    if (row.status === "failed" && saved.refusal && !row.refusal) {
                        Object.assign(row, refusedAs(saved.refusal), { anchorAt: saved.anchorAt });
                    }
                }
                else if (saved.isFailed && landedKeys.has(saved.localId)) {
                    // it reached this page though the tab that sent it never heard
                    dependencies.drafts?.updateSend({ ...saved, status: "failed", errorCode: null }, "remove");
                }
                else if (saved.isFailed) {
                    restore(saved, true);
                }
            }
        },

        close: (): void => {
            isClosed = true;
        },

        stop: (): void => {
            isClosed = isStopped = true;
            turns.clear();
            stopWatchingFailures();
        }
    };
    return sender;
}

/**
 * A held message as the platform previews it in a quote: who sent it and what it said, nothing of
 * its reactions or thread.
 *
 * @param message The quoted message as held.
 *
 * @returns Its preview.
 */
export function quotePreview(message: TimelineMessage): QuotedMessage {
    return {
        id: message.id,
        person_alias_guid: message.person_alias_guid,
        sender_nick_name: message.sender_nick_name ?? null,
        sender_last_name: message.sender_last_name ?? null,
        sender_avatar_url: message.sender_avatar_url ?? null,
        body: message.body ?? null,
        pieces: message.pieces ?? null,
        attachments: message.attachments ?? null,
        created_at: message.created_at,
        ...(message.parent_id ? { parent_id: message.parent_id } : {}),
        ...(message.deleted_at ? { deleted_at: message.deleted_at } : {}),
        ...(message.visibility && message.visibility !== "visible" ? { visibility: message.visibility } : {}),
        ...(message.blocked ? { blocked: true } : {})
    };
}

/**
 * Hears of each message the person sends on this page, as its row joins those a view draws, which
 * says that they are at the view's newest end. A row their other tab handed over says nothing of
 * where they are in this one.
 *
 * @param pending The view's pending rows, read again as they change.
 * @param onSent Called once for the rows that came together.
 */
export function useOwnSends(pending: () => PendingMessage[], onSent: () => void): void {
    watch(() => pending().filter(row => !row.isFromOtherTab).map(row => row.localId), (keys, previous) => {
        if (keys.some(key => !previous.includes(key))) {
            onSent();
        }
    });
}

/**
 * The keys of the person's sends that settled while a view was open, each held for a moment so
 * its message shows "Sent" before it settles to its time. The conversation and the thread drawer
 * each hold their own, over the rows they draw. By key, since every copy of the message carries
 * it, and from the first copy to land, so a later copy neither restarts nor ends the hold: a row
 * goes with the id of the message it became, and one discarded goes with none.
 *
 * @param pending The view's pending rows, read again as they change.
 * @param element An element inside the chat, whose sheet names the hold's length.
 *
 * @returns The keys showing "Sent" now.
 */
export function useSentHold(pending: () => PendingMessage[], element: Ref<HTMLElement | null>): ReadonlySet<string> {
    const keys = reactive(new Set<string>());
    const timers = new Set<ReturnType<typeof setTimeout>>();

    watch(pending, (rows, previous) => {
        const kept = new Set(rows.map(row => row.localId));
        for (const row of previous ?? []) {
            if (kept.has(row.localId) || row.confirmedId === undefined) {
                continue;
            }

            keys.add(row.localId);
            const hold = element.value ? tokenDuration(element.value, "--chat-d-sent-hold", sentHoldMs) : sentHoldMs;
            const timer = setTimeout(() => {
                timers.delete(timer);
                keys.delete(row.localId);
            }, hold);
            timers.add(timer);
        }
    }, { flush: "sync" });

    onBeforeUnmount(() => timers.forEach(timer => clearTimeout(timer)));

    return keys;
}

/**
 * The keys of the person's sends that have been pending for a full quiet second, the only ones
 * whose row says "Sending…". By key, over the rows a view draws, as the Sent hold is: a send
 * answered inside the second never shows the word, and a retry is quiet again for its own second
 * since the wait is measured from each try's stamped start, not from when a view saw the row, so
 * the conversation and the thread drawer agree and a view opened late says it at once for a send
 * already a second old. A row that fails or settles drops out at once.
 *
 * @param pending The view's rows, read again as they change; each needs a key and a status, and
 * the start of its try where it has one (a row without one is timed from when it was first seen).
 *
 * @returns The keys saying "Sending…" now.
 */
export function useSlowSend(pending: () => Array<Pick<PendingMessage, "localId" | "status" | "startedAt">>): ReadonlySet<string> {
    const slow = reactive(new Set<string>());
    const timers = new Map<string, ReturnType<typeof setTimeout>>();

    // Read as the keys and starts of the rows sending now: a row going to failed and back to
    // sending carries a new start, so every try gets its own wait.
    watch(() => pending().filter(row => row.status === "sending").map(row => `${row.localId}@${row.startedAt}`).join(","), () => {
        const sending = new Map(pending().filter(row => row.status === "sending").map(row => [row.localId, row.startedAt ?? Date.now()] as const));

        for (const [key, timer] of timers) {
            if (!sending.has(key)) {
                clearTimeout(timer);
                timers.delete(key);
            }
        }
        for (const key of slow) {
            if (!sending.has(key)) {
                slow.delete(key);
            }
        }
        for (const [key, startedAt] of sending) {
            if (timers.has(key) || slow.has(key)) {
                continue;
            }

            const wait = startedAt + sendingQuietMs - Date.now();
            if (wait <= 0) {
                slow.add(key);
                continue;
            }
            timers.set(key, setTimeout(() => {
                timers.delete(key);
                slow.add(key);
            }, wait));
        }
    }, { flush: "sync", immediate: true });

    onBeforeUnmount(() => timers.forEach(timer => clearTimeout(timer)));

    return slow;
}
