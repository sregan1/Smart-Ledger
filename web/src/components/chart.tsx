import { useState } from 'react'
import { formatMoney } from '../format'

const series = [{ key: 'income', label: 'Income', fill: 'fill-[#047857] dark:fill-[#10a37a]', swatch: 'bg-[#047857] dark:bg-[#10a37a]' }, { key: 'spending', label: 'Spending', fill: 'fill-[#eb6834] dark:fill-[#d95926]', swatch: 'bg-[#eb6834] dark:bg-[#d95926]' }] as const
interface Month { month: string; income: number; spending: number }

/** A round number at or above n, for the top of the scale. */
function niceTop(n: number) {
  if (n <= 0) return 100
  const unit = 10 ** Math.floor(Math.log10(n))
  return [1, 2, 2.5, 4, 5, 10].map((m) => m * unit).find((t) => t >= n)!
}
const short = (n: number) => (n >= 10000 ? `$${n / 1000}K` : `$${n.toLocaleString('en-US')}`)
const name = (iso: string, long = false) => { const [y, m] = iso.split('-').map(Number); return new Date(y, m - 1, 1).toLocaleDateString('en-US', long ? { month: 'long', year: 'numeric' } : { month: 'short' }) }

/** Income beside spending for each month.  Each month can be hovered, tapped, or reached with Tab. */
export function MonthsChart({ months }: { months: Month[] }) {
  const [at, setAt] = useState<number | null>(null)
  const [W, H, left, bottom, top] = [600, 190, 52, 22, 8]
  const max = niceTop(Math.max(...months.flatMap((m) => [m.income, m.spending])))
  const band = (W - left) / months.length
  const y = (v: number) => H - bottom - (Math.max(v, 0) / max) * (H - bottom - top)
  // Rounded at the top, square where it stands on the line.
  const bar = (x: number, v: number, w: number) => { const h = H - bottom - y(v), r = Math.min(4, h); return h <= 0 ? '' : `M${x},${H - bottom}v${-(h - r)}q0,${-r} ${r},${-r}h${w - 2 * r}q${r},0 ${r},${r}v${h - r}z` }
  const shown = at === null ? null : months[at]
  return (
    <figure className="relative">
      <figcaption className="mb-2 flex flex-wrap items-center gap-4 text-sm">
        {series.map((s) => <span key={s.key} className="flex items-center gap-1.5"><span className={`h-2.5 w-2.5 rounded-sm ${s.swatch}`} />{s.label}</span>)}
      </figcaption>
      <svg viewBox={`0 0 ${W} ${H}`} className="w-full" role="group" aria-label="Income and spending by month" onMouseLeave={() => setAt(null)}>
        {[0, 0.5, 1].map((t) => <g key={t}><line x1={left} x2={W} y1={y(max * t)} y2={y(max * t)} className="stroke-slate-200 dark:stroke-slate-700" /><text x={left - 8} y={y(max * t) + 4} textAnchor="end" className="fill-slate-500 text-[11px] dark:fill-slate-400">{short(max * t)}</text></g>)}
        {months.map((m, i) => {
          const x = left + band * i + band / 2
          return (
            <g key={m.month} tabIndex={0} role="img" aria-label={`${name(m.month, true)}: income ${formatMoney(m.income)}, spending ${formatMoney(m.spending)}`} onMouseEnter={() => setAt(i)} onClick={() => setAt(i)} onFocus={() => setAt(i)} onBlur={() => setAt(null)}>
              <rect x={left + band * i} y={0} width={band} height={H} className={at === i ? 'fill-slate-100 dark:fill-slate-800' : 'fill-transparent'} />
              <path d={bar(x - 21, m.income, 20)} className={series[0].fill} /><path d={bar(x + 1, m.spending, 20)} className={series[1].fill} />
              <text x={x} y={H - 6} textAnchor="middle" className="fill-slate-600 text-[11px] dark:fill-slate-300">{name(m.month)}</text>
            </g>
          )
        })}
      </svg>
      {shown && at !== null && (
        <div role="status" className="pointer-events-none absolute top-6 z-10 rounded-md border border-slate-200 bg-white p-2 text-xs shadow-lg dark:border-slate-700 dark:bg-slate-800" style={at < months.length / 2 ? { left: `${((left + band * (at + 1)) / W) * 100}%` } : { right: `${((W - left - band * at) / W) * 100}%` }}>
          <p className="font-semibold">{name(shown.month, true)}</p>
          {series.map((s) => <p key={s.key} className="flex items-center gap-2"><span className={`h-2 w-2 rounded-sm ${s.swatch}`} />{s.label}<span className="ml-auto pl-3 tabular-nums">{formatMoney(shown[s.key])}</span></p>)}
          <p className="mt-1 flex border-t border-slate-200 pt-1 font-semibold dark:border-slate-700">Profit<span className="ml-auto pl-3 tabular-nums">{formatMoney((Math.round(shown.income * 100) - Math.round(shown.spending * 100)) / 100)}</span></p>
        </div>
      )}
    </figure>
  )
}
