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
// Acting on a message: editing the person's own message, deleting it behind a confirm, removing
// its link's preview, copying its text, quoting it into the next message, pinning it to its room,
// marking another's message unread, running an action the server listed on it, and a Chat
// Administrator removing another person's message from a channel. The message's
// menu is one list here, drawn alike by the hover bar's More and the phone's sheet, so a new action
// is one key more in one place.
//
// Each call answers in its own time. An edit's answer that a newer edit or a conversation switch
// overtook is dropped, so a late answer never undoes what the person sees now or closes an editor
// they opened since. Once the actions are stopped nothing new is called and no answer still on
// its way reaches the screen.
//
// Opening a second editor, or leaving the conversation, closes the first without a question, so
// the words typed in it are kept by message until that edit is saved or cancelled, and come back
// when it is opened again. They are held here in memory for the shell's life, never in the
// browser's storage: nothing is left for another person on the browser, and a session begun for
// someone else starts with a new shell that holds none. The database refuses what it must whatever the client offers; the
// client only keeps from offering what would be refused.
/* eslint-disable @typescript-eslint/naming-convention */
import { InjectionKey, reactive, toRaw } from "vue";
import { failedWords, inRoomKind, isConnectionCause, isRefusedForGood, messageForError } from "../errors.partial";
import { isOwnMessage } from "../feedLayout.partial";
import { CallResult } from "../platformCall.partial";
import { CardPlace, ChatError, DisplayPiece, HistoryPage, MarkUnreadAnswer, MessageAction, MessageMetadata, MessagePinnedEvent, RoomKind, TimelineMessage } from "../types.partial";
import { Timelines } from "./useHistory.partial";
import { maskHeld, MessageMask } from "../heldMessage.partial";
import { layNewer, layOnQuote, revOf } from "../revisions.partial";
import { messageLinkOf } from "../messageLink.partial";
import { Threads, ThreadPlace, threadPlaceOf } from "./useThreads.partial";
import type { NoticeAction, NoticeTone } from "../ui/notices.partial";
import type { QuoteCrossing } from "./useSend.partial";

export type { MessageAction } from "../types.partial";

/** What a copy says once the clipboard holds a message's words. */
const copiedNotice: ActionNotice = { code: "copied", text: "Copied to clipboard", icon: "copy" };

/** What a copy says once the clipboard holds a message's link: a copy, so the same glyph. */
const linkCopiedNotice: ActionNotice = { code: "link-copied", text: "Link copied", icon: "copy" };

/** What a copy says where there is no clipboard, or the browser refuses it. */
const copyUnavailableNotice: ActionNotice = { code: "copy-unavailable", text: "Copy isn't available here", icon: "alert" };

/** What a removed message says in its place, for everyone in the room, as the platform writes it. */
export const removedNotice = "Removed by a moderator.";

/**
 * A toast the actions ask the shell to show; a failure another try can pass offers it as its button.
 * One telling that what was asked did not happen is in the failure tone, so it stays until let go.
 */
export type ActionNotice = {
    code: string;
    text: string;
    icon: string;
    action?: NoticeAction;
    tone?: NoticeTone;

    /** The failure a toast tells, where it tells one, so the toast waits while the whole chat's connection state explains it. */
    error?: ChatError;

    /** Whether something else tells its news by now, so it is not drawn beside that. */
    isOver?: () => boolean;
};

/**
 * What a message's bar, menu, sheet, editor, reactions or block button asks for, with the message
 * it was asked on. A block's button passes onSettled, so it stays busy until its action has
 * answered; a request for the picker passes the control asking, which it opens under; a request for
 * a person's card, made from the author's name or face or a chip, names no message and says where the
 * card stands: under the row for the author, at the chip for a chip.
 */
export type MessageActionRequest =
    | { kind: "quote" | "edit" | "delete" | "cancelEdit" | "block" | "report" | "remove" | "pin" | "unpin" | "markUnread" | "removePreview" | "link" | "forward" | "replyInDm", message: TimelineMessage }
    | { kind: "copy", message: TimelineMessage, text?: string }
    | { kind: "saveEdit", message: TimelineMessage, body: string }
    | { kind: "server", message: TimelineMessage, action: MessageAction, onSettled?: () => void }
    | { kind: "react", message: TimelineMessage, code: string }
    | { kind: "openPicker", message: TimelineMessage, opener: HTMLElement }
    | { kind: "person", personAliasGuid: string, anchor: HTMLElement, place: CardPlace };

/** What the actions reach outside themselves. */
export type MessageActionsDependencies = {
    /** The shell's one call path. */
    call: (name: string, args: Record<string, unknown>) => Promise<CallResult>;

    /** Where an answer is laid over the message it changed, and whether a live change outran it. */
    timelines: Pick<Timelines, "state" | "applyEvent" | "heldRev" | "revisions">;

    /**
     * Whether a message of the person's is still on its way to a conversation or, with its root,
     * a thread. It is their newest there and cannot be edited yet, so Up opens none before it.
     */
    isSending: (channelId: string, rootId: number | null) => boolean;

    /** The session's alias, for the own check of a live copy, which carries no is_own. */
    personAliasGuid: string;

    /** Shows a toast. */
    notify: (notice: ActionNotice) => void;

    /**
     * What kind of room a channel is, where the shell knows, so a refusal is worded for a person,
     * a group or a channel as a send's is. Without it the server's words stand.
     */
    roomKind?: (channelId: string) => RoomKind | null | undefined;

    /** A save can be the first news that the room closed. Keep the edit in its own place. */
    onPostingClosed?: (channelId: string, place: string, body: string, pieces: DisplayPiece[], error: ChatError) => void;

    /** Whether the page has outlived the sign-in it was opened under. */
    isLoginOver?: () => boolean;

    /** Whether a room is lost to the person, whose edits there the shell then tells of. */
    isRoomLost?: (channelId: string) => boolean;

    /** The platform took an edit, whose words are the ones it was sent with. */
    onEditSaved?: (edit: KeptEdit) => void;

    /** Writes to the clipboard; absent where there is none. */
    writeText?: (text: string) => Promise<void>;

    /** The chat page's address as the browser shows it, which a message's link is written on; absent where there is none. */
    pageHref?: () => string;

    /**
     * The open thread. A reply shown only in its thread is on no timeline, so an answer is laid
     * over the thread's copy too, and Up in the thread's composer looks among its replies.
     */
    threads?: Pick<Threads, "state" | "applyEvent">;

    /** What the reader may see of a message, applied to a quote as it is started. Required, so a holder wired without the people blocked does not compile. */
    mask: MessageMask;

    /**
     * The Pinned panel's list, which hears a pin's answer as it hears the pin's live event. It
     * never hears the pin laid on before the answer, which it would read again too early to hold.
     */
    pins?: { applyEvent: (channelId: string, event: string, payload: unknown) => void };

    /**
     * Moves the open visit's read position back to before a message. The mark shows at once (the
     * line, the bold) and the visit holds it. Answers what settles it: with the platform's answer,
     * or with null for a refused mark, which puts it all back.
     */
    markUnread?: (channelId: string, message: TimelineMessage) => (answer: MarkUnreadAnswer | null) => void;
};

