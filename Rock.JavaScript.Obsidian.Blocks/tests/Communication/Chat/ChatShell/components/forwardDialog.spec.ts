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
// Forward's question, drawn over the frame in the shared dialog, wide as Add people is so two
// chips and the typing share one line: "Forward message", a muted line saying who will see it and
// that its author wrote it, following the choices; the original in the delete confirm's preview
// box; "To:" in the shared people picker, channels beside people; "Add a message (optional)" in
// the shared text box; Cancel and Forward. Forward waits for one choice, and while chat cannot reach
// its server, and stays busy while the forwards are out. What it holds is its owner's, which the
// dialog only draws and asks to change.
//
// The component these tests are written to, components/forwardDialog.partial.obs:
//
//   props: message: TimelineMessage | null (null draws nothing), chosen: PersonRow[],
//          chosenRooms: RoomPick[], query, results: PersonRow[] | null, roomResults: RoomPick[],
//          isSearching, searchFailure: ChatError | null, retry, note, noteLimit, isSending, refusal: string | null,
//          stopped: { text, error } | null, max (5), returnFocus
//   emits: close, confirm, dismissStopped, query, choose, unchoose, chooseRoom, unchooseRoom, update:note
//   marks: the dialog's own (dialog, dialog-cancel, dialog-preview), fw-input, fw-list, fw-chip,
//          fw-option, fw-none, fw-search-error, fw-message, fw-refused, fw-confirm
/* eslint-disable @typescript-eslint/naming-convention */
import { readFileSync } from "fs";
import { resolve } from "path";
import { mount, VueWrapper } from "@vue/test-utils";
import { defineComponent, h, nextTick, shallowRef } from "vue";
import { createForwards, Forwards } from "../../../../../src/Communication/Chat/ChatShell/composables/useForward.partial";
import ForwardDialog from "../../../../../src/Communication/Chat/ChatShell/components/forwardDialog.partial.obs";
import PeoplePicker from "../../../../../src/Communication/Chat/ChatShell/ui/peoplePicker.partial.obs";
import { MessageRevisions } from "../../../../../src/Communication/Chat/ChatShell/revisions.partial";
import { platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { PersonRow, RoomPick, SidebarRow, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { providedSession } from "../sessionShapes";

const me = "a0000001-0000-4000-8000-000000000000";
const linda = "a0000002-0000-4000-8000-000000000000";

const peggy: PersonRow = { person_alias_guid: "a0000003-0000-4000-8000-000000000000", nick_name: "Peggy", last_name: "Carter", avatar_url: null };
const ted: PersonRow = { person_alias_guid: "a0000004-0000-4000-8000-000000000000", nick_name: "Ted", last_name: "Decker", avatar_url: null };
const pete: PersonRow = { person_alias_guid: "a0000005-0000-4000-8000-000000000000", nick_name: "Pete", last_name: "Foster", avatar_url: null };

/** A sidebar row as the dialog offers and chooses it: a channel unless said, with no people. */
function room(channelId: string, name: string, extra: Partial<RoomPick> = {}): RoomPick {
    return { channel_id: channelId, name, room_kind: "channel", is_public: false, icon_url: null, dm_people: null, dm_names: null, dm_other_count: null, ...extra };
}

const deckers = room("c0000002-0000-4000-8000-000000000000", "Decker Group");
const prayerTeam = room("c0000003-0000-4000-8000-000000000000", "Prayer Team");
const tedDm = room("c0000004-0000-4000-8000-000000000000", "Ted Decker", { room_kind: "person", dm_people: [ted], dm_other_count: 1 });
// The platform titles a group with no name of its own by its people's first names, and sends that
// list of names only for such a group; a named group keeps its name and an empty list.
const petesGroup = room("c0000005-0000-4000-8000-000000000000", "Pete and Ted", { room_kind: "group", dm_people: [pete, ted], dm_names: ["Pete", "Ted"], dm_other_count: 2 });
const leaders = room("c0000006-0000-4000-8000-000000000000", "Youth Leaders", { room_kind: "group", dm_people: [pete, ted], dm_names: [], dm_other_count: 2 });

function original(extra: Partial<TimelineMessage> = {}): TimelineMessage {
    return {
        id: 40,
        person_alias_guid: linda,
        sender_nick_name: "Linda",
        sender_last_name: "Hayes",
        message_type: "text",
        body: "Bob has a hearing appointment Monday.",
        pieces: null,
        created_at: "2026-12-07T17:00:00Z",
        ...extra
    } as TimelineMessage;
}

let wrapper: VueWrapper | null = null;

function draw(props: Record<string, unknown> = {}): VueWrapper {
    wrapper = mount(ForwardDialog, {
        props: { message: original(), chosen: [], chosenRooms: [], query: "", results: null, roomResults: [], noteLimit: 2000, ...props },
        attachTo: document.body,
        global: { provide: providedSession({ me: { personAliasGuid: me } }) }
    });
    return wrapper;
}

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
});

