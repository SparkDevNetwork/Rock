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
// Every room put on screen, the first above all. A room's history, its live join and its facts
// start at once, and the one chosen last wins however the answers land. On the first screen the
// sidebar starts beside them: history needs nothing from it, so the time to the first message is
// sign-in plus one history call. The channel that opens first is the one a link names, else the
// last one this browser opened for this person, else, only on a first visit, the sidebar's first
// row once it arrives.
//
// What the person sees meanwhile is one thing, owned here: the frame stands at mount, and its
// regions crossfade in together once the first screen is ready, rather than each popping in as
// its own answer lands.
import { InjectionKey, nextTick, reactive } from "vue";
import { classifyPlatformError, endLostReads } from "./errors.partial";
import type { ReadTracker } from "./composables/useMarkRead.partial";
import type { ChatShell, ShellState } from "./shell.partial";
import { SidebarRow } from "./types.partial";
import type { SidebarDensity, StatusChoice } from "./composables/usePrefs.partial";

/** The part of browser storage the shell uses. */
export type StorageLike = {
    getItem: (key: string) => string | null;
    setItem: (key: string, value: string) => void;
};

/** Every remembered room's keys start with this, so a sign-out can find them all. */
const rememberedRoomPrefix = "rock-chat:last-channel:";

/**
 * The other keys the chat keeps per person on the device, each ending in the church and the
 * person: the recent reactions, the mark of the last visit to the mentions inbox, and the push-off
 * choice. A shared computer forgets them by the remembered rooms' rule.
 */
const personKeyPrefixes = ["rock-chat-recent-reactions:", "rock-chat:mentions-visit:", "rock-chat:push-off:"];

/**
 * The storage key for the last channel a person opened in a church, so that one person on a
 * shared computer never opens on another person's channel.
 *
 * @param tenantId The church.
 * @param personAliasGuid The person.
 *
 * @returns The key.
 */
export function rememberedChannelKey(tenantId: string, personAliasGuid: string): string {
    return `${rememberedRoomPrefix}${tenantId.toLowerCase()}:${personAliasGuid.toLowerCase()}`;
}

/**
 * Keep only the current owner's rooms and other personal keys. As with drafts, seeing no
 * sign-in mark clears them all.
 *
 * @param storage The browser storage, or null when there is none.
 * @param channelKey This person's remembered channel key, whose keys are kept unless signed out.
 * @param isSignedOut Whether the sign-in mark was gone, so nobody's rooms are kept.
 */
export function forgetRememberedRooms(storage: StorageLike & { readonly length: number, key: (index: number) => string | null, removeItem: (key: string) => void } | null, channelKey: string, isSignedOut: boolean): void {
    try {
        // The church and the person this person's keys end in; some keys keep their case.
        const ownEnd = channelKey.slice(rememberedRoomPrefix.length);
        const keys: string[] = [];
        for (let index = 0; storage && index < storage.length; index++) {
            const key = storage.key(index);
            if (key?.startsWith(rememberedRoomPrefix)) {
                const isOwn = key === channelKey || key.startsWith(`${channelKey}:`);
                if (isSignedOut || !isOwn) {
                    keys.push(key);
                }
            }
            else if (key && personKeyPrefixes.some(prefix => key.startsWith(prefix))) {
                const isOwn = key.toLowerCase().endsWith(`:${ownEnd}`);
                if (isSignedOut || !isOwn) {
                    keys.push(key);
                }
            }
        }

        keys.forEach(key => storage?.removeItem(key));
    }
    catch {
        // Intentionally ignored: storage blocked by the browser holds nothing this can reach.
    }
}

/**
 * Reads the remembered channel. Storage that is blocked or missing only loses the memory.
 *
 * @param storage The browser storage, or null when there is none.
 * @param key The key.
 *
 * @returns The channel, or null.
 */
export function readRememberedChannel(storage: StorageLike | null, key: string): string | null {
    try {
        return storage?.getItem(key) || null;
    }
    catch {
        // Intentionally ignored: storage blocked by the browser only loses the memory.
        return null;
    }
}

/**
 * Remembers the channel. Storage that is blocked or missing only loses the memory.
 *
 * @param storage The browser storage, or null when there is none.
 * @param key The key.
 * @param channelId The channel.
 */
export function writeRememberedChannel(storage: StorageLike | null, key: string, channelId: string): void {
    try {
        storage?.setItem(key, channelId);
    }
    catch {
        // Intentionally ignored: storage blocked or full only loses the memory.
    }
}

