import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from '../api/client'
import { usersQuery } from '../queries'
import { Button, Dialog, ErrorNote, Field, Loading, SuccessNote } from './ui'

type User = Schemas['UserInfo']

/** For the owner: who else can sign in on this computer. */
export function Users() {
  const client = useQueryClient()
  const users = useQuery(usersQuery)
  const [name, setName] = useState('')
  const [password, setPassword] = useState('')
  const [asking, setAsking] = useState<{ user: User; isRemoving: boolean } | null>(null)
  const [done, setDone] = useState('')
  const add = useMutation({
    mutationFn: () => unwrap(api.POST('/api/users', { body: { userName: name, password } })),
    onSuccess: async () => { setDone(`${name.trim()} can now sign in.  They can change the password under Settings.`); setName(''); setPassword(''); await client.invalidateQueries(usersQuery) },
  })
  const finish = async (message: string) => { setAsking(null); setDone(message); await client.invalidateQueries(usersQuery) }
  return (
    <section id="users" className="card space-y-3 text-sm">
      <h2 className="text-base font-semibold">Users</h2>
      <p>Each person gets their own sign-in, and History shows who changed what.  Everyone can see and change the books.  Only you can add or remove users.</p>
      {users.data ? <ul className="divide-y divide-slate-200 dark:divide-slate-800">
        {users.data.map((u) => <li key={u.id} className="flex flex-wrap items-center gap-2 py-2">
          <span className="mr-auto font-medium">{u.userName}{u.isOwner && <span className="font-normal text-slate-500 dark:text-slate-400"> (you, the owner)</span>}</span>
          {!u.isOwner && <>
            <Button aria-label={`Reset ${u.userName}'s password`} onClick={() => { setDone(''); setAsking({ user: u, isRemoving: false }) }}>Reset password</Button>
            <Button aria-label={`Remove ${u.userName}`} onClick={() => { setDone(''); setAsking({ user: u, isRemoving: true }) }}>Remove</Button>
          </>}
        </li>)}
      </ul> : !users.error && <Loading />}
      <ErrorNote error={users.error} />
      <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); setDone(''); add.mutate() }}>
        <h3 className="font-semibold">Add someone</h3>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Their user name" hint="No spaces.">{(id) => <input id={id} className="input" autoComplete="off" required value={name} onChange={(e) => setName(e.target.value)} />}</Field>
          <Field label="Their first password" hint="At least 12 characters.">{(id) => <input id={id} className="input" type="password" autoComplete="new-password" required minLength={12} value={password} onChange={(e) => setPassword(e.target.value)} />}</Field>
        </div>
        <ErrorNote error={add.error} />
        <Button type="submit" disabled={add.isPending}>Add user</Button>
      </form>
      {done && <SuccessNote>{done}</SuccessNote>}
      {asking && (asking.isRemoving
        ? <Remove user={asking.user} onClose={() => setAsking(null)} onDone={() => finish(`${asking.user.userName} was removed.`)} />
        : <Reset user={asking.user} onClose={() => setAsking(null)} onDone={() => finish(`${asking.user.userName} has a new password.`)} />)}
    </section>
  )
}

function Remove({ user, onClose, onDone }: { user: User; onClose: () => void; onDone: () => void }) {
  const remove = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/users/{id}', { params: { path: { id: user.id } } })), onSuccess: onDone })
  return (
    <Dialog title={`Remove ${user.userName}?`} onClose={onClose}>
      <div className="space-y-3 text-sm">
        <p>They won't be able to sign in, and are signed out within a minute.  What they did stays in History, and their user name can't be used again.</p>
        <ErrorNote error={remove.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button variant="primary" disabled={remove.isPending} onClick={() => remove.mutate()}>Remove user</Button></div>
      </div>
    </Dialog>
  )
}

function Reset({ user, onClose, onDone }: { user: User; onClose: () => void; onDone: () => void }) {
  const [password, setPassword] = useState('')
  const reset = useMutation({ mutationFn: () => unwrap(api.POST('/api/users/{id}/password', { params: { path: { id: user.id } }, body: { password } })), onSuccess: onDone })
  return (
    <Dialog title={`New password for ${user.userName}`} onClose={onClose}>
      <form className="space-y-3 text-sm" onSubmit={(e) => { e.preventDefault(); reset.mutate() }}>
        <Field label="New password" hint="At least 12 characters.">{(id) => <input id={id} className="input" type="password" autoComplete="new-password" required minLength={12} autoFocus value={password} onChange={(e) => setPassword(e.target.value)} />}</Field>
        <ErrorNote error={reset.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={reset.isPending}>Save password</Button></div>
      </form>
    </Dialog>
  )
}
