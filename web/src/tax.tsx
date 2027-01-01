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
export function lineLabel(l: TaxLineInfo) {
  const schedule = /^(K|L|M-1|M-2) (.+)$/.exec(l.number)
  if (schedule) return `Schedule ${schedule[1]}, line ${schedule[2]}: ${l.name}`
  return l.number === '' ? l.name : /^\d/.test(l.number) ? `Line ${l.number}: ${l.name}` : `${l.number}: ${l.name}`
}

/** How a business is taxed, in the words people use for it. */
export const businessKinds: { kind: Schemas['BusinessKind']; name: string; about: string; form: string }[] = [
  { kind: 'SoleProprietor', name: 'Sole proprietor, or an LLC with one owner', about: 'Just you, and you haven\'t asked the IRS for anything else.', form: 'Schedule C, with your own return' },
  { kind: 'Partnership', name: 'Partnership, or an LLC with several owners', about: 'Two or more owners, each taxed on their share.', form: 'Form 1065' },
  { kind: 'SCorporation', name: 'S corporation', about: 'A corporation or LLC that filed Form 2553.  Owners who work in it are on payroll.', form: 'Form 1120-S' },
  { kind: 'Corporation', name: 'C corporation', about: 'The company pays its own income tax.', form: 'Form 1120' },
]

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
