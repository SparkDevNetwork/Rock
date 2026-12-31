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
// What a message row shows, worked out once for the row and the look it draws in: its state, its
// text and pieces, who sent it, its time, and whether it carries a thread, a quote or chips. The
// row reads these for its own element and lends them to its look as one view, beside what can be
// done to the message and the handlers that ask for it, so the two looks draw the same facts and
// neither works any of them out again. A fact only one look draws lives in that look.

import { ComponentPublicInstance, computed, inject, Ref, UnwrapNestedRefs, watch } from "vue";
import { isRoomMention, linkPreviewOf, MessageDisplay, messageDisplay, pendingPieces } from "../heldMessage.partial";
import { MessageRowRequests } from "./useMessageActions.partial";
import type { ReactionMotion } from "../messageMotion.partial";
import { datedTime, isOwnMessage, RowPosition, timeLabel } from "../feedLayout.partial";
import { ReactionReader } from "./useReactions.partial";
import { useChatSession } from "../chatSession.partial";
import { isSaidOnRow } from "./useSend.partial";
import { termsNeededCode } from "./useTerms.partial";
import { problemReportKey } from "../problemReport.partial";
import { AttachmentItem, ChatError, DisplayPiece, LinkPreview, PendingMessage, QuotedMessage, ReactorsAnswer, ReactorsCursor, TimelineMessage } from "../types.partial";

/** What the row is drawing, which is also the marker the styles and the screenshots key on. */
export type RowState = "message" | "sending" | "sent" | "failed" | "deleted" | "hidden" | "removed" | "unknown" | "system" | "card" | "blocked";

/** One face, in the avatar's own shape. */
export type Face = { name: string, photoUrl: string | null };

/** The row's props the facts are worked out from. */
export type MessageRowViewSource = {
    /** The stored message, or null for a send that is not stored yet. */
    message: TimelineMessage | null;

    /** The person's own send that is not stored yet, or null for a stored message. */
    pending: PendingMessage | null;

    isOwn: boolean;

    /** A channel's message is a flat Community row; a direct message's is a Conversational bubble. */
    isChannel: boolean;

    /** The row's place in its group. */
    position: RowPosition;

    /** The person's own send was just confirmed, so "Sent" shows for a moment. */
    isJustSent: boolean;

    /** A send still going has taken long enough to say "Sending…". */
    isSendingSlow: boolean;

    /** Each person's name this client holds, by alias guid in lower case, for a pending body's mentions. */
    senderNames: ReadonlyMap<string, string>;

    /** Drawn in the thread drawer, where a thread pill or label would only open the thread on screen. */
    isInThread: boolean;
    threadDay?: Date;
    areThreadLinksHidden?: boolean;
    threadRoot?: TimelineMessage | null;

    /** A room the person has not joined. */
    isPreviewing: boolean;
};

/** The reactions row's props, the same in both looks. */
export type MessageRowReactionsProps = {
    message: TimelineMessage;
    isPreviewing: boolean;
    reader: ReactionReader;
    listReactors: (code: string | null, after: ReactorsCursor | null) => Promise<ReactorsAnswer>;
    isCardDisabled: boolean;
    motion: ReactionMotion | null;
};

/** What the row lends its look of what can be done to the message and of the row's own motion. */
export type MessageRowSurface = {
    /** The editor takes the text's place. */
    isEditorShown: Readonly<Ref<boolean>>;

    /** The row lends the column's bar a dock, so the look draws one. */
    isDockLent: Readonly<Ref<boolean>>;

    /** The refusal the editor's last save met. */
    editError: Readonly<Ref<ChatError | null>>;

    /** Why a changed edit still open on a message now gone can't be saved, or blank. */
    editGone: Readonly<Ref<string>>;

    /** The editor's save is out, so Save is held. */
    isEditSaving: Readonly<Ref<boolean>>;

    reactionsProps: Readonly<Ref<MessageRowReactionsProps>>;

    /** An edit, a delete or a hide just replaced the text, so it crossfades once. */
    isCrossfading: Readonly<Ref<boolean>>;

    /** An edit landed while the row was on screen, so its "Edited" slides in once. */
    isEditedNow: Readonly<Ref<boolean>>;

    /** The message's thread started while the row was on screen, so its pill arrives. */
    isThreadStartedHere: Readonly<Ref<boolean>>;
};

