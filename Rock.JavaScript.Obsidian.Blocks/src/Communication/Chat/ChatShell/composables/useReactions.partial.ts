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
// Reacting to a message: the toggle, the live events of everyone reacting, the emoji catalog the
// picker draws, the emoji the person used recently, and who reacted: the newest three each chip
// carries, which the card draws as they are, and the full list behind See all.
//
// A toggle is drawn at once and then replaced by the platform's answer, which is the message's
// whole list as the server counts it. One call per emoji of a message is out at a time, so a
// double tap's add and remove never cross on the way to the server. The reader's own reaction reaches them twice, in that answer
// and as the event every viewer hears, so an event under the reader's alias moves the chip only
// when it would change their mark; whichever arrives first, the reaction counts once. Every change
// to the conversation's copy is recorded with the timelines, so a page read before it does not
// take it back, and the open thread's copies change once its own page is in, never waiting for
// the conversation's. Once the reactions are
// stopped nothing new is called and no answer still on its way reaches the screen.
/* eslint-disable @typescript-eslint/naming-convention */
import { reactive } from "vue";
import { inRoomKind, messageForError } from "../errors.partial";
import { CallResult } from "../platformCall.partial";
import { CatalogEmoji, ChatError, EmojiGlyph, Reaction, ReactionAnswer, ReactionEvent, ReactionFavorite, Reactor, ReactorsAnswer, ReactorsCursor, ReactorsPage, RoomKind, TimelineMessage } from "../types.partial";
import type { AvatarPerson } from "../ui/avatar.partial.obs";
import { personFace, personName } from "../ui/face.partial";
import type { NoticeTone } from "../ui/notices.partial";
import { Timelines } from "./useHistory.partial";
import { maskHeld, MessageMask } from "../heldMessage.partial";
import { Threads } from "./useThreads.partial";
import type { MessageMotion } from "../messageMotion.partial";

export type { CatalogEmoji, EmojiGlyph, Reaction, ReactionFavorite, Reactor, ReactorsCursor, ReactorsPage } from "../types.partial";

/** A toast the reactions ask the shell to show; one telling a reaction that did not land is a failure. */
export type ReactionNotice = {
    code: string;
    text: string;
    icon: string;
    tone?: NoticeTone;

    /** The failure, when it may be the connection, so the toast is held while the connection state explains it. */
    error?: ChatError;
};

/** A reaction an event says was added: its emoji, the chip's count after it, and whether it was the reader's. */
type LandedReaction = {
    code: string;
    count: number;
    isReaders: boolean;
};

/** What the reactions reach outside themselves. */
export type ReactionsDependencies = {
    /** The shell's one call path. */
    call: (name: string, args: Record<string, unknown>) => Promise<CallResult>;

    /** The conversations' messages, whose reactions change in place and are recorded as they do. */
    timelines: Pick<Timelines, "state" | "copies" | "recordReactions">;

    /**
     * The open thread. A reply shown only in its thread is on no timeline, and the drawer's root
     * is a copy of its own, so both change too.
     */
    threads?: Pick<Threads, "state" | "whenLoaded">;

    /** The session's alias: an event under it is the reader's own. */
    personAliasGuid: string;

    /** Shows a toast. */
    notify: (notice: ReactionNotice) => void;

    /**
     * What kind of room a channel is, where the shell knows, so a refusal is worded for a person,
     * a group or a channel as a send's is. Without it the server's words stand.
     */
    roomKind?: (channelId: string) => RoomKind | null | undefined;

    /** The bootstrap's favorites, in order. */
    favorites: ReactionFavorite[];

    /** The church, which with the alias keys the recents on the device. */
    churchKey: string;

    /** Where the recents are kept; absent or null where there is none. Either call may throw. */
    storage?: Pick<Storage, "getItem" | "setItem"> | null;

    /** People who reacted as the reader may see them, applied to every list of reactors as it lands. Required, so a holder wired without the people blocked does not compile. */
    maskFaces: <T extends Reactor>(people: T[]) => T[];

    /** What the reader may see of a message, applied to every copy a reaction changes. Required, so a holder wired without the people blocked does not compile. */
    mask: MessageMask;

    /** Told of a reaction landing on a message held, the reader's pressed here or echoed from another device, or someone else's heard live, for its chip's motion. Required, so a store wired without the record does not compile rather than losing every motion. */
    motion: Pick<MessageMotion, "reacted">;
};

