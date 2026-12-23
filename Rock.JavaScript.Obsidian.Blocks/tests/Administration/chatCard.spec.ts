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
// The chat card inside the whole Spark Connected Services page, in every state it has: what it says,
// what it lets somebody press, and what each press sends.
import { enableAutoUnmount, flushPromises, mount, VueWrapper } from "@vue/test-utils";
import SparkConnectedServices from "../../src/Administration/sparkConnectedServices.obs";
import { credentialUnreadableSentence, lowestMinimumAge, teenSentence, unansweredSentence } from "../../src/Administration/SparkConnectedServices/chatViewModel.partial";
import * as chatConfiguration from "../../src/Communication/Chat/ChatConfiguration/viewModel.partial";
import NumberBox from "@Obsidian/Controls/numberBox.obs";
import { InitializationBag } from "@Obsidian/ViewModels/Blocks/Administration/SparkConnectedServices/initializationBag";
import { notSetUp, on, operationId, options, page, preview, Scene, sceneOf, scenes, unreachable } from "./chatCardScenes";

let mockConfig: InitializationBag;
const mockInvoke = jest.fn();
jest.mock("@Obsidian/Utility/block", () => ({
    useConfigurationValues: () => mockConfig,
    useInvokeBlockAction: () => mockInvoke
}));

const mockShowDialog = jest.fn();
jest.mock("@Obsidian/Utility/dialogs", () => ({
    alert: jest.fn(),
    showDialog: (options: unknown) => mockShowDialog(options)
}));

enableAutoUnmount(afterEach);

// The page's own jQuery, which the panel and the copy button ask for Bootstrap's menu and tooltip.
const jquery = { tooltip: (): unknown => jquery, dropdown: (): unknown => jquery, attr: (): unknown => jquery, on: (): unknown => jquery, off: (): unknown => jquery };
Object.assign(window, { $: () => jquery });

beforeEach(() => {
    jest.useFakeTimers();
    mockInvoke.mockReset();
    mockShowDialog.mockReset();
    mockShowDialog.mockReturnValue(new Promise(() => undefined));
});

afterEach(() => jest.useRealTimers());

type Answer = { isSuccess: boolean, statusCode: number, data?: unknown, errorMessage?: string | null };

const ok = (data: unknown): Answer => ({ isSuccess: true, statusCode: 200, data });

const refused = (errorMessage: string): Answer => ({ isSuccess: false, statusCode: 400, errorMessage });

/** Answers as a scene says: with the data, with a refusal, or never. */
function answerWith(answers: Record<string, unknown>): void {
    mockInvoke.mockImplementation((action: string) => {
        const data = answers[action] as Record<string, unknown> | undefined;

        if (!data) {
            return new Promise(() => undefined);
        }

        return Promise.resolve(data.refusal ? refused(data.refusal as string) : ok(data));
    });
}

/** A stand-in, which tells what it was given. */
type Stub = VueWrapper & { props(name: string): unknown };

const stub = (name: string): Record<string, unknown> => ({ name, props: ["modelValue", "label", "rules", "disabled"], emits: ["update:modelValue"], template: `<div class="${name}">{{ label }}</div>` });

/** One of the form's pickers. */
const picker = (wrapper: VueWrapper, name: string): Stub => wrapper.getComponent({ name }) as unknown as Stub;

async function draw(config: InitializationBag): Promise<VueWrapper> {
    mockConfig = config;
    const wrapper = mount(SparkConnectedServices, {
        global: { stubs: { GroupTypePicker: stub("GroupTypePicker"), GroupPicker: stub("GroupPicker"), PersonPicker: stub("PersonPicker"), TransitionVerticalCollapse: false } }
    });
    await flushPromises();

    return wrapper;
}

/** The button or link with exactly these words. */
function control(wrapper: VueWrapper, text: string): ReturnType<VueWrapper["find"]> | undefined {
    return card(wrapper).findAll("button, a").find(one => one.text() === text);
}

function card(wrapper: VueWrapper): ReturnType<VueWrapper["find"]> {
    return wrapper.find(".chat-card");
}

