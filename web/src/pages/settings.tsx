import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, sendFile, unwrap, type Schemas } from '../api/client'
import { PageHeader, Tip } from '../components/help'
import { linkButton } from '../components/styles'
import { Button, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { Users } from '../components/users'
import { formatDate, formatDateTime, parseRate, today } from '../format'
import { pageHelp } from '../help/pages'
import { usePreference } from '../preferences'
import { OwnFieldSettings } from '../components/own-fields'
import { KindChoice } from '../components/kind'
import { TagSettings } from '../components/tags'
import { companyQuery, emailQuery, sessionQuery, termsQuery, updatesQuery } from '../queries'

export function Settings() {
  const session = useQuery(sessionQuery).data
  const isPractice = session?.isPractice
  const company = useQuery(companyQuery)
  const [tips, setTips] = usePreference('tips', 'on')
  return (
    <>
      <PageHeader title="Settings" plain="Your company, your books, and your sign-in." help={pageHelp.settings} />
      <ErrorNote error={company.error} />
      {company.data ? <>
        <CompanyForm company={company.data} />
        <Kind company={company.data} />
        <Invoicing company={company.data} />
        <section className="card flex flex-wrap items-center justify-between gap-3">
          <div>
            <h2 className="font-semibold">Look of your invoices</h2>
            <p className="text-sm text-slate-600 dark:text-slate-400">Layout, color, and whether hours and rates show.  See it before you save.</p>
          </div>
          <Link to="/settings/look"><Button>Change the look</Button></Link>
        </section>
        {!isPractice && <EmailCard />}
        <Logo hasLogo={company.data.hasLogo} />
        <ClosingDate closingDate={company.data.closingDate} />
      </> : <Loading />}
      <Terms />
      <TagSettings />
      <OwnFieldSettings />
      {!isPractice && <Password />}
      {session?.isOwner && <Users />}
      {!isPractice && <Updates version={session?.version ?? ''} onMac={session?.onMac ?? false} />}
      <section className="card">
        <h2 className="mb-2 font-semibold">Help</h2>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={tips === 'on'} onChange={(e) => setTips(e.target.checked ? 'on' : 'off')} /> Show tips beside fields and headings
        </label>
      </section>
    </>
  )
}

function Updates({ version, onMac }: { version: string; onMac: boolean }) {
  const client = useQueryClient()
  const updates = useQuery(updatesQuery)
  const done = (data: Schemas['UpdateInfo']) => client.setQueryData(updatesQuery.queryKey, data)
  const choose = useMutation({ mutationFn: (isOn: boolean) => unwrap(api.PUT('/api/updates', { body: { isOn } })), onSuccess: done })
  const check = useMutation({ mutationFn: () => unwrap(api.POST('/api/updates/check')), onSuccess: done })
  const u = updates.data
  return (
    <section id="updates" className="card space-y-3 text-sm">
      <h2 className="text-base font-semibold">Version and updates</h2>
      <p>You have version <b>{version}</b>.{u?.isOn && !u.newer && u.checkedAt && <> That's the latest, as of {formatDateTime(u.checkedAt)}.</>}</p>
      {u?.newer && <div className="space-y-2 rounded-md bg-emerald-50 px-4 py-3 dark:bg-emerald-950/40">
        <p className="font-semibold">Version {u.newer} is ready</p>
        {u.notes.length > 0 && <ul className="list-disc space-y-1 pl-5">{u.notes.map((n) => <li key={n}>{n}</li>)}</ul>}
        <a className="underline underline-offset-2" href="https://github.com/sregan1/Smart-Ledger/releases" target="_blank" rel="noreferrer">See every version</a>
      </div>}
      <p>{onMac ? 'To update or reinstall, get the latest version, drag Smart Ledger into Applications in place of the old one, and open it.' : 'To update or reinstall, get the installer, open it, and approve the Windows prompt.  It replaces the program and nothing else, then opens Smart Ledger again.'}  Your books, attached files, settings, and backups stay where they are.  If a new version changes how your books are stored, they're backed up first.</p>
      <div className="flex flex-wrap gap-2"><a className={linkButton} href={`https://github.com/sregan1/Smart-Ledger/releases/latest${onMac ? '' : '/download/SmartLedger-Setup.exe'}`}>{onMac ? 'Get the latest for Mac' : 'Get the latest installer'}</a>
        <Button disabled={check.isPending} onClick={() => check.mutate()}>{check.isPending ? 'Checking…' : 'Check now'}</Button></div>
      <ErrorNote error={updates.error ?? choose.error ?? check.error} />
      {u && <label className="flex items-start gap-2"><input type="checkbox" className="mt-0.5" checked={u.isOn} disabled={choose.isPending} onChange={(e) => choose.mutate(e.target.checked)} /><span>Look for a newer version once a day<span className="block text-slate-600 dark:text-slate-400">This asks GitHub for the latest version number.  It sends nothing about you or your books, and nothing is installed by itself.</span></span></label>}
    </section>
  )
}

function CompanyForm({ company }: { company: Schemas['CompanyInfo'] }) {
  const client = useQueryClient()
  const [form, setForm] = useState<Schemas['CompanyUpdate']>({
    name: company.name, address: company.address, email: company.email, phone: company.phone, website: company.website, cashBasis: company.cashBasis,
  })
  const save = useMutation({
    mutationFn: () => unwrap(api.PUT('/api/company', { body: form })),
    onSuccess: async () => { await client.invalidateQueries(companyQuery); await client.invalidateQueries(sessionQuery) },
  })
  const text = (key: 'name' | 'email' | 'phone' | 'website', label: string, type = 'text') => (
    <Field label={label}>{(id) => <input id={id} className="input" type={type} required={key === 'name'} value={form[key]} onChange={(e) => { setForm({ ...form, [key]: e.target.value }); save.reset() }} />}</Field>
  )
  return (
    <form className="card space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
      <h2 className="font-semibold">Company</h2>
      <div className="grid gap-3 sm:grid-cols-2">{text('name', 'Company name')}{text('email', 'Email', 'email')}{text('phone', 'Phone', 'tel')}{text('website', 'Website')}</div>
      <Field label="Address">{(id) => <textarea id={id} className="input" rows={3} value={form.address} onChange={(e) => { setForm({ ...form, address: e.target.value }); save.reset() }} />}</Field>
      <fieldset className="text-sm">
        <legend className="font-medium">How reports count income by default <Tip>Every financial report will let you switch between the two.</Tip></legend>
        <label className="mr-5 inline-flex gap-2"><input type="radio" name="basis" checked={form.cashBasis} onChange={() => setForm({ ...form, cashBasis: true })} /> Cash: when you're paid</label>
        <label className="inline-flex gap-2"><input type="radio" name="basis" checked={!form.cashBasis} onChange={() => setForm({ ...form, cashBasis: false })} /> Accrual: when you bill</label>
      </fieldset>
      <p className="text-sm text-slate-500 dark:text-slate-400">Books begin {formatDate(company.booksBegin)}.  <Link to="/move" className="underline">Move from QuickBooks</Link>  <Link to="/start" className="ml-2 underline">Starting balances</Link>  <Link to="/quickbooks" className="ml-2 underline">Bring in QuickBooks history</Link></p>
      <ErrorNote error={save.error} />
      {save.isSuccess && <SuccessNote>Saved.</SuccessNote>}
      <Button type="submit" variant="primary" disabled={save.isPending}>Save company</Button>
    </form>
  )
}

function Kind({ company }: { company: Schemas['CompanyInfo'] }) {
  const client = useQueryClient()
  const [kind, setKind] = useState(company.kind)
  const run = (apply: boolean) => unwrap(api.PUT('/api/company/kind', { body: { kind, apply } }))
  const look = useQuery({ queryKey: ['company', 'kind', company.kind, kind], queryFn: () => run(false), enabled: kind !== company.kind })
  const save = useMutation({ mutationFn: () => run(true), onSuccess: () => client.invalidateQueries() })
  const d = look.data
  return (
    <section className="card space-y-3 text-sm">
      <h2 className="text-base font-semibold">Kind of business</h2>
      <p>It decides which tax form the <Link to="/reports/$kind" params={{ kind: 'TaxSummary' }} className="underline">Tax Summary</Link> follows, which is {company.taxForm} now.  Ask your accountant if you aren't sure.</p>
      <KindChoice value={kind} onChange={(k) => { setKind(k); save.reset() }} />
      <ErrorNote error={look.error ?? save.error} />
      {kind !== company.kind && d && <div className="space-y-2 rounded-md bg-slate-50 px-4 py-3 dark:bg-slate-800/50">
        <p>Your categories move to the lines of {d.form}.  No amount, balance, or report total changes, and nothing is renamed or deleted.</p>
        {d.adds.length > 0 && <p>These accounts are added: {d.adds.join(', ')}.</p>}
        {d.unsure.length > 0 && <p>{d.unsure.join(', ')} {d.unsure.length === 1 ? 'has' : 'have'} no clear line on that form, so the Tax Summary will list {d.unsure.length === 1 ? 'it' : 'them'} separately until you choose one.</p>}
        <Button variant="primary" disabled={save.isPending} onClick={() => save.mutate()}>Change it</Button>
      </div>}
      {save.isSuccess && kind === company.kind && <SuccessNote>Changed.  <Link to="/tax-lines" className="underline">Look over the tax lines</Link>.</SuccessNote>}
    </section>
  )
}

function Invoicing({ company }: { company: Schemas['CompanyInfo'] }) {
  const client = useQueryClient()
  const [name, setName] = useState(company.salesTaxName)
  const [percent, setPercent] = useState(String(company.salesTaxPercent))
  const [message, setMessage] = useState(company.invoiceMessage)
  const [payLink, setPayLink] = useState(company.payLink)
  const save = useMutation({
    mutationFn: async () => {
      const salesTaxPercent = parseRate(percent)
      if (Number.isNaN(salesTaxPercent)) throw new Error("The sales tax rate isn't a number.  Use digits, such as 6.25.")
      await unwrap(api.PUT('/api/company/invoicing', { body: { salesTaxName: name, salesTaxPercent, invoiceMessage: message, payLink } }))
    },
    onSuccess: () => client.invalidateQueries(companyQuery),
  })
  return (
    <form className="card space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
      <h2 className="font-semibold">Invoices</h2>
      <Field label="Usual message to customers" hint="Starts off each new invoice.  A good place for how to pay you.">
        {(id) => <textarea id={id} className="input" rows={3} value={message} onChange={(e) => { setMessage(e.target.value); save.reset() }} />}
      </Field>
      <Field label="Link to pay online (optional)" hint="Make one with a payment company you choose, such as Stripe, PayPal, or Square, and paste it here.  It appears on unpaid invoices and in their emails.">
        {(id) => <input id={id} className="input" type="url" maxLength={500} placeholder="https://" value={payLink} onChange={(e) => { setPayLink(e.target.value); save.reset() }} />}
      </Field>
      {payLink && <p className="text-xs text-slate-600 dark:text-slate-400">That company keeps a share of each payment, often near 3% for cards and less for bank payments.  Smart Ledger isn't told when someone pays, so record the payment here when the money arrives, and its fee as an expense.</p>}
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Sales tax rate (%)" hint="Leave at 0 if you don't charge sales tax.  Many places don't tax consulting; ask your accountant.">
          {(id) => <input id={id} className="input" inputMode="decimal" value={percent} onChange={(e) => { setPercent(e.target.value); save.reset() }} />}
        </Field>
        <Field label="Name shown on invoices">{(id) => <input id={id} className="input" value={name} onChange={(e) => { setName(e.target.value); save.reset() }} />}</Field>
      </div>
      <p className="text-xs text-slate-500 dark:text-slate-400">Tax and message changes apply to new invoices only.  The link changes on every unpaid invoice.</p>
      <ErrorNote error={save.error} />
      {save.isSuccess && <SuccessNote>Saved.</SuccessNote>}
      <Button type="submit" variant="primary" disabled={save.isPending}>Save invoice settings</Button>
    </form>
  )
}

function EmailCard() {
  const email = useQuery(emailQuery)
  return (
    <section className="card flex flex-wrap items-center justify-between gap-3">
      <div>
        <h2 className="font-semibold">Email</h2>
        <p className="text-sm text-slate-600 dark:text-slate-400">{email.data?.ready ? `Sending from ${email.data.fromAddress}.` : 'Not set up yet.  Set it up to email invoices from here.'}</p>
        <ErrorNote error={email.error} />
      </div>
      <Link to="/settings/email"><Button>{email.data?.ready ? 'Change email' : 'Set up email'}</Button></Link>
    </section>
  )
}

function Logo({ hasLogo }: { hasLogo: boolean }) {
  const client = useQueryClient()
  const [version, setVersion] = useState(0)
  const done = async () => { setVersion(Date.now()); await client.invalidateQueries(companyQuery) }
  const upload = useMutation({ mutationFn: (file: File) => sendFile('PUT', '/api/company/logo', file), onSuccess: done })
  const remove = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/company/logo')), onSuccess: done })
  return (
    <section className="card space-y-3">
      <h2 className="font-semibold">Logo</h2>
      {hasLogo ? <img src={`/api/company/logo?v=${version}`} alt="Your company logo" className="max-h-24 rounded bg-white p-2" /> : <p className="text-sm text-slate-500 dark:text-slate-400">No logo yet.  A PNG or JPEG up to 2 MB.</p>}
      <div className="flex flex-wrap items-center gap-3">
        <input type="file" accept="image/png,image/jpeg" aria-label="Choose a logo" className="text-sm" onChange={(e) => {
          const file = e.target.files?.[0]; e.target.value = ''
          if (file) upload.mutate(file)
        }} />
        {hasLogo && <Button onClick={() => remove.mutate()}>Remove logo</Button>}
      </div>
      <ErrorNote error={upload.error ?? remove.error} />
    </section>
  )
}

function ClosingDate({ closingDate }: { closingDate: string | null }) {
  const client = useQueryClient()
  const [date, setDate] = useState(closingDate ?? '')
  const save = useMutation({
    mutationFn: (value: string) => unwrap(api.PUT('/api/company/closing-date', { body: { closingDate: value || null } })),
    onSuccess: (_, value) => { setDate(value); return client.invalidateQueries(companyQuery) },
  })
  return (
    <section className="card space-y-3">
      <h2 className="font-semibold">Closing date <Tip>Locks everything on or before this date.  Changing a locked entry then requires a written reason.</Tip></h2>
      <p className="text-sm text-slate-500 dark:text-slate-400">{closingDate ? `Closed through ${formatDate(closingDate)}.` : 'Nothing is locked.'}</p>
      <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => { e.preventDefault(); save.mutate(date) }}>
        <Field label="Lock through">{(id) => <input id={id} className="input" type="date" max={today()} value={date} onChange={(e) => setDate(e.target.value)} />}</Field>
        <Button type="submit" variant="primary" disabled={!date || save.isPending}>Lock</Button>
        {closingDate && <Button onClick={() => save.mutate('')}>Unlock all</Button>}
      </form>
      <ErrorNote error={save.error} />
    </section>
  )
}

function Terms() {
  const client = useQueryClient()
  const terms = useQuery(termsQuery)
  const [name, setName] = useState('')
  const [days, setDays] = useState('')
  const add = useMutation({
    mutationFn: () => unwrap(api.POST('/api/terms', { body: { name, dueDays: Number(days) } })),
    onSuccess: async () => { setName(''); setDays(''); await client.invalidateQueries(termsQuery) },
  })
  return (
    <section className="card space-y-3">
      <h2 className="font-semibold">Payment terms <Tip>How long customers have to pay.  "Net 30" means 30 days after the invoice date.</Tip></h2>
      <ErrorNote error={terms.error} />
      <ul className="text-sm">{terms.data?.map((t) => <li key={t.id}>{t.name}: due {t.dueDays === 0 ? 'right away' : `in ${t.dueDays} days`}</li>)}</ul>
      <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => { e.preventDefault(); add.mutate() }}>
        <Field label="Name">{(id) => <input id={id} className="input" required value={name} onChange={(e) => setName(e.target.value)} />}</Field>
        <Field label="Days until due">{(id) => <input id={id} className="input" type="number" min={0} max={365} step={1} required value={days} onChange={(e) => setDays(e.target.value)} />}</Field>
        <Button type="submit" disabled={add.isPending}>Add terms</Button>
      </form>
      <ErrorNote error={add.error} />
    </section>
  )
}

function Password() {
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const client = useQueryClient()
  const change = useMutation({
    mutationFn: () => unwrap(api.POST('/api/password', { body: { currentPassword: current, newPassword: next } })),
    onSuccess: async () => { setCurrent(''); setNext(''); await client.invalidateQueries(sessionQuery) },
  })
  return (
    <form className="card space-y-3" onSubmit={(e) => { e.preventDefault(); change.mutate() }}>
      <h2 className="font-semibold">Change password</h2>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Current password">{(id) => <input id={id} className="input" type="password" autoComplete="current-password" required value={current} onChange={(e) => setCurrent(e.target.value)} />}</Field>
        <Field label="New password" hint="At least 12 characters.">{(id) => <input id={id} className="input" type="password" autoComplete="new-password" required minLength={12} value={next} onChange={(e) => setNext(e.target.value)} />}</Field>
      </div>
      <ErrorNote error={change.error} />
      {change.isSuccess && <SuccessNote>Password changed.</SuccessNote>}
      <Button type="submit" disabled={change.isPending}>Change password</Button>
    </form>
  )
}
