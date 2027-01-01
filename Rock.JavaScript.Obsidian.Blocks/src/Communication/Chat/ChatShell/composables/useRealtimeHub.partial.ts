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
// The live connection. A person holds two private topics on one socket: their personal topic
// for the whole session, which carries short signals and never a message body, and the topic
// of the channel they have open, which carries that channel's messages. Beside them, a bell for
// each room past 100 members they are in, up to 40: such a room rings its bell rather than tell
// each member on their own topic. A bell is a nicety over the list read, which mends whatever a
// bell misses, so it never decides the connection's health.
import { classifyRealtimeMessage, classifyRealtimeStatus } from "../errors.partial";
import { computeBackoff } from "../platformCall.partial";
import { ChatError } from "../types.partial";
import { PageEventTargets } from "./useMarkRead.partial";
import { ChatSettings } from "./useSession.partial";

/** The Realtime protocol this client speaks, pinned so a library update cannot change it. */
export const realtimeProtocolVersion = "2.0.0";

/** The most bells a socket holds, the rooms with the newest messages first; Realtime allows 100 channels a connection. */
export const maxBells = 40;

/**
 * How long the person's topic may take to join for the first time before what was sent meanwhile is
 * read for. The list is asked for beside the join, which came within 355 ms for 19 loads in 20 and
 * within a second on a cold one, measured against the hosted platform, so a page on a usual line
 * reads nothing more.
 */
const firstJoinSlowMs = 1_000;

/** About how long the bells take to come back after the personal topic rejoins, an estimate. */
const bellReturnMs = 60_000;

/**
 * The least and most a bell waits before the library tries its join again, an estimate. Long, as a
 * bell is a nicety the list read covers, and a join refused for the rate of joins must not come
 * back while the joins it waited on are still coming in.
 */
const bellRetryWaitMs = { least: 30_000, most: 60_000 };

/**
 * The realtime client's options: the pinned protocol, and reconnect waits that are random and
 * grow under a cap, so every church does not reconnect in the same second after an outage.
 *
 * @param limits The reconnect base and cap, and the spread of a fleet's rejoins, from the settings.
 * @param random A number from 0 up to 1.
 *
 * @returns The options for the realtime client, and the rejoin wait the hub gives each channel.
 */
export function realtimeOptions(limits: Pick<ChatSettings["limits"], "reconnect_base_ms" | "reconnect_cap_ms" | "rejoin_spread_ms">, random: () => number): { vsn: string, reconnectAfterMs: (tries: number) => number, rejoinAfterMs: (tries: number) => number } {
    return {
        vsn: realtimeProtocolVersion,

        // The library counts its first reconnect as try one. Every channel that errored rejoins
        // the moment the socket opens, so the first reconnect is what spreads a fleet's joins:
        // anywhere from at once to the spread. Later tries grow from the base.
        reconnectAfterMs: (tries: number): number => tries <= 1
            ? random() * limits.rejoin_spread_ms
            : computeBackoff(tries - 1, limits.reconnect_base_ms, limits.reconnect_cap_ms, random),

        // A channel's own rejoin, after a refused join, a join that timed out or a channel error
        // with the socket up: anywhere up to the spread, doubling each try, never past the cap.
        // The library's own waits are the same for every client, so a fleet would come back in step.
        rejoinAfterMs: (tries: number): number => random() * Math.min(limits.reconnect_cap_ms, limits.rejoin_spread_ms * 2 ** Math.max(0, tries - 1))
    };
}

/**
 * What a channel listener is handed: a broadcast's event and payload, or Realtime's own message
 * about the channel, its status and its words.
 */
export type RealtimeMessageLike = {
    event?: string;
    payload?: unknown;
    status?: string;
    message?: string;
};

/** The part of a realtime channel the hub uses. */
export type RealtimeChannelLike = {
    on: (type: "broadcast" | "system", filter: { event?: string }, callback: (message: RealtimeMessageLike) => void) => RealtimeChannelLike;
    subscribe: (callback: (status: string, error?: unknown) => void) => RealtimeChannelLike;

    /** The library's timer for the channel's own rejoins, whose wait for each try the hub sets. */
    rejoinTimer: { timerCalc: (tries: number) => number };
};

