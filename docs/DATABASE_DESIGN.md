# ATLAS Database Design

PostgreSQL 18 with the **PostGIS** extension (spatial queries) and **pgvector** (enabled at AI-M7). One database, **one schema per module**, each owned by that module's DbContext and migrations (ADR-0003). No cross-schema foreign keys except to `identity.users(id)`, which is treated as a stable shared reference.

## 1. Global conventions

| Concern | Rule |
|---|---|
| Primary keys | `uuid`, generated in the app as **UUID v7** (`Guid.CreateVersion7()`), so keys are time-ordered and B-tree friendly. Lookup and reference tables (countries) use natural codes (`char(2)` ISO-3166) |
| Naming | `snake_case` tables and columns (EF naming convention), plural table names |
| Timestamps | `timestamptz` only, always UTC: `created_at`, `updated_at` (set by an interceptor) |
| Local dates | trip days use `date` plus an IANA `time_zone` text on the trip. Activity times are `time` plus the zone, because travel is about local time |
| Money | `numeric(19,4)` amount + `char(3)` currency. **No float/real/double anywhere for money.** FX rates use `numeric(19,10)` |
| Soft delete | Only where recovery or audit matters: trips, journals, posts, comments (`deleted_at timestamptz null` + a global query filter + partial unique indexes `WHERE deleted_at IS NULL`). Everything else is hard-deleted |
| Concurrency | the Postgres `xmin` system column as the row version on collaborative aggregates (itinerary days and activities, expenses) |
| Enums | stored as `text` with a `CHECK` constraint (readable, migration-friendly) |
| Ownership | every user-owned row has `owner_id` or a membership path. Every repository query includes it |
| Geography | `geography(Point, 4326)` for locations; GiST index. Used only where spatial queries happen |
| Audit | `audit.audit_logs` is append-only (who, what, entity, entity_id, before/after JSON with redaction, ip hash, at) |

## 2. Schemas and core tables

### `identity` (M2, as built)

- ASP.NET Core Identity tables, Guid keys: `users`, `roles` (seeded: User, Moderator, Admin with fixed ids), `user_roles`, `user_claims`, `user_logins`, `user_tokens`, `role_claims`.
- `user_profiles` (user_id PK/FK, display_name ≤ 60, handle **unique citext** `^[a-z0-9_]{3,30}$` with reserved names, bio ≤ 280, home_city text ≤ 100 (becomes a destination reference in M3), visibility private|public, avatar_blob_name, avatar_updated_at, updated_at).
- `user_preferences` (user_id PK/FK, currency ISO 4217 from the ECB list or null, distance_unit, travel_styles `text[]`, updated_at). Theme stays on the device; there are no notification preferences until notifications exist.
- `user_consents` (id, user_id, consent_type terms|privacy, version, granted_at, revoked_at).
- Profile, preferences and consents are deleted with the user. Avatars live in the private blob container `avatars` as `{userId}/{random}.webp`.
- `platform.data_protection_keys` holds the ASP.NET Data Protection key ring that signs cookies and email tokens.

### `destinations` (M3, as built)

- `countries` (code char(2) PK, name, continent, currency char(3) null, wikidata_id)
- `destinations` (id uuid PK derived from the slug, slug **unique** and checked `^[a-z0-9]+(-[a-z0-9]+)*$`, name, kind, country_code FK, location `geography(point,4326)`, summary, best_months `smallint[]` (each 1–12), budget_level 1–4 CHECK, styles `text[]`, wikidata_id, search_name, search_keywords, updated_at, and a stored generated `search_vector` tsvector: name A + keywords B (simple), summary C (english))
- `saved_places` (user_id, destination_id) PK both, saved_at; cascades when a destination is removed
- `collections` (id, owner_id, name ≤60, description ≤280, created_at, updated_at) · `collection_items` (collection_id, destination_id) PK both, position, added_at; cascade from both sides