/** Lets the choices rest, so that they are counted, and the answer come. */
async function rest(): Promise<void> {
    await jest.advanceTimersByTimeAsync(400);
    await flushPromises();
}

async function press(wrapper: VueWrapper, text: string): Promise<void> {
    await control(wrapper, text)!.trigger("click");
    await rest();
}

async function open(scene: Scene<InitializationBag>): Promise<VueWrapper> {
    answerWith(scene.answers);
    const wrapper = await draw(scene.config);

    for (const text of scene.press) {
        await press(wrapper, text);
    }

    return wrapper;
}

/** What was sent with an action, one entry for each time. */
const sent = (action: string): Record<string, unknown>[] => mockInvoke.mock.calls.filter(call => call[0] === action).map(call => call[1]);

/** Everything the card may say that is not said in every state. */
const says = {
    offer: "Give your organization a place to talk that lives inside Rock.",
    running: "Your organization's conversations, inside Rock.",
    stream: "Your organization uses Stream chat. Clear its key and secret to set up Rock Chat.",
    addCard: "Add a card to enable",
    onlyAdministrator: "A Rock administrator can set this up",
    whenReachable: "Available once Rock can reach Spark",
    enabled: "Enabled",
    attentionBadge: "Needs Attention",
    attention: "Chat needs attention. Something keeps part of chat from working.",
    turnedOff: "Turned Off",
    turningOff: "Turning Off",
    kept: "Every room and message is kept",
    ended: "Your subscription ended.",
    endsOn: "Chat ends on January 14.",
    creating: "Creating your rooms. 214 rooms for 1,830 people. You can leave this page, it goes on by itself.",
    opening: "Opening chat. Rooms and people are brought up to date first.",
    upToDate: "Rooms and people are up to date. Last checked today at 9:15 AM.",
    late: "Rooms and people were last up to date yesterday at 9:15 PM.",
    taken: "/chat is used by your page Chat. Remove that page's address to use it for chat.",
    notYet: "Nobody can open chat yet. Rock's job engine is not running. Rock keeps trying.",
    notOff: "Chat is not confirmed off yet. What was already under way has to end first. Rock keeps trying.",
    paused: "Chat is paused on this Rock.",
    unreadable: credentialUnreadableSentence,
    cannot: "Rock has no public web address, so chat cannot be opened.",
    count: "This creates 214 rooms for 1,830 people. 1,512 of them are 18 or over and can open chat.",
    countSixteen: "This creates 214 rooms for 1,830 people. 1,674 of them are 16 or over and can open chat.",
    noGroups: "No groups chosen. You can still enable chat, but it will have no rooms until you turn it on for a group.",
    teens: teenSentence,
    fold: "Anyone with a login who is 18 or over. You can change the age now or later.",
    keepOpen: "Spark is setting up your organization's chat. Keep this page open.",
    fromStream: "These groups had chat with Stream chat.",
    publicRooms: "12 of the rooms are public: anyone in chat can find them and join.",
    stayingOff: "3 groups of these types get no room, because chat is turned off on the groups themselves.",
    already: "Anna Kim and Marcus Reed are Chat Administrators already.",
    synced: "A group sync keeps the Chat Administrators role, so nobody is added here. Anna Kim is a Chat Administrator already.",
    tooYoung: "Jordan Ellis is under the minimum age, so they cannot open chat or read reports. Choose somebody else.",
    badCard: "Spark did not accept this organization's payment card."
};

type Said = keyof typeof says;

const form: Said[] = ["offer", "count", "fold"];

