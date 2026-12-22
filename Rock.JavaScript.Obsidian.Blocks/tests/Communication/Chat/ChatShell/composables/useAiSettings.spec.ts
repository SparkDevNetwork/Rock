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
// What the person allows their own AI: read when Settings asks, saved at once, put back when refused.
import { flushPromises } from "@vue/test-utils";
import { AiActivity, AiAnswer, AiCalls, AiSettings } from "../../../../../src/Communication/Chat/ChatShell/aiCalls.partial";
import { AiSettingsHolder, createAiSettings } from "../../../../../src/Communication/Chat/ChatShell/composables/useAiSettings.partial";

const app = { id: "app-1", name: "Claude Code", allowedAt: null, lastUsedAt: null };
const settings = (over: Partial<AiSettings> = {}): AiSettings => ({ isOn: true, isPrivateAllowed: false, apps: [app], activityCount: 4, ...over });
const row = (id: string): AiActivity => ({ id, at: "2026-12-21T20:00:00Z", kind: "listed_unread", outcome: "completed", appName: "Claude Code", conversationName: null, messageCount: null });
const refused = { ok: false, error: { code: "rpc.read_only", severity: "failed" } } as const;

function build(over: Partial<AiCalls> = {}): { holder: AiSettingsHolder, switched: boolean[] } {
    const switched: boolean[] = [];
    const calls = {
        settings: async () => ({ ok: true, data: settings() }),
        save: async (key: string, value: boolean) => ({ ok: true, data: settings({ [key]: value, activityCount: null }) }),
        disconnect: async () => ({ ok: true, data: settings({ apps: [], activityCount: null }) }),
        activity: async () => ({ ok: true, data: { rows: [], hasMore: false } }),
        ...over
    } as AiCalls;
    return { holder: createAiSettings({ calls, switched: isOn => switched.push(isOn), announce: () => undefined }), switched };
}

test("a switch shows at once and tells the prepared message once it is saved", async () => {
    let land!: (answer: AiAnswer<AiSettings>) => void;
    const { holder, switched } = build({ save: () => new Promise(resolve => land = resolve) });
    await holder.load();
    const saving = holder.save("isOn", false);
    expect(holder.state.settings?.isOn).toBe(false);
    expect(switched).toEqual([]);
    land({ ok: true, data: settings({ isOn: false }) });
    await saving;
    expect(switched).toEqual([false]);
});

test("a refused switch goes back and says why", async () => {
    const { holder, switched } = build({ save: async () => refused });
    await holder.load();
    await holder.save("isPrivateAllowed", true);
    expect(holder.state.settings?.isPrivateAllowed).toBe(false);
    expect(holder.state.notes.isPrivateAllowed?.kind).toBe("error");
    expect(switched).toEqual([]);
});

test("an app disconnected goes, and today's count stays", async () => {
    const { holder } = build();
    await holder.load();
    await holder.disconnect(app);
    expect(holder.state.settings?.apps).toEqual([]);
    expect(holder.state.settings?.activityCount).toBe(4);
});

test("an app that could not be disconnected stays and says so", async () => {
    const { holder } = build({ disconnect: async () => refused });
    await holder.load();
    await holder.disconnect(app);
    expect(holder.state.settings?.apps).toHaveLength(1);
    expect(holder.state.appNotes[app.id]?.kind).toBe("error");
    expect(holder.state.leaving[app.id]).toBeUndefined();
});

test("a failed read is told, and another try reads it", async () => {
    let isUp = false;
    const { holder } = build({ settings: async () => isUp ? { ok: true, data: settings() } : refused });
    await holder.load();
    expect(holder.state.error?.code).toBe("rpc.read_only");
    isUp = true;
    await holder.load();
    expect(holder.state.error).toBeNull();
    expect(holder.state.settings?.isOn).toBe(true);
});

test("what the connection kept from being read is read again when chat is back, and nothing else is", async () => {
    const offline = { ok: false, error: { code: "rpc.transport", severity: "degraded" } } as const;
    const asked: string[] = [];
    let isUp = false;
    const { holder } = build({
        settings: async () => (asked.push("settings"), isUp ? { ok: true, data: settings() } : offline) as AiAnswer<AiSettings>,
        activity: async before => (asked.push(`activity ${before?.id ?? "newest"}`), isUp ? { ok: true, data: { rows: [row("1")], hasMore: true } } : offline) as never
    });
    await holder.load();
    await holder.loadActivity();
    isUp = true;
    holder.resync();
    await flushPromises();
    expect(holder.state.settings?.isOn).toBe(true);
    expect(holder.state.activity).toHaveLength(1);

    // a further page that failed goes on from the last row
    isUp = false;
    await holder.moreActivity();
    isUp = true;
    asked.length = 0;
    holder.resync();
    holder.resync();
    await flushPromises();
    expect(asked).toEqual(["activity 1"]);
    expect(holder.state.activity).toHaveLength(2);
});

test("activity reads on from the last row, once at a time", async () => {
    const asked: Array<string | null> = [];
    const { holder } = build({
        activity: async before => {
            asked.push(before?.id ?? null);
            return { ok: true, data: { rows: [row(before ? "2" : "1")], hasMore: !before } };
        }
    });
    await holder.loadActivity();
    void holder.moreActivity();
    void holder.moreActivity();
    await flushPromises();
    await holder.moreActivity();
    expect(asked).toEqual([null, "1"]);
    expect(holder.state.activity?.map(one => one.id)).toEqual(["1", "2"]);
});
