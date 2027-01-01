import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useSearch } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader, Tip } from '../components/help'
import { OwnFacts, OwnFieldInputs, ownWords, type Own } from '../components/own-fields'
import { DataTable } from '../components/table'
import { TagSelect } from '../components/tags'
import { Button, Dialog, EmptyState, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatMoney, formatRate, parseAmount, parseRate } from '../format'
import { pageHelp } from '../help/pages'
import { formatTime, timeQuery } from '../time'
import { billingHelp, billingText, budgetUsed, projectQuery, projectsQuery, type Billing, type Project } from '../projects'
import { customersQuery } from '../queries'

const link = 'font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300'
const columns: ColumnDef<Project>[] = [
  { accessorKey: 'name', header: 'Project', cell: ({ row: { original: p } }) => <><Link to="/projects/$id" params={{ id: String(p.id) }} className={link}>{p.name}</Link>{!p.isActive && <span className="ml-2 text-xs text-slate-500 dark:text-slate-400">(finished)</span>}</> },
  { accessorKey: 'customerName', header: 'Customer' },
  { id: 'billing', header: 'Billed', accessorFn: (p) => billingText[p.billing] },
  { accessorKey: 'minutes', header: 'Hours', meta: { right: true }, cell: ({ row: { original: p } }) => <span className={budgetUsed(p) >= 80 ? 'font-semibold text-amber-700 dark:text-amber-400' : ''}>{formatTime(p.minutes)}{budgetUsed(p) >= 80 && ` (${budgetUsed(p)}% of budget)`}</span> },
  { accessorKey: 'unbilled', header: 'Unbilled', meta: { right: true }, cell: ({ row: { original: p } }) => (p.unbilled ? formatMoney(p.unbilled) : '') },
  { accessorKey: 'invoiced', header: 'Invoiced', meta: { right: true }, cell: ({ row: { original: p } }) => formatMoney(p.invoiced) },
  { accessorKey: 'costs', header: 'Costs', meta: { right: true }, cell: ({ row: { original: p } }) => formatMoney(p.costs) },
]

export function Projects() {
  const projects = useQuery(projectsQuery)
  const search = useSearch({ from: '/projects' })
  const navigate = useNavigate()
  const [text, setText] = useState('')
  const [finished, setFinished] = useState(false)
  const q = text.trim().toLowerCase()
  const rows = useMemo(() => (projects.data ?? []).filter((p) => (finished || p.isActive) && `${p.name} ${p.customerName} ${ownWords(p.own)}`.toLowerCase().includes(q)), [projects.data, finished, q])
  const add = () => void navigate({ to: '/projects', search: { new: true } })
  return (
    <>
      <PageHeader title="Projects" plain="The jobs you're doing, and how each one is billed." help={pageHelp.projects} actions={<Button variant="primary" onClick={add}>New project</Button>} />
      <ErrorNote error={projects.error} />
      {projects.isPending ? <Loading /> : projects.data?.length === 0
        ? <EmptyState title="No projects yet" action={<Button variant="primary" onClick={add}>Add your first project</Button>}>A project keeps one job's invoices and costs together, so you can see what it brought in and what it cost you.</EmptyState>
        : projects.data && <>
          <div className="flex flex-wrap items-center gap-4">
            <input className="input max-w-xs" type="search" aria-label="Filter projects" placeholder="Project or customer" value={text} onChange={(e) => setText(e.target.value)} />
            <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={finished} onChange={(e) => setFinished(e.target.checked)} /> Show finished</label>
          </div>
          {rows.length === 0 ? <p className="text-sm text-slate-600 dark:text-slate-400">Nothing matches.</p> : <DataTable data={rows} columns={columns} label="Projects" />}
        </>}
      {search.new && <ProjectForm onClose={() => void navigate({ to: '/projects', search: {} })} onSaved={(p) => void navigate({ to: '/projects/$id', params: { id: String(p.id) } })} />}
    </>
  )
}

