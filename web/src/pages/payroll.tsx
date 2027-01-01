import { useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useBlocker, useNavigate } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { api, unwrap, type Schemas } from '../api/client'
import { Files } from '../components/files'
import { PageHeader } from '../components/help'
import { useClosedPeriod } from '../components/override'
import { EffectPreview } from '../components/preview'
import { DataTable } from '../components/table'
import { Button, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { VoidDialog } from '../components/void'
import { formatDate, formatMoney, parseNumber, toCents } from '../format'
import { pageHelp } from '../help/pages'
import { accountsQuery, companyQuery } from '../queries'
import { payRunQuery, payrollQuery, payStartQuery } from '../spending'

type Row = Schemas['PayRunSummary']
type Input = Schemas['PayRunInput']
type Accounts = Schemas['AccountInfo'][]
const muted = 'text-slate-600 dark:text-slate-400'

const columns: ColumnDef<Row>[] = [
  { accessorKey: 'date', header: 'Payday', cell: ({ row: { original: r } }) => <Link to="/payroll/$id" params={{ id: String(r.id) }} className="font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300">{formatDate(r.date)}</Link> },
  { accessorKey: 'memo', header: 'Note' },
  ...(['gross', 'takeHome', 'cost'] as const).map((key, i): ColumnDef<Row> => ({ accessorKey: key, header: ['Gross wages', 'Take-home', 'Total cost'][i], meta: { right: true }, cell: ({ row: { original: r } }) => <span className={r.isVoid ? 'line-through' : ''}>{formatMoney(r[key])}</span> })),
  { id: 'note', header: '', accessorFn: (r) => (r.isVoid ? 'Void' : '') },
]

export function Payroll() {
  const payroll = useQuery(payrollQuery)
  const create = <Link to="/payroll/new"><Button variant="primary">New pay run</Button></Link>
  const owed = payroll.data?.owed
  return (
    <>
      <PageHeader title="Payroll" plain="What your payroll provider did each payday, recorded in your books." help={pageHelp.payroll} actions={create} />
      <ErrorNote error={payroll.error} />
      {payroll.isPending ? <Loading /> : payroll.data?.runs.length === 0
        ? <EmptyState title="No pay runs yet" action={create}>After each payday, copy the totals from your provider's summary.  Smart Ledger checks that they agree, and puts each one in the right place.  It never works out taxes, and never files anything.</EmptyState>
        : payroll.data && owed && <>
          {owed.total > 0 && (
            <section className="card space-y-3 text-sm" aria-label="Payroll taxes not paid yet">
              <div className="flex flex-wrap items-baseline justify-between gap-3"><h2 className="text-base font-semibold">Payroll taxes not paid yet</h2><span className="text-xl font-semibold tabular-nums">{formatMoney(owed.total)}</span></div>
              <ul className="space-y-1">
                {owed.earlier > 0 && <li className="flex justify-between gap-4"><span>From before your first pay run here</span><span className="tabular-nums">{formatMoney(owed.earlier)}</span></li>}
                {owed.open.map((o) => <li key={o.payRunId} className="flex justify-between gap-4"><Link className="underline underline-offset-2" to="/payroll/$id" params={{ id: String(o.payRunId) }}>Payday {formatDate(o.date)}</Link><span className="tabular-nums">{formatMoney(o.amount)}</span></li>)}
              </ul>
              <p className={muted}>If you import your bank, the withdrawal is recognized by its amount.  Otherwise, <a className="underline underline-offset-2" href={`/expenses/new?category=${payroll.data.owedAccountId}&amount=${owed.total}&memo=Payroll taxes`}>record the payment</a>.  It isn't a new cost: it only pays what you already owe.</p>
            </section>
          )}
          <DataTable data={payroll.data.runs} columns={columns} label="Pay runs" />
        </>}
    </>
  )
}

export function PayRunEditor({ id }: { id?: number }) {
  const start = useQuery({ ...payStartQuery, enabled: id === undefined })
  const run = useQuery({ ...payRunQuery(id ?? 0), enabled: id !== undefined })
  const payroll = useQuery(payrollQuery)
  const accounts = useQuery(accountsQuery)
  const input = id === undefined ? start.data : run.data?.input
  const error = start.error ?? run.error ?? accounts.error ?? payroll.error
  if (error) return <ErrorNote error={error} />
  if (!input || !accounts.data || !payroll.data || start.isFetching) return <Loading />
  return <Form key={input.version} id={id} input={input} accounts={accounts.data} isFirst={!payroll.data.runs.some((r) => !r.isVoid)} />
}

const amounts = ['officer', 'wages', 'withheld', 'otherHeld', 'employerTaxes', 'contributions', 'takeHome'] as const
type Amount = (typeof amounts)[number]

function Form({ id, input, accounts, isFirst }: { id?: number; input: Input; accounts: Accounts; isFirst: boolean }) {
  const client = useQueryClient()
  // Only a corporation has officers.  Anyone else's owner isn't paid wages.
  const kind = useQuery(companyQuery).data?.kind
  const hasOfficers = input.officer !== 0 || (kind !== 'SoleProprietor' && kind !== 'Partnership')
  const navigate = useNavigate()
  const closed = useClosedPeriod()
  const [form, setForm] = useState({ date: input.date, bankAccountId: input.bankAccountId, allAtOnce: input.allAtOnce, reference: input.reference, memo: input.memo, accounts: input.accounts })
  const [typed, setTyped] = useState(() => Object.fromEntries(amounts.map((a) => [a, input[a] ? input[a].toFixed(2) : ''])) as Record<Amount, string>)
  const dirty = useRef(false)
  useBlocker({ shouldBlockFn: () => dirty.current && !window.confirm('Leave without saving this pay run?'), enableBeforeUnload: () => dirty.current })
  // A blank means none.
  const cents = Object.fromEntries(amounts.map((a) => [a, typed[a].trim() ? toCents(parseNumber(typed[a])) : 0])) as Record<Amount, number>
  const takeHome = cents.officer + cents.wages - cents.withheld - cents.otherHeld
  const leaves = form.allAtOnce ? cents.officer + cents.wages + cents.employerTaxes + cents.contributions : takeHome
  const later = form.allAtOnce ? 0 : cents.withheld + cents.otherHeld + cents.employerTaxes + cents.contributions
  const started = cents.officer + cents.wages > 0
  const body = (overrideReason: string | null): Input => {
    if (amounts.some((a) => Number.isNaN(cents[a]))) throw new Error("An amount isn't a number.  Use digits, such as 4000.00.")
    if (!typed.takeHome.trim() && takeHome !== 0) throw new Error("Enter the take-home pay from your provider's summary.  It's how the other amounts are checked.")
    return { ...form, ...(Object.fromEntries(amounts.map((a) => [a, cents[a] / 100])) as Record<Amount, number>), version: input.version, overrideReason }
  }
  const preview = useMutation({ mutationFn: async () => unwrap(api.POST('/api/payroll/preview', { body: body(null) })) })
  const save = useMutation({
    mutationFn: async () => {
      let saved: Schemas['PayRunInfo']
      await closed.run(async (reason) => { saved = await unwrap(id !== undefined ? api.PUT('/api/payroll/{id}', { params: { path: { id } }, body: body(reason) }) : api.POST('/api/payroll', { body: body(reason) })) },
        () => { dirty.current = false; void client.invalidateQueries(); void navigate({ to: '/payroll/$id', params: { id: String(saved.id) } }) })
    },
  })
  const touched = () => { dirty.current = true; preview.reset(); save.reset() }
  const change = (patch: Partial<typeof form>) => { touched(); setForm({ ...form, ...patch }) }
  const money = (key: Amount, label: string, hint: string) => (
    <Field label={label} hint={hint}>{(f) => <input id={f} className="input text-right" inputMode="decimal" placeholder="0.00" value={typed[key]} onChange={(e) => { touched(); setTyped({ ...typed, [key]: e.target.value }) }} />}</Field>
  )
  const account = (key: keyof Input['accounts'], label: string, types: string[]) => (
    <Field label={label}>{(f) => <select id={f} className="input" value={form.accounts[key] ?? ''} onChange={(e) => change({ accounts: { ...form.accounts, [key]: Number(e.target.value) || null } })}><option value="">Choose an account</option>{accounts.filter((a) => types.includes(a.type) && (a.isActive || a.id === form.accounts[key])).map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</select>}</Field>
  )
  const costs = ['Expense', 'CostOfServices', 'OtherExpense']
  const missing = (cents.officer && !form.accounts.officerId) || (cents.wages && !form.accounts.wagesId) || (cents.employerTaxes && !form.accounts.taxId) || (cents.contributions && !form.accounts.contributionId) || (later && !form.accounts.owedId)
  const off = toCents(parseNumber(typed.takeHome)) - takeHome
  return (
    <>
      <PageHeader title={id === undefined ? 'New pay run' : 'Edit pay run'} plain="Copy these from the summary your payroll provider gives you for this payday." help={pageHelp.payroll} />
      {id === undefined && !isFirst && <p className="card p-4 text-sm">Filled in from last time.  Check the date and each amount against this payday's summary.</p>}
      <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <section className="card grid gap-4 sm:grid-cols-2" aria-label="Payday">
          <Field label="Payday" hint="The day people are paid, not the end of the pay period.">{(f) => <input id={f} className="input" type="date" required value={form.date} onChange={(e) => change({ date: e.target.value })} />}</Field>
          <Field label="Paid from">{(f) => <select id={f} className="input" required value={form.bankAccountId} onChange={(e) => change({ bankAccountId: Number(e.target.value) })}>{accounts.filter((a) => a.type === 'Bank' && (a.isActive || a.id === form.bankAccountId)).map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</select>}</Field>
        </section>
        <section className="card space-y-4" aria-label="Wages">
          <h2 className="font-semibold">1. Wages, before anything is taken out</h2>
          <div className="grid gap-4 sm:grid-cols-2">
            {hasOfficers && money('officer', 'Officer wages', "Yours, and any other shareholder's who works in the business.  The corporation's tax return lists these on their own line.")}
            {hasOfficers ? money('wages', 'Other wages', 'Everyone else.  Leave blank if there\'s nobody else.') : money('wages', 'Wages', 'For employees.')}
          </div>
          {!hasOfficers && <p className={muted}>{kind === 'Partnership' ? 'Partners aren\'t paid wages.  Record what they\'re paid for their work as an expense, under Guaranteed Payments to Partners.' : 'You aren\'t an employee of your own business.  Money you take out is a transfer to Owner\'s Draws.'}</p>}
        </section>
        <section className="card space-y-4" aria-label="Taken out of pay">
          <h2 className="font-semibold">2. Taken out of pay</h2>
          <div className="grid gap-4 sm:grid-cols-2">
            {money('withheld', 'Employee taxes', 'Income tax, Social Security, and Medicare held back from pay.')}
            {money('otherHeld', 'Other amounts held back', 'Such as retirement or health insurance.  Often blank.')}
          </div>
          <div className="grid items-start gap-4 border-t border-slate-200 pt-4 sm:grid-cols-2 dark:border-slate-800">
            {money('takeHome', 'Take-home pay', 'Also called net pay.')}
            {started && typed.takeHome.trim() !== '' && !Number.isNaN(off) && !Number.isNaN(takeHome) && (off === 0
              ? <p role="status" className="self-center text-sm font-medium text-emerald-700 dark:text-emerald-400">The numbers agree.</p>
              : <p role="status" className="self-center text-sm text-red-700 dark:text-red-400">Wages less what's taken out come to {formatMoney(takeHome / 100)}.  You're {formatMoney(Math.abs(off) / 100)} {off > 0 ? 'over' : 'short'}.</p>)}
          </div>
        </section>
        <section className="card space-y-4" aria-label="What the company adds">
          <h2 className="font-semibold">3. What the company pays on top</h2>
          <div className="grid gap-4 sm:grid-cols-2">
            {money('employerTaxes', 'Employer taxes', "The company's own share: Social Security, Medicare, and unemployment.")}
            {money('contributions', 'Company contributions', 'Retirement or insurance the company pays for.  Often blank.')}
          </div>
        </section>
        <fieldset className="card space-y-3 text-sm">
          <legend className="sr-only">How it leaves your bank</legend>
          <h2 className="text-base font-semibold">4. How it leaves your bank</h2>
          <label className="flex items-start gap-2"><input className="mt-1" type="radio" name="leaves" checked={!form.allAtOnce} onChange={() => change({ allAtOnce: false })} /><span><b>Pay first, taxes separately.</b>  Taxes are kept as money you owe until they're withdrawn.</span></label>
          <label className="flex items-start gap-2"><input className="mt-1" type="radio" name="leaves" checked={form.allAtOnce} onChange={() => change({ allAtOnce: true })} /><span><b>One withdrawal for everything.</b></span></label>
          {started && !Number.isNaN(leaves) && !Number.isNaN(later) && <p aria-live="polite" className={muted}>Your bank should show a withdrawal of <b className="tabular-nums">{formatMoney(leaves / 100)}</b>{later > 0 && <>, and <b className="tabular-nums">{formatMoney(later / 100)}</b> more for taxes and other amounts</>}.  It costs the business {formatMoney((cents.officer + cents.wages + cents.employerTaxes + cents.contributions) / 100)} in all.</p>}
        </fieldset>
        <details className="card" open={missing ? true : undefined}>
          <summary className="cursor-pointer font-semibold">Accounts used, and notes</summary>
          <div className="mt-4 grid gap-4 sm:grid-cols-2">
            {hasOfficers && <>{account('officerId', 'Officer wages go to', costs)}</>}
            {account('wagesId', hasOfficers ? 'Other wages go to' : 'Wages go to', costs)}
            {account('taxId', 'Employer taxes go to', costs)}
            {account('contributionId', 'Company contributions go to', costs)}
            {account('owedId', 'Taxes wait in', ['CurrentLiability'])}
            <span className="hidden sm:block" />
            <Field label="Reference (optional)">{(f) => <input id={f} className="input" maxLength={40} value={form.reference} onChange={(e) => change({ reference: e.target.value })} />}</Field>
            <Field label="Note (optional)">{(f) => <input id={f} className="input" placeholder="Payroll" value={form.memo} onChange={(e) => change({ memo: e.target.value })} />}</Field>
          </div>
        </details>
        {preview.data && <EffectPreview lines={preview.data} />}
        <ErrorNote error={preview.error ?? save.error} />
        <div className="flex flex-wrap justify-end gap-2">
          <Button className="mr-auto" disabled={preview.isPending} onClick={() => preview.mutate()}>What will this do?</Button>
          <Button onClick={() => void navigate(id === undefined ? { to: '/payroll' } : { to: '/payroll/$id', params: { id: String(id) } })}>Cancel</Button>
          <Button type="submit" variant="primary" disabled={save.isPending}>Save pay run</Button>
        </div>
      </form>
      {closed.dialog}
    </>
  )
}

export function PayRunView({ id }: { id: number }) {
  const run = useQuery(payRunQuery(id))
  const [voiding, setVoiding] = useState(false)
  if (run.isPending) return <Loading />
  if (run.isError) return <><ErrorNote error={run.error} /><Link to="/payroll" className="underline">All pay runs</Link></>
  const { input: r, ...info } = run.data
  const line = (label: string, amount: number, bold = false) => amount !== 0 && <div className={`flex justify-between gap-4 py-1 ${bold ? 'border-t border-slate-200 font-semibold dark:border-slate-800' : ''}`}><dt>{label}</dt><dd className="tabular-nums">{formatMoney(amount)}</dd></div>
  return (
    <>
      <Link to="/payroll" className="text-sm underline underline-offset-2">All pay runs</Link>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold">Payday {formatDate(r.date)}</h1>
        {!info.isVoid && <div className="ml-auto flex gap-2"><Button onClick={() => setVoiding(true)}>Void</Button><Link to="/payroll/$id/edit" params={{ id: String(id) }}><Button>Edit</Button></Link></div>}
      </header>
      {info.isVoid && <p className="card text-sm">This pay run is void.  It stays on file but no longer counts.</p>}
      <section className={`card max-w-xl space-y-4 text-sm ${info.isVoid ? 'opacity-60' : ''}`}>
        <p className={muted}>{r.memo}, from {info.bankName}{r.reference && `, reference ${r.reference}`}</p>
        <dl>{line('Officer wages', r.officer)}{line('Other wages', r.wages)}{line('Employee taxes', -r.withheld)}{line('Other amounts held back', -r.otherHeld)}{line('Take-home pay', r.takeHome, true)}</dl>
        <dl>{line('Gross wages', info.gross)}{line('Employer taxes', r.employerTaxes)}{line('Company contributions', r.contributions)}{line('Total cost to the business', info.cost, true)}</dl>
        <p className={muted}>{info.toPassOn > 0 ? `${formatMoney(info.toPassOn)} in taxes and other amounts was left to pay separately.` : 'Pay and taxes left the bank together.'}</p>
      </section>
      <Files id={id} />
      {voiding && <VoidDialog what="pay run" onClose={() => setVoiding(false)} run={(overrideReason) => unwrap(api.POST('/api/payroll/{id}/void', { params: { path: { id } }, body: { version: r.version, overrideReason } }))} />}
    </>
  )
}
