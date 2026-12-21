// Resolves the editorial catalogue against Wikidata (CC0) and writes the facts Atlas seeds:
// coordinates, country and population, each tied to its Wikidata item id so it can be re-checked.
// Usage (repo root): node tools/seed/fetch-wikidata.mjs
// Only places missing from the output are looked up; pass --refresh to look everything up again.
// Review the diff before committing. No personal data is sent.
import { existsSync, readFileSync, writeFileSync } from 'node:fs'

const dir = 'src/Modules/Atlas.Modules.Destinations/Seed'
const editorial = JSON.parse(readFileSync(`${dir}/catalogue.editorial.json`, 'utf8'))
const UA = { 'User-Agent': 'AtlasSeedTool/0.1 (development data import)' }
const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

async function api(params) {
  const url = `https://www.wikidata.org/w/api.php?format=json&${new URLSearchParams(params)}`
  for (let attempt = 1; ; attempt++) {
    const res = await fetch(url, { headers: UA })
    if (res.ok) return res.json()
    if (attempt === 6) throw new Error(`${res.status} for ${url}`)
    // Be a polite client: honour Retry-After, otherwise back off exponentially.
    const retryAfter = Number(res.headers.get('retry-after'))
    await sleep(retryAfter > 0 ? retryAfter * 1000 : 2000 * 2 ** attempt)
  }
}

async function sparql(query) {
  const res = await fetch(`https://query.wikidata.org/sparql?format=json&query=${encodeURIComponent(query)}`, { headers: UA })
  if (!res.ok) throw new Error(`SPARQL ${res.status}`)
  return (await res.json()).results.bindings
}

/** Best statement: preferred rank first, then the most recent "point in time" (P585). */
function best(claims = []) {
  const usable = claims.filter((c) => c.rank !== 'deprecated' && c.mainsnak.datavalue)
  const preferred = usable.filter((c) => c.rank === 'preferred')
  const pool = preferred.length ? preferred : usable
  const year = (c) => Number(c.qualifiers?.P585?.[0]?.datavalue?.value?.time?.slice(1, 5) ?? 0)
  return [...pool].sort((a, b) => year(b) - year(a))[0]
}

// ---- Countries ----
const codes = [...new Set(editorial.destinations.map((d) => d.country))]
const rows = await sparql(`
  SELECT ?c ?code ?label ?currency WHERE {
    VALUES ?code { ${codes.map((c) => `"${c}"`).join(' ')} }
    ?c wdt:P297 ?code; wdt:P31 wd:Q6256.
    ?c rdfs:label ?label. FILTER(LANG(?label) = "en")
    OPTIONAL { ?c p:P38 ?cs. ?cs ps:P38 ?cur. ?cur wdt:P498 ?currency. FILTER NOT EXISTS { ?cs pq:P582 ?end } }
  }`)
const countries = new Map()
for (const r of rows) {
  const code = r.code.value
  const existing = countries.get(code)
  if (existing && !existing.currency && /^[A-Z]{3}$/.test(r.currency?.value ?? '')) existing.currency = r.currency.value
  if (!existing) countries.set(code, { code, qid: r.c.value.split('/').pop(), name: r.label.value, currency: /^[A-Z]{3}$/.test(r.currency?.value ?? '') ? r.currency.value : null })
}
const missingCountries = codes.filter((c) => !countries.has(c))
if (missingCountries.length) throw new Error(`Countries not resolved: ${missingCountries.join(', ')}`)

// ---- Destinations ----
const outFile = `${dir}/catalogue.wikidata.json`
const known = new Map(
  !process.argv.includes('--refresh') && existsSync(outFile)
    ? JSON.parse(readFileSync(outFile, 'utf8')).destinations.map((d) => [d.slug, d])
    : [],
)
const destinations = []
const problems = []
for (const d of editorial.destinations) {
  if (known.has(d.slug) && (!d.qid || known.get(d.slug).qid === d.qid)) { destinations.push(known.get(d.slug)); continue }
  const country = countries.get(d.country)
  // A pinned item id wins over search, for names a district, province or emirate shares.
  const ids = d.qid
    ? [d.qid]
    : (await api({ action: 'wbsearchentities', search: d.search, language: 'en', type: 'item', limit: '50' })).search.map((s) => s.id)
  if (!ids.length) { problems.push(`${d.slug}: no search results`); continue }
  const entities = (await api({ action: 'wbgetentities', ids: ids.join('|'), props: 'claims|labels', languages: 'en' })).entities
  const match = ids.map((id) => entities[id]).find((e) => {
    const inCountry = (e.claims.P17 ?? []).some((c) => c.mainsnak.datavalue?.value?.id === country.qid)
    return inCountry && best(e.claims.P625)
  })
  if (!match) { problems.push(`${d.slug}: no candidate in ${d.country} with coordinates`); continue }
  const coord = best(match.claims.P625).mainsnak.datavalue.value
  destinations.push({
    slug: d.slug,
    qid: match.id,
    label: match.labels.en?.value ?? d.name,
    latitude: Number(coord.latitude.toFixed(5)),
    longitude: Number(coord.longitude.toFixed(5)),
  })
  await sleep(1000)
}

if (problems.length) { console.error(problems.join('\n')); process.exitCode = 1 }
writeFileSync(outFile, JSON.stringify({
  source: 'Wikidata', sourceUrl: 'https://www.wikidata.org', licence: 'CC0 1.0',
  fetchedOn: new Date().toISOString().slice(0, 10),
  countries: [...countries.values()].sort((a, b) => a.code.localeCompare(b.code)),
  destinations,
}, null, 2) + '\n')
console.log(`countries ${countries.size}, destinations ${destinations.length}/${editorial.destinations.length}`)
