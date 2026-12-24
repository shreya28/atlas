// What people do on the site, against the whole production setup. Run it through run.sh.
// "usual": a steady 50 requests a second. "rising": up to 600 a second, to find where it gets slow.
import http from 'k6/http'
import { check, fail } from 'k6'
import exec from 'k6/execution'

const site = __ENV.SITE
const people = 50

// Share of the requests in per cent, name, and what to ask for.
const mix = [
  [6, 'front page', () => get('/')],
  [12, 'session', (p) => api('/auth/session', p)],
  [8, 'places first page', () => api('/destinations')],
  [6, 'places typed search', () => api('/destinations?q=' + encodeURIComponent(pick(['jaipr', 'beach', 'mountains', 'tokyo', 'old city'])))],
  [6, 'place suggestions', () => api('/destinations/suggestions?q=' + pick(['ja', 'par', 'kan', 'to']))],
  [8, 'one place', (p, d) => api('/destinations/' + pick(d.places))],
  [4, 'map all places', () => api('/map/places')],
  [3, 'map near a point', () => api('/map/near?lat=26.92&lon=75.82&radiusKm=50')],
  [10, 'feed of everyone', (p) => api('/community/feed', p)],
  [6, 'feed of people I follow', (p) => api('/community/feed/following', p)],
  [5, 'one post', (p, d) => api('/community/posts/' + pick(d.posts), p)],
  [4, 'comments', (p, d) => api(`/community/posts/${pick(d.posts)}/comments`, p)],
  [6, 'my trips', (p) => api('/trips', p)],
  [5, 'one trip', (p) => api('/trips/' + pick(p.trips), p)],
  [5, 'notifications', (p) => api('/notifications', p)],
  [2, 'statistics', (p) => api('/statistics', p)],
  [4, 'like a post', (p, d) => http.put(`${site}/api/v1/community/posts/${pick(d.posts)}/like`, null, { headers: { Cookie: p.cookie, 'X-XSRF-TOKEN': p.token }, tags: tags() })],
]
const names = mix.map((m) => m[1])
const total = mix.reduce((sum, m) => sum + m[0], 0)
let current

const steps = [100, 200, 300, 400, 500, 600]
const thresholds = {
  // What we promise ourselves for the usual load; the run fails when it is missed.
  'http_req_duration{scenario:usual}': ['p(95)<300', 'p(99)<1000'],
  'http_req_failed{scenario:usual}': ['rate<0.001'],
}
// k6 only keeps figures for a tag when it is named here.
for (const name of names) thresholds[`http_req_duration{scenario:usual,name:${name}}`] = ['p(95)<60000']
for (const rate of steps) {
  thresholds[`http_req_duration{step:${rate}}`] = ['p(95)<60000']
  thresholds[`http_req_failed{step:${rate}}`] = ['rate<=1']
  thresholds[`http_reqs{step:${rate}}`] = ['count>=0']
}

export const options = {
  insecureSkipTLSVerify: true,
  setupTimeout: '120s',
  summaryTrendStats: ['p(50)', 'p(95)', 'p(99)', 'max', 'count'],
  scenarios: {
    warm: { executor: 'constant-arrival-rate', rate: 30, duration: '15s', preAllocatedVUs: 50, exec: 'visit' },
    usual: { executor: 'constant-arrival-rate', rate: 50, duration: '90s', startTime: '15s', preAllocatedVUs: 100, exec: 'visit' },
    ...Object.fromEntries(steps.map((rate, i) => [`rising_${rate}`, { executor: 'constant-arrival-rate', rate, duration: '20s', startTime: `${110 + i * 22}s`, gracefulStop: '2s', preAllocatedVUs: 200, maxVUs: 400, exec: 'visit', tags: { step: String(rate) } }])),
  },
  thresholds,
}

const pick = (list) => list[Math.floor(Math.random() * list.length)]
const tags = () => ({ name: current })
const get = (path, p) => http.get(site + path, { headers: p ? { Cookie: p.cookie } : {}, tags: tags() })
const api = (path, p) => get('/api/v1' + path, p)

export function setup() {
  current = 'setup'
  const places = api('/destinations').json('items').map((d) => d.slug)
  const signedIn = []
  for (let n = 1; n <= people; n++) {
    const jar = http.cookieJar()
    jar.clear(site)
    const token = () => http.get(`${site}/api/v1/auth/csrf`).json('token')
    const answer = http.post(`${site}/api/v1/auth/sign-in`, JSON.stringify({ email: `load${n}@example.com`, password: __ENV.PASSWORD, rememberMe: true }), { headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': token() } })
    if (answer.status >= 300) fail(`sign-in answered ${answer.status}`)
    const own = token()
    const cookie = Object.entries(jar.cookiesForURL(site)).map(([k, v]) => `${k}=${v[0]}`).join('; ')
    const trips = http.get(`${site}/api/v1/trips`).json()
    signedIn.push({ cookie, token: own, trips: (trips.items ?? trips).slice(0, 20).map((t) => t.id) })
    jar.clear(site)
  }
  const posts = api('/community/feed', signedIn[0]).json('items').map((x) => x.id)
  if (!places.length || !posts.length || !signedIn[0].trips.length) fail('no data to ask for')
  return { places, posts, signedIn }
}

export function visit(data) {
  http.cookieJar().clear(site)
  let at = Math.random() * total
  const [, name, ask] = mix.find((m) => (at -= m[0]) < 0) ?? mix[0]
  current = name
  const answer = ask(data.signedIn[exec.scenario.iterationInTest % data.signedIn.length], data)
  check(answer, { 'answered well': (r) => r.status >= 200 && r.status < 300 })
}

export function handleSummary(data) {
  const ms = (v) => (v === undefined ? '-' : v < 10 ? v.toFixed(1) : v.toFixed(0))
  const row = (label, key) => {
    const v = data.metrics[key]?.values
    return v ? `| ${label} | ${v.count ?? '-'} | ${ms(v['p(50)'])} | ${ms(v['p(95)'])} | ${ms(v['p(99)'])} | ${ms(v.max)} |` : `| ${label} | none | | | | |`
  }
  const failed = (key) => `${((data.metrics[key]?.values.rate ?? 0) * 100).toFixed(2)}%`
  const lines = [
    '### Usual load: 50 requests a second for 90 seconds', '',
    `Failed: ${failed('http_req_failed{scenario:usual}')}`, '',
    '| Request | Count | P50 ms | P95 ms | P99 ms | Longest ms |', '|---|---|---|---|---|---|',
    row('**All**', 'http_req_duration{scenario:usual}'),
    ...names.map((n) => row(n, `http_req_duration{scenario:usual,name:${n}}`)), '',
    '### Rising load: 20 seconds each', '',
    '| Asked for, per second | Answered, per second | Failed | P50 ms | P95 ms | P99 ms |', '|---|---|---|---|---|---|',
    ...steps.map((s) => {
      const v = data.metrics[`http_req_duration{step:${s}}`]?.values ?? {}
      return `| ${s} | ${((data.metrics[`http_reqs{step:${s}}`]?.values.count ?? 0) / 20).toFixed(0)} | ${failed(`http_req_failed{step:${s}}`)} | ${ms(v['p(50)'])} | ${ms(v['p(95)'])} | ${ms(v['p(99)'])} |`
    }), '',
  ]
  return { stdout: lines.join('\n') + '\n', '/out/load.md': lines.join('\n') + '\n', '/out/load.json': JSON.stringify(data) }
}