/** What the reactions hold. */
export type ReactionsState = {
    /** The church's offered emoji in picker order, once fetched; null until then. */
    catalog: CatalogEmoji[] | null;

    /** The codes the person used recently, newest first. */
    recents: string[];
};

/** The reactions a shell holds. */
export type Reactions = {
    state: ReactionsState;

    /** The bootstrap's favorites, in order, for the bar, the sheet and the picker's section. */
    favorites: ReactionFavorite[];

    /** Adds the reader's reaction with an emoji, or removes it when it is already theirs. */
    toggle: (channelId: string, messageId: number, emoji: EmojiGlyph) => Promise<void>;

    /**
     * The toggle for a press that knows only the code, as the bar, the sheet and the picker do;
     * the glyph comes from the message's own chip, the catalog, or the favorites.
     */
    toggleCode: (channelId: string, messageId: number, code: string) => Promise<void>;

    /**
     * Applies a reaction event a channel topic carried to the conversation's copy of its message,
     * once the conversation's timeline lets it through.
     */
    applyEvent: (channelId: string, event: "reaction.added" | "reaction.removed", payload: unknown, isLive: boolean) => void;

    /**
     * Applies a reaction event a channel topic carried to the open thread's copies of its message
     * as it arrives: the thread has a page of its own, so they never wait for the conversation's.
     */
    applyThreadEvent: (channelId: string, event: "reaction.added" | "reaction.removed", payload: unknown) => void;

    /** The catalog, fetched once for the page; null when the fetch failed, to be asked again. */
    loadCatalog: () => Promise<CatalogEmoji[] | null>;

    /** Records an emoji the person reacted with or inserted. */
    recordRecent: (code: string) => void;

    /**
     * A page of everyone who reacted to a message, newest first: with one emoji, or with every
     * emoji when none is named, after the row given. A refused page answers its failure; null
     * when the chat has stopped or the answer holds no page.
     */
    listReactors: (messageId: number, code: string | null, after: ReactorsCursor | null) => Promise<ReactorsAnswer>;

    /** Ends the reactions for good. */
    stop: () => void;
};

/**
 * What a message row reads of the reactions: the favorites its bar and sheet draw, the full list
 * behind a chip's See all, and what the open picker is placed beside when it is open on the row's
 * own message, so the bar holding it stays. Asked by message, so the picker opening reaches the
 * rows of its message and no other.
 */
export type ReactionHost = {
    favorites: ReactionFavorite[];
    listReactors: Reactions["listReactors"];
    pickerAnchorOf: (messageId: number) => HTMLElement | null;
};

/** The reader as a chip's card draws them: "You", with their own face. */
export type ReactionReader = {
    /** The session's alias, which also tells the reader's own row from the others'. */
    personAliasGuid: string;
    name: string;
    photoUrl: string | null;
};

/** One person a chip's card draws. */
export type CardPerson = {
    key: string;
    label: string;
    face: AvatarPerson;
};

/** Who a chip's card draws: up to three people, how many more reacted, and whether See all is offered. */
export type WhoReacted = {
    people: CardPerson[];
    rest: number;
    isMoreShown: boolean;
};

/** One emoji's presses on a message while a call for them is out. */
type Press = {
    /** Whether the person last asked for their reaction to be there. */
    wanted: boolean;

    /** Whether the server last said that it is, in an answer or in an event after the call's own. */
    confirmed: boolean;

    /** What the call out asks for. */
    asked: boolean;

    /** Whether the event of what the call asked for was heard, so the server has done it whatever its answer says. */
    isHeard: boolean;
};

/** One message's presses still out, and what has happened to it since the first was made. */
type Outstanding = {
    count: number;
    isCrossed: boolean;
    isMoved: boolean;
};

/** How much of a message an answer to a press lays: the whole list, the pressed chip, or only the reader's mark on it. */
type AnswerScope = "whole" | "chip" | "mark";

/** How many recently used emoji the picker shows. */
const recentLimit = 8;

/** How many people a chip's card names, the same three every chip carries. */
const cardLimit = 3;

/** How many people a page of the full list holds. */
const reactorsPageSize = 50;

/** The most emoji a ":" query suggests; typing on narrows them. */
const suggestedAtMost = 12;

