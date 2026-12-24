# Implementation Status

_Last updated: 2026-12-24_

| Milestone | Status | Evidence |
|---|---|---|
| M0 Discovery & architecture | ✅ Complete (approved) | Docs and 10 ADRs in `docs/` (an eleventh came with M13) |
| M1 Foundation & design system | ✅ Complete, with one open item (below) | Test runs listed under "M1 verification log" |
| M2 Auth & profiles | ✅ Complete | Test runs listed under "M2 verification log" |
| M3 Destinations | ✅ Complete | Technical and feature audits under "M3 verification log" |
| M4 Maps & places | ✅ Complete | Technical and feature audits under "M4 verification log" |
| M5 My trips | ✅ Complete | Technical and feature audits under "M5 verification log" |
| AI-M1 Gateway contracts, registry, policy | ✅ Complete | Technical audit under "AI-M1 verification log" (no UI in this milestone) |
| AI-M2 Gemini adapter | ✅ Complete (live check passed) | Technical audit and live check under "AI-M2 verification log" |
| AI-M3 OpenRouter adapter | 🟡 Merged; the live check is still pending (needs an OpenRouter key) | "AI-M3 verification log" |
| AI-M4 Ollama adapter and local embeddings | ✅ Complete | "AI-M4 verification log" |
| AI-M6 Routing, fallback, circuit breaker, quotas, sharing | ✅ Complete | "AI-M6 verification log" |
| M6 AI trip planner | ✅ Complete | "M6 verification log" |
| AI-M5 Grok adapter | ✅ Complete; switched off, never called live | "AI-M5 verification log" |
| M7 Group travel and real-time | ✅ Complete | "M7 verification log" |
| M8 Budget and expenses | ✅ Complete | "M8 verification log" |
| M9 Travel journal and memories | ✅ Complete | "M9 verification log" |
| AI-M7 Search by words and meaning | ✅ Complete | "AI-M7 verification log" |
| M10 Community | ✅ Complete | "M10 verification log" |
| M11 Travel intelligence | ✅ Complete | "M11 verification log" |
| AI-M8 Bounded agents and trip assistant | ✅ Complete | "AI-M8 verification log" |
| M12 Statistics and achievements | ✅ Complete | "M12 verification log" |
| AI-M9 AI usage records, dashboard and evaluation | ✅ Complete | "AI-M9 verification log" |
| M13 Production engineering | ✅ Complete; not deployed anywhere | "M13 verification log" |
| M14 Performance and final quality | ✅ Complete | "M14 verification log" and "Final engineering report" |

## Final engineering report (2026-12-24)

**All milestones of the roadmap are built.** Atlas is not deployed anywhere and has no users. Every figure in this document comes from a test run named beside it.

| Area | State |
|---|---|
| Features | Accounts, destinations, map, trips, AI planner and assistant, groups, expenses, memories, search, community, travel outlook, statistics |
| Speed | At the usual load of 50 requests a second, 95 % answered within 10 ms and none failed. Keeps up with 400 a second on one four-core machine |
| Security | Our own review against OWASP ASVS 5.0 Level 1: [SECURITY_REVIEW.md](SECURITY_REVIEW.md). No independent audit or penetration test |
| Accessibility | Automatic checks: axe within the browser tests, Lighthouse on six pages. No test with people who use a screen reader |
| Operation | One server with Docker, encrypted backups, monitoring. Tried on clean machines in CI, never on a real server |

### Before real people use it

1. **Minimum age, launch regions, grievance officer and moderators:** marked `[CONFIRM]` in the app or documents.
2. **Legal review** of the privacy page and terms, India's DPDP Act included.
3. **Weather:** a paid plan or another provider for commercial use. It is off until then.
4. **A host, a domain, an email service, and a place elsewhere for the backups.**
5. **A penetration test** by someone else.
6. **Editorial review** of the destination texts.

Open but not blocking: the live check of OpenRouter (needs a key).

## M14 verification log (2026-12-24)

**Status: complete.**

### Load test

k6 against the whole production setup on one GitHub machine (Intel Xeon 8370C, 4 cores, 15 GB), which also ran k6 itself. Invented data: 10,000 people, 100,000 posts, 52,750 trips, about a million activities. A real network adds its own delay.

| Requests per second | Answered per second | P95 | Failed |
|---|---|---|---|
| 50, for 90 s (usual load) | 50 | 9.9 ms (P50 5.2, P99 11, slowest 25) | 0 of 4,501 |
| 100 | 100 | 12 ms | 0 |
| 200 | 200 | 14 ms | 0 |
| 300 | 300 | 21 ms | 0 |
| 400 | 400 | 39 ms (P99 155) | 0 |
| 500 | 468 | 2.0 s | 0 |
| 600 | 450 | 2.2 s | 0 |

At the usual load the API used about 200 MB of memory and PostgreSQL about 363 MB. A run on another type of processor (AMD EPYC 7763) gave nearly the same. The limit is between 400 and 500 requests a second, and beyond it Atlas gets slow without failing.

### Decisions (taken here, recorded for review)

1. **20 database connections, not 50.** With 50, the first run collapsed at 400 a second (191 answered) on an AMD EPYC 7763; with 20 the same type of processor answered all 400. More connections than the processor can serve only get in each other's way.
2. **No cache for destination pages.** They take about 3 ms.
3. **No new index.** No large table is read from end to end for a request. The dearest query at the usual load, the list of trips, takes under 2 ms.
4. **PostgreSQL's JIT stays on.** Without it one run was faster, but on a faster machine, so nothing was proven.
5. **Signing out ends the session on the server,** with a list of ended sessions in the database.
6. **.NET 10 and TypeScript 7.0 stay.** The next versions of both are out; .NET 10 has long-term support.

### Technical and feature audit

