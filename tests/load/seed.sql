-- Invented people, trips and posts in a realistic amount for the load test. Never run this on a real database.
-- They all have the password of :source, the one account made through the website before.
\set ON_ERROR_STOP on
BEGIN;
SELECT setseed(0.42);
CREATE TEMP TABLE people AS SELECT n, uuidv7(make_interval(mins => -n)) AS id FROM generate_series(1, 10000) n;
CREATE UNIQUE INDEX ON people (n);

INSERT INTO identity.users (id, created_at, user_name, normalized_user_name, email, normalized_email, email_confirmed,
    password_hash, security_stamp, concurrency_stamp, phone_number_confirmed, two_factor_enabled, lockout_enabled, access_failed_count)
SELECT p.id, now() - make_interval(mins => p.n), 'load' || n || '@example.com', 'LOAD' || n || '@EXAMPLE.COM', 'load' || n || '@example.com', 'LOAD' || n || '@EXAMPLE.COM', true,
    s.password_hash, md5(p.id::text), md5(p.id::text), false, false, true, 0
FROM people p, (SELECT password_hash FROM identity.users WHERE email = :'source') s;
INSERT INTO identity.user_profiles (user_id, display_name, handle, visibility, updated_at, discoverable)
SELECT id, 'Sample Traveller ' || n, 'load_' || n, 'Public', now(), true FROM people;
INSERT INTO identity.user_preferences (user_id, currency, distance_unit, travel_styles, updated_at)
SELECT id, 'INR', 'Kilometres', '{}', now() FROM people;
INSERT INTO identity.user_consents (id, user_id, consent_type, version, granted_at)
SELECT uuidv7(), p.id, c.consent_type, c.version, now()
FROM people p, (SELECT consent_type, version FROM identity.user_consents c JOIN identity.users u ON u.id = c.user_id WHERE u.email = :'source') c;

CREATE TEMP TABLE places AS SELECT row_number() OVER (ORDER BY slug) - 1 AS n, slug, name, ST_Y(location::geometry) AS lat, ST_X(location::geometry) AS lon, count(*) OVER () AS total FROM destinations.destinations;

-- Five trips each, two years back to one year ahead; the first 50 people, who the test signs in as, have 60.
CREATE TEMP TABLE new_trips AS
SELECT uuidv7(make_interval(mins => -(t * 10 + p.n % 10))) AS id, p.id AS owner, p.n AS person, t, (current_date - 730 + (random() * 1000)::int) AS starts, 3 + (random() * 7)::int AS days
FROM people p, generate_series(1, 60) t WHERE t <= 5 OR p.n <= 50;
INSERT INTO trips.trips (id, owner_id, title, start_date, end_date, time_zone, currency, status, created_at, updated_at)
SELECT id, owner, 'Sample trip ' || t, starts, starts + days - 1, 'Asia/Kolkata', 'INR', 'Planning', now(), now() FROM new_trips;
INSERT INTO trips.trip_members (trip_id, user_id, role, joined_at) SELECT id, owner, 'Owner', now() FROM new_trips;
INSERT INTO trips.trip_members (trip_id, user_id, role, joined_at)
SELECT t.id, p.id, 'Viewer', now() FROM new_trips t JOIN people p ON p.n = t.person % 10000 + 1 WHERE t.t <= 3;
INSERT INTO trips.trip_stops (id, trip_id, destination_slug, name, latitude, longitude, arrive_on, depart_on, position)
SELECT uuidv7(), t.id, d.slug, d.name, d.lat, d.lon, t.starts, t.starts + t.days - 1, s
FROM new_trips t, generate_series(0, 1) s, places d WHERE d.n = (t.person * 7 + t.t * 3 + s) % d.total;
INSERT INTO trips.itinerary_days (id, trip_id, date) SELECT uuidv7(), id, starts + d FROM new_trips, generate_series(0, days - 1) d;
INSERT INTO trips.activities (id, trip_id, day_id, title, kind, position)
SELECT uuidv7(), d.trip_id, d.id, 'Sample sight ' || a, 'sight', a FROM trips.itinerary_days d JOIN new_trips t ON t.id = d.trip_id, generate_series(0, 2) a;

CREATE TEMP TABLE new_posts AS
SELECT n, uuidv7(make_interval(mins => -n * 5)) AS id, now() - make_interval(mins => n * 5) AS at, 1 + (random() * 9999)::int AS person FROM generate_series(1, 100000) n;
CREATE UNIQUE INDEX ON new_posts (n);
INSERT INTO community.posts (id, author_id, kind, title, body, audience, place_slug, place_name, like_count, comment_count, revision, created_at, published_at)
SELECT x.id, p.id, CASE WHEN x.n % 10 = 0 THEN 'Guide' ELSE 'Post' END, CASE WHEN x.n % 10 = 0 THEN 'Sample guide ' || x.n END,
    'A sample post about ' || d.name || ' with a few words on food, trains and walks. Number ' || x.n, 'Public', d.slug, d.name, 0, 0, 1, x.at, x.at
FROM new_posts x JOIN people p ON p.n = x.person JOIN places d ON d.n = x.n % d.total;
-- Fifty people followed by each, the first hundred of them by many more than others.
INSERT INTO community.follows (follower_id, followee_id, created_at)
SELECT a.id, b.id, now() FROM people a, generate_series(1, 50) g, people b
WHERE b.n = CASE WHEN g <= 10 THEN 1 + (a.n * g) % 100 ELSE 1 + (a.n * 31 + g * 197) % 10000 END AND a.id <> b.id ON CONFLICT DO NOTHING;
-- Newer posts have more likes and comments.
INSERT INTO community.likes (post_id, user_id, created_at)
SELECT x.id, p.id, now() FROM generate_series(1, 300000) g, new_posts x, people p
WHERE x.n = 1 + (g::bigint * 7919 % (CASE WHEN g % 2 = 0 THEN 2000 ELSE 100000 END)) AND p.n = 1 + (g::bigint * 104729 % 10000) ON CONFLICT DO NOTHING;
INSERT INTO community.comments (id, post_id, author_id, body, created_at)
SELECT uuidv7(), x.id, p.id, 'A sample comment, number ' || g, now() - make_interval(secs => g) FROM generate_series(1, 100000) g, new_posts x, people p
WHERE x.n = 1 + (g::bigint * 7919 % (CASE WHEN g % 2 = 0 THEN 2000 ELSE 100000 END)) AND p.n = 1 + (g::bigint * 104729 % 10000);
UPDATE community.posts p SET like_count = coalesce(l.n, 0), comment_count = coalesce(c.n, 0)
FROM new_posts x LEFT JOIN (SELECT post_id, count(*) n FROM community.likes GROUP BY 1) l ON l.post_id = x.id
    LEFT JOIN (SELECT post_id, count(*) n FROM community.comments GROUP BY 1) c ON c.post_id = x.id WHERE p.id = x.id;
INSERT INTO notifications.notifications (id, user_id, actor_id, kind, text, created_at)
SELECT uuidv7(make_interval(mins => -g)), a.id, b.id, 'community.follow', 'Sample Traveller ' || b.n || ' follows you', now() - make_interval(mins => g)
FROM people a, generate_series(1, 20) g, people b WHERE b.n = 1 + (a.n + g) % 10000;
COMMIT;
VACUUM ANALYZE;
SELECT relname AS "table", n_live_tup AS "rows" FROM pg_stat_user_tables WHERE n_live_tup >= 10000 ORDER BY 2 DESC;
