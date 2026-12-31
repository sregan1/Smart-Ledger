# Accounting rules

1. **Double entry.**  Every transaction posts journal lines that sum to zero.  Positive is a debit.  `LedgerService` is the only writer.
2. **Exact money.**  Whole cents.  Amounts with fractions of a cent are rejected, not rounded.
3. **Nothing disappears.**  Edits keep the earlier version in the audit log.  Voids keep the transaction.
4. **Closed periods.**  Changing anything dated on or before the closing date, or moving something into or out of that range, needs a written reason.
5. **Accounts Receivable** changes only through invoices, credit memos, and payments, so it always matches what customers owe.
6. **Cash basis** is calculated from payments, never stored twice.  A partial payment is spread across invoice lines in proportion.  Shares are worked from the running total paid, so a fully paid invoice gives every line exactly its amount.
7. **Retained earnings** roll forward automatically at each fiscal year start.
