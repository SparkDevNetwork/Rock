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
// The shapes the chat platform sends back, as its calls and live events define them. Property
// names are the platform's own snake_case, because these are read straight off its JSON; mapping
// every message to camelCase on arrival would cost a copy of each for no reader's benefit.
/* eslint-disable @typescript-eslint/naming-convention */

/**
 * What kind of room a row is, as the platform says by its live head count: a shared channel, a
 * conversation of two, or a group.
 */
export type RoomKind = "channel" | "person" | "group";

/**
 * A place focus can be put by name: the element carrying the matching `data-focus-stop` mark, so
 * a lookup never depends on a test id or on which component draws it. Which of the header's
 * elements is its stop, the title or the details button around it, is the header's choice. Two
 * are found by the frame instead, having no one mark: where the panel shown starts, and where
 * a full view starts.
 */
export type FocusStop =
    | "header"
    | "composer"
    | "composer-locked"
    | "join"
    | "row"
    | "new-message"
    | "members-button"
    | "threads-button"
    | "pins-button"
    | "search-button"
    | "sidebar-me"
    | "activity-button"
    | "member"
    | "more"
    | "panel-close"
    | "panel-back"
    | "threads-row"
    | "mentions-row"
    | "search-row"
    | "thread-summary"
    | "details-identity"
    | "leave-question"
    | "panel-start"
    | "view-back"
    | "view-start";

/** A bottom sheet's height: as tall as its content, or the one taller height a picker takes. */
export type SheetHeight = "content" | "picker";

/**
 * A system line's kind, as Rock gave it when it posted the line; a line with none is told by the
 * info mark.
 */
export type SystemKind = "joined" | "left" | "added" | "removed" | "renamed";

/**
 * A person as every answer and live event names one: their primary alias, their name, and their
 * photo, null only when they have none, so a face draws initials only for someone with no photo.
 */
export type ChatPerson = {
    /** Only a historical conversation of two retains an inactive peer. */
    is_inactive?: boolean;
    person_alias_guid: string;
    nick_name: string | null;
    last_name: string | null;
    avatar_url: string | null;
};

/**
 * A person's online status as the platform decides it for one reader, at one instant: when it was
 * decided, as epoch microseconds in a JSON integer, so two decisions inside one millisecond still
 * order; and, where the platform tells the reader anything, her state and the server time it holds
 * to. A decision time alone says the reader is shown nothing of her from then, whether she is
 * offline, hidden from this reader, blocked or unrelated.
 */
export type PersonStatus = {
    as_of: number;
    state?: "online" | "away" | "busy";

    /** Her freshest page's end, a server time; nothing is drawn of her past it. */
    until?: string;

    /** When her Busy ends, a server time; left out when it has no end. */
    busy_until?: string;

    /** Her automatic state under Busy, sent only on the reader's own entry and only while Busy. */
    auto?: "online" | "away";
};

/** What a face draws of a person's status: the state, the words a label and a tip read, and the store's revision for it. */
export type FaceStatus = {
    /** Hidden is the person's own face alone, under Appear offline. */
    state: "online" | "away" | "busy" | "hidden";

    /** What a screen reader hears after the name, such as ", busy until 3:00 PM". */
    label: string;

    /** What the tooltip reads, such as "Busy until 3:00 PM"; her own face's in her own words, such as "Busy, notifications paused". */
    tip: string;

    /** When a Busy drawn ends, in server epoch milliseconds; null for no end and for any other state. */
    busyUntil: number | null;

    /** Moves only when what is drawn changes, so a face mounted at a revision draws as state and fades only for a later one. */
    revision: number;
};

/** A scheduled message as the server lists it, identified by its author's attempt. */
export type ScheduledRow = {
    id: string;
    revision: number;
    channel: { channel_id: string, name: string | null, icon_url: string | null } | null;
    body: string;
    pieces: DisplayPiece[] | null;
    send_at: string;
    not_posted_reason: string | null;
};

/** One row of the sidebar, as chat_get_bootstrap returns it. */
export type SidebarRow = {
    channel_id: string;
    name: string | null;
    icon_url: string | null;
    channel_type: string;
    is_public: boolean;
    always_shown: boolean;
    is_member: boolean;
    is_favorite: boolean;
    notify_mode: string | null;
    is_leader: boolean;
    can_mention_all: boolean;
    last_message_id: number | null;
    last_message_at: string | null;
    last_message_type: string | null;
    last_sender_nick_name: string | null;
    last_sender_last_name: string | null;
    last_sender_avatar_url?: string | null;
    last_sender_listed: boolean;
    last_message_preview: string | null;

    /** Whether the last message is the reader's own, under any of their aliases; false with none. */
    last_message_is_own: boolean;

    /**
     * Whether Rock posted the last message, under the reader's name or another's. One posted in
     * the reader's name reads "You: " and still makes the row unread; one they typed does not.
     */
    last_message_posted_by_rock: boolean;
    read_cursor: number | null;
    is_unread: boolean;
    mention_count: number;

    /**
     * Messages above the reader's place that name everyone with @all, not their own and not
     * already counted by name. The sidebar's badge adds it to mention_count; the app's icon does not.
     */
    all_mention_count: number;

    /**
     * Whether the reader marked the room unread and has not read past the mark since. It keeps the
     * row bold over a last message they typed; absent from a platform older than mark unread.
     */
    is_marked_unread?: boolean;

    /** The number of the person's newest mark unread of the room, standing or ended; null before their first. */
    mark_no?: number | null;

    /** Whether a scheduled message of theirs keeps the room unread, rather than a mark they made. */
    is_kept_by_schedule?: boolean;

    /** Whether the @ picker lists people here: the reader may see the roster, or leads the room. */
    can_mention: boolean;

    /**
     * Whether the room rings a bell the reader joins: a room past 100 members they are in. False on
     * a room they are not in; absent from a platform older than the bell.
     */
    rings?: boolean;
    /** The same people by name only, which a platform older than the people sends alone. */
    dm_names?: string[] | null;

    /**
     * A direct message's other people without a name of its own, up to four, in its title's order;
     * absent from a platform older than this field.
     */
    dm_people?: ChatPerson[] | null;
    dm_other_count: number | null;

    /** What kind of room this is; every screen reads this rather than counting the names it is shown. */
    room_kind: RoomKind;

    /** The name the room shows: its own, or for a direct message without one its other people. */
    title: string;

    /** The whole line the row draws under its title, its empty state and its "You: " included. */
    preview_line: string;

    /**
     * Whether a send here would be taken, and if not its code and the server's sentence, as the
     * sidebar call reads them for each row; a row the client made itself carries none.
     */
    is_read_only?: boolean;
    can_post?: boolean;
    can_post_code?: string | null;
    can_post_reason?: string | null;

    /** The longest message the send takes here, in characters. */
    max_length?: number;

    /**
     * The room's description, which the header's line shows from the first frame; absent from a
     * platform older than this field, and null for a room with none.
     */
    description?: string | null;

    /**
     * The room's revision as the sidebar read it, which a room whose timeline is held compares with
     * the revision it has applied; a row the client made itself carries none.
     */
    rev?: number;

    /**
     * Whether the person hid the room from this screen. The platform's sidebar leaves a hidden room
     * out, so only a row the person hid here, while it is open, carries it.
     */
    hidden?: boolean;

    /**
     * A row the client made for a message of the person's that was not sent, in a conversation the
     * platform does not list, so there is nothing of it to star, hide or mute.
     */
    is_stand_in?: boolean;
};

