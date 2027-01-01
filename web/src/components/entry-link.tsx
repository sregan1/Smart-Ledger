import type { ReactNode } from 'react'
import { Link } from '@tanstack/react-router'
import type { Schemas } from '../api/client'

const link = 'underline decoration-slate-400 underline-offset-2 hover:decoration-emerald-700 hover:text-emerald-800 dark:hover:text-emerald-300'

/** Opens the page of any entry in the books.  Without one, it's plain text. */
export function EntryLink({ type, id, children }: { type: Schemas['TransactionType'] | null | undefined; id: number | null | undefined; children: ReactNode }) {
  const params = { id: String(id) }
  switch (id == null ? null : type) {
    case 'Invoice': return <Link to="/invoices/$id" params={params} className={link}>{children}</Link>
    case 'CreditMemo': return <Link to="/credit-memos/$id" params={params} className={link}>{children}</Link>
    case 'Payment': return <Link to="/payments/$id" params={params} className={link}>{children}</Link>
    case 'Deposit': return <Link to="/deposits/$id" params={params} className={link}>{children}</Link>
    case 'Expense': return <Link to="/expenses/$id" params={params} className={link}>{children}</Link>
    case 'Payroll': return <Link to="/payroll/$id" params={params} className={link}>{children}</Link>
    case 'Bill': case 'VendorCredit': return <Link to="/bills/$id" params={params} className={link}>{children}</Link>
    case 'BillPayment': return <Link to="/bill-payments/$id" params={params} className={link}>{children}</Link>
    case 'WriteOff': case 'Disposal': return <Link to="/equipment" className={link}>{children}</Link>
    case 'Transfer': return <Link to="/transfers" className={link}>{children}</Link>
    case 'Journal': return <Link to="/journal" className={link}>{children}</Link>
    case 'Refund': return <Link to="/refunds/$id" params={params} className={link}>{children}</Link>
    case 'OpeningBalance': return <Link to="/start" className={link}>{children}</Link>
    default: return children
  }
}
