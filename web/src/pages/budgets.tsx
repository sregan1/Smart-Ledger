import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { ChevronDown, ChevronLeft, ChevronRight } from 'lucide-react'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader } from '../components/help'
import { Button, ErrorNote, Loading, SuccessNote } from '../components/ui'
import { formatMoney, parseAmount, toCents, today } from '../format'
import { pageHelp } from '../help/pages'
import { companyQuery } from '../queries'

type Budget = Schemas['BudgetYear']
type Row = Budget['rows'][0]
type Source = Schemas['BudgetSource']

export function Budgets() {
  const company = useQuery(companyQuery)
  if (!company.data) return company.error ? <ErrorNote error={company.error} /> : <Loading />
  const [y, m] = today().split('-').map(Number)
  return <Year first={m >= company.data.fiscalYearStartMonth ? y : y - 1} />
}

function Year({ first }: { first: number }) {
  const [year, setYear] = useState(first)
  const [dirty, setDirty] = useState(false)
  const budget = useQuery({ queryKey: ['budget', year], staleTime: Infinity, gcTime: 0, queryFn: () => unwrap(api.GET('/api/budgets/{year}', { params: { path: { year } } })) })
  const d = budget.data
  const move = (by: number) => { if (!dirty || window.confirm('Leave without saving your changes?')) { setDirty(false); setYear(year + by) } }
  const name = d ? (d.from.slice(0, 4) === d.to.slice(0, 4) ? d.from.slice(0, 4) : `${monthName(d.from, 0)} ${d.from.slice(0, 4)} to ${monthName(d.from, 11)} ${d.to.slice(0, 4)}`) : String(year)
  return (
    <>
      <PageHeader title="Budget" term="Budget" plain="What you plan to earn and spend this year." help={pageHelp.budgets}
        actions={d?.exists && <Link to="/reports/$kind" params={{ kind: 'Budget' }}><Button>Compare with what happened</Button></Link>} />
      <div className="flex items-center gap-2">
        <Button aria-label="The year before" onClick={() => move(-1)}><ChevronLeft size={16} /></Button><h2 className="min-w-20 text-center text-lg font-semibold">{name}</h2><Button aria-label="The year after" onClick={() => move(1)}><ChevronRight size={16} /></Button>
      </div>
      <ErrorNote error={budget.error} />
      {budget.isPending && <Loading />}
      {d && <Editor key={`${year}-${budget.dataUpdatedAt}`} year={year} name={name} budget={d} onDirty={setDirty} />}
    </>
  )
}

const monthName = (from: string, i: number) => new Date(Number(from.slice(0, 4)), Number(from.slice(5, 7)) - 1 + i, 15).toLocaleDateString('en-US', { month: 'short' })
const text = (n: number) => (n ? (Number.isInteger(n) ? String(n) : n.toFixed(2)) : '')
const cents = (s: string) => { const c = toCents(parseAmount(s)); return Number.isNaN(c) ? 0 : c }
const bad = (s: string) => { const n = parseAmount(s); return Number.isNaN(n) || n < 0 }
/** The same every month.  Any cents that don't divide evenly go to the first months, so the total is exact. */
const spread = (total: number) => Array.from({ length: 12 }, (_, i) => text((Math.floor(total / 12) + (i < total % 12 ? 1 : 0)) / 100))
type Amounts = Record<number, string[]>

