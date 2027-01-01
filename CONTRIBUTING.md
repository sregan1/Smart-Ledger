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

## The website

It's one page, `docs/index.html`, which uses the pictures in `docs/images`.  Open the file to see it.  When GitHub Pages is on for the `docs` folder of `main`, every push to `main` updates it.

## After a release

Save that version's made-up books, so every later version is tested against them:

```
node tests/SmartLedger.Tests/OldVersions/add.mjs 0.9.0
```

It runs the published version once, and keeps its books along with the totals its own reports showed.  `OldVersionTests` then opens them with the newest code, and every balance has to match to the cent.