/**
 * The emoji a ":" query suggests: those whose code it begins, as a code is typed, else those with
 * a word it begins in their name or keywords, each in the catalog's order.
 *
 * @param catalog The church's offered emoji; null while they are on their way.
 * @param query What was typed after the colon.
 *
 * @returns The emoji to list, none where nothing matches.
 */
export function emojiMatching<T extends EmojiGlyph & Partial<Pick<CatalogEmoji, "keywords">>>(catalog: readonly T[] | null, query: string): T[] {
    const typed = query.toLowerCase();
    const all = catalog ?? [];
    const byCode = all.filter(item => item.code.toLowerCase().startsWith(typed));
    const found = byCode.length > 0 ? byCode : all.filter(item => [...item.code.split("_"), ...item.label.split(" "), ...(item.keywords ?? [])]
        .some(word => word.toLowerCase().startsWith(typed)));
    return found.slice(0, suggestedAtMost);
}

/**
 * Who a chip's card draws, from what the chip carries and nothing else, so the card is whole the
 * moment it shows: "You" first whenever the chip is the reader's, whether or not they are among
 * its newest three, then the others it carries. A person the chat no longer lists is counted
 * among the rest, never drawn blank. See all is offered while more reacted than are drawn, unless
 * every one of them is a nameless person the chip already carries, whom the list would draw blank.
 *
 * @param reaction The chip.
 * @param reader The reader.
 *
 * @returns The card's people.
 */
export function whoReacted(reaction: Reaction, reader: ReactionReader): WhoReacted {
    const carried = reaction.reactors ?? [];

    // The reader may have reacted under an alias other than the session's, and while a merge
    // settles one person can be carried under two aliases, so each person is named once.
    const named = new Set<string>();
    const others = carried
        .filter(reactor => reactor.person_alias_guid !== reader.personAliasGuid && reactor.reactor_person_alias_guid !== reader.personAliasGuid)
        .filter(reactor => personName(reactor) !== "")
        .filter(reactor => {
            const isFirst = !named.has(reactor.person_alias_guid);
            named.add(reactor.person_alias_guid);
            return isFirst;
        })
        .map((reactor): CardPerson => ({ key: reactor.person_alias_guid, label: personName(reactor), face: personFace(reactor) }));

    const you: CardPerson = { key: reader.personAliasGuid, label: "You", face: { name: reader.name, photoUrl: reader.photoUrl } };
    const people = reaction.mine ? [you, ...others.slice(0, cardLimit - 1)] : others.slice(0, cardLimit);
    const rest = Math.max(reaction.count - people.length, 0);

    return { people, rest, isMoreShown: rest > 0 && (people.length > 0 || reaction.count > carried.length) };
}

/**
 * A chip's card in one sentence, which a screen reader hears as the chip's description.
 *
 * @param reaction The chip.
 * @param reader The reader.
 *
 * @returns The sentence.
 */
export function whoReactedLine(reaction: Reaction, reader: ReactionReader): string {
    const { people, rest } = whoReacted(reaction, reader);
    if (people.length === 0) {
        return `${reaction.count} ${reaction.count === 1 ? "person" : "people"} reacted with ${reaction.label}`;
    }

    const parts = people.map(person => person.label);
    if (rest > 0) {
        parts.push(`${rest} ${rest === 1 ? "other" : "others"}`);
    }
    const who = parts.length === 1 ? parts[0] : `${parts.slice(0, -1).join(", ")} and ${parts[parts.length - 1]}`;

    return `${who} reacted with ${reaction.label}`;
}

/**
 * Reads the recents a store holds, trusting only a list of codes.
 *
 * @param storage The store.
 * @param key The recents' key.
 *
 * @returns The codes, newest first; none when the store is absent, blocked or holds anything else.
 */
function readRecents(storage: Pick<Storage, "getItem"> | null | undefined, key: string): string[] {
    try {
        const parsed: unknown = JSON.parse(storage?.getItem(key) ?? "[]");
        if (Array.isArray(parsed) && parsed.every(code => typeof code === "string")) {
            return parsed.slice(0, recentLimit);
        }
    }
    catch {
        // A blocked store or a value that is not JSON costs only the section, never the page.
    }

    return [];
}

/**
 * Moves the reader's own reaction with an emoji on one copy of a message: the mark and the count
 * together, a new chip where there was none, and a chip at zero taken away.
 *
 * @param message The copy.
 * @param emoji The emoji.
 * @param isMine Whether the reader's reaction should now be there.
 * @param place Where a new chip goes among the rest.
 */
