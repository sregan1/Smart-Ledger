import { Link } from '@tanstack/react-router'
import type { Schemas } from '../api/client'
import { methodText } from '../payments'
import { Field } from './ui'

type Method = Schemas['PaymentMethod']
type Accounts = Schemas['AccountInfo'][]
/** How a customer paid, and where the money went. */
export interface Paid { method: Method; reference: string; accountId: number }

/** Bank accounts, and Undeposited Funds for checks that haven't gone to the bank yet. */
const paidInto = (accounts: Accounts, current?: number) => accounts.filter((a) => (a.isActive || a.id === current) && (a.type === 'Bank' || a.role === 'UndepositedFunds'))
/** Checks and cash wait for a deposit.  Everything else arrives in the bank by itself. */
export function usualPlace(accounts: Accounts, method: Method) {
  const places = paidInto(accounts)
  const funds = places.find((a) => a.role === 'UndepositedFunds')?.id ?? 0
  return method === 'Check' || method === 'Cash' ? funds : places.find((a) => a.type === 'Bank')?.id ?? funds
}

export function PaidFields({ value, onChange, accounts, inDeposit }: { value: Paid; onChange: (patch: Partial<Paid>) => void; accounts: Accounts; inDeposit: boolean }) {
  const places = paidInto(accounts, value.accountId)
  return (
    <>
      <div className="grid grid-cols-2 gap-3">
        <Field label="How they paid">{(id) => (
          <select id={id} className="input" value={value.method} onChange={(e) => { const method = e.target.value as Method; onChange({ method, ...(inDeposit ? {} : { accountId: usualPlace(accounts, method) }) }) }}>
            {(Object.keys(methodText) as Method[]).map((m) => <option key={m} value={m}>{methodText[m]}</option>)}
          </select>
        )}</Field>
        <Field label={value.method === 'Check' ? 'Check number' : 'Reference'}>{(id) => <input id={id} className="input" maxLength={40} value={value.reference} onChange={(e) => onChange({ reference: e.target.value })} />}</Field>
      </div>
      <Field label="Where did it go?" hint={places.find((a) => a.id === value.accountId)?.role === 'UndepositedFunds' ? `You still have the ${value.method === 'Cash' ? 'cash' : 'check'}.  Record a deposit when you take it to the bank.` : 'It arrived straight in this account.'}>{(id) => (
        <select id={id} className="input" required disabled={inDeposit} value={value.accountId} onChange={(e) => onChange({ accountId: Number(e.target.value) })}>
          {places.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}
        </select>
      )}</Field>
    </>
  )
}

/** Why some of the form can't change. */
export const InDeposit = ({ id, what }: { id: number; what: string }) => <p className="card text-sm">This {what} is in a <Link className="font-medium underline" to="/deposits/$id" params={{ id: String(id) }}>bank deposit</Link>, so its amount, date, and account can't change.  Take it out of the deposit to change those.</p>
