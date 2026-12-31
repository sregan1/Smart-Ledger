import { useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Link, useParams, useRouter } from '@tanstack/react-router'
import { FileSpreadsheet, FileText } from 'lucide-react'
import type { Schemas } from '../api/client'
import { GlossaryTip, HowThisWorks, PageHeader } from '../components/help'
import { Button, ErrorNote, Field, Loading } from '../components/ui'
import { formatMoney, today } from '../format'
import { pageHelp } from '../help/pages'
import { companyQuery } from '../queries'
import { formatTime } from '../time'
import { fileUrl, loadReport, presets, reportList, type Compare, type Kind, type Options, type Report } from '../reports'

export function Reports() {
  return (
    <>
      <PageHeader title="Reports" plain="How the business is doing." help={pageHelp.reports} />
      <ul className="grid gap-3 sm:grid-cols-2">{reportList.map((r) => (
        <li key={r.kind}><Link to="/reports/$kind" params={{ kind: r.kind }} className="card block h-full p-4 hover:border-emerald-600"><span className="font-semibold">{r.name}</span><span className="block text-sm text-slate-600 dark:text-slate-400">{r.about}</span></Link></li>
      ))}</ul>
    </>
  )
}

/** Remembers each report's choices, so looking into a number and coming back doesn't lose them. */
const remembered = new Map<Kind, Options & { preset: string }>()

export function ReportPage() {
  const { kind } = useParams({ strict: false })
  const company = useQuery(companyQuery)
  const about = reportList.find((r) => r.kind === kind)
  if (!about) return <p>There's no report by that name.  <Link to="/reports" className="underline">See all reports</Link></p>
  if (!company.data) return company.error ? <ErrorNote error={company.error} /> : <Loading />
  return <Viewer key={about.kind} about={about} company={company.data} />
}

function Viewer({ about, company }: { about: (typeof reportList)[0]; company: Schemas['CompanyInfo'] }) {
  // A project can run across years, so its report can cover all of them.
  const ranges = [...presets(today(), company.fiscalYearStartMonth), ...(about.ever ? [{ label: 'Everything so far', from: earlier(company.booksBegin, today()), to: today() }] : [])]
  const [options, setOptions] = useState(() => remembered.get(about.kind) ?? { preset: 'This year to date', from: ranges[4].from, to: ranges[4].to, cashBasis: company.cashBasis, compare: 'None' as Compare, detail: false })
  const change = (patch: Partial<typeof options>) => { const next = { ...options, ...patch }; remembered.set(about.kind, next); setOptions(next) }
  const ready = options.to !== '' && (about.oneDay || options.from !== '')
  const sent: Options = { ...options, from: about.oneDay ? '' : options.from, to: about.now ? today() : options.to }
  const report = useQuery({ queryKey: ['report', about.kind, sent.from, sent.to, sent.cashBasis, sent.compare, sent.detail], queryFn: () => loadReport(about.kind, sent), enabled: ready, placeholderData: keepPreviousData })
  return (
    <>
      <Link to="/reports" className="text-sm underline underline-offset-2 print:hidden">All reports</Link>
      <header className="space-y-3 print:hidden">
        <div className="flex flex-wrap items-end justify-between gap-3">
          <div><h1 className="text-2xl font-semibold">{about.name}{about.term && <GlossaryTip term={about.term} />}</h1><p className="text-sm text-slate-600 dark:text-slate-400">{about.about}</p></div>
          {ready && <Downloads kind={about.kind} options={sent} />}
        </div>
        {about.kind === 'TaxSummary' && <p className="text-sm">Is something on the wrong line?  <Link to="/tax-lines" className="font-medium underline underline-offset-2">Choose tax lines</Link></p>}
        {about.kind === 'Budget' && <p className="text-sm"><Link to="/budgets" className="font-medium underline underline-offset-2">Make or change your budget</Link></p>}
        <HowThisWorks help={pageHelp[about.kind]} />
      </header>
      <section className="card flex flex-wrap items-end gap-4 p-4 print:hidden" aria-label="Choices">
        {about.now ? null : about.oneDay
          ? <Field label="As of">{(id) => <input id={id} type="date" className="input" value={options.to} onChange={(e) => change({ to: e.target.value, preset: '' })} />}</Field>
          : <>
            <Field label="Dates">{(id) => (
              <select id={id} className="input" value={options.preset} onChange={(e) => { const r = ranges.find((x) => x.label === e.target.value); change(r ? { preset: r.label, from: r.from, to: r.to } : { preset: '' }) }}>
                {ranges.map((r) => <option key={r.label}>{r.label}</option>)}<option value="">Other dates</option>
              </select>
            )}</Field>
            <Field label="From">{(id) => <input id={id} type="date" className="input" value={options.from} onChange={(e) => change({ from: e.target.value, preset: '' })} />}</Field>
            <Field label="To">{(id) => <input id={id} type="date" className="input" value={options.to} onChange={(e) => change({ to: e.target.value, preset: '' })} />}</Field>
          </>}
        {!about.noBasis && <Field label="Count income">{(id) => (
          <select id={id} className="input" value={options.cashBasis ? 'cash' : 'accrual'} onChange={(e) => change({ cashBasis: e.target.value === 'cash' })}><option value="cash">When paid (cash)</option><option value="accrual">When billed (accrual)</option></select>
        )}</Field>}
        {about.compare && <Field label="Compare with">{(id) => (
          <select id={id} className="input" value={options.compare} onChange={(e) => change({ compare: e.target.value as Compare })}>
            <option value="None">Nothing</option><option value="PreviousPeriod">{about.oneDay ? 'A month earlier' : 'The period before'}</option><option value="PreviousYear">A year earlier</option>{about.months && <option value="ByMonth">Month by month</option>}
          </select>
        )}</Field>}
        {about.detail && <label className="flex items-center gap-2 py-2 text-sm"><input type="checkbox" checked={options.detail} onChange={(e) => change({ detail: e.target.checked })} /> {about.detail}</label>}
      </section>
      <ErrorNote error={report.error} />
      {report.isLoading && <Loading />}
      {report.data && !report.error && <ReportTable report={report.data} dim={report.isPlaceholderData} />}
    </>
  )
}