/** A leader of a channel, as chat_get_channel lists up to three of them by name. */
export type ChannelLeader = ChatPerson;

/** One of the other people in a direct message, as chat_get_channel lists up to eight of them. */
export type ChannelPerson = ChannelLeader & {
    /** Their badges, whatever their profile details setting; null for someone kept in a conversation of two though not listed. */
    details: PersonDetails | null;

    /** Their online status for the reader, sent for every person where status is on. */
    status?: PersonStatus;
};

/** What chat_get_channel answers about one room, read when it opens. */
export type ChannelFacts = {
    channel_id: string;
    name: string | null;
    icon_url: string | null;
    channel_type: string;
    is_member: boolean;
    can_post: boolean;
    is_read_only?: boolean;
    can_post_code: string | null;

    /** The server's sentence for why the reader cannot post, or null when they can. */
    can_post_reason: string | null;
    max_length: number;
    can_leave: boolean;

    /**
     * What kind of room it is by the platform's own head count, so a room opened outside the
     * sidebar's list is worded by its kind as the list's rows are; absent from a platform older
     * than this field.
     */
    room_kind?: RoomKind;
    description: string | null;
    group_type_name: string | null;
    campus_id: string | null;
    is_public: boolean;

    /** The room's listed members, each person once. */
    member_count: number;

    /** Up to three listed leaders by name; empty for a direct message. */
    leaders: ChannelLeader[];

    /**
     * Up to three of the room's people for the header's stack, its leaders first; empty for a
     * direct message and where the room hides its roster from the reader.
     */
    faces?: ChatPerson[];

    /** For a direct message, up to eight of the others; empty for a channel. */
    people: ChannelPerson[];
};

/** One public channel of Browse channels, as chat_list_directory lists them by name. */
export type DirectoryRow = {
    channel_id: string;
    name: string | null;
    icon_url: string | null;
    campus_id: string | null;
    is_member: boolean;
    is_read_only?: boolean;
    can_post_code: string | null;
    description: string | null;
    group_type_name: string | null;

    /**
     * The room's present members, the count its header shows; null for a room not counted yet, which
     * shows no count rather than 0, and absent from a platform before Browse showed it.
     */
    member_count?: number | null;
};

/** What chat_list_directory answers: a page of rows, and every room matching, counted past the page. */
export type DirectoryPage = {
    channels: DirectoryRow[];
    total: number;
};

/**
 * One piece of a message body as the server built it. Every piece has a text, which is what a
 * client that does not know its type shows; the other keys depend on the type.
 */
export type DisplayPiece = {
    point?: 1 | -1;
    type: string;
    text: string;
    [key: string]: unknown;
};

/**
 * One block of a laid-out message. Every block carries a fallback text block, drawn when this
 * client does not know the block's type.
 */
export type MessageBlock = {
    type: string;
    fallback?: DisplayPiece;
    [key: string]: unknown;
};

/**
 * An action the server lists on a message, the same for every viewer. Its call names the
 * function it runs, which the client calls only under the chat's action prefix.
 */
export type MessageAction = {
    id: string;
    label: string;
    call: string;
};

/**
 * One file a message carries, as the platform summarises it on the message when it is sent; the
 * summary never changes after. The key names the file's bytes in storage, and a link to them is
 * signed only for someone who can read the message.
 */
export type FileItem = {
    /** The upload's id, which names the file everywhere, the link cache included. */
    id: string;
    key: string;

    /** An image is drawn in the message; any other file is a card to download. */
    kind: "image" | "file";
    name: string;

    /** Bytes as stored. */
    size: number;

    /** The declared type, bare, which the stored file was checked against at send. */
    type: string;

    /** An image's size after its orientation, so its place is held before it loads; null for a file. */
    width?: number | null;
    height?: number | null;

    /**
     * A tiny blurred picture of a photo, a webp or jpeg data URL the sender's browser made, drawn
     * at once while the photo loads; null for a file and for a photo sent before previews.
     */
    preview?: string | null;
};

/**
 * A GIF a message carries, as the platform built it from the search's signed token: KLIPY's media
 * as KLIPY gave it, never a file of ours, so nothing is signed to draw it.
 */
export type GifItem = {
    /** Minted when the message was sent, so a list keyed by id holds a GIF as it does a file. */
    id: string;
    kind: "gif";
    slug: string;

    /** KLIPY's title, read aloud as the GIF's name; possibly empty, and never shown as text. */
    title: string;

    /** The looping mp4 and its first frame. */
    url: string;
    still: string;
    width: number;
    height: number;

    /**
     * The signed token a picked GIF waits to be sent with. Only a staged or pending GIF has one;
     * the platform never stores it or answers it.
     */
    token?: string;
};

