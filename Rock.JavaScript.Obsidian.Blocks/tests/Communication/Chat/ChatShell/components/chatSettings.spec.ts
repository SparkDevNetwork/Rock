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
// Chat settings, mounted: the person's own settings dialog, opened from the sidebar's foot or their
// own profile card. A grouped list: who they are and where their name and photo come from, then
// Privacy's two switches, then Notifications' browser row in each of push's states and the
// reaction switch, each row a short label with at most a short line under it. Each switch is told
// to the block at once, which saves it; a save that lands shows nothing more, and a refused one
// shows the server's sentence and Try again under its switch.
/* eslint-disable @typescript-eslint/naming-convention */
import { mount, VueWrapper } from "@vue/test-utils";
import { defineComponent, nextTick } from "vue";
import ChatSettings from "../../../../../src/Communication/Chat/ChatShell/components/chatSettings.partial.obs";
import { Politeness, useAnnouncer } from "../../../../../src/Communication/Chat/ChatShell/ui/announcer.partial";
import Button from "../../../../../src/Communication/Chat/ChatShell/ui/button.partial.obs";
import Icon from "../../../../../src/Communication/Chat/ChatShell/ui/icon.partial.obs";
import Avatar from "../../../../../src/Communication/Chat/ChatShell/ui/avatar.partial.obs";
import SettingGroup from "../../../../../src/Communication/Chat/ChatShell/ui/settingGroup.partial.obs";
import SettingRow from "../../../../../src/Communication/Chat/ChatShell/ui/settingRow.partial.obs";
import Skeleton from "../../../../../src/Communication/Chat/ChatShell/ui/skeleton.partial.obs";
import { readFileSync } from "fs";
import { join } from "path";
import { ruleOf, styleOf } from "../ui/partStyle";
import { badgesIn, createStatusStore, provideStatus, setsBothRings, shellFolder, StatusStore, viewer } from "../statusStore";
import { providedSession } from "../sessionShapes";

// #region Helpers

let wrapper: VueWrapper | null = null;

const me = { show_profile_details: true, is_open_dm_allowed: false, reaction_push: true };

/**
 * Mounts the dialog; on a phone, as the session reads its width, it rises as a sheet. The blocked
 * list's rows leave as they do in a browser, by its own transition, which the empty page follows.
 */
function mountSettings(props: Record<string, unknown> = {}, isPhone = false): VueWrapper {
    wrapper = mount(ChatSettings, {
        global: { stubs: { "transition-group": false }, ...(isPhone ? { provide: providedSession({ isPhone }) } : {}) },
        props: {
            isOpen: true,
            personName: "Jordan Lee",
            personPhotoUrl: null,
            campusName: "Downtown Campus",
            organizationName: "Cedar Hill",
            me,
            notes: {},
            push: "offered",
            // the platform's word limits, as its token exchange answers them
            limits: { highlight_words_max: 20, highlight_word_min_length: 2, highlight_word_max_length: 40 },
            // the church's missed message emails on, as the exchange answers for most churches
            isChurchEmailOn: true,
            ...props
        },
        attachTo: document.body
    });
    return wrapper;
}

function plain(text: string): string {
    return text.replace(/\s+/g, " ").trim();
}

/** What the chat's one voice last said, of a politeness, from inside the open dialog. */
function said(politeness: Politeness = "polite"): string {
    return plain(document.querySelector(`[role='dialog'] [data-testid='announcer-${politeness}']`)?.textContent ?? "");
}

/** Says a sentence through the chat's one voice, as the settings' saves do from the shell. */
function speak(text: string, politeness: Politeness = "polite"): void {
    mount(defineComponent({
        setup() {
            useAnnouncer().announce(text, politeness);
            return () => null;
        }
    })).unmount();
}

function switchOf(w: VueWrapper, key: string): ReturnType<VueWrapper["get"]> {
    return w.get(`[data-testid='switch-${key}'] [role='switch']`);
}

function hasIcon(w: VueWrapper, inside: { element: Element }, name: string): boolean {
    return w.findAllComponents(Icon).some(icon => icon.props("name") === name && inside.element.contains(icon.element));
}

async function settle(): Promise<void> {
    await nextTick();
    await nextTick();
}

/** Waits out a list row's Leave motion: Vue ends a leave a frame after its last class goes on. */
async function leaveEnds(): Promise<void> {
    for (let frame = 0; frame < 3; frame++) {
        await new Promise<void>(resolve => requestAnimationFrame(() => resolve()));
    }
    await settle();
}

// #endregion Helpers

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

describe("the dialog", () => {
    test("is a settings dialog named Chat settings, closed from its head", async () => {
        const w = mountSettings();

        const dialog = w.get("[role='dialog']");
        expect(document.getElementById(dialog.attributes("aria-labelledby") ?? "")?.textContent?.trim()).toBe("Chat settings");
        expect(dialog.classes()).toContain("is-panel");

        await w.get("[data-testid='settings-close']").trigger("click");
        expect(w.emitted("close")).toHaveLength(1);
    });

    test("puts focus on Turn on as it opens while this browser's notifications can be turned on", async () => {
        const w = mountSettings({ push: "offered" });
        await settle();

        expect(document.activeElement).toBe(w.get("[data-testid='push-row'] button").element);
    });

    test("otherwise puts focus on its Close button, whose tooltip does not show unasked", async () => {
        const w = mountSettings({ push: "on" });
        await settle();

        expect(document.activeElement).toBe(w.get("[data-testid='settings-close']").element);
        await new Promise(resolve => setTimeout(resolve, 600));
        expect(document.querySelector("[role='tooltip']")).toBeNull();
    });

    test("stands centred in the frame, as every other dialog does", () => {
        const w = mountSettings();

        expect(w.get("[data-testid='dialog-scrim']").classes()).not.toContain("is-placed-top");
    });

    test("names the person and their campus, and not where the name comes from, since nothing here can change it", () => {
        const w = mountSettings();

        expect(w.get("[data-testid='settings-name']").text()).toBe("Jordan Lee");
        expect(plain(w.get("[data-testid='settings-meta']").text())).toBe("Downtown Campus");
        expect(w.text()).not.toContain("From your Cedar Hill profile");
    });

    test("draws no line under the name for a person with no campus", () => {
        const w = mountSettings({ campusName: null });

        expect(w.find("[data-testid='settings-meta']").exists()).toBe(false);
    });

    test("keeps a helper line only where a person would otherwise be surprised, and no other", () => {
        // Blocked is the one browser state whose line is the only way out, so every kept line shows.
        const w = mountSettings({ push: "blocked" });

        // the Status group's line is her status as it stands, not help, so it is not counted
        const help = w.findAll(".chat-sg-sub").filter(line => !line.element.closest("[data-testid='status-row']")).map(line => plain(line.text()));
        expect(help).toEqual([
            "Shows your email, mobile phone and badges on your card",
            "When off, only people in a private channel with you",
            "Allow it in browser settings, then reload",
            // the email switch says what is emailed, since "away" alone does not
            "Mentions and direct messages you missed"
        ]);
        expect(w.find("[data-testid='settings-foot']").exists()).toBe(false);
    });

    test("draws every button with the shared button part, small as a row's are, and none of its own", () => {
        const pushButton = (w: VueWrapper): ReturnType<VueWrapper["getComponent"]> | undefined => w.findAllComponents(Button).find(button => !!button.element.closest("[data-testid='push-row']"));
        const offered = mountSettings({ push: "offered" });
        expect(pushButton(offered)?.props("kind")).toBe("brand");
        expect(pushButton(offered)?.props("size")).toBe("sm");
        expect(offered.find(".chat-ms-btn").exists()).toBe(false);
        offered.unmount();

        const on = mountSettings({ push: "on" });
        expect(pushButton(on)?.props("kind")).toBe("line");
        expect(pushButton(on)?.props("size")).toBe("sm");
        // every button is a part's: the button, the icon button, a switch, a whole settings row, or the segmented control's option
        expect(on.findAll("button").every(button => ["chat-btn", "chat-icon-btn", "chat-switch", "chat-sg-row", "chat-seg-opt"].some(part => button.classes(part)))).toBe(true);
    });
});

