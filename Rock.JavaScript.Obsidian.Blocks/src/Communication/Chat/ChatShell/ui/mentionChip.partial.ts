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
// A mention in the message box: one unit standing in its token's place, drawn as the message body
// draws it. Plain elements rather than a component, since the box's editor draws and drops them.
import { h, render } from "vue";
import { WidgetType } from "@Obsidian/Libs/codemirror";
import { avatarHue } from "./brand.partial";
import Icon from "./icon.partial.obs";

/**
 * A chip as the message body draws one. A span, not a button: a button inside an editable
 * box takes focus and clicks away from the caret. The editor never draws the "you" chip,
 * since nobody is their own mention target.
 */
function chipFor(token: string, name: string, photoUrl: string | null, isConversation: boolean): HTMLElement {
    const chip = document.createElement("span");
    chip.className = "chat-mn";
    chip.dataset.token = token;
    chip.dataset.testid = "editor-chip";

    const isAll = token.toLowerCase() === "<@all>";
    if (isAll) {
        chip.classList.add("is-all");
        chip.setAttribute("aria-label", `@all, everyone in this ${isConversation ? "conversation" : "channel"}`);
        const mark = document.createElement("span");
        mark.className = "chat-mn-glyph chat-all-mark";
        mark.setAttribute("aria-hidden", "true");
        mark.append(usersIcon());
        chip.append(mark);
    }
    else {
        const face = document.createElement("span");
        face.className = "chat-av chat-mn-av";
        if (photoUrl) {
            const photo = document.createElement("img");
            photo.className = "chat-av-photo";
            photo.src = photoUrl;
            photo.alt = "";
            face.append(photo);
        }
        else {
            face.dataset.initial = Array.from(name.trim())[0]?.toUpperCase() ?? "";
        }
        face.style.setProperty("--chat-av-hue", String(avatarHue(name)));
        face.setAttribute("aria-hidden", "true");
        chip.append(face);
    }

    // Every chip speaks its "@" only, the room's "all" as a person's name.
    const at = document.createElement("span");
    at.className = "chat-sr-only";
    at.textContent = "@";
    chip.append(at);

    const label = document.createElement("span");
    label.className = "chat-mn-name";
    label.textContent = isAll ? "all" : name;
    chip.append(label);

    return chip;
}

/** The chat's people icon, drawn once by its component and copied, so it keeps its styles. */
function usersIcon(): Node {
    const holder = document.createElement("span");
    render(h(Icon, { name: "users", size: "xs" }), holder);
    const icon = holder.firstElementChild?.cloneNode(true) ?? document.createTextNode("");
    render(null, holder);
    return icon;
}

/** The chip as the box's editor holds one. Two that would look the same are the same, so an edit beside one never redraws it. */
export class MentionChip extends WidgetType {
    public constructor(private readonly token: string, private readonly name: string, private readonly photoUrl: string | null, private readonly isConversation: boolean) {
        super();
    }

    public override eq(other: MentionChip): boolean {
        return other.token === this.token && other.name === this.name && other.photoUrl === this.photoUrl && other.isConversation === this.isConversation;
    }

    public override toDOM(): HTMLElement {
        return chipFor(this.token, this.name, this.photoUrl, this.isConversation);
    }

    /** The box takes a click on a chip as one beside it. */
    public override ignoreEvent(): boolean {
        return false;
    }
}
