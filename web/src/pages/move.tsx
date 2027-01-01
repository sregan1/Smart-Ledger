import { useState, type ReactNode } from 'react'
import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { ChevronDown, ChevronRight, CircleCheck, CircleDashed } from 'lucide-react'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader, Tip } from '../components/help'
import { Button, ErrorNote, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatMoney, parseNumber, today } from '../format'
import { pageHelp } from '../help/pages'

type Info = Schemas['MoveInfo']
type StepKey = Schemas['MoveStep']
type Report = Schemas['MoveReport']
type Figure = Schemas['MoveFigure']

const moveQuery = queryOptions({ queryKey: ['move'], queryFn: () => unwrap(api.GET('/api/move')) })
export const moveNextQuery = queryOptions({ queryKey: ['move', 'next'], queryFn: () => unwrap(api.GET('/api/move/next')) })

export const stepNames: Record<StepKey, string> = {
  Lists: 'Bring in your lists', Balances: 'Enter your starting balances', History: 'Bring in older invoices and expenses', Compare: 'Compare with QuickBooks', Record: 'Record what\'s happened since', Lock: 'Lock the old year',
}

/** Shown on the pages the guide sends you to. */
export const MoveLink = () => <Link to="/move"><Button>All the moving steps</Button></Link>

export function Move() {
  const client = useQueryClient()
  const info = useQuery(moveQuery)
  const [picked, setPicked] = useState<StepKey | 'none' | null>(null)
  const show = (data: Info) => { client.setQueryData(moveQuery.queryKey, data); void client.invalidateQueries({ queryKey: moveNextQuery.queryKey }) }
  const mark = useMutation({ mutationFn: (body: Schemas['MoveStepInput']) => unwrap(api.PUT('/api/move/step', { body })), onSuccess: (data) => { show(data); setPicked(null) } })
  const finish = useMutation({ mutationFn: (finished: boolean) => unwrap(api.PUT('/api/move/finished', { body: { finished } })), onSuccess: show })
  if (info.isPending) return <Loading />
  if (info.isError) return <ErrorNote error={info.error} />
  const d = info.data
  const next = d.steps.find((s) => !s.done)?.step
  const open = picked ?? next
  const left = d.steps.filter((s) => !s.done).length
  return (
    <>
      <PageHeader title="Move from QuickBooks" plain="Six steps, in the right order.  Take as many days as you need." help={pageHelp.move} />
      <section className="card flex flex-wrap items-center gap-3 text-sm">
        {left === 0 ? <p className="flex-1"><b>You've moved.</b>  QuickBooks is now only for looking things up.  Keep it, or its company file, for at least seven years.</p>
          : <p className="flex-1"><b>{d.steps.length - left} of {d.steps.length} done.</b>  Your books here begin {formatDate(d.booksBegin)}.  {today() <= d.asOf && `Steps 2 to 4 need the final numbers for ${formatDate(d.asOf)}, so finish that year in QuickBooks first.`}</p>}
        {d.isBegun && (d.isFinished ? <Button variant="ghost" onClick={() => finish.mutate(false)}>Show on Home again</Button> : <Button variant={left === 0 ? 'primary' : 'ghost'} disabled={finish.isPending} onClick={() => finish.mutate(true)}>{left === 0 ? 'Finish' : 'Hide from Home'}</Button>)}
      </section>
      <ErrorNote error={mark.error ?? finish.error} />
      <ol className="space-y-3">{d.steps.map((s, i) => {
        const isOpen = open === s.step
        return (
          <li key={s.step} className="card p-0">
            <h2><button type="button" aria-expanded={isOpen} aria-controls={`move-${s.step}`} className="flex w-full items-center gap-3 px-5 py-3 text-left" onClick={() => setPicked(isOpen ? 'none' : s.step)}>
              {s.done ? <CircleCheck size={20} className="shrink-0 text-emerald-600" aria-label="Done" /> : <CircleDashed size={20} className="shrink-0 text-slate-400" aria-label="Not done yet" />}
              <span className="font-semibold">{i + 1}. {stepNames[s.step]}</span>
              {s.step === next && <span className="text-sm font-medium text-emerald-700 dark:text-emerald-400">Next</span>}
              {isOpen ? <ChevronDown size={17} className="ml-auto text-slate-400" /> : <ChevronRight size={17} className="ml-auto text-slate-400" />}
            </button></h2>
            {isOpen && <div id={`move-${s.step}`} className="space-y-3 border-t border-slate-100 px-5 py-4 text-sm dark:border-slate-800">
              <Content step={s.step} info={d} onSaved={show} />
              {s.canMark && <div className="flex gap-2">{s.byHand ? <Button disabled={mark.isPending} onClick={() => mark.mutate({ step: s.step, done: false })}>Not done after all</Button>
                : !s.done && <Button variant="primary" disabled={mark.isPending} onClick={() => mark.mutate({ step: s.step, done: true })}>{s.step === 'History' ? 'Skip this' : s.step === 'Compare' ? 'I know why they differ' : 'Done'}</Button>}</div>}
            </div>}
          </li>
        )
      })}</ol>
    </>
  )
}

