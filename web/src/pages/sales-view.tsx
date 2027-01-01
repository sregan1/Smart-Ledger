import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { api, unwrap } from '../api/client'
import { EmailDialog, EmailHistory } from '../components/email'
import { MoreMenu } from '../components/more'
import { PdfDialog } from '../components/pdf'
import { ReminderDialog } from '../components/reminder'
import { useClosedPeriod } from '../components/override'
import { RefundDialog } from '../components/refund'
import { StatusBadge } from '../components/status'
import { TagName } from '../components/tags'
import { Button, Dialog, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { VoidDialog } from '../components/void'
import { daysBetween, formatDate, formatMoney, formatRate, parseAmount, today } from '../format'
import { describePayment, paymentsQuery } from '../payments'
import { docKinds, receiptCalls, saleCalls, saleKinds, saleQuery, salesQuery, type Sale, type SaleKind } from '../sales'

const quantity = (n: number) => n.toLocaleString('en-US', { maximumFractionDigits: 4 })
/** Something that can be put toward an invoice, or an invoice a credit can be used on. */
interface Usable { id: number; name: string; date: string; balance: number; isPayment: boolean }

const days = (n: number) => `${n} ${n === 1 ? 'day' : 'days'}`
const latest = (...dates: string[]) => dates.reduce((a, b) => (a > b ? a : b))

export function SaleView({ kind, id }: { kind: SaleKind; id: number }) {
  const invoice = kind === 'Invoice'
  const client = useQueryClient()
  const sale = useQuery(saleQuery(kind, id))
  const receipt = sale.data?.receipt
  const k = receipt ? docKinds.SalesReceipt : saleKinds[kind]
  const [voiding, setVoiding] = useState(false)
  const [applying, setApplying] = useState(false)
  const [refunding, setRefunding] = useState(false)
  const [emailing, setEmailing] = useState(false)
  const [reminding, setReminding] = useState(false)
  const [previewing, setPreviewing] = useState(false)
  const navigate = useNavigate()
  const [sentTo, setSentTo] = useState('')
  const [removing, setRemoving] = useState<Sale['applied'][number] | null>(null)
  const sent = useMutation({
    mutationFn: (value: boolean) => unwrap(api.PUT('/api/invoices/{id}/sent', { params: { path: { id } }, body: { sent: value } })),
    onSuccess: () => client.invalidateQueries(),
  })
  // The other kind of document this customer has, with something left on it.
  const others = useQuery({ ...salesQuery(invoice ? 'CreditMemo' : 'Invoice', sale.data?.customerId), enabled: !!sale.data })
  const payments = useQuery({ ...paymentsQuery(sale.data?.customerId), enabled: invoice && !!sale.data })
  const usable: Usable[] = [
    ...(others.data ?? []).filter((o) => o.balance > 0).map((o) => ({ id: o.id, name: `${invoice ? 'Credit memo' : 'Invoice'} ${o.number}`, date: o.date, balance: o.balance, isPayment: false })),
    ...(invoice ? payments.data ?? [] : []).filter((p) => p.unapplied > 0).map((p) => ({ id: p.id, name: `${describePayment(p)} payment`, date: p.date, balance: p.unapplied, isPayment: true })),
  ]

  const unbilled = useQuery({ queryKey: ['unbilled'], queryFn: () => unwrap(api.GET('/api/unbilled')), enabled: invoice })

  if (sale.isPending) return <Loading />
  if (sale.isError) return <><ErrorNote error={sale.error} /><Link to={k.list} className="underline">Back to the list</Link></>
  const s = sale.data
  const isVoid = s.status === 'Void'
  const extras = s.sentAt || isVoid ? [] : unbilled.data?.find((w) => w.customerId === s.customerId)?.extras.filter((x) => x.isOver && s.lines.some((l) => l.projectId === x.projectId)) ?? []
  const owed = invoice && !isVoid && s.balance > 0
  const late = daysBetween(s.dueDate, today())
  // The one thing to do next: send it, then wait to be paid.
  const emailFirst = !isVoid && (invoice ? !s.sentAt && owed : s.balance > 0)
  const email = () => { setSentTo(''); setEmailing(true) }
  const refunded = s.applied.some((a) => a.otherType === 'Refund')

  return (
    <>
      <Link to={k.list} className="text-sm underline underline-offset-2">All {invoice ? 'invoices' : 'credit memos'}</Link>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold">{k.title} {s.number}</h1>
        <StatusBadge status={s.status} />
        <div className="ml-auto flex flex-wrap gap-2">
          <MoreMenu items={[
            !isVoid && !emailFirst && { label: s.sentAt ? 'Email it again' : 'Email it', run: email },
            { label: 'Download PDF', download: `${k.api}/${id}/pdf` },
            invoice && !receipt && !isVoid && { label: s.sentAt ? 'Mark as not sent' : 'Mark as sent', disabled: sent.isPending, run: () => sent.mutate(!s.sentAt) },
            !invoice && !isVoid && s.balance > 0 && { label: 'Refund', run: () => setRefunding(true) },
            !isVoid && { label: 'Void', disabled: refunded, why: refunded ? 'Void its refund first' : undefined, run: () => setVoiding(true) },
          ]} />
          <Button onClick={() => setPreviewing(true)}>Preview PDF</Button>
          {!isVoid && <Link to={k.edit} params={{ id: String(id) }}><Button>Edit</Button></Link>}
          {owed && s.sentAt && late > 0 && <Button onClick={() => { setSentTo(''); setReminding(true) }}>Send reminder</Button>}
          {owed && <Button variant={emailFirst ? 'secondary' : 'primary'} onClick={() => void navigate({ to: '/invoices/$id/pay', params: { id: String(id) } })}>Receive payment</Button>}
          {emailFirst && <Button variant="primary" onClick={email}>Email</Button>}
        </div>
      </header>
      <ErrorNote error={sent.error} />
      {sentTo && <SuccessNote>Emailed to {sentTo}.</SuccessNote>}
      {s.estimateId && <p className="text-sm">From <Link className="underline underline-offset-2" to="/estimates/$id" params={{ id: String(s.estimateId) }}>estimate {s.estimateNumber}</Link></p>}
      {isVoid && <p className="card text-sm">This {k.name} is void.  It stays on file but no longer counts.</p>}
      {extras.length > 0 && <SuccessNote>{extras.map((x) => x.projectName).join(' and ')} went past the included hours.  <Link className="font-semibold underline" to={k.edit} params={{ id: String(id) }}>Edit this invoice</Link> to add {formatMoney(extras.reduce((n, x) => n + x.amount, 0))}.</SuccessNote>}
      {!isVoid && s.balance > 0 && usable.length > 0 && (
        <SuccessNote>
          {invoice ? `${s.customerName} has unused credit you can put toward this invoice.` : `${s.customerName} has an unpaid invoice you can use this credit on.`}{' '}
          <button type="button" className="font-semibold underline" onClick={() => setApplying(true)}>Apply credit</button>
        </SuccessNote>
      )}

      {!isVoid && (
        <section className="card flex flex-wrap items-baseline gap-x-3 gap-y-1" aria-label="Where it stands">
          <p className="text-2xl font-semibold tabular-nums">{s.balance > 0 ? formatMoney(s.balance) : invoice ? 'Paid in full' : 'All used'}</p>
          <p className="text-sm text-slate-600 dark:text-slate-400">
            {s.balance > 0 ? <>{invoice ? `still owed by ${s.customerName}` : `credit left for ${s.customerName}`}{s.balance !== s.total && `, of ${formatMoney(s.total)}`}</> : receipt ? <>{formatMoney(s.total)} by {describePayment(receipt)}, {receipt.depositId ? <>in a <Link className="underline underline-offset-2" to="/deposits/$id" params={{ id: String(receipt.depositId) }}>bank deposit</Link></> : `into ${receipt.accountName}`}</> : formatMoney(s.total)}
          </p>
          {owed && <p className={`ml-auto text-sm font-medium ${late > 0 ? 'text-red-700 dark:text-red-300' : ''}`}>{late > 0 ? `${days(late)} late.  It was due ${formatDate(s.dueDate)}.` : late === 0 ? 'Due today' : `Due ${formatDate(s.dueDate)}, in ${days(-late)}`}</p>}
        </section>
      )}

      <article className={`card space-y-5 ${isVoid ? 'opacity-60' : ''}`}>
        <div className="flex flex-wrap justify-between gap-6 text-sm">
          <div><p className="text-slate-600 dark:text-slate-400">{receipt ? 'Received from' : invoice ? 'Bill to' : 'Credit to'}</p><p className="whitespace-pre-line">{s.billTo || s.customerName}</p></div>
          <dl className="grid grid-cols-[auto_auto] gap-x-4 text-right">
            <dt className="text-slate-600 dark:text-slate-400">Date</dt><dd>{formatDate(s.date)}</dd>
            {invoice && !receipt && <>
              {s.termName && <><dt className="text-slate-600 dark:text-slate-400">Terms</dt><dd>{s.termName}</dd></>}
              <dt className="text-slate-600 dark:text-slate-400">Due</dt><dd>{formatDate(s.dueDate)}</dd>
            </>}
          </dl>
        </div>
        <div className="overflow-x-auto">
          <table className="w-full text-sm" aria-label="Lines">
            <thead className="border-b border-slate-200 text-left dark:border-slate-800"><tr><th className="py-2">Description</th><th className="px-3 text-right">Quantity</th><th className="px-3 text-right">Rate</th><th className="text-right">Amount</th></tr></thead>
            <tbody>{s.lines.map((l, i) => (
              <tr key={i} className="border-b border-slate-100 align-top dark:border-slate-800">
                <td className="py-2 whitespace-pre-line">{l.description}{l.projectId && <Link className="block w-fit text-xs underline underline-offset-2" to="/projects/$id" params={{ id: String(l.projectId) }}>{l.projectName}</Link>}{l.tagName && <div><TagName name={l.tagName} /></div>}</td>
                <td className="px-3 py-2 text-right tabular-nums">{quantity(l.quantity)}</td>
                <td className="px-3 py-2 text-right tabular-nums">{formatRate(l.rate)}</td>
                <td className="py-2 text-right tabular-nums">{formatMoney(l.amount)}</td>
              </tr>
            ))}</tbody>
          </table>
        </div>
        <dl className="ml-auto grid w-fit grid-cols-[auto_8rem] gap-x-4 gap-y-1 text-right text-sm tabular-nums">
          {s.tax !== 0 && <><dt>Subtotal</dt><dd>{formatMoney(s.subtotal)}</dd><dt>{s.taxName} ({s.taxPercent}%)</dt><dd>{formatMoney(s.tax)}</dd></>}
          <dt>Total</dt><dd>{formatMoney(s.total)}</dd>
          <dt className="text-base font-semibold">{invoice ? 'Still owed' : 'Credit left'}</dt><dd className="text-base font-semibold">{formatMoney(s.balance)}</dd>
        </dl>
        {s.message && <p className="text-sm whitespace-pre-line">{s.message}</p>}
      </article>

      {s.applied.length > 0 && (
        <section className="card">
          <h2 className="mb-2 font-semibold">{invoice ? 'Payments and credits' : 'Used on'}</h2>
          <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">
            {s.applied.map((a) => (
              <li key={a.id} className="flex flex-wrap items-center gap-3 py-1">
                <span>{formatDate(a.date)}</span>
                {a.otherType === 'Payment' ? <Link className="underline underline-offset-2" to="/payments/$id" params={{ id: String(a.otherId) }}>Payment {a.otherNumber}</Link>
                  : a.otherType === 'Refund' ? <Link className="underline underline-offset-2" to="/refunds/$id" params={{ id: String(a.otherId) }}>Refund {a.otherNumber}</Link>
                  : <Link className="underline underline-offset-2" to={invoice ? '/credit-memos/$id' : '/invoices/$id'} params={{ id: String(a.otherId) }}>{invoice ? 'Credit memo' : 'Invoice'} {a.otherNumber}</Link>}
                <span className="ml-auto tabular-nums">{formatMoney(a.amount)}</span>
                {a.otherType !== 'Refund' && !receipt && <Button variant="ghost" aria-label={`Remove ${formatMoney(a.amount)}`} onClick={() => setRemoving(a)}>Remove</Button>}
              </li>
            ))}
          </ul>
        </section>
      )}

      <EmailHistory kind={kind} id={id} />

      {previewing && <PdfDialog title={`${k.title} ${s.number}`} url={`${k.api}/${id}/pdf?show=true`} download={`${k.api}/${id}/pdf`} onClose={() => setPreviewing(false)} />}
      {emailing && <EmailDialog kind={kind} id={id} onClose={() => setEmailing(false)} onSent={(to) => { setEmailing(false); setSentTo(to) }} />}
      {reminding && <ReminderDialog id={id} number={s.number} onClose={() => setReminding(false)} onSent={(to) => { setReminding(false); setSentTo(to) }} />}
      {voiding && <VoidDialog what={k.name} onClose={() => setVoiding(false)} run={(overrideReason) => (receipt ? receiptCalls.void : saleCalls[kind].void)(id, { version: s.version, overrideReason })}>
        {s.lines.some((l) => l.isFee || l.timeIds.length + l.costIds.length > 0) && <p>The time, costs, and fees on it go back to Unbilled work, so you can bill them again.</p>}
        {s.estimateId && <p>The part of estimate {s.estimateNumber} it billed can be invoiced again.</p>}
        {s.applied.length > 0 && <p className="font-medium">{receipt ? 'Its payment is voided too.' : invoice
          ? 'Payments and credits on this invoice are kept, and become credit the customer can use on another one.'
          : 'The invoices this credit was used on will go back to being owed.'}</p>}
      </VoidDialog>}
      {refunding && <RefundDialog credit={{ id, date: s.date, left: s.balance, customerName: s.customerName, isPayment: false }} onClose={() => setRefunding(false)} />}
      {applying && <ApplyDialog kind={kind} sale={s} others={usable} onClose={() => setApplying(false)} />}
      {removing && <RemoveDialog applied={removing} onClose={() => setRemoving(null)} />}
    </>
  )
}

function ApplyDialog({ kind, sale, others, onClose }: { kind: SaleKind; sale: Sale; others: Usable[]; onClose: () => void }) {
  const invoice = kind === 'Invoice'
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const most = (o: (typeof others)[number]) => Math.min(o.balance, sale.balance).toFixed(2)
  const [otherId, setOther] = useState(others[0].id)
  const [amount, setAmount] = useState(most(others[0]))
  const other = others.find((o) => o.id === otherId) ?? others[0]
  const earliest = latest(sale.date, other.date)
  const [date, setDate] = useState(latest(today(), earliest))
  const run = useMutation({
    mutationFn: async () => {
      const value = parseAmount(amount)
      if (Number.isNaN(value)) throw new Error("The amount isn't a number.  Use digits, such as 250.00.")
      await closed.run((overrideReason) => unwrap(api.POST('/api/applied-credits', {
        body: { creditId: invoice ? other.id : sale.id, invoiceId: invoice ? sale.id : other.id, amount: value, date, overrideReason },
      })), () => { void client.invalidateQueries(); onClose() })
    },
  })
  return (
    <Dialog title="Apply credit" onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); run.mutate() }}>
        <Field label={invoice ? 'Use' : 'Invoice'}>
          {(id) => (
            <select id={id} className="input" value={otherId} onChange={(e) => {
              const o = others.find((x) => x.id === Number(e.target.value))!
              setOther(o.id); setAmount(most(o)); setDate(latest(date, sale.date, o.date))
            }}>{others.map((o) => <option key={o.id} value={o.id}>{o.name}, {formatMoney(o.balance)} {invoice ? 'left' : 'owed'}</option>)}</select>
          )}
        </Field>
        <Field label="Amount to apply">{(id) => <input id={id} className="input text-right" inputMode="decimal" required value={amount} onChange={(e) => setAmount(e.target.value)} />}</Field>
        {!other.isPayment && <Field label="Date" hint="Usually today.">{(id) => <input id={id} className="input" type="date" required min={earliest} value={date} onChange={(e) => setDate(e.target.value)} />}</Field>}
        <p className="text-sm text-slate-600 dark:text-slate-400">This lowers what {sale.customerName} still has to pay.  No money moves.</p>
        <ErrorNote error={run.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={run.isPending}>Apply</Button></div>
      </form>
      {closed.dialog}
    </Dialog>
  )
}

function RemoveDialog({ applied, onClose }: { applied: Sale['applied'][number]; onClose: () => void }) {
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const run = useMutation({
    mutationFn: () => closed.run((overrideReason) => unwrap(api.POST('/api/applied-credits/{id}/remove', { params: { path: { id: applied.id } }, body: { overrideReason } })),
      () => { void client.invalidateQueries(); onClose() }),
  })
  return (
    <Dialog title="Take this off the invoice?" onClose={onClose}>
      <div className="space-y-4 text-sm">
        <p>{formatMoney(applied.amount)} goes back to being owed on the invoice.  It's kept as credit the customer can still use.</p>
        <ErrorNote error={run.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Keep it</Button><Button variant="danger" disabled={run.isPending} onClick={() => run.mutate()}>Take it off</Button></div>
      </div>
      {closed.dialog}
    </Dialog>
  )
}
