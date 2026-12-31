export interface Term { term: string; plain: string; detail: string }

export const glossary: Term[] = [
  { term: 'Account', plain: 'A bucket that money is tracked in', detail: 'Checking, Rent, and Consulting Income are all accounts.  Every dollar is recorded in at least two of them.' },
  { term: 'Accounts Receivable', plain: 'Money customers owe you', detail: 'It goes up when you send an invoice and down when the customer pays.' },
  { term: 'Accrual basis', plain: 'Income counts when you bill it', detail: 'An invoice counts as income on its own date, even if the customer pays months later.' },
  { term: 'Asset', plain: 'Something the business has', detail: 'Cash, money owed to you, and equipment are assets.' },
  { term: 'Balance Sheet', plain: 'What you have and what you owe on one day', detail: "Assets on one side; debts and the owners' share on the other.  The two sides always match." },
  { term: 'Cash basis', plain: 'Income counts when you get paid', detail: 'An invoice counts as income only when the money arrives.' },
  { term: 'Chart of accounts', plain: 'Your list of accounts', detail: 'The full set of buckets your money can be recorded in.' },
  { term: 'Closing date', plain: 'A lock on finished periods', detail: "Entries on or before this date can't be changed without giving a reason.  Set it after you file taxes or finish a year." },
  { term: 'Debit and credit', plain: 'The two sides of every entry', detail: 'They are not "good" and "bad."  A debit makes assets and expenses go up.  A credit makes income, debts, and the owners\' share go up.  The two sides of an entry are always equal.' },
  { term: 'Equity', plain: "The owners' share", detail: 'What would be left if you sold everything the business has and paid everything it owes.' },
  { term: 'Expense', plain: 'Money spent running the business', detail: 'Software, rent, travel, and wages.' },
  { term: 'Income', plain: 'Money earned', detail: 'For a consulting business, mostly fees for your work.' },
  { term: 'Journal entry', plain: 'A record made directly in the accounts', detail: 'Used for things that have no form of their own, such as payroll from an outside provider.' },
  { term: 'Liability', plain: 'Money the business owes', detail: 'Credit card balances, loans, and taxes not yet paid.' },
  { term: 'Payment terms', plain: 'How long a customer has to pay', detail: '"Net 30" means payment is due 30 days after the invoice date.' },
  { term: 'Retained Earnings', plain: 'Profit kept from earlier years', detail: 'Smart Ledger moves it here automatically each new year.  You never need a closing entry.' },
  { term: 'Trial balance', plain: 'A check that the books add up', detail: 'Lists every account balance.  Total debits must equal total credits.' },
  { term: 'Undeposited Funds', plain: "Checks you haven't taken to the bank", detail: 'Lets several checks be grouped so that they match the single deposit your bank shows.' },
  { term: 'Void', plain: 'Cancel without erasing', detail: "A voided entry no longer counts in any balance, but stays on file so there's a record of what happened." },
]
