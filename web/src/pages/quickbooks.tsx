import { useState } from 'react'
import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, sendFile, unwrap, type Schemas } from '../api/client'
import { PageHeader, Tip } from '../components/help'
import { readText } from '../components/import'
import { useClosedPeriod } from '../components/override'
import { Button, Dialog, ErrorNote, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatMoney } from '../format'
import { pageHelp } from '../help/pages'
import { accountsQuery } from '../queries'
import { MoveLink } from './move'
import { Compared, Portable } from './portable'
import { startQuery } from './start'

type Section = Schemas['HistorySection']
type Choice = Schemas['HistoryChoice']
type Result = Schemas['HistoryResult']
type Row = Schemas['HistoryRow']

const importsQuery = queryOptions({ queryKey: ['quickbooks'], queryFn: () => unwrap(api.GET('/api/quickbooks')) })

const sections: { key: Section; label: string; about: string }[] = [
  { key: 'Sales', label: 'Invoices and customer payments', about: 'Invoices, credit memos, sales receipts, and the payments for them.  Anything still unpaid can be collected here.' },
  { key: 'Expenses', label: 'Expenses', about: 'What you paid by check and card, plus bills, dated when you paid them.  Only what the money was for comes in, not the bank or card ledger.' },
  { key: 'Other', label: 'Other income and costs', about: 'Payroll, interest, depreciation, and journal entries.  Turn this on if you want old years to match the QuickBooks Profit & Loss.' },
]
const valueOf = (c: Choice) => (c.leave ? 'leave' : c.newType ? `new:${c.newType}` : c.accountId ? String(c.accountId) : '')