/** What the actions hold. */
export type MessageActionsState = {
    /** The message being edited in place, whether its save is out, and the refusal it met. */
    editing: { channelId: string, messageId: number, isSaving: boolean, error: ChatError | null } | null;

    /**
     * The message the delete confirm is open for: the person's own, deleted, or another's a
     * moderator removes, which the same confirm asks in its own words.
     */
    confirmingDelete: { kind: "delete" | "remove", channelId: string, message: TimelineMessage } | null;

    /** The message being quoted into the next send, by conversation or thread key. */
    quotes: Record<string, TimelineMessage>;

    /**
     * How a waiting quote crosses from another room, by the same key, for a reply in a direct
     * message to a channel message: the strip names the room, and the send names the kind.
     */
    crossings: Record<string, QuoteCrossing>;
};

/** The actions a shell holds. */
export type MessageActions = {
    state: MessageActionsState;

    /** Whether a message is being edited, or an edit left unfinished still has its words. */
    readonly hasEdit: boolean;

    /** Opens the editor on a message. */
    startEdit: (channelId: string, messageId: number) => void;

    /**
     * Opens the editor on the newest message the person could edit, in the conversation or, with
     * its root, in the open thread; false when there is none, or while a newer one is on its way.
     */
    startEditNewest: (channelId: string, rootId?: number | null) => boolean;

    /** Closes the editor without saving, or lets go of the edit left unfinished on the message named. */
    cancelEdit: (messageId?: number) => void;

    /** Saves the open editor's text; true once the platform took it. */
    saveEdit: (body: string, rootId?: number | null, pieces?: DisplayPiece[] | null) => Promise<boolean>;

    /**
     * Keeps what the open editor holds now, for its message alone; any other message's report is late
     * and dropped. Null once the words are the message's own again. The pieces name its mentions, which
     * a message gone since no longer does.
     */
    keepEditText: (messageId: number, text: string | null, pieces?: DisplayPiece[] | null) => void;

    /** The words an unfinished edit of a message was left with, or null when it has none. */
    keptEditText: (messageId: number) => string | null;

    /** The pieces those words were kept with. */
    keptEditPieces: (messageId: number) => DisplayPiece[] | null;

    /** Lets go of every edit when the person who wrote them is no longer the one signed in; true when so. */
    endIfLoginOver: () => boolean;

    /** The unfinished edits of messages in these rooms, but one whose save has no answer yet. */
    editsIn: (channelIds: ReadonlySet<string>) => KeptEdit[];

    /** Opens the delete confirm; nothing is called until it is confirmed. */
    askDelete: (channelId: string, message: TimelineMessage) => void;

    /** Opens the delete confirm for a moderator's remove of another person's message; nothing is called until it is confirmed. */
    askRemove: (channelId: string, message: TimelineMessage) => void;

    /** Closes the delete confirm. */
    cancelDelete: () => void;

    /** Deletes or removes the message the confirm is open for; true once the platform took it. */
    confirmDelete: () => Promise<boolean>;

    /**
     * Takes the link's preview off the person's own message at once and asks the platform to
     * remove it for everyone; true once it took it. A refusal puts the card back and toasts why.
     */
    removePreview: (channelId: string, message: TimelineMessage) => Promise<boolean>;

    /** Runs an action the server listed on a message and toasts its sentence. */
    runAction: (channelId: string, messageId: number, action: MessageAction) => Promise<void>;

    /**
     * Pins a message to its room or unpins it: shown on every copy held at once, as the save rule
     * asks, then the answer's time; a refusal lays the old state back and says why. True once the
     * platform took it.
     */
    setPinned: (channelId: string, message: TimelineMessage, isPinned: boolean) => Promise<boolean>;

    /**
     * Moves the person's place back to just before another's message: shown at once, called once
     * the visit's save in flight has settled, and said by the line and the bold, never a toast; a
     * refusal puts it all back and says why. True once the platform took it.
     */
    markUnread: (channelId: string, message: TimelineMessage) => Promise<boolean>;

    /** Copies a message's text to the clipboard, or other words from it, as a link held in it. */
    copy: (message: TimelineMessage, text?: string) => Promise<void>;

    /** Copies words that are on no message; true once the clipboard holds them. */
    copyWords: (words: string) => Promise<boolean>;

    /** Copies the link to a message in a conversation, which opens the chat page landed on it. */
    copyLink: (channelId: string, message: TimelineMessage) => Promise<void>;

    /** Quotes a message into the next send of a conversation or thread, with how it crosses from another room when it does. */
    startQuote: (key: string, message: TimelineMessage, crossing?: QuoteCrossing) => void;

    /** Reads the original of each quote waiting in a box again, of every room or of those named, so one deleted since goes from the box too. */
    resync: (rooms?: ReadonlySet<string>) => void;

    /** Drops the quote of a conversation or thread. */
    cancelQuote: (key: string) => void;

    /** The open conversation changed: the editor and the confirm belong to the one left. */
    switchConversation: (channelId: string | null) => void;

    /** Ends the actions for good. */
    stop: () => void;
};

