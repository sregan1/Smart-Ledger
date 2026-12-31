import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap } from '../api/client'
import { Button, ErrorNote, Loading } from '../components/ui'
import { VoidDialog } from '../components/void'
import { formatDate, formatMoney } from '../format'
import { describePayment } from '../payments'

export function RefundView({ id }: { id: number }) {
  const refund = useQuery({ queryKey: ['refund', id], queryFn: () => unwrap(api.GET('/api/refunds/{id}', { params: { path: { id } } })) })
  const [voiding, setVoiding] = useState(false)
  if (refund.isPending) return <Loading />
  if (refund.isError) return <><ErrorNote error={refund.error} /><Link to="/payments" className="underline">Go to payments</Link></>
  const r = refund.data
  const name = 'text-slate-600 dark:text-slate-400'
  return (
    <>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold">Refund to {r.customerName}</h1>
        {!r.isVoid && <Button className="ml-auto" onClick={() => setVoiding(true)}>Void</Button>}
      </header>
      {r.isVoid && <p className="card text-sm">This refund is void.  It stays on file but no longer counts.</p>}
      <section className={`card space-y-4 text-sm ${r.isVoid ? 'opacity-60' : ''}`}>
        <p className="text-3xl font-semibold tabular-nums">{formatMoney(r.amount)}</p>
        <dl className="grid w-fit grid-cols-[auto_auto] gap-x-6 gap-y-1">
          <dt className={name}>Paid back</dt><dd>{formatDate(r.date)}</dd>
          <dt className={name}>How</dt><dd>{describePayment(r)}</dd>
          <dt className={name}>From</dt><dd>{r.accountName}</dd>
          {r.creditId !== null && <><dt className={name}>Because of</dt><dd><Link className="underline underline-offset-2" to={r.creditType === 'Payment' ? '/payments/$id' : '/credit-memos/$id'} params={{ id: String(r.creditId) }}>{r.creditType === 'Payment' ? 'Payment' : 'Credit memo'} {r.creditNumber}</Link></dd></>}
          {r.memo && <><dt className={name}>Note</dt><dd>{r.memo}</dd></>}
        </dl>
        {!r.isVoid && <p>To change a refund, void it and enter it again.</p>}
      </section>
      {voiding && <VoidDialog what="refund" fix="To correct it, void it and enter it again." onClose={() => setVoiding(false)} run={(overrideReason) => unwrap(api.POST('/api/refunds/{id}/void', { params: { path: { id } }, body: { version: r.version, overrideReason } }))}>
        <p className="font-medium">The money goes back to being {r.customerName}'s unused credit.</p>
      </VoidDialog>}
    </>
  )
}
