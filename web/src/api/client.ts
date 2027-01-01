import createClient from 'openapi-fetch'
import type { components, paths } from './schema'

export type Schemas = components['schemas']

let token = ''
export const setToken = (value: string) => { token = value }

export class ApiError extends Error {
  code: string
  status: number
  constructor(message: string, code: string, status: number) {
    super(message)
    this.code = code
    this.status = status
  }
}

export const api = createClient<paths>({ baseUrl: window.location.origin })
api.use({
  onRequest({ request }) {
    if (request.method !== 'GET') request.headers.set('X-SmartLedger-Token', token)
    return request
  },
})

let onSignedOut = () => {}
export const whenSignedOut = (handler: () => void) => { onSignedOut = handler }

function toError(problem: unknown, status: number): ApiError {
  if (status === 401) onSignedOut()
  const p = (problem ?? {}) as { title?: string; code?: string }
  const fallback = status === 401 ? 'Please sign in again.' : `Something went wrong (error ${status}).  Try again.`
  return new ApiError(p.title ?? fallback, p.code ?? '', status)
}

/** Returns the reply, or throws with a message that can be shown as is. */
export async function unwrap<T>(call: Promise<{ data?: T; error?: unknown; response: Response }>): Promise<T> {
  let result
  try { result = await call } catch { throw new ApiError("Can't reach Smart Ledger.  Check that it's running.", 'offline', 0) }
  if (!result.response.ok) throw toError(result.error, result.response.status)
  return result.data as T
}

/** For sending a file as the whole request body. */
/** One file as it is, or several as a form. */
export async function sendFile<T>(method: 'PUT' | 'POST', url: string, file: File | FormData, headers: Record<string, string> = {}): Promise<T> {
  const response = await fetch(url, { method, body: file, headers: { ...headers, 'X-SmartLedger-Token': token } })
  const body: unknown = response.status === 204 ? undefined : await response.json().catch(() => undefined)
  if (!response.ok) throw toError(body, response.status)
  return body as T
}