/**
 * The look the first screen's skeleton takes: a channel's (mark, title and description, flat
 * rows) or a direct message's (face and name, bubbles). A group is told apart from a two-person
 * conversation, though its skeleton is the same, since only a pair's feed drops the names over
 * its bubbles.
 */
export type RoomLook = "channel" | "direct" | "group";

/**
 * The key beside the remembered channel that holds its look, so a reload draws the right
 * skeleton before anything is known. A key of its own keeps the channel's key reading as it
 * always has.
 *
 * @param channelKey The remembered channel's key.
 *
 * @returns The key.
 */
function rememberedKindKey(channelKey: string): string {
    return `${channelKey}:kind`;
}

/**
 * Reads the remembered room's look. A first visit, blocked storage or a value this reader does
 * not know draws a channel's.
 *
 * @param storage The browser storage, or null when there is none.
 * @param channelKey The remembered channel's key.
 *
 * @returns The look.
 */
export function readRememberedKind(storage: StorageLike | null, channelKey: string): RoomLook {
    try {
        const kind = storage?.getItem(rememberedKindKey(channelKey));
        return kind === "direct" || kind === "group" ? kind : "channel";
    }
    catch {
        // Intentionally ignored: storage blocked by the browser only loses the memory.
        return "channel";
    }
}

/**
 * Remembers the room's look. Storage that is blocked or missing only loses the memory.
 *
 * @param storage The browser storage, or null when there is none.
 * @param channelKey The remembered channel's key.
 * @param kind The look.
 */
export function writeRememberedKind(storage: StorageLike | null, channelKey: string, kind: RoomLook): void {
    try {
        storage?.setItem(rememberedKindKey(channelKey), kind);
    }
    catch {
        // Intentionally ignored: storage blocked or full only loses the memory.
    }
}

/**
 * The key beside the remembered channel that holds the sidebar foot's shape, whether online
 * status was on, so a reload draws the foot as it will stay from the first paint.
 *
 * @param channelKey The remembered channel's key.
 *
 * @returns The key.
 */
function rememberedStatusShownKey(channelKey: string): string {
    return `${channelKey}:online`;
}

/**
 * Reads whether the sidebar's foot showed online status at the person's last load. A sign-out
 * since deleted it with the remembered rooms; a first visit or blocked storage reads off.
 *
 * @param storage The browser storage, or null when there is none.
 * @param channelKey The remembered channel's key.
 *
 * @returns Whether online status showed.
 */
export function readRememberedStatusShown(storage: StorageLike | null, channelKey: string): boolean {
    try {
        return storage?.getItem(rememberedStatusShownKey(channelKey)) === "on";
    }
    catch {
        // Intentionally ignored: storage blocked by the browser only loses the memory.
        return false;
    }
}

/**
 * Remembers whether the sidebar's foot shows online status. Storage that is blocked or missing
 * only loses the memory.
 *
 * @param storage The browser storage, or null when there is none.
 * @param channelKey The remembered channel's key.
 * @param isShown Whether online status shows.
 */
export function writeRememberedStatusShown(storage: StorageLike | null, channelKey: string, isShown: boolean): void {
    try {
        storage?.setItem(rememberedStatusShownKey(channelKey), isShown ? "on" : "off");
    }
    catch {
        // Intentionally ignored: storage blocked or full only loses the memory.
    }
}

/**
 * The key beside the remembered channel that holds her own status as her settings last held it,
 * so a reload draws her own face from the first paint, before her settings are read again.
 *
 * @param channelKey The remembered channel's key.
 *
 * @returns The key.
 */
function rememberedStatusKey(channelKey: string): string {
    return `${channelKey}:status`;
}

/**
 * Reads her own status as her settings held it at her last load. A sign-out since deleted it with
 * the remembered rooms; a first visit, blocked storage or a value this reader cannot read gives
 * null, and her face waits for her settings.
 *
 * @param storage The browser storage, or null when there is none.
 * @param channelKey The remembered channel's key.
 *
 * @returns Her Busy and Appear offline, or null.
 */
export function readRememberedStatus(storage: StorageLike | null, channelKey: string): StatusChoice | null {
    try {
        const raw = storage?.getItem(rememberedStatusKey(channelKey));
        const kept = raw ? JSON.parse(raw) as Partial<StatusChoice> | null : null;
        if (typeof kept !== "object" || kept === null || typeof kept.appear_offline !== "boolean"
            || (kept.busy_until !== null && typeof kept.busy_until !== "string")) {
            return null;
        }
        return { busy_until: kept.busy_until, appear_offline: kept.appear_offline };
    }
    catch {
        // Intentionally ignored: storage blocked, or a value no release wrote, only loses the memory.
        return null;
    }
}

