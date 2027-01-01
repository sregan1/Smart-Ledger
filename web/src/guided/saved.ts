import { useState, useSyncExternalStore } from 'react'
import type { QueryClient } from '@tanstack/react-query'

/** The guides, and where each one starts. */
export const guides = [
  { to: '/guide/bill', name: 'Bill a customer', plain: 'Make an invoice, check it, and send it.' },
  { to: '/guide/paid', name: 'I got paid', plain: 'Record a check, bank transfer, or other payment.' },
  { to: '/guide/bank', name: 'Sort my bank activity', plain: 'Bring in your bank\'s file and say what each line was.' },
  { to: '/guide/card', name: 'Pay my credit card', plain: 'Record it the right way, so nothing counts twice.' },
  { to: '/guide/close', name: 'Close the month', plain: 'Finish a month, check it, and lock it.' },
  { to: '/guide/year', name: 'Send my accountant the year', plain: 'Check the year, send the reports in one file, and lock it.' },
] as const
export type GuidePath = (typeof guides)[number]['to']

// Answers last until the tab is closed or you sign out, so you can go do something else partway through.
const key = (to: string) => `smartledger${to}`
const activeKey = 'smartledger/guide'
const listeners = new Set<() => void>()
const changed = () => listeners.forEach((l) => l())
const listen = (l: () => void) => { listeners.add(l); return () => listeners.delete(l) }

export const forgetGuide = (to: GuidePath) => { sessionStorage.removeItem(key(to)); if (sessionStorage.getItem(activeKey) === to) sessionStorage.removeItem(activeKey); changed() }
export const forgetGuides = () => { for (const g of guides) sessionStorage.removeItem(key(g.to)); sessionStorage.removeItem(activeKey); changed() }

/** A guide someone else left partway through in this tab isn't yours to finish. */
export const rememberWhoSignedIn = (userName: string) => {
  const who = userName.trim().toLowerCase()
  if (sessionStorage.getItem('smartledger/who') !== who) forgetGuides()
  sessionStorage.setItem('smartledger/who', who)
}

/** After saving.  The preview is left alone, because it was for something that's done now. */
export const refresh = (client: QueryClient) => client.invalidateQueries({ predicate: (q) => !String(q.queryKey[0]).startsWith('guide-') })

/** The guide you're partway through, if there is one. */
export const useActiveGuide = () => { const to = useSyncExternalStore(listen, () => sessionStorage.getItem(activeKey)); return guides.find((g) => g.to === to) }

/** A guide's answers so far. */
export function useAnswers<T extends { step: number }>(to: GuidePath, first: T) {
  const [answers, set] = useState<T>(() => { try { return { ...first, ...(JSON.parse(sessionStorage.getItem(key(to)) ?? '{}') as Partial<T>) } } catch { return first } })
  const change = (patch: Partial<T>) => {
    const next = { ...answers, ...patch }
    set(next)
    sessionStorage.setItem(key(to), JSON.stringify(next))
    if (next.step > 0) sessionStorage.setItem(activeKey, to)
    else if (sessionStorage.getItem(activeKey) === to) sessionStorage.removeItem(activeKey)
    changed()
  }
  const startOver = () => { set(first); forgetGuide(to) }
  return { answers, change, startOver }
}
