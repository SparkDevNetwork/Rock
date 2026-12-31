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
// A report's case page is a Rock detail block: its title names the person, its labels say what
// the case is about and where it stands, the facts sit on the left and the one conversation the
// case keeps on the right, the moderator's actions sit in the footer, and the reports and what
// moderators did follow as grids. What members wrote is anyone's input, so it is shown as text,
// exactly as written: markup is never drawn and a Lava tag is never run.
/* eslint-disable @typescript-eslint/naming-convention */
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import { defineComponent, h, PropType } from "vue";
import { PanelAction } from "@Obsidian/Types/Controls/panelAction";

const mockConfig: Record<string, unknown> = { caseId: 123, canAct: true, listUrl: null, errorMessage: null };
const mockInvoke = jest.fn();

jest.mock("@Obsidian/Utility/block", () => ({
    useConfigurationValues: () => mockConfig,
    useInvokeBlockAction: () => mockInvoke
}));

// Rock's grid reads its page's block and preferences, which a test has none of. The stand-in
// below reads its columns as Rock's does: a column's #format slot, taken from the column node's
// children, draws each of its cells, so what the page puts in that slot is what a test sees;
// any other column draws its field as text, as Rock's text and person cells do.
jest.mock("@Obsidian/Controls/grid", () => {
    // eslint-disable-next-line @typescript-eslint/no-var-requires
    const { defineComponent: define, h: draw } = require("vue");
    type ColumnNode = { props?: Record<string, string> | null, children?: Record<string, unknown> | null };
    const column = define({ render: () => null });
    const asText = (value: unknown): string => typeof value === "object" && value !== null
        ? `${(value as Record<string, string>).nickName} ${(value as Record<string, string>).lastName}`
        : String(value ?? "");
    const grid = define({
        props: {
            title: { type: String, default: "" },
            data: { type: Object, default: () => ({ rows: [] }) }
        },
        setup(props: { title: string, data: { rows: Record<string, unknown>[] } }, { slots }: { slots: Record<string, () => ColumnNode[]> }) {
            return () => {
                const columns = (slots.default?.() ?? []).filter(node => node.props?.name);
                return draw("div", { class: "grid-stub", "data-title": props.title },
                    props.data.rows.map(row => draw("div", { class: "grid-row" }, columns.map(node => {
                        const name = node.props?.name ?? "";
                        const format = node.children?.["format"] as ((p: Record<string, unknown>) => unknown) | undefined;
                        return draw("span", { class: `grid-cell-${name}` }, format
                            ? [draw(format, { row, column: { name, field: node.props?.field } })]
                            : asText(row[node.props?.field ?? name]));
                    }))));
            };
        }
    });

    return { __esModule: true, default: grid, Column: column, DateTimeColumn: column, PersonColumn: column, TextColumn: column };
});

import ChatReportDetail from "../../../src/Communication/Chat/chatReportDetail.obs";

/** Draws its default slot and nothing of its own, for Rock's page controls. */
const slotOnly = defineComponent({
    setup(_, { slots }) {
        return () => h("div", slots.default?.());
    }
});

/**
 * Rock's detail block as far as this page uses it: the title, the labels in the header, the
 * view, the footer's actions as buttons and its secondary zone.
 */
const detailBlock = defineComponent({
    props: {
        title: { type: String, default: "" },
        labels: { type: Array as PropType<PanelAction[]>, default: () => [] },
        footerActions: { type: Array as PropType<PanelAction[]>, default: () => [] }
    },
    setup(props, { slots }) {
        return () => h("div", { class: "detail-block" }, [
            h("h1", { class: "panel-title" }, props.title),
            h("div", { class: "panel-labels" }, props.labels.map(l => h("span", { class: `label label-${l.type}` }, l.title))),
            h("div", { class: "panel-body" }, slots.view?.()),
            h("div", { class: "footer-actions" }, props.footerActions.map(a => h("button", {
                class: `btn btn-${a.type}`,
                onClick: (e: Event) => a.handler?.(e)
            }, a.title))),
            h("div", { class: "footer-secondary-actions" }, slots.footerSecondaryActions?.())
        ]);
    }
});

