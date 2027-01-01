# Accounting rules

1. **Double entry.**  Every transaction posts journal lines that sum to zero.  Positive is a debit.  `LedgerService` is the only writer.
2. **Exact money.**  Whole cents.  Amounts with fractions of a cent are rejected, not rounded.
3. **Nothing disappears.**  Edits keep the earlier version in the audit log.  Voids keep the transaction.
4. **Closed periods.**  Changing anything dated on or before the closing date, or moving something into or out of that range, needs a written reason.
5. **Accounts Receivable** changes only through invoices, credit memos, payments, and refunds, so it always matches what customers owe.
6. **Cash basis** is calculated from payments, never stored twice.  A partial payment is spread across invoice lines in proportion.  Shares are worked from the running total paid, so a fully paid invoice gives every line exactly its amount.
7. **Invoices and credit memos** post as soon as they're saved: an invoice debits Accounts Receivable and credits income and sales tax, and a credit memo does the reverse.  Sending is tracked separately.
8. **Applied credits on the cash basis.**  Applying a credit memo recognizes that part of the invoice's income and the same amount of the credit memo's own lines, so the net is zero and the reduction lands on the income the credit names.
9. **Applied amounts** are never dated before the invoice or its payment or credit, and can't exceed what is left on either side.
10. **Voiding a paid invoice** releases its payments and credits.  The payment stays on the books as unused credit.
11. **Sales tax** is worked out once on the taxable total, then rounded to the cent.
12. **Retained earnings** roll forward automatically at each fiscal year start.
13. **Customer payments** debit the bank or Undeposited Funds and credit Accounts Receivable.  Each part applied to an invoice counts on the later of the payment date and the invoice date.
14. **Money not applied to an invoice** stays as a credit in Accounts Receivable, on both bases, until it's applied.  It isn't income before then.
15. **Undeposited Funds** changes only through payments and deposits, so it always matches the checks on hand.  A deposited payment's amount, date, and account are locked while it's in the deposit.
16. **Expenses** credit the bank account or card and debit the categories.  Card purchases count on the purchase date, on both bases.
17. **Transfers** only touch balance sheet accounts, so they never change profit.  Paying a credit card is a transfer.
18. **Bank lines** affect the ledger only when you add them, or when a rule you made automatic does (rule 39).  Each is matched to one entry with exactly the same amount on that account, or makes one.
19. **Duplicate bank lines** are recognized by the bank's ID and amount.  Without an ID, copies with the same date, amount, and description are counted, so two real purchases both come in but a repeat import doesn't.
20. **Matched entries** can't change amount or account until the match is undone.  Voiding one puts its bank line back to review.
21. **Reconciliations** run in date order, each beginning where the last ended, and finish only at a difference of zero.  Finished items can't be voided or change amount or account.  Only the latest can be reopened.
22. **Profit & Loss** and **Balance Sheet** are added up from the ledger each time.  Profit for the current fiscal year is shown in equity on its own line until the next year begins.
23. **Aging** is always as billed, and counts lateness from the due date.  Only payments and credits dated by the chosen day are counted, so a past date shows what was owed then.
24. **Starting balances** are one entry dated the day before the books begin.  Any difference goes to Opening Balance Equity, which should end at zero.  Last year's net income goes to Retained Earnings.
25. **Uncleared items** at the start are separate entries on that account, and the main entry holds the rest, so together they equal the old book balance and the bank's own figure is reconciled first.
26. **Old unpaid invoices** keep their original dates.  On accrual, their income falls in the old year and reaches Retained Earnings.  On the cash basis, it counts when paid.
27. **Customer refunds** debit Accounts Receivable and credit the bank or card, and use up a payment's or credit memo's unused amount.  Returning unapplied money never changes profit.  Refunding a credit memo lowers cash-basis income on the refund date.  A refunded credit can't be voided, or edited below what was paid back.
28. **Projects, time, and unbilled work** never touch the ledger.  Money moves only when an invoice is saved.
29. **Billed once.**  Each time entry and billable cost belongs to at most one invoice line, set in the same database transaction that saves the invoice.  Voiding the invoice or removing the line releases it.  Billed work is locked.
30. **Hours** are kept in whole minutes and added up before becoming hours with four decimal places.  The amount is always the hours shown times the rate shown.
31. **Fixed fees** can't be billed past their total.  A stage that would leave or exceed the fee by two cents or less is rounding, and bills exactly what's left.
32. **Retainers:** extra hours in a month are the month's billable time beyond the included hours, less any extra already billed.
33. **Billable costs** can come from an expense or a bill, and stay in their expense category.  What's billed goes to Reimbursed Expense Income, so profit changes only by the markup.
34. **Estimates never touch the ledger.**  Only the invoices made from one do.
35. **An estimate can't be billed past its own amounts.**  This is checked line by line, in the transaction that saves the invoice.  Lines added to the invoice for extra work don't count against it.
36. **Stages add up to the estimate, to the cent.**  Each stage is split across the lines in proportion to what's left on each, and the last stage takes exactly what remains.  Sales tax is rounded on each invoice, so the last invoice's tax may differ by a cent or two to match the estimate.
37. **Recurring invoices** are ordinary invoices with the scheduled date.  They count on the accrual basis right away, and on the cash basis when paid.  Each scheduled date makes at most one, even if that one is voided later.  Nothing is posted to a locked period.
38. **Statements** come from the same open items as the aging report, so the two always agree.  An activity statement starts from everything before its first date, and ends at the same balance.
39. **Automatic bank rules** add a line only when nothing about it is in doubt.  A line waits for a person when an entry or unpaid invoice has the same amount, when money in names a customer or equals undeposited checks, when another file has a line with the same date and amount, when its month is locked, or when it was undone before.
40. **Profit by Project** uses the same ledger lines as Profit & Loss, and only adds which project each one was for.  On the cash basis, a payment is shared across an invoice's lines the same way as in rule 3 of the cash basis, so each project gets its own part.  An expense or bill belongs to its project; without one, it belongs to the customer it will be billed to.  Everything else is listed as not for a customer.
41. **Cash Flow** is the opposite of everything that happened outside the cash accounts, so it always equals the change in bank accounts and undeposited checks.  Cards, unpaid bills, and tax you hold are part of running the business.  An account with "Accumulated" in its name is treated as a write-off, not a purchase.  Starting balances are shown on their own line, because they didn't happen in the period.
42. **Budgets** are kept by month and category, apart from the ledger.  Budget vs. Actual always covers whole months, and lists spending that has no budget.  A category is over when its spending from the start of the fiscal year is more than its budget through the end of the current month.
43. **The Tax Summary** puts each income and expense account on one line of the return the business files: Schedule C, Form 1065, or Form 1120-S, checked against the 2026 forms, or Form 1120, checked against the 2025 form.  Changing the kind of business moves accounts to the other form's lines, and never changes an amount.  Meals are split in half between other deductions and nondeductible expenses, with an odd cent going to the deduction.  Accounts without a line are listed.  The last section must equal the profit on Profit & Loss.
44. **Adjusting entries** are ordinary journal entries with a mark.  They count everywhere, and the Trial Balance can show them apart from the rest.
45. **Verify Books** also compares Profit by Project, Cash Flow, and Tax Summary with Profit & Loss and your cash for the latest year, on both bases.