/** What each scene says, and what may be pressed in it. Whatever is not listed must not be there. */
const expected: Record<string, [Said[], string[]]> = {
    "card-1-not-enabled": [["offer"], ["Set Up"]],
    "card-2-no-payment-card": [["offer", "addCard"], []],
    "card-3-stream": [["stream"], ["Chat Configuration"]],
    "card-4-form": [form, ["Change age", "Enable Chat", "Cancel"]],
    "card-5-form-no-groups": [["offer", "noGroups", "fold"], ["Change age", "Enable Chat", "Cancel"]],
    "card-6-form-age-open": [["offer", "countSixteen", "teens"], ["Enable Chat", "Cancel"]],
    "card-7-enabling": [[...form, "keepOpen"], ["Change age", "Enabling Chat"]],
    "card-8-syncing": [["running", "enabled", "creating"], ["Copy Link", "Open Chat", "Chat Configuration"]],
    "card-9-on": [["running", "enabled", "upToDate"], ["Copy Link", "Open Chat", "Chat Configuration", "Turn Off"]],
    "card-9-on-chat-taken": [["running", "enabled", "upToDate", "taken"], ["Copy Link", "Chat", "Open Chat", "Chat Configuration", "Turn Off"]],
    "card-10-needs-attention": [["running", "enabled", "attentionBadge", "attention", "late"], ["See what to do in Chat Configuration", "Copy Link", "Open Chat", "Chat Configuration", "Turn Off"]],
    "card-11-turn-off": [["running", "enabled", "upToDate"], ["Copy Link", "Open Chat", "Chat Configuration", "Turn Off"]],
    "card-12-turned-off": [["turnedOff", "kept"], ["Turn On"]],
    "card-20-spark-unreachable-on": [["running", "enabled", "upToDate"], ["Copy Link", "Open Chat", "Chat Configuration", "Turn Off"]],
    "card-21-spark-unreachable-not-enabled": [["offer", "whenReachable"], []],
    "card-22-not-an-administrator": [["offer", "onlyAdministrator"], []],
    "card-23-cannot-set-up": [["offer", "cannot"], []],
    "card-24-opening-again": [["running", "enabled", "opening"], ["Copy Link", "Open Chat", "Chat Configuration"]],
    "card-25-opening-problem": [["running", "enabled", "creating", "notYet"], ["Copy Link", "Open Chat", "Chat Configuration", "Turn Off"]],
    "card-26-closing": [["turningOff", "kept", "notOff"], []],
    "card-27-ends-soon": [["running", "enabled", "upToDate", "endsOn"], ["Renew", "Copy Link", "Open Chat", "Chat Configuration", "Turn Off"]],
    "card-28-ended": [["ended", "kept"], ["Renew"]],
    "card-29-paused": [["paused"], ["Chat Configuration"]],
    "card-30-unreadable": [["running", "attentionBadge", "unreadable"], []],
    "card-31-form-notes": [[...form, "fromStream", "publicRooms", "stayingOff", "already"], ["Change age", "Enable Chat", "Cancel"]],
    "card-32-form-synced-role": [[...form, "synced"], ["Change age", "Enable Chat", "Cancel"]],
    "card-33-form-administrator-too-young": [[...form, "tooYoung"], ["Change age", "Enable Chat", "Cancel"]],
    "card-34-form-refused": [[...form, "badCard"], ["Change age", "Enable Chat", "Cancel"]]
};

const flat = (text: string): string => text.replace(/\s+/g, " ").replace(/ \./g, ".");

describe("the chat card's states", () => {
    it("has an expectation for every scene, and a scene for every expectation", () => {
        expect(Object.keys(expected)).toEqual(scenes.map(scene => scene.name));
    });

    it.each(scenes)("$name says its own words, offers its own buttons, and nothing else", async scene => {
        const wrapper = await open(scene);
        const text = flat(card(wrapper).text());
        const [words, buttons] = expected[scene.name];

        const found = (Object.keys(says) as Said[]).filter(name => text.includes(says[name]));
        // "Enabled" is also in no other sentence, and "Needs Attention" is the badge alone.
        expect(found.sort()).toEqual([...words].sort());
        expect(card(wrapper).findAll("button, a").map(one => one.text()).filter(one => one)).toEqual(buttons);
        expect(wrapper.text().toLowerCase()).not.toContain("church");
    });
});