const untrusted = "<img src=x onerror=\"alert(1)\"><b>bold</b> {{ 'Lava' | Upcase }} {% execute %}x{% endexecute %}";

const cindy = { idKey: "c1", nickName: "Cindy", lastName: "Decker", photoUrl: "/c.png" };
const ted = { idKey: "t1", nickName: "Ted", lastName: "Decker", photoUrl: "/t.png" };
const elena = { idKey: "e1", nickName: "Elena", lastName: "Alvarez", photoUrl: "/e.png" };
const monica = { idKey: "m1", nickName: "Monica", lastName: "Flores", photoUrl: "/m.png" };
const jim = { idKey: "j1", nickName: "Jim", lastName: "Simmons", photoUrl: "/j.png" };
const alisha = { idKey: "a1", nickName: "Alisha", lastName: "Marble", photoUrl: "/a.png" };

function message(id: number, senderName: string, minute: string, text: string, isSubject = false): Record<string, unknown> {
    return { id, senderName, senderPhotoUrl: "/p.png", createdAt: `2026-12-04T13:${minute}:00`, text, isSubject, piecesJson: null, blocksJson: null, attachmentsJson: null };
}

/** An open message case with one report, its times in the organization's zone as Rock sends them. */
function openCase(): Record<string, unknown> {
    return {
        id: 123,
        isMessage: true,
        subject: cindy,
        subjectUrl: "/Person/42",
        room: "Decker Group",
        isChannel: true,
        status: "Open",
        isOpen: true,
        isRemoved: false,
        isFromModerator: false,
        openedAt: "2026-12-04T14:07:00",
        snapshot: [
            message(1, "Marco Alvarez", "52", "Thanks everyone for the meals this week."),
            message(2, "Ted Decker", "58", "Can we keep this thread to the meal schedule?"),
            message(3, "Cindy Decker", "59", "Nobody asked you, Ted.", true)
        ],
        reports: [{ reporter: ted, reason: "Harassment or Bullying", note: "She keeps bringing this up.", createdAt: "2026-12-04T14:07:00" }],
        events: [],
        banListUrl: "/page/113?GroupId=9"
    };
}

function removedCase(): Record<string, unknown> {
    return {
        ...openCase(),
        status: "Removed",
        isOpen: false,
        isRemoved: true,
        events: [{ action: "Removed", by: alisha, at: "2026-12-04T14:12:00" }],
        handledBy: alisha,
        handledAt: "2026-12-04T14:12:00"
    };
}

/** An open case whose person a moderator banned from chat; the case itself is still unanswered. */
function bannedOpenCase(): Record<string, unknown> {
    return {
        ...openCase(),
        events: [{ action: "Banned", by: alisha, at: "2026-12-04T14:15:00" }],
        handledBy: null,
        handledAt: null
    };
}

function personCase(): Record<string, unknown> {
    return {
        ...openCase(),
        isMessage: false,
        subject: jim,
        snapshot: [],
        reports: [{ reporter: ted, reason: "Spam", note: "He sends me the same link.", createdAt: "2026-12-04T13:16:00" }]
    };
}

function threeReporters(): Record<string, unknown> {
    return {
        ...openCase(),
        reports: [
            { reporter: ted, reason: "Harassment or Bullying", note: "She keeps bringing this up.", createdAt: "2026-12-04T14:07:00" },
            { reporter: elena, reason: "Harassment or Bullying", note: null, createdAt: "2026-12-04T14:20:00" },
            { reporter: monica, reason: "Inappropriate", note: "Not the place for it.", createdAt: "2026-12-04T15:02:00" }
        ]
    };
}

let wrapper: VueWrapper | null = null;

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    mockInvoke.mockReset();
    mockConfig.canAct = true;
});

async function draw(bag: Record<string, unknown>): Promise<VueWrapper> {
    mockInvoke.mockResolvedValue({ isSuccess: true, data: bag });
    wrapper = mount(ChatReportDetail, {
        attachTo: document.body,
        global: {
            stubs: {
                DetailBlock: detailBlock,
                NotificationBox: slotOnly,
                LoadingIndicator: slotOnly
            }
        }
    });
    await flushPromises();
    return wrapper;
}

