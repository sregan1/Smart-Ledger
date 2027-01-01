import { queryOptions } from '@tanstack/react-query'
import { api, setToken, unwrap } from './api/client'

export const sessionQuery = queryOptions({
  queryKey: ['session'],
  queryFn: async () => {
    const session = await unwrap(api.GET('/api/session'))
    setToken(session.token)
    return session
  },
  staleTime: Infinity,
})
export const usersQuery = queryOptions({ queryKey: ['users'], queryFn: () => unwrap(api.GET('/api/users')) })
export const updatesQuery = queryOptions({ queryKey: ['updates'], queryFn: () => unwrap(api.GET('/api/updates')), staleTime: 60 * 60 * 1000 })
export const lookQuery = queryOptions({ queryKey: ['company', 'look'], queryFn: () => unwrap(api.GET('/api/company/look')) })
export const companyQuery = queryOptions({ queryKey: ['company'], queryFn: () => unwrap(api.GET('/api/company')) })
export const accountsQuery = queryOptions({ queryKey: ['accounts'], queryFn: () => unwrap(api.GET('/api/accounts')) })
export const customersQuery = queryOptions({ queryKey: ['customers'], queryFn: () => unwrap(api.GET('/api/customers')) })
export const servicesQuery = queryOptions({ queryKey: ['services'], queryFn: () => unwrap(api.GET('/api/services')) })
export const ownFieldsQuery = queryOptions({ queryKey: ['own-fields'], queryFn: () => unwrap(api.GET('/api/own-fields')) })
export const tagsQuery = queryOptions({ queryKey: ['tags'], queryFn: () => unwrap(api.GET('/api/tags')) })
export const termsQuery = queryOptions({ queryKey: ['terms'], queryFn: () => unwrap(api.GET('/api/terms')) })
export const emailQuery = queryOptions({ queryKey: ['email'], queryFn: () => unwrap(api.GET('/api/email')) })
export const backupsQuery = queryOptions({ queryKey: ['backups'], queryFn: () => unwrap(api.GET('/api/backups')) })
