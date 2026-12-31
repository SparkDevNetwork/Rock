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
// The person's settings: each room's notify mode, star and hide, and their own three switches.
//
// Every change shows at once and writes at once, one save of a setting out at a time: a change
// made while one is out waits for its answer, and only the newest waiting is then asked. A room's
// settings and the reaction switch go to chat_set_prefs, the reaction switch with no room; the two
// privacy switches go to Rock's SavePersonSetting door, one setting a call, since Rock owns them
// and pushes them on. Star and hide pull against each other, so hiding unstars and starring
// unhides in the same patch. The control is the feedback: a save that lands shows nothing more, so
// a change is seamless. A save that fails puts the control back to the last value known saved and
// puts the server's sentence under it, with Try again where another try can pass, said aloud at
// once. Only the newest save of a setting says how it went, so quick changes never flicker through
// older answers. Her status is the one setting whose failed save is asked again rather than put
// back, unless the server answered about the choice itself, and the one her other tabs of chat in
// this browser share: a choice shows at once in every one of them and is saved by whichever still
// lives, one at a time under a Web Lock.
// Her notification settings (a default for channels, highlight words, the two sounds with their
// volumes, and the email switch) are one person's, the same on every device: each goes to
// chat_set_prefs with no room, by its own key, under the same save rule as her switches. A saved
// default reads this device's sidebar again, since a row carries only the level it resolves to.
// A sidebar load while a room's save is out leaves that setting as the person chose it, as the
// person's own switches are left; its own answer settles it. Another device sees a change at its
// next load. Her two sidebar choices, Compact and Unread on top, are hers too, the same on every
// device and off until she turns one on: each goes to chat_set_prefs with no room under the same
// save rule, and Unread on top is told to the sidebar store, whose order it is, at once and back
// on a refusal. Once stopped, nothing more is asked and no answer
// reaches the screen.
/* eslint-disable @typescript-eslint/naming-convention */
import { reactive } from "vue";
import { failureWords, finalWords, isDoorUndecided } from "../errors.partial";
import { ConnectionState, isHeldByConnection } from "../connection.partial";
import { ChannelStore, RowPrefs } from "../stores/channelStore.partial";
import { ChatError, FailureWords, SidebarRow, UnreadMention } from "../types.partial";
import type { Politeness } from "../ui/announcer.partial";
import { Note } from "../ui/inlineNotice.partial.obs";
import { ActionNotice } from "./useMessageActions.partial";
import { createSaveRule, failureNote, SaveChange, saveFailed, SaveOutcome } from "./saveRule.partial";
import { createStatusTabs, StatusDependencies } from "./statusTabs.partial";

/** What chat_set_prefs answered, through the shell's one call path. */
export type PrefsCallResult = { ok: true, data: unknown } | { ok: false, error: ChatError };

/** One of the two switches Rock owns, as its SavePersonSetting door names them. */
export type PersonSettingKey = "profile_details" | "open_dm";

/** What Rock's SavePersonSetting door answered, as ChatPersonSettingResultBag reaches the browser. */
export type PersonSettingResult = { code: string, isPending: boolean, message: string | null };

/** The person's own switches, as the bootstrap's me and chat_set_prefs's me carry them. */
export type MeSettings = {
    show_profile_details: boolean;
    is_open_dm_allowed: boolean;
    reaction_push: boolean;

    /** When her Busy ends, a server time; "infinity" for a Busy with no end; null when she is not Busy. */
    busy_until: string | null;

    /** Whether she chose Appear offline, on any of her aliases. */
    appear_offline: boolean;
};

/** Her status as she chose it, in the two fields her settings carry it in: Automatic, Busy to an end or "infinity", or Appear offline. */
export type StatusChoice = Pick<MeSettings, "busy_until" | "appear_offline">;

/** Relative Busy lengths count from the server's clock. */
export function busyUntil(minutes: number, now: number): Date {
    return new Date(now + minutes * 60000);
}

/**
 * When her Busy ends as her choice stands at a time: the one reading of it, which her own face,
 * the status menu's check and Chat settings' line all take, so none of them can call her Busy
 * while another does not.
 *
 * @param choice Her status as she chose it.
 * @param now The time to read it at, in milliseconds on the clock the end is compared by.
 *
 * @returns The end in milliseconds, Infinity for a Busy with no end, or null while she is not Busy, a Busy whose end has passed and Appear offline included.
 */
export function busyEndOf(choice: StatusChoice, now: number): number | null {
    if (choice.appear_offline || choice.busy_until === null) {
        return null;
    }
    if (choice.busy_until === "infinity") {
        return Infinity;
    }
    const end = Date.parse(choice.busy_until);
    return end > now ? end : null;
}