/** The value list's facts, title to text. */
function facts(w: VueWrapper): Record<string, string> {
    const titles = w.findAll("dt").map(d => d.text());
    const values = w.findAll("dd").map(d => d.text());
    return Object.fromEntries(titles.map((t, i) => [t, values[i]]));
}

function footer(w: VueWrapper): string[] {
    return w.findAll(".footer-actions button").map(b => `${b.text()} (${b.classes().find(c => c.startsWith("btn-"))})`);
}

describe("an open message case", () => {
    test("is titled for the person and labelled Message and Open", async () => {
        const w = await draw(openCase());

        expect(w.get(".panel-title").text()).toBe("Cindy Decker Chat Report");
        expect(w.findAll(".panel-labels .label").map(l => `${l.text()} ${l.classes().join(" ")}`))
            .toEqual(["Message label label-type", "Open label label-info"]);
    });

    test("lists its facts, the author linked to their profile and times in the organization's zone", async () => {
        const w = await draw(openCase());

        expect(facts(w)).toEqual({
            "Message By": "Cindy Decker",
            "Room": "Decker Group",
            "Reason": "Harassment or Bullying",
            "Reported": "12/4/2026 2:07 PM",
            "Reports": "1",
            "Handled By": "Not handled yet"
        });
        expect(w.get("dd a").attributes("href")).toBe("/Person/42");
    });

    test("draws the case's one conversation, the reported message marked", async () => {
        const w = await draw(openCase());

        const rows = w.findAll(".chat-report-message");
        expect(rows.map(r => r.get(".chat-report-message-name").text())).toEqual(["Marco Alvarez", "Ted Decker", "Cindy Decker"]);
        expect(rows[2].classes()).toContain("is-subject");
        expect(rows[2].get(".label").text()).toBe("Reported");
        // Rock's warning label is the row's own amber, which nobody can read on it.
        expect(rows[2].get(".label").classes()).toContain("label-default");
        expect(rows[0].get(".chat-report-message-time").text()).toBe("12/4/2026 1:52 PM");
        expect(w.text()).toContain("The reported message and the 2 before it, as members saw them when it was reported.");
    });

    // The page holds no link to a file, so a photo is its still preview with its name and size.
    test("draws a photo and a file in the conversation as their summaries", async () => {
        const preview = "data:image/webp;base64,UklGRhYAAABXRUJQVlA4IAoAAAAwAQCdASoBAAEAAkA=";
        const bag = openCase();
        bag.snapshot = [{
            ...message(3, "Cindy Decker", "59", "Look at this.", true),
            attachmentsJson: JSON.stringify([
                { id: "d0000000-0000-4000-8000-000000000001", key: "t/d0000000-0000-4000-8000-000000000001", kind: "image", name: "party.jpg", size: 2_400_000, type: "image/jpeg", width: 800, height: 600, preview },
                { id: "d0000000-0000-4000-8000-000000000002", key: "t/d0000000-0000-4000-8000-000000000002", kind: "file", name: "list.pdf", size: 1_400_000, type: "application/pdf", width: null, height: null }
            ])
        }];
        const w = await draw(bag);

        const files = w.get(".chat-report-message.is-subject .chat-attach");
        const summaries = files.findAll("[data-testid='attachment-summary']");
        expect(summaries.map(s => s.text())).toEqual(["party.jpg2.3 MB", "list.pdf1.3 MB"]);
        expect(summaries[0].get("[data-testid='attachment-summary-preview']").attributes("src")).toBe(preview);
        expect(files.find(".chat-attach-blur").exists()).toBe(false);
        expect(files.findAll("a")).toHaveLength(0);
    });

    describe("the reported message's files", () => {
        const file = (id: string, name: string): Record<string, unknown> => ({ id, key: `t/${id}`, kind: "file", name, size: 1_400_000, type: "application/pdf", width: null, height: null });
        const opener = "[data-testid='attachment-open']";
        const problem = "[data-testid='attachment-open-problem']";

        async function drawFiles(): Promise<VueWrapper> {
            const bag = openCase();
            bag.snapshot = [
                { ...message(2, "Ted Decker", "58", "Before.", false), attachmentsJson: JSON.stringify([file("f2", "before.pdf")]) },
                {
                    ...message(3, "Cindy Decker", "59", "Look at this.", true),
                    attachmentsJson: JSON.stringify([file("f3", "list.pdf")]),
                    quotedJson: JSON.stringify({ id: 40, kind: "forward", sender_nick_name: "Ted", sender_last_name: "Decker", body: "Words", visibility: "visible", attachments: [file("f4", "plan.pdf")] })
                }
            ];

            return draw(bag);
        }

        afterEach(() => jest.restoreAllMocks());

        test("open from their names, its own and a forwarded one, and those of messages before it do not", async () => {
            const w = await drawFiles();
            expect(w.findAll(opener).map(one => [one.element.tagName, one.attributes("aria-label")])).toEqual([["BUTTON", "Open list.pdf"], ["BUTTON", "Open plan.pdf"]]);

            const tab = { opener: window, location: { replace: jest.fn() }, close: jest.fn() };
            jest.spyOn(window, "open").mockReturnValue(tab as unknown as Window);
            mockInvoke.mockResolvedValueOnce({ isSuccess: true, statusCode: 200, data: "https://files.example/list?token=made-up" });
            await w.get(opener).trigger("click");
            await flushPromises();

            expect(mockInvoke).toHaveBeenLastCalledWith("GetFileLink", { caseId: 123, fileId: "f3" });
            expect(tab.location.replace).toHaveBeenCalledWith("https://files.example/list?token=made-up");
            expect(tab.opener).toBeNull();
            expect(w.html()).not.toContain("made-up");
        });

        test.each([
            ["gone", (): Promise<unknown> => Promise.resolve({ isSuccess: false, statusCode: 404, errorMessage: "This file is no longer kept." }), "This file is no longer kept."],
            ["unanswered", (): Promise<unknown> => Promise.reject(new Error("offline")), "This file could not be opened. Try again in a few minutes."]
        ])("say beside the name when one is %s", async (_name, answer, words) => {
            const w = await drawFiles();
            // There before its words, or a screen reader may not hear them.
            const spoken = w.get("[data-testid='announcer-assertive']");
            expect(spoken.text()).toBe("");
            const tab = { opener: window, location: { replace: jest.fn() }, close: jest.fn() };
            jest.spyOn(window, "open").mockReturnValue(tab as unknown as Window);
            mockInvoke.mockImplementationOnce(answer);
            await w.get(opener).trigger("click");
            await flushPromises();

            expect(w.findAll(problem).map(one => one.text())).toEqual([words]);
            expect(spoken.text()).toBe(words);
            expect(tab.close).toHaveBeenCalled();
            expect(tab.location.replace).not.toHaveBeenCalled();
        });
    });

    // A forward's words are another message's, frozen in its card, so a forward reported with no
    // note of its own shows the moderator what was forwarded, in the chat's own card, as a link to
    // nowhere: the case page is not a room the original could open in.
    test("draws a reported forward's card, the words it carried and their author, with nothing to open", async () => {
        const bag = openCase();
        bag.snapshot = [{
            ...message(3, "Cindy Decker", "59", null as unknown as string, true),
            quotedJson: JSON.stringify({
                id: 40, kind: "forward", room_name: null, person_alias_guid: "a0000002-0000-4000-8000-000000000000",
                sender_nick_name: "Ted", sender_last_name: "Decker", sender_avatar_url: null,
                body: "The words that were forwarded.", pieces: null, attachments: null,
                visibility: "visible", visibility_notice: null, created_at: "2026-12-04T12:00:00Z", deleted_at: null
            })
        }];
        const w = await draw(bag);

        const card = w.get(".chat-report-message.is-subject [data-testid='forward-card']");
        expect(card.get("[data-testid='forward-card-body']").text()).toBe("The words that were forwarded.");
        expect(card.get("[data-testid='forward-card-author']").text()).toBe("Ted Decker");
        expect(card.find("[data-testid='forward-card-link']").exists()).toBe(false);
    });

    test("offers Remove Message first, then Dismiss, and Ban from Chat on the right, never Reopen", async () => {
        const w = await draw(openCase());

        expect(footer(w)).toEqual(["Remove Message (btn-primary)", "Dismiss (btn-default)"]);
        const ban = w.get(".footer-secondary-actions a");
        expect(ban.text()).toBe("Ban from Chat");
        expect(ban.attributes("href")).toBe("/page/113?GroupId=9");
        expect(w.text()).not.toContain("Reopen");
        expect(w.text()).not.toContain("Ban in this room");
    });

    test("lists its reports in a grid and draws no History while no moderator has acted", async () => {
        const w = await draw(openCase());

        const reports = w.get(".grid-stub[data-title='Reports']");
        expect(reports.findAll(".grid-row")).toHaveLength(1);
        expect(reports.get(".grid-cell-reporter").text()).toBe("Ted Decker");
        expect(w.find(".grid-stub[data-title='History']").exists()).toBe(false);
    });

    test("shows nothing to act with to someone who may only read", async () => {
        mockConfig.canAct = false;
        const w = await draw(openCase());

        expect(footer(w)).toEqual([]);
        expect(w.find(".footer-secondary-actions a").exists()).toBe(false);
    });
});

