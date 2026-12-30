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
// The Chat Leaderboard around its list: the period, and every state that has no list. What the
// list says is the template's, drawn on the server.
import { enableAutoUnmount, flushPromises, mount, VueWrapper } from "@vue/test-utils";
import ChatLeaderboard from "../../../src/Communication/Chat/chatLeaderboard.obs";

const mockInvoke = jest.fn();
jest.mock("@Obsidian/Utility/block", () => ({
    ...jest.requireActual("@Obsidian/Utility/block"),
    useInvokeBlockAction: () => mockInvoke
}));

enableAutoUnmount(afterEach);

beforeEach(() => mockInvoke.mockReset());

const ok = (data: unknown): unknown => ({ isSuccess: true, statusCode: 200, data });

const failed = { isSuccess: false, statusCode: 503, errorMessage: "no" };

/** An answer that comes when the test says. */
function held(): { promise: Promise<unknown>, answer: (value: unknown) => Promise<void> } {
    let resolve: (value: unknown) => void = () => undefined;
    const promise = new Promise(done => resolve = done);

    return { promise, answer: async value => {
        resolve(value);
        await flushPromises();
    } };
}

async function draw(): Promise<VueWrapper> {
    const wrapper = mount(ChatLeaderboard);
    await flushPromises();

    return wrapper;
}

async function choose(wrapper: VueWrapper, period: string): Promise<void> {
    await wrapper.get(`[data-value='${period}']`).trigger("click");
    await flushPromises();
}

const board = (wrapper: VueWrapper): string | null => wrapper.find("[data-testid='leaderboard-board']").exists() ? wrapper.get("[data-testid='leaderboard-board']").text() : null;

test("opens on the last 7 days, with rows still to come until its list is there", async () => {
    const answer = held();
    mockInvoke.mockReturnValueOnce(answer.promise);
    const wrapper = await draw();

    expect(mockInvoke.mock.calls).toEqual([["GetLeaderboard", { period: "week" }]]);
    expect(wrapper.get("[data-value='week']").text()).toBe("Last 7 days");
    expect(wrapper.find("[data-testid='leaderboard-loading']").exists()).toBe(true);
    expect(wrapper.get(".chat-leaderboard").attributes("aria-busy")).toBe("true");

    await answer.answer(ok({ html: "<b>Anna 3</b>" }));
    expect(board(wrapper)).toBe("Anna 3");
    expect(wrapper.find("[data-testid='leaderboard-loading']").exists()).toBe(false);
    expect(wrapper.get(".chat-leaderboard").attributes("aria-busy")).toBeUndefined();
});

test("keeps the list until the next period's is there, and shows only the one chosen last", async () => {
    const month = held();
    const all = held();
    mockInvoke.mockResolvedValueOnce(ok({ html: "week" })).mockReturnValueOnce(month.promise).mockReturnValueOnce(all.promise);
    const wrapper = await draw();

    await choose(wrapper, "month");
    expect(wrapper.get("[data-value='month']").attributes("aria-checked")).toBe("true");
    expect(board(wrapper)).toBe("week");
    await choose(wrapper, "all");

    await all.answer(ok({ html: "all" }));
    await month.answer(ok({ html: "month" }));
    expect(board(wrapper)).toBe("all");
});

test.each([
    ["week", "Nobody has a point in the last 7 days"],
    ["month", "Nobody has a point in the last 30 days"],
    ["all", "Nobody has a point yet"]
])("tells how to give a point while nobody has one, %s", async (period, title) => {
    mockInvoke.mockResolvedValue(ok({ html: null, notice: null }));
    const wrapper = await draw();
    if (period !== "week") {
        await choose(wrapper, period);
    }

    expect(wrapper.get(".chat-empty-title").text()).toBe(title);
    expect(wrapper.text()).toContain("@name ++");
    expect(board(wrapper)).toBeNull();
});

test("says in one sentence why somebody is shown none, with no period to choose", async () => {
    mockInvoke.mockResolvedValue(ok({ notice: "Chat Points is turned off." }));
    const wrapper = await draw();

    expect(wrapper.text()).toBe("Chat Points is turned off.");
    expect(wrapper.find("[role='radiogroup']").exists()).toBe(false);
});

test.each([
    ["a refusal", (): Promise<unknown> => Promise.resolve(failed)],
    ["a lost answer", (): Promise<unknown> => Promise.reject(new Error("offline"))],
    ["another page in its place", (): Promise<unknown> => Promise.resolve(ok("<html></html>"))]
])("offers another try after %s, of the period chosen", async (_what, answer) => {
    mockInvoke.mockResolvedValueOnce(ok({ html: "week" })).mockImplementationOnce(answer).mockResolvedValueOnce(ok({ html: "month" }));
    const wrapper = await draw();
    await choose(wrapper, "month");
    expect(wrapper.text()).toContain("Couldn't load the points");
    expect(board(wrapper)).toBeNull();

    await wrapper.get("[data-testid='leaderboard-retry']").trigger("click");
    await flushPromises();
    expect(mockInvoke).toHaveBeenLastCalledWith("GetLeaderboard", { period: "month" });
    expect(board(wrapper)).toBe("month");
});
