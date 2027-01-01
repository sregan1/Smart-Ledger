import { useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from '../api/client'
import { KindChoice } from '../components/kind'
import { Button, ErrorNote, Field } from '../components/ui'
import { today } from '../format'
import { rememberWhoSignedIn } from '../guided/saved'
import { sessionQuery } from '../queries'

function Frame({ title, intro, children }: { title: string; intro: string; children: ReactNode }) {
  useEffect(() => { document.title = `${title.replace(/\..*/, '')} - Smart Ledger` }, [title])
  return (
    <main className="mx-auto max-w-md px-4 py-10">
      <p className="mb-2 text-center text-xl font-bold text-emerald-700 dark:text-emerald-400">Smart Ledger</p>
      <div className="card space-y-4">
        <div><h1 className="text-xl font-semibold">{title}</h1><p className="text-sm text-slate-600 dark:text-slate-400">{intro}</p></div>
        {children}
      </div>
    </main>
  )
}

export function SignIn() {
  const client = useQueryClient()
  const [userName, setUserName] = useState('')
  const [password, setPassword] = useState('')
  const signIn = useMutation({
    mutationFn: () => unwrap(api.POST('/api/login', { body: { userName, password } })),
    // The security token belongs to the signed-in user, so fetch a fresh one.
    onSuccess: () => { rememberWhoSignedIn(userName); return client.resetQueries(sessionQuery) },
  })
  return (
    <Frame title="Sign in" intro="Your books stay on this computer.">
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); signIn.mutate() }}>
        <Field label="User name">{(id) => <input id={id} className="input" autoComplete="username" required autoFocus value={userName} onChange={(e) => setUserName(e.target.value)} />}</Field>
        <Field label="Password">{(id) => <input id={id} className="input" type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} />}</Field>
        <ErrorNote error={signIn.error} />
        <Button type="submit" variant="primary" className="w-full" disabled={signIn.isPending}>Sign in</Button>
      </form>
    </Frame>
  )
}

export function Setup() {
  const client = useQueryClient()
  const [step, setStep] = useState(1)
  const [form, setForm] = useState<{ companyName: string; booksBegin: string; userName: string; password: string; confirm: string; kind: Schemas['BusinessKind'] | null }>({ kind: null, companyName: '', booksBegin: `${today().slice(0, 4)}-01-01`, userName: '', password: '', confirm: '' })
  const set = (key: Exclude<keyof typeof form, 'kind'>) => (e: { target: { value: string } }) => setForm({ ...form, [key]: e.target.value })
  const mismatch = form.confirm !== '' && form.password !== form.confirm

  const create = useMutation({
    mutationFn: () => unwrap(api.POST('/api/setup', { body: { companyName: form.companyName, booksBegin: form.booksBegin, userName: form.userName, password: form.password, kind: form.kind! } })),
    onSuccess: () => client.resetQueries(sessionQuery),
  })
  const next = (e: FormEvent) => {
    e.preventDefault()
    if (step === 1) setStep(2)
    else if (!mismatch) create.mutate()
  }

  return (
    <Frame title={step === 1 ? 'Welcome.  Tell us about your business.' : 'Create your sign-in'} intro={`Step ${step} of 2`}>
      <form className="space-y-4" onSubmit={next}>
        {step === 1 ? <>
          <Field label="Company name" hint="Appears on your invoices.">{(id) => <input id={id} className="input" required autoFocus value={form.companyName} onChange={set('companyName')} />}</Field>
          <Field label="Books begin" hint="The first day you'll record in Smart Ledger.  The start of a year is simplest.">
            {(id) => <input id={id} className="input" type="date" required value={form.booksBegin} onChange={set('booksBegin')} />}
          </Field>
          <KindChoice value={form.kind} onChange={(kind) => setForm({ ...form, kind })} />
          <p className="text-xs text-slate-500 dark:text-slate-400">We'll create a starting list of accounts for a services business of that kind.  You can rename and add accounts later.</p>
        </> : <>
          <Field label="User name">{(id) => <input id={id} className="input" autoComplete="username" required autoFocus value={form.userName} onChange={set('userName')} />}</Field>
          <Field label="Password" hint="At least 12 characters.  A few unrelated words works well.  Keep it somewhere safe.">
            {(id) => <input id={id} className="input" type="password" autoComplete="new-password" required minLength={12} value={form.password} onChange={set('password')} />}
          </Field>
          <Field label="Type the password again">{(id) => <input id={id} className="input" type="password" autoComplete="new-password" required value={form.confirm} onChange={set('confirm')} />}</Field>
          {mismatch && <ErrorNote error="The two passwords don't match." />}
        </>}
        <ErrorNote error={create.error} />
        <div className="flex justify-between">
          {step === 2 ? <Button onClick={() => setStep(1)}>Back</Button> : <span />}
          <Button type="submit" variant="primary" disabled={create.isPending || mismatch}>{step === 1 ? 'Next' : 'Create my books'}</Button>
        </div>
      </form>
    </Frame>
  )
}
