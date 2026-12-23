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
import { asFormattedString } from "@Obsidian/Utility/numberUtils";
import { pluralConditional } from "@Obsidian/Utility/stringUtils";
import { ChatConfigurationBag } from "@Obsidian/ViewModels/Blocks/Administration/SparkConnectedServices/chatConfigurationBag";
import { ChatSetupPreviewBag } from "@Obsidian/ViewModels/Blocks/Administration/SparkConnectedServices/chatSetupPreviewBag";

/** The youngest age an administrator may set. */
export const lowestMinimumAge = 13;

/** The age chat starts with. */
export const defaultMinimumAge = 18;

/**
 * Said on the card when the organization was enabled and this Rock server cannot read the chat
 * credentials it was given. The Chat Configuration screen says the same sentence.
 */
export const credentialUnreadableSentence = "Chat was enabled for this organization, but this Rock server cannot read its chat credentials; contact Spark to restore chat.";

/** Said wherever a minimum age under 18 is set. The Chat Configuration screen says the same sentences. */
export const teenSentence = "Chat has no extra protection for people under 18 yet. At this age, any adult in chat can message them, and their email and mobile phone show on their profile unless they turn that off.";

/** Said when Rock was not told what became of a press on Enable Chat. */
export const unansweredSentence = "Spark may still be working. Wait a moment, then press Enable Chat again. Nothing is set up twice.";

/** What the page around the card knows of Spark's billing. */
export type ChatCardBilling = {
    /** Whether Spark answered, so that what it says of the payment card is known. */
    isReachable: boolean;
    isCardOnFile: boolean;
    isCardExpired: boolean;
};

/** A badge at the end of the card. */
export type ChatCardBadge = {
    text: string;
    type: "info" | "warning" | "default";
};

/** How rooms and people stand, as one line on the card. */
export type ChatCardProgress = {
    kind: "working" | "done" | "late";

    /** The start of the line, which stands out. */
    heading: string;
    text: string;
};

/** What the chat card renders, in whichever state the organization is in. */
export type ChatCardState = {
    description: string;
    badges: ChatCardBadge[];

    /** Said where the action would be when there is none, and why. */
    note: string | null;
    action: "setUp" | "turnOn" | null;
    isConfigurationLinkShown: boolean;

    /** Whether the subscription has ended, so renewing is what there is to do. */
    isRenewShown: boolean;

    /** What went wrong or stands in the way, said above everything else. */
    warning: string | null;
    isAttentionShown: boolean;
    endsOnText: string | null;

    /** Whether the part below the card is there: the address, the progress and the buttons. */
    isDetailShown: boolean;
    progress: ChatCardProgress | null;
    isTurnOffShown: boolean;

    /** Whether something is under way, so the card has to ask again. */
    isWorking: boolean;
};

const keptSentence = "Every room and message is kept";

const offerSentence = "Give your organization a place to talk that lives inside Rock.";

const leaveSentence = "You can leave this page, it goes on by itself.";

/**
 * Reads the card's state out of what the block sent. Every field is named here,
 * so anything else the bag happens to carry stops at this function.
 *
 * @param bag What the block sent, or nothing where chat was never set up.
 * @param billing What the page knows of Spark's billing.
 *
 * @returns What the card shows.
 */
export function toChatCardState(bag: Partial<ChatConfigurationBag> | null | undefined, billing: ChatCardBilling): ChatCardState {
    const state: ChatCardState = {
        description: offerSentence,
        badges: [],
        note: null,
        action: null,
        isConfigurationLinkShown: false,
        isRenewShown: false,
        warning: null,
        isAttentionShown: false,
        endsOnText: null,
        isDetailShown: false,
        progress: null,
        isTurnOffShown: false,
        isWorking: false
    };

    const canManage = bag?.canManage === true;
    const problem = bag?.problem || null;

    switch (bag?.state) {
        case "Opening":
        case "On": {
            const isOpening = bag.state === "Opening";
            state.description = "Your organization's conversations, inside Rock.";
            state.badges = [{ text: "Enabled", type: "info" }];
            state.isDetailShown = true;
            state.isWorking = isOpening;
            state.isAttentionShown = bag.needsAttention === true;
            state.endsOnText = bag.endsOnText || null;
            state.warning = isOpening && problem ? `Nobody can open chat yet. ${problem} Rock keeps trying.` : null;
            state.progress = isOpening ? toOpeningProgress(bag) : toSyncProgress(bag);
            // Pressed while the first copy runs it would only be a slower Cancel, but a copy that does
            // not get through must leave a way out.
            state.isTurnOffShown = canManage && (!isOpening || problem !== null || state.isAttentionShown);
            break;
        }

        case "Closing":
            state.description = `${keptSentence}.`;
            state.badges = [{ text: "Turning Off", type: "default" }];
            state.isWorking = true;
            state.warning = `Chat is not confirmed off yet. ${problem ?? "What was already under way has to end first."} Rock keeps trying.`;
            break;

        case "Off":
            state.description = `${keptSentence}, ready for when you turn it on.`;
            state.badges = [{ text: "Turned Off", type: "default" }];
            state.action = canManage ? "turnOn" : null;
            break;

        case "Ended":
            state.description = `Your subscription ended. ${keptSentence}, ready for when you renew.`;
            state.badges = [{ text: "Ended", type: "default" }];
            state.isRenewShown = true;
            break;

        case "Paused":
            state.description = "Chat is paused on this Rock. Chat Configuration says why, and what to do.";
            state.badges = [{ text: "Paused", type: "warning" }];
            state.isConfigurationLinkShown = true;
            break;

        case "Unreadable":
            state.description = "Your organization's conversations, inside Rock.";
            state.badges = [{ text: "Needs Attention", type: "warning" }];
            state.warning = credentialUnreadableSentence;
            break;

        default:
            offerSetup(state, bag, billing, canManage);
    }

    if (state.isAttentionShown) {
        state.badges.unshift({ text: "Needs Attention", type: "warning" });
    }

    return state;
}

