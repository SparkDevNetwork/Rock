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
// What the Chat Bots page reads and sends, in the shapes its block answers with. A bot is only an
// identity: a name, a face, a description, who may post as it, and on or off. The page shows what
// it posted and what is coming up, in every channel the reader can read, and lets the people allowed
// post as it now or at one later time.

import { WallTime } from "../ChatShell/sendLater.partial";
import { DisplayPiece, RoomPick, TimelineMessage } from "../ChatShell/types.partial";

/** One bot as the page lists it, with what the reader may do with it. */
export type ChatBot = {
    /** Rock's key for the bot, which every block action names it by. */
    idKey: string;

    name: string;

    photoUrl: string | null;

    /** What it posts about, shown on its card and in the side panel; empty for none. */
    description: string;

    /** Off stops every post as it, from the page and from workflows; a bot is never deleted. */
    isActive: boolean;

    /** Whether the reader holds the bot's Post right, so the To field and the box are offered. */
    canPost: boolean;

    /** Whether the reader may edit the bot: its name, face, description and On. */
    canEdit: boolean;

    /** When it last posted in a channel the reader can read, for the list's time; null with none. */
    lastPostAt: string | null;

    /** Its last post's words in a channel the reader can read, one line, for the list; null with none. */
    lastPostPreview: string | null;
};

/** Who actually posted as the bot: a person on this page, or a workflow. */
export type BotPoster = {
    kind: "person" | "workflow";

    /** The person's full name, or the workflow type's name. */
    name: string;
};

/** One post of the bot's, exactly as members see it, with the channel it went to and who posted it. */
export type BotPost = {
    /** The message in chat's own shape, so chat's own row draws it. */
    message: TimelineMessage;

    channel: RoomPick;

    /** Who posted it; null for a reader who may view the bot but not post as it, who is never told. */
    poster: BotPoster | null;
};

/** Why a scheduled post did not go out at its time. */
export type NotPostedReason = "off" | "cannot_post" | "listed_word" | "late" | "chat_was_off";

/** One post scheduled as the bot: waiting for its time, or one that did not post. */
export type QueuedPost = {
    /** The scheduled post's own id, made by the page that scheduled it; no message's. */
    id: string;

    /** Which version of it this is, which a change or a cancel of it names. */
    revision: number;

    /** Where it goes; null for a room its scheduler can no longer read, which is then named nowhere. */
    channel: RoomPick | null;

    /** Its words as typed; null of a bot the reader blocked, whose words are never sent. */
    body: string | null;

    /** Its words as chat draws them; null for plain words and for withheld ones. */
    pieces: DisplayPiece[] | null;

    /** When it posts, on the church's wall clock. */
    at: WallTime;

    /** The posting instant, including which occurrence of a repeated minute. */
    sendAtUtcMs?: number;

    /** The full name of who scheduled it, or last edited it. */
    scheduledBy: string;

    /** Why it did not post; null while it waits. */
    notPostedReason: NotPostedReason | null;

    /** Whether the reader may change it; anyone shown it may cancel it. */
    canEdit: boolean;
};

/** One workflow type whose send action posts as the bot, and when it last did. */
export type BotWorkflow = {
    name: string;

    /** When it last posted as the bot; null when it has not yet. */
    lastPostedAt: string | null;

    /** Its configuration in Rock. */
    url: string;
};

/** Everything the page shows for one bot once it is opened, in one answer. */
export type BotDetail = {
    bot: ChatBot;

    /** Its posts, oldest first. */
    posts: BotPost[];

    /**
     * What is scheduled as it, what did not post first, then by time: the queue in every channel the
     * reader can read for someone who may post as it, and only what they scheduled for anyone else.
     * None on an older page of posts.
     */
    comingUp?: QueuedPost[] | null;

    /** The time now on the church's wall clock, to the second. */
    churchNow?: string | null;

    /** The server instant and IANA zone that keep the church clock true between reads. */
    nowUtcMs?: number;
    churchTimeZone?: string;

    /** The line that names the church's time zone. */
    churchZoneNote?: string | null;

    /** Where the next older page of its posts is read from; none once no older posts are left. */
    nextCursor?: number | null;

    /** Who may post as it, by the names Rock security gives them. */
    posterNames: string[];

    /** The bot's entity type, which Rock's security dialog opens the bot by; null for a reader who may not administrate the bot, whom that dialog refuses. */
    securityEntityTypeIdKey: string | null;

    /** The workflows posting as it; empty for a reader who may not post as it. */
    workflows: BotWorkflow[];
};

/**
 * Why the box's words did not go, kept with them until they or the time change. It leads with what
 * did not happen: null for the bot's own "didn't post", empty where nobody can tell.
 */
export type Refusal = { lead: string | null, reason: string };

/** A post as it was asked to be scheduled. */
export type PlannedPost = { channelId: string, body: string, at: WallTime };

/** The request to repeat unchanged when its answer is lost. */
export type ScheduleAttempt = { id: string, planned: PlannedPost };

/** A row the feed brings into view: a post, or a scheduled one. */
export type FeedReveal = { kind: "post", id: number } | { kind: "queued", id: string };

/** A bot's three facts as the New bot and Edit dialogs save them, an edit naming only those it changed. */
export type BotFacts = {
    /** Null where an edit left it alone, which keeps the one Rock has. */
    name: string | null;

    /** Null where an edit left it alone; empty for none. */
    description: string | null;

    /** Whether the photo changed: a new one uploaded, or the old one removed; false keeps it. */
    isPhotoChanged: boolean;

    /** The uploaded photo's file, as Rock's uploader names it, once changed; null for no photo. */
    photoFileGuid: string | null;
};

/** What the block hands the page as it loads. */
export type BotsPageConfig = {
    /** Why the page cannot show, in Rock's words; null when it can. */
    errorMessage?: string | null;

    /** Every bot the reader may view, on and off. */
    bots?: ChatBot[] | null;

    /** Whether the reader may make a new bot. */
    canCreate?: boolean;

    /** The binary file type a bot's photo is uploaded as. */
    photoFileTypeGuid?: string | null;

    /** Who can post as a new bot until someone changes it, by Rock security's names. */
    defaultPosterNames?: string[] | null;

    /** The bot entity type, which Rock's security dialog opens a new bot by once made; null for a reader who may not administrate a new bot. */
    securityEntityTypeIdKey?: string | null;

    /** Rock's Workflow Configuration page, for a reader it lets in; null for anyone else. */
    workflowHelpUrl?: string | null;

    /** The bot the address names, as a bot's card in chat links here; null to open the first. */
    selectedBotIdKey?: string | null;

    /** The signed-in person, for the chat's own parts. */
    personAliasGuid?: string | null;

    /** The organization's id in chat, which its drafts on this device are kept under. */
    tenantId?: string | null;

    personName?: string | null;

    personPhotoUrl?: string | null;
};

/**
 * What a request to the block came to: its answer, or the reason it was refused in the server's
 * own words, which the page shows as given. A write whose answer was lost is unsure: it may have
 * been done, so the page reads again and never calls it refused.
 */
export type BotAnswer<T> = { isOk: true, value: T } | { isOk: false, reason: string, isUnsure?: true, isChanged?: true };
