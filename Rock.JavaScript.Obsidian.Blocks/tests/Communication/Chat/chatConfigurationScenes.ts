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
// Every state of Chat Configuration, as the block would send it. The specs and the pictures draw
// the same scenes, so a picture is never of a state no test reaches.
import type { Scene } from "../../Administration/chatCardScenes";
import type { ChatConfigurationAttentionBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatConfiguration/chatConfigurationAttentionBag";
import type { ChatConfigurationBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatConfiguration/chatConfigurationBag";
import type { ChatConfigurationErasureBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatConfiguration/chatConfigurationErasureBag";
import type { ChatConfigurationInitializationBox } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatConfiguration/chatConfigurationInitializationBox";
import type { ChatConfigurationPeopleBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatConfiguration/chatConfigurationPeopleBag";
import type { ChatConfigurationPersonBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatConfiguration/chatConfigurationPersonBag";

function person(key: string, nickName: string, lastName: string, addedDateTime: string, note: string | null = null): ChatConfigurationPersonBag {
    return { key, person: { idKey: key, nickName, lastName, photoUrl: "/Assets/Images/person-no-photo-unknown.svg", connectionStatus: "Member" }, addedDateTime, note };
}

export function people(list: ChatConfigurationPersonBag[], more: Partial<ChatConfigurationPeopleBag> = {}): ChatConfigurationPeopleBag {
    return { isEditable: true, isSynced: false, people: list, ...more };
}

export const administrators = people([
    person("c", "Jordan", "Ellis", "2026-12-23T00:00:00"),
    person("d", "Anna", "Kim", "2026-12-23T00:00:00"),
    person("e", "Marcus", "Reed", "2026-12-23T00:00:00")
]);

export const bannedPeople = people([
    person("a", "Chris", "Walton", "2026-12-14T00:00:00", "Kept posting ads in the Small Groups rooms"),
    person("b", "Dana", "Pruitt", "2026-11-30T00:00:00", "Asked to be kept out of chat")
]);

export const erasedPeople: ChatConfigurationErasureBag[] = [
    { person: person("f", "Alisha", "Marble", "").person, finishedDateTime: null },
    { person: person("g", "Ben", "Jones", "").person, finishedDateTime: "2026-12-29T14:20:00" }
];

/** What the block sends when nothing needs attention: every address is there and no cause is. */
export function attention(more: Partial<ChatConfigurationAttentionBag> = {}): ChatConfigurationAttentionBag {
    return {
        chatPageUrl: "/admin/pages?Page=chat",
        endsOnText: null,
        eventsJobUrl: "/admin/jobs/2",
        isDatabaseTooOld: false,
        isEventsJobFailing: false,
        isEventsJobOff: false,
        isJobEngineOff: false,
        isPublicAddressMissing: false,
        isSyncJobOff: false,
        isSyncLate: false,
        lastSyncedText: "today at 9:15 AM",
        missedEmailProblem: null,
        peopleKeptOutByPageCount: null,
        publicAddressUrl: "/admin/global-attributes",
        renewUrl: "https://spark.example/renew",
        reportEmailProblem: null,
        syncJobUrl: "/admin/jobs/1",
        ...more
    };
}

/** The attributes totals may be kept in, Rock's own first. */
export const totals = [{ value: "c0a1d2e3-0000-4000-8000-000000000001", text: "Chat Points" }, { value: "c0a1d2e3-0000-4000-8000-000000000002", text: "Kudos" }];

export function settings(more: Partial<ChatConfigurationBag> = {}): ChatConfigurationBag {
    return {
        areChatProfilesVisible: true,
        arePointsEnabled: false,
        areGifsEnabled: false,
        isOpenDirectMessagingAllowed: true,
        isMissedEmailEnabled: false,
        isAiConnectionAllowed: false,
        minimumAge: 18,
        directMessageAccessDataView: null,
        chatBadgeDataViews: [{ value: "1", text: "Staff" }, { value: "2", text: "Group Leaders" }],
        profileCardLavaTemplate: "{% if Person.CampusName %}<p>{{ Person.CampusName }}</p>{% endif %}",
        profileCardEnabledLavaCommands: [],
        chatAddress: "chat",
        chatAddressRoot: "https://rock.cedarhill.example/",
        isChatAddressFree: false,
        viewProfileAddress: null,
        menuLinks: [],
        pointsIcon: null,
        pointsAttribute: totals[0],
        pointsAttributes: totals,
        attention: attention(),
        ...more
    };
}

export function box(more: Partial<ChatConfigurationInitializationBox> = {}): ChatConfigurationInitializationBox {
    return {
        administrators,
        bannedPeople,
        configuration: settings(),
        connectedServicesUrl: "/admin/connected-services",
        isChatConfigured: true,
        isCredentialUnreadable: false,
        isEditable: true,
        isOnAnotherDatabase: false,
        isRestoredFromBackup: false,
        mayConfirmRock: true,
        mayEraseChatData: true,
        navigationUrls: { ParentPage: "/admin/communications" },
        reportsUrl: "/admin/chat-reports",
        state: "On",
        ...more
    };
}

/** What the block sends an organization that still uses Stream. */
export const stream: Partial<ChatConfigurationInitializationBox> = {
    state: "NotSetUp",
    isChatConfigured: false,
    configuration: null,
    administrators: null,
    bannedPeople: null,
    streamConfiguration: {
        apiKey: "stream-key",
        apiSecret: "stream-secret",
        areChatProfilesVisible: true,
        isOpenDirectMessagingAllowed: false,
        chatBadgeDataViews: [{ value: "1", text: "Staff" }],
        directMessageAccessDataView: null
    }
};

/** Everything that can need attention, and what brings each about. */
export const causes: Record<string, Partial<ChatConfigurationInitializationBox>> = {
    ended: { state: "Ended" },
    ends: { configuration: settings({ attention: attention({ endsOnText: "January 14" }) }) },
    noAdministrator: { administrators: people([]) },
    reportEmailProblem: { configuration: settings({ attention: attention({ reportEmailProblem: "Only one Chat Administrator can be emailed about chat reports, and nobody is emailed about a report on that person. Add another one." }) }) },
    keptOutByPage: { configuration: settings({ attention: attention({ peopleKeptOutByPageCount: 291 }) }) },
    syncLate: { configuration: settings({ attention: attention({ isSyncLate: true, lastSyncedText: "yesterday at 9:15 PM" }) }) },
    databaseTooOld: { configuration: settings({ attention: attention({ isDatabaseTooOld: true }) }) },
    jobEngineOff: { configuration: settings({ attention: attention({ isJobEngineOff: true }) }) },
    syncJobOff: { configuration: settings({ attention: attention({ isSyncJobOff: true }) }) },
    eventsJobOff: { configuration: settings({ attention: attention({ isEventsJobOff: true }) }) },
    eventsJobFailing: { configuration: settings({ attention: attention({ isEventsJobFailing: true }) }) },
    missedEmailProblem: { configuration: settings({ attention: attention({ missedEmailProblem: "Rock could not reach the chat platform at 9:41 AM." }) }) },
    noAddress: { configuration: settings({ chatAddress: null }) },
    publicAddressMissing: { configuration: settings({ attention: attention({ isPublicAddressMissing: true }) }) }
};

function scene(name: string, more: Partial<ChatConfigurationInitializationBox> = {}, press: string[] = [], answers: Record<string, unknown> = {}): Scene<ChatConfigurationInitializationBox> {
    return { name, config: box(more), answers, press };
}

const late = causes.syncLate;

export const scenes: Scene<ChatConfigurationInitializationBox>[] = [
    // The states that were drawn, under the pictures' names.
    scene("config-b-tabs", late),
    scene("config-b-tabs-administrators", late, ["Chat Administrators (3)"]),
    scene("config-b-tabs-bans", {}, ["Banned People (2)"]),
    scene("config-b-tabs-attention", {
        administrators: people([]),
        configuration: settings({ attention: attention({ isSyncLate: true, lastSyncedText: "yesterday at 9:15 PM", isPublicAddressMissing: true }) })
    }, ["Chat Administrators (0)"]),
    scene("config-b-tabs-age-15", { configuration: settings({ minimumAge: 15 }) }),
    scene("config-b-tabs-chat-free", { configuration: settings({ chatAddress: "rock-chat", isChatAddressFree: true }) }),
    scene("config-b-tabs-profile-card", {}, ["Profile Card Template"]),

    // The states the drawings left out.
    scene("config-20-everything-needs-attention", {
        administrators: people([]),
        configuration: settings({
            chatAddress: null,
            attention: attention({
                endsOnText: "January 14",
                isSyncLate: true,
                lastSyncedText: null,
                isDatabaseTooOld: true,
                isJobEngineOff: true,
                isSyncJobOff: true,
                isEventsJobFailing: true,
                isEventsJobOff: true,
                missedEmailProblem: "Rock could not reach the chat platform at 9:41 AM.",
                reportEmailProblem: "No Chat Administrator can be emailed about chat reports.",
                peopleKeptOutByPageCount: 291,
                isPublicAddressMissing: true
            })
        })
    }),
    scene("config-20-kept-out-by-page", causes.keptOutByPage),
    scene("config-21-ended", { state: "Ended" }),
    scene("config-22-points-on", { configuration: settings({ arePointsEnabled: true }) }),
    scene("config-22-points-unread", { configuration: settings({ arePointsEnabled: null }) }),
    scene("config-23-view-only", {
        isEditable: false,
        administrators: people(administrators.people!, { isEditable: false }),
        bannedPeople: people(bannedPeople.people!, { isEditable: false })
    }),
    scene("config-24-administrators-synced", { administrators: people(administrators.people!, { isSynced: true }) }, ["Chat Administrators (3)"]),
    scene("config-25-ban-window", {}, ["Banned People (2)", "+"]),
    scene("config-26-saved", {}, ["Save"], { SaveConfiguration: settings() }),
    scene("config-27-save-refused", {}, ["Save"], { SaveConfiguration: { refusal: "/chat is used by your page Chat. Choose another address." } }),
    scene("config-28-erased", {}, ["Erased Chat Data"], { GetErasedPeople: erasedPeople }),
    scene("config-28-erase-window", {}, ["Erased Chat Data", "+"], { GetErasedPeople: erasedPeople }),
    scene("config-28-erased-unread", {}, ["Erased Chat Data"], { GetErasedPeople: { refusal: "Chat could not be reached." } }),
    scene("config-30-stream", stream),
    scene("config-31-another-database", { isOnAnotherDatabase: true, isChatConfigured: false, configuration: null, state: "Paused" }),
    scene("config-32-restored", { isRestoredFromBackup: true, isChatConfigured: false, configuration: null, state: "Paused" }),
    scene("config-33-not-set-up", { isChatConfigured: false, configuration: null, state: "NotSetUp" }),
    scene("config-34-turned-off", { isChatConfigured: false, configuration: null, state: "Off" }),
    scene("config-35-closing", { isChatConfigured: false, configuration: null, state: "Closing" }),
    scene("config-36-unreadable", { isChatConfigured: false, configuration: null, state: "Unreadable", isCredentialUnreadable: true })
];