/** What an editor reaches of the actions, to keep its words and open with them again. */
export type EditTexts = Pick<MessageActions, "keepEditText" | "keptEditText" | "keptEditPieces" | "endIfLoginOver">;

/** The changed words of an unfinished edit, with the pieces that name their mentions. */
export type KeptEdit = {
    messageId: number;
    channelId: string;
    text: string;
    pieces: DisplayPiece[] | null;

    /** How many saves of these very words have no answer yet. */
    savesOut?: number;

    /** One of them never got its answer, so they may be saved, whatever a later try is told. */
    isUnsure?: boolean;
};

/**
 * Provided over the feed and the thread drawer, so an editor drawn deep in a row reaches the
 * actions without each row between carrying them.
 */
export const editTextsKey: InjectionKey<EditTexts> = Symbol("chat-edit-texts");

/**
 * The only functions a server-listed action may call. A listed action names its own function, so
 * without this a message could make the client call any function the platform exposes to it.
 */
const actionCallPattern = /^chat_action_[a-z0-9_]+$/;

/**
 * Whether a server-listed action names a function the client may call. A block's button that
 * fails this is drawn but cannot be pressed, as the actions refuse to call it.
 *
 * @param call The function the action names.
 *
 * @returns True when the client may call it.
 */
export function isActionCall(call: unknown): call is string {
    return typeof call === "string" && actionCallPattern.test(call);
}

/**
 * Whether a message's sender could edit it: live, shown, and not laid out in blocks or a system
 * line, which the database refuses to edit. Whose it is, is the caller's to know.
 *
 * @param message The message.
 *
 * @returns True when its sender may edit it.
 */
export function isEditableMessage(message: TimelineMessage): boolean {
    return !message.deleted_at
        && (message.visibility ?? "visible") === "visible"
        && message.message_type !== "system"
        && !(message.blocks && message.blocks.length > 0);
}

/**
 * Whether the sender of a message can be blocked from it: another person's message, signed by a
 * person, so never the reader's own, a system line or a post from the church with no one's name.
 *
 * @param message The message.
 * @param isOwn Whether the reader sent it.
 *
 * @returns True when its menu offers Block.
 */
export function isSenderBlockable(message: TimelineMessage, isOwn: boolean): boolean {
    return !isOwn && !!message.person_alias_guid && message.message_type !== "system" && !message.blocked;
}

/**
 * Whether the person could edit a message in place: their own and editable, a reply shown only in
 * its thread included, which the drawer edits like any other.
 *
 * @param message The message.
 * @param personAliasGuid The session's alias.
 *
 * @returns True when Edit is offered.
 */
export function canEditMessage(message: TimelineMessage, personAliasGuid: string): boolean {
    return isOwnMessage(message, personAliasGuid) && isEditableMessage(message);
}

/**
 * The key a quote waits under until the next send there: the conversation's id, or for a
 * thread its conversation and root, so a thread's quote never leaves with a conversation send.
 *
 * @param channelId The conversation.
 * @param rootId The thread's root, for a quote in its reply composer.
 *
 * @returns The key.
 */
export function quoteKey(channelId: string, rootId?: number | null): string {
    return typeof rootId === "number" ? `${channelId}/${rootId}` : channelId;
}

/**
 * Whether a message is one its room may pin: live, shown, a person's words rather than a system
 * line or a post laid out in blocks, and in the conversation's feed, so not a reply kept to its
 * thread. The database refuses the rest; this only keeps Pin from being offered on them. It
 * refuses any message that carries blocks, an empty list too.
 *
 * @param message The message.
 *
 * @returns True when Pin may be offered on it.
 */
export function isPinnable(message: TimelineMessage): boolean {
    return isEditableMessage(message)
        && (message.blocks ?? null) === null
        && (message.parent_id === null || message.parent_id === undefined || message.shown_in_channel === true);
}

/**
 * Whether the reader may pin in a room, as the platform decides it: any member of a direct
 * message or a group, since nobody leads one; in a channel its leaders and Chat Administrators.
 * A room of no known kind offers nothing.
 *
 * @param kind The room's kind.
 * @param isLeader Whether the reader leads the room.
 * @param isChatAdministrator Whether the reader is a Chat Administrator.
 *
 * @returns True when Pin may be offered there.
 */
export function canPinIn(kind: RoomKind | null | undefined, isLeader: boolean, isChatAdministrator: boolean): boolean {
    if (kind === "person" || kind === "group") {
        return true;
    }

    return kind === "channel" && (isLeader || isChatAdministrator);
}

/**
 * Whether a message may be reported: another person's live, shown message, signed by a person, so
 * never the reader's own, a system line or a post from the church. A message by someone the
 * reader blocked still is, since blocking first and reporting later is the common order; the
 * platform reads it by its id, whatever the reader is shown of it.
 *
 * @param message The message.
 * @param isOwn Whether the reader sent it.
 *
 * @returns True when its menu offers Report.
 */
export function isReportable(message: TimelineMessage, isOwn: boolean): boolean {
    return !isOwn
        && !!message.person_alias_guid
        && message.message_type !== "system"
        && !message.deleted_at
        && (message.visibility ?? "visible") === "visible";
}

/**
 * Whether the reader may remove a message from its room: one they could report, where they
 * moderate.
 *
 * @param message The message.
 * @param isOwn Whether the reader sent it.
 * @param isModerator Whether the reader moderates the room, by canRemoveIn.
 *
 * @returns True when its menu offers Remove message.
 */
