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
// Every state of the chat card on Spark Connected Services, as the block would send it. The specs
// and the pictures draw the same scenes, so a picture is never of a state no test reaches.
import type { ChatConfigurationBag } from "@Obsidian/ViewModels/Blocks/Administration/SparkConnectedServices/chatConfigurationBag";
import type { ChatSetupOptionsBag } from "@Obsidian/ViewModels/Blocks/Administration/SparkConnectedServices/chatSetupOptionsBag";
import type { ChatSetupPreviewBag } from "@Obsidian/ViewModels/Blocks/Administration/SparkConnectedServices/chatSetupPreviewBag";
import type { CreditCardSummaryBag } from "@Obsidian/ViewModels/Blocks/Administration/SparkConnectedServices/creditCardSummaryBag";
import type { InitializationBag } from "@Obsidian/ViewModels/Blocks/Administration/SparkConnectedServices/initializationBag";

export type Scene<Config> = {
    name: string;
    config: Config;

    /** What each block action answers with. One that is not named here never answers. */
    answers: Record<string, unknown>;

    /** The buttons and links pressed, in order, to get there. */
    press: string[];
};

export const operationId = "99999999-9999-4999-8999-999999999999";

const paymentCard: CreditCardSummaryBag = { isCardOnFile: true, cardType: "Visa", lastFourDigits: "4242", expirationMonth: 8, expirationYear: 2028, isCardExpired: false, isCardExpiringSoon: false };

export function page(chat: Partial<ChatConfigurationBag> | null, more: Partial<InitializationBag> = {}): InitializationBag {
    return {
        isOrganizationInvalid: false,
        isUpgradePossible: false,
        organizationIdentifier: "x",
        manifestLastRefreshedDateTime: "2026-12-23T09:12:00",
        creditCardSummary: paymentCard,
        rockIntelligence: { bundleName: "Standard", monthlyUsage: 42.18, balanceRemaining: 57.82, monthlySpendingLimit: 100 },
        chat: chat as ChatConfigurationBag,
        ...more
    };
}

/** What the page has where Spark did not answer. */
export const unreachable: Partial<InitializationBag> = {
    creditCardSummary: null,
    rockIntelligence: null,
    manifestLastRefreshedDateTime: null,
    errorTitle: "Spark Could Not Be Reached",
    errorDescription: "Your Connected Services could not be loaded. Try again later."
};

export function notSetUp(more: Partial<ChatConfigurationBag> = {}): Partial<ChatConfigurationBag> {
    return { state: "NotSetUp", canManage: true, chatConfigurationUrl: "/admin/chat-configuration", ...more };
}

export function on(more: Partial<ChatConfigurationBag> = {}): Partial<ChatConfigurationBag> {
    return {
        state: "On",
        canManage: true,
        chatUrl: "https://rock.cedarhill.example/chat",
        chatConfigurationUrl: "/admin/chat-configuration",
        lastSyncedText: "today at 9:15 AM",
        renewUrl: "https://spark.example/renew",
        ...more
    };
}

export function options(more: Partial<ChatSetupOptionsBag> = {}, setup: Partial<NonNullable<ChatSetupOptionsBag["setup"]>> = {}): ChatSetupOptionsBag {
    return {
        currentAdministrators: [],
        hasStreamSelections: false,
        isAdministratorListSynced: false,
        setup: {
            groupTypes: [{ value: "a1", text: "Small Group" }, { value: "a2", text: "Serving Team" }],
            groups: [{ value: "b1", text: "Staff" }],
            administrator: { value: "c1", text: "Jordan Ellis" },
            minimumAge: 18,
            operationId,
            ...setup
        },
        ...more
    };
}

export function preview(more: Partial<ChatSetupPreviewBag> = {}): ChatSetupPreviewBag {
    return { roomCount: 214, personCount: 1830, allowedPersonCount: 1512, publicRoomCount: 0, groupStayingOffCount: 0, isAdministratorAgeUnknown: false, isAdministratorTooYoung: false, ...more };
}

