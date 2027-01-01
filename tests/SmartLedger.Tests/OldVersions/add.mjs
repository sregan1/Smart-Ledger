// After a release, saves its practice company and the totals its own reports show, for OldVersionTests to open from then on.
// Usage:  node add.mjs VERSION
// It gets that version's source from its git tag, and runs it in a temporary folder.  Needs .NET and Node 24 or later.
import { execFileSync, spawn } from 'node:child_process'
import { copyFileSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { DatabaseSync } from 'node:sqlite'

const version = process.argv[2]
if (!/^\d+\.\d+\.\d+$/.test(version ?? '')) throw new Error('Say which version, such as:  node add.mjs 0.9.0')
const here = import.meta.dirname, work = mkdtempSync(join(tmpdir(), 'smart-ledger-old-')), source = join(work, 'source'), saved = join(work, 'saved')
mkdirSync(source); mkdirSync(saved)
execFileSync('git', ['archive', '--format=tar', `v${version}`, '-o', join(work, 'source.tar')], { cwd: join(here, '../../..') })
execFileSync('tar', ['-xf', 'source.tar', '-C', 'source'], { cwd: work })
const server = join(source, 'src/SmartLedger.Server'), url = 'http://localhost:5122'
execFileSync('dotnet', ['build', server], { stdio: 'inherit' })
const app = spawn('dotnet', ['bin/Debug/net10.0/SmartLedger.Server.dll'], { cwd: server, stdio: 'ignore', env: { ...process.env, SmartLedger__UpdatesUrl: 'off', SmartLedger__DataPath: join(work, 'data'), SmartLedger__Port: '5121', SmartLedger__PracticePort: '5122' } })
const ended = new Promise((done) => app.on('exit', done))

try {
  const get = async (path) => { const r = await fetch(url + path); if (!r.ok) throw new Error(`${path}: ${r.status}`); return r.json() }
  for (let i = 0; ; i++) { try { await get('/api/accounts'); break } catch (e) { if (i > 120) throw e; await new Promise((r) => setTimeout(r, 500)) } }
  const cents = (n) => Math.round(n * 100), trial = {}
  for (let month = 0; month < 16; month++) for (const cash of [true, false]) {
    const day = new Date(Date.UTC(2025, 12 + month, 0)).toISOString().slice(0, 10)
    const rows = (await get(`/api/reports/trial-balance?asOf=${day}&cashBasis=${cash}`)).rows
    trial[`${day} ${cash ? 'cash' : 'accrual'}`] = Object.fromEntries(rows.map((r) => [r.name, cents((r.debit || 0) - (r.credit || 0))]).filter((r) => r[1]))
  }
  const last = async (kind, label) => {
    const one = async (cash) => cents((await get(`/api/reports/${kind}?from=2026-01-01&to=2026-12-31&cashBasis=${cash}`)).rows.filter((r) => r.texts.some((t) => t.toLowerCase().startsWith(label))).at(-1).values.at(-1))
    return { cash: await one(true), accrual: await one(false) }
  }
  const invoices = Object.fromEntries((await get('/api/invoices')).map((i) => [i.number, [cents(i.total), cents(i.balance)]]))
  writeFileSync(join(saved, 'totals.json'), JSON.stringify({ trial, netIncome: await last('ProfitAndLoss', 'net income'), totalAssets: await last('BalanceSheet', 'total assets'), invoices }, null, 1))
} finally { app.kill(); await ended }

const books = new DatabaseSync(join(work, 'data/practice/company.db'))
books.exec(`VACUUM INTO '${join(saved, 'company.db').replaceAll('\\', '/')}'`)
books.close()
// The one that comes with Windows makes .zip files.  The one in Git Bash doesn't.
execFileSync(process.platform === 'win32' ? join(process.env.SystemRoot, 'System32/tar.exe') : 'bsdtar', ['-a', '-cf', join(work, `${version}.zip`), '-C', saved, 'company.db', 'totals.json'])
copyFileSync(join(work, `${version}.zip`), join(here, `${version}.oldbooks`))
rmSync(work, { recursive: true, force: true })
console.log(`Saved ${version}.oldbooks.  Run the tests, then commit it.`)
