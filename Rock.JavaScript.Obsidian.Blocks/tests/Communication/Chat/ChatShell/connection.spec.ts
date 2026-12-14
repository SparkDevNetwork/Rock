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
// The connection owner: the one place that decides whether chat can reach its server. A failure
// that may be the connection starts its check, one sidebar read; a blip the check heals shows
// nothing. A failed check turns the whole chat's state on, offline or trouble on our side by one
// probe of the church's own Rock, and the owner then tries again on the session's wait until any
// read is answered. While only the live connection is down, a shown page polls.
import { Connection, ConnectionDependencies, createConnection } from "../../../../src/Communication/Chat/ChatShell/connection.partial";
import { ChatError } from "../../../../src/Communication/Chat/ChatShell/types.partial";

type Deferred<T> = { promise: Promise<T>, resolve: (value: T) => void };

function deferred<T>(): Deferred<T> {
    let resolve = (_value: T): void => undefined;
    const promise = new Promise<T>(r => resolve = r);
    return { promise, resolve };
}

async function settle(): Promise<void> {
    for (let i = 0; i < 10; i++) {
        await Promise.resolve();
    }
}

const transport: ChatError = { code: "rpc.transport", severity: "failed" };

/** An owner over fakes the test drives: checks and probes answer as told, the wait runs by hand. */
function owner(overrides: Partial<ConnectionDependencies> = {}): {
    connection: Connection,
    checks: Array<Deferred<boolean>>,
    probes: Array<Deferred<boolean>>,
    waits: Array<() => void>,
    calls: string[],
    flags: { offline: boolean, loaded: boolean, owes: boolean, shown: boolean, floorHolds: boolean }
} {
    const checks: Array<Deferred<boolean>> = [];
    const probes: Array<Deferred<boolean>> = [];
    const waits: Array<() => void> = [];
    const calls: string[] = [];
    const flags = { offline: false, loaded: true, owes: false, shown: true, floorHolds: false };

    const connection = createConnection({
        check: () => {
            calls.push("check");
            const d = deferred<boolean>();
            checks.push(d);
            return d.promise;
        },
        loadFirst: () => {
            calls.push("loadFirst");
            const d = deferred<boolean>();
            checks.push(d);
            return d.promise;
        },
        probe: () => {
            calls.push("probe");
            const d = deferred<boolean>();
            probes.push(d);
            return d.promise;
        },
        isBrowserOffline: () => flags.offline,
        isAnswered: () => flags.loaded,
        isShown: () => flags.shown,
        session: {
            retryOn: run => {
                calls.push("wait");
                waits.push(run);
            },
            tryNow: () => {
                calls.push("tryNow");
                if (flags.floorHolds || waits.length === 0) {
                    return false;
                }
                waits.shift()!();
                return true;
            },
            trySoon: () => {
                calls.push("trySoon");
            },
            succeeded: () => {
                calls.push("succeeded");
            },
            owesRefresh: () => flags.owes,
            refresh: async () => {
                calls.push("refresh");
                return true;
            }
        },
        onRecovered: () => {
            calls.push("recovered");
        },
        pollRoom: () => {
            calls.push("pollRoom");
        },
        pollSidebar: () => {
            calls.push("pollSidebar");
        },
        random: () => 0.5,
        ...overrides
    });

    return { connection, checks, probes, waits, calls, flags };
}

/** Turns the state on: a failure, a failed check, then the probe's answer. */
async function turnOn(o: ReturnType<typeof owner>, isRockReached: boolean): Promise<void> {
    o.connection.note(transport);
    o.checks[o.checks.length - 1].resolve(false);
    await settle();
    o.probes[o.probes.length - 1].resolve(isRockReached);
    await settle();
}

