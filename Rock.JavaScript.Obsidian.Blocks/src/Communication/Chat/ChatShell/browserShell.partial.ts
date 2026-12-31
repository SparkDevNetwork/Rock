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
import { browserSignInMark, safeLocalStorage } from "./signInMark.partial";

/** What the block hands in once, for every shell it builds. */
export type BrowserShellOptions = {
    /** The channel a link to the page names, if any. */
    linkedChannelId: string | null;

    /** When the person last did something here, for a page that loaded itself again; the load itself where none is given. */
    lastInputAt?: number;

    areSharedChannelsFilteredByCampus: boolean;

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

/** The push worker's own folder as its scope, so it never takes the site root from a worker a church's theme registers there. */
const pushWorkerScope = "/Scripts/Rock/Chat/";

/** Where the desktop app's page keeps the installation it registers. */
export const desktopDeviceKey = "rock-chat:desktop-device";

/** The browser's one turn at its push address, which every tab and chatPushDismiss.js take by this name. */
export const pushTurnName = "rock-chat:push";

/** Rock's sign-out leaves this until a page has ended the push address of the person who left. */
export const signOutMarkerPair = "rock_chat_dismiss=1";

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

    /** The last turn taken in this page, for a browser without Web Locks. */
    let lastTurn: Promise<unknown> = Promise.resolve();

    /**
     * Runs work alone at the browser's push address, in every tab. A browser without Web Locks takes
     * turns within the page only: two tabs at the same instant can then cost the later one its
     * notifications until it loads again, and never send it somebody else's.
     */
    const inTurn = (work: () => Promise<void>): Promise<unknown> => navigator.locks
        ? navigator.locks.request(pushTurnName, work)
        : lastTurn = lastTurn.catch(() => undefined).then(work);

    /** This browser's web push, or undefined where it has none. */
    function browserPush(personAliasGuid: string): ShellOptions["push"] {
        const desktop = window.rockChatDesktop;
        if (!desktop && (!("Notification" in window) || !("serviceWorker" in navigator) || !("PushManager" in window))) {
            return undefined;
        }

        return {
            // a sign-in that ends with the browser session never registers, since closing the
            // browser is no sign-out Rock sees
            isSignInKept: () => {
                const mark = browserSignInMark();
                return mark?.kept === true && mark.owner === personAliasGuid;
            },
            isAnotherSignedIn: () => (browserSignInMark()?.owner ?? personAliasGuid) !== personAliasGuid,
            desktopDevice: desktop ? async () => {
                const token = localStorage.getItem(desktopDeviceKey) ?? crypto.randomUUID();
                localStorage.setItem(desktopDeviceKey, token);
                const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(token));
                const id = Array.from(new Uint8Array(digest), byte => byte.toString(16).padStart(2, "0")).join("");
                return { token, id };
            } : undefined,
            pagePath: window.location.pathname,
            permission: () => Notification.permission,
            requestPermission: () => Notification.requestPermission(),
            registerWorker: pagePath => navigator.serviceWorker.register(
                `${pushWorkerScope}chatPushWorker.js?page=${encodeURIComponent(pagePath)}`,
                { scope: pushWorkerScope }),
            getToken: async (web, vapidKey, registration) => {
                const firebase = await import("@Obsidian/Libs/firebase");
                return firebase.getToken(firebase.getMessaging(firebaseApp(firebase, web)), {
                    vapidKey,
                    serviceWorkerRegistration: registration as ServiceWorkerRegistration
                });
            },
            endAddress: async isDue => {
                // Found before the turn, so a slow browser holds up no other tab. A failure counts
                // only where there is something to end.
                const finding = desktop ? Promise.resolve(null) : navigator.serviceWorker.getRegistration(pushWorkerScope);
                await finding.catch(() => null);
                await inTurn(async () => {
                    const isSignOutLeft = document.cookie.split("; ").includes(signOutMarkerPair);
                    if (!isDue() && !isSignOutLeft) {
                        return;
                    }

                    // The browser answers a site-wide worker where chat has none, whose address is not chat's to end.
                    const found = await finding;
                    if (found?.scope === window.location.origin + pushWorkerScope) {
                        await (await found.pushManager.getSubscription())?.unsubscribe();
                        if (isSignOutLeft) {
                            found.active?.postMessage({ type: "chat.push.dismiss" });
                        }
                    }
                    localStorage.removeItem(desktopDeviceKey);
                    if (isSignOutLeft) {
                        document.cookie = `${signOutMarkerPair}; path=/; max-age=0; SameSite=Lax`;
                    }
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

    // Capture the person with the shell, even for a join requested later by a waiting send.
    function asCaller(session: ShellOptions["session"], args: Record<string, unknown> = {}): Record<string, unknown> {
        return { ...args, callerPersonAliasGuid: session.personAliasGuid };
    }

    return session => createChatShell({
        session,
        linkedChannelId: options.linkedChannelId,
        lastInputAt: options.lastInputAt,
        notify: options.notify,
        announce: options.announce,
        mentionViews: options.mentionViews,
        areSharedChannelsFilteredByCampus: options.areSharedChannelsFilteredByCampus,
        mintChurchToken: async () => {
            const result = await invokeBlockAction<ChatChurchTokenBag>("MintChurchToken", asCaller(session));
            return { isSuccess: result.isSuccess, statusCode: result.statusCode, data: result.data };
        },
        startDirectMessage: async personAliasGuids => {
            const result = await invokeBlockAction<DoorResult>("StartDirectMessage", asCaller(session, { personAliasGuids }));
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
        joinChannel: channelId => membershipDoor("JoinChannel", asCaller(session, { channelGuid: channelId })),
        leaveChannel: channelId => membershipDoor("LeaveChannel", asCaller(session, { channelGuid: channelId })),
        renameConversation: (channelId, name) => membershipDoor("RenameConversation", asCaller(session, { channelGuid: channelId, name })),
        getMemberRights: async channelId => {
            const result = await invokeBlockAction<ChatMemberRightsBag>("GetMemberRights", asCaller(session, { channelGuid: channelId }));
            // Without Rock's answer nothing is offered; the doors still decide every change.
            const rights = result.isSuccess ? result.data : null;
            return {
                canManageMembers: rights?.canManageMembers === true,
                canRename: rights?.canRename === true,
                lastLeaderPersonAliasGuid: rights?.lastLeaderPersonAliasGuid ?? null
            };
        },
        getProfileDetails: async personAliasGuid => {
            const result = await invokeBlockAction<ChatProfileDetailsBag>("GetProfileDetails", asCaller(session, { personAliasGuid }));
            // Without Rock's answer the card shows only what chat holds.
            return result.isSuccess && result.data ? result.data : null;
        },
        addMembers: (channelId, personAliasGuids) => membershipDoor("AddMembers", asCaller(session, { channelGuid: channelId, personAliasGuids })),
        removeMember: (channelId, personAliasGuid, replacementPersonAliasGuid) => membershipDoor("RemoveMember", asCaller(session, { channelGuid: channelId, personAliasGuid, replacementPersonAliasGuid })),
        savePersonSetting: async (setting, value) => {
            // Rock writes to whoever is signed in now, which another window may have changed, so the
            // change names the person this window shows and Rock refuses it for anyone else.
            const result = await invokeBlockAction<ChatPersonSettingResultBag>("SavePersonSetting", { setting, value, personAliasGuid: session.personAliasGuid });
            if (result.isSuccess && result.data) {
                return { code: result.data.code ?? "door.unavailable", isPending: result.data.isPending, message: result.data.message ?? null };
            }

            // Rock answered without the door's result, or not at all, which decided nothing; the switch goes back.
            return { code: undecidedCode(result), isPending: false, message: result.errorMessage ?? null };
        },
        ensurePerson: async () => {
            const result = await invokeBlockAction<boolean>("EnsurePerson", asCaller(session));
            // A page in the answer's place, as a proxy's or a sign-in's, comes back as a success too.
            return result.isSuccess && result.data === true;
        },
        endDesktopSignIns: async () => {
            const result = await invokeBlockAction<boolean>("EndMyDesktopSignIns", asCaller(session));
            // A page in the answer's place, as a proxy's or a sign-in's, comes back as a success too.
            return { code: result.isSuccess && result.data === true ? "ok" : undecidedCode(result) };
        },
        createPlatformClient: (url, key, accessToken, realtime) => createClient(url, key, { accessToken, realtime }) as unknown as PlatformClientLike,
        probeWorker: probeHeartbeatWorker,
        fetch: (url, init) => window.fetch(url, init),
        storage: safeLocalStorage(),
        signInMark: browserSignInMark,
        pageTargets: { document, window },
        // Web Locks only on a secure site; BroadcastChannel wherever the browser has it
        locks: typeof navigator !== "undefined" && navigator.locks ? navigator.locks : undefined,
        channel: typeof BroadcastChannel === "function" ? name => new BroadcastChannel(name) : undefined,
        push: browserPush(session.personAliasGuid?.toLowerCase() ?? ""),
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