// A bot's post names the bot as its author, so the case says who really posted it, under the post.
describe("a case about a bot's post", () => {
    function botCase(): Record<string, unknown> {
        return {
            ...openCase(),
            subject: { idKey: "b1", nickName: "Chip", lastName: "", photoUrl: "/b.png" },
            snapshot: [message(3, "Chip", "59", "Prayer meeting tonight at 7:00.", true)],
            botPostedBy: "Posted by Ted Decker as Chip"
        };
    }

    test("says who really posted it under the reported message", async () => {
        const w = await draw(botCase());

        const subject = w.get(".chat-report-message.is-subject");
        expect(subject.get("[data-testid='report-bot-posted-by']").text()).toBe("Posted by Ted Decker as Chip");
    });

    test("draws the server's words exactly as written", async () => {
        const w = await draw({ ...botCase(), botPostedBy: `Posted by ${untrusted} as Chip` });

        const line = w.get("[data-testid='report-bot-posted-by']");
        expect(line.text()).toBe(`Posted by ${untrusted} as Chip`);
        expect(line.find("img, b").exists()).toBe(false);
    });

    test("a person's message says nothing more", async () => {
        const w = await draw(openCase());

        expect(w.find("[data-testid='report-bot-posted-by']").exists()).toBe(false);
    });

    // As chat draws a bot's post: its name with the Bot tag, in the one pill recipe, on each of
    // the bot's messages the case kept, the reported one and those around it; a person's has none.
    test("tags each of the bot's messages Bot beside its name, as chat does, and a person's not", async () => {
        const w = await draw({
            ...botCase(),
            snapshot: [
                { ...message(1, "Chip", "57", "Doors open at 6:30."), isBot: true },
                message(2, "Cindy Decker", "58", "Thanks!"),
                { ...message(3, "Chip", "59", "Prayer meeting tonight at 7:00.", true), isBot: true }
            ]
        });

        const rows = w.findAll(".chat-report-message");
        const tags = rows.map(row => row.find("[data-testid='report-bot-tag']"));
        expect(tags.map(tag => tag.exists())).toEqual([true, false, true]);
        expect(tags[0].text()).toBe("Bot");
        expect(tags[0].classes()).toEqual(expect.arrayContaining(["chat-badge", "is-tag"]));
        expect(tags[0].element.previousElementSibling?.classList.contains("chat-report-message-name")).toBe(true);
    });

    // A bot is never banned from chat: Rock sends no ban list for it, so nothing offers one.
    test("offers no Ban from Chat for a bot", async () => {
        const w = await draw({ ...botCase(), banListUrl: null });

        expect(footer(w).some(action => action.startsWith("Ban from Chat"))).toBe(false);
        expect(w.find(".footer-secondary-actions a").exists()).toBe(false);
    });
});