/**
 * Remembers her own status as her settings hold it. Storage that is blocked or missing only
 * loses the memory.
 *
 * @param storage The browser storage, or null when there is none.
 * @param channelKey The remembered channel's key.
 * @param choice Her Busy and Appear offline.
 */
export function writeRememberedStatus(storage: StorageLike | null, channelKey: string, choice: StatusChoice): void {
    try {
        storage?.setItem(rememberedStatusKey(channelKey), JSON.stringify({ busy_until: choice.busy_until, appear_offline: choice.appear_offline }));
    }
    catch {
        // Intentionally ignored: storage blocked or full only loses the memory.
    }
}

/**
 * The key beside the remembered channel that holds her sidebar's density as her last load showed
 * it, so the first load's loading rows are drawn at it before her settings are read again.
 *
 * @param channelKey The remembered channel's key.
 *
 * @returns The key.
 */
function rememberedDensityKey(channelKey: string): string {
    return `${channelKey}:density`;
}

/**
 * Reads her sidebar's density as her last load showed it. A sign-out since deleted it with the
 * remembered rooms; a first visit, blocked storage or a value this reader does not know reads
 * comfortable, the density of anyone who never chose.
 *
 * @param storage The browser storage, or null when there is none.
 * @param channelKey The remembered channel's key.
 *
 * @returns The density.
 */
export function readRememberedDensity(storage: StorageLike | null, channelKey: string): SidebarDensity {
    try {
        return storage?.getItem(rememberedDensityKey(channelKey)) === "compact" ? "compact" : "comfortable";
    }
    catch {
        // Intentionally ignored: storage blocked by the browser only loses the memory.
        return "comfortable";
    }
}

/**
 * Remembers her sidebar's density. Written only when it differs from what the device reads, so a
 * person who never chose leaves nothing behind. Storage that is blocked or missing only loses the
 * memory.
 *
 * @param storage The browser storage, or null when there is none.
 * @param channelKey The remembered channel's key.
 * @param density Her density as it shows.
 */
export function writeRememberedDensity(storage: StorageLike | null, channelKey: string, density: SidebarDensity): void {
    if (readRememberedDensity(storage, channelKey) === density) {
        return;
    }

    try {
        storage?.setItem(rememberedDensityKey(channelKey), density);
    }
    catch {
        // Intentionally ignored: storage blocked or full only loses the memory.
    }
}

/**
 * How long the faces of the first screen get to decode once its data is in, before the reveal
 * goes without them. An estimate to measure on the sandbox. Faces held for the reveal show with
 * it as soon as they decode, never waiting on the image batch's own cap, so this one figure
 * governs the first load; a face later than it fades in on its own, through the batch.
 */
export const faceGraceMs = 250;

/**
 * How long after sign-in the reveal waits at most for the first screen's data. An estimate to
 * measure on the sandbox: past it, whatever has arrived is revealed and a region still waiting
 * keeps its skeleton and crossfades in when its data lands. It counts from sign-in, as nothing can
 * answer before it: a sign-in that waits out an outage is the veil's to carry, never a reveal of
 * an empty column over loading rows.
 */
export const revealCeilingMs = 2500;

/** What the first load shows. */
export type PageRevealState = {
    /** The look the skeleton draws, from the room opened last. */
    kind: RoomLook;

    /**
     * The room opened last, whose look `kind` is, or null when none was remembered. While that room
     * has neither facts nor a sidebar row its feed draws in this look, so it is laid out once; any
     * other room knows nothing of its look yet and draws a channel's.
     */
    room: string | null;

    /**
     * Whether the skeleton's marks are drawn: from the first paint, with no wait, until both regions
     * reveal, so a quick load swaps them for the list in one step and never shows an empty column.
     */
    isSkeletonShown: boolean;

    /** Whether the sidebar's list has been revealed over its skeleton. */
    isSidebarRevealed: boolean;

    /** Whether the conversation's column (header, feed and composer) has been revealed. */
    isMainRevealed: boolean;

    /**
     * Whether the first screen's reveal has been released. Until then every photo and face waits,
     * and from then on they draw as they arrive; the page's reveal is their one owner.
     */
    isReleased: boolean;
};

