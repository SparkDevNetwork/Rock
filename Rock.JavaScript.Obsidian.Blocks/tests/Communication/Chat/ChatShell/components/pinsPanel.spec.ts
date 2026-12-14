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
// The Pinned panel: the open conversation's pins on the list panel, as Threads and Mentions draw
// theirs. No refresh, as the list is live; three skeleton rows; the empty state worded for one who
// may pin and one who may not. Each row is the Mentions row, newest pin first, its foot naming who
// pinned it and when, or only when for a pinner the reader may not see named. An unpinned row is
// dimmed with "Unpinned" until the next open. For one who may pin, an Unpin button takes the
// time's place on hover or focus. A row's press asks to go to its message.
//
// The component these tests are written to, pinsPanel.partial.obs:
//
//   props: rows: PinRow[], unpinnedIds: number[], isLoading, error: ChatError | null, channelId,
//          kind: RoomKind, roomTitles, canPin
//   emits: jump(messageId), unpin(messageId), refresh, close
//   marks: pins-panel (the body), pin-row (each row, class is-off when unpinned), pin-row-open (its
//          button), pin-row-foot, pin-row-unpin, pins-empty, pin-skeleton, pins-refresh (never drawn)
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import PinsPanel from "../../../../../src/Communication/Chat/ChatShell/components/pinsPanel.partial.obs";
import { PinRow } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { providedSession } from "../sessionShapes";

const channel = "c0000001-0000-4000-8000-000000000000";
const anna = "a0000002-0000-4000-8000-000000000000";
const marcus = "a0000003-0000-4000-8000-000000000000";

/** A local time on a day before today, as the wire carries it. */
function at(hours: number, minutes: number, daysAgo = 0): string {
    const when = new Date();
    when.setDate(when.getDate() - daysAgo);
    when.setHours(hours, minutes, 0, 0);
    return when.toISOString();
}

function pin(id: number, extra: Partial<PinRow> = {}): PinRow {
    return {
        id,
        person_alias_guid: marcus,
        sender_nick_name: "Marcus",
        sender_last_name: "Bell",
        sender_avatar_url: null,
        message_type: "text",
        body: "Saturday hike: meet at 7:15",
        pieces: null,
        blocks: null,
        visibility: "visible",
        created_at: at(9, 41, 3),
        pinned_at: at(10, 5, 3),
        pinned_by: { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null },
        ...extra
    } as PinRow;
}

let wrapper: VueWrapper | null = null;

function draw(given: Record<string, unknown> = {}, isPhone = false, reader = ""): VueWrapper {
    const { connection = "ok", ...props } = given;
    wrapper = mount(PinsPanel, {
        props: { rows: [pin(9)], unpinnedIds: [], isLoading: false, error: null, channelId: channel, kind: "channel", roomTitles: { [channel]: "young-adults" }, canPin: false, ...props },
        global: { provide: providedSession({ isPhone, me: { personAliasGuid: reader, name: "", photoUrl: null }, connection: connection as "ok" | "offline" | "ourSide" }) },
        attachTo: document.body
    });
    return wrapper;
}

// A failed read says the list's own words while chat is reached; while the whole chat's state
// shows, that state speaks for a failure the connection caused and the list says it will load.
describe("a failed read", () => {
    test("while chat is reached says the list's words, with Try again", () => {
        const w = draw({ rows: [], error: { code: "rpc.transport", severity: "failed" } });

        const strip = w.get("[data-testid='pins-error']");
        expect(strip.text()).toContain("Couldn't load pinned messages.");
        expect(strip.text()).not.toContain("offline");
        expect(strip.findAll("button").some(b => b.text() === "Try again")).toBe(true);
    });

    test("while the state shows, with nothing loaded, says quietly it will load then", () => {
        const w = draw({ rows: [], error: { code: "rpc.server_error", severity: "failed" }, connection: "ourSide" });

        expect(w.get("[data-testid='pins-waiting']").text()).toBe("This will load when chat is back online.");
        expect(w.find("[data-testid='pins-error']").exists()).toBe(false);
    });
});

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
});

