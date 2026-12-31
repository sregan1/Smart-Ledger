import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Link, useNavigate, useSearch } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader } from '../components/help'
import { Button, EmptyState, ErrorNote, Loading } from '../components/ui'
import { formatDate, formatMoney, formatRate, parseAmount } from '../format'
import { pageHelp } from '../help/pages'
import { formatTime } from '../time'
import type { SaleStart } from '../sales'
import { SaleEditor } from './sales-editor'

type Work = Schemas['UnbilledWork']
const unbilledQuery = { queryKey: ['unbilled'], queryFn: () => unwrap(api.GET('/api/unbilled')) }

export function Unbilled() {
  const work = useQuery(unbilledQuery)
  const { customer } = useSearch({ from: '/unbilled' })
  const navigate = useNavigate()
  const [draft, setDraft] = useState<SaleStart | null>(null)
  const chosen = work.data?.find((w) => w.customerId === customer)
  return (
    <>
      {draft && <SaleEditor kind="Invoice" start={draft} onBack={() => setDraft(null)} />}
      {/* Kept while the invoice is open, so going back finds the same boxes ticked. */}
      <div hidden={!!draft} className="space-y-5">
      <PageHeader title="Unbilled work" plain="Time, costs, and fees waiting to go on an invoice." help={pageHelp.unbilled} />
      <ErrorNote error={work.error} />
      {work.isPending ? <Loading /> : work.data?.length === 0
        ? <EmptyState title="Everything is billed" action={<Link to="/time" search={{ new: true }}><Button>Add time</Button></Link>}>When you track time, buy something for a customer, or agree on a fixed fee, it waits here until you invoice it.</EmptyState>
        : work.data && (chosen
          ? <><Link to="/unbilled" className="text-sm underline underline-offset-2">All customers</Link><Choose key={chosen.customerId} work={chosen} onDraft={setDraft} /></>
          : <ul className="card divide-y divide-slate-100 p-0 dark:divide-slate-800">{work.data.map((w) => (
            <li key={w.customerId}>
              <button type="button" className="flex w-full flex-wrap items-center gap-x-4 gap-y-1 px-4 py-3 text-left hover:bg-slate-50 dark:hover:bg-slate-800/50" onClick={() => void navigate({ to: '/unbilled', search: { customer: w.customerId } })}>
                <span className="font-medium">{w.customerName}</span>
                <span className="text-sm text-slate-600 dark:text-slate-400">{[
                  w.time.length && `${formatTime(w.time.reduce((n, t) => n + t.minutes, 0))} of time`, w.costs.length && `${w.costs.length} ${w.costs.length === 1 ? 'cost' : 'costs'}`, w.extras.length && 'extra retainer hours', w.fees.length && `${w.fees.length === 1 ? 'a fixed fee' : 'fixed fees'} with ${formatMoney(w.fees.reduce((n, f) => n + f.left, 0))} left`,
                ].filter(Boolean).join(', ')}</span>
                <span className="ml-auto font-semibold tabular-nums">{w.total ? formatMoney(w.total) : ''}</span>
              </button>
            </li>
          ))}</ul>)}
      </div>
    </>
  )
}

const row = 'flex flex-wrap items-center gap-x-3 gap-y-1 py-1.5'
const muted = 'text-slate-600 dark:text-slate-400'

