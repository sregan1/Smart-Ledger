# Smart Ledger User Guide

For version 0.10.0.  Yours is at the top of the menu, under your company name.

New here?  Start with [Installing and updating](#installing-and-updating), then [try the practice company](#try-the-practice-company-first).  Coming from QuickBooks?  See [Move from QuickBooks](#move-from-quickbooks).

## Installing and updating

### On Windows

1. [Download the installer](https://github.com/sregan1/Smart-Ledger/releases/latest/download/SmartLedger-Setup.exe) and open it.
2. The installer isn't signed yet, so Windows may warn you about it.  Only continue if you downloaded it from this project's Releases page.  Then choose **More info**, and **Run anyway**.
3. Approve the Windows prompt.  An administrator has to, because Smart Ledger runs in the background as a service.

That's all.  Smart Ledger opens in your browser when it's ready.  Later, open it from the Start menu, or go to http://localhost:5185.  It works only from this computer.

**To update or reinstall**, go to **Settings**, then **Version and updates**, and choose **Get the latest installer**.  Open the file and approve the Windows prompt.  You don't need to remove the old version first.  Only the program is replaced: your books, attached files, settings, and backups stay where they are.  Your books are backed up first if the new version changes how they're stored.

**To remove it**, use Windows Settings, then Apps.  Your books and backups stay in `C:\ProgramData\SmartLedger`, which only administrators can open.  Delete that folder yourself if you no longer need them.

### On a Mac

**This is a preview.**  It passes the same tests as the Windows version on real Macs, but few people have used it yet.  Please [tell us](https://github.com/sregan1/Smart-Ledger/issues) how it goes.

1. Choose your Mac.  In the Apple menu, **About This Mac** shows which chip it has.
   - Apple M1 or later: [download for Apple chips](https://github.com/sregan1/Smart-Ledger/releases/latest/download/SmartLedger-Mac-Apple.dmg)
   - Intel: [download for Intel Macs](https://github.com/sregan1/Smart-Ledger/releases/latest/download/SmartLedger-Mac-Intel.dmg)
2. Open the download, and drag **Smart Ledger** onto **Applications**.
3. Open Smart Ledger from Applications.  The first time, your Mac says it could not verify the app, because it isn't signed with a paid Apple account.  Only continue if you downloaded it from this project.  Choose **Done**, then open **System Settings**, then **Privacy & Security**.  Scroll down to **Security**, choose **Open Anyway**, and confirm.  You do this once for each version.

Smart Ledger opens in your browser, and starts by itself each time you sign in to your Mac.  Your Mac may tell you that a background item was added, and that's why.  To see your books later, open it from Applications again.  It needs macOS 14 or later.

**To update**, download the new version, and drag it onto **Applications** in place of the old one.  Then open it.  Your books, settings, and backups stay where they are.

**To remove it**, drag Smart Ledger from Applications to the Trash.  Within a minute it stops, and it won't start again.  Your books stay in `Library/Application Support/SmartLedger` in your home folder.

**More than one person on the Mac?**  Each Mac account has its own books, which the others can't open.  To share one set of books, use the same Mac account, and give each person [their own sign-in](#more-than-one-user).

### On either one

**Which version am I on?**  It's at the top of the menu, under your company name, with the day it was built.

**Is there a newer one?**  Smart Ledger looks once a day, and says so under the version number.  **Settings**, then **Version and updates**, shows what changed.  Nothing is installed until you do it yourself.  The check asks GitHub for the latest version number, and sends nothing about you or your books.  You can turn it off there.

**Moving to another computer?**  Download a backup from **Backups**, install Smart Ledger there, and restore it.

## Forgot your password?

If someone else set up Smart Ledger, ask them to reset it under **Settings**, then **Users**.

If you're the owner, use the steps for your computer.  Type the new password twice when asked.  If there's more than one user, type the user name first.

**On Windows**, you need to be an administrator.

1. Right-click the Start button, and choose **Terminal (Admin)**.
2. Paste this line, and press Enter: `& "C:\Program Files\Smart Ledger\SmartLedger.Server.exe" reset-password`

**On a Mac**, sign in to the account that has the books.

1. Open **Terminal**, from Applications, then Utilities.
2. Paste this line, and press Return: `"/Applications/Smart Ledger.app/Contents/MacOS/SmartLedger.Server" reset-password`

## More than one user

Whoever sets up Smart Ledger is the **owner**.  The owner can give other people their own sign-in, so **History** shows who changed what.

1. Open **Settings**, then **Users**.
2. Enter their user name, with no spaces, and a first password of at least 12 characters.
3. Tell them both.  They can change the password under **Settings**.

- They sign in on this computer.  Smart Ledger still can't be opened from another one.
- Everyone can see and change everything in the books and settings.  Only the owner can add or remove users or reset their passwords.
- A removed user is signed out within a minute.  What they did stays in History, and their name can't be used again.
- There's one timer, so everyone sees it.
- Backups don't include sign-ins.  After restoring on another computer, add the users again.

## First run

1. Enter your company name and the date your books begin.
2. Choose how the business is taxed.  It decides your starting accounts and your tax form.

| Choose | If | You file |
|---|---|---|
| Sole proprietor | It's just you, or an LLC with only you, and you never asked the IRS for anything else | Schedule C |
| Partnership | There are two or more owners, or an LLC with several | Form 1065 |
| S corporation | You filed Form 2553, and pay yourself through payroll | Form 1120-S |
| C corporation | The company pays its own income tax | Form 1120 |

3. Choose a user name and a password of at least 12 characters.
4. Follow the checklist on the Home page.

**Changed how you're taxed?**  Change it under **Kind of business** in **Settings**.  It shows what will happen first.  Your categories move to the new form's lines, any missing accounts are added, and no amount or balance changes.

## Try the practice company first

Choose **Practice company** at the bottom of the menu.  It opens in its own tab at http://localhost:5186, with over a year of sample customers, invoices, and bank activity, plus a short list of things to try.

- Nothing there touches your real books, and it can't send email.
- It has no sign-in, so don't enter anything private.
- **Start over** in the yellow bar brings back fresh sample data.

## Find your way around

- **Menu:** everything is listed on the left, grouped by what it's for.
- **New**, above the menu, starts an invoice, expense, or anything else you add.
- **Search**, at the top, finds invoices and estimates by number, and customers, projects, vendors, accounts, and pages by name.
- **The green box** near the top of each page explains how it works.  Choose it to open it.  The **Glossary** explains accounting words.
- **History** shows the 200 newest changes to your books: what changed, when, and who did it.
- **The sun or moon**, at the top, switches between light and dark.

## Move from QuickBooks

Open **Settings**, then **Move from QuickBooks**.  It lists six steps in the right order, and remembers where you are, so take as many days as you need.

The quickest way is one **portable company file** from QuickBooks Desktop, or the **exported file** from QuickBooks Online.  Either one covers the first three steps.  See [Bring in QuickBooks history](#bring-in-quickbooks-history).

1. **Lists:** import customers, vendors, and services.
2. **Starting balances:** what you had and owed when the old books ended.
3. **History:** older invoices and expenses.  Optional.
4. **Compare:** type one figure from each QuickBooks report.  If it differs, type a few more under **Line by line** to find where.
5. **Since then:** record everything from the day your new books begin.
6. **Lock** the old year, once your accountant has finished with it.

Some steps check themselves off when your books show they're done.  Comparing never changes your books.

*Example:* QuickBooks says total assets were $9,500, and Smart Ledger says $10,000.  Line by line, Checking is $500 more here, so that's the balance to fix.

## Starting balances

Once your old year is final, open **Settings**, then **Starting balances**.  If you have a QuickBooks portable file, or a file from QuickBooks Online, [it can fill these in for you](#bring-in-quickbooks-history), and you only check them.

![Starting balances, with each account's amount written out in words, such as "You owe $220.00"](images/starting-balances.png)

1. In QuickBooks, print the **Balance Sheet** as of the day before your new books begin.  Choose the **Cash** basis.
2. Type each balance as the report shows it.  Both sides should match.  The **?** beside each account says whether to expect a positive or negative number.
3. List checks that hadn't been cashed and deposits still on their way.
4. Add each unpaid invoice with its original number and dates.
5. Compare the Balance Sheet in Smart Ledger with the old one, then lock the old year.

**Positive or negative?**

| Account | Type it as |
|---|---|
| Bank account | Positive.  Negative if it was overdrawn |
| Credit card | Positive for what you owe.  Negative if you overpaid |
| Loans and taxes owed | Positive for what you owe |
| Unpaid bills | Leave blank, and [enter each bill](#bills-to-pay-later) |
| Equipment | Positive |
| Accumulated depreciation | Negative |
| Stock and paid-in capital | Positive |
| Distributions to owners | Negative |
| Retained earnings and net income | Positive for profit.  Negative for losses |

Under each amount, Smart Ledger says what it means, such as "You owe $800.00."  If a sign looks unusual, it asks, but never changes it for you.

*Example:* a $2,000 invoice from November is paid in January.  On the cash basis, it's January income in your new books.

Until then, you can already record new transactions.  Reconcile only after the starting balances are in.

## Bring in QuickBooks history

Optional.  Older invoices and expenses let you look back, compare years, start a budget from last year, and collect what's still unpaid.  Open **Settings**, then **Bring in QuickBooks history**.

![The QuickBooks import, with check boxes for what to bring in, where each account goes, and a count of what will happen](images/quickbooks.png)

### With a portable company file

This is the easiest way, because one file has your lists, your balances, and your history.

1. In QuickBooks Desktop, choose **File**, **Create Copy**, **Portable company file**, and save it.  Its name ends in **.qbm**.
2. In Smart Ledger, choose that file.  It's read on your computer, and never changed or sent anywhere.
3. **Look for mistakes.**  Smart Ledger lists what's probably wrong in the old books, and what to do about it.  It's best to fix those in QuickBooks, then make a new file.
4. **Bring in your lists.**  Customers come with their address, email, phone, and payment terms.  Jobs stay with their customer.
5. **Work out your starting balances**, then check them on the Starting balances page before you save.
6. **Choose which history to bring in**, look over the preview, and choose **Import**.
7. **Compare.**  Each year's profit is shown beside QuickBooks' own, with the accounts behind any difference.

*Example:* a customer has two unpaid invoices for $1,000, and pays one of them.  The portable file says which one, so the right invoice is still open here.

Smart Ledger refuses a file it can't fully read, or one that doesn't add up to QuickBooks' own balances.  Intuit doesn't publish how these files are made, so a newer version of QuickBooks could change them.  If yours is refused, use a report.

Full backups (.qbb) and company files (.qbw) can't be read.  Tax IDs, bank numbers, and passwords in the file aren't read either.

### From QuickBooks Online

QuickBooks Online can export your data as one .zip file of Excel files.

1. In QuickBooks Online, choose the gear, then **Export data**.
2. Set the dates to **All dates**.  Under **Reports**, turn on **Journal**, **Balance Sheet**, and **Profit and Loss**.  Under **Lists**, turn on **Customers** and **Vendors**.
3. Choose **Export to Excel**.
4. Under **Reports**, open **Account List** and export it to Excel too.  It says what kind each account is.
5. In Smart Ledger, choose both files at once.  Then follow steps 3 to 7 above.

Smart Ledger adds up the Journal and compares it with the Balance Sheet and the Profit and Loss.  If any account is off by a cent, nothing is used, and it says which account to look at.

| If it says | Do this |
|---|---|
| The Journal doesn't agree with the Balance Sheet | Export them again on the same day, with **All dates** |
| They don't say what kind of account something is | Include the **Account List** |
| A report has more than one column | Show it for one period, with no comparisons |
| A report is on the cash basis | It still works, but less is compared.  For a full check, choose **Accrual** and export again |

*Example:* you export only this year's Journal.  It shows $4,000 going through Checking, but the Balance Sheet says $9,000.  Smart Ledger stops and tells you, so $5,000 of older activity isn't missed.

Good to know:

- **This is new,** and it was built with made-up files, so look over everything before you import.  QuickBooks Online also changes its pages and reports often.
- **Uncleared checks** aren't in these files.  Add them to your starting balances yourself.
- **Products and services** aren't part of the export.  Import them from the **Services** page.

### With a report

1. In QuickBooks Desktop, choose **Reports**, **Accountant & Taxes**, then **Journal**.  Set **Dates** to **All**, then choose **Excel**, **Create New Worksheet**, and save it as a CSV file.
2. Choose the file, and tick what you want: **Invoices and customer payments**, **Expenses**, or **Other income and costs**, such as payroll and journal entries.
3. Check where each QuickBooks account goes.  Leave out loans, owner draws, and equipment.
4. Look over the preview.  It gives a reason for everything left out, and compares what each customer owed with QuickBooks.
5. Choose **Import**, then compare each year's profit with the QuickBooks **Profit & Loss** on the **Cash** basis.

### Either way

Good to know:

- **Bank and card ledgers never come in,** and neither do transfers or card payments.  A deposit comes in only for the part that paid an invoice, or for income on it if you choose **Other**.  Your starting balances already cover them, and importing doesn't change those balances.
- **Do this instead of typing in unpaid invoices** under Starting balances.  One you've already typed in isn't doubled.
- **Payments:** a report doesn't say which invoice each one paid, so Smart Ledger works it out, and marks any that could go more than one way.  Each customer's total is right either way.
- **Bills** count on the day you paid them.  Ones you hadn't paid are left out, so record them when you pay.
- **Import again** any time before you stop using QuickBooks.  Only what's new comes in.  Keep using the same kind of file, because each kind numbers its transactions differently.
- **Take it out** at the bottom of the page removes a whole import.  A backup is made first.
- Your books must begin on the first day of a fiscal year.  For taxes on the older years, use QuickBooks' own reports.

*Example:* you paid $900 rent from your bank in March, before these books began.  The $900 shows in last year's rent.  Your bank balance here stays the same, because your starting balance already had that $900 taken out.

### Clean up what came along

Old books usually have a few mistakes in them.  **Clean up** lists the likely ones, so you can work through them one at a time.  Home links to it after an import, and so does the month-end checklist.

![Clean up, listing invoices unpaid for more than a year, with buttons to write each one off or mark it as fine](images/clean-up.png)

| It lists | Usually because |
|---|---|
| Invoices unpaid for more than a year | They'll never be paid, or the payment is recorded somewhere else |
| Customer money that isn't on an invoice | A payment was entered twice, or never put toward its invoice |
| Entries that look the same | One is a copy |
| Payments that were never deposited | The deposit was recorded some other way |
| Entries without a real category | Nobody chose one |
| Accounts that point the wrong way | Something landed in the wrong account |

Open one to fix it on its own page, and it leaves the list by itself.  If it's right as it is, choose **It's fine**.  That never changes your books, and you can take it back at the bottom of the page.

If you've already filed taxes for a year, ask your accountant before changing anything in it.

## Home and the month-end checklist

**Home** shows your cash, what customers owe, this year's profit, and a list of what needs your attention.

![Home, with cash in the bank, what customers owe, profit this year, and a list of what needs attention](images/home.png)

Once a month, open **Month-end checklist** and work from the top: bill finished work, review bank lines, record deposits, reconcile, fix anything uncategorized, and read your Profit & Loss.  Then **Lock** the month so it can't change by accident.

## Walk me through it

For common jobs, choose one of the buttons under **Walk me through it** on Home, or **New**, then **Walk me through it…**.  Each asks one question at a time, and shows what it will do before anything is saved.

![A guided step asking "What are you billing for?", with work waiting to be billed and something else as the choices](images/guide.png)

| Guide | What it does |
|---|---|
| **Bill a customer** | Finds work waiting to be billed, a fixed fee, or an accepted estimate, or lets you type it in.  Shows the finished invoice, then saves and emails it |
| **I got paid** | Records a check, bank transfer, or other payment, and says which invoices it pays.  If the payment is already in a bank file you imported, it links the two |
| **Sort my bank activity** | Brings in your bank's file, then shows one line at a time |
| **Pay my credit card** | Records the payment as a transfer, so your purchases aren't counted twice |
| **Close the month** | Lists what's left to do, compares the month with the one before, and locks it |
| **Send my accountant the year** | Checks the year, puts the reports in one file to email or save, and locks it |

You can leave partway through.  A bar at the top of the page takes you back, and your answers are kept until you finish, sign out, or close the tab.  The guides do the same thing as the regular forms, so use whichever you like.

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

![An invoice as your customer sees it, with your details, the work, and the amount due](images/invoice-pdf.png)

1. Choose **New**, then **Invoice**.
2. Pick the customer, or choose **Add** for a new one.  Their address, terms, and due date fill in.
3. Add a line for each thing you're billing.  Choosing a service fills in its rate.  For a discount, use a quantity of -1.  **Change** under a line opens its income category, project, and sales tax.
4. Choose **Preview PDF** to see exactly what the customer will get, or **What will this do?** to see the effect on your books.  Neither one saves anything.
5. Choose **Save and email**, check the message, and **Send**.  Or choose **Save invoice** and send it later.

The invoice page starts with what's owed and when it's due.  The green button is the usual next step: **Email**, then **Receive payment**.  **More** has the rest: download the PDF, mark it as sent if you mailed it yourself, or void it.

An invoice counts as soon as it's saved.  On cash-basis reports, its income waits until you're paid.

Set your logo, usual message, and sales tax rate in **Settings**.

To fix an invoice, choose **Edit**.  To cancel it, choose **More**, then **Void**: it stays on file but no longer counts.  If it was already paid, the payment is kept as unused credit.

Did your customer give you a purchase order number?  Choose **Add a purchase order number** on the invoice or estimate.  It's printed near the top, so their office can match it up, and you can search for it.

### Choose how they look

Under **Settings**, choose **Change the look**.  An example beside your choices shows what customers will get, and nothing changes until you save.

- **Layout:** Classic, Modern with a band of color, or Compact for long invoices.
- **Color:** pick one that matches your logo.  Light colors are darkened where they're used for words.
- **Columns:** hide hours or rates when a customer only needs the amounts, or rename **Quantity** to something like **Hours**.

The same look is used for credit memos, sales receipts, estimates, and statements.  It applies to older invoices too, when you open or send them again.  Amounts never change.

![Choosing a layout and color, with an example invoice beside it](images/look.png)

### Your own fields

Need to keep something Smart Ledger doesn't ask for, such as a contract number?  Under **Settings**, then **Your own fields**, add up to five each for customers, projects, and invoices.  QuickBooks calls these custom fields.

- A box for each one appears in the forms.  Ones for invoices are also on estimates, credit memos, sales receipts, and recurring invoices, and an estimate hands its values on to its invoice.
- Tick **Customers see it** to print one.  A customer's field prints on everything you send them, and a project's on invoices that bill it.
- The search box at the top finds what you filled in.
- Hide one you no longer need.  What's in it is kept, and comes back if you show it again.

![The settings for your own fields](images/own-fields.png)

### A link to pay online

You can give customers a link to pay by card or bank transfer.

1. Open an account with a payment company, such as Stripe, PayPal, or Square, and make a payment link there.
2. In **Settings**, under **Invoices**, paste it into **Link to pay online**, and save.

It now appears on every unpaid invoice's PDF, in its email, and in reminders.  For one invoice, choose a different link, or none, when you edit it.

Two things to know:

- **The payment company keeps a share.**  For example, Stripe's listed price in January 2027 is 2.9% plus $0.30 for a card, which is $145.30 on a $5,000 invoice.  Its bank payments cost 0.8%, up to $5.00.
- **You still record the payment here.**  Smart Ledger isn't told when someone pays.  If the bank gets less than the invoice, record the full payment, then the fee as an expense.

### When a customer won't pay

**Add a late fee:** on an overdue invoice, choose **More**, then **Add a late fee**.  The fee goes on its own new invoice that names the late one.  Charge one only if your agreement allows it.

**Write it off:** once you've given up, choose **More**, then **Write off**.  What they still owe goes to zero, and the invoice stays on file, marked **Written off**.

- On the cash basis, your reports don't change.  That money never counted as income, so there's nothing to deduct.
- On the accrual basis, your income goes down on the day you write it off.
- If they pay after all, open the invoice, choose **Undo the write-off**, then record the payment.  If that year is already finished, leave it alone, and make a new invoice for what they pay.

Use this only for real work that won't be paid.  If the invoice was a mistake, edit or void it.

### Sales receipts

When a customer pays on the spot, a sales receipt records the work and the payment together, so nothing is ever owed.

1. Choose **New**, then **Sales receipt**.
2. Pick the customer, the date, and how they paid.  Checks and cash go to Undeposited Funds until you record the deposit.  Card, ACH, and wire payments go straight to your bank account.
3. Add what they paid for, as you would on an invoice.
4. Choose **Save sales receipt**, or **Save and email** to send a copy marked as paid.

Sales receipts are kept with your invoices and share their numbers.  Changing or voiding one changes its payment too.  If that payment is already in a bank deposit, take it out of the deposit first.

If they'll pay later, or paid only part of it, make an invoice instead.

## Recurring invoices

If you bill someone the same amount every month, set it up once.  Smart Ledger makes each invoice on its date and tells you on **Home**.  You check it and send it.  None is ever emailed by itself.

1. Choose **New**, then **Recurring invoice**.  For a retainer, open the project and choose **Set up its invoice** instead.
2. Give it a name only you see, and pick the customer and the first invoice date.
3. Choose how often it repeats, and a last date if there is one.  The next dates are shown.
4. Add the lines.  Type `{Month}`, `{LastMonth}`, `{Quarter}`, or `{Year}` in a description, and each invoice fills in its own.  "Support, {Month}" becomes "Support, March 2027."

Good to know:

- An invoice on the 31st uses the last day of a shorter month, then goes back to the 31st.
- If your computer was off, missed invoices are made the next time it starts, with their proper dates.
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

1. Open the payment that was too much, or the credit memo, and choose **Refund**.  On a credit memo, it's under **More**.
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

### Receipts

Receipts pile up when you pay by card.  Add them in one go, then put each one with its charge.

![A receipt that was just added, with its amount and date read, and the charge it probably belongs to](images/receipts.png)

1. Choose **Receipts** in the menu, and drop in your PDFs and photos.
2. Smart Ledger reads the amount and date on each one, and looks for the charge.  When the amount and something else agree, such as the date or the vendor, it suggests that charge.  Check it, then **Attach**.
3. If two charges fit equally well, you choose.  If nothing fits, **Choose a charge** yourself, or make a **New expense from this**.

A receipt with no charge yet can wait.  It's checked again after you bring in your card's file.

Reading happens on your computer, and nothing is sent anywhere.  It isn't always right, so nothing is attached until you say so.  Lay a paper receipt flat in good light, and take the photo from straight above.  A tip added after the receipt was printed makes the charge larger than the receipt, so choose that charge yourself.

**Charges without a receipt** lists what you still need, for purchases of $75 or more.  You can change that amount.  Choose **Doesn't need one** for charges such as bank fees.  Ask your accountant which receipts to keep.  Once you've attached your first receipt, the month-end checklist shows these too.

### Bills to pay later

Use a bill for something you'll pay later.  If you pay right away, or by card, record an expense instead.

![A bill for $450.00, with its due date and what's left to pay](images/bill.png)

1. Open **Bills**, then **New bill**.
2. Choose the vendor, the bill's date, and its due date.  Add the vendor's bill number so you can't enter it twice.
3. Say what it was for, and save.

**When you pay it,** choose **Pay**.  You can pay part of it, or several bills from that vendor at once.  This records the payment.  It doesn't send any money.

If you import your bank activity, you can skip that and wait for the charge to show up.  **Bank activity** recognizes the bill it pays.  Choose **Record payment** to confirm.

**When it counts:** on the cash basis, a bill counts when you pay it.  On the accrual basis, it counts on its own date.

*Example:* a $900 bill dated December 10 is paid on January 8.  On the cash basis it's a cost in January.  On the accrual basis it's a cost in December.

**Vendor credits:** if a vendor takes something off what you owe, choose **Vendor credit** and enter it.  Then open one of their bills and choose **Use credit**.  If they sent the money back instead, record a refund on the Expenses page.

**Unpaid bills from your old books:** enter each one with its real date, and leave Accounts Payable blank in your starting balances.

Home reminds you a week before a bill is due.  **Unpaid Bills by Age**, under **Reports**, lists what you owe.

### Recurring expenses

Set up rent, software, insurance, and other costs that repeat once.  Open **Recurring expenses**, then **New recurring expense**.  If you've already entered one, open it and choose **Repeat this** instead.

Then choose what happens on each date:

| Choice | Best for | What it does |
|---|---|---|
| **Wait for the real charge** | A bank or card you import | Adds nothing by itself.  When the charge shows up in **Bank activity**, it's recognized, and you choose **Add** |
| **Record it for me** | An account you don't import | Adds the expense on its date, even if your computer was off |

Good to know:

- Each date counts once.  If you enter the expense yourself, it's tied to its date and isn't added again.
- If a charge is more than a week late, Home says so.  Import your latest activity, or **Skip this date**.
- If the price changes, your books get the real amount.  Home then asks whether to expect the new price from now on.
- A charge under another name is still recognized if the amount is exact.
- This doesn't pay anyone.  It only keeps your books up to date.

### Billing a cost to a customer

When you buy something for a customer, tick **Bill to a customer** on that line of the expense or bill, or while sorting it on the Bank activity page.  Choose who to bill, and add a markup if you charge one.

The cost waits with your unbilled work until you put it on an invoice.  Once it's invoiced, its amount is locked.  To change it, take it off the invoice first.

*Example:* a $200 train ticket for a client, with a 10% markup, bills as $220.  Your books show $200 of travel and, once invoiced, $220 of Reimbursed Expense Income.  Your profit goes up by $20.

## Payroll

Keep your payroll service: it pays people, works out the taxes, and files the forms.  Smart Ledger records what it did, so your wages and taxes are right in your books.

![A new pay run, with wages, what's taken out, and take-home pay filled in from last time](images/payroll.png)

1. After each payday, open the summary from your provider.
2. Open **Payroll**, then **New pay run**.  From the second time on, last time's amounts are filled in.
3. Copy the amounts.  It can't be saved until wages, what's taken out, and take-home pay agree.
4. Say whether pay and taxes leave your bank separately or in one withdrawal.
5. **Save pay run**, then attach your provider's summary if you like.

*Example:* gross pay is $4,000, and $900 is held back, so take-home pay is $3,100.  Your share of taxes is $306.  You owe $1,206 in taxes, and the payday costs the business $4,306.

- **Officer wages** are yours, and any other shareholder's who works in the business.  The corporation's tax return lists them on their own line, apart from **Other wages**.  A sole proprietor or partner isn't on payroll, so you won't see this.
- **Taxes not paid yet** show at the top of **Payroll**.  In **Bank activity**, the pay withdrawal matches its pay run, and a tax withdrawal is recognized by its exact amount.  If you pay different amounts, such as state taxes on their own, choose **Something I paid for**, then **Payroll Liabilities**.
- A provider's fee is an ordinary expense.
- **Payroll Summary**, under **Reports**, lists each payday by quarter to check against your provider's totals.

A shareholder who works in an S corporation is usually paid through payroll.  Ask your accountant what's reasonable.

## Equipment

A computer or desk helps your business for years, so its cost usually counts a part at a time.  Each year's part is called **depreciation**.  **Equipment** lists what you own, and how much of each cost has been written off.

![The equipment list, with the cost, what's been written off, and what's left](images/equipment.png)

**To add something:**

1. Record the purchase as an expense, with **Furniture and Equipment** as its category.
2. Open **Equipment**.  The purchase is waiting at the top.  Choose **Add**.
3. Say how many years it will last, or choose **My accountant gives me the amounts**.

If one purchase was for several things, add them one at a time.  Equipment from your starting balances waits there too.  Your accountant's depreciation schedule has the details.

Small purchases can usually be ordinary expenses.  Ask your accountant where to draw the line.

**After each year ends:**

1. Open **Equipment**, and choose **Record it** beside the year.
2. Use your accountant's amounts if you have them.  Otherwise, start from the suggested ones.
3. Choose **Record depreciation**.

It lowers that year's profit, but doesn't touch your bank account.  To change it later, open the year again.

*Example:* a $3,000 laptop bought in October, spread over 5 years, is 3 of 60 months the first year: $150.  Each full year after that is $600, and the last year takes the remaining $450.

**When you sell something or throw it out,** open it and choose **Sold or gone**.  The gain or loss is worked out for you.  If you made a mistake, choose **I still have it**.

The bottom of the page compares the list with your Balance Sheet.  **Verify books** reminds you if they differ.

Smart Ledger's suggested amounts aren't tax advice.  Tax rules often allow a faster write-off, so let your accountant decide.

## Transfers

Use a transfer to move money between your own accounts.  These are never expenses:

| To record | From | To |
|---|---|---|
| Paying your credit card | Checking | Credit Card |
| Moving money to savings | Checking | Savings |
| Taking money out as an owner | Checking | Shareholder Distributions |
| Putting your own money in | Additional Paid-In Capital | Checking |

## Loans

Money you borrow isn't income, and paying it back isn't a cost.  **Only the interest is.**  So each payment has two parts: interest, and principal, which lowers what you owe.

![A van loan, with what's owed, the lender's statement, and each payment](images/loan.png)

**To add one,** choose **Loans**, then **Add a loan**.  Enter the usual payment, the yearly rate, and when the next payment is due.  Then say how it gets into your books:

- **It's there already,** such as in your starting balances.  Pick the account it's in.  Each loan needs an account of its own.
- **The money went to your bank account.**
- **It paid for something directly,** such as a vehicle.

### Record a payment

- **From the bank:** in **Bank activity**, a line for the usual amount near its due date says that it looks like a loan payment.  Choose **Record payment**, and check the interest.
- **By hand:** open the loan and choose **Record a payment**.

The interest is worked out from what you owed that day.  If the statement says something else, type that instead.  A late fee or insurance isn't part of this, so record it as its own expense.

### Compare it with the lender's statement

Choose **Compare with a statement**, and enter the principal balance.  The payoff amount is higher, so don't use that one.

- **They agree:** you're done.
- **A small difference** usually means that the lender counted days or rounded differently.  **Put the difference in interest** makes your books agree.
- **A big one** usually means that a payment is missing, or was recorded without its interest.  Look for that first.  Payments with no interest are marked.

## Bank activity

Instead of typing everything, bring in what your bank already knows.

![Bank activity, with three lines to review.  One has the same amount as an unpaid invoice](images/bank.png)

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

Paying someone new?  Choose **Add** beside **Paid to**.  They're chosen for you once you save.

### Let it sort lines for you

When you sort a line, choose what happens to others like it:

- **Just this line.**
- **Suggest this next time.**  Next month, that line needs only one click, and **Accept all** handles every suggestion at once.
- **Add lines like this automatically.**  Lines like it that are waiting now, and in later imports, are added for you.  You're shown which ones before you save.

Check the words it looks for.  They should name who was paid, such as "ZOOM.US."  Words that could be on any line, such as "POS PURCHASE," are refused.

An automatic rule leaves a line for you when it:

- may already be in your books, or may be a duplicate
- may be a customer paying you, or checks you're waiting to deposit
- is in a locked month
- is one you undid before

Lines it added are marked **Automatic** under **Done**.  **Undo** takes one back, and the rule won't add it again.  To turn a rule off, choose **Rules** at the top.

Importing the same dates twice is safe; lines you already have are skipped.  If you switch between CSV and another format for the same dates, watch for the duplicate warning.  **Undo**, under **Done**, puts a line back to review.

### Connect your bank

Tired of downloading files?  New activity can arrive by itself, once a day.

![Two bank accounts connected, with where each one goes](images/bank-connection.png)

A separate company, [SimpleFIN Bridge](https://beta-bridge.simplefin.org/), passes along what your bank lists.  It charges $1.50 a month or $15 a year, plus tax, as of January 2027.  Smart Ledger gets none of it.

1. Open an account with SimpleFIN Bridge, and add your bank there.
2. Get a setup code.  They call it a setup token.
3. In **Bank activity**, choose **Bank connection**, paste the code, and choose **Connect**.  A code works only once.
4. Choose where each account goes, and the first day to bring in.  Nothing comes in from an account you leave at **Nowhere**.

Then work through **To review** as usual.  Your rules work the same way.

- **Your money is safe from it.**  The connection can only read, and Smart Ledger never sees your bank password.
- **Nothing counts twice.**  If you've already imported a file for the same days, the same charge is recognized.  Anything it can't be sure about is marked as a possible duplicate for you to decide.
- **It checks once a day** while the computer is on, and catches up after it's been off.  **Check now** works once an hour.
- **If it stops,** Home and Bank activity tell you why.  Usually the bank wants you to sign in again at SimpleFIN Bridge.  Importing files still works.
- **To stop,** choose **Remove the connection**, then cancel at SimpleFIN Bridge too.  Lines that already came in stay.

The connection isn't kept in your backups, so after moving to a new computer, paste in a new code.

## Reconciling

Do this once a month for each bank account and card, with the statement in hand.

![A reconciliation with every line ticked and a difference of $0.00](images/reconcile.png)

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

*Example:* your accountant tells you to count $300 of rent you paid yourself as a loan to the business.  Debit **Rent** 300 and credit **Loan from Shareholder** 300.

For depreciation, use [Equipment](#equipment) instead.

**Templates** save retyping.  Fill in an entry, choose **Save as a template**, and pick it at the top of a new entry next time.  A template never changes your books by itself.

## Closing date

In **Settings**, lock everything through a date once a period is finished.  Changing a locked entry then asks for a reason, which is saved in **History**.

## Reports

![Profit & Loss for three months, compared with the same months a year earlier](images/profit-and-loss.png)

| Report | What it answers |
|---|---|
| **Profit & Loss** | Did I make money? |
| **Balance Sheet** | What do I have, and what do I owe? |
| **Cash Flow** | I made a profit, so why isn't it in the bank? |
| **Budget vs. Actual** | Am I spending what I planned? |
| **Unpaid Invoices by Age** | Who owes me, and how late are they? |
| **Unpaid Bills by Age** | Who do I owe, and what's late? |
| **Income by Customer** | Where does my income come from? |
| **Expenses by Vendor** | Who do I spend the most with? |
| **Profit by Project** | Which customers and projects are worth it? |
| **Profit & Loss**, compared by **Each tag** | Which part of my business earns the most? |
| **Time by Project** | Where did my hours go? |
| **Unbilled Work** | What have I done and not billed? |
| **Estimates** | What have I offered, and what came of it? |
| **Tax Summary** | Where does each amount go on the tax return? |
| **Payroll Summary** | Do my paydays match my provider's totals? |
| **Charges Without a Receipt** | Which receipts am I missing? |
| **1099 Totals** | What did I pay each vendor who may need a 1099? |
| **Trial Balance** | What's the balance of every account?  Accountants ask for this. |
| **General Ledger** | What's every entry behind every balance? |

- Choose the dates, and whether income counts **when paid (cash)** or **when billed (accrual)**.
- **Compare with** the period before, a year earlier, or month by month.
- Choose any underlined number to see what it's made of, then open an entry to fix it.
- **Columns** leaves out the ones you don't need, on reports that offer it.
- Download any report as **PDF** or **Excel**.

### Save a report you use often

1. Set the dates and other choices, then choose **Save this report**.
2. Name it, such as "Last quarter by month."
3. Choose how its dates move.  "Last month" is always the month before you open it.  "Always" keeps the exact dates.

Saved reports are at the top of **Reports**.  They keep your choices, not the numbers, so the figures are always current.  To change one, open it, make new choices, then choose **Change or copy**.

**New set of reports** puts several together.  **Download** gets them all in one file, each as a PDF and an Excel workbook, which is handy at month end.

### Design your own report

Choose **Design Your Own** on the Reports page.  It starts with all of your income and costs, and each choice narrows it down.

- **Choose what's in it:** income, costs, or both, then a customer, vendor, project, category, tag, amount, or words.  The report says what you chose, so nobody mistakes it for the whole picture.
- **Group it** by customer, vendor, project, category, tag, or month.  Untick **List each entry** for just the totals.
- **Columns:** tick what each line shows, and use the arrows to put them in order.  Your own fields are there too.

With nothing left out, its profit is the same as on Profit & Loss.  On the cash basis, an invoice or bill appears on the day it was paid, for the part that was paid.

![A report grouped by customer, with its choices above](images/design-report.png)

### Email reports to your accountant

Save the reports you send, then choose **New set of reports** and tick them.  **Email** attaches all of them, each as a PDF and an Excel file, with today's figures.  You see the message first, and nothing goes until you press **Send**.

### Which work is worth it?

**Profit by Project** lists income, costs, and profit for each customer and project, and what you made for each hour worked.  Use it to compare a fixed-fee job with an hourly one.

![Profit by Project, with income, costs, profit, hours, and profit per hour for each project](images/profit-by-project.png)

- Choose **Everything so far** to judge a whole project.  A single month can mislead, because you may do the work in one month and get paid in another.
- Costs count for a project when you choose that project on the expense.  Costs you marked to be billed to a customer count for that customer.
- Your own pay and general costs, such as rent and software, are listed under **Not for a customer**.  The total is always the same as Profit & Loss.
- Each project's own page also shows what it has earned so far, and what you'll make an hour once the rest is billed.

### Tags: split your profit by parts of your business

Use tags when you'd like to see, say, Training apart from Consulting.  QuickBooks calls these classes.  If you don't need them, skip this, and you'll never see them.

1. In **Settings**, under **Tags**, add one for each part of your business.
2. Choose a tag on each line of an invoice, expense, bill, bank line, or journal entry.  A project can have its own tag, which fills in when you bill its time and costs.
3. Open **Profit & Loss**, and under **Compare with**, choose **Each tag**.

![Profit & Loss with a column for Consulting, Training, and No tag, and a total](images/tags.png)

You'll see a column for each tag, one for **No tag**, and a total that's always the same as the plain Profit & Loss.  To see one tag by itself, choose it under **Tag**.

- A tag only sorts your income and costs.  It never changes an amount, and your bank and card balances aren't split.
- Paychecks, depreciation, and lines a bank rule adds by itself have no tag.
- A tag you've used can be hidden but not deleted, so old reports stay the same.

*Example:* you billed $4,000 for training and $10,000 for consulting, and spent $500 on a training room and $300 on software for both.  Training shows $3,500, Consulting shows $10,000, and **No tag** shows -$300.  The total is $13,200.

### Why isn't my profit in the bank?

**Cash Flow** starts with your profit and lists everything else that changed your cash: customers who haven't paid, card purchases you haven't paid off, equipment, loans, and money you took out.  The last line matches your bank accounts plus checks you haven't deposited.

*Example:* your profit is $5,000.  You paid $2,000 more on the card than you charged, and took out $1,500.  Your cash went up by $1,500.

## Budget

![Budget vs. Actual, with what was planned, what happened, and what's left](images/budget.png)

Open **Budget** under **Your books**.

1. Choose the year, then start from last year, last year plus a percent, or a blank budget.
2. Type a total for the year, and it's spread evenly over 12 months.  Open a category to set each month, such as insurance you pay once.
3. **Save budget**.

**Budget vs. Actual** shows what's left in each category.  **Home** tells you when one goes over.  A budget never changes your books.

## Taxes and your accountant

**Tax Summary** arranges the year by line of your tax return: Schedule C, Form 1065, Form 1120-S, or Form 1120.  It isn't a tax return or tax advice, and it files nothing.  The top of the report says which year's form the line numbers come from.

![The Tax Summary, arranged by line of Form 1120-S](images/tax-summary.png)

- The standard categories already have a line.  To change one, open **Chart of accounts**, then **Tax lines**.
- What owners were paid and took out, equipment, and loans from owners have their own section, because accountants always ask.
- Meals are split in half, because usually only half can be deducted.
- Anything not on a line yet is listed at the bottom.
- On Schedule C, a home office isn't included, because it's worked out on the return itself.

*Example:* you're a sole proprietor who took out $30,000 and made $50,000.  The Tax Summary shows $50,000, because you're taxed on what you made, not on what you took out.

### 1099 totals

Some people you pay for work or rent may need a 1099 form.  Smart Ledger adds up what you paid them.  It doesn't file the forms.

1. Open **Vendors**, edit each vendor who needs one, and tick **May need a 1099**.  Ask your accountant if you're unsure.
2. After the year ends, open **1099 Totals** under **Reports**, and choose January 1 through December 31.
3. Save it as Excel or PDF for your accountant or filing service.

Use the **Bank or check** column.  Card payments are kept apart, because the card company reports those.

*Example:* you paid a contractor $3,000 by bank transfer and $500 by card.  The amount for the form is $3,000.

For 2026, most payments count once they reach $2,000 for the year.  The amount can change each year, so check it.  The form for contractors is due January 31.

You'll also need each vendor's tax ID.  Ask them for a Form W-9, and keep it somewhere safe, because Smart Ledger doesn't store tax IDs.

### Send your accountant the year

Choose **New**, then **Walk me through it…**, then **Send my accountant the year**.  Home reminds you when a year ends.

1. Choose the year, and finish anything on the checklist.
2. Look over your Profit & Loss beside the year before.
3. **Email it**, or **Save the file** and send it yourself.  It's one ZIP file with a PDF and an Excel copy of each report: Profit & Loss, Balance Sheet, Trial Balance, General Ledger, Tax Summary, and Unpaid Invoices by Age.  It also has a workbook for their changes and questions.
4. Lock the year.

The file holds your full financial records.  If your accountant has a secure upload page, use that instead of email.

### When your accountant sends back changes

The file you send has a workbook named **Changes to send back**.  Your accountant fills it in with Excel, so they don't need Smart Ledger.

![A change from an accountant, with what it would do and buttons to add or skip it](images/accountant.png)

1. Open **Journal entries**, and choose **From your accountant's file**.
2. Choose the workbook they returned.  Nothing changes yet.
3. Look over each entry.  It says in plain words what it would do.
4. Choose **Add to my books**, or **Skip** it and ask.
5. Answer any questions at the bottom.  Your answers go in the workbook the next time you send that year.

Good to know:

- **It's safe to choose the same file again.**  What you've added is marked, and isn't offered twice.
- **If your books changed after you sent the file,** you see which accounts moved.  Ask whether it matters before adding anything.
- **An entry that doesn't add up** or names an account you don't have can't be added.  The reason is shown, with its row in the file.
- **If the year is locked,** the reason "Change from our accountant" is kept in History.

If they send a list some other way, enter each change as a journal entry, and tick **This is a year-end adjustment from my accountant**.  To see adjustments apart from everything else, open **Trial Balance** and tick **Show adjusting entries separately**.

## Backups

- A backup is made each day Smart Ledger runs.  **Back up now** makes one any time.
- **Restore** replaces your books.  Your current books are saved first.
- **Verify books** checks that everything balances and the file is healthy.
- **Download** saves one yourself.  It isn't locked, so keep it somewhere private.

### Keep a copy somewhere else

If the drive with your books fails, the backups on it are gone too.  Under **Keep a copy somewhere else**, choose **Set it up**.

1. Choose **Pick a folder**, and pick a folder that's copied online, such as OneDrive or iCloud Drive, or a USB drive.  A **Smart Ledger backups** folder is made inside it.
2. Decide whether to lock the copies with a password.  It's a good idea in a shared or cloud folder.
3. Choose **Save and try it**.

From then on, each backup is copied there, read back, and checked.  If a week goes by without a good copy, Home tells you.  The folder keeps your newest 30 copies, plus one from each of the last 12 months.

**Write the password down somewhere safe.**  If you lose it, nobody can open those copies.  The unlocked ones on this computer still work.

**If this computer is lost or broken:** install Smart Ledger on another one, choose **Backups**, then **Restore from a file**, and pick the newest file from that folder.
