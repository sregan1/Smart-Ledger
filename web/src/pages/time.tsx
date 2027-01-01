import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useSearch } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { ChevronLeft, ChevronRight } from 'lucide-react'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader } from '../components/help'
import { ProjectSelect } from '../components/pickers'
import { DataTable } from '../components/table'
import { NeedsProject, WorkFields } from '../components/timer'
import { Button, Dialog, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { addDays, formatDate, today } from '../format'
import { pageHelp } from '../help/pages'
import { projectsQuery, type Project } from '../projects'
import { servicesQuery } from '../queries'
import { dayName, formatTime, parseTime, roundingQuery, timeQuery, weekStart, type TimeEntry } from '../time'

type Service = Schemas['ServiceInfo']

export function Time() {
  const projects = useQuery(projectsQuery)
  const services = useQuery(servicesQuery)
  const search = useSearch({ from: '/time' })
  const navigate = useNavigate()
  const [view, setView] = useState<'week' | 'list'>('week')
  const [editing, setEditing] = useState<TimeEntry | null>(null)
  const ready = projects.data && services.data
  const add = () => void navigate({ to: '/time', search: { new: true } })
  const close = () => { setEditing(null); void navigate({ to: '/time', search: {} }) }
  const tab = (v: typeof view, label: string) => <button type="button" aria-pressed={view === v} onClick={() => setView(v)} className={`rounded-md px-3 py-1.5 text-sm font-medium ${view === v ? 'bg-emerald-700 text-white' : 'hover:bg-slate-200 dark:hover:bg-slate-800'}`}>{label}</button>
  return (
    <>
      <PageHeader title="Time" plain="Hours you've worked, ready to bill." help={pageHelp.time} actions={<Button variant="primary" onClick={add}>Add time</Button>} />
      <ErrorNote error={projects.error ?? services.error} />
      {!ready ? <Loading /> : projects.data.length === 0
        ? <EmptyState title="Start with a project" action={<Link to="/projects" search={{ new: true }}><Button variant="primary">Add a project</Button></Link>}>Time always belongs to a project, so Smart Ledger knows who to bill and at what rate.</EmptyState>
        : <>
          <div className="flex gap-1">{tab('week', 'Week')}{tab('list', 'List')}</div>
          {view === 'week' ? <Week projects={projects.data} services={services.data} /> : <List onEdit={setEditing} />}
          <Rounding />
        </>}
      {ready && (search.new || editing) && <TimeForm key={editing?.id ?? 'new'} entry={editing} projects={projects.data} services={services.data} onClose={close} />}
    </>
  )
}

const rowKey = (projectId: number, serviceId: number | null) => `${projectId}/${serviceId ?? 0}`

function Week({ projects, services }: { projects: Project[]; services: Service[] }) {
  const [start, setStart] = useState(weekStart(today()))
  const [extra, setExtra] = useState<{ projectId: number; serviceId: number }[]>([])
  const [adding, setAdding] = useState({ projectId: 0, serviceId: 0 })
  const days = Array.from({ length: 7 }, (_, i) => addDays(start, i))
  const time = useQuery(timeQuery(days[0], days[6]))
  // Projects used the week before are offered again, so a usual week needs no setup.
  const before = useQuery(timeQuery(addDays(start, -7), addDays(start, -1)))
  if (time.error) return <ErrorNote error={time.error} />
  if (!time.data || before.isPending) return <Loading />

  const rows = new Map<string, { projectId: number; serviceId: number | null; name: string; customer: string; service: string }>()
  const add = (projectId: number, serviceId: number | null) => {
    const p = projects.find((x) => x.id === projectId)
    if (p) rows.set(rowKey(projectId, serviceId), { projectId, serviceId, name: p.name, customer: p.customerName, service: services.find((s) => s.id === serviceId)?.name ?? '' })
  }
  for (const t of time.data) add(t.projectId, t.serviceId)
  for (const t of before.data ?? []) if (projects.some((p) => p.id === t.projectId && p.isActive)) add(t.projectId, t.serviceId)
  for (const x of extra) add(x.projectId, x.serviceId || null)
  const shown = [...rows.values()].sort((a, b) => `${a.customer} ${a.name} ${a.service}`.localeCompare(`${b.customer} ${b.name} ${b.service}`))
  const sum = (list: TimeEntry[]) => list.reduce((n, t) => n + t.minutes, 0)

  return (
    <section className="card space-y-4" aria-label="Week">
      <div className="flex flex-wrap items-center gap-2">
        <Button variant="ghost" aria-label="Week before" onClick={() => setStart(addDays(start, -7))}><ChevronLeft size={16} /></Button>
        <h2 className="font-semibold">{formatDate(days[0])} to {formatDate(days[6])}</h2>
        <Button variant="ghost" aria-label="Week after" onClick={() => setStart(addDays(start, 7))}><ChevronRight size={16} /></Button>
        {start !== weekStart(today()) && <Button variant="ghost" onClick={() => setStart(weekStart(today()))}>This week</Button>}
        <p className="ml-auto text-sm text-slate-600 dark:text-slate-400">Type 1:30, 1.5, or 90m.  It saves as you go.</p>
      </div>
      {shown.length > 0 && <div className="relative overflow-x-auto">
        <table className="w-full min-w-3xl text-sm" aria-label="Timesheet">
          <thead className="border-b border-slate-200 dark:border-slate-800"><tr><th className="py-2 text-left">Project</th>{days.map((d) => <th key={d} className={`w-20 px-1 text-right ${d === today() ? 'text-emerald-700 dark:text-emerald-400' : ''}`}>{dayName(d)}</th>)}<th className="w-16 pl-2 text-right">Total</th></tr></thead>
          <tbody>{shown.map((r) => {
            const mine = time.data.filter((t) => rowKey(t.projectId, t.serviceId) === rowKey(r.projectId, r.serviceId))
            return (
              <tr key={rowKey(r.projectId, r.serviceId)} className="border-b border-slate-100 dark:border-slate-800">
                <td className="py-1 pr-2"><span className="font-medium">{r.name}</span><span className="block text-xs text-slate-600 dark:text-slate-400">{r.customer}{r.service && `, ${r.service}`}</span></td>
                {days.map((d) => { const there = mine.filter((t) => t.date === d); return <Cell key={`${d}-${there.map((t) => `${t.id}:${t.minutes}`).join()}`} date={d} projectId={r.projectId} serviceId={r.serviceId} there={there} label={`${r.name}${r.service && ` ${r.service}`}, ${dayName(d)}`} /> })}
                <td className="pl-2 text-right font-medium tabular-nums">{formatTime(sum(mine))}</td>
              </tr>
            )
          })}</tbody>
          <tfoot><tr className="font-semibold"><td className="py-2">Total</td>{days.map((d) => <td key={d} className="px-1 text-right tabular-nums">{formatTime(sum(time.data.filter((t) => t.date === d)))}</td>)}<td className="pl-2 text-right tabular-nums">{formatTime(sum(time.data))}</td></tr></tfoot>
        </table>
      </div>}
      <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => { e.preventDefault(); setExtra([...extra, adding]); setAdding({ projectId: 0, serviceId: 0 }) }}>
        <label className="text-xs font-medium">Add a row for<ProjectSelect className="input mt-1" required empty="Choose a project" projects={projects} value={adding.projectId} onChange={(projectId) => setAdding({ ...adding, projectId })} /></label>
        <label className="text-xs font-medium">Service (optional)<select className="input mt-1" value={adding.serviceId || ''} onChange={(e) => setAdding({ ...adding, serviceId: Number(e.target.value) })}><option value="">None</option>{services.filter((s) => s.isActive).map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select></label>
        <Button type="submit">Add row</Button>
      </form>
    </section>
  )
}

function Cell({ date, projectId, serviceId, there, label }: { date: string; projectId: number; serviceId: number | null; there: TimeEntry[]; label: string }) {
  const client = useQueryClient()
  const saved = there.reduce((n, t) => n + t.minutes, 0)
  const [text, setText] = useState(saved ? formatTime(saved) : '')
  const locked = there.length > 1 ? 'Several entries this day.  Change them in the list.' : there.some((t) => t.invoiceId !== null) ? 'This time is on an invoice.' : undefined
  const save = useMutation({
    mutationFn: (minutes: number) => unwrap(api.PUT('/api/time/cell', { body: { date, projectId, serviceId, minutes } })),
    onSuccess: () => client.invalidateQueries(),
  })
  const minutes = parseTime(text)
  const leave = () => { if (!Number.isNaN(minutes) && minutes !== saved) save.mutate(minutes) }
  const bad = Number.isNaN(minutes) || save.isError
  return (
    <td className="px-1 py-1">
      <input className={`input px-1 text-right ${bad ? 'border-red-600' : ''}`} aria-label={label} aria-invalid={bad} disabled={!!locked} title={locked ?? (save.error?.message || (bad ? 'Type a time such as 1:30.' : undefined))} value={text}
        onChange={(e) => { save.reset(); setText(e.target.value) }} onBlur={leave} onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); leave() } }} />
      {bad && <span role="alert" className="block text-xs text-red-700 dark:text-red-300">{save.error?.message ?? 'Not a time'}</span>}
    </td>
  )
}