describe("the Pinned panel", () => {
    test("is titled Pinned over the room, as Threads words it, with no refresh", () => {
        const w = draw();

        expect(w.text()).toContain("Pinned");
        expect(w.text()).toContain("young-adults");
        expect(w.find("[data-testid='pins-refresh']").exists()).toBe(false);
    });

    test("stands in three skeleton rows while its list loads", () => {
        const w = draw({ isLoading: true, rows: [] });

        expect(w.findAll("[data-testid='pin-skeleton']")).toHaveLength(3);
    });

    test("a row is the author, the words, and a foot naming who pinned it and when", () => {
        const w = draw();

        const row = w.get("[data-testid='pin-row']");
        expect(row.text()).toContain("Marcus Bell");
        expect(row.text()).toContain("Saturday hike: meet at 7:15");
        expect(row.get("[data-testid='pin-row-foot']").text()).toMatch(/^Pinned by Anna Reyes · \S/);
    });

    test("a pinner the reader may not see named is left unnamed", () => {
        const w = draw({ rows: [pin(9, { pinned_by: { person_alias_guid: anna, nick_name: null, last_name: null, avatar_url: null } })] });

        expect(w.get("[data-testid='pin-row-foot']").text()).toMatch(/^Pinned · \S/);
    });

    // The reader's own pin says you, as the reader's own message says You; the server names her by
    // her primary alias, the guid the session holds, compared without regard to case.
    test("the reader's own pin says Pinned by you, in the foot and the row's name", () => {
        const w = draw({}, false, anna.toUpperCase());

        expect(w.get("[data-testid='pin-row-foot']").text()).toMatch(/^Pinned by you · \S/);
        expect(w.get("[data-testid='pin-row-open']").attributes("aria-label")).toMatch(/\. Pinned by you\. Go to message$/);
    });

    test("the row's button says the whole row and asks to go to the message", async () => {
        const w = draw();

        const button = w.get("[data-testid='pin-row-open']");
        expect(button.attributes("aria-label")).toMatch(/^Marcus Bell, .+: Saturday hike: meet at 7:15\. Pinned by Anna Reyes\. Go to message$/);
        await button.trigger("click");
        expect(w.emitted("jump")).toEqual([[9]]);
    });

    test("an Unpin button for one who may pin, none for one who may not", async () => {
        expect(draw().find("[data-testid='pin-row-unpin']").exists()).toBe(false);
        wrapper?.unmount();

        const w = draw({ canPin: true });
        const unpin = w.get("[data-testid='pin-row-unpin']");
        expect(unpin.attributes("aria-label")).toBe("Unpin message by Marcus Bell");
        await unpin.trigger("click");
        expect(w.emitted("unpin")).toEqual([[9]]);
    });

    // A phone row keeps the message's time and draws no Unpin, as a Threads row keeps its date and
    // draws no follow switch there; a phone unpins from the message's own sheet.
    test("on a phone a row keeps its time and draws no Unpin, even for one who may pin", () => {
        const w = draw({ canPin: true }, true);

        expect(w.find("[data-testid='pin-row-unpin']").exists()).toBe(false);
        expect(w.get("[data-testid='pin-row'] .chat-ls-t").text()).not.toBe("");
        expect(w.get(".chat-sr-only").text()).toBe("Up and down arrows move between rows.");
    });

    test("an unpinned row stays, dimmed, saying Unpinned, with no Unpin button", () => {
        const w = draw({ unpinnedIds: [9], canPin: true });

        expect(w.get("[data-testid='pin-row-foot']").text()).toBe("Unpinned");
        expect(w.find(".chat-lrow.is-dimmed").exists()).toBe(true);
        expect(w.find("[data-testid='pin-row-unpin']").exists()).toBe(false);
    });

    test("a message by someone the reader blocked is its quiet line, with no name", () => {
        const w = draw({ rows: [pin(9, { blocked: true, body: null, sender_nick_name: null, sender_last_name: null } as Partial<PinRow>)] });

        expect(w.get("[data-testid='pin-row']").text()).not.toContain("Marcus");
    });

    test("empty, for one who may pin and one who may not", async () => {
        const member = draw({ rows: [] });
        expect(member.get("[data-testid='pins-empty']").text()).toContain("Nothing pinned in young-adults yet");
        expect(member.get("[data-testid='pins-empty']").text()).toContain("Leaders pin messages worth finding again, like the week's plan or the rules.");
        wrapper?.unmount();

        const leader = draw({ rows: [], canPin: true });
        expect(leader.get("[data-testid='pins-empty']").text()).toContain("Pin a message from its menu to keep it here for everyone.");
    });

    test("a conversation's empty state says this conversation", async () => {
        const w = draw({ rows: [], kind: "group" });
        await nextTick();

        expect(w.get("[data-testid='pins-empty']").text()).toContain("Nothing pinned in this conversation yet");
    });
});