function setOwnReaction(message: TimelineMessage, emoji: EmojiGlyph, isMine: boolean, place: (reactions: Reaction[], code: string) => number): void {
    const reactions = message.reactions ?? [];
    const index = reactions.findIndex(reaction => reaction.code === emoji.code);
    const chip = index >= 0 ? reactions[index] : null;

    if ((chip?.mine ?? false) === isMine) {
        return;
    }

    if (isMine) {
        if (chip) {
            chip.count++;
            chip.mine = true;
        }
        else {
            addChip(message, emoji, true, place);
        }

        return;
    }

    // Only a chip marked the reader's reaches here, so it exists.
    chip!.mine = false;
    chip!.count--;
    if (chip!.count <= 0) {
        reactions.splice(index, 1);
    }
}

/**
 * Lays one emoji's chip as an answer counts it over a copy of a message, leaving its other chips:
 * the chip replaced, put in place, or taken away when the answer has none of that emoji.
 *
 * @param message The copy.
 * @param code The emoji.
 * @param chip The answer's chip of it, if any.
 * @param place Where a new chip goes among the rest.
 */
function layChip(message: TimelineMessage, code: string, chip: Reaction | undefined, place: (reactions: Reaction[], code: string) => number): void {
    const reactions = message.reactions ?? [];
    const index = reactions.findIndex(reaction => reaction.code === code);

    if (!chip) {
        if (index >= 0) {
            reactions.splice(index, 1);
        }
        return;
    }

    if (index >= 0) {
        reactions.splice(index, 1, { ...chip });
    }
    else if (!message.reactions) {
        message.reactions = [{ ...chip }];
    }
    else {
        reactions.splice(place(reactions, code), 0, { ...chip });
    }
}

/**
 * Lays only the reader's mark from an answer's chip over a copy of a message, keeping the copy's
 * count and faces, which an event newer than the answer has moved. A chip the copy no longer has
 * is laid whole, as the answer counts it.
 *
 * @param message The copy.
 * @param code The emoji.
 * @param chip The answer's chip of it, if any.
 * @param place Where a new chip goes among the rest.
 */
function layMark(message: TimelineMessage, code: string, chip: Reaction | undefined, place: (reactions: Reaction[], code: string) => number): void {
    const held = message.reactions?.find(reaction => reaction.code === code);
    if (held) {
        held.mine = chip?.mine ?? false;
    }
    else if (chip) {
        layChip(message, code, chip, place);
    }
}

/**
 * Draws a chip of one reaction on a copy of a message that has none of that emoji.
 *
 * @param message The copy.
 * @param emoji The emoji, its glyph as the server sent it.
 * @param isMine Whether the reaction is the reader's.
 * @param place Where the chip goes among the rest.
 */
function addChip(message: TimelineMessage, emoji: EmojiGlyph, isMine: boolean, place: (reactions: Reaction[], code: string) => number): void {
    const chip: Reaction = { code: emoji.code, count: 1, mine: isMine, emoji: emoji.emoji ?? null, image_url: emoji.image_url ?? null, label: emoji.label ?? emoji.code };

    if (!message.reactions) {
        message.reactions = [chip];
        return;
    }

    message.reactions.splice(place(message.reactions, emoji.code), 0, chip);
}

/**
 * Creates the reactions.
 *
 * @param dependencies What the reactions reach outside themselves.
 *
 * @returns The reactions.
 */
