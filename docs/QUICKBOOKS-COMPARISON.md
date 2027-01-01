# Smart Ledger and QuickBooks, feature by feature

**Last updated:** January 1, 2027, at version 0.10.0

What QuickBooks does, and where Smart Ledger stands.  It covers QuickBooks Desktop (Pro, Premier, and Enterprise) and QuickBooks Online.  Smart Ledger is for small, services-only businesses, so matching everything isn't the goal.

## How to keep this current

- **Finished something?**  Move its row to "What we have," and change the date above.
- **New idea?**  Add it to "Should add" with a priority, or to "Shouldn't build" with a reason.
- **Changed your mind?**  Move the row, and say why.

Priorities: **Now** is being built.  **Next** is wanted soon.  **Later** is useful, but nobody is stuck without it.  **If asked** waits until a real user needs it.

## What we have

"Partly" means the everyday part works, and the note says what's missing.

### Money in

| QuickBooks feature | Smart Ledger | Notes |
|---|---|---|
| Invoices, with logo and PDF | Yes | PDF preview before saving |
| Credit memos and refunds | Yes | |
| Link to pay online | Partly | A link you paste in, from any payment company.  You record the payment yourself |
| Late fees and bad debt write-offs | Yes | You add each fee.  QuickBooks can add them to every late invoice at once |
| Purchase order numbers | Yes | On invoices and estimates |
| Estimates and progress invoicing | Yes | Turn into a project, one invoice, or stages |
| Recurring invoices | Yes | Made for you to check, never sent by themselves |
| Payments, partial payments, and deposits | Yes | |
| Customer statements | Yes | One customer or many |
| Payment reminders | Yes | Warns if the payment may already be in |
| Emailing invoices | Yes | Microsoft 365 or any SMTP server |
| Sales tax | Partly | One rate per invoice.  No rates by place, and no report for filing |
| Sales receipts | Yes | The work and the payment on one form |
| Custom fields | Yes | Up to five each for customers, projects, and invoices, searchable, and printed if you choose |
| Invoice design | Yes | Three layouts, your own color and logo, and a choice of columns.  No drag-and-drop designer |

### Money out

| QuickBooks feature | Smart Ledger | Notes |
|---|---|---|
| Expenses, checks, and card charges | Yes | Split across categories, with receipts attached |
| Receipts matched to card charges | Yes | Reads PDFs and photos on your own computer, and suggests the charge |
| Vendors and vendor refunds | Yes | |
| Bills to pay later | Yes | Part payments, several bills at once, and an unpaid bills report.  Bank activity recognizes the payment |
| Vendor credits | Yes | |
| Recurring expenses | Yes | Waits for the real charge, or records it on its date.  Says when one is missing or its price changes |
| Equipment and depreciation | Yes | A list matched to the Balance Sheet, a yearly entry to approve, and sales with their gain or loss |
| Loan payments | Yes | Each payment is split into interest and principal, and the balance is compared with the lender's statement |
| Recording payroll from a provider | Yes | One form for each payday, checked before it's saved.  Recognizes the tax withdrawals |
| Transfers and card payments | Yes | |
| Costs billed to a customer, with markup | Yes | From expenses and bills |
| 1099 vendors and totals | Yes | A list for a filing service.  It never files the forms |

### Banking

| QuickBooks feature | Smart Ledger | Notes |
|---|---|---|
| Bank and card files (QFX, QBO, OFX, CSV) | Yes | Finds duplicates |
| Live bank connections | Yes | Optional, through SimpleFIN Bridge, a separate company with a small fee.  Once a day, read only, and you approve everything |
| Bank rules | Yes | Suggest, or add by themselves |
| Matching to invoices and expenses | Yes | |
| Reconciling | Yes | |

### Time and projects

| QuickBooks feature | Smart Ledger | Notes |
|---|---|---|
| Timer and weekly timesheet | Yes | One person |
| Billing from time and costs | Yes | Nothing is billed twice |
| Job costing and project profit | Yes | Includes what you earn per hour |
| Retainers and fixed fees | Yes | QuickBooks has no built-in monthly hours allowance |

### Books and reports

| QuickBooks feature | Smart Ledger | Notes |
|---|---|---|
| Chart of accounts and journal entries | Yes | Entry templates, with a plain-language preview |
| Classes, called tags here | Yes | A Profit & Loss column for each.  Paychecks and depreciation have no tag |
| Cash and accrual reports | Yes | Switch on any financial report |
| Profit & Loss, Balance Sheet, and cash flow | Yes | Comparisons and drill-down |
| Unpaid invoices and bills by age, by customer, by vendor, trial balance, and general ledger | Yes | |
| Budgets, and budget vs. actual | Yes | One budget a year |
| Closing date and audit trail | Yes | |
| Tax line mapping | Yes | Schedule C, and Forms 1065, 1120-S, and 1120 |
| Saved (memorized) reports | Yes | Dates that move along, your choice of columns, and sets that download together |
| PDF and Excel export | Yes | |
| Accountant's copy | Yes | One file with the year's reports and a workbook for changes.  You approve each change they send back, and can keep working meanwhile |
| Report customization | Yes | Design your own by customer, vendor, project, category, tag, or amount, with the grouping and columns you want.  Sets go by email when you press Send, not on a schedule |

