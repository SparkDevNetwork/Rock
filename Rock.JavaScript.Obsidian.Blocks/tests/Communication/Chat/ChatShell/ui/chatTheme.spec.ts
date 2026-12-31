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
// The chat's token sheet, read as text. Every color, radius, shadow and timing a chat component
// draws with comes from this one sheet, so dark mode and any church's color work everywhere at
// once. The tokens are prefixed so a church theme's own variables cannot collide with them; each
// leans on Rock's own theme variable where Rock has one, with the chat's value behind it for a
// theme that lacks it; and the dark values apply under exactly the conditions Rock's own dark
// theme does: the theme attribute set to dark, or the system asking for dark when the page sets
// no theme or asks to follow the system.
import { readdirSync, readFileSync } from "fs";
import { basename, resolve } from "path";
import { effectScope } from "vue";
import { useComputerChoices } from "../../../../../src/Communication/Chat/ChatShell/composables/useComputerChoices.partial";
import { brandTokens } from "../../../../../src/Communication/Chat/ChatShell/ui/brand.partial";
import { styleRules } from "../statusStore";

// A plain stylesheet the block links from RockWeb, so it loads with the page rather than with the script.
const sheetPath = resolve(__dirname, "../../../../../../RockWeb/Styles/Blocks/Communication/Chat/chat.css");
const themePath = resolve(__dirname, "../../../../../../Rock.Frontend.Styles/src/themes/RockChatFullWindow");
const blockPath = resolve(__dirname, "../../../../../../Rock.Blocks/Communication/Chat/ChatShell.cs");
const badgePath = resolve(__dirname, "../../../../../src/Communication/Chat/ChatShell/ui/statusBadge.partial.obs");

// #region The sheet, parsed

type Rule = { selector: string, media: string, declarations: Map<string, string> };
type Sheet = { styleTags: string[], rules: Rule[], keyframes: string[] };

/** Splits at a character found outside brackets and quotes, so a comma or semicolon inside rgba() or a string does not split. */
function splitTopLevel(text: string, separator: string): string[] {
    const parts: string[] = [];
    let depth = 0;
    let quote = "";
    let start = 0;

    for (let i = 0; i < text.length; i++) {
        const c = text[i];
        if (quote) {
            if (c === quote) {
                quote = "";
            }
            continue;
        }
        if (c === "\"" || c === "'") {
            quote = c;
        }
        else if (c === "(" || c === "[") {
            depth++;
        }
        else if (c === ")" || c === "]") {
            depth--;
        }
        else if (c === separator && depth === 0) {
            parts.push(text.slice(start, i));
            start = i + 1;
        }
    }
    parts.push(text.slice(start));

    return parts.map(p => p.trim()).filter(Boolean);
}

/** Walks the brace blocks of a stylesheet, descending into media blocks and noting keyframe names. */
function walk(css: string, media: string, sheet: Sheet): void {
    let i = 0;
    while (i < css.length) {
        const open = css.indexOf("{", i);
        if (open < 0) {
            return;
        }

        let depth = 1;
        let close = open + 1;
        while (close < css.length && depth > 0) {
            if (css[close] === "{") {
                depth++;
            }
            else if (css[close] === "}") {
                depth--;
            }
            close++;
        }

        // An import ends at its semicolon and has no block, so it is not part of the selector that follows it.
        const prelude = css.slice(i, open).replace(/@import[^;]*;/g, "").trim();
        const inner = css.slice(open + 1, close - 1);

        // A feature query is read as a condition of its own, as a media query is.
        if (prelude.startsWith("@media") || prelude.startsWith("@supports")) {
            walk(inner, normalize(prelude), sheet);
        }
        else if (/^@(-webkit-)?keyframes/.test(prelude)) {
            sheet.keyframes.push(prelude.replace(/^@(-webkit-)?keyframes\s+/, "").trim());
        }
        else if (!prelude.startsWith("@")) {
            const declarations = new Map<string, string>();
            for (const declaration of splitTopLevel(inner, ";")) {
                const colon = declaration.indexOf(":");
                if (colon > 0) {
                    declarations.set(declaration.slice(0, colon).trim(), declaration.slice(colon + 1).trim());
                }
            }
            sheet.rules.push({ selector: prelude, media, declarations });
        }

        i = close;
    }
}