describe("the connection owner decides", () => {
    test("a failure that may be the connection, whose check is answered, shows nothing", async () => {
        const o = owner();

        o.connection.note(transport);
        o.checks[0].resolve(true);
        o.probes[0].resolve(true);
        await settle();

        expect(o.connection.state.cause).toBe("ok");
        expect(o.calls).toEqual(["check", "probe"]);
    });

    // The probe is asked beside the check, so when the check fails the cause is already known: the
    // state never begins with its cause still ok while places speak for themselves.
    test("the probe is asked beside the check, so a failed check turns the state on with its cause at once", async () => {
        const o = owner();

        o.connection.note(transport);
        expect(o.probes).toHaveLength(1);
        o.probes[0].resolve(true);
        await settle();
        expect(o.connection.state.cause).toBe("ok");

        o.checks[0].resolve(false);
        await settle();
        expect(o.connection.state.cause).toBe("ourSide");
    });

    test("a failed check with Rock answering the probe is trouble on our side", async () => {
        const o = owner();

        await turnOn(o, true);

        expect(o.connection.state.cause).toBe("ourSide");
        expect(o.calls).toEqual(["check", "probe", "wait"]);
    });

    test("a failed check with nothing answering the probe is offline", async () => {
        const o = owner();

        await turnOn(o, false);

        expect(o.connection.state.cause).toBe("offline");
    });

    test("the browser saying it is offline turns the state on at once, with no check or probe", () => {
        const o = owner();

        o.connection.wentOffline();

        expect(o.connection.state.cause).toBe("offline");
        expect(o.calls).toEqual(["wait"]);
    });

    test.each<ChatError>([
        { code: "rpc.given_up", severity: "failed" },
        { code: "authz.not_member", severity: "permission" },
        { code: "rpc.read_only", severity: "failed" },
        { code: "auth.expired", severity: "session" }
    ])("$code is the place's own and starts nothing", error => {
        const o = owner();

        o.connection.note(error);

        expect(o.calls).toEqual([]);
    });

    test("one check is out at a time, however many failures arrive while it is", async () => {
        const o = owner();

        o.connection.note(transport);
        o.connection.note({ code: "rpc.timeout", severity: "failed" });
        o.connection.note({ code: "rpc.server_error", severity: "failed" });

        expect(o.checks).toHaveLength(1);
    });
});

describe("the owner's tries", () => {
    test("each try is one check on the session's wait, handed back to the wait while it fails", async () => {
        const o = owner();
        await turnOn(o, true);

        o.waits.shift()!();
        expect(o.connection.state.isTrying).toBe(true);
        o.checks[1].resolve(false);
        await settle();

        expect(o.connection.state.isTrying).toBe(false);
        expect(o.connection.state.cause).toBe("ourSide");
        expect(o.waits).toHaveLength(1);
        // the probe is asked once per outage, not on every try
        expect(o.probes).toHaveLength(1);
    });

    test("a failure while the state shows starts no check of its own", async () => {
        const o = owner();
        await turnOn(o, true);

        o.connection.note(transport);

        expect(o.checks).toHaveLength(1);
    });

    test("once a refresh is owed, the try is the token refresh and then the check", async () => {
        const o = owner();
        await turnOn(o, true);
        o.flags.owes = true;

        o.waits.shift()!();
        await settle();

        expect(o.calls.slice(-2)).toEqual(["refresh", "check"]);
    });

    test("a try that is answered ends the state, starts the backoff over and recovers once", async () => {
        const o = owner();
        await turnOn(o, false);

        o.waits.shift()!();
        o.checks[1].resolve(true);
        await settle();

        expect(o.connection.state.cause).toBe("ok");
        expect(o.calls.filter(c => c === "succeeded")).toHaveLength(1);
        expect(o.calls.filter(c => c === "recovered")).toHaveLength(1);
    });

    // Only the owner's own check ends an outage: a light call answering in a partial outage says
    // nothing of the read that failed, so it brings the try forward and the try decides.
    test("a read answered while the state shows brings the owner's try forward, and only that try's check ends the state", async () => {
        const o = owner();
        await turnOn(o, true);
        o.calls.length = 0;

        o.connection.answered();

        expect(o.connection.state.cause).toBe("ourSide");
        expect(o.calls).toEqual(["tryNow", "check"]);
        o.checks[1].resolve(true);
        await settle();
        expect(o.connection.state.cause).toBe("ok");
        expect(o.calls.filter(c => c === "recovered")).toHaveLength(1);
    });

    // A read asked before the browser said it went offline speaks for a network that is gone: its
    // answer never closes the state, so no "Chat is back online." shows over the offline strip.
    test("a try out when the browser goes offline, answered after, keeps the state and hands the try back", async () => {
        const o = owner();
        await turnOn(o, true);
        o.waits.shift()!();

        o.connection.wentOffline();
        o.checks[o.checks.length - 1].resolve(true);
        await settle();

        expect(o.connection.state.cause).toBe("offline");
        expect(o.calls).not.toContain("recovered");
        expect(o.waits).toHaveLength(1);
    });

    test("Try again tries now, unless the platform's Retry-After still holds", async () => {
        const o = owner();
        await turnOn(o, true);

        o.flags.floorHolds = true;
        o.connection.retry();
        expect(o.checks).toHaveLength(1);

        o.flags.floorHolds = false;
        o.connection.retry();
        expect(o.checks).toHaveLength(2);
    });

    // A check a failure started is out when the browser says it went offline: the wait's try finds
    // it out and steps aside, so the check, once it settles, hands the try back to the wait.
    test("a try that ends while a failure's check is out is handed back to the wait when that check settles, and Try again runs it", async () => {
        const o = owner();
        o.connection.note(transport);
        o.connection.wentOffline();

        o.waits.shift()!();
        o.checks[0].resolve(false);
        await settle();
        expect(o.waits).toHaveLength(1);

        o.connection.retry();
        expect(o.checks).toHaveLength(2);
    });

    test("the network back while offline brings the try forward, and that try asks the probe beside its check", async () => {
        const o = owner();
        o.connection.wentOffline();

        o.connection.cameOnline();
        expect(o.calls).toEqual(["wait", "trySoon"]);

        o.waits.shift()!();
        expect(o.calls).toEqual(["wait", "trySoon", "check", "probe"]);
    });

    // Rock answering says the network is back, not that chat is: until the try decides, the state
    // keeps its offline words, so a return never flashes "It's not your connection".
    test("coming back keeps the offline words until the try decides, and a try that passes closes the state without a word of our side", async () => {
        const o = owner();
        o.connection.wentOffline();

        o.connection.cameOnline();
        o.probes.forEach(p => p.resolve(true));
        await settle();
        expect(o.connection.state.cause).toBe("offline");

        o.waits.shift()!();
        o.probes.forEach(p => p.resolve(true));
        o.checks[o.checks.length - 1].resolve(true);
        await settle();
        expect(o.connection.state.cause).toBe("ok");
    });

    test("a try after coming back that fails tells the cause again by its probe, and the tries after it ask none", async () => {
        const o = owner();
        o.connection.wentOffline();
        o.connection.cameOnline();

        o.waits.shift()!();
        o.probes[o.probes.length - 1].resolve(true);
        o.checks[o.checks.length - 1].resolve(false);
        await settle();
        expect(o.connection.state.cause).toBe("ourSide");

        const asked = o.probes.length;
        o.waits.shift()!();
        o.checks[o.checks.length - 1].resolve(false);
        await settle();
        expect(o.probes).toHaveLength(asked);
    });
});

