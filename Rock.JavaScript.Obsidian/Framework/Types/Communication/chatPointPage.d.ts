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

import { Component, Ref } from "vue";

/** The days a reading covers, counted back from now, or null for all time. */
export type ChatPointPeriod = 7 | 30 | null;

/** A person as chat shows them, by their primary alias. */
export type ChatPointPerson = {
    personAliasGuid: string;
    name: string;
    photoUrl: string | null;
};

/** A person with points in a period. People with the same number share a place. */
export type ChatPointStanding = ChatPointPerson & {
    points: number;
    place: number;
};

/**
 * A period's first people, most points first. The people, the totals and the reader's own place are of
 * one moment, so a page shows one reading at a time and never joins two.
 */
export type ChatPointReading = {
    points: number;
    peopleCount: number;
    people: ChatPointStanding[];

    /** The reader's own, with no place while they have no points. */
    mine: {
        points: number;
        place: number | null;
        isTied: boolean;
    };
};

/** All a page about points can ask of chat. It is given no token and no other way to the platform. */
export type ChatPointPageCalls = {
    /** Reads a period's first people, up to 2,000. Null when they could not be read. */
    read: (period: ChatPointPeriod, limit: number) => Promise<ChatPointReading | null>;

    /** Opens a person's profile beside what was pressed, as a name anywhere in chat does. */
    openPerson: (personAliasGuid: string, opener: HTMLElement) => void;

    /** Closes the page and begins a point in the open channel's message box, which the reader picks a person for and sends. */
    startPoint: () => void;

    close: () => void;
};

/**
 * Chat's own parts, so a page looks as the rest of chat does. Chat's sheet is on the page too:
 * its color variables, and chat-skeleton for a part still loading.
 */
export type ChatPointPageParts = {
    /** Faces: people (name and photoUrl) and size. */
    avatar: Component;

    /** kind ("brand", "line" or "ghost"), size and busy. */
    button: Component;

    /** title, text, tone ("error"), actionLabel, and an action event. */
    emptyState: Component;

    /** A line about a failure in place: note, with kind ("error" or "info"), text, and retry for its Try again. */
    inlineNotice: Component;

    /** The end of a growing list: name, label, load, isFailed and failure. */
    loadMoreRow: Component;

    /** One choice of a few: options (value and label), and v-model. */
    segmented: Component;
};

/** What chat gives the one component a plugin registers as its page about points, as its chat prop. The component may emit subtitle, the line under the title. */
export type ChatPointPage = ChatPointPageCalls & {
    parts: ChatPointPageParts;
    isPhone: Readonly<Ref<boolean>>;

    /** The reader. */
    me: Readonly<Ref<ChatPointPerson>>;

    /** The header's place before Close, for a Teleport. */
    headerEnd: Readonly<Ref<HTMLElement | null>>;
};
