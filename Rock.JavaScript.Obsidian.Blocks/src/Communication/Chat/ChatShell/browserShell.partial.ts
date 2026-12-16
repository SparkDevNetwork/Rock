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
// The shell as the Chat block builds it in a real page: Rock's block actions for the church token
// and the doors, the platform's client, the browser's fetch and storage, and its web push with
// the one Firebase app the block keeps. The shell itself takes all of these as options so it runs
// anywhere; this is the one place that hands it the page's own.
import { createClient } from "@Obsidian/Libs/supabase";
import { InvokeBlockActionFunc } from "@Obsidian/Types/Utility/block";
import { ChatChurchTokenBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatShell/chatChurchTokenBag";
import { ChatMemberRightsBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatShell/chatMemberRightsBag";
import { ChatMembershipResultBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatShell/chatMembershipResultBag";
import { ChatPersonSettingResultBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatShell/chatPersonSettingResultBag";
import { ChatProfileDetailsBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatShell/chatProfileDetailsBag";
import { DoorResult } from "./composables/useDirectMessage.partial";
import { ChatShell, createChatShell, PlatformClientLike, ShellOptions } from "./shell.partial";

/** What the block hands in once, for every shell it builds. */
export type BrowserShellOptions = {
    /** The channel a link to the page names, if any. */
    linkedChannelId: string | null;

    areSharedChannelsFilteredByCampus: boolean;

    /**
     * Whether the person's sign-in outlasts the browser session, which the sign-in mark lasts as
     * long as, and without which this browser never registers for push.
     */
    isSignInPersisted: boolean;

    /** Shows a toast that is not a failure. */
    notify: NonNullable<ShellOptions["notify"]>;

    /** Says a sentence to a screen reader in the chat's one voice. */
    announce: NonNullable<ShellOptions["announce"]>;

    /** Calls one of the Chat block's actions in Rock. */
    invokeBlockAction: InvokeBlockActionFunc;

    /** The frame's views a jump from the mentions inbox lands in. */
    mentionViews: NonNullable<ShellOptions["mentionViews"]>;
};

/** The cookie Rock reads at sign-out to take this browser out of push. */
const pushCookieName = "rock_chat_push";

/**
 * The cookie Rock's sign-out expires. Storage is the browser's alone, so a block that finds this
 * gone knows someone signed out here and forgets the drafts on this device before showing any.
 */
export const signInMarkCookieName = "rock_chat_signed_in";

/** How long a throwaway worker is given to run, an estimate well past a worker's start on a slow phone. */
const workerProbeMs = 2_000;

/**
 * Whether a worker can run on this page. The realtime client sends its heartbeat from a worker of
 * its own, made from a blob, so a hidden tab's slowed timers cannot let the socket time out; on a
 * site that blocks such workers it disconnects at the worker's error instead. A throwaway worker
 * made the same way answers whether its own would run.
 *
 * @returns True once a throwaway worker ran; false where it could not, or did not in time.
 */
export function probeHeartbeatWorker(): Promise<boolean> {
    if (typeof Worker !== "function" || typeof URL.createObjectURL !== "function") {
        return Promise.resolve(false);
    }

    return new Promise(resolve => {
        let worker: Worker | null = null;
        let url: string | null = null;
        let timer: ReturnType<typeof setTimeout> | null = null;
        let isDone = false;
        const finish = (hasRun: boolean): void => {
            if (isDone) {
                return;
            }
            isDone = true;
            if (timer !== null) {
                clearTimeout(timer);
            }
            worker?.terminate();
            if (url !== null) {
                URL.revokeObjectURL(url);
            }
            resolve(hasRun);
        };

        try {
            url = URL.createObjectURL(new Blob(["postMessage(true);"], { type: "application/javascript" }));
            worker = new Worker(url);
        }
        catch {
            // a site's policy can refuse the worker as it is made
            finish(false);
            return;
        }
        worker.onmessage = () => finish(true);
        worker.onerror = () => finish(false);
        timer = setTimeout(() => finish(false), workerProbeMs);
    });
}

/**
 * The sign-in mark as this browser keeps it. A sign-in that ends with the browser session gets a
 * mark that ends with it, so closing the browser on a shared computer, which Rock never sees as a
 * sign-out, forgets the drafts too; a kept sign-in's mark lasts a year, written again on every load.
 *
 * @param isSignInPersisted Whether the sign-in outlasts the browser session.
 *
 * @returns The mark.
 */
export function browserSignInMark(isSignInPersisted: boolean): NonNullable<ShellOptions["signInMark"]> {
    return {
        isSet: () => document.cookie.split("; ").some(part => part.startsWith(`${signInMarkCookieName}=`)),
        set: () => {
            const lifetime = isSignInPersisted ? "; max-age=31536000" : "";
            const secure = window.location.protocol === "https:" ? "; Secure" : "";
            document.cookie = `${signInMarkCookieName}=1; path=/${lifetime}; SameSite=Lax${secure}`;
        }
    };
}

/**
 * How long one of Rock's doors may go unanswered before it is taken as unreached, an estimate: no
 * call waits forever, and a door answers well inside it when Rock is up.
 */
export const doorTimeLimitMs = 15_000;

/**
 * Rock's block actions with a time limit: one unanswered past it answers as Rock not reached, with
 * no status, so every door says what it says when nothing answered and may be asked again.
 *
 * @param invoke The block's own action call.
 *
 * @returns The same call, limited.
 */
function withDoorTimeLimit(invoke: InvokeBlockActionFunc): InvokeBlockActionFunc {
    return (<T>(action: string, args?: Record<string, unknown>) => {
        let timer: ReturnType<typeof setTimeout> | undefined;
        const unanswered = new Promise<Awaited<ReturnType<InvokeBlockActionFunc>>>(resolve => {
            timer = setTimeout(() => resolve({ isSuccess: false, isError: true, statusCode: 0, errorMessage: null, data: null } as Awaited<ReturnType<InvokeBlockActionFunc>>), doorTimeLimitMs);
        });
        return Promise.race([invoke<T>(action, args), unanswered]).finally(() => clearTimeout(timer));
    }) as InvokeBlockActionFunc;
}

/**
 * The code for a door that decided nothing. Status 0 is no answer at all, the time limit's or a
 * request that never reached Rock, so it may be the connection and the connection owner checks;
 * any status Rock answered with is Rock's own fault, the place's to say.
 *
 * @param result What the block action answered.
 *
 * @returns door.unreachable for no answer, else door.unavailable.
 */
function undecidedCode(result: { statusCode: number }): "door.unreachable" | "door.unavailable" {
    return result.statusCode === 0 ? "door.unreachable" : "door.unavailable";
}

/**
 * Makes the block's shell builder. A birthdate save replaces the shell with one for the session
 * it answers with, so the builder is kept for the block's life and every shell it builds shares
 * the one Firebase app, which Firebase refuses to make twice under its name.
 *
 * @param options What the block hands in once.
 *
 * @returns A function that builds the shell for a session.
 */
export function createBrowserShellBuilder(options: BrowserShellOptions): (session: ShellOptions["session"]) => ChatShell {
    const invokeBlockAction = withDoorTimeLimit(options.invokeBlockAction);
    let firebaseAppInstance: unknown = null;

    /** The block's one Firebase app, made on the first token and reused for every later one. */
    function firebaseApp(firebase: typeof import("@Obsidian/Libs/firebase"), web: Record<string, unknown>): ReturnType<typeof firebase.initializeApp> {
        firebaseAppInstance ??= firebase.initializeApp(web, "rock-chat");
        return firebaseAppInstance as ReturnType<typeof firebase.initializeApp>;
    }

    /** This browser's web push, or undefined where it has none. */
    function browserPush(): ShellOptions["push"] {
        const desktop = window.rockChatDesktop;
        if (!("Notification" in window) || (!desktop && (!("serviceWorker" in navigator) || !("PushManager" in window)))) {
            return undefined;
        }

        return {
            // a sign-in that ends with the browser session never registers, since closing the
            // browser is no sign-out Rock sees
            isSignInKept: options.isSignInPersisted,
            desktopDevice: desktop ? async () => {
                const key = "rock-chat:desktop-device";
                const token = localStorage.getItem(key) ?? crypto.randomUUID();
                localStorage.setItem(key, token);
                const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(token));
                const id = Array.from(new Uint8Array(digest), byte => byte.toString(16).padStart(2, "0")).join("");
                return { token, id };
            } : undefined,
            pagePath: window.location.pathname,
            permission: () => Notification.permission,
            requestPermission: () => Notification.requestPermission(),
            // Its own folder as its scope, so it never takes the site root from a worker a
            // church's theme registers there.
            registerWorker: pagePath => navigator.serviceWorker.register(
                `/Scripts/Rock/Chat/chatPushWorker.js?page=${encodeURIComponent(pagePath)}`,
                { scope: "/Scripts/Rock/Chat/" }),
            getToken: async (web, vapidKey, registration) => {
                const firebase = await import("@Obsidian/Libs/firebase");
                return firebase.getToken(firebase.getMessaging(firebaseApp(firebase, web)), {
                    vapidKey,
                    serviceWorkerRegistration: registration as ServiceWorkerRegistration
                });
            },
            readCookie: () => {
                const pair = document.cookie.split("; ").find(part => part.startsWith(`${pushCookieName}=`));
                return pair ? decodeURIComponent(pair.slice(pushCookieName.length + 1)) : null;
            },
            writeCookie: token => {
                const secure = window.location.protocol === "https:" ? "; Secure" : "";
                // a year, a choice: the block writes it again on every load while push is on
                document.cookie = token
                    ? `${pushCookieName}=${encodeURIComponent(token)}; path=/; max-age=31536000; SameSite=Lax${secure}`
                    : `${pushCookieName}=; path=/; max-age=0; SameSite=Lax${secure}`;
            }
        };
    }

    /**
     * Asks one of Rock's membership doors. Rock answering without the door's result decided
     * nothing, so the person may ask again: no answer at all is unreached, which may be the
     * connection, and an answer without the result is unavailable, Rock's own fault.
     */
    async function membershipDoor(action: string, args: Record<string, unknown>): Promise<ChatMembershipResultBag> {
        const result = await invokeBlockAction<ChatMembershipResultBag>(action, args);
        if (result.isSuccess && result.data) {
            return result.data;
        }

        return { code: undecidedCode(result), message: result.errorMessage ?? null, isPending: false };
    }

    return session => createChatShell({
        session,
        linkedChannelId: options.linkedChannelId,
        notify: options.notify,
        announce: options.announce,
        mentionViews: options.mentionViews,
        areSharedChannelsFilteredByCampus: options.areSharedChannelsFilteredByCampus,
        mintChurchToken: async () => {
            const result = await invokeBlockAction<ChatChurchTokenBag>("MintChurchToken");
            return { isSuccess: result.isSuccess, statusCode: result.statusCode, data: result.data };
        },
        startDirectMessage: async personAliasGuids => {
            const result = await invokeBlockAction<DoorResult>("StartDirectMessage", { personAliasGuids });
            if (result.isSuccess && result.data) {
                return result.data;
            }

            // Rock did not answer with a door result at all, so there is no sentence of its
            // own; the draft stays, and the conversation's one error voice says what failed.
            return {
                code: undecidedCode(result),
                channelGuid: null,
                isPending: false,
                message: result.errorMessage ?? null,
                personAliasGuid: null
            };
        },
        joinChannel: channelId => membershipDoor("JoinChannel", { channelGuid: channelId }),
        leaveChannel: channelId => membershipDoor("LeaveChannel", { channelGuid: channelId }),
        renameConversation: (channelId, name) => membershipDoor("RenameConversation", { channelGuid: channelId, name }),
        getMemberRights: async channelId => {
            const result = await invokeBlockAction<ChatMemberRightsBag>("GetMemberRights", { channelGuid: channelId });
            // Without Rock's answer nothing is offered; the doors still decide every change.
            const rights = result.isSuccess ? result.data : null;
            return {
                canManageMembers: rights?.canManageMembers === true,
                canRename: rights?.canRename === true,
                lastLeaderPersonAliasGuid: rights?.lastLeaderPersonAliasGuid ?? null
            };
        },
        getProfileDetails: async personAliasGuid => {
            const result = await invokeBlockAction<ChatProfileDetailsBag>("GetProfileDetails", { personAliasGuid });
            // Without Rock's answer the card shows only what chat holds.
            return result.isSuccess && result.data ? result.data : null;
        },
        addMembers: (channelId, personAliasGuids) => membershipDoor("AddMembers", { channelGuid: channelId, personAliasGuids }),
        removeMember: (channelId, personAliasGuid, replacementPersonAliasGuid) => membershipDoor("RemoveMember", { channelGuid: channelId, personAliasGuid, replacementPersonAliasGuid }),
        savePersonSetting: async (setting, value) => {
            const result = await invokeBlockAction<ChatPersonSettingResultBag>("SavePersonSetting", { setting, value });
            if (result.isSuccess && result.data) {
                return { code: result.data.code ?? "door.unavailable", isPending: result.data.isPending, message: result.data.message ?? null };
            }

            // Rock answered without the door's result, or not at all, which decided nothing; the switch goes back.
            return { code: undecidedCode(result), isPending: false, message: result.errorMessage ?? null };
        },
        createPlatformClient: (url, key, accessToken, realtime) => createClient(url, key, { accessToken, realtime }) as unknown as PlatformClientLike,
        probeWorker: probeHeartbeatWorker,
        fetch: (url, init) => window.fetch(url, init),
        storage: safeLocalStorage(),
        signInMark: browserSignInMark(options.isSignInPersisted),
        pageTargets: { document, window },
        // Web Locks only on a secure site; BroadcastChannel wherever the browser has it
        locks: typeof navigator !== "undefined" && navigator.locks ? navigator.locks : undefined,
        channel: typeof BroadcastChannel === "function" ? name => new BroadcastChannel(name) : undefined,
        push: browserPush(),
        // Safari before 14.1 names it webkitAudioContext; a browser with neither plays no chime.
        createAudio: () => {
            const audioContext = window.AudioContext ?? (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
            return audioContext ? new audioContext() : null;
        },
        mark: name => {
            try {
                performance.mark(name);
            }
            catch {
                // Intentionally ignored: timing marks are for measurement only.
            }
        }
    });
}

/** The browser's local storage, or null where the browser blocks it. */
function safeLocalStorage(): Storage | null {
    try {
        return window.localStorage;
    }
    catch {
        return null;
    }
}
