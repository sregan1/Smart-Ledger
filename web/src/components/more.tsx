import { useState } from 'react'
import { ChevronDown } from 'lucide-react'
import { Button } from './ui'

export interface MoreItem { label: string; run?: () => void; download?: string; disabled?: boolean; why?: string }

/** Holds what's rarely needed, so the usual next step stands out. */
export function MoreMenu({ items }: { items: (MoreItem | false | null | undefined)[] }) {
  const [open, setOpen] = useState(false)
  const shown = items.filter((i): i is MoreItem => !!i)
  const look = 'block w-full rounded px-3 py-2 text-left text-sm hover:bg-slate-100 disabled:cursor-not-allowed disabled:opacity-50 dark:hover:bg-slate-700'
  if (shown.length === 0) return null
  return (
    <div className="relative" onBlur={(e) => { if (!e.currentTarget.contains(e.relatedTarget)) setOpen(false) }} onKeyDown={(e) => { if (e.key === 'Escape') setOpen(false) }}>
      <Button aria-expanded={open} onClick={() => setOpen(!open)}>More <ChevronDown size={15} /></Button>
      {open && (
        <div className="absolute left-0 z-20 mt-1 w-max sm:right-0 sm:left-auto max-w-[80vw] min-w-44 rounded-md border border-slate-200 bg-white p-1 shadow-lg dark:border-slate-700 dark:bg-slate-800">
          {shown.map((i) => i.download
            ? <a key={i.label} href={i.download} download className={look} onClick={() => setOpen(false)}>{i.label}</a>
            : <button key={i.label} type="button" className={look} disabled={i.disabled} title={i.why} onClick={() => { setOpen(false); i.run?.() }}>{i.label}{i.why && <span className="block text-xs">{i.why}</span>}</button>)}
        </div>
      )}
    </div>
  )
}