describe("after Remove Message", () => {
    test("Restore Message replaces Remove and Dismiss, and the case reads Removed", async () => {
        const w = await draw(openCase());
        mockInvoke.mockResolvedValue({ isSuccess: true, data: removedCase() });

        await w.get(".footer-actions button.btn-primary").trigger("click");
        await flushPromises();

        expect(mockInvoke).toHaveBeenLastCalledWith("Act", { caseId: 123, action: "remove" });
        expect(footer(w)).toEqual(["Restore Message (btn-default)"]);
        expect(w.findAll(".panel-labels .label").map(l => l.text())).toEqual(["Message", "Removed"]);
        expect(w.get(".panel-labels .label-danger").text()).toBe("Removed");
    });

    test("marks the message removed and says what members see in its place", async () => {
        const w = await draw(removedCase());

        const subject = w.get(".chat-report-message.is-subject");
        expect(subject.get(".label").text()).toBe("Removed");
        expect(subject.text()).toContain("Members see \"Removed by a moderator.\" in its place.");
    });

    test("names who handled it and when, and lists the act in History", async () => {
        const w = await draw(removedCase());

        expect(facts(w)["Handled By"]).toBe("Alisha Marble, 12/4/2026 2:12 PM");
        const history = w.get(".grid-stub[data-title='History']");
        expect(history.findAll(".grid-row")).toHaveLength(1);
        expect(history.get(".grid-cell-action").text()).toBe("Removed");
        expect(history.get(".grid-cell-by").text()).toBe("Alisha Marble");
    });
});