/** Everything a look reads: the facts and what the row lends it, each read as a plain value. */
export type MessageRowView = Readonly<UnwrapNestedRefs<ReturnType<typeof useMessageRowView> & MessageRowSurface>>;

/** What a look calls, every request wired once by the row. */
export type MessageRowHandlers = {
    /** Asks for the author's card beside the name or face pressed. */
    author: (event: MouseEvent) => void;

    /** Asks for a person's card, from a chip in the body, beside what was pressed. */
    person: (personAliasGuid: string, anchor: HTMLElement) => void;

    /** Opens the thread the message belongs to, from its pill or its "Replied to a thread" label. */
    openThread: () => void;

    /** Tries the failed send again. */
    retry: () => void;

    /** Copies the failed send's words, as Copy text does any message's. */
    copyFailed: () => void;

    /** Drops the failed send. */
    discard: () => void;

    /** Goes to the message a quote names. */
    jump: (quotedMessageId: number) => void;

    editor: MessageRowRequests["editor"];

    reactions: MessageRowRequests["reactions"];

    runBlockAction: MessageRowRequests["runBlockAction"];

    /** Takes the link's preview off the reader's own message, from the card's Remove. */
    removePreview: () => void;

    /** Where the look draws the bar's dock, handed to the row as the element mounts and goes. */
    setDock: (element: Element | ComponentPublicInstance | null) => void;
};

/** One to six emoji and nothing else, joined sequences and skin tones included. */
const jumboPattern = new RegExp("^(?:\\p{Extended_Pictographic}|\\p{Emoji_Modifier}|\\u{FE0F}|\\u{200D})+$", "u");
const pictograph = new RegExp("\\p{Extended_Pictographic}", "gu");

/**
 * Works out what a message row shows, each fact its own computed value, so a change wakes only
 * the parts that read it, as it would were each declared in the row.
 *
 * @param props The row's props.
 *
 * @returns The facts, each a computed value.
 */
