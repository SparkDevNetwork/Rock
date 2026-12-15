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
// it posted, in every channel the reader can read, and lets the people allowed post as it now.

import { RoomPick, TimelineMessage } from "../ChatShell/types.partial";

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

    /** Where the next older page of its posts is read from; none once no older posts are left. */
    nextCursor?: number | null;

    /** Who may post as it, by the names Rock security gives them. */
    posterNames: string[];

    /** The bot's entity type, which Rock's security dialog opens the bot by; null for a reader who may not change who posts. */
    securityEntityTypeIdKey: string | null;

    /** The workflows posting as it; empty for a reader who may not post as it. */
    workflows: BotWorkflow[];
};

/** A bot's three facts as the New bot and Edit dialogs save them. */
export type BotFacts = {
    name: string;

    description: string;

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

    /** Rock's Workflow Configuration page, for a reader it lets in; null for anyone else. */
    workflowHelpUrl?: string | null;

    /** The bot the address names, as a bot's card in chat links here; null to open the first. */
    selectedBotIdKey?: string | null;

    /** The signed-in person, for the chat's own parts. */
    personAliasGuid?: string | null;

    personName?: string | null;

    personPhotoUrl?: string | null;
};

/**
 * What a request to the block came to: its answer, or the reason it was refused in the server's
 * own words, which the page shows as given.
 */
export type BotAnswer<T> = { isOk: true, value: T } | { isOk: false, reason: string };
