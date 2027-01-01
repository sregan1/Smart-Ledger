import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { EmailDialog } from '../components/email'
import { useClosedPeriod } from '../components/override'
import { EffectPreview } from '../components/preview'
import { shareInput, ShareFields, type Share } from '../components/share'
import { Button, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { addDays, formatDate, formatMoney, parseNumber, today } from '../format'
import { CustomerForm } from '../pages/customers'
import { SaleEditor } from '../pages/sales-editor'
import { accountsQuery, companyQuery, customersQuery, servicesQuery, termsQuery } from '../queries'
import { billToFor, estimateQuery, estimatesQuery, previewPdf, saleCalls, usualIncome, type SalesInput, type SaleStart } from '../sales'
import { formatTime } from '../time'
import { Answers, Caution, Finished, Step } from './frame'
import { refresh, useAnswers } from './saved'

interface Typed { serviceId: number; description: string; quantity: string; rate: string }
type Source = 'work' | 'typed' | `fee:${number}` | `estimate:${number}`
interface Bill { step: number; customerId: number; source: Source; share: Share; typed: Typed[]; start: SaleStart | null; date: string; termName: string; dueDate: string }
const blank: Typed = { serviceId: 0, description: '', quantity: '1', rate: '' }
const everything: Share = { part: 'all', value: '' }
const quiet = 'text-slate-600 dark:text-slate-400'
const guide = 'Bill a customer'

export function BillGuide() {
  const client = useQueryClient()
  const customers = useQuery(customersQuery)
  const company = useQuery(companyQuery)
  const accounts = useQuery(accountsQuery)
  const services = useQuery(servicesQuery)
  const terms = useQuery(termsQuery)
  const estimates = useQuery(estimatesQuery)
  const unbilled = useQuery({ queryKey: ['unbilled'], queryFn: () => unwrap(api.GET('/api/unbilled')) })
  const { answers: a, change, startOver } = useAnswers<Bill>('/guide/bill', { step: 0, customerId: 0, source: 'typed', share: everything, typed: [blank], start: null, date: today(), termName: '', dueDate: '' })
  const estimateId = a.source.startsWith('estimate:') ? Number(a.source.slice(9)) : 0
  const chosen = useQuery({ ...estimateQuery(estimateId), enabled: estimateId > 0 })
  const [adding, setAdding] = useState(false)
  const [editing, setEditing] = useState(false)
  const [saved, setSaved] = useState<Schemas['SaleInfo'] | null>(null)
  const [emailing, setEmailing] = useState(false)
  const [sentTo, setSentTo] = useState('')

  /** Works out the invoice lines, then goes on to the dates. */
  const draft = useMutation({
    mutationFn: async (source: Source): Promise<SaleStart> => {
      const [kind, n] = source.split(':')
      const customerId = a.customerId
      if (kind === 'typed') {
        const used = a.typed.filter((l) => l.serviceId || l.description.trim() || l.rate.trim())
        if (used.length === 0) throw new Error('Say what you did, and what it costs.')
        const lines = used.map((l) => {
          const [quantity, rate] = [parseNumber(l.quantity), parseNumber(l.rate)]
          if (Number.isNaN(quantity) || Number.isNaN(rate)) throw new Error('A quantity or rate is blank or isn\'t a number.  Use digits, such as 1.5 or 185.00.')
          if (!l.description.trim()) throw new Error('Describe each line, so your customer knows what it\'s for.')
          const s = services.data!.find((x) => x.id === l.serviceId)
          return { serviceId: s?.id ?? null, description: l.description, quantity, rate, accountId: s?.incomeAccountId ?? usualIncome(accounts.data!), taxable: (s?.taxable ?? false) && company.data!.salesTaxPercent > 0, isFee: false }
        })
        return { customerId, lines }
      }
      if (kind === 'estimate') {
        const d = await unwrap(api.POST('/api/estimates/{id}/draft', { params: { path: { id: Number(n) } }, body: shareInput(a.share) }))
        return { customerId, lines: d.lines, estimateId: d.estimateId, taxPercent: d.taxPercent, tax: d.tax, poNumber: d.poNumber, own: d.own }
      }
      const w = unbilled.data!.find((x) => x.customerId === customerId)!
      const lines = await unwrap(api.POST('/api/unbilled/draft', { body: kind === 'fee'
        ? { customerId, detail: 'Service', timeIds: [], costIds: [], extras: [], fees: [{ projectId: Number(n), ...shareInput(a.share) }] }
        : { customerId, detail: 'Service', timeIds: w.time.map((t) => t.id), costIds: w.costs.map((c) => c.id), fees: [], extras: w.extras.filter((x) => x.isOver).map((x) => ({ projectId: x.projectId, month: x.month })) } }))
      return { customerId, lines }
    },
    onSuccess: (start) => {
      const c = customers.data!.find((x) => x.id === a.customerId)!
      const term = terms.data!.find((t) => t.name === (a.termName || c.termName))
      change({ step: 3, start, termName: term?.name ?? '', dueDate: a.dueDate || addDays(a.date, term?.dueDays ?? 0) })
    },
  })

  const error = customers.error ?? company.error ?? accounts.error ?? services.error ?? terms.error ?? estimates.error ?? unbilled.error ?? chosen.error
  if (error) return <ErrorNote error={error} />
  if (!customers.data || !company.data || !accounts.data || !services.data || !terms.data || !estimates.data || !unbilled.data) return <Loading />

  if (saved) return (
    <Finished title={sentTo ? 'Invoice sent' : `Invoice ${saved.number} is saved`} actions={<>
      {!sentTo && <Button variant="primary" onClick={() => setEmailing(true)}>Email it</Button>}
      <Link to="/invoices/$id" params={{ id: String(saved.id) }}><Button>Open the invoice</Button></Link>
      <Button onClick={() => { setSaved(null); setSentTo('') }}>Bill someone else</Button>
    </>}>
      {sentTo ? <SuccessNote>Sent to {sentTo}.</SuccessNote> : <p>It hasn't been sent yet.  It will wait on Home until you email it or mark it as sent.</p>}
      <p>{saved.customerName} owes you {formatMoney(saved.total)}, due {formatDate(saved.dueDate)}.  When the money comes in, choose <b>I got paid</b>.</p>
      {emailing && <EmailDialog kind="Invoice" id={saved.id} onClose={() => setEmailing(false)} onSent={(to) => { setEmailing(false); setSentTo(to) }} />}
    </Finished>
  )

  const customer = customers.data.find((c) => c.id === a.customerId)
  const step = customer ? a.step : 0
  const work = unbilled.data.find((w) => w.customerId === a.customerId)
  const hasWork = !!work && work.time.length + work.costs.length + work.extras.filter((x) => x.isOver).length > 0
  const accepted = estimates.data.filter((e) => e.customerId === a.customerId && e.status === 'Accepted' && e.left > 0)
  const isMore = hasWork || !!work?.fees.length || accepted.length > 0
  const frame = { guide, of: 5, at: step, onStartOver: startOver }
  // Different work needs its lines and dates worked out again.
  const pick = (source: Source) => { draft.reset(); change({ step: 2, source, share: everything, start: null }) }

  if (editing && a.start) return <SaleEditor kind="Invoice" start={{ ...a.start, date: a.date, dueDate: a.dueDate, termName: a.termName }} onBack={() => setEditing(false)} onSaved={startOver} />

  if (step === 0) return (
    <Step {...frame} question="Who is it for?" next={{ run: () => (isMore ? change({ step: 1 }) : pick('typed')), disabled: !customer }}
      outside={adding && <CustomerForm customer={null} onClose={() => setAdding(false)} onSaved={(c) => change({ step: 0, customerId: c.id, termName: '', dueDate: '' })} />}>
      <Field label="Customer">{(id) => (
        <div className="flex gap-2">
          <select id={id} className="input min-w-0" required value={customer ? a.customerId : ''} onChange={(e) => change({ step: 0, customerId: Number(e.target.value), termName: '', dueDate: '' })}>
            <option value="">{customers.data.length === 0 ? 'Add your first customer' : 'Choose a customer'}</option>
            {customers.data.filter((c) => c.isActive).map((c) => { const w = unbilled.data.find((x) => x.customerId === c.id); return <option key={c.id} value={c.id}>{c.name}{w && w.total > 0 ? ` (${formatMoney(w.total)} of work waiting)` : ''}</option> })}
          </select>
          <Button aria-label="Add a customer" onClick={() => setAdding(true)}>Add</Button>
        </div>
      )}</Field>
    </Step>
  )

  if (step === 1) return (
    <Step {...frame} question="What are you billing for?" onBack={() => change({ step: 0 })}>
      <Answers items={[
        ...(hasWork ? [{ key: 'work', label: 'Work waiting to be billed', right: formatMoney(work.total), pick: () => pick('work'),
          note: [work.time.length && `${formatTime(work.time.reduce((n, t) => n + t.minutes, 0))} of time`, work.costs.length && `${work.costs.length} ${work.costs.length === 1 ? 'cost' : 'costs'} to pass on`, work.extras.some((x) => x.isOver) && 'extra retainer hours'].filter(Boolean).join(', ') }] : []),
        ...(work?.fees ?? []).map((f) => ({ key: `fee:${f.projectId}`, label: `The fixed fee for ${f.projectName}`, note: `Of ${formatMoney(f.fee)} agreed`, right: `${formatMoney(f.left)} left`, pick: () => pick(`fee:${f.projectId}`) })),
        ...accepted.map((e) => ({ key: `estimate:${e.id}`, label: `Estimate ${e.number}`, note: `Of ${formatMoney(e.total)} they accepted`, right: `${formatMoney(e.left)} left`, pick: () => pick(`estimate:${e.id}`) })),
        { key: 'typed', label: 'Something else', note: 'Type in what you did and what it costs.', pick: () => pick('typed') },
      ]} />
    </Step>
  )

  if (step === 2) {
    const [kind, n] = a.source.split(':')
    const back = () => { draft.reset(); change({ step: isMore ? 1 : 0 }) }
    const next = { run: () => draft.mutate(a.source), busy: draft.isPending }
    const fee = work?.fees.find((f) => f.projectId === Number(n))
    const estimate = accepted.find((e) => e.id === Number(n))
    if (kind === 'fee' && fee) return (
      <Step {...frame} question="How much of it do you want to bill?" onBack={back} next={next} error={draft.error}
        why="You can bill it in stages.  For the last one, choose all that's left, so the invoices add up exactly.">
        <ShareFields share={a.share} onChange={(share) => { draft.reset(); change({ share }) }} what="fee" total={fee.fee} left={fee.left} started={fee.billed > 0} />
      </Step>
    )
    if (kind === 'estimate' && estimate) return !chosen.data ? <Loading /> : (
      <Step {...frame} question="How much of it do you want to bill?" onBack={back} next={next} error={draft.error}
        why="You can bill it in stages.  For the last one, choose all that's left, so the invoices add up exactly.">
        <ShareFields share={a.share} onChange={(share) => { draft.reset(); change({ share }) }} what="estimate" total={chosen.data.subtotal} left={estimate.left} started={estimate.invoiced > 0} tax />
      </Step>
    )
    if (kind === 'work' && work) return (
      <Step {...frame} question="Bill all of this?" onBack={back} next={{ ...next, label: 'Yes, bill all of it' }} error={draft.error} why="These are the hours and costs you haven't put on an invoice yet.">
        <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">
          {work.time.map((t) => <li key={`t${t.id}`} className="flex gap-3 py-1.5"><span className="whitespace-nowrap">{formatDate(t.date)}</span><span className="min-w-0">{[t.projectName, t.serviceName, t.notes].filter(Boolean).join(', ')}</span><span className="ml-auto tabular-nums">{formatTime(t.minutes)}</span></li>)}
          {work.costs.map((c) => <li key={`c${c.id}`} className="flex gap-3 py-1.5"><span>{c.description}</span><span className="ml-auto tabular-nums">{formatMoney(c.amount)}</span></li>)}
          {work.extras.filter((x) => x.isOver).map((x) => <li key={`x${x.projectId}${x.month}`} className="flex gap-3 py-1.5"><span>{x.projectName}, hours beyond the retainer</span><span className="ml-auto tabular-nums">{formatMoney(x.amount)}</span></li>)}
        </ul>
        {work.time.some((t) => t.rate === 0) && <Caution>Some of this time has no rate, so it comes to $0.00.  Set a rate on the project first, or choose a service for the time.</Caution>}
        <p className="text-sm">Only some of it?  <Link className="font-medium underline underline-offset-2" to="/unbilled" search={{ customer: a.customerId }}>Choose which ones</Link> instead.</p>
      </Step>
    )
    const set = (i: number, patch: Partial<Typed>) => { draft.reset(); change({ typed: a.typed.map((l, at) => (at === i ? { ...l, ...patch } : l)) }) }
    return (
      <Step {...frame} question="What did you do?" why="For hourly work, enter the hours and your rate.  For a flat price, leave the quantity at 1." onBack={back} next={{ ...next, run: () => { change({ source: 'typed' }); draft.mutate('typed') } }} error={draft.error}>
        {a.typed.map((l, i) => (
          <fieldset key={i} className="grid gap-3 border-b border-slate-100 pb-4 last:border-0 last:pb-0 sm:grid-cols-[1fr_7rem_7rem] dark:border-slate-800">
            <legend className="sr-only">Line {i + 1}</legend>
            {services.data.some((s) => s.isActive) && <label className="text-sm font-medium sm:col-span-3">Service (optional)<select className="input mt-1" value={l.serviceId || ''} onChange={(e) => {
              const s = services.data.find((x) => x.id === Number(e.target.value))
              set(i, s ? { serviceId: s.id, description: s.description || s.name, rate: String(s.rate) } : { serviceId: 0 })
            }}><option value="">None</option>{services.data.filter((s) => s.isActive || s.id === l.serviceId).map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select></label>}
            <label className="text-sm font-medium">Description<input className="input mt-1" value={l.description} placeholder="Such as: March consulting" onChange={(e) => set(i, { description: e.target.value })} /></label>
            <label className="text-sm font-medium">Quantity<input className="input mt-1 text-right" inputMode="decimal" value={l.quantity} onChange={(e) => set(i, { quantity: e.target.value })} /></label>
            <label className="text-sm font-medium">Rate<input className="input mt-1 text-right" inputMode="decimal" value={l.rate} onChange={(e) => set(i, { rate: e.target.value })} /></label>
            {a.typed.length > 1 && <button type="button" className="justify-self-start text-sm underline underline-offset-2" onClick={() => { draft.reset(); change({ typed: a.typed.filter((_, at) => at !== i) }) }}>Remove this line</button>}
          </fieldset>
        ))}
        <button type="button" className="text-sm underline underline-offset-2" onClick={() => change({ typed: [...a.typed, blank] })}>Add another line</button>
      </Step>
    )
  }

  if (step === 3 || !a.start) {
    const due = (date: string, termName: string) => { const t = terms.data.find((x) => x.name === termName); return t && date ? addDays(date, t.dueDays) : a.dueDate }
    return (
      <Step {...frame} at={3} question="When is it due?" onBack={() => change({ step: 2 })} next={{ run: () => change({ step: 4 }), disabled: !a.start }}>
        <div className="grid gap-4 sm:grid-cols-3">
          <Field label="Invoice date">{(id) => <input id={id} type="date" className="input" required value={a.date} onChange={(e) => change({ date: e.target.value, dueDate: due(e.target.value, a.termName) })} />}</Field>
          <Field label="Terms">{(id) => <select id={id} className="input" value={a.termName} onChange={(e) => change({ termName: e.target.value, dueDate: due(a.date, e.target.value) })}><option value="">Choose a date</option>{terms.data.map((t) => <option key={t.id} value={t.name}>{t.name}</option>)}</select>}</Field>
          <Field label="Due date">{(id) => <input id={id} type="date" className="input" required min={a.date} value={a.dueDate} onChange={(e) => change({ dueDate: e.target.value, termName: '' })} />}</Field>
        </div>
      </Step>
    )
  }

  const { start } = a
  const body: SalesInput = {
    customerId: a.customerId, number: '', date: a.date, dueDate: a.dueDate, termName: a.termName, billTo: billToFor(customer!), message: company.data.invoiceMessage, version: 0,
    lines: start.lines, taxPercent: start.taxPercent ?? company.data.salesTaxPercent, tax: start.tax ?? null, estimateId: start.estimateId ?? null, showTime: false, poNumber: start.poNumber ?? '', own: start.own ?? {}, payLink: null,
  }
  return <Check frame={frame} body={body} onBack={() => change({ step: 3 })} onEdit={() => setEditing(true)} onSaved={(invoice, email) => { startOver(); void refresh(client); setSaved(invoice); setEmailing(email) }} />
}

/** Shows the invoice exactly as the customer will get it. */
function Check({ frame, body, onBack, onEdit, onSaved }: { frame: { guide: string; of: number; at: number; onStartOver: () => void }; body: SalesInput; onBack: () => void; onEdit: () => void; onSaved: (s: Schemas['SaleInfo'], email: boolean) => void }) {
  const closed = useClosedPeriod()
  const look = useQuery({ queryKey: ['guide-bill', body], gcTime: 0, staleTime: Infinity, retry: false, queryFn: async () => {
    const [pdf, effect, totals] = await Promise.all([previewPdf.Invoice(body), saleCalls.Invoice.preview(body), unwrap(api.POST('/api/sales/totals', { body: { lines: body.lines, taxPercent: body.taxPercent, tax: body.tax ?? null } }))])
    return { pdf, effect, totals }
  } })
  const save = useMutation({
    mutationFn: async (email: boolean) => {
      let invoice: Schemas['SaleInfo']
      await closed.run(async (overrideReason) => { invoice = await saleCalls.Invoice.create({ ...body, overrideReason }) }, () => onSaved(invoice, email))
    },
  })
  const d = look.data
  return (
    <Step {...frame} question="Does this look right?" why="This is exactly what your customer will get.  Nothing is saved yet." onBack={onBack} error={look.error ?? save.error} outside={closed.dialog}>
      {look.isPending && <Loading />}
      {d && <>
        <p className="text-lg font-semibold">Total {formatMoney(d.totals.total)}<span className={`text-sm font-normal ${quiet}`}>, due {formatDate(body.dueDate)}</span></p>
        <iframe title="The invoice" src={`${d.pdf.url}#view=FitH`} className="h-[55vh] w-full rounded border border-slate-300 bg-slate-100 dark:border-slate-700" />
        <EffectPreview lines={d.effect} />
      </>}
      <div className="flex flex-wrap gap-2">
        <Button variant="primary" disabled={!d || save.isPending} onClick={() => save.mutate(true)}>Save and email</Button>
        <Button disabled={!d || save.isPending} onClick={() => save.mutate(false)}>Save, and send it later</Button>
        <Button onClick={onEdit}>Change something</Button>
      </div>
    </Step>
  )
}
