# CLAUDE.md — Rock RMS Development Guidelines

## Project Overview

Rock RMS is an open-source church management system. The codebase is C# (.NET) + TypeScript/Vue 3.
- **Obsidian** = the Vue 3 + C# block framework replacing legacy WebForms (.ascx) blocks.
- **Lava** = Rock's DotLiquid-based templating language.
- **WebForms** = legacy ASP.NET block system being phased out.

---

## The Prime Directive

**Follow established patterns in the existing codebase.** Do not invent your own patterns. If you are aware of an alternative or newer pattern, state it explicitly but default to what already exists.

---

## When the Request Is Ambiguous

Before implementing, if the request has multiple reasonable interpretations, **stop and ask**. Don't silently pick.

- State assumptions you're making so the user can correct them.
- If you see two or more ways to read the task (e.g., "make it faster" could mean latency, throughput, or perceived UX), present the options and ask which one matters.
- If a simpler approach than what was asked fits the goal, say so before coding it the long way.

This does **not** apply to questions already settled by Rock conventions (rules, skills, or memory). Ask about **goals and scope**, not about conventions — looking up the answer yourself is faster than a round-trip.

---

## Project Architecture

| What you're creating | Where it goes |
|---|---|
| C# block class | `Rock.Blocks/[Domain]/` |
| ViewModels / bags | `Rock.ViewModels/Blocks/[Domain]/[BlockName]/` |
| Obsidian Vue component | `Rock.JavaScript.Obsidian.Blocks/src/[Domain]/` |
| Obsidian partials | `Rock.JavaScript.Obsidian.Blocks/src/[Domain]/[blockName]/` |
| Entity model | `Rock/Model/[Domain]/[EntityName]/` |
| Enums | `Rock.Enums/[Domain]/` |
| Migrations | `Rock.Data.Migrations/Migrations/Version x.y/` (SQL migrations; use the `/migration` skill) |
| SystemGuid constants | `Rock/SystemGuid/` |

---

## Critical Rules

- **Never break backward compatibility** unless explicitly instructed.
- Use `RockDateTime` instead of `DateTime`. Format as ISO 8601: `RockDateTime.ToString("s")`.
- Do not add optional parameters that change a public method's signature — add a new overload and keep the original intact. (Plugins are not recompiled as often as core.)
- `System.Web` is the enemy: wrap any usage in `#if NETFRAMEWORK` (or `#if REVIEW_NETFRAMEWORK`, see below) blocks. Obsidian blocks and shared code must not reference `System.Web`.
- **Framework conditional compilation:** for .NET Framework vs .NET Core code, the only valid `#if` symbols are `NETFRAMEWORK`, `NET`, `REVIEW_NETFRAMEWORK` and `REVIEW_NET`. Do not use `WEBFORMS`, `REVIEW_WEBFORMS`, or version symbols like `NET472_OR_GREATER` / `NET6_0_OR_GREATER` for this.
  - `REVIEW_NETFRAMEWORK` compiles exactly like `NETFRAMEWORK`, and `REVIEW_NET` exactly like `NET`. The `REVIEW_` prefix only tells people and AI that the code still needs a look during the .NET Core conversion.
  - Use `NETFRAMEWORK` for WebForms code that is confirmed abandoned in .NET Core, and `NET` for code confirmed working on the .NET Core build.
  - Use `REVIEW_NETFRAMEWORK` / `REVIEW_NET` for code that compiles but is not fully tested, or that has no .NET Core variant yet. Change it to the plain symbol once it has been confirmed.
  - **When you change code inside one of these `#if` blocks, check the other side too.** The other side is the `#else`, or a separate block nearby for the other framework. This applies whichever side you change. If there is no other side, there is nothing to check. Otherwise, do one of these:
    1. **Make the same change on the other side and confirm it is correct.** Reading the code is enough for a simple change, such as throwing a different exception type. A change that depends on how the code behaves at runtime needs a unit or integration test that runs on that framework, or a manual run on it.
    2. **Confirm the change only affects the side you edited**, and say why in your summary.
    3. **If you can't do either, mark the block for review.** Still make the change on the other side if you can write it, even though it isn't confirmed. Then change `NETFRAMEWORK` to `REVIEW_NETFRAMEWORK`, or `NET` to `REVIEW_NET`, and say in your summary what still needs checking.
  - A successful build only shows that the code compiles, and only for the frameworks the project's `.csproj` targets. In a project that only targets `net472`, the .NET side is never compiled. A change that depends on runtime behavior still needs a test or a manual run, even if it builds.
  - Do not remove an existing `REVIEW_` prefix just because your own change was confirmed. The rest of the block may still need a look.
