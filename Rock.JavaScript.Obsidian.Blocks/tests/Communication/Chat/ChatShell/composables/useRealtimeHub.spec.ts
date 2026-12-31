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
// The live connection. The client library authorises only the first private join on a socket
// when it is handed a token directly, so the token is loaded with setAuth() and no argument, read
// back through the client's own token callback, before the first join; handing it a token string
// is the form that loses every join after the first.
import { RealtimeClient } from "@Obsidian/Libs/supabase";
import {
    bellTopic,
    channelTopic,
    createRealtimeHub,
    personalTopic,
    RealtimeChannelLike,
    RealtimeClientLike,
    realtimeOptions
} from "../../../../../src/Communication/Chat/ChatShell/composables/useRealtimeHub.partial";

const tenant = "10000000-0000-4000-8000-00000000000A";
const alias = "A0000001-0000-4000-8000-00000000000B";
const channelOne = "C0000001-0000-4000-8000-00000000000C";
const channelTwo = "c0000002-0000-4000-8000-00000000000d";

type FakeChannel = RealtimeChannelLike & {
    topic: string;
    isPrivate: boolean;
    handler: ((message: { event: string, payload: unknown }) => void) | null;
    // Realtime hands a system listener the message itself: its status, its words, the topic.
    system: ((message: { event: string, payload: unknown }) => void) | null;
    status: ((status: string, error?: unknown) => void) | null;
    // the rejoin wait the channel held when it subscribed
    timerCalcAtSubscribe: ((tries: number) => number) | null;
};

/** The library's own rejoin wait, 1 s, 2 s, 5 s, then 10 s, which a channel holds until the hub sets its own. */
const libraryRejoin = (tries: number): number => [1000, 2000, 5000][tries - 1] ?? 10000;

function fakeClient(): { client: RealtimeClientLike & { realtime: { heartbeat: ((status: string) => void) | null } }, log: string[], channels: FakeChannel[], removed: string[], heartbeats: () => number } {
    const log: string[] = [];
    const channels: FakeChannel[] = [];
    const removed: string[] = [];
    let heartbeats = 0;

    const client: RealtimeClientLike & { realtime: { heartbeat: ((status: string) => void) | null } } = {
        realtime: {
            setAuth: async (token?: string | null): Promise<void> => {
                log.push(token === undefined ? "setAuth()" : `setAuth(${token})`);
            },
            sendHeartbeat: () => {
                heartbeats++;
            },
            heartbeat: null,
            onHeartbeat: callback => {
                client.realtime.heartbeat = callback;
            }
        },
        channel: (topic, options) => {
            log.push(`channel(${topic})`);
            const channel: FakeChannel = {
                topic,
                isPrivate: options.config.private,
                handler: null,
                system: null,
                status: null,
                timerCalcAtSubscribe: null,
                rejoinTimer: { timerCalc: libraryRejoin },
                on: (type, _filter, callback) => {
                    // Realtime's own messages about the channel arrive on their own listener.
                    if ((type as string) === "system") {
                        channel.system = callback;
                    }
                    else {
                        channel.handler = callback;
                    }
                    return channel;
                },
                subscribe: (callback) => {
                    channel.status = callback;
                    channel.timerCalcAtSubscribe = channel.rejoinTimer.timerCalc;
                    return channel;
                }
            };
            channels.push(channel);
            return channel;
        },
        removeChannel: async (channel) => {
            removed.push((channel as FakeChannel).topic);
            return "ok";
        }
    };

    return { client, log, channels, removed, heartbeats: () => heartbeats };
}

function hubWith(client: RealtimeClientLike): { hub: ReturnType<typeof createRealtimeHub>, seen: string[] } {
    const seen: string[] = [];
    const hub = createRealtimeHub({
        client,
        tenantId: tenant,
        personAliasGuid: alias,
        onChannelEvent: (channelId, event, payload) => seen.push(`channel ${channelId} ${event} ${JSON.stringify(payload)}`),
        onPersonalEvent: (event, payload) => seen.push(`personal ${event} ${JSON.stringify(payload)}`),
        onJoined: channelId => seen.push(`joined ${channelId}`),
        onStatus: error => seen.push(`status ${error ? error.code : "healthy"}`)
    });
    return { hub, seen };
}

describe("topic names", () => {
    test("are lower case, whatever case the identifiers arrive in", () => {
        expect(channelTopic(tenant, channelOne)).toBe("t:10000000-0000-4000-8000-00000000000a:c:c0000001-0000-4000-8000-00000000000c");
        expect(personalTopic(tenant, alias)).toBe("t:10000000-0000-4000-8000-00000000000a:p:a0000001-0000-4000-8000-00000000000b");
        expect(bellTopic(tenant, channelOne)).toBe("t:10000000-0000-4000-8000-00000000000a:b:c0000001-0000-4000-8000-00000000000c");
    });
});