function Editor({ year, name, budget, onDirty }: { year: number; name: string; budget: Budget; onDirty: (dirty: boolean) => void }) {
  const client = useQueryClient()
  const [amounts, setAmounts] = useState<Amounts>(() => Object.fromEntries(budget.rows.map((r) => [r.accountId, r.months.map(text)])))
  const [started, setStarted] = useState(budget.exists)
  const [open, setOpen] = useState(0)
  // What's being typed in a year box, which isn't always a whole number yet.
  const [typing, setTyping] = useState<{ id: number; text: string } | null>(null)
  const change = (next: Amounts) => { setAmounts(next); onDirty(true); save.reset() }
  const save = useMutation({
    mutationFn: () => {
      const wrong = budget.rows.find((r) => amounts[r.accountId].some(bad))
      if (wrong || (typing && bad(typing.text))) throw new Error(`Check the amounts for ${wrong?.name ?? budget.rows.find((r) => r.accountId === typing!.id)!.name}.  Use positive numbers, such as 1200.`)
      return unwrap(api.PUT('/api/budgets/{year}', { params: { path: { year } }, body: { rows: budget.rows.map((r) => ({ accountId: r.accountId, months: amounts[r.accountId].map((a) => cents(a) / 100) })) } }))
    },
    onSuccess: () => { onDirty(false); void client.invalidateQueries({ predicate: (q) => q.queryKey[0] !== 'budget' || q.queryKey[1] !== year }) },
  })
  const suggest = useMutation({
    mutationFn: ({ source, percent }: { source: Source; percent: number }) => unwrap(api.GET('/api/budgets/{year}/suggest', { params: { path: { year }, query: { source, percent } } })),
    onSuccess: (rows) => { change(Object.fromEntries(budget.rows.map((r) => [r.accountId, (rows.find((x) => x.accountId === r.accountId)?.months ?? r.months.map(() => 0)).map(text)]))); setTyping(null); setStarted(true) },
  })
  const fill = <Start budget={budget} busy={suggest.isPending} onFill={(source, percent) => suggest.mutate({ source, percent })} />

  if (!started) return (
    <section className="card space-y-4">
      <div><h2 className="font-semibold">Make a budget for {name}</h2><p className="text-sm text-slate-600 dark:text-slate-400">Nothing is saved until you've looked it over.</p></div>
      {fill}
      <ErrorNote error={suggest.error} />
      <Button onClick={() => setStarted(true)}>Start with a blank budget</Button>
    </section>
  )

  const sum = (r: Row) => amounts[r.accountId].reduce((s, a) => s + cents(a), 0)
  const total = (rows: Row[]) => rows.reduce((s, r) => s + sum(r), 0)
  const before = (rows: Row[]) => rows.reduce((s, r) => s + r.lastYear.reduce((t, a) => t + toCents(a), 0), 0)
  const groups: [string, Row[]][] = [['Income', budget.rows.filter((r) => r.isIncome)], ['Spending', budget.rows.filter((r) => !r.isIncome)]]
  const grid = 'grid grid-cols-[1fr_8rem] items-center gap-x-3 sm:grid-cols-[1fr_8rem_9rem]'
  const profit = total(groups[0][1]) - total(groups[1][1])
  return (
    <form className="space-y-4 [&_button]:scroll-mb-40 [&_input]:scroll-mb-40" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
      {(budget.hasLastYear || budget.hasLastBudget) && <details className="card text-sm"><summary className="cursor-pointer font-medium">Fill it in from last year</summary><div className="space-y-3 pt-3"><p>This replaces everything below.  You can still change it before saving.</p>{fill}<ErrorNote error={suggest.error} /></div></details>}
      {groups.map(([title, rows]) => (
        <section key={title} className="card p-0 text-sm">
          <div className={`${grid} border-b border-slate-200 px-4 py-2 font-semibold dark:border-slate-800`}><h2>{title}</h2><span className="hidden text-right sm:block">Last year</span><span className="text-right">This budget</span></div>
          <ul>{rows.map((r) => {
            const id = r.accountId
            const last = r.lastYear.reduce((t, a) => t + a, 0)
            const uneven = new Set(amounts[id].map(cents)).size > 2
            return (
              <li key={id} className="border-b border-slate-100 px-4 py-1.5 dark:border-slate-800">
                <div className={grid}>
                  <button type="button" className="flex items-center gap-1 text-left" aria-expanded={open === id} onClick={() => setOpen(open === id ? 0 : id)}><ChevronDown size={15} className={`shrink-0 transition-transform ${open === id ? '' : '-rotate-90'}`} />{r.name}{uneven && <span className="text-xs text-slate-600 dark:text-slate-400">(varies by month)</span>}</button>
                  <span className="hidden text-right tabular-nums text-slate-600 sm:block dark:text-slate-400">{last ? formatMoney(last) : ''}</span>
                  <input className="input text-right tabular-nums" inputMode="decimal" aria-label={`${r.name}, for the year`} placeholder="0" value={typing?.id === id ? typing.text : text(sum(r) / 100)}
                    onChange={(e) => { setTyping({ id, text: e.target.value }); if (!bad(e.target.value)) change({ ...amounts, [id]: spread(cents(e.target.value)) }) }} onBlur={() => { if (typing && !bad(typing.text)) setTyping(null) }} />
                </div>
                {open === id && <div className="grid grid-cols-3 gap-2 py-2 sm:grid-cols-6">{amounts[id].map((a, i) => (
                  <label key={i} className="text-xs">{monthName(budget.from, i)}<input className="input text-right tabular-nums" inputMode="decimal" aria-label={`${r.name}, ${monthName(budget.from, i)}`} placeholder="0" value={a} onChange={(e) => change({ ...amounts, [id]: amounts[id].map((x, n) => (n === i ? e.target.value : x)) })} />
                    {r.lastYear[i] !== 0 && <span className="block text-right text-slate-600 dark:text-slate-400">was {formatMoney(r.lastYear[i])}</span>}</label>
                ))}</div>}
              </li>
            )
          })}</ul>
          <div className={`${grid} px-4 py-2 font-semibold`}><span>Total {title.toLowerCase()}</span><span className="hidden text-right tabular-nums sm:block">{before(rows) ? formatMoney(before(rows) / 100) : ''}</span><span className="text-right tabular-nums">{formatMoney(total(rows) / 100)}</span></div>
        </section>
      ))}
      <div className="card sticky bottom-0 space-y-3">
        <ErrorNote error={save.error} />
        {save.isSuccess && <SuccessNote>Saved.  Home will tell you if a category goes over.  <Link to="/reports/$kind" params={{ kind: 'Budget' }} className="underline underline-offset-2">Compare with what happened</Link></SuccessNote>}
        <div className="flex flex-wrap items-center gap-3">
          <p className="mr-auto font-semibold" aria-live="polite">Planned profit: <span className="tabular-nums">{formatMoney(profit / 100)}</span></p>
          <Button type="submit" variant="primary" disabled={save.isPending}>Save budget</Button>
        </div>
      </div>
    </form>
  )
}

