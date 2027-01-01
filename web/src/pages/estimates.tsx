import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { api, unwrap, type Schemas } from '../api/client'
import { EmailDialog, EmailHistory } from '../components/email'
import { OwnFacts } from '../components/own-fields'
import { PageHeader } from '../components/help'
import { MoreMenu } from '../components/more'
import { PdfDialog } from '../components/pdf'
import { Pill } from '../components/status'
import { DataTable } from '../components/table'
import { Button, Dialog, EmptyState, ErrorNote, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatMoney, formatRate, today } from '../format'
import { pageHelp } from '../help/pages'
import { estimateQuery, estimatesQuery, estimateStatus, type EstimateInfo, type SaleStart } from '../sales'
import { ProjectForm } from './projects'
import { shareInput, ShareFields, type Share } from '../components/share'
import { SaleEditor } from './sales-editor'

type Row = Schemas['EstimateSummary']
type Status = Schemas['EstimateStatus']
const tone: Record<Status, 'neutral' | 'good' | 'info' | 'alert'> = { Draft: 'neutral', Sent: 'info', Accepted: 'good', Declined: 'neutral', Expired: 'alert', Invoiced: 'good' }
const Badge = ({ status }: { status: Status }) => <Pill tone={tone[status]}>{estimateStatus[status]}</Pill>

const columns: ColumnDef<Row>[] = [
  { accessorKey: 'number', header: 'Number', cell: ({ row: { original: r } }) => <Link to="/estimates/$id" params={{ id: String(r.id) }} className="font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300">{r.number}</Link> },
  { accessorKey: 'date', header: 'Date', cell: ({ row: { original: r } }) => formatDate(r.date) },
  { accessorKey: 'customerName', header: 'Customer' },
  { accessorKey: 'expiresOn', header: 'Good through', cell: ({ row: { original: r } }) => formatDate(r.expiresOn) },
  { accessorKey: 'total', header: 'Total', meta: { right: true }, cell: ({ row: { original: r } }) => formatMoney(r.total) },
  { accessorKey: 'invoiced', header: 'Invoiced', meta: { right: true }, cell: ({ row: { original: r } }) => (r.invoiced ? formatMoney(r.invoiced) : '') },
  { accessorKey: 'status', header: 'Status', cell: ({ row: { original: r } }) => <Badge status={r.status} /> },
]
const filters: { label: string; test: (r: Row) => boolean }[] = [
  { label: 'All', test: () => true },
  { label: 'Waiting', test: (r) => r.status === 'Sent' || r.status === 'Draft' },
  { label: 'To invoice', test: (r) => r.status === 'Accepted' && r.left > 0 },
  { label: 'Closed', test: (r) => r.status === 'Invoiced' || r.status === 'Declined' || r.status === 'Expired' },
]

export function EstimateList() {
  const estimates = useQuery(estimatesQuery)
  const [filter, setFilter] = useState(0)
  const [text, setText] = useState('')
  const q = text.trim().toLowerCase()
  const rows = useMemo(() => (estimates.data ?? []).filter((r) => filters[filter].test(r) && `${r.number} ${r.customerName} ${r.ownWords}`.toLowerCase().includes(q)), [estimates.data, filter, q])
  const create = <Link to="/estimates/new"><Button variant="primary">New estimate</Button></Link>
  return (
    <>
      <PageHeader title="Estimates" term="Estimate" plain="Prices you offer before the work starts." help={pageHelp.estimates} actions={create} />
      <ErrorNote error={estimates.error} />
      {estimates.isPending ? <Loading /> : estimates.data?.length === 0
        ? <EmptyState title="No estimates yet" action={create}>Tell a customer what the work will cost.  When they say yes, turn it into a project or an invoice without typing it again.</EmptyState>
        : estimates.data && <>
          <div className="flex flex-wrap items-center gap-3">
            <div role="group" aria-label="Show" className="flex flex-wrap gap-1">{filters.map((f, i) => <Button key={f.label} variant={i === filter ? 'primary' : 'secondary'} aria-pressed={i === filter} onClick={() => setFilter(i)}>{f.label}</Button>)}</div>
            <input className="input max-w-60" type="search" aria-label="Find by number or customer" placeholder="Number or customer" value={text} onChange={(e) => setText(e.target.value)} />
          </div>
          {rows.length === 0 ? <p className="text-sm text-slate-600 dark:text-slate-400">Nothing matches.</p> : <DataTable data={rows} columns={columns} label="Estimates" />}
        </>}
    </>
  )
}