describe("the page around the chat card", () => {
    it.each([on(), on({ state: "Off" }), on({ state: "Paused" })])("shows chat as Rock knows it when Spark cannot be reached (%#)", async chat => {
        const wrapper = await draw(page(chat, unreachable));

        expect(wrapper.text()).toContain("Spark Could Not Be Reached");
        expect(card(wrapper).exists()).toBe(true);
        expect(wrapper.text()).not.toContain("Payment Method");
    });

    it("tells an organization that is not linked to link itself first, and keeps the card of one that has chat", async () => {
        const invalid = { isOrganizationInvalid: true, creditCardSummary: null, rockIntelligence: null };

        expect((await draw(page(notSetUp(), invalid))).find(".chat-card").exists()).toBe(false);
        expect((await draw(page(null, invalid))).find(".chat-card").exists()).toBe(false);
        expect((await draw(page(on(), invalid))).find(".chat-card").exists()).toBe(true);
    });

    it("asks for another payment card when the one on file is expired", async () => {
        const config = page(notSetUp());
        const wrapper = await draw({ ...config, creditCardSummary: { ...config.creditCardSummary!, isCardExpired: true } });

        expect(card(wrapper).text()).toContain("Change your card to enable");
        expect(control(wrapper, "Set Up")).toBeUndefined();
    });

    it("keeps Turn Off and Turn On from somebody who may not manage chat", async () => {
        expect(control(await draw(page(on({ canManage: false }))), "Turn Off")).toBeUndefined();
        expect(control(await draw(page(on({ state: "Off", canManage: false }))), "Turn On")).toBeUndefined();
    });

    it("shows nothing the bag carries beyond what the card names", async () => {
        const wrapper = await draw(page({ ...on(), privateKey: "secret-part" } as never));

        expect(wrapper.html()).not.toContain("secret-part");
    });
});

describe("each cause on a running card", () => {
    const plain = on();

    it.each([
        ["needsAttention", { needsAttention: true }, ".chat-card-attention"],
        ["endsOnText", { endsOnText: "January 14" }, ".chat-card-ends"],
        ["chatAddressHolder", { chatAddressHolder: "Chat" }, ".chat-card-holder"],
        ["isSyncLate", { isSyncLate: true }, ".chat-card-progress .text-warning"]
    ])("shows what %s means by that alone, and nothing of the others", async (_name, cause, selector) => {
        const all = [".chat-card-attention", ".chat-card-ends", ".chat-card-holder", ".chat-card-progress .text-warning"];
        const without = await draw(page(plain));
        expect(all.filter(one => without.find(one).exists())).toEqual([]);

        const wrapper = await draw(page({ ...plain, ...cause }));
        expect(all.filter(one => wrapper.find(one).exists())).toEqual([selector]);
    });

    it.each([
        ["needsAttention", { needsAttention: true }, ".chat-card-attention", "/admin/chat-configuration", undefined],
        ["endsOnText", { endsOnText: "January 14" }, ".chat-card-ends", "https://spark.example/renew", "_blank"]
    ])("says %s in Rock's plain warning, with the link in its words", async (_name, cause, selector, url, target) => {
        const box = (await draw(page({ ...plain, ...cause }))).get(selector);
        const link = box.get("a");

        expect([...box.classes()].sort()).toEqual(["alert", "alert-warning", selector.slice(1)].sort());
        expect([link.classes(), link.attributes("href"), link.attributes("target")]).toEqual([["alert-link"], url, target]);
        expect(box.find("[style], button").exists()).toBe(false);
    });

    it("names a short link that holds the address as a short link", async () => {
        const wrapper = await draw(page(on({ chatAddressHolder: "chat", isChatAddressHolderShortLink: true })));

        expect(flat(wrapper.get(".chat-card-holder").text())).toBe("/chat is used by your short link chat. Remove that short link to use it for chat.");
    });

    it("says a copy that never finished was never up to date", async () => {
        const wrapper = await draw(page(on({ isSyncLate: true, lastSyncedText: null })));

        expect(wrapper.get(".chat-card-progress").text()).toContain("never brought up to date");
    });
});

