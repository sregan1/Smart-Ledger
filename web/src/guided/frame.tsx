import type { ReactNode } from 'react'
import { Link } from '@tanstack/react-router'
import { ChevronRight } from 'lucide-react'
import { Button, ErrorNote } from '../components/ui'

/**
 * One question at a time.
 * @param outside Windows that have their own form.
 */
export function Step({ guide, at, of, question, why, error, onBack, onStartOver, next, outside, children }: {
  guide: string; at: number; of: number; question: string; why?: ReactNode; error?: unknown; onBack?: () => void; onStartOver: () => void
  next?: { label?: string; run: () => void; busy?: boolean; disabled?: boolean }; outside?: ReactNode; children: ReactNode
}) {
  // Without a Next button the content may have forms of its own, and those can't be nested.
  const Box = next ? 'form' : 'div'
  return (
    <div className="mx-auto max-w-2xl space-y-4">
      <div className="flex flex-wrap items-baseline justify-between gap-2 text-sm">
        <p className="font-semibold">{guide}</p>
        <p className="text-slate-600 dark:text-slate-400">Step {at + 1} of {of}</p>
      </div>
      <div className="h-1.5 rounded bg-slate-200 dark:bg-slate-800" aria-hidden><div className="h-full rounded bg-emerald-600 transition-[width]" style={{ width: `${((at + 1) / of) * 100}%` }} /></div>
      <Box className="card space-y-4" key={at} onSubmit={next && ((e: React.SyntheticEvent) => { e.preventDefault(); next.run() })}>
        <div className="space-y-1"><h1 className="text-xl font-semibold">{question}</h1>{why && <p className="text-sm text-slate-600 dark:text-slate-400">{why}</p>}</div>
        {children}
        <ErrorNote error={error} />
        {(onBack || next) && <div className="flex justify-between gap-2 pt-2">
          {onBack ? <Button onClick={onBack}>Back</Button> : <span />}
          {next && <Button type="submit" variant="primary" disabled={next.busy || next.disabled}>{next.label ?? 'Next'}</Button>}
        </div>}
      </Box>
      {outside}
      <p className="flex justify-center gap-6 text-sm"><Link to="/guide" className="underline underline-offset-2">Leave this for now</Link>{at > 0 && <button type="button" className="underline underline-offset-2" onClick={onStartOver}>Start over</button>}</p>
    </div>
  )
}

/** Big buttons for one answer.  Choosing one moves on. */
export function Answers({ items }: { items: { key: string | number; label: string; note?: ReactNode; right?: ReactNode; pick: () => void }[] }) {
  return (
    <ul className="space-y-2">{items.map((i) => (
      <li key={i.key}><button type="button" onClick={i.pick} className="flex w-full items-center gap-3 rounded-lg border border-slate-300 px-4 py-3 text-left hover:border-emerald-600 hover:bg-emerald-50 dark:border-slate-700 dark:hover:bg-emerald-950/40">
        <span className="min-w-0"><span className="block font-medium">{i.label}</span>{i.note && <span className="block text-sm text-slate-600 dark:text-slate-400">{i.note}</span>}</span>
        <span className="ml-auto font-medium whitespace-nowrap tabular-nums">{i.right}</span><ChevronRight size={17} className="shrink-0 text-slate-400" />
      </button></li>
    ))}</ul>
  )
}

/** The end of a guide: what happened, and what usually comes next. */
export function Finished({ title, children, actions }: { title: string; children: ReactNode; actions: ReactNode }) {
  return (
    <section className="card mx-auto max-w-2xl space-y-4" role="status">
      <h1 className="text-xl font-semibold">{title}</h1>
      <div className="space-y-2 text-sm">{children}</div>
      <div className="flex flex-wrap gap-2">{actions}<Link to="/"><Button>Home</Button></Link></div>
    </section>
  )
}

export const Caution = ({ children }: { children: ReactNode }) => <p role="alert" className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-sm text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">{children}</p>
