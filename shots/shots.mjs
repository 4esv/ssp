import { chromium } from 'playwright'
import http from 'node:http'
import fs from 'node:fs'
import path from 'node:path'
const [root, out] = process.argv.slice(2)
fs.mkdirSync(out, { recursive: true })
const log = []
const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.wasm': 'application/wasm', '.json': 'application/json', '.mp3': 'audio/mpeg', '.png': 'image/png' }
http.createServer((q, r) => {
  let f = path.join(root, decodeURIComponent(new URL(q.url, 'http://x').pathname))
  if (!fs.existsSync(f) || fs.statSync(f).isDirectory()) f = fs.existsSync(f + '/index.html') && !path.extname(f) ? f + '/index.html' : path.join(root, 'index.html')
  r.writeHead(200, { 'content-type': types[path.extname(f)] ?? 'application/octet-stream', 'cross-origin-opener-policy': 'same-origin', 'cross-origin-embedder-policy': 'credentialless' })
  fs.createReadStream(f).pipe(r)
}).listen(5099)
const base = 'http://127.0.0.1:5099/'
const browser = await chromium.launch()
const sizes = { laptop: { width: 1440, height: 900 }, phone: { width: 390, height: 844, touch: true }, tablet: { width: 1024, height: 768 } }
const steps = JSON.parse(fs.readFileSync(new URL('./steps.json', import.meta.url)))
await Promise.all(steps.map(async (s) => {
  const z = sizes[s.size ?? 'laptop']
  const ctx = await browser.newContext({ viewport: { width: z.width, height: z.height }, isMobile: !!z.touch, hasTouch: !!z.touch, colorScheme: s.dark ? 'dark' : 'light', deviceScaleFactor: s.scale ?? 1 })
  const page = await ctx.newPage()
  page.on('pageerror', (e) => log.push(`${s.name}: ${e.message}`))
  page.on('console', (m) => m.type() === 'error' && log.push(`${s.name}: ${m.text()}`))
  try {
    if (s.block) await page.route(/_framework/, (r) => r.abort())
    await page.goto(base + s.path)
    if (s.wait) await page.locator(s.wait).first().waitFor({ timeout: 60000 })
    for (const a of s.do ?? []) {
      if (a.click) await page.locator(a.click).first().click({ timeout: 15000 })
      if (a.key) await page.keyboard.press(a.key)
      if (a.wait) await page.waitForTimeout(a.wait)
      if (a.eval) log.push(`${s.name}: ${JSON.stringify(await page.evaluate(a.eval))}`)
    }
    await page.evaluate(() => document.fonts.ready)
    if (s.full) { await page.evaluate(async () => { for (let y = 0; y < document.body.scrollHeight; y += 600) { scrollTo(0, y); await new Promise((r) => setTimeout(r, 60)) } scrollTo(0, 0) }) }
    await page.waitForTimeout(400)
    log.push(`${s.name}: wide ${await page.evaluate(() => document.documentElement.scrollWidth + '/' + innerWidth)}`)
  } catch (e) { log.push(`${s.name}: FAILED ${e.message.slice(0, 300)}`) }
  await page.screenshot({ path: `${out}/${s.name}.png`, fullPage: !!s.full })
  await ctx.close()
}))
fs.writeFileSync(`${out}/log.txt`, log.join('\n'))
await browser.close()
process.exit(0)
