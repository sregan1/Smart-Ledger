import { queryOptions } from '@tanstack/react-query'
import { api, unwrap } from './api/client'

export const loansQuery = queryOptions({ queryKey: ['loans'], queryFn: () => unwrap(api.GET('/api/loans')) })
export const loanQuery = (id: number) => queryOptions({ queryKey: ['loans', id], queryFn: () => unwrap(api.GET('/api/loans/{id}', { params: { path: { id } } })) })
/** How a payment on a date divides into interest and principal. */
export const splitQuery = (id: number, date: string, amount: number) => queryOptions({
  queryKey: ['loans', id, 'split', date, amount], queryFn: () => unwrap(api.GET('/api/loans/{id}/split', { params: { path: { id }, query: { date, amount } } })),
  enabled: id > 0 && date !== '' && amount > 0, gcTime: 0,
})
