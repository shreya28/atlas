# Running Atlas on a server

One Linux server with Docker runs everything: the website, the API, the database, backups and monitoring ([ADR-0011](../../docs/adr/0011-one-server.md)). No cloud account is part of it, so any host will do. All commands are run in this folder.

## Before you start

- A server with Docker Engine and its Compose plugin, `git` and `openssl`. Plan for at least 4 GB of memory and 40 GB of disk; amd64 or arm64.
- A domain name whose address (A record) points to the server. Add an AAAA record only if Docker on the server handles IPv6; otherwise every IPv6 visitor seems to have the same address, and shares one request limit.
- Ports 80 and 443 (TCP) and 443 (UDP) open to everybody, and SSH only to you. Nothing else needs to be open. Docker opens the ports it publishes itself, past `ufw`; this setup publishes only those three and Prometheus, the last one for the server itself only.
- An account at a mail server that accepts encrypted connections, for sign-up links and alerts.

## First start

```bash
git clone https://github.com/shreya28/atlas && cd atlas/infrastructure/production
./atlas setup atlas.example.com   # makes .env and secrets/ with new random passwords
nano .env                         # fill in the email settings and, if you like, the AI keys
./atlas deploy                    # builds, prepares the database and starts everything
```

Then **copy `secrets/backup-key.txt` somewhere safe, off the server.** Backups are encrypted, and without this key nobody can read them. Once it is safe elsewhere you can delete it from the server: whoever breaks in then can't read old backups. Commands that need it take its path in `ATLAS_BACKUP_KEY`.

Sign up on the website and confirm your address, then make yourself an admin: `./atlas role Admins Grant you@example.com`.

## Every day

| To | Run |
|---|---|
| Update to the newest version | `git pull && ./atlas deploy` (makes a backup first) |
| Go back to an earlier version | `./atlas rollback VERSION`; versions are the tags in `docker images atlas-api` |
| See whether all is well | `./atlas status` |
| Read what happened | `./atlas logs api` |
| Make a backup now | `./atlas backup` |
| Prove that a backup works | `./atlas check-backup FILE` |
| Put a backup back | `./atlas restore FILE` |
| Look at the numbers | `ssh -L 9091:127.0.0.1:9091 SERVER`, then open <http://localhost:9091> |

Migrations only add to the database. A rollback changes the program and not the database, so it works back to the last version that knew the same tables; further back, restore the backup made before the update.

`docker image prune -a --filter until=720h` removes images that are unused and more than a month old, earlier versions of Atlas included.

## Backups

Every night one encrypted file with the database and all uploaded files goes to `backups/`, and stays for 14 days (`BACKUP_HOUR_UTC`, `BACKUP_KEEP_DAYS`).

**A backup on the same server is lost with the server.** Copy the folder elsewhere every day, for example from your own computer:

```bash
rsync -a SERVER:atlas/infrastructure/production/backups/ ~/atlas-backups/
```

Run `./atlas check-backup` once a month: it restores the database beside the real one, counts the accounts and removes it again. A restore first loads everything beside the current data, and only then swaps them. What was there before is kept as database `atlas_before_…` and folder `.before-…`; remove both once you are sure:

```bash
docker compose exec postgres dropdb -U atlas atlas_before_20270101120000
docker compose run --rm --entrypoint rm backup -r /files/.before-20270101120000
```

People can ask for their data to be deleted. It then also has to disappear from backups, which happens after `BACKUP_KEEP_DAYS`. After restoring, delete again the accounts whose deletion was carried out since that backup was made.

To move to a new server: copy `.env`, `secrets/` and the newest backup, run `./atlas deploy`, then `./atlas restore FILE`.

## Updates of the parts underneath

CI looks for serious known vulnerabilities in the images and fails when one has a fix. What to do then:

- **The systems underneath:** `./atlas deploy` takes the newest ones, at most a week old. So run it every week or two, also when Atlas itself hasn't changed.
- **Web server:** it is Caddy, compiled here. Raise the Go version in `Dockerfile` and `caddy/go.mod`, or the library with `go get NAME@VERSION && go mod tidy` in the folder `caddy`.

The database's own image isn't checked. It is reachable only from the other containers.

## Alerts

Alerts go to `ALERT_EMAIL`.

| Alert | What to do |
|---|---|
| AtlasNotRunning | `./atlas status`, `./atlas logs api`. If the last update caused it, roll back. |
| AtlasUnhealthy | It names the part: a database (`./atlas logs postgres`), `files` (disk full or not writable) or `email` (an email has waited half an hour: check the mail account and `./atlas logs api`) |
| AtlasErrors | `./atlas logs api`. If it began with an update, roll back. |
| AtlasSlow | `./atlas status` for memory and processor; `./atlas logs postgres` lists queries slower than a second |
| BackupMissing | `./atlas logs backup`, then `./atlas backup` |
| DiskNearlyFull | Prune images (above), remove old `atlas_before_…` databases, or get a larger disk |
| MemoryNearlyFull | `./atlas status` shows who uses it |

**A server that is off can't send an alert.** Use a separate service that opens `https://DOMAIN/` every few minutes.

## Secrets

`.env` and `secrets/` are readable only by the account that made them, and git ignores them. To change a password: edit `.env` and run `./atlas start`. The exception is `POSTGRES_PASSWORD`, which the database keeps itself: first run `docker compose exec postgres psql -U atlas -c "\password"`.

If `secrets/data-protection.pfx` is lost, everybody has to sign in again and emails still waiting are lost; nothing else is.

## Trying it on your own computer

`./atlas setup localhost`, then in `.env` set `HTTP_PORT=8180`, `HTTPS_PORT=8543` and `PUBLIC_PORT_SUFFIX=:8543`. The browser warns about the certificate, because it is made on the spot. [`test-stack.sh`](test-stack.sh) does all of this by itself, with a mail catcher, and tests it.