/** What a message carries: files, or a GIF. A kind a later platform adds is drawn by no one here. */
export type AttachmentItem = FileItem | GifItem;

/** One GIF the platform's search answered, signed for a send by the church that asked. */
export type GifResult = {
    token: string;
    slug: string;
    title: string;

    /** The mp4 and still a message stores, drawn in the clear while it is staged and sent. */
    url: string;
    still: string;

    /** The small animated preview the picker draws, with its own size. */
    preview: { url: string, width: number, height: number };

    /** KLIPY's tiny blurred stand-in, drawn while the preview loads; null when it sent none. */
    blur: string | null;
    width: number;
    height: number;
};

/**
 * Whether an item is a file of ours, a photo or a card, rather than a GIF or a kind this client
 * does not know.
 *
 * @param item What a message carries.
 *
 * @returns True for a photo or a file.
 */
export function isFileItem(item: AttachmentItem): item is FileItem {
    return item.kind === "image" || item.kind === "file";
}

/**
 * Whether an item is a GIF.
 *
 * @param item What a message carries.
 *
 * @returns True for a GIF.
 */
export function isGifItem(item: AttachmentItem): item is GifItem {
    return item.kind === "gif";
}

/**
 * The message a message quotes, as the platform previews it. Its body is withheld once it is
 * hidden or removed, and it is deleted or gone when the original went.
 */
export type QuotedMessage = {
    id: number;
    person_alias_guid: string | null;
    sender_nick_name?: string | null;
    sender_last_name?: string | null;
    sender_avatar_url?: string | null;
    body: string | null;
    pieces?: DisplayPiece[] | null;

    /** Its files, withheld with its body. */
    attachments?: AttachmentItem[] | null;
    visibility?: string;
    visibility_notice?: string | null;
    created_at: string;
    deleted_at?: string | null;

    /** True on a quote of someone the reader blocked, which says nothing of what it quotes; absent otherwise. */
    blocked?: boolean;

    /**
     * How the quote crossed from another room: a forward, or a reply to a channel message in a
     * direct message with its author. Absent on a quote of a message in the same room. With a
     * kind, the words, pieces and files are the ones frozen when it was sent, so a later edit of
     * the original never reaches another room; its author, time and state are still the original's.
     */
    kind?: QuoteKind | null;

    /**
     * The original's room by name: on a page, to a reader in that room, and to anyone else only
     * while it is a public channel, so a private group is never named to someone outside it; a live
     * event names a public channel alone. Null otherwise.
     */
    room_name?: string | null;

    /**
     * The original's room, given only to a reader who is in it, so the quote can open the original
     * there and a reader outside it learns nothing of the room; null otherwise.
     */
    channel_id?: string | null;

    /** The thread the original replies in, so opening it lands in that thread; null for a message in the conversation. */
    parent_id?: number | null;
};

/** How a quote crossed from another room; see QuotedMessage.kind. */
export type QuoteKind = "forward" | "reply";

/** One message of a channel's timeline, as chat_get_history returns it. */
export type TimelineMessage = {
    helped?: boolean;
    helped_by?: HelpedBy | null;
    id: number;
    parent_id?: number | null;
    quoted_message_id?: number | null;

    /** The quoted message's preview; null when it quotes nothing, or the original is gone. */
    quoted?: QuotedMessage | null;

    /**
     * Whether the reader sent it, under any of their aliases. Only a page carries it, since a
     * live copy goes to every viewer alike.
     */
    is_own?: boolean;

    /** The actions the server lists on it; empty when it lists none. */
    actions?: MessageAction[] | null;

    /** Its reactions as the server counts them, in the catalog's picker order; empty when none. */
    reactions?: Reaction[];
    shown_in_channel?: boolean;
    person_alias_guid: string | null;
    sender_nick_name?: string | null;
    sender_last_name?: string | null;
    sender_avatar_url?: string | null;
    sender_listed?: boolean;
    /** A historical author can have a card without being a live member. */
    sender_is_inactive?: boolean;

    /**
     * Whether the sender leads this channel now, under any of their merged records; false in a
     * direct message and on a system line. Kept live, as a renamed sender's name is.
     */
    sender_is_leader?: boolean;

    /**
     * The sender's badge keys, empty for someone whose badges do not show; left out by a platform
     * from before messages carried them. Read as it arrives, by what draws badges beside names.
     */
    sender_badge_keys?: string[] | null;

    /** Whether the sender is a church's bot; sent only when it is, and withheld with the name from a reader who blocked it. */
    sender_is_bot?: boolean;
    message_type: string;

    /** What a system line says happened, as Rock gave it; null on any other message, and on a line Rock gave none. */
    system_kind?: SystemKind | null;
    body: string | null;

    /** The body's pieces as the server built them; null when the body is plain text. */
    pieces?: DisplayPiece[] | null;

    /** The message laid out in blocks, drawn in place of the body; null for an ordinary message. */
    blocks?: MessageBlock[] | null;

    /**
     * The files it carries, in the order they were attached; null for none. Carried wherever the
     * body is and withheld wherever the body is, so a hidden or deleted message shows none.
     */
    attachments?: AttachmentItem[] | null;

    /**
     * What the platform learned about the message after it was stored: the preview of the page its
     * first link opens, or that the sender removed it. Withheld wherever the body is.
     */
    metadata?: MessageMetadata | null;
    reply_count?: number;
    last_reply_at?: string | null;
    participant_count?: number;

    /** The newest people to reply, newest first, at most four; null when there is no live reply. */
    repliers?: Replier[] | null;

    /** Whether the reader follows this root's thread; null when it is not a root with live replies. */
    thread_following?: boolean | null;

    /**
     * Whether the reader follows this root and someone replied past their place in the thread;
     * null when it is not a root with live replies.
     */
    thread_unread?: boolean | null;
    created_at: string;
    edited_at?: string | null;

    /** When the message was pinned to its room for everyone who reads it; null or absent when it is not. */
    pinned_at?: string | null;
    deleted_at?: string | null;

    /** visible, hidden or removed; the platform decides, and a hidden or removed body is withheld. */
    visibility?: string;

    /** The server's sentence shown in place of a hidden or removed message. */
    visibility_notice?: string | null;

    /** The server's sentence about the person's own send, shown under it. */
    notice?: string | null;

    /**
     * The key the message was sent under, the sender's retry key; null for a message sent without
     * one. Every copy of a message carries it, so the sender's row and each copy are one message.
     */
    client_key?: string | null;

    /**
     * True on a message by someone the reader blocked, which keeps its row, id, time and thread
     * counts and withholds its sender and everything it says; absent on every other message.
     */
    blocked?: boolean;
};

