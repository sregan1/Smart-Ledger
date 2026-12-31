# Smart Ledger

Open source accounting for small consulting businesses.  It runs on your own computer, opens in your browser, and explains what it's doing in plain language.

> **Early development.  Don't rely on it for your books yet.**

## What works today

- Setup with a starting chart of accounts for a services business taxed as an S corporation
- Invoices and credit memos with your logo, PDFs, optional sales tax, and cash or accrual figures
- Customer payments, partial payments, credit, and bank deposits
- Expenses with split categories, receipts, vendors, credit cards, and transfers
- Bank and card imports from CSV, OFX, and QFX, with matching, duplicate detection, and rules
- Guided starting balances from your old books, including unpaid invoices and uncashed checks
- Reconciling against bank statements
- A Home page with cash, unpaid invoices, profit, and what needs attention, plus a month-end checklist
- Email with the PDF attached, through Microsoft 365 or any SMTP server, with your own wording
- Customers, services, and payment terms, with list import from QuickBooks Desktop
- Journal entries with templates, a plain-language preview, editing, voiding, and a full change history
- A closing date that locks finished periods
- Profit & Loss, Balance Sheet, aging, income by customer, expenses by vendor, trial balance, and general ledger, with cash or accrual figures, comparisons, drill-down, and PDF or Excel export
- Daily and on-demand backups, restore, and a "Verify books" health check
- A practice company with sample data, kept apart from your real books
- A Windows installer that updates in place and leaves your books alone when removed
- Company details and logo, sign-in, light and dark themes

See the [user guide](docs/USER-GUIDE.md) and the [accounting rules](docs/accounting-rules.md).

## Install it on Windows

There's no public release yet.  To build the installer yourself, install [Inno Setup 7](https://jrsoftware.org/isdl.php) and run `installer\build.ps1`.  It adds a Windows service that only this computer can reach.  See the [user guide](docs/USER-GUIDE.md#installing-and-updating) for updating, removing, and resetting a password.

## Run it from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and [Node.js](https://nodejs.org) 22.12 or later (24 LTS is used here; see `.nvmrc`).

```
cd web
npm ci
npm run build
cd ..
dotnet run --project src/SmartLedger.Server
```

Then open http://localhost:5185.  Run from source, your data is kept in the `data` folder, which Git ignores.

For live reload while working on the screens, keep the server running and run `npm run dev` in `web`.  Then open http://localhost:5173.

Run the tests with `dotnet test --solution SmartLedger.slnx`.

After changing the server's API, run `dotnet build`, then `npm run api:types` in `web`.

## License

[AGPL-3.0](LICENSE).  If you run a modified version as a service, you must offer its source to the people using it.  See [CONTRIBUTING.md](CONTRIBUTING.md) before sending changes.
