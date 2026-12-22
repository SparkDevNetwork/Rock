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
// A link's preview card, mounted: the text the platform read from the page a message links to,
// under the message. Its first line is the host of the address the platform stored, which a page
// cannot write, so a page naming itself after another site never hides where the link goes; the
// page's own name follows it. The title is the one link, opened in a new tab with no referrer, and
// only an https address is ever a link: anything else draws no card at all. The sender alone is
// offered Remove.
//
// The component these tests are written to, components/linkPreview.partial.obs:
//
//   props: {
//       preview: LinkPreview | null,   { url, host, site, title, description } as the platform stores it
//       isRemovable: boolean           the reader sent the message, so the card offers Remove
//   }
//   emits: remove
//
// The card is the element marked data-testid="link-preview", its lines link-preview-site,
// link-preview-title and link-preview-description, and its Remove link-preview-remove.
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import LinkPreview from "../../../../../src/Communication/Chat/ChatShell/components/linkPreview.partial.obs";
import { LinkPreview as Preview } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { chatSessionKey, SessionContext } from "../../../../../src/Communication/Chat/ChatShell/chatSession.partial";

function preview(extra: Partial<Preview> = {}): Preview {
    return {
        url: "https://www.sunvalley.church/retreat",
        host: "www.sunvalley.church",
        site: "Sun Valley Church",
        title: "Fall Retreat 2026, October 16 to 18 at Pine Lake Camp",
        description: "Three days of worship, rest and time together.",
        ...extra
    };
}

function draw(props: { preview: Preview | null, isRemovable?: boolean }): VueWrapper {
    return mount(LinkPreview, { props: { isRemovable: false, ...props } });
}

