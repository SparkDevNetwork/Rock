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

/** A picture on this computer that the window holds, for chat's own viewer. */
export type ChatPluginPicture = {
    id: string;

    /** Where the picture is drawn from, such as an object URL. */
    url: string;

    /** What the viewer calls it. */
    name: string;
};

/** What the window says once it is closed, in chat's own notice. */
export type ChatPluginNotice = {
    text: string;

    /** A failure stays until it is closed; anything else goes by itself. */
    isFailure?: boolean;

    /** The notice's one button, which opens the window again; none without words for it. */
    actionLabel?: string;
};

/** All a plugin's window can ask of chat. It is given no token, no message and no way to the platform. */
export type ChatPluginWindowCalls = {
    close: () => void;
    notify: (notice: ChatPluginNotice) => void;
};

/**
 * Chat's own parts, so a window looks as the rest of chat does. Chat's sheet is on the page too:
 * its color variables, and chat-refusal for a line about a failure beside a button.
 */
export type ChatPluginWindowParts = {
    /** Faces: people (name and photoUrl) and size. */
    avatar: Component;

    /** kind ("brand", "soft", "line" or "ghost"), size, busy and disabled. */
    button: Component;

    /** The one text box: v-model, placeholder, and isMultiline for several lines that fill the box. */
    field: Component;

    /** One of chat's icons: name and size. */
    icon: Component;

    /** icon, label, tone ("media" over a picture) and size. */
    iconButton: Component;

    /** Chat's own viewer: pictures, noun for its steps' names, and an exposed open taking a picture's id. */
    pictureViewer: Component;
};

/**
 * What chat gives the one component a plugin registers as its window, as its chat prop. The
 * component is made as the window opens and gone as it closes, so what should outlast that is the
 * plugin's to keep. A control marked data-autofocus takes focus first.
 */
export type ChatPluginWindow = ChatPluginWindowCalls & {
    parts: ChatPluginWindowParts;
    isPhone: Readonly<Ref<boolean>>;

    /**
     * The reader, with the name they go by apart, and the alias chat is open for, so a window can refuse to
     * send what one person began as another who signed in since.
     */
    me: Readonly<Ref<{ name: string, nickName: string, photoUrl: string | null, personAliasGuid: string }>>;
};
