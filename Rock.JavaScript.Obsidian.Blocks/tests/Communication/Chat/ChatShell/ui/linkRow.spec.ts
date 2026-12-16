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

import { mount } from "@vue/test-utils";
import LinkRow from "../../../../../src/Communication/Chat/ChatShell/ui/linkRow.partial.obs";

const link = { from: 0, to: 24, url: "https://example.org" };

test.each(["javascript:bad", "https://", "https://x.org) words", "ftp://example.org"])("rejects %s on blur and Enter", async url => {
    const row = mount(LinkRow, { props: { link } });
    const field = row.get("input");
    await field.setValue(url);
    await field.trigger("blur");
    await field.trigger("keydown", { key: "Enter" });
    expect(field.attributes("aria-invalid")).toBe("true");
    expect(row.emitted("write")).toBeUndefined();
    await field.setValue("http://example.net");
    await field.trigger("keydown", { key: "Enter" });
    expect(row.emitted("write")).toEqual([["http://example.net"]]);
    row.unmount();
});

test("moving to a different link resets the field and clears the error", async () => {
    const row = mount(LinkRow, { props: { link } });
    const field = row.get<HTMLInputElement>("input");
    await field.setValue("ftp://example.org");
    await field.trigger("blur");
    await row.setProps({ link: { ...link, from: 30, to: 54 } });
    expect(field.element.value).toBe(link.url);
    expect(field.attributes("aria-invalid")).toBeUndefined();
    row.unmount();
});

test("tabbing through Remove link to a different row applies the address exactly once", async () => {
    const row = mount(LinkRow, { attachTo: document.body, props: { link } });
    const other = mount(LinkRow, { attachTo: document.body, props: { link } });
    const field = row.get<HTMLInputElement>("input");
    field.element.focus();
    await field.setValue("https://elsewhere.net");
    row.get<HTMLButtonElement>("button").element.focus();
    expect(row.emitted("write")).toBeUndefined();
    other.get<HTMLInputElement>("input").element.focus();
    expect(row.emitted("leave")).toEqual([["https://elsewhere.net"]]);
    expect(row.emitted("write")).toBeUndefined();
    row.unmount();
    other.unmount();
});

test("leaving an unchanged field does not write and a refused bracket gets a specific reason", async () => {
    document.body.replaceChildren();
    const row = mount(LinkRow, { props: { link } });
    const field = row.get("input");
    await field.trigger("blur");
    expect(row.emitted("write")).toBeUndefined();
    await field.setValue("https://example.org/Foo_(bar)");
    await field.trigger("keydown", { key: "Enter" });
    expect(row.text()).toContain("parentheses");
    expect(document.querySelector("[data-testid='announcer-polite']")?.textContent).toContain("Link address");
    row.unmount();
});