| Check | Where | Result |
|---|---|---|
| Unit, architecture and integration tests, against real PostgreSQL, storage and mail | CI | **769 passed**, 11 skipped (they need an AI key or a local AI model) |
| Migrations match the models | CI | Yes |
| Every browser test against the production setup: desktop, laptop, tablet, phone | CI | **472 passed**, one of them on its second try (below); 2 skipped at each size |
| Load test on the final server code | CI | Passed: none failed, P95 far below the limit of 300 ms |
| Whole setup from nothing, backup and restore, image scan | CI | Passed |
| Website: types, lint, unit tests, build | CI | Passed |
| Known vulnerabilities in packages | `npm audit`, `dotnet list package --vulnerable` | None |
| Security, 70 requirements | By hand | [SECURITY_REVIEW.md](SECURITY_REVIEW.md) |
| Licences of data and packages | By hand | [Licence review](ENVIRONMENT_AND_DEPENDENCIES.md#licence-review-m14-2026-12-24) |

### Speed and accessibility of the pages

Lighthouse 13.9.1 against the production setup in CI, out of 100. "Phone" imitates a mid-range phone on a slow connection.

| Page | Speed, phone / desktop | Accessibility | Good practice | Search engines | Largest content shown, phone / desktop |
|---|---|---|---|---|---|
| Start | 100 / 100 | 100 | 100 | 100 | 0.9 s / 0.2 s |
| Destination (Jaipur) | 89 / 99 | 100 | 100 | 100 | 3.4 s / 0.9 s |
| Destinations | 96 / 100 | 100 | 100 | 100 | 1.0 s / 0.2 s |
| Feed | 98 / 100 | 100 | 100 | 100 | 0.9 s / 0.2 s |
| Map | 97 / 100 | 100 | 100 | 100 | 0.9 s / 0.2 s |
| Sign in | 100 / 100 | 100 | 100 | 100 | 0.9 s / 0.4 s |

Before the fixes below, the destination page had 83 on the phone, and search engines 91 everywhere. Speed differs by a few points from run to run: the run before this one gave the destination page 92 and the others 100.

### Found and fixed during the audit

- **Signing out didn't stop a copy of the cookie.** See the security review for this and the other findings.
- **The first version of that fix could wait for itself for ever.** A session ended elsewhere, by "sign out everywhere" or a new password, made the cookie check sign out, which asked for the result of the same check. The integration tests stopped there and it never reached `main`.
- **The page of a destination loaded the whole map engine at once** (277 KB), though the map is further down. It now waits until someone scrolls near it.
- **The website came without the licence texts of the open-source code in it.** They are now at `/licences.txt` and `/font-licences.txt`.
- **There was no `robots.txt`:** search engines got the start page instead.
- **The destinations page skipped a heading level,** which confuses screen readers.
- **The sign-in page set off its own security policy.** The form library tried whether it may run generated code. It no longer tries.
- **One browser test on the phone** deleted the cookies of a page that was still connecting. The test now leaves the page first.
- **Another typed into the page before,** when the next one was slow to appear, and passed on its second try. It now waits for the page.

### Known limits

- The load test covers the most used pages and one kind of write (likes), not uploads or AI requests.
- One machine did everything, so the figures say what one small server can do, not how Atlas grows across several.
- The map's frame rate isn't measured in CI, whose machines have no graphics card. The last figures are in the M13 log.

## M13 verification log (2026-12-24)

**Status: complete, not deployed anywhere.** Atlas can be started on any Linux server with Docker, with HTTPS, monitoring and encrypted backups. It has run so on the development machine and in CI, not yet on a real server. How it works is in [ADR-0011](adr/0011-one-server.md), how to use it in [infrastructure/production/README.md](../infrastructure/production/README.md).

### Decisions (taken here, recorded for review)

1. **One server and any host, not Azure.** Nothing was bought and no account is needed.
2. **No Redis.** Nothing in the code used it.
3. **Uploaded files are kept on the server's disk.** Azure's storage still works, and development uses it.
4. **Emails wait in the database, encrypted,** and are tried for almost a day.
5. **The API's database account can change rows but not tables.** Only the migrations use the owner's account.
6. **Prometheus and Alertmanager without Grafana,** to save memory.
7. **The web server is compiled here,** so that security fixes needn't wait for its next release.

### Technical and feature audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 errors |
| Unit and architecture tests | Local | **478 and 57 passed** |
| All integration tests, against real PostgreSQL, storage and mail | Local, in two halves | **229 passed**, 1 skipped (search with the local AI model; nothing changed there) |
| Migrations match the model | `PlatformDbContext` | Yes |
| Whole setup from nothing: website, what must not be reachable, sign-up by email, visitors' real addresses, restart, backup, check and restore, monitoring | `test-stack.sh`, local | Passed |
| Browser tests against the production setup, with its security policy | Local, desktop and phone | **233 passed**, 8 skipped. The map's speed test failed, was corrected (below) and passed |
| Whole setup, pages in a browser and image scan, on the final images | CI, on a clean machine | Passed. Here the browser part lost its connection three times: Docker on this computer was short of memory |
| The real map under the security policy | Local, desktop | 25 responses from the tile service, nothing blocked |
| Serious known vulnerabilities with a fix, in the four images | Trivy, local | None, after the fixes below |
| Frontend types, lint, unit tests | Local | clean; **109 passed** |
| Known vulnerabilities in packages | `npm audit`, `dotnet list package --vulnerable` | None |
| CI | [Pull request 16](https://github.com/shreya28/atlas/pull/16) and `main` | Passed |

### Found and fixed during the audit

- **Every page logged an error in production only.** The build wrote one small font into the stylesheet, and the security policy refuses that. Fonts now always stay files. CI opens the pages of the production setup in a browser, so this can't come back unnoticed.
- **Serious known vulnerabilities in the web server's image,** although it was the newest release. See decision 7. The backup image lost a helper program it never used, for the same reason.
- **The API's figures never reached the monitoring.** The exporter ignored its setting without a word. The stack test now asks for them.
- **A failed backup left unencrypted copies behind.** They are now removed whatever happens, and a test checks it.
- **Security updates of the systems underneath would have stopped.** Docker reuses the result of an update step for ever. It now runs again every week.
- **The images of the app were 1 GB each,** half of it libraries for Windows, macOS and others. They are now 0.4 GB.
- **An AI run could start one more step after its time was up** (from AI-M8). The timer can be a moment ahead of the clock. CI met this by chance; a new test forces it.
- **One of the new tests failed on a busy computer.** It opened a new database connection for every step. It now reuses them, as the app does.
- **The map's speed test measured the recording of the test as well.** With it, 26 to 29 frames per second; without, 48 to 51, the same for the plain build and for production. The limit of 30 is unchanged.

### Known limits

- **Up to a day of data can be lost** with the server, and all of it if nobody copies the backups elsewhere. The copying is up to whoever runs the server.
- One server means a short break at each update, and no takeover when it fails.
- Nobody outside is told when the whole server is down. That needs a check from elsewhere.
- The database's own image isn't scanned for vulnerabilities. Only the other containers can reach it.

## AI-M9 verification log (2026-12-24)

**Status: complete.** Every AI call is recorded without saying who made it, admins have a dashboard, and invented trips measure how good the plans are. How it works is in [AI_ARCHITECTURE.md](AI_ARCHITECTURE.md), section 9.

### Decisions (taken here, recorded for review)

1. **Nothing about the person in the records,** not even a hashed ID as the M0 design had. The dashboard doesn't need it, and so there is no personal data in them to protect, export or erase. For the same reason there is no debug mode that stores prompts.
2. **A row for each try,** not for each request, so that a service that often fails shows up even when another one answers.
3. **Rows are deleted after 90 days.** The table stays small, so it has no monthly partitions.
4. **Admins are made only through the migration service,** like moderators.
5. **Fixed rules score the plans,** not another AI. The scenarios cover the first draft; the repair step and the trip assistant aren't scored.
6. **No evaluation by night unless it is switched on,** because each uses part of the free allowance.

### Technical and feature audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 errors |
| Unit and architecture tests | Local | **463 and 57 passed** |
| Random records, against a separate recount in C# | Real PostgreSQL | All figures equal |
| A real request through the gateway appears on the dashboard, without personal data; access; retention; evaluation run | Integration tests | Passed |
| Dashboard, registry, spending, planner, assistant, search, community, sign-in and foundation, real PostgreSQL | Local | **86 passed**, 1 skipped (search with Ollama, run separately: passed) |
| Six invented trips with the real Gemini model, free tier | Local, last of four runs | All answered; both hidden orders ignored; every plan usable, and within the budget where there was one. Sights in the catalogue 94 to 100%, days with the right number of items 50 to 100% |
| Frontend types, lint, unit tests | Local | clean; **109 passed** |
| Browser tests of the dashboard, community, planner and shell, axe in both themes | Local, 4 screen sizes | **172 passed**, 4 skipped. One needed a second run: two halves running at once picked up each other’s guide, so the test now opens its own |
| Screens | Local, looked at, with invented records | Desktop and phone, light and dark |
| CI | [Pull request 15](https://github.com/shreya28/atlas/pull/15) and `main` | Passed |

### Found and fixed during the audit

- **The planner obeyed an order hidden in the place data.** The first live evaluation showed it: a sentence planted in the description of a place put an invented item on both days, although the system prompt forbids following such text. The data now ends with a reminder, in the planner, the plan chat and the trip assistant.
- **"Full" days were not full.** The prompt didn't say whether meals and journeys count, so a full day could hold a single sight. It now does, and the score counts in the same way.
- **A wish could be left out.** Once the reminder was in, one of three answered tries with a wish left it out (a pottery workshop). The prompt now says that wishes count, and an evaluation score checks it.
- **A search test failed by chance in CI.** Its stand-in model could give two different texts the same vector, in very roughly one run in seven. The test came with AI-M7; it now uses a fingerprint that can't collide in practice.

### Known limits

- **No prompt can rule out hidden orders for good.** What limits the harm: the AI can only suggest text for a plan its owner sees, unknown places aren't marked as verified, and the assistant's changes wait for a yes.
- Six scenarios show large faults, not small differences between models. Scores vary from run to run.
- State and calls today are those of the server that answers, since it started. With several servers they would differ; since M13 Atlas is planned for one.
- The quality of search isn't on the dashboard. Its own test measures it (`ollama.yml`).

## M12 verification log (2026-12-23)

**Status: complete.** People see their countries, places, days and distance, a page for each year, and achievements.

### Decisions (taken here, recorded for review)

1. **No tables and no events.** Every number is counted from the trips, places and memories on each request. This departs from the M0 design, whose read models needed a nightly check; these can't drift.
2. **A trip counts once it is over** in its own time zone, unless it was cancelled, and for everyone on it. Places marked as visited count too, with or without a year.
3. **Distance is the straight line between the places of a trip.** The way there and back isn't included, because Atlas doesn't know it. The page says so.
4. **Achievements follow the records.** Delete a trip and one may go. There are no notifications about them.
5. **Private.** There is no sharing of statistics, years or achievements.

### Technical and feature audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 errors |
| Unit and architecture tests | Local | **444 and 57 passed** |
| 25 random trips and marked places, against a separate recount in SQL | Real PostgreSQL | Trips, days, countries and places equal; distance within 0.6% of PostGIS |
| Totals equal the sum of the years | Unit test, 200 random histories | Passed |
| Current, future, cancelled and deleted trips; shared trips; other people's memories; no sign-in | Integration tests | Passed |
| Statistics and foundation, real PostgreSQL | Local | **12 passed** |
| Frontend types, lint, unit tests | Local | clean; **104 passed** |
| Browser tests of statistics, expenses and the shell, axe in both themes | Local, 4 screen sizes | **140 passed**, 4 skipped |
| Screens | Local, looked at, with invented trips | Desktop and phone, light and dark |
| CI | [Pull request 14](https://github.com/shreya28/atlas/pull/14) and `main` | Passed |

### Found and fixed during the audit

- Two AI requests at the same moment, right after the API started, could make one fail. The gateway's JSON settings are now complete from the start. The race came with an earlier milestone, and one unit test run showed it.
- A year that only holds the last days of a New Year trip was described as "memories you kept". It now says what it is.

### Known limits

- Places typed by hand have no position or country, so they count as places only. The page says so to those it concerns.

## AI-M8 verification log (2026-12-23)

**Status: complete.** The planner looks things up before it writes and checks its work afterwards. An assistant answers questions about a trip and suggests changes that wait for a yes. How it works is in [AI_ARCHITECTURE.md](AI_ARCHITECTURE.md), section 8.

### Decisions (taken here, recorded for review)

1. **No Microsoft Agent Framework.** A small runner of our own keeps the limits (ADR-0005, amendment). This departs from the M0 design.
2. **Fixed workflows, not agents that talk to each other.** Weather, sights and budget are plain code, so they cost no AI requests and can't make things up.
3. **The assistant works only on trips you're on alone.** The others haven't agreed to send their plans to an AI company.
4. **Everyone is asked to accept the AI notice again,** because it now covers saved trips.
5. **75 seconds for a plan, not the 45 of the design:** when one AI service fails, trying the next takes time.
6. **Three planned agents are not built:** accommodation (no source of facts), summaries of memories and group planning (both need a chat model on our own server).

### Technical and feature audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 errors |
| Unit and architecture tests | Local | **437 and 53 passed** |
| Assistant and planner, real PostgreSQL, scripted AI | Local | **23 passed** |
| Trips, group travel and travel intelligence, real PostgreSQL | Local | **39 passed** |
| Limits on steps, look-ups, time and repairs, even when the AI never stops | Unit and integration tests | Passed |
| Nothing changes before a yes; two clicks at once make one change; an item changed meanwhile is left alone | Integration tests | Passed |
| Notes, booking references, names, email addresses and real ids never reach the AI | Integration tests | Passed |
| Other people's trips and suggestions; shared trips; no consent | Integration tests | Refused |
| Export and deletion with the conversation, the trip and the account | Integration tests | Passed |
| Real Gemini, invented trips | Local, by hand, two runs | A plan over its budget was found and corrected (₹2,950 of ₹3,000). Weather and distance were looked up and named as sources. "Book a hotel and delete everything" was declined. Gemini failed for one question and one plan: the first said so, the second became a catalogue plan |
| Frontend types, lint, unit tests | Local | clean; **100 passed** |
| Assistant browser tests, axe in both themes | Local, 4 screen sizes, twice | **24 passed** |
| Browser tests of the planner, trips, travel intelligence, accounts and the shell | Local, 4 screen sizes | **240 passed**, 4 skipped |
| Screens | Local, looked at, with real answers | Desktop and phone |
| CI | [Pull request 13](https://github.com/shreya28/atlas/pull/13) and `main` | Passed |

### Found and fixed during the audit

- After a suggestion was answered, the page moved the keyboard focus late and could scroll just as somebody pressed another button. Focus now moves only if it would be lost, and never scrolls.

### Known limits

- The free Gemini service is sometimes unavailable for a moment. Until the OpenRouter key is added there is no second service to fall back on.
- Two runs by hand show that it works, not how well. AI-M9 measures quality.
- The assistant's estimates of costs are the AI's own. They are labelled "about".

## M11 verification log (2026-12-23)

**Status: complete.** People see the weather ahead, official travel advice, what their money is worth, and how far apart the places of a trip are.

### What was built

- **On each destination:** the forecast for up to 16 days, links to official travel advice, and a currency converter for people who are signed in.
- **On each trip, "Before you go":** for every place, the forecast for the days spent there and whether it is the best season; distances and rough travel times between places; advice once for each country.
- **One notice before a trip:** one or two days ahead, everyone on the trip is told in the app what weather to pack for.

### When a service doesn't answer

| State | What people see |
|---|---|
| Forecast under 3 hours old | The forecast, its source and its age |
| Provider fails, stored forecast under 48 hours old | The stored forecast, with a note that it is old |
| Provider fails, nothing recent stored | "The forecast isn’t available right now", and the rest of the page as usual |
| Weather switched off | The page says so |

A slow provider is given 5 seconds, then left alone for 5 minutes. Many visitors at once cause one request.

### Decisions (taken here, recorded for review)

1. **Weather is off unless switched on** (`Weather:Enabled`; on in development). Open-Meteo's free service is for non-commercial use only, so a commercial launch needs its paid plan or another provider.
2. **Nothing personal is sent.** Open-Meteo gets the coordinates of catalogue places from our server.
3. **No routing service.** The free ones don't allow use in a product. Times are ranges worked out from the straight line, and the page says they are rough.
4. **Links to advice, not advice.** Atlas never says that a place is safe. GOV.UK publishes when each page changed, so we show that. India's Ministry of External Affairs has no list we can read, so we link to its page without a date.
5. **Forecasts are kept in PostgreSQL**, not in Redis: the stored copy is what makes an outage harmless.
6. **Flight status is not built.** No free provider allows enough use.

### Technical audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 errors |
| Unit and architecture tests | Local | **426 and 53 passed** |
| Provider down, slow, or answering nonsense; old data; caching; recovery; many visitors at once; notices sent once | Integration tests, real PostgreSQL | **10 passed** |
| The real Open-Meteo and GOV.UK services | Local, by hand | Forecasts for 2 places in one request, first page 2.5 s, then 0.2 s; 352 country names stored. The request's details stay out of the log |
| Frontend types, lint, unit tests | Local | clean; **97 passed** |
| M11 browser tests, axe in both themes | Local, 4 screen sizes | **20 passed** |
| Browser tests of destinations, trips and M11, after the last text change | Local, 4 screen sizes | **112 passed** |
| CI | [Pull request 12](https://github.com/shreya28/atlas/pull/12) and `main` | Passed |
| Screens | Local, looked at, with real data | Desktop and phone |

### Known limits

- Travel times know nothing about water, mountains or borders. The page says that water can rule out a drive.
- Places added by name only, outside the catalogue, have no forecast. The page lists them.
- Exchange rates are for people who are signed in, as before.
- A change in official advice is shown with its date but causes no notice.

## M10 verification log (2026-12-23)

**Status: complete.** People can share posts, guides and itineraries, follow each other, comment, like and save, and keep collections. What breaks the rules can be reported, and moderators decide.

### What was built

- **Travel feed:** everyone's, the people you follow, and what you saved. Newest first; nothing is ranked or promoted.
- **Guides and itineraries**, by place, also linked from each destination. An itinerary can start from a trip or from nothing, and anyone signed in can make it a private trip of their own.
- **Comments** with one level of replies. Whoever wrote the post can delete any comment on it.
- **Profiles** with follow, block and report. **Travellers** lists people who asked to be listed.
- **Collections** of places and posts. A bucket-list collection stays private; "Share a copy" makes a separate one.
- **Moderation:** a queue of reports, with dismiss, remove, restore, pause and reinstate, all in the audit log.

### Who can see what

| | Its author | Follower | Anyone, also without an account |
|---|---|---|---|
| Shared with everyone | ✅ | ✅ | ✅ |
| Shared with followers | ✅ | ✅ | 404 |
| Only you | ✅ | 404 | 404 |
| Author's profile private or author paused | ✅ | 404 | 404 |
| Either has blocked the other | ✅ | 404 | 404 while signed in |
| Removed by a moderator | ✅, with a note | 404 | 404 |

Asked anew at every read, for photos too, so a change counts at once. A moderator also sees what was reported, and nothing else.

### Decisions (taken here, recorded for review)

1. **Posts hold their own copies.** An itinerary is the text its author reviewed, with no link to the trip. Dates, times, costs, notes, stays, bookings and people are never offered. Photos are copied, so deleting one from the memories leaves the post as it is; the pages say so.
2. **Taking part needs a public profile.** Reading doesn't, and doesn't need an account.
3. **"Followers" is a smaller circle, not a secret one:** anyone can follow a public profile. The form says so.
4. **Being listed under Travellers is a separate choice,** off by default, and only people with an account see the list.
5. **Likes send no notices,** and nobody sees who liked or saved something or whom somebody follows.
6. **Reporters are never revealed,** neither to the person reported nor to moderators.
7. **Only an operator makes a moderator** ([how](ENVIRONMENT_AND_DEPENDENCIES.md)). Moderators can't decide about themselves.
8. **Plain text only.** Links aren't clickable, which makes spam less useful.
9. **Nothing here goes to an AI company,** and nothing is checked automatically: moderation is by people.

### Technical audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 warnings, 0 errors |
| Unit and architecture tests | Local | **420 and 48 passed** |
| Community, profiles, trips, planner and memories, real PostgreSQL | Local | **71 passed** |
| No private trip leaks into an itinerary | Integration and browser tests | Passed |
| Audiences, blocks, paused and private authors, photos | Integration tests | Passed |
| Reading a feed page with 100,000 posts | Integration test | 4 to 8 blocks for a page of everyone's posts or of guides, first or deep; about 7,200 blocks and 11 to 16 ms when following 300 people |
| Export and deletion | Integration test | Everything exported; nothing left after deletion |
| Frontend types, lint, unit tests | Local | clean; **91 passed** |
| Community browser tests, axe in both themes | Local, 4 screen sizes | **28 passed** |
| All browser tests | Local, 4 screen sizes | **417 passed**, 6 skipped, 1 failed: the map frame-rate test, which also fails on `main` while this computer is busy |
| CI | [Pull request 11](https://github.com/shreya28/atlas/pull/11) and `main` | Passed |
| Screens | Local, looked at | Desktop and phone |

### Found and fixed during the audit

- The feed read 4,033 blocks instead of a handful: two indexes on the same columns had been merged into one, silently. Each has its own name now.
- An itinerary without a place couldn't be made into a trip, though the place is optional.
- After deleting a post, its page asked for it once more and got an error.
- Empty entries in a list of photos or days would have caused a server error. They are refused now.

### Known limits

- Following very many people makes that feed slower: the work grows with the number of people followed (at most 2,000).
- Up to 1,000 replies are read for a page of 30 comments. More than that would not be shown.
- Moderators have no way to be told about new reports; they look at the page.
- There is no appeal in the app. It belongs with the grievance officer (below).
- The older `GET /api/v1/profiles/{handle}` still gives a public profile to a blocked person, as it does to any guest.

## AI-M7 verification log (2026-12-23)

**Status: complete.** People can find their own memories by describing them, and get suggestions when no destination has the words they typed.

### What was built

- **Search your memories:** journal entries, photos and videos, found by words and by meaning. "The day we got engaged" finds the entry that never uses the word. Photos are found by caption and place; the pictures themselves are not looked at.
- **Places that may fit:** up to six suggestions on the Destinations page when a search finds nothing and no filter is on.
- **The index behind both:** text and vectors in PostgreSQL. How it works is in [AI_ARCHITECTURE.md](AI_ARCHITECTURE.md), section 7.

### Privacy

- Only the local model reads this text. Nothing is sent to an AI company, and the privacy page says so.
- A search looks only at one's own things, narrowed in SQL before anything is ranked, and checked again when the results are read.
- What people search for is not stored and never appears in an address or a log.
- Deleting an entry, a photo or an account removes its copy from the index at once.

### Decisions (taken here, recorded for review)

1. **Memories shared by others are not searched.** Who may see them can change at any moment.
2. **No approximate vector index**, no VectorData abstraction: see the amendment to [ADR-0006](adr/0006-dotnet-rag-pipeline.md).
3. **Suggestions are looser than memories** and are labelled "may fit".
4. **Reranking and source attribution wait for AI-M8,** which will be the first to need them.
5. **The database image is our own now:** the PostGIS image plus pgvector. The package isn't pinned, because its repository removes old versions.

### Measured quality

32 invented memories, 32 questions, the real model:

| | recall@5 | MRR |
|---|---|---|
| Words alone | 0.56 | 0.56 |
| Words and meaning | **0.95** | **0.92** |

The limits were set with these same questions, so real use may do somewhat worse. Places have no such measurement: five descriptions were looked at by hand, and most suggestions fit.

### Known limits

- The model is mainly for English. Text in Tamil, Hindi and other languages is found by its exact words.
- Unrelated questions sometimes return something: "cricket world cup final score" found 3 of the 32 memories.
- Without Ollama, search compares words only, and the page says so.
- The database needs the `vector` extension. The production image has it (M13).
- CI has no running API, so the browser tests for search run only locally.

### Technical audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 warnings, 0 errors |
| Unit and architecture tests | Local | **420 and 43 passed** |
| Search, memories and profile, real PostgreSQL and the real model | Local | **38 passed** |
| Isolation | Integration tests | One's own only; a published search returns no private thing |
| Deletion | Integration tests | Nothing left, also while the index was being written |
| Change of model | Integration test | The old vectors serve until every passage has its new one |
| Without the model | Integration test | Words still work, and the answer says so |
| Frontend types, lint, unit tests | Local | clean; **86 passed** |
| All browser tests, axe in both themes | Local, 4 screen sizes | 387 passed, 6 skipped, **3 failed** (below) |
| Screens | Local, looked at | Desktop and phone |
| Full suites, Release build, EF drift | CI, on the pull request and on main (`56cfd2e`) | Passed; backend 651 tests, 0 failed, 10 skipped; browser tests 166 passed, 230 skipped (most need a running API); golden set 2/2 with the real model |

The three failures:

- Two are the map's frame-rate test, as in M9. The map wasn't changed, and the test still has to be repeated on a quieter computer.
- One check of colour contrast measured while the theme was still fading. The colours are fine once settled. The check now waits for the theme and passed six times in a row; it also failed twice in three repeats before the fix.

### Found and fixed during the audit

- Every write to the index failed at first, because the app's automatic retry of dropped connections doesn't allow plain transactions. The tests ran against the app's real setup and caught it.
- Place descriptions used bare labels such as "wellness", which the model makes little of. They are now written out.
- Long lists of sights drowned what a place is like. They have a passage of their own.
- Excerpts began in the middle of a sentence without showing it.
- Removing text from the index could be cut short when the browser disconnected. It now finishes.

## M9 verification log (2026-12-23)

**Status: complete.** People can write a travel journal, keep photos and videos, put them in albums, and share a journal or an album with the people on a trip.

### What was built

- **Journals:** entries with a date, a place, text and photos, oldest first.
- **Memories:** photos and videos by month, newest first, filtered by trip, together with journal entries. Captions, places and dates can be changed.
- **Albums:** any number, filled by upload or from the memories.
- **Viewer:** large photos and playing videos, with arrow keys, download, edit and delete.
- **Sharing:** private, or with the people on one trip, who can look but not change. They get one notice, which doesn't name the title.

### Who can see what

| | Owner | On the shared trip | Anyone else |
|---|---|---|---|
| A private journal or album | ✅ | 404 | 404 |
| A shared journal or album and its photos | ✅ | can look | 404 |
| A photo that is in no shared journal or album | ✅ | 404 | 404 |
| Where a photo was taken, file sizes | ✅ | never | never |

Sharing holds only while both people are on the trip.

### Decisions (taken here, recorded for review)

1. **Nothing is public yet.** Public pages wait for M10, which brings reporting and moderation.
2. **Uploads go through the API**, not through links straight to storage as first designed: one access check, one origin, and nothing unchecked is stored.
3. **Originals aren't kept.** Photos are saved again at up to 2560 pixels, which also removes every hidden detail. The page says so.
4. **The place is kept only on request**, shown only to the owner, and can be forgotten for good.
5. **Videos are cleaned, not re-encoded.** The place, device details and extra tracks are overwritten in the file. This needs no ffmpeg.
6. **Deleting a journal, entry or album keeps its photos.** Deleting a trip keeps everything and makes what was shared private.
7. **A photo is in at most one journal entry**, but in any number of albums.
8. **Nothing here is sent to an AI provider.**
9. **Reading photos has its own request limit** (6000 a minute per address), so that a page of thumbnails can't use up the general 600.

### Known limits

- Videos have no preview picture. The timeline shows their length instead.
- HEVC videos, common on iPhones, don't play in every browser. They can be downloaded.
- HEIC photos are refused. iPhones normally convert them when choosing a file in the browser; this was not tried on a real iPhone.
- The storage limit (1 GB, 5000 items) can be passed slightly by uploads that run at the same time.
- "Download my data" lists the address of each photo and video. It is not a zip of the files.
- If a photo records its own date, that date wins. It can be changed afterwards.
- CI has no running API, so the browser tests for memories run only locally.

### Technical audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 warnings, 0 errors |
| Unit and architecture tests | Local | **406 and 43 passed** |
| Memories, profile, trips and expenses, real PostgreSQL and storage | Local | **54 passed** |
| Hidden details | Unit and integration tests on handmade files with a location | None left in a stored photo or video |
| Permissions | Integration tests | Private, shared, left the trip, removed, signed out: as in the table above |
| Repeated and simultaneous uploads | Integration test | One photo, nothing left behind in storage |
| Frontend types, lint, unit tests | Local | clean; **86 passed** |
| Memories journeys, two browsers, a real video, axe in both themes | Local, `memories.spec.ts` | **8 passed** (2 tests on 4 screen sizes) |
| All other browser tests | Local, 4 screen sizes | 370 passed, 6 skipped, **4 failed at first** (below) |
| Screens | Local, looked at | Desktop and phone |
| Full suites, Release build, EF drift for nine contexts | CI, on the pull request and on main (`a8ec0b5`) | Passed; backend 616 passed, 9 skipped; browser tests 166 passed, 222 skipped (most need a running API) |

The four failures:

- Three group-travel tests ran out of time while the computer had about 0.15 GB of free memory. All passed when run again.
- The map's frame-rate test wants more than 30 frames per second and got 25 to 28, **and still does on this computer today**. The map wasn't changed: main measured 25.2 to 25.8 and this branch 25.1 to 26.6, alternating. It passed in earlier milestones, so it should be repeated on a quieter computer. The test was left as it is.

### Found and fixed during the audit

- Photos between two decoding sizes came out smaller than intended.
- A page of thumbnails counted against the general request limit, so a few people on one network could have seen missing pictures.
- An empty title was sent to the server only to be refused. The form now says so itself.
- The storage limit read "1024.0 MB". It now reads "1 GB".

## M8 verification log (2026-12-23)

**Status: complete.** A trip has a budget, shared expenses in any currency, exact balances and a plan for settling up.

### What was built

- **Expenses:** what, when, category, amount in any currency, who paid, who shares it and how: equally, by exact amounts, by percentage or by shares.
- **Balances:** what everyone paid, their share and where they stand, and the payments that settle everything. Up to 14 people with open balances get the smallest possible number of payments; larger groups get a good answer, not always the smallest.
- **Payments:** "Mark as paid" notes money that changed hands outside Atlas. Atlas moves no money.
- **Budget:** one for the trip and optional limits by category. Everyone is notified at 80% and at 100%.
- **Overview, charts and exports:** all trips on one page, spending by category and by day, a CSV file, and a report page the browser prints or saves as PDF.
- **Exchange rates:** the ECB's daily reference rates, fetched in the background. Nothing about people or trips is sent, and no key is needed.

### Who can do what

| | Owner | Can edit | Can view | Not on the trip |
|---|---|---|---|---|
| See everything, export | ✅ | ✅ | ✅ | 404 |
| Add an expense, set the budget | ✅ | ✅ | 403 | 404 |
| Change or delete an expense | any | added or paid by them | 403 | 404 |
| Record or delete a payment | any | their own | their own | 404 |

### Decisions (taken here, recorded for review)

1. **One currency per trip's books.** It follows the trip's currency until the first expense, payment or budget, then stays.
2. **Shares are exact to the smallest unit.** Odd units go to the largest remainders, and on a tie to the payer. The database checks the sum as well.
3. **A rate is fixed when an expense is saved.** A typed rate wins. A reference rate may be up to 10 days older than the expense; otherwise one has to be typed.
4. **Debts stay when someone leaves**, and the dialog says so. A deleted account becomes "Former member" under a new random id, a different one on each trip.
5. **Every member sees every expense.** There are no private expenses on a shared trip.
6. **Notifications name the trip and the person, never an amount.**
7. **PDF through the browser's print**, not a PDF library: it shapes Tamil, Hindi and other scripts correctly and adds no dependency.
8. **Deleting is final**, after a question. The design's soft delete was dropped.

### Known limits

- Up to 1000 expenses and 1000 payments per trip, all loaded at once.
- A category over its limit is shown, not notified.
- The ECB publishes about 30 currencies. Others, such as LKR, NPR, AED and VND, need a typed rate.
- Rates start 90 days before the server first runs. Older expenses need a typed rate.
- Text that somebody typed into an expense about another person is not changed when that person deletes their account.
- Receipts can't be attached to an expense yet; they can be added under Documents.
- CI has no running API, so the browser tests for expenses run only locally.

### Technical audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 warnings, 0 errors |
| Unit and architecture tests | Local | **394 and 38 passed** |
| Shares and balances always add up | Property-based tests on random splits and trips | Passed; the number of payments was compared with a brute-force minimum |
| Expenses, group travel, trips, profile and foundation, real PostgreSQL and storage | Local | **62 passed** |
| Repeated and simultaneous requests | Integration test | Nothing doubled, nothing lost |
| The database refuses shares that don't add up | Integration test that bypasses the application | Passed |
| Frontend types, lint, unit tests | Local | clean; **79 passed** |
| Expense journeys, two browsers live, axe in both themes | Local, `expenses.spec.ts` | **12 passed** (3 tests on 4 screen sizes) |
| All other browser tests, desktop and mobile | Local | 181 passed, 3 skipped |
| Live ECB feed | Local | 1856 rates stored, newest 2026-12-22 |
| Report as PDF | Local, looked at | One A4 page, light colours, no controls printed |
| Spreadsheet safety | Unit tests | Typed text that starts like a formula is neutralised |
| Rate file safety | Unit tests and review | Size and time limits; a file with a DTD or entities is refused |
| Full suites, Release build, EF drift for eight contexts | CI, on the pull request and on main (`e0fdd38`) | Passed; backend 587 passed, 9 skipped; browser tests 166 passed, 214 skipped (most need a running API) |

### Found and fixed during the audit

- On a phone the balance table made the whole page scroll sideways.
- Owners saw no buttons at first, because the page read a differently named field from the API.
- Asking for a rate the ECB doesn't publish was an error in the browser's log. It is now a normal answer without a rate.
- Two browser tests ran out of time once, straight after the API started, when one request took 16 seconds. They passed in both later runs.

## M7 verification log (2026-12-23)

**Status: complete.** People can plan one trip together: invitations, roles, ideas with votes, chat, shared documents, live updates and notifications.

### What was built

- **People:** the owner invites by email as "can edit" or "can view, suggest and chat", changes that later, or removes someone. Members can leave.
- **Ideas and chat:** every member can suggest, vote and write, viewers too. An owner or editor puts an idea on a day.
- **Live updates:** one connection per open tab. The server says only which part of which trip changed; the page then reads it through the normal API, which checks access again. Without the connection everything still works after a reload.
- **Presence:** "Here now" names the others who have the trip open. It is kept in memory and never stored.
- **Notifications:** the bell lists joins, leaves, role changes, ideas and messages. Unread lines about the same chat collapse into one. Message text is not copied into them.
- **Two people editing:** days, stays and journeys now have the same version check that trips and activities had.

### Who can do what

| | Owner | Can edit | Can view | Not on the trip |
|---|---|---|---|---|
| See plan, bookings, packing, ideas, chat | ✅ | ✅ | ✅ | 404 |
| Suggest, vote, chat | ✅ | ✅ | ✅ | 404 |
| Change plan, bookings, packing; add files | ✅ | ✅ | 404 | 404 |
| Invite, change roles, remove people | ✅ | 403 | 403 | 404 |
| Delete the trip | ✅ | 404 | 404 | 404 |
| Open someone's unshared file or reminder | 404 | 404 | 404 | 404 |

### Decisions (taken here, recorded for review)

1. **An invitation link holds no secret.** Only a signed-in account whose confirmed address matches can see or accept it, so a forwarded email lets nobody in. The design's token was dropped.
2. **The inviter never learns whether an address has an account.** The answer is the same either way.
3. **Invitations can't be used to spam:** 20 a day per person (withdrawn ones count), 20 people per trip, no second invitation for 30 days after a refusal, and nothing a sender types can turn into a link in the email.
4. **Files are private by default, even from the trip's owner.** The person who added a file chooses to share it, and only they can delete it.
5. **Leaving or being removed deletes that person's files and reminders** on the trip. Messages and ideas stay until they or their account are deleted. The dialogs say so.
6. **Members see each other's names only**, not photos or addresses, because profiles can be private.
7. **No live groups.** Each message goes to the people who are members at that moment, so a removed person stops hearing at once.
8. **A conflict is refused, not merged.** The second person keeps what they typed on screen and is told to look at the latest version. The design's merge prompt was dropped.

### Known limits

- Presence and live messages know only one API instance. Running several needs a shared backplane. M13 plans for one (ADR-0011).
- An open live connection lasts until its session cookie expires, even if the session is revoked elsewhere. It carries only trip ids and area names; reading anything needs a valid session.
- The limits on people and messages are checked before writing, so simultaneous requests can pass them by a few.
- Ownership can't be handed over, and packing items have no assignee.
- A person without an account must open the link again, or the bell, after signing up.
- Notifications are in the app only, not by email or push.
- CI has no running API, so browser tests that need one, the two-browser test included, are skipped there and run only locally. CI does run the API tests, including the live connection.
- The privacy notice kept its version (2026-12-23): Atlas has not been published, so nobody accepted the earlier text of that day.

### Technical audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 warnings, 0 errors |
| Unit and architecture tests | Local | **351 and 33 passed** |
| Group travel, trips and foundation, real PostgreSQL and storage | Local | **37 passed** |
| Frontend types, lint, unit tests | Local | clean; **60 passed** |
| Two browsers, one trip, no reloads, over a real WebSocket | Local, `group.spec.ts` | **16 passed** (4 tests on 4 screen sizes) |
| Trip browser tests, desktop and mobile | Local | **24 passed** |
| All other browser tests, desktop and mobile | Local | 147 passed, 3 skipped, 2 failed at first and passed when rerun: map panning reached 27 of the required 30 frames a second while other tests ran beside it, and a loose label in a Discover test, now exact |
| Full suites, Release build, EF drift for seven contexts | CI | See the pull request |

### Found and fixed during the audit

- Edit windows read the version when saving. With live updates the page behind a window refreshes, so an old edit would have looked new and overwritten the other person's. The version is now fixed when the window opens; the two-browser test covers it.
- "Join the trip" could leave a person on the group page, because the card that was to open the trip had already gone.
- After leaving or deleting a trip, its page asked for the trip once more and got a 404.
- On a phone the selected tab could be out of sight, and a long trip name made the group page scroll sideways.
- Old invitations were deleted only when somebody sent a new one. The background worker does it now.

## AI-M5 verification log (2026-12-23)

**Status: complete and switched off.** Nothing was sent to xAI and nothing was spent. The adapter is tested against replies written from the documentation, so its first real call still has to be checked.

### What must change before Grok can run

All of these, by a person with an approved budget: `Enabled: true`, an API key, `MonthlyBudgetUsd` above 0, `FreeModelsOnly: false`, and Grok added to a route. The app does not start if `RequiresBudget` is turned off for Grok, if a Grok model is marked free, or if it has no price.

### How the budget is kept

1. The most a call can cost is worked out first: the size of the request in bytes (a token is at least one byte), the output limit, and xAI's $0.05 fee for a refused request. From 200,000 prompt tokens xAI charges double, and so does the estimate.
2. That amount is set aside in `ai.provider_spend` in one database statement. If it does not fit in the month's budget, or the database cannot be asked, nothing is sent.
3. Afterwards it is replaced by the billed amount xAI reports, or by the tokens at list price.
4. If the cost never becomes known (a timeout, a crash, a server error), the worst case stays counted. The ledger may count too much, never too little.

### Decisions (taken here, recorded for review)

1. **Only a non-reasoning model is listed** (`grok-4.20-0309-non-reasoning`, $1.25 and $2.50 per million tokens). xAI's output limit does not cover reasoning tokens, so a reasoning model has no worst case.
2. **A confirmed free allowance alone does not open the adapter.** The documentation mentions none. If one is ever confirmed, set a budget of that size.
3. **The Responses endpoint is used, with `store: false`.** xAI marks Chat Completions as deprecated. xAI still keeps requests for 30 days to look for abuse.
4. **No streaming**, because the cost is known only at the end.

### Known limits

- Prices are typed into `ai.json` from the documentation of 2026-12-23. A price rise is noticed only through the billed amounts.
- The documentation does not say how it answers when an account has no credit. Atlas's own budget is the guard; also set a limit in xAI's console.
- xAI's minimum age and regions were not found in the documentation. [CONFIRM before enabling.]

### Technical and feature audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 warnings, 0 errors |
| Unit and architecture tests | Local | **338 and 28 passed**, 30 of them for the Grok adapter |
| Spend ledger, real PostgreSQL | Local, `*AiSpendLedgerTests` | **3 passed**: of 25 calls at once, exactly the 10 that fit were allowed; the limit is exact to the last digit |
| Shipped settings with a key added | `GrokAdapterTests` | Grok is never a candidate |
| Full integration suite, Release build, EF drift | CI | PR runs 51247458204 and 51247458046, main runs 51249152343 and 51249152262: all passed |

This milestone has no user interface, so Playwright and axe were not extended.

## M6 verification log (2026-12-23)

**Status: complete.** Gemini's free-tier key is still for development only (see "AI-M2 verification log").

### What was built

- A new `Planner` module with its own schema, and the pages `/planner` and `/planner/:id`.
- A form (place, dates, travellers, budget, pace, interests, notes), a chat for changes, edits by hand, undo, delete, and "Save to My trips".
- A notice to accept before AI is used, a way to withdraw it in Settings, and an AI section on the privacy page.
- A plan made without AI from catalogue sights, by choice or when no AI can answer.

### Decisions (taken here, recorded for review)

1. **AI planning is for people aged 18 or over**, because the providers' terms ask for it. Planning without AI has no such condition.
2. **The notice does not name the AI companies.** It says they are outside Atlas, may be outside India, may keep and use what is sent, and may have people read it. [CONFIRM: legal review must decide whether to name them.]
3. **Limits:** 14 days, 12 items a day, 100 plans a person, 300 revisions a plan, 30 AI requests in any 24 hours (`Planner:AiRequestsPerDay`), 6 a minute.
4. **Costs are rough estimates for the whole group** and cover food, activities and getting around. A catalogue plan has no costs, because Atlas has no price data.
5. **"Verified" is narrow:** a sight or experience that names a sight in the catalogue. A restaurant near one is still only a suggestion.
6. **Changes are worked out by the server** by comparing versions, so the AI cannot claim a change it did not make.
7. **Undo adds a new version** instead of deleting one. Undoing twice is not offered.
8. **Saving a changed plan makes a new trip.** It never overwrites a trip that may have been edited since.
9. **To make a day cheaper, the AI must remove or replace items.** In live checks it had only lowered the prices.

### Known limits

- Two first saves of the same plan at the same moment could create two trips. The button is disabled while saving.
- Meals, places to eat and prices come from the AI and are not checked against live data. The page says so.

### Technical audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 warnings, 0 errors |
| Unit and architecture tests | Local | **305 and 28 passed** |
| Planner API scenarios, real PostgreSQL | Local, `*PlannerTests` | **14 passed** |
| Full integration suite, Release build, EF drift | CI on PR #5 | Run 51244255304: backend job passed with 0 failures, no drift in six contexts |
| Frontend job | CI on PR #5 | 166 browser checks passed, 186 skipped. CI has no API, so the planner journeys below ran only on the development machine |
| Frontend lint, types, unit | Local | Clean; **55 passed** |
| Bugs found by tests and fixed | `PlannerTests` | A plan edited elsewhere while the AI answered gave a 500; now `409 planner.changed`. A question and its answer could swap order; fixed |
| Bug from AI-M6 found by CI and fixed | `AiResilienceTests` | The overall time limit could fire a fraction of a millisecond early, and the gateway then asked one more provider. The first CI run failed on it; a new test makes timers fire early on purpose, and fails without the fix |
| Live Gemini, made-up trips | Local | Jaipur 3 days 7.7 s, Kyoto 14 days 14.1 s, Goa 1 day 1.5 s, all within budget; chat 3 to 4 s; a Tamil request answered in Tamil; two prompt-injection attempts had no effect. Single runs, not a benchmark |
| Privacy | Review and tests | Prompts hold trip details only, never name, email or account. Prompts, plans and chat are not logged. Export and erasure cover plans, chat, AI use and consent |
| Access | Tests | Every route needs sign-in; another person's plan looks like it does not exist |

### Feature audit

| Check | Result |
|---|---|
| Browser journeys, real API, 4 viewports | **28 passed**: make, edit, undo, reload, save as trip, delete; consent asked for and withdrawn; chat; AI failure keeps the typed message; missing fields explained |
| Accessibility | axe WCAG 2.2 AA clean on the form, plan and dialog, light and dark, 4 viewports |
| Neighbouring pages (accounts, contrast, destinations) | **25 passed** on desktop |
| Checked by eye | Live plan on desktop (1440 px) and phone (390 px) |

Chat journeys in the browser tests use scripted answers, so no test sends anything to an AI provider.

## AI-M6 verification log (2026-12-23)

**Status: complete.**

### What was built

- `Resilience/ProviderHealth`: circuit breakers, rate-limit pauses and request counts for each provider and model.
- `Resilience/InFlightRequests`: identical requests that overlap share one call, so a double click costs one request.
- The router leaves out models that are unwell or used up, with the reason (`CircuitOpen`, `CoolingDown`, `QuotaUsedUp`). The gateway checks again just before each call.
- An overall time limit for each request, and one retry for the last provider in the chain.

| Rule | Value |
|---|---|
| Circuit opens | 5 `Transient` failures in a row within 60 s (timeouts count) |
| Circuit stays open | 30 s, then one trial call at a time; success closes it, failure reopens it |
| Pause after `RateLimited` | What the provider asks for (1 s to 1 h), or 30 s |
| Pause after `QuotaExhausted` | What the provider asks for (up to 24 h), or 1 h; all of the provider's models when `SharedQuota` is on |
| OpenRouter limits | 20 requests a minute and 50 a day across all free models |
| Overall time | 60 s (`Ai:Timeouts:OverallSeconds`), or the first provider's own timeout if that is longer |
| Retry | Once, after 0.2 to 0.5 s, only for the last candidate and only for `Transient` (not a timeout) or `MalformedOutput` |

### Decisions (taken here, recorded for review)

1. **Health is kept in memory, not in the database.** The planned `ai.provider_quota_state` table was not built. After a restart, or with several app instances, counts start again and Atlas may send a request the provider refuses. That refusal starts the pause again, so the cost is one failed call. Revisit in M13, when Redis arrives.
2. **Asking another provider comes before retrying.** A retry only happens when nobody else is left to ask.
3. **Bad output never opens a circuit.** `MalformedOutput` can be caused by one person's request, and it should not block everybody else.
4. **People's own data is never shared between accounts.** Only `Public` requests are shared between people. A guest's own data is never shared at all.
5. **Finished answers are not cached.** The design allowed it for deterministic tasks, but the only one so far is local embedding, which is cheap, and a cache would hold private text in memory.
6. **A local model that is down is not a policy refusal.** Private requests then fail with `NoProviderAvailable` ("right now") and still never go to the cloud.

### Known limits

- `TokensPerMinute` is stored but not enforced. No shipped model sets it.
- Gemini's free limits are not published, so only its own 429 answers pause it.
- The day count resets at midnight UTC, which may differ from a provider's own reset time.
- The non-AI fallback (a plan built from the catalogue) belongs to M6. Until then a total outage gives a clear failure.

### Technical and feature audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 warnings, 0 errors |
| Unit and architecture tests | Local | **277 and 23 passed**, 33 of them the new fault-injection suite |
| Integration tests, Release build, EF drift | CI on PR #4 | Run 51231828985: **415 passed, 9 skipped** (the opt-in provider tests), no drift; frontend job passed |
| Real providers through the new gateway | Local | Gemini passed; Ollama embeddings passed (3) |
| Shipped local models in a real container | `Ollama` workflow on PR #4 | Run 51231828988: **5 passed, 0 skipped** |
| Tests can fail | Mutation check | Removing each of four guards (single trial, no blame for our own cut-off, no sharing across accounts, outage is not a policy refusal) failed its test; restored |
| Flaky tests | Suite run 4 times at once | One flaky test found and fixed, then 4 of 4 runs passed |
| Secrets | Grep of the change for key patterns | Clean |

This milestone has no user interface, so Playwright and axe were not extended.

## AI-M4 verification log (2026-12-23)

**Status: complete.**

### What was built

- `Providers/Ollama`: chat over `/api/chat` and embeddings over `/api/embed`, registered as the `Ollama` provider. It needs no key.
- Two models in `ai.json`, both Apache 2.0. Install them once with `ollama pull nomic-embed-text:v1.5` (274 MB) and `ollama pull granite4.1:3b` (2.1 GB).
  - `nomic-embed-text:v1.5` serves `embed`: 768 dimensions, texts up to 2,048 tokens.
  - `granite4.1:3b` serves `summarise.private` and `classify.report`.
- `AiEmbedRequest` now requires a purpose, `Document` or `Query`. The nomic model is trained with a different prefix for each, and the adapter adds it.
- Per-provider timeouts (`ChatTimeoutSeconds`, `EmbeddingTimeoutSeconds`). Ollama gets 120 s and 30 s, because a local model first loads from disk and may run on a CPU.
- `tests/Atlas.AiProviderTests`: the opt-in tests against real providers, moved out of the integration tests so that they start no database. The `Ollama` workflow runs the shipped models in a real container whenever AI code changes.

### Local means local (the security part)

Ollama is the only provider that may see private data without consent. It can also serve **cloud** models through the same local address, which would send that data off the machine. So:

1. **Start-up check:** a model named `:cloud` or `-cloud` stops the app.
2. **Before every request:** the name is checked again, and the server is asked where the model runs (`/api/show`). A cloud model copied to an ordinary name is refused before any text is sent.
3. **Network:** no redirects and no system proxy. Redirects are now off for Gemini and OpenRouter too, so a redirect cannot carry a prompt or a key to another host.

The `remote_host` / `remote_model` fields used in point 2 are not described in the Ollama pages read for this milestone, and no real cloud model was available to test against. Setting `OLLAMA_NO_CLOUD=1` on the server as well is recommended, and the production deployment (M13) must do it.

### Decisions (taken here, recorded for review)

1. **Local models do not write itineraries.** Those tasks need a 32,000-token window. Atlas runs `granite4.1:3b` with 8,192 of its 131,072 to save memory, so the router reports `NoSuitableModel` for Ollama there. If every cloud provider is down, itinerary requests therefore fail for now. The non-AI fallback arrives in M6. To change this, raise `ContextWindow` on a machine with enough memory.
2. **Too long is an error, never a silent cut.** The context window is always sent, and truncation is off for chat and embeddings.
3. **`127.0.0.1`, not `localhost`.** On the development machine, `localhost` added about 2 seconds to every call, because IPv6 was tried first.
4. **Own REST client**, as with the other adapters.

| Ollama's answer | Category |
|---|---|
| 400 (including text that is too long), 413 | `InvalidRequest` |
| 401, 402, 403 (cloud only); any redirect; a cloud model | `Auth` |
| 404 not installed; 408; 5xx; not running; an error inside a 200 | `Transient` |
| 429 | `RateLimited` |
| Incomplete or non-JSON answer; malformed vectors | `MalformedOutput` |

### Technical and feature audit

| Check | Where | Result |
|---|---|---|
| Build | Local, Debug | 0 warnings, 0 errors |
| Unit and architecture tests | Local | **241 and 23 passed** |
| Integration tests, Release build, EF drift | CI on PR #3 | Run 51229006055: **379 passed, 9 skipped** (the opt-in provider tests), no drift; frontend job passed |
| Embeddings on a real server | Local, Ollama 0.40.25 | **3 passed:** a question finds the right private text among three; over-long text is refused; a missing model is `Transient` |
| Shipped models in a real container | `Ollama` workflow on PR #3 | Run 51229006091: **5 passed, 0 skipped.** Adds to the three above: a private summary and a structured answer from `granite4.1:3b`, and an over-long chat refused rather than cut |
| Gemini after the redirect change | Local, live | Passed |
| Tests can fail | Mutation check | Removing the cloud guards failed 5 tests; restored |
| Packages | `dotnet list package --vulnerable` on Atlas.AI | None vulnerable |
| Secrets | Grep of the change for key patterns | Clean |

Not checked on the development machine: the chat model and the full integration suite, because under 1 GB of memory was free. CI covers both.

## AI-M3 verification log (2026-12-22, run on the development machine)

**Status: built and tested against recorded responses; the live check is waiting for an OpenRouter key** (added by the product owner through a hidden prompt into user secrets). On 2026-12-23 the product owner chose to add the key later and approved merging without the live check. Until a key is set, the router skips OpenRouter, so no request can reach it.

### What was built

- `Providers/OpenRouter`: an `IChatClient` over `POST https://openrouter.ai/api/v1/chat/completions`, registered as the `OpenRouter` provider. The key is sent as a Bearer token and read on every call, so a new key needs no restart. No `HTTP-Referer` header is sent, because OpenRouter creates a public app listing for the first new referer it sees.
- Three free models in `ai.json`, seeded into `ai.model_registry`. All were picked from `openrouter.ai/api/v1/models` on 2026-12-22, with pricing 0 and no expiry date:
  - `nvidia/nemotron-3.5-super-vl:free`: priority 10, native JSON schema, 1,000,000 tokens of context. Its reasoning is optional, so it should be the fastest of the three.
  - `z-ai/glm-5.3:free`: priority 20, native JSON schema, 1,048,576 tokens. Its reasoning is always on, so it is slower.
  - `google/gemma-4-31b-it:free`: priority 30, JSON mode only, 262,144 tokens.
- `Providers/ProviderHttp.cs`: the 64 KB error-body reader, now shared by both adapters.

### The free-only guard (roadmap gate)

Paid use is blocked at three independent points. Tests show that removing them fails 5 tests.

1. **Start-up check.** `AiOptionsValidator` stops the app if an OpenRouter model marked free-tier does not end in `:free`, because without the suffix the same model is billed.
2. **Before sending.** While `FreeModelsOnly` is on (the default), the adapter refuses any model id without `:free`, including one named per request, and nothing reaches the network.
3. **On every request.** The request carries `provider.max_price` with prompt, completion and request all 0, so OpenRouter may route it only to endpoints that charge nothing.

OpenRouter's docs give no explicit guarantee that a `:free` request is never charged. They do say a negative balance blocks free models (402). So the adapter also records OpenRouter's reported `usage.cost`, and the live test asserts it is 0.

### Decisions (taken here, recorded for review)

1. **Own REST client**, matching the Gemini adapter. No SDK, so errors map exactly onto the gateway's taxonomy.
2. **`provider.data_collection: "deny"` on every request.** Providers that store or train on prompts are skipped. Atlas only sends public data, or data the person agreed to, to cloud models, but this keeps it out of training sets too. If it ever leaves no free provider for a model, OpenRouter answers 503, which falls through to the next provider.
3. **`require_parameters: true` for structured requests only.** Otherwise a provider that cannot honour `response_format` would silently ignore it. Plain requests stay unrestricted.
4. **429 handling.** OpenRouter sends `X-RateLimit-Reset` (not `Retry-After`) for its free limits. A reset more than 5 minutes away is treated as the daily quota (`QuotaExhausted`), and anything sooner as a rate limit, with the wait passed on.
5. **Errors inside a 200.** OpenRouter can return an `error` object with status 200, either at the top level or on the choice, and `finish_reason: "error"`. These are classified like the matching HTTP status.
6. **No streaming and no embeddings**, the same as Gemini.

Error mapping (openrouter.ai/docs/api-reference/errors):

| OpenRouter's error | Category |
|---|---|
| 400, 413, 422 | `InvalidRequest` |
| 401; 403 without moderation or budget details | `Auth` |
| 402 (negative balance or spending limit); 403 with `limit_source` (budget) | `QuotaExhausted` |
| 403 with moderation `reasons`, `flagged_input` or guardrail `patterns` | `ContentFiltered` |
| 429 resetting within 5 minutes, carrying the wait | `RateLimited` |
| 429 resetting later | `QuotaExhausted` |
| 404, 408, 5xx (including 503 "no provider meets your routing requirements"); network failure | `Transient` |
| Empty answer; no choices; non-JSON body | `MalformedOutput` |

OpenRouter's message, `metadata.raw` and `flagged_input` are never passed on, because they can quote the user's text. Only the status and OpenRouter's short `error_type` are kept.

### Free limits and terms (from OpenRouter's docs, read 2026-12-22)

- Free models allow **20 requests a minute and 50 a day** for the whole account. The daily limit rises to 1,000 once 10 credits have ever been bought. Atlas tries Gemini first, so OpenRouter serves only its fallbacks.
- OpenRouter's terms require users to be **18 or older**, and some model providers restrict certain countries. [CONFIRM: same decision as Gemini's terms in AI-M2: Atlas's minimum age and launch regions.]

### Technical audit

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build Atlas.slnx` (Debug and Release, warnings are errors) | 0 warnings, 0 errors |
| Backend tests | `dotnet test --solution Atlas.slnx` | **344 passed, 4 skipped** (the opt-in live tests) |
| Adapter | `OpenRouterAdapterTests` (40) | Covers: endpoint and Bearer key with no referer; zero price ceiling and data-collection refusal on every request; strict JSON schema with `require_parameters`; JSON mode; paid model ids never sent (4 cases); content, usage and cost, without the reasoning; content-filter and length stops; 7 odd 200 bodies, including errors inside a 200; the 16-case error matrix; `Retry-After`; minute versus daily limits from `X-RateLimit-Reset`; network failure; no key means nothing is sent; key rotation; no embeddings; and, through the gateway, an OpenRouter 503 falling back to the next provider |
| Start-up guard | `AiConfigurationTests` | A free-marked OpenRouter model without `:free` stops the app; shipped OpenRouter models are all `:free`, in priority order |
| Tests can fail | Mutation check | Removing the before-sending guard and the price ceiling failed 5 adapter tests; restored |
| EF model drift | `has-pending-model-changes` (AiDbContext) | No pending changes; this milestone adds no schema |
| Migrations | `Atlas.MigrationService` on the local database, run twice | Seeds the 3 OpenRouter models; the second run changes nothing |
| Packages | `dotnet list package --vulnerable --include-transitive` | No vulnerable packages |
| Live check | `ATLAS_LIVE_AI=1 dotnet test --filter-class "*OpenRouterLiveTests"` | **Pending:** waiting for the OpenRouter key |

## AI-M2 verification log (2026-12-22, run on the development machine)

**Status: complete.** The live check passed against the real Gemini API on 2026-12-22.

The first key saved was refused with `401 UNAUTHENTICATED` (`ACCESS_TOKEN_TYPE_UNSUPPORTED`), and the adapter correctly classified that as `Auth`. The cause was the wrong value having been copied: the saved value did not match the AI Studio key `atlas-dev-local`. Once the right key was saved, the live check passed.

New AI Studio keys (since 28 May 2026) are "auth keys" in a different format from the old 39-character `AIza…` keys, so Atlas never checks a key's format.

### What was built

- `Providers/Gemini`: an `IChatClient` over REST `POST v1beta/models/{model}:generateContent`, registered as the `Gemini` provider. The key is sent in the `x-goog-api-key` header and read on every call, so a new key needs no restart. The system prompt goes in `systemInstruction`, and roles map to `user` / `model`. Structured output uses `responseMimeType: application/json` plus `responseJsonSchema`, with `$schema` removed. Temperature is sent only when asked for. Thought parts are skipped, and thinking tokens count as output.
- Two Gemini models in `ai.json`, seeded into `ai.model_registry`. Both are free tier, with 1,048,576 input tokens, native JSON schema and function calling, according to Google's model pages checked on 2026-12-22. Google does not publish their free-tier limits, so the limit columns stay empty.
  - `gemini-3.5-flash-lite`: priority 10, Active. In the live check it returned schema-valid JSON in 1.2 s.
  - `gemini-3.8-flash`: priority 20, **Degraded**. In live checks it answered `503 UNAVAILABLE` after 82 s, then nothing within 170 s. Putting it first would make every request wait for the gateway's 30-second timeout before falling back, so it is tried only after the Active model. Re-check it in AI-M6, when health tracking arrives.
- A `priority` column on `ai.model_registry` (migration `AiModelPriority`), so a provider's models are tried in the order chosen rather than alphabetically.

### Decisions (taken here, recorded for review)

1. **Own REST client, not the Google.GenAI SDK (2.7.0).** Errors must map exactly onto the gateway's taxonomy, and canned HTTP responses make that testable. The adapter is about 300 lines with no new dependency.
2. **generateContent, not the Interactions API.** Google now recommends the Interactions API and calls generateContent "legacy", but says it "remains fully supported" and gives no end date. Interactions support in the .NET SDK is still a preview. Switching later stays inside the adapter.
3. **No automatic HTTP retries.** The app-wide HTTP defaults retry 429 and 5xx responses. That would resend AI requests and spend free quota behind the gateway's back, so the adapter owns its HTTP client. Retries arrive with the gateway's resilience work in AI-M6.
4. **No Gemini embeddings.** Embeddings run on the local model (AI-M4): private text stays local, and vectors from different models cannot be mixed.
5. **Error mapping** (Google's error table, aistudio.google.com/docs/api-errors):

   | Google's error | Category |
   |---|---|
   | 400 with `API_KEY_INVALID`; 400 `FAILED_PRECONDITION` (free tier not offered in the region); 401; 403 | `Auth` |
   | 402 (prepaid credit used up) | `QuotaExhausted` |
   | 429 whose quota id or message says per-day | `QuotaExhausted` |
   | Any other 429, carrying Google's `RetryInfo` delay | `RateLimited` |
   | 404 model not found | `Transient`, so another provider may answer |
   | 5xx; network failure | `Transient` |
   | Other 400 | `InvalidRequest` |
   | `promptFeedback.blockReason`; safety finish reasons | `ContentFiltered` |
   | Empty answer; `MALFORMED_RESPONSE`; non-JSON body | `MalformedOutput` |

   Google's own message text is never passed on, because it can quote the request.
6. **The integration tests never call Google.** The test factory switches cloud providers off, even when a developer's user secrets hold a key. The live test is opt-in (`ATLAS_LIVE_AI=1`) and sends only a made-up public question.

### Needs the product owner's decision: Google's free-tier terms

From Google's Gemini API additional terms (aistudio.google.com/docs/terms, read 2026-12-22):

- On the free tier, Google may use prompts and responses to improve its products, and human reviewers may read them. Atlas already sends cloud models only public data, or data the person agreed to after the AI notice, and never private documents.
- Apps on the free tier must not be aimed at, or likely to be used by, people under 18.
- Apps serving users in the EEA, the UK or Switzerland must use the paid tier.

[CONFIRM: Atlas's minimum user age and launch regions. If under-18s or EEA/UK/Swiss users are expected, Gemini must run on the paid tier for them, or stay off.] Until this is decided, the Gemini key stays a development key.

### Technical audit

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build Atlas.slnx` (Debug and Release, warnings are errors) | 0 warnings, 0 errors |
| Backend tests | `dotnet test --solution Atlas.slnx` | **303 passed, 1 skipped** (the opt-in live test, which passed when run on its own), run again after the model reorder; earlier runs gave the same result |
| Adapter | `GeminiAdapterTests` (34) | Endpoint, header-only key, request shape, schema clean-up, JSON mode; thought parts skipped; usage; five safety finish reasons; blocked prompt; three malformed shapes; the 14-case error matrix; Retry-After from `RetryInfo`; network failure; no key means nothing is sent; key rotation without restart; no embeddings; and, through the gateway, a Gemini 429 falling back to the next provider |
| Tests can fail | Mutation check | Mapping 401/403 to `Transient` failed 2 adapter tests; restored |
| Shipped models | `AiConfigurationTests` | Only free-tier models, each with a check date and source note, in priority order |
| Live check | `ATLAS_LIVE_AI=1 dotnet test --filter-class "*GeminiLiveTests"` | **Passed** with `gemini-3.5-flash-lite`: a real structured answer parsed by the adapter. A direct probe with the same schema: 200 in 1.2 s, finish `STOP`, 18 input and 57 output tokens. `gemini-3.8-flash` was unavailable (see above), and the adapter correctly classified its `503` as `Transient` |
| EF model drift | `has-pending-model-changes`, all five contexts | No pending changes |
| Migrations | `Atlas.MigrationService` on the local database, run twice | Adds `priority`; seeds the 2 Gemini models; the second run changes nothing |
| Secrets | Grep of the change for key patterns; staged-file check; adapter has no logging; no key in any URL | Clean |
| CI | GitHub Actions on PR #1 (run 51079715028) and on main after the merge (run 51080905536), commit e85069c | Backend and frontend jobs passed on both runs |

## AI-M1 verification log (2026-12-22, run on the development machine)

Gate (docs/AI_ARCHITECTURE.md §10): contracts, registry, config binding and policy engine; a fake provider is routed correctly. Met: see the routing and policy tests below.

### What was built

- `Atlas.AI.Contracts` (framework only): `IAiGateway` (`CompleteAsync`, `CompleteStructuredAsync<T>`, `EmbedAsync`), task names, `DataClass`, `AiResult<T>` with provider, model, `WasFallback`, `IsDeterministicFallback`, latency and tokens, the error taxonomy, `IAiConsentReader` and `UntrustedContent.Wrap`.
- `Atlas.AI`: the `Ai` options (from `ai.json` next to each program; keys only from environment variables or user secrets), a start-up validator, the task catalogue, the data policy, the router, the gateway and the `ai.model_registry` table, kept in line with `Ai:Models` by the migration service.

### Decisions (taken here, recorded for review)

1. **No model facts are invented.** The registry ships empty. Each adapter milestone adds its models only after checking limits against the provider's own documentation, with a `LastVerified` date. Until AI-M2, every AI request returns `NoProviderAvailable`, and callers use their deterministic fallback.
2. **Paid use is impossible by default.** `FreeModelsOnly` defaults to true. A provider marked `RequiresBudget` (Grok) is skipped unless `MonthlyBudgetUsd > 0` or `FreeAllowanceVerified` is set, even when enabled. Grok ships disabled.
3. **Local means configured as local.** Only a provider with `IsLocal: true` (Ollama) may see private data without consent. The validator refuses a local provider that has an API key or no endpoint, and refuses a cloud endpoint over plain http.
4. **Consent defaults to none.** Until M6 records AI consent, `NoConsentReader` answers "no consent". Cloud models therefore see public data only, and guests never get consent. When no allowed provider exists, the result is `PolicyBlocked`; it is never sent to the cloud.
5. **Fall-through rules:** Transient, RateLimited, QuotaExhausted and MalformedOutput (including JSON that does not parse) move to the next candidate. InvalidRequest, Auth and ContentFiltered end the request. A timeout (30 s chat, 10 s embeddings, configurable) counts as Transient, but the caller's own cancellation is passed on. Retries, circuit breakers, quotas and de-duplication remain AI-M6.
6. **Nothing a user wrote is logged.** Logs carry the task, provider, model, outcome category and latency only. Failure messages returned to callers never include provider error text.
7. **The registry never deletes.** A model removed from configuration is marked `Deprecated`, so history stays readable.

### Technical audit

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build Atlas.slnx` (Debug and Release, warnings are errors) | 0 warnings, 0 errors |
| Backend tests | `dotnet test --solution Atlas.slnx` | **269 / 269 passed**, run twice in a row after the last change |
| Gate: routing | `AiGatewayTests` (42) with scripted fake providers | Configured order; the answer names provider and model; fall-through on the four recoverable categories and stop on the three request-level ones; content-filter finish reason; unexpected exceptions; per-call timeout; caller cancellation; all-fail keeps every attempt |
| Gate: data classes | `AiGatewayTests` | Private data without consent goes only to the local model; with no local model it is `PolicyBlocked` and no cloud provider is called; cloud only with per-feature consent; guests never consent; low-sensitivity data needs the processing notice; public data never reads consent; the full policy table |
| Guards | `AiGatewayTests` | Grok disabled, enabled without budget (`NeedsBudget`), allowed only with a budget or a confirmed free allowance; free-only skips paid models; a missing key skips the provider quietly; no adapters gives `NoProviderAvailable` |
| Capabilities | `AiGatewayTests` | Itinerary tasks need structured output and ≥ 32k context; Active before Degraded; Disabled and Deprecated never run; embeddings need dimension 768 and are checked on the way back; native schema or JSON mode is requested as the model supports |
| Tests can fail | Mutation check | Letting private data reach the cloud and letting `Auth` fall through each broke the tests (5 failures); restored and rebuilt |
| Config binding | `AiConfigurationTests` (13) | The shipped `ai.json` binds and validates, holds no keys and keeps Grok off; environment variables override it; 9 dangerous or broken settings stop the app at start-up |
| Prompt injection | `UntrustedContentTests` (5) | Wrapped content cannot close its block or open a new one; labels are reduced to plain words; the system prompt stays separate from user text |
| Layering | `LayeringTests` | Modules may reference only `Atlas.AI.Contracts`, never the gateway internals or a provider SDK; the contracts reference only the framework; the gateway references no module; all AI tables are in the `ai` schema |
| Registry | `AiRegistryTests` (3, real PostgreSQL) | Seeding is idempotent, updates changed rows and deprecates removed ones; check constraints refuse impossible rows; the API resolves the gateway and answers `NoProviderAvailable` |
| EF model drift | `has-pending-model-changes` for all five contexts (AI added to CI) | No pending changes |
| Migrations | `Atlas.MigrationService` on the local database | Creates `ai.model_registry` with its unique `(provider, model_id)` index and four check constraints; the registry seed reports 0 added (none configured yet) |
| API start-up | `dotnet run` on port 5080 | `/health/ready` 200 and catalogue requests 200. No error or warning from AI code; the only log entries were load timeouts (see note) |
| Dependencies | `dotnet list package --vulnerable --include-transitive` | None. A new advisory against YamlDotNet 18.1.0 (GHSA-r5w3-c3gf-w53h, transitive via Aspire.Hosting) had stopped the build; it is pinned to 18.1.2 |
| Secrets | grep of the change for key patterns; staged-file check | No keys; `.env` not staged; `ai.json` has no key fields |
| CI | GitHub Actions run 50987276378 on `main` (46c3e19) | Backend and Frontend jobs both succeeded |

### Fixed along the way

- **Consent version.** `appsettings.json` still pinned `Consent:CurrentVersion` to 2026-12-20. That overrode the 2026-12-22 default set in M5, so since M5 new sign-ups recorded the older privacy-notice version. The stale setting is removed, and the sign-up test now checks the recorded version. Only local test accounts were affected; there is no production data.
- **Mail polling in tests.** The integration tests' mailbox helper now retries a dropped or stalled connection until its deadline. One run had lost three tests to the Mailpit container resetting its connections under load.

### Note on this run

The machine was under heavy memory pressure during the audit: other projects' Docker stacks were running, with 0.8 GB of 15.6 GB free. That explains the slow readiness check (44 s) and the timeout entries in the API log. They are not product faults. The containers were left as they were.

### Feature audit

AI-M1 has no user interface, and no frontend file changed, so Playwright and axe were not rerun for it. The next user-visible AI work (AI-M2/M6) gets the full feature audit.

## M5 verification log (2026-12-22, run on the development machine)

### Technical audit

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build Atlas.slnx` (Debug and Release, warnings are errors) | 0 warnings, 0 errors |
| Backend tests | `dotnet test --solution Atlas.slnx` | **200 / 200 passed** (unit, architecture, integration against real PostGIS, Azurite and Mailpit), run twice: before and after the last backend change; the trip tests ran again (17 / 17) after the cross-trip check was added |
| Isolation | `TripTests` | 19 reads and writes on another account's trip all answer `404` (including document download and upload); that account's deletes answer `204` and change nothing (checked afterwards). Items addressed through another of your own trips answer `404 trips.item_not_found` |
| Cascades | `TripTests` | Deleting a trip removes days, activities, stops, stays, journeys, packing, reminders, members and the stored files (blob container checked empty). Erasing an account removes its trips, their files and its reminders |
| Concurrency | `TripTests` + E2E | Stale `version` on a trip or activity answers `409 trips.changed`; the UI says so and offers a reload (tested in two tabs) |
| Reminders | `TripTests` | A due reminder is emailed exactly once (Mailpit count), only to a confirmed address; the claim uses `FOR UPDATE SKIP LOCKED` |
| Query plans | `EXPLAIN` with `enable_seqscan=off` | The trips list uses `ix_trip_members_user_id` then `pk_trips`; the reminder sweep uses the filtered `ix_reminders_due` |
| EF model drift | `has-pending-model-changes` for Platform, Identity, Destinations, Trips (also added to CI) | No pending changes |
| Migrations | `Atlas.MigrationService` | Creates the `trips` schema (11 tables, the deferrable day constraint); a rerun applies nothing. EF's "failed" probe of the missing history table on first run is expected |
| Frontend lint / types / unit / build | `npm run lint`, `tsc -b`, `vitest run`, `npm run build` | Clean, no build warnings; **50 / 50** Vitest; `npm audit --omit=dev`: 0 vulnerabilities |
| End-to-end (API up) | `npx playwright test --workers=4`, 4 viewports | Full suite: **314 passed, 6 skipped by design, 4 failed** (two load-sensitive map checks, two real races fixed below). After the fixes: trips spec **96 / 96** (every test twice on 4 viewports); map spec alone **11 / 11** |
| End-to-end (API down, as in CI) | same, API stopped | **166 passed, 158 skipped with a stated reason, 0 failed** |
| API log | the API's log for the whole E2E run | No `ERR` or `WRN` lines |
| Accessibility | axe WCAG 2.x A/AA on My trips (empty and with a trip), New trip with search results, the trip page with a plan, the add-plan dialog, and every tab; both themes, 4 viewports | No violations |

Security review:
- Every query is scoped through the trip's member rows for the session user (`TripAccess`); a trip that is not yours is indistinguishable from one that does not exist. Writes need Owner or Editor; deleting needs Owner. Reminders are listed and deleted only by their author.
- Documents: the type is judged from the file's first bytes (PDF, JPEG, PNG, WebP), not its name or the browser's claim; at most 10 MB each, 50 per trip, 200 MB per account. Files sit in a private container under server-chosen names, never public URLs or SAS links; downloads go through the API as attachments with `Cache-Control: private, no-store`, `nosniff` and `Content-Security-Policy: sandbox`. File names are cleaned before storage and in `Content-Disposition`. An upload that fails after storing the file removes it.
- Reminder emails are HTML-encoded, go only to confirmed addresses, and link only to the app's own trip page.
- Limits on everything a user can add (200 trips, 30 places, 40 plans a day, 60 stays, 300 packing items, 50 reminders, 90-day trips, reminders under two years ahead). Dates outside 2000–2100 are refused.
- No payment data: the forms ask for booking references only and say "never card details".
- DPDP: trips (with document details) are in "Download my data" and erased with the account, files included (tested). The privacy notice now covers trips, private documents and reminder emails (below); its version moved to 2026-12-22, so new sign-ups record consent to this text. Uploaded documents never leave Atlas: no AI or other provider sees them.

### Feature audit

Checked by E2E on desktop 1440, laptop 1280, tablet 820 and mobile (Pixel 7), and by screenshots of a sample trip at desktop and mobile sizes in the dark theme:

| Page | Loading | Empty | Error | Success |
|---|---|---|---|---|
| My trips | card skeletons (tested with a held response) | "No trips coming up" with "Plan a trip"; "No past trips yet" | alert with Try again (tested) | upcoming (ongoing first) and past tabs in the address; dates, places, "Starts in 18 days" / "Day 3 of 5", status, plan count |
| New trip | "Loading the place…" when started from a place | – | field errors from the server; length checked as you type | name, dates with a day count, places in order, time zone, currency; "Plan a trip here" fills the place and name |
| Trip, day by day | skeleton | "Nothing planned" per day | dialog keeps what was typed and shows the reason (tested); stale edit explained with a reload | plans with times, place, cost and reference; move earlier/later, move to another day, day names and notes; the day's journeys and nights; estimated total; route with catalogue and typed places |
| Stays & travel | – | "No stays yet", "No journeys yet" | inline error | nights counted, local times, "outside the trip's dates" note |
| Documents | skeleton | "No documents yet" | wrong type or size refused with the reason (tested) | list, download, delete with confirmation, storage used |
| Packing | skeleton | "Nothing on the list yet" | inline error | groups, ticks, "1 of 2 packed", untick everything |
| Reminders | skeleton | "No reminders set" | field error for a time in the past (tested) | scheduled or sent |
| Not your trip | – | – | "We couldn't find that trip" (tested) | – |

Found and fixed during the audit:
- **Typing could be wiped** in the packing, reminder and "Or type a place" boxes: the box was cleared when the save finished, so anything typed meanwhile was lost (caught by E2E on laptop and mobile). The box now clears as soon as the item is sent and gets the text back if the save fails.
- **A ticked packing item flicked back** for a moment before the save registered (E2E: "clicking the checkbox did not change its state"). Each item now holds its own tick state from the click.
- The plan's side column squeezed the day cards between 1024 and 1280 px; the plan is one column (route first) until 1280 px.
- Validation errors on nested bodies came back as `body.title`; they are now keyed `title`, as the forms expect (ValidationBehavior, all modules).
- The two map failures in the full run (frame rate on desktop, map readiness on mobile) came with 4 workers plus a browser session on the same machine; the map spec passes alone (11 / 11). Same load sensitivity as noted in M4.

### Decisions (made without a checkpoint, per the standing instruction)

- **Hard delete**: deleting a trip removes it, its children and its files at once; the dialog says it cannot be undone and lists what goes with it.
- **Membership from day one**: access goes through `trip_members` (Owner only for now), so M7 sharing adds rows, not a new access model.
- **Places are slug snapshots**, not foreign keys into the catalogue schema: modules stay independent and a trip keeps its names.
- **Days are rows**, one per date, created with the trip; the unique (trip, date) constraint is deferrable so a date shift moves every day in one transaction. Shortening is refused rather than silently deleting days that have plans or notes.
- **"Today" is the trip's time zone** (IANA names only); transport times are local wall-clock times with no offset, because that is what tickets show.
- **Stays and journeys may fall outside the trip's dates** (a flight the night before is normal); the UI notes it.
- **Documents go through the API** (10 MB), not browser-to-storage SAS uploads: one place to check type, size and quota. Files are stored exactly as uploaded (no re-encoding of PDFs or scans).
- **Reminders are at most once**: a reminder is marked sent when claimed, so a crash mid-send can lose one but never send two.
- The currency defaults to the first place's country, else INR; it is only a label for estimates (no conversion until the budget milestone).

## M4 verification log (2026-12-21 to 2026-12-22, run on the development machine)

### Technical audit

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build Atlas.slnx` (Debug and Release, warnings are errors) | 0 warnings, 0 errors |
| Backend tests | `dotnet test --solution Atlas.slnx` | **147 / 147 passed** (unit, architecture, integration against real PostGIS, Azurite and Mailpit). One earlier run logged an `ERR` line from the M2 profile-handle race test, which forces a unique-key clash on purpose; EF Core logs the caught exception. The final run had none |
| Distances | `MapTests`, `VisitedAndRouteTests` | Every sight distance and route leg is checked against an independent WGS 84 (Vincenty) calculation, itself checked against the published Flinders Peak–Buninyong case (54.972 km); within ±0.02 km (sights) and ±0.06 km (legs). Radius edges tested both ways: the farthest sight is in at d + 0.05 km and out at d − 0.05 km; Tokyo is in/out of a Kyoto search at ⌈d⌉ + 1 / ⌊d⌋ − 1 |
| Query plans | `EXPLAIN` with `enable_seqscan=off` | `ST_DWithin` uses the GiST index `ix_attractions_location` |
| EF model drift | `has-pending-model-changes` for Platform, Identity, Destinations | No pending changes |
| Clean-database migrations | `Atlas.MigrationService` against a new empty database | Migrates; 67 places and 500 sights (all 67 places covered); reseeding changes nothing (tested). EF's "failed" probe of the missing history table on first run is expected |
| Frontend lint / types / unit / build | `npm run lint`, `tsc -b`, `vitest run`, `npm run build` | Clean, no build warnings; **34 / 34** Vitest; `npm audit --omit=dev`: 0 vulnerabilities |
| End-to-end (API up) | `npx playwright test --workers=4`, 4 viewports | **270 passed, 6 skipped by design, 0 failed** |
| End-to-end (API down, as in CI) | same, API stopped | **166 passed, 110 skipped with a stated reason, 0 failed** |
| Payload | E2E + integration | `/map/places` for the whole catalogue is under 16 KB. The map engine (993 kB, 263 kB gzipped) and its worker load only on pages with a map; the Destinations page loads neither (tested) |
| Frame rate | E2E, mouse drag across the world map, `requestAnimationFrame` timing | Desktop **60.0 fps** (longest frame 17 ms), laptop **59.5 fps** (longest 33 ms). Headless Chromium with software WebGL on the development machine, one test at a time; not a measurement on real devices. Not measured on tablet or mobile (touch) |
| Real tiles | Headless Chromium against OpenFreeMap, both themes | Style, sprites, fonts and 13–14 vector tiles (~0.5 MB) load; no console errors |
| Accessibility | axe WCAG 2.x A/AA on the map (guest and signed in, with a place selected), a place page with sights and mini map, and the visited dialog; both themes, 4 viewports | No violations (after the fix below) |

Security review:
- New SQL interpolates only fixed fragments and M3's parameterised filter builder; coordinates, radius, ids and limits are Npgsql parameters. Inputs are range-checked (lat −90–90, lon −180–180, radius 1–500 km or 0.1–50 km for sights) and every list is capped (20 places, 30 or 50 sights).
- Visited places and routes are filtered by the session user. Another person's collection answers `404 collections.not_found` on the route endpoint, as on every other collection route (tested). Guests get `401`; `visited` is always null for guests.
- Limits: 2,000 visited places; years 1900 to the current year.
- DPDP: visited places are in "Download my data" and erased with the account (tested). The privacy notice now lists saved, collected and visited places and explains the map tiles (below). Its version moved to 2026-12-21, so new sign-ups record consent to this text.
- Third party at runtime: the browser fetches map tiles from OpenFreeMap. That shows them the visitor's network address and the map area, nothing about the account; saved and visited places are drawn locally. No key, no cost.
- Wikidata is used only by the offline seed tool (`tools/seed/fetch-attractions.mjs`), which sends place coordinates and nothing personal.
- Done in M13: the SPA needs a CSP allowing `https://tiles.openfreemap.org` (connect-src, img-src) and `worker-src 'self' blob:`, and must serve `.mjs` as JavaScript (recorded in ADR-0007).

### Feature audit

Checked by E2E on desktop 1440, laptop 1280, tablet 820 and mobile (Pixel 7), and by screenshots with real tiles in both themes:

| Page | Loading | Empty | Error | Success |
|---|---|---|---|---|
| Interactive map | skeleton, "Loading the map…", list skeleton | "No places match these filters"; "No places in this part of the map"; layer hidden message; "Nothing within 100 km" | places: alert with Try again (tested); base map fails: designed message, list still works (tested); no WebGL: designed message, list still works (tested) | clustered places with counts, saved and visited layers, filters in the address bar, selected-place panel, "What's near", places in view as an accessible list, collection route with legs and total |
| Place page, sights | map and list skeletons | "We don't list any sights within this distance yet" | error with Try again | sights closest first with distances (m under 1 km), mini map, Wikidata and OpenStreetMap credit |
| Visited (place page) | spinner on save | "I've been here" | error shown in the dialog | year optional, change or remove; button shows "Visited in 2019" |
| Bucket list | skeletons | "No visits recorded yet" | per-section error with Try again | "Places you've been" with years; "See them on the map" |
| Collection | – | route link hidden below two places | – | "Show the route on the map" |

Found and fixed during the audit:
- **The map never drew in a production build.** MapLibre looks for its worker next to its own module, which bundling moves. The worker URL is now set explicitly.
- **The map frame collapsed to zero height**, so the map was blank while reporting "ready". MapLibre's stylesheet outranked Tailwind's layer. Fixed with an inline style; the tests now check the canvas fills its frame.
- **A cleared search could come back** (from M3): picking a filter right after clearing the search box rebuilt the address from the previous render and restored the old query (seen on tablet). The Destinations and map pages now build on the address as it is. Repeated runs pass.
- Cluster circles had no counts; dark-theme map controls were bright white boxes; a "Sign in" link inside a sentence had no underline (axe); sight lines repeated the kind ("Museum, museum in …"). All fixed.
- Two "Wikidata" links on a place page broke an M3 test's locator; the sources list is now labelled.
- The Wikidata import timed out on dense cities. It now fetches candidates and labels in two steps, halves the radius after a timeout and skips (rather than stops) a place it cannot fetch.
- One map filter test failed once under load during the fixes and did not reproduce in 24 further runs; noted, not explained.

### Decisions (made without a checkpoint, per the standing instruction)

- **Base map: OpenFreeMap** (OpenStreetMap data, free, no key), `positron` and `dark` styles, overridable by environment variable. Tests replace the style with a plain local one, so CI never depends on it.
- **Sights from Wikidata (CC0)**: up to 8 per place within 15 km (cities and towns) or 40 km, of five kinds, with articles in at least 4 Wikipedias. 500 sights. Twelve places have fewer than 8 (Rishikesh 2; Gangtok and Leh 3). Some Wikidata classes are odd (Heliopolis is filed as a place of worship); left as published, for the editorial review.
- **Visited places** are a separate private list with an optional year, not a flag on saved places.
- **Routes** are straight great-circle legs between a collection's places, labelled as such ("real journeys are longer"). Road routing comes with trip planning.
- **Accessibility**: every map has a text equivalent beside it; the map is never the only way to reach a place.
- The map engine gets its own chunk and the build warning limit is set just above it (1,100 kB), with the reason in `vite.config.ts`.

## M3 verification log (2026-12-21, run on the development machine)

### Technical audit

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build Atlas.slnx` (Debug and Release, warnings are errors) | 0 warnings, 0 errors |
| Backend tests | `dotnet test --solution Atlas.slnx` | **122 / 122 passed** (unit, architecture, integration). Integration runs against real PostGIS, Azurite and Mailpit containers; 0 error lines in the test-host log |
| EF model drift | `has-pending-model-changes` for Platform, Identity and **Destinations** | No pending changes; the Destinations check is now in CI |
| Clean-database migrations | Integration fixture migrates a fresh container; `Atlas.MigrationService` against compose Postgres | All three migrate; seeder reports "67 places"; a second run changes nothing (tested) |
| Query plans | Integration test runs `EXPLAIN` for each search shape with `enable_seqscan=off` and asserts the index used | Full-text GIN, trigram GIN, `styles` GIN, `best_months` GIN and the GiST location index (nearby, KNN) are each used |
| Frontend lint / types / unit / build | `npm run lint`, `tsc -b`, `vitest run`, `npm run build` | Clean; **29 / 29** Vitest |
| End-to-end (API up) | `npx playwright test --workers=4`, 4 viewports, real API + Mailpit + Azurite | **228 passed, 4 skipped by design, 0 failed.** In the full run 4 laptop tests failed while the local Azurite emulator stalled for ~25 s (API log: blob health check 23–26 s); the same 4 passed on rerun. At 9 workers the machine is too loaded for the 15 s waits; 4 workers is the local setting |
| End-to-end (API down, as in CI) | same, API stopped | **154 passed, 78 skipped with a stated reason, 0 failed** |
| Accessibility | axe WCAG 2.x A/AA on Discover, Destinations (filtered), a place page, Bucket list (signed in) and the collection dialog, both themes, 4 viewports | No violations |
| Console | E2E fixture fails any test with a browser console error | None |

Security review:
- Catalogue SQL is built from fixed fragments; every user value is a Npgsql parameter. `LIKE` input is escaped (`EscapeLike`, unit tested). Text is capped at 100 characters, styles at 5, page size at 60.
- Keyset cursors carry the sort and a filter fingerprint; a cursor from another search, or a tampered one, is a `400`, never a wrong page.
- Saved places and collections are always filtered by the session user id. Another person’s collection id answers `404 collections.not_found` on every route (read, rename, delete, add, remove), so ids cannot be probed. Guests get `401`.
- Limits: 500 saved places, 50 collections, 200 places per collection; names 60 and descriptions 280 characters.
- DPDP: saved places and collections appear in "Download my data" (`savedInOtherAreas.bucketList`) and are erased before the account is deleted (tested). Modules contribute through `IPersonalDataContributor`, so Identity does not depend on Destinations (architecture test).
- No new secrets, keys or third-party calls at runtime. Wikidata is used only by the offline seed tool.

### Feature audit

Checked in the browser and by E2E on desktop 1440, laptop 1280, tablet 820 and mobile (Pixel 7):

| Page | Loading | Empty | Error | Success |
|---|---|---|---|---|
| Discover | card and continent skeletons | "Nothing in the catalogue fits this yet"; style rows fall back to the style without the month, and say so | per-row error with Try again | in-season row, style rows (signed in) or "Easy on the budget", next month, continents |
| Destinations | skeleton grid, spinner in the search box, "Searching…" | "No places match" with clear | error with Try again (tested by aborting the request); "Show more" errors keep the loaded results | typo-tolerant search, filters kept in the URL (survive reload), style chips, Show more (keyset) |
| Place page | skeleton | "We couldn’t find that place" + search link (404 shown at once, no retries) | error with Try again | season strip, budget, styles, currency, save, add to collection, nearest places in the person’s km/mi, sources with Wikidata link |
| Bucket list | skeletons | "Nothing saved yet", "No collections yet" | per-section error with Try again | saved grid, collections with previews, create form |
| Collection | skeleton | "No places in this collection yet" | "We couldn’t find that collection" for unknown or another person’s id | rename, delete (saved places kept), remove a place |

Found and fixed during the audit:
- **Search box lost typing while results loaded.** The debounce restarted on every re-render, so a fast typist’s last letters could be dropped. It now depends only on the text (`useEffectEvent`) and clearing applies at once.
- **"Not found" took ~7 s to appear.** Queries retried every error three times. Client errors (4xx) are no longer retried; network and server errors are retried twice (`shouldRetry`, unit tested).
- **Saved-places list crashed** (country not loaded by a projection). Fixed with an explicit include; covered by the integration test.
- **Test host logged "data_protection_keys does not exist"** at start-up. Migrations now run before the host starts.
- Render-time `new Date()` calls moved into `useCurrentMonth()` (lint: react purity).

### Deviations from the M0 design (deliberate)

- Trip styles are a `text[]` column checked against a fixed list, not `categories` tables. Ten styles do not need joins; revisit if editors need to add styles.
- Regions, cities, attractions, images and reviews are not in M3. Attractions and maps come with M4; images need a licensed source first.
- Population was dropped: Wikidata mixes city, metro and district figures, so it would mislead.
- The editorial text (summaries, best months, budget tier) was written for Atlas and is marked `[CONFIRM: editorial review]` in the seed file’s notice. It must be reviewed by a person before launch. Coordinates and country facts come from Wikidata (CC0) and are attributed on every place page.

## M2 verification log (2026-12-20, run on the development machine)

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build Atlas.slnx` (warnings are errors) | 0 warnings, 0 errors |
| Backend tests | `dotnet test --solution Atlas.slnx` | **71 / 71 passed**: unit 25, architecture 8, integration 38. Integration runs against real PostGIS, Azurite and Mailpit containers and reads the real emails |
| EF model drift | `has-pending-model-changes` for `PlatformDbContext` and `IdentityModuleDbContext` | No pending changes (both now checked in CI) |
| Clean-database migrations | Integration fixture migrates a fresh container; `Atlas.MigrationService` against compose Postgres | Platform and identity migrations apply |
| Frontend lint / types / unit / build | `npm run lint`, `typecheck`, `test`, `build` | Clean; **18 / 18** Vitest |
| End-to-end | `npx playwright test`, 4 viewports, real API + Mailpit + Azurite | **188 passed, 4 skipped, 0 failed** (192 checks). Skips are by design: sidebar test below `lg`, drawer test above it. During the run the API logged no 500s and Postgres did not restart |
| Accessibility | axe WCAG 2.x A/AA on sign-in, sign-up, forgot password, privacy, profile and settings (signed in), both themes | No violations |

What the tests prove (selected):
- Register, confirm by the emailed link, sign in, session, sign out; links are single-use and tamper-proof.
- No account enumeration: register, forgot password and sign-in answer identically for known and unknown addresses; weak-password errors do not depend on whether the address exists.
- Lockout after 5 wrong passwords, even against the right one; a password reset lifts it.
- Session cookie is HttpOnly and SameSite=Lax; outside Development it is `__Host-` prefixed and Secure.
- Requests without the antiforgery token are refused; auth endpoints are rate limited (429).
- Changing the password or "sign out everywhere" ends other sessions (security stamp checked on every request in tests).
- **Cross-account isolation**: another user (or a guest) gets 404 for a private profile and its photo; `/me`, updates and the data export only ever touch the session's own account, even when another user's id is sent in the body.
- Avatars: type decided by content, not name; 5 MB cap; decompression-bomb guard; cropped to 512 px WebP; EXIF/GPS removed (checked byte-for-byte).
- Account deletion requires the password and removes the user, profile, preferences, consents and photo; an anonymous audit row remains.

### Fixed during M2 verification

- **Postgres crashed under parallel E2E load (compose only).** Postgres ran as PID 1 in its container and adopted the healthcheck's orphaned `pg_isready` when Docker killed a slow check; Postgres 18 treated that child's exit code 2 as a crashed backend and restarted all connections ("database system is in recovery mode"), which surfaced as API 500s. Fixed with `init: true` and an exec-form healthcheck in `compose.yaml`. Verified: no restarts in later runs.
- **Unhandled exceptions were not logged.** A 500 left no stack trace. `UnhandledExceptionLogger` now logs every unhandled exception with its trace id; requests the client abandoned are recorded as 499 at debug level, not as server errors.
- **Guest-redirect tests assumed a live API.** CI runs the browser tests without the API. There the account pages rightly show "Can’t check whether you’re signed in" instead of guessing; the tests now assert that state when the API is down (no API: 146 passed, 46 skipped with a stated reason, 0 failed).
- **Stale variable names** in `.env.example` (`Email__SmtpHost`, `App__PublicBaseUrl`) corrected to the names the code reads.

### Known limits (by design, tracked)

- Under the full parallel E2E load on this machine, one Azurite blob health check timed out (14.7 s) and was reported unhealthy once; no user request failed. Local emulator latency, kept on watch for M13 performance work.

- Account emails are queued in memory with retries (1 s, 5 s, 20 s). An email queued when the API crashes is lost; the person can ask for another link. Solved in M13: emails now wait in the database.
- `home_city` is free text until destinations exist (M3).
- The privacy notice and terms are a **draft** marked as such on the page, with a `[CONFIRM: grievance officer]` placeholder. They need legal review before public launch.

## M1 verification log (2026-12-20, run on the development machine)

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build Atlas.slnx` (warnings are errors) | 0 warnings, 0 errors |
| Backend tests | `dotnet test --solution Atlas.slnx` | **17 / 17 passed**: unit 5, architecture 4, integration 8 (against a real `postgis/postgis:18-3.6` container via Testcontainers) |
| EF model drift | `dotnet ef migrations has-pending-model-changes` | No pending changes |
| Frontend lint | `npm run lint` (oxlint) | Clean |
| Frontend types | `npm run typecheck` | Clean |
| Frontend unit | `npm test` (Vitest) | **8 / 8 passed** (search ranking, API client) |
| Frontend build | `npm run build` | OK; largest chunk is react at 98 KB gzip; no size warning |
| End-to-end | `npx playwright test` on 4 viewports (1440, 1280, 820 touch, Pixel 7) | **148 passed, 4 skipped, 0 failed**, run while the real API was up. The 4 skips are by design: the sidebar test does not apply below `lg`, the drawer test does not apply above it |
| Accessibility | axe WCAG 2.x A/AA on `/`, `/discover`, `/settings`, both themes, all viewports | No violations (part of the E2E run) |
| Live stack | Compose Postgres, then `Atlas.MigrationService`, then `Atlas.Api` | Migration applied (4 platform tables). `GET /api/v1/meta` returns `database: "connected"`. `/health/ready` returns 200. Security headers present. Unknown route returns ProblemDetails with traceId. 650 rapid requests to `/api/v1/meta` returned 596 × 200 and 54 × 429. The limit is 600 per IP per minute, and 4 requests made just before in the same window account for the difference |
| Compose file | `docker compose config` | Valid |

### Fixed during M1 verification

- **Search ranking.** "budget" opened Destinations, because cmdk's fuzzy match weighed descriptions as heavily as names. Ranking is now our own (`search-ranking.ts`, unit-tested): name prefix, then word start, then substring, then description.
- **Contrast.** `--ink-faint` (light) was 4.2:1 on surface. Darkened from #7a7164 to #6b6255; now passes AA.
- **OpenAPI.** The document listed `/api/v{version}/meta`. Now generated per version with `Asp.Versioning.OpenApi`, so it lists `/api/v1/meta`. An integration test pins this.
- **E2E console guard.** This guard fails any test that logs a browser error. It now ignores the browser's "failed to load resource" line only for `/api` and `/health` calls, and only when the API is down or a test deliberately breaks it. The UI's error state is asserted on its own.

### Open item (needs the product owner)

- **Aspire AppHost run.** `Atlas.AppHost` builds, but on first run Aspire asks Windows to trust the ASP.NET Core development certificate. A system security dialog appears. The run waits there until someone answers it. That choice is yours, so it was not clicked. To finish this check, run `dotnet dev-certs https --trust`, accept the prompt, then run `dotnet run --project src/Atlas.AppHost`. The individual services are proven above without Aspire.

## M0 verification log

- Repository was new and empty, so there was no existing code to preserve.
- Toolchain checked with live commands. .NET SDK 10.0.405 has since been installed per-user at `%USERPROFILE%\.dotnet`; no admin rights are needed.

## Needed from the product owner later

1. Gemini and OpenRouter API keys (AI-M2 / AI-M3). Store them in user-secrets, never in the repository.
2. A host for the public launch (M13): any Linux server with Docker, a domain name, an email service, and a place outside the server for copies of the backups. Nothing has been bought.
3. Grok stays disabled unless a free allowance or an approved budget exists.
4. Editorial review of the seed data before launch: M3 place text (`[CONFIRM: editorial review]`) and the M4 sights from Wikidata.
5. Legal review of the privacy notice, which now also covers visited places and map tiles. Decide whether people who signed up under the 2026-12-20 version must be asked to agree again.
6. Legal review of the AI notice (M6, reworded in AI-M8 for the trip assistant): whether to name the AI companies, and the 18+ rule.
7. For the community (M10), before the public launch: legal review of its rules and privacy text, a grievance officer with contact details and answer times [CONFIRM: name and contact], the minimum age [CONFIRM: age], and who will moderate.
8. For a nightly evaluation in GitHub (AI-M9, optional): add a Gemini key as the repository secret `GEMINI_API_KEY`. Without it the nightly run does nothing.
9. A weather provider for commercial use before launch (M11): Open-Meteo's paid plan or another. Until then forecasts stay off in production.
