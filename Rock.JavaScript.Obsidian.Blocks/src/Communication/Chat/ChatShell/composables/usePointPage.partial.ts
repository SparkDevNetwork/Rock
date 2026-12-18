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
// The one page about points a plugin may supply, as the block wires it: whether chat offers it, the
// way in, and the few things it may ask of chat. What it shows is the plugin's alone.
import { computed, nextTick, Ref, watch } from "vue";
import type { ChatPointPageCalls, ChatPointPeriod, ChatPointReading } from "@Obsidian/Types/Communication/chatPointPage";
import type { ChatPointPageBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatShell/chatPointPageBag";
import type { ToastNotice } from "../components/errorToast.partial.obs";
import type { ChatShell } from "../shell.partial";
import { ChatPerson, SidebarRow } from "../types.partial";
import { personFace } from "../ui/face.partial";
import type { Frame } from "./useFrameView.partial";
import { fetchPluginCodeEarly } from "../pluginCode.partial";
import { lockedReason } from "./useSend.partial";

/** What the page's wiring reads from the block. */
export type PointPageDependencies = {
    /** The block's shell, read on every use since a birthdate replaces it. */
    shell: Readonly<Ref<ChatShell>>;

    /** The page a plugin supplied, if one did. */
    page: ChatPointPageBag | null | undefined;

    activeRow: Readonly<Ref<SidebarRow | null>>;
    frame: Pick<Frame, "mainView" | "openMainView" | "closeMainView" | "openFromMainView" | "isNewMessageHeldUnder">;
    openPerson: ChatPointPageCalls["openPerson"];

    /** Begins a mention in the open conversation's box, with words to stand after the person chosen. */
    startMention: (after: string) => void;

    showNotice: (notice: ToastNotice) => void;
};

/** chat_list_points' answer. */
type PointList = {
    points: number;
    people_count: number;
    people: Array<ChatPerson & { points: number, place: number }>;
    mine: { points: number, place: number | null, is_tied: boolean };
};

/**
 * Creates the way to the plugin's page and what the page may ask of chat.
 *
 * @param dependencies What the wiring reads from the block.
 *
 * @returns The page while chat offers it, with its way in, and the page's calls.
 */
export function usePointPage(dependencies: PointPageDependencies) {
    const { shell, page, activeRow, frame } = dependencies;

    const pointPage = computed(() => page?.componentUrl && page.title && shell.value.channels.pointsEnabled ? { title: page.title, open, fetchEarly } : null);

    /** The profile the points were pressed in goes, also where the page is the one already under it. */
    function open(): void {
        shell.value.profile.closeCard();
        void frame.openMainView("points");
    }

    /** A way in coming into sight fetches the page's code, so the page opened from it is drawn at once. */
    function fetchEarly(): void {
        if (page?.componentUrl) {
            fetchPluginCodeEarly(page.componentUrl);
        }
    }

    async function read(period: ChatPointPeriod, limit: number): Promise<ChatPointReading | null> {
        const result = await shell.value.readPoints({ p_days: period, p_limit: limit });
        if (!result.ok) {
            return null;
        }

        const list = result.data as PointList;
        return {
            points: list.points,
            peopleCount: list.people_count,
            people: list.people.map(person => ({ personAliasGuid: person.person_alias_guid, ...personFace(person), points: person.points, place: person.place })),
            mine: { points: list.mine.points, place: list.mine.place, isTied: list.mine.is_tied }
        };
    }

    /**
     * Begins a point where one counts: the channel open under the page, its people picker up and the
     * sign waiting to follow the person chosen. The reader sends it, so nothing is given by a press.
     * New message waiting under the page keeps its people and words: opening the channel would let
     * them go, and leaving its conversation live under the channel would send there.
     */
    async function startPoint(): Promise<void> {
        if (frame.isNewMessageHeldUnder()) {
            dependencies.showNotice({ code: "points-new-message", text: "Points are given in channels. Send or close your new message first.", icon: "hash" });
            return;
        }

        const row = activeRow.value;
        if (row?.room_kind !== "channel" || !row.is_member || !row.can_mention || lockedReason(row, shell.value.state.service)) {
            dependencies.showNotice({ code: "points-channel", text: "Points are given in channels. Open one, then type @name ++.", icon: "hash" });
            return;
        }

        await frame.openFromMainView(row.channel_id);
        await nextTick();
        dependencies.startMention("++ ");
    }

    const pointPageCalls: ChatPointPageCalls = {
        read,
        openPerson: dependencies.openPerson,
        startPoint: () => void startPoint(),
        close: () => frame.closeMainView()
    };

    // Turned off while the page is open, points take their page with them.
    watch(pointPage, offered => {
        if (!offered && frame.mainView.value === "points") {
            frame.closeMainView();
        }
    });

    return { pointPage, pointPageCalls };
}