describe("the first load", () => {
    beforeEach(() => {
        jest.useFakeTimers({ now: 0 });
    });

    afterEach(() => {
        jest.useRealTimers();
    });

    test("one failed try of the start shows nothing; the second shows the state, centred", async () => {
        const o = owner();
        o.flags.loaded = false;
        o.connection.starting();

        o.connection.startFailed();
        expect(o.connection.state.cause).toBe("ok");
        o.connection.startFailed();
        o.probes[0].resolve(true);
        await settle();

        expect(o.connection.state.cause).toBe("ourSide");
        expect(o.connection.state.isFirstLoad).toBe(true);
    });

    test("a start unanswered for 10 seconds shows the state", async () => {
        const o = owner();
        o.flags.loaded = false;
        o.connection.starting();

        await jest.advanceTimersByTimeAsync(9_999);
        expect(o.probes).toHaveLength(0);
        await jest.advanceTimersByTimeAsync(1);
        o.probes[0].resolve(false);
        await settle();

        expect(o.connection.state.cause).toBe("offline");
    });

    test("Try again on the first load asks the start's wait to try now", async () => {
        const o = owner();
        o.flags.loaded = false;
        o.connection.starting();
        o.connection.startFailed();
        o.connection.startFailed();

        o.connection.retry();

        expect(o.calls).toContain("tryNow");
    });

    test("a start that signs in ends the state without saying chat is back", async () => {
        const o = owner();
        o.flags.loaded = false;
        o.connection.starting();
        o.connection.startFailed();
        o.connection.startFailed();
        o.probes[0].resolve(true);
        await settle();

        o.connection.started();

        expect(o.connection.state.cause).toBe("ok");
        expect(o.calls).not.toContain("recovered");

        // the first read then lands in time, so the 10 s mark shows nothing
        o.flags.loaded = true;
        await jest.advanceTimersByTimeAsync(10_000);
        expect(o.connection.state.cause).toBe("ok");
        expect(o.probes).toHaveLength(1);
    });

    test("a first read still unanswered 10 seconds after the start shows the state, and the owner's tries take over", async () => {
        const o = owner();
        o.flags.loaded = false;
        o.connection.starting();
        o.connection.started();

        await jest.advanceTimersByTimeAsync(10_000);
        o.probes[0].resolve(true);
        await settle();

        expect(o.connection.state.cause).toBe("ourSide");
        expect(o.connection.state.isFirstLoad).toBe(true);
        expect(o.waits).toHaveLength(1);
    });

    // The first load is the sidebar's, read from its owner. Every try is the owner's check, a sidebar
    // read, and every recovery reads the chat again, whose sidebar step is that read and whose room
    // step opens the room chosen; only the page load's own start skips it, as the page load follows.
    test("an outage on the first load recovers by the owner's check and reads the chat again", async () => {
        const o = owner();
        o.flags.loaded = false;
        o.connection.starting();
        o.connection.started();
        await jest.advanceTimersByTimeAsync(10_000);
        o.probes[0].resolve(true);
        await settle();
        o.calls.length = 0;

        o.waits.shift()!();
        o.checks[o.checks.length - 1].resolve(true);
        await settle();

        expect(o.calls).toEqual(["check", "succeeded", "recovered"]);
        expect(o.connection.state).toEqual({ cause: "ok", isFirstLoad: false, isTrying: false });
    });

    // A room's answer never counts for the first load, which is the sidebar's: it brings the try
    // forward, the centred state stays until the check answers, and the recovery reads the chat once.
    test("a room answered during an outage on the first load keeps the centred state, its try the check, recovering once", async () => {
        const o = owner();
        o.flags.loaded = false;
        o.connection.starting();
        o.connection.started();
        await jest.advanceTimersByTimeAsync(10_000);
        o.probes[0].resolve(true);
        await settle();
        o.calls.length = 0;

        o.connection.answered();
        o.connection.answered();
        await settle();

        expect(o.connection.state.isFirstLoad).toBe(true);
        expect(o.connection.state.cause).not.toBe("ok");

        o.checks[o.checks.length - 1].resolve(true);
        await settle();

        expect(o.calls).toEqual(["tryNow", "check", "succeeded", "recovered"]);
    });

    test("the try's own read answering first ends the state once, reading what is on screen again once", async () => {
        const o = owner();
        await turnOn(o, true);
        o.waits.shift()!();
        o.calls.length = 0;

        o.connection.answered();
        o.checks[o.checks.length - 1].resolve(true);
        await settle();

        expect(o.calls).toEqual(["succeeded", "recovered"]);
    });

    test("an outage once chat has drawn recovers by its check and reads what is on screen again", async () => {
        const o = owner();
        await turnOn(o, true);
        o.calls.length = 0;

        o.waits.shift()!();
        o.checks[o.checks.length - 1].resolve(true);
        await settle();

        expect(o.calls).toEqual(["check", "succeeded", "recovered"]);
    });
});

