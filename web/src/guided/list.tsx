import { Link, useLocation } from '@tanstack/react-router'
import { ChevronRight } from 'lucide-react'
import { PageHeader } from '../components/help'
import { pageHelp } from '../help/pages'
import { forgetGuide, guides, useActiveGuide } from './saved'

export function Guides() {
  const active = useActiveGuide()
  return (
    <>
      <PageHeader title="Walk me through it" plain="Common jobs, one question at a time." help={pageHelp.guides} />
      <ul className="card divide-y divide-slate-100 p-0 dark:divide-slate-800">{guides.map((g) => (
        <li key={g.to}><Link to={g.to} className="flex items-center gap-3 px-5 py-3 hover:bg-slate-50 dark:hover:bg-slate-800/50">
          <span><span className="block font-medium">{g.name}</span><span className="block text-sm text-slate-600 dark:text-slate-400">{g.plain}</span></span>
          {active?.to === g.to && <span className="ml-auto text-sm font-medium text-emerald-700 dark:text-emerald-400">Pick up where you left off</span>}
          <ChevronRight size={17} className={`shrink-0 text-slate-400 ${active?.to === g.to ? '' : 'ml-auto'}`} />
        </Link></li>
      ))}</ul>
      <p className="text-sm">Coming from QuickBooks?  <Link to="/move" className="font-medium underline underline-offset-2">Move your books, step by step</Link>.</p>
    </>
  )
}

/** Shown on other pages while a guide is partway through, so there's always a way back. */
export function BackToGuide() {
  const active = useActiveGuide()
  const { pathname } = useLocation()
  if (!active || pathname.startsWith('/guide')) return null
  return (
    <div className="flex flex-wrap items-center gap-x-4 gap-y-1 border-b border-emerald-200 bg-emerald-50 px-4 py-2 text-sm text-emerald-950 print:hidden dark:border-emerald-900 dark:bg-emerald-950/60 dark:text-emerald-100">
      <p>You're partway through <b>{active.name}</b>.</p>
      <Link to={active.to} className="font-semibold underline underline-offset-2">Go back to it</Link>
      <button type="button" className="ml-auto underline underline-offset-2" onClick={() => forgetGuide(active.to)}>Stop</button>
    </div>
  )
}
