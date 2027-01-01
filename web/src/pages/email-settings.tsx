import { useEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader } from '../components/help'
import { Button, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { pageHelp } from '../help/pages'
import { companyQuery, emailQuery } from '../queries'

type Setup = Schemas['EmailSetupInfo']

export function EmailSettings() {
  const setup = useQuery(emailQuery)
  const company = useQuery(companyQuery)
  const [choice, setChoice] = useState<'Smtp' | 'Microsoft' | null>(null)
  const client = useQueryClient()
  const off = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/email')), onSuccess: () => client.invalidateQueries(emailQuery) })
  const s = setup.data
  const method = choice ?? (s?.method === 'Smtp' ? 'Smtp' : 'Microsoft')
  return (
    <>
      <Link to="/settings" className="text-sm underline underline-offset-2">All settings</Link>
      <PageHeader title="Email" plain="Send invoices straight from Smart Ledger." help={pageHelp.email} />
      <ErrorNote error={setup.error ?? company.error} />
      {!s || !company.data ? !setup.error && <Loading /> : <>
        {s.ready ? (
          <section className="card space-y-3">
            <h2 className="font-semibold">Ready to send</h2>
            <p className="text-sm">Email goes out from <b>{s.fromAddress}</b> through {s.method === 'Microsoft' ? 'Microsoft 365' : s.smtpHost}.</p>
            <Test to={s.fromAddress} />
            <ErrorNote error={off.error} />
            <Button variant="ghost" disabled={off.isPending} onClick={() => off.mutate()}>Turn off email</Button>
          </section>
        ) : s.method !== 'None' && <p role="alert" className="card text-sm font-medium">Your {s.method === 'Microsoft' ? 'Microsoft 365 sign-in has ended.  Sign in again' : 'email password is missing.  Enter it again'} below.</p>}
        <section className="card space-y-4">
          <h2 className="font-semibold">{s.ready ? 'Change how email is sent' : 'How should email be sent?'}</h2>
          <fieldset className="space-y-2 text-sm">
            <legend className="sr-only">Method</legend>
            <label className="flex items-start gap-2"><input type="radio" className="mt-1" name="method" checked={method === 'Microsoft'} onChange={() => setChoice('Microsoft')} /><span><b>Microsoft 365.</b>  Best if your work email is with Microsoft.  You sign in on Microsoft's page.</span></label>
            <label className="flex items-start gap-2"><input type="radio" className="mt-1" name="method" checked={method === 'Smtp'} onChange={() => setChoice('Smtp')} /><span><b>Another provider (SMTP).</b>  Gmail, Fastmail, your web host, and most others.</span></label>
          </fieldset>
          {method === 'Microsoft' ? <Microsoft setup={s} name={s.fromName || company.data.name} /> : <Smtp setup={s} name={s.fromName || company.data.name} email={s.fromAddress || company.data.email} />}
        </section>
        <Wording kind="invoice" title="Invoice wording" />
        <ReminderSettings />
        <Wording kind="sales-receipt" title="Sales receipt wording" />
        <Wording kind="credit-memo" title="Credit memo wording" />
        <Wording kind="estimate" title="Estimate wording" />
        <Wording kind="statement" title="Statement wording" />
        <Wording kind="accountant" title="Accountant email wording" />
        <Wording kind="reports" title="Saved reports email wording" />
      </>}
    </>
  )
}

function Test({ to }: { to: string }) {
  const [address, setAddress] = useState(to)
  const send = useMutation({ mutationFn: () => unwrap(api.POST('/api/email/test', { body: { to: address } })) })
  return (
    <form className="space-y-2" onSubmit={(e) => { e.preventDefault(); send.mutate() }}>
      <div className="flex flex-wrap items-end gap-2">
        <div className="w-72 max-w-full"><Field label="Send a test to">{(id) => <input id={id} className="input" type="email" required value={address} onChange={(e) => { setAddress(e.target.value); send.reset() }} />}</Field></div>
        <Button type="submit" disabled={send.isPending}>{send.isPending ? 'Sending…' : 'Send test'}</Button>
      </div>
      <ErrorNote error={send.error} />
      {send.isSuccess && <SuccessNote>Sent.  Check that it arrived, and look in the junk folder too.</SuccessNote>}
    </form>
  )
}

function Microsoft({ setup, name }: { setup: Setup; name: string }) {
  const [form, setForm] = useState({ fromName: name, tenant: setup.microsoftTenant, clientId: setup.microsoftClientId })
  const go = useMutation({
    mutationFn: async () => {
      await unwrap(api.PUT('/api/email/microsoft', { body: form }))
      const { url } = await unwrap(api.POST('/api/email/microsoft/start'))
      window.location.assign(url)
    },
  })
  const text = (key: keyof typeof form, label: string, hint?: string) => (
    <Field label={label} hint={hint}>{(id) => <input id={id} className="input" required={key !== 'fromName'} spellCheck={false} value={form[key]} onChange={(e) => { setForm({ ...form, [key]: e.target.value }); go.reset() }} />}</Field>
  )
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); go.mutate() }}>
      <details className="text-sm" open={!setup.microsoftClientId}>
        <summary className="cursor-pointer font-medium">First time: register Smart Ledger with Microsoft (about 5 minutes)</summary>
        <ol className="mt-2 list-decimal space-y-1 pl-6">
          <li>Go to <b>entra.microsoft.com</b> and sign in as an administrator.</li>
          <li>Choose <b>App registrations</b>, then <b>New registration</b>.  Name it Smart Ledger, and choose accounts in this organization only.</li>
          <li>Under <b>Redirect URI</b>, pick <b>Public client/native (mobile &amp; desktop)</b> and enter exactly: <code className="rounded bg-slate-100 px-1 break-all dark:bg-slate-800">{setup.redirectUri}</code></li>
          <li>Choose <b>Register</b>.  Copy the two IDs it shows into the boxes below.</li>
          <li>Under <b>API permissions</b>, choose <b>Add a permission</b>, <b>Microsoft Graph</b>, <b>Delegated permissions</b>, and add <b>Mail.Send</b>.</li>
        </ol>
        <p className="mt-2">Smart Ledger can then send mail as you.  It can't read your mail.</p>
      </details>
      {text('fromName', 'Name customers see')}
      <div className="grid gap-3 sm:grid-cols-2">{text('clientId', 'Application (client) ID')}{text('tenant', 'Directory (tenant) ID')}</div>
      <ErrorNote error={go.error} />
      <Button type="submit" variant="primary" disabled={go.isPending}>Sign in with Microsoft</Button>
    </form>
  )
}

