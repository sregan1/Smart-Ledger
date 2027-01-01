import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useSearch } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { api, unwrap, type Schemas } from '../api/client'
import { OwnFacts } from '../components/own-fields'
import { PageHeader } from '../components/help'
import { Pill } from '../components/status'
import { DataTable } from '../components/table'
import { Button, EmptyState, ErrorNote, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatMoney } from '../format'
import { pageHelp } from '../help/pages'
import { projectsQuery } from '../projects'
import { accountsQuery } from '../queries'
import { everyText, recurringBody, recurringOneQuery, recurringQuery } from '../sales'
import { SaleEditor } from './sales-editor'

type Row = Schemas['RecurringSummary']
const State = ({ r }: { r: Row }) => r.problem ? <Pill tone="alert">Needs a look</Pill> : !r.isActive ? <Pill tone="neutral">Paused</Pill> : r.next ? <Pill tone="good">On</Pill> : <Pill tone="neutral">Finished</Pill>

const columns: ColumnDef<Row>[] = [
  { accessorKey: 'name', header: 'Name', cell: ({ row: { original: r } }) => <Link to="/recurring/$id" params={{ id: String(r.id) }} className="font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300">{r.name}</Link> },
  { accessorKey: 'customerName', header: 'Customer' },
  { id: 'every', header: 'Repeats', accessorFn: (r) => everyText[r.every] },
  { accessorKey: 'next', header: 'Next', cell: ({ row: { original: r } }) => (r.next ? formatDate(r.next) : '') },
  { accessorKey: 'total', header: 'Each', meta: { right: true }, cell: ({ row: { original: r } }) => formatMoney(r.total) },
  { id: 'state', header: 'Status', accessorFn: (r) => (r.problem ? 0 : r.isActive ? 1 : 2), cell: ({ row: { original: r } }) => <State r={r} /> },
]

export function RecurringList() {
  const list = useQuery(recurringQuery)
  const client = useQueryClient()
  const run = useMutation({ mutationFn: () => unwrap(api.POST('/api/recurring/run')), onSuccess: () => client.invalidateQueries() })
  const waiting = (list.data ?? []).reduce((n, r) => n + r.waiting, 0)
  const create = <Link to="/recurring/new" search={{}}><Button variant="primary">New recurring invoice</Button></Link>
  return (
    <>
      <PageHeader title="Recurring invoices" plain="Invoices Smart Ledger makes for you on a schedule." help={pageHelp.recurring} actions={create} />
      <ErrorNote error={list.error ?? run.error} />
      {run.data && run.data.made > 0 && <SuccessNote>{run.data.made === 1 ? 'One invoice was' : `${run.data.made} invoices were`} made.  <Link className="font-semibold underline" to="/invoices">Check and send</Link></SuccessNote>}
      {waiting > 0 && <div className="card flex flex-wrap items-center gap-3 p-4 text-sm"><p className="mr-auto">{waiting === 1 ? 'One invoice is' : `${waiting} invoices are`} due and not made yet.</p><Button disabled={run.isPending} onClick={() => run.mutate()}>Make {waiting === 1 ? 'it' : 'them'} now</Button></div>}
      {list.isPending ? <Loading /> : list.data?.length === 0
        ? <EmptyState title="No recurring invoices yet" action={create}>If you bill someone the same amount every month, set it up once.  Each invoice is made on its date, ready for you to check and send.</EmptyState>
        : list.data && <DataTable data={list.data} columns={columns} label="Recurring invoices" />}
    </>
  )
}

/** A new one, started from a retainer when the address names a project. */
export function RecurringNew() {
  const { project: id } = useSearch({ from: '/recurring/new' })
  const projects = useQuery({ ...projectsQuery, enabled: !!id })
  const accounts = useQuery({ ...accountsQuery, enabled: !!id })
  if (!id) return <SaleEditor kind="Recurring" />
  if (!projects.data || !accounts.data) return <><ErrorNote error={projects.error ?? accounts.error} />{!projects.error && !accounts.error && <Loading />}</>
  const p = projects.data.find((x) => x.id === id)
  const income = accounts.data.filter((a) => a.isActive && a.type === 'Income')
  const account = income.find((a) => a.name === 'Consulting Income') ?? income[0]
  if (!p || !account) return <SaleEditor kind="Recurring" />
  return <SaleEditor kind="Recurring" start={{ customerId: p.customerId, name: `${p.customerName}: ${p.name}`, lines: [{ serviceId: null, description: `${p.name}, {Month}`, quantity: 1, rate: 0, accountId: account.id, taxable: false, projectId: p.id, tagId: p.tagId, isFee: false, timeIds: [], costIds: [], estimateLine: null }] }} />
}