/**
 * One emoji's reactions on a message, as a page and the add's and remove's answer carry them. The
 * glyph comes from the server, so an emoji this client has never seen still draws.
 */
export type Reaction = {
    code: string;
    count: number;

    /** Whether the reader is among those who reacted with it, under any of their aliases. */
    mine: boolean;
    emoji: string | null;
    image_url: string | null;
    label: string;

    /**
     * The newest three who reacted with it, newest first, the reader among them as anyone else; the
     * first three of the full list. Absent on a chip drawn before the server answered, read as none.
     */
    reactors?: ChipReactor[];
};

/**
 * One person who reacted, under their primary alias, with no name or photo for a person the chat
 * no longer lists. The time and the alias it was made under place them in the full list.
 */
export type ChipReactor = ChatPerson & {
    reacted_at: string;

    /** The alias the reaction was made under, which pages the list. */
    reactor_person_alias_guid: string;
};

/** The glyph of an emoji, which is all a toggle or a new chip needs of it. */
export type EmojiGlyph = {
    code: string;
    emoji: string | null;
    image_url: string | null;
    label: string;
};

/** One of the church's favorite reactions, as the bootstrap's reactions key lists them in order. */
export type ReactionFavorite = EmojiGlyph;

/** One emoji the picker offers, as chat_list_emojis returns them in picker order. */
export type CatalogEmoji = EmojiGlyph & {
    category: string;
    keywords: string[];
};

/** What chat_add_reaction and chat_remove_reaction return: the message's whole list. */
export type ReactionAnswer = {
    message_id: number;
    reactions: Reaction[];
};

/** One person who reacted, as chat_list_reactors returns them, newest first, with the emoji they reacted with. */
export type Reactor = ChipReactor & {
    code: string;
};

/** Where the next page of the full list starts: after this row. */
export type ReactorsCursor = Pick<Reactor, "reacted_at" | "reactor_person_alias_guid" | "code">;

/** What chat_list_reactors returns. */
export type ReactorsPage = {
    reactors: Reactor[];
    has_more: boolean;
};

/**
 * A page of who reacted; the failure that kept it, so the list can ask whether the connection's
 * state speaks for it; or null when there is no page to have, the chat stopped or nothing to ask.
 */
export type ReactorsAnswer = ReactorsPage | ChatError | null;

/**
 * A reaction added or removed, on a channel topic. Its alias is the one the reaction was made
 * under, which tells the reader's own from everyone else's.
 */
export type ReactionEvent = EmojiGlyph & {
    message_id: number;
    channel_id: string;
    person_alias_guid: string;

    /** The chip's newest three as the server read them after the change, none once it is empty. */
    reactors: ChipReactor[];

    /**
     * The chip's count as a page reads it after the change, 0 once it is empty or the message is
     * hidden or deleted. A reaction carries no revision, so the count is set, never added to.
     */
    count: number;
};

/** One person who replied in a thread, under their primary alias. */
export type Replier = {
    person_alias_guid: string;
    nick_name: string | null;
    last_name: string | null;
    avatar_url: string | null;
};

export type HelpedBy = { people: Replier[], count: number };

/** A page of history, as chat_get_history returns it. */
export type HistoryPage = {
    messages: TimelineMessage[];
    read_cursor: number | null;

    /** How many messages past the read position are news to the reader, up to 100. */
    unread_count: number;

    /**
     * The first of them, which the New divider stands above; null with nothing unread or no read
     * position. Every page the platform answers carries it; a stand-in page may leave it out.
     */
    first_unread_id?: number | null;
    has_more: boolean;

    /**
     * The room's revision, read before the messages, so every change up to it is in them; it says
     * nothing of messages the page does not carry. A stand-in page may leave it out.
     */
    rev?: number;

    /** Who is typing in the conversation now, on a page that reaches its newest message; left out by any other, and by a platform that does not say. */
    typing?: TypingSnapshot[];
};

/** A page of a thread, as chat_get_thread_history returns it: the replies newest first. */
export type ThreadPage = {
    root: TimelineMessage | null;
    messages: TimelineMessage[];
    read_cursor: number | null;
    unread_count: number;
    following: boolean;
    has_more: boolean;

    /** The room's revision, read before the root and its replies, as a history page's is. */
    rev?: number;

    /** Who is typing a reply now, on the thread's first page, as a history page says it. */
    typing?: TypingSnapshot[];
};

/** One row of the threads list, as chat_list_threads returns it. */
export type ThreadListRow = {
    channel_id: string;

    /** The root, carrying its repliers as every message does. */
    root: TimelineMessage;
    reply_count: number;
    last_reply_at: string | null;
    last_reply_id: number | null;
    participant_count: number;
    following: boolean;
    has_unread: boolean;
    mention_count: number;
};

/** What chat_list_threads returns. */
export type ThreadListPage = {
    threads: ThreadListRow[];
    has_more: boolean;
};

/** What chat_follow_thread returns. */
export type FollowThreadAnswer = {
    following: boolean;
    read_cursor: number | null;
};

/**
 * What chat_mark_thread_read returns: the position as stored, the thread's last reply, and the
 * root's bold for the reader as every page reads it (null when it has no live reply).
 */
export type MarkThreadReadAnswer = {
    read_cursor: number | null;
    last_reply_id: number | null;
    thread_unread: boolean | null;
};

