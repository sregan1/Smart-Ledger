import type { Schemas } from '../api/client'
import { billingText, type Project } from '../projects'
import { categoryGroups, isCategory } from '../spending'

/** Every account money can be spent on, grouped so the usual ones come first. */
export function CategorySelect({ accounts, value, onChange, id, className = 'input', empty = 'Choose a category', required, 'aria-label': label }: {
  accounts: Schemas['AccountInfo'][]; value: number | null; onChange: (id: number) => void; id?: string; className?: string; empty?: string; required?: boolean; 'aria-label'?: string
}) {
  const shown = accounts.filter((a) => isCategory(a) && (a.isActive || a.id === value))
  return (
    <select id={id} aria-label={label} className={className} required={required} value={value || ''} onChange={(e) => onChange(Number(e.target.value))}>
      <option value="">{empty}</option>
      {categoryGroups.map((g) => {
        const group = shown.filter((a) => (g.types as readonly string[]).includes(a.type))
        return group.length > 0 && <optgroup key={g.label} label={g.label}>{group.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</optgroup>
      })}
    </select>
  )
}

/** Current projects, plus the one already chosen.  Pass a customer to show only theirs. */
export function ProjectSelect({ projects, value, onChange, customerId, id, className = 'input', empty = 'No project', required, 'aria-label': label }: {
  projects: Project[]; value: number | null; onChange: (id: number) => void; customerId?: number; id?: string; className?: string; empty?: string; required?: boolean; 'aria-label'?: string
}) {
  const shown = projects.filter((p) => (p.isActive || p.id === value) && (customerId === undefined || p.customerId === customerId))
  const customers = [...new Set(shown.map((p) => p.customerName))]
  return (
    <select id={id} aria-label={label} className={className} required={required} value={value || ''} onChange={(e) => onChange(Number(e.target.value))}>
      <option value="">{empty}</option>
      {customerId !== undefined ? shown.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)
        : customers.map((c) => <optgroup key={c} label={c}>{shown.filter((p) => p.customerName === c).map((p) => <option key={p.id} value={p.id}>{p.name}{p.billing === 'NotBillable' ? ` (${billingText.NotBillable.toLowerCase()})` : ''}</option>)}</optgroup>)}
    </select>
  )
}