## Imported history

46. **History covers only the time before the books begin**, and only when they begin on the first day of a fiscal year.  Otherwise the starting balances already hold part of the year's income and costs.
47. **Imported invoices, payments, and expenses are ordinary entries.**  A stand-in bank account, "Paid in the old books," takes the place of the old bank accounts and cards.
48. **One balancing entry,** dated the last day of the old books, reverses what history did to every balance except receivables, with the other side in Retained Earnings.  From the first day of the new books, cash-basis balances are the same with or without the import.  Verify Books checks this.
49. **Sales tax on the unpaid part of an invoice isn't reversed.**  On the cash basis, it's owed once the customer pays.
50. **Payments are matched to invoices** by equal amount, then an invoice number in the memo, then the oldest first.  Payments the file can't match become credit.  A deposit recorded straight to Accounts Receivable counts only toward invoices that no payment covered, because it's often a second copy of a payment.  Any part left over is reported, and never becomes credit.
    - **From a portable file,** QuickBooks' own record of what each payment paid is used instead.  A payment it never used stays as credit.
    - A payment that never went to the bank, and a deposit of the same amount straight from the same customer within 60 days, are the same money.
51. **Bills become expenses on the day they were paid.**  Partial payments split each line in proportion, and add up to the whole bill to the cent.
52. **The same transaction never comes in twice.**  Its QuickBooks transaction number is kept with it.  If the report leaves that out, its type, date, number, name, and amount are used.  Reports, portable files, and QuickBooks Online number transactions differently, so history comes from only one kind.
53. **Removing an import deletes its entries**, the one exception to voiding.  It's refused if anything entered later depends on them.