function Smtp({ setup, name, email }: { setup: Setup; name: string; email: string }) {
  const client = useQueryClient()
  const [form, setForm] = useState({ fromName: name, fromAddress: email, copyToSelf: setup.copyToSelf, host: setup.smtpHost, port: String(setup.smtpPort), user: setup.smtpUser || email, password: '' })
  const save = useMutation({
    mutationFn: () => unwrap(api.PUT('/api/email/smtp', { body: { ...form, port: Number(form.port), password: form.password || null } })),
    onSuccess: () => { setForm((f) => ({ ...f, password: '' })); void client.invalidateQueries(emailQuery) },
  })
  const text = (key: Exclude<keyof typeof form, 'copyToSelf'>, label: string, hint?: string, more?: React.InputHTMLAttributes<HTMLInputElement>) => (
    <Field label={label} hint={hint}>{(id) => <input id={id} className="input" value={form[key]} {...more} onChange={(e) => { setForm({ ...form, [key]: e.target.value }); save.reset() }} />}</Field>
  )
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
      <div className="grid gap-3 sm:grid-cols-2">
        {text('fromName', 'Name customers see')}
        {text('fromAddress', 'Your email address', undefined, { type: 'email', required: true })}
        {text('host', 'Mail server', 'Your provider calls this the SMTP server, such as smtp.gmail.com.', { required: true, spellCheck: false })}
        {text('port', 'Port', 'Usually 587.  Some use 465.', { required: true, inputMode: 'numeric', pattern: '[0-9]+' })}
        {text('user', 'User name', 'Usually your email address.', { autoComplete: 'off', spellCheck: false })}
        {text('password', 'Password', setup.hasPassword ? 'Leave blank to keep the saved one.' : 'Gmail and many others need an "app password", made in your email account.', { type: 'password', autoComplete: 'new-password' })}
      </div>
      <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={form.copyToSelf} onChange={(e) => { setForm({ ...form, copyToSelf: e.target.checked }); save.reset() }} /> Send me a hidden copy of each email</label>
      <p className="text-xs text-slate-500 dark:text-slate-400">The connection is always encrypted.  Your password is encrypted on this computer and never goes into backups.</p>
      <ErrorNote error={save.error} />
      {save.isSuccess && <SuccessNote>Saved.  Now send yourself a test, above.</SuccessNote>}
      <Button type="submit" variant="primary" disabled={save.isPending}>Save email</Button>
    </form>
  )
}