describe("createRealtimeHub", () => {
    test("loads the token with setAuth() and no argument before the first join", async () => {
        const f = fakeClient();
        const { hub } = hubWith(f.client);

        await hub.start();

        expect(f.log[0]).toBe("setAuth()");
        expect(f.log[1]).toBe(`channel(${personalTopic(tenant, alias)})`);
        expect(f.channels[0].isPrivate).toBe(true);
    });

    test("an open channel joins its own private topic beside the personal one", async () => {
        const f = fakeClient();
        const { hub } = hubWith(f.client);
        await hub.start();

        hub.openChannel(channelOne);

        expect(f.channels.map(c => c.topic)).toEqual([personalTopic(tenant, alias), channelTopic(tenant, channelOne)]);
        expect(f.channels[1].isPrivate).toBe(true);
        expect(f.log.filter(l => l.startsWith("setAuth"))).toEqual(["setAuth()"]);
    });

    test("opening another channel leaves the first channel's topic and keeps the personal one", async () => {
        const f = fakeClient();
        const { hub } = hubWith(f.client);
        await hub.start();

        hub.openChannel(channelOne);
        hub.openChannel(channelTwo);

        expect(f.removed).toEqual([channelTopic(tenant, channelOne)]);
    });

    test("every confirmed join of the open channel is reported, a rejoin after a drop included", async () => {
        const f = fakeClient();
        const { hub, seen } = hubWith(f.client);
        await hub.start();
        hub.openChannel(channelOne);
        const topic = f.channels[1];

        topic.status?.("SUBSCRIBED");
        topic.status?.("CHANNEL_ERROR");
        topic.status?.("SUBSCRIBED");

        expect(seen).toEqual([
            `joined ${channelOne}`,
            "status rt.channel_error",
            "status healthy",
            `joined ${channelOne}`
        ]);
    });

    test("events are routed by topic, with their name and payload", async () => {
        const f = fakeClient();
        const { hub, seen } = hubWith(f.client);
        await hub.start();
        hub.openChannel(channelOne);

        f.channels[0].handler?.({ event: "channel.unread", payload: { channel_id: "x", message_id: 5 } });
        f.channels[1].handler?.({ event: "message.created", payload: { id: 7 } });

        expect(seen).toEqual([
            "personal channel.unread {\"channel_id\":\"x\",\"message_id\":5}",
            `channel ${channelOne} message.created {"id":7}`
        ]);
    });

    test("an event from a channel that has been left is dropped", async () => {
        const f = fakeClient();
        const { hub, seen } = hubWith(f.client);
        await hub.start();
        hub.openChannel(channelOne);
        const left = f.channels[1];
        hub.openChannel(channelTwo);

        left.handler?.({ event: "message.created", payload: { id: 8 } });
        left.status?.("SUBSCRIBED");

        expect(seen).toEqual([]);
    });

    test("leaving a topic for another is not an outage, though the library closes the left topic as it leaves", async () => {
        // The client library marks a topic as leaving before it asks whether it can still push,
        // so it always closes the topic at once, inside removeChannel, before the leave is acked.
        const f = fakeClient();
        f.client.removeChannel = async channel => {
            const left = channel as FakeChannel;
            left.status?.("CLOSED");
            left.system?.({ status: "error", message: "Channel closed" } as never);
            f.removed.push(left.topic);
            return "ok";
        };
        const { hub, seen } = hubWith(f.client);
        await hub.start();
        hub.openChannel(channelOne);
        f.channels[1].status?.("SUBSCRIBED");

        hub.openChannel(channelTwo);
        f.channels[2].status?.("SUBSCRIBED");

        expect(seen).toEqual([`joined ${channelOne}`, `joined ${channelTwo}`]);
        expect(f.removed).toEqual([channelTopic(tenant, channelOne)]);
    });

    test("an error about a topic that has been left is not reported", async () => {
        const f = fakeClient();
        const { hub, seen } = hubWith(f.client);
        await hub.start();
        hub.openChannel(channelOne);
        const left = f.channels[1];
        left.status?.("SUBSCRIBED");
        hub.openChannel(channelTwo);

        left.system?.({ status: "error", message: "Token has expired 1 seconds ago" } as never);

        expect(seen).toEqual([`joined ${channelOne}`]);
    });

    test("stop leaves every topic", async () => {
        const f = fakeClient();
        const { hub } = hubWith(f.client);
        await hub.start();
        hub.openChannel(channelOne);

        await hub.stop();

        expect(f.removed.sort()).toEqual([channelTopic(tenant, channelOne), personalTopic(tenant, alias)].sort());
    });

    // The rejoin's catch-up reads what was missed, and only a rejoin after a drop has missed any.
    test("the open channel's join after a drop is told as a rejoin; its first join and a second confirmation are not", async () => {
        const f = fakeClient();
        const joins: string[] = [];
        const hub = createRealtimeHub({
            client: f.client,
            tenantId: tenant,
            personAliasGuid: alias,
            onChannelEvent: () => undefined,
            onPersonalEvent: () => undefined,
            onJoined: (channelId, isRejoin) => joins.push(`${channelId} ${isRejoin ? "rejoined" : "joined"}`),
            onStatus: () => undefined
        });
        await hub.start();
        hub.openChannel(channelOne);
        const topic = f.channels[1];

        topic.status?.("SUBSCRIBED");
        topic.status?.("SUBSCRIBED");
        topic.status?.("CHANNEL_ERROR");
        topic.status?.("SUBSCRIBED");
        hub.openChannel(channelTwo);
        f.channels[2].status?.("SUBSCRIBED");

        expect(joins).toEqual([`${channelOne} joined`, `${channelOne} joined`, `${channelOne} rejoined`, `${channelTwo} joined`]);
    });

    // The connection can fail while the open channel's first join is still on its way. The person
    // is told it is lost, and the room heard nothing meanwhile, so the join that ends the outage
    // is a rejoin as much as one after a confirmed join: its catch-up is what ends the outage.
    test.each(["CHANNEL_ERROR", "TIMED_OUT", "CLOSED"])("the open channel's join after %s before its first join was confirmed is told as a rejoin", async drop => {
        const f = fakeClient();
        const joins: string[] = [];
        const hub = createRealtimeHub({
            client: f.client,
            tenantId: tenant,
            personAliasGuid: alias,
            onChannelEvent: () => undefined,
            onPersonalEvent: () => undefined,
            onJoined: (channelId, isRejoin) => joins.push(`${channelId} ${isRejoin ? "rejoined" : "joined"}`),
            onStatus: () => undefined
        });
        await hub.start();
        hub.openChannel(channelOne);
        const topic = f.channels[1];

        topic.status?.(drop);
        topic.status?.("SUBSCRIBED");
        topic.status?.("SUBSCRIBED");

        expect(joins).toEqual([`${channelOne} rejoined`, `${channelOne} joined`]);
    });

    // A socket that drops drops both topics, which come back in either order; until the last is
    // joined again something is still missed, so the connection is not yet well.
    test("the connection is well again only once every topic that dropped is joined again", async () => {
        const f = fakeClient();
        const { hub, seen } = hubWith(f.client);
        await hub.start();
        hub.openChannel(channelOne);
        const [personal, open] = f.channels;
        personal.status?.("SUBSCRIBED");
        open.status?.("SUBSCRIBED");
        seen.length = 0;

        personal.status?.("CHANNEL_ERROR");
        open.status?.("CHANNEL_ERROR");
        open.status?.("SUBSCRIBED");

        expect(seen).toEqual(["status rt.channel_error", "status rt.channel_error", `joined ${channelOne}`]);

        personal.status?.("SUBSCRIBED");

        expect(seen.slice(3)).toEqual(["status healthy"]);
    });

    test("a topic that failed and was then left for another holds nothing back", async () => {
        const f = fakeClient();
        const { hub, seen } = hubWith(f.client);
        await hub.start();
        hub.openChannel(channelOne);
        f.channels[1].status?.("CHANNEL_ERROR");

        hub.openChannel(channelTwo);
        f.channels[2].status?.("SUBSCRIBED");

        expect(seen).toEqual(["status rt.channel_error", "status healthy", `joined ${channelTwo}`]);
    });

    test("an error Realtime sends about the open channel is reported by its code", async () => {
        const f = fakeClient();
        const { hub, seen } = hubWith(f.client);
        await hub.start();
        hub.openChannel(channelOne);
        f.channels[1].status?.("SUBSCRIBED");

        f.channels[1].system?.({ status: "error", message: "Token has expired 1 seconds ago" } as never);

        expect(seen).toEqual([`joined ${channelOne}`, "status rt.token_expired"]);
    });

    test("a join refused with Realtime's words is reported by their code", async () => {
        const f = fakeClient();
        const { hub, seen } = hubWith(f.client);
        await hub.start();
        hub.openChannel(channelOne);

        f.channels[1].status?.("CHANNEL_ERROR", new Error("Unauthorized: You do not have permissions to read from this Channel topic: x"));

        expect(seen).toEqual(["status rt.not_readable"]);
    });

    // Someone removed while their socket was down is refused when the library rejoins the open
    // room; kept, the library would ask the join pool again and again. The room is left as a lost
    // bell is, and the list read says whether the person is still in it.
    test("the open room refused on a rejoin is left, not joined again, and the list is read", async () => {
        const f = fakeClient();
        const seen: string[] = [];
        let lists = 0;
        const hub = createRealtimeHub({
            client: f.client,
            tenantId: tenant,
            personAliasGuid: alias,
            onChannelEvent: () => undefined,
            onPersonalEvent: () => undefined,
            onJoined: channelId => seen.push(`joined ${channelId}`),
            onStatus: error => seen.push(`status ${error ? error.code : "healthy"}`),
            onBellLost: () => lists++
        });
        await hub.start();
        hub.openChannel(channelOne);
        const open = f.channels[1];

        open.status?.("CHANNEL_ERROR", new Error("Unauthorized: You do not have permissions to read from this Channel topic: x"));
        open.status?.("SUBSCRIBED");

        expect(f.removed).toEqual([channelTopic(tenant, channelOne)]);
        expect(lists).toBe(1);
        expect(seen).toEqual(["status rt.not_readable"]);
    });

    test("personal recovery waits for the refused room and confirmed membership permits only one retry", async () => {
        const f = fakeClient();
        const { hub, seen } = hubWith(f.client);
        await hub.start();
        hub.openChannel(channelOne);
        const [personal, room] = f.channels;
        const denied = new Error("Unauthorized: You do not have permissions to read from this Channel topic: x");
        personal.status?.("CHANNEL_ERROR");
        room.status?.("CHANNEL_ERROR", denied);
        personal.status?.("SUBSCRIBED");
        expect(seen).not.toContain("status healthy");
        hub.reconcileRoom(channelOne);
        expect(f.channels).toHaveLength(3);
        f.channels[2].status?.("CHANNEL_ERROR", denied);
        hub.reconcileRoom(channelOne);
        expect(f.channels).toHaveLength(3);
        expect(seen).not.toContain("status healthy");
        hub.openChannel(channelTwo);
        f.channels[3].status?.("SUBSCRIBED");
        expect(seen).toContain("status healthy");
    });

    test("a second refusal releases the bells waiting for the room to join", async () => {
        const f = fakeClient();
        const { hub } = hubWith(f.client);
        const denied = new Error("Unauthorized: You do not have permissions to read from this Channel topic: x");
        await hub.start();
        hub.openChannel(channelOne);
        f.channels[0].status?.("SUBSCRIBED");
        f.channels[1].status?.("CHANNEL_ERROR", denied);
        hub.reconcileRoom(channelOne);
        hub.setBells([channelTwo]);
        expect(f.channels).toHaveLength(3);
        f.channels[2].status?.("CHANNEL_ERROR", denied);
        expect(f.channels.map(c => c.topic)).toContain(bellTopic(tenant, channelTwo));
    });

    test("a channel whose read was revoked is left and not joined again, and the personal topic stays", async () => {
        const f = fakeClient();
        const { hub, seen } = hubWith(f.client);
        await hub.start();
        hub.openChannel(channelOne);
        const open = f.channels[1];
        open.status?.("SUBSCRIBED");

        open.system?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" } as never);
        open.status?.("CLOSED");
        open.status?.("SUBSCRIBED");
        open.handler?.({ event: "message.created", payload: { id: 9 } });

        expect(seen).toEqual([`joined ${channelOne}`, "status rt.read_revoked"]);
        expect(f.removed).toEqual([channelTopic(tenant, channelOne)]);
    });

    test("the refusal words on the personal topic are a refused read, never a revoked channel, and the topic is kept", async () => {
        const f = fakeClient();
        const { hub, seen } = hubWith(f.client);
        await hub.start();
        hub.openChannel(channelOne);

        f.channels[0].system?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" } as never);

        expect(seen).toEqual(["status rt.not_readable"]);
        expect(f.removed).toEqual([]);
    });

    test("a hub stopped while it loads the token subscribes to nothing", async () => {
        const f = fakeClient();
        let loaded!: () => void;
        f.client.realtime.setAuth = () => new Promise<void>(resolve => loaded = resolve);
        const { hub } = hubWith(f.client);

        const starting = hub.start();
        await hub.stop();
        loaded();
        await starting;

        expect(f.channels).toEqual([]);
    });

    test("a stopped hub joins no channel", async () => {
        const f = fakeClient();
        const { hub } = hubWith(f.client);
        await hub.start();
        await hub.stop();

        hub.openChannel(channelOne);

        expect(f.channels.map(c => c.topic)).toEqual([personalTopic(tenant, alias)]);
    });
});