**Portable files** are used only when every transaction balances, every account adds up to the balance QuickBooks stores for it, and there's one currency.

**QuickBooks Online files** are used only when the Journal matches every account on the Balance Sheet, and on the Profit and Loss if it's there, to the cent.  Retained Earnings and net income are compared as one amount, because each year's profit is never posted to an account.  A cash-basis report can prove only bank accounts, cards, loans, and fixed assets, and the page says so.  Which payment a deposit holds is worked out from the amount and the customer.

**Starting balances from a portable file or QuickBooks Online** are each account's total on the last day of the old books.  Receivables, payables, and Opening Balance Equity are left out, and Retained Earnings is whatever makes both sides match.  Money received in the last 60 days and not yet deposited is added to the bank account.  Older undeposited money is left out and reported.  Nothing is saved until you save it.

## Bills, payroll, and equipment

54. **Bills** debit their categories and credit Accounts Payable on the bill's date.  A vendor credit does the reverse.  Paying one debits Accounts Payable and credits the bank or card.
55. **Bills on the cash basis** count when they're paid, the same way invoices do.  A part payment is spread across the bill's lines in proportion, worked from the running total, so a fully paid bill gives every line exactly its amount.
56. **Using a vendor credit** counts that part of the bill's cost and takes off the same amount of the credit's own lines, so the net is zero.
57. **Unpaid Bills by Age** is always as billed, and its total equals Accounts Payable from bills.  Verify Books checks this.
58. **Recurring expenses** are ordinary expenses.  Each due date is met by at most one, whether it was recorded for you, typed, or added from the bank.
59. **Pay runs** debit wages, the company's share of taxes, and its contributions.  They credit the bank for take-home pay and Payroll Liabilities for everything still to be paid, or the bank for all of it if the provider takes it in one withdrawal.  Take-home pay must equal gross pay less what was held back, to the cent.  Tax payments are taken to cover the oldest payday first.
60. **Depreciation** is one adjusting entry on the last day of a fiscal year, and only once that year is over.  The suggestion spreads what's left evenly over the months left, so the total always comes out to exactly the cost.
61. **Selling or removing equipment** takes its cost and its accumulated depreciation off the books.  The gain or loss is what you received, less what hadn't been written off.
62. **1099 totals** count money sent from a bank account to marked vendors, by payment date, on either basis.  Refunds are taken off.  Card payments and costs from imported history are shown apart.  Journal entries aren't included.
63. **Sales receipts** are an invoice and a payment for all of it, on the same date, saved in one database transaction.  Neither half can be changed or voided without the other, so they count as income on the same day on both bases.  Verify Books checks each pair.
64. **Tags** are kept on ledger lines and only sort them.  Profit & Loss by tag uses the same ledger lines, on either basis, and a payment is shared across an invoice's lines the same way as in rule 3 of the cash basis.  Every tag plus **No tag** must equal the plain Profit & Loss, and Verify Books checks that.
65. **The bank connection** brings in the same kind of lines as a bank file, and posts nothing by itself.  A line is known by the bank's own ID, so asking about the same days again adds nothing.  A line from a file and a line from the connection are the same one when the account, date, and amount match, and each can be paired only once: two equal charges on one day stay two.  Lines that are close but not the same are marked as possible duplicates.  Charges still pending at the bank are left out until they're final.
66. **A write-off** is a credit memo for what an invoice still owes.  It mirrors the unpaid share of every line and of the sales tax, split the same way the cash basis splits a payment, and it's applied on its own date.  So on the cash basis every account nets to zero, and on the accrual basis income goes down on that date.  It can't be changed, and its invoice is locked, until it's voided.  Verify Books checks that each one clears exactly its own invoice.
67. **Clean up** only reads the books.  Marking something as fine is kept with its amount, so it's listed again if the amount changes.
68. **Changes from an accountant** are ordinary adjusting entries, added one at a time and only by you.  Debits must equal credits to the cent, and nothing in the file is guessed.  An entry counts as already added when an adjusting entry has the same date and the same total for each account.
69. **The look of a document** never changes an amount.  Hours and rates can be hidden, but the amount of each line, tax, and the total always show.
70. **Your own fields** hold only words.  They never reach the ledger.  One that's filled in anywhere can be hidden but not deleted.
71. **A report you design** reads the same ledger lines as Profit & Loss.  With nothing left out, its profit is the same to the cent, on both bases, and **Verify Books** checks that.  What's left out is named on the report.  A line's amount, for **At least** and **At most**, is what counts on the basis chosen.
72. **A loan** owes exactly what its account says, so it can't disagree with the Balance Sheet.  Borrowing isn't income.  In each payment, only the interest is a cost, and the rest lowers what's owed.  Interest is a twelfth of the yearly rate, or counted by the day over 365 days, on what was owed on the payment's date, rounded to the cent.  What you type always wins.  A payment can't take a loan below zero on any date.  Comparing with a lender's statement changes nothing by itself, and putting the difference in interest is an ordinary journal entry on the statement's date.

