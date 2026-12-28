---
author: Daniel Hazelbaker
date_created: 2026-12-08
summary: >-
  Which field types return something different from FormatValue than from
  GetTextValue / GetHtmlValue, for a later cleanup of the FormatValue callers.
  Taken from a 2026-12-08 audit and must be rechecked before use.
contributors: []
---

# Field Types Where FormatValue Differs

> **Recheck this before acting on it.** These lists were made on 2026-12-08, before the `Control` parameter was removed from these methods in `837b9d754d`. The counts and the `FormatValue` table were checked against the code again on 2026-12-28, by reading it. Field types change, so confirm each one you rely on in `Rock/Field`.

## Summary

`FormatValue` and `FormatValueAsHtml` return a mix of text and HTML, depending on the field type. `GetTextValue`, `GetHtmlValue` and their condensed versions always return one or the other. This lists the field types where the two differ, so that the remaining `FormatValue` callers can be moved to the `Get` methods later without surprises.

This is what is left of a longer audit. The rest covered the `Control` versions of these methods and is done.

## What changes when a caller moves

A caller that moves from `FormatValue` to `condensed ? GetCondensedTextValue : GetTextValue` gets the same result for every type except these:

- **The 20 HTML types** now return plain text instead of HTML. This is what a text consumer wants, but anything that rendered the HTML loses it.
- **ConnectionTypeSettings and Lava** now return formatted text instead of the raw value. For Lava, use the `IEntityContextFieldType` overload to keep the entity merge field.
- **MediaSelector** is no longer HTML-encoded.
- **Condensed callers only**: the 26 "always non-condensed" types and Matrix / SocialMediaAccount / StructureContentEditor now return their condensed form (for most of them, the text truncated to `CondensedTruncateLength`).

A caller that moves from `FormatValueAsHtml` to `GetHtmlValue` / `GetCondensedHtmlValue` gets the same HTML for the 20 HTML types. For 106 of the 112 standard types it now gets **HTML-encoded** text where it used to get unencoded text (the other 6 are listed under "FormatValueAsHtml by field type"). The output looks the same unless the value contains `&`, `<`, `>` or quotes. One more catch for condensed callers: base `GetCondensedHtmlValue` does not truncate.

## FormatValue by field type

Covers the 166 concrete field types under `Rock/Field`. Abstract base classes are not counted.

| Behavior | Count | Types |
|---|---|---|
| **Standard text**: `condensed ? GetCondensedTextValue : GetTextValue` | 112 | All types not listed elsewhere in this table, including the 4 `UniversalItemFieldType` subclasses. |
| **No GetTextValue override**: raw / truncated, same as the Get methods | 5 | CodeEditor, Color, LavaCommands, Memo, RegistryEntry |
| **Raw value**: `FormatValue` returns the raw value while `GetTextValue` formats it | 2 | ConnectionTypeSettings, Lava (when called with an entity, Lava resolves the template instead) |
| **Always non-condensed text** (ignores `condensed`) | 26 | Asset, Campus, Email, KeyValueList, NoteTypes, PageReference, PhoneNumber, SSN, SlidingDateRange, Step, ValueFilter, ValueList, the 11 subclasses of `SelectFromListFieldType`, and the 3 subclasses of `EnumFieldType` |
| **HTML, condensed is HTML too** | 8 | CheckList, ColorSelector, ConditionalScale, Html, Image, Markdown, MediaElement, Rating (`GetHtmlValue` / `GetCondensedHtmlValue`) |
| **HTML always** (ignores `condensed`) | 3 | Matrix, SocialMediaAccount, StructureContentEditor |
| **HTML, condensed is plain or encoded text** | 9 | AudioFile, AudioUrl, BackgroundCheck (encoded text); VideoFile, VideoUrl (raw text); BinaryFile, File, Label (condensed text); UrlLink (raw URL when condensed or when `ShouldAlwaysShowCondensed` is set) |
| **Encoded text always** | 1 | MediaSelector |

20 types return HTML from non-condensed `FormatValue`.

## FormatValueAsHtml by field type

For 106 of the 112 standard types, `FormatValueAsHtml` returns **unencoded text**. The other 6 are Text and EncryptedText, which encode it, and the 4 `UniversalItemFieldType` subclasses, which use the `Get` methods.

| Type | Returns |
|---|---|
| Text, EncryptedText, CodeEditor, ValueFilter | `HtmlEncode( FormatValue )` |
| Email | `GetHtmlValue` (mailto link); the entity variant wraps `FormatValue` in `HtmlFormat` |
| Rating | star icon HTML; the entity variant calls the one without an entity |
| Lava | `FormatValue` unencoded, on purpose |
| UniversalItem subclasses | standard `GetHtmlValue` / `GetCondensedHtmlValue` |
| UrlLink, VideoFile, VideoUrl | `FormatValue`, HTML-encoded when condensed |
| everything else | base: `FormatValue` as it is, so HTML for the HTML types and unencoded text for the rest |