describe("the realtime client's options", () => {
    // The protocol is pinned so a library update cannot change it under a released client, and
    // reconnects are random and grow so every church does not come back in the same second.

    test("pins the protocol version", () => {
        expect(realtimeOptions({ reconnect_base_ms: 1000, reconnect_cap_ms: 30000, rejoin_spread_ms: 4000 }, () => 0.5).vsn).toBe("2.0.0");
    });

    test("reconnects after a random, growing wait from the settings' base, never past their cap", () => {
        const options = realtimeOptions({ reconnect_base_ms: 1000, reconnect_cap_ms: 30000, rejoin_spread_ms: 4000 }, () => 0);

        expect(options.reconnectAfterMs(2)).toBe(1000);
        expect(options.reconnectAfterMs(3)).toBe(2000);
        expect(options.reconnectAfterMs(40)).toBe(15000);
        expect(realtimeOptions({ reconnect_base_ms: 1000, reconnect_cap_ms: 30000, rejoin_spread_ms: 4000 }, () => 0.999).reconnectAfterMs(40)).toBeLessThanOrEqual(30000);
        expect(realtimeOptions({ reconnect_base_ms: 4000, reconnect_cap_ms: 30000, rejoin_spread_ms: 4000 }, () => 0).reconnectAfterMs(2)).toBe(4000);
    });

    // Every channel that errored rejoins the moment its socket opens, so the socket's first
    // reconnect is what spreads a fleet that lost Realtime at once.
    test("the first reconnect waits a random 0 up to the spread", () => {
        const limits = { reconnect_base_ms: 1000, reconnect_cap_ms: 30000, rejoin_spread_ms: 4000 };

        expect(realtimeOptions(limits, () => 0).reconnectAfterMs(1)).toBe(0);
        expect(realtimeOptions(limits, () => 0.25).reconnectAfterMs(1)).toBe(1000);
        expect(realtimeOptions(limits, () => 0.999).reconnectAfterMs(1)).toBeLessThan(4000);
        expect(realtimeOptions({ ...limits, rejoin_spread_ms: 8000 }, () => 0.5).reconnectAfterMs(1)).toBe(4000);
    });

    // A refused join, a join timeout and a channel error with the socket up each wait this.
    test("a channel's rejoin waits a random 0 up to the spread, doubling each try, never past the cap", () => {
        const limits = { reconnect_base_ms: 1000, reconnect_cap_ms: 30000, rejoin_spread_ms: 4000 };
        const half = realtimeOptions(limits, () => 0.5).rejoinAfterMs;

        expect(half(1)).toBe(2000);
        expect(half(2)).toBe(4000);
        expect(half(3)).toBe(8000);
        expect(half(4)).toBe(15000);
        expect(half(40)).toBe(15000);
        expect(realtimeOptions(limits, () => 0.999).rejoinAfterMs(1)).toBeLessThan(4000);
        expect(realtimeOptions(limits, () => 0.999).rejoinAfterMs(40)).toBeLessThan(30000);
        expect(realtimeOptions(limits, () => 0).rejoinAfterMs(3)).toBe(0);
    });
});