export function QuickBooks() {
  const client = useQueryClient()
  const start = useQuery(startQuery)
  const closed = useClosedPeriod()
  const [chosen, setChosen] = useState<Section[]>(['Sales', 'Expenses'])
  const [file, setFile] = useState<{ name: string; csv: string; id: string | null } | null>(null)
  const [portable, setPortable] = useState<Schemas['PortableInfo'] | null>(null)
  const [columns, setColumns] = useState<Record<string, number> | null>(null)
  const [choices, setChoices] = useState<Choice[]>([])

  // Kept while a change is worked out, so the page doesn't jump.
  const [result, setResult] = useState<Result | null>(null)
  const run = useMutation({
    mutationFn: (r: Schemas['HistoryRequest']) => unwrap(api.POST('/api/quickbooks', { body: r })), onSuccess: setResult, onError: () => setResult(null),
  })
  const look = (change: { file?: typeof file; sections?: Section[]; columns?: typeof columns; choices?: Choice[] }) => {
    const [f, s, c, a] = [change.file ?? file, change.sections ?? chosen, change.columns === undefined ? columns : change.columns, change.choices ?? choices]
    setFile(f); setChosen(s); setColumns(c); setChoices(a)
    if (f && !midYear) run.mutate({ fileName: f.name, csv: f.csv, fileId: f.id, columns: c, sections: s, choices: a, apply: false, overrideReason: null })
  }
  const open = useMutation({
    mutationFn: async (all: File[]) => {
      setPortable(null); setResult(null); setFile(null); run.reset()
      const f = all[0]
      if (all.length > 1 || /\.(zip|xlsx?)$/i.test(f.name)) {
        const form = new FormData()
        for (const one of all) form.append('files', one)
        const info = await sendFile<Schemas['PortableInfo']>('POST', '/api/quickbooks/online', form)
        return { name: info.fileName, csv: '', info }
      }
      if (!/\.(csv|txt)$/i.test(f.name)) return { name: f.name, csv: '', info: await sendFile<Schemas['PortableInfo']>('POST', `/api/quickbooks/file?name=${encodeURIComponent(f.name)}`, f) }
      return { name: f.name, csv: await readText(f), info: null }
    },
    // QuickBooks' own account types leave little to choose, so everything is on, and the years can match to the cent.
    onSuccess: (f) => { setPortable(f.info); look({ file: { name: f.name, csv: f.csv, id: f.info?.id ?? null }, columns: null, choices: [], sections: f.info ? ['Sales', 'Expenses', 'Other'] : chosen }) },
  })
  const save = useMutation({
    mutationFn: () => closed.run(async (overrideReason) => {
      done.reset()
      await done.mutateAsync({ fileName: file!.name, csv: file!.csv, fileId: file!.id, columns, sections: chosen, choices, apply: true, overrideReason })
    }, () => { window.scrollTo(0, 0); void client.invalidateQueries() }),
  })
  const done = useMutation({ mutationFn: (r: Schemas['HistoryRequest']) => unwrap(api.POST('/api/quickbooks', { body: r })) })
  const again = () => { done.reset(); save.reset(); run.reset(); setResult(null); setFile(null); setColumns(null); setPortable(null); setChoices([]); open.reset() }

  const midYear = start.data?.midYear ?? false
  const waiting = result?.accounts.filter((a) => a.needsChoice).length ?? 0
  if (start.isPending) return <Loading />
  if (start.isError) return <ErrorNote error={start.error} />
  const { asOf, booksBegin } = start.data
  // A portable file adds three steps before the history itself.
  const step = portable ? 5 : 2

  return (
    <>
      <PageHeader title="Bring in QuickBooks history" plain="Older invoices and expenses, so you can look back and compare years." help={pageHelp.quickbooks} actions={<MoveLink />} />
      {done.data ? <Finished result={done.data} onAgain={again} /> : <>
        <section className="card space-y-3 text-sm">
          <h2 className="font-semibold">1. Choose your QuickBooks file</h2>
          <p><b>Easiest: a portable company file.</b>  In QuickBooks Desktop, choose <b>File</b>, <b>Create Copy</b>, <b>Portable company file</b>, and save it.  That one file (.qbm) has your lists, your balances, and your history, so there's the least to type and check.</p>
          <div><p><b>QuickBooks Online:</b> export your data, which gives you one .zip file.  This is new, so look over everything before you import.</p>
            <ol className="mt-2 list-decimal space-y-1 pl-5">
              <li>Choose the gear, then <b>Export data</b>.</li>
              <li>Set the dates to <b>All dates</b>.  Under <b>Reports</b>, turn on <b>Journal</b>, <b>Balance Sheet</b>, and <b>Profit and Loss</b>.  Under <b>Lists</b>, turn on <b>Customers</b> and <b>Vendors</b>.</li>
              <li>Choose <b>Export to Excel</b>, and then choose that .zip file here.</li>
            </ol>
            <p className="mt-2 text-slate-600 dark:text-slate-400">Also worth having: under <b>Reports</b>, open <b>Account List</b> and export it to Excel, which says what kind each account is.  Then choose both files at once.  QuickBooks Online changes its pages often, so yours may look a little different.</p>
          </div>
          <details><summary className="cursor-pointer">Use a QuickBooks Desktop report instead</summary>
            <ol className="mt-2 list-decimal space-y-1 pl-5">
              <li>In QuickBooks Desktop, choose <b>Reports</b>, <b>Accountant & Taxes</b>, then <b>Journal</b>.</li>
              <li>Set <b>Dates</b> to <b>All</b>, so each payment can find its invoice.  If there's an <b>Expand</b> button, click it.</li>
              <li>Choose <b>Excel</b>, <b>Create New Worksheet</b>, then <b>Create a comma separated values (.csv) file</b>, and save it.</li>
            </ol>
            <p className="mt-2 text-slate-600 dark:text-slate-400">A report brings in history only.  For addresses and emails too, import your <Link to="/customers" className="underline underline-offset-2">customer list</Link> and <Link to="/vendors" className="underline underline-offset-2">vendor list</Link> first.</p>
          </details>
          <label className="block font-medium">QuickBooks file (.qbm, .zip, .xlsx, or .csv)
            <input type="file" multiple accept=".qbm,.zip,.xlsx,.xls,.csv,text/csv" disabled={open.isPending || run.isPending} className="mt-1 block font-normal" onChange={(e) => {
              const all = [...(e.target.files ?? [])]
              e.target.value = ''
              if (all.length > 0) open.mutate(all)
            }} />
          </label>
          {(open.isPending || file) && <p role="status">{open.isPending ? `Reading ${open.variables.length === 1 ? open.variables[0].name : `${open.variables.length} files`}…` : run.isPending ? `Checking ${file!.name}…` : file!.name}</p>}
          <ErrorNote error={open.error ?? run.error} />
          <p className="text-slate-600 dark:text-slate-400">The file is read on this computer, and never changed or sent anywhere.  Everything through {formatDate(asOf)} can come in.  From {formatDate(booksBegin)} on, your books are here.</p>
        </section>
        {portable && <Portable info={portable} onChange={setPortable} />}
        {midYear ? <ErrorNote error={new Error("Your books begin partway through a year, so your starting balances already include this year's income and costs.  Importing them would count them twice.")} /> : <>
          <section className="card space-y-3 text-sm">
            <h2 className="font-semibold">{step}. Choose {portable ? 'which history' : 'what'} to bring in</h2>
            <div className="space-y-3">{sections.map((s) => (
              <label key={s.key} className="flex items-start gap-3">
                <input type="checkbox" className="mt-1" checked={chosen.includes(s.key)} disabled={run.isPending} onChange={(e) => look({ sections: e.target.checked ? [...chosen, s.key] : chosen.filter((x) => x !== s.key) })} />
                <span><span className="font-medium">{s.label}</span><span className="block text-slate-600 dark:text-slate-400">{s.about}</span></span>
              </label>
            ))}</div>
            <p><b>Never brought in:</b> bank and card ledgers, transfers, and card payments.  A deposit comes in only if it paid an invoice or has income on it.  Your <Link to="/start" className="underline underline-offset-2">starting balances</Link> cover those, and importing history doesn't change them.</p>
          </section>
          {result && (!result.canRead || columns) && <Columns result={result} onChange={(c) => look({ columns: c })} />}
          {result?.canRead && <>
            {result.accounts.length > 0 && <Accounts step={step + 1} result={result} waiting={waiting} busy={run.isPending} onChange={(c) => look({ choices: [...choices.filter((x) => x.name !== c.name || x.use !== c.use), c] })} />}
            <Review step={step + 2} result={result} />
            <section className="card space-y-3 text-sm">
              <h2 className="font-semibold">{step + 3}. Import</h2>
              <p>A backup is made first.  You can take the whole import out again later, at the bottom of this page.</p>
              {waiting > 0 && <p className="text-red-700 dark:text-red-400">Choose where {waiting === 1 ? 'one account belongs' : `${waiting} accounts belong`} in step {step + 1} first.</p>}
              <ErrorNote error={save.error} />
              <Button variant="primary" disabled={waiting > 0 || result.importing === 0 || run.isPending || save.isPending} onClick={() => save.mutate()}>{save.isPending ? 'Importing.  This can take a minute…' : `Import ${result.importing.toLocaleString()} ${result.importing === 1 ? 'transaction' : 'transactions'}`}</Button>
            </section>
          </>}
        </>}
      </>}
      {closed.dialog}
      <Past />
    </>
  )
}