export function EstimateView({ id }: { id: number }) {
  const estimate = useQuery(estimateQuery(id))
  const [draft, setDraft] = useState<SaleStart | null>(null)
  if (estimate.isPending) return <Loading />
  if (estimate.isError) return <><ErrorNote error={estimate.error} /><Link to="/estimates" className="underline">All estimates</Link></>
  return draft ? <SaleEditor kind="Invoice" start={draft} onBack={() => setDraft(null)} /> : <Details e={estimate.data} onDraft={setDraft} />
}

function Details({ e, onDraft }: { e: EstimateInfo; onDraft: (d: SaleStart) => void }) {
  const s = e.summary
  const path = { params: { path: { id: s.id } } }
  const client = useQueryClient()
  const navigate = useNavigate()
  const [open, setOpen] = useState<'email' | 'invoice' | 'project' | 'pdf' | null>(null)
  const [sentTo, setSentTo] = useState('')
  const email = () => { setSentTo(''); setOpen('email') }
  const refresh = () => client.invalidateQueries()
  const sent = useMutation({ mutationFn: (value: boolean) => unwrap(api.PUT('/api/estimates/{id}/sent', { ...path, body: { sent: value } })), onSuccess: refresh })
  const answer = useMutation({ mutationFn: (value: Schemas['EstimateAnswer']) => unwrap(api.PUT('/api/estimates/{id}/answer', { ...path, body: { version: e.version, answer: value, date: today() } })), onSuccess: refresh })
  const remove = useMutation({
    mutationFn: () => unwrap(api.DELETE('/api/estimates/{id}', { params: { path: { id: s.id }, query: { version: e.version } } })),
    onSuccess: async () => { await navigate({ to: '/estimates' }); void client.invalidateQueries({ queryKey: ['estimates'] }) },
  })
  const waiting = s.status === 'Draft' || s.status === 'Sent' || s.status === 'Expired'
  const muted = 'text-slate-600 dark:text-slate-400'
  return (
    <>
      <Link to="/estimates" className="text-sm underline underline-offset-2">All estimates</Link>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold">Estimate {s.number}</h1>
        <Badge status={s.status} />
        <div className="ml-auto flex flex-wrap gap-2">
          <MoreMenu items={[
            s.status !== 'Draft' && { label: e.sentAt ? 'Email it again' : 'Email it', run: email },
            { label: 'Download PDF', download: `/api/estimates/${s.id}/pdf` },
            waiting && { label: e.sentAt ? 'Mark as not sent' : 'Mark as sent', disabled: sent.isPending, run: () => sent.mutate(!e.sentAt) },
            e.canChange && !e.sentAt && e.invoices.length === 0 && { label: 'Delete', disabled: remove.isPending, run: () => { if (window.confirm(`Delete estimate ${s.number}?`)) remove.mutate() } },
          ]} />
          <Button onClick={() => setOpen('pdf')}>Preview PDF</Button>
          {e.canChange && <Link to="/estimates/$id/edit" params={{ id: String(s.id) }}><Button>Edit</Button></Link>}
          {s.status === 'Draft' && <Button variant="primary" onClick={email}>Email</Button>}
        </div>
      </header>
      <ErrorNote error={sent.error ?? answer.error ?? remove.error} />
      {sentTo && <SuccessNote>Emailed to {sentTo}.</SuccessNote>}

      {waiting && (
        <section className="card flex flex-wrap items-center gap-3" aria-label="Answer">
          <div className="mr-auto"><h2 className="font-semibold">Did the customer say yes?</h2><p className={`text-sm ${muted}`}>{s.status === 'Expired' ? `This price was good through ${formatDate(s.expiresOn)}.  You can still accept it.` : 'Record the answer here when you hear back.'}</p></div>
          <Button disabled={answer.isPending} onClick={() => answer.mutate('Declined')}>Declined</Button>
          <Button variant="primary" disabled={answer.isPending} onClick={() => answer.mutate('Accepted')}>Accepted</Button>
        </section>
      )}
      {s.status === 'Declined' && <p className="card text-sm">The customer said no{e.answeredOn && ` on ${formatDate(e.answeredOn)}`}.  <button type="button" className="font-semibold underline" onClick={() => answer.mutate('Waiting')}>They changed their mind</button></p>}
      {s.status === 'Accepted' && !e.projectId && s.left > 0 && (
        <section className="card space-y-3" aria-label="Next step">
          <h2 className="font-semibold">{s.invoiced > 0 ? `${formatMoney(s.left)} is left to invoice` : 'What\'s next?'}</h2>
          <p className={`text-sm ${muted}`}>{s.invoiced > 0 ? `You've invoiced ${formatMoney(s.invoiced)} of ${formatMoney(e.subtotal)}, before sales tax.` : 'Bill it straight from here, all at once or in stages.  Or set up a project to track time and costs, and bill from there.'}</p>
          <div className="flex flex-wrap gap-2">
            <Button variant="primary" onClick={() => setOpen('invoice')}>{s.invoiced > 0 ? 'Create the next invoice' : 'Create an invoice'}</Button>
            {e.canChange && <Button onClick={() => setOpen('project')}>Set up a project</Button>}
            {e.canChange && <Button variant="ghost" onClick={() => answer.mutate('Waiting')}>Not accepted after all</Button>}
          </div>
        </section>
      )}
      {e.projectId && <SuccessNote>This became the project <Link className="font-semibold underline" to="/projects/$id" params={{ id: String(e.projectId) }}>{e.projectName}</Link>.  Track and bill the work there.</SuccessNote>}

      <article className="card space-y-5">
        <div className="flex flex-wrap justify-between gap-6 text-sm">
          <div><p className={muted}>Prepared for</p><p className="whitespace-pre-line">{e.billTo || s.customerName}</p></div>
          <dl className="grid h-fit grid-cols-[auto_auto] gap-x-4 text-right">
            <dt className={muted}>Date</dt><dd>{formatDate(s.date)}</dd>
            <dt className={muted}>Good through</dt><dd>{formatDate(s.expiresOn)}</dd>
            {e.poNumber && <><dt className={muted}>Their PO</dt><dd>{e.poNumber}</dd></>}
            <OwnFacts on="Invoice" value={e.own} />
            {e.answeredOn && s.status !== 'Declined' && <><dt className={muted}>Accepted</dt><dd>{formatDate(e.answeredOn)}</dd></>}
          </dl>
        </div>
        <div className="relative overflow-x-auto">
          <table className="w-full text-sm" aria-label="Lines">
            <thead className="border-b border-slate-200 text-left dark:border-slate-800"><tr><th className="py-2">Description</th><th className="px-3 text-right">Quantity</th><th className="px-3 text-right">Rate</th><th className="text-right">Amount</th>{e.invoices.length > 0 && <th className="pl-3 text-right">Invoiced</th>}</tr></thead>
            <tbody>{e.lines.map((l, i) => (
              <tr key={i} className="border-b border-slate-100 align-top tabular-nums dark:border-slate-800">
                <td className="py-2 whitespace-pre-line">{l.description}</td>
                <td className="px-3 py-2 text-right">{l.quantity.toLocaleString('en-US', { maximumFractionDigits: 4 })}</td>
                <td className="px-3 py-2 text-right">{formatRate(l.rate)}</td>
                <td className="py-2 text-right">{formatMoney(l.amount)}</td>
                {e.invoices.length > 0 && <td className="py-2 pl-3 text-right">{formatMoney(l.invoiced)}</td>}
              </tr>
            ))}</tbody>
          </table>
        </div>
        <dl className="ml-auto grid w-fit grid-cols-[auto_8rem] gap-x-4 gap-y-1 text-right text-sm tabular-nums">
          {e.tax !== 0 && <><dt>Subtotal</dt><dd>{formatMoney(e.subtotal)}</dd><dt>{e.taxName} ({e.taxPercent}%)</dt><dd>{formatMoney(e.tax)}</dd></>}
          <dt className="text-base font-semibold">Total</dt><dd className="text-base font-semibold">{formatMoney(s.total)}</dd>
        </dl>
        {e.message && <p className="text-sm whitespace-pre-line">{e.message}</p>}
      </article>

      {e.invoices.length > 0 && (
        <section className="card">
          <h2 className="mb-2 font-semibold">Invoices from this estimate</h2>
          <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">{e.invoices.map((i) => (
            <li key={i.id} className={`flex flex-wrap gap-3 py-1 ${i.isVoid ? 'opacity-60' : ''}`}><span>{formatDate(i.date)}</span><Link className="underline underline-offset-2" to="/invoices/$id" params={{ id: String(i.id) }}>Invoice {i.number}</Link>{i.isVoid && <span>Void</span>}<span className="ml-auto tabular-nums">{formatMoney(i.total)}</span></li>
          ))}</ul>
        </section>
      )}
      <EmailHistory kind="Estimate" id={s.id} />

      {open === 'pdf' && <PdfDialog title={`Estimate ${s.number}`} url={`/api/estimates/${s.id}/pdf?show=true`} download={`/api/estimates/${s.id}/pdf`} onClose={() => setOpen(null)} />}
      {open === 'email' && <EmailDialog kind="Estimate" id={s.id} onClose={() => setOpen(null)} onSent={(to) => { setOpen(null); setSentTo(to) }} />}
      {open === 'invoice' && <StageDialog e={e} onClose={() => setOpen(null)} onDraft={onDraft} />}
      {open === 'project' && <ProjectForm onClose={() => setOpen(null)} onSaved={(p) => void navigate({ to: '/projects/$id', params: { id: String(p.id) } })}
        start={{ customerId: s.customerId, fee: e.subtotal, rate: e.rate ?? null, budget: e.hours, create: (project) => unwrap(api.POST('/api/estimates/{id}/project', { ...path, body: { version: e.version, project } })) }} />}
    </>
  )
}

