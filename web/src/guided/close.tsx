import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from '@tanstack/react-router'
import { Circle, CircleCheck } from 'lucide-react'
import { api, unwrap } from '../api/client'
import { Button, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { addDays, formatDate, formatMoney, today } from '../format'
import { loadReport } from '../reports'
import { taskText } from '../tasks'
import { Caution, Finished, Step } from './frame'
import { useAnswers } from './saved'

const guide = 'Close the month'
/** These depend on other people, so they don't hold up closing. */
const canWait = ['Overdue', 'Deposits', 'Estimates', 'Reminders', 'YearEnd']

export function CloseGuide() {
  const client = useQueryClient()
  const { answers: a, change, startOver } = useAnswers('/guide/close', { step: 0, month: addDays(`${today().slice(0, 7)}-01`, -1).slice(0, 7) })
  const [closed, setClosed] = useState('')
  const [y, m] = a.month.split('-').map(Number)
  const name = a.month && new Date(y, m - 1, 15).toLocaleDateString('en-US', { month: 'long', year: 'numeric' })
  const state = useQuery({ queryKey: ['month-end', a.month], queryFn: () => unwrap(api.GET('/api/month-end/{year}/{month}', { params: { path: { year: y, month: m } } })), enabled: a.month !== '' })
  const d = state.data
  const report = useQuery({ queryKey: ['guide-close', a.month], enabled: a.step === 2 && !!d, queryFn: () => loadReport('ProfitAndLoss', { from: d!.from, to: d!.to, compare: 'PreviousPeriod', detail: false }) })
  const lock = useMutation({ mutationFn: () => unwrap(api.PUT('/api/company/closing-date', { body: { closingDate: d!.to } })), onSuccess: () => { setClosed(name); startOver(); void client.invalidateQueries() } })

  if (closed) return (
    <Finished title={`${closed} is closed`} actions={<Link to="/reports"><Button variant="primary">See your reports</Button></Link>}>
      <SuccessNote>Its numbers are final, and can't change by accident.</SuccessNote>
      <p>If you do find a mistake later, you can still fix it.  Smart Ledger will ask for a reason and keep it in History.</p>
    </Finished>
  )
  const frame = { guide, of: 4, at: a.step, onStartOver: startOver, error: state.error }
  const over = !!d && d.to < today()
  if (a.step === 0) return (
    <Step {...frame} question="Which month?" why="Close a month once it's over and its bank statements are out.  It takes about half an hour." next={{ run: () => change({ step: 1 }), disabled: !over || d.locked }}>
      <Field label="Month">{(id) => <input id={id} type="month" className="input max-w-60" required value={a.month} onChange={(e) => change({ month: e.target.value })} />}</Field>
      {d?.locked && <SuccessNote>{name} is already closed.</SuccessNote>}
      {d && !over && <Caution>{name} isn't over yet.  Choose an earlier month.</Caution>}
    </Step>
  )
  if (!d) return state.error ? <ErrorNote error={state.error} /> : <Loading />
  const open = d.tasks.filter((t) => t.count > 0)
  const must = open.filter((t) => !canWait.includes(t.kind))
  const wait = open.filter((t) => canWait.includes(t.kind))
  const list = (tasks: typeof open) => (
    <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">{tasks.map((t) => (
      <li key={t.kind} className="flex items-center gap-3 py-2.5"><Circle className="shrink-0 text-slate-400" aria-label="Not done" />
        <span><span className="font-medium">{taskText[t.kind].todo(t)}</span><span className="block text-slate-600 dark:text-slate-400">{taskText[t.kind].why}</span></span>
        <Link to={taskText[t.kind].to} className="ml-auto"><Button>Go</Button></Link></li>
    ))}</ul>
  )

  if (a.step === 1) return (
    <Step {...frame} question={must.length ? `Finish these for ${name}` : `Everything for ${name} is in`} onBack={() => change({ step: 0 })}
      next={{ label: must.length ? 'Go on without finishing' : 'Next', run: () => change({ step: 2 }) }}
      why={must.length ? 'Work from the top.  A bar at the top of the page brings you back here.' : undefined}>
      {must.length > 0 ? list(must) : <p className="flex items-center gap-2 text-sm"><CircleCheck size={18} className="text-emerald-600" /> Bank lines are sorted, accounts are reconciled, and nothing is missing a category.</p>}
      {wait.length > 0 && <details className="text-sm"><summary className="cursor-pointer font-medium">{wait.length === 1 ? 'One thing' : `${wait.length} things`} that can wait</summary>{list(wait)}</details>}
    </Step>
  )

  if (a.step === 2) {
    const r = report.data
    const missing = (r?.rows ?? []).filter((x) => x.kind === 'Line' && !x.values[0] && x.values[1])
    return (
      <Step {...frame} error={report.error} question={`Does ${name} look right?`} onBack={() => change({ step: 1 })} next={{ label: 'It looks right', run: () => change({ step: 3 }), disabled: !r }}
        why="You know your business best.  Look for anything unusually high or low, or not there at all.">
        {!r && !report.error && <Loading />}
        {r && (r.rows.length === 0 ? <p className="text-sm">There was no income or spending in {name} or the month before.</p> : <>
          {missing.length > 0 && <Caution>In {r.columns[1].label} but not in {name}: {missing.map((x) => `${x.texts[0]} (${formatMoney(x.values[1]!)})`).join(', ')}.  Is something missing?</Caution>}
          <table className="w-full text-sm" aria-label="Profit & Loss">
            <thead><tr className="text-left"><th className="py-1"><span className="sr-only">Line</span></th><th className="py-1 text-right">{r.columns[0].label}</th><th className="py-1 text-right">{r.columns[1].label}</th></tr></thead>
            <tbody>{r.rows.map((x, i) => (
              <tr key={i} className={x.kind === 'Line' ? '' : 'font-semibold'}><td className="py-1" style={{ paddingLeft: `${x.level}rem` }}>{x.texts[0]}</td>{[0, 1].map((n) => <td key={n} className="py-1 text-right tabular-nums">{x.values[n] === null ? '' : formatMoney(x.values[n])}</td>)}</tr>
            ))}</tbody>
          </table>
          <p className="text-sm text-slate-600 dark:text-slate-400">{r.basis}.  To see what's behind a number, open <Link to="/reports/$kind" params={{ kind: 'ProfitAndLoss' }} className="underline underline-offset-2">Profit & Loss</Link> and choose it.</p>
        </>)}
      </Step>
    )
  }

  return (
    <Step {...frame} at={3} error={lock.error} question={`Lock ${name}?`} onBack={() => change({ step: 2 })} next={{ label: `Lock everything through ${formatDate(d.to)}`, run: () => lock.mutate(), busy: lock.isPending }}
      why="Finished numbers then can't change by accident.  You can still fix a mistake later by giving a reason, which is kept in History.">
      {must.length > 0 && <Caution>{must.length === 1 ? 'One thing isn\'t' : `${must.length} things aren't`} finished: {must.map((t) => taskText[t.kind].todo(t)).join('; ')}.  It's better to finish first, because these can change your numbers.</Caution>}
      {must.length === 0 && <p className="flex items-center gap-2 text-sm"><CircleCheck size={18} className="text-emerald-600" /> Everything is done.</p>}
    </Step>
  )
}