describe("a message edited after it was reported", () => {
    function editedCase(isRemoved: boolean): Record<string, unknown> {
        return {
            ...removedCase(),
            isRemoved,
            status: isRemoved ? "Removed" : "Restored",
            removedMessage: message(3, "Cindy Decker", "59", "Nobody likes you, Ted.", true)
        };
    }

    /** What the case is about, each time it is drawn: its mark and its words. */
    function subjects(w: VueWrapper): string[][] {
        return w.findAll(".chat-report-message.is-subject").map(m => [m.get(".label").text(), m.get(".chat-report-message-body").text()]);
    }

    test("shows the words as reported, then the words that restoring brings back", async () => {
        const w = await draw(editedCase(true));

        const [reported, removed] = subjects(w);
        expect(subjects(w)).toHaveLength(2);
        expect(reported[0]).toBe("Reported");
        expect(reported[1]).toContain("Nobody asked you, Ted.");
        expect(reported[1]).not.toContain("Members see");
        expect(removed[0]).toBe("Removed");
        expect(removed[1]).toContain("Nobody likes you, Ted.");
        expect(removed[1]).toContain("Members see \"Removed by a moderator.\" in its place.");
        expect(w.text()).toContain("The reported message and the 2 before it, as members saw them when it was reported. "
            + "It was edited before it was removed, and restoring it brings back the words marked Removed.");
    });

    test("marks the words that came back once it is restored", async () => {
        const w = await draw(editedCase(false));

        expect(subjects(w).map(([mark]) => mark)).toEqual(["Reported", "Restored"]);
        expect(w.text()).toContain("the words marked Restored were brought back.");
        expect(w.text()).not.toContain("Members see");
        expect(w.find(".grid-cell-removedText").exists()).toBe(false);
    });

    test("lists in History the words of a removal that the conversation does not show", async () => {
        const w = await draw({
            ...editedCase(true),
            events: [
                { action: "Removed", by: alisha, at: "2026-12-04T14:12:00", removedMessage: message(3, "Cindy Decker", "59", untrusted, true) },
                { action: "Restored", by: ted, at: "2026-12-04T14:20:00" },
                { action: "Removed", by: alisha, at: "2026-12-04T14:30:00" }
            ]
        });

        const cells = w.findAll(".grid-stub[data-title='History'] .grid-cell-removedText");
        expect(cells.map(c => c.text())).toEqual([untrusted, "", ""]);
        expect(cells[0].find("img, b").exists()).toBe(false);
        expect(w.text()).toContain("brings back the words marked Removed. History has the words of the other removals.");
    });

    test("names whom a removed message mentions in History, never the mention's code", async () => {
        const pieces = [{ type: "text", text: "Ask " }, { type: "mention", text: "@Ted Decker", person_alias_guid: "a0000001-0000-4000-8000-000000000000" }, { type: "text", text: " why he left." }];
        const w = await draw({
            ...editedCase(true),
            events: [
                {
                    action: "Removed", by: alisha, at: "2026-12-04T14:12:00",
                    removedMessage: { ...message(3, "Cindy Decker", "59", "Ask <@a0000001-0000-4000-8000-000000000000> why he left.", true), piecesJson: JSON.stringify(pieces) }
                },
                { action: "Removed", by: alisha, at: "2026-12-04T14:30:00" }
            ]
        });

        expect(w.findAll(".grid-cell-removedText")[0].text()).toBe("Ask @Ted Decker why he left.");
    });

    test("draws the point a kept message gave as members saw it, and none for a case kept without one", async () => {
        const kept = (piece: Record<string, unknown>): Record<string, unknown> => ({
            ...editedCase(true),
            isChannel: true,
            removedMessage: { ...message(3, "Cindy Decker", "59", "<@a0000001-0000-4000-8000-000000000000>++", true), piecesJson: JSON.stringify([{ type: "mention", text: "@Ted Decker", person_alias_guid: "a0000001-0000-4000-8000-000000000000", ...piece }, { type: "text", text: "++" }]) }
        });

        const w = await draw(kept({ point: 1 }));
        expect(w.findAll(".chat-point")).toHaveLength(1);
        w.unmount();

        expect((await draw(kept({}))).findAll(".chat-point")).toHaveLength(0);
    });

    test("calls the first words removed, not reported, where nobody reported them", async () => {
        const w = await draw({ ...editedCase(true), isFromModerator: true, reports: [] });

        expect(subjects(w).map(([mark]) => mark)).toEqual(["First Removed", "Removed"]);
        expect(w.text()).toContain("as members saw them when it was removed. It was edited and removed again, and restoring it");
    });
});