export function RecurringView({ id }: { id: number }) {
  const one = useQuery(recurringOneQuery(id))
  const client = useQueryClient()
  const navigate = useNavigate()
  const path = { params: { path: { id } } }
  const refresh = () => client.invalidateQueries()
  const pause = useMutation({ mutationFn: (isActive: boolean) => unwrap(api.PUT('/api/recurring/{id}', { ...path, body: recurringBody(one.data!, { isActive }) })), onSuccess: refresh })
  const skip = useMutation({ mutationFn: (date: string) => unwrap(api.POST('/api/recurring/{id}/skip', { ...path, body: { date } })), onSuccess: refresh })
  const remove = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/recurring/{id}', path)), onSuccess: async () => { await navigate({ to: '/recurring' }); void client.invalidateQueries({ queryKey: ['recurring'], exact: true }) } })
  if (one.isPending) return <Loading />
  if (one.isError) return <><ErrorNote error={one.error} /><Link to="/recurring" className="underline">All recurring invoices</Link></>
  const r = one.data
  const s = r.summary
  const muted = 'text-slate-600 dark:text-slate-400'
  return (
    <>
      <Link to="/recurring" className="text-sm underline underline-offset-2">All recurring invoices</Link>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold wrap-anywhere">{s.name}</h1><State r={s} />
        <div className="ml-auto flex flex-wrap gap-2">
          <Button disabled={remove.isPending} onClick={() => { if (window.confirm(`Delete ${s.name}?  Invoices it already made are kept.`)) remove.mutate() }}>Delete</Button>
          {(s.next || !s.isActive) && <Button disabled={pause.isPending} onClick={() => pause.mutate(!s.isActive)}>{s.isActive ? 'Pause' : 'Turn back on'}</Button>}
          <Link to="/recurring/$id/edit" params={{ id: String(id) }}><Button variant="primary">Edit</Button></Link>
        </div>
      </header>
      <ErrorNote error={pause.error ?? skip.error ?? remove.error} />
      {s.problem && s.next && <div role="alert" className="card space-y-3 border-amber-300 text-sm dark:border-amber-900"><p><b>The invoice for {formatDate(s.next)} couldn't be made.</b>  {s.problem}</p><p className={muted}>Fix that and it's made by itself, or skip this date.</p></div>}
      {!s.isActive && <p className="card text-sm">This is paused, so nothing is made.  When you turn it back on, it starts from that day and doesn't fill in the gap.</p>}
      <section className="card space-y-4 text-sm">
        <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-1">
          <dt className={muted}>Customer</dt><dd>{s.customerName}</dd>
          <dt className={muted}>Repeats</dt><dd>{everyText[s.every]}, starting {formatDate(r.firstDate)}{r.lastDate && ` and ending ${formatDate(r.lastDate)}`}</dd>
          {s.next && <><dt className={muted}>Next</dt><dd>{formatDate(s.next)} <button type="button" className="ml-2 underline underline-offset-2" disabled={skip.isPending} onClick={() => { if (window.confirm(`Skip ${formatDate(s.next!)}?  No invoice is made for that date.`)) skip.mutate(s.next!) }}>Skip this date</button></dd></>}
          <dt className={muted}>Terms</dt><dd>{r.termName || `Due in ${r.dueDays} days`}</dd>
          <dt className={muted}>Each invoice</dt><dd className="font-semibold">{formatMoney(s.total)}</dd>
          <OwnFacts on="Invoice" value={r.own} />
        </dl>
        <ul className="divide-y divide-slate-100 border-t border-slate-200 dark:divide-slate-800 dark:border-slate-800">{r.lines.map((l, i) => <li key={i} className="flex justify-between gap-4 py-2"><span className="whitespace-pre-line">{l.description}</span><span className="tabular-nums">{l.quantity !== 1 && `${l.quantity} at `}{formatMoney(l.rate)}</span></li>)}</ul>
      </section>
      <section className="card">
        <h2 className="mb-2 font-semibold">Made so far</h2>
        {r.made.length === 0 ? <p className={`text-sm ${muted}`}>None yet.</p> : (
          <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">{r.made.map((m) => (
            <li key={m.date} className="flex flex-wrap gap-3 py-1"><span>{formatDate(m.date)}</span>{m.invoiceId ? <Link className="underline underline-offset-2" to="/invoices/$id" params={{ id: String(m.invoiceId) }}>Invoice {m.number}</Link> : <span className={muted}>Skipped</span>}
              {m.isVoid ? <span>Void</span> : m.invoiceId && !m.isSent && <span className="text-amber-700 dark:text-amber-400">Not sent yet</span>}{m.invoiceId && <span className="ml-auto tabular-nums">{formatMoney(m.total)}</span>}</li>
          ))}</ul>)}
      </section>
    </>
  )
}