- Do not use delimiters for persisting configuration — use **JSON**.
- All page parameters (query string params) must be **PascalCase** (e.g., `AccountId`).
- Be intentional with `public`. Prefer `internal`, `protected`, or `private` to reduce breaking-change risk.
- Avoid `lock()` without first consulting the prompter. Use database-level unique constraints instead — clustered/web-farm environments make in-process locking unreliable.
- When passing custom objects to Lava, use `LavaDataObject` (not `RockDynamic`). Name custom Lava objects with an `Info` suffix (e.g., `CampusInfo`).
- Avoid `Guid` in LINQ `.Where()` clauses when `Id` is available (e.g., from cached items).
- Do not declare class variables on singletons — not thread-safe. Rock has many singletons (Workflow Actions, FieldTypes, Cache types, etc.).

---

## Naming Conventions

**C#:** PascalCase for classes/methods, camelCase for variables/params, `I` prefix for interfaces, underscore prefix for private fields (no Hungarian notation). Meaningful names — no abbreviations, no single-char variables (except `i` in loops).

**TypeScript:** PascalCase for classes/interfaces/enums/types, camelCase for functions/variables/params/**filenames**. The leading-underscore convention (`_unusedArg`) silences the unused-vars warning; do not use `_` as a general private-field marker. See `.claude/rules/obsidian-conventions.md` for the full Obsidian/TypeScript style guide.

---

## Booleans

- Names must answer a question: `IsActive`, not `Active`; `IsCategoryFieldVisible`, not `ShowCategoryField`.
- For Obsidian components, the **default value must be `false`** and the name must reflect that default (e.g., `IsPanelShown = false` for a normally-hidden panel).
- `Has` is acceptable instead of `Is` when it reads more naturally.

---

## Code Style

- Always use braces — even for single-line `if`, `for`, `else`.
- Use early returns to avoid nested `if` statements.
- Use variables to document intent of complex conditions rather than inline logic.
- Use `var` for consistency (except when the type cannot be inferred).

---

## Engineering Notes

When code is confusing or non-obvious, add a note explaining **why**:

```
/*
    3/5/26 - CLAUDE

    <Why this code exists or why this change was made.>

    Reason: <One-line summary for scanning.>
*/
```

---

## Copyright Headers

Always include the appropriate copyright header at the top of every new file. See `.claude/rules/code-conventions.md` for the exact templates.

---

## Commit Messages

Commits use `+` (release notes) or `-` (trivial):

### Release note commits (`+`)

```
+ ([Domain]) [Message]. (Fixes #0000)
```

**Domain** must be exactly one of the following (wrapped in parentheses):
`AI`, `API`, `CMS`, `Check-in`, `Communication`, `Connection`, `Core`, `CRM`, `Engagement`, `Event`, `Farm`, `Finance`, `Group`, `Lava`, `LMS`, `Mobile`, `Prayer`, `Reporting`, `Workflow`, `Other`
Use only these domains.

**Starting word determines classification:**

| Starting Word | Classification |
|---|---|
| `Fixes` / `Fixed` | Bug Fix |
| `Improve` / `Improved` / `Updated` | Improvement |
| `Add` / `Added` | New Feature |

The message should be descriptive enough to serve as the full release note text. Append `(Fixes #0000)` if it resolves a tracked issue.

### Examples

```
+ (Core) Fixed the friendly schedule text display for single-date schedules. (Fixes #6694)
+ (Finance) Added support for ACH refunds on the NMI gateway.
+ (CRM) Improved the duplicate detection merge process to preserve giving records.
- Fixed typo in variable name.
- Removed unused using statement.
```