/** A room's notify mode, as the platform names them. */
export type NotifyMode = "all" | "mentions" | "silent";

/** A room's place in its details: the note under each of its controls. */
export type RoomPrefs = {
    notes: Partial<Record<"notify" | "star" | "hide", Note>>;
};

/** One of the person's own switches, by the key the dialog names it. */
export type MeKey = PersonSettingKey | "reaction_push";

/** The level she chose for every channel that has no level of its own: the quieter of hers and the church's wins. */
export type NotifyDefault = "all" | "mentions";

/** Her notification settings, as the bootstrap's me and chat_set_prefs's me answer them, resolved. */
export type NotifySettings = {
    notify_default: NotifyDefault;
    /** Words and phrases that notify her like a mention, lower case, at most the platform's limit. */
    highlight_words: string[];
    /** The chime for an ordinary message, a thread reply or a reaction. */
    message_sound: boolean;
    /** 0 to 100. */
    message_volume: number;
    /** The chime for a mention, a direct message or a highlight word. */
    mention_sound: boolean;
    mention_volume: number;
    /** Whether mentions and direct messages she missed are emailed to her. */
    missed_email: boolean;
};

/** One of her notification settings, by the key chat_set_prefs takes it under. */
export type NotifyKey = keyof NotifySettings;

/** How her sidebar draws its rows: two lines with previews, or one line each. */
export type SidebarDensity = "comfortable" | "compact";

/** Her two sidebar choices, as the bootstrap's me and chat_set_prefs's me answer them, resolved. */
export type SidebarSettings = {
    sidebar_density: SidebarDensity;
    /** Whether her unread conversations come first, in a section of their own with Mark all as read. */
    sidebar_unread_first: boolean;
};

/** One of her sidebar choices, by the key chat_set_prefs takes it under. */
export type SidebarKey = keyof SidebarSettings;

/** Her sidebar choices before a me is read, and for anyone who never chose: Comfortable, Unread on top off. */
export const sidebarDefaults: Readonly<SidebarSettings> = {
    sidebar_density: "comfortable",
    sidebar_unread_first: false
};

/** Her notification settings before a me is read: what the platform answers for a key she never set. */
export const notifyDefaults: Readonly<NotifySettings> = {
    notify_default: "all",
    highlight_words: [],
    message_sound: true,
    message_volume: 70,
    mention_sound: true,
    mention_volume: 70,
    missed_email: true
};

/** What the settings hold for the screen. */
export type PrefsState = {
    me: MeSettings;
    /** Her notification settings as they stand, each shown at once as she changes it. */
    notify: NotifySettings;
    /** The note under each notification setting: only a refused save's. */
    notifyNotes: Partial<Record<NotifyKey, Note>>;

    /** Her sidebar choices as they stand, each shown at once as she changes it. */
    sidebar: SidebarSettings;
    /** The note under each sidebar choice: only a refused save's. */
    sidebarNotes: Partial<Record<SidebarKey, Note>>;

    /** Whether a me has been read: until then me holds this page's defaults, not what she chose. */
    isMeRead: boolean;

    /**
     * Whether the person has been through the welcome guide, on any device of theirs. True until a me
     * that says otherwise is read, a platform older than the guide's mark included, so nobody is
     * greeted by mistake; and once true here it stays so.
     */
    isWelcomed: boolean;

    meNotes: Partial<Record<MeKey, Note>>;

    /** Her newest input in her other tabs of chat in this browser, as they post it; 0 before any. */
    ownInputAt: number;

    /** Each room's place, by its id; a room not here has saved nothing this visit. */
    rooms: Record<string, RoomPrefs>;
};

/**
 * A choice from a room's controls: its details, or the header's menus, which a missing
 * isFromMenu means. Star with no value turns the room's star over.
 */
export type RoomChoice =
    | { kind: "notify", mode: NotifyMode, isFromMenu?: boolean }
    | { kind: "star", isStarred?: boolean, isFromMenu?: boolean }
    | { kind: "hide", isHidden: boolean, isFromMenu?: boolean };