function plain(text: string): string {
    return text.replace(/\s+/g, " ").trim();
}

function line(w: VueWrapper): string {
    return plain(w.get(".chat-dialog-body").text());
}

describe("the question", () => {
    test("draws nothing while no message is being forwarded", () => {
        const w = draw({ message: null });

        expect(w.find("[data-testid='dialog']").exists()).toBe(false);
    });

    test("is titled Forward message, wide as Add people, the original in the preview box above To", () => {
        const w = draw();

        expect(plain(w.get(".chat-dialog-title").text())).toBe("Forward message");
        expect(w.get("[data-testid='dialog']").classes()).toContain("is-wide");
        const preview = w.get("[data-testid='dialog-preview']");
        expect(plain(preview.get("b").text())).toBe("Linda Hayes");
        expect(plain(preview.text())).toContain("Bob has a hearing appointment Monday.");
        expect(preview.element.compareDocumentPosition(w.get("[data-testid='fw-input']").element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
        expect(w.get("[data-testid='fw-input']").element.compareDocumentPosition(w.get("[data-testid='fw-message']").element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    });

    test("says the original was deleted once it is, while the dialog is open", async () => {
        const w = draw();

        await w.setProps({ message: original({ body: null, deleted_at: "2026-12-07T17:05:00Z" }) });

        expect(plain(w.get("[data-testid='dialog-preview']").text())).toContain("Original message was deleted.");
    });

    test("labels the picker To and the note Add a message (optional), the note no longer than the platform takes", () => {
        const w = draw();

        expect(plain(w.get(".chat-pk-label").text())).toBe("To:");
        const note = w.get("[data-testid='fw-message']");
        expect(note.attributes("placeholder")).toBe("Add a message (optional)");
        expect(note.attributes("maxlength")).toBe("2000");
    });
});

describe("the line, following the choices", () => {
    test("before any choice, says how many may be chosen and that the author will be named", () => {
        expect(line(draw())).toBe("Choose up to 5 conversations. Everyone in them will see this message and that Linda Hayes wrote it.");
    });

    test("names a channel's members and a direct message, as chosen", () => {
        expect(line(draw({ chosenRooms: [deckers], chosen: [peggy] }))).toBe("Everyone in Decker Group and your direct message with Peggy Carter will see this message and that Linda Hayes wrote it.");
    });

    test("names several of each in one sentence", () => {
        expect(line(draw({ chosenRooms: [deckers, prayerTeam], chosen: [peggy, ted] }))).toBe("Everyone in Decker Group and Prayer Team and your direct messages with Peggy Carter and Ted Decker will see this message and that Linda Hayes wrote it.");
    });

    test("names people alone, capitalised to lead the sentence", () => {
        expect(line(draw({ chosen: [peggy] }))).toBe("Your direct message with Peggy Carter will see this message and that Linda Hayes wrote it.");
    });

    // A direct message the reader has is named as one with a person chosen is. A group titled by its
    // people is a group message with them, so the "and" in its title never runs into the next name
    // ("Everyone in Pete and Ted and outreach"); a group with a name of its own is, like a channel,
    // everyone in it.
    test("names a direct message chosen as a conversation with the people chosen, a group titled by its people as a group message with them, and a named group by everyone in it", () => {
        expect(line(draw({ chosenRooms: [petesGroup, tedDm], chosen: [peggy] }))).toBe("Your direct messages with Ted Decker and Peggy Carter and your group message with Pete and Ted will see this message and that Linda Hayes wrote it.");
        expect(line(draw({ chosenRooms: [deckers, petesGroup, tedDm] }))).toBe("Everyone in Decker Group, your direct message with Ted Decker and your group message with Pete and Ted will see this message and that Linda Hayes wrote it.");
        expect(line(draw({ chosenRooms: [petesGroup] }))).toBe("Your group message with Pete and Ted will see this message and that Linda Hayes wrote it.");
        expect(line(draw({ chosenRooms: [leaders, tedDm] }))).toBe("Everyone in Youth Leaders and your direct message with Ted Decker will see this message and that Linda Hayes wrote it.");
        expect(line(draw({ chosenRooms: [tedDm] }))).toBe("Your direct message with Ted Decker will see this message and that Linda Hayes wrote it.");
    });

    test("names the reader as you when the original is theirs", () => {
        expect(line(draw({ message: original({ person_alias_guid: me }) }))).toBe("Choose up to 5 conversations. Everyone in them will see this message and that you wrote it.");
    });
});

describe("Forward", () => {
    test("waits for one choice", async () => {
        const w = draw();
        const forward = w.get("[data-testid='fw-confirm']");

        expect(forward.attributes("disabled")).toBeDefined();
        await forward.trigger("click");
        expect(w.emitted("confirm")).toBeUndefined();

        await w.setProps({ chosenRooms: [deckers] });
        expect(w.get("[data-testid='fw-confirm']").attributes("disabled")).toBeUndefined();
        await w.get("[data-testid='fw-confirm']").trigger("click");
        expect(w.emitted("confirm")).toHaveLength(1);
    });

    test("says Forwarding while the forwards are out, and asks nothing more", async () => {
        const w = draw({ chosen: [peggy], isSending: true });
        expect(w.get("[data-testid=fw-message]").attributes("disabled")).toBeDefined();

        expect(plain(w.get("[data-testid='fw-confirm']").text())).toBe("Forwarding");
        await w.get("[data-testid='fw-confirm']").trigger("click");
        expect(w.emitted("confirm")).toBeUndefined();
    });

    // Nothing is queued or sent again while chat cannot reach its server, so Forward waits, as Send
    // does, on the one connection owner's state; the state's own strip says why.
    test.each(["offline", "ourSide"] as const)("waits while chat cannot reach its server (%s), and asks nothing", async cause => {
        wrapper = mount(ForwardDialog, {
            props: { message: original(), chosen: [peggy], chosenRooms: [], query: "", results: null, roomResults: [], noteLimit: 2000 },
            attachTo: document.body,
            global: { provide: providedSession({ me: { personAliasGuid: me }, connection: cause }) }
        });
        const forward = wrapper.get("[data-testid='fw-confirm']");

        expect(forward.attributes("disabled")).toBeDefined();
        expect(plain(forward.text())).toBe("Forward");
        await forward.trigger("click");
        expect(wrapper.emitted("confirm")).toBeUndefined();
    });

    test("Cancel asks to close", async () => {
        const w = draw();

        await w.get("[data-testid='dialog-cancel']").trigger("click");

        expect(w.emitted("close")).toHaveLength(1);
    });

    // Every conversation refused, the dialog stays with the note: the reason is drawn inside it,
    // under the note and above the buttons, as Report's refusal is, since a notice under the scrim
    // would not be seen; Forward is ready again.
    test("a forward every conversation refused shows why in the line under the note, said at once, and Forward is ready again", async () => {
        const w = draw({ chosenRooms: [deckers], note: "For your list" });
        await nextTick();
        expect(w.find("[data-testid='fw-refused']").exists()).toBe(false);

        await w.setProps({ refusal: "Couldn't forward to Decker Group: Only leaders post here." });
        await nextTick();

        const refused = w.get("[data-testid='fw-refused']");
        expect(plain(refused.text())).toBe("Couldn't forward to Decker Group: Only leaders post here.");
        expect(refused.attributes("role")).toBeUndefined();
        expect(w.get("[data-testid='fw-message']").element.compareDocumentPosition(refused.element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
        expect(refused.element.compareDocumentPosition(w.get("[data-testid='fw-confirm']").element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
        expect(w.get("[data-testid='dialog'] [data-testid='announcer-assertive']").text()).toBe("Couldn't forward to Decker Group: Only leaders post here.");
        expect(w.get("[data-testid='fw-confirm']").attributes("disabled")).toBeUndefined();
    });

    // One failure is not an outage, so the dialog says what stopped the forward itself, unless the
    // whole chat's connection state shows and speaks for it; then it is let go for good, as a
    // notice is, since its words are not true once chat is back.
    test("a failure that stopped the forward is said in the same line while chat is connected, after any refusal, and let go once the connection's state speaks for it", async () => {
        const provide = providedSession({ me: { personAliasGuid: me } });
        const session = provide[Object.getOwnPropertySymbols(provide)[0] as unknown as keyof typeof provide];
        const refusal = "Couldn't forward to Decker Group: Only leaders post here.";
        const stopped = { text: "Couldn't forward to Prayer Team: Chat is having trouble right now.", error: { code: "rpc.timeout", severity: "failed" } };
        wrapper = mount(ForwardDialog, {
            props: { message: original(), chosen: [], chosenRooms: [prayerTeam], query: "", results: null, roomResults: [], noteLimit: 2000 },
            attachTo: document.body,
            global: { provide }
        });
        const w = wrapper;
        await nextTick();

        await w.setProps({ stopped });
        await nextTick();
        expect(plain(w.get("[data-testid='fw-refused']").text())).toBe(stopped.text);
        expect(w.get("[data-testid='dialog'] [data-testid='announcer-assertive']").text()).toBe(stopped.text);
        expect(w.get("[data-testid='fw-confirm']").attributes("disabled")).toBeUndefined();

        await w.setProps({ refusal });
        expect(plain(w.get("[data-testid='fw-refused']").text())).toBe(`${refusal} ${stopped.text}`);
        expect(w.emitted("dismissStopped")).toBeUndefined();

        (session.connection as unknown as { value: unknown }).value = { cause: "ourSide", isFirstLoad: false, isTrying: false };
        await nextTick();
        expect(plain(w.get("[data-testid='fw-refused']").text())).toBe(refusal);
        expect(w.emitted("dismissStopped")).toHaveLength(1);
    });

    // One refusal line for every view that says why inside itself, as Report and the editor do:
    // its look is the token sheet's one rule, and the dialog keeps only where the line stands.
    test("the refusal line is the sheet's one refusal line, the dialog keeping only its place", async () => {
        const w = draw({ chosenRooms: [deckers], refusal: "Couldn't forward to Decker Group: Only leaders post here." });
        await nextTick();

        expect(w.get("[data-testid='fw-refused']").classes()).toContain("chat-refusal");
        const sheet = readFileSync(resolve(__dirname, "../../../../../../RockWeb/Styles/Blocks/Communication/Chat/chat.css"), "utf8");
        const shared = /\n\.chat-refusal\s*\{([^}]*)\}/.exec(sheet)?.[1] ?? "";
        expect(shared).toMatch(/color:\s*var\(--chat-danger-ink\)/);
        expect(shared).toMatch(/font-size:\s*var\(--chat-fs-small\)/);
        const own = readFileSync(resolve(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/forwardDialog.partial.obs"), "utf8");
        expect(own).not.toMatch(/--chat-danger-ink/);
    });
});

describe("the choices and the note, the owner's", () => {
    test("hands the picker the channels found and asks for a channel chosen", async () => {
        const w = draw({ query: "pr", roomResults: [prayerTeam], results: [] });
        (w.get("[data-testid='fw-input']").element as HTMLInputElement).focus();
        await w.get("[data-testid='fw-input']").trigger("focus");

        await w.get("[data-testid='fw-option']").trigger("mousedown");

        expect(w.emitted("chooseRoom")).toEqual([[prayerTeam]]);
    });

    test("hands the picker a group found, drawn with its paired faces, and asks for it chosen", async () => {
        const w = draw({ query: "pete", roomResults: [petesGroup], results: [] });
        (w.get("[data-testid='fw-input']").element as HTMLInputElement).focus();
        await w.get("[data-testid='fw-input']").trigger("focus");

        const option = w.get("[data-testid='fw-option']");
        expect(option.find("[data-testid='group-face']").exists()).toBe(true);
        expect(plain(option.get(".chat-pk-o-main b").text())).toBe("Pete and Ted");
        expect(plain(option.get("[data-testid='fw-option-kind']").text())).toBe("Group message");
        await option.trigger("mousedown");

        expect(w.emitted("chooseRoom")).toEqual([[petesGroup]]);
    });

    test("asks for the typed name and the note as they change", async () => {
        const w = draw();

        await w.get("[data-testid='fw-input']").setValue("pe");
        await w.get("[data-testid='fw-message']").setValue("Can we help?");

        expect(w.emitted("query")).toEqual([["pe"]]);
        expect(w.emitted("update:note")).toEqual([["Can we help?"]]);
    });

    // As New message's To does: while the whole chat's state shows, it speaks for a search the
    // connection failed, so the list waits in one short line with no Try again, and the name is
    // searched again once chat is back, never left saying the search failed.
    test("a search the connection failed waits quietly under the state, and is searched again once chat is back", async () => {
        const provide = providedSession({ me: { personAliasGuid: me }, connection: "offline" });
        const session = provide[Object.getOwnPropertySymbols(provide)[0] as unknown as keyof typeof provide];
        const retry = jest.fn();
        wrapper = mount(ForwardDialog, {
            props: { message: original(), chosen: [], chosenRooms: [], query: "pe", results: null, roomResults: [], noteLimit: 2000, searchFailure: { code: "rpc.transport", severity: "failed" }, retry },
            attachTo: document.body,
            global: { provide }
        });
        (wrapper.get("[data-testid='fw-input']").element as HTMLInputElement).focus();
        await wrapper.get("[data-testid='fw-input']").trigger("focus");

        expect(wrapper.find("[data-testid='fw-search-error']").exists()).toBe(false);
        expect(plain(wrapper.get("[data-testid='fw-none']").text())).toBe("This will load when chat is back online.");
        expect(wrapper.findAll("button").some(b => plain(b.text()) === "Try again")).toBe(false);

        (session.connection as unknown as { value: unknown }).value = { cause: "ok", isFirstLoad: false, isTrying: false };
        await nextTick();

        expect(retry).toHaveBeenCalledTimes(1);
    });

    // What the list says is said once as it changes; writing the note changes nothing in the list.
    test("a held search's list is said once, not again with each letter of the note", async () => {
        const provide = providedSession({ me: { personAliasGuid: me }, connection: "offline" });
        wrapper = mount(ForwardDialog, {
            props: { message: original(), chosen: [], chosenRooms: [], query: "pe", results: [], roomResults: [], noteLimit: 2000, searchFailure: { code: "rpc.transport", severity: "failed" } },
            attachTo: document.body,
            global: { provide }
        });
        const picker = wrapper.findComponent(PeoplePicker);
        const saidBefore = picker.emitted("announce")?.length ?? 0;

        for (const note of ["F", "Fo", "For"]) {
            await wrapper.setProps({ note });
        }

        expect(picker.emitted("announce")?.length ?? 0).toBe(saidBefore);
    });

    test("a search that failed for its own reason says so beside Try again, and is not searched again on its own", async () => {
        const provide = providedSession({ me: { personAliasGuid: me } });
        const retry = jest.fn();
        wrapper = mount(ForwardDialog, {
            props: { message: original(), chosen: [], chosenRooms: [], query: "pe", results: null, roomResults: [], noteLimit: 2000, searchFailure: { code: "rpc.internal", severity: "failed" }, retry },
            attachTo: document.body,
            global: { provide }
        });
        (wrapper.get("[data-testid='fw-input']").element as HTMLInputElement).focus();
        await wrapper.get("[data-testid='fw-input']").trigger("focus");

        expect(plain(wrapper.get("[data-testid='fw-search-error']").text())).toContain("Couldn't search people.");
        expect(retry).not.toHaveBeenCalled();
    });

    test("the last chip fills To after four deliveries, with an unanswered note locked until Cancel", () => {
        const w = draw({ sentNames: ["Prayer", "Facilities", "Youth", "Office"], chosen: [peggy], isNoteLocked: true });
        expect(w.find("[data-testid='fw-input']").exists()).toBe(false);
        expect(w.get("[data-testid='fw-message']").attributes("disabled")).toBeDefined();
        expect(w.get("[data-testid='fw-locked']").text()).toContain("Cancel");
        expect(w.get("[data-testid='fw-confirm']").attributes("disabled")).toBeUndefined();
    });

    test("at five choices the typing goes", () => {
        const w = draw({ chosenRooms: [deckers, prayerTeam], chosen: [peggy, ted, { ...ted, person_alias_guid: "a0000005-0000-4000-8000-000000000000", nick_name: "Emily", last_name: "Gray" }] });

        expect(w.find("[data-testid='fw-input']").exists()).toBe(false);
        expect(w.findAll("[data-testid='fw-chip']")).toHaveLength(5);
    });
});

// The shell redraws with every message, its sidebar's rows replaced as they sort again. Drawn from
// the forward's own owner, as the shell draws it, none of that may move the mark or pick.
describe("messages landing while a name is typed", () => {
    const carl: PersonRow = { person_alias_guid: "a0000006-0000-4000-8000-000000000000", nick_name: "Carl", last_name: "Cole", avatar_url: null };
    const cindy: PersonRow = { person_alias_guid: "a0000007-0000-4000-8000-000000000000", nick_name: "Cindy", last_name: "Decker", avatar_url: null };
    const garza: PersonRow = { person_alias_guid: "a0000008-0000-4000-8000-000000000000", nick_name: "Pete", last_name: "Garza", avatar_url: null };

    /** A sidebar row of the reader's, a direct message where a person is given. */
    function sidebarRow(channelId: string, title: string, person?: PersonRow): SidebarRow {
        return { channel_id: channelId, name: person ? null : title, title, icon_url: null, is_public: false, is_member: true, room_kind: person ? "person" : "channel", dm_people: person ? [person] : null, dm_other_count: person ? 1 : null } as SidebarRow;
    }

    const staff = sidebarRow("c0000007-0000-4000-8000-000000000000", "Staff");
    const youth = sidebarRow("c0000008-0000-4000-8000-000000000000", "Youth");

    /** The dialog over its owner, each people search answered by hand, and a message that lands by sorting the rows anew. */
    function drawOwned(first: SidebarRow[]): { w: VueWrapper, forwards: Forwards, type: (text: string) => Promise<void>, press: (key: string) => Promise<void>, answer: (people: PersonRow[]) => Promise<void>, land: () => Promise<void> } {
        const rows = shallowRef(first);
        const asks: ((people: PersonRow[]) => void)[] = [];
        const forwards = createForwards({
            mask: platformMask,
            revisions: new MessageRevisions(),
            searchPeople: () => new Promise(resolve => asks.push(people => resolve({ ok: true, people }))),
            rooms: () => rows.value,
            reach: async () => ({ ok: true, channelId: staff.channel_id }),
            send: async () => ({ ok: true }),
            discard: () => undefined,
            notify: () => undefined,
            noteLimit: () => 2000,
            isConnectionDown: () => false,
            searchPause: 0
        });
        forwards.ask(staff.channel_id, original());

        const settle = async (): Promise<void> => {
            for (let i = 0; i < 4; i++) {
                await new Promise(resolve => setTimeout(resolve, 0));
            }
        };
        const shell = defineComponent(() => () => h(ForwardDialog, {
            // the sidebar beside it draws the same rows, so the shell redraws with them
            "data-rows": rows.value.map(row => row.channel_id).join(),
            message: forwards.state.message,
            chosen: forwards.state.chosen,
            chosenRooms: forwards.state.chosenRooms,
            query: forwards.state.query,
            results: forwards.results(),
            roomResults: forwards.roomResults(),
            isSearching: forwards.isSearching(),
            note: forwards.state.note,
            noteLimit: 2000,
            onQuery: forwards.setQuery,
            onChoose: forwards.choose,
            onChooseRoom: forwards.chooseRoom,
            "onUpdate:note": (note: string) => forwards.state.note = note
        }));
        const w = mount(shell, { attachTo: document.body, global: { provide: providedSession({ me: { personAliasGuid: me } }) } });
        wrapper = w;
        const input = (): HTMLInputElement => w.get("[data-testid='fw-input']").element as HTMLInputElement;
        input().focus();
        return {
            w,
            forwards,
            type: async text => {
                await w.get("[data-testid='fw-input']").setValue(text);
                await settle();
            },
            press: async key => {
                await w.get("[data-testid='fw-input']").trigger("keydown", { key });
                await settle();
            },
            answer: async people => {
                asks.shift()?.(people);
                await settle();
            },
            land: async () => {
                rows.value = [...rows.value].reverse();
                await settle();
            }
        };
    }

    test("the person the arrows marked is the one Enter picks", async () => {
        const { forwards, type, press, answer, land } = drawOwned([staff, youth]);
        await type("pete");
        await answer([pete, garza]);
        await press("ArrowDown");

        await land();
        await press("Enter");

        expect(forwards.state.chosen).toEqual([garza]);
    });

    test("an Enter waiting for its answer picks from that answer, never from the last one", async () => {
        const { forwards, type, press, answer, land } = drawOwned([staff, youth]);
        await type("c");
        await answer([carl, cindy]);
        await type("cindy");
        await press("Enter");

        await land();
        expect(forwards.state.chosen).toEqual([]);

        await answer([cindy]);
        expect(forwards.state.chosen).toEqual([cindy]);
    });

    test("a conversation that moves up the sidebar does not take the mark from the one it is on", async () => {
        const carlDm = sidebarRow("c0000009-0000-4000-8000-000000000000", "Carl Cole", carl);
        const cindyDm = sidebarRow("c000000a-0000-4000-8000-000000000000", "Cindy Decker", cindy);
        const { forwards, type, press, answer, land } = drawOwned([carlDm, cindyDm]);
        await type("c");
        await answer([carl, cindy]);

        await land();
        await press("Enter");

        expect(forwards.state.chosenRooms.map(one => one.name)).toEqual(["Carl Cole"]);
    });

    test("what was found is said once, not again as messages land or the note is written", async () => {
        const { w, forwards, type, answer, land } = drawOwned([staff, youth]);
        await type("pete");
        await answer([pete, garza]);
        const picker = w.findComponent(PeoplePicker);
        expect(picker.emitted("announce")).toEqual([["2 people found"]]);

        await land();
        forwards.state.note = "For";
        await nextTick();

        expect(picker.emitted("announce")).toEqual([["2 people found"]]);
    });

    // Conversations are offered at once and the people a moment later, so the mark is often moved,
    // and Enter pressed, before the answer lands.
    test("the conversation the arrows marked before the people were answered is the one a waiting Enter picks", async () => {
        const carlDm = sidebarRow("c0000009-0000-4000-8000-000000000000", "Carl Cole", carl);
        const cindyDm = sidebarRow("c000000a-0000-4000-8000-000000000000", "Cindy Decker", cindy);
        const { forwards, type, press, answer } = drawOwned([carlDm, cindyDm]);
        await type("c");
        await press("ArrowDown");
        await press("Enter");
        expect(forwards.state.chosenRooms).toEqual([]);

        await answer([carl, cindy]);

        expect(forwards.state.chosenRooms.map(one => one.name)).toEqual(["Cindy Decker"]);
    });
});

test("the hint names all three choices until the first chip, with results clear of the actions", async () => {
    const w = draw();
    expect(w.get("[data-testid=fw-input]").attributes("placeholder")).toBe("Search channels, people and groups");
    expect(w.get(".chat-pk").classes()).toContain("is-list-above");
    await w.setProps({ chosenRooms: [deckers] });
    expect(w.get("[data-testid=fw-input]").attributes("placeholder")).toBe("");
});
