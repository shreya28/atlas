# PostgreSQL 18 with PostGIS (maps) and pgvector (search by meaning, ADR-0006). Used by compose, Aspire and the tests.
# The package has no exact version here because the PostgreSQL repository removes old ones, which would break the build.
FROM postgis/postgis:18-3.6
RUN apt-get update \
 && apt-get install -y --no-install-recommends postgresql-18-pgvector \
 && rm -rf /var/lib/apt/lists/*
