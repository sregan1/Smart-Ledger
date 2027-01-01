import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import type { Schemas } from '../api/client'
import { PageHeader } from '../components/help'
import { StatusBadge } from '../components/status'
import { DataTable } from '../components/table'
import { Button, EmptyState, ErrorNote, Loading } from '../components/ui'
import { formatDate, formatMoney, toCents } from '../format'
import { pageHelp } from '../help/pages'
import { remindersQuery, saleKinds, salesQuery, type SaleKind } from '../sales'

type Row = Schemas['SaleSummary']

const filters: Record<SaleKind, { label: string; test: (r: Row) => boolean }[]> = {
  Invoice: [
    { label: 'All', test: () => true },
    { label: 'Unpaid', test: (r) => r.balance > 0 },
    { label: 'Overdue', test: (r) => r.status === 'Overdue' },
    { label: 'Not sent', test: (r) => r.status === 'NotSent' },
    { label: 'Paid', test: (r) => r.status === 'Paid' },
    { label: 'Written off', test: (r) => r.status === 'WrittenOff' },
    { label: 'Sales receipts', test: (r) => r.isReceipt },
  ],
  CreditMemo: [
    { label: 'All', test: () => true },
    { label: 'With credit left', test: (r) => r.balance > 0 },
  ],
}

const add = (rows: Row[]) => formatMoney(rows.reduce((sum, r) => sum + toCents(r.balance), 0) / 100)

export function SalesList({ kind }: { kind: SaleKind }) {
  const k = saleKinds[kind]
  const invoice = kind === 'Invoice'
  const sales = useQuery(salesQuery(kind))
  const reminders = useQuery({ ...remindersQuery, enabled: invoice })
  const [filter, setFilter] = useState(0)
  const [text, setText] = useState('')

  const columns = useMemo<ColumnDef<Row>[]>(() => [
    { accessorKey: 'number', header: 'Number', cell: ({ row: { original: r } }) => <><Link to={k.view} params={{ id: String(r.id) }} className="font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300">{r.number}</Link>{r.isReceipt && <span className="ml-2 text-xs text-slate-600 dark:text-slate-400">Sales receipt</span>}</> },
    { accessorKey: 'date', header: 'Date', cell: ({ row: { original: r } }) => formatDate(r.date) },
    { accessorKey: 'customerName', header: 'Customer' },
    ...(invoice ? [{ accessorKey: 'dueDate', header: 'Due', cell: ({ row: { original: r } }) => (r.isReceipt ? '' : formatDate(r.dueDate)) } satisfies ColumnDef<Row>] : []),
    { accessorKey: 'total', header: 'Total', meta: { right: true }, cell: ({ row: { original: r } }) => formatMoney(r.total) },
    { accessorKey: 'balance', header: invoice ? 'Still owed' : 'Credit left', meta: { right: true }, cell: ({ row: { original: r } }) => formatMoney(r.balance) },
    { accessorKey: 'status', header: 'Status', cell: ({ row: { original: r } }) => <StatusBadge status={r.status} /> },
  ], [invoice, k.view])

  const all = useMemo(() => sales.data ?? [], [sales.data])
  const q = text.trim().toLowerCase()
  const rows = useMemo(() => all.filter((r) => filters[kind][filter].test(r) && `${r.number} ${r.customerName} ${r.poNumber} ${r.ownWords}`.toLowerCase().includes(q)), [all, kind, filter, q])
  const create = <>{invoice && <Link to="/sales-receipts/new"><Button>New sales receipt</Button></Link>}<Link to={k.create}><Button variant="primary">New {k.name}</Button></Link></>

  return (
    <>
      <PageHeader title={invoice ? 'Invoices' : 'Credit memos'} term={k.title} help={invoice ? pageHelp.invoices : pageHelp.creditMemos} actions={create}
        plain={invoice ? 'Bills you send to customers.' : 'Money you take off what a customer owes.'} />
      <ErrorNote error={sales.error} />
      {sales.isPending ? <Loading /> : all.length === 0 && !sales.isError ? (
        <EmptyState title={`No ${invoice ? 'invoices' : 'credit memos'} yet`} action={create}>
          {invoice
            ? 'Choose a customer, list what you did, and Smart Ledger works out the total and makes a PDF with your logo.'
            : 'Use one when you overcharged, gave a discount after billing, or cancelled work.  Then apply it to an invoice to lower what the customer owes.'}
        </EmptyState>
      ) : all.length > 0 && <>
        {invoice && (
          <div className="grid gap-3 sm:grid-cols-2">
            <div className="card"><p className="text-sm text-slate-600 dark:text-slate-400">Customers owe you</p><p className="text-2xl font-semibold tabular-nums">{add(all)}</p></div>
            <div className="card"><p className="text-sm text-slate-600 dark:text-slate-400">Of that, overdue</p><p className="text-2xl font-semibold tabular-nums">{add(all.filter((r) => r.status === 'Overdue'))}</p></div>
          </div>
        )}
        {!!reminders.data?.length && <p className="card text-sm">{reminders.data.length === 1 ? 'One late-payment reminder is' : `${reminders.data.length} late-payment reminders are`} ready.  <Link to="/reminders" className="font-semibold underline">Read and send</Link></p>}
        <div className="flex flex-wrap items-center gap-3">
          <div role="group" aria-label="Show" className="flex flex-wrap gap-1">
            {filters[kind].map((f, i) => (
              <Button key={f.label} variant={i === filter ? 'primary' : 'secondary'} aria-pressed={i === filter} onClick={() => setFilter(i)}>{f.label}</Button>
            ))}
          </div>
          <input className="input max-w-60" type="search" aria-label="Find by number or customer" placeholder={invoice ? 'Number, customer, or PO' : 'Number or customer'} value={text} onChange={(e) => setText(e.target.value)} />
        </div>
        {rows.length === 0 ? <p className="text-sm text-slate-600 dark:text-slate-400">Nothing matches.</p> : <DataTable data={rows} columns={columns} label={invoice ? 'Invoices' : 'Credit memos'} />}
      </>}
    </>
  )
}
