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
// A pin is its own group of a message's fields, ordered by the room's revision apart from the
// message's words: a pin and an edit of one message are two changes that never undo each other,
// and a page read before a pin that lands after it keeps the pin.
//
// A link's preview in the revision ledger. message.preview states the message's metadata in full
// and carries the room's revision as every history event does, so it is ordered with the message's
// other changes: a preview that lands after a newer delete, hide or clearing is refused, and one
// heard before the page carrying its message is laid over that page.
import { changedFields, fieldGroupOf, layNewer, RevisionLedger, takeChange } from "../../../../src/Communication/Chat/ChatShell/revisions.partial";
import { MessageMetadata, TimelineMessage } from "../../../../src/Communication/Chat/ChatShell/types.partial";

function message(id: number, extra: Partial<TimelineMessage> = {}): TimelineMessage {
    return { id, person_alias_guid: "a1", message_type: "text", body: `m${id}`, created_at: "2026-11-28T10:00:00Z", ...extra };
}

describe("a pin's revision", () => {
    test("message.pinned states the pin time alone, in the pin group", () => {
        expect(changedFields("message.pinned", { id: 4, channel_id: "c", pinned_at: "2026-11-28T10:00:00Z", rev: 9 })).toEqual({ pinned_at: "2026-11-28T10:00:00Z" });
        expect(changedFields("message.pinned", { id: 4, channel_id: "c", pinned_at: null, rev: 9 })).toEqual({ pinned_at: null });
        expect(fieldGroupOf("message.pinned")).toBe("pin");
        expect(fieldGroupOf("message.edited")).toBe("message");
    });

    test("an older pin event than the one taken is refused", () => {
        const ledger: RevisionLedger = new Map();

        expect(takeChange(ledger, 4, "pin", 9, { pinned_at: null })).toEqual({});
        expect(takeChange(ledger, 4, "pin", 8, { pinned_at: "2026-11-28T10:00:00Z" })).toBeNull();
    });

    test("an edit newer than a pin does not hide the pin, as the two are different groups", () => {
        const ledger: RevisionLedger = new Map();

        takeChange(ledger, 4, "message", 12, { body: "fixed" });

        expect(takeChange(ledger, 4, "pin", 11, { pinned_at: "2026-11-28T10:00:00Z" })).toEqual({});
    });

    test("a page read before a pin that landed after it keeps the pin", () => {
        const ledger: RevisionLedger = new Map();
        takeChange(ledger, 4, "pin", 9, { pinned_at: "2026-11-28T10:00:00Z" });

        expect(layNewer(ledger, message(4, { pinned_at: null }), 8).pinned_at).toBe("2026-11-28T10:00:00Z");
        expect(layNewer(ledger, message(4, { pinned_at: null }), 10).pinned_at).toBeNull();
    });
});

const channel = "c0000001-0000-4000-8000-000000000000";

const stamped: MessageMetadata = {
    v: 1,
    preview: { url: "https://www.sunvalley.church/retreat", host: "www.sunvalley.church", site: null, title: "Fall Retreat", description: null }
};

function linkMessage(extra: Partial<TimelineMessage> = {}): TimelineMessage {
    return { id: 7, message_type: "text", body: "https://www.sunvalley.church/retreat", metadata: null, created_at: "2026-11-30T09:41:00Z", ...extra };
}

describe("message.preview's fields", () => {
    test("are the metadata alone, stated in full", () => {
        expect(changedFields("message.preview", { id: 7, channel_id: channel, metadata: stamped, rev: 4 })).toEqual({ metadata: stamped });
        expect(changedFields("message.preview", { id: 7, channel_id: channel, metadata: null, rev: 5 })).toEqual({ metadata: null });
    });
});

describe("a preview in the ledger", () => {
    test("a delete newer than a late preview wins", () => {
        const ledger: RevisionLedger = new Map();

        const deleted = changedFields("message.deleted", { id: 7, channel_id: channel, deleted_at: "2026-11-30T09:42:00Z" }) as Partial<TimelineMessage>;
        expect(takeChange(ledger, 7, "message", 5, deleted)).not.toBeNull();

        const late = changedFields("message.preview", { id: 7, channel_id: channel, metadata: stamped }) as Partial<TimelineMessage>;
        expect(takeChange(ledger, 7, "message", 4, late)).toBeNull();
    });

    test("a clearing newer than a late stamp wins", () => {
        const ledger: RevisionLedger = new Map();

        expect(takeChange(ledger, 7, "message", 6, { metadata: null })).not.toBeNull();
        expect(takeChange(ledger, 7, "message", 5, { metadata: stamped })).toBeNull();
    });

    test("heard before the page carrying its message, it is laid over that page", () => {
        const ledger: RevisionLedger = new Map();

        takeChange(ledger, 7, "message", 8, { metadata: stamped });
        const shown = layNewer(ledger, linkMessage(), 6);

        expect(shown.metadata).toEqual(stamped);
    });

    test("a page read after it shows its own metadata", () => {
        const ledger: RevisionLedger = new Map();

        takeChange(ledger, 7, "message", 8, { metadata: stamped });
        const shown = layNewer(ledger, linkMessage({ metadata: null }), 9);

        expect(shown.metadata).toBeNull();
    });
});
