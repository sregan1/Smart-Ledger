import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from '@tanstack/react-router'
import { Circle, CircleCheck, Download, Mail } from 'lucide-react'
import { api, unwrap } from '../api/client'
import { SendDialog } from '../components/email'
import { Button, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatMoney, today } from '../format'
import { companyQuery } from '../queries'
import { loadReport } from '../reports'
import { taskText } from '../tasks'
import { Caution, Finished, Step } from './frame'
import { refresh, useAnswers } from './saved'

const guide = 'Send my accountant the year'
const contents = ['Profit & Loss, with the year before beside it', 'Balance Sheet, with the year before beside it', 'Trial Balance', 'General Ledger, with every entry', 'Tax Summary, by line of your tax return', 'Unpaid Invoices by Age', 'A workbook for their changes and questions']

export function YearGuide() {
  const company = useQuery(companyQuery)
  if (!company.data) return company.error ? <ErrorNote error={company.error} /> : <Loading />
  const [y, m] = today().split('-').map(Number)
  const now = m >= company.data.fiscalYearStartMonth ? y : y - 1
  return <Work latest={now - 1} first={Number(company.data.booksBegin.slice(0, 4)) - 1} begins={company.data.booksBegin} />
}

function Work({ latest, first, begins }: { latest: number; first: number; begins: string }) {
  const client = useQueryClient()
  const { answers: a, change, startOver } = useAnswers('/guide/year', { step: 0, year: latest, downloaded: false })
  const [emailing, setEmailing] = useState(false)
  const [done, setDone] = useState<{ name: string; locked: boolean } | null>(null)
  const year = a.year
  const path = { path: { year } }
  const state = useQuery({ queryKey: ['year-end', year], queryFn: () => unwrap(api.GET('/api/year-end/{year}', { params: path })) })
  const d = state.data
  const name = d ? (d.from.slice(0, 4) === d.to.slice(0, 4) ? d.to.slice(0, 4) : `the year ended ${formatDate(d.to)}`) : String(year)
  const report = useQuery({ queryKey: ['guide-year', year], enabled: a.step === 2 && !!d, queryFn: () => loadReport('ProfitAndLoss', { from: d!.from, to: d!.to, compare: 'PreviousYear', detail: false }) })
  const sent = useMutation({ mutationFn: () => unwrap(api.POST('/api/year-end/{year}/sent', { params: path })), onSuccess: () => { change({ step: 4 }); void refresh(client) } })
  const finish = (locked: boolean) => { setDone({ name, locked }); startOver(); void client.invalidateQueries() }
  const lock = useMutation({ mutationFn: () => unwrap(api.PUT('/api/company/closing-date', { body: { closingDate: d!.to } })), onSuccess: () => finish(true) })

  if (done) return (
    <Finished title={`Your reports for ${done.name} are sent`} actions={<><Link to="/accountant"><Button>Open what they send back</Button></Link><Link to="/journal" search={{ new: true, adjusting: true }}><Button>Enter an adjusting entry</Button></Link></>}>
      {done.locked && <SuccessNote>The year is locked, so its numbers can't change by accident.</SuccessNote>}
      <p><b>If your accountant sends back changes,</b> choose their file under <b>Changes from your accountant</b>.  You see what each one does before adding it.  If they send a list some other way, enter each one as a journal entry, and tick "This is a year-end adjustment from my accountant."</p>
      <p>Afterward, you can send the year again.</p>
    </Finished>
  )
  const frame = { guide, of: 5, at: a.step, onStartOver: startOver, error: state.error }
  const years = Array.from({ length: Math.max(1, Math.min(10, latest - first + 1)) }, (_, i) => latest - i)
  if (a.step === 0) return (
    <Step {...frame} question="Which year?" why="Start once the year is over and December's bank statements are out." next={{ run: () => change({ step: 1 }), disabled: !d?.over || !d.hasEntries }}>
      <Field label="Year">{(id) => <select id={id} className="input max-w-60" value={year} onChange={(e) => change({ year: Number(e.target.value), downloaded: false })}>{years.map((n) => <option key={n}>{n}</option>)}</select>}</Field>
      {d && <p className="text-sm text-slate-600 dark:text-slate-400">{formatDate(d.from)} to {formatDate(d.to)}</p>}
      {d?.sent && <SuccessNote>You've already sent {name}.  You can send it again, such as after changing something.</SuccessNote>}
      {d && !d.hasEntries && <Caution>Your books don't have anything for {name}.  They begin {formatDate(begins)}, so an earlier year is still in your old books.</Caution>}
    </Step>
  )
  if (!d) return state.error ? <ErrorNote error={state.error} /> : <Loading />

  const left = d.tasks.length + (d.noTaxLine.length > 0 ? 1 : 0) + d.problems.length
  const item = (key: string, title: string, why: string, link: React.ReactNode) => <li key={key} className="flex items-center gap-3 py-2.5"><Circle className="shrink-0 text-slate-400" aria-label="Not done" /><span><span className="font-medium">{title}</span><span className="block text-slate-600 dark:text-slate-400">{why}</span></span><span className="ml-auto">{link}</span></li>
  if (a.step === 1) return (
    <Step {...frame} question={left ? `Finish these for ${name}` : `${name} is ready to send`} onBack={() => change({ step: 0 })} next={{ label: left ? 'Go on without finishing' : 'Next', run: () => change({ step: 2 }) }}
      why={left ? 'Your accountant would have to ask about each of these.  A bar at the top of the page brings you back here.' : undefined}>
      {left === 0 && <p className="flex items-center gap-2 text-sm"><CircleCheck size={18} className="text-emerald-600" /> Bank lines are sorted, accounts are reconciled, and everything has a category and a tax line.</p>}
      {left > 0 && <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">
        {d.problems.map((p) => item(p, 'Your books have a problem', p, <Link to="/backups"><Button>Go</Button></Link>))}
        {d.tasks.map((t) => item(t.kind, taskText[t.kind].todo(t), taskText[t.kind].why, <Link to={taskText[t.kind].to}><Button>Go</Button></Link>))}
        {d.noTaxLine.length > 0 && item('tax', `Choose a tax line for ${d.noTaxLine.join(', ')}`, 'So each one lands in the right place on the Tax Summary.', <Link to="/tax-lines"><Button>Go</Button></Link>)}
      </ul>}
      {!d.locked && d.adjusting > 0 && <p className="text-sm">{d.adjusting === 1 ? 'One adjusting entry is' : `${d.adjusting} adjusting entries are`} in this year already.</p>}
    </Step>
  )

  if (a.step === 2) {
    const r = report.data
    return (
      <Step {...frame} error={report.error} question={`Does ${name} look right?`} onBack={() => change({ step: 1 })} next={{ label: 'It looks right', run: () => change({ step: 3 }), disabled: !r }} why="Look for anything unusually high or low, or missing.  You know your business best.">
        {!r && !report.error && <Loading />}
        {r && <>
          <table className="w-full text-sm" aria-label="Profit & Loss">
            <thead><tr className="text-left"><th className="py-1"><span className="sr-only">Line</span></th><th className="py-1 text-right">{name}</th><th className="py-1 text-right">Year before</th></tr></thead>
            <tbody>{r.rows.map((x, i) => <tr key={i} className={x.kind === 'Line' ? '' : 'font-semibold'}><td className="py-1" style={{ paddingLeft: `${x.level}rem` }}>{x.texts[0]}</td>{[0, 1].map((n) => <td key={n} className="py-1 text-right tabular-nums">{x.values[n] === null ? '' : formatMoney(x.values[n])}</td>)}</tr>)}</tbody>
          </table>
          <p className="text-sm text-slate-600 dark:text-slate-400">{r.basis}</p>
        </>}
      </Step>
    )
  }

  if (a.step === 3) return (
    <Step {...frame} error={sent.error} question={`Send ${name}`} onBack={() => change({ step: 2 })} why="It's one file, with each report as a PDF to read and an Excel file to work with, and a workbook for their changes and questions."
      next={a.downloaded ? { label: 'I\'ve sent it', run: () => sent.mutate(), busy: sent.isPending } : undefined}
      outside={emailing && <SendDialog title={`Email the reports for ${name}`} about={['year', year]} load={async () => ({ email: await unwrap(api.GET('/api/year-end/{year}/email', { params: path })) })} send={(body) => unwrap(api.POST('/api/year-end/{year}/email', { params: path, body }))} onClose={() => setEmailing(false)} onSent={() => { setEmailing(false); change({ step: 4 }) }} />}>
      {left > 0 && <Caution>{left === 1 ? 'One thing on the checklist isn\'t' : `${left} things on the checklist aren't`} finished yet.  It's better to finish first, because these can change your numbers.</Caution>}
      <ul className="list-disc space-y-1 pl-5 text-sm">{contents.map((c) => <li key={c}>{c}</li>)}</ul>
      <div className="flex flex-wrap gap-2">
        <Button variant="primary" onClick={() => setEmailing(true)}><Mail size={16} /> Email it</Button>
        <a href={`/api/year-end/${year}/package`} download onClick={() => change({ downloaded: true })}><Button><Download size={16} /> Save the file</Button></a>
      </div>
      {a.downloaded && <p className="text-sm">Send the file to your accountant in the way they prefer, and then choose "I've sent it."  It holds your full financial records, so many accountants have a secure page for this.</p>}
    </Step>
  )

  return (
    <Step {...frame} at={4} error={lock.error} question={d.locked ? `${name} is already locked` : `Lock ${name}?`} next={{ label: d.locked ? 'Finish' : `Lock everything through ${formatDate(d.to)}`, run: () => (d.locked ? finish(true) : lock.mutate()), busy: lock.isPending }}
      why="Your numbers then keep matching what your accountant has.  You can still make a change by giving a reason, which is kept in History.">
      {!d.locked && <Button variant="ghost" onClick={() => finish(false)}>Not yet</Button>}
    </Step>
  )
}
