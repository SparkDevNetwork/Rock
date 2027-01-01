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
// The shell's wiring, with every outside call stood in for. The case here is a person who opens
// channels faster than the platform answers: the channel chosen last is the one on screen, its
// topic is the one joined, it is the one remembered, and what is seen in it is saved against it,
// however the earlier opens and saves settle.
import { peoplePlace } from "../../../../src/Communication/Chat/ChatShell/composables/useDrafts.partial";
import { createChatShell, PlatformClientLike, ShellOptions } from "../../../../src/Communication/Chat/ChatShell/shell.partial";
import { arrivalTries } from "../../../../src/Communication/Chat/ChatShell/shellLive.partial";
import { churchTokenFromAction, refusalMessage, tokenPerson } from "../../../../src/Communication/Chat/ChatShell/shellSession.partial";
import { bellTopic, channelTopic, personalTopic } from "../../../../src/Communication/Chat/ChatShell/composables/useRealtimeHub.partial";
import { rememberedChannelKey, revealCeilingMs } from "../../../../src/Communication/Chat/ChatShell/pageLoad.partial";
import { computed, defineComponent, h as vueH, nextTick, ref, shallowRef, toRaw, watch, watchEffect } from "vue";
import { mount, VueWrapper } from "@vue/test-utils";
import { Frame, useFrameView } from "../../../../src/Communication/Chat/ChatShell/composables/useFrameView.partial";
import { crossingOf } from "../../../../src/Communication/Chat/ChatShell/composables/useForward.partial";
import { GifResult, HistoryPage, MentionRow, PersonRow, QuotedMessage, RoomPick, SidebarRow, TimelineMessage, UnreadMention } from "../../../../src/Communication/Chat/ChatShell/types.partial";
import { DoorResult } from "../../../../src/Communication/Chat/ChatShell/composables/useDirectMessage.partial";
import type { StatusChannel } from "../../../../src/Communication/Chat/ChatShell/composables/statusTabs.partial";
import { lockedReason, noKeySentence, sendFailure } from "../../../../src/Communication/Chat/ChatShell/composables/useSend.partial";
import { ActionNotice, quoteKey } from "../../../../src/Communication/Chat/ChatShell/composables/useMessageActions.partial";
import { messageForError } from "../../../../src/Communication/Chat/ChatShell/errors.partial";
import { typeOver, typeText } from "../messageBox";
import ChatHeader from "../../../../src/Communication/Chat/ChatShell/components/chatHeader.partial.obs";
import MessageFeed from "../../../../src/Communication/Chat/ChatShell/components/messageFeed.partial.obs";
import ErrorToast from "../../../../src/Communication/Chat/ChatShell/components/errorToast.partial.obs";
import { FakeRequest, limits as attachmentLimits, nextUpload } from "./attachmentFakes";
import { providedSession } from "./sessionShapes";
import { asOf, away, busy, createChannelFake, createLockFake, dmPreview, nothing, online, pgTime, readerPerson, serverNow, statusSaveFailures, typingRow } from "./statusShapes";

/** The shell a whole block is mounted over, and the block's own way to show a notice; see mountChat. */
let mockChat: ReturnType<typeof build> | null = null;
let mockAnnounce: ((text: string, politeness?: "polite" | "assertive") => void) | null = null;
let mockNotify: ((notice: ActionNotice) => void) | null = null;

jest.mock("@Obsidian/Utility/block", () => ({
    useConfigurationValues: () => ({ session: { personAliasGuid: "a0000007-0000-4000-8000-000000000000", personNickName: "Anna", aiState: "allowed", gate: "ok" } }),
    useInvokeBlockAction: () => jest.fn()
}));
jest.mock("../../../../src/Communication/Chat/ChatShell/browserShell.partial", () => ({
    createBrowserShellBuilder: (options: { notify: (notice: ActionNotice) => void, announce: typeof mockAnnounce }) => {
        mockNotify = options.notify;
        mockAnnounce = options.announce;
        return () => mockChat!.shell;
    }
}));

const tenant = "10000000-0000-4000-8000-000000000001";
const person = "a0000007-0000-4000-8000-000000000000";
const channelA = "c000000a-0000-4000-8000-000000000000";
const channelB = "c000000b-0000-4000-8000-000000000000";
const channelC = "c000000c-0000-4000-8000-000000000000";

// A body naming Ada, and the pieces the platform answers for it.
const mentionBody = "Hi <@a0000001-0000-4000-8000-000000000000>";
const mentionPieces = [
    { type: "text", text: "Hi " },
    { type: "mention", text: "@Ada Member", person_alias_guid: "a0000001-0000-4000-8000-000000000000" }
];

type Deferred<T> = { promise: Promise<T>, resolve: (value: T) => void, reject: (reason: unknown) => void };

/** What one token exchange answers instead of passing: a status, or a request that reaches nothing. */
type ExchangeAnswer = { status: number, retryAfter?: number, code?: string } | "unreachable";

function deferred<T>(): Deferred<T> {
    let resolve!: (value: T) => void;
    let reject!: (reason: unknown) => void;
    const promise = new Promise<T>((r, j) => {
        resolve = r;
        reject = j;
    });
    return { promise, resolve, reject };
}

async function settle(): Promise<void> {
    for (let i = 0; i < 30; i++) {
        await Promise.resolve();
    }
}

/**
 * The platform's limits as the token exchange answers them; the directory's page is a size no
 * client would choose, so only a size read from them is asked.
 */
const platformLimits = {
    dm_max_others: 8,
    dm_name_max_length: 100,
    body_max_length: 4000,
    history_page_size: 50,
    member_page_size: 50,
    mention_page_size: 30,
    thread_page_size: 30,
    directory_page_size: 45,
    people_search_size: 10,
    ...attachmentLimits
};

function page(id: number): HistoryPage {
    return {
        messages: [{ id, person_alias_guid: "a0000001-0000-4000-8000-000000000000", sender_nick_name: "Ada", message_type: "text", body: `m${id}`, created_at: "2026-09-23T10:00:00Z" }],
        read_cursor: id - 1,
        unread_count: 1,
        has_more: false
    };
}

function fakeResponse(status: number, body: unknown): Response {
    return { ok: status >= 200 && status < 300, status, headers: { get: () => null }, json: async () => body } as unknown as Response;
}

/** A topic the fake client joined, with the listeners the shell gave it. */
type LiveTopic = {
    topic: string;
    listeners: Record<string, (message: unknown) => void>;
    status: ((status: string, error?: unknown) => void) | null;
};

function build(options: {
    startDirectMessage?: (personAliasGuids: string[]) => Promise<DoorResult>,
    mentionViews?: ShellOptions["mentionViews"],
    joinChannel?: ShellOptions["joinChannel"],
    leaveChannel?: ShellOptions["leaveChannel"],
    renameConversation?: ShellOptions["renameConversation"],
    getMemberRights?: ShellOptions["getMemberRights"],
    addMembers?: ShellOptions["addMembers"],
    removeMember?: ShellOptions["removeMember"],
    isChatAdministrator?: boolean,
    aiState?: string,
    canStartDm?: boolean;
    savePersonSetting?: ShellOptions["savePersonSetting"],
    endDesktopSignIns?: ShellOptions["endDesktopSignIns"],
    areSharedChannelsFilteredByCampus?: boolean,
    push?: ShellOptions["push"],
    pushSettings?: Record<string, unknown>,
    personAliasGuid?: string,
    stored?: Record<string, string>,
    // what Rock's page said of the person; ok unless a test loads a page already refused
    gate?: string,
    // the browser's sign-in mark; none unless a test keeps things on the device
    signInMark?: ShellOptions["signInMark"],
    // the channel a link names; channel A unless a test asks for a first visit with null
    linkedChannelId?: string | null,
    // one tab's Web Locks and BroadcastChannel, which two builds of one person share as two tabs do
    locks?: ShellOptions["locks"],
    channel?: ShellOptions["channel"],
    // what the page says to a screen reader; nothing aloud unless a test listens
    announce?: ShellOptions["announce"],
    // whether a worker could run on the page; none unless a test asks
    probeWorker?: ShellOptions["probeWorker"],
    // Rock putting a person the platform does not hold yet in chat; none unless a test asks
    ensurePerson?: ShellOptions["ensurePerson"]
} = {}): {
    shell: ReturnType<typeof createChatShell>,
    history: Record<string, Deferred<Response>[]>,
    saves: Array<{ channelId: string, messageId: number, markNo: unknown, answer: Deferred<Response>, token?: string | null }>,
    joined: string[],
    removed: string[],
    stored: Record<string, string>,
    isFull: { value: boolean },
    fireBlur: () => void,
    /** Another tab wrote this key of the device's storage. */
    fireStorage: (key: string) => void,
    fireOnline: () => void,
    fireOffline: () => void,
    fireShown: () => void,
    topics: LiveTopic[],
    counts: { mints: number, clients: number, setAuths: number, bootstraps: number, heartbeats: number },
    realtimeOptions: Array<Record<string, unknown>>,
    mintGate: { value: string },
    bootstrap: { value: unknown },
    pageDocument: { visibilityState: string, title: string },
    sent: Array<{ channelId: string, body: string, args: Record<string, unknown> }>,
    sendTokens: string[],
    tokenPerson: { value: string | null },
    reloads: { count: number },
    heldSends: { value: Deferred<void>[] | null },
    heldBootstraps: { value: Deferred<Response>[] | null },
    heldFacts: Record<string, Deferred<Response>>,
    channelReads: string[],
    channelFacts: Record<string, unknown>,
    directoryCalls: Array<Record<string, unknown>>,
    sendRefusals: { value: Array<{ status: number, body: unknown }> },
    personCalls: Array<Record<string, unknown>>,
    personAnswer: { value: { status: number, body: unknown } },
    foundDm: { value: string | null | Error },
    historyCalls: Array<Record<string, unknown>>,
    prefsCalls: Array<Record<string, unknown>>,
    prefsAnswer: { value: { status: number, body: unknown } },
    deviceCalls: Array<{ name: string, body: Record<string, unknown> }>,
    emojiCalls: Array<Record<string, unknown>>,
    deviceAnswer: { value: { status: number, body: unknown } },
    exchangeSettings: { value: Record<string, unknown> },
    heldExchange: { value: Deferred<void> | null },
    exchangeAnswers: { value: ExchangeAnswer[] },
    exchangeTimes: number[],
    exchangeSignals: Array<AbortSignal | null>,
    exchangeBodies: Array<Record<string, unknown> | null>,
    exchangeHeaders: Array<Record<string, string>>,
    exchangePresence: { value: ((watched: string[]) => Record<string, unknown>) | null },
    exchangeRead: { value: (() => void) | null },
    statusCalls: Array<{ body: Record<string, unknown>, keepalive: boolean }>,
    statusAnswer: { value: { status: number, body: unknown } },
    statusAnswers: { value: Array<{ status: number, body: unknown }> },
    toasts: Array<{ code: string, text: string, tone?: string }>,
    notices: ActionNotice[],
    bootstrapCalls: Array<Record<string, unknown>>,
    marks: string[],
    heldMint: { value: Deferred<void> | null },
    serverAheadSeconds: { value: number },
    exchangeDelayMs: { value: number },
    memberCalls: Array<Record<string, unknown>>,
    begins: Array<Record<string, unknown>>,
    uploads: FakeRequest[],
    blockCalls: Array<{ name: string, body: Record<string, unknown> }>,
    blocksAnswer: { value: unknown },
    listCalls: Array<{ name: string, body: Record<string, unknown> }>,
    listAnswers: Record<string, unknown>,
    probes: Array<{ url: string, method: string }>,
    isRockReached: { value: boolean },
    bootstrapRefusal: { value: { status: number, body: unknown } | null }
} {
    // Every request to the church's own Rock asking whether it answers at all, and whether it
    // does: by default it does not, as when the network is down, which is how a call here most
    // often fails to reach the platform.
    const probes: Array<{ url: string, method: string }> = [];
    const isRockReached = { value: false };
    // Set, every sidebar read is answered with this refusal: a failure answered with one of our
    // codes, which is the list's own to tell, unlike one the connection may have caused.
    const bootstrapRefusal: { value: { status: number, body: unknown } | null } = { value: null };
    // Each call a test names here, as a thread page, the threads list or the mentions inbox, is
    // answered at once by its answer as it stands when asked; any other waits as a save does.
    const listCalls: Array<{ name: string, body: Record<string, unknown> }> = [];
    const listAnswers: Record<string, unknown> = {};
    // Every block, unblock and list read, each answered with the list as it stands.
    const blockCalls: Array<{ name: string, body: Record<string, unknown> }> = [];
    // Every problem report, answered with nothing as the platform answers it.
    const reports: Array<Record<string, unknown>> = [];
    const blocksAnswer: { value: unknown } = { value: { people: [], blocked_aliases: [] } };
    // Every typing signal sent, each passed.
    const typingCalls: Array<{ body: Record<string, unknown>, headers: Record<string, string> }> = [];
    // Every attachment begun, and every upload to Storage, each answered by the test.
    const begins: Array<Record<string, unknown>> = [];
    const uploads: FakeRequest[] = [];
    const topics: LiveTopic[] = [];
    const counts = { mints: 0, clients: 0, setAuths: 0, bootstraps: 0, heartbeats: 0 };
    // the options each platform client was made with
    const realtimeOptions: Array<Record<string, unknown>> = [];
    const mintGate = { value: "ok" };
    const bootstrap: { value: unknown } = { value: [] };
    const history: Record<string, Deferred<Response>[]> = {};
    const saves: Array<{ channelId: string, messageId: number, markNo: unknown, answer: Deferred<Response>, token?: string | null }> = [];
    const joined: string[] = [];
    const removed: string[] = [];
    const stored: Record<string, string> = options.stored ?? {};
    /** Set to true, the device's storage takes nothing more. */
    const isFull = { value: false };
    const sent: Array<{ channelId: string, body: string, args: Record<string, unknown> }> = [];
    /** The token each of those went under, in the same order. */
    const sendTokens: string[] = [];
    // The person the platform token names; null hands out a token that is not a JWT.
    const tokenPerson: { value: string | null } = { value: null };
    const reloads = { count: 0 };
    // Set to a list, each send waits for the test to answer it, in the order they were sent.
    const heldSends: { value: Deferred<void>[] | null } = { value: null };
    // Set to a list, each sidebar read waits for the test to answer it, in the order they were asked.
    const heldBootstraps: { value: Deferred<Response>[] | null } = { value: null };
    // A room listed here has its chat_get_channel answer wait for the test.
    const heldFacts: Record<string, Deferred<Response>> = {};
    // Each room's chat_get_channel answer by id; a room not listed answers as one the reader is in.
    const channelReads: string[] = [];
    const channelFacts: Record<string, unknown> = {};
    const directoryCalls: Array<Record<string, unknown>> = [];
    // Refusals the next sends answer, in order, before the sends that post.
    const sendRefusals: { value: Array<{ status: number, body: unknown }> } = { value: [] };
    // What chat_get_person answers next, and every call it was asked.
    const personCalls: Array<Record<string, unknown>> = [];
    const personAnswer: { value: { status: number, body: unknown } } = { value: { status: 200, body: null } };
    // The conversation chat_find_dm answers for any people, none by default, an error a fetch that
    // never reached the platform; and every history read asked.
    const foundDm: { value: string | null | Error } = { value: null };
    const historyCalls: Array<Record<string, unknown>> = [];
    // Every chat_set_prefs asked, and what it answers next.
    const prefsCalls: Array<Record<string, unknown>> = [];
    const prefsAnswer: { value: { status: number, body: unknown } } = { value: { status: 200, body: { channel: null, me: {} } } };
    // Every device register and unregister asked, and what an unregister answers.
    const deviceCalls: Array<{ name: string, body: Record<string, unknown> }> = [];
    const emojiCalls: Array<Record<string, unknown>> = [];
    const deviceAnswer: { value: { status: number, body: unknown } } = { value: { status: 200, body: {} } };
    const exchangeSettings = { value: { limits: platformLimits, ...(options.pushSettings ? { push: options.pushSettings } : {}) } as Record<string, unknown> };
    const heldExchange: { value: Deferred<void> | null } = { value: null };
    // What the token exchanges answer before they pass, in order, and when each was asked.
    const exchangeAnswers: { value: ExchangeAnswer[] } = { value: [] };
    const exchangeTimes: number[] = [];
    // The signal each exchange's request was handed, which a try given up aborts.
    const exchangeSignals: Array<AbortSignal | null> = [];
    // The body each exchange carried, null for none, and its headers.
    const exchangeBodies: Array<Record<string, unknown> | null> = [];
    const exchangeHeaders: Array<Record<string, string>> = [];
    // What an exchange that named people answers, as the status read does in time: by default one
    // decision time telling none of them anything; null answers with no presence, as when the read
    // did not answer in time.
    const exchangePresence: { value: ((watched: string[]) => Record<string, unknown>) | null } = {
        value: () => ({ as_of: Date.now() * 1000, told: {} })
    };
    // Run as an exchange's answer is read, after its request has answered.
    const exchangeRead: { value: (() => void) | null } = { value: null };
    // Every chat_set_status asked, and whether it was to survive the page closing.
    const statusCalls: Array<{ body: Record<string, unknown>, keepalive: boolean }> = [];
    const statusAnswer: { value: { status: number, body: unknown } } = { value: { status: 200, body: { client: "leave" } } };
    // What the next status calls answer, in order, before the one fixed answer above.
    const statusAnswers: { value: Array<{ status: number, body: unknown }> } = { value: [] };
    // Every notice the page raised.
    // each toast's code and words, and its tone where it has one
    const toasts: Array<{ code: string, text: string, tone?: string }> = [];
    // and each whole, for a test that draws them as the block does
    const notices: ActionNotice[] = [];
    const bootstrapCalls: Array<Record<string, unknown>> = [];
    const marks: string[] = [];
    // Set, the next mint waits for the test to let it answer.
    const heldMint: { value: Deferred<void> | null } = { value: null };
    // How far the platform's clock runs ahead of the page's as it mints a token, in seconds, which
    // the token's mint time carries.
    const serverAheadSeconds = { value: 0 };
    // Set, each exchange's request takes this long to answer, so the person's input can land while one is out.
    const exchangeDelayMs = { value: 0 };
    // Every roster page asked; each answers with nobody.
    const memberCalls: Array<Record<string, unknown>> = [];
    const windowListeners: Record<string, Array<(event?: unknown) => void>> = {};
    const documentListeners: Record<string, Array<() => void>> = {};
    const pageDocument = {
        visibilityState: "visible", hasFocus: () => true,
        // Rock's own title for the page, which the shell counts what waits in while hidden
        title: "Chat | Rock",
        addEventListener: (type: string, listener: () => void) => (documentListeners[type] ??= []).push(listener),
        removeEventListener: (type: string, listener: () => void) => {
            documentListeners[type] = (documentListeners[type] ?? []).filter(l => l !== listener);
        }
    };

    const client: PlatformClientLike = {
        realtime: {
            setAuth: async () => {
                counts.setAuths++;
            },
            sendHeartbeat: () => {
                counts.heartbeats++;
            }
        },
        channel: (topic) => {
            joined.push(topic);
            const live: LiveTopic = { topic, listeners: {}, status: null };
            topics.push(live);
            const channel = {
                topic,
                rejoinTimer: { timerCalc: () => 1000 },
                on: (type: string, filter: { event?: string }, callback: (message: unknown) => void) => {
                    live.listeners[type] = callback;
                    live.listeners[`${type} ${filter.event}`] = callback;
                    return channel;
                },
                subscribe: (callback: (status: string, error?: unknown) => void) => {
                    live.status = callback;
                    return channel;
                }
            };
            return channel as never;
        },
        removeChannel: async (channel) => {
            removed.push((channel as unknown as { topic: string }).topic);
            return "ok";
        }
    };

    const shell = createChatShell({
        session: { gate: options.gate ?? "ok", projectUrl: "http://platform", publishableKey: "k", tenantId: tenant, personAliasGuid: options.personAliasGuid ?? person, isChatAdministrator: options.isChatAdministrator, aiState: options.aiState, canStartDm: options.canStartDm },
        linkedChannelId: options.linkedChannelId === undefined ? channelA : options.linkedChannelId,
        mintChurchToken: async () => {
            await heldMint.value?.promise;
            counts.mints++;
            const isOk = mintGate.value === "ok";
            return { isSuccess: true, statusCode: 200, data: { gate: mintGate.value, churchToken: isOk ? `church-${counts.mints}` : null } };
        },
        createPlatformClient: (_url, _key, _token, realtime) => {
            counts.clients++;
            realtimeOptions.push(realtime as unknown as Record<string, unknown>);
            return client;
        },
        probeWorker: options.probeWorker,
        fetch: async (url, init) => {
            if (url.endsWith("/functions/v1/token-exchange")) {
                exchangeTimes.push(Date.now());
                exchangeSignals.push(init.signal ?? null);
                const sentBody = typeof init.body === "string" ? JSON.parse(init.body) as Record<string, unknown> : null;
                exchangeBodies.push(sentBody);
                exchangeHeaders.push({ ...init.headers as Record<string, string> });
                if (exchangeDelayMs.value > 0) {
                    await new Promise(resolve => setTimeout(resolve, exchangeDelayMs.value));
                }
                const held = heldExchange.value;
                if (held) {
                    // a request waiting on the network gives up when it is aborted, as fetch does
                    await new Promise<void>((resolve, reject) => {
                        void held.promise.then(resolve);
                        init.signal?.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError")));
                    });
                }
                const failure = exchangeAnswers.value.shift();
                if (failure === "unreachable") {
                    throw new TypeError("Failed to fetch");
                }
                if (failure) {
                    return {
                        ok: false,
                        status: failure.status,
                        headers: { get: (name: string) => name.toLowerCase() === "retry-after" && failure.retryAfter !== undefined ? String(failure.retryAfter) : null },
                        json: async () => ({ error: { code: failure.code ?? "rpc.unavailable" } })
                    } as unknown as Response;
                }
                const watched = Array.isArray(sentBody?.watched) ? sentBody.watched as string[] : null;
                const presence = watched && exchangePresence.value ? { presence: exchangePresence.value(watched) } : {};
                const answer = { access_token: tokenFor(tokenPerson.value, serverAheadSeconds.value), expires_in: 300, settings: exchangeSettings.value, ...presence };
                return {
                    ...fakeResponse(200, answer),
                    json: async () => {
                        exchangeRead.value?.();
                        return answer;
                    }
                } as unknown as Response;
            }
            if (url.endsWith("/Obsidian/Blocks/Communication/Chat/chatShell.obs.js")) {
                probes.push({ url, method: init.method ?? "GET" });
                if (!isRockReached.value) {
                    throw new TypeError("Failed to fetch");
                }
                return fakeResponse(200, null);
            }
            const body = JSON.parse(init.body as string);
            if (url.endsWith("/rest/v1/rpc/chat_report_problem")) {
                reports.push(body);
                return fakeResponse(200, null);
            }
            if (url.endsWith("/rest/v1/rpc/chat_attachment_begin")) {
                begins.push(body);
                return fakeResponse(200, (body.p_files as unknown[]).map(() => nextUpload()));
            }
            const blockCall = ["chat_list_blocks", "chat_block_person", "chat_unblock_person"].find(name => url.endsWith(`/rest/v1/rpc/${name}`));
            if (blockCall) {
                blockCalls.push({ name: blockCall, body });
                if (blocksAnswer.value instanceof Error) {
                    throw blocksAnswer.value;
                }
                return fakeResponse(200, blocksAnswer.value);
            }
            const listCall = Object.keys(listAnswers).find(name => url.endsWith(`/rest/v1/rpc/${name}`));
            if (listCall) {
                listCalls.push({ name: listCall, body });
                // an answer a test gives as a function is asked of it, and may wait for the test or be a refusal
                const given = listAnswers[listCall];
                const answer = typeof given === "function" ? await given(body) : given;
                return typeof answer?.json === "function" ? answer : fakeResponse(200, answer);
            }
            if (url.endsWith("/functions/v1/chat-typing")) {
                typingCalls.push({ body, headers: init.headers as Record<string, string> });
                return fakeResponse(200, { sent: true });
            }
            if (url.endsWith("/rest/v1/rpc/chat_register_device")) {
                deviceCalls.push({ name: "chat_register_device", body });
                return fakeResponse(deviceAnswer.value.status, deviceAnswer.value.body);
            }
            if (url.endsWith("/rest/v1/rpc/chat_unregister_device")) {
                deviceCalls.push({ name: "chat_unregister_device", body });
                return fakeResponse(deviceAnswer.value.status, deviceAnswer.value.body);
            }
            // Every platform call is a POST through the shell's one call path.
            if (url.endsWith("/rest/v1/rpc/chat_set_status")) {
                statusCalls.push({ body, keepalive: init.keepalive === true });
                const next = statusAnswers.value.shift() ?? statusAnswer.value;
                return fakeResponse(next.status, next.body);
            }
            if (url.endsWith("/rest/v1/rpc/chat_get_bootstrap")) {
                counts.bootstraps++;
                bootstrapCalls.push(body);
                // an error here is a fetch that never reached the platform, as when offline
                if (bootstrap.value instanceof Error) {
                    throw bootstrap.value;
                }
                if (bootstrapRefusal.value) {
                    return fakeResponse(bootstrapRefusal.value.status, bootstrapRefusal.value.body);
                }
                if (heldBootstraps.value) {
                    const answer = deferred<Response>();
                    heldBootstraps.value.push(answer);
                    return answer.promise;
                }
                return fakeResponse(200, bootstrap.value);
            }
            if (url.endsWith("/rest/v1/rpc/chat_get_history")) {
                historyCalls.push(body);
                const pending = deferred<Response>();
                (history[body.p_channel_id as string] ??= []).push(pending);
                return pending.promise;
            }
            if (url.endsWith("/rest/v1/rpc/chat_find_dm")) {
                if (foundDm.value instanceof Error) {
                    throw foundDm.value;
                }
                return fakeResponse(200, { channel_id: foundDm.value });
            }
            if (url.endsWith("/rest/v1/rpc/chat_get_channel")) {
                channelReads.push(body.p_channel_id);
                if (heldFacts[body.p_channel_id]) {
                    return heldFacts[body.p_channel_id].promise;
                }
                return fakeResponse(200, channelFacts[body.p_channel_id] ?? memberFacts(body.p_channel_id));
            }
            if (url.endsWith("/rest/v1/rpc/chat_list_members")) {
                memberCalls.push(body);
                return fakeResponse(200, { members: [] });
            }
            if (url.endsWith("/rest/v1/rpc/chat_list_directory")) {
                directoryCalls.push(body);
                return fakeResponse(200, { channels: [], total: 0 });
            }
            if (url.endsWith("/rest/v1/rpc/chat_set_prefs")) {
                prefsCalls.push(body);
                return fakeResponse(prefsAnswer.value.status, prefsAnswer.value.body);
            }
            if (url.endsWith("/rest/v1/rpc/chat_list_emojis")) {
                emojiCalls.push(body);
                return fakeResponse(200, { emojis: [] });
            }
            if (url.endsWith("/rest/v1/rpc/chat_get_person")) {
                personCalls.push(body);
                return fakeResponse(personAnswer.value.status, personAnswer.value.body);
            }
            // the platform's send of a message an AI prepared is the ordinary one behind its check
            if (url.endsWith("/rest/v1/rpc/chat_send_message") || url.endsWith("/rest/v1/rpc/chat_ai_send_message")) {
                sent.push({ channelId: body.p_channel_id, body: body.p_body, args: body });
                sendTokens.push((init.headers as Record<string, string>)["Authorization"]);
                const refusal = sendRefusals.value.shift();
                const id = 900 + sent.length;
                if (heldSends.value) {
                    const answer = deferred<void>();
                    heldSends.value.push(answer);
                    await answer.promise;
                }
                if (refusal) {
                    return fakeResponse(refusal.status, refusal.body);
                }
                // chat_send_message's answer: a body naming Ada carries her mention piece, as the
                // platform builds it; a person's send never carries blocks
                return fakeResponse(200, {
                    id,
                    created_at: "2026-10-06T10:00:00Z",
                    notice: null,
                    pieces: body.p_body === mentionBody ? mentionPieces : null,
                    blocks: null
                });
            }
            const answer = deferred<Response>();
            const token = (init.headers as Record<string, string> | undefined)?.["Authorization"] ?? null;
            saves.push({ channelId: body.p_channel_id, messageId: body.p_message_id, markNo: body.p_mark_no, answer, token });
            return answer.promise;
        },
        storage: {
            get length(): number {
                return Object.keys(stored).length;
            },
            key: index => Object.keys(stored)[index] ?? null,
            getItem: k => stored[k] ?? null,
            setItem: (k, v) => {
                if (isFull.value) {
                    throw new Error("Full");
                }
                stored[k] = v;
            },
            removeItem: k => delete stored[k]
        },
        pageTargets: {
            document: pageDocument,
            window: {
                // a page of its own, inside no other
                get top(): unknown {
                    return this;
                },
                addEventListener: (type, listener) => (windowListeners[type] ??= []).push(listener),
                removeEventListener: (type, listener) => {
                    windowListeners[type] = (windowListeners[type] ?? []).filter(l => l !== listener);
                }
            }
        },
        mark: name => marks.push(name),
        signInMark: options.signInMark,
        startDirectMessage: options.startDirectMessage,
        joinChannel: options.joinChannel,
        leaveChannel: options.leaveChannel,
        renameConversation: options.renameConversation,
        getMemberRights: options.getMemberRights,
        addMembers: options.addMembers,
        removeMember: options.removeMember,
        savePersonSetting: options.savePersonSetting,
        ensurePerson: options.ensurePerson,
        endDesktopSignIns: options.endDesktopSignIns,
        push: options.push,
        areSharedChannelsFilteredByCampus: options.areSharedChannelsFilteredByCampus,
        mentionViews: options.mentionViews,
        locks: options.locks,
        channel: options.channel,
        announce: options.announce,
        notify: notice => {
            toasts.push({ code: notice.code, text: notice.text, tone: (notice as { tone?: string }).tone });
            notices.push(notice);
            mockNotify?.(notice);
        },
        reloadPage: () => {
            reloads.count++;
        },
        newUploadRequest: () => {
            const request = new FakeRequest();
            uploads.push(request);
            return request as unknown as XMLHttpRequest;
        }
    });

    return {
        shell, history, saves, joined, removed, stored, isFull, topics, counts, realtimeOptions, mintGate, bootstrap, pageDocument, sent, sendTokens, tokenPerson, reloads, heldSends, heldBootstraps, heldFacts,
        channelReads, channelFacts, directoryCalls, sendRefusals, personCalls, personAnswer, foundDm, historyCalls, prefsCalls, prefsAnswer, deviceCalls, emojiCalls, deviceAnswer, exchangeSettings, heldExchange, exchangeAnswers, exchangeTimes, exchangeSignals, exchangeBodies, exchangeHeaders, exchangePresence, exchangeRead, statusCalls, statusAnswer, statusAnswers, toasts, notices, bootstrapCalls, marks, heldMint, serverAheadSeconds, exchangeDelayMs, memberCalls, begins, uploads, blockCalls, blocksAnswer, listCalls, listAnswers, reports, typingCalls, probes, isRockReached, bootstrapRefusal,
        fireBlur: () => (windowListeners["blur"] ?? []).forEach(l => l()),
        fireStorage: (key: string) => (windowListeners["storage"] ?? []).forEach(l => l({ key, newValue: stored[key] ?? null })),
        fireOnline: () => (windowListeners["online"] ?? []).forEach(l => l()),
        fireOffline: () => (windowListeners["offline"] ?? []).forEach(l => l()),
        fireShown: () => (documentListeners["visibilitychange"] ?? []).forEach(l => l()),
        firePageHide: (persisted = false) => (windowListeners["pagehide"] ?? []).forEach(l => l({ persisted })),
        firePageShow: (persisted: boolean) => (windowListeners["pageshow"] ?? []).forEach(l => l({ persisted })),
        fireInput: (type = "keydown") => (windowListeners[type] ?? []).forEach(l => l({}))
    };
}

/** chat_get_channel's answer for a room the reader is in, in its exact shape. */
function memberFacts(channelId: string, extra: Record<string, unknown> = {}): Record<string, unknown> {
    return {
        channel_id: channelId,
        name: "Room",
        icon_url: null,
        channel_type: "shared",
        is_member: true,
        can_post: true,
        can_post_code: null,
        can_post_reason: null,
        max_length: 4000,
        can_leave: true,
        description: null,
        group_type_name: "Small Group",
        campus_id: null,
        is_public: false,
        member_count: 12,
        leaders: [],
        faces: [],
        people: [],
        ...extra
    };
}

/** A platform token naming a person in its subject and minted now by a clock some seconds ahead of the page's, as the token exchange signs one; unsigned here. */
function tokenFor(personAliasGuid: string | null, aheadSeconds = 0): string {
    if (personAliasGuid === null) {
        return "platform";
    }
    const part = (value: unknown): string => Buffer.from(JSON.stringify(value)).toString("base64url");
    return `${part({ alg: "ES256" })}.${part({ sub: personAliasGuid, tid: tenant, iat: Math.floor(Date.now() / 1000) + aheadSeconds })}.signature`;
}

/** Answers the oldest pending history call for a channel. */
function answerHistory(h: ReturnType<typeof build>, channelId: string, id: number): void {
    const pending = h.history[channelId]?.shift();
    if (!pending) {
        throw new Error(`no history call pending for ${channelId}`);
    }
    pending.resolve(fakeResponse(200, page(id)));
}

describe("churchTokenFromAction", () => {
    test("an ended Rock sign-in is a refusal", () => {
        expect(churchTokenFromAction({ isSuccess: false, statusCode: 401 })).toEqual({ gate: "sign_in_required", churchToken: null });
    });

    test("a Rock that refused the action is a refusal, not an outage", () => {
        expect(churchTokenFromAction({ isSuccess: false, statusCode: 403 })).toEqual({ gate: "gate_unavailable", churchToken: null });
    });

    test.each([0, 429, 500, 503])("a Rock that could not answer (%p) is only unreachable", status => {
        expect(churchTokenFromAction({ isSuccess: false, statusCode: status })).toEqual({ gate: "gate_unavailable", churchToken: null, isUnreachable: true });
    });

    test("a token Rock signed passes through", () => {
        expect(churchTokenFromAction({ isSuccess: true, statusCode: 200, data: { gate: "ok", churchToken: "t" } })).toEqual({ gate: "ok", churchToken: "t" });
    });
});

describe("refusalMessage", () => {
    test("a platform that could not start chat is not blamed on the person's account", () => {
        expect(refusalMessage("failed", "ok")).toBe(refusalMessage("refused", "gate_unavailable"));
    });

    test("a refused gate is told by its gate", () => {
        expect(refusalMessage("refused", "age_restricted")).toBe("Chat is not available at your age.");
    });
});

describe("createChatShell", () => {
    test("the channel chosen last stays open, however the earlier opens and saves settle", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;

        // A is open and something new was seen in it, so leaving A saves.
        h.shell.seen(10);
        const toB = h.shell.selectChannel(channelB);
        const toC = h.shell.selectChannel(channelC);
        await settle();

        // C's history returns, then B's, then A's save.
        answerHistory(h, channelC, 30);
        await settle();
        if (h.history[channelB]?.length) {
            answerHistory(h, channelB, 20);
        }
        await settle();
        h.saves.forEach(s => s.answer.resolve(fakeResponse(200, { read_cursor: s.messageId, last_message_id: s.messageId })));
        await Promise.all([toB, toC]);
        await settle();

        expect(h.shell.state.activeChannelId).toBe(channelC);
        expect(h.joined[h.joined.length - 1]).toBe(channelTopic(tenant, channelC));
        expect(h.removed).not.toContain(channelTopic(tenant, channelC));
        // the remembered channel, and its look beside it
        expect(h.stored[rememberedChannelKey(tenant, person)]).toBe(channelC);
        expect(Object.keys(h.stored).sort()).toEqual([rememberedChannelKey(tenant, person), `${rememberedChannelKey(tenant, person)}:kind`]);
    });

    test("selecting a channel still opening waits for that open, asking nothing again", async () => {
        const h = await started();

        const toB = h.shell.selectChannel(channelB);
        await settle();
        let isAgainDone = false;
        const toBAgain = h.shell.selectChannel(channelB).then(() => isAgainDone = true);
        await settle();

        expect(isAgainDone).toBe(false);
        expect(h.history[channelB]).toHaveLength(1);

        answerHistory(h, channelB, 20);
        await Promise.all([toB, toBAgain]);

        expect(isAgainDone).toBe(true);
        expect(h.shell.timelines.state(channelB).messages.map(m => m.id)).toEqual([20]);
    });

    test("what is seen in the channel on screen is saved against that channel", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        h.shell.seen(10);

        const toB = h.shell.selectChannel(channelB);
        await settle();
        // A's history, fetched again late, must not take the tracker back to A.
        const toA = h.shell.selectChannel(channelA);
        const toBAgain = h.shell.selectChannel(channelB);
        await settle();
        while (h.history[channelB]?.length) {
            answerHistory(h, channelB, 20);
            await settle();
        }
        while (h.history[channelA]?.length) {
            answerHistory(h, channelA, 10);
            await settle();
        }
        h.saves.forEach(s => s.answer.resolve(fakeResponse(200, { read_cursor: s.messageId, last_message_id: s.messageId })));
        await Promise.all([toB, toA, toBAgain]);
        await settle();
        const before = h.saves.length;

        h.shell.seen(20);
        h.fireBlur();
        await settle();

        expect(h.shell.state.activeChannelId).toBe(channelB);
        expect(h.saves.slice(before).map(s => `${s.channelId}:${s.messageId}`)).toEqual([`${channelB}:20`]);
    });

    // A window far back is drawn without the messages between the read position and it, so a
    // row seen there must not mark that gap read; the live timeline's rows, once drawn again, still save.
    test("a row seen in a window above an unread gap saves nothing, and the live newest still saves", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(10), read_cursor: 1, unread_count: 9 }));
        await starting;
        await settle();

        const opening = h.shell.timelines.openWindow(channelA, 5);
        await settle();
        h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(5), has_more: true }));
        h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(6), has_more: true }));
        expect(await opening).toBe("held");
        const before = h.saves.length;

        h.shell.seen(6);
        h.fireBlur();
        await settle();
        expect(h.saves.slice(before)).toEqual([]);

        // back at the newest, as Jump to latest leaves the window
        h.shell.timelines.closeWindow(channelA);
        h.shell.seen(10);
        h.fireBlur();
        await settle();
        expect(h.saves.slice(before).map(s => `${s.channelId}:${s.messageId}`)).toEqual([`${channelA}:10`]);
    });

    // The rows between the read position and where a jump puts the person were never on screen.
    test("a jump reads nothing it went over, in the newest page and in a window that reaches the position; the newest seen reads all", async () => {
        const held = (ids: number[], fields: Record<string, unknown>): Record<string, unknown> => ({ ...page(ids[0]), messages: ids.flatMap(id => page(id).messages), ...fields });
        const h = build();
        const starting = h.shell.start();
        await settle();
        h.history[channelA].shift()?.resolve(fakeResponse(200, held([20, 21, 22, 23, 24], { read_cursor: 5, unread_count: 15, has_more: true })));
        await starting;
        await settle();
        const before = h.saves.length;
        const saved = async (): Promise<string[]> => {
            h.fireBlur();
            await settle();
            return h.saves.slice(before).map(s => `${s.channelId}:${s.messageId}`);
        };

        h.shell.jumped();
        h.shell.seen(22);
        expect(await saved()).toEqual([]);

        const opening = h.shell.timelines.openWindow(channelA, 8);
        await settle();
        h.history[channelA].shift()?.resolve(fakeResponse(200, held([4, 5, 6, 7, 8], { has_more: true })));
        h.history[channelA].shift()?.resolve(fakeResponse(200, held([9, 10], { has_more: true })));
        expect(await opening).toBe("held");
        h.shell.jumped();
        h.shell.seen(8);
        expect(await saved()).toEqual([]);

        // on from the first unread, then to the end of the window, which is not the newest
        h.shell.seen(6);
        h.shell.seen(10);
        expect(await saved()).toEqual([`${channelA}:6`]);

        h.shell.timelines.closeWindow(channelA);
        h.shell.seen(24);
        expect(await saved()).toEqual([`${channelA}:6`, `${channelA}:24`]);
    });

    test("after a jump, a message marked unread and the room chosen again count only what is seen anew", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(6), messages: [6, 7, 8, 9, 10, 11, 12].flatMap(id => page(id).messages), read_cursor: 5, unread_count: 7 }));
        await starting;
        await settle();
        const before = h.saves.length;
        h.shell.jumped();
        [6, 7, 8, 9, 10, 11].forEach(id => h.shell.seen(id));
        h.listAnswers.chat_mark_unread = { read_cursor: 6, last_message_id: 12, first_unread_id: 7, unread_count: 6, is_marked_unread: true, mark_no: 1 };
        await h.shell.messageActions.markUnread(channelA, h.shell.timelines.state(channelA).messages[1]);
        await settle();
        void h.shell.selectChannel(channelA);
        await settle();
        [7, 8].forEach(id => h.shell.seen(id));
        h.fireBlur();
        await settle();

        expect(h.saves.slice(before).map(s => s.messageId)).toEqual([8]);
    });

    // What arrives while a window far back shows is neither drawn nor saved, so the sidebar must
    // not read it as read: the row is bold with its mention once the person leaves.
    describe("what arrives while a window far back shows", () => {
        function sidebarRow(channelId: string): Partial<SidebarRow> {
            return { channel_id: channelId, name: channelId, room_kind: "channel", is_member: true, is_unread: false, mention_count: 0, all_mention_count: 0, read_cursor: 10, last_message_id: 10 };
        }

        async function inWindow(): Promise<{ h: ReturnType<typeof build>, opening: Promise<string> }> {
            const h = build();
            h.bootstrap.value = { channels: [sidebarRow(channelA), sidebarRow(channelB)] };
            const starting = h.shell.start();
            await settle();
            answerHistory(h, channelA, 10);
            await starting;
            await settle();

            const opening = h.shell.timelines.openWindow(channelA, 5);
            await settle();
            return { h, opening };
        }

        async function leaveForB(h: ReturnType<typeof build>): Promise<void> {
            const toB = h.shell.selectChannel(channelB);
            await settle();
            answerHistory(h, channelB, 20);
            await toB;
            await settle();
        }

        test("leaves the row unread with its mention counted, bold with its badge after leaving", async () => {
            const { h, opening } = await inWindow();
            await holdWindow(h, opening);

            personal(h, "channel.unread", { channel_id: channelA, message_id: 11, id: "5e0000b1-0000-4000-8000-000000000000" });
            personal(h, "channel.mention", { channel_id: channelA, message_id: 11, parent_id: null, in_channel: true, all: false });
            await settle();
            expect(h.shell.appBadge()).toBe(0);
            // the open room's row is drawn plain while it is open, window or not: no visit hold
            expect(h.shell.isReadHeld(channelA)).toBe(false);
            await leaveForB(h);

            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ is_unread: true, mention_count: 1 }));
            // the app's icon counts the mention once the room is no longer the one on screen
            expect(h.shell.appBadge()).toBe(1);
        });

        // The feed is not drawn until the window holds its message, so an arrival while the open
        // is on its way is no more seen than one after it.
        test("counts an arrival while the window's open is still on its way", async () => {
            const { h, opening } = await inWindow();

            personal(h, "channel.unread", { channel_id: channelA, message_id: 11, id: "5e0000b2-0000-4000-8000-000000000000" });
            personal(h, "channel.mention", { channel_id: channelA, message_id: 11, parent_id: null, in_channel: true, all: false });
            await settle();
            await holdWindow(h, opening);
            await leaveForB(h);

            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ is_unread: true, mention_count: 1 }));
        });

        test("reads what arrives as before once the window is left for the newest and the arrival is seen", async () => {
            const { h, opening } = await inWindow();
            await holdWindow(h, opening);
            h.shell.timelines.closeWindow(channelA);

            personal(h, "channel.mention", { channel_id: channelA, message_id: 11, parent_id: null, in_channel: true, all: false });
            await settle();
            h.shell.seen(11);
            await settle();

            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ mention_count: 0 }));
        });

        test("a link to the room beneath a full view uncovers its message, while a background read leaves the view alone", async () => {
            const h = await started();
            const { host, frame } = mountFrame(h);
            void frame.openMainView("newdm");
            await h.shell.reloadChannel(channelA);
            await settle();
            expect(frame.mainView.value).toBe("newdm");

            frame.openPlace(channelA, null, 10);
            await settle();
            expect(frame.mainView.value).toBeNull();
            expect(frame.landingMessageId.value).toBe(10);
            host.unmount();
            await h.shell.stop();
        });

        // A landing opens its conversation with the feed held blank until the window holds the
        // message, so the newest page read first is never on screen, nor what arrives meanwhile.
        test("a landing from another room keeps what arrives while the room's newest page is read, bold with its badge after leaving", async () => {
            const h = build({ linkedChannelId: channelB });
            h.bootstrap.value = { channels: [sidebarRow(channelA), sidebarRow(channelB)] };
            const starting = h.shell.start();
            await settle();
            answerHistory(h, channelB, 20);
            await starting;
            await settle();

            const { host, frame } = mountFrame(h);

            const landing = frame.landInConversation(channelA, 5);
            await settle();
            expect(h.history[channelA]).toHaveLength(1);
            // the room's newest page is still on its way as Bo writes, naming the person
            personal(h, "channel.unread", { channel_id: channelA, message_id: 11, id: "5e0000b3-0000-4000-8000-000000000000" });
            personal(h, "channel.mention", { channel_id: channelA, message_id: 11, parent_id: null, in_channel: true, all: false });
            await settle();
            h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(11), read_cursor: 10, unread_count: 1 }));
            await settle();
            await holdWindow(h, landing);
            expect(frame.landingMessageId.value).toBe(5);

            await leaveForB(h);
            host.unmount();

            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ is_unread: true, mention_count: 1 }));
            expect(h.shell.appBadge()).toBe(1);
        });
    });

    // A room counts as read only once its messages have been on the person's screen: the feed
    // reports each row it draws in view, and the read tracker's newest seen moves the row.
    describe("what arrives in a room open at its newest", () => {
        function sidebarRow(channelId: string): Partial<SidebarRow> {
            return { channel_id: channelId, name: channelId, room_kind: "channel", is_member: true, is_unread: false, mention_count: 0, all_mention_count: 0, read_cursor: 10, last_message_id: 10 };
        }

        async function openAtNewest(): Promise<ReturnType<typeof build>> {
            const h = build();
            h.bootstrap.value = { channels: [sidebarRow(channelA), sidebarRow(channelB)] };
            const starting = h.shell.start();
            await settle();
            h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(10), read_cursor: 10, unread_count: 0 }));
            await starting;
            await settle();
            h.shell.seen(10);
            await settle();
            personal(h, "channel.unread", { channel_id: channelA, message_id: 11, id: "5e0000b4-0000-4000-8000-000000000000" });
            personal(h, "channel.mention", { channel_id: channelA, message_id: 11, parent_id: null, in_channel: true, all: false });
            await settle();
            return h;
        }

        test("an arrival seen on screen reads the row while it is open, and it stays plain on leaving before the save answers", async () => {
            const h = await openAtNewest();
            // not on screen yet: the row keeps it, drawn plain while the room is open
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ is_unread: true, mention_count: 1 }));
            expect(h.shell.appBadge()).toBe(0);

            h.shell.seen(11);
            await settle();
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 11, is_unread: false, mention_count: 0 }));

            const before = h.saves.length;
            void h.shell.selectChannel(channelB);
            await settle();
            // the leave's save is out and unanswered, and the row is already plain: no bold flash
            expect(h.saves.slice(before).map(s => `${s.channelId}:${s.messageId}`)).toEqual([`${channelA}:11`]);
            expect(h.shell.state.activeChannelId).toBe(channelB);
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ is_unread: false, mention_count: 0 }));
            expect(h.shell.appBadge()).toBe(0);
        });

        // A sidebar read again, as after a reconnect, answers from the position the platform holds,
        // which a read here passes until the person leaves; what was seen stays read.
        test("a sidebar read again after the arrival was seen keeps it read, so the row stays plain on leaving", async () => {
            const h = await openAtNewest();
            h.shell.seen(11);
            await settle();

            // the platform has not been told: its answer still holds 11 unread, with the mention
            h.bootstrap.value = { channels: [{ ...sidebarRow(channelA), last_message_id: 11, is_unread: true, mention_count: 1 }, sidebarRow(channelB)] };
            personal(h, "channel.read_all", {});
            await settle();
            expect(h.counts.bootstraps).toBeGreaterThan(1);
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 11, is_unread: false, mention_count: 0 }));

            void h.shell.selectChannel(channelB);
            await settle();
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ is_unread: false, mention_count: 0 }));
        });

        test("an arrival never on screen, the person scrolled up, leaves the row bold with its mention", async () => {
            const h = await openAtNewest();

            const toB = h.shell.selectChannel(channelB);
            await settle();
            answerHistory(h, channelB, 20);
            await toB;
            await settle();

            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ is_unread: true, mention_count: 1 }));
            expect(h.shell.appBadge()).toBe(1);
        });
    });

    // The platform's unread signal goes only to a member whose saved position reached the room's
    // newest, and the open room's position is saved only as the person leaves, so a line seen
    // here but not yet saved gets no signal for the next arrival. The room's own topic hears every
    // arrival, and the row takes each one this tab hears as it takes the signal; only seeing it
    // clears it.
    describe("an arrival the open room's topic hears", () => {
        const ada = "a0000001-0000-4000-8000-000000000000";
        const sam = "a0000005-0000-4000-8000-000000000000";

        function sidebarRow(channelId: string, extra: Partial<SidebarRow> = {}): Partial<SidebarRow> {
            return { channel_id: channelId, name: channelId, room_kind: "channel", is_member: true, is_unread: false, mention_count: 0, all_mention_count: 0, read_cursor: 10, last_message_id: 10, ...extra };
        }

        /** Crew open at its newest, its line seen here and not saved, its topic joined. */
        async function seenUnsaved(rows: Partial<SidebarRow>[] = [sidebarRow(channelA), sidebarRow(channelB)], me: Record<string, unknown> = {}): Promise<ReturnType<typeof build>> {
            const h = build();
            h.bootstrap.value = { channels: rows, me };
            const starting = h.shell.start();
            await settle();
            // the page reads the position the sidebar holds for the room
            const readCursor = rows.find(row => row.channel_id === channelA)?.read_cursor ?? 10;
            h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(10), read_cursor: readCursor, unread_count: 10 - readCursor }));
            await starting;
            await settle();
            topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
            await settle();
            h.shell.seen(10);
            await settle();
            return h;
        }

        function cover(h: ReturnType<typeof build>, isCovered: boolean): void {
            (h.shell.state as unknown as { hiddenPanes: { conversation: boolean; thread: boolean } }).hiddenPanes = { conversation: isCovered, thread: false };
        }

        function arrives(h: ReturnType<typeof build>, message: Record<string, unknown>): void {
            topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
                event: "message.created",
                payload: { channel_id: channelA, parent_id: null, shown_in_channel: false, person_alias_guid: ada, message_type: "text", created_at: "2026-12-07T10:00:00Z", ...message }
            });
        }

        test("the send answer moves a channel before its echo and a delete restores the previous time", async () => {
            const h = await seenUnsaved([sidebarRow(channelB, { last_message_at: "2026-10-01T10:00:00Z" }),
                sidebarRow(channelA, { last_message_at: "2026-09-23T10:00:00Z" })]);
            const order = (): string[] => h.shell.channels.listed.map(row => row.channel_id);
            expect(order()).toEqual([channelB, channelA]);
            await h.shell.send("See you there");
            await settle();
            expect(order()).toEqual([channelA, channelB]);
            expect(h.shell.channels.rowOf(channelA)).toMatchObject({ last_message_id: 901, last_message_at: "2026-10-06T10:00:00Z", is_unread: false });
            topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
                event: "message.deleted", payload: { channel_id: channelA, id: 901, deleted_at: "2026-10-07T10:00:00Z" }
            });
            expect(order()).toEqual([channelB, channelA]);
            arrives(h, { id: 901, person_alias_guid: person });
            personal(h, "channel.unread", { channel_id: channelA, message_id: 901 });
            expect(h.shell.channels.rowOf(channelA)).toMatchObject({ last_message_id: 10, last_message_at: "2026-09-23T10:00:00Z" });
        });

        test("a restored post returns to the sidebar at its original time", async () => {
            const h = await seenUnsaved([sidebarRow(channelB, { last_message_at: "2026-10-01T10:00:00Z" }),
                sidebarRow(channelA, { last_message_at: "2026-09-23T10:00:00Z" })]);
            const visibility = (state: string): void => topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
                event: "message.visibility", payload: { channel_id: channelA, id: 11, state, notice: null }
            });
            arrives(h, { id: 11, body: "Welcome" });
            visibility("hidden");
            expect(h.shell.channels.listed[0].channel_id).toBe(channelB);
            visibility("visible");
            expect(h.shell.channels.listed[0]).toMatchObject({ channel_id: channelA, last_message_at: "2026-12-07T10:00:00Z" });
        });

        test("only a visible timeline post moves the open channel, at its own posting time", async () => {
            const h = await seenUnsaved([sidebarRow(channelB, { last_message_at: "2026-10-01T10:00:00Z" }),
                sidebarRow(channelA, { last_message_at: "2026-09-23T10:00:00Z" })]);
            arrives(h, { id: 11, parent_id: 10, shown_in_channel: false });
            arrives(h, { id: 12, message_type: "system", person_alias_guid: null });
            expect(h.shell.channels.listed[0].channel_id).toBe(channelB);
            arrives(h, { id: 13, parent_id: 10, shown_in_channel: true });
            expect(h.shell.channels.listed[0]).toMatchObject({ channel_id: channelA, last_message_at: "2026-12-07T10:00:00Z", is_unread: true });
        });

        test("a line seen but not saved, the room covered, then an arrival with no signal: the row is unread", async () => {
            const h = await seenUnsaved();
            cover(h, true);
            await settle();

            arrives(h, { id: 11, body: "m11" });
            await settle();

            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ is_unread: true, last_message_id: 11 }));
        });

        test("uncovered, the arrival is unread until seen, and the row stays plain on leaving before the save answers", async () => {
            const h = await seenUnsaved();

            arrives(h, { id: 11, body: "m11" });
            await settle();
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ is_unread: true }));
            expect(h.shell.appBadge()).toBe(0);

            h.shell.seen(11);
            await settle();
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 11, is_unread: false }));

            void h.shell.selectChannel(channelB);
            await settle();
            expect(h.shell.state.activeChannelId).toBe(channelB);
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ is_unread: false }));
        });

        test("the person's own message, a reply kept to its thread and a message from someone they blocked each leave the row read", async () => {
            const h = await seenUnsaved(undefined, { blocked_aliases: [sam] });
            cover(h, true);
            await settle();

            arrives(h, { id: 11, body: "mine", person_alias_guid: person });
            arrives(h, { id: 12, body: "in the thread", parent_id: 10, shown_in_channel: false });
            arrives(h, { id: 13, body: "hidden words", person_alias_guid: sam });
            await settle();

            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ is_unread: false }));
        });

        // The platform never moves the room's pointer for a system line, so it is no arrival.
        test("a system line, as someone joining, leaves the row read", async () => {
            const h = await seenUnsaved();
            cover(h, true);
            await settle();

            arrives(h, { id: 11, body: null, message_type: "system", system_kind: "joined", person_alias_guid: null });
            await settle();

            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ is_unread: false }));
        });

        test("an arrival at or below the read position, a replay or the signal's duplicate, bolds nothing", async () => {
            const h = await seenUnsaved();
            cover(h, true);
            await settle();

            arrives(h, { id: 9, body: "m9" });
            arrives(h, { id: 10, body: "m10" });
            await settle();

            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ is_unread: false, last_message_id: 10 }));
        });

        test("an arrival for a room the sidebar does not hold reads no sidebar", async () => {
            const h = await seenUnsaved([sidebarRow(channelB)]);
            const before = h.counts.bootstraps;

            arrives(h, { id: 11, body: "m11" });
            await settle();

            expect(h.counts.bootstraps).toBe(before);
            expect(h.shell.channels.rowOf(channelA)).toBeUndefined();
        });

        // The row's pointer moved past the save while it was out, so its answer keeps the arrival.
        test("an arrival while a save is out keeps the row unread when the save answers short of it", async () => {
            const h = await seenUnsaved([sidebarRow(channelA, { read_cursor: 9, is_unread: true }), sidebarRow(channelB)]);
            const before = h.saves.length;
            h.fireBlur();
            await settle();
            expect(h.saves.slice(before).map(s => `${s.channelId}:${s.messageId}`)).toEqual([`${channelA}:10`]);
            cover(h, true);

            arrives(h, { id: 11, body: "m11" });
            await settle();
            h.saves[before].answer.resolve(fakeResponse(200, { read_cursor: 10, last_message_id: 10 }));
            await settle();

            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 10, last_message_id: 11, is_unread: true }));
        });

        // A conversation's preview is the platform's, in either order with the room's copy.
        test.each([["the message first", true], ["the preview first", false]])("a conversation open and covered keeps the preview's fields and reads unread, %s", async (_order, isMessageFirst) => {
            const h = await seenUnsaved([sidebarRow(channelA, { room_kind: "person" }), sidebarRow(channelB)]);
            cover(h, true);
            await settle();
            const preview = {
                channel_id: channelA, message_id: 11, preview: "hi there", sent_at: "2026-12-07T10:00:00Z", sender: { nick_name: "Ada", last_name: "Member" },
                is_own: false, posted_by_rock: true, preview_line: "Ada: hi there", id: "5e0000e1-0000-4000-8000-000000000000"
            };

            if (isMessageFirst) {
                arrives(h, { id: 11, body: "hi there" });
                personal(h, "dm.preview", preview);
            }
            else {
                personal(h, "dm.preview", preview);
                arrives(h, { id: 11, body: "hi there" });
            }
            await settle();

            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({
                is_unread: true, last_message_id: 11, last_message_preview: "hi there", preview_line: "Ada: hi there",
                last_sender_nick_name: "Ada", last_message_is_own: false, last_message_posted_by_rock: true
            }));
        });
    });

    test("a message seen while the open's catch-up is still out is saved on leaving", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        // B's topic joins while its first page is read, so the page is followed by a catch-up,
        // and the page is on screen, its message seen, before that catch-up answers.
        const toB = h.shell.selectChannel(channelB);
        await settle();
        topicOf(h, channelTopic(tenant, channelB)).status?.("SUBSCRIBED");
        await settle();
        answerHistory(h, channelB, 20);
        await settle();
        expect(h.history[channelB]?.length).toBe(1);
        h.shell.seen(20);
        h.history[channelB]!.shift()!.resolve(fakeResponse(200, { messages: [], read_cursor: 19, unread_count: 0, has_more: false }));
        await toB;
        await settle();
        const before = h.saves.length;

        void h.shell.selectChannel(channelA);
        await settle();

        expect(h.saves.slice(before).map(s => `${s.channelId}:${s.messageId}`)).toEqual([`${channelB}:20`]);
    });

    test("a message seen in a channel shown again from what is held is saved on leaving, though its page is still on the way", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        const toB = h.shell.selectChannel(channelB);
        await settle();
        answerHistory(h, channelB, 20);
        await toB;
        await settle();
        void h.shell.selectChannel(channelA);
        await settle();
        while (h.history[channelA]?.length) {
            answerHistory(h, channelA, 10);
            await settle();
        }

        // Back on B, its held messages are on screen at once and one is seen before its page answers.
        const backToB = h.shell.selectChannel(channelB);
        await settle();
        h.shell.seen(21);
        answerHistory(h, channelB, 21);
        await backToB;
        await settle();
        const before = h.saves.length;

        h.fireBlur();
        await settle();

        expect(h.saves.slice(before).map(s => `${s.channelId}:${s.messageId}`)).toEqual([`${channelB}:21`]);
    });

    test("Mark as read saves the open channel's position at the message named, without waiting for the page to lose focus", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        const before = h.saves.length;

        h.shell.markRead(10);
        await settle();

        expect(h.saves.slice(before).map(s => `${s.channelId}:${s.messageId}`)).toEqual([`${channelA}:10`]);
    });
});


/** The last topic joined under this name. */
function topicOf(h: ReturnType<typeof build>, topic: string): LiveTopic {
    const found = [...h.topics].reverse().find(t => t.topic === topic);
    if (!found) {
        throw new Error(`${topic} was never joined`);
    }
    return found;
}

async function holdWindow(h: ReturnType<typeof build>, opening: Promise<string>): Promise<void> {
    h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(5), has_more: true }));
    h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(6), has_more: true }));
    expect(await opening).toBe("held");
}

function mountFrame(h: ReturnType<typeof build>): { host: VueWrapper, frame: Frame } {
    let frame!: Frame;
    const activeChannelId = computed(() => h.shell.state.activeChannelId);
    const host = mount(defineComponent({
        setup() {
            frame = useFrameView({ shell: shallowRef(h.shell), activeChannelId, rootElement: ref(), linkedReply: null, linkedMessage: null, campuses: [], showNotice: () => undefined });
            return () => vueH("div");
        }
    }));
    return { host, frame };
}

/** Starts the shell with channel A open and joined. */
async function started(options: Parameters<typeof build>[0] = {}): Promise<ReturnType<typeof build>> {
    const h = build(options);
    const starting = h.shell.start();
    await settle();
    answerHistory(h, channelA, 10);
    await starting;
    await settle();
    topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
    await settle();
    return h;
}

// The desktop app restarts itself for an update only when this says nothing would be lost.
describe("whether anything is unsent", () => {
    type Shell = ReturnType<typeof build>["shell"];
    const gif = { slug: "wave", title: "Wave", url: "https://static.klipy.com/wave.mp4", still: "https://static.klipy.com/wave.jpg", width: 400, height: 300, token: "wave" };
    const queued = {
        id: "waiting", revision: 1, channel: { channel_id: channelA, name: "Room", icon_url: null },
        body: "Words", pieces: null, send_at: "2027-01-03T09:00:00Z", not_posted_reason: null
    };
    const prepared = {
        id: "a1000001-0000-4000-8000-000000000001", app_name: "Claude Code", name: "Room", channel_id: channelA,
        audience: { kind: "public" }, prepared_at: "2026-12-21T15:00:00Z", expires_at: null, body: "From my AI"
    };

    const causes: Array<[string, (shell: Shell) => unknown, (shell: Shell) => unknown]> = [
        ["a draft in another room", s => s.drafts.write(quoteKey(channelB), "Words"), s => s.drafts.write(quoteKey(channelB), " ")],
        ["a draft in a thread", s => s.drafts.write(quoteKey(channelB, 10), "Words"), s => s.drafts.write(quoteKey(channelB, 10), "")],
        ["a GIF in another room", s => s.trayOf(channelB).stageGif(gif), s => s.trayOf(channelB).removeGif()],
        ["a file in a thread", s => s.trayOf(channelA, 10).add([new File(["x"], "a.pdf", { type: "application/pdf" })]), s => s.trayOf(channelA, 10).files.map(f => f.localId).forEach(id => s.trayOf(channelA, 10).remove(id))],
        ["words in New message", s => s.directMessages.edit("Words"), s => s.directMessages.close()],
        ["an edit", s => s.messageActions.startEdit(channelA, 10), s => s.messageActions.cancelEdit()],
        ["an edit of a scheduled message", s => s.scheduled.edit(queued), s => s.scheduled.closeEdit()]
    ];

    test.each(causes)("%s holds it, and letting go of that ends it", async (_cause, hold, letGo) => {
        const h = await started();
        h.shell.timelines.state(channelA).messages.forEach(message => message.person_alias_guid = person);
        expect(h.shell.hasUnsent).toBe(false);

        hold(h.shell);
        await settle();
        expect(h.shell.hasUnsent).toBe(true);

        letGo(h.shell);
        await settle();
        expect(h.shell.hasUnsent).toBe(false);
        await h.shell.stop();
    });

    test.each([
        ["a file", (s: Shell) => { s.rooms.state.facts[channelB] = memberFacts(channelB); s.trayOf(channelB).add([new File(["x"], "a.pdf", { type: "application/pdf" })]); }, "extras"],
        ["a quote", (s: Shell) => s.messageActions.startQuote(quoteKey(channelA), s.timelines.state(channelA).messages[0]), "extras"],
        ["an edit", (s: Shell) => s.messageActions.startEdit(channelA, 10), "extras"],
        ["a draft", (s: Shell) => s.drafts.write(quoteKey(channelB), "Words"), null],
        ["words in New message", (s: Shell) => { s.directMessages.begin([{ person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Bo", last_name: "Picked", avatar_url: null }]); s.directMessages.edit("Words"); }, null]
    ] as Array<[string, (shell: Shell) => unknown, "extras" | null]>)("a reload loses %s only where nothing keeps it", async (_what, hold, loses) => {
        for (const isKept of [true, false]) {
            const h = await started(isKept ? { signInMark: () => ({ owner: person, kept: true }) } : {});
            h.shell.timelines.state(channelA).messages.forEach(message => message.person_alias_guid = person);
            expect(h.shell.reloadLoses()).toBeNull();
            hold(h.shell);
            await settle();
            expect(h.shell.reloadLoses()).toBe(isKept ? loses : "all");
            await h.shell.stop();
        }
    });

    test("words a full device would not take count as unsent, and a reload loses them", async () => {
        const h = await started({ signInMark: () => ({ owner: person, kept: true }) });
        h.shell.drafts.write(channelB, "Fits");
        h.shell.drafts.flush();
        expect(h.shell.reloadLoses()).toBeNull();
        h.isFull.value = true;
        h.shell.drafts.write(channelB, "Fits no longer");
        h.shell.drafts.flush();
        expect(h.shell.hasUnsent).toBe(true);
        expect(h.shell.reloadLoses()).toBe("all");
        h.isFull.value = false;
        h.shell.drafts.flush();
        expect(h.shell.reloadLoses()).toBeNull();
        await h.shell.stop();
    });

    test("a send holds it on its way and once failed, until it went", async () => {
        const h = await started();
        h.heldSends.value = [];
        const sending = h.shell.send("Words");
        await settle();
        expect(h.shell.hasUnsent).toBe(true);
        h.heldSends.value[0].reject(new TypeError("Failed to fetch"));
        await sending;
        expect(h.shell.hasUnsent).toBe(true);

        h.heldSends.value = null;
        await h.shell.sender.retryAll(h.shell.sender.pending(channelA).map(row => row.localId));
        await settle();
        expect(h.shell.hasUnsent).toBe(false);
        await h.shell.stop();
    });

    test("the message an AI prepared holds it once it is in the box, not while it waits, nor once it is discarded or gone", async () => {
        const h = await started({ aiState: "allowed" });
        const { message } = h.shell.ai;
        h.listAnswers["chat_ai_get_message"] = { is_on: true, opened: null, waiting: { ...prepared, body: null } };
        h.listAnswers["chat_ai_open_message"] = { is_on: true, opened: prepared, waiting: null };
        h.listAnswers["chat_ai_discard_message"] = { is_on: true, opened: null, waiting: null };
        await message.refresh();
        expect(message.state.waiting).not.toBeNull();
        expect(h.shell.hasUnsent).toBe(false);

        await message.open();
        expect(h.shell.hasUnsent).toBe(true);
        await message.discard();
        expect(h.shell.hasUnsent).toBe(false);

        h.listAnswers["chat_ai_get_message"] = { is_on: true, opened: prepared, waiting: null };
        await message.refresh();
        expect(h.shell.hasUnsent).toBe(true);
        message.lose();
        expect(h.shell.hasUnsent).toBe(false);
        await h.shell.stop();
    });
});

test("only the author's private delivery signal refreshes a waiting queue", async () => {
    const h = await started();
    const refresh = jest.spyOn(h.shell.scheduled, "refresh").mockResolvedValue(true);
    h.shell.scheduled.state.rows = [{
        id: "waiting", revision: 1, channel: { channel_id: channelA, name: "Room", icon_url: null },
        body: "Words", pieces: null, send_at: "2027-01-03T09:00:00Z", not_posted_reason: null
    }];
    personal(h, "scheduled.posted", { channel_id: channelB });
    expect(refresh).not.toHaveBeenCalled();
    personal(h, "scheduled.posted", { channel_id: channelA });
    expect(refresh).toHaveBeenCalledTimes(1);
    await h.shell.stop();
});

/** Delivers an event on the person's own topic. */
function personal(h: ReturnType<typeof build>, event: string, payload: unknown): void {
    topicOf(h, personalTopic(tenant, person)).listeners["broadcast"]?.({ event, payload });
}

/**
 * The platform tells the page to read everything again, on the person's own topic or with this
 * payload on channel A's, and the wait that spreads the pages' reads runs out.
 */
function tellToReadAgain(h: ReturnType<typeof build>, inRoom?: unknown): void {
    jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
    if (inRoom === undefined) {
        personal(h, "resync", {});
    }
    else {
        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event: "resync", payload: inRoom });
    }
    jest.runOnlyPendingTimers();
    jest.useRealTimers();
}

/**
 * A sidebar read refused with one of our codes: the list's own failure, which its own line tells,
 * where a failure the connection may have caused is the whole chat's to tell.
 */
const sidebarRefused = { status: 429, body: { code: "PT429", message: "rpc.rate_limited", details: "42", hint: "You're asking too quickly. Wait a moment and try again." } };

// The block draws a loading state, never "Choose a conversation.", until the page load has chosen
// the first conversation or found none it can open.
describe("the page load", () => {
    // The church token is the first thing every load waits on, so it is asked for as the page
    // arrives, while the page is still being drawn, not once it is shown.
    test("asks Rock for the church token the moment the shell is made, and the start signs in on that answer without asking again", async () => {
        const h = build();
        await settle();
        expect(h.counts.mints).toBe(1);
        expect(h.exchangeBodies).toHaveLength(0);

        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;

        expect(h.shell.state.phase).toBe("ready");
        expect(h.counts.mints).toBe(1);
        expect(h.exchangeBodies).toHaveLength(1);
    });

    test.each([["allowed", 1], ["birth_date_needed", 0], ["hidden", 0], [undefined, 0]])("asks what an AI prepared only for a person allowed to use one (%s)", async (aiState, asked) => {
        const h = build({ aiState });
        h.listAnswers["chat_ai_get_message"] = { is_on: true, opened: null, waiting: null };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        expect(h.listCalls.filter(call => call.name === "chat_ai_get_message")).toHaveLength(asked);
        h.fireShown();
        await settle();
        expect(h.listCalls.filter(call => call.name === "chat_ai_get_message")).toHaveLength(asked * 2);
    });

    test("a page Rock already turned away asks for no church token", async () => {
        const h = build({ gate: "age_restricted" });
        await settle();
        await h.shell.start();

        expect(h.counts.mints).toBe(0);
        expect(h.shell.state.phase).toBe("refused");
    });

    test("is opening from the start, through a first visit's sidebar read, until the channel it names opens", async () => {
        const h = build({ linkedChannelId: null });
        h.heldBootstraps.value = [];
        expect(h.shell.state.isOpening).toBe(true);

        const starting = h.shell.start();
        await settle();
        expect(h.shell.state.phase).toBe("ready");
        expect(h.heldBootstraps.value).toHaveLength(1);
        expect(h.shell.state.isOpening).toBe(true);

        h.heldBootstraps.value[0].resolve(fakeResponse(200, { channels: [{ channel_id: channelB } as SidebarRow] }));
        await settle();
        answerHistory(h, channelB, 20);
        await starting;

        expect(h.shell.state.activeChannelId).toBe(channelB);
        expect(h.shell.state.isOpening).toBe(false);
    });

    test.each([true, undefined])("the bootstrap switch alone enables points (%s)", async enabled => {
        const h = build({ linkedChannelId: null });
        h.bootstrap.value = { channels: [], ...(enabled ? { chat_points_enabled: true } : {}) };
        await h.shell.start();
        expect(h.shell.channels.pointsEnabled).toBe(enabled === true);
        await h.shell.stop();
    });

    // A first sidebar the connection may have failed is the whole chat's to tell: the owner checks
    // with one more read, then shows its state centred in place of the chat, offline here as Rock
    // does not answer either, and the list keeps loading under it with no line of its own. The page
    // load waits for the rows the owner's check brings, so the page is still opening under it.
    test("a first sidebar that cannot reach the platform leaves the list loading under the whole chat's centred state, and the page still opening", async () => {
        const h = build({ linkedChannelId: null });
        h.bootstrap.value = new Error("offline");

        void h.shell.start();
        // the token exchange answers on a timer, so the start's reads begin after it
        await new Promise(resolve => setTimeout(resolve, 0));
        await settle();

        expect(h.shell.channels.loadState).toBe("loading");
        expect(h.shell.state.isOpening).toBe(true);
        expect(h.shell.state.connection).toEqual({ cause: "offline", isFirstLoad: true, isTrying: false });
        expect(h.counts.bootstraps).toBe(2);
        expect(h.probes).toEqual([expect.objectContaining({ method: "HEAD" })]);
        expect(h.shell.state.errors).toEqual([]);
    });

    // The list's own Try again is for a failure answered with one of our codes; a failure the
    // connection may have caused has the whole chat's Try again instead.
    test("a Try again that loads the first sidebar goes on with the page load, opening what it would have", async () => {
        const h = build({ linkedChannelId: null });
        h.bootstrapRefusal.value = sidebarRefused;
        await h.shell.start();
        expect(h.shell.channels.loadState).toBe("failed");

        h.bootstrapRefusal.value = null;
        h.bootstrap.value = { channels: [{ channel_id: channelB } as SidebarRow] };
        h.shell.channels.retryLoad();
        await settle();
        expect(h.shell.state.isOpening).toBe(true);

        answerHistory(h, channelB, 20);
        await settle();

        expect(h.shell.channels.loadState).toBe("loaded");
        expect(h.shell.state.activeChannelId).toBe(channelB);
        expect(h.shell.state.isOpening).toBe(false);
    });

    // The list's own Try again is for a failure answered with one of our codes, so it is one that
    // fails again here.
    test("a Try again that fails again leaves the list failed and the page no longer opening", async () => {
        const h = build({ linkedChannelId: null });
        h.bootstrapRefusal.value = sidebarRefused;
        await h.shell.start();
        const asked = h.counts.bootstraps;

        h.shell.channels.retryLoad();
        await settle();

        expect(h.counts.bootstraps).toBe(asked + 1);
        expect(h.shell.channels.loadState).toBe("failed");
        expect(h.shell.state.isOpening).toBe(false);
    });

    // The list's own Try again is for a failure answered with one of our codes, the one that
    // shows it.
    test("a Try again after the shell stops opens nothing and reads no sidebar", async () => {
        const h = build({ linkedChannelId: null });
        h.bootstrapRefusal.value = sidebarRefused;
        await h.shell.start();
        expect(h.shell.channels.loadState).toBe("failed");
        const asked = h.counts.bootstraps;

        await h.shell.stop();
        h.bootstrapRefusal.value = null;
        h.bootstrap.value = { channels: [{ channel_id: channelB } as SidebarRow] };
        h.shell.channels.retryLoad();
        expect(h.shell.state.isOpening).toBe(false);
        await settle();

        expect(h.counts.bootstraps).toBe(asked);
        expect(h.shell.state.activeChannelId).toBeNull();
    });

    test("a first visit's sidebar read overtaken by a newer one opens from the newer one's rows", async () => {
        const h = build({ linkedChannelId: null });
        h.heldBootstraps.value = [];
        const starting = h.shell.start();
        await settle();
        expect(h.heldBootstraps.value).toHaveLength(1);

        personal(h, "membership.changed", { channel_id: channelB });
        await settle();
        // the newer read is asked once the one out answers
        expect(h.heldBootstraps.value).toHaveLength(1);

        h.heldBootstraps.value[0].resolve(fakeResponse(200, { channels: [] }));
        await settle();
        expect(h.shell.state.isOpening).toBe(true);
        expect(h.heldBootstraps.value).toHaveLength(2);

        h.heldBootstraps.value[1].resolve(fakeResponse(200, { channels: [{ channel_id: channelB } as SidebarRow] }));
        await settle();
        answerHistory(h, channelB, 20);
        await starting;

        expect(h.shell.state.activeChannelId).toBe(channelB);
        expect(h.shell.state.isOpening).toBe(false);
    });

    // The list's own line tells a failure answered with one of our codes; one the connection may
    // have caused is told once by the whole chat's state instead.
    test("a first sidebar that fails is told once, by the list's own line, not also by the error toast", async () => {
        const h = build({ linkedChannelId: null });
        h.bootstrapRefusal.value = sidebarRefused;

        await h.shell.start();

        expect(h.shell.channels.loadState).toBe("failed");
        expect(h.shell.state.errors).toEqual([]);
        expect(h.shell.state.connection.cause).toBe("ok");
    });

    // The toast says why; the feed that asked learns it failed, so it offers Try again rather than
    // asking again by itself.
    test("an older page that fails is told by the error toast and fails for the feed that asked", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        h.history[channelA]?.shift()?.resolve(fakeResponse(200, { ...page(10), has_more: true }));
        await starting;
        await settle();

        const older = h.shell.loadOlder();
        const outcome = older.then(() => "landed", () => "failed");
        await settle();
        h.history[channelA]?.shift()?.resolve(fakeResponse(500, { message: "down" }));

        expect(await outcome).toBe("failed");
        expect(h.shell.state.errors).toHaveLength(1);
    });

    // Browse's preview reads a room's history beside the conversation on screen, which it leaves be.
    test("a room Browse previews has its newest page read without opening it, and its older page on ask", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        const topicsBefore = [...h.joined];

        const reading = h.shell.readPreview(channelB);
        await settle();
        h.history[channelB]?.shift()?.resolve(fakeResponse(200, { ...page(20), has_more: true }));
        await reading;

        expect(h.shell.timelines.state(channelB).messages.map(m => m.id)).toEqual([20]);
        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.joined).toEqual(topicsBefore);

        void h.shell.loadOlder(channelB);
        await settle();
        expect(h.history[channelB]).toHaveLength(1);
    });

    test("a preview's page that fails is told by the error toast, and one let go meanwhile lands nothing", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        const reading = h.shell.readPreview(channelB);
        await settle();
        h.history[channelB]?.shift()?.resolve(fakeResponse(500, { message: "down" }));
        await reading;
        expect(h.shell.state.errors).toHaveLength(1);

        const again = h.shell.readPreview(channelB);
        await settle();
        await h.shell.readPreview(null);
        h.history[channelB]?.shift()?.resolve(fakeResponse(200, page(20)));
        await again;

        expect(h.shell.timelines.state(channelB).messages).toEqual([]);
    });

    test("the preview's read is held as the preview's state: on its way, then failed with the error, then read again", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        const reading = h.shell.readPreview(channelB);
        await settle();
        expect(h.shell.state.preview).toEqual({ channelId: channelB, isLoading: true, error: null });
        h.history[channelB]?.shift()?.resolve(fakeResponse(500, { message: "down" }));
        await reading;
        expect(h.shell.state.preview.channelId).toBe(channelB);
        expect(h.shell.state.preview.isLoading).toBe(false);
        expect(h.shell.state.preview.error).not.toBeNull();

        const again = h.shell.readPreview(channelB);
        await settle();
        expect(h.history[channelB]).toHaveLength(1);
        expect(h.shell.state.preview).toEqual({ channelId: channelB, isLoading: true, error: null });
        h.history[channelB]?.shift()?.resolve(fakeResponse(200, page(20)));
        await again;

        expect(h.shell.state.preview).toEqual({ channelId: channelB, isLoading: false, error: null });
        expect(h.shell.timelines.state(channelB).messages.map(m => m.id)).toEqual([20]);

        await h.shell.readPreview(null);
        expect(h.shell.state.preview).toEqual({ channelId: null, isLoading: false, error: null });
    });

    test("a preview let go before its read fails raises no toast and no failed state", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        const first = h.shell.readPreview(channelB);
        await settle();
        void h.shell.readPreview(channelC);
        await settle();
        h.history[channelB]?.shift()?.resolve(fakeResponse(500, { message: "down" }));
        await first;

        expect(h.shell.state.errors).toEqual([]);
        expect(h.shell.state.preview).toEqual({ channelId: channelC, isLoading: true, error: null });
    });

    // Moving through Browse's rows with the arrow keys previews each in turn; a room whose page
    // this visit read is held, so coming back to it reads nothing. Browse let go drops what the
    // preview read, so no page held for a room with no live topic outlives the visit.
    test("a room the preview read this visit is not read again as the preview comes back to it, and the visit's end drops its pages", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        const toB = h.shell.readPreview(channelB);
        await settle();
        h.history[channelB]?.shift()?.resolve(fakeResponse(200, page(20)));
        await toB;
        const toC = h.shell.readPreview(channelC);
        await settle();
        h.history[channelC]?.shift()?.resolve(fakeResponse(200, page(30)));
        await toC;

        const back = h.shell.readPreview(channelB);
        await settle();
        expect(h.history[channelB] ?? []).toHaveLength(0);
        await back;
        expect(h.shell.state.preview).toEqual({ channelId: channelB, isLoading: false, error: null });
        expect(h.shell.timelines.state(channelB).messages.map(m => m.id)).toEqual([20]);

        await h.shell.readPreview(null);

        expect(h.shell.timelines.state(channelB).messages).toEqual([]);
        expect(h.shell.timelines.state(channelC).messages).toEqual([]);
        expect(h.shell.timelines.state(channelA).messages.map(m => m.id)).toEqual([10]);
    });

    // Open from the preview puts the room on screen, then ends the visit, so the room it hands over
    // keeps the page the person just read: the open draws it at once while its own read is out,
    // never a skeleton in its place.
    test("keeps the page of the room Open hands over when the visit ends, while that room's open is still reading", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        const toB = h.shell.readPreview(channelB);
        await settle();
        h.history[channelB]?.shift()?.resolve(fakeResponse(200, page(20)));
        await toB;
        const toC = h.shell.readPreview(channelC);
        await settle();
        h.history[channelC]?.shift()?.resolve(fakeResponse(200, page(30)));
        await toC;

        const opening = h.shell.selectChannel(channelB);
        await h.shell.readPreview(null);
        await settle();

        expect(h.shell.timelines.state(channelB).isLoaded).toBe(true);
        expect(h.shell.timelines.state(channelB).messages.map(m => m.id)).toEqual([20]);
        expect(h.shell.timelines.state(channelC).messages).toEqual([]);

        answerHistory(h, channelB, 21);
        await opening;
    });

    // A failure answered with one of our codes is the place's own to tell; one the connection may
    // have caused is told by the whole chat's strip, as the outage cells show.
    test("a reload that fails once the list is drawn is still told by the error toast, as nothing else shows it", async () => {
        const h = build({ linkedChannelId: null });
        await h.shell.start();

        h.bootstrapRefusal.value = sidebarRefused;
        personal(h, "membership.changed", { channel_id: channelB });
        await settle();

        expect(h.shell.channels.loadState).toBe("loaded");
        expect(h.shell.state.errors.map(e => e.code)).toEqual(["rpc.rate_limited"]);
        expect(h.shell.state.connection.cause).toBe("ok");
    });

    test("a reload in flight after the first sidebar never takes the list back to loading", async () => {
        const h = build({ linkedChannelId: null });
        await h.shell.start();
        expect(h.shell.channels.loadState).toBe("loaded");

        h.heldBootstraps.value = [];
        personal(h, "membership.changed", { channel_id: channelB });
        await settle();

        expect(h.heldBootstraps.value).toHaveLength(1);
        expect(h.shell.channels.loadState).toBe("loaded");
    });

    test("stops opening when the sidebar names no conversation to open", async () => {
        const h = build({ linkedChannelId: null });

        await h.shell.start();

        expect(h.shell.state.activeChannelId).toBeNull();
        expect(h.shell.state.isOpening).toBe(false);
    });
});

// The first screen is revealed once, when the sidebar, the opening room's first page and its facts
// have all answered; the shell owns the answers, the reveal owns the rule (see the page reveal).
describe("the page load's reveal", () => {
    afterEach(() => {
        jest.useRealTimers();
    });

    test("shows nothing revealed while the opening room's first page is out, and everything when it lands", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();

        expect(h.shell.channels.loadState).toBe("loaded");
        expect(h.shell.reveal.state.isSidebarRevealed).toBe(false);
        expect(h.shell.reveal.state.isMainRevealed).toBe(false);

        answerHistory(h, channelA, 10);
        await starting;

        expect(h.shell.reveal.state.isSidebarRevealed).toBe(true);
        expect(h.shell.reveal.state.isMainRevealed).toBe(true);
    });

    test("at the ceiling reveals the sidebar that arrived and the column too, which draws its own loading state until its first page lands", async () => {
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        const h = build();
        const starting = h.shell.start();
        await settle();

        jest.advanceTimersByTime(revealCeilingMs);

        expect(h.shell.reveal.state.isSidebarRevealed).toBe(true);
        expect(h.shell.reveal.state.isMainRevealed).toBe(true);

        answerHistory(h, channelA, 10);
        await starting;

        expect(h.shell.reveal.state.isMainRevealed).toBe(true);
    });

    test("a first visit with nothing to open reveals the column", async () => {
        const h = build({ linkedChannelId: null });
        h.bootstrap.value = { channels: [] };

        await h.shell.start();

        expect(h.shell.reveal.state.isSidebarRevealed).toBe(true);
        expect(h.shell.reveal.state.isMainRevealed).toBe(true);
    });

    test("a first page that fails reveals at once, the sidebar that arrived with it", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();

        h.history[channelA][0].resolve(fakeResponse(500, { message: "down" }));
        await starting;

        expect(h.shell.reveal.state.isSidebarRevealed).toBe(true);
        expect(h.shell.reveal.state.isMainRevealed).toBe(true);
    });

    test("a remembered room the person can no longer read falls back to the first row without revealing the column empty", async () => {
        const key = rememberedChannelKey(tenant, person);
        const h = build({ linkedChannelId: null, stored: { [key]: channelB } });
        h.bootstrap.value = { channels: [{ channel_id: channelA } as SidebarRow] };
        const starting = h.shell.start();
        await settle();

        h.history[channelB][0].resolve(fakeResponse(403, { code: "42501", message: "authz.not_readable" }));
        await settle();

        // The fallback room is what the first screen shows, so nothing is revealed before it answers.
        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.shell.reveal.state.isMainRevealed).toBe(false);
        expect(h.shell.reveal.state.isReleased).toBe(false);

        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        expect(h.shell.reveal.state.isMainRevealed).toBe(true);
        expect(h.shell.reveal.state.isSidebarRevealed).toBe(true);
    });

    test("a remembered room that is refused with no row to fall back to reveals the column", async () => {
        const key = rememberedChannelKey(tenant, person);
        const h = build({ linkedChannelId: null, stored: { [key]: channelB } });
        const starting = h.shell.start();
        await settle();

        h.history[channelB][0].resolve(fakeResponse(403, { code: "42501", message: "authz.not_readable" }));
        await starting;
        await settle();

        expect(h.shell.reveal.state.isMainRevealed).toBe(true);
    });

    test("a room the person clicks mid-load answers the column's history and facts, not the superseded page load", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();

        const toB = h.shell.selectChannel(channelB);
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        // The load's own room has answered but was superseded: the column still waits for B.
        expect(h.shell.reveal.state.isMainRevealed).toBe(false);
        expect(h.shell.reveal.state.isReleased).toBe(false);

        answerHistory(h, channelB, 20);
        await toB;
        await settle();

        expect(h.shell.reveal.state.isMainRevealed).toBe(true);
    });

    test("a room the person clicks mid-load after the load's room answered waits for its own facts", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();

        // The load's room has answered its facts; the clicked room's are still out.
        h.heldFacts[channelB] = deferred<Response>();
        const toB = h.shell.selectChannel(channelB);
        await settle();
        answerHistory(h, channelB, 20);
        await settle();

        expect(h.shell.reveal.state.isMainRevealed).toBe(false);

        h.heldFacts[channelB].resolve(fakeResponse(200, memberFacts(channelB)));
        answerHistory(h, channelA, 10);
        await Promise.all([toB, starting]);
        await settle();

        expect(h.shell.reveal.state.isMainRevealed).toBe(true);
    });

    test("a refused remembered room's facts do not stand for the fallback room's", async () => {
        const key = rememberedChannelKey(tenant, person);
        const h = build({ linkedChannelId: null, stored: { [key]: channelB } });
        h.bootstrap.value = { channels: [{ channel_id: channelA } as SidebarRow] };
        h.heldFacts[channelA] = deferred<Response>();
        const starting = h.shell.start();
        await settle();

        h.history[channelB][0].resolve(fakeResponse(403, { code: "42501", message: "authz.not_readable" }));
        await settle();
        answerHistory(h, channelA, 10);
        await settle();

        // The fallback's first page is in, its facts are not: the header would pop in after the reveal.
        expect(h.shell.reveal.state.isMainRevealed).toBe(false);

        h.heldFacts[channelA].resolve(fakeResponse(200, memberFacts(channelA)));
        await starting;
        await settle();

        expect(h.shell.reveal.state.isMainRevealed).toBe(true);
    });

    test("a room the person clicks mid-load that is refused reveals the column at once", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();

        const toB = h.shell.selectChannel(channelB);
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        h.history[channelB][0].resolve(fakeResponse(403, { code: "42501", message: "authz.not_readable" }));
        await toB;
        await settle();

        expect(h.shell.reveal.state.isMainRevealed).toBe(true);
    });

    // The list's own Try again line is for a failure answered with one of our codes; one the
    // connection may have caused shows the whole chat's centred state instead.
    test("a sidebar that fails reveals the list at once, with its Try again line", async () => {
        const h = build({ linkedChannelId: null });
        h.bootstrapRefusal.value = sidebarRefused;

        await h.shell.start();

        expect(h.shell.channels.loadState).toBe("failed");
        expect(h.shell.reveal.state.isSidebarRevealed).toBe(true);
    });

    // A failure answered with one of our codes, which the list's own line tells.
    test("a sidebar that fails releases the page at once, without waiting for a face still decoding", async () => {
        const h = build({ linkedChannelId: null });
        h.bootstrapRefusal.value = sidebarRefused;
        h.shell.reveal.holdFace(new Promise(() => undefined));

        await h.shell.start();

        expect(h.shell.reveal.state.isReleased).toBe(true);
        expect(h.shell.reveal.state.isSidebarRevealed).toBe(true);
    });

    test("draws the look of the room opened last, a channel's on a first visit", async () => {
        const key = rememberedChannelKey(tenant, person);

        expect(build().shell.reveal.state.kind).toBe("channel");
        expect(build({ stored: { [`${key}:kind`]: "direct" } }).shell.reveal.state.kind).toBe("direct");
    });

    test("ties the remembered look to the room opened last, and to no room on a first visit", async () => {
        const key = rememberedChannelKey(tenant, person);

        expect(build().shell.reveal.state.room).toBeNull();
        expect(build({ stored: { [key]: channelA, [`${key}:kind`]: "direct" } }).shell.reveal.state.room).toBe(channelA);
    });

    test("remembers a direct message's look beside its id once its facts are in", async () => {
        const h = build();
        h.channelFacts[channelA] = memberFacts(channelA, { channel_type: "dm" });
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        const key = rememberedChannelKey(tenant, person);
        expect(h.stored[key]).toBe(channelA);
        expect(h.stored[`${key}:kind`]).toBe("direct");
    });

    test("remembers a group's look apart from a two-person conversation's", async () => {
        const h = build();
        h.channelFacts[channelA] = memberFacts(channelA, { channel_type: "dm", room_kind: "group", member_count: 3 });
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        const key = rememberedChannelKey(tenant, person);
        expect(h.stored[`${key}:kind`]).toBe("group");
        expect(build({ stored: { [key]: channelA, [`${key}:kind`]: "group" } }).shell.reveal.state.kind).toBe("group");
    });

    test("stopped mid-load reveals nothing later and leaves no reveal timer", async () => {
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        const h = build();
        const starting = h.shell.start();
        await settle();

        await h.shell.stop();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        jest.advanceTimersByTime(revealCeilingMs * 2);

        expect(h.shell.reveal.state.isSidebarRevealed).toBe(false);
        expect(h.shell.reveal.state.isMainRevealed).toBe(false);
        // the first paint's marks stand as they were when it stopped
        expect(h.shell.reveal.state.isSkeletonShown).toBe(true);
    });
});

describe("the live cut", () => {
    afterEach(() => {
        jest.useRealTimers();
        jest.restoreAllMocks();
    });

    test("a membership change in the channel on screen fetches a new token for the open socket", async () => {
        const h = await started();
        const before = { ...h.counts };

        personal(h, "membership.changed", { channel_id: channelA });
        await settle();

        expect(h.counts.mints).toBe(before.mints + 1);
        expect(h.counts.setAuths).toBe(before.setAuths + 1);
    });

    test("a recheck and a membership change together fetch one token, not two", async () => {
        const h = await started();
        const before = h.counts.mints;

        personal(h, "membership.changed", { channel_id: channelA });
        personal(h, "session.recheck", {});
        await settle();

        expect(h.counts.mints).toBe(before + 1);
    });

    test("a membership change in another channel only reloads the list", async () => {
        const h = await started();
        const before = { ...h.counts };

        personal(h, "membership.changed", { channel_id: channelB });
        await settle();

        expect(h.counts.mints).toBe(before.mints);
        expect(h.counts.bootstraps).toBe(before.bootstraps + 1);
    });

    // More than a hundred people lost a room in one sync. The words must stop at once, so the token
    // does not wait; the list would otherwise be read by every open page in the same second.
    test.each([
        ["the room on screen", "membership.changed", { channel_id: channelA, many: true }, 1],
        ["another room", "membership.changed", { channel_id: channelB, many: true }, 0],
        ["several rooms", "session.recheck", { many: true }, 1]
    ])("told with many others that %s is lost, the page asks for its token at once and reads the list once, after a wait", async (_lost, event, payload, mints) => {
        const h = build();
        h.bootstrap.value = { channels: [{ channel_id: channelA, is_member: true } as SidebarRow, { channel_id: channelB, is_member: true } as SidebarRow] };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        const before = { ...h.counts };

        personal(h, event, payload);
        await settle();
        expect(h.counts.mints).toBe(before.mints + mints);
        if (mints === 1) {
            const open = topicOf(h, channelTopic(tenant, channelA));
            open.listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
            open.status?.("CLOSED");
            await settle();
            expect(h.shell.state.activeChannelId).toBeNull();
        }
        jest.advanceTimersByTime(2_400);
        await settle();
        expect(h.counts.bootstraps).toBe(before.bootstraps);

        jest.advanceTimersByTime(200);
        await settle();
        expect(h.counts.bootstraps).toBe(before.bootstraps + 1);
        expect(h.counts.mints).toBe(before.mints + mints);
    });

    // One of the rooms lost may be a public one that is still on screen, where Join must come back.
    test("a recheck offers Join in the public room on screen the person is no longer in", async () => {
        const h = await started();
        expect(h.shell.rooms.state.facts[channelA]?.is_member).toBe(true);

        h.channelFacts[channelA] = memberFacts(channelA, { is_member: false, is_public: true, can_post: false, can_post_code: "authz.join_required" });
        personal(h, "session.recheck", {});
        await settle();

        expect(h.shell.rooms.state.facts[channelA]).toEqual(expect.objectContaining({ is_member: false, can_post_code: "authz.join_required" }));
    });

    // The room's own read and Realtime can both refuse it.
    test("a recheck that lost the person the room on screen says so once", async () => {
        const h = await started();
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        h.heldFacts[channelA] = deferred<Response>();
        h.heldFacts[channelA].resolve(fakeResponse(403, { code: "42501", message: "authz.not_readable" }));

        personal(h, "session.recheck", { many: true });
        topicOf(h, channelTopic(tenant, channelA)).listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
        await settle();

        expect(h.shell.state.activeChannelId).toBeNull();
        expect(h.shell.state.errors.map(e => [e.code, e.channelId])).toEqual([["rt.read_revoked", channelA]]);
    });

    test("a change to the channel on screen fetches a new token after a random wait of up to five seconds", async () => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        const before = h.counts.mints;

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event: "channel.changed", payload: { channel_id: channelA } });
        await settle();
        jest.advanceTimersByTime(2_400);
        await settle();
        expect(h.counts.mints).toBe(before);

        jest.advanceTimersByTime(200);
        await settle();
        expect(h.counts.mints).toBe(before + 1);
    });

    test("a refresh Rock refuses leaves every topic and shows the gate", async () => {
        const h = await started();
        h.mintGate.value = "banned";

        personal(h, "session.recheck", {});
        await settle();

        expect(h.removed.sort()).toEqual([channelTopic(tenant, channelA), personalTopic(tenant, person), `t:${tenant}:badges`].sort());
        expect(h.shell.state.phase).toBe("refused");
        expect(h.shell.state.gate).toBe("banned");
    });

    // The person signs out of every desktop app, this one with them. Rock ended the sign-in, so chat
    // leaves at once: a refresh out since before that still gets a good token, which must not keep
    // chat open. What was being written stays for the same person's next sign-in.
    test("signing out of the desktop apps closes chat at once, whatever a refresh already out answers, and keeps the drafts", async () => {
        const ended = deferred<{ code: string }>();
        const h = await started({ endDesktopSignIns: () => ended.promise, signInMark: () => ({ owner: person, kept: true }) });
        h.shell.drafts.write(channelA, "half a thought");
        const held = h.heldExchange.value = deferred<void>();
        personal(h, "session.recheck", {});
        await settle();

        const signingOut = h.shell.signOutApps();
        expect(h.shell.state.appSignOut).toBe("busy");
        ended.resolve({ code: "ok" });
        await signingOut;
        await settle();
        expect([h.shell.state.phase, h.shell.state.gate]).toEqual(["refused", "sign_in_required"]);

        const before = { ...h.counts };
        held.resolve();
        await settle();
        expect([h.shell.state.phase, h.shell.state.gate]).toEqual(["refused", "sign_in_required"]);
        expect([h.counts.mints, h.counts.setAuths]).toEqual([before.mints, before.setAuths]);
        expect(JSON.stringify(h.stored)).toContain("half a thought");
    });

    test.each(["door.unavailable", "door.unreachable"])("a sign-out Rock did not confirm (%s) leaves chat as it was and is held until it is asked again or let go", async code => {
        const asked = jest.fn(async () => ({ code }));
        const h = await started({ endDesktopSignIns: asked });
        const before = h.counts.mints;

        await h.shell.signOutApps();

        expect([h.shell.state.phase, h.shell.state.appSignOut, h.counts.mints]).toEqual(["ready", "failed", before]);

        const again = h.shell.signOutApps();
        expect(h.shell.state.appSignOut).toBe("busy");
        void h.shell.signOutApps();
        await again;
        expect(asked).toHaveBeenCalledTimes(2);
        expect(h.shell.state.appSignOut).toBe("failed");

        h.shell.dismissAppSignOut();
        expect(h.shell.state.appSignOut).toBe("none");
    });

    test("when a sign-in expires the page stays and the same person gets their draft back", async () => {
        const signInMark = (): { owner: string, kept: boolean } => ({ owner: person, kept: true });
        const h = await started({ signInMark });
        h.shell.drafts.write(channelA, "half a thought");
        h.shell.drafts.flush();
        h.mintGate.value = "sign_in_required";

        personal(h, "session.recheck", {});
        await settle();

        expect(h.shell.state.gate).toBe("sign_in_required");
        expect(h.reloads.count).toBe(0);
        await h.shell.stop();

        const again = await started({ signInMark, stored: h.stored });
        expect(again.shell.drafts.of(channelA).text).toBe("half a thought");
        await again.shell.stop();
    });

    test("a refreshed token that names another person, after a merge, reloads the page", async () => {
        const h = await started();
        h.tokenPerson.value = "a0000099-0000-4000-8000-000000000000";

        personal(h, "session.recheck", {});
        await settle();

        expect(h.reloads.count).toBe(1);
    });

    test("a desktop retires the old person's alerts before the reload after a merge", async () => {
        const h = await started({ push: { ...fakeBrowserPush({ value: "denied" }), desktopDevice: async () => ({ token: "local", id: "device" }) } });
        expect(h.shell.state.alertOwner).toBe(`${tenant}:${person}`);
        h.tokenPerson.value = "a0000099-0000-4000-8000-000000000000";
        personal(h, "session.recheck", {});
        await settle();
        expect(h.shell.state.alertOwner).toBeUndefined();
        expect(h.reloads.count).toBe(1);
        await h.shell.stop();
    });

    test("a refreshed token that names the same person does not reload the page", async () => {
        const h = await started();
        h.tokenPerson.value = person;

        personal(h, "session.recheck", {});
        await settle();

        expect(h.reloads.count).toBe(0);
    });

    test("a refresh keeps the one platform client and its socket", async () => {
        const h = await started();
        const before = h.counts.mints;

        personal(h, "session.recheck", {});
        await settle();

        expect(h.counts.mints).toBe(before + 1);
        expect(h.counts.clients).toBe(1);
        expect(h.removed).toEqual([]);
    });

    test("a channel Realtime closes as no longer readable tells the person and reloads the list", async () => {
        const h = await started();
        const before = h.counts.bootstraps;
        const open = topicOf(h, channelTopic(tenant, channelA));

        open.listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
        open.status?.("CLOSED");
        await settle();

        expect(h.shell.state.errors.map(e => e.code)).toContain("rt.read_revoked");
        expect(h.counts.bootstraps).toBe(before + 1);
    });

    test("a wait begun before the shell stops never fetches a token after it", async () => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        const before = h.counts.mints;

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event: "channel.changed", payload: { channel_id: channelA } });
        await settle();
        await h.shell.stop();
        jest.advanceTimersByTime(10_000);
        await settle();

        expect(h.counts.mints).toBe(before);
    });

    test("a channel whose read was revoked is no longer the open one, so choosing it again opens it", async () => {
        const h = await started();
        const open = topicOf(h, channelTopic(tenant, channelA));

        open.listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
        await settle();
        expect(h.shell.state.activeChannelId).toBeNull();

        const joinsBefore = h.joined.length;
        const reopening = h.shell.selectChannel(channelA);
        await settle();
        while (h.history[channelA]?.length) {
            answerHistory(h, channelA, 11);
            await settle();
        }
        await reopening;

        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.joined.slice(joinsBefore)).toEqual([channelTopic(tenant, channelA)]);
    });

    describe("the notice of a lost read", () => {
        const listed = (channelId: string): Partial<SidebarRow> => ({ channel_id: channelId, is_member: true });
        const lost = (h: ReturnType<typeof build>): string[] => h.shell.state.errors.filter(e => e.code === "rt.read_revoked").map(e => e.channelId ?? "");

        function revoke(h: ReturnType<typeof build>, room: string): void {
            topicOf(h, channelTopic(tenant, room)).listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
        }

        async function lose(rows: Partial<SidebarRow>[]): Promise<ReturnType<typeof build>> {
            const h = await started();
            h.bootstrap.value = { channels: rows };
            revoke(h, channelA);
            await settle();
            expect(lost(h)).toEqual([channelA]);
            return h;
        }

        test("goes once the list names the room again, and stays while it does not", async () => {
            const h = await lose([listed(channelB)]);
            personal(h, "membership.changed", { channel_id: channelA });
            await settle();
            expect(lost(h)).toEqual([channelA]);

            h.bootstrap.value = { channels: [listed(channelA), listed(channelB)] };
            personal(h, "membership.changed", { channel_id: channelA });
            await settle();
            expect(lost(h)).toEqual([]);
        });

        test("goes once the room opens, though no list names it", async () => {
            const h = await lose([listed(channelB)]);

            const reopening = h.shell.selectChannel(channelA);
            await settle();
            while (h.history[channelA]?.length) {
                answerHistory(h, channelA, 11);
                await settle();
            }
            await reopening;

            expect(h.shell.state.activeChannelId).toBe(channelA);
            expect(lost(h)).toEqual([]);
        });

        test("speaks of the room lost last, so an earlier one coming back leaves it", async () => {
            const h = await lose([listed(channelB)]);
            const opening = h.shell.selectChannel(channelB);
            await settle();
            answerHistory(h, channelB, 11);
            await opening;
            topicOf(h, channelTopic(tenant, channelB)).status?.("SUBSCRIBED");
            await settle();
            expect(lost(h)).toEqual([channelA]);
            h.bootstrap.value = { channels: [listed(channelA)] };
            revoke(h, channelB);
            await settle();

            expect(lost(h)).toEqual([channelB]);
        });
    });

    test("once Rock refuses a refresh, choosing a channel joins nothing", async () => {
        const h = await started();
        h.mintGate.value = "banned";
        personal(h, "session.recheck", {});
        await settle();
        const joinsBefore = h.joined.length;

        void h.shell.selectChannel(channelB);
        await settle();

        expect(h.joined.slice(joinsBefore)).toEqual([]);
    });

    test("an open still loading when its channel is revoked does not take the channel back", async () => {
        const h = await started();
        const toB = h.shell.selectChannel(channelB);
        await settle();
        const b = topicOf(h, channelTopic(tenant, channelB));
        b.status?.("SUBSCRIBED");
        await settle();

        b.listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
        await settle();
        while (h.history[channelB]?.length) {
            answerHistory(h, channelB, 21);
            await settle();
        }
        h.saves.forEach(save => save.answer.resolve(fakeResponse(200, { read_cursor: save.messageId, last_message_id: save.messageId })));
        await toB;
        await settle();

        expect(h.shell.state.activeChannelId).toBeNull();
        expect(Object.values(h.stored)).not.toContain(channelB);
    });

    test("a shell stopped while it signs in joins nothing", async () => {
        const h = build();
        const starting = h.shell.start();
        await h.shell.stop();
        await settle();
        while (h.history[channelA]?.length) {
            answerHistory(h, channelA, 10);
            await settle();
        }
        await starting;

        expect(h.joined).toEqual([]);
    });

    test("closing stops refreshes before the last save, and the save still carries the token", async () => {
        const h = await started();
        h.shell.seen(10);
        const before = h.counts.mints;

        const stopping = h.shell.stop();
        await settle();
        personal(h, "session.recheck", {});
        await settle();
        h.saves.forEach(save => save.answer.resolve(fakeResponse(200, { read_cursor: save.messageId, last_message_id: save.messageId })));
        await stopping;

        expect(h.counts.mints).toBe(before);
        expect(h.saves.map(save => save.token)).toEqual(["Bearer platform"]);
    });
});

describe("what the platform may send a released client", () => {
    afterEach(() => {
        jest.useRealTimers();
        jest.restoreAllMocks();
    });

    test("the sidebar arrives as an object holding its rows", async () => {
        const row = { channel_id: channelA, name: "General" };
        const h = build();
        h.bootstrap.value = { channels: [row] };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        expect(h.shell.channels.rows).toEqual([row]);
    });

    test("an event name it does not know is ignored on either topic", async () => {
        const h = await started();
        const before = { ...h.counts };

        personal(h, "something.new", { id: 1 });
        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event: "something.else", payload: { id: 2 } });
        await settle();

        expect(h.counts).toEqual(before);
        expect(h.shell.state.errors).toEqual([]);
    });

    test.each(["personal", "channel"])("a resync on the %s topic reloads the sidebar and the open channel", async where => {
        const h = await started();
        const refreshBadges = jest.spyOn(h.shell.nameBadges, "resync");
        const before = { ...h.counts };
        const pendingBefore = h.history[channelA]?.length ?? 0;

        tellToReadAgain(h, where === "personal" ? undefined : {});
        await settle();

        expect(refreshBadges).toHaveBeenCalledTimes(1);
        expect(h.counts.bootstraps).toBe(before.bootstraps + 1);
        expect(h.history[channelA]?.length ?? 0).toBe(pendingBefore + 1);
        expect(h.counts.mints).toBe(before.mints);
    });

    test.each(["one after the other", "both topics"])("pages told to read again read once each, within 20 seconds, a second telling joining the wait (%s)", async how => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(0.99);
        const before = h.counts.bootstraps;

        personal(h, "resync", {});
        jest.advanceTimersByTime(15_000);
        if (how === "both topics") {
            topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event: "resync", payload: {} });
        }
        else {
            personal(h, "resync", {});
        }
        await settle();
        expect(h.counts.bootstraps).toBe(before);

        jest.advanceTimersByTime(5_000);
        await settle();
        expect(h.counts.bootstraps).toBe(before + 1);

        jest.advanceTimersByTime(20_000);
        await settle();
        expect(h.counts.bootstraps).toBe(before + 1);
        await h.shell.stop();
    });

    test("a page closed or handed to somebody else while it waits to read again reads nothing", async () => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        personal(h, "resync", {});
        const before = { ...h.counts };

        await h.shell.stop();
        jest.advanceTimersByTime(20_000);
        await settle();

        expect(h.counts).toEqual(before);
    });

    test("a resync forgets the @ picker's held people, since who is in each room may have changed", async () => {
        const h = await started();
        const forget = jest.spyOn(h.shell.mentions, "resync");

        tellToReadAgain(h);
        await settle();

        expect(forget).toHaveBeenCalledTimes(1);
    });

    test("after a resync reloads the open channel, it catches up from that page", async () => {
        const h = await started();
        // the join's own catch-up first
        while (h.history[channelA]?.length) {
            answerHistory(h, channelA, 10);
            await settle();
        }

        tellToReadAgain(h);
        await settle();
        answerHistory(h, channelA, 10);
        await settle();

        expect(h.history[channelA]?.length ?? 0).toBe(1);
    });

    test("a resync whose channel was left while its page was on the way catches nothing up for it", async () => {
        const h = await started();
        while (h.history[channelA]?.length) {
            answerHistory(h, channelA, 10);
            await settle();
        }

        tellToReadAgain(h);
        await settle();
        // the person moves to another channel before the reload of the first one answers
        const toB = h.shell.selectChannel(channelB);
        await settle();
        answerHistory(h, channelA, 10);
        await settle();

        expect(h.history[channelA]?.length ?? 0).toBe(0);
        while (h.history[channelB]?.length) {
            answerHistory(h, channelB, 20);
            await settle();
        }
        await toB;
    });

    /** Realtime's words about the open channel, which this client does not know. */
    function unknownError(h: ReturnType<typeof build>): void {
        topicOf(h, channelTopic(tenant, channelA)).listeners["system"]?.({ status: "error", message: "PolicyChanged: you may not read this any more" });
    }

    test("a Realtime error it cannot classify fetches a new token, reloads the sidebar and so rechecks access, after a random wait of two and a half to five seconds", async () => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        const before = { ...h.counts };

        unknownError(h);
        await settle();
        jest.advanceTimersByTime(3_700);
        await settle();
        expect(h.counts.mints).toBe(before.mints);
        expect(h.counts.bootstraps).toBe(before.bootstraps);

        jest.advanceTimersByTime(100);
        await settle();
        expect(h.counts.mints).toBe(before.mints + 1);
        expect(h.counts.setAuths).toBe(before.setAuths + 1);
        expect(h.counts.bootstraps).toBe(before.bootstraps + 1);
    });

    test("an unknown error that comes back for every new token waits twice as long each time, up to five minutes, one exchange per wait", async () => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(1);
        // The list reads count the rechecks here, so the list's mend clock, which reads while
        // Realtime answers with these words, is set past the ten minutes this runs.
        h.exchangeSettings.value = { limits: { ...platformLimits, list_mend_ms: 3_600_000 } };
        const before = { ...h.counts };
        const open = topicOf(h, channelTopic(tenant, channelA));

        // Each new token is answered with the same words at once, a burst of them each time, the
        // burst counting as one.
        // the last would be 320 s uncapped; the fixture's session ends soon after it
        const waits = [5_000, 10_000, 20_000, 40_000, 80_000, 160_000, 300_000];
        for (const [index, waitMs] of waits.entries()) {
            for (let i = 0; i < 10; i++) {
                unknownError(h);
            }
            // The room's topic joins again after each burst: a live connection left down has the
            // page poll the list on a clock of its own, which is not what this counts.
            open.status?.("SUBSCRIBED");
            await settle();
            // A good renewal reads the sidebar, which counts the rechecks. In the last round the
            // fixture's session starts a renewal of its own, which the recheck joins and which
            // never answers here, so only that nothing comes before the capped wait is counted.
            jest.advanceTimersByTime(waitMs - 1);
            await settle();
            expect(h.counts.bootstraps).toBe(before.bootstraps + index);
            jest.advanceTimersByTime(1);
            await settle();
            if (index < waits.length - 1) {
                expect(h.counts.bootstraps).toBe(before.bootstraps + index + 1);
            }
        }
    });

    test("the waits start over at five seconds after ten quiet minutes", async () => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(1);
        const before = { ...h.counts };

        for (const waitMs of [5_000, 10_000, 20_000]) {
            unknownError(h);
            jest.advanceTimersByTime(waitMs);
            await settle();
        }
        expect(h.counts.mints).toBe(before.mints + 3);

        jest.advanceTimersByTime(600_001);
        unknownError(h);
        jest.advanceTimersByTime(5_000);
        await settle();
        expect(h.counts.mints).toBe(before.mints + 4);
    });

    test("words that keep coming during a wait join it rather than start it again, so the recheck still comes", async () => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        const before = { ...h.counts };

        // one every second for ten seconds: the first wait, 3.75 s, ends inside it, and the next
        // words begin a wait of 7.5 s that ends after it
        for (let second = 0; second < 10; second++) {
            unknownError(h);
            jest.advanceTimersByTime(1_000);
            await settle();
        }

        expect(h.counts.mints).toBe(before.mints + 1);
        expect(h.counts.bootstraps).toBe(before.bootstraps + 1);
    });

    test("words that arrive after the shell stopped fetch no token and read no sidebar", async () => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        const before = { ...h.counts };

        await h.shell.stop();
        unknownError(h);
        jest.advanceTimersByTime(600_000);
        await settle();

        expect(h.counts.mints).toBe(before.mints);
        expect(h.counts.bootstraps).toBe(before.bootstraps);
    });

    test("an unknown error's wait begun before the shell stops never fetches a token or the sidebar after it", async () => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        const before = { ...h.counts };

        unknownError(h);
        await settle();
        await h.shell.stop();
        jest.advanceTimersByTime(10_000);
        await settle();

        expect(h.counts.mints).toBe(before.mints);
        expect(h.counts.bootstraps).toBe(before.bootstraps);
    });

    test("an unknown error that joins a channel change's wait reads the sidebar with its one token", async () => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        const before = { ...h.counts };

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event: "channel.changed", payload: { channel_id: channelA } });
        unknownError(h);
        await settle();
        jest.advanceTimersByTime(2_500);
        await settle();

        expect(h.counts.mints).toBe(before.mints + 1);
        expect(h.counts.bootstraps).toBe(before.bootstraps + 1);
    });

    test("a channel change does not wait out the minutes that words which keep coming back do", async () => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        // the list's own clock and a poll without a connection would fetch and read too
        h.exchangeSettings.value = { limits: { ...platformLimits, list_mend_ms: 3_600_000 } };
        for (const waitMs of [5_000, 10_000, 20_000, 40_000, 80_000]) {
            unknownError(h);
            topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
            jest.advanceTimersByTime(waitMs);
            await settle();
        }
        unknownError(h);
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        // the good token of this wait reads the list too, which tells it from the session's own renewals
        const before = h.counts.bootstraps;

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event: "channel.changed", payload: { channel_id: channelA } });
        jest.advanceTimersByTime(5_000);
        await settle();
        expect(h.counts.bootstraps).toBe(before + 1);

        jest.advanceTimersByTime(160_000);
        await settle();
        expect(h.counts.bootstraps).toBe(before + 1);
    });

    test("words it knows are handled at once and fetch no token", async () => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        const before = { ...h.counts };

        topicOf(h, channelTopic(tenant, channelA)).listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
        await settle();
        expect(h.shell.state.errors.map(e => e.code)).toContain("rt.read_revoked");
        expect(h.counts.bootstraps).toBe(before.bootstraps + 1);

        jest.advanceTimersByTime(10_000);
        await settle();
        expect(h.counts.mints).toBe(before.mints);
        expect(h.counts.bootstraps).toBe(before.bootstraps + 1);
    });

    test("the waited refresh is shared with a recheck still out when it fires", async () => {
        const h = await started();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        const before = { ...h.counts };

        unknownError(h);
        jest.advanceTimersByTime(3_750);
        personal(h, "session.recheck", {});
        await settle();

        expect(h.counts.mints).toBe(before.mints + 1);
        expect(h.counts.bootstraps).toBe(before.bootstraps + 1);
    });
});

// While the connection is lost the banner says so, and a call that could not reach the platform
// for the same reason is part of that outage, not a failure of its own worth a toast.
describe("an outage", () => {
    /** Starts the shell with channel A open at a page that has older messages behind it. */
    async function startedWithOlder(): Promise<ReturnType<typeof build>> {
        const h = build();
        const starting = h.shell.start();
        await settle();
        h.history[channelA]?.shift()?.resolve(fakeResponse(200, { ...page(10), has_more: true }));
        await starting;
        await settle();
        return h;
    }

    /** Asks the open room's older page and has the server fault with no code of ours. */
    async function olderPageFaults(h: ReturnType<typeof build>): Promise<string> {
        const outcome = h.shell.loadOlder().then(() => "landed", () => "failed");
        await settle();
        h.history[channelA]?.shift()?.resolve(fakeResponse(500, { message: "down" }));
        const result = await outcome;
        await settle();
        return result;
    }

    // A started session keeps its token through an outage, so Realtime may say the token has
    // expired while the owner waits; only a refusal ends the session, never Realtime's words.
    test("Realtime's \"Token has expired\" during the outage's wait does not end the session or say so", async () => {
        const h = await startedWithOlder();
        h.bootstrap.value = new TypeError("Failed to fetch");
        h.fireOffline();
        await settle();
        const personalTopicOf = topicOf(h, personalTopic(tenant, person));

        personalTopicOf.listeners["system"]?.({ status: "error", message: "Token has expired 1 seconds ago" });
        personalTopicOf.status?.("CHANNEL_ERROR", new Error("Token has expired 1 seconds ago"));
        await settle();

        expect(h.shell.state.phase).toBe("ready");
        expect(h.shell.state.connection.cause).toBe("offline");
        expect(h.shell.state.errors.filter(e => e.severity === "session")).toEqual([]);
        expect(h.shell.state.errors.map(e => e.code)).not.toContain("rt.token_expired");
    });

    // A room chosen while chat cannot reach its server stays chosen, drawn with nothing loaded under
    // the strip, never "Choose a conversation."; chat back opens it, joined, read and tracked.
    test("a room chosen while chat cannot reach its server stays chosen, and opens once chat is back", async () => {
        const h = await startedWithOlder();
        h.bootstrap.value = new TypeError("Failed to fetch");
        h.fireOffline();
        await settle();
        expect(h.shell.state.connection.cause).toBe("offline");

        // offline, the room's facts and its history both reach nothing
        const facts = h.heldFacts[channelB] = deferred<Response>();
        const toB = h.shell.selectChannel(channelB);
        await settle();
        facts.reject(new TypeError("Failed to fetch"));
        h.history[channelB]?.shift()?.reject(new TypeError("Failed to fetch"));
        expect(await toB).toBe("failed");
        await settle();
        expect(h.shell.state.activeChannelId).toBe(channelB);

        delete h.heldFacts[channelB];
        h.bootstrap.value = { channels: [{ channel_id: channelA } as SidebarRow, { channel_id: channelB } as SidebarRow] };
        h.shell.connection.retry();
        await settle();
        expect(h.shell.state.connection.cause).toBe("ok");
        answerHistory(h, channelB, 20);
        await settle();

        expect(h.shell.state.activeChannelId).toBe(channelB);
        expect(h.shell.timelines.state(channelB).messages.map(m => m.id)).toEqual([20]);
        expect(h.history[channelB] ?? []).toEqual([]);
    });

    // The blocked list's waiting line promises it will load when chat is back, so recovery reads
    // a list the connection failed again, as it does the open panels.
    test("chat back reads again a blocked list the connection failed", async () => {
        const h = await startedWithOlder();
        h.bootstrap.value = new TypeError("Failed to fetch");
        h.blocksAnswer.value = new TypeError("Failed to fetch");

        await h.shell.blocks.load();
        await settle();
        expect(h.shell.blocks.state.listState).toBe("failed");
        expect(h.shell.state.connection.cause).toBe("offline");

        h.bootstrap.value = [];
        h.blocksAnswer.value = { people: [], blocked_aliases: [] };
        h.shell.connection.retry();
        await settle();

        expect(h.shell.state.connection.cause).toBe("ok");
        expect(h.blockCalls.map(c => c.name)).toEqual(["chat_list_blocks", "chat_list_blocks"]);
        expect(h.shell.blocks.state.listState).toBe("loaded");
    });

    // Your AI's pages promise the same.
    test("chat back reads again what a person's AI did, which the connection failed", async () => {
        const h = await startedWithOlder();
        h.bootstrap.value = new TypeError("Failed to fetch");
        h.listAnswers["chat_ai_list_activity"] = () => Promise.reject(new TypeError("Failed to fetch"));
        await h.shell.ai.settings.loadActivity();
        await settle();
        expect(h.shell.ai.settings.state.activityError).not.toBeNull();
        expect(h.shell.state.connection.cause).toBe("offline");

        h.bootstrap.value = [];
        h.listAnswers["chat_ai_list_activity"] = { items: [], has_more: false };
        h.shell.connection.retry();
        await settle();

        expect(h.shell.ai.settings.state.activityError).toBeNull();
        expect(h.shell.ai.settings.state.activity).toEqual([]);
    });

    // While the whole chat's strip shows, it is what explains a failure the connection may have
    // caused, so such a failure adds no toast beside it, and none is left once chat is back.
    test("a call that cannot reach the platform while the strip shows the outage adds no toast, during it or after", async () => {
        const h = await startedWithOlder();
        h.bootstrap.value = new TypeError("Failed to fetch");
        const before = h.counts.bootstraps;

        // a sidebar read cannot reach the platform, and the owner's one check read cannot either
        personal(h, "membership.changed", { channel_id: channelB });
        await settle();

        expect(h.shell.state.connection).toEqual({ cause: "offline", isFirstLoad: false, isTrying: false });
        expect(h.counts.bootstraps).toBe(before + 2);
        expect(h.probes).toHaveLength(1);
        expect(h.shell.state.errors).toEqual([]);

        expect(await olderPageFaults(h)).toBe("failed");
        expect(h.shell.state.errors).toEqual([]);

        h.bootstrap.value = [];
        h.shell.connection.retry();
        await settle();

        expect(h.shell.state.connection.cause).toBe("ok");
        expect(h.shell.state.errors).toEqual([]);
    });

    // A live connection that drops says nothing of whether chat reaches its server, so no state
    // shows; the header's catch-up line says the room is behind from the join that follows until
    // its catch-up is in, since what was sent meanwhile is missing until then.
    test("a drop before the open room's first join is confirmed leaves the room behind once back, until its catch-up is in", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        const open = topicOf(h, channelTopic(tenant, channelA));

        open.status?.("CHANNEL_ERROR", new Error("channel error: connection lost"));
        await settle();
        expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });

        open.status?.("SUBSCRIBED");
        await settle();

        expect(h.shell.state.connection.cause).toBe("ok");
        expect(h.shell.timelines.state(channelA).isBehind).toBe(true);

        answerHistory(h, channelA, 11);
        await settle();

        expect(h.shell.timelines.state(channelA).messages.map(m => m.id)).toEqual([10, 11]);
        expect(h.shell.timelines.state(channelA).isBehind).toBe(false);
    });

    // A failure the connection may have caused whose check was answered stays the place's, its
    // toast; once the whole chat's state turns on, the state explains it and the toast is taken back.
    test("one that failed just before the outage was noticed is taken back once the strip explains it", async () => {
        const h = await startedWithOlder();

        expect(await olderPageFaults(h)).toBe("failed");
        expect(h.shell.state.errors.map(e => e.code)).toEqual(["rpc.server_error"]);
        expect(h.shell.state.connection.cause).toBe("ok");

        h.fireOffline();
        await settle();

        expect(h.shell.state.connection.cause).toBe("offline");
        expect(h.shell.state.errors).toEqual([]);
    });

    // One failure is not an outage: the owner checks with one sidebar read, and when that is
    // answered nothing is shown for the whole chat and the place keeps its own toast.
    test("with the connection healthy, a call that cannot reach the platform still toasts", async () => {
        const h = await startedWithOlder();
        const before = h.counts.bootstraps;

        expect(await olderPageFaults(h)).toBe("failed");

        expect(h.shell.state.errors.map(e => e.code)).toEqual(["rpc.server_error"]);
        expect(h.counts.bootstraps).toBe(before + 1);
        // the probe is asked beside the check, its answer unread once the check passes
        expect(h.probes).toHaveLength(1);
        expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
    });
});

// A room whose first page could not be read stays the room chosen, whatever the cause, unless the
// platform refused it: its feed says why from the failure the timeline keeps, and one way reads it
// again, shared by a second tap, the feed's Try again and chat coming back.
describe("a room whose first page could not be read", () => {
    const fetchFailed = (): TypeError => new TypeError("Failed to fetch");
    const historyReads = (h: ReturnType<typeof build>, channelId: string): number => h.historyCalls.filter(c => c.p_channel_id === channelId).length;

    test("one the connection may have failed while chat is reached stays chosen with its failure, and Try again draws its rows", async () => {
        const h = await started();

        const toB = h.shell.selectChannel(channelB);
        await settle();
        h.history[channelB]?.shift()?.reject(fetchFailed());
        expect(await toB).toBe("failed");
        await settle();

        // the owner's check read the sidebar and was answered, so no state shows for the whole chat
        expect(h.shell.state.connection.cause).toBe("ok");
        expect(h.shell.state.activeChannelId).toBe(channelB);
        expect(h.shell.timelines.state(channelB).loadError).toEqual(expect.objectContaining({ code: "rpc.transport" }));

        const again = h.shell.reloadChannel(channelB);
        await settle();
        expect(h.shell.timelines.state(channelB).loadError).toBeNull();
        answerHistory(h, channelB, 20);

        expect(await again).toBe("opened");
        expect(h.shell.timelines.state(channelB).messages.map(m => m.id)).toEqual([20]);
        expect(historyReads(h, channelB)).toBe(2);
    });

    test("a second tap on a room that failed reads it once and draws its rows; a tap while it is still opening reads nothing more", async () => {
        const h = await started();

        const toB = h.shell.selectChannel(channelB);
        await settle();
        h.history[channelB]?.shift()?.reject(fetchFailed());
        await toB;
        await settle();

        const tapped = h.shell.selectChannel(channelB);
        await settle();
        expect(historyReads(h, channelB)).toBe(2);

        const tappedAgain = h.shell.selectChannel(channelB);
        await settle();
        expect(historyReads(h, channelB)).toBe(2);

        answerHistory(h, channelB, 20);
        expect(await tapped).toBe("opened");
        expect(await tappedAgain).toBe("opened");
        expect(h.shell.timelines.state(channelB).messages.map(m => m.id)).toEqual([20]);
        expect(historyReads(h, channelB)).toBe(2);
    });

    test("chat coming back while a room is opening shares that open: one history read in all, and the room opens", async () => {
        const h = await started();
        h.bootstrap.value = fetchFailed();
        h.fireOffline();
        await settle();
        expect(h.shell.state.connection.cause).toBe("offline");

        const toB = h.shell.selectChannel(channelB);
        await settle();
        expect(historyReads(h, channelB)).toBe(1);

        h.bootstrap.value = { channels: [{ channel_id: channelA } as SidebarRow, { channel_id: channelB } as SidebarRow] };
        h.shell.connection.retry();
        await settle();
        expect(h.shell.state.connection.cause).toBe("ok");
        expect(historyReads(h, channelB)).toBe(1);

        answerHistory(h, channelB, 20);
        expect(await toB).toBe("opened");
        await settle();

        expect(h.shell.state.activeChannelId).toBe(channelB);
        expect(h.shell.timelines.state(channelB).messages.map(m => m.id)).toEqual([20]);
        expect(historyReads(h, channelB)).toBe(1);
    });

    test("one answered with our code stays chosen with the server's words, and Try again reads it again", async () => {
        const h = await started();

        const toB = h.shell.selectChannel(channelB);
        await settle();
        h.history[channelB]?.shift()?.resolve(fakeResponse(429, { code: "PT429", message: "rpc.rate_limited", hint: "You're asking too quickly. Wait a moment and try again." }));
        expect(await toB).toBe("failed");
        await settle();

        expect(h.shell.state.activeChannelId).toBe(channelB);
        expect(h.shell.timelines.state(channelB).loadError).toEqual(expect.objectContaining({ code: "rpc.rate_limited", text: "You're asking too quickly. Wait a moment and try again." }));

        const again = h.shell.reloadChannel(channelB);
        await settle();
        answerHistory(h, channelB, 20);
        expect(await again).toBe("opened");
        expect(h.shell.timelines.state(channelB).messages.map(m => m.id)).toEqual([20]);
    });

    test("one the platform refuses falls back to no room", async () => {
        const h = await started();

        const toB = h.shell.selectChannel(channelB);
        await settle();
        h.history[channelB]?.shift()?.resolve(fakeResponse(403, { code: "42501", message: "authz.not_readable" }));
        expect(await toB).toBe("refused");
        await settle();

        expect(h.shell.state.activeChannelId).toBeNull();
    });

    test("the first load's own room that fails with the sidebar answered stays chosen with its failure, and Try again draws its rows", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        h.history[channelA]?.shift()?.reject(fetchFailed());
        await starting;
        await settle();

        expect(h.shell.state.connection.cause).toBe("ok");
        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.shell.timelines.state(channelA).loadError).toEqual(expect.objectContaining({ code: "rpc.transport" }));

        const again = h.shell.reloadChannel(channelA);
        await settle();
        answerHistory(h, channelA, 10);
        expect(await again).toBe("opened");
        expect(h.shell.timelines.state(channelA).messages.map(m => m.id)).toEqual([10]);
    });

    // The owner's tries during the first load are the page load itself, which reads the room again;
    // each read that fails leaves the room chosen, never "Choose a conversation." under the state.
    test("the first load's own room that fails under an outage stays chosen, waiting, and opens once chat is back", async () => {
        const h = build();
        h.bootstrap.value = fetchFailed();
        const starting = h.shell.start();
        await settle();
        for (let reads = 0; reads < 5 && h.history[channelA]?.length; reads++) {
            h.history[channelA].shift()?.reject(fetchFailed());
            await settle();
        }
        await starting;
        await settle();

        expect(h.history[channelA] ?? []).toEqual([]);
        expect(h.shell.state.connection).toEqual(expect.objectContaining({ cause: "offline", isFirstLoad: true }));
        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.shell.timelines.state(channelA).loadError).toEqual(expect.objectContaining({ code: "rpc.transport" }));

        h.bootstrap.value = { channels: [{ channel_id: channelA } as SidebarRow] };
        h.shell.connection.retry();
        await settle();
        answerHistory(h, channelA, 10);
        await settle();

        expect(h.shell.state.connection.cause).toBe("ok");
        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.shell.timelines.state(channelA).messages.map(m => m.id)).toEqual([10]);
        expect(h.history[channelA] ?? []).toEqual([]);
    });

    test("choosing another room while a failed room reads again wins", async () => {
        const h = await started();

        const toB = h.shell.selectChannel(channelB);
        await settle();
        h.history[channelB]?.shift()?.reject(fetchFailed());
        await toB;
        await settle();

        const again = h.shell.reloadChannel(channelB);
        await settle();
        const toC = h.shell.selectChannel(channelC);
        await settle();
        answerHistory(h, channelC, 30);
        answerHistory(h, channelB, 20);

        expect(await toC).toBe("opened");
        expect(await again).toBe("superseded");
        await settle();
        expect(h.shell.state.activeChannelId).toBe(channelC);
    });
});

// The push worker asks a focused window whether the channel a push is for is already on screen,
// and hides the banner when it is; the app badge counts unread mentions in the rooms the sidebar
// lists, as the platform's mention push does, so reading a mention takes it off the icon.
describe("what the page tells push", () => {
    afterEach(() => {
        jest.restoreAllMocks();
    });

    test("a channel is on screen only when it is the open one and the page is visible", async () => {
        const h = await started();
        const shell = h.shell;

        expect(shell.isChannelOnScreen(channelA)).toBe(true);
        expect(shell.isChannelOnScreen("another-channel")).toBe(false);
    });

    test("a hidden page has nothing on screen", async () => {
        const h = await started();
        h.pageDocument.visibilityState = "hidden";

        expect(h.shell.isChannelOnScreen(channelA)).toBe(false);
    });

    /** The panes the frame says are out of view, which only the frame can see. */
    function hiddenPanesOf(shell: ChatShell): { conversation: boolean; thread: boolean } {
        return (shell.state as unknown as { hiddenPanes: { conversation: boolean; thread: boolean } }).hiddenPanes;
    }

    // A reply kept to its thread is on screen only while its thread is open in the drawer, so the
    // worker asks by the reply's root.
    type ThreadScreenShell = { isThreadOnScreen: (rootId: number) => boolean };

    test("a thread is on screen only while its root is open in the drawer and the page is visible", async () => {
        const h = await started();
        const shell = h.shell as unknown as ThreadScreenShell;

        expect(shell.isThreadOnScreen(40)).toBe(false);

        void h.shell.threads.openThread(channelA, 40);
        await settle();

        expect(shell.isThreadOnScreen(40)).toBe(true);
        expect(shell.isThreadOnScreen(41)).toBe(false);

        h.pageDocument.visibilityState = "hidden";
        expect(shell.isThreadOnScreen(40)).toBe(false);

        h.pageDocument.visibilityState = "visible";
        void h.shell.threads.closeThread();
        await settle();

        expect(shell.isThreadOnScreen(40)).toBe(false);
    });

    test("a thread open behind another pane, as a phone's list over it, is not on screen", async () => {
        const h = await started();
        const shell = h.shell as unknown as ThreadScreenShell;

        void h.shell.threads.openThread(channelA, 40);
        await settle();
        expect(shell.isThreadOnScreen(40)).toBe(true);

        // the frame says the pane that draws the thread is out of view
        hiddenPanesOf(h.shell).thread = true;
        expect(shell.isThreadOnScreen(40)).toBe(false);

        hiddenPanesOf(h.shell).thread = false;
        expect(shell.isThreadOnScreen(40)).toBe(true);
    });

    test("the open channel behind another pane, as a phone's list or thread over it, is not on screen", async () => {
        const h = await started();
        expect(h.shell.isChannelOnScreen(channelA)).toBe(true);

        // the frame says the pane that draws the conversation is out of view
        hiddenPanesOf(h.shell).conversation = true;
        expect(h.shell.isChannelOnScreen(channelA)).toBe(false);

        hiddenPanesOf(h.shell).conversation = false;
        expect(h.shell.isChannelOnScreen(channelA)).toBe(true);
    });

    /** A sidebar row of the given kind, read and named nowhere unless the cell says otherwise. */
    function badgeRow(channelId: string, roomKind: "channel" | "person" | "group", extra: Partial<SidebarRow> = {}): Partial<SidebarRow> {
        return { channel_id: channelId, name: channelId, room_kind: roomKind, is_member: true, is_unread: false, unread_count: 0, mention_count: 0, all_mention_count: 0, ...extra };
    }

    async function badgeOf(rows: Partial<SidebarRow>[]): Promise<number> {
        const h = build();
        h.bootstrap.value = { channels: rows };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        return h.shell.appBadge();
    }

    // What waits for the person: a conversation between people is addressed to them, so it counts
    // once however many messages it holds, as its dot shows; a channel counts only what named them.
    test("the badge counts each unread conversation between people once and each channel's mentions by name", async () => {
        const badge = await badgeOf([
            badgeRow(channelA, "channel"),
            badgeRow("youth", "channel", { is_unread: true, unread_count: 7, mention_count: 2 }),
            badgeRow("staff", "channel", { is_unread: true, unread_count: 3 }),
            badgeRow("ben", "person", { is_unread: true, unread_count: 5 }),
            badgeRow("trail-crew", "group", { is_unread: true, unread_count: 2, mention_count: 1 }),
            badgeRow("cara", "person", { unread_count: 0 })
        ]);

        expect(badge).toBe(4);
    });

    // A mention push's badge counts mentions by name, so the icon does too, or the two would
    // disagree; @all raises only the sidebar's own badge.
    test("the badge leaves out the @all mentions the sidebar's rows count", async () => {
        const badge = await badgeOf([
            badgeRow(channelA, "channel"),
            badgeRow("youth", "channel", { is_unread: true, mention_count: 2, all_mention_count: 4 }),
            badgeRow("staff", "channel", { is_unread: true, all_mention_count: 1 })
        ]);

        expect(badge).toBe(2);
    });

    test("the badge leaves out the conversation on screen, which is being read, and a room the person has not joined", async () => {
        const badge = await badgeOf([
            badgeRow(channelA, "person", { is_unread: true, unread_count: 4 }),
            badgeRow("youth", "channel", { is_member: false, is_public: true, mention_count: 3 }),
            badgeRow("ben", "person", { is_unread: true })
        ]);

        expect(badge).toBe(1);
    });
});

// A person who leaves chat for another tab sees what waits for them in the tab's title, "(3) Chat",
// counted as the app icon counts it, and Rock's own title again once they come back. The room
// left open counts too while the page is hidden, since nobody is reading it then.
describe("the tab's title", () => {
    const ben = "c00000b1-0000-4000-8000-000000000000";
    const youth = "c00000c1-0000-4000-8000-000000000000";

    /** A sidebar row of the given kind, read and named nowhere unless the cell says otherwise. */
    function titleRow(channelId: string, roomKind: "channel" | "person" | "group", extra: Partial<SidebarRow> = {}): Partial<SidebarRow> {
        return { channel_id: channelId, name: channelId, room_kind: roomKind, is_member: true, is_unread: false, unread_count: 0, mention_count: 0, all_mention_count: 0, read_cursor: 10, last_message_id: 10, ...extra };
    }

    async function startedWith(rows: Partial<SidebarRow>[], channel?: ShellOptions["channel"]): Promise<ReturnType<typeof build>> {
        const h = build({ channel });
        h.bootstrap.value = { channels: rows };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        return h;
    }

    async function hide(h: ReturnType<typeof build>): Promise<void> {
        h.pageDocument.visibilityState = "hidden";
        h.fireShown();
        await settle();
    }

    async function show(h: ReturnType<typeof build>): Promise<void> {
        h.pageDocument.visibilityState = "visible";
        h.fireShown();
        await settle();
    }

    test("while the page is hidden it counts what waits, and Rock's title comes back when the page is seen", async () => {
        const h = await startedWith([
            titleRow(channelA, "channel"),
            titleRow(ben, "person", { is_unread: true }),
            titleRow(youth, "channel", { is_unread: true, mention_count: 2 })
        ]);
        expect(h.pageDocument.title).toBe("Chat | Rock");

        await hide(h);
        expect(h.pageDocument.title).toBe("(3) Chat | Rock");

        await show(h);
        expect(h.pageDocument.title).toBe("Chat | Rock");
    });

    test("a hidden page with nothing waiting keeps Rock's title, and the count follows what arrives", async () => {
        const h = await startedWith([titleRow(channelA, "channel"), titleRow(ben, "person"), titleRow(youth, "channel")]);

        await hide(h);
        expect(h.pageDocument.title).toBe("Chat | Rock");

        personal(h, "channel.unread", { channel_id: ben, message_id: 11, id: "5e0000a1-0000-4000-8000-000000000000" });
        await settle();
        expect(h.pageDocument.title).toBe("(1) Chat | Rock");

        personal(h, "channel.mention", { channel_id: youth, message_id: 12, parent_id: null, in_channel: true, all: false });
        await settle();
        expect(h.pageDocument.title).toBe("(2) Chat | Rock");

        // read on her phone meanwhile
        personal(h, "channel.read", { channel_id: ben, read_cursor: 11 });
        await settle();
        expect(h.pageDocument.title).toBe("(1) Chat | Rock");
    });

    test("a conversation left open counts once while the page is hidden, and a read of it elsewhere takes it off", async () => {
        const h = await startedWith([titleRow(channelA, "person")]);
        await hide(h);

        personal(h, "channel.unread", { channel_id: channelA, message_id: 11, id: "5e0000a2-0000-4000-8000-000000000000" });
        await settle();
        expect(h.pageDocument.title).toBe("(1) Chat | Rock");

        expect(h.shell.appBadge()).toBe(1);
        personal(h, "channel.read", { channel_id: channelA, read_cursor: 11 });
        await settle();
        expect(h.pageDocument.title).toBe("Chat | Rock");
    });

    test("a channel left open counts its mentions by name while the page is hidden, never @all, and none once seen", async () => {
        const h = await startedWith([titleRow(channelA, "channel")]);
        await hide(h);

        personal(h, "channel.unread", { channel_id: channelA, message_id: 11, id: "5e0000a3-0000-4000-8000-000000000000" });
        personal(h, "channel.mention", { channel_id: channelA, message_id: 12, parent_id: null, in_channel: true, all: false });
        personal(h, "channel.mention", { channel_id: channelA, message_id: 13, parent_id: null, in_channel: true, all: true });
        personal(h, "channel.mention", { channel_id: channelA, message_id: 14, parent_id: null, in_channel: true, all: false });
        await settle();
        expect(h.pageDocument.title).toBe("(2) Chat | Rock");

        await show(h);
        expect(h.pageDocument.title).toBe("Chat | Rock");

        // The feed tells what the shown page brought on screen; a mention still unseen would
        // still wait, so the title counts it again if the page is hidden before it is seen.
        h.shell.seen(14);
        await settle();
        await hide(h);
        expect(h.pageDocument.title).toBe("Chat | Rock");
    });

    // A room open but covered, under a full view or behind a phone's list or thread, is not being
    // read: the app's icon counts what it holds, as the sidebar draws it, and the title counts each
    // mention once while the page is hidden too; uncovered, it is read again and counts nothing.
    test("a channel open but covered counts its mention in the app's icon, once in the title while hidden, and none once uncovered", async () => {
        const h = await startedWith([titleRow(channelA, "channel")]);
        const panes = (h.shell.state as unknown as { hiddenPanes: { conversation: boolean; thread: boolean } });
        panes.hiddenPanes = { conversation: true, thread: true };
        await settle();

        personal(h, "channel.mention", { channel_id: channelA, message_id: 11, parent_id: null, in_channel: true, all: false });
        await settle();
        expect(h.shell.appBadge()).toBe(1);

        await hide(h);
        personal(h, "channel.mention", { channel_id: channelA, message_id: 12, parent_id: null, in_channel: true, all: false });
        await settle();
        expect(h.shell.appBadge()).toBe(2);
        expect(h.pageDocument.title).toBe("(2) Chat | Rock");

        await show(h);
        panes.hiddenPanes = { conversation: false, thread: false };
        await settle();
        expect(h.shell.appBadge()).toBe(0);
    });

    // A conversation between people sends its preview, never the unread signal, so the title
    // counts the open one by its row, as it counts every other.
    test("a conversation left open counts a message that arrives while the page is hidden, and Rock's title comes back when it is seen", async () => {
        const h = await startedWith([titleRow(channelA, "person")]);
        await hide(h);

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
            event: "message.created",
            payload: { id: 11, channel_id: channelA, parent_id: null, shown_in_channel: false, person_alias_guid: "a0000001-0000-4000-8000-000000000000", message_type: "text", body: "hi", created_at: "2026-12-07T10:00:00Z" }
        });
        personal(h, "dm.preview", {
            channel_id: channelA, message_id: 11, preview: "hi", sent_at: "2026-12-07T10:00:00Z", sender: { nick_name: "Ada", last_name: "Member" },
            is_own: false, posted_by_rock: false, preview_line: "Ada: hi", id: "5e0000e2-0000-4000-8000-000000000000"
        });
        await settle();
        expect(h.pageDocument.title).toBe("(1) Chat | Rock");

        await show(h);
        expect(h.pageDocument.title).toBe("Chat | Rock");
    });

    test("signing out gives Rock's title back", async () => {
        const h = await startedWith([titleRow(channelA, "channel"), titleRow(ben, "person", { is_unread: true })]);
        await hide(h);
        expect(h.pageDocument.title).toBe("(1) Chat | Rock");

        await h.shell.stop();
        await settle();

        expect(h.pageDocument.title).toBe("Chat | Rock");
    });

    // A session Rock refuses, or one whose token ran out, ends chat as signing out does: the tab
    // gets Rock's title back at once, not when it is next seen, and stops hearing her other tabs' reads.
    test("a session Rock refuses gives Rock's title back and stops hearing other tabs' reads", async () => {
        const lines: Array<{ name: string, isClosed: boolean }> = [];
        const channel = (name: string): StatusChannel => {
            const line = { name, isClosed: false };
            lines.push(line);
            return { postMessage: () => undefined, close: () => line.isClosed = true, onmessage: null };
        };
        const h = await startedWith([titleRow(channelA, "channel"), titleRow(ben, "person", { is_unread: true })], channel);
        await hide(h);
        expect(h.pageDocument.title).toBe("(1) Chat | Rock");

        h.mintGate.value = "banned";
        personal(h, "session.recheck", {});
        await settle();

        expect(h.shell.state.phase).toBe("refused");
        expect(h.pageDocument.title).toBe("Chat | Rock");
        const reads = lines.filter(line => line.name.startsWith("rock-chat:reads:"));
        expect(reads.length).toBe(1);
        expect(reads[0].isClosed).toBe(true);
    });
});

describe("a direct message's first message", () => {
    const created = "c0000009-0000-4000-8000-000000000000";
    const other = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Bo", last_name: "Picked", avatar_url: null };

    test("is still sent once its conversation is ready, after the person has opened another channel", async () => {
        const starts: string[][] = [];
        const h = await started({
            startDirectMessage: async people => {
                starts.push(people);
                return { code: "ok", channelGuid: created, isPending: true, message: null, personAliasGuid: null };
            }
        });

        h.shell.directMessages.begin([other]);
        await settle();
        await h.shell.directMessages.sendFirst("hello");
        await settle();

        const toB = h.shell.selectChannel(channelB);
        await settle();
        answerHistory(h, channelB, 20);
        await toB;

        personal(h, "membership.changed", { channel_id: created });
        await settle();

        expect(starts.length).toBe(1);
        expect(h.sent.map(s => ({ channelId: s.channelId, body: s.body }))).toEqual([{ channelId: created, body: "hello" }]);
        expect(h.shell.state.activeChannelId).toBe(channelB);
    });

    test("a conversation the platform refuses to open keeps the draft and its text, and nothing is sent into it", async () => {
        const h = await started({
            startDirectMessage: async () => ({ code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null })
        });

        h.shell.directMessages.begin([other]);
        await settle();
        const sending = h.shell.directMessages.sendFirst("hello");
        await settle();

        h.history[created]?.shift()?.resolve(fakeResponse(403, { code: "42501", message: "authz.not_readable" }));
        await sending;
        await settle();

        // nothing of it was shown, so the conversation under New message stands
        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.shell.directMessages.draft?.body).toBe("hello");
        expect(h.shell.directMessages.draft?.status).toBe("starting");
        expect(h.sent).toEqual([]);
        await h.shell.stop();
    });

    test.each([false, true])("a first message being written to the person an AI prepared one for waits in their conversation once that one is sent (another begun meanwhile: %s)", async isAnotherBegun => {
        const h = await started({
            aiState: "allowed",
            startDirectMessage: async () => ({ code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null })
        });
        const prepared = {
            id: "a1000001-0000-4000-8000-000000000001", app_name: "Claude Code", name: "Bo", person_alias_guid: other.person_alias_guid,
            audience: { kind: "person" }, prepared_at: "2026-12-21T15:00:00Z", expires_at: null, body: "From my AI"
        };
        h.listAnswers["chat_ai_get_message"] = { is_on: true, opened: prepared, waiting: null };
        const { host, frame } = mountFrame(h);
        await frame.openMainView("newdm", [other]);
        h.shell.directMessages.edit("My own words");
        await h.shell.ai.message.refresh();
        await settle();
        (h.shell.ai.message.state as { isHeld: boolean }).isHeld = false;

        const sending = h.shell.ai.message.send("From my AI", frame.askedHere());
        await settle();
        if (isAnotherBegun) {
            // while the conversation still loads, the person goes on to somebody else
            await frame.openMainView("newdm", [{ ...other, person_alias_guid: "a0000003-0000-4000-8000-000000000000" }]);
            h.shell.directMessages.edit("Words to somebody else");
            await settle();
        }
        answerHistory(h, created, 0);
        await sending;
        await settle();

        expect(h.sent.map(s => ({ channelId: s.channelId, body: s.body }))).toEqual([{ channelId: created, body: "From my AI" }]);
        expect(h.shell.drafts.of(quoteKey(created)).text).toBe("My own words");
        expect(h.shell.directMessages.boxText).toBe(isAnotherBegun ? "Words to somebody else" : "");
        host.unmount();
        await h.shell.stop();
    });

    test.each(["opens", "history fails", "another room chosen"])("a first message that could not be sent goes once from the box, or stays there (%s)", async outcome => {
        jest.useFakeTimers();
        const h = await started({
            signInMark: () => ({ owner: person, kept: true }),
            startDirectMessage: async () => ({ code: "ok", channelGuid: created, isPending: h?.sent.length === 0, message: null, personAliasGuid: null })
        });
        const { host, frame } = mountFrame(h);
        const dm = h.shell.directMessages;
        try {
            // Rock made the conversation but the platform refuses all five attempts.
            h.sendRefusals.value = Array.from({ length: 5 }, () => ({ status: 403, body: { code: "42501", message: "authz.not_a_member" } }));
            await frame.openMainView("newdm", [other]);
            await settle();
            await dm.sendFirst("Old words");
            for (let attempt = 0; attempt < 5; attempt++) {
                await jest.advanceTimersByTimeAsync(40000);
            }
            expect(h.shell.sender.pending(created)).toEqual([]);
            expect(dm.draft?.message).toMatchObject({ body: "Old words", status: "failed" });

            const before = h.sent.length;
            const again = dm.sendFirst("Old words");
            await settle();
            if (outcome === "another room chosen") {
                void h.shell.selectChannel(channelB);
                await settle();
            }
            if (outcome === "history fails") {
                h.history[created].shift()!.resolve(fakeResponse(503, { code: "PT503", message: "rpc.unavailable" }));
                await jest.advanceTimersByTimeAsync(40000);
            }
            else {
                answerHistory(h, created, 10);
            }
            await again;
            await settle();

            expect(h.sent.slice(before).map(s => s.body)).toEqual(["Old words"]);
            expect(new Set(h.sent.map(s => s.args.p_client_key)).size).toBe(1);
            for (const place of [quoteKey(created), quoteKey(channelB), peoplePlace([other])]) {
                expect(h.shell.drafts.of(place).text).toBe("");
            }
        }
        finally {
            host.unmount();
            await h.shell.stop();
            jest.useRealTimers();
        }
    });

    describe("words written to somebody are kept for them", () => {
        const third = { ...other, person_alias_guid: "a0000003-0000-4000-8000-000000000000", nick_name: "Cy" };
        const signInMark = () => ({ owner: person, kept: true });

        /** The page gone and loaded again on the same device. */
        async function reloaded(h: ReturnType<typeof build>, options: Parameters<typeof build>[0] = {}): Promise<ReturnType<typeof build>> {
            h.shell.drafts.flush();
            const stored = { ...h.stored };
            await h.shell.stop();
            return started({ signInMark, stored, ...options });
        }

        test("Message on another person's card keeps the words for the first, there on the return and after a reload", async () => {
            const h = await started({ signInMark });
            const { host, frame } = mountFrame(h);
            const dm = h.shell.directMessages;
            await frame.openMainView("newdm", [other]);
            await settle();
            dm.edit("For Bo");

            await frame.openMainView("newdm", [third]);
            await settle();
            expect(dm.boxText).toBe("");
            dm.edit("For Cy");
            await frame.openMainView("newdm", [other]);
            await settle();
            expect(dm.boxText).toBe("For Bo");
            host.unmount();

            const fresh = await reloaded(h);
            expect(fresh.shell.hasUnsent).toBe(true);
            for (const [who, words] of [[third, "For Cy"], [other, "For Bo"]] as const) {
                fresh.shell.directMessages.begin([who]);
                await settle();
                expect(fresh.shell.directMessages.boxText).toBe(words);
            }
            await fresh.shell.stop();
        });

        test("the words in the box follow the people chosen, leaving no copy with those before", async () => {
            const h = await started({ signInMark });
            const dm = h.shell.directMessages;
            dm.begin([other]);
            await settle();
            dm.edit("For Bo");
            dm.begin([other]);
            await settle();
            dm.choose(third);
            await settle();
            expect(dm.boxText).toBe("For Bo");
            dm.begin([other]);
            await settle();
            expect(dm.boxText).toBe("");

            dm.edit("More for Bo");
            dm.choose(third);
            await settle();
            expect(dm.boxText).toBe("For Bo\n\nMore for Bo");
            dm.unchoose(other.person_alias_guid);
            await settle();
            expect(dm.boxText).toBe("For Bo\n\nMore for Bo");
            dm.begin([third, other]);
            await settle();
            expect(dm.boxText).toBe("");
            await h.shell.stop();
        });

        const five = ["2", "3", "4", "5", "6"].map(n => ({ ...other, person_alias_guid: `a000000${n}-0000-4000-8000-000000000000` }));
        test.each([
            { what: "the same person", people: [other], shown: [other], count: 1, isSame: true },
            { what: "five people, four of them shown", people: five, shown: five.slice(0, 4), count: 5, isSame: true },
            { what: "a group that also has somebody the sidebar leaves out", people: [other], shown: [other], count: 1, isSame: false }
        ])("they move to a conversation only when the platform says it is with exactly them: $what", async ({ people, shown, count, isSame }) => {
            const h = await started({ signInMark });
            h.shell.directMessages.begin(people);
            await settle();
            h.shell.directMessages.edit("For them");

            const fresh = await reloaded(h);
            fresh.foundDm.value = isSame ? channelB : null;
            fresh.shell.channels.rows.push({ channel_id: channelB, channel_type: "dm", room_kind: people.length > 1 || !isSame ? "group" : "person", is_member: true, dm_people: shown, dm_other_count: count } as SidebarRow);
            void fresh.shell.selectChannel(channelB);
            await settle();
            expect(fresh.shell.drafts.of(quoteKey(channelB)).text).toBe(isSame ? "For them" : "");
            fresh.shell.directMessages.begin(people);
            expect(fresh.shell.directMessages.boxText).toBe(isSame ? "" : "For them");
            await fresh.shell.stop();
        });

        test("a refusal that comes after the sign-out puts no words back, in memory either", async () => {
            const door = deferred<DoorResult>();
            let signedIn = true;
            const h = await started({ signInMark: () => signedIn ? signInMark() : null, startDirectMessage: () => door.promise });
            h.shell.directMessages.begin([other]);
            await settle();
            const sending = h.shell.directMessages.sendFirst("First words");
            await settle();
            signedIn = false;
            h.shell.drafts.checkOwner();
            door.resolve({ code: "door.unavailable", channelGuid: null, isPending: false, message: "Try again.", personAliasGuid: null });
            await sending;
            expect(h.shell.directMessages.boxText).toBe("");
            expect(h.shell.directMessages.draft?.body ?? "").toBe("");
            expect(JSON.stringify(h.stored)).not.toContain("First words");
            h.shell.directMessages.begin([other]);
            await settle();
            expect(h.shell.directMessages.draft?.body).toBe("");
            await h.shell.stop();
        });

        test.each(["Try again", "the same words typed again"])("a first message open in two tabs goes under one key, sent from the second by %s", async how => {
            const door = deferred<DoorResult>();
            const answer: DoorResult = { code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null };
            const first = await started({ signInMark, startDirectMessage: () => door.promise });
            first.shell.directMessages.begin([other]);
            await settle();
            const sending = first.shell.directMessages.sendFirst("First words");
            await settle();

            const second = await started({ signInMark, stored: { ...first.stored }, startDirectMessage: async () => answer });
            const dm = second.shell.directMessages;
            dm.begin([other]);
            await settle();
            if (how !== "Try again") {
                dm.edit("First words");
            }
            const again = dm.sendFirst("First words");
            await settle();
            answerHistory(second, created, 0);
            expect(await again).toBe(true);
            door.resolve(answer);
            await settle();
            answerHistory(first, created, 0);
            await sending;

            const keys = [...first.sent, ...second.sent].map(send => send.args.p_client_key);
            expect(keys).toHaveLength(2);
            expect(new Set(keys).size).toBe(1);
            await first.shell.stop();
            await second.shell.stop();
        });

        test("a sign-out leaves none of them on the device", async () => {
            let signedIn = true;
            const h = await started({ signInMark: () => signedIn ? signInMark() : null });
            h.shell.directMessages.begin([other]);
            await settle();
            h.shell.directMessages.edit("For Bo");
            h.shell.drafts.flush();
            expect(JSON.stringify(h.stored)).toContain("For Bo");

            signedIn = false;
            h.shell.drafts.checkOwner();
            expect(JSON.stringify(h.stored)).not.toContain("For Bo");
            expect(h.shell.directMessages.boxText).toBe("");
            await h.shell.stop();
        });

        test("a first message Rock had not answered for comes back in its people's box, said once, and goes again under its first key", async () => {
            const door = deferred<DoorResult>();
            const h = await started({ signInMark, startDirectMessage: () => door.promise });
            h.shell.directMessages.begin([other]);
            await settle();
            h.shell.directMessages.edit("First words");
            void h.shell.directMessages.sendFirst("First words");
            await settle();
            expect(h.shell.directMessages.boxText).toBe("");
            const { key } = h.shell.drafts.attempt(peoplePlace([other]))!;

            const fresh = await reloaded(h, { startDirectMessage: async () => ({ code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null }) });
            const dm = fresh.shell.directMessages;
            expect(fresh.shell.state.errors.map(error => error.text)).toEqual([expect.stringContaining("Your message to Bo may not have sent")]);
            expect(fresh.sent).toEqual([]);
            expect(fresh.shell.hasUnsent).toBe(true);
            dm.begin([other]);
            await settle();
            expect(dm.boxText).toBe("First words");
            const sending = dm.sendFirst(dm.boxText);
            await settle();
            answerHistory(fresh, created, 0);
            expect(await sending).toBe(true);
            expect(fresh.sent.map(send => [send.body, send.args.p_client_key])).toEqual([["First words", key]]);

            const last = await reloaded(fresh);
            expect(last.shell.hasUnsent).toBe(false);
            expect(last.shell.state.errors).toEqual([]);
            await last.shell.stop();
        });

        test("a first message being sent in its conversation comes back there alone, as any send does, and Try again uses its first key", async () => {
            const h = await started({ signInMark, startDirectMessage: async () => ({ code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null }) });
            h.shell.directMessages.begin([other]);
            await settle();
            h.heldSends.value = [];
            void h.shell.directMessages.sendFirst("First words");
            await settle();
            answerHistory(h, created, 0);
            await settle();
            const key = h.sent[0].args.p_client_key as string;

            const fresh = await reloaded(h);
            expect(fresh.sent).toEqual([]);
            expect(fresh.shell.sender.pending(created)).toMatchObject([{ localId: key, status: "failed" }]);
            fresh.shell.directMessages.begin([other]);
            await settle();
            expect(fresh.shell.directMessages.boxText).toBe("");
            expect(await fresh.shell.sender.retryAll([key])).toBe(true);
            expect(fresh.sent.map(send => send.args.p_client_key)).toEqual([key]);

            const last = await reloaded(fresh);
            expect(last.shell.hasUnsent).toBe(false);
            await last.shell.stop();
        });

        test("a first message deleted after a reload does not come back", async () => {
            const h = await started({ signInMark, startDirectMessage: async () => ({ code: "ok", channelGuid: created, isPending: true, message: null, personAliasGuid: null }) });
            h.shell.directMessages.begin([other]);
            await settle();
            await h.shell.directMessages.sendFirst("First words");
            const fresh = await reloaded(h);
            fresh.shell.directMessages.begin([other]);
            await settle();
            expect(fresh.shell.directMessages.boxText).toBe("First words");
            fresh.shell.directMessages.edit("");
            expect(fresh.shell.hasUnsent).toBe(false);

            const last = await reloaded(fresh);
            expect(JSON.stringify(last.stored)).not.toContain("First words");
            expect(last.shell.state.errors).toEqual([]);
            await last.shell.stop();
        });
    });

    test("a draft nothing was sent from is dropped when another channel is chosen", async () => {
        const starts: string[][] = [];
        const h = await started({
            startDirectMessage: async people => {
                starts.push(people);
                return { code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null };
            }
        });

        h.shell.directMessages.begin([other]);
        await settle();
        const toB = h.shell.selectChannel(channelB);
        await settle();
        answerHistory(h, channelB, 20);
        await toB;
        await settle();

        expect(h.shell.directMessages.draft).toBeNull();
        expect(starts).toEqual([]);
        expect(h.sent).toEqual([]);
    });

    test("a refusal that arrives after the person opened another channel shows in the error toast with Rock's sentence", async () => {
        let answer!: (result: DoorResult) => void;
        const h = await started({
            startDirectMessage: () => new Promise<DoorResult>(resolve => answer = resolve)
        });

        h.shell.directMessages.begin([other]);
        await settle();
        const sending = h.shell.directMessages.sendFirst("hello");
        await settle();

        const toB = h.shell.selectChannel(channelB);
        await settle();
        answerHistory(h, channelB, 20);
        await toB;

        answer({ code: "door.target_not_eligible", channelGuid: null, isPending: false, message: "Bo can't be messaged.", personAliasGuid: other.person_alias_guid });
        await sending;
        await settle();

        expect(h.shell.state.errors.filter(e => e.text?.includes("Bo can't be messaged.")).length).toBe(1);
        expect(h.sent).toEqual([]);
    });

    // New message is a full view over the conversation, so the conversation stays open under it,
    // as it does under Browse channels, until the first message's conversation takes its place.
    test("begun over an open conversation leaves it open, looking up the people with chat_find_dm", async () => {
        const h = await started();

        h.shell.directMessages.begin([other]);
        await settle();

        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.shell.directMessages.lookup).toEqual({ status: "new", channelId: null, isSlow: false });
        expect(h.shell.directMessages.draft?.people).toEqual([other]);
        await h.shell.stop();
    });

    test.each([
        { kind: "only the new words" },
        { kind: "a saved draft", saved: "Already here" },
        { kind: "a GIF waiting in the conversation", gif: true },
        { kind: "a phone", phone: true },
        { kind: "the conversation already underneath", underneath: true }
    ])("Open from New message keeps the words unsent ($kind)", async ({ saved, gif, phone, underneath }) => {
        const signInMark = () => ({ owner: person, kept: true });
        const h = await started({ signInMark });
        answerHistory(h, channelA, 10);
        await settle();
        const { host, frame } = mountFrame(h);
        const target = underneath ? channelA : channelB;
        const place = quoteKey(target);
        h.foundDm.value = target;
        if (phone) {
            frame.onResize([{ contentRect: { width: 390 } } as ResizeObserverEntry]);
            await frame.onBack();
        }
        if (saved) {
            h.shell.drafts.write(place, saved);
            h.shell.drafts.flush();
        }
        if (gif) {
            h.shell.trayOf(target).stageGif({
                slug: "wave", title: "Wave", url: "https://static.klipy.com/wave.mp4",
                still: "https://static.klipy.com/wave.jpg", width: 400, height: 300, token: "wave"
            });
        }

        await frame.openMainView("newdm", [other]);
        await settle();
        answerHistory(h, target, 10);
        await settle();
        expect(h.shell.directMessages.lookup.channelId).toBe(target);
        h.shell.directMessages.edit("See you soon");
        await frame.openFromMainView(target, "See you soon");
        await settle();
        if (!underneath) {
            answerHistory(h, target, 10);
            await settle();
        }

        expect(frame.mainView.value).toBeNull();
        expect(frame.pane.value).toBe("conversation");
        expect(h.shell.state.activeChannelId).toBe(target);
        expect(h.sent).toHaveLength(0);
        expect(h.shell.trayOf(target).gif?.slug).toBe(gif ? "wave" : undefined);
        const expected = saved ? "Already here\n\nSee you soon" : "See you soon";
        expect(h.shell.drafts.of(place).text).toBe(expected);
        host.unmount();
        await h.shell.stop();

        const fresh = await started({ signInMark, stored: h.stored });
        expect(fresh.shell.drafts.of(place).text).toBe(expected);
        expect(fresh.sent).toHaveLength(0);
        await fresh.shell.stop();
    });

    test("a first send that breaks before it is posted after leaving New message stays with its people, and goes to the room found later", async () => {
        const door = deferred<DoorResult>();
        const signInMark = () => ({ owner: person, kept: true });
        const h = await started({ signInMark, startDirectMessage: () => door.promise });
        const problem = new Error("before the first row");
        const log = jest.spyOn(console, "error").mockImplementation(() => undefined);
        const sent = jest.spyOn(h.shell.motion, "sent").mockImplementationOnce(() => { throw problem; });
        try {
            h.shell.directMessages.begin([other]);
            await settle();
            const sending = h.shell.directMessages.sendFirst("First words");
            await settle();
            h.shell.directMessages.close();
            h.shell.drafts.write(channelA, "Still here");
            door.resolve({ code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null });
            expect(await sending).toBe(false);
            expect(log).toHaveBeenCalledWith(expect.any(String), problem);
            expect(h.shell.sender.pending(created)).toEqual([]);
            expect(h.shell.drafts.of(channelA).text).toBe("Still here");
            expect(h.shell.drafts.of(created).text).toBe("");
            expect(h.shell.state.errors.map(error => error.text)).toEqual([expect.stringContaining("kept for your next message")]);

            h.foundDm.value = created;
            h.shell.directMessages.begin([other]);
            await settle();
            answerHistory(h, created, 20);
            await settle();
            expect(h.shell.directMessages.boxText).toBe("First words");
            const second = h.shell.directMessages.sendFirst("First words");
            await settle();
            answerHistory(h, created, 20);
            expect(await second).toBe(true);
            expect(h.sent.map(call => call.args.p_body)).toEqual(["First words"]);
        }
        finally {
            sent.mockRestore();
            log.mockRestore();
            await h.shell.stop();
        }
        const fresh = await started({ signInMark, stored: h.stored });
        expect(JSON.stringify(fresh.stored)).not.toContain("First words");
        await fresh.shell.stop();
    });

    test.each([true, false])("a first send that cannot make its row keeps the words with their people, found %s", async found => {
        const target = found ? channelB : created;
        const h = await started({
            startDirectMessage: async () => ({ code: "ok", channelGuid: target, isPending: false, message: null, personAliasGuid: null })
        });
        if (found) {
            h.foundDm.value = target;
        }
        h.shell.directMessages.begin([other]);
        await settle();
        if (found) {
            answerHistory(h, target, 20);
            await settle();
        }
        const problem = new Error("before the first row");
        const log = jest.spyOn(console, "error").mockImplementation(() => undefined);
        const sent = jest.spyOn(h.shell.motion, "sent").mockImplementationOnce(() => { throw problem; });
        try {
            const sending = h.shell.directMessages.sendFirst("Keep these words");
            await settle();
            answerHistory(h, target, 20);
            await settle();
            expect(await sending).toBe(false);
            expect(h.shell.sender.pending(target)).toEqual([]);
            expect(h.shell.drafts.of(target).text).toBe("");
            expect(h.shell.drafts.of(peoplePlace([other])).text).toBe("Keep these words");
            expect(h.shell.drafts.of(channelA).text).toBe("");
            expect(log).toHaveBeenCalledWith(expect.any(String), problem);
            expect(h.shell.state.errors.some(error => error.text?.includes("kept in New message"))).toBe(true);
        }
        finally {
            sent.mockRestore();
            log.mockRestore();
            await h.shell.stop();
        }
    });

    // Somebody was added while she wrote: the platform refuses, and the words go back to the people
    // they were for, to be sent as a new message under a key of its own.
    test("a found conversation that holds others by now gives the words back to New message", async () => {
        const signInMark = () => ({ owner: person, kept: true });
        const h = await started({ signInMark });
        const { host, frame } = mountFrame(h);
        h.foundDm.value = channelB;
        void frame.openMainView("newdm", [other]);
        await settle();
        answerHistory(h, channelB, 20);
        await settle();
        h.foundDm.value = null;
        const changed = "The people in this conversation have changed, so nothing was sent there.";
        h.sendRefusals.value = [{ status: 409, body: { code: "PT409", message: "rpc.people_changed", hint: changed } }];

        const sending = h.shell.directMessages.sendFirst("Only for you");
        await settle();
        answerHistory(h, channelB, 20);
        expect(await sending).toBe(false);
        await settle();

        expect(h.sent).toMatchObject([{ channelId: channelB, args: { p_people: [other.person_alias_guid] } }]);
        expect(h.shell.sender.pending(channelB)).toEqual([]);
        expect(h.shell.drafts.of(quoteKey(channelB)).text).toBe("");
        expect(frame.mainView.value).toBe("newdm");
        expect(h.shell.directMessages.chosen).toEqual([other]);
        expect(h.shell.directMessages.boxText).toBe("Only for you");
        expect(h.shell.directMessages.error).toContain(changed);
        host.unmount();
        await h.shell.stop();

        const fresh = await started({ signInMark, stored: h.stored });
        expect(fresh.shell.sender.pending(channelB)).toEqual([]);
        fresh.shell.directMessages.begin([other]);
        await settle();
        expect(fresh.shell.directMessages.boxText).toBe("Only for you");
        await fresh.shell.stop();
    });

    // The same people's conversation was there already, begun by one of them, and somebody was added
    // while its first page was read.
    test.each([
        ["in the conversation it opens", false, false],
        ["behind New message, once Rock's conversation has arrived", true, false],
        ["after she has gone elsewhere", false, true]
    ])("a first message names its people, so one whose conversation holds others by then comes back, sent %s", async (_where, isPending, hasLeft) => {
        const signInMark = () => ({ owner: person, kept: true });
        const h = await started({ signInMark, startDirectMessage: async () => ({ code: "ok", channelGuid: created, isPending, message: null, personAliasGuid: null }) });
        const { host, frame } = mountFrame(h);
        void frame.openMainView("newdm", [other]);
        await settle();
        const changed = "The people in this conversation have changed, so nothing was sent there.";
        h.sendRefusals.value = [{ status: 409, body: { code: "PT409", message: "rpc.people_changed", hint: changed } }];

        const sending = h.shell.directMessages.sendFirst("Only for you");
        await settle();
        if (hasLeft) {
            h.shell.directMessages.close();
            await settle();
        }
        if (!isPending) {
            answerHistory(h, created, 20);
        }
        else {
            await new Promise(resolve => setTimeout(resolve, 1100));
        }
        await sending;
        await settle();

        expect(h.sent).toMatchObject([{ channelId: created, args: { p_people: [other.person_alias_guid] } }]);
        expect(h.shell.sender.pending(created)).toEqual([]);
        expect(h.shell.drafts.of(quoteKey(created)).text).toBe("");
        if (hasLeft) {
            expect(h.shell.state.errors.some(error => error.text?.includes("It's kept in New message to them."))).toBe(true);
            h.shell.directMessages.begin([other]);
            await settle();
        }
        else {
            expect(frame.mainView.value).toBe("newdm");
            expect(h.shell.directMessages.error).toContain(`${changed} What you send now goes only to`);
        }
        expect(h.shell.directMessages.boxText).toBe("Only for you");
        host.unmount();
        await h.shell.stop();
    });

    // With no connection both lines wait. Somebody is added before they go.
    test.each([false, true])("two lines that waited come back to New message together, a reload between: %s", async isReloaded => {
        const signInMark = () => ({ owner: person, kept: true });
        let h = await started({ signInMark });
        h.foundDm.value = channelB;
        h.shell.directMessages.begin([other]);
        await settle();
        answerHistory(h, channelB, 20);
        await settle();
        const lost = { status: 503, body: { code: "PT503", message: "rpc.unavailable" } };
        h.sendRefusals.value = [lost, lost];
        const sending = h.shell.directMessages.sendFirst("Only for you");
        await settle();
        answerHistory(h, channelB, 20);
        await sending;
        // as the frame does once the conversation has opened
        h.shell.directMessages.close();
        await h.shell.send("And this");
        if (isReloaded) {
            await h.shell.stop();
            h = await started({ signInMark, stored: h.stored });
        }
        const { host, frame } = mountFrame(h);
        if (isReloaded) {
            const opening = h.shell.selectChannel(channelB);
            await settle();
            answerHistory(h, channelB, 20);
            await opening;
        }
        await settle();
        h.sent.length = 0;
        h.foundDm.value = null;
        const changed = { status: 409, body: { code: "PT409", message: "rpc.people_changed", hint: "Changed." } };
        h.sendRefusals.value = [changed, changed];

        await h.shell.sender.retryAll(h.shell.sender.pending(channelB).map(row => row.localId));
        await settle();

        expect(h.sent.map(send => [send.body, send.args.p_people])).toEqual([["Only for you", [other.person_alias_guid]], ["And this", [other.person_alias_guid]]]);
        expect(h.shell.sender.pending(channelB)).toEqual([]);
        expect(frame.mainView.value).toBe("newdm");
        expect(h.shell.directMessages.boxText).toBe("Only for you\n\nAnd this");
        expect(h.shell.directMessages.error).toContain("Changed.");
        expect(h.shell.directMessages.returned).toBeNull();
        expect(h.toasts.map(toast => toast.text).join()).not.toContain("was not sent");
        host.unmount();
        await h.shell.stop();
    });

    // A device that takes nothing holds no row for another tab to have given back.
    test("two lines a full device would not take both come back, though the first holds the second's words", async () => {
        const h = await started({ signInMark: () => ({ owner: person, kept: true }) });
        h.isFull.value = true;
        h.foundDm.value = channelB;
        h.shell.directMessages.begin([other]);
        await settle();
        answerHistory(h, channelB, 20);
        await settle();
        const lost = { status: 503, body: { code: "PT503", message: "rpc.unavailable" } };
        h.sendRefusals.value = [lost, lost];
        const sending = h.shell.directMessages.sendFirst("Meet tomorrow");
        await settle();
        answerHistory(h, channelB, 20);
        await sending;
        h.shell.directMessages.close();
        await h.shell.send("tomorrow");
        const changed = { status: 409, body: { code: "PT409", message: "rpc.people_changed", hint: "Changed." } };
        h.sendRefusals.value = [changed, changed];

        await h.shell.sender.retryAll(h.shell.sender.pending(channelB).map(row => row.localId));

        expect(h.shell.drafts.of(peoplePlace([other])).text).toBe("Meet tomorrow\n\ntomorrow");
        expect(h.shell.sender.pending(channelB)).toEqual([]);
        await h.shell.stop();
    });

    /** Her first line goes to the conversation found, she types on, and only then is it refused. */
    async function refusedWhileTyping(h: ReturnType<typeof build>, type: () => void, people = [other]): Promise<void> {
        h.foundDm.value = channelB;
        h.shell.directMessages.begin(people);
        await settle();
        answerHistory(h, channelB, 20);
        await settle();
        h.heldSends.value = [];
        h.sendRefusals.value = [{ status: 409, body: { code: "PT409", message: "rpc.people_changed", hint: "Changed." } }];
        const sending = h.shell.directMessages.sendFirst("Only for you");
        await settle();
        answerHistory(h, channelB, 20);
        await settle();
        h.shell.directMessages.close();
        type();
        h.heldSends.value[0].resolve();
        h.heldSends.value = null;
        await sending;
        expect(h.shell.drafts.of(peoplePlace(people)).text).toBe("Only for you");
    }

    test("words in the box stay for the first people they were for, when a later message to more people is refused too", async () => {
        const h = await started({ signInMark: () => ({ owner: person, kept: true }) });
        const joined = { ...other, person_alias_guid: "a0000003-0000-4000-8000-000000000000", nick_name: "Lu" };
        await refusedWhileTyping(h, () => h.shell.drafts.write(channelB, "And this"));
        await refusedWhileTyping(h, () => undefined, [other, joined]);

        await h.shell.send("And this");

        expect(h.sent[2]).toMatchObject({ body: "And this", args: { p_people: [other.person_alias_guid] } });
        await h.shell.stop();
    });

    test.each([false, true])("words in the box as the first line is refused are for the same people when sent, a reload between: %s", async isReloaded => {
        const signInMark = () => ({ owner: person, kept: true });
        let h = await started({ signInMark });
        await refusedWhileTyping(h, () => h.shell.drafts.write(channelB, "And this"));
        if (isReloaded) {
            await h.shell.stop();
            h = await started({ signInMark, stored: h.stored });
            const opening = h.shell.selectChannel(channelB);
            await settle();
            answerHistory(h, channelB, 20);
            await opening;
        }
        h.sent.length = 0;
        h.sendRefusals.value = [{ status: 409, body: { code: "PT409", message: "rpc.people_changed", hint: "Changed." } }];

        await h.shell.send("And this");

        expect(h.sent.map(send => [send.body, send.args.p_people])).toEqual([["And this", [other.person_alias_guid]]]);
        expect(h.shell.sender.pending(channelB)).toEqual([]);
        expect(h.shell.drafts.of(channelB).text).toBe("");
        expect(h.shell.drafts.of(peoplePlace([other])).text).toBe("Only for you\n\nAnd this");

        // told of it, she writes to those who are in it now
        h.shell.drafts.write(channelB, "For all of you");
        await h.shell.send("For all of you");
        expect(h.sent[1].args).not.toHaveProperty("p_people");
        await h.shell.stop();
    });

    test("a reply in the thread box as the first line is refused is for the same people when sent", async () => {
        const h = await started({ signInMark: () => ({ owner: person, kept: true }) });
        await refusedWhileTyping(h, () => h.shell.drafts.write(quoteKey(channelB, 20), "And this"));
        h.sendRefusals.value = [{ status: 409, body: { code: "PT409", message: "rpc.people_changed", hint: "Changed." } }];

        await h.shell.sendReply(20, "And this", false);

        expect(h.sent[1].args).toMatchObject({ p_parent_id: 20, p_people: [other.person_alias_guid] });
        expect(h.shell.sender.pending(channelB)).toMatchObject([{ body: "And this", parentId: 20, status: "failed" }]);
        await h.shell.stop();
    });

    test("words that come back to the box for an expired GIF are still for the same people", async () => {
        const h = await started({ signInMark: () => ({ owner: person, kept: true }) });
        await refusedWhileTyping(h, () => h.shell.drafts.write(channelB, "And this"));
        h.shell.trayOf(channelB).stageGif({ slug: "a", title: "A", url: "https://static.klipy.com/ii/md/a.mp4", still: "https://static.klipy.com/ii/md/a.jpg", width: 498, height: 280, token: "stale" });
        h.sendRefusals.value = [{ status: 400, body: { code: "P0001", message: "rpc.bad_gif", hint: "That GIF can't be sent. Search again." } }];
        await h.shell.send("And this");
        expect(h.shell.drafts.of(channelB).text).toBe("And this");

        await h.shell.send("And this");

        expect(h.sent.map(send => send.args.p_people)).toEqual([1, 2, 3].map(() => [other.person_alias_guid]));
        await h.shell.stop();
    });

    test("words typed anew after the box was emptied are for everybody in the conversation", async () => {
        const h = await started({ signInMark: () => ({ owner: person, kept: true }) });
        await refusedWhileTyping(h, () => h.shell.drafts.write(channelB, "And this"));
        h.shell.drafts.write(channelB, "");
        h.shell.drafts.write(channelB, "Hello all");

        await h.shell.send("Hello all");

        expect(h.sent[1].body).toBe("Hello all");
        expect(h.sent[1].args).not.toHaveProperty("p_people");
        await h.shell.stop();
    });

    /** A GIF as the picker gives it. */
    const picked = (slug: string): GifResult => ({ slug, title: slug, url: `https://static.klipy.com/ii/md/${slug}.mp4`, still: `https://static.klipy.com/ii/md/${slug}.jpg`, width: 498, height: 280, token: slug });

    test.each([
        ["alone", ""],
        ["with words typed after the refusal", "Look"]
    ])("a GIF in the box as the first line is refused is for the same people when sent %s", async (_what, words) => {
        const h = await started({ signInMark: () => ({ owner: person, kept: true }) });
        await refusedWhileTyping(h, () => h.shell.trayOf(channelB).stageGif(picked("wave")));
        h.shell.drafts.write(channelB, words);
        h.sendRefusals.value = [{ status: 409, body: { code: "PT409", message: "rpc.people_changed", hint: "Changed." } }];

        await h.shell.send(words);

        expect(h.sent[1].args).toMatchObject({ p_gif: "wave", p_people: [other.person_alias_guid] });
        expect(h.shell.sender.pending(channelB)).toMatchObject([{ status: "failed", reason: { alone: "Changed." } }]);

        // told of it, she picks one for those who are in it now
        h.shell.trayOf(channelB).stageGif(picked("hello"));
        await h.shell.send("");
        expect(h.sent[2].args).toMatchObject({ p_gif: "hello" });
        expect(h.sent[2].args).not.toHaveProperty("p_people");
        await h.shell.stop();
    });

    test("a GIF waiting in another tab as the first line is refused is for the same people when sent from there", async () => {
        const signInMark = () => ({ owner: person, kept: true });
        const tabs: Array<ReturnType<typeof build>> = [];
        // the one device, which tells the other tab of each write as it is made
        const stored = new Proxy<Record<string, string>>({}, {
            set: (items, key: string, value: string) => {
                items[key] = value;
                tabs[1]?.fireStorage(key);
                return true;
            }
        });
        const h = await started({ signInMark, stored });
        const beside = await started({ signInMark, stored });
        const opening = beside.shell.selectChannel(channelB);
        await settle();
        answerHistory(beside, channelB, 20);
        await opening;
        tabs.push(h, beside);

        await refusedWhileTyping(h, () => beside.shell.trayOf(channelB).stageGif(picked("wave")));
        await beside.shell.send("");

        expect(beside.sent[0].args).toMatchObject({ p_gif: "wave", p_people: [other.person_alias_guid] });
        tabs.length = 0;
        await h.shell.stop();
        await beside.shell.stop();
    });

    test("a photo alone in the box as the first line is refused is for the same people when sent", async () => {
        const h = await started({ signInMark: () => ({ owner: person, kept: true }) });
        await refusedWhileTyping(h, () => h.shell.trayOf(channelB).add([new File(["x"], "a.pdf", { type: "application/pdf" })]));
        await settle();
        h.uploads[0].respond(200);
        await settle();

        await h.shell.send("");

        expect(h.sent[1].args).toMatchObject({ p_attachments: [expect.any(String)], p_people: [other.person_alias_guid] });
        await h.shell.stop();
    });

    test.each([
        ["in the box as the first line is refused", true],
        ["written while the first line is not sent", false]
    ])("words %s are not scheduled, since whoever is there then would read them", async (_what, isRefused) => {
        const h = await started({ signInMark: () => ({ owner: person, kept: true }) });
        h.listAnswers["chat_schedule_message"] = { id: "none" };
        h.listAnswers["chat_scheduled_list"] = { messages: [] };
        const asked = (): unknown[] => h.listCalls.filter(one => one.name === "chat_schedule_message").map(one => one.body.p_body);
        const at = `${new Date(Date.now() + 3 * 86_400_000).toISOString().slice(0, 10)}T12:00`;
        if (isRefused) {
            await refusedWhileTyping(h, () => h.shell.drafts.write(channelB, "And this"));
        }
        else {
            h.sendRefusals.value = [{ status: 503, body: { code: "PT503", message: "rpc.unavailable" } }];
            await h.shell.sender.send(channelB, "Only for you", { localId: "332485ea-bbed-4784-9aaf-a3ce8bcc23d3", isLast: true, people: [other] });
            h.shell.drafts.write(channelB, "And this");
        }
        h.shell.scheduled.choose(channelB, at);

        await h.shell.scheduled.schedule(channelB);

        expect(asked()).toEqual([]);
        expect(h.shell.drafts.of(channelB).text).toBe("And this");
        expect(h.shell.scheduled.choice(channelB)).toMatchObject({ at, error: "These words are only for the people you chose, so they can't be scheduled." });

        // words for everybody there may wait for their time
        h.shell.sender.pending(channelB).forEach(row => h.shell.sender.discard(row.localId));
        h.shell.drafts.write(channelB, "");
        h.shell.drafts.write(channelB, "Hello all");
        await h.shell.scheduled.schedule(channelB);
        expect(asked()).toEqual(["Hello all"]);
        await h.shell.stop();
    });

    // Two tabs hold the one row that failed, and both try it again.
    test.each([false, true])("words given back by another tab are not given back a second time, sent from there since: %s", async isSent => {
        const signInMark = () => ({ owner: person, kept: true });
        const h = await started({ signInMark });
        h.foundDm.value = channelB;
        h.shell.directMessages.begin([other]);
        await settle();
        answerHistory(h, channelB, 20);
        await settle();
        h.sendRefusals.value = [{ status: 503, body: { code: "PT503", message: "rpc.unavailable" } }];
        const sending = h.shell.directMessages.sendFirst("Only for you");
        await settle();
        answerHistory(h, channelB, 20);
        await sending;
        const [{ localId }] = h.shell.sender.pending(channelB);
        const place = peoplePlace([other]);
        const changed = { status: 409, body: { code: "PT409", message: "rpc.people_changed", hint: "Changed." } };

        const tab = await started({ signInMark, stored: h.stored });
        tab.sendRefusals.value = [changed];
        await tab.shell.sender.retryAll([localId]);
        expect(tab.shell.drafts.of(place).text).toBe("Only for you");
        const key = Object.keys(h.stored).find(key => key.startsWith("rock-chat:draft:") && key.endsWith(place))!;
        if (isSent) {
            tab.shell.drafts.write(place, "");
        }
        await tab.shell.stop();

        // this tab hears of the other's write before its own refusal
        h.fireStorage(key);
        h.shell.directMessages.close();
        h.sendRefusals.value = [changed];
        await h.shell.sender.retryAll([localId]);

        expect(h.shell.drafts.of(place).text).toBe(isSent ? "" : "Only for you");
        expect(h.shell.directMessages.returned).toBeNull();
        expect(h.shell.sender.pending(channelB)).toEqual([]);
        await h.shell.stop();
    });

    test("a send to a found conversation that got no answer names its people on every try, a reload between", async () => {
        const signInMark = () => ({ owner: person, kept: true });
        const h = await started({ signInMark });
        h.foundDm.value = channelB;
        h.shell.directMessages.begin([other]);
        await settle();
        answerHistory(h, channelB, 20);
        await settle();
        const refused = { status: 503, body: { code: "PT503", message: "rpc.unavailable" } };
        h.sendRefusals.value = [refused, refused];
        const sending = h.shell.directMessages.sendFirst("Only for you");
        await settle();
        answerHistory(h, channelB, 20);
        expect(await sending).toBe(false);
        const [{ localId }] = h.shell.sender.pending(channelB);
        await h.shell.sender.retryAll([localId]);
        await h.shell.stop();

        const fresh = await started({ signInMark, stored: h.stored });
        await fresh.shell.sender.retryAll([localId]);

        const expected = { p_client_key: localId, p_people: [other.person_alias_guid] };
        expect([...h.sent, ...fresh.sent].map(send => send.args)).toMatchObject([expected, expected, expected]);
        await fresh.shell.stop();
    });

    test("a found conversation whose history fails keeps the message for retry in that conversation", async () => {
        const signInMark = () => ({ owner: person, kept: true });
        const h = await started({ signInMark });
        h.foundDm.value = channelB;
        h.shell.directMessages.begin([other]);
        await settle();
        answerHistory(h, channelB, 20);
        await settle();

        const sending = h.shell.directMessages.sendFirst("Keep these words");
        await settle();
        const beforeAnswer = { ...h.stored };
        h.history[channelB].shift()!.resolve(fakeResponse(503, { code: "PT503", message: "rpc.unavailable" }));
        expect(await sending).toBe(false);
        expect(h.sent).toHaveLength(0);
        const failed = h.shell.sender.pending(channelB);
        expect(failed).toMatchObject([{ status: "failed", body: "Keep these words" }]);
        await h.shell.stop();

        const fresh = await started({ signInMark, stored: beforeAnswer });
        expect(fresh.sent).toHaveLength(0);
        expect(fresh.shell.sender.pending(channelB)).toMatchObject([{ localId: failed[0].localId, status: "failed" }]);
        await fresh.shell.sender.retryAll([failed[0].localId]);
        expect(fresh.sent.map(send => send.args)).toMatchObject([
            { p_channel_id: channelB, p_body: "Keep these words", p_client_key: failed[0].localId }
        ]);
        await fresh.shell.stop();
    });

    test("reads its last 16 messages through its history, oldest first, opening nothing", async () => {
        const h = await started();
        h.foundDm.value = channelB;
        const before = h.historyCalls.length;

        h.shell.directMessages.begin([other]);
        await settle();
        expect(h.historyCalls.slice(before)).toEqual([expect.objectContaining({ p_channel_id: channelB, p_limit: 16, p_before_id: null, p_after_id: null })]);
        answerHistory(h, channelB, 20);
        await settle();

        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.shell.directMessages.lookup).toEqual({ status: "found", channelId: channelB, isSlow: false });
        expect(h.shell.directMessages.recent?.map(m => m.id)).toEqual([20]);
        await h.shell.stop();
    });
});

describe("the error toast", () => {
    test("dismissing one of two toasts under one code removes exactly the one dismissed", () => {
        const { shell } = build();
        const first = { code: "door.first_message_failed", severity: "failed" as const, text: "Your message to Ada could not be sent." };
        const second = { code: "door.first_message_failed", severity: "failed" as const, text: "Your message to Bo could not be sent." };
        shell.state.errors.push(first, second);

        shell.dismissError(second);

        expect(shell.state.errors).toEqual([first]);
    });
});

describe("the send's answer", () => {
    test("the person's confirmed message carries the pieces the send answered", async () => {
        const h = await started();

        await h.shell.send(mentionBody);
        await settle();

        const confirmed = h.shell.timelines.state(channelA).messages.find(m => m.body === mentionBody);
        expect(confirmed?.pieces).toEqual(mentionPieces);
        expect(confirmed).toHaveProperty("blocks", null);
    });
});

// A message she sends is her input, so the platform marks her page's row active as it decides the
// status the message carries; the send names the page as her typing does, by the same id.
describe("the page a send names", () => {
    test("a message and a thread's reply each name this page's client id", async () => {
        const h = await started();
        const client = h.shell.presence.status.clientId();
        expect(client).toMatch(/^[0-9a-f-]{36}$/);

        await h.shell.send("on my way");
        await (h.shell as unknown as { sendReply: (rootId: number, body: string, isShownInChannel: boolean) => Promise<void> }).sendReply(10, "and here", false);
        await settle();

        expect(h.sent.map(sent => sent.args.p_client)).toEqual([client, client]);
    });
});

describe("a thread's live counts", () => {
    test.each(["followed", "author", "unfollowed", "other"])("the first live reply respects the reader's follow status (%s)", async kind => {
        const h = await started();
        const root = h.shell.timelines.state(channelA).messages[0];
        Object.assign(root, { reply_count: 0, thread_following: null, thread_unread: null, is_own: kind === "author" || kind === "unfollowed" });

        if (kind === "followed" || kind === "unfollowed") {
            h.listAnswers.chat_get_thread_history = { root: { ...root }, messages: [], has_more: false, following: false, read_cursor: null };
            await h.shell.threads.openThread(channelA, root.id);
            h.listAnswers.chat_follow_thread = { following: true };
            expect(await h.shell.threads.follow(root.id, true)).toBe(true);
            if (kind === "unfollowed") {
                h.listAnswers.chat_follow_thread = { following: false };
                expect(await h.shell.threads.follow(root.id, false)).toBe(true);
            }
            await h.shell.threads.closeThread();
        }

        const ben = { person_alias_guid: "a0000003-0000-4000-8000-000000000000", nick_name: "Ben", last_name: "Okafor", avatar_url: null };
        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
            event: "thread.updated",
            payload: { channel_id: channelA, root_id: root.id, reply_count: 1, last_reply_at: "2026-09-23T10:05:00Z", participant_count: 1, repliers: [ben], rev: 2 }
        });
        expect(root.reply_count).toBe(1);
        expect(!!root.thread_unread).toBe(kind === "followed" || kind === "author");
    });

    test("reach the conversation's timeline, so a page read before them does not take them back", async () => {
        const h = await started();
        const live = topicOf(h, channelTopic(tenant, channelA));
        // the join's catch-up finds nothing newer, and a rejoin reads the held root again
        h.history[channelA].shift()?.resolve(fakeResponse(200, { messages: [], read_cursor: 9, unread_count: 0, has_more: false }));
        await settle();
        live.status?.("SUBSCRIBED");
        await settle();
        const rejoin = h.history[channelA].shift();
        expect(rejoin).toBeDefined();

        const ben = { person_alias_guid: "a0000003-0000-4000-8000-000000000000", nick_name: "Ben", last_name: "Okafor", avatar_url: null };
        live.listeners["broadcast"]?.({
            event: "thread.updated",
            payload: { channel_id: channelA, root_id: 10, reply_count: 1, last_reply_at: "2026-09-23T10:05:00Z", participant_count: 1, repliers: [ben], rev: 2 }
        });
        rejoin?.resolve(fakeResponse(200, {
            messages: [{ ...page(10).messages[0], reply_count: 0, last_reply_at: null, participant_count: 0, repliers: null }],
            read_cursor: 9,
            unread_count: 1,
            has_more: false,
            rev: 1
        }));
        await settle();

        const rootHeld = h.shell.timelines.state(channelA).messages.find(m => m.id === 10);
        expect(rootHeld?.reply_count).toBe(1);
        expect(rootHeld?.repliers).toEqual([ben]);
    });
});

// What was sent while a room's topic was down is never heard, so its open Files list is told.
test("a room's topic joined again after a drop tells Search and reads an open Pinned again; its first join does neither", async () => {
    const h = await started();
    const live = topicOf(h, channelTopic(tenant, channelA));
    const rejoined = jest.spyOn(h.shell.search, "rejoined");
    const pins = jest.spyOn(h.shell.pins, "resync");

    live.status?.("SUBSCRIBED");
    expect(rejoined).not.toHaveBeenCalled();
    expect(pins).not.toHaveBeenCalled();

    live.status?.("CHANNEL_ERROR");
    live.status?.("SUBSCRIBED");
    expect(rejoined.mock.calls).toEqual([[channelA]]);
    expect(pins).toHaveBeenCalledTimes(1);
});

describe("unsent messages on this device", () => {
    const signInMark = () => ({ owner: person, kept: true });

    test.each(["save", "clear"])("a throw during %s after the row appears still sends exactly once", async stage => {
        const h = await started({ signInMark });
        h.shell.drafts.write(channelA, "Row words");
        const problem = new Error(stage);
        const log = jest.spyOn(console, "error").mockImplementation(() => undefined);
        const fail = (): never => { throw problem; };
        const fault = stage === "save"
            ? jest.spyOn(h.shell.drafts, "updateSend").mockImplementationOnce(fail)
            : jest.spyOn(h.shell.messageActions, "cancelQuote").mockImplementationOnce(fail);
        try {
            await h.shell.send("Row words");
            expect(log).toHaveBeenCalledWith(expect.any(String), problem);
            expect(h.sent.map(call => call.args.p_body)).toEqual(["Row words"]);
            expect(h.shell.sender.pending(channelA)).toEqual([]);
            expect(h.shell.drafts.of(channelA).text).toBe("");
        }
        finally {
            fault.mockRestore();
            log.mockRestore();
            await h.shell.stop();
        }
        const fresh = await started({ signInMark, stored: h.stored });
        expect(fresh.shell.sender.pending(channelA)).toEqual([]);
        expect(fresh.shell.drafts.of(channelA).text).toBe("");
        await fresh.shell.stop();
    });

    // The first try was posted and its answer lost, and the person deleted the message on another
    // device before they pressed Try again here. Its words are gone for everybody, this page too.
    test.each([
        ["deleted since", "2026-10-06T10:01:00Z", []],
        ["standing", null, ["Red folder"]]
    ])("Try again of a message that was posted after all, %s, settles its row and shows what is left of it", async (_how, deletedAt, shown) => {
        const h = await started({ signInMark });
        h.sendRefusals.value = [
            { status: 503, body: { message: "upstream" } },
            { status: 200, body: { id: 901, created_at: "2026-10-06T10:00:00Z", deleted_at: deletedAt, notice: null, pieces: null, blocks: null, attachments: null } }
        ];
        await h.shell.send("Red folder");
        const [row] = h.shell.sender.pending(channelA);
        expect(row).toMatchObject({ status: "failed", body: "Red folder" });
        h.shell.channels.setSidebar([{ channel_id: channelA, name: channelA, room_kind: "channel", is_member: true, is_unread: false, mention_count: 0, all_mention_count: 0, read_cursor: 10, last_message_id: 10 } as SidebarRow]);

        expect(await h.shell.sender.retryAll([row.localId])).toBe(true);
        await settle();

        expect(h.sent.map(one => one.args.p_client_key)).toEqual([row.localId, row.localId]);
        expect(h.shell.sender.pending(channelA)).toEqual([]);
        expect(h.shell.timelines.state(channelA).messages.filter(m => m.id === 901).map(m => m.body)).toEqual(shown);
        // nor does the room's row in the list take a message that is gone for its newest
        expect(h.shell.channels.rowOf(channelA)?.last_message_id).toBe(deletedAt ? 10 : 901);
        await h.shell.stop();
    });

    // A page read before the delete can still be on its way as the answer comes, or come first and
    // settle the row by itself. The words it carries are gone either way.
    test.each(["before", "after"])("a page read before the delete and landing %s the answer of Try again leaves none of its words", async when => {
        const h = await started({ signInMark });
        const live = topicOf(h, channelTopic(tenant, channelA));
        live.status?.("SUBSCRIBED");
        await settle();
        for (let call = h.history[channelA]?.shift(); call; call = h.history[channelA].shift()) {
            call.resolve(fakeResponse(200, { ...page(10), rev: 5 }));
            await settle();
        }
        h.sendRefusals.value = [
            { status: 503, body: { message: "upstream" } },
            { status: 200, body: { id: 901, created_at: "2026-10-06T10:00:00Z", deleted_at: "2026-10-06T10:01:00Z", notice: null, pieces: null, blocks: null, attachments: null } }
        ];
        await h.shell.send("Red folder");
        const [row] = h.shell.sender.pending(channelA);
        live.status?.("CHANNEL_ERROR", new Error("channel error: connection lost"));
        live.status?.("SUBSCRIBED");
        await settle();
        const held = h.history[channelA].splice(0);
        expect(held).toHaveLength(1);
        const release = async (): Promise<void> => {
            const posted = { ...page(901).messages[0], id: 901, person_alias_guid: person, is_own: true, body: "Red folder", client_key: row.localId, created_at: "2026-10-06T10:00:00Z" };
            held[0].resolve(fakeResponse(200, { ...page(901), messages: [posted], rev: 6 }));
            await settle();
            for (let call = h.history[channelA].shift(); call; call = h.history[channelA].shift()) {
                call.resolve(fakeResponse(200, { ...page(901), messages: [posted], rev: 6 }));
                await settle();
            }
        };

        h.heldSends.value = [];
        const trying = h.shell.sender.retryAll([row.localId]);
        await settle();
        if (when === "before") {
            await release();
            expect(h.shell.timelines.state(channelA).messages.filter(m => m.id === 901).map(m => m.body)).toEqual(["Red folder"]);
        }
        h.heldSends.value.forEach(answer => answer.resolve());
        await trying;
        if (when === "after") {
            await release();
        }
        await settle();

        expect(h.sent).toHaveLength(2);
        expect(h.shell.sender.pending(channelA)).toEqual([]);
        const shown = h.shell.timelines.state(channelA).messages.filter(m => m.id === 901);
        expect(shown.length).toBeGreaterThan(0);
        expect(shown.map(m => [m.body, !!m.deleted_at])).toEqual(shown.map(() => [null, true]));
        await h.shell.stop();
    });

    test("a throw applying the answer makes the row retryable under its original key", async () => {
        const h = await started({ signInMark });
        const problem = new Error("apply answer");
        const log = jest.spyOn(console, "error").mockImplementation(() => undefined);
        const upsert = jest.spyOn(h.shell.timelines, "upsert").mockImplementationOnce(() => { throw problem; });
        try {
            await h.shell.send("Row words");
            const key = h.sent[0].args.p_client_key as string;
            expect(log).toHaveBeenCalledWith(expect.any(String), problem);
            expect(h.shell.sender.pending(channelA)).toMatchObject([{ status: "failed", localId: key, body: "Row words" }]);
            expect(await h.shell.sender.retryAll([key])).toBe(true);
            expect(h.sent.map(call => call.args.p_client_key)).toEqual([key, key]);
            expect(h.shell.sender.pending(channelA)).toEqual([]);
        }
        finally {
            upsert.mockRestore();
            log.mockRestore();
            await h.shell.stop();
        }
    });

    test("only an ordinary send from the box clears its schedule warning", async () => {
        const h = await started({ signInMark });
        const { drafts, scheduled } = h.shell;
        drafts.write(channelA, "Words");
        drafts.setLater(channelA, {
            sendAt: "2030-01-01T00:00:00Z",
            asked: { id: "c0000009-0000-4000-8000-000000000001", body: "Words" }
        });
        scheduled.stopChecking(channelA);
        expect(scheduled.choice(channelA).error).toContain("This message may still be scheduled");
        await h.shell.sendReply(10, "Thread reply", false);
        expect(scheduled.choice(channelA).error).toContain("This message may still be scheduled");
        await h.shell.send("Words");
        expect(drafts.of(channelA).text).toBe("");
        expect(scheduled.choice(channelA).error).toBeNull();
        await h.shell.stop();
    });

    test("a send refused as the sign-in ends comes back for the same person without sending again", async () => {
        const h = await started({ signInMark });
        h.mintGate.value = "sign_in_required";
        h.sendRefusals.value = [{ status: 401, body: { message: "auth.expired" } }];
        await h.shell.send("Please keep this");
        const key = h.sent[0].args.p_client_key;
        await h.shell.stop();

        const fresh = await started({ signInMark, stored: h.stored });
        expect(fresh.sent).toHaveLength(0);
        expect(fresh.shell.sender.pending(channelA)).toMatchObject([{ status: "failed", localId: key, body: "Please keep this" }]);
        await fresh.shell.stop();
    });

    test("a closed room keeps every failed message beside the draft, in order, until confirmed or deleted", async () => {
        const h = await started({ signInMark });
        const words = ["Lavender day", "Copper star", "Amber meadow"];
        h.heldSends.value = [];
        const attempts = words.map(body => h.shell.send(body));
        await settle();
        h.heldSends.value.forEach(call => call.reject(new TypeError("Failed to fetch")));
        await Promise.all(attempts);
        const keys = h.shell.sender.pending(channelA).map(row => row.localId);
        h.heldSends.value = null;
        h.sendRefusals.value = [{ status: 403, body: { code: "42501", message: "authz.leaders_only" } }];
        await h.shell.sender.retryAll([keys[0]]);
        await h.shell.stop();

        const fresh = await started({ signInMark, stored: { ...h.stored } });
        expect(fresh.sent).toHaveLength(0);
        expect(fresh.shell.drafts.of(channelA).text).toBe(words[0]);
        expect(fresh.shell.sender.pending(channelA).map(row => [row.status, row.localId, row.body])).toEqual([
            ["failed", keys[1], words[1]], ["failed", keys[2], words[2]]
        ]);
        fresh.shell.sender.discard(keys[1]);
        await fresh.shell.sender.retryAll([keys[2]]);
        expect(fresh.sent.map(send => send.args.p_client_key)).toEqual([keys[2]]);
        await fresh.shell.stop();
        const again = await started({ signInMark, stored: fresh.stored });
        expect(again.shell.sender.pending(channelA)).toEqual([]);
        expect(again.shell.drafts.of(channelA).text).toBe(words[0]);
        await again.shell.stop();
    });

    test("a lost GIF leaves its caption, never its links or a retry that could send the caption alone", async () => {
        const h = await started({ signInMark });
        h.shell.trayOf(channelA).stageGif({
            slug: "dance", title: "Dance", url: "https://static.klipy.com/dance.mp4",
            still: "https://static.klipy.com/dance.jpg", width: 400, height: 300, token: "gif-token"
        });
        h.sendRefusals.value = [{ status: 503, body: { code: "PT503", message: "rpc.unavailable" } }];
        await h.shell.send("See this");
        await h.shell.stop();
        expect(JSON.stringify(h.stored)).not.toMatch(/klipy|gif-token/);

        const fresh = await started({ signInMark, stored: h.stored });
        const [row] = fresh.shell.sender.pending(channelA);
        expect(row).toMatchObject({ body: "See this", status: "failed", errorCode: "rpc.attachment_missing" });
        expect(await fresh.shell.sender.retryAll([row.localId])).toBe(false);
        expect(fresh.sent).toHaveLength(0);
        await fresh.shell.stop();
    });

    test("a reply is saved before the box clears and a copy from history settles it after reload", async () => {
        const h = await started({ signInMark });
        const place = quoteKey(channelA, 10);
        h.shell.drafts.write(place, mentionBody);
        h.shell.drafts.addMention(place, mentionPieces[1]);
        h.shell.drafts.flush();
        h.heldSends.value = [];
        const sending = h.shell.sendReply(10, mentionBody, true);
        const stored = { ...h.stored };
        await settle();
        const key = h.sent[0].args.p_client_key as string;
        h.heldSends.value[0].resolve();
        await sending;
        await h.shell.stop();

        const fresh = await started({ signInMark, stored });
        expect(fresh.sent).toHaveLength(0);
        expect(fresh.shell.drafts.of(place).text).toBe("");
        expect(fresh.shell.sender.pending(channelA)).toMatchObject([{
            status: "failed", localId: key, parentId: 10, isShownInChannel: true, body: mentionBody, mentions: [mentionPieces[1]]
        }]);
        fresh.shell.timelines.upsert(channelA, { ...page(11).messages[0], client_key: key });
        expect(fresh.shell.sender.pending(channelA)).toEqual([]);
        expect(JSON.stringify(stored)).not.toContain(key);
        await fresh.shell.stop();
    });
});

// The person's own message reaches the page as the send's answer and as its live copy, in either
// order. The live copy carries the send's key, so it goes straight into the timeline, takes the
// place of the row still sending and settles the send at once, the answer merging into it later.
describe("the person's own live copy while their send is out", () => {
    test("Up opens no message before the one on its way, and opens that one once it has gone", async () => {
        const h = await started();
        const own = { ...page(11).messages[0], person_alias_guid: person, is_own: true };
        h.shell.timelines.upsert(channelA, own);
        const { messageActions } = h.shell;
        h.heldSends.value = [];
        const sending = h.shell.send("second");
        await settle();
        expect(messageActions.startEditNewest(channelA)).toBe(false);
        expect(messageActions.state.editing).toBeNull();

        h.heldSends.value.shift()!.resolve();
        await sending;
        expect(messageActions.startEditNewest(channelA)).toBe(true);
        expect(messageActions.state.editing?.messageId).toBe(901);
        messageActions.cancelEdit();

        const replying = h.shell.sendReply(10, "only in the thread", false);
        await settle();
        expect(messageActions.startEditNewest(channelA)).toBe(true);
        expect(messageActions.state.editing?.messageId).toBe(901);
        messageActions.cancelEdit();
        h.heldSends.value.shift()!.resolve();
        await replying;

        const showing = h.shell.sendReply(10, "in both", true);
        await settle();
        expect(messageActions.startEditNewest(channelA)).toBe(false);
        h.heldSends.value.shift()!.reject(new TypeError("Failed to fetch"));
        await showing;
        // A send that failed waits on its own row, so it keeps Up from nothing.
        expect(messageActions.startEditNewest(channelA)).toBe(true);
        expect(messageActions.state.editing?.messageId).toBe(901);
        await h.shell.stop();
    });

    test("settles the send before its answer, and the answer then merges into the one message", async () => {
        const h = await started();
        h.heldSends.value = [];
        let isSent = false;
        const sending = h.shell.send("on my way").then(() => isSent = true);
        await settle();
        const key = h.sent[0].args.p_client_key as string;

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
            event: "message.created",
            payload: { id: 901, channel_id: channelA, parent_id: null, shown_in_channel: false, person_alias_guid: person, message_type: "text", body: "on my way", created_at: "2026-10-06T10:00:00Z", client_key: key }
        });
        await settle();
        expect(isSent).toBe(true);
        expect(h.shell.sender.pending(channelA)).toEqual([]);
        expect(h.shell.timelines.state(channelA).messages.map(m => [m.id, m.client_key ?? null])).toEqual([[10, null], [901, key]]);

        h.heldSends.value[0].resolve();
        await sending;
        await settle();
        expect(h.shell.timelines.state(channelA).messages.map(m => [m.id, m.client_key ?? null])).toEqual([[10, null], [901, key]]);
        expect(h.shell.sender.pending(channelA)).toEqual([]);
    });

    test("a reply shown only in its thread is settled by its live copy in the open thread, before its answer", async () => {
        const h = await started();
        const opening = h.shell.threads.openThread(channelA, 10);
        await settle();
        const root = { id: 10, person_alias_guid: "a0000001-0000-4000-8000-000000000000", message_type: "text", body: "m10", created_at: "2026-09-23T10:00:00Z" };
        h.saves[h.saves.length - 1].answer.resolve(fakeResponse(200, { root, messages: [], read_cursor: null, unread_count: 0, following: true, has_more: false }));
        await opening;

        h.sendRefusals.value = [{ status: 200, body: { id: 901, created_at: "2026-10-06T10:00:00Z", notice: "Waiting for review." } }];
        h.heldSends.value = [];
        let isSent = false;
        const sending = (h.shell as unknown as { sendReply: (rootId: number, body: string, isShownInChannel: boolean) => Promise<void> })
            .sendReply(10, "just here", false).then(() => isSent = true);
        await settle();
        const key = h.sent[0].args.p_client_key as string;

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
            event: "message.created",
            payload: { id: 901, channel_id: channelA, parent_id: 10, shown_in_channel: false, person_alias_guid: person, message_type: "text", body: "just here", created_at: "2026-10-06T10:00:00Z", client_key: key }
        });
        await settle();
        expect(isSent).toBe(true);
        expect(h.shell.sender.pending(channelA)).toEqual([]);
        expect(h.shell.threads.state.thread?.replies.map(r => r.id)).toEqual([901]);

        h.heldSends.value[0].resolve();
        await sending;
        await settle();
        expect(h.shell.threads.state.thread?.replies[0].notice).toBe("Waiting for review.");
        expect(h.shell.threads.state.thread?.replies.map(r => r.id)).toEqual([901]);
        expect(h.shell.timelines.state(channelA).messages.map(m => m.id)).toEqual([10]);
    });

    // No view keeps a reply shown only in a thread that is not open, so the shell itself hears
    // every keyed copy on the channel topic; otherwise a lost answer leaves the send out for good.
    test("a reply shown only in a thread that is not open is settled by its live copy when its answer never comes", async () => {
        const h = await started();
        h.heldSends.value = [];
        let isSent = false;
        void (h.shell as unknown as { sendReply: (rootId: number, body: string, isShownInChannel: boolean) => Promise<void> })
            .sendReply(10, "just here", false).then(() => isSent = true);
        await settle();
        const key = h.sent[0].args.p_client_key as string;

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
            event: "message.created",
            payload: { id: 901, channel_id: channelA, parent_id: 10, shown_in_channel: false, person_alias_guid: person, message_type: "text", body: "just here", created_at: "2026-10-06T10:00:00Z", client_key: key }
        });
        await settle();

        expect(isSent).toBe(true);
        expect(h.shell.sender.pending(channelA)).toEqual([]);
        expect(h.shell.timelines.state(channelA).messages.map(m => m.id)).toEqual([10]);
    });

    // A thread page that arrives after its thread was left is dropped by the thread, yet the reply
    // in it is posted, so the send it carries settles all the same.
    test("a reply in a thread page dropped because the thread was left settles its send", async () => {
        const h = await started();
        h.heldSends.value = [];
        const opening = h.shell.threads.openThread(channelA, 10);
        await settle();
        let isSent = false;
        void (h.shell as unknown as { sendReply: (rootId: number, body: string, isShownInChannel: boolean) => Promise<void> })
            .sendReply(10, "just here", false).then(() => isSent = true);
        await settle();
        const key = h.sent[0].args.p_client_key as string;
        await h.shell.threads.closeThread();

        const root = { id: 10, person_alias_guid: "a0000001-0000-4000-8000-000000000000", message_type: "text", body: "m10", created_at: "2026-09-23T10:00:00Z" };
        const reply = { id: 901, parent_id: 10, shown_in_channel: false, person_alias_guid: person, message_type: "text", body: "just here", created_at: "2026-10-06T10:00:00Z", client_key: key };
        h.saves.find(s => s.channelId === undefined && s.messageId === undefined)?.answer.resolve(fakeResponse(200, { root, messages: [reply], read_cursor: null, unread_count: 0, following: true, has_more: false }));
        await opening;
        await new Promise(resolve => setTimeout(resolve, 0));
        await settle();

        expect(h.shell.threads.state.thread).toBeNull();
        expect(isSent).toBe(true);
        expect(h.shell.sender.pending(channelA)).toEqual([]);
    });
});

// A key is a uuid, and the platform or a proxy may write a uuid back in upper case; the copy is
// still the send's, in the conversation and in the open thread.
describe("a send key on the wire in upper case", () => {
    test("settles the send in the conversation and is held in lower case", async () => {
        const h = await started();
        h.heldSends.value = [];
        let isSent = false;
        void h.shell.send("on my way").then(() => isSent = true);
        await settle();
        const key = h.sent[0].args.p_client_key as string;

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
            event: "message.created",
            payload: { id: 901, channel_id: channelA, parent_id: null, shown_in_channel: false, person_alias_guid: person, message_type: "text", body: "on my way", created_at: "2026-10-06T10:00:00Z", client_key: key.toUpperCase() }
        });
        await settle();

        expect(isSent).toBe(true);
        expect(h.shell.sender.pending(channelA)).toEqual([]);
        expect(h.shell.timelines.state(channelA).messages.map(m => [m.id, m.client_key ?? null])).toEqual([[10, null], [901, key]]);
    });

    test("is held in lower case in the open thread, from its live copy and from a page", async () => {
        const h = await started();
        const opening = h.shell.threads.openThread(channelA, 10);
        await settle();
        const root = { id: 10, person_alias_guid: "a0000001-0000-4000-8000-000000000000", message_type: "text", body: "m10", created_at: "2026-09-23T10:00:00Z" };
        const older = { id: 800, parent_id: 10, shown_in_channel: false, person_alias_guid: person, message_type: "text", body: "before", created_at: "2026-10-06T09:00:00Z", client_key: "ABCDEF01-0000-4000-8000-000000000000" };
        h.saves[h.saves.length - 1].answer.resolve(fakeResponse(200, { root, messages: [older], read_cursor: null, unread_count: 0, following: true, has_more: false }));
        await opening;

        h.heldSends.value = [];
        let isSent = false;
        void (h.shell as unknown as { sendReply: (rootId: number, body: string, isShownInChannel: boolean) => Promise<void> })
            .sendReply(10, "just here", false).then(() => isSent = true);
        await settle();
        const key = h.sent[0].args.p_client_key as string;

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
            event: "message.created",
            payload: { id: 901, channel_id: channelA, parent_id: 10, shown_in_channel: false, person_alias_guid: person, message_type: "text", body: "just here", created_at: "2026-10-06T10:00:00Z", client_key: key.toUpperCase() }
        });
        await settle();

        expect(isSent).toBe(true);
        expect(h.shell.threads.state.thread?.replies.map(r => [r.id, r.client_key])).toEqual([[800, "abcdef01-0000-4000-8000-000000000000"], [901, key]]);
    });
});

describe("a reply in a thread", () => {
    // The shell sends a reply to the open conversation as shell.sendReply(rootId, body,
    // isShownInChannel), through the same sender and retry key as any message.
    type ReplyingShell = { sendReply: (rootId: number, body: string, isShownInChannel: boolean) => Promise<void> };

    test("sends chat_send_message with its root, whether it is also shown in the conversation, and a key", async () => {
        const h = await started();
        const shell = h.shell as unknown as ReplyingShell;

        await shell.sendReply(10, "count me in", false);
        await shell.sendReply(10, "and everyone", true);
        await settle();

        expect(h.sent.map(s => s.args)).toEqual([
            expect.objectContaining({ p_channel_id: channelA, p_body: "count me in", p_parent_id: 10, p_shown_in_channel: false, p_client_key: expect.any(String) }),
            expect.objectContaining({ p_channel_id: channelA, p_body: "and everyone", p_parent_id: 10, p_shown_in_channel: true, p_client_key: expect.any(String) })
        ]);
    });

    test("an ordinary send still names no root", async () => {
        const h = await started();

        await h.shell.send("plain");
        await settle();

        expect(h.sent[0].args.p_parent_id ?? null).toBeNull();
        expect(h.sent[0].args.p_shown_in_channel ?? false).toBe(false);
    });
});

// A quote waits under its conversation's key, quoteKey(channelId), or its thread's,
// quoteKey(channelId, rootId), until the next send there. That send names it to the platform as
// p_quoted_message_id and uses it up, so the strip leaves as the text does.
describe("a quoted send", () => {
    type ReplyingShell = { sendReply: (rootId: number, body: string, isShownInChannel: boolean) => Promise<void> };

    test("carries the conversation's quote and uses it up", async () => {
        const h = await started();
        h.shell.messageActions.startQuote(quoteKey(channelA), page(10).messages[0]);

        await h.shell.send("count me in");
        await h.shell.send("and again");
        await settle();

        expect(h.sent[0].args.p_quoted_message_id).toBe(10);
        expect(h.sent[1].args.p_quoted_message_id ?? null).toBeNull();
        expect(h.shell.messageActions.state.quotes[quoteKey(channelA)]).toBeUndefined();
    });

    test("a thread's reply carries its thread's quote and leaves the conversation's", async () => {
        const h = await started();
        const conversationQuote = page(10).messages[0];
        const threadQuote = { ...conversationQuote, id: 11 };
        h.shell.messageActions.startQuote(quoteKey(channelA), conversationQuote);
        h.shell.messageActions.startQuote(quoteKey(channelA, 10), threadQuote);

        await (h.shell as unknown as ReplyingShell).sendReply(10, "count me in", false);
        await settle();

        expect(h.sent[0].args).toEqual(expect.objectContaining({ p_parent_id: 10, p_quoted_message_id: 11 }));
        expect(h.shell.messageActions.state.quotes[quoteKey(channelA, 10)]).toBeUndefined();
        expect(h.shell.messageActions.state.quotes[quoteKey(channelA)]).toEqual(conversationQuote);
    });
});

// A forward and a reply in a direct message are ordinary sends whose quote names a message in
// another room, and how it crossed: chat_send_message's p_quote_kind, "forward" or "reply".
describe("a send that carries a message across rooms", () => {
    type CrossingShell = {
        forwards: {
            ask: (channelId: string, message: TimelineMessage) => void,
            chooseRoom: (room: RoomPick) => void,
            state: { note: string },
            confirm: () => Promise<void>
        },
        replyInDm: (channelId: string, message: TimelineMessage, isHere: () => boolean) => Promise<boolean>
    };

    test("searching To reads no details for groups with more people than faces", async () => {
        const h = build();
        h.bootstrap.value = { channels: [
            { channel_id: channelA, name: "Prayer", title: "Prayer", room_kind: "channel", is_member: true },
            { channel_id: channelB, name: "Facilities", title: "Facilities", room_kind: "group", dm_other_count: 5, dm_people: [], is_member: true, can_post: true }
        ] };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        const reads = h.channelReads.length;
        h.listAnswers.chat_search_people = { people: [] };
        h.shell.forwards.ask(channelA, page(10).messages[0]);
        h.shell.forwards.setQuery("Facilities");
        h.shell.forwards.retry();
        await settle();
        expect(h.shell.forwards.isSearching()).toBe(false);
        expect(h.shell.forwards.results()).toEqual([]);
        expect(h.shell.forwards.roomResults().map(room => room.channel_id)).toEqual([channelB]);
        expect(h.channelReads).toHaveLength(reads);
        await h.shell.stop();
    });

    test("a simultaneous ordinary failure in the same room cannot lend Forward its text or key", async () => {
        const h = await started();
        const { forwards, sender } = h.shell;
        h.heldSends.value = [];
        h.sendRefusals.value = ["rpc.rate_limited", "rpc.unavailable"].map(message => ({ status: 503, body: { code: "PT503", message } }));
        const ordinary = sender.send(channelB, "Ordinary");
        await settle();
        forwards.ask(channelA, page(10).messages[0]);
        forwards.chooseRoom({ channel_id: channelB, name: "Facilities", is_public: true, icon_url: null });
        forwards.state.note = "Forward";
        const forwarding = forwards.confirm();
        await settle();
        h.heldSends.value[1].resolve();
        h.heldSends.value[0].resolve();
        await Promise.all([ordinary, forwarding]);
        h.heldSends.value = null;
        expect(forwards.state.stopped?.error.code).toBe("rpc.unavailable");
        await forwards.confirm();
        expect(h.sent[2].args).toMatchObject({ p_body: "Forward", p_quoted_message_id: 10, p_client_key: h.sent[1].args.p_client_key });
        expect(sender.pending(channelB).map(row => row.body)).toEqual(["Ordinary"]);
        await h.shell.stop();
    });

    // It can still be cancelled, and nothing keeps its note, so it never waits behind a message.
    test("a forward goes at once beside a message on its way, so Cancel and a reload find it already out", async () => {
        const h = await started();
        const { forwards, sender } = h.shell;
        h.heldSends.value = [];
        const ordinary = sender.send(channelB, "Ordinary");
        const next = sender.send(channelB, "Next");
        await settle();
        forwards.ask(channelA, page(10).messages[0]);
        forwards.chooseRoom({ channel_id: channelB, name: "Facilities", is_public: true, icon_url: null });
        forwards.state.note = "Keep this note";
        const forwarding = forwards.confirm();
        await settle();
        expect(h.sent.map(sent => sent.body)).toEqual(["Ordinary", "Keep this note"]);

        forwards.close();
        await settle();
        const [first, forward] = h.heldSends.value;
        h.heldSends.value = null;
        // nor does it hold back or stop what waits in the conversation's line
        forward.reject(new TypeError("Failed to fetch"));
        await forwarding;
        expect(sender.pending(channelB).map(row => [row.body, row.status])).toEqual([["Ordinary", "sending"], ["Next", "sending"], ["Keep this note", "failed"]]);
        first.resolve();
        await Promise.all([ordinary, next]);

        expect(h.sent.map(sent => sent.body)).toEqual(["Ordinary", "Keep this note", "Next"]);
        await h.shell.stop();
    });

    test.each([true, false])("a stored copy settles a lost forward in the open window (another chip %s)", async hasMore => {
        const h = await started();
        const { forwards, sender } = h.shell;
        h.heldSends.value = [];
        forwards.ask(channelA, page(10).messages[0]);
        forwards.chooseRoom({ channel_id: channelB, name: "Facilities", is_public: true, icon_url: null });
        if (hasMore) {
            forwards.chooseRoom({ channel_id: channelA, name: "Prayer Requests", is_public: true, icon_url: null });
        }
        const forwarding = forwards.confirm();
        await settle();
        h.heldSends.value[0].reject(new TypeError("Failed to fetch"));
        await forwarding;
        expect(forwards.state.stopped?.text).toContain("Facilities");
        sender.landed({ client_key: String(h.sent[0].args.p_client_key), id: 901 });
        await settle();
        expect(forwards.state.stopped).toBeNull();
        expect(forwards.state.chosenRooms.map(room => room.channel_id)).toEqual(hasMore ? [channelA] : []);
        if (hasMore) {
            expect(forwards.state.sentNames).toEqual(["Facilities"]);
        }
        else {
            expect(forwards.state.message).toBeNull();
            expect(h.toasts).toContainEqual({ code: "forwarded", text: "Forwarded to 1 conversation" });
        }
        expect(h.sent).toHaveLength(1);
        await h.shell.stop();
    });

    test("a forward sends its note once to each conversation chosen, naming the original and its kind", async () => {
        const h = await started();
        const shell = h.shell as unknown as CrossingShell;
        shell.forwards.ask(channelA, page(10).messages[0]);
        shell.forwards.chooseRoom({ channel_id: channelB, name: "Facilities", is_public: true, icon_url: null });
        shell.forwards.state.note = "For your list";

        await shell.forwards.confirm();
        await settle();

        expect(h.sent.map(sent => sent.args)).toEqual([expect.objectContaining({ p_channel_id: channelB, p_body: "For your list", p_quoted_message_id: 10, p_quote_kind: "forward" })]);
        await h.shell.stop();
    });

    // Cancel while Forwarding: the send already out cannot be called back, so it finishes and the
    // notice says what went once its answer comes, though the dialog has closed; nothing more goes.
    test("Cancel while a forward's first send is out sends nothing more, and says what went once that send answers", async () => {
        const h = await started();
        const shell = h.shell as unknown as CrossingShell & { forwards: { close: () => void } };
        h.heldSends.value = [];
        shell.forwards.ask(channelA, page(10).messages[0]);
        shell.forwards.chooseRoom({ channel_id: channelB, name: "Facilities", is_public: true, icon_url: null });
        shell.forwards.chooseRoom({ channel_id: channelA, name: "Prayer Requests", is_public: true, icon_url: null });
        shell.forwards.state.note = "For your list";

        const forwarding = shell.forwards.confirm();
        await settle();
        expect(h.heldSends.value).toHaveLength(1);
        shell.forwards.close();
        await settle();
        expect(h.toasts).toEqual([]);

        h.heldSends.value[0].resolve();
        await forwarding;
        await settle();

        expect(h.sent.map(sent => sent.channelId)).toEqual([channelB]);
        expect(h.toasts).toEqual([{ code: "forwarded", text: "Forwarded to 1 conversation" }]);
        await h.shell.stop();
    });

    // The send that met a drop waits in its room as any failed send does, under its key, and stays
    // chosen in the dialog with the rest, which the drop stopped, with no failure notice beside the
    // connection's state. Forward sends that same row again, so a send stored with its answer lost
    // is answered as the first rather than posted twice.
    test("a forward's send the connection failed stays chosen with no notice, and Forward sends that row again under its key", async () => {
        const h = await started();
        const shell = h.shell as unknown as CrossingShell & { forwards: { state: { chosenRooms: Array<Pick<RoomPick, "channel_id">>, message: TimelineMessage | null, stopped: { text: string } | null } } };
        h.sendRefusals.value = [{ status: 503, body: { code: "PT503", message: "rpc.unavailable" } }];
        shell.forwards.ask(channelA, page(10).messages[0]);
        shell.forwards.chooseRoom({ channel_id: channelB, name: "Facilities", is_public: true, icon_url: null });
        shell.forwards.chooseRoom({ channel_id: channelA, name: "Prayer Requests", is_public: true, icon_url: null });

        await shell.forwards.confirm();
        await settle();

        expect(h.sent.map(sent => sent.channelId)).toEqual([channelB]);
        expect(h.shell.sender.pending(channelB).map(row => row.status)).toEqual(["failed"]);
        expect(shell.forwards.state.chosenRooms.map(room => room.channel_id)).toEqual([channelB, channelA]);
        expect(shell.forwards.state.message).not.toBeNull();
        expect(h.toasts).toEqual([]);
        // one failure with chat reached shows no state, so the dialog is handed what to say
        expect(h.shell.state.connection.cause).toBe("ok");
        expect(shell.forwards.state.stopped?.text).toMatch(/^Couldn't forward to Facilities: \S/);

        await shell.forwards.confirm();
        await settle();

        expect(h.sent.map(sent => sent.channelId)).toEqual([channelB, channelB, channelA]);
        expect(h.sent[1].args.p_client_key).toBe(h.sent[0].args.p_client_key);
        expect(h.shell.sender.pending(channelB)).toEqual([]);
        expect(h.toasts).toEqual([{ code: "forwarded", text: "Forwarded to 2 conversations" }]);
        await h.shell.stop();
    });

    // The row left in the room holds the words first sent, so a changed note never goes out as that
    // row, nor leaves it there for the room's own Try again.
    test.each([["rewritten", "Please pray"], ["cleared", ""]])("a forward's note %s after a read-only refusal goes as a new message, and the row with the old words is gone", async (_how, changed) => {
        const h = await started();
        const shell = h.shell as unknown as CrossingShell;
        h.sendRefusals.value = [{ status: 503, body: { code: "PT503", message: "rpc.read_only" } }];
        shell.forwards.ask(channelA, page(10).messages[0]);
        shell.forwards.chooseRoom({ channel_id: channelB, name: "Facilities", is_public: true, icon_url: null });
        shell.forwards.state.note = "Don't tell Ben";
        await shell.forwards.confirm();
        await settle();

        shell.forwards.state.note = changed;
        await shell.forwards.confirm();
        await settle();

        expect(h.sent.map(sent => [sent.channelId, sent.args.p_body ?? ""])).toEqual([[channelB, "Don't tell Ben"], [channelB, changed]]);
        expect(h.sent[1].args.p_client_key).not.toBe(h.sent[0].args.p_client_key);
        expect(h.shell.sender.pending(channelB)).toEqual([]);
        await h.shell.stop();
    });

    // Nothing is queued or sent again while chat cannot reach its server, as Send sends nothing.
    test("a forward sends nothing while the connection owner's state shows", async () => {
        const h = await started();
        const shell = h.shell as unknown as CrossingShell;
        h.bootstrap.value = new TypeError("Failed to fetch");
        h.fireOffline();
        await settle();
        expect(h.shell.state.connection.cause).toBe("offline");

        shell.forwards.ask(channelA, page(10).messages[0]);
        shell.forwards.chooseRoom({ channel_id: channelB, name: "Facilities", is_public: true, icon_url: null });
        await shell.forwards.confirm();
        await settle();

        expect(h.sent).toEqual([]);
        await h.shell.stop();
    });

    test("Reply in direct message opens the author's direct message with the original quoted, and its send names the kind reply", async () => {
        const h = await started();
        const shell = h.shell as unknown as CrossingShell;
        h.foundDm.value = channelB;

        const replying = shell.replyInDm(channelA, page(10).messages[0], () => true);
        await settle();
        answerHistory(h, channelB, 20);
        await replying;
        await settle();

        expect(h.shell.state.activeChannelId).toBe(channelB);
        expect(h.shell.messageActions.state.quotes[quoteKey(channelB)]).toEqual(expect.objectContaining({ id: 10 }));

        await h.shell.send("Praying with you");
        await settle();

        expect(h.sent.map(sent => sent.args)).toEqual([expect.objectContaining({ p_channel_id: channelB, p_body: "Praying with you", p_quoted_message_id: 10, p_quote_kind: "reply" })]);
        await h.shell.stop();
    });

    // Nothing opened, so the toast is the only word of it: a failure, which stays until let go.
    test("Reply in direct message to an author whose conversation cannot start says why in a failure toast, and stays in the room", async () => {
        const h = await started({
            startDirectMessage: async () => ({ code: "door.refused", channelGuid: null, isPending: false, message: "Linda isn't taking messages.", personAliasGuid: null })
        });
        const shell = h.shell as unknown as CrossingShell;

        await shell.replyInDm(channelA, page(10).messages[0], () => true);
        await settle();

        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.toasts).toEqual([{ code: "reply-in-dm-refused", text: "Linda isn't taking messages.", tone: "failure" }]);
        await h.shell.stop();
    });

    /**
     * The notices the shell raised, drawn as the block draws them: by the toast, beside the whole
     * chat's connection state as the shell holds it.
     */
    function drawnNotices(h: ReturnType<typeof build>): VueWrapper {
        const provide = providedSession();
        const session = provide[Object.getOwnPropertySymbols(provide)[0] as unknown as keyof typeof provide];
        (session as unknown as { connection: unknown }).connection = computed(() => h.shell.state.connection);
        return mount(ErrorToast, { props: { errors: [], notices: h.notices }, global: { provide } });
    }

    // The connection drops as Reply in direct message looks for the author's conversation. The
    // whole chat's state says why and holds the one Try again, so no notice is drawn beside it.
    test("Reply in direct message that cannot reach the platform draws no notice beside the connection state, which says why", async () => {
        const h = await started();
        const shell = h.shell as unknown as CrossingShell;
        h.foundDm.value = new TypeError("Failed to fetch");
        h.bootstrap.value = new TypeError("Failed to fetch");

        await shell.replyInDm(channelA, page(10).messages[0], () => true);
        await settle();

        expect(h.shell.state.connection.cause).toBe("offline");
        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.toasts.map(t => t.code)).toEqual(["reply-in-dm-refused"]);
        const toast = drawnNotices(h);
        await nextTick();
        expect(toast.findAll(".chat-notice")).toHaveLength(0);
        toast.unmount();
        await h.shell.stop();
    });

    // A refusal is Rock's own answer, which the connection state does not explain, so it stays
    // drawn as a failure whatever the state says.
    test("Reply in direct message that Rock refuses keeps its failure notice while the connection state shows", async () => {
        const h = await started({
            startDirectMessage: async () => ({ code: "door.target_not_eligible", channelGuid: null, isPending: false, message: "Linda Decker cannot be messaged.", personAliasGuid: null })
        });
        const shell = h.shell as unknown as CrossingShell;

        await shell.replyInDm(channelA, page(10).messages[0], () => true);
        await settle();
        h.bootstrap.value = new TypeError("Failed to fetch");
        h.fireOffline();
        await settle();

        expect(h.shell.state.connection.cause).toBe("offline");
        expect(h.notices).toEqual([expect.objectContaining({ code: "reply-in-dm-refused", error: expect.objectContaining({ code: "door.target_not_eligible" }) })]);
        const toast = drawnNotices(h);
        await nextTick();
        const drawn = toast.get("[data-code='reply-in-dm-refused']");
        expect(drawn.text()).toBe("Linda Decker cannot be messaged.");
        expect(drawn.classes()).toContain("is-failure");
        toast.unmount();
        await h.shell.stop();
    });

    test("a quote of a message in the same room names no kind", async () => {
        const h = await started();
        h.shell.messageActions.startQuote(quoteKey(channelA), page(10).messages[0]);

        await h.shell.send("count me in");
        await settle();

        expect("p_quote_kind" in h.sent[0].args).toBe(false);
        await h.shell.stop();
    });
});

// Without the browser's cryptographic generator a send makes no key and so no row: nothing in the
// feed would say what became of the text, so the shell says it, in the direct message's words.
describe("a send in a browser that cannot make a send key", () => {
    type ReplyingShell = { sendReply: (rootId: number, body: string, isShownInChannel: boolean) => Promise<void> };

    async function withoutCrypto(run: () => Promise<void>): Promise<void> {
        const original = Object.getOwnPropertyDescriptor(globalThis, "crypto");
        Object.defineProperty(globalThis, "crypto", { value: undefined, configurable: true, writable: true });
        try {
            await run();
        }
        finally {
            if (original) {
                Object.defineProperty(globalThis, "crypto", original);
            }
        }
    }

    test("sends nothing and says it cannot send securely, for a message and a reply", async () => {
        const h = await started();

        await withoutCrypto(async () => {
            await h.shell.send("plain");
            await (h.shell as unknown as ReplyingShell).sendReply(10, "a reply", false);
        });
        await settle();

        expect(h.sent).toEqual([]);
        expect(h.shell.sender.pending(channelA)).toEqual([]);
        expect(noKeySentence).toEqual(expect.any(String));
        expect(h.shell.state.errors).toEqual([expect.objectContaining({ text: noKeySentence })]);
    });
});

// A live copy of a channel still loading waits for its page; so does the send it settles, or its
// row would go before the message that replaces it is on screen.
describe("the person's own live copy while the channel's first page loads", () => {
    test("leaves the row sending until the page is in, which then settles it", async () => {
        const h = await started();
        h.heldSends.value = [];
        const toB = h.shell.selectChannel(channelB);
        await settle();
        let isSent = false;
        void h.shell.send("on my way").then(() => isSent = true);
        await settle();
        const key = h.sent[0].args.p_client_key as string;

        topicOf(h, channelTopic(tenant, channelB)).listeners["broadcast"]?.({
            event: "message.created",
            payload: { id: 901, channel_id: channelB, parent_id: null, shown_in_channel: false, person_alias_guid: person, message_type: "text", body: "on my way", created_at: "2026-10-06T10:00:00Z", client_key: key }
        });
        await settle();
        expect(isSent).toBe(false);
        expect(h.shell.sender.pending(channelB).map(r => r.localId)).toEqual([key]);

        answerHistory(h, channelB, 20);
        await toB;
        await settle();
        expect(isSent).toBe(true);
        expect(h.shell.sender.pending(channelB)).toEqual([]);
        expect(h.shell.timelines.state(channelB).messages.map(m => [m.id, m.client_key ?? null])).toEqual([[20, null], [901, key]]);
    });
});

// The bootstrap carries the church's chat badges, which a profile card names a person's keys by.
describe("badges", () => {
    const serving = { badge_key: "b0000001-0000-4000-8000-000000000000", name: "Serving", icon_css: "fa fa-hands-helping", bg_color: "#E8F5E9", fg_color: "#1B5E20", sort_order: 1 };
    const baptized = { badge_key: "b0000002-0000-4000-8000-000000000000", name: "Baptized", icon_css: null, bg_color: null, fg_color: null, sort_order: 2 };

    test("the bootstrap's badges are held in the store, in the order it lists them", async () => {
        const h = build();
        h.bootstrap.value = { channels: [], reactions: [], badges: [serving, baptized] };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        expect(h.shell.channels.badges).toEqual([serving, baptized]);
    });

    test("a church with no badges holds none", async () => {
        const h = build();
        h.bootstrap.value = { channels: [], reactions: [], badges: [] };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        expect(h.shell.channels.badges).toEqual([]);
    });
});

// The bootstrap carries the church's favorites; a channel topic carries everyone's reactions.
describe("reactions", () => {
    const thumbsUp = { code: "thumbsup", label: "thumbs up", emoji: "👍", image_url: null };

    test("the bootstrap's reactions are the favorites the bar, the sheet and the picker draw", async () => {
        const h = build();
        h.bootstrap.value = { channels: [], reactions: [thumbsUp] };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        expect(h.shell.reactions.favorites).toEqual([thumbsUp]);
    });

    // The picker draws its favorites by their glyphs and its categories from the catalog, so the
    // catalog is on hand before the first open rather than fetched by it.
    test("the emoji catalog is fetched once, after the first conversation is on screen", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();
        expect(h.emojiCalls).toHaveLength(0);

        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        expect(h.emojiCalls).toHaveLength(1);
        expect(h.shell.reactions.state.catalog).toEqual([]);
    });

    test.each(["reaction.added", "reaction.removed"])("%s on a channel topic moves the chip of the message it names", async event => {
        const h = await started();
        const held = h.shell.timelines.state(channelA).messages.find(m => m.id === 10);
        if (held) {
            held.reactions = [{ code: "pray", count: 2, mine: false, emoji: "🙏", image_url: null, label: "folded hands" }];
        }

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
            event,
            payload: { message_id: 10, channel_id: channelA, code: "pray", person_alias_guid: "a0000001-0000-4000-8000-000000000000", emoji: "🙏", image_url: null, label: "folded hands", count: event === "reaction.added" ? 3 : 1 }
        });

        expect(h.shell.timelines.state(channelA).messages.find(m => m.id === 10)?.reactions?.[0]?.count).toBe(event === "reaction.added" ? 3 : 1);
    });

    // Reactions take the timeline's hold, as every other change to a message does.
    test("one arriving while the channel's first page is on its way is applied once the page lands", async () => {
        const h = build();
        const starting = h.shell.start();
        await settle();

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
            event: "reaction.added",
            payload: { message_id: 10, channel_id: channelA, code: "pray", person_alias_guid: "a0000002-0000-4000-8000-000000000000", emoji: "🙏", image_url: null, label: "folded hands", count: 1 }
        });
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        expect(h.shell.timelines.state(channelA).messages.find(m => m.id === 10)?.reactions?.map(r => [r.code, r.count])).toEqual([["pray", 1]]);
    });

    // The open thread has a page of its own, so its copies do not wait for the conversation's.
    test.each([
        ["root", 10],
        ["reply", 11]
    ])("one on the open thread's %s while the conversation's first page is on its way moves the thread's chip at once, and once", async (_what, messageId) => {
        const h = build();
        const starting = h.shell.start();
        await settle();

        const opening = h.shell.threads.openThread(channelA, 10);
        await settle();
        const root = { id: 10, person_alias_guid: "a0000001-0000-4000-8000-000000000000", message_type: "text", body: "m10", created_at: "2026-09-23T10:00:00Z" };
        const reply = { id: 11, parent_id: 10, shown_in_channel: false, person_alias_guid: "a0000001-0000-4000-8000-000000000000", message_type: "text", body: "m11", created_at: "2026-09-23T10:01:00Z" };
        h.saves[h.saves.length - 1].answer.resolve(fakeResponse(200, { root, messages: [reply], read_cursor: null, unread_count: 0, following: true, has_more: false }));
        await opening;
        const threadChips = (): unknown => {
            const thread = h.shell.threads.state.thread;
            const copy = messageId === 10 ? thread?.root : thread?.replies.find(r => r.id === messageId);
            return copy?.reactions?.map(r => [r.code, r.count]);
        };

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
            event: "reaction.added",
            payload: { message_id: messageId, channel_id: channelA, code: "pray", person_alias_guid: "a0000002-0000-4000-8000-000000000000", emoji: "🙏", image_url: null, label: "folded hands", count: 1 }
        });
        expect(threadChips()).toEqual([["pray", 1]]);

        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        expect(threadChips()).toEqual([["pray", 1]]);
    });
});

describe("a page's report after the shell stops", () => {
    test("settles no send", async () => {
        const h = await started();
        h.heldSends.value = [];
        const opening = h.shell.threads.openThread(channelA, 10);
        await settle();
        let isSent = false;
        void (h.shell as unknown as { sendReply: (rootId: number, body: string, isShownInChannel: boolean) => Promise<void> })
            .sendReply(10, "just here", false).then(() => isSent = true);
        await settle();
        const key = h.sent[0].args.p_client_key as string;
        await h.shell.threads.closeThread();

        const root = { id: 10, person_alias_guid: "a0000001-0000-4000-8000-000000000000", message_type: "text", body: "m10", created_at: "2026-09-23T10:00:00Z" };
        const reply = { id: 901, parent_id: 10, shown_in_channel: false, person_alias_guid: person, message_type: "text", body: "just here", created_at: "2026-10-06T10:00:00Z", client_key: key };
        h.saves.find(s => s.channelId === undefined && s.messageId === undefined)?.answer.resolve(fakeResponse(200, { root, messages: [reply], read_cursor: null, unread_count: 0, following: true, has_more: false }));
        await opening;
        void h.shell.stop();
        await new Promise(resolve => setTimeout(resolve, 0));
        await settle();

        expect(isSent).toBe(false);
        expect(h.shell.sender.pending(channelA).map(r => r.status)).toEqual(["sending"]);
    });

    test("a send's answer still on its way writes nothing, and no send goes out after", async () => {
        const h = await started();
        h.heldSends.value = [];
        const sending = h.shell.send("on my way");
        await settle();
        expect(h.sent).toHaveLength(1);

        await h.shell.stop();
        h.heldSends.value[0].resolve();
        await sending;
        await settle();
        void h.shell.send("too late");
        await settle();

        expect(h.sent).toHaveLength(1);
        expect(h.shell.timelines.state(channelA).messages.map(m => m.id)).toEqual([10]);
        expect(h.shell.sender.pending(channelA).map(r => r.status)).toEqual(["sending"]);
    });

    test("an open answered after the shell stops remembers nothing and puts nothing on screen", async () => {
        const h = await started();
        const toB = h.shell.selectChannel(channelB);
        await settle();

        await h.shell.stop();
        answerHistory(h, channelB, 20);
        await toB;
        await settle();

        expect(h.stored[rememberedChannelKey(tenant, person)]).toBe(channelA);
    });
});

// The editor and the delete confirm belong to the conversation they were opened in: a switch to
// another, or to a new direct message's conversation as its first message opens it, closes both,
// and an edit's answer still out when the person left has nothing left to touch.
describe("a conversation switch with a message's editor or delete confirm open", () => {
    const created = "c0000009-0000-4000-8000-000000000000";

    test.each([
        ["opening another channel", async (h: ReturnType<typeof build>) => void h.shell.selectChannel(channelB)],
        ["a new direct message's first message opening its conversation", async (h: ReturnType<typeof build>) => {
            h.shell.directMessages.begin([{ person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Bo", last_name: "Picked", avatar_url: null }]);
            await settle();
            void h.shell.directMessages.sendFirst("hello");
            await settle();
            answerHistory(h, created, 0);
        }]
    ])("%s closes the editor, drops the edit's late answer and closes the delete confirm", async (_what, leave) => {
        const h = await started({
            startDirectMessage: async () => ({ code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null })
        });
        const message = h.shell.timelines.state(channelA).messages[0];

        h.shell.messageActions.startEdit(channelA, message.id);
        const saving = h.shell.messageActions.saveEdit("changed");
        await settle();
        const edit = h.saves.find(s => s.channelId === undefined && s.messageId === message.id);
        expect(edit).toBeDefined();
        h.shell.messageActions.askDelete(channelA, message);

        await leave(h);
        await settle();

        expect(h.shell.messageActions.state.editing).toBeNull();
        expect(h.shell.messageActions.state.confirmingDelete).toBeNull();

        edit?.answer.resolve(fakeResponse(403, { code: "42501", message: "authz.not_author" }));
        expect(await saving).toBe(false);
        expect(h.shell.messageActions.state.editing).toBeNull();
    });
});

describe("mentions", () => {
    // The shell holds the mentions as shell.mentions, built with its own call path, the church and
    // person, the page's storage, and the frame's views for landing on a message in its
    // conversation and opening a thread, which the shell cannot see and the frame hands in.

    /** One entry of the bootstrap's me.unread_mentions, exactly its keys. */
    function unread(channelId: string, messageId: number): UnreadMention {
        return { channel_id: channelId, parent_id: null, message_id: messageId, created_at: "2026-10-18T09:00:00Z", in_channel: true };
    }

    /** One row of chat_list_mentions, its message as a history page carries it. */
    function mentionRow(channelId: string, id: number, parentId: number | null = null): MentionRow {
        return {
            channel_id: channelId,
            parent_id: parentId,
            message: { id, parent_id: parentId, person_alias_guid: "a0000001-0000-4000-8000-000000000000", message_type: "text", body: `<@${person}> m${id}`, created_at: "2026-10-18T09:00:00Z" } as unknown as TimelineMessage
        };
    }

    /** Starts the shell with channel A open, after a bootstrap answering what the test gives it. */
    async function startedWith(bootstrap: unknown, options: Parameters<typeof build>[0] = {}): Promise<ReturnType<typeof build>> {
        const h = build(options);
        h.bootstrap.value = bootstrap;
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        return h;
    }

    test("the bootstrap's unread mentions light the header's dot", async () => {
        const h = await startedWith({ channels: [], me: { unread_mentions: [unread(channelB, 50)] } });

        expect(h.shell.mentions.state.hasDot).toBe(true);
    });

    test("channel.mention on the person's topic reaches the mentions as well as the sidebar", async () => {
        const h = await started();
        expect(h.shell.mentions.state.hasDot).toBe(false);

        personal(h, "channel.mention", { channel_id: channelB, message_id: 60, parent_id: null, in_channel: true, all: false });

        expect(h.shell.mentions.state.hasDot).toBe(true);
    });

    test("channel.mention for a message the sidebar row has already read lights nothing", async () => {
        const h = await startedWith({ channels: [{ channel_id: channelB, name: "Youth", read_cursor: 70, mention_count: 0, all_mention_count: 0 }], me: { unread_mentions: [] } });

        personal(h, "channel.mention", { channel_id: channelB, message_id: 60, parent_id: null, in_channel: true, all: false });

        expect(h.shell.mentions.state.hasDot).toBe(false);
        expect(h.shell.channels.rows.find(row => row.channel_id === channelB)?.mention_count).toBe(0);
    });

    test("a read saved past an unread mention in the conversation takes it off the dot", async () => {
        const h = await startedWith({ channels: [], me: { unread_mentions: [unread(channelA, 10)] } });
        expect(h.shell.mentions.state.hasDot).toBe(true);

        h.shell.markRead(10);
        await settle();
        const save = h.saves.filter(s => s.channelId === channelA && s.messageId === 10).pop();
        save?.answer.resolve(fakeResponse(200, { read_cursor: 10, last_message_id: 10 }));
        await settle();

        expect(save).toBeDefined();
        expect(h.shell.mentions.state.hasDot).toBe(false);
    });

    test("opening the inbox keeps the visit in the page's storage, under the church and the person", async () => {
        const h = await started();

        void h.shell.mentions.openInbox();
        await settle();

        expect(Number(h.stored[`rock-chat:mentions-visit:${tenant}:${person}`])).toBeGreaterThan(0);
    });

    test("a jump from the inbox lands on the message in its conversation through the frame", async () => {
        const landInConversation = jest.fn(async () => "held" as const);
        const h = await started({ mentionViews: { landInConversation, openThread: jest.fn(async () => undefined) } });

        await h.shell.mentions.jump(mentionRow(channelB, 20));

        expect(landInConversation).toHaveBeenCalledWith(channelB, 20);
    });

    test("a jump to a reply opens its thread at the reply through the frame", async () => {
        const openThread = jest.fn(async () => undefined);
        const h = await started({ mentionViews: { landInConversation: jest.fn(async () => "held" as const), openThread } });

        await h.shell.mentions.jump(mentionRow(channelB, 21, 15));

        expect(openThread).toHaveBeenCalledWith(channelB, 15, 21);
    });

    test("nothing reaches the mentions once the shell stops", async () => {
        const h = await started();

        await h.shell.stop();
        h.shell.mentions.search({ channel_id: channelA, can_mention: true, can_mention_all: true, is_member: true }, "a");

        expect(h.shell.mentions.state.picker.query).toBeNull();
    });
});

// The live sidebar. A dropped and rejoined personal topic may have lost signals, so the sidebar is
// read again, after a random wait of up to five seconds shared with any reload asked meanwhile, so
// a Realtime restart that rejoins every client at once does not read every sidebar in the same
// second. A reload in flight never lays its older snapshot over what arrived while it was out:
// every personal event and save that lands meanwhile is applied at once and replayed over the
// answer, and an answer older than the newest asked for is dropped.
describe("the live sidebar", () => {
    const dmD = "d000000d-0000-4000-8000-000000000000";
    const channelE = "c000000e-0000-4000-8000-000000000000";

    /** A sidebar row in the exact shape chat_get_bootstrap answers, read up to message 10. */
    function sidebarRow(channelId: string, extra: Partial<SidebarRow> = {}): SidebarRow {
        return {
            channel_id: channelId,
            name: "Room",
            icon_url: null,
            channel_type: "shared",
            is_public: false,
            always_shown: false,
            is_member: true,
            is_favorite: false,
            notify_mode: "all",
            is_leader: false,
            can_mention_all: false,
            last_message_id: 10,
            last_message_at: "2026-10-19T09:00:00Z",
            last_message_type: "text",
            last_sender_nick_name: "Ada",
            last_sender_last_name: "Member",
            last_sender_avatar_url: null,
            last_sender_listed: true,
            last_message_preview: "old",
            last_message_is_own: false,
            last_message_posted_by_rock: false,
            read_cursor: 10,
            is_unread: false,
            mention_count: 0,
            all_mention_count: 0,
            can_mention: true,
            dm_people: null,
            dm_other_count: null,
            room_kind: "channel",
            title: extra.name ?? "Room",
            preview_line: "",
            ...extra
        };
    }

    /** The sidebar as the page loaded it, and as a reload taken before any change answers it. */
    function snapshot(): { channels: SidebarRow[], reactions: [], me: Record<"unread_mentions", UnreadMention[]> } {
        return {
            channels: [
                sidebarRow(channelA, { read_cursor: 9 }),
                sidebarRow(channelB),
                sidebarRow(dmD, { name: null, channel_type: "dm", dm_people: [{ person_alias_guid: "ben-okafor", nick_name: "Ben", last_name: "Okafor", avatar_url: null }], dm_other_count: 1, room_kind: "person", title: "Ben Okafor" }),
                sidebarRow(channelE, { last_message_id: 12, read_cursor: 10, is_unread: true, mention_count: 1 })
            ],
            reactions: [],
            me: { unread_mentions: [{ channel_id: channelE, parent_id: null, message_id: 12, created_at: "2026-10-19T09:00:00Z", in_channel: true }] }
        };
    }

    /** Starts the shell over the snapshot with channel A open and the personal topic joined. */
    async function startedLive(options: Parameters<typeof build>[0] = {}): Promise<ReturnType<typeof build>> {
        const h = build(options);
        h.bootstrap.value = snapshot();
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        topicOf(h, personalTopic(tenant, person)).status?.("SUBSCRIBED");
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        return h;
    }

    function rowOf(h: ReturnType<typeof build>, channelId: string): SidebarRow | undefined {
        return h.shell.channels.rows.find(r => r.channel_id === channelId);
    }

    test.each([
        ["channel.unread", { channel_id: channelB, message_id: 11 }, 300],
        ["channel.unread", { channel_id: channelB, message_id: 11 }, -300],
        ["room.rang", { channel_id: channelB, newest_message_id: 11, writers: [{ alias: "Ada", message_id: 11 }] }, 300]
    ] as const)("%s uses the server clock for %p with a %i second offset", async (event, signal, seconds) => {
        const server = Date.parse("2026-10-19T10:00:00Z");
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"], now: server - seconds * 1000 });
        const h = build();
        h.tokenPerson.value = person;
        h.serverAheadSeconds.value = seconds;
        h.bootstrap.value = { channels: [sidebarRow(channelA, { last_message_at: "2026-10-19T09:59:00Z" }), sidebarRow(channelB)] };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        expect(h.shell.presence.status.now()).toBe(server);

        personal(h, event, signal);
        expect(h.shell.channels.listed[0]).toMatchObject({ channel_id: channelB, last_message_at: new Date(server).toISOString() });
        h.shell.channels.applyChannelLast(channelA, { id: 12, at: "2026-10-19T10:01:00Z", isOwn: false });
        expect(h.shell.channels.listed[0].channel_id).toBe(channelA);
    });

    test("opening an already unread channel learns the last visible post after the first signal", async () => {
        const h = await startedLive();
        h.shell.channels.setSidebar([sidebarRow(channelA, { last_message_at: "2026-10-19T10:02:00Z" }),
            sidebarRow(channelB, { last_message_id: 11, last_message_at: "2026-10-19T10:01:00Z", is_unread: true })]);
        const opening = h.shell.selectChannel(channelB);
        await settle();
        const newest = { ...page(30).messages[0], created_at: "2026-10-19T10:05:00Z" };
        h.history[channelB].shift()!.resolve(fakeResponse(200, { ...page(30), messages: [
            newest, { ...newest, id: 31, message_type: "system" }, { ...newest, id: 32, blocked: true },
            { ...newest, id: 33, visibility: "hidden" }, { ...newest, id: 34, deleted_at: "2026-10-19T10:06:00Z" }
        ] }));
        await opening;
        await settle();
        expect(h.shell.channels.listed[0]).toMatchObject({ channel_id: channelB, last_message_id: 30, last_message_at: newest.created_at });
    });

    test("the open channel catches up to an unseen post and corrects a signal's estimate", async () => {
        const h = await startedLive();
        h.shell.channels.setSidebar([sidebarRow(channelB, { last_message_at: "2026-10-19T10:02:00Z" }), sidebarRow(channelA)]);
        const newest = { ...page(12).messages[0], created_at: "2026-10-19T10:05:00Z" };
        h.history[channelA].shift()!.resolve(fakeResponse(200, { ...page(12), messages: [newest] }));
        await settle();
        expect(h.shell.channels.listed[0]).toMatchObject({ channel_id: channelA, last_message_id: 12, last_message_at: newest.created_at });

        personal(h, "channel.unread", { channel_id: channelA, message_id: 13 });
        const reload = h.shell.timelines.loadNewest(channelA);
        await settle();
        h.history[channelA].shift()!.resolve(fakeResponse(200, { ...page(13), messages: [{ ...newest, id: 13, created_at: "2026-10-19T10:07:00Z" }] }));
        await reload;
        expect(rowOf(h, channelA)?.last_message_at).toBe("2026-10-19T10:07:00Z");
    });

    /** Asks the shell for a reload, as a membership change in a room not on screen does. */
    function askReload(h: ReturnType<typeof build>): void {
        personal(h, "membership.changed", { channel_id: channelC, id: "5e0000c0-0000-4000-8000-000000000000" });
    }

    function personalStatus(h: ReturnType<typeof build>, status: string): void {
        topicOf(h, personalTopic(tenant, person)).status?.(status);
    }

    // A read is saved when the person leaves, so her other tabs in this browser are told of it as
    // she reads, and take it as a read saved on another device.
    describe("her other tabs", () => {
        /** A post between tabs, made once the turn's reads are in, arrives on a later task, as the browser's does. */
        async function delivered(): Promise<void> {
            await settle();
            await new Promise(resolve => setTimeout(resolve, 0));
            await settle();
        }

        test("a room read in one tab clears its bold, dot and mentions in her other tab at once, with no save", async () => {
            const browser = createChannelFake();
            const one = await startedLive({ channel: browser.open });
            const two = await startedLive({ channel: browser.open });
            expect(rowOf(two, channelE)).toEqual(expect.objectContaining({ is_unread: true, mention_count: 1 }));

            const toE = one.shell.selectChannel(channelE);
            await settle();
            answerHistory(one, channelE, 12);
            await toE;
            await settle();
            one.shell.seen(12);
            await delivered();

            expect(rowOf(two, channelE)).toEqual(expect.objectContaining({ read_cursor: 12, is_unread: false, mention_count: 0 }));
            expect(two.shell.mentions.state.hasDot).toBe(false);
            expect(one.saves.filter(save => save.channelId === channelE)).toHaveLength(0);
        });

        test("a message arriving in the room open in one tab, and seen there, is read in her other tab", async () => {
            const browser = createChannelFake();
            const one = await startedLive({ channel: browser.open });
            const two = await startedLive({ channel: browser.open });
            const toB = two.shell.selectChannel(channelB);
            await settle();
            answerHistory(two, channelB, 10);
            await toB;
            personal(two, "channel.unread", { channel_id: channelA, message_id: 11, id: "5e000031-0000-4000-8000-000000000000" });
            await settle();
            expect(rowOf(two, channelA)?.is_unread).toBe(true);

            one.shell.seen(11);
            await delivered();

            expect(rowOf(two, channelA)?.is_unread).toBe(false);
        });

        test("a tab stopped at sign-out hears no read", async () => {
            const browser = createChannelFake();
            const one = await startedLive({ channel: browser.open });
            const two = await startedLive({ channel: browser.open });

            await two.shell.stop();
            const toE = one.shell.selectChannel(channelE);
            await settle();
            answerHistory(one, channelE, 12);
            await toE;
            await settle();
            one.shell.seen(12);
            await delivered();

            expect(rowOf(two, channelE)?.is_unread).toBe(true);
            expect(browser.posts.filter(post => post.name.startsWith("rock-chat:reads:"))).toHaveLength(1);
        });
    });

    // The socket can stay open on a dead network until a heartbeat goes unanswered, so the
    // browser's own word is the first the person can be told.
    // The browser's offline event turns the whole chat's state on at once, with no check and no
    // probe; its online event probes the church's Rock and tries at once, and the try's answered
    // read is what clears it.
    test("the browser going offline shows the connection lost at once, and coming back clears it within a second", async () => {
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        try {
            const h = await startedLive();
            const before = h.counts.bootstraps;

            h.fireOffline();
            expect(h.shell.state.connection).toEqual({ cause: "offline", isFirstLoad: false, isTrying: false });
            expect(h.counts.bootstraps).toBe(before);
            expect(h.probes).toEqual([]);

            h.isRockReached.value = true;
            h.fireOnline();
            await jest.advanceTimersByTimeAsync(1000);
            await settle();
            expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
            expect(h.probes).toEqual([expect.objectContaining({ method: "HEAD" })]);
            expect(h.counts.bootstraps).toBe(before + 1);
            await h.shell.stop();
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("a channel whose unread newest message was deleted is read once its save answers with the message before", async () => {
        const h = await startedLive();
        personal(h, "channel.unread", { channel_id: channelB, message_id: 12, id: "5e000021-0000-4000-8000-000000000000" });
        await settle();
        expect(rowOf(h, channelB)).toEqual(expect.objectContaining({ last_message_id: 12, is_unread: true }));

        // 12 is deleted, which a channel's row hears nothing of; the person reads to 11 and leaves
        const toB = h.shell.selectChannel(channelB);
        await settle();
        answerHistory(h, channelB, 11);
        await toB;
        await settle();
        h.shell.seen(11);
        const before = h.saves.length;
        void h.shell.selectChannel(channelA);
        await settle();
        expect(h.saves.slice(before).map(s => `${s.channelId}:${s.messageId}`)).toEqual([`${channelB}:11`]);
        h.saves[before].answer.resolve(fakeResponse(200, { read_cursor: 11, last_message_id: 11 }));
        await settle();

        expect(rowOf(h, channelB)).toEqual(expect.objectContaining({ last_message_id: 11, read_cursor: 11, is_unread: false }));
    });

    // A channel's row is told of no deletion, so the page the room is opened on is what says the post
    // that left it bold is gone. Nothing is read or saved for it beyond what an open asks anyway.
    describe("a channel left bold by a post deleted since", () => {
        const ben = "a0000003-0000-4000-8000-000000000000";
        const post = (id: number, more: Record<string, unknown> = {}): Record<string, unknown> =>
            ({ ...page(id).messages[0], person_alias_guid: ben, ...more });

        /** Channel B read to 31, then told of 32, which names the reader; answers what opening it on these messages does. */
        async function opened(messages: Record<string, unknown>[], readTo = 31): Promise<{ h: ReturnType<typeof build>, leave: () => Promise<void> }> {
            const h = await startedLive();
            personal(h, "channel.read", { channel_id: channelB, read_cursor: readTo, last_message_id: 31 });
            personal(h, "channel.unread", { channel_id: channelB, message_id: 32, id: "5e000021-0000-4000-8000-000000000000" });
            personal(h, "channel.mention", { channel_id: channelB, message_id: 32, in_channel: true });
            await settle();
            expect(rowOf(h, channelB)).toMatchObject({ last_message_id: 32, is_unread: true, mention_count: 1 });

            const opening = h.shell.selectChannel(channelB);
            await settle();
            h.history[channelB].shift()?.resolve(fakeResponse(200, { messages, read_cursor: readTo, unread_count: 0, has_more: false, rev: 9 }));
            await opening;
            await settle();
            return {
                h,
                leave: async () => {
                    void h.shell.selectChannel(channelA);
                    await settle();
                }
            };
        }

        const deleted = { deleted_at: "2026-10-19T10:00:00Z", body: null };

        test.each([
            ["deleted by its author", deleted],
            ["hidden by a moderator", { visibility: "hidden", visibility_notice: "Hidden.", body: null }]
        ])("goes plain, its mention with it, once it is opened and the post was %s", async (_how, gone) => {
            const { h, leave } = await opened([post(31), post(32, gone)]);
            const saves = h.saves.length;
            await leave();

            expect(rowOf(h, channelB)).toMatchObject({ last_message_id: 31, is_unread: false, mention_count: 0, all_mention_count: 0 });
            expect(h.saves.length).toBe(saves);
            await h.shell.stop();
        });

        test("stays bold for the post before it that was not read, and counts only what still names the reader", async () => {
            const { h, leave } = await opened([post(30), post(31), post(32, deleted)], 30);
            await leave();

            expect(rowOf(h, channelB)).toMatchObject({ last_message_id: 31, is_unread: true, mention_count: 0 });
            await h.shell.stop();
        });

        test("stays bold for a post Rock made in the reader's name, which the page says is theirs", async () => {
            const { h, leave } = await opened([post(30), post(31, { person_alias_guid: person, is_own: true }), post(32, deleted)], 30);
            expect(rowOf(h, channelB)).toMatchObject({ last_message_id: 31, is_unread: true, mention_count: 0 });
            await leave();
            expect(rowOf(h, channelB)).toMatchObject({ last_message_id: 31, is_unread: true, mention_count: 0 });
            await h.shell.stop();
        });

        test("goes plain for a message the reader sent from here", async () => {
            const h = await startedLive();
            const tell = (event: string, payload: Record<string, unknown>): void => topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event, payload });
            await h.shell.send("On my way.");
            await settle();
            const own = h.shell.timelines.state(channelA).messages.at(-1)!;
            tell("message.created", { ...post(own.id + 1), channel_id: channelA, rev: 8 });
            await settle();
            tell("message.deleted", { id: own.id + 1, channel_id: channelA, rev: 9, deleted_at: "2026-10-19T10:00:00Z" });
            await settle();
            expect(rowOf(h, channelA)).toMatchObject({ last_message_id: own.id, is_unread: false });
            await h.shell.stop();
        });

        test("counts no mention of the deleted post that comes after the page did", async () => {
            const { h, leave } = await opened([post(31), post(32, deleted)]);
            personal(h, "channel.mention", { channel_id: channelB, message_id: 32, in_channel: true });
            personal(h, "channel.mention", { channel_id: channelB, message_id: 32, in_channel: true, all: true });
            await leave();
            expect(rowOf(h, channelB)).toMatchObject({ last_message_id: 31, is_unread: false, mention_count: 0, all_mention_count: 0 });
            await h.shell.stop();
        });

        test("stays bold for a post that stands", async () => {
            const { h, leave } = await opened([post(31), post(32)]);
            await leave();

            expect(rowOf(h, channelB)).toMatchObject({ last_message_id: 32, is_unread: true, mention_count: 1 });
            await h.shell.stop();
        });

        test("stays bold when the page was read before the post it was told of", async () => {
            const { h, leave } = await opened([post(31)]);
            await leave();

            expect(rowOf(h, channelB)).toMatchObject({ last_message_id: 32, is_unread: true, mention_count: 1 });
            await h.shell.stop();
        });
    });

    describe("withdrawn words", () => {
        const denied = () => fakeResponse(403, { code: "42501", message: "authz.not_readable" });

        function loseRoom(h: ReturnType<typeof build>, room: string): void {
            const refreshed = snapshot();
            refreshed.channels = refreshed.channels.filter(row => row.channel_id !== room);
            h.bootstrap.value = refreshed;
            h.heldFacts[room] = deferred<Response>();
            h.heldFacts[room].resolve(denied());
        }

        test("a private room refused on recovery closes and its cached words go", async () => {
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            try {
                const h = await startedLive();
                expect(h.shell.timelines.state(channelA).messages[0].body).toBe("m10");
                h.fireOffline();
                loseRoom(h, channelA);
                h.isRockReached.value = true;
                h.fireOnline();
                topicOf(h, channelTopic(tenant, channelA)).status?.("CHANNEL_ERROR",
                    new Error("Unauthorized: You do not have permissions to read from this Channel topic: x"));
                await jest.advanceTimersByTimeAsync(1000);
                for (const read of h.history[channelA]) {
                    read.resolve(denied());
                }
                await settle();

                expect(rowOf(h, channelA)).toBeUndefined();
                expect(h.shell.state.activeChannelId).toBeNull();
                expect(h.shell.timelines.state(channelA).messages).toEqual([]);
                expect(h.shell.state.errors.map(error => error.code)).toEqual(["rt.read_revoked"]);
                await h.shell.stop();
            }
            finally {
                jest.useRealTimers();
            }
        });

        // A message on its way when its room is lost has no place left to stand. What became of it is
        // said, and the words are given back to whoever wrote them, until copied or let go.
        describe("the person's own, given back", () => {
            const mark = (): { owner: string, kept: boolean } => ({ owner: person, kept: true });
            const refused = { status: 403, body: { code: "42501", message: "authz.not_member", hint: "You're not in this channel." } };
            const tellLost = (h: ReturnType<typeof build>): void => {
                loseRoom(h, channelA);
                topicOf(h, personalTopic(tenant, person)).listeners.broadcast({ event: "membership.changed", payload: { channel_id: channelA } });
            };
            let writeText: jest.Mock;

            beforeEach(() => {
                writeText = jest.fn(async () => undefined);
                Object.defineProperty(navigator, "clipboard", { value: { writeText }, configurable: true });
            });

            /** Sends each message, loses the room with all still on their way, and answers each as it goes. */
            async function lostWith(bodies: string[], answer: "refused" | "cut" | "stored", options: Parameters<typeof build>[0] = {}): Promise<ReturnType<typeof build>> {
                const h = await startedLive(options);
                h.heldSends.value = [];
                h.sendRefusals.value = answer === "refused" ? bodies.map(() => refused) : [];
                const sends = bodies.map(body => h.shell.send(body));
                await settle();
                tellLost(h);
                await settle();
                expect(h.shell.state.activeChannelId).toBeNull();
                expect(h.shell.wordsBack.sentence).toBeNull();
                for (let index = 0; index < bodies.length; index++) {
                    const send = h.heldSends.value[index];
                    answer === "cut" ? send.reject(new TypeError("Failed to fetch")) : send.resolve();
                    await settle();
                }
                await Promise.all(sends);
                await settle();
                h.heldSends.value = null;
                return h;
            }

            test("refused, it was not sent, and copying gives all of it and lets the notice go", async () => {
                const body = `Bring the blue folder and the spare keys. ${"More of it. ".repeat(200)}The end.`;
                const h = await lostWith([body], "refused");

                expect(h.shell.wordsBack.sentence).toBe("Your message “Bring the blue folder and the…” wasn't sent.");
                await h.shell.wordsBack.copy();
                expect(writeText).toHaveBeenCalledWith(body);
                expect(h.toasts.map(toast => toast.code)).toContain("copied");
                expect(h.shell.wordsBack.sentence).toBeNull();
                expect(h.shell.sender.pending(channelA)).toEqual([]);
            });

            test("a note not yet forwarded is given back when the original's room is lost, and the original is not", async () => {
                const h = await startedLive();
                h.shell.forwards.ask(channelA, h.shell.timelines.state(channelA).messages[0]);
                h.shell.forwards.state.note = "For the prayer team";
                tellLost(h);
                await settle();

                expect(h.shell.forwards.state.message).toBeNull();
                expect(h.shell.wordsBack.sentence).toBe("Your message “For the prayer team” wasn't sent.");
                await h.shell.wordsBack.copy();
                expect(writeText).toHaveBeenCalledWith("For the prayer team");
                expect(h.shell.wordsBack.sentence).toBeNull();
            });

            test("a clipboard that refuses keeps them", async () => {
                const h = await lostWith(["Bring the key"], "refused");
                writeText.mockRejectedValue(new Error("denied"));
                await h.shell.wordsBack.copy();

                expect(h.shell.wordsBack.sentence).toBe("Your message “Bring the key” wasn't sent.");
                h.shell.wordsBack.drop();
                expect(h.shell.wordsBack.sentence).toBeNull();
                expect(h.shell.sender.pending(channelA)).toEqual([]);
            });

            test("with no answer, chat says it could not confirm it", async () => {
                const h = await lostWith(["Bring the key"], "cut");

                expect(h.shell.wordsBack.sentence).toBe("Couldn't confirm that your message “Bring the key” was sent.");
            });

            test("stored with its answer late, it was sent, and nothing is given back", async () => {
                const h = await lostWith(["Bring the key"], "stored");

                expect(h.toasts.map(toast => toast.text)).toContain("Your message “Bring the key” was sent.");
                expect(h.shell.wordsBack.sentence).toBeNull();
            });

            test("two on their way are one notice, copied in the order they were written", async () => {
                const h = await lostWith(["Bring the key", "And the lamp"], "refused");

                expect(h.shell.wordsBack.sentence).toBe("2 messages weren't sent.");
                await h.shell.wordsBack.copy();
                expect(writeText).toHaveBeenCalledWith("Bring the key\n\nAnd the lamp");
            });

            test("one refused before the room is lost is given back too, without what it quoted", async () => {
                const h = await startedLive();
                h.shell.messageActions.startQuote(channelA, { ...h.shell.timelines.state(channelA).messages[0], body: "Their secret words" });
                h.sendRefusals.value = [refused];
                await h.shell.send("Bring the key");
                expect(h.shell.wordsBack.sentence).toBeNull();
                tellLost(h);
                await settle();

                expect(h.shell.wordsBack.sentence).toBe("Your message “Bring the key” wasn't sent.");
                await h.shell.wordsBack.copy();
                expect(writeText).toHaveBeenCalledWith("Bring the key");
            });

            test("a changed edit is given back, also after its editor was left", async () => {
                const h = await startedLive();
                h.shell.messageActions.startEdit(channelA, 10);
                h.shell.messageActions.keepEditText(10, "Bring the key and the lamp");
                tellLost(h);
                await settle();

                expect(h.shell.wordsBack.sentence).toBe("Your edit “Bring the key and the lamp” wasn't saved.");
                h.shell.wordsBack.drop();
                expect(h.shell.messageActions.hasEdit).toBe(false);
            });

            /** Saves an edit and loses the room; the answer comes when the test gives it. */
            async function lostEditing(options: Parameters<typeof build>[0] = {}): Promise<{ h: ReturnType<typeof build>, answer: (reply: Response | Error) => Promise<void> }> {
                const h = await startedLive(options);
                h.shell.messageActions.startEdit(channelA, 10);
                h.shell.messageActions.keepEditText(10, "New plan ");
                const before = h.saves.length;
                const saving = h.shell.messageActions.saveEdit("New plan");
                await settle();
                const { answer } = h.saves[before];
                tellLost(h);
                await settle();
                return {
                    h,
                    answer: async reply => {
                        if (reply instanceof Error) {
                            answer.reject(reply);
                        }
                        else {
                            answer.resolve(reply);
                        }
                        await saving;
                        await settle();
                    }
                };
            }

            test("an edit still being saved is told of only once its answer is known: saved", async () => {
                const { h, answer } = await lostEditing();
                expect(h.shell.wordsBack.sentence).toBeNull();
                await answer(fakeResponse(200, { id: 10, edited_at: "2026-10-06T10:00:00Z" }));

                expect(h.toasts.map(toast => toast.text)).toContain("Your edit “New plan” was saved.");
                expect(h.shell.wordsBack.sentence).toBeNull();
                expect(h.shell.messageActions.hasEdit).toBe(false);
            });

            test.each([
                ["refused", fakeResponse(refused.status, refused.body), "Your edit “New plan” wasn't saved."],
                ["not known", new TypeError("Failed to fetch"), "Couldn't confirm that your edit “New plan” was saved."]
            ])("an edit still being saved is told of only once its answer is known: %s, in one notice", async (_kind, reply, sentence) => {
                const { h, answer } = await lostEditing();
                expect(h.shell.wordsBack.sentence).toBeNull();
                await answer(reply);

                expect(h.shell.wordsBack.sentence).toBe(sentence);
                expect(h.toasts.map(toast => toast.code)).not.toContain("edit-not-saved");
                await h.shell.wordsBack.copy();
                expect(writeText).toHaveBeenCalledWith("New plan ");
                expect(h.shell.wordsBack.sentence).toBeNull();
            });

            test("an edit whose failure was told before the room is lost has its one notice change", async () => {
                const h = await startedLive();
                h.shell.messageActions.startEdit(channelA, 10);
                h.shell.messageActions.keepEditText(10, "New plan");
                const before = h.saves.length;
                const saving = h.shell.messageActions.saveEdit("New plan");
                h.shell.messageActions.startEdit(channelA, 9);
                await settle();
                h.saves[before].answer.reject(new TypeError("Failed to fetch"));
                await saving;
                const told = h.notices.find(notice => notice.code === "edit-not-saved") as { isOver?: () => boolean };
                expect(told.isOver?.()).toBe(false);
                tellLost(h);
                await settle();

                expect(h.shell.wordsBack.sentence).toBe("Couldn't confirm that your edit “New plan” was saved.");
                expect(told.isOver?.()).toBe(true);
            });

            test("an edit saved after another person signed in is not told of", async () => {
                let owner = person;
                const { h, answer } = await lostEditing({ signInMark: () => ({ owner, kept: true }) });
                owner = "a0000002-0000-4000-8000-000000000000";
                await answer(fakeResponse(200, { id: 10, edited_at: "2026-10-06T10:00:00Z" }));

                expect(h.toasts.map(toast => toast.text).join()).not.toContain("New plan");
            });

            test("two stored late at the same moment, in two rooms lost, are both told", async () => {
                const h = await startedLive();
                h.heldSends.value = [];
                const sends = [h.shell.sender.send(channelA, "Apple"), h.shell.sender.send(channelB, "Banana")];
                await settle();
                expect(h.heldSends.value).toHaveLength(2);
                for (const room of [channelA, channelB]) {
                    h.heldFacts[room] = deferred<Response>();
                    h.heldFacts[room].resolve(denied());
                }
                h.bootstrap.value = { ...snapshot(), channels: snapshot().channels.filter(row => row.channel_id !== channelA && row.channel_id !== channelB) };
                topicOf(h, personalTopic(tenant, person)).listeners.broadcast({ event: "membership.changed", payload: { channel_id: channelA } });
                await settle();
                expect(h.shell.state.lostRooms).toEqual(expect.arrayContaining([channelA, channelB]));

                h.heldSends.value.forEach(send => send.resolve());
                await Promise.all(sends);
                await settle();
                const told = h.toasts.filter(toast => /was sent/.test(toast.text));

                expect(told.map(toast => toast.text)).toEqual(["Your message “Apple” was sent.", "Your message “Banana” was sent."]);
                // a notice takes the place of the one under its own code
                expect(new Set(told.map(toast => toast.code)).size).toBe(2);
            });

            test("with no room lost, a send reads nothing of who is signed in for it", async () => {
                const signInMark = jest.fn(mark);
                const h = await startedLive({ signInMark });
                expect(h.shell.wordsBack.sentence).toBeNull();
                await h.shell.send("Bring the key");
                await settle();
                signInMark.mockClear();

                expect(h.shell.wordsBack.sentence).toBeNull();
                expect(signInMark).not.toHaveBeenCalled();
            });

            test.each([["signed out", null], ["another person's", "a0000002-0000-4000-8000-000000000000"]])("on a page left %s, an edit's words are let go instead of copied", async (_kind, next) => {
                let owner: string | null = person;
                const h = await startedLive({ signInMark: () => owner ? { owner, kept: true } : null });
                h.shell.messageActions.startEdit(channelA, 10);
                h.shell.messageActions.keepEditText(10, "My private revision");
                expect(h.shell.messageActions.endIfLoginOver()).toBe(false);
                expect(h.shell.messageActions.keptEditText(10)).toBe("My private revision");
                owner = next;

                expect(h.shell.messageActions.endIfLoginOver()).toBe(true);
                expect(h.shell.messageActions.keptEditText(10)).toBeNull();
                expect(h.shell.messageActions.hasEdit).toBe(false);
            });

            test("let back in, the notice goes and the message stands in its room", async () => {
                const h = await lostWith(["Bring the key"], "refused");
                h.bootstrap.value = snapshot();
                delete h.heldFacts[channelA];
                topicOf(h, personalTopic(tenant, person)).listeners.broadcast({ event: "membership.changed", payload: { channel_id: channelA } });
                await settle();

                expect(h.shell.wordsBack.sentence).toBeNull();
                expect(h.shell.sender.pending(channelA)).toMatchObject([{ body: "Bring the key", status: "failed" }]);
            });

            // The person asked to go, so only their words are told of; a Leave that failed is told as the loss it was.
            test.each([
                ["ok", { code: "ok", message: null, isPending: false }, []],
                ["refused", { code: "membership.refused", message: "You cannot leave this group.", isPending: false }, ["rt.read_revoked"]]
            ])("a room lost to the person's own Leave, answered %s, gives back a message and an edit in one notice", async (_kind, reply, told) => {
                let answer!: () => void;
                const h = await startedLive({ leaveChannel: () => new Promise(done => answer = () => done(reply as never)) });
                h.sendRefusals.value = [refused];
                await h.shell.send("Bring the key");
                h.shell.messageActions.startEdit(channelA, 10);
                h.shell.messageActions.keepEditText(10, "New plan");
                const leaving = h.shell.rooms.leave(channelA);
                await settle();
                tellLost(h);
                await settle();
                expect(h.shell.state.errors).toEqual([]);
                answer();
                await leaving;
                await settle();

                expect(h.shell.state.errors.map(error => error.code)).toEqual(told);
                expect(h.shell.wordsBack.sentence).toBe("Your message “Bring the key” wasn't sent. Your edit “New plan” wasn't saved.");
                await h.shell.wordsBack.copy();
                expect(writeText).toHaveBeenCalledWith("Bring the key\n\nNew plan");
                expect(h.shell.wordsBack.sentence).toBeNull();
            });

            test.each(["lost", "readable"])("while chat cannot say whether a room is lost nothing is told of them, and it is asked once at a time: %s", async outcome => {
                jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
                try {
                    const h = await startedLive();
                    h.sendRefusals.value = [refused];
                    await h.shell.send("Bring the key");
                    loseRoom(h, channelA);
                    h.heldFacts[channelA] = deferred<Response>();
                    h.heldFacts[channelA].resolve(fakeResponse(500, {}));
                    const signal = (): void => topicOf(h, personalTopic(tenant, person)).listeners.broadcast({ event: "membership.changed", payload: { channel_id: channelB } });
                    signal();
                    await jest.advanceTimersByTimeAsync(0);
                    expect(h.shell.state.activeChannelId).toBeNull();
                    expect(h.shell.wordsBack.sentence).toBeNull();
                    const asked = h.channelReads.filter(id => id === channelA).length;
                    signal();
                    await jest.advanceTimersByTimeAsync(0);
                    expect(h.channelReads.filter(id => id === channelA)).toHaveLength(asked);

                    h.heldFacts[channelA] = deferred<Response>();
                    h.heldFacts[channelA].resolve(outcome === "lost" ? denied() : fakeResponse(200, memberFacts(channelA)));
                    await jest.advanceTimersByTimeAsync(60_000);

                    expect(h.shell.state.errors.filter(error => error.code === "rt.read_revoked")).toHaveLength(outcome === "lost" ? 1 : 0);
                    expect(h.shell.wordsBack.sentence).toBe(outcome === "lost" ? "Your message “Bring the key” wasn't sent." : null);
                    expect(h.shell.sender.pending(channelA)).toMatchObject([{ body: "Bring the key", status: "failed" }]);
                    await h.shell.stop();
                }
                finally {
                    jest.useRealTimers();
                }
            });

            // Refused, its words are still in the AI message's own box, which says so itself.
            test.each([["refused", []], ["stored", ["Your message “From my AI” was sent."]]])("a message the person's AI prepared, %s after its room is lost, is never among them", async (answer, told) => {
                const h = await startedLive();
                h.heldSends.value = [];
                h.sendRefusals.value = answer === "refused" ? [refused] : [];
                const sending = h.shell.sender.sendPrepared(channelA, "From my AI", "a1000001-0000-4000-8000-000000000001");
                await settle();
                tellLost(h);
                await settle();
                h.heldSends.value[0].resolve();

                expect((await sending).ok).toBe(answer === "stored");
                await settle();
                expect(h.toasts.map(toast => toast.text).filter(text => text.includes("From my AI"))).toEqual(told);
                expect(h.shell.wordsBack.sentence).toBeNull();
                expect(h.shell.sender.pending(channelA)).toEqual([]);
            });

            test("nothing of them stays after a sign-out, and another person signed in gets none", async () => {
                const h = await lostWith(["Bring the key"], "refused", { signInMark: mark, endDesktopSignIns: async () => ({ code: "ok" }) as never });
                await h.shell.signOutApps();
                await settle();
                expect(h.shell.wordsBack.sentence).toBeNull();
                await h.shell.stop();
                const after = await started({ signInMark: () => null, stored: h.stored });
                expect(JSON.stringify(after.stored)).not.toContain("Bring the key");
                await after.shell.stop();

                let owner = person;
                const other = await lostWith(["Bring the lamp"], "refused", { signInMark: () => ({ owner, kept: true }) });
                expect(other.shell.wordsBack.sentence).not.toBeNull();
                owner = "a0000002-0000-4000-8000-000000000000";
                await other.shell.wordsBack.copy();
                expect(writeText).not.toHaveBeenCalled();
                expect(other.shell.wordsBack.sentence).toBeNull();
            });

            test("an answer that comes after another person signed in gives back nothing", async () => {
                let owner = person;
                const h = await startedLive({ signInMark: () => ({ owner, kept: true }) });
                h.heldSends.value = [];
                h.sendRefusals.value = [refused];
                const send = h.shell.send("Bring the key");
                await settle();
                tellLost(h);
                await settle();
                owner = "a0000002-0000-4000-8000-000000000000";
                h.heldSends.value[0].resolve();
                await send;
                await settle();

                expect(h.shell.wordsBack.sentence).toBeNull();
            });

            test("the page closed before the answer: the next one asks whether the room is lost, once, and gives them back", async () => {
                const h = await startedLive({ signInMark: mark });
                h.heldSends.value = [];
                void h.shell.send("Bring the key");
                await settle();
                await h.shell.stop();

                const fresh = build({ signInMark: mark, stored: { ...h.stored }, linkedChannelId: channelB });
                loseRoom(fresh, channelA);
                const starting = fresh.shell.start();
                await settle();
                answerHistory(fresh, channelB, 10);
                await starting;
                await settle();

                expect(fresh.shell.wordsBack.sentence).toBe("Couldn't confirm that your message “Bring the key” was sent.");
                expect(fresh.sent).toHaveLength(0);
                const asked = fresh.channelReads.filter(id => id === channelA).length;
                topicOf(fresh, personalTopic(tenant, person)).listeners.broadcast({ event: "membership.changed", payload: { channel_id: channelB } });
                await settle();
                expect(fresh.channelReads.filter(id => id === channelA)).toHaveLength(asked);
                fresh.shell.wordsBack.drop();
                expect(JSON.stringify(fresh.stored)).not.toContain("Bring the key");
            });
        });

        test.each(["mentions", "threads"])("Activity %s drops a lost room from both loaded and late pages", async tab => {
            const h = await startedLive();
            const inbox = tab === "mentions";
            const rpc = inbox ? "chat_list_mentions" : "chat_list_threads";
            const rows = () => inbox ? h.shell.mentions.state.inbox.rows.map(row => row.message.body)
                : h.shell.threads.state.list.rows.map(row => row.root.body);
            const list = (id: number) => {
                const items = [channelB, channelA].map((channel_id, i) => {
                    const message = page(id + i).messages[0];
                    return inbox ? { channel_id, message, parent_id: null }
                        : { channel_id, root: message, reply_count: 1, last_reply_id: 90, last_reply_at: message.created_at,
                            participant_count: 2, following: true, has_unread: false, mention_count: 0 };
                });
                return { [tab]: items, has_more: false };
            };
            h.listAnswers[rpc] = list(20);
            await (inbox ? h.shell.mentions.openInbox() : h.shell.threads.openList(channelA, "all"));
            expect(rows()).toEqual(["m20", "m21"]);

            const held = deferred<unknown>();
            h.listAnswers[rpc] = () => held.promise;
            const refreshing = inbox ? h.shell.mentions.refreshInbox() : h.shell.threads.openList(channelA, "all");
            await settle();
            expect(h.listCalls.filter(call => call.name === rpc)).toHaveLength(2);
            loseRoom(h, channelB);
            personal(h, "membership.changed", { channel_id: channelB });
            await settle();
            expect(rowOf(h, channelB)).toBeUndefined();
            const whileHeld = rows();
            held.resolve(list(30));
            await refreshing;
            await settle();
            expect({ whileHeld, after: rows() }).toEqual({ whileHeld: ["m21"], after: ["m31"] });
            // A later authorized read is fresh evidence, even if the sidebar is late.
            h.listAnswers[rpc] = list(40);
            await (inbox ? h.shell.mentions.refreshInbox() : h.shell.threads.openList(channelA, "all"));
            expect(rows()).toEqual(["m40", "m41"]);
            await h.shell.stop();
        });

        test("a room missing from the sidebar stays readable when its facts still allow it", async () => {
            const h = await startedLive();
            h.listAnswers.chat_list_mentions = { mentions: [{ channel_id: channelB, message: page(25).messages[0] }] };
            await h.shell.mentions.openInbox();
            const fresh = snapshot();
            fresh.channels = fresh.channels.filter(row => row.channel_id !== channelB);
            h.bootstrap.value = fresh;
            personal(h, "membership.changed", { channel_id: channelB });
            await settle();
            expect(rowOf(h, channelB)).toBeUndefined();
            expect(h.shell.mentions.state.inbox.rows[0].message.body).toBe("m25");
            await h.shell.stop();
        });

        test("refused facts leave a first visit's fallback to the opener", async () => {
            const key = rememberedChannelKey(tenant, person);
            const h = build({ linkedChannelId: null, stored: { [key]: channelB } });
            loseRoom(h, channelB);
            const opening = h.shell.start();
            await settle();
            h.history[channelB].shift()!.resolve(denied());
            await settle();
            expect(h.shell.state.activeChannelId).toBe(channelA);
            answerHistory(h, channelA, 10);
            await opening;
            await h.shell.stop();
        });

        test("a late refusal cannot take a newly opened visit away", async () => {
            const h = await startedLive();
            for (const read of h.history[channelA].splice(0)) {
                read.resolve(fakeResponse(200, { ...page(10), messages: [] }));
            }
            await settle();
            tellToReadAgain(h);
            await settle();
            const old = h.history[channelA].shift()!;
            for (const room of [channelB, channelA]) {
                const opening = h.shell.selectChannel(room);
                await settle();
                answerHistory(h, room, 45);
                await opening;
            }
            old.resolve(denied());
            await settle();
            expect(h.shell.state.activeChannelId).toBe(channelA);
            expect(h.shell.timelines.state(channelA).messages.map(m => m.body)).toContain("m45");
            await h.shell.stop();
        });

        // Mentions, threads and search span rooms, and each lets go of a lost room by itself.
        type Tab = "mentions" | "threads" | "search";
        const tabs: Tab[] = ["mentions", "threads", "search"];
        const calls = { mentions: "chat_list_mentions", threads: "chat_list_threads", search: "chat_search_messages" };

        const across = (tab: Tab, id: number): unknown => ({
            [tab === "search" ? "results" : tab]: [channelB, channelA].map((channel_id, i) => {
                const message = page(id + i).messages[0];
                return tab !== "threads" ? { channel_id, message, parent_id: null, highlights: ["m"] }
                    : { channel_id, root: message, reply_count: 1, last_reply_id: 90, last_reply_at: message.created_at, participant_count: 2, following: true, has_unread: false, mention_count: 0 };
            }),
            has_more: false
        });

        function openTab(h: ReturnType<typeof build>, tab: Tab): Promise<unknown> {
            return tab === "mentions" ? h.shell.mentions.openInbox()
                : tab === "threads" ? h.shell.threads.openList(channelA, "all")
                    : h.shell.search.begin({ scope: "all", channelId: null, query: "orchard" });
        }

        const wordsOf = (h: ReturnType<typeof build>, tab: Tab): Array<string | null | undefined> => tab === "mentions" ? h.shell.mentions.state.inbox.rows.map(row => row.message.body)
            : tab === "threads" ? h.shell.threads.state.list.rows.map(row => row.root.body)
                : h.shell.search.state.rows.map(row => row.message.body);

        /** Channel B leaves the sidebar, each question about it kept for the test to answer. */
        function askedAboutB(h: ReturnType<typeof build>): Deferred<Response>[] {
            const asked: Deferred<Response>[] = [];
            h.bootstrap.value = { ...snapshot(), channels: snapshot().channels.filter(row => row.channel_id !== channelB) };
            h.heldFacts[channelB] = {
                get promise() {
                    const question = deferred<Response>();
                    asked.push(question);
                    return question.promise;
                }
            } as unknown as Deferred<Response>;
            personal(h, "membership.changed", { channel_id: channelB });
            return asked;
        }

        /** Answers every read of channel A still out, and those it brings, with these messages. */
        async function readRoomAgain(h: ReturnType<typeof build>, messages: unknown[], rev: number): Promise<void> {
            await settle();
            while (h.history[channelA].length > 0) {
                h.history[channelA].shift()!.resolve(fakeResponse(200, { ...page(10), messages, rev }));
                await settle();
            }
        }

        const inRoomA = (h: ReturnType<typeof build>, event: string, payload: unknown): void => topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event, payload });

        const nobodyKnows = () => fakeResponse(503, { code: "PT503", message: "rpc.unavailable" });

        /** Answers every question about channel B still out, the oldest first. */
        async function answerAll(asked: Deferred<Response>[], answer: () => Response): Promise<void> {
            for (const question of asked.splice(0)) {
                question.resolve(answer());
                await settle();
            }
        }

        /** Lets time pass until the page asks about channel B again by itself. */
        async function askedAgain(asked: Deferred<Response>[]): Promise<void> {
            for (let i = 0; i < 60 && asked.length === 0; i++) {
                await jest.advanceTimersByTimeAsync(500);
            }
            expect(asked.length).toBeGreaterThan(0);
        }

        const isLoadingOf = (h: ReturnType<typeof build>, tab: Tab): boolean => tab === "mentions" ? h.shell.mentions.state.inbox.isLoading
            : tab === "threads" ? h.shell.threads.state.list.isLoading : h.shell.search.state.isLoading;
        const errorOf = (h: ReturnType<typeof build>, tab: Tab): ChatError | null => tab === "mentions" ? h.shell.mentions.state.inbox.error
            : tab === "threads" ? h.shell.threads.state.list.error : h.shell.search.state.error;

        test.each(tabs)("%s lets a room go as it leaves the sidebar and is read again once, whose answer decides though nobody can say whether the room is readable", async tab => {
            for (const isReadable of [true, false]) {
                const h = await startedLive();
                const onlyB = (id: number): unknown => {
                    const answer = across(tab, id) as Record<string, unknown[]>;
                    const key = tab === "search" ? "results" : tab;
                    return { ...answer, [key]: answer[key].slice(0, 1) };
                };
                h.listAnswers[calls[tab]] = () => onlyB(20);
                await openTab(h, tab);
                expect(wordsOf(h, tab)).toEqual(["m20"]);

                const again = deferred<unknown>();
                h.listAnswers[calls[tab]] = () => again.promise;
                const asked = askedAboutB(h);
                await settle();
                // empty, but not said to be: the answer is on its way
                expect([wordsOf(h, tab), isLoadingOf(h, tab)]).toEqual([[], true]);
                await answerAll(asked, nobodyKnows);
                personal(h, "membership.changed", { channel_id: channelB });
                await settle();
                again.resolve(isReadable ? onlyB(30) : { [tab === "search" ? "results" : tab]: [], has_more: false });
                await settle();
                expect([wordsOf(h, tab), isLoadingOf(h, tab)]).toEqual([isReadable ? ["m30"] : [], false]);
                await h.shell.stop();
            }
        });

        test.each(tabs)("%s says its read failed when it cannot be read again after a room left, and holds none of the room's rows", async tab => {
            const h = await startedLive();
            h.listAnswers[calls[tab]] = () => across(tab, 20);
            await openTab(h, tab);
            h.listAnswers[calls[tab]] = () => {
                throw new TypeError("Failed to fetch");
            };
            const reads = h.listCalls.filter(call => call.name === calls[tab]).length;
            const asked = askedAboutB(h);
            await settle();
            await answerAll(asked, denied);
            expect(errorOf(h, tab)?.code).toBe("rpc.transport");
            expect(wordsOf(h, tab)).toEqual(["m21"]);
            expect(h.listCalls.filter(call => call.name === calls[tab])).toHaveLength(reads + 1);
            await h.shell.stop();
        });

        test.each(tabs)("%s asked before a room was lost does not bring its rows in late", async tab => {
            const h = await startedLive();
            const held = deferred<unknown>();
            h.listAnswers[calls[tab]] = () => held.promise;
            const opening = openTab(h, tab);
            await settle();
            loseRoom(h, channelB);
            personal(h, "membership.changed", { channel_id: channelB });
            await settle();
            held.resolve(across(tab, 20));
            await opening;
            await settle();
            expect(wordsOf(h, tab)).toEqual(["m21"]);
            await h.shell.stop();
        });

        test.each(tabs)("%s is read again when the room that left the sidebar is still readable, a first answer still out included", async tab => {
            for (const isOut of [false, true]) {
                const h = await startedLive();
                const held = deferred<unknown>();
                h.listAnswers[calls[tab]] = () => isOut ? held.promise : across(tab, 20);
                const opening = openTab(h, tab);
                await settle();
                h.listAnswers[calls[tab]] = () => across(tab, 30);
                const asked = askedAboutB(h);
                await settle();
                asked.forEach(question => question.resolve(fakeResponse(200, memberFacts(channelB, { is_member: false }))));
                await settle();
                held.resolve(across(tab, 20));
                await opening;
                await settle();
                expect(wordsOf(h, tab)).toEqual(["m30", "m31"]);
                expect([h.shell.mentions.state.inbox.isLoading, h.shell.threads.state.list.isLoading, h.shell.search.state.isLoading]).toEqual([false, false, false]);
                await h.shell.stop();
            }
        });

        test.each(["not known", "refused, then not known"])("the room on screen goes when whether it is readable is %s, comes back once it is, and closes for good when it is not", async how => {
            for (const isReadable of [true, false]) {
                jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
                try {
                    const h = await startedLive();
                    const toB = h.shell.selectChannel(channelB);
                    await settle();
                    answerHistory(h, channelB, 20);
                    await toB;
                    const asked = askedAboutB(h);
                    await settle();
                    if (how.startsWith("refused")) {
                        personal(h, "membership.changed", { channel_id: channelB });
                        await settle();
                        expect(asked.length).toBeGreaterThan(1);
                        asked.shift()!.resolve(denied());
                    }
                    await answerAll(asked, nobodyKnows);
                    expect(h.shell.state.activeChannelId).toBeNull();
                    expect(h.shell.timelines.state(channelB).messages).toEqual([]);
                    expect(h.shell.state.errors.map(error => error.code)).not.toContain("rt.read_revoked");

                    await askedAgain(asked);
                    h.history[channelB].splice(0);
                    await answerAll(asked, () => isReadable ? fakeResponse(200, memberFacts(channelB, { is_member: false })) : denied());
                    if (isReadable) {
                        answerHistory(h, channelB, 21);
                        await settle();
                    }
                    expect(h.shell.state.activeChannelId).toBe(isReadable ? channelB : null);
                    expect(h.shell.timelines.state(channelB).messages.map(m => m.body)).toEqual(isReadable ? ["m21"] : []);
                    expect(h.shell.state.errors.filter(error => error.code === "rt.read_revoked")).toHaveLength(isReadable ? 0 : 1);
                    await h.shell.stop();
                }
                finally {
                    jest.useRealTimers();
                }
            }
        });

        test.each([["ok", 0], ["door.unavailable", 1]])("a room on screen left while nobody can say whether it is readable is told as lost only when that Leave fails (%s)", async (code, told) => {
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            try {
                let answer!: () => void;
                const h = await startedLive({ leaveChannel: () => new Promise(done => answer = () => done({ code, message: null, isPending: false } as never)) });
                const toB = h.shell.selectChannel(channelB);
                await settle();
                answerHistory(h, channelB, 20);
                await toB;

                const leaving = h.shell.rooms.leave(channelB);
                const asked = askedAboutB(h);
                await settle();
                await answerAll(asked, nobodyKnows);
                expect(h.shell.state.activeChannelId).toBeNull();
                answer();
                await leaving;
                await settle();

                await askedAgain(asked);
                await answerAll(asked, denied);
                expect(h.shell.state.errors.filter(error => error.code === "rt.read_revoked")).toHaveLength(told);
                await h.shell.stop();
            }
            finally {
                jest.useRealTimers();
            }
        });

        test.each(["refused", "not known"])("a room the person hid and then lost leaves search and its own held messages, the answer %s", async how => {
            const h = await startedLive();
            const toB = h.shell.selectChannel(channelB);
            await settle();
            answerHistory(h, channelB, 20);
            await toB;
            const back = h.shell.selectChannel(channelA);
            await readRoomAgain(h, page(10).messages, 1);
            await back;
            h.shell.channels.setSidebar(snapshot().channels.filter(row => row.channel_id !== channelB));
            h.listAnswers.chat_search_messages = () => across("search", 20);
            await openTab(h, "search");
            expect(wordsOf(h, "search")).toEqual(["m20", "m21"]);

            // the platform's own search holds only what the person may read
            h.listAnswers.chat_search_messages = () => ({ results: [{ channel_id: channelA, message: page(21).messages[0], parent_id: null, highlights: ["m"] }], has_more: false });
            const asked = askedAboutB(h);
            await settle();
            await answerAll(asked, how === "refused" ? denied : nobodyKnows);
            expect(wordsOf(h, "search")).toEqual(["m21"]);
            expect(h.shell.timelines.state(channelB).messages).toEqual([]);
            await h.shell.stop();
        });

        test("New message's look asked before its conversation was lost does not land after", async () => {
            const h = await startedLive();
            h.foundDm.value = channelB;
            h.shell.directMessages.begin([{ person_alias_guid: "ben-okafor", nick_name: "Ben", last_name: "Okafor", avatar_url: null, campus_id: null } as unknown as PersonRow]);
            await settle();
            const look = h.history[channelB].shift()!;
            loseRoom(h, channelB);
            personal(h, "membership.changed", { channel_id: channelB });
            await settle();
            look.resolve(fakeResponse(200, { ...page(20), rev: 10 }));
            await settle();
            expect(h.shell.directMessages.recent ?? []).toEqual([]);
            await h.shell.stop();
        });

        test("a quote read as hidden stays so when an older edit of its original is heard late", async () => {
            const h = await startedLive();
            await readRoomAgain(h, page(40).messages, 1);
            inRoomA(h, "message.visibility", { id: 10, state: "hidden", notice: "Under review", rev: 2 });
            inRoomA(h, "message.visibility", { id: 10, state: "visible", notice: null, body: "m10", rev: 3 });
            const quoted = { ...page(10).messages[0], body: null, visibility: "hidden" };
            tellToReadAgain(h);
            await readRoomAgain(h, [page(40).messages[0], { ...page(41).messages[0], quoted_message_id: 10, quoted }], 6);
            inRoomA(h, "message.edited", { id: 10, body: "withheld words", pieces: null, edited_at: "2026-10-19T09:30:00Z", rev: 4 });
            const row = h.shell.timelines.state(channelA).messages.find(message => message.id === 41);
            expect(row?.quoted).toMatchObject({ body: null, visibility: "hidden" });
            await h.shell.stop();
        });

        test.each([
            // the reader's marks as held, the thread as the page read before the event says it, the event's reply count, and the marks after
            ["a missed reply stays unread though an older one is deleted", 1, false, { count: 2, isUnread: true }, 1, true],
            ["a new reply stays unread though it was read elsewhere just before", 1, true, { count: 1, isUnread: false }, 2, true],
            ["a thread with no reply left is read", 1, false, { count: 2, isUnread: true }, 0, false]
        ])("%s, the event heard while the room is read again", async (_what, heldCount, isHeldUnread, read, count, isUnread) => {
            const h = await startedLive();
            const root = (replies: number, isRootUnread: boolean): unknown => ({
                ...page(10).messages[0], reply_count: replies, thread_following: true, thread_unread: isRootUnread, participant_count: 1, last_reply_at: "2026-09-23T10:01:00Z", repliers: []
            });
            await readRoomAgain(h, page(10).messages, 3);
            tellToReadAgain(h);
            await readRoomAgain(h, [root(heldCount, isHeldUnread)], 3);
            // the rejoin reads ahead, then the held messages again, which the event finds still out
            topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
            await settle();
            h.history[channelA].shift()!.resolve(fakeResponse(200, { ...page(10), messages: [], rev: 5 }));
            await settle();
            expect(h.history[channelA]).toHaveLength(1);
            inRoomA(h, "thread.updated", {
                channel_id: channelA, root_id: 10, reply_count: count, participant_count: 1, last_reply_at: "2026-09-23T10:02:00Z", rev: 6,
                repliers: [{ person_alias_guid: "a0000003-0000-4000-8000-000000000000", nick_name: "Ben", last_name: "Test", avatar_url: null }]
            });
            h.history[channelA].shift()!.resolve(fakeResponse(200, { ...page(10), messages: [root(read.count, read.isUnread)], rev: 5 }));
            await settle();
            expect(h.shell.timelines.state(channelA).messages.find(message => message.id === 10)).toMatchObject({ reply_count: count, thread_unread: isUnread });
            await h.shell.stop();
        });

        test("a refusal reaches the room though a newer question about it was asked meanwhile", async () => {
            const h = await startedLive();
            const toB = h.shell.selectChannel(channelB);
            await settle();
            answerHistory(h, channelB, 20);
            await toB;
            const back = h.shell.selectChannel(channelA);
            await readRoomAgain(h, page(10).messages, 1);
            await back;
            expect(h.shell.timelines.state(channelB).messages).toHaveLength(1);

            const asked = askedAboutB(h);
            await settle();
            const first = asked.length;
            personal(h, "membership.changed", { channel_id: channelB });
            await settle();
            expect(asked.length).toBeGreaterThan(first);
            for (const question of asked) {
                question.resolve(denied());
                await settle();
            }
            expect(h.shell.timelines.state(channelB).messages).toEqual([]);
            await h.shell.stop();
        });

        test.each(["late", "lost"])("a message shown again and hidden again leaves search though only a page of its room says so, the live events %s", async fate => {
            const h = await startedLive();
            const hiddenOne = page(10).messages[0];
            const hide = (rev: number): void => inRoomA(h, "message.visibility", { id: 10, state: "hidden", notice: "Under review", rev });
            h.listAnswers.chat_search_messages = () => ({ results: [{ channel_id: channelA, message: { ...hiddenOne }, parent_id: null, highlights: ["m"] }], has_more: false });
            await openTab(h, "search");
            hide(11);
            expect(wordsOf(h, "search")).toEqual([null]);
            // shown again by the moderator, and searched for again: the answer holds the words rightly
            await h.shell.search.run();
            expect(wordsOf(h, "search")).toEqual(["m10"]);

            tellToReadAgain(h);
            await readRoomAgain(h, [{ ...hiddenOne, body: null, visibility: "hidden", visibility_notice: "Under review" }], 13);
            if (fate === "late") {
                inRoomA(h, "message.visibility", { id: 10, state: "visible", notice: null, body: "m10", rev: 12 });
                hide(13);
            }
            expect(wordsOf(h, "search")).toEqual([null]);
            expect(h.shell.search.state.rows[0].highlights).toEqual([]);
            await h.shell.stop();
        });

        const quoteCarriers: Array<[string, (h: ReturnType<typeof build>, original: TimelineMessage) => Promise<() => unknown>]> = [
            ["a message still sending", async (h, original) => {
                h.heldSends.value = [];
                h.shell.messageActions.startQuote(quoteKey(channelA), original);
                void h.shell.send("my answer");
                await settle();
                return () => h.shell.sender.pending(channelA)[0].quoted;
            }],
            ["a message not sent", async (h, original) => {
                h.sendRefusals.value = [{ status: 500, body: { code: "XX000", message: "boom" } }];
                h.shell.messageActions.startQuote(quoteKey(channelA), original);
                void h.shell.send("my answer");
                await settle();
                expect(h.shell.sender.pending(channelA)[0].status).toBe("failed");
                return () => h.shell.sender.pending(channelA)[0].quoted;
            }],
            ["a forward not sent", async (h, original) => {
                h.sendRefusals.value = [{ status: 500, body: { code: "XX000", message: "boom" } }];
                const { forwards } = h.shell;
                forwards.ask(channelA, original);
                forwards.chooseRoom({ channel_id: channelB, name: "Facilities", is_public: true, icon_url: null } as Parameters<typeof forwards.chooseRoom>[0]);
                await forwards.confirm();
                await settle();
                return () => h.shell.sender.pending(channelB)[0].quoted;
            }],
            ["Forward's open dialog", async (h, original) => {
                h.shell.forwards.ask(channelA, original);
                return () => h.shell.forwards.state.message;
            }],
            ["the message box", async (h, original) => {
                h.shell.messageActions.startQuote(quoteKey(channelA), original);
                return () => h.shell.messageActions.state.quotes[quoteKey(channelA)];
            }]
        ];

        test.each(quoteCarriers)("the quote in %s loses its words when the original goes after its room was read again", async (_where, carry) => {
            const h = await startedLive();
            await readRoomAgain(h, page(10).messages, 10);
            const original = h.shell.timelines.state(channelA).messages[0];
            const quoted = await carry(h, original);
            expect(quoted()).toMatchObject({ id: 10, body: "m10" });

            tellToReadAgain(h);
            await readRoomAgain(h, [{ ...page(10).messages[0], reply_count: 1 }], 11);
            inRoomA(h, "message.deleted", { id: 10, deleted_at: "2026-10-19T10:00:00Z", rev: 12 });

            expect(quoted()).toMatchObject({ id: 10, body: null, deleted_at: "2026-10-19T10:00:00Z" });
            await h.shell.stop();
        });

        /** The sidebar read again by the mend clock, naming channel B at this revision. */
        async function listAgain(h: ReturnType<typeof build>, rev: number): Promise<void> {
            const list = snapshot();
            h.bootstrap.value = { ...list, channels: list.channels.map(row => row.channel_id === channelB ? { ...row, rev } : row) };
            // only until the list is read, so that no read it brings is given up on
            for (const read = h.counts.bootstraps; h.counts.bootstraps === read;) {
                await jest.advanceTimersByTimeAsync(1_000);
            }
            await settle();
        }

        test.each(tabs)("%s lets go of words deleted in a room that is not open once the list says the room moved, and reads nothing while none has", async tab => {
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            const h = await startedLive();
            await listAgain(h, 4);
            h.listAnswers[calls[tab]] = () => across(tab, 20);
            await openTab(h, tab);
            await settle();
            const reads = (): number => h.listCalls.filter(call => call.name === calls[tab]).length;
            const before = reads();

            await listAgain(h, 4);
            expect(reads()).toBe(before);

            h.listAnswers[calls[tab]] = () => ({ [tab === "search" ? "results" : tab]: [], has_more: false });
            await listAgain(h, 6);
            expect(reads()).toBe(before + 1);
            expect(wordsOf(h, tab)).toEqual([]);
            await h.shell.stop();
        });

        test.each(tabs)("%s says so when reading those words again fails, rather than keeping them in silence", async tab => {
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            const h = await startedLive();
            await listAgain(h, 4);
            h.listAnswers[calls[tab]] = () => across(tab, 20);
            await openTab(h, tab);
            await settle();

            h.listAnswers[calls[tab]] = () => fakeResponse(500, { code: "57014", message: "canceling statement due to statement timeout" });
            await listAgain(h, 6);
            expect(errorOf(h, tab)?.code).toBe("rpc.server_error");

            h.listAnswers[calls[tab]] = () => ({ [tab === "search" ? "results" : tab]: [], has_more: false });
            await listAgain(h, 7);
            expect(wordsOf(h, tab)).toEqual([]);
            expect(errorOf(h, tab)).toBeNull();
            await h.shell.stop();
        });

        test.each([...tabs, "a waiting quote"] as const)("%s whose read keeps timing out in a busy room is asked again once a minute at most, and comes when it can", async what => {
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            const h = await startedLive();
            await listAgain(h, 4);
            const timedOut = (): Response => fakeResponse(500, { code: "57014", message: "canceling statement due to statement timeout" });
            if (what === "a waiting quote") {
                const original = page(5).messages[0] as TimelineMessage;
                h.shell.messageActions.startQuote(quoteKey(channelA), original, { kind: "reply", quoted: { ...original } as unknown as QuotedMessage, channelId: channelB });
            }
            else {
                h.listAnswers[calls[what]] = () => across(what, 20);
                await openTab(h, what);
                h.listAnswers[calls[what]] = () => new Promise(resolve => setTimeout(() => resolve(timedOut()), 8_000));
            }
            const readsOf = (): number => what === "a waiting quote" ? h.historyCalls.filter(call => call.p_channel_id === channelB).length : h.listCalls.filter(call => call.name === calls[what]).length;
            const before = { reads: readsOf(), lists: h.counts.bootstraps };

            // each list says the room moved again
            const list = snapshot();
            let rev = 4;
            Object.defineProperty(h.bootstrap, "value", { configurable: true, get: () => ({ ...list, channels: list.channels.map(row => row.channel_id === channelB ? { ...row, rev: ++rev } : row) }) });
            personal(h, "membership.changed", { channel_id: channelB });
            for (let second = 0; second < 300; second++) {
                await jest.advanceTimersByTimeAsync(1_000);
                for (const asked of (h.history[channelB] ?? []).splice(0)) {
                    setTimeout(() => asked.resolve(timedOut()), 8_000);
                }
            }
            expect(readsOf() - before.reads).toBeGreaterThan(1);
            expect(readsOf() - before.reads).toBeLessThanOrEqual(5);
            expect(h.counts.bootstraps - before.lists).toBeLessThanOrEqual(6);

            // the platform is well again and the room still: the read it owes comes with a list
            Object.defineProperty(h.bootstrap, "value", { configurable: true, writable: true, value: h.bootstrap.value });
            if (what !== "a waiting quote") {
                h.listAnswers[calls[what]] = () => ({ [what === "search" ? "results" : what]: [], has_more: false });
            }
            const owed = readsOf();
            for (let second = 0; second < 300 && readsOf() === owed; second++) {
                await jest.advanceTimersByTimeAsync(1_000);
            }
            await settle();
            expect(readsOf()).toBe(owed + 1);
            if (what !== "a waiting quote") {
                expect(wordsOf(h, what)).toEqual([]);
            }
            await h.shell.stop();
        });

        test("a read that comes after one failed ends the minute's wait, so the next words deleted leave at once", async () => {
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            const h = await startedLive();
            await listAgain(h, 4);
            h.listAnswers[calls.threads] = () => across("threads", 20);
            await openTab(h, "threads");
            const moved = async (rev: number, seconds: number): Promise<void> => {
                const list = snapshot();
                h.bootstrap.value = { ...list, channels: list.channels.map(row => row.channel_id === channelB ? { ...row, rev } : row) };
                personal(h, "membership.changed", { channel_id: channelB });
                await jest.advanceTimersByTimeAsync(seconds * 1_000);
            };
            h.listAnswers[calls.threads] = () => fakeResponse(500, { code: "57014", message: "canceling statement due to statement timeout" });
            await moved(5, 5);
            expect(errorOf(h, "threads")).not.toBeNull();

            h.listAnswers[calls.threads] = () => across("threads", 20);
            personal(h, "resync", {});
            await jest.advanceTimersByTimeAsync(25_000);
            expect(errorOf(h, "threads")).toBeNull();
            expect(wordsOf(h, "threads")).not.toEqual([]);

            h.listAnswers[calls.threads] = () => ({ threads: [], has_more: false });
            await moved(6, 5);
            expect(wordsOf(h, "threads")).toEqual([]);
            await h.shell.stop();
        });

        test("a quote from a room the person has left, refused for good, makes no later list read the panels again", async () => {
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            const h = await startedLive();
            await listAgain(h, 4);
            h.listAnswers[calls.threads] = () => across("threads", 20);
            await openTab(h, "threads");
            const original = page(5).messages[0] as TimelineMessage;
            h.shell.messageActions.startQuote(quoteKey(channelA), original, { kind: "reply", quoted: { ...original } as unknown as QuotedMessage, channelId: channelB });

            personal(h, "resync", {});
            // only until the original is asked for, so that its read is refused and not given up on
            while (!h.history[channelB]?.length) {
                await jest.advanceTimersByTimeAsync(1_000);
            }
            h.history[channelB].shift()!.resolve(denied());
            await readRoomAgain(h, page(10).messages, 10);
            const reads = (): number => h.listCalls.filter(call => call.name === calls.threads).length;
            const before = reads();

            await listAgain(h, 4);
            await listAgain(h, 4);
            expect(reads()).toBe(before);
            expect(h.history[channelB]).toHaveLength(0);
            await h.shell.stop();
        });

        test("an unsent forward of a message in another room, and a waiting quote whose read failed, empty with a later list", async () => {
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            const h = await startedLive();
            await listAgain(h, 4);
            const original = page(5).messages[0] as TimelineMessage;
            h.sendRefusals.value = [{ status: 500, body: { code: "XX000", message: "boom" } }];
            const { forwards } = h.shell;
            forwards.ask(channelB, original);
            forwards.chooseRoom({ channel_id: channelA, name: "Facilities", is_public: true, icon_url: null } as Parameters<typeof forwards.chooseRoom>[0]);
            await forwards.confirm();
            await settle();
            const row = h.shell.sender.pending(channelA)[0];
            expect(row).toMatchObject({ status: "failed", quoted: { body: "m5" } });
            const place = quoteKey(channelA);
            h.shell.messageActions.startQuote(place, original, { kind: "reply", quoted: row.quoted!, channelId: channelB });

            await listAgain(h, 6);
            expect(h.history[channelB]).toHaveLength(1);
            h.history[channelB].shift()!.resolve(fakeResponse(500, { code: "57014", message: "canceling statement due to statement timeout" }));
            await settle();
            // the list read at once for the failed call asks for nothing
            await jest.advanceTimersByTimeAsync(5_000);
            await settle();
            expect(h.history[channelB]).toHaveLength(0);
            // the room has not moved since, and is asked again for the read that failed
            await listAgain(h, 6);
            h.history[channelB].shift()!.resolve(fakeResponse(200, { ...page(5), messages: [{ ...original, body: null, deleted_at: "2026-10-19T10:00:00Z" }], rev: 6 }));
            await settle();

            expect(h.shell.sender.pending(channelA)[0].quoted?.body).toBeNull();
            expect(h.shell.messageActions.state.quotes[place].body).toBeNull();
            await listAgain(h, 6);
            expect(h.history[channelB]).toHaveLength(0);
            await h.shell.stop();
        });

        test("New message's look at a found conversation lets go of words deleted there since", async () => {
            const h = await startedLive();
            h.foundDm.value = channelB;
            h.shell.directMessages.begin([{ person_alias_guid: "ben-okafor", nick_name: "Ben", last_name: "Okafor", avatar_url: null, campus_id: null } as PersonRow]);
            await settle();
            h.history[channelB].shift()!.resolve(fakeResponse(200, { ...page(10), rev: 10 }));
            await settle();
            expect(h.shell.directMessages.recent?.map(message => message.body)).toEqual(["m10"]);

            tellToReadAgain(h);
            await settle();
            h.history[channelB].shift()!.resolve(fakeResponse(200, { ...page(10), messages: [], rev: 11 }));
            await settle();
            expect(h.shell.directMessages.recent).toEqual([]);
            await h.shell.stop();
        });

        test("Search lets go of words deleted since when the page is told to read again", async () => {
            const h = await startedLive();
            h.listAnswers.chat_search_messages = () => across("search", 20);
            await openTab(h, "search");
            expect(wordsOf(h, "search")).toEqual(["m20", "m21"]);

            h.listAnswers.chat_search_messages = () => ({ results: [], has_more: false });
            tellToReadAgain(h);
            await settle();
            expect(wordsOf(h, "search")).toEqual([]);
            await h.shell.stop();
        });

        test("words of one deleted message go at once while the page waits to read again", async () => {
            const h = await startedLive();
            h.listAnswers.chat_search_messages = () => ({ results: [{ channel_id: channelA, message: page(10).messages[0], parent_id: null, highlights: [] }], has_more: false });
            await openTab(h, "search");
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            personal(h, "resync", {});

            inRoomA(h, "message.deleted", { id: 10, deleted_at: "2026-10-19T10:00:00Z", rev: 12 });

            expect(wordsOf(h, "search")).toEqual([null]);
            expect(h.shell.timelines.state(channelA).messages.find(message => message.id === 10)?.body).toBeNull();
            await h.shell.stop();
        });

        test.each([
            ["a conversation", null, undefined, "chat_get_history"],
            ["a thread", 7, undefined, "chat_get_thread_history"],
            ["another room", null, channelB, "chat_get_history"]
        ])("a quote waiting in the box of a message in %s empties when its original was deleted", async (_where, parentId, crossedFrom, name) => {
            const h = await startedLive();
            const original = { ...page(5).messages[0], parent_id: parentId } as TimelineMessage;
            const gone = { ...original, body: null, deleted_at: "2026-10-19T10:00:00Z" };
            const place = quoteKey(channelA, parentId);
            const crossing = crossedFrom ? { kind: "reply" as const, quoted: { ...original } as unknown as QuotedMessage, channelId: crossedFrom } : undefined;
            h.shell.messageActions.startQuote(place, original, crossing);
            const { messageActions } = h.shell;

            h.listAnswers.chat_get_thread_history = () => ({ messages: [gone], has_more: false, rev: 20 });
            tellToReadAgain(h);
            await settle();
            if (name === "chat_get_history") {
                // its own read, the last asked; the room's newest page is still out
                h.history[crossedFrom ?? channelA].pop()!.resolve(fakeResponse(200, { ...page(5), messages: [gone], rev: 20 }));
                await settle();
            }

            expect(messageActions.state.quotes[place]).toMatchObject({ id: 5, body: null, deleted_at: gone.deleted_at });
            if (crossedFrom) {
                expect(messageActions.state.crossings[place].quoted.body).toBeNull();
            }
            await h.shell.stop();
        });

        test("a quote put back in the box by a refused send comes back without the words withdrawn meanwhile", async () => {
            const h = await startedLive();
            await readRoomAgain(h, page(10).messages, 10);
            const original = JSON.parse(JSON.stringify(h.shell.timelines.state(channelA).messages[0]));
            inRoomA(h, "message.deleted", { id: 10, deleted_at: "2026-10-19T10:00:00Z", rev: 12 });

            h.shell.messageActions.startQuote(quoteKey(channelA), original);

            expect(h.shell.messageActions.state.quotes[quoteKey(channelA)]).toMatchObject({ id: 10, body: null, deleted_at: "2026-10-19T10:00:00Z" });
            await h.shell.stop();
        });

        test("a forward's frozen words take no edit, and go when the original does", async () => {
            const h = await startedLive();
            await readRoomAgain(h, page(10).messages, 10);
            const quoted = await quoteCarriers[2][1](h, h.shell.timelines.state(channelA).messages[0]);

            inRoomA(h, "message.edited", { id: 10, body: "other words", pieces: null, edited_at: "2026-10-19T09:30:00Z", rev: 11 });
            expect(quoted()).toMatchObject({ body: "m10", kind: "forward" });
            inRoomA(h, "message.visibility", { id: 10, state: "hidden", notice: "Under review", rev: 12 });
            expect(quoted()).toMatchObject({ body: null, visibility: "hidden", kind: "forward" });
            await h.shell.stop();
        });

        test("New message's look at a found conversation follows a delete heard while its read was out, and one heard after", async () => {
            const h = await startedLive();
            h.foundDm.value = channelA;
            await readRoomAgain(h, page(10).messages, 10);
            h.shell.directMessages.begin([{ person_alias_guid: "ben-okafor", nick_name: "Ben", last_name: "Okafor", avatar_url: null, campus_id: null } as PersonRow]);
            await settle();
            inRoomA(h, "message.deleted", { id: 10, deleted_at: "2026-10-19T10:00:00Z", rev: 11 });
            h.history[channelA].shift()!.resolve(fakeResponse(200, { ...page(10), messages: [page(10).messages[0], page(9).messages[0]], rev: 10 }));
            await settle();
            expect(h.shell.directMessages.recent?.map(m => m.body)).toEqual(["m9", null]);

            inRoomA(h, "message.deleted", { id: 9, deleted_at: "2026-10-19T10:01:00Z", rev: 12 });
            expect(h.shell.directMessages.recent?.map(m => m.body)).toEqual([null, null]);
            await h.shell.stop();
        });

        // The reader's own marks on a thread carry no revision, so a page read before them must not undo them.
        type Marks = { thread_following: boolean, thread_unread: boolean };
        const ownMarks: Array<[string, Marks, (h: ReturnType<typeof build>) => Promise<unknown>, Marks]> = [
            ["reading a thread and closing it", { thread_following: true, thread_unread: true }, async h => {
                h.shell.threads.seen(23);
                await h.shell.threads.closeThread();
            }, { thread_following: true, thread_unread: false }],
            ["unfollowing a thread", { thread_following: true, thread_unread: true }, h => h.shell.threads.follow(10, false), { thread_following: false, thread_unread: false }],
            ["following a thread", { thread_following: false, thread_unread: false }, h => h.shell.threads.follow(10, true), { thread_following: true, thread_unread: false }],
            ["replying in a thread", { thread_following: false, thread_unread: false }, async h => h.shell.threads.upsertReply(channelA, { ...page(24).messages[0], parent_id: 10 }), { thread_following: true, thread_unread: false }]
        ];

        test.each(ownMarks)("%s stands though a page of the room read before it lands after it", async (_what, before, act, after) => {
            const h = await startedLive();
            const root = (marks: Marks): TimelineMessage => ({ ...page(10).messages[0], reply_count: 3, ...marks });
            await readRoomAgain(h, [root(before)], 10);
            h.listAnswers.chat_get_thread_history = () => ({ root: root(before), messages: [{ ...page(23).messages[0], parent_id: 10 }], following: before.thread_following, read_cursor: 22, has_more: false, rev: 10 });
            h.listAnswers.chat_mark_thread_read = { read_cursor: 23, last_reply_id: 23, thread_unread: false };
            h.listAnswers.chat_follow_thread = (body: { p_follow: boolean }) => ({ following: body.p_follow, read_cursor: null });

            tellToReadAgain(h);
            await settle();
            const early = h.history[channelA].shift()!;
            await h.shell.threads.openThread(channelA, 10);
            await act(h);
            await h.shell.threads.closeThread();
            await settle();
            early.resolve(fakeResponse(200, { ...page(10), messages: [root(before)], rev: 10 }));
            await settle();

            expect(h.shell.timelines.state(channelA).messages[0]).toMatchObject(after);
            await h.shell.stop();
        });
    });

    test.each(["deleted", "hidden"])("a source %s elsewhere changes only its quotes in the open conversation", async change => {
        const h = await startedLive();
        const open = h.shell.selectChannel(dmD);
        await settle();
        const answer = page(50);
        const source = page(40).messages[0];
        const other = page(51).messages[0];
        Object.assign(answer.messages[0], { quoted_message_id: source.id, quoted: { ...source, kind: "reply" }, reply_count: 3 });
        Object.assign(other, { quoted_message_id: source.id, quoted: { ...source, kind: "forward" } });
        answer.messages.push(other, page(52).messages[0]);
        h.history[dmD].shift()!.resolve(fakeResponse(200, { ...answer, rev: 7 }));
        await open;
        const timeline = h.shell.timelines.state(dmD);
        expect(timeline.messages.map(row => row.quoted?.body)).toEqual(["m40", "m40", undefined]);
        const sidebar = JSON.stringify(h.shell.channels.rows);
        const before = JSON.parse(JSON.stringify(timeline));

        const deleted = change === "deleted";
        const when = "2026-10-19T10:00:00Z";
        topicOf(h, channelTopic(tenant, dmD)).listeners["broadcast"]?.({
            event: deleted ? "message.deleted" : "message.visibility",
            payload: deleted ? { id: source.id, deleted_at: when } : { id: source.id, state: "hidden", notice: "Under review" }
        });
        for (const row of before.messages.slice(0, 2)) {
            Object.assign(row.quoted, { body: null, pieces: null, attachments: null },
                deleted ? { deleted_at: when } : { visibility: "hidden" });
        }
        expect(timeline).toEqual(before);
        expect(JSON.stringify(h.shell.channels.rows)).toBe(sidebar);
        await h.shell.stop();
    });

    test("a read revoked from the open room is reported with that room's kind, so a conversation is not called a channel", async () => {
        const h = build();
        const rows = snapshot();
        rows.channels[0] = { ...rows.channels[0], room_kind: "group", channel_type: "dm", name: null, title: "Ben, Cara" };
        h.bootstrap.value = rows;
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();

        topicOf(h, channelTopic(tenant, channelA)).listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
        await settle();

        const revoked = h.shell.state.errors.find(e => e.code === "rt.read_revoked");
        expect(revoked?.roomKind).toBe("group");
        expect(messageForError(revoked!)).toBe("You no longer have access to this conversation.");
    });

    // A room opened from a link has no sidebar row, so only its own facts know it is a conversation.
    test("a read revoked from a room the sidebar holds no row for is worded by the room's facts", async () => {
        const h = build();
        h.channelFacts[channelA] = memberFacts(channelA, { channel_type: "dm", room_kind: "group", name: null });
        const rows = snapshot();
        rows.channels = rows.channels.filter(row => row.channel_id !== channelA);
        h.bootstrap.value = rows;
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        topicOf(h, personalTopic(tenant, person)).status?.("SUBSCRIBED");
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();

        topicOf(h, channelTopic(tenant, channelA)).listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
        await settle();

        const revoked = h.shell.state.errors.find(e => e.code === "rt.read_revoked");
        expect(messageForError(revoked!)).toBe("You no longer have access to this conversation.");
    });

    test("a read revoked from an open channel keeps the channel's sentence", async () => {
        const h = await startedLive();

        topicOf(h, channelTopic(tenant, channelA)).listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
        await settle();

        const revoked = h.shell.state.errors.find(e => e.code === "rt.read_revoked");
        expect(revoked?.roomKind).toBe("channel");
        expect(messageForError(revoked!)).toBe("You no longer have access to this channel.");
    });

    // The two reads say different things, so the person is told both, and closing one leaves the other.
    test("a channel's lost read and then a conversation's are each told in their own words", async () => {
        const h = await startedLive();
        const revokedText = "You do not have permissions to read from this Channel topic: x";

        topicOf(h, channelTopic(tenant, channelA)).listeners["system"]?.({ status: "error", message: revokedText });
        await settle();

        const opening = h.shell.selectChannel(dmD);
        await settle();
        answerHistory(h, dmD, 10);
        await opening;
        await settle();
        topicOf(h, channelTopic(tenant, dmD)).status?.("SUBSCRIBED");
        await settle();
        topicOf(h, channelTopic(tenant, dmD)).listeners["system"]?.({ status: "error", message: revokedText });
        await settle();

        const revoked = h.shell.state.errors.filter(e => e.code === "rt.read_revoked");
        expect(revoked.map(e => messageForError(e))).toEqual(["You no longer have access to this channel.", "You no longer have access to this conversation."]);

        h.shell.dismissError(revoked[1]);
        expect(h.shell.state.errors.filter(e => e.code === "rt.read_revoked").map(e => messageForError(e))).toEqual(["You no longer have access to this channel."]);
    });

    afterEach(() => {
        jest.useRealTimers();
        jest.restoreAllMocks();
    });

    // The page lets go of a mention once it is read, and a mark unread names only how many it takes
    // back, so the dot is right again only by the sidebar's list of them.
    describe("Activity's dot after a mark unread", () => {
        const mark = { channel_id: channelE, read_cursor: 11, last_message_id: 12, is_marked_unread: true, first_unread_id: 12, unread_count: 1, mention_count: 1, all_mention_count: 0 };

        test.each([
            ["taking back a mention read here lights it again, by one sidebar read", true, 1],
            ["over a mention never read keeps it lit, and reads nothing", false, 0]
        ])("%s", async (_name, isRead, reads) => {
            const h = await startedLive();
            expect(h.shell.mentions.state.hasDot).toBe(true);
            if (isRead) {
                personal(h, "channel.read", { channel_id: channelE, read_cursor: 12, last_message_id: 12, is_marked_unread: false });
                expect(h.shell.mentions.state.hasDot).toBe(false);
            }
            const before = h.counts.bootstraps;

            personal(h, "channel.read", mark);
            await settle();

            expect(h.shell.mentions.state.hasDot).toBe(true);
            expect(h.counts.bootstraps).toBe(before + reads);
        });

        test("a mark that takes back no mention reads nothing", async () => {
            const h = await startedLive();
            const before = h.counts.bootstraps;

            personal(h, "channel.read", { ...mark, channel_id: channelB, mention_count: 0 });
            await settle();

            expect(h.counts.bootstraps).toBe(before);
        });
    });

    /** The shell live with channel A open on screen, listed and answered as the row says. */
    async function openedListedAs(row: Partial<SidebarRow>): Promise<ReturnType<typeof build>> {
        const h = build();
        const listed = snapshot();
        listed.channels[0] = sidebarRow(channelA, row);
        h.bootstrap.value = listed;
        h.channelFacts[channelA] = memberFacts(channelA, row);
        void h.shell.start();
        await settle();
        const opening = h.shell.selectChannel(channelA);
        await settle();
        answerHistory(h, channelA, 10);
        await opening;
        await settle();
        personalStatus(h, "SUBSCRIBED");
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.shell.timelines.state(channelA).messages).not.toHaveLength(0);
        return h;
    }

    // Only the open room's line drops, and Realtime refuses to join it again: nothing on the
    // person's own topic was missed, so nothing else reads what she may see.
    describe("the open room's own topic refused after a drop", () => {
        async function refuseRejoin(h: ReturnType<typeof build>): Promise<Record<"sidebar" | "facts", number>> {
            const before = { sidebar: h.counts.bootstraps, facts: h.channelReads.length };
            const live = topicOf(h, channelTopic(tenant, channelA));
            live.status?.("CHANNEL_ERROR", new Error("socket closed: 1006 (network lost)"));
            await settle();
            expect({ sidebar: h.counts.bootstraps, facts: h.channelReads.length }).toEqual(before);
            live.status?.("CHANNEL_ERROR", new Error("Unauthorized: You do not have permissions to read from this Channel topic: x"));
            await settle();
            return { sidebar: h.counts.bootstraps - before.sidebar, facts: h.channelReads.length - before.facts };
        }

        test("closes a public channel she never joined that was made private meanwhile, by one read of its facts", async () => {
            const h = await openedListedAs({ is_member: false, is_public: true });
            h.bootstrap.value = { ...snapshot(), channels: snapshot().channels.slice(1) };
            h.heldFacts[channelA] = deferred<Response>();
            h.heldFacts[channelA].resolve(fakeResponse(403, { code: "42501", message: "authz.not_readable" }));

            expect(await refuseRejoin(h)).toEqual({ sidebar: 1, facts: 1 });

            expect(h.shell.state.activeChannelId).toBeNull();
            expect(h.shell.timelines.state(channelA).messages).toHaveLength(0);
            expect(h.shell.state.errors.map(e => [e.code, e.channelId])).toEqual([["rt.read_revoked", channelA]]);
        });

        test("keeps a member's room, by one read of the list and one of its facts", async () => {
            const h = await openedListedAs({});

            expect(await refuseRejoin(h)).toEqual({ sidebar: 1, facts: 1 });
            expect(h.shell.state.activeChannelId).toBe(channelA);
        });

        test("closes a member's room the list no longer names", async () => {
            const h = await openedListedAs({});
            h.bootstrap.value = { ...snapshot(), channels: snapshot().channels.slice(1) };
            h.heldFacts[channelA] = deferred<Response>();
            h.heldFacts[channelA].resolve(fakeResponse(403, { code: "42501", message: "authz.not_readable" }));

            expect(await refuseRejoin(h)).toMatchObject({ sidebar: 1 });
            expect(h.shell.state.activeChannelId).toBeNull();
            expect(h.shell.timelines.state(channelA).messages).toHaveLength(0);
        });
    });

    describe("a rejoin of the personal topic", () => {
        test("reloads the sidebar once, after a random wait of up to five seconds", async () => {
            const h = await startedLive();
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            jest.spyOn(Math, "random").mockReturnValue(0.5);
            const before = h.counts.bootstraps;

            personalStatus(h, "CHANNEL_ERROR");
            personalStatus(h, "SUBSCRIBED");
            await settle();
            jest.advanceTimersByTime(2_400);
            await settle();
            expect(h.counts.bootstraps).toBe(before);

            jest.advanceTimersByTime(200);
            await settle();
            expect(h.counts.bootstraps).toBe(before + 1);

            jest.advanceTimersByTime(10_000);
            await settle();
            expect(h.counts.bootstraps).toBe(before + 1);
        });

        test("is the only sidebar read of a socket lost under every topic, which fetches no token either", async () => {
            const h = await startedLive();
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            jest.spyOn(Math, "random").mockReturnValue(0.5);
            const before = { ...h.counts };

            // as supabase-js reports a dropped socket on each joined topic
            const lost = new Error("socket closed: 1006 (network lost)");
            topicOf(h, personalTopic(tenant, person)).status?.("CHANNEL_ERROR", lost);
            topicOf(h, channelTopic(tenant, channelA)).status?.("CHANNEL_ERROR", lost);
            await settle();
            jest.advanceTimersByTime(10_000);
            await settle();
            expect(h.counts.mints).toBe(before.mints);
            expect(h.counts.bootstraps).toBe(before.bootstraps);

            personalStatus(h, "SUBSCRIBED");
            await settle();
            jest.advanceTimersByTime(10_000);
            await settle();
            expect(h.counts.bootstraps).toBe(before.bootstraps + 1);
        });

        test("tells the members a change to any room may have been missed, with the sidebar's reload", async () => {
            const h = await startedLive();
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            jest.spyOn(Math, "random").mockReturnValue(0.5);
            const rejoined = jest.spyOn(h.shell.members, "rejoined");

            personalStatus(h, "CHANNEL_ERROR");
            personalStatus(h, "SUBSCRIBED");
            await settle();
            jest.advanceTimersByTime(2_600);
            await settle();

            expect(rejoined).toHaveBeenCalledTimes(1);
        });

        /** What a rejoin reads beside the sidebar: the calls made from the drop until its wait is over. */
        async function readsOfRejoin(h: ReturnType<typeof build>, during = async (): Promise<void> => undefined): Promise<Record<string, number>> {
            const lists = h.listCalls.length;
            const facts = h.channelReads.length;
            const bootstraps = h.counts.bootstraps;
            personalStatus(h, "CHANNEL_ERROR");
            personalStatus(h, "SUBSCRIBED");
            await settle();
            await during();
            jest.advanceTimersByTime(5_000);
            await settle();
            const made = h.listCalls.slice(lists).map(call => call.name);
            return {
                sidebar: h.counts.bootstraps - bootstraps,
                facts: h.channelReads.length - facts,
                mentions: made.filter(name => name === "chat_list_mentions").length,
                threads: made.filter(name => name === "chat_list_threads").length
            };
        }

        test("reads the open room's facts again, so its member count is right in details opened before or after", async () => {
            const h = await startedLive();
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            h.channelFacts[channelA] = memberFacts(channelA, { member_count: 2 });

            expect(await readsOfRejoin(h)).toEqual({ sidebar: 1, facts: 1, mentions: 0, threads: 0 });
            expect(h.shell.rooms.factsOf(channelA)?.member_count).toBe(2);
        });

        test("reads Activity's lists again while they are shown, and not once they are closed", async () => {
            const h = await startedLive();
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            h.listAnswers.chat_list_mentions = { mentions: [], has_more: false };
            h.listAnswers.chat_list_threads = { threads: [], has_more: false };
            void h.shell.mentions.openInbox();
            void h.shell.threads.openList(channelA, "all");
            await settle();

            expect(await readsOfRejoin(h)).toEqual({ sidebar: 1, facts: 1, mentions: 1, threads: 1 });

            h.shell.mentions.closeInbox();
            h.shell.threads.closeList();
            expect(await readsOfRejoin(h)).toEqual({ sidebar: 1, facts: 1, mentions: 0, threads: 0 });
        });

        test("a resync of everything during the wait has read them already, so each is read once", async () => {
            const h = await startedLive();
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            h.listAnswers.chat_list_mentions = { mentions: [], has_more: false };
            void h.shell.mentions.openInbox();
            await settle();

            const reads = await readsOfRejoin(h, async () => {
                // the shortest wait it can draw, which ends inside the rejoin's own
                jest.spyOn(Math, "random").mockReturnValueOnce(0);
                personal(h, "resync", {});
                jest.advanceTimersByTime(0);
                await settle();
            });
            expect(reads).toEqual({ sidebar: 1, facts: 1, mentions: 1, threads: 0 });
        });

        // The list names no loss of a room it never held as the person's own, so only the room's own
        // read can say she may not see it any more.
        test.each([
            ["a channel she never joined", { is_member: false, is_public: true }],
            ["a conversation she had hidden", { hidden: true }]
        ])("closes %s, open on screen, that she lost while her line was down", async (_name, row) => {
            const h = await openedListedAs(row);
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });

            h.bootstrap.value = { ...snapshot(), channels: snapshot().channels.slice(1) };
            h.heldFacts[channelA] = deferred<Response>();
            h.heldFacts[channelA].resolve(fakeResponse(403, { code: "42501", message: "authz.not_readable" }));
            await readsOfRejoin(h);

            expect(h.shell.state.activeChannelId).toBeNull();
            expect(h.shell.rooms.factsOf(channelA)).toBeFalsy();
            expect(h.shell.timelines.state(channelA).messages).toHaveLength(0);
            expect(h.shell.state.errors.map(e => [e.code, e.channelId])).toEqual([["rt.read_revoked", channelA]]);
        });

        // As the sidebar's own failed read is: the connection's owner tells what may be the
        // connection, once its check has asked the sidebar, and any other failure is told here.
        test.each([
            ["our server's", 500, { code: "XX000", message: "internal" }, 2, 0],
            ["any other", 400, { code: "P0001", message: "rpc.invalid" }, 1, 1]
        ])("reads the open room's facts again with the next sidebar after %s failure", async (_name, status, refusal, sidebar, told) => {
            const h = await startedLive();
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            h.channelFacts[channelA] = memberFacts(channelA, { member_count: 2 });
            h.heldFacts[channelA] = deferred<Response>();
            h.heldFacts[channelA].resolve(fakeResponse(status, refusal));

            expect(await readsOfRejoin(h)).toEqual({ sidebar, facts: 1, mentions: 0, threads: 0 });
            expect(h.shell.state.activeChannelId).toBe(channelA);
            expect(h.shell.rooms.factsOf(channelA)?.member_count).toBe(12);
            expect(h.shell.state.errors).toHaveLength(told);

            delete h.heldFacts[channelA];
            const facts = h.channelReads.length;
            askReload(h);
            await settle();
            expect(h.channelReads).toHaveLength(facts + 1);
            expect(h.shell.rooms.factsOf(channelA)?.member_count).toBe(2);

            // read, so nothing is owed to the sidebar after
            askReload(h);
            await settle();
            expect(h.channelReads).toHaveLength(facts + 1);
        });

        test("reads each of Activity's lists once, however many rooms were lost", async () => {
            const h = await startedLive();
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            const lost = [channelB, dmD, channelE];
            h.listAnswers.chat_list_mentions = { mentions: lost.map((id, i) => ({ channel_id: id, message: page(i + 1).messages?.[0] })), has_more: false };
            h.listAnswers.chat_list_threads = {
                threads: lost.map((id, i) => ({ channel_id: id, root: page(i + 1).messages?.[0], reply_count: 1, last_reply_at: "2026-10-19T09:00:00Z", participant_count: 1, following: true, has_unread: false })),
                has_more: false
            };
            void h.shell.mentions.openInbox();
            void h.shell.threads.openList(channelA, "all");
            await settle();
            expect(h.shell.mentions.state.inbox.rows).toHaveLength(3);
            expect(h.shell.threads.state.list.rows).toHaveLength(3);

            h.bootstrap.value = { ...snapshot(), channels: snapshot().channels.slice(0, 1) };
            h.listAnswers.chat_list_mentions = { mentions: [], has_more: false };
            h.listAnswers.chat_list_threads = { threads: [], has_more: false };
            const before = h.listCalls.length;
            askReload(h);
            await settle();

            expect(h.listCalls.slice(before).map(call => call.name).filter(name => /chat_list_(mentions|threads)/.test(name)).sort())
                .toEqual(["chat_list_mentions", "chat_list_threads"]);
        });

        test("shares its reload with another rejoin and with a reload asked during the wait", async () => {
            const h = await startedLive();
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            jest.spyOn(Math, "random").mockReturnValue(0.5);
            const before = h.counts.bootstraps;

            personalStatus(h, "TIMED_OUT");
            personalStatus(h, "SUBSCRIBED");
            jest.advanceTimersByTime(1_000);
            personalStatus(h, "CLOSED");
            personalStatus(h, "SUBSCRIBED");
            askReload(h);
            await settle();
            jest.advanceTimersByTime(10_000);
            await settle();

            expect(h.counts.bootstraps).toBe(before + 1);
        });

        test("the first join of the personal topic reloads nothing", async () => {
            const h = build();
            h.bootstrap.value = snapshot();
            const starting = h.shell.start();
            await settle();
            answerHistory(h, channelA, 10);
            await starting;
            await settle();
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            const before = h.counts.bootstraps;

            personalStatus(h, "SUBSCRIBED");
            jest.advanceTimersByTime(10_000);
            await settle();

            expect(h.counts.bootstraps).toBe(before);
        });

        /** A page whose first list is still on its way, with half the longest wait before a read. */
        async function listOut(): Promise<ReturnType<typeof build>> {
            const h = build();
            h.bootstrap.value = snapshot();
            h.heldBootstraps.value = [];
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            jest.spyOn(Math, "random").mockReturnValue(0.5);
            void h.shell.start();
            await settle();
            return h;
        }

        /** The first join fails, then is made, and the open room's too, so the page does not poll as one cut off. */
        async function joinLate(h: ReturnType<typeof build>): Promise<void> {
            personalStatus(h, "CHANNEL_ERROR");
            personalStatus(h, "SUBSCRIBED");
            topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
            answerHistory(h, channelA, 10);
            await settle();
            jest.advanceTimersByTime(5_000);
            await settle();
        }

        test("a first join that failed before and comes while the first list is on its way lets that list land and show, with no read beside it", async () => {
            const h = await listOut();
            await joinLate(h);
            expect(h.counts.bootstraps).toBe(1);

            h.heldBootstraps.value?.[0].resolve(fakeResponse(200, snapshot()));
            await settle();

            expect(h.shell.channels.rows.length).toBeGreaterThan(0);
            expect(h.counts.bootstraps).toBe(1);
        });

        test("the list is read once more after it, by a random wait, for what was sent before that join", async () => {
            const h = await listOut();
            await joinLate(h);
            h.heldBootstraps.value?.[0].resolve(fakeResponse(200, snapshot()));
            await settle();

            jest.advanceTimersByTime(2_400);
            await settle();
            expect(h.counts.bootstraps).toBe(1);
            jest.advanceTimersByTime(200);
            await settle();
            expect(h.counts.bootstraps).toBe(2);
            h.heldBootstraps.value?.[1].resolve(fakeResponse(200, snapshot()));
            // as long as another wait could be
            jest.advanceTimersByTime(5_000);
            await settle();
            expect(h.counts.bootstraps).toBe(2);
        });

        test("a first join that works at once while the first list is on its way reads nothing more", async () => {
            const h = await listOut();
            personalStatus(h, "SUBSCRIBED");
            h.heldBootstraps.value?.[0].resolve(fakeResponse(200, snapshot()));
            await settle();
            jest.advanceTimersByTime(10_000);
            await settle();

            expect(h.counts.bootstraps).toBe(1);
        });

        // A slow line: the list was read, then a message was sent, and only then was the topic joined.
        test("a first join that is only slow has the list read once more, which brings what was sent meanwhile", async () => {
            const h = await listOut();
            h.heldBootstraps.value?.[0].resolve(fakeResponse(200, snapshot()));
            await settle();
            answerHistory(h, channelA, 10);
            await settle();
            topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
            jest.advanceTimersByTime(3_000);
            await settle();
            expect(h.counts.bootstraps).toBe(1);

            personalStatus(h, "SUBSCRIBED");
            jest.advanceTimersByTime(2_600);
            await settle();
            expect(h.counts.bootstraps).toBe(2);
            h.heldBootstraps.value?.[1].resolve(fakeResponse(200, snapshot()));
            // as long as another wait could be
            jest.advanceTimersByTime(5_000);
            await settle();
            expect(h.counts.bootstraps).toBe(2);
        });

        test("a rejoin heard after the shell stops, while its last save is still out, waits for nothing and reads nothing", async () => {
            const h = await startedLive();
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            const rejoined = jest.spyOn(h.shell.members, "rejoined");
            const before = h.counts.bootstraps;
            personalStatus(h, "CHANNEL_ERROR");

            // The hub stops last, after the last save, so its topic can still report a join here.
            void h.shell.stop();
            personalStatus(h, "SUBSCRIBED");
            jest.advanceTimersByTime(10_000);
            await settle();

            expect(h.counts.bootstraps).toBe(before);
            expect(rejoined).not.toHaveBeenCalled();
        });
    });

    // A room past 100 members rings one bell, which only its members join; the list says which
    // rooms ring, and a ring states the room's newest message as a small room's signal does.
    describe("a big room's bell", () => {
        const channelF = "c000000f-0000-4000-8000-000000000000";
        const writer = "a0000002-0000-4000-8000-000000000000";

        function ringing(): ReturnType<typeof snapshot> {
            const answer = snapshot();
            answer.channels[1] = sidebarRow(channelB, { rings: true });
            answer.channels[3] = sidebarRow(channelE, { last_message_id: 12, read_cursor: 10, is_unread: true, mention_count: 1, rings: true });
            // a public room the person is not in: never theirs to hear
            answer.channels.push(sidebarRow(channelF, { is_member: false, is_public: true, rings: true }));
            return answer;
        }

        async function startedRinging(options: Parameters<typeof build>[0] = {}): Promise<ReturnType<typeof build>> {
            const h = build(options);
            h.bootstrap.value = ringing();
            const starting = h.shell.start();
            await settle();
            answerHistory(h, channelA, 10);
            await starting;
            await settle();
            topicOf(h, personalTopic(tenant, person)).status?.("SUBSCRIBED");
            topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
            await settle();
            return h;
        }

        function ring(h: ReturnType<typeof build>, channelId: string, extra: Record<string, unknown> = {}): void {
            topicOf(h, bellTopic(tenant, channelId)).listeners["broadcast"]?.({
                event: "room.rang",
                payload: { channel_id: channelId, newest_message_id: 11, writers: [{ alias: writer, message_id: 11, by_rock: false }], more: false, all_ids: [], ...extra }
            });
        }

        const bells = (h: ReturnType<typeof build>): string[] => h.joined.filter(topic => topic.includes(":b:"));

        test("joins the bells of the rooms that ring, most recent first, never one the person is not in", async () => {
            const h = await startedRinging();

            expect(bells(h)).toEqual([bellTopic(tenant, channelE), bellTopic(tenant, channelB)]);
        });

        test("a ring bolds the room's row without a reload", async () => {
            const h = await startedRinging();
            const before = h.counts.bootstraps;

            ring(h, channelB);
            await settle();

            expect(rowOf(h, channelB)).toEqual(expect.objectContaining({ is_unread: true, last_message_id: 11 }));
            expect(h.counts.bootstraps).toBe(before);
        });

        test("a ring that lands while a list read is out is replayed over its answer", async () => {
            const h = await startedRinging();
            h.heldBootstraps.value = [];
            askReload(h);
            await settle();

            ring(h, channelB, { all_ids: [{ message_id: 11, parent_id: null, alias: writer, by_rock: false }] });
            await settle();
            h.heldBootstraps.value[0].resolve(fakeResponse(200, ringing()));
            await settle();

            expect(rowOf(h, channelB)).toEqual(expect.objectContaining({ is_unread: true, last_message_id: 11, all_mention_count: 1 }));
            expect(h.shell.mentions.state.hasDot).toBe(true);
        });

        // The bell may be all that tells of rights lost, and the room on screen one the list never held as theirs.
        test("a bell Realtime closed also asks whether the open room may still be read, and closes one that may not", async () => {
            const h = await startedRinging();
            const answer = ringing();
            answer.channels[0] = sidebarRow(channelA, { hidden: true });
            h.bootstrap.value = answer;
            askReload(h);
            await settle();
            expect(h.shell.state.activeChannelId).toBe(channelA);
            h.heldFacts[channelA] = deferred<Response>();
            h.heldFacts[channelA].resolve(fakeResponse(403, { code: "42501", message: "authz.not_readable" }));

            topicOf(h, bellTopic(tenant, channelB)).status?.("CLOSED");
            await settle();

            expect(h.shell.state.activeChannelId).toBeNull();
            expect(h.shell.timelines.state(channelA).messages).toHaveLength(0);
        });

        test("a list read that no longer lists a room as ringing leaves its bell", async () => {
            const h = await startedRinging();
            const answer = ringing();
            answer.channels[1] = sidebarRow(channelB);

            h.bootstrap.value = answer;
            askReload(h);
            await settle();

            expect(h.removed).toContain(bellTopic(tenant, channelB));
        });
    });

    // A ring lost, a bell refused or past the cap, a room grown past 100 since the list was read:
    // each is mended by one clock beside the list read. Every list read asked, of any cause, sets it
    // to fire 216 to 270 seconds on, and when it fires the list is read; a token renewal reads nothing.
    describe("the list's mend clock", () => {
        // the times below are milliseconds after the page load's read, which is asked at 0
        const s = 1000;

        // online status on with an idle line shorter than the renewal's wait, so her input asks early
        const statusOn = { limits: { ...platformLimits, presence_idle_seconds: 120 }, flags: { online: true } };

        /**
         * Signed in with channel A open, every random draw the one given, the page load's read asked
         * at 0, or each draw the next of a sequence given. At a draw of 0.5 a token of 300 s is
         * renewed at 210 s and the clock fires at 243 s.
         */
        async function startedClocked(random: number | (() => number) = 0.5, prepare?: (h: ReturnType<typeof build>) => void): Promise<ReturnType<typeof build>> {
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"], now: 0 });
            jest.spyOn(Math, "random").mockImplementation(typeof random === "number" ? () => random : random);
            const h = build();
            h.tokenPerson.value = person;
            h.bootstrap.value = snapshot();
            prepare?.(h);
            const starting = h.shell.start();
            await jest.advanceTimersByTimeAsync(0);
            await settle();
            answerHistory(h, channelA, 10);
            await starting;
            await settle();
            topicOf(h, personalTopic(tenant, person)).status?.("SUBSCRIBED");
            topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
            await settle();
            return h;
        }

        /** Runs the page's clock to a time, every timer due by then firing. */
        async function at(time: number): Promise<void> {
            await jest.advanceTimersByTimeAsync(time - Date.now());
            await settle();
        }

        /** The time of every list read from now on, the page load's at 0 first. */
        function readTimes(h: ReturnType<typeof build>): number[] {
            const times = [0];
            let count = h.counts.bootstraps;
            Object.defineProperty(h.counts, "bootstraps", {
                get: () => count,
                set: (value: number) => {
                    count = value;
                    times.push(Date.now());
                }
            });
            return times;
        }

        /** Each list read's wait after the one before, and the wait from the last to the end. */
        function gapsTo(end: number, times: number[]): number[] {
            return [...times, end].slice(1).map((time, i) => time - times[i]);
        }

        /** A page whose platform would hold her idle before the next renewal, so each input of hers a minute apart asks an early one. */
        function asksEarly(h: ReturnType<typeof build>): void {
            h.exchangeSettings.value = statusOn;
        }

        test.each([[0, 216], [0.5, 243], [1, 270]])("with a draw of %s and nothing else, the clock reads the list once, at %s seconds", async (random, dueSeconds) => {
            const h = await startedClocked(random);
            expect(h.counts.bootstraps).toBe(1);

            await at(dueSeconds * s - 1);
            expect(h.counts.bootstraps).toBe(1);

            await at(dueSeconds * s);
            expect(h.counts.bootstraps).toBe(2);

            await at(270 * s);
            expect(h.counts.bootstraps).toBe(2);
        });

        // Most draws give a wait in fractions of a millisecond, which a timer cuts to whole ones, so
        // it may fire just before the clock is due; the clock then waits out the rest.
        test("with a draw that gives a fractional wait, the clock reads the list every 216 to 270 seconds for an hour", async () => {
            const h = await startedClocked(0.123456789);
            const times = readTimes(h);

            await at(3600 * s);

            const gaps = gapsTo(3600 * s, times);
            expect(times.length).toBeGreaterThan(13);
            expect(gaps.slice(0, -1).every(gap => gap >= 216 * s && gap <= 270 * s)).toBe(true);
            expect(gaps[gaps.length - 1]).toBeLessThanOrEqual(270 * s);
        });

        // Every draw differs here, a fixed seed so a failure repeats: whatever the draw, the clock
        // only ends in a read or a new wait.
        test("over many draws, every list read follows the last by 216 to 270 seconds for two hours", async () => {
            let seed = 20261212;
            const h = await startedClocked(() => {
                seed = (seed * 1103515245 + 12345) % 2147483648;
                return seed / 2147483648;
            });
            const times = readTimes(h);

            await at(7200 * s);

            const gaps = gapsTo(7200 * s, times);
            expect(times.length).toBeGreaterThan(26);
            expect(gaps.slice(0, -1).filter(gap => gap < 216 * s || gap > 270 * s)).toEqual([]);
            expect(gaps[gaps.length - 1]).toBeLessThanOrEqual(270 * s);
        });

        // A wall clock set back, as by the network's time, moves when the timer fires against it.
        test("a wall clock set back a second before the clock fires still reads, a second later", async () => {
            const h = await startedClocked();

            await at(200 * s);
            jest.setSystemTime(199 * s);
            await at(242 * s);
            expect(h.counts.bootstraps).toBe(1);

            await at(243 * s);
            expect(h.counts.bootstraps).toBe(2);
        });

        // Each early renewal moves the scheduled one, here to 411 s; the clock is not moved by any.
        test("early renewals, as online status asks, read nothing, and the clock still reads at 243 seconds", async () => {
            const h = await startedClocked(0.5, asksEarly);

            for (const time of [140 * s, 201 * s]) {
                await at(time);
                h.fireInput();
                await at(time);
            }
            expect(h.exchangeTimes).toEqual([0, 140 * s, 201 * s]);
            expect(h.counts.bootstraps).toBe(1);

            await at(243 * s);
            expect(h.counts.bootstraps).toBe(2);
        });

        test("a scheduled renewal whose tries fail past 270 seconds holds nothing back: the clock reads at 243 seconds, the good retry reads nothing", async () => {
            const h = await startedClocked();
            // each try asked again 30 s on: at 240, 270 and 300 s
            const unavailable = { status: 503, retryAfter: 30, code: "rpc.unavailable" };
            h.exchangeAnswers.value = [unavailable, unavailable, unavailable];

            await at(243 * s - 1);
            expect(h.counts.bootstraps).toBe(1);

            await at(243 * s);
            expect(h.counts.bootstraps).toBe(2);

            await at(400 * s);
            expect(h.exchangeAnswers.value).toEqual([]);
            expect(h.exchangeTimes.length).toBeGreaterThan(4);
            expect(h.exchangeTimes[4]).toBeGreaterThan(270 * s);
            expect(h.counts.bootstraps).toBe(2);
        });

        test.each([
            ["a change to the room on screen", 146_500, (h: ReturnType<typeof build>) => {
                topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event: "channel.changed", payload: { channel_id: channelA } });
            }],
            ["a page restored from the back-forward cache", 149_000, (h: ReturnType<typeof build>) => {
                h.pageDocument.visibilityState = "hidden";
                h.firePageHide(true);
                h.pageDocument.visibilityState = "visible";
                h.firePageShow(true);
            }]
        ])("the recheck for %s, its token good at 149 seconds, reads nothing; the clock reads at 243 seconds", async (_name, askAt, ask) => {
            const h = await startedClocked();

            await at(askAt);
            ask(h);
            await at(150 * s);
            expect(h.exchangeTimes).toContain(149 * s);
            expect(h.counts.bootstraps).toBe(1);

            await at(243 * s - 1);
            expect(h.counts.bootstraps).toBe(1);

            await at(243 * s);
            expect(h.counts.bootstraps).toBe(2);
        });

        test("a rejoin's read at 100 seconds moves the clock: nothing at 243 seconds, the next read at 343", async () => {
            const h = await startedClocked();

            await at(97_500);
            personalStatus(h, "CHANNEL_ERROR");
            personalStatus(h, "SUBSCRIBED");
            await at(100 * s);
            expect(h.counts.bootstraps).toBe(2);

            await at(343 * s - 1);
            expect(h.counts.bootstraps).toBe(2);

            await at(343 * s);
            expect(h.counts.bootstraps).toBe(3);
        });

        test.each([
            ["a bell Realtime closed", (h: ReturnType<typeof build>) => topicOf(h, bellTopic(tenant, channelB)).status?.("CLOSED")],
            ["a membership change", (h: ReturnType<typeof build>) => askReload(h)],
            ["a read revoked", (h: ReturnType<typeof build>) => {
                const open = topicOf(h, channelTopic(tenant, channelA));
                open.listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
                open.status?.("CLOSED");
            }]
        ])("%s reads the list at 200 seconds, which moves the clock: nothing at 243 seconds, the next read at 443", async (_name, cause) => {
            const h = await startedClocked(0.5, ringing => {
                const answer = snapshot();
                answer.channels[1] = sidebarRow(channelB, { rings: true });
                ringing.bootstrap.value = answer;
            });

            await at(200 * s);
            cause(h);
            await at(200 * s);
            expect(h.counts.bootstraps).toBe(2);

            await at(443 * s - 1);
            expect(h.counts.bootstraps).toBe(2);

            await at(443 * s);
            expect(h.counts.bootstraps).toBe(3);
        });

        // Realtime's words about the open channel that this client does not know wait 2.5 to 5 s.
        const rechecks: Array<[string, number, (h: ReturnType<typeof build>) => void]> = [
            ["Rock's recheck", 10 * s, h => personal(h, "session.recheck", {})],
            ["Realtime's words this client does not know", 13_750, h => {
                const open = topicOf(h, channelTopic(tenant, channelA));
                open.listeners["system"]?.({ status: "error", message: "PolicyChanged: you may not read this any more" });
                // the library joins the topic again, and the connection is well
                open.status?.("SUBSCRIBED");
            }]
        ];

        test.each(rechecks)("%s reads the list once, after its good token, and the clock runs from that read", async (_name, tokenAt, ask) => {
            const h = await startedClocked();
            const held = deferred<void>();
            h.heldExchange.value = held;

            await at(10 * s);
            ask(h);
            await at(tokenAt);
            expect(h.exchangeTimes).toEqual([0, tokenAt]);
            expect(h.counts.bootstraps).toBe(1);

            h.heldExchange.value = null;
            held.resolve();
            await at(tokenAt);
            expect(h.counts.bootstraps).toBe(2);

            await at(tokenAt + 243 * s - 1);
            expect(h.counts.bootstraps).toBe(2);

            await at(tokenAt + 243 * s);
            expect(h.counts.bootstraps).toBe(3);
        });

        test.each(rechecks)("%s whose token fails reads nothing, nor does the good retry after it", async (_name, _tokenAt, ask) => {
            const h = await startedClocked();
            h.exchangeAnswers.value = [{ status: 503, code: "rpc.unavailable" }];

            await at(10 * s);
            ask(h);
            await at(243 * s - 1);
            expect(h.exchangeTimes.length).toBeGreaterThan(2);
            expect(h.counts.bootstraps).toBe(1);

            await at(243 * s);
            expect(h.counts.bootstraps).toBe(2);
        });

        // Inside the wait after a failed renewal no token is asked, so Rock's recheck is answered
        // by the wait's own try: its good token reads the list, which moves the clock.
        test("Rock's recheck inside the wait after a failed renewal reads the list once the wait's good token lands", async () => {
            const h = await startedClocked();
            // the renewal at 210 s is refused, asked again 30 s on
            h.exchangeAnswers.value = [{ status: 503, retryAfter: 30, code: "rpc.unavailable" }];

            await at(220 * s);
            personal(h, "session.recheck", {});
            await at(240 * s - 1);
            expect(h.exchangeTimes).toEqual([0, 210 * s]);
            expect(h.counts.bootstraps).toBe(1);

            await at(240 * s);
            expect(h.exchangeTimes).toEqual([0, 210 * s, 240 * s]);
            expect(h.counts.bootstraps).toBe(2);

            await at(483 * s - 1);
            expect(h.counts.bootstraps).toBe(2);

            await at(483 * s);
            expect(h.counts.bootstraps).toBe(3);
        });

        // The clock is set as the read is asked, not as it answers, so a read that fails is asked again.
        // Refused with one of our codes: a read that cannot reach the platform is the connection
        // owner's to check and try again, on its own clock, which the cells below follow.
        test("a clock read that fails is asked again 243 seconds after it was asked", async () => {
            const h = await startedClocked();

            await at(243 * s - 1);
            expect(h.counts.bootstraps).toBe(1);
            h.bootstrapRefusal.value = sidebarRefused;
            await at(243 * s);
            expect(h.counts.bootstraps).toBe(2);

            h.bootstrapRefusal.value = null;
            await at(486 * s - 1);
            expect(h.counts.bootstraps).toBe(2);

            await at(486 * s);
            expect(h.counts.bootstraps).toBe(3);
        });

        // One read is out at a time, so the next clock's ask waits behind one that never answers.
        test("a clock read that never answers has the next clock's read follow it the moment it does", async () => {
            const h = await startedClocked();
            const held: Deferred<Response>[] = [];
            h.heldBootstraps.value = held;

            await at(243 * s - 1);
            expect(held).toHaveLength(0);

            await at(243 * s);
            expect(held).toHaveLength(1);

            await at(600 * s);
            expect(held).toHaveLength(1);

            h.heldBootstraps.value = null;
            held[0].resolve(fakeResponse(200, snapshot()));
            await settle();
            expect(h.counts.bootstraps).toBe(3);
        });

        /**
         * The connection owner's tries while offline from 200 s, each a list read on the session's
         * wait: at this draw three quarters of 1 s doubling each time, to three quarters of the
         * 30 s cap, until 300 s.
         */
        const offlineTries = [200_750, 202_250, 205_250, 211_250, 223_250, 245_750, 268_250, 290_750];

        // Offline, the whole chat's state is on and its tries, each a list read that fails at once,
        // run on the session's wait; every read sets the clock from its ask, so the clock never
        // comes due while they run. The network back probes Rock and tries at once: that read ends
        // the state and moves the clock, and nothing more is read until it is due again.
        test("a clock that falls due offline gives way to the tries; the network back with the socket kept reads once, then nothing until the clock is due", async () => {
            const h = await startedClocked();
            const times = readTimes(h);

            await at(200 * s);
            h.fireOffline();
            h.bootstrap.value = new TypeError("Failed to fetch");
            await at(300 * s - 1);
            expect(times).toEqual([0, ...offlineTries]);
            expect(h.shell.state.connection.cause).toBe("offline");

            h.bootstrap.value = snapshot();
            h.isRockReached.value = true;
            await at(300 * s);
            h.fireOnline();
            // the try within a second of the network coming back, at this draw 0.75 s
            await at(300_750);
            expect(times).toEqual([0, ...offlineTries, 300_750]);
            expect(h.shell.state.connection.cause).toBe("ok");
            expect(h.probes).toEqual([expect.objectContaining({ method: "HEAD" })]);

            await at(300_750 + 243 * s - 1);
            expect(times).toEqual([0, ...offlineTries, 300_750]);

            await at(300_750 + 243 * s);
            expect(times).toEqual([0, ...offlineTries, 300_750, 300_750 + 243 * s]);
        });

        // Recovery takes the read that ended the state, so a socket's rejoin read and recovery are
        // one read on return, not two, and the clock runs from it.
        test("a clock that falls due offline gives way to the tries; the rejoin's read on return is recovery's too, with no read doubled", async () => {
            const h = await startedClocked();
            const times = readTimes(h);

            await at(200 * s);
            h.fireOffline();
            personalStatus(h, "CHANNEL_ERROR");
            h.bootstrap.value = new TypeError("Failed to fetch");
            await at(300 * s - 1);
            expect(times).toEqual([0, ...offlineTries]);

            h.bootstrap.value = snapshot();
            h.isRockReached.value = true;
            await at(300 * s);
            h.fireOnline();
            personalStatus(h, "SUBSCRIBED");
            await at(310 * s);
            expect(h.shell.state.connection.cause).toBe("ok");
            expect(times).toHaveLength(offlineTries.length + 2);

            const returnRead = times[times.length - 1];
            await at(returnRead + 243 * s - 1);
            expect(times).toHaveLength(offlineTries.length + 2);

            await at(returnRead + 243 * s);
            expect(times).toHaveLength(offlineTries.length + 3);
        });

        // Rock and the platform may answer while Realtime does not: Realtime restarting, a church
        // at its cap of sockets, or a proxy that refuses WebSockets, so the list is still read.
        // With the live connection down nothing arrives live, so a shown page polls the list, at
        // this draw first 27.5 s after the drop and then every 54 s; each poll read sets the clock
        // from its ask, so the clock itself never comes due while the poll runs.
        test.each([
            ["drops at 200 seconds", 200 * s],
            ["never joins after the page load", 1]
        ])("with the network up and a socket that %s, the list is still read, by the poll", async (_name, downAt) => {
            const h = await startedClocked();
            const times = readTimes(h);

            await at(downAt);
            personalStatus(h, "CHANNEL_ERROR");
            await at(700 * s);

            const polls: number[] = [];
            for (let time = downAt + 27_500; time <= 700 * s; time += 54_000) {
                polls.push(time);
            }
            expect(times).toEqual([0, ...polls]);
            expect(h.shell.state.connection.cause).toBe("ok");
        });

        // A hidden page's timers are throttled, and a frozen or sleeping page's do not run, so the
        // wall time is read as the page comes back; its renewal, held here, reads nothing either way.
        test.each([
            ["shown again", (h: ReturnType<typeof build>) => {
                h.pageDocument.visibilityState = "visible";
                h.fireShown();
            }],
            ["restored from the back-forward cache", (h: ReturnType<typeof build>) => {
                h.pageDocument.visibilityState = "visible";
                h.firePageShow(true);
            }]
        ])("a page whose timers were held for 600 seconds reads the list at once when %s", async (_name, back) => {
            const h = await startedClocked();
            h.pageDocument.visibilityState = "hidden";
            h.fireShown();
            h.firePageHide(true);
            h.heldExchange.value = deferred<void>();

            jest.setSystemTime(600 * s);
            back(h);
            await settle();

            expect(h.counts.bootstraps).toBe(2);
        });

        // The tab's title counts the mentions an @all ring brings, so a hidden page keeps its clock.
        test("a hidden page's clock still reads", async () => {
            const h = await startedClocked();
            h.pageDocument.visibilityState = "hidden";
            h.fireShown();

            await at(243 * s - 1);
            expect(h.counts.bootstraps).toBe(1);

            await at(243 * s);
            expect(h.counts.bootstraps).toBe(2);
        });

        // At a draw of 0 a token is renewed every 150 s and the clock fires every 216 s: the first
        // half hour runs on scheduled renewals, the second on early ones a minute apart.
        test("an hour of renewals every 150 seconds, then early ones every minute, reads the list 17 times, and a stopped shell reads no more", async () => {
            const h = await startedClocked(0, asksEarly);

            for (let time = 1860 * s; time < 3600 * s; time += 60 * s) {
                await at(time);
                h.fireInput();
            }
            await at(3600 * s);
            expect(h.exchangeTimes.length).toBeGreaterThanOrEqual(12 + 25);
            // the page load's and one each 216 s: 3,600 / 216 + 1, rounded down
            expect(h.counts.bootstraps).toBe(17);

            await h.shell.stop();
            await at(5000 * s);
            h.fireShown();
            await settle();
            expect(h.counts.bootstraps).toBe(17);
        });

        test("a room read while the clock's list read is out stays read", async () => {
            const h = await startedClocked();
            h.heldBootstraps.value = [];

            await at(243 * s);
            expect(h.heldBootstraps.value).toHaveLength(1);
            personal(h, "channel.read", { channel_id: channelE, read_cursor: 12, last_message_id: 12 });
            h.heldBootstraps.value[0].resolve(fakeResponse(200, snapshot()));
            await settle();

            expect(rowOf(h, channelE)).toEqual(expect.objectContaining({ read_cursor: 12, is_unread: false }));
        });
    });

    // A socket that died while the page was hidden is found by one heartbeat when it is shown, and
    // only this page is coming back, so its rejoin reads the list without the spreading wait.
    test("shown with a dead socket, the rejoin after the reconnect reads the list at once", async () => {
        const h = await startedLive();
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        const before = h.counts.bootstraps;

        h.pageDocument.visibilityState = "hidden";
        h.fireShown();
        h.pageDocument.visibilityState = "visible";
        h.fireShown();
        expect(h.counts.heartbeats).toBe(1);

        personalStatus(h, "CHANNEL_ERROR");
        personalStatus(h, "SUBSCRIBED");
        await settle();

        expect(h.counts.bootstraps).toBe(before + 1);
    });

    describe("a reload in flight", () => {
        // Each event as the platform sends it, and what the row must show once the reload's older
        // answer has landed over it.
        const cases: Array<[string, string, Record<string, unknown>, (h: ReturnType<typeof build>) => void]> = [
            ["channel.unread", "channel.unread", { channel_id: channelB, message_id: 11, id: "5e000011-0000-4000-8000-000000000000" }, h => {
                expect(rowOf(h, channelB)).toEqual(expect.objectContaining({ is_unread: true, last_message_id: 11 }));
            }],
            ["channel.mention, for a message the answer did not count", "channel.mention", { channel_id: channelB, message_id: 11, parent_id: null, in_channel: true, all: false, id: "5e000012-0000-4000-8000-000000000000" }, h => {
                expect(rowOf(h, channelB)?.mention_count).toBe(1);
            }],
            ["dm.preview", "dm.preview", {
                channel_id: dmD,
                message_id: 11,
                preview: "new",
                sent_at: "2026-10-19T10:00:00.5+00:00",
                sender: { nick_name: "Ben", last_name: "Okafor" },
                is_own: false,
                posted_by_rock: false,
                preview_line: "new",
                id: "5e000013-0000-4000-8000-000000000000"
            }, h => {
                expect(rowOf(h, dmD)).toEqual(expect.objectContaining({ last_message_id: 11, last_message_preview: "new", preview_line: "new", last_sender_nick_name: "Ben", is_unread: true }));
            }],
            ["channel.read", "channel.read", { channel_id: channelE, read_cursor: 12, last_message_id: 12, id: "5e000014-0000-4000-8000-000000000000" }, h => {
                expect(rowOf(h, channelE)).toEqual(expect.objectContaining({ read_cursor: 12, is_unread: false, mention_count: 0 }));
                expect(h.shell.mentions.state.hasDot).toBe(false);
            }]
        ];

        test("a signal replayed after a newer post keeps its original receipt time", async () => {
            const h = await startedLive();
            h.heldBootstraps.value = [];
            askReload(h);
            await settle();
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            jest.setSystemTime(new Date("2026-10-19T10:00:00Z"));
            personal(h, "channel.unread", { channel_id: channelB, message_id: 11 });
            jest.setSystemTime(new Date("2026-10-19T10:02:00Z"));
            const fresh = snapshot();
            fresh.channels[0].last_message_at = "2026-10-19T10:01:00Z";
            h.heldBootstraps.value[0].resolve(fakeResponse(200, fresh));
            await settle();
            expect(rowOf(h, channelB)?.last_message_at).toBe("2026-10-19T10:00:00.000Z");
            expect(h.shell.channels.listed[0].channel_id).toBe(channelA);
        });

        test.each(cases)("keeps %s that landed before the answer", async (_name, event, payload, check) => {
            const h = await startedLive();
            h.heldBootstraps.value = [];
            askReload(h);
            await settle();
            expect(h.heldBootstraps.value).toHaveLength(1);

            personal(h, event, payload);
            await settle();
            h.heldBootstraps.value[0].resolve(fakeResponse(200, snapshot()));
            await settle();

            check(h);
        });

        test("does not count a mention twice when the answer already counts it", async () => {
            const h = await startedLive();
            h.heldBootstraps.value = [];
            askReload(h);
            await settle();

            personal(h, "channel.mention", { channel_id: channelB, message_id: 11, parent_id: null, in_channel: true, all: false, id: "5e000015-0000-4000-8000-000000000000" });
            await settle();
            const answer = snapshot();
            answer.channels[1] = sidebarRow(channelB, { last_message_id: 11, is_unread: true, mention_count: 1 });
            answer.me.unread_mentions.push({ channel_id: channelB, parent_id: null, message_id: 11, created_at: "2026-10-19T10:00:00Z", in_channel: true });
            h.heldBootstraps.value[0].resolve(fakeResponse(200, answer));
            await settle();

            expect(rowOf(h, channelB)?.mention_count).toBe(1);
        });

        // An edit can name the person in the room's newest message, which the answer read before the
        // edit holds without them: that it holds the message says nothing of whom it names.
        test("keeps a mention an edit added to the message the answer holds as the newest", async () => {
            const h = await startedLive();
            const answer = snapshot();
            answer.channels[1] = sidebarRow(channelB, { last_message_id: 11, is_unread: true });
            h.heldBootstraps.value = [];
            askReload(h);
            await settle();

            personal(h, "channel.mention", { channel_id: channelB, message_id: 11, parent_id: null, in_channel: true, all: false, id: "5e000016-0000-4000-8000-000000000000" });
            h.heldBootstraps.value[0].resolve(fakeResponse(200, answer));
            await settle();

            expect(rowOf(h, channelB)).toEqual(expect.objectContaining({ is_unread: true, mention_count: 1 }));
        });

        // The read can see a send whose signals are still on their way.
        test("does not count a mention again that arrives after the answer that counted it", async () => {
            const h = await startedLive();
            const answer = snapshot();
            answer.channels[1] = sidebarRow(channelB, { last_message_id: 11, is_unread: true, mention_count: 1 });
            answer.me.unread_mentions.push({ channel_id: channelB, parent_id: null, message_id: 11, created_at: "2026-10-19T10:00:00Z", in_channel: true });
            h.bootstrap.value = answer;
            askReload(h);
            await settle();

            personal(h, "channel.unread", { channel_id: channelB, message_id: 11, id: "5e000017-0000-4000-8000-000000000000" });
            personal(h, "channel.mention", { channel_id: channelB, message_id: 11, parent_id: null, in_channel: true, all: false, id: "5e000018-0000-4000-8000-000000000000" });
            await settle();

            expect(rowOf(h, channelB)?.mention_count).toBe(1);
        });

        test.each(["before", "after"])("keeps a save of the read position answered %s the sidebar", async order => {
            const h = await startedLive();
            h.shell.markRead(10);
            await settle();
            const save = h.saves.filter(s => s.channelId === channelA && s.messageId === 10).pop();
            expect(save).toBeDefined();

            h.heldBootstraps.value = [];
            askReload(h);
            await settle();

            if (order === "before") {
                save?.answer.resolve(fakeResponse(200, { read_cursor: 10, last_message_id: 10 }));
                await settle();
                h.heldBootstraps.value[0].resolve(fakeResponse(200, snapshot()));
            }
            else {
                h.heldBootstraps.value[0].resolve(fakeResponse(200, snapshot()));
                await settle();
                save?.answer.resolve(fakeResponse(200, { read_cursor: 10, last_message_id: 10 }));
            }
            await settle();

            expect(rowOf(h, channelA)?.read_cursor).toBe(10);
        });

        test("an answer older than the newest asked for is dropped, its unread mentions with it", async () => {
            const h = await startedLive();
            h.heldBootstraps.value = [];
            askReload(h);
            askReload(h);
            await settle();
            expect(h.heldBootstraps.value).toHaveLength(1);

            const older = snapshot();
            older.channels[1] = sidebarRow(channelB, { name: "Stale" });
            h.heldBootstraps.value[0].resolve(fakeResponse(200, older));
            await settle();
            expect(rowOf(h, channelB)?.name).toBe("Room");

            const newer = snapshot();
            newer.channels[1] = sidebarRow(channelB, { name: "Renamed" });
            newer.me.unread_mentions = [];
            h.heldBootstraps.value[1].resolve(fakeResponse(200, newer));
            await settle();

            expect(rowOf(h, channelB)?.name).toBe("Renamed");
            expect(h.shell.mentions.state.hasDot).toBe(false);
        });

        test("reloads asked while one is out make one more read once it answers, however many", async () => {
            const h = await startedLive();
            h.heldBootstraps.value = [];
            askReload(h);
            await settle();
            askReload(h);
            askReload(h);
            personal(h, "channel.updated", { channel_id: dmD, id: "5e0000c1-0000-4000-8000-000000000000" });
            await settle();
            expect(h.heldBootstraps.value).toHaveLength(1);

            h.heldBootstraps.value[0].resolve(fakeResponse(200, snapshot()));
            await settle();
            expect(h.heldBootstraps.value).toHaveLength(2);

            const newer = snapshot();
            newer.channels[1] = sidebarRow(channelB, { name: "Renamed" });
            h.heldBootstraps.value[1].resolve(fakeResponse(200, newer));
            await settle();

            expect(h.heldBootstraps.value).toHaveLength(2);
            expect(rowOf(h, channelB)?.name).toBe("Renamed");
        });

        test("a change that arrives while the read that follows is out is replayed over its answer", async () => {
            const h = await startedLive();
            h.heldBootstraps.value = [];
            askReload(h);
            askReload(h);
            await settle();
            h.heldBootstraps.value[0].resolve(fakeResponse(200, snapshot()));
            await settle();
            expect(h.heldBootstraps.value).toHaveLength(2);

            personal(h, "channel.unread", { channel_id: channelB, message_id: 11, id: "5e0000c2-0000-4000-8000-000000000000" });
            await settle();
            h.heldBootstraps.value[1].resolve(fakeResponse(200, snapshot()));
            await settle();

            expect(rowOf(h, channelB)).toEqual(expect.objectContaining({ is_unread: true, last_message_id: 11 }));
        });

        // A room lost with many others lets the list's read wait its turn. Whatever else asks for the
        // list meanwhile, and whatever read is out, the list drawn in the end is asked for after the
        // last change.
        describe("with the read of a room lost with many others still waiting", () => {
            const newDm = "d00000e1-0000-4000-8000-000000000000";

            function newDmRow(): SidebarRow {
                return sidebarRow(newDm, { name: null, channel_type: "dm", dm_people: [{ person_alias_guid: "cy-ames", nick_name: "Cy", last_name: "Ames", avatar_url: null }], dm_other_count: 1, room_kind: "person", title: "Cy Ames", last_message_id: 21, is_unread: true });
            }

            /** The list without the room lost, and with whatever came since. */
            function without(channelId: string, ...added: SidebarRow[]): ReturnType<typeof snapshot> {
                const answer = snapshot();
                answer.channels = [...answer.channels.filter(row => row.channel_id !== channelId), ...added];
                return answer;
            }

            async function waiting(): Promise<ReturnType<typeof build>> {
                const h = await startedLive();
                jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
                jest.spyOn(Math, "random").mockReturnValue(0.5);
                h.heldBootstraps.value = [];
                personal(h, "membership.changed", { channel_id: channelB, many: true });
                await settle();
                expect(h.heldBootstraps.value).toHaveLength(0);
                return h;
            }

            function firstMessage(h: ReturnType<typeof build>): void {
                personal(h, "channel.unread", { channel_id: newDm, message_id: 21, id: "5e0000d1-0000-4000-8000-000000000000" });
                personal(h, "dm.preview", { channel_id: newDm, message_id: 21, preview: "hi", sent_at: "2026-10-19T10:00:00Z", sender: { nick_name: "Cy", last_name: "Ames" }, is_own: false, posted_by_rock: false, preview_line: "hi", id: "5e0000d2-0000-4000-8000-000000000000" });
            }

            test("a new conversation is listed at once, by the one read owed", async () => {
                const h = await waiting();
                firstMessage(h);
                await settle();
                expect(h.heldBootstraps.value).toHaveLength(1);

                // both signals asked, so one read follows the first
                h.heldBootstraps.value[0].resolve(fakeResponse(200, without(channelB, newDmRow())));
                await settle();
                h.heldBootstraps.value[1].resolve(fakeResponse(200, without(channelB, newDmRow())));
                await settle();
                expect(rowOf(h, newDm)).toBeDefined();
                expect(rowOf(h, channelB)).toBeUndefined();

                jest.advanceTimersByTime(10_000);
                await settle();
                expect(h.heldBootstraps.value).toHaveLength(2);
            });

            test("a new conversation that comes while an earlier read is out is listed by the read after it", async () => {
                const h = await waiting();
                personal(h, "session.recheck", {});
                await settle();
                expect(h.heldBootstraps.value).toHaveLength(1);

                firstMessage(h);
                await settle();
                h.heldBootstraps.value[0].resolve(fakeResponse(200, without(channelB)));
                await settle();
                jest.advanceTimersByTime(2_600);
                await settle();
                h.heldBootstraps.value.slice(1).forEach(read => read.resolve(fakeResponse(200, without(channelB, newDmRow()))));
                await settle();

                expect(rowOf(h, newDm)).toBeDefined();
            });

            test.each([
                ["lost with many others", { channel_id: channelE, many: true }],
                ["lost alone", { channel_id: channelE }]
            ])("a room %s while an earlier read is out is gone after the read that follows it", async (_lost, payload) => {
                const h = await waiting();
                personal(h, "session.recheck", {});
                await settle();
                expect(h.heldBootstraps.value).toHaveLength(1);

                personal(h, "membership.changed", payload);
                await settle();
                h.heldBootstraps.value[0].resolve(fakeResponse(200, without(channelB)));
                await settle();
                expect(rowOf(h, channelE)).toBeDefined();
                jest.advanceTimersByTime(2_600);
                await settle();
                const after = without(channelB);
                after.channels = after.channels.filter(row => row.channel_id !== channelE);
                h.heldBootstraps.value.slice(1).forEach(read => read.resolve(fakeResponse(200, after)));
                await settle();

                expect(rowOf(h, channelE)).toBeUndefined();
            });

            test("a room gained in the same sync reads the list at once", async () => {
                const h = await waiting();
                personal(h, "membership.changed", { channel_id: newDm, many: true });
                await settle();
                expect(h.heldBootstraps.value).toHaveLength(1);

                h.heldBootstraps.value[0].resolve(fakeResponse(200, without(channelB, newDmRow())));
                await settle();
                expect(rowOf(h, newDm)).toBeDefined();
                expect(rowOf(h, channelB)).toBeUndefined();
                jest.advanceTimersByTime(10_000);
                await settle();
                expect(h.heldBootstraps.value).toHaveLength(1);
            });
        });

        test("nothing lands once the shell stops, neither the answer nor a rejoin's wait", async () => {
            const h = await startedLive();
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            h.heldBootstraps.value = [];
            askReload(h);
            personalStatus(h, "CHANNEL_ERROR");
            personalStatus(h, "SUBSCRIBED");
            await settle();
            const asked = h.heldBootstraps.value.length;

            void h.shell.stop();
            await settle();
            const changed = snapshot();
            changed.channels[1] = sidebarRow(channelB, { name: "Renamed" });
            h.heldBootstraps.value[0].resolve(fakeResponse(200, changed));
            await settle();
            jest.advanceTimersByTime(10_000);
            await settle();

            expect(rowOf(h, channelB)?.name).toBe("Room");
            expect(h.heldBootstraps.value).toHaveLength(asked);
        });

        test("a read queued behind one out is never sent once the shell stops before that one answers", async () => {
            const h = await startedLive();
            h.heldBootstraps.value = [];
            askReload(h);
            await settle();
            askReload(h);
            await settle();
            expect(h.heldBootstraps.value).toHaveLength(1);
            const asked = h.counts.bootstraps;

            void h.shell.stop();
            await settle();
            h.heldBootstraps.value[0].resolve(fakeResponse(200, snapshot()));
            await settle();

            expect(h.counts.bootstraps).toBe(asked);
        });
    });

    describe("rooms", () => {
        const volunteers = "c00000f1-0000-4000-8000-000000000000";

        /** chat_get_channel's answer for Volunteers, a public channel the reader has not joined. */
        function volunteersFacts(extra: Record<string, unknown> = {}): Record<string, unknown> {
            return memberFacts(volunteers, {
                name: "Volunteers",
                is_member: false,
                is_public: true,
                can_post: false,
                can_post_code: "authz.join_required",
                can_post_reason: "Join this channel to post.",
                can_leave: false,
                ...extra
            });
        }

        /** Opens Volunteers, which has no sidebar row, and answers its newest page. */
        async function openVolunteers(h: ReturnType<typeof build>): Promise<void> {
            h.channelFacts[volunteers] = volunteersFacts();
            const opening = h.shell.selectChannel(volunteers);
            await settle();
            answerHistory(h, volunteers, 30);
            await opening;
            await settle();
        }

        // The list names no loss of a room it never held as theirs, so the room's own facts say it.
        test.each([false, true])("a public room somebody may no longer read closes at once, with another channel's change waiting: %s", async isChangeWaiting => {
            const h = await startedLive();
            await openVolunteers(h);
            const open = topicOf(h, channelTopic(tenant, volunteers));
            open.status?.("SUBSCRIBED");
            await settle();
            expect(h.shell.state.activeChannelId).toBe(volunteers);
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            jest.spyOn(Math, "random").mockReturnValue(0.5);
            if (isChangeWaiting) {
                personal(h, "channel.updated", { channel_id: channelB, id: "5e0000fb-0000-4000-8000-000000000000" });
            }
            h.heldFacts[volunteers] = deferred<Response>();
            h.heldFacts[volunteers].resolve(fakeResponse(403, { code: "42501", message: "authz.not_readable" }));

            open.status?.("CHANNEL_ERROR", new Error("Unauthorized: You do not have permissions to read from this Channel topic: x"));
            await settle();

            expect(h.shell.state.activeChannelId).toBeNull();
            expect(h.shell.timelines.state(volunteers).messages).toEqual([]);
        });

        test("a conversation's facts are read beside its history on every open", async () => {
            const h = await startedLive();
            expect(h.channelReads).toEqual([channelA]);

            const toB = h.shell.selectChannel(channelB);
            await settle();
            // asked before its history answers, not after
            expect(h.channelReads).toEqual([channelA, channelB]);
            answerHistory(h, channelB, 11);
            await toB;
            await settle();

            expect(h.shell.rooms.factsOf(channelB)).toEqual(memberFacts(channelB));
        });

        test("a membership change for a room reads its facts again", async () => {
            const h = await startedLive();

            personal(h, "membership.changed", { channel_id: channelA, id: "5e0000f1-0000-4000-8000-000000000000" });
            await settle();

            expect(h.channelReads).toEqual([channelA, channelA]);
        });

        // Up to a thousand members are told in the same moment.
        test("a channel renamed elsewhere reads its row and its facts again after a wait, once, and asks no new token", async () => {
            const h = await startedLive();
            const before = { ...h.counts };
            const renamed = snapshot();
            renamed.channels = renamed.channels.map(row => row.channel_id === channelA ? { ...row, name: "Trail crew" } : row);
            h.bootstrap.value = renamed;
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            jest.spyOn(Math, "random").mockReturnValue(0.5);

            personal(h, "channel.updated", { channel_id: channelA, id: "5e0000f2-0000-4000-8000-000000000000" });
            jest.advanceTimersByTime(2_400);
            personal(h, "channel.updated", { channel_id: channelA, id: "5e0000f3-0000-4000-8000-000000000000" });
            await settle();
            expect(h.counts.bootstraps).toBe(before.bootstraps);
            expect(h.channelReads).toEqual([channelA]);

            jest.advanceTimersByTime(200);
            await settle();

            expect(h.counts.bootstraps).toBe(before.bootstraps + 1);
            expect(h.counts.mints).toBe(before.mints);
            expect(h.channelReads).toEqual([channelA, channelA]);
            expect(h.shell.channels.rows.find(r => r.channel_id === channelA)?.name).toBe("Trail crew");
            jest.advanceTimersByTime(10_000);
            await settle();
            expect(h.counts.bootstraps).toBe(before.bootstraps + 1);
        });

        test("a channel renamed that is not on screen reads the list alone, and its facts as it opens", async () => {
            const h = await startedLive();
            const before = h.counts.bootstraps;
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });

            personal(h, "channel.updated", { channel_id: channelB, id: "5e0000f8-0000-4000-8000-000000000000" });
            jest.advanceTimersByTime(5_000);
            await settle();
            expect(h.counts.bootstraps).toBe(before + 1);
            expect(h.channelReads).toEqual([channelA]);

            void h.shell.selectChannel(channelB);
            await settle();
            expect(h.channelReads).toEqual([channelA, channelB]);
        });

        // Its few people are no crowd, and whoever changed it in chat waits to see it.
        test("a conversation renamed is read again at once", async () => {
            const h = await startedLive();
            const before = h.counts.bootstraps;

            personal(h, "channel.updated", { channel_id: dmD, id: "5e0000fa-0000-4000-8000-000000000000" });
            await settle();

            expect(h.counts.bootstraps).toBe(before + 1);
        });

        test("a group that loses a person elsewhere becomes a two-person conversation in place, its row, facts and open roster read again", async () => {
            const h = await startedLive();
            const ben = { person_alias_guid: "ben-okafor", nick_name: "Ben", last_name: "Okafor", avatar_url: null };
            const cara = { person_alias_guid: "cara-lin", nick_name: "Cara", last_name: "Lin", avatar_url: null };
            const group = snapshot();
            group.channels = group.channels.map(row => row.channel_id === dmD ? { ...row, title: "Ben and Cara", room_kind: "group", dm_people: [ben, cara], dm_other_count: 2 } : row);
            h.bootstrap.value = group;
            personal(h, "channel.updated", { channel_id: dmD, id: "5e0000f4-0000-4000-8000-000000000000" });
            await settle();
            const toGroup = h.shell.selectChannel(dmD);
            await settle();
            answerHistory(h, dmD, 11);
            await toGroup;
            void h.shell.members.open(dmD);
            await settle();
            const row = rowOf(h, dmD);
            const reads = { facts: h.channelReads.length, roster: h.memberCalls.length };
            expect(row).toEqual(expect.objectContaining({ title: "Ben and Cara", room_kind: "group" }));

            h.bootstrap.value = snapshot();
            personal(h, "channel.updated", { channel_id: dmD, id: "5e0000f5-0000-4000-8000-000000000000" });
            await settle();

            expect(h.shell.state.activeChannelId).toBe(dmD);
            expect(rowOf(h, dmD)).toEqual(expect.objectContaining({ title: "Ben Okafor", room_kind: "person", dm_other_count: 1 }));
            expect(h.channelReads.slice(reads.facts)).toEqual([dmD]);
            expect(h.memberCalls.slice(reads.roster)).toEqual([expect.objectContaining({ p_channel_id: dmD, p_after: null })]);
        });

        test("a change to another room leaves an open members panel as it is", async () => {
            const h = await startedLive();
            void h.shell.members.open(channelA);
            await settle();
            const asked = h.memberCalls.length;

            personal(h, "channel.updated", { channel_id: channelB, id: "5e0000f6-0000-4000-8000-000000000000" });
            personal(h, "membership.changed", { channel_id: channelB, id: "5e0000f7-0000-4000-8000-000000000000" });
            await settle();

            expect(h.memberCalls).toHaveLength(asked);
        });

        describe("a room's level chosen on another of the person's devices", () => {
            /** The list with Room at a level, two mentions waiting in it, and nothing waiting elsewhere. */
            function listAt(mode: string): ReturnType<typeof snapshot> {
                const list = snapshot();
                list.channels = list.channels.map(row => row.channel_id === channelB
                    ? { ...row, room_kind: "channel", notify_mode: mode, last_message_id: 12, read_cursor: 10, is_unread: true, mention_count: 2 }
                    : { ...row, is_unread: false, mention_count: 0 });
                return list;
            }

            /** The signal the platform sends the person's own topic. */
            function levelChanged(h: ReturnType<typeof build>, channelId = channelB): void {
                personal(h, "channel.updated", { channel_id: channelId, id: "5e0000d1-0000-4000-8000-000000000000", own: true });
            }

            function answerMode(h: ReturnType<typeof build>, mode: string): void {
                h.prefsAnswer.value = { status: 200, body: { channel: { channel_id: channelB, notify_mode: mode, notify_mode_effective: mode }, me: {} } };
            }

            /** The live shell with its list read once more at a level, so what follows starts from it. */
            async function openAt(mode: string): Promise<ReturnType<typeof build>> {
                const h = await startedLive();
                h.bootstrap.value = listAt(mode);
                askReload(h);
                await settle();
                jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
                jest.spyOn(Math, "random").mockReturnValue(0.5);
                return h;
            }

            test("Off takes the room out of the number here, its mention badge kept, and All messages brings it back", async () => {
                const h = await openAt("all");
                expect(h.shell.appBadge()).toBe(2);

                h.bootstrap.value = listAt("silent");
                levelChanged(h);
                jest.advanceTimersByTime(5_000);
                await settle();

                expect(rowOf(h, channelB)).toEqual(expect.objectContaining({ notify_mode: "silent", mention_count: 2, is_unread: true }));
                expect(h.shell.appBadge()).toBe(0);

                // Named again while at Off: the badge grows and the number does not.
                personal(h, "channel.mention", { channel_id: channelB, message_id: 13, parent_id: null, in_channel: true, id: "5e0000d2-0000-4000-8000-000000000000" });
                await settle();
                expect(h.shell.appBadge()).toBe(0);

                h.bootstrap.value = listAt("all");
                levelChanged(h);
                jest.advanceTimersByTime(5_000);
                await settle();

                expect(h.shell.appBadge()).toBe(2);
            });

            test("many rooms changed together read the list once, and nothing of the rooms themselves", async () => {
                const h = await openAt("all");
                void h.shell.members.open(channelA);
                await settle();
                const before = { lists: h.counts.bootstraps, facts: h.channelReads.length, rosters: h.memberCalls.length, mints: h.counts.mints };

                for (let i = 0; i < 40; i++) {
                    levelChanged(h, [channelA, channelB, dmD][i % 3]);
                }
                await settle();
                expect(h.counts.bootstraps).toBe(before.lists);

                jest.advanceTimersByTime(10_000);
                await settle();

                expect({ lists: h.counts.bootstraps, facts: h.channelReads.length, rosters: h.memberCalls.length, mints: h.counts.mints })
                    .toEqual({ ...before, lists: before.lists + 1 });
            });

            test("the device that chose keeps a newer choice whatever list its own signal reads", async () => {
                const h = await openAt("all");
                answerMode(h, "silent");
                await h.shell.prefs.setNotifyMode(channelB, "silent", false);
                h.heldBootstraps.value = [];
                levelChanged(h);
                jest.advanceTimersByTime(5_000);
                await settle();
                expect(h.heldBootstraps.value).toHaveLength(1);

                // Chosen, and saved, while the list its first choice asked for is still on its way.
                answerMode(h, "mentions");
                await h.shell.prefs.setNotifyMode(channelB, "mentions", false);
                const drawn: unknown[] = [];
                // What a redraw would show, the bell's mode and the number, whenever either differs from the last.
                const stop = watch(() => `${rowOf(h, channelB)?.notify_mode} ${h.shell.appBadge()}`, now => drawn.push(now));
                h.heldBootstraps.value[0].resolve(fakeResponse(200, listAt("silent")));
                await settle();
                stop();

                expect(rowOf(h, channelB)?.notify_mode).toBe("mentions");
                expect(h.shell.appBadge()).toBe(2);
                expect(drawn).toEqual([]);
            });
        });

        test("the directory asks chat_list_directory with the church's campus limit and the chosen filters", async () => {
            const h = await startedLive({ areSharedChannelsFilteredByCampus: true });

            h.shell.rooms.openDirectory();
            await settle();

            expect(h.directoryCalls).toEqual([{
                p_query: null,
                p_campus_only: true,
                p_campus_id: null,
                p_whole_church: false,
                p_not_joined: false,
                p_after: null,
                p_limit: 45
            }]);
        });

        test("a room opened with no sidebar row is previewed after the channels, kept across a reload in flight and its replay", async () => {
            const h = await startedLive();
            h.heldBootstraps.value = [];
            askReload(h);
            await settle();

            await openVolunteers(h);
            expect(h.shell.channels.rows.map(r => r.channel_id)).toEqual([channelA, channelB, dmD, channelE, volunteers]);
            expect(rowOf(h, volunteers)).toEqual(expect.objectContaining({ name: "Volunteers", is_member: false }));

            personal(h, "channel.unread", { channel_id: channelB, message_id: 11, id: "5e0000f2-0000-4000-8000-000000000000" });
            await settle();
            h.heldBootstraps.value[0].resolve(fakeResponse(200, snapshot()));
            await settle();

            expect(rowOf(h, volunteers)).toEqual(expect.objectContaining({ name: "Volunteers", is_member: false }));
            expect(rowOf(h, channelB)).toEqual(expect.objectContaining({ is_unread: true, last_message_id: 11 }));
        });

        test("the previewed row goes once another conversation opens", async () => {
            const h = await startedLive();
            await openVolunteers(h);
            expect(rowOf(h, volunteers)).toBeDefined();

            void h.shell.selectChannel(channelA);
            await settle();

            expect(rowOf(h, volunteers)).toBeUndefined();
        });

        test("no read position is saved for a room only previewed", async () => {
            const h = await startedLive();
            await openVolunteers(h);
            h.shell.seen(30);

            void h.shell.selectChannel(channelA);
            await settle();

            expect(h.saves.filter(s => s.channelId === volunteers)).toEqual([]);
        });

        test("a pinned room the person has not joined still saves where they have read to", async () => {
            const h = build();
            const pinned = snapshot();
            pinned.channels[0] = sidebarRow(channelA, { read_cursor: 9, is_public: true, always_shown: true, is_member: false });
            h.bootstrap.value = pinned;
            const starting = h.shell.start();
            await settle();
            answerHistory(h, channelA, 10);
            await starting;
            await settle();

            h.shell.markRead(10);
            await settle();

            expect(h.saves.filter(s => s.channelId === channelA && s.messageId === 10)).toHaveLength(1);
        });

        test("a pending join settles on the reload its membership change asks, which brings the real row", async () => {
            const doorCalls: string[] = [];
            const h = await startedLive({
                joinChannel: async channelId => {
                    doorCalls.push(channelId);
                    return { code: "ok", message: null, isPending: true, personAliasGuid: person } as never;
                }
            });
            await openVolunteers(h);

            await h.shell.rooms.join(volunteers);
            await settle();
            expect(doorCalls).toEqual([volunteers]);
            expect(h.shell.rooms.joinOf(volunteers)).toEqual({ kind: "pending" });

            const joined = snapshot();
            joined.channels.push(sidebarRow(volunteers, { name: "Volunteers", is_public: true, last_message_id: 31, read_cursor: 30 }));
            h.bootstrap.value = joined;
            h.channelFacts[volunteers] = volunteersFacts({ is_member: true, can_post: true, can_post_code: null, can_post_reason: null });
            personal(h, "membership.changed", { channel_id: volunteers, id: "5e0000f3-0000-4000-8000-000000000000" });
            await settle();

            expect(h.shell.rooms.joinOf(volunteers)).toEqual({ kind: "joined", isFresh: true });
            expect(h.shell.channels.rows.filter(r => r.channel_id === volunteers)).toEqual([expect.objectContaining({ is_member: true, last_message_id: 31 })]);
            expect(h.shell.rooms.factsOf(volunteers)?.is_member).toBe(true);
        });

        test("a stale row's send refused as needing a join joins nobody, stands as Not sent and brings Join back", async () => {
            const doorCalls: string[] = [];
            const h = await startedLive({
                joinChannel: async channelId => {
                    doorCalls.push(channelId);
                    return { code: "ok", message: null, isPending: false, personAliasGuid: person } as never;
                }
            });
            // the row still says the person is in channel A, which they have since left in Rock
            h.sendRefusals.value = [{ status: 403, body: { code: "42501", message: "authz.join_required", hint: "Join this channel to post." } }];

            h.bootstrap.value = { ...snapshot(), channels: snapshot().channels.filter(row => row.channel_id !== channelA) };
            h.channelFacts[channelA] = memberFacts(channelA, { is_public: true, is_member: false, can_post: false, can_post_code: "authz.join_required" });

            await h.shell.send("hello again");
            await settle();

            expect(doorCalls).toEqual([]);
            expect(h.sent.map(s => s.channelId)).toEqual([channelA]);
            expect(h.shell.sender.pending(channelA)).toMatchObject([{ body: "hello again", status: "failed", errorCode: "authz.join_required" }]);
            // as any public room on screen the person has not joined, which is what draws Join
            expect(rowOf(h, channelA)).toMatchObject({ is_member: false, is_public: true });
            expect(h.shell.rooms.factsOf(channelA)).toMatchObject({ is_member: false, can_post_code: "authz.join_required" });
        });

        test("a guest's two quick messages join once and both go, and a failed one still joins when tried again after a reload", async () => {
            const signInMark = (): { owner: string, kept: boolean } => ({ owner: person, kept: true });
            const refusal = { status: 403, body: { code: "42501", message: "authz.join_required", hint: "Join this channel to post." } };
            const doorCalls: string[] = [];
            const joinChannel = async (channelId: string): Promise<never> => {
                doorCalls.push(channelId);
                return { code: "ok", message: null, isPending: false } as never;
            };
            const h = await startedLive({ joinChannel, signInMark });
            await openVolunteers(h);
            h.sendRefusals.value = [refusal];

            await Promise.all([h.shell.send("one"), h.shell.send("two")]);
            expect(doorCalls).toEqual([volunteers]);
            expect(h.sent.map(s => s.body)).toEqual(["one", "one", "two"]);

            h.sendRefusals.value = [{ status: 503, body: { code: "PT503", message: "rpc.unavailable" } }];
            await h.shell.send("three");
            await h.shell.stop();

            const fresh = await startedLive({ joinChannel, signInMark, stored: h.stored });
            fresh.sendRefusals.value = [refusal];
            expect(await fresh.shell.sender.retryAll(fresh.shell.sender.pending(volunteers).map(row => row.localId))).toBe(true);
            expect(doorCalls).toEqual([volunteers, volunteers]);
            await fresh.shell.stop();
        });

        test("a guest who joined and left while a message waits is not put back by it", async () => {
            const doorCalls: string[] = [];
            const door = (name: string) => async (): Promise<never> => {
                doorCalls.push(name);
                return { code: "ok", message: null, isPending: false } as never;
            };
            const h = await startedLive({ joinChannel: door("join"), leaveChannel: door("leave") });
            await openVolunteers(h);
            h.heldSends.value = [];
            const sends = [h.shell.send("one"), h.shell.send("two")];
            await settle();
            const [held] = h.heldSends.value;
            h.heldSends.value = null;

            await h.shell.rooms.join(volunteers);
            await h.shell.rooms.leave(volunteers);
            h.sendRefusals.value = [{ status: 403, body: { code: "42501", message: "authz.join_required", hint: "Join this channel to post." } }];
            held.resolve();
            await Promise.all(sends);

            expect(doorCalls).toEqual(["join", "leave"]);
            expect(h.shell.sender.pending(volunteers)).toMatchObject([{ body: "two", status: "failed" }]);
            await h.shell.stop();
        });
    });

    // What a member wrote in a public channel never joins them again once they are out of it. The
    // words stand as Not sent, told of wherever they went.
    describe("a public channel left with messages not yet sent", () => {
        const joinRequired = { status: 403, body: { code: "42501", message: "authz.join_required", hint: "Join this channel to post." } };
        const mark = (): { owner: string, kept: boolean } => ({ owner: person, kept: true });
        const without = (): unknown => ({ ...snapshot(), channels: snapshot().channels.filter(row => row.channel_id !== channelA) });
        const leftFacts = (): Record<string, unknown> => memberFacts(channelA, { is_public: true, is_member: false, can_post: false, can_post_code: "authz.join_required" });

        /** Writes each in channel A, leaves with the first on its way, and gives its answer. */
        async function leftWith(bodies: string[], refusals: Array<typeof joinRequired>): Promise<{ h: ReturnType<typeof build>, doors: string[] }> {
            const doors: string[] = [];
            const door = (name: string) => async (id: string): Promise<never> => {
                doors.push(`${name} ${id}`);
                return { code: "ok", message: null, isPending: false } as never;
            };
            const h = await startedLive({ leaveChannel: door("leave"), joinChannel: door("join"), signInMark: mark });
            h.channelFacts[channelA] = memberFacts(channelA, { is_public: true });
            await h.shell.rooms.roomChanged(channelA);
            h.heldSends.value = [];
            h.sendRefusals.value = refusals.length === bodies.length ? [refusals[0]] : [];
            const sends = bodies.map(body => h.shell.send(body));
            await settle();
            expect(h.sent.map(sent => sent.body)).toEqual(bodies.slice(0, 1));
            const [held] = h.heldSends.value;
            h.heldSends.value = null;

            h.bootstrap.value = without();
            h.channelFacts[channelA] = leftFacts();
            await h.shell.rooms.leave(channelA);
            await settle();
            expect(h.shell.state.activeChannelId).toBe(channelB);
            h.sendRefusals.value = refusals.length === bodies.length ? [] : [...refusals];
            held.resolve();
            await Promise.all(sends);
            await settle();
            return { h, doors };
        }

        test("those waiting never join the person again, and go once they join by choice and try again", async () => {
            const { h, doors } = await leftWith(["one", "two", "three"], [joinRequired]);

            expect(doors).toEqual([`leave ${channelA}`]);
            expect(h.sent.map(sent => sent.body)).toEqual(["one", "two"]);
            expect(h.shell.sender.pending(channelA).map(row => [row.body, row.status])).toEqual([["two", "failed"], ["three", "failed"]]);
            expect(h.shell.wordsBack.sentence).toBe("2 messages weren't sent.");

            // Try again alone is no choice to join
            const keys = h.shell.sender.pending(channelA).map(row => row.localId);
            h.sendRefusals.value = [joinRequired];
            expect(await h.shell.sender.retryAll(keys)).toBe(false);
            expect(doors).toEqual([`leave ${channelA}`]);

            h.bootstrap.value = snapshot();
            h.channelFacts[channelA] = memberFacts(channelA, { is_public: true });
            await h.shell.rooms.join(channelA);
            await settle();
            expect(h.shell.wordsBack.sentence).toBeNull();
            expect(await h.shell.sender.retryAll(keys)).toBe(true);

            expect(h.sent.slice(-2).map(sent => [sent.body, sent.args.p_client_key])).toEqual([["two", keys[0]], ["three", keys[1]]]);
            expect(h.shell.sender.pending(channelA)).toEqual([]);
            await h.shell.stop();
        });

        test("one on its way never joins the person again, also after a reload", async () => {
            const { h, doors } = await leftWith(["one"], [joinRequired]);
            expect(doors).toEqual([`leave ${channelA}`]);
            expect(h.shell.wordsBack.sentence).toBe("Your message “one” wasn't sent.");
            await h.shell.stop();

            const joinChannel = jest.fn(async () => ({ code: "ok", message: null, isPending: false }) as never);
            const fresh = await started({ stored: h.stored, signInMark: mark, joinChannel });
            fresh.channelFacts[channelA] = leftFacts();
            fresh.sendRefusals.value = [joinRequired];
            expect(await fresh.shell.sender.retryAll(fresh.shell.sender.pending(channelA).map(row => row.localId))).toBe(false);
            expect(joinChannel).not.toHaveBeenCalled();
            expect(fresh.shell.sender.pending(channelA)).toMatchObject([{ body: "one", status: "failed" }]);
            await fresh.shell.rooms.roomChanged(channelA);
            void fresh.shell.selectChannel(channelB);
            await settle();
            expect(fresh.shell.wordsBack.sentence).toContain("“one”");
            await fresh.shell.stop();
        });

        test("a full device as the person leaves keeps a message it already had", async () => {
            const h = await startedLive({ signInMark: mark, leaveChannel: async () => ({ code: "ok", message: null, isPending: false }) as never });
            h.sendRefusals.value = [{ status: 503, body: { code: "PT503", message: "rpc.unavailable" } }];
            await h.shell.send("keep these words");
            h.isFull.value = true;
            h.bootstrap.value = without();
            h.channelFacts[channelA] = leftFacts();
            await h.shell.rooms.leave(channelA);
            await settle();
            await h.shell.stop();

            const fresh = await startedLive({ signInMark: mark, stored: h.stored });
            expect(fresh.shell.sender.pending(channelA).map(row => row.body)).toEqual(["keep these words"]);
            await fresh.shell.stop();
        });

        test("a Join whose answer was lost, once the platform confirms it, lets Try again work", async () => {
            const { h } = await leftWith(["one"], [joinRequired]);
            await h.shell.stop();
            const fresh = await startedLive({ stored: h.stored, signInMark: mark, joinChannel: async () => { throw new Error("lost"); } });
            fresh.channelFacts[channelA] = leftFacts();
            fresh.shell.channels.setSidebar(snapshot().channels.filter(row => row.channel_id !== channelA));
            await fresh.shell.rooms.roomChanged(channelA);
            await fresh.shell.rooms.join(channelA);
            expect(fresh.shell.rooms.joinOf(channelA).kind).toBe("failed");

            fresh.channelFacts[channelA] = memberFacts(channelA, { is_public: true });
            await fresh.shell.rooms.roomChanged(channelA);
            expect(fresh.shell.rooms.joinOf(channelA).kind).toBe("joined");
            expect(await fresh.shell.sender.retryAll(fresh.shell.sender.pending(channelA).map(row => row.localId))).toBe(true);
            await fresh.shell.stop();
        });

        test.each(["before", "after"])("those waiting as a leader takes the person out never join them again, until they join by choice, with the news in %s the refusal", async when => {
            const joins: string[] = [];
            const h = await startedLive({
                signInMark: mark,
                joinChannel: async id => {
                    joins.push(id);
                    return { code: "ok", message: null, isPending: false } as never;
                }
            });
            h.channelFacts[channelA] = memberFacts(channelA, { is_public: true });
            await h.shell.rooms.roomChanged(channelA);
            h.heldSends.value = [];
            const sends = [h.shell.send("one"), h.shell.send("two")];
            await settle();
            const [held] = h.heldSends.value;
            h.heldSends.value = null;

            h.bootstrap.value = without();
            h.channelFacts[channelA] = leftFacts();
            const facts = deferred<Response>();
            if (when === "after") {
                h.heldFacts[channelA] = facts;
            }
            personal(h, "membership.changed", { channel_id: channelA });
            await settle();
            h.sendRefusals.value = [joinRequired];
            held.resolve();
            await Promise.all(sends);
            facts.resolve(fakeResponse(200, leftFacts()));
            await settle();

            expect(joins).toEqual([]);
            expect(h.sent.map(sent => sent.body)).toEqual(["one", "two"]);
            const rows = h.shell.sender.pending(channelA);
            expect(rows).toMatchObject([{ body: "two", status: "failed" }]);
            // the room is still on screen, where the message itself says it was not sent
            expect(h.shell.state.activeChannelId).toBe(channelA);
            expect(h.shell.wordsBack.sentence).toBeNull();
            void h.shell.selectChannel(channelB);
            await settle();
            expect(h.shell.wordsBack.sentence).toBe("Your message “two” wasn't sent.");

            h.bootstrap.value = snapshot();
            h.channelFacts[channelA] = memberFacts(channelA, { is_public: true });
            await h.shell.rooms.join(channelA);
            expect(await h.shell.sender.retryAll(rows.map(row => row.localId))).toBe(true);
            await h.shell.stop();
        });
    });

    // Somebody else signs in on this browser, so Rock answers this page with their church token.
    describe("a token that comes back for somebody else", () => {
        const other = "a0000099-0000-4000-8000-000000000000";
        const writers = (h: ReturnType<typeof build>): string[] => h.sent.map((sent, index) => `${sent.body} by ${tokenPerson(h.sendTokens[index]) === person ? "the writer" : "somebody else"}`);

        /** Channel A open under the writer's own token. */
        async function startedAsWriter(): Promise<ReturnType<typeof build>> {
            const h = build();
            h.bootstrap.value = snapshot();
            h.tokenPerson.value = person;
            const starting = h.shell.start();
            await settle();
            answerHistory(h, channelA, 10);
            await starting;
            topicOf(h, personalTopic(tenant, person)).status?.("SUBSCRIBED");
            await settle();
            return h;
        }

        test("is never kept: what waits goes as its writer, and the page loads again", async () => {
            const h = await startedAsWriter();
            h.heldSends.value = [];
            const sends = ["one", "two", "three"].map(body => h.shell.send(body));
            await settle();
            const [held] = h.heldSends.value;
            h.heldSends.value = null;

            h.tokenPerson.value = other;
            personal(h, "session.recheck", {});
            await settle();
            expect(h.reloads.count).toBe(1);
            held.resolve();
            await Promise.all(sends);

            expect(writers(h)).toEqual(["one by the writer", "two by the writer", "three by the writer"]);
            await h.shell.stop();
        });

        test("does not send again a message refused as expired", async () => {
            const h = await startedAsWriter();
            h.sendRefusals.value = [{ status: 401, body: { code: "PGRST303", message: "JWT expired" } }];
            h.tokenPerson.value = other;

            expect(await h.shell.send("one")).toBeFalsy();

            expect(writers(h)).toEqual(["one by the writer"]);
            expect(h.reloads.count).toBe(1);
            expect(h.shell.sender.pending(channelA)).toMatchObject([{ body: "one", status: "failed" }]);
            await h.shell.stop();
        });

        test("as the page opens reads and joins nothing", async () => {
            const h = build();
            h.tokenPerson.value = other;

            await h.shell.start();

            expect(h.reloads.count).toBe(1);
            expect(h.topics).toEqual([]);
            expect(h.history[channelA] ?? []).toEqual([]);
            await h.shell.stop();
        });
    });

    test.each([
        ["GIF", { id: "g1", kind: "gif", slug: "wave", title: "Wave", url: "https://static.klipy.com/wave.mp4", still: "https://static.klipy.com/wave.jpg", width: 400, height: 300, token: "gif-token" }],
        ["photo", { id: "u1", key: "u1.jpg", kind: "image", name: "a.jpg", size: 1, type: "image/jpeg", width: 4, height: 3 }]
    ])("a %s alone, still waiting as the page closes, stands as Not sent on the next page", async (_what, item) => {
        const signInMark = (): { owner: string, kept: boolean } => ({ owner: person, kept: true });
        const h = await started({ signInMark });
        h.heldSends.value = [];
        void h.shell.send("one");
        void h.shell.sender.send(channelA, "", undefined, undefined, undefined, [item as never]);
        await settle();
        expect(h.sent.map(sent => sent.body)).toEqual(["one"]);
        await h.shell.stop();

        const fresh = await started({ signInMark, stored: { ...h.stored } });

        // the file itself is never kept on the device, so its row can only be deleted
        expect(JSON.stringify(h.stored)).not.toMatch(/klipy|gif-token|u1\.jpg/);
        const rows = fresh.shell.sender.pending(channelA);
        expect(rows).toMatchObject([{ body: "one", status: "failed" }, { body: "", status: "failed", errorCode: "rpc.attachment_missing" }]);
        fresh.shell.sender.discard(rows[1].localId);
        await fresh.shell.stop();
        const last = await started({ signInMark, stored: { ...fresh.stored } });
        expect(last.shell.sender.pending(channelA).map(row => row.body)).toEqual(["one"]);
        await last.shell.stop();
    });

    // The conversations' doors and the profile card's read, through the shell: Leave and Rename
    // reach Rock's doors as the block hands them in, a leave of the conversation on screen opens
    // the next one in the sidebar, and the card reads chat_get_person through the one call path.
    describe("conversations", () => {
        const anna = "a0000002-0000-4000-8000-000000000000";

        /** chat_get_person's answer for Anna, exactly its keys. */
        const annaProfile = {
            person_alias_guid: anna,
            nick_name: "Anna",
            last_name: "Reyes",
            avatar_url: null,
            campus_id: null,
            is_self: false,
            is_leader: true,
            details: { badge_keys: [] },
            can_message: true,
            dm_channel_id: dmD
        };

        test("the card reads chat_get_person for the person and the room, and holds its answer", async () => {
            const h = await startedLive();
            h.personAnswer.value = { status: 200, body: annaProfile };

            h.shell.profile.openCard(anna, channelA);
            await settle();

            expect(h.personCalls).toEqual([{ p_person_alias_guid: anna, p_channel_id: channelA }]);
            expect(h.shell.profile.state.card).toEqual({ personAliasGuid: anna, channelId: channelA, person: annaProfile, rock: { kind: "failed" } });
        });

        test.each([true, false])("a point given in the room moves the open card's total when points are on (%s)", async enabled => {
            const h = await startedLive();
            h.shell.channels.pointsEnabled = enabled;
            h.personAnswer.value = { status: 200, body: { ...annaProfile, chat_points: 2 } };
            h.shell.profile.openCard(anna, channelA);
            await settle();

            h.personAnswer.value = { status: 200, body: { ...annaProfile, chat_points: 3 } };
            const topic = topicOf(h, channelTopic(tenant, channelA));
            topic.listeners["broadcast"]?.({
                event: "message.created",
                payload: { id: 41, channel_id: channelA, person_alias_guid: person, message_type: "text", body: "@Anna ++", created_at: "2026-09-23T10:01:00Z", parent_id: null, rev: 7, pieces: [{ type: "mention", text: "@Anna", person_alias_guid: anna, point: 1 }] }
            });
            await settle();

            expect(h.shell.profile.state.card?.person?.chat_points).toBe(enabled ? 3 : 2);
        });

        test("a person the platform does not list opens no card", async () => {
            const h = await startedLive();
            h.personAnswer.value = { status: 400, body: { code: "P0001", message: "rpc.person_not_found", hint: "This person isn't available in chat." } };

            h.shell.profile.openCard(anna, channelA);
            await settle();

            expect(h.personCalls).toHaveLength(1);
            expect(h.shell.profile.state.card).toBeNull();
        });

        test("Leave goes through Rock's door, and leaving the conversation on screen opens the next one", async () => {
            const doorCalls: string[] = [];
            const h = await startedLive({
                leaveChannel: async channelId => {
                    doorCalls.push(channelId);
                    return { code: "ok", message: null, isPending: false, personAliasGuid: person } as never;
                }
            });

            await h.shell.rooms.leave(channelA);
            await settle();

            expect(doorCalls).toEqual([channelA]);
            expect(h.shell.rooms.leaveOf(channelA)).toEqual({ kind: "left" });
            expect(h.shell.state.activeChannelId).toBe(channelB);
            expect(h.history[channelB]).toHaveLength(1);
        });

        // Chat takes the room away while Rock is still answering, or after: the person asked for it
        // either way, so it is never told as an access they lost.
        test.each(["before Rock answers", "after Rock answers and the list is read, with no other room to go to"])("a room left loses its read without a word when that comes %s", async when => {
            let answer!: () => void;
            const h = await startedLive({ leaveChannel: () => new Promise(done => answer = () => done({ code: "ok", message: null, isPending: false } as never)) });
            const loseRead = async (): Promise<void> => {
                topicOf(h, channelTopic(tenant, channelA)).listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
                await settle();
            };
            topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
            const isAfter = when.startsWith("after");
            if (isAfter) {
                h.shell.channels.setSidebar(h.shell.channels.rows.filter(row => row.channel_id === channelA));
                h.bootstrap.value = { ...snapshot(), channels: [] };
            }

            const leaving = h.shell.rooms.leave(channelA);
            await settle();
            if (isAfter) {
                answer();
                await leaving;
                personal(h, "membership.changed", { channel_id: channelA });
                await settle();
            }
            await loseRead();
            answer();
            await leaving;
            await settle();

            expect(h.shell.state.errors).toEqual([]);
            expect(h.shell.state.activeChannelId).toBe(isAfter ? null : channelB);
        });

        // A leader can remove the person at the moment their own Leave goes wrong: the room is gone
        // and they did not leave it, so they are told as for any access lost.
        test.each([
            ["is not reached", "failed", (): Promise<never> => Promise.reject(new Error("offline"))],
            ["decides nothing", "failed", async () => ({ code: "door.unavailable", message: null, isPending: false })],
            ["refuses", "refused", async () => ({ code: "membership.refused", message: "You cannot leave this group.", isPending: false })]
        ])("a room taken away while a Leave that %s is out is told once that fails", async (_, kind, end) => {
            let answer!: () => void;
            const h = await startedLive({ leaveChannel: (() => new Promise<void>(done => answer = done).then(end)) as never });
            topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");

            const leaving = h.shell.rooms.leave(channelA);
            await settle();
            topicOf(h, channelTopic(tenant, channelA)).listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
            await settle();
            expect(h.shell.state.activeChannelId).toBeNull();
            expect(h.shell.state.errors).toEqual([]);

            answer();
            await leaving;
            await settle();

            expect(h.shell.rooms.leaveOf(channelA).kind).toBe(kind);
            expect(h.shell.state.errors.map(e => [e.code, e.channelId])).toEqual([["rt.read_revoked", channelA]]);
        });

        test("a room taken away and given back while a Leave that fails is out is told as neither", async () => {
            let fail!: () => void;
            const h = await startedLive({ leaveChannel: () => new Promise((_, reject) => fail = () => reject(new Error("offline"))) });
            topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
            const held = h.bootstrap.value;

            const leaving = h.shell.rooms.leave(channelA);
            await settle();
            h.bootstrap.value = { ...snapshot(), channels: snapshot().channels.filter(row => row.channel_id !== channelA) };
            topicOf(h, channelTopic(tenant, channelA)).listeners["system"]?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" });
            await settle();
            expect(h.shell.channels.rowOf(channelA)).toBeUndefined();
            h.bootstrap.value = held;
            personal(h, "membership.changed", { channel_id: channelA });
            await settle();
            expect(h.shell.channels.rowOf(channelA)?.is_member).toBe(true);

            fail();
            await leaving;
            await settle();

            expect(h.shell.state.errors).toEqual([]);
        });

        test("a room left goes from the sidebar though the platform's signal is lost", async () => {
            const h = await startedLive({ leaveChannel: async () => ({ code: "ok", isPending: false }) });
            const before = h.counts.bootstraps;
            h.bootstrap.value = { ...snapshot(), channels: snapshot().channels.filter(row => row.channel_id !== channelB) };

            await h.shell.rooms.leave(channelB);
            await settle();

            expect(h.counts.bootstraps).toBe(before + 1);
            expect(rowOf(h, channelB)).toBeUndefined();
        });

        test("a sidebar read asked before the leave does not bring the room back", async () => {
            const h = await startedLive({ leaveChannel: async () => ({ code: "ok", isPending: false }) });
            h.heldBootstraps.value = [];
            askReload(h);
            await settle();
            const older = h.heldBootstraps.value[0];
            h.heldBootstraps.value = null;
            h.bootstrap.value = { ...snapshot(), channels: snapshot().channels.filter(row => row.channel_id !== channelB) };

            await h.shell.rooms.leave(channelB);
            older.resolve(fakeResponse(200, snapshot()));
            await settle();

            expect(rowOf(h, channelB)).toBeUndefined();
        });

        test("a leave the platform has not taken yet keeps its row in place, whatever a read in between says, until the signal", async () => {
            const h = await startedLive({ leaveChannel: async () => ({ code: "ok", isPending: true }) });
            const before = h.counts.bootstraps;

            await h.shell.rooms.leave(channelB);
            await settle();
            expect(h.counts.bootstraps).toBe(before);
            expect(rowOf(h, channelB)).toBeDefined();

            // another room's change reads the list while the removal is on its way
            askReload(h);
            await settle();
            expect(h.counts.bootstraps).toBe(before + 1);
            expect(rowOf(h, channelB)).toBeDefined();

            h.bootstrap.value = { ...snapshot(), channels: snapshot().channels.filter(row => row.channel_id !== channelB) };
            personal(h, "membership.changed", { channel_id: channelB });
            await settle();
            expect(rowOf(h, channelB)).toBeUndefined();
        });

        test("leaving from Browse replaces the room behind it without choosing a conversation", async () => {
            const h = await startedLive({ leaveChannel: async () => ({ code: "ok", isPending: false }) });
            h.shell.rooms.openDirectory();
            const choice = h.shell.state.conversationChoice;

            await h.shell.rooms.leave(channelA);
            await settle();

            expect(h.shell.state.activeChannelId).toBe(channelB);
            expect(h.shell.state.conversationChoice).toBe(choice);
        });

        test("Rename goes through Rock's door with the room and the name", async () => {
            const doorCalls: Array<[string, string]> = [];
            const h = await startedLive({
                renameConversation: async (channelId, name) => {
                    doorCalls.push([channelId, name]);
                    return { code: "ok", message: null, isPending: true, personAliasGuid: person } as never;
                }
            });

            await h.shell.rooms.rename(dmD, "Trail crew");
            await settle();

            expect(doorCalls).toEqual([[dmD, "Trail crew"]]);
            expect(h.shell.rooms.renameOf(dmD)).toEqual({ kind: "idle" });
        });

        // A door Rock never answered may be the connection, like a call that reached nothing, so it
        // starts the owner's one check: a check that passes shows nothing, and one that cannot
        // reach the platform either shows the whole chat's state.
        test("a door Rock never answered starts the owner's check, which shows the state only when the platform cannot be reached either", async () => {
            const h = await startedLive({
                renameConversation: async () => ({ code: "door.unreachable", message: null, isPending: false, personAliasGuid: null }) as never
            });
            const before = h.counts.bootstraps;

            await h.shell.rooms.rename(dmD, "Trail crew");
            await settle();
            expect(h.counts.bootstraps).toBe(before + 1);
            expect(h.shell.state.connection.cause).toBe("ok");

            h.bootstrap.value = new TypeError("Failed to fetch");
            await h.shell.rooms.rename(dmD, "Trail crew");
            await settle();
            expect(h.counts.bootstraps).toBe(before + 2);
            expect(h.shell.state.connection).toEqual({ cause: "offline", isFirstLoad: false, isTrying: false });
        });

        test("a door that answered with a fault is the place's own, and starts no check", async () => {
            const h = await startedLive({
                renameConversation: async () => ({ code: "door.unavailable", message: null, isPending: false, personAliasGuid: null }) as never
            });
            const before = h.counts.bootstraps;

            await h.shell.rooms.rename(dmD, "Trail crew");
            await settle();

            expect(h.counts.bootstraps).toBe(before);
            expect(h.shell.rooms.renameOf(dmD)).toEqual({ kind: "failed" });
        });

        // Rock pushes a pending name on after its door answers; until the platform's own signal for
        // the room, a reload for anything else reads the old name, which must not replace the new.
        test("a pending name stays through another reload until the platform's signal for the room", async () => {
            const h = await startedLive({
                renameConversation: async () => ({ code: "ok", message: null, isPending: true, personAliasGuid: person }) as never
            });
            await h.shell.rooms.rename(dmD, "Trail crew");
            await settle();
            expect(rowOf(h, dmD)?.title).toBe("Trail crew");
            const reads = h.counts.bootstraps;

            // the platform's rows, read before it has the name
            h.bootstrap.value = snapshot();
            askReload(h);
            await settle();
            expect(h.counts.bootstraps).toBe(reads + 1);
            expect(rowOf(h, dmD)?.title).toBe("Trail crew");

            const renamed = snapshot();
            renamed.channels = renamed.channels.map(row => row.channel_id === dmD ? { ...row, name: "Hike crew", title: "Hike crew" } : row);
            h.bootstrap.value = renamed;
            personal(h, "channel.updated", { channel_id: dmD, id: "5e0000f9-0000-4000-8000-000000000000" });
            await settle();
            expect(rowOf(h, dmD)?.title).toBe("Hike crew");
        });

        describe("the room and its members", () => {
            const leader = { person_alias_guid: person, nick_name: "Jamie", last_name: "Ellis", avatar_url: null, is_leader: true, details: null, can_message: false };
            const ben = { ...leader, person_alias_guid: "ben", nick_name: "Ben", is_leader: false, can_message: true };
            const guest = { ...ben, person_alias_guid: anna, nick_name: "Anna" };

            function answerRoom(h: ReturnType<typeof build>, withAnna: boolean): void {
                const faces = withAnna ? [guest, ben] : [ben];
                h.channelFacts[channelA] = memberFacts(channelA, { member_count: faces.length + 1, leaders: [leader], faces });
                h.listAnswers.chat_list_members = { members: [leader, ...faces] };
            }

            function expectRoom(frame: Frame, withAnna: boolean): void {
                const names = withAnna ? ["Anna", "Ben"] : ["Ben"];
                const count = names.length + 1;
                // Header and Channel details share activeFacts. The panel subtitle and Add people
                // receive their totals separately, even when the dialog is closed.
                const facts = frame.rooms.activeFacts.value;
                expect(facts?.member_count).toBe(count);
                expect(facts?.faces?.map(p => p.nick_name)).toEqual(names);
                expect(facts?.leaders.map(p => p.nick_name)).toEqual(["Jamie"]);
                expect(frame.membersView.value.memberCount).toBe(count);
                expect(frame.addView.value.memberCount).toBe(count);
                expect(frame.membersView.value.members.map(p => p.nick_name)).toEqual(["Jamie", ...names]);
            }

            test("Add and Remove refresh the count and faces wherever the room is shown", async () => {
                const door = async () => ({ code: "ok", isPending: false });
                const h = await startedLive({ addMembers: door, removeMember: door });
                const { host, frame } = mountFrame(h);
                const members = h.shell.members;
                answerRoom(h, false);
                await h.shell.rooms.channelOpened(channelA);
                const before = h.channelReads.length;
                await members.open(channelA);
                await settle();
                expectRoom(frame, false);

                answerRoom(h, true);
                members.openAdd();
                await members.add([guest]);
                await settle();
                expectRoom(frame, true);

                answerRoom(h, false);
                members.askRemove(anna);
                await members.remove();
                await settle();
                expectRoom(frame, false);
                expect(h.channelReads.slice(before)).toEqual([channelA, channelA, channelA]);
                expect(h.listCalls.filter(c => c.name === "chat_list_members")).toHaveLength(2);
                host.unmount();
            });

            test("reopening Members after another leader's change replaces the whole view even if the previous facts arrive last", async () => {
                const h = await startedLive();
                const { host, frame } = mountFrame(h);
                const members = h.shell.members;
                answerRoom(h, false);
                const old = h.channelFacts[channelA];
                const facts = h.heldFacts[channelA] = deferred<Response>();
                await members.open(channelA);
                members.close();
                delete h.heldFacts[channelA];

                answerRoom(h, true);
                await members.open(channelA);
                await settle();
                facts.resolve(fakeResponse(200, old));
                await settle();
                expectRoom(frame, true);
                host.unmount();
            });
        });

        test("the members panel asks Rock's doors: its rights on open, and a remove of someone on the roster", async () => {
            const doorCalls: unknown[][] = [];
            const h = await startedLive({
                isChatAdministrator: true,
                getMemberRights: async channelId => {
                    doorCalls.push(["rights", channelId]);
                    return { canManageMembers: true, canRename: false, lastLeaderPersonAliasGuid: null };
                },
                removeMember: async (channelId, personAliasGuid, replacement) => {
                    doorCalls.push(["remove", channelId, personAliasGuid, replacement]);
                    return { code: "ok", message: null, isPending: false };
                }
            });

            void h.shell.members.open(channelA);
            await settle();
            expect(h.shell.members.state.canManageMembers).toBe(true);
            expect(h.shell.members.state.isChatAdministrator).toBe(true);

            h.shell.members.state.rows = [{ person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null, is_leader: false, details: null, can_message: true }];
            h.shell.members.askRemove(anna);
            await h.shell.members.remove();

            expect(doorCalls).toEqual([["rights", channelA], ["remove", channelA, anna, null]]);
            expect(h.shell.members.state.rows).toEqual([]);
        });

        // Rock answers a room the person may no longer know of as one that does not exist, in a
        // channel's words since it says nothing of the room; here, a group conversation the person
        // was taken out of while its panel was open.
        test("a door's not found in a conversation is said in a conversation's words, and a stale remove's row leaves once read", async () => {
            const notFound = { code: "door.not_found", message: "That channel could not be found.", isPending: false } as never;
            const h = await startedLive({
                getMemberRights: async () => ({ canManageMembers: true, canRename: true, lastLeaderPersonAliasGuid: null }),
                removeMember: async () => notFound,
                addMembers: async () => notFound,
                leaveChannel: async () => notFound
            });
            const annaRow = { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null, is_leader: false, details: null, can_message: true };

            void h.shell.members.open(dmD);
            await settle();
            h.shell.members.state.rows = [annaRow];
            h.shell.members.askRemove(anna);
            await h.shell.members.remove();
            expect(h.shell.members.state.removals[anna]).toEqual({ kind: "refused", text: "That conversation could not be found.", isStale: true });
            h.shell.members.dismissRemoval(anna);
            expect(h.shell.members.state.rows).toEqual([]);

            h.shell.members.openAdd();
            await h.shell.members.add([annaRow as never]);
            expect(h.shell.members.state.adding.refusal).toEqual({ text: "That conversation could not be found.", personAliasGuid: null });

            await h.shell.rooms.leave(dmD);
            expect(h.shell.rooms.leaveOf(dmD)).toEqual({ kind: "refused", text: "That conversation could not be found." });

            // a channel keeps a channel's words
            await h.shell.rooms.leave(channelA);
            expect(h.shell.rooms.leaveOf(channelA)).toEqual({ kind: "refused", text: "That channel could not be found." });
        });

        // A person the door could not find names that person; it says nothing of the room, so its
        // words stand and the row it was asked about stays.
        test("a person not found in a conversation keeps the door's own words and leaves no row stale", async () => {
            const h = await startedLive({
                getMemberRights: async () => ({ canManageMembers: true, canRename: true, lastLeaderPersonAliasGuid: null }),
                removeMember: async () => ({ code: "door.not_found", message: "That person could not be found.", isPending: false, personAliasGuid: anna }) as never,
                addMembers: async () => ({ code: "door.not_found", message: "One of the people chosen could not be found.", isPending: false, personAliasGuid: anna }) as never
            });
            const annaRow = { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null, is_leader: false, details: null, can_message: true };

            void h.shell.members.open(dmD);
            await settle();
            h.shell.members.state.rows = [annaRow];
            h.shell.members.askRemove(anna);
            await h.shell.members.remove();
            expect(h.shell.members.state.removals[anna]).toEqual({ kind: "refused", text: "That person could not be found.", isStale: false });
            h.shell.members.dismissRemoval(anna);
            expect(h.shell.members.state.rows).toEqual([annaRow]);

            h.shell.members.openAdd();
            await h.shell.members.add([annaRow as never]);
            expect(h.shell.members.state.adding.refusal?.text).toMatch(/^One of the people chosen could not be found\./);
        });

        test("without the doors, Leave and Rename are refused with a sentence and nothing else changes", async () => {
            const h = await startedLive();

            await h.shell.rooms.leave(channelA);
            await h.shell.rooms.rename(dmD, "Trail crew");

            expect(h.shell.rooms.leaveOf(channelA)).toEqual({ kind: "refused", text: expect.any(String) });
            expect(h.shell.rooms.renameOf(dmD)).toEqual({ kind: "refused", text: expect.any(String) });
            expect(h.shell.state.activeChannelId).toBe(channelA);
        });
    });

    // Rock's door makes the group and awaits the immediate sync, whose membership signal reloads
    // the sidebar before the door answers; the platform lists a direct message only once a message
    // is written in it, so that reload leaves it out. The first message is posted after, and its
    // dm.preview reaches every member's topic, the sender's own included.
    describe("a direct message the person starts", () => {
        const created = "d0000010-0000-4000-8000-000000000000";
        const ben = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Bo", last_name: "Picked", avatar_url: null };

        test("is open on a stand-in titled as the draft was, and listed once, at the top, as its first message posts", async () => {
            let door!: (result: DoorResult) => void;
            const h = await startedLive({ startDirectMessage: () => new Promise<DoorResult>(resolve => door = resolve) });
            h.channelFacts[created] = memberFacts(created, { name: null, channel_type: "dm", group_type_name: null, member_count: 2, people: [{ ...ben, details: null }] });
            const listed = (): string[] => h.shell.channels.listed.map(r => r.channel_id);
            const orders: string[][] = [];

            h.shell.directMessages.begin([ben]);
            await settle();
            const sending = h.shell.directMessages.sendFirst("hello");
            await settle();

            personal(h, "membership.changed", { channel_id: created, id: "5e0000d1-0000-4000-8000-000000000000" });
            await settle();
            orders.push(listed());

            door({ code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null });
            await settle();
            // the room opens, on its stand-in, once its first page is read
            expect(h.shell.state.activeChannelId).toBe(channelA);
            answerHistory(h, created, 0);
            await settle();
            expect(h.shell.state.activeChannelId).toBe(created);
            expect(h.shell.channels.rows.find(r => r.channel_id === created)).toEqual(expect.objectContaining({ title: "Bo Picked", room_kind: "person" }));
            answerHistory(h, created, 0);
            await sending;
            await settle();
            orders.push(listed());
            expect(h.shell.channels.rows.find(r => r.channel_id === created)).toEqual(expect.objectContaining({ title: "Bo Picked", room_kind: "person", max_length: 4000 }));

            // written in now, so the platform lists it, with what the stand-in could not know
            const rows = snapshot();
            const row = { ...rows.channels.find(r => r.channel_id === dmD)!, channel_id: created, title: "Bo Picked", room_kind: "person", notify_mode: "all", last_message_id: 901, last_message_at: "2026-10-19T10:00:00Z" };
            h.bootstrap.value = { ...rows, channels: [row, ...rows.channels] };
            personal(h, "dm.preview", {
                channel_id: created, message_id: 901, preview: "hello", sent_at: "2026-10-19T10:00:00Z", sender: { nick_name: "Ada", last_name: "Member" },
                is_own: true, posted_by_rock: false, preview_line: "You: hello", id: "5e0000d2-0000-4000-8000-000000000000"
            });
            await settle();
            orders.push(listed());
            expect(h.shell.channels.rowOf(created)?.notify_mode).toBe("all");

            expect(h.sent.map(s => s.channelId)).toEqual([created]);
            expect(h.shell.state.activeChannelId).toBe(created);
            // not listed while nothing is written in it, then listed first, never drawn low and moved
            expect(orders.map(order => order.indexOf(created))).toEqual([-1, -1, 0]);
            expect(orders.map(order => order.length)).toEqual([4, 4, 5]);
        });
    });
});

// The person's settings ride the shell: the bootstrap's me is where the settings start, a room's
// star, hide and notify mode and the reaction switch go to chat_set_prefs through the one call
// path, the two privacy switches go to Rock's SavePersonSetting door, and stopping the shell stops
// them.
describe("settings", () => {
    async function startedWith(bootstrap: unknown, options: Parameters<typeof build>[0] = {}): Promise<ReturnType<typeof build>> {
        const h = build(options);
        h.bootstrap.value = bootstrap;
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        return h;
    }

    test("a settings-only refresh carries read only independently of the unchanged posting row", async () => {
        const row = { channel_id: channelA, channel_type: "shared", is_member: true, can_post: true, can_post_code: null, can_post_reason: null };
        const h = await startedWith({ channels: [row], me: { unread_mentions: [] } });
        const refresh = deferred<void>();
        h.heldExchange.value = refresh;
        h.exchangeSettings.value = { limits: platformLimits, service: { state: "read_only", banner: "Chat is read only until 9." } };

        personal(h, "session.recheck", {});
        await settle();
        expect(h.shell.state.isComposerOpen).toBe(true);
        refresh.resolve();
        await settle();

        expect(h.shell.channels.rows[0]).toMatchObject({ can_post: true, can_post_code: null, can_post_reason: null });
        expect(h.shell.state).toMatchObject({
            isComposerOpen: false,
            service: { state: "read_only", banner: "Chat is read only until 9." }
        });
    });

    test("online status shows on the page as each exchange says it, so the sidebar's foot sets it only while it is on", async () => {
        const h = build();
        h.exchangeSettings.value = { limits: platformLimits, flags: { online: true } };
        h.bootstrap.value = { channels: [], me: { unread_mentions: [] } };
        expect(h.shell.state.isStatusShown).toBe(false);
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        expect(h.shell.state.isStatusShown).toBe(true);

        h.exchangeSettings.value = { limits: platformLimits, flags: { online: false } };
        personal(h, "session.recheck", {});
        await settle();
        await settle();
        expect(h.shell.state.isStatusShown).toBe(false);
    });

    test("the church's missed chat email switch shows on the page as each exchange says it, so Chat settings greys her own while it is off", async () => {
        const h = build();
        h.exchangeSettings.value = { limits: platformLimits, flags: { missed_email: true } };
        h.bootstrap.value = { channels: [], me: { unread_mentions: [] } };
        expect(h.shell.state.isChurchEmailOn).toBe(false);
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        expect(h.shell.state.isChurchEmailOn).toBe(true);

        h.exchangeSettings.value = { limits: platformLimits, flags: { missed_email: false } };
        personal(h, "session.recheck", {});
        await settle();
        await settle();
        expect(h.shell.state.isChurchEmailOn).toBe(false);
    });

    // The sidebar's foot has two shapes, the face that sets a status or none, so a reload draws
    // the one the person's last load ended on from the first paint, rather than moving when the
    // platform answers; a sign-out since forgets it.
    test("a reload draws the sidebar foot's online status as the last load left it, before the platform answers, and forgets it after a sign-out", async () => {
        let isMarkSet = true;
        const signInMark = () => isMarkSet ? { owner: person, kept: true } : null;
        const first = build({ signInMark });
        first.exchangeSettings.value = { limits: platformLimits, flags: { online: true } };
        first.bootstrap.value = { channels: [], me: { unread_mentions: [] } };
        const starting = first.shell.start();
        await settle();
        answerHistory(first, channelA, 10);
        await starting;
        await settle();
        expect(first.shell.state.isStatusShown).toBe(true);

        const reload = build({ signInMark, stored: { ...first.stored } });
        expect(reload.shell.state.isStatusShown).toBe(true);

        // another person on this browser reads nothing of hers
        expect(build({ signInMark, stored: { ...first.stored }, personAliasGuid: "b0000002-0000-4000-8000-000000000000" }).shell.state.isStatusShown).toBe(false);

        isMarkSet = false;
        expect(build({ signInMark, stored: { ...first.stored } }).shell.state.isStatusShown).toBe(false);
    });

    // The foot's face is the person's own status, so a reload draws it from the first paint too:
    // the switch from the foot's remembered shape, and her Busy or Appear offline from what her
    // last load's settings held, until her settings are read again. A sign-out since forgets it.
    test("a reload draws her own face with the status her last load's settings held, before the platform answers, and forgets it after a sign-out", async () => {
        let isMarkSet = true;
        const signInMark = () => isMarkSet ? { owner: person, kept: true } : null;
        const busyUntil = new Date(Date.now() + 2 * 3_600_000).toISOString();
        const first = build({ signInMark });
        first.exchangeSettings.value = { limits: platformLimits, flags: { online: true } };
        first.bootstrap.value = { channels: [], me: { unread_mentions: [], busy_until: busyUntil, appear_offline: false } };
        const starting = first.shell.start();
        await settle();
        answerHistory(first, channelA, 10);
        await starting;
        await settle();
        expect(first.shell.presence.status.statusOf(person)?.state).toBe("busy");

        const reload = build({ signInMark, stored: { ...first.stored } });
        expect(reload.shell.prefs.shownStatus()).toEqual({ busy_until: busyUntil, appear_offline: false });
        expect(reload.shell.presence.status.statusOf(person)?.state).toBe("busy");

        // another person on this browser draws nothing of hers
        const other = "b0000002-0000-4000-8000-000000000000";
        expect(build({ signInMark, stored: { ...first.stored }, personAliasGuid: other }).shell.presence.status.statusOf(other)).toBeNull();

        isMarkSet = false;
        expect(build({ signInMark, stored: { ...first.stored } }).shell.presence.status.statusOf(person)).toBeNull();
    });

    test("a reload whose last load's settings held Automatic draws her own face Online before the platform answers", async () => {
        const signInMark = () => ({ owner: person, kept: true });
        const first = build({ signInMark });
        first.exchangeSettings.value = { limits: platformLimits, flags: { online: true } };
        first.bootstrap.value = { channels: [], me: { unread_mentions: [] } };
        const starting = first.shell.start();
        await settle();
        answerHistory(first, channelA, 10);
        await starting;
        await settle();

        const reload = build({ signInMark, stored: { ...first.stored } });
        expect(reload.shell.presence.status.statusOf(person)?.state).toBe("online");
    });

    // The first load's loading rows are drawn before the bootstrap's me says her density, so the
    // device keeps a copy of it beside the foot's: a reload draws them at the density her last
    // load held, a choice she makes is kept as she makes it, and a sign-out since forgets it.
    test("a reload draws the list at the density her last load held, before the platform answers, and forgets it after a sign-out", async () => {
        let isMarkSet = true;
        const signInMark = () => isMarkSet ? { owner: person, kept: true } : null;
        const first = build({ signInMark });
        expect(first.shell.prefs.state.sidebar.sidebar_density).toBe("comfortable");
        first.bootstrap.value = { channels: [], me: { unread_mentions: [], sidebar_density: "compact" } };
        const starting = first.shell.start();
        await settle();
        answerHistory(first, channelA, 10);
        await starting;
        await settle();

        const reload = build({ signInMark, stored: { ...first.stored } });
        expect(reload.shell.prefs.state.sidebar.sidebar_density).toBe("compact");

        // her own choice is kept as it shows
        void reload.shell.prefs.setSidebarChoice("sidebar_density", "comfortable");
        expect(build({ signInMark, stored: { ...reload.stored } }).shell.prefs.state.sidebar.sidebar_density).toBe("comfortable");

        // another person on this browser reads nothing of hers
        expect(build({ signInMark, stored: { ...first.stored }, personAliasGuid: "b0000002-0000-4000-8000-000000000000" }).shell.prefs.state.sidebar.sidebar_density).toBe("comfortable");

        isMarkSet = false;
        expect(build({ signInMark, stored: { ...first.stored } }).shell.prefs.state.sidebar.sidebar_density).toBe("comfortable");
    });

    // A shared computer keeps nothing of the last person's rooms: a sign-out since deletes every
    // remembered room on the device, and another person signing in deletes every one not theirs,
    // when the drafts delete theirs and by the same mark.
    test("a sign-out, or another person signing in, deletes the remembered rooms from the device as it deletes the drafts", () => {
        const other = "b0000002-0000-4000-8000-000000000000";
        const own = rememberedChannelKey(tenant, person);
        const theirs = rememberedChannelKey(tenant, other);
        const left = (): Record<string, string> => ({
            [own]: channelA, [`${own}:kind`]: "direct", [`${own}:online`]: "on",
            [theirs]: channelB, [`${theirs}:kind`]: "channel", [`${theirs}:online`]: "on"
        });
        let isMarkSet = true;
        const signInMark = () => isMarkSet ? { owner: person, kept: true } : null;

        const kept = build({ signInMark, stored: left() });
        expect(Object.keys(kept.stored).sort()).toEqual([own, `${own}:kind`, `${own}:online`].sort());

        isMarkSet = false;
        const signedOut = build({ signInMark, stored: left() });
        expect(Object.keys(signedOut.stored)).toEqual([]);
    });

    test("the bootstrap's me is where the person's own switches start", async () => {
        const h = await startedWith({ channels: [], me: { show_profile_details: false, is_open_dm_allowed: true, reaction_push: false, unread_mentions: [] } });

        expect(h.shell.prefs.state.me).toEqual({ show_profile_details: false, is_open_dm_allowed: true, reaction_push: false, busy_until: null, appear_offline: false });
    });

    test("a room's notify mode is one chat_set_prefs call with the room and the patch", async () => {
        // the room in the sidebar, as the bootstrap lists it, where its mode shows
        const row = {
            channel_id: channelB, name: "Room", icon_url: null, channel_type: "shared", is_public: false, always_shown: false, is_member: true,
            is_favorite: false, notify_mode: "all", is_leader: false, can_mention_all: false, last_message_id: 10,
            last_message_at: "2026-10-19T09:00:00Z", last_message_type: "text", last_sender_nick_name: "Ada", last_sender_last_name: "Member",
            last_sender_listed: true, last_message_preview: "old", last_message_is_own: false, last_message_posted_by_rock: false, read_cursor: 10,
            is_unread: false, mention_count: 0, all_mention_count: 0, can_mention: true, dm_people: null, dm_other_count: null,
            room_kind: "channel", title: "Room", preview_line: ""
        };
        const h = await startedWith({ channels: [row], me: { unread_mentions: [] } });
        h.prefsAnswer.value = { status: 200, body: { channel: { channel_id: channelB, is_favorite: false, hidden: false, notify_mode: "silent", notify_mode_effective: "silent" }, me: {} } };

        await h.shell.prefs.setNotifyMode(channelB, "silent", false);

        expect(h.prefsCalls).toEqual([{ p_channel_id: channelB, p_changes: { notify_mode: "silent" } }]);
    });

    test("the open room at Off counts nothing while a panel covers it, where the same room at All messages counts", async () => {
        const h = await startedWith({
            channels: [{ channel_id: channelC, is_member: true, room_kind: "person", notify_mode: "silent", last_message_id: 12, read_cursor: 10, is_unread: true, mention_count: 0, all_mention_count: 0 }],
            me: { unread_mentions: [] }
        });
        h.shell.state.activeChannelId = channelC;
        h.shell.state.hiddenPanes.conversation = true;
        expect(h.shell.appBadge()).toBe(0);

        h.shell.channels.applyPrefs(channelC, { notify_mode: "all" });
        expect(h.shell.appBadge()).toBe(1);

        h.shell.state.hiddenPanes.conversation = false;
        expect(h.shell.appBadge()).toBe(0);
    });

    test("a room set to Off leaves the app icon's number at once and comes back at once, with its unread mark and mention badge as they were", async () => {
        const waiting = { is_member: true, notify_mode: "all", last_message_id: 12, read_cursor: 10, is_unread: true, all_mention_count: 0 };
        const h = await startedWith({
            channels: [
                { ...waiting, channel_id: channelA, room_kind: "channel", is_unread: false, mention_count: 0 },
                { ...waiting, channel_id: channelB, room_kind: "channel", mention_count: 2 },
                { ...waiting, channel_id: channelC, room_kind: "person", mention_count: 0 }
            ],
            me: { unread_mentions: [] }
        });
        const marksOf = (id: string): unknown[] => {
            const row = h.shell.channels.rowOf(id);
            return [row?.is_unread, row?.mention_count];
        };
        expect(h.shell.appBadge()).toBe(3);

        // Read before the save is answered: the number follows the choice, not the answer.
        for (const [id, left] of [[channelB, 1], [channelC, 2]] as const) {
            const before = marksOf(id);
            h.prefsAnswer.value = { status: 200, body: { channel: { channel_id: id, notify_mode: "silent", notify_mode_effective: "silent" }, me: {} } };
            const off = h.shell.prefs.setNotifyMode(id, "silent", false);
            expect(h.shell.appBadge()).toBe(left);
            expect(marksOf(id)).toEqual(before);
            await off;
            expect(h.shell.appBadge()).toBe(left);

            h.prefsAnswer.value = { status: 200, body: { channel: { channel_id: id, notify_mode: "mentions", notify_mode_effective: "mentions" }, me: {} } };
            const back = h.shell.prefs.setNotifyMode(id, "mentions", false);
            expect(h.shell.appBadge()).toBe(3);
            await back;
            expect(h.shell.appBadge()).toBe(3);
        }
    });

    test("a room hidden from the list counts nothing on the app icon, and counts again once it is shown", async () => {
        const h = await startedWith({
            channels: [{ channel_id: channelC, is_member: true, room_kind: "person", notify_mode: "all", last_message_id: 12, read_cursor: 10, is_unread: true, mention_count: 0, all_mention_count: 0 }],
            me: { unread_mentions: [] }
        });
        expect(h.shell.appBadge()).toBe(1);

        h.shell.channels.applyPrefs(channelC, { hidden: true });
        expect(h.shell.appBadge()).toBe(0);

        h.shell.channels.applyPrefs(channelC, { hidden: false });
        expect(h.shell.appBadge()).toBe(1);
    });

    test("a list read between a hide and an unhide leaves the room in the list, and the list is read once more", async () => {
        const row = (id: string): Record<string, unknown> => ({ channel_id: id, is_member: true, room_kind: "channel", title: "Room", notify_mode: "all", last_message_id: 12, read_cursor: 12, is_unread: false, mention_count: 0, all_mention_count: 0 });
        const h = await startedWith({ channels: [row(channelA), row(channelB)], me: { unread_mentions: [] } });
        h.shell.channels.setActive(channelB);
        h.prefsAnswer.value = { status: 200, body: { channel: { channel_id: channelB, is_favorite: false, hidden: true }, me: {} } };
        await h.shell.prefs.setHidden(channelB, true);
        h.heldBootstraps.value = [];
        personal(h, "membership.changed", { channel_id: channelC, id: "5e0000c1-0000-4000-8000-000000000000" });
        await settle();
        expect(h.heldBootstraps.value).toHaveLength(1);

        h.prefsAnswer.value = { status: 200, body: { channel: { channel_id: channelB, is_favorite: false, hidden: false }, me: {} } };
        await h.shell.prefs.setHidden(channelB, false);
        h.heldBootstraps.value[0].resolve(fakeResponse(200, { channels: [row(channelA)], me: { unread_mentions: [] } }));
        await settle();

        expect(h.shell.channels.listed.map(one => one.channel_id).sort()).toEqual([channelA, channelB].sort());
        expect(h.heldBootstraps.value).toHaveLength(2);
        h.heldBootstraps.value[1].resolve(fakeResponse(200, { channels: [row(channelA), row(channelB)], me: { unread_mentions: [] } }));
        await settle();
        expect(h.shell.channels.listed).toHaveLength(2);
        expect(h.heldBootstraps.value).toHaveLength(2);
    });

    test("a room hidden from the list is not offered to forward to, though its row is still held", async () => {
        const h = await startedWith({
            channels: [channelA, channelB].map(id => ({ channel_id: id, is_member: true, room_kind: "channel", is_public: true, name: "Greeters", title: "Greeters", notify_mode: "all", last_message_id: 12, read_cursor: 12, is_unread: false, mention_count: 0, all_mention_count: 0 })),
            me: { unread_mentions: [] }
        });
        h.shell.channels.applyPrefs(channelB, { hidden: true });

        h.shell.forwards.ask(channelB, page(10).messages[0]);
        h.shell.forwards.setQuery("Greet");

        expect(h.shell.forwards.roomResults().map(room => room.channel_id)).toEqual([channelA]);
    });

    test("the reaction switch is chat_set_prefs with no room", async () => {
        const h = await startedWith({ channels: [], me: { show_profile_details: true, is_open_dm_allowed: false, reaction_push: true, unread_mentions: [] } });

        await h.shell.prefs.setReactionPush(false);

        expect(h.prefsCalls).toEqual([{ p_channel_id: null, p_changes: { reaction_push: false } }]);
    });

    test("a privacy switch goes to Rock's door, not the platform", async () => {
        const doorCalls: Array<[string, boolean]> = [];
        const h = await started({
            savePersonSetting: async (setting, value) => {
                doorCalls.push([setting, value]);
                return { code: "ok", isPending: false, message: null };
            }
        });

        await h.shell.prefs.setPersonSetting("profile_details", false);

        expect(doorCalls).toEqual([["profile_details", false]]);
        expect(h.prefsCalls).toEqual([]);
    });

    test("somebody who hides their profile details keeps their own badge beside their name", async () => {
        const h = build({ savePersonSetting: async () => ({ code: "ok", isPending: false, message: null }) });
        const other = "a0000008-0000-4000-8000-000000000000";
        h.bootstrap.value = {
            channels: [],
            badges: [{ badge_key: "key", name: "Staff", sort_order: 0, icon_css: null, bg_color: null, fg_color: null }],
            me: { show_profile_details: true, is_open_dm_allowed: false, reaction_push: true, unread_mentions: [] }
        };
        h.listAnswers.chat_name_badges = { [person]: ["key"], [other]: ["key"] };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        h.topics.find(t => t.topic.endsWith(":badges"))?.status?.("SUBSCRIBED");
        h.shell.nameBadges.register(person);
        h.shell.nameBadges.register(other);
        await settle();
        expect(h.shell.nameBadges.of(person)).toHaveLength(1);

        await h.shell.prefs.setPersonSetting("profile_details", false);

        expect(h.shell.nameBadges.of(person)).toHaveLength(1);
        expect(h.shell.nameBadges.of(other)).toHaveLength(1);
        await h.shell.stop();
    });

    test.each(["other owner", "signed out", "temporary", "unchanged"])("a restored page reads the live sign-in before showing a draft (%s)", async path => {
        let mark: { owner: string, kept: boolean } | null = { owner: person, kept: true };
        const h = build({ signInMark: () => mark });
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        h.shell.drafts.write(channelA, "private");
        h.firePageHide(true);
        if (path === "other owner") {
            mark = { owner: "b0000002-0000-4000-8000-000000000000", kept: true };
        }
        if (path === "signed out") {
            mark = null;
        }
        if (path === "temporary") {
            mark = { owner: person, kept: false };
        }
        h.firePageShow(true);
        expect(h.shell.drafts.of(channelA).text).toBe(mark?.owner === person ? "private" : "");
        expect(h.reloads.count).toBe(path === "unchanged" ? 0 : 1);
        await h.shell.stop();
    });

    test("stopping the shell stops the settings", async () => {
        const h = await started();

        await h.shell.stop();
        await h.shell.prefs.setStarred(channelA, true, false);

        expect(h.prefsCalls).toEqual([]);
    });
});

// A browser's push as the shell is handed it: the permission and the token held by the test, and
// a worker already active. Firebase's values come from the token exchange's settings.
function fakeBrowserPush(permission: { value: string }, token: () => Promise<string> = async () => "fcm-1",
    end: () => Promise<void> = async () => undefined): NonNullable<ShellOptions["push"]> {
    const cookie: { value: string | null } = { value: null };
    const worker = { state: "activated", addEventListener: () => undefined, removeEventListener: () => undefined } as unknown as ServiceWorker;
    return {
        pagePath: "/chat",
        isSignInKept: () => true,
        permission: () => permission.value,
        requestPermission: async () => {
            permission.value = "granted";
            return permission.value;
        },
        registerWorker: async () => ({ installing: null, waiting: null, active: worker }),
        getToken: token,
        isAnotherSignedIn: () => false,
        endAddress: async isDue => {
            if (isDue()) {
                await end();
            }
        },
        writeCookie: value => {
            cookie.value = value;
        },
        readCookie: () => cookie.value
    };
}

const firebaseWeb = { apiKey: "k", projectId: "p", messagingSenderId: "1", appId: "1:1:web:1" };

/** Push settings as the token exchange answers them, with the church's prompt timing. */
function pushSettings(prompt: string): Record<string, unknown> {
    return { web: firebaseWeb, vapid_key: "v", prompt };
}

/**
 * The key a person's choice of push is kept under on this browser: "false" for their yes, as a Turn
 * on has always written it, "true" for their Turn off, and nothing where they never chose.
 */
function pushOffKey(personAliasGuid: string): string {
    return `rock-chat:push-off:${tenant}:${personAliasGuid}`;
}

// Chat settings' browser row reads the shell's push state; a browser with no push at all is not
// set up, and Turn on and Turn off go to push.
describe("the browser row", () => {
    test("a browser with no push at all is not set up", async () => {
        const h = await started();

        expect(h.shell.state.push).toBe("unavailable");
    });

    test("is drawn before a slow first registration settles, never as not set up", async () => {
        const token = deferred<string>();
        const h = build({
            stored: { [pushOffKey(person)]: "false" },
            push: fakeBrowserPush({ value: "granted" }, () => token.promise),
            pushSettings: pushSettings("off")
        });
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await settle();

        // the token is still on its way, so the start has not settled
        expect(h.deviceCalls).toEqual([]);
        expect(h.shell.state.push).toBe("offered");

        token.resolve("fcm-1");
        await starting;
        expect(h.deviceCalls.map(c => c.name)).toEqual(["chat_register_device"]);
        expect(h.shell.state.push).toBe("on");
    });

    test("Turn on with the browser already allowing shows on only once the register settles", async () => {
        const held = deferred<string>();
        const endAddress = jest.fn(async () => undefined);
        const h = await started({
            stored: { [pushOffKey(person)]: "true" },
            push: fakeBrowserPush({ value: "granted" }, () => held.promise, endAddress),
            pushSettings: pushSettings("off")
        });
        expect(h.shell.state.push).toBe("offered");
        expect(endAddress).toHaveBeenCalledTimes(1);

        const turning = h.shell.turnOnPush();
        // busy from the click, before anything settles
        expect(h.shell.state.push).toBe("turning_on");
        await settle();
        expect(h.shell.state.push).toBe("turning_on");

        held.resolve("fcm-1");
        await turning;
        expect(h.shell.state.push).toBe("on");
        expect(h.deviceCalls.map(c => c.name)).toEqual(["chat_register_device"]);
    });

    test("a Turn on takes the header's offer away at the click, and one that fails is told and Off again", async () => {
        // Firebase will not give this browser a token
        const h = await started({
            push: fakeBrowserPush({ value: "granted" }, async () => {
                throw new Error("messaging/permission-blocked");
            }),
            pushSettings: pushSettings("offer")
        });
        expect(h.shell.state.isPushOffered).toBe(true);

        const turning = h.shell.turnOnPush();
        expect(h.shell.state.isPushOffered).toBe(false);
        await turning;

        expect(h.shell.state.errors.map(e => e.code)).toContain("push.register_failed");
        expect(h.shell.state.push).toBe("offered");
    });

    // Nothing is remembered of a letting go: a register whose answer was lost would leave such a
    // memory standing, and the next person's load would skip the letting go it needed.
    test("every load that will not register ends the browser's address, even after an earlier load ended one", async () => {
        const stored: Record<string, string> = {};
        const endAddress = jest.fn(async () => undefined);
        const first = await started({ stored, push: fakeBrowserPush({ value: "granted" }, undefined, endAddress), pushSettings: pushSettings("off") });
        expect(endAddress).toHaveBeenCalledTimes(1);
        first.shell.stop();

        await started({ stored, push: fakeBrowserPush({ value: "granted" }, undefined, endAddress), pushSettings: pushSettings("off") });
        expect(endAddress).toHaveBeenCalledTimes(2);
    });

    test("a choice is kept per church and person, so another person on the browser registers only on their own yes", async () => {
        const stored: Record<string, string> = { [pushOffKey(person)]: "false" };
        const ada = await started({ stored, push: fakeBrowserPush({ value: "granted" }), pushSettings: pushSettings("off") });
        expect(ada.deviceCalls.map(c => c.name)).toEqual(["chat_register_device"]);
        await ada.shell.turnOffPush();
        expect(ada.shell.state.push).toBe("offered");
        ada.shell.stop();

        // Ben said yes on this browser before; Cy never chose here, so that load ends the address
        const ben = "a0000009-0000-4000-8000-000000000000";
        stored[pushOffKey(ben)] = "false";
        const benLoad = await started({ stored, personAliasGuid: ben, push: fakeBrowserPush({ value: "granted" }), pushSettings: pushSettings("off") });
        expect(benLoad.deviceCalls.map(c => c.name)).toEqual(["chat_register_device"]);
        expect(benLoad.shell.state.push).toBe("on");
        benLoad.shell.stop();

        const cy = "a000000e-0000-4000-8000-000000000000";
        const endAddress = jest.fn(async () => undefined);
        const cyLoad = await started({ stored, personAliasGuid: cy, push: fakeBrowserPush({ value: "granted" }, undefined, endAddress), pushSettings: pushSettings("off") });
        expect(endAddress).toHaveBeenCalledTimes(1);
        expect(cyLoad.deviceCalls).toEqual([]);
        expect(cyLoad.shell.state.push).toBe("offered");

        expect(stored[pushOffKey(person)]).toBe("true");
        expect(stored[pushOffKey(cy)]).toBeUndefined();
    });

    test("an unregister the platform refuses, in a browser that cannot end its address, is told, and the browser stays turned off", async () => {
        const push = fakeBrowserPush({ value: "granted" }, undefined, async () => {
            throw new Error("blocked");
        });
        const h = await started({ stored: { [pushOffKey(person)]: "false" }, push, pushSettings: pushSettings("off") });
        h.deviceAnswer.value = { status: 500, body: { code: "rpc.unavailable", message: "x" } };

        await h.shell.turnOffPush();

        expect(h.deviceCalls.map(c => c.name)).toEqual(["chat_register_device", "chat_unregister_device"]);
        expect(h.shell.state.errors.map(e => e.code)).toContain("push.unregister_failed");
        expect(h.shell.state.push).toBe("offered");
    });

    // A desktop app turns push on by itself where no Off is kept, so an Off a full browser could
    // not keep holds for the page, whatever registers again in it, and is told before a reload undoes it.
    test("an Off the browser is too full to keep holds until the page goes, and is told", async () => {
        const full = new Proxy<Record<string, string>>({}, {
            set: () => {
                throw new DOMException("full", "QuotaExceededError");
            }
        });
        const h = await started({ stored: full, push: { ...fakeBrowserPush({ value: "denied" }), desktopDevice: async () => ({ token: "local", id: "device" }) } });
        expect(h.shell.state.push).toBe("on");
        expect(h.shell.state.errors).toEqual([]);

        await h.shell.turnOffPush();

        expect(h.shell.state.push).toBe("off");
        expect(h.deviceCalls.map(c => c.name)).toEqual(["chat_register_device", "chat_unregister_device"]);
        expect(h.shell.state.errors.map(e => e.text)).toEqual(["Couldn't save your notifications choice here, so it lasts until you reload."]);
        await h.shell.stop();
    });
});

// The header offers push unasked as the church's prompt timing says: never with off, from the
// first load with offer, and after the person's first send with after_send. Chat settings offers
// it whatever the timing.
describe("the header's push offer", () => {
    async function withPrompt(prompt: string): Promise<ReturnType<typeof build>> {
        return started({ push: fakeBrowserPush({ value: "default" }), pushSettings: pushSettings(prompt) });
    }

    test("off never offers it, even after a send, while Chat settings still does", async () => {
        const h = await withPrompt("off");
        expect(h.shell.state.isPushOffered).toBe(false);

        await h.shell.send("on my way");
        expect(h.shell.state.isPushOffered).toBe(false);
        expect(h.shell.state.push).toBe("offered");
    });

    test("offer offers it from the first load", async () => {
        const h = await withPrompt("offer");

        expect(h.shell.state.isPushOffered).toBe(true);
    });

    test("after_send offers it only once the person has sent", async () => {
        const h = await withPrompt("after_send");
        expect(h.shell.state.isPushOffered).toBe(false);

        await h.shell.send("on my way");
        expect(h.shell.state.isPushOffered).toBe(true);
    });

    test("a yes at the browser takes the offer away", async () => {
        const h = await withPrompt("offer");

        await h.shell.turnOnPush();

        expect(h.shell.state.isPushOffered).toBe(false);
        expect(h.shell.state.push).toBe("on");
    });
});

// Nobody writes before agreeing to the chat terms. What a page did not know the server refuses, and
// that ends what was begun as any refusal does: the page asks once, and agreeing sends nothing by itself.
const termsRefusal = { status: 403, body: { code: "PT403", message: "rpc.terms_needed", hint: "Agree to the chat terms before you write." } };

/** A church that asks for the terms, and what its server answers to them. */
function asksForTerms(h: ReturnType<typeof build>): void {
    h.listAnswers["chat_get_terms"] = { version: 1, body: "Be kind.", url: "https://example.org/terms", published_on: "2026-12-29" };
    h.listAnswers["chat_accept_terms"] = { terms_needed: false };
}

describe("the chat terms", () => {
    /** Chat for a person the first read says has not agreed, or one this page still thinks has. */
    async function asking(isKnown: boolean, options: Parameters<typeof build>[0] = {}): Promise<ReturnType<typeof build>> {
        const h = build(options);
        h.bootstrap.value = { channels: [], me: isKnown ? { terms_needed: true } : {} };
        asksForTerms(h);
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        return h;
    }

    test("files picked before they agree are asked about once and wait in the tray, where Try again uploads one alone", async () => {
        const h = await asking(true);
        const tray = h.shell.trayOf(channelA);
        tray.add(["a.pdf", "b.pdf"].map(name => new File(["x"], name, { type: "application/pdf" })));
        expect(h.shell.terms.state.isOpen).toBe(true);
        // put off before the files are readied, the question does not come back for them
        h.shell.terms.close();
        await settle();
        expect([h.shell.terms.state.isOpen, tray.files.map(file => [file.name, file.status, file.failure?.besideRetry]), h.begins.length])
            .toEqual([false, [["a.pdf", "failed", "Not uploaded."], ["b.pdf", "failed", "Not uploaded."]], 0]);

        tray.retry(tray.files[0].localId);
        await settle();
        expect([h.shell.terms.state.isOpen, h.begins.length]).toEqual([true, 0]);

        await h.shell.terms.agree();
        await settle();
        expect(h.begins.length).toBe(0);

        tray.retry(tray.files[0].localId);
        await settle();
        expect([tray.files.map(file => file.status), h.begins.length]).toEqual([["uploading", "failed"], 1]);
        await h.shell.stop();
    });

    test("a stopped shell stops the terms: the question closes and nothing opens it again", async () => {
        const h = await asking(true);
        expect(h.shell.terms.asks()).toBe(true);

        await h.shell.stop();
        expect(h.shell.terms.state.isOpen).toBe(false);
        h.shell.terms.read();
        expect(h.shell.terms.state.isOpen).toBe(false);
    });

    test("a refused message stands as Not sent and says why until they agree, which sends nothing; Try again then sends it under its key", async () => {
        const h = await asking(false);
        h.sendRefusals.value = [termsRefusal];
        const sending = h.shell.send("Hello");
        await settle();
        expect(h.shell.terms.state.isOpen).toBe(true);
        const [row] = h.shell.sender.pending(channelA);
        expect(row).toMatchObject({ body: "Hello", status: "failed", errorCode: "rpc.terms_needed", reason: { alone: "Agree to the chat terms before you write." } });
        expect(row.refusal).toBeUndefined();
        // its row says why, so the strip over the box draws nothing
        expect(sendFailure([row])).toMatchObject({ count: 0, reason: null });

        await h.shell.terms.agree();
        await sending;
        await settle();
        expect(h.sent.length).toBe(1);
        expect([row.status, sendFailure([row])]).toMatchObject(["failed", { count: 1, canRetry: true, reason: null }]);

        expect(await h.shell.sender.retryAll([row.localId])).toBe(true);
        expect(h.sent.map(one => one.args.p_client_key)).toEqual([row.localId, row.localId]);
        await h.shell.stop();
    });

    test("the line lost between agreeing and the send keeps the message, and Try again sends it once under its key", async () => {
        const h = await asking(true);
        h.heldSends.value = [];
        expect(h.shell.terms.asks()).toBe(true);
        await settle();
        await h.shell.terms.agree();
        expect(h.shell.terms.asks()).toBe(false);
        const sending = h.shell.send("See you there.");
        await settle();
        h.heldSends.value[0].reject(new TypeError("Failed to fetch"));
        h.heldSends.value = null;
        await sending;
        const [row] = h.shell.sender.pending(channelA);
        expect(row).toMatchObject({ body: "See you there.", status: "failed" });
        expect(sendFailure([row])).toMatchObject({ count: 1, canRetry: true });

        expect(await h.shell.sender.retryAll([row.localId])).toBe(true);
        expect(h.shell.terms.state.isOpen).toBe(false);
        expect(h.sent.map(one => [one.body, one.args.p_client_key])).toEqual([["See you there.", row.localId], ["See you there.", row.localId]]);
        expect(h.shell.sender.hasPending).toBe(false);
        await h.shell.stop();
    });

    test("chat that stops while they are asked closes the question, and nothing is sent", async () => {
        const h = await asking(false);
        h.sendRefusals.value = [termsRefusal];
        const sending = h.shell.send("Hello");
        await settle();
        expect(h.shell.terms.state.isOpen).toBe(true);

        const agreeing = h.shell.terms.agree();
        await h.shell.stop();
        await Promise.all([agreeing, sending]);
        await settle();
        expect([h.shell.terms.state.isOpen, h.sent.length]).toEqual([false, 1]);
    });

    test("agreed to on another device, a refused message stops asking for it at the next read of the list", async () => {
        const h = await asking(false);
        h.sendRefusals.value = [termsRefusal];
        const sending = h.shell.send("Hello");
        await settle();
        h.shell.terms.close();
        await sending;
        h.shell.terms.setNeeded(false);
        expect(sendFailure(h.shell.sender.pending(channelA))).toMatchObject({ count: 1, canRetry: true, reason: null });
        await h.shell.stop();
    });

    test("a refusal that was on its way as they agreed asks nothing more", async () => {
        const h = await asking(false);
        const held = deferred<Response>();
        h.listAnswers["chat_schedule_message"] = () => held.promise;
        h.sendRefusals.value = [termsRefusal];
        h.shell.drafts.write(channelB, "Later");
        h.shell.drafts.setLater(channelB, { sendAt: "2099-01-01T12:00:00.000Z" });
        const scheduling = h.shell.scheduled.schedule(channelB);
        const sending = h.shell.send("Hello");
        await settle();
        await h.shell.terms.agree();
        held.resolve(fakeResponse(termsRefusal.status, termsRefusal.body));
        await settle();
        expect([h.shell.terms.state.isOpen, h.shell.drafts.of(channelB).text, h.shell.scheduled.choice(channelB).error]).toEqual([false, "Later", null]);
        await h.shell.stop();
        await Promise.all([sending, scheduling]);
    });

    test("a refused forward asks once, stops, and keeps everybody it has not reached", async () => {
        const h = await asking(false);
        const rooms = [channelB, channelC, "c000000d-0000-4000-8000-000000000000"];
        h.sendRefusals.value = rooms.map(() => termsRefusal);
        h.shell.forwards.ask(channelA, page(10).messages[0]);
        rooms.forEach((id, i) => h.shell.forwards.chooseRoom({ channel_id: id, room_kind: "channel", name: `Room ${i}`, title: `Room ${i}` } as unknown as RoomPick));
        const forwarding = h.shell.forwards.confirm();
        await settle();
        expect(h.shell.terms.state.isOpen).toBe(true);
        h.shell.terms.close();
        await settle();
        expect([h.shell.terms.state.isOpen, h.sent.length]).toEqual([false, 1]);
        await forwarding;
        expect(h.shell.forwards.state).toMatchObject({ isSending: false, refusal: "Couldn't forward to Room 0: Agree to the chat terms before you write." });
        expect(h.shell.forwards.state.chosenRooms.map(room => room.channel_id)).toEqual(rooms);

        h.sendRefusals.value = [];
        await h.shell.forwards.confirm();
        expect(h.sent.map(one => one.channelId)).toEqual([channelB, ...rooms]);
        expect(h.sent[1].args.p_client_key).toBe(h.sent[0].args.p_client_key);
        await h.shell.stop();
    });

    test("a refused message their AI prepared for somebody new stays, and goes when they send it again", async () => {
        const startDirectMessage = jest.fn(async (): Promise<DoorResult> => ({ code: "ok", channelGuid: channelB, isPending: false, message: null, personAliasGuid: null }));
        const h = await asking(false, { aiState: "allowed", startDirectMessage });
        h.sendRefusals.value = [termsRefusal];
        h.listAnswers["chat_ai_get_message"] = {
            is_on: true,
            waiting: null,
            opened: {
                id: "a1000001-0000-4000-8000-000000000001", app_name: "Claude Code", name: "Lee", person_alias_guid: "a0000009-0000-4000-8000-000000000000",
                audience: { kind: "person" }, prepared_at: "2026-12-21T15:00:00Z", expires_at: null, body: "From my AI"
            }
        };
        const { message } = h.shell.ai;
        const release = (): void => void ((message.state as { isHeld: boolean }).isHeld = false);
        await message.refresh();
        release();
        const sending = message.send("From my AI", () => false);
        while (!h.shell.terms.state.isOpen) {
            await new Promise(resolve => setTimeout(resolve, 0));
        }
        await h.shell.terms.agree();
        await sending;
        await message.refresh();
        expect([h.sent.length, message.state.text, message.state.refusal, message.state.ended]).toEqual([1, "From my AI", null, null]);

        release();
        await message.send("From my AI", () => false);
        expect([startDirectMessage.mock.calls.length, h.sent.length, message.state.opened]).toEqual([1, 2, null]);
        await h.shell.stop();
    });
});

// A place's files are uploaded before its send and handed over with its text, as the ids of their
// uploads; text left blank goes as none, so a message of files alone is stored with no body.
describe("a send with files", () => {
    test.each([undefined, 10])("the box keeps its draft, quote and upload until a row takes them, parent %s", async parent => {
        const h = await started();
        const place = quoteKey(channelA, parent);
        const tray = h.shell.trayOf(channelA, parent);
        tray.add([new File(["x"], "a.pdf", { type: "application/pdf" })]);
        await settle();
        h.uploads[0].respond(200);
        await settle();
        h.shell.drafts.write(place, mentionBody);
        h.shell.drafts.addMention(place, mentionPieces[1]);
        h.shell.drafts.setAlsoSent(place, !!parent);
        h.shell.messageActions.startQuote(place, page(11).messages[0]);
        const problem = new Error("before the row");
        const sent = jest.spyOn(h.shell.motion, "sent").mockImplementationOnce(() => { throw problem; });
        const send = (): Promise<void> => parent ? h.shell.sendReply(parent, mentionBody, true) : h.shell.send(mentionBody);
        await expect(send()).rejects.toBe(problem);
        sent.mockRestore();
        expect(h.shell.sender.pending(channelA)).toEqual([]);
        expect(h.shell.drafts.of(place)).toMatchObject({ text: mentionBody, mentions: [mentionPieces[1]], isAlsoSent: !!parent });
        expect(tray.files.map(f => f.name)).toEqual(["a.pdf"]);
        expect(h.shell.messageActions.state.quotes[place]).toBeDefined();

        h.heldSends.value = [];
        const sending = send();
        expect(h.shell.sender.hasPending).toBe(true);
        expect(h.shell.drafts.of(place)).toMatchObject({ text: "", isAlsoSent: false });
        expect(h.shell.sender.pending(channelA)).toMatchObject([{ body: mentionBody, mentions: [mentionPieces[1]], attachments: [{ name: "a.pdf" }] }]);
        expect(tray.files).toEqual([]);
        await settle();
        h.heldSends.value[0].resolve();
        await sending;
        expect(h.shell.sender.hasPending).toBe(false);
        await h.shell.stop();
    });

    test("takes the conversation's uploaded files with its text, and leaves the tray empty", async () => {
        const h = await started();
        const tray = h.shell.trayOf(channelA);
        tray.add([new File(["x"], "a.pdf", { type: "application/pdf" })]);
        await settle();
        expect(h.begins).toEqual([{ p_channel_id: channelA, p_files: [{ name: "a.pdf", type: "application/pdf", size: 1, width: null, height: null }] }]);
        expect(h.uploads[0].url).toMatch(/^http:\/\/platform\/storage\/v1\/object\/chat-attachments\//);
        h.uploads[0].respond(200);
        await settle();
        const uploadId = h.uploads[0].url.split("/").pop();

        await h.shell.send("");
        await settle();

        expect(h.sent[0].args).toMatchObject({ p_channel_id: channelA, p_body: null, p_attachments: [uploadId] });
        expect(tray.files).toEqual([]);
    });

    test("a reply takes its thread's files, never the conversation's", async () => {
        const h = await started();
        h.shell.trayOf(channelA).add([new File(["x"], "room.pdf", { type: "application/pdf" })]);
        h.shell.trayOf(channelA, 10).add([new File(["x"], "thread.pdf", { type: "application/pdf" })]);
        await settle();
        h.uploads.forEach(upload => upload.respond(200));
        await settle();

        await h.shell.sendReply(10, "see this", false);
        await settle();

        const threadUpload = h.uploads[1].url.split("/").pop();
        expect(h.sent[0].args).toMatchObject({ p_body: "see this", p_attachments: [threadUpload] });
        expect(h.shell.trayOf(channelA).files.map(f => f.name)).toEqual(["room.pdf"]);
    });
    test("a confirmed send lets the bytes kept for it go", async () => {
        const h = await started();
        h.shell.trayOf(channelA).add([new File(["x"], "a.pdf", { type: "application/pdf" })]);
        await settle();
        h.uploads[0].respond(200);
        await settle();
        const [uploadId, key] = [h.uploads[0].url.split("/").pop() as string, h.uploads[0].url.split("/chat-attachments/").pop() as string];

        await h.shell.send("");
        await settle();

        const item = { id: uploadId, key, kind: "file" as const, name: "a.pdf", size: 1, type: "application/pdf", width: null, height: null };
        expect(await h.shell.attachments.reupload(channelA, [item])).toBeNull();
        expect(h.begins).toHaveLength(1);
    });

    test("stopping the shell ends the uploads still going", async () => {
        const h = await started();
        h.shell.trayOf(channelA).add([new File(["x"], "a.pdf", { type: "application/pdf" })]);
        await settle();

        await h.shell.stop();

        expect(h.uploads[0].isAborted).toBe(true);
    });
});

// A GIF staged longer than its token lives is refused as expired. The person's words go back in
// the place's box and the tray says to pick again, with no failed row left to delete.
describe("a send whose GIF expired", () => {
    test("puts the text back in the box, tells the tray to pick again, and leaves no failed row", async () => {
        const h = await started();
        const tray = h.shell.trayOf(channelA);
        tray.stageGif({ slug: "thank-you-dance", title: "Thank you dance", url: "https://static.klipy.com/ii/md/a.mp4", still: "https://static.klipy.com/ii/md/a.jpg", width: 498, height: 280, token: "stale" });
        h.sendRefusals.value = [{ status: 400, body: { code: "P0001", message: "rpc.bad_gif", hint: "That GIF can't be sent. Search again." } }];

        await h.shell.send("yay");
        await settle();

        expect(h.shell.sender.pending(channelA)).toEqual([]);
        expect(h.shell.drafts.of(quoteKey(channelA)).text).toBe("yay");
        expect(tray.gif).toBeNull();
        expect(tray.notice).toContain("Pick it again");
    });

    test("tells no failure news about the row it dropped", async () => {
        const h = await started();
        h.shell.trayOf(channelA).stageGif({ slug: "a", title: "A", url: "https://static.klipy.com/ii/md/a.mp4", still: "https://static.klipy.com/ii/md/a.jpg", width: 498, height: 280, token: "stale" });
        h.sendRefusals.value = [{ status: 400, body: { code: "P0001", message: "rpc.bad_gif", hint: "That GIF can't be sent. Search again." } }];

        await h.shell.send("yay");
        await settle();

        expect(h.shell.sender.lastFailure()).toBeNull();
    });

    test("puts the quote back, so the strip comes back with the text", async () => {
        const h = await started();
        const quoted = page(10).messages[0];
        h.shell.messageActions.startQuote(quoteKey(channelA), quoted);
        h.shell.trayOf(channelA).stageGif({ slug: "a", title: "A", url: "https://static.klipy.com/ii/md/a.mp4", still: "https://static.klipy.com/ii/md/a.jpg", width: 498, height: 280, token: "stale" });
        h.sendRefusals.value = [{ status: 400, body: { code: "P0001", message: "rpc.bad_gif", hint: "That GIF can't be sent. Search again." } }];

        await h.shell.send("yay");
        await settle();

        expect(h.shell.messageActions.state.quotes[quoteKey(channelA)]).toEqual(quoted);
    });

    test.each([["with no quote", null, 10], ["quoting something else", 11, 10], ["while another quote waits in the box", null, 12]])("puts the quote back after another message was sent %s, unless one was chosen since", async (_what, nextQuote, expected) => {
        const h = await started();
        const quote = (id: number): void => h.shell.messageActions.startQuote(quoteKey(channelA), page(id).messages[0]);
        const gif = { slug: "a", title: "A", url: "https://static.klipy.com/ii/md/a.mp4", still: "https://static.klipy.com/ii/md/a.jpg", width: 498, height: 280, token: "stale" };
        quote(10);
        h.shell.trayOf(channelA).stageGif(gif);
        h.heldSends.value = [];
        h.sendRefusals.value = [{ status: 400, body: { code: "P0001", message: "rpc.bad_gif", hint: "That GIF can't be sent. Search again." } }];
        const first = h.shell.send("yay");
        await settle();
        const held = h.heldSends.value[0];
        h.heldSends.value = null;

        if (nextQuote !== null) {
            quote(nextQuote);
        }
        const second = h.shell.send("and hello");
        await settle();
        if (expected === 12) {
            quote(12);
        }
        held.resolve();
        await Promise.all([first, second]);
        await settle();

        expect(h.sent.map(sent => sent.args.p_quoted_message_id)).toEqual([10, nextQuote ?? undefined]);
        expect(h.shell.drafts.of(quoteKey(channelA)).text).toBe("yay");
        expect(h.shell.messageActions.state.quotes[quoteKey(channelA)]?.id).toBe(expected);
    });

    test("puts back a quote deleted while the send was out without its words", async () => {
        const h = await started();
        h.shell.messageActions.startQuote(quoteKey(channelA), page(10).messages[0]);
        h.shell.trayOf(channelA).stageGif({ slug: "a", title: "A", url: "https://static.klipy.com/ii/md/a.mp4", still: "https://static.klipy.com/ii/md/a.jpg", width: 498, height: 280, token: "stale" });
        h.heldSends.value = [];
        h.sendRefusals.value = [{ status: 400, body: { code: "P0001", message: "rpc.bad_gif", hint: "That GIF can't be sent. Search again." } }];
        const first = h.shell.send("yay");
        await settle();
        const held = h.heldSends.value[0];
        h.heldSends.value = null;
        const second = h.shell.send("and hello");
        await settle();
        expect(h.shell.messageActions.state.quotes[quoteKey(channelA)]).toBeUndefined();

        topicOf(h, channelTopic(tenant, channelA)).listeners.broadcast({ event: "message.deleted", payload: { id: 10, channel_id: channelA, rev: 6, deleted_at: "2026-09-23T10:02:00Z" } });
        await settle();
        held.resolve();
        await Promise.all([first, second]);
        await settle();

        const back = h.shell.messageActions.state.quotes[quoteKey(channelA)];
        expect(back).toEqual(expect.objectContaining({ id: 10, deleted_at: "2026-09-23T10:02:00Z" }));
        expect(back.body ?? "").toBe("");
    });

    test("puts a thread reply's quote and its also-send choice back under the thread", async () => {
        const h = await started();
        const quoted = page(10).messages[0];
        h.shell.messageActions.startQuote(quoteKey(channelA, 10), quoted);
        h.shell.trayOf(channelA, 10).stageGif({ slug: "a", title: "A", url: "https://static.klipy.com/ii/md/a.mp4", still: "https://static.klipy.com/ii/md/a.jpg", width: 498, height: 280, token: "stale" });
        h.sendRefusals.value = [{ status: 400, body: { code: "P0001", message: "rpc.bad_gif", hint: "That GIF can't be sent. Search again." } }];

        await (h.shell as unknown as { sendReply: (rootId: number, body: string, isShownInChannel: boolean) => Promise<void> }).sendReply(10, "yay", true);
        await settle();

        expect(h.shell.messageActions.state.quotes[quoteKey(channelA, 10)]).toEqual(quoted);
        expect(h.shell.drafts.of(quoteKey(channelA, 10))).toMatchObject({ text: "yay", isAlsoSent: true });
    });
});

// A message with a word chat does not allow is refused for good, as every such refusal is: it
// stays where it rose as a failed row with the server's sentence and only Delete, with or without
// files. Nothing goes back to the box and the tray says nothing, since the row already says why.
describe("a send with a word chat does not allow", () => {
    const sentence = "This message has a word that isn't allowed in chat.";
    // as the platform answers it on either send route: its code in the message, its sentence in the hint
    const wordRefusal = { status: 400, body: { code: "PT400", message: "rpc.word_not_allowed", details: "the text has a listed word", hint: sentence } };

    test("stays a failed row with the server's sentence, leaves the box and the tray empty, and is told as a failure", async () => {
        const h = await started();
        h.sendRefusals.value = [wordRefusal];

        await h.shell.send("a listed word");
        await settle();

        const [row] = h.shell.sender.pending(channelA);
        expect(row).toMatchObject({ status: "failed", body: "a listed word", refusal: { code: "rpc.word_not_allowed" } });
        expect(row.reason).toEqual({ alone: sentence, besideRetry: sentence, canRetry: false });
        expect(h.shell.drafts.of(quoteKey(channelA)).text).toBe("");
        expect(h.shell.trayOf(channelA).notice).toBeNull();
        expect(h.shell.sender.lastFailure()).toEqual({ localId: row.localId, count: 1, reason: sentence, isRefused: true });
    });

    // The composer's failure strip says a failed send aloud; the shell saying it too would be heard twice.
    test("says nothing to a screen reader itself", async () => {
        const said: Array<{ text: string, politeness?: string }> = [];
        const h = await started({ announce: (text, politeness) => said.push({ text, politeness }) });
        h.sendRefusals.value = [wordRefusal];

        await h.shell.send("a listed word");
        await settle();

        expect(said.map(one => one.text)).not.toContain(sentence);
    });

    test("a thread reply stays a failed reply under its thread, its box, quote and tray left empty", async () => {
        const h = await started();
        const quoted = page(10).messages[0];
        h.shell.messageActions.startQuote(quoteKey(channelA, 10), quoted);
        h.sendRefusals.value = [wordRefusal];

        await (h.shell as unknown as { sendReply: (rootId: number, body: string, isShownInChannel: boolean) => Promise<void> }).sendReply(10, "a listed word", true);
        await settle();

        const [row] = h.shell.sender.pending(channelA);
        expect(row).toMatchObject({ status: "failed", parentId: 10, isShownInChannel: true, refusal: { code: "rpc.word_not_allowed" } });
        expect(h.shell.messageActions.state.quotes[quoteKey(channelA, 10)]).toBeUndefined();
        expect(h.shell.drafts.of(quoteKey(channelA, 10))).toMatchObject({ text: "", isAlsoSent: false });
        expect(h.shell.trayOf(channelA, 10).notice).toBeNull();
    });

    test("with files, stays a failed row that keeps its text and files and can only be deleted", async () => {
        const h = await started();
        h.shell.trayOf(channelA).add([new File(["x"], "a.pdf", { type: "application/pdf" })]);
        await settle();
        h.uploads[0].respond(200);
        await settle();
        h.sendRefusals.value = [wordRefusal];

        await h.shell.send("a listed word");
        await settle();

        const [row] = h.shell.sender.pending(channelA);
        expect(row).toMatchObject({ status: "failed", body: "a listed word", refusal: { code: "rpc.word_not_allowed" } });
        expect(row.attachments?.map(file => file.name)).toEqual(["a.pdf"]);
        expect(row.reason).toEqual({ alone: sentence, besideRetry: sentence, canRetry: false });
        expect(h.shell.drafts.of(quoteKey(channelA)).text).toBe("");
        expect(h.shell.trayOf(channelA).notice).toBeNull();
    });

    test("being slowed after such refusals stays a failed row with Try again", async () => {
        const h = await started();
        h.sendRefusals.value = [{ status: 429, body: { code: "PT429", message: "rpc.rate_limited", details: "42", hint: "You're sending messages too quickly. Wait a moment and try again." } }];

        await h.shell.send("a listed word");
        await settle();

        const [row] = h.shell.sender.pending(channelA);
        expect(row).toMatchObject({ status: "failed", errorCode: "rpc.rate_limited" });
        expect(row.reason?.canRetry).toBe(true);
        expect(h.shell.drafts.of(quoteKey(channelA)).text).toBe("");
    });
});

// A refusal is worded for the kind of room it was met in, and one that closes a room closes its
// composer at once through the row's own posting fields, the ones every sidebar read owns.
describe("a send refused in a conversation", () => {
    const refusal = (code: string, hint: string): { status: number, body: unknown } => ({ status: 403, body: { code: "42501", message: code, hint } });

    /** A direct message row, as far as a send and its composer read it. */
    function dmRow(extra: Record<string, unknown> = {}): SidebarRow {
        return {
            channel_id: channelA, name: null, channel_type: "dm", is_public: false, is_member: true, room_kind: "person", title: "Ben Okafor",
            can_post: true, can_post_code: null, can_post_reason: null, ...extra
        } as unknown as SidebarRow;
    }

    async function startedIn(row: SidebarRow, signInMark?: ShellOptions["signInMark"], announce?: ShellOptions["announce"]): Promise<ReturnType<typeof build>> {
        const h = build({ signInMark, announce });
        h.bootstrap.value = { channels: [row], reactions: [], me: { unread_mentions: [] } };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        topicOf(h, personalTopic(tenant, person)).status?.("SUBSCRIBED");
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        return h;
    }

    const rowOf = (h: ReturnType<typeof build>): SidebarRow => h.shell.channels.rows.find(r => r.channel_id === channelA) as SidebarRow;

    test("a refused edit is announced once as its words return to the draft", async () => {
        const announce = jest.fn();
        const h = await startedIn(memberFacts(channelA) as SidebarRow, undefined, announce);
        const closed = refusal("authz.leaders_only", "Only leaders and chat admins can post here.");
        const message = h.shell.timelines.state(channelA).messages[0];
        h.shell.messageActions.startEdit(channelA, message.id);
        announce.mockClear();
        const pending = h.shell.messageActions.saveEdit("My edit");
        await settle();
        const edit = h.saves.find(s => s.channelId === undefined && s.messageId === message.id);
        edit!.answer.resolve(fakeResponse(closed.status, closed.body));
        await pending;

        expect(h.shell.drafts.of(quoteKey(channelA)).text).toBe("My edit");
        expect(announce.mock.calls).toEqual([["Only leaders and chat admins can post here.", "assertive"]]);
    });

    test.each(["send", "edit"])("a late %s refusal cannot restore a previous sign-in's words", async action => {
        let owner = person;
        const announce = jest.fn();
        const h = await startedIn(memberFacts(channelA) as SidebarRow, () => ({ owner, kept: true }), announce);
        const closed = refusal("authz.leaders_only", "Only leaders and chat admins can post here.");
        const message = h.shell.timelines.state(channelA).messages[0];
        h.sendRefusals.value = [closed];
        h.heldSends.value = [];
        if (action === "edit") {
            h.shell.messageActions.startEdit(channelA, message.id);
        }
        const pending = action === "edit" ? h.shell.messageActions.saveEdit("Private edit") : h.shell.send("Private send");
        await settle();

        announce.mockClear();
        owner = "b0000002-0000-4000-8000-000000000000";
        if (action === "edit") {
            const edit = h.saves.find(s => s.channelId === undefined && s.messageId === message.id);
            edit!.answer.resolve(fakeResponse(closed.status, closed.body));
        }
        else {
            h.heldSends.value[0].resolve();
        }
        await pending;
        await settle();

        expect(announce).not.toHaveBeenCalled();
        expect(h.shell.sender.pending(channelA)).toEqual([]);
        expect(h.shell.drafts.of(quoteKey(channelA)).text).toBe("");
        expect(JSON.stringify(h.stored)).not.toContain("Private");
    });

    test("a leaders-only refusal returns the quote and file and keeps words typed during the send", async () => {
        const h = await startedIn(memberFacts(channelA) as SidebarRow);
        const tray = h.shell.trayOf(channelA);
        tray.add([new File(["x"], "a.pdf", { type: "application/pdf" })]);
        await settle();
        h.uploads[0].respond(200);
        await settle();
        const place = quoteKey(channelA);
        const quoted = page(10).messages[0];
        h.shell.messageActions.startQuote(place, quoted);
        h.sendRefusals.value = [refusal("authz.leaders_only", "Only leaders and chat admins can post here.")];

        const sent = h.shell.send("First words");
        h.shell.drafts.write(place, "New words");
        await sent;
        await settle();

        expect(h.shell.sender.pending(channelA)).toEqual([]);
        expect(h.shell.drafts.of(place).text).toContain("First words");
        expect(h.shell.drafts.of(place).text).toContain("New words");
        expect(h.shell.messageActions.state.quotes[place]).toEqual(quoted);
        expect(tray.files).toMatchObject([{ name: "a.pdf", status: "uploaded" }]);
        expect(h.uploads).toHaveLength(1);
        expect(rowOf(h).can_post_code).toBe("authz.leaders_only");
        tray.add([new File(["y"], "later.pdf", { type: "application/pdf" })]);
        await settle();
        expect(h.begins).toHaveLength(1);
    });

    test("is worded for a conversation by the sidebar row's kind, never channel", async () => {
        const h = await startedIn(dmRow());
        h.sendRefusals.value = [refusal("authz.not_member", "You're not a member of this channel.")];

        await h.shell.send("hello");
        await settle();

        expect(h.shell.sender.pending(channelA)[0].reason?.alone).toBe("You're not in this conversation.");
    });

    test("is worded for a conversation by the room's facts when the sidebar holds no row for it", async () => {
        const h = build();
        h.channelFacts[channelA] = memberFacts(channelA, { channel_type: "dm", room_kind: "group", name: null });
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        h.sendRefusals.value = [refusal("authz.no_mention_all_right", "You can't mention everyone in this channel.")];

        await h.shell.send("hello <@all>");
        await settle();

        expect(h.shell.sender.pending(channelA)[0].reason?.alone).toBe("You can't mention everyone in this conversation.");
    });

    test.each(["allowed", "refused", "retryable"])("New message uncovers the conversation already open behind it when the send is %s", async outcome => {
        const signInMark = () => ({ owner: person, kept: true });
        const h = await startedIn(dmRow(), signInMark);
        answerHistory(h, channelA, 10); // Catch up after joining the live topic.
        await settle();
        const { host, frame } = mountFrame(h);
        // A past search can have left the conversation showing only an older page.
        if (outcome === "retryable") {
            const landing = frame.landInConversation(channelA, 5);
            await settle();
            await holdWindow(h, landing);
            expect(h.shell.timelines.windowOf(channelA)).toBeTruthy();
        }
        h.foundDm.value = channelA;
        void frame.openMainView("newdm", [{ person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Ben", last_name: "Okafor", avatar_url: null }]);
        await settle();
        answerHistory(h, channelA, 10);
        await settle();
        expect(frame.mainView.value).toBe("newdm");
        expect(h.shell.state.hiddenPanes.conversation).toBe(true);

        const reason = "This person isn't available in chat.";
        if (outcome === "refused") {
            h.sendRefusals.value = [refusal("authz.dm_unavailable", reason)];
        }
        else if (outcome === "retryable") {
            h.sendRefusals.value = [{ status: 503, body: { code: "PT503", message: "rpc.unavailable" } }];
        }
        const sending = h.shell.directMessages.sendFirst("Hello Ben");
        await settle();
        answerHistory(h, channelA, 10);
        expect(await sending).toBe(outcome === "allowed");
        await settle();

        expect(h.sent).toMatchObject([{ channelId: channelA, body: "Hello Ben" }]);
        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(frame.mainView.value).toBeNull();
        expect(h.shell.state.hiddenPanes.conversation).toBe(false);
        expect(h.shell.timelines.windowOf(channelA)).toBeNull();
        expect(frame.landingMessageId.value).toBeNull();
        if (outcome === "allowed") {
            expect(h.shell.timelines.state(channelA).messages.map(m => m.body)).toContain("Hello Ben");
        }
        else if (outcome === "refused") {
            expect(h.shell.sender.pending(channelA)).toMatchObject([{ status: "failed", body: "Hello Ben", reason: { alone: "You can't send messages here." } }]);
        }
        host.unmount();
        await h.shell.stop();

        // Either lasts until it goes or is deleted. Only the one that can go is offered again.
        if (outcome !== "allowed") {
            const fresh = await started({ signInMark, stored: h.stored });
            expect(fresh.sent).toHaveLength(0);
            if (outcome === "retryable") {
                expect(fresh.shell.sender.pending(channelA)).toMatchObject([{ status: "failed", body: "Hello Ben", localId: h.sent[0].args.p_client_key }]);
            }
            else {
                expect(fresh.shell.sender.pending(channelA)).toMatchObject([{ status: "failed", body: "Hello Ben", refusal: { code: "authz.dm_unavailable" }, reason: { alone: "You can't send messages here." } }]);
            }
            await fresh.shell.stop();
        }
    });

    test("the other person being unavailable closes the composer at once, in the row's own posting fields", async () => {
        const h = await startedIn(dmRow());
        h.sendRefusals.value = [refusal("authz.dm_unavailable", "This person can't be messaged.")];

        await h.shell.send("hello");
        await settle();

        expect(rowOf(h)).toMatchObject({ can_post: false, can_post_code: "authz.dm_unavailable", can_post_reason: "You can't send messages here." });
        expect(lockedReason(rowOf(h))).toBe("You can't send messages here.");
        expect(h.shell.sender.pending(channelA)[0]).toMatchObject({ status: "failed", refusal: { code: "authz.dm_unavailable" } });
    });

    test("a later sidebar read that says the person may post opens the composer again", async () => {
        const h = await startedIn(dmRow());
        h.sendRefusals.value = [refusal("authz.dm_unavailable", "This person can't be messaged.")];
        await h.shell.send("hello");
        await settle();
        expect(lockedReason(rowOf(h))).not.toBeNull();

        h.bootstrap.value = { channels: [dmRow()], reactions: [], me: { unread_mentions: [] } };
        personal(h, "membership.changed", { channel_id: channelA });
        await settle();

        expect(rowOf(h)).toMatchObject({ can_post: true, can_post_code: null });
        expect(lockedReason(rowOf(h))).toBeNull();
    });

    test("not being a member does not close the composer: a room opened just before Rock's add lands may pass", async () => {
        const h = await startedIn(dmRow());
        h.sendRefusals.value = [refusal("authz.not_member", "You're not a member of this channel.")];

        await h.shell.send("hello");
        await settle();

        expect(rowOf(h).can_post).toBe(true);
        expect(lockedReason(rowOf(h))).toBeNull();
    });
});

// The people the person blocked: the sidebar names their aliases, a room's live events are read
// through them, and a change from any page or device reads again what is on screen.
describe("blocking", () => {
    const sam = "a0000005-0000-4000-8000-000000000000";
    const samRow = { channel_id: channelA, room_kind: "group", title: "Room", is_member: true, last_message_id: 10, last_message_preview: "m10", is_unread: false } as unknown as SidebarRow;

    async function startedBlocking(aliases: string[]): Promise<ReturnType<typeof build>> {
        const h = build();
        h.listAnswers.chat_list_threads = { threads: [], has_more: false };
        h.listAnswers.chat_list_mentions = { mentions: [], has_more: false };
        h.bootstrap.value = { channels: [samRow], me: { blocked_aliases: aliases } };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        while (h.history[channelA]?.length) {
            answerHistory(h, channelA, 10);
            await settle();
        }
        return h;
    }

    /** Sam's words as the room's newest page brings them, each read a new copy of the row. */
    async function readSamsWords(h: ReturnType<typeof build>): Promise<TimelineMessage> {
        const reading = h.shell.timelines.loadNewest(channelA);
        await settle();
        const newest = page(10);
        newest.messages[0] = { ...newest.messages[0], person_alias_guid: sam, sender_nick_name: "Sam", body: "Sam's words" };
        h.history[channelA].shift()!.resolve(fakeResponse(200, newest));
        await reading;
        await settle();
        return h.shell.timelines.state(channelA).messages.find(m => m.id === 10)!;
    }

    // A read puts a new copy in the timeline, so what was opened before it holds one of its own.
    test.each<[string, (h: ReturnType<typeof build>, message: TimelineMessage) => () => unknown]>([
        ["the forward dialog", (h, message) => {
            h.shell.forwards.ask(channelA, message);
            return () => h.shell.forwards.state.message;
        }],
        ["a leader's remove confirm", (h, message) => {
            h.shell.messageActions.askRemove(channelA, message);
            return () => h.shell.messageActions.state.confirmingDelete?.message;
        }],
        ["a quote waiting in a box", (h, message) => {
            h.shell.messageActions.startQuote("box", message);
            return () => h.shell.messageActions.state.quotes["box"];
        }],
        ["a quote taken to a direct message", (h, message) => {
            h.shell.messageActions.startQuote("box", message, crossingOf("reply", h.shell.channels.rowOf(channelA), channelA, message));
            return () => h.shell.messageActions.state.crossings["box"].quoted;
        }]
    ])("a block made on another device withholds the words %s already holds", async (_where, open) => {
        const h = await startedBlocking([]);
        try {
            const held = open(h, await readSamsWords(h));
            expect(held()).toMatchObject({ body: "Sam's words" });
            await readSamsWords(h);

            h.blocksAnswer.value = { people: [], blocked_aliases: [sam] };
            h.bootstrap.value = { channels: [samRow], me: { blocked_aliases: [sam] } };
            personal(h, "blocks.changed", { id: "e1" });
            await settle();

            expect(held()).toMatchObject({ blocked: true, body: null, sender_nick_name: null });
        }
        finally {
            await h.shell.stop();
        }
    });

    test("the sidebar's set needs nothing read again, and a live message from someone in it lands collapsed", async () => {
        const h = await startedBlocking([sam]);
        const before = { bootstraps: h.counts.bootstraps };

        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
            event: "message.created",
            payload: { id: 11, channel_id: channelA, parent_id: null, shown_in_channel: false, person_alias_guid: sam, message_type: "text", body: "hidden words", pieces: null, sender_nick_name: "Sam", sender_last_name: "Ortiz", created_at: "2026-11-03T10:00:00Z" }
        });
        await settle();

        const held = h.shell.timelines.state(channelA).messages.find(m => m.id === 11);
        expect(held).toMatchObject({ blocked: true, body: null, sender_nick_name: null });
        expect(h.counts.bootstraps).toBe(before.bootstraps);
    });

    test("a live message from someone before the sidebar has named the set is withheld in place once it does", async () => {
        const h = build();
        h.heldBootstraps.value = [];
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await settle();
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        while (h.history[channelA]?.length) {
            answerHistory(h, channelA, 10);
            await settle();
        }

        // Sam writes while the sidebar is still on its way, so nobody is known to be blocked yet
        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({
            event: "message.created",
            payload: { id: 11, channel_id: channelA, parent_id: null, shown_in_channel: false, person_alias_guid: sam, message_type: "text", body: "hidden words", pieces: null, sender_nick_name: "Sam", sender_last_name: "Ortiz", created_at: "2026-11-03T10:00:00Z" }
        });
        await settle();
        expect(h.shell.timelines.state(channelA).messages.find(m => m.id === 11)).toMatchObject({ body: "hidden words" });

        // the first sidebar answer names Sam: what is held is masked in place, with nothing read again
        const factsBefore = h.channelReads.filter(c => c === channelA).length;
        const historyBefore = h.historyCalls.length;
        const first = h.heldBootstraps.value[0];
        h.heldBootstraps.value = null;
        first.resolve(fakeResponse(200, { channels: [samRow], me: { blocked_aliases: [sam] } }));
        await starting;
        await settle();

        expect(h.shell.timelines.state(channelA).messages.find(m => m.id === 11)).toMatchObject({ blocked: true, body: null, sender_nick_name: null });
        expect(h.counts.bootstraps).toBe(1);
        expect(h.channelReads.filter(c => c === channelA).length).toBe(factsBefore);
        expect(h.historyCalls.length).toBe(historyBefore);
    });

    test("a confirmed block reads again the open thread, the panels shown and the open room's facts", async () => {
        const h = await startedBlocking([]);
        const samReply = { id: 12, parent_id: 10, person_alias_guid: sam, message_type: "text", body: "Sam's reply", sender_nick_name: "Sam", sender_last_name: "Ortiz", created_at: "2026-11-03T10:01:00Z" };
        h.listAnswers.chat_get_thread_history = { root: page(10).messages[0], messages: [samReply], has_more: false, following: false, read_cursor: 12 };
        await h.shell.threads.openThread(channelA, 10);
        await h.shell.threads.openList(channelA);
        await h.shell.mentions.openInbox();
        await h.shell.members.open(channelA);
        await settle();
        expect(h.shell.threads.state.thread?.replies[0]).toMatchObject({ body: "Sam's reply" });
        const asked = (name: string): number => h.listCalls.filter(c => c.name === name).length;
        const before = { thread: asked("chat_get_thread_history"), threads: asked("chat_list_threads"), mentions: asked("chat_list_mentions"), members: h.memberCalls.length, facts: h.channelReads.filter(c => c === channelA).length };

        h.listAnswers.chat_get_thread_history = { root: page(10).messages[0], messages: [{ id: 12, parent_id: 10, person_alias_guid: sam, message_type: "text", body: null, sender_nick_name: null, sender_last_name: null, blocked: true, created_at: "2026-11-03T10:01:00Z" }], has_more: false, following: false, read_cursor: 12 };
        h.blocksAnswer.value = { people: [], blocked_aliases: [sam] };
        h.bootstrap.value = { channels: [samRow], me: { blocked_aliases: [sam] } };
        h.shell.blocks.ask({ person_alias_guid: sam, nick_name: "Sam", last_name: "Ortiz", avatar_url: null });
        await h.shell.blocks.confirm();
        await settle();
        await settle();

        expect(h.shell.threads.state.thread?.replies).toEqual([expect.objectContaining({ id: 12, blocked: true, body: null, sender_nick_name: null })]);
        expect(asked("chat_get_thread_history")).toBe(before.thread + 1);
        expect(asked("chat_list_threads")).toBe(before.threads + 1);
        expect(asked("chat_list_mentions")).toBe(before.mentions + 1);
        expect(h.memberCalls.length).toBe(before.members + 1);
        expect(h.channelReads.filter(c => c === channelA).length).toBe(before.facts + 1);
    });

    test("a panel closed before the block is not read again", async () => {
        const h = await startedBlocking([]);
        await h.shell.threads.openList(channelA);
        h.shell.threads.closeList();
        await h.shell.mentions.openInbox();
        h.shell.mentions.closeInbox();
        const before = h.listCalls.length;

        h.blocksAnswer.value = { people: [], blocked_aliases: [sam] };
        h.bootstrap.value = { channels: [samRow], me: { blocked_aliases: [sam] } };
        h.shell.blocks.ask({ person_alias_guid: sam, nick_name: "Sam", last_name: "Ortiz", avatar_url: null });
        await h.shell.blocks.confirm();
        await settle();

        expect(h.listCalls.length).toBe(before);
    });

    test("blocking the other person in the open pair locks its composer with the facts' sentence, with no send", async () => {
        const pair = channelB;
        const samFace = { person_alias_guid: sam, nick_name: "Sam", last_name: "Ortiz", avatar_url: null };
        const pairRow = { channel_id: pair, room_kind: "person", title: "Sam Ortiz", is_member: true, can_post: true, last_message_id: 10, last_message_preview: "m10", is_unread: false } as unknown as SidebarRow;
        const h = build({ linkedChannelId: pair });
        h.bootstrap.value = { channels: [pairRow], me: { blocked_aliases: [] } };
        h.channelFacts[pair] = memberFacts(pair, { channel_type: "dm", people: [samFace] });
        const starting = h.shell.start();
        await settle();
        answerHistory(h, pair, 10);
        await starting;
        await settle();
        topicOf(h, channelTopic(tenant, pair)).status?.("SUBSCRIBED");
        await settle();
        while (h.history[pair]?.length) {
            answerHistory(h, pair, 10);
            await settle();
        }
        const row = (): SidebarRow | null => h.shell.channels.rows.find(r => r.channel_id === pair) ?? null;
        expect(lockedReason(row())).toBeNull();

        const sentence = "You blocked this person. Unblock them in settings to message them.";
        h.channelFacts[pair] = memberFacts(pair, { channel_type: "dm", can_post: false, can_post_code: "authz.dm_blocked", can_post_reason: sentence, people: [samFace] });
        // the blocker's sidebar no longer lists the pair
        h.bootstrap.value = { channels: [], me: { blocked_aliases: [sam] } };
        h.blocksAnswer.value = { people: [], blocked_aliases: [sam] };
        h.shell.blocks.ask(samFace);
        await h.shell.blocks.confirm();
        await settle();
        await settle();

        expect(lockedReason(row())).toBe(sentence);
        expect(h.sent).toEqual([]);
    });

    test("blocks.changed reads the list again; a changed set reads the sidebar and the open room again", async () => {
        const h = await startedBlocking([]);
        const bootstraps = h.counts.bootstraps;
        const pages = h.history[channelA]?.length ?? 0;
        h.blocksAnswer.value = { people: [{ person_alias_guid: sam, nick_name: "Sam", last_name: "Ortiz", avatar_url: null }], blocked_aliases: [sam] };
        // the sidebar read again names the same set, as the platform's would
        h.bootstrap.value = { channels: [samRow], me: { blocked_aliases: [sam] } };

        personal(h, "blocks.changed", { id: "e1" });
        await settle();

        expect(h.blockCalls.map(c => c.name)).toEqual(["chat_list_blocks"]);
        expect(h.shell.blocks.isBlocked(sam)).toBe(true);
        expect(h.counts.bootstraps).toBe(bootstraps + 1);
        expect(h.history[channelA]?.length ?? 0).toBe(pages + 1);
    });

    test("blocks.changed with the same set, as one's own block echoed back, reads nothing more", async () => {
        const h = await startedBlocking([sam]);
        const bootstraps = h.counts.bootstraps;
        h.blocksAnswer.value = { people: [], blocked_aliases: [sam] };

        personal(h, "blocks.changed", { id: "e1" });
        await settle();

        expect(h.counts.bootstraps).toBe(bootstraps);
    });

    /** Answers every history read of channel A waiting, by what it asks, until none waits. */
    async function answerA(h: ReturnType<typeof build>, pageFor: (body: Record<string, unknown>) => HistoryPage): Promise<void> {
        for (let round = 0; round < 10 && h.history[channelA]?.length; round++) {
            const list = h.history[channelA];
            const asked = h.historyCalls.filter(c => c.p_channel_id === channelA);
            const body = asked[asked.length - list.length];
            list.shift()?.resolve(fakeResponse(200, pageFor(body)));
            await settle();
        }
    }

    const samSays = (id: number, isWithheld: boolean): TimelineMessage => (isWithheld
        ? { id, person_alias_guid: sam, sender_nick_name: null, message_type: "text", body: null, blocked: true, created_at: "2026-11-03T10:00:00Z" }
        : { id, person_alias_guid: sam, sender_nick_name: "Sam", message_type: "text", body: `sam ${id}`, created_at: "2026-11-03T10:00:00Z" }) as TimelineMessage;

    /** Room A's history with Sam's message 9 and Ada's 10, withheld or not, and his older 5 before them. */
    const roomA = (isWithheld: boolean) => (body: Record<string, unknown>): HistoryPage => {
        const all = [samSays(5, isWithheld), samSays(9, isWithheld), page(10).messages[0]];
        const run = typeof body.p_before_id === "number"
            ? all.filter(m => m.id < (body.p_before_id as number))
            : typeof body.p_after_id === "number" ? all.filter(m => m.id > (body.p_after_id as number)) : all.filter(m => m.id >= 9);
        return { messages: [...run].reverse(), read_cursor: 10, unread_count: 0, has_more: body.p_before_id === undefined && body.p_after_id === undefined && run.length > 0 && run[0].id > 5 };
    };

    async function unblocking(): Promise<{ h: ReturnType<typeof build>, bootstraps: number }> {
        const h = build();
        h.listAnswers.chat_list_threads = { threads: [], has_more: false };
        h.listAnswers.chat_list_mentions = { mentions: [], has_more: false };
        h.bootstrap.value = { channels: [samRow], me: { blocked_aliases: [sam] } };
        const starting = h.shell.start();
        await settle();
        await answerA(h, roomA(true));
        await starting;
        await settle();
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        await answerA(h, roomA(true));
        expect(h.shell.timelines.state(channelA).messages.map(m => m.id)).toEqual([9, 10]);

        // an older page is asked while he is still blocked, and is answered last
        const older = h.shell.timelines.loadOlder(channelA);
        await settle();
        const olderAnswer = h.history[channelA].shift() as Deferred<Response>;
        h.blocksAnswer.value = { people: [], blocked_aliases: [] };
        h.bootstrap.value = { channels: [samRow], me: { blocked_aliases: [] } };
        await h.shell.blocks.unblock({ person_alias_guid: sam, nick_name: "Sam", last_name: "Ortiz", avatar_url: null }, true);
        await settle();
        await answerA(h, roomA(false));
        expect(h.shell.timelines.state(channelA).messages.find(m => m.id === 9)).toMatchObject({ body: "sam 9" });
        const bootstraps = h.counts.bootstraps;
        olderAnswer.resolve(fakeResponse(200, roomA(true)({ p_before_id: 9 })));
        await older;
        return { h, bootstraps };
    }

    test("an unblock reads his messages back; an older page withheld before it, landing after, asks one read again of the list and then of the screen, which shows it", async () => {
        const { h, bootstraps } = await unblocking();
        expect(h.shell.timelines.state(channelA).messages.find(m => m.id === 5)).toMatchObject({ blocked: true });
        await settle();

        expect(h.blockCalls.map(c => c.name)).toEqual(["chat_unblock_person", "chat_list_blocks"]);
        expect(h.counts.bootstraps).toBe(bootstraps + 1);
        await answerA(h, roomA(false));
        expect(h.shell.timelines.state(channelA).messages.find(m => m.id === 5)).toMatchObject({ body: "sam 5", sender_nick_name: "Sam" });
    });

    test("a platform that keeps withholding him after the unblock is asked once, not again", async () => {
        const { h } = await unblocking();
        await settle();
        const bootstraps = h.counts.bootstraps;

        await answerA(h, roomA(true));
        await settle();

        expect(h.counts.bootstraps).toBe(bootstraps);
        expect(h.blockCalls.filter(c => c.name === "chat_list_blocks").length).toBe(1);
    });

    test("a block confirmed from a card or a message reads the sidebar and the open room again", async () => {
        const h = await startedBlocking([]);
        const bootstraps = h.counts.bootstraps;
        h.blocksAnswer.value = { people: [], blocked_aliases: [sam] };
        h.bootstrap.value = { channels: [samRow], me: { blocked_aliases: [sam] } };

        h.shell.blocks.ask({ person_alias_guid: sam, nick_name: "Sam", last_name: "Ortiz", avatar_url: null });
        await h.shell.blocks.confirm();
        await settle();

        expect(h.blockCalls).toEqual([{ name: "chat_block_person", body: { p_person_alias_guid: sam } }]);
        expect(h.counts.bootstraps).toBe(bootstraps + 1);
    });
});

// The claim to break: once the set names a person, no read, landing in any order, shows a word or
// a face of theirs anywhere the shell holds a message. Every read here is answered as a platform
// that read before the block would answer it, so only the client's own mask can withhold.
describe("a block, whatever order the reads land in", () => {
    const dee = "a0000009-0000-4000-8000-000000000000";
    const deeFace = { person_alias_guid: dee, nick_name: "Dee", last_name: "Vance", avatar_url: "https://example.org/dee.jpg" };
    const adaGuid = "a0000001-0000-4000-8000-000000000000";
    const rowOf = (channelId: string, kind: string): SidebarRow => ({ channel_id: channelId, room_kind: kind, title: "Room", is_member: true, last_message_id: 10, last_message_preview: "m", is_unread: false } as unknown as SidebarRow);
    const rows = [rowOf(channelA, "group"), rowOf(channelB, "group")];

    /** Dee's message, with his words and face, as a read made before the block answers it. */
    function deeSays(id: number, extra: Record<string, unknown> = {}): Record<string, unknown> {
        return { id, person_alias_guid: dee, sender_nick_name: "Dee", sender_last_name: "Vance", sender_avatar_url: deeFace.avatar_url, message_type: "text", body: `dee ${id}`, pieces: [{ type: "text", text: `dee ${id}` }], created_at: "2026-11-03T10:00:00Z", ...extra };
    }

    /** Ada's message carrying Dee's face every way a message can: a quote, a mention chip, a replier and a reactor. */
    function adaCarriesDee(id: number, extra: Record<string, unknown> = {}): Record<string, unknown> {
        return {
            id, person_alias_guid: adaGuid, sender_nick_name: "Ada", message_type: "text", body: "hi Dee", created_at: "2026-11-03T10:00:00Z",
            pieces: [{ type: "text", text: "hi " }, { type: "mention", text: "@Dee Vance", ...deeFace }],
            quoted_message_id: 1,
            quoted: { id: 1, person_alias_guid: dee, sender_nick_name: "Dee", sender_last_name: "Vance", sender_avatar_url: deeFace.avatar_url, body: "quoted", pieces: null, attachments: null, created_at: "t" },
            reply_count: 1, participant_count: 1, repliers: [deeFace],
            reactions: [{ code: "heart", count: 1, mine: false, emoji: null, image_url: null, label: "heart", reactors: [{ ...deeFace, reactor_person_alias_guid: dee, reacted_at: "t" }] }],
            ...extra
        };
    }

    /** Ada's message that says nothing of Dee, until a later change to it does. */
    function adaPlain(id: number): Record<string, unknown> {
        return { id, person_alias_guid: adaGuid, sender_nick_name: "Ada", message_type: "text", body: `ada ${id}`, pieces: [{ type: "text", text: `ada ${id}` }], created_at: "2026-11-03T10:00:00Z" };
    }

    /** The pieces of a message that mentions Dee, as the platform builds them for every subscriber: his name and photo in the chip. */
    const mentionsDee = [{ type: "text", text: "hi " }, { type: "mention", text: "@Dee Vance", ...deeFace }];

    /** A message's reactions as a read before the block answers them: Dee's face among the heart's newest. */
    const heartWithDee = [{ code: "heart", count: 2, mine: true, emoji: null, image_url: null, label: "heart", reactors: [{ ...deeFace, reactor_person_alias_guid: dee, reacted_at: "t" }] }];

    /** chat_get_history as a read before the block answers it, by room and by what it asks. */
    function historyAnswer(body: Record<string, unknown>): HistoryPage {
        const answer = (messages: Array<Record<string, unknown>>, hasMore: boolean): HistoryPage => ({ messages: messages as TimelineMessage[], read_cursor: 11, unread_count: 0, has_more: hasMore });
        if (body.p_channel_id === channelB) {
            return answer([deeSays(20)], false);
        }
        if (body.p_channel_id === channelC) {
            return answer([deeSays(30), adaCarriesDee(31)], false);
        }
        if (typeof body.p_before_id === "number") {
            return answer([deeSays(6), adaCarriesDee(5)], false);
        }
        if (typeof body.p_after_id === "number") {
            return answer([adaPlain(19), adaPlain(12), adaCarriesDee(11), deeSays(10)].filter(m => (m.id as number) > (body.p_after_id as number)), false);
        }
        return answer([adaPlain(19), adaPlain(12), adaCarriesDee(11), deeSays(10)], true);
    }

    /** Every other read, as a read before the block answers it. */
    const listAnswer = (name: string, body: Record<string, unknown>): unknown => {
        if (name === "chat_get_thread_history") {
            return typeof body.p_before_id === "number"
                ? { root: adaCarriesDee(11), messages: [deeSays(13, { parent_id: 11 })], has_more: false, following: true, read_cursor: 15 }
                : { root: adaCarriesDee(11), messages: [deeSays(15, { parent_id: 11 }), deeSays(14, { parent_id: 11 })], has_more: true, following: true, read_cursor: 15 };
        }
        if (name === "chat_list_threads") {
            const root = typeof body.p_before_id === "number" ? 7 : 10;
            return { threads: [{ channel_id: channelA, root: deeSays(root, { repliers: [deeFace] }), reply_count: 1, last_reply_at: "t", last_reply_id: 12, participant_count: 1, following: true, has_unread: false, mention_count: 0 }], has_more: true };
        }
        if (name === "chat_add_reaction") {
            return { reactions: heartWithDee };
        }
        if (name === "chat_edit_message") {
            return { edited_at: "2026-11-03T10:05:00Z", pieces: mentionsDee };
        }
        return { mentions: [{ channel_id: channelA, parent_id: null, message: typeof body.p_before_id === "number" ? deeSays(17) : adaCarriesDee(16) }, { channel_id: channelA, parent_id: null, message: deeSays(18) }], has_more: true };
    };

    type Pending = { name: string, resolve: () => void };

    /**
     * Every outside read held until the test lets it land: the history pages through the
     * harness's own wait, and the thread, threads list and mentions reads through these.
     */
    function holdReads(h: ReturnType<typeof build>, pending: Pending[]): void {
        for (const name of ["chat_get_thread_history", "chat_list_threads", "chat_list_mentions", "chat_add_reaction", "chat_edit_message"]) {
            h.listAnswers[name] = (body: Record<string, unknown>) => new Promise(resolve => pending.push({ name, resolve: () => resolve(listAnswer(name, body)) }));
        }
    }

    /** Lands every history read waiting, as a read before the block answers it. */
    function heldHistory(h: ReturnType<typeof build>): Pending[] {
        const waiting: Pending[] = [];
        for (const [channelId, list] of Object.entries(h.history)) {
            while (list.length > 0) {
                const answer = list.shift() as Deferred<Response>;
                const call = [...h.historyCalls].reverse().find(c => c.p_channel_id === channelId) as Record<string, unknown>;
                const asked = h.historyCalls.filter(c => c.p_channel_id === channelId);
                const body = asked[asked.length - 1 - list.length] ?? call;
                waiting.push({ name: "chat_get_history", resolve: () => answer.resolve(fakeResponse(200, historyAnswer(body))) });
            }
        }
        return waiting;
    }

    /** A seeded shuffle, so a failing order can be run again. */
    function shuffled<T>(items: T[], seed: number): T[] {
        const out = [...items];
        let state = seed;
        for (let i = out.length - 1; i > 0; i--) {
            state = (state * 1103515245 + 12345) % 2147483648;
            const j = state % (i + 1);
            [out[i], out[j]] = [out[j], out[i]];
        }
        return out;
    }

    /**
     * Everything reachable from the shell, walked deep, and then what the shell holds of each room
     * behind its accessors (a room's timeline, its sends), for every room the walk meets: every
     * message-shaped object by Dee that is not withheld, and every face of his inside a message,
     * found by path. Written over what the shell holds, not over the mask's code or a list of rooms.
     */
    function deeShown(h: ReturnType<typeof build>, roomsMet: Set<string> = new Set()): string[] {
        const found: string[] = [];
        const seen = new WeakSet<object>();
        const isDee = (value: unknown): boolean => typeof value === "string" && value.toLowerCase() === dee;
        const isRoomKey = (key: string): boolean => key === "channel_id" || key === "channelId" || key === "activeChannelId";
        const walk = (value: unknown, path: string, isInMessage: boolean): void => {
            if (!value || typeof value !== "object") {
                return;
            }
            const raw = toRaw(value as object);
            if (seen.has(raw)) {
                return;
            }
            seen.add(raw);
            if (raw instanceof Map || raw instanceof Set) {
                [...raw.values()].forEach((item, i) => walk(item, `${path}[${i}]`, isInMessage));
                return;
            }
            const record = raw as Record<string, unknown>;
            const isMessage = typeof record.id === "number" && "body" in record;
            if (isMessage && isDee(record.person_alias_guid)) {
                const said = ["body", "pieces", "blocks", "attachments", "sender_nick_name", "sender_last_name", "sender_avatar_url"].filter(key => record[key] !== null && record[key] !== undefined);
                if (record.blocked !== true || said.length > 0) {
                    found.push(`${path} says ${said.join(",") || "unmarked"}`);
                }
            }
            if (isInMessage && !isMessage && (isDee(record.person_alias_guid) || isDee(record.reactor_person_alias_guid))) {
                if (record.nick_name || record.last_name || record.avatar_url) {
                    found.push(`${path} shows his face`);
                }
            }
            for (const [key, child] of Object.entries(record)) {
                if (isRoomKey(key) && typeof child === "string") {
                    roomsMet.add(child);
                }
                if (typeof child !== "function") {
                    walk(child, `${path}.${key}`, isInMessage || isMessage);
                }
            }
        };
        walk(h.shell, "shell", false);
        // a room's holders behind an accessor are walked for every room met, the rooms they hold included
        const walked = new Set<string>();
        for (let room = [...roomsMet].find(id => !walked.has(id)); room; room = [...roomsMet].find(id => !walked.has(id))) {
            walked.add(room);
            walk(h.shell.timelines.state(room), `timeline(${room.slice(0, 9)})`, false);
            walk(h.shell.sender.pending(room), `sends(${room.slice(0, 9)})`, false);
        }
        return found;
    }

    /** Reads room A's newest page again and lands it, so every row object held there is a new one and what kept the old is detached from it. */
    async function readRoomAgain(h: ReturnType<typeof build>): Promise<void> {
        void h.shell.timelines.loadNewest(channelA).catch(() => undefined);
        await settle();
        heldHistory(h).forEach(p => p.resolve());
        await settle();
    }

    /**
     * The shell with Dee's words held everywhere a message is held, and reads out when the block
     * lands: room B read and left, room A open with an older page out, the threads and mentions
     * panels with their next pages out, and a quote of Dee waiting in A's composer that a later page
     * left holding a row no timeline holds any more. In the world "opening" the thread's first page
     * and New message's look at a found conversation are out too; in the world "open" both landed,
     * and the thread's older page is out.
     */
    async function heldEverywhere(world: "opening" | "open"): Promise<{ h: ReturnType<typeof build>, pending: Pending[] }> {
        const h = build({ linkedChannelId: channelB });
        const pending: Pending[] = [];
        h.bootstrap.value = { channels: rows, me: { blocked_aliases: [] } };
        const starting = h.shell.start();
        await settle();
        heldHistory(h).forEach(p => p.resolve());
        await starting;
        await settle();

        const opening = h.shell.selectChannel(channelA);
        await settle();
        heldHistory(h).forEach(p => p.resolve());
        await opening;
        await settle();
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        heldHistory(h).forEach(p => p.resolve());
        await settle();

        holdReads(h, pending);
        void h.shell.threads.openThread(channelA, 11);
        const listOpening = h.shell.threads.openList(channelA);
        const inboxOpening = h.shell.mentions.openInbox();
        await settle();
        const threadPage = world === "opening" ? pending.filter(p => p.name === "chat_get_thread_history") : [];
        pending.splice(0).filter(p => !threadPage.includes(p)).forEach(p => p.resolve());
        pending.push(...threadPage);
        await Promise.all([listOpening, inboxOpening]);
        await settle();
        h.shell.messageActions.startQuote(quoteKey(channelA), h.shell.timelines.state(channelA).messages.find(m => m.id === 10) as TimelineMessage);
        await readRoomAgain(h);

        h.foundDm.value = channelC;
        h.shell.directMessages.begin([{ person_alias_guid: dee, nick_name: "Dee", last_name: "Vance", avatar_url: null } as never]);
        await settle();
        if (world === "open") {
            heldHistory(h).forEach(p => p.resolve());
            await settle();
            void h.shell.threads.loadOlderReplies();
        }
        void h.shell.timelines.loadOlder(channelA);
        void h.shell.threads.loadMore();
        void h.shell.mentions.loadOlder();
        await settle();

        // Writes that are not pages: a reaction on Dee's reply, which waits for the drawer's first
        // page in the world "opening"; the reader's heart on Ada's message and the reader's edit of
        // another, each answer still out; and Ada's message 12 hidden, to be shown again after the block.
        const topic = topicOf(h, channelTopic(tenant, channelA));
        topic.listeners["broadcast"]?.({ event: "reaction.added", payload: { message_id: 15, channel_id: channelA, code: "heart", emoji: null, image_url: null, label: "heart", person_alias_guid: adaGuid, reactors: heartWithDee[0].reactors } });
        topic.listeners["broadcast"]?.({ event: "message.visibility", payload: { id: 12, channel_id: channelA, state: "hidden", notice: null } });
        void h.shell.reactions.toggleCode(channelA, 11, "heart");
        h.shell.messageActions.startEdit(channelA, 19);
        void h.shell.messageActions.saveEdit("hi <@dee>");
        await settle();

        const roomsMet = new Set<string>();
        expect(deeShown(h, roomsMet).length).toBeGreaterThan(0);
        // the walk finds every room by itself: the open one, the one left and the found conversation
        expect([...roomsMet]).toEqual(expect.arrayContaining([channelA, channelB, channelC]));
        return { h, pending };
    }

    /**
     * After the block, writes that change a row already held rather than add one: Ada edits her
     * message 11 (the thread's root too) to mention Dee, and a moderator shows her message 12 again,
     * which mentions him; each payload is one for every subscriber, his name and photo in the chip.
     */
    function othersMentionDeeLive(h: ReturnType<typeof build>): void {
        const topic = topicOf(h, channelTopic(tenant, channelA));
        topic.listeners["broadcast"]?.({ event: "message.edited", payload: { id: 11, channel_id: channelA, body: "hi <@dee>", pieces: mentionsDee, edited_at: "2026-11-03T10:06:00Z" } });
        topic.listeners["broadcast"]?.({ event: "message.visibility", payload: { id: 12, channel_id: channelA, state: "visible", notice: null, body: "hi <@dee>", pieces: mentionsDee, blocks: null, attachments: null } });
    }

    /** Dee writes in room A, a message and a reply in the open thread, after the block. */
    function deeWritesLive(h: ReturnType<typeof build>): void {
        const topic = topicOf(h, channelTopic(tenant, channelA));
        topic.listeners["broadcast"]?.({ event: "message.created", payload: { ...deeSays(40), channel_id: channelA, parent_id: null, shown_in_channel: false } });
        topic.listeners["broadcast"]?.({ event: "message.created", payload: { ...deeSays(41), channel_id: channelA, parent_id: 11, shown_in_channel: false } });
    }

    /**
     * Lands every read out, and every read those ask in turn, in the order given, as reads before
     * the block answer them. What is held is walked after each landing, so a word shown for a
     * moment, until a later read covers it, is caught as well as one left at the end.
     */
    async function landAll(h: ReturnType<typeof build>, pending: Pending[], order: (items: Pending[]) => Pending[], shown: string[] = []): Promise<string[]> {
        for (let round = 0; round < 20; round++) {
            const waiting = [...pending.splice(0), ...heldHistory(h)];
            if (waiting.length === 0) {
                break;
            }
            for (const read of order(waiting)) {
                read.resolve();
                await settle();
                shown.push(...deeShown(h).map(found => `after ${read.name}: ${found}`));
            }
            await settle();
        }
        return shown;
    }

    /**
     * Pages asked once the block is known here, which the platform reads before the block is
     * committed there (another device's block, told before it lands): the open thread's, room A's
     * and both panels' next pages.
     */
    function asksAfterBlock(h: ReturnType<typeof build>): void {
        void h.shell.threads.loadOlderReplies();
        void h.shell.timelines.loadOlder(channelA);
        void h.shell.threads.loadMore();
        void h.shell.mentions.loadOlder();
    }

    const orders: Array<[string, (items: Pending[]) => Pending[]]> = [
        ["as asked", items => items],
        ["in reverse", items => [...items].reverse()],
        ["shuffled, seed 7", items => shuffled(items, 7)],
        ["shuffled, seed 42", items => shuffled(items, 42)],
        ["shuffled, seed 1001", items => shuffled(items, 1001)]
    ];
    const worlds = ["opening", "open"] as const;
    const cases = worlds.flatMap(world => orders.map(([name, order]) => [world, name, order] as const));

    test.each(cases)("in the world %s, blocked from the dialog, every read landing %s: nothing held shows his words or face", async (world, _name, order) => {
        const { h, pending } = await heldEverywhere(world);
        h.blocksAnswer.value = { people: [], blocked_aliases: [dee] };
        h.bootstrap.value = { channels: rows, me: { blocked_aliases: [dee] } };

        h.shell.blocks.ask(deeFace);
        // withheld before any read the block asks has answered
        await h.shell.blocks.confirm();
        expect(deeShown(h)).toEqual([]);

        deeWritesLive(h);
        othersMentionDeeLive(h);
        expect(deeShown(h)).toEqual([]);
        asksAfterBlock(h);
        expect(await landAll(h, pending, order)).toEqual([]);
        expect(deeShown(h)).toEqual([]);
    });

    test.each(cases)("in the world %s, blocked on another device, told as blocks.changed and then the list's answer, every read landing %s: nothing held shows his words or face", async (world, _name, order) => {
        const { h, pending } = await heldEverywhere(world);
        h.blocksAnswer.value = { people: [deeFace], blocked_aliases: [dee] };
        h.bootstrap.value = { channels: rows, me: { blocked_aliases: [dee] } };

        personal(h, "blocks.changed", { id: "e1" });
        await settle();
        expect(deeShown(h)).toEqual([]);

        deeWritesLive(h);
        othersMentionDeeLive(h);
        expect(deeShown(h)).toEqual([]);
        asksAfterBlock(h);
        expect(await landAll(h, pending, order)).toEqual([]);
        expect(deeShown(h)).toEqual([]);
    });

    test("a quote of his used up by a send whose GIF then expired comes back withheld when he was blocked meanwhile", async () => {
        const { h, pending } = await heldEverywhere("open");
        await landAll(h, pending, items => items);
        // New message closed, so the send is the conversation's and takes its quote
        h.shell.directMessages.close();
        h.shell.trayOf(channelA).stageGif({ slug: "a", title: "A", url: "https://static.klipy.com/ii/md/a.mp4", still: "https://static.klipy.com/ii/md/a.jpg", width: 498, height: 280, token: "stale" });
        h.shell.messageActions.startQuote(quoteKey(channelA), h.shell.timelines.state(channelA).messages.find(m => m.id === 10) as TimelineMessage);
        h.heldSends.value = [];
        h.sendRefusals.value = [{ status: 400, body: { code: "P0001", message: "rpc.bad_gif", hint: "That GIF can't be sent. Search again." } }];
        const sending = h.shell.send("yay");
        await settle();
        // a later page puts a new copy of the row in place, so the quote the send took holds the old one alone
        await readRoomAgain(h);
        h.blocksAnswer.value = { people: [], blocked_aliases: [dee] };
        h.bootstrap.value = { channels: rows, me: { blocked_aliases: [dee] } };
        h.shell.blocks.ask(deeFace);
        await h.shell.blocks.confirm();
        await landAll(h, pending, items => items);

        // the send was asked before the block; its refusal lands after it
        h.heldSends.value?.forEach(answer => answer.resolve());
        await sending;
        await settle();

        expect(h.shell.messageActions.state.quotes[quoteKey(channelA)]).toMatchObject({ id: 10, blocked: true, body: null, sender_nick_name: null });
    });
});

// Each room's revision: taken from every channel event before any handler reads it, and from
// every sidebar row against what the timeline held when the read was asked.
describe("the room's revision", () => {
    const sam = "a0000005-0000-4000-8000-000000000000";
    const neverOpened = "c000000e-0000-4000-8000-000000000000";
    const row = (channelId: string, rev: number): SidebarRow => ({ channel_id: channelId, room_kind: "group", title: "Room", is_member: true, last_message_id: 10, last_message_preview: "m10", is_unread: false, rev } as unknown as SidebarRow);

    /** Answers every history call waiting for channel A with message 10 at this revision. */
    async function answerAt(h: ReturnType<typeof build>, rev: number): Promise<void> {
        while (h.history[channelA]?.length) {
            h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(10), rev }));
            await settle();
        }
    }

    async function startedAt(rev: number, aliases: string[] = []): Promise<ReturnType<typeof build>> {
        const h = build();
        h.listAnswers.chat_list_threads = { threads: [], has_more: false };
        h.listAnswers.chat_list_mentions = { mentions: [], has_more: false };
        h.bootstrap.value = { channels: [row(channelA, rev), row(neverOpened, 3)], me: { blocked_aliases: aliases } };
        const starting = h.shell.start();
        await settle();
        await answerAt(h, rev);
        await starting;
        await settle();
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        await answerAt(h, rev);
        return h;
    }

    function channelEvent(h: ReturnType<typeof build>, event: string, payload: Record<string, unknown>): void {
        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event, payload });
    }

    afterEach(() => {
        jest.restoreAllMocks();
    });

    const threadRoot = (extra: Partial<TimelineMessage> = {}): TimelineMessage => ({
        ...page(10).messages[0], reply_count: 1, thread_following: true, thread_unread: false, pinned_at: null, metadata: null, ...extra
    });
    const threadCounts = (reply_count: number, rev: number) => ({
        channel_id: channelA, root_id: 10, reply_count, participant_count: 2, last_reply_at: "2026-09-23T10:05:00Z", repliers: [], rev
    });

    test("a drawer page cannot acknowledge a count, pin or preview removal for the room", async () => {
        const h = await startedAt(2);
        const pinned = "2026-09-23T10:05:00Z";
        const metadata = { v: 1, preview: { url: "https://example.org/", host: "example.org", title: "Old title", site: null, description: null } };
        channelEvent(h, "thread.updated", threadCounts(1, 3));
        channelEvent(h, "message.pinned", { id: 10, channel_id: channelA, pinned_at: null, rev: 4 });
        channelEvent(h, "message.preview", { id: 10, channel_id: channelA, metadata, rev: 5 });
        const room = h.shell.timelines.state(channelA).messages[0];
        expect(room.metadata).toEqual(metadata);

        h.listAnswers.chat_get_thread_history = { root: threadRoot({ reply_count: 2, pinned_at: pinned }), messages: [], rev: 8 };
        await h.shell.threads.openThread(channelA, 10);
        channelEvent(h, "thread.updated", threadCounts(2, 6));
        channelEvent(h, "message.pinned", { id: 10, channel_id: channelA, pinned_at: pinned, rev: 7 });
        channelEvent(h, "message.preview", { id: 10, channel_id: channelA, metadata: null, rev: 8 });
        expect(room).toMatchObject({ reply_count: 2, pinned_at: pinned, metadata: null });
    });

    test("showing a hidden message again does not let a late preview undo its clearing", async () => {
        const h = await startedAt(5);
        channelEvent(h, "message.visibility", { id: 10, channel_id: channelA, state: "hidden", rev: 7 });
        channelEvent(h, "message.visibility", { id: 10, channel_id: channelA, state: "visible", body: "back", rev: 8 });
        channelEvent(h, "message.preview", { id: 10, channel_id: channelA, metadata: { v: 1, preview: { title: "old" } }, rev: 6 });
        expect(h.shell.timelines.state(channelA).messages[0]).toMatchObject({ body: "back", metadata: null });
    });

    test.each(["room first", "both loading"])("the Threads list counts an unseen reply when a room page overlaps (%s)", async order => {
        const h = await startedAt(5);
        const waiting = deferred<void>();
        h.listAnswers.chat_list_threads = async () => {
            await waiting.promise;
            return { threads: [{ channel_id: channelA, root: threadRoot(), reply_count: 1, following: true, has_unread: false }], has_more: false };
        };
        const { timelines, threads } = h.shell;
        const opening = threads.openList(channelA);
        await settle();
        if (order === "room first") {
            waiting.resolve();
            await opening;
            const reading = timelines.loadNewest(channelA);
            await settle();
            h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(10), messages: [threadRoot({ reply_count: 2, thread_unread: true })], rev: 6 }));
            await reading;
        }
        else {
            timelines.forget(channelA);
        }
        channelEvent(h, "thread.updated", threadCounts(2, 6));
        waiting.resolve();
        await opening;
        expect(threads.state.list.rows[0]).toMatchObject({ reply_count: 2, has_unread: true });
    });

    test("a refused pin rolls back even if a room page landed during the save", async () => {
        const h = await startedAt(5);
        const { timelines, messageActions } = h.shell;
        const reading = timelines.loadNewest(channelA);
        await settle();
        const saving = messageActions.setPinned(channelA, timelines.state(channelA).messages[0], true);
        await settle();
        h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(10), messages: [threadRoot()], rev: 6 }));
        await reading;
        expect(timelines.state(channelA).messages[0].pinned_at).toEqual(expect.any(String));
        h.saves.at(-1)!.answer.resolve(fakeResponse(403, { code: "42501", message: "authz.not_leader" }));
        expect(await saving).toBe(false);
        expect(timelines.state(channelA).messages[0].pinned_at).toBeNull();
    });

    test("a dimmed pin keeps its date and position when the panel refreshes", async () => {
        const h = await startedAt(5);
        const earlier = { ...threadRoot({ id: 9, pinned_at: "2026-09-23T10:03:00Z" }), pinned_by: {} };
        const date = "2026-09-23T10:05:00Z";
        h.listAnswers.chat_list_pins = { pins: [{ ...threadRoot({ pinned_at: date }), pinned_by: {} }, earlier], rev: 5 };
        await h.shell.pins.open(channelA);
        channelEvent(h, "message.pinned", { id: 10, channel_id: channelA, pinned_at: null, rev: 6 });
        h.listAnswers.chat_list_pins = { pins: [earlier], rev: 6 };
        h.shell.pins.resync();
        await settle();
        expect(h.shell.pins.state.unpinnedIds).toEqual([10]);
        expect(h.shell.pins.state.rows.map(pin => [pin.id, pin.pinned_at])).toEqual([[10, date], [9, earlier.pinned_at]]);
    });

    test.each(["before", "after", "history first"])("withdrawn words leave every list with points off (%s)", async when => {
        const h = await startedAt(5);
        const waiting = deferred<void>();
        const message = () => ({ ...page(10).messages[0], visibility: "visible", pieces: [{ type: "text", text: "m10" }] });
        const item = () => ({ channel_id: channelA, parent_id: null, message: message() });
        h.listAnswers.chat_list_pins = async () => {
            await waiting.promise;
            return { pins: [{ ...message(), pinned_at: "t", pinned_by: {} }], rev: 5 };
        };
        h.listAnswers.chat_list_mentions = async () => {
            await waiting.promise;
            return { mentions: [item()], has_more: false };
        };
        h.listAnswers.chat_search_messages = async () => {
            await waiting.promise;
            return { results: [{ ...item(), highlights: ["m10"] }], cursor: null };
        };
        h.listAnswers.chat_list_threads = async () => {
            await waiting.promise;
            return { threads: [{ channel_id: channelA, root: message(), reply_count: 1, following: true, rev: 5 }], has_more: false };
        };
        const { pins, search, mentions, threads, timelines } = h.shell;
        const loading = Promise.all([pins.open(channelA), search.begin({ scope: "conversation", channelId: channelA, query: "m10" }), mentions.openInbox(), threads.openList(channelA)]);
        await settle();
        const copies = () => [timelines.state(channelA).messages[0], threads.state.list.rows[0].root, mentions.state.inbox.rows[0].message, search.state.rows[0].message];
        const withdraw = () => channelEvent(h, "message.deleted", { id: 10, channel_id: channelA, rev: 6, deleted_at: "2026-09-23T10:02:00Z" });
        if (when === "before") {
            withdraw();
        }
        waiting.resolve();
        await loading;
        if (when !== "before") {
            expect([...copies(), pins.state.rows[0]].map(m => m.body)).toEqual(Array(5).fill("m10"));
            if (when === "history first") {
                const reading = timelines.loadNewest(channelA);
                await settle();
                const deleted = { ...message(), body: null, pieces: null, deleted_at: "2026-09-23T10:02:00Z" };
                h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(10), messages: [deleted], rev: 6 }));
                await reading;
                expect(copies().map(m => m.body)).toEqual([null, null, null, null]);
            }
            withdraw();
        }
        expect(copies().map(m => m.body)).toEqual([null, null, null, null]);
        expect(copies().every(m => m.deleted_at && !m.pieces)).toBe(true);
        expect(pins.state.rows).toEqual([]);
    });

    test("an event name this client does not know and a blocked sender's collapsed message each advance the room with no gap, and a signal with none moves nothing", async () => {
        const h = await startedAt(5, [sam]);

        channelEvent(h, "pin.added", { id: 10, channel_id: channelA, rev: 6 });
        channelEvent(h, "message.created", { id: 11, channel_id: channelA, person_alias_guid: sam, message_type: "text", body: "hidden", created_at: "2026-09-23T10:01:00Z", parent_id: null, rev: 7 });
        channelEvent(h, "channel.changed", { channel_id: channelA });

        expect(h.shell.timelines.state(channelA).rev).toBe(7);
        expect(h.shell.timelines.state(channelA).messages.find(m => m.id === 11)).toMatchObject({ blocked: true, body: null });
    });

    test("gaps are counted and reported once the page is left, with how many there were", async () => {
        const h = build();
        h.exchangeSettings.value = { limits: { ...platformLimits, gap_reorder_ms: 1 } };
        h.listAnswers.chat_list_threads = { threads: [], has_more: false };
        h.listAnswers.chat_list_mentions = { mentions: [], has_more: false };
        h.bootstrap.value = { channels: [row(channelA, 5)], me: { blocked_aliases: [] } };
        const starting = h.shell.start();
        await settle();
        await answerAt(h, 5);
        await starting;
        await settle();
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        await answerAt(h, 5);
        jest.spyOn(Math, "random").mockReturnValue(0);

        // two holes, each found after the reorder wait and repaired
        for (const rev of [7, 10]) {
            channelEvent(h, "message.edited", { id: 10, channel_id: channelA, body: `at ${rev}`, pieces: null, edited_at: "2026-09-23T10:02:00Z", rev });
            await new Promise(resolve => setTimeout(resolve, 5));
            await settle();
            await answerAt(h, rev);
            await new Promise(resolve => setTimeout(resolve, 0));
            await settle();
        }
        expect(h.reports.filter(r => r.p_kind === "live")).toEqual([]);

        h.firePageHide();
        await settle();

        expect(h.reports.filter(r => r.p_kind === "live")).toEqual([{ p_kind: "live", p_code: "gap", p_count: 2, p_detail: null }]);
    });

    test("the one-off reports' cap and the tallies' cap each come from their own setting", async () => {
        const h = build();
        h.exchangeSettings.value = { limits: { ...platformLimits, gap_reorder_ms: 1, problem_reports_per_load: 1, tally_reports_per_load: 3 } };
        h.listAnswers.chat_list_threads = { threads: [], has_more: false };
        h.listAnswers.chat_list_mentions = { mentions: [], has_more: false };
        h.bootstrap.value = { channels: [row(channelA, 5)], me: { blocked_aliases: [] } };
        const starting = h.shell.start();
        await settle();
        await answerAt(h, 5);
        await starting;
        await settle();
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        await answerAt(h, 5);
        jest.spyOn(Math, "random").mockReturnValue(0);

        // two message types this release cannot draw, each a one-off report, as the rows report them
        h.shell.problems.report("message_type", "poll");
        h.shell.problems.report("message_type", "survey");
        await settle();

        // three holes, each found, repaired and then sent as the page is left
        for (const rev of [7, 10, 13]) {
            channelEvent(h, "message.edited", { id: 10, channel_id: channelA, body: `at ${rev}`, pieces: null, edited_at: "2026-09-23T10:02:00Z", rev });
            await new Promise(resolve => setTimeout(resolve, 5));
            await settle();
            await answerAt(h, rev);
            await new Promise(resolve => setTimeout(resolve, 0));
            await settle();
            h.firePageHide();
            await settle();
        }

        expect(h.reports.filter(r => r.p_kind === "message_type").map(r => r.p_code)).toEqual(["poll"]);
        expect(h.reports.filter(r => r.p_kind === "live").map(r => r.p_count)).toEqual([1, 1, 1]);
    });

    // The room's own copy of its last message can be lost, and no later event leaves a hole to find
    // it by. The same message is named elsewhere: on the person's topic, on a big room's bell, and
    // by the answer to a save of what they read.
    describe("a last message whose room copy was lost, named elsewhere", () => {
        const lost = { ...page(11).messages[0], channel_id: channelA, parent_id: null };

        async function startedQuick(): Promise<ReturnType<typeof build>> {
            jest.spyOn(Math, "random").mockReturnValue(0);
            const h = await startedAt(5);
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
            return h;
        }

        afterEach(() => {
            jest.useRealTimers();
        });

        /** Waits out the reorder wait and the repair's, then answers what it asked with both messages. */
        async function repaired(h: ReturnType<typeof build>): Promise<number> {
            await jest.advanceTimersByTimeAsync(600);
            await settle();
            const asked = h.history[channelA]?.length ?? 0;
            while (h.history[channelA]?.length) {
                h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(10), messages: [lost, page(10).messages[0]], rev: 6 }));
                await settle();
            }
            return asked;
        }

        const shownIds = (h: ReturnType<typeof build>): number[] => h.shell.timelines.state(channelA).messages.map(message => message.id);

        test.each([
            ["dm.preview", { channel_id: channelA, message_id: 11, preview: "m11", sent_at: "2026-09-23T10:01:00Z", sender: null, is_own: false }],
            ["channel.unread", { channel_id: channelA, message_id: 11 }],
            ["room.rang", { channel_id: channelA, newest_message_id: 11, writers: [{ alias: sam, message_id: 11 }] }]
        ])("%s brings it within the repair's wait", async (event, payload) => {
            const h = await startedQuick();

            personal(h, event, payload);

            expect(await repaired(h)).toBe(1);
            expect(shownIds(h)).toEqual([10, 11]);
        });

        test("the answer to a save of what was read brings it", async () => {
            const h = await startedQuick();

            h.shell.seen(10);
            const before = h.saves.length;
            h.fireBlur();
            await settle();
            expect(h.saves.length).toBe(before + 1);
            h.saves[before].answer.resolve(fakeResponse(200, { read_cursor: 10, last_message_id: 11 }));

            expect(await repaired(h)).toBe(1);
            expect(shownIds(h)).toEqual([10, 11]);
        });

        test("the room's own copy arriving after the signal asks for nothing", async () => {
            const h = await startedQuick();

            personal(h, "dm.preview", { channel_id: channelA, message_id: 11, preview: "m11", sent_at: "2026-09-23T10:01:00Z", sender: null, is_own: false });
            channelEvent(h, "message.created", { ...lost, rev: 6 });

            expect(await repaired(h)).toBe(0);
            expect(shownIds(h)).toEqual([10, 11]);
        });

        test("a signal for a room not on screen reads no room", async () => {
            const h = await startedQuick();

            personal(h, "channel.unread", { channel_id: neverOpened, message_id: 11 });

            expect(await repaired(h)).toBe(0);
            expect(h.history[neverOpened]).toBeUndefined();
        });
    });

    test("a sidebar row ahead of the open room repairs it after the random wait, and a room never opened is never read", async () => {
        const h = await startedAt(5);
        jest.spyOn(Math, "random").mockReturnValue(0);
        h.bootstrap.value = { channels: [row(channelA, 9), row(neverOpened, 40)], me: { blocked_aliases: [] } };

        personal(h, "channel.unread", { channel_id: "c00000ff-0000-4000-8000-000000000000", last_message_id: 1 });
        await settle();
        await new Promise(resolve => setTimeout(resolve, 0));
        await settle();

        expect(h.history[channelA]?.length).toBe(1);
        expect(h.history[neverOpened]).toBeUndefined();
        await answerAt(h, 9);
        expect(h.shell.timelines.state(channelA).rev).toBe(9);
    });

    test("a sidebar read asked before a live event that it predates is not taken as the room going backwards", async () => {
        const h = await startedAt(5);
        jest.spyOn(Math, "random").mockReturnValue(0);
        h.heldBootstraps.value = [];
        personal(h, "channel.unread", { channel_id: "c00000ff-0000-4000-8000-000000000000", last_message_id: 1 });
        await settle();

        channelEvent(h, "message.edited", { id: 10, channel_id: channelA, body: "changed", pieces: null, edited_at: "2026-09-23T10:02:00Z", rev: 6 });
        // any read asked after the edit finds the room where the edit left it
        h.bootstrap.value = { channels: [row(channelA, 6)], me: { blocked_aliases: [] } };
        h.heldBootstraps.value[0].resolve(fakeResponse(200, { channels: [row(channelA, 5)], me: { blocked_aliases: [] } }));
        h.heldBootstraps.value = null;
        await settle();
        await new Promise(resolve => setTimeout(resolve, 0));
        await settle();

        expect(h.history[channelA]?.length ?? 0).toBe(0);
        expect(h.shell.timelines.state(channelA).rev).toBe(6);
    });
});

// Typing rides the same two topics as everything else but is no change to anything held: it goes
// to the presence alone, before the mask, the threads, the timeline or the sender read it.
describe("typing", () => {
    const anna = "a0000001-0000-4000-8000-000000000000";
    const groupRow = { channel_id: channelA, room_kind: "group", title: "Room", is_member: true, can_post: true, last_message_id: 10, last_message_preview: "m10", is_unread: false, rev: 5 } as unknown as SidebarRow;

    async function typingStarted(row: Partial<SidebarRow> = {}): Promise<ReturnType<typeof build>> {
        const h = build();
        // the shortest first wait the settings take, so a turn's first signal goes a moment after its first key
        h.exchangeSettings.value = { limits: { ...platformLimits, typing_first_after_ms: 1 }, flags: { typing: true }, routes: { region: "us-east-1" } };
        h.listAnswers.chat_list_threads = { threads: [], has_more: false };
        h.listAnswers.chat_list_mentions = { mentions: [], has_more: false };
        h.bootstrap.value = { channels: [{ ...groupRow, ...row }], me: { blocked_aliases: [] } };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        while (h.history[channelA]?.length) {
            answerHistory(h, channelA, 10);
            await settle();
        }
        return h;
    }

    function channelEvent(h: ReturnType<typeof build>, event: string, payload: Record<string, unknown>): void {
        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event, payload });
    }

    const typing = { channel_id: channelA, parent_id: null, person_alias_guid: anna, id: "sig-1", after: 10 };

    /** The turn's first wait passes, and what it set going settles. */
    async function firstWait(): Promise<void> {
        await new Promise(resolve => setTimeout(resolve, 5));
        await settle();
    }

    afterEach(() => {
        jest.restoreAllMocks();
    });

    test("on the conversation topic it reaches the presence and nothing that holds messages, and opens no gap", async () => {
        const h = await typingStarted();
        const held = h.shell.timelines.state(channelA).rev;
        const timeline = jest.spyOn(h.shell.timelines, "applyEvent");
        const threads = jest.spyOn(h.shell.threads, "applyEvent");
        const landed = jest.spyOn(h.shell.sender, "landed");

        channelEvent(h, "typing", typing);
        await settle();

        expect(h.shell.presence.state.typists[channelA]).toEqual([anna]);
        expect(h.shell.presence.typingIn(channelA)).toMatchObject({ names: "Someone", sentence: "Someone is typing…" });
        expect(timeline).not.toHaveBeenCalled();
        expect(threads).not.toHaveBeenCalled();
        expect(landed).not.toHaveBeenCalled();
        expect(h.shell.timelines.state(channelA).rev).toBe(held);
        expect(h.history[channelA]?.length ?? 0).toBe(0);
    });

    test("on the personal topic it reaches the presence and never the sidebar's rows", async () => {
        const h = await typingStarted();
        const rows = jest.spyOn(h.shell.channels, "applyPersonalEvent");
        const mentions = jest.spyOn(h.shell.mentions, "applyPersonalEvent");

        personal(h, "typing", typing);
        await settle();

        expect(h.shell.presence.state.typists[channelA]).toEqual([anna]);
        expect(rows).not.toHaveBeenCalled();
        expect(mentions).not.toHaveBeenCalled();
    });

    test("the typist's message takes them off the line at once", async () => {
        const h = await typingStarted();
        channelEvent(h, "typing", typing);

        channelEvent(h, "message.created", { id: 11, channel_id: channelA, person_alias_guid: anna, message_type: "text", body: "hi", created_at: "2026-09-23T10:01:00Z", parent_id: null, rev: 6 });
        await settle();

        expect(h.shell.presence.state.typists[channelA] ?? []).toEqual([]);
    });

    // Her message 10 came in the first page, never live; a signal she sent before it, arriving
    // late, is still judged by it, as after a reconnect or a reopen.
    test("a signal sent before the typist's message that a page brought is dropped, and one after it shows", async () => {
        const h = await typingStarted();

        channelEvent(h, "typing", { ...typing, after: 9 });
        await settle();
        expect(h.shell.presence.state.typists[channelA] ?? []).toEqual([]);

        channelEvent(h, "typing", { ...typing, after: 10 });
        await settle();
        expect(h.shell.presence.state.typists[channelA]).toEqual([anna]);
    });

    // A missed signal costs at most one expiry, and her message the catch-up brings ends her typing.
    test("the conversation's topic joined again keeps every typist", async () => {
        const h = await typingStarted();
        channelEvent(h, "typing", typing);

        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();

        expect(h.shell.presence.state.typists[channelA]).toEqual([anna]);
    });

    // The newest page says who is typing, so a conversation opened while someone types shows them
    // with no Realtime event; a page that brings her newer message ends the typing a signal before it named.
    test("a newest page's typists are drawn with no motion recorded, and a later page bringing her newer message ends her", async () => {
        const h = build();
        h.exchangeSettings.value = { limits: platformLimits, flags: { typing: true }, routes: { region: "us-east-1" } };
        h.listAnswers.chat_list_threads = { threads: [], has_more: false };
        h.listAnswers.chat_list_mentions = { mentions: [], has_more: false };
        h.bootstrap.value = { channels: [groupRow], me: { blocked_aliases: [] } };
        const starting = h.shell.start();
        await settle();
        const first = h.history[channelA]?.shift();
        first?.resolve(fakeResponse(200, { ...page(10), typing: [{ person_alias_guid: anna, after: 10, age_ms: 1000 }] }));
        await starting;
        await settle();

        expect(h.shell.presence.state.typists[channelA]).toEqual([anna]);
        expect(h.shell.motion.typingOf(channelA)).toBeUndefined();

        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        while (h.history[channelA]?.length) {
            answerHistory(h, channelA, 11);
            await settle();
        }

        expect(h.shell.presence.state.typists[channelA]).toBeUndefined();
        expect(h.shell.motion.typingOf(channelA)?.ended?.cause).toBe("overtaken");
    });

    // The live handler records her arrival, then presence ends her typing as sent: the two side by
    // side, so the view grows the bubble into her message.
    test("the typist's live message is recorded as the handoff, its arrival just before the typing's end", async () => {
        const h = await typingStarted();
        channelEvent(h, "typing", typing);

        channelEvent(h, "message.created", { id: 11, channel_id: channelA, person_alias_guid: anna, message_type: "text", body: "hi", created_at: "2026-09-23T10:01:00Z", parent_id: null, rev: 6 });
        await settle();

        const arrival = h.shell.motion.of("k:11")?.arrival;
        expect(arrival?.how).toBe("handoff");
        expect(h.shell.motion.typingOf(channelA)?.ended).toEqual({ seq: (arrival?.seq ?? 0) + 1, cause: "sent" });
    });

    test("the person's typing goes to the typing route pinned to the database's region, naming the newest message the timeline holds", async () => {
        const h = await typingStarted();

        h.shell.presence.typed(channelA, null, "H");
        await firstWait();

        expect(h.typingCalls.map(c => c.body)).toEqual([{ p_channel_id: channelA, p_parent_id: null, p_after: 10, p_client: h.exchangeBodies[0]?.client_id }]);
        expect(h.typingCalls[0].headers["x-region"]).toBe("us-east-1");
    });

    // The row's newest can be ahead of the timeline (a live copy only the sidebar heard) or behind
    // it (a row read before the newest page), and the signal names the larger either way.
    test.each([
        [12, 12],
        [5, 10]
    ])("with the row's newest at %i and the timeline's at 10 the signal names %i", async (rowNewest, expected) => {
        const h = await typingStarted({ last_message_id: rowNewest });

        h.shell.presence.typed(channelA, null, "H");
        await firstWait();

        expect(h.typingCalls.map(c => c.body.p_after)).toEqual([expected]);
    });

    function rootOf(id: number): Record<string, unknown> {
        return { id, person_alias_guid: anna, message_type: "text", body: `m${id}`, created_at: "2026-09-23T10:00:00Z" };
    }

    /** Opens thread 40, answering its first page with the replies named. */
    async function threadOpened(h: ReturnType<typeof build>, replies: number[]): Promise<void> {
        const opening = h.shell.threads.openThread(channelA, 40);
        await settle();
        h.saves[h.saves.length - 1].answer.resolve(fakeResponse(200, {
            root: rootOf(40), messages: replies.map(rootOf), read_cursor: null, unread_count: 0, following: true, has_more: false
        }));
        await opening;
        await settle();
    }

    test("a thread's signal names its newest reply held, and its root when it holds none", async () => {
        const h = await typingStarted();
        await threadOpened(h, [41, 44]);
        h.shell.presence.typed(channelA, 40, "H");
        await firstWait();

        const empty = await typingStarted();
        await threadOpened(empty, []);
        empty.shell.presence.typed(channelA, 40, "H");
        await firstWait();

        expect(h.typingCalls.map(c => c.body)).toEqual([{ p_channel_id: channelA, p_parent_id: 40, p_after: 44, p_client: h.exchangeBodies[0]?.client_id }]);
        expect(empty.typingCalls.map(c => c.body)).toEqual([{ p_channel_id: channelA, p_parent_id: 40, p_after: 40, p_client: empty.exchangeBodies[0]?.client_id }]);
    });

    // Until the thread's first page lands its replies are not held, so a signal would name the
    // root, below a reply of the person's own that viewers already heard, and they would drop it.
    test("no signal goes from a thread whose first page is still on its way, and the next change after it lands does", async () => {
        const h = await typingStarted();
        const opening = h.shell.threads.openThread(channelA, 40);
        await settle();

        h.shell.presence.typed(channelA, 40, "H");
        await firstWait();
        expect(h.typingCalls).toEqual([]);

        h.saves[h.saves.length - 1].answer.resolve(fakeResponse(200, {
            root: rootOf(40), messages: [rootOf(44)], read_cursor: null, unread_count: 0, following: true, has_more: false
        }));
        await opening;
        await settle();
        h.shell.presence.typed(channelA, 40, "Hi");
        await settle();
        expect(h.typingCalls.map(c => c.body.p_after)).toEqual([44]);
    });

    test("a reply still sending in a thread holds that thread's signals and not the conversation's", async () => {
        const h = await typingStarted();
        await threadOpened(h, [41]);
        h.heldSends.value = [];
        void (h.shell as unknown as { sendReply: (rootId: number, body: string, isShownInChannel: boolean) => Promise<void> })
            .sendReply(40, "on my way", false);
        await settle();

        h.shell.presence.typed(channelA, 40, "H");
        h.shell.presence.typed(channelA, null, "H");
        await firstWait();

        expect(h.typingCalls.map(c => c.body.p_parent_id)).toEqual([null]);
        h.heldSends.value[0].resolve();
        await settle();
    });

    // A send ends the person's turn, so the next message's first signal goes after the first wait
    // rather than the interval: the platform passes it as a new turn.
    test("a send ends the person's typing turn in its place, and the next message's first signal goes after the first wait", async () => {
        const h = await typingStarted();
        h.shell.presence.typed(channelA, null, "H");
        await firstWait();

        void (h.shell as unknown as { send: (body: string) => Promise<void> }).send("Hi");
        await settle();
        h.shell.presence.typed(channelA, null, "n");
        await firstWait();

        expect(h.typingCalls).toHaveLength(2);
    });

    test("someone blocked on another tab leaves the line at once", async () => {
        const h = await typingStarted();
        channelEvent(h, "typing", typing);
        expect(h.shell.presence.state.typists[channelA]).toEqual([anna]);

        h.blocksAnswer.value = { people: [{ person_alias_guid: anna, nick_name: "Ada", last_name: "Reyes", avatar_url: null }], blocked_aliases: [anna] };
        h.bootstrap.value = { channels: [groupRow], me: { blocked_aliases: [anna] } };
        personal(h, "blocks.changed", { id: "e1" });
        await settle();

        expect(h.shell.presence.state.typists[channelA] ?? []).toEqual([]);
    });

    test("a stopped shell shows no one typing and sends nothing", async () => {
        const h = await typingStarted();
        channelEvent(h, "typing", typing);

        await h.shell.stop();
        h.shell.presence.typed(channelA, null, "H");
        await settle();

        expect(h.shell.presence.state.typists).toEqual({});
        expect(h.typingCalls).toEqual([]);
    });
});

// The owner's check asks whether the platform answered at all: a read answered with one of our
// codes reached it, and that refusal is the place's own to tell, never the whole chat's.
describe("the connection owner's check", () => {
    beforeEach(() => {
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"], now: 0 });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
    });

    afterEach(() => {
        jest.restoreAllMocks();
        jest.useRealTimers();
    });

    const maintenance = { status: 400, body: { code: "P0001", message: "rpc.maintenance", details: null, hint: "Chat is down for maintenance. Try again later." } };

    async function advance(milliseconds: number): Promise<void> {
        await jest.advanceTimersByTimeAsync(milliseconds);
        await settle();
    }

    test("a first sidebar refused with one of our codes keeps the list's own failure: no state at 10 s, and no page load after", async () => {
        const h = build({ linkedChannelId: null });
        h.bootstrapRefusal.value = sidebarRefused;

        void h.shell.start();
        await advance(60_000);

        expect(h.shell.channels.loadState).toBe("failed");
        expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
        expect(h.counts.bootstraps).toBe(1);
        expect(h.probes).toEqual([]);
    });

    // A slow first sidebar outlasts the 10 s wait, so the state shows and its try is the owner's
    // check, a sidebar read of its own that follows the one still out. The page load waits for the
    // list's first rows, whichever read brings them, and opens the first room once.
    test("a first load still out when the state's try comes has the check's read follow it: one history read", async () => {
        const h = build({ linkedChannelId: null });
        // signed in at 2 s, so the sidebar read is still inside its own 10 s limit at 11 s
        h.exchangeDelayMs.value = 2_000;
        h.heldBootstraps.value = [];

        void h.shell.start();
        await advance(11_000);
        expect(h.shell.state.connection.isFirstLoad).toBe(true);
        expect(h.heldBootstraps.value).toHaveLength(1);

        // the state's try comes, and its check asks its own read behind the one held
        h.shell.connection.retry();
        await settle();
        h.heldBootstraps.value[0].resolve(fakeResponse(200, { channels: [{ channel_id: channelB } as SidebarRow] }));
        await settle();
        expect(h.heldBootstraps.value).toHaveLength(2);

        h.heldBootstraps.value[1].resolve(fakeResponse(200, { channels: [{ channel_id: channelB } as SidebarRow] }));
        await settle();
        answerHistory(h, channelB, 10);
        await advance(1_000);

        expect(h.heldBootstraps.value).toHaveLength(2);
        expect(h.historyCalls).toHaveLength(1);
        expect(h.shell.state.activeChannelId).toBe(channelB);
        expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
        await h.shell.stop();
    });

    // The first load is the sidebar's: a room that opens beside a first sidebar the connection may
    // have failed answers nothing for it, so the centred state holds until the owner's check reads
    // the list, and the room stays chosen as the rows draw.
    test("a known room that opens beside a first sidebar answered 503 keeps the centred state, and Try again draws the rows with the room kept", async () => {
        const h = build();
        h.bootstrapRefusal.value = { status: 503, body: {} };

        void h.shell.start();
        await advance(0);
        answerHistory(h, channelA, 10);
        await advance(0);

        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.shell.channels.loadState).toBe("loading");
        expect(h.shell.state.connection).toEqual(expect.objectContaining({ isFirstLoad: true }));
        expect(h.shell.state.connection.cause).not.toBe("ok");

        h.bootstrapRefusal.value = null;
        h.bootstrap.value = { channels: [{ channel_id: channelA } as SidebarRow, { channel_id: channelB } as SidebarRow] };
        h.shell.connection.retry();
        await advance(0);
        for (let reads = 0; reads < 3 && h.history[channelA]?.length; reads++) {
            answerHistory(h, channelA, 10);
            await advance(0);
        }

        expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
        expect(h.shell.channels.listed.map(row => row.channel_id)).toEqual([channelA, channelB]);
        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.shell.timelines.state(channelA).messages.map(m => m.id)).toEqual([10]);
        await h.shell.stop();
    });

    // With no room chosen the page load waits for the list's first rows, whichever read brings
    // them: the owner's check under the state, which then opens the first row once.
    test("a first visit whose sidebar cannot reach the platform waits, opening, under the centred state, and recovery opens the first row once", async () => {
        const h = build({ linkedChannelId: null });
        h.bootstrap.value = new TypeError("Failed to fetch");

        void h.shell.start();
        await advance(0);

        expect(h.shell.state.connection).toEqual(expect.objectContaining({ isFirstLoad: true }));
        expect(h.shell.state.isOpening).toBe(true);

        h.bootstrap.value = { channels: [{ channel_id: channelB } as SidebarRow, { channel_id: channelC } as SidebarRow] };
        h.shell.connection.retry();
        await advance(0);
        answerHistory(h, channelB, 20);
        await advance(0);

        expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
        expect(h.shell.state.activeChannelId).toBe(channelB);
        expect(h.shell.state.isOpening).toBe(false);
        expect(h.historyCalls.map(call => call.p_channel_id)).toEqual([channelB]);
        // the state gave the first screen its place, so the rows and the room draw with no veil
        expect(h.shell.reveal.state).toEqual(expect.objectContaining({ isSidebarRevealed: true, isMainRevealed: true, isSkeletonShown: false }));
        await h.shell.stop();
    });

    // The first load ends once the first sidebar has answered, with rows or our code, and stays
    // ended: the list's Try again reads it once more, but an outage that read meets is the strip's
    // over the room on screen, never the centred state in the chat's place.
    test("a list Try again that meets a dropped network after the first sidebar answered with our code keeps the room, the outage no first load", async () => {
        const h = build();
        h.bootstrapRefusal.value = sidebarRefused;

        void h.shell.start();
        await advance(0);
        answerHistory(h, channelA, 10);
        await advance(0);

        expect(h.shell.channels.loadState).toBe("failed");
        expect(h.shell.state.connection.cause).toBe("ok");

        h.bootstrapRefusal.value = null;
        h.bootstrap.value = new TypeError("Failed to fetch");
        h.shell.channels.retryLoad();
        await advance(0);

        expect(h.shell.state.connection.cause).not.toBe("ok");
        expect(h.shell.state.connection.isFirstLoad).toBe(false);
        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.shell.timelines.state(channelA).messages.map(m => m.id)).toEqual([10]);
        await h.shell.stop();
    });

    // The list's wait for its first rows follows the read now loading, not the first load's end: a
    // first visit the sidebar answered with our code, then a Try again that meets an outage, still
    // opens the first row once the connection check's rows land, and shows the strip meanwhile.
    test("a first visit answered with our code whose list Try again meets an outage shows the strip, and the check's rows open the first row", async () => {
        const h = build({ linkedChannelId: null });
        h.bootstrapRefusal.value = sidebarRefused;

        void h.shell.start();
        await advance(0);
        expect(h.shell.channels.loadState).toBe("failed");

        h.bootstrapRefusal.value = null;
        h.bootstrap.value = new TypeError("Failed to fetch");
        h.shell.channels.retryLoad();
        await advance(0);

        expect(h.shell.state.connection.cause).not.toBe("ok");
        expect(h.shell.state.connection.isFirstLoad).toBe(false);

        h.bootstrap.value = { channels: [{ channel_id: channelB } as SidebarRow, { channel_id: channelC } as SidebarRow] };
        h.shell.connection.retry();
        await advance(0);
        for (let reads = 0; reads < 3 && h.history[channelB]?.length; reads++) {
            answerHistory(h, channelB, 20);
            await advance(0);
        }

        expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
        expect(h.shell.channels.listed.map(row => row.channel_id)).toEqual([channelB, channelC]);
        expect(h.shell.state.activeChannelId).toBe(channelB);
        expect(h.shell.timelines.state(channelB).messages.map(m => m.id)).toEqual([20]);
        await h.shell.stop();
    });

    // A first visit waits for the list's rows through the outage, and the person may choose a room
    // meanwhile, a push's tap or a tap of their own: once the rows land, the load opens nothing over
    // the room they chose.
    test("a first visit waiting through an outage opens no first row over a room the person chose meanwhile", async () => {
        const h = build({ linkedChannelId: null });
        h.bootstrap.value = new TypeError("Failed to fetch");

        void h.shell.start();
        await advance(0);
        expect(h.shell.state.connection).toEqual(expect.objectContaining({ isFirstLoad: true }));

        void h.shell.selectChannel(channelC);
        await advance(0);

        h.bootstrap.value = { channels: [{ channel_id: channelB } as SidebarRow, { channel_id: channelC } as SidebarRow] };
        h.shell.connection.retry();
        await advance(0);
        for (let reads = 0; reads < 3 && h.history[channelC]?.length; reads++) {
            answerHistory(h, channelC, 30);
            await advance(0);
        }

        expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
        expect(h.shell.state.activeChannelId).toBe(channelC);
        expect(h.shell.timelines.state(channelC).messages.map(m => m.id)).toEqual([30]);
        expect(h.historyCalls.map(call => call.p_channel_id)).not.toContain(channelB);
        expect(h.shell.state.isOpening).toBe(false);
        await h.shell.stop();
    });

    // Ten seconds with the list unanswered shows the centred state though the room has opened: a
    // room's answer is its own, never the first load's.
    test("ten seconds with the room open and the first sidebar unanswered shows the centred state", async () => {
        const h = build();
        // signed in at 2 s, so the sidebar read is still inside its own 10 s limit at 11 s
        h.exchangeDelayMs.value = 2_000;
        h.heldBootstraps.value = [];

        void h.shell.start();
        await advance(2_000);
        answerHistory(h, channelA, 10);
        await advance(9_000);

        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(h.shell.timelines.state(channelA).messages.map(m => m.id)).toEqual([10]);
        expect(h.shell.state.connection).toEqual(expect.objectContaining({ isFirstLoad: true }));
        expect(h.shell.state.connection.cause).not.toBe("ok");
        await h.shell.stop();
    });

    // The centred state takes the chat's place on the first load, so the first load's veil and its
    // skeleton yield to it as it turns on: its Try again is never under them.
    test("the first load's veil yields to the centred state as it turns on", async () => {
        const h = build({ linkedChannelId: null });
        h.bootstrap.value = new Error("offline");

        void h.shell.start();
        await advance(0);

        expect(h.shell.state.connection.isFirstLoad).toBe(true);
        expect(h.shell.reveal.state).toEqual(expect.objectContaining({ isSidebarRevealed: true, isMainRevealed: true, isSkeletonShown: false }));
    });

    test("in maintenance, the network coming back closes the state at the first try, whose read the maintenance refused", async () => {
        const h = await started();
        h.bootstrapRefusal.value = maintenance;

        h.fireOffline();
        await settle();
        expect(h.shell.state.connection.cause).toBe("offline");

        h.fireOnline();
        await advance(2_000);

        expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
        await h.shell.stop();
    });
});

// A start the platform cannot answer yet stays on the first load's veil and keeps trying, saying it
// is connecting once a try has failed and a second has passed, in gentler words the longer it
// waits; only a refusal says chat could not start. The page load runs once, at sign-in.
describe("a start the platform cannot answer yet", () => {
    beforeEach(() => {
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"], now: 0 });
        // every wait at the middle of its range, so each try has one time
        jest.spyOn(Math, "random").mockReturnValue(0.5);
    });

    afterEach(() => {
        jest.restoreAllMocks();
        jest.useRealTimers();
    });

    const busy = (retryAfter: number): ExchangeAnswer => ({ status: 503, retryAfter, code: "rpc.unavailable" });

    /** Moves the clock and lets everything the timers started run on. */
    async function advance(milliseconds: number): Promise<void> {
        await jest.advanceTimersByTimeAsync(milliseconds);
        await settle();
    }

    test("a first exchange answering 503 then 200 stays starting, never failed, and starts the live connection once", async () => {
        const h = build();
        h.exchangeAnswers.value = [busy(4)];
        const phases: string[] = [];

        const starting = h.shell.start();
        await advance(3999);
        phases.push(h.shell.state.phase);
        expect(h.counts.clients).toBe(0);
        expect(h.historyCalls).toEqual([]);

        await advance(1);
        phases.push(h.shell.state.phase);
        answerHistory(h, channelA, 10);
        await starting;

        expect(phases).toEqual(["starting", "ready"]);
        expect(h.exchangeTimes).toEqual([0, 4000]);
        expect(h.counts.clients).toBe(1);
        expect(h.shell.state.activeChannelId).toBe(channelA);
    });

    // The start has one stage of words, connecting, from a second after a failed try; at 10 s
    // with nothing drawn the whole chat's state shows centred in their place, trouble on our side
    // here as Rock answers its probe, and the start's own tries go on until one passes.
    test("says it is connecting from a second after a failed try, then the whole chat's centred state at 10 s, and keeps its words once ready", async () => {
        const h = build();
        h.isRockReached.value = true;
        h.exchangeAnswers.value = [busy(30), busy(30), busy(30), busy(30), busy(30)];

        const starting = h.shell.start();
        await advance(999);
        expect(h.shell.state.startWait).toBeNull();
        await advance(1);
        expect(h.shell.state.startWait).toBe("connecting");

        await advance(8999);
        expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
        await advance(1);
        expect(h.shell.state.connection).toEqual({ cause: "ourSide", isFirstLoad: true, isTrying: false });
        expect(h.probes).toEqual([expect.objectContaining({ method: "HEAD" })]);

        await advance(110000);
        expect(h.shell.state.startWait).toBe("connecting");
        expect(h.shell.state.connection.cause).toBe("ourSide");
        expect(h.exchangeTimes).toEqual([0, 30000, 60000, 90000, 120000]);

        // the sixth try, at 150 s, passes
        await advance(30000);
        expect(h.shell.state.phase).toBe("ready");
        expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
        answerHistory(h, channelA, 10);
        await starting;

        // the veil leaving carries the words it had, so they never change just before it goes
        expect(h.shell.state.startWait).toBe("connecting");
    });

    // The state the start's second failed try shows stands over the first load's veil, which
    // nothing lifts before sign-in: once the start signs in the state closes and the first screen
    // reveals whole, as for a start that never failed, never an empty column filling in.
    test("a start refused twice shows the centred state over the veil, which lifts only with the first screen once signed in", async () => {
        const h = build();
        h.isRockReached.value = true;
        h.exchangeAnswers.value = [busy(2), busy(2)];

        const starting = h.shell.start();
        await advance(2000);

        expect(h.shell.state.connection).toEqual({ cause: "ourSide", isFirstLoad: true, isTrying: false });
        expect(h.shell.reveal.state).toEqual(expect.objectContaining({ isReleased: false, isSidebarRevealed: false, isMainRevealed: false, isSkeletonShown: true }));

        // the third try, at 4 s, signs in; the room's first page is still out
        await advance(2000);
        expect(h.shell.state.phase).toBe("ready");
        expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
        expect(h.shell.reveal.state.isMainRevealed).toBe(false);

        answerHistory(h, channelA, 10);
        await starting;
        await advance(0);

        expect(h.shell.reveal.state).toEqual(expect.objectContaining({ isSidebarRevealed: true, isMainRevealed: true, isSkeletonShown: false }));
    });

    test("a first try that fails after the first second says it is connecting then, not before", async () => {
        const h = build();
        h.heldExchange.value = deferred<void>();
        h.exchangeAnswers.value = [busy(4)];

        void h.shell.start();
        await advance(1500);
        expect(h.shell.state.startWait).toBeNull();

        const held = h.heldExchange.value;
        h.heldExchange.value = null;
        held.resolve();
        await advance(0);

        expect(h.shell.state.startWait).toBe("connecting");
        await h.shell.stop();
    });

    test("a first try with no answer at all says it is connecting at 2.5 s, and a start answering at 2.4 s never does", async () => {
        const h = build();
        h.heldExchange.value = deferred<void>();
        void h.shell.start();
        await advance(2499);
        expect(h.shell.state.startWait).toBeNull();
        await advance(1);
        expect(h.shell.state.startWait).toBe("connecting");
        await h.shell.stop();

        const quick = build();
        quick.heldExchange.value = deferred<void>();
        const starting = quick.shell.start();
        await advance(2400);
        quick.heldExchange.value.resolve();
        await advance(0);
        answerHistory(quick, channelA, 10);
        await starting;
        await advance(200000);

        expect(quick.shell.state.phase).toBe("ready");
        expect(quick.shell.state.startWait).toBeNull();
    });

    test("a refusal after tries that could pass ends failed, with the sentence it always had and nothing left scheduled", async () => {
        const h = build();
        h.exchangeAnswers.value = [busy(2), { status: 401, code: "auth.invalid_token" }];

        const starting = h.shell.start();
        await advance(2000);
        await starting;

        expect(h.shell.state.phase).toBe("failed");
        expect(refusalMessage(h.shell.state.phase, h.shell.state.gate)).toBe("Chat could not start. Try again later, and let your organization know if this keeps happening.");
        expect(jest.getTimerCount()).toBe(0);
        await advance(600000);
        expect(h.exchangeTimes).toEqual([0, 2000]);
    });

    // A dropped live connection says nothing of whether chat reaches its server, so it turns no
    // state on; the page polls instead, and its reads are answered here.
    test("after a start that waited, a dropped connection shows no state, and the start's words never change", async () => {
        const h = build();
        h.exchangeAnswers.value = [busy(2)];
        const starting = h.shell.start();
        await advance(2000);
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        const open = topicOf(h, channelTopic(tenant, channelA));
        open.status?.("SUBSCRIBED");
        await settle();
        expect(h.shell.state.startWait).toBe("connecting");

        open.status?.("CHANNEL_ERROR", new Error("channel error: connection lost"));
        await advance(30000);

        expect(h.shell.state.connection).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
        expect(h.shell.state.phase).toBe("ready");
        expect(h.shell.state.startWait).toBe("connecting");
    });

    test("desktop Turn off is intentional from the click until the next Turn on", async () => {
        const h = await started({ push: { ...fakeBrowserPush({ value: "denied" }), desktopDevice: async () => ({ token: "local", id: "device" }) } });
        expect(h.shell.state.push).toBe("on");
        const turning = h.shell.turnOffPush();
        expect(h.shell.state.push).toBe("off");
        await turning;
        expect(h.shell.state.push).toBe("off");
        await h.shell.turnOnPush();
        expect(h.shell.state.push).toBe("on");
        await h.shell.stop();
    });

    test("desktop retries startup, registration and refresh while hidden without a read or presence", async () => {
        const h = build({ push: { ...fakeBrowserPush({ value: "denied" }), desktopDevice: async () => ({ token: "local", id: "device" }) } });
        h.exchangeSettings.value = { limits: { ...platformLimits, presence_idle_seconds: 600 }, flags: { online: true } };
        h.pageDocument.visibilityState = "hidden";
        h.exchangeAnswers.value = ["unreachable"];
        h.deviceAnswer.value = { status: 503, body: { code: "rpc.unavailable", message: "unavailable" } };
        void h.shell.start();
        await advance(750);
        expect(h.exchangeTimes).toEqual([0, 750]);
        answerHistory(h, channelA, 10);
        await advance(100);
        expect(h.deviceCalls).toHaveLength(1);
        expect(h.shell.state.push).toBe("offered");
        // chat_get_channel reads room facts once at open. Cursor writes go to saves.
        expect(h.channelReads.shift()).toBe(channelA);
        const cursor = h.shell.channels.rowOf(channelA)?.read_cursor;
        h.shell.seen(10);
        h.fireBlur();
        await advance(750);
        expect(h.deviceCalls).toHaveLength(2);
        await advance(1300);
        expect(h.deviceCalls).toHaveLength(2);
        h.deviceAnswer.value = { status: 200, body: {} };
        await advance(5000);
        expect(h.deviceCalls).toHaveLength(3);
        expect(h.shell.state.push).toBe("on");
        const own = topicOf(h, personalTopic(tenant, person));
        expect(h.shell.state.isPersonalJoined).toBe(false);
        own.status?.("SUBSCRIBED");
        expect(h.shell.state.isPersonalJoined).toBe(true);
        h.exchangeAnswers.value = ["unreachable"];
        await advance(300000);
        h.listAnswers.chat_get_thread_history = {
            root: page(10).messages[0], messages: [{ ...page(11).messages[0], parent_id: 10 }], has_more: false, following: true, read_cursor: 10
        };
        await h.shell.threads.openThread(channelA, 10);
        expect(h.shell.threads.state.thread?.replies[0]?.id).toBe(11);
        h.shell.threads.seen(11);
        h.shell.seen(11);
        h.fireShown();
        h.fireBlur();
        await advance(1000);
        expect(h.saves).toEqual([]);
        expect(h.shell.channels.rowOf(channelA)?.read_cursor).toBe(cursor);
        expect(h.exchangeBodies.every(body => body === null)).toBe(true);
        own.status?.("CHANNEL_ERROR", new Error("connection lost"));
        expect(h.shell.state.isPersonalJoined).toBe(false);
        expect(h.exchangeTimes).toEqual([0, 750, 210750, 211500]);
        expect(h.statusCalls).toEqual([]);
        // the first join came seconds after the start, so the open room's facts were read once more
        expect(h.channelReads).toEqual([channelA]);
        await h.shell.stop();
    });

    test("putting the desktop away ends its visible beat and a refresh cannot bring it back", async () => {
        const h = build({ push: { ...fakeBrowserPush({ value: "denied" }), desktopDevice: async () => ({ token: "local", id: "device" }) } });
        h.exchangeSettings.value = { limits: { ...platformLimits, presence_idle_seconds: 600 }, flags: { online: true } };
        const starting = h.shell.start();
        await advance(0);
        answerHistory(h, channelA, 10);
        await starting;
        const hear = jest.fn();
        h.shell.listenForAlerts!(hear);
        h.pageDocument.visibilityState = "hidden";
        h.fireShown();
        await advance(210000);
        expect(h.exchangeBodies[0]?.client_id).toBeTruthy();
        expect(h.exchangeBodies.slice(1)).toEqual([null]);
        expect(h.statusCalls).toEqual([{ body: { p_client: h.exchangeBodies[0]?.client_id, p_change: { client: "leave", idle_seconds: 0 } }, keepalive: true }]);
        personal(h, "push.alert", { device_id: "other" });
        expect(hear).not.toHaveBeenCalled();
        personal(h, "push.alert", { device_id: "device" });
        expect(hear).toHaveBeenCalledTimes(1);
        h.mintGate.value = "sign_in_required";
        await advance(210000);
        expect(h.shell.state.gate).toBe("sign_in_required");
        expect(h.shell.state.phase).toBe("refused");
        expect(hear.mock.calls[0][1]()).toBe(false);
        await h.shell.stop();
    });

    // The network coming back is the one sign the try can pass now, so the whole chat's state,
    // on since the second failed try, tries within a second, at a random point so a church's
    // devices coming back together do not all ask in one moment. A hidden page asks nothing of
    // anyone: a wait that ends while it is hidden holds its try, which runs within a second of
    // being shown.
    test("the network coming back brings the next try within a second, and so does the page shown, but a page hidden holds its try until shown", async () => {
        // waits of 0.75, 1.5 and 3 s, then a fourth failure at 5.25 s waits 6 s, to 11.25 s
        const failing = (): ReturnType<typeof build> => {
            const h = build();
            h.exchangeAnswers.value = ["unreachable", "unreachable", "unreachable", "unreachable"];
            void h.shell.start();
            return h;
        };
        const onLine = jest.spyOn(navigator, "onLine", "get");

        // offline while the tries fail, so the waits began away, then back
        onLine.mockReturnValue(false);
        const online = failing();
        await advance(6250);
        onLine.mockReturnValue(true);
        expect(online.exchangeTimes).toEqual([0, 750, 2250, 5250]);
        online.fireOnline();
        await advance(749);
        expect(online.exchangeTimes).toEqual([0, 750, 2250, 5250]);
        await advance(1);
        expect(online.exchangeTimes).toEqual([0, 750, 2250, 5250, 7000]);
        await online.shell.stop();

        // hidden while the tries fail, then shown
        const shown = failing();
        shown.pageDocument.visibilityState = "hidden";
        const start = Date.now();
        await advance(6250);
        shown.pageDocument.visibilityState = "visible";
        shown.fireShown();
        shown.fireShown();
        await advance(750);
        // the first wait ended while hidden, so its try was held until the page was shown
        expect(shown.exchangeTimes).toEqual([start, start + 7000]);
        await shown.shell.stop();

        const hidden = failing();
        const hiddenStart = Date.now();
        await advance(6250);
        hidden.pageDocument.visibilityState = "hidden";
        hidden.fireShown();
        await advance(5000);
        expect(hidden.exchangeTimes.slice(-1)).toEqual([hiddenStart + 5250]);
        await advance(600000);
        expect(hidden.exchangeTimes.slice(-1)).toEqual([hiddenStart + 5250]);
        hidden.pageDocument.visibilityState = "visible";
        const shownAt = Date.now();
        hidden.fireShown();
        await advance(749);
        expect(hidden.exchangeTimes.slice(-1)).toEqual([hiddenStart + 5250]);
        await advance(1);
        expect(hidden.exchangeTimes.slice(-1)).toEqual([shownAt + 750]);
        await hidden.shell.stop();
    });

    // Being shown again never hurries a wait that began while the person watched. The network
    // coming back is another thing: it is the one sign a try can pass now, so it tries within a
    // second, however the wait began.
    test("a page watched the whole time is not hurried by being shown again, so flicking tabs never shortens the backoff", async () => {
        const h = build();
        h.exchangeAnswers.value = ["unreachable", "unreachable", "unreachable", "unreachable", "unreachable"];
        void h.shell.start();
        await advance(6250);

        h.fireShown();
        h.fireShown();
        await advance(4999);

        expect(h.exchangeTimes).toEqual([0, 750, 2250, 5250]);
        await advance(1);
        expect(h.exchangeTimes.slice(-1)).toEqual([11250]);

        await advance(1000);
        h.fireOnline();
        await advance(749);
        expect(h.exchangeTimes).toEqual([0, 750, 2250, 5250, 11250]);
        await advance(1);
        expect(h.exchangeTimes).toEqual([0, 750, 2250, 5250, 11250, 13000]);
        await h.shell.stop();
    });

    test("a try that runs past its deadline aborts the exchange's request, at the start and on a refresh, each carrying its reason's body", async () => {
        const starting = build();
        starting.heldExchange.value = deferred<void>();
        void starting.shell.start();
        await advance(9999);
        expect(starting.exchangeSignals[0]?.aborted).toBe(false);
        await advance(1);
        expect(starting.exchangeSignals[0]?.aborted).toBe(true);
        // the start's body, which names nobody
        expect(Object.keys(starting.exchangeBodies[0] ?? {}).sort()).toEqual(["client_id", "idle_seconds", "kind"]);
        await starting.shell.stop();

        const h = build();
        h.exchangeSettings.value = { limits: platformLimits, flags: { online: true } };
        const signedIn = h.shell.start();
        await advance(0);
        answerHistory(h, channelA, 10);
        await signedIn;
        await settle();
        h.heldExchange.value = deferred<void>();
        personal(h, "session.recheck", {});
        await settle();
        expect(h.exchangeSignals).toHaveLength(2);
        await advance(9999);
        expect(h.exchangeSignals[1]?.aborted).toBe(false);
        await advance(1);
        expect(h.exchangeSignals[1]?.aborted).toBe(true);
        // a recheck's body, the page's one id, naming nobody
        expect(h.exchangeBodies[1]).toEqual({ client_id: h.exchangeBodies[0]?.client_id, kind: "web", idle_seconds: 0 });
        await h.shell.stop();
    });

    test("a stop removes the page's listeners, so nothing it hears afterwards asks for a token", async () => {
        const h = build();
        h.exchangeAnswers.value = ["unreachable"];
        void h.shell.start();
        await advance(100);

        await h.shell.stop();
        h.fireOnline();
        h.fireShown();
        await advance(60000);

        expect(h.exchangeTimes).toEqual([0]);
    });

    test("a room asked for while starting is the room the page load opens at sign-in, the last one winning, with nothing opened before", async () => {
        const h = build();
        h.exchangeAnswers.value = [busy(4)];
        const starting = h.shell.start();
        await advance(1000);

        h.shell.relink(channelB);
        h.shell.relink(channelC);
        await advance(2000);
        expect(h.historyCalls).toEqual([]);
        expect(h.channelReads).toEqual([]);

        await advance(1000);
        answerHistory(h, channelC, 30);
        await starting;

        expect(h.historyCalls.map(c => c.p_channel_id)).toEqual([channelC]);
        expect(h.shell.state.activeChannelId).toBe(channelC);
    });

    // The frame draws the conversation over the list at first paint from this, before sign-in.
    test("names the room its page load opens first before sign-in: a link's or an early tap's, else the one remembered", () => {
        const key = rememberedChannelKey(tenant, person);
        expect(build({ linkedChannelId: null }).shell.openingRoom()).toBeNull();
        expect(build({ linkedChannelId: null, stored: { [key]: channelB } }).shell.openingRoom()).toBe(channelB);

        const linked = build({ linkedChannelId: channelA.toUpperCase(), stored: { [key]: channelB } });
        expect(linked.shell.openingRoom()).toBe(channelA);

        linked.shell.relink(channelC);
        expect(linked.shell.openingRoom()).toBe(channelC);
    });

    test("a start that waited tells the platform once, at ready, how long it took, how many tries and the words it reached; a start that did not tells nothing", async () => {
        const h = build();
        h.exchangeAnswers.value = [busy(4), busy(4)];
        const starting = h.shell.start();
        await advance(8000);
        answerHistory(h, channelA, 10);
        await starting;
        await settle();

        // in seconds, which a start of any length fits
        expect(h.reports.filter(r => r.p_kind === "start")).toEqual([{ p_kind: "start", p_code: "waited.connecting", p_count: 8, p_detail: "tries-3" }]);

        const quick = build();
        const quickStart = quick.shell.start();
        await advance(0);
        answerHistory(quick, channelA, 10);
        await quickStart;
        await settle();

        expect(quick.reports.filter(r => r.p_kind === "start")).toEqual([]);
    });
});

// Online status rides the token exchange the page already makes: every exchange beats with the
// page's one client id, a refresh that asks about people names them, the page says goodbye as it
// closes, and the page asks early only between the session's own refreshes. These run the real
// session, sign-in and exchange over a fake network, so the body read here is the body sent.
describe("online status on the token exchange", () => {
    const realRandom = Math.random;
    const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
    const ada = "a0000001-0000-4000-8000-000000000000";
    const on = { limits: { ...platformLimits, presence_idle_seconds: 600 }, flags: { online: true } };
    const off = { limits: { ...platformLimits, presence_idle_seconds: 600 }, flags: { online: false } };

    beforeEach(() => {
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"], now: 0 });
        // every wait at the middle of its range: a token of 300 s is refreshed at 210 s
        jest.spyOn(Math, "random").mockReturnValue(0.5);
    });

    afterEach(() => {
        jest.restoreAllMocks();
        jest.useRealTimers();
    });

    async function advance(milliseconds: number): Promise<void> {
        await jest.advanceTimersByTimeAsync(milliseconds);
        await settle();
    }

    /** A shell for a church whose settings are given, signed in with channel A open; its tokens name the person and their mint time. */
    async function begin(settings: Record<string, unknown> = on): Promise<ReturnType<typeof build>> {
        const h = build();
        h.tokenPerson.value = person;
        h.exchangeSettings.value = settings;
        const starting = h.shell.start();
        await advance(0);
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        return h;
    }

    /** The bodies of the exchanges from an index on, as which named people. */
    function watchedFrom(h: ReturnType<typeof build>, index: number): boolean[] {
        return h.exchangeBodies.slice(index).map(body => Array.isArray(body?.watched));
    }

    test("the start's first try, before any answer, beats with the page's id and names nobody, and every try of a waited start does the same", async () => {
        const h = build();
        h.exchangeSettings.value = on;
        h.exchangeAnswers.value = [{ status: 503, retryAfter: 4, code: "rpc.unavailable" }];
        const starting = h.shell.start();
        await advance(0);

        expect(h.exchangeBodies[0]).toEqual({ client_id: expect.stringMatching(uuid), kind: "web", idle_seconds: 0 });
        expect(h.exchangeHeaders[0]["Content-Type"]).toBe("application/json");

        await advance(4000);
        answerHistory(h, channelA, 10);
        await starting;

        expect(h.exchangeBodies[1]).toEqual({ client_id: h.exchangeBodies[0]?.client_id, kind: "web", idle_seconds: 4 });
    });

    test("an answer with status off stops the bodies, and a later answer with it on brings them back at the next exchange", async () => {
        const h = await begin(off);

        await advance(210_000);
        h.exchangeSettings.value = on;
        await advance(210_000);
        await advance(210_000);

        expect(h.exchangeBodies.map(body => body === null ? "none" : Array.isArray(body.watched) ? "watched" : "beat")).toEqual(["beat", "none", "none", "watched"]);
        expect(h.exchangeHeaders[1]).not.toHaveProperty("Content-Type");
    });

    test("only the scheduled refresh names the people watched; the start, a recheck, a call refused as expired and the retry after a failure name nobody", async () => {
        const h = await begin();
        personal(h, "session.recheck", {});
        await advance(0);
        h.personAnswer.value = { status: 401, body: {} };
        h.shell.profile.openCard(ada, channelA);
        await advance(0);
        h.exchangeAnswers.value = [{ status: 503, retryAfter: 2, code: "rpc.unavailable" }];
        await advance(210_000);
        await advance(2000);
        await advance(210_000);

        expect(watchedFrom(h, 0)).toEqual([false, false, false, true, false, true]);
        expect(h.exchangeBodies[5]?.watched).toEqual([person]);
    });

    test("one id a page; once the page is put away and restored from the back-forward cache, the first body carries a new one", async () => {
        (Math.random as unknown as jest.SpyInstance).mockImplementation(realRandom);
        const h = await begin();
        personal(h, "session.recheck", {});
        await advance(0);
        const first = h.exchangeBodies[0]?.client_id;
        expect(h.exchangeBodies[1]?.client_id).toBe(first);

        h.pageDocument.visibilityState = "hidden";
        h.firePageHide(true);
        h.pageDocument.visibilityState = "visible";
        h.fireShown();
        h.firePageShow(true);
        await advance(0);

        expect(h.exchangeBodies).toHaveLength(3);
        expect(h.exchangeBodies[2]?.client_id).toMatch(uuid);
        expect(h.exchangeBodies[2]?.client_id).not.toBe(first);
    });

    test("closing the page says goodbye for the id an exchange carried, through the call that survives the page and never mints, even refused as expired; hiding it says nothing", async () => {
        const h = await begin();
        const mints = h.counts.mints;
        h.statusAnswer.value = { status: 401, body: { message: "auth.expired" } };

        h.pageDocument.visibilityState = "hidden";
        h.fireShown();
        await advance(0);
        expect(h.statusCalls).toEqual([]);
        expect(h.exchangeBodies).toHaveLength(1);

        h.firePageHide();
        await advance(0);

        expect(h.statusCalls).toEqual([{ body: { p_client: h.exchangeBodies[0]?.client_id, p_change: { client: "leave", idle_seconds: 0 } }, keepalive: true }]);
        expect(h.counts.mints).toBe(mints);
    });

    test("no goodbye once the latest answer said status is off, though the start's body carried the id", async () => {
        const h = await begin(off);

        h.firePageHide();
        await advance(0);

        expect(h.exchangeBodies[0]).not.toBeNull();
        expect(h.statusCalls).toEqual([]);
    });

    test("a church token the platform calls stale is minted again in the same try, and the second exchange carries the same id and people", async () => {
        const h = await begin();
        h.shell.presence.status.register(() => [ada], 1);
        h.exchangeAnswers.value = [{ status: 401, code: "auth.stale_token" }];

        await advance(210_000);

        expect(h.exchangeBodies.slice(1)).toHaveLength(2);
        expect(h.exchangeBodies[2]).toEqual({ ...h.exchangeBodies[1], idle_seconds: expect.any(Number) });
        expect(h.exchangeBodies[2]?.watched).toEqual([person, ada]);
    });

    test("a face registered with a malformed id still beats and asks about everyone else, that id left out", async () => {
        const h = await begin();
        h.shell.presence.status.register(() => ["", "not-a-guid", ada], 1);

        await advance(210_000);

        expect(h.exchangeBodies[1]).toEqual({ client_id: h.exchangeBodies[0]?.client_id, kind: "web", idle_seconds: 210, watched: [person, ada] });
    });

    test("an answer read in full as its try is given up reaches nothing: no status written and no exchange marked", async () => {
        const h = await begin();
        h.shell.presence.status.register(() => [ada], 1);
        h.exchangePresence.value = () => ({ as_of: Date.now() * 1000, told: { [ada]: { state: "online", until: new Date(Date.now() + 570_000).toISOString() } } });
        h.exchangeRead.value = () => {
            h.exchangeRead.value = null;
            // the try's deadline passes while the answer's body is read
            jest.advanceTimersByTime(10_000);
        };
        const marked = h.marks.filter(mark => mark === "chat:exchange").length;

        jest.advanceTimersByTime(210_000);
        await settle();

        expect(h.exchangeSignals[1]?.aborted).toBe(true);
        expect(h.shell.presence.status.statusOf(ada)).toBeNull();
        expect(h.marks.filter(mark => mark === "chat:exchange").length).toBe(marked);
    });

    test("a landed answer naming people writes their status, by the clock of the token it minted", async () => {
        const h = await begin();
        h.shell.presence.status.register(() => [ada], 1);
        h.exchangePresence.value = () => ({ as_of: Date.now() * 1000, told: { [ada]: { state: "online", until: new Date(Date.now() + 570_000).toISOString() } } });

        await advance(210_000);

        expect(h.shell.presence.status.statusOf(ada)?.state).toBe("online");
    });

    test("with the server's clock a minute behind the page's, a row the page's clock calls ended still runs by the server's, and draws Online", async () => {
        const h = await begin();
        h.shell.presence.status.register(() => [ada], 1);
        h.serverAheadSeconds.value = -60;
        h.exchangePresence.value = () => ({ as_of: Date.now() * 1000, told: { [ada]: { state: "online", until: new Date(Date.now() - 30_000).toISOString() } } });

        await advance(210_000);

        expect(h.shell.presence.status.statusOf(ada)?.state).toBe("online");
    });

    test("the server's clock is taken from the token before its answer is drawn: a row its clock calls ended never draws, not even for a moment under the clock before", async () => {
        const h = await begin();
        h.shell.presence.status.register(() => [ada], 1);
        h.serverAheadSeconds.value = 60;
        h.exchangePresence.value = () => ({ as_of: Date.now() * 1000, told: { [ada]: { state: "online", until: new Date(Date.now() + 30_000).toISOString() } } });
        const drawn: Array<string | null> = [];
        const stopWatching = watchEffect(() => {
            drawn.push(h.shell.presence.status.statusOf(ada)?.state ?? null);
        }, { flush: "sync" });

        await advance(210_000);
        stopWatching();

        expect(h.exchangeBodies[1]?.watched).toEqual([person, ada]);
        expect(drawn).not.toContain("online");
    });

    test("a scroll alone is not her input, as the feed's own pin to the newest message makes one: the next body's idle time runs on", async () => {
        const h = await begin();
        await advance(100_000);
        h.fireInput("scroll");
        await advance(110_000);

        expect(h.exchangeBodies[1]?.idle_seconds).toBe(210);
    });

    test("after a start refused, a page restored from the back-forward cache signs nobody in: the refusal stands until the page loads again", async () => {
        const h = build();
        h.exchangeSettings.value = on;
        h.mintGate.value = "banned";
        await h.shell.start();
        expect(h.shell.state.phase).toBe("refused");
        const mints = h.counts.mints;

        h.mintGate.value = "ok";
        h.firePageHide(true);
        h.firePageShow(true);
        h.fireOnline();
        h.fireShown();
        await advance(0);
        await advance(300_000);

        expect([h.counts.mints, h.exchangeBodies.length, h.shell.state.phase]).toEqual([mints, 0, "refused"]);
    });

    test("a shell stopped in place, its page still open, says goodbye for the id an exchange carried, and a page hide after says no more", async () => {
        const h = await begin();

        await h.shell.stop();
        h.firePageHide();
        await advance(0);

        expect(h.statusCalls).toEqual([{ body: { p_client: h.exchangeBodies[0]?.client_id, p_change: { client: "leave", idle_seconds: 0 } }, keepalive: true }]);
    });

    describe("asking early", () => {
        test("an input while a scheduled refresh mints asks nothing more: the body, built after the mint, carries it", async () => {
            const h = await begin();
            await advance(210_000);
            h.heldMint.value = deferred<void>();
            await advance(210_000);
            const index = h.exchangeBodies.length;

            await advance(1000);
            h.fireInput();
            h.heldMint.value.resolve();
            h.heldMint.value = null;
            await advance(0);
            await advance(60_000);

            expect(h.exchangeBodies.slice(index)).toEqual([expect.objectContaining({ idle_seconds: 0, watched: [person] })]);
        });

        test("inputs while the exchange's request is out ask exactly one early exchange once it lands, naming the people watched", async () => {
            const h = await begin();
            await advance(210_000);
            h.heldExchange.value = deferred<void>();
            await advance(210_000);
            const index = h.exchangeBodies.length - 1;

            await advance(1000);
            h.fireInput();
            await advance(1000);
            h.fireInput("pointerdown");
            h.heldExchange.value.resolve();
            h.heldExchange.value = null;
            await advance(0);
            await advance(30_000);

            expect(watchedFrom(h, index)).toEqual([true, true]);
            expect(h.exchangeBodies[index + 1]?.idle_seconds).toBe(0);
        });

        test.each([
            ["the restore first", ["pageshow", "visible"]],
            ["the page shown first", ["visible", "pageshow"]]
        ])("a page restored from the back-forward cache after longer than a token's life asks exactly one early exchange naming the people watched, %s", async (_order, events) => {
            const h = await begin();
            await advance(250_000);
            h.pageDocument.visibilityState = "hidden";
            h.firePageHide(true);
            // a page in the back-forward cache runs no timer: its clock moves, its timers do not
            jest.setSystemTime(Date.now() + 400_000);
            const index = h.exchangeBodies.length;

            h.pageDocument.visibilityState = "visible";
            for (const event of events) {
                event === "pageshow" ? h.firePageShow(true) : h.fireShown();
            }
            await advance(0);
            await advance(30_000);

            expect(watchedFrom(h, index)).toEqual(events[0] === "pageshow" ? [false, true] : [true]);
        });

        test("a restore whose recheck fails keeps the one ask, and the retry's landing makes it", async () => {
            const h = await begin();
            // No answer carries status, so the badges are stale while the token still lives, which
            // a failed refresh keeps rather than ending the session.
            h.exchangePresence.value = null;
            await advance(250_000);
            h.pageDocument.visibilityState = "hidden";
            h.firePageHide(true);
            jest.setSystemTime(Date.now() + 100_000);
            const index = h.exchangeBodies.length;
            h.exchangeAnswers.value = [{ status: 503, retryAfter: 2, code: "rpc.unavailable" }];

            h.pageDocument.visibilityState = "visible";
            h.firePageShow(true);
            h.fireShown();
            await advance(0);
            expect(watchedFrom(h, index)).toEqual([false]);
            await advance(2000);
            await advance(30_000);

            expect(watchedFrom(h, index)).toEqual([false, false, true]);
        });

        test("a stale page shown inside the wait after a failed refresh asks once, when the retry lands", async () => {
            const h = await begin();
            // the watch never answers in time, so no answer freshens the badges
            h.exchangePresence.value = null;
            await advance(210_000);
            h.exchangeAnswers.value = [{ status: 503, retryAfter: 30, code: "rpc.unavailable" }];
            await advance(210_000);
            const index = h.exchangeBodies.length - 1;

            await advance(10_000);
            h.pageDocument.visibilityState = "hidden";
            h.fireShown();
            h.pageDocument.visibilityState = "visible";
            h.fireShown();
            await advance(0);
            expect(watchedFrom(h, index)).toEqual([true]);
            await advance(20_000);
            await advance(30_000);

            expect(watchedFrom(h, index)).toEqual([true, false, true]);
        });

        test("a page shown while a refresh that asked about people is out asks nothing more when it lands with no presence, the platform's not now", async () => {
            const h = await begin();
            h.exchangePresence.value = null;
            await advance(210_000);
            h.heldExchange.value = deferred<void>();
            await advance(210_000);
            const index = h.exchangeBodies.length - 1;

            await advance(1000);
            h.fireShown();
            h.heldExchange.value.resolve();
            h.heldExchange.value = null;
            await advance(0);
            await advance(60_000);

            expect(watchedFrom(h, index)).toEqual([true]);
        });

        test("a stale page whose answers carry no status, in steady use for a minute with each exchange a second out, asks early once", async () => {
            const h = await begin();
            // the watch never answers in time, and each exchange takes over a second, so her input lands while one is out
            h.exchangePresence.value = null;
            h.exchangeDelayMs.value = 1200;
            await advance(400_000);
            const index = h.exchangeBodies.length;

            h.pageDocument.visibilityState = "hidden";
            h.fireShown();
            h.pageDocument.visibilityState = "visible";
            h.fireShown();
            // a move, and another half a second later while the last ask is out, every two seconds
            for (let at = 0; at < 60_000; at += 2000) {
                h.fireInput("pointermove");
                await advance(500);
                h.fireInput("pointermove");
                await advance(1500);
            }

            expect(watchedFrom(h, index)).toEqual([true]);
        }, 30_000);

        test("with an idle line shorter than the refresh window, steady input with each exchange a second out asks early once a minute", async () => {
            const h = await begin({ ...on, limits: { ...on.limits, presence_idle_seconds: 120 } });
            // every answer carries status, so the page is never stale; only her input can ask
            h.exchangeDelayMs.value = 1200;
            await advance(150_000);
            const index = h.exchangeBodies.length;

            // a move every second, as often as an input does more than note its time, so one lands
            // while each ask is out
            const moveFor = async (milliseconds: number): Promise<void> => {
                for (let at = 0; at < milliseconds; at += 1000) {
                    h.fireInput("pointermove");
                    await advance(1000);
                }
            };
            await moveFor(58_000);
            expect(watchedFrom(h, index)).toEqual([true]);

            await moveFor(4000);

            expect(watchedFrom(h, index)).toEqual([true, true]);
        }, 30_000);

        test("a stale page shown again and again asks early once a minute", async () => {
            const h = await begin();
            h.exchangePresence.value = null;
            await advance(400_000);
            const index = h.exchangeBodies.length;
            const show = (): void => {
                h.pageDocument.visibilityState = "hidden";
                h.fireShown();
                h.pageDocument.visibilityState = "visible";
                h.fireShown();
            };

            show();
            await advance(0);
            for (let at = 0; at < 55_000; at += 5000) {
                await advance(5000);
                show();
            }
            await advance(0);
            expect(watchedFrom(h, index)).toEqual([true]);

            await advance(6000);
            show();
            await advance(0);

            expect(watchedFrom(h, index)).toEqual([true, true]);
        });

        test("a stale page asks again after a recheck only a minute after the last early ask", async () => {
            const h = await begin();
            h.exchangePresence.value = null;
            await advance(425_000);
            const index = h.exchangeBodies.length;

            // back after seven minutes with nothing done: her first move asks early, and its answer carries no status
            h.fireInput();
            await advance(0);
            await advance(20_000);
            // put away and restored inside the minute: the recheck lands, and the stale page waits
            h.pageDocument.visibilityState = "hidden";
            h.firePageHide(true);
            h.pageDocument.visibilityState = "visible";
            h.firePageShow(true);
            await advance(0);
            await advance(30_000);

            expect(watchedFrom(h, index)).toEqual([true, false]);
        });

        test("a page restored after twelve minutes counts as her input, and asks once more for the stale page with no show to follow", async () => {
            const h = await begin();
            await advance(250_000);
            h.pageDocument.visibilityState = "hidden";
            h.firePageHide(true);
            jest.setSystemTime(Date.now() + 720_000);
            const index = h.exchangeBodies.length;

            h.pageDocument.visibilityState = "visible";
            h.firePageShow(true);
            await advance(0);
            await advance(30_000);

            expect(watchedFrom(h, index)).toEqual([false, true]);
            expect(h.exchangeBodies.slice(index).map(body => body?.idle_seconds)).toEqual([0, 0]);
        });

        test("a stale page's ask never spends her input's minute: her first move after it, the platform holding her idle past the line, asks at once", async () => {
            const h = await begin();
            h.exchangePresence.value = null;
            await advance(210_000);
            h.pageDocument.visibilityState = "hidden";
            h.fireShown();
            await advance(190_000);
            const index = h.exchangeBodies.length;

            h.pageDocument.visibilityState = "visible";
            h.fireShown();
            await advance(0);
            await advance(2000);
            h.fireInput();
            await advance(0);

            expect(watchedFrom(h, index)).toEqual([true, true]);
            expect(h.exchangeBodies[index]?.idle_seconds).toBe(400);
            expect(h.exchangeBodies[index + 1]?.idle_seconds).toBe(0);
        });

        test("a page shown while a refresh mints holds one ask and starts no minute: shown again after a settle that asked nothing, the stale page asks at once", async () => {
            const h = await begin();
            h.exchangePresence.value = null;
            await advance(210_000);
            h.heldMint.value = deferred<void>();
            await advance(210_000);
            const index = h.exchangeBodies.length;

            // shown while the scheduled refresh mints, then put away before it lands
            h.fireShown();
            h.pageDocument.visibilityState = "hidden";
            h.fireShown();
            h.heldMint.value.resolve();
            h.heldMint.value = null;
            await advance(0);
            await advance(17_000);
            expect(watchedFrom(h, index)).toEqual([true]);

            h.pageDocument.visibilityState = "visible";
            h.fireShown();
            await advance(0);

            expect(watchedFrom(h, index)).toEqual([true, true]);
        });

        test("a stale page shown with no refresh out asks at once; shown two minutes after the start it asks nothing", async () => {
            const h = await begin();
            h.exchangePresence.value = null;
            await advance(120_000);
            h.fireShown();
            await advance(0);
            expect(h.exchangeBodies).toHaveLength(1);

            await advance(181_000);
            h.fireShown();
            await advance(0);

            expect(watchedFrom(h, 0)).toEqual([false, true, true]);
        });
    });

    describe("the sidebar's status", () => {
        test("the sidebar asks for status until a read with it is applied, then no more", async () => {
            jest.useRealTimers();
            const h = build();
            const starting = h.shell.start();
            await settle();
            answerHistory(h, channelA, 10);
            await starting;
            await settle();
            personal(h, "membership.changed", { channel_id: channelB });
            await settle();

            expect(h.bootstrapCalls.map(call => call.p_status)).toEqual([true, false]);
        });

        // The list's own Try again, which a failure answered with one of our codes offers.
        test("a Try again after a failed first read still asks for status", async () => {
            jest.useRealTimers();
            const h = build({ linkedChannelId: null });
            h.bootstrapRefusal.value = sidebarRefused;
            await h.shell.start();

            h.bootstrapRefusal.value = null;
            h.bootstrap.value = { channels: [] };
            h.shell.channels.retryLoad();
            await settle();

            expect(h.bootstrapCalls.map(call => call.p_status)).toEqual([true, true]);
        });

        test("a read overtaken by a newer one is never applied, so the newer one still asks for status", async () => {
            jest.useRealTimers();
            const h = build({ linkedChannelId: null });
            h.heldBootstraps.value = [];
            const starting = h.shell.start();
            await settle();
            personal(h, "membership.changed", { channel_id: channelB });
            await settle();

            h.heldBootstraps.value[0].resolve(fakeResponse(200, { channels: [] }));
            await settle();
            h.heldBootstraps.value[1].resolve(fakeResponse(200, { channels: [] }));
            await starting;
            await settle();
            personal(h, "membership.changed", { channel_id: channelB });
            await settle();

            expect(h.bootstrapCalls.map(call => call.p_status)).toEqual([true, true, false]);
        });
    });
});

// Online status reaches the store from everything that carries it: the people of a room's facts, a
// profile card, the people searches and the roster, the sidebar's map, a typing row and a
// dm.preview. Each is written before what carries it is drawn, so a face never fades in once; an
// answer that names nobody, or is refused, leaves everyone as they were, and nothing but a status
// writes. Her own face reads her own settings, and a block clears a person at its decision time.
describe("online status into the store", () => {
    const ada = "a0000001-0000-4000-8000-000000000000";
    const sam = "a0000002-0000-4000-8000-000000000000";
    const adaPerson = { person_alias_guid: ada, nick_name: "Ada", last_name: "Member", avatar_url: null };
    const on = { limits: { ...platformLimits, presence_idle_seconds: 600, typing_first_after_ms: 1 }, flags: { online: true, typing: true }, routes: { region: "us-east-1" } };
    const off = { ...on, flags: { online: false, typing: true } };
    const groupRow = { channel_id: channelA, room_kind: "group", title: "Room", is_member: true, can_post: true, last_message_id: 10, last_message_preview: "m10", is_unread: false, rev: 5 } as unknown as SidebarRow;
    const adaRow = { channel_id: channelB, room_kind: "person", title: "Ada Member", is_member: true, can_post: true, last_message_id: 5, last_message_preview: "m5", is_unread: false, rev: 1 } as unknown as SidebarRow;

    beforeEach(() => {
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"], now: serverNow });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
    });

    afterEach(() => {
        jest.restoreAllMocks();
        jest.useRealTimers();
    });

    async function advance(milliseconds: number): Promise<void> {
        await jest.advanceTimersByTimeAsync(milliseconds);
        await settle();
    }

    /** A shell signed in with status on, room A open and both topics joined; prepare runs before the start. */
    async function begin(prepare: (h: ReturnType<typeof build>) => void = () => undefined, settings: Record<string, unknown> = on): Promise<ReturnType<typeof build>> {
        const h = build();
        h.tokenPerson.value = person;
        h.exchangeSettings.value = settings;
        h.listAnswers.chat_list_threads = { threads: [], has_more: false };
        h.listAnswers.chat_list_mentions = { mentions: [], has_more: false };
        h.bootstrap.value = { channels: [groupRow, adaRow], me: { blocked_aliases: [] } };
        prepare(h);
        const starting = h.shell.start();
        await advance(0);
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        topicOf(h, personalTopic(tenant, person)).status?.("SUBSCRIBED");
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        while (h.history[channelA]?.length) {
            answerHistory(h, channelA, 10);
            await settle();
        }
        return h;
    }

    const stateOf = (h: ReturnType<typeof build>, alias: string): string | null => h.shell.presence.status.statusOf(alias)?.state ?? null;

    function roomEvent(h: ReturnType<typeof build>, event: string, payload: Record<string, unknown>): void {
        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event, payload });
    }

    /** The New message search answers these people. */
    async function searched(h: ReturnType<typeof build>, people: unknown[]): Promise<void> {
        h.listAnswers.chat_search_people = { people };
        await h.shell.directMessages.search("a");
        await settle();
    }

    test("a room's facts tell each listed person's status before the facts are held, and a read that leaves someone out leaves her as she was", async () => {
        const seen: Array<string | null> = [];
        const h = await begin(b => {
            b.channelFacts[channelA] = memberFacts(channelA, { people: [readerPerson(ada, online(0))] });
            watch(() => b.shell.rooms.factsOf(channelA), facts => {
                if (facts) {
                    seen.push(b.shell.presence.status.statusOf(ada)?.state ?? null);
                }
            }, { flush: "sync" });
        });
        expect(seen[0]).toBe("online");

        h.channelFacts[channelA] = memberFacts(channelA, { people: [readerPerson(sam, away(1000))] });
        personal(h, "membership.changed", { channel_id: channelA, id: "5e0000c1-0000-4000-8000-000000000000" });
        await advance(0);

        expect(h.channelReads.filter(id => id === channelA).length).toBeGreaterThan(1);
        expect(stateOf(h, sam)).toBe("away");
        expect(stateOf(h, ada)).toBe("online");
    });

    test("a card's person tells her status, and a card refused leaves it", async () => {
        const h = await begin();
        h.personAnswer.value = { status: 200, body: { ...readerPerson(ada, busy(null, 0)), campus_id: null, is_self: false, is_leader: false } };
        h.shell.profile.openCard(ada, channelA);
        await advance(0);
        expect(stateOf(h, ada)).toBe("busy");

        h.shell.profile.closeCard();
        h.personAnswer.value = { status: 500, body: { message: "rpc.unavailable" } };
        h.shell.profile.openCard(ada, channelA);
        await advance(0);

        expect(h.personCalls.length).toBe(2);
        expect(stateOf(h, ada)).toBe("busy");
    });

    test("the New message search tells each person's status; a person with every key but status changed tells nothing", async () => {
        const h = await begin();

        await searched(h, [readerPerson(sam, online(0))]);
        expect(stateOf(h, sam)).toBe("online");
        const at = h.shell.presence.status.statusOf(sam)?.revision;

        await searched(h, [{ person_alias_guid: sam, nick_name: "Sam", last_name: "Other", avatar_url: "x", state: "away", until: pgTime(1000), as_of: asOf(5000) }]);
        expect(h.shell.presence.status.statusOf(sam)).toEqual(expect.objectContaining({ state: "online", revision: at }));
    });

    test("the sidebar's map writes only the people it says something of, before its rows are held", async () => {
        const seen: Array<string | null> = [];
        const h = await begin(b => {
            b.bootstrap.value = { channels: [groupRow, adaRow], me: { blocked_aliases: [] }, status: { [ada]: online(0) } };
            watch(() => b.shell.channels.rows.length, () => seen.push(b.shell.presence.status.statusOf(ada)?.state ?? null), { flush: "sync" });
        });
        expect(seen[0]).toBe("online");
        await searched(h, [readerPerson(sam, online(-1000))]);

        h.bootstrap.value = { channels: [groupRow, adaRow], me: { blocked_aliases: [] }, status: { [sam]: nothing(0), [ada.toUpperCase()]: away(1000) } };
        personal(h, "membership.changed", { channel_id: channelC, id: "5e0000c2-0000-4000-8000-000000000000" });
        await advance(0);

        expect(h.counts.bootstraps).toBe(2);
        expect(stateOf(h, sam)).toBe("online");
        expect(stateOf(h, ada)).toBe("away");
    });

    test("a typing row's status is written as the dots are drawn, and the signal names the page's own id as its client", async () => {
        const h = await begin();
        const seen: Array<string | null> = [];
        watch(() => h.shell.presence.state.typists[channelA], () => seen.push(stateOf(h, ada)), { flush: "sync" });

        roomEvent(h, "typing", typingRow(channelA, ada, busy(null, 0)));
        expect(seen).toEqual(["busy"]);
        expect(stateOf(h, ada)).toBe("busy");

        h.shell.presence.typed(channelA, null, "hello");
        await advance(5);
        expect(h.typingCalls[0]?.body.p_client).toBe(h.exchangeBodies[0]?.client_id);
    });

    test("a dm.preview's status is written with the row's move, its sender read in lower case, on a page whose conversation is another", async () => {
        const h = await begin();
        const seen: Array<string | null> = [];
        watch(() => h.shell.channels.rows.find(row => row.channel_id === channelB)?.last_message_id, () => seen.push(stateOf(h, ada)), { flush: "sync" });

        personal(h, "dm.preview", dmPreview(channelB, ada, away(0)));

        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(seen).toEqual(["away"]);
        expect(stateOf(h, ada)).toBe("away");
    });

    test("a dm.preview with every key but status changed writes nothing", async () => {
        const h = await begin();
        await searched(h, [readerPerson(ada, online(0))]);
        const at = h.shell.presence.status.statusOf(ada)?.revision;

        personal(h, "dm.preview", { ...dmPreview(channelB, ada), state: "away", until: pgTime(1000), as_of: asOf(5000), message_id: 42 });

        expect(h.shell.presence.status.statusOf(ada)).toEqual(expect.objectContaining({ state: "online", revision: at }));
    });

    test("a dm.preview kept for a sidebar read's replay is written once, as it arrives, and not again by the replay", async () => {
        const h = await begin();
        h.heldBootstraps.value = [];
        personal(h, "membership.changed", { channel_id: channelC, id: "5e0000c3-0000-4000-8000-000000000000" });
        await advance(0);

        personal(h, "dm.preview", dmPreview(channelB, ada, online(1000)));
        // the same decision instant, written later: the page's later word on it
        roomEvent(h, "typing", typingRow(channelA, ada, away(1000)));
        expect(stateOf(h, ada)).toBe("away");

        h.heldBootstraps.value[0].resolve(fakeResponse(200, { channels: [groupRow, adaRow], me: { blocked_aliases: [] } }));
        await advance(0);

        expect(stateOf(h, ada)).toBe("away");
    });

    test("with status off neither a typing row nor a dm.preview writes, so nothing of them draws once it is on", async () => {
        const h = await begin(undefined, off);

        roomEvent(h, "typing", typingRow(channelA, ada, online(0)));
        personal(h, "dm.preview", dmPreview(channelB, sam, online(0)));
        h.exchangeSettings.value = on;
        await advance(210_000);

        // her own face draws once the switch is on
        expect(stateOf(h, person)).toBe("online");
        expect(stateOf(h, ada)).toBeNull();
        expect(stateOf(h, sam)).toBeNull();
    });

    test("her own face reads Busy from the sidebar's me at once", async () => {
        const h = await begin(b => {
            b.bootstrap.value = { channels: [groupRow, adaRow], me: { blocked_aliases: [], busy_until: pgTime(3_600_000), appear_offline: false } };
        });

        expect(h.shell.presence.status.statusOf(person)).toEqual(expect.objectContaining({ state: "busy", busyUntil: serverNow + 3_600_000 }));
    });

    test("a block's answer clears her from its decision time, so a status decided before it never draws after the unblock", async () => {
        const h = await begin();
        await searched(h, [readerPerson(ada, online(0))]);

        // the sidebar a change reads again names the set as the platform now holds it
        h.bootstrap.value = { channels: [groupRow, adaRow], me: { blocked_aliases: [ada] } };
        h.blocksAnswer.value = { people: [adaPerson], blocked_aliases: [ada], as_of: asOf(1000) };
        h.shell.blocks.ask(adaPerson);
        await h.shell.blocks.confirm();
        await advance(0);
        expect(stateOf(h, ada)).toBeNull();

        h.bootstrap.value = { channels: [groupRow, adaRow], me: { blocked_aliases: [] } };
        h.blocksAnswer.value = { people: [], blocked_aliases: [], as_of: asOf(2000) };
        await h.shell.blocks.unblock(adaPerson, true);
        await advance(0);
        await searched(h, [readerPerson(ada, online(1500))]);
        expect(stateOf(h, ada)).toBeNull();

        await searched(h, [readerPerson(ada, online(2500))]);
        expect(stateOf(h, ada)).toBe("online");
    });

    test("a face holding her redraws at the block and again at the unblock", async () => {
        const h = await begin();
        await searched(h, [readerPerson(ada, online(5000))]);
        const drawn = computed(() => h.shell.presence.status.statusOf(ada)?.state ?? null);
        expect(drawn.value).toBe("online");

        // the sidebar a change reads again names the set as the platform now holds it
        h.bootstrap.value = { channels: [groupRow, adaRow], me: { blocked_aliases: [ada] } };
        h.blocksAnswer.value = { people: [adaPerson], blocked_aliases: [ada], as_of: asOf(1000) };
        h.shell.blocks.ask(adaPerson);
        await h.shell.blocks.confirm();
        await advance(0);
        expect(drawn.value).toBeNull();

        h.bootstrap.value = { channels: [groupRow, adaRow], me: { blocked_aliases: [] } };
        h.blocksAnswer.value = { people: [], blocked_aliases: [], as_of: asOf(2000) };
        await h.shell.blocks.unblock(adaPerson, true);
        await advance(0);
        expect(drawn.value).toBe("online");
    });

    test("the sidebar's first set redraws a face holding her, clearing her at her own decision time", async () => {
        const h = await begin(b => {
            b.bootstrap.value = { channels: [groupRow, adaRow], me: {} };
        });
        await searched(h, [readerPerson(ada, online(0))]);
        const drawn = computed(() => h.shell.presence.status.statusOf(ada)?.state ?? null);
        expect(drawn.value).toBe("online");

        h.bootstrap.value = { channels: [groupRow, adaRow], me: { blocked_aliases: [ada] } };
        personal(h, "membership.changed", { channel_id: channelC, id: "5e0000c4-0000-4000-8000-000000000000" });
        await advance(0);

        expect(h.shell.blocks.isBlocked(ada)).toBe(true);
        expect(drawn.value).toBeNull();
    });

    test("a copy withheld for someone the set does not name heals without clearing her status", async () => {
        const h = await begin();
        await searched(h, [readerPerson(ada, online(0))]);
        const lists = h.blockCalls.length;

        roomEvent(h, "message.created", { id: 11, channel_id: channelA, parent_id: null, shown_in_channel: false, person_alias_guid: ada, message_type: "text", body: null, pieces: null, sender_nick_name: null, sender_last_name: null, created_at: "2026-11-10T15:00:00Z", blocked: true });
        await advance(0);
        while (h.history[channelA]?.length) {
            answerHistory(h, channelA, 11);
            await settle();
        }

        expect(h.blockCalls.slice(lists).map(c => c.name)).toEqual(["chat_list_blocks"]);
        expect(stateOf(h, ada)).toBe("online");
    });
    test("a page restored while a refresh is out, which lands for the id its goodbye spent, holds nothing of her, so her restore asks early at once with the new id", async () => {
        // ids made of real randomness, so a new one differs from the one spent
        (Math.random as unknown as jest.SpyInstance).mockRestore();
        const h = await begin();
        h.heldExchange.value = deferred<void>();
        const held = h.heldExchange.value;
        // the scheduled refresh falls inside the token's last third, wherever randomness puts it
        while (h.exchangeBodies.length < 2) {
            await advance(1000);
        }
        const spent = h.exchangeBodies[1]?.client_id;

        h.pageDocument.visibilityState = "hidden";
        h.firePageHide(true);
        await advance(2000);
        h.pageDocument.visibilityState = "visible";
        h.firePageShow(true);
        h.heldExchange.value = null;
        held.resolve();
        await advance(0);

        expect(h.exchangeBodies).toHaveLength(3);
        expect(h.exchangeBodies[2]).toEqual(expect.objectContaining({ idle_seconds: 0, watched: expect.arrayContaining([person]) }));
        expect(h.exchangeBodies[2]?.client_id).not.toBe(spent);
    });

    test("a restore whose recheck goes on the church token still held reports her input from the restore, since the status hears the restore first", async () => {
        const h = await begin();
        // the scheduled refresh's exchange fails after its mint, so the session waits holding that church token
        h.exchangeAnswers.value = [{ status: 503, retryAfter: 120, code: "rpc.unavailable" }];
        await advance(210_000);
        const mints = h.counts.mints;
        const exchanges = h.exchangeBodies.length;
        h.pageDocument.visibilityState = "hidden";
        h.firePageHide(true);
        // a page in the back-forward cache runs no timer: the clock passes the wait's end and its
        // retry has not run, so the church token is still held when the page comes back
        jest.setSystemTime(Date.now() + 40_000);

        h.pageDocument.visibilityState = "visible";
        h.firePageShow(true);
        await advance(0);

        expect({ mints: h.counts.mints, bodies: h.exchangeBodies.slice(exchanges) }).toEqual({ mints, bodies: [expect.objectContaining({ idle_seconds: 0 })] });
    });

    test("a restore with status off still asks the sign-in's recheck, with no body", async () => {
        const h = await begin(undefined, off);
        const exchanges = h.exchangeBodies.length;

        h.pageDocument.visibilityState = "hidden";
        h.firePageHide(true);
        await advance(30_000);
        h.pageDocument.visibilityState = "visible";
        h.firePageShow(true);
        await advance(0);

        expect(h.exchangeBodies.slice(exchanges)).toEqual([null]);
        expect(h.statusCalls).toEqual([]);
    });
});

// Her status saved through the real shell: its call path, its session's exchanges and the page's
// settings, which a fake save in the settings' own cells cannot see. Two builds sharing one lock
// fake and one channel fake are two tabs of hers in one browser.
describe("her status through the shell", () => {
    const hidden = { busy_until: null, appear_offline: true };
    const settingsIn = (state: string): Record<string, unknown> => ({ limits: platformLimits, service: { state, banner: null } });

    beforeEach(() => {
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"], now: 0 });
    });

    afterEach(() => {
        jest.restoreAllMocks();
        jest.useRealTimers();
    });

    async function advance(milliseconds: number): Promise<void> {
        await jest.advanceTimersByTimeAsync(milliseconds);
        await settle();
    }

    /** One browser of hers: each tab a shell signed in with channel A open, sharing the browser's locks and channel. */
    function browser(): { open: (tokenPerson?: string | null, announce?: ShellOptions["announce"]) => Promise<ReturnType<typeof build>> } {
        const locks = createLockFake();
        const channels = createChannelFake();
        return {
            open: async (tokenPerson: string | null = person, announce) => {
                const h = build({ locks: locks.tab(), channel: name => channels.open(name), announce });
                h.tokenPerson.value = tokenPerson;
                h.exchangeSettings.value = settingsIn("normal");
                const starting = h.shell.start();
                await advance(0);
                answerHistory(h, channelA, 10);
                await starting;
                await settle();
                return h;
            }
        };
    }

    /** The status saves a tab asked, leaving out its goodbyes. */
    const saves = (h: ReturnType<typeof build>): unknown[] => h.statusCalls.filter(call => "p_change" in call.body).map(call => call.body.p_change);

    /** An exchange this tab's session settles now, answering the service's state as given. */
    async function exchange(h: ReturnType<typeof build>, state: string): Promise<void> {
        h.exchangeSettings.value = settingsIn(state);
        personal(h, "session.recheck", {});
        await advance(0);
    }

    test("a message sent inside her choice's pause asks the save at once and goes once it is answered, so it never carries the status she left", async () => {
        const h = await browser().open();
        void h.shell.prefs.setStatus(hidden);
        await advance(200);
        expect(saves(h)).toEqual([]);

        const sending = h.shell.send("now hidden");
        await settle();

        expect(saves(h)).toEqual([{ status: "appear_offline" }]);
        expect(h.sent.map(s => s.body)).toEqual(["now hidden"]);
        await sending;
    });

    test("two messages written during one wait go after the save, in the order written", async () => {
        const h = await browser().open();
        // the first save fails, so the wait lasts until its retry is asked at the network's return
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        h.statusAnswers.value = [statusSaveFailures.serverError as { status: number, body: unknown }];
        void h.shell.prefs.setStatus(hidden);
        await advance(1000);
        await advance(7000);

        // due at 11 s, inside the wait, so both wait for it
        const first = h.shell.send("one");
        const second = h.shell.send("two");
        await advance(0);
        expect(h.sent).toEqual([]);

        await advance(3000);
        await settle();
        expect(saves(h)).toHaveLength(2);
        expect(h.sent.map(s => s.body)).toEqual(["one", "two"]);
        await Promise.all([first, second]);
    });

    test("with no choice pending a message goes at once", async () => {
        const h = await browser().open();

        void h.shell.send("as ever");
        await advance(0);

        expect(h.sent.map(s => s.body)).toEqual(["as ever"]);
    });

    test("a save refused for maintenance waits through an ok exchange still answering maintenance, and goes at once at the first answering normal", async () => {
        const h = await browser().open();
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        h.statusAnswers.value = [statusSaveFailures.maintenance as { status: number, body: unknown }];
        void h.shell.prefs.setStatus(hidden);
        await advance(1000);
        expect(saves(h)).toEqual([{ status: "appear_offline" }]);
        expect(h.shell.state.isComposerOpen).toBe(false);

        await advance(2000);
        await exchange(h, "maintenance");
        expect(saves(h)).toHaveLength(1);

        await advance(2000);
        await exchange(h, "normal");
        expect(saves(h)).toEqual([{ status: "appear_offline" }, { status: "appear_offline" }]);
    });

    test("a 503, then an ok exchange this tab's session settles: asked at once", async () => {
        const h = await browser().open();
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        h.statusAnswers.value = [statusSaveFailures.serverError as { status: number, body: unknown }];
        void h.shell.prefs.setStatus(hidden);
        await advance(1000);
        expect(saves(h)).toHaveLength(1);

        await advance(3000);
        await exchange(h, "normal");

        expect(saves(h)).toHaveLength(2);
    });

    test.each([
        ["an ok exchange answering read only", (h: ReturnType<typeof build>) => exchange(h, "read_only")],
        ["an exchange that fails", async (h: ReturnType<typeof build>) => {
            h.exchangeAnswers.value = [{ status: 503, retryAfter: 60, code: "rpc.unavailable" }];
            await exchange(h, "normal");
        }]
    ])("a save waiting out a 503 is not woken by %s", async (_name, settles) => {
        const h = await browser().open();
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        h.statusAnswers.value = [statusSaveFailures.serverError as { status: number, body: unknown }];
        void h.shell.prefs.setStatus(hidden);
        await advance(1000);

        await advance(3000);
        await settles(h);
        await advance(6999);
        expect(saves(h)).toHaveLength(1);
        // asked at the end of its 10 s wait
        await advance(1);

        expect(saves(h)).toHaveLength(2);
    });

    test("a 401 again after the refresh inside the call, which wakes her save, is asked again on the backoff, not at once", async () => {
        const h = await browser().open();
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        const expired = statusSaveFailures.expired as { status: number, body: unknown };
        h.statusAnswers.value = [expired, expired, expired, expired];
        void h.shell.prefs.setStatus(hidden);
        await advance(1000);
        const exchanges = h.exchangeBodies.length;
        expect(saves(h)).toHaveLength(2);

        await advance(9999);
        expect(saves(h)).toHaveLength(2);
        expect(h.exchangeBodies.length).toBe(exchanges);
        await advance(1);

        expect(saves(h)).toHaveLength(4);
    });

    test("read only begun since either tab's last exchange: B's choice makes one call, refused; no tab shows it, B alone says why and closes, A follows its own settings", async () => {
        const b = browser();
        const a = await b.open();
        const announce = jest.fn();
        const t2 = await b.open(person, announce);
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        t2.statusAnswers.value = [statusSaveFailures.readOnlyBanner as { status: number, body: unknown }];

        void t2.shell.prefs.setStatus(hidden);
        await advance(1000);
        await advance(60_000);

        // the failure's notice says why as it is drawn, so nothing is said beside it
        expect(t2.toasts.filter(t => t.code === "status").map(t => t.tone)).toEqual(["failure"]);
        expect(announce.mock.calls.filter(([text]) => text.startsWith("Not saved."))).toEqual([]);
        expect([...saves(a), ...saves(t2)]).toEqual([{ status: "appear_offline" }]);
        expect([a, t2].map(tab => [tab.shell.prefs.shownStatus().appear_offline, tab.shell.prefs.isChoicePending()])).toEqual([[false, false], [false, false]]);
        expect(t2.toasts.filter(t => t.code === "status").map(t => t.text)).toEqual(["Chat is read only tonight while Cedar Hill moves to its new server."]);
        expect(a.toasts.filter(t => t.code === "status")).toEqual([]);
        expect([t2.shell.state.isComposerOpen, t2.shell.state.service.state]).toEqual([false, "read_only"]);
        expect([a.shell.state.isComposerOpen, a.shell.state.service.state]).toEqual([true, "normal"]);
    });

    test("B's own choice refused read only in A's call, heard on B's channel: B closes as its own refused call would", async () => {
        const b = browser();
        const a = await b.open();
        // B's session holds a token that names no one when the lock reaches it, so A's copy sends B's choice
        const t2 = await b.open(null);
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        a.statusAnswers.value = [statusSaveFailures.readOnlyBanner as { status: number, body: unknown }];

        void t2.shell.prefs.setStatus(hidden);
        await advance(3001);
        await advance(0);

        expect([saves(a), saves(t2)]).toEqual([[{ status: "appear_offline" }], []]);
        expect([t2.shell.state.isComposerOpen, t2.shell.state.service.state]).toEqual([false, "read_only"]);
        expect(t2.toasts.filter(t => t.code === "status").map(t => t.text)).toEqual(["Chat is read only tonight while Cedar Hill moves to its new server."]);
        expect(a.toasts.filter(t => t.code === "status")).toEqual([]);
    });
});

// Mark unread from the open conversation: the shell wires the message's action to the read
// tracker's hold, the timeline's line and the sidebar row, and ends the hold on a send in the room
// and on Mark as read.
describe("Mark unread in the open conversation", () => {
    const answer = { channel_id: channelA, read_cursor: 9, last_message_id: 10, is_marked_unread: true, first_unread_id: 10, unread_count: 1, mention_count: 0, all_mention_count: 0 };

    /** The shell started on channel A, its row in the sidebar read up to message 10. */
    async function startedOnRow(options: Parameters<typeof build>[0] = {}): Promise<ReturnType<typeof build>> {
        const h = build(options);
        h.exchangeSettings.value = { limits: { ...platformLimits, mark_all_max: 2000 } };
        h.bootstrap.value = { channels: [{ channel_id: channelA, name: "a", room_kind: "channel", is_member: true, is_unread: false, mention_count: 0, all_mention_count: 0, read_cursor: 10, last_message_id: 10 }] };
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;
        await settle();
        return h;
    }

    test("holds the visit at the mark: the open row is held, the line and the answer's count land, and nothing seen is saved", async () => {
        const h = await startedOnRow();
        h.listAnswers.chat_mark_unread = answer;
        const message = h.shell.timelines.state(channelA).messages[0];
        h.shell.seen(10);
        const before = h.saves.length;

        expect(await h.shell.messageActions.markUnread(channelA, message)).toBe(true);

        expect(h.listCalls).toContainEqual({ name: "chat_mark_unread", body: { p_channel_id: channelA, p_message_id: 10 } });
        expect(h.shell.isReadHeld(channelA)).toBe(true);
        expect(h.shell.timelines.state(channelA)).toEqual(expect.objectContaining({ firstUnreadId: 10, readCursor: 9, unreadCount: 1 }));
        expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 9, is_marked_unread: true }));

        h.shell.seen(10);
        h.fireBlur();
        await settle();
        expect(h.saves.length).toBe(before);
    });

    test("a send in the room and Mark as read each end the hold, and Mark as read then saves as before", async () => {
        const h = await started();
        h.listAnswers.chat_mark_unread = answer;
        const message = h.shell.timelines.state(channelA).messages[0];

        await h.shell.messageActions.markUnread(channelA, message);
        await h.shell.send("on my way");
        expect(h.shell.isReadHeld(channelA)).toBe(false);

        await h.shell.messageActions.markUnread(channelA, message);
        expect(h.shell.isReadHeld(channelA)).toBe(true);
        const before = h.saves.length;
        h.shell.markRead(10);
        await settle();

        expect(h.shell.isReadHeld(channelA)).toBe(false);
        expect(h.saves.slice(before).map(s => `${s.channelId}:${s.messageId}`)).toEqual([`${channelA}:10`]);
    });

    // A phone's Back leaves the room open under the list, so its visit, and the hold, go on. Coming
    // back to it is a new look at the room: the hold ends, and what is read from then is saved.
    test("coming back to the open room ends the hold, and what is read after is saved", async () => {
        const h = await startedOnRow();
        h.listAnswers.chat_mark_unread = answer;
        const message = h.shell.timelines.state(channelA).messages[0];
        await h.shell.messageActions.markUnread(channelA, message);
        const before = h.saves.length;

        h.shell.cameBack(channelA);
        expect(h.shell.isReadHeld(channelA)).toBe(false);
        h.shell.seen(10);
        h.fireBlur();
        await settle();

        expect(h.saves.slice(before).map(s => `${s.channelId}:${s.messageId}`)).toEqual([`${channelA}:10`]);
    });

    // The same room on two of the person's devices. Every mark has a number, and a read counts only
    // when it had heard of the newest one, so what this page hears, in whatever order, ends the same.
    describe("made on another device", () => {
        const row = { channel_id: channelA, name: "a", room_kind: "channel", is_member: true, is_unread: false, is_marked_unread: false, is_kept_by_schedule: false, mark_no: null as number | null, mention_count: 0, all_mention_count: 0, read_cursor: 10, last_message_id: 10 };
        const mentioned = { channel_id: channelA, parent_id: null, message_id: 10, created_at: "2026-09-23T10:00:00Z", in_channel: true };

        /** The platform's word of the mark of this number, as its signal and the mark's answer carry it. */
        const markOf = (no: number): Record<string, unknown> => ({ ...answer, mention_count: 1, mark_no: no, is_kept_by_schedule: false });

        /** Its word of the room read past the mark of this number, or before any for null. */
        const readOf = (no: number | null): Record<string, unknown> => ({ channel_id: channelA, read_cursor: 10, last_message_id: 10, is_marked_unread: false, mark_no: no, is_kept_by_schedule: false });

        /** The sidebar over the room as marked, its row made anew at each read, since the page writes on what it is given. */
        const listMarked = (no: number, extra: Record<string, unknown> = {}): unknown => ({
            get channels() {
                return [{ ...row, read_cursor: 9, is_unread: true, is_marked_unread: true, mark_no: no, mention_count: 1, ...extra }];
            },
            me: { unread_mentions: [mentioned] }
        });

        /** The sidebar over the room as read, after the mark of this number. */
        const listRead = (no: number | null): unknown => ({
            get channels() {
                return [{ ...row, mark_no: no }];
            }
        });

        type Harness = ReturnType<typeof build>;

        const savesOf = (h: Harness, from: number): unknown[] => h.saves.slice(from).map(s => [s.channelId, s.messageId, s.markNo]);
        const answerSave = (h: Harness, answered: Record<string, unknown>): void => h.saves[h.saves.length - 1].answer.resolve(fakeResponse(200, answered));

        /** Channel A read here through its message 10, saved or not. */
        async function readThrough(isSaved: boolean): Promise<Harness> {
            const h = await startedOnRow();
            topicOf(h, personalTopic(tenant, person)).status?.("SUBSCRIBED");
            h.shell.seen(10);
            if (isSaved) {
                h.fireBlur();
                answerSave(h, readOf(null));
            }
            await settle();
            return h;
        }

        /** The person's own line drops and is joined again, and the sidebar that follows is read. */
        async function dropped(h: Harness, meanwhile: () => void = () => undefined): Promise<void> {
            const own = topicOf(h, personalTopic(tenant, person));
            own.status?.("CHANNEL_ERROR", new Error("socket closed: 1006 (network lost)"));
            await settle();
            meanwhile();
            jest.spyOn(Math, "random").mockReturnValue(0);
            own.status?.("SUBSCRIBED");
            await new Promise(resolve => setTimeout(resolve, 5));
            await settle();
        }

        /** The room stands here as the mark left it: held, with its line, its count and its mention. */
        function expectHeld(h: Harness): void {
            expect(h.shell.isReadHeld(channelA)).toBe(true);
            expect(h.shell.timelines.state(channelA)).toEqual(expect.objectContaining({ firstUnreadId: 10, readCursor: 9, unreadCount: 1 }));
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 9, is_unread: true, is_marked_unread: true, mention_count: 1 }));
            expect(h.shell.mentions.state.hasDot).toBe(true);
        }

        /** The room stands here read: no hold, and its row plain. */
        function expectRead(h: Harness): void {
            expect(h.shell.isReadHeld(channelA)).toBe(false);
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 10, is_unread: false, is_marked_unread: false }));
        }

        /** The platform refusing a call for now, as over a cap. */
        const refusedNow = (): Response => fakeResponse(429, { code: "PT429", message: "rpc.rate_limited", details: "1", hint: "Too many requests." });

        /** Marks message 10 here, the platform answering as told. */
        const markHere = (h: Harness): Promise<boolean> => h.shell.messageActions.markUnread(channelA, h.shell.timelines.state(channelA).messages[0]);

        afterEach(() => {
            jest.restoreAllMocks();
        });

        test.each([
            ["saved", true],
            ["not saved yet", false]
        ])("holds here over a reading %s, and leaving saves nothing", async (_name, isSaved) => {
            const h = await readThrough(isSaved);
            h.bootstrap.value = listMarked(1);
            const before = h.saves.length;

            personal(h, "channel.read", markOf(1));
            await settle();

            expectHeld(h);
            h.shell.seen(10);
            h.fireBlur();
            void h.shell.selectChannel(channelB);
            await settle();
            expect(h.saves.length).toBe(before);
        });

        test("while the line was down holds once it is back, over a reading not saved yet too", async () => {
            const h = await readThrough(false);
            await dropped(h, () => h.bootstrap.value = listMarked(1));

            expectHeld(h);
            h.fireBlur();
            await settle();
            expect(h.saves).toEqual([]);
        });

        // What came while the line was down is drawn by the catch-up and is in view at once, before
        // the sidebar has said anything: nobody read it after the mark.
        test("while the line was down holds over messages that came into view by themselves", async () => {
            const h = await readThrough(true);
            await dropped(h, () => {
                h.bootstrap.value = listMarked(1, { last_message_id: 11 });
                h.shell.seen(11);
            });

            expect(h.shell.isReadHeld(channelA)).toBe(true);
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 9, is_unread: true }));
        });

        // The page heard nothing of the mark, so its save names an older number and the platform
        // leaves the room marked: the answer is how the page learns.
        test("and not heard of: the save names no mark, the answer says the mark stands, and the room is held", async () => {
            const h = await readThrough(false);
            h.fireBlur();
            await settle();
            expect(savesOf(h, 0)).toEqual([[channelA, 10, 0]]);
            h.bootstrap.value = listMarked(1);

            answerSave(h, { read_cursor: 9, last_message_id: 10, is_marked_unread: true, mark_no: 1, is_kept_by_schedule: false });
            await settle();

            expectHeld(h);
            h.fireBlur();
            await settle();
            expect(h.saves.length).toBe(1);
        });

        test("and read again elsewhere, none of it heard: the save the platform left is made again under the number its answer named", async () => {
            const h = await readThrough(false);
            h.fireBlur();
            await settle();
            answerSave(h, { read_cursor: 9, last_message_id: 10, is_marked_unread: false, mark_no: 1, is_kept_by_schedule: false });
            await settle();
            expect(h.shell.isReadHeld(channelA)).toBe(false);

            h.fireBlur();
            await settle();
            expect(savesOf(h, 1)).toEqual([[channelA, 10, 1]]);
        });

        // The save set out before the mark was heard. The platform took the mark first and left the
        // save, or took the save first; the page hears the two in either order.
        test.each([
            ["the platform left it, its answer last", ["mark", "refused"]],
            ["the platform left it, its answer first", ["refused", "mark"]],
            ["the platform took it before the mark, its answer last", ["mark", "taken"]],
            ["the platform took it before the mark, its answer first", ["taken", "mark"]]
        ])("a save on its way as the mark is made ends held: %s", async (_name, order) => {
            const h = await readThrough(false);
            h.fireBlur();
            await settle();
            h.bootstrap.value = listMarked(1);

            for (const word of order) {
                if (word === "mark") {
                    personal(h, "channel.read", markOf(1));
                }
                else {
                    answerSave(h, word === "taken" ? readOf(null) : { ...markOf(1), first_unread_id: undefined, unread_count: undefined, mention_count: undefined, all_mention_count: undefined });
                }
                await settle();
            }

            expectHeld(h);
        });

        // The number wins, and at one number that the mark has ended does.
        test.each([
            [["mark 1", "read 1"], false],
            [["read 1", "mark 1"], false],
            [["mark 1", "read null"], true],
            [["read null", "mark 1"], true],
            [["mark 1", "read 1", "mark 2"], true],
            [["mark 2", "mark 1", "read 1"], true],
            [["read 1", "mark 2", "mark 1"], true],
            [["mark 2", "read 2", "mark 1"], false],
            [["read 2", "read 1", "mark 2"], false]
        ])("heard as %j, the room is held: %s", async (words, isHeld) => {
            const h = await readThrough(true);
            for (const word of words) {
                const [kind, no] = word.split(" ");
                const number = no === "null" ? null : Number(no);
                personal(h, "channel.read", kind === "mark" ? markOf(number ?? 0) : readOf(number));
                await settle();
            }

            expect(h.shell.isReadHeld(channelA)).toBe(isHeld);
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining(isHeld
                ? { read_cursor: 9, is_unread: true, is_marked_unread: true }
                : { read_cursor: 10, is_unread: false, is_marked_unread: false }));
        });

        test("while the room's history is on its way holds the visit, which the history landing keeps, with the line drawn again", async () => {
            const h = await readThrough(true);
            void h.shell.selectChannel(channelB);
            await settle();
            const back = h.shell.selectChannel(channelA);
            await settle();
            h.bootstrap.value = listMarked(1);
            const before = h.saves.length;

            personal(h, "channel.read", markOf(1));
            await settle();
            expect(h.shell.isReadHeld(channelA)).toBe(true);

            // read before the mark reached it, so it says nothing of the mark
            h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(10), read_cursor: 10, unread_count: 0 }));
            await back;
            await settle();

            expectHeld(h);
            h.shell.seen(10);
            void h.shell.selectChannel(channelB);
            await settle();
            expect(savesOf(h, before)).toEqual([]);
        });

        test("ends as it does where it was made: coming back to the room reads it, and the save names the mark", async () => {
            const h = await readThrough(true);
            h.bootstrap.value = listMarked(1);
            personal(h, "channel.read", markOf(1));
            await settle();
            const before = h.saves.length;

            void h.shell.selectChannel(channelB);
            await settle();
            const back = h.shell.selectChannel(channelA);
            await settle();
            answerHistory(h, channelA, 10);
            await back;
            await settle();
            expect(h.shell.isReadHeld(channelA)).toBe(false);
            // the sidebar goes on naming the mark until the reading is saved, and it is not taken up again
            personal(h, "channel.updated", { channel_id: channelA });
            await settle();
            expect(h.shell.isReadHeld(channelA)).toBe(false);
            h.shell.seen(10);
            h.fireBlur();
            await settle();

            expect(savesOf(h, before)).toEqual([[channelA, 10, 1]]);
        });

        test("ends as the person chooses the room it stands in again", async () => {
            const h = await readThrough(true);
            personal(h, "channel.read", markOf(1));
            await settle();
            expect(h.shell.isReadHeld(channelA)).toBe(true);

            void h.shell.selectChannel(channelA);
            await settle();

            expect(h.shell.isReadHeld(channelA)).toBe(false);
        });

        test("a room already marked as the page loads is read by opening it, and its row stays plain as the person leaves", async () => {
            const h = build();
            h.bootstrap.value = listMarked(3);
            const starting = h.shell.start();
            await settle();
            answerHistory(h, channelA, 10);
            await starting;
            await settle();
            expect(h.shell.isReadHeld(channelA)).toBe(false);

            h.shell.seen(10);
            await settle();
            void h.shell.selectChannel(channelB);
            await settle();

            expect(savesOf(h, 0)).toEqual([[channelA, 10, 3]]);
            expect(h.shell.channels.rowOf(channelA)?.is_unread).toBe(false);
        });

        // The room the browser remembers opens without the sidebar. Only the read asked for as the page
        // loads belongs to that opening; one asked for later can name a mark made since.
        test("while the first sidebar had failed holds once a later one tells of it", async () => {
            const h = build();
            h.bootstrapRefusal.value = sidebarRefused;
            const starting = h.shell.start();
            await settle();
            answerHistory(h, channelA, 10);
            await starting;
            await settle();
            h.shell.seen(10);
            await settle();
            expect(h.shell.state.activeChannelId).toBe(channelA);
            expect(h.shell.channels.loadState).toBe("failed");

            h.bootstrapRefusal.value = null;
            h.bootstrap.value = listMarked(1);
            h.shell.channels.retryLoad();
            await settle();
            h.fireBlur();
            await settle();

            expect(savesOf(h, 0)).toEqual([]);
            expectHeld(h);
        });

        test("a sidebar asked for before the first has answered still belongs to the page's load", async () => {
            const h = build();
            h.heldBootstraps.value = [];
            const starting = h.shell.start();
            await settle();
            personal(h, "membership.changed", { channel_id: channelA });
            await settle();
            for (let n = 0; n < h.heldBootstraps.value.length; n++) {
                h.heldBootstraps.value[n].resolve(fakeResponse(200, listMarked(3)));
                await settle();
            }
            expect(h.heldBootstraps.value.length).toBeGreaterThan(1);
            answerHistory(h, channelA, 10);
            await starting;
            await settle();

            expect(h.shell.isReadHeld(channelA)).toBe(false);
        });

        /** Message 10 marked here with its answer held, and the room left and come back to meanwhile. */
        async function backBeforeAnswer(newest: number): Promise<{ h: Harness, answered: (word: Record<string, unknown>) => Promise<void> }> {
            const h = await readThrough(true);
            h.bootstrap.value = newest === 1 ? listMarked(1) : listMarked(2, { read_cursor: 8 });
            const held = deferred<unknown>();
            h.listAnswers.chat_mark_unread = () => held.promise;
            const marking = markHere(h);
            await settle();
            void h.shell.selectChannel(channelB);
            await settle();
            const back = h.shell.selectChannel(channelA);
            await settle();
            answerHistory(h, channelA, 10);
            await back;
            await settle();
            h.shell.seen(10);
            return {
                h,
                answered: async word => {
                    held.resolve(word);
                    await marking;
                    await settle();
                }
            };
        }

        test("holds at once in a room come back to before a mark made here was answered, and through that answer", async () => {
            const { h, answered } = await backBeforeAnswer(2);
            const before = h.saves.length;

            personal(h, "channel.read", { ...markOf(2), read_cursor: 8, first_unread_id: 9, unread_count: 2 });
            h.fireBlur();
            await settle();
            expect(savesOf(h, before)).toEqual([]);
            expect(h.shell.isReadHeld(channelA)).toBe(true);

            await answered(markOf(1));
            h.fireBlur();
            await settle();
            expect(savesOf(h, before)).toEqual([]);
            expect(h.shell.isReadHeld(channelA)).toBe(true);
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 8, is_unread: true }));
        });

        test("a room come back to before the mark made here was answered is read, once the answer says the mark was that one", async () => {
            const { h, answered } = await backBeforeAnswer(1);
            const before = h.saves.length;

            personal(h, "channel.read", markOf(1));
            await settle();
            await answered(markOf(1));
            expect(h.shell.isReadHeld(channelA)).toBe(false);
            h.shell.seen(10);
            h.fireBlur();
            await settle();

            expect(savesOf(h, before)).toEqual([[channelA, 10, 1]]);
        });

        test.each(["before", "after"])("holds the room on screen while a message an AI prepared is sent to a room left as it opened (heard of %s the send)", async heard => {
            const started = "c0000009-0000-4000-8000-000000000000";
            const h = await startedOnRow({
                aiState: "allowed",
                startDirectMessage: async () => ({ code: "ok", channelGuid: started, isPending: false, message: null, personAliasGuid: null })
            });
            topicOf(h, personalTopic(tenant, person)).status?.("SUBSCRIBED");
            const prepared = {
                id: "a1000001-0000-4000-8000-000000000001", app_name: "Claude Code", name: "Bo", person_alias_guid: "a0000002-0000-4000-8000-000000000000",
                audience: { kind: "person" }, prepared_at: "2026-12-21T15:00:00Z", expires_at: null, body: "From my AI"
            };
            h.listAnswers["chat_ai_get_message"] = { is_on: true, opened: prepared, waiting: null };
            await h.shell.ai.message.refresh();
            await settle();
            (h.shell.ai.message.state as { isHeld: boolean }).isHeld = false;

            const sending = h.shell.ai.message.send("From my AI", () => true);
            await settle();
            expect(h.shell.state.activeChannelId).toBe(started);
            const back = h.shell.selectChannel(channelA);
            await settle();
            answerHistory(h, channelA, 10);
            await back;
            const before = h.saves.length;
            h.shell.seen(10);

            if (heard === "before") {
                personal(h, "channel.read", markOf(1));
                await settle();
                expect(h.shell.isReadHeld(channelA)).toBe(true);
            }
            answerHistory(h, started, 0);
            await sending;
            await settle();
            expect(h.sent.map(s => s.channelId)).toEqual([started]);
            if (heard === "after") {
                personal(h, "channel.read", markOf(1));
                await settle();
            }

            expect(h.shell.isReadHeld(channelA)).toBe(true);
            h.shell.seen(10);
            void h.shell.selectChannel(channelB);
            await settle();
            expect(savesOf(h, before)).toEqual([]);
        });

        test("the same message marked again in a room opened as marked holds it again", async () => {
            const h = await readThrough(true);
            personal(h, "channel.read", markOf(1));
            await settle();
            h.shell.cameBack(channelA);
            expect(h.shell.isReadHeld(channelA)).toBe(false);

            h.listAnswers.chat_mark_unread = markOf(1);
            await markHere(h);

            expect(h.shell.isReadHeld(channelA)).toBe(true);
        });

        test.each([
            ["the room is read there", (h: Harness) => personal(h, "channel.read", readOf(1))],
            ["all is marked read there", (h: Harness) => personal(h, "channel.read_all", { id: "x" })],
            ["it is read there with the line down here", (h: Harness) => dropped(h)]
        ])("ends once %s", async (_name, elsewhere) => {
            const h = await readThrough(true);
            h.bootstrap.value = listMarked(1);
            personal(h, "channel.read", markOf(1));
            await settle();
            expect(h.shell.isReadHeld(channelA)).toBe(true);

            h.bootstrap.value = listRead(1);
            await elsewhere(h);
            await settle();

            expectRead(h);
        });

        // The platform says nothing for a repeat, so all this page is told of the one mark is what it
        // heard before pressing.
        test("the same message marked here too is that one mark, and Mark all as read on the other device ends it", async () => {
            const h = await readThrough(true);
            h.bootstrap.value = listMarked(1);
            personal(h, "channel.read", markOf(1));
            await settle();
            h.listAnswers.chat_mark_unread = markOf(1);
            expect(await markHere(h)).toBe(true);
            expectHeld(h);

            h.bootstrap.value = listRead(1);
            personal(h, "channel.read_all", { id: "x" });
            await settle();

            expectRead(h);
        });

        test("a repeat answered after the mark has ended is not taken up", async () => {
            const h = await readThrough(true);
            personal(h, "channel.read", markOf(1));
            await settle();
            const held = deferred<unknown>();
            h.listAnswers.chat_mark_unread = () => held.promise;
            const marking = markHere(h);
            await settle();
            personal(h, "channel.read", readOf(1));
            await settle();

            held.resolve(markOf(1));
            expect(await marking).toBe(true);
            await settle();

            expectRead(h);
        });

        test("a read from before a mark made here, heard after it, does not end it; one that knew of it does", async () => {
            const h = await readThrough(true);
            h.listAnswers.chat_mark_unread = markOf(1);
            h.bootstrap.value = listMarked(1);
            await markHere(h);

            personal(h, "channel.read", readOf(null));
            await settle();
            expect(h.shell.isReadHeld(channelA)).toBe(true);
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 9, is_unread: true }));

            personal(h, "channel.read", markOf(1));
            personal(h, "channel.read", readOf(1));
            await settle();
            expectRead(h);
        });

        test.each([
            ["after its answer", false],
            ["before its answer", true]
        ])("a mark made here and let go is not taken up again by its own signal, heard %s", async (_name, isSignalFirst) => {
            const h = await readThrough(true);
            const held = deferred<unknown>();
            h.listAnswers.chat_mark_unread = () => held.promise;
            const marking = markHere(h);
            await settle();
            h.shell.cameBack(channelA);

            const steps = [() => personal(h, "channel.read", markOf(1)), () => held.resolve(markOf(1))];
            for (const step of isSignalFirst ? steps : steps.reverse()) {
                step();
                await settle();
            }
            await marking;

            expect(h.shell.isReadHeld(channelA)).toBe(false);
            h.shell.seen(10);
            const before = h.saves.length;
            h.fireBlur();
            await settle();
            expect(savesOf(h, before)).toEqual([[channelA, 10, 1]]);
        });

        test("a mark made here goes out at once, over a save still on its way", async () => {
            const h = await readThrough(false);
            h.fireBlur();
            await settle();
            h.listAnswers.chat_mark_unread = markOf(1);

            expect(await markHere(h)).toBe(true);
            answerSave(h, readOf(null));
            await settle();

            expect(h.shell.isReadHeld(channelA)).toBe(true);
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 9, is_unread: true, is_marked_unread: true }));
        });

        test("a mark refused here goes back to the one it was pressed over", async () => {
            const h = await readThrough(true);
            h.bootstrap.value = listMarked(1);
            personal(h, "channel.read", markOf(1));
            await settle();
            h.listAnswers.chat_mark_unread = refusedNow;
            expect(await markHere(h)).toBe(false);

            expectHeld(h);
        });

        test("Mark all as read refused puts the hold and the bold back", async () => {
            const h = await readThrough(true);
            h.listAnswers.chat_mark_all_read = refusedNow;
            h.bootstrap.value = listMarked(1);
            personal(h, "channel.read", markOf(1));
            await settle();

            h.shell.markAll.ask();
            await h.shell.markAll.confirm();
            await settle();

            expect(h.listCalls.filter(c => c.name === "chat_mark_all_read").map(c => c.body)).toEqual([{ p_channel_ids: [channelA] }]);
            expectHeld(h);
        });

        test("Mark all as read answered ends the mark, and a late word of it is not taken up", async () => {
            const h = await readThrough(true);
            h.bootstrap.value = listMarked(1);
            personal(h, "channel.read", markOf(1));
            await settle();
            h.listAnswers.chat_mark_all_read = { rows: [readOf(1)] };

            h.shell.markAll.ask();
            await h.shell.markAll.confirm();
            personal(h, "channel.read", markOf(1));
            await settle();

            expectRead(h);
        });

        // Another tab says what it read before its save has gone, and the save can fail.
        test("another tab's reading ends no mark: the platform's next word of it stands", async () => {
            const browser = createChannelFake();
            const h = build({ channel: browser.open });
            h.bootstrap.value = { channels: [{ ...row }, { ...row, channel_id: channelB }] };
            const starting = h.shell.start();
            await settle();
            answerHistory(h, channelA, 10);
            await starting;
            void h.shell.selectChannel(channelB);
            await settle();
            personal(h, "channel.read", markOf(1));
            await settle();
            const line = browser.open(`rock-chat:reads:v2:${tenant}:${person}`);
            const tell = async (no: number): Promise<void> => {
                line.postMessage({ person_alias_guid: person, channel_id: channelA, read_cursor: 10, mark_no: no });
                await new Promise(resolve => setTimeout(resolve, 0));
                await settle();
            };

            await tell(0);
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 9, is_unread: true }));
            await tell(1);
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 10 }));

            personal(h, "channel.read", markOf(1));
            await settle();
            expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ read_cursor: 9, is_unread: true, is_marked_unread: true }));
        });

        // A scheduled message of the person's going out keeps a room unread that they had not read,
        // by the same signal and in the same row: nobody marked it, whatever number an older mark left.
        test.each([
            ["heard", null],
            ["heard", 2],
            ["listed", null],
            ["listed", 2]
        ])("a scheduled message going out, %s beside the number %s, holds nothing: the room goes on being read, and is saved", async (how, no) => {
            const h = await readThrough(false);
            const kept = { mark_no: no, is_kept_by_schedule: true };
            if (how === "heard") {
                personal(h, "channel.read", { ...markOf(1), ...kept, last_message_id: 11 });
                await settle();
            }
            else {
                await dropped(h, () => h.bootstrap.value = { channels: [{ ...row, read_cursor: 9, is_unread: true, is_marked_unread: true, ...kept }] });
            }

            expect(h.shell.isReadHeld(channelA)).toBe(false);
            h.fireBlur();
            await settle();
            expect(savesOf(h, 0)).toEqual([[channelA, 10, no ?? 0]]);
        });
    });

    test("coming back to a room that is not the open one holds on", async () => {
        const h = await startedOnRow();
        h.listAnswers.chat_mark_unread = answer;
        await h.shell.messageActions.markUnread(channelA, h.shell.timelines.state(channelA).messages[0]);

        h.shell.cameBack(channelB);

        expect(h.shell.isReadHeld(channelA)).toBe(true);
    });

    // A read's signal that comes while the mark is out may be from before it or after, and the mark's
    // own signal may never come: the sidebar, read once, says how the room stands.
    test.each([
        ["before it", { read_cursor: 9, is_unread: true, is_marked_unread: true }],
        ["after it", { read_cursor: 10, is_unread: false, is_marked_unread: false }]
    ])("an answer that crosses the signal of a read stored %s ends as the platform holds the room, with one sidebar read", async (_when, stored) => {
        const h = await startedOnRow();
        const held = deferred<unknown>();
        h.listAnswers.chat_mark_unread = () => held.promise;
        const marking = h.shell.messageActions.markUnread(channelA, h.shell.timelines.state(channelA).messages[0]);
        await settle();
        const before = h.counts.bootstraps;
        h.bootstrap.value = { channels: [{ channel_id: channelA, name: "a", room_kind: "channel", is_member: true, mention_count: 0, all_mention_count: 0, last_message_id: 10, ...stored }] };

        topicOf(h, personalTopic(tenant, person)).listeners["broadcast"]?.({ event: "channel.read", payload: { channel_id: channelA, read_cursor: 10, last_message_id: 10, is_marked_unread: false } });
        held.resolve(answer);
        expect(await marking).toBe(true);
        await settle();

        expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining(stored));
        expect(h.counts.bootstraps).toBe(before + 1);
    });

    // The mark takes back a mention the page let go of, so the sidebar is read, before or after the
    // newer mention reached the platform; its answer lists every mention it counts.
    test.each([
        ["read before it", [10]],
        ["read after it", [10, 12]]
    ])("an answer that comes back after a newer mention was counted keeps it, the sidebar %s", async (_name, ids) => {
        const h = await startedOnRow();
        h.bootstrap.value = {
            channels: [{ channel_id: channelA, name: "a", room_kind: "channel", is_member: true, is_unread: true, is_marked_unread: true, mention_count: 1, all_mention_count: ids.length - 1, read_cursor: 9, last_message_id: ids[ids.length - 1] }],
            me: { unread_mentions: ids.map(id => ({ channel_id: channelA, parent_id: null, message_id: id, created_at: "2026-10-19T10:00:00Z", in_channel: true })) }
        };
        const held = deferred<unknown>();
        h.listAnswers.chat_mark_unread = () => held.promise;
        const marking = h.shell.messageActions.markUnread(channelA, h.shell.timelines.state(channelA).messages[0]);
        await settle();
        const personal = topicOf(h, personalTopic(tenant, person)).listeners["broadcast"];
        const marked = { ...answer, mention_count: 1 };

        personal?.({ event: "channel.read", payload: marked });
        personal?.({ event: "channel.mention", payload: { channel_id: channelA, message_id: 12, parent_id: null, in_channel: true, all: true } });
        held.resolve(marked);
        await marking;
        await settle();

        expect(h.shell.channels.rowOf(channelA)).toEqual(expect.objectContaining({ mention_count: 1, all_mention_count: 1 }));
    });

    // The sidebar asks the tracker's hold, so the open room's row keeps the platform's unread while
    // the visit that saves nothing is held.
    test("a mention arriving in the held open room is counted on its row", async () => {
        const h = await startedOnRow();
        h.listAnswers.chat_mark_unread = answer;
        await h.shell.messageActions.markUnread(channelA, h.shell.timelines.state(channelA).messages[0]);

        personal(h, "channel.mention", { channel_id: channelA, message_id: 11, parent_id: null, in_channel: true, all: false });

        expect(h.shell.channels.rowOf(channelA)?.mention_count).toBe(1);
    });
});
// Search's files list is held by the shell's search, which hears the room's events beside the
// Pinned panel: a file sent there joins the list at the top, and a deleted message's files leave.
describe("Search's files, live", () => {
    const sam = "a0000005-0000-4000-8000-000000000000";
    const row = (channelId: string, rev: number): SidebarRow => ({ channel_id: channelId, room_kind: "group", title: "Room", is_member: true, last_message_id: 10, last_message_preview: "m10", is_unread: false, rev } as unknown as SidebarRow);

    /** Answers every history call waiting for channel A with message 10 at this revision. */
    async function answerAt(h: ReturnType<typeof build>, rev: number): Promise<void> {
        while (h.history[channelA]?.length) {
            h.history[channelA].shift()?.resolve(fakeResponse(200, { ...page(10), rev }));
            await settle();
        }
    }

    function channelEvent(h: ReturnType<typeof build>, event: string, payload: Record<string, unknown>): void {
        topicOf(h, channelTopic(tenant, channelA)).listeners["broadcast"]?.({ event, payload });
    }

    test("a file sent in the room joins the list at the top, and a deleted message's files leave it", async () => {
        const h = build();
        h.listAnswers.chat_list_threads = { threads: [], has_more: false };
        h.listAnswers.chat_list_mentions = { mentions: [], has_more: false };
        h.listAnswers.chat_list_files = { files: [], cursor: null };
        h.bootstrap.value = { channels: [row(channelA, 5)], me: { blocked_aliases: [] } };
        const starting = h.shell.start();
        await settle();
        await answerAt(h, 5);
        await starting;
        await settle();
        topicOf(h, channelTopic(tenant, channelA)).status?.("SUBSCRIBED");
        await settle();
        await answerAt(h, 5);

        await h.shell.search.begin({ scope: "conversation", channelId: channelA });
        await h.shell.search.setSubject("files");
        expect(h.listCalls.filter(c => c.name === "chat_list_files").map(c => c.body.p_channel_id)).toEqual([channelA]);

        channelEvent(h, "message.created", {
            id: 11, channel_id: channelA, person_alias_guid: sam, message_type: "text", body: null, parent_id: null, rev: 6,
            sender_nick_name: "Sam", sender_last_name: "Ortiz", created_at: "2026-09-23T10:01:00Z",
            attachments: [{ id: "u1", key: `${tenant}/${channelA}/u1.pdf`, kind: "file", name: "plan.pdf", size: 1200, type: "application/pdf", width: null, height: null, preview: null }]
        });
        expect(h.shell.search.state.files.rows.map(r => r.id)).toEqual(["u1"]);

        channelEvent(h, "message.deleted", { id: 11, channel_id: channelA, deleted_at: "2026-09-23T10:02:00Z", rev: 7 });
        expect(h.shell.search.state.files.rows).toEqual([]);
    });
});

// supabase-js can send its heartbeat from a worker, so a hidden tab's slowed timers never let the
// socket time out; on a page that blocks workers it disconnects at the worker's error instead.
describe("the heartbeat's worker", () => {
    test.each([
        ["ran", async () => true, true],
        ["could not run", async () => false, false],
        ["was never asked", undefined, false]
    ] as Array<[string, ShellOptions["probeWorker"], boolean]>)("a probe worker that %s decides the realtime client's worker", async (_name, probeWorker, isWorker) => {
        const h = build({ probeWorker });
        const starting = h.shell.start();
        await settle();
        answerHistory(h, channelA, 10);
        await starting;

        expect(h.realtimeOptions).toHaveLength(1);
        expect(h.realtimeOptions[0].worker).toBe(isWorker);
        expect(typeof h.realtimeOptions[0].reconnectAfterMs).toBe("function");
    });
});

// The whole block over the real shell, with only the platform's answers held: what a person who
// has gone on, or begun to write, meets when an answer they no longer wait for arrives.
describe("an answer that arrives after the person has gone on", () => {
    const ted = "a0000001-0000-4000-8000-000000000000";
    const bo = "a0000002-0000-4000-8000-000000000000";
    let wrapper: VueWrapper;
    let original: TimelineMessage;
    let width = 1200;

    const target = (name: string): string => `[data-testid='${name}']`;
    const box = (): HTMLElement => wrapper.get(target("composer-input")).element as HTMLElement;

    beforeAll(() => {
        // jsdom computes no sizes: the block is a desktop's width unless a test says a phone's, and nothing scrolls into view
        window.ResizeObserver = class {
            constructor(private readonly callback: ResizeObserverCallback) { }
            observe(element: Element): void {
                this.callback([{ target: element, contentRect: { width, height: 800 } } as unknown as ResizeObserverEntry], this);
            }
            unobserve(): void { /* It reports once. */ }
            disconnect(): void { /* As above. */ }
        };
        window.IntersectionObserver ??= class {
            observe(): void { /* jsdom computes no intersections. */ }
            unobserve(): void { /* As above. */ }
            disconnect(): void { /* As above. */ }
            takeRecords(): IntersectionObserverEntry[] {
                return [];
            }
        } as unknown as typeof IntersectionObserver;
    });

    beforeEach(() => jest.useFakeTimers());

    afterEach(async () => {
        wrapper.unmount();
        width = 1200;
        await settle();
        mockChat = null;
        mockNotify = null;
        jest.useRealTimers();
        jest.restoreAllMocks();
        document.body.replaceChildren();
        localStorage.clear();
    });

    async function flush(ms = 0): Promise<void> {
        await settle();
        await jest.advanceTimersByTimeAsync(ms);
        await settle();
    }

    /** Mounts chat with Team open on one message, "Meet at 8", and Prayer beside it. */
    async function mountChat(options: Parameters<typeof build>[0] = {}, setUp?: (h: ReturnType<typeof build>) => void, sender = ted, replies = 0): Promise<ReturnType<typeof build>> {
        const h = mockChat = build({ aiState: "allowed", ...options });
        const rooms = [[channelA, "Team"], [channelB, "Prayer"]].map(([channel_id, name]) =>
            ({ channel_id, name, title: name, channel_type: "shared", is_public: false, room_kind: "channel", is_member: true, can_post: true, unread_count: 0 }));
        h.bootstrap.value = { channels: rooms };
        rooms.forEach(row => h.channelFacts[row.channel_id] = memberFacts(row.channel_id, row));
        setUp?.(h);
        const chat = (await import("../../../../src/Communication/Chat/chatShell.obs")).default;
        wrapper = mount(chat, { attachTo: document.body });
        await flush();
        original = { ...page(10).messages[0], sender_nick_name: "Ted", body: "Meet at 8", person_alias_guid: sender, reply_count: replies, created_at: new Date().toISOString() };
        h.history[channelA].shift()!.resolve(fakeResponse(200, { ...page(10), messages: [original] }));
        await flush(100);
        return h;
    }

    async function go(channelId: string): Promise<void> {
        await wrapper.get(`${target("channel-row")}[data-channel-id='${channelId}']`).trigger("click");
        await flush();
        if (mockChat!.history[channelId]?.length) {
            answerHistory(mockChat!, channelId, 20);
        }
        await flush(100);
    }

    async function choose(kind: "replyInDm" | "edit" | "quote" | "report" | "forward"): Promise<void> {
        wrapper.getComponent(MessageFeed).vm.$emit("messageAction", { kind, message: original });
        await flush();
    }

    /** Types in the box that has focus. */
    function type(text: string): void {
        typeText(document.activeElement!, text);
    }

    /** Pastes in the box that has focus, which takes the words in itself. */
    function paste(text: string): void {
        const pasted = new Event("paste", { bubbles: true, cancelable: true });
        document.activeElement!.dispatchEvent(Object.assign(pasted, { clipboardData: { files: [], types: ["text/plain"], getData: () => text } }));
    }

    async function enter(): Promise<void> {
        document.activeElement!.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", code: "Enter", keyCode: 13, bubbles: true, cancelable: true }));
        await flush(100);
    }

    const sentBy = (h: ReturnType<typeof build>): unknown[] => h.sent.map(sent => [sent.channelId, sent.body, sent.args.p_quoted_message_id ?? null]);

    // The page shows itself before a slow sidebar and slow facts are in, so a message can be written
    // before anything says whether the person is in the channel. That alone never joins them to it.
    test.each([
        ["a member taken out since", "waiting behind the first", true, false],
        ["a member taken out since", "tried again", true, true],
        ["a guest", "waiting behind the first", false, false],
        ["a guest", "tried again", false, true]
    ])("words %s wrote before the page knew whether they were in join nobody, %s, and go once they press Join", async (_who, _how, isMember, isRetried) => {
        const refusal = { status: 403, body: { code: "42501", message: "authz.join_required", hint: "Join this channel to post." } };
        const joinChannel = jest.fn(async () => ({ code: "ok", message: null, isPending: false }) as never);
        const factsOf = (isIn: boolean): Record<string, unknown> => memberFacts(channelA, { is_public: true, is_member: isIn, can_post: isIn, can_post_code: isIn ? null : "authz.join_required" });
        const h = await mountChat({ joinChannel }, h => {
            h.heldBootstraps.value = [];
            h.heldFacts[channelA] = deferred<Response>();
            h.heldSends.value = [];
            h.sendRefusals.value = isRetried ? [{ status: 503, body: { code: "PT503", message: "rpc.unavailable" } }] : isMember ? [] : [refusal];
        });
        await flush(2600);
        expect([h.shell.channels.rowOf(channelA), h.shell.rooms.factsOf(channelA)]).toEqual([undefined, null]);
        for (const body of ["first", "second"]) {
            box().focus();
            type(body);
            await flush(50);
            await enter();
        }
        expect(h.sent.map(sent => sent.body)).toEqual(["first"]);
        const [first] = h.heldSends.value!;
        h.heldSends.value = null;

        // both reads land, and then a leader takes the member out
        const listed = h.bootstrap.value as { channels: SidebarRow[] };
        const without = { ...listed, channels: listed.channels.filter(row => row.channel_id !== channelA) };
        h.heldBootstraps.value![0].resolve(fakeResponse(200, isMember ? listed : without));
        h.heldBootstraps.value = null;
        h.heldFacts[channelA].resolve(fakeResponse(200, factsOf(isMember)));
        delete h.heldFacts[channelA];
        await flush(100);
        expect(h.shell.rooms.isMember(channelA)).toBe(isMember);
        h.bootstrap.value = without;
        h.channelFacts[channelA] = factsOf(false);
        personal(h, "membership.changed", { channel_id: channelA });
        await flush(200);

        if (isMember && !isRetried) {
            h.sendRefusals.value = [refusal];
        }
        first.resolve();
        await flush(300);
        const waiting = (): string[] => h.shell.sender.pending(channelA).map(row => `${row.body} ${row.status}`);
        const left = isMember && !isRetried ? ["second failed"] : ["first failed", "second failed"];
        const keys = h.shell.sender.pending(channelA).map(row => row.localId);
        if (isRetried) {
            h.sendRefusals.value = [refusal];
            expect(await h.shell.sender.retryAll(keys)).toBe(false);
        }
        expect(waiting()).toEqual(left);
        expect(joinChannel).not.toHaveBeenCalled();

        h.bootstrap.value = listed;
        h.channelFacts[channelA] = factsOf(true);
        await wrapper.get(target("join-channel")).trigger("click");
        await flush(200);
        expect(joinChannel).toHaveBeenCalledTimes(1);
        expect(await h.shell.sender.retryAll(keys)).toBe(true);
        expect(waiting()).toEqual([]);
    });

    test("facts older than the sidebar make no guest of a member", async () => {
        const joinChannel = jest.fn(async () => ({ code: "ok", message: null, isPending: false }) as never);
        const h = await mountChat({ joinChannel }, h => h.channelFacts[channelA] = memberFacts(channelA, { is_public: true, is_member: false }));
        expect(h.shell.channels.rowOf(channelA)?.is_member).toBe(true);
        h.sendRefusals.value = [{ status: 403, body: { code: "42501", message: "authz.join_required", hint: "Join this channel to post." } }];

        await h.shell.send("hello");

        expect(joinChannel).not.toHaveBeenCalled();
        expect(h.shell.sender.pending(channelA)).toMatchObject([{ body: "hello", status: "failed" }]);
    });

    /** Chat with Reply in direct message to Ted chosen in Team, its lookup held. */
    async function replyingToTed(setUp?: (h: ReturnType<typeof build>) => void, before?: () => Promise<void>): Promise<{ h: ReturnType<typeof build>, answer: () => Promise<void> }> {
        const held = deferred<unknown>();
        const h = await mountChat({}, h => {
            setUp?.(h);
            const people = [{ person_alias_guid: ted, nick_name: "Ted", last_name: "King" }];
            h.listAnswers.chat_find_dm = () => held.promise;
            (h.bootstrap.value as { channels: unknown[] }).channels.push({ channel_id: channelC, name: null, title: "Ted King", channel_type: "dm", is_public: false, is_member: true, can_post: true, room_kind: "person", dm_other_count: 1, dm_people: people });
            h.channelFacts[channelC] = memberFacts(channelC, { name: "Ted", channel_type: "dm", people });
        });
        await before?.();
        await choose("replyInDm");
        return {
            h,
            answer: async () => {
                held.resolve({ channel_id: channelC });
                await flush(200);
            }
        };
    }

    // Mark all as read lets the room go before its answer, and the feed at once tells the rows on
    // screen again: until the answer they are not the person's to have read.
    test.each([
        ["failed, puts the room back as it was marked", false],
        ["answered, reads what is on screen from then", true]
    ])("Mark all as read over a room held unread saves nothing until its answer: %s", async (_name, isAnswered) => {
        const observers: Array<{ callback: IntersectionObserverCallback, rows: Element[] }> = [];
        const Original = window.IntersectionObserver;
        window.IntersectionObserver = class {
            private readonly held: { callback: IntersectionObserverCallback, rows: Element[] };
            constructor(callback: IntersectionObserverCallback) {
                this.held = { callback, rows: [] };
                observers.push(this.held);
            }
            observe(row: Element): void {
                this.held.rows.push(row);
            }
            unobserve(): void { /* Every row stays on screen. */ }
            disconnect(): void {
                this.held.rows = [];
            }
            takeRecords(): IntersectionObserverEntry[] {
                return [];
            }
        } as unknown as typeof IntersectionObserver;
        const showRows = (): void => observers.forEach(o => o.callback(o.rows.map(row => ({ target: row, isIntersecting: true }) as unknown as IntersectionObserverEntry), null as unknown as IntersectionObserver));
        try {
            const h = await mountChat({}, h => {
                h.exchangeSettings.value = { limits: { ...platformLimits, mark_all_max: 2000 } };
                Object.assign((h.bootstrap.value as { channels: object[] }).channels[0], { read_cursor: 10, last_message_id: 10, is_unread: false, mention_count: 0, all_mention_count: 0, mark_no: null, is_marked_unread: false });
            });
            showRows();
            await flush();
            const mark = { channel_id: channelA, read_cursor: 9, last_message_id: 10, is_marked_unread: true, mark_no: 1, is_kept_by_schedule: false, first_unread_id: 10, unread_count: 1, mention_count: 0, all_mention_count: 0 };
            personal(h, "channel.read", mark);
            await flush();
            expect(h.shell.isReadHeld(channelA)).toBe(true);
            // its rows made anew at each read, since the page writes on what it is given
            const [team, ...others] = (h.bootstrap.value as { channels: object[] }).channels.map(row => ({ ...row }));
            h.bootstrap.value = {
                get channels() {
                    return [{ ...team, read_cursor: 9, is_unread: true, is_marked_unread: true, mark_no: 1 }, ...others];
                }
            };
            const seen = jest.spyOn(h.shell, "seen");
            const before = h.saves.length;

            const held = deferred<unknown>();
            h.listAnswers.chat_mark_all_read = () => held.promise;
            h.shell.markAll.ask();
            const marking = h.shell.markAll.confirm();
            await flush();
            expect(seen).toHaveBeenCalledWith(10);
            h.fireBlur();
            await flush();
            expect(h.saves.length).toBe(before);

            held.resolve(isAnswered
                ? { rows: [{ ...mark, read_cursor: 10, is_marked_unread: false }] }
                : fakeResponse(429, { code: "PT429", message: "rpc.rate_limited", details: "1", hint: "Too many requests." }));
            await marking;
            await flush();
            expect(h.shell.isReadHeld(channelA)).toBe(!isAnswered);
            h.fireBlur();
            await flush();
            expect(h.saves.slice(before).every(save => isAnswered && save.markNo === 1)).toBe(true);
        }
        finally {
            window.IntersectionObserver = Original;
        }
    });

    test("Reply in direct message opens it with the quote and the caret in its box, before its history is read, for a person who waited", async () => {
        const { h, answer } = await replyingToTed();

        await answer();

        expect(h.shell.state.activeChannelId).toBe(channelC);
        expect(h.history[channelC]).toHaveLength(1);
        expect(wrapper.get(target("composer-quote")).text()).toContain("Meet at 8");
        expect(document.activeElement).toBe(box());
    });

    test.each([
        ["writing in another room", channelB, type],
        ["writing in the room they asked in", channelA, type],
        ["who pasted in the room they asked in", channelA, paste]
    ])("Reply in direct message leaves a person %s there, and their words go there", async (_where, room, write) => {
        const { h, answer } = await replyingToTed();
        if (room !== channelA) {
            await go(room);
        }
        box().focus();
        write("please pray for ");

        await answer();

        expect(h.shell.state.activeChannelId).toBe(room);
        expect(document.activeElement).toBe(box());
        type("my sister");
        await enter();
        expect(sentBy(h)).toEqual([[room, "please pray for my sister", null]]);
        expect(h.shell.messageActions.state.quotes).toEqual({});
    });

    const gif = { slug: "wave", title: "Wave", url: "https://static.klipy.com/ii/md/wave.mp4", still: "https://static.klipy.com/ii/md/wave.jpg", width: 498, height: 280, token: "t" };
    const photo = (): File => new File(["x"], "scan.png", { type: "image/png" });

    /** The names of the files waiting in a room's box. */
    const waitingIn = (h: ReturnType<typeof build>, channelId: string): string[] => h.shell.trayOf(channelId).files.map(file => file.name);

    /** The browser's file chooser, opened from the box and answered as the person picks a photo. */
    function fileChooser(): { open: () => void, pick: () => Promise<void> } {
        const input = wrapper.get(`${target("frame-main")} ${target("composer-file-input")}`).element as HTMLInputElement;
        return {
            open: () => (wrapper.get(`${target("frame-main")} ${target("composer-attach")}`).element as HTMLElement).click(),
            pick: async () => {
                Object.defineProperty(input, "files", { configurable: true, value: [photo()] });
                input.dispatchEvent(new Event("change", { bubbles: true }));
                await flush();
            }
        };
    }

    test.each([
        ["quoted a message", () => choose("quote")],
        ["opened a message to edit", () => choose("edit")],
        ["chose a GIF", (h: ReturnType<typeof build>) => h.shell.trayOf(channelA).stageGif(gif)],
        ["pasted a photo", () => {
            const pasted = new Event("paste", { bubbles: true, cancelable: true });
            box().dispatchEvent(Object.assign(pasted, { clipboardData: { files: [photo()], types: ["Files"], getData: () => "" } }));
        }],
        ["opened the file chooser", () => fileChooser().open()],
        ["chose a time to send at", async () => {
            await wrapper.get(`${target("frame-main")} ${target("later-clock")}`).trigger("click");
            await flush(100);
            Array.from(document.querySelectorAll<HTMLElement>("[role='menuitem']")).find(item => /Tomorrow/.test(item.textContent ?? ""))!.click();
            await flush(300);
            expect(document.querySelector("[role='menu']")).toBeNull();
        }],
        ["opened a waiting message to edit", (h: ReturnType<typeof build>) => h.shell.scheduled.edit({ id: "s1", revision: 1, channel: null, body: "Later", pieces: null, send_at: new Date().toISOString(), not_posted_reason: null })],
        ["opened the formats", () => wrapper.get(`${target("frame-main")} ${target("composer-format")}`).trigger("click")],
        ["moved the caret with a key", () => box().dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowLeft", bubbles: true, cancelable: true }))]
    ] as [string, (h: ReturnType<typeof build>) => unknown][])("Reply in direct message leaves a person who %s, with nothing typed yet, where they are", async (_what, begin) => {
        const { h, answer } = await replyingToTed();
        if (_what.endsWith("edit")) {
            original.person_alias_guid = person;
        }
        box().focus();
        await begin(h);
        await flush();
        const active = document.activeElement;

        await answer();

        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(document.activeElement).toBe(active);
        expect(h.shell.messageActions.state.quotes[quoteKey(channelC)]).toBeUndefined();
    });

    test("Reply in direct message opens for a person whose edit, saved before they asked, is answered meanwhile", async () => {
        const saved = deferred<unknown>();
        const { h, answer } = await replyingToTed(h => h.listAnswers.chat_edit_message = () => saved.promise, async () => {
            original.person_alias_guid = person;
            await choose("edit");
            typeOver(wrapper.get(target("edit-input")).element as HTMLElement, "Meet at 9");
            await enter();
        });
        saved.resolve({ body: "Meet at 9", pieces: null, edited_at: new Date().toISOString() });
        await flush(100);
        expect(wrapper.find(target("edit-input")).exists()).toBe(false);

        await answer();

        expect(h.shell.state.activeChannelId).toBe(channelC);
    });

    test("Reply in direct message leaves a person searching where they are", async () => {
        const { h, answer } = await replyingToTed();
        const search = wrapper.get(`${target("frame-sidebar")} input`);
        (search.element as HTMLElement).focus();
        await search.setValue("Pray");

        await answer();

        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(document.activeElement).toBe(search.element);
    });

    test.each([["report"], ["forward"]] as const)("Reply in direct message leaves a person in the dialog of %s they opened meanwhile", async kind => {
        const { h, answer } = await replyingToTed();
        await choose(kind);
        const dialog = wrapper.get("[role='dialog']").element;
        expect(dialog.contains(document.activeElement)).toBe(true);

        await answer();

        expect(h.shell.state.activeChannelId).toBe(channelA);
        expect(dialog.contains(document.activeElement)).toBe(true);
        expect(h.shell.messageActions.state.quotes).toEqual({});
    });

    const prepared = { id: "a1000001-0000-4000-8000-000000000001", app_name: "Claude Code", prepared_at: new Date().toISOString(), expires_at: null, body: "From my AI" };
    const forBo = { ...prepared, name: "Bo", person_alias_guid: bo, audience: { kind: "person" } };
    const forTeam = { ...prepared, name: "Team", channel_id: channelA, audience: { kind: "public" } };

    /** What the platform holds of a message an AI prepared, waiting until it is opened. */
    function prepare(h: ReturnType<typeof build>, message: Record<string, unknown>): void {
        const opened = { is_on: true, opened: message, waiting: null };
        h.listAnswers.chat_ai_get_message = { is_on: true, opened: null, waiting: { ...message, body: null } };
        h.listAnswers.chat_ai_open_message = () => {
            h.listAnswers.chat_ai_get_message = opened;
            return opened;
        };
        h.listAnswers.chat_ai_discard_message = { is_on: true, opened: null, waiting: null };
    }

    /** Opens the prepared message from the line over the list and goes into its box. */
    async function openPrepared(): Promise<void> {
        await wrapper.get(target("your-ai-waiting")).trigger("click");
        await flush(2100);
        const editor = wrapper.get(`.chat-ai-box ${target("composer-input")}`).element as HTMLElement;
        editor.focus();
        editor.click();
        await flush();
    }

    test.each([
        ["leaves the box to a person who began to write in it, and waits on the line", 1, true],
        ["takes the box of a person who waited", 1, false],
        ["takes the box of a person who pressed the line twice", 2, false]
    ])("an AI's message read late %s", async (_what, presses, isWriting) => {
        const held = deferred<unknown>();
        const h = await mountChat({}, h => {
            prepare(h, forTeam);
            const open = h.listAnswers.chat_ai_open_message as () => unknown;
            h.listAnswers.chat_ai_open_message = () => held.promise.then(open);
        });
        const own = box();
        for (let i = 0; i < presses; i++) {
            await wrapper.get(target("your-ai-waiting")).trigger("click");
        }
        if (isWriting) {
            own.focus();
            type("please pray for ");
        }

        held.resolve(null);
        await flush(200);

        expect(wrapper.find(".chat-ai-box").exists()).toBe(!isWriting);
        if (isWriting) {
            expect(document.activeElement).toBe(own);
            type("my sister");
            await enter();
            expect(sentBy(h)).toEqual([[channelA, "please pray for my sister", null]]);
            await wrapper.get(target("your-ai-waiting")).trigger("click");
            await flush(200);
            expect(wrapper.get(`.chat-ai-box ${target("composer-input")}`).text()).toBe("From my AI");
        }
    });

    test("an AI's message goes by a call of its own, with its id and the page it is sent from, and asks nothing after", async () => {
        const h = await mountChat({}, h => prepare(h, forTeam));
        await openPrepared();
        const asked = h.listCalls.length;
        await enter();
        expect(h.sent.map(s => s.args)).toEqual([
            { p_id: prepared.id, p_channel_id: channelA, p_body: "From my AI", p_parent_id: null, p_client: h.shell.presence.status.clientId() }
        ]);
        expect(h.listCalls.slice(asked).filter(c => c.name.startsWith("chat_ai_"))).toEqual([]);
        expect(wrapper.find(".chat-ai-box").exists()).toBe(false);
    });

    test.each([
        ["as the AI wrote them, go", null],
        ["the person changed stay to be copied", "Meet at the north gate"]
    ])("an AI's message discarded in another window is not sent from here, and the words %s", async (_what, changed) => {
        const h = await mountChat({}, h => prepare(h, forTeam));
        await openPrepared();
        const words = (): string => wrapper.get(`.chat-ai-box ${target("composer-input")}`).text();
        if (changed) {
            typeOver(wrapper.get(`.chat-ai-box ${target("composer-input")}`).element as HTMLElement, changed);
        }
        h.sendRefusals.value = [{ status: 404, body: { code: "PT404", message: "rpc.ai_message_gone", hint: "This message is no longer available." } }];

        await enter();
        await flush(200);

        expect(wrapper.get(target("your-ai-strip")).text()).toBe("This message is no longer availableAsk your AI to prepare it again.Close");
        expect(words()).toBe(changed ?? "");
        const editor = wrapper.get(`.chat-ai-box ${target("composer-input")}`).element;
        expect(editor.getAttribute("contenteditable")).toBe("false");
        // a reload would lose words only this page holds, so it asks first, and never comes by itself
        expect([h.shell.reloadLoses() !== null, h.shell.hasUnsent]).toEqual([!!changed, !!changed]);
        await enter();
        expect(h.sent).toHaveLength(1);

        await wrapper.get(target("your-ai-discard")).trigger("click");
        await flush();
        expect(wrapper.find(".chat-ai-box").exists()).toBe(false);
        expect(box().textContent).not.toContain("gate");
    });

    test("a room that becomes leaders only under an AI's message says so in its strip, with the words and the draft kept", async () => {
        const h = await mountChat({}, h => prepare(h, forTeam));
        box().focus();
        type("my own words");
        await openPrepared();
        h.shell.channels.applyPosting(channelA, { can_post: false, can_post_code: "authz.leaders_only", can_post_reason: "Only leaders and chat admins can post here." });
        await flush(200);

        expect(wrapper.get(target("your-ai-strip")).text()).toBe("This message can't be sentOnly leaders and chat admins can post here. Your draft is kept.Close");
        expect(wrapper.get(`.chat-ai-box ${target("composer-input")}`).text()).toBe("From my AI");

        await wrapper.get(target("your-ai-discard")).trigger("click");
        await flush();
        expect(wrapper.get(target("composer-draft")).text()).toContain("my own words");
    });

    test.each([[1200], [390]])("words changed in an AI's message whose private room is lost wait as its unsent draft, and hold nothing up (%spx)", async px => {
        width = px;
        const h = await mountChat({}, h => prepare(h, forTeam));
        const back = async (): Promise<void> => {
            if (px === 390) {
                await wrapper.get(target("header-back")).trigger("click");
                await flush(500);
            }
        };
        await back();
        await openPrepared();
        typeOver(wrapper.get(`.chat-ai-box ${target("composer-input")}`).element as HTMLElement, "Meet at the north gate");
        await back();
        await go(channelB);
        await back();

        const denied = (): Response => fakeResponse(403, { code: "42501", message: "authz.not_readable" });
        const sidebar = h.bootstrap.value as { channels: Array<{ channel_id: string }> };
        sidebar.channels = sidebar.channels.filter(row => row.channel_id !== channelA);
        h.heldFacts[channelA] = deferred();
        h.heldFacts[channelA].resolve(denied());
        h.listAnswers.chat_ai_get_message = { is_on: true, opened: null, waiting: null };
        topicOf(h, personalTopic(tenant, person)).listeners.broadcast({ event: "channel.updated", payload: { channel_id: channelA } });
        // the longest a page waits to read a channel that changed
        await flush(5000);
        await wrapper.get(target("your-ai-waiting")).trigger("click");
        await flush(100);
        h.history[channelA]?.splice(0).forEach(read => read.resolve(denied()));
        await flush(500);

        expect(wrapper.find(target("your-ai-strip")).exists()).toBe(false);
        expect(wrapper.find(target("your-ai-waiting")).exists()).toBe(false);
        expect(h.shell.drafts.of(channelA).text).toBe("Meet at the north gate");
        expect(h.sent).toEqual([]);
        await go(channelB);
        expect(box().getAttribute("contenteditable")).toBe("true");
        expect(box().textContent).not.toContain("gate");
    });

    // A page can go before the answer comes, so the words are kept as the room is refused, never once it has.
    test.each(["Send", "Discard"])("changed words of a lost private room are still there after a reload with a %s out", async pressed => {
        const signInMark = (): { owner: string, kept: boolean } => ({ owner: person, kept: true });
        const h = await mountChat({ signInMark }, h => prepare(h, forTeam));
        box().focus();
        type("my own words");
        await flush(600);
        await openPrepared();
        typeOver(wrapper.get(`.chat-ai-box ${target("composer-input")}`).element as HTMLElement, "Meet at the north gate");
        const denied = (): Response => fakeResponse(403, { code: "42501", message: "authz.not_readable" });
        const sidebar = h.bootstrap.value as { channels: Array<{ channel_id: string }> };
        sidebar.channels = sidebar.channels.filter(row => row.channel_id !== channelA);
        h.heldFacts[channelA] = deferred();
        h.heldFacts[channelA].resolve(denied());
        h.listAnswers.chat_ai_get_message = { is_on: true, opened: null, waiting: null };
        topicOf(h, personalTopic(tenant, person)).listeners.broadcast({ event: "session.recheck", payload: { many: true } });
        await flush(12_000);
        expect(h.shell.state.activeChannelId).toBeNull();

        await wrapper.get(target("your-ai-waiting")).trigger("click");
        await flush(100);
        const input = wrapper.get(`.chat-ai-box ${target("composer-input")}`).element as HTMLElement;
        input.focus();
        input.click();
        await flush(600);
        h.heldSends.value = [];
        h.listAnswers.chat_ai_discard_message = () => new Promise(() => undefined);
        await wrapper.get(`.chat-ai-box ${target(pressed === "Send" ? "composer-send" : "your-ai-discard")}`).trigger("click");
        await flush(300);
        h.history[channelA].splice(0).forEach(read => read.resolve(denied()));
        await flush(500);
        expect(h.shell.ai.message.state[pressed === "Send" ? "isSending" : "isDiscarding"]).toBe(true);

        h.firePageHide();
        const stored = { ...h.stored };
        wrapper.unmount();
        await flush();
        await mountChat({ stored, signInMark });
        await flush(500);
        expect(box().textContent).toContain("my own words");
        expect(box().textContent).toContain("Meet at the north gate");
    });

    test("a public channel the person is no longer in keeps their changed words over its join bar until closed", async () => {
        const h = await mountChat({}, h => prepare(h, forTeam));
        await openPrepared();
        typeOver(wrapper.get(`.chat-ai-box ${target("composer-input")}`).element as HTMLElement, "Meet at the north gate");
        const left = { is_member: false, can_post: false, can_post_code: "authz.join_required", can_post_reason: null };
        Object.assign(h.shell.channels.rowOf(channelA)!, left);
        await flush(200);

        expect(wrapper.get(`.chat-ai-box ${target("composer-input")}`).text()).toBe("Meet at the north gate");
        await wrapper.get(target("your-ai-discard")).trigger("click");
        await flush();
        expect(wrapper.find(".chat-ai-box").exists()).toBe(false);
        expect(wrapper.find(target("join-bar")).exists()).toBe(true);
    });

    test.each([[false], [true]])("a refused edit says why, under its editor for a person who waited and in a notice for one who went on (%s)", async hasGone => {
        const hint = "This message has a word that isn't allowed in chat.";
        const held = deferred<unknown>();
        await mountChat({}, h => h.listAnswers.chat_edit_message = () => held.promise, person);
        await choose("edit");
        const editor = wrapper.get(target("edit-input")).element as HTMLElement;
        editor.focus();
        typeOver(editor, "Meet at 9");
        await enter();
        if (hasGone) {
            await go(channelB);
        }

        held.resolve(fakeResponse(400, { code: "PT400", message: "rpc.word_not_allowed", details: "the text has a listed word", hint }));
        await flush(200);

        expect(wrapper.find(target("edit-error")).exists()).toBe(!hasGone);
        expect(wrapper.get(target(hasGone ? "error-toast" : "edit-error")).text()).toContain(hasGone ? `Your edit wasn't saved. ${hint}` : hint);
        if (hasGone) {
            await go(channelA);
            await choose("edit");
            expect(wrapper.get(target("edit-input")).text()).toBe("Meet at 9");
        }
    });

    test.each([[false], [true]])("an AI's message to somebody new is sent to them, and opens their conversation only for a person who waited (went on: %s)", async hasGone => {
        const door = deferred<DoorResult>();
        const h = await mountChat({ startDirectMessage: () => door.promise }, h => {
            prepare(h, forBo);
            h.channelFacts[channelC] = memberFacts(channelC, { channel_type: "dm", name: "Bo", people: [{ person_alias_guid: bo, nick_name: "Bo" }] });
        });
        await openPrepared();
        await wrapper.get(`.chat-ai-box ${target("composer-send")}`).trigger("click");
        await flush();
        if (hasGone) {
            await go(channelB);
            box().focus();
            type("please pray for ");
        }

        door.resolve({ code: "ok", channelGuid: channelC, isPending: false, message: null, personAliasGuid: null });
        await flush();
        if (h.history[channelC]?.length) {
            answerHistory(h, channelC, 30);
        }
        await flush(200);

        expect(sentBy(h)).toEqual([[channelC, "From my AI", null]]);
        expect(h.shell.state.activeChannelId).toBe(hasGone ? channelB : channelC);
        if (hasGone) {
            type("my sister");
            await enter();
            expect(sentBy(h)[1]).toEqual([channelB, "please pray for my sister", null]);
        }
    });

    test.each([["changed words", "My own words", true], ["the AI's own words", "From my AI", false]])("Reload asks before it loses %s written in another room", async (_what, words, isAsked) => {
        const h = await mountChat({}, h => prepare(h, forTeam));
        await openPrepared();
        typeOver(box(), words);
        await go(channelB);
        const failure = new Error("Header failed as it was drawn");
        jest.spyOn(console, "error").mockImplementation(() => undefined);
        const header = wrapper.getComponent(ChatHeader).vm;
        jest.spyOn(header.$ as unknown as { render: () => unknown }, "render").mockImplementationOnce(() => { throw failure; });
        header.$forceUpdate();
        await flush();
        const reload = jest.fn();
        jest.spyOn(window, "location", "get").mockReturnValue({ ...window.location, reload });

        await wrapper.get(".chat-failure-notice button").trigger("click");
        await flush(200);

        expect(h.shell.ai.message.state.text).toBe(words);
        expect(document.body.textContent!.includes("Reload chat?")).toBe(isAsked);
        expect(reload).toHaveBeenCalledTimes(isAsked ? 0 : 1);
    });

    /** Opens the thread on "Meet at 8" beside the conversation. */
    async function openThread(h: ReturnType<typeof build>): Promise<HTMLElement> {
        h.listAnswers.chat_get_thread_history = { root: original, messages: [{ ...page(11).messages[0], parent_id: 10 }], has_more: false, following: false, read_cursor: null };
        await wrapper.get(`${target("frame-main")} ${target("thread-summary")}`).trigger("click");
        await flush(300);
        return wrapper.get(`${target("frame-panel")} ${target("composer-input")}`).element as HTMLElement;
    }

    test.each([
        ["edit", false], ["AI discard", false], ["AI send", false],
        ["edit", true], ["AI discard", true], ["AI send", true]
    ])("once an %s is answered, the caret goes back to the room's box only when nothing else has it (writing in a thread: %s)", async (action, isInThread) => {
        const held = deferred<unknown>();
        const h = await mountChat({}, h => {
            prepare(h, forTeam);
            h.listAnswers.chat_edit_message = () => held.promise;
            h.listAnswers.chat_ai_discard_message = () => held.promise;
        }, person, 1);
        const thread = await openThread(h);
        const main = target("frame-main");
        if (action === "edit") {
            await choose("edit");
            const editor = wrapper.get(`${main} ${target("edit-input")}`).element as HTMLElement;
            editor.focus();
            typeOver(editor, "Meet at 9");
            await enter();
        }
        else {
            await openPrepared();
            h.heldSends.value = [];
            const button = wrapper.get(`${main} ${target(action === "AI send" ? "composer-send" : "your-ai-discard")}`);
            (button.element as HTMLElement).focus();
            await button.trigger("click");
            await flush();
        }
        if (isInThread) {
            thread.focus();
            type("I will ask ");
        }

        held.resolve(action === "edit" ? { edited_at: new Date().toISOString() } : { is_on: true, opened: null, waiting: null });
        h.heldSends.value?.[0]?.resolve();
        h.heldSends.value = null;
        await flush(200);

        expect(wrapper.find(`${main} ${target("edit-input")}`).exists()).toBe(false);
        expect(wrapper.find(".chat-ai-box").exists()).toBe(false);
        expect(document.activeElement).toBe(isInThread ? thread : wrapper.get(`${main} ${target("composer-input")}`).element);
        if (isInThread) {
            type("my doctor");
            await enter();
            expect(h.sent.at(-1)).toMatchObject({ body: "I will ask my doctor", args: { p_parent_id: 10 } });
        }
    });

    /** Chat with Leave pressed in Team and the details closed, its answer held. */
    async function leavingTeam(setUp?: (h: ReturnType<typeof build>) => void): Promise<{ h: ReturnType<typeof build>, answer: () => Promise<void> }> {
        const door = deferred<DoorResult>();
        const h = await mountChat({ canStartDm: true, leaveChannel: () => door.promise }, setUp, ted, 1);
        void h.shell.rooms.leave(channelA);
        await flush();
        return {
            h,
            answer: async () => {
                door.resolve({ code: "ok", channelGuid: null, isPending: false, message: null, personAliasGuid: null });
                await flush();
                answerHistory(h, channelB, 20);
                await flush(300);
                expect(h.shell.state.activeChannelId).toBe(channelB);
            }
        };
    }

    test.each([["conversation"], ["thread"]])("the room a leave opens never takes the caret of a person writing in the %s of the one left", async place => {
        const { h, answer } = await leavingTeam();
        const words = place === "thread" ? await openThread(h) : box();
        words.focus();
        type("please keep this between us, ");

        await answer();

        expect(document.activeElement).toBe(wrapper.get(`${target("frame-main")} [data-focus-stop='header']`).element);
        await enter();
        expect(h.sent).toEqual([]);
        const drafts = [channelA, channelB].map(id => h.shell.drafts.of(quoteKey(id)).text);
        expect(drafts).toEqual([place === "thread" ? "" : "please keep this between us, ", ""]);
    });

    test("a photo picked after the room changed under the file chooser waits in the room it was opened in", async () => {
        const h = await mountChat({}, undefined, ted, 1);
        const chooser = fileChooser();
        chooser.open();

        await go(channelB);
        expect(h.shell.state.activeChannelId).toBe(channelB);
        await chooser.pick();

        expect([waitingIn(h, channelA), waitingIn(h, channelB)]).toEqual([["scan.png"], []]);
        expect(document.body.textContent).not.toContain("wasn't attached");
    });

    test.each([["left", false], ["was taken out of", true]])("a photo picked for a room the person %s meanwhile is said not to be attached", async (_what, isLost) => {
        const { h, answer } = await leavingTeam();
        const chooser = fileChooser();
        chooser.open();
        if (isLost) {
            h.shell.state.lostRooms.push(channelA);
            await go(channelB);
        }
        else {
            await answer();
        }

        await chooser.pick();

        expect([waitingIn(h, channelA), waitingIn(h, channelB)]).toEqual([[], []]);
        expect(document.querySelector(target("error-toast"))?.textContent).toContain("You left that conversation. Your file wasn't attached.");
    });

    test("a press in an edit open since before they asked keeps a person there too", async () => {
        const { h, answer } = await replyingToTed(undefined, async () => {
            original.person_alias_guid = person;
            await choose("edit");
        });
        (wrapper.get(target("edit-input")).element as HTMLElement).click();

        await answer();

        expect(h.shell.state.activeChannelId).toBe(channelA);
    });

    test("a photo picked for a public channel left before the sidebar was read again is said not to be attached", async () => {
        const { h, answer } = await leavingTeam();
        const chooser = fileChooser();
        chooser.open();
        await answer();
        h.bootstrap.value = { channels: (h.bootstrap.value as { channels: { channel_id: string }[] }).channels.filter(row => row.channel_id !== channelA) };
        personal(h, "membership.changed", {});
        await flush(100);
        expect(h.shell.rooms.leaveOf(channelA).kind).toBe("idle");

        await chooser.pick();

        expect(waitingIn(h, channelA)).toEqual([]);
        expect(document.querySelector(target("error-toast"))?.textContent).toContain("You left that conversation. Your file wasn't attached.");
    });

    test("a photo picked for a room closed to the person's posts meanwhile says why it is not attached", async () => {
        const h = await mountChat({}, undefined, ted, 1);
        const chooser = fileChooser();
        chooser.open();
        await go(channelB);
        h.shell.channels.applyPosting(channelA, { can_post: false, can_post_code: "authz.leaders_only", can_post_reason: "Only leaders and chat admins can post here." });

        await chooser.pick();

        expect(waitingIn(h, channelA)).toEqual([]);
        expect(document.querySelector(target("error-toast"))?.textContent).toContain("Only leaders and chat admins can post here. Your file wasn't attached.");
    });

    test("a photo picked after its box has gone with its room is said not to be attached", async () => {
        const h = await mountChat({ canStartDm: true }, undefined, ted, 1);
        const chooser = fileChooser();
        chooser.open();
        h.shell.state.lostRooms.push(channelA);
        h.shell.state.activeChannelId = null;
        await flush(300);
        expect(wrapper.find(`${target("frame-main")} ${target("composer-file-input")}`).exists()).toBe(false);

        await chooser.pick();

        expect(document.querySelector(target("error-toast"))?.textContent).toContain("You left that conversation. Your file wasn't attached.");
    });

    test.each([["Escape"], ["an emoji chosen"]])("the room a leave opens never takes the caret of a person in the emoji picker, closed by %s", async way => {
        const { h, answer } = await leavingTeam();
        box().focus();
        type("please keep this between us, ");
        const button = wrapper.get(`${target("frame-main")} ${target("composer-emoji")}`);
        (button.element as HTMLElement).focus();
        await button.trigger("click");
        await flush(300);
        const picker = document.querySelector<HTMLElement>(".chat-picker")!;
        expect(picker).not.toBeNull();

        await answer();
        if (way === "Escape") {
            document.activeElement!.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));
        }
        else {
            picker.querySelector<HTMLElement>("[role='gridcell']")?.click();
        }
        await flush(300);

        expect(document.querySelector(".chat-picker")).toBeNull();
        expect(document.activeElement).toBe(wrapper.get(`${target("frame-main")} [data-focus-stop='header']`).element);
        expect([channelA, channelB].map(id => h.shell.drafts.of(quoteKey(id)).text)).toEqual(["please keep this between us, ", ""]);
    });

    test.each([["GIF picker", "composer-add", "gif-picker"], ["time to send it", "later-clock", "later-picker"]])("the %s goes with the room it was opened in", async (_what, opener, surface) => {
        const { answer } = await leavingTeam(h => h.exchangeSettings.value = { limits: platformLimits, flags: { gifs: true } });
        const open = async (name: string, item: RegExp): Promise<void> => {
            await wrapper.get(`${target("frame-main")} ${target(name)}`).trigger("click");
            await flush(100);
            Array.from(document.querySelectorAll<HTMLElement>("[role='menuitem']")).find(entry => item.test(entry.textContent ?? ""))!.click();
            await flush(100);
        };
        await open(opener, /GIF|Pick a date/);
        expect(document.querySelector(target(surface))).not.toBeNull();

        await answer();

        expect(document.querySelector(target(surface))).toBeNull();
        expect(document.activeElement).not.toBe(box());
    });

    test("the room a leave opens leaves a person where they are in New message", async () => {
        const { answer } = await leavingTeam();
        await wrapper.get("[data-focus-stop='new-message']").trigger("click");
        await flush(300);
        const field = wrapper.get("[data-testid='frame-main'] [data-autofocus]").element as HTMLElement;
        field.focus();

        await answer();

        expect(document.activeElement).toBe(field);
    });

    test("a room the person chose while writing in another takes the caret in its box", async () => {
        const h = await mountChat();
        box().focus();
        type("please pray for ");

        void h.shell.selectChannel(channelB);
        await flush();
        answerHistory(h, channelB, 20);
        await flush(300);

        expect(document.activeElement).toBe(box());
        type("my sister");
        await flush();
        await enter();
        expect(sentBy(h)).toEqual([[channelB, "my sister", null]]);
    });

    // The browser takes a moment to load the page again, and the computer may be another's by then.
    describe("the page comes back and", () => {
        const kept = { owner: person, kept: true };
        const other = { owner: "b0000002-0000-4000-8000-000000000000", kept: true };

        async function mountSignedIn(): Promise<{ h: ReturnType<typeof build>, signIn: (to: typeof kept | null) => void }> {
            let mark: typeof kept | null = kept;
            const h = await mountChat({ signInMark: () => mark as never });
            return { h, signIn: to => mark = to };
        }

        test.each([["somebody else has signed in", other, "tab"], ["nobody is signed in", null, "tab"], ["nobody is signed in", null, "restored"], ["Rock answers for somebody else", kept, "action"], ["the platform's token is somebody else's", kept, "token"]] as const)("%s (%s, %s): chat is off the screen and stopped before the page has loaded again", async (_who, to, way) => {
            const { h, signIn } = await mountSignedIn();
            const tray = h.shell.trayOf(channelA);
            tray.add([new File(["x"], "private.pdf", { type: "application/pdf" })]);
            box().focus();
            type("half a thought");
            await flush();
            await choose("forward");
            await flush(100);
            expect(document.body.textContent).toContain("private.pdf");
            expect(document.body.textContent).toContain("Meet at 8");
            const upload = h.uploads[0];
            const before = [h.begins.length, h.sent.length, h.counts.mints];

            signIn(to);
            if (way === "tab") {
                h.pageDocument.visibilityState = "visible";
                h.fireShown();
            }
            else if (way === "restored") {
                h.firePageShow(true);
            }
            else if (way === "action") {
                h.shell.personChanged();
            }
            else {
                h.tokenPerson.value = other.owner;
                h.firePageShow(true);
                await flush();
            }
            expect(h.reloads.count).toBe(1);
            await nextTick();

            for (const words of ["private.pdf", "Meet at 8", "half a thought", "Team", "Ted"]) {
                expect(document.body.textContent).not.toContain(words);
            }
            expect(document.querySelector("[data-testid='chat-frame'], [contenteditable='true'], [role='dialog']")).toBeNull();
            expect(upload.isAborted).toBe(true);

            tray.add([new File(["x"], "late.pdf", { type: "application/pdf" })]);
            await h.shell.send("late");
            h.fireShown();
            await flush(100);
            expect([h.begins.length, h.sent.length, h.reloads.count]).toEqual([before[0], before[1], 1]);
        });

        test("the same person is still signed in: chat stays as it was", async () => {
            const { h } = await mountSignedIn();
            box().focus();
            type("half a thought");
            await flush();
            const frame = document.querySelector("[data-testid='chat-frame']");

            h.fireShown();
            h.firePageShow(true);
            await flush(100);

            expect(document.querySelector("[data-testid='chat-frame']")).toBe(frame);
            expect([h.reloads.count, h.shell.state.phase, box().textContent]).toEqual([0, "ready", "half a thought"]);
        });

        test("nothing said to a screen reader stays in the page, nor is anything said after", async () => {
            const { h, signIn } = await mountSignedIn();
            const say = mockAnnounce!;
            say("Added Jane Doe to the conversation");
            say("Couldn't add Tom Roe", "assertive");
            await flush(100);
            const spoken = (): string => Array.from(document.querySelectorAll("[aria-live]")).map(one => one.textContent).join("");
            expect(spoken()).toContain("Jane Doe");

            // the same words again wait a moment before they are written
            say("Added Jane Doe to the conversation");
            signIn(other);
            h.fireShown();
            say("Added Ann Poe to the conversation");
            await flush(100);

            expect(spoken()).toBe("");
            expect(document.body.textContent).not.toMatch(/Jane|Tom|Ann/);
        });

        test("learned twice, it asks for one reload", async () => {
            const { h } = await mountSignedIn();
            h.shell.personChanged();
            h.shell.personChanged();
            expect(h.reloads.count).toBe(1);
        });

        test("messages they had sent and that waited their turn still go, and nothing after them", async () => {
            const { h, signIn } = await mountSignedIn();
            h.heldSends.value = [];
            const sends = ["one", "two"].map(body => h.shell.send(body));
            await flush();
            const [held] = h.heldSends.value;
            h.heldSends.value = null;

            signIn(other);
            h.fireShown();
            sends.push(h.shell.send("three"));
            held.resolve();
            await Promise.all(sends);

            expect(h.sent.map(one => one.args.p_body)).toEqual(["one", "two"]);
        });

        test("the words they had not sent wait for them where they were kept", async () => {
            const { h, signIn } = await mountSignedIn();
            box().focus();
            type("half a thought");
            await flush();
            signIn({ owner: person, kept: false });
            h.fireShown();
            await flush(100);
            expect(h.shell.state.phase).toBe("left");
            expect(JSON.stringify(h.stored)).toContain("half a thought");
        });
    });

    // What the page knows is asked before anything of the press has happened. Agreeing and Not now both
    // send nothing and leave everything where it was, and the person presses again.
    describe("asked for the chat terms", () => {
        const button = (name: string): HTMLElement | null => document.querySelector<HTMLElement>(target(name));
        const isAsked = (): boolean => button("terms-agree") !== null;

        async function press(name: string): Promise<void> {
            button(name)!.focus();
            button(name)!.click();
            await flush(400);
        }

        async function write(text: string): Promise<void> {
            box().focus();
            type(text);
            await flush();
        }

        async function mountAsking(options: Parameters<typeof build>[0] = {}, setUp?: (h: ReturnType<typeof build>) => void): Promise<ReturnType<typeof build>> {
            return mountChat(options, h => {
                Object.assign(h.bootstrap.value as object, { me: { terms_needed: true } });
                asksForTerms(h);
                setUp?.(h);
            });
        }

        test("Send leaves the words in the box, lost line and all, and once they agree the next press sends them once", async () => {
            const h = await mountAsking();
            const accepted = h.listAnswers["chat_accept_terms"];
            await write("I can be there at 8.");
            await enter();
            expect(isAsked()).toBe(true);
            await press("terms-not-now");
            expect([isAsked(), box().textContent, h.sent.length, h.shell.sender.hasPending]).toEqual([false, "I can be there at 8.", 0, false]);

            box().focus();
            await enter();
            h.listAnswers["chat_accept_terms"] = () => Promise.reject(new TypeError("Failed to fetch"));
            await press("terms-agree");
            expect([button("terms-agree-failed") !== null, box().textContent, h.sent.length]).toEqual([true, "I can be there at 8.", 0]);

            h.listAnswers["chat_accept_terms"] = accepted;
            await press("terms-agree");
            expect([isAsked(), box().textContent, h.sent.length, h.shell.sender.hasPending]).toEqual([false, "I can be there at 8.", 0, false]);
            expect(document.activeElement).toBe(box());

            await enter();
            expect([isAsked(), sentBy(h), h.shell.drafts.of(channelA).text]).toEqual([false, [[channelA, "I can be there at 8.", null]], ""]);
        });

        test("agreeing keeps the quote and the files with the words, and the next press sends them together once", async () => {
            const h = await mountChat({}, asksForTerms);
            const tray = h.shell.trayOf(channelA);
            tray.add([new File(["x"], "a.pdf", { type: "application/pdf" })]);
            await flush();
            h.uploads[0].respond(200);
            await choose("quote");
            await write("As agreed");
            h.shell.terms.setNeeded(true);

            await enter();
            await press("terms-agree");
            expect([box().textContent, tray.files.map(file => file.name), h.shell.messageActions.state.quotes[quoteKey(channelA)]?.id, h.sent.length]).toEqual(["As agreed", ["a.pdf"], original.id, 0]);
            expect(document.activeElement).toBe(box());

            await enter();
            expect(h.sent.map(one => one.args)).toEqual([expect.objectContaining({ p_body: "As agreed", p_quoted_message_id: original.id, p_attachments: [h.uploads[0].url.split("/").pop()] })]);
            expect(tray.files).toEqual([]);
        });

        test("agreeing keeps the time chosen, and the next press schedules once", async () => {
            const h = await mountAsking({}, h => h.listAnswers["chat_schedule_message"] = { id: "none" });
            const asked = (): unknown[] => h.listCalls.filter(one => one.name === "chat_schedule_message").map(one => one.body.p_body);
            const at = `${new Date(Date.now() + 3 * 86_400_000).toISOString().slice(0, 10)}T12:00`;
            h.shell.scheduled.choose(channelA, at);
            await write("Later");
            await enter();
            await press("terms-agree");
            expect([asked(), h.sent.length, box().textContent, h.shell.scheduled.choice(channelA).at]).toEqual([[], 0, "Later", at]);
            expect(document.activeElement).toBe(box());

            await enter();
            expect([asked(), h.sent.length]).toEqual([["Later"], 0]);
        });

        test("where there is no text to agree to, the dialog closes the same way and the next press sends", async () => {
            const h = await mountAsking({}, h => h.listAnswers["chat_get_terms"] = null);
            await write("Hello");
            await enter();
            await flush(400);
            expect([isAsked(), box().textContent, h.sent.length]).toEqual([false, "Hello", 0]);
            expect(document.activeElement).toBe(box());

            await enter();
            expect(sentBy(h)).toEqual([[channelA, "Hello", null]]);
        });

        test("Attach asks before the browser's file chooser opens, so nobody chooses a file in vain", async () => {
            await mountAsking();
            const chooser = jest.spyOn(HTMLInputElement.prototype, "click").mockImplementation(() => undefined);
            const attach = wrapper.findAll("button").find(one => one.attributes("aria-label") === "Attach files")!.element;
            attach.focus();
            attach.click();
            await flush(400);
            expect([isAsked(), chooser.mock.calls.length]).toEqual([true, 0]);

            await press("terms-agree");
            expect([document.activeElement === attach, chooser.mock.calls.length]).toEqual([true, 0]);

            attach.click();
            expect(chooser).toHaveBeenCalledTimes(1);
            chooser.mockRestore();
        });

        test("agreeing sends nothing of words another tab sent while the dialog was up, before this one has heard of it", async () => {
            const h = await mountAsking({ signInMark: () => ({ owner: person, kept: true }) as never });
            await write("Only once.");
            h.shell.drafts.flush();
            await enter();
            const key = Object.keys(h.stored).find(one => h.stored[one].includes("Only once."))!;
            delete h.stored[key];

            await press("terms-agree");

            expect([isAsked(), h.sent]).toEqual([false, []]);
        });

        test.each([
            ["the page loads again for another person", async (h: ReturnType<typeof build>): Promise<void> => h.shell.personChanged()],
            ["they are in another room", async (h: ReturnType<typeof build>): Promise<void> => {
                void h.shell.selectChannel(channelB);
                await flush();
                answerHistory(h, channelB, 20);
            }],
            ["they put it off as it was on its way", async (): Promise<void> => button("terms-not-now")!.click()]
        ])("an agreement answered once %s sends nothing", async (_when, leave) => {
            const h = await mountAsking();
            const held = deferred<unknown>();
            h.listAnswers["chat_accept_terms"] = () => held.promise;
            await write("Mine");
            await enter();
            await press("terms-agree");
            await leave(h);
            await flush();
            held.resolve({ terms_needed: false });
            await flush(400);
            expect([h.sent, h.shell.drafts.of(channelA).text]).toEqual([[], "Mine"]);
        });

        test("Read the terms on a message not sent opens them and sends nothing, however the server would answer now", async () => {
            const h = await mountChat({}, asksForTerms);
            h.sendRefusals.value = [termsRefusal];
            await write("Hello");
            await enter();
            await press("terms-not-now");

            await press("message-terms");
            expect([isAsked(), h.sent.length]).toEqual([true, 1]);

            await press("terms-agree");
            expect([button("message-terms"), button("message-refusal"), h.sent.length]).toEqual([null, null, 1]);
            wrapper.findAll("button").find(one => one.text() === "Try again")!.element.click();
            await flush(400);
            expect(new Set(h.sent.map(one => one.args.p_client_key)).size).toBe(1);
            expect([h.sent.length, h.shell.sender.hasPending]).toEqual([2, false]);
        });

        test.each([
            ["has a conversation", channelB, 0],
            ["is new", null, 1]
        ])("New message to somebody who %s keeps its words and starts nothing until they agree", async (_who, found, started) => {
            const startDirectMessage = jest.fn(async (): Promise<DoorResult> => ({ code: "ok", channelGuid: channelB, isPending: false, message: null, personAliasGuid: null }));
            const h = await mountAsking({ canStartDm: true, startDirectMessage }, h => h.foundDm.value = found);
            wrapper.findAll("button").find(one => one.attributes("aria-label") === "New message")!.element.click();
            await flush(400);
            h.shell.directMessages.choose({ person_alias_guid: "a0000009-0000-4000-8000-000000000000", nick_name: "Lee", last_name: "Vale", avatar_url: null });
            await flush(400);
            const words = (): HTMLElement => wrapper.get(`${target("new-message-view")} ${target("composer-input")}`).element as HTMLElement;
            h.history[channelB]?.splice(0).forEach(read => read.resolve(fakeResponse(200, page(20))));
            await flush();
            words().focus();
            type("Can you call me?");
            await flush();
            await enter();
            await press("terms-not-now");
            expect([words().textContent, h.sent.length, startDirectMessage.mock.calls.length]).toEqual(["Can you call me?", 0, 0]);

            words().focus();
            await enter();
            await press("terms-agree");
            expect([words().textContent, h.shell.directMessages.chosen.length, h.sent.length, startDirectMessage.mock.calls.length]).toEqual(["Can you call me?", 1, 0, 0]);
            expect(document.activeElement).toBe(words());

            await enter();
            h.history[channelB]?.splice(0).forEach(read => read.resolve(fakeResponse(200, page(20))));
            await flush(400);
            expect([sentBy(h), startDirectMessage.mock.calls.length]).toEqual([[[channelB, "Can you call me?", null]], started]);
        });

        test("a New message another tab sent while the dialog was up is not sent again", async () => {
            const startDirectMessage = jest.fn(async (): Promise<DoorResult> => ({ code: "ok", channelGuid: channelB, isPending: false, message: null, personAliasGuid: null }));
            const h = await mountAsking({ canStartDm: true, startDirectMessage, signInMark: () => ({ owner: person, kept: true }) as never });
            wrapper.findAll("button").find(one => one.attributes("aria-label") === "New message")!.element.click();
            await flush(400);
            h.shell.directMessages.choose({ person_alias_guid: "a0000009-0000-4000-8000-000000000000", nick_name: "Lee", last_name: "Vale", avatar_url: null });
            await flush(400);
            (wrapper.get(`${target("new-message-view")} ${target("composer-input")}`).element as HTMLElement).focus();
            type("Only once.");
            await flush();
            h.shell.drafts.flush();
            await enter();
            expect(isAsked()).toBe(true);
            delete h.stored[Object.keys(h.stored).find(one => h.stored[one].includes("Only once."))!];

            await press("terms-agree");
            expect([isAsked(), startDirectMessage.mock.calls.length, h.sent.length]).toEqual([false, 0, 0]);
        });

        test("Forward starts no conversation until they agree", async () => {
            const startDirectMessage = jest.fn(async (): Promise<DoorResult> => ({ code: "ok", channelGuid: channelB, isPending: false, message: null, personAliasGuid: null }));
            const h = await mountAsking({ canStartDm: true, startDirectMessage });
            await choose("forward");
            h.shell.forwards.choose({ person_alias_guid: "a0000009-0000-4000-8000-000000000000", nick_name: "Lee", last_name: "Vale", avatar_url: null } as PersonRow);
            await flush();
            await press("fw-confirm");
            await press("terms-not-now");
            expect([startDirectMessage.mock.calls.length, h.sent.length, h.shell.forwards.state.chosen.length]).toEqual([0, 0, 1]);

            await press("fw-confirm");
            await press("terms-agree");
            expect([startDirectMessage.mock.calls.length, h.sent.length, h.shell.forwards.state.chosen.length]).toEqual([0, 0, 1]);
            expect(document.activeElement).toBe(button("fw-confirm"));

            await press("fw-confirm");
            expect([startDirectMessage.mock.calls.length, h.sent.length, h.shell.forwards.state.message]).toEqual([1, 1, null]);
        });

        test("Save asks nothing of the server until they agree, then saves the edit once", async () => {
            const h = await mountAsking({}, h => h.listAnswers["chat_edit_message"] = { edited_at: "2026-12-29T10:00:00Z", pieces: null });
            const saves = (): unknown[] => h.listCalls.filter(one => one.name === "chat_edit_message").map(one => one.body.p_body);
            h.shell.messageActions.startEdit(channelA, 10);
            await flush();
            const editor = wrapper.get(`.chat-editor [contenteditable]`).element;
            typeOver(editor, "Meet at 9");
            await flush();
            await press("edit-save");
            await press("terms-not-now");
            expect([saves(), editor.textContent]).toEqual([[], "Meet at 9"]);

            await press("edit-save");
            await press("terms-agree");
            expect([saves(), editor.textContent, document.activeElement === button("edit-save")]).toEqual([[], "Meet at 9", true]);

            await press("edit-save");
            expect([saves(), h.shell.messageActions.state.editing]).toEqual([["Meet at 9"], null]);
        });

        const asksFirst = "Agree to the chat terms before you write.";

        test("a refused edit keeps its words and says why until they agree, which saves nothing by itself", async () => {
            const h = await mountChat({}, h => {
                asksForTerms(h);
                h.listAnswers["chat_edit_message"] = () => fakeResponse(termsRefusal.status, termsRefusal.body);
            });
            const saves = (): unknown[] => h.listCalls.filter(one => one.name === "chat_edit_message").map(one => one.body.p_body);
            h.shell.messageActions.startEdit(channelA, 10);
            await flush();
            const editor = wrapper.get(`.chat-editor [contenteditable]`).element;
            typeOver(editor, "Meet at 9");
            await flush();
            await press("edit-save");
            await press("terms-not-now");
            expect([button("edit-error")?.textContent?.trim(), editor.textContent]).toEqual([asksFirst, "Meet at 9"]);

            await press("edit-save");
            await press("terms-not-now");
            h.shell.terms.read(true);
            await flush(400);
            await press("terms-agree");
            expect([button("edit-error"), editor.textContent, saves()]).toEqual([null, "Meet at 9", ["Meet at 9"]]);

            h.listAnswers["chat_edit_message"] = { edited_at: "2026-12-29T10:00:00Z", pieces: null };
            await press("edit-save");
            expect([saves(), h.shell.messageActions.state.editing]).toEqual([["Meet at 9", "Meet at 9"], null]);
        });

        test("a refused schedule keeps its words and time and says why until they agree, which schedules nothing by itself", async () => {
            const h = await mountChat({}, h => {
                asksForTerms(h);
                h.listAnswers["chat_schedule_message"] = () => fakeResponse(termsRefusal.status, termsRefusal.body);
            });
            const asked = (): number => h.listCalls.filter(one => one.name === "chat_schedule_message").length;
            const at = `${new Date(Date.now() + 3 * 86_400_000).toISOString().slice(0, 10)}T12:00`;
            h.shell.scheduled.choose(channelA, at);
            await write("Later");
            await enter();
            const said = (): boolean => wrapper.get(target("frame-main")).text().includes(asksFirst);
            expect([isAsked(), said(), asked()]).toEqual([true, true, 1]);

            await press("terms-agree");
            expect([said(), box().textContent, h.shell.scheduled.choice(channelA).at, asked()]).toEqual([false, "Later", at, 1]);

            box().focus();
            await enter();
            expect(asked()).toBe(2);
        });

        test("a file dropped before they agree waits in its own room's tray, agreeing uploads nothing, and Try again uploads it once", async () => {
            const h = await mountAsking();
            const drop = new Event("drop", { bubbles: true, cancelable: true });
            Object.defineProperty(drop, "dataTransfer", { value: { files: [new File(["x"], "a.pdf", { type: "application/pdf" })], types: ["Files"] } });
            box().dispatchEvent(drop);
            await flush(400);
            expect([isAsked(), button("terms-unsent")?.textContent]).toEqual([true, "Nothing has been sent yet. After you agree, try again."]);

            await press("terms-agree");
            expect([button("attachment-tray-name")?.textContent, button("attachment-tray-failure")?.textContent, h.begins.length, h.uploads.length]).toEqual(["a.pdf", "Not uploaded.", 0, 0]);
            expect(h.shell.trayOf(channelB).files).toEqual([]);

            await press("attachment-tray-retry");
            h.uploads[0].respond(200);
            await flush();
            expect([h.shell.trayOf(channelA).files.map(file => [file.name, file.status]), h.begins.length, h.uploads.length]).toEqual([[["a.pdf", "uploaded"]], 1, 1]);
        });

        test("Try again sends nothing as they agree, and pressed again sends the message once under its key", async () => {
            const h = await mountChat({}, asksForTerms);
            h.sendRefusals.value = [termsRefusal];
            await write("Hello");
            await enter();
            await press("terms-not-now");
            wrapper.findAll("button").find(one => one.attributes("aria-label") === "Not sent. Try again or delete")!.element.click();
            await flush(400);
            Array.from(document.querySelectorAll<HTMLElement>("[role=menuitem]")).find(one => one.textContent?.trim() === "Try again")!.click();
            await flush(400);
            expect([isAsked(), h.sent.length]).toEqual([true, 1]);

            await press("terms-agree");
            expect([h.sent.length, h.shell.sender.pending(channelA).map(row => [row.body, row.status])]).toEqual([1, [["Hello", "failed"]]]);
            expect(document.activeElement).toBe(box());

            wrapper.findAll("button").find(one => one.text() === "Try again")!.element.click();
            await flush(400);
            expect(h.sent.map(one => [one.channelId, one.body])).toEqual([[channelA, "Hello"], [channelA, "Hello"]]);
            expect(new Set(h.sent.map(one => one.args.p_client_key)).size).toBe(1);
        });

        test("a message their AI prepared for somebody new starts nothing and stays until they agree", async () => {
            const startDirectMessage = jest.fn(async (): Promise<DoorResult> => ({ code: "ok", channelGuid: channelB, isPending: false, message: null, personAliasGuid: null }));
            const h = await mountAsking({ canStartDm: true, startDirectMessage }, h => prepare(h, forBo));
            await openPrepared();
            await enter();
            await press("terms-not-now");
            expect([startDirectMessage.mock.calls.length, h.sent.length, h.shell.ai.message.state.text, h.shell.ai.message.state.refusal]).toEqual([0, 0, "From my AI", null]);

            const editor = wrapper.get(`.chat-ai-box ${target("composer-input")}`).element as HTMLElement;
            editor.focus();
            editor.click();
            await flush();
            await enter();
            await press("terms-agree");
            expect([startDirectMessage.mock.calls.length, h.sent.length, h.shell.ai.message.state.text]).toEqual([0, 0, "From my AI"]);
            expect(document.activeElement).toBe(editor);

            await enter();
            h.history[channelB]?.splice(0).forEach(read => read.resolve(fakeResponse(200, page(20))));
            await flush(400);
            expect([startDirectMessage.mock.calls.length, sentBy(h), h.shell.ai.message.state.opened]).toEqual([1, [[channelB, "From my AI", null]], null]);
        });
    });
});

// A dropped live connection loses the replies sent meanwhile, and a reply is in no page of its
// room. So whatever tells the room it moved, the rejoin or the poll before it, reads the thread left
// open too, and a room that did not move asks for nothing more.
describe("a reply sent while the live connection was down, in the thread left open", () => {
    const rootId = 10;
    const replyRow = (id: number): Record<string, unknown> => ({ id, parent_id: rootId, person_alias_guid: "a0000003-0000-4000-8000-000000000000", message_type: "text", body: `r${id}`, created_at: "2026-09-23T10:01:00Z" });

    beforeEach(() => {
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
    });

    afterEach(() => {
        jest.restoreAllMocks();
        jest.useRealTimers();
    });

    async function pass(milliseconds: number): Promise<void> {
        await jest.advanceTimersByTimeAsync(milliseconds);
        await settle();
    }

    /** Starts at revision 5 with the thread open on one reply; `read` answers each history call out, at a revision. */
    async function inThread(): Promise<{ h: ReturnType<typeof build>, read: (rev: number) => Promise<void>, threadReads: () => number, replies: () => number[] | undefined, live: LiveTopic }> {
        const h = build();
        const read = async (rev: number): Promise<void> => {
            for (let call = h.history[channelA]?.shift(); call; call = h.history[channelA].shift()) {
                call.resolve(fakeResponse(200, { ...page(rootId), rev }));
                await settle();
            }
        };
        h.listAnswers["chat_get_thread_history"] = { root: page(rootId).messages[0], messages: [replyRow(11)], has_more: false, following: true, read_cursor: null, rev: 5 };
        const starting = h.shell.start();
        await settle();
        await read(5);
        await starting;
        const live = topicOf(h, channelTopic(tenant, channelA));
        live.status?.("SUBSCRIBED");
        await settle();
        await read(5);
        await h.shell.threads.openThread(channelA, rootId);
        return {
            h, read, live,
            threadReads: () => h.listCalls.filter(c => c.name === "chat_get_thread_history").length,
            replies: () => h.shell.threads.state.thread?.replies.map(r => r.id)
        };
    }

    const missed = { root: page(rootId).messages[0], messages: [replyRow(12), replyRow(11)], has_more: false, following: true, read_cursor: null, rev: 7 };

    test("is there after the rejoin, by one more read", async () => {
        const { h, read, threadReads, replies, live } = await inThread();
        live.status?.("CHANNEL_ERROR", new Error("channel error: connection lost"));
        h.listAnswers["chat_get_thread_history"] = missed;
        live.status?.("SUBSCRIBED");
        await settle();
        await read(7);

        expect(replies()).toEqual([11, 12]);
        expect(threadReads()).toBe(2);
        expect(h.shell.timelines.state(channelA)).toMatchObject({ rev: 7, isBehind: false });
    });

    test("is there after a poll, and the rejoin that follows reads the thread no more", async () => {
        const { h, read, threadReads, replies, live } = await inThread();
        live.status?.("CHANNEL_ERROR", new Error("channel error: connection lost"));
        h.listAnswers["chat_get_thread_history"] = missed;
        await pass(27_500);
        await read(7);
        expect(replies()).toEqual([11, 12]);

        live.status?.("SUBSCRIBED");
        await settle();
        await read(7);
        expect(threadReads()).toBe(2);
    });

    /** The next thread reads fail with this status, until the thread answers again. */
    function failWith(h: ReturnType<typeof build>, status: number): void {
        h.listAnswers["chat_get_thread_history"] = () => fakeResponse(status, { message: "Request timed out" });
    }

    test.each([408, 429, 503])("a read answered %i leaves the conversation current and says so in the thread, and Try again brings it", async status => {
        const { h, read, replies, live } = await inThread();
        live.status?.("CHANNEL_ERROR", new Error("channel error: connection lost"));
        failWith(h, status);
        live.status?.("SUBSCRIBED");
        await settle();
        await read(7);
        expect(replies()).toEqual([11]);
        expect(h.shell.threads.state.thread?.refreshError).not.toBeNull();
        expect(h.shell.timelines.state(channelA)).toMatchObject({ rev: 7, isBehind: false });

        h.listAnswers["chat_get_thread_history"] = missed;
        h.shell.threads.refreshThread();
        await settle();
        expect(replies()).toEqual([11, 12]);
        expect(h.shell.threads.state.thread?.refreshError).toBeNull();
    });

    test("a read that failed is asked again by the next rejoin, though the conversation has not moved since", async () => {
        const { h, read, replies, live } = await inThread();
        failWith(h, 408);
        for (const answer of [null, missed]) {
            if (answer) {
                h.listAnswers["chat_get_thread_history"] = answer;
            }
            live.status?.("CHANNEL_ERROR", new Error("channel error: connection lost"));
            live.status?.("SUBSCRIBED");
            await settle();
            await read(7);
        }

        expect(replies()).toEqual([11, 12]);
        expect(h.shell.threads.state.thread?.refreshError).toBeNull();
    });

    test("a rejoin that missed nothing reads the thread no more", async () => {
        const { read, threadReads, live } = await inThread();
        live.status?.("CHANNEL_ERROR", new Error("channel error: connection lost"));
        live.status?.("SUBSCRIBED");
        await settle();
        await read(5);

        expect(threadReads()).toBe(1);
    });

    test("a resync of everything reads the thread once", async () => {
        const { h, read, threadReads, replies } = await inThread();
        h.listAnswers["chat_get_thread_history"] = missed;
        tellToReadAgain(h, { channel_id: channelA, rev: 7 });
        await settle();
        await read(7);

        expect(replies()).toEqual([11, 12]);
        expect(threadReads()).toBe(2);
    });
});

// Chat closed to everybody: the page hears it on the organization's topic, or learns it from the next
// call that is refused, and either way ends at once at the gate that says why.
describe("chat turned off", () => {
    const say = (h: ReturnType<typeof build>, payload: unknown): void =>
        topicOf(h, `t:${tenant}:badges`).listeners["broadcast chat_state"]({ event: "chat_state", payload });

    test("every page listens to the organization's topic, one with no badge to draw included", async () => {
        const h = await started();

        expect(h.joined.filter(topic => topic === `t:${tenant}:badges`)).toHaveLength(1);
    });

    test.each([["off", "chat_off"], ["ended", "chat_ended"], ["new", "chat_off"], ["a reason of a later release", "chat_off"]])("told %s, the page ends at once with no word asked of Rock", async (reason, gate) => {
        const h = await started();
        const mints = h.counts.mints;

        say(h, { is_open: false, reason, epoch: 2 });
        await settle();

        expect([h.shell.state.phase, h.shell.state.gate]).toEqual(["refused", gate]);
        expect(h.counts.mints).toBe(mints);
        expect(h.removed).toEqual(expect.arrayContaining([channelTopic(tenant, channelA), personalTopic(tenant, person), `t:${tenant}:badges`]));
        expect(refusalMessage(h.shell.state.phase, h.shell.state.gate)).toContain("Chat is turned off");
    });

    test("told it is open, or told nothing it can read, the page goes on", async () => {
        const h = await started();

        say(h, { is_open: true, reason: "off" });
        say(h, null);
        say(h, {});
        await settle();

        expect(h.shell.state.phase).toBe("ready");
    });

    test.each([["rpc.chat_off", "chat_off"], ["rpc.chat_ended", "chat_ended"]])("a page that missed the news learns it from any call refused as %s", async (code, gate) => {
        const h = await started();
        h.bootstrapRefusal.value = { status: 403, body: { code: "42501", message: code } };

        tellToReadAgain(h);
        await settle();

        expect([h.shell.state.phase, h.shell.state.gate]).toEqual(["refused", gate]);
    });

    test("a page opened while chat is off says so, not that chat could not start", async () => {
        const h = build();
        h.exchangeAnswers.value = [{ status: 403, code: "rpc.chat_off" }];

        await h.shell.start();
        await settle();

        expect(h.shell.state.gate).toBe("chat_off");
        expect(refusalMessage(h.shell.state.phase, h.shell.state.gate)).toContain("Chat is turned off");
    });

    test("a Rock that has paused its sending says paused", () => {
        expect(refusalMessage("refused", "chat_paused")).toContain("Chat is paused");
    });
});

// A new account can open chat before Rock has sent it to the platform, which refuses somebody it does
// not know. Rock has just let them in, so the page keeps loading, asks Rock to send them, and asks again.
describe("a person the platform does not hold yet", () => {
    beforeEach(() => jest.useFakeTimers());
    afterEach(() => jest.useRealTimers());

    // the refusal chat_get_bootstrap raises for a person it does not hold
    const unknown = { status: 403, body: { code: "42501", message: "authz.not_eligible" } };
    const somebody = { channels: [], me: { is_welcomed: false } };
    const advance = async (ms: number): Promise<void> => {
        await jest.advanceTimersByTimeAsync(ms);
        await settle();
    };

    test("is sent by Rock and read again at once, the list loading until then", async () => {
        const sent = deferred<boolean>();
        const ensurePerson = jest.fn(() => sent.promise);
        const h = build({ ensurePerson, linkedChannelId: null });
        h.bootstrap.value = somebody;
        h.bootstrapRefusal.value = unknown;
        void h.shell.start();
        await advance(0);
        expect(h.shell.channels.loadState).toBe("loading");

        h.bootstrapRefusal.value = null;
        sent.resolve(true);
        await advance(0);

        expect(h.shell.channels.loadState).toBe("loaded");
        expect(ensurePerson).toHaveBeenCalledTimes(1);
        expect(h.counts.bootstraps).toBe(2);
        expect(h.shell.prefs.state.isWelcomed).toBe(false);
        await h.shell.stop();
    });

    test("where Rock could not send them, is waited for, then the list says it did not load and can be asked again", async () => {
        const h = build({ ensurePerson: async () => false, linkedChannelId: null });
        h.bootstrap.value = somebody;
        h.bootstrapRefusal.value = unknown;
        void h.shell.start();
        for (let waited = 0; waited < 60 && h.shell.channels.loadState !== "failed"; waited++) {
            expect(h.shell.channels.loadState).toBe("loading");
            await advance(1000);
        }
        expect(h.shell.channels.loadState).toBe("failed");
        // a read of the page's own that overtakes one goes on from its count, never from none
        expect(h.counts.bootstraps).toBeLessThanOrEqual(2 + arrivalTries);

        h.bootstrapRefusal.value = null;
        h.shell.channels.retryLoad();
        await advance(0);
        expect(h.shell.channels.loadState).toBe("loaded");
        await h.shell.stop();
    });

    test("once their list has been read, the same refusal is about them, and Rock is not asked", async () => {
        const ensurePerson = jest.fn(async () => true);
        const h = build({ ensurePerson, linkedChannelId: null });
        h.bootstrap.value = somebody;
        void h.shell.start();
        await advance(0);
        h.bootstrapRefusal.value = unknown;
        personal(h, "resync", {});
        await advance(20_000);

        expect(h.counts.bootstraps).toBeGreaterThan(1);
        expect(ensurePerson).not.toHaveBeenCalled();
        await h.shell.stop();
    });

    test("a person it holds costs the one read, and nothing is asked of Rock", async () => {
        const ensurePerson = jest.fn(async () => true);
        const h = build({ ensurePerson, linkedChannelId: null });
        h.bootstrap.value = somebody;
        void h.shell.start();
        await advance(0);

        expect([h.counts.bootstraps, ensurePerson.mock.calls.length]).toEqual([1, 0]);
        await h.shell.stop();
    });
});

// Someone who goes back to the list on a bad line sees there what did not go out.
describe("a message that was not sent, in the list of conversations", () => {
    const signInMark = () => ({ owner: person, kept: true });
    const bo = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Bo", last_name: "Picked", avatar_url: null };
    const cy = { person_alias_guid: "a0000003-0000-4000-8000-000000000000", nick_name: "Cy", last_name: "Second", avatar_url: null };
    const lost = { status: 503, body: { code: "PT503", message: "rpc.unavailable" } };
    const names = ({ shell }: ReturnType<typeof build>): string[] => shell.unsent.listed.map(row => row.title);
    const standIn = ({ shell }: ReturnType<typeof build>) => shell.unsent.listed.find(row => row.is_stand_in);

    async function reloaded(h: ReturnType<typeof build>): Promise<ReturnType<typeof build>> {
        await h.shell.stop();
        return started({ signInMark, stored: h.stored });
    }

    test("marks its room at once and after a reload, until it goes out", async () => {
        const h = await started({ signInMark });
        expect(h.shell.unsent.isIn(channelA)).toBe(false);
        h.sendRefusals.value = [lost];
        await h.shell.send("On the bad line");
        expect(h.shell.unsent.isIn(channelA)).toBe(true);
        expect(h.shell.unsent.isIn(channelB)).toBe(false);

        const again = await reloaded(h);
        expect(again.shell.unsent.isIn(channelA)).toBe(true);
        // trying again it is still not sent, so the mark does not come and go
        again.heldSends.value = [];
        const trying = again.shell.sender.retryAll(again.shell.sender.pending(channelA).map(row => row.localId));
        await settle();
        expect(again.shell.unsent.isIn(channelA)).toBe(true);
        again.heldSends.value.shift()?.resolve();
        await trying;
        expect(again.shell.unsent.isIn(channelA)).toBe(false);
        await again.shell.stop();
    });

    test("one refused for good marks its room too, after a reload with its words and why, until it is deleted", async () => {
        const h = await started({ signInMark });
        h.sendRefusals.value = [{ status: 400, body: { code: "PT400", message: "rpc.bad_body", hint: "Not here." } }];
        await h.shell.send("A listed word");
        expect(h.shell.unsent.isIn(channelA)).toBe(true);
        const [row] = h.shell.sender.pending(channelA);

        const again = await reloaded(h);
        expect(again.shell.unsent.isIn(channelA)).toBe(true);
        expect(again.shell.sender.pending(channelA)).toMatchObject([{ body: "A listed word", refusal: row.refusal, reason: row.reason, anchorAt: row.anchorAt }]);
        again.shell.sender.discard(row.localId);
        expect(again.shell.unsent.isIn(channelA)).toBe(false);

        const last = await reloaded(again);
        expect(last.shell.unsent.isIn(channelA)).toBe(false);
        await last.shell.stop();
    });

    test("an ordinary send lists and marks nothing while it is on its way", async () => {
        const h = await started({ signInMark });
        h.heldSends.value = [];
        const listed = h.shell.unsent.listed;
        const sending = h.shell.send("Hello");
        await settle();
        expect(h.shell.unsent.isIn(channelA)).toBe(false);
        expect(h.shell.unsent.listed).toBe(listed);
        h.heldSends.value.shift()?.resolve();
        await sending;
        await h.shell.stop();
    });

    test("a first message in a conversation still empty has a row of its own, under its people's names, after a reload too", async () => {
        const h = await started({ signInMark });
        h.foundDm.value = channelB;
        h.shell.directMessages.begin([bo, cy]);
        await settle();
        answerHistory(h, channelB, 20);
        await settle();
        h.sendRefusals.value = [lost];
        const sending = h.shell.directMessages.sendFirst("Only for you");
        await settle();
        answerHistory(h, channelB, 20);
        await sending;
        expect(standIn(h)).toMatchObject({ channel_id: channelB, title: "Bo and Cy", preview_line: "You: Only for you" });

        const again = await reloaded(h);
        expect(standIn(again)).toMatchObject({ channel_id: channelB, title: "Bo and Cy" });
        expect(again.shell.unsent.isIn(channelB)).toBe(true);
        expect(again.shell.unsent.peopleOf(channelB)).toBeNull();

        again.shell.sender.discard(again.shell.sender.pending(channelB)[0].localId);
        expect(standIn(again)).toBeUndefined();
        await again.shell.stop();
    });

    test("one Rock gave no conversation for has a row that leads back to its people, after a reload too", async () => {
        const startDirectMessage = async (): Promise<DoorResult> => { throw new TypeError("Failed to fetch"); };
        const h = await started({ signInMark, startDirectMessage, canStartDm: true });
        h.shell.directMessages.begin([bo]);
        await settle();
        const sending = h.shell.directMessages.sendFirst("Hello Bo");
        await settle();
        await sending;
        const place = peoplePlace([bo]);
        expect(standIn(h)).toMatchObject({ channel_id: place, title: "Bo Picked", preview_line: "You: Hello Bo" });
        h.shell.directMessages.close();
        expect(names(h)).toContain("Bo Picked");

        const again = await reloaded(h);
        expect(names(again)).toContain("Bo Picked");
        expect(again.shell.unsent.isIn(place)).toBe(true);
        expect(again.shell.unsent.peopleOf(place)).toMatchObject([{ person_alias_guid: bo.person_alias_guid, nick_name: "Bo" }]);

        // the words deleted, in either tab, take the row with them
        again.shell.drafts.write(place, "");
        expect(standIn(again)).toBeUndefined();
        await again.shell.stop();
    });
});