const templates = {
  invoice: { get: () => unwrap(api.GET('/api/email/templates/invoice')), put: (body: Schemas['EmailTemplateUpdate']) => unwrap(api.PUT('/api/email/templates/invoice', { body })), reset: () => unwrap(api.DELETE('/api/email/templates/invoice')) },
  'sales-receipt': { get: () => unwrap(api.GET('/api/email/templates/sales-receipt')), put: (body: Schemas['EmailTemplateUpdate']) => unwrap(api.PUT('/api/email/templates/sales-receipt', { body })), reset: () => unwrap(api.DELETE('/api/email/templates/sales-receipt')) },
  'credit-memo': { get: () => unwrap(api.GET('/api/email/templates/credit-memo')), put: (body: Schemas['EmailTemplateUpdate']) => unwrap(api.PUT('/api/email/templates/credit-memo', { body })), reset: () => unwrap(api.DELETE('/api/email/templates/credit-memo')) },
  estimate: { get: () => unwrap(api.GET('/api/email/templates/estimate')), put: (body: Schemas['EmailTemplateUpdate']) => unwrap(api.PUT('/api/email/templates/estimate', { body })), reset: () => unwrap(api.DELETE('/api/email/templates/estimate')) },
  statement: { get: () => unwrap(api.GET('/api/email/templates/statement')), put: (body: Schemas['EmailTemplateUpdate']) => unwrap(api.PUT('/api/email/templates/statement', { body })), reset: () => unwrap(api.DELETE('/api/email/templates/statement')) },
  accountant: { get: () => unwrap(api.GET('/api/email/templates/accountant')), put: (body: Schemas['EmailTemplateUpdate']) => unwrap(api.PUT('/api/email/templates/accountant', { body })), reset: () => unwrap(api.DELETE('/api/email/templates/accountant')) },
  reports: { get: () => unwrap(api.GET('/api/email/templates/reports')), put: (body: Schemas['EmailTemplateUpdate']) => unwrap(api.PUT('/api/email/templates/reports', { body })), reset: () => unwrap(api.DELETE('/api/email/templates/reports')) },
}

function ReminderSettings() {
  const stages = useQuery({ queryKey: ['reminder-stages'], queryFn: () => unwrap(api.GET('/api/reminder-stages')) })
  return (
    <section className="card space-y-3" id="reminders">
      <h2 className="font-semibold">Late-payment reminders</h2>
      <p className="text-sm text-slate-600 dark:text-slate-400">Smart Ledger tells you when one is due and writes it for you.  You read it and send it.</p>
      <ErrorNote error={stages.error} />
      {stages.data && <StagesForm key={stages.dataUpdatedAt} saved={stages.data} />}
    </section>
  )
}

let stageKey = 0

function StagesForm({ saved }: { saved: Schemas['ReminderStages'] }) {
  const client = useQueryClient()
  const [rows, setRows] = useState(() => saved.stages.map((s) => ({ ...s, days: String(s.days), key: ++stageKey })))
  const done = () => client.invalidateQueries({ predicate: (q) => ['reminder-stages', 'reminders', 'overview'].includes(String(q.queryKey[0])) })
  const save = useMutation({ mutationFn: () => unwrap(api.PUT('/api/reminder-stages', { body: { stages: rows.map((r) => ({ days: Number(r.days), subject: r.subject, body: r.body })) } })), onSuccess: done })
  const reset = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/reminder-stages')), onSuccess: done })
  const change = (k: number, patch: Partial<(typeof rows)[number]>) => { save.reset(); setRows(rows.map((r) => (r.key === k ? { ...r, ...patch } : r))) }
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
      {rows.length === 0 && <p className="text-sm">No reminders, so none are suggested.</p>}
      {rows.map((r, i) => (
        <fieldset key={r.key} className="space-y-3 rounded-md border border-slate-200 p-3 dark:border-slate-800">
          <legend className="px-1 text-sm font-medium">Reminder {i + 1}</legend>
          <div className="flex items-end gap-3">
            <Field label="Days late">{(id) => <input id={id} className="input w-24" type="number" min={1} max={365} required value={r.days} onChange={(e) => change(r.key, { days: e.target.value })} />}</Field>
            <Button variant="ghost" onClick={() => { save.reset(); setRows(rows.filter((x) => x.key !== r.key)) }}>Remove</Button>
          </div>
          <Field label="Subject">{(id) => <input id={id} className="input" required value={r.subject} onChange={(e) => change(r.key, { subject: e.target.value })} />}</Field>
          <Field label="Message">{(id) => <textarea id={id} className="input" rows={6} required value={r.body} onChange={(e) => change(r.key, { body: e.target.value })} />}</Field>
        </fieldset>
      ))}
      <p className="text-xs text-slate-500 dark:text-slate-400">Smart Ledger fills these in: {saved.placeholders.map((p) => `{${p}}`).join(', ')}</p>
      <ErrorNote error={save.error ?? reset.error} />
      <div className="flex flex-wrap gap-2">
        <Button type="submit" disabled={save.isPending}>Save reminders</Button>
        {rows.length < 6 && <Button variant="ghost" onClick={() => setRows([...rows, { key: ++stageKey, days: String(Number(rows.at(-1)?.days ?? 0) + 15), subject: rows.at(-1)?.subject ?? 'Invoice {Number} is {DaysLate} late', body: rows.at(-1)?.body ?? '' }])}>Add a reminder</Button>}
        {!saved.isStandard && <Button variant="ghost" disabled={reset.isPending} onClick={() => reset.mutate()}>Use the standard reminders</Button>}
      </div>
    </form>
  )
}

