# Smart Ledger

Open source accounting for small consulting businesses.  It runs on your own computer, opens in your browser, and explains what it's doing in plain language.

Screenshots, guides, and help are at [vivityapps.com](https://vivityapps.com/?utm_source=github&utm_medium=referral&utm_campaign=readme).

### [Download for Windows](https://github.com/sregan1/Smart-Ledger/releases/latest/download/SmartLedger-Setup.exe)

Open the file and approve the Windows prompt.  It installs, starts, and opens in your browser.  To update or reinstall later, do the same again.  Your books stay where they are.

The installer isn't signed yet, so Windows may warn you about it.  If you downloaded it from the link above, choose **More info**, and **Run anyway**.  It needs 64-bit Windows, and an administrator to approve it.

### Download for Mac (preview): [Apple chips](https://github.com/sregan1/Smart-Ledger/releases/latest/download/SmartLedger-Mac-Apple.dmg) or [Intel](https://github.com/sregan1/Smart-Ledger/releases/latest/download/SmartLedger-Mac-Intel.dmg)

Open the file, drag Smart Ledger onto **Applications**, and open it from there.  Your Mac will stop it the first time, because it isn't signed with a paid Apple account.  Choose **Done**, then go to **System Settings**, **Privacy & Security**, and **Open Anyway**.  It needs macOS 14 or later.  It passes the same tests as on Windows, but few people have used it yet.

> **Early development.**  Keep your current accounting software running beside it until you've compared the two.

![Home, with cash in the bank, what customers owe, profit this year, and a list of what needs attention](docs/images/home.png)

| | |
|---|---|
| ![An unpaid invoice, with buttons to send a reminder or receive a payment](docs/images/invoice.png) | ![Bank activity, with three lines to review.  One has the same amount as an unpaid invoice](docs/images/bank.png) |
| ![A guided step asking "What are you billing for?"](docs/images/guide.png) | ![Profit & Loss for three months, compared with the same months a year earlier](docs/images/profit-and-loss.png) |

These show the practice company that comes with it.  The [user guide](docs/USER-GUIDE.md) has more.

## What works today

- Setup with a starting chart of accounts for a services business: sole proprietor, partnership, S corporation, or C corporation
- Invoices and credit memos with your logo, a PDF preview before you save, optional sales tax, and cash or accrual figures
- Estimates that become a project, one invoice, or staged invoices
- Projects billed hourly, by fixed fee, or by monthly retainer, with a timer and a weekly timesheet
- Invoices made from unbilled time and costs, with nothing billed twice
- Recurring invoices, made on schedule for you to check and send
- Recurring expenses that recognize each charge, and tell you when one is missing or its price changes
- Customer statements by PDF or email, for one customer or many at once
- Late-payment reminders, written for you, with a warning when the payment may already be in
- An optional link to pay online on invoices and emails, from any payment company
- Late fees, and write-offs for invoices that won't be paid
- Customer payments, partial payments, credit, refunds, and bank deposits
- Expenses with split categories, receipts, vendors, credit cards, and transfers
- Receipts read on your own computer, from PDFs or photos, and matched to their charges
- 1099 totals to hand to a filing service
- Bills to pay later, with part payments, vendor credits, and an unpaid bills report
- An equipment list with each year's depreciation, matched to your Balance Sheet
- Loans, with each payment split into interest and principal
- Pay runs from your payroll provider, checked before they're saved, with officer wages kept apart
- Bank and card imports from QFX, QBO, OFX, and CSV, with matching, duplicate detection, and rules that suggest or add lines by themselves
- An optional bank connection that brings in new activity each day, through [SimpleFIN Bridge](https://beta-bridge.simplefin.org/)
- Guided starting balances from your old books, including unpaid invoices and uncashed checks
- Move from QuickBooks Online with the file it exports, checked against its own Balance Sheet (new)
- One file to move from QuickBooks Desktop: lists, starting balances, and history from a portable company file, checked against QuickBooks to the cent
- Reconciling against bank statements
- Guided steps for common jobs: bill a customer, record a payment, sort bank activity, pay a credit card, close the month, send your accountant the year
- Search for any invoice, estimate, customer, project, vendor, account, or page
- A Home page with cash, unpaid invoices, profit, and what needs attention, plus a month-end checklist
- Email with the PDF attached, through Microsoft 365 or any SMTP server, with your own wording
- Customers, services, and payment terms, with list import from QuickBooks Desktop
- Journal entries with templates, a plain-language preview, editing, voiding, and a full change history
- A closing date that locks finished periods
- Profit by project, with what you earn for each hour
- Tags that split your profit by parts of your business, as classes do in QuickBooks
- A yearly budget, with budget vs. actual and a warning when a category goes over
- A tax summary by line of Schedule C, Form 1065, Form 1120-S, or Form 1120
- Profit & Loss, Balance Sheet, cash flow, aging, income by customer, expenses by vendor, trial balance, and general ledger, with cash or accrual figures, comparisons, drill-down, and PDF or Excel export
- Saved reports whose dates move along by themselves, and sets of them that download together
- A list of likely mistakes in your old books, to fix or mark as fine one at a time
- A year-end file for your accountant, who can send changes and questions back in Excel
- A guided move from QuickBooks, with a dated checklist that compares both sets of totals
- Daily and on-demand backups, a checked copy on another drive or OneDrive, restore, and a "Verify books" health check
- A practice company with sample data, kept apart from your real books
- Runs on Windows and Mac, updates in place, and leaves your books alone when removed
- Separate sign-ins for the people who share the computer
- Company details and logo, light and dark themes

See the [user guide](docs/USER-GUIDE.md), the [accounting rules](docs/accounting-rules.md), and [how it compares with QuickBooks](docs/QUICKBOOKS-COMPARISON.md).

## Your data

Your books stay on your computer, and only that computer can open Smart Ledger.  There's no account, tracking, or advertising.  It goes online only to look for a new version, which you can turn off, to send email you've set up, and to get bank activity if you connect your bank.  To report a security problem, see [SECURITY.md](SECURITY.md).

## Build the downloads

Most people only need the download above.  To build it yourself, install [Inno Setup 7](https://jrsoftware.org/isdl.php) and run `installer\build.ps1`.  It adds a Windows service that only this computer can reach.  On a Mac, run `npm ci` and `npm run build` in `web`, then `installer/mac/build.sh`.  See the [user guide](docs/USER-GUIDE.md#installing-and-updating) for updating, removing, and resetting a password.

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

Retake every picture in `docs/images` with `npm run screenshots` in `web`.  It needs Windows and Microsoft Edge, and uses only made-up companies.

After changing the server's API, run `dotnet build`, then `npm run api:types` in `web`.

## License

[AGPL-3.0](LICENSE).  If you run a modified version as a service, you must offer its source to the people using it.  See [CONTRIBUTING.md](CONTRIBUTING.md) before sending changes.

Smart Ledger comes with no warranty, and nothing in it is accounting, tax, or legal advice.  Check your numbers with your accountant.

Smart Ledger isn't connected with or endorsed by Intuit.  QuickBooks is a trademark of Intuit Inc.
