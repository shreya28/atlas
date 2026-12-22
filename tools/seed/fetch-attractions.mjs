// Finds notable sights near each catalogue place on Wikidata (CC0) and writes them for Atlas to seed.
// A sight qualifies when its Wikidata item has coordinates within the search radius, is one of the
// kinds below, and has articles in at least MIN_SITELINKS Wikipedias (a rough, honest notability bar).
// Usage (repo root): node tools/seed/fetch-attractions.mjs [--refresh]
// Places already in the output are kept unless --refresh. Review the diff before committing.
// Sends only place coordinates to Wikidata; no personal data.
import { existsSync, readFileSync, writeFileSync } from 'node:fs'

const dir = 'src/Modules/Atlas.Modules.Destinations/Seed'
const editorial = JSON.parse(readFileSync(`${dir}/catalogue.editorial.json`, 'utf8'))
const facts = JSON.parse(readFileSync(`${dir}/catalogue.wikidata.json`, 'utf8'))
const outFile = `${dir}/catalogue.attractions.json`
const UA = { 'User-Agent': 'AtlasSeedTool/0.1 (development data import)', Accept: 'application/sparql-results+json' }
const sleep = (ms) => new Promise((r) => setTimeout(r, ms))
const PER_PLACE = 8
const MIN_SITELINKS = 4

// Wikidata class → Atlas kind. Listed in priority order: an item in several classes takes the first.
const classes = {
  museum: ['Q33506', 'Q207694', 'Q16735822', 'Q1007870', 'Q2772772'],
  worship: ['Q842402', 'Q5393308', 'Q16970', 'Q2977', 'Q32815', 'Q697295', 'Q1407099', 'Q845945', 'Q44613', 'Q163687', 'Q44539', 'Q1370598', 'Q24398318', 'Q160742'],
  historic: ['Q23413', 'Q16560', 'Q57821', 'Q57831', 'Q839954', 'Q109607', 'Q4989906', 'Q5003624', 'Q162875', 'Q82117', 'Q1081138', 'Q12518', 'Q751876'],
  nature: ['Q22698', 'Q22746', 'Q167346', 'Q46169', 'Q1107656', 'Q43501', 'Q34038', 'Q40080', 'Q23397', 'Q8502', 'Q179049', 'Q35509', 'Q39816', 'Q54050', 'Q207326'],
  landmark: ['Q174782', 'Q12280', 'Q37654', 'Q6017969', 'Q11303', 'Q2319498', 'Q570116', 'Q194195', 'Q1440300', 'Q811979'],
}
const kindOf = new Map(Object.entries(classes).flatMap(([kind, ids]) => ids.map((id) => [id, kind])))
const kindRank = Object.keys(classes)

/** Runs a query; returns null when it times out (dense areas hit the query limit) or keeps failing. */
async function sparql(query) {
  const url = `https://query.wikidata.org/sparql?format=json&query=${encodeURIComponent(query)}`
  for (let attempt = 1; attempt <= 4; attempt++) {
    try {
      const res = await fetch(url, { headers: UA, signal: AbortSignal.timeout(90_000) })
      if (res.ok) return (await res.json()).results.bindings
      if (res.status !== 429 && res.status < 500) throw new Error(`SPARQL ${res.status}`)
      // The server's own query limit: too big for this radius, so let the caller shrink it rather than retry.
      if (res.status >= 500 && (await res.text()).includes('TimeoutException')) return null
      const retryAfter = Number(res.headers.get('retry-after'))
      await sleep(retryAfter > 0 ? retryAfter * 1000 : 3000 * 2 ** attempt)
    } catch (error) {
      if (String(error).includes('SPARQL 4')) throw error
      console.log(`  attempt ${attempt} failed: ${error.cause?.code ?? error.name ?? error}`)
      if (error.name === 'TimeoutError') return null // same reasoning: a smaller radius, not the same query again
      await sleep(3000 * 2 ** attempt)
    }
  }
  return null
}