/**
 * The first load's reveal. The block is ready when the sidebar has answered, the opening room's
 * first page has answered and its facts have answered (or there is nothing to open), after which
 * the faces on the first screen get a short grace to decode; then every region is revealed in
 * one tick, which the frame draws as one crossfade. A failure releases it early: what has arrived
 * is revealed, and a region still waiting is revealed on its own when it lands. The ceiling
 * releases it and reveals every region: one still waiting hands over to its own loading state, so
 * a call that never answers cannot lock the column.
 * Sign-in comes first, and the ceiling starts there: nothing here can answer before it.
 *
 * Once stopped, every timer is gone and every later answer is refused, so a load that outlives
 * the page writes nothing.
 */
export type PageReveal = {
    /** What the frame draws. */
    state: PageRevealState;

    /** The sidebar answered, with rows or a failure. */
    sidebarAnswered: () => void;

    /** The opening room's first page answered, or the room was refused. */
    historyAnswered: () => void;

    /** The opening room's facts answered, or were refused. */
    factsAnswered: () => void;

    /**
     * A room is being opened, the page load's or one the person chose: the answers of the room
     * before it no longer count, so the column waits for the room on screen. Ignored once the
     * page is released, when the column no longer waits.
     */
    roomOpening: () => void;

    /** The page load found no room to open, so the column has nothing more to wait for. */
    nothingToOpen: () => void;

    /** The session signed in, so the page load is under way and the ceiling starts. */
    signedIn: () => void;

    /** Something failed: whatever has arrived is revealed now, without the face grace. */
    failed: () => void;

    /**
     * The whole chat's connection state took the first screen's place, centred: once signed in,
     * nothing more is waited for, as at the ceiling, and each region still waiting shows its own
     * loading state once the state closes. Before sign-in it reveals nothing, as the ceiling does
     * not: the state stands over the veil, the start closes it as it signs in, and the page load
     * that follows is revealed whole, every face and badge in its one frame.
     */
    gaveWay: () => void;

    /**
     * Holds the reveal for a face on the first screen that is still decoding, up to the grace.
     * Ignored once the reveal has been released.
     *
     * @param decoded Settles when the face has decoded, or failed to.
     */
    holdFace: (decoded: Promise<unknown>) => void;

    /** Cancels every timer and refuses every later answer. */
    stop: () => void;
};

/** What the frame offers to what draws images: the reveal's state and the face hold. */
export type PageRevealView = Pick<PageReveal, "state" | "holdFace">;

/**
 * Provided by the block, so a face on the first screen joins the reveal: inject it (it may be
 * absent where a component is drawn alone), read `state` to hold the face's own fade until its
 * region is revealed, and call `holdFace` with the decode so the reveal waits for it, within the
 * grace. A face drawn after the reveal has been released is not held.
 */
export const pageRevealKey: InjectionKey<PageRevealView> = Symbol("chatPageReveal");

/**
 * Creates the first load's reveal; the skeleton is drawn from now, the ceiling runs from sign-in.
 *
 * @param options The look to draw before anything is known, and the room it was remembered for.
 *
 * @returns The reveal.
 */