describe("a Realtime error the client cannot classify", () => {
    // Realtime can reword its errors in any upgrade. Words the client does not know are treated
    // as possibly a lost read, so the shell is told to check access again.
    function hubWithUnknown(client: RealtimeClientLike): { hub: ReturnType<typeof createRealtimeHub>, unknown: number[] } {
        const unknown: number[] = [];
        const dependencies = {
            client,
            tenantId: tenant,
            personAliasGuid: alias,
            onChannelEvent: () => undefined,
            onPersonalEvent: () => undefined,
            onJoined: () => undefined,
            onStatus: () => undefined,
            onUnknownError: () => unknown.push(1)
        };
        return { hub: createRealtimeHub(dependencies), unknown };
    }

    test("words it does not know about the open channel ask the shell to check access again", async () => {
        const f = fakeClient();
        const { hub, unknown } = hubWithUnknown(f.client);
        await hub.start();
        hub.openChannel(channelOne);
        f.channels[1].status?.("SUBSCRIBED");

        f.channels[1].system?.({ status: "error", message: "PolicyChanged: you may not read this any more" } as never);

        expect(unknown).toHaveLength(1);
    });

    test("a join refused with words it does not know asks the same", async () => {
        const f = fakeClient();
        const { hub, unknown } = hubWithUnknown(f.client);
        await hub.start();
        hub.openChannel(channelOne);

        f.channels[1].status?.("CHANNEL_ERROR", new Error("Unauthorized: a sentence never seen before"));

        expect(unknown).toHaveLength(1);
    });

    // A lost connection is healed by the rejoin, which reads the sidebar again; checking access the
    // moment the socket drops read the sidebar early, while nothing could be heard live.
    test("a lost connection on every topic does not", async () => {
        const f = fakeClient();
        const { hub, unknown } = hubWithUnknown(f.client);
        await hub.start();
        hub.openChannel(channelOne);
        f.channels[0].status?.("SUBSCRIBED");
        f.channels[1].status?.("SUBSCRIBED");

        f.channels[0].status?.("CHANNEL_ERROR", new Error("socket closed: 1006 (network lost)"));
        f.channels[1].status?.("CHANNEL_ERROR", new Error("socket closed: 1006 (network lost)"));

        expect(unknown).toHaveLength(0);
    });

    test("words it knows do not", async () => {
        const f = fakeClient();
        const { hub, unknown } = hubWithUnknown(f.client);
        await hub.start();
        hub.openChannel(channelOne);
        f.channels[1].status?.("SUBSCRIBED");

        f.channels[1].system?.({ status: "error", message: "Token has expired 1 seconds ago" } as never);

        expect(unknown).toHaveLength(0);
    });
});

