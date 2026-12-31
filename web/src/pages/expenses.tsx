import { useMemo, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useBlocker, useNavigate } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { Paperclip, Trash2 } from 'lucide-react'
import { api, unwrap, type Schemas } from '../api/client'
import { Files } from '../components/files'
import { PageHeader } from '../components/help'
import { useClosedPeriod } from '../components/override'
import { billInput, CategorySelect, CostFields, type BillChoice } from '../components/pickers'
import { EffectPreview } from '../components/preview'
import { DataTable } from '../components/table'
import { Button, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { VoidDialog } from '../components/void'
import { formatDate, formatMoney, parseNumber, toCents, today } from '../format'
import { pageHelp } from '../help/pages'
import { projectsQuery, type Project } from '../projects'
import { accountsQuery, customersQuery } from '../queries'
import { receiptsQuery } from './receipts'
import { expenseQuery, expensesQuery, isPaidFrom, vendorsQuery } from '../spending'
import { VendorForm } from './vendors'

type Row = Schemas['ExpenseSummary']
const columns: ColumnDef<Row>[] = [
  { accessorKey: 'date', header: 'Date', cell: ({ row: { original: r } }) => <Link to="/expenses/$id" params={{ id: String(r.id) }} className="font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300">{formatDate(r.date)}</Link> },
  { id: 'vendor', header: 'Paid to', accessorFn: (r) => r.vendorName || r.memo },
  { accessorKey: 'category', header: 'Category' },
  { accessorKey: 'accountName', header: 'Paid from' },
  { id: 'files', header: '', enableSorting: false, cell: ({ row: { original: r } }) => (r.files > 0 ? <Paperclip size={14} aria-label="Has a receipt" /> : null) },
  { id: 'total', header: 'Amount', accessorFn: (r) => (r.isRefund ? -r.total : r.total), meta: { right: true }, cell: ({ row: { original: r } }) => <span className={r.isVoid ? 'line-through' : ''}>{formatMoney(r.isRefund ? -r.total : r.total)}</span> },
  { id: 'note', header: '', accessorFn: (r) => (r.isVoid ? 'Void' : r.isRefund ? 'Refund' : '') },
]

export function Expenses() {
  const expenses = useQuery(expensesQuery)
  const [text, setText] = useState('')
  const q = text.trim().toLowerCase()
  const rows = useMemo(() => (expenses.data ?? []).filter((r) => `${r.vendorName} ${r.memo} ${r.category} ${r.accountName} ${r.reference} ${r.total.toFixed(2)}`.toLowerCase().includes(q)), [expenses.data, q])
  const create = <Link to="/expenses/new"><Button variant="primary">New expense</Button></Link>
  return (
    <>
      <PageHeader title="Expenses" term="Expense" plain="Money you've spent." help={pageHelp.expenses} actions={create} />
      <ErrorNote error={expenses.error} />
      {expenses.isPending ? <Loading /> : expenses.data?.length === 0
        ? <EmptyState title="No expenses yet" action={create}>Record what you spend, from the bank or on a credit card, and sort it into categories.  That's what your profit and your tax return are built from.</EmptyState>
        : expenses.data && <>
          <input className="input max-w-72" type="search" aria-label="Find expenses" placeholder="Vendor, category, or amount" value={text} onChange={(e) => setText(e.target.value)} />
          {rows.length === 0 ? <p className="text-sm text-slate-600 dark:text-slate-400">Nothing matches.</p> : <DataTable data={rows} columns={columns} label="Expenses" />}
        </>}
    </>
  )
}

export function ExpenseEditor({ id }: { id?: number }) {
  // Coming from a receipt that has no charge yet.  It's attached once you save.
  const [receiptId] = useState(() => (id === undefined ? Number(new URLSearchParams(window.location.search).get('receipt')) : 0))
  const receipts = useQuery({ ...receiptsQuery, enabled: receiptId > 0 })
  const expense = useQuery({ ...expenseQuery(id ?? 0), enabled: id !== undefined })
  const accounts = useQuery(accountsQuery)
  const vendors = useQuery(vendorsQuery)
  const recent = useQuery(expensesQuery)
  const projects = useQuery(projectsQuery)
  const customers = useQuery(customersQuery)
  const error = expense.error ?? accounts.error ?? vendors.error ?? recent.error ?? projects.error ?? customers.error ?? receipts.error
  if (error) return <ErrorNote error={error} />
  if (!accounts.data || !vendors.data || !recent.data || !projects.data || !customers.data || (id !== undefined && !expense.data) || (receiptId > 0 && !receipts.data)) return <Loading />
  return <Form expense={expense.data} accounts={accounts.data} vendors={vendors.data} recent={recent.data} projects={projects.data} customers={customers.data} receipt={receipts.data?.find((r) => r.id === receiptId)} />
}

interface Line { key: number; accountId: number; description: string; amount: string; projectId: number; bill: BillChoice | null; invoice?: string }
let nextKey = 0

// A link can fill in the start of a new expense, such as a payment for payroll taxes.
const given = (name: string) => new URLSearchParams(window.location.search).get(name) ?? ''

function Form({ expense, accounts, vendors, recent, projects, customers, receipt }: { receipt?: Schemas['ReceiptInfo']; expense?: Schemas['ExpenseInfo']; accounts: Schemas['AccountInfo'][]; vendors: Schemas['VendorInfo'][]; recent: Row[]; projects: Project[]; customers: Schemas['CustomerInfo'][] }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const closed = useClosedPeriod()
  const places = accounts.filter((a) => isPaidFrom(a) && (a.isActive || a.id === expense?.accountId))
  const [form, setForm] = useState({
    date: expense?.date ?? receipt?.date ?? today(), vendorId: expense?.vendorId ?? 0, accountId: expense?.accountId ?? places[0]?.id ?? 0, isRefund: expense?.isRefund ?? false, reference: expense?.reference ?? '', memo: expense?.memo ?? given('memo'),
  })
  const [lines, setLines] = useState<Line[]>(() => expense ? expense.lines.map((l) => ({ key: ++nextKey, accountId: l.accountId, description: l.description, amount: l.amount.toFixed(2), projectId: l.projectId ?? 0, bill: l.bill && { id: l.bill.id, customerId: l.bill.customerId, markup: l.bill.markupPercent ? String(l.bill.markupPercent) : '' }, invoice: l.bill?.invoiceNumber || undefined })) : [{ key: ++nextKey, accountId: Number(given('category')), description: '', amount: receipt?.total?.toFixed(2) ?? (Number(given('amount')) ? Number(given('amount')).toFixed(2) : ''), projectId: 0, bill: null }])
  const [adding, setAdding] = useState(false)
  const dirty = useRef(false)
  useBlocker({ shouldBlockFn: () => dirty.current && !window.confirm('Leave without saving this expense?'), enableBeforeUnload: () => dirty.current })

  const used = lines.filter((l) => l.accountId || l.description.trim() || l.amount.trim())
  const total = used.reduce((n, l) => n + toCents(parseNumber(l.amount)), 0)
  const body = (overrideReason: string | null): Schemas['ExpenseInput'] => ({
    ...form, vendorId: form.vendorId || null, lines: used.map((l) => ({ accountId: l.accountId, description: l.description, amount: parseNumber(l.amount), projectId: l.projectId || null, bill: billInput(form.isRefund ? null : l.bill) })), version: expense?.version ?? 0, overrideReason,
  })
  const check = () => {
    if (used.length === 0) throw new Error('Enter what the money was for, and how much.')
    if (used.some((l) => !l.accountId)) throw new Error('Choose a category for every line.')
    if (Number.isNaN(total)) throw new Error("An amount is blank or isn't a number.  Use digits, such as 42.50.")
  }
  const preview = useMutation({ mutationFn: async () => { check(); return unwrap(api.POST('/api/expenses/preview', { body: body(null) })) } })
  const save = useMutation({
    mutationFn: async () => {
      check()
      let saved: Schemas['ExpenseInfo']
      await closed.run(async (reason) => {
        saved = await unwrap(expense ? api.PUT('/api/expenses/{id}', { params: { path: { id: expense.id } }, body: body(reason) }) : api.POST('/api/expenses', { body: body(reason) }))
        // Saved either way.  If this part fails, the receipt is still waiting on its page.
        if (receipt) await unwrap(api.POST('/api/receipts/{id}/attach', { params: { path: { id: receipt.id } }, body: { expenseId: saved.id } })).catch(() => {})
      }, () => { dirty.current = false; void client.invalidateQueries(); void navigate({ to: '/expenses/$id', params: { id: String(saved.id) } }) })
    },
  })
  const touched = () => { dirty.current = true; preview.reset(); save.reset() }
  const change = (patch: Partial<typeof form>) => { touched(); setForm({ ...form, ...patch }) }
  const line = (key: number, patch: Partial<Line>) => { touched(); setLines(lines.map((l) => (l.key === key ? { ...l, ...patch } : l))) }
  const pickVendor = (vendorId: number, accountId?: number | null) => {
    change({ vendorId })
    const usual = accountId ?? vendors.find((v) => v.id === vendorId)?.accountId
    // Only fill in a category that is still blank.
    if (usual && lines.length === 1 && !lines[0].accountId) setLines([{ ...lines[0], accountId: usual }])
  }
  // A likely mistake: the same purchase entered twice.
  const twin = recent.find((r) => r.id !== expense?.id && !r.isVoid && r.date === form.date && toCents(r.total) === total && total !== 0 && r.isRefund === form.isRefund && (r.vendorId ?? 0) === form.vendorId)

  return (
    <>
      <PageHeader title={expense ? 'Edit expense' : 'New expense'} plain="Who you paid, from where, and what for." help={pageHelp.expenses} />
      {receipt && <p className="rounded-md bg-emerald-50 px-4 py-3 text-sm dark:bg-emerald-950/40">Filled in from <a className="font-medium underline underline-offset-2" href={`/api/receipts/${receipt.id}/file`} target="_blank" rel="noreferrer">{receipt.name}</a>, which will be attached when you save.  Check the amount and date against it.</p>}
      <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <section className="card grid gap-4 sm:grid-cols-2" aria-label="Details">
          <div className="flex items-end gap-2">
            <div className="grow"><Field label={form.isRefund ? 'Refund from' : 'Paid to'}>{(id) => (
              <select id={id} className="input" value={form.vendorId} onChange={(e) => pickVendor(Number(e.target.value))}>
                <option value={0}>No vendor</option>
                {vendors.filter((v) => v.isActive || v.id === form.vendorId).map((v) => <option key={v.id} value={v.id}>{v.name}</option>)}
              </select>
            )}</Field></div>
            <Button onClick={() => setAdding(true)}>Add</Button>
          </div>
          <Field label={form.isRefund ? 'Money went to' : 'Paid from'}>{(id) => <select id={id} className="input" required value={form.accountId} onChange={(e) => change({ accountId: Number(e.target.value) })}>{places.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</select>}</Field>
          <Field label="Date">{(id) => <input id={id} className="input" type="date" required value={form.date} onChange={(e) => change({ date: e.target.value })} />}</Field>
          <Field label="Check number or reference (optional)">{(id) => <input id={id} className="input" maxLength={40} value={form.reference} onChange={(e) => change({ reference: e.target.value })} />}</Field>
          <Field label="Note (optional)">{(id) => <input id={id} className="input" value={form.memo} onChange={(e) => change({ memo: e.target.value })} />}</Field>
          <label className="flex items-center gap-2 self-end py-2 text-sm"><input type="checkbox" checked={form.isRefund} onChange={(e) => change({ isRefund: e.target.checked })} /> This is a refund: money came back to me</label>
        </section>
        <section className="card space-y-3" aria-label="Lines">
          <h2 className="font-semibold">What was it for?</h2>
          {lines.map((l, i) => (
            <fieldset key={l.key} className="grid gap-2 sm:grid-cols-[1fr_1fr_8rem_2.5rem] sm:items-end">
              <legend className="sr-only">Line {i + 1}</legend>
              <label className="text-xs font-medium">Category<CategorySelect className="input mt-1" accounts={accounts} value={l.accountId} onChange={(accountId) => line(l.key, { accountId })} /></label>
              <label className="text-xs font-medium">Description (optional)<input className="input mt-1" value={l.description} onChange={(e) => line(l.key, { description: e.target.value })} /></label>
              <label className="text-xs font-medium">Amount<input className="input mt-1 text-right" inputMode="decimal" value={l.amount} onChange={(e) => line(l.key, { amount: e.target.value })} /></label>
              <Button variant="ghost" aria-label={`Remove line ${i + 1}`} disabled={lines.length === 1} onClick={() => { touched(); setLines(lines.filter((x) => x.key !== l.key)) }}><Trash2 size={15} /></Button>
              <div className="sm:col-span-4"><CostFields value={l} onChange={({ projectId, bill }) => line(l.key, { projectId, bill })} projects={projects} customers={customers} cents={toCents(parseNumber(l.amount))} invoice={l.invoice} /></div>
            </fieldset>
          ))}
          <div className="flex flex-wrap items-center justify-between gap-3">
            <Button onClick={() => { touched(); setLines([...lines, { key: ++nextKey, accountId: 0, description: '', amount: '', projectId: 0, bill: null }]) }}>Split into another category</Button>
            <p className="text-base font-semibold" aria-live="polite">Total <span className="ml-3 tabular-nums">{Number.isNaN(total) || used.length === 0 ? '—' : formatMoney(total / 100)}</span></p>
          </div>
        </section>
        {twin && <p role="status" className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-sm text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">You already have an expense for this amount on this date.  <Link className="font-semibold underline" to="/expenses/$id" params={{ id: String(twin.id) }}>Check it</Link> before saving another.</p>}
        {preview.data && <EffectPreview lines={preview.data} />}
        <ErrorNote error={preview.error ?? save.error} />
        <div className="flex flex-wrap justify-end gap-2">
          <Button className="mr-auto" disabled={preview.isPending} onClick={() => preview.mutate()}>What will this do?</Button>
          <Button onClick={() => void navigate(expense ? { to: '/expenses/$id', params: { id: String(expense.id) } } : { to: '/expenses' })}>Cancel</Button>
          <Button type="submit" variant="primary" disabled={save.isPending}>Save expense</Button>
        </div>
      </form>
      {adding && <VendorForm vendor={null} onClose={() => setAdding(false)} onSaved={(v) => pickVendor(v.id, v.accountId)} />}
      {closed.dialog}
    </>
  )
}

export function ExpenseView({ id }: { id: number }) {
  const expense = useQuery(expenseQuery(id))
  const navigate = useNavigate()
  const [voiding, setVoiding] = useState(false)
  if (expense.isPending) return <Loading />
  if (expense.isError) return <><ErrorNote error={expense.error} /><Link to="/expenses" className="underline">Back to the list</Link></>
  const e = expense.data
  return (
    <>
      <Link to="/expenses" className="text-sm underline underline-offset-2">All expenses</Link>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold">{e.isRefund ? 'Refund' : 'Expense'}{e.vendorName && ` ${e.isRefund ? 'from' : 'to'} ${e.vendorName}`}</h1>
        {!e.isVoid && <div className="ml-auto flex flex-wrap gap-2">{!e.isRefund && <a href={`/recurring-expenses/new?expense=${id}`} onClick={(event) => { event.preventDefault(); void navigate({ href: `/recurring-expenses/new?expense=${id}` }) }}><Button>Repeat this</Button></a>}<Button onClick={() => setVoiding(true)}>Void</Button><Link to="/expenses/$id/edit" params={{ id: String(id) }}><Button>Edit</Button></Link></div>}
      </header>
      {e.isVoid && <p className="card text-sm">This expense is void.  It stays on file but no longer counts.</p>}
      <section className={`card space-y-3 text-sm ${e.isVoid ? 'opacity-60' : ''}`}>
        <p className="text-3xl font-semibold tabular-nums">{formatMoney(e.total)}</p>
        <p>{formatDate(e.date)}, {e.isRefund ? 'to' : 'from'} {e.accountName}{e.reference && `, reference ${e.reference}`}</p>
        {e.memo && <p>{e.memo}</p>}
        <ul className="divide-y divide-slate-100 dark:divide-slate-800">{e.lines.map((l, i) => (
          <li key={i} className="flex flex-wrap gap-3 py-1"><span>{l.accountName}</span><span className="text-slate-600 dark:text-slate-400">{l.description}</span>{l.projectId && <Link className="underline underline-offset-2" to="/projects/$id" params={{ id: String(l.projectId) }}>{l.projectName}</Link>}{l.bill && <span className="text-slate-600 dark:text-slate-400">{l.bill.invoiceId !== null ? <>Billed to {l.bill.customerName} on <Link className="underline underline-offset-2" to="/invoices/$id" params={{ id: String(l.bill.invoiceId) }}>invoice {l.bill.invoiceNumber}</Link></> : `${formatMoney(l.bill.amount)} to bill to ${l.bill.customerName}`}</span>}<span className="ml-auto tabular-nums">{formatMoney(l.amount)}</span></li>
        ))}</ul>
      </section>
      <Files id={id} />
      {voiding && <VoidDialog what="expense" onClose={() => setVoiding(false)} run={(overrideReason) => unwrap(api.POST('/api/expenses/{id}/void', { params: { path: { id } }, body: { version: e.version, overrideReason } }))} />}
    </>
  )
}