export function isRemovable(message: TimelineMessage, isOwn: boolean, isModerator: boolean): boolean {
    return isModerator && isReportable(message, isOwn);
}

/**
 * Whether the reader moderates a room, as the platform decides it: a Chat Administrator, in a
 * channel. A direct message or a group has no moderator, since what two or a few people say to
 * each other is theirs.
 *
 * @param kind The room's kind.
 * @param isChatAdministrator Whether the reader is a Chat Administrator.
 *
 * @returns True when Remove message may be offered there.
 */
export function canRemoveIn(kind: RoomKind | null | undefined, isChatAdministrator: boolean): boolean {
    return kind === "channel" && isChatAdministrator;
}

/**
 * The menu's keys, one per action: a server action by its place in the message's list, since its
 * id is the server's and may be anything.
 */
export type MessageMenuKey = "edit" | "copy" | "link" | "forward" | "replyInDm" | "markUnread" | "pin" | "unpin" | "delete" | "block" | "report" | "remove" | `action ${number}`;

/**
 * The menu's groups, in order, split by a separator: the message itself, its place in the room,
 * the actions the server listed, and the end.
 */
export type MessageMenuGroup = "message" | "place" | "server" | "end";

/** One item of a message's menu, as the bar's More and the phone's sheet both draw it. */
export type MenuEntry = {
    key: MessageMenuKey;
    label: string;
    icon: string;
    group: MessageMenuGroup;
    isDanger?: boolean;
    isDisabled?: boolean;

    /** A key that does the same from elsewhere, such as Up for Edit; the bar draws it. */
    hint?: string;
};

/** What a menu needs to know beyond the message, so a later action adds no prop to either surface. */
export type MessageMenuContext = {
    isOwn: boolean;

    /** Drawn in the thread's drawer, where pins have no place. */
    isInThread: boolean;

    /** The reader is in the room; a room only previewed offers nothing. */
    isJoined: boolean;
    isPostingLocked?: boolean;

    /** No box here takes an answer to a message: posting is locked, or the thread it is drawn in is closed. */
    isClosedToAnswers?: boolean;

    /** The reader may pin in the room, by canPinIn. */
    canPin: boolean;

    /** The reader moderates the room, by canRemoveIn. */
    isModerator: boolean;

    /** The reader has DM Access, which Forward and Reply in direct message both reach; absent, as for a part drawn alone, they do not. */
    canDirectMessage?: boolean;

    /** The room is a channel, the one kind whose messages Reply in direct message answers. */
    isChannel?: boolean;

    /** Chat cannot reach its server, so what would send is drawn but disabled until it can. */
    isOffline?: boolean;
};

/**
 * Whether a message may be carried to another room, by a forward or a reply in a direct message,
 * as the platform allows it: a person's live, shown words, not a system line or a block post, not
 * by someone blocked, with words or files of its own. A forward that carried no note has none: its
 * card is the original's, which travels from the original alone.
 *
 * @param message The message.
 *
 * @returns True when Forward may be offered on it.
 */
export function isCarriable(message: TimelineMessage): boolean {
    const hasOwn = !!message.body?.trim() || (message.attachments?.length ?? 0) > 0 || !message.quoted?.kind;
    return isEditableMessage(message) && !message.blocked && hasOwn;
}

/**
 * Whether a message's author may be answered in a direct message: another person's channel
 * message, signed by a person, who is no bot, since a bot takes no direct message.
 *
 * @param message The message.
 * @param isOwn Whether the reader sent it.
 * @param isChannel Whether its room is a channel, the one kind whose messages are answered so.
 *
 * @returns True when its menu offers Reply in direct message.
 */
export function isRepliableInDm(message: TimelineMessage, isOwn: boolean, isChannel: boolean): boolean {
    return !isOwn && isChannel && !!message.person_alias_guid && !message.sender_is_bot && !message.sender_is_inactive;
}

/**
 * A message's menu, the one list the hover bar's More and the phone's sheet both draw: Edit for
 * the reader's own, Copy text and Copy link to message; for a reader with DM Access, Forward, and
 * Reply in direct message on another person's channel message (never a bot's), both disabled while chat cannot
 * reach its server; Mark unread on another's message in the feed, and Pin or Unpin for
 * one who may pin there; the server's actions,
 * one with a call outside the chat's prefix drawn but disabled; then Delete for the reader's own,
 * and for another person's Block, Report, and Remove message for one who moderates the room. Each
 * group is split from the next by a separator where drawn.
 *
 * @param message The message.
 * @param context Who is asking and where.
 *
 * @returns The entries, in order.
 */
export function messageMenu(message: TimelineMessage, context: MessageMenuContext): MenuEntry[] {
    const entries: MenuEntry[] = [];
    if (!context.isJoined) {
        return entries;
    }

    if (!context.isPostingLocked && context.isOwn && isEditableMessage(message)) {
        entries.push({ key: "edit", label: "Edit message", icon: "pencil", group: "message", hint: "Up" });
    }

    entries.push({ key: "copy", label: "Copy text", icon: "copy", group: "message" });
    entries.push({ key: "link", label: "Copy link to message", icon: "link", group: "message" });

    // Both reach a direct message, so both need DM Access, and both send, so both wait for the connection.
    if (context.canDirectMessage && isCarriable(message)) {
        const offline = context.isOffline ? { isDisabled: true } : {};
        entries.push({ key: "forward", label: "Forward", icon: "forward", group: "message", ...offline });
        if (isRepliableInDm(message, context.isOwn, !!context.isChannel)) {
            entries.push({ key: "replyInDm", label: "Reply in direct message", icon: "message", group: "message", ...offline });
        }
    }

    // The reader's own messages are read already, and a thread keeps a place of its own; the
    // messages that may be marked are those that may be pinned, a person's live words in the feed.
    if (!context.isOwn && !context.isInThread && isPinnable(message)) {
        entries.push({ key: "markUnread", label: "Mark unread", icon: "message-dot", group: "place" });
    }

    if (context.canPin && !context.isInThread && isPinnable(message)) {
        entries.push(message.pinned_at
            ? { key: "unpin", label: "Unpin message", icon: "pushpin-off", group: "place" }
            : { key: "pin", label: "Pin message", icon: "pushpin", group: "place" });
    }

    (message.actions ?? []).forEach((action, index) => {
        entries.push({ key: `action ${index}`, label: action.label, icon: "bolt", group: "server", isDisabled: !isActionCall(action.call) });
    });

    if (context.isOwn) {
        entries.push({ key: "delete", label: "Delete message", icon: "trash", group: "end", isDanger: true });
    }

    if (isSenderBlockable(message, context.isOwn)) {
        entries.push({ key: "block", label: "Block", icon: "ban", group: "end" });
    }

    if (isReportable(message, context.isOwn)) {
        entries.push({ key: "report", label: "Report", icon: "flag", group: "end" });
    }

    if (isRemovable(message, context.isOwn, context.isModerator)) {
        entries.push({ key: "remove", label: "Remove message", icon: "eye-off", group: "end", isDanger: true });
    }

    return entries;
}

