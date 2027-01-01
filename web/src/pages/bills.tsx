import { useMemo, useRef, useState } from 'react'
import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useBlocker, useNavigate } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { Trash2 } from 'lucide-react'
import { api, unwrap, type Schemas } from '../api/client'
import { Files } from '../components/files'
import { PageHeader } from '../components/help'
import { useClosedPeriod } from '../components/override'
import { BilledTo, billInput, CategorySelect, CostFields, type BillChoice } from '../components/pickers'
import { EffectPreview } from '../components/preview'
import { Pill } from '../components/status'
import { DataTable } from '../components/table'
import { TagName } from '../components/tags'
import { Button, Dialog, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { VoidDialog } from '../components/void'
import { addDays, formatDate, formatMoney, parseNumber, toCents, today } from '../format'
import { pageHelp } from '../help/pages'
import { projectsQuery, type Project } from '../projects'
import { accountsQuery, customersQuery } from '../queries'
import { isPaidFrom, vendorsQuery } from '../spending'
import { VendorForm } from './vendors'

type Bill = Schemas['VendorBillSummary']
type Accounts = Schemas['AccountInfo'][]
const muted = 'text-slate-600 dark:text-slate-400'
const strong = 'font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300'
export const billsQuery = queryOptions({ queryKey: ['bills'], queryFn: () => unwrap(api.GET('/api/bills')) })
const billQuery = (id: number) => queryOptions({ queryKey: ['bills', id], queryFn: () => unwrap(api.GET('/api/bills/{id}', { params: { path: { id } } })) })
const paymentQuery = (id: number) => queryOptions({ queryKey: ['bill-payments', id], queryFn: () => unwrap(api.GET('/api/bill-payments/{id}', { params: { path: { id } } })) })
const nameOf = (b: Bill) => `${b.isCredit ? 'Credit' : 'Bill'} ${b.number}`.trim()
const daysUntil = (date: string) => Math.round((Date.parse(date) - Date.parse(today())) / 86_400_000)

function State({ bill: b }: { bill: Bill }) {
  if (b.isVoid) return <Pill tone="neutral">Void</Pill>
  if (b.isCredit) return b.left === 0 ? <Pill tone="good">Used</Pill> : <Pill tone="info">Credit to use</Pill>
  if (b.left === 0) return <Pill tone="good">Paid</Pill>
  const days = daysUntil(b.dueDate)
  return days < 0 ? <Pill tone="alert">Overdue</Pill> : <Pill tone={days <= 7 ? 'info' : 'neutral'}>{days === 0 ? 'Due today' : days === 1 ? 'Due tomorrow' : `Due in ${days} days`}</Pill>
}

const columns: ColumnDef<Bill>[] = [
  { accessorKey: 'vendorName', header: 'Vendor', cell: ({ row: { original: b } }) => <Link to="/bills/$id" params={{ id: String(b.id) }} className={strong}>{b.vendorName}</Link> },
  { id: 'name', header: 'Bill', accessorFn: nameOf },
  { accessorKey: 'dueDate', header: 'Due', cell: ({ row: { original: b } }) => (b.isCredit ? '' : formatDate(b.dueDate)) },
  { id: 'state', header: 'Status', enableSorting: false, cell: ({ row: { original: b } }) => <State bill={b} /> },
  { accessorKey: 'total', header: 'Total', meta: { right: true }, cell: ({ row: { original: b } }) => formatMoney(b.isCredit ? -b.total : b.total) },
  { accessorKey: 'left', header: 'Left', meta: { right: true }, cell: ({ row: { original: b } }) => formatMoney(b.isCredit ? -b.left : b.left) },
  { id: 'pay', header: '', enableSorting: false, cell: ({ row: { original: b } }) => !b.isCredit && b.left > 0 && <Link to="/bills/$id/pay" params={{ id: String(b.id) }}><Button aria-label={`Pay ${b.vendorName} ${nameOf(b)}`}>Pay</Button></Link> },
]

export function Bills() {
  const bills = useQuery(billsQuery)
  const [all, setAll] = useState(false)
  const open = useMemo(() => (bills.data ?? []).filter((b) => b.left > 0).sort((a, b) => Number(a.isCredit) - Number(b.isCredit) || a.dueDate.localeCompare(b.dueDate)), [bills.data])
  const create = <Link to="/bills/new"><Button variant="primary">New bill</Button></Link>
  const owed = open.filter((b) => !b.isCredit)
  const sum = (rows: Bill[]) => formatMoney(rows.reduce((n, b) => n + toCents(b.left), 0) / 100)
  return (
    <>
      <PageHeader title="Bills" term="Accounts Payable" plain="What you owe vendors, and when it's due." help={pageHelp.bills} actions={<><Link to="/bills/credit"><Button>Vendor credit</Button></Link>{create}</>} />
      <ErrorNote error={bills.error} />
      {bills.isPending ? <Loading /> : bills.data?.length === 0
        ? <EmptyState title="No bills yet" action={create}>Enter a bill when it arrives, and pay it when it's due.  If you pay for something right away, or by card, you don't need a bill.  Record it as an expense.</EmptyState>
        : bills.data && <>
          <div className="flex flex-wrap items-center gap-3 text-sm">
            <div role="group" aria-label="Show" className="flex gap-2">{([[false, `Unpaid (${open.length})`], [true, 'All']] as const).map(([key, label]) => <Button key={label} variant={all === key ? 'primary' : 'secondary'} aria-pressed={all === key} onClick={() => setAll(key)}>{label}</Button>)}</div>
            <p>You owe <b>{sum(owed)}</b>{owed.some((b) => daysUntil(b.dueDate) < 0) && <>, and <b>{sum(owed.filter((b) => daysUntil(b.dueDate) < 0))}</b> of it is overdue</>}.</p>
          </div>
          {!all && open.length === 0 ? <p className="card text-sm">Everything is paid.</p> : <DataTable key={String(all)} data={all ? bills.data : open} columns={columns} label="Bills" />}
        </>}
    </>
  )
}

interface Line { key: number; accountId: number; description: string; amount: string; projectId: number; tagId: number; bill: BillChoice | null; invoice?: string }
let nextKey = 0

export function BillEditor({ id, isCredit = false }: { id?: number; isCredit?: boolean }) {
  const bill = useQuery({ ...billQuery(id ?? 0), enabled: id !== undefined })
  const accounts = useQuery(accountsQuery)
  const vendors = useQuery(vendorsQuery)
  const projects = useQuery(projectsQuery)
  const customers = useQuery(customersQuery)
  const error = bill.error ?? accounts.error ?? vendors.error ?? projects.error ?? customers.error
  if (error) return <ErrorNote error={error} />
  if (!accounts.data || !vendors.data || !projects.data || !customers.data || (id !== undefined && !bill.data)) return <Loading />
  return <BillForm bill={bill.data} isCredit={bill.data?.summary.isCredit ?? isCredit} accounts={accounts.data} vendors={vendors.data} projects={projects.data} customers={customers.data} />
}

function BillForm({ bill, isCredit, accounts, vendors, projects, customers }: { bill?: Schemas['VendorBillInfo']; isCredit: boolean; accounts: Accounts; vendors: Schemas['VendorInfo'][]; projects: Project[]; customers: Schemas['CustomerInfo'][] }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const closed = useClosedPeriod()
  const what = isCredit ? 'credit' : 'bill'
  const old = bill?.summary
  const [form, setForm] = useState({ vendorId: old?.vendorId ?? 0, number: old?.number ?? '', date: old?.date ?? today(), dueDate: old?.dueDate ?? addDays(today(), 30), memo: old?.memo ?? '' })
  const [lines, setLines] = useState<Line[]>(() => bill?.lines.map((l) => ({ key: ++nextKey, accountId: l.accountId, description: l.description, amount: l.amount.toFixed(2), projectId: l.projectId ?? 0, tagId: l.tagId ?? 0, bill: l.bill && { id: l.bill.id, customerId: l.bill.customerId, markup: l.bill.markupPercent ? String(l.bill.markupPercent) : '' }, invoice: l.bill?.invoiceNumber || undefined })) ?? [{ key: ++nextKey, accountId: 0, description: '', amount: '', projectId: 0, tagId: 0, bill: null }])
  const [adding, setAdding] = useState(false)
  const dirty = useRef(false)
  useBlocker({ shouldBlockFn: () => dirty.current && !window.confirm(`Leave without saving this ${what}?`), enableBeforeUnload: () => dirty.current })

  const used = lines.filter((l) => l.accountId || l.description.trim() || l.amount.trim())
  const total = used.reduce((n, l) => n + toCents(parseNumber(l.amount)), 0)
  const body = (overrideReason: string | null): Schemas['VendorBillInput'] => ({ ...form, isCredit, dueDate: isCredit ? form.date : form.dueDate, lines: used.map((l) => ({ accountId: l.accountId, description: l.description, amount: parseNumber(l.amount), projectId: l.projectId || null, tagId: l.tagId || null, bill: billInput(isCredit ? null : l.bill) })), version: bill?.version ?? 0, overrideReason })
  const check = () => {
    if (!form.vendorId) throw new Error('Choose the vendor.')
    if (used.length === 0) throw new Error(`Enter what the ${what} was for, and how much.`)
    if (used.some((l) => !l.accountId)) throw new Error('Choose a category for every line.')
    if (Number.isNaN(total)) throw new Error("An amount is blank or isn't a number.  Use digits, such as 42.50.")
  }
  const preview = useMutation({ mutationFn: async () => { check(); return unwrap(api.POST('/api/bills/preview', { params: { query: { id: old?.id } }, body: body(null) })) } })
  const save = useMutation({
    mutationFn: async () => {
      check()
      let saved: Schemas['VendorBillInfo']
      await closed.run(async (reason) => { saved = await unwrap(old ? api.PUT('/api/bills/{id}', { params: { path: { id: old.id } }, body: body(reason) }) : api.POST('/api/bills', { body: body(reason) })) },
        () => { dirty.current = false; void client.invalidateQueries(); void navigate({ to: '/bills/$id', params: { id: String(saved.summary.id) } }) })
    },
  })
  const touched = () => { dirty.current = true; preview.reset(); save.reset() }
  const change = (patch: Partial<typeof form>) => { touched(); setForm({ ...form, ...patch }) }
  const line = (key: number, patch: Partial<Line>) => { touched(); setLines(lines.map((l) => (l.key === key ? { ...l, ...patch } : l))) }
  const pickVendor = (vendorId: number, accountId?: number | null) => {
    change({ vendorId })
    const usual = accountId ?? vendors.find((v) => v.id === vendorId)?.accountId
    if (usual && lines.length === 1 && !lines[0].accountId) setLines([{ ...lines[0], accountId: usual }])
  }
  // Keeps the same number of days when the bill's date moves.
  const move = (date: string) => change({ date, ...(date && form.date && !old ? { dueDate: addDays(date, Math.max(0, Math.round((Date.parse(form.dueDate) - Date.parse(form.date)) / 86_400_000))) } : {}) })
  const choices = accounts.filter((a) => a.type !== 'AccountsPayable')
  return (
    <>
      <PageHeader title={`${old ? 'Edit' : 'New'} ${isCredit ? 'vendor credit' : 'bill'}`} term={isCredit ? 'Vendor credit' : undefined} plain={isCredit ? 'Something a vendor took off what you owe them.' : 'Something to pay later.'} help={pageHelp.bills} />
      {isCredit && !old && <p className="card p-4 text-sm">If the vendor sent the money back instead, record an <Link to="/expenses/new" className="underline">expense</Link> and tick "This is a refund."</p>}
      <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <section className="card grid gap-4 sm:grid-cols-2" aria-label="Details">
          <div className="flex items-end gap-2">
            <div className="grow"><Field label="Vendor">{(f) => <select id={f} className="input" value={form.vendorId} onChange={(e) => pickVendor(Number(e.target.value))}><option value={0}>Choose a vendor</option>{vendors.filter((v) => v.isActive || v.id === form.vendorId).map((v) => <option key={v.id} value={v.id}>{v.name}</option>)}</select>}</Field></div>
            <Button onClick={() => setAdding(true)}>Add</Button>
          </div>
          <Field label={`${isCredit ? 'Credit' : 'Bill'} number (optional)`} hint="From the vendor.  It keeps you from entering the same one twice.">{(f) => <input id={f} className="input" maxLength={40} value={form.number} onChange={(e) => change({ number: e.target.value })} />}</Field>
          <Field label={`${isCredit ? 'Credit' : 'Bill'} date`}>{(f) => <input id={f} className="input" type="date" required value={form.date} onChange={(e) => move(e.target.value)} />}</Field>
          {!isCredit && <Field label="Due date">{(f) => <input id={f} className="input" type="date" required value={form.dueDate} onChange={(e) => change({ dueDate: e.target.value })} />}</Field>}
          <Field label="Note (optional)">{(f) => <input id={f} className="input" value={form.memo} onChange={(e) => change({ memo: e.target.value })} />}</Field>
        </section>
        <section className="card space-y-3" aria-label="Lines">
          <h2 className="font-semibold">What was it for?</h2>
          {lines.map((l, i) => (
            <fieldset key={l.key} className="grid gap-2 sm:grid-cols-[1fr_1fr_8rem_2.5rem] sm:items-end">
              <legend className="sr-only">Line {i + 1}</legend>
              <label className="text-xs font-medium">Category<CategorySelect className="input mt-1" accounts={choices} value={l.accountId} onChange={(accountId) => line(l.key, { accountId })} /></label>
              <label className="text-xs font-medium">Description (optional)<input className="input mt-1" value={l.description} onChange={(e) => line(l.key, { description: e.target.value })} /></label>
              <label className="text-xs font-medium">Amount<input className="input mt-1 text-right" inputMode="decimal" value={l.amount} onChange={(e) => line(l.key, { amount: e.target.value })} /></label>
              <Button variant="ghost" aria-label={`Remove line ${i + 1}`} disabled={lines.length === 1} onClick={() => { touched(); setLines(lines.filter((x) => x.key !== l.key)) }}><Trash2 size={15} /></Button>
              <div className="sm:col-span-4"><CostFields value={l} onChange={({ projectId, tagId, bill: choice }) => line(l.key, { projectId, tagId, bill: choice })} projects={projects} customers={customers} cents={toCents(parseNumber(l.amount))} invoice={l.invoice} canBill={!isCredit} /></div>
            </fieldset>
          ))}
          <div className="flex flex-wrap items-center justify-between gap-3">
            <Button onClick={() => { touched(); setLines([...lines, { key: ++nextKey, accountId: 0, description: '', amount: '', projectId: 0, tagId: 0, bill: null }]) }}>Split into another category</Button>
            <p className="text-base font-semibold" aria-live="polite">Total <span className="ml-3 tabular-nums">{Number.isNaN(total) || used.length === 0 ? '—' : formatMoney(total / 100)}</span></p>
          </div>
        </section>
        {preview.data && <EffectPreview lines={preview.data} />}
        <ErrorNote error={preview.error ?? save.error} />
        <div className="flex flex-wrap justify-end gap-2">
          <Button className="mr-auto" disabled={preview.isPending} onClick={() => preview.mutate()}>What will this do?</Button>
          <Button onClick={() => void navigate(old ? { to: '/bills/$id', params: { id: String(old.id) } } : { to: '/bills' })}>Cancel</Button>
          <Button type="submit" variant="primary" disabled={save.isPending}>Save {what}</Button>
        </div>
      </form>
      {adding && <VendorForm vendor={null} onClose={() => setAdding(false)} onSaved={(v) => pickVendor(v.id, v.accountId)} />}
      {closed.dialog}
    </>
  )
}

export function BillView({ id }: { id: number }) {
  const bill = useQuery(billQuery(id))
  const all = useQuery(billsQuery)
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const [voiding, setVoiding] = useState(false)
  const [using, setUsing] = useState(false)
  const remove = useMutation({ mutationFn: (use: number) => closed.run((overrideReason) => unwrap(api.POST('/api/bills/uses/{id}/remove', { params: { path: { id: use } }, body: { overrideReason } })), () => client.invalidateQueries()) })
  if (bill.isPending) return <Loading />
  if (bill.isError) return <><ErrorNote error={bill.error} /><Link to="/bills" className="underline">All bills</Link></>
  const { summary: b, lines, uses, version } = bill.data
  const credits = b.isCredit || b.isVoid || b.left === 0 ? [] : (all.data ?? []).filter((c) => c.isCredit && c.vendorId === b.vendorId && c.left > 0)
  return (
    <>
      <Link to="/bills" className="text-sm underline underline-offset-2">All bills</Link>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold wrap-anywhere">{nameOf(b)} from {b.vendorName}</h1><State bill={b} />
        {!b.isVoid && <div className="ml-auto flex flex-wrap gap-2"><Button onClick={() => setVoiding(true)}>Void</Button><Link to="/bills/$id/edit" params={{ id: String(id) }}><Button>Edit</Button></Link>{!b.isCredit && b.left > 0 && <Link to="/bills/$id/pay" params={{ id: String(id) }}><Button variant="primary">Pay this bill</Button></Link>}</div>}
      </header>
      {b.isVoid && <p className="card text-sm">This {b.isCredit ? 'credit' : 'bill'} is void.  It stays on file but no longer counts.</p>}
      {credits.length > 0 && <p className="card flex flex-wrap items-center gap-3 p-4 text-sm">You have {formatMoney(credits.reduce((n, c) => n + toCents(c.left), 0) / 100)} of credit from {b.vendorName}.<Button className="ml-auto" onClick={() => setUsing(true)}>Use credit</Button></p>}
      <section className={`card space-y-3 text-sm ${b.isVoid ? 'opacity-60' : ''}`}>
        <p className="text-3xl font-semibold tabular-nums">{formatMoney(b.total)}</p>
        <p>{b.isCredit ? formatDate(b.date) : `Dated ${formatDate(b.date)}, due ${formatDate(b.dueDate)}`}</p>
        {b.memo && <p>{b.memo}</p>}
        <ul className="divide-y divide-slate-100 dark:divide-slate-800">{lines.map((l, i) => (
          <li key={i} className="flex flex-wrap gap-3 py-1"><span>{l.accountName}</span><span className={muted}>{l.description}</span>{l.projectId && <Link className="underline underline-offset-2" to="/projects/$id" params={{ id: String(l.projectId) }}>{l.projectName}</Link>}<TagName name={l.tagName} /><BilledTo bill={l.bill} /><span className="ml-auto tabular-nums">{formatMoney(l.amount)}</span></li>
        ))}</ul>
      </section>
      {!b.isVoid && (
        <section className="card space-y-2 text-sm">
          <h2 className="font-semibold">{b.isCredit ? 'Where it was used' : 'Payments'}</h2>
          <ErrorNote error={remove.error} />
          {uses.length === 0 ? <p className={muted}>{b.isCredit ? 'Not used yet.  Open an unpaid bill from this vendor, and choose Use credit.' : 'None yet.'}</p> : (
            <ul className="divide-y divide-slate-100 dark:divide-slate-800">{uses.map((u) => (
              <li key={u.id} className="flex flex-wrap items-center gap-3 py-1"><span className="w-24">{formatDate(u.date)}</span>
                {u.type === 'BillPayment' ? <Link to="/bill-payments/$id" params={{ id: String(u.otherId) }} className="underline underline-offset-2">Payment {u.number}</Link> : <Link to="/bills/$id" params={{ id: String(u.otherId) }} className="underline underline-offset-2">{u.type === 'Bill' ? 'Bill' : 'Credit'} {u.number}</Link>}
                {u.type !== 'BillPayment' && <Button variant="ghost" disabled={remove.isPending} onClick={() => remove.mutate(u.id)}>Take off</Button>}<span className="ml-auto tabular-nums">{formatMoney(u.amount)}</span></li>
            ))}</ul>
          )}
          <p className="flex justify-between border-t border-slate-200 pt-2 font-semibold dark:border-slate-800"><span>{b.isCredit ? 'Left to use' : 'Left to pay'}</span><span className="tabular-nums">{formatMoney(b.left)}</span></p>
        </section>
      )}
      <Files id={id} />
      {voiding && <VoidDialog what={b.isCredit ? 'credit' : 'bill'} onClose={() => setVoiding(false)} run={(overrideReason) => unwrap(api.POST('/api/bills/{id}/void', { params: { path: { id } }, body: { version, overrideReason } }))} />}
      {using && <CreditDialog bill={b} credits={credits} onClose={() => setUsing(false)} />}
      {closed.dialog}
    </>
  )
}

function CreditDialog({ bill, credits, onClose }: { bill: Bill; credits: Bill[]; onClose: () => void }) {
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const most = (c: Bill) => Math.min(c.left, bill.left).toFixed(2)
  const earliest = (c: Bill) => [today(), c.date, bill.date].sort()[2]
  const [form, setForm] = useState({ creditId: credits[0].id, amount: most(credits[0]), date: earliest(credits[0]) })
  const save = useMutation({
    mutationFn: () => {
      const amount = parseNumber(form.amount)
      if (Number.isNaN(amount)) throw new Error("The amount isn't a number.  Use digits, such as 40.00.")
      return closed.run((overrideReason) => unwrap(api.POST('/api/bills/{id}/credit', { params: { path: { id: bill.id } }, body: { ...form, amount, overrideReason } })), () => { void client.invalidateQueries(); onClose() })
    },
  })
  return (
    <Dialog title={`Use a credit from ${bill.vendorName}`} onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <Field label="Credit">{(f) => <select id={f} className="input" value={form.creditId} onChange={(e) => { const c = credits.find((x) => x.id === Number(e.target.value))!; setForm({ creditId: c.id, amount: most(c), date: earliest(c) }) }}>{credits.map((c) => <option key={c.id} value={c.id}>{nameOf(c)}, {formatDate(c.date)}, {formatMoney(c.left)} left</option>)}</select>}</Field>
        <Field label="Amount to use">{(f) => <input id={f} className="input text-right" inputMode="decimal" value={form.amount} onChange={(e) => setForm({ ...form, amount: e.target.value })} />}</Field>
        <Field label="Date">{(f) => <input id={f} className="input" type="date" required value={form.date} onChange={(e) => setForm({ ...form, date: e.target.value })} />}</Field>
        <p className={`text-sm ${muted}`}>No money moves.  The bill just has less left to pay.</p>
        <ErrorNote error={save.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending}>Use credit</Button></div>
      </form>
      {closed.dialog}
    </Dialog>
  )
}

/** Pays one bill, along with any others from the same vendor. */
export function PayBill({ id }: { id: number }) {
  const bills = useQuery(billsQuery)
  const accounts = useQuery(accountsQuery)
  if (bills.error ?? accounts.error) return <ErrorNote error={bills.error ?? accounts.error} />
  if (!bills.data || !accounts.data) return <Loading />
  const first = bills.data.find((b) => b.id === id)
  if (!first || first.isCredit || first.left === 0) return <p>That bill has nothing left to pay.  <Link to="/bills" className="underline">See your bills</Link></p>
  return <PayForm vendorName={first.vendorName} accounts={accounts.data} rows={bills.data.filter((b) => !b.isCredit && b.vendorId === first.vendorId && b.left > 0).sort((a, b) => Number(b.id === id) - Number(a.id === id) || a.dueDate.localeCompare(b.dueDate)).map((b) => ({ ...b, amount: b.id === id ? b.left.toFixed(2) : '' }))} />
}

export function BillPaymentEditor({ id }: { id: number }) {
  const payment = useQuery(paymentQuery(id))
  const bills = useQuery(billsQuery)
  const accounts = useQuery(accountsQuery)
  const error = payment.error ?? bills.error ?? accounts.error
  if (error) return <ErrorNote error={error} />
  if (!payment.data || !bills.data || !accounts.data) return <Loading />
  const mine = new Map(payment.data.applied.map((a) => [a.billId, a.amount]))
  const rows = bills.data.filter((b) => !b.isCredit && b.vendorId === payment.data.vendorId && (b.left > 0 || mine.has(b.id))).sort((a, b) => a.dueDate.localeCompare(b.dueDate))
  return <PayForm vendorName={payment.data.vendorName} payment={payment.data} accounts={accounts.data} rows={rows.map((b) => ({ ...b, left: (toCents(b.left) + toCents(mine.get(b.id) ?? 0)) / 100, amount: mine.get(b.id)?.toFixed(2) ?? '' }))} />
}

function PayForm({ vendorName, payment, rows, accounts }: { vendorName: string; payment?: Schemas['BillPaymentInfo']; rows: (Bill & { amount: string })[]; accounts: Accounts }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const closed = useClosedPeriod()
  const places = accounts.filter((a) => isPaidFrom(a) && (a.isActive || a.id === payment?.accountId))
  const [form, setForm] = useState({ date: payment?.date ?? [today(), rows[0].date].sort()[1], accountId: payment?.accountId ?? places[0]?.id ?? 0, reference: payment?.reference ?? '', memo: payment?.memo ?? '' })
  const [typed, setTyped] = useState<Record<number, string>>(() => Object.fromEntries(rows.map((r) => [r.id, r.amount])))
  const shares = rows.map((r) => ({ billId: r.id, cents: typed[r.id].trim() ? toCents(parseNumber(typed[r.id])) : 0 }))
  const total = shares.reduce((n, s) => n + s.cents, 0)
  const body = (overrideReason: string | null): Schemas['BillPaymentInput'] => ({ ...form, applied: shares.filter((s) => s.cents !== 0).map((s) => ({ billId: s.billId, amount: s.cents / 100 })), version: payment?.version ?? 0, overrideReason })
  const check = () => { if (Number.isNaN(total)) throw new Error("An amount isn't a number.  Use digits, such as 250.00.") }
  const preview = useMutation({ mutationFn: async () => { check(); return unwrap(api.POST('/api/bill-payments/preview', { params: { query: { id: payment?.id } }, body: body(null) })) } })
  const save = useMutation({
    mutationFn: async () => {
      check()
      let saved: Schemas['BillPaymentInfo']
      await closed.run(async (reason) => { saved = await unwrap(payment ? api.PUT('/api/bill-payments/{id}', { params: { path: { id: payment.id } }, body: body(reason) }) : api.POST('/api/bill-payments', { body: body(reason) })) },
        () => { void client.invalidateQueries(); void navigate({ to: '/bill-payments/$id', params: { id: String(saved.id) } }) })
    },
  })
  const touched = () => { preview.reset(); save.reset() }
  const change = (patch: Partial<typeof form>) => { touched(); setForm({ ...form, ...patch }) }
  return (
    <>
      <PageHeader title={payment ? `Edit payment to ${vendorName}` : `Pay ${vendorName}`} plain="Records that you paid.  It doesn't send any money." help={pageHelp.bills} />
      <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <section className="card grid gap-4 sm:grid-cols-2" aria-label="Details">
          <Field label="Paid from">{(f) => <select id={f} className="input" required value={form.accountId} onChange={(e) => change({ accountId: Number(e.target.value) })}>{places.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</select>}</Field>
          <Field label="Date paid">{(f) => <input id={f} className="input" type="date" required value={form.date} onChange={(e) => change({ date: e.target.value })} />}</Field>
          <Field label="Check number or reference (optional)">{(f) => <input id={f} className="input" maxLength={40} value={form.reference} onChange={(e) => change({ reference: e.target.value })} />}</Field>
          <Field label="Note (optional)">{(f) => <input id={f} className="input" value={form.memo} onChange={(e) => change({ memo: e.target.value })} />}</Field>
        </section>
        <section className="card space-y-2 text-sm" aria-label="Bills">
          <h2 className="text-base font-semibold">How much on each bill?</h2>
          {rows.map((r) => (
            <div key={r.id} className="flex flex-wrap items-center gap-3">
              <p className="min-w-48 flex-1">{nameOf(r)}, due {formatDate(r.dueDate)} <span className={muted}>{formatMoney(r.left)} left</span></p>
              <Button variant="ghost" onClick={() => { touched(); setTyped({ ...typed, [r.id]: r.left.toFixed(2) }) }}>All of it</Button>
              <input className="input max-w-32 text-right" inputMode="decimal" placeholder="0.00" aria-label={`Amount for ${nameOf(r)}`} value={typed[r.id]} onChange={(e) => { touched(); setTyped({ ...typed, [r.id]: e.target.value }) }} />
            </div>
          ))}
          <p className="text-right text-base font-semibold" aria-live="polite">Total <span className="ml-3 tabular-nums">{Number.isNaN(total) ? '—' : formatMoney(total / 100)}</span></p>
        </section>
        {preview.data && <EffectPreview lines={preview.data} />}
        <ErrorNote error={preview.error ?? save.error} />
        <div className="flex flex-wrap justify-end gap-2">
          <Button className="mr-auto" disabled={preview.isPending} onClick={() => preview.mutate()}>What will this do?</Button>
          <Button onClick={() => void navigate(payment ? { to: '/bill-payments/$id', params: { id: String(payment.id) } } : { to: '/bills' })}>Cancel</Button>
          <Button type="submit" variant="primary" disabled={save.isPending}>Save payment</Button>
        </div>
      </form>
      {closed.dialog}
    </>
  )
}

export function BillPaymentView({ id }: { id: number }) {
  const payment = useQuery(paymentQuery(id))
  const [voiding, setVoiding] = useState(false)
  if (payment.isPending) return <Loading />
  if (payment.isError) return <><ErrorNote error={payment.error} /><Link to="/bills" className="underline">All bills</Link></>
  const p = payment.data
  return (
    <>
      <Link to="/bills" className="text-sm underline underline-offset-2">All bills</Link>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold wrap-anywhere">Payment to {p.vendorName}</h1>
        {!p.isVoid && <div className="ml-auto flex flex-wrap gap-2"><Button onClick={() => setVoiding(true)}>Void</Button><Link to="/bill-payments/$id/edit" params={{ id: String(id) }}><Button>Edit</Button></Link></div>}
      </header>
      {p.isVoid && <p className="card text-sm">This payment is void.  It stays on file but no longer counts, and its bills are unpaid again.</p>}
      <section className={`card space-y-3 text-sm ${p.isVoid ? 'opacity-60' : ''}`}>
        <p className="text-3xl font-semibold tabular-nums">{formatMoney(p.total)}</p>
        <p>{formatDate(p.date)}, from {p.accountName}{p.reference && `, reference ${p.reference}`}</p>
        {p.memo && <p>{p.memo}</p>}
        <ul className="divide-y divide-slate-100 dark:divide-slate-800">{p.applied.map((a) => <li key={a.billId} className="flex gap-3 py-1"><Link to="/bills/$id" params={{ id: String(a.billId) }} className="underline underline-offset-2">Bill {a.number}</Link><span className={muted}>{formatDate(a.billDate)}</span><span className="ml-auto tabular-nums">{formatMoney(a.amount)}</span></li>)}</ul>
      </section>
      <Files id={id} />
      {voiding && <VoidDialog what="payment" onClose={() => setVoiding(false)} run={(overrideReason) => unwrap(api.POST('/api/bill-payments/{id}/void', { params: { path: { id } }, body: { version: p.version, overrideReason } }))}><p>The bills it paid become unpaid again.</p></VoidDialog>}
    </>
  )
}
