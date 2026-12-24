# Security review

Against the [OWASP Application Security Verification Standard 5.0](https://github.com/OWASP/ASVS), Level 1: all 70 requirements, December 2026.

This is our own review, done by reading the code and running tests. It is **not an independent audit or a penetration test**; have one done before Atlas holds many people's data.

## Found and fixed in this review

| Requirement | What was wrong | Now |
|---|---|---|
| 7.4.1, 7.2.4 | Signing out removed the cookie from the browser only. A copy of it went on working for up to 14 days. | Every session has a random id. The ids of ended sessions are kept for 15 days and refused (`EndedSessions`). Signing in again in the same browser ends the earlier session. |
| 6.2.4 | About 50 common passwords were refused; the standard asks for 3,000. | The 10,000 most common ones that pass our length rule. |
| 14.2.1 | The codes in confirmation and reset emails were in the address's query, which servers and proxies can log. | They come after the `#`, which browsers keep to themselves. |
| 15.1.1 | No agreed time to fix known vulnerabilities. | See "Time frames". |
| Beyond Level 1 | Passwords were hashed with 100,000 rounds, .NET's default. | 210,000, as OWASP advises. |
| 8.2.1 | Access is given address by address; a forgotten rule would show nowhere. | A test lists the only addresses that answer without signing in, and fails when that changes. |

## Time frames for updates (15.1.1, 15.2.1)

- Known vulnerability, critical or high, with a fix: within 7 days. Any other: within 30 days.
- Other updates: monthly. A new major version: planned, within its predecessor's support period.
- Every push, and every Monday without one, the checks look for known vulnerabilities in the website's packages and in all four images, which include the server's packages.

At the time of the review: none known in the packages. .NET 11 and TypeScript 7.1 are out; Atlas stays on .NET 10, which has long-term support.

## Guessing passwords (6.1.1, 6.3.1)

- Ten tries a minute from one address, for everything under sign-in, sign-up and reset together (`RateLimiting:AuthPermitPerMinute`).
- After five wrong passwords an account is locked for 15 minutes, even for the right password.
- Someone can lock another person out on purpose. It ends by itself, and a password reset lifts it at once.
- Wrong passwords and unknown addresses get the same answer in the same time, and so do sign-up and reset. Only the message about a locked account, after five wrong passwords, shows that the account exists: people who are locked out need to know why.

## All requirements

"–" means that Atlas has no such part.

| Requirement | Met | How |
|---|---|---|
| 1.2.1, 1.2.3, 3.2.2 Output is encoded | Yes | React escapes all text; no `dangerouslySetInnerHTML`. Emails encode what people typed. JSON only through serialisers. |
| 1.2.2 Safe addresses | Yes | `encodeURIComponent` / `URLSearchParams` everywhere. Outside links come only from our own catalogue and official sources. |
| 1.2.4 Database injection | Yes | Entity Framework, or SQL with parameters. The exceptions are fixed texts without input. |
| 1.2.5, 1.3.2 Commands, `eval` | Yes | Neither is used. |
| 1.3.1 HTML from people | – | Nobody can enter HTML. |
| 1.5.1 XML | Yes | Only the European Central Bank's rates; document types are prohibited. |
| 2.1.1, 2.2.1, 2.2.2 Input rules | Yes | Written down in `API_DOCUMENTATION.md`, enforced by validators on the server and again by database constraints. |
| 2.3.1 Steps in order | Yes | An unconfirmed address can't sign in; invitations, AI consent and moderation check their state on the server. |
| 3.2.1 Files opened directly | Yes | `nosniff` and a policy of `default-src 'none'` on everything under `/api`. |
| 3.3.1 Cookies | Yes | `Secure`, `HttpOnly` and the `__Host-` prefix. |
| 3.4.1 HTTPS only | Yes | HSTS for one year on every response. |
| 3.4.2 Other websites | Yes | None is allowed unless listed; the production setup lists none. |
| 3.5.1–3.5.3 Requests from other websites | Yes | Antiforgery token on every change, `SameSite` cookies, no change through `GET`, origin check for the live connection. |
| 4.1.1 Content types | Yes | Set by the framework; files get the type found in their content. |
| 4.4.1 Live connection | Yes | Same address, so always encrypted; plain HTTP is redirected. |
| 5.2.1 File sizes | Yes | A limit for each kind of file, and 101 MB at the door. |
| 5.2.2 File types | Yes | Recognised by their first bytes. The name's ending is replaced by the real one. Pictures are made anew. |
| 5.3.1, 5.3.2 Stored files | Yes | Under names we generate, outside the website, never run. |
| 6.2.1–6.2.3, 6.2.5–6.2.8 Passwords | Yes | At least 10 characters, no other rules, taken as typed; pasting and password managers work; a change needs the current one. |
| 6.2.4 Common passwords | Yes | Fixed, see above. |
| 6.3.2, 6.4.1, 6.4.2 Default accounts, first codes, hints | Yes | No accounts are built in. Codes are random, work once and end after 24 hours (email) or one hour (password). No hints. |
| 7.2.1–7.2.3 Sessions | Yes | An encrypted and signed cookie, checked on the server; random 122-bit ids inside it, which can't be read or guessed without the key. |
| 7.2.4, 7.4.1 Start and end | Yes | Fixed, see above. |
| 7.4.2 Deleted accounts | Yes | Their sessions end within one minute. |
| 8.1.1, 8.2.1, 8.2.2, 8.3.1 Who may do what | Yes | Rules in `SYSTEM_DESIGN.md` and `API_DOCUMENTATION.md`, checked on the server. Tests try other people's trips, files, journals, plans and posts. |
| 9.1.1, 9.1.2, 9.2.1 Signed codes | Yes | .NET Data Protection: AES-256 with HMAC-SHA256 and an end date. |
| 9.1.3 Keys | Yes | Only our own, in the database, encrypted with a certificate that is kept outside it. |
| 10.4.1–10.4.5 OAuth server | – | Atlas isn't one. |
| 11.3.1, 11.3.2, 11.4.1 Cryptography | Yes | AES-256 with HMAC-SHA256, PBKDF2 with SHA-512, `age` for backups. No MD5 or SHA-1. |
| 12.1.1, 12.2.1, 12.2.2 HTTPS | Yes | Caddy: TLS 1.2 and 1.3, certificates from a public authority. This can be seen only on the real domain: check it there with an outside test. |
| 13.4.1 Source control data | Yes | Images contain only listed folders; `.git` isn't one. |
| 14.2.1 Addresses | Yes | Fixed, see above. |
| 14.3.1 After signing out | Yes | The page forgets everything it had loaded; only the colour theme stays in the browser's storage. API answers are never cached. |
| 15.1.1, 15.2.1 Updates | Yes | Fixed, see above. |
| 15.3.1 Only the needed fields | Yes | Every answer has its own type; database rows are never sent as they are. |

## Known limits

- One factor only: a password. A second one is a Level 2 requirement.
- The API and the database talk without encryption, on a private network inside one server.