export function createPageReveal(options: { kind: RoomLook, room?: string | null }): PageReveal {
    const state = reactive<PageRevealState>({
        kind: options.kind,
        room: options.room ?? null,
        isSkeletonShown: true,
        isSidebarRevealed: false,
        isMainRevealed: false,
        isReleased: false
    });

    const answered = { sidebar: false, history: false, facts: false };
    let isStopped = false;
    // Nothing reveals before sign-in: no ceiling runs, and the connection state gives no way.
    let isSignedIn = false;
    let isGraceStarted = false;
    let isGraceOn = false;
    let heldFaces = 0;
    let graceTimer: ReturnType<typeof setTimeout> | null = null;

    function clearTimer(timer: ReturnType<typeof setTimeout> | null): null {
        if (timer !== null) {
            clearTimeout(timer);
        }
        return null;
    }

    // Past the ceiling nothing more is waited for: a region whose data has not come is revealed
    // all the same and shows its own loading state, so no call can keep the column veiled.
    let ceilingTimer: ReturnType<typeof setTimeout> | null = null;

    /** Reveals every region that has its data, once the reveal is released. */
    function reveal(): void {
        if (!state.isReleased) {
            return;
        }

        state.isSidebarRevealed ||= answered.sidebar;
        state.isMainRevealed ||= answered.history && answered.facts;

        if (state.isSidebarRevealed && state.isMainRevealed) {
            // Nothing is left to wait for or to draw.
            ceilingTimer = clearTimer(ceilingTimer);
            state.isSkeletonShown = false;
        }
    }

    /** Waits for nothing more: every region is revealed now, one still waiting with its own loading state. */
    function revealAll(): void {
        answered.sidebar = answered.history = answered.facts = true;
        release();
    }

    function release(): void {
        graceTimer = clearTimer(graceTimer);
        state.isReleased = true;
        reveal();
    }

    /**
     * With every answer in, releases once the held faces have decoded or the grace is spent. The
     * faces of the region that answered last mount in the render its answer caused, so they are
     * counted after it, not before: counting at once would find none and skip the grace.
     */
    async function startGrace(): Promise<void> {
        if (isGraceStarted || state.isReleased) {
            return;
        }

        isGraceStarted = true;
        await nextTick();

        // Stopped, or released by a failure or the ceiling, while the render was pending.
        if (isStopped || state.isReleased) {
            return;
        }

        isGraceOn = true;
        if (heldFaces === 0) {
            release();
            return;
        }

        graceTimer = setTimeout(() => {
            graceTimer = null;
            release();
        }, faceGraceMs);
    }

    function answer(gate: keyof typeof answered): void {
        if (isStopped) {
            return;
        }

        answered[gate] = true;
        if (state.isReleased) {
            reveal();
        }
        else if (answered.sidebar && answered.history && answered.facts) {
            void startGrace();
        }
    }

    return {
        state,
        sidebarAnswered: () => answer("sidebar"),
        historyAnswered: () => answer("history"),
        factsAnswered: () => answer("facts"),
        roomOpening: (): void => {
            if (!isStopped && !state.isReleased) {
                answered.history = answered.facts = false;
            }
        },
        nothingToOpen: (): void => {
            answer("history");
            answer("facts");
        },
        signedIn: (): void => {
            if (isStopped) {
                return;
            }
            isSignedIn = true;
            if (state.isReleased || ceilingTimer !== null) {
                return;
            }
            ceilingTimer = setTimeout(() => {
                ceilingTimer = null;
                revealAll();
            }, revealCeilingMs);
        },
        gaveWay: (): void => {
            if (!isStopped && isSignedIn) {
                revealAll();
            }
        },
        failed: (): void => {
            if (!isStopped) {
                release();
            }
        },
        holdFace: (decoded: Promise<unknown>): void => {
            if (isStopped || state.isReleased) {
                return;
            }

            heldFaces++;
            const settled = (): void => {
                heldFaces--;
                if (!isStopped && isGraceOn && heldFaces === 0) {
                    release();
                }
            };
            decoded.then(settled, settled);
        },
        stop: (): void => {
            isStopped = true;
            ceilingTimer = clearTimer(ceilingTimer);
            graceTimer = clearTimer(graceTimer);
        }
    };
}

/**
 * How opening a channel went. Failed: its first page did not come, for any cause but a refusal,
 * which its timeline keeps for the feed to say. Superseded: the person opened another before this
 * one finished.
 */
export type OpenOutcome = "opened" | "refused" | "failed" | "superseded";

/** What opening a channel reaches. */
export type ChannelOpenerDependencies = {
    /** Joins the channel's live topic. Returns at once; the join confirms later. */
    join: (channelId: string) => void;

    /** Fetches the channel's first page. Rejects with the platform's refusal when it refuses. */
    loadNewest: (channelId: string) => Promise<void>;

    /** Whether a failure is the platform refusing the channel to this person. */
    isRefusal: (error: unknown) => boolean;

    /** Remembers the channel once its history has loaded. */
    remember: (channelId: string) => void;
};

/**
 * Opens a channel: its live join and its history start together, neither waiting on the other.
 *
 * @param dependencies What opening a channel reaches.
 * @param channelId The channel.
 *
 * @returns How it went.
 */
export async function openChannel(dependencies: ChannelOpenerDependencies, channelId: string): Promise<OpenOutcome> {
    dependencies.join(channelId);
    const history = dependencies.loadNewest(channelId);

    try {
        await history;
    }
    catch (error) {
        return dependencies.isRefusal(error) ? "refused" : "failed";
    }

    dependencies.remember(channelId);
    return "opened";
}