function Wording({ kind, title }: { kind: keyof typeof templates; title: string }) {
  const template = useQuery({ queryKey: ['email-template', kind], queryFn: templates[kind].get })
  return (
    <section className="card space-y-3">
      <h2 className="font-semibold">{title}</h2>
      <ErrorNote error={template.error} />
      {template.data && <WordingForm key={template.dataUpdatedAt} kind={kind} title={title} template={template.data} />}
    </section>
  )
}

function WordingForm({ kind, title, template }: { kind: keyof typeof templates; title: string; template: Schemas['EmailTemplateInfo'] }) {
  const client = useQueryClient()
  const [form, setForm] = useState({ subject: template.subject, body: template.body })
  const done = () => client.invalidateQueries({ queryKey: ['email-template', kind] })
  const save = useMutation({ mutationFn: () => templates[kind].put(form), onSuccess: done })
  const reset = useMutation({ mutationFn: templates[kind].reset, onSuccess: done })
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
      <Field label="Subject">{(id) => <input id={id} className="input" required value={form.subject} onChange={(e) => setForm({ ...form, subject: e.target.value })} />}</Field>
      <Field label="Message" hint={<>Smart Ledger fills these in: {template.placeholders.map((p) => `{${p}}`).join(', ')}</>}>
        {(id) => <textarea id={id} className="input" rows={8} required value={form.body} onChange={(e) => setForm({ ...form, body: e.target.value })} />}
      </Field>
      <ErrorNote error={save.error ?? reset.error} />
      <div className="flex gap-2">
        <Button type="submit" disabled={save.isPending || (form.subject === template.subject && form.body === template.body)}>Save {title.toLowerCase()}</Button>
        {!template.isStandard && <Button variant="ghost" disabled={reset.isPending} onClick={() => reset.mutate()}>Use the standard wording</Button>}
      </div>
    </form>
  )
}

/** Microsoft sends you back here after you sign in. */
export function EmailConnected() {
  const client = useQueryClient()
  const navigate = useNavigate()
  const started = useRef(false)
  const query = new URLSearchParams(window.location.search)
  const [code, state, problem] = [query.get('code'), query.get('state'), query.get('error')]
  const finish = useMutation({
    mutationFn: () => unwrap(api.POST('/api/email/microsoft/finish', { body: { code: code!, state: state! } })),
    onSuccess: async () => { await client.invalidateQueries(emailQuery); await navigate({ to: '/settings/email', replace: true }) },
  })
  const { mutate } = finish
  useEffect(() => { if (code && state && !started.current) { started.current = true; mutate() } }, [code, state, mutate])
  const failed = problem === 'access_denied' ? 'The sign-in was canceled, or your organization needs an administrator to approve it.' : problem ? 'Microsoft couldn\'t finish the sign-in.' : !code || !state ? 'This page is only used while connecting to Microsoft 365.' : null
  return (
    <>
      <h1 className="text-2xl font-semibold">Connecting to Microsoft 365</h1>
      {failed || finish.isError ? <><ErrorNote error={failed ?? finish.error} /><Link to="/settings/email" className="underline">Back to email settings</Link></> : <Loading />}
    </>
  )
}
