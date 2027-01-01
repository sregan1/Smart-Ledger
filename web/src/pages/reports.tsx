import { useState } from 'react'
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useParams, useRouter, useSearch } from '@tanstack/react-router'
import { ChevronDown, FileSpreadsheet, FileText, FolderDown } from 'lucide-react'
import { api, unwrap, type Schemas } from '../api/client'
import { GlossaryTip, HowThisWorks, PageHeader } from '../components/help'
import { Button, Dialog, ErrorNote, Field, Loading } from '../components/ui'
import { formatDate, formatMoney, today } from '../format'
import { pageHelp } from '../help/pages'
import { accountsQuery, companyQuery, tagsQuery } from '../queries'
import { formatTime } from '../time'
import { fileUrl, loadReport, oneDayDates, presets, reportList, savedReportsQuery, type Compare, type Dates, type Kind, type Options, type Report, type Saved } from '../reports'

const muted = 'text-slate-600 dark:text-slate-400'
const cardLink = 'card block h-full p-4 hover:border-emerald-600'

export function Reports() {
  const saved = useQuery(savedReportsQuery)
  const client = useQueryClient()
  const [editing, setEditing] = useState<Schemas['ReportSetInfo'] | 'new'>()
  const remove = useMutation({ mutationFn: (id: number) => unwrap(api.DELETE('/api/report-sets/{id}', { params: { path: { id } } })), onSuccess: () => client.invalidateQueries({ queryKey: ['saved-reports'] }) })
  const mine = saved.data?.reports ?? []
  const nameOf = (id: number) => mine.find((r) => r.id === id)?.name ?? ''
  return (
    <>
      <PageHeader title="Reports" plain="How the business is doing." help={pageHelp.reports} />
      <ErrorNote error={saved.error ?? remove.error} />
      {mine.length > 0 && (
        <section className="space-y-3" aria-label="Your saved reports">
          <h2 className="font-semibold">Your saved reports</h2>
          <ul className="grid gap-3 sm:grid-cols-2">{mine.map((r) => (
            <li key={r.id}><Link to="/reports/$kind" params={{ kind: r.kind }} search={{ saved: r.id }} className={cardLink}><span className="font-semibold">{r.name}</span><span className={`block text-sm ${muted}`}>{reportList.find((x) => x.kind === r.kind)?.name}, {datesText(r)}</span></Link></li>
          ))}</ul>
          {saved.data!.sets.length > 0 && <ul className="card divide-y divide-slate-100 p-0 text-sm dark:divide-slate-800" aria-label="Sets of reports">{saved.data!.sets.map((s) => (
            <li key={s.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <div className="min-w-40 flex-1"><p className="font-medium">{s.name}</p><p className={muted}>{s.reportIds.map(nameOf).join(', ')}</p></div>
              <a href={`/api/report-sets/${s.id}/download`} download><Button variant="primary"><FolderDown size={16} /> Download</Button></a>
              <Button onClick={() => setEditing(s)}>Change</Button>
              <Button variant="ghost" disabled={remove.isPending} onClick={() => { if (window.confirm(`Delete the set ${s.name}?  The reports in it are kept.`)) remove.mutate(s.id) }}>Delete</Button>
            </li>
          ))}</ul>}
          <Button onClick={() => setEditing('new')}>New set of reports</Button>
        </section>
      )}
      {mine.length > 0 && <h2 className="font-semibold">All reports</h2>}
      <ul className="grid gap-3 sm:grid-cols-2">{reportList.map((r) => (
        <li key={r.kind}><Link to="/reports/$kind" params={{ kind: r.kind }} className={cardLink}><span className="font-semibold">{r.name}</span><span className={`block text-sm ${muted}`}>{r.about}</span></Link></li>
      ))}</ul>
      {editing && <SetForm set={editing === 'new' ? null : editing} reports={mine} onClose={() => setEditing(undefined)} />}
    </>
  )
}

const datesText = (r: Saved) => {
  const about = reportList.find((x) => x.kind === r.kind)
  if (about?.now) return 'as of now'
  if (about?.oneDay) return r.dates === 'Fixed' ? `as of ${formatDate(r.to)}` : `as of ${(oneDayDates.find((d) => d.key === r.dates)?.label ?? '').toLowerCase()}`
  return r.dates === 'Fixed' ? `${formatDate(r.from)} to ${formatDate(r.to)}` : r.dates === 'Everything' ? 'everything so far' : presets(today(), 1).find((p) => p.key === r.dates)!.label.toLowerCase()
}

function SetForm({ set, reports, onClose }: { set: Schemas['ReportSetInfo'] | null; reports: Saved[]; onClose: () => void }) {
  const client = useQueryClient()
  const [name, setName] = useState(set?.name ?? '')
  const [ids, setIds] = useState<number[]>(set?.reportIds ?? [])
  const save = useMutation({
    mutationFn: () => unwrap(set ? api.PUT('/api/report-sets/{id}', { params: { path: { id: set.id } }, body: { name, reportIds: ids } }) : api.POST('/api/report-sets', { body: { name, reportIds: ids } })),
    onSuccess: () => { void client.invalidateQueries({ queryKey: ['saved-reports'] }); onClose() },
  })
  return (
    <Dialog title={set ? 'Change set of reports' : 'New set of reports'} onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <p className="text-sm">A set downloads several saved reports in one file, each as a PDF and an Excel workbook.</p>
        <Field label="Name" hint="Such as Month end.">{(id) => <input id={id} className="input" required maxLength={80} value={name} onChange={(e) => setName(e.target.value)} />}</Field>
        <fieldset className="space-y-2 text-sm"><legend className="mb-1 font-medium">Reports, in the order you tick them</legend>
          {reports.map((r) => <label key={r.id} className="flex items-center gap-2"><input type="checkbox" checked={ids.includes(r.id)} onChange={(e) => setIds(e.target.checked ? [...ids, r.id] : ids.filter((x) => x !== r.id))} /> {r.name}{ids.includes(r.id) && <span className={muted}>{ids.indexOf(r.id) + 1}</span>}</label>)}
        </fieldset>
        <ErrorNote error={save.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending}>Save set</Button></div>
      </form>
    </Dialog>
  )
}

/** Remembers each report's choices, so looking into a number and coming back doesn't lose them. */
const remembered = new Map<string, Options & { preset: string }>()

export function ReportPage() {
  const { kind } = useParams({ strict: false })
  const { saved: id } = useSearch({ strict: false }) as { saved?: number }
  const company = useQuery(companyQuery)
  const saved = useQuery(savedReportsQuery)
  const about = reportList.find((r) => r.kind === kind)
  if (!about) return <p>There's no report by that name.  <Link to="/reports" className="underline">See all reports</Link></p>
  if (!company.data || !saved.data) return company.error ?? saved.error ? <ErrorNote error={company.error ?? saved.error} /> : <Loading />
  const one = saved.data.reports.find((r) => r.id === id && r.kind === kind)
  if (id && !one) return <p>That saved report is gone.  <Link to="/reports" className="underline">See all reports</Link></p>
  return <Viewer key={`${about.kind} ${one?.id ?? ''} ${one?.version ?? ''}`} about={about} company={company.data} saved={one} />
}

function Viewer({ about, company, saved }: { about: (typeof reportList)[0]; company: Schemas['CompanyInfo']; saved?: Saved }) {
  // A project can run across years, so its report can cover all of them.
  const ranges = [...presets(today(), company.fiscalYearStartMonth), ...(about.ever ? [{ key: 'Everything' as Dates, label: 'Everything so far', from: earlier(company.booksBegin, today()), to: today() }] : [])]
  const key = saved ? `${about.kind} ${saved.id} ${saved.version}` : about.kind
  const [options, setOptions] = useState((): Options & { preset: string } => remembered.get(key) ?? (saved
    ? { preset: ranges.find((r) => r.key === saved.dates)?.label ?? '', from: saved.from, to: saved.to, cashBasis: saved.cashBasis, compare: saved.compare, detail: saved.detail, accountId: saved.accountId ?? undefined, tagId: saved.tagId ?? undefined, hide: saved.hide }
    : { preset: 'This year to date', from: ranges[4].from, to: ranges[4].to, cashBasis: company.cashBasis, compare: 'None', detail: false, hide: [] }))
  const accounts = useQuery({ ...accountsQuery, enabled: !!about.account })
  const tags = useQuery({ ...tagsQuery, enabled: !!about.tags })
  const [saving, setSaving] = useState<'new' | 'same'>()
  const change = (patch: Partial<typeof options>) => { const next = { ...options, ...patch }; remembered.set(key, next); setOptions(next); }
  const ready = options.to !== '' && (about.oneDay || options.from !== '')
  const sent: Options = { ...options, from: about.oneDay ? '' : options.from, to: about.now ? today() : options.to }
  const report = useQuery({ queryKey: ['report', about.kind, sent.from, sent.to, sent.cashBasis, sent.compare, sent.detail, sent.accountId, sent.hide, sent.tagId], queryFn: () => loadReport(about.kind, sent), enabled: ready, placeholderData: keepPreviousData })
  return (
    <>
      <Link to="/reports" className="text-sm underline underline-offset-2 print:hidden">All reports</Link>
      <header className="space-y-3 print:hidden">
        <div className="flex flex-wrap items-end justify-between gap-3">
          <div><h1 className="text-2xl font-semibold wrap-anywhere">{saved?.name ?? about.name}{!saved && about.term && <GlossaryTip term={about.term} />}</h1><p className="text-sm text-slate-600 dark:text-slate-400">{saved ? `${about.name}.  ` : ''}{about.about}</p></div>
          <div className="flex flex-wrap gap-2">
            {ready && (saved ? <Button onClick={() => setSaving('same')}>Change or copy</Button> : <Button onClick={() => setSaving('new')}>Save this report</Button>)}
            {ready && <Downloads kind={about.kind} options={sent} />}
          </div>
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
          <select id={id} className="input" value={options.compare} onChange={(e) => change({ compare: e.target.value as Compare, ...(e.target.value === 'ByTag' ? { tagId: undefined } : {}) })}>
            <option value="None">Nothing</option><option value="PreviousPeriod">{about.oneDay ? 'A month earlier' : 'The period before'}</option><option value="PreviousYear">A year earlier</option>{about.months && <option value="ByMonth">Month by month</option>}{!!tags.data?.length && <option value="ByTag">Each tag</option>}
          </select>
        )}</Field>}
        {about.tags && !!tags.data?.length && options.compare !== 'ByTag' && <Field label="Tag">{(id) => (
          <select id={id} className="input" value={options.tagId ?? ''} onChange={(e) => change({ tagId: e.target.value === '' ? undefined : Number(e.target.value) })}><option value="">All of them</option>{tags.data.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}<option value={0}>No tag</option></select>
        )}</Field>}
        {about.account && <Field label="Account">{(id) => (
          <select id={id} className="input" value={options.accountId ?? ''} onChange={(e) => change({ accountId: Number(e.target.value) || undefined })}><option value="">All of them</option>{accounts.data?.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</select>
        )}</Field>}
        {!!report.data?.choices.length && <details className="relative">
          <summary className="input flex cursor-pointer list-none items-center gap-2">Columns <ChevronDown size={14} /></summary>
          <div className="absolute z-10 mt-1 w-56 space-y-2 rounded-md border border-slate-300 bg-white p-3 text-sm shadow-lg dark:border-slate-700 dark:bg-slate-900">{report.data.choices.map((c) => (
            <label key={c} className="flex items-center gap-2"><input type="checkbox" checked={!options.hide?.includes(c)} onChange={(e) => change({ hide: e.target.checked ? options.hide?.filter((h) => h !== c) : [...(options.hide ?? []), c] })} /> {c}</label>
          ))}</div>
        </details>}
        {about.detail && <label className="flex items-center gap-2 py-2 text-sm"><input type="checkbox" checked={options.detail} onChange={(e) => change({ detail: e.target.checked })} /> {about.detail}</label>}
      </section>
      <ErrorNote error={report.error} />
      {report.isLoading && <Loading />}
      {report.data && !report.error && <ReportTable report={report.data} dim={report.isPlaceholderData} />}
      {saving && <SaveForm about={about} saved={saving === 'same' ? saved : undefined} options={options} preset={ranges.find((r) => r.label === options.preset)?.key} onClose={() => setSaving(undefined)} />}
    </>
  )
}