Indexes as built: unique slug; GiST on `location` (nearby, KNN `<->`); GIN on `search_vector`; trigram GIN on `search_name`; GIN on `styles` and `best_months`; B-tree on `budget_level`, `country_code`, `saved_places(user_id, saved_at)`, `collections(owner_id, updated_at)` and `collection_items(destination_id)`. The integration suite checks the plans.

Added in M4 (migration `MapAttractionsVisited`):

- `attractions` (id uuid PK derived from the Wikidata id, destination_id FK cascade, name ≤200, kind CHECK in museum/worship/historic/nature/landmark, description ≤400 null, location `geography(point,4326)`, wikidata_id **unique**, rank, updated_at). Seeded from `catalogue.attractions.json` (Wikidata, CC0) by upsert, never deleted by the seeder. Indexes: GiST on `location` (radius search with `ST_DWithin`, plan checked by a test), B-tree on `destination_id`.
- `visited_places` (user_id, destination_id) PK both, year smallint null CHECK 1900–2100 (the API also refuses future years), marked_at; cascade from destinations; B-tree on (user_id, marked_at). Personal data: exported and erased with the account.

Collection routes need no table: legs are computed from `collection_items` order with `lag(location) OVER (…)` and `ST_Distance`.

Deviations from the original design below, and why, are listed in IMPLEMENTATION_STATUS (M3, M4). The rest of the original plan is kept for later milestones:

#### Original M3–M4 design (kept for reference)

- `countries` (code PK, name, continent, currency, languages, centroid geography)
- `regions` (id, country_code FK, name)
- `cities` (id, country_code FK, region_id FK null, name, location geography, population, time_zone)
- `destinations` (id, slug **unique**, name, kind [city/region/park/island…], city_id FK null, country_code FK, location geography, summary, description, best_months `smallint[]`, budget_level 1–4, est_daily_cost_min/max numeric + currency, source, source_url, licence, is_curated, published_at)
- `categories` (id, slug unique, name) · `destination_categories` (destination_id, category_id) PK both
- `attractions` (id, destination_id FK, name, kind [sight/restaurant/cafe/beach/mountain/historic/adventure], location geography, price_level, opening_hours jsonb, source, source_url)
- `destination_images` (id, destination_id FK, url/blob_key, width, height, focal_x, focal_y, alt_text, **author, licence, source_url** NOT NULL, sort_order)
- `destination_reviews` (id, destination_id, user_id, rating 1–5 CHECK, body, created_at) unique (destination_id, user_id)
- `favourites` (user_id, destination_id) PK both · `collections` (id, owner_id, name, visibility) · `collection_items` (collection_id, item_type, item_id, position)

Indexes: GiST on every `location`; GIN on `tsvector(name, summary)` for search; B-tree on (country_code), (budget_level), GIN on `best_months`; a trigram index on `name` for typo-tolerant autocomplete.

### `trips` (M5, as built)

Migration `TripsInitial`, history table `trips.__ef_migrations_history`. Every child row cascades from its trip; there is no soft delete (a deleted trip and its files are gone, which is what "Delete" says).

