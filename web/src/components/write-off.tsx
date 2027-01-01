import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { formatMoney, parseAmount, today } from '../format'
import { useClosedPeriod } from './override'
import { EffectPreview } from './preview'
import { Button, Dialog, ErrorNote, Field } from './ui'

/** Gives up on what's left of an invoice. */
export function WriteOffDialog({ invoice, onClose }: { invoice: { id: number; number: string; customerName: string; balance: number; hasTax?: boolean }; onClose: () => void }) {
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const [date, setDate] = useState(today())
  const [note, setNote] = useState('')
  const path = { params: { path: { id: invoice.id } } }
  const body = (overrideReason: string | null): Schemas['UncollectedInput'] => ({ date, amount: invoice.balance, note, overrideReason })
  const preview = useMutation({ mutationFn: () => unwrap(api.POST('/api/invoices/{id}/write-off/preview', { ...path, body: body(null) })) })
  const save = useMutation({
    mutationFn: () => closed.run((reason) => unwrap(api.POST('/api/invoices/{id}/write-off', { ...path, body: body(reason) })), () => { void client.invalidateQueries(); onClose() }),
  })
  const changed = () => { preview.reset(); save.reset() }
  return (
    <Dialog title={`Write off invoice ${invoice.number}`} onClose={onClose}>
      <form className="space-y-4 text-sm" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <p>Use this when you've given up on being paid.  The {formatMoney(invoice.balance)} that {invoice.customerName} still owes goes to zero, and the invoice stays on file.</p>
        <ul className="list-disc space-y-1 pl-5">
          <li><b>Cash-basis reports don't change.</b>  That money never counted as income, because it never arrived.  So there's nothing to deduct, either.</li>
          <li>On accrual reports, your income goes down by what you write off, on the date below.</li>
          {invoice.hasTax && <li>It also takes back the sales tax on the unpaid part.  Ask your accountant whether your state allows that.</li>}
          <li>If they pay after all, undo it, then record the payment.</li>
        </ul>
        <Field label="Date" hint="Usually today.">{(id) => <input id={id} className="input" type="date" required max={today()} value={date} onChange={(e) => { setDate(e.target.value); changed() }} />}</Field>
        <Field label="Why (optional)" hint="Only for your records, such as &quot;Went out of business.&quot;">{(id) => <input id={id} className="input" maxLength={500} value={note} onChange={(e) => { setNote(e.target.value); changed() }} />}</Field>
        {preview.data && <EffectPreview lines={preview.data} note="On cash-basis reports, these amounts cancel out with the unpaid invoice, so nothing changes." />}
        <ErrorNote error={preview.error ?? save.error} />
        <div className="flex flex-wrap justify-end gap-2">
          <Button className="mr-auto" disabled={preview.isPending} onClick={() => preview.mutate()}>What will this do?</Button>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="primary" disabled={save.isPending}>Write it off</Button>
        </div>
      </form>
      {closed.dialog}
    </Dialog>
  )
}

/** Works out a late fee, then opens it as a new invoice to check. */
export function LateFeeDialog({ invoice, onClose }: { invoice: { id: number; number: string; balance: number }; onClose: () => void }) {
  const navigate = useNavigate()
  const [amount, setAmount] = useState('')
  const [error, setError] = useState<Error | null>(null)
  const usual = Math.round(invoice.balance * 1.5) / 100
  const go = () => {
    const value = parseAmount(amount)
    if (Number.isNaN(value) || value <= 0) { setError(new Error('Enter the fee as an amount above zero, such as 25.00.')); return }
    void navigate({ to: '/invoices/new', search: { fee: invoice.id, amount: value } })
  }
  return (
    <Dialog title="Add a late fee" onClose={onClose}>
      <form className="space-y-4 text-sm" onSubmit={(e) => { e.preventDefault(); go() }}>
        <p>The fee goes on its own new invoice that names invoice {invoice.number}.  The original stays as your customer has it, and payments you've already counted don't move.</p>
        <p>Charge one only if your agreement with the customer says you can.  Some states limit the amount.</p>
        <Field label="Late fee" hint={`1.5% of the ${formatMoney(invoice.balance)} still owed is ${formatMoney(usual)}.`}>{(id) => <input id={id} className="input text-right" inputMode="decimal" required value={amount} onChange={(e) => { setAmount(e.target.value); setError(null) }} />}</Field>
        <ErrorNote error={error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary">Next: check the invoice</Button></div>
      </form>
    </Dialog>
  )
}
