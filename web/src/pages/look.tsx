import { useEffect, useState } from 'react'
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader } from '../components/help'
import { linkButton } from '../components/styles'
import { Button, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { pageHelp } from '../help/pages'
import { lookQuery } from '../queries'

type Look = Schemas['DocumentLook']
const layouts: { value: Look['layout']; name: string; about: string }[] = [
  { value: 'Classic', name: 'Classic', about: 'Your logo and name on the left, the title on the right.' },
  { value: 'Modern', name: 'Modern', about: 'A band of your color across the top.' },
  { value: 'Compact', name: 'Compact', about: 'Smaller, so long invoices use fewer pages.' },
]
const colors = [['', 'Black and gray'], ['#047857', 'Green'], ['#1d4ed8', 'Blue'], ['#7c2d12', 'Brown'], ['#6d28d9', 'Purple'], ['#9f1239', 'Red']]

/** How invoices, estimates, and statements look, with a live example beside the choices. */
export function LookPage() {
  const look = useQuery(lookQuery)
  return (
    <>
      <PageHeader title="Look of your invoices" plain="Choose a layout, a color, and what each line shows.  Estimates and statements match." help={pageHelp.look} actions={<Link to="/settings" className={linkButton}>Back to settings</Link>} />
      <ErrorNote error={look.error} />
      {look.data ? <Editor saved={look.data} /> : <Loading />}
    </>
  )
}

function Editor({ saved }: { saved: Look }) {
  const client = useQueryClient()
  const [look, setLook] = useState(saved)
  const [shown, setShown] = useState(saved)
  // Waits for a pause in typing or dragging before drawing the example again.
  useEffect(() => { const wait = setTimeout(() => setShown(look), 400); return () => clearTimeout(wait) }, [look])
  const example = useQuery({ queryKey: ['look-example', shown], queryFn: () => unwrap(api.POST('/api/company/look/preview', { body: shown })), placeholderData: keepPreviousData, staleTime: 60_000, gcTime: 60_000, retry: false })
  const save = useMutation({ mutationFn: () => unwrap(api.PUT('/api/company/look', { body: look })), onSuccess: () => client.invalidateQueries(lookQuery) })
  const change = (part: Partial<Look>) => { setLook({ ...look, ...part }); save.reset() }
  const changed = JSON.stringify(look) !== JSON.stringify(saved)
  return (
    <div className="grid items-start gap-4 lg:grid-cols-[22rem_1fr]">
      <form className="card space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <fieldset className="space-y-2">
          <legend className="mb-1 font-semibold">Layout</legend>
          {layouts.map((l) => <label key={l.value} className="flex items-start gap-2 text-sm"><input type="radio" className="mt-1" name="layout" checked={look.layout === l.value} onChange={() => change({ layout: l.value })} /><span><b>{l.name}.</b>  {l.about}</span></label>)}
        </fieldset>
        <fieldset className="space-y-2">
          <legend className="mb-1 font-semibold">Color</legend>
          <div className="flex flex-wrap gap-2">
            {colors.map(([value, name]) => <button key={name} type="button" title={name} aria-label={name} aria-pressed={look.color === value} onClick={() => change({ color: value })}
              className={`h-8 w-8 rounded-full border border-slate-300 dark:border-slate-600 ${look.color === value ? 'ring-2 ring-emerald-600 ring-offset-2 dark:ring-offset-slate-900' : ''}`} style={{ background: value || '#334155' }} />)}
          </div>
          <label className="flex items-center gap-2 text-sm">Your own color <input type="color" value={look.color || '#334155'} onChange={(e) => change({ color: e.target.value })} /></label>
          <p className="text-xs text-slate-600 dark:text-slate-400">A light color is darkened where it's used for words, so they can always be read.</p>
        </fieldset>
        <fieldset className="space-y-2 text-sm">
          <legend className="mb-1 font-semibold">What each line shows</legend>
          <label className="flex items-center gap-2"><input type="checkbox" checked={look.showQuantity} onChange={(e) => change({ showQuantity: e.target.checked })} /> Hours or quantity</label>
          <label className="flex items-center gap-2"><input type="checkbox" checked={look.showRate} onChange={(e) => change({ showRate: e.target.checked })} /> Rate</label>
          <p className="text-xs text-slate-600 dark:text-slate-400">The description and amount always show.  Anything hidden is still in Smart Ledger.</p>
          {look.showQuantity && <Field label="Heading over quantities" hint="Such as Hours or Days.">{(id) => <input id={id} className="input" maxLength={20} value={look.quantityName} onChange={(e) => change({ quantityName: e.target.value })} />}</Field>}
        </fieldset>
        <ErrorNote error={save.error} />
        {save.isSuccess && !changed && <SuccessNote>Saved.  It's used the next time you open or send a document.</SuccessNote>}
        <div className="flex flex-wrap gap-2">
          <Button type="submit" variant="primary" disabled={save.isPending || !changed}>Save this look</Button>
          {changed && <Button onClick={() => change(saved)}>Undo changes</Button>}
        </div>
      </form>
      <section className="card space-y-2">
        <h2 className="font-semibold">Example</h2>
        <p className="text-sm text-slate-600 dark:text-slate-400">A made-up invoice with your company's details.{changed && '  Nothing changes until you save.'}</p>
        <ErrorNote error={example.error} />
        {example.data ? <iframe title="Example invoice" src={`${example.data.url}#view=FitH&toolbar=0`} className="h-[75vh] w-full rounded border border-slate-300 bg-slate-100 dark:border-slate-700" /> : !example.error && <Loading />}
      </section>
    </div>
  )
}