// A dropped personal topic loses whatever signals were sent while it was down, so the hub tells
// the shell when it is joined again, and the shell reads the sidebar again. A first join that did not
// fail is the page load's own, which has just read it.
describe("the personal topic joined again", () => {
    function hubCounting(client: RealtimeClientLike): { hub: ReturnType<typeof createRealtimeHub>, rejoins: () => number } {
        let rejoins = 0;
        const hub = createRealtimeHub({
            client,
            tenantId: tenant,
            personAliasGuid: alias,
            onChannelEvent: () => undefined,
            onPersonalEvent: () => undefined,
            onJoined: () => undefined,
            onStatus: () => undefined,
            onPersonalRejoined: () => rejoins++
        });
        return { hub, rejoins: () => rejoins };
    }

    test.each(["CHANNEL_ERROR", "TIMED_OUT", "CLOSED"])("after %s, tells the shell once", async drop => {
        const f = fakeClient();
        const { hub, rejoins } = hubCounting(f.client);
        await hub.start();
        const personalChannel = f.channels[0];

        personalChannel.status?.("SUBSCRIBED");
        expect(rejoins()).toBe(0);

        personalChannel.status?.(drop);
        personalChannel.status?.("SUBSCRIBED");
        expect(rejoins()).toBe(1);

        // a second confirmation of the same join is not another rejoin
        personalChannel.status?.("SUBSCRIBED");
        expect(rejoins()).toBe(1);
    });

    // The page may have read the sidebar long before the join that ends the failure, and what was
    // sent in between came to nobody.
    test.each(["CHANNEL_ERROR", "TIMED_OUT", "CLOSED"])("a first join that comes only after %s tells the shell once", async drop => {
        const f = fakeClient();
        const { hub, rejoins } = hubCounting(f.client);
        await hub.start();
        const personalChannel = f.channels[0];

        personalChannel.status?.(drop);
        expect(rejoins()).toBe(0);
        personalChannel.status?.("SUBSCRIBED");
        personalChannel.status?.("SUBSCRIBED");

        expect(rejoins()).toBe(1);
    });

    // Nothing failed, so nothing else says the list was read well before the page began to hear.
    test("a first join that is only slow tells the shell once, and one inside a second tells nothing", async () => {
        const now = jest.spyOn(Date, "now").mockReturnValue(100_000);
        try {
            const quick = fakeClient();
            const heard = hubCounting(quick.client);
            await heard.hub.start();
            now.mockReturnValue(101_000);
            quick.channels[0].status?.("SUBSCRIBED");
            expect(heard.rejoins()).toBe(0);
            // long joined, and said again
            now.mockReturnValue(160_000);
            quick.channels[0].status?.("SUBSCRIBED");
            expect(heard.rejoins()).toBe(0);

            const slow = fakeClient();
            const late = hubCounting(slow.client);
            await late.hub.start();
            now.mockReturnValue(161_001);
            slow.channels[0].status?.("SUBSCRIBED");
            slow.channels[0].status?.("SUBSCRIBED");
            expect(late.rejoins()).toBe(1);
        }
        finally {
            now.mockRestore();
        }
    });

    test("the first join tells nothing, nor does the open channel's rejoin", async () => {
        const f = fakeClient();
        const { hub, rejoins } = hubCounting(f.client);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.openChannel(channelOne);
        const open = f.channels[1];

        open.status?.("SUBSCRIBED");
        open.status?.("CHANNEL_ERROR");
        open.status?.("SUBSCRIBED");

        expect(rejoins()).toBe(0);
    });

    test("a stopped hub tells nothing", async () => {
        const f = fakeClient();
        const { hub, rejoins } = hubCounting(f.client);
        await hub.start();
        const personalChannel = f.channels[0];
        personalChannel.status?.("SUBSCRIBED");
        personalChannel.status?.("CLOSED");

        await hub.stop();
        personalChannel.status?.("SUBSCRIBED");

        expect(rejoins()).toBe(0);
    });
});

// A browser that loses its network says so at once, while the socket can stay open on a dead
// connection until a heartbeat goes unanswered, half a minute or more: Chrome keeps the socket,
// so only the offline event tells the person they are offline before they try to send.
describe("the browser's own word on the network", () => {
    type Listener = (event: unknown) => void;

    function page(): { window: { addEventListener: (type: string, listener: Listener) => void, removeEventListener: (type: string, listener: Listener) => void }, fire: (type: string) => void, count: () => number } {
        const listeners: Record<string, Listener[]> = {};
        return {
            window: {
                addEventListener: (type, listener) => {
                    (listeners[type] ??= []).push(listener);
                },
                removeEventListener: (type, listener) => {
                    listeners[type] = (listeners[type] ?? []).filter(l => l !== listener);
                }
            },
            fire: type => (listeners[type] ?? []).forEach(l => l({ type })),
            count: () => Object.values(listeners).reduce((n, l) => n + l.length, 0)
        };
    }

    function hubOnPage(client: RealtimeClientLike, window: ReturnType<typeof page>["window"]): { hub: ReturnType<typeof createRealtimeHub>, seen: string[] } {
        const seen: string[] = [];
        const hub = createRealtimeHub({
            client,
            tenantId: tenant,
            personAliasGuid: alias,
            page: { window },
            onChannelEvent: () => undefined,
            onPersonalEvent: () => undefined,
            onJoined: channelId => seen.push(`joined ${channelId}`),
            onStatus: error => seen.push(`status ${error ? error.code : "healthy"}`)
        });
        return { hub, seen };
    }

    test("going offline is told at once, though every topic is still joined, and coming back is told once the network is back", async () => {
        const f = fakeClient();
        const p = page();
        const { hub, seen } = hubOnPage(f.client, p.window);
        await hub.start();
        hub.openChannel(channelOne);
        f.channels[0].status?.("SUBSCRIBED");
        f.channels[1].status?.("SUBSCRIBED");
        seen.length = 0;

        p.fire("offline");
        expect(seen).toEqual(["status rt.closed"]);

        p.fire("online");
        expect(seen).toEqual(["status rt.closed", "status healthy"]);
    });

    test("a socket that dropped while offline keeps the connection lost after the network is back, until its topics are joined again", async () => {
        const f = fakeClient();
        const p = page();
        const { hub, seen } = hubOnPage(f.client, p.window);
        await hub.start();
        hub.openChannel(channelOne);
        f.channels[0].status?.("SUBSCRIBED");
        f.channels[1].status?.("SUBSCRIBED");
        seen.length = 0;

        p.fire("offline");
        f.channels[0].status?.("CLOSED");
        f.channels[1].status?.("CLOSED");
        p.fire("online");

        expect(seen).not.toContain("status healthy");

        f.channels[0].status?.("SUBSCRIBED");
        f.channels[1].status?.("SUBSCRIBED");

        expect(seen.filter(s => s === "status healthy")).toHaveLength(1);
    });

    test("an online event with nothing lost tells nothing", async () => {
        const f = fakeClient();
        const p = page();
        const { hub, seen } = hubOnPage(f.client, p.window);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        seen.length = 0;

        p.fire("online");

        expect(seen).toEqual([]);
    });

    test("stop takes the listeners off", async () => {
        const f = fakeClient();
        const p = page();
        const { hub, seen } = hubOnPage(f.client, p.window);
        await hub.start();
        expect(p.count()).toBe(2);

        await hub.stop();
        p.fire("offline");

        expect(p.count()).toBe(0);
        expect(seen).toEqual([]);
    });
});

