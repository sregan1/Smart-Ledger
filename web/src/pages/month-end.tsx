import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Circle, CircleCheck, Lock } from 'lucide-react'
import { api, unwrap } from '../api/client'
import { PageHeader } from '../components/help'
import { Button, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { addDays, formatDate, formatMoney, today } from '../format'
import { pageHelp } from '../help/pages'
import { taskText } from '../tasks'

const lastMonth = () => addDays(`${today().slice(0, 7)}-01`, -1).slice(0, 7)

export function MonthEnd() {
  const client = useQueryClient()
  const [month, setMonth] = useState(lastMonth)
  const [y, m] = month.split('-').map(Number)
  const state = useQuery({ queryKey: ['month-end', month], queryFn: () => unwrap(api.GET('/api/month-end/{year}/{month}', { params: { path: { year: y, month: m } } })), enabled: month !== '' })
  const d = state.data
  const lock = useMutation({ mutationFn: () => unwrap(api.PUT('/api/company/closing-date', { body: { closingDate: d!.to } })), onSuccess: () => client.invalidateQueries() })
  const left = d?.tasks.filter((t) => t.count > 0).length ?? 0
  return (
    <>
      <PageHeader title="Month-end checklist" plain="Finish a month in about half an hour, and know your numbers are right." help={pageHelp.monthEnd} />
      <div className="max-w-52"><Field label="Month">{(id) => <input id={id} type="month" className="input" value={month} onChange={(e) => { lock.reset(); setMonth(e.target.value) }} />}</Field></div>
      <ErrorNote error={state.error ?? lock.error} />
      {state.isLoading && <Loading />}
      {d?.locked && <SuccessNote>This month is finished and locked.</SuccessNote>}
      {d && <ol className="card divide-y divide-slate-100 p-0 text-sm dark:divide-slate-800">
        {d.tasks.map((t) => {
          const text = taskText[t.kind]
          return (
            <li key={t.kind} className="flex items-center gap-3 px-5 py-3">
              {t.count === 0 ? <CircleCheck className="shrink-0 text-emerald-600" aria-label="Done" /> : <Circle className="shrink-0 text-slate-400" aria-label="Not done" />}
              {t.count === 0 ? <span>{text.done}</span> : <span><span className="font-medium">{text.todo(t)}</span><span className="block text-slate-600 dark:text-slate-400">{text.why}</span></span>}
              {t.count > 0 && <Link to={text.to} className="ml-auto"><Button>Go</Button></Link>}
            </li>
          )
        })}
        <li className="flex items-center gap-3 px-5 py-3">
          <Circle className="shrink-0 text-slate-400" aria-hidden /><span><span className="font-medium">Look over likely mistakes</span><span className="block text-slate-600 dark:text-slate-400">Smart Ledger lists the usual ones, such as the same charge entered twice.</span></span>
          <Link to="/clean-up" className="ml-auto"><Button>Go</Button></Link>
        </li>
        <li className="flex items-center gap-3 px-5 py-3">
          <Circle className="shrink-0 text-slate-400" aria-hidden /><span><span className="font-medium">Read your Profit & Loss for the month</span><span className="block text-slate-600 dark:text-slate-400">Does anything look unusually high, low, or missing?</span></span>
          <Link to="/reports/$kind" params={{ kind: 'ProfitAndLoss' }} className="ml-auto"><Button>Go</Button></Link>
        </li>
        <li className="flex flex-wrap items-center gap-3 px-5 py-3">
          <Lock size={22} className={`shrink-0 ${d.locked ? 'text-emerald-600' : 'text-slate-400'}`} aria-hidden />
          <span className="min-w-48 flex-1"><span className="font-medium">{d.locked ? `Locked through ${formatDate(d.to)} or later` : `Lock everything through ${formatDate(d.to)}`}</span><span className="block text-slate-600 dark:text-slate-400">So finished numbers can't change by accident.  You can still make a change by giving a reason.</span></span>
          {!d.locked && <Button variant="primary" disabled={lock.isPending || d.to >= today()} onClick={() => { if (left === 0 || window.confirm(`${left === 1 ? 'One item isn\'t' : `${left} items aren't`} done yet.  Lock the month anyway?`)) lock.mutate() }}>Lock</Button>}
        </li>
      </ol>}
      {d && d.tasks.some((t) => t.kind === 'Overdue' && t.count > 0) && <p className="text-sm text-slate-600 dark:text-slate-400">Overdue invoices and undeposited checks don't have to be cleared before you lock.  {formatMoney(d.tasks.find((t) => t.kind === 'Overdue')!.amount)} was overdue at the end of the month.</p>}
    </>
  )
}
