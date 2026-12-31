import { useState } from 'react'
import { useMutation, useQueries, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { bankAccountsQuery, bankLinesQuery } from '../bank'
import { useClosedPeriod } from '../components/override'
import { EffectPreview } from '../components/preview'
import { Button, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { daysBetween, formatDate, formatMoney, parseAmount, toCents, today } from '../format'
import { describePayment, methodText, openInvoices, paymentsQuery, spreadOldestFirst } from '../payments'
import { accountsQuery, customersQuery } from '../queries'
import { salesQuery } from '../sales'
import { Answers, Caution, Finished, Step } from './frame'
import { refresh, useAnswers } from './saved'

type Method = Schemas['PaymentMethod']
/** @param lineId The line from the bank's file that is this payment, if there is one. */
interface Paid { step: number; customerId: number; amount: string; date: string; method: Method; reference: string; accountId: number; lineId: number; applied: Record<number, string> | null }
const guide = 'I got paid'

export function PaidGuide() {
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const customers = useQuery(customersQuery)
  const accounts = useQuery(accountsQuery)
  const invoices = useQuery(salesQuery('Invoice'))
  const payments = useQuery(paymentsQuery())
  const banks = useQuery(bankAccountsQuery)
  const imported = (banks.data ?? []).filter((b) => !b.isCard && b.toReview > 0)
  const lines = useQueries({ queries: imported.map((b) => bankLinesQuery(b.id, 'ToReview')) })
  const { answers: a, change, startOver } = useAnswers<Paid>('/guide/paid', { step: 0, customerId: 0, amount: '', date: today(), method: 'Check', reference: '', accountId: 0, lineId: 0, applied: null })
  const [saved, setSaved] = useState<{ waiting: boolean; left: number; name: string; amount: number } | null>(null)

  const cents = toCents(parseAmount(a.amount))
  const open = openInvoices(invoices.data ?? [], a.customerId)
  const applied = a.applied ?? spreadOldestFirst(open, cents)
  const shares = open.map((i) => ({ invoiceId: i.id, cents: toCents(parseAmount(applied[i.id] ?? '')) }))
  const left = cents - shares.reduce((n, s) => n + s.cents, 0)
  const used = shares.filter((s) => s.cents !== 0).map((s) => ({ invoiceId: s.invoiceId, amount: s.cents / 100 }))
  const funds = accounts.data?.find((x) => x.role === 'UndepositedFunds')?.id ?? 0
  const body = (overrideReason: string | null): Schemas['PaymentInput'] => ({ customerId: a.customerId, date: a.date, amount: cents / 100, method: a.method, reference: a.reference, accountId: a.accountId, memo: '', applied: used, version: 0, overrideReason })
  const customer = customers.data?.find((c) => c.id === a.customerId)
  const step = customer ? a.step : 0

  const look = useQuery({ queryKey: ['guide-paid', a], enabled: step === 4, gcTime: 0, staleTime: Infinity, retry: false, queryFn: () => unwrap(api.POST('/api/payments/preview', { params: { query: {} }, body: body(null) })) })
  const save = useMutation({
    mutationFn: () => closed.run(
      async (overrideReason) => a.lineId
        ? unwrap(api.POST('/api/bank/lines/{id}/payment', { params: { path: { id: a.lineId } }, body: { customerId: a.customerId, applied: used, overrideReason, method: a.method, reference: a.reference } }))
        : unwrap(api.POST('/api/payments', { body: body(overrideReason) })),
      () => { setSaved({ waiting: a.accountId === funds, left, name: customer!.name, amount: cents / 100 }); startOver(); void refresh(client) }),
  })

  const error = customers.error ?? accounts.error ?? invoices.error ?? payments.error ?? banks.error ?? lines.find((l) => l.error)?.error
  if (error) return <ErrorNote error={error} />
  if (!customers.data || !accounts.data || !invoices.data || !payments.data || !banks.data || lines.some((l) => l.isPending)) return <Loading />

  if (saved) return (
    <Finished title="Payment recorded" actions={<>
      {saved.waiting && <Link to="/deposits/new"><Button variant="primary">Record the deposit</Button></Link>}
      <Button onClick={() => setSaved(null)}>Record another</Button>
    </>}>
      <SuccessNote>{formatMoney(saved.amount)} from {saved.name}.</SuccessNote>
      {saved.waiting ? <p>It's in Undeposited Funds until it reaches the bank.  Once you've deposited it, record the deposit, together with any other checks you took in at the same time.</p> : <p>It's in your bank account.  There's nothing else to do.</p>}
      {saved.left > 0 && <p>{formatMoney(saved.left / 100)} is kept as credit for their next invoice.</p>}
    </Finished>
  )

  const frame = { guide, of: 5, at: step, onStartOver: startOver }
  const owes = (id: number) => openInvoices(invoices.data, id).reduce((n, i) => n + i.owed, 0) / 100

  if (step === 0) return (
    <Step {...frame} question="Who paid you?" next={{ run: () => change({ step: 1 }), disabled: !customer }}>
      <Field label="Customer">{(id) => (
        <select id={id} className="input" required value={customer ? a.customerId : ''} onChange={(e) => change({ step: 0, customerId: Number(e.target.value), applied: null, lineId: 0 })}>
          <option value="">Choose a customer</option>
          {customers.data.filter((c) => c.isActive || owes(c.id) > 0).map((c) => <option key={c.id} value={c.id}>{c.name}{owes(c.id) > 0 ? ` (owes ${formatMoney(owes(c.id))})` : ''}</option>)}
        </select>
      )}</Field>
    </Step>
  )

  if (step === 1) return (
    <Step {...frame} question="How much, and how did it come?" onBack={() => change({ step: 0 })} next={{ run: () => { if (cents > 0) change({ step: 2 }) } }}
      error={Number.isNaN(cents) ? "The amount isn't a number.  Use digits, such as 250.00." : null}>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Amount received" hint={open.length ? `${customer!.name} owes ${formatMoney(owes(a.customerId))}.` : undefined}>{(id) => <input id={id} className="input text-right" inputMode="decimal" required value={a.amount} onChange={(e) => change({ amount: e.target.value, applied: null, lineId: 0 })} />}</Field>
        <Field label="Date received">{(id) => <input id={id} type="date" className="input" required value={a.date} onChange={(e) => change({ date: e.target.value, lineId: 0 })} />}</Field>
        <Field label="How">{(id) => <select id={id} className="input" value={a.method} onChange={(e) => change({ method: e.target.value as Method })}>{(Object.keys(methodText) as Method[]).map((m) => <option key={m} value={m}>{methodText[m]}</option>)}</select>}</Field>
        <Field label={a.method === 'Check' ? 'Check number (optional)' : 'Reference (optional)'}>{(id) => <input id={id} className="input" maxLength={40} value={a.reference} onChange={(e) => change({ reference: e.target.value })} />}</Field>
      </div>
    </Step>
  )

  if (step === 2) {
    const onPaper = a.method === 'Check' || a.method === 'Cash'
    const found = lines.flatMap((q, i) => (q.data ?? []).map((l) => ({ ...l, accountId: imported[i].id }))).filter((l) => toCents(l.amount) === cents).sort((x, y) => Math.abs(daysBetween(a.date, x.date)) - Math.abs(daysBetween(a.date, y.date))).slice(0, 3)
    const waiting = { key: 'funds', label: onPaper ? 'I still have it, or I\'m about to deposit it' : 'It isn\'t in the bank yet', note: 'It waits in Undeposited Funds until you record the deposit.', pick: () => change({ step: 3, accountId: funds, lineId: 0 }) }
    const inBank = banks.data.filter((b) => !b.isCard && accounts.data.some((x) => x.id === b.id && x.isActive)).map((b) => ({ key: b.id, label: `It's in ${b.name}`, note: found.length ? 'But it isn\'t one of the bank lines above.' : 'It went straight in, by itself.', pick: () => change({ step: 3, accountId: b.id, lineId: 0 }) }))
    return (
      <Step {...frame} question="Where is the money now?" onBack={() => change({ step: 1 })}
        why={found.length ? 'The first choice is from a bank file you imported.  Choosing it links the two, so nothing is counted twice.' : undefined}>
        <Answers items={[
          ...found.map((l) => ({ key: `line${l.id}`, label: `It's this line from ${banks.data.find((b) => b.id === l.accountId)?.name ?? 'the bank'}`, note: `${l.description}, ${formatDate(l.date)}`, right: formatMoney(l.amount), pick: () => change({ step: 3, accountId: l.accountId, lineId: l.id, date: l.date }) })),
          ...(onPaper ? [waiting, ...inBank] : [...inBank, waiting]),
        ]} />
      </Step>
    )
  }

  if (step === 3) return (
    <Step {...frame} question="Which invoices does it pay?" onBack={() => change({ step: 2 })} next={{ run: () => change({ step: 4 }), disabled: Number.isNaN(left) || left < 0 }}
      why={open.length ? 'The oldest come first.  Change the amounts if they told you otherwise.' : undefined}>
      {open.length === 0 && <p className="text-sm">{customer!.name} has no unpaid invoices.  If you haven't billed for this yet, <Link className="font-medium underline underline-offset-2" to="/guide/bill">make the invoice first</Link>.  Otherwise it's kept as credit for their next one.</p>}
      <div className="space-y-3">{open.map((i) => (
        <label key={i.id} className="flex flex-wrap items-center gap-3 text-sm"><span className="min-w-48 flex-1"><span className="font-medium">Invoice {i.number}</span>, {formatDate(i.date)}, owes {formatMoney(i.owed / 100)}</span>
          <input className="input max-w-32 text-right" inputMode="decimal" value={applied[i.id] ?? ''} onChange={(e) => change({ applied: { ...applied, [i.id]: e.target.value } })} /></label>
      ))}</div>
      {Number.isNaN(left) && <ErrorNote error="An amount isn't a number.  Use digits, such as 250.00." />}
      {open.length > 0 && left > 0 && <p className="text-sm">{formatMoney(left / 100)} isn't for an invoice.  It will be kept as credit for {customer!.name}.</p>}
      {left < 0 && <ErrorNote error={`That's ${formatMoney(-left / 100)} more than was received.`} />}
    </Step>
  )

  const same = payments.data.find((p) => !p.isVoid && p.customerId === a.customerId && toCents(p.amount) === cents && Math.abs(daysBetween(p.date, a.date)) <= 14)
  return (
    <Step {...frame} question="Does this look right?" onBack={() => change({ step: 3 })} next={{ label: 'Record the payment', run: () => save.mutate(), busy: save.isPending, disabled: !look.data }} error={look.error ?? save.error} outside={closed.dialog}>
      {same && <Caution>You already recorded {formatMoney(same.amount)} from {same.customerName} on {formatDate(same.date)} ({describePayment(same)}).  Is this a different one?  <Link className="font-semibold underline" to="/payments/$id" params={{ id: String(same.id) }}>Look at it</Link></Caution>}
      <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-1 text-sm">
        <dt>From</dt><dd className="font-medium">{customer!.name}</dd>
        <dt>Amount</dt><dd className="font-medium">{formatMoney(cents / 100)}, {describePayment(a)}</dd>
        <dt>Date</dt><dd className="font-medium">{formatDate(a.date)}</dd>
        <dt>Now in</dt><dd className="font-medium">{accounts.data.find((x) => x.id === a.accountId)?.name}</dd>
        <dt>For</dt><dd className="font-medium">{[...shares.filter((s) => s.cents > 0).map((s) => `Invoice ${open.find((i) => i.id === s.invoiceId)!.number}, ${formatMoney(s.cents / 100)}`), ...(left > 0 ? [`Credit, ${formatMoney(left / 100)}`] : [])].join('; ')}</dd>
      </dl>
      {look.data ? <EffectPreview lines={look.data} note={a.lineId ? 'The line from your bank will be matched to it.' : undefined} /> : look.isPending && <Loading />}
    </Step>
  )
}