## Practice company

The sample books cover the 15 months before the current one: a plain year, then three busier months with work left for you to do.  Dates move, but amounts don't, so these totals always hold before you change anything.

The last three months:

| Total | Cash basis | Accrual basis |
|---|---|---|
| Checking | 15,725.50 | 15,725.50 |
| Savings | 10,500.00 | 10,500.00 |
| Customers owe | none | 8,625.00 |
| Consulting income | 18,500.00 | 24,725.00 |
| You owe vendors: one bill for brochures | none | 450.00 |
| Expenses | 18,034.50 | 18,484.50 |
| Profit | 465.50 | 6,240.50 |

The year before them:

| Total | Cash basis | Accrual basis |
|---|---|---|
| Consulting income: 392 hours at 140.00, 12 months at 1,000.00, and 2,400.00 not paid until later | 66,880.00 | 69,280.00 |
| Expenses: 12 months of 5,287.75, plus 420.00 and 300.00 | 64,173.00 | 64,173.00 |
| Profit | 2,707.00 | 5,107.00 |

Balances are as of the end, before you change anything.  Retained Earnings starts at 30,853.00.

Its projects cover each kind of billing.  None of this is in the totals above until it's invoiced:

| Work | Amount |
|---|---|
| Hours worked | 165:00 |
| Summit Dental Group, hourly | 120:00, all billed |
| Riverside Arts Alliance, fixed fee of 5,000.00 | 14:00, with 3,750.00 left to bill |
| Maple Street Bakery, retainer with 8 hours a month | 25:00, with 2 extra hours to bill: 300.00 |
| Cedar & Stone Architects, hourly | 6:00 to bill: 900.00 |
| Open estimate for Riverside Arts Alliance | 4,200.00 |

Payroll, contractor, and equipment totals are the same on both bases:

| Total | The year before | The last three months |
|---|---|---|
| Gross pay | 42,000.00 | 12,000.00 |
| Take-home pay | 32,553.00 | 9,300.00 |
| Pat Rivera, who may need a 1099 | 6,000.00 | 1,800.00 |

The office furniture cost 4,200.00, and 1,400.00 of it was written off before these books.  The remaining 2,800.00 is spread over the four years left, which is 700.00 for each full year.

Its budget is the same each month: 8,000.00 of income and 5,996.00 of spending.  In the last month, spending is 6,011.50 before the bank lines are sorted, with software 20.00 over.

Sorting the three waiting bank lines (6,000.00 received, 12.00 fee, 23.40 lunch) brings Checking to 21,690.10, which matches the made-up statement, and cash-basis profit to 6,430.10.
