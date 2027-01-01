// Opens every page of the practice company in Safari, and looks for anything wrong.  Only for a throwaway Mac.
//   node installer/mac/safari.mjs http://localhost:5186 [folder for pictures]
import { execFileSync, spawn } from 'node:child_process'
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs'
const [site, pictures] = process.argv.slice(2)
if (!process.env.CI) throw new Error('This turns on remote control of Safari, so it only runs in CI.')
const driverPort = 4444
const wait = (ms) => new Promise((done) => setTimeout(done, ms))

// Every page in the app, from the app itself, so a new one can't be forgotten.
const routes = [...readFileSync(new URL('../../web/src/App.tsx', import.meta.url), 'utf8').matchAll(/(?:page|formPage|byId)\('([^']+)'/g)].map((m) => m[1])
const get = async (path) => (await fetch(site + path)).json()
const first = async (path, pick = (x) => x) => pick(await get(path))?.[0]
const reports = JSON.parse(readFileSync(new URL('../../web/api/openapi.json', import.meta.url), 'utf8')).components.schemas.ReportKind.enum.filter((k) => k !== 'YourOwn')
const ids = {
  invoices: (await first('/api/invoices')).id, estimates: (await first('/api/estimates')).id, payments: (await first('/api/payments')).id,
  expenses: (await first('/api/expenses')).id, projects: (await first('/api/projects')).id, bills: (await first('/api/bills')).id,
}
const pages = [...routes.filter((r) => !r.includes('$')), ...routes.filter((r) => r.includes('$id') && ids[r.split('/')[1]]).map((r) => r.replace('$id', ids[r.split('/')[1]])), ...reports.map((k) => `/reports/${k}`)]
if (pages.length < 90) throw new Error(`Only ${pages.length} pages were found.`)

// The app opened Safari earlier, and one that's already running can't be controlled.
const closeSafari = async () => { try { execFileSync('killall', ['Safari'], { stdio: 'ignore' }) } catch { /* it wasn't running */ } await wait(3000) }
await closeSafari()
const driver = spawn('safaridriver', ['-p', String(driverPort)], { stdio: 'inherit' })
await wait(1000)
const command = async (method, path, body) => {
  const answer = await (await fetch(`http://localhost:${driverPort}${path}`, { method, headers: { 'Content-Type': 'application/json' }, body: body && JSON.stringify(body) })).json()
  if (answer.value?.error) throw new Error(`${answer.value.error}: ${answer.value.message}`)
  return answer.value
}
const problems = []
try {
  let session
  for (let i = 0; !session; i++) { try { session = (await command('POST', '/session', { capabilities: { alwaysMatch: { browserName: 'safari' } } })).sessionId } catch (e) { console.log(`Safari didn't start: ${e.message}`); if (i >= 3) throw e; await closeSafari() } }
  const run = (script) => command('POST', `/session/${session}/execute/sync`, { script, args: [] })
  await command('POST', `/session/${session}/window/rect`, { width: 1280, height: 900 })
  if (pictures) mkdirSync(pictures, { recursive: true })
  // Starts the app once, and then moves around inside it, which is quicker and is what people do.
  await command('POST', `/session/${session}/url`, { url: site + '/' })
  await run(`window.problems = []; addEventListener('error', (e) => problems.push(e.message)); addEventListener('unhandledrejection', (e) => problems.push(String(e.reason))); const old = console.error; console.error = (...a) => { problems.push(a.map(String).join(' ')); old(...a) }`)
  for (const path of pages) {
    await run(`window.problems.length = 0; history.pushState(null, '', ${JSON.stringify(path)}); dispatchEvent(new PopStateEvent('popstate'))`)
    let now
    for (let i = 0; i < 40; i++) {
      await wait(100)
      now = await run(`const main = document.querySelector('main'); return { path: location.pathname, heading: main?.querySelector('h1')?.textContent ?? '', text: main?.innerText ?? '', wide: document.documentElement.scrollWidth - innerWidth, alert: [...document.querySelectorAll('[role=alert]')].map((e) => e.innerText).join(' '), busy: !!main?.querySelector('[aria-busy=true]'), problems: [...window.problems] }`)
      if (now.heading && !now.busy && !/^Loading/m.test(now.text)) break
    }
    const wrong = [!now.heading && 'has no heading', /Something went wrong|That page doesn't exist/.test(now.text) && 'shows an error', now.wide > 2 && `is ${now.wide} pixels too wide`, ...now.problems].filter(Boolean)
    if (wrong.length) problems.push(`${path}: ${wrong.join('; ')}`)
    if (pictures && ['/', '/invoices', `/invoices/${ids.invoices}`, '/reports/ProfitAndLoss', '/time', '/settings'].includes(path) || pictures && wrong.length)
      writeFileSync(`${pictures}/${path.replaceAll('/', '_') || 'home'}.png`, Buffer.from(await command('GET', `/session/${session}/screenshot`), 'base64'))
  }
  await command('DELETE', `/session/${session}`)
} finally { driver.kill() }
for (const p of problems) console.log(`FAILED  ${p}`)
console.log(`${problems.length ? 'FAILED' : 'ok   '} ${pages.length - problems.length} of ${pages.length} pages work in Safari`)
process.exit(problems.length ? 1 : 0)
