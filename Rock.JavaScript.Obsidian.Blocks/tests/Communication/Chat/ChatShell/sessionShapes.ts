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
// A session context for a spec to mount a part under, as the shell provides one: a part reads the
// phone flag and the signed-in person from it rather than from its own inputs.
import { computed, ref } from "vue";
import { ChatMe, chatSessionKey, SessionContext } from "../../../../src/Communication/Chat/ChatShell/chatSession.partial";
import { BackStack, noBackStack } from "../../../../src/Communication/Chat/ChatShell/composables/useBackStack.partial";
import { ComputerChoices, LightOrDark, TextSize } from "../../../../src/Communication/Chat/ChatShell/composables/useComputerChoices.partial";
import { EmojiGlyph } from "../../../../src/Communication/Chat/ChatShell/types.partial";
import { AnimationsChoice } from "../../../../src/Communication/Chat/ChatShell/ui/viewport.partial";

/** What a spec sets of the session; the rest reads as a wide window with no one signed in. */
export type SessionShape = {
    points?: boolean;
    setHelped?: SessionContext["setHelped"];
    pointImage?: SessionContext["pointImage"];

    /** The page about points a plugin supplies and its way in; none by default. */
    pointPage?: { title: string, open: () => void, fetchEarly?: () => void };

    /** The window a plugin supplies, with its words and its way in; none by default. */
    pluginWindow?: SessionContext["pluginWindow"];

    isPhone?: boolean;

    /** Whether the header is compact, a tablet's width or narrower; a phone's always is. */
    isCompact?: boolean;

    me?: Partial<ChatMe>;
    churchName?: string;
    backStack?: BackStack;

    /** The church's emoji catalog as the shell holds it once loaded; none by default. */
    emoji?: EmojiGlyph[];
    /** The reader's highlight words, as her settings hold them; none by default. */
    highlightWords?: string[];

    /** Whether the reader is a Chat Administrator, who may pin in any channel they read; not by default. */
    isChatAdministrator?: boolean;

    /** The church's campus names by guid in lower case; none by default. */
    campusNames?: Record<string, string>;

    /** Whether chat reaches its server, as the connection owner says; it does by default. */
    connection?: "ok" | "offline" | "ourSide";

    /** Whether the reader has DM Access, which Forward and Reply in direct message need; not by default. */
    canDirectMessage?: boolean;

    /** This computer's text size and Enter choice; the defaults when not given. */
    computer?: ComputerChoices;
};

/**
 * The session as a spec's mount provides it: `mount(Part, { global: { provide: providedSession({ isPhone: true }) } })`.
 *
 * @param shape What the spec sets.
 *
 * @returns The provide map.
 */
export function providedSession(shape: SessionShape = {}): Record<symbol, SessionContext> {
    const me: ChatMe = { personAliasGuid: "", name: "", photoUrl: null, ...shape.me };
    return {
        [chatSessionKey as symbol]: {
            pointsEnabled: ref(shape.points ?? false),
            pointImage: shape.pointImage,
            pointPage: ref(shape.pointPage ? { fetchEarly: () => undefined, ...shape.pointPage } : null),
            pluginWindow: shape.pluginWindow,
            setHelped: shape.setHelped,
            isPhone: ref(shape.isPhone ?? false),
            isCompact: ref(shape.isCompact ?? shape.isPhone ?? false),
            me: computed(() => me),
            church: { name: shape.churchName ?? "" },
            emojiSource: shape.emoji
                ? ref({ favorites: [], catalog: shape.emoji.map(glyph => ({ ...glyph, category: "people", keywords: [] })), recents: [], churchName: "" }) as SessionContext["emojiSource"]
                : null,
            mentionSource: () => null,
            backStack: shape.backStack ?? noBackStack,
            highlightWords: ref(shape.highlightWords ?? []),
            isChatAdministrator: ref(shape.isChatAdministrator ?? false),
            campusNames: ref(shape.campusNames ?? {}),
            connection: ref({ cause: shape.connection ?? "ok", isFirstLoad: false, isTrying: false }),
            canDirectMessage: ref(shape.canDirectMessage ?? false),
            computer: shape.computer
        }
    };
}

/** A back stack that records what is held, for a part's cells; Back closes the newest held layer. */
export type RecordedBackStack = {
    stack: BackStack;

    /** Every layer held now, oldest first. */
    held: Array<{ back: () => void }>;

    /** The system Back: asks the newest held layer's owner to close it. */
    back: () => void;
};

/**
 * A back stack that records holds instead of writing history.
 *
 * @returns The stack and what it holds.
 */
export function recordingBackStack(): RecordedBackStack {
    const held: Array<{ back: () => void }> = [];
    const stack: BackStack = {
        screens: () => undefined,
        hold: back => {
            const layer = { back };
            held.push(layer);
            return () => {
                const at = held.indexOf(layer);
                if (at >= 0) {
                    held.splice(at, 1);
                }
            };
        },
        rewriteAddress: () => undefined
    };
    return { stack, held, back: () => held[held.length - 1]?.back() };
}

/**
 * A computer's choices as plain refs, for a spec to set and a part to change.
 *
 * @param isEnterSending Whether Enter sends.
 * @param textSize How large message text is.
 *
 * @returns The choices, which keep nothing.
 */
export function computerOf(isEnterSending = true, textSize: TextSize = "default"): ComputerChoices {
    const enter = ref(isEnterSending);
    const size = ref<TextSize>(textSize);
    const animations = ref<AnimationsChoice>("system");
    const lightOrDark = ref<LightOrDark | null>(null);
    const isWelcomed = ref(true);
    return {
        isEnterSending: enter,
        isWelcomed,
        textSize: size,
        animations,
        lightOrDark,
        unkept: ref({ textSize: false, enterSending: false, animations: false, lightOrDark: false }),
        setEnterSending: isOn => {
            enter.value = isOn;
        },
        setTextSize: value => {
            size.value = value;
        },
        setAnimations: value => {
            animations.value = value;
        },
        setLightOrDark: value => {
            lightOrDark.value = value;
        },
        setWelcomed: () => {
            isWelcomed.value = true;
        }
    };
}
