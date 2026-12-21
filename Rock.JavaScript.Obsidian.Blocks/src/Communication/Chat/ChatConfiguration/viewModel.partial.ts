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
import { ChatConfigurationBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatConfiguration/chatConfigurationBag";
import { PageRouteValueBag } from "@Obsidian/ViewModels/Rest/Controls/pageRouteValueBag";
import { ListItemBag } from "@Obsidian/ViewModels/Utility/listItemBag";

/**
 * Said instead of the settings when the organization was enabled and this Rock server cannot read
 * the chat credentials it was given. The Connected Services card says the same sentence.
 */
export const credentialUnreadableSentence = "Chat was enabled for this organization, but this Rock server cannot read its chat credentials; contact Spark to restore chat.";

/** Said when chat has not been enabled for this organization. */
export const notEnabledSentence = "Chat is not turned on for this organization yet. It is enabled from Spark Connected Services, which sets up the chat platform and hands Rock the keys it needs. The settings on this page appear once that is done.";

/** Said when this Rock is not on the database chat was turned on for: a test copy, or a Rock that has moved. */
export const anotherDatabaseSentences = [
    "This Rock runs on a different database than the one chat was turned on for, so it sends nothing to chat.",
    "If this is a test copy, leave chat paused. Your live Rock is not affected.",
    "If you moved Rock here and the old one is turned off, press the button to turn chat back on."
];

/** What someone is asked before the button turns chat back on, since on a copy it does harm. */
export const rockMovedQuestion = "Continue only if you moved Rock here: if this is a copy, whatever it changes from now on also changes your live church's chat.";

/** What the screen says when it has no settings to show. */
export type ChatConfigurationEmptyState = {
    message: string;
    isConnectedServicesLinkShown: boolean;
};

/**
 * What the screen says when chat cannot run here, depending on why.
 *
 * @param box What the block sent when it opened.
 *
 * @returns The sentence, and whether pointing at Connected Services would help.
 */
export function toEmptyState(box: { isCredentialUnreadable?: boolean } | null | undefined): ChatConfigurationEmptyState {
    // Connected Services rightly offers an enabled organization nothing, so pointing back at it
    // would send the administrator round in a loop.
    if (box?.isCredentialUnreadable === true) {
        return { message: credentialUnreadableSentence, isConnectedServicesLinkShown: false };
    }

    return { message: notEnabledSentence, isConnectedServicesLinkShown: true };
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
    chatPage: PageRouteValueBag | null;
    areLinkPreviewsEnabled: boolean;
    isAiConnectionAllowed: boolean;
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
        // on unless the church turned it off, as the server reads settings stored before it existed
        isMissedEmailEnabled: bag?.isMissedEmailEnabled ?? true,
        chatPage: bag?.chatPage ?? null,
        areLinkPreviewsEnabled: bag?.areLinkPreviewsEnabled ?? false,
        isAiConnectionAllowed: bag?.isAiConnectionAllowed ?? false
    };
}

/**
 * Whether the form holds edits that have not been saved. Sync Now sends what is stored, so while
 * this is true a press would send settings other than the ones on the screen.
 *
 * @param form The form as it stands.
 * @param saved The form as it was when last saved or loaded.
 *
 * @returns True when the two differ in any setting the form edits.
 */
export function hasUnsavedChanges(form: ChatConfigurationFormModel, saved: ChatConfigurationFormModel): boolean {
    // A picker's label is display only; the stored setting is the identifier, so that is all that
    // is compared.
    const stored = (value: ChatConfigurationFormModel): string => JSON.stringify({
        areChatProfilesVisible: value.areChatProfilesVisible,
        isOpenDirectMessagingAllowed: value.isOpenDirectMessagingAllowed,
        minimumAge: value.minimumAge ?? null,
        directMessageAccessDataView: value.directMessageAccessDataView?.value ?? null,
        chatBadgeDataViews: value.chatBadgeDataViews.map(item => item.value ?? null),
        profileCardLavaTemplate: value.profileCardLavaTemplate,
        profileCardEnabledLavaCommands: value.profileCardEnabledLavaCommands.map(item => item.value ?? null),
        arePointsEnabled: value.arePointsEnabled,
        areGifsEnabled: value.areGifsEnabled,
        isMissedEmailEnabled: value.isMissedEmailEnabled,
        chatPage: value.chatPage?.page?.value ?? null,
        areLinkPreviewsEnabled: value.areLinkPreviewsEnabled,
        isAiConnectionAllowed: value.isAiConnectionAllowed
    });

    return stored(form) !== stored(saved);
}

/** Builds what the save action is sent: the settings the church owns, and nothing else. */
export function toBag(form: ChatConfigurationFormModel, saved?: ChatConfigurationFormModel): Partial<ChatConfigurationBag> {
    // Saving with points on also restores a missing reports attribute.
    const savePoints = form.arePointsEnabled === true || (form.arePointsEnabled === false && saved?.arePointsEnabled !== false);

    return {
        ...(savePoints ? { arePointsEnabled: form.arePointsEnabled } : {}),
        areChatProfilesVisible: form.areChatProfilesVisible,
        isOpenDirectMessagingAllowed: form.isOpenDirectMessagingAllowed,
        minimumAge: form.minimumAge,
        directMessageAccessDataView: form.directMessageAccessDataView,
        chatBadgeDataViews: form.chatBadgeDataViews,
        profileCardLavaTemplate: form.profileCardLavaTemplate,
        profileCardEnabledLavaCommands: form.profileCardEnabledLavaCommands,
        areGifsEnabled: form.areGifsEnabled,
        isMissedEmailEnabled: form.isMissedEmailEnabled,
        chatPage: form.chatPage,
        areLinkPreviewsEnabled: form.areLinkPreviewsEnabled,
        isAiConnectionAllowed: form.isAiConnectionAllowed
    };
}
