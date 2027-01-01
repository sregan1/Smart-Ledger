import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from '../api/client'
import { ownFieldsQuery } from '../queries'
import { Tip } from './help'
import { Button, ErrorNote, Field } from './ui'

type On = Schemas['OwnFieldOn']
/** What's filled in, by the field's number. */
export type Own = Record<string, string>
export const ownWords = (own: Own) => Object.values(own).join('  ')

/** A box for each of your own fields, and nothing at all until there's one. */
export function OwnFieldInputs({ on, value, onChange, className }: { on: On; value: Own; onChange: (own: Own) => void; className?: string }) {
  const fields = useQuery(ownFieldsQuery)
  const shown = fields.data?.filter((f) => f.on === on && f.isActive) ?? []
  if (shown.length === 0) return null
  const boxes = shown.map((f) => <Field key={f.id} label={f.name} hint={f.prints ? 'Your customer sees this.' : undefined}>{(id) => <input id={id} className="input" maxLength={100} value={value[f.id] ?? ''} onChange={(e) => onChange({ ...value, [f.id]: e.target.value })} />}</Field>)
  return className ? <div className={className}>{boxes}</div> : <>{boxes}</>
}

/** What's filled in, for reading.  Goes inside a dl. */
export function OwnFacts({ on, value }: { on: On; value: Own }) {
  const fields = useQuery(ownFieldsQuery)
  return fields.data?.filter((f) => f.on === on && f.isActive && value[f.id]).map((f) => <div key={f.id} className="contents"><dt className="text-slate-600 dark:text-slate-400">{f.name}</dt><dd className="break-words">{value[f.id]}</dd></div>)
}

const places: { on: On; title: string; plain: string; example: string }[] = [
  { on: 'Customer', title: 'For each customer', plain: 'Prints on everything you send them.', example: 'such as Vendor number' },
  { on: 'Project', title: 'For each project', plain: 'Prints on invoices that bill the project.', example: 'such as Contract number' },
  { on: 'Invoice', title: 'For each invoice', plain: 'Also on estimates, credit memos, and recurring invoices.', example: 'such as Department' },
]

export function OwnFieldSettings() {
  const fields = useQuery(ownFieldsQuery)
  return (
    <section className="card space-y-4" id="own-fields">
      <h2 className="font-semibold">Your own fields <Tip>QuickBooks calls these custom fields.  You can leave this empty.</Tip></h2>
      <p className="text-sm">Keep track of something Smart Ledger doesn't ask for, up to five for each.  You can search for what you fill in.</p>
      <ErrorNote error={fields.error} />
      {fields.data && places.map((p) => <Place key={p.on} place={p} fields={fields.data.filter((f) => f.on === p.on)} />)}
    </section>
  )
}

function Place({ place, fields }: { place: (typeof places)[number]; fields: Schemas['OwnFieldInfo'][] }) {
  const client = useQueryClient()
  const [name, setName] = useState('')
  const done = (list: Schemas['OwnFieldInfo'][]) => client.setQueryData(ownFieldsQuery.queryKey, list)
  const add = useMutation({ mutationFn: () => unwrap(api.POST('/api/own-fields', { body: { on: place.on, name, prints: false, isActive: true } })), onSuccess: (list) => { setName(''); done(list) } })
  const change = useMutation({ mutationFn: ({ id, ...body }: Omit<Schemas['OwnFieldInfo'], 'inUse'>) => unwrap(api.PUT('/api/own-fields/{id}', { params: { path: { id } }, body })), onSuccess: done })
  const remove = useMutation({ mutationFn: (id: number) => unwrap(api.DELETE('/api/own-fields/{id}', { params: { path: { id } } })), onSuccess: done })
  const save = (f: Schemas['OwnFieldInfo'], part: { name?: string; prints?: boolean; isActive?: boolean }) => change.mutate({ id: f.id, on: f.on, name: f.name, prints: f.prints, isActive: f.isActive, ...part })
  return (
    <div className="space-y-2 border-t border-slate-100 pt-3 dark:border-slate-800">
      <h3 className="text-sm font-medium">{place.title}</h3>
      {fields.length > 0 && <ul className="text-sm">{fields.map((f) => (
        <li key={f.id} className="flex flex-wrap items-center gap-x-4 gap-y-1 py-1">
          <span className={f.isActive ? '' : 'text-slate-600 dark:text-slate-400'}>{f.name}{!f.isActive && ' (hidden)'}</span>
          {f.isActive && <label className="flex items-center gap-2"><input type="checkbox" checked={f.prints} onChange={(e) => save(f, { prints: e.target.checked })} aria-label={`Print ${f.name} for customers`} /> Customers see it</label>}
          <span className="ml-auto flex gap-1">
            <Button variant="ghost" aria-label={`Rename ${f.name}`} onClick={() => { const next = window.prompt('New name for this field', f.name); if (next?.trim()) save(f, { name: next }) }}>Rename</Button>
            {f.inUse || !f.isActive
              ? <Button variant="ghost" aria-label={`${f.isActive ? 'Hide' : 'Show'} ${f.name}`} onClick={() => save(f, { isActive: !f.isActive })}>{f.isActive ? 'Hide' : 'Show again'}</Button>
              : <Button variant="ghost" aria-label={`Delete ${f.name}`} onClick={() => remove.mutate(f.id)}>Delete</Button>}
          </span>
        </li>
      ))}</ul>}
      {fields.some((f) => f.isActive && f.prints) && <p className="text-xs text-slate-600 dark:text-slate-400">{place.plain}</p>}
      {fields.filter((f) => f.isActive).length < 5 && <form className="flex flex-wrap items-center gap-2" onSubmit={(e) => { e.preventDefault(); add.mutate() }}>
        <input className="input max-w-64" required maxLength={30} aria-label={`New field ${place.title.toLowerCase()}`} placeholder={`New field, ${place.example}`} value={name} onChange={(e) => { add.reset(); setName(e.target.value) }} />
        <Button type="submit" aria-label={`Add field ${place.title.toLowerCase()}`} disabled={add.isPending}>Add</Button>
      </form>}
      <ErrorNote error={add.error ?? change.error ?? remove.error} />
    </div>
  )
}