/** What the page load reaches. */
export type PageLoadDependencies = {
    /** The channel a link named, or null. */
    linkedChannelId: string | null;

    /** The channel this browser opened last for this person, or null. */
    rememberedChannelId: string | null;

    /** Fetches the sidebar. */
    loadSidebar: () => Promise<SidebarRow[]>;

    /**
     * The first sidebar's landing by any read, as the connection owner's check under its state:
     * its rows, or null once it failed with one of our codes.
     */
    landed: () => Promise<SidebarRow[] | null>;

    /** The room on screen, or null: one the person chose while the load waited for the rows. */
    chosenChannelId: () => string | null;

    /** Opens a channel. */
    open: (channelId: string) => Promise<OpenOutcome>;
};

/**
 * Runs the page load. The sidebar and the first channel start together when the channel is
 * known; otherwise the sidebar names it.
 *
 * @param dependencies What the page load reaches.
 *
 * @returns The channel that opened, or the one the person chose while it waited; null when none
 * could.
 */
export async function startPageLoad(dependencies: PageLoadDependencies): Promise<string | null> {
    const known = dependencies.linkedChannelId ?? dependencies.rememberedChannelId;
    const tried = new Set<string>();

    // Both start before either is awaited: the first message on screen waits on history
    // alone, never on the sidebar.
    const sidebar = dependencies.loadSidebar();

    // When the channel opens without the sidebar, nothing here waits on it, and its failure is
    // the sidebar's own to show; this keeps it from surfacing as an unhandled rejection.
    sidebar.catch(() => undefined);

    const opening = known ? dependencies.open(known) : null;

    if (known && opening) {
        tried.add(known);
        const outcome = await opening;

        if (outcome === "opened") {
            return known;
        }

        // A failure is shown where it happened; a channel the person has already moved away
        // from means they chose one themselves, and the page load has nothing more to open.
        if (outcome !== "refused") {
            return null;
        }
    }

    // Only a first visit, or a channel the person can no longer read, waits for the sidebar. Its
    // own read failing leaves the wait to the first rows any read brings; a failure of ours, which
    // the list tells, ends it.
    const rows = await sidebar.catch(() => dependencies.landed());
    if (rows === null) {
        return null;
    }

    // The wait can be long, the whole of an outage, and a room the person chose meanwhile, by a
    // tap or a push's, is theirs: the load opens nothing over it.
    const chosen = dependencies.chosenChannelId();
    if (chosen !== null) {
        return chosen;
    }

    for (const row of rows) {
        if (tried.has(row.channel_id)) {
            continue;
        }

        tried.add(row.channel_id);
        const outcome = await dependencies.open(row.channel_id);

        if (outcome === "opened") {
            return row.channel_id;
        }

        if (outcome !== "refused") {
            return null;
        }
    }

    return null;
}

/** What putting rooms on screen reads from the shell. */
export type RoomOpenerDependencies = {
    state: ShellState;

    /** The shell's modules a room's opening and closing reach, each made before this. */
    modules: Pick<ChatShell, "reveal" | "channels" | "timelines" | "messageActions" | "rooms" | "directMessages">;

    /** The read tracker, which follows the room on screen. */
    tracker: ReadTracker;

    storage: StorageLike | null;

    /** Where this person's last room and its look are remembered. */
    storageKey: string;

    /** The channel a link named, or null. */
    linkedChannelId: string | null;

    /** Marks a step on the page's performance timeline. */
    mark: (name: string) => void;

    /** Joins a channel's live topic, once the live connection is there. */
    join: (channelId: string) => void;

    /** Fetches the sidebar, through the shell's one read. */
    loadSidebar: () => Promise<SidebarRow[]>;

    /** Whether the shell has stopped or its session ended, read at each resumed step. */
    isStopped: () => boolean;
};

/** Every room put on screen: the page load's first, the person's choices, and closing the one open. */
export type RoomOpener = {
    /** Brings a conversation forward and reads it afresh; continued, it is one New message was already drawing. */
    open: (channelId: string, isContinued?: boolean) => Promise<OpenOutcome>;

    /** Opens a channel the person chose, as ensureOpen does, closing a new conversation's draft. */
    select: (channelId: string) => Promise<OpenOutcome>;

    /**
     * The one way a room is read again: shares an open of it still out, answers opened for the room
     * on screen once its first page is in, and otherwise opens it. A second tap, the feed's Try
     * again and chat coming back all come here, so none reads it twice.
     */
    ensureOpen: (channelId: string) => Promise<OpenOutcome>;

    /**
     * The sidebar arrived: the room on screen takes the words written to its people in New message,
     * unless New message is still open on them.
     */
    listed: () => void;

    /** Takes the open channel off the screen. */
    closeActive: () => void;

    /** Opens the first conversation, saying chat is opening until it settles. */
    runPageLoad: () => Promise<void>;

    /** A room asked for before sign-in becomes the room the page load opens; after it, nothing changes. */
    relink: (channelId: string) => void;

    /**
     * The room the page load tries first, known before sign-in: the one a link or an early tap
     * named, else the one this browser opened last for this person. Null for none.
     */
    openingRoom: () => string | null;
};

