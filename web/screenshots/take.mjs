// Takes every picture in docs/images again:  npm run screenshots
// Uses only made-up companies, in a throwaway folder, so none of your own data can appear.  Needs Windows and Microsoft Edge.
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs'
import { createServer } from 'node:http'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import puppeteer from 'puppeteer-core'

const web = resolve(import.meta.dirname, '..'), server = resolve(web, '../src/SmartLedger.Server'), out = resolve(web, '../docs/images')
const only = process.argv.slice(2) // names, to retake just a few
const port = 5143
let url = 'http://localhost:5144'
const data = mkdtempSync(join(tmpdir(), 'smart-ledger-pictures-'))
mkdirSync(out, { recursive: true })
const app = spawn('dotnet', ['bin/Debug/net10.0/SmartLedger.Server.dll'], { cwd: server, stdio: 'ignore', env: { ...process.env, SmartLedger__DataPath: data, SmartLedger__Port: String(port), SmartLedger__PracticePort: '5144', SmartLedger__UpdatesUrl: 'off', SmartLedger__AllowMadeUpBank: 'true' } })
let browser
try {
  for (let i = 0; ; i++) { try { if ((await fetch(`${url}/api/practice`)).ok) break } catch { /* still starting */ } if (i > 120) throw new Error('Smart Ledger didn\'t start.'); await wait(500) }
  browser = await puppeteer.launch({ executablePath: ['C:/Program Files (x86)', 'C:/Program Files'].map((f) => `${f}/Microsoft/Edge/Application/msedge.exe`).find(existsSync), headless: true, defaultViewport: { width: 1280, height: 800, deviceScaleFactor: 1.5 } })
  const p = await browser.newPage()
  p.setDefaultTimeout(15000)
  await p.goto(url)
  const get = (path) => p.evaluate(async (u) => (await fetch(u)).json(), path)
  const send = (method, path, body) => p.evaluate(async (m, u, b) => {
    const token = (await (await fetch('/api/session')).json()).token
    const r = await fetch(u, { method: m, headers: { 'Content-Type': 'application/json', 'X-SmartLedger-Token': token }, body: JSON.stringify(b) })
    const text = await r.text(); if (!r.ok) throw new Error(`${u}: ${text}`); return text ? JSON.parse(text) : null
  }, method, path, body)
  const see = (text) => p.waitForFunction((t) => document.body.innerText.replace(/\s+/g, ' ').includes(t), {}, text)
  const press = async (text) => (await p.waitForSelector(`::-p-xpath(//main//*[self::button or self::a][contains(normalize-space(),"${text}")])`)).click()
  const field = async (label) => { const id = await (await p.waitForFunction((l) => [...document.querySelectorAll('label')].find((x) => x.textContent.trim().startsWith(l))?.htmlFor, {}, label)).jsonValue(); return p.$(`[id="${id}"]`) }
  const pick = async (label, text) => { const h = await field(label); await p.waitForFunction((s, t) => [...s.options].some((o) => o.text.includes(t)), {}, h, text); await h.select(await h.evaluate((s, t) => [...s.options].find((o) => o.text.includes(t)).value, text)) }
  const date = async (label, value) => (await field(label)).evaluate((e, v) => { Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(e, v); e.dispatchEvent(new Event('input', { bubbles: true })) }, value)
  const go = async (path, text) => { await p.goto(url + path); await see(text) }
  const take = async (name, top) => {
    // The practice banner says none of it is real.  The guide says so too, so it's left out of the pictures.
    await p.evaluate((t) => { [...document.querySelectorAll('p')].find((x) => x.textContent.startsWith('Practice company.'))?.parentElement?.remove(); document.activeElement?.blur(); if (t) [...document.querySelectorAll('h1,h2')].find((h) => h.textContent.includes(t))?.scrollIntoView(); else window.scrollTo(0, 0) }, top)
    await p.mouse.move(0, 0); await wait(600)
    if (!only.length || only.includes(name)) { await p.screenshot({ path: join(out, `${name}.png`) }); console.log(`${name}.png`) }
  }

  const { statementDate: last, statementBalance } = await get('/api/practice')
  const year = last.slice(0, 4), month = `${last.slice(0, 7)}-01`
  const months = (n) => { const d = new Date(`${month}T00:00Z`); d.setUTCMonth(d.getUTCMonth() + n); return d.toISOString().slice(0, 10) }

  // Early in January there's no profit this year to show yet, so Home is taken as it looked when last month ended.
  const early = new Date().getMonth() === 0 && await p.evaluateOnNewDocument((day) => { const Real = Date, back = Real.now() - new Real(`${day}T12:00`).getTime(); window.Date = class extends Real { constructor(...a) { if (a.length) super(...a); else super(Real.now() - back) } static now() { return Real.now() - back } } }, last)
  await go('/', 'Things to try'); await see('Last six months'); await p.evaluate(() => [...document.querySelectorAll('h2')].find((h) => h.textContent === 'Things to try').closest('section').remove()); await take('home')
  if (early) await p.removeScriptToEvaluateOnNewDocument(early.identifier)

  const invoices = await get('/api/invoices')
  const invoice = invoices.find((i) => i.customerName === 'Summit Dental Group')
  await go(`/invoices/${invoice.id}`, 'Summit Dental Group'); await take('invoice')
  const pdf = join(data, 'invoice.pdf')
  writeFileSync(pdf, Buffer.from(await p.evaluate(async (u) => { const b = new Uint8Array(await (await fetch(u)).arrayBuffer()); let s = ''; for (const x of b) s += String.fromCharCode(x); return btoa(s) }, `/api/invoices/${invoice.id}/pdf`), 'base64'))
  if (!only.length || only.includes('invoice-pdf')) { execFileSync('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', join(import.meta.dirname, 'pdf-page.ps1'), '-Pdf', pdf, '-Png', join(out, 'invoice-pdf.png')], { stdio: ['ignore', 'inherit', 'inherit'] }); console.log('invoice-pdf.png') }

  await go('/settings/look', 'Layout'); await (await p.waitForSelector('::-p-xpath(//label[contains(., "Modern")]//input)')).click(); await p.waitForSelector('main iframe'); await p.setViewport({ width: 1280, height: 800, deviceScaleFactor: 1 }); await wait(3000); await take('look'); await p.setViewport({ width: 1280, height: 800, deviceScaleFactor: 1.5 })

  await go('/bank', 'MONTHLY SERVICE FEE'); await take('bank')
  await go('/bills', 'Tidewater Printing'); await press('Tidewater Printing'); await see('Left to pay'); await take('bill')
  await go('/payroll', 'Payroll'); await press('New pay run'); await see('Take-home pay'); await take('payroll')
  await go('/equipment', 'Office furniture'); await take('equipment')

  await go('/guide/bill', 'Bill a customer'); await pick('Customer', 'Cedar'); await press('Next'); await see('What are you billing for?'); await take('guide')
  await go('/bank', 'partway'); await (await p.waitForSelector('::-p-xpath(//button[normalize-space()="Stop"])')).click()

  await go('/start', 'Checking'); await take('starting-balances', 'Balances')

  // A small made-up export, dated before these books begin.
  const old = Number(year) - 3
  const entry = (n, type, day, name, lines) => lines.map(([account, debit, credit, memo], i) => i ? `"","","","","","","${name}","${memo}","${account}","${debit}","${credit}"` : `"","${n}","${type}","${day}/${old}","${n}","","${name}","${memo}","${account}","${debit}","${credit}"`).join('\n') + '\n'
  const journal = '"","Trans #","Type","Date","Num","Adj","Name","Memo","Account","Debit","Credit"\n'
    + ['Northside Clinic', 'Bayview Hotel', 'Elm Street Books'].map((c, i) => entry(101 + i, 'Invoice', `0${i + 2}/15`, c, [['Accounts Receivable', `${2400 + i * 350}.00`, '', ''], ['Consulting Income', '', `${2400 + i * 350}.00`, 'Consulting']])).join('')
    + entry(104, 'Check', '03/02', 'Lakeside Offices', [['Checking', '', '800.00', ''], ['Rent', '800.00', '', '']]) + entry(105, 'Credit Card Charge', '03/09', 'CloudDesk Software', [['Credit Card', '', '95.00', ''], ['Computer and Software', '95.00', '', '']])
    + entry(106, 'Transfer', '03/20', '', [['Checking', '', '500.00', ''], ['Savings', '500.00', '', '']])
  writeFileSync(join(data, 'journal.csv'), journal)
  // The practice books begin partway through a year, which rules this out, so it's shown in new ones.
  const practice = url
  url = `http://localhost:${port}`
  await p.goto(url); await send('POST', '/api/setup', { companyName: 'Harbor Lane Consulting', booksBegin: `${year}-01-01`, userName: 'owner', password: 'only for the pictures' })
  await go('/quickbooks', 'Easiest: a portable company file'); await (await p.waitForSelector('main input[type=file]')).uploadFile(join(data, 'journal.csv')); await see('will come in'); await take('quickbooks', '2.')
  // The example in the guide's section on tags.
  const mine = await get('/api/accounts'), at = (name) => mine.find((a) => a.name === name).id
  for (const name of ['Consulting', 'Training']) await send('POST', '/api/tags', { name })
  const tags = await get('/api/tags'), tagged = (name) => tags.find((t) => t.name === name).id
  await send('POST', '/api/customers', { name: 'Bayview Hotel', companyName: '', contactName: '', email: '', phone: '', billingAddress: '', notes: '', termId: null })
  await send('POST', '/api/invoices', { customerId: (await get('/api/customers'))[0].id, number: '', date: `${year}-01-05`, dueDate: `${year}-02-04`, termName: '', billTo: '', message: '', taxPercent: 0, lines: [['Team course', 4000, 'Training'], ['Planning work', 10000, 'Consulting']].map(([description, rate, tag]) => ({ serviceId: null, description, quantity: 1, rate, accountId: at('Consulting Income'), taxable: false, tagId: tagged(tag) })) })
  for (const [name, amount, tag] of [['Rent', 500, 'Training'], ['Computer and Software', 300]]) await send('POST', '/api/expenses', { date: `${year}-01-06`, vendorId: null, accountId: at('Checking'), isRefund: false, reference: '', memo: '', lines: [{ accountId: at(name), description: '', amount, tagId: tag ? tagged(tag) : null }] })
  await go('/reports/ProfitAndLoss', 'Compare with'); await date('From', `${year}-01-01`); await date('To', `${year}-01-31`); await pick('Count income', 'accrual'); await pick('Compare with', 'Each tag'); await see('No tag'); await take('tags')

  // A loan partway through, with a statement that's a little off.
  await send('POST', '/api/vendors', { name: 'Keystone Credit Union', email: '', phone: '', address: '', notes: '', accountId: null, is1099: false, isActive: true })
  const ago = (n) => { const d = new Date(`${new Date().getFullYear()}-${String(new Date().getMonth() + 1).padStart(2, '0')}-01T00:00Z`); d.setUTCMonth(d.getUTCMonth() - n); return d.toISOString().slice(0, 10) }
  const van = (await send('POST', '/api/loans', { name: 'Van loan', accountId: null, interestAccountId: at('Interest Expense'), paidFromAccountId: at('Checking'), vendorId: (await get('/api/vendors')).at(-1).id, payment: 520, rate: 6.5, interestBy: 'Monthly', nextDue: ago(2), notes: '', start: { date: ago(3), amount: 24000, accountId: at('Furniture and Equipment') } })).summary.id
  for (const day of [ago(2), ago(1)]) await send('POST', `/api/loans/${van}/payments`, { date: day, paidFromAccountId: at('Checking'), amount: 520, interest: (await get(`/api/loans/${van}/split?date=${day}&amount=520`)).interest, reference: '', memo: '' })
  const loan = await get(`/api/loans/${van}`)
  await send('POST', `/api/loans/${van}/statement`, { date: ago(1), owed: Math.round(loan.summary.owed * 100 + 135) / 100, version: loan.input.version })
  await go(`/loans/${van}`, 'more than your books show'); await take('loan')

  for (const [on, name, prints] of [['Customer', 'Vendor number', true], ['Project', 'Contract number', true], ['Invoice', 'Department', false]]) await send('POST', '/api/own-fields', { on, name, prints, isActive: true })
  await go('/settings', 'Contract number'); await take('own-fields', 'Your own fields')

  // Excel can't be used here, so the reply to a made-up workbook is given to the page directly.
  await p.goto(`${url}/accountant`); const cost = 1840
  await p.evaluate((reply) => { const real = window.fetch; window.fetch = (u, o) => (String(u.url ?? u).endsWith('/api/accountant/changes') ? Promise.resolve(new Response(JSON.stringify(reply), { status: 200, headers: { 'Content-Type': 'application/json' } })) : real(u, o)) }, {
    yearEnd: `${year - 1}-12-31`, madeAt: `${year}-01-05T15:00:00Z`, otherCompany: '', since: [], newQuestions: 0,
    entries: [{ name: '1', state: 'Ready', date: `${year - 1}-12-31`, memo: 'Depreciation for the year', problem: '', isLocked: false, lines: [{ accountId: at('Depreciation'), debit: cost, credit: 0, memo: '' }, { accountId: at('Accumulated Depreciation'), debit: 0, credit: cost, memo: '' }],
      effect: [{ accountId: at('Depreciation'), accountName: 'Depreciation', explanation: `Spending in Depreciation goes up $${cost.toLocaleString('en-US')}.00`, debit: cost, credit: 0 }, { accountId: at('Accumulated Depreciation'), accountName: 'Accumulated Depreciation', explanation: `Accumulated Depreciation goes down $${cost.toLocaleString('en-US')}.00`, debit: 0, credit: cost }] }],
  })
  writeFileSync(join(data, 'changes.xlsx'), 'made up'); await (await p.waitForSelector('main input[type=file]')).uploadFile(join(data, 'changes.xlsx')); await see('Add to my books'); await take('accountant')

  // Old books with a charge in them twice.
  writeFileSync(join(data, 'old-books.csv'), journal + [107, 108].map((n) => entry(n, 'Credit Card Charge', '04/09', 'Corner Cafe', [['Credit Card', '', '46.50', ''], ['Meals', '46.50', '', '']])).join(''))
  await go('/quickbooks', 'Easiest: a portable company file'); await (await p.waitForSelector('main input[type=file]')).uploadFile(join(data, 'old-books.csv')); await see('will come in')
  await (await p.waitForSelector('::-p-xpath(//button[starts-with(normalize-space(),"Import ")])')).click(); await see('Compare each year with QuickBooks')
  await go('/clean-up', 'Entries that look the same'); await take('clean-up')

  // A made-up bank on this computer stands in for SimpleFIN Bridge.
  const now = Math.floor(Date.now() / 1000)
  const bank = createServer((q, r) => {
    if (q.method === 'POST') return r.end(`http://a:b@localhost:${bank.address().port}/bank`)
    r.setHeader('Content-Type', 'application/json')
    r.end(JSON.stringify({ errlist: [], connections: [{ conn_id: 'B', name: 'Harbor Community Bank' }], accounts: [['1', 'Business Checking 4410', '18250.75'], ['2', 'Business Card 9027', '-412.60']].map(([id, name, balance]) => ({ id, conn_id: 'B', name, currency: 'USD', balance, 'balance-date': now, transactions: [] })) }))
  })
  await new Promise((r) => bank.listen(0, '127.0.0.1', r))
  await send('POST', '/api/bank/connection', { code: Buffer.from(`http://localhost:${bank.address().port}/claim`).toString('base64') })
  for (const f of (await get('/api/bank/connection')).accounts) await send('PUT', `/api/bank/connection/accounts/${f.id}`, { accountId: at(f.name.includes('Card') ? 'Credit Card' : 'Checking') })
  await send('POST', '/api/bank/connection/check', {})
  await go('/bank/connection', 'Where each account goes'); await take('bank-connection')
  bank.close()
  url = practice; await p.goto(url)

  // Sort what's left, so the reconciliation comes out even.
  const accounts = await get('/api/accounts'), of = (name) => accounts.find((a) => a.name === name).id
  for (const l of await get(`/api/bank/accounts/${of('Checking')}/lines?status=ToReview`))
    if (l.amount > 0) await send('POST', `/api/bank/lines/${l.id}/payment`, { customerId: invoice.customerId, applied: [{ invoiceId: invoice.id, amount: l.amount }] })
    else await send('POST', `/api/bank/lines/${l.id}/add`, { vendorId: null, memo: '', lines: [{ accountId: of(l.amount === -12 ? 'Bank and Processing Fees' : 'Meals'), description: '', amount: -l.amount }] })
  const work = await send('POST', '/api/reconciliations', { accountId: of('Checking'), statementDate: last, endingBalance: statementBalance })
  await go(`/reconcile/${work.id}`, 'Checking'); await take('reconcile')

  await go('/reports/ProfitAndLoss', 'Compare with'); await date('From', months(-2)); await date('To', last); await pick('Compare with', 'A year earlier'); await see('Net income'); await take('profit-and-loss')
  await go('/reports/YourOwn', 'Group by'); await date('From', months(-2)); await date('To', last); await wait(300); await pick('Group by', 'Customer'); await wait(300); await see('Summit Dental Group'); await take('design-report')
  await go('/reports/ProjectProfit', 'Dates'); await date('From', months(-2)); await date('To', last); await see('Festival planning'); await take('profit-by-project')
  await go('/reports/Budget', 'Dates'); await date('From', month); await date('To', last); await see('Computer and Software'); await take('budget')
  await go('/reports/TaxSummary', 'Dates'); await date('From', `${year}-01-01`); await date('To', `${year}-12-31`); await see('Officer'); await take('tax-summary')

  const written = (day) => new Date(`${month}T12:00Z`).toLocaleDateString('en-US', { month: 'long', timeZone: 'UTC' }) + ` ${day}, ${year}`
  // Two receipts drawn here, for charges the practice company has.
  await p.goto(url)
  for (const [name, ...lines] of [['clouddesk.png', 'CloudDesk Software', written(3), 'Team plan      120.00', 'Total      120.00'], ['corner-cafe.png', 'Corner Cafe', written(22), 'Lunch for two      46.50', 'Total      46.50']]) {
    const picture = await p.evaluate((text) => { const c = document.createElement('canvas'); c.width = 700; c.height = 860; const x = c.getContext('2d'); x.fillStyle = '#fff'; x.fillRect(0, 0, 700, 860); x.fillStyle = '#000'; x.font = '44px Arial'; text.forEach((t, i) => x.fillText(t, 50, 110 + i * 120)); return c.toDataURL('image/png').split(',')[1] }, lines)
    writeFileSync(join(data, name), Buffer.from(picture, 'base64'))
  }
  await go('/receipts', 'Charges without a receipt'); await (await p.waitForSelector('main input[type=file]')).uploadFile(join(data, 'clouddesk.png'), join(data, 'corner-cafe.png')); await p.waitForFunction(() => document.body.innerText.includes('2 receipts were added'), { timeout: 40000 }); await see('Suggested:'); await take('receipts')
} finally {
  await browser?.close()
  app.kill()
  await wait(1500)
  rmSync(data, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 })
}
function wait(ms) { return new Promise((r) => setTimeout(r, ms)) }