function SaveForm({ about, saved, options, preset, onClose }: { about: (typeof reportList)[0]; saved?: Saved; options: Options; preset?: Dates; onClose: () => void }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const [name, setName] = useState(saved?.name ?? '')
  // One date on a report about a single day says nothing about how it should move along, so it's asked.
  const [dates, setDates] = useState<Dates>(about.oneDay ? (saved?.to === options.to ? saved.dates : options.to === today() ? 'ThisYearToDate' : 'Fixed') : preset ?? 'Fixed')
  const choices = about.oneDay ? oneDayDates : [...presets(today(), 1), ...(about.ever ? [{ key: 'Everything' as Dates, label: 'Everything so far' }] : [])]
  const refresh = () => client.invalidateQueries({ queryKey: ['saved-reports'] })
  const save = useMutation({
    mutationFn: (copy: boolean) => {
      const body: Schemas['SavedReportInput'] = { name, kind: about.kind, dates, from: dates === 'Fixed' && !about.oneDay ? options.from : null, to: dates === 'Fixed' ? options.to : null, cashBasis: options.cashBasis ?? true, compare: options.compare, detail: options.detail, accountId: options.accountId ?? null, tagId: options.tagId ?? null, hide: options.hide ?? [], version: saved?.version ?? 0 }
      return unwrap(saved && !copy ? api.PUT('/api/saved-reports/{id}', { params: { path: { id: saved.id } }, body }) : api.POST('/api/saved-reports', { body }))
    },
    onSuccess: async (r) => { await refresh(); onClose(); void navigate({ to: '/reports/$kind', params: { kind: about.kind }, search: { saved: r.id } }) },
  })
  const remove = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/saved-reports/{id}', { params: { path: { id: saved!.id } } })), onSuccess: async () => { await navigate({ to: '/reports' }); void refresh() } })
  return (
    <Dialog title={saved ? 'Change saved report' : 'Save this report'} onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate(false) }}>
        <p className="text-sm">This keeps the choices, not the numbers.  Each time you open it, the figures are up to date.</p>
        <Field label="Name">{(id) => <input id={id} className="input" required maxLength={80} value={name} onChange={(e) => { save.reset(); setName(e.target.value) }} />}</Field>
        {!about.now && <Field label={about.oneDay ? 'As of, each time you open it' : 'Dates, each time you open it'}>{(id) => (
          <select id={id} className="input" value={dates} onChange={(e) => setDates(e.target.value as Dates)}>
            {choices.map((c) => <option key={c.key} value={c.key}>{c.label}</option>)}
            <option value="Fixed">Always {about.oneDay ? formatDate(options.to) : `${formatDate(options.from)} to ${formatDate(options.to)}`}</option>
          </select>
        )}</Field>}
        <ErrorNote error={save.error ?? remove.error} />
        <div className="flex flex-wrap justify-end gap-2">
          {saved && <Button className="mr-auto" disabled={remove.isPending} onClick={() => { if (window.confirm(`Delete the saved report ${saved.name}?  Your books don't change.`)) remove.mutate() }}>Delete</Button>}
          {saved && <Button disabled={save.isPending} onClick={() => save.mutate(true)}>Save as a new one</Button>}
          <Button type="submit" variant="primary" disabled={save.isPending}>Save</Button>
        </div>
      </form>
    </Dialog>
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
  const { tag } = useSearch({ strict: false }) as { tag?: number }
  const router = useRouter()
  const options: Options = { from: from ?? '', to: to ?? '', cashBasis: basis === 'cash', compare: 'None', accountId: Number(account), detail: false, tagId: tag }
  const report = useQuery({ queryKey: ['report', 'ledger', account, from, to, basis, tag], queryFn: () => loadReport('GeneralLedger', options) })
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
    case 'Bill': case 'VendorCredit': return <Link to="/bills/$id" params={params} className={link}>{children}</Link>
    case 'BillPayment': return <Link to="/bill-payments/$id" params={params} className={link}>{children}</Link>
    case 'WriteOff': case 'Disposal': return <Link to="/equipment" className={link}>{children}</Link>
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
  if (r.rows.length === 0) return <p className="card text-sm text-slate-600 dark:text-slate-400">Nothing to show for these dates.{r.cashBasis && '  Unpaid invoices and bills are left out on the cash basis; switch to accrual to see them.'}</p>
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
                    ? <Link to="/reports/ledger/$account/$from/$to/$basis" params={{ account: String(row.accountId), from: c.from, to: c.to, basis: r.cashBasis ? 'cash' : 'accrual' }} search={c.tagId === null ? {} : { tag: c.tagId }} className={link}>{shown}</Link> : shown}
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