/** The part of the platform client the hub uses. */
export type RealtimeClientLike = {
    realtime: {
        setAuth: (token?: string | null) => Promise<void>;

        /** Sends one heartbeat now; the library reconnects a socket that does not answer it. */
        sendHeartbeat?: () => unknown;

        /** Hears each heartbeat's fate: sent, ok, timeout and the like. */
        onHeartbeat?: (callback: (status: string) => void) => void;
    };
    channel: (topic: string, options: { config: { private: boolean } }) => RealtimeChannelLike;
    removeChannel: (channel: RealtimeChannelLike) => Promise<unknown>;
};

/** What the hub tells the shell. */
export type RealtimeHubDependencies = {
    client: RealtimeClientLike;
    tenantId: string;
    personAliasGuid: string;

    /** An event on the open channel's topic. */
    onChannelEvent: (channelId: string, event: string, payload: unknown) => void;

    /** An event on the person's own topic. */
    onPersonalEvent: (event: string, payload: unknown) => void;
    onPersonalStatus?: (isJoined: boolean) => void;

    /**
     * The open channel's topic has been joined, the first time or again; a rejoin is a join after
     * a drop, whether or not a join was confirmed before it, which may have missed messages.
     */
    onJoined: (channelId: string, isRejoin: boolean) => void;

    /**
     * The person's topic was joined and signals sent before that were lost: joined again after a
     * drop, or for the first time only after a failure or a long wait. Never called for a first join
     * that came at once. Shown is true when the drop was found as the page was shown again: only
     * this page is coming back.
     */
    onPersonalRejoined?: (isShown: boolean) => void;

    /** A bell Realtime closed or revoked; the list is read again, since the person may have left the room. */
    onBellLost?: () => void;

    /** The rejoin wait for each try, set on every channel before it subscribes; the library's own without it. */
    rejoinAfterMs?: (tries: number) => number;

    /** A number from 0 up to 1, for the bells' spread. */
    random?: () => number;

    /**
     * The live connection's health changed; null when it is healthy again. A read Realtime has
     * revoked from the open channel arrives here as rt.read_revoked, after the hub has left it.
     */
    onStatus: (error: ChatError | null) => void;

    /**
     * Realtime refused or closed a channel in words this client does not know. They may mean a
     * lost read the client was not built to recognise, so the shell checks access again.
     */
    onUnknownError?: () => void;

    /**
     * The page, whose offline and online events say the network went and came back. Chrome can
     * keep a socket open on a dead network until a heartbeat goes unanswered, half a minute or
     * more, so the browser's own word is the first a person can be told. A page shown again sends
     * one heartbeat, which proves the socket or has the library reconnect it.
     */
    page?: Pick<PageEventTargets, "window"> & Partial<Pick<PageEventTargets, "document">>;
};

/** The live connection a shell holds. */
export type RealtimeHub = {
    /** Loads the token onto the socket, then joins the person's topic. */
    start: () => Promise<void>;

    /** Leaves the topic of the channel that was open, if any, and joins this one's. */
    openChannel: (channelId: string, retry?: boolean) => void;
    reconcileRoom: (memberRoom: string | null) => void;

    /**
     * The rooms whose bells to hold, the newest messages first; past the cap the rest are left to
     * the list read. Bells no longer named are left.
     */
    setBells: (channelIds: readonly string[]) => void;

    /** Leaves every topic. */
    stop: () => Promise<void>;
};

/**
 * The topic of a channel. The platform accepts lower-case identifiers only.
 *
 * @param tenantId The church.
 * @param channelId The channel.
 *
 * @returns The topic name.
 */
export function channelTopic(tenantId: string, channelId: string): string {
    return `t:${tenantId.toLowerCase()}:c:${channelId.toLowerCase()}`;
}

/**
 * The topic of a person. The platform accepts lower-case identifiers only.
 *
 * @param tenantId The church.
 * @param personAliasGuid The person's primary alias.
 *
 * @returns The topic name.
 */
export function personalTopic(tenantId: string, personAliasGuid: string): string {
    return `t:${tenantId.toLowerCase()}:p:${personAliasGuid.toLowerCase()}`;
}

/**
 * The topic of a room's bell. The platform accepts lower-case identifiers only.
 *
 * @param tenantId The church.
 * @param channelId The room.
 *
 * @returns The topic name.
 */
export function bellTopic(tenantId: string, channelId: string): string {
    return `t:${tenantId.toLowerCase()}:b:${channelId.toLowerCase()}`;
}