/** What chat_send_message returns: the stored message, and the server's sentence about it. */
export type SendAnswer = {
    id: number;
    created_at: string;
    notice: string | null;

    /** When the message was deleted, for a send repeated after it: nothing of it is left to show. */
    deleted_at?: string;

    /** The pieces the stored row draws, so the sender's own message shows them at once. */
    pieces?: DisplayPiece[] | null;
    blocks?: MessageBlock[] | null;

    /** The files as stored, in the order sent; null for none. */
    attachments?: AttachmentItem[] | null;
};

/**
 * What chat_mark_read returns: the position as stored, and the channel's last message. A mark
 * unread's answer is one too, with the rest of its fields; another tab's read names only the
 * position.
 */
export type MarkReadResult = {
    read_cursor: number | null;
    last_message_id: number | null;

    /**
     * Whether the person marked the room unread and has not read past the mark since; a read that
     * moves the position answers false. Absent from a platform older than mark unread.
     */
    is_marked_unread?: boolean;

    /**
     * The number of the person's newest mark unread of the room, standing or ended, one higher at
     * each; null before their first. What says it is ordered by it, never by when it arrived.
     */
    mark_no?: number | null;

    /** Whether a scheduled message of theirs keeps the room unread, rather than a mark they made. */
    is_kept_by_schedule?: boolean;

    /** A mark unread's first unread message, the one marked; absent from a save. */
    first_unread_id?: number | null;

    /** A mark unread's count of what is news from there, as the strip counts it; absent from a save. */
    unread_count?: number;

    /** A mark unread's mentions by name and with @all from there, as the sidebar counts them; absent from a save. */
    mention_count?: number;
    all_mention_count?: number;
};

/**
 * What chat_mark_unread returns, and channel.read carries for a mark: the position moved back to
 * just before the message, and the room's unread worked out from there by the platform's rule.
 */
export type MarkUnreadAnswer = Required<MarkReadResult> & {
    channel_id: string;
};

/** One person chat_search_people answers. */
export type PersonRow = {
    person_alias_guid: string;
    nick_name: string;
    last_name: string;
    avatar_url: string | null;

    /** Their campus, by the guid the init box names it under; null when they have none. */
    campus_id?: string | null;

    /** Whether they are in the room the search was asked for; sent only when one was named. */
    in_room?: boolean;

    /** Their online status for the reader, sent for every person where status is on. */
    status?: PersonStatus;
};

/**
 * A conversation offered by name beside the people a search found, as Forward offers every one the
 * reader is in: a channel, a direct message or a group, named and drawn as the sidebar's row is, so
 * a row is handed down as it is.
 */
export type RoomPick = Pick<SidebarRow, "channel_id" | "is_public" | "icon_url"> & {
    /** The name the sidebar's row is drawn under: a channel's own, or a direct message's people. */
    name: string;

    /** What kind it is. Only a channel comes without one, from a page that offers channels alone. */
    room_kind?: RoomKind;

    /** A direct message's other people, which its face draws; none for a channel. */
    dm_people?: ChatPerson[] | null;

    /**
     * The same people by name only, which a platform older than the people sends alone; sent only
     * for a conversation titled by its people, so a named group's list is empty.
     */
    dm_names?: string[] | null;

    /** How many other people a direct message has, which a group's face counts. */
    dm_other_count?: number | null;
};

/** One person as chat_get_person answers for the profile card, in the room the card was opened from. */
export type PersonProfile = PersonRow & {
    /** Historical identity only, even if Rock answered before the person became inactive. */
    is_inactive?: boolean;
    chat_points?: number;
    /** Their campus, shown whatever their setting; null when they have none. */
    campus_id: string | null;

    is_self: boolean;

    /** Leads that room; false in a direct message and wherever the room hides its roster. */
    is_leader: boolean;

    /**
     * Their badges, whatever their profile details setting; absent from a platform that sent them
     * only within the details.
     */
    badge_keys?: string[];

    /** Set when they show the caller their details; null when they do not, for whatever reason. */
    details: PersonDetails | null;

    /** Whether the caller may message them: never themselves, nor someone they blocked. */
    can_message: boolean;

    /** Whether the caller blocked them, which the card offers to undo; never whether they blocked the caller. */
    is_blocked?: boolean;

    /** Whether they are a church's bot, whose card says what it is and is no way to reach it; sent only when they are. */
    is_bot?: boolean;

    /** The two-person conversation the caller already has with them, or null. */
    dm_channel_id: string | null;

    /**
     * The channels and groups both the caller and this person are in today, newest activity first,
     * capped; absent from a platform before profiles listed them.
     */
    shared_conversations?: SharedConversation[];

    /** Whether they share more conversations than the ones listed; never how many, which the cap does not count. */
    shared_conversations_more?: boolean;
};

/** A conversation the caller and a person are both in, as a profile lists it; never their direct message. */
export type SharedConversation = {
    channel_id: string;
    name: string;
    kind: Exclude<RoomKind, "person">;
    icon_url: string | null;
};

/** What chat_search_people returns. */
export type PeopleSearchAnswer = {
    people: PersonRow[];
};

/** What chat_find_dm returns: the conversation those people already share, or null. */
export type FindDmAnswer = {
    channel_id: string | null;
};

/**
 * What chat itself holds of a person beside their name and campus.
 * Their email, mobile phone and the church's template are Rock's, read as their card opens.
 */
export type PersonDetails = {
    /** The church's chat badges they hold, by key, in no particular order. */
    badge_keys: string[];
};

/** One person of a room's roster, as chat_list_members answers it. */
export type RosterMember = {
    person_alias_guid: string;
    nick_name: string | null;
    last_name: string | null;
    avatar_url: string | null;

    /** Whether they lead this room. */
    is_leader: boolean;

    /** Their badges, whatever their profile details setting. */
    details: PersonDetails | null;

    /** Whether the reader may message them from here. */
    can_message: boolean;

    /** Their online status for the reader, sent for every person where status is on. */
    status?: PersonStatus;
};

/** What chat_list_members returns: one page, leaders first, then by name. */
export type RosterPage = {
    members: RosterMember[];
};

/**
 * One of the church's chat badges, as the bootstrap lists them: a label a person carries across
 * the whole church, drawn on their profile card in the church's order.
 */
