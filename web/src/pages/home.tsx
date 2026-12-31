import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { CircleCheck, Circle } from 'lucide-react'
import { PageHeader } from '../components/help'
import { pageHelp } from '../help/pages'
import { usePreference } from '../preferences'
import { backupsQuery, companyQuery, customersQuery, servicesQuery } from '../queries'
import { salesQuery } from '../sales'

export function Home() {
  const company = useQuery(companyQuery)
  const backups = useQuery(backupsQuery)
  const customers = useQuery(customersQuery)
  const services = useQuery(servicesQuery)
  const invoices = useQuery(salesQuery('Invoice'))
  const c = company.data
  const [reviewed] = usePreference('reviewedAccounts', 'no')
  const steps = [
    { done: true, label: 'Create your company', to: '/settings', why: 'Done during setup.' },
    { done: !!c?.address, label: 'Add your address and contact details', to: '/settings', why: 'These print on invoices.' },
    { done: !!c?.hasLogo, label: 'Upload your logo', to: '/settings', why: 'It will appear at the top of each invoice.' },
    { done: !!customers.data?.length, label: 'Add your customers', to: '/customers', why: 'Type them in, or import your QuickBooks list.' },
    { done: !!services.data?.length, label: 'Add the services you sell', to: '/services', why: 'With your usual rates.' },
    { done: !!invoices.data?.length, label: 'Create your first invoice', to: '/invoices/new', why: 'You can void it if you were just trying it out.' },
    { done: reviewed === 'yes', label: 'Look over your accounts', to: '/accounts', why: 'Rename any so they make sense to you.' },
    { done: !!backups.data?.some((b) => b.kind === 'Manual'), label: 'Make and download a backup', to: '/backups', why: 'Practice now, before you need it.' },
  ] as const
  return (
    <>
      <PageHeader title="Home" plain="Where things stand, and what to do next." help={pageHelp.home} />
      <section className="card">
        <h2 className="mb-3 font-semibold">Getting started</h2>
        <ul className="space-y-3">
          {steps.map((s) => (
            <li key={s.label} className="flex gap-3">
              {s.done ? <CircleCheck className="shrink-0 text-emerald-600" aria-label="Done" /> : <Circle className="shrink-0 text-slate-400" aria-label="Not done" />}
              <div>
                <Link to={s.to} className="font-medium underline-offset-2 hover:underline">{s.label}</Link>
                <p className="text-sm text-slate-500 dark:text-slate-400">{s.why}</p>
              </div>
            </li>
          ))}
        </ul>
      </section>
    </>
  )
}