/**
 * Whether an entry starts a new group, so a separator is drawn above it; the first entry never.
 *
 * @param entries The menu's entries.
 * @param index The entry's place.
 *
 * @returns True where its group differs from the one before.
 */
export function isGroupStart(entries: readonly MenuEntry[], index: number): boolean {
    return index > 0 && entries[index].group !== entries[index - 1].group;
}

/** Where a message row's requests go, and the place on the row a picker opens under. */
export type MessageRowPlace = {
    /** The row's message, read at each choice; null while a send is not stored yet. */
    message: () => TimelineMessage | null;

    request: (request: MessageActionRequest) => void;

    /** Opens a thread, at a reply when the place names one. */
    openThread: (place: ThreadPlace) => void;

    /** What a picker asked for by a control opens under, for a control that leaves with its sheet. */
    pickerOpener: (control: HTMLElement) => HTMLElement;
};

/** A message row's handlers for each of its parts, every choice made into a request. */
export type MessageRowRequests = {
    /** The bar's and the sheet's choices, one set for both. */
    actions: {
        replyInThread: (message: TimelineMessage) => void;
        quote: (message: TimelineMessage) => void;

        /** A menu entry chosen, by its key, about the message it was drawn for. */
        choose: (key: MessageMenuKey, message: TimelineMessage) => void;
        react: (message: TimelineMessage, code: string) => void;
        openPicker: (message: TimelineMessage, control: HTMLElement) => void;
    };

    reactions: { toggle: (code: string) => void, openPicker: (opener: HTMLElement) => void };

    editor: { save: (body: string) => void, cancel: () => void };

    runBlockAction: (action: MessageAction) => Promise<void>;

    /** The card's Remove, on the row's own message's link preview. */
    removePreview: () => void;
};

/**
 * What a message row hands its bar and sheet, its reaction chips, its editor and its block
 * buttons: each choice as one request about the row's message, so every way of acting on a
 * message asks in the same words. Reply in thread opens the thread the message belongs to: its
 * own as a root, as its thread pill does, or its root's as a reply, landed on it, as its
 * "Replied to a thread" label does. A chip's add opens the picker at itself, which the person
 * pressed and is looking at, and focus comes back to it; the picker keeps to its message should a
 * change take the add chip away while it is open.
 *
 * @param place Where the requests go, and the place on the row a picker opens under.
 *
 * @returns The handlers for each part.
 */
export function messageRowRequests(place: MessageRowPlace): MessageRowRequests {
    /** Asks about the row's message, when it is stored. */
    const about = (make: (message: TimelineMessage) => MessageActionRequest): void => {
        const message = place.message();
        if (message) {
            place.request(make(message));
        }
    };

    return {
        actions: {
            replyInThread: (message: TimelineMessage): void => place.openThread(threadPlaceOf(message)),
            quote: (message: TimelineMessage): void => place.request({ kind: "quote", message }),
            choose: (key: MessageMenuKey, message: TimelineMessage): void => {
                if (key === "edit" || key === "copy" || key === "link" || key === "forward" || key === "replyInDm" || key === "delete" || key === "block" || key === "report" || key === "remove" || key === "pin" || key === "unpin" || key === "markUnread") {
                    place.request({ kind: key, message });
                    return;
                }

                const action = key.startsWith("action ") ? (message.actions ?? [])[Number(key.slice("action ".length))] : undefined;
                if (action) {
                    place.request({ kind: "server", message, action });
                }
            },
            react: (message: TimelineMessage, code: string): void => place.request({ kind: "react", message, code }),
            openPicker: (message: TimelineMessage, control: HTMLElement): void => place.request({ kind: "openPicker", message, opener: place.pickerOpener(control) })
        },
        reactions: {
            toggle: (code: string): void => about(message => ({ kind: "react", message, code })),
            openPicker: (opener: HTMLElement): void => about(message => ({ kind: "openPicker", message, opener }))
        },
        editor: {
            save: (body: string): void => about(message => ({ kind: "saveEdit", message, body })),
            cancel: (): void => about(message => ({ kind: "cancelEdit", message }))
        },
        // The promise settles once the action has answered, so the button stays busy till then.
        runBlockAction: (action: MessageAction): Promise<void> => {
            const message = place.message();
            return message
                ? new Promise<void>(resolve => place.request({ kind: "server", message, action, onSettled: resolve }))
                : Promise.resolve();
        },
        removePreview: (): void => about(message => ({ kind: "removePreview", message }))
    };
}

/**
 * A message's words as the person reads them, so a mention is its name rather than its token:
 * what a copy writes, and the line a bot's post is listed by.
 *
 * @param message The message.
 *
 * @returns The text.
 */
export function messageText(message: Pick<TimelineMessage, "body" | "pieces">): string {
    return message.pieces ? message.pieces.map(piece => piece.text).join("") : message.body ?? "";
}