function scene(name: string, config: InitializationBag, answers: Record<string, unknown> = {}, press: string[] = []): Scene<InitializationBag> {
    return { name, config, answers, press };
}

/** A scene with the setup form open. */
function form(name: string, setupOptions: ChatSetupOptionsBag, count: ChatSetupPreviewBag, press: string[] = []): Scene<InitializationBag> {
    return scene(name, page(notSetUp()), { GetChatSetup: setupOptions, GetChatSetupPreview: count }, ["Set Up", ...press]);
}

export const scenes: Scene<InitializationBag>[] = [
    // The states that were drawn, under the pictures' names.
    scene("card-1-not-enabled", page(notSetUp())),
    scene("card-2-no-payment-card", page(notSetUp(), { creditCardSummary: { ...paymentCard, isCardOnFile: false }, rockIntelligence: null })),
    scene("card-3-stream", page(notSetUp({ isStreamChatUsed: true }))),
    form("card-4-form", options(), preview()),
    form("card-5-form-no-groups", options({}, { groupTypes: [], groups: [] }), preview({ roomCount: 0, personCount: 0, allowedPersonCount: 0 })),
    form("card-6-form-age-open", options({}, { minimumAge: 16 }), preview({ allowedPersonCount: 1674 })),
    form("card-7-enabling", options(), preview(), ["Enable Chat"]),
    scene("card-8-syncing", page(on({ state: "Opening", isFirstOpening: true, roomCount: 214, personCount: 1830, lastSyncedText: null }))),
    scene("card-9-on", page(on())),
    scene("card-9-on-chat-taken", page(on({ chatUrl: "https://rock.cedarhill.example/rock-chat", chatAddressHolder: "Chat", chatAddressHolderUrl: "/page/12" }))),
    scene("card-10-needs-attention", page(on({ needsAttention: true, isSyncLate: true, lastSyncedText: "yesterday at 9:15 PM" }))),
    scene("card-11-turn-off", page(on()), {}, ["Turn Off"]),
    scene("card-12-turned-off", page(on({ state: "Off" }))),

    // The states the drawings left out.
    scene("card-20-spark-unreachable-on", page(on(), unreachable)),
    scene("card-21-spark-unreachable-not-enabled", page(notSetUp(), unreachable)),
    scene("card-22-not-an-administrator", page(notSetUp({ canManage: false }))),
    scene("card-23-cannot-set-up", page(notSetUp({ cannotSetUpReason: "Rock has no public web address, so chat cannot be opened. Set it in Global Attributes first." }))),
    scene("card-24-opening-again", page(on({ state: "Opening" }))),
    scene("card-25-opening-problem", page(on({ state: "Opening", isFirstOpening: true, roomCount: 214, personCount: 1830, problem: "Rock's job engine is not running." }))),
    scene("card-26-closing", page(on({ state: "Closing" }))),
    scene("card-27-ends-soon", page(on({ endsOnText: "January 14" }))),
    scene("card-28-ended", page(on({ state: "Ended" }))),
    scene("card-29-paused", page(on({ state: "Paused" }))),
    scene("card-30-unreadable", page(on({ state: "Unreadable" }))),
    form("card-31-form-notes", options({ hasStreamSelections: true, currentAdministrators: ["Anna Kim", "Marcus Reed"] }, { administrator: null }),
        preview({ publicRoomCount: 12, groupStayingOffCount: 3 })),
    form("card-32-form-synced-role", options({ isAdministratorListSynced: true, currentAdministrators: ["Anna Kim"] }, { administrator: null }), preview()),
    form("card-33-form-administrator-too-young", options(), preview({ isAdministratorTooYoung: true })),
    scene("card-34-form-refused", page(notSetUp()), {
        GetChatSetup: options(),
        GetChatSetupPreview: preview(),
        EnableChat: { refusal: "Spark did not accept this organization's payment card. Change your card, then press Enable Chat again." }
    }, ["Set Up", "Enable Chat"])
];

/** The scene of a name. */
export function sceneOf(name: string): Scene<InitializationBag> {
    return scenes.find(one => one.name === name) as Scene<InitializationBag>;
}
