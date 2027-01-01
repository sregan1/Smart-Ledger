import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from '../api/client'
import { tagsQuery } from '../queries'
import { Tip } from './help'
import { Button, ErrorNote, Field } from './ui'

/** Nothing at all until there's a tag to choose, so it stays out of the way of people who don't use them. */
export function TagSelect({ value, onChange, label = 'Tag (optional)', className = 'text-xs font-medium' }: { value: number; onChange: (id: number) => void; label?: string; className?: string }) {
  const tags = useQuery(tagsQuery)
  const shown = tags.data?.filter((t) => t.isActive || t.id === value) ?? []
  if (shown.length === 0) return null
  return (
    <label className={className}>{label}
      <select className="input mt-1" value={value} onChange={(e) => onChange(Number(e.target.value))}>
        <option value={0}>No tag</option>
        {shown.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}
      </select>
    </label>
  )
}

/** A line's tag, for reading. */
export const TagName = ({ name }: { name: string }) => (name ? <span className="w-fit rounded bg-slate-100 px-2 text-xs leading-5 dark:bg-slate-800">{name}</span> : null)

export function TagSettings() {
  const client = useQueryClient()
  const tags = useQuery(tagsQuery)
  const [name, setName] = useState('')
  const done = (list: Schemas['TagInfo'][]) => { client.setQueryData(tagsQuery.queryKey, list); void client.invalidateQueries({ queryKey: ['report'] }) }
  const add = useMutation({ mutationFn: () => unwrap(api.POST('/api/tags', { body: { name, isActive: true } })), onSuccess: (list) => { setName(''); done(list) } })
  const change = useMutation({ mutationFn: ({ id, ...body }: { id: number; name: string; isActive: boolean }) => unwrap(api.PUT('/api/tags/{id}', { params: { path: { id } }, body })), onSuccess: done })
  const remove = useMutation({ mutationFn: (id: number) => unwrap(api.DELETE('/api/tags/{id}', { params: { path: { id } } })), onSuccess: done })
  return (
    <section className="card space-y-3" id="tags">
      <h2 className="font-semibold">Tags <Tip>QuickBooks calls these classes.  You can leave this empty.</Tip></h2>
      <p className="text-sm">Tags split your profit by parts of your business, such as Training and Consulting.  Once you add one, you can choose it on each line of income or cost, and Profit & Loss can show a column for each.</p>
      <ErrorNote error={tags.error} />
      {!!tags.data?.length && <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">{tags.data.map((t) => (
        <li key={t.id} className="flex flex-wrap items-center gap-2 py-1">
          <span className={t.isActive ? '' : 'text-slate-600 dark:text-slate-400'}>{t.name}{!t.isActive && ' (hidden)'}</span>
          <span className="ml-auto flex gap-1">
            <Button variant="ghost" aria-label={`Rename ${t.name}`} onClick={() => { const next = window.prompt('New name for this tag', t.name); if (next?.trim()) change.mutate({ id: t.id, name: next, isActive: t.isActive }) }}>Rename</Button>
            {t.inUse || !t.isActive
              ? <Button variant="ghost" aria-label={`${t.isActive ? 'Hide' : 'Show'} ${t.name}`} onClick={() => change.mutate({ id: t.id, name: t.name, isActive: !t.isActive })}>{t.isActive ? 'Hide' : 'Show again'}</Button>
              : <Button variant="ghost" aria-label={`Delete ${t.name}`} onClick={() => remove.mutate(t.id)}>Delete</Button>}
          </span>
        </li>
      ))}</ul>}
      <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => { e.preventDefault(); add.mutate() }}>
        <Field label="New tag">{(id) => <input id={id} className="input" required maxLength={40} value={name} onChange={(e) => { add.reset(); setName(e.target.value) }} />}</Field>
        <Button type="submit" disabled={add.isPending}>Add tag</Button>
      </form>
      <ErrorNote error={add.error ?? change.error ?? remove.error} />
    </section>
  )
}