/** What the settings reach outside themselves. */
export type PrefsDependencies = {
    /** chat_set_prefs through the shell's call path: a room, or null for the reaction switch, and the patch. */
    setPrefs: (channelId: string | null, changes: Record<string, boolean | string | number | string[] | null>) => Promise<PrefsCallResult>;

    /** Rock's SavePersonSetting door; without it, a privacy switch is refused. */
    savePersonSetting?: (setting: PersonSettingKey, value: boolean) => Promise<PersonSettingResult>;

    /** Marks the person as through the welcome guide, for every device; answers whether it was kept. */
    setWelcomed?: () => Promise<boolean>;

    /** The sidebar, whose rows show a room's settings. */
    channels: Pick<ChannelStore, "rows" | "rowOf" | "applyPrefs" | "prefsSettled" | "setSidebar" | "setUnreadFirst"> & Partial<Pick<ChannelStore, "activeChannelId">>;

    /** Shows a toast for a change made from the header: what a notify mode means, or why a change failed. */
    notify: (notice: ActionNotice) => void;

    /** Says a sentence to a screen reader in the chat's one voice; a refusal assertively. */
    announce: (text: string, politeness?: Politeness) => void;

    /**
     * The whole chat's connection state, which says why a change could not reach the server while
     * it shows, so a refusal it explains is not said aloud beside it; absent, every refusal is said.
     */
    connection?: () => Readonly<ConnectionState>;

    /** Her status's own reach; without it a status choice is not saved. */
    status?: StatusDependencies;
    /** Reads the sidebar again, as resync does, once a saved default changes every channel row's level. */
    reloadSidebar?: () => void;

    /**
     * Her density as this device kept it at her last load, drawn until a me is read, so the first
     * load's loading rows are already at it; comfortable when the device kept none.
     */
    rememberedDensity?: SidebarDensity;
    /** Keeps her density on this device as it shows, for the next load's first paint. */
    rememberDensity?: (density: SidebarDensity) => void;
};

/** The settings a shell holds. */
export type Prefs = {
    state: PrefsState;

    savedThrough: () => number;

    /** The bootstrap's me, read at every sidebar load. */
    setMe: (me: (Partial<MeSettings> & { is_welcomed?: boolean }) | null | undefined, asked?: number) => void;

    /** The bootstrap's rooms, read at every sidebar load, into the sidebar with the unread mentions their counts hold. */
    setRooms: (rows: SidebarRow[], asked?: number, mentions?: UnreadMention[]) => void;

    /** A room's place, idle when it has saved nothing. */
    roomOf: (channelId: string) => RoomPrefs;

    /** Writes a room's notify mode; from the header's menu it is told in a toast. */
    setNotifyMode: (channelId: string, mode: NotifyMode, isFromMenu: boolean) => Promise<void>;

    /** Stars or unstars a room, unhiding it as it is starred; the star itself shows it, and only a refusal is toasted from the header. */
    setStarred: (channelId: string, isStarred: boolean, isFromMenu: boolean) => Promise<void>;

    /** Hides or shows a room, unstarring it as it is hidden; from a menu a refusal is toasted, and so is why the room open now stays. */
    setHidden: (channelId: string, isHidden: boolean, isFromMenu?: boolean) => Promise<void>;

    /** Writes one of the two switches Rock owns, through its door. */
    setPersonSetting: (setting: PersonSettingKey, value: boolean) => Promise<void>;

    /** The welcome guide was finished or skipped: no device of theirs greets them again. */
    setWelcomed: () => void;

    /** Writes whether reactions to the person's messages notify them. */
    setReactionPush: (value: boolean) => Promise<void>;

    /** Saves a choice for a room; with no room, nothing. */
    choose: (channelId: string | null, choice: RoomChoice) => Promise<void>;

    /** A Chat settings switch: the reaction switch is the platform's, the other two Rock's. */
    setSwitch: (key: MeKey, value: boolean) => Promise<void>;
    /** Writes one of her notification settings, shown at once and put back with a note if refused. */
    setNotify: <K extends NotifyKey>(key: K, value: NotifySettings[K]) => Promise<void>;
    /** Writes one of her sidebar choices, shown at once and put back with a note if refused. */
    setSidebarChoice: <K extends SidebarKey>(key: K, value: SidebarSettings[K]) => Promise<void>;

    /**
     * Chooses her status: shown at once in every tab of hers, and saved by whichever tab still
     * lives, so it answers at once; a refusal is said in a toast.
     */
    setStatus: (choice: StatusChoice) => Promise<void>;

    /**
     * Her status as her faces, her typing and her menu read it: her newest choice while it is not
     * yet saved, else the last saved, and before her settings are read what her last load left.
     */
    shownStatus: () => StatusChoice;

    /**
     * Whether anything says her status yet, so her own face may draw it: her settings read, a
     * choice of hers pending, or the status her last load on this browser left.
     */
    isStatusKnown: () => boolean;

    /** Whether a choice of hers is shown that is not yet saved, which is hers whether or not her settings have been read. */
    isChoicePending: () => boolean;

    /**
     * Whether that choice has failed to save and is being asked again on the retry clock, which
     * the places she chose it from say, since her faces show it as though it were saved.
     */
    isStatusRetrying: () => boolean;

    /**
     * The save of a choice of hers still being saved, which a message she sends waits for so it
     * carries the status she chose: null when no choice is pending or its save is already
     * failing; else it resolves once the choice is saved or refused, its try fails, the settings
     * stop, or a few seconds have passed, whichever comes first.
     */
    statusSaving: () => Promise<void> | null;

    /** Her input on this page at a time, told to her other tabs at most every 30 seconds. */
    noteInput: (at: number) => void;

    /**
     * The platform takes her writes again, as an ok token exchange whose service is open says: a
     * status save waiting out a failure is asked at once.
     */
    statusWake: () => void;

    stop: () => void;
};

