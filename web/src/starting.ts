import type { Schemas } from './api/client'
import { formatMoney } from './format'

type Kind = Schemas['StartingKind']

/** Which sign to type for a starting balance, why, and what the amount says in plain words. */
export const signHelp: Record<Kind, { usual: string; other: string; positive: (m: string) => string; negative: (m: string) => string }> = {
  Bank: { usual: 'Positive: the money you have.', other: 'Negative only if the account was overdrawn.', positive: (m) => `You have ${m}.`, negative: (m) => `The account is overdrawn by ${m}.` },
  Card: { usual: 'Positive: what you owe the card company.', other: 'Negative only if you overpaid, so the card company owes you.', positive: (m) => `You owe ${m}.`, negative: (m) => `The card company owes you ${m}.` },
  Owned: { usual: 'Positive: what it cost, or what it holds.', other: 'Negative is rare.  Ask your accountant if the report shows a minus sign.', positive: (m) => `Worth ${m}.`, negative: (m) => `Less than nothing: ${m} below zero.` },
  WrittenOff: { usual: 'Negative: it lowers the value of your equipment, so the report shows a minus sign.', other: 'Positive is rare.  Check for a missing minus sign.', positive: (m) => `Adds ${m} to the value of your equipment.`, negative: (m) => `${m} of your equipment's cost is written off.` },
  Owed: { usual: 'Positive: what you owe.', other: 'Negative only if you paid too much, so money is owed back to you.', positive: (m) => `You owe ${m}.`, negative: (m) => `${m} is owed back to you.` },
  PaidIn: { usual: 'Positive: money the owners put in.', other: 'Negative is unusual.  It would mean the owners took out more than they put in.', positive: (m) => `The owners put in ${m}.`, negative: (m) => `The owners took out ${m} more than they put in.` },
  TakenOut: { usual: 'Negative: money the owners took out lowers what the business is worth to them, so the report shows a minus sign.', other: 'Positive is rare.  Check for a missing minus sign.', positive: (m) => `The owners put in ${m}.`, negative: (m) => `The owners took out ${m}.` },
  Kept: { usual: 'Positive if earlier years made money overall.', other: 'Negative if losses or payouts were larger.  That can be normal, especially for a young business.', positive: (m) => `Earlier years left ${m} in the business.`, negative: (m) => `Earlier years come to ${m} below zero.` },
  Earned: { usual: 'Positive: what you earned.', other: 'Negative only if you gave back more than you earned.', positive: (m) => `You earned ${m}.`, negative: (m) => `You gave back ${m} more than you earned.` },
  Spent: { usual: 'Positive: what you spent.', other: 'Negative only if refunds were larger than what you spent.', positive: (m) => `You spent ${m}.`, negative: (m) => `You got back ${m} more than you spent.` },
}
export const profitHelp = { usual: 'Positive for a profit, and negative for a loss, as the report shows it.', other: 'It joins Retained Earnings, because that year is over.', positive: (m: string) => `A profit of ${m}.`, negative: (m: string) => `A loss of ${m}.` }

/** Either sign is normal for what earlier years left behind, so only the others are questioned. */
export const isUnusual = (kind: Kind, usuallyNegative: boolean, amount: number) => kind !== 'Kept' && amount !== 0 && amount < 0 !== usuallyNegative
export const inWords = (help: { positive: (m: string) => string; negative: (m: string) => string }, amount: number) => (amount < 0 ? help.negative : help.positive)(formatMoney(Math.abs(amount)))
