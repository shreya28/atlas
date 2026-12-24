# API Documentation

The live, authoritative contract is the generated OpenAPI document (`/openapi/v1.json`, browsable through Scalar at `/scalar` in Development). This file records conventions and a per-milestone endpoint index.

Conventions: see [CONVENTIONS.md § API](CONVENTIONS.md#api).

Authentication: cookie session (`.Atlas.Session`, HttpOnly, Secure, SameSite=Lax) plus an antiforgery header `X-XSRF-TOKEN` on state-changing requests.

## Endpoint index

| Milestone | Endpoints |
|---|---|
| M1 | `GET /health/live`, `GET /health/ready`, `GET /api/v1/meta` |
| M2 | `auth/*`, `me/*`, `profiles/{handle}` (below) |
| M3 | `destinations*`, `me/saved-places*`, `me/collections*` (below) |
| M4 | `destinations/{slug}/attractions`, `map/*`, `me/visited-places*`, `me/collections/{id}/route` (below) |
| M5 | `trips*` (below) |
| M6 | `planner/*` (below) |
| M7 | `trips/invitations*`, `trips/{id}/members*`, `ideas*`, `messages*`, `documents/{id}/sharing`, `notifications*`, `/hubs/live` (below) |
| M8 | `expenses`, `exchange-rates`, `trips/{id}/expenses*`, `trips/{id}/settlements*`, `trips/{id}/budget` (below) |
| M9 | `journals*`, `media*`, `albums*` (below) |
| AI-M7 | `memories/search`, `destinations/suggestions` (below) |
| M10 | `community/*`, `moderation/*` (below) |
| M11 | `outlook` (below) |
| AI-M8 | `planner/trips/{id}/assistant*` (below) |
| M12 | `statistics` (below) |
| AI-M9 | `admin/ai/*` (below) |
| M13+ | *added as implemented* |

## M1 endpoints

| Method and path | Auth | Rate limited | Response |
|---|---|---|---|
| `GET /health/live` | none | no | `200` while the process is running |
| `GET /health/ready` | none | no | `200` when the database is reachable, otherwise `503` |
| `GET /api/v1/meta` | none | yes (600 per IP per minute; `429` problem+json with `Retry-After` and `errorCode: rate_limited`) | `{ name, version, environment, serverTimeUtc, database: "connected" \| "unavailable" }` |

OpenAPI: `/openapi/v1.json`, with the Scalar UI at `/scalar`. Both exist only in Development and Testing, never in Staging or Production.

Every `/api` response carries `Cache-Control: no-store`, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY` and a deny-all `Content-Security-Policy`. Errors are RFC 9457 ProblemDetails with a `traceId`.

## AI-M9 endpoints

For the Admin role only: `401` without a session, `403` for everybody else, moderators included.

| Method and path | Response |
|---|---|
| `GET /api/v1/admin/ai/usage?days=7&task=&model=` | Figures from `ai.usage_records`. `days` 1 to 90, in UTC, today included; `model` as `provider/model`. `{ from, to, keptForDays, totals, days[], models[], tasks[], failures[], now[], spend[] }` |
| `GET /api/v1/admin/ai/evaluations` | The last ten evaluations, newest first, each with its scenarios, scores from 0 to 1 and averages |
| `GET /api/v1/admin/ai/evaluations/status` | `{ running, nightlyHourUtc }` for this server |
| `POST /api/v1/admin/ai/evaluations` | `202`; it runs in the background. `409` `evaluation.running` if one is |

## M12 endpoint

`GET /api/v1/statistics` counts the caller's finished trips, visited places and memories at that moment. It takes no parameters and never shows anybody else's.

- `totals`: `{ trips, days, km, kmIsPartial, countries, continents, places, entries, media }`. `kmIsPartial` means that some places on the routes have no known position.
- `years[]`, newest first: the same counts for each year, with `newCountries` (names) and `longestTrip`. Trips, days, km, entries and media add up to the totals.
- `daysByMonth`: twelve numbers, January to December, over all years.
- `countries[]`: `{ code, name, continent, places, trips, firstYear }`. `code` is null for a country outside the catalogue, `firstYear` if no visit has a year.
- `trips[]`, newest first: `{ id, title, startDate, endDate, days, km, places }`.
- `achievements[]`: `{ code, group, title, description, target, value, reached, reachedIn }`. `reachedIn` is null if the years aren't known.
- `thisYear`: the year that isn't over yet.

What counts: a trip that is over in its own time zone and not cancelled, for everyone on it. A day counts once. Distance is the straight line between the places of a trip, without the way there and back.

## M11 endpoints

`GET /api/v1/outlook?places=goa,jaipur` is open to everyone. It takes 1 to 30 slugs in the order of the journey; unknown ones are left out, and a bad list answers `400`.

- `places[]`: `{ slug, name, countryName, bestMonths, weather, advice }`, each place once.
- `weather`: `{ state, retrievedAt, timeZone, days }`. `state` is `current`, `old` (show its age), `unavailable` or `off`. A day is `{ date, code (WMO), maxC, minC, rainMm, rainChance, windKmh, sunrise, sunset }` in the place's own time. Clients drop days that are over.
- `advice[]`: `{ source, writtenFor, url, updatedAt }`; `updatedAt` is null where the government doesn't publish it.
- `legs[]`: `{ from, to, distanceKm, byRoad, byAir }`. Times are `{ from, to }` in hours, or null: by road from 1 to 600 km, by air from 250 km.

## M10 endpoints

Under `/api/v1/community`. What you may not see answers `404 community.not_found`, whether it exists or not. `audience` is `private`, `followers` or `public`. Lists give 20 at a time with `nextCursor`, newest first.

**Open to everyone** (a signed-in reader also gets `liked`, `saved` and `isMine`, and doesn't see people they blocked or who blocked them):

| Method and path | Response |
|---|---|
| `GET /feed?cursor&place` | Public posts, guides and itineraries |
| `GET /guides?cursor&place` | Public guides and itineraries |
| `GET /posts/{id}` | One post in full. Lists cut long texts (`isExcerpt`) and give an itinerary as its number of days |
| `GET /posts/{id}/comments?cursor` | Comments, oldest first, with their replies |
| `GET /photos/{id}`, `/photos/{id}/thumbnail` | WebP, with the post's access checked each time |
| `GET /profiles/{handle}` | `{ person, isPublic, followsYou, blocked, posts, followers, following }` |
| `GET /people/{id}/posts`, `/people/{id}/collections` | What that person shares with you |
| `GET /collections`, `/collections/{id}` | Collections. Posts in one that you can't see are only counted (`unavailable`) |

**Signed in:**

| Method and path | Request | Response |
|---|---|---|
| `GET /feed/following`, `/feed/saved` | | As `/feed` |
| `GET /people?text&style&after` | | People who asked to be listed |
| `GET /following`, `/followers`, `/blocks` | | Your own lists, up to 500 |
| `GET /trips/{id}/outline` | | `{ title, place, itinerary }` of a trip you own. Shares nothing |
| `POST /posts` | `{ kind, title, body, audience, placeSlug, itinerary, photos: [{ mediaId, description }] }` | `201 { id }`; `409 community.profile_needed`, `community.too_many` (50 a day); `403 community.suspended` |
| `PUT /posts/{id}` | The same with `revision`; photos that stay are sent as `{ id, description }` | `204`; `409 community.changed` |
| `DELETE /posts/{id}` | | `204` |
| `PUT`, `DELETE /posts/{id}/like`, `/posts/{id}/save` | | `204`, however often |
| `POST /posts/{id}/trip` | `{ title, startDate, currency }` | `201 { id }`: a private trip of your own |
| `POST /posts/{id}/comments` | `{ body, parentId? }` | `201 { id }`; `409 community.profile_needed` |
| `DELETE /comments/{id}` | | `204`. Your own, or any on your post |
| `PUT`, `DELETE /people/{id}/follow`, `/people/{id}/block`; `DELETE /followers/{id}` | | `204` |
| `POST /collections`, `PUT /collections/{id}` | `{ title, description, audience, places?, version }` | `201 { id }`, `204` |
| `DELETE /collections/{id}` | | `204` |
| `POST /collections/{id}/items`, `DELETE /collections/{id}/items/{itemId}` | `{ placeSlug }` or `{ postId }` | `204` |
| `POST /reports` | `{ subject: post, comment, collection or profile, id, reason, details }` | `204` |

**Moderators only** (`403` for others): `GET /api/v1/moderation/reports?decided=` and `POST /api/v1/moderation/decisions` with `{ subject, id, decision: dismiss, remove, restore, suspend or reinstate }`.

Posting, commenting, following, collections and reporting share a limit of 20 requests a minute per person, within the general one.

`PUT /api/v1/me/profile` also takes `discoverable`, which lists you under Travellers. It counts only with a public profile and is `false` when left out.

## AI-M7 endpoints

| Method and path | Auth | Request | Response |
|---|---|---|---|
| `POST /api/v1/memories/search` | signed in | `{ text }`, up to 200 characters | `{ items: [{ date, media, entry }], byMeaning }`, best match first, at most 30. Only one's own |
| `GET /api/v1/destinations/suggestions?q=` | none | up to 100 characters | `{ items: DestinationCard[], byMeaning }`, at most 6 |

`byMeaning` is `false` when only words could be compared, because the local model did not answer. The memories search is a POST so that its text never appears in an address or a log. Both allow 60 requests a minute per person or address, within the general 600.

## M9 endpoints

Under `/api/v1`, signed in. Anything you may not see answers `404 memories.not_found`. Only the owner can change something. `visibility` is `private` or `trip`; `trip` needs a `tripId` you are on.

| Method and path | Body | Response |
|---|---|---|
| `GET /journals` | – | yours and those shared with you: `[{ id, title, trip, visibility, isMine, author, entries, from, to, coverId }]` |
| `POST /journals` | `{ title, tripId?, visibility }` | `201 { id }` |
| `GET /journals/{id}` | – | the journal with `version` and `entries: [{ id, title, body, date, place, media, version }]` |
| `PUT /journals/{id}` | the same with `version` | `204`; `409 memories.changed` |
| `DELETE /journals/{id}` | – | `204`; its photos stay |
| `POST /journals/{id}/entries` | `{ title?, body, date, place?, mediaIds }` | `201 { id }` |
| `PUT`, `DELETE /journals/{id}/entries/{entryId}` | the same with `version` | `204`; `409 memories.changed` |
| `GET /media?cursor&tripId&mediaOnly` | – | your timeline, 60 at a time: `{ items: [{ date, media, entry }], nextCursor, storage: { usedBytes, limitBytes } }` |
| `POST /media` | multipart `file`, `date?`, `tripId?`, `keepLocation?`, header `Idempotency-Key` (UUID) | `201` the photo or video; `400` field errors; `409 memories.storage_full` (1 GB or 5000) |
| `PUT /media/{id}` | `{ caption?, place?, date, tripId?, keepLocation }` | `200`; `keepLocation: false` forgets the coordinates for good |
| `DELETE /media/{id}` | – | `204`; the files go too |
| `GET /media/{id}/file?download` | – | the photo or video, with byte ranges and an ETag |
| `GET /media/{id}/thumbnail` | – | a small photo; videos have none |
| `GET`, `POST /albums`; `GET`, `PUT`, `DELETE /albums/{id}` | as for journals | with `items` |
| `POST /albums/{id}/items` | `{ mediaIds }` | `204` |
| `DELETE /albums/{id}/items/{mediaId}` | – | `204` |

`latitude`, `longitude` and `sizeBytes` are only ever sent to the owner.

Reading files and thumbnails has its own limit of 6000 requests per minute and address, apart from the general 600.

## M8 endpoints

Under `/api/v1`. A trip you are not on answers `404 trips.not_found`. Amounts are JSON numbers with at most the currency's own decimals. Categories: `stay, transport, food, activities, shopping, fees, other`.

| Method and path | Body | Response |
|---|---|---|
| `GET /expenses` | – | your trips: `[{ tripId, title, startDate, endDate, currency, spent, budget, yourBalance, expenses }]` |
| `GET /exchange-rates?from&to&on` | – | `{ from, to, rate, date, source }`: the rate of that day or the last one up to 10 days before; `rate` and `date` are null when there is none |
| `GET /trips/{id}/expenses` | – | the whole ledger: `currency, digits, canAdd, isOwner, budget, spent, byCategory, byDay, people, balances, toSettle, expenses, settlements` |
| `POST /trips/{id}/expenses` (owner, editor) | `{ description, category, date, amount, currency, rate?, paidBy, method (equal\|exact\|percent\|shares), shares: [{ userId, weight? }], notes? }`, header `Idempotency-Key` (UUID) | `201 { id }`; `400` field errors; `403 expenses.view_only`; `409 expenses.full` (1000) |
| `PUT /trips/{id}/expenses/{expenseId}` | the same with `version` | `204`; only who added or paid it, or the owner (`403 expenses.not_yours`); `409 expenses.changed` |
| `DELETE /trips/{id}/expenses/{expenseId}` | – | `204`, also when it is already gone |
| `GET /trips/{id}/expenses/export.csv` | – | UTF-8 CSV with expenses and payments |
| `POST /trips/{id}/settlements` | `{ from, to, amount, date }`, header `Idempotency-Key` | `201 { id }`; payments you made or received, or any for the owner (`403 expenses.not_your_payment`) |
| `DELETE /trips/{id}/settlements/{settlementId}` | – | `204`; the same people |
| `PUT /trips/{id}/budget` (owner, editor) | `{ total?, limits?, version }` | `204`; `409 expenses.changed` |

Changes send `tripChanged` with area `expenses` over the live connection.

## M7 endpoints

Under `/api/v1/trips` unless shown otherwise. A trip you are not on answers `404 trips.not_found`. Owner-only actions answer a member with `403 trips.owner_only`.

| Method and path | Body | Response |
|---|---|---|
| `GET /invitations` | – | open invitations to your confirmed address: `[{ id, tripTitle, startDate, endDate, invitedBy, role, expiresAt }]` |
| `POST /invitations/{invitationId}/accept`, `…/decline` | – | `200 { id }` (the trip) / `204`; `404 trips.invitation_not_found` for any that is not open to you |
| `GET /{id}/members` | – | `{ members: [{ userId, name, role, joinedAt, isYou }], invitations }`; invitations only for the owner |
| `POST /{id}/invitations` (owner) | `{ email, role (Editor\|Viewer) }` | `201`; `409 trips.already_invited`, `trips.invitation_declined`, `trips.full` (20 people), `trips.invitations_limit` (20 a day) |
| `DELETE /{id}/invitations/{invitationId}` (owner) | – | `204` |
| `PUT /{id}/members/{userId}` (owner) | `{ role }` | `204` |
| `DELETE /{id}/members/{userId}` | – | `204`: the owner removes someone, or you leave; their files and reminders are deleted. `409 trips.owner_stays` |
| `GET /{id}/ideas` | – | `[{ id, title, kind, place, notes, suggestedBy, isMine, for, against, myVote, plannedOn, createdAt }]`, best liked first |
| `POST /{id}/ideas` | `{ title, kind, place?, notes? }` | `201 { id }`; `409 trips.ideas_full` (200) |
| `PUT /{id}/ideas/{ideaId}/vote` | `{ value: 1 \| 0 \| -1 }` | `204`; `409 trips.idea_planned` |
| `POST /{id}/ideas/{ideaId}/plan` (owner, editor) | `{ date }` | `201` the activity; `409 trips.idea_planned` the second time |
| `DELETE /{id}/ideas/{ideaId}`, `DELETE /{id}/messages/{messageId}` | – | `204`: your own, or any for the owner |
| `GET /{id}/messages?before={messageId}` | – | `{ messages (50, oldest first), hasEarlier }` |
| `POST /{id}/messages` | `{ text (≤2000) }` | `201 { id }`; `409 trips.slow_down` (20 a minute), `trips.messages_full` (5000) |
| `PUT /{id}/documents/{documentId}/sharing` | `{ isShared }` | `204`; only for a file you added |
| `GET /api/v1/notifications` | – | `{ items (30 newest), unread }`; kept 90 days |
| `POST /api/v1/notifications/read` | `{ upTo }` (the newest `createdAt` shown) | `204` |

**Changed M5 routes:** days, stays and journeys return `version` and accept it on `PUT` (`409 trips.changed`). Documents gain `isShared, isMine, addedBy`, and uploads take `share`. Summaries and details gain `people`.

**Live connection:** SignalR at `/hubs/live`, session cookie required, other origins refused. Call `Watch(tripId)` and `Unwatch()`. Events: `tripChanged { tripId, area }`, `presence { tripId, userIds }`, `notifications`.

## M6 endpoints

All under `/api/v1/planner`, for signed-in people only. State-changing calls need `X-XSRF-TOKEN` as in M2. "AI limit" means 6 requests a minute per person (`RateLimiting:PlannerAiPermitPerMinute`; `429 rate_limited`). Someone else's plan answers `404 planner.not_found`, the same as one that does not exist.

| Method and path | Limit | Body | Response |
|---|---|---|---|
| `GET status` | global | – | `{ hasConsent, noticeVersion, aiRequestsLeft, aiRequestsPerDay }` |
| `PUT consent` | global | `{ isAdult, noticeVersion }` (the version shown) | `204`; `400` field errors |
| `DELETE consent` | global | – | `204` |
| `GET plans` | global | – | `[{ id, place, country, startDate, days, usesAi, saved, updatedAt }]` |
| `POST plans` | AI limit | `{ place, startDate, days 1–14, travellers 1–20, budget?, currency, pace, interests[], notes? ≤ 1000, useAi }` | `201 Plan`. If no AI can answer, a catalogue plan with `startedAs: "catalogue"`. `404 destinations.not_found`; `409 planner.consent_needed`, `planner.daily_limit` or `planner.limit` (100 plans) |
| `GET plans/{id}` | global | – | `Plan` |
| `DELETE plans/{id}` | global | – | `204`; a trip saved from it stays |
| `POST plans/{id}/chat` | AI limit | `{ revision, text ≤ 1000 }` | `Plan`; `503 planner.ai_unavailable`; `409` as above |
| `POST plans/{id}/edits` | global | `{ revision, operation: { op: add\|replace\|remove\|move\|title, itemId?, day?, title?, kind?, startTime?, endTime?, place?, estimatedCost?, notes? } }`. `replace` sets every field, and `day` moves the item too | `Plan`; `planner.item_not_found`, `planner.day_full` (12 items) |
| `POST plans/{id}/undo` | global | `{ revision }` | `Plan`; `planner.nothing_to_undo` |
| `POST plans/{id}/trip` | global | `{ revision, title?, timeZone? }` | `{ tripId }`; the same trip while the plan is unchanged |

`Plan` = `{ id, placeSlug, place, country, startDate, travellers, budget, currency, pace, interests, notes, revision, startedAs, usesAi, canUndo, summary, estimatedTotal, days: [{ number, date, title, items: [{ id, title, kind, startTime, endTime, place, estimatedCost, notes, verified }] }], changes: [{ type: added|removed|changed|moved|retitled, itemId, title, day }], messages: [{ id, fromPerson, text, createdAt }], tripId, tripIsCurrent, steps: [{ name, outcome: done|skipped|failed|timedOut|refused, detail }] }`. `steps` says how the first version by AI was made (empty for a catalogue plan). `changes` compares with the revision before. An old `revision` answers `409 planner.changed` and changes nothing.

### Trip assistant (AI-M8)

Under `/api/v1/planner/trips/{tripId}/assistant`. A trip that isn't yours answers `404 trips.not_found`.

| Method and path | Limit | Body | Response |
|---|---|---|---|
| `GET` | global | – | `Conversation` |
| `POST` | AI limit | `{ text ≤ 1000 }` | `Conversation`. `409 planner.consent_needed`, `planner.daily_limit` or `assistant.shared_trip` (others are on the trip); `503 assistant.unavailable`. After an error nothing is stored. A question uses up to 3 of the day's AI requests |
| `DELETE` | global | – | `204` |
| `POST suggestions/{id}/confirm` | global | – | Makes the change: `Conversation`. `404 assistant.proposal_not_found`; `409 assistant.decided`; `409 trips.changed` if the item has changed since |
| `POST suggestions/{id}/dismiss` | global | – | `Conversation`; `404` and `409` as above |

`Conversation` = `{ canAsk, messages: [{ id, fromPerson, text, createdAt, sources: [string], proposals: [{ id, before, after, status: pending|applied|dismissed|failed }] }] }`. `before` and `after` are `{ date, title, kind, startTime, endTime, place, estimatedCost }`; no `before` means a new item, no `after` a removal.

## M3 endpoints

All under `/api/v1`. State-changing calls need `X-XSRF-TOKEN` as in M2. `Card` is `{ slug, name, kind, countryCode, countryName, continent, summary, budgetLevel 1–4, bestMonths[], styles[], latitude, longitude, isSaved }` (`isSaved` is always false for guests).

| Method and path | Auth | Query or body | Response |
|---|---|---|---|
| `GET destinations` | none | `q` (≤100), `budget` 1–4 (at most), `continent`, `country` (ISO 3166-1 alpha-2), `style` (repeat, ≤5, all must match), `month` 1–12, `sort` `relevance`\|`name`\|`budget` (default relevance with `q`, else name), `limit` 1–60 (24), `cursor` | `{ items: Card[], total, nextCursor }`; `400` field errors; `400` on `cursor` if it belongs to another search |
| `GET destinations/filters` | none | – | `{ countries: [{ code, name, continent, places }], continents[], styles[], kinds[], total }` |
| `GET destinations/{slug}` | none | – | `{ place: Card, currency, nearby: [{ place, distanceKm }] (4), inMyCollections: [{ id, name }], sources: [{ covers, source, url, licence }] }`; `404 destinations.not_found` |
| `GET me/saved-places` | session | – | `[{ place: Card, savedAt }]`, newest first |
| `PUT me/saved-places/{slug}` | session | – | `204` (idempotent); `404`; `409 saved.limit` (500) |
| `DELETE me/saved-places/{slug}` | session | – | `204` (idempotent) |
| `GET me/collections` | session | – | `[{ id, name, description, placeCount, previewNames[], updatedAt }]` |
| `POST me/collections` | session | `{ name (1–60), description? (≤280) }` | `201 CollectionDetail`; `409 collections.limit` (50) |
| `GET me/collections/{id}` | session | – | `{ id, name, description, places: Card[], createdAt, updatedAt }` |
| `PUT me/collections/{id}` | session | `{ name, description? }` | `204` |
| `DELETE me/collections/{id}` | session | – | `204`; saved places are not touched |
| `PUT me/collections/{id}/places/{slug}` | session | – | `204` (idempotent); `409 collections.full` (200) |
| `DELETE me/collections/{id}/places/{slug}` | session | – | `204` |

Every `me/collections/{id}*` route answers `404 collections.not_found` for a collection that belongs to someone else, exactly as for one that does not exist.

## M5 endpoints

All under `/api/v1/trips`, all need a session. A trip that is not yours (or does not exist) answers `404 trips.not_found` on every read and write below, so ids cannot be probed; an item addressed through the wrong trip answers `404 trips.item_not_found`. Deletes are idempotent: deleting something that is not there, or not yours, answers `204` and changes nothing. Writes need the Owner or Editor role; deleting a trip needs the Owner. Dates are `YYYY-MM-DD` calendar dates; transport times are local wall-clock times without an offset (`2027-01-09T06:15:00`).

| Method and path | Body | Response |
|---|---|---|
| `GET /?when=upcoming\|past\|all` | – | `TripSummary[]` (`id, title, startDate, endDate, status, phase, dayCount, places[], activityCount, role`); upcoming: ongoing first, then soonest; past: most recent first. "Today" is the trip's own time zone |
| `POST /` | `{ title (≤120), startDate, endDate (≤90 days), timeZone? (IANA, default UTC), currency? (ISO 4217; default the first place's, else INR), notes?, places?: slug[] (≤30) }` | `201 { id }`; `400` field errors; `404 destinations.not_found`; `409 trips.limit` (200 per account) |
| `GET /{id}` | – | `TripDetail`: the summary fields plus `timeZone, currency, notes, version, estimatedTotal, stops[], days[{ id, date, number, title, notes, activities[] }], stays[], transport[], counts{documents, packingItems, packed, reminders}` |
| `PUT /{id}` | `{ title, startDate, endDate, timeZone, currency, status (Planning\|Booked\|Cancelled), notes?, version }` | `204`; `409 trips.changed` (stale version); `409 trips.days_in_use` naming the dates when shortening would drop days that have plans or notes. Same length, new dates: every day moves with its plans |
| `DELETE /{id}` | – | `204`; deletes every child row and every stored document |
| `POST /{id}/stops`, `PUT /{id}/stops/{stopId}` | `{ slug? \| name?, arriveOn?, departOn? }` (exactly one of slug and name) | `201 { id }` / `204`; `409 trips.limit` (30) |
| `PUT /{id}/stops/order`, `PUT /{id}/days/{date}/order` | `{ ids: [...] }`, every id exactly once | `204`; `400 trips.reorder_mismatch` |
| `DELETE /{id}/stops/{stopId}` | – | `204` |
| `PUT /{id}/days/{date}` | `{ title?, notes? }` | `204`; `404` for a date outside the trip |
| `POST /{id}/activities`, `PUT /{id}/activities/{activityId}` | `{ date, title, kind (sight\|food\|experience\|travel\|rest\|other), startTime?, endTime?, place?, estimatedCost? (≥0, trip currency), bookingReference?, notes?, version? (required on PUT) }` | `201 { id }` / `204`; changing `date` moves it to the end of that day; `409 trips.changed`; `409 trips.limit` (40 a day) |
| `DELETE /{id}/activities/{activityId}` | – | `204` |
| `POST /{id}/stays`, `PUT /{id}/stays/{stayId}` | `{ name, address?, checkIn, checkOut (after check-in), bookingReference?, notes? }` | `201 { id }` / `204` |
| `POST /{id}/transport`, `PUT /{id}/transport/{legId}` | `{ mode (flight\|train\|bus\|car\|ferry\|other), fromPlace, toPlace, departLocal, arriveLocal? (within −1 to +7 days of departure), carrier?, bookingReference?, notes? }` | `201 { id }` / `204` |
| `DELETE /{id}/stays/{stayId}`, `DELETE /{id}/transport/{legId}` | – | `204` |
| `GET /{id}/documents` | – | `{ documents: [{ id, fileName, contentType, sizeBytes, kind, createdAt }], usedBytes, quotaBytes }` (usage across all your trips) |
| `POST /{id}/documents` | `multipart/form-data`: `file` (PDF, JPEG, PNG or WebP, judged by its bytes, ≤10 MB), `kind` (ticket\|booking\|insurance\|visa\|identity\|other) | `201 { id }`; `400` for other file types; `409 trips.limit` (50 a trip, 200 MB an account) |
| `GET /{id}/documents/{documentId}/file` | – | the file as an attachment, `Cache-Control: private, no-store`, `X-Content-Type-Options: nosniff`, `Content-Security-Policy: sandbox` |
| `DELETE /{id}/documents/{documentId}` | – | `204` |
| `GET /{id}/packing` | – | `[{ id, text, category, isPacked }]` by category, then order added |
| `POST /{id}/packing`, `PUT /{id}/packing/{itemId}` | `{ text, category? (default "General"), isPacked? }` | `201 { id }` / `204`; `409 trips.limit` (300) |
| `POST /{id}/packing/unpack-all` | – | `204` |
| `DELETE /{id}/packing/{itemId}` | – | `204` |
| `GET /{id}/reminders` | – | your own reminders on the trip: `[{ id, remindAt, text, sentAt }]` |
| `POST /{id}/reminders` | `{ remindAt (with offset; more than a minute and under two years ahead), text (≤300) }` | `201 { id }`; `409 trips.limit` (50). Emailed once, to a confirmed address |
| `DELETE /{id}/reminders/{reminderId}` | – | `204` |

"Download my data" includes every trip you own (with document details, not the files) under `savedInOtherAreas.trips.trips`, with your ideas, messages and invitations beside it; deleting your account deletes those trips, their files and your reminders.

## M4 endpoints

All under `/api/v1`. Distances are great-circle distances on the WGS 84 spheroid, computed by PostGIS (`geography`), in kilometres. `Sight` is `{ id, name, kind (museum|worship|historic|nature|landmark), description, latitude, longitude, distanceKm (0.01), wikidataUrl }`.

| Method and path | Auth | Query or body | Response |
|---|---|---|---|
| `GET destinations/{slug}/attractions` | none | `radiusKm` 0.1–50 (25) | `{ sights: Sight[] (≤50, closest first), radiusKm, source: { covers, source: "Wikidata", url, licence: "CC0 1.0" } }`; `404 destinations.not_found` |
| `GET map/places` | none | same filters as `GET destinations`: `budget`, `continent`, `country`, `style` (repeat), `month` | `{ places: [{ slug, name, kind, countryCode, budgetLevel, latitude, longitude }], total }`, every match in one compact response (under 16 KB for the whole catalogue; tested) |
| `GET map/near` | none (cards carry `isSaved` when signed in) | `lat` −90–90, `lon` −180–180 (both required), `radiusKm` 1–500 (100) | `{ places: [{ place: Card, distanceKm }] (≤20), sights: Sight[] (≤30), radiusKm }`, closest first |
| `GET me/visited-places` | session | – | `[{ place: Card, year, markedAt }]`: years first (newest first), then undated, newest mark first |
| `PUT me/visited-places/{slug}` | session | `{ year? }` 1900 to the current year, optional | `204` (idempotent; a second call replaces the year); `404`; `409 visited.limit` (2,000) |
| `DELETE me/visited-places/{slug}` | session | – | `204` (idempotent) |
| `GET me/collections/{id}/route` | session | – | `{ id, name, stops: [{ slug, name, latitude, longitude, legKm (0.1; null for the first) }], totalKm }` in collection order; `404 collections.not_found` for someone else's collection |

`GET destinations/{slug}` also returns `visited: { year } | null` (always null for guests).

## M2 endpoints

All under `/api/v1`. Every POST, PUT and DELETE needs the `X-XSRF-TOKEN` header from `GET auth/csrf`; without it the answer is `400` with `errorCode: auth.antiforgery`. Fetch a new token after signing in or out. "Auth limit" means the `auth` policy: 10 requests per IP per minute (`RateLimiting:AuthPermitPerMinute`).

| Method and path | Auth | Limit | Body | Response |
|---|---|---|---|---|
| `GET auth/csrf` | none | global | – | `{ token }` |
| `GET auth/session` | none | global | – | always `200`: `{ authenticated, user: Me \| null }` |
| `POST auth/register` | none | auth | `{ email, password, displayName, acceptTerms }` | `202 { message }`, identical for new and existing addresses; `400` field errors |
| `POST auth/verify-email` | none | auth | `{ userId, token }` | `204`; `400 auth.invalid_link` |
| `POST auth/resend-verification` | none | auth | `{ email }` | `202`, always |
| `POST auth/sign-in` | none | auth | `{ email, password, rememberMe }` | `200 Me`; `401 auth.invalid_credentials`; `403 auth.locked_out` or `auth.email_not_verified` (only after the right password) |
| `POST auth/sign-out` | none | global | – | `204` |
| `POST auth/sign-out-everywhere` | session | global | – | `204`; all sessions end |
| `POST auth/forgot-password` | none | auth | `{ email }` | `202`, always |
| `POST auth/reset-password` | none | auth | `{ userId, token, newPassword }` | `204`; `400 auth.invalid_link` |
| `POST auth/change-password` | session | auth | `{ currentPassword, newPassword }` | `204`; other sessions end |
| `GET me` | session | global | – | `Me` |
| `PUT me/profile` | session | global | `{ displayName, handle?, bio?, homeCity?, visibility }` | `200 Me`; `409 profile.handle_taken` |
| `PUT me/preferences` | session | global | `{ currency?, distanceUnit: "km"\|"mi", travelStyles[] }` | `200 Me` |
| `PUT me/avatar` | session | global | multipart field `file`, JPEG/PNG/WebP ≤ 5 MB | `200 Me`; `400 avatar.invalid` |
| `DELETE me/avatar` | session | global | – | `200 Me` |
| `GET me/avatar` | session | global | – | `image/webp`; `404` if none |
| `GET me/export` | session | global | – | `atlas-my-data.json` download |
| `POST me/delete` | session | auth | `{ password }` | `204`; account and data removed |
| `GET profiles/{handle}` | none | global | – | public profile, or `404 profile.not_found` (private and unknown look the same) |
| `GET profiles/{handle}/avatar` | none | global | – | `image/webp` for public profiles, otherwise `404` |

`Me` = `{ id, email, memberSince, profile: { displayName, handle, bio, homeCity, visibility, avatarUrl }, preferences: { currency, distanceUnit, travelStyles }, roles }`. Unauthenticated calls to session endpoints answer `401 auth.required` as problem+json, never a redirect.