describe("the setup form", () => {
    const answers = { GetChatSetup: options(), GetChatSetupPreview: preview() };

    /** The form, open and counted, answering the setup as told. */
    async function openForm(enable?: () => unknown, setupOptions = options()): Promise<VueWrapper> {
        answerWith({ ...answers, GetChatSetup: setupOptions });
        const wrapper = await draw(page(notSetUp()));
        await press(wrapper, "Set Up");

        const other = mockInvoke.getMockImplementation()!;
        mockInvoke.mockImplementation((action: string, payload: unknown) => action === "EnableChat" && enable ? enable() : other(action, payload));

        return wrapper;
    }

    it("sends what was chosen, and becomes the card Rock answers with", async () => {
        const wrapper = await openForm(() => Promise.resolve(ok(on({ state: "Opening", isFirstOpening: true, roomCount: 214, personCount: 1830 }))));
        picker(wrapper, "GroupPicker").vm.$emit("update:modelValue", []);
        await rest();
        await press(wrapper, "Enable Chat");

        expect(sent("EnableChat")).toEqual([{ setup: { ...options().setup, groups: [] } }]);
        expect(wrapper.find("form").exists()).toBe(false);
        expect(flat(card(wrapper).text())).toContain(says.creating);
    });

    it("sends nothing when it is left", async () => {
        const wrapper = await openForm();
        await press(wrapper, "Cancel");
        await jest.advanceTimersByTimeAsync(1000);

        expect(control(wrapper, "Set Up")).toBeDefined();
        expect(sent("EnableChat")).toEqual([]);
    });

    it("cannot be pressed twice, or changed, while Spark works", async () => {
        const wrapper = await openForm(() => new Promise(() => undefined));
        await press(wrapper, "Enable Chat");
        await wrapper.get("form").trigger("submit");
        await rest();

        expect(sent("EnableChat")).toHaveLength(1);
        expect(["GroupTypePicker", "GroupPicker"].map(name => picker(wrapper, name).props("disabled"))).toEqual([true, true]);
        expect(control(wrapper, "Cancel")).toBeUndefined();
    });

    it("keeps what was chosen when it is refused, and says why", async () => {
        const wrapper = await openForm(() => Promise.resolve(refused("Spark refused.")));
        picker(wrapper, "GroupPicker").vm.$emit("update:modelValue", [{ value: "b2", text: "Elders" }]);
        await rest();
        await press(wrapper, "Enable Chat");

        expect(wrapper.get(".chat-setup-problem").text()).toBe("Spark refused.");
        expect(picker(wrapper, "GroupPicker").props("modelValue")).toEqual([{ value: "b2", text: "Elders" }]);
        expect(sent("GetChatStatus")).toEqual([]);
    });

    it.each([
        ["a lost call", () => Promise.reject(new Error("lost"))],
        ["no answer", () => Promise.resolve({ isSuccess: false, statusCode: 0, errorMessage: null })],
        ["a proxy's fault", () => Promise.resolve({ isSuccess: false, statusCode: 504, errorMessage: "Gateway Timeout" })],
        ["a page in the answer's place", () => Promise.resolve(ok("<html></html>"))]
    ])("asks again as the same setup after %s", async (_name, enable) => {
        const wrapper = await openForm(enable);
        await press(wrapper, "Enable Chat");
        expect(wrapper.get(".chat-setup-problem").text()).toBe(unansweredSentence);

        // The first press may still be waiting for how chat stands, which nothing answers here.
        const ids = sent("EnableChat").map(payload => (payload.setup as Record<string, unknown>).operationId);
        expect(ids).toEqual([operationId]);
    });

    it("sends the same operation when it is pressed again", async () => {
        const wrapper = await openForm(() => Promise.reject(new Error("lost")));
        await press(wrapper, "Enable Chat");
        await press(wrapper, "Enable Chat");

        expect(sent("EnableChat").map(payload => (payload.setup as Record<string, unknown>).operationId)).toEqual([operationId, operationId]);
    });

    it("shows chat as it is when only the answer was lost", async () => {
        const wrapper = await openForm(() => Promise.resolve({ isSuccess: false, statusCode: 504, errorMessage: "Gateway Timeout" }));
        const other = mockInvoke.getMockImplementation()!;
        mockInvoke.mockImplementation((action: string, payload: unknown) => action === "GetChatStatus" ? Promise.resolve(ok(on({ state: "Opening" }))) : other(action, payload));
        await press(wrapper, "Enable Chat");

        expect(wrapper.find("form").exists()).toBe(false);
        expect(flat(card(wrapper).text())).toContain(says.opening);
    });

    it("says why the form could not be opened", async () => {
        mockInvoke.mockResolvedValue(refused("Not now."));
        const wrapper = await draw(page(notSetUp()));
        await press(wrapper, "Set Up");

        expect(card(wrapper).text()).toContain("Not now.");
        expect(control(wrapper, "Set Up")).toBeDefined();
    });

    it("drops the count of an earlier choice that answers late", async () => {
        const wrapper = await openForm();
        const resolvers: ((value: unknown) => void)[] = [];
        mockInvoke.mockImplementation(() => new Promise(resolve => resolvers.push(resolve)));

        picker(wrapper, "GroupPicker").vm.$emit("update:modelValue", []);
        await rest();
        picker(wrapper, "GroupTypePicker").vm.$emit("update:modelValue", [{ value: "a1", text: "Small Group" }]);
        await rest();
        expect(wrapper.get(".chat-setup-count").text()).toBe("Counting rooms and people.");

        resolvers[1](ok(preview({ roomCount: 1, personCount: 1, allowedPersonCount: 1 })));
        await flushPromises();
        resolvers[0](ok(preview({ roomCount: 99 })));
        await flushPromises();

        expect(flat(wrapper.get(".chat-setup-count").text())).toBe("This creates 1 room for 1 person. 1 of them is 18 or over and can open chat.");
    });

    it("says when the rooms could not be counted, and still enables chat", async () => {
        const wrapper = await openForm(() => Promise.resolve(ok(on())));
        const other = mockInvoke.getMockImplementation()!;
        mockInvoke.mockImplementation((action: string, payload: unknown) => action === "GetChatSetupPreview" ? Promise.reject(new Error("lost")) : other(action, payload));
        picker(wrapper, "GroupPicker").vm.$emit("update:modelValue", []);
        await rest();
        expect(wrapper.get(".chat-setup-count").text()).toContain("Rock could not count");

        await press(wrapper, "Enable Chat");
        expect(sent("EnableChat")).toHaveLength(1);
    });

    it.each([[12, false], [lowestMinimumAge, true], [null, false]])("takes %s as a minimum age: %s", async (age, isTaken) => {
        const wrapper = await openForm(() => Promise.resolve(ok(on())));
        await press(wrapper, "Change age");
        wrapper.getComponent(NumberBox).vm.$emit("update:modelValue", age);
        await rest();
        await press(wrapper, "Enable Chat");

        expect(sent("EnableChat")).toHaveLength(isTaken ? 1 : 0);
        expect(wrapper.text().includes(teenSentence)).toBe(!isTaken && age !== null);
    });

    it("warns about people under 18 for as long as the age is under 18", async () => {
        const wrapper = await openForm();
        await press(wrapper, "Change age");
        expect(wrapper.text()).not.toContain(teenSentence);
        wrapper.getComponent(NumberBox).vm.$emit("update:modelValue", 17);
        await rest();
        expect(wrapper.text()).toContain(teenSentence);
        wrapper.getComponent(NumberBox).vm.$emit("update:modelValue", 18);
        await rest();
        expect(wrapper.text()).not.toContain(teenSentence);
    });

    it("needs an administrator only where the role has nobody", async () => {
        const nobody = { administrator: null };

        expect(picker(await openForm(undefined, options({}, nobody)), "PersonPicker").props("rules")).toBe("required");
        expect(picker(await openForm(undefined, options({ currentAdministrators: ["Anna Kim"] }, nobody)), "PersonPicker").props("rules")).toBe("");
        expect((await openForm(undefined, options({ isAdministratorListSynced: true }, nobody))).findComponent({ name: "PersonPicker" }).exists()).toBe(false);
    });

    it("warns about an administrator whose birthdate is unknown until another is chosen", async () => {
        const wrapper = await openForm();
        const other = mockInvoke.getMockImplementation()!;
        let isAgeUnknown = true;
        mockInvoke.mockImplementation((action: string, payload: unknown) => action === "GetChatSetupPreview" ? Promise.resolve(ok(preview({ isAdministratorAgeUnknown: isAgeUnknown }))) : other(action, payload));

        picker(wrapper, "PersonPicker").vm.$emit("update:modelValue", { value: "c2", text: "Anna Kim" });
        await rest();
        expect(wrapper.get(".chat-setup-administrator").text()).toContain("Rock does not know Anna Kim's birthdate.");

        isAgeUnknown = false;
        picker(wrapper, "PersonPicker").vm.$emit("update:modelValue", { value: "c3", text: "Marcus Reed" });
        await rest();
        expect(wrapper.find(".chat-setup-administrator").exists()).toBe(false);
    });
});