/** Asks how much to bill, then opens the invoice with its lines filled in. */
function StageDialog({ e, onClose, onDraft }: { e: EstimateInfo; onClose: () => void; onDraft: (d: SaleStart) => void }) {
  const [share, setShare] = useState<Share>({ part: 'all', value: '' })
  const started = e.summary.invoiced > 0
  const draft = useMutation({
    mutationFn: async () => unwrap(api.POST('/api/estimates/{id}/draft', { params: { path: { id: e.summary.id } }, body: shareInput(share) })),
    onSuccess: (d) => onDraft({ customerId: d.customerId, lines: d.lines, estimateId: d.estimateId, taxPercent: d.taxPercent, tax: d.tax, poNumber: d.poNumber, own: d.own }),
  })
  return (
    <Dialog title="How much do you want to bill?" onClose={onClose}>
      <form className="space-y-4" onSubmit={(ev) => { ev.preventDefault(); draft.mutate() }}>
        <ShareFields share={share} onChange={(next) => { setShare(next); draft.reset() }} what="estimate" total={e.subtotal} left={e.summary.left} started={started} tax />
        <p className="text-sm text-slate-600 dark:text-slate-400">You can check the invoice before you save it.  For the last one, choose "{started ? 'All that\'s left' : 'All of it'}" so the invoices add up to the estimate exactly.</p>
        <ErrorNote error={draft.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={draft.isPending}>Continue to invoice</Button></div>
      </form>
    </Dialog>
  )
}
