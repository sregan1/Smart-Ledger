import { queryOptions } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from './api/client'

export type BankLine = Schemas['BankLineInfo']
export type BankAccount = Schemas['BankAccountInfo']
export type LineStatus = Schemas['BankLineStatus']

export const bankAccountsQuery = queryOptions({ queryKey: ['bank', 'accounts'], queryFn: () => unwrap(api.GET('/api/bank/accounts')) })
export const bankLinesQuery = (id: number, status: LineStatus) => queryOptions({
  queryKey: ['bank', 'lines', id, status], queryFn: () => unwrap(api.GET('/api/bank/accounts/{id}/lines', { params: { path: { id }, query: { status } } })),
})
export const bankRulesQuery = queryOptions({ queryKey: ['bank', 'rules'], queryFn: () => unwrap(api.GET('/api/bank/rules')) })

export const typeText: Record<Schemas['TransactionType'], string> = {
  Journal: 'Journal entry', Invoice: 'Invoice', CreditMemo: 'Credit memo', Payment: 'Payment', Deposit: 'Deposit', Expense: 'Expense', Transfer: 'Transfer', OpeningBalance: 'Opening balance', Refund: 'Refund',
}

/** The part of a bank's description that is likely to be the same next time: the words before any numbers. */
export const ruleText = (description: string) => {
  const words = description.split(' ')
  const end = words.findIndex((w) => /\d/.test(w))
  const text = words.slice(0, end < 0 ? 3 : Math.min(end, 3)).join(' ')
  return text.length >= 3 ? text : description.slice(0, 40)
}

export const reconciliationsQuery = queryOptions({ queryKey: ['reconciliations'], queryFn: () => unwrap(api.GET('/api/reconciliations')) })
export const reconciliationQuery = (id: number) => queryOptions({ queryKey: ['reconciliation', id], queryFn: () => unwrap(api.GET('/api/reconciliations/{id}', { params: { path: { id } } })) })