function List({ onEdit }: { onEdit: (t: TimeEntry) => void }) {
  const [from, setFrom] = useState(`${today().slice(0, 8)}01`)
  const [to, setTo] = useState(today())
  const [text, setText] = useState('')
  const time = useQuery(timeQuery(from || null, to || null))
  const q = text.trim().toLowerCase()
  const rows = useMemo(() => (time.data ?? []).filter((t) => `${t.projectName} ${t.customerName} ${t.serviceName} ${t.notes}`.toLowerCase().includes(q)), [time.data, q])
  const columns = useMemo<ColumnDef<TimeEntry>[]>(() => [
    { accessorKey: 'date', header: 'Date', cell: ({ row: { original: t } }) => formatDate(t.date) },
    { accessorKey: 'projectName', header: 'Project', cell: ({ row: { original: t } }) => <><Link to="/projects/$id" params={{ id: String(t.projectId) }} className="underline underline-offset-2">{t.projectName}</Link><span className="block text-xs text-slate-600 dark:text-slate-400">{t.customerName}</span></> },
    { accessorKey: 'notes', header: 'Work', cell: ({ row: { original: t } }) => <>{t.serviceName}{t.notes && <span className="block text-xs text-slate-600 dark:text-slate-400">{t.notes}</span>}</> },
    { accessorKey: 'minutes', header: 'Worked', meta: { right: true }, cell: ({ row: { original: t } }) => formatTime(t.minutes) },
    { id: 'bill', accessorFn: (t) => (t.isBillable ? t.billMinutes : 0), header: 'To bill', meta: { right: true }, cell: ({ row: { original: t } }) => (t.isBillable ? formatTime(t.billMinutes) : 'No') },
    { id: 'edit', header: '', enableSorting: false, meta: { right: true }, cell: ({ row: { original: t } }) => (t.invoiceId !== null ? <Link className="underline underline-offset-2" to="/invoices/$id" params={{ id: String(t.invoiceId) }}>Invoice {t.invoiceNumber}</Link> : <Button variant="ghost" aria-label={`Edit ${formatTime(t.minutes)} on ${t.projectName}, ${formatDate(t.date)}`} onClick={() => onEdit(t)}>Edit</Button>) },
  ], [onEdit])
  const total = rows.reduce((n, t) => n + t.minutes, 0)
  return (
    <>
      <div className="flex flex-wrap items-end gap-3">
        <label className="text-xs font-medium">From<input className="input mt-1" type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></label>
        <label className="text-xs font-medium">To<input className="input mt-1" type="date" value={to} onChange={(e) => setTo(e.target.value)} /></label>
        <label className="text-xs font-medium">Find<input className="input mt-1" type="search" placeholder="Project or words" value={text} onChange={(e) => setText(e.target.value)} /></label>
        <p className="ml-auto text-sm font-semibold">Total {formatTime(total)}</p>
      </div>
      <ErrorNote error={time.error} />
      {time.isPending ? <Loading /> : rows.length === 0 ? <p className="text-sm text-slate-600 dark:text-slate-400">No time in these dates.</p> : <DataTable data={rows} columns={columns} label="Time" />}
    </>
  )
}