/** Offers to set chat up, or says the one thing that stands in the way. */
function offerSetup(state: ChatCardState, bag: Partial<ChatConfigurationBag> | null | undefined, billing: ChatCardBilling, canManage: boolean): void {
    if (bag?.isStreamChatUsed === true) {
        state.description = "Your organization uses Stream chat. Clear its key and secret to set up Rock Chat.";
        state.isConfigurationLinkShown = true;
    }
    else if (bag?.cannotSetUpReason) {
        state.warning = bag.cannotSetUpReason;
    }
    else if (!canManage) {
        state.note = "A Rock administrator can set this up";
    }
    else if (!billing.isReachable) {
        state.note = "Available once Rock can reach Spark";
    }
    else if (!billing.isCardOnFile) {
        state.note = "Add a card to enable";
    }
    else if (billing.isCardExpired) {
        state.note = "Change your card to enable";
    }
    else {
        state.action = "setUp";
    }
}

/** The line shown until people may come in. */
function toOpeningProgress(bag: Partial<ChatConfigurationBag>): ChatCardProgress {
    return bag.isFirstOpening === true && bag.roomCount
        ? { kind: "working", heading: "Creating your rooms.", text: `${toCount(bag.roomCount, "room", "rooms")} for ${toCount(bag.personCount ?? 0, "person", "people")}. ${leaveSentence}` }
        : { kind: "working", heading: "Opening chat.", text: `Rooms and people are brought up to date first. ${leaveSentence}` };
}

/** The line that says how old the copy in chat is. */
function toSyncProgress(bag: Partial<ChatConfigurationBag>): ChatCardProgress | null {
    if (bag.isSyncLate === true) {
        return { kind: "late", heading: "", text: bag.lastSyncedText ? `Rooms and people were last up to date ${bag.lastSyncedText}.` : "Rooms and people were never brought up to date." };
    }

    return bag.lastSyncedText
        ? { kind: "done", heading: "", text: `Rooms and people are up to date. Last checked ${bag.lastSyncedText}.` }
        : null;
}

/**
 * A number with its word, as in "1,830 people".
 *
 * @param count The number.
 * @param one The word for one.
 * @param many The word for any other number.
 */
function toCount(count: number, one: string, many: string): string {
    return `${asFormattedString(count)} ${pluralConditional(count, one, many)}`;
}

/** What the count on the setup form says. */
export type ChatSetupCount = {
    heading: string;
    text: string;

    /** What the numbers alone would hide, one sentence each. */
    notes: string[];
};

/**
 * Puts a count of what enabling chat would do in words.
 *
 * @param preview The count.
 * @param minimumAge The minimum age it was counted for.
 *
 * @returns The sentences.
 */
export function toSetupCount(preview: ChatSetupPreviewBag, minimumAge: number): ChatSetupCount {
    const notes: string[] = [];

    if (preview.publicRoomCount > 0) {
        notes.push(preview.publicRoomCount === 1
            ? "1 of the rooms is public: anyone in chat can find it and join."
            : `${asFormattedString(preview.publicRoomCount)} of the rooms are public: anyone in chat can find them and join.`);
    }

    if (preview.groupStayingOffCount > 0) {
        notes.push(preview.groupStayingOffCount === 1
            ? "1 group of these types gets no room, because chat is turned off on the group itself."
            : `${asFormattedString(preview.groupStayingOffCount)} groups of these types get no room, because chat is turned off on the groups themselves.`);
    }

    if (preview.roomCount === 0) {
        return { heading: "This creates no rooms yet.", text: "A room appears as soon as there is an active group to make it for.", notes };
    }

    return {
        heading: `This creates ${toCount(preview.roomCount, "room", "rooms")} for ${toCount(preview.personCount, "person", "people")}.`,
        text: `${asFormattedString(preview.allowedPersonCount)} of them ${pluralConditional(preview.allowedPersonCount, "is", "are")} ${minimumAge} or over and can open chat.`,
        notes
    };
}

/**
 * Whether a minimum age may be saved.
 *
 * @param minimumAge The age as entered.
 */
export function isMinimumAgeAllowed(minimumAge: number | null | undefined): minimumAge is number {
    return typeof minimumAge === "number" && Number.isInteger(minimumAge) && minimumAge >= lowestMinimumAge;
}
