import type { Schemas } from './api/client'
import { formatMoney } from './format'

type Task = Schemas['BookTask']
const many = (n: number, one: string, more: string) => (n === 1 ? `One ${one}` : `${n} ${more}`)

/** How each task reads when it still needs doing, when it's done, and where to do it. */
export const taskText: Record<Task['kind'], { to: '/bank' | '/clean-up' | '/accountant' | '/bank/connection' | '/deposits/new' | '/invoices' | '/reports' | '/reconcile' | '/start' | '/recurring' | '/recurring-expenses' | '/equipment' | '/bills' | '/reminders' | '/unbilled' | '/estimates' | '/budgets' | '/guide/year' | '/backups' | '/receipts'; todo: (t: Task) => string; why: string; done: string }> = {
  RecurringStuck: { to: '/recurring', todo: (t) => `${many(t.count, 'recurring invoice', 'recurring invoices')} couldn't be made`, why: 'Open it to see why.  It will be tried again by itself.', done: 'Recurring invoices are up to date' },
  RecurringNew: { to: '/invoices', todo: (t) => `${many(t.count, 'invoice was', 'invoices were')} made for you, ${formatMoney(t.amount)}`, why: 'Check them, then send them.', done: 'Recurring invoices were sent' },
  ExpenseStuck: { to: '/recurring-expenses', todo: (t) => `${many(t.count, 'recurring expense', 'recurring expenses')} couldn't be recorded`, why: 'Open it to see why.  It will be tried again by itself.', done: 'Recurring expenses are up to date' },
  ExpenseLate: { to: '/recurring-expenses', todo: (t) => `${t.names.join(', ')} ${t.count === 1 ? "hasn't" : "haven't"} shown up, ${formatMoney(t.amount)}`, why: 'Import your latest bank activity.  If it won\'t be charged, skip that date.', done: 'Every recurring charge has shown up' },
  ExpenseChanged: { to: '/recurring-expenses', todo: (t) => `${t.count === 1 ? 'A recurring expense' : `${t.count} recurring expenses`} changed: ${t.names.join('; ')}`, why: 'Say whether it\'s the new price, or was just that once.', done: 'Recurring expenses cost what you expect' },
  Equipment: { to: '/equipment', todo: (t) => `${many(t.count, 'purchase', 'purchases')} to add to your equipment list, ${formatMoney(t.amount)}`, why: 'The list is what each year\'s depreciation is worked out from.', done: 'Equipment is on your list' },
  WriteOff: { to: '/equipment', todo: (t) => `Record depreciation for ${t.names[0]}${t.amount ? `, about ${formatMoney(t.amount)}` : ''}`, why: 'Use your accountant\'s amounts, or start from the suggested ones.', done: 'Depreciation is recorded' },
  Bills: { to: '/bills', todo: (t) => `${many(t.count, 'bill', 'bills')} to pay, ${formatMoney(t.amount)}: ${t.names.slice(0, 3).join(', ')}${t.names.length > 3 ? ', and more' : ''}`, why: 'It\'s due soon, or already late.  Record the payment once you\'ve sent it.', done: 'No bills are due' },
  Unbilled: { to: '/unbilled', todo: (t) => `Work for ${many(t.count, 'customer', 'customers')} isn't billed yet, ${formatMoney(t.amount)}`, why: 'It was done in a month that\'s over.  Put it on an invoice.', done: 'Finished work is billed' },
  BankStopped: { to: '/bank/connection', todo: (t) => `The bank connection for ${t.names.join(', ')} needs a look`, why: 'New activity may be missing until it\'s fixed.  Importing a file still works.', done: 'The bank connection is working' },
  BankLines: { to: '/bank', todo: (t) => `${many(t.count, 'bank line', 'bank lines')} to review`, why: 'Say what each one was, so it counts in your books.', done: 'Bank lines reviewed' },
  Deposits: { to: '/deposits/new', todo: (t) => `${many(t.count, 'payment', 'payments')} waiting to be deposited, ${formatMoney(t.amount)}`, why: 'Record the deposit once the checks are at the bank.', done: 'Every payment is in the bank' },
  NotSent: { to: '/invoices', todo: (t) => `${many(t.count, 'invoice', 'invoices')} not sent, ${formatMoney(t.amount)}`, why: 'Customers can\'t pay what they haven\'t seen.', done: 'Every invoice was sent' },
  Reminders: { to: '/reminders', todo: (t) => `${many(t.count, 'late-payment reminder', 'late-payment reminders')} to send, ${formatMoney(t.amount)} owed`, why: 'They\'re written for you.  Read each one, then send it.', done: 'Reminders are up to date' },
  Estimates: { to: '/estimates', todo: (t) => `${many(t.count, 'estimate is', 'estimates are')} waiting for an answer, ${formatMoney(t.amount)}`, why: 'Follow up, then mark each one as accepted or declined.', done: 'Every estimate has an answer' },
  Overdue: { to: '/invoices', todo: (t) => `${many(t.count, 'invoice is', 'invoices are')} overdue, ${formatMoney(t.amount)}`, why: 'A friendly reminder usually does it.', done: 'Nothing is overdue' },
  Uncategorized: { to: '/reports', todo: (t) => `${many(t.count, 'entry', 'entries')} without a real category, ${formatMoney(t.amount)}`, why: 'Open Profit & Loss, choose the uncategorized amount, and give each entry a proper category.  If you don\'t see it, change the dates to last year.', done: 'Everything has a category' },
  Reconcile: { to: '/reconcile', todo: (t) => `Reconcile ${t.names.join(', ')}`, why: 'Check your books against the bank statement.', done: 'Every account is reconciled' },
  StartingBalances: { to: '/start', todo: (t) => `Starting balances are off by ${formatMoney(t.amount)}`, why: 'Something is missing or mistyped.', done: 'Starting balances add up' },
  OverBudget: { to: '/budgets', todo: (t) => `Over budget by ${formatMoney(t.amount)}: ${t.names.join(', ')}`, why: 'From the start of the year through the end of this month.', done: 'Spending is within budget' },
  Receipts: { to: '/receipts', todo: (t) => `${many(t.count, 'receipt', 'receipts')} to put with a charge`, why: 'Smart Ledger suggests a match for most of them.', done: 'Every receipt is with its charge' },
  MissingReceipts: { to: '/receipts', todo: (t) => `${many(t.count, 'charge has', 'charges have')} no receipt, ${formatMoney(t.amount)}`, why: 'Find it now, while you still can, or say that it doesn\'t need one.', done: 'Larger charges have receipts' },
  BackupCopy: { to: '/backups', todo: (t) => t.names.length ? 'No good backup copy in a week' : 'Keep a copy of your backups off this computer', why: 'If this drive fails, a copy somewhere else saves your books.', done: 'Backups are copied somewhere else' },
  CleanUp: { to: '/clean-up', todo: (t) => `${many(t.count, 'likely mistake', 'likely mistakes')} to look at`, why: 'Most came from QuickBooks.  Fix each one, or say it\'s fine.', done: 'Nothing looks wrong' },
  AccountantAsked: { to: '/accountant', todo: (t) => `Answer ${t.count === 1 ? 'a question' : `${t.count} questions`} from your accountant`, why: 'They came in the file your accountant sent back.', done: 'No questions are waiting' },
  YearEnd: { to: '/guide/year', todo: (t) => `Send your accountant the reports for ${t.names[0]}`, why: 'It checks your books first, then puts everything in one file.', done: 'Your accountant has the year\'s reports' },
}
