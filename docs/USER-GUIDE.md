# Smart Ledger User Guide

This version covers your invoices, payments, deposits, credit memos, expenses, transfers, customers, vendors, services, accounts, journal entries, the trial balance, and backups.  Every page also has a help panel, and the Glossary explains accounting words.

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
5. Choose **Email**, check the message, and **Send**.  Or choose **Download PDF**, send it yourself, and choose **Mark as sent**.

An invoice counts as soon as it's saved.  On cash-basis reports, its income waits until you're paid.

Set your usual message and sales tax rate in **Settings**.

To fix an invoice, choose **Edit**.  To cancel it, choose **Void**: it stays on file but no longer counts.  If it was already paid, the payment is kept as unused credit.

## Email

Set this up once under **Settings**, then **Set up email**.  Afterwards, use **Send test**.

**Microsoft 365.**  An administrator registers Smart Ledger with Microsoft once:

1. At [entra.microsoft.com](https://entra.microsoft.com), choose **App registrations**, then **New registration**.  Name it Smart Ledger, for accounts in your organization only.
2. For **Redirect URI**, choose **Public client/native (mobile & desktop)** and enter the address shown on the Email page, exactly.
3. Copy the **Application (client) ID** and **Directory (tenant) ID** into Smart Ledger.
4. Under **API permissions**, add the Microsoft Graph delegated permission **Mail.Send**.
5. In Smart Ledger, choose **Sign in with Microsoft**.

Smart Ledger can send mail as you but can't read it.

**Another provider.**  Enter the SMTP server, port, user name, and password your provider gives you.  Gmail and many others need an *app password*.  For Microsoft 365, use the sign-in above: Microsoft is phasing out SMTP passwords.

You can change the standard wording for invoices and credit memos on the same page.  Every email is listed on its invoice, with whether it was sent.  If one says **May not have been sent**, the connection dropped partway: check before sending again.

## Payments

1. Open the invoice and choose **Receive payment**, or choose **New**, then **Payment**.
2. Enter the amount, date, and how they paid.
3. Check which invoices it's for.  The oldest are filled in first; change them if you need to.
4. **Save payment**.

**Checks** go to Undeposited Funds until you take them to the bank.  **ACH and wire** go straight to your bank account.  If a customer pays extra, it's kept as credit.  Use it from any of their unpaid invoices with **Apply credit**.

Refunding a customer isn't built yet.

## Deposits

After taking checks to the bank, choose **New**, then **Deposit**.  Tick the checks, and make sure the total matches your deposit slip.  Your books then show one amount, just like your bank statement.

A payment in a deposit is locked.  To change its amount, edit the deposit and untick it first.

## Credit memos

Use a credit memo to lower what a customer owes after billing.  Create it from **New**, then open it (or the invoice) and choose **Apply credit**.  You can use part of a credit now and the rest later.

*Example:* you billed 10 hours but worked 8.  Create a credit memo for 2 hours at the same rate, then apply it to the invoice.

## Expenses

1. Choose **New**, then **Expense**.
2. Choose who you paid and which bank account or card you used.
3. Choose a category and amount.  To cover several categories, **Split into another category**.
4. **Save expense**, then add a photo or PDF of the receipt if you have one.

For money that came back, such as a returned purchase, tick **This is a refund**.  Smart Ledger warns you if it looks like the same purchase was entered twice.

**Vendors** are the people you pay.  Give each a usual category to save time.  You can import them from QuickBooks: Vendor Center, then **Excel**, then **Export Vendor List**.

## Transfers

Use a transfer to move money between your own accounts.  These are never expenses:

| To record | From | To |
|---|---|---|
| Paying your credit card | Checking | Credit Card |
| Moving money to savings | Checking | Savings |
| Taking money out as an owner | Checking | Shareholder Distributions |
| Putting your own money in | Additional Paid-In Capital | Checking |

## Accounts

**Chart of accounts** lists the buckets your money is tracked in.  Add or rename accounts as you like.  Accounts are never deleted; turn off **Active** to hide one.

## Journal entries

1. Choose **New**, then **Journal entry**.
2. Pick an account on each line and enter a debit or a credit.  The totals must match.
3. Choose **What will this do?** to see the effect in plain language.
4. **Save**.

To fix a mistake, choose **Edit**.  To cancel an entry, choose **Void**: it stops counting but stays on file.

*Example:* your accountant tells you to record $1,200 of depreciation.  Debit **Depreciation** 1,200 and credit **Accumulated Depreciation** 1,200.

## Closing date

In **Settings**, lock everything through a date once a period is finished.  Changing a locked entry then asks for a reason, which is saved in **History**.

## Trial balance

Shows every account's balance on a date, counting income either when paid (cash) or when billed (accrual).  Total debits and credits must match.  Profit from earlier years appears in Retained Earnings.

## Backups

- A backup is made each day Smart Ledger runs.  **Back up now** makes one any time.
- **Download** copies to another drive or a private cloud folder.  Backups aren't encrypted.
- **Restore** replaces your books.  Your current books are saved first.
- **Verify books** checks that everything balances and the file is healthy.
