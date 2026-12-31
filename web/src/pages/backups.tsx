import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { CircleAlert, CircleCheck, CircleX } from 'lucide-react'
import { api, ApiError, sendFile, unwrap, type Schemas } from '../api/client'
import { BackupCopy } from '../components/backup-copy'
import { PageHeader } from '../components/help'
import { Button, Dialog, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { formatDateTime } from '../format'
import { pageHelp } from '../help/pages'
import { backupsQuery, sessionQuery } from '../queries'

const kinds: Record<Schemas['BackupKind'], string> = { Automatic: 'Daily', Manual: 'Made by you', BeforeRestore: 'Before a restore', BeforeUpdate: 'Before an update', BeforeImport: 'Before an import' }
const size = (bytes: number) => (bytes < 1_048_576 ? `${Math.ceil(bytes / 1024)} KB` : `${(bytes / 1_048_576).toFixed(1)} MB`)

export function Backups() {
  const client = useQueryClient()
  const backups = useQuery(backupsQuery)
  // Files can't move between the practice company and real books.
  const isPractice = useQuery(sessionQuery).data?.isPractice
  const [restoring, setRestoring] = useState<{ label: string; run: (password: string) => Promise<unknown> } | null>(null)
  const [password, setPassword] = useState('')
  const create = useMutation({ mutationFn: () => unwrap(api.POST('/api/backups')), onSuccess: async () => { await client.invalidateQueries(backupsQuery); await client.invalidateQueries({ queryKey: ['backup-copy'] }) } })
  const verify = useMutation({ mutationFn: () => unwrap(api.GET('/api/verify')) })
  const restore = useMutation({
    mutationFn: () => restoring!.run(password),
    onSuccess: async () => { setRestoring(null); await client.invalidateQueries() },
  })
  const ask = (label: string, run: (password: string) => Promise<unknown>) => { restore.reset(); setPassword(''); setRestoring({ label, run }) }

  const isLocked = password !== '' || (restore.error instanceof ApiError && restore.error.code === 'locked-backup')

  return (
    <>
      <PageHeader title="Backups" plain="Keep safe copies of your books, and check that they're sound." help={pageHelp.backups}
        actions={<>
          <Button onClick={() => verify.mutate()} disabled={verify.isPending}>Verify books</Button>
          <Button variant="primary" onClick={() => create.mutate()} disabled={create.isPending}>Back up now</Button>
        </>} />
      <ErrorNote error={create.error ?? verify.error ?? backups.error} />
      {create.isSuccess && <SuccessNote>Backup made.</SuccessNote>}
      {restore.isSuccess && <SuccessNote>Your books were restored.</SuccessNote>}
      {verify.data && (
        <section className="card" aria-label="Verification results">
          <h2 className="mb-2 font-semibold">{verify.data.passed ? 'Your books check out.' : 'Something needs attention.'}</h2>
          <ul className="space-y-1 text-sm">{verify.data.checks.map((c) => (
            <li key={c.name} className="flex gap-2">
              {c.passed ? <CircleCheck size={18} className="shrink-0 text-emerald-600" aria-label="Passed" /> : c.isReminder ? <CircleAlert size={18} className="shrink-0 text-amber-600" aria-label="Something to do" /> : <CircleX size={18} className="shrink-0 text-red-600" aria-label="Failed" />}
              <span><b>{c.name}.</b> {c.detail}</span>
            </li>
          ))}</ul>
        </section>
      )}
      {isPractice === false && <BackupCopy />}
      {backups.isPending ? <Loading /> : (
        <ul className="card divide-y divide-slate-100 p-0 dark:divide-slate-800">
          {backups.data?.length === 0 && <li className="px-4 py-6 text-center text-sm text-slate-500 dark:text-slate-400">No backups yet.  Choose "Back up now".</li>}
          {backups.data?.map((b) => (
            <li key={b.name} className="flex flex-wrap items-center gap-3 px-4 py-2 text-sm">
              <span className="font-medium">{formatDateTime(b.createdAt)}</span>
              <span className="text-slate-500 dark:text-slate-400">{kinds[b.kind]} · {size(b.sizeBytes)}</span>
              {!isPractice && <a className="ml-auto underline underline-offset-2" href={`/api/backups/${encodeURIComponent(b.name)}`} download>Download</a>}
              <Button variant="ghost" className={isPractice ? 'ml-auto' : ''} onClick={() => ask(`the backup from ${formatDateTime(b.createdAt)}`,
                () => unwrap(api.POST('/api/backups/{name}/restore', { params: { path: { name: b.name } } })))}>Restore</Button>
            </li>
          ))}
        </ul>
      )}
      {!isPractice && <section className="card space-y-2">
        <h2 className="font-semibold">Restore from a file</h2>
        <p className="text-sm text-slate-600 dark:text-slate-400">Use this for a copy you downloaded, or one from your second folder.</p>
        <input type="file" accept=".slbackup" aria-label="Choose a backup file" className="text-sm" onChange={(e) => {
          const file = e.target.files?.[0]
          e.target.value = ''
          if (file) ask(`the file ${file.name}`, (password) => sendFile('POST', '/api/backups/restore-upload', file, password ? { 'X-Backup-Password': encodeURIComponent(password) } : {}))
        }} />
      </section>}
      {restoring && (
        <Dialog title="Replace your books?" onClose={() => setRestoring(null)}>
          <form className="space-y-4 text-sm" onSubmit={(e) => { e.preventDefault(); restore.mutate() }}>
            <p>Your books will be replaced with {restoring.label}.  Anything recorded since it was made will be gone from your books.</p>
            <p>A copy of your current books is saved first, so you can restore it if you change your mind.</p>
            {isLocked && <Field label="Password for this backup">{(id) => <input id={id} className="input" type="password" autoComplete="off" autoFocus required value={password} onChange={(e) => setPassword(e.target.value)} />}</Field>}
            <ErrorNote error={restore.error} />
            <div className="flex justify-end gap-2">
              <Button onClick={() => setRestoring(null)}>Cancel</Button>
              <Button type="submit" variant="danger" disabled={restore.isPending}>{restore.isPending ? 'Restoring…' : 'Restore'}</Button>
            </div>
          </form>
        </Dialog>
      )}
    </>
  )
}