/**
 * Creates the hub.
 *
 * @param dependencies The client and the shell's handlers.
 *
 * @returns The hub.
 */
export function createRealtimeHub(dependencies: RealtimeHubDependencies): RealtimeHub {
    const { client } = dependencies;
    const random = dependencies.random ?? Math.random;
    let personal: RealtimeChannelLike | null = null;
    // hasAnswered: whether the open topic's join has said anything yet, which the bells wait for
    let open: { channelId: string, channel: RealtimeChannelLike, isJoined: boolean, isDropped: boolean, hasAnswered: boolean } | null = null;
    let refused: { channelId: string, channel: RealtimeChannelLike } | null = null;
    let retrying = false;
    let isDegraded = false;

    // Whether the personal topic is joined now. Bells join only while it is: the library rejoins
    // every topic it holds the moment a socket opens, so bells held through a drop would join
    // with every other client's at once and could take the join budget from personal topics.
    let isPersonalJoined = false;

    // The rooms the list names as ringing, newest first; those of them whose bells are wanted,
    // capped; the bells held, joined or joining, by room; and the rooms whose join Realtime
    // refused, with the refusal's severity: not asked again while listed until the personal topic
    // rejoins, or for words this client does not know, until the next list read.
    let listedBells: readonly string[] = [];
    let wantedBells: string[] = [];
    const bells = new Map<string, RealtimeChannelLike>();
    const refusedBells = new Map<string, ChatError["severity"]>();

    // After a rejoin the bells come back one at a time, spread over about a minute; the wait
    // pending, and how long each wait of this return averages.
    let bellTimer: ReturnType<typeof setTimeout> | null = null;
    let bellGapMs: number | null = null;

    // Set as the page is shown again, until a heartbeat answers: a drop found meanwhile is this
    // page's own, whose rejoin need not wait to spread a fleet's.
    let isShownProof = false;

    // What the connection is still waiting on: each topic whose last word was a failure, and the
    // network while the browser says it is offline. The connection is well again only once all
    // have come back, since until then something sent meanwhile is still missed.
    const failing = new Set<RealtimeChannelLike | "network">();

    // Set by stop; a hub stopped while it waits on the token, or asked to open a channel after,
    // joins nothing.
    let isStopped = false;

    /** Something the connection needs failed; the person is told each time, in its words. */
    function fail(source: RealtimeChannelLike | "network", error: ChatError): void {
        failing.add(source);
        isDegraded = true;
        dependencies.onStatus(error);
    }

    /** Something came back; the connection is well again once nothing is still failing. */
    function recover(source: RealtimeChannelLike | "network"): void {
        failing.delete(source);
        if (isDegraded && failing.size === 0) {
            isDegraded = false;
            dependencies.onStatus(null);
        }
    }

    /**
     * Reports a topic's status. A refused join carries Realtime's words, which say more than the
     * status does.
     */
    function report(channel: RealtimeChannelLike, status: string, error?: unknown): void {
        if (status === "SUBSCRIBED") {
            recover(channel);
            return;
        }

        const words = error instanceof Error ? classifyRealtimeMessage(error.message, false) : null;
        if (words?.code === "rt.unknown") {
            dependencies.onUnknownError?.();
        }
        if (words?.code === "rt.not_readable" && open?.channel === channel) {
            leaveRefused(channel, words);
            return;
        }
        fail(channel, words && words.code !== "rt.unknown" ? words : classifyRealtimeStatus(status));
    }

    /** Leave the refused topic, but keep the interruption until membership is reconciled.
     * A second refusal stays on polling without starting a loop of sidebar reads. */
    function leaveRefused(channel: RealtimeChannelLike, error: ChatError): void {
        refused = { channelId: open!.channelId, channel };
        open = null;
        void client.removeChannel(channel);
        fail(channel, retrying ? classifyRealtimeStatus("CHANNEL_ERROR") : error);
        if (!retrying) {
            dependencies.onBellLost?.();
        }
        else {
            pumpBells();
        }
    }

    // The browser's word on the network, which a socket on a dead network may not give for a
    // while; going offline is a closed connection, as a dropped socket says.
    const onOffline = (): void => fail("network", classifyRealtimeStatus("CLOSED"));
    const onOnline = (): void => recover("network");

    /**
     * Handles Realtime's own error about a channel. A read revoked from the open channel means
     * the person may no longer read it at all, so the hub leaves it rather than let the client
     * library join it again; anything else is reported and the channel's status says the rest.
     * Only the open channel can be revoked: the same words on the personal topic are a refused
     * read, and that topic is kept, since the session's end is what closes it.
     */
    function onSystem(channel: RealtimeChannelLike, message: RealtimeMessageLike): void {
        const isOpen = open?.channel === channel;

        // A topic that has been left says nothing about the connection now.
        if (message.status !== "error" || (!isOpen && channel !== personal)) {
            return;
        }

        const error = classifyRealtimeMessage(message.message ?? "", isOpen && open!.isJoined);

        if (error.code === "rt.unknown") {
            dependencies.onUnknownError?.();
        }

        if (isOpen && error.code === "rt.not_readable") {
            leaveRefused(channel, error);
            return;
        }

        // A revoked channel is left, so it is nothing the connection waits on.
        if (isOpen && error.code === "rt.read_revoked") {
            open = null;
            failing.delete(channel);
            void client.removeChannel(channel);
            isDegraded = true;
            dependencies.onStatus(error);
            return;
        }

        fail(channel, error);
    }

    /** Sets a channel's rejoin wait before it subscribes, where the shell gave one. */
    function spreadRejoins(channel: RealtimeChannelLike): void {
        if (dependencies.rejoinAfterMs) {
            channel.rejoinTimer.timerCalc = dependencies.rejoinAfterMs;
        }
    }

    /** The listed rooms whose bells are wanted: those not refused, the newest first, up to the cap. */
    function chooseBells(): void {
        wantedBells = listedBells.filter(channelId => !refusedBells.has(channelId)).slice(0, maxBells);
    }

    /** Lets a bell go; one Realtime refused, given with the refusal's severity, is not asked again while the list names it. */
    function leaveBell(channelId: string, refusal?: ChatError["severity"]): void {
        const channel = bells.get(channelId);
        bells.delete(channelId);
        if (refusal) {
            refusedBells.set(channelId, refusal);
        }
        if (channel) {
            void client.removeChannel(channel);
        }
    }

    /** Lets every bell go while the personal topic is down; they are wanted still, and come back after it. */
    function dropBells(): void {
        for (const channelId of [...bells.keys()]) {
            leaveBell(channelId);
        }
        if (bellTimer !== null) {
            clearTimeout(bellTimer);
            bellTimer = null;
        }
        bellGapMs = null;
    }

    /**
     * What a bell's join answered. Its statuses never reach the connection's health: a refusal
     * leaves it, a refusal for the rate of joins is kept for the library's long retry, a close by
     * Realtime leaves it and reads the list, and anything else the library rejoins.
     */
    function onBellStatus(channelId: string, channel: RealtimeChannelLike, status: string, error: unknown): void {
        if (bells.get(channelId) !== channel || status === "SUBSCRIBED") {
            return;
        }

        const words = error instanceof Error ? classifyRealtimeMessage(error.message, false) : null;
        if (words?.code === "rt.too_many_joins") {
            return;
        }
        if (words?.severity === "permission" || words?.severity === "unknown") {
            leaveBell(channelId, words.severity);
            return;
        }
        if (status === "CLOSED") {
            leaveBell(channelId);
            dependencies.onBellLost?.();
        }
    }

    /** Realtime's own error about a bell: a read revoked leaves it and reads the list. */
    function onBellSystem(channelId: string, channel: RealtimeChannelLike, message: RealtimeMessageLike, isJoined: boolean): void {
        if (bells.get(channelId) !== channel || message.status !== "error") {
            return;
        }

        const error = classifyRealtimeMessage(message.message ?? "", isJoined);
        if (error.code === "rt.read_revoked") {
            leaveBell(channelId);
            dependencies.onBellLost?.();
        }
        else if (error.code === "rt.not_readable") {
            leaveBell(channelId, error.severity);
        }
    }

    /** Joins a room's bell. Only a ring is heard on it, as the person's own signal. */
    function joinBell(channelId: string): void {
        let isJoined = false;
        const channel = client.channel(bellTopic(dependencies.tenantId, channelId), { config: { private: true } });
        channel
            .on("broadcast", { event: "room.rang" }, message => {
                if (bells.get(channelId) === channel && message.event === "room.rang") {
                    dependencies.onPersonalEvent(message.event, message.payload);
                }
            })
            .on("system", {}, message => onBellSystem(channelId, channel, message, isJoined));
        bells.set(channelId, channel);
        // Set before the join: the library schedules a retry from its own error hook, which runs
        // before this hub hears why, so the first retry after a refusal for the rate of joins
        // already waits long.
        channel.rejoinTimer.timerCalc = () => bellRetryWaitMs.least + random() * (bellRetryWaitMs.most - bellRetryWaitMs.least);
        channel.subscribe((status, error) => {
            isJoined ||= status === "SUBSCRIBED";
            onBellStatus(channelId, channel, status, error);
        });
    }

    /**
     * Joins the wanted bells not held, once the personal topic is joined and the open room's join
     * has answered, so both of those go first. After a rejoin they come back one at a time at a
     * random point of each gap, over about a minute; otherwise all at once.
     */
    function pumpBells(): void {
        if (isStopped || !isPersonalJoined || (open !== null && !open.hasAnswered) || bellTimer !== null) {
            return;
        }

        const missing = wantedBells.filter(channelId => !bells.has(channelId) && !refusedBells.has(channelId));
        if (missing.length === 0) {
            bellGapMs = null;
            return;
        }
        if (bellGapMs === null) {
            missing.forEach(joinBell);
            return;
        }

        bellTimer = setTimeout(() => {
            bellTimer = null;
            const next = wantedBells.find(channelId => !bells.has(channelId) && !refusedBells.has(channelId));
            if (isStopped || !isPersonalJoined || next === undefined) {
                return;
            }
            joinBell(next);
            pumpBells();
        }, random() * 2 * bellGapMs);
    }

    // A page shown again sends one heartbeat: a socket that answers was fine, and one that died
    // while hidden is reconnected by the library, whose rejoin then reads the list at once.
    const onVisibility = (): void => {
        if (dependencies.page?.document?.visibilityState === "visible" && client.realtime.sendHeartbeat) {
            isShownProof = true;
            client.realtime.sendHeartbeat();
        }
    };

    return {
        start: async (): Promise<void> => {
            // With no argument, setAuth reads the token back through the client's own token
            // callback, which is the form that authorises every private join on the socket and
            // not only the first.
            await client.realtime.setAuth();
            if (isStopped) {
                return;
            }

            dependencies.page?.window.addEventListener("offline", onOffline);
            dependencies.page?.window.addEventListener("online", onOnline);
            dependencies.page?.document?.addEventListener("visibilitychange", onVisibility);
            client.realtime.onHeartbeat?.(status => {
                if (status === "ok") {
                    isShownProof = false;
                }
            });

            const channel = client.channel(personalTopic(dependencies.tenantId, dependencies.personAliasGuid), { config: { private: true } });
            spreadRejoins(channel);
            // Signals sent while the topic was down are lost, so a join after a drop is told to the
            // shell, which reads the sidebar again. A failure before the first join is a drop too:
            // the page load may have read the sidebar long before the join that ends it. So may it
            // where the first join is only slow, which on a poor line nothing else tells. A first
            // join that came at once has just been read for, and a second confirmation of the same
            // join is not a rejoin.
            let isDropped = false;
            let isFirstJoin = true;
            const askedAt = Date.now();
            personal = channel
                .on("broadcast", { event: "*" }, message => dependencies.onPersonalEvent(message.event ?? "", message.payload))
                .on("system", {}, message => onSystem(channel, message))
                .subscribe((status, error) => {
                    dependencies.onPersonalStatus?.(!isStopped && status === "SUBSCRIBED");
                    report(channel, status, error);
                    if (status !== "SUBSCRIBED") {
                        isDropped = true;
                        isPersonalJoined = false;
                        // the library would rejoin every bell the moment the socket opens
                        dropBells();
                        return;
                    }

                    const isRejoin = isDropped && !isStopped;
                    const isSlowStart = isFirstJoin && !isRejoin && !isStopped && Date.now() - askedAt > firstJoinSlowMs;
                    isDropped = false;
                    isFirstJoin = false;
                    isPersonalJoined = true;
                    if (isRejoin) {
                        const isShown = isShownProof;
                        isShownProof = false;
                        // A refusal in words this client does not know may have been a blip, as an
                        // unreachable database's answer is, so a reconnect asks every listed room
                        // again rather than leave one silent for the rest of the page's life.
                        refusedBells.clear();
                        chooseBells();
                        // the bells come back spread over about a minute, after the open room
                        bellGapMs = bellReturnMs / Math.max(1, wantedBells.length);
                        dependencies.onPersonalRejoined?.(isShown);
                    }
                    else if (isSlowStart) {
                        dependencies.onPersonalRejoined?.(false);
                    }
                    pumpBells();
                });
        },

        reconcileRoom(memberRoom) {
            if (refused && refused.channelId !== memberRoom) {
                recover(refused.channel);
                refused = null;
            }
            else if (refused && !retrying) {
                this.openChannel(refused.channelId, true);
            }
        },

        openChannel: (channelId, retry = false) => {
            if (isStopped) {
                return;
            }

            // The open topic is let go before it is removed: the client library closes a topic the
            // moment it starts to leave, before the leave is acknowledged, and a close heard while
            // the topic still counted as open would be taken for a lost connection on every switch.
            if (refused) {
                failing.delete(refused.channel);
                refused = null;
            }
            retrying = retry;
            const left = open;
            open = null;
            if (left) {
                // a topic let go is nothing the connection waits on
                failing.delete(left.channel);
                void client.removeChannel(left.channel);
            }

            // A channel that has been left can still deliver what was already in flight; only
            // the one open now is listened to. It is made the open one before it subscribes, so
            // a status that arrives at once is not taken for a stale channel's.
            const channel = client.channel(channelTopic(dependencies.tenantId, channelId), { config: { private: true } })
                .on("broadcast", { event: "*" }, message => {
                    if (open?.channel === channel) {
                        dependencies.onChannelEvent(channelId, message.event ?? "", message.payload);
                    }
                })
                .on("system", {}, message => onSystem(channel, message));

            open = { channelId, channel, isJoined: false, isDropped: retry, hasAnswered: false };
            if (retry) {
                failing.add(channel);
            }
            spreadRejoins(channel);

            channel.subscribe((status, error) => {
                if (open?.channel !== channel) {
                    return;
                }

                report(channel, status, error);
                // a refused join leaves the room, after which this channel says nothing more
                if (open?.channel !== channel) {
                    return;
                }
                if (!open.hasAnswered) {
                    open.hasAnswered = true;
                    pumpBells();
                }
                // A join after a drop may have missed messages, which its catch-up reads; a second
                // confirmation of the same join has missed nothing. A failure before the first join
                // is confirmed is a drop too: the person was told the connection is lost, and the
                // join that ends it says so, so the room is behind until that catch-up is in.
                if (status !== "SUBSCRIBED") {
                    open.isDropped = true;
                    return;
                }
                retrying = false;
                const isRejoin = open.isDropped;
                open.isJoined = true;
                open.isDropped = false;
                dependencies.onJoined(channelId, isRejoin);
            });
        },

        setBells: (channelIds: readonly string[]): void => {
            if (isStopped) {
                return;
            }

            // A room no longer listed may be listed again later, and asked again then. One refused in
            // words this client does not know may have been a blip, as the library's bare "error"
            // while the bells return is, so each list read asks it again with the socket still up.
            for (const [channelId, severity] of [...refusedBells]) {
                if (severity === "unknown" || !channelIds.includes(channelId)) {
                    refusedBells.delete(channelId);
                }
            }
            listedBells = [...channelIds];
            chooseBells();
            for (const channelId of [...bells.keys()]) {
                if (!wantedBells.includes(channelId)) {
                    leaveBell(channelId);
                }
            }
            pumpBells();
        },

        stop: async (): Promise<void> => {
            isStopped = true;
            dependencies.onPersonalStatus?.(false);
            dependencies.page?.window.removeEventListener("offline", onOffline);
            dependencies.page?.window.removeEventListener("online", onOnline);
            dependencies.page?.document?.removeEventListener("visibilitychange", onVisibility);
            if (bellTimer !== null) {
                clearTimeout(bellTimer);
                bellTimer = null;
            }
            const channels = [open?.channel, personal, ...bells.values()].filter((c): c is RealtimeChannelLike => !!c);
            bells.clear();
            open = null;
            personal = null;
            await Promise.all(channels.map(c => client.removeChannel(c)));
        }
    };
}
