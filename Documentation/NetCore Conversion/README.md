# .NET Core Conversion

Working documents for converting Rock from .NET Framework and EF6 to .NET Core and EF Core. They track what is left to do and are updated as the work goes on. They are not reference documentation for how Rock works; that lives in [docs](../../docs/README.md).

| File | What it tracks |
|---|---|
| [gap-audit.md](gap-audit.md) | Features that work on .NET Framework but are missing, stubbed or broken on .NET Core, in priority order. |
| [review-inventory.md](review-inventory.md) | Code inside `REVIEW_` conditionals: stubs, converted code that has not been confirmed on .NET Core, and .NET Framework code with no .NET Core side yet. |
| [field-type-format-value-audit.md](field-type-format-value-audit.md) | Field types where `FormatValue` returns something different from the `Get` methods. Recheck before use. |

## When to remove this directory

This directory is temporary. Delete it once both of these are true:

- The EF Core conversion is done.
- No `REVIEW_NETFRAMEWORK` or `REVIEW_NET` conditionals remain in the code.

To check for remaining conditionals:

```
git grep -nE "^\s*#(el)?if.*\bREVIEW_" -- "*.cs"
```
