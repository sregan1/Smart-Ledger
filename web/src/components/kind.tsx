import type { Schemas } from '../api/client'
import { businessKinds } from '../tax'

/** How the business is taxed.  Nothing is chosen for a new company, because a wrong guess would be easy to miss. */
export function KindChoice({ value, onChange }: { value: Schemas['BusinessKind'] | null; onChange: (kind: Schemas['BusinessKind']) => void }) {
  return (
    <fieldset className="space-y-2 text-sm">
      <legend className="mb-1 font-medium">How is it taxed?</legend>
      {businessKinds.map((k) => (
        <label key={k.kind} className="flex items-start gap-2">
          <input type="radio" name="kind" className="mt-1" required checked={value === k.kind} onChange={() => onChange(k.kind)} />
          <span><span className="font-medium">{k.name}</span><span className="block text-slate-600 dark:text-slate-400">{k.about}  It files {k.form}.</span></span>
        </label>
      ))}
    </fieldset>
  )
}
