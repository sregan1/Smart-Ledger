import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { formatMoney, parseAmount, today } from '../format'
import { methodText } from '../payments'
import { accountsQuery } from '../queries'
import { useClosedPeriod } from './override'
import { EffectPreview } from './preview'
import { Button, Dialog, ErrorNote, Field, Loading } from './ui'

interface Credit { id: number; date: string; left: number; customerName: string; isPayment: boolean }

/** Gives unused credit back to the customer as money. */
export function RefundDialog({ credit, onClose }: { credit: Credit; onClose: () => void }) {
  const accounts = useQuery(accountsQuery)
  return (
    <Dialog title={`Refund ${credit.customerName}`} onClose={onClose}>
      <ErrorNote error={accounts.error} />
      {accounts.data ? <Form credit={credit} onClose={onClose} accounts={accounts.data.filter((a) => a.isActive && (a.type === 'Bank' || a.type === 'CreditCard'))} /> : accounts.isPending && <Loading />}
    </Dialog>
  )
}

function Form({ credit, accounts, onClose }: { credit: Credit; accounts: Schemas['AccountInfo'][]; onClose: () => void }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const closed = useClosedPeriod()
  const [form, setForm] = useState({
    amount: credit.left.toFixed(2), date: today() > credit.date ? today() : credit.date, method: 'Check' as Schemas['PaymentMethod'], reference: '', accountId: accounts.find((a) => a.type === 'Bank')?.id ?? 0, memo: '',
  })
  const body = (overrideReason: string | null): Schemas['RefundInput'] => {
    const amount = parseAmount(form.amount)
    if (Number.isNaN(amount)) throw new Error("The amount isn't a number.  Use digits, such as 250.00.")
    return { ...form, amount, creditId: credit.id, overrideReason }
  }
  const preview = useMutation({ mutationFn: async () => unwrap(api.POST('/api/refunds/preview', { body: body(null) })) })
  const save = useMutation({
    mutationFn: async () => {
      let saved: Schemas['RefundInfo']
      await closed.run(async (reason) => { saved = await unwrap(api.POST('/api/refunds', { body: body(reason) })) },
        () => { void client.invalidateQueries(); onClose(); void navigate({ to: '/refunds/$id', params: { id: String(saved.id) } }) })
    },
  })
  const change = (patch: Partial<typeof form>) => { preview.reset(); save.reset(); setForm({ ...form, ...patch }) }
  return (
    <>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <p className="text-sm">This records money you're giving back.  Send it yourself, by check or from your bank's website.</p>
        <Field label="Amount" hint={`Up to ${formatMoney(credit.left)} is unused.`}>{(id) => <input id={id} className="input text-right" inputMode="decimal" required value={form.amount} onChange={(e) => change({ amount: e.target.value })} />}</Field>
        <Field label="Date paid">{(id) => <input id={id} className="input" type="date" required min={credit.date} value={form.date} onChange={(e) => change({ date: e.target.value })} />}</Field>
        <div className="grid grid-cols-2 gap-3">
          <Field label="How you paid it">{(id) => (
            <select id={id} className="input" value={form.method} onChange={(e) => change({ method: e.target.value as Schemas['PaymentMethod'] })}>
              {(Object.keys(methodText) as Schemas['PaymentMethod'][]).map((m) => <option key={m} value={m}>{methodText[m]}</option>)}
            </select>
          )}</Field>
          <Field label={form.method === 'Check' ? 'Check number' : 'Reference'}>{(id) => <input id={id} className="input" maxLength={40} value={form.reference} onChange={(e) => change({ reference: e.target.value })} />}</Field>
        </div>
        <Field label="Paid from">{(id) => (
          <select id={id} className="input" required value={form.accountId || ''} onChange={(e) => change({ accountId: Number(e.target.value) })}>
            <option value="">Choose an account</option>
            {accounts.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}
          </select>
        )}</Field>
        <Field label="Note (optional)">{(id) => <input id={id} className="input" value={form.memo} onChange={(e) => change({ memo: e.target.value })} />}</Field>
        {preview.data && <EffectPreview lines={preview.data} note={credit.isPayment ? "Your profit doesn't change, because this money was never counted as income." : 'On cash-basis reports, this is when the credit memo lowers your income.'} />}
        <ErrorNote error={preview.error ?? save.error} />
        <div className="flex flex-wrap justify-end gap-2">
          <Button className="mr-auto" disabled={preview.isPending} onClick={() => preview.mutate()}>What will this do?</Button>
          <Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending}>Save refund</Button>
        </div>
      </form>
      {closed.dialog}
    </>
  )
}