export type ChatBadge = {
    badge_key: string;
    name: string;

    /** A Font Awesome class Rock pages load, or null for none. */
    icon_css: string | null;

    /** The badge's own colors, or null where the church set none. */
    bg_color: string | null;
    fg_color: string | null;
    sort_order: number;
};

/** One person chat_search_mentionable answers, with their campus by the guid the init box names it under, or null for none. */
export type MentionPerson = ChatPerson & { campus_id?: string | null };

/** What chat_search_mentionable returns. */
export type MentionSearchAnswer = {
    people: MentionPerson[];
};

/**
 * One row of the mentions inbox, as chat_list_mentions returns it: the message in the shape a
 * page of history carries, its conversation, and for a reply the root it answers.
 */
export type MentionRow = {
    channel_id: string;
    parent_id: number | null;
    message: TimelineMessage;
};

/**
 * One row of the Pinned panel, as chat_list_pins returns it: the message in the shape a page of
 * history carries, and who pinned it, a person whose names are null where the reader may not see
 * them named (not listed, on the Ban List, inactive, or blocked by the reader).
 */
export type PinRow = TimelineMessage & {
    pinned_by: ChatPerson;
};

/** What chat_list_pins returns: the room's live pins, newest pin first, and the room's revision they were read at. */
export type PinListPage = {
    pins: PinRow[];
    rev: number;
};

/**
 * A message pinned or unpinned, on the room's topic, ordered by the room's revision. It names no
 * one: the marker draws no name, and the Pinned panel reads its list again for who pinned it.
 */
export type MessagePinnedEvent = {
    id: number;
    channel_id: string;
    pinned_at: string | null;
    rev?: number;
};

/** What chat_list_mentions returns, newest first. */
export type MentionListPage = {
    mentions: MentionRow[];
    has_more: boolean;
};

/**
 * One room a page of chat_search_messages names, once: its kind and title by the sidebar's own
 * naming rule, read with the reader's blocks, for a room the reader may have no sidebar row of.
 */
export type SearchRoom = {
    channel_id: string;
    room_kind: RoomKind;
    channel_type: string;
    is_public: boolean;
    title: string;
    people: ChatPerson[];
    icon_url: string | null;
};

/**
 * One result of chat_search_messages: the message as a page of history carries it, its
 * conversation, for a reply the root it answers, and the words to mark. The answer carries more
 * (a score, and from a later ranker perhaps a passage) that the screen never reads, so no ranker
 * is promised to the screen.
 */
export type SearchResult = {
    channel_id: string;
    parent_id: number | null;
    message: TimelineMessage;
    highlights: string[];
};

/** What chat_search_messages returns: a page of results, the rooms they are in, and the cursor that continues them. */
export type SearchPage = {
    results: SearchResult[];
    rooms: SearchRoom[];
    has_more: boolean;
    cursor: string | null;
};

/**
 * One file of chat_list_files: a photo or file as its message carries it, with the message it
 * was sent with, the thread it is in, who sent it and when. GIFs are never listed.
 */
export type FileRow = FileItem & {
    message_id: number;

    /** The thread's root where it was sent as a reply; null in the conversation itself. */
    parent_id: number | null;

    /** The sender under their primary alias; null for a sender no longer known. */
    sender: ChatPerson | null;
    sent_at: string;
};

/** What chat_list_files returns: a page of a conversation's files, newest first, and the message id the next page starts below, or null at the end. */
export type FileListPage = {
    files: FileRow[];
    cursor: number | null;
};

/**
 * One of the newest mentions of the reader, by name or with @all, still unread where it lives, as
 * the bootstrap's me.unread_mentions lists them, newest first.
 */
export type UnreadMention = {
    channel_id: string;
    parent_id: number | null;
    message_id: number;
    created_at: string;

    /** Whether the message is shown in the conversation, rather than only in its thread. */
    in_channel: boolean;
};

/** The person was named in a message, on their personal topic: by name, or with @all. */
export type ChannelMentionEvent = {
    channel_id: string;
    message_id: number;
    parent_id: number | null;
    in_channel: boolean;
    all: boolean;
};

/**
 * Someone typing, on the conversation's topic or, where a block keeps it from some members, on each
 * other member's personal topic. It carries no name and no text.
 */
export type TypingEvent = {
    channel_id: string;

    /** The thread's root when the reply is typed in a thread; null in the conversation itself. */
    parent_id: number | null;
    person_alias_guid: string;
    id: string;

    /**
     * The newest message the typist's client held in that place, so a viewer can order the signal
     * against their messages; null for none, and left out by a platform older than the ordering.
     */
    after?: number | null;

    /** The interval the platform holds this typist's signals to, by their token; left out by a platform that does not say it. */
    interval_ms?: number;

    /** The typist cleared their box: they stopped, and are not typing on. Left out of a signal that they are typing. */
    stopped?: boolean;

    /** The typist's online status, only where the platform proved every reader may be told it; never on her own row. */
    status?: PersonStatus;
};

/**
 * Someone typing in a place as a newest page answers them, from the platform's own record of the
 * signals it passed: the newest message the signal followed, how long ago it passed, and the pace
 * its typist was held to.
 */
export type TypingSnapshot = {
    person_alias_guid: string;
    after: number | null;
    age_ms: number;
    interval_ms?: number;
};

/** A new message on a channel topic. */
export type MessageCreatedEvent = {
    helped?: boolean;
    sender_is_bot?: boolean;
    id: number;
    channel_id: string;
    parent_id: number | null;
    shown_in_channel: boolean;
    person_alias_guid: string | null;
    message_type: string;

    /** What a system line says happened, as Rock gave it; null on any other message, and on a line Rock gave none. */
    system_kind?: SystemKind | null;
    body: string | null;
    pieces?: DisplayPiece[] | null;
    blocks?: MessageBlock[] | null;
    attachments?: AttachmentItem[] | null;
    quoted_message_id?: number | null;
    quoted?: QuotedMessage | null;

    /** The actions the server lists on it, the same for every viewer. */
    actions?: MessageAction[] | null;

    /** Whether the sender leads this channel now; false in a direct message and on a system line. */
    sender_is_leader?: boolean;

    /**
     * The sender's badge keys, empty for someone whose badges do not show; left out by a platform
     * from before messages carried them. Read as it arrives, by what draws badges beside names.
     */
    sender_badge_keys?: string[] | null;

    /** The sender under their primary alias, as a page names them; none on a system line. */
    sender_nick_name?: string | null;
    sender_last_name?: string | null;
    sender_avatar_url?: string | null;
    sender_listed?: boolean;
    /** A historical author can have a card without being a live member. */
    sender_is_inactive?: boolean;
    created_at: string;

    /** The key the message was sent under; null for a message sent without one. */
    client_key?: string | null;
};