const Go = ({ to, children }: { to: '/customers' | '/vendors' | '/services' | '/start' | '/quickbooks' | '/bank' | '/invoices' | '/expenses'; children: ReactNode }) => <Link to={to}><Button>{children}</Button></Link>

function Content({ step, info, onSaved }: { step: StepKey; info: Info; onSaved: (d: Info) => void }) {
  const asOf = formatDate(info.asOf)
  switch (step) {
    case 'Lists': return <>
      <p><b>Easiest:</b> one portable company file from QuickBooks Desktop, or the file QuickBooks Online exports, covers steps 1 to 3.  It also looks for mistakes in the old books.</p>
      <div><Link to="/quickbooks"><Button variant="primary">Use one QuickBooks file</Button></Link></div>
      <p>Or bring in each list from its own file.  Each page has an <b>Import</b> button that says which file to make.  Do this first, so names already match when invoices and expenses arrive.</p>
      <div className="flex flex-wrap gap-2"><Go to="/customers">Customers ({info.customers})</Go><Go to="/vendors">Vendors ({info.vendors})</Go><Go to="/services">Services ({info.services})</Go></div>
    </>
    case 'Balances': return <>
      <p>Your QuickBooks file can <Link to="/quickbooks" className="underline underline-offset-2">fill these in for you</Link>.  Otherwise, copy the QuickBooks Balance Sheet for {asOf}, on the cash basis.  A {'?'} beside each account says whether to type it as positive or negative.</p>
      <p>{!info.hasBalances ? 'Nothing is entered yet.' : info.difference === 0 ? 'They\'re in, and both sides match.' : <span className="text-red-700 dark:text-red-400">They're off by {formatMoney(Math.abs(info.difference))}, so something is missing or mistyped.</span>}</p>
      <Go to="/start">Starting balances</Go>
    </>
    case 'History': return <>
      <p>Optional.  Older invoices and expenses let you compare years, start a budget from last year, and collect what's still unpaid.  You choose what comes in, and bank and card ledgers never do.</p>
      <p>If you skip this, type in each unpaid invoice at the bottom of <Link to="/start" className="underline underline-offset-2">Starting balances</Link> instead.</p>
      {info.imported > 0 && <p>{info.imported.toLocaleString()} entries have come in.</p>}
      <Go to="/quickbooks">Bring in QuickBooks history</Go>
    </>
    case 'Compare': return info.hasBalances ? <Compare info={info} onSaved={onSaved} /> : <p>Enter your starting balances first, so there's something to compare.</p>
    case 'Record': return <>
      <p>Everything dated {formatDate(info.booksBegin)} or later belongs here, not in QuickBooks.  The quickest way is to bring in your bank and card files from that day on, and sort each line.  Then add any invoices you've made since.</p>
      <p>{info.recorded === 0 ? 'Nothing is recorded yet.' : `${info.recorded.toLocaleString()} ${info.recorded === 1 ? 'entry' : 'entries'} so far.`}  Mark this done once you've stopped using QuickBooks for new work.</p>
      <div className="flex flex-wrap gap-2"><Go to="/bank">Bank activity</Go><Go to="/invoices">Invoices</Go><Go to="/expenses">Expenses</Go></div>
    </>
    case 'Lock': return <>
      <p>Wait until your accountant has finished with the old year.  Locking keeps {asOf} and everything before it from changing by accident.  You can still correct something by giving a reason.</p>
      <p>The button is at the bottom of Starting balances.  Turn on a closing date in QuickBooks too, under Edit, Preferences, Accounting.</p>
      <Go to="/start">Starting balances</Go>
    </>
  }
}

const about: Partial<Record<Schemas['ReportKind'], { title: (r: Report) => string; where: string }>> = {
  BalanceSheet: { title: (r) => `Balance Sheet on ${formatDate(r.to)}`, where: 'In QuickBooks: Reports, Company & Financial, Balance Sheet Standard.  Use the cash basis.' },
  ProfitAndLoss: { title: (r) => `Profit & Loss, ${formatDate(r.from!)} to ${formatDate(r.to)}`, where: 'In QuickBooks: Reports, Company & Financial, Profit & Loss Standard, for the same dates.  Use the cash basis.  It differs by anything you chose not to bring in.' },
  Aging: { title: (r) => `What customers owed on ${formatDate(r.to)}`, where: 'In QuickBooks: Reports, Customers & Receivables, A/R Aging Summary.' },
}

function Compare({ info, onSaved }: { info: Info; onSaved: (d: Info) => void }) {
  return <>
    <p>Type the one figure asked for from each QuickBooks report.  If it differs, open the rest of that report, type a few more, and the line that's wrong shows itself.</p>
    <div className="space-y-4">{info.reports.map((r) => <Compared key={r.key} report={r} onSaved={onSaved} />)}</div>
  </>
}

function Compared({ report, onSaved }: { report: Report; onSaved: (d: Info) => void }) {
  const [main, rest] = [report.figures.filter((f) => f.isMain), report.figures.filter((f) => !f.isMain)]
  const text = about[report.kind]!
  const ok = main.every((f) => f.oldBooks === f.here)
  const table = (label: string, figures: Figure[]) => (
    <table className="w-full max-w-2xl" aria-label={label}>
      <thead className="text-left"><tr><th className="py-1"><span className="sr-only">Line</span></th><th className="py-1 text-right">Here</th><th className="py-1 pl-4 text-right">In QuickBooks</th><th className="py-1 pl-4">Same?</th></tr></thead>
      <tbody>{figures.map((f) => <Line key={f.key} figure={f} onSaved={onSaved} />)}</tbody>
    </table>
  )
  return (
    <section className="space-y-2 rounded-md border border-slate-200 p-4 dark:border-slate-800">
      <h3 className="font-semibold">{text.title(report)} <Tip label="Where is this in QuickBooks?">{text.where}</Tip></h3>
      {table(text.title(report), main)}
      {ok && <SuccessNote>It matches.</SuccessNote>}
      {rest.length > 0 && <details open={!ok && main.some((f) => f.oldBooks !== null)}><summary className="cursor-pointer">Line by line</summary><div className="relative overflow-x-auto pt-2">{table(`${text.title(report)}, line by line`, rest)}</div></details>}
    </section>
  )
}

function Line({ figure: f, onSaved }: { figure: Figure; onSaved: (d: Info) => void }) {
  const [text, setText] = useState(f.oldBooks === null ? '' : String(f.oldBooks))
  const save = useMutation({ mutationFn: (amount: number | null) => unwrap(api.PUT('/api/move/figure', { body: { key: f.key, amount } })), onSuccess: onSaved })
  const amount = text.trim() === '' ? null : parseNumber(text)
  const isBad = amount !== null && Number.isNaN(amount)
  const keep = () => { if (!isBad && amount !== f.oldBooks) save.mutate(amount) }
  const off = f.oldBooks === null ? null : Math.round((f.here - f.oldBooks) * 100) / 100
  return (
    <tr className={`border-t border-slate-100 dark:border-slate-800 ${f.isMain ? 'font-medium' : ''}`}>
      <td className="py-1.5">{f.label}</td>
      <td className="py-1.5 text-right tabular-nums">{formatMoney(f.here)}</td>
      <td className="py-1.5 pl-4 text-right"><input className="input max-w-36 text-right" inputMode="decimal" aria-label={`${f.label} in QuickBooks`} aria-invalid={isBad || save.isError} value={text} onChange={(e) => setText(e.target.value)} onBlur={keep} onKeyDown={(e) => { if (e.key === 'Enter') keep() }} /></td>
      <td className="py-1.5 pl-4 whitespace-nowrap" role="status">{isBad ? <span className="text-red-700 dark:text-red-400">Not a number</span> : save.isError ? <span className="text-red-700 dark:text-red-400">Not saved.  Try again.</span> : off === null ? '' : off === 0 ? <span className="text-emerald-700 dark:text-emerald-400">Same</span> : <span className="text-red-700 dark:text-red-400">{formatMoney(Math.abs(off))} {off > 0 ? 'more' : 'less'} here</span>}</td>
    </tr>
  )
}
