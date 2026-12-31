const money = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' })
export const formatMoney = (n: number) => money.format(n)

/** A calendar date like "2027-01-31", shown without any time zone shifting it. */
export const formatDate = (iso: string) => {
  const [y, m, d] = iso.split('-').map(Number)
  return new Date(y, m - 1, d).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })
}
export const formatDateTime = (iso: string) => new Date(iso).toLocaleString('en-US', { dateStyle: 'medium', timeStyle: 'short' })

export const today = () => {
  const d = new Date()
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

/**
 * Reads a typed amount.  Blank is zero.  Anything unclear is NaN, so that a typo is reported
 * instead of being quietly saved as some other number.
 */
export const parseAmount = (text: string): number => {
  const t = text.trim().replace(/^\$/, '')
  if (t === '') return 0
  return /^(\d+|\d{1,3}(,\d{3})+)?(\.\d{1,2})?$/.test(t) ? Number(t.replace(/,/g, '')) : NaN
}

/** A rate may have up to four decimal places, such as a mileage rate of 0.625. */
export const parseRate = (text: string): number => {
  const t = text.trim().replace(/^\$/, '')
  if (t === '') return 0
  return /^(\d+|\d{1,3}(,\d{3})+)?(\.\d{1,4})?$/.test(t) ? Number(t.replace(/,/g, '')) : NaN
}

/** A quantity or rate that may be negative.  Blank is NaN, because leaving one out is usually a mistake. */
export const parseNumber = (text: string): number => {
  const t = text.trim()
  if (t === '') return NaN
  return t.startsWith('-') ? -parseRate(t.slice(1) || 'x') : parseRate(t)
}

/** Days from one date to another.  Below zero when the second one comes first. */
export const daysBetween = (from: string, to: string) => Math.round((Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / 86_400_000)

/** Adds days to a calendar date without any time zone or daylight saving shift. */
export const addDays = (iso: string, days: number) => {
  const [y, m, d] = iso.split('-').map(Number)
  return new Date(Date.UTC(y, m - 1, d + days)).toISOString().slice(0, 10)
}

export const formatRate = (n: number) => n.toLocaleString('en-US', { style: 'currency', currency: 'USD', maximumFractionDigits: 4 })

export const toCents = (n: number) => Math.round(n * 100)