describe("Privacy", () => {
    test("is a group of the two switches under its label, each as the person's own setting stands", () => {
        const w = mountSettings();

        const group = w.get("[data-testid='settings-privacy'] [role='group']");
        expect(document.getElementById(group.attributes("aria-labelledby") ?? "")?.textContent?.trim()).toBe("Privacy");
        expect(switchOf(w, "profile_details").attributes("aria-checked")).toBe("true");
        expect(switchOf(w, "open_dm").attributes("aria-checked")).toBe("false");
        expect(plain(w.get("[data-testid='switch-profile_details']").text())).toBe("Show public profile details Shows your email, mobile phone and badges on your card");
        expect(plain(w.get("[data-testid='switch-open_dm']").text())).toBe("Anyone can message me When off, only people in a private channel with you");
        expect(hasIcon(w, w.get("[data-testid='switch-profile_details']"), "id-card")).toBe(true);
        expect(hasIcon(w, w.get("[data-testid='switch-open_dm']"), "message")).toBe(true);
    });

    test("names each switch by its label and describes it by the line under it", () => {
        const w = mountSettings();

        const openDm = switchOf(w, "open_dm");
        expect(document.getElementById(openDm.attributes("aria-labelledby") ?? "")?.textContent).toBe("Anyone can message me");
        expect(document.getElementById(openDm.attributes("aria-describedby") ?? "")?.textContent?.trim()).toBe("When off, only people in a private channel with you");
        const details = switchOf(w, "profile_details");
        expect(document.getElementById(details.attributes("aria-labelledby") ?? "")?.textContent).toBe("Show public profile details");
        expect(document.getElementById(details.attributes("aria-describedby") ?? "")?.textContent?.trim()).toBe("Shows your email, mobile phone and badges on your card");
    });

    test("a press on a row's words toggles its switch, as a label does", async () => {
        const w = mountSettings();
        // after the dialog has put focus where it opens
        await settle();

        await w.get("[data-testid='switch-open_dm'] .chat-sg-txt").trigger("click");

        expect(w.emitted("toggle")).toEqual([["open_dm", true]]);
        expect(document.activeElement).toBe(switchOf(w, "open_dm").element);
    });

    test("tells the block the setting and its new value", async () => {
        const w = mountSettings();

        await switchOf(w, "profile_details").trigger("click");
        await switchOf(w, "open_dm").trigger("click");

        expect(w.emitted("toggle")).toEqual([["profile_details", false], ["open_dm", true]]);
    });

    test("a refused save's note carries the server's sentence and Try again, which asks again and gives focus back to its switch", async () => {
        const retry = jest.fn();
        const w = mountSettings({ notes: { open_dm: { kind: "error", text: "Chat is not available to you right now.", retry } } });

        const refused = w.get("[data-testid='switch-open_dm'] [data-testid='switch-note']");
        expect(refused.attributes("data-kind")).toBe("error");
        expect(plain(refused.text())).toBe("Chat is not available to you right now. Try again");
        expect(hasIcon(w, refused, "alert")).toBe(true);
        // The switch is described by its note, so a screen reader hears why with the switch.
        expect(document.getElementById(switchOf(w, "open_dm").attributes("aria-describedby")?.split(" ").pop() ?? "")?.textContent).toContain("Chat is not available to you right now.");

        // after the dialog has put focus where it opens
        await settle();
        await refused.get("[data-testid='note-retry']").trigger("click");

        expect(retry).toHaveBeenCalledTimes(1);
        // Try again is not a press on the row, which would toggle the switch too.
        expect(w.emitted("toggle")).toBeUndefined();
        expect(document.activeElement).toBe(switchOf(w, "open_dm").element);
    });
});

// A save that lands shows nothing: the switch already shows it. Nothing in the head, nothing under
// the switch, and the switch never dims while its save is out.
describe("a save that lands", () => {
    test("shows no word in the head and no busy switch", () => {
        const w = mountSettings();

        expect(w.find("[data-testid='settings-save']").exists()).toBe(false);
        expect(w.text()).not.toMatch(/Saving|Saved/);
        expect(w.findAll("[role='switch'][aria-busy]")).toHaveLength(0);
        expect(w.findAll("[data-testid='switch-note']")).toHaveLength(0);
    });
});

describe("what is said aloud", () => {
    // The settings' news is the shell's to say; the dialog draws no live region of its own and is
    // where the chat's one voice speaks from while it is open.
    test("reads the settings' news said while it is open politely, and a failed save assertively, from inside it", async () => {
        const w = mountSettings();
        await settle();
        expect(w.findAll("[aria-live]:not([data-testid^='announcer-'])")).toHaveLength(0);

        speak("Starred");
        expect(said()).toBe("Starred");
        expect(said("assertive")).toBe("");

        speak("Not saved. Chat is read only tonight.", "assertive");
        expect(said("assertive")).toBe("Not saved. Chat is read only tonight.");
        expect(said()).not.toBe("Not saved. Chat is read only tonight.");
    });
});

describe("this browser's notifications", () => {
    // The state in words beside its dot, and a line under the label only where there is something to do.
    const rows: Array<[string, string | null, string | null, string | null]> = [
        ["offered", "Off", null, "Turn on"],
        ["asking", null, "Choose Allow in your browser", "Turn on"],
        // from the click until the register settles, with the browser's box closed or never shown
        ["turning_on", null, null, "Turn on"],
        ["on", "On", null, "Turn off"],
        ["blocked", "Blocked", "Allow it in browser settings, then reload", null],
        // A sign-in that ends with the browser session gets none, and nothing to click: a phone-number
        // sign-in has no Keep me logged in box to point at.
        ["not_kept", "Off", "Your sign-in here ends when the browser closes", null],
        // the reason it is not set up is nothing a person can act on
        ["unavailable", "Not available", null, null]
    ];

    test.each(rows)("in its %s state says so and offers what it can", (state, status, description, action) => {
        const w = mountSettings({ push: state });

        const row = w.get("[data-testid='push-row']");
        expect(row.attributes("data-state")).toBe(state);
        expect(row.get("b").text()).toBe("This browser");
        expect(hasIcon(w, row, "monitor")).toBe(true);
        const statusElement = row.find("[data-testid='push-status']");
        expect(statusElement.exists() ? statusElement.text() : null).toBe(status);
        const desc = row.find(".chat-sg-sub");
        expect(desc.exists() ? desc.text() : null).toBe(description);
        const button = row.find("button");
        expect(button.exists() ? plain(button.text()) : null).toBe(action);
    });

    test("names the browser's Turn on and Turn off for this browser, for a screen reader", () => {
        const offered = mountSettings({ push: "offered" });
        expect(offered.get("[data-testid='push-row'] button").attributes("aria-label")).toBe("Turn on notifications for this browser");
        offered.unmount();

        const on = mountSettings({ push: "on" });
        expect(on.get("[data-testid='push-row'] button").attributes("aria-label")).toBe("Turn off notifications for this browser");
    });

    test("is in the Notifications group with the reaction switch", () => {
        const w = mountSettings();

        const group = w.get("[data-testid='settings-notifications'] [role='group']");
        expect(document.getElementById(group.attributes("aria-labelledby") ?? "")?.textContent?.trim()).toBe("Notifications");
        expect(group.find("[data-testid='push-row']").exists()).toBe(true);
        expect(group.find("[data-testid='switch-reaction_push']").exists()).toBe(true);
    });

    test("Turn on asks the block, and is held while the browser is asking", async () => {
        const w = mountSettings({ push: "offered" });

        await w.get("[data-testid='push-row'] button").trigger("click");
        expect(w.emitted("pushOn")).toHaveLength(1);

        // Held as the button part holds a busy press: it keeps its focus, says it is busy, and passes no click on.
        await w.setProps({ push: "asking" });
        expect(w.get("[data-testid='push-row'] button").attributes("aria-busy")).toBe("true");
        expect(w.find("[data-testid='push-row'] .chat-spinner").exists()).toBe(true);
        await w.get("[data-testid='push-row'] button").trigger("click");
        expect(w.emitted("pushOn")).toHaveLength(1);

        // and held, with its spinner, until the register settles, whether or not the browser asked
        await w.setProps({ push: "turning_on" });
        expect(w.get("[data-testid='push-row'] button").attributes("aria-busy")).toBe("true");
        expect(w.find("[data-testid='push-row'] .chat-spinner").exists()).toBe(true);
        await w.get("[data-testid='push-row'] button").trigger("click");
        expect(w.emitted("pushOn")).toHaveLength(1);
    });

    test("Turn off asks the block", async () => {
        const w = mountSettings({ push: "on" });

        await w.get("[data-testid='push-row'] button").trigger("click");

        expect(w.emitted("pushOff")).toHaveLength(1);
    });

    test("the reaction switch is its title alone, with this browser off or on, since a line beside Off read as a contradiction", async () => {
        const w = mountSettings({ push: "offered" });

        expect(switchOf(w, "reaction_push").attributes("aria-checked")).toBe("true");
        expect(plain(w.get("[data-testid='switch-reaction_push']").text())).toBe("Reactions to my messages");
        expect(hasIcon(w, w.get("[data-testid='switch-reaction_push']"), "smile")).toBe(true);

        await w.setProps({ push: "on" });
        expect(plain(w.get("[data-testid='switch-reaction_push']").text())).toBe("Reactions to my messages");

        await switchOf(w, "reaction_push").trigger("click");
        expect(w.emitted("toggle")).toEqual([["reaction_push", false]]);
    });

    test("says nothing of where each conversation's own setting lives, which is not here", () => {
        const w = mountSettings();

        expect(w.text()).not.toContain("Each conversation sets its own");
    });
});

