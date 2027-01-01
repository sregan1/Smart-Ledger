import type { Schemas } from '../api/client'
import { statusText } from '../sales'

const neutral = 'bg-slate-200 text-slate-800 dark:bg-slate-700 dark:text-slate-100'
const good = 'bg-emerald-100 text-emerald-900 dark:bg-emerald-950 dark:text-emerald-200'
const info = 'bg-sky-100 text-sky-900 dark:bg-sky-950 dark:text-sky-200'
const alert = 'bg-red-100 text-red-900 dark:bg-red-950 dark:text-red-200'
const tones = { neutral, good, info, alert }
const colors: Record<Schemas['SalesStatus'], string> = {
  NotSent: neutral, Sent: info, PartlyPaid: info, Paid: good, Overdue: alert, Void: neutral, Unused: info, PartlyUsed: info, Used: good, WrittenOff: neutral,
}

export const Pill = ({ tone, children }: { tone: keyof typeof tones; children: React.ReactNode }) =>
  <span className={`inline-block rounded-full px-2 py-0.5 text-xs font-semibold whitespace-nowrap ${tones[tone]}`}>{children}</span>

export const StatusBadge = ({ status }: { status: Schemas['SalesStatus'] }) =>
  <span className={`inline-block rounded-full px-2 py-0.5 text-xs font-semibold whitespace-nowrap ${colors[status]}`}>{statusText[status]}</span>
