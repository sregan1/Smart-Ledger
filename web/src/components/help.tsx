import { useId, useState, type ReactNode } from 'react'
import { ChevronDown, CircleHelp } from 'lucide-react'
import type { PageHelp } from '../help/pages'
import { glossary } from '../help/glossary'
import { usePreference } from '../preferences'

/** A short explanation beside a field or heading.  Works with mouse, keyboard, and touch. */
export function Tip({ children, label = 'What is this?' }: { children: ReactNode; label?: string }) {
  const [open, setOpen] = useState(false)
  const id = useId()
  const [tips] = usePreference('tips', 'on')
  if (tips === 'off') return null
  return (
    <span className="relative inline-block align-middle" onMouseLeave={() => setOpen(false)}>
      <button type="button" aria-label={label} aria-expanded={open} aria-describedby={open ? id : undefined} className="ml-1 text-slate-400 hover:text-emerald-700"
        onMouseEnter={() => setOpen(true)} onClick={() => setOpen(!open)} onBlur={() => setOpen(false)}
        onKeyDown={(e) => { if (e.key === 'Escape' && open) { e.preventDefault(); setOpen(false) } }}>
        <CircleHelp size={15} />
      </button>
      {open && <span id={id} role="tooltip" className="absolute top-full left-0 z-20 block w-64 rounded-md border border-slate-200 bg-white p-3 text-left text-xs font-normal text-slate-700 shadow-lg dark:border-slate-700 dark:bg-slate-800 dark:text-slate-200">{children}</span>}
    </span>
  )
}

/** An accounting word with its plain meaning. */
export function GlossaryTip({ term }: { term: string }) {
  const entry = glossary.find((g) => g.term === term)
  return entry ? <Tip label={`What does ${term} mean?`}><b>{entry.term}: {entry.plain}.</b> {entry.detail}</Tip> : null
}

export function HowThisWorks({ help }: { help: PageHelp }) {
  return (
    <details className="group rounded-lg border border-emerald-200 bg-emerald-50 text-sm dark:border-emerald-900 dark:bg-emerald-950/40">
      <summary className="flex cursor-pointer list-none items-center gap-2 px-4 py-2 font-medium">
        <CircleHelp size={16} /> {help.title}
        <ChevronDown size={16} className="ml-auto transition-transform group-open:rotate-180" />
      </summary>
      <ul className="list-disc space-y-1 px-9 pb-3">{help.points.map((p) => <li key={p}>{p}</li>)}</ul>
    </details>
  )
}

export function PageHeader({ title, plain, term, help, actions }: { title: string; plain: string; term?: string; help: PageHelp; actions?: ReactNode }) {
  return (
    <header className="space-y-3">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 className="text-2xl font-semibold">{title}{term && <GlossaryTip term={term} />}</h1>
          <p className="text-sm text-slate-600 dark:text-slate-400">{plain}</p>
        </div>
        <div className="flex flex-wrap gap-2">{actions}</div>
      </div>
      <HowThisWorks help={help} />
    </header>
  )
}
