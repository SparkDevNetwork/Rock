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
// The one window a plugin may supply, as the block wires it: whether chat offers it, the ways in, and
// the few things it may ask of chat. What it holds is the plugin's alone.
import { nextTick, Ref, ref } from "vue";
import type { ChatPluginNotice, ChatPluginWindowCalls } from "@Obsidian/Types/Communication/chatPluginWindow";
import type { ChatPluginWindowBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatShell/chatPluginWindowBag";
import { PluginWindowWay } from "../chatSession.partial";
import type { ToastNotice } from "../components/errorToast.partial.obs";

/** What the window's wiring reads from the block. */
export type PluginWindowDependencies = {
    /** The window a plugin supplied, if one did. */
    window: ChatPluginWindowBag | null | undefined;

    isSettingsOpen: Readonly<Ref<boolean>>;
    closeSettings: () => void;
    showNotice: (notice: ToastNotice) => void;
};

/**
 * Creates the way to the plugin's window and what the window may ask of chat.
 *
 * @param dependencies What the wiring reads from the block.
 *
 * @returns The way in while a plugin supplies a window, whether it is open, and its calls.
 */
export function usePluginWindow(dependencies: PluginWindowDependencies) {
    const { window: supplied, isSettingsOpen, closeSettings, showNotice } = dependencies;

    const isPluginWindowOpen = ref(false);

    /** Settings goes first and gives focus back to what opened it, which the window then returns to. */
    async function open(): Promise<void> {
        if (isSettingsOpen.value) {
            closeSettings();
            await nextTick();
        }
        isPluginWindowOpen.value = true;
    }

    function close(): void {
        isPluginWindowOpen.value = false;
    }

    function notify(notice: ChatPluginNotice): void {
        showNotice({
            code: "plugin-window",
            text: notice.text,
            icon: notice.isFailure ? "alert" : "check",
            tone: notice.isFailure ? "failure" : "info",
            action: notice.actionLabel ? { label: notice.actionLabel, onPress: () => void open() } : undefined
        });
    }

    // The ways in are the person's menu and About, which name it by its title; the short label and
    // tooltip a plugin still sends were for a button in the sidebar's foot, which is gone.
    const pluginWindow: PluginWindowWay | null = supplied?.componentUrl && supplied.title
        ? {
            title: supplied.title,
            tag: supplied.tag || undefined,
            description: supplied.description || undefined,
            open: () => void open()
        }
        : null;

    const pluginWindowCalls: ChatPluginWindowCalls = { close, notify };

    return { pluginWindow, isPluginWindowOpen, pluginWindowCalls };
}