// A fleet that loses Realtime at once comes back at once: the library rejoins each channel on its
// own timer, which the hub spreads on the two topics a person always holds. Nothing is torn down,
// so the banner, the rejoin's catch-up and its sidebar read stay the library's.
describe("the rejoin spread", () => {
    const limits = { reconnect_base_ms: 1000, reconnect_cap_ms: 30000, rejoin_spread_ms: 4000 };

    function hubSpread(client: RealtimeClientLike, rejoinAfterMs: (tries: number) => number): ReturnType<typeof createRealtimeHub> {
        return createRealtimeHub({
            client,
            tenantId: tenant,
            personAliasGuid: alias,
            rejoinAfterMs,
            onChannelEvent: () => undefined,
            onPersonalEvent: () => undefined,
            onJoined: () => undefined,
            onStatus: () => undefined
        });
    }

    test("the hub sets the rejoin wait on the personal and open topics before each subscribes", async () => {
        const f = fakeClient();
        const spread = realtimeOptions(limits, () => 0.5).rejoinAfterMs;
        const hub = hubSpread(f.client, spread);

        await hub.start();
        hub.openChannel(channelOne);

        expect(f.channels.map(c => c.timerCalcAtSubscribe)).toEqual([spread, spread]);
    });

    test("the first join at page load is immediate: each topic subscribes the moment it is asked for", async () => {
        jest.useFakeTimers();
        try {
            const f = fakeClient();
            const hub = hubSpread(f.client, realtimeOptions(limits, () => 0.5).rejoinAfterMs);

            await hub.start();
            expect(f.channels[0].status).not.toBeNull();

            hub.openChannel(channelOne);
            expect(f.channels[1].status).not.toBeNull();
        }
        finally {
            jest.useRealTimers();
        }
    });

    // The hub writes a channel's rejoinTimer.timerCalc; this holds the library to reading it, so a
    // library update that renames it fails here rather than in a fleet's outage.
    test("against the real client library, a channel's rejoin waits what its timerCalc says and the socket's first reconnect what the options say", () => {
        jest.useFakeTimers();
        try {
            const options = realtimeOptions(limits, () => 0.5);
            const client = new RealtimeClient("ws://127.0.0.1:9/realtime/v1", { params: { apikey: "k" }, ...options });
            const channel = client.channel(personalTopic(tenant, alias), { config: { private: true } }) as unknown as RealtimeChannelLike & { rejoinTimer: { scheduleTimeout: () => void, reset: () => void } };
            const timeouts = jest.spyOn(global, "setTimeout");

            channel.rejoinTimer.timerCalc = options.rejoinAfterMs;
            channel.rejoinTimer.scheduleTimeout();

            expect(timeouts).toHaveBeenLastCalledWith(expect.any(Function), 2000);
            expect(client.reconnectAfterMs(1)).toBe(2000);
            channel.rejoinTimer.reset();
            timeouts.mockRestore();
        }
        finally {
            jest.useRealTimers();
        }
    });
});