/**
 * What Off means, in the one sentence the choice, its toast, a thread's Follow and a channel's
 * intro all say. A channel is a channel; a direct message or group is a conversation.
 *
 * @param isChannel Whether the room is a channel.
 *
 * @returns The sentence.
 */
export function notificationsOffText(isChannel: boolean): string {
    return `Notifications off for this ${isChannel ? "channel" : "conversation"}.`;
}

/** Each mode's name and the toast a change from the header's menu shows. */
const notifyWords: Record<NotifyMode, { title: string, toast: (isChannel: boolean) => string, icon: string }> = {
    all: { title: "All messages", toast: () => "You'll be notified about every message", icon: "bell" },
    mentions: { title: "Mentions only", toast: () => "You'll be notified only when mentioned", icon: "bell-at" },
    silent: { title: "Off", toast: notificationsOffText, icon: "bell-off" }
};

/**
 * The glyph that draws a notify mode wherever the mode is shown: the header's bell, the details'
 * choices, a sidebar row's mark and the toast a change shows.
 *
 * @param mode The notify mode.
 *
 * @returns The name of the chat icon.
 */
export function notifyIconFor(mode: NotifyMode): string {
    return notifyWords[mode].icon;
}

/** One notify mode as the header's menu and the details' choice both draw it. */
export type NotifyOption = { value: NotifyMode, title: string, description: string, icon: string };

/**
 * The three notify modes in the one wording the details and the header's menu share, so the two
 * never disagree. Off lets nothing through, a mention by name included, and says so in the toast's own
 * words. A channel is a channel; a direct message or group is a conversation.
 *
 * @param kind The room's kind.
 * @param hasHighlightWords Whether she keeps highlight words, which then reach her under Mentions only too.
 *
 * @returns The modes, in order.
 */
export function notifyOptionsFor(kind: string | null, hasHighlightWords = false): NotifyOption[] {
    const isChannel = kind === "channel";
    const mentions = hasHighlightWords ? "Your name, @all or a highlight word." : "When someone mentions you by name or uses @all.";

    return [
        { value: "all", title: notifyWords.all.title, description: `Every new message in this ${isChannel ? "channel" : "conversation"}.`, icon: notifyWords.all.icon },
        { value: "mentions", title: notifyWords.mentions.title, description: mentions, icon: notifyWords.mentions.icon },
        { value: "silent", title: notifyWords.silent.title, description: notifyWords.silent.toast(isChannel), icon: notifyWords.silent.icon }
    ];
}

/** Each switch's label as Chat settings shows it. */
export const meTitles: Record<MeKey, string> = {
    profile_details: "Show public profile details",
    open_dm: "Anyone can message me",
    reaction_push: "Notify me about reactions to my messages"
};

/** The field of me each switch writes. */
const meFields: Record<MeKey, "show_profile_details" | "is_open_dm_allowed" | "reaction_push"> = {
    profile_details: "show_profile_details",
    open_dm: "is_open_dm_allowed",
    reaction_push: "reaction_push"
};

/**
 * Her highlight words as one matcher, by the edge rule the platform matches them by: a word stands
 * alone where neither side is a letter, a digit or an underscore, so "c++" and "pushpay.com" match
 * and "pushpays" and "café" for "caf" do not. The word itself is matched literally. The left edge
 * is captured rather than looked behind, which Safari before 16.4 cannot parse.
 *
 * @param words Her words.
 *
 * @returns The matcher, global, case ignored; null with no words.
 */
export function highlightMatcher(words: readonly string[]): RegExp | null {
    const literal = words.filter(word => word.length > 0).map(word => word.replace(/[.*+?^${}()|[\]\\]/g, "\\$&"));

    if (literal.length === 0) {
        return null;
    }

    return new RegExp(`(^|[^\\p{L}\\p{N}_])(${literal.join("|")})(?=[^\\p{L}\\p{N}_]|$)`, "giu");
}

/**
 * Her notification settings from a me, each key read alone: one missing, or in a shape this
 * client does not know, keeps its default, so one bad key never costs the rest.
 */