describe("the card", () => {
    test("draws the stored address's host, then the page's name, title and description as text", () => {
        const wrapper = draw({ preview: preview() });

        expect(wrapper.get("[data-testid='link-preview-site']").text()).toBe("sunvalley.church · Sun Valley Church");
        expect(wrapper.get("[data-testid='link-preview-title']").text()).toBe("Fall Retreat 2026, October 16 to 18 at Pine Lake Camp");
        expect(wrapper.get("[data-testid='link-preview-description']").text()).toBe("Three days of worship, rest and time together.");
    });

    test("its link's own name says the host it opens, after the title", () => {
        const title = draw({ preview: preview({ url: "https://evil.example/login", title: "Sign in", site: "PayPal" }) }).get("[data-testid='link-preview-title']");

        expect(title.attributes("aria-label")).toBe("Sign in (evil.example)");
        expect(title.text()).toBe("Sign in");
    });

    test("names the host the address opens whatever the page or the stored host say it is", () => {
        const wrapper = draw({ preview: preview({ url: "https://evil.example/login", host: "paypal.com", site: "PayPal" }) });

        expect(wrapper.get("[data-testid='link-preview-site']").text()).toBe("evil.example · PayPal");
    });

    test("draws the host alone when the page names no site, and no description line when it gave none", () => {
        const wrapper = draw({ preview: preview({ url: "https://maps.example.org/pine-lake", site: null, description: null }) });

        expect(wrapper.get("[data-testid='link-preview-site']").text()).toBe("maps.example.org");
        expect(wrapper.find("[data-testid='link-preview-description']").exists()).toBe(false);
    });

    test("folds a leading www. as a link's host in the message's words does, and names a site that only repeats the host no more", () => {
        expect(draw({ preview: preview({ url: "https://www.example.com/a", site: "example.com" }) }).get("[data-testid='link-preview-site']").text()).toBe("example.com");
        expect(draw({ preview: preview({ url: "https://example.com/a", site: "www.example.com" }) }).get("[data-testid='link-preview-site']").text()).toBe("example.com");
        expect(draw({ preview: preview({ url: "https://www.com/a", site: null }) }).get("[data-testid='link-preview-site']").text()).toBe("www.com");
    });

    test("draws a host too long for its line whole, in its own part, apart from the site's name that alone may be cut", () => {
        const host = `paypal.com.${"account-security-verify-login-".repeat(3)}session.evil.net`;
        const wrapper = draw({ preview: preview({ url: `https://${host}/`, site: "PayPal" }) });

        expect(host.length).toBeGreaterThan(100);
        expect(wrapper.get("[data-testid='link-preview-host']").text()).toBe(host);
        expect(wrapper.get("[data-testid='link-preview-site']").text()).toBe(`${host} · PayPal`);
    });

    test("the title is the one link, to the stored address, in a new tab with no referrer or opener", () => {
        const wrapper = draw({ preview: preview() });

        const links = wrapper.findAll("a");
        expect(links).toHaveLength(1);
        expect(links[0].attributes("href")).toBe("https://www.sunvalley.church/retreat");
        expect(links[0].attributes("target")).toBe("_blank");
        expect(links[0].attributes("rel")).toBe("noopener noreferrer nofollow");
    });

    test("markup a page wrote stays its text", () => {
        const wrapper = draw({ preview: preview({ title: "<img src=x onerror=alert(1)>", site: "<b>Site</b>", description: "<script>alert(2)</script>" }) });

        expect(wrapper.find("img").exists()).toBe(false);
        expect(wrapper.find("script").exists()).toBe(false);
        expect(wrapper.find("b").exists()).toBe(false);
        expect(wrapper.get("[data-testid='link-preview-title']").text()).toBe("<img src=x onerror=alert(1)>");
    });

    // A page can say anything about itself, Rock's Lava included; it is text here and never runs
    // ("LAVA RAN" is what its first tag would print if it did).
    test("Lava a page wrote stays its text", () => {
        const pasted = "{{ 'Lava ran' | Upcase }} {% execute %}return \"ran\";{% endexecute %} {% sql %}SELECT 1{% endsql %} {[ panel ]}{[ endpanel ]} {% raw %}x{% endraw %}";
        const wrapper = draw({ preview: preview({ title: pasted, site: pasted, description: pasted }) });

        expect(wrapper.get("[data-testid='link-preview-title']").text()).toBe(pasted);
        expect(wrapper.get("[data-testid='link-preview-description']").text()).toBe(pasted);
        expect(wrapper.get("[data-testid='link-preview-site']").text()).toBe("sunvalley.church · " + pasted);
        expect(wrapper.text()).not.toContain("LAVA RAN");
    });

    test.each([
        ["a script address", "javascript:alert(1)"],
        ["a data address", "data:text/html,<b>hi</b>"],
        ["a plain http address", "http://www.sunvalley.church/retreat"],
        ["no address at all", "not a url"]
    ])("%s draws no card and no link", (_what, url) => {
        const wrapper = draw({ preview: preview({ url }) });

        expect(wrapper.find("[data-testid='link-preview']").exists()).toBe(false);
        expect(wrapper.find("a").exists()).toBe(false);
    });

    // A link is drawn as a sent file is: a tinted mark holding its glyph, then the words beside it,
    // so the two read as one family. The mark is drawn only; the title already names the link.
    test("leads with the link's mark, drawn only, and sets the host, title and description beside it", () => {
        const wrapper = draw({ preview: preview() });
        const card = wrapper.get("[data-testid='link-preview']").element.firstElementChild!;
        const mark = wrapper.get("[data-testid='link-preview-mark']");

        expect(card.firstElementChild).toBe(mark.element);
        expect(mark.attributes("aria-hidden")).toBe("true");
        expect(mark.findAll("svg path").length).toBeGreaterThan(0);
        expect(mark.text()).toBe("");
        for (const line of ["link-preview-site", "link-preview-title", "link-preview-description"]) {
            expect(mark.element.contains(wrapper.get(`[data-testid='${line}']`).element)).toBe(false);
            expect(card.contains(wrapper.get(`[data-testid='${line}']`).element)).toBe(true);
        }
    });

    test("no preview draws nothing", () => {
        const wrapper = draw({ preview: null });

        expect(wrapper.find("[data-testid='link-preview']").exists()).toBe(false);
    });
});

