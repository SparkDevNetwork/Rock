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
// Forwarding a message: the dialog's state, from the message asked about to the sends, one ordinary
// send per conversation chosen, a person's direct message reached first, and one toast for the
// whole forward with one more for each refusal.
import { createForwards, ForwardDependencies, forwardMax } from "../../../../../src/Communication/Chat/ChatShell/composables/useForward.partial";
import { ActionNotice } from "../../../../../src/Communication/Chat/ChatShell/composables/useMessageActions.partial";
import { QuoteCrossing } from "../../../../../src/Communication/Chat/ChatShell/composables/useSend.partial";
import { MessageRevisions } from "../../../../../src/Communication/Chat/ChatShell/revisions.partial";
import { platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { PersonRow, RoomPick, SidebarRow, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

const prayer = "c0000001-0000-4000-8000-000000000000";
const elders = "c0000002-0000-4000-8000-000000000000";
const facilities = "c0000003-0000-4000-8000-000000000000";
const deckerDm = "c0000004-0000-4000-8000-000000000000";
const peggyDm = "c0000005-0000-4000-8000-000000000000";
const linda = "a0000002-0000-4000-8000-000000000000";

const source: TimelineMessage = {
    id: 40,
    person_alias_guid: linda,
    sender_nick_name: "Linda",
    sender_last_name: "Hayes",
    sender_avatar_url: null,
    message_type: "text",
    body: "Pray for the Hendersons",
    created_at: "2026-12-07T09:00:00Z"
} as TimelineMessage;

function person(nick: string, last: string, n: number): PersonRow {
    return { person_alias_guid: `a000001${n}-0000-4000-8000-000000000000`, nick_name: nick, last_name: last, avatar_url: null };
}

const peggy = person("Peggy", "Carter", 1);
const ted = person("Ted", "Decker", 2);
const pete = person("Pete", "Foster", 4);
const petesGroup = "c0000007-0000-4000-8000-000000000000";

function row(channelId: string, name: string, extra: Partial<SidebarRow> = {}): SidebarRow {
    return { channel_id: channelId, name, title: name, icon_url: null, is_public: true, is_member: true, room_kind: "channel", dm_other_count: null, ...extra } as SidebarRow;
}

// The sidebar's rows: three channels the reader is in and one they are not, then a direct message
// with Ted and a group with Pete and Ted, each titled by its people as the sidebar titles it.
const rows: SidebarRow[] = [
    row(prayer, "Prayer Requests"),
    row(elders, "Elders", { is_public: false }),
    row(facilities, "Facilities"),
    row("c0000006-0000-4000-8000-000000000000", "Youth", { is_member: false }),
    row(deckerDm, "Ted Decker", { name: null, room_kind: "person", is_public: false, dm_people: [ted], dm_other_count: 1 }),
    row(petesGroup, "Pete Foster and Ted Decker", { name: null, room_kind: "group", is_public: false, dm_people: [pete, ted], dm_other_count: 2 })
];

/** A sidebar row as the dialog offers and chooses it: named and drawn as the row is. */
const pick = (channelId: string): RoomPick => {
    const found = rows.find(r => r.channel_id === channelId) as SidebarRow;
    return {
        channel_id: found.channel_id,
        name: found.title,
        room_kind: found.room_kind,
        is_public: found.is_public,
        icon_url: null,
        dm_people: found.dm_people ?? null,
        dm_names: found.dm_names ?? null,
        dm_other_count: found.dm_other_count
    };
};

type Sent = { channelId: string, note: string, sourceId: number, crossing: QuoteCrossing, key?: string };

function setup(overrides: Partial<ForwardDependencies> = {}): { forwards: ReturnType<typeof createForwards>, sent: Sent[], notices: ActionNotice[], calls: string[], discarded: string[] } {
    const sent: Sent[] = [];
    const discarded: string[] = [];
    const notices: ActionNotice[] = [];
    const calls: string[] = [];
    const forwards = createForwards({
        mask: platformMask,
        revisions: new MessageRevisions(),
        searchPeople: async query => {
            calls.push(`search ${query}`);
            return { ok: true, people: [peggy, ted] };
        },
        rooms: () => rows,
        rowOf: channelId => rows.find(row => row.channel_id === channelId),
        reach: async target => {
            calls.push(`reach ${target.nick_name}`);
            return { ok: true, channelId: target.person_alias_guid === ted.person_alias_guid ? deckerDm : peggyDm };
        },
        send: async (channelId, note, message, crossing, key?: string) => {
            sent.push({ channelId, note, sourceId: message.id, crossing, ...(key ? { key } : {}) });
            return { ok: true };
        },
        discard: key => discarded.push(key),
        notify: notice => notices.push(notice),
        noteLimit: () => 2000,
        isConnectionDown: () => false,
        searchPause: 0,
        ...overrides
    });
    return { forwards, sent, notices, calls, discarded };
}

async function settle(): Promise<void> {
    for (let i = 0; i < 10; i++) {
        await new Promise(resolve => setTimeout(resolve, 0));
    }
}

// The dialog closes as the original's room is lost to the person. Only a note in no conversation is
// theirs to be given back: one a send took stands in its conversation, sent or with its Try again.
describe("the note when the original's room is lost", () => {
    test.each<[string, string, (forwards: ReturnType<typeof createForwards>) => unknown, string[]]>([
        ["not sent yet", "For your list", () => undefined, ["For your list"]],
        ["while a direct message is being started for it", "For your list", forwards => {
            forwards.choose(peggy);
            void forwards.confirm();
        }, ["For your list"]],
        ["on its way to a conversation", "For your list", forwards => {
            forwards.chooseRoom(pick(facilities));
            void forwards.confirm();
        }, []],
        ["left blank", "  ", () => undefined, []]
    ])("%s", async (_when, note, act, back) => {
        const revisions = new MessageRevisions();
        const { forwards } = setup({ revisions, reach: () => new Promise(() => undefined), send: () => new Promise(() => undefined) });
        forwards.ask(prayer, source);
        forwards.state.note = note;
        act(forwards);
        await settle();

        revisions.lose(prayer, true);

        expect(forwards.state).toMatchObject({ message: null, note: "", notesBack: back });
    });
});

describe("the forward dialog's state", () => {
    test("opens on the message asked about from its room, and closes empty", () => {
        const { forwards } = setup();

        forwards.ask(prayer, source);
        expect(forwards.state.message).toEqual(source);
        expect(forwards.noteLimit()).toBe(2000);

        forwards.chooseRoom(pick(facilities));
        forwards.state.note = "For your list";
        forwards.close();

        expect(forwards.state).toEqual(expect.objectContaining({ message: null, chosen: [], chosenRooms: [], query: "", note: "", isSending: false }));
    });

    // Every conversation the reader is in, found by the sidebar's own search over the names its rows
    // are drawn under, channels first as the sidebar lists them; then the people the search found
    // with no direct message yet, since Ted's is offered as his conversation.
    test("offers every conversation the reader is in whose name matches what is typed, and the people found with none yet", async () => {
        const { forwards, calls } = setup();
        forwards.ask(prayer, source);

        expect(forwards.roomResults()).toEqual([]);
        forwards.setQuery("e");
        await settle();

        expect(forwards.roomResults()).toEqual([pick(prayer), pick(elders), pick(facilities), pick(deckerDm), pick(petesGroup)]);
        expect(forwards.results()).toEqual([peggy]);
        expect(calls).toEqual(["search e"]);

        forwards.chooseRoom(pick(elders));
        forwards.chooseRoom(pick(petesGroup));
        forwards.setQuery("e");
        await settle();
        expect(forwards.roomResults().map(room => room.name)).toEqual(["Prayer Requests", "Facilities", "Ted Decker"]);
    });

    // The search finds people by more than the words a row is titled with, so someone it found whose
    // direct message the reader has is offered as that conversation, never as a second way to it.
    test("a person the search finds whose direct message the reader has is offered as that conversation", async () => {
        const { forwards } = setup({ searchPeople: async () => ({ ok: true, people: [ted, peggy] }) });
        forwards.ask(prayer, source);

        forwards.setQuery("Theo");
        await settle();

        expect(forwards.roomResults()).toEqual([pick(deckerDm)]);
        expect(forwards.results()).toEqual([peggy]);

        forwards.chooseRoom(pick(deckerDm));
        forwards.setQuery("Theo");
        await settle();
        expect(forwards.roomResults()).toEqual([]);
        expect(forwards.results()).toEqual([peggy]);
    });

    // The sidebar's rows change with every message anywhere. What To offers changes only as the
    // person types or is answered, or a message landing would hand Enter another conversation.
    test("what is offered stays as it was, in its order, while messages land, and is worked out again for the next letter", async () => {
        let sidebar = rows;
        const { forwards } = setup({ rooms: () => sidebar });
        forwards.ask(prayer, source);
        forwards.setQuery("e");
        await settle();
        const people = forwards.results();
        const rooms = forwards.roomResults();
        const names = rooms.map(room => room.name);

        sidebar = [...rows].reverse();

        expect(forwards.results()).toBe(people);
        expect(forwards.roomResults()).toBe(rooms);
        expect(forwards.roomResults().map(room => room.name)).toEqual(names);

        forwards.setQuery("el");
        expect(forwards.roomResults().map(room => room.name)).toEqual(["Elders"]);
    });

    // An answer to other words finds no one for these.
    test("a direct message found for the last words is not offered for the next until they are answered", async () => {
        const { forwards } = setup({ searchPeople: async query => query === "Theo" ? { ok: true, people: [ted] } : { ok: false, error: { code: "rpc.transport", severity: "failed" } } });
        forwards.ask(prayer, source);
        forwards.setQuery("Theo");
        await settle();
        expect(forwards.roomResults()).toEqual([pick(deckerDm)]);

        forwards.setQuery("Cindy");
        expect(forwards.roomResults()).toEqual([]);
        await settle();
        expect(forwards.roomResults()).toEqual([]);
    });

    test("a person's own direct message comes before the groups they are in, wherever the sidebar has them", async () => {
        const { forwards } = setup({ rooms: () => [...rows].reverse(), searchPeople: async () => ({ ok: true, people: [ted] }) });
        forwards.ask(prayer, source);

        forwards.setQuery("Ted");
        await settle();

        expect(forwards.roomResults().map(room => room.name)).toEqual(["Ted Decker", "Pete Foster and Ted Decker"]);
    });

    test("a direct message and a group chosen are each sent to once, in their own room", async () => {
        const { forwards, sent, calls } = setup();
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(deckerDm));
        forwards.chooseRoom(pick(petesGroup));

        await forwards.confirm();

        expect(calls).toEqual([]);
        expect(sent.map(s => s.channelId)).toEqual([deckerDm, petesGroup]);
    });

    // As New message's To does: what was typed found the one chosen, so the next name starts fresh,
    // never "Ted DePeggy", whether the pick came by keyboard or by a click.
    test.each([
        ["a person", (forwards: ReturnType<typeof createForwards>): void => forwards.choose(ted)],
        ["a channel", (forwards: ReturnType<typeof createForwards>): void => forwards.chooseRoom(pick(elders))]
    ])("choosing %s clears what was typed and its search", async (_kind, choose) => {
        const { forwards, calls } = setup();
        forwards.ask(prayer, source);
        forwards.setQuery("e");
        await settle();
        expect(forwards.results()).toEqual([peggy]);

        choose(forwards);

        expect(forwards.state.query).toBe("");
        expect(forwards.results()).toBeNull();
        expect(forwards.roomResults()).toEqual([]);
        await settle();
        expect(calls).toEqual(["search e"]);
    });

    test("a choice past the cap leaves what was typed, since nothing was chosen", async () => {
        const { forwards } = setup();
        forwards.ask(prayer, source);
        [prayer, elders, facilities].forEach(id => forwards.chooseRoom(pick(id)));
        forwards.choose(peggy);
        forwards.choose(ted);
        forwards.setQuery("Lee");

        forwards.choose(person("Lee", "Park", 3));

        expect(forwards.state.query).toBe("Lee");
    });

    // The dialog decides whether the whole chat's state speaks for a failed search, so it is handed
    // the failure itself, not words; Try again, or the dialog on chat's return, asks again.
    test("hands over a failed people search as its failure, and asks again on retry", async () => {
        const failure = { code: "rpc.transport", severity: "failed" } as const;
        let isFailing = true;
        const { forwards, calls } = setup({
            searchPeople: async query => {
                calls.push(`search ${query}`);
                return isFailing ? { ok: false, error: failure } : { ok: true, people: [peggy] };
            }
        });
        forwards.ask(prayer, source);
        forwards.setQuery("te");
        await settle();

        expect(forwards.searchFailure()).toEqual(failure);

        isFailing = false;
        forwards.retry();
        await settle();

        expect(calls).toEqual(["search te", "search te"]);
        expect(forwards.searchFailure()).toBeNull();
        expect(forwards.results()).toEqual([peggy]);
    });

    test("holds five conversations at most, people and channels together", () => {
        const { forwards } = setup();
        forwards.ask(prayer, source);

        forwards.chooseRoom(pick(prayer));
        forwards.chooseRoom(pick(elders));
        forwards.chooseRoom(pick(facilities));
        forwards.choose(peggy);
        forwards.choose(ted);
        forwards.choose(person("Lee", "Park", 3));

        expect(forwardMax).toBe(5);
        expect(forwards.state.chosenRooms.length + forwards.state.chosen.length).toBe(5);

        forwards.unchoose(peggy);
        forwards.unchooseRoom(pick(prayer));
        expect(forwards.state.chosen).toEqual([ted]);
        expect(forwards.state.chosenRooms.map(room => room.name)).toEqual(["Elders", "Facilities"]);
    });
});

describe("sending a forward", () => {
    test("sends once to each channel and to each person's direct message, the note and the original as its card, then says so once", async () => {
        const { forwards, sent, notices, calls } = setup();
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.choose(ted);
        forwards.choose(peggy);
        forwards.state.note = "For your list";

        await forwards.confirm();

        expect(calls).toEqual(["reach Ted", "reach Peggy"]);
        expect(sent.map(s => [s.channelId, s.note, s.sourceId, s.crossing.kind])).toEqual([
            [facilities, "For your list", 40, "forward"],
            [deckerDm, "For your list", 40, "forward"],
            [peggyDm, "For your list", 40, "forward"]
        ]);
        expect(sent[0].crossing.quoted).toEqual(expect.objectContaining({ id: 40, body: "Pray for the Hendersons", sender_nick_name: "Linda", kind: "forward", room_name: "Prayer Requests" }));
        expect(notices.map(notice => notice.text)).toEqual(["Forwarded to 3 conversations"]);
        expect(forwards.state.message).toBeNull();
    });

    // Naming a private group would tell a reader outside it that it exists.
    test("names the original's room only while it is a public channel", async () => {
        const { forwards, sent } = setup();
        forwards.ask(elders, source);
        forwards.chooseRoom(pick(facilities));

        await forwards.confirm();

        expect(sent[0].crossing.quoted.room_name).toBeNull();
    });

    // Notices keep one per code, so refusals told one by one would each replace the last: one notice
    // names every conversation refused and why, after what went.
    test("refusals are told in one notice naming each conversation and why, and the others stand", async () => {
        const { forwards, sent, notices } = setup({
            reach: async () => ({ ok: false, text: "Peggy isn't taking messages.", error: { code: "door.target_not_eligible", severity: "permission", text: "Peggy isn't taking messages." } }),
            send: async (channelId, note, message, crossing) => {
                sent.push({ channelId, note, sourceId: message.id, crossing });
                return channelId === facilities ? { ok: false, text: "Only leaders post here." } : { ok: true };
            }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.chooseRoom(pick(elders));
        forwards.choose(peggy);

        await forwards.confirm();

        expect(sent.map(s => s.channelId)).toEqual([facilities, elders]);
        expect(notices).toEqual([
            expect.objectContaining({ code: "forwarded", text: "Forwarded to 1 conversation" }),
            expect.objectContaining({ code: "forward-refused", text: "Couldn't forward to Facilities: Only leaders post here. Couldn't forward to Peggy Carter: Peggy isn't taking messages." })
        ]);
        expect(forwards.state.message).toBeNull();
    });

    test("conversations refused for the same reason are named together", async () => {
        const { forwards, notices } = setup({
            send: async channelId => channelId === deckerDm ? { ok: true } : { ok: false, text: "This message has a word that isn't allowed in chat." }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.chooseRoom(pick(elders));
        forwards.choose(ted);
        forwards.choose(peggy);

        await forwards.confirm();

        expect(notices.map(notice => notice.text)).toEqual([
            "Forwarded to 1 conversation",
            "Couldn't forward to Facilities, Elders and Peggy Carter: This message has a word that isn't allowed in chat."
        ]);
    });

    // The refusal notice is the person's only record of who did not get it, so it is a failure, which
    // stays until let go and is said at once; the notice of what went passes, as any done thing's.
    test("the refusal notice is a failure, and the notice of what went is not", async () => {
        const { forwards, notices } = setup({
            send: async channelId => channelId === facilities ? { ok: false, text: "Only leaders post here." } : { ok: true }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.chooseRoom(pick(elders));

        await forwards.confirm();

        expect(notices).toEqual([
            expect.objectContaining({ code: "forwarded" }),
            expect.objectContaining({ code: "forward-refused", tone: "failure" })
        ]);
        expect(notices[0]).not.toHaveProperty("tone");
    });

    // Nothing went, so closing would throw the person's note and choices away: the dialog stays as it
    // was, Forward ready again, and says why inside it, where a notice under its scrim would not be seen.
    test("when every conversation refuses, the dialog stays open with its note and choices, and says why in it", async () => {
        const { forwards, notices } = setup({
            send: async () => ({ ok: false, text: "This message has a word that isn't allowed in chat." })
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.choose(ted);
        forwards.state.note = "For your list";

        await forwards.confirm();

        expect(notices).toEqual([]);
        expect(forwards.state).toEqual(expect.objectContaining({
            message: source,
            note: "For your list",
            isSending: false,
            refusal: "Couldn't forward to Facilities and Ted Decker: This message has a word that isn't allowed in chat."
        }));
        expect(forwards.state.chosenRooms.map(room => room.name)).toEqual(["Facilities"]);
        expect(forwards.state.chosen).toEqual([ted]);
    });

    test.each([
        ["Forward is pressed again", (forwards: ReturnType<typeof createForwards>): void => void forwards.confirm()],
        ["a conversation is taken out", (forwards: ReturnType<typeof createForwards>): void => forwards.unchooseRoom(pick(facilities))],
        ["a person is taken out", (forwards: ReturnType<typeof createForwards>): void => forwards.unchoose(ted)],
        ["another conversation is chosen", (forwards: ReturnType<typeof createForwards>): void => forwards.chooseRoom(pick(elders))],
        ["another person is chosen", (forwards: ReturnType<typeof createForwards>): void => forwards.choose(peggy)],
        ["the dialog closes", (forwards: ReturnType<typeof createForwards>): void => forwards.close()]
    ])("the reason goes once %s", async (_change, change) => {
        const { forwards } = setup({ send: async () => ({ ok: false, text: "Only leaders post here." }) });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.choose(ted);
        await forwards.confirm();
        expect(forwards.state.refusal).not.toBeNull();

        change(forwards);

        expect(forwards.state.refusal).toBeNull();
    });

    test("is Forwarding while the sends are out, and asks nothing twice", async () => {
        let release!: () => void;
        const held = new Promise<void>(resolve => release = resolve);
        const { forwards, sent } = setup({
            send: async (channelId, note, message, crossing) => {
                await held;
                sent.push({ channelId, note, sourceId: message.id, crossing });
                return { ok: true };
            }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));

        const first = forwards.confirm();
        const second = forwards.confirm();
        expect(forwards.state.isSending).toBe(true);
        release();
        await Promise.all([first, second]);

        expect(sent).toHaveLength(1);
        expect(forwards.state.isSending).toBe(false);
    });

    // Nothing is queued or sent again while chat cannot reach its server: Forward waits as Send does,
    // on the one connection owner's state, and the dialog stays as it was.
    test("sends nothing while chat cannot reach its server, and keeps the dialog as it is", async () => {
        let isDown = true;
        const { forwards, sent, notices } = setup({ isConnectionDown: () => isDown });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.state.note = "For your list";

        await forwards.confirm();

        expect(sent).toEqual([]);
        expect(notices).toEqual([]);
        expect(forwards.state).toEqual(expect.objectContaining({ message: source, note: "For your list", isSending: false }));
        expect(forwards.state.chosenRooms.map(room => room.name)).toEqual(["Facilities"]);

        isDown = false;
        await forwards.confirm();
        expect(sent.map(s => s.channelId)).toEqual([facilities]);
    });

    test("sends nothing with no conversation chosen, and nothing once stopped", async () => {
        const { forwards, sent } = setup();
        forwards.ask(prayer, source);
        await forwards.confirm();

        forwards.chooseRoom(pick(facilities));
        forwards.stop();
        await forwards.confirm();

        expect(sent).toEqual([]);
    });

    // A refusal is the room's own answer, never the connection's, so its notice stays; it carries the
    // failure, as every failure notice does, for the one connection hold to decide on.
    test("a refusal's notice carries its failure", async () => {
        const blocked = { code: "authz.dm_unavailable", severity: "permission", text: "This person isn't available in chat." } as const;
        const { forwards, notices } = setup({
            send: async channelId => channelId === deckerDm ? { ok: false, text: blocked.text, error: blocked } : { ok: true }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.chooseRoom(pick(deckerDm));

        await forwards.confirm();

        expect(notices).toEqual([
            expect.objectContaining({ code: "forwarded", text: "Forwarded to 1 conversation" }),
            expect.objectContaining({ code: "forward-refused", text: "Couldn't forward to Ted Decker: This person isn't available in chat.", tone: "failure", error: blocked })
        ]);
        expect(forwards.state.message).toBeNull();
    });
});

// Chat can stop reaching its server partway through a forward to several conversations. Sending stops
// at the drop: what went stays sent, and the dialog stays open holding only the conversations that
// did not get it, with the note, so Forward, which waits while the connection state shows, sends the
// rest once chat is back. The open dialog is the record of who did not get it, so no failure notice
// says it again beside the connection's own state.
describe("a connection drop partway through a forward", () => {
    const offline = { code: "rpc.transport", severity: "failed" } as const;

    test("stops at the drop, keeping the dialog open with only the conversations not yet sent and the note", async () => {
        let isDown = false;
        const { forwards, sent, notices } = setup({
            isConnectionDown: () => isDown,
            send: async (channelId, note, message, crossing) => {
                sent.push({ channelId, note, sourceId: message.id, crossing });
                isDown = true;
                return { ok: true };
            }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.chooseRoom(pick(petesGroup));
        forwards.choose(peggy);
        forwards.state.note = "For your list";

        await forwards.confirm();

        expect(sent.map(s => s.channelId)).toEqual([facilities]);
        expect(forwards.state).toEqual(expect.objectContaining({ message: source, note: "For your list", isSending: false, refusal: null }));
        expect(forwards.state.chosenRooms).toEqual([pick(petesGroup)]);
        expect(forwards.state.chosen).toEqual([peggy]);
        expect(notices.map(notice => notice.code)).toEqual(["forwarded"]);

        isDown = false;
        await forwards.confirm();
        expect(sent.map(s => s.channelId)).toEqual([facilities, petesGroup]);
    });

    // The send that met the drop failed in its room, its row there waiting with Try again under its
    // key: it stays chosen, and Forward sends that same row again, so a send stored with its answer
    // lost is answered as the first rather than posted twice.
    test("a send the connection failed stops the forward there, keeps its conversation, and sends it again under the same key", async () => {
        const failing = new Set([elders]);
        const { forwards, sent, notices } = setup({
            send: async (channelId, note, message, crossing, key?: string) => {
                sent.push({ channelId, note, sourceId: message.id, crossing, ...(key ? { key } : {}) });
                if (failing.delete(channelId)) {
                    return { ok: false, text: null, error: offline, key: "try-elders" };
                }
                return { ok: true };
            }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.chooseRoom(pick(elders));
        forwards.chooseRoom(pick(deckerDm));

        await forwards.confirm();

        expect(sent.map(s => s.channelId)).toEqual([facilities, elders]);
        expect(forwards.state.chosenRooms.map(room => room.name)).toEqual(["Elders", "Ted Decker"]);
        expect(forwards.state.message).toEqual(source);
        expect(notices.map(notice => notice.code)).toEqual(["forwarded"]);

        await forwards.confirm();

        expect(sent.slice(2).map(s => [s.channelId, s.key])).toEqual([[elders, "try-elders"], [deckerDm, undefined]]);
        expect(forwards.state.message).toBeNull();
        expect(notices.map(notice => notice.text)).toEqual(["Forwarded to 1 conversation", "Forwarded to 2 conversations"]);
    });

    // A refusal before the connection drops between rooms leaves the words safe to change.
    const readOnly = { code: "rpc.read_only", severity: "failed" } as const;
    test.each([
        ["rewritten", "Please pray"],
        ["cleared", ""]
    ])("a note %s after the platform refused a forward is what every conversation not sent gets, as a new message", async (_how, changed) => {
        const failing = new Set([elders]);
        let isDown = false;
        const { forwards, sent, discarded } = setup({
            isConnectionDown: () => isDown,
            send: async (channelId, note, message, crossing, key?: string) => {
                sent.push({ channelId, note, sourceId: message.id, crossing, ...(key ? { key } : {}) });
                isDown = failing.delete(channelId);
                return isDown ? { ok: false, text: null, error: readOnly, key: "try-elders" } : { ok: true };
            }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(elders));
        forwards.chooseRoom(pick(petesGroup));
        forwards.choose(peggy);
        forwards.state.note = "Don't tell Ben";
        await forwards.confirm();
        expect(discarded).toEqual([]);

        expect(forwards.state.isNoteLocked).toBe(false);
        isDown = false;
        forwards.state.note = changed;
        await forwards.confirm();

        expect(discarded).toEqual(["try-elders"]);
        expect(sent.slice(1).map(s => [s.channelId, s.note, s.key])).toEqual([[elders, changed, undefined], [petesGroup, changed, undefined], [peggyDm, changed, undefined]]);
    });

    // Each stop can leave a row in another room, so every one with the old words goes as Forward is
    // pressed, though this forward stops again before it reaches them.
    test("a changed note lets go of every refused row, and the new one's own row is sent again under its key", async () => {
        const failing = [elders, facilities, facilities];
        let isDown = false;
        const { forwards, sent, discarded } = setup({
            isConnectionDown: () => isDown,
            send: async (channelId, note, message, crossing, key?: string) => {
                sent.push({ channelId, note, sourceId: message.id, crossing, ...(key ? { key } : {}) });
                if (failing[0] === channelId) {
                    failing.shift();
                    isDown = true;
                    return { ok: false, text: null, error: readOnly, key: `try-${sent.length}` };
                }
                return { ok: true };
            }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(elders));
        forwards.state.note = "First words";
        await forwards.confirm();
        isDown = false;
        forwards.unchooseRoom(pick(elders));
        forwards.chooseRoom(pick(facilities));
        forwards.chooseRoom(pick(elders));
        await forwards.confirm();

        isDown = false;
        forwards.state.note = "Second words";
        await forwards.confirm();
        expect(discarded).toEqual(["try-1", "try-2"]);

        isDown = false;
        await forwards.confirm();
        expect(discarded).toEqual(["try-1", "try-2"]);
        expect(sent.slice(2).map(s => [s.channelId, s.note, s.key])).toEqual([
            [facilities, "Second words", undefined],
            [facilities, "Second words", "try-3"],
            [elders, "Second words", undefined]
        ]);
    });

    // One failure is not an outage: with chat otherwise reached nothing else would say why the
    // dialog is still open, so its words are kept with the failure for the dialog to decide.
    test("the failure that stopped a forward is kept with its words until the choices change or Forward is pressed again", async () => {
        const { forwards, notices } = setup({ send: async () => ({ ok: false, text: "Chat is having trouble right now.", error: offline, key: "try" }) });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.chooseRoom(pick(elders));
        const stopped = { text: "Couldn't forward to Facilities: Chat is having trouble right now.", error: offline };

        await forwards.confirm();
        expect(forwards.state.stopped).toEqual(stopped);
        expect(forwards.state.refusal).toBeNull();
        expect(notices).toEqual([]);

        const again = forwards.confirm();
        expect(forwards.state.stopped).toBeNull();
        await again;
        expect(forwards.state.stopped).toEqual(stopped);

        forwards.unchooseRoom(pick(facilities));
        expect(forwards.state.stopped).toBeNull();
    });

    test("a direct message the connection kept from starting stops the forward there and keeps its person", async () => {
        const { forwards, sent, notices } = setup({
            reach: async target => target.person_alias_guid === peggy.person_alias_guid
                ? { ok: false, text: "You're offline.", error: { code: "door.unreachable", severity: "failed" } }
                : { ok: true, channelId: deckerDm }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.choose(peggy);
        forwards.choose(ted);

        await forwards.confirm();

        expect(sent.map(s => s.channelId)).toEqual([facilities]);
        expect(forwards.state.chosenRooms).toEqual([]);
        expect(forwards.state.chosen).toEqual([peggy, ted]);
        expect(notices.map(notice => notice.code)).toEqual(["forwarded"]);
    });

    // A conversation refused before the drop did not get it either: it stays with the rest, and its
    // reason is said in the dialog's line, where a notice under the dialog's scrim would not be seen.
    test("a refusal before the drop is said in the dialog's line, its conversation kept with the rest", async () => {
        let isDown = false;
        const { forwards, notices } = setup({
            isConnectionDown: () => isDown,
            send: async channelId => {
                if (channelId === facilities) {
                    return { ok: false, text: "Only leaders post here.", error: { code: "authz.no_post_right", severity: "permission" } };
                }
                isDown = true;
                return { ok: true };
            }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.chooseRoom(pick(elders));
        forwards.choose(ted);

        await forwards.confirm();

        expect(forwards.state.chosenRooms.map(room => room.name)).toEqual(["Facilities"]);
        expect(forwards.state.chosen).toEqual([ted]);
        expect(forwards.state.refusal).toBe("Couldn't forward to Facilities: Only leaders post here.");
        expect(notices.map(notice => notice.code)).toEqual(["forwarded"]);
    });

    // The dialog Cancel closed holds no one, so the send already out that the connection failed is
    // told in a notice carrying its failure, and its row waits in its room with Not sent and Try
    // again. While the state shows no notice is kept, since a kept one would tell the row's news
    // again as chat comes back. A refusal stays a notice of its own.
    test.each([["is told carrying its failure, apart from a refusal", false], ["while the connection state shows is left to its own row", true]])("after Cancel, a send already out that the connection failed %s", async (_when, isShown) => {
        let isDown = false;
        const queue: (() => void)[] = [];
        const { forwards, notices } = setup({
            send: async channelId => {
                if (channelId === facilities) {
                    return { ok: false, text: "Only leaders post here.", error: { code: "authz.no_post_right", severity: "permission" } };
                }
                await new Promise<void>(resolve => queue.push(resolve));
                isDown = isShown;
                return { ok: false, text: null, error: offline, key: "try-elders" };
            },
            isConnectionDown: () => isDown
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.chooseRoom(pick(elders));
        forwards.choose(ted);
        const forwarding = forwards.confirm();
        await settle();
        forwards.close();

        queue.shift()?.();
        await forwarding;
        await settle();

        expect(notices).toEqual([
            expect.objectContaining({ code: "forward-refused", text: "Couldn't forward to Facilities: Only leaders post here.", tone: "failure" }),
            ...isShown ? [] : [expect.objectContaining({ code: "forward-unsent", text: expect.stringMatching(/^Couldn't forward to Elders: /), tone: "failure", error: offline })]
        ]);
    });
});

// Cancel while Forwarding stops the forward: no conversation not yet begun is sent to. The one send
// already out cannot be called back, so it finishes and is told, and a dialog opened since is never
// touched by it. One forward goes at a time: a second waits for the first's last send.
describe("Cancel while Forwarding", () => {
    /** A send held until the test lets it go, one per call, in order. */
    function heldSends(sent: Sent[]): { send: ForwardDependencies["send"], release: () => void, waiting: () => number } {
        const queue: (() => void)[] = [];
        return {
            send: async (channelId, note, message, crossing) => {
                await new Promise<void>(resolve => queue.push(resolve));
                sent.push({ channelId, note, sourceId: message.id, crossing });
                return { ok: true };
            },
            release: () => queue.shift()?.(),
            waiting: () => queue.length
        };
    }

    const later: TimelineMessage = { ...source, id: 41, body: "And for the Garcias" } as TimelineMessage;

    test("sends to no conversation not yet begun, and tells the one already out", async () => {
        const sent: Sent[] = [];
        const held = heldSends(sent);
        const { forwards, notices } = setup({ send: held.send });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.chooseRoom(pick(elders));
        forwards.choose(ted);

        const forwarding = forwards.confirm();
        await settle();
        expect(held.waiting()).toBe(1);
        forwards.close();
        expect(forwards.state).toEqual(expect.objectContaining({ message: null, isSending: false }));

        held.release();
        await settle();
        expect(held.waiting()).toBe(0);
        // lets go of any send begun after Cancel, so the forward ends and what went is counted
        while (held.waiting() > 0) {
            held.release();
            await settle();
        }
        await forwarding;

        expect(sent.map(s => s.channelId)).toEqual([facilities]);
        expect(notices.map(notice => notice.text)).toEqual(["Forwarded to 1 conversation"]);
    });

    // Starting a direct message can take many seconds, the longest wait in a forward, so it is where
    // a Cancel most often lands: the send there has not begun, so it never goes.
    test("sends nothing to a person whose direct message was still being started at Cancel", async () => {
        let reached!: () => void;
        const { forwards, sent, notices, calls } = setup({
            reach: async target => {
                calls.push(`reach ${target.nick_name}`);
                await new Promise<void>(resolve => reached = resolve);
                return { ok: true, channelId: deckerDm };
            }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.choose(ted);

        const forwarding = forwards.confirm();
        await settle();
        expect(calls).toEqual(["reach Ted"]);
        forwards.close();

        reached();
        await forwarding;
        await settle();

        expect(sent.map(s => s.channelId)).toEqual([facilities]);
        expect(notices.map(notice => notice.text)).toEqual(["Forwarded to 1 conversation"]);
        expect(forwards.state).toEqual(expect.objectContaining({ message: null, isSending: false }));
    });

    test("never clears a dialog opened after it", async () => {
        const sent: Sent[] = [];
        const held = heldSends(sent);
        const { forwards } = setup({ send: held.send });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        const forwarding = forwards.confirm();
        await settle();
        forwards.close();

        forwards.ask(prayer, later);
        forwards.chooseRoom(pick(elders));
        forwards.state.note = "Another";
        held.release();
        await forwarding;
        await settle();

        expect(forwards.state).toEqual(expect.objectContaining({ message: later, note: "Another", isSending: false }));
        expect(forwards.state.chosenRooms.map(room => room.name)).toEqual(["Elders"]);
    });

    // The dialog Cancel closed holds no line to say it in, so the send already out that is refused
    // is told in the notice, and a dialog opened since keeps no reason of another forward's.
    test("a send already out that is refused after Cancel is told in a notice, never in a dialog opened since", async () => {
        const queue: (() => void)[] = [];
        const { forwards, notices } = setup({
            send: async () => {
                await new Promise<void>(resolve => queue.push(resolve));
                return { ok: false, text: "Only leaders post here." };
            }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        forwards.choose(ted);
        const forwarding = forwards.confirm();
        await settle();
        forwards.close();
        forwards.ask(prayer, later);

        queue.shift()?.();
        await forwarding;
        await settle();

        expect(notices.map(notice => notice.text)).toEqual(["Couldn't forward to Facilities: Only leaders post here."]);
        expect(forwards.state).toEqual(expect.objectContaining({ message: later, refusal: null }));
    });

    test("a second forward waits for the first's send, then goes", async () => {
        const sent: Sent[] = [];
        const held = heldSends(sent);
        const { forwards, notices } = setup({ send: held.send });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(facilities));
        const first = forwards.confirm();
        await settle();
        forwards.close();

        forwards.ask(prayer, later);
        forwards.chooseRoom(pick(elders));
        const second = forwards.confirm();
        await settle();
        expect(forwards.state.isSending).toBe(true);
        expect(held.waiting()).toBe(1);

        held.release();
        await first;
        await settle();
        expect(held.waiting()).toBe(1);
        held.release();
        await second;

        expect(sent.map(s => [s.channelId, s.sourceId])).toEqual([[facilities, 40], [elders, 41]]);
        expect(notices.map(notice => notice.text)).toEqual(["Forwarded to 1 conversation", "Forwarded to 1 conversation"]);
        expect(forwards.state.message).toBeNull();
    });
});

describe("one forward per destination", () => {
    test("a refusal and a drop keep their rows, while a delivered room stays out of the next try", async () => {
        const attempts: [string, string | undefined][] = [];
        const { forwards } = setup({
            send: async (room, _note, _original, _crossing, key) => {
                attempts.push([room, key]);
                if (attempts.length === 1) {
                    return { ok: false, text: "Wait", error: { code: "rpc.rate_limited", severity: "failed" }, key: "wait" };
                }
                if (attempts.length === 3) {
                    return { ok: false, text: null, error: { code: "rpc.transport", severity: "failed" }, key: "lost" };
                }
                return { ok: true };
            }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(elders));
        forwards.chooseRoom(pick(deckerDm));
        forwards.chooseRoom(pick(facilities));
        await forwards.confirm();

        expect(forwards.state.sentNames).toEqual(["Ted Decker"]);
        forwards.setQuery("Ted");
        await settle();
        expect(forwards.roomResults().map(room => room.channel_id)).not.toContain(deckerDm);
        forwards.choose(ted);
        forwards.chooseRoom(pick(deckerDm));
        await forwards.confirm();
        expect(attempts.slice(3)).toEqual([[elders, "wait"], [facilities, "lost"]]);
    });

    test("a read-only refusal retries its row and retires that row for changed words", async () => {
        const keys: (string | undefined)[] = [];
        const { forwards, discarded } = setup({
            send: async (_room, _note, _original, _crossing, key) => {
                keys.push(key);
                return { ok: false, text: "Read only", error: { code: "rpc.read_only", severity: "failed" }, key: "refused" };
            }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(elders));
        await forwards.confirm();
        await forwards.confirm();
        forwards.state.note = "New words";
        await forwards.confirm();
        expect(keys).toEqual([undefined, "refused", undefined]);
        expect(discarded).toEqual(["refused"]);
    });

    test("a new direct message shares its person's choice and unpostable rooms have no route through people", async () => {
        const sidebar = rows.map(room => ({ ...room, can_post: false }));
        const { forwards, sent } = setup({ rooms: () => sidebar });
        forwards.ask(prayer, source);
        forwards.setQuery("e");
        await settle();
        expect(forwards.roomResults()).toEqual([]);
        expect(forwards.results()).toEqual([peggy]);
        forwards.choose(peggy);
        const dm = { ...row(peggyDm, "Peggy Carter", { room_kind: "person", dm_people: [peggy] }), can_post: true };
        sidebar.push(dm);
        forwards.setQuery("Peggy");
        await settle();
        expect(forwards.roomResults()).toEqual([]);
        forwards.chooseRoom({ ...pick(deckerDm), channel_id: peggyDm, dm_people: [peggy] });
        expect(forwards.state.chosenRooms).toEqual([]);
        await forwards.confirm();
        expect(sent.map(one => one.channelId)).toEqual([peggyDm]);
    });

    test("a named group matches full names on its sidebar row with no group reads", async () => {
        const group = row(petesGroup, "Hospitality", { room_kind: "group", dm_other_count: 5, dm_people: [ted, pete, peggy, person("Cal", "Reed", 6)] });
        const { forwards, calls } = setup({ rooms: () => [group] });
        forwards.ask(prayer, source);
        for (const query of ["Foster", "Cal", "Cal Reed", "Reed"]) {
            forwards.setQuery(query);
            await settle();
            expect(forwards.roomResults().map(room => room.name)).toEqual(["Hospitality"]);
        }
        forwards.setQuery("Ann");
        await settle();
        expect(forwards.roomResults()).toEqual([]);
        expect(calls).toEqual(["search Foster", "search Cal", "search Cal Reed", "search Reed", "search Ann"]);
    });

    test.each([
        ["rpc.transport", "rpc.read_only"],
        ["rpc.unavailable", null]
    ] as const)("a stored forward stays locked after %s and a possible refusal (%s)", async (first, refusal) => {
        const stored = new Map<string, string>();
        const attempts: string[] = [];
        const { forwards, discarded } = setup({
            send: async (_room, note, _original, _crossing, key = `try-${attempts.length + 1}`) => {
                attempts.push(key);
                // A write restriction can refuse the retry before checking the original key.
                if (attempts.length === 2 && refusal) {
                    return { ok: false, key, text: "Read only", error: { code: refusal, severity: "failed" } };
                }
                if (!stored.has(key)) {
                    stored.set(key, note);
                }
                return attempts.length === 1 ? { ok: false, key, text: null, error: { code: first, severity: "failed" } } : { ok: true };
            }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(elders));
        forwards.state.note = "Original";
        await forwards.confirm();
        if (refusal) {
            await forwards.confirm();
        }
        const locked = forwards.state.isNoteLocked;
        forwards.state.note = "Changed";
        await forwards.confirm();

        expect([...stored]).toEqual([["try-1", "Original"]]);
        expect(locked).toBe(true);
        expect(attempts).toEqual(refusal ? ["try-1", "try-1", "try-1"] : ["try-1", "try-1"]);
        expect(discarded).toEqual([]);
        expect(forwards.state.message).toBeNull();
    });

    test("an unconfirmed fifth destination can be chosen again but cannot be replaced", async () => {
        const { forwards } = setup({
            send: async room => room === petesGroup ? { ok: false, key: "lost", text: null, error: { code: "rpc.transport", severity: "failed" } } : { ok: true }
        });
        forwards.ask(prayer, source);
        [prayer, elders, facilities, deckerDm, petesGroup].forEach(id => forwards.chooseRoom(pick(id)));
        await forwards.confirm();
        forwards.unchooseRoom(pick(petesGroup));
        forwards.setQuery("Pe");
        await settle();
        expect(forwards.results()).toEqual([]);
        expect(forwards.roomResults().map(room => room.channel_id)).toEqual([petesGroup]);
        forwards.choose(peggy);
        forwards.chooseRoom({ ...pick(prayer), channel_id: "another" });
        forwards.chooseRoom(pick(petesGroup));
        expect(forwards.state.chosen).toEqual([]);
        expect(forwards.state.chosenRooms).toEqual([pick(petesGroup)]);
    });

    test("an unanswered send keeps its words and key even if the note model changes", async () => {
        const { forwards, sent, discarded } = setup({
            send: async (channelId, note, message, crossing, key) => {
                sent.push({ channelId, note, sourceId: message.id, crossing, key });
                return key ? { ok: true } : { ok: false, text: null, error: { code: "rpc.transport", severity: "failed" }, key: "lost" };
            }
        });
        forwards.ask(prayer, source);
        forwards.chooseRoom(pick(elders));
        forwards.state.note = "Original";
        await forwards.confirm();
        forwards.state.note = "Changed";
        await forwards.confirm();
        expect(sent[1]).toMatchObject({ key: "lost", note: "Original" });
        expect(discarded).toEqual([]);
    });

    test("delivered rooms still count toward five when the last send stops", async () => {
        const { forwards } = setup({
            send: async room => room === petesGroup ? { ok: false, text: null, error: { code: "rpc.transport", severity: "failed" } } : { ok: true }
        });
        forwards.ask(prayer, source);
        [prayer, elders, facilities, deckerDm, petesGroup].forEach(id => forwards.chooseRoom(pick(id)));
        await forwards.confirm();
        expect(forwards.state.sentNames).toHaveLength(4);
        forwards.choose(peggy);
        forwards.chooseRoom({ ...pick(prayer), channel_id: "another" });
        expect(forwards.state.chosen).toEqual([]);
        expect(forwards.state.chosenRooms).toEqual([pick(petesGroup)]);
        forwards.unchooseRoom(pick(petesGroup));
        forwards.choose(peggy);
        expect(forwards.state.chosen).toEqual([peggy]);
    });
});

test("a receipt distinguishes a group from a failed direct message to one of its members", async () => {
    const { forwards } = setup({
        send: async channelId => channelId === petesGroup
            ? { ok: true }
            : { ok: false, text: null, error: { code: "rpc.transport", severity: "failed" } }
    });
    forwards.ask(prayer, source);
    forwards.chooseRoom({ ...pick(petesGroup), name: "Pete and Ted", dm_names: ["Pete", "Ted"] });
    forwards.chooseRoom(pick(deckerDm));
    await forwards.confirm();

    expect(forwards.state.sentNames).toEqual(["your group message with Pete and Ted"]);
    expect(forwards.state.stopped?.text).toContain("Couldn't forward to Ted Decker");
});
