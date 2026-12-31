import { queryOptions } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from './api/client'

export type Project = Schemas['ProjectInfo']
export type Billing = Schemas['ProjectBilling']

export const projectsQuery = queryOptions({ queryKey: ['projects'], queryFn: () => unwrap(api.GET('/api/projects')) })
export const projectQuery = (id: number) => queryOptions({ queryKey: ['project', id], queryFn: () => unwrap(api.GET('/api/projects/{id}', { params: { path: { id } } })) })

export const billingText: Record<Billing, string> = { Hourly: 'By the hour', Fixed: 'Fixed fee', Retainer: 'Monthly retainer', NotBillable: 'Not billed' }
export const billingHelp: Record<Billing, string> = {
  Hourly: 'You bill the hours you track.',
  Fixed: 'One agreed price, billed all at once or in stages.  Hours are tracked only for your own use.',
  Retainer: 'The same amount every month, usually covering a number of hours.',
  NotBillable: 'Your own work, such as marketing or office tasks.',
}