function readNotify(me: Record<string, unknown>): NotifySettings {
    const flag = (key: NotifyKey): boolean => typeof me[key] === "boolean" ? me[key] as boolean : notifyDefaults[key] as boolean;
    const volume = (key: NotifyKey): number => typeof me[key] === "number" ? Math.min(100, Math.max(0, me[key] as number)) : notifyDefaults[key] as number;
    const words = Array.isArray(me.highlight_words) ? me.highlight_words.filter((word): word is string => typeof word === "string") : [];

    return {
        // only Mentions only quiets a channel; a null or unknown default changes nothing
        notify_default: me.notify_default === "mentions" ? "mentions" : "all",
        highlight_words: words,
        message_sound: flag("message_sound"),
        message_volume: volume("message_volume"),
        mention_sound: flag("mention_sound"),
        mention_volume: volume("mention_volume"),
        missed_email: flag("missed_email")
    };
}

/** Her sidebar choices from a me, each read alone: one missing or unknown keeps its default. */
function readSidebar(me: Record<string, unknown>): SidebarSettings {
    return {
        sidebar_density: me.sidebar_density === "compact" ? "compact" : "comfortable",
        sidebar_unread_first: me.sidebar_unread_first === true
    };
}

const noDoorSentence = "That setting can't be changed right now.";
const leavesListSentence = "It leaves your list when you open another conversation.";

/**
 * Creates the settings.
 *
 * @param dependencies What the settings reach outside themselves.
 *
 * @returns The settings.
 */
