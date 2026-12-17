# SchoolERP

Multi-school, SaaS-ready School Management ERP for Indian schools (CBSE / ICSE / State Board).
Backend: .NET 10 · EF Core 10 · PostgreSQL · Redis. Clients: Next.js admin web, Expo mobile apps.

**Current state: Phases 1–16 of 17 complete.** See [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md).

What exists today:
- Clean Architecture solution (Domain / Application / Infrastructure / API / Tests)
- Full relational schema: 109 tables with PostgreSQL row-level security on every school table (EF Core migrations per phase), `database/schema.sql`
- Server-side tenant isolation (query filters + write guard, fail-closed)
- Automatic audit stamping, soft delete, and append-only financial records
- Health check, Swagger, centralised error handling
- Docker Compose (Postgres, Redis, API), CI workflow
- **Auth:** password, OTP, refresh-token rotation, forgot password / activation, lockout, rate limiting, login history
- **Access control:** 49 permissions, 9 configurable built-in roles per school plus custom roles, escalation guards, Super Admin school onboarding
- Full audit log with secrets masked
- **School configuration:** profile & logo, branches, academic sessions (lock, copy to new year), classes, sections, subjects, timings, holidays, events, calendar, board-specific grading
- **Admin website** (`admin-web/`): secure login, dashboard and all settings screens, wired to the real API
- **People:** admissions with automatic numbering and sibling detection, promotion, transfer (TC) and withdrawal, documents, ID cards with signed QR, Excel import/export; parents; teachers & staff with subject assignments and class teachers; app logins for everyone
- **Mobile apps** (`mobile/`): student, parent and teacher apps from one Expo codebase (combined or separate store builds), with secure token storage, Hindi/English, dark mode, push registration, and real dashboards (see [`mobile/README.md`](mobile/README.md))
- **Attendance & leave:** daily or period-wise registers with a teacher cut-off, office reopen and logged corrections; parent leave requests approved by the class teacher; absence notices queued for parents; daily, monthly and low-attendance reports with Excel export; staff attendance with app check-in (optional campus geofence), leave types, balances, approvals and adjustments
- **Homework:** set by subject teachers for their sections with attachments, due time, marks and late rules; students (or parents) submit text, photos and PDFs from the app; teachers check, mark, return for redo or do a notebook check; completion and submission-rate reports; study material (files and links) per class and subject
- **Examinations:** exams and date sheets, marks entry by subject teachers with submit / approve / return, results with grades, ranks and pass rules worked out on the server, publish and logged unpublish, result sheet and analysis with Excel export, class-teacher and principal remarks, printable PDF report cards; students and parents see date sheets, results and report cards in the app, teachers enter marks from the app
- **Fees & accounting:** fee heads, late-fee rules and concession templates; class structures with installments; repeatable dues generation; concessions, waivers, one-off charges and late-fee exemptions; cashier counters with daily close and verification; collection with oldest-first allocation, idempotency and gap-free printable receipts; receipt cancellation by reversal; refunds with two-person approval; carry-forward; leaving settlement and fee clearance for TCs; an append-only ledger per student; collection, overdue, class and concession reports with Excel and reminders; nightly late fees. Parents and students see dues and download receipts in the app
- **Payroll:** salary structures with history, monthly payroll with loss of pay and pro-rating, adjustments, finalize to permanent records, corrections by reversal, payment marking, salary register and payslip PDFs; staff see their own payslips
- **Online payments:** Razorpay and Cashfree with encrypted, write-only keys per school; parents pay chosen installments from the app through a hosted checkout page; confirmation by signature, webhook or a 5-minute status check with exactly one receipt; overpayments held as advances for review; refunds back through the gateway; settlement report import and reconciliation; a development gateway simulator
- **Timetables:** bell schedule with short days; section timetables as drafts published from a date with full version history; teacher and room clash checks; an automatic generator for one section or the whole school; cover for absent teachers with free-teacher suggestions, app notifications and period attendance by the substitute; teacher load and subject coverage reports; printable section, teacher and session-calendar PDFs; today's timetable and the week in the student, parent and teacher apps
- **Communication:** notices and circulars to the school, classes, sections or roles with attachments, scheduling, acknowledgement, read reports and reminders; parent–teacher conversations with photos and PDFs; parent-teacher meeting requests, confirmations and notes; app push (Expo), SMS (MSG91, DLT), email (SMTP) and WhatsApp (Meta) per school with encrypted keys, category rules, quiet hours, a daily SMS limit, retries and a delivery log; login codes by SMS/email; a development simulator for every provider
- **Library:** catalogue with accession-numbered copies (Excel import/export), issue and return at the desk, limits, due dates around holidays, renewals, reservations with holds, late/lost/damage fines (onto the fee account, paid, or waived), reminders, TC clearance, reports; students, parents and teachers see their books in the app
- **Transport:** vehicles (fitness/insurance/PUC/permit) and drivers (licence, police verification) with expiry alerts, routes and stops with times and stop fees, riders with capacity checks, stop-and-month transport dues through the fee engine, route sheets, GPS tracker endpoint with live bus position and "bus is nearly here" alerts for parents
- **Online admission:** public portal per school (`/apply/{code}`, English and Hindi) with age rules, seats and documents, application number + tracking code, uploads and the application fee online; admission desk with review, interactions, offers with seat limits, a numbered waitlist, enquiries with follow-ups, and one-click enrolment (student, parents, documents, fee dues)
- **Reports & analytics:** live dashboard from every module, 22 reports (students, attendance, exams, fees, payroll, staff, admissions, library, transport, messages) with filters, charts, totals, Excel and PDF, saved and shared reports, and a Monday weekly summary
- **Security hardening:** database row-level security (a second wall behind the query filters), two-step verification with an authenticator app and recovery codes (schools can require it per role), signed-in devices with sign-out per device, inactivity sign-out, admin reset and sign-out-everywhere, security page with sign-in activity and the audit trail, strict security headers on API and website, a production configuration check that refuses development keys and simulators, Redis-shared session revocation and dashboard cache, response compression, new indexes, and automated pen-test checks (every endpoint's authorization, cross-school ids, forged tokens). See [`docs/SECURITY.md`](docs/SECURITY.md)
- 246 passing backend tests (unit + integration against real PostgreSQL); website and mobile lint, typecheck and build in CI

## Admin website
```bash
cd admin-web
cp .env.example .env.local     # BACKEND_URL=http://localhost:5080
npm install
npm run dev                    # http://localhost:3000
```
Sign in with school code `DEMO`, `admin@demo-school.in`, `Demo@2026` (API running in Development). Other demo logins: `teacher@`, `parent@` (two children), `student@` … `@demo-school.in`, same password.
With Docker Compose the website is at `http://localhost:3000` and the API at `http://localhost:5080`.

## Mobile apps
```bash
cd mobile
cp .env.example .env           # EXPO_PUBLIC_API_URL (Android emulator: http://10.0.2.2:5080)
npm install
npx expo start                 # a = Android, i = iOS, w = web
```
Parent `parent@demo-school.in`, student admission no. `2026/0028`, teacher `teacher@demo-school.in` (school `DEMO`, `Demo@2026`). Admission portal: `http://localhost:3000/apply/demo` (track `APP/2027/0001`, code `DEMOK-IDS27`). APK / AAB / iOS builds with EAS are covered in [`mobile/README.md`](mobile/README.md).

## Try the API directly (Development)
Start the API (below), open Swagger at `http://localhost:5080/swagger`, call `POST /api/v1/auth/login` with
```json
{ "schoolCode": "DEMO", "identifier": "admin@demo-school.in", "password": "Demo@2026" }
```
then click **Authorize** and paste the `accessToken`. The other demo logins (one per role) are listed in
`docs/ARCHITECTURE.md` §4a. In Development, OTP codes appear in the server log.

## Run locally

### Option A: Docker
```bash
cp .env.example .env          # set POSTGRES_PASSWORD and REDIS_PASSWORD
docker compose up --build
# http://localhost:5080/health  → Healthy
```
In Development the API applies migrations on start. Swagger: `http://localhost:5080/swagger`.

### Option B: .NET SDK
Requirements: .NET 10 SDK, PostgreSQL 16, `dotnet tool install -g dotnet-ef --version "10.*"`.
```bash
cd backend
# edit src/SchoolERP.API/appsettings.json connection string if needed
dotnet ef database update -p src/SchoolERP.Infrastructure -s src/SchoolERP.API
ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/SchoolERP.API
dotnet test        # needs PostgreSQL; override with TEST_POSTGRES="Host=...;Username=...;Password=..."
```

### Adding a migration
```bash
cd backend
dotnet ef migrations add <Name> -p src/SchoolERP.Infrastructure -s src/SchoolERP.API -o Persistence/Migrations
```

## Rules that are enforced in code
- Every tenant-owned query is filtered to the caller's school. No school context → no rows.
- Inserting or updating a row for another school throws.
- Financial rows can't be deleted and their amounts can't be edited. Use reversal entries.
- All foreign keys are `ON DELETE RESTRICT`.
- Every school endpoint needs a permission plus a school context. Super Admins choose a school with `X-School-Id`.
- Nobody can grant a permission they don't hold.
- Secrets come only from environment or secret store (`.env` is git-ignored). Outside Development the API won't start without `Jwt__SigningKey` and `Security__TokenHashKey`; in Production it also refuses development keys, demo data, simulators and other unsafe settings.
- PostgreSQL itself refuses rows of another school inside a school request (row-level security through the `erp_app` role).
- Users in roles the school marks as "two-step required" can only reach their account security until they set it up.