function readSheet(path = sheetPath): Sheet {
    const source = readFileSync(path, "utf8");
    const sheet: Sheet = { styleTags: [], rules: [], keyframes: [] };
    const styleBlock = /<style([^>]*)>([\s\S]*?)<\/style>/g;
    let match: RegExpExecArray | null;

    // A stylesheet is one unscoped block of its own, read whole.
    if (path.endsWith(".css") || path.endsWith(".scss")) {
        sheet.styleTags.push("");
        walk(source.replace(/\/\*[\s\S]*?\*\//g, "").replace(/^\s*\/\/.*$/gm, ""), "", sheet);
        return sheet;
    }

    while ((match = styleBlock.exec(source)) !== null) {
        sheet.styleTags.push(match[1]);
        walk(match[2].replace(/\/\*[\s\S]*?\*\//g, ""), "", sheet);
    }

    return sheet;
}

/** Compares values as CSS reads them: case, spacing and a leading zero before a decimal point do not matter. */
function normalize(value: string): string {
    return value.toLowerCase().replace(/\s+/g, "").replace(/(^|[^0-9.])0\./g, "$1.").replace(/"/g, "'");
}

const isDarkExplicit = (rule: Rule): boolean => rule.media === "" && /\[theme=["']?dark["']?\]/.test(rule.selector);
// The system's dark applies to a page that sets no theme and to one that asks to follow the system;
// Rock writes both in one rule, and the sheet may split them, so each is looked for on its own.
const isDarkUnthemed = (rule: Rule): boolean => rule.media.includes("prefers-color-scheme:dark") && rule.selector.includes(":not([theme])");
const isDarkFollowingSystem = (rule: Rule): boolean => rule.media.includes("prefers-color-scheme:dark") && /\[theme=["']?system["']?\]/.test(rule.selector);
const isLight = (rule: Rule): boolean => rule.media === "" && !rule.selector.includes("theme") && !rule.selector.includes("data-motion");
// Reduced motion is the chat root's data-motion, which the one owner of that answer sets on every root.
const reducedRoot = ".chat-shell[data-motion=\"reduced\"]";
const isReducedMotion = (rule: Rule): boolean => rule.media === "" && rule.selector === reducedRoot;

/** A focus outline as drawn: the ring token read from the sheet where a rule names it. */
function ringOf(sheet: Sheet, value: string): string {
    const ring = valuesOf(sheet, "--chat-focus-ring", rule => rule.media === "")[0] ?? "";
    return normalize(value).replace("var(--chat-focus-ring)", ring);
}

/** Every value the sheet gives one custom property in the rules a condition picks out. */
function valuesOf(sheet: Sheet, property: string, where: (rule: Rule) => boolean): string[] {
    return sheet.rules.filter(where).filter(r => r.declarations.has(property)).map(r => normalize(r.declarations.get(property)!));
}

// #endregion The sheet, parsed

// #region The tokens, as data

/**
 * One token: its light value, its dark value where it differs, the Rock variable it leans on, and
 * for the church color's tokens the name the script sets for each theme. A value written here is
 * what the sheet's declaration must contain, as the value itself or as the fallback behind a variable.
 */
type Token = { name: string, light: string, dark?: string, rock?: string, darkRock?: string, computed?: boolean };

const tokens: Token[] = [
    // The church color and what is drawn from it. The script works these out once per load and
    // sets a light and a dark form of each; the sheet picks one and holds Rock orange's behind it.
    { name: "brand", light: "#FF791D", rock: "color-primary" },
    { name: "brand-fill", light: "#CD4B00", computed: true },
    { name: "on-brand", light: "#FFFFFF", computed: true },
    { name: "brand-ink", light: "#7A3608", dark: "#FFAC73", computed: true },
    { name: "brand-tint", light: "#FDECE0", dark: "#503A35", computed: true },
    { name: "brand-wash", light: "#F9EBE6", dark: "#2F1C12", computed: true },
    { name: "brand-ring", light: "rgba(255,121,29,.32)", computed: true },
    { name: "own-hairline", light: "transparent", dark: "rgba(255,121,29,.24)", computed: true },
    { name: "flash", light: "rgba(255,121,29,.12)", dark: "rgba(255,121,29,.20)", computed: true },

    // Surfaces, text and lines.
    { name: "surface", light: "#fdfdfd", dark: "#0D1117", rock: "color-interface-softest" },
    { name: "sidebar", light: "#F8F8FC", dark: "#0a0c10", rock: "color-interface-softer" },
    { name: "raised", light: "#ffffff", dark: "#161B22" },
    { name: "bubble", light: "#F0F0F5", dark: "#1A1F27" },
    { name: "text", light: "#0D1117", dark: "#F8F8FC", rock: "color-interface-stronger" },
    { name: "text-2", light: "#3D444D", dark: "#D9D9E3", rock: "color-interface-strong" },
    { name: "muted", light: "#66667E", dark: "#9C9CB6" },
    { name: "icon", light: "#7A7A94", dark: "#8B8BA7", darkRock: "color-interface-medium" },
    { name: "line", light: "#E4E4EC", dark: "#22272F" },
    { name: "line-strong", light: "#D9D9E3", dark: "#30363D", rock: "color-interface-soft" },
    // A segmented control's chosen option: raised off its track in light, a step lighter than it in dark.
    { name: "tab-pill", light: "var(--chat-raised)", dark: "var(--chat-line-strong)" },
    // A typed quote's bar: translucent, as code's fill is, so it reads on the neutral bubble, the
    // church's tint bubble and Community's surface alike, where line-strong vanished on a tint.
    { name: "quote-bar", light: "rgba(13,17,23,.24)", dark: "rgba(248,248,252,.28)" },
    { name: "hover", light: "rgba(13,17,23,.045)", dark: "rgba(248,248,252,.05)" },
    { name: "press", light: "rgba(13,17,23,.08)", dark: "rgba(248,248,252,.09)" },
    { name: "tip-bg", light: "#1B2029", dark: "#F8F8FC" },
    { name: "tip-fg", light: "#F8F8FC", dark: "#0D1117" },
    { name: "scrim", light: "rgba(13,17,23,.38)", dark: "rgba(0,0,0,.55)" },
    // Over a photo or GIF, the same in either theme, since what is under it is the media's own;
    // dark enough that white words on it read 4.5 to 1 over a white picture.
    { name: "media-scrim", light: "rgba(13,17,23,.66)" },
    { name: "media-fg", light: "#FFFFFF" },
    // What a photo stands on where it fills a phone's screen.
    { name: "media-ground", light: "#0D1117" },

    // Status colors. The soft fills are written out, since the browsers Rock supports cannot mix them.
    { name: "danger", light: "#D70015", rock: "base-danger" },
    { name: "danger-ink", light: "#B8000F", dark: "#FF7A85" },
    { name: "danger-soft", light: "#FAE9EA", dark: "#310E17" },
    { name: "warning", light: "#E58600", rock: "base-warning" },
    { name: "warning-ink", light: "#9A5A00", dark: "#FFB547" },
    { name: "warning-soft", light: "#FAEFDF", dark: "#302413" },
    { name: "info", light: "#005DD7", rock: "base-info" },
    { name: "info-ink", light: "#0049A8", dark: "#7DB3FF" },
    { name: "info-soft", light: "#E6EFFA", dark: "#0A203D" },
    { name: "success", light: "#01A11E", rock: "base-success" },
    // A face's online status: a fixed value per theme, never Rock's own, so a church's theme cannot
    // turn Online into its brand green or Busy into a pale red.
    { name: "presence-online", light: "#008A1A", dark: "#01A11E" },
    { name: "presence-away", light: "#A86400", dark: "#C27400" },
    { name: "presence-busy", light: "#D70015", dark: "#F0303F" },
    // A row that names the reader and the ring on its chip name the church's tint and line, in
    // every theme; "draws a mention's wash and ring from the church color" holds them, and the
    // reader's own chip has no fill of its own.

    // An initials avatar's saturation and lightness; the hue is the person's own.
    { name: "av-sat", light: "70%", dark: "28%" },
    { name: "av-l", light: "90%", dark: "23%" },
    { name: "av-tsat", light: "42%", dark: "75%" },
    { name: "av-tl", light: "31%", dark: "82%" },
    // A channel's letter tile: the same hue rule on a slightly more saturated tint, so a square
    // reads as a channel beside the round faces.
    { name: "tile-sat", light: "62%", dark: "32%" },
    { name: "tile-l", light: "88%", dark: "24%" },
    { name: "tile-tsat", light: "45%", dark: "70%" },
    { name: "tile-tl", light: "30%", dark: "80%" },

    // Corner roles, on Rock's own steps.
    { name: "r-inline", light: "4px", rock: "rounded-xsmall" },
    { name: "r-inset", light: "6px", rock: "rounded-small" },
    { name: "r-control", light: "8px", rock: "rounded-medium" },
    { name: "r-field", light: "12px", rock: "rounded-large" },
    { name: "r-surface", light: "12px", rock: "rounded-large" },
    { name: "r-full", light: "9999px", rock: "rounded-full" },

    // Type.
    { name: "font", light: "\"Segoe UI\", -apple-system, BlinkMacSystemFont, Helvetica, Arial, sans-serif", rock: "font-family-body" },

    // Shadows.
    {
        name: "shadow-card",
        light: "0 0 2px rgba(145,158,171,.2), 0 12px 24px -4px rgba(145,158,171,.12)",
        dark: "0 0 0 1px rgba(255,255,255,.04), 0 12px 24px -4px rgba(0,0,0,.5)",
        rock: "box-shadow"
    },
    {
        name: "shadow-pop",
        light: "0 0 0 1px rgba(13,17,23,.06), 0 4px 8px rgba(13,17,23,.04), 0 16px 36px -8px rgba(30,36,52,.24)",
        dark: "0 0 0 1px rgba(255,255,255,.08), 0 16px 40px -8px rgba(0,0,0,.7)"
    },

    // Motion.
    { name: "ease-in", light: "cubic-bezier(.1,.9,.2,1)" },
    { name: "ease-out", light: "cubic-bezier(.4,0,1,1)" },
    { name: "ease-state", light: "cubic-bezier(.42,0,.58,1)" },
    { name: "ease-spring", light: "cubic-bezier(.3,1.45,.55,1)" },
    { name: "t-fast", light: "120ms" },
    { name: "t-base", light: "180ms" },
    { name: "t-msg", light: "260ms" },
    { name: "t-panel", light: "300ms" },
    { name: "rise", light: "8px" },
    { name: "pop-scale", light: ".96" },
    { name: "spring-from", light: ".55" }
];

/** What reduced motion changes: no lift, no scale, no slide, and shorter entrances. */
const reducedMotion: Array<[string, string]> = [
    ["rise", "0px"],
    ["pop-scale", "1"],
    ["spring-from", "1"],
    ["t-msg", "140ms"],
    ["t-panel", "160ms"]
];

/**
 * The values the design writes once in a component's place: radii, small shadows, and every
 * duration in its motion table. A component may hold none of them, so each is named in the sheet.
 * A reduced value is what the sheet sets when reduced motion is asked for: 0ms where the design
 * says the motion is skipped or a stagger drops away.
 */
type Named = { name: string, value: string, reduced?: string };

const namedLiterals: Named[] = [
    // Corner roles Rock has no step for, and the bubble's own corners.
    { name: "r-row", value: "10px" },
    { name: "r-bubble", value: "20px" },
    { name: "r-tail", value: "6px" },
    { name: "r-quote", value: "16px" },

    // The type scale, and emoji at their own sizes.
    { name: "fs-badge", value: "11px" },
    { name: "fs-small", value: "12px" },
    { name: "fs-ui", value: "13px" },
    { name: "fs-body", value: "14.5px" },
    { name: "fs-title", value: "16px" },
    { name: "emoji-sm", value: "16px" },
    { name: "emoji-md", value: "22px" },
    { name: "emoji-lg", value: "28px" },
    { name: "emoji-jumbo", value: "40px" },
    { name: "emoji-chip", value: "15px" },
    { name: "emoji-tool", value: "17px" },
    { name: "emoji-tray", value: "24px" },

    // Layers, lowest first.
    { name: "z-raised", value: "2" },
    { name: "z-sticky", value: "3" },
    { name: "z-chooser", value: "4" },
    { name: "z-veil", value: "5" },
    { name: "z-bar", value: "6" },
    { name: "z-view", value: "7" },
    { name: "z-panel", value: "8" },
    { name: "z-notice", value: "50" },
    { name: "z-modal", value: "60" },
    { name: "z-scrim", value: "70" },
    { name: "z-sheet", value: "71" },
    { name: "z-popover", value: "1050" },
    { name: "z-tip", value: "1060" },

    // Motion distances and the times reduced motion shortens, each to nothing or a quick fade.
    { name: "rise-sm", value: "4px", reduced: "0px" },
    { name: "rise-sheet", value: "100%", reduced: "0%" },
    { name: "ring-from", value: "11px", reduced: "0px" },
    { name: "nudge", value: "1px", reduced: "0px" },
    { name: "glyph-grow", value: "1.15", reduced: "1" },
    { name: "press-deep", value: ".92", reduced: "1" },
    { name: "press-shallow", value: ".99", reduced: "1" },
    { name: "roll-from", value: "70%", reduced: "0%" },
    { name: "d-spring", value: "var(--chat-t-base)", reduced: "var(--chat-t-fast)" },
    { name: "d-sheet-out", value: "var(--chat-t-base)", reduced: "var(--chat-t-fast)" },
    { name: "d-progress", value: "var(--chat-t-fast)", reduced: "0ms" },
    { name: "d-img-in", value: "260ms", reduced: "140ms" },
    { name: "d-reveal", value: "240ms", reduced: "140ms" },

    // Small shadows.
    { name: "shadow-day", value: "0 2px 10px -4px rgba(13,17,23,.18)" },
    { name: "shadow-strip", value: "0 6px 12px -10px rgba(13,17,23,.25)" },
    { name: "shadow-composer", value: "0 1px 2px rgba(13,17,23,.04)" },
    { name: "shadow-knob", value: "0 1px 2px rgba(13,17,23,.25)" },
    { name: "shadow-thumb", value: "0 0 0 1px var(--chat-line), 0 1px 2px rgba(13,17,23,.08)" },

    // Durations.
    { name: "d-flash", value: "2.2s" },
    // A mention arriving live greets the reader with the ring, shorter than a jump's.
    { name: "d-greet", value: "1.2s" },
    { name: "d-ring-in", value: "320ms" },
    { name: "d-ring-wait", value: "140ms", reduced: "0ms" },
    { name: "d-move", value: "220ms", reduced: "0ms" },
    { name: "d-roll", value: "220ms" },
    { name: "d-tools-show", value: "90ms" },
    { name: "d-tools-move", value: "140ms", reduced: "0ms" },
    { name: "d-tools-hide", value: "80ms" },
    { name: "d-hover-rest", value: "150ms" },
    { name: "d-hover-grace", value: "220ms" },
    { name: "d-glyph", value: "140ms" },
    { name: "d-glyph-press", value: "60ms" },
    { name: "d-dialog-in", value: "240ms" },
    { name: "d-toast-in", value: "240ms" },
    { name: "d-toast-out", value: "160ms" },
    { name: "d-toast-life", value: "2.6s" },
    { name: "d-view", value: "220ms", reduced: "0ms" },
    { name: "d-tab-thumb", value: "240ms", reduced: "0ms" },
    { name: "d-stagger", value: "26ms", reduced: "0ms" },
    { name: "d-cascade", value: "180ms", reduced: "0ms" },
    // One panel giving way to the next: a fade, kept under reduced motion as every short fade is.
    { name: "d-swap", value: "180ms" },
    // The frame's columns, which the narrow fold reads too.
    { name: "w-side", value: "296px" },
    { name: "w-panel", value: "392px" },
    { name: "w-main-min", value: "480px" },
    // The conversation's least width beside the sidebar alone, below which the frame shows one pane.
    { name: "w-conversation-min", value: "364px" },
    { name: "d-row-collapse", value: "200ms", reduced: "0ms" },
    { name: "d-sent-hold", value: "2.2s" },
    { name: "d-read-fade", value: "400ms" },
    { name: "d-pulse", value: "1.2s" },
    { name: "d-spin", value: ".7s" },
    { name: "d-refresh-spin", value: ".8s" },
    { name: "d-skeleton", value: "1.6s" },
    { name: "d-tip-delay", value: "500ms" },
    { name: "d-tip-delay-rx", value: "350ms" },

    // The typing dots' strength between bobs; with no bob to wait for, they stand at full strength.
    { name: "bob-dim", value: ".45", reduced: "1" }
];

// #endregion The tokens, as data

describe("the chat token sheet", () => {
    let sheet: Sheet;

    beforeAll(() => {
        sheet = readSheet();
    });

    // A stylesheet reaches the page only when the block links it, so the link is what proves the
    // tokens reach every chat component. The fingerprint makes a browser fetch a changed sheet.
    test("is linked by the Chat block, fingerprinted", () => {
        const block = readFileSync(blockPath, "utf8");

        expect(block).toMatch(/AddCssLink\(\s*RequestContext\.ResolveRockUrl\(\s*"~\/Styles\/Blocks\/Communication\/Chat\/chat\.css"\s*\),\s*true\s*\)/);
    });

    test.each(tokens.map(t => [t.name, t] as const))("declares --chat-%s with its light value", (_name, token) => {
        const values = valuesOf(sheet, `--chat-${token.name}`, isLight);

        expect(values.length).toBeGreaterThan(0);
        expect(values.some(v => v.includes(normalize(token.light)))).toBe(true);
        if (token.rock) {
            expect(values.some(v => v.includes(`var(--${token.rock},`))).toBe(true);
        }
        if (token.computed) {
            expect(values.some(v => v.includes(`var(--chat-${token.name}-light,`))).toBe(true);
        }
    });

    const themed = tokens.filter(t => t.dark !== undefined);

    test.each(themed.map(t => [t.name, t] as const))("gives --chat-%s its dark value when the theme attribute is dark", (_name, token) => {
        const values = valuesOf(sheet, `--chat-${token.name}`, isDarkExplicit);

        expect(values.some(v => v.includes(normalize(token.dark!)))).toBe(true);
        if (token.darkRock) {
            expect(values.some(v => v.includes(`var(--${token.darkRock},`))).toBe(true);
        }
        if (token.computed) {
            expect(values.some(v => v.includes(`var(--chat-${token.name}-dark,`))).toBe(true);
        }
    });

    test.each(themed.map(t => [t.name, t] as const))("gives --chat-%s its dark value when the system asks for dark and the page follows it", (_name, token) => {
        for (const condition of [isDarkUnthemed, isDarkFollowingSystem]) {
            const values = valuesOf(sheet, `--chat-${token.name}`, condition);

            expect(values.some(v => v.includes(normalize(token.dark!)))).toBe(true);
            if (token.computed) {
                expect(values.some(v => v.includes(`var(--chat-${token.name}-dark,`))).toBe(true);
            }
        }
    });

    // The brand tokens are set per theme as `-light` and `-dark`; a token the dark blocks do not
    // map keeps reading its light twin, however the dark value was worked out.
    const darkBrandTokens = Object.keys(brandTokens("#0A2A5E").dark);

    test.each([["dark theme", isDarkExplicit], ["system dark, no theme", isDarkUnthemed], ["system dark, following the system", isDarkFollowingSystem]] as const)(
        "reads every brand token from its dark twin under %s", (_label, condition) => {
            for (const name of darkBrandTokens) {
                const values = valuesOf(sheet, `--chat-${name}`, condition);

                expect(`${name}: ${values.join(" | ")}`).toContain(`var(--chat-${name}-dark,`);
            }
        });

    test.each(reducedMotion)("sets --chat-%s to %s when reduced motion is asked for", (name, value) => {
        const values = valuesOf(sheet, `--chat-${name}`, isReducedMotion);

        expect(values).toContain(normalize(value));
    });

    // A loop that only decorates (the typing dots, the connection sweep, a skeleton, a live dot) is
    // stopped under reduced motion, not redrawn still: a loop drawn still keeps running on every frame
    // for nothing, and a part reading its animation sees one playing. Each plays through the loop
    // stop, which only reduced motion sets, so one line in the sheet stops them all; a part's scoped
    // rule outranks the sheet's, so a selector there could not. A busy spinner keeps turning.
    test("stops every decorative loop under reduced motion by the one loop stop, and keeps a busy spinner turning", () => {
        const chat = resolve(__dirname, "../../../../../src/Communication/Chat");
        const filesUnder = (dir: string): string[] => readdirSync(dir, { withFileTypes: true })
            .flatMap(entry => entry.isDirectory() ? filesUnder(resolve(dir, entry.name)) : [resolve(dir, entry.name)]);
        const loops = [sheetPath, ...filesUnder(chat).filter(path => path.endsWith(".obs"))].flatMap(path => readSheet(path).rules
            .filter(rule => rule.media === "" && /\binfinite\b/.test(rule.declarations.get("animation") ?? ""))
            .map(rule => ({ at: `${basename(path)} ${rule.selector}`, animation: normalize(rule.declarations.get("animation")!) })));
        const decorative = loops.filter(loop => !loop.animation.startsWith("chat-spin"));
        const played = new Set(decorative.map(loop => /^var\(--chat-loop-stop,([\w-]+)\)/.exec(loop.animation)?.[1] ?? loop.animation));

        expect(loops.some(loop => loop.animation.startsWith("chat-spin"))).toBe(true);
        expect(decorative.length).toBeGreaterThan(0);
        expect(decorative.filter(loop => !loop.animation.startsWith("var(--chat-loop-stop,")).map(loop => loop.at)).toEqual([]);
        expect(valuesOf(sheet, "--chat-loop-stop", isReducedMotion)).toEqual(["none"]);
        expect(valuesOf(sheet, "--chat-loop-stop", rule => !isReducedMotion(rule))).toEqual([]);
        for (const name of played) {
            expect(`${name}: ${sheet.keyframes.filter(keyframes => keyframes === name).length}`).toBe(`${name}: 1`);
        }
    });

    // Reduced motion has one answer, the person's choice where they made one, else the computer's,
    // which every chat root carries as data-motion. A query in the sheet would read the computer
    // alone, so Off could not move a chat the computer stills, nor On still one it moves. A slide,
    // which moves and nothing else, plays through its stop, set only on a reduced root, to its fade;
    // a keyframes rule cannot be chosen by an attribute, so none is redrawn.
    test("answers reduced motion by the root's data-motion alone, and a slide becomes its fade through its stop", () => {
        const source = readFileSync(sheetPath, "utf8");
        const shell = resolve(__dirname, "../../../../../src/Communication/Chat/ChatShell");

        expect(source).not.toMatch(/prefers-reduced-motion/);
        expect(sheet.keyframes.filter(name => name === "chat-slide-in" || name === "chat-slide-out")).toEqual(["chat-slide-in", "chat-slide-out"]);
        expect(valuesOf(sheet, "--chat-slide-in-stop", isReducedMotion)).toEqual(["chat-fade-in"]);
        expect(valuesOf(sheet, "--chat-slide-out-stop", isReducedMotion)).toEqual(["chat-fade-out"]);
        expect(valuesOf(sheet, "--chat-slide-in-stop", rule => !isReducedMotion(rule))).toEqual([]);
        for (const part of ["ui/sheet.partial.obs", "ui/dialog.partial.obs", "components/actionBar.partial.obs"]) {
            const text = readFileSync(resolve(shell, part), "utf8");
            expect(`${part}: ${/animation:\s*chat-slide-(in|out)\b/.test(text)}`).toBe(`${part}: false`);
            expect(`${part}: ${/var\(--chat-slide-(in|out)-stop, chat-slide-\1\)/.test(text)}`).toBe(`${part}: true`);
        }
    });

    test("leaves the shared durations alone under reduced motion, since hovers and fades still help", () => {
        expect(valuesOf(sheet, "--chat-t-fast", isReducedMotion).every(v => v === "120ms")).toBe(true);
        expect(valuesOf(sheet, "--chat-t-base", isReducedMotion).every(v => v === "180ms")).toBe(true);
    });

    test("outlines a focused control 2px in brand ink at a 2px offset, which reads on white for any church color", () => {
        const focus = sheet.rules.filter(r => r.selector.includes(".chat-shell") && r.selector.includes(":focus-visible") && r.declarations.has("outline"));

        expect(focus.length).toBeGreaterThan(0);
        const outline = ringOf(sheet, focus[0].declarations.get("outline")!);
        expect(outline).toContain("2px");
        expect(outline).toContain("solid");
        expect(outline).toContain("var(--chat-brand-ink");
        expect(normalize(focus[0].declarations.get("outline-offset") ?? "")).toBe("2px");
    });

    test("outlines focus on :focus too, for the oldest Safari Rock supports, which has no :focus-visible", () => {
        // Safari before 15.4 ignores a rule it cannot read, so the outline on :focus-visible alone
        // never shows there. Browsers that can tell a keyboard focus apart take the outline back
        // from a focus a click made.
        const onFocus = sheet.rules.find(r => r.media === "" && r.selector.includes(".chat-shell") && /:focus(?![-\w])/.test(r.selector)
            && !r.selector.includes(":not(") && r.declarations.has("outline"));
        const takenBack = sheet.rules.find(r => r.media.includes("@supportsselector(:focus-visible)") && r.selector.includes(".chat-shell")
            && r.selector.includes(":focus:not(:focus-visible)"));

        expect(ringOf(sheet, onFocus?.declarations.get("outline") ?? "")).toContain("var(--chat-brand-ink");
        expect(normalize(onFocus?.declarations.get("outline-offset") ?? "")).toBe("2px");
        expect(normalize(takenBack?.declarations.get("outline") ?? "")).toMatch(/^(none|0)$/);
    });

    test("resets box sizing under the chat's root, so Rock's Bootstrap cannot change how a box measures", () => {
        const reset = sheet.rules.filter(r => r.selector.includes(".chat-shell") && normalize(r.declarations.get("box-sizing") ?? "") === "border-box");

        expect(reset.length).toBeGreaterThan(0);
    });

    test("names every animation with the chat prefix, since Rock's own global animation names would otherwise apply", () => {
        expect(sheet.keyframes.length).toBeGreaterThan(0);
        for (const name of sheet.keyframes) {
            expect(name).toMatch(/^chat-/);
        }
    });

    test("styles nothing outside the chat: every rule that sets a real property sits under a chat class", () => {
        // A rule that only declares tokens may sit on the page's root, where a theme condition reads;
        // anything else in an unscoped sheet would restyle Rock's own page.
        const leaking = sheet.rules
            .filter(r => [...r.declarations.keys()].some(property => !property.startsWith("--")))
            .flatMap(r => splitTopLevel(r.selector, ","))
            .filter(part => !part.includes(".chat-"));

        expect(leaking).toEqual([]);
    });
    test.each(namedLiterals.map(n => [n.name, n.value, n] as const))("names --chat-%s as %s, so no component writes it", (_name, _value, named) => {
        const values = valuesOf(sheet, `--chat-${named.name}`, isLight);

        expect(values).toContain(normalize(named.value));
    });

    test.each(namedLiterals.filter(n => n.reduced !== undefined).map(n => [n.name, n.reduced!] as const))("sets --chat-%s to %s when reduced motion is asked for", (name, value) => {
        expect(valuesOf(sheet, `--chat-${name}`, isReducedMotion)).toContain(normalize(value));
    });

    // A text badge (a count, a tag such as Leader) has square-ish corners, the inset corner's 6px,
    // rather than the round family's full pill; one token so every badge changes together.
    test("names the badge corner as the inset corner, 6px", () => {
        expect(valuesOf(sheet, "--chat-r-badge", isLight)).toEqual([normalize("var(--chat-r-inset)")]);
        expect(valuesOf(sheet, "--chat-r-inset", isLight).some(v => v.includes("6px"))).toBe(true);
    });

    // The words that reached the reader, her name, an @all and her highlight words, are one mark:
    // everyone's chip in a stronger tint of the church's color. One rule draws all three, nothing
    // tints the row they stand in, and a point given with the name stands in the same pill, with no
    // box of its own.
    test("draws every word that reached the reader by one rule, in the stronger tint", () => {
        for (const selector of [".chat-mn.is-reached", ".chat-hl.is-reached"]) {
            const rules = sheet.rules.filter(r => splitTopLevel(r.selector, ",").map(s => s.trim()).includes(selector) && r.declarations.has("background"));
            expect(rules).toHaveLength(1);
            expect(normalize(rules[0].declarations.get("background")!)).toBe(normalize("var(--chat-mn-bg-reached)"));
            expect(rules[0].declarations.has("color")).toBe(false);
            expect(normalize(rules[0].declarations.get("box-shadow")!)).toBe("none");
        }
        expect(sheet.rules.filter(r => r.selector.includes("is-reached") && r.selector.includes("point")).map(r => r.selector)).toEqual([]);
        expect(readFileSync(sheetPath, "utf8")).not.toMatch(/--chat-(row-mention|mention-ring|mn-ring|mn-me-bg)/);
    });

    // A channel's row pads its content the same above and below, so a hover covers equal air on
    // both sides; the space between two people is outside the rows, where no hover reaches. The
    // channel's rhythm is the tight one it always had: 4px
    // between one person's messages and 8px between two people's.

    test("names a channel row's equal padding, 2px, and the space between people, 4px", () => {
        expect(valuesOf(sheet, "--chat-cm-row-pad", isLight)).toEqual(["2px"]);
        expect(valuesOf(sheet, "--chat-cm-person-gap", isLight)).toEqual(["4px"]);
    });

    // A photo settles in over 260ms, long enough that its blurred preview reads as the same
    // picture coming into focus rather than a swap.
    test("names a photo's settling time, 260ms", () => {
        expect(valuesOf(sheet, "--chat-d-img-in", isLight)).toEqual(["260ms"]);
    });

    // The church's profile template is markup the panel did not render, so its own scoped rules
    // cannot reach it; the token sheet draws it in the panel's type, its links in the church's ink.
    test("draws a profile template's paragraphs, lists, headings, bold, links and pictures in the panel's type", () => {
        const sheetText = readFileSync(sheetPath, "utf8");
        const ruleText = (selector: string): string => normalize(new RegExp(`${selector.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")}\\s*\\{([^}]*)\\}`).exec(sheetText)?.[1] ?? "");
        expect(ruleText(".chat-pp-lava > * + :is(p, ul, ol)")).toContain(normalize("margin-top: 6px"));
        expect(ruleText(".chat-pp-lava > * + :is(h1, h2, h3, h4, h5, h6)")).toContain(normalize("margin-top: 16px"));
        expect(ruleText(".chat-pp-lava :is(ul, ol)")).toContain(normalize("padding-left: 18px"));
        // A list led by icons is drawn as the panel's own rows, its icon in a column of its own.
        expect(ruleText(".chat-pp-lava ul:has(> li > i:first-child:empty)")).toContain(normalize("list-style: none"));
        expect(ruleText(".chat-pp-lava li > i:first-child:empty")).toContain(normalize("color: var(--chat-icon)"));
        // A heading is drawn as the panel's section headings are.
        expect(ruleText(".chat-pp-lava :is(h1, h2, h3, h4, h5, h6)")).toContain(normalize("font-size: var(--chat-fs-small)"));
        expect(ruleText(".chat-pp-lava :is(h1, h2, h3, h4, h5, h6)")).toContain(normalize("color: var(--chat-muted)"));
        expect(ruleText(".chat-pp-lava :is(b, strong)")).toContain(normalize("color: var(--chat-text)"));
        expect(ruleText(".chat-pp-lava a")).toContain(normalize("color: var(--chat-brand-ink)"));
        expect(ruleText(".chat-pp-lava img")).toContain(normalize("max-width: 100%"));
    });

    test("follows the system into dark only on a Rock theme that has a dark mode", () => {
        // Rock's older themes set no theme attribute and have no dark mode, so a page on one of them
        // matches "no theme attribute" while staying light. The block marks its root when it finds
        // the newer theme's variables, and the system's dark is read only under that mark.
        const systemDark = sheet.rules.filter(r => r.media.includes("prefers-color-scheme:dark") && [...r.declarations.keys()].some(p => p.startsWith("--chat-")));
        const unmarked = systemDark.flatMap(r => splitTopLevel(r.selector, ",")).filter(part => !/\[data-rock-theme=["']?v2["']?\]/.test(part));

        expect(systemDark.length).toBeGreaterThan(0);
        expect(unmarked).toEqual([]);
    });

    test("turns dark whenever the theme attribute says dark, whatever theme the page uses", () => {
        // A page that sets the attribute has asked for dark outright, so the mark is not needed.
        const explicit = sheet.rules.filter(isDarkExplicit).flatMap(r => splitTopLevel(r.selector, ",")).filter(part => /\[theme=["']?dark["']?\]/.test(part));

        expect(explicit.some(part => !part.includes("data-rock-theme"))).toBe(true);
    });
});

// The online status badge's three colours. Each is one fixed value per theme, never leaning on
// Rock's success or danger variables, which a church's theme may set to anything. A badge sits in
// a ring of whatever its face sits on, so each colour must read at 3 to 1, as a graphic, against
// every fill that ring takes: the surfaces, the hover over each, and the current row's wash for
// any church colour. The flash and the press are moments, not fills a badge rests on, and are left
// out.
describe("the online status colours", () => {
    let sheet: Sheet;

    beforeAll(() => {
        sheet = readSheet();
    });

    type Rgb = [number, number, number];

    const presence = ["presence-online", "presence-away", "presence-busy"];

    /** Ten church colours across the wheel and its extremes, Rock orange among them. */
    const churches = ["#FF791D", "#0A2A5E", "#1D4ED8", "#1B5E20", "#6B21A8", "#C62828", "#00897B", "#111111", "#D4A017", "#84CC16"];

    /** The value a token sheet declaration holds: its own color, or the color behind a Rock variable. */
    function colorOf(value: string): { rgb: Rgb, alpha: number } {
        const rgba = /rgba?\((\d+),(\d+),(\d+)(?:,([\d.]+))?\)/.exec(value);
        if (rgba) {
            return { rgb: [Number(rgba[1]), Number(rgba[2]), Number(rgba[3])], alpha: rgba[4] === undefined ? 1 : Number(rgba[4]) };
        }
        const hex = /#([0-9a-f]{6})(?![0-9a-f])/i.exec(value)!;
        return { rgb: [0, 2, 4].map(at => parseInt(hex[1].slice(at, at + 2), 16)) as Rgb, alpha: 1 };
    }

    function tokenColor(name: string, where: (rule: Rule) => boolean): { rgb: Rgb, alpha: number } {
        const [value] = valuesOf(sheet, `--chat-${name}`, where);
        return colorOf(value);
    }

    /** A translucent fill over the color under it, as the browser draws it. */
    function over(top: { rgb: Rgb, alpha: number }, under: Rgb): Rgb {
        return top.rgb.map((channel, index) => channel * top.alpha + under[index] * (1 - top.alpha)) as Rgb;
    }

    function contrast(a: Rgb, b: Rgb): number {
        const luminance = (rgb: Rgb): number => {
            const [r, g, bl] = rgb.map(channel => {
                const c = channel / 255;
                return c <= 0.03928 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4);
            });
            return 0.2126 * r + 0.7152 * g + 0.0722 * bl;
        };
        const [high, low] = [luminance(a), luminance(b)].sort((x, y) => y - x);
        return (high + 0.05) / (low + 0.05);
    }

    test.each(presence)("--chat-%s is a fixed value of its own in each theme, never a Rock variable", name => {
        const values = [isLight, isDarkExplicit, isDarkUnthemed, isDarkFollowingSystem].map(where => valuesOf(sheet, `--chat-${name}`, where));

        for (const found of values) {
            expect(found).toHaveLength(1);
            expect(found[0]).toMatch(/^#[0-9a-f]{6}$/);
        }
        expect(values[0][0]).not.toBe(values[1][0]);
        expect(values[1][0]).toBe(values[2][0]);
        expect(values[1][0]).toBe(values[3][0]);
    });

    test.each([["light", isLight, "light"], ["dark", isDarkExplicit, "dark"]] as const)("each reads 3 to 1 against every fill its ring takes in %s", (_label, where, theme) => {
        const hover = tokenColor("hover", where);
        const surfaces = ["surface", "sidebar", "raised"].map(name => ({ name, rgb: tokenColor(name, where).rgb }));
        const fills = [
            ...surfaces,
            ...surfaces.map(surface => ({ name: `hover on ${surface.name}`, rgb: over(hover, surface.rgb) })),
            ...churches.map(church => ({ name: `the current row's wash, ${church}`, rgb: colorOf(brandTokens(church)[theme]["brand-wash"]).rgb }))
        ];

        for (const name of presence) {
            const badge = tokenColor(name, where).rgb;
            const failing = fills.filter(fill => contrast(badge, fill.rgb) < 3).map(fill => `${name} on ${fill.name}`);

            expect(failing).toEqual([]);
        }
    });

    test.each([["light", isLight], ["dark", isDarkExplicit]] as const)("the glyph reads 3 to 1 on each disc in %s, in the colour the badge draws it", (_label, where) => {
        // the token the badge itself names, so a change of the badge's colour is checked as well as of the token
        const badge = readSheet(badgePath).rules.find(rule => rule.selector.trim() === ".chat-status")!;
        const glyph = /var\(--chat-([\w-]+)\)/.exec(badge.declarations.get("color") ?? "")![1];
        // a token the dark theme does not set again keeps its light value there
        const glyphRgb = (valuesOf(sheet, `--chat-${glyph}`, where).length ? tokenColor(glyph, where) : tokenColor(glyph, isLight)).rgb;

        const failing = presence.filter(name => contrast(glyphRgb, tokenColor(name, where).rgb) < 3);

        expect(failing).toEqual([]);
    });
});

// The components' own style blocks, read as text: what jsdom cannot lay out or animate is checked
// as the rules that do it.
describe("the components' own styles", () => {
    const components = resolve(__dirname, "../../../../../src/Communication/Chat/ChatShell/components");
    const feedPath = resolve(components, "messageFeed.partial.obs");
    const rowPath = resolve(components, "messageRow.partial.obs");

    /** The row and the looks it draws in, each a file of its own whose name starts with the row's. */
    const rowPaths = readdirSync(components).filter(name => /^messageRow\w*\.partial\.obs$/.test(name)).map(name => resolve(components, name));

    /** The rules of the row's files, read as one sheet. */
    function rowSheet(): Sheet {
        const sheets = rowPaths.map(path => readSheet(path));
        return { styleTags: sheets.flatMap(s => s.styleTags), rules: sheets.flatMap(s => s.rules), keyframes: sheets.flatMap(s => s.keyframes) };
    }

    /** The body of a keyframes block in a component, by its name. */
    function keyframesBody(path: string, name: string): string | null {
        const source = readFileSync(path, "utf8");
        const start = source.search(new RegExp(`@keyframes\\s+${name}\\s*\\{`));
        if (start < 0) {
            return null;
        }

        let depth = 0;
        for (let i = source.indexOf("{", start); i < source.length; i++) {
            depth += source[i] === "{" ? 1 : source[i] === "}" ? -1 : 0;
            if (depth === 0) {
                return source.slice(start, i + 1);
            }
        }

        return null;
    }

    /** Each selector of a rule on its own, its spacing collapsed, beside the rule it came from. */
    function selectorsOf(sheet: Sheet): { selector: string, rule: Rule }[] {
        return sheet.rules.flatMap(rule => splitTopLevel(rule.selector, ",").map(selector => ({ selector: selector.replace(/\s+/g, " "), rule })));
    }

    // A badge that crossfaded once still fades out at its row's end: a scoped rule with more classes
    // wins the transition outright, so every one set on the badge itself must carry the fade.
    test("every transition on the status badge itself carries its opacity, so a badge that has changed still fades in and out", () => {
        const onBadge = selectorsOf(readSheet(badgePath))
            .filter(({ selector, rule }) => rule.declarations.has("transition") && /\.chat-status(?![\w-])[^\s>+~]*$/.test(selector));

        expect(onBadge.length).toBeGreaterThan(0);
        expect(onBadge.filter(({ rule }) => !/(^|,)\s*opacity\s/.test(rule.declarations.get("transition")!)).map(({ selector }) => selector)).toEqual([]);
    });

    // A message arriving, the person's own or anyone's, rides the stack's glide as it fades in, so
    // no row grows from a corner of its own: nothing a look sets can slide its text sideways.
    test("no message rises or grows from a corner of its own in either look", () => {
        const rising = selectorsOf(readSheet(rowPath)).filter(({ selector, rule }) => selector.includes(".is-arriving") || rule.declarations.has("transform-origin"));

        expect(rising).toEqual([]);
    });

    // A send shows at reduced strength while it is on its way and eases to full as it settles,
    // rather than snapping, in the bubble and in Community's text alike.
    test.each([".chat-bubble", ".chat-cm-text"])("%s eases its strength as a send settles", selector => {
        const rule = selectorsOf(rowSheet()).find(s => s.rule.media === "" && s.selector === selector)?.rule;
        const transitions = splitTopLevel(rule?.declarations.get("transition") ?? "", ",").map(normalize);

        expect(transitions).toContain(normalize("opacity var(--chat-t-base) var(--chat-ease-state)"));
    });

    // A scoped sheet renames the keyframes it defines and only its own references to them, so an
    // animation a row's file names that neither it nor the token sheet defines runs nothing. No
    // test renderer and no still screenshot sees that: a jump's ring whose fade is lost stays on its
    // message for good. The row's own file plays none; the ring it shares with both looks is the sheet's.
    test.each([...rowPaths.filter(path => !path.endsWith("messageRow.partial.obs")), sheetPath].map(path => [basename(path), path]))("every animation %s names resolves to keyframes it or the token sheet holds", (_name, path) => {
        const own = readSheet(path);
        const known = new Set([...own.keyframes, ...readSheet().keyframes]);
        const keywords = /^(none|both|forwards|backwards|infinite|alternate|alternate-reverse|reverse|normal|running|paused|linear|ease|ease-in|ease-out|ease-in-out|step-start|step-end|initial|inherit|unset)$/;
        const names = own.rules.flatMap(rule => ["animation", "animation-name"].map(property => rule.declarations.get(property) ?? ""))
            .flatMap(value => splitTopLevel(value, ","))
            .flatMap(single => single.split(/\s+(?![^(]*\))/))
            .filter(token => /^-?[a-z_][\w-]*$/i.test(token) && !keywords.test(token));

        expect(names.length).toBeGreaterThan(0);
        expect(names.filter(name => !known.has(name))).toEqual([]);
    });

    // Browse channels is marked a phone's itself, around the feed of the channel it previews.
    test.each([
        ["a channel's feed, in Browse channels too", "is-community", []],
        ["a direct message's feed", "", ["0 12px 0 44px"]]
    ])("on a phone, %s sets the person's own messages in only as its own look does", (_where, look, insets) => {
        const page = document.createElement("div");
        page.className = "chat-fd is-phone";
        page.innerHTML = `<div class="chat-feed-frame is-phone ${look}"><div class="chat-grp is-own"></div></div>`;
        const own = page.querySelector(".chat-grp")!;

        const onPhone = selectorsOf(readSheet(feedPath)).filter(({ selector, rule }) => selector.includes(".is-phone") && rule.declarations.has("padding") && own.matches(selector));
        expect(onPhone.map(({ rule }) => rule.declarations.get("padding"))).toEqual(insets);
    });

    // The spacer is an element after the channel's intro, so the intro keeps the top; the feed's
    // spec holds where it stands among the feed's parts.
    test("a short conversation sits at the bottom of the feed, by the composer", () => {
        const feed = readSheet(feedPath);
        const spacer = feed.rules.find(r => r.media === "" && r.selector === ".chat-feed-fill");

        expect(normalize(spacer?.declarations.get("flex") ?? "")).toMatch(/^1/);
    });

    // The channel's intro is centered, and a long description shows two lines and is cut there;
    // the rest stays in the page for a screen reader, and the header and details carry it whole.
    test("the channel intro is centered and cuts its description at two lines", () => {
        const introPath = resolve(components, "channelIntro.partial.obs");

        expect(declarationOf(introPath, ".chat-intro", "text-align")).toBe("center");
        expect(declarationOf(introPath, ".chat-intro-desc", "-webkit-line-clamp")).toBe("2");
        expect(declarationOf(introPath, ".chat-intro-desc", "line-clamp")).toBe("2");
        expect(declarationOf(introPath, ".chat-intro-desc", "-webkit-box-orient")).toBe("vertical");
        expect(declarationOf(introPath, ".chat-intro-desc", "overflow")).toBe("hidden");
    });

    // The history skeleton is drawn from the first render and leaves the moment the first page is
    // in, with no fade: a skeleton is still, and the page's own entrance is the only motion, so the
    // sheet keeps no leaving or gone state for it.
    test("the history skeleton leaves with no fade", () => {
        expect(readSheet(feedPath).rules.filter(r => r.selector.startsWith(".chat-feed-skeleton.is-"))).toEqual([]);
    });

    // Drawn over the feed, the history skeleton keeps the feed's own bounds: the whole feed box,
    // its rows at the foot, anything taller clipped at the top rather than spilling over the
    // header, and the feed's edge fade.
    test("the history skeleton stays within the feed, at its foot, under the feed's edge fade", () => {
        const feed = readSheet(feedPath);
        const rules = selectorsOf(feed).filter(s => s.rule.media === "" && s.selector === ".chat-feed-skeleton").map(s => s.rule);
        const declared = (name: string): string | undefined => rules.map(r => r.declarations.get(name)).find(v => v !== undefined);
        const mask = (selector: string): string => normalize(selectorsOf(feed).find(s => s.rule.media === "" && s.selector === selector && s.rule.declarations.has("mask-image"))?.rule.declarations.get("mask-image") ?? "");

        expect(declared("position")).toBe("absolute");
        expect(declared("inset")).toBe("0");
        expect(declared("overflow")).toBe("hidden");
        expect(declared("justify-content")).toBe("flex-end");
        expect(mask(".chat-feed-skeleton")).not.toBe("");
        expect(mask(".chat-feed-skeleton")).toBe(mask(".chat-feed"));
    });

    test("the sticky day pill steps to its place under the unread strip rather than animating top", () => {
        const feed = readSheet(feedPath);
        const moving = feed.rules.filter(r => r.selector.includes("chat-day-pill") && /(^|,|\s)top(\s|$)/.test(r.declarations.get("transition") ?? ""));

        expect(moving).toEqual([]);
    });

    /** The transitions a component's rule for a selector declares outside any media query, each normalized. */
    function transitionsOf(path: string, selector: string, media = ""): string[] {
        const rule = selectorsOf(readSheet(path)).find(s => s.rule.media === media && s.selector === selector)?.rule;
        return splitTopLevel(rule?.declarations.get("transition") ?? "", ",").map(normalize);
    }

    /** A declaration a component's rule for a selector makes under a condition, normalized. */
    function declarationOf(path: string, selector: string, property: string, where: (rule: Rule) => boolean = r => r.media === ""): string {
        const rule = selectorsOf(readSheet(path)).find(s => where(s.rule) && s.selector === selector)?.rule;
        return normalize(rule?.declarations.get(property) ?? "");
    }

    // The unread strip and Jump to latest come and go as the design does: the opacity on the
    // state curve, the movement on the entrance curve, both over t-base, and leaving the way they
    // came rather than vanishing. Each is always drawn and switched by its on state, so the same
    // transition runs both ways; it is set out of sight only once its fade has ended.
    test.each([
        ["the unread strip", ".chat-unread-strip", "unread-strip", /chat-strip-in|chat-strip-fade/],
        ["Jump to latest", ".chat-jump", "jump-latest", /chat-jump-in/]
    ])("%s fades and moves in and out, rather than appearing and vanishing", (_name, selector, testId, entranceOnly) => {
        const source = readFileSync(feedPath, "utf8");
        // The element's opening tag, read past a ">" inside a quoted binding.
        const element = new RegExp(`<[a-z]+(?:[^>"]|"[^"]*")*?data-testid="${testId}"(?:[^>"]|"[^"]*")*>`).exec(source)?.[0] ?? "";
        expect(element).not.toBe("");
        expect(element).not.toContain("v-show");
        expect(element).not.toContain("v-if");

        const transitions = transitionsOf(feedPath, selector);
        expect(transitions).toContain(normalize("opacity var(--chat-t-base) var(--chat-ease-state)"));
        expect(transitions).toContain(normalize("transform var(--chat-t-base) var(--chat-ease-in)"));
        // Visible from the first moment of the way in and to the last of the way out.
        expect(transitions).toContain(normalize("visibility var(--chat-t-base) linear"));
        expect(declarationOf(feedPath, selector, "opacity")).toBe("0");
        expect(declarationOf(feedPath, selector, "visibility")).toBe("hidden");

        expect(declarationOf(feedPath, `${selector}.is-on`, "opacity")).toBe("1");
        // Inherited rather than visible, which would override a pane the frame hides on a phone
        // and draw it over the pane in front.
        expect(declarationOf(feedPath, `${selector}.is-on`, "visibility")).toBe("inherit");
        // No entrance-only animation is left to play beside the transition.
        expect(source).not.toMatch(entranceOnly);
    });

    // A landing is placed at once, so a strip it takes away goes in the same frame rather than
    // fading over the rows it put in place.
    test("the unread strip a landing takes away goes at once, with no transition", () => {
        expect(declarationOf(feedPath, ".chat-unread-strip.is-cut", "transition")).toBe("none");
    });

    test("the unread strip comes from 4px above and Jump to latest from the rise below at the pop scale", () => {
        expect(declarationOf(feedPath, ".chat-unread-strip", "transform")).toBe(normalize("translateY(calc(var(--chat-rise-sm) * -1))"));
        expect(declarationOf(sheetPath, ".chat-shell", "--chat-rise-sm")).toBe("4px");
        expect(declarationOf(feedPath, ".chat-unread-strip.is-on", "transform")).toBe("none");
        expect(declarationOf(feedPath, ".chat-jump", "transform")).toBe(normalize("translateY(var(--chat-rise)) scale(var(--chat-pop-scale))"));
        expect(declarationOf(feedPath, ".chat-jump.is-on", "transform")).toBe("none");
    });

    // Nothing of typing stands over the feed's bottom edge any more, someone typing being a row in
    // the feed, so Jump to latest stands 14px over it as it did before typing was shown, and the
    // bottom fade starts 16px above the pill's top, so text scrolling down is faint before it meets it.
    test("Jump to latest stands 14px over the feed's bottom, under the feed's bottom fade", () => {
        const pillBottom = parseFloat(declarationOf(feedPath, ".chat-jump", "bottom"));
        const pillHeight = parseFloat(declarationOf(feedPath, ".chat-jump", "height"));
        const fade = parseFloat(declarationOf(feedPath, ".chat-feed-frame.has-jump", "--chat-feed-bottom-mask"));

        expect(pillBottom).toBe(14);
        expect(fade - (pillBottom + pillHeight)).toBe(16);
    });

    // The composer's Busy note is in the composer's own flow, so it never stands over the feed, and
    // a two-person conversation's pill stands where every other conversation's does, with no place
    // of its own to stay clear of the note.
    test("in a two-person conversation Jump to latest stands where it does elsewhere, and the composer's Busy note never stands over the feed", () => {
        const composer = readFileSync(resolve(components, "composer.partial.obs"), "utf8").replace(/\r\n/g, "\n");
        const note = /\n\.chat-composer \.chat-composer-note\s*\{([^}]*)\}/.exec(composer)?.[1] ?? "";
        const feed = readFileSync(feedPath, "utf8");

        expect(note).not.toBe("");
        expect(note).not.toMatch(/position|bottom:|height:/);
        expect(feed).not.toMatch(/is-pair/);
    });

    // The strip slides by the small rise, which the sheet takes to nothing under reduced motion.
    test("under reduced motion the unread strip fades in and out without sliding", () => {
        expect(declarationOf(feedPath, ".chat-unread-strip", "transform")).toContain("var(--chat-rise-sm)");
        expect(declarationOf(sheetPath, reducedRoot, "--chat-rise-sm", isReducedMotion)).toBe("0px");
    });

    // A conversation opened in place of another rises by the rise into view over the view time on the
    // entrance curve; under reduced motion a switch is not animated at all. Its keyframes are the
    // token sheet's, where the build keeps the name the feed's tail finds the entrance by.
    test("a conversation switch enters its feed from the rise below, and not at all under reduced motion", () => {
        const animation = declarationOf(feedPath, ".chat-feed.is-entering", "animation");
        expect(animation).toContain(normalize("var(--chat-d-view) var(--chat-ease-in)"));

        const name = animation.split(/\s|var\(/)[0];
        expect(keyframesBody(feedPath, name)).toBeNull();
        const frames = normalize(keyframesBody(sheetPath, name) ?? "");
        expect(frames).toContain("opacity:0");
        expect(frames).toContain(normalize("transform: translateY(var(--chat-rise))"));
        expect(declarationOf(sheetPath, ".chat-shell", "--chat-rise")).toBe("8px");

        // Under reduced motion the sheet takes the view time to nothing, so the entrance ends the
        // frame it starts; the feed holds no reduced-motion rule of its own.
        expect(declarationOf(sheetPath, reducedRoot, "--chat-d-view", isReducedMotion)).toBe("0ms");
        expect(declarationOf(feedPath, ".chat-feed.is-entering", "animation", isReducedMotion)).toBe("");
    });

    // A count joining others' rolls up 70% of its height as it fades in, over the roll's own
    // time on the entrance curve. Under reduced motion the same time and curve play as a fade
    // alone, under a name that still reads as the roll, so nothing moves and its length holds.
    test("a reaction count rolls up as it fades in, and only fades under reduced motion over the same time", () => {
        // The roll is the set's, its distance a token the sheet takes to nothing under reduced motion.
        const reactionsPath = resolve(components, "messageReactions.partial.obs");
        const animation = declarationOf(reactionsPath, ".chat-rx-n.is-rolling", "animation");
        expect(animation).toContain(normalize("var(--chat-d-roll) var(--chat-ease-in)"));
        const name = animation.split(/\s|var\(/)[0];
        expect(name).toMatch(/roll/);
        const frames = normalize(keyframesBody(sheetPath, name) ?? "");
        expect(frames).toContain("opacity:0");
        expect(frames).toContain(normalize("transform: translateY(var(--chat-roll-from))"));
        expect(declarationOf(sheetPath, ".chat-shell", "--chat-roll-from")).toBe("70%");

        expect(declarationOf(sheetPath, reducedRoot, "--chat-roll-from", isReducedMotion)).toBe("0%");
        expect(declarationOf(reactionsPath, ".chat-rx-n.is-rolling", "animation-duration", isReducedMotion)).toBe("");
        expect(declarationOf(reactionsPath, ".chat-rx-n.is-rolling", "animation-name", isReducedMotion)).toBe("");
    });

    // A new chip or thread pill is a small delight, so it pops over the chips' own base time on the
    // spring curve; the sheet holds no separate, longer pop time.
    test("a new reaction and a new thread pill pop over the base time on the spring curve", () => {
        const reactionsPath = resolve(components, "messageReactions.partial.obs");
        const summaryPath = resolve(components, "threadSummary.partial.obs");
        for (const [path, selector] of [[reactionsPath, ".chat-rx.is-popping"], [summaryPath, ".chat-tsum.is-popping"]]) {
            expect(declarationOf(path, selector, "animation")).toContain(normalize("var(--chat-d-spring) var(--chat-ease-spring)"));
        }
        // the spring's time is the base time
        expect(declarationOf(sheetPath, ".chat-shell", "--chat-d-spring")).toBe(normalize("var(--chat-t-base)"));

        expect(readFileSync(sheetPath, "utf8")).not.toContain("--chat-d-rx-pop");
    });

    // A ring in the page's color around a chip or pill reads as a white edge outside its outline.
    test("a reaction chip and the thread pill paint nothing outside their outline", () => {
        for (const [file, selector] of [["messageReactions.partial.obs", ".chat-rx"], ["threadSummary.partial.obs", ".chat-tsum"]]) {
            expect(declarationOf(resolve(components, file), selector, "box-shadow")).toBe("");
        }

        // The unread dot keeps its ring, the shared dot's: it cuts the dot out of the pill's border it sits on.
        expect(readFileSync(resolve(components, "threadSummary.partial.obs"), "utf8")).toMatch(/<Dot [^>]*\bringed\b[^>]*data-testid="thread-unread-dot"/);
        expect(declarationOf(resolve(components, "../ui/dot.partial.obs"), ".chat-dot.is-ringed", "box-shadow")).toBe(normalize("0 0 0 2px var(--chat-av-ring, var(--chat-surface))"));
    });

    test("the Chat theme lets a church set the primary color with Rock's existing default", () => {
        const theme = JSON.parse(readFileSync(resolve(themePath, "theme.json"), "utf8"));
        expect(theme.fields).toContainEqual(expect.objectContaining({
            type: "color", name: "Primary Color", variable: "base-primary", default: "#FF791D"
        }));
    });

    test("the Chat page paints the chat surface before the shell mounts", () => {
        expect(declarationOf(resolve(themePath, "Styles/theme.scss"), "body", "background-color")).toBe("var(--color-interface-softest)");
    });

    test("the Chat layout supplies the full dynamic height and safe areas, including on failure", () => {
        const shellPath = resolve(components, "../frame.partial.obs");
        const theme = resolve(themePath, "Styles/theme.scss");
        expect(declarationOf(theme, ".chat-shell.chat-page", "--chat-page-height")).toBe("100dvh");
        for (const edge of ["left", "right"]) {
            expect(declarationOf(theme, ".chat-shell.chat-page", `padding-${edge}`)).toBe(normalize(`env(safe-area-inset-${edge}, 0px)`));
        }
        // The layout's padding stands in for the sheet's own, so it keeps the desktop window's buttons clear as well.
        expect(declarationOf(sheetPath, ".chat-page", "padding-top")).toBe("var(--chat-page-head)");
        expect(declarationOf(theme, ".chat-shell.chat-page", "padding-top")).toBe(normalize("calc(var(--chat-page-head) + env(safe-area-inset-top, 0px))"));
        // The bottom row has its own 14px under its words, which already stands off the home indicator.
        expect(declarationOf(theme, ".chat-shell.chat-page", "--chat-page-foot")).toBe(normalize("max(env(safe-area-inset-bottom, 0px) - 14px, 0px)"));
        expect(declarationOf(theme, "html", "overscroll-behavior")).toBe("none");
        expect(readSheet().rules.filter(r => r.declarations.has("--chat-page-height"))).toEqual([]);
        for (const path of [shellPath, resolve(components, "../../chatShell.obs")]) {
            expect(readFileSync(path, "utf8")).toMatch(/class="chat-shell chat-page"/);
        }
        expect(declarationOf(sheetPath, ".chat-page", "position")).toBe("relative");
        expect(declarationOf(shellPath, ".chat-shell", "height")).toBe("");
        expect(declarationOf(shellPath, ".chat-shell", "border-radius")).toBe("");
        expect(declarationOf(shellPath, ".chat-shell", "box-shadow")).toBe("");
        expect(readFileSync(shellPath, "utf8")).not.toContain(":global(.full-work-surface");
    });

    // On the Chat site chat is the whole page, so light or dark is the person's. Rock already keeps
    // it in a browser and sets the theme from it in every page's head, before anything is drawn, so
    // chat keeps no second one: the layout only marks its html as chat's whole page, and chat's
    // choice is Rock's own, so the page never shows the other look first, the sign-in page included.
    describe("the Chat site's light or dark", () => {
        const master = readFileSync(resolve(themePath, "Layouts/Site.Master"), "utf8");
        const head = master.slice(master.indexOf("<head"), master.indexOf("</head>"));
        const html = document.documentElement;
        const helper = readFileSync(resolve(__dirname, "../../../../../../Rock/Web/RockPageHelper.cs"), "utf8");

        /** Rock's script for every page's head, as RockPageHelper writes it, run as the page runs it. */
        function runRockScript(): void {
            const body = helper.slice(helper.indexOf("GetColorModeScript()"));
            const script = body.slice(body.indexOf('@"') + 2, body.indexOf('";')).replace(/""/g, '"');
            new Function(script)();
        }

        afterEach(() => {
            html.removeAttribute("theme");
            html.removeAttribute("data-chat-whole-page");
            localStorage.clear();
            jest.restoreAllMocks();
        });

        test("its html is marked as chat's whole page, and it keeps no light or dark of its own", () => {
            expect(/<html\b[^>]*\sdata-chat-whole-page[\s>]/.test(master)).toBe(true);
            expect(head).not.toMatch(/<script>/);
            expect(master).not.toMatch(/localStorage/);
        });

        // Whatever chat keeps, Rock's script draws the next page by it before chat has mounted.
        test.each(["system", "light", "dark"] as const)("%s chosen in chat is what Rock's script sets on the next page", choice => {
            html.setAttribute("data-chat-whole-page", "");
            const scope = effectScope();
            scope.run(() => useComputerChoices())!.setLightOrDark(choice);
            scope.stop();
            html.removeAttribute("theme");

            runRockScript();

            expect(html.getAttribute("theme")).toBe(choice);
        });

        // Chat reads what Rock's own control keeps as Rock's script draws it, so opening chat never
        // changes the look the page was first drawn in.
        test.each([null, "light", "dark", "system", "sepia"])("kept %s, chat reads what Rock's script drew", kept => {
            if (kept !== null) {
                localStorage.setItem("theme", kept);
            }
            runRockScript();
            const drawn = html.getAttribute("theme");
            html.setAttribute("data-chat-whole-page", "");

            const scope = effectScope();
            const choice = scope.run(() => useComputerChoices())!.lightOrDark.value;
            scope.stop();

            expect([choice, html.getAttribute("theme")]).toEqual([drawn, drawn]);
        });

        // Light must hold on a dark computer and dark on a light one, in the chat's sheet, in Rock's
        // variables and in what the browser draws itself, as scroll bars and form fields.
        test("light or dark set holds whatever the computer asks, in the chat, in Rock's variables and in the browser's own controls", () => {
            const theme = resolve(themePath, "Styles/theme.scss");
            expect(declarationOf(theme, ":root", "color-scheme")).toBe(normalize("light dark"));
            expect(declarationOf(theme, ':root[theme="light"]', "color-scheme")).toBe("light");
            expect(declarationOf(theme, ':root[theme="dark"]', "color-scheme")).toBe("dark");

            // the chat's dark applies only to dark set, or to the computer's dark where none or system is set
            const sheet = readSheet();
            const dark = sheet.rules.filter(r => r.declarations.has("color-scheme"));
            expect(dark.length).toBeGreaterThan(0);
            for (const rule of dark) {
                expect(isDarkExplicit(rule) || isDarkUnthemed(rule) || isDarkFollowingSystem(rule)).toBe(true);
            }

            // Rock's variables: the computer's dark only where no theme or system is set, and light set is its own block
            const rock = readFileSync(resolve(__dirname, "../../../../../../Rock.Frontend.Styles/src/styles/styles-v2/_css-variable.scss"), "utf8");
            expect(rock).toMatch(/:root:not\(\[theme\]\),\s*\[theme="system"\]\s*\{\s*\/\/[^\n]*\n\s*@media \(prefers-color-scheme: dark\)/);
            expect(rock).toMatch(/\[theme = "light"\]\s*\{\s*--color-interface-strongest:\s*var\(--base-interface-strongest\);/);
            expect(rock.match(/prefers-color-scheme/g)).toHaveLength(1);
        });
    });

    test("other layouts keep room for Rock's header, slicer and admin footer", () => {
        expect(declarationOf(sheetPath, ".chat-page", "height")).toBe(normalize("var(--chat-page-height, calc(100vh - var(--top-header-height, 80px) - var(--context-slicer-height, 0px)))"));
        const sheet = readSheet();
        const holder = ".full-work-surface:has(.chat-page)";
        const declarations = (selector: string) => selectorsOf(sheet).find(s => s.selector === selector)?.rule.declarations;
        expect(declarations(holder)?.get("padding")).toBe("0");
        expect(declarations(`${holder} > .row:not(:has(.block-instance))`)?.get("display")).toBe("none");
        expect(declarations(`#content-wrapper ${holder} > .main-content`)?.get("display")).toBe("none");
        expect(valuesOf(sheet, "--chat-page-foot", r => r.selector === ".chat-shell")).toEqual(["0px"]);
        const roomy = "body:has(#cms-admin-footer):not(:has(.chat-bots)) .chat-page";
        expect(valuesOf(sheet, "--chat-admin-footer", r => r.selector === roomy)).toEqual(["36px"]);
        expect(valuesOf(sheet, "--chat-page-foot", r => r.selector === roomy)).toEqual(["var(--chat-admin-footer)"]);

        // Chat leaves Rock's footer alone but for the Chat Bots page, whose post box stands along the window's foot.
        const own = sheet.rules.filter(r => r.selector.includes("#cms-admin-footer") && !r.selector.endsWith(".chat-page"));
        expect(own.map(r => r.selector)).toEqual(["body:has(.chat-bots) #cms-admin-footer"]);
        expect(own[0].declarations.get("display")).toBe("none");
    });

    test("each surface keeps its content above the home indicator exactly once", () => {
        const foot = "var(--chat-page-foot, 0px)";
        const shellPath = resolve(components, "../frame.partial.obs");
        const ui = resolve(components, "../ui");

        expect(declarationOf(resolve(components, "channelSidebar.partial.obs"), ".chat-side", "padding-bottom")).toBe(normalize(foot));
        expect(declarationOf(shellPath, ".chat-frame-main", "padding-bottom")).toBe(normalize(foot));
        expect(declarationOf(shellPath, ".chat-main-view", "padding-bottom")).toBe(normalize(foot));
        expect(declarationOf(shellPath, ".chat-frame-panel", "padding-bottom")).toBe(normalize(foot));
        expect(declarationOf(resolve(ui, "sheet.partial.obs"), ".chat-sheet-panel", "padding")).toBe(normalize(`8px 12px calc(14px + env(safe-area-inset-bottom, 0px) + var(--chat-admin-footer, 0px))`));
        expect(declarationOf(resolve(ui, "dialog.partial.obs"), ".chat-modal", "padding")).toBe(normalize(`calc(16px + var(--chat-page-head)) 16px calc(16px + ${foot})`));
        expect(declarationOf(resolve(ui, "dialog.partial.obs"), ".chat-modal.is-sheet", "padding")).toBe(normalize(`0 0 ${foot}`));
        expect(declarationOf(resolve(ui, "notice.partial.obs"), ".chat-notices", "bottom")).toBe(normalize(`calc(14px + ${foot})`));
        expect(declarationOf(shellPath, ".chat-notice-place", "--chat-page-foot")).toBe("0px");

        // The sidebar's look is its own, so its column draws no foot of its own beside it.
        expect(declarationOf(shellPath, ".chat-frame-side", "padding-bottom")).toBe("");
    });

    // The one list entrance, written once in the sheet: a row the panel host marks rises from the
    // rise over t-msg on the entrance curve, 26ms after the row above, the ninth and later with the
    // eighth, and only while its panel is entering. No panel keeps a rise of its own beside it.
    // The rise is the sheet's, inherited by everything under a part, so a part that enters by less
    // names the entrance's own distance instead of changing the rise for its whole subtree; the
    // reaction card is a popover and pops as one.
    test("no part changes the sheet's rise; a part that enters by less names the entrance's own distance", () => {
        const shell = resolve(components, "..");
        const parts = [...readdirSync(components).map(n => resolve(components, n)), ...readdirSync(resolve(shell, "ui")).map(n => resolve(shell, "ui", n)), resolve(shell, "../chatShell.obs"), resolve(shell, "frame.partial.obs")]
            .filter(path => path.endsWith(".obs"));
        for (const path of parts) {
            expect({ part: basename(path), setsRise: /--chat-rise:/.test(readFileSync(path, "utf8")) }).toEqual({ part: basename(path), setsRise: false });
        }

        expect(normalize(keyframesBody(sheetPath, "chat-enter") ?? "")).toContain(normalize("transform: translateY(var(--chat-enter-from, var(--chat-rise)))"));
        expect(declarationOf(resolve(components, "reactionCard.partial.obs"), ".chat-rx-card", "animation")).toBe(normalize("chat-pop-in var(--chat-t-base) var(--chat-ease-in)"));
        expect(declarationOf(resolve(shell, "ui/inlineNotice.partial.obs"), ".chat-set-note", "--chat-enter-from")).toBe(normalize("var(--chat-rise-sm)"));
    });

    // The cascade has a budget, not a cap: each row in sight waits its place among them times
    // 26ms, or less where many are in sight, so the last starts by 180ms however long the list;
    // the panel host counts them and places each.
    test("panel rows rise in by the sheet's one staggered entrance, and by nothing else", () => {
        const selector = ".chat-shell .chat-panel-body.is-entering .chat-enter:not([data-chat-settled])";
        expect(declarationOf(sheetPath, selector, "animation")).toBe(normalize("chat-enter var(--chat-t-msg) var(--chat-ease-in) both"));
        expect(declarationOf(sheetPath, selector, "animation-delay")).toBe(normalize("calc(var(--chat-enter-at, 0) * min(var(--chat-d-stagger), var(--chat-d-cascade) / var(--chat-enter-n, 1)))"));
        expect(declarationOf(sheetPath, ".chat-shell", "--chat-enter-cap")).toBe("");
        expect(readFileSync(sheetPath, "utf8")).not.toMatch(/chat-enter-cap/);

        const frames = normalize(keyframesBody(sheetPath, "chat-enter") ?? "");
        expect(frames).toContain("opacity:0");
        // a row names no distance of its own, so it rises by the sheet's rise
        expect(frames).toContain(normalize("transform: translateY(var(--chat-enter-from, var(--chat-rise)))"));

        expect(declarationOf(sheetPath, ".chat-shell .chat-ls-row", "animation")).toBe("");
        const membersPath = resolve(components, "membersPanel.partial.obs");
        expect(selectorsOf(readSheet(membersPath)).some(s => s.selector.includes(".chat-mb-row.is-in"))).toBe(false);
    });

    // The panel column opens from 0px wide with focus already inside it, so it clips rather than
    // hides, as the frame does: a box that hides its overflow can still be scrolled by a focus or a
    // find on the page, which would drag the panel in from the column's edge instead of sliding it.
    // The oldest Safari Rock supports has no clip and keeps hidden.
    test("the panel column and the frame around it clip their overflow where the browser can, so nothing scrolls them", () => {
        const shellPath = resolve(components, "../frame.partial.obs");
        const isClipSupported = (rule: Rule): boolean => rule.media === normalize("@supports (overflow: clip)");
        const selectors = selectorsOf(readSheet(shellPath));

        for (const selector of [".chat-frame", ".chat-frame-panel"]) {
            expect(declarationOf(shellPath, selector, "overflow")).toBe("hidden");
            expect(declarationOf(shellPath, selector, "overflow", isClipSupported)).toBe("clip");

            // Both rules weigh the same, so the clip holds only when it comes after the fallback.
            const hidden = selectors.findIndex(s => s.selector === selector && s.rule.media === "" && s.rule.declarations.has("overflow"));
            const clip = selectors.findIndex(s => s.selector === selector && isClipSupported(s.rule) && s.rule.declarations.has("overflow"));
            expect(clip).toBeGreaterThan(hidden);
        }
    });

    test("a block image keeps its 16 to 7 shape in a browser without aspect-ratio, by a padding box", () => {
        const card = readSheet(resolve(components, "blockCard.partial.obs"));
        const fallback = card.rules.filter(r => r.media.includes("@supportsnot(aspect-ratio"));
        const box = fallback.find(r => /chat-block-image\)?$/.test(r.selector));
        const image = fallback.find(r => r.selector.includes("chat-block-image img"));

        expect(normalize(box?.declarations.get("padding-top") ?? "")).toBe("43.75%");
        expect(normalize(image?.declarations.get("position") ?? "")).toBe("absolute");
    });

    // A mention chip sits on the text line, its name on the text's baseline. Its lead, a person's
    // face or the room's group mark, is centred in the pill by the box itself, never by sinking it
    // a set number of pixels below the baseline: that sum held only for one font's capitals and
    // left the mark a pixel low in its pill. The pill is a flex box as tall as the name's line,
    // which also gives it the name's baseline, so one rule centres every lead at every chip size.
    // The browser's measurement runs with the parity check; these hold the rule that makes it so.
    test("a mention chip centres its face or mark in the pill and keeps the name on the text's baseline", () => {
        const sheet = resolve(__dirname, "../../../../../../RockWeb/Styles/Blocks/Communication/Chat/chat.css");
        /** A property as the first rule naming the selector and declaring it gives it. */
        const declared = (selector: string, property: string): string => normalize(selectorsOf(readSheet(sheet))
            .find(s => s.rule.media === "" && s.selector === selector && s.rule.declarations.has(property))?.rule.declarations.get(property) ?? "");

        expect(declared(".chat-mn", "display")).toBe("inline-flex");
        expect(declared(".chat-mn", "align-items")).toBe("center");
        expect(declared(".chat-mn", "line-height")).toBe("20px");
        expect(declared(".chat-mn", "padding")).toBe(normalize("0 6px 0 2px"));
        expect(declared(".chat-mn-name", "align-self")).toBe("baseline");

        // The face and the mark fill one slot, the size the chip names once.
        expect(declared(".chat-mn", "--chat-mn-face")).toBe("18px");
        expect(declared(".chat-mn-av", "width")).toBe(normalize("var(--chat-mn-face)"));
        expect(declared(".chat-mn-av", "height")).toBe(normalize("var(--chat-mn-face)"));
        expect(declared(".chat-mn-glyph", "--chat-all-mark-s")).toBe(normalize("var(--chat-mn-face)"));
        for (const lead of [".chat-mn-av", ".chat-mn-glyph"]) {
            expect(declared(lead, "vertical-align")).toBe("");
            expect(declared(lead, "margin-right")).toBe("4px");
        }

        // The group mark: a face-sized disc in the church's tint, its glyph centred by the box.
        expect(declared(".chat-all-mark", "display")).toBe("grid");
        expect(declared(".chat-all-mark", "place-items")).toBe("center");
        expect(declared(".chat-all-mark", "width")).toBe(normalize("var(--chat-all-mark-s, 18px)"));
        expect(declared(".chat-all-mark", "height")).toBe(normalize("var(--chat-all-mark-s, 18px)"));
        expect(declared(".chat-all-mark", "color")).toBe(normalize("var(--chat-brand-ink)"));
        expect(declared(".chat-all-mark", "background")).toBe(normalize("var(--chat-brand-tint)"));
        expect(declared(".chat-all-mark", "box-shadow")).toBe(normalize("inset 0 0 0 1px var(--chat-brand-line)"));
        // The glyph's share of the disc, set on the mark for the icon it holds to read.
        expect(declared(".chat-all-mark", "--chat-ic-size")).toBe(normalize("calc(var(--chat-all-mark-s, 18px) * 11 / 18)"));

        // The @all chip is a person's chip with the mark for a face: no color of its own.
        for (const property of ["color", "background", "box-shadow"]) {
            expect(declared(".chat-mn.is-all", property)).toBe("");
            expect(declared(".chat-mn.is-you", property)).toBe("");
        }
    });

    // A chip that is a button must take the sheet's line, not its parent's, or the pill grows
    // back to the paragraph's leading. In the editor and every list a chip takes its parent's
    // line instead, so it is exactly as tall as that line and never makes it taller; only the line
    // changes there, so the one centring rule holds at every size. The lists' rule is the sheet's,
    // beside the list text it serves, so every list draws its chips alike and none restyles the
    // inside of another component.
    test("a message's chip keeps the sheet's line; the editor's and the lists' take their parent's, and nothing else", () => {
        expect(declarationOf(resolve(components, "messageBody.partial.obs"), "button.chat-mn", "line-height")).toBe("");
        for (const [file, selector] of [
            ["../ui/chipEditor.partial.obs", ".chat-ed-host .chat-mn"],
            [sheetPath, ".chat-shell .chat-ls-text .chat-mn"]
        ]) {
            const path = resolve(components, file);
            expect(declarationOf(path, selector, "line-height")).toBe("inherit");
            expect(declarationOf(path, selector, "display")).toBe("");
            expect(declarationOf(path, selector, "vertical-align")).toBe("");
        }

        const restyled = readdirSync(components).filter(name => name.endsWith(".obs") && /\.chat-ls-text\s*:deep\(\.chat-mn\)/.test(readFileSync(resolve(components, name), "utf8")));
        expect(restyled).toEqual([]);
    });

    // A mention badge is a soft tint with the church's ink, never text on the church's fill, so no
    // church color can leave it unreadable. A badge that pops is its own compositor layer for its
    // whole life: the pop is a transform, and a layer that is dropped when the pop ends repaints its
    // text snapped to the pixel grid, so the digit visibly shifted. A badge that does not pop has no
    // layer: a layer is rasterized wherever the badge happened to be when it was made, part way
    // through a panel's slide, so the same badge drew differently from one load to the next. Every
    // edge is a whole pixel.
    // The mention count is the shared badge: its look is the badge part's own, and a screen only
    // says which tone it takes and whether it pops.
    describe("the mention badge", () => {
        const sidebarPath = resolve(components, "channelSidebar.partial.obs");
        const threadsPath = resolve(components, "threadsPanel.partial.obs");
        const badgePath = resolve(components, "../ui/badge.partial.obs");
        const badgeRule = (selector: string, property: string): string => declarationOf(badgePath, selector, property);
        /** The badges a template draws, each as its whole self-closed tag, whose bindings may hold a ">". */
        const badgeTags = (path: string): string[] => [...readFileSync(path, "utf8").matchAll(/<Badge\b[\s\S]*?\/>/g)].map(m => m[0]);

        test("is a soft tint with the church's ink and no filled brand color", () => {
            expect(badgeRule(".chat-badge.is-brand", "background")).toBe(normalize("var(--chat-brand-tint)"));
            expect(badgeRule(".chat-badge.is-brand", "color")).toBe(normalize("var(--chat-brand-ink)"));

            const rules = readSheet(badgePath).rules.filter(r => r.selector.includes(".chat-badge"));
            for (const rule of rules) {
                for (const property of ["background", "background-color", "color"]) {
                    expect(rule.declarations.get(property) ?? "").not.toMatch(/brand-fill|on-brand/);
                }
            }
        });

        // No screen ever asked a badge to pop, so it keeps no spring and no layer of its own; the
        // spring's tokens stay for the parts that do spring.
        test("draws in its row's layer with no spring of its own", () => {
            expect(badgeRule(".chat-badge.is-pop", "will-change")).toBe("");
            expect(badgeRule(".chat-badge.is-pop", "animation")).toBe("");
            expect(badgeRule(".chat-badge", "will-change")).toBe("");
            expect(badgeRule(".chat-badge", "animation")).toBe("");
            // under reduced motion the spring has no scale and the quick time, so it only fades in
            expect(declarationOf(sheetPath, reducedRoot, "--chat-spring-from", isReducedMotion)).toBe("1");
            expect(declarationOf(sheetPath, reducedRoot, "--chat-d-spring", isReducedMotion)).toBe(normalize("var(--chat-t-fast)"));
        });

        // A sidebar row turns bold and gains its badge in one step, so its badge does not pop in after.
        test("pops neither in the sidebar, where a row turns bold and gains it in one step, nor in the threads list, where it was already seen", () => {
            const sidebar = badgeTags(sidebarPath);
            expect(sidebar.length).toBeGreaterThan(0);
            for (const tag of sidebar) {
                expect(tag).not.toMatch(/isPopping/);
            }
            const threads = badgeTags(threadsPath);
            expect(threads).toHaveLength(1);
            expect(threads[0]).not.toMatch(/isPopping/);
        });

        test("sits on whole pixels", () => {
            expect(badgeRule(".chat-badge.is-count", "height")).toBe("20px");
            expect(badgeRule(".chat-badge.is-count", "line-height")).toBe("20px");
            expect(badgeRule(".chat-badge.is-count", "min-width")).toBe("22px");
            expect(badgeRule(".chat-badge", "font-size")).toBe(normalize("var(--chat-fs-badge)"));
            expect(declarationOf(sheetPath, ".chat-shell", "--chat-fs-badge")).toBe("11px");
        });

        test("a muted room's badge is neutral, drawn from tokens the loud badge does not use, in both themes", () => {
            expect(badgeRule(".chat-badge.is-muted", "color")).toBe(normalize("var(--chat-muted)"));
            expect(badgeRule(".chat-badge.is-muted", "background")).toBe(normalize("var(--chat-hover)"));
            expect(badgeRule(".chat-badge.is-muted", "background")).not.toBe(badgeRule(".chat-badge.is-brand", "background"));
            expect(badgeRule(".chat-badge.is-muted", "color")).not.toBe(badgeRule(".chat-badge.is-brand", "color"));
            // the sidebar takes the muted tone for a muted room
            expect(badgeTags(sidebarPath).every(tag => tag.includes(":tone=\"isMuted(row) ? 'muted' : 'brand'\""))).toBe(true);

            // Both neutral tokens are set for light and for every dark path, so neither theme falls back to the brand tint.
            for (const condition of [isDarkExplicit, isDarkUnthemed, isDarkFollowingSystem]) {
                for (const token of ["--chat-muted", "--chat-hover"]) {
                    expect(valuesOf(readSheet(sheetPath), token, condition).length).toBeGreaterThan(0);
                }
            }
        });

        // A thread has one date, its last reply's at the row's end, which is the list's order. The
        // foot once also said "Started <day>", a second date with no label, and had to give way at
        // it to keep the badge whole; with it gone the foot is faces, count, Following and the
        // badge, each kept whole.
        test("the threads list's foot holds no start day, a second date, and keeps every part whole", () => {
            const source = readFileSync(threadsPath, "utf8");
            expect(source).not.toMatch(/Started|chat-ls-started|chat-ls-unit/);
            for (const part of [".chat-ls-faces", ".chat-ls-count", ".chat-ls-end"]) {
                expect([part, declarationOf(threadsPath, part, "flex")]).toEqual([part, "none"]);
            }
        });

        // Every row of the three panels starts its face on the list row's own lead edge, so a
        // face never shifts as one panel gives way to another. A mention's face carries no "@"
        // mark, since every row there is a mention, and its New dot sits in the gutter beside it.
        test("the three panels start their faces on one edge, a mention's face with no @ mark", () => {
            const mentionsPath = resolve(components, "mentionsPanel.partial.obs");
            expect(readFileSync(mentionsPath, "utf8")).not.toMatch(/chat-ls-at\b/);
            for (const property of ["padding-left", "padding", "margin-left", "margin"]) {
                expect([property, declarationOf(mentionsPath, ".chat-ls-face", property)]).toEqual([property, ""]);
                expect([property, declarationOf(sheetPath, ".chat-shell .chat-ls-avw", property)]).toEqual([property, ""]);
            }
        });

        // "Reply in a thread" says where the mention is; it is not a button (the whole row is), so it
        // is a line of quiet words with its mark, not an outlined pill.
        test("a mention's Reply in a thread is quiet words, not a pill", () => {
            const mentionsPath = resolve(components, "mentionsPanel.partial.obs");
            for (const property of ["border", "background", "border-radius", "padding", "height"]) {
                expect([property, declarationOf(mentionsPath, ".chat-ls-inthread", property)]).toEqual([property, ""]);
            }
            expect(declarationOf(mentionsPath, ".chat-ls-inthread", "color")).toBe(normalize("var(--chat-muted)"));
            expect(declarationOf(mentionsPath, ".chat-ls-inthread", "font-weight")).toBe("");
        });

        test("the threads list's badge, which skips the pop, sits on a pinned line too", () => {
            expect(declarationOf(resolve(components, "threadsPanel.partial.obs"), ".chat-ls-foot", "line-height")).toBe("20px");
        });

        // The rows are the shared sidebar row, whose part holds their lines and heights.
        test("the sidebar's headings and rows have pinned whole-pixel lines and heights", () => {
            const rowPath = resolve(components, "../ui/sideRow.partial.obs");
            expect(declarationOf(sidebarPath, ".chat-sec h3", "line-height")).toBe("16px");
            expect(declarationOf(rowPath, ".chat-row-name", "line-height")).toBe("20px");
            expect(declarationOf(rowPath, ".chat-row-prev", "line-height")).toBe("18px");
            expect(declarationOf(rowPath, ".chat-row", "height")).toBe("52px");
            expect(declarationOf(rowPath, ".chat-row.is-cs", "height")).toBe("44px");
            expect(declarationOf(rowPath, ".chat-row.is-phone", "height")).toBe("56px");
            expect(declarationOf(rowPath, ".chat-row.is-phone.is-cs", "height")).toBe("48px");
        });
    });

    describe("the sidebar's head and tiles", () => {
        const sidebarPath = resolve(components, "channelSidebar.partial.obs");

        // The search is the shared field, whose box sets its height and corners; the compose square
        // beside it takes the field's height, the large field's on a phone, so the head is one row.
        test("the search is the shared field and the compose square is its height, in one 64px row", () => {
            const fieldPath = resolve(components, "../ui/field.partial.obs");
            expect(declarationOf(sidebarPath, ".chat-side-top", "height")).toBe("64px");
            expect(readFileSync(sidebarPath, "utf8")).toMatch(/<Field v-model="query"[^>]*:size="isPhone \? 'lg' : 'md'"/);
            expect(declarationOf(fieldPath, ".chat-fld-box", "min-height")).toBe("36px");
            expect(declarationOf(fieldPath, ".chat-fld.is-lg .chat-fld-box", "min-height")).toBe("44px");
            expect(declarationOf(fieldPath, ".chat-fld-box", "border-radius")).toBe(normalize("var(--chat-r-field)"));
            // the squares take their size from the hook the icon button reads, set by what holds them
            const iconButtonPath = resolve(components, "../ui/iconButton.partial.obs");
            expect(declarationOf(sidebarPath, ".chat-side-acts", "--chat-icon-btn-s")).toBe("36px");
            expect(declarationOf(sidebarPath, ".is-phone .chat-side-acts", "--chat-icon-btn-s")).toBe("44px");
            expect(declarationOf(iconButtonPath, ".chat-icon-btn", "width")).toBe(normalize("var(--chat-icon-btn-s, 32px)"));
            expect(declarationOf(iconButtonPath, ".chat-icon-btn", "height")).toBe(normalize("var(--chat-icon-btn-s, 32px)"));
            expect(declarationOf(iconButtonPath, ".chat-icon-btn", "border-radius")).toBe(normalize("var(--chat-r-control)"));
            expect(declarationOf(iconButtonPath, ".chat-icon-btn.is-outlined", "border")).toBe(normalize("1px solid var(--chat-line)"));
        });

        test("a channel's tile is 32px with the control corner", () => {
            expect(declarationOf(sidebarPath, ".chat-ch-tile", "width")).toBe("32px");
            expect(declarationOf(sidebarPath, ".chat-ch-tile", "height")).toBe("32px");
            expect(declarationOf(sidebarPath, ".chat-ch-tile", "border-radius")).toBe(normalize("var(--chat-r-control)"));
        });

        // The empty state's actions are the shared buttons: the one way in is the church fill with its
        // text color, the other the quiet button beside it.
        test("the empty state's solid button is the shared brand button, and the other the shared quiet one", () => {
            const buttonPath = resolve(components, "../ui/button.partial.obs");
            expect(declarationOf(buttonPath, ".chat-btn.is-brand", "background")).toBe(normalize("var(--chat-brand-fill)"));
            expect(declarationOf(buttonPath, ".chat-btn.is-brand", "color")).toBe(normalize("var(--chat-on-brand)"));
            const source = readFileSync(sidebarPath, "utf8");
            expect(source).toContain('<Button v-if="isNewMessageShown" kind="brand"');
            expect(source).toContain(`<Button :kind="isNewMessageShown ? 'ghost' : 'brand'"`);
        });
    });

    // One rule for what rides the text's line in a Community row: its words alone set the baseline
    // and its icon is centred on them by the box. A flex box left to its first item takes the icon's
    // bottom edge for a baseline, which sat the Pinned tag and the Not sent marker above the text.
    describe("what rides the text's line in a row", () => {
        const rowPath = resolve(components, "messageRow.partial.obs");
        const communityPath = resolve(components, "messageRowCommunity.partial.obs");
        const failedPath = resolve(components, "failedMarker.partial.obs");
        const iconButtonPath = resolve(components, "../ui/iconButton.partial.obs");

        test("the Pinned tag's words set its baseline and its icon is centred on them, on a head row and a continuation row alike", () => {
            const source = readFileSync(communityPath, "utf8");
            expect([...source.matchAll(/class="chat-cm-pin"/g)]).toHaveLength(2);
            expect(source.split('<Icon name="pushpin" size="xs" /><span class="chat-cm-pin-words">')).toHaveLength(3);
            expect(declarationOf(communityPath, ".chat-cm-pin", "display")).toBe("inline-flex");
            expect(declarationOf(communityPath, ".chat-cm-pin", "align-items")).toBe("center");
            expect(declarationOf(communityPath, ".chat-cm-pin-words", "align-self")).toBe("baseline");
            // The words are as tall as the 13px icon, so their centre and the icon's are one.
            expect(declarationOf(communityPath, ".chat-cm-pin-words", "line-height")).toBe("13px");
        });

        test("the tag is never lifted a set number of pixels or centred against the head's baseline", () => {
            // In the head row (a baseline flex) a centred tag sat 1 to 2px above the time.
            expect(declarationOf(communityPath, ".chat-cm-pin", "align-self")).toBe("");
            expect(declarationOf(communityPath, ".chat-cm-pin", "vertical-align")).toBe("");
        });

        test("a continuation row's tag is set off by a collapsible space, so a wrap starts it flush with the text", () => {
            const source = readFileSync(communityPath, "utf8");
            expect(source).toContain('<span v-if="isPinShown && !view.isHead" class="chat-cm-gap">{{ " " }}</span><span v-if="isPinShown && !view.isHead" class="chat-cm-pin"');
            expect(declarationOf(communityPath, ".chat-cm-gap", "word-spacing")).toBe("4px");
            // A margin would survive the wrap and indent the tag from the text.
            expect(declarationOf(communityPath, ".chat-cm-pin", "margin-left")).toBe("");
        });

        test("the Not sent marker's words set its baseline, with its 24px target centred on its line", () => {
            const rule = (property: string): string => normalize(readSheet(iconButtonPath).rules
                .filter(r => r.media === "" && r.selector.split(",").map(x => x.trim()).includes(".chat-icon-btn.is-failure"))
                .map(r => r.declarations.get(property) ?? "").filter(v => v !== "").pop() ?? "");

            expect(declarationOf(iconButtonPath, ".chat-icon-btn.is-failure :slotted(*)", "align-self")).toBe("baseline");
            expect(declarationOf(iconButtonPath, ".chat-icon-btn.is-failure :slotted(*)", "line-height")).toBe(normalize("var(--chat-fail-mark-s, 14px)"));
            // A single line only has align-content when it may wrap; this centres the line in the 24px target.
            expect(rule("flex-wrap")).toBe("wrap");
            expect(rule("align-content")).toBe("center");
            expect(readFileSync(failedPath, "utf8")).toContain('class="chat-fail-btn-words"');
        });

        test("a system line keeps its time whole and its icon on the first line", () => {
            expect(declarationOf(rowPath, ".chat-sys-time", "white-space")).toBe("nowrap");
            expect(declarationOf(rowPath, ".chat-msg.is-community.is-system", "align-items")).toBe("flex-start");
            expect(declarationOf(rowPath, ".chat-msg.is-community.is-system", "line-height")).toBe("20px");
            expect(declarationOf(rowPath, ".is-community .chat-sys-icon", "height")).toBe("20px");
            expect(declarationOf(rowPath, ".is-community .chat-sys-icon", "align-items")).toBe("center");
        });
    });

    // The feed owns its rise (it plays when the column is revealed), so the reveal only fades the
    // column's parts: a second, lifting animation on the feed would restart its own when it ended.
    test("the first load's reveal only fades the column's parts and leaves the feed's rise to the feed", () => {
        const shellPath = resolve(components, "../frame.partial.obs");

        expect(declarationOf(shellPath, ".chat-frame.is-revealing .chat-frame-under > *", "animation")).toBe(normalize("chat-reveal-in var(--chat-d-reveal) var(--chat-ease-in) both"));
        expect(declarationOf(shellPath, ".chat-frame.is-revealing :deep(.chat-feed)", "animation")).toBe("");
        expect(keyframesBody(sheetPath, "chat-reveal-lift")).toBeNull();
    });
});

// #region One section label

// A group's label over its rows has one look everywhere it is drawn: the sidebar's sections, the
// Members panel's, a menu's heading, the emoji and @ pickers' and the loading veil's. Sentence
// case at the badge size, 600, muted, no tracking; each screen keeps only where it sits.
describe("the section label", () => {
    const shell = resolve(__dirname, "../../../../../src/Communication/Chat/ChatShell");
    const holders: Array<[string, RegExp, RegExp]> = [
        ["components/channelSidebar.partial.obs", /<h3\b[^>]*data-testid="section-heading"/, /^\.chat-sec h3$/],
        ["components/membersPanel.partial.obs", /<h4\b[^>]*data-testid="members-section"/, /^\.chat-mb-sec$/],
        ["ui/menu.partial.obs", /<div v-if="heading"[^>]*>/, /^\.chat-menu-head$/],
        ["components/emojiPicker.partial.obs", /<div\b[^>]*role="presentation">\{\{ drawnSection\.label \}\}/, /^\.chat-picker-label$/],
        ["components/mentionPicker.partial.obs", /<div v-if="hasHeading"[^>]*>/, /^\.chat-mention-head$/],
        ["components/pageVeil.partial.obs", /<h3\b[^>]*data-testid="veil-heading"/, /^\.chat-veil-heading$/]
    ];

    test("is one rule in the sheet: the badge size, 600, muted, sentence case, no tracking", () => {
        const body = styleRules(sheetPath, /^\.chat-section-label$/).join(";");

        expect(body).toMatch(/font-size:\s*var\(--chat-fs-badge\)/);
        expect(body).toMatch(/font-weight:\s*600/);
        expect(body).toMatch(/color:\s*var\(--chat-muted\)/);
        expect(body).toMatch(/text-transform:\s*none/);
        expect(body).toMatch(/letter-spacing:\s*0/);
    });

    test.each(holders)("is the rule %s draws, with no face of its own", (file, tag, selector) => {
        const path = resolve(shell, file);
        const text = readFileSync(path, "utf8");

        expect(tag.exec(text)?.[0]).toMatch(/class="[^"]*\bchat-section-label\b/);
        expect(styleRules(path, selector).join(";")).not.toMatch(/font-size|font-weight|color:|text-transform|letter-spacing/);
    });

    // The list's section heading and the loading veil's stand-in for it are one heading, so the
    // words stand still when the list takes over: its box (no margin, the chat's family, a
    // whole-pixel 16px line) has one home in the sheet, and each screen keeps only its place. The
    // sidebar's own pin of its heading's line, beside its rows' lines, stays where it is.
    test("draws the list's heading and the veil's from one heading box in the sheet, neither keeping a copy", () => {
        const body = styleRules(sheetPath, /^\.chat-list-heading$/).join(";");
        expect(body).toMatch(/margin:\s*0/);
        expect(body).toMatch(/font-family:\s*inherit/);
        expect(body).toMatch(/line-height:\s*16px/);

        const screens: Array<[[string, RegExp, RegExp], RegExp]> = [[holders[0], /margin|font-family/], [holders[5], /margin|font-family|line-height/]];
        for (const [[file, tag, selector], copied] of screens) {
            const path = resolve(shell, file);
            expect(tag.exec(readFileSync(path, "utf8"))?.[0]).toMatch(/class="[^"]*\bchat-list-heading\b/);
            expect(styleRules(path, selector).join(";")).not.toMatch(copied);
        }
    });
});

// #endregion

// #region The composer's resting place

// The conversation's composer and the loading veil's stand-in for it are one place, so the box
// stands still when the composer takes over from the veil on a page load, as the list's heading
// does: each kind of composer's padding and gap, the box's ring around one line of the editor, and
// the foot's line under it have one home in the sheet. The stand-in draws that place with no copy
// of its own, and the composer keeps only its states: focus, a channel's corners, its strips.
describe("the composer's resting place", () => {
    const shell = resolve(__dirname, "../../../../../src/Communication/Chat/ChatShell");
    const composerPath = resolve(shell, "components/composer.partial.obs");
    const veilPath = resolve(shell, "components/pageVeil.partial.obs");
    const rule = (path: string, selector: RegExp): string => styleRules(path, selector).join(";");

    test("is one place in the sheet: each kind's padding, the gap, a box one editor line tall and a foot one line tall", () => {
        expect(rule(sheetPath, /^\.chat-composer$/)).toMatch(/gap:\s*6px;/);
        expect(rule(sheetPath, /^\.chat-composer$/)).toMatch(/padding:\s*6px 20px 14px;/);
        expect(rule(sheetPath, /^\.chat-composer\.is-thread$/)).toMatch(/padding:\s*6px 14px;/);
        expect(rule(sheetPath, /^\.chat-composer\.is-phone$/)).toMatch(/padding:\s*6px 10px 10px;/);

        // The editor's one line inside the box's 6px padding and 1px ring, so an empty box is as tall as a box holding the editor.
        const box = rule(sheetPath, /^\.chat-composer-box$/);
        expect(box).toMatch(/min-height:\s*calc\(var\(--chat-editor-line\) \+ 2 \* 6px \+ 2px\);/);
        expect(box).toMatch(/padding:\s*6px;/);
        expect(box).toMatch(/border:\s*1px solid var\(--chat-line-strong\);/);
        expect(rule(resolve(shell, "ui/chipEditor.partial.obs"), /^\.chat-ed-host$/)).toMatch(/min-height:\s*var\(--chat-editor-line\);/);
        expect(declarationOf(".chat-shell", "--chat-editor-line")).toBe("35px");

        // One whole-pixel line of its words, as a desktop's key hint draws, stated in pixels since
        // Safari before 16.4 drops a 1lh height; a phone draws no hint, so its foot is the
        // counter's 16px line, which the counter showing then leaves as it is.
        const foot = rule(sheetPath, /^\.chat-composer-foot$/);
        const phoneFoot = rule(sheetPath, /^\.chat-composer\.is-phone \.chat-composer-foot$/);
        expect(foot).toMatch(/line-height:\s*17px;/);
        expect(foot).toMatch(/min-height:\s*17px;/);
        expect(phoneFoot).toMatch(/line-height:\s*16px;/);
        expect(phoneFoot).toMatch(/min-height:\s*16px;/);
        expect(styleRules(sheetPath, /chat-composer/).join(";")).not.toMatch(/\d\s*lh\b/);
    });

    // The box and the veil's stand-in stand on the editor line the sheet names, so the editor
    // itself must be that tall: its text size times its leading, in its 7px padding above and
    // below. A phone writes at the 16px title size, so its line is its own. A line on a fraction
    // of a pixel taller than the stand-in moves the box as a reload with a draft draws the
    // editor, and grows it on the first letter typed.
    test("is as tall as the editor it holds, on a phone a whole-pixel line of its own", () => {
        const editorPath = resolve(shell, "ui/chipEditor.partial.obs");
        const valueIn = (body: string, property: string): string => new RegExp(`(?:^|[;{\\s])${property}:\\s*([^;]+);`).exec(body)?.[1].trim() ?? "";
        const px = (value: string): number => Number(/^(\d+(?:\.\d+)?)px$/.exec(value)?.[1] ?? NaN);
        const token = (name: string): number => px(declarationOf(".chat-shell", name));
        const host = rule(editorPath, /^\.chat-ed-host$/);
        const editor = rule(editorPath, /^\.chat-ed-host \.chat-ed$/);
        const phoneEditor = rule(editorPath, /^\.chat-ed-host \.chat-ed\.is-phone$/);
        expect(valueIn(editor, "padding")).toBe("var(--chat-ed-pad-y) var(--chat-ed-pad-x)");
        expect([valueIn(host, "--chat-ed-pad-y"), valueIn(host, "--chat-ed-pad-x")]).toEqual(["7px", "4px"]);

        // the editor's leading as each kind draws it, a phone's own where it states one
        const desktopLine = token("--chat-fs-message") * Number(valueIn(editor, "line-height"));
        const phoneLine = token("--chat-fs-title") * Number(valueIn(phoneEditor, "line-height") || valueIn(editor, "line-height"));
        const phoneToken = px(valueIn(rule(sheetPath, /^\.chat-composer\.is-phone$/), "--chat-editor-line"));

        // a desktop's 14.5px at its leading is 21.025px, a fortieth of a pixel over, which moves nothing
        expect(phoneLine).toBe(Math.round(phoneLine));
        expect(phoneToken).toBe(phoneLine + 2 * 7);
        expect(Math.abs(token("--chat-editor-line") - (desktopLine + 2 * 7))).toBeLessThan(0.05);
    });

    // The box's height is its editor's, and the editor's width is what its controls leave it, so the
    // veil's stand-in, which holds a saved draft between places as wide as those controls, wraps
    // the draft as the editor will only if the row is one rule both read.
    test("lays out the box's row in the sheet: its controls' size, the gap between them and their foot line", () => {
        const sets = (properties: string): RegExp => new RegExp(`(^|[;{\\s])(${properties})\\s*:`);
        const box = rule(sheetPath, /^\.chat-composer-box$/);
        expect(box).toMatch(/display:\s*grid;/);
        expect(box).toMatch(/grid-template-columns:\s*auto minmax\(0, 1fr\) auto;/);
        expect(box).toMatch(/gap:\s*6px;/);
        expect(box).toMatch(/align-items:\s*end;/);
        const tools = rule(sheetPath, /^\.chat-composer-tools$/);
        expect(tools).toMatch(/gap:\s*6px;/);
        expect(tools).toMatch(/align-items:\s*flex-end;/);
        expect(box).toMatch(/--chat-icon-btn-s:\s*34px;/);
        expect(rule(composerPath, /^\.chat-composer-box$/)).not.toMatch(sets("display|gap|align-items|--chat-icon-btn-s"));
    });

    test("the veil's stand-in draws that place, a phone's too, with no copy of its own", () => {
        const text = readFileSync(veilPath, "utf8");
        const standIn = /<div class="chat-composer"[\s\S]*?<div class="chat-composer-foot"[\s\S]*?<\/div>/.exec(text)?.[0] ?? "";

        expect(standIn).toMatch(/:class="\{ 'is-phone': isPhone \}"/);
        expect(standIn).toMatch(/<div class="chat-composer-box chat-veil-composer"/);
        expect(standIn).toMatch(/<div class="chat-composer-foot"/);
        expect(styleRules(veilPath, /chat-composer/)).toEqual([]);
    });

    // Matched as declarations, so the box's transition may still name the shadow its focus changes.
    test("the composer keeps none of the place's measures beside the sheet's", () => {
        const sets = (properties: string): RegExp => new RegExp(`(^|[;{\\s])(${properties})\\s*:`);
        expect(rule(composerPath, /^\.chat-composer(\.is-thread|\.is-phone)?$/)).not.toMatch(sets("padding|gap|display|flex|flex-direction"));
        expect(rule(composerPath, /^\.chat-composer-box$/)).not.toMatch(sets("min-height|padding|border|border-radius|background|box-shadow"));
        expect(rule(composerPath, /^\.chat-composer-foot$/)).not.toMatch(sets("min-height|padding|font-size"));
    });

    /** The value the sheet's one unconditioned rule for a selector gives a property. */
    function declarationOf(selector: string, property: string): string {
        return valuesOf(readSheet(), property, r => r.media === "" && r.selector === selector)[0] ?? "";
    }
});

// #endregion

// #region One tip, one focus ring

describe("the tip and the focus ring", () => {
    const shell = resolve(__dirname, "../../../../../src/Communication/Chat/ChatShell");

    /** Every part that shows a plain tip; the reaction card is a surface of its own, not a tip. */
    const tipHolders = [
        "ui/iconButton.partial.obs", "ui/statusBadge.partial.obs", "components/threadSummary.partial.obs", "components/emojiPicker.partial.obs",
        "components/chatHeader.partial.obs", "components/channelSidebar.partial.obs", "components/composer.partial.obs", "components/messageBody.partial.obs",
        "components/messageRowCommunity.partial.obs", "components/threadDrawer.partial.obs", "components/attachments.partial.obs"
    ];

    /** A part's template, without its styles or script. */
    function templateOf(path: string): string {
        const text = readFileSync(path, "utf8");
        return text.slice(text.indexOf("<template>"), text.lastIndexOf("</template>"));
    }

    test("the tip's markup has one home, the Tip part", () => {
        expect(templateOf(resolve(shell, "ui/tip.partial.obs"))).toMatch(/class="chat-tip"[\s\S]*role="tooltip"/);
    });

    // Only the Tip part draws a tip, so its look is the part's own, not a sheet rule restyling it.
    test("the tip's look has one home, the Tip part", () => {
        expect(readSheet().rules.filter(rule => /\.chat-tip(?![\w-])/.test(rule.selector))).toEqual([]);
        const look = readSheet(resolve(shell, "ui/tip.partial.obs")).rules.find(rule => rule.selector === ".chat-tip");
        expect(look?.declarations.get("background")).toBe("var(--chat-tip-bg)");
        expect(look?.declarations.get("z-index")).toBe("var(--chat-z-tip)");
    });

    test.each(tipHolders)("%s draws its tip with the Tip part and no markup of its own", file => {
        const template = templateOf(resolve(shell, file));

        expect(template).toMatch(/<Tip\b/);
        expect(template).not.toMatch(/class="chat-tip"/);
    });

    // One recipe for the ring, named once in the sheet: the shell's own focus rules and every part
    // that draws the ring somewhere other than the focused element, as a row around a hidden radio.
    test("the sheet names the ring once, as a token, and its focus rules draw it", () => {
        const sheet = readSheet();

        expect(valuesOf(sheet, "--chat-focus-ring", rule => rule.media === "")).toEqual([normalize("2px solid var(--chat-brand-ink)")]);
        const shellRings = sheet.rules.filter(r => r.selector.includes(".chat-shell :focus") && !r.selector.includes(":not(") && r.declarations.has("outline"));
        expect(shellRings.length).toBe(2);
        for (const rule of shellRings) {
            expect(normalize(rule.declarations.get("outline")!)).toBe("var(--chat-focus-ring)");
        }
    });

    test.each(["components/removeMember.partial.obs", "components/emojiPicker.partial.obs", "components/gifPicker.partial.obs"])("%s draws focus only with the shared ring", file => {
        const focusRules = readSheet(resolve(shell, file)).rules.filter(r => /:focus-visible|:focus(?![-\w])/.test(r.selector));

        for (const rule of focusRules) {
            const outline = normalize(rule.declarations.get("outline") ?? "var(--chat-focus-ring)");
            expect({ selector: rule.selector, outline, shadow: rule.declarations.has("box-shadow") }).toEqual({ selector: rule.selector, outline: "var(--chat-focus-ring)", shadow: false });
        }
    });

    // These parts draw the ring away from the focused element (a row's bubble, a quote's body) or
    // take a click's ring back, so a focus rule may say none; any ring it draws is the token, set
    // apart only by its offset, and never a shadow.
    test.each(["components/attachments.partial.obs", "components/messageQuote.partial.obs", "components/messageRow.partial.obs", "components/messageRowBubble.partial.obs"])("%s draws any focus ring only with the shared ring", file => {
        const focusRules = readSheet(resolve(shell, file)).rules.filter(r => /:focus-visible|:focus(?![-\w])/.test(r.selector));

        expect(focusRules.some(rule => normalize(rule.declarations.get("outline") ?? "") === "var(--chat-focus-ring)")).toBe(true);
        for (const rule of focusRules) {
            const outline = normalize(rule.declarations.get("outline") ?? "none");
            expect({ selector: rule.selector, ring: outline === "none" || outline === "var(--chat-focus-ring)", shadow: rule.declarations.has("box-shadow") }).toEqual({ selector: rule.selector, ring: true, shadow: false });
        }
    });
});

// #endregion
