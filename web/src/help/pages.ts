export interface PageHelp { title: string; points: string[] }

export const pageHelp = {
  home: { title: 'About this page', points: [
    'The figures come from your books as of today.  "Needs your attention" lists what\'s left to do, so an empty list means you\'re up to date.',
    'Cash in the bank can differ from your bank\'s website, because recent checks and payments take time to clear.',
    'Smart Ledger is being built in stages.  Invoicing, payments, expenses, bank imports, reconciling, and reports all work now.',
    'Run it beside your current accounting software for a few months, and compare the two, before you rely on it alone.',
  ] },
  start: { title: 'How starting balances work', points: [
    'Without these, your new books would think you began with nothing.',
    'Wait until your old books are final for the year.  If something changes later, come back and correct it here.',
    'Use the cash-basis balance sheet.  Unpaid invoices are entered one by one instead, so Smart Ledger knows who owes what.',
    'When you finish, the Balance Sheet here should match the old one, line for line.',
  ] },
  monthEnd: { title: 'Why do this every month?', points: [
    'Mistakes are easy to fix while you still remember what happened, and hard a year later.',
    'Work from the top.  Each item checks itself off as you finish it.',
    'Locking sets the closing date.  Changing anything in a locked month then asks for a reason, which is kept in History.',
  ] },
  invoices: { title: 'How invoices work', points: [
    'An invoice counts as soon as you save it: what the customer owes you goes up, and so does your income.  On cash-basis reports, the income waits until you\'re paid.',
    '"Not sent" only reminds you to send it.  Choose "Email" to send it from here, or send the PDF yourself and choose "Mark as sent".',
    'Editing changes the original; the earlier version is kept in History.',
    'To cancel an invoice, void it.  To lower one you already sent, a credit memo leaves a clearer trail for your customer.',
  ] },
  creditMemos: { title: 'How credit memos work', points: [
    'A credit memo is the opposite of an invoice: it lowers what a customer owes and takes back the income.',
    'After saving it, apply it to one or more of the customer\'s unpaid invoices.  You can use part now and the rest later.',
    'Choose the same "Counts as" account as the original invoice line, so the right income is reduced.',
  ] },
  payments: { title: 'How payments work', points: [
    'Record a payment when money arrives, and choose the invoices it covers.  That lowers what the customer owes.',
    'A payment isn\'t new income on the accrual basis, because the invoice already counted.  On the cash basis, this is when the income counts.',
    'Checks wait in Undeposited Funds until you record the bank deposit.  ACH and wire payments go straight to the bank account.',
    'If a customer pays too much, the extra is kept as credit for their next invoice.',
  ] },
  deposits: { title: 'How deposits work', points: [
    'Your bank shows several checks deposited together as one amount.  A deposit here groups them the same way, so the two match.',
    'ACH and wire payments don\'t need this.  They\'re already in the bank.',
    'If the bank took a fee, add it as a negative amount.',
    'Don\'t type customer money in as something else.  Record the payment first, or it would be counted as income twice.',
  ] },
  expenses: { title: 'How expenses work', points: [
    'An expense lowers your bank balance, or raises what you owe on a credit card, and counts toward a category such as Rent.',
    'A card purchase counts on the day you buy, not the day you pay the card.  Paying the card is a transfer.',
    'If one purchase covers several categories, split it.',
    'Attach the receipt as a PDF or photo.  It\'s stored in your books, so your backups include it.',
    'Not sure of the category?  Use Uncategorized Expense and ask your accountant later.',
  ] },
  bank: { title: 'How bank activity works', points: [
    'Download your activity from the bank\'s website as a QFX, OFX, or CSV file, then import it here.  QFX or OFX is best: each line has its own ID.',
    'Importing doesn\'t change your books.  Each line waits here until you say what it was.',
    'If you already entered it, match it.  That keeps it from being counted twice.  If not, add it from here.',
    'It\'s safe to import dates that overlap.  Lines you already have are skipped.',
    'Rules remember what you chose, so next month most lines are one click.  You still approve each one.',
    'Leave out only lines that aren\'t the business\'s, or that are truly duplicates.',
  ] },
  reconcile: { title: 'How reconciling works', points: [
    'Reconciling means checking your books against the bank\'s own statement, once a month.  It\'s how you find anything missed, doubled, or mistyped.',
    'Enter the ending date and balance from the statement, then tick each item that appears on it.  Anything matched to your bank is ticked for you.',
    'When the difference reaches zero, you\'re done.  Anything not ticked, such as a check nobody has cashed, waits for a later statement.',
    'Finished items are protected: their amounts can\'t change unless you reopen the reconciliation.  You can still fix a category.',
    'Never add a made-up entry just to reach zero.  A difference always has a cause.',
  ] },
  transfers: { title: 'How transfers work', points: [
    'A transfer moves money between your own accounts.  It never changes your profit.',
    'To pay a credit card: from your bank account, to the card.',
    'To take money out as an owner: from your bank account, to Shareholder Distributions.  Wages to yourself are different, and go through payroll.',
    'To put your own money in: from Additional Paid-In Capital, to your bank account.',
  ] },
  vendors: { title: 'How vendors work', points: [
    'A vendor is anyone you pay.  You can record an expense without one, but naming them makes reports more useful.',
    'The usual category fills in for you, and you can change it on any expense.',
    'Vendors are never deleted.  Make one inactive to hide it.',
  ] },
  customers: { title: 'How customers work', points: [
    'A customer is anyone you bill.  Their email, address, and payment terms will fill in on invoices.',
    'Customers are never deleted, so history stays complete.  Make a former client inactive to hide them.',
    'Importing adds names you don\'t have yet.  It never overwrites a customer, and it shows you a preview first.',
  ] },
  services: { title: 'How services work', points: [
    'A service is something you bill for.  Choosing it on an invoice fills in the description, rate, and income account.',
    'The rate is only a starting point.  Changing it here never changes invoices already made.',
    'The income account decides where the money shows on your Profit and Loss report.',
  ] },
  accounts: { title: 'How accounts work', points: [
    'An account is a bucket money is tracked in.  Every transaction moves money between at least two.',
    "The type decides which report an account appears on.  Once an account has transactions, its type can't change.",
    "Accounts aren't deleted, because past reports rely on them.  Make one inactive to hide it from new entries.",
  ] },
  journal: { title: 'How journal entries work', points: [
    "Most everyday records have their own forms.  Use a journal entry for anything that doesn't, such as payroll run by an outside provider.",
    'For payroll, start from the "Payroll from a provider" template, and copy the amounts from your provider\'s summary.  You can save your own templates, too.',
    'Every entry has at least two lines, and total debits must equal total credits.',
    'A debit makes assets and expenses go up.  A credit makes income, debts, and the owners\' share go up.  "What will this do?" spells it out before you save.',
    'To cancel an entry, void it.  It stops counting but stays on file.',
    'If you\'re unsure how to record something, ask your accountant.',
  ] },
  reports: { title: 'How reports work', points: [
    'Reports are built from your entries each time you open them, so they\'re always current.',
    'Choose any number to see what it\'s made of, then open an entry to fix it.',
    'Cash basis counts income when you\'re paid.  Accrual counts it when you bill.  Most small consulting businesses file on the cash basis, but check with your accountant.',
    'Every report can be saved as a PDF or an Excel file.',
  ] },
  ProfitAndLoss: { title: 'Why these numbers?', points: [
    'This is what you earned, less what it cost to earn it, between two dates.  What\'s left is your profit.',
    'Card payments, transfers, loans, and owner distributions aren\'t here, because they don\'t change your profit.',
    'On the cash basis, unpaid invoices are left out, and so are payments not yet applied to an invoice.',
    'Your own salary counts as an expense.  Money you take out as a distribution doesn\'t.',
  ] },
  BalanceSheet: { title: 'Why these numbers?', points: [
    'This is what the business has and what it owes at the end of one day.  What\'s left over belongs to the owners.',
    'The two totals always match.  If they ever differ, run Verify Books on the Backups page.',
    'Retained Earnings is profit kept from earlier years.  "Profit so far this year" is the current year\'s, and moves there on its own next year.',
    'On the cash basis, unpaid invoices don\'t appear.  A negative amount owed by customers is money received but not applied to an invoice.',
  ] },
  TrialBalance: { title: 'Why these numbers?', points: [
    'Each line is the total of every entry in that account up to the date you choose.  Accountants often ask for this report.',
    'Income and expenses start over at the beginning of each year.  Profit from earlier years appears in Retained Earnings.',
    'The two totals must match.  If they ever differ, run Verify Books on the Backups page.',
  ] },
  GeneralLedger: { title: 'Why these numbers?', points: [
    'Every entry in every account, in date order, with a running balance.',
    'Amounts are shown in the account\'s own direction: a purchase raises an expense, and lowers the bank.',
    'Income and expense accounts count only the dates shown, so they agree with Profit & Loss.',
  ] },
  Aging: { title: 'Why these numbers?', points: [
    'Who owes you, sorted by how late each invoice is.  Lateness counts from the due date, not the invoice date.',
    'Unused credit is money or a credit memo you haven\'t applied to an invoice yet.  It lowers what the customer owes overall.',
    'The older a debt gets, the harder it is to collect, so start at the right.',
  ] },
  IncomeByCustomer: { title: 'Why these numbers?', points: [
    'Where your income comes from.  The total agrees with Profit & Loss for the same dates.',
    '"Not from a customer" is income recorded without an invoice, such as bank interest.',
    'If one customer is most of your income, losing them would hurt.  That\'s worth knowing early.',
  ] },
  ExpensesByVendor: { title: 'Why these numbers?', points: [
    'Who you pay the most.  The total agrees with the expenses on Profit & Loss for the same dates.',
    '"No vendor named" is spending recorded without choosing who was paid, and anything entered as a journal entry.',
  ] },
  backups: { title: 'How backups work', points: [
    'A backup is one file holding your complete books.  Smart Ledger makes one each day that it runs.',
    'Backups stay on this computer.  Download a copy to a second drive or cloud folder regularly, so a failed disk can\'t take both.',
    "Backup files aren't encrypted.  Store copies somewhere private.",
    'Restoring replaces your books with the backup.  Your current books are saved first, so you can go back.',
    'Your sign-in is not part of a backup and is unaffected by restoring.',
  ] },
  settings: { title: 'About settings', points: [
    'Company details and your logo will appear on invoices.',
    'Cash basis counts income when you are paid.  Accrual counts it when you bill.  Confirm with your accountant which you file taxes on.',
    'Set the closing date after finishing a period, so it can\'t be changed by accident.',
  ] },
  email: { title: 'How email works', points: [
    'Invoices go out from your own email address, so replies come to you.',
    'You always see the message and can change it before it\'s sent.  The PDF is attached for you.',
    'Every email is listed on its invoice.  "Sent" means your mail provider accepted it; a wrong address may still bounce back to your inbox.',
    'Restoring a backup on another computer means setting up email again there, because passwords aren\'t kept in backups.',
  ] },
  history: { title: 'About history', points: [
    'Every change to your books is recorded here and can\'t be edited or removed.',
    'A reason appears when someone changed a period that was closed.',
  ] },
} satisfies Record<string, PageHelp>