describe("turning chat off and on", () => {
    it("asks first, saying what it does, and does nothing when the answer is no", async () => {
        mockShowDialog.mockResolvedValue("cancel");
        const wrapper = await draw(page(on()));
        await press(wrapper, "Turn Off");

        const question = mockShowDialog.mock.calls[0][0];
        expect(question.message.textContent).toContain("Turn off chat?");
        expect(question.message.textContent).toContain("Messages scheduled for the time chat is off are not sent.");
        expect(question.message.textContent).toContain("Nothing is deleted.");
        expect(question.buttons.map((button: { label: string }) => button.label)).toEqual(["Turn Off Chat", "Cancel"]);
        expect(mockInvoke).not.toHaveBeenCalled();
    });

    it("turns chat off once that is confirmed, and on again without a question", async () => {
        mockShowDialog.mockResolvedValue("ok");
        answerWith({ TurnOffChat: on({ state: "Off" }), TurnOnChat: on({ state: "Opening" }) });
        const wrapper = await draw(page(on()));
        await press(wrapper, "Turn Off");
        expect(card(wrapper).text()).toContain("Turned Off");

        await press(wrapper, "Turn On");
        expect(mockShowDialog).toHaveBeenCalledTimes(1);
        expect(flat(card(wrapper).text())).toContain(says.opening);
    });

    it("never says chat is off when nothing confirmed it", async () => {
        mockShowDialog.mockResolvedValue("ok");
        mockInvoke.mockRejectedValue(new Error("lost"));
        const wrapper = await draw(page(on()));
        await press(wrapper, "Turn Off");

        expect(card(wrapper).text()).toContain("Rock does not know whether chat was turned off.");
        expect(card(wrapper).text()).not.toContain("Turned Off");
    });
});

