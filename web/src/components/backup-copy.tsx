import { useState } from 'react'
import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from '../api/client'
import { formatDateTime } from '../format'
import { backupsQuery, sessionQuery } from '../queries'
import { Button, Dialog, ErrorNote, Field, SuccessNote } from './ui'

type Info = Schemas['BackupCopyInfo']
const copyQuery = queryOptions({ queryKey: ['backup-copy'], queryFn: () => unwrap(api.GET('/api/backup-copy')) })
const muted = 'text-slate-600 dark:text-slate-400'

/** A second copy of every backup, in a folder that isn't on this computer's own drive. */
export function BackupCopy() {
  const client = useQueryClient()
  const info = useQuery(copyQuery)
  // The folder window opens this page again with your choice.
  const [picked] = useState(() => new URLSearchParams(window.location.search).get('folder') ?? '')
  const [editing, setEditing] = useState(picked !== '')
  const refresh = async () => { await client.invalidateQueries({ queryKey: copyQuery.queryKey }); await client.invalidateQueries({ queryKey: backupsQuery.queryKey }); await client.invalidateQueries({ queryKey: ['overview'] }); await client.invalidateQueries({ queryKey: ['month-end'] }) }
  const run = useMutation({ mutationFn: () => unwrap(api.POST('/api/backup-copy/run')), onSettled: refresh })
  const stop = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/backup-copy')), onSettled: refresh })
  if (!info.data) return <ErrorNote error={info.error} />
  const d = info.data
  return (
    <section className="card space-y-3 text-sm">
      <h2 className="text-base font-semibold">Keep a copy somewhere else</h2>
      {d.folder === '' ? <>
        <p>Your backups are on the same drive as your books, so if it fails, both are gone.  Choose a second folder, such as one in OneDrive or on a USB drive, and each backup is copied there for you.</p>
        <Button variant="primary" onClick={() => setEditing(true)}>Set it up</Button>
      </> : <>
        <p>Each backup is copied to <b className="break-all">{d.folder}</b>{d.isLocked ? ', locked with your password' : ''}, then opened and checked.</p>
        {d.lastError ? <div role="alert" className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200"><b>The last copy didn't work.</b>  {d.lastError}  It's tried again every half hour.</div>
          : <SuccessNote>The last copy is good.</SuccessNote>}
        <p className={d.isLate ? 'font-medium text-red-700 dark:text-red-400' : muted}>{d.lastGoodAt ? `Last good copy: ${formatDateTime(d.lastGoodAt)}.` : 'There\'s no good copy yet.'}</p>
        {d.sameDrive && !d.looksSynced && <p className="text-amber-800 dark:text-amber-300">This folder is on the same drive as your books.  It only protects you if something, such as OneDrive, sends it somewhere else.</p>}
        {!d.isLocked && <p className={muted}>These copies aren't locked, so anyone who can open that folder can read your books.</p>}
        <ErrorNote error={run.error ?? stop.error} />
        <div className="flex flex-wrap gap-2"><Button disabled={run.isPending} onClick={() => run.mutate()}>{run.isPending ? 'Copying and checking…' : 'Copy now'}</Button><Button onClick={() => setEditing(true)}>Change</Button><Button variant="ghost" disabled={stop.isPending} onClick={() => stop.mutate()}>Stop copying</Button></div>
      </>}
      {editing && <Setup info={d} picked={picked} onClose={() => { setEditing(false); if (picked) window.history.replaceState(window.history.state, '', '/backups') }} onSaved={refresh} />}
    </section>
  )
}

function Setup({ info, picked, onClose, onSaved }: { info: Info; picked: string; onClose: () => void; onSaved: () => Promise<void> }) {
  const [folder, setFolder] = useState(picked || info.folder)
  const [isLocked, setLocked] = useState(info.isLocked)
  const [password, setPassword] = useState('')
  const [again, setAgain] = useState('')
  const [understood, setUnderstood] = useState(false)
  const onMac = useQuery(sessionQuery).data?.onMac
  // On a Mac, Smart Ledger runs as you, so it can show the window itself.
  const pick = useMutation({ mutationFn: () => unwrap(api.POST('/api/backup-copy/pick')), onSuccess: (data) => { if (data.folder) { setFolder(data.folder); save.reset() } } })
  const keeps = info.isLocked && !info.needsPassword
  const isNew = isLocked && (!keeps || password !== '')
  const save = useMutation({ mutationFn: () => unwrap(api.PUT('/api/backup-copy', { body: { folder, isLocked, password: password || null } })), onSuccess: async () => { await onSaved(); onClose() } })
  return (
    <Dialog title="Keep a copy somewhere else" onClose={onClose}>
      <form className="space-y-4 text-sm" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        {onMac ? <div className="space-y-2">
          <p><b>Pick a folder</b> opens a Mac window.  It may be behind your browser.</p>
          <Button disabled={pick.isPending} onClick={() => pick.mutate()}>{pick.isPending ? 'Waiting for your choice…' : 'Pick a folder'}</Button>
          <ErrorNote error={pick.error} />
        </div> : <div className="space-y-2">
          <p><b>Pick a folder</b> opens a Windows window, and gives Smart Ledger permission to use just that folder.  Your browser may ask first; choose Open.</p>
          <a href="smartledger-folder:pick" className="inline-block rounded-md border border-slate-300 px-3 py-1.5 font-medium hover:bg-slate-50 dark:border-slate-700 dark:hover:bg-slate-800">Pick a folder</a>
          <p className={muted}>Nothing opened?  Open the Windows Start menu, and choose <b>Smart Ledger backup folder</b>.</p>
        </div>}
        <Field label="Folder">{(id) => <input id={id} className="input" required value={folder} placeholder={onMac ? '/Users/you/Dropbox/Smart Ledger backups' : 'C:\\Users\\you\\OneDrive\\Smart Ledger backups'} onChange={(e) => { setFolder(e.target.value); save.reset() }} />}</Field>
        <label className="flex items-start gap-2"><input type="checkbox" className="mt-0.5" checked={isLocked} onChange={(e) => setLocked(e.target.checked)} /><span><b>Lock the copies with a password</b><span className={`block ${muted}`}>A good idea in a shared or cloud folder.  They hold your whole business.</span></span></label>
        {isLocked && <>
          <Field label={keeps ? 'New password' : 'Password'} hint={keeps ? 'Leave this empty to keep the one you have.' : 'At least 12 characters.  This isn\'t your sign-in password.'}>{(id) => <input id={id} className="input" type="password" autoComplete="new-password" minLength={12} required={!keeps} value={password} onChange={(e) => { setPassword(e.target.value); save.reset() }} />}</Field>
          {isNew && <>
            <Field label="Type it again" hint={again && again !== password ? 'These don\'t match yet.' : undefined}>{(id) => <input id={id} className="input" type="password" autoComplete="new-password" required value={again} onChange={(e) => setAgain(e.target.value)} />}</Field>
            <label className="flex items-start gap-2 rounded-md border border-amber-300 bg-amber-50 p-3 text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200"><input type="checkbox" className="mt-0.5" required checked={understood} onChange={(e) => setUnderstood(e.target.checked)} /><span>I've written this password down somewhere safe.  <b>If I lose it, nobody can open these copies</b>, including Smart Ledger's makers.</span></label>
          </>}
          {keeps && password !== '' && <p className={muted}>Copies already in the folder still open with the old password.</p>}
        </>}
        <ErrorNote error={save.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending || (isNew && password !== again)}>{save.isPending ? 'Copying and checking…' : 'Save and try it'}</Button></div>
      </form>
    </Dialog>
  )
}
