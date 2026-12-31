# Contributing

Thanks for helping.

**Outside contributions can't be merged yet.**  A contributor license agreement ([draft](CLA.md)) needs legal review first.  Issues and ideas are welcome now.

## Ground rules for changes

- Money is whole cents (`long`) in the database and `decimal` in C#.  Never floating point.
- Only `LedgerService` writes journal entries.
- Posted transactions are voided, never deleted.
- Every screen explains itself in plain language.  Help text lives in `web/src/help/`.
- Libraries must have MIT-style licenses.
- Anything that affects balances, sign-in, or backups comes with tests.  Work out expected amounts by hand, not by copying what the code returns.
- Builds have no warnings.

## Before you send a change

```
dotnet build
dotnet test --solution SmartLedger.slnx
cd web && npm run typecheck && npm run lint && npm run build
```