describe("a card with something under way", () => {
    it("asks how far it is until it is done, whatever fails in between, and then stops", async () => {
        const replies: Answer[] = [
            { isSuccess: false, statusCode: 500 },
            ok(on({ state: "Opening", isFirstOpening: true, roomCount: 214, personCount: 1830 })),
            ok(on())
        ];
        mockInvoke.mockImplementation(async () => replies.shift());
        const wrapper = await draw(page(on({ state: "Opening" })));

        await jest.advanceTimersByTimeAsync(5000);
        expect(flat(card(wrapper).text())).toContain(says.opening);
        await jest.advanceTimersByTimeAsync(5000);
        expect(flat(card(wrapper).text())).toContain(says.creating);
        await jest.advanceTimersByTimeAsync(5000);
        expect(flat(card(wrapper).text())).toContain(says.upToDate);
        await jest.advanceTimersByTimeAsync(60000);
        expect(mockInvoke).toHaveBeenCalledTimes(3);
    });

    it("stops asking once the page is left, and never asks while nothing is under way", async () => {
        mockInvoke.mockResolvedValue(ok(on({ state: "Closing" })));
        await draw(page(on()));
        const wrapper = await draw(page(on({ state: "Closing" })));
        wrapper.unmount();
        await jest.advanceTimersByTimeAsync(60000);

        expect(mockInvoke).not.toHaveBeenCalled();
    });
});

it("says the same as Chat Configuration where both say it, since neither can import the other", () => {
    expect(teenSentence).toBe(chatConfiguration.teenSentence);
    expect(credentialUnreadableSentence).toBe(chatConfiguration.credentialUnreadableSentence);
    expect(lowestMinimumAge).toBe(chatConfiguration.lowestMinimumAge);
});