export function createReactions(dependencies: ReactionsDependencies): Reactions {
    const recentsKey = `rock-chat-recent-reactions:${dependencies.churchKey}:${dependencies.personAliasGuid}`;

    const state = reactive<ReactionsState>({
        catalog: null,
        recents: readRecents(dependencies.storage, recentsKey)
    }) as ReactionsState;

    const mask = dependencies.mask;

    let isStopped = false;

    // The one fetch of the catalog still out, which every open while it is out shares.
    let catalogLoad: Promise<CatalogEmoji[] | null> | null = null;

    // Each emoji's presses on a message while a call for them is out, by message and emoji: what
    // the person last asked for, and whether the reader's reaction is there as the server last
    // answered. A press made while a call is out is drawn and only noted; once the call is
    // answered the newest wish is sent if the server does not hold it yet, so the calls of one
    // emoji reach the server in the order they were made, and a press of another emoji goes at once.
    const presses = new Map<string, Press>();

    // The presses of each message still out, whether two were ever out at once, and whether an
    // event for the message landed while one was. An answer lists the message as the server
    // counted it then: crossing answers can come back in either order, so while presses cross an
    // answer speaks only for its own emoji; and an event may be newer than the answer, so after
    // one an answer speaks only for the reader's mark, the event's counts and faces kept.
    const outstanding = new Map<number, Outstanding>();

    /** The conversation's copies of a message: its live timeline's, and a window's far back that holds it. */
    function timelineCopies(channelId: string, messageId: number): TimelineMessage[] {
        return dependencies.timelines.copies(channelId, messageId);
    }

    /** The open thread's copies of a message: its root, or a reply it holds. */
    function threadCopies(channelId: string, messageId: number): TimelineMessage[] {
        const thread = dependencies.threads?.state.thread;
        if (!thread || thread.channelId !== channelId) {
            return [];
        }

        return [thread.root, thread.replies.find(message => message.id === messageId)]
            .filter((copy): copy is TimelineMessage => !!copy && copy.id === messageId);
    }

    /** Every copy of a message the client holds now, the conversation's first, each once. */
    function copiesOf(channelId: string, messageId: number): TimelineMessage[] {
        return [...new Set([...timelineCopies(channelId, messageId), ...threadCopies(channelId, messageId)])];
    }

    /**
     * Changes a copy of a message and masks it as the people blocked stand now: an answer or an
     * event may have been read before a block, and its faces land after it.
     */
    function write(copy: TimelineMessage, apply: (copy: TimelineMessage) => void): void {
        apply(copy);
        maskHeld([copy], mask);
    }

    /**
     * Changes the conversation's copy of a message at once, its reactions then recorded so a page
     * read before the change does not take it back.
     */
    function changeTimeline(channelId: string, messageId: number, apply: (copy: TimelineMessage) => void): void {
        const onTimeline = timelineCopies(channelId, messageId);
        onTimeline.forEach(copy => write(copy, apply));
        if (onTimeline.length > 0) {
            dependencies.timelines.recordReactions(messageId, onTimeline[0].reactions ?? []);
        }
    }

    /**
     * Changes the open thread's copies of a message once its page is in, leaving one the
     * conversation also holds to the conversation's change, so it is changed once. A change that
     * waited for the page is masked when it is made, by the set as it stands then.
     */
    function changeThread(channelId: string, messageId: number, apply: (copy: TimelineMessage) => void): void {
        dependencies.threads?.whenLoaded(channelId, () => {
            if (isStopped) {
                return;
            }
            const onTimeline = timelineCopies(channelId, messageId);
            threadCopies(channelId, messageId).filter(copy => !onTimeline.includes(copy)).forEach(copy => write(copy, apply));
        });
    }

    /** Changes every copy of a message: the conversation's at once and the open thread's once its page is in. */
    function change(channelId: string, messageId: number, apply: (copy: TimelineMessage) => void): void {
        changeTimeline(channelId, messageId, apply);
        changeThread(channelId, messageId, apply);
    }

    /**
     * What a reaction event does to a copy of its message, by who reacted; null for a payload
     * that names no message, emoji or count. A press of the message still out is told the event came.
     */
    function eventChange(event: "reaction.added" | "reaction.removed", payload: unknown): { messageId: number, landed: LandedReaction | null, apply: (copy: TimelineMessage) => void } | null {
        const reaction = payload as Partial<ReactionEvent> | null;
        if (typeof reaction?.message_id !== "number" || typeof reaction.code !== "string" || typeof reaction.count !== "number") {
            return null;
        }
        const count = reaction.count;

        const isAdded = event === "reaction.added";
        const emoji: EmojiGlyph = { code: reaction.code, emoji: reaction.emoji ?? null, image_url: reaction.image_url ?? null, label: reaction.label ?? reaction.code };
        const isReaders = reaction.person_alias_guid === dependencies.personAliasGuid;
        const reactors = Array.isArray(reaction.reactors) ? reaction.reactors : null;

        // An answer to a press still out may have been read before this event.
        const pending = outstanding.get(reaction.message_id);
        if (pending) {
            pending.isMoved = true;
        }
        if (isReaders) {
            hearOwn(presses.get(`${reaction.message_id}/${reaction.code}`), isAdded);
        }

        return {
            messageId: reaction.message_id,
            landed: isAdded ? { code: reaction.code, count, isReaders } : null,
            apply: copy => {
                setCount(copy, emoji, count, isReaders ? isAdded : null);

                // Who reacted is the server's whole answer too: the chip's newest three as read
                // after this change, the reader's own echo included, since their toggle drew only
                // the mark.
                const chip = copy.reactions?.find(existing => existing.code === emoji.code);
                if (chip && reactors) {
                    chip.reactors = reactors.map(reactor => ({ ...reactor }));
                }
            }
        };
    }

    /**
     * Tells a press of the reader's own reaction heard while its call is out. The call's own event
     * comes first; one before it is an earlier press's. Any after it is a change made on another
     * device, newer than the press. The conversation and the thread each tell of the one event.
     */
    function hearOwn(press: Press | undefined, isAdded: boolean): void {
        if (press?.isHeard && press.confirmed !== isAdded) {
            press.confirmed = press.wanted = isAdded;
        }
        else if (press && press.asked === isAdded) {
            press.isHeard = true;
            press.confirmed = isAdded;
        }
    }

    /**
     * Sets a chip's count to what the server read after the change, and the reader's mark when the
     * change was theirs. A reaction carries no revision, so its event can arrive twice or after one
     * was lost; a count set rather than moved is right either way, and a lost one heals at the
     * chip's next event.
     *
     * @param mine The reader's mark after their own change; null for someone else's, which leaves it.
     */
    function setCount(copy: TimelineMessage, emoji: EmojiGlyph, count: number, mine: boolean | null): void {
        const chip = copy.reactions?.find(existing => existing.code === emoji.code);
        if (count <= 0) {
            if (chip) {
                copy.reactions!.splice(copy.reactions!.indexOf(chip), 1);
            }
            return;
        }
        if (chip) {
            chip.count = count;
            chip.mine = mine ?? chip.mine;
            return;
        }
        addChip(copy, emoji, mine ?? false, placeOf);
        (copy.reactions!.find(existing => existing.code === emoji.code) as Reaction).count = count;
    }

    /**
     * Records a reaction heard landing on the copies its change writes, before it writes them: the
     * reader's own as below; someone else's pops a chip where there was none and rolls a count it
     * raises, as the reader's does, and moves nothing for an event heard twice.
     */
    function noteLanded(channelId: string, messageId: number, landed: LandedReaction, written: TimelineMessage[]): void {
        if (landed.isReaders) {
            noteOwnReaction(channelId, messageId, landed.code, written);
            return;
        }

        const copy = written[0];
        const chip = copy?.reactions?.find(reaction => reaction.code === landed.code);
        if (copy && (!chip || chip.count < landed.count)) {
            dependencies.motion.reacted(copy, landed.code, chip ? "roll" : "pop");
        }
    }

    /**
     * Records the reader's own reaction landing on the copies one change writes: a chip of theirs
     * where there was none pops in, joining others rolls the count. Once per reaction: nothing when
     * a copy already shows it as theirs, as the change that ran first has made it, or none is held.
     */
    function noteOwnReaction(channelId: string, messageId: number, code: string, written: TimelineMessage[]): void {
        const copy = written[0];
        const isShown = copiesOf(channelId, messageId).some(held => held.reactions?.some(reaction => reaction.code === code && reaction.mine));
        if (copy && !isShown) {
            dependencies.motion.reacted(copy, code, copy.reactions?.some(reaction => reaction.code === code) ? "roll" : "pop");
        }
    }

    /**
     * Where a new chip lands among a message's chips: by the catalog's picker order, as the
     * server orders a page, before any chip the catalog does not offer. An emoji outside the
     * catalog, or any emoji before the catalog is fetched, goes last; the next page orders it.
     */
    function placeOf(reactions: Reaction[], code: string): number {
        const catalog = state.catalog;
        const order = catalog ? catalog.findIndex(emoji => emoji.code === code) : -1;
        if (!catalog || order < 0) {
            return reactions.length;
        }

        const after = reactions.findIndex(reaction => {
            const theirs = catalog.findIndex(emoji => emoji.code === reaction.code);
            return theirs < 0 || theirs > order;
        });

        return after < 0 ? reactions.length : after;
    }

    /** The glyph of a code: the message's own chip first, then the catalog, then the favorites. */
    function glyphOf(channelId: string, messageId: number, code: string): EmojiGlyph {
        const known = copiesOf(channelId, messageId)[0]?.reactions?.find(reaction => reaction.code === code)
            ?? state.catalog?.find(emoji => emoji.code === code)
            ?? dependencies.favorites.find(favorite => favorite.code === code);

        // An unknown code still toggles; the answer brings the server's glyph for it.
        return known
            ? { code, emoji: known.emoji, image_url: known.image_url, label: known.label }
            : { code, emoji: null, image_url: null, label: code };
    }

    /**
     * Lays an answer over every copy, each copy its own chips so no two share one: the whole list,
     * only the pressed emoji's chip, or only the reader's mark on it, by the answer's scope.
     */
    function applyAnswer(channelId: string, messageId: number, code: string, reactions: Reaction[], scope: AnswerScope): void {
        const chip = reactions.find(reaction => reaction.code === code);
        const apply = scope === "whole"
            ? (copy: TimelineMessage): void => {
                copy.reactions = reactions.map(reaction => ({ ...reaction }));
            }
            : scope === "chip"
                ? (copy: TimelineMessage): void => layChip(copy, code, chip, placeOf)
                : (copy: TimelineMessage): void => layMark(copy, code, chip, placeOf);

        change(channelId, messageId, apply);

        // A message the conversation is still reloading is not held yet, but its next page may
        // have been read before this answer, so the answer is recorded all the same.
        if (scope === "whole" && timelineCopies(channelId, messageId).length === 0) {
            dependencies.timelines.recordReactions(messageId, reactions);
        }
    }

    /**
     * Adds or removes the reader's reaction with an emoji, drawn at once and replaced by the
     * answer. While a call for the emoji is out the press is only drawn and noted; the call out
     * sends it once it is answered.
     */
    async function toggle(channelId: string, messageId: number, emoji: EmojiGlyph): Promise<void> {
        if (isStopped) {
            return;
        }

        const isMine = copiesOf(channelId, messageId)[0]?.reactions?.find(reaction => reaction.code === emoji.code)?.mine ?? false;
        const key = `${messageId}/${emoji.code}`;

        // Drawn at once, the mark and the count together, before the platform answers.
        if (!isMine) {
            noteOwnReaction(channelId, messageId, emoji.code, copiesOf(channelId, messageId));
        }
        change(channelId, messageId, copy => setOwnReaction(copy, emoji, !isMine, placeOf));

        const out = presses.get(key);
        if (out) {
            out.wanted = !isMine;
            return;
        }

        const press: Press = { wanted: !isMine, confirmed: isMine, asked: !isMine, isHeard: false };
        presses.set(key, press);
        try {
            // each answer that leaves the newest wish unsaved sends it
            let isSending = true;
            while (isSending && press.wanted !== press.confirmed) {
                isSending = await sendNewest(channelId, messageId, emoji, press);
            }
        }
        finally {
            presses.delete(key);
        }
    }

    /**
     * Sends a press's newest wish and lays the answer when it is still what the person wants.
     * Once the call's own event was heard, the events have drawn all the answer could say, and a lost
     * answer is no failure. Answers false when nothing more should be sent: the call was refused, or
     * the reactions stopped.
     */
    async function sendNewest(channelId: string, messageId: number, emoji: EmojiGlyph, press: Press): Promise<boolean> {
        const isAdding = press.wanted;
        press.asked = isAdding;
        press.isHeard = false;
        const pending = outstanding.get(messageId) ?? { count: 0, isCrossed: false, isMoved: false };
        pending.isCrossed ||= pending.count > 0;
        pending.count++;
        outstanding.set(messageId, pending);

        const result = await dependencies.call(isAdding ? "chat_add_reaction" : "chat_remove_reaction", { p_message_id: messageId, p_reaction: emoji.code });
        if (isStopped) {
            return false;
        }

        const scope: AnswerScope = pending.isMoved ? "mark" : pending.isCrossed ? "chip" : "whole";
        pending.count -= 1;
        if (pending.count === 0) {
            outstanding.delete(messageId);
        }

        if (press.isHeard) {
            return true;
        }

        if (!result.ok) {
            dependencies.notify({ code: result.error.code, text: messageForError(inRoomKind(result.error, dependencies.roomKind?.(channelId))), icon: "alert", tone: "failure", error: result.error });

            // Only the press is taken back, to where the server last left the reader's reaction,
            // so a reaction someone else made meanwhile stays; a press noted meanwhile was never
            // sent, so it goes with it.
            press.wanted = press.confirmed;
            change(channelId, messageId, copy => setOwnReaction(copy, emoji, press.confirmed, placeOf));
            return false;
        }

        press.confirmed = isAdding;
        const answer = result.data as Partial<ReactionAnswer> | null;
        if (press.wanted === isAdding && Array.isArray(answer?.reactions)) {
            applyAnswer(channelId, messageId, emoji.code, answer.reactions, scope);
        }
        return true;
    }

    return {
        state,

        favorites: dependencies.favorites,

        toggle,

        toggleCode: (channelId: string, messageId: number, code: string): Promise<void> => toggle(channelId, messageId, glyphOf(channelId, messageId, code)),

        applyEvent: (channelId: string, event: "reaction.added" | "reaction.removed", payload: unknown, isLive: boolean): void => {
            const moved = isStopped ? null : eventChange(event, payload);
            if (moved) {
                const held = timelineCopies(channelId, moved.messageId);
                // one held while the first page was read is part of that page, and no chip of it is drawn yet
                if (moved.landed && held.length > 0 && isLive) {
                    noteLanded(channelId, moved.messageId, moved.landed, held);
                }
                changeTimeline(channelId, moved.messageId, moved.apply);
            }
        },

        applyThreadEvent: (channelId: string, event: "reaction.added" | "reaction.removed", payload: unknown): void => {
            const moved = isStopped ? null : eventChange(event, payload);
            if (moved) {
                // the copies this change writes, which the conversation's change leaves to it
                const onTimeline = timelineCopies(channelId, moved.messageId);
                if (moved.landed) {
                    noteLanded(channelId, moved.messageId, moved.landed, threadCopies(channelId, moved.messageId).filter(copy => !onTimeline.includes(copy)));
                }
                changeThread(channelId, moved.messageId, moved.apply);
            }
        },

        loadCatalog: (): Promise<CatalogEmoji[] | null> => {
            if (isStopped) {
                return Promise.resolve(null);
            }

            if (state.catalog) {
                return Promise.resolve(state.catalog);
            }

            if (catalogLoad) {
                return catalogLoad;
            }

            catalogLoad = (async (): Promise<CatalogEmoji[] | null> => {
                const result = await dependencies.call("chat_list_emojis", {});

                // A failed fetch is forgotten, so the next open asks again.
                catalogLoad = null;
                const emojis = result.ok ? (result.data as { emojis?: unknown } | null)?.emojis : null;
                if (isStopped || !Array.isArray(emojis)) {
                    return null;
                }

                state.catalog = emojis as CatalogEmoji[];
                return state.catalog;
            })();

            return catalogLoad;
        },

        recordRecent: (code: string): void => {
            if (isStopped || !code) {
                return;
            }

            state.recents = [code, ...state.recents.filter(recent => recent !== code)].slice(0, recentLimit);

            try {
                dependencies.storage?.setItem(recentsKey, JSON.stringify(state.recents));
            }
            catch {
                // A full or blocked store keeps the recents for this page only.
            }
        },

        listReactors: async (messageId: number, code: string | null, after: ReactorsCursor | null): Promise<ReactorsAnswer> => {
            if (isStopped) {
                return null;
            }

            const result = await dependencies.call("chat_list_reactors", {
                p_message_id: messageId,
                p_reaction: code,
                p_after_at: after?.reacted_at ?? null,
                p_after_alias: after?.reactor_person_alias_guid ?? null,
                p_limit: reactorsPageSize,
                p_after_code: after?.code ?? null
            });

            if (isStopped) {
                return null;
            }
            if (!result.ok) {
                return result.error;
            }

            const page = result.data as Partial<ReactorsPage> | null;
            if (!Array.isArray(page?.reactors)) {
                return null;
            }

            // a list read before a block lands after it with the faces it may show now
            return { reactors: dependencies.maskFaces(page.reactors), has_more: page.has_more === true };
        },

        stop: (): void => {
            // for good: what is on screen stays as it was, and nothing still out lands in it
            isStopped = true;
        }
    };
}
