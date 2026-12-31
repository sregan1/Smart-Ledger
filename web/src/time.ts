import { queryOptions } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from './api/client'
import { addDays } from './format'

export type TimeEntry = Schemas['TimeInfo']

export const timeQuery = (from: string | null, to: string | null, projectId?: number) => queryOptions({
  queryKey: ['time', from, to, projectId ?? 'all'], queryFn: () => unwrap(api.GET('/api/time', { params: { query: { from: from ?? undefined, to: to ?? undefined, projectId } } })),
})
/** Checked now and then, in case it was started in another window. */
export const timerQuery = queryOptions({ queryKey: ['timer'], queryFn: () => unwrap(api.GET('/api/time/timer')), refetchInterval: 60_000 })
export const roundingQuery = queryOptions({ queryKey: ['time-rounding'], queryFn: () => unwrap(api.GET('/api/time/rounding')) })

/** 90 becomes "1:30". */
export const formatTime = (minutes: number) => `${minutes < 0 ? '-' : ''}${Math.floor(Math.abs(minutes) / 60)}:${String(Math.abs(minutes) % 60).padStart(2, '0')}`

/** Reads 1:30, 1.5, 1h 30m, 90m, or 2h as minutes.  Blank is zero.  Anything unclear is NaN. */
export const parseTime = (text: string): number => {
  const t = text.trim().toLowerCase()
  if (t === '') return 0
  let m = /^(\d{1,3}):([0-5]\d)$/.exec(t)
  if (m) return Number(m[1]) * 60 + Number(m[2])
  if (/^(\d{1,3}(\.\d+)?|\.\d+)$/.test(t)) return Math.round(Number(t) * 60)
  m = /^(?:(\d{1,3}(?:\.\d+)?|\.\d+)\s*h(?:ours?|rs?)?)?\s*(?:(\d{1,4})\s*m(?:in(?:utes?|s)?)?)?$/.exec(t)
  return m ? Math.round(Number(m[1] ?? 0) * 60) + Number(m[2] ?? 0) : NaN
}

/** The Monday on or before a date. */
export const weekStart = (iso: string) => { const [y, m, d] = iso.split('-').map(Number); return addDays(iso, -((new Date(Date.UTC(y, m - 1, d)).getUTCDay() + 6) % 7)) }
export const dayName = (iso: string) => { const [y, m, d] = iso.split('-').map(Number); return new Date(y, m - 1, d).toLocaleDateString('en-US', { weekday: 'short', month: 'numeric', day: 'numeric' }).replace(',', '') }
