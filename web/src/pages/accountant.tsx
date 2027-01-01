import { useState } from 'react'
import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, sendFile, unwrap, type Schemas } from '../api/client'
import { PageHeader } from '../components/help'
import { EffectPreview } from '../components/preview'
import { Button, EmptyState, ErrorNote, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatDateTime, formatMoney } from '../format'
import { pageHelp } from '../help/pages'

type Changes = Schemas['AccountantChanges']
type Entry = Schemas['AccountantChange']
const muted = 'text-slate-600 dark:text-slate-400'
const questionsQuery = queryOptions({ queryKey: ['accountant-questions'], queryFn: () => unwrap(api.GET('/api/accountant/questions')) })
const read = (file: File) => sendFile<Changes>('POST', '/api/accountant/changes', file)
/** What makes an entry the same one after the file is read again. */
const keyOf = (e: Entry) => JSON.stringify([e.name, e.date, e.lines])

/** What an accountant sent back.  Nothing reaches the books until you add it. */
export function Accountant() {
  const client = useQueryClient()
  const [file, setFile] = useState<File | null>(null)
  const [skipped, setSkipped] = useState<string[]>([])
  const open = useMutation({ mutationFn: read, onSuccess: () => client.invalidateQueries(questionsQuery), onError: () => setFile(null) })
  const add = useMutation({
    mutationFn: async (e: Entry) => {
      await unwrap(api.POST('/api/journal', { body: { date: e.date, number: '', memo: e.memo, isAdjusting: true, version: 0, overrideReason: e.isLocked ? 'Change from our accountant' : null, lines: e.lines.map((l) => ({ ...l, tagId: null })) } }))
      // Reading the file again shows what's in the books now, so nothing can be added twice.
      await open.mutateAsync(file!)
    },
    onSuccess: () => client.invalidateQueries(),
  })
  const d = open.data
  const left = d?.entries.filter((e) => e.state === 'Ready' && !skipped.includes(keyOf(e))).length ?? 0
  const added = d?.entries.filter((e) => e.state === 'Added').length ?? 0
  const locked = d?.entries.some((e) => e.isLocked && e.state === 'Ready')
  return (
    <>
      <PageHeader title="Changes from your accountant" plain="Look over what they sent back, and add what you agree with." help={pageHelp.accountant} />
      <section className="card space-y-3 text-sm">
        <h2 className="text-base font-semibold">Choose the file they sent back</h2>
        <p>When you <Link to="/guide/year" className="font-medium underline underline-offset-2">send the year</Link>, the file has a workbook named <b>Changes to send back</b>.  Your accountant fills it in and returns it.  Choosing it here doesn't change anything yet.</p>
        <input type="file" aria-label="The file from your accountant" accept=".xlsx" disabled={open.isPending} className="block" onChange={(e) => { const chosen = e.target.files?.[0]; e.target.value = ''; if (chosen) { setFile(chosen); setSkipped([]); open.mutate(chosen) } }} />
        {open.isPending && <Loading />}
        <ErrorNote error={open.error ?? add.error} />
      </section>

      {d && <>
        <section className="card space-y-2 text-sm">
          <p><b>{file?.name}</b> is for the year ended {formatDate(d.yearEnd)}.  The workbook was made {formatDateTime(d.madeAt)}.</p>
          {d.otherCompany && <p role="alert" className="font-medium text-amber-800 dark:text-amber-300">It was made for "{d.otherCompany}," which isn't the name of this business.  Make sure it's the right file.</p>}
          {d.since.length > 0 && <div role="alert" className="rounded-lg border border-amber-300 bg-amber-50 p-3 dark:border-amber-800 dark:bg-amber-950/40">
            <p className="font-medium">Your books have changed since your accountant got this.  Ask whether these changes matter before adding anything.</p>
            <table className="mt-2 w-full max-w-xl"><thead className="text-left"><tr><th>Account</th><th className="text-right">When you sent it</th><th className="text-right">Now</th></tr></thead>
              <tbody>{d.since.map((s) => <tr key={s.account}><td>{s.account}</td><td className="text-right tabular-nums">{formatMoney(s.then)}</td><td className="text-right tabular-nums">{formatMoney(s.now)}</td></tr>)}</tbody></table>
          </div>}
          {locked && <p>This year is locked.  Adding an entry keeps the reason "Change from our accountant" in History.</p>}
          {d.newQuestions > 0 && <p>{d.newQuestions === 1 ? 'There\'s a new question' : `There are ${d.newQuestions} new questions`} for you below.</p>}
        </section>
        {d.entries.length === 0 && <EmptyState title="There are no entries in this file">Your accountant didn't change anything.{d.newQuestions > 0 && '  They do have questions, below.'}</EmptyState>}
        {d.entries.length > 0 && left === 0 && added > 0 && <SuccessNote>{added === d.entries.length ? 'Everything in this file is in your books.' : 'You\'ve been through everything that could be added.'}{'  '}<Link to="/guide/year" className="font-medium underline underline-offset-2">Send the year again</Link> if your accountant wants to see the result.</SuccessNote>}
        {d.entries.map((e) => <Change key={keyOf(e)} e={e} skipped={skipped.includes(keyOf(e))} busy={add.isPending || open.isPending} onAdd={() => add.mutate(e)} onSkip={(skip) => setSkipped(skip ? [...skipped, keyOf(e)] : skipped.filter((k) => k !== keyOf(e)))} />)}
      </>}
      <Questions />
    </>
  )
}

function Change({ e, skipped, busy, onAdd, onSkip }: { e: Entry; skipped: boolean; busy: boolean; onAdd: () => void; onSkip: (skip: boolean) => void }) {
  return (
    <section className="card space-y-3 text-sm" aria-label={`Entry ${e.name}`}>
      <div className="flex flex-wrap items-baseline gap-x-3"><h2 className="text-base font-semibold">Entry {e.name}</h2><span className={muted}>{formatDate(e.date)}</span>
        {e.state === 'Added' && <span className="ml-auto font-medium text-emerald-700 dark:text-emerald-400">In your books</span>}{skipped && e.state === 'Ready' && <span className={`ml-auto ${muted}`}>Skipped</span>}</div>
      {e.memo && <p>{e.memo}</p>}
      {e.state === 'Problem' && <p role="alert"><b>This can't be added as it is.</b>{'  '}{e.problem}{'  '}Fix it in the file, save it, and choose it again.</p>}
      {e.state !== 'Problem' && !skipped && <EffectPreview lines={e.effect} title={e.state === 'Added' ? 'What it did:' : 'If you add it:'} />}
      {e.state === 'Ready' && <div className="flex flex-wrap gap-2">
        {skipped ? <Button disabled={busy} onClick={() => onSkip(false)}>Look at it again</Button> : <><Button variant="primary" disabled={busy} onClick={onAdd}>Add to my books</Button><Button disabled={busy} onClick={() => onSkip(true)}>Skip</Button></>}
      </div>}
    </section>
  )
}

function Questions() {
  const questions = useQuery(questionsQuery)
  if (!questions.data) return questions.error ? <ErrorNote error={questions.error} /> : null
  if (questions.data.length === 0) return null
  return (
    <section className="card space-y-4 text-sm" aria-label="Questions">
      <div><h2 className="text-base font-semibold">Questions from your accountant</h2><p className={muted}>Your answers go in the workbook the next time you send that year.</p></div>
      {questions.data.map((q) => <Question key={q.id} q={q} />)}
    </section>
  )
}

function Question({ q }: { q: Schemas['AccountantQuestionInfo'] }) {
  const client = useQueryClient()
  const [answer, setAnswer] = useState(q.answer)
  const save = useMutation({ mutationFn: () => unwrap(api.PUT('/api/accountant/questions/{id}', { params: { path: { id: q.id } }, body: { answer } })), onSuccess: (now) => { client.setQueryData(questionsQuery.queryKey, now); void client.invalidateQueries({ queryKey: ['overview'] }) } })
  const id = `answer-${q.id}`
  return (
    <form className="space-y-1.5" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
      <label htmlFor={id} className="block font-medium">{q.text} <span className={`font-normal ${muted}`}>({q.yearEnd.slice(0, 4)})</span></label>
      <textarea id={id} className="input" rows={2} maxLength={2000} value={answer} onChange={(e) => setAnswer(e.target.value)} />
      <div className="flex items-center gap-3"><Button type="submit" disabled={save.isPending || answer.trim() === q.answer}>Save answer</Button>{save.isSuccess && answer.trim() === q.answer && <span role="status">Saved.</span>}</div>
      <ErrorNote error={save.error} />
    </form>
  )
}
