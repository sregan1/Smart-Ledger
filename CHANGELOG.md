# What's new

Each section becomes the notes of its release, and what Smart Ledger shows under **Settings**, then **Version and updates**.  Write for the people who use it, one short line for each change.

## 0.10.0

- Smart Ledger runs on a Mac.  This is a preview: it passes every test on real Macs, but few people have used it yet.  There's a download for Apple chips and one for Intel.
- A backup made on Windows opens on a Mac, and the other way around.  Saved passwords, such as email's, are typed in again.
- Receipts with a see-through background can be read on a Mac, as well as photos and scans.
- Backup copies can't be pointed at a network folder written with forward slashes, which would have failed later.

## 0.9.0

- Move from QuickBooks Online with the file it exports: lists, starting balances, and history.  It's checked against QuickBooks' own Balance Sheet to the cent.  This is new, so look it over before importing.
- Smart Ledger now fits sole proprietors, partnerships, and C corporations too, with the right accounts and tax form for each.  Setup asks which you are, and you can change it in Settings.
- Give other people on your computer their own sign-in, under Settings, then Users.  History shows who changed what.
- Easier with a keyboard or a screen reader.  Each page says its name as it opens, and every column and hint is read out.
- Each new version is now tested by opening books made by every version ever published, and comparing every balance.
- The whole app was checked the way an attacker would look at it.  What was checked is in SECURITY.md.
- A budget you start partway through the year no longer counts what you spent before it began.

## 0.8.0

- Your accountant can send changes back.  The year's file now has a workbook they fill in with Excel, and you approve each change before it's added.
- They can ask questions in it too, and your answers go back with the next file.
- Choose how your invoices look: three layouts, your own color, and whether hours and rates show.  You see it before you save, and estimates and statements match.
- Add your own fields to customers, projects, and invoices, up to five each.  Search for what's in them, and choose which ones your customers see.
- Design your own report: pick customers, vendors, projects, categories, tags, or amounts, then how it's grouped and which columns show.  Save it to use again.
- Email a set of saved reports to your accountant in one step.
- Loans: enter one once, and each payment is split into interest and principal for you.  Compare what you owe with the lender's statement, and see when it will be paid off.  Bank activity recognizes the payments.

## 0.7.0

- Connect your bank, and new bank and card activity arrives by itself each day.  It's optional, read only, and nothing reaches your books until you approve it.
- A charge that comes from both a file and the connection is counted once.
- Paste in a payment link from a company you choose, such as Stripe or PayPal, and it appears on unpaid invoices and in their emails.
- Write off an invoice that won't be paid, in one step.  Your cash-basis reports don't change.
- Add a late fee to an overdue invoice.
- Work through likely mistakes from your old books on the new **Clean up** page.  Fix each one, or say it's fine.
- Add your customer's purchase order number to invoices and estimates.
- Changing or pausing a recurring invoice no longer drops its tags.

## 0.6.0

- Bill a customer for a cost on a bill you'll pay later, with a markup if you like.  It works just like a cost on an expense.
- Paid on the spot?  A sales receipt records the work and the payment in one step.
- Split your profit by parts of your business with tags.  QuickBooks calls these classes.
- On January 1, Home no longer stops listing last year's entries that still need a category.

## 0.5.0

- Bring in everything from QuickBooks with one file: a portable company file (.qbm).  It has your lists, your balances, and your history.
- Each payment goes to the invoice QuickBooks says it paid, and invoices keep their hours, rates, and due dates.
- Starting balances fill themselves in from that file, for you to check before saving.
- Likely mistakes in the old books are listed first, such as money recorded twice, so you can fix them before moving.
- After importing, each year and each account is compared with QuickBooks to the cent.
- A file that can't be fully read, or doesn't add up, is refused.  Importing from a report still works.

## 0.4.1

- Smart Ledger is open to everyone on GitHub, so anyone can download it, and the notice about newer versions works.
- The user guide explains how to find your way around, including search, help, and history.
- There's now a private way to report a security problem, and a simple form for other problems and ideas.
- Nothing about your books or how they're added up has changed.

## 0.4.0

- Move from QuickBooks with a dated checklist that compares both sets of totals.
- Importing QuickBooks history leaves out payroll taxes you owe, and counts a customer's payment once when QuickBooks has it twice.
- Starting balances say which way each account's amount goes, and ask about any that look backward.
- Keep a checked copy of your backups on another drive or in OneDrive, locked with a password if you like.
- Drop in receipts, and Smart Ledger suggests the charge each one belongs to.
- Set up rent, software, and other repeating costs once.  Smart Ledger recognizes each charge, and tells you if one is missing or its price changes.
- Record each payday from your payroll provider's summary on one form that checks the numbers.
- See what you paid each vendor who may need a 1099, with card payments left out.
- Enter bills to pay later, use vendor credits, and see what's due.  A payment in your bank activity is matched to its bill.
- List your equipment, record each year's depreciation, and sell or retire things with the gain or loss worked out.
- Save a report with its dates, comparison, and columns, and download several together.
- See which version you have at the top of the menu, and find out when a newer one is ready.