export function createPrefs(dependencies: PrefsDependencies): Prefs {
    const state = reactive<PrefsState>({
        me: { show_profile_details: false, is_open_dm_allowed: false, reaction_push: true, busy_until: null, appear_offline: false },
        notify: { ...notifyDefaults, highlight_words: [] },
        notifyNotes: {},
        sidebar: { ...sidebarDefaults, sidebar_density: dependencies.rememberedDensity ?? sidebarDefaults.sidebar_density },
        sidebarNotes: {},
        isMeRead: false,
        isWelcomed: true,
        meNotes: {},
        ownInputAt: 0,
        rooms: {}
    }) as PrefsState;

    let isStopped = false;

    /**
     * Her sidebar choices as they now show, told to their two readers: the store, whose order Unread
     * on top is, and this device, which keeps her density for the next load's first paint.
     */
    function sidebarShown(): void {
        dependencies.channels.setUnreadFirst(state.sidebar.sidebar_unread_first);
        dependencies.rememberDensity?.(state.sidebar.sidebar_density);
    }
    const rule = createSaveRule(() => isStopped);

    // Set once the guide was left on this page: what the platform answers can no longer bring it back.
    let isGuideLeft = false;

    const status = createStatusTabs(state, rule, dependencies, () => isStopped);

    function room(channelId: string): RoomPrefs {
        return state.rooms[channelId] ??= { notes: {} };
    }

    /** A refusal in the server's own words. */
    function refusalWords(error: ChatError): FailureWords {
        return failureWords(error);
    }

    /** A refusal's note under its control, with Try again asking the same change once more where that can pass. */
    function refusalNote(failure: FailureWords, retry: () => Promise<void>): Note {
        return failureNote(failure, () => void retry());
    }

    /**
     * Saves a setting by the one save rule; a refusal is shown and said once. Chosen from a menu,
     * which closed as it was chosen, the failure notice shows it under the code given and says it
     * as it is drawn. Otherwise the change draws its note under its control, and it is said here.
     */
    async function save<T>(key: string, change: SaveChange<T>, menuCode: string | null = null): Promise<void> {
        await rule.save(key, {
            ...change,
            refused: failure => {
                if (menuCode) {
                    dependencies.notify({ code: menuCode, text: failure.alone, icon: "alert", tone: "failure", error: failure.connectionError });
                    return;
                }

                change.refused(failure);
                if (!isHeldByConnection(failure.connectionError, dependencies.connection?.())) {
                    dependencies.announce(`Not saved. ${failure.alone}`, "assertive");
                }
            }
        });
    }

    /** Tells the sidebar once nothing the person chose in a room is still being saved. */
    function settleRoom(channelId: string): void {
        if (!isStopped && !rule.isOut(`${channelId}:notify`) && !rule.isOut(`${channelId}:sidebar`)) {
            dependencies.channels.prefsSettled(channelId);
        }
    }

    /** One of a room's settings through the save rule: its level, or its star and hide, which are one. */
    async function saveRoom<T>(channelId: string, part: "notify" | "sidebar", change: SaveChange<T>, menuCode: string | null): Promise<void> {
        await save(`${channelId}:${part}`, change, menuCode);
        settleRoom(channelId);
    }

    /** A room's patch through chat_set_prefs, as the save rule asks it. */
    async function askRoom(channelId: string, patch: Record<string, boolean | string | null>): Promise<SaveOutcome> {
        const result = await dependencies.setPrefs(channelId, patch);
        return result.ok ? { isSaved: true, data: result.data } : { isSaved: false, failure: refusalWords(result.error) };
    }

    /**
     * What a star or a hide sends: the keys the choice is about, and any other the room shows
     * that is not known saved, which a change it took the place of had set. A key the person did
     * not change is left out, which the platform reads as unchanged, so this page's older reading
     * of it never undoes what another of their pages saved.
     *
     * @param choice The keys the choice is about.
     * @param shown The room's whole star and hide, as it shows them now.
     * @param saved The same as last known saved.
     *
     * @returns The patch.
     */
    function sidebarPatch(choice: RowPrefs, shown: Record<"is_favorite" | "hidden", boolean>, saved: RowPrefs): Record<string, boolean> {
        const keys = (["is_favorite", "hidden"] as const).filter(key => key in choice || shown[key] !== saved[key]);
        return Object.fromEntries(keys.map(key => [key, shown[key]]));
    }

    /** One of the person's own switches through the save rule. */
    function saveMe(key: MeKey, value: boolean, ask: () => Promise<SaveOutcome>): Promise<void> {
        const field = meFields[key];
        delete state.meNotes[key];
        return save(`me:${key}`, {
            was: state.me[field],
            value,
            show: shown => {
                state.me[field] = shown;
            },
            ask,
            refused: failure => {
                state.meNotes[key] = refusalNote(failure, () => prefs.setSwitch(key, value));
            }
        });
    }

    const prefs: Prefs = {
        state,

        savedThrough: rule.savedThrough,
        setMe: (me, asked = rule.savedThrough()) => {
            if (!me) {
                return;
            }

            const read: MeSettings = {
                show_profile_details: me.show_profile_details === true,
                is_open_dm_allowed: me.is_open_dm_allowed === true,
                reaction_push: me.reaction_push !== false,
                // a Busy with no end arrives as infinity, which her face reads as one
                busy_until: typeof me.busy_until === "string" ? me.busy_until : null,
                appear_offline: me.appear_offline === true
            };

            // A switch whose save is out keeps what the person chose; its own answer settles it.
            for (const key of Object.keys(meFields) as MeKey[]) {
                if (!rule.isOut(`me:${key}`, asked)) {
                    state.me[meFields[key]] = read[meFields[key]];
                }
            }
            // Her notification settings, each kept as she chose it while its own save is out.
            const notify = readNotify(me as Record<string, unknown>);
            for (const key of Object.keys(notify) as NotifyKey[]) {
                if (!rule.isOut(`notify:${key}`, asked)) {
                    (state.notify as Record<NotifyKey, unknown>)[key] = notify[key];
                }
            }
            // Her sidebar choices, the same way, told to the store and the device as they now stand.
            const sidebar = readSidebar(me as Record<string, unknown>);
            for (const key of Object.keys(sidebar) as SidebarKey[]) {
                if (!rule.isOut(`sidebar:${key}`, asked)) {
                    (state.sidebar as Record<SidebarKey, unknown>)[key] = sidebar[key];
                }
            }
            sidebarShown();

            // Pending status is displayed separately. Only a settled choice supersedes the read.
            if (!rule.isOut("settledStatus", asked)) {
                state.me.busy_until = read.busy_until;
                state.me.appear_offline = read.appear_offline;
                status.sidebarRead();
            }
            if (!isGuideLeft) {
                state.isWelcomed = me.is_welcomed !== false;
            }
            else if (me.is_welcomed === false) {
                // the mark did not reach the platform, or not yet; asked again it changes nothing
                void dependencies.setWelcomed?.();
            }
            // last, so what reads her choice once it is read never sees the defaults as hers
            state.isMeRead = true;
        },

        setRooms: (rows, asked = rule.savedThrough(), mentions) => {
            // What the person chose in each room whose save is out, as the rows show it now.
            const chosen = new Map<string, RowPrefs>();
            for (const row of dependencies.channels.rows) {
                const kept: RowPrefs = {};
                if (rule.isOut(`${row.channel_id}:notify`, asked)) {
                    kept.notify_mode = row.notify_mode;
                }
                if (rule.isOut(`${row.channel_id}:sidebar`, asked)) {
                    kept.is_favorite = row.is_favorite;
                    kept.hidden = row.hidden ?? false;
                }
                if (Object.keys(kept).length > 0) {
                    chosen.set(row.channel_id, kept);
                }
            }

            dependencies.channels.setSidebar(rows, mentions, chosen);
            [...chosen.keys()].forEach(settleRoom);
        },

        roomOf: (channelId: string): RoomPrefs => state.rooms[channelId] ?? { notes: {} },

        setNotifyMode: async (channelId: string, mode: NotifyMode, isFromMenu: boolean): Promise<void> => {
            const row = dependencies.channels.rowOf(channelId);
            if (isStopped || !row || row.notify_mode === mode) {
                return;
            }

            delete room(channelId).notes.notify;
            await saveRoom<string | null | undefined>(channelId, "notify", {
                was: row.notify_mode,
                value: mode,
                show: shown => dependencies.channels.applyPrefs(channelId, { notify_mode: shown }),
                ask: () => askRoom(channelId, { notify_mode: mode }),
                landed: data => {
                    // the mode the room now has for the person, its default included where it is cleared
                    const effective = (data as { channel?: { notify_mode_effective?: unknown } } | null)?.channel?.notify_mode_effective;
                    if (typeof effective === "string") {
                        dependencies.channels.applyPrefs(channelId, { notify_mode: effective });
                    }

                    // A menu closes as it chooses, so the toast says what the choice means, read
                    // aloud by the notices' host as it is drawn.
                    if (isFromMenu) {
                        dependencies.notify({ code: "notify-mode", text: notifyWords[mode].toast(row.room_kind === "channel"), icon: notifyWords[mode].icon });
                    }
                },
                refused: failure => {
                    room(channelId).notes.notify = refusalNote(failure, () => prefs.setNotifyMode(channelId, mode, false));
                }
            }, isFromMenu ? "notify-mode" : null);
        },

        setStarred: async (channelId: string, isStarred: boolean, isFromMenu: boolean): Promise<void> => {
            const row = dependencies.channels.rowOf(channelId);
            if (isStopped || !row) {
                return;
            }

            // A favorite is in the list, so starring a hidden room brings it back in the same one
            // save; asked for whatever this page shows, as another may have hidden it since.
            const isUnhiding = isStarred && row.hidden === true;
            const choice = isStarred ? { is_favorite: true, hidden: false } : { is_favorite: false };
            const notes = room(channelId).notes;
            delete notes.star;
            delete notes.hide;
            if (isUnhiding && !isFromMenu) {
                notes.star = { kind: "info", text: "Added to favorites, so it's back in your list." };
            }

            // Star and hide are one save's two halves, so they share one newest, which asks for all
            // that is shown and not yet saved: it lands that whatever an older one still out does.
            const was = { is_favorite: row.is_favorite, hidden: row.hidden ?? false };
            const value = { ...was, ...choice };
            await saveRoom<RowPrefs>(channelId, "sidebar", {
                was,
                value,
                show: shown => dependencies.channels.applyPrefs(channelId, shown),
                ask: saved => askRoom(channelId, sidebarPatch(choice, value, saved)),
                refused: failure => {
                    delete notes.hide;
                    notes.star = refusalNote(failure, () => prefs.setStarred(channelId, isStarred, false));
                }
            }, isFromMenu ? "starred" : null);
        },

        setHidden: async (channelId: string, isHidden: boolean, isFromMenu: boolean = false): Promise<void> => {
            const row = dependencies.channels.rowOf(channelId);
            if (isStopped || !row) {
                return;
            }

            // hiding a starred room takes it out of Favorites, in the same one save, as starring brings one back
            const isUnstarring = isHidden && row.is_favorite === true;
            const choice = isHidden ? { is_favorite: false, hidden: true } : { hidden: false };
            const notes = room(channelId).notes;
            delete notes.star;
            delete notes.hide;
            const isOpenHere = dependencies.channels.activeChannelId === channelId;
            if (isHidden && (!isFromMenu || isOpenHere)) {
                // what hiding means is said with the change, since the room open stays until another
                // opens; any other goes from the list as it is hidden, which says it
                const text = `${isUnstarring ? "Hidden, and taken out of Favorites." : "Hidden."} ${leavesListSentence}`;
                if (isFromMenu) {
                    dependencies.notify({ code: "hidden", text, icon: "eye-off" });
                }
                else {
                    notes.hide = { kind: "info", text };
                }
            }

            const was = { is_favorite: row.is_favorite, hidden: row.hidden ?? false };
            const value = { ...was, ...choice };
            await saveRoom<RowPrefs>(channelId, "sidebar", {
                was,
                value,
                show: shown => dependencies.channels.applyPrefs(channelId, shown),
                ask: saved => askRoom(channelId, sidebarPatch(choice, value, saved)),
                refused: failure => {
                    delete notes.star;
                    notes.hide = refusalNote(failure, () => prefs.setHidden(channelId, isHidden));
                }
            }, isFromMenu ? "hidden" : null);
        },

        setPersonSetting: async (setting: PersonSettingKey, value: boolean): Promise<void> => {
            if (isStopped) {
                return;
            }

            const door = dependencies.savePersonSetting;
            await saveMe(setting, value, async (): Promise<SaveOutcome> => {
                if (!door) {
                    return { isSaved: false, failure: finalWords(noDoorSentence) };
                }

                // Pending has saved too: Rock holds it and the platform hears of it shortly.
                const answer = await door(setting, value);
                if (answer.code === "ok") {
                    return { isSaved: true };
                }

                // Rock answering without its door, or not at all, decided nothing; the person may ask again.
                if (isDoorUndecided(answer.code)) {
                    return { isSaved: false, failure: saveFailed };
                }

                // Rock's door decided: the same value would be refused again.
                return { isSaved: false, failure: finalWords(answer.message?.trim() || noDoorSentence) };
            });
        },

        setWelcomed: (): void => {
            if (isStopped || state.isWelcomed) {
                return;
            }
            isGuideLeft = true;
            state.isWelcomed = true;
            // One that fails is asked again with the next list; nothing on the page waits for it.
            void dependencies.setWelcomed?.();
        },

        setReactionPush: async (value: boolean): Promise<void> => {
            if (isStopped) {
                return;
            }

            await saveMe("reaction_push", value, async (): Promise<SaveOutcome> => {
                const result = await dependencies.setPrefs(null, { reaction_push: value });
                return result.ok ? { isSaved: true } : { isSaved: false, failure: refusalWords(result.error) };
            });
        },

        choose: async (channelId: string | null, choice: RoomChoice): Promise<void> => {
            if (!channelId) {
                return;
            }

            const isFromMenu = choice.kind !== "hide" && choice.isFromMenu !== false;
            if (choice.kind === "notify") {
                await prefs.setNotifyMode(channelId, choice.mode, isFromMenu);
            }
            else if (choice.kind === "star") {
                const isStarred = choice.isStarred ?? !dependencies.channels.rowOf(channelId)?.is_favorite;
                await prefs.setStarred(channelId, isStarred, isFromMenu);
            }
            else {
                // only a row's menu says so, since the details' switch stands beside its own note
                await prefs.setHidden(channelId, choice.isHidden, choice.isFromMenu === true);
            }
        },

        setSwitch: (key: MeKey, value: boolean): Promise<void> => key === "reaction_push" ? prefs.setReactionPush(value) : prefs.setPersonSetting(key, value),

        setNotify: async <K extends NotifyKey>(key: K, value: NotifySettings[K]): Promise<void> => {
            if (isStopped) {
                return;
            }

            delete state.notifyNotes[key];

            await save<NotifySettings[K]>(`notify:${key}`, {
                was: state.notify[key],
                value,
                show: shown => {
                    state.notify[key] = shown;
                },
                ask: async (): Promise<SaveOutcome> => {
                    const result = await dependencies.setPrefs(null, { [key]: value });
                    return result.ok ? { isSaved: true } : { isSaved: false, failure: refusalWords(result.error) };
                },
                landed: () => {
                    // A row carries only the level it resolves to, so the rows are read again: a
                    // row still showing the old level would take All as no change and save nothing.
                    if (key === "notify_default") {
                        dependencies.reloadSidebar?.();
                    }
                },
                refused: failure => {
                    state.notifyNotes[key] = refusalNote(failure, () => prefs.setNotify(key, value));
                }
            });
        },

        setSidebarChoice: async <K extends SidebarKey>(key: K, value: SidebarSettings[K]): Promise<void> => {
            if (isStopped) {
                return;
            }

            delete state.sidebarNotes[key];

            await save<SidebarSettings[K]>(`sidebar:${key}`, {
                was: state.sidebar[key],
                value,
                show: shown => {
                    state.sidebar[key] = shown;
                    // the order is the store's and the kept density the device's: each follows the choice shown, put back included
                    sidebarShown();
                },
                ask: async (): Promise<SaveOutcome> => {
                    const result = await dependencies.setPrefs(null, { [key]: value });
                    return result.ok ? { isSaved: true } : { isSaved: false, failure: refusalWords(result.error) };
                },
                refused: failure => {
                    state.sidebarNotes[key] = refusalNote(failure, () => prefs.setSidebarChoice(key, value));
                }
            });
        },

        setStatus: status.setStatus,
        shownStatus: status.shownStatus,
        isStatusKnown: status.isStatusKnown,
        isChoicePending: status.isChoicePending,
        isStatusRetrying: status.isStatusRetrying,
        statusSaving: status.statusSaving,
        noteInput: status.noteInput,
        statusWake: status.statusWake,

        stop: (): void => {
            isStopped = true;
            rule.stop();
            status.stop();
        }
    };

    return prefs;
}