- `trips` (id, owner_id, title, start_date, end_date CHECK end ≥ start and ≤ 89 days after, time_zone (IANA), currency CHECK `^[A-Z]{3}$`, status CHECK Planning/Booked/Cancelled, notes, created/updated by and at, `xmin` as the concurrency token). Index (owner_id, start_date).
- `trip_members` (trip_id, user_id, role CHECK Owner/Editor/Viewer, joined_at) PK (trip_id, user_id); filtered unique `ux_trip_members_one_owner` (one Owner per trip); index on user_id.
- `trip_stops` (id, trip_id, destination_slug null, name, country null, latitude/longitude null CHECK both or neither, arrive_on, depart_on, position). The catalogue place is a slug snapshot, not a cross-schema foreign key, so modules stay independent and a trip keeps its names if the catalogue changes.
- `itinerary_days` (id, trip_id, date, title, notes); `ux_itinerary_days_trip_date` UNIQUE (trip_id, date) **DEFERRABLE INITIALLY DEFERRED** (added in the migration's SQL), so moving a trip's dates can shift every day in one transaction.
- `activities` (id, trip_id, day_id, title, kind CHECK, start_time, end_time, place, estimated_cost CHECK ≥ 0, booking_reference, notes, position, `xmin`). FK to both the trip and the day.
- `stays` (id, trip_id, name, address, check_in, check_out CHECK check_out > check_in, booking_reference, notes).
- `transport_legs` (id, trip_id, mode CHECK, from_place, to_place, depart_local / arrive_local `timestamp without time zone` (local wall-clock times), carrier, booking_reference, notes). Booking references only: **no payment data** anywhere.
- `trip_documents` (id, trip_id, uploaded_by, blob_name (unique) `{tripId}/{docId}` in the private `trip-documents` container, file_name, content_type, size_bytes CHECK 1–10 MB, kind CHECK, created_at). Index on uploaded_by for the 200 MB quota.
- `packing_items` (id, trip_id, text, category, is_packed, position).
- `reminders` (id, trip_id, user_id, remind_at timestamptz, text, sent_at null); filtered index `ix_reminders_due` on remind_at WHERE sent_at IS NULL. The worker claims due rows with `UPDATE … WHERE id IN (SELECT … FOR UPDATE SKIP LOCKED) RETURNING`, so two API instances never send the same reminder (at most once).

#### Added in M7 (migration `GroupTravel`)

- `trip_invitations` (id, trip_id, email lower case, role CHECK Editor/Viewer, invited_by, status CHECK Pending/Accepted/Declined/Revoked, created_at, expires_at 14 days on). Unique `ux_trip_invitations_open` (trip_id, email) WHERE Pending. No token: the confirmed address is the key. The background worker deletes rows 30 days after they were created.
- `trip_ideas` (id, trip_id, suggested_by, title, kind CHECK, place, notes, planned_on null, created_at, `xmin`) and `idea_votes` (idea_id, user_id, value CHECK −1/1) PK (idea_id, user_id).
- `trip_messages` (id, trip_id, author_id, text ≤2000, created_at); index (trip_id, created_at).
- `trip_documents.is_shared` (default false). `itinerary_days`, `stays` and `transport_legs` use `xmin` as well.

#### Original M5–M7 design (kept for reference)

- `trips` (id, owner_id, title, cover_image, start_date, end_date CHECK end ≥ start, time_zone, status [Planning/Booked/InProgress/Completed/Cancelled], visibility, base_currency, deleted_at, xmin)
- `trip_members` (trip_id, user_id, role [Owner/Editor/Viewer], joined_at) PK (trip_id, user_id); partial unique: exactly one Owner per trip
- `trip_invitations` (id, trip_id, invited_email/user_id, role, token_hash **unique**, expires_at, accepted_at)
- `trip_destinations` (id, trip_id, destination_id null, custom_name, location geography, arrive_on, depart_on, position)
- `itinerary_days` (id, trip_id, date, title, notes, position) unique (trip_id, date)
- `itinerary_activities` (id, day_id, title, kind, attraction_id null, location geography null, start_time, end_time, est_cost + currency, booking_ref, notes, position, source [Manual/AI], xmin)
- `accommodations` / `transport_legs` (structured booking info, reference numbers only; **no payment data**)
- `trip_documents` (id, trip_id, uploaded_by, blob_key, type, file_name, size, content_type, created_at), always private
- `packing_items` (id, trip_id, assignee_id null, text, category, is_packed, position)
- `reminders` (id, trip_id, user_id, remind_at timestamptz, text, sent_at)
- `votes` (id, trip_id, subject_type, subject_id, user_id, value) unique (subject_type, subject_id, user_id)
- `trip_messages` (id, trip_id, author_id, body, created_at), discussion

### `planner` (M6, as built)

Replaces the first design (`ai_conversations`, `ai_messages`, `generated_itineraries`): a plan owns its revisions and its chat, so there is no separate conversation.

- `plans` (id, user_id, destination_slug, destination_name, country_name, start_date, day_count 1–14, travellers 1–20, budget numeric(19,4) null > 0, currency char(3), pace [relaxed/balanced/full], interests text[], notes varchar(1000), current_revision, saved_trip_id null, saved_revision null, created_at, updated_at, xmin). Index (user_id, updated_at). `saved_trip_id` points at the trips module by id only, with no foreign key across schemas
- `plan_revisions` (plan_id, number, source [ai/catalogue/person/undo], schema_version, payload jsonb, restored_from null, created_at) PK (plan_id, number), cascade. The payload is the whole itinerary
- `plan_messages` (id, plan_id, from_person, text varchar(1000), created_at), cascade
- `ai_uses` (id, user_id, task, at, outcome, provider, model, was_fallback, latency_ms, input_tokens, output_tokens). Index (user_id, at). Counts the daily limit; holds no prompt or answer
- `ai_consents` (user_id, feature, notice_version, accepted_at, withdrawn_at null). Withdrawal keeps the row as proof; erasing the account removes it
- **AI-M8:** `plans.steps` jsonb null (how the first version was made). `assistant_messages` (id, user_id, trip_id, from_person, text, sources, created_at), index (user_id, trip_id, created_at) and (trip_id). `assistant_proposals` (id, message_id → `assistant_messages` cascade, user_id, trip_id, item_id and item_version of the item as the assistant saw it, before and after jsonb, status [pending/applied/dismissed/failed], decided_at). They go with the trip and with the account.

### `ai` (AI-M1…M9)

- `model_registry` (AI-M1, as built): id uuid PK; provider varchar(40); model_id varchar(200), **unique (provider, model_id)**; context_window int ≥ 0; structured_output (`None`/`JsonMode`/`NativeSchema`); function_calling; vision; embedding_dimension int null (> 0); free_tier_eligible; requests_per_minute, requests_per_day, tokens_per_minute (null when unknown); status (`Active`/`Degraded`/`Disabled`/`Deprecated`); priority int (AI-M2; lower is tried first within a provider); last_verified date; notes varchar(500); updated_at. Allowed values are enforced by check constraints. Rows come only from `Ai:Models` in configuration through the migration service; a removed model is marked `Deprecated`, never deleted. It ships empty until the adapter milestones add checked models.
- `provider_spend` (AI-M5, as built): provider varchar(40), month date (first day, UTC), spent_usd numeric(19,10) ≥ 0, updated_at; PK (provider, month). Holds settled costs plus the worst case of calls not settled yet
- `usage_records` (AI-M9, as built, migration `UsageRecords`): id PK; request_id; at; task, feature; provider and model (both null, or neither); outcome; latency_ms; input_tokens, output_tokens null; cost_usd numeric(19,10) null (unknown); is_final, **unique (request_id) where is_final**; was_fallback. Index (at), (request_id). Nothing about the person. Deleted after 90 days, so there are no partitions
- `evaluation_results` (AI-M9): id PK; run_id, scenario, unique together; suite, at (index); provider, model null; outcome; latency_ms; scores jsonb
- `provider_quota_state`: **not built.** AI-M6 keeps limits in memory (see "AI-M6 verification log"); with one API process (ADR-0011) that is enough
- Search index (AI-M7, as built, migration `AiSearchIndex`, extension `vector`). All of it can be rebuilt from the modules' own tables:
  - `documents`: id PK; source varchar(40), item_id, **unique (source, item_id)**; owner_id null (null means published); stamp varchar(100) (changes when the text does); indexed_at. Index (owner_id, source)
  - `chunks`: id PK; document_id → `documents` (cascade), ordinal, unique together; heading, text; words tsvector (title A, context B, text)
  - `chunk_vectors`: PK (chunk_id → `chunks` (cascade), model varchar(241)); embedding vector(768)

### `expenses` (M8, as built)

- `trip_ledgers` (trip_id PK, currency, budget_total numeric null, category limits jsonb, budget version, last alert level). One row per trip that has a budget, expense or payment. It is locked while a trip's money changes, so changes to one trip happen one after another.
- `expenses` (id, trip_id → ledger cascade, description, category, spent_on date, amount and currency as paid, rate, rate_source [SameCurrency/Ecb/Manual], rate_date, amount_in_base, paid_by, added_by, method, notes, request_key, xmin). Unique `(trip_id, added_by, request_key)`.
- `expense_shares` (expense_id, user_id) PK, weight as typed, amount_in_base. **Σ shares = amount_in_base**: computed in the domain and checked at commit by deferred constraint triggers.
- `settlements` (id, trip_id → ledger cascade, from_user, to_user, amount, paid_on, recorded_by, request_key) with `from_user <> to_user`.
- `currency_rates` (currency, rate_date) PK, per_euro. ECB reference rates; any pair is worked out from two rates of the same day.

Changed from the design: no soft delete (a deleted expense is gone), one ledger row instead of a budget table, and settlements are always in the trip's currency. Trip and user ids are plain values without foreign keys, because they belong to other modules.

### `memories` (M9, as built)

- `journals` (id, owner_id, trip_id null, title, visibility [Private/Trip], xmin)
- `journal_entries` (id, journal_id → cascade, title null, body, happened_on date, place_name null, xmin)
- `media` (id, owner_id, kind [Photo/Video], entry_id null → set null, trip_id null, taken_on date, caption, place_name, latitude and longitude null, width, height, duration_seconds, size_bytes, request_key). Unique `(owner_id, request_key)`, which makes a repeated upload harmless.
- `albums` (id, owner_id, trip_id null, title, visibility, xmin) · `album_items` (album_id, media_id) PK, added_at

Changed from the design: albums belong to a person, not to a journal; a photo is in at most one entry but in any number of albums; no pending or rejected uploads, because a file is checked before its row exists; no soft delete; coordinates are two plain numbers, since nothing searches by distance yet. The files are in the private `memories` container under `{owner}/{media}/`.

### `community` (M10, as built)

- `posts` (id, author_id, kind [Post/Guide/Itinerary], title null, body, audience [Private/Followers/Public], place_slug and place_name null, itinerary jsonb null, like_count, comment_count, revision, created_at, published_at, edited_at null, removed_at null). The itinerary is **the text its author reviewed**: it has no link to a trip.
- `post_photos` (id, post_id → cascade, position, width, height, description). Copies; the files are in the private `community` container under `{author}/{photo}/`.
- `comments` (id, post_id → cascade, author_id, parent_id null → cascade, body, created_at, removed_at null). One level of replies.
- `likes` (post_id, user_id) PK · `saved_posts` (user_id, post_id) PK · `follows` (follower_id, followee_id) PK · `blocks` (blocker_id, blocked_id) PK
- `collections` (id, owner_id, title, description, audience, removed_at null, xmin) · `collection_items` (id, collection_id, place or post_id). A place or post is in a collection once.
- `reports` (id, reporter_id, subject_type, subject_id, subject_owner_id, reason, details, status, resolved_by, resolved_at). One open report per person and subject.
- `suspensions` (user_id PK, moderator_id, created_at)

**Feeds** are read by keyset on (published_at, id), each along its own partial index: public posts, public guides, by author, and by place. The feed of people you follow takes the newest page of each of them through a lateral join. Nothing is fanned out on writing.

Changed from the design: edits check `revision` and not `xmin`, because every like changes the row; the order is by `published_at`, so a draft appears when it is shared; no soft delete by the author (`removed_at` is a moderator's decision); blocks and suspensions are new. Whether a profile is public is asked from Identity at each read and not stored here, so a change counts at once.

### `intelligence` (M11, as built)

- `forecasts` (place_slug PK, time_zone, days jsonb, fetched_at). The last forecast received for each place.
- `advice_pages` (country_key PK, path, updated_at, checked_at). GOV.UK's list of countries, replaced as a whole once a day; a list that is too short or malformed is refused.
- `trip_notices` (trip_id, start_date) PK, sent_at. So that a trip's weather notice is sent once. Deleted with the trip.

Only `trip_notices` relates to people, through the trip.

### `notifications` (M7, as built)

- `notifications` (id, user_id, actor_id, kind, text, link, group_key, created_at, read_at). Unique (user_id, group_key) WHERE unread, so news about the same thing collapses into one line. Kept for 90 days; lines about a person are erased with that person's account.
- Not built: preferences and deliveries, since notifications stay in the app.

### Statistics (M12): no tables

The design had read models rebuilt from events and checked every night. They are not built: one person has at most 200 trips of 30 places, so the numbers are counted from the source records on each request. They can't drift, and there is nothing extra to export or erase.

### `platform`

- `outbox_messages` (id, type, payload jsonb, occurred_at, processed_at, error, attempts) · `jobs` · `idempotency_keys` (key, user_id, response hash, expires_at) · `audit.audit_logs` · `audit.user_activity_logs`

## 3. Entity relationship overview (core)

```mermaid
erDiagram
  USERS ||--|| USER_PROFILES : has
  USERS ||--o{ TRIP_MEMBERS : joins
  TRIPS ||--o{ TRIP_MEMBERS : has
  TRIPS ||--o{ TRIP_DESTINATIONS : visits
  TRIPS ||--o{ ITINERARY_DAYS : plans
  ITINERARY_DAYS ||--o{ ITINERARY_ACTIVITIES : contains
  DESTINATIONS ||--o{ ATTRACTIONS : offers
  DESTINATIONS ||--o{ DESTINATION_IMAGES : shows
  COUNTRIES ||--o{ CITIES : contains
  CITIES ||--o{ DESTINATIONS : locates
  TRIP_DESTINATIONS }o--o| DESTINATIONS : references
  TRIPS ||--o| BUDGETS : budgets
  TRIPS ||--o{ EXPENSES : records
  EXPENSES ||--|{ EXPENSE_SPLITS : splits
  USERS ||--o{ TRAVEL_JOURNALS : writes
  TRAVEL_JOURNALS ||--o{ JOURNAL_ENTRIES : contains
  USERS ||--o{ MEDIA_ASSETS : uploads
  USERS ||--o{ POSTS : publishes
  POSTS ||--o{ COMMENTS : receives
```

## 4. Migrations & seed data

- EF Core migrations per DbContext, applied by a dedicated migration step (Aspire: a one-shot worker; prod: a pipeline job). **The API never auto-migrates in production.**
- A migration bundle is built in CI, and every migration is tested up from an empty database on Testcontainers.
- Seed data (M3): about 60 curated destinations across all continents, with facts from Wikipedia/Wikidata, coordinates and images from Wikimedia Commons **with licence and author stored**, marked `is_curated = true, source = 'Wikimedia'`. They are displayed as "Curated by Atlas", distinct from live data. No fabricated reviews or ratings. Community fields start empty.
- Dev-only demo users and trips come from a separate, clearly named seeder (`DemoDataSeeder`) that is disabled outside Development.

## 5. Backups (M13)

A nightly `pg_dump` together with the uploaded files, encrypted with a key that need not stay on the server, kept for 14 days. `./atlas check-backup` restores one beside the real database and `./atlas restore` swaps it in, keeping what was there; both run in CI on every change. Up to a day of data can be lost, and all of it if the backups are not copied off the server. See [infrastructure/production](../infrastructure/production/README.md).

In production the API signs in as `atlas_app`, which can read and change rows but not tables, accounts or server files. Only migrations and backups use the owner.