/** @param start Fills in a new project, and saves it in its own way. */
export function ProjectForm({ project, start, onClose, onSaved }: {
  project?: Project; onClose: () => void; onSaved?: (p: Project) => void
  start?: { customerId: number; fee: number; rate: number | null; budget: number; create: (body: Schemas['ProjectInput']) => Promise<Schemas['ProjectDetails']> }
}) {
  const client = useQueryClient()
  const customers = useQuery(customersQuery)
  const show = (n: number | null | undefined) => (n == null ? '' : String(n))
  const [form, setForm] = useState({
    customerId: project?.customerId ?? start?.customerId ?? 0, name: project?.name ?? '', billing: project?.billing ?? (start ? 'Fixed' : 'Hourly') as Billing, rate: show(project?.rate ?? start?.rate), fee: (project?.fee ?? start?.fee)?.toFixed(2) ?? '',
    included: show(project?.includedHours), budget: show(project?.budgetHours ?? (start?.budget || null)), notes: project?.notes ?? '', tagId: project?.tagId ?? 0, isActive: project?.isActive ?? true, own: project?.own ?? {} as Own,
  })
  const save = useMutation({
    mutationFn: async () => {
      const read = (text: string, what: string, parse = parseRate) => { if (text.trim() === '') return null; const n = parse(text); if (Number.isNaN(n)) throw new Error(`The ${what} isn't a number.  Use digits, such as 150.`); return n }
      const body: Schemas['ProjectInput'] = {
        customerId: form.customerId, name: form.name, billing: form.billing, rate: read(form.rate, 'rate'), fee: read(form.fee, 'fee', parseAmount), includedHours: read(form.included, 'number of included hours'),
        budgetHours: read(form.budget, 'hours budget'), notes: form.notes, tagId: form.tagId || null, isActive: form.isActive, own: form.own,
      }
      if (start) return start.create(body)
      return unwrap(project ? api.PUT('/api/projects/{id}', { params: { path: { id: project.id } }, body }) : api.POST('/api/projects', { body }))
    },
    onSuccess: async (d) => { await client.invalidateQueries(); onClose(); onSaved?.(d.project) },
  })
  const change = (patch: Partial<typeof form>) => setForm({ ...form, ...patch })
  const number = (key: 'rate' | 'fee' | 'included' | 'budget', label: string, hint: string, required = false) => <Field label={label} hint={hint}>{(id) => <input id={id} className="input text-right" inputMode="decimal" required={required} value={form[key]} onChange={(e) => change({ [key]: e.target.value })} />}</Field>
  return (
    <Dialog title={project ? `Edit ${project.name}` : 'New project'} wide onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        {customers.data?.length === 0 && <p className="text-sm">You need a customer first.  <Link className="font-medium underline" to="/customers" search={{ new: true }}>Add a customer</Link></p>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Customer" hint={project?.inUse ? "Can't change once work is on the project." : undefined}>{(id) => (
            <select id={id} className="input" required disabled={project?.inUse || !!start} value={form.customerId || ''} onChange={(e) => change({ customerId: Number(e.target.value) })}>
              <option value="">Choose a customer</option>
              {(customers.data ?? []).filter((c) => c.isActive || c.id === form.customerId).map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
            </select>
          )}</Field>
          <Field label="Project name">{(id) => <input id={id} className="input" required maxLength={100} value={form.name} onChange={(e) => change({ name: e.target.value })} />}</Field>
          <Field label="How is it billed?" hint={billingHelp[form.billing]}>{(id) => (
            <select id={id} className="input" value={form.billing} onChange={(e) => change({ billing: e.target.value as Billing })}>{(Object.keys(billingText) as Billing[]).map((b) => <option key={b} value={b}>{billingText[b]}</option>)}</select>
          )}</Field>
          {form.billing === 'Hourly' && number('rate', 'Hourly rate (optional)', "Leave blank to use each service's own rate.")}
          {form.billing === 'Fixed' && number('fee', 'Agreed fee', 'Before any sales tax.', true)}
          {form.billing === 'Retainer' && <>
            {number('included', 'Hours included each month (optional)', 'Leave blank if hours aren\'t limited.')}
            {number('rate', 'Rate for extra hours (optional)', "Leave blank to use each service's own rate.")}
          </>}
          {number('budget', 'Hours budget (optional)', "For the whole project.  You'll see a warning at 80% and 100%.")}
          <TagSelect className="block text-sm font-medium" label="Tag for its income and costs (optional)" value={form.tagId} onChange={(tagId) => change({ tagId })} />
          <OwnFieldInputs on="Project" value={form.own} onChange={(own) => change({ own })} />
        </div>
        <Field label="Notes (only you see these)">{(id) => <textarea id={id} className="input" rows={2} value={form.notes} onChange={(e) => change({ notes: e.target.value })} />}</Field>
        {project && <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={!form.isActive} onChange={(e) => change({ isActive: !e.target.checked })} /> This project is finished<Tip>Finished projects are hidden from lists, but everything on them is kept.</Tip></label>}
        <ErrorNote error={save.error ?? customers.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending}>Save project</Button></div>
      </form>
    </Dialog>
  )
}

