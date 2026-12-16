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
// A redirect cannot run script. Only the first Rock page that actually renders
// with the sign-out marker should ask the chat worker to clear its alerts.
(async function () {
    "use strict";

    try {
        if (!/(?:^|;\s*)rock_chat_dismiss=1(?:;|$)/.test(document.cookie)) {
            return;
        }

        document.cookie = "rock_chat_dismiss=; Max-Age=0; Path=/; SameSite=Lax";

        if (!navigator.serviceWorker) {
            return;
        }

        // getRegistration can fall back to a site-wide worker when chat is absent.
        var scope = "/Scripts/Rock/Chat/";
        var registration = await navigator.serviceWorker.getRegistration(scope);
        if (registration && registration.scope === location.origin + scope && registration.active
            && new URL(registration.active.scriptURL).pathname === scope + "chatPushWorker.js") {
            registration.active.postMessage({ type: "chat.push.dismiss" });
        }
    }
    catch {
        // Storage or workers can be blocked. Sign-out is already complete.
    }
}());
