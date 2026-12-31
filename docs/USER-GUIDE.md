# Smart Ledger User Guide

This version covers your invoices, credit memos, customers, services, accounts, journal entries, the trial balance, and backups.  Every page also has a help panel, and the Glossary explains accounting words.

## First run

1. Enter your company name and the date your books begin.
2. Choose a user name and a password of at least 12 characters.  **There's no password reset yet**, so keep it somewhere safe.
3. Follow the checklist on the Home page.

## Customers and services

**Customers** are the people you bill.  **Services** are what you sell, with your usual rate and the income account it counts toward.  Add them with **New**, or import them.  Nothing is deleted; turn off **Active** instead.

### Import from QuickBooks Desktop

- **Customers:** Customer Center, then **Excel**, then **Export Customer List**.  Save as CSV.
- **Services:** **Lists**, then **Item List**, then **Excel**, then **Export All Items**.  Save as CSV.

In Smart Ledger choose **Import list** and pick the file.  Check which column is which and review the preview before importing.  Import only adds new names.  Balances aren't imported.

Payment terms are managed in **Settings**.

## Invoices

1. Choose **New**, then **Invoice**.
2. Pick the customer.  Their address, terms, and due date fill in.
3. Add a line for each thing you're billing.  Choosing a service fills in its rate.  For a discount, use a quantity of -1.
4. Choose **What will this do?** to see the effect, then **Save invoice**.
5. **Download PDF**, send it to your customer, and choose **Mark as sent**.

An invoice counts as soon as it's saved.  On cash-basis reports, its income waits until you're paid.

Set your usual message and sales tax rate in **Settings**.

To fix an invoice, choose **Edit**.  To cancel it, choose **Void**: it stays on file but no longer counts.  If it was already paid, the payment is kept as unused credit.

## Credit memos

Use a credit memo to lower what a customer owes after billing.  Create it from **New**, then open it (or the invoice) and choose **Apply credit**.  You can use part of a credit now and the rest later.

*Example:* you billed 10 hours but worked 8.  Create a credit memo for 2 hours at the same rate, then apply it to the invoice.

## Accounts

**Chart of accounts** lists the buckets your money is tracked in.  Add or rename accounts as you like.  Accounts are never deleted; turn off **Active** to hide one.

## Journal entries

1. Choose **New**, then **Journal entry**.
2. Pick an account on each line and enter a debit or a credit.  The totals must match.
3. Choose **What will this do?** to see the effect in plain language.
4. **Save**.

To fix a mistake, choose **Edit**.  To cancel an entry, choose **Void**: it stops counting but stays on file.

*Example:* you put $5,000 of your own money into the business.  Debit **Checking** 5,000 and credit **Additional Paid-In Capital** 5,000.

## Closing date

In **Settings**, lock everything through a date once a period is finished.  Changing a locked entry then asks for a reason, which is saved in **History**.

## Trial balance

Shows every account's balance on a date, counting income either when paid (cash) or when billed (accrual).  Total debits and credits must match.  Profit from earlier years appears in Retained Earnings.

## Backups

- A backup is made each day Smart Ledger runs.  **Back up now** makes one any time.
- **Download** copies to another drive or a private cloud folder.  Backups aren't encrypted.
- **Restore** replaces your books.  Your current books are saved first.
- **Verify books** checks that everything balances and the file is healthy.