describe("a stopped owner", () => {
    // A stopped shell reads nothing more: a late answer, or a try already out, lands nowhere.
    test("an answer arriving after the stop recovers nothing and reads nothing", async () => {
        const o = owner();
        await turnOn(o, true);
        o.calls.length = 0;

        o.connection.stop();
        o.connection.answered();

        expect(o.calls).toEqual([]);
        expect(o.connection.state.cause).toBe("ourSide");
    });

    test("a try answered after the stop recovers nothing and reads nothing", async () => {
        const o = owner();
        await turnOn(o, true);
        o.waits.shift()!();
        o.calls.length = 0;

        o.connection.stop();
        o.checks[o.checks.length - 1].resolve(true);
        await settle();

        expect(o.calls).toEqual([]);
    });
});

describe("the poll while only the live connection is down", () => {
    beforeEach(() => {
        jest.useFakeTimers({ now: 0 });
    });

    afterEach(() => {
        jest.useRealTimers();
    });

    test("a shown page first reads at a random point in 20 to 35 seconds, then the room every 12 to 15 and the list every 48 to 60", async () => {
        const o = owner();

        o.connection.liveDown();
        await jest.advanceTimersByTimeAsync(27_499);
        expect(o.calls).toEqual([]);
        await jest.advanceTimersByTimeAsync(1);
        expect(o.calls).toEqual(["pollRoom", "pollSidebar"]);

        await jest.advanceTimersByTimeAsync(13_500);
        expect(o.calls.filter(c => c === "pollRoom")).toHaveLength(2);
        await jest.advanceTimersByTimeAsync(54_000 - 13_500);
        expect(o.calls.filter(c => c === "pollSidebar")).toHaveLength(2);
    });

    test("the next join stops the poll", async () => {
        const o = owner();

        o.connection.liveDown();
        o.connection.liveUp();
        await jest.advanceTimersByTimeAsync(120_000);

        expect(o.calls).toEqual([]);
        expect(jest.getTimerCount()).toBe(0);
    });

    test("a hidden page reads nothing", async () => {
        const o = owner();
        o.flags.shown = false;

        o.connection.liveDown();
        await jest.advanceTimersByTimeAsync(120_000);

        expect(o.calls).toEqual([]);
    });

    test("while the whole chat's state shows, the owner's tries read, not the poll", async () => {
        const o = owner();
        o.connection.wentOffline();
        o.calls.length = 0;

        o.connection.liveDown();
        await jest.advanceTimersByTimeAsync(120_000);

        expect(o.calls).toEqual([]);
    });
});