function TimeForm({ entry, projects, services, onClose }: { entry: TimeEntry | null; projects: Project[]; services: Service[]; onClose: () => void }) {
  const client = useQueryClient()
  const [form, setForm] = useState({ date: entry?.date ?? today(), projectId: entry?.projectId ?? 0, serviceId: entry?.serviceId ?? 0, time: entry ? formatTime(entry.minutes) : '', notes: entry?.notes ?? '', isBillable: entry?.isBillable ?? true })
  const done = async () => { await client.invalidateQueries(); onClose() }
  const save = useMutation({
    mutationFn: () => {
      const minutes = parseTime(form.time)
      if (Number.isNaN(minutes)) throw new Error("That time isn't clear.  Type it like 1:30, 1.5, or 90m.")
      const body = { date: form.date, projectId: form.projectId, serviceId: form.serviceId || null, minutes, notes: form.notes, isBillable: form.isBillable }
      return unwrap(entry ? api.PUT('/api/time/{id}', { params: { path: { id: entry.id } }, body }) : api.POST('/api/time', { body }))
    }, onSuccess: done,
  })
  const remove = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/time/{id}', { params: { path: { id: entry!.id } } })), onSuccess: done })
  const project = projects.find((p) => p.id === form.projectId)
  return (
    <Dialog title={entry ? 'Edit time' : 'Add time'} onClose={onClose}>
      {projects.every((p) => !p.isActive) && !entry ? <NeedsProject /> : <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Date">{(id) => <input id={id} className="input" type="date" required value={form.date} onChange={(e) => setForm({ ...form, date: e.target.value })} />}</Field>
          <Field label="Time worked" hint="Such as 1:30, 1.5, or 90m">{(id) => <input id={id} className="input text-right" required value={form.time} onChange={(e) => setForm({ ...form, time: e.target.value })} />}</Field>
        </div>
        <WorkFields projects={projects} services={services} projectId={form.projectId} serviceId={form.serviceId} required onChange={(p) => setForm({ ...form, ...p })} />
        <Field label="What you worked on (optional)" hint="You can show this to your customer when you bill.">{(id) => <textarea id={id} className="input" rows={2} value={form.notes} onChange={(e) => setForm({ ...form, notes: e.target.value })} />}</Field>
        {project?.billing === 'NotBillable' ? <p className="text-sm">This project isn't billed, so neither is this time.</p>
          : <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={form.isBillable} onChange={(e) => setForm({ ...form, isBillable: e.target.checked })} /> Bill this time</label>}
        <ErrorNote error={save.error ?? remove.error} />
        <div className="flex justify-end gap-2">
          {entry && <Button variant="ghost" className="mr-auto" disabled={remove.isPending} onClick={() => { if (window.confirm('Delete this time?')) remove.mutate() }}>Delete</Button>}
          <Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending}>Save time</Button>
        </div>
      </form>}
    </Dialog>
  )
}

function Rounding() {
  const client = useQueryClient()
  const rounding = useQuery(roundingQuery)
  const save = useMutation({ mutationFn: (minutes: number) => unwrap(api.PUT('/api/time/rounding', { body: { minutes } })), onSuccess: () => client.invalidateQueries() })
  if (!rounding.data) return null
  return (
    <section className="card space-y-2 text-sm">
      <label className="flex flex-wrap items-center gap-2">When billing, round each entry
        <select className="input w-auto" value={rounding.data.minutes} disabled={save.isPending} onChange={(e) => save.mutate(Number(e.target.value))}>
          <option value={0}>not at all: bill exact time</option><option value={6}>up to 6 minutes (a tenth of an hour)</option><option value={15}>up to 15 minutes</option>
        </select>
      </label>
      <p className="text-slate-600 dark:text-slate-400">What you really worked is always kept too.  A change here applies to time you enter from now on.</p>
      <ErrorNote error={save.error} />
    </section>
  )
}