/** An edit on a channel topic. */
export type MessageEditedEvent = {
    id: number;
    channel_id: string;
    body: string | null;
    pieces?: DisplayPiece[] | null;
    edited_at: string | null;
};

/**
 * The text the platform read from the page a message's first link opens: the address it fetched,
 * that address's host, and the page's own name, title and description, each already cut to length.
 * The host and the name are the page's to claim, so a card names the host its address opens. The
 * page's picture, when it had one worth drawing, is the copy the platform stored.
 */
export type LinkPreview = {
    url: string;
    host?: string | null;
    site?: string | null;
    title: string;
    description?: string | null;
    image?: LinkPreviewImage | null;
};

/**
 * A link card's picture as the platform stored it: its path in the platform's public folder of
 * link pictures, under the church and a random name, and its size in pixels, read from the file.
 */
export type LinkPreviewImage = {
    path: string;
    width: number;
    height: number;
};

/** A message's metadata: its link's preview, or that its sender removed it, which no later fetch undoes. */
export type MessageMetadata = {
    v: number;
    preview?: LinkPreview | null;
    removed?: boolean;
};

/**
 * A message's metadata changed, on a channel topic: its link's preview arrived, an edit that
 * changed the link cleared it, or its sender removed it. It states the metadata in full, null
 * when cleared.
 */
export type MessagePreviewEvent = {
    id: number;
    channel_id: string;
    metadata: MessageMetadata | null;
};

/** A soft delete on a channel topic. It carries no body. */
export type MessageDeletedEvent = {
    id: number;
    channel_id: string;
    deleted_at: string;
};

/**
 * A message hidden, removed or shown again, on a channel topic. It carries the body and the files
 * only when the message is shown again, so a hidden body never travels; a message of files alone
 * comes back with its body null.
 */
export type MessageVisibilityEvent = {
    helped?: boolean;
    id: number;
    channel_id: string;
    state: string;
    notice: string | null;
    body?: string | null;
    pieces?: DisplayPiece[] | null;
    blocks?: MessageBlock[] | null;
    attachments?: AttachmentItem[] | null;
};

/**
 * A thread's root changed its counts, on the channel topic: once per reply sent and per reply
 * deleted. repliers is null once no live reply is left.
 */
export type ThreadUpdatedEvent = {
    helped_reply?: { id: number, helped: boolean };
    helped_by?: HelpedBy | null;
    channel_id: string;
    root_id: number;
    reply_count: number;
    last_reply_at: string | null;
    participant_count: number;
    repliers: Replier[] | null;
};

/** The person's own "something new here" signal, on their personal topic. */
export type ChannelUnreadEvent = {
    channel_id: string;
    message_id: number;
};

/**
 * A room past 100 members rang its bell: at once for the first message of a spell, then at most
 * once a window with every writer since. Ids only, each one any reader of the room may see.
 */
export type RoomRangEvent = {
    channel_id: string;

    /** The room's newest message the ring covers. */
    newest_message_id: number;

    /** Each writer the ring covers, by primary alias, with their newest message and whether Rock posted it. */
    writers: Array<{ alias: string, message_id: number, by_rock: boolean }>;

    /** More wrote than the ring lists. */
    more: boolean;

    /**
     * The messages the ring covers that name everyone with @all: the thread each is a reply in, its
     * author by primary alias, and whether Rock posted it in the author's name.
     */
    all_ids: Array<{ message_id: number, parent_id: number | null, alias: string, by_rock: boolean }>;
};

/**
 * A direct message's last timeline message changed, on the personal topic of every member, the
 * sender's included: a send, an edit of the newest, or a delete or hide walking back to the one
 * before. Everything but the room is null once no message is left.
 */
export type DmPreviewEvent = {
    channel_id: string;
    message_id: number | null;

    /** The message as the sidebar draws it, as text. */
    preview: string | null;
    sent_at: string | null;

    /** The sender, under their current name and photo. */
    sender: ChatPerson | null;

    /** Whether the message is this reader's, true only on the sender's own topic. */
    is_own: boolean;

    /** Whether Rock posted it; a post in the reader's own name still makes the row unread. */
    posted_by_rock: boolean;

    /** The whole line this reader's row draws, by the rule the sidebar reads. */
    preview_line: string;

    /** The sender's online status, only for a message the send just wrote; never on the sender's own row. */
    status?: PersonStatus;
};

/**
 * A read saved on another of the person's devices that moved their place, on their personal
 * topic: the save's own answer, with the channel it was for.
 */
export type ChannelReadEvent = MarkReadResult & {
    channel_id: string;
};

/** What the platform's token exchange answers. */
export type TokenExchangeResponse = {
    access_token?: string;
    expires_in?: number;

    /** The settings beside the token; any key may be missing, and the client has a default. */
    settings?: unknown;

    /**
     * The people the body asked about: one decision time, in microseconds, for every one of them,
     * and each person's status by primary alias, a person with nothing to draw left out. Left out
     * whole when the read did not answer in time, which is no failure.
     */
    presence?: { as_of: number, told: Record<string, Omit<PersonStatus, "as_of">> };
    error?: { code?: string, message?: string };
};

/** Any event a channel topic carries, by its event name. */
export type ChannelTopicEvent =
    | { event: "message.created", payload: MessageCreatedEvent }
    | { event: "message.edited", payload: MessageEditedEvent }
    | { event: "message.deleted", payload: MessageDeletedEvent }
    | { event: "message.visibility", payload: MessageVisibilityEvent }
    | { event: "message.preview", payload: MessagePreviewEvent }
    | { event: "thread.updated", payload: ThreadUpdatedEvent }
    | { event: "reaction.added" | "reaction.removed", payload: ReactionEvent };

