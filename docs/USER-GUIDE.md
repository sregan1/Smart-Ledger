# Smart Ledger User Guide

This version covers your invoices, payments, deposits, credit memos, expenses, transfers, bank imports, reconciling, customers, vendors, services, accounts, journal entries, reports, and backups.  Every page also has a help panel, and the Glossary explains accounting words.

## Installing and updating

1. [Download the installer](https://github.com/sregan1/Smart-Ledger/releases/latest/download/SmartLedger-Setup.exe) and open it.
2. The installer isn't signed yet, so Windows may warn you about it.  Only continue if you downloaded it from this project's Releases page.  Then choose **More info**, and **Run anyway**.
3. Approve the Windows prompt.  An administrator has to, because Smart Ledger runs in the background as a service.

That's all.  Smart Ledger opens in your browser when it's ready.  Later, open it from the Start menu, or go to http://localhost:5185.  It works only from this computer.

**To update**, download and open the newer installer.  Your books are backed up first if the new version changes how they're stored.

**To remove it**, use Windows Settings, then Apps.  Your books and backups stay in `C:\ProgramData\SmartLedger`, which only administrators can open.  Delete that folder yourself if you no longer need them.

**Moving to another computer?**  Download a backup from **Backups**, install Smart Ledger there, and restore it.

## Forgot your password?

You need to be an administrator on this computer.

1. Right-click the Start button, and choose **Terminal (Admin)**.
2. Paste this line, and press Enter: `& "C:\Program Files\Smart Ledger\SmartLedger.Server.exe" reset-password`
3. Type the new password twice.

## First run

1. Enter your company name and the date your books begin.
2. Choose a user name and a password of at least 12 characters.
3. Follow the checklist on the Home page.

## Try the practice company first

Choose **Practice company** at the bottom of the menu.  It opens in its own tab at http://localhost:5186, with sample customers, invoices, and bank activity, plus a short list of things to try.

- Nothing there touches your real books, and it can't send email.
- It has no sign-in, so don't enter anything private.
- **Start over** in the yellow bar brings back fresh sample data.

## Starting balances

Moving from QuickBooks?  Once your old year is final, open **Settings**, then **Starting balances**.

1. In QuickBooks, print the **Balance Sheet** as of the day before your new books begin.  Choose the **Cash** basis.
2. Type each balance as the report shows it.  Both sides should match.
3. List checks that hadn't been cashed and deposits still on their way.
4. Add each unpaid invoice with its original number and dates.
5. Compare the Balance Sheet in Smart Ledger with the old one, then lock the old year.

*Example:* a $2,000 invoice from November is paid in January.  On the cash basis, it's January income in your new books.

Until then, you can already record new transactions.  Reconcile only after the starting balances are in.

## Home and the month-end checklist

**Home** shows your cash, what customers owe, this year's profit, and a list of what needs your attention.

Once a month, open **Month-end checklist** and work from the top: bill finished work, review bank lines, record deposits, reconcile, fix anything uncategorized, and read your Profit & Loss.  Then **Lock** the month so it can't change by accident.

## Customers and services

**Customers** are the people you bill.  **Services** are what you sell, with your usual rate and the income account it counts toward.  Add them with **New**, or import them.  Nothing is deleted; turn off **Active** instead.

### Import from QuickBooks Desktop

- **Customers:** Customer Center, then **Excel**, then **Export Customer List**.  Save as CSV.
- **Services:** **Lists**, then **Item List**, then **Excel**, then **Export All Items**.  Save as CSV.

In Smart Ledger choose **Import list** and pick the file.  Check which column is which and review the preview before importing.  Import only adds new names.  Balances aren't imported.

Payment terms are managed in **Settings**.

## Estimates

An estimate tells a customer what the work will cost before you start.  It never changes your books.

1. Choose **New**, then **Estimate**.  It's the same form as an invoice, with a **Good through** date instead of a due date.
2. Email it, or download the PDF.  The PDF has a place for the customer to sign.
3. When you hear back, open the estimate and choose **Accepted** or **Declined**.

Once it's accepted, choose what happens next:

- **Create an invoice** bills it straight from the estimate: all of it, a percentage, or an amount.  Come back for the next stage whenever you're ready.  For the last one, choose **All that's left**, and the invoices add up to the estimate exactly, including sales tax.
- **Set up a project** lets you track time and costs on the work.  You then bill it from **Unbilled work**.

An estimate can be one or the other, so the same work is never billed twice.  Once it's invoiced, it can't change; void its invoices first.  If you change an estimate the customer already accepted, it goes back to waiting for an answer.

For extra work the customer adds later, put a separate line on the invoice.  It doesn't count against the estimate.

## Projects

A project is one job for one customer.  Add one from **New**, then **Project**, and choose how it's billed:

| How it's billed | Use it when |
|---|---|
| By the hour | You bill the hours you track.  A project rate replaces each service's own rate |
| Fixed fee | You agreed on one price, billed all at once or in stages |
| Monthly retainer | The customer pays the same every month, usually for a number of hours |
| Not billed | It's your own work, such as marketing |

On invoice and expense lines, choose the project the line belongs to.  The project page then shows what you've invoiced and what the job has cost.

*Example:* you hire a designer for $400 to help with the Globex website.  On that expense, choose the Globex website project.  The cost shows on the project page, and your books are the same as before.

When a job is done, choose **Edit** and tick **This project is finished**.

## Time

There are three ways to record time, and all of them go to the same list:

- **The timer**, at the top of every page.  It keeps running if you close the browser.  If it runs for more than 8 hours, it asks how long you really worked.
- **Week**, on the **Time** page.  Type into a box, and it saves when you leave it.  Last week's projects are there already.
- **Add time**, for one entry with notes.

You can type 1:30, 1.5, 1h 30m, or 90m.  They all mean the same thing.

**Rounding:** at the bottom of the Time page, you can round billed time up to 6 or 15 minutes per entry.  What you really worked is kept as well.

*Example:* with 15-minute rounding, a 20-minute call is billed as half an hour, and still shows as 0:20 worked.

Give a project an **hours budget** to be warned when it reaches 80% and 100%.

## Billing your work

**Unbilled work** lists the time, costs, and fees waiting for each customer.

1. Choose the customer.  Everything is ticked for you, except fixed fees and months that aren't over.
2. To stop at a certain day, such as the end of last month, use **Tick everything through**.
3. Choose how to show time on the invoice: one line per service, per project, or per entry.
4. Choose **Continue to invoice**, check it, and save.

**Fixed fees:** bill the whole fee, a percentage, an amount, or all that's left.  You can't bill more than the fee by accident.  If you type a line on a fixed-fee project yourself, it counts toward the fee unless you untick **Part of this project's fixed fee**.

**Retainers:** hours beyond what the month includes are offered here at the project's rate.

Once work is on an invoice, it's locked.  Remove the line, or void the invoice, and the work comes back to be billed again.

*Example:* you worked 3 calls of 20 minutes at $150 an hour.  That's exactly 1 hour, so the invoice says $150.00.  Rounding each call first would have made it $149.99.

## Invoices

1. Choose **New**, then **Invoice**.
2. Pick the customer.  Their address, terms, and due date fill in.
3. Add a line for each thing you're billing.  Choosing a service fills in its rate.  For a discount, use a quantity of -1.
4. Choose **What will this do?** to see the effect, then **Save invoice**.
5. Choose **Email**, check the message, and **Send**.  Or choose **Download PDF**, send it yourself, and choose **Mark as sent**.

An invoice counts as soon as it's saved.  On cash-basis reports, its income waits until you're paid.

Set your usual message and sales tax rate in **Settings**.

To fix an invoice, choose **Edit**.  To cancel it, choose **Void**: it stays on file but no longer counts.  If it was already paid, the payment is kept as unused credit.

## Recurring invoices

If you bill someone the same amount every month, set it up once.  Smart Ledger makes each invoice on its date and tells you on **Home**.  You check it and send it.  None is ever emailed by itself.

1. Choose **New**, then **Recurring invoice**.  For a retainer, open the project and choose **Set up its invoice** instead.
2. Give it a name only you see, and pick the customer and the first invoice date.
3. Choose how often it repeats, and a last date if there is one.  The next dates are shown.
4. Add the lines.  Type `{Month}`, `{LastMonth}`, `{Quarter}`, or `{Year}` in a description, and each invoice fills in its own.  "Support, {Month}" becomes "Support, March 2027."

Good to know:

- An invoice on the 31st uses the last day of a shorter month, then goes back to the 31st.
- If your PC was off, missed invoices are made the next time it starts, with their proper dates.
- **Skip this date** leaves one out.  **Pause** stops them until you turn it back on, and doesn't fill in the gap.
- Changes affect later invoices only.
- If one can't be made, such as in a locked month, nothing is posted.  Home says why, and it's tried again by itself.

**Retainers:** if you worked past the included hours, open the next invoice before you send it.  Once the month is over, it offers to add them.

## Late-payment reminders

When an invoice you sent is late, **Home** says a reminder is ready.

1. Open **Reminders** from Home or the invoice list.
2. Read any warning.  Smart Ledger tells you if a bank deposit or unused credit might already be the payment.
3. Choose **Read and send**.  Change the message if you like, then **Send**.  The invoice is attached.

Reminders start at 3, 14, and 30 days late, and get firmer each time.  Change the days and wording in **Settings**, then **Set up email**.  Remove them all to turn reminders off.

**Skip** leaves one out, and the next still comes on its day.  To stop reminders for one customer, edit the customer.  Giving more time to pay starts them over.  Each one is kept in the invoice's email history.

## Statements

A statement sums up what a customer owes.  It isn't a new bill, and it never changes your books.

1. Open **Statements** and choose what to show:
   - **What's still unpaid** lists open invoices and unused credit.
   - **All activity between two dates** also shows payments, with a running balance.  Use it when a customer's records don't match yours.
2. Tick the customers to include.  **Look** shows one on screen.
3. Email them, or download the PDF.  Several customers come as one PDF, each on its own page.

The balance always matches the **Unpaid Invoices by Age** report for the same day.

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

### Giving money back

1. Open the payment that was too much, or the credit memo, and choose **Refund**.
2. Enter the amount, how you paid it back, and the account it came from.
3. Choose **What will this do?** to check it, then **Save refund**.

This records the refund.  You still send the money yourself, by check or from your bank's website.  When it shows up in a bank import, match it to the refund.

*Example:* a customer pays $1,500 on a $1,000 invoice.  Refund $500, and the customer is back to zero.  Your profit doesn't change, because the extra $500 was never income.

To undo a refund, open it and choose **Void**.  The money goes back to being unused credit.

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

### Billing a cost to a customer

When you buy something for a customer, tick **Bill to a customer** on that line of the expense, or while sorting it on the Bank activity page.  Choose who to bill, and add a markup if you charge one.

The cost waits with your unbilled work until you put it on an invoice.  Once it's invoiced, its amount is locked.  To change it, take it off the invoice first.

*Example:* a $200 train ticket for a client, with a 10% markup, bills as $220.  Your books show $200 of travel and, once invoiced, $220 of Reimbursed Expense Income.  Your profit goes up by $20.

## Transfers

Use a transfer to move money between your own accounts.  These are never expenses:

| To record | From | To |
|---|---|---|
| Paying your credit card | Checking | Credit Card |
| Moving money to savings | Checking | Savings |
| Taking money out as an owner | Checking | Shareholder Distributions |
| Putting your own money in | Additional Paid-In Capital | Checking |

## Bank activity

Instead of typing everything, bring in what your bank already knows.

1. On your bank's website, download your activity as **QFX**, **QBO**, **OFX**, or **CSV**.  Any of the first three is best.
2. Open **Bank activity**, choose the account, and **Import bank file**.
3. For a CSV, check that money out shows as negative.  If columns are wrong, open **Which column is which**.  Your choices are remembered.
4. Work through **To review**.  Nothing affects your books until you do.

| If the line is | Choose |
|---|---|
| Something you already entered | **Match** |
| Something you paid for | **Something I paid for**, then a category |
| A customer's ACH or wire | **A customer paid me**, then the invoice |
| Checks you deposited | Record the deposit first, then **Match** |
| A card payment, savings, or an owner's draw | **Between my own accounts** |
| A duplicate | **Leave it out** |

Tick **Suggest this next time** to make a rule.  Next month, that line needs only one click, and **Accept all** handles every suggestion at once.

Importing the same dates twice is safe; lines you already have are skipped.  If you switch between CSV and another format for the same dates, watch for the duplicate warning.  **Undo**, under **Done**, puts a line back to review.

## Reconciling

Do this once a month for each bank account and card, with the statement in hand.

1. Open **Reconcile**, then **Start reconciling**.
2. Enter the statement's ending date and balance.
3. Tick each item on the statement.  Anything matched to your bank is ticked already.
4. When the difference is zero, choose **Finish**.

If it isn't zero, the hint under the totals points to likely causes.  Items not on the statement, such as an uncashed check, stay unticked and appear next month.

Finished items are protected.  You can still change their category.  To correct an amount, open the most recent reconciliation and choose **Reopen**.

## Accounts

**Chart of accounts** lists the buckets your money is tracked in.  Add or rename accounts as you like.  Accounts are never deleted; turn off **Active** to hide one.

## Journal entries

1. Choose **New**, then **Journal entry**.
2. Pick an account on each line and enter a debit or a credit.  The totals must match.
3. Choose **What will this do?** to see the effect in plain language.
4. **Save**.

To fix a mistake, choose **Edit**.  To cancel an entry, choose **Void**: it stops counting but stays on file.

*Example:* your accountant tells you to record $1,200 of depreciation.  Debit **Depreciation** 1,200 and credit **Accumulated Depreciation** 1,200.

**Templates** save retyping.  Fill in an entry, choose **Save as a template**, and pick it at the top of a new entry next time.  A template never changes your books by itself.

### Payroll from an outside provider

1. Open the payroll summary from your provider.
2. Start a journal entry from the **Payroll from a provider** template, dated on payday.
3. Copy the amounts: gross pay, your share of payroll taxes, taxes withheld and owed, and take-home pay.
4. **Save**, then match the take-home pay to your bank activity.

If your provider collects the taxes on payday, remove the **Payroll Liabilities** line and add the taxes to the **Checking** line.  If the taxes are paid later, record that payment as an expense, with **Payroll Liabilities** as the category.

*Example:* gross pay is $4,000, and your share of taxes is $306.  Take-home pay is $3,100, so taxes owed are $1,206.  Both sides total $4,306.

A shareholder who works in an S corporation is usually paid through payroll.  Ask your accountant what's reasonable.

## Closing date

In **Settings**, lock everything through a date once a period is finished.  Changing a locked entry then asks for a reason, which is saved in **History**.

## Reports

| Report | What it answers |
|---|---|
| **Profit & Loss** | Did I make money? |
| **Balance Sheet** | What do I have, and what do I owe? |
| **Unpaid Invoices by Age** | Who owes me, and how late are they? |
| **Income by Customer** | Where does my income come from? |
| **Expenses by Vendor** | Who do I spend the most with? |
| **Time by Project** | Where did my hours go? |
| **Unbilled Work** | What have I done and not billed? |
| **Estimates** | What have I offered, and what came of it? |
| **Trial Balance** | What's the balance of every account?  Accountants ask for this. |
| **General Ledger** | What's every entry behind every balance? |

- Choose the dates, and whether income counts **when paid (cash)** or **when billed (accrual)**.
- **Compare with** the period before, a year earlier, or month by month.
- Choose any underlined number to see what it's made of, then open an entry to fix it.
- Save any report as **PDF** or **Excel**.

For your accountant at year end, send the Profit & Loss, Balance Sheet, and General Ledger for the year as Excel files.

## Backups

- A backup is made each day Smart Ledger runs.  **Back up now** makes one any time.
- **Download** copies to another drive or a private cloud folder.  Backups aren't encrypted.
- **Restore** replaces your books.  Your current books are saved first.
- **Verify books** checks that everything balances and the file is healthy.