function Start({ budget, busy, onFill }: { budget: Budget; busy: boolean; onFill: (source: Source, percent: number) => void }) {
  const [percent, setPercent] = useState('5')
  const n = Number(percent)
  if (!budget.hasLastYear && !budget.hasLastBudget) return <p className="text-sm">Your books don't have a year before this one to copy, so start with a blank budget.</p>
  return (
    <div className="space-y-3 text-sm">
      {budget.hasLastYear && <>
        <div className="flex flex-wrap items-center gap-2"><Button disabled={busy} onClick={() => onFill('LastYear', 0)}>Copy what happened last year</Button></div>
        <div className="flex flex-wrap items-center gap-2"><Button disabled={busy || percent.trim() === '' || Number.isNaN(n)} onClick={() => onFill('LastYear', n)}>Last year, plus</Button>
          <input className="input w-20 text-right" inputMode="decimal" aria-label="Percent to add" value={percent} onChange={(e) => setPercent(e.target.value)} /> percent</div>
      </>}
      {budget.hasLastBudget && <div><Button disabled={busy} onClick={() => onFill('LastBudget', 0)}>Copy last year's budget</Button></div>}
      <p className="text-slate-600 dark:text-slate-400">Amounts are rounded to the dollar.</p>
    </div>
  )
}