### Setup and safety

| QuickBooks feature | Smart Ledger | Notes |
|---|---|---|
| Customer, vendor, and service list import | Yes | |
| Opening balances and history import | Yes | From a QuickBooks Desktop portable file (.QBM) or a report.  Tried with real books, and every year's profit matched to the cent |
| Moving from QuickBooks Online | Yes, new | From the Excel files it exports, checked against its own Balance Sheet.  Built with made-up files, so not yet tried with a real company |
| Cleaning up old mistakes | Yes | Lists the likely ones, with what to do about each.  QuickBooks has this only for accountants |
| Guided move from QuickBooks | Yes | A dated checklist that compares the two sets of totals |
| Backup, restore, and verify | Yes | |
| Scheduled backups to another drive or OneDrive | Yes | Checked after each copy, and can be locked with a password |
| Sample company | Yes | |
| Runs on a Mac | Yes, preview | Apple chips and Intel.  Tested on real Macs by GitHub, and waiting for people to use it |
| Update notices | Yes | Tells you, and leaves the installing to you |
| Search | Yes | |

### Ours, not QuickBooks'

- Free and open source, with your books on your own computer and no subscription.
- Every page explains itself, and guides walk you through common jobs.
- Separate sign-ins for the people who share one computer, with History showing who did what.

## Missing, and we should add

| Feature | Priority | Why, and what it takes |
|---|---|---|
| Sales tax report | Later | What's owed by period.  Only matters if you charge it |
| Accountant sign-in | If asked | Sending a file both ways does the job for now |
| Use from a phone or another computer | Later | Needs hosting, HTTPS, and two-step sign-in |
| Printed checks | If asked | Check stock is picky about alignment |
| Permissions for each user | If asked | Everyone who signs in can see and change the books |
| Mileage | If asked | A simple log and the yearly rate |
| Online payments that record themselves | If asked | Needs an account with one payment company, and a way for it to reach your computer |

## Missing, and we shouldn't build

Any of these can move up if there's a good reason.

| Feature | Why not | Do this instead |
|---|---|---|
| Payroll calculation and filing | Tax rules change constantly in every state, and a mistake brings penalties | Use a payroll service, and record each payday from its summary |
| Filing taxes, 1099s, or sales tax | Needs government approval and yearly upkeep | Export the totals to a filing service or accountant |
| Processing card payments ourselves | Security rules, fraud, and licensing | Link to a payment company |
| Inventory, assemblies, barcodes, and warehouses | Not for a services business, and it touches every part of the books | A product built for stock |
| Purchase orders, sales orders, and packing slips | Only useful with inventory | |
| Price levels and pricing rules | Built for product catalogs | Set a rate per project |
| Point of sale and online store syncing | Retail, not consulting | |
| More than one currency | Changes every total, report, and test.  Few small U.S. consultants need it | Record the U.S. dollar amount |
| Several companies combined in one report | A large-company need | Keep separate books |
| Automatic revenue recognition | For larger companies on the accrual basis | A journal entry template |
| Business loans, checking accounts, and cards | We're not a bank | |
| Email marketing and sales pipelines | Good tools already exist | |
| Paid bookkeepers and tax experts | A service, not software | Your accountant |
| AI that changes the books without asking | Accuracy comes first | Suggestions that you confirm |
| Reading a QuickBooks company file (.QBW) or backup (.QBB) directly | It's a closed format that only QuickBooks opens | Make a portable file (.QBM), or import its reports |

## About the QuickBooks side

Intuit moves features between plans and changes them often, so check its site before relying on a detail here.  Intuit stopped selling new U.S. subscriptions to Desktop Pro, Premier, and Mac after September 30, 2024.  Enterprise and Online are still sold.

Sources, read December 31, 2026:

- [Compare Desktop Pro, Premier, and Enterprise](https://quickbooks.intuit.com/desktop/enterprise/compare-enterprise-vs-pro-premier/)
- [QuickBooks Online plans](https://quickbooks.intuit.com/pricing/)
- [QuickBooks Online Advanced](https://quickbooks.intuit.com/learn-support/en-global/help-article/accounting-bookkeeping/everything-need-know-quickbooks-online-advanced/L328AcrZR_ROW_en)
- [Desktop products no longer sold](https://quickbooks.intuit.com/r/whats-new/quickbooks-desktop-stop-sell/)
- [Intuit's AI agents](https://quickbooks.intuit.com/learn-support/en-us/help-article/alerts-notifications/innovations-ai-agents-coming-quickbooks-online/L3AxZPc8R_US_en_US)
