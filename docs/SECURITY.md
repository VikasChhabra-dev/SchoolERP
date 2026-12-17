# Security

How SchoolERP protects school data, what was checked in Phase 16, and what a school or operator must do before going live. The design details are in [ARCHITECTURE.md §4o](ARCHITECTURE.md#4o-phase-16-as-built-security-hardening-and-performance).

## 1. What we protect

| Asset | Why it matters |
|---|---|
| Student and parent records (names, dates of birth, addresses, phone numbers, photos, documents) | Children's personal data under the DPDP Act 2023; the most sensitive thing in the system |
| Marks, report cards, attendance, discipline remarks | Wrong or leaked results harm students; changes must be traceable |
| Fees, receipts, refunds, salaries | Money: tampering or fraud by insiders or outsiders |
| Staff and admin accounts | One stolen admin password exposes a whole school |
| Payment gateway and messaging keys | Encrypted per school; a leak lets someone take payments or send SMS as the school |
| Other schools' data | One deployment serves many schools; a bug in one school's request must never reach another |

## 2. Threats and how they are handled

| Threat | Controls |
|---|---|
| **One school reads or changes another school's data** (a code bug, a crafted id) | EF Core tenant filters on every query; the auditing interceptor refuses writes to another school; **PostgreSQL row-level security** on every school table enforced through a role without `BYPASSRLS`; the X-School-Id header only works for platform super admins; a test sweep probes 24 record URLs of another school |
| **Stolen or guessed password** | PBKDF2 hashing; lock-out after 5 failures for 15 min (also for wrong two-step codes); same timing for unknown accounts; per-IP rate limits on sign-in and OTP; **two-step verification** (authenticator app) that a school can require per role |
| **Stolen session** (lost phone, shared computer) | 15-minute access tokens; rotating refresh tokens with reuse detection (a replay ends the whole session); **sign out one device / all others**; administrators can sign a user out everywhere; schools set an inactivity sign-out (1–30 days); deactivation, password change and role change cut access within the next request |
| **Forged or edited tokens** | HS256 only, issuer/audience/lifetime checked, `alg: none` and other keys refused; tokens carry a security stamp and session id that are checked against the database (cached 60 s, Redis across instances) |
| **Privilege escalation** (a teacher acting as an accountant) | Permission claims checked per endpoint; a role can only be granted by someone who already has its permissions; a test proves every permission-gated endpoint refuses a student |
| **Web attacks on the website** (XSS, clickjacking, CSRF) | React escaping; strict CSP with only `'self'`; `frame-ancestors 'none'`; tokens only in httpOnly cookies (browser JavaScript never sees them); a required custom header on every state-changing call through the website's server |
| **Cross-site attacks on the API** | Closed CSP and `nosniff` on every answer, `no-store` caching, CORS limited to listed origins, no cookies on the API itself |
| **Fake payment confirmations** | Webhook signatures verified; amounts checked against the order; idempotent recording; simulator refused in production |
| **Leaked secrets** | No secret in source or in front-end code; production refuses to start with development keys; gateway/messaging keys and authenticator secrets encrypted with Data Protection; audit logs mask secrets |
| **Insider misuse** | Every change to every record is in the audit trail (who, when, from where, field by field) and visible to auditors in Settings → Security; fee changes also in the fee audit log; receipts are cancelled, never deleted |
| **Vulnerable dependencies** | `dotnet list package --vulnerable` and `npm audit` (see §5) |

## 3. Pen-test checks (automated, run with every test run)

Found in Phase 16 and fixed:
* The academic calendar endpoints had no authorization attribute. Nothing leaked (the tenant filters returned no rows without a school), but they now require a signed-in school member. `/system/info` (version and migration count for deployment checks) is anonymous on purpose and is now marked so.
* A transitive NuGet package (`Microsoft.Bcl.Cryptography` 10.0.2, GHSA-jhxf-6qff-p2jg, high) is pinned to the patched 10.0.16.

Checked by tests (`PenTestTests`, `RowLevelSecurityTests`, `TwoFactorTests`):
1. Every endpoint declares who may call it, and the anonymous surface is exactly: sign-in/OTP/2FA/refresh, the public admission portal, payment checkout/return pages and webhooks, GPS devices, `/system/info`.
2. Without a token, every other endpoint (all routes and methods, over 300) answers 401.
3. A student gets 403 from every endpoint that needs a permission they don't have (over 200).
4. Another school's administrator gets no success from 24 record URLs of the demo school and 5 write attempts on them.
5. Raw SQL and `IgnoreQueryFilters()` inside a school request see only that school; inserting or moving a row into another school fails in the database.
6. Edited claims, unsigned tokens and tokens signed with another key are refused.
7. Two-step codes can't be replayed; challenges are single-use; recovery codes work once; repeated wrong codes lock the account; required-role users are blocked until they set it up and can't turn it off.
8. A signed-out device's access token stops at the next request.
9. Security headers on every answer, no `Server` header, sign-in answers never compressed.
10. The production configuration check refuses development keys, demo data, simulators, OTPs in logs, the default database password and insecure origins.

Not covered by automated tests (do before go-live): an external penetration test by a third party, and a review of the hosting setup (TLS, firewall, backups).

## 4. Go-live checklist

**Secrets and configuration**
- [ ] `JWT_SIGNING_KEY` and `TOKEN_HASH_KEY`: two different random values (`openssl rand -base64 48`) from the secret store.
- [ ] Database password, Redis password: long and random; database not reachable from the internet.
- [ ] `ASPNETCORE_ENVIRONMENT=Production` — the API then refuses unsafe settings (don't set `Security:AllowUnsafeConfiguration`).
- [ ] Data Protection keys volume (`/data/keys`) persistent and **backed up**; losing it means re-entering every gateway/SMS key and every user setting up two-step verification again.
- [ ] `Auth__TwoFactor__RequireForSuperAdmin=true`; the super admin sets up an authenticator before onboarding schools.
- [ ] `Cors__Origins` only the HTTPS app origins you use (or none); `Payments__PublicBaseUrl` HTTPS.
- [ ] `ReverseProxy__TrustedNetworks` only the website/reverse-proxy network.
- [ ] Demo seeding off (`Seed__DemoSchool` unset); no simulators.

**Each school**
- [ ] Settings → Security: require two-step verification for at least School admin, Principal, Accountant and Cashier.
- [ ] Choose the inactivity sign-out (7 days is a sensible default for staff on shared computers).
- [ ] Review Users: deactivate people who have left; check who holds School admin.
- [ ] Look at Security → Sign-in activity every week (the overview shows failed sign-ins and lock-outs).

**Operations**
- [ ] TLS everywhere (HSTS is sent in production); HTTP redirects to HTTPS at the proxy.
- [ ] Nightly encrypted database backups, restore tested.
- [ ] Logs shipped somewhere central; alert on bursts of `locked_out` and 5xx.
- [ ] Dependency scans in CI (see below) and monthly updates.

## 5. Dependency scan results (Phase 16)

| Part | Command | Result |
|---|---|---|
| API (.NET) | `dotnet list package --vulnerable --include-transitive` | No vulnerable packages |
| Website | `npm audit --omit=dev` | 0 vulnerabilities |
| Mobile apps | `npm audit --omit=dev` | 8 moderate, all in Expo/React Native tooling: `minimatch` via `@expo/fingerprint` (build-time file matching), `css-what`/`css-select` via `react-native-svg` (parses the app's own SVG styles). None handles input from users. npm's only "fix" is a downgrade to Expo 52, which we don't take; update when Expo ships patched versions. |

## 6. Measured performance (Phase 16)

Demo school on a 2-vCPU development machine, API and PostgreSQL on the same box, 10 concurrent clients × 200 requests per endpoint, signed in as the school admin.

| Endpoint | Requests/s | p50 ms | p95 ms | Compression |
|---|---|---|---|---|
| `/auth/me` | 354 | 27 | 39 | — (auth answers aren't compressed) |
| `/students?pageSize=50` | 110 | 88 | 128 | br |
| `/dashboard` (cached) | 1,430 | 5 | 14 | br |
| `/dashboard?fresh=true` | 34 | 287 | 355 | br |
| `/fees/receipts?pageSize=50` | 189 | 50 | 79 | br |
| `/fees/reports/defaulters` | 233 | 40 | 67 | br |
| `/reports/students-strength` | 381 | 24 | 41 | br |
| `/security/audit?pageSize=25` | 146 | 65 | 97 | br |
| `/attendance/reports/daily` | 161 | 60 | 82 | br |

Production hardware and a larger school will differ; repeat the measurement there before go-live (Phase 17).

## 7. Reporting a problem

Email the platform operator's security contact with what you found and how to reproduce it. Please don't test against a live school's data and don't share details publicly until it is fixed.