/**
 * Creates what puts rooms on screen.
 *
 * @param dependencies What it reads from the shell.
 *
 * @returns The opener.
 */
export function createRoomOpener(dependencies: RoomOpenerDependencies): RoomOpener {
    const { state, modules, tracker, storage, storageKey, mark, isStopped } = dependencies;
    const { reveal, channels, timelines, messageActions, rooms, directMessages } = modules;

    /** Counts opens, so an open that a later one has replaced stops touching anything. */
    let openCount = 0;

    /** The open asked for last while it is still out, and the room it opens, which ensureOpen shares. */
    let lastOpen: { channelId: string, outcome: Promise<OpenOutcome> } | null = null;

    /**
     * The room the page load opens first: the one the page's link named, or one a push's tap asked
     * for before sign-in, the last asked winning, as a link that arrived late.
     */
    let linkedChannelId = dependencies.linkedChannelId;

    /**
     * Puts a channel on screen, or none. Every switch passes through here, so a message's editor
     * and delete confirm close with the conversation they were opened in.
     */
    function showChannel(channelId: string | null): void {
        if (state.activeChannelId !== channelId) {
            messageActions.switchConversation(channelId);
            rooms.conversationShown(channelId);
        }
        state.activeChannelId = channelId;
        channels.setActive(channelId);
    }

    /**
     * Its position is saved, its catch-up stops, and an open of it still loading is superseded,
     * so it cannot take the screen back.
     */
    function closeActive(): void {
        openCount++;
        void tracker.leave();
        if (state.activeChannelId) {
            timelines.leave(state.activeChannelId);
        }
        showChannel(null);
    }

    /**
     * A second ask for the same room while it loads waits for this open rather than finding it
     * empty; once settled it is let go, so the next ask reads a room that failed again.
     */
    function open(channelId: string, isPageLoad: boolean = false): Promise<OpenOutcome> {
        const outcome = runOpen(channelId, isPageLoad);
        const thisOpen = { channelId, outcome };
        lastOpen = thisOpen;
        const settled = (): void => {
            if (lastOpen === thisOpen) {
                lastOpen = null;
            }
        };
        outcome.then(settled, settled);
        return outcome;
    }

    /**
     * Lets go of the room being left without waiting, then joins and fetches together. A person
     * can open rooms faster than the platform answers; the one chosen last is on screen, joined,
     * tracked and remembered.
     *
     * @param isPageLoad Whether the first load is opening this room, which then decides what a
     * refusal means for the reveal; a room the person chose answers it for itself.
     */
    async function runOpen(channelId: string, isPageLoad: boolean): Promise<OpenOutcome> {
        const thisOpen = ++openCount;
        // a stopped shell's open touches nothing more, however its answers land
        const isCurrent = (): boolean => thisOpen === openCount && !isStopped();

        // The first screen's column waits for the room now on screen, not one it replaces.
        reveal.roomOpening();

        if (state.activeChannelId && state.activeChannelId !== channelId) {
            void tracker.leave();
            timelines.leave(state.activeChannelId);
        }

        if (state.activeChannelId !== channelId) {
            tracker.show(channelId);
        }
        showChannel(channelId);

        // The facts are read beside the history, neither waiting for the other; both answers, a
        // refusal too, are what the first load waits on.
        void rooms.channelOpened(channelId).then(() => {
            if (isCurrent()) {
                // The look is the room's own, so the next load's skeleton has its shape.
                const facts = rooms.factsOf(channelId);
                if (facts) {
                    writeRememberedKind(storage, storageKey, facts.channel_type !== "dm" ? "channel" : facts.room_kind === "group" ? "group" : "direct");
                }
                reveal.factsAnswered();
            }
        });

        const outcome = await openChannel({
            join: id => dependencies.join(id),
            loadNewest: async id => {
                await timelines.loadNewest(id);
                if (isCurrent()) {
                    reveal.historyAnswered();
                    mark("chat:history");
                    tracker.open(id, timelines.state(id).readCursor);
                }
            },
            isRefusal: error => classifyPlatformError(error).severity === "permission",
            remember: id => {
                if (isCurrent()) {
                    writeRememberedChannel(storage, storageKey, id);
                }
            }
        }, channelId);

        if (!isCurrent()) {
            return "superseded";
        }

        // Only a room this person may not read leaves the screen. Any other failure keeps the room
        // chosen, the first load's own included, and its feed says why from what its timeline kept.
        if (outcome === "refused") {
            showChannel(null);
        }

        // a room no list names, as a hidden one, has only its opening to say it can be read again
        if (outcome === "opened") {
            endLostReads(state, lost => lost === channelId);
        }
        else {
            // A room the person chose has nothing more to load; what has arrived shows now. The
            // first load's own room leaves that to the load.
            if (!isPageLoad) {
                reveal.nothingToOpen();
                reveal.failed();
            }
        }

        return outcome;
    }

    /**
     * Opens the first conversation: the one a link names or this browser opened last, else the
     * first the sidebar can open, waiting under an outage for the rows the connection owner's
     * check brings. The page says chat is opening until it settles.
     */
    async function runPageLoad(): Promise<void> {
        if (isStopped()) {
            return;
        }

        state.isOpening = true;
        try {
            const last: { outcome: OpenOutcome | null } = { outcome: null };
            // The opening room's two sources, which openingRoom reads the same way.
            const opened = await startPageLoad({
                linkedChannelId: linkedChannelId?.toLowerCase() ?? null,
                rememberedChannelId: readRememberedChannel(storage, storageKey),
                loadSidebar: dependencies.loadSidebar,
                landed: () => channels.landed(),
                chosenChannelId: () => state.activeChannelId,
                // The load decides the opening room, so one it opens answers nothing to the reveal
                // when refused: the next row may still open, and the column must not reveal empty.
                open: async id => (last.outcome = await open(id, true))
            });

            // A room is on screen: the load's own, or one the person opened themselves meanwhile,
            // whose open answers the column.
            if (opened !== null || last.outcome === "superseded") {
                return;
            }

            // Nothing could open: the column waits no longer, and a room that failed or was
            // refused shows what has arrived now.
            reveal.nothingToOpen();
            if (last.outcome !== null) {
                reveal.failed();
            }
        }
        finally {
            state.isOpening = false;
        }
    }

    function ensureOpen(channelId: string): Promise<OpenOutcome> {
        if (state.activeChannelId === channelId) {
            if (lastOpen?.channelId === channelId) {
                return lastOpen.outcome;
            }
            if (timelines.state(channelId).isLoaded) {
                return Promise.resolve("opened");
            }
        }
        return open(channelId);
    }

    /**
     * What was written to these people in New message goes to their conversation. One a first
     * message is only starting may still be refused, so New message hands its own over itself.
     */
    function takeNewMessageWords(channelId: string): void {
        const row = channelId === channels.previewChannelId ? null : channels.rowOf(channelId);
        if (row?.dm_people?.length) {
            void directMessages.conversationShown(channelId, row.dm_people, row.dm_other_count ?? row.dm_people.length);
        }
    }

    // A choice brings the conversation forward even when its id stays put. A background
    // refresh only reads it and must leave the person's current view alone.
    function choose(choice: NonNullable<ShellState["conversationChoice"]>): Promise<OpenOutcome> {
        state.conversationChoice = choice;
        takeNewMessageWords(choice.channelId);
        if (choice.position === "newest") {
            return open(choice.channelId);
        }
        directMessages.close();
        return ensureOpen(choice.channelId);
    }

    return {
        open: (channelId, isContinued = false) => choose({ channelId, position: "newest", isContinued }),
        select: channelId => choose({ channelId, position: "resume" }),
        ensureOpen,
        listed: (): void => {
            if (state.activeChannelId && directMessages.chosen.length === 0) {
                takeNewMessageWords(state.activeChannelId);
            }
        },
        closeActive,
        runPageLoad,
        openingRoom: (): string | null => linkedChannelId?.toLowerCase() ?? readRememberedChannel(storage, storageKey),
        relink: (channelId: string): void => {
            // Read once the session has signed in; a tap after that opens the room itself. The
            // frame asks only while starting too, and this holds the opener's own word either way.
            if (state.phase === "starting") {
                linkedChannelId = channelId;
            }
        }
    };
}