const radiusKm = (kind) => (kind === 'city' || kind === 'town' ? 15 : 40)
const point = (wkt) => {
  const [lon, lat] = wkt.replace(/^Point\(|\)$/g, '').split(' ').map(Number)
  return { latitude: Math.round(lat * 1e5) / 1e5, longitude: Math.round(lon * 1e5) / 1e5 }
}

// Two steps keep dense cities under the query limit: candidates first (no labels), then English labels for the best.
const query = (f, radius) => `
    SELECT ?item ?coord ?sitelinks ?class WHERE {
      SERVICE wikibase:around {
        ?item wdt:P625 ?coord.
        bd:serviceParam wikibase:center "Point(${f.longitude} ${f.latitude})"^^geo:wktLiteral; wikibase:radius "${radius}".
      }
      ?item wdt:P31 ?class. VALUES ?class { ${[...kindOf.keys()].map((q) => `wd:${q}`).join(' ')} }
      ?item wikibase:sitelinks ?sitelinks. FILTER(?sitelinks >= ${MIN_SITELINKS})
    } ORDER BY DESC(?sitelinks) LIMIT 300`

const labelQuery = (qids) => `
    SELECT ?item ?label ?description WHERE {
      VALUES ?item { ${qids.map((q) => `wd:${q}`).join(' ')} }
      ?item rdfs:label ?label. FILTER(LANG(?label) = "en")
      OPTIONAL { ?item schema:description ?description. FILTER(LANG(?description) = "en") }
    }`

const previous = !process.argv.includes('--refresh') && existsSync(outFile) ? JSON.parse(readFileSync(outFile, 'utf8')).attractions : []
const done = new Set(previous.map((a) => a.destination))
const attractions = [...previous]
const destinationQids = new Set(facts.destinations.map((d) => d.qid))
const taken = new Set(previous.map((a) => a.qid))

for (const place of editorial.destinations) {
  if (done.has(place.slug)) continue
  const f = facts.destinations.find((d) => d.slug === place.slug)
  let rows = null
  for (let radius = radiusKm(place.kind); rows === null && radius >= 1; radius /= 2) rows = await sparql(query(f, radius))
  if (rows === null) {
    console.log(`${place.slug}: SKIPPED, Wikidata did not answer (run again to retry)`)
    continue
  }

  const byItem = new Map()
  for (const r of rows) {
    const qid = r.item.value.split('/').pop()
    const kind = kindOf.get(r.class.value.split('/').pop())
    const existing = byItem.get(qid)
    if (existing) {
      if (kindRank.indexOf(kind) < kindRank.indexOf(existing.kind)) existing.kind = kind
      continue
    }
    byItem.set(qid, { qid, kind, sitelinks: Number(r.sitelinks.value), ...point(r.coord.value) })
  }
  // Skip catalogue places themselves and sights already used by a nearby place; then take the best 40 to label.
  const candidates = [...byItem.values()]
    .filter((a) => !destinationQids.has(a.qid) && !taken.has(a.qid))
    .sort((a, b) => b.sitelinks - a.sitelinks)
    .slice(0, 40)
  const labels = candidates.length ? await sparql(labelQuery(candidates.map((a) => a.qid))) : []
  if (labels === null) {
    console.log(`${place.slug}: SKIPPED, labels did not load (run again to retry)`)
    continue
  }
  const text = new Map(labels.map((l) => [l.item.value.split('/').pop(), { name: l.label.value, description: l.description?.value ?? null }]))
  const picked = candidates
    .filter((a) => text.has(a.qid) && !/^Q\d+$/.test(text.get(a.qid).name))
    .map((a) => ({ ...a, ...text.get(a.qid) }))
    .slice(0, PER_PLACE)
  for (const a of picked) {
    taken.add(a.qid)
    attractions.push({ destination: place.slug, qid: a.qid, name: a.name, description: a.description, kind: a.kind, latitude: a.latitude, longitude: a.longitude })
  }
  console.log(`${place.slug}: ${picked.length}`)
  writeFileSync(outFile, JSON.stringify({ source: 'Wikidata', licence: 'CC0 1.0', url: 'https://www.wikidata.org', attractions }, null, 2) + '\n')
  await sleep(1500)
}
console.log(`Total: ${attractions.length}`)