// eslint-disable-next-line @typescript-eslint/explicit-function-return-type
export function useMessageRowView(props: Readonly<MessageRowViewSource>) {
    /** When a pending row was first drawn, the time it shows until the platform gives it one. */
    const drawnAt = new Date();

    // The reader and the church, whose own rows and unsigned posts the facts name.
    const session = useChatSession();

    const message = computed((): TimelineMessage | null => props.message);

    const isPending = computed((): boolean => !!props.pending);

    const isOwn = computed((): boolean => props.isOwn);

    const personAliasGuid = computed((): string => session.me.value.personAliasGuid);

    /** What the server decided the message shows; a pending send is its own text. */
    const display = computed((): MessageDisplay => props.message
        ? messageDisplay(props.message)
        : { kind: "message", text: props.pending?.body ?? "" });

    const text = computed((): string | null => display.value.text);

    /** The files the message carries, none where its text is withheld; a send still going, those it was given. */
    const files = computed((): AttachmentItem[] => {
        if (props.pending) {
            return props.pending.attachments ?? [];
        }

        return display.value.kind === "message" ? props.message?.attachments ?? [] : [];
    });

    /** The link's preview card under the words, on a stored message only; a send still going has none yet. */
    const preview = computed((): LinkPreview | null => props.message ? linkPreviewOf(props.message) : null);

    /**
     * The card's part is mounted only on a row that has had a card, so a long feed pays for cards
     * only where they are. Once mounted it stays, so a card that goes leaves through its own
     * collapse rather than vanishing with its part.
     */
    let hasHadPreview = false;
    const isPreviewMounted = computed((): boolean => {
        if (preview.value) {
            hasHadPreview = true;
        }

        return hasHadPreview;
    });

    /**
     * A card that lands on a row already drawn fades in as its part mounts; one the row was drawn
     * with, on a page load or an older page, does not. Read once, as the row is first drawn.
     */
    const isPreviewArriving = preview.value === null;

    /** Only the sender may take the card away, as only they may edit the words it came from. */
    const isPreviewRemovable = computed((): boolean => props.isOwn && !!props.message);

    const isBlockPost = computed((): boolean => Array.isArray(props.message?.blocks) && (props.message?.blocks?.length ?? 0) > 0);

    /**
     * Why a failed send failed, where anything was said. The strip over the composer says one
     * reason for a place's sends that can still go, so each message keeps its own on its marker,
     * for a screen reader and, where it can go again, a pointer resting on it.
     */
    const failedReason = computed((): string | null => props.pending?.status === "failed" ? props.pending.reason?.alone ?? null : null);

    /** Try again is offered unless the send was refused for good, which the same text under the same key can only meet again. */
    const canRetryFailed = computed((): boolean => !props.pending?.refusal);

    /** Whether the send has words to copy, which a file or a GIF sent alone has not. */
    const canCopyFailed = computed((): boolean => !!props.pending?.body.trim());

    /**
     * The sentence of a send refused for good, or for the chat terms, shown on the line under its
     * row, or null. The person reads why on the message itself, each refused row its own, and the
     * box below stays clean.
     */
    const refusalNote = computed((): string | null => props.pending?.status === "failed" && isSaidOnRow(props.pending) ? props.pending.reason?.alone ?? null : null);

    /** The send waits for the person to agree to the chat terms, which its row offers to read. */
    const isTermsNeeded = computed((): boolean => !!refusalNote.value && props.pending?.errorCode === termsNeededCode);

    /**
     * A refusal that lands on a row already drawn fades its line in; a row drawn already refused,
     * coming back to its room or redrawn, does not play it again. Read once, as the row is first drawn.
     */
    const isRefusalArriving = refusalNote.value === null;

    const state = computed((): RowState => {
        if (props.pending) {
            return props.pending.status === "failed" ? "failed" : "sending";
        }

        const message = props.message;
        if (!message) {
            return "message";
        }

        if (display.value.kind === "blocked") {
            return "blocked";
        }

        if (display.value.kind === "deleted") {
            return "deleted";
        }

        if (display.value.kind === "notice") {
            return message.visibility === "removed" ? "removed" : "hidden";
        }

        if (isBlockPost.value) {
            return "card";
        }

        if (message.message_type === "system") {
            return "system";
        }

        // A type a newer platform sends is drawn by the text it carries, marked so it reads as such.
        if (message.message_type !== "text") {
            return "unknown";
        }

        return props.isJustSent ? "sent" : "message";
    });

    const isTomb = computed((): boolean => state.value === "deleted" || state.value === "hidden" || state.value === "removed");

    const isEdited = computed((): boolean => !isTomb.value && !props.pending && !!props.message?.edited_at);

    const isHead = computed((): boolean => props.position === "first" || props.position === "single");

    /** A send says "Sending…" only once it has gone quiet; a quick one goes straight to "Sent". */
    const isSendingShown = computed((): boolean => state.value === "sending" && props.isSendingSlow);

    /** The server's pieces, which only a stored message that is shown has. */
    const serverPieces = computed((): DisplayPiece[] | null => {
        const kind = display.value.kind;
        return props.message && (kind === "message" || kind === "system") ? props.message.pieces ?? null : null;
    });

    /**
     * What the body draws. A send not stored yet draws the pieces the platform will store where the
     * client can know them: its links, the catalog's glyphs and the chips picked into it, the chips
     * drawn pending, never as admitted mentions and never raw.
     */
    const pieces = computed((): DisplayPiece[] | null => props.pending
        ? pendingPieces(props.pending.body, props.senderNames, { mentions: props.pending.mentions, emoji: session.emojiSource?.value.catalog })
        : serverPieces.value);

    /** The sender's name from the message, else the reader's own name for their own message. */
    const displayName = computed((): string => {
        const message = props.message;
        const name = [message?.sender_nick_name, message?.sender_last_name].filter(part => !!part).join(" ");

        if (name) {
            return name;
        }

        // The reader's own row, a send not stored yet above all, carries no sender of its own and
        // is never the church's, whatever the session left out.
        if (props.isOwn) {
            return session.me.value.name || "You";
        }

        if (!message?.person_alias_guid && session.church.name) {
            return session.church.name;
        }

        return "Someone";
    });

    /**
     * The author whose card the name and face open: a stored message's sender, and the reader for
     * a send of theirs, known from its first frame, so the answer to it changes nothing drawn. A
     * line from the church and a sender on the Chat Ban List name no one to open.
     */
    const authorGuid = computed((): string | null => {
        const message = props.message;
        if (!message && props.isOwn) {
            return session.me.value.personAliasGuid || null;
        }

        return message?.person_alias_guid && (message.sender_listed !== false || message.sender_is_inactive) && !message.blocked ? message.person_alias_guid : null;
    });

    /** The reader's own photo is the page's, so a send draws from the same address before and after it is stored. */
    const face = computed((): Face => ({
        name: displayName.value,
        photoUrl: (props.isOwn ? session.me.value.photoUrl : null) ?? props.message?.sender_avatar_url ?? null
    }));

    /**
     * When the message was sent, or when a send not stored yet was first drawn. Kept here rather
     * than in a look, since a look is drawn again when the conversation's kind becomes known and
     * a send's first instant must survive it.
     */
    const at = computed((): Date => {
        const created = props.message ? new Date(props.message.created_at) : drawnAt;
        return isNaN(created.getTime()) ? drawnAt : created;
    });

    const time = computed((): string => props.isInThread ? datedTime(at.value, props.threadDay ?? drawnAt) : timeLabel(at.value));
    // Every reply keeps its full time for its accessible name and bubble metadata.
    // Only a group head needs space for the date beside the author's name.
    const isDated = computed((): boolean => isHead.value && props.isInThread && at.value.toDateString() !== (props.threadDay ?? drawnAt).toDateString());

    /**
     * Whom the message names that reaches the reader: "you" by name, else "everyone" by @all, else
     * nothing. Never the reader's own message, nor one deleted, nor a system line, a quiet note of
     * what happened, nor a card, a post from the church; and never "everyone" for a person only
     * previewing the room, who is not among them until they join.
     */
    const readerMention = computed((): "you" | "everyone" | null => {
        const me = personAliasGuid.value.toLowerCase();
        if (props.isOwn || isTomb.value || state.value === "system" || state.value === "card") {
            return null;
        }

        const mentions = (serverPieces.value ?? []).filter(piece => piece.type === "mention");
        if (!!me && mentions.some(piece => typeof piece.person_alias_guid === "string" && piece.person_alias_guid.toLowerCase() === me)) {
            return "you";
        }

        return !props.isPreviewing && mentions.some(isRoomMention) ? "everyone" : null;
    });

    /** One to six emoji and nothing else draws large, from the text the body would draw. */
    const isJumbo = computed((): boolean => {
        if (isTomb.value || state.value === "system" || state.value === "card") {
            return false;
        }

        const drawn = pieces.value;

        // Code and a quoted or listed line are drawn as what they are, an emoji in them included.
        if (drawn?.some(piece => piece.type === "code_block" || piece.type === "line" || (Array.isArray(piece.marks) && piece.marks.includes("code")))) {
            return false;
        }

        const text = (drawn && drawn.length > 0
            ? drawn.map(piece => piece.type === "emoji" && typeof piece.emoji === "string" ? piece.emoji : piece.text).join("")
            : display.value.text ?? "").trim();

        if (!text || !jumboPattern.test(text)) {
            return false;
        }

        const count = text.match(pictograph)?.length ?? 0;
        return count >= 1 && count <= 6;
    });

    const canOpenThread = computed(() => !props.isInThread && !props.areThreadLinksHidden);

    /**
     * A root with a reply draws its thread under it, a deleted or hidden root included, since
     * its replies are still there.
     */
    const hasThread = computed((): boolean => {
        const message = props.message;
        return !!message && canOpenThread.value && !message.parent_id && (message.reply_count ?? 0) > 0
            && state.value !== "system" && state.value !== "card";
    });

    /**
     * A message that can carry chips: a live one, never a system line, a card or a tombstone. Its
     * reactions part is mounted before the first chip, so the reader's first reaction, added in
     * place, is seen arriving and pops rather than being drawn as a page draws one.
     */
    const isReactable = computed((): boolean => !!props.message && !isTomb.value && state.value !== "system" && state.value !== "card" && state.value !== "blocked");

    /** A reply also sent to the conversation, which says so above it and opens its thread. */
    const isThreadReply = computed((): boolean => canOpenThread.value && (props.pending
        ? typeof props.pending.parentId === "number" && props.pending.isShownInChannel === true
        : !!props.message?.parent_id && !!props.message.shown_in_channel));

    /**
     * The message a quote is drawn for: the stored one, or a send not stored yet carrying the
     * preview taken with its quote, so the quote is there from the first frame.
     */
    const quoting = computed((): TimelineMessage | null => {
        if (props.message) {
            return props.message;
        }

        const pending = props.pending;
        return pending && typeof pending.quotedMessageId === "number"
            ? { id: 0, quoted_message_id: pending.quotedMessageId, quoted: pending.quoted, person_alias_guid: personAliasGuid.value, message_type: "text", body: pending.body, created_at: at.value.toISOString() }
            : null;
    });

    /** Whether the row draws what it quotes at all: not on a tombstone, a system line, a card or a blocked row. */
    const isQuoteDrawn = computed((): boolean => !isTomb.value && state.value !== "system" && state.value !== "card" && state.value !== "blocked");

    /**
     * The original a forward carries, drawn in its card under the note rather than in a quote's
     * strip above it; null on any other message. A forward keeps the original it froze even where
     * the source's room is gone and its pointer with it.
     */
    const forwarded = computed((): QuotedMessage | null => {
        const quoted = quoting.value?.quoted;
        return quoted?.kind === "forward" && isQuoteDrawn.value ? quoted : null;
    });

    // A restored send has only the original's id until its preview arrives. Only the server can say it is gone.
    const isQuoteShown = computed((): boolean => !!quoting.value?.quoted_message_id && quoting.value.quoted !== undefined
        && isQuoteDrawn.value && quoting.value.quoted?.kind !== "forward");

    const help = computed(() => {
        const root = props.threadRoot;
        const reply = props.message;
        if (!root || !reply || !props.isChannel || !session.pointsEnabled?.value || props.isPreviewing
            || reply.parent_id !== root.id || !root.person_alias_guid || root.blocked || root.sender_is_bot
            || root.deleted_at || (root.visibility && root.visibility !== "visible")
            || !reply.person_alias_guid || reply.sender_is_bot || reply.blocked || display.value.kind !== "message"
            || reply.message_type !== "text" || reply.person_alias_guid === root.person_alias_guid) {
            return null;
        }
        if (isOwnMessage(root, personAliasGuid.value)) {
            if (!props.isInThread) {
                return reply.helped ? { canPress: false, label: "Helped" } : null;
            }
            return props.isOwn ? null : { canPress: true, label: reply.helped ? "Helped" : "This helped" };
        }
        const asker = root.sender_nick_name || root.sender_last_name;
        return reply.helped && asker ? { canPress: false, label: `Helped ${asker}` } : null;
    });

    const tombIcon = computed((): string => state.value === "deleted" ? "trash" : "eye-off");

    // The platform learns which message types its released clients draw by their text, by type
    // alone; the report keeps each to once a page load, however many rows draw it. Absent where
    // nothing provides it, as a row drawn outside the shell.
    const problems = inject(problemReportKey, null);
    watch(state, drawn => {
        if (drawn === "unknown" && props.message) {
            problems?.report("message_type", props.message.message_type);
        }
    }, { immediate: true });

    return {
        message,
        isPending,
        isOwn,
        state,
        text,
        pieces,
        files,
        isTomb,
        tombIcon,
        isEdited,
        isJumbo,
        hasThread,
        help,
        isHead,
        displayName,
        authorGuid,
        face,
        at,
        time,
        isDated,
        readerMention,
        isReactable,
        isThreadReply,
        isQuoteShown,
        quoting,
        forwarded,
        isSendingShown,
        failedReason,
        canRetryFailed,
        canCopyFailed,
        refusalNote,
        isTermsNeeded,
        readTerms: () => session.terms?.value.read(true),
        isRefusalArriving,
        preview,
        isPreviewMounted,
        isPreviewArriving,
        isPreviewRemovable
    };
}
