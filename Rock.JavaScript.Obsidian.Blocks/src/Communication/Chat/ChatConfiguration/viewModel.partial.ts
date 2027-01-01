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
import { ChatMenuLinkBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatShell/chatMenuLinkBag";
import { ChatConfigurationAttentionBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatConfiguration/chatConfigurationAttentionBag";
import { ChatConfigurationBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatConfiguration/chatConfigurationBag";
import { ChatConfigurationPeopleBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatConfiguration/chatConfigurationPeopleBag";
import { ListItemBag } from "@Obsidian/ViewModels/Utility/listItemBag";
import { asFormattedString } from "@Obsidian/Utility/numberUtils";

/**
 * Said instead of the settings when the organization was enabled and this Rock server cannot read
 * the chat credentials it was given. The Connected Services card says the same sentence.
 */
export const credentialUnreadableSentence = "Chat was enabled for this organization, but this Rock server cannot read its chat credentials; contact Spark to restore chat.";

/** Said wherever a minimum age under 18 is set. The setup form on Spark Connected Services says the same sentences. */
export const teenSentence = "Chat has no extra protection for people under 18 yet. At this age, any adult in chat can message them, and their email and mobile phone show on their profile unless they turn that off.";

/** The youngest age an administrator may set. */
export const lowestMinimumAge = 13;

/** The address chat asks for first, offered again once nobody else holds it. */
export const firstChatAddress = "chat";

/** Said when chat has not been set up for this organization. */
export const notEnabledSentence = "Chat is not set up for this organization yet. Set it up in Spark Connected Services, and its settings appear here.";

/** Said while chat is turned off. */
export const turnedOffSentence = "Chat is turned off. Every room and message is kept. Turn it on again in Spark Connected Services, and its settings are back here.";

/** Said while chat is being turned off. */
export const closingSentence = "Chat is being turned off. Spark Connected Services shows how far it is.";

/** Said when this Rock is not on the database chat was turned on for: a test copy, or a Rock that has moved. */
export const anotherDatabaseSentences = [
    "This Rock runs on a different database than the one chat was turned on for, so it sends nothing to chat.",
    "If this is a test copy, leave chat paused. Your live Rock is not affected.",
    "If you moved Rock here and the old one is turned off, press the button to turn chat back on."
];

/** What someone is asked before the button turns chat back on: it closes the live chat first, which on a copy only does harm. */
export const rockMovedQuestion = "This closes your live organization's chat for everybody until chat is on again from this Rock, and the Rock it ran on before is shut out. Continue only if you moved Rock here and this is not a copy.";

/** Said when this Rock was restored from a backup after chat had gone on without it. */
export const restoredSentences = [
    "This Rock looks like it was restored from a backup, so it sends nothing to chat, and nobody can use chat for now.",
    "People may be in groups again that they were removed from since the backup. Check those groups first.",
    "Then press the button to turn chat back on."
];

/** What someone is asked before chat goes on from a restored backup. */
export const restoredQuestion = "Continue only if this is your live Rock and you have checked its groups: everybody in them gets their chat rooms back.";

/** What the screen says when it has no settings to show. */
export type ChatConfigurationEmptyState = {
    message: string;
    isConnectedServicesLinkShown: boolean;
};

/**
 * What the screen says when it has no settings to show, depending on why.
 *
 * @param box What the block sent when it opened.
 *
 * @returns The sentence, and whether pointing at Connected Services would help.
 */
export function toEmptyState(box: { isCredentialUnreadable?: boolean, state?: string | null } | null | undefined): ChatConfigurationEmptyState {
    // Connected Services rightly offers an enabled organization nothing, so pointing back at it
    // would send the administrator round in a loop.
    if (box?.isCredentialUnreadable === true) {
        return { message: credentialUnreadableSentence, isConnectedServicesLinkShown: false };
    }

    const messages: Record<string, string> = { Off: turnedOffSentence, Closing: closingSentence };

    return { message: messages[box?.state ?? ""] ?? notEnabledSentence, isConnectedServicesLinkShown: true };
}

/**
 * Whether this screen may add to and take from a list of people. One a group sync keeps is not
 * changed by hand, since the next sync would undo it.
 *
 * @param bag The list.
 */
export function canChangePeople(bag: ChatConfigurationPeopleBag | null | undefined): boolean {
    return bag?.isEditable === true && !bag.isSynced;
}

/** One thing that needs attention: what is wrong, and the link that leads to where it is put right. */
export type AttentionItem = {
    key: string;
    text: string;

    /** What the link says, or null where there is nothing to press. */
    action: string | null;

    /** Where the link leads, or null where it acts on this screen. */
    url: string | null;
};

/**
 * What needs attention, one item for each cause. Each is there for as long as its own cause is
 * and for no other reason.
 *
 * @param attention What the block found, or nothing where it did not look.
 * @param screen What this screen knows by itself.
 *
 * @returns The items, in the order they are shown.
 */
export function toAttentionItems(
    attention: Partial<ChatConfigurationAttentionBag> | null | undefined,
    screen: { state?: string | null, hasAdministrator: boolean, canAddAdministrator: boolean, hasAddress: boolean, canEditSettings: boolean }
): AttentionItem[] {
    const items: AttentionItem[] = [];

    /** Adds an item whose link leads to another page, and shows no link without that page's address. */
    const addLinked = (key: string, text: string, action: string, url: string | null | undefined): void => {
        items.push({ key, text, action: url ? action : null, url: url || null });
    };

    if (screen.state === "Ended") {
        addLinked("ended", "Your subscription ended, so nobody can open chat. Every room and message is kept.", "Renew", attention?.renewUrl);
    }
    else if (attention?.endsOnText) {
        addLinked("ends", `Chat ends on ${attention.endsOnText}. Renew your subscription to keep it.`, "Renew", attention.renewUrl);
    }

    if (!screen.hasAdministrator) {
        items.push({
            key: "noAdministrator",
            text: "Nobody is a Chat Administrator. Reports are kept and Rock administrators can see them, but nobody is emailed.",
            action: screen.canAddAdministrator ? "Add Person" : null,
            url: null
        });
    }
    else if (attention?.reportEmailProblem) {
        items.push({ key: "reportEmailProblem", text: attention.reportEmailProblem, action: null, url: null });
    }

    if (attention?.peopleKeptOutByPageCount) {
        const people = attention.peopleKeptOutByPageCount === 1 ? "1 person" : `${asFormattedString(attention.peopleKeptOutByPageCount)} people`;
        addLinked("keptOutByPage", `${people} can't open the chat page, so they are left out of chat.`, "View Page", attention.chatPageUrl);
    }

    if (attention?.isSyncLate) {
        addLinked("syncLate", `${attention.lastSyncedText ? `The sync has not finished since ${attention.lastSyncedText}.` : "The sync has never finished."} Rooms and people in chat may be out of date.`, "View Job", attention.syncJobUrl);
    }

    if (attention?.isDatabaseTooOld) {
        items.push({
            key: "databaseTooOld",
            text: "Rock's database is set to an older compatibility level, so rooms and people cannot be copied to chat. Whoever runs your SQL Server has to raise it to 130 or higher.",
            action: null,
            url: null
        });
    }

    if (attention?.isJobEngineOff) {
        items.push({
            key: "jobEngineOff",
            text: "Rock's job engine is not running. Chat's hourly sync and its emails wait until it is.",
            action: null,
            url: null
        });
    }

    if (attention?.isSyncJobOff) {
        addLinked("syncJobOff", "The Chat Platform Sync job is turned off or missing. Changes to groups may not reach chat.", "View Job", attention.syncJobUrl);
    }

    if (attention?.isEventsJobOff) {
        addLinked("eventsJobOff", "The Chat Platform Events job is turned off or missing. Nobody is emailed about reports or missed messages.", "View Job", attention.eventsJobUrl);
    }

    if (attention?.isEventsJobFailing) {
        addLinked("eventsJobFailing", "The Chat Platform Events job keeps failing. Emails about reports and missed messages may not go out.", "View Job", attention.eventsJobUrl);
    }

    if (attention?.missedEmailProblem) {
        addLinked("missedEmailProblem", `Missed message emails are not going out. ${attention.missedEmailProblem}`, "View Job", attention.eventsJobUrl);
    }

    if (!screen.hasAddress) {
        items.push({
            key: "noAddress",
            text: "Chat has no address people can type or be sent. Enter one under Chat Address.",
            action: screen.canEditSettings ? "Choose Address" : null,
            url: null
        });
    }

    if (attention?.isPublicAddressMissing) {
        addLinked("publicAddressMissing", "Rock has no public web address. Links in chat's emails do not work until it is set.", "Set Address", attention.publicAddressUrl);
    }

    return items;
}

/**
 * The settings the form edits. The half the platform issued when chat was enabled is
 * deliberately absent: the screen shows those values from the box and never through
 * the form, so an edit cannot reach them and a save cannot carry them back.
 */
export type ChatConfigurationFormModel = {
    areChatProfilesVisible: boolean;
    isOpenDirectMessagingAllowed: boolean;
    minimumAge: number | null;
    directMessageAccessDataView: ListItemBag | null;
    chatBadgeDataViews: ListItemBag[];
    profileCardLavaTemplate: string;
    profileCardEnabledLavaCommands: ListItemBag[];
    arePointsEnabled: boolean | null;
    areGifsEnabled: boolean;
    isMissedEmailEnabled: boolean;
    chatAddress: string;
    isAiConnectionAllowed: boolean;
    viewProfileAddress: string;
    menuLinks: ChatMenuLinkBag[];
    pointsIcon: ListItemBag | null;
    pointsAttribute: ListItemBag | null;
};

/** Reads the settings the form may edit out of what the block sent. */
export function toFormModel(bag: Partial<ChatConfigurationBag> | null | undefined): ChatConfigurationFormModel {
    return {
        areChatProfilesVisible: bag?.areChatProfilesVisible ?? false,
        isOpenDirectMessagingAllowed: bag?.isOpenDirectMessagingAllowed ?? false,
        minimumAge: bag?.minimumAge ?? null,
        directMessageAccessDataView: bag?.directMessageAccessDataView ?? null,
        chatBadgeDataViews: bag?.chatBadgeDataViews ?? [],
        profileCardLavaTemplate: bag?.profileCardLavaTemplate ?? "",
        profileCardEnabledLavaCommands: bag?.profileCardEnabledLavaCommands ?? [],
        arePointsEnabled: bag?.arePointsEnabled ?? null,
        areGifsEnabled: bag?.areGifsEnabled ?? false,
        isMissedEmailEnabled: bag?.isMissedEmailEnabled ?? false,
        chatAddress: bag?.chatAddress ?? "",
        isAiConnectionAllowed: bag?.isAiConnectionAllowed ?? false,
        viewProfileAddress: bag?.viewProfileAddress ?? "",
        menuLinks: bag?.menuLinks ?? [],
        pointsIcon: bag?.pointsIcon ?? null,
        pointsAttribute: bag?.pointsAttribute ?? null
    };
}

/** Every setting the form edits, as it is stored. A picker's label is display only, so only its identifier is here. */
const storedValues: { [K in keyof ChatConfigurationFormModel]: (form: ChatConfigurationFormModel) => unknown } = {
    areChatProfilesVisible: form => form.areChatProfilesVisible,
    isOpenDirectMessagingAllowed: form => form.isOpenDirectMessagingAllowed,
    minimumAge: form => form.minimumAge ?? null,
    directMessageAccessDataView: form => form.directMessageAccessDataView?.value ?? null,
    chatBadgeDataViews: form => form.chatBadgeDataViews.map(item => item.value ?? null),
    profileCardLavaTemplate: form => form.profileCardLavaTemplate,
    profileCardEnabledLavaCommands: form => form.profileCardEnabledLavaCommands.map(item => item.value ?? null),
    arePointsEnabled: form => form.arePointsEnabled,
    areGifsEnabled: form => form.areGifsEnabled,
    isMissedEmailEnabled: form => form.isMissedEmailEnabled,
    chatAddress: form => form.chatAddress.trim(),
    isAiConnectionAllowed: form => form.isAiConnectionAllowed,
    viewProfileAddress: form => form.viewProfileAddress.trim(),
    menuLinks: form => form.menuLinks.map(link => [link.title?.trim() || null, link.url?.trim() || null, link.iconCssClass?.trim() || null]),
    pointsIcon: form => form.pointsIcon?.value ?? null,
    pointsAttribute: form => form.pointsAttribute?.value ?? null
};

/**
 * The names of the settings that differ between two forms.
 *
 * @param form The form as it stands.
 * @param saved The form as it was when last saved or loaded.
 */
export function changedSettings(form: ChatConfigurationFormModel, saved: ChatConfigurationFormModel): (keyof ChatConfigurationFormModel)[] {
    return (Object.keys(storedValues) as (keyof ChatConfigurationFormModel)[])
        .filter(name => JSON.stringify(storedValues[name](form)) !== JSON.stringify(storedValues[name](saved)));
}

/**
 * Builds what the save action is sent: only the settings changed here, so a page opened earlier
 * never carries back one somebody else has saved since.
 *
 * @param form The form as it stands.
 * @param saved The form as it was when last saved or loaded.
 * @param unanswered The names an earlier save sent and never had an answer to. Rock may have stored
 * them, so they are sent again whatever they are now, back as they were included.
 *
 * @returns The settings to store and their names.
 */
export function toSaveBox(form: ChatConfigurationFormModel, saved: ChatConfigurationFormModel, unanswered: string[] = []): { bag: Partial<ChatConfigurationBag>, validProperties: string[] } {
    const changed = changedSettings(form, saved);

    // A Chat Points switch that could not be read has no value to send.
    const validProperties = (Object.keys(storedValues) as (keyof ChatConfigurationFormModel)[])
        .filter(name => (changed.includes(name) || unanswered.includes(name)) && (name !== "arePointsEnabled" || form.arePointsEnabled !== null));

    return { bag: Object.fromEntries(validProperties.map(name => [name, form[name]])), validProperties };
}

/**
 * Whether the settings a save answered with hold a change made somewhere else since this page was
 * loaded or last saved.
 *
 * @param stored The settings as the save answered them.
 * @param saved The form as it was before the save.
 * @param sent The names of the settings this page sent.
 *
 * @returns True when a setting this page did not send has changed.
 */
export function isChangedElsewhere(stored: ChatConfigurationFormModel, saved: ChatConfigurationFormModel, sent: string[]): boolean {
    // Chat Points is asked of the platform, and an answer that did not come is no change.
    return changedSettings(stored, saved).some(name => !sent.includes(name)
        && (name !== "arePointsEnabled" || stored.arePointsEnabled !== null && saved.arePointsEnabled !== null));
}