function Columns({ result, onChange }: { result: Result; onChange: (columns: Record<string, number>) => void }) {
  const map = result.columns as Record<string, number>
  return (
    <section className="card space-y-3 text-sm">
      <h2 className="font-semibold">Which column is which?</h2>
      {!result.canRead && <p>Smart Ledger couldn't tell the columns apart.  It needs the type, date, and account, plus either debit and credit or one amount.</p>}
      <div className="grid gap-2 sm:grid-cols-2">{result.fields.map((f) => (
        <label key={f.key} className="flex items-center justify-between gap-2"><span>{f.label}{f.required && ' (required)'}</span>
          <select className="input max-w-48" value={map[f.key] ?? -1} onChange={(e) => onChange({ ...map, [f.key]: Number(e.target.value) })}>
            <option value={-1}>Not in file</option>{result.headers.map((h, i) => h && <option key={i} value={i}>{h}</option>)}
          </select>
        </label>
      ))}</div>
    </section>
  )
}

function Accounts({ step, result, waiting, busy, onChange }: { step: number; result: Result; waiting: number; busy: boolean; onChange: (choice: Choice) => void }) {
  const accounts = useQuery(accountsQuery)
  const income = (accounts.data ?? []).filter((a) => a.isActive && (a.type === 'Income' || a.type === 'OtherIncome'))
  const costs = (accounts.data ?? []).filter((a) => a.isActive && (a.type === 'CostOfServices' || a.type === 'Expense' || a.type === 'OtherExpense'))
  const change = (c: Choice, value: string) => onChange({ name: c.name, use: c.use, accountId: /^\d+$/.test(value) ? Number(value) : null, newType: value.startsWith('new:') ? (value.slice(4) as Schemas['AccountType']) : null, leave: value === 'leave' })
  return (
    <section className="card space-y-3 text-sm">
      <h2 className="font-semibold">{step}. Check where each account goes</h2>
      <p>Accounts with the same name are matched for you.  For the rest, pick one of yours, or add a new one.  Leave out loans, owner draws, equipment, and anything else that isn't income or a cost, because your starting balances cover those.</p>
      {result.ownAccounts.length > 0 && <p className="text-slate-600 dark:text-slate-400">Seen as your own bank accounts and cards, so left out: {result.ownAccounts.join(', ')}.</p>}
      <ErrorNote error={accounts.error} />
      {waiting > 0 && <p className="font-medium text-red-700 dark:text-red-400">{waiting === 1 ? 'One needs' : `${waiting} need`} your choice.</p>}
      <ul className="divide-y divide-slate-100 dark:divide-slate-800">{result.accounts.map((a) => (
        <li key={`${a.use} ${a.name}`} className="grid items-center gap-x-4 gap-y-1 py-2 sm:grid-cols-[1fr_20rem]">
          <span><span className="font-medium">{a.name}</span><span className="block text-slate-600 dark:text-slate-400">{a.use === 'Sales' ? 'On invoices' : 'Spending and other'}, {a.lines} {a.lines === 1 ? 'line' : 'lines'}, {formatMoney(Math.abs(a.amount))}</span></span>
          <select className="input" aria-label={`Where ${a.name} goes`} aria-invalid={a.needsChoice} disabled={busy} value={valueOf(a.choice)} onChange={(e) => change(a.choice, e.target.value)}>
            <option value="" disabled>Choose…</option>
            {a.use === 'Costs' && <option value="leave">Leave out: not income or a cost</option>}
            <optgroup label="Add a new account"><option value="new:Income">Add as income</option>{a.use === 'Costs' && <><option value="new:Expense">Add as an expense</option><option value="new:CostOfServices">Add as a cost of doing client work</option></>}</optgroup>
            <optgroup label="Your income accounts">{income.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</optgroup>
            {a.use === 'Costs' && <optgroup label="Your expense accounts">{costs.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</optgroup>}
          </select>
        </li>
      ))}</ul>
    </section>
  )
}

const views = { look: 'Worth a look', in: 'Coming in', out: 'Left out' }

function Review({ step, result }: { step: number; result: Result }) {
  const lists: Record<keyof typeof views, Row[]> = { look: result.rows.filter((r) => r.needsLook), in: result.rows.filter((r) => r.willImport), out: result.rows.filter((r) => !r.willImport) }
  const [picked, setPicked] = useState<keyof typeof views | null>(null)
  const [all, setAll] = useState(false)
  const view = picked ?? (lists.look.length > 0 ? 'look' : 'in')
  const shown = all ? lists[view] : lists[view].slice(0, 50)
  const wrong = result.owed.filter((o) => o.oldBooks !== o.here)
  const names = (label: string, list: string[]) => list.length > 0 && <details><summary className="cursor-pointer">{list.length} new {label}</summary><p className="mt-1 text-slate-600 dark:text-slate-400">{list.join('; ')}</p></details>
  return (
    <section className="card space-y-4 text-sm">
      <h2 className="font-semibold">{step}. Check what will happen</h2>
      <p role="status"><b>{result.importing.toLocaleString()} will come in</b>, and {result.skipping.toLocaleString()} will be left out.</p>
      {names('customers', result.newCustomers)}{names('vendors', result.newVendors)}
      <div className="flex flex-wrap gap-2" role="group" aria-label="Which transactions to show">{(Object.keys(views) as (keyof typeof views)[]).map((v) => (
        <Button key={v} variant={view === v ? 'primary' : 'secondary'} aria-pressed={view === v} onClick={() => { setPicked(v); setAll(false) }}>{views[v]} ({lists[v].length.toLocaleString()})</Button>
      ))}</div>
      {lists[view].length === 0 ? <p className="text-slate-600 dark:text-slate-400">Nothing here.</p> : (
        <div className="max-h-96 overflow-auto rounded border border-slate-200 dark:border-slate-800"><table className="w-full" aria-label={views[view]}>
          <thead className="text-left"><tr><th className="px-2 py-1">Date</th><th className="px-2 py-1">What</th><th className="px-2 py-1">Who</th><th className="px-2 py-1 text-right">Amount</th></tr></thead>
          <tbody>{shown.map((r, i) => (
            <tr key={i} className="border-t border-slate-100 align-top dark:border-slate-800">
              <td className="px-2 py-1 whitespace-nowrap">{r.date === '0001-01-01' ? '' : formatDate(r.date)}</td>
              <td className="px-2 py-1">{r.type} {r.number}{r.note && <span className="block text-slate-600 dark:text-slate-400">{r.note}</span>}</td>
              <td className="px-2 py-1">{r.name}</td>
              <td className="px-2 py-1 text-right tabular-nums">{formatMoney(r.amount)}</td>
            </tr>
          ))}</tbody>
        </table></div>
      )}
      {lists[view].length > shown.length && <Button onClick={() => setAll(true)}>Show all {lists[view].length.toLocaleString()}</Button>}
      {result.owed.length > 0 && <div className="space-y-2">
        <h3 className="font-medium">What customers owed on {formatDate(result.asOf)} <Tip>Compare the QuickBooks column with its own A/R Aging Summary for that date.</Tip></h3>
        {wrong.length === 0 ? <p className="text-emerald-700 dark:text-emerald-400">Every customer matches QuickBooks.</p>
          : <p className="text-red-700 dark:text-red-400">{wrong.length === 1 ? 'One customer differs' : `${wrong.length} customers differ`}.  Something above was left out or needs a look.  Money that's in QuickBooks twice is counted once here, which also shows as a difference.  You can still import, and correct it afterward.</p>}
        <table className="w-full max-w-xl" aria-label="What customers owed"><thead className="text-left"><tr><th className="py-1">Customer</th><th className="py-1 text-right">In QuickBooks</th><th className="py-1 text-right">Here</th></tr></thead>
          <tbody>{result.owed.map((o) => <tr key={o.customer} className={`border-t border-slate-100 dark:border-slate-800 ${o.oldBooks !== o.here ? 'text-red-700 dark:text-red-400' : ''}`}><td className="py-1">{o.customer}</td><td className="py-1 text-right tabular-nums">{formatMoney(o.oldBooks)}</td><td className="py-1 text-right tabular-nums">{formatMoney(o.here)}</td></tr>)}</tbody>
        </table>
      </div>}
    </section>
  )
}

function Finished({ result, onAgain }: { result: Result; onAgain: () => void }) {
  return (
    <section className="card space-y-4 text-sm">
      <SuccessNote>{result.importing.toLocaleString()} {result.importing === 1 ? 'transaction' : 'transactions'} came in.  Your starting balances haven't changed.</SuccessNote>
      {result.compare.length > 0 ? <Compared years={result.compare} /> : <>
      <h2 className="font-semibold">Compare each year with QuickBooks</h2>
      <p>In QuickBooks, open the Profit & Loss for the same dates, with <b>Cash</b> as the report basis.  It will differ by anything you left out.</p>
      <table className="w-full max-w-2xl" aria-label="Imported years"><thead className="text-left"><tr><th className="py-1">Year</th><th className="py-1 text-right">Income</th><th className="py-1 text-right">Costs</th><th className="py-1 text-right">Profit</th></tr></thead>
        <tbody>{result.years.map((y) => <tr key={y.from} className="border-t border-slate-100 dark:border-slate-800"><td className="py-1">{formatDate(y.from)} to {formatDate(y.to)}</td><td className="py-1 text-right tabular-nums">{formatMoney(y.income)}</td><td className="py-1 text-right tabular-nums">{formatMoney(y.costs)}</td><td className="py-1 text-right tabular-nums">{formatMoney(y.profit)}</td></tr>)}</tbody>
      </table>
      </>}
      <div className="flex flex-wrap gap-2"><Link to="/reports/$kind" params={{ kind: 'ProfitAndLoss' }}><Button>See Profit & Loss</Button></Link><Link to="/invoices"><Button>See invoices</Button></Link><Button variant="ghost" onClick={onAgain}>Import another file</Button></div>
    </section>
  )
}

function Past() {
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const imports = useQuery(importsQuery)
  const [asking, setAsking] = useState<Schemas['HistoryImportInfo'] | null>(null)
  const remove = useMutation({
    mutationFn: (id: number) => closed.run((overrideReason) => unwrap(api.DELETE('/api/quickbooks/{id}', { params: { path: { id }, query: { overrideReason: overrideReason ?? undefined } } })), () => { setAsking(null); void client.invalidateQueries() }),
  })
  if (!imports.data?.length) return <ErrorNote error={imports.error} />
  return (
    <section className="card space-y-3 text-sm">
      <h2 className="font-semibold">What you've imported</h2>
      <p className="text-sm">Old books usually carry a few mistakes along.  <Link to="/clean-up" className="font-medium underline underline-offset-2">Look over the likely ones</Link>, one at a time.</p>
      <ul className="divide-y divide-slate-100 dark:divide-slate-800">{imports.data.map((i) => (
        <li key={i.id} className="flex flex-wrap items-center gap-3 py-2"><span className="flex-1"><span className="font-medium">{i.fileName}</span><span className="block text-slate-600 dark:text-slate-400">{i.entries.toLocaleString()} entries from {formatDate(i.from)} to {formatDate(i.to)}</span></span><Button onClick={() => { remove.reset(); setAsking(i) }}>Take it out</Button></li>
      ))}</ul>
      {asking && <Dialog title="Take this import out?" onClose={() => setAsking(null)}>
        <div className="space-y-4 text-sm">
          <p>This deletes the {asking.entries.toLocaleString()} entries that came from {asking.fileName}.  Customers, vendors, and accounts it added stay.  A backup is made first, and you can import the file again.</p>
          <ErrorNote error={remove.error} />
          <div className="flex justify-end gap-2"><Button onClick={() => setAsking(null)}>Cancel</Button><Button variant="danger" disabled={remove.isPending} onClick={() => remove.mutate(asking.id)}>Take it out</Button></div>
        </div>
      </Dialog>}
      {closed.dialog}
    </section>
  )
}