const earlier = (a: string, b: string) => (a < b ? a : b)

const Downloads = ({ kind, options }: { kind: Kind; options: Options }) => (
  <div className="flex gap-2">
    <a href={fileUrl(kind, options, 'pdf')} download><Button><FileText size={16} /> PDF</Button></a>
    <a href={fileUrl(kind, options, 'excel')} download><Button><FileSpreadsheet size={16} /> Excel</Button></a>
  </div>
)

/** The entries behind one number. */
export function LedgerView() {
  const { account, from, to, basis } = useParams({ strict: false })
  const router = useRouter()
  const options: Options = { from: from ?? '', to: to ?? '', cashBasis: basis === 'cash', compare: 'None', accountId: Number(account), detail: false }
  const report = useQuery({ queryKey: ['report', 'ledger', account, from, to, basis], queryFn: () => loadReport('GeneralLedger', options) })
  return (
    <>
      <button type="button" className="text-sm underline underline-offset-2 print:hidden" onClick={() => router.history.back()}>Back</button>
      <header className="flex flex-wrap items-end justify-between gap-3 print:hidden"><div><h1 className="text-2xl font-semibold">{report.data?.title ?? 'Ledger'}</h1><p className="text-sm text-slate-600 dark:text-slate-400">The entries that make up this number.  Choose a date to open one.</p></div><Downloads kind="GeneralLedger" options={options} /></header>
      <ErrorNote error={report.error} />
      {report.isLoading && <Loading />}
      {report.data && <ReportTable report={report.data} />}
    </>
  )
}

type Row = Report['rows'][0]
const link = 'underline decoration-slate-400 underline-offset-2 hover:decoration-emerald-700 hover:text-emerald-800 dark:hover:text-emerald-300'

function EntryLink({ row, children }: { row: Row; children: React.ReactNode }) {
  const params = { id: String(row.transactionId) }
  switch (row.transactionId === null ? null : row.transactionType) {
    case 'Invoice': return <Link to="/invoices/$id" params={params} className={link}>{children}</Link>
    case 'CreditMemo': return <Link to="/credit-memos/$id" params={params} className={link}>{children}</Link>
    case 'Payment': return <Link to="/payments/$id" params={params} className={link}>{children}</Link>
    case 'Deposit': return <Link to="/deposits/$id" params={params} className={link}>{children}</Link>
    case 'Expense': return <Link to="/expenses/$id" params={params} className={link}>{children}</Link>
    case 'Payroll': return <Link to="/payroll/$id" params={params} className={link}>{children}</Link>
    case 'Transfer': return <Link to="/transfers" className={link}>{children}</Link>
    case 'Journal': return <Link to="/journal" className={link}>{children}</Link>
    case 'Refund': return <Link to="/refunds/$id" params={params} className={link}>{children}</Link>
    case 'OpeningBalance': return <Link to="/start" className={link}>{children}</Link>
    default: return children
  }
}