describe("an act that chat refuses", () => {
    test("says why and shows the case as another moderator left it", async () => {
        const w = await draw(removedCase());
        const refusal = "This message was last removed under another report, so it can only be restored from that one. Find it under Chat Reports.";
        const restored = {
            ...removedCase(),
            status: "Restored",
            isRemoved: false,
            events: [{ action: "Removed", by: alisha, at: "2026-12-04T14:12:00" }, { action: "Restored", by: ted, at: "2026-12-04T14:20:00" }]
        };
        mockInvoke.mockImplementation(async (name: string) => name === "Act"
            ? { isSuccess: false, errorMessage: refusal }
            : { isSuccess: true, data: restored });

        await w.get(".footer-actions button.btn-default").trigger("click");
        await flushPromises();

        expect(w.text()).toContain(refusal);
        expect(w.findAll(".panel-labels .label").map(l => l.text())).toEqual(["Message", "Restored"]);
        expect(w.findAll(".grid-stub[data-title='History'] .grid-row")).toHaveLength(2);
    });

    test("keeps the page when the case cannot be read again either", async () => {
        const w = await draw(removedCase());
        mockInvoke.mockResolvedValue({ isSuccess: false, errorMessage: "Not now." });

        await w.get(".footer-actions button.btn-default").trigger("click");
        await flushPromises();

        expect(w.text()).toContain("Not now.");
        expect(footer(w)).toEqual(["Restore Message (btn-default)"]);
    });
});

describe("after Ban from Chat", () => {
    test("the case stays Open with Dismiss offered, nobody has handled it, and the ban is in History", async () => {
        const w = await draw(bannedOpenCase());

        expect(w.findAll(".panel-labels .label").map(l => l.text())).toEqual(["Message", "Open"]);
        expect(footer(w)).toEqual(["Remove Message (btn-primary)", "Dismiss (btn-default)"]);
        expect(facts(w)["Handled By"]).toBe("Not handled yet");
        const history = w.get(".grid-stub[data-title='History']");
        expect(history.get(".grid-cell-action").text()).toBe("Banned");
        expect(history.get(".grid-cell-by").text()).toBe("Alisha Marble");
    });
});

