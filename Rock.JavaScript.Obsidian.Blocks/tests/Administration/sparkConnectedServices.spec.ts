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
// What the chat card shows for each state of chat, read out of the bag alone. The card itself, and
// what its buttons do, is in chatCard.spec.ts.
import { ChatCardBilling, ChatCardState, credentialUnreadableSentence, toChatCardState } from "../../src/Administration/SparkConnectedServices/chatViewModel.partial";

const billing: ChatCardBilling = { isReachable: true, isCardOnFile: true, isCardExpired: false };

function enabledBag(): Record<string, unknown> {
    return {
        state: "On",
        canManage: true,
        chatUrl: "https://rock.example.com/chat"
    };
}

describe("spark connected services chat card", () => {
    it("offers to set chat up for an organization that has not", () => {
        const state = toChatCardState({ state: "NotSetUp", canManage: true }, billing);

        expect(state.badges).toEqual([]);
        expect(state.action).toBe("setUp");
        expect(state.isDetailShown).toBe(false);
    });

    it("offers nothing where the block says nothing of who may set chat up", () => {
        expect(toChatCardState(null, billing).action).toBeNull();
    });

    it.each(["Opening", "On", "Closing", "Off", "Ended", "Paused", "Unreadable"])("never offers a second setup once chat is %s", chat => {
        // Setting up twice would mint a second key and orphan the first, and
        // nothing here can rotate one, so there is no second press to make.
        expect(toChatCardState({ ...enabledBag(), state: chat }, billing).action).not.toBe("setUp");
    });

    it("shows what an organization that has chat got, and offers no action", () => {
        const state = toChatCardState(enabledBag(), billing);

        expect(state.badges.map(badge => badge.text)).toEqual(["Enabled"]);
        expect(state.action).toBeNull();
        expect(state.isDetailShown).toBe(true);
    });

    it("says the credentials cannot be read, and still offers no action, when the block says so", () => {
        const state = toChatCardState({ ...enabledBag(), state: "Unreadable" }, billing);

        expect(state.action).toBeNull();
        expect(state.isTurnOffShown).toBe(false);
        expect(state.warning).toBe(credentialUnreadableSentence);
        expect(state.warning).toContain("Spark");
    });

    it("says nothing about credentials in every other state", () => {
        const states: ChatCardState[] = ["NotSetUp", "Opening", "On", "Closing", "Off", "Ended", "Paused"]
            .map(chat => toChatCardState({ ...enabledBag(), state: chat }, billing));

        expect([toChatCardState(null, billing), ...states].map(state => state.warning)).not.toContain(credentialUnreadableSentence);
    });

    it("carries nothing the card was not meant to render", () => {
        const hostile: Record<string, unknown> = { ...enabledBag(), privateKey: "secret-part" };

        const state = toChatCardState(hostile, billing);

        expect(JSON.stringify(state)).not.toContain("secret-part");
    });
});