/** One figure with its meaning underneath. */
export const Figure = ({ label, value, note }: { label: string; value: string; note?: string }) => (
  <div className="card p-4"><p className="text-sm text-slate-600 dark:text-slate-400">{label}</p><p className="text-xl font-semibold tabular-nums">{value}</p>{note && <p className="text-xs text-slate-600 dark:text-slate-400">{note}</p>}</div>
)

export function ProjectView({ id }: { id: number }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const details = useQuery(projectQuery(id))
  const time = useQuery(timeQuery(null, null, id))
  const [editing, setEditing] = useState(false)
  const remove = useMutation({
    mutationFn: () => unwrap(api.DELETE('/api/projects/{id}', { params: { path: { id } } })),
    onSuccess: async () => { await navigate({ to: '/projects', search: {} }); void client.invalidateQueries({ queryKey: ['projects'] }) },
  })
  if (details.isPending) return <Loading />
  if (details.isError) return <><ErrorNote error={details.error} /><Link to="/projects" className="underline">All projects</Link></>
  const { project: p, sales, costs, earnings: e } = details.data
  const waiting = p.unbilled + (p.feeLeft ?? 0)
  return (
    <>
      <Link to="/projects" className="text-sm underline underline-offset-2">All projects</Link>
      <header className="flex flex-wrap items-center gap-3">
        <div><h1 className="text-2xl font-semibold">{p.name}</h1><p className="text-sm text-slate-600 dark:text-slate-400">{p.customerName}{!p.isActive && ', finished'}</p></div>
        <div className="ml-auto flex gap-2">
          {!p.inUse && <Button disabled={remove.isPending} onClick={() => { if (window.confirm(`Delete ${p.name}?`)) remove.mutate() }}>Delete</Button>}
          {p.billing === 'Retainer' && p.isActive && <Link to="/recurring/new" search={{ project: p.id }}><Button>Set up its invoice</Button></Link>}
          <Button onClick={() => setEditing(true)}>Edit</Button>
        </div>
      </header>
      <ErrorNote error={remove.error} />
      {budgetUsed(p) >= 80 && <p role="status" className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-sm text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">{budgetUsed(p) >= 100 ? `This project has used all of its ${p.budgetHours}-hour budget.` : `This project has used ${budgetUsed(p)}% of its ${p.budgetHours}-hour budget.`}</p>}
      <div className="grid gap-3 sm:grid-cols-4">
        <Figure label={billingText[p.billing]} value={p.fee != null ? formatMoney(p.fee) : p.rate != null ? `${formatRate(p.rate)} an hour` : p.billing === 'Hourly' ? "Each service's rate" : p.billing === 'NotBillable' ? 'No charge' : 'Same each month'} note={p.includedHours != null ? `${p.includedHours} hours included each month` : undefined} />
        <Figure label="Hours worked" value={formatTime(p.minutes)} note={p.budgetHours != null ? `${budgetUsed(p)}% of the ${p.budgetHours}-hour budget` : undefined} />
        <Figure label="Invoiced" value={formatMoney(p.invoiced)} note={p.feeLeft != null ? `${formatMoney(p.feeLeft)} of the fee is left to bill` : 'Before sales tax'} />
        <Figure label="Costs" value={formatMoney(p.costs)} note="Expenses and bills marked for this project" />
      </div>
      {(p.unbilled > 0 || (p.feeLeft ?? 0) > 0) && p.isActive && <SuccessNote>{p.unbilled > 0 ? `${formatMoney(p.unbilled)} of work is waiting to be billed.` : `${formatMoney(p.feeLeft!)} of the fee is left to bill.`}{' '}<Link className="font-semibold underline" to="/unbilled" search={{ customer: p.customerId }}>Bill it</Link></SuccessNote>}
      {(e.billed !== 0 || e.costs !== 0) && <section className="card space-y-1 text-sm">
        <h2 className="font-semibold">Is it worth it?<Tip>Costs are expenses and bills marked for this project.  Your own pay and general business costs aren't taken off, because they aren't for one project.</Tip></h2>
        <p>You've billed {formatMoney(e.billed)}{e.costs !== 0 && <> and spent {formatMoney(e.costs)}, so you {e.profit < 0 ? 'are down' : 'have made'} <b>{formatMoney(Math.abs(e.profit))}</b></>}.{e.perHour != null && <>  Over {formatTime(p.minutes)} of work, that's <b>{formatMoney(e.perHour)} an hour</b>.</>}</p>
        {e.perHourWhenBilled != null && <p>Once the other {formatMoney(waiting)} is billed, it will be {formatMoney(e.perHourWhenBilled)} an hour, if you do no more work on it.</p>}
        {e.paid !== e.billed && <p>You've been paid {formatMoney(e.paid)} of what you billed so far.</p>}
        <p><Link className="underline underline-offset-2" to="/reports/$kind" params={{ kind: 'ProjectProfit' }}>Compare all projects</Link></p>
      </section>}
      {Object.keys(p.own).length > 0 && <dl className="card grid grid-cols-[auto_1fr] gap-x-6 gap-y-1 text-sm"><OwnFacts on="Project" value={p.own} /></dl>}
      {p.notes && <p className="card text-sm whitespace-pre-line">{p.notes}</p>}
      <section className="card">
        <h2 className="mb-2 font-semibold">Recent time</h2>
        <ErrorNote error={time.error} />
        {time.data?.length === 0 && <p className="text-sm text-slate-600 dark:text-slate-400">None yet.  <Link className="underline" to="/time">Add some</Link>, or use the timer at the top of the page.</p>}
        <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">{time.data?.slice(0, 10).map((t) => (
          <li key={t.id} className="flex flex-wrap gap-3 py-1"><span>{formatDate(t.date)}</span><span>{t.serviceName}</span><span className="text-slate-600 dark:text-slate-400">{t.notes}</span><span className="ml-auto tabular-nums">{formatTime(t.minutes)}</span></li>
        ))}</ul>
      </section>
      <section className="card">
        <h2 className="mb-2 font-semibold">Invoiced</h2>
        {sales.length === 0 ? <p className="text-sm text-slate-600 dark:text-slate-400">Nothing yet.  When you write an invoice, choose this project on its lines.</p> : (
          <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">{sales.map((s, i) => (
            <li key={i} className="flex flex-wrap gap-3 py-1"><span>{formatDate(s.date)}</span><Link className="underline underline-offset-2" to={s.type === 'Invoice' ? '/invoices/$id' : '/credit-memos/$id'} params={{ id: String(s.id) }}>{s.type === 'Invoice' ? 'Invoice' : 'Credit memo'} {s.number}</Link><span className="text-slate-600 dark:text-slate-400">{s.description}</span><span className="ml-auto tabular-nums">{formatMoney(s.amount)}</span></li>
          ))}</ul>)}
      </section>
      <section className="card">
        <h2 className="mb-2 font-semibold">Costs</h2>
        {costs.length === 0 ? <p className="text-sm text-slate-600 dark:text-slate-400">None yet.  When you record an expense for this job, choose the project on its line.</p> : (
          <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">{costs.map((c, i) => (
            <li key={i} className="flex flex-wrap gap-3 py-1"><span>{formatDate(c.date)}</span><Link className="underline underline-offset-2" to={c.isBill ? '/bills/$id' : '/expenses/$id'} params={{ id: String(c.entryId) }}>{c.vendor || c.category}</Link><span className="text-slate-600 dark:text-slate-400">{c.description}</span><span className="ml-auto tabular-nums">{formatMoney(c.amount)}</span></li>
          ))}</ul>)}
      </section>
      {editing && <ProjectForm project={p} onClose={() => setEditing(false)} />}
    </>
  )
}