describe("Remove", () => {
    test("is offered to the sender alone, named for what it does", () => {
        const others = draw({ preview: preview(), isRemovable: false });
        const own = draw({ preview: preview(), isRemovable: true });

        expect(others.find("[data-testid='link-preview-remove']").exists()).toBe(false);
        const remove = own.get("[data-testid='link-preview-remove']");
        expect(remove.element.tagName).toBe("BUTTON");
        expect(remove.attributes("aria-label")).toBe("Remove preview");
    });

    test("pressed, asks for the preview to be removed", async () => {
        const wrapper = draw({ preview: preview(), isRemovable: true });

        await wrapper.get("[data-testid='link-preview-remove']").trigger("click");

        expect(wrapper.emitted("remove")).toHaveLength(1);
    });

    test("pressed, says to a screen reader, politely, that the preview was removed", async () => {
        const wrapper = draw({ preview: preview(), isRemovable: true });

        await wrapper.get("[data-testid='link-preview-remove']").trigger("click");
        // the same words said by an earlier press are cleared and written again in the next task
        await new Promise(resolve => setTimeout(resolve, 0));

        expect(document.querySelector("[data-testid='announcer-polite']")?.textContent).toBe("Preview removed");
        wrapper.unmount();
    });

    test("the card goes once the preview is gone", async () => {
        const wrapper = draw({ preview: preview(), isRemovable: true });

        await wrapper.setProps({ preview: null });
        await nextTick();

        expect(wrapper.find("[data-testid='link-preview-title']").exists()).toBe(false);
    });
});

// A card's picture is the copy the platform stored, read from the platform's public folder of link
// pictures and never from the linked site. A wide one, as a video's or an episode's is, stands large
// under the words, its space kept from its stored size so nothing moves as it loads; a square or a
// small one is a thumbnail at the card's end. A video's address marks it with a play mark. It is
// drawn only (the title says what it shows), inside the card's one link, and one that fails to load
// takes its space away.
describe("the picture", () => {
    const project = "https://chat.example.supabase.co";
    const picturePath = "10000000-0000-4000-8000-000000000001/3f2b6c1e-8a4d-4f7e-9b1a-2c3d4e5f6a7b.webp";

    function drawWith(extra: Partial<Preview>, projectUrl: string | null = project): VueWrapper {
        const session = { projectUrl: projectUrl ?? undefined } as unknown as SessionContext;
        return mount(LinkPreview, { props: { preview: preview(extra), isRemovable: false }, global: { provide: { [chatSessionKey as symbol]: session } } });
    }

    test("a wide picture stands large under the words, from the platform's public folder, its space kept from its size", () => {
        const wrapper = drawWith({ image: { path: picturePath, width: 1280, height: 720 } });
        const img = wrapper.get("[data-testid='link-preview-image'] img");

        expect(img.attributes("src")).toBe(`${project}/storage/v1/object/public/chat-link-pictures/${picturePath}`);
        expect(img.attributes("alt")).toBe("");
        expect(img.attributes("width")).toBe("1280");
        expect(img.attributes("height")).toBe("720");
        expect(wrapper.get("[data-testid='link-preview-image']").classes()).toContain("is-wide");
        expect(wrapper.findAll("a")).toHaveLength(1);
    });

    test("a square or small picture is a thumbnail at the card's end", () => {
        const square = drawWith({ image: { path: picturePath, width: 400, height: 400 } }).get("[data-testid='link-preview-image']");
        const small = drawWith({ image: { path: picturePath, width: 300, height: 160 } }).get("[data-testid='link-preview-image']");

        expect(square.classes()).toContain("is-thumb");
        expect(small.classes()).toContain("is-thumb");
    });

    test.each([
        ["https://www.youtube.com/watch?v=abc", true],
        ["https://youtu.be/abc", true],
        ["https://m.youtube.com/watch?v=abc", true],
        ["https://vimeo.com/76979871", true],
        ["https://www.rockrms.com/podcast", false],
        ["https://youtube.com.evil.example/watch", false]
    ])("%s carries a play mark: %s", (url, isVideo) => {
        const wrapper = drawWith({ url, image: { path: picturePath, width: 1280, height: 720 } });

        expect(wrapper.find("[data-testid='link-preview-play']").exists()).toBe(isVideo);
    });

    test("a picture that fails to load takes its space away, and the card stays", async () => {
        const wrapper = drawWith({ image: { path: picturePath, width: 1280, height: 720 } });

        await wrapper.get("[data-testid='link-preview-image'] img").trigger("error");

        expect(wrapper.find("[data-testid='link-preview-image']").exists()).toBe(false);
        expect(wrapper.get("[data-testid='link-preview-title']").text()).toBe(preview().title);
    });

    test("no picture is drawn without the platform's address or without a stored picture", () => {
        expect(drawWith({ image: { path: picturePath, width: 1280, height: 720 } }, null).find("img").exists()).toBe(false);
        expect(drawWith({}).find("img").exists()).toBe(false);
    });
});
