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
// What a person's own AI did and prepared, in chat's words, from the platform's facts.
import { AiActivity, AiMessage } from "../../../../src/Communication/Chat/ChatShell/aiCalls.partial";
import { activityLine, activityTitle, agoWords, appLine, audienceWords } from "../../../../src/Communication/Chat/ChatShell/aiWords.partial";

const now = new Date(2026, 11, 21, 14, 20);
const before = (minutes: number): Date => new Date(now.getTime() - minutes * 60_000);

test("how long ago reads as a person says it", () => {
    expect([0, 1, 2, 61, 125].map(minutes => agoWords(before(minutes), now))).toEqual(["just now", "1 minute ago", "2 minutes ago", "1 hour ago", "2 hours ago"]);
    expect(agoWords(new Date(2026, 11, 20, 23, 0), now)).toBe("yesterday");
    expect(agoWords(new Date(2026, 11, 3, 9, 0), now)).toMatch(/^on .*3/);
});

test("who can read it is said from the facts, never guessed", () => {
    const to = (audience: AiMessage["audience"], firstName: string | null = "Anna"): string => audienceWords({ conversationName: "Anna Kim", audience } as AiMessage, firstName);
    expect(to({ kind: "public" })).toBe("Anyone in your organization can read it.");
    expect(to({ kind: "members", count: 2 })).toBe("2 members can read it.");
    expect(to({ kind: "members", count: 1 })).toBe("1 member can read it.");
    expect(to({ kind: "members", count: null })).toBe("The members of this channel can read it.");
    expect(to({ kind: "person" })).toBe("Only Anna will see it.");
    expect(to({ kind: "person" }, null)).toBe("Only Anna Kim will see it.");
});

test("an app says when it was allowed and last used", () => {
    const app = { id: "1", name: "Claude Code", allowedAt: before(4).toISOString(), lastUsedAt: before(4).toISOString() };
    expect(appLine(app, now).replace(/\s/g, " ")).toBe("Allowed today at 2:16 PM. Last used 4 minutes ago");
    expect(appLine({ ...app, lastUsedAt: null }, now)).toMatch(/Not used yet$/);
});

test("a row says what was done and what came of it", () => {
    const row = (over: Partial<AiActivity>): string[] => {
        const one: AiActivity = { id: "1", at: now.toISOString(), kind: "read_messages", outcome: "completed", appName: "Claude Code", conversationName: "Staff", messageCount: null, ...over };
        return [activityTitle(one), activityLine(one)];
    };
    expect(row({ messageCount: 14 })).toEqual(["Read Staff", "Claude Code. 14 messages read"]);
    expect(row({ messageCount: 1 })).toEqual(["Read Staff", "Claude Code. 1 message read"]);
    expect(row({ conversationName: null, messageCount: 42 })).toEqual(["Read messages", "Claude Code. 42 messages read, from one or more conversations"]);
    expect(row({ outcome: "refused", messageCount: 0 })).toEqual(["Read Staff", "Claude Code. Not allowed"]);
    expect(row({ kind: "searched_messages", messageCount: 3 })).toEqual(["Searched Staff", "Claude Code. 3 messages read"]);
    expect(row({ kind: "searched_messages", conversationName: null, messageCount: 104 })).toEqual(["Searched messages", "Claude Code. 104 messages read, from one or more conversations"]);
    expect(row({ kind: "searched_messages", conversationName: null, messageCount: 0 })[1]).toBe("Claude Code. 0 messages read");
    expect(row({ kind: "searched_conversations", conversationName: null, messageCount: 16 })).toEqual(["Searched conversations", "Claude Code. 16 messages read, from one or more conversations"]);
    expect(row({ kind: "searched_conversations", conversationName: null, messageCount: 0 })[1]).toBe("Claude Code");
    expect(row({ kind: "listed_unread", conversationName: null, messageCount: 30 })[1]).toBe("Claude Code. 30 messages read, from one or more conversations");
    expect(row({ kind: "listed_unread", appName: "Rock Chat Assistant" })).toEqual(["Listed your unread conversations", "Rock Chat Assistant"]);
    expect(row({ kind: "prepared_message", outcome: "sent" })).toEqual(["Prepared a message to Staff", "Claude Code. You sent it"]);
    expect(row({ kind: "prepared_message", outcome: "expired" })[1]).toBe("Claude Code. Not sent in time");
});
