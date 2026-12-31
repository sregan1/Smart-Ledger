import { useState } from 'react'
import { useMutation, useQueries, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { bankAccountsQuery, bankLinesQuery } from '../bank'
import { useClosedPeriod } from '../components/override'
import { EffectPreview } from '../components/preview'
import { Button, EmptyState, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { daysBetween, formatDate, formatMoney, parseAmount, toCents, today } from '../format'
import { transfersQuery } from '../spending'
import { Answers, Caution, Finished, Step } from './frame'
import { refresh, useAnswers } from './saved'

interface Card { step: number; cardId: number; fromId: number; all: boolean; amount: string; date: string; useLine: boolean }
const guide = 'Pay my credit card'

export function CardGuide() {
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const accounts = useQuery(bankAccountsQuery)
  const transfers = useQuery(transfersQuery)
  const { answers: a, change, startOver } = useAnswers<Card>('/guide/card', { step: 0, cardId: 0, fromId: 0, all: true, amount: '', date: today(), useLine: true })
  const [saved, setSaved] = useState<{ amount: number; card: string; toReview: number } | null>(null)
  const cards = (accounts.data ?? []).filter((x) => x.isCard)
  const banks = (accounts.data ?? []).filter((x) => !x.isCard)
  const card = cards.find((x) => x.id === a.cardId)
  const from = banks.find((x) => x.id === a.fromId) ?? banks[0]
  const step = card ? a.step : 0
  const imported = [from, card].filter((x) => x !== undefined).filter((x) => x.toReview > 0)
  const lines = useQueries({ queries: imported.map((x) => bankLinesQuery(x.id, 'ToReview')) })

  const owed = card ? toCents(card.bookBalance) : 0
  const all = a.all && owed > 0
  const cents = all ? owed : toCents(parseAmount(a.amount))
  // Money out of the bank, or money in on the card.  Whichever was imported.  The bank's date is the right one.
  const line = lines.flatMap((q, i) => (q.data ?? []).map((l) => ({ ...l, accountId: imported[i].id }))).filter((l) => (l.accountId === from?.id ? -toCents(l.amount) : toCents(l.amount)) === cents && Math.abs(daysBetween(a.date, l.date)) <= 10)
    .sort((x, y) => Number(y.accountId === from?.id) - Number(x.accountId === from?.id) || Math.abs(daysBetween(a.date, x.date)) - Math.abs(daysBetween(a.date, y.date)))[0]
  const use = a.useLine ? line : undefined
  const body = (overrideReason: string | null): Schemas['TransferInput'] => ({ date: use?.date ?? a.date, fromAccountId: from!.id, toAccountId: card!.id, amount: cents / 100, reference: '', memo: `Payment to ${card!.name}`, version: 0, overrideReason })
  const loading = lines.some((l) => l.isPending)
  const look = useQuery({ queryKey: ['guide-card', from?.id, card?.id, cents, use?.id, a.date], enabled: step === 2 && !loading && cents > 0, gcTime: 0, staleTime: Infinity, retry: false, queryFn: () => unwrap(api.POST('/api/transfers/preview', { body: body(null) })) })
  const save = useMutation({
    mutationFn: () => closed.run(
      async (overrideReason) => use
        ? unwrap(api.POST('/api/bank/lines/{id}/transfer', { params: { path: { id: use.id } }, body: { otherAccountId: use.accountId === card!.id ? from!.id : card!.id, memo: `Payment to ${card!.name}`, overrideReason } }))
        : unwrap(api.POST('/api/transfers', { body: body(overrideReason) })),
      () => { setSaved({ amount: cents / 100, card: card!.name, toReview: card!.toReview }); startOver(); void refresh(client) }),
  })

  const error = accounts.error ?? transfers.error ?? lines.find((l) => l.error)?.error
  if (error) return <ErrorNote error={error} />
  if (!accounts.data || !transfers.data || loading) return <Loading />
  if (cards.length === 0 || banks.length === 0) return <EmptyState title={cards.length === 0 ? 'No credit card yet' : 'No bank account yet'} action={<Link to="/accounts"><Button variant="primary">Chart of accounts</Button></Link>}>Add it to your chart of accounts first, then come back.</EmptyState>

  if (saved) return (
    <Finished title="Card payment recorded" actions={<Button onClick={() => setSaved(null)}>Pay another card</Button>}>
      <SuccessNote>{formatMoney(saved.amount)} to {saved.card}.</SuccessNote>
      <p>This only records it in your books.  If you haven't paid the card company yet, do that on their website or your bank's.</p>
      {saved.toReview > 0 && <p>{saved.card} still has {saved.toReview === 1 ? 'a line' : `${saved.toReview} lines`} to sort.  Its purchases count as spending once you say what each one was.  <Link className="font-medium underline underline-offset-2" to="/guide/bank">Sort them now</Link></p>}
    </Finished>
  )

  const frame = { guide, of: 3, at: step, onStartOver: startOver }
  const pickCard = (id: number) => change({ step: 1, cardId: id, useLine: true })
  if (step === 0) return (
    <Step {...frame} question="Which card did you pay?" why="Paying a card isn't an expense.  What you bought with it already counted when you recorded each purchase.  Counting the payment too would double your spending.">
      <Answers items={cards.map((c) => ({ key: c.id, label: c.name, note: c.bookBalance > 0 ? 'What you owe, in your books' : 'You owe nothing, in your books', right: formatMoney(c.bookBalance), pick: () => pickCard(c.id) }))} />
    </Step>
  )

  if (step === 1) return (
    <Step {...frame} question="How much, and from where?" onBack={() => change({ step: 0 })} next={{ run: () => { if (cents > 0) change({ step: 2 }) } }} error={Number.isNaN(cents) ? "The amount isn't a number.  Use digits, such as 500.00." : null}>
      {owed <= 0 && <Caution>Your books say you don't owe anything on {card!.name}.  You may still have purchases to record or sort.  You can record the payment first and do that after.</Caution>}
      <fieldset className="space-y-2 text-sm"><legend className="mb-1 font-medium">Amount</legend>
        {owed > 0 && <label className="flex items-center gap-2"><input type="radio" name="amount" checked={all} onChange={() => change({ all: true })} /> Everything I owe now, {formatMoney(owed / 100)}</label>}
        {owed > 0 && <label className="flex items-center gap-2"><input type="radio" name="amount" checked={!all} onChange={() => change({ all: false })} /> Another amount, such as the statement balance</label>}
      </fieldset>
      <div className="grid gap-4 sm:grid-cols-3">
        {!all && <Field label="Amount paid">{(id) => <input id={id} className="input text-right" inputMode="decimal" required value={a.amount} onChange={(e) => change({ amount: e.target.value, useLine: true })} />}</Field>}
        <Field label="From">{(id) => <select id={id} className="input" value={from!.id} onChange={(e) => change({ fromId: Number(e.target.value), useLine: true })}>{banks.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</select>}</Field>
        <Field label="Date paid">{(id) => <input id={id} type="date" className="input" required value={a.date} onChange={(e) => change({ date: e.target.value })} />}</Field>
      </div>
    </Step>
  )

  const when = use?.date ?? a.date
  const same = transfers.data.find((t) => !t.isVoid && t.toAccountId === card!.id && toCents(t.amount) === cents && Math.abs(daysBetween(t.date, when)) <= 10)
  return (
    <Step {...frame} question="Does this look right?" onBack={() => change({ step: 1 })} next={{ label: 'Record the payment', run: () => save.mutate(), busy: save.isPending, disabled: !look.data }} error={look.error ?? save.error} outside={closed.dialog}>
      {same && <Caution>You already recorded {formatMoney(same.amount)} to {same.toName} on {formatDate(same.date)}.  If this is the same payment, stop here.</Caution>}
      <p className="text-sm"><b>{formatMoney(cents / 100)}</b> from <b>{from!.name}</b> to <b>{card!.name}</b> on <b>{formatDate(when)}</b>.</p>
      {line && <label className="flex items-start gap-2 text-sm"><input type="checkbox" className="mt-1" checked={a.useLine} onChange={(e) => change({ useLine: e.target.checked })} /><span>This is the line already waiting from your {line.accountId === card!.id ? 'card' : 'bank'}: <b>{line.description}</b>, {formatDate(line.date)}.<span className="block text-slate-600 dark:text-slate-400">Leave this ticked so it's matched, and you aren't asked about it again.</span></span></label>}
      {look.data ? <EffectPreview lines={look.data} /> : look.isPending && <Loading />}
    </Step>
  )
}