// A room past 100 members rings one bell its members join, beside the personal topic and the open
// room's. A bell is a nicety on top of the list read, never part of the connection's health.
describe("bells", () => {
    const bellIds = Array.from({ length: 45 }, (_, i) => `b${String(i).padStart(7, "0")}-0000-4000-8000-000000000000`);

    function hubBells(client: RealtimeClientLike, random = (): number => 0.5): { hub: ReturnType<typeof createRealtimeHub>, seen: string[], lost: () => number, rejoins: boolean[] } {
        const seen: string[] = [];
        const rejoins: boolean[] = [];
        let lost = 0;
        const hub = createRealtimeHub({
            client,
            tenantId: tenant,
            personAliasGuid: alias,
            random,
            onChannelEvent: () => undefined,
            onPersonalEvent: (event, payload) => seen.push(`personal ${event} ${JSON.stringify(payload)}`),
            onJoined: channelId => seen.push(`joined ${channelId}`),
            onStatus: error => seen.push(`status ${error ? error.code : "healthy"}`),
            onPersonalRejoined: isShown => rejoins.push(isShown === true),
            onBellLost: () => lost++
        });
        return { hub, seen, lost: () => lost, rejoins };
    }

    const bellsOf = (f: ReturnType<typeof fakeClient>): FakeChannel[] => f.channels.filter(c => c.topic.includes(":b:"));
    const bellOf = (f: ReturnType<typeof fakeClient>, channelId: string): FakeChannel => [...bellsOf(f)].reverse().find(c => c.topic === bellTopic(tenant, channelId))!;

    afterEach(() => {
        jest.useRealTimers();
    });

    test("join after the personal and open topics, most recent first, at most 40, each private", async () => {
        const f = fakeClient();
        const { hub } = hubBells(f.client);
        await hub.start();
        hub.openChannel(channelOne);

        hub.setBells(bellIds);
        expect(bellsOf(f)).toEqual([]);

        f.channels[0].status?.("SUBSCRIBED");
        expect(bellsOf(f)).toEqual([]);

        f.channels[1].status?.("SUBSCRIBED");
        expect(bellsOf(f).map(c => c.topic)).toEqual(bellIds.slice(0, 40).map(id => bellTopic(tenant, id)));
        expect(bellsOf(f).every(c => c.isPrivate)).toBe(true);
    });

    test("with no room open, join once the personal topic is joined", async () => {
        const f = fakeClient();
        const { hub } = hubBells(f.client);
        await hub.start();
        hub.setBells(bellIds.slice(0, 2));

        f.channels[0].status?.("SUBSCRIBED");

        expect(bellsOf(f)).toHaveLength(2);
    });

    test("a bell no longer listed is left, and one newly listed is joined", async () => {
        const f = fakeClient();
        const { hub } = hubBells(f.client);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.setBells(bellIds.slice(0, 2));

        hub.setBells(bellIds.slice(1, 3));

        expect(f.removed).toEqual([bellTopic(tenant, bellIds[0])]);
        expect(bellsOf(f).map(c => c.topic)).toEqual(bellIds.slice(0, 3).map(id => bellTopic(tenant, id)));
    });

    test("a ring reaches the shell as the person's own signal; a bell's other words do not", async () => {
        const f = fakeClient();
        const { hub, seen } = hubBells(f.client);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.setBells([bellIds[0]]);

        bellOf(f, bellIds[0]).handler?.({ event: "room.rang", payload: { channel_id: bellIds[0], newest_message_id: 5 } });
        bellOf(f, bellIds[0]).handler?.({ event: "channel.unread", payload: { channel_id: bellIds[0] } });

        expect(seen).toEqual([`personal room.rang {"channel_id":"${bellIds[0]}","newest_message_id":5}`]);
    });

    test("a bell's statuses never reach the connection's health", async () => {
        const f = fakeClient();
        const { hub, seen } = hubBells(f.client);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.setBells([bellIds[0]]);
        const bell = bellOf(f, bellIds[0]);

        bell.status?.("CHANNEL_ERROR");
        bell.status?.("TIMED_OUT");
        bell.status?.("SUBSCRIBED");

        expect(seen).toEqual([]);
    });

    test("a refused bell leaves with no status, asks no list read, and is not joined again", async () => {
        const f = fakeClient();
        const { hub, seen, lost } = hubBells(f.client);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.setBells([bellIds[0]]);

        bellOf(f, bellIds[0]).status?.("CHANNEL_ERROR", new Error("Unauthorized: You do not have permissions to read from this Channel topic: x"));
        hub.setBells([bellIds[0]]);

        expect(f.removed).toEqual([bellTopic(tenant, bellIds[0])]);
        expect(bellsOf(f)).toHaveLength(1);
        expect(seen).toEqual([]);
        expect(lost()).toBe(0);
    });

    test("a revoked bell leaves quietly and asks one list read", async () => {
        const f = fakeClient();
        const { hub, seen, lost } = hubBells(f.client);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.setBells([bellIds[0]]);
        const bell = bellOf(f, bellIds[0]);
        bell.status?.("SUBSCRIBED");

        bell.system?.({ status: "error", message: "You do not have permissions to read from this Channel topic: x" } as never);
        bell.status?.("CLOSED");

        expect(f.removed).toEqual([bellTopic(tenant, bellIds[0])]);
        expect(seen).toEqual([]);
        expect(lost()).toBe(1);
    });

    test("a bell Realtime closed leaves quietly and asks one list read", async () => {
        const f = fakeClient();
        const { hub, seen, lost } = hubBells(f.client);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.setBells([bellIds[0]]);
        const bell = bellOf(f, bellIds[0]);
        bell.status?.("SUBSCRIBED");

        bell.status?.("CLOSED");

        expect(f.removed).toEqual([bellTopic(tenant, bellIds[0])]);
        expect(seen).toEqual([]);
        expect(lost()).toBe(1);
    });

    test.each(["JoinsRateLimitReached: Too many joins per second", "SocketJoinRateLimitReached: Too many joins on this socket"])("a join refused for its rate (%s) is kept, and the library tries again after 30 to 60 seconds", async words => {
        const f = fakeClient();
        const { hub, seen } = hubBells(f.client, () => 0.5);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.setBells([bellIds[0]]);
        const bell = bellOf(f, bellIds[0]);

        bell.status?.("CHANNEL_ERROR", new Error(words));

        expect(f.removed).toEqual([]);
        expect(bell.rejoinTimer.timerCalc(1)).toBe(45000);
        expect(bell.rejoinTimer.timerCalc(5)).toBe(45000);
        expect(seen).toEqual([]);
    });

    // The library schedules a channel's retry from its own join error hook, which runs before the
    // hub hears the refusal's words, so the wait a bell's first retry takes is the one it held as it
    // subscribed. Driven through the real client library, with no network.
    test("against the real client library, a bell refused for the rate of joins first tries again after 30 to 60 seconds", async () => {
        jest.useFakeTimers();
        const f = fakeClient();
        const real = new RealtimeClient("ws://127.0.0.1:9/realtime/v1", { params: { apikey: "k" } });
        // as if the socket were open, so a subscribe opens no connection to the network
        (real as unknown as { isConnected: () => boolean }).isConnected = () => true;
        type RealChannel = RealtimeChannelLike & {
            joinPush: { matchReceive: (reply: { status: string, response: unknown }) => void, channel: { socket: { isConnected: () => boolean } } },
            rejoinTimer: { reset: () => void }
        };
        const realBells: RealChannel[] = [];
        const client: RealtimeClientLike = {
            ...f.client,
            channel: (topic, options) => {
                if (!topic.includes(":b:")) {
                    return f.client.channel(topic, options);
                }
                const channel = real.channel(topic, options) as unknown as RealChannel;
                realBells.push(channel);
                return channel;
            }
        };
        const hub = createRealtimeHub({
            client,
            tenantId: tenant,
            personAliasGuid: alias,
            rejoinAfterMs: realtimeOptions({ reconnect_base_ms: 1000, reconnect_cap_ms: 30000, rejoin_spread_ms: 4000 }, () => 0.5).rejoinAfterMs,
            random: () => 0.5,
            onChannelEvent: () => undefined,
            onPersonalEvent: () => undefined,
            onJoined: () => undefined,
            onStatus: () => undefined
        });
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.setBells([bellIds[0]]);
        const bell = realBells[0];
        const socket = bell.joinPush.channel.socket;
        const isSocketConnected = socket.isConnected;
        socket.isConnected = () => true;
        const timeouts = jest.spyOn(global, "setTimeout");

        bell.joinPush.matchReceive({ status: "error", response: { reason: "JoinsRateLimitReached: Too many joins per second" } });

        socket.isConnected = isSocketConnected;
        expect(timeouts.mock.calls.map(call => call[1])).toEqual([45000]);
        timeouts.mockRestore();
        bell.rejoinTimer.reset();
    });

    // A refusal in words the client does not know may be a blip, as an unreachable database's
    // answer is; a reconnect asks every refused bell again, so a blip does not silence a room for
    // the rest of a page left open all day.
    test("a bell refused in words it does not know is asked again once the personal topic rejoins", async () => {
        jest.useFakeTimers();
        const f = fakeClient();
        const { hub } = hubBells(f.client, () => 0.5);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.setBells([bellIds[0]]);
        bellOf(f, bellIds[0]).status?.("CHANNEL_ERROR", new Error("UnableToConnectToProject: database unavailable"));
        expect(f.removed).toEqual([bellTopic(tenant, bellIds[0])]);

        f.channels[0].status?.("CHANNEL_ERROR");
        f.channels[0].status?.("SUBSCRIBED");
        jest.advanceTimersByTime(120_000);

        expect(bellsOf(f).map(c => c.topic)).toEqual([bellTopic(tenant, bellIds[0]), bellTopic(tenant, bellIds[0])]);
    });

    // The library's bare "error" while the bells return, with the personal topic up and no drop to
    // follow: the next list read asks that room again, while a room refused for permission stays
    // refused while listed.
    test("a bell refused in words it does not know is asked again by the next list read, the socket staying up", async () => {
        const f = fakeClient();
        const { hub } = hubBells(f.client, () => 0.5);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.setBells([bellIds[0], bellIds[1]]);
        bellOf(f, bellIds[0]).status?.("CHANNEL_ERROR", new Error("error"));
        bellOf(f, bellIds[1]).status?.("CHANNEL_ERROR", new Error("Unauthorized: You do not have permissions to read from this Channel topic: x"));
        expect(f.removed.sort()).toEqual([bellTopic(tenant, bellIds[0]), bellTopic(tenant, bellIds[1])].sort());

        hub.setBells([bellIds[0], bellIds[1]]);

        expect(bellsOf(f).map(c => c.topic)).toEqual([bellTopic(tenant, bellIds[0]), bellTopic(tenant, bellIds[1]), bellTopic(tenant, bellIds[0])]);
    });

    // supabase-js rejoins every subscribed topic the moment its socket opens, so the bells are let
    // go when the personal topic drops and come back after it, spread over about a minute.
    test("are removed when the personal topic drops, so the library rejoins none, and come back one at a time after it rejoins", async () => {
        jest.useFakeTimers();
        const f = fakeClient();
        const { hub } = hubBells(f.client, () => 0.5);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.setBells(bellIds.slice(0, 3));
        expect(bellsOf(f)).toHaveLength(3);

        f.channels[0].status?.("CHANNEL_ERROR");
        expect(f.removed.sort()).toEqual(bellIds.slice(0, 3).map(id => bellTopic(tenant, id)).sort());

        f.channels[0].status?.("SUBSCRIBED");
        expect(bellsOf(f)).toHaveLength(3);

        // three bells over the minute: one each 20 seconds, on average, at a random point
        jest.advanceTimersByTime(19_999);
        expect(bellsOf(f)).toHaveLength(3);
        jest.advanceTimersByTime(1);
        expect(bellsOf(f)).toHaveLength(4);
        jest.advanceTimersByTime(20_000);
        expect(bellsOf(f)).toHaveLength(5);
        jest.advanceTimersByTime(20_000);
        expect(bellsOf(f).slice(3).map(c => c.topic)).toEqual(bellIds.slice(0, 3).map(id => bellTopic(tenant, id)));
        jest.advanceTimersByTime(120_000);
        expect(bellsOf(f)).toHaveLength(6);
    });

    test("the re-add pauses while the personal topic is not joined, and goes on once it is", async () => {
        jest.useFakeTimers();
        const f = fakeClient();
        const { hub } = hubBells(f.client, () => 0.5);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.setBells(bellIds.slice(0, 3));
        f.channels[0].status?.("CHANNEL_ERROR");
        f.channels[0].status?.("SUBSCRIBED");
        jest.advanceTimersByTime(20_000);
        expect(bellsOf(f)).toHaveLength(4);

        f.channels[0].status?.("TIMED_OUT");
        jest.advanceTimersByTime(300_000);
        expect(bellsOf(f)).toHaveLength(4);

        f.channels[0].status?.("SUBSCRIBED");
        jest.advanceTimersByTime(60_000);
        expect(bellsOf(f)).toHaveLength(7);
    });

    test("stop removes the bells with every other topic", async () => {
        const f = fakeClient();
        const { hub } = hubBells(f.client);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");
        hub.setBells(bellIds.slice(0, 2));

        await hub.stop();
        hub.setBells(bellIds.slice(0, 3));

        expect(f.removed.sort()).toEqual([personalTopic(tenant, alias), ...bellIds.slice(0, 2).map(id => bellTopic(tenant, id))].sort());
        expect(bellsOf(f)).toHaveLength(2);
    });
});

