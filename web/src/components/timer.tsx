import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Play, Square } from 'lucide-react'
import { api, unwrap, type Schemas } from '../api/client'
import { projectsQuery, type Project } from '../projects'
import { servicesQuery } from '../queries'
import { formatTime, parseTime, timerQuery } from '../time'
import { ProjectSelect } from './pickers'
import { Button, Dialog, ErrorNote, Field, Loading } from './ui'

/** Choosing a project and service, shared by the timer and the time form. */
export function WorkFields({ projects, services, projectId, serviceId, onChange, required }: {
  projects: Project[]; services: Schemas['ServiceInfo'][]; projectId: number; serviceId: number; onChange: (patch: { projectId?: number; serviceId?: number }) => void; required?: boolean
}) {
  return (
    <>
      <Field label="Project">{(id) => <ProjectSelect id={id} projects={projects} value={projectId} required={required} empty="Choose a project" onChange={(v) => onChange({ projectId: v })} />}</Field>
      <Field label="Service (optional)" hint="Sets the rate, unless the project has its own.">{(id) => (
        <select id={id} className="input" value={serviceId || ''} onChange={(e) => onChange({ serviceId: Number(e.target.value) })}>
          <option value="">None</option>
          {services.filter((s) => s.isActive || s.id === serviceId).map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
        </select>
      )}</Field>
    </>
  )
}

export const NeedsProject = () => <p className="text-sm">Time goes on a project.  <Link className="font-medium underline" to="/projects" search={{ new: true }}>Add a project</Link> first.</p>

/** The timer in the top bar.  It runs on the server, so closing this window doesn't stop it. */
export function TimerBox() {
  const timer = useQuery(timerQuery)
  const [open, setOpen] = useState(false)
  const running = timer.data?.timer
  if (!timer.data) return null
  return (
    <>
      {running
        ? <Button onClick={() => setOpen(true)} aria-label="Stop the timer"><Square size={14} className="fill-red-600 text-red-600" /><span className="max-w-32 truncate max-sm:hidden">{running.projectName || 'Timer'}</span><Elapsed key={running.startedAt} from={running.seconds} /></Button>
        : <Button variant="ghost" className="whitespace-nowrap" onClick={() => setOpen(true)}><Play size={15} /> <span className="max-sm:sr-only">Start timer</span></Button>}
      {open && <TimerDialog timer={running ?? null} onClose={() => setOpen(false)} />}
    </>
  )
}

function Elapsed({ from }: { from: number }) {
  const [seconds, setSeconds] = useState(from)
  useEffect(() => {
    const began = Date.now()
    const tick = setInterval(() => setSeconds(from + Math.floor((Date.now() - began) / 1000)), 1000)
    return () => clearInterval(tick)
  }, [from])
  return <span className="tabular-nums" role="timer">{formatTime(Math.floor(seconds / 60))}:{String(seconds % 60).padStart(2, '0')}</span>
}

function TimerDialog({ timer, onClose }: { timer: Schemas['TimerInfo'] | null; onClose: () => void }) {
  const projects = useQuery(projectsQuery)
  const services = useQuery(servicesQuery)
  return (
    <Dialog title={timer ? 'Stop the timer' : 'Start a timer'} onClose={onClose}>
      <ErrorNote error={projects.error ?? services.error} />
      {!projects.data || !services.data ? <Loading /> : projects.data.every((p) => !p.isActive) ? <NeedsProject /> : <TimerForm timer={timer} projects={projects.data} services={services.data} onClose={onClose} />}
    </Dialog>
  )
}

function TimerForm({ timer, projects, services, onClose }: { timer: Schemas['TimerInfo'] | null; projects: Project[]; services: Schemas['ServiceInfo'][]; onClose: () => void }) {
  const client = useQueryClient()
  // Set only if the person changes it, so the server's own count is used otherwise.
  const [time, setTime] = useState<string | null>(timer?.needsCheck ? '' : null)
  const [form, setForm] = useState({ projectId: timer?.projectId ?? 0, serviceId: timer?.serviceId ?? 0, notes: timer?.notes ?? '' })
  const done = async () => { await client.invalidateQueries(); onClose() }
  const work = { serviceId: form.serviceId || null, notes: form.notes }
  const start = useMutation({ mutationFn: () => unwrap(api.POST('/api/time/timer', { body: { ...work, projectId: form.projectId || null } })), onSuccess: done })
  const stop = useMutation({
    mutationFn: () => {
      const minutes = time === null ? null : parseTime(time)
      if (minutes !== null && (Number.isNaN(minutes) || minutes === 0)) throw new Error('Enter how long you worked, such as 1:30 or 1.5.')
      return unwrap(api.POST('/api/time/timer/stop', { body: { ...work, projectId: form.projectId, minutes, isBillable: true } }))
    }, onSuccess: done,
  })
  const discard = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/time/timer')), onSuccess: done })
  const busy = start.isPending || stop.isPending || discard.isPending
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); if (timer) stop.mutate(); else start.mutate() }}>
      {timer?.needsCheck && <p className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-sm text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">This has been running for {formatTime(Math.floor(timer.seconds / 60))}.  Did you forget it?  Enter how long you really worked.</p>}
      <WorkFields projects={projects} services={services} projectId={form.projectId} serviceId={form.serviceId} required={!!timer} onChange={(p) => setForm({ ...form, ...p })} />
      <Field label="What you worked on (optional)" hint="You can show this to your customer when you bill.">{(id) => <input id={id} className="input" value={form.notes} onChange={(e) => setForm({ ...form, notes: e.target.value })} />}</Field>
      {timer && <Field label="Time worked">{(id) => <input id={id} className="input text-right" required value={time ?? formatTime(Math.max(1, Math.round(timer.seconds / 60)))} onChange={(e) => setTime(e.target.value)} />}</Field>}
      {!timer && <p className="text-sm text-slate-600 dark:text-slate-400">It keeps running if you close this window.  You can choose the project when you stop.</p>}
      <ErrorNote error={start.error ?? stop.error ?? discard.error} />
      <div className="flex flex-wrap justify-end gap-2">
        {timer && <Button variant="ghost" className="mr-auto" disabled={busy} onClick={() => { if (window.confirm('Throw this time away?')) discard.mutate() }}>Discard</Button>}
        <Button onClick={onClose}>{timer ? 'Keep it running' : 'Cancel'}</Button>
        <Button type="submit" variant="primary" disabled={busy}>{timer ? 'Stop and save' : 'Start'}</Button>
      </div>
    </form>
  )
}