function Choose({ work: w, onDraft }: { work: Work; onDraft: (d: SaleStart) => void }) {
  const [through, setThrough] = useState('')
  const [time, setTime] = useState(() => new Set(w.time.map((t) => t.id)))
  const [costs, setCosts] = useState(() => new Set(w.costs.map((c) => c.id)))
  const [extras, setExtras] = useState(() => new Set(w.extras.filter((x) => x.isOver).map((x) => `${x.projectId}/${x.month}`)))
  const [fees, setFees] = useState<Record<number, { how: 'none' | 'percent' | 'amount' | 'rest'; value: string }>>({})
  const [detail, setDetail] = useState<Schemas['BillingDetail']>('Service')
  const [report, setReport] = useState(false)
  const toggle = <T,>(set: Set<T>, save: (s: Set<T>) => void, key: T) => { const next = new Set(set); if (!next.delete(key)) next.add(key); save(next) }
  // Picking a date ticks everything up to it, and unticks the rest.
  const cut = (date: string) => { setThrough(date); setTime(new Set(w.time.filter((t) => !date || t.date <= date).map((t) => t.id))); setCosts(new Set(w.costs.filter((c) => !date || c.date <= date).map((c) => c.id))) }
  const read = (text: string) => { const n = parseAmount(text); if (Number.isNaN(n) || n === 0) throw new Error('Enter how much of the fee to bill, such as 50.'); return n }
  const go = useMutation({
    mutationFn: async () => {
      const lines = await unwrap(api.POST('/api/unbilled/draft', { body: {
        customerId: w.customerId, detail, timeIds: [...time], costIds: [...costs],
        fees: w.fees.filter((f) => (fees[f.projectId]?.how ?? 'none') !== 'none').map((f) => { const { how, value } = fees[f.projectId]; return { projectId: f.projectId, amount: how === 'amount' ? read(value) : null, percent: how === 'percent' ? read(value) : null } }),
        extras: w.extras.filter((x) => extras.has(`${x.projectId}/${x.month}`)).map((x) => ({ projectId: x.projectId, month: x.month })),
      } }))
      onDraft({ customerId: w.customerId, lines, showTime: report && time.size > 0 })
    },
  })
  const projects = [...new Map(w.time.map((t) => [t.projectId, t.projectName]))]
  const noRate = w.time.some((t) => t.rate === 0 && time.has(t.id)) || w.extras.some((x) => x.rate === 0)
  return (
    <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); go.mutate() }}>
      <div className="flex flex-wrap items-end gap-4">
        <h2 className="text-lg font-semibold">{w.customerName}</h2>
        {w.time.length + w.costs.length > 0 && <label className="ml-auto text-xs font-medium">Tick everything through<input className="input mt-1" type="date" value={through} onChange={(e) => cut(e.target.value)} /></label>}
      </div>
      {noRate && <p className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-sm text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">Some of this time has no rate, so it comes to $0.00.  Set a rate on the project, or choose a service for the time.</p>}

      {projects.map(([id, name]) => {
        const mine = w.time.filter((t) => t.projectId === id)
        const all = mine.every((t) => time.has(t.id))
        return (
          <section key={id} className="card text-sm" aria-label={`Time on ${name}`}>
            <label className="flex items-center gap-3 pb-1 font-semibold"><input type="checkbox" checked={all} onChange={() => { const next = new Set(time); for (const t of mine) if (all) next.delete(t.id); else next.add(t.id); setTime(next) }} /> {name}<span className="ml-auto tabular-nums">{formatTime(mine.filter((t) => time.has(t.id)).reduce((n, t) => n + t.minutes, 0))}</span></label>
            <ul className="divide-y divide-slate-100 dark:divide-slate-800">{mine.map((t) => (
              <li key={t.id}><label className={row}><input type="checkbox" checked={time.has(t.id)} onChange={() => toggle(time, setTime, t.id)} /><span className="w-24">{formatDate(t.date)}</span><span>{t.serviceName}</span><span className={muted}>{t.notes}</span><span className="ml-auto tabular-nums">{formatTime(t.minutes)} at {formatRate(t.rate)}</span></label></li>
            ))}</ul>
          </section>
        )
      })}

      {w.extras.length > 0 && <section className="card text-sm" aria-label="Extra retainer hours">
        <h3 className="pb-1 font-semibold">Hours beyond the retainer</h3>
        <ul className="divide-y divide-slate-100 dark:divide-slate-800">{w.extras.map((x) => { const key = `${x.projectId}/${x.month}`; return (
          <li key={key}><label className={row}><input type="checkbox" checked={extras.has(key)} onChange={() => toggle(extras, setExtras, key)} /><span>{x.projectName}, {new Date(`${x.month}T12:00`).toLocaleDateString('en-US', { month: 'long', year: 'numeric' })}</span><span className={muted}>{formatTime(x.minutes)} worked, {formatTime(x.includedMinutes)} included{!x.isOver && '.  This month isn\'t over yet'}</span><span className="ml-auto tabular-nums">{formatTime(x.extraMinutes)}, {formatMoney(x.amount)}</span></label></li>
        ) })}</ul>
      </section>}

      {w.costs.length > 0 && <section className="card text-sm" aria-label="Costs">
        <h3 className="pb-1 font-semibold">Costs to pass on</h3>
        <ul className="divide-y divide-slate-100 dark:divide-slate-800">{w.costs.map((c) => (
          <li key={c.id}><label className={row}><input type="checkbox" checked={costs.has(c.id)} onChange={() => toggle(costs, setCosts, c.id)} /><span>{c.description}</span>{c.projectName && <span className={muted}>{c.projectName}</span>}<span className="ml-auto tabular-nums">{c.amount !== c.cost && <span className={muted}>cost {formatMoney(c.cost)}, bills </span>}{formatMoney(c.amount)}</span></label></li>
        ))}</ul>
      </section>}

      {w.fees.length > 0 && <section className="card space-y-3 text-sm" aria-label="Fixed fees">
        <h3 className="font-semibold">Fixed fees</h3>
        {w.fees.map((f) => { const fee = fees[f.projectId] ?? { how: 'none', value: '' }; const set = (patch: Partial<typeof fee>) => setFees({ ...fees, [f.projectId]: { ...fee, ...patch } }); return (
          <div key={f.projectId} className="flex flex-wrap items-center gap-3">
            <span className="min-w-48 grow">{f.projectName}<span className={`block text-xs ${muted}`}>{formatMoney(f.left)} left of {formatMoney(f.fee)}</span></span>
            <select className="input w-auto" aria-label={`How much of ${f.projectName} to bill`} value={fee.how} onChange={(e) => set({ how: e.target.value as typeof fee.how })}><option value="none">Don't bill it now</option><option value="rest">{f.billed ? "Bill all that's left" : 'Bill the whole fee'}</option><option value="percent">Bill a percentage</option><option value="amount">Bill an amount</option></select>
            {(fee.how === 'percent' || fee.how === 'amount') && <input className="input w-28 text-right" inputMode="decimal" required aria-label={fee.how === 'percent' ? 'Percent of the whole fee' : 'Amount of the fee'} placeholder={fee.how === 'percent' ? '% of the fee' : 'Amount'} value={fee.value} onChange={(e) => set({ value: e.target.value })} />}
          </div>
        ) })}
      </section>}

      {w.time.length > 0 && <section className="card flex flex-wrap items-end gap-x-6 gap-y-3 text-sm" aria-label="Invoice detail">
        <label className="font-medium">Show time on the invoice as<select className="input mt-1" value={detail} onChange={(e) => setDetail(e.target.value as typeof detail)}><option value="Service">One line per service</option><option value="Project">One line per project</option><option value="Entry">One line per entry</option></select></label>
        <label className="flex items-center gap-2 py-2"><input type="checkbox" checked={report} onChange={(e) => setReport(e.target.checked)} /> Add a page listing the time to the PDF</label>
      </section>}
      <ErrorNote error={go.error} />
      <div className="flex justify-end"><Button type="submit" variant="primary" disabled={go.isPending}>Continue to invoice</Button></div>
    </form>
  )
}
