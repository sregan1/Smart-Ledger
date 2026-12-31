import { useMemo, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useBlocker, useNavigate } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader } from '../components/help'
import { useClosedPeriod } from '../components/override'
import { EffectPreview } from '../components/preview'
import { DataTable } from '../components/table'
import { Button, EmptyState, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { RefundDialog } from '../components/refund'
import { VoidDialog } from '../components/void'
import { formatDate, formatMoney, parseAmount, toCents, today } from '../format'
import { pageHelp } from '../help/pages'
import { describePayment, methodText, openInvoices, paymentQuery, paymentsQuery, spreadOldestFirst } from '../payments'
import { accountsQuery, customersQuery } from '../queries'
import { salesQuery } from '../sales'

type Row = Schemas['PaymentSummary']
type Method = Schemas['PaymentMethod']

const where = (r: Row) => r.isVoid ? 'Void' : r.waiting ? 'Waiting to be deposited' : r.depositId ? `Deposited ${formatDate(r.depositedOn!)}` : r.accountName
const columns: ColumnDef<Row>[] = [
  { accessorKey: 'date', header: 'Date', cell: ({ row: { original: r } }) => <Link to="/payments/$id" params={{ id: String(r.id) }} className="font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300">{formatDate(r.date)}</Link> },
  { accessorKey: 'customerName', header: 'Customer' },
  { id: 'how', accessorFn: describePayment, header: 'How' },
  { accessorKey: 'amount', header: 'Amount', meta: { right: true }, cell: ({ row: { original: r } }) => <span className={r.isVoid ? 'line-through' : ''}>{formatMoney(r.amount)}</span> },
  { accessorKey: 'unapplied', header: 'Not applied', meta: { right: true }, cell: ({ row: { original: r } }) => (r.unapplied ? formatMoney(r.unapplied) : '') },
  { id: 'where', accessorFn: where, header: 'Where it is' },
]

export function Payments() {
  const payments = useQuery(paymentsQuery())
  const [text, setText] = useState('')
  const q = text.trim().toLowerCase()
  const rows = useMemo(() => (payments.data ?? []).filter((r) => `${r.customerName} ${describePayment(r)}`.toLowerCase().includes(q)), [payments.data, q])
  const waiting = (payments.data ?? []).filter((r) => r.waiting)
  const create = <Link to="/payments/new"><Button variant="primary">Receive payment</Button></Link>
  return (
    <>
      <PageHeader title="Payments" plain="Money customers have paid you." help={pageHelp.payments} actions={create} />
      <ErrorNote error={payments.error} />
      {waiting.length > 0 && <SuccessNote>{waiting.length === 1 ? 'One payment is' : `${waiting.length} payments are`} waiting to go to the bank, {formatMoney(waiting.reduce((n, r) => n + toCents(r.amount), 0) / 100)} in all.{' '}<Link to="/deposits/new" className="font-semibold underline">Record a deposit</Link></SuccessNote>}
      {payments.isPending ? <Loading /> : payments.data?.length === 0 ? (
        <EmptyState title="No payments yet" action={create}>When a customer pays, record it here and choose which invoices it covers.  That is what marks them paid.</EmptyState>
      ) : payments.data && <>
        <input className="input max-w-72" type="search" aria-label="Find by customer or reference" placeholder="Customer or reference" value={text} onChange={(e) => setText(e.target.value)} />
        {rows.length === 0 ? <p className="text-sm text-slate-600 dark:text-slate-400">Nothing matches.</p> : <DataTable data={rows} columns={columns} label="Payments" />}
      </>}
    </>
  )
}

/** Loads what the form needs first, so nothing jumps around while typing. */
export function PaymentEditor({ id, invoice }: { id?: number; invoice?: number }) {
  const payment = useQuery({ ...paymentQuery(id ?? 0), enabled: id !== undefined })
  const customers = useQuery(customersQuery)
  const accounts = useQuery(accountsQuery)
  const invoices = useQuery(salesQuery('Invoice'))
  const error = payment.error ?? customers.error ?? accounts.error ?? invoices.error
  if (error) return <ErrorNote error={error} />
  if (!customers.data || !accounts.data || !invoices.data || (id !== undefined && !payment.data)) return <Loading />
  return <Form payment={payment.data} customers={customers.data} accounts={accounts.data} invoices={invoices.data} startWith={invoice} />
}

function Form({ payment, customers, accounts, invoices, startWith }: {
  payment?: Schemas['PaymentInfo']; customers: Schemas['CustomerInfo'][]; accounts: Schemas['AccountInfo'][]; invoices: Schemas['SaleSummary'][]; startWith?: number
}) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const closed = useClosedPeriod()
  const places = accounts.filter((a) => (a.isActive || a.id === payment?.accountId) && (a.type === 'Bank' || a.role === 'UndepositedFunds'))
  const funds = places.find((a) => a.role === 'UndepositedFunds')?.id ?? 0
  const bank = places.find((a) => a.type === 'Bank')?.id ?? funds
  const usual = (method: Method) => (method === 'Check' || method === 'Cash' ? funds : bank)

  const first = invoices.find((i) => i.id === startWith && i.balance > 0)
  const [form, setForm] = useState(() => payment
    ? { customerId: payment.customerId, date: payment.date, amount: payment.amount.toFixed(2), method: payment.method, reference: payment.reference, accountId: payment.accountId, memo: payment.memo }
    : { customerId: first?.customerId ?? 0, date: today(), amount: first ? first.balance.toFixed(2) : '', method: 'Check' as Method, reference: '', accountId: funds, memo: '' })
  const [applied, setApplied] = useState<Record<number, string>>(() => payment ? Object.fromEntries(payment.applied.map((a) => [a.invoiceId, a.amount.toFixed(2)])) : first ? { [first.id]: first.balance.toFixed(2) } : {})
  // Until you change a share yourself, the money goes to the oldest invoices first.
  const [auto, setAuto] = useState(!payment && !first)
  const dirty = useRef(false)
  useBlocker({ shouldBlockFn: () => dirty.current && !window.confirm('Leave without saving this payment?'), enableBeforeUnload: () => dirty.current })

  const inDeposit = payment?.depositId != null
  const mine = (invoiceId: number) => toCents(payment?.applied.find((a) => a.invoiceId === invoiceId)?.amount ?? 0)
  const openFor = (customerId: number) => openInvoices(invoices, customerId, mine)
  const open = openFor(form.customerId)

  const spread = (customerId: number, amount: string) => spreadOldestFirst(openFor(customerId), toCents(parseAmount(amount)))

  const received = toCents(parseAmount(form.amount))
  const shares = open.map((i) => ({ invoiceId: i.id, cents: toCents(parseAmount(applied[i.id] ?? '')) }))
  const used = shares.reduce((n, s) => n + s.cents, 0)
  const left = received - used

  const body = (overrideReason: string | null): Schemas['PaymentInput'] => ({
    ...form, amount: received / 100, applied: shares.filter((s) => s.cents !== 0).map((s) => ({ invoiceId: s.invoiceId, amount: s.cents / 100 })), version: payment?.version ?? 0, overrideReason,
  })
  const check = () => {
    if (!form.customerId) throw new Error('Choose the customer who paid.')
    if (Number.isNaN(received) || shares.some((s) => Number.isNaN(s.cents))) throw new Error("An amount isn't a number.  Use digits, such as 250.00.")
    if (received === 0) throw new Error('Enter the amount you received.')
  }
  const preview = useMutation({ mutationFn: async () => { check(); return unwrap(api.POST('/api/payments/preview', { params: { query: { id: payment?.id } }, body: body(null) })) } })
  const save = useMutation({
    mutationFn: async () => {
      check()
      let saved: Schemas['PaymentInfo']
      await closed.run(async (reason) => {
        saved = await unwrap(payment ? api.PUT('/api/payments/{id}', { params: { path: { id: payment.id } }, body: body(reason) }) : api.POST('/api/payments', { body: body(reason) }))
      }, () => { dirty.current = false; void client.invalidateQueries(); void navigate({ to: '/payments/$id', params: { id: String(saved.id) } }) })
    },
  })
  const touched = () => { dirty.current = true; preview.reset(); save.reset() }
  const change = (patch: Partial<typeof form>) => {
    touched()
    const next = { ...form, ...patch }
    setForm(next)
    if (patch.customerId !== undefined) { setAuto(true); setApplied(spread(next.customerId, next.amount)) } else if (patch.amount !== undefined && auto) setApplied(spread(next.customerId, next.amount))
  }
  const share = (id: number, value: string) => { touched(); setAuto(false); setApplied({ ...applied, [id]: value }) }
  const spare = left > 0 && form.customerId !== 0

  return (
    <>
      <PageHeader title={payment ? 'Edit payment' : 'Receive payment'} plain="Who paid, how much, and for which invoices." help={pageHelp.payments} />
      {inDeposit && <p className="card text-sm">This payment is in a <Link className="font-medium underline" to="/deposits/$id" params={{ id: String(payment.depositId) }}>bank deposit</Link>, so its amount, date, and account can't change.  Take it out of the deposit to change those.</p>}
      <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <section className="card grid gap-4 sm:grid-cols-2" aria-label="Details">
          <Field label="Customer">{(id) => (
            <select id={id} className="input" required value={form.customerId || ''} onChange={(e) => change({ customerId: Number(e.target.value) })}>
              <option value="">Choose a customer</option>
              {customers.filter((c) => c.isActive || c.id === form.customerId || openFor(c.id).length > 0).map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
            </select>
          )}</Field>
          <Field label="Amount received">{(id) => <input id={id} className="input text-right" inputMode="decimal" required disabled={inDeposit} value={form.amount} onChange={(e) => change({ amount: e.target.value })} />}</Field>
          <Field label="Date received">{(id) => <input id={id} className="input" type="date" required disabled={inDeposit} value={form.date} onChange={(e) => change({ date: e.target.value })} />}</Field>
          <div className="grid grid-cols-2 gap-3">
            <Field label="How they paid">{(id) => (
              <select id={id} className="input" value={form.method} onChange={(e) => { const method = e.target.value as Method; change({ method, ...(inDeposit ? {} : { accountId: usual(method) }) }) }}>
                {(Object.keys(methodText) as Method[]).map((m) => <option key={m} value={m}>{methodText[m]}</option>)}
              </select>
            )}</Field>
            <Field label={form.method === 'Check' ? 'Check number' : 'Reference'}>{(id) => <input id={id} className="input" maxLength={40} value={form.reference} onChange={(e) => change({ reference: e.target.value })} />}</Field>
          </div>
          <Field label="Where did it go?" hint={form.accountId === funds ? 'You still have the check.  Record a deposit when you take it to the bank.' : 'It arrived straight in this account.'}>{(id) => (
            <select id={id} className="input" required disabled={inDeposit} value={form.accountId} onChange={(e) => change({ accountId: Number(e.target.value) })}>
              {places.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}
            </select>
          )}</Field>
          <Field label="Note (optional)">{(id) => <input id={id} className="input" value={form.memo} onChange={(e) => change({ memo: e.target.value })} />}</Field>
        </section>

        {form.customerId !== 0 && <section className="card space-y-3" aria-label="Invoices">
          <h2 className="font-semibold">Which invoices is it for?</h2>
          {open.length === 0 ? <p className="text-sm">This customer has no unpaid invoices.  The money will be saved as credit for a future one.</p> : (
            <div className="overflow-x-auto">
              <table className="w-full text-sm" aria-label="Unpaid invoices">
                <thead className="border-b border-slate-200 text-left dark:border-slate-800"><tr><th className="py-2">Invoice</th><th className="px-2">Due</th><th className="px-2 text-right">Owed</th><th className="w-36 text-right">Pay</th></tr></thead>
                <tbody>{open.map((i) => (
                  <tr key={i.id} className="border-b border-slate-100 dark:border-slate-800">
                    <td className="py-2">{i.number}</td><td className="px-2">{formatDate(i.dueDate)}</td><td className="px-2 text-right tabular-nums">{formatMoney(i.owed / 100)}</td>
                    <td className="py-1"><input className="input text-right" inputMode="decimal" aria-label={`Pay on invoice ${i.number}`} value={applied[i.id] ?? ''} onChange={(e) => share(i.id, e.target.value)} /></td>
                  </tr>
                ))}</tbody>
              </table>
            </div>
          )}
          {!Number.isNaN(left) && (left < 0
            ? <p role="alert" className="text-right text-sm font-medium text-red-700 dark:text-red-300">That's {formatMoney(-left / 100)} more than you received.</p>
            : spare && <p className="text-right text-sm">{formatMoney(left / 100)} isn't for any invoice, so it will be kept as credit.</p>)}
        </section>}

        {preview.data && <EffectPreview lines={preview.data} note={used > 0 ? 'On cash-basis reports, this is when the income counts.' : 'This becomes income once you apply it to an invoice.'} />}
        <ErrorNote error={preview.error ?? save.error} />
        <div className="flex flex-wrap justify-end gap-2">
          <Button className="mr-auto" disabled={preview.isPending} onClick={() => preview.mutate()}>What will this do?</Button>
          <Button onClick={() => void navigate(payment ? { to: '/payments/$id', params: { id: String(payment.id) } } : { to: '/payments' })}>Cancel</Button>
          <Button type="submit" variant="primary" disabled={save.isPending}>Save payment</Button>
        </div>
      </form>
      {closed.dialog}
    </>
  )
}

export function PaymentView({ id }: { id: number }) {
  const payment = useQuery(paymentQuery(id))
  const [voiding, setVoiding] = useState(false)
  const [refunding, setRefunding] = useState(false)
  if (payment.isPending) return <Loading />
  if (payment.isError) return <><ErrorNote error={payment.error} /><Link to="/payments" className="underline">Back to the list</Link></>
  const p = payment.data
  return (
    <>
      <Link to="/payments" className="text-sm underline underline-offset-2">All payments</Link>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold">Payment from {p.customerName}</h1>
        {!p.isVoid && <div className="ml-auto flex gap-2">
          {p.unapplied > 0 && <Button onClick={() => setRefunding(true)}>Refund</Button>}
          <Button disabled={p.depositId !== null || p.refunds.length > 0} title={p.depositId !== null ? 'Take it out of its deposit first' : p.refunds.length > 0 ? 'Void its refund first' : undefined} onClick={() => setVoiding(true)}>Void</Button>
          <Link to="/payments/$id/edit" params={{ id: String(id) }}><Button>Edit</Button></Link>
        </div>}
      </header>
      {p.isVoid && <p className="card text-sm">This payment is void.  It stays on file but no longer counts.</p>}
      <section className={`card space-y-4 text-sm ${p.isVoid ? 'opacity-60' : ''}`}>
        <p className="text-3xl font-semibold tabular-nums">{formatMoney(p.amount)}</p>
        <dl className="grid w-fit grid-cols-[auto_auto] gap-x-6 gap-y-1">
          <dt className="text-slate-600 dark:text-slate-400">Received</dt><dd>{formatDate(p.date)}</dd>
          <dt className="text-slate-600 dark:text-slate-400">How</dt><dd>{describePayment(p)}</dd>
          <dt className="text-slate-600 dark:text-slate-400">Where</dt><dd>{p.depositId ? <Link className="underline underline-offset-2" to="/deposits/$id" params={{ id: String(p.depositId) }}>In a bank deposit</Link> : p.accountName}</dd>
          {p.memo && <><dt className="text-slate-600 dark:text-slate-400">Note</dt><dd>{p.memo}</dd></>}
        </dl>
        {p.applied.length > 0 && <div>
          <h2 className="mb-1 font-semibold">Paid for</h2>
          <ul className="max-w-md">{p.applied.map((a) => <li key={a.invoiceId} className="flex justify-between"><Link className="underline underline-offset-2" to="/invoices/$id" params={{ id: String(a.invoiceId) }}>Invoice {a.number}</Link><span className="tabular-nums">{formatMoney(a.amount)}</span></li>)}</ul>
        </div>}
        {p.refunds.length > 0 && <div>
          <h2 className="mb-1 font-semibold">Paid back</h2>
          <ul className="max-w-md">{p.refunds.map((r) => <li key={r.id} className="flex justify-between"><Link className="underline underline-offset-2" to="/refunds/$id" params={{ id: String(r.id) }}>Refund, {formatDate(r.date)}</Link><span className="tabular-nums">{formatMoney(r.amount)}</span></li>)}</ul>
        </div>}
        {p.unapplied > 0 && <p>{formatMoney(p.unapplied)} isn't applied to an invoice.  Open one of this customer's unpaid invoices to use it, or choose Refund to give it back.</p>}
      </section>
      {refunding && <RefundDialog credit={{ id, date: p.date, left: p.unapplied, customerName: p.customerName, isPayment: true }} onClose={() => setRefunding(false)} />}
      {voiding && <VoidDialog what="payment" onClose={() => setVoiding(false)} run={(overrideReason) => unwrap(api.POST('/api/payments/{id}/void', { params: { path: { id } }, body: { version: p.version, overrideReason } }))}>
        {p.applied.length > 0 && <p className="font-medium">The invoices it paid will go back to being owed.</p>}
      </VoidDialog>}
    </>
  )
}