describe("a person case", () => {
    test("is labelled Person, names the reported person and explains why there are no messages", async () => {
        const w = await draw(personCase());

        expect(w.get(".panel-title").text()).toBe("Jim Simmons Chat Report");
        expect(w.findAll(".panel-labels .label").map(l => l.text())).toEqual(["Person", "Open"]);
        expect(Object.keys(facts(w))[0]).toBe("Reported Person");
        expect(w.text()).toContain("Reports about a person carry no messages. Ted Decker reported Jim Simmons from Jim's person card in Decker Group.");
        expect(w.findAll(".chat-report-message")).toHaveLength(0);
    });

    test("offers Ban from Chat first, then Dismiss", async () => {
        const w = await draw(personCase());

        expect(footer(w)).toEqual(["Ban from Chat (btn-primary)", "Dismiss (btn-default)"]);
        expect(w.find(".footer-secondary-actions a").exists()).toBe(false);
    });
});

describe("a case three people reported", () => {
    test("sums the reasons, spans the times and counts the people", async () => {
        const w = await draw(threeReporters());

        const f = facts(w);
        expect(f.Reason).toBe("Harassment or Bullying (2), Inappropriate (1)");
        expect(f.Reported).toBe("12/4/2026 2:07 PM to 3:02 PM");
        expect(f.Reports).toBe("3 people");
    });

    test("lists every report, a missing note as No note", async () => {
        const w = await draw(threeReporters());

        const rows = w.get(".grid-stub[data-title='Reports']").findAll(".grid-row");
        expect(rows.map(r => r.get(".grid-cell-reporter").text())).toEqual(["Ted Decker", "Elena Alvarez", "Monica Flores"]);
        expect(rows[1].get(".grid-cell-note").text()).toBe("No note");
    });
});

describe("what members wrote, on the case page", () => {
    test("a snapshot's message with markup and Lava tags shows exactly as written", async () => {
        const bag = openCase();
        bag.snapshot = [message(9, "Ted Decker", "59", untrusted, true)];
        const w = await draw(bag);

        const subject = w.get(".chat-report-message.is-subject");
        expect(subject.text()).toContain(untrusted);
        expect(subject.find("img").exists()).toBe(false);
        expect(subject.find(".chat-report-message b").exists()).toBe(false);
    });

    // A channel's name is written by people too, so a template in it is text, never run: run, its
    // first tag would read "LAVA RAN".
    test("a room named with Lava shows exactly as written in the facts", async () => {
        const pasted = "{{ 'Lava ran' | Upcase }} {% execute %}return \"ran\";{% endexecute %} {% sql %}SELECT 1{% endsql %} {[ panel ]}{[ endpanel ]} {% raw %}x{% endraw %}";
        const bag = openCase();
        bag.room = pasted;
        const w = await draw(bag);

        expect(facts(w)["Room"]).toBe(pasted);
        expect(w.text()).not.toContain("LAVA RAN");
    });

    test("a name with markup in the facts shows exactly as written", async () => {
        const bag = openCase();
        bag.subject = { ...cindy, nickName: "<b>Cindy</b>" };
        const w = await draw(bag);

        const author = w.get("dd a");
        expect(author.text()).toBe("<b>Cindy</b> Decker");
        expect(author.find("b").exists()).toBe(false);
    });

    test("a reporter's note with markup and Lava tags shows exactly as written in the Reports grid", async () => {
        const bag = openCase();
        bag.reports = [{ reporter: ted, reason: "Spam", note: untrusted, createdAt: "2026-12-04T14:07:00" }];
        const w = await draw(bag);

        const note = w.get(".grid-stub[data-title='Reports'] .grid-cell-note");
        expect(note.text()).toBe(untrusted);
        expect(note.find("img").exists()).toBe(false);
        expect(note.find("b").exists()).toBe(false);
    });
});
