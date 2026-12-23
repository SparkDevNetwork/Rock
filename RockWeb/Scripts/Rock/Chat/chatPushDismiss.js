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
// A redirect cannot run script. The first Rock page that actually renders with the
// sign-out marker clears the alerts of the person who left and ends this browser's
// push address, so nothing sent to them from now on can reach the next person here,
// even when Rock could not reach the platform to say that they signed out. Chat does
// the same before it asks for an address of its own, so a marker still here means that
// nobody has one since; both take their turn at the address under one name.
(async function () {
    "use strict";

    var scope = "/Scripts/Rock/Chat/";
    var isMarked = function () {
        return /(?:^|;\s*)rock_chat_dismiss=1(?:;|$)/.test(document.cookie);
    };

    // Without a turn, since a sign-out during the wait leaves a marker whose address nobody looked up.
    if (!isMarked()) {
        return;
    }

    try {
        var found = navigator.serviceWorker && await navigator.serviceWorker.getRegistration(scope);
        var finish = async function () {
            if (!isMarked()) {
                return;
            }

            // getRegistration can fall back to a site-wide worker when chat is absent.
            if (found && found.scope === location.origin + scope) {
                if (found.active && new URL(found.active.scriptURL).pathname === scope + "chatPushWorker.js") {
                    found.active.postMessage({ type: "chat.push.dismiss" });
                }

                var address = await found.pushManager.getSubscription();
                if (address) {
                    await address.unsubscribe();
                }
            }

            // The desktop app's page registers under this instead of an address.
            localStorage.removeItem("rock-chat:desktop-device");

            // Last, so a page closed or refused halfway leaves the work to the next one.
            document.cookie = "rock_chat_dismiss=; Max-Age=0; Path=/; SameSite=Lax";
        };
        await (navigator.locks ? navigator.locks.request("rock-chat:push", finish) : finish());
    }
    catch {
        // Storage or workers can be blocked. Sign-out is already complete.
    }
}());