describe("Blocked people", () => {
    const sam = { person_alias_guid: "a0000005-0000-4000-8000-000000000000", nick_name: "Sam", last_name: "Ortiz", avatar_url: null };
    const gone = { person_alias_guid: "a0000006-0000-4000-8000-000000000000", nick_name: null, last_name: null, avatar_url: null };
    const ben = { person_alias_guid: "a0000008-0000-4000-8000-000000000000", nick_name: "Ben", last_name: "Okafor", avatar_url: null };
    const list = (extra: Record<string, unknown> = {}): Record<string, unknown> => ({ people: [sam, gone], listState: "loaded", busy: {}, notes: {}, ...extra });

    /** The Privacy row that turns the dialog into the page. */
    function privacyRow(w: VueWrapper): ReturnType<VueWrapper["get"]> {
        return w.get("[data-testid='settings-privacy'] [data-testid='blocked-people']");
    }

    /** Turns the dialog to the Blocked people page, from its Privacy row, focused first as a keyboard would be. */
    async function openPage(w: VueWrapper): Promise<void> {
        await settle();
        (privacyRow(w).element as HTMLElement).focus();
        await privacyRow(w).trigger("click");
        await settle();
    }

    /** Presses a row's Unblock, which asks in the row, then the row's own Unblock, which is the yes. */
    async function unblockRow(w: VueWrapper, index: number): Promise<void> {
        const button = w.findAll<HTMLButtonElement>("[data-testid='blocked-unblock']")[index];
        button.element.focus();
        await button.trigger("click");
        await settle();
        const yes = w.get<HTMLButtonElement>("[data-testid='blocked-ask-yes']");
        yes.element.focus();
        await yes.trigger("click");
        await settle();
    }

    test("is a row under Privacy with how many are blocked and a chevron, not a group of its own", () => {
        const w = mountSettings({ blocked: list() });

        expect(w.find("[data-testid='settings-blocked']").exists()).toBe(false);
        const row = privacyRow(w);
        expect(row.element.tagName).toBe("BUTTON");
        expect(row.get(".chat-sg-title").text()).toBe("Blocked people");
        expect(plain(row.get("[data-testid='setting-value']").text())).toBe("2");
        expect(hasIcon(w, row, "ban")).toBe(true);
        expect(hasIcon(w, row, "right")).toBe(true);
        expect(w.find("[data-testid='blocked-row']").exists()).toBe(false);
    });

    test("says None on the row when nobody is blocked, and no count before the list is read", () => {
        expect(plain(privacyRow(mountSettings({ blocked: list({ people: [] }) })).get("[data-testid='setting-value']").text())).toBe("None");
        wrapper?.unmount();

        expect(plain(privacyRow(mountSettings({ blocked: list({ listState: "loading" }) })).get("[data-testid='setting-value']").text())).toBe("");
    });

    test("keeps its chevron while the list loads and after it failed, since it still leads to the page", () => {
        for (const listState of ["loading", "failed"]) {
            const w = mountSettings({ blocked: list({ listState }) });
            expect(hasIcon(w, privacyRow(w), "right")).toBe(true);
            w.unmount();
        }
    });

    test("turns the one dialog into the Blocked people page, with Back and its title, focus on the page itself; Escape returns to the row", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);

        expect(document.querySelectorAll("[role='dialog']")).toHaveLength(1);
        expect(w.get("[data-testid='page-title']").text()).toBe("Blocked people");
        // focus is on the page itself, named by its title, so a screen reader says where the person is
        expect(document.activeElement).toBe(document.querySelector("[role='group'][aria-label='Blocked people']"));
        expect(w.findAll("[data-testid='blocked-row']").map(r => plain(r.get(".chat-sg-title").text()))).toEqual(["Sam Ortiz", "Someone no longer in chat"]);

        await w.get("[role='dialog']").trigger("keydown", { key: "Escape" });
        await settle();
        expect(w.find("[data-testid='page-title']").exists()).toBe(false);
        expect(w.emitted("close")).toBeUndefined();
        expect(document.activeElement).toBe(privacyRow(w).element);
    });

    test("draws each person with their face and Unblock, one the church no longer lists as someone no longer in chat", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);

        expect(w.findAll("[data-testid='blocked-row']").every(row => row.findComponent(Avatar).exists())).toBe(true);
        expect(w.findAll("[data-testid='blocked-unblock']").map(b => b.attributes("aria-label"))).toEqual(["Unblock Sam Ortiz", "Unblock Someone no longer in chat"]);
        expect(w.findAllComponents(Button).filter(b => !!b.element.closest("[data-testid='blocked-row']")).every(b => b.props("size") === "sm")).toBe(true);
    });

    test("Unblock asks inside the row first, naming what changes, and tells the block nothing until its yes", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);

        await w.findAll("[data-testid='blocked-unblock']")[0].trigger("click");
        await settle();

        expect(w.emitted("unblock")).toBeUndefined();
        const asking = w.findAll("[data-testid='blocked-row']")[0];
        expect(plain(asking.get(".chat-sg-title").text())).toBe("Unblock Sam?");
        expect(plain(asking.get(".chat-sg-sub").text())).toBe("They can message you, and you'll see their messages.");
        expect(plain(asking.get("[data-testid='blocked-ask-no']").text())).toBe("Cancel");
        expect(plain(asking.get("[data-testid='blocked-ask-yes']").text())).toBe("Unblock");
        // a stray Enter keeps them blocked
        expect(document.activeElement).toBe(asking.get("[data-testid='blocked-ask-no']").element);
        // no dialog over the dialog
        expect(document.querySelectorAll("[role='dialog'], [role='alertdialog']")).toHaveLength(1);

        await asking.get("[data-testid='blocked-ask-yes']").trigger("click");
        expect(w.emitted("unblock")).toEqual([[sam]]);
    });

    test("Cancel, or Escape in the row, keeps them blocked and gives focus back to the row's Unblock", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);

        await w.findAll("[data-testid='blocked-unblock']")[0].trigger("click");
        await settle();
        await w.get("[data-testid='blocked-ask-no']").trigger("click");
        await settle();
        expect(w.find("[data-testid='blocked-ask-yes']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.findAll("[data-testid='blocked-unblock']")[0].element);

        await w.findAll("[data-testid='blocked-unblock']")[1].trigger("click");
        await settle();
        await w.get("[data-testid='blocked-ask-no']").trigger("keydown", { key: "Escape" });
        await settle();
        expect(w.find("[data-testid='blocked-ask-yes']").exists()).toBe(false);
        // the page stays: Escape was the row's
        expect(w.get("[data-testid='page-title']").text()).toBe("Blocked people");
        expect(document.activeElement).toBe(w.findAll("[data-testid='blocked-unblock']")[1].element);
        expect(w.emitted("unblock")).toBeUndefined();
    });

    test("one row asks at a time, and leaving the page drops the question", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);

        await w.findAll("[data-testid='blocked-unblock']")[0].trigger("click");
        await settle();
        await w.findAll("[data-testid='blocked-unblock']")[0].trigger("click");
        await settle();
        expect(w.findAll("[data-testid='blocked-ask-yes']")).toHaveLength(1);
        expect(plain(w.findAll("[data-testid='blocked-row']")[1].get(".chat-sg-title").text())).toBe("Unblock someone no longer in chat?");

        await w.get("[data-testid='page-back']").trigger("click");
        await settle();
        await openPage(w);
        expect(w.find("[data-testid='blocked-ask-yes']").exists()).toBe(false);
    });

    test("after its yes the row's Unblock is held while the unblock is out, with focus on it", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);
        await unblockRow(w, 0);

        expect(w.find("[data-testid='blocked-ask-yes']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.findAll("[data-testid='blocked-unblock']")[0].element);
        await w.setProps({ blocked: list({ busy: { [sam.person_alias_guid]: true } }) });
        const held = w.findAll("[data-testid='blocked-unblock']")[0];
        expect(held.attributes("aria-busy")).toBe("true");
        await held.trigger("click");
        await settle();
        expect(w.find("[data-testid='blocked-ask-yes']").exists()).toBe(false);
        expect(w.emitted("unblock")).toHaveLength(1);
    });

    test("an unblock that lands says so and moves focus to the next row's Unblock, else the one before, else the empty page", async () => {
        const w = mountSettings({ blocked: list({ people: [sam, ben, gone] }) });
        await openPage(w);

        await unblockRow(w, 0);
        await w.setProps({ blocked: list({ people: [ben, gone] }) });
        await settle();
        expect(said()).toBe("Unblocked Sam Ortiz");
        expect(document.activeElement?.getAttribute("aria-label")).toBe("Unblock Ben Okafor");
        await leaveEnds();

        await unblockRow(w, 1);
        await w.setProps({ blocked: list({ people: [ben] }) });
        await settle();
        expect(said()).toBe("Unblocked Someone no longer in chat");
        expect(document.activeElement?.getAttribute("aria-label")).toBe("Unblock Ben Okafor");
        await leaveEnds();

        await unblockRow(w, 0);
        await w.setProps({ blocked: list({ people: [] }) });
        await settle();
        expect(said()).toBe("Unblocked Ben Okafor");
        await leaveEnds();
        expect(document.activeElement).toBe(w.get("[data-testid='blocked-empty']").element);
    });

    // The empty page waits for the last row's Leave motion, so unblocking the only person is seen
    // to go before No one blocked takes its place.
    test("unblocking the only person: the row fades in its list first, then the empty page shows and takes focus", async () => {
        const w = mountSettings({ blocked: list({ people: [sam] }) });
        await openPage(w);
        await unblockRow(w, 0);

        await w.setProps({ blocked: list({ people: [] }) });
        await settle();
        expect(said()).toBe("Unblocked Sam Ortiz");
        expect(w.find("[data-testid='blocked-empty']").exists()).toBe(false);
        expect(w.get("[data-testid='blocked-row']").classes()).toContain("is-leaving");

        await leaveEnds();
        expect(w.find("[data-testid='blocked-row']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.get("[data-testid='blocked-empty']").element);
    });

    // Try again under a refused unblock asks it again through the blocks; the row's unblock is then
    // out again, so the page holds its Unblock, says it once it lands and moves focus as it does the first time.
    test("Try again on a refused unblock is held, said and followed by focus as its first try was", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);
        await unblockRow(w, 0);
        // the blocks drop the note and hold the row as they ask again, before Try again is told on
        const retry = jest.fn(() => void w.setProps({ blocked: list({ busy: { [sam.person_alias_guid]: true } }) }));
        await w.setProps({ blocked: list({ notes: { [sam.person_alias_guid]: { kind: "error", text: "Couldn't save.", retry } } }) });
        await settle();

        const again = w.get<HTMLButtonElement>("[data-testid='blocked-row'] [data-testid='note-retry']");
        again.element.focus();
        await again.trigger("click");
        await settle();
        expect(retry).toHaveBeenCalledTimes(1);
        expect(document.activeElement).toBe(w.findAll("[data-testid='blocked-unblock']")[0].element);

        await w.setProps({ blocked: list({ people: [gone] }) });
        await settle();
        expect(said()).toBe("Unblocked Sam Ortiz");
        expect(document.activeElement?.getAttribute("aria-label")).toBe("Unblock Someone no longer in chat");
    });

    test("two unblocks landing together are both said", async () => {
        const w = mountSettings({ blocked: list({ people: [sam, ben, gone] }) });
        await openPage(w);
        await unblockRow(w, 0);
        await unblockRow(w, 1);

        await w.setProps({ blocked: list({ people: [gone] }) });
        await settle();

        expect(said()).toBe("Unblocked Sam Ortiz. Unblocked Ben Okafor");
        expect(document.activeElement?.getAttribute("aria-label")).toBe("Unblock Someone no longer in chat");
    });

    test("an unblock refused keeps the row with its note, says nothing and puts focus on its Unblock", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);
        await unblockRow(w, 0);

        await w.setProps({ blocked: list({ notes: { [sam.person_alias_guid]: { kind: "error", text: "Couldn't save." } } }) });
        await settle();

        expect(said()).toBe("");
        expect(w.find("[data-testid='blocked-ask-yes']").exists()).toBe(false);
        expect(w.findAll("[data-testid='blocked-row']")[0].text()).toContain("Couldn't save.");
        expect(document.activeElement).toBe(w.findAll("[data-testid='blocked-unblock']")[0].element);
    });

    test("the leaving row leaves by the list's Leave motion, the rows below gliding by the one move", async () => {
        const w = mountSettings({ blocked: list({ people: [sam, ben, gone] }) });
        await openPage(w);

        const list_ = w.get("[data-testid='blocked-list'] [role='list']");
        const group = w.findAllComponents(SettingGroup).find(g => g.element.contains(list_.element));
        expect(group?.props("isList")).toBe(true);
    });

    test("says No one blocked when nobody is, a skeleton of rows while the list loads, and the one voice with Try again when it failed", async () => {
        const empty = mountSettings({ blocked: list({ people: [] }) });
        await openPage(empty);
        expect(plain(empty.get("[data-testid='blocked-empty']").text())).toBe("No one blocked");
        empty.unmount();

        const loading = mountSettings({ blocked: list({ listState: "loading" }) });
        await openPage(loading);
        expect(loading.get("[data-testid='blocked-loading']").attributes("aria-busy")).toBe("true");
        expect(loading.findAllComponents(Skeleton).length).toBeGreaterThan(0);
        expect(loading.find(".chat-skeleton").exists()).toBe(false);
        loading.unmount();

        const failed = mountSettings({ blocked: list({ listState: "failed" }) });
        await openPage(failed);
        expect(plain(failed.get("[data-testid='blocked-failed'] .chat-empty-title").text())).toBe("Couldn't load the people you blocked.");
        await failed.get("[data-testid='blocked-failed'] button").trigger("click");
        expect(failed.emitted("retryBlocked")).toHaveLength(1);
    });

    test("finds where focus goes by the rows' focus marks, never by a test id", () => {
        const source = readFileSync(join(shellFolder, "components", "chatSettings.partial.obs"), "utf8");

        expect(source).not.toMatch(/querySelector(?:All)?\s*(?:<[^>]*>)?\(\s*["'`][^"'`]*data-testid/);
    });
});

describe("online status", () => {
    let status: StatusStore;
    let unprovide: () => void;

    beforeEach(() => {
        status = createStatusStore();
        unprovide = provideStatus(status);
    });

    afterEach(() => {
        unprovide();
    });

    function identity(w: VueWrapper): Element {
        return w.get(".chat-ms-id").element;
    }

    test("the identity draws her own face, its words said by the Status group's line rather than after her name", () => {
        const w = mountSettings({ personAliasGuid: viewer });

        expect(badgesIn(identity(w))).toEqual([{ state: "online", isMoving: false }]);
        expect(w.get("[data-testid='settings-name']").text()).toBe("Jordan Lee");
    });

    test("the identity draws her hollow ring under Appear offline, since it is her own face", async () => {
        const w = mountSettings({ personAliasGuid: viewer });

        status.mine.value = { busy_until: null, appear_offline: true };
        await nextTick();

        expect(badgesIn(identity(w)).map(badge => badge.state)).toEqual(["hidden"]);
    });

    // The line reads her Busy by the store's clock, the server's, as her face does: with the page's
    // clock ten minutes slow an end five minutes ahead of it has passed, and with it ten minutes
    // fast the line moves on at the server's end, ten minutes after the page's.
    test("the Status line reads her Busy by the server's clock the store reads, as her face does", async () => {
        jest.useFakeTimers({ now: new Date(2026, 10, 10, 14, 0) });
        try {
            const end = new Date(2026, 10, 10, 14, 5).toISOString();
            status.store.clockFrom(Date.now() / 1000 + 600);
            const ahead = mountSettings({ personAliasGuid: viewer, statusChoice: { busy_until: end, appear_offline: false } });
            expect(plain(ahead.get("[data-testid='status-row'] .chat-sg-title").text())).toBe("Automatic");
            ahead.unmount();

            status.store.clockFrom(Date.now() / 1000 - 600);
            const behind = mountSettings({ personAliasGuid: viewer, statusChoice: { busy_until: end, appear_offline: false } });
            expect(plain(behind.get("[data-testid='status-row'] .chat-sg-title").text())).toMatch(/^Busy, notifications paused until 2:05\sPM$/u);
            jest.advanceTimersByTime(5 * 60_000 + 1000);
            await nextTick();
            expect(plain(behind.get("[data-testid='status-row'] .chat-sg-title").text())).toMatch(/^Busy/u);
            jest.advanceTimersByTime(10 * 60_000);
            await nextTick();
            expect(plain(behind.get("[data-testid='status-row'] .chat-sg-title").text())).toBe("Automatic");
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("rings its badge in the dialog's fill", () => {
        expect(setsBothRings(join(shellFolder, "components/chatSettings.partial.obs"), /^\.chat-ms-id(\[|:|$)/)).toBe(true);
    });
});

// Her status is a group of its own, first under who she is, since it changes the badge on the face
// above it and is not one conversation's setting. One row says it as her own words say it, and its
// Change opens the same menu the sidebar foot's face opens. The group stays with the online switch
// off, every choice in it, since a Busy still pauses her notifications and Appear offline still
// hides her typing. While the church is read only, Change still opens the menu, every item drawn but
// never chosen and the banner's words as its note, since a choice could only be refused.
describe("Status", () => {
    const reason = "Cedar Hill's chat is read only until 9.";

    beforeAll(() => {
        // jsdom has no ResizeObserver, and floating placement keeps its menu beside the anchor with one.
        if (typeof window.ResizeObserver === "undefined") {
            window.ResizeObserver = class {
                observe(): void { /* jsdom lays nothing out, so there is nothing to watch. */ }
                unobserve(): void { /* As above. */ }
                disconnect(): void { /* As above. */ }
            } as unknown as typeof ResizeObserver;
        }
    });

    afterEach(() => {
        jest.useRealTimers();
    });

    function groups(w: VueWrapper): string[] {
        return w.findAll("[data-testid^='settings-']").map(group => group.attributes("data-testid") ?? "").filter(id => ["settings-status", "settings-privacy", "settings-notifications"].includes(id));
    }

    function statusLine(w: VueWrapper): string {
        // the line is the row's title: the label above it said only what the line does
        return plain(w.get("[data-testid='status-row'] .chat-sg-title").text());
    }

    async function openChange(w: VueWrapper): Promise<void> {
        (w.get("[data-testid='status-change']").element as HTMLElement).click();
        await settle();
    }

    function menuKeys(): string[] {
        return Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitemradio']")).map(item => item.dataset.key ?? "");
    }

    test("is the first group, right under who she is", () => {
        const w = mountSettings();

        expect(groups(w)).toEqual(["settings-status", "settings-privacy", "settings-notifications"]);
        const id = w.get(".chat-ms-id").element;
        expect(id.nextElementSibling).toBe(w.get("[data-testid='settings-status']").element);
    });

    test.each([
        ["Automatic", { busy_until: null, appear_offline: false }],
        ["Busy, notifications paused until 3:00 PM", { busy_until: new Date(2026, 10, 10, 15, 0).toISOString(), appear_offline: false }],
        ["Busy, notifications paused", { busy_until: "infinity", appear_offline: false }],
        ["Appear offline", { busy_until: null, appear_offline: true }],
        ["Automatic", { busy_until: new Date(2026, 10, 10, 11, 0).toISOString(), appear_offline: false }]
    ])("says %s as her own words say it", (words, statusChoice) => {
        jest.useFakeTimers({ now: new Date(2026, 10, 10, 12, 0), doNotFake: ["nextTick", "queueMicrotask", "setImmediate", "setTimeout", "clearTimeout", "setInterval", "clearInterval", "requestAnimationFrame", "cancelAnimationFrame"] });
        const w = mountSettings({ statusChoice });

        expect(statusLine(w)).toBe(words);
    });

    test("Change opens the status menu, and a choice is told to the block", async () => {
        const w = mountSettings({ statusChoice: { busy_until: null, appear_offline: false } });

        const change = w.get("[data-testid='status-change']");
        expect(plain(change.text())).toBe("Change");
        expect(change.attributes("aria-haspopup")).toBe("menu");
        await openChange(w);
        expect(menuKeys()).toEqual(["auto", "busy-1h", "busy-2h", "busy-morning", "busy-off", "appear_offline"]);

        (document.querySelector<HTMLElement>("[role='menu'] [data-key='appear_offline']"))!.click();
        await settle();
        expect(w.emitted("status")).toEqual([[{ busy_until: null, appear_offline: true }]]);
    });

    // On a phone the dialog is a sheet, and a second sheet over it would hide where she came from:
    // Change turns the one sheet into Status, as the Privacy row turns it into Blocked people.
    test("on a phone, Change turns the one sheet into Status, starting on what is checked; Back returns to Change", async () => {
        const w = mountSettings({ statusChoice: { busy_until: null, appear_offline: true } }, true);
        await settle();
        (w.get("[data-testid='status-change']").element as HTMLElement).focus();
        await openChange(w);

        expect(w.get("[data-testid='dialog-scrim']").classes()).toContain("is-sheet");
        expect(document.querySelectorAll("[role='dialog']")).toHaveLength(1);
        expect(document.querySelector("[data-testid='sheet']")).toBeNull();
        expect(w.get("[data-testid='page-title']").text()).toBe("Status");
        expect(document.querySelector("[role='menu']")?.closest("[role='dialog']")).not.toBeNull();
        expect(menuKeys()).toEqual(["auto", "busy-1h", "busy-2h", "busy-morning", "busy-off", "appear_offline"]);
        expect(document.activeElement).toBe(document.querySelector("[role='menu'] [data-key='appear_offline']"));

        await w.get("[data-testid='page-back']").trigger("click");
        await settle();
        expect(w.find("[data-testid='page-title']").exists()).toBe(false);
        expect(document.querySelector("[role='menu']")).toBeNull();
        expect(w.emitted("close")).toBeUndefined();
        expect(document.activeElement).toBe(w.get("[data-testid='status-change']").element);
    });

    test("on a phone, a choice on the Status page is told to the block and turns back to Change", async () => {
        const w = mountSettings({ statusChoice: { busy_until: null, appear_offline: false } }, true);
        await settle();
        (w.get("[data-testid='status-change']").element as HTMLElement).focus();
        await openChange(w);

        document.querySelector<HTMLElement>("[role='menu'] [data-key='appear_offline']")!.click();
        await settle();

        expect(w.emitted("status")).toEqual([[{ busy_until: null, appear_offline: true }]]);
        expect(w.find("[data-testid='page-title']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.get("[data-testid='status-change']").element);
    });

    test("on a phone, Escape on the Status page goes back to settings, not out of them", async () => {
        const w = mountSettings({}, true);
        await settle();
        (w.get("[data-testid='status-change']").element as HTMLElement).focus();
        await openChange(w);

        (document.activeElement as HTMLElement).dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await settle();

        expect(w.find("[data-testid='page-title']").exists()).toBe(false);
        expect(w.emitted("close")).toBeUndefined();
        expect(document.activeElement).toBe(w.get("[data-testid='status-change']").element);
    });

    test("reads no online switch, so with it off the group stays with every choice in it", async () => {
        const w = mountSettings({ statusChoice: { busy_until: null, appear_offline: false } });

        expect(Object.keys(w.props())).not.toContain("isStatusShown");

        expect(w.find("[data-testid='settings-status']").exists()).toBe(true);
        await openChange(w);
        expect(menuKeys()).toEqual(["auto", "busy-1h", "busy-2h", "busy-morning", "busy-off", "appear_offline"]);
    });

    test("while the church is read only, Change still opens the menu, which says why nothing in it can be chosen", async () => {
        const w = mountSettings({ statusChoice: { busy_until: null, appear_offline: false }, statusClosedReason: reason });

        const change = w.get("[data-testid='status-change']").element as HTMLElement;
        expect(change.hasAttribute("aria-disabled")).toBe(false);
        await openChange(w);
        expect(plain(document.querySelector("[role='menu'] [data-testid='menu-note']")!.textContent!)).toBe(reason);
        expect(Array.from(document.querySelectorAll("[role='menu'] [role='menuitemradio']")).every(item => item.getAttribute("aria-disabled") === "true")).toBe(true);

        await w.setProps({ statusClosedReason: null });
        await settle();
        expect(document.querySelector("[role='menu'] [data-testid='menu-note']")).toBeNull();
    });

    test("while her choice keeps failing to save, the Status line and its menu say it is not saved yet, until it lands", async () => {
        const w = mountSettings({ statusChoice: { busy_until: null, appear_offline: true }, isStatusRetrying: true });

        // the line still says what she chose, and the note under it that it is not saved
        expect(statusLine(w)).toBe("Appear offline");
        expect(plain(w.get("[data-testid='status-row'] [data-testid='switch-note']").text())).toBe("Not saved yet. Trying again.");
        await openChange(w);
        expect(plain(document.querySelector("[role='menu'] [data-testid='menu-note']")!.textContent!)).toBe("Not saved yet. Trying again.");

        await w.setProps({ isStatusRetrying: false });
        await settle();
        expect(w.find("[data-testid='status-row'] [data-testid='switch-note']").exists()).toBe(false);
        expect(document.querySelector("[role='menu'] [data-testid='menu-note']")).toBeNull();
    });

    // The line keeps time while the dialog is open: a Busy reads Automatic at its end, and an end on
    // the next day loses its "tomorrow" at midnight.
    describe("as the clock moves", () => {
        beforeEach(() => {
            jest.useFakeTimers({ doNotFake: ["nextTick", "queueMicrotask", "setImmediate", "requestAnimationFrame", "cancelAnimationFrame"] });
        });

        test("reads Automatic once her Busy ends", async () => {
            jest.setSystemTime(new Date(2026, 10, 10, 14, 59));
            const w = mountSettings({ statusChoice: { busy_until: new Date(2026, 10, 10, 15, 0).toISOString(), appear_offline: false } });
            expect(statusLine(w)).toBe("Busy, notifications paused until 3:00 PM");

            jest.advanceTimersByTime(60_000 - 1);
            await nextTick();
            expect(statusLine(w)).toBe("Busy, notifications paused until 3:00 PM");
            jest.advanceTimersByTime(1);
            await nextTick();
            expect(statusLine(w)).toBe("Automatic");
        });

        test("says an end on the next day as today's from midnight", async () => {
            jest.setSystemTime(new Date(2026, 10, 10, 23, 59));
            const w = mountSettings({ statusChoice: { busy_until: new Date(2026, 10, 11, 8, 0).toISOString(), appear_offline: false } });
            expect(statusLine(w)).toBe("Busy, notifications paused until tomorrow, 8:00 AM");

            jest.advanceTimersByTime(60_000);
            await nextTick();
            expect(statusLine(w)).toBe("Busy, notifications paused until 8:00 AM");
        });

        test("keeps no clock while the dialog is closed or for a choice with no end", async () => {
            jest.setSystemTime(new Date(2026, 10, 10, 14, 0));
            const w = mountSettings({ statusChoice: { busy_until: "infinity", appear_offline: false } });
            expect(jest.getTimerCount()).toBe(0);

            await w.setProps({ statusChoice: { busy_until: new Date(2026, 10, 10, 15, 0).toISOString(), appear_offline: false } });
            expect(jest.getTimerCount()).toBe(1);
            await w.setProps({ isOpen: false });
            expect(jest.getTimerCount()).toBe(0);
        });
    });
});

// #region Her notification settings

/** Her notification settings as the block hands them in, resolved. */
const notify = {
    notify_default: "all",
    highlight_words: ["pushpay", "my well", "sound board"],
    message_sound: true,
    message_volume: 70,
    mention_sound: true,
    mention_volume: 70,
    missed_email: true
};

function notificationsGroup(w: VueWrapper): ReturnType<VueWrapper["get"]> {
    return w.get("[data-testid='settings-notifications']");
}

/** Opens one of the Notifications group's pages by its row. */
async function openNotifyPage(w: VueWrapper, row: "sounds-row" | "words-row"): Promise<void> {
    await settle();
    await w.get(`[data-testid='${row}']`).trigger("click");
    await settle();
}

describe("the Notifications group", () => {
    test("holds, in order, this browser, Sounds, Highlight words, Reactions and Email when I'm away", () => {
        const w = mountSettings({ notify, push: "on" });

        const rows = notificationsGroup(w).findAll("[data-testid='push-row'], [data-testid='sounds-row'], [data-testid='words-row'], [data-testid='switch-reaction_push'], [data-testid='switch-missed_email']");
        expect(rows.map(row => row.attributes("data-testid"))).toEqual(["push-row", "sounds-row", "words-row", "switch-reaction_push", "switch-missed_email"]);
        expect(plain(w.get("[data-testid='sounds-row'] .chat-sg-title").text())).toBe("Sounds");
        expect(plain(w.get("[data-testid='words-row'] .chat-sg-title").text())).toBe("Highlight words");
        expect(plain(w.get("[data-testid='switch-missed_email']").text())).toBe("Email when I'm away Mentions and direct messages you missed");
    });

    test("Sounds says which play, and that they need this browser's notifications while those are off", () => {
        const value = (props: Record<string, unknown>): string => {
            const w = mountSettings(props);
            const text = plain(w.get("[data-testid='sounds-row'] [data-testid='setting-value']").text());
            w.unmount();
            return text;
        };

        expect(value({ notify, push: "on" })).toBe("On");
        expect(value({ notify: { ...notify, message_sound: false }, push: "on" })).toBe("Mentions only");
        expect(value({ notify: { ...notify, mention_sound: false }, push: "on" })).toBe("Messages only");
        expect(value({ notify: { ...notify, message_sound: false, mention_sound: false }, push: "on" })).toBe("Off");
        expect(value({ notify, push: "offered" })).toBe("Needs notifications");
        expect(value({ notify: { ...notify, message_sound: false, mention_sound: false }, push: "offered" })).toBe("Off");
    });

    test("Highlight words counts them, or says None", () => {
        const value = (words: string[]): string => {
            const w = mountSettings({ notify: { ...notify, highlight_words: words } });
            const text = plain(w.get("[data-testid='words-row'] [data-testid='setting-value']").text());
            w.unmount();
            return text;
        };

        expect(value(["pushpay", "my well", "sound board"])).toBe("3 words");
        expect(value(["pushpay"])).toBe("1 word");
        expect(value([])).toBe("None");
    });

    test("the email switch is told to the block, which saves it", async () => {
        const w = mountSettings({ notify });

        await switchOf(w, "missed_email").trigger("click");

        expect(w.emitted("notify")).toEqual([["missed_email", false]]);
    });

    // The church's switch and online status reach the dialog as the platform answered them. While
    // either is off no email can go, so her switch is greyed with the reason as its line, still
    // showing her own choice, which nothing here writes.
    describe("while no email can go", () => {
        /** The email row's line, as a screen reader hears it through the switch. */
        function emailLine(w: VueWrapper): string {
            const ids = switchOf(w, "missed_email").attributes("aria-describedby")?.split(" ") ?? [];
            return ids.map(id => plain(document.getElementById(id)?.textContent ?? "")).join(" ");
        }

        test.each([
            [{ isChurchEmailOn: false, isOnlineStatusOn: true }, "Chat emails are off for your church"],
            [{ isChurchEmailOn: true, isOnlineStatusOn: false }, "Your church has online status off"],
            // the church's own off says more than online status does, so it wins
            [{ isChurchEmailOn: false, isOnlineStatusOn: false }, "Chat emails are off for your church"]
        ])("%o greys the switch and says why", (flags, line) => {
            const w = mountSettings({ notify, ...flags });

            const sw = switchOf(w, "missed_email");
            expect(sw.attributes("aria-disabled")).toBe("true");
            expect(sw.attributes("aria-checked")).toBe("true");
            expect(emailLine(w)).toBe(line);
            expect(w.get("[data-testid='switch-missed_email']").classes()).toContain("is-disabled");
        });

        // A caller that says nothing of the church's switch gets it off, as the shell starts before
        // its first token exchange answers: greyed is the safe guess, live is not.
        test("with no word of the church's switch, it reads as off", () => {
            const w = mountSettings({ notify, isChurchEmailOn: undefined });

            expect(switchOf(w, "missed_email").attributes("aria-disabled")).toBe("true");
            expect(emailLine(w)).toBe("Chat emails are off for your church");
        });

        test("still shows her choice when it is off", () => {
            const w = mountSettings({ notify: { ...notify, missed_email: false }, isChurchEmailOn: false });

            expect(switchOf(w, "missed_email").attributes("aria-checked")).toBe("false");
        });

        test("a press on the switch or its words changes nothing", async () => {
            const w = mountSettings({ notify, isChurchEmailOn: false });

            await switchOf(w, "missed_email").trigger("click");
            await w.get("[data-testid='switch-missed_email']").trigger("click");

            expect(w.emitted("notify")).toBeUndefined();
        });

        test("with both on, the switch is live and keeps its own line", async () => {
            const w = mountSettings({ notify, isChurchEmailOn: true, isOnlineStatusOn: true });

            expect(switchOf(w, "missed_email").attributes("aria-disabled")).toBeUndefined();
            expect(emailLine(w)).toBe("Mentions and direct messages you missed");
            expect(w.get("[data-testid='switch-missed_email']").classes()).not.toContain("is-disabled");

            await w.get("[data-testid='switch-missed_email']").trigger("click");
            expect(w.emitted("notify")).toEqual([["missed_email", false]]);
        });

        test("only the email switch is greyed", () => {
            const w = mountSettings({ notify, isChurchEmailOn: false, isOnlineStatusOn: false });

            for (const key of ["profile_details", "open_dm", "reaction_push"]) {
                expect(switchOf(w, key).attributes("aria-disabled")).toBeUndefined();
            }
        });

        test("a greyed row keeps a plain cursor, as its switch does", () => {
            const style = styleOf("settingSwitch.partial.obs");

            expect(ruleOf(style, ".chat-set-row")).toMatch(/cursor:\s*pointer/);
            expect(ruleOf(style, ".chat-set-row.is-disabled")).toMatch(/cursor:\s*default/);
        });
    });

    test("Channels chooses her default on the shared segmented control, its caption saying what it means", async () => {
        const w = mountSettings({ notify });

        const channels = w.get("[data-testid='settings-channels']");
        expect(plain(channels.get(".chat-sg-lbl").text())).toBe("Channels");
        const options = channels.findAll("[role='radio']");
        expect(options.map(option => plain(option.text()))).toEqual(["All messages", "Mentions only"]);
        expect(options.map(option => option.attributes("aria-checked"))).toEqual(["true", "false"]);
        // The line that changes with the choice and the fixed line on what the default reaches are
        // two parts, each with its own name.
        expect(channels.findAll("[data-testid='channels-caption']").map(line => plain(line.text()))).toEqual([
            "Every new message, unless a channel is set to less."
        ]);
        expect(channels.findAll("[data-testid='channels-scope']").map(line => plain(line.text()))).toEqual([
            "Direct messages keep their own setting. A channel you set yourself keeps its own."
        ]);

        await options[1].trigger("click");
        expect(w.emitted("notify")).toEqual([["notify_default", "mentions"]]);

        await w.setProps({ notify: { ...notify, notify_default: "mentions" } });
        expect(plain(channels.findAll("[data-testid='channels-caption']")[0].text())).toBe("Only your name, @all and your highlight words.");
    });
});

describe("the Sounds page", () => {
    test("holds the two sounds' switches, each with its volume and Play under it while it is on", async () => {
        const w = mountSettings({ notify: { ...notify, message_sound: false }, push: "on" });
        await openNotifyPage(w, "sounds-row");

        expect(w.get("[data-testid='page-title']").text()).toBe("Sounds");
        expect(plain(w.get("[data-testid='switch-message_sound']").text())).toBe("Messages");
        expect(plain(w.get("[data-testid='switch-mention_sound']").text())).toBe("Mentions and direct messages Also your highlight words");
        expect(w.find("[data-testid='volume-message']").exists()).toBe(false);
        const slider = w.get("[data-testid='volume-mention'] input[type='range']");
        expect(slider.attributes("min")).toBe("0");
        expect(slider.attributes("max")).toBe("100");
        expect((slider.element as HTMLInputElement).value).toBe("70");
        expect(w.find("[data-testid='sounds-info']").exists()).toBe(false);

        await switchOf(w, "message_sound").trigger("click");
        expect(w.emitted("notify")).toEqual([["message_sound", true]]);
    });

    test("a volume is saved where the slider is let go, and Play plays that sound at it", async () => {
        const w = mountSettings({ notify, push: "on" });
        await openNotifyPage(w, "sounds-row");

        const slider = w.get("[data-testid='volume-message'] input[type='range']");
        // setValue lets go of the thumb at 40, firing the range's change as a browser does
        await slider.setValue("40");
        expect(w.emitted("notify")).toEqual([["message_volume", 40]]);

        await w.get("[data-testid='volume-mention'] [data-testid='volume-play']").trigger("click");
        expect(w.emitted("play")).toEqual([["mention", 70]]);
    });

    test("while this browser's notifications are off, a line leads the page saying sounds need them, with Turn on", async () => {
        const w = mountSettings({ notify, push: "offered" });
        await openNotifyPage(w, "sounds-row");

        const info = w.get("[data-testid='sounds-info']");
        expect(plain(info.text())).toContain("Sounds play when this browser's notifications are on.");
        await info.get("button").trigger("click");
        expect(w.emitted("pushOn")).toHaveLength(1);
    });
});

describe("the notify pages' spacing", () => {
    /** A rule's top and bottom margins, its declarations read in order so a later one wins. */
    function marginsOf(rule: string): { top: string, bottom: string } {
        const margins = { top: "0", bottom: "0" };

        for (const declaration of rule.split(";").map(one => one.trim()).filter(one => one)) {
            const [property, value] = declaration.split(":").map(part => part.trim());
            const sides = value?.split(/\s+/) ?? [];
            if (property === "margin") {
                margins.top = sides[0];
                margins.bottom = sides[2] ?? sides[0];
            }
            else if (property === "margin-top") {
                margins.top = value;
            }
            else if (property === "margin-bottom") {
                margins.bottom = value;
            }
        }

        return margins;
    }

    // The group under a part already stands 16px off it (SettingGroup's own section margin), and
    // margins in the page's flex column do not collapse, so a part above a group adds none.
    test("a part above a group adds no gap of its own, and the empty line stands the group's 16px off the field", async () => {
        const style = styleOf("../components/chatSettings.partial.obs");

        expect(marginsOf(ruleOf(style, ".chat-ms-info")).bottom).toBe("0");
        expect(marginsOf(ruleOf(style, ".chat-ms-empty")).top).toBe("16px");

        // The word field's wrapper as the page renders it: any class it carries is read from the
        // page's style, so a class that brought a bottom margin back would widen the gap above the list.
        const w = mountSettings({ notify });
        await openNotifyPage(w, "words-row");
        const field = w.get("[data-testid='word-field']");
        const margins = field.classes().map(name => `${name}: ${marginsOf(ruleOf(style, `.${name}`)).bottom}`);
        expect(margins).toEqual(field.classes().map(name => `${name}: 0`));
    });
});

describe("the Highlight words page", () => {
    test("says what a word does, lists each with Remove, and Remove saves the list without it", async () => {
        const w = mountSettings({ notify });
        await openNotifyPage(w, "words-row");

        expect(w.get("[data-testid='page-title']").text()).toBe("Highlight words");
        expect(plain(w.get("[data-testid='words-lead']").text())).toBe("A message with one of these words notifies you like a mention, except in a conversation set to Off. Case is ignored; whole words only.");
        const rows = w.findAll("[data-testid='word-row']");
        expect(rows.map(row => plain(row.get(".chat-sg-title").text()))).toEqual(["pushpay", "my well", "sound board"]);
        expect(rows[1].get("button").attributes("aria-label")).toBe("Remove my well");

        await rows[1].get("button").trigger("click");
        expect(w.emitted("notify")).toEqual([["highlight_words", ["pushpay", "sound board"]]]);
    });

    test("Enter adds a word trimmed and in lower case, once; one too short or already listed adds nothing", async () => {
        const w = mountSettings({ notify });
        await openNotifyPage(w, "words-row");

        const input = w.get("[data-testid='word-field'] input");
        expect(input.attributes("placeholder")).toBe("Add a word or phrase");
        expect(input.attributes("maxlength")).toBe("40");

        await input.setValue("  Easter Egg ");
        await input.trigger("keydown", { key: "Enter" });
        expect(w.emitted("notify")).toEqual([["highlight_words", ["pushpay", "my well", "sound board", "easter egg"]]]);
        expect((input.element as HTMLInputElement).value).toBe("");

        await input.setValue("PushPay");
        await input.trigger("keydown", { key: "Enter" });
        await input.setValue("x");
        await w.get("[data-testid='word-add']").trigger("click");
        expect(w.emitted("notify")).toHaveLength(1);
    });

    test("Add sits inside the field's box at its end, the small brand button, as the details' rename row holds its Save", async () => {
        const w = mountSettings({ notify });
        await openNotifyPage(w, "words-row");

        const add = w.findAllComponents(Button).find(button => button.attributes("data-testid") === "word-add")!;
        expect(add.element.closest(".chat-fld-box")).toBe(w.get("[data-testid='word-field'] .chat-fld-box").element);
        expect(add.props("kind")).toBe("brand");
        expect(add.props("size")).toBe("sm");
    });

    // The platform counts a word's characters, not the browser's UTF-16 units, and one emoji is
    // two of those: counted as the platform counts, so the field never sends one it refuses.
    test("a word's length is counted in characters as the platform counts, so one emoji is too short", async () => {
        const w = mountSettings({ notify: { ...notify, highlight_words: [] } });
        await openNotifyPage(w, "words-row");
        const input = w.get("[data-testid='word-field'] input");

        await input.setValue("\u{1F389}");
        await input.trigger("keydown", { key: "Enter" });
        expect(w.emitted("notify")).toBeUndefined();

        await input.setValue("\u{1F389}\u{1F389}");
        await input.trigger("keydown", { key: "Enter" });
        expect(w.emitted("notify")).toEqual([["highlight_words", ["\u{1F389}\u{1F389}"]]]);
    });

    test("with none, says so; at the limit the field is held and says how many", async () => {
        const empty = mountSettings({ notify: { ...notify, highlight_words: [] } });
        await openNotifyPage(empty, "words-row");
        expect(plain(empty.get("[data-testid='words-empty']").text())).toBe("No highlight words yet.");
        empty.unmount();

        const full = mountSettings({ notify: { ...notify, highlight_words: Array.from({ length: 20 }, (_, i) => `word ${i}`) } });
        await openNotifyPage(full, "words-row");
        expect(full.get("[data-testid='word-field'] input").attributes("disabled")).toBeDefined();
        expect(full.get("[data-testid='word-add']").attributes("disabled")).toBeDefined();
        expect(plain(full.get("[data-testid='word-field']").text())).toContain("20 of 20 words");
    });

    test("the limits are the platform's, not the client's: the count, the shortest and the longest word", async () => {
        const limits = { highlight_words_max: 3, highlight_word_min_length: 4, highlight_word_max_length: 12 };
        const full = mountSettings({ limits, notify: { ...notify, highlight_words: ["one1", "two2", "six6"] } });
        await openNotifyPage(full, "words-row");
        expect(full.get("[data-testid='word-field'] input").attributes("disabled")).toBeDefined();
        expect(plain(full.get("[data-testid='word-field']").text())).toContain("3 of 3 words");
        full.unmount();

        const w = mountSettings({ limits, notify: { ...notify, highlight_words: [] } });
        await openNotifyPage(w, "words-row");
        const input = w.get("[data-testid='word-field'] input");
        expect(input.attributes("maxlength")).toBe("12");
        await input.setValue("abc");
        await input.trigger("keydown", { key: "Enter" });
        expect(w.emitted("notify")).toBeUndefined();
        await input.setValue("abcd");
        await input.trigger("keydown", { key: "Enter" });
        expect(w.emitted("notify")).toEqual([["highlight_words", ["abcd"]]]);
    });
});

// #endregion Her notification settings

// For a Chat Administrator, Chat settings lists each administrator's first read of a private channel
// they were not in, newest first, under Privacy and its Blocked people: a face, the name, "(you)" for
// their own, the room and when, Show more for the next page, and a note saying who sees the list.
describe("Administrator reads", () => {
    const own = "a0000007-0000-4000-8000-000000000000";

    /**
     * A read as chat_list_admin_reads answers it, its reader in the one person shape every answer uses
     * and beside it the alias the read was recorded under, the reader's own unless said.
     */
    function adminRead(reader: string, name: string | null, channelName: string, readAt: Date, avatarUrl: string | null = null, readerAlias: string = reader): Record<string, unknown> {
        const [nickName, ...rest] = name ? name.split(" ") : [null];
        return {
            reader: { person_alias_guid: reader, nick_name: nickName, last_name: rest.length > 0 ? rest.join(" ") : null, avatar_url: avatarUrl },
            reader_alias: readerAlias,
            channel_id: `c-${channelName}`,
            channel_name: channelName,
            read_at: readAt.toISOString()
        };
    }

    /** The reads as useAdminReads holds them. */
    function readsState(overrides: Record<string, unknown> = {}): Record<string, unknown> {
        return {
            reads: [
                adminRead("a0000001-0000-4000-8000-000000000000", "Tom Hale", "elders", new Date(2026, 10, 28, 14, 14)),
                adminRead(own.toUpperCase(), "Jordan Lee", "staff-care", new Date(2026, 10, 21, 9, 2))
            ],
            listState: "loaded",
            hasMore: false,
            isLoadingMore: false,
            error: null,
            moreError: null,
            ...overrides
        };
    }

    beforeEach(() => {
        jest.useFakeTimers();
        jest.setSystemTime(new Date(2026, 10, 28, 15, 0));
    });

    afterEach(() => {
        jest.useRealTimers();
    });

    test("is not drawn for anyone but a Chat Administrator", () => {
        const w = mountSettings({ personAliasGuid: own, adminReads: readsState() });

        expect(w.find("[data-testid='settings-admin-reads']").exists()).toBe(false);
    });

    test("lists each read newest first, by face, name and the room and when, their own marked (you)", () => {
        const w = mountSettings({ personAliasGuid: own, isChatAdministrator: true, adminReads: readsState() });

        const group = w.get("[data-testid='settings-admin-reads']");
        expect(group.text()).toContain("Administrator reads");
        const rows = group.findAll("[data-testid='admin-read-row']");
        expect(rows.map(row => row.get(".chat-sg-title").text())).toEqual(["Tom Hale", "Jordan Lee (you)"]);
        expect(rows.map(row => row.get(".chat-sg-sub").text())).toEqual(["elders · Today, 2:14 PM", "staff-care · November 21, 9:02 AM"]);
        expect(rows[0].getComponent(Avatar).props("size")).toBe(32);
        expect(w.get("[data-testid='admin-reads-note']").text()).toBe("Each Chat Administrator's first read of a private channel they aren't in. Only Chat Administrators see this.");
    });

    test("stands after the Privacy group, where Blocked people is", () => {
        const w = mountSettings({ isChatAdministrator: true, adminReads: readsState() });

        const privacy = w.get("[data-testid='settings-privacy']").element;
        const reads = w.get("[data-testid='settings-admin-reads']").element;
        expect(privacy.compareDocumentPosition(reads) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
        expect(w.get("[data-testid='settings-notifications']").element.compareDocumentPosition(reads) & Node.DOCUMENT_POSITION_PRECEDING).toBeTruthy();
    });

    test("Show more asks the next page while there may be more, held while it is out", async () => {
        const w = mountSettings({ isChatAdministrator: true, adminReads: readsState({ hasMore: true }) });

        await w.get("[data-testid='admin-reads-more']").trigger("click");
        expect(w.emitted("moreAdminReads")).toHaveLength(1);

        await w.setProps({ adminReads: readsState({ hasMore: true, isLoadingMore: true }) });
        expect(w.get("[data-testid='admin-reads-more']").attributes("aria-busy")).toBe("true");
    });

    test("no Show more once the list has ended", () => {
        const w = mountSettings({ isChatAdministrator: true, adminReads: readsState() });

        expect(w.find("[data-testid='admin-reads-more']").exists()).toBe(false);
    });

    test("says when no administrator has read a private channel yet", () => {
        const w = mountSettings({ isChatAdministrator: true, adminReads: readsState({ reads: [] }) });

        expect(w.get("[data-testid='admin-reads-empty']").text()).toBe("No administrator has read a private channel yet.");
    });

    test("a list that did not load says so with Try again", async () => {
        const w = mountSettings({ isChatAdministrator: true, adminReads: readsState({ reads: [], listState: "failed", error: { code: "rpc.transport", severity: "failed" } }) });

        await w.get("[data-testid='admin-reads-failed'] button").trigger("click");
        expect(w.emitted("retryAdminReads")).toHaveLength(1);
    });

    test("draws each reader's face and name as every person is drawn, from the one person shape", () => {
        const tom = adminRead("a0000001-0000-4000-8000-000000000000", "Tom Hale", "elders", new Date(2026, 10, 28, 14, 14), "https://example.org/tom.jpg");
        const w = mountSettings({ isChatAdministrator: true, adminReads: readsState({ reads: [tom] }) });

        const row = w.get("[data-testid='admin-read-row']");
        expect(row.get(".chat-sg-title").text()).toBe("Tom Hale");
        expect(row.getComponent(Avatar).props("people")).toEqual([{ name: "Tom Hale", photoUrl: "https://example.org/tom.jpg" }]);
    });

    // A read recorded under an alias since merged into the viewer names the viewer's primary as its
    // person, so it is still their own.
    test("a read recorded under another of the viewer's aliases is still marked (you)", () => {
        const merged = adminRead(own, "Jordan Lee", "elders", new Date(2026, 10, 28, 14, 14), null, "a0000008-0000-4000-8000-000000000000");
        const w = mountSettings({ personAliasGuid: own, isChatAdministrator: true, adminReads: readsState({ reads: [merged] }) });

        expect(w.get("[data-testid='admin-read-row'] .chat-sg-title").text()).toBe("Jordan Lee (you)");
    });

    // The platform keeps one row per alias a read was recorded under and room, so a person whose two
    // aliases each read one room before they were merged has two rows that name the same person: each
    // row is told apart by its recorded alias, never by the person.
    test("two reads of one room by one person under two aliases are two rows, each keyed by its own row", () => {
        const first = adminRead(own, "Jordan Lee", "elders", new Date(2026, 10, 28, 14, 14), null, "a0000008-0000-4000-8000-000000000000");
        const second = adminRead(own, "Jordan Lee", "elders", new Date(2026, 10, 27, 14, 14));
        const w = mountSettings({ personAliasGuid: own, isChatAdministrator: true, adminReads: readsState({ reads: [first, second] }) });

        const rows = w.findAllComponents(SettingRow).filter(row => row.attributes("data-testid") === "admin-read-row");
        expect(rows.map(row => row.get(".chat-sg-title").text())).toEqual(["Jordan Lee (you)", "Jordan Lee (you)"]);
        expect(new Set(rows.map(row => row.vm.$.vnode.key)).size).toBe(2);
    });

    test("a reader with no name the church lists is still a row", () => {
        const w = mountSettings({ isChatAdministrator: true, adminReads: readsState({ reads: [adminRead("a0000009-0000-4000-8000-000000000000", null, "elders", new Date(2026, 10, 28, 14, 14))] }) });

        expect(w.get("[data-testid='admin-read-row'] .chat-sg-title").text()).toBe("Someone no longer in chat");
    });
});