/**
 * Creates the actions.
 *
 * @param dependencies What the actions reach outside themselves.
 *
 * @returns The actions.
 */
export function createMessageActions(dependencies: MessageActionsDependencies): MessageActions {
    const state = reactive<MessageActionsState>({ editing: null, confirmingDelete: null, quotes: {}, crossings: {} }) as MessageActionsState;
    const mask = dependencies.mask;
    const { revisions } = dependencies.timelines;

    revisions.register(mask, (_channelId, id, update) => {
        if (state.confirmingDelete?.message.id === id) {
            update(state.confirmingDelete.message);
        }
        for (const [key, message] of Object.entries(state.quotes)) {
            if (message.id === id) {
                update(message);
                const crossing = state.crossings[key];
                if (crossing) {
                    crossing.quoted = layOnQuote(revisions.ledger, crossing.quoted);
                }
            }
        }
    },
    // a quote waits in its own conversation's box, which goes from the screen with that conversation
    () => { },
    () => maskHeld([
        ...Object.values(state.quotes),
        ...Object.values(state.crossings).map(crossing => crossing.quoted),
        ...(state.confirmingDelete ? [state.confirmingDelete.message] : [])
    ], mask));

    let isStopped = false;

    // Each editor opened, save sent and conversation switch takes the next number; an edit's
    // answer counts only while its number is still the newest.
    let editTurn = 0;

    // The words of each edit left unfinished, by message. They outlive the message, whose row draws them.
    const edits = reactive(new Map<number, KeptEdit>());

    /** Toasts a refusal: the server's sentence, or the client's own for its severity. */
    function notifyRefusal(channelId: string, error: ChatError): void {
        dependencies.notify({ code: error.code, text: messageForError(inRoomKind(error, dependencies.roomKind?.(channelId))), icon: "alert", tone: "failure", error });
    }

    /**
     * Why a mark unread was refused, by the failure-note rule: another try that can pass in the
     * mark's own words; a refusal for good in the server's sentence.
     */
    function markUnreadRefusal(channelId: string, error: ChatError): string {
        return isRefusedForGood(error) ? messageForError(inRoomKind(error, dependencies.roomKind?.(channelId))) : failedWords("Couldn't mark unread.").alone;
    }

    /**
     * Writes to the clipboard and says it was done, or that copy isn't available where there is
     * no clipboard, no text to write, or the browser refuses one.
     */
    async function writeToClipboard(text: (() => string) | null, done: ActionNotice): Promise<boolean> {
        if (isStopped) {
            return false;
        }

        if (!dependencies.writeText || !text) {
            dependencies.notify(copyUnavailableNotice);
            return false;
        }

        try {
            await dependencies.writeText(text());
        }
        catch {
            // The browser refused the clipboard, as it does outside a secure page or without focus.
            if (!isStopped) {
                dependencies.notify(copyUnavailableNotice);
            }
            return false;
        }

        if (!isStopped) {
            dependencies.notify(done);
        }
        return true;
    }

    /** A room and its drawer share one writer, including for a reply only the drawer holds. */
    function applyAnswer(channelId: string, event: string, payload: Record<string, unknown>): void {
        (dependencies.threads ?? dependencies.timelines).applyEvent(channelId, event, payload);
    }

    /** Opens the editor on a message, overtaking any save still out. */
    function startEdit(channelId: string, messageId: number): void {
        if (isStopped) {
            return;
        }

        editTurn++;
        state.editing = { channelId, messageId, isSaving: false, error: null };
    }

    return {
        state,

        get hasEdit() {
            return !!state.editing || edits.size > 0;
        },

        startEdit,

        startEditNewest: (channelId: string, rootId?: number | null): boolean => {
            if (isStopped || dependencies.isSending(channelId, rootId ?? null)) {
                return false;
            }

            // A thread's composer edits among the replies of its own thread, open in the drawer.
            let messages: TimelineMessage[];
            if (typeof rootId === "number") {
                const thread = dependencies.threads?.state.thread;
                messages = thread && thread.channelId === channelId && thread.rootId === rootId ? thread.replies : [];
            }
            else {
                messages = dependencies.timelines.state(channelId).messages;
            }

            for (let i = messages.length - 1; i >= 0; i--) {
                if (canEditMessage(messages[i], dependencies.personAliasGuid)) {
                    startEdit(channelId, messages[i].id);
                    return true;
                }
            }

            return false;
        },

        cancelEdit: (messageId = state.editing?.messageId): void => {
            if (messageId !== undefined) {
                edits.delete(messageId);
            }
            if (messageId === state.editing?.messageId) {
                editTurn++;
                state.editing = null;
            }
        },

        saveEdit: async (body, rootId, pieces): Promise<boolean> => {
            const editing = state.editing;
            if (isStopped || !editing) {
                return false;
            }

            const turn = ++editTurn;
            editing.isSaving = true;
            editing.error = null;

            // Words typed since are kept anew, so what comes of this save is never said of them.
            const kept = edits.get(editing.messageId);
            if (kept) {
                kept.savesOut = (kept.savesOut ?? 0) + 1;
            }

            const asked = dependencies.timelines.revisions.sequence;
            const result = await dependencies.call("chat_edit_message", { p_message_id: editing.messageId, p_body: body });
            if (isStopped) {
                return false;
            }
            if (kept) {
                kept.savesOut!--;
                if (result.ok) {
                    dependencies.onEditSaved?.(kept);
                }
                else if (isConnectionCause(result.error)) {
                    kept.isUnsure = true;
                }
            }

            if (!result.ok && result.error.code === "authz.leaders_only" && dependencies.onPostingClosed) {
                dependencies.onPostingClosed(editing.channelId, quoteKey(editing.channelId, rootId), body, pieces ?? [], result.error);
                if (turn === editTurn) {
                    edits.delete(editing.messageId);
                    state.editing = null;
                }
                return false;
            }

            // Overtaken, the saved words are only let go if no editor since has changed them. A
            // refusal has no editor left to stand under, so a notice tells it while the words are
            // still held for Edit; an edit cancelled meanwhile holds none. Its error is not passed
            // on, since the connection's state would hide it and says nothing of a lost edit.
            if (turn !== editTurn) {
                if (result.ok && edits.get(editing.messageId)?.text.trim() === body) {
                    edits.delete(editing.messageId);
                }
                const isRoomLost = (): boolean => !!dependencies.isRoomLost?.(editing.channelId);
                if (!result.ok && edits.has(editing.messageId) && !isRoomLost()) {
                    const reason = messageForError(inRoomKind(result.error, dependencies.roomKind?.(editing.channelId)));
                    dependencies.notify({ code: "edit-not-saved", text: `Your edit wasn't saved. ${reason}`, icon: "alert", tone: "failure", isOver: isRoomLost });
                }
                return false;
            }

            if (!result.ok) {
                // The editor stays with the text the person typed, so they can fix it or cancel.
                editing.isSaving = false;
                editing.error = inRoomKind(result.error, dependencies.roomKind?.(editing.channelId));
                return false;
            }

            // Laid over the message as its live edit would be, with the pieces the server built, so
            // a mention typed in the editor is drawn as a name at once and never as its token.
            const answer = (result.data ?? {}) as { edited_at?: string | null, pieces?: DisplayPiece[] | null };
            const latest = dependencies.timelines.revisions.ledger.get(editing.messageId)?.message?.changes.edited_at;
            edits.delete(editing.messageId);
            state.editing = null;
            const newer = answer.edited_at && typeof latest?.value === "string"
                ? Date.parse(answer.edited_at) > Date.parse(latest.value) : !latest || latest.at <= asked;
            if (newer) {
                applyAnswer(editing.channelId, "message.edited", { id: editing.messageId, channel_id: editing.channelId, body, pieces: answer.pieces ?? null, edited_at: answer.edited_at });
            }
            return true;
        },

        keepEditText: (messageId, text, pieces = null): void => {
            if (isStopped || state.editing?.messageId !== messageId) {
                return;
            }
            if (text === null) {
                edits.delete(messageId);
            }
            else {
                edits.set(messageId, { messageId, channelId: state.editing.channelId, text, pieces });
            }
        },

        keptEditText: (messageId: number): string | null => edits.get(messageId)?.text ?? null,

        keptEditPieces: (messageId: number): DisplayPiece[] | null => edits.get(messageId)?.pieces ?? null,

        endIfLoginOver: (): boolean => {
            if (!dependencies.isLoginOver?.()) {
                return false;
            }
            editTurn++;
            state.editing = null;
            edits.clear();
            return true;
        },

        editsIn: channelIds => Array.from(edits.values()).filter(edit => !edit.savesOut && channelIds.has(edit.channelId)),

        askDelete: (channelId: string, message: TimelineMessage): void => {
            if (isStopped) {
                return;
            }

            state.confirmingDelete = { kind: "delete", channelId, message };
        },

        askRemove: (channelId: string, message: TimelineMessage): void => {
            if (isStopped) {
                return;
            }

            state.confirmingDelete = { kind: "remove", channelId, message };
        },

        cancelDelete: (): void => {
            state.confirmingDelete = null;
        },

        confirmDelete: async (): Promise<boolean> => {
            const confirming = state.confirmingDelete;
            if (isStopped || !confirming) {
                return false;
            }

            // The dialog closes on the press; the tombstone comes with the answer. A delete is
            // not overtaken by a switch: it took place, and the timeline it lands in is held.
            state.confirmingDelete = null;
            const isRemove = confirming.kind === "remove";
            const result = await dependencies.call(isRemove ? "chat_remove_message" : "chat_delete_message", { p_message_id: confirming.message.id });
            if (isStopped) {
                return false;
            }

            if (!result.ok) {
                notifyRefusal(confirming.channelId, result.error);
                return false;
            }

            // Laid as the platform's own hide is heard live, so the row turns to the notice every
            // member sees at once, and the live change that follows writes the same over it.
            if (isRemove) {
                applyAnswer(confirming.channelId, "message.visibility", {
                    id: confirming.message.id,
                    channel_id: confirming.channelId,
                    state: "removed",
                    notice: removedNotice
                });
                dependencies.notify({ code: "message-removed", text: "Message removed", icon: "eye-off" });
                return true;
            }

            const answer = (result.data ?? {}) as { deleted_at?: string };
            applyAnswer(confirming.channelId, "message.deleted", {
                id: confirming.message.id,
                channel_id: confirming.channelId,
                deleted_at: answer.deleted_at ?? new Date().toISOString()
            });
            dependencies.notify({ code: "message-deleted", text: "Message deleted", icon: "trash" });
            return true;
        },

        removePreview: async (channelId: string, message: TimelineMessage): Promise<boolean> => {
            if (isStopped) {
                return false;
            }

            // The card goes as it is pressed, laid over every copy as the platform's own change
            // would be; with no revision it is recorded nowhere, so the live change that follows,
            // or a page, still orders against it.
            const held = message.metadata ?? null;
            const removed: MessageMetadata = { v: 1, removed: true };
            const lay = (metadata: MessageMetadata | null): void => applyAnswer(channelId, "message.preview", { id: message.id, channel_id: channelId, metadata });
            lay(removed);

            const result = await dependencies.call("chat_remove_preview", { p_message_id: message.id });
            if (isStopped) {
                return false;
            }

            if (!result.ok) {
                // Put back only over what this press laid: a change heard since is newer than both.
                if (toRaw(message.metadata) === removed) {
                    lay(held);
                }
                notifyRefusal(channelId, result.error);
                return false;
            }

            return true;
        },

        runAction: async (channelId: string, messageId: number, action: MessageAction): Promise<void> => {
            if (isStopped || !isActionCall(action.call)) {
                return;
            }

            const result = await dependencies.call(action.call, { p_message_id: messageId, p_action_id: action.id });
            if (isStopped) {
                return;
            }

            if (!result.ok) {
                notifyRefusal(channelId, result.error);
                return;
            }

            // The function's answer is the sentence the person is shown; one without says nothing.
            const notice = (result.data as { notice?: unknown } | null)?.notice;
            if (typeof notice === "string" && notice !== "") {
                dependencies.notify({ code: `action ${action.id}`, text: notice, icon: "bolt" });
            }
        },

        setPinned: async (channelId: string, message: TimelineMessage, isPinned: boolean): Promise<boolean> => {
            if (isStopped) {
                return false;
            }

            // The marker shows at once on every copy held; the list waits for the answer, since a
            // read of it now would not hold the pin yet.
            const before = message.pinned_at ?? null;
            const pinOf = (pinnedAt: string | null): MessagePinnedEvent => ({ id: message.id, channel_id: channelId, pinned_at: pinnedAt });
            applyAnswer(channelId, "message.pinned", pinOf(isPinned ? new Date().toISOString() : null));

            // The answer carries no revision, so a live pin change heard while the call is out,
            // another person's unpin for one, is newer than it and already laid where it belongs.
            const heldBefore = dependencies.timelines.heldRev(message.id, "pin");
            const result = await dependencies.call("chat_pin_message", { p_message_id: message.id, p_is_pinned: isPinned });
            if (isStopped) {
                return false;
            }

            const isOutrun = dependencies.timelines.heldRev(message.id, "pin") > heldBefore;
            if (!result.ok) {
                if (!isOutrun) {
                    applyAnswer(channelId, "message.pinned", pinOf(before));
                }
                notifyRefusal(channelId, result.error);
                return false;
            }

            if (!isOutrun) {
                const answer = (result.data ?? {}) as { pinned_at?: string | null };
                applyAnswer(channelId, "message.pinned", pinOf(answer.pinned_at ?? null));
                dependencies.pins?.applyEvent(channelId, "message.pinned", pinOf(answer.pinned_at ?? null));
            }
            dependencies.notify(isPinned
                ? { code: "message-pinned", text: "Message pinned", icon: "pushpin" }
                : { code: "message-unpinned", text: "Message unpinned", icon: "pushpin-off" });
            return true;
        },

        markUnread: async (channelId: string, message: TimelineMessage): Promise<boolean> => {
            if (isStopped || !dependencies.markUnread) {
                return false;
            }

            const settle = dependencies.markUnread(channelId, message);
            const result = await dependencies.call("chat_mark_unread", { p_channel_id: channelId, p_message_id: message.id });
            if (isStopped) {
                return false;
            }

            if (!result.ok) {
                settle(null);
                dependencies.notify({ code: result.error.code, text: markUnreadRefusal(channelId, result.error), icon: "alert", tone: "failure", error: result.error });
                return false;
            }

            settle(result.data as MarkUnreadAnswer);
            return true;
        },

        copy: async (message: TimelineMessage, text: string = messageText(message)): Promise<void> => void await writeToClipboard(() => text, copiedNotice),

        copyWords: words => writeToClipboard(() => words, copiedNotice),

        // The page's address is read as the link is asked for, so a page reached by another
        // address since still writes its own.
        copyLink: async (channelId: string, message: TimelineMessage): Promise<void> => {
            const pageHref = dependencies.pageHref;
            await writeToClipboard(pageHref ? () => messageLinkOf(pageHref(), channelId, message) : null, linkCopiedNotice);
        },

        startQuote: (key: string, message: TimelineMessage, crossing?: QuoteCrossing): void => {
            if (!isStopped) {
                // the message may be one kept a while, as a quote a refused send gives back: it takes
                // what was heard of it since, and the people blocked as they now stand
                state.quotes[key] = mask(layNewer(revisions.ledger, message, null));
                // a quote started in place of one that crossed rooms crosses nothing
                if (crossing) {
                    state.crossings[key] = crossing;
                }
                else {
                    delete state.crossings[key];
                }
            }
        },

        // A page of one, ending at the message, through the one way in for what is read: a deletion
        // or a hide found there reaches every view that holds it. One read by the time it is sent
        // changes nothing, and one that cannot be read is asked again by the next.
        resync: (rooms?: ReadonlySet<string>): void => {
            for (const [key, message] of Object.entries(state.quotes)) {
                const crossing = state.crossings[key];
                const channelId = crossing ? crossing.channelId : key.split("/")[0];
                if (isStopped || message.deleted_at || !channelId || (rooms && !rooms.has(channelId))) {
                    continue;
                }
                const asked = revisions.sequence;
                const page = { p_before_id: message.id + 1, p_limit: 1 };
                void (typeof message.parent_id === "number"
                    ? dependencies.call("chat_get_thread_history", { p_root_id: message.parent_id, ...page })
                    : dependencies.call("chat_get_history", { p_channel_id: channelId, p_after_id: null, ...page })
                ).then(result => {
                    const read = result.ok ? (result.data as Partial<HistoryPage> | null)?.messages?.find(row => row.id === message.id) : undefined;
                    if (read && result.ok && !isStopped) {
                        revisions.read(channelId, read, revOf(result.data), asked);
                    }
                });
            }
        },

        cancelQuote: (key: string): void => {
            delete state.quotes[key];
            delete state.crossings[key];
        },

        // The quotes stay, each kept to its own conversation, so going back finds it still there;
        // so do an unfinished edit's words, for when that message is edited again.
        switchConversation: (_channelId: string | null): void => {
            editTurn++;
            state.editing = null;
            state.confirmingDelete = null;
        },

        stop: (): void => {
            // for good: what is on screen stays as it was, and nothing still out lands in it
            isStopped = true;
            // an unfinished edit's words are this person's, held only while chat runs for them
            edits.clear();
        }
    };
}
