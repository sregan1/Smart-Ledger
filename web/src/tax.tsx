import { queryOptions } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from './api/client'
import { Field } from './components/ui'

export type TaxLine = Schemas['TaxLine']
export type TaxLineInfo = Schemas['TaxLineInfo']
export const taxLinesQuery = queryOptions({ queryKey: ['tax-lines'], queryFn: () => unwrap(api.GET('/api/tax-lines')), staleTime: Infinity })

const profitTypes: Schemas['AccountType'][] = ['Income', 'CostOfServices', 'Expense', 'OtherIncome', 'OtherExpense']
const ownerTypes: Schemas['AccountType'][] = ['Equity', 'CurrentLiability', 'LongTermLiability']
export const isProfit = (type: Schemas['AccountType']) => profitTypes.includes(type)

/** The lines an account of this type can go on. */
export const linesFor = (type: Schemas['AccountType'], lines: TaxLineInfo[]) => lines.filter((l) => (l.part === 'Owners' ? ownerTypes : profitTypes).includes(type))
export const lineLabel = (l: TaxLineInfo) => (l.number.startsWith('K') ? `Schedule K, line ${l.number.slice(2)}: ${l.name}` : `Line ${l.number}: ${l.name}`)

export function LineOptions({ type, lines }: { type: Schemas['AccountType']; lines: TaxLineInfo[] }) {
  return <><option value="">{isProfit(type) ? 'Not chosen yet' : 'None'}</option>{linesFor(type, lines).map((l) => <option key={l.line} value={l.line}>{lineLabel(l)}</option>)}</>
}

export function TaxLineSelect({ type, value, lines, onChange }: { type: Schemas['AccountType']; value: TaxLine | null; lines: TaxLineInfo[]; onChange: (line: TaxLine | null) => void }) {
  if (linesFor(type, lines).length === 0) return null
  return (
    <Field label="Line on the tax return (optional)" hint={lines.find((l) => l.line === value)?.plain ?? 'For the Tax Summary report.  Your accountant can tell you which one.'}>
      {(id) => <select id={id} className="input" value={value ?? ''} onChange={(e) => onChange((e.target.value || null) as TaxLine | null)}><LineOptions type={type} lines={lines} /></select>}
    </Field>
  )
}