function ReportTable({ report: r, dim }: { report: Report; dim?: boolean }) {
  const texts = r.textColumns.length
  const isLedger = texts > 1
  const headings = r.textColumns.some((t) => t !== '') || r.columns.length > 1
  if (r.rows.length === 0 && r.kind === 'Budget') return <p className="card text-sm">You don't have a budget for these dates.  <Link to="/budgets" className="font-medium underline underline-offset-2">Make one</Link></p>
  if (r.rows.length === 0) return <p className="card text-sm text-slate-600 dark:text-slate-400">Nothing to show for these dates.{r.cashBasis && '  Unpaid invoices are left out on the cash basis; switch to accrual to see them.'}</p>
  return (
    <section className={`card overflow-x-auto p-0 print:border-0 print:shadow-none ${dim ? 'opacity-60' : ''}`} aria-busy={dim}>
      <div className="px-4 pt-4 pb-2 text-center"><p className="text-sm">{r.company}</p><h2 className="text-lg font-semibold">{r.title}</h2><p className="text-sm text-slate-600 dark:text-slate-400">{[r.period, r.basis].filter(Boolean).join(' · ')}</p></div>
      <table className="w-full text-sm" aria-label={r.title}>
        {headings && <thead className="border-b border-slate-300 text-left align-bottom dark:border-slate-700"><tr>
          {r.textColumns.map((t, i) => <th key={i} className="px-4 py-2">{t}</th>)}{r.columns.map((c, i) => <th key={i} className="px-4 py-2 text-right">{c.label}</th>)}
        </tr></thead>}
        <tbody>{r.rows.map((row, n) => {
          const strong = row.kind === 'Section' || row.kind === 'Subtotal' || row.kind === 'Total'
          const line = row.kind === 'Total' ? 'border-t-2 border-slate-400 dark:border-slate-500' : row.kind === 'Subtotal' ? 'border-t border-slate-300 dark:border-slate-700' : ''
          const spanned = isLedger && strong
          return (
            <tr key={n} className={`${strong ? 'font-semibold' : ''} ${row.kind === 'Detail' && !isLedger ? 'text-slate-600 dark:text-slate-400' : ''} ${line}`}>
              {spanned ? <th scope="row" colSpan={texts} className={`px-4 py-1.5 text-left ${row.kind === 'Section' ? 'pt-4' : ''}`}>{row.texts[texts - 1]}</th>
                : row.texts.map((t, i) => <td key={i} className={`px-4 py-1.5 ${row.kind === 'Section' ? 'pt-4' : ''} ${isLedger && i === 0 ? 'whitespace-nowrap' : ''}`} style={isLedger ? undefined : { paddingLeft: `${1 + row.level * 1.25}rem` }}>{row.projectId ? <Link to="/projects/$id" params={{ id: String(row.projectId) }} className={link}>{t}</Link> : i === 0 && row.kind === 'Detail' ? <EntryLink row={row}>{t}</EntryLink> : t}</td>)}
              {row.values.map((v, i) => {
                const c = r.columns[i]
                const shown = v === null ? '' : c.kind === 'Percent' ? `${v.toFixed(1)}%` : c.kind === 'Hours' ? formatTime(v) : formatMoney(v)
                return <td key={i} className={`px-4 py-1.5 text-right whitespace-nowrap tabular-nums ${row.kind === 'Section' ? 'pt-4' : ''}`}>
                  {v !== null && row.accountId !== null && !isLedger && c.from && c.to
                    ? <Link to="/reports/ledger/$account/$from/$to/$basis" params={{ account: String(row.accountId), from: c.from, to: c.to, basis: r.cashBasis ? 'cash' : 'accrual' }} className={link}>{shown}</Link> : shown}
                </td>
              })}
            </tr>
          )
        })}</tbody>
      </table>
      <div className="h-3" />
    </section>
  )
}