// A page shown again may hold a socket that died while hidden. One heartbeat proves it; a dead one
// is reconnected by the library, and the rejoin that follows reads the list at once, without the
// wait that spreads a fleet's rejoins, since only this page is coming back.
describe("the page shown again", () => {
    function shownPage(): { document: { visibilityState: string, addEventListener: (type: string, listener: () => void) => void, removeEventListener: (type: string, listener: () => void) => void }, window: { addEventListener: () => void, removeEventListener: () => void }, show: () => void, hide: () => void } {
        const listeners: Array<() => void> = [];
        const document = {
            visibilityState: "visible",
            addEventListener: (_type: string, listener: () => void) => void listeners.push(listener),
            removeEventListener: (_type: string, listener: () => void) => void listeners.splice(listeners.indexOf(listener), 1)
        };
        return {
            document,
            window: { addEventListener: () => undefined, removeEventListener: () => undefined },
            show: () => {
                document.visibilityState = "visible";
                listeners.forEach(l => l());
            },
            hide: () => {
                document.visibilityState = "hidden";
                listeners.forEach(l => l());
            }
        };
    }

    function hubShown(client: RealtimeClientLike, page: ReturnType<typeof shownPage>): { hub: ReturnType<typeof createRealtimeHub>, rejoins: boolean[] } {
        const rejoins: boolean[] = [];
        const hub = createRealtimeHub({
            client,
            tenantId: tenant,
            personAliasGuid: alias,
            page,
            onChannelEvent: () => undefined,
            onPersonalEvent: () => undefined,
            onJoined: () => undefined,
            onStatus: () => undefined,
            onPersonalRejoined: isShown => rejoins.push(isShown === true)
        });
        return { hub, rejoins };
    }

    test("sends one heartbeat when shown, none when hidden", async () => {
        const f = fakeClient();
        const p = shownPage();
        const { hub } = hubShown(f.client, p);
        await hub.start();

        p.hide();
        expect(f.heartbeats()).toBe(0);

        p.show();
        expect(f.heartbeats()).toBe(1);
    });

    test("a dead socket's rejoin after the page is shown reads at once", async () => {
        const f = fakeClient();
        const p = shownPage();
        const { hub, rejoins } = hubShown(f.client, p);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");

        p.hide();
        p.show();
        f.client.realtime.heartbeat?.("timeout");
        f.channels[0].status?.("CHANNEL_ERROR");
        f.channels[0].status?.("SUBSCRIBED");

        expect(rejoins).toEqual([true]);
    });

    test("a heartbeat answered ends the proof, so a later drop's rejoin waits as any other does", async () => {
        const f = fakeClient();
        const p = shownPage();
        const { hub, rejoins } = hubShown(f.client, p);
        await hub.start();
        f.channels[0].status?.("SUBSCRIBED");

        p.show();
        f.client.realtime.heartbeat?.("ok");
        f.channels[0].status?.("CHANNEL_ERROR");
        f.channels[0].status?.("SUBSCRIBED");

        expect(rejoins).toEqual([false]);
    });

    test("stop takes the listener off", async () => {
        const f = fakeClient();
        const p = shownPage();
        const { hub } = hubShown(f.client, p);
        await hub.start();

        await hub.stop();
        p.show();

        expect(f.heartbeats()).toBe(0);
    });
});