/** A person's own message that has not been confirmed yet, or whose send failed. */
export type PendingMessage = {
    localId: string;
    channelId: string;
    body: string;
    status: "sending" | "failed";
    errorCode: string | null;

    /**
     * When the try now sending began, in milliseconds, stamped where the sender sets the row to
     * sending so every view of it times the quiet second from the same moment.
     */
    startedAt?: number;

    /** The root a reply answers, so the thread draws the row and the conversation does not. */
    parentId?: number | null;

    /** Whether a reply is also sent to the conversation. */
    isShownInChannel?: boolean;

    /** The message it quotes, sent on every try under the row's key. */
    quotedMessageId?: number;

    /** The message quoted as the box held it, which goes back there with the words if the send does. Kept for the page alone. */
    quotedMessage?: TimelineMessage;

    /**
     * The box's live quote or a frozen cross-room preview, kept on confirmation until the
     * platform supplies its copy.
     */
    quoted?: QuotedMessage;

    /**
     * How the quote crosses from another room, sent on every try with the quote so the platform
     * lets it name a message outside this one; absent for a quote in the same room.
     */
    quoteKind?: QuoteKind;

    /** The room a crossing's original is in, kept so that a quote given back to the box can be read again. */
    quoteChannelId?: string;

    /**
     * The mention pieces of the chips picked into this send, with the names and photos the
     * platform writes, so the row draws each chip's look before the platform admits it.
     */
    mentions?: DisplayPiece[];

    /**
     * The files it carries, uploaded before it was sent, sent on every try; a try that finds an
     * upload gone sends the files uploaded again in their place.
     */
    attachments?: AttachmentItem[];

    /**
     * The refusal that ended this send for good, set only on such a failure: the row shows its
     * sentence and offers Delete alone, since the same text under the same key can only be
     * refused again.
     */
    refusal?: ChatError;

    /**
     * Where a send refused for good stays, set with its refusal: the time of the newest message
     * held where it is drawn as it failed, in epoch milliseconds, or 0 where none was. The row
     * keeps its place after those messages, so a send after it and every later message draw
     * below it. It is the server's time the page held, not the browser's clock, whose drift from
     * the server's would draw a later message above it.
     */
    anchorAt?: number;

    /**
     * Why the last try failed, in words the person can read, where anything was said: a refusal's
     * sentence, being offline when nothing could be reached, or the server's own sentence.
     */
    reason?: FailureWords;

    /**
     * Set on a direct message's first message, whose conversation the platform may not hold yet,
     * so a refusal as not a member is not taken as final.
     */
    isFirstMessage?: boolean;

    /**
     * The people New message sent it to, in the conversation it found for them, or that a row still
     * unsent ahead of it there was for. Every try names
     * them, so the platform refuses it once that conversation holds others.
     */
    people?: PersonRow[];

    /** Set until its first try begins: it only waited so far, so it cannot have been posted. */
    isUntried?: boolean;

    /** Set on one that failed in the person's other tab and is shown here too: nobody sent it on this page. */
    isFromOtherTab?: boolean;

    /** Set once it is tried again after a failure: until it goes, the list still says it was not sent. */
    isRetry?: boolean;

    /** Written in a room the page knew the person was not in: sending it may join them. Any other never does. */
    isGuest?: boolean;

    /** Set on a message the person's own AI prepared, whose words are never kept on the device. */
    isPrepared?: boolean;

    /**
     * The stored message's id once a copy of it reached the page, set as the row goes, so the
     * feed knows the send went rather than was discarded.
     */
    confirmedId?: number;
};

/** Where a person's sign-out of every desktop app stands: not asked, being asked, or refused and neither asked again nor let go. */
export type AppSignOut = "none" | "busy" | "failed";

/**
 * How bad a failure is, which decides where it is shown. A quota refusal is Realtime turning the
 * whole connection away because the project is over one of its limits.
 */
export type ChatErrorSeverity = "session" | "permission" | "failed" | "degraded" | "quota" | "unknown";

/** A failure after classification: a stable code, how bad it is, and the server's sentence. */
export type ChatError = {
    code: string;
    severity: ChatErrorSeverity;
    text?: string | null;

    /** The kind of room a lost read was from, so the sentence calls a conversation a conversation. */
    roomKind?: RoomKind | null;

    /** The room a lost read was from, whose coming back takes the failure back. */
    channelId?: string;
};

/**
 * A failure in words for the two places it is told: alone, where the sentence asks the person to
 * try again in its own words where that can help, and beside a Try again, where the button asks
 * and the sentence only says what happened, so the two never say it twice.
 */
export type FailureWords = {
    /** The sentence where nothing beside it offers to try again. */
    alone: string;

    /** The sentence beside a Try again. */
    besideRetry: string;

    /** Whether asking the same again can pass, which is when a Try again is offered at all. */
    canRetry: boolean;

    /**
     * The failure the words tell, where it may be the connection, so wherever they are drawn or
     * said can ask whether the whole chat's connection state explains it instead.
     */
    connectionError?: ChatError;
};

// #region Sizes the shared parts take

/** A control's two heights: small in a list row or a strip, the middle size everywhere else. */
export type ControlSize = "sm" | "md";

/** A text field's two heights: the middle size, or the large one for a dialog's main control. */
export type FieldSize = "md" | "lg";

/** The sizes an icon is drawn at. */
export type IconSize = "md" | "sm" | "xs";

/** The element a list's row is drawn as: li inside a list. */
export type RowElement = "div" | "li";

// #endregion Sizes the shared parts take

// #region The message box

/** A column of messages, with its own message box and composer: the conversation's feed or the thread drawer. */
export type ColumnKind = "conversation" | "thread";

// #endregion The message box

// #region The profile card

/**
 * Where a profile card stands: at the name, face or chip that was pressed, or beside the
 * right-hand panel a member's row was pressed in, where below it would cover the list.
 */
export type CardPlace = "panel" | "opener";

// #endregion The profile card
