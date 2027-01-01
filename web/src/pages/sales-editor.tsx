import { useRef, useState } from 'react'
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useBlocker, useNavigate, useSearch } from '@tanstack/react-router'
import { Trash2 } from 'lucide-react'
import { api, unwrap, type Schemas } from '../api/client'
import { EmailDialog } from '../components/email'
import { OwnFieldInputs } from '../components/own-fields'
import { PageHeader, Tip } from '../components/help'
import { useClosedPeriod } from '../components/override'
import { InDeposit, PaidFields, usualPlace, type Paid } from '../components/paid'
import { PdfDialog } from '../components/pdf'
import { ProjectSelect, tagFor } from '../components/pickers'
import { EffectPreview } from '../components/preview'
import { TagSelect } from '../components/tags'
import { Button, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { addDays, formatDate, formatMoney, parseNumber, today } from '../format'
import { pageHelp } from '../help/pages'
import { projectsQuery, type Project } from '../projects'
import { formatTime } from '../time'
import { accountsQuery, companyQuery, customersQuery, servicesQuery, tagsQuery, termsQuery } from '../queries'
import { billToFor, docCalls, lateFee, saleQuery, docKinds, receiptCalls, saleCalls, everyText, previewPdf, usualIncome, type SaleStart, type DocKind, type Editable, type MailKind, type Repeat, type SalesInput } from '../sales'
import { CustomerForm } from './customers'

type Customer = Schemas['CustomerInfo']

/** A new invoice, started as a late fee when the address says which invoice is late. */
export function InvoiceNew() {
  const { fee, amount } = useSearch({ from: '/invoices/new' })
  const late = useQuery({ ...saleQuery('Invoice', fee ?? 0), enabled: !!fee })
  const accounts = useQuery({ ...accountsQuery, enabled: !!fee })
  if (!fee || !amount) return <SaleEditor key="Invoice" kind="Invoice" />
  if (!late.data || !accounts.data) return <><ErrorNote error={late.error ?? accounts.error} />{!late.error && !accounts.error && <Loading />}</>
  return <SaleEditor key={`fee ${fee}`} kind="Invoice" start={lateFee(late.data, amount, accounts.data)} />
}

/** Loads everything the form starts from, so it never opens half filled in. */
export function SaleEditor({ kind, id, start, onBack, onSaved }: { kind: DocKind; id?: number; start?: SaleStart; onBack?: () => void; onSaved?: () => void }) {
  const customers = useQuery(customersQuery)
  const company = useQuery(companyQuery)
  const accounts = useQuery(accountsQuery)
  const services = useQuery(servicesQuery)
  const terms = useQuery(termsQuery)
  const projects = useQuery(projectsQuery)
  const sale = useQuery({ queryKey: ['editing', kind, id], queryFn: () => docCalls[kind].get(id!), enabled: id !== undefined })
  const error = customers.error ?? company.error ?? accounts.error ?? services.error ?? terms.error ?? projects.error ?? sale.error
  if (error) return <ErrorNote error={error} />
  if (!customers.data || !company.data || !accounts.data || !services.data || !terms.data || !projects.data || (id !== undefined && !sale.data)) return <Loading />
  return <Form key={id ?? 'new'} kind={sale.data?.receipt ? 'SalesReceipt' : kind} sale={sale.data} customers={customers.data} company={company.data} accounts={accounts.data} services={services.data} terms={terms.data} projects={projects.data} start={start} onBack={onBack} onSaved={onSaved} />
}

interface Line { key: number; serviceId: number; description: string; quantity: string; rate: string; accountId: number; taxable: boolean; projectId: number; tagId: number; isFee: boolean; timeIds: number[]; costIds: number[]; estimateLine: number | null }
const noWork = { projectId: 0, isFee: false, timeIds: [] as number[], costIds: [] as number[], estimateLine: null as number | null }
let lineKey = 0
const toLine = (l: Schemas['SalesLineInput']): Line => ({
  key: ++lineKey, serviceId: l.serviceId ?? 0, description: l.description, quantity: String(l.quantity), rate: String(l.rate), accountId: l.accountId, taxable: l.taxable, projectId: l.projectId ?? 0,
  isFee: l.isFee, timeIds: l.timeIds ?? [], costIds: l.costIds ?? [], estimateLine: l.estimateLine ?? null, tagId: l.tagId ?? 0,
})

const monthName = (iso: string) => new Date(`${iso}T12:00:00`).toLocaleDateString('en-US', { month: 'long', year: 'numeric' })

function Form({ kind, sale, customers, company, accounts, services, terms, projects, start, onBack, onSaved }: {
  kind: DocKind; sale?: Editable; customers: Customer[]; company: Schemas['CompanyInfo']; accounts: Schemas['AccountInfo'][]
  services: Schemas['ServiceInfo'][]; terms: Schemas['TermInfo'][]; projects: Project[]; start?: SaleStart; onBack?: () => void; onSaved?: () => void
}) {
  const k = docKinds[kind]
  const recurring = kind === 'Recurring'
  const receipt = kind === 'SalesReceipt'
  const invoice = kind === 'Invoice' || recurring || receipt
  const estimate = kind === 'Estimate'
  const client = useQueryClient()
  const navigate = useNavigate()
  const closed = useClosedPeriod()
  const next = useQuery({ queryKey: ['next-number', kind], queryFn: () => docCalls[kind].next(), enabled: !sale && !recurring })

  const unbilled = useQuery({ queryKey: ['unbilled'], queryFn: () => unwrap(api.GET('/api/unbilled')), enabled: kind === 'Invoice' && !start })

  const income = accounts.filter((a) => a.type === 'Income' || a.type === 'OtherIncome')
  const usualAccount = usualIncome(accounts)
  const blank = (): Line => ({ key: ++lineKey, serviceId: 0, description: '', quantity: '1', rate: '', accountId: usualAccount, taxable: false, tagId: 0, ...noWork })

  const starter = start && customers.find((c) => c.id === start.customerId)
  const [form, setForm] = useState(() => sale
    ? { customerId: sale.customerId, number: sale.number, date: sale.date, dueDate: sale.dueDate, termName: sale.termName, billTo: sale.billTo, message: sale.message, tax: String(sale.taxPercent), poNumber: sale.poNumber, payLink: sale.payLink, own: sale.own }
    : { customerId: starter?.id ?? 0, number: start?.name ?? '', date: start?.date ?? today(), dueDate: start?.dueDate ?? addDays(today(), estimate ? 30 : terms.find((t) => t.name === starter?.termName)?.dueDays ?? 0), termName: start?.termName ?? starter?.termName ?? '', billTo: starter ? billToFor(starter) : '', message: invoice ? company.invoiceMessage : '', poNumber: start?.poNumber ?? '', own: start?.own ?? {}, payLink: null as string | null, tax: String(start?.taxPercent ?? company.salesTaxPercent) })
  const [lines, setLines] = useState<Line[]>(() => sale ?? start
    ? (sale ?? start)!.lines.map(toLine)
    : [blank()])
  const [showTime, setShowTime] = useState(sale?.showTime ?? start?.showTime ?? false)
  const [estimateId, setEstimateId] = useState(sale?.estimateId ?? start?.estimateId ?? null)
  const [added, setAdded] = useState<Record<string, number>>({})
  const [repeat, setRepeat] = useState<Repeat>(sale?.repeat ?? { every: 'Month', lastDate: null, isActive: true })
  const [paid, setPaid] = useState<Paid>(() => sale?.receipt ?? { method: 'Check', reference: '', accountId: usualPlace(accounts, 'Check') })
  const payment = { method: paid.method, reference: paid.reference, accountId: paid.accountId }
  const inDeposit = sale?.receipt?.depositId ?? null
  const [version] = useState(sale?.version ?? 0)
  const [showTax, setShowTax] = useState(form.tax !== '0' || lines.some((l) => l.taxable))
  const dirty = useRef(!!start)
  const [adding, setAdding] = useState(false)
  const [addressOpen, setAddressOpen] = useState(false)
  const [poOpen, setPoOpen] = useState(form.poNumber !== '')
  const [openLines, setOpenLines] = useState<number[]>([])
  const [emailing, setEmailing] = useState<number | null>(null)
  useBlocker({ shouldBlockFn: () => dirty.current && !window.confirm(`Leave without saving this ${k.name}?`), enableBeforeUnload: () => dirty.current })

  // Lines nobody has filled in are ignored.
  const used = lines.filter((l) => l.serviceId || l.description.trim() || l.rate.trim())
  const amounts = used.map((l) => ({ quantity: parseNumber(l.quantity), rate: parseNumber(l.rate), taxable: showTax && l.taxable }))
  const taxPercent = showTax ? parseNumber(form.tax) : 0
  const readable = !Number.isNaN(taxPercent) && amounts.every((a) => !Number.isNaN(a.quantity) && !Number.isNaN(a.rate))
  // Tax may have been set to make several invoices add up to an estimate.  That holds until an amount changes.
  const taxedOn = JSON.stringify([amounts, taxPercent])
  const [firstTaxedOn] = useState(taxedOn)
  const tax = taxedOn === firstTaxedOn ? start?.tax ?? sale?.tax ?? null : null
  // The server does the arithmetic, so what you see is exactly what will be saved.
  const totals = useQuery({
    queryKey: ['sales-totals', amounts, taxPercent, tax], enabled: readable && used.length > 0, placeholderData: keepPreviousData, staleTime: Infinity, gcTime: 60_000,
    queryFn: () => unwrap(api.POST('/api/sales/totals', { body: { lines: amounts, taxPercent, tax } })),
  })
  const shown = readable && used.length > 0 ? totals.data : undefined
  const amountOf = (key: number) => { const at = used.findIndex((l) => l.key === key); return at < 0 || shown?.amounts.length !== used.length ? '' : formatMoney(shown.amounts[at]) }

  const body = (overrideReason: string | null): SalesInput => ({
    ...form, tax, taxPercent, version, overrideReason, estimateId, showTime: showTime && lines.some((l) => l.timeIds.length > 0), dueDate: (invoice && !receipt) || estimate ? form.dueDate : form.date, termName: invoice && !receipt ? form.termName : '',
    lines: used.map((l, i) => ({ serviceId: l.serviceId || null, description: l.description, accountId: l.accountId, projectId: l.projectId || null, tagId: l.tagId || null, isFee: l.isFee, timeIds: l.timeIds, costIds: l.costIds, estimateLine: l.estimateLine, ...amounts[i] })),
  })
  const check = () => {
    if (!form.customerId) throw new Error('Choose a customer.')
    if (used.length === 0) throw new Error('Add at least one line, with a description and a rate.')
    if (!readable) throw new Error('A quantity, rate, or tax rate is blank or isn\'t a number.  Use digits, such as 1.5 or 185.00.')
  }
  const preview = useMutation({ mutationFn: async () => { check(); return receipt ? receiptCalls.preview(body(null), payment) : saleCalls[kind as 'Invoice' | 'CreditMemo'].preview(body(null)) } })
  const pdf = useMutation({ mutationFn: async () => { check(); return receipt ? receiptCalls.pdf(body(null), payment) : previewPdf[kind as MailKind](body(null), sale?.id) } })
  const show = (id: number) => void navigate({ to: k.view, params: { id: String(id) } })
  const save = useMutation({
    mutationFn: async (thenEmail: boolean) => {
      check()
      let saved: Editable | undefined
      await closed.run(
        async (reason) => { saved = sale ? await docCalls[kind].update(sale.id, body(reason), repeat, payment) : await docCalls[kind].create(body(reason), repeat, payment) },
        () => {
          dirty.current = false
          onSaved?.()
          void client.invalidateQueries()
          if (thenEmail) setEmailing(saved!.id); else show(saved!.id)
        },
      )
    },
  })

  const addExtra = useMutation({
    mutationFn: (x: Schemas['UnbilledExtra']) => unwrap(api.POST('/api/unbilled/draft', { body: { customerId: form.customerId, detail: 'Service', timeIds: [], costIds: [], fees: [], extras: [{ projectId: x.projectId, month: x.month }] } })),
    onSuccess: (more, x) => { const extra = more.map(toLine); touched(); setLines([...lines, ...extra]); if (extra[0]) setAdded({ ...added, [`${x.projectId} ${x.month}`]: extra[0].key }) },
  })
  // Any change makes an earlier preview or error out of date.
  const touched = () => { dirty.current = true; preview.reset(); pdf.reset(); save.reset() }
  const change = (patch: Partial<typeof form>) => { touched(); setForm({ ...form, ...patch }) }
  const changeLine = (key: number, patch: Partial<Line>) => { touched(); setLines(lines.map((l) => (l.key === key ? { ...l, ...patch } : l))) }
  const dueFrom = (date: string, termName: string) => { const t = terms.find((x) => x.name === termName); return t && date ? addDays(date, t.dueDays) : form.dueDate }

  const pickCustomer = (c: Customer | undefined) => {
    setEstimateId(null)
    if (!c) { change({ customerId: 0 }); setLines(lines.map((l) => ({ ...l, ...noWork }))); return }
    const termName = c.termName ?? ''
    setLines(lines.map((l) => ({ ...l, ...noWork })))
    change({ customerId: c.id, billTo: billToFor(c), termName, dueDate: termName && !estimate ? dueFrom(form.date, termName) : form.dueDate })
  }
  const pickService = (key: number, id: number) => {
    const s = services.find((x) => x.id === id)
    if (!s) { changeLine(key, { serviceId: 0 }); return }
    changeLine(key, { serviceId: id, description: s.description || s.name, rate: String(s.rate), accountId: s.incomeAccountId, taxable: s.taxable })
    if (s.taxable && company.salesTaxPercent > 0) setShowTax(true)
  }

  const hasWork = (l: Line) => l.timeIds.length + l.costIds.length > 0
  const isFixed = (projectId: number) => (kind === 'Invoice' || receipt) && projects.some((p) => p.id === projectId && p.billing === 'Fixed')
  const mine = unbilled.data?.find((w) => w.customerId === form.customerId)
  const waiting = !sale && mine
  // Hours past a retainer's limit, once the month is over, belong on its next invoice.
  const extras = sale && mine ? mine.extras.filter((x) => x.isOver && !lines.some((l) => l.key === added[`${x.projectId} ${x.month}`])) : []
  const tags = useQuery(tagsQuery)
  const hasProjects = projects.some((p) => p.customerId === form.customerId)
  const toLabel = estimate ? 'Prepared for' : receipt ? 'Received from' : invoice ? 'Bill to' : 'Credit to'
  const quiet = 'text-slate-600 dark:text-slate-400'
  /** A line's less used choices, in a few words. */
  const optionsOf = (l: Line) => [
    `Counts as ${accounts.find((a) => a.id === l.accountId)?.name ?? 'nothing yet'}`,
    hasProjects && !estimate && (l.projectId ? `for ${projects.find((p) => p.id === l.projectId)?.name}` : 'for no project'),
    l.tagId > 0 && `tagged ${tags.data?.find((t) => t.id === l.tagId)?.name ?? ''}`,
    showTax && (l.taxable ? 'with sales tax' : 'without sales tax'),
  ].filter(Boolean).join(', ') + '.'
  const locked = !receipt && (sale?.applied.length ?? 0) > 0
  const customerChoices = customers.filter((c) => c.isActive || c.id === sale?.customerId)

  return (
    <>
      <PageHeader title={sale ? `Edit ${k.name} ${sale.number}` : `New ${k.name}`} help={recurring ? pageHelp.recurring : estimate ? pageHelp.estimates : receipt ? pageHelp.salesReceipts : invoice ? pageHelp.invoices : pageHelp.creditMemos}
        plain={recurring ? 'What to bill, who to, and how often.' : receipt ? 'Work that was paid for on the spot.' : estimate ? 'What you\'re offering, and for how much.' : invoice ? 'Who to bill, and for what.' : 'Who gets the credit, and why.'} />
      {waiting && waiting.total > 0 && <SuccessNote>{waiting.customerName} has {formatMoney(waiting.total)} of work waiting to be billed.{' '}<Link className="font-semibold underline" to="/unbilled" search={{ customer: waiting.customerId }}>Bill it instead</Link></SuccessNote>}
      {extras.map((x) => <SuccessNote key={`${x.projectId} ${x.month}`}>{x.projectName} went {formatTime(x.extraMinutes)} past its included hours in {monthName(x.month)}, worth {formatMoney(x.amount)}.{' '}<button type="button" className="font-semibold underline" disabled={addExtra.isPending} onClick={() => addExtra.mutate(x)}>Add it to this invoice</button></SuccessNote>)}
      <ErrorNote error={addExtra.error} />
      {inDeposit !== null && <InDeposit id={inDeposit} what="receipt's payment" />}
      <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate(false) }}>
        <section className="card grid gap-4 sm:grid-cols-2" aria-label="Details">
          <Field label="Customer" hint={locked ? "Can't change while payments or credits are applied." : undefined}>
            {(id) => (
              <div className="flex gap-2">
                <select id={id} className="input min-w-0" required disabled={locked} value={form.customerId || ''} onChange={(e) => pickCustomer(customers.find((c) => c.id === Number(e.target.value)))}>
                  <option value="">{customers.length === 0 ? 'Add your first customer' : 'Choose a customer'}</option>
                  {customerChoices.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
                </select>
                {!locked && <Button aria-label="Add a customer" onClick={() => setAdding(true)}>Add</Button>}
              </div>
            )}
          </Field>
          <Field label={recurring ? 'Name' : 'Number'} hint={recurring ? 'Only you see this, such as "Globex support."' : sale ? undefined : 'Leave blank to use the next number.'}>
            {(id) => <input id={id} className="input" maxLength={recurring ? 100 : 40} required={!!sale || recurring} placeholder={next.data?.number} value={form.number} onChange={(e) => change({ number: e.target.value })} />}
          </Field>
          <Field label={recurring ? 'First invoice date' : receipt ? 'Date paid' : invoice ? 'Invoice date' : 'Date'}>
            {(id) => <input id={id} className="input" type="date" required disabled={inDeposit !== null} value={form.date} onChange={(e) => change({ date: e.target.value, dueDate: estimate ? (e.target.value ? addDays(e.target.value, 30) : form.dueDate) : dueFrom(e.target.value, form.termName) })} />}
          </Field>
          {receipt && <PaidFields value={paid} onChange={(patch) => { touched(); setPaid({ ...paid, ...patch }) }} accounts={accounts} inDeposit={inDeposit !== null} />}
          {invoice && !receipt && <div className="grid grid-cols-2 gap-3">
            <Field label="Payment terms">
              {(id) => (
                <select id={id} className="input" value={form.termName} onChange={(e) => change({ termName: e.target.value, dueDate: dueFrom(form.date, e.target.value) })}>
                  <option value="">Custom</option>
                  {form.termName && !terms.some((t) => t.name === form.termName) && <option>{form.termName}</option>}
                  {terms.map((t) => <option key={t.id}>{t.name}</option>)}
                </select>
              )}
            </Field>
            <Field label={recurring ? 'First one is due' : 'Due date'}>{(id) => <input id={id} className="input" type="date" required min={form.date} value={form.dueDate} onChange={(e) => change({ dueDate: e.target.value, termName: '' })} />}</Field>
          </div>}
          {estimate && <Field label="Good through" hint="The last day you'll honor this price.">{(id) => <input id={id} className="input" type="date" required min={form.date} value={form.dueDate} onChange={(e) => change({ dueDate: e.target.value })} />}</Field>}
          {kind !== 'CreditMemo' && (poOpen
            ? <Field label="Purchase order number" hint="Your customer's own number, printed so their office can match it up.">{(id) => <input id={id} className="input" maxLength={60} value={form.poNumber} onChange={(e) => change({ poNumber: e.target.value })} />}</Field>
            : <p className="self-center text-sm"><button type="button" className="font-medium underline underline-offset-2" onClick={() => setPoOpen(true)}>Add a purchase order number</button></p>)}
          <OwnFieldInputs on="Invoice" value={form.own} onChange={(own) => change({ own })} />
          <div className="sm:col-span-2">
            {addressOpen
              ? <Field label={toLabel} hint="Filled in from the customer.  Changes here affect only this document.">
                  {(id) => <textarea id={id} className="input" rows={4} autoFocus value={form.billTo} onChange={(e) => change({ billTo: e.target.value })} />}
                </Field>
              : <p className="text-sm"><span className={quiet}>{toLabel}:</span> {form.billTo.trim().split(/\n+/).join(', ') || 'no address yet'}{' '}<button type="button" className="font-medium underline underline-offset-2" aria-label="Change address" onClick={() => setAddressOpen(true)}>Change</button></p>}
          </div>
        </section>

        {recurring && <Schedule first={form.date} repeat={repeat} isNew={!sale} onChange={(patch) => { touched(); setRepeat({ ...repeat, ...patch }) }} />}

        <section className="card space-y-4" aria-label="Lines">
          <h2 className="font-semibold">{estimate ? 'What you\'re offering' : receipt ? 'What they paid for' : invoice ? 'What you\'re billing for' : 'What the credit is for'}
            {kind !== 'CreditMemo' && <Tip>For a discount, add a line with a quantity of -1 and the discount as the rate.</Tip>}</h2>
          {recurring && <p className="text-sm text-slate-600 dark:text-slate-400">Type <code>{'{Month}'}</code>, <code>{'{LastMonth}'}</code>, <code>{'{Quarter}'}</code>, or <code>{'{Year}'}</code> in a description, and each invoice fills in its own.</p>}
          {lines.map((l, i) => (
            <fieldset key={l.key} className="space-y-2 border-b border-slate-200 pb-4 dark:border-slate-800">
              <legend className="sr-only">Line {i + 1}</legend>
              <div className="grid grid-cols-2 gap-2 sm:grid-cols-[1fr_6rem_7rem_8rem_2.5rem] sm:items-end">
                <label className="col-span-2 text-xs font-medium sm:col-span-1">Service
                  <select className="input mt-1" value={l.serviceId} onChange={(e) => pickService(l.key, Number(e.target.value))}>
                    <option value={0}>None: type it in</option>
                    {services.filter((s) => s.isActive || s.id === l.serviceId).map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
                  </select>
                </label>
                <label className="text-xs font-medium">Quantity<input className="input mt-1 text-right" inputMode="decimal" value={l.quantity} onChange={(e) => changeLine(l.key, { quantity: e.target.value })} /></label>
                <label className="text-xs font-medium">Rate<input className="input mt-1 text-right" inputMode="decimal" value={l.rate} onChange={(e) => changeLine(l.key, { rate: e.target.value })} /></label>
                <div className="text-right text-xs font-medium">Amount<div className={`mt-1 py-2 text-sm tabular-nums ${totals.isPlaceholderData ? 'opacity-50' : ''}`}>{amountOf(l.key) || '—'}</div></div>
                <Button variant="ghost" className="justify-self-end" aria-label={`Remove line ${i + 1}`} disabled={lines.length === 1} onClick={() => { touched(); setLines(lines.filter((x) => x.key !== l.key)) }}><Trash2 size={15} /></Button>
              </div>
              <label className="block text-xs font-medium">Description<textarea className="input mt-1" rows={2} value={l.description} onChange={(e) => changeLine(l.key, { description: e.target.value })} /></label>
              {!openLines.includes(l.key)
                ? <p className="text-xs text-slate-600 dark:text-slate-400">{optionsOf(l)}{' '}<button type="button" className="font-medium underline underline-offset-2" aria-label={`Change options for line ${i + 1}`} onClick={() => setOpenLines([...openLines, l.key])}>Change</button></p>
                : <div className="grid gap-2 sm:grid-cols-3 sm:items-end">
                  <label className="block text-xs font-medium">Counts as
                    <select className="input mt-1" value={l.accountId} onChange={(e) => changeLine(l.key, { accountId: Number(e.target.value) })}>
                      {income.filter((a) => a.isActive || a.id === l.accountId).map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}
                    </select>
                  </label>
                  {hasProjects && !estimate && <label className="block text-xs font-medium">Project (optional)<ProjectSelect className="input mt-1" disabled={hasWork(l)} projects={projects} customerId={form.customerId} value={l.projectId} onChange={(projectId) => changeLine(l.key, { projectId, tagId: tagFor(projects, projectId, l.tagId), isFee: isFixed(projectId) })} /></label>}
                  {!estimate && <TagSelect className="block text-xs font-medium" value={l.tagId} onChange={(tagId) => changeLine(l.key, { tagId })} />}
                  {showTax && <label className="flex items-center gap-2 py-2 text-sm"><input type="checkbox" checked={l.taxable} onChange={(e) => changeLine(l.key, { taxable: e.target.checked })} /> Charge sales tax</label>}
                </div>}
              {l.estimateLine !== null && <p className="text-xs text-slate-600 dark:text-slate-400">Part of the estimate.  To charge for something extra, add a separate line.</p>}
              {isFixed(l.projectId) && !hasWork(l) && <label className="flex items-center gap-2 text-xs text-slate-600 dark:text-slate-400"><input type="checkbox" checked={l.isFee} onChange={(e) => changeLine(l.key, { isFee: e.target.checked })} /> Part of this project's fixed fee<Tip>Untick this for extra work outside the agreed price.</Tip></label>}
              {hasWork(l) && <p className="text-xs text-slate-600 dark:text-slate-400">{`Bills for ${[l.timeIds.length && `${l.timeIds.length} time ${l.timeIds.length === 1 ? 'entry' : 'entries'}`, l.costIds.length && `${l.costIds.length} ${l.costIds.length === 1 ? 'cost' : 'costs'}`].filter(Boolean).join(' and ')}.`}  Remove this line to put it back under Unbilled work.</p>}
            </fieldset>
          ))}
          <div className="flex flex-wrap items-start justify-between gap-4">
            <div className="flex gap-2">
              <Button onClick={() => { touched(); setLines([...lines, blank()]) }}>Add line</Button>
              {!showTax && <Button variant="ghost" onClick={() => setShowTax(true)}>Add sales tax</Button>}
            </div>
            <dl className="ml-auto grid grid-cols-[auto_8rem] items-center gap-x-4 gap-y-1 text-right text-sm" aria-live="polite">
              {showTax && <>
                <dt>Subtotal</dt><dd className="tabular-nums">{shown ? formatMoney(shown.subtotal) : '—'}</dd>
                <dt className="flex items-center justify-end gap-2"><label htmlFor="tax-rate">{company.salesTaxName} %</label><input id="tax-rate" className="input w-20 text-right" inputMode="decimal" value={form.tax} onChange={(e) => change({ tax: e.target.value })} /></dt>
                <dd className="tabular-nums">{shown ? formatMoney(shown.tax) : '—'}</dd>
              </>}
              <dt className="text-base font-semibold">Total</dt><dd className="text-base font-semibold tabular-nums">{shown ? formatMoney(shown.total) : '—'}</dd>
            </dl>
          </div>
          {!readable && used.length > 0 && <p className="text-right text-sm text-amber-700 dark:text-amber-400">A number is missing or can't be read.</p>}
          <ErrorNote error={readable ? totals.error : null} />
        </section>

        <section className="card space-y-3">
          {lines.some((l) => l.timeIds.length > 0) && <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={showTime} onChange={(e) => { touched(); setShowTime(e.target.checked) }} /> Add a page listing the time to the PDF</label>}
          {invoice && !receipt && (company.payLink || form.payLink) && <PayLinkField usual={company.payLink} value={form.payLink} onChange={(payLink) => change({ payLink })} />}
          <Field label="Message to the customer" hint={estimate ? 'Printed at the bottom, such as what\'s included and what isn\'t.' : 'Printed at the bottom.  You can set a usual message in Settings.'}>
            {(id) => <textarea id={id} className="input" rows={3} value={form.message} onChange={(e) => change({ message: e.target.value })} />}
          </Field>
        </section>

        {preview.data && <EffectPreview lines={preview.data} note={receipt ? "You've been paid, so this counts as income right away on both kinds of reports." : invoice
          ? "On cash-basis reports, this income doesn't count until you're paid."
          : "On cash-basis reports, a credit changes your income only once it's applied to an invoice."} />}
        <ErrorNote error={preview.error ?? pdf.error ?? save.error} />
        <div className="flex flex-wrap justify-end gap-2">
          {estimate || recurring ? <p className="mr-auto self-center text-sm text-slate-600 dark:text-slate-400">{recurring ? 'Each invoice waits for you to check.  None is ever emailed by itself.' : 'Saving an estimate never changes your books.'}</p>
            : <Button className="mr-auto" onClick={() => preview.mutate()} disabled={preview.isPending}>What will this do?</Button>}
          {onBack && <Button onClick={() => { if (window.confirm('Go back and lose any changes made here?')) { dirty.current = false; onBack() } }}>Back</Button>}
          {!onBack && <Button onClick={() => void navigate(sale ? { to: k.view, params: { id: String(sale.id) } } : { to: k.list })}>Cancel</Button>}
          {!recurring && <Button onClick={() => pdf.mutate()} disabled={pdf.isPending}>Preview PDF</Button>}
          {!recurring && <Button onClick={(e) => { if (e.currentTarget.form!.reportValidity()) save.mutate(true) }} disabled={save.isPending}>Save and email</Button>}
          <Button type="submit" variant="primary" disabled={save.isPending}>Save {k.name}</Button>
        </div>
      </form>
      {closed.dialog}
      {adding && <CustomerForm customer={null} onClose={() => setAdding(false)} onSaved={pickCustomer} />}
      {pdf.data && <PdfDialog title={`Preview of the ${k.name}`} url={pdf.data.url} note="Nothing is saved yet." onClose={() => pdf.reset()}><Button variant="primary" onClick={() => pdf.reset()}>Keep editing</Button></PdfDialog>}
      {emailing !== null && <EmailDialog kind={receipt ? 'Invoice' : kind as MailKind} id={emailing} onClose={() => show(emailing)} onSent={() => show(emailing)} />}
    </>
  )
}

/** Which link to pay online this invoice shows. */
function PayLinkField({ usual, value, onChange }: { usual: string; value: string | null; onChange: (value: string | null) => void }) {
  const [own, setOwn] = useState(!!value)
  return (
    <div className="grid gap-3 sm:grid-cols-2">
      <Field label="Link to pay online" hint="Card companies take a share, so you may want none on a large invoice.">{(id) => (
        <select id={id} className="input" value={own ? 'own' : value === null ? 'usual' : 'none'} onChange={(e) => { setOwn(e.target.value === 'own'); onChange(e.target.value === 'usual' ? null : '') }}>
          <option value="usual">{usual ? 'The one in Settings' : 'None set up in Settings'}</option>
          <option value="own">One just for this invoice</option>
          <option value="none">None</option>
        </select>
      )}</Field>
      {own && <Field label="This invoice's link">{(id) => <input id={id} className="input" type="url" required maxLength={500} placeholder="https://" value={value ?? ''} onChange={(e) => onChange(e.target.value)} />}</Field>}
    </div>
  )
}

/** How often to repeat, with the real dates spelled out. */
function Schedule({ first, repeat, isNew, onChange }: { first: string; repeat: Repeat; isNew: boolean; onChange: (patch: Partial<Repeat>) => void }) {
  const dates = useQuery({
    queryKey: ['schedule', first, repeat.every, repeat.lastDate], enabled: first !== '', placeholderData: keepPreviousData, staleTime: Infinity,
    queryFn: () => unwrap(api.GET('/api/recurring/dates', { params: { query: { first, every: repeat.every, last: repeat.lastDate ?? undefined } } })),
  })
  const passed = first !== '' && first <= today()
  return (
    <section className="card space-y-3" aria-label="Schedule">
      <h2 className="font-semibold">How often?</h2>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Repeat">{(id) => <select id={id} className="input" value={repeat.every} onChange={(e) => onChange({ every: e.target.value as Repeat['every'] })}>{(Object.keys(everyText) as Repeat['every'][]).map((x) => <option key={x} value={x}>{everyText[x]}</option>)}</select>}</Field>
        <Field label="Last date (optional)" hint="Leave blank to keep going until you stop it.">{(id) => <input id={id} className="input" type="date" min={first} value={repeat.lastDate ?? ''} onChange={(e) => onChange({ lastDate: e.target.value || null })} />}</Field>
      </div>
      {!!dates.data?.length && <p className="text-sm">Invoices on {dates.data.map(formatDate).join('; ')}{dates.data.length === 4 && ', and so on'}.</p>}
      {isNew && passed && <p className="text-sm text-amber-700 dark:text-amber-400">The first date has {first === today() ? 'come' : 'passed'}, so {first === today() ? 'its invoice is' : 'any invoices up to today are'} made as soon as you save.</p>}
      <ErrorNote error={dates.error} />
    </section>
  )
}
