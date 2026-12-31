import { formatMoney, parseAmount, parseNumber } from '../format'
import { Field } from './ui'

/** How much of an agreed price to bill. */
export interface Share { part: 'all' | 'percent' | 'amount'; value: string }

/** For the server.  Neither one means everything that's left. */
export function shareInput({ part, value }: Share): { percent: number | null; amount: number | null } {
  const n = part === 'percent' ? parseNumber(value) : parseAmount(value)
  if (part !== 'all' && (Number.isNaN(n) || n <= 0)) throw new Error(part === 'percent' ? 'Enter a percentage, such as 30.' : 'Enter an amount, such as 2500.00.')
  return { percent: part === 'percent' ? n : null, amount: part === 'amount' ? n : null }
}

/** @param tax True when the price has sales tax on top. */
export function ShareFields({ share, onChange, what, total, left, started, tax }: { share: Share; onChange: (s: Share) => void; what: string; total: number; left: number; started: boolean; tax?: boolean }) {
  const choice = (part: Share['part'], label: string) => <label className="flex items-center gap-2 text-sm"><input type="radio" name="part" checked={share.part === part} onChange={() => onChange({ part, value: '' })} /> {label}</label>
  const note = tax ? ', before sales tax.' : '.'
  return (
    <>
      <fieldset className="space-y-2"><legend className="sr-only">Amount</legend>
        {choice('all', `${started ? 'All that\'s left' : 'All of it'}, ${formatMoney(left)}`)}
        {choice('percent', `A percentage of the ${what}`)}
        {choice('amount', 'An amount')}
      </fieldset>
      {share.part === 'percent' && <Field label="Percent" hint={`Of ${formatMoney(total)}${note}`}>{(id) => <input id={id} className="input text-right" inputMode="decimal" required value={share.value} onChange={(e) => onChange({ ...share, value: e.target.value })} />}</Field>}
      {share.part === 'amount' && <Field label="Amount" hint={`Up to ${formatMoney(left)}${note}`}>{(id) => <input id={id} className="input text-right" inputMode="decimal" required value={share.value} onChange={(e) => onChange({ ...share, value: e.target.value })} />}</Field>}
    </>
  )
}
