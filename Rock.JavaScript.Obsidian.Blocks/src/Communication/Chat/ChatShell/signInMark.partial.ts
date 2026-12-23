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
// Who Rock says is signed in to this browser, and the device's storage kept for them. Apart from
// the shell the browser builds (browserShell), since the Chat Bots page keeps words on the device
// with no shell behind it, and would load all of chat to ask.

/** Rock writes the owner and lifetime at sign-in and removes them at sign-out. */
export const signInMarkCookieName = "rock_chat_signed_in";

/** Read Rock's mark again on each use. A cached page may belong to an earlier login. */
export function browserSignInMark(): { owner: string, kept: boolean } | null {
    const prefix = `${signInMarkCookieName}=`;
    const value = document.cookie.split("; ").find(part => part.startsWith(prefix))?.slice(prefix.length);
    const match = value?.match(/^([a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12})\.(kept|session)$/);
    return match ? { owner: match[1], kept: match[2] === "kept" } : null;
}

/** The browser's local storage, or null where the browser blocks it. */
export function safeLocalStorage(): Storage | null {
    try {
        return window.localStorage;
    }
    catch {
        return null;
    }
}
