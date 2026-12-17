# SchoolERP: Architecture & Design

Status: **Phases 1–15 complete** (through fees, payroll, online payments, timetables, communication, library, transport, online admission, and reports & analytics; see section 8).
Next: **Phase 14** (online admission).

---

## 1. System overview

```
 ┌─────────────────────┐   ┌─────────────────────┐   ┌──────────────────────┐
 │ Mobile (Expo / RN)  │   │ Admin web (Next.js) │   │ Public admission     │
 │ Student·Parent·     │   │ Admin·Principal·    │   │ portal (Next.js,     │
 │ Teacher apps        │   │ Accountant·Cashier  │   │ unauthenticated)     │
 └─────────┬───────────┘   └─────────┬───────────┘   └──────────┬───────────┘
           │  HTTPS + JWT            │                          │
           └─────────────┬───────────┴──────────────────────────┘
                         ▼
             ┌────────────────────────┐      webhooks      ┌──────────────────┐
             │  SchoolERP.API (.NET)  │◄───────────────────│ Razorpay/Cashfree│
             │  /api/v1/*  Swagger    │                    └──────────────────┘
             └──┬────────┬────────┬───┘
                │        │        │  outbox → background workers
         ┌──────▼──┐ ┌───▼───┐ ┌──▼───────────────────────────────┐
         │Postgres │ │ Redis │ │ FCM · SMS · Email · WhatsApp ·    │
         │ (OLTP)  │ │cache, │ │ PDF generation · late-fee job ·   │
         │         │ │rate   │ │ reconciliation import             │
         └─────────┘ │limit, │ └───────────────────────────────────┘
                     │locks  │        ┌───────────────────────┐
                     └───────┘        │ Object storage (S3-   │
                                      │ compatible), private  │
                                      └───────────────────────┘
```

**One backend, three client surfaces.** All business rules (fees, grades, late fees,
balances, permissions) live in the API. Clients render and validate input only
(spec rules 8 and 9: no business logic in the frontend).

## 2. Repository layout

```
school-erp/
├── backend/
│   ├── src/
│   │   ├── SchoolERP.Domain          entities, enums, invariants (no dependencies)
│   │   ├── SchoolERP.Application     use cases, DTOs, validators, interfaces
│   │   ├── SchoolERP.Infrastructure  EF Core, Postgres, Redis, gateways, storage, messaging
│   │   └── SchoolERP.API             controllers, auth, middleware, Swagger
│   └── tests/SchoolERP.Tests
├── admin-web/        (Phase 3+)  Next.js + TypeScript + Tailwind
├── mobile/           (Phase 5)   Expo Router + NativeWind + TanStack Query
├── database/schema.sql           idempotent SQL generated from EF migrations
├── docs/
└── docker-compose.yml
```

Dependency direction: API → Infrastructure → Application → Domain. The Domain project references nothing.

Inside Application, code is organised **by business module** (Students, Attendance, Fees, …),
each with commands/queries, DTOs, validators and an authorization policy.

## 3. Multi-tenancy

| Concern | Decision |
|---|---|
| Model | Shared database, shared schema, `school_id` column on every tenant-owned table |
| Source of tenant | `school_id` claim in the signed JWT. Only a Super Admin may switch school via `X-School-Id` |
| Read isolation | EF Core global query filter on every `ITenantEntity` (`school_id = current`) |
| Fail-closed | With no tenant in context, the filter compares against `Guid.Empty` and returns nothing |
| Write isolation | `AuditingInterceptor` stamps `school_id` on inserts and **throws** on any write to another school, or on any attempt to move a row between schools |
| Uniques | Scoped per school (e.g. `(school_id, admission_number)`) |
| Branches | `branch_id` on relevant rows; a user role can be limited to a branch |
| Escape hatch | `IgnoreQueryFilters()` is permitted only in platform code paths (onboarding, cross-school reporting for Super Admin) and must be code-reviewed |
| Row-level security | Postgres RLS policies on `school_id` as a second line of defence, live since Phase 16 (§4o) |

Covered by tests: cross-school reads, missing tenant, cross-school insert, audit stamping.

## 4. Identity, roles and permissions

* **Users** hold login credentials (mobile and/or email, password hash, OTP). One user can hold
  several roles (e.g. a teacher who is also a parent).
* **Roles** are per school. The 10 system roles are seeded per school and can be customised.
* **Permissions** are a global catalogue of codes (`students.read`, `attendance.mark`,
  `attendance.edit`, `fees.collect`, `fees.refund.approve`, `receipts.cancel`, …).
  `RolePermissions` maps them, so permissions are configurable per school (spec §3).
* **JWT** carries `sub`, `school_id`, roles and a compact permission list. Access token 15 min;
  refresh token 30 days, stored as a SHA-256 hash, **rotated on every use** with reuse detection
  (a reused token revokes the whole family). `SecurityStamp` revokes all sessions on password change.

**Row-level data scoping** (enforced in Application handlers, not just by role):

| Role | Can see |
|---|---|
| Parent | students in `parent_student_mappings` for their parent record |
| Student | their own `student_id` only |
| Teacher | sections/subjects in `teacher_assignments` for the current session (plus class-teacher section) |
| Cashier | fee collection, own shift and receipts; no refund approval or structure edits |
| Accountant | all fee functions incl. refund approval, reports, reconciliation |

Each module exposes an `IResourceAuthorizer` (e.g. `CanAccessStudent(userId, studentId)`)
so the rule is written once and reused by every endpoint.

## 4a. Phase 2 as built: authentication & access control

### Sign-in options
| Endpoint | Purpose |
|---|---|
| `POST /api/v1/auth/login` | School code + email **or** mobile (any Indian format, normalised to `+91…`) + password |
| `POST /api/v1/auth/otp/request` | Sends a 6-digit code (`purpose`: `login` or `reset`). Always returns 202, so it can't reveal whether an account exists |
| `POST /api/v1/auth/otp/login` | Sign in with the code |
| `POST /api/v1/auth/password/reset` | Forgot password **and** first-time account activation (users created without a password) |
| `POST /api/v1/auth/refresh` | Rotates the refresh token; a replayed old token revokes the whole session family |
| `POST /api/v1/auth/logout` · `logout-all` · `password/change` · `GET me` | Session management; `me` returns roles + permissions for client navigation |

Super Admins sign in with an empty school code.

### Security controls
* **Passwords:** ASP.NET Identity PBKDF2 (HMAC-SHA512, 100k iterations, salted). Policy: 8–128 characters with a letter and a digit. Hashes are upgraded automatically on login.
* **Lockout:** 5 failed attempts → 15 minutes (configurable under `Auth`). Unknown users take the same time to reject as known ones.
* **OTP:** HMAC-hashed, single use, 5-minute expiry, 5 tries, at most 3 codes per 15 minutes per user. Requesting a new code invalidates the previous one.
* **Tokens:** 15-minute JWT (HS256) with `sub`, `school_id`, `role`, `perm`, `stamp`. 30-day refresh tokens stored only as an HMAC hash, rotated on every use, with reuse detection.
* **Instant revocation:** each request checks the user's security stamp and active flag (cached for 60 s and evicted immediately on change). Deactivation, password change/reset, role change and logout-all cut off existing access tokens at once.
* **Rate limiting:** per-IP fixed windows on auth (10/min) and OTP (3/min) endpoints.
* **Login history:** every attempt is recorded with result, reason, IP and user agent.
* **Audit log:** every insert, update and delete (except high-volume technical tables) is written to `audit_logs` with before/after values. Password hashes, token hashes and gateway secrets are masked.
* **Keys:** `Jwt:SigningKey` and `Security:TokenHashKey` must each be ≥ 32 characters and come from the environment or secret store. The app refuses to start without them. Only `appsettings.Development.json` contains dev keys.

### Authorization model
* `[HasPermission("users.manage")]` on every school endpoint. The caller must hold the permission **and** be bound to a school.
* Platform endpoints (`/schools`) are Super Admin only. A Super Admin acts inside a school only by sending `X-School-Id`. For anyone else the header is ignored.
* **Permission catalogue:** 49 codes across 17 modules (`PermissionCatalog`), synced to the database at startup. Each new school gets the 9 built-in roles with sensible defaults, and every school can edit them or create its own.
* **Privilege-escalation guards:** nobody can grant, remove or assign permissions they don't hold themselves. Nobody can change their own roles or deactivate themselves. The School Admin role can't be reduced. Built-in roles can't be deleted or renamed.
* **Tenant isolation:** `users` now has the same fail-closed query filter as other tenant tables. Writes to a user of another school, or creation of a platform admin from inside a school, are rejected in the interceptor. Another school's records return **404**, so their existence isn't confirmed.
* **Relationship scoping:** `StudentAccessService` is the single place that decides which students a caller can see. Parents see their linked children, students see themselves, teachers see the sections they teach or class-teach in the current session (last year's sections don't count), and office roles that hold `students.read` see the whole school. A teacher who is also a parent gets both sets. Modules from Phase 4 onward must call it.

### Users & roles API
`/api/v1/users` (list with search, role filter, active filter, sort and paging; create; update; set roles; activate; deactivate; login history),
`/api/v1/roles` (list with user counts; create; rename; set permissions; delete custom roles), `/api/v1/permissions`,
`/api/v1/schools` (Super Admin: onboard a school with its main branch, 9 roles and an admin user; list; activate; deactivate).

### Dev seed data (Development only)
| Who | School code | Login | Password |
|---|---|---|---|
| Platform Super Admin | *(empty)* | superadmin@schoolerp.local | SuperAdmin@2026 |
| School Admin | DEMO | admin@demo-school.in / 9000000001 | Demo@2026 |
| Principal, Accountant, Cashier, Teacher, Parent, Student, Librarian, Transport Manager | DEMO | principal@ / accounts@ / cashier@ / teacher@ / parent@ / student@ / library@ / transport@ demo-school.in (mobiles 9000000002–09) | Demo@2026 |

OTP codes go to the user by SMS (or email, for an email login) through the school's provider (Phase 12, §4k). Only where `Notifications:LogOtps` is on (Development) are codes also written to the server log; in production a failure is logged without the code.

### Tests (26 at the end of Phase 2; 48 after Phase 3)
Integration tests boot the real API against a throw-away PostgreSQL database. They cover: email and mobile login, wrong password and wrong school code, lockout, validation errors, refresh rotation and reuse detection, logout, OTP login and single use, no account probing, password reset ending old sessions, permission enforcement per role, user creation and OTP activation, duplicate detection, the escalation guard, built-in role protection, immediate cut-off on deactivation, school onboarding with full isolation (including the X-School-Id rules), and audit logging with masking. Unit tests cover relationship scoping for each role.

## 4b. Phase 3 as built: school configuration & admin website

### Configuration API (`/api/v1`)
| Area | Endpoints | Key rules |
|---|---|---|
| School profile | `GET/PUT /school`, `POST /school/logo`, `GET /school/overview` | PIN code, GSTIN and time-zone validation. The logo is checked by its actual file bytes (PNG/JPEG/WebP, ≤ 2 MB), not by the name or type the browser claims. |
| Files | `GET /files/{id}` | Private storage, school-scoped (another school's file returns 404), path-traversal-safe keys, `nosniff`. |
| Branches | CRUD `/branches` | The main branch can't be deleted or deactivated. A branch with classes can't be deleted. |
| Academic sessions | CRUD, `set-current`, `lock`/`unlock`, `copy-structure` | No overlapping dates, ≤ 18 months, exactly one current session (switched in one transaction). A locked session is read-only for sections, subjects and holidays. **Copy structure** sets up a new year from a previous one (sections and class subjects; class teachers aren't copied). |
| Classes & sections | CRUD `/classes`, `/sections` | Classes are permanent; sections belong to a session. Duplicate names are rejected. Capacity can't drop below the number enrolled. Classes or sections still in use can't be deleted. |
| Class subjects | `GET/PUT /classes/{id}/subjects?sessionId=` | Replaces the list with periods per week. Removing a subject that has teachers assigned is blocked. |
| Subjects | CRUD `/subjects` | Codes are unique (soft-deleted ones included). A subject in use can't be deleted. |
| Timings | `GET/PUT /school/timings` | Start/end time, late-mark threshold, working days, half days, office hours. |
| Holidays & events | CRUD `/calendar/holidays`, `/calendar/events` | Holidays must fall inside their session and can't overlap each other. Events are stored in UTC and shown on the school-local date. |
| Calendar | `GET /calendar?from&to` | Holidays and events, plus a **working-day count** (working days minus holidays), used later by attendance percentages. |
| Grading | CRUD `/grading`, presets, `from-preset/{key}`, `{id}/preview` | Bands are defined by a starting percentage; one must start at 0, and starts and grade names must be unique. Presets: CBSE 8-point, ICSE percentage bands, State-board divisions, Primary descriptive. Each new school gets its board's preset as the default. The default scale can't be deleted, and scales used by published results can't be edited. `GradeCalculator` is the single place a percentage becomes a grade (Phase 8 uses it). |

Reads that every member needs (profile, sessions, timings, calendar, grading) only require being in the school. Academic reads need `academics.read`. All changes need `school.manage` or `academics.manage`.

**Demo seed** (Development): sessions 2025-26 (locked) and 2026-27 (current); 15 classes (Nursery–Class 12) with 27 sections; 14 subjects mapped per class; 9 Indian holidays; 3 events.

**Transactions note:** the database connection retries on transient failures, so any multi-step transaction must run through `Database.CreateExecutionStrategy().ExecuteAsync(...)` (as `SetCurrentAsync` does). Fee posting in Phase 9 follows the same pattern.

### Admin website (`admin-web/`, Next.js 16 · TypeScript · Tailwind 4 · TanStack Query · React Hook Form + Zod)
* **Backend-for-frontend:** the browser only talks to the Next.js server. `/api/auth/login` signs in and stores the access and refresh tokens in **httpOnly cookies** (JavaScript never sees them). `/api/proxy/v1/*` forwards to the API with the token attached, refreshes on 401 and retries once.
* **Concurrent refresh safety:** when several requests find an expired token at once, they share one refresh call, so the backend's reuse detection doesn't end the session. Verified live: 5 parallel requests → 1 rotation, session still valid.
* **CSRF:** every non-GET proxy call must carry `X-Requested-With: erp-admin`, which a cross-site page can't send. The refresh cookie is `SameSite=Strict`.
* **Client IPs:** the API trusts `X-Forwarded-For` only from networks listed in `ReverseProxy:TrustedNetworks` (loopback by default). Per-user rate limits and login history stay accurate behind the website, and browsers can't spoof their address.
* `src/proxy.ts` (Next 16's replacement for middleware) sends signed-out visitors to `/login`. The API still checks every request.
* **Screens:** login, dashboard (live counts, setup checklist, next 60 days), school profile and logo, branches, academic sessions (create, make current, lock/unlock, copy structure, delete), classes and sections (session switcher, section chips, class-subject editor), subjects, timings, holidays and calendar (month grid plus lists), grading (scale editor, presets, live "try a percentage"), users (search, filters, paging, create, edit, roles, activate/deactivate), roles and permissions (matrix; the website greys out permissions you don't hold).
* **Navigation** follows spec §24 and is filtered by the user's permissions. Modules not built yet are shown greyed out with their phase number (e.g. "P4") and aren't clickable.
* **UX:** reusable components (Button, Field, Modal, ConfirmDialog, DataTable, Badge, skeletons, empty and error states, toasts). Server validation errors appear on the matching form fields. Light/dark mode and English/हिन्दी navigation (dictionary-based, ready for more languages). Accessible labels and visible focus.
* **Quality:** `eslint --max-warnings 0` and `next build` pass and run in CI (`admin-web-ci.yml`). Thirteen screens were checked in a real browser with no console errors.

## 4c. Phase 4 as built: students, parents, teachers & staff

### Students (`/api/v1/students`)
| Capability | Notes |
|---|---|
| Admission | Choose a section in the session; capacity and roll-number checks; admission number **generated** from the school's format (default `{YYYY}/{SEQ:4}` → `2026/0114`) or entered manually (unique, soft-deleted ones included). Parents are given inline: each is **matched by mobile number**, so a sibling is linked to the existing parent instead of creating a duplicate. |
| Profile | Edit details, photo (checked by real file type), PEN (UDISE+), blood group, previous school. |
| Section & roll numbers | Change section within a session (capacity checked). `POST /sections/{id}/roll-numbers` numbers a section 1..n by name, girls first then name, or admission number (done in one transaction so the unique index never trips). |
| Promotion | `POST /students/promote` for one section: each student is **promoted** (must go to a higher class), **detained** (same class) or **graduated** (becomes Alumni). Target sections must be in a later, unlocked session and have room. Past-year enrolment is kept as history, and the old section's count still includes students who finished the year. |
| Leaving | **Transfer** (optional numbered TC, default `TC/{YYYY}/{SEQ:3}`, destination school) and **withdrawal**: ends the enrolment, records the date and reason, and **switches off the student's login**. Records are never deleted. Leaver fee settlement is part of Phase 9. |
| Documents | PDF or image ≤ 5 MB from a fixed list of types (birth certificate, TC, report card, masked Aadhaar, …), with a "verified" flag. **Download is checked per student**: a parent can't open another child's document even with its id (404). |
| Logins | Students sign in with **school code + admission number** + password (most don't have a phone). Parents and employees sign in by mobile and activate with an OTP. |
| ID card | `GET /students/{id}/id-card` returns the card data, including an **HMAC-signed QR** (`SERP1.<id>.<sig>`). `GET /students/verify-card?token=` checks a scanned card: forged or tampered codes fail, and so do cards of students who have left. The admin website prints a CR80-size card. |
| Excel | `GET /students/import/template` gives a template with a live Classes sheet (free seats). `POST /students/import?commit=` **validates every row first** (required fields, dates in several formats, class written as "Class 6" or "6", capacity, duplicate admission/roll numbers within the file and the database, valid mobiles), returns errors per row, and saves **nothing unless all rows are valid**. Siblings within one file share their parent. `GET /students/export` exports the filtered list. Text cells are written as text and formula-like values are neutralised. |

### Parents (`/api/v1/parents`)
One record per mobile number per school (unique index). Search covers name, mobile, email and child's name. Children can be linked and unlinked (relationship, primary contact, can-pay-fees). **Creating a parent login for a mobile that already belongs to a staff login adds the Parent role to that same account**, so a teacher who is also a parent has one login with both roles.

### Teachers & staff (`/api/v1/employees/{Teacher|Staff}`)
Separate tables, one service. Employee codes are generated (`EMP{SEQ:4}`) or entered manually, and codes and mobiles are unique across both tables. Also: photo, documents (HR-only: `employees.manage`), relieve/rejoin, and logins (teachers get the Teacher role; staff need an explicit role such as Cashier or Librarian).
**Teaching assignments** (`/api/v1/teacher-assignments`): the subject must be in that class's subjects for the session; one teacher per subject per section. **Class teacher** (`PUT /sections/{id}/class-teacher`): one per section, and a teacher can be class teacher of only one section per session. A class teacher can't be relieved until replaced. Relieving removes this session's assignments and switches off the login.

### Numbering (`/api/v1/numbering`)
Formats per school with the tokens `{YYYY}`, `{YY}`, `{SEQ:n}`. Counters live in `number_sequences` (optimistic concurrency with retry) and restart each year when the format contains a year token.

### Relationship scoping update
`StudentAccessService` now also governs file downloads. Teacher scope covers active students enrolled in their sections in the current session, so promoting students into next year doesn't cut a teacher off before the year ends.

### Moved to later phases (not dropped)
Employee **attendance and leave** → Phase 6 (done, see §4e). **Salaries** → Phase 9 (append-only accounting). Parent **communication history** → Phase 12 (done, see §4k).

### Demo data (Development)
8 teachers with assignments and class teachers (the demo Teacher teaches Maths in 6 A/6 B and is class teacher of 6 A), 4 staff linked to the demo staff logins, 113 students in 7 sections with parents. The **demo Parent has two children** (Aarav, Class 6 A; Diya, Class 2 A), and the **demo Student login is Aarav**.

### Admin website
Students (filters, paging, export), admission form, student profile (overview, parents, documents, history; edit, change section, transfer, withdraw, create login, photo), printable ID card with QR, import (template download, check, import with per-row errors), promotion (per-student promote/detain/graduate with sensible defaults), parents (list, detail, link/unlink child, create login), teachers & staff (list with tabs, profile, assignments, documents, relieve/rejoin, login with role choice). The section dialog sets the class teacher and generates roll numbers. All of this was checked in a real browser, including an admission that was linked automatically to an existing parent.

### Tests (57 passing)
New: generated numbers and sibling linking, duplicate admission number, capacity, roll-number order, **teacher and parent scoping** (lists and direct ids), **per-student document access**, admission-number login, ID-card QR verification (valid, tampered, after leaving), transfer with TC and login cut-off, the teacher-and-parent single login, Excel import all-or-nothing with per-row errors and sibling parents, export content, assignment and class-teacher rules, staff login requiring a role, and promotion (promote, detain, wrong-direction rejection, repeat rejection, graduation, history kept).

## 4d. Phase 5 as built: student, parent & teacher mobile apps

### Mobile API (`/api/v1/me`, any signed-in school member)
| Endpoint | Purpose |
|---|---|
| `GET children` | Parent: linked children (class, section, roll, photo). Student: themselves. |
| `GET student-dashboard?studentId=` | Class, roll, class teacher, subjects with teachers and periods, session progress (working days so far / total, from the calendar), today-is-holiday, next holidays and events, and the list of modules arriving in later phases. `studentId` passes through `StudentAccessService`, so a parent gets 404 for a child who is not theirs. |
| `GET teacher-dashboard` | Sections taught this session with subjects and student counts, class-teacher section, today-is-holiday, upcoming calendar. |
| `POST devices` / `DELETE devices?token=` | Register / remove an FCM or APNs token for push (sending comes in Phase 12). A token moves to the user who registered it last. |
| `PUT preferences` | Language (`en`/`hi`), used later for notification text. |

The roster and pupil screens reuse the Phase 4 endpoints (`/sections/{id}/students`, `/students/{id}`), which already apply teacher scoping. The ID-card endpoint is now open to any school member, with the same per-student check, so students and parents can show the card.

### App (`mobile/`, Expo SDK 58 · RN 0.88 · Expo Router · NativeWind · TanStack Query · RHF + Zod)
* **One codebase, four builds.** `APP_VARIANT` = all / student / parent / teacher sets the name and bundle id (`app.config.ts`, `eas.json`). The variant also limits which roles may sign in. A user with several roles (for example, a teacher who is also a parent) switches roles in Profile.
* **Sign-in:** password or OTP with mobile, email or admission number, plus forgot password. Routes are guarded with `Stack.Protected`, so a signed-out user cannot reach app screens.
* **Tokens:** kept in expo-secure-store. Refresh is single-flight (concurrent 401s share one refresh), and a failed refresh signs the user out. No secrets are bundled; only `EXPO_PUBLIC_API_URL` and the variant.
* **Screens:**
  * Student and parent: Home, Academics, Fees*, Notices*, Profile, plus ID card (signed QR) and Calendar.
  * Parent: a child switcher on top of the student screens.
  * Teacher: Home, Classes → roster (search) → pupil (parents with Call), Attendance*, Homework*, Profile.
  * \* These are "Coming in Phase N" screens with no fake data.
* **Settings and display:** English / हिन्दी with a full dictionary and Indian date formats, and light / dark / system theme. Loading uses skeletons; error states offer retry; empty states are explicit; pull-to-refresh is available.
* **Push:** the token is registered after sign-in and removed on sign-out. The Android FCM config comes from `GOOGLE_SERVICES_JSON` (a file secret, never committed).
* **CI:** `mobile-ci` runs typecheck, lint and a web export.

### Checked in a real browser (web build, 390×844)
* Parent: home for both children, switching child, academics, the fees placeholder, ID card.
* Student: signed in with admission number `2026/0028`; profile in Hindi with dark mode.
* Teacher: home, classes, roster of 18 students in 6 A, pupil screen with a parent Call button.
* No console errors.

### Tests (62 passing)
New:
* A parent sees both children and gets 404 for another child.
* The student dashboard shows real subjects, teachers and calendar; a subject with no teacher shows none.
* The teacher dashboard shows sections and counts.
* Device tokens and language preference are saved.
* CORS allows only the configured origins.

## 4e. Phase 6 as built: attendance and leave

### Rules
* **Marking mode** (school setting): once a day by the class teacher (any assigned teacher if the section has no class teacher), or **period-wise**, where each teacher of the section marks their period and subject. In period-wise mode the day's status is worked out from the periods: absent in every period → Absent (Leave if any period was leave); missed more than half → Half day; otherwise Present (Late if late for the first period). A day is always one kind; switching mode affects only days not yet marked.
* **Every student on the roll must be marked.** The roll for a date includes pupils who left later, so past days can be corrected.
* **Teachers mark today only.** The first submission is allowed all day. Changes are allowed until the school's **cut-off time** (default 11:00, school time zone). After that the register is locked until the office **reopens** it for the rest of the day; changes made after a reopen need a reason, and the log records who reopened it.
* **Office (`attendance.edit`)** can mark or correct any date in an open session. Corrections to a submitted register need a reason. Every change is written to `attendance_logs` (before, after, reason, who, authorised by), on top of the general audit log.
* Holidays, non-working days, future dates, dates outside the session and **closed sessions** are refused.
* **Percentage** = (present + late + ½ × half day [+ leave, if the school counts leave as present]) ÷ days marked. The low-attendance threshold is a setting (default 75%).
* **Absence notices:** when a student is first marked absent today, each parent with a login gets an in-app notification (in their language) and a push delivery is queued (`notification_logs`, status Queued). Saving the register again does not notify twice. Sending is built in Phase 12.

### Student leave
* Parents apply in the app for a linked child (or the office records it). Back-dated requests are limited (default 7 days); overlapping requests are refused.
* Reviewed by the student's **class teacher** or anyone with `leave.approve`; nobody reviews their own request; rejecting needs a reason.
* Approval turns days already marked Absent into Leave (logged as corrections) and pre-fills Leave on registers not yet marked. The applicant can cancel while pending, or before an approved leave starts.

### Staff attendance and leave
* The office marks the day (`employees.manage`). Employees can **check in and out** from the app or website when the school allows it; Late is decided from the office start time plus a grace period. Optional **campus geofence** (latitude, longitude, radius): check-in is refused without location or from too far away.
* **Leave types** per school (default CL 12, SL 10, EL 15, LWP unlimited and unpaid; created for every new school and added to existing schools by the migration). Paid/unpaid, half-day allowed, teachers/staff/both.
* **Balance** for the current session = quota + adjustments − approved − pending. Applications over the balance are refused. The office records **adjustments** (carry-forward, mid-year joining) with a reason. There is no automatic pro-rating; use an adjustment.
* Reviewed by `leave.approve` holders, never one's own. Approval writes Leave (or Half day) onto staff attendance for each working day; cancelling approved future leave removes it. Phase 9 uses paid/unpaid leave for salary.
* Self-service (own check-in, own leave) needs a login linked to an active teacher or staff record, not a permission.

### API (`/api/v1`)
| Area | Endpoints |
|---|---|
| Settings | `GET/PUT attendance/settings` |
| Registers | `GET attendance/sections?date`, `GET/POST attendance/register`, `POST attendance/register/reopen`, `GET attendance/corrections` |
| Student view | `GET attendance/students/{id}?from&to` (month days + session percentage; relationship-scoped) |
| Reports | `GET attendance/reports/daily`, `/monthly`, `/low` (each with `/export` to Excel). Teachers see their own sections; parents and students are refused. |
| Student leave | `GET/POST attendance/leave-requests`, `POST …/{id}/approve`, `/reject`, `/cancel` |
| Staff attendance | `GET/POST staff-attendance`, `GET staff-attendance/monthly` (+ `/export`) |
| Staff leave | `GET/POST/PUT/DELETE leave-types`, `GET staff-leave` (+ `/export`), `POST staff-leave/{id}/approve`, `/reject`, `GET staff-leave/balances`, `POST staff-leave/adjustments` |
| Self service | `GET me/staff`, `POST me/staff/check-in`, `/check-out`, `GET/POST me/leave`, `POST me/leave/{id}/cancel` |

### Schema (migration `Phase6_Attendance`)
`student_attendance` gains `period_number` (0 = the day) and `subject_id`, unique per student, date and period; `marked_by_teacher_id` became `marked_by_user_id` (the office marks too). New `attendance_registers` (one per section, date and period: who submitted, when, reopened until/by), `leave_types`, `leave_balance_adjustments`. `employee_leaves` now references a leave type and stores the session, working days, half day and review details. `leave_applications` gains `reviewed_at`.

### Website
Attendance: mark & correct (date picker, sections with marked/not-marked status, register with P/A/LT/HD/LV buttons, arrival time for late, mark all present, reason for corrections, reopen for teacher, corrections log), leave requests (approve/reject, record leave), reports (daily summary, monthly register grid, low attendance with parent phone; Excel). Staff attendance & leave: daily sheet, monthly register, leave applications, balances with adjustments, leave types. Settings → Attendance. "My attendance & leave" for any login linked to an employee record (check in/out with location when required, balances, apply, cancel).

### Mobile
* Student and parent: Attendance tab with a month calendar, month and session percentage, a warning below the threshold, and leave requests (parents apply by picking dates on a calendar and can cancel). Home shows today's mark and percentages.
* Teacher: Attendance tab with **Mark** (today's registers → tap a pupil to cycle P → A → LT → HD → LV, all present, period picker in period-wise schools, locked banner after the cut-off), **Requests** (approve/reject class leave requests) and **Me** (check in/out with location when the school requires it, leave balance, month calendar, apply and cancel leave). Home shows today's registers and how many requests wait.

### Checked in a real browser
Website as admin (marked a section, corrected a past day with a reason and saw it in the log, approved leave, daily/monthly/low reports, staff day sheet, staff leave, balances, leave types, settings) and as teacher (marked own class, 6 B locked as not class teacher, checked in). Mobile web build as parent (calendar, applied for leave), teacher (locked register after cut-off, approved the request, Me tab) and student (home card, calendar, approved leave visible).

### Tests (77 passing)
New integration tests: teacher marks own class only; every student must be marked; absence notice queued once; cut-off lock, reopen and reason with the authoriser logged; office corrections of past days need a reason; holidays and future dates refused; period-wise day derivation; parent leave → class teacher approval → absences become leave, pre-filled Leave, overlap, back-dating limit, students can't apply, cancel rules; summaries and reports respect scope (parents refused); staff self check-in, duplicate check-in, geofence (no location, far, near); leave balances, over-balance and half-day rules, approval writes attendance, cancelling removes it, rejection needs a reason, leave-type CRUD and in-use protection, balance adjustments, Excel export. Unit tests for the percentage rule, period derivation, distance and register codes.

## 4f. Phase 7 as built: homework, assignments and study material

### Rules
* **Who sets homework:** the subject teacher, for sections where they teach that subject this session (from teaching assignments). The office can set homework in a teacher's name. One homework can go to several sections.
* **Options:** due time (must be in the future), online submission or not, accept late work or not, maximum marks (optional, only with online submission), up to 5 attachments (PDF or image, 5 MB each; type checked from the file's bytes).
* **Visibility:** students see their own section's homework; parents see each child's; teachers see homework they set or that is set for sections they teach; the office sees everything. A parent asking about one child never sees another section's work.
* **Submitting:** the student, or a linked parent (for young children), writes an answer and/or attaches up to 5 photos/PDFs, then submits. Work can be changed and resubmitted until it is evaluated. After the due time it is accepted only if late work is allowed, and it is marked late.
* **Evaluating:** the teacher who set it checks the work (marks within the maximum, feedback) or returns it for redoing with a note (required); returned work can be submitted again (attempt count kept). Work handed in on paper can be marked without an online submission. Every evaluation is kept, the latest one is shown. The office can view but evaluation is done by teachers.
* **Notebook homework** (no online submission): the teacher ticks who did it; the rest are recorded as "not done".
* **Editing:** a section with submitted work can't be removed; subject and online submission can't change after work is in; the maximum can't drop below marks already given. Homework with submitted work can't be deleted (soft delete otherwise).
* **Answer files** are private: only the student, their parents, their teachers and the office can open them (same rule as other student records). Homework attachments and study material are open to members of the school.
* **Notices** (in-app, push queued for Phase 12; English or Hindi per user): new homework → students and parents of those sections; checked, returned, or not done in a notebook check → that student and parents. A shared `NotificationQueue` never queues the same notice twice.

### Study material
Syllabus, notes, worksheets and other material per class and subject, as a PDF/image file and/or an https link (e.g. a video lesson). Shared by teachers of that subject in that class (or the office); seen by teachers, students and parents of the class. Removed by the person who shared it or the office.

### Reports
* **Student completion** for a section: for homework with online submission whose due time has passed, per student: on time, late, missing, checked, average marks (%). Excel export.
* **By subject:** homework count, submitted/expected and submission rate per section and subject.
* Teachers see their own sections; parents and students are refused.

### API (`/api/v1`)
| Area | Endpoints |
|---|---|
| Homework | `GET homework` (staff list with counts), `GET homework/student?studentId&filter=pending|overdue|submitted|evaluated|all`, `GET homework/targets`, `GET/POST/PUT/DELETE homework[/{id}]`, `POST/DELETE homework/{id}/attachments` |
| Submissions | `GET homework/{id}/submissions?sectionId`, `POST homework/{id}/submission`, `POST/DELETE homework/{id}/submission/files`, `POST homework/{id}/evaluate`, `POST homework/{id}/notebook-check` |
| Reports | `GET homework/reports/section` (+ `/export`), `GET homework/reports/summary` |
| Study material | `GET/POST materials`, `DELETE materials/{id}` |

### Schema (migration `Phase7_Homework`)
`homework` gains `allow_late_submission`; `assignment_submissions` gains `is_late`, `attempts`, `submitted_by_user_id`; `learning_materials` gains `link_url`. Indexes for due dates and evaluations; length limits on text fields.

### Website
Homework list (section, subject, "set by me" filters; counts of work in and work to check), set/edit homework (subject and sections from the teacher's assignments; teacher picker for the office), detail with attachments, submissions per section (status, attempts, files, marks), check/return dialog with image preview, notebook check, delete. Reports (student completion, by subject, Excel). Study material (add file/link, remove).

### Mobile
* Students and parents: Homework tab with To do / Overdue / Submitted / Checked / All; detail with instructions and attachments (opened privately: downloaded with the session token and shared on a phone, a blob on web); answer box, add photos (gallery or camera) or PDFs, submit and resubmit; marks and teacher's note. Home shows how much is to do, due today and overdue, with the next three. Parents now have a Homework tab (the fees placeholder moved to their home screen until Phase 9). Study material appears on the Academics tab.
* Teachers: Homework tab with their homework and counts; set homework (subject and section chips, calendar date and time, online submission, late work, marks); detail with per-section submissions; review a student's work with image preview, give marks and feedback, or return it; notebook check. Home shows work to check and homework due this week.

### Checked in a real browser
Website as teacher: checked a seeded submission with marks and feedback, set new homework for 6 A and 6 B with a PDF attachment, saved a notebook check, read both reports, added study material. Website as admin: sees homework from every class. Mobile web build: student attached a photo, wrote an answer and submitted; parent saw checked work with marks; teacher opened the submission from the homework tab, gave 9/10 with feedback, and opened the set-homework form.

### Tests (84 passing)
New: teachers limited to their subjects and sections; due time in the future; office must name the teacher; students can't create; attachment type checking; visibility by section and per child; new-homework notice queued; submit needs an answer or file; parent can submit for their child; answer files open for parent and teacher; return needs feedback; resubmission counts attempts; marks within the maximum; no changes after evaluation; students can't submit for others; late work marked late or refused; overdue filter; notebook check (done / not done, refuses online evaluation); edit and delete protect submitted work; dashboards and reports with scope; study material rules (own subject, file or https link, removal rights).

## 4g. Phase 8 as built: examinations, marks and report cards

### Rules
* **Exams** belong to the current session: name, type (Periodic Test, Unit Test, Half Yearly, Pre-Board, Annual and others), dates, weightage towards the session result, grading scale (school default if not chosen), whether to show rank, and principal's remarks.
* **Date sheet:** one paper per class and subject (maximum theory and practical marks, passing marks, date and time). Papers must fall within the exam dates and on school days; a class can't have two papers at the same time. "Add whole class" creates one paper per subject, one per school day. Papers can't change once marks for them are submitted, and nothing changes after publishing.
* **Marks entry** is per paper and section, by the teacher of that subject in that section (or the office). Each student: theory, practical, absent or exempt, and a remark. Marks must be within the maximum. Workflow: **Draft → Submitted → Approved**; an approver (`results.approve`) can approve or return a sheet with a reason (the teacher gets a notice). A submitted or approved sheet is read-only for the teacher.
* **Results:** absent counts as 0 and fails that subject; exempt subjects are left out of totals; a subject is passed when its total reaches the passing marks; the student passes when every subject is passed. Ranks are competition ranks ("1, 2, 2, 4") within the class and section. The percentage becomes a grade only through `GradeCalculator`. All of this is in `ResultMath` (pure) and runs on the server only.
* **Publishing** needs every sheet of every section approved (the exam page lists what is blocking). It stores a report card per student (totals, grade, ranks, failed subjects, attendance up to the exam's last day) and sends a "results published" notice to students and parents. **Unpublishing** needs a reason, is written to the audit log, and hides the results again so marks can be corrected.
* **Class-teacher remarks** are entered per student for their section; principal remarks are on the exam.
* **Who sees what:** students and parents see only published results for their own child; teachers see sheets for papers they teach and results for their sections; class teachers and approvers can preview a report card before publishing; the office sees everything. Session result on the app: the weighted average of published exams by their weightage.

### Report card PDF
Generated on the server with QuestPDF (A4): school header and logo, student details, subject table (theory, practical, total, grade, class highest), totals, percentage, grade, rank (if the exam shows rank), result, attendance, remarks, the grade scale and signature lines. **Licence:** QuestPDF Community Licence v3.0 (effective 6 July 2026) is free for businesses under USD 1M annual gross revenue, individuals and qualifying academic institutions; publicly traded companies and public-sector bodies (other than academic institutions) are not eligible at any revenue. The licence applies to whoever runs the software (the SaaS operator, or a school or group self-hosting it). Check eligibility against questpdf.com/license before going live; if a paid licence is needed, set `QuestPDF:License` to `Professional` or `Enterprise` in configuration (no code change).

### API (`/api/v1/exams`)
| Area | Endpoints |
|---|---|
| Exams | `GET /`, `GET types`, `GET/POST/PUT/DELETE {id}`, `POST {id}/publish`, `POST {id}/unpublish` |
| Date sheet | `POST {id}/papers`, `POST {id}/papers/class`, `PUT/DELETE papers/{paperId}` |
| Marks | `GET sheets`, `GET/PUT papers/{paperId}/sections/{sectionId}`, `POST …/submit`, `POST …/approve`, `POST …/return` |
| Remarks | `GET/PUT {id}/sections/{sectionId}/remarks` |
| Results | `GET {id}/classes/{classId}/results` (+ `/export` Excel), `GET {id}/classes/{classId}/analysis`, `GET {id}/report-cards/{studentId}` (+ `/pdf`), `GET student?studentId` |

### Schema (migration `Phase8_Exams`)
New `marks_sheets` (status, submitted/approved by and at, return reason; one per paper and section). `examinations` gains `published_by`, `show_rank` (default true), `principal_remarks`; `student_marks` gains `is_exempt` and records the user who entered marks; `report_cards` gains section, section rank, passed, failed subjects, present and working days. Unique paper per exam, class and subject.

### Website
Examinations list and create; exam page with date sheet (add paper or whole class), sheet progress per section, publish blockers, publish and unpublish, principal and class-teacher remarks; marks sheets list and marks grid (save, submit, approve, return); result sheet with Excel export and analysis (pass rate, subject averages, highest, toppers); report card with PDF download.

### Mobile
* Students and parents: Academics tab shows the date sheet, published results (percentage, grade, rank, pass) and the session result so far; report card detail with PDF download (downloaded with the session token, shared on a phone, a blob on web). Home shows the next papers and the latest result.
* Teachers: marks entry from the home card: list of sheets by exam with status and progress, and a sheet editor (theory/practical, absent, exempt, checks against the maximum, save draft, submit for approval).

### Checked in a real browser
Website: teacher submitted a sheet; principal approved, published, opened the result sheet, analysis and report card, and downloaded the PDF (checked visually); admin created an exam and added a class date sheet. Mobile web build: student saw next papers and latest result on home, the date sheet and results on Academics, opened the report card and downloaded the PDF; parent saw their child's results; teacher opened a sheet, an out-of-range mark blocked saving, and a valid mark saved.

### Tests (92 passing)
New: result maths (pass/fail per subject, absent and exempt, competition ranks, grade); exam setup rules (dates, school days, clashes, locks); the full workflow (enter, submit, return, approve, publish blocked until all approved, publish, unpublish with audit); report card visibility (unpublished hidden from students and parents, a parent can't see another child) and PDF; result sheet and analysis; class-teacher remarks and teacher scope.

## 4h. Phase 9 as built: fees, accounting, payroll and leaver settlement

Online payments (Razorpay, Cashfree), gateway refunds and settlement reconciliation are in section 4i; everything below is the
counter, the office and the books they write to. Section 6 is the design these follow.

### Setup (`fees.configure`)
* **Fee heads** (tuition, annual charges, transport…): optional heads (each student opts in) and refundable heads (security deposit, offered back when a student leaves). `PREV_DUES` is reserved for carry-forward.
* **Late-fee rules**: fixed once, % of the installment, or ₹ per day after grace days, with a maximum (required for per-day). A late fee is charged **once per student and installment, on the installment total** (not per head); grace comes from the installment if set, else the rule. It stops growing once the fee itself is paid and is never waived silently.
* **Concession templates** (sibling 10% on tuition, merit scholarship, staff ward…). **Settings**: receipt prefix, whether a TC needs fee clearance (default on), automatic nightly late fees (default on).
* **Fee structures** per session × class (or one section): heads with amount and frequency, and up to 12 installments (due date, share %, grace days, late-fee rule). Monthly/quarterly/half-yearly heads are spread over installments by share (whole rupees; the last installment takes the remainder); annual and one-time heads are charged whole in the first installment. Copy a structure to other classes or the next session (dates move by whole years). Installments with dues can't be removed; a structure with dues can be switched off but not deleted.
* **Generate dues** puts every current student of the class on the structure that applies to them (their section's own, else the class's) and creates or updates their demands. It is repeatable: only differences are written, each difference is posted to the ledger, and a demand is never revised below what has been paid on it (reported as "left as paid"). Dropped heads cancel untouched demands.

### Student account
* Dues by installment (fee, concession, late fee, paid, balance, status, overdue), payments with receipts, concessions, optional heads, refunds, and the **ledger** (append-only; the balance always equals the open dues, checked by tests).
* **Concessions** (`fees.concession`): % of matching dues, or a fixed amount for the session spread over matching dues in proportion; never below zero; withdrawing recalculates. **Waive** part or all of a due (late fee first), recorded as an immutable `FeeAdjustment`. **Late-fee exemption** for one due or all of a student's dues. **One-off charges** (lost ID card, tour) and their cancellation while unpaid.
* **Carry-forward** (`fees.configure`): unpaid balances of one session become a "Previous dues" demand in the next for each student enrolled there; old demands are marked carried forward (credit in the old session, opening-balance debit in the new). Repeatable.

### Counter (`fees.collect`)
* A cashier opens a **counter** for the day with the cash in the drawer; every counter payment belongs to it. Closing records the cash counted and the difference; someone else (finance reports / fees configure) verifies it.
* **Collect**: amount, mode (cash, UPI, cheque with bank, bank transfer, card) and reference. Late fees are brought up to date first; the amount is allocated oldest due first (fee-head order within a date) unless dues are chosen, and can't exceed what is due (no advance credit at the counter). Payment, allocations, ledger credit and receipt are one transaction; demands and the receipt counter use row versions, so concurrent cashiers retry instead of double-allocating. The client sends an idempotency key: a double submit returns the first receipt.
* **Receipts**: gap-free numbers per session (`RCT/2026-27/00001`), a frozen snapshot (lines, amount in words with Indian grouping, balance after) so reprints match exactly, A5 PDF; counter reprints are counted and marked "Duplicate".
* **Cancel a receipt** (`receipts.cancel`, reason required): the payment stays; a reversal payment with negative allocations reopens the dues, the ledger is debited and `fee_audit_logs` records who and why. Not allowed once a refund exists or when the dues have since been carried forward.

### Refunds and leaving
* **Refunds**: requested (`fees.refund.request`, up to what is left on the payment) → approved by someone with `fees.refund.approve` **other than the requester** → paid out (cash from the open counter, or cheque/bank with a reference). Paying out posts a negative payment that takes the money off the latest dues it paid (they become due again, or are cancelled for leavers and deposits), debits the ledger and marks the payment refunded / partly refunded.
* **Leaving settlement**: for a leaving date it shows dues up to that date, unpaid dues after it (cancelled on saving), and refundable money (paid towards later dues, and refundable heads). Saving can also waive the dues and request the refunds (which still need approval). With fee clearance on, **issuing a TC is refused while dues up to the leaving date are unpaid**.

### Reports (`finance.reports` or `fees.configure`)
Collection by date range (by mode, fee head, day, cashier; cancellations and refunds as negative rows), overdue fees (class filter, minimum days, parent contact, select and **send reminders** to the parent and student apps), class-wise summary (fees, concessions, late fees, collected, outstanding, overdue, collected %) and by fee head, concessions; all with Excel. Fee dashboard: today, month, session, overdue, students overdue, refunds waiting, open counters, last 7 days, latest receipts.

### Payroll (`salary.manage`)
* **Salary structures** per employee with history by month: basic plus earnings and deductions, each fixed or % of basic. A month already finalized can't get a new or edited structure; revise from a later month.
* **Monthly payroll**: a live preview, then **Finalize** (from the month's last day) writes one immutable `EmployeeSalary` per employee with the breakdown, days and names frozen. Pay is for days worked: (days employed in the month − loss of pay) ÷ days in the month, where loss of pay is approved unpaid leave plus days marked absent, on working days; joining and relieving dates pro-rate. % deductions (e.g. PF) apply to the basic earned; fixed ones (e.g. professional tax) in full when any day is payable. One-off adjustments (bonus, recovery) per month.
* **Correct** a finalized salary: the original is reversed with a negative row (kept), a fresh one is calculated from current data, and the reason is in the audit log. **Mark paid** with date and bank reference; the month becomes Paid when every salary is. Salary register in Excel; payslip PDF.
* Employees see **their own payslips** only (website "My payslips"; teacher app Profile → My payslips).

### Who sees fees
The fee office (collect, configure, concession, refund approval or finance reports) sees every student. Parents see their children's fees and receipts; students their own (`fees.read` now granted to the Student role by default; the migration adds it to existing schools). Teachers never see fees.

### Jobs
`LateFeeJob` checks hourly and runs once per school-local day for schools with automatic late fees, posting only differences. Off in tests (`Jobs:Enabled=false`).

### API (`/api/v1`)
| Area | Endpoints |
|---|---|
| Setup | `GET/PUT fees/settings`; CRUD `fees/heads`, `fees/late-fee-rules`, `fees/discounts`, `fees/structures`; `POST fees/structures/{id}/active?value=`, `/copy`, `/generate` |
| Accounts | `GET fees/students/{id}` (+ `/ledger`), `POST …/late-fees/refresh`, `PUT …/optional-heads`, `POST …/concessions`, `POST fees/concessions/{id}/withdraw`, `POST …/charges`, `POST fees/demands/{id}/cancel`, `POST fees/demands/{id}/waive`, `POST/DELETE …/late-fee-exemption?demandId=`, `POST fees/carry-forward` |
| Counter | `GET fees/shifts/current`, `POST fees/shifts`, `POST fees/shifts/{id}/close`, `POST fees/shifts/{id}/verify`, `GET fees/shifts`, `POST fees/students/{id}/payments` |
| Receipts | `GET fees/receipts`, `GET fees/receipts/{id}` (+ `/pdf?duplicate=`), `POST fees/receipts/{id}/cancel` |
| Refunds & leaving | `GET/POST fees/refunds`, `POST fees/refunds/{id}/approve`, `/reject`, `/complete`; `GET/POST fees/students/{id}/settlement` |
| Reports | `GET fees/dashboard`; `GET fees/reports/collection`, `/defaulters`, `/summary`, `/concessions` (each + `/export`); `POST fees/reports/defaulters/remind` |
| Payroll | `GET payroll/employees`, `GET payroll/structures/{type}/{employeeId}`, `POST/PUT/DELETE payroll/structures`, `GET payroll/months/{y}/{m}` (+ `/export`), `POST …/adjustments`, `DELETE payroll/adjustments/{id}`, `POST …/finalize`, `POST …/pay`, `POST payroll/salaries/{id}/correct`, `GET payroll/salaries/{id}/payslip` (+ `/pdf`), `GET payroll/my-payslips` |

### Schema (migration `Phase9_Fees`)
New: `student_fee_settlements`, `employee_salary_structures`, `payroll_runs`, `payroll_adjustments`. `fee_demands` gains `description` and `carried_forward_to_demand_id` (status `CarriedForward`); `fee_payments` gains `remarks`; `fee_refunds` gains completion fields (mode, reference, completed by, refund payment, cancel dues, rejection reason); `employee_salaries` gains the payroll run, days, loss of pay, gross, breakdown (jsonb), reversal link and frozen employee details. Indexes for allocations by due, payments by student and counter, refunds by status; unique structure item per head, one active fee assignment per student and session, one salary structure per employee and month, one payroll run per month; check constraints on positive amounts.

### Demo data (Development)
Seven fee heads, a per-day late-fee rule (₹10 after 10 days, max ₹500), concession templates, a structure for every class with four quarterly installments, dues for all 113 students, transport for a third of them (from Phase 13 the transport dues come from each rider's stop fee), sibling/scholarship/staff-ward concessions, security deposits for the nursery. Quarters 1–3 collected at the counter on realistic dates (some late, with late fees), counters closed and verified (one with a ₹100 shortfall), a bounced cheque cancelled, today's counter open with a few receipts, a Class 10 leaver with a refund waiting for approval, and payroll finalized and paid April–November (Diwali bonus for staff in November, an allowance waiting in December). The history is written through the real services with a seeding-only clock.

### Checked in a real browser
Website as cashier: found Aarav, collected ₹2,000 by UPI, printed the receipt, saw the payment and ledger. As accountant: fee dashboard, overdue fees, class summary, collection report, structures (Class 6 editor), fee settings, counters, receipts, payroll for December (open) and November (paid), salaries, Aarav's leaving settlement. As principal: approved the leaver's refund. As teacher: own payslips only, no fees menu. Mobile web build: parent's home fee card and fee screen (installments, receipts PDF), student's fee card, teacher's payslips (PDF) from Profile.

### Tests (110 passing)
New unit tests: installment splits, concessions (percentage, fixed spread, caps), late-fee rules, oldest-first allocation, amounts in words, payroll pro-rating and deductions. Integration: setup rules and permissions; repeatable dues generation following structure and optional-head changes; late fee once per installment and exemption; counter collection (allocation, gap-free receipts, idempotency, overpayment and gateway modes refused, duplicate print, parent scope); receipt cancellation with reversal, audit log and immutable amounts; concessions, charges and waivers; refund needing a second person and reopening dues; leaving settlement and TC clearance; parent/student/teacher scope, reports, reminders and dashboard; counter close with variance and verification; carry-forward; payroll freezing, correction by reversal, payment and private payslips. Every money test checks that the ledger balance equals the open dues.

## 4i. Phase 10 as built: online payments (Razorpay & Cashfree)

Parents pay fees from the app. The server decides the amount, talks to the gateway, and turns a confirmed payment into the
same receipt, allocation and ledger entry as a counter payment (`ReceiptWriter` is shared). No gateway key or secret ever
reaches the app or the website.

### Gateway settings (`payments.gateway.manage`, admin)
* One configuration per gateway per school: key / app ID, secret, Razorpay webhook secret, test or live mode, switched on, used for new payments (one default).
* **Secrets are write-only**: encrypted at rest with ASP.NET Data Protection (purpose `SchoolERP.PaymentGatewaySecrets.v1`, keys persisted to `DataProtection:KeysPath` — a Docker volume in Compose; back it up, since losing it means re-entering secrets). The API returns only the last four characters. A blank secret on save keeps the stored one.
* Live Razorpay keys must start `rzp_live_`, test keys `rzp_test_`. **Test keys** checks the keys against the gateway and records the result. The settings page shows the per-school webhook URL: `{Payments:PublicBaseUrl}/api/v1/payments/webhooks/{razorpay|cashfree}/{SCHOOLCODE}`.

### Paying (parent app → hosted checkout)
1. `GET payments/options?studentId=` lists the open installments grouped as on the fee screen, with overdue ones ticked by default (else the next one), after bringing late fees up to today. It also says whether this user may pay: the payer needs `fees.pay_online` and a parent link to the student with **CanPayFees**.
2. `POST payments/orders` with the chosen demand IDs. The server checks they belong to the student and are open, works out the amount itself, rate-limits (10 attempts per student per hour), reuses an identical open order instead of creating another, and creates the gateway order (Razorpay `/v1/orders` in paise; Cashfree `/pg/orders`, API version 2025-01-01). It returns a **one-time checkout link** (`/pay/{token}`, 30 minutes; only the token's hash is stored).
3. The app opens the link in the system browser (`expo-web-browser` auth session). The hosted page, served by the API with a strict CSP and nonce, runs Razorpay Checkout or Cashfree's JS SDK. Card/UPI/bank details go straight to the gateway.
4. The payment is confirmed by whichever arrives first: the checkout callback (Razorpay signature HMAC-SHA256 of `order_id|payment_id` with the key secret, checked against the order ID stored on the server), the **webhook**, or the **status job**. The page then sends the parent back to the app (`schoolerp://payment`; return URLs are limited to `Payments:AppReturnPrefixes`), and the app asks `POST payments/transactions/{id}/check` for the result and shows the receipt.

### One settlement path
`SettleAsync` runs in one transaction with the payment row locked by its row version: payment (mode Razorpay/Cashfree, gateway payment ID as reference), allocation to the chosen demands that are **still open**, ledger credit, gap-free receipt labelled "Online · gateway", PAYMENT_RECEIVED notice to the parent. A unique index on `fee_payments.payment_transaction_id` makes a second receipt impossible even if verify, webhook and job race (tested).
* **Overpayment**: if the dues were paid at the counter while the parent was in checkout, the money is kept as an **advance** on the account and the transaction is flagged *needs review*. The office chooses: apply to the next dues (oldest first), refund (starts a normal two-person refund), or keep as advance. The ledger rule becomes: balance = open dues − unallocated advances.
* Failed or abandoned payments leave the dues untouched; the parent can start again.

### Webhooks
`POST /api/v1/payments/webhooks/{gateway}/{schoolCode}` (anonymous; raw body). Razorpay: `X-Razorpay-Signature` = hex HMAC-SHA256(body, webhook secret), event ID from `x-razorpay-event-id`. Cashfree: `x-webhook-signature` = base64 HMAC-SHA256(timestamp + body, secret key), deliveries older than 3 days refused. Every delivery is stored in `payment_gateway_events`; a bad signature returns 401 and is stored under a random `invalid:` ID (so it can't block the real event); a repeat of a processed event is acknowledged and ignored. Payment captured/failed and refund processed/failed events are handled.

### Refunds through the gateway
Refunds of online payments follow the same request → second-person approval flow, then **Send refund** calls the gateway's refund API (the form's mode is ignored; the refund goes back to the original method). Status is *Processing* until the gateway confirms by webhook or status check, then *Completed*. If the gateway reports *failed*, a reversal re-pays the dues the refund had reopened (and restores any advance) and the refund is marked *Failed*. `POST fees/refunds/{id}/check` asks the gateway on demand.

### Status job
`PaymentStatusJob` every 5 minutes: asks the gateway about payments started more than 3 minutes (and less than a day) ago that are still open, checks refunds still processing, and expires checkouts whose link has lapsed.

### Reconciliation (`finance.reports`)
Import the gateway's settlement/payment report (CSV or XLSX). Columns are recognised by common header names (payment ID / entity_id / cf_payment_id, amount, fee, tax, settlement ID / UTR, settled date, type), optionally in paise. Each row becomes Matched (same payment, same amount), Mismatch, or Unmatched (not ours); re-importing updates rows in place and leaves rows marked **Resolved** alone. The page also lists successful payments older than 3 days that no report has settled yet, and the recent imports.

### Website
Fees → **Online payments** (today/month/pending/failed/review tiles, search and filters, check status, review advances), Fees → **Reconciliation** (import, rows, resolve, awaiting settlement), Settings → **Payment gateways**, online tiles on the fee overview, and gateway-aware refunds (Processing/Failed, check status).

### Mobile
The fee screen's "coming soon" card is replaced by **Pay online**: tick installments (server amounts, late fee included), pay, return to the app, see the result with the receipt PDF, and recent online payments. Hindi and English.

### Development simulator
The sandbox can't reach the gateways, so Development has a **gateway simulator** (`Payments:Simulator:Enabled`, never on in production config). Keys starting `sim_` route the real Razorpay/Cashfree adapters to an in-process HTTP handler that implements the orders, payments and refunds endpoints and signs checkout results and webhooks with the configured secrets. `sim_` keys are refused unless the simulator is on and the gateway is in test mode. The hosted page then shows "Pay" and "Simulate a failed payment" buttons instead of the gateway's widget.

### API (`/api/v1`)
| Area | Endpoints |
|---|---|
| Parent | `GET payments/options?studentId=`, `POST payments/orders`, `POST payments/verify`, `POST payments/transactions/{id}/check`, `GET payments/my?studentId=` |
| Office | `GET payments/transactions` (status, needsReview, from, to, search, paging), `POST payments/transactions/{id}/review`, `GET payments/summary`, `POST fees/refunds/{id}/check` |
| Settings | `GET payments/gateways`, `PUT payments/gateways/{gateway}`, `POST payments/gateways/{gateway}/test` |
| Reconciliation | `POST payments/reconciliation/import` (multipart), `GET payments/reconciliation`, `GET payments/reconciliation/summary`, `POST payments/reconciliation/{id}/resolve` |
| Gateway-facing | `POST payments/webhooks/{gateway}/{schoolCode}`; hosted page `GET /pay/{token}`, `GET /pay/{token}/status`, `POST /pay/{token}/verify`, `GET /pay/return/{txnId}` (Cashfree return) |

### Schema (migration `Phase10_OnlinePayments`)
New `reconciliation_imports`. `payment_transactions` gains merchant order reference (unique per school), gateway session ID, test mode, captured amount, fee payment and receipt links, how it was settled, review flag/note/by/at, checkout token hash (unique) and expiry, last checked. `payment_gateway_configs` gains secret hint and last test. `bank_reconciliations` gains entry type, gateway tax, import link and resolution; unique per gateway payment and entry type. `payment_gateway_events` unique per school, gateway and event ID; payload stored as text (exact bytes, for signature checks).

### Configuration
`Payments:PublicBaseUrl` (the API's public URL, used for checkout links and webhook URLs), `Payments:AppReturnPrefixes`, `Payments:Simulator:Enabled` (Development only), `DataProtection:KeysPath`. Compose mounts the `dpkeys` volume at `/data/keys` and sets `Payments__PublicBaseUrl` from `PUBLIC_API_URL`.

### Demo data (Development)
Razorpay configured with simulator keys and switched on; Cashfree configured but off. Diya's January quarter paid online in advance (verify, then the webhook arrives and is ignored); Aarav's January quarter paid at the counter while an online payment for it was in progress, so ₹10,050 is held as an advance waiting for review; a declined attempt; an abandoned checkout; and a settlement report with one matched row and one row that isn't ours.

### Checked in a real browser
Website as accountant: fee overview with online tiles, Online payments (filters, review dialog), Reconciliation (import dialog, resolve dialog, awaiting settlement). As admin: Payment gateways, Test keys. Mobile web build as parent: Pay online card with the overdue quarter ticked, hosted checkout (simulator), back in the app with "Payment received", receipt number and PDF, dues cleared.

### Tests (121 passing)
Signature algorithms against reference vectors; adapters rejecting tampered checkout signatures, tampered and replayed webhooks. Integration: amount from the server and who may pay (CanPayFees, other people's children, teachers); order reuse; verify with bad and good signatures giving exactly one receipt; webhook-first, duplicate webhook, and verify + webhook + status check racing; forged and misaddressed webhooks; failed payment; overpayment kept as advance, reviewed and applied; gateway refunds instant, pending → processed, pending → failed with dues restored, and duplicate refund webhooks; reconciliation matching, paise, resolve and re-import; secrets never returned and encrypted at rest; live-mode key rules; the hosted page's CSP, token and transaction binding. Every money test checks the ledger rule.

## 4j. Phase 11 as built: timetables, cover and the academic calendar

### Bell schedule (`timetable.manage`; everyone with `timetable.read` can see it)
* Stored in `school_settings` ("timetable"): an ordered list of rows, each a **period** or a **break** (assembly, recess, lunch) with start and end times. Periods are numbered 1..n in time order; breaks are skipped. At most 12 periods.
* **Short days** (e.g. Saturday) have their own shorter list; on those days only its periods run, at its times. Working days come from School timings.
* Rules used by the generator and the editor: most periods a teacher teaches in a day (default 7) and most periods of one subject in a day (default 2).
* Saving is refused if a timetable in use relies on a period that would disappear (on normal or short days). Saving also keeps period-wise attendance's *periods per day* equal to the number of periods.

### Section timetables
* `timetables` are **versions**. A section has at most one **draft** (a unique filtered index) and a chain of published versions, each in force from `effective_from` until the day before the next one (`effective_to`). States shown: draft, upcoming, in force, ended.
* **Starting a draft:** copy the timetable in force, copy another section (subjects kept; each subject gets this section's own teacher), start empty, or generate.
* **Editing (website):** click a period to choose the subject (class subjects with planned/needed counts), the teacher (only teachers assigned to that subject for the section) and an optional room. Saving checks that every day is a working day, every period runs that day (short days), every subject is taught in the class, and every teacher is assigned to the subject for the section.
* **Checks shown with the draft:**
  * Clashes with other sections' published timetables in force from the draft's date: the same teacher, or the same named room, in the same period.
  * Per-period warnings: no teacher, teacher no longer assigned, teacher over the daily limit.
  * The subjects panel shows planned against needed periods per week.
* **Publishing** (from today or later, inside the session, after the start of every version already published):
  * Refused while any clash exists.
  * The version in force ends the day before. Cover already arranged on or after that date for the old timetable is removed (the count is reported).
  * Students, parents and teachers see it straight away.
* **History:** every version stays and can be viewed and printed.

### Generator
`TimetableMath.Generate` (pure and unit-tested) fills drafts for one section, several, or the whole school.
* **Input:** each section's class subjects with periods per week and the teacher assigned to the section (first by name if several; none means the period is placed without a teacher and reported).
* **Rules:**
  * Teachers are never in two places at once, including the published timetables of sections not being generated.
  * A subject appears at most N times a day, spread over the week, and is not placed back-to-back where avoidable.
  * A teacher's daily limit is respected (periods taught elsewhere count).
  * Short days have fewer periods.
* **Method:** greedy, busiest teachers first, best of up to 40 seeded attempts (fewest periods left over). The same input always gives the same result.
* **Options:** keep periods already placed in the drafts. The result lists anything that didn't fit, and why.

### Viewing
* **Week views** on real dates: the version in force each day, holidays, weekends, short days, and the day's cover ("Cover: <teacher>" in the section; "Covering for …" in the substitute's week; struck through in the absent teacher's week).
* **Today** for the apps: periods with the current and next one marked (school-local time).
* **Who sees what:** office roles and teachers can look at any section's or teacher's timetable. Students and parents only their own (child's) section; others get 404. Changes need `timetable.manage`.
* **PDFs** (A4 landscape): a section's timetable and a teacher's timetable as in force on a date, with breaks and short-day note.

### Cover for absent teachers
* **The day's list:**
  * Teachers away are those with approved leave covering the date, or marked absent, on leave or half day in staff attendance.
  * Each is listed with every period they would have taught (from the timetables in force that day).
  * Teachers who are present can also be covered ("Cover a class for someone else").
* **Free teachers** for a period are active teachers who are not teaching then, not already covering then, and not away. A teacher whose own period is being covered is free. Ranking: teaches this section, teaches this subject, fewest periods that day, fewest covers this week.
* **Arranging cover** (today or later):
  * Rechecks that the substitute is free, and stores the section, period and subject with the cover.
  * Unique per period and date, and per substitute, date and period, so double-booking is impossible even with two people arranging at once.
  * Notifies the substitute in the app (SUBSTITUTION_ASSIGNED, English/Hindi). Changing or cancelling notifies whoever loses the class. Past cover is kept as a record.
* **Attendance:** in period-wise schools, a substitute may mark the period they cover (only that period). The section appears in their attendance list for the day, and the subject is the timetable's. For everyone, a period register now suggests the timetable's subject.

### Reports
* **Teacher load:** periods per week and per day, busiest day, sections, subjects, free periods, cover given and received this month; with Excel.
* **Subject coverage:** planned against needed per section and subject, with teachers; with Excel. The demo school has no gaps.

### Academic calendar
* `GET calendar/academic?from&to[&studentId]` adds to holidays and events:
  * The office's view gets **exam windows**.
  * With a student (the student, a parent's child, or a teacher's pupil) it gets **that class's exam papers** with times, and (with `fees.read`) **fee installments falling due** with what is left to pay.
* `GET calendar/academic/pdf`: the whole session, month by month (holidays, exams, events, working days), printable for the notice board.
* The website calendar shows exam windows and links the PDF. The apps' calendar shows papers and fee dates for the child.

### Website
Timetable menu (now live):
* **Sections:** status, planned/needed, generate.
* **Section page:** grid, draft editing, checks, publish, versions, print, and "Week with cover".
* **My timetable** (teachers), **Teachers** (load, each teacher's week, print), **Cover**, **Coverage** and **Bell schedule**.
* Settings → Holidays & calendar shows exams and has "Print session calendar".

### Mobile
* Students and parents: "Today's timetable" on Home (current and next period, cover shown), opening a week screen with day tabs, breaks and free periods.
* Teachers: "Today's classes" on Home (including classes they cover) and the same week screen for their own timetable.
* The calendar shows exam papers and fee due dates for the child. Hindi and English throughout.
* The "timetable coming soon" cards are gone.

### API (`/api/v1`)
| Area | Endpoints |
|---|---|
| Bell schedule | `GET/PUT timetable/settings` |
| Sections | `GET timetable/overview`, `GET timetable/sections/{id}?versionId=`, `POST/PUT/DELETE timetable/sections/{id}/draft`, `POST timetable/sections/{id}/publish`, `POST timetable/generate` |
| Views | `GET timetable/sections/{id}/week?date=` (+ `/pdf`), `GET timetable/students/{id}/week`, `GET timetable/teachers/{id}/week` (+ `/pdf`), `GET timetable/my/week` (+ `my/pdf`), `GET timetable/today?studentId=` |
| Cover | `GET timetable/substitutions?date=`, `GET …/free?periodId&date`, `GET …/teacher-periods?teacherId&date`, `POST timetable/substitutions`, `DELETE timetable/substitutions/{id}` |
| Reports | `GET timetable/reports/teacher-load` (+ `/export`), `GET timetable/reports/coverage` (+ `/export`) |
| Calendar | `GET calendar/academic?from&to&studentId=`, `GET calendar/academic/pdf?sessionId=` |

### Schema (migration `Phase11_Timetable`)
* `timetables` gains `is_published`, `published_at`, `published_by_user_id` and `notes`, with one draft per section (filtered unique index) and an index by section, state and start.
* `timetable_periods`: room length 40; teacher clash index is now (teacher, day, period).
* `substitute_assignments` gains `section_id`, `period_number` and `subject_id`, with three indexes:
  * unique per (period, date);
  * unique per (school, date, period, substitute);
  * a lookup index by (school, section, date).

### Demo data (Development)
* 37 subject teachers are added (45 in all) so every section's subjects have a teacher (about 30 periods a week each; pre-primary sections have one teacher each). They are added before payroll, so they have salaries too.
* The bell schedule has eight periods with recess and lunch; Saturday is a short day of five.
* Every section's timetable is generated (all 820 periods placed, no clashes) and published from 1 April.
* Class 9 A has a revised timetable from 16 November (two Monday periods swapped).
* A teacher was absent last week with every class covered. Another is on leave today: one class covered by the demo teacher, one by a colleague, three left to arrange.

### Checked in a real browser
* **Website as admin:** Sections overview; Class 6 A grid; started and discarded a draft; cell dialog; week with cover; Cover page and the free-teacher dialog; teacher load; coverage; bell schedule; calendar with exams.
* **Website as teacher:** My timetable with the cover highlighted.
* **Mobile web build:** the parent's Today's timetable and the week screen (breaks, free periods, short Saturday); the teacher's Today's classes with the class they cover.

### Tests (135 passing)
* **Unit:** period numbering, bell-schedule validation, teacher/room clash detection, and the generator (every period placed without clashes or crowding, deterministic, respects busy teachers, fixed cells and daily limits, reports what doesn't fit, spreads a subject over the week).
* **Integration:**
  * Bell-schedule validation and protection of periods in use.
  * The demo timetables (full coverage, no clashes, daily limits, Class 9 A history).
  * Draft rules: assigned teachers only, short Saturday, clash shown and blocking publish, publish creating a new version and ending the old one, no past or duplicate start dates.
  * Generating one section around everyone else.
  * Visibility for parents, students and teachers.
  * Cover: who is away, free-teacher rules and ranking, assign, double-booking refused, past refused, week views, notification, cancel.
  * A substitute marking only the period they cover in a period-wise school.
  * Academic calendar with exams, papers and fee dates, and its PDF.
* Earlier tests were updated for the larger demo staff.

## 4k. Phase 12 as built: communication and notifications

### Channels and providers
* Every notice lands in the user's **in-app inbox** (`notifications`) and is delivered by the channels its **category rule** allows (`school_settings` "notifications"): attendance, fees, homework, exams, notices, messages, meetings, staff, other × app push / SMS / email / WhatsApp. Defaults: push for everything, SMS for attendance, email for fees and meetings.
* **Push** goes through the **Expo push service** (Firebase on Android, APNs on iPhone). The app registers Expo push tokens; an optional `Notifications__Push__ExpoAccessToken` secures sending. Tokens from old app builds are skipped with "the app needs an update".
* **SMS**: MSG91 (Flow API with a DLT-registered template and one variable; OTP API for login codes). **Email**: any SMTP server. **WhatsApp**: Meta Cloud API with an approved template (title, message). Each school sets its own provider in Settings → Notifications (`messaging_channel_configs`, one row per channel); the key/password/token is **encrypted with Data Protection and write-only** (only the last four characters are shown). A test send records the result.
* **Development simulator** (`Notifications:Simulator:Enabled`, never in production): sender IDs starting `sim_` and SMTP host `simulator` route to an in-process MSG91 / Meta / Expo stand-in; email goes to `storage/outbox/*.eml`. Numbers ending `0000` are rejected; push tokens containing `Invalid`/`Gone` fail at send/receipt.

### Queue and dispatcher
* `NotificationQueue.AddAsync` writes the notification and one `notification_logs` row per channel (destination = `91XXXXXXXXXX`, email or "user-devices"). The same notice (type + data) is never queued twice for a user.
* **Quiet hours** (default 21:00–07:00, school time zone) hold push, SMS and WhatsApp until they end; email is not held; urgent notices ignore quiet hours.
* `NotificationDispatchJob` runs every 15 s: publishes scheduled notices that are due, then sends school by school. Rows are **leased** with a conditional update so several servers never send twice. Failures retry after 1 min, 5 min, 30 min and 2 h, then are Failed; permanent provider errors fail at once. A channel switched off, a missing phone, or the **daily SMS limit** (counted in school time) marks a row Skipped with the reason.
* Push sends one batch per run; tickets are checked 15 minutes later (receipts → Delivered/Failed). Tokens the push service reports as unregistered are deleted.
* **OTP**: `ChannelOtpSender` sends login codes through the school's SMS (or email) provider.

### Notices and circulars (`announcements.manage` anywhere; teachers with `communication.send` to their own sections)
* Audience: whole school, classes, sections or staff roles, and groups (parents / students / staff). Teachers: their sections, parents and students only, no extra channels.
* Draft → publish now or **schedule** (up to 60 days). Up to 3 attachments (PDF, image, Office; private files readable only by recipients and authors). Optional circular flag, **acknowledgement**, urgency, extra SMS/email/WhatsApp, hide-after date.
* Publishing resolves recipients into `announcement_recipients` (one row per login, with the student and section for reports). Recipients open (read) and acknowledge in the app or website; the author sees read / acknowledged totals, by section, per person (Excel), and delivery counts per channel. **Remind** sends again to those who haven't acknowledged (once per 12 h). **Withdraw** hides it and cancels deliveries still waiting.

### Messages (`message_threads`, `messages`)
* One conversation per topic between a parent and a member of staff (General, Request or Complaint), optionally about a child. Parents can write to their children's class and subject teachers and the principal; teachers to parents of their sections; the office searches any parent. Students can read notices but don't message.
* Photos and PDFs can be attached. Unread counts per side; a MESSAGE_NEW notice only for the first unread message, so a burst doesn't flood the phone. Staff mark conversations resolved (a new message reopens).

### Parent-teacher meetings
* A parent asks one of the child's teachers, or a teacher invites a parent of a student they teach. The other side confirms, proposes another time (then it waits for the first side), or declines; either can cancel an open meeting with a reason. The teacher can't be double-booked. After the time, the teacher records notes, which the parent sees. Every step notifies the other side.

### Website and apps
* Website: Communication → Notices (sent / for me, compose, schedule, stats), Messages, Meetings, Delivery log (today per channel, SMS against the limit, filters, retry); Settings → Notifications (rules matrix, quiet hours, SMS limit and signature, providers with test send); a bell with unread notifications in the top bar; a parent's page shows their notices with delivery status, conversations and meetings.
* Apps (student, parent, teacher): bell with unread count on every tab, inbox, notices with acknowledge and attachments, conversations with photo/PDF, new message, meetings with request/confirm/propose/decline/notes, a "School updates" card on home. Tapping a push notification opens the right screen. English and Hindi.

### Demo data
SMS and email on the simulator, WhatsApp set up but off; phones for the demo parent, teacher and student; a winter-break circular needing acknowledgement (with PDF, also by SMS), a sports-day notice, a teacher's Class 6 A notice, one scheduled for tomorrow, a draft; two conversations (one resolved complaint); a meeting request and last week's meeting with notes. Everything is delivered through the real dispatcher.

### Tests
* **Unit:** category mapping, quiet hours across midnight, back-off, SMS text, mobile normalisation, Expo token detection.
* **Integration:** write-only encrypted secrets, provider validation and test sends; routing by category plus extra channels, quiet hours, urgency, dedupe; dispatch on every channel with retry, receipts, dead-token pruning, the daily SMS limit and old-app tokens; OTP by SMS and email; teacher notice limits, read/acknowledge, stats, Excel, remind throttle, withdraw; scheduled publish, attachment access; messaging contacts, unread counts, files, resolve; meetings request → propose → confirm → clash → notes → cancel; delivery log, retry and parent history; inbox counts.

## 4l. Phase 13 as built: library and transport

### Library (`library.manage` runs the desk; `library.read` browses; everyone sees their own loans)
* **Catalogue:** titles (`library_books`) with physical copies (`library_book_copies`), each with an accession number that is also its barcode (next number from a configurable prefix, or typed). ISBN-10/13 check digits are validated. Copies can be damaged, lost or withdrawn; title counts are kept in step with the copies (a database check keeps available ≤ total). Reference-only titles are never issued. Excel import (template provided; a matching ISBN or title + author adds copies) and export.
* **Borrowers:** students and staff (teachers or other staff), with or without an app login. Limits per kind (default 2 books for students, 5 for staff), loan days (14 / 30); due dates skip Sundays and school holidays. New loans are refused when at the limit or, optionally, while a book is overdue. A database index allows only one open loan per copy.
* **Returns and fines:** the desk scans the accession number, sees days late and the fine, and records the return, a lost book (replacement price + late fine) or damage. Late fine = per day × days late after grace days, capped per book. A student's fine can go on their **fee account** (a one-off due under a `LIBRARY_FINE` head through the same ledger and audit as the fee office, paid at the counter or online), be paid at the library (receipt note), collected later, or waived (reason required). Waiving a fine already on the fee account cancels that due while it is unpaid.
* **Renewals:** from the desk or by the borrower (a parent for their child) in the app, if not overdue, under the renewal limit, and nobody is waiting.
* **Reservations** (`library_reservations`): when no copy is free a borrower (or parent) reserves; a returned copy is kept aside for the first person waiting (status On hold, kept for N days) and they are told in the app. Nobody else can borrow a held copy; an uncollected hold passes to the next person.
* **Reminders:** a daily run (once per school day after 7 am) sends due-tomorrow reminders and overdue notices on days 1, 3 and 7 then weekly (to the student and parents), marks loans overdue, and releases expired holds. The desk can also send overdue reminders on demand.
* **Clearance:** with "transfer certificate needs library clearance" on (default), a TC is refused while books are out or library fines are unpaid.
* **Reports:** desk summary (on loan, overdue, today's issues/returns, waiting, fines due/collected, most borrowed), loans (on loan / overdue / returned / all, search, Excel), fines, reservations.

### Transport (`transport.manage` runs it; office staff with student access see routes and riders; students and parents see their own)
* **Fleet:** vehicles with type, seats and dates for fitness, insurance, pollution (PUC) and permit; drivers with licence expiry, police verification and an attendant. Documents missing, expired or due within the warning period (default 30 days) are listed, and transport managers are notified 30, 7 and 1 day before expiry and weekly after.
* **Routes and stops:** each route has a vehicle and driver; stops in order with pickup and drop times, map coordinates and a **monthly fee**. A vehicle is never filled beyond its seats: the larger of morning and afternoon riders is checked on every start date, also when changing a route's vehicle or a vehicle's seats.
* **Riders** (`student_transport_mappings`): a student uses a stop both ways, morning only or afternoon only, from a date (to a date). Moving to another stop closes the current assignment the day before; history is kept. Leaving school ends transport on the leaving date.
* **Fees:** by default transport is charged **by stop**: the transport head's dues are the stop fee for each month the student uses transport on its 15th (joining by the 15th pays that month), skipping chosen months (e.g. June), allotted to the installment due on or before each month. Adding a rider switches the transport head on; stop, date or fee changes recalculate dues through the normal fee engine (paid demands are never altered); removing transport before it starts switches the head off. A school can instead charge the flat amount in the class fee structure. Students who pay the transport fee without a stop (or the reverse) are flagged.
* **GPS:** a tracker posts points to `POST /api/v1/transport/gps` with its device ID and a key (shown once, stored as SHA-256, compared in constant time), rate-limited per device. Points are kept for a few days (default 7). The website shows each route drawn from its stop coordinates with the bus and its last half hour (no map tiles are loaded); parents see whether the bus is live, the nearest stop, distance and a rough ETA to their stop. When a moving bus comes within the alert radius (default 800 m) of a stop, the families of students who ride that run (pickup before noon, drop after) get one "bus is nearly here" alert per run. A development-only simulator drives a route's vehicle along its stops through the same code.
* **Route sheet** PDF for the driver and attendant (stops in order, students at each with a parent's mobile and a tick column), riders Excel.

### Website and apps
* Website: Library (desk with issue/return, catalogue, book with copies, loans, fines, reservations; teachers see their own books), Transport (routes with load and alerts, route page with map, stops editor, riders and sheet, students on transport with add/move/end, vehicles and drivers with GPS keys); Settings → Library and → Transport; library and transport rows in Settings → Notifications.
* Apps: "School bus" card on student and parent home (stop, times, live status) and a transport screen (crew with call buttons, all stops with the bus position, open in maps; refreshes every 15 s); a library card and screen (books out with renew, reservations, fines, search with reserve, history) for students, parents and teachers. English and Hindi.

### Demo data
About forty titles in English, Hindi and Punjabi (reference books included) with ~110 copies; a term of loans through the real desk (on time, late with fines paid, on the fee account and waived, one lost); books out now (Aarav's due soon, Diya's overdue); two people waiting for "India After Gandhi"; "Treasure Island" held for Diya; teachers' loans. Three routes around Zirakpur with real-looking stops and coordinates, four vehicles (insurance due soon, PUC lapsed), three drivers (a licence expiring, one police verification pending), June not charged, ~40 riders (Aarav and Diya at Green Enclave on Route 3), one family moving stop in November and one leaving transport after December. Demo trackers DEMO-GPS-0001/0002 use the keys `demo-key-DEMO-GPS-0001` / `…0002` (development data only).

### Tests
* **Unit:** due dates over closed days, late days and grace, fine caps, lost and damage charges, accession numbering, ISBN check digits; transport months by the 15th rule, skipped months, stop changes, installment allotment, distances, ETAs, nearest stop, registration normalising, device keys, simulated path.
* **Integration:** catalogue copies, statuses, search by accession, Excel import/export, delete rules; issue limits, reference books, overdue block, late fine to the fee account (balance checked), lost book, staff loans, settle/waive; parent renewals and limits, holds kept for the right person, expiry to the next person; self-service views, reports, reminders and the daily run; TC refused with books out. Fleet documents, GPS keys write-only; GPS needs the device key, live position, approach alert once per run, simulator; stop-fee dues from a chosen month, capacity, moves, fee changes, ending removes the head, validation; parent transport card, office reports, PDF, Excel, document notices once; leaving ends transport.

## 4m. Phase 14 as built: online admission

### Public admission portal (no login)
* Each school has a portal on the website at `/apply/{schoolCode}`: school header (logo, contact), the session admissions are for, opening/closing dates, application fee, the classes open with their age rule and seats left ("full: waitlist only"), the document list and the school's instructions in English and Hindi, plus a "request a call back" enquiry form. The whole portal switches between English and Hindi.
* **Apply:** class tiles, then the form (child, up to three parents/guardians with one main contact whose 10-digit mobile is required, address, previous school, message language) and a declaration. The child's age on the school's age date is shown as they type. The server checks again: portal open and within its dates, class open, age rule, no duplicate (same child, date of birth and mobile in the session), honeypot field. The family gets an **application number** (`APP/2027/0042`, prefix configurable, per session) and a **tracking code** (`XXXXX-XXXXX`, about 50 bits, no look-alike characters), shown once and sent by SMS/email in their chosen language. Only the code's SHA-256 is stored; the office never sees it (it is masked in the message log).
* **Track** (`/apply/{school}/track`): application number + code, sent in the POST body (never the URL). Status with an explanation, waitlist position, interaction date, the school's message, admission number once enrolled; document checklist with upload/replace (PDF/image ≤ 5 MB, content-type checked from the bytes, one file per type, verified ones locked); timeline of the entries the school marks visible; online fee payment; withdraw. Wrong codes are counted per application and lock it after 10; "Lost the code?" sends a new code to the registered mobile only if number and mobile match (the answer is the same either way, at most 3 an hour). The code is kept in the tab's sessionStorage so the family comes back from the payment page signed in.
* **Plumbing:** the website forwards `/api/public/{school}/…` to `api/v1/public/admissions/{school}/…` (an allow-list of paths, no cookies or tokens, a custom header on POSTs) and the visitor's address for per-IP rate limits (`public-read` 60/min, `public-write` 20/min). The API resolves the school by code and runs in that school's context.

### Application fee
* Online through the school's own Razorpay/Cashfree keys (Phase 10): the same hosted checkout page (now shared) at `/apply-pay/{one-time token}`; the amount comes from the application. Verify (Razorpay signature against the stored order), the gateway webhook (the existing endpoint, which now also finds application-fee orders) and the payments job all settle through one method that records a payment once; a second online payment after the fee was settled is recorded and flagged on the timeline for a refund. Receipts `AF-APP-2027-0042`. Cashfree returns to `/apply-pay/return/{id}` and then to the tracking page.
* At the desk: record a counter payment (cash/UPI/card/cheque/bank, reference) or waive the fee. With "offer a seat only after the fee is paid or waived" (default) approval and enrolment wait for it.
* Application fees are kept on the admission (`admission_fee_payments`), not in student fee accounts or bank reconciliation, since the applicant isn't a student yet.

### Admission desk (`admissions.manage`; enrolling also needs `students.manage`)
* **Overview:** portal link, applications, awaiting decision, offered/waitlisted/enrolled, fees collected and pending, seats by class (seats, applied, to review, offered, enrolled, waitlist, seats left), applications per day, enquiries and follow-ups due, sources; any session.
* **Applications:** status tabs, class, fee and search (name, number, mobile) filters, fee/document/age/sibling badges, Excel export. Walk-in applications at the desk (any class, age rule not enforced but shown, fee can be waived) and from an enquiry (prefilled; the enquiry becomes "Converted").
* **Application page:** the form, documents with *Checked* / *Ask again* (the reason goes to the family by SMS/email), upload on the family's behalf, age on the age date and any age problem, sibling (a current student whose parent has the same mobile), seats in the class, fee card, interaction scheduling (date/time and note, message to the family), edit (changes logged), timeline with office notes (optionally visible to the family), "send a new code".
* **Decisions:** start review → offer admission / waitlist / not accept (reason required) / withdraw; reopen. Allowed moves depend on the status. An offer is refused when the class's seats (offered + enrolled) are taken. Waitlist positions are numbered per class, renumbered when someone leaves the list and reorderable on the Waitlist page, where a seat can be offered to the next family. When an offered seat is freed (withdrawn, rejected or moved back), the desk is told who is next on the waitlist. Families get an SMS/email for each decision (switchable per decision and in settings).
* **Enrolment:** choose a section of the class in the admission session (capacity shown), admission date, optional roll and admission number. In one transaction the normal admission runs (admission number from the school's numbering, section capacity and roll checks, parents matched by mobile so a sibling's parent is reused; a parent without a mobile is listed to add later), the documents are copied to the student's record (same stored file, a new record under the student's access rules), the student is put on the class fee structure (section structure first) and dues are created. The family is sent the admission number.
* **Enquiries:** website, phone, walk-in, referral and event enquiries with follow-up date, dated notes (newest first), Contacted/Closed (reason) status, call list of due follow-ups, register an application, Excel export.
* **Settings → Admissions:** portal on/off, session (default: the next session, else the current one), opening/closing dates, age date (default the session's first day), number prefix, fee and its rules, per class open/seats/min/max age, the document list (required or optional), instructions in English and Hindi, family messages, document copy and fee assignment on enrolment.
* **Notices** (category `admissions`, in-app by default): new application, new enquiry, fee paid online, application withdrawn, seat freed.
* Admission documents can only be opened by the admission desk (`GET /files/{id}` returns 404 to anyone else).

### Data
`admission_applications` (key form fields copied to columns for search; form as JSONB; fee due, waiver, interaction, decision, sibling, tracking hash and failure count, row version), `admission_documents` (verified/rejected with note), `admission_enquiries` (follow-up date, notes, closed reason, link to the application), and new `admission_fee_payments` and `admission_activities` (timeline). New status `Withdrawn`.

### Mobile apps
Not changed: families applying aren't app users yet, and the portal works on phones. Once enrolled, parents get logins the usual way.

### Demo data
The 2027-28 session is set up by copying this year's sections and subjects. The portal is open (from 30 days ago for 75 days) for Nursery (20 seats, age 3), LKG (3 seats, age 4: all offered, two waitlisted), UKG (4, age 5), Class 1 (12, age 6), Class 6 (6), Class 9 (4) and Class 11 (10), fee ₹500 paid online or at the desk. About 25 applications over four weeks (online and walk-in, English and Hindi) with documents, offers, interactions, rejections, a withdrawal, a sibling of Aarav (same parent), a birth certificate sent back, two enrolled in 2027-28; a dozen enquiries in every state. **Try the portal:** `/apply/demo`, track **APP/2027/0001** with code **DEMOK-IDS27** (development data only).

### Tests
* **Unit:** mobile normalising, age in years (incl. 29 February), age rule bounds, application numbers, tracking code alphabet and normalising, seats left, portal window, allowed actions, form and settings validation.
* **Integration:** portal info, apply, track (case/dash-insensitive), messages never contain the code, duplicate/age/closed class/honeypot/declaration/unknown school; wrong-code lockout, resend with wrong and right mobile; uploads (type checks, replace), desk-only file access, online fee through the hosted page with verify and webhook settling once; fee before decision, counter payment, waiver rules, interaction, reasons, seat limits, waitlist order and renumbering, seat-free notice, reopen, filters, summary, Excel; enrolment with parents, documents and fee dues, permissions and section checks; enquiries from the portal, follow-up, conversion; settings and closing the portal (walk-ins still allowed).

## 4n. Phase 15 as built: reports and analytics

### Report engine
* Each report is a class implementing `IReport` (definition + `RunAsync`), registered automatically. The definition gives the key, category, title, description, its filters (session, class, section, exam, date range, month, year, number, choice) and the permissions it needs: a report is offered to users with **`reports.read`** and at least one of its module permissions (e.g. fee reports need `finance.reports`, salary reports `salary.manage`, exam reports `exams.read`).
* A run returns a typed table (columns: text, number, money, percent, date), a totals row (sums of the columns marked as totals, with weighted percentages where a sum would be wrong), key figures, an optional chart (bar, stacked bar or line over named columns), notes and the time generated. At most 5,000 rows are returned (a note says so).
* The same result downloads as **Excel** (with the filters, figures and notes on a second sheet) or **PDF** (school header, filters, figures, the table with totals, notes, page numbers; wide tables print landscape).
* **Saved reports:** a report's filters saved under a name, private or shared with colleagues who can run that report; the figures are always worked out again when opened. Owners (and school admins) delete them.
* Dates are the school's local dates (payments, messages and events are converted from UTC). Exam figures come from the result engine, so they always match the result sheets; unmarked students of an exam still being marked are left out.

### Reports (22, plus links to the 14 reports that stay in their modules)
| Category | Reports |
|---|---|
| Students | Class strength (capacity, boys/girls, seats free) · Admissions and leavers (period, reasons, TC) · Student directory (roll, DOB, blood group, parent contact) · Birthdays (students and staff by month) · Siblings (families with 2+ children) |
| Attendance | Attendance by section (average, absences, late, below threshold) · Attendance trend (students and staff by month) |
| Staff | Staff attendance (month, per person) · Staff directory (designation, qualification, years of service) |
| Examinations | Results by class (pass rate, average, distinctions, topper) · Subject analysis · Toppers (ties share a rank) · Progress across exams (one section) |
| Fees & finance | Fee collection by month (due, collected, still unpaid) · Collection by payment mode (day/month) · Fee heads (billed, concession, collected, outstanding, overdue) |
| Payroll | Salary register (month) · Salary cost by month (financial year) |
| Admissions | Admission funnel by class |
| Library & transport | Library use by class (loans, reading reach, overdue, fines) · Route strength (riders, seats used, monthly fee) |
| Communication | Message delivery (per category and channel: sent, failed, skipped) |

### Dashboard
`GET /api/v1/dashboard` (for `reports.read` or `school.manage`) builds the home page from live data, each section only with its module permission: students (strength by class, joined/left), attendance today (sections marked, absent) and the last 14 school days, staff in today, fees received today/this month, collection of dues so far and the last six months, the latest published exam's pass rate and average, admissions, library books out/overdue, students on transport. **Needs attention** lists sections not marked after the cut-off time, students below the attendance threshold, students with overdue fees, enquiries due for a call and vehicle papers due. Birthdays today. The website draws the charts in plain SVG (no chart library).

### Weekly summary
Every Monday after 8 am (school time) the dashboard's figures and alerts go to everyone with `reports.read` as a `REPORT_WEEKLY` notice in the new **reports** category (in the app and by email by default; changeable in Settings → Notifications). The figures are worked out as a school administrator sees them. One per week (a marker in settings).

### Website
* **Reports** in the menu: search, saved reports, categories with the catalogue reports and "in module" links. Each report page: filters, *Show report*, key figures, chart, sortable table with totals, notes, Excel, PDF and Save.
* Home page: the live dashboard replaces the configuration counts for office users; the setup checklist stays until done.
* Mobile apps are unchanged: they are for students, parents and teachers; principals use the website, which works on tablets and phones.

### Tests
* **Unit:** totals and overrides, row cap, percentages and Indian number formatting, argument parsing and range limits, ISO week markers.
* **Integration:** the catalogue per role (admin 22, accountant finance + students, librarian library + students, teacher refused); every report runs and every row has every column; strength = students on the roll, fee heads = paid on the dues, payment modes = payments recorded, exam results = the exam module's analysis; Excel and PDF; saved reports private/shared/visibility/deletion; dashboard sections per role; the weekly summary sent once per week.

## 4o. Phase 16 as built: security hardening and performance

The threat model, the checklist and how to report a problem are in [SECURITY.md](SECURITY.md). This section is the design.

### Row-level security in PostgreSQL (second wall behind the EF filters)
* Every table with a `school_id` column (102 tables, plus `schools` itself on `id`) has RLS **enabled and forced**, with one policy `tenant_isolation` for reads and writes:
  `app.bypass_rls = 'on' OR school_id = app.school_id` (tables whose `school_id` may be empty — users, audit logs, OTP codes, gateway events — also allow the platform rows with no school).
* The API logs in with its normal database user but every connection runs `SET ROLE erp_app` (a role with no `BYPASSRLS`, created at start-up) and sets `app.school_id` / `app.bypass_rls` from the request: a signed-in school user gets their school; sign-in, the public admission portal, platform super-admin work and cross-school jobs (no school in context) get the bypass. `TenantSessionInterceptor` does this on every connection open, so pooled connections never carry another request's school.
* Start-up applies the policy function `erp_apply_rls()` again after migrations, so new tables are covered automatically. Migrations themselves run without the role.
* Effect: a forgotten `Where`, an `IgnoreQueryFilters()` or raw SQL inside a school request still cannot see or change another school's rows; inserting or moving a row into another school fails with `42501`. Config `Database:RowLevelSecurity:Enabled` (on) and `:Role` (`erp_app`).

### Two-step verification and sessions
* **Authenticator app (TOTP, RFC 6238):** 160-bit secret, 6 digits, 30 s, ±1 step for clock drift; a code is accepted once (the last step is stored). Secrets are encrypted at rest with Data Protection (own key purpose); the QR code is drawn on the server (QRCoder) so no third-party service sees the secret.
* **Recovery codes:** 10 one-time codes (`abcde-12345`, no look-alike letters), stored as keyed hashes; regenerate needs a current code.
* **Sign-in:** password or OTP → if 2FA is on, a single-use challenge (5 min, 5 tries, kept hashed) → `POST /auth/2fa` with the code → tokens. Wrong codes count toward the normal lock-out and are logged as `bad_2fa_code`. The website keeps the challenge in an httpOnly cookie; the apps keep it in memory.
* **School policy** (Settings → Security, `school_settings.security`): the system roles that must use 2FA, and *sign out a device after N days unused* (1–30; each refresh issues a new token, so its age is the idle time). A user in a required role who hasn't set it up gets a token marked `mfa=setup`: every endpoint except `/auth/*` and `/account/*` answers 403 `two_factor_setup_required` until they do; the website shows the setup screen, the apps point to the website. A required user can't turn it off; an administrator can **reset** it (lost phone), which also signs them out everywhere. Platform super admins: `Auth:TwoFactor:RequireForSuperAdmin` (turn on in production).
* **Sessions:** each sign-in is a refresh-token family; the access token carries it as `sid`. *Account security* lists devices (name, IP, signed in, last active) and signs out one, or all others. The per-request check (cached 60 s) now covers the session list as well as the security stamp, so a signed-out device stops at its next request, not at token expiry. Administrators can sign a user out everywhere.
* **Audit views** (`audit.read`): *Security* page with sign-ins and lock-outs in the last 7 days, 2FA coverage, the sign-in history (filter by result, account, dates) and the audit trail (filter by record type, action, record id, dates; each change shown field by field, secrets masked).

### Headers, configuration and secrets
* API: `nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, Permissions-Policy, COOP, a closed CSP (`default-src 'none'; frame-ancestors 'none'`) unless a page sets its own (the payment checkout keeps its nonce CSP), `Cache-Control: no-store` by default, no `Server` header, HSTS outside development.
* Website (`next.config.ts`): CSP with `'self'` only (no third-party origins), `frame-ancestors 'none'`, HSTS in production, no `X-Powered-By`. Its own auth routes (`/api/auth/login`, `/2fa`, `/refresh`) require the same CSRF header as the proxy.
* **Production safety check:** in `Production` the API refuses to start with development or short keys, the same key for JWT and hashing, demo data, OTPs in logs, any simulator, the default database password, local/HTTP CORS origins or an HTTP public URL (`Security:AllowUnsafeConfiguration` overrides, for emergencies). Other non-development environments log the same findings as warnings.
* Dependencies: `dotnet list package --vulnerable` clean (patched `Microsoft.Bcl.Cryptography` pinned); `npm audit` clean for the website; the app's 8 moderate findings are build-time tools (see SECURITY.md).

### Performance
* **Redis** (when `ConnectionStrings:Redis` is set): the per-request session check and the office dashboard (60 s per school and permission set; `?fresh=true` skips it) are shared by all API instances. Without Redis both use in-process memory. A Redis outage never blocks a request: calls go straight to the database and are logged.
* **Compression:** Brotli/gzip (fastest level) for data responses; never for `/auth/*` (tokens next to user input invite BREACH-style guessing).
* **Indexes added:** audit trail by school and time, sign-in history by user and time, OTP/2FA challenges by hash and by user/purpose. Every foreign key is indexed (checked).
* **Measured** on the demo school (2 vCPU dev box, 10 concurrent clients, 200 requests each; see SECURITY.md for the table): cached dashboard ~1,400 req/s (p95 14 ms) against ~34 req/s uncached; student list of 50 ~110 req/s; reports, fee lists and the audit trail 145–380 req/s.

### Pen-test checks that run with the tests
* Every API endpoint declares who may call it; the anonymous surface is exactly sign-in, the admission portal, payment pages/webhooks, GPS devices and `/system/info`. **Fixed:** the academic calendar endpoints had no `[Authorize]` (nothing leaked — the tenant filters returned no rows — but they now require a school member).
* Without a token every protected endpoint answers 401; a student gets 403 from every endpoint needing a permission they lack (every route and method is swept).
* Another school's administrator gets nothing from 24 DEMO record URLs (students, parents, staff, users, roles, homework, exams, fee ledger, receipts and PDFs, files, attendance, admissions, notices, messages, library, transport, sessions, grading, delivery history) and can't change them.
* Forged tokens (edited claims, `alg: none`, another key) are refused; security headers are present; the production check refuses unsafe settings.

## 5. Database design

90 tables, generated by EF Core migrations (`backend/.../Persistence/Migrations`)
and exported to `database/schema.sql`. Conventions:

* `snake_case` table and column names; UUID v7 primary keys (time-ordered, index-friendly).
* `created_at`, `updated_at`, `created_by`, `updated_by` on every table, set automatically.
* All timestamps `timestamptz` in **UTC**; dates that are "school days" use `date` and are
  interpreted in the school's `time_zone` (default `Asia/Kolkata`).
* Money: `numeric(18,2)` plus `currency_code` (default `INR`) on every amount row.
* **No cascading deletes**: every FK is `ON DELETE RESTRICT`.
* Soft delete (`is_deleted`, `deleted_at`, `deleted_by`) on master data (students, classes, books…).
* JSON (`jsonb`) only for genuinely variable data: grade bands, receipt snapshots, webhook payloads,
  admission form data.

The spec's table list is implemented in full. Supporting tables added for features the spec
requires but did not list: `fee_payment_allocations`, `payment_gateway_configs`,
`receipt_sequences`, `late_fee_exemptions`, `otp_codes`, `login_histories`, `device_tokens`,
`substitute_assignments`, `learning_materials`, `behavioural_remarks`, `parent_teacher_meetings`.

### Teacher / Staff
Separate `teachers` and `staff` tables (as specified) share an abstract `Employee` base in code.
Employee attendance, leave and salary use `(employee_id, employee_type)`.

## 6. Fee & accounting design

### 6.1 Core model
```
FeeCategory (fee head) ─┐
FeeStructure (session × class [× section]) ── FeeStructureItem (head, amount, frequency)
                        └─ FeeInstallment (due date, grace, share %, late-fee rule)
StudentFeeAssignment (student → structure, optional heads)
        │  generate
        ▼
FeeDemand (student × head × installment): gross, discount, late fee, paid, status
        ▲ allocated by
FeePaymentAllocation ── FeePayment (money received) ── FeeReceipt (numbered, frozen snapshot)
                              │
StudentFeeLedger (append-only debit/credit journal: the source of truth for balance)
```

* **Demands and payments are separate** (rule 8.12). Outstanding = net demand − paid, always computed server-side.
* **Partial and multi-installment payments**: one `FeePayment` → many `FeePaymentAllocation`
  rows, allocated oldest-due-first unless the cashier picks specific demands.
* **Concessions** (sibling, scholarship, management, exemption) are applied when demands are generated
  and written to the ledger as credit entries.
* **Carry-forward**: previous-session outstanding becomes a `FeeDemand` with `is_carry_forward = true`.

### 6.2 Immutability (enforced in code and covered by tests)
* `FeePayment`, `FeePaymentAllocation`, `FeeReceipt`, `FeeAdjustment`, `StudentFeeLedger`,
  `EmployeeSalary` implement `IImmutableFinancialRecord`. Deletes are rejected, and so is any
  change to a decimal column. Corrections are **reversal entries** that point to the original.
* Receipt cancellation sets `is_cancelled` (allowed) with a reason, requires the `receipts.cancel`
  permission, posts a reversal payment and ledger entry, and writes a `fee_audit_logs` row.
* DB check constraints: no negative amounts, no overpaid demand, a ledger row can't be both debit and credit.

### 6.3 Online payment flow (Razorpay primary, Cashfree secondary)
```
Parent app            API                                   Gateway
   │ POST /payments/orders {demandIds}                          │
   │──────────────────────►│ recompute amount from DB (never trust client)
   │                       │ create PaymentTransaction(Initiated)
   │                       │ IPaymentGateway.CreateOrder ───────►│
   │◄── orderId, keyId ────│                                      │
   │ open checkout ─────────────────────────────────────────────►│
   │ POST /payments/verify {orderId, paymentId, signature}       │
   │──────────────────────►│ verify HMAC signature server-side   │
   │                       │ fetch payment status from gateway   │
   │                       │ ── SettlePayment (one DB txn) ──     │
   │                       │                     ◄── webhook ────│
   │                       │ verify webhook signature;            │
   │                       │ insert PaymentGatewayEvent (unique (gateway,event_id) = idempotent)
   │                       │ ── SettlePayment (same code path) ── │
```
**SettlePayment** runs in a single serializable transaction:
lock `PaymentTransaction` (row version) → if already Success, return the existing receipt (idempotent)
→ insert `FeePayment` (unique `payment_transaction_id` and `idempotency_key` block duplicates)
→ allocations → update demand `paid_amount` (optimistic concurrency) → ledger credit
→ next receipt number from `receipt_sequences` (row-locked, gap-free) → `FeeReceipt`
→ enqueue "payment successful" notification in an outbox. Commit.

Whichever of the verify call and the webhook arrives first wins. The second is a no-op.
If money is captured for demands that are already paid, the payment is still recorded
(as an advance credit on the ledger) and flagged for refund review. It is never dropped.

Gateway secrets: stored encrypted in `payment_gateway_configs` (ASP.NET Data Protection / KMS key),
never returned by any API, never in client bundles. Test mode by default.

### 6.4 Cashier
A `CashierCollection` shift opens with an opening float. Every offline payment links to the
shift, and closing compares the declared cash with the system total and records the variance.
Search is by name, admission number, or class + section (indexed).

### 6.5 Late fees
A nightly background job (school-local midnight) evaluates overdue demands against the
`LateFeeRule` (fixed / percentage / per-day, grace days, cap) and `late_fee_exemptions`, updates
`late_fee_amount`, and posts a ledger debit for the delta only, so re-runs are safe. (As built: once per student and
installment on the installment total, held on one demand of the installment; see §4h.)

### 6.6 Refunds
Requested → Approved (needs `fees.refund.approve`, never the requester) → Processing (gateway refund
API or offline) → Completed. Each step is audited. Refund amount ≤ refundable remainder of the payment.

### 6.7 Reconciliation
Gateway settlement reports are imported into `bank_reconciliations` and matched on
`gateway_payment_id`. Mismatches show on the accountant dashboard.

## 7. Cross-cutting

| Area | Approach |
|---|---|
| API | REST, `/api/v1/...`, RFC 7807 problem details, cursor or page pagination, `sort` & filter params |
| Validation | FluentValidation in Application; Zod on clients mirrors shape only |
| Errors | Domain rule violation → 422, concurrency conflict → 409 (already wired) |
| Logging | Structured logs (Serilog → console/JSON → central sink), correlation id per request |
| Background jobs | Hosted workers + Postgres outbox table; Redis distributed locks for singleton jobs |
| Caching | Redis (optional): session revocation state and the office dashboard (60 s); never balances or money (§4o) |
| Rate limiting | ASP.NET rate limiter: tight on login/OTP/payment endpoints |
| Files | Private object storage; access via short-lived signed URLs after an authorization check; type/size validation |
| Notifications | `NotificationQueue` → `notification_logs` (one row per channel) → leased dispatcher job (Expo push, MSG91 SMS, SMTP email, Meta WhatsApp) with retries, quiet hours and receipts (§4k) |
| i18n | Unicode throughout; UI strings in `en`/`hi` resource files; user `preferred_language`; templates per language |
| Privacy (DPDP Act 2023) | Data minimisation (no full Aadhaar stored), consent capture for parents, audit logs, export/delete-on-request workflow, verifiable parental consent for minors |
| AI (optional, later) | Behind feature flags; advisory only. Never writes grades, discipline or admission decisions |

## 8. Phase plan & status

| # | Phase | Status |
|---|---|---|
| 1 | Architecture, DB design, project setup | ✅ Done |
| 2 | Auth, multi-tenancy edge, users, roles, permissions | ✅ Done |
| 3 | School configuration & academic sessions (+ admin-web scaffold) | ✅ Done |
| 4 | Student, parent, teacher, staff management | ✅ Done |
| 5 | Mobile apps scaffold & role dashboards | ✅ Done |
| 6 | Attendance (+ employee attendance & leave) | ✅ Done |
| 7 | Homework & assignments | ✅ Done |
| 8 | Examinations & report cards | ✅ Done |
| 9 | Fee management & accounting (+ salaries, leaver settlement) | ✅ Done |
| 10 | Razorpay & Cashfree | ✅ Done |
| 11 | Timetable & academic calendar | ✅ Done |
| 12 | Communication & notifications | ✅ Done |
| 13 | Library & transport | ✅ Done |
| 14 | Online admission | ✅ Done |
| 15 | Reports & analytics | ✅ Done |
| 16 | Security hardening (RLS, pen-test fixes), performance | ✅ Done |
| 17 | Test completion & production deployment | ⏭ Next |

## 9. Assumptions & open questions

1. **The pasted specification ended mid-sentence** in section 29 ("If an external integration requires
   credentials…"). Assumed intent: build against sandbox/mock adapters and read real credentials from
   configuration, never hard-coded. Please confirm or send the rest.
2. Single currency (INR) in practice; currency columns exist for future use.
3. Receipt numbers are sequential per school per session, e.g. `RCPT/2026-27/000123`.
4. GST: **out of scope for now (confirmed)**. No tax lines on fee heads, demands or receipts. The optional `schools.gstin` field is kept only as school profile information, so GST can be added later without restructuring.
5. Hosting target (AWS / Azure / on-prem) and object-storage provider are still to be chosen. The code uses an abstraction.
6. Providers: MSG91 for SMS (DLT sender ID and templates must be registered by each school), any SMTP server for email, Meta WhatsApp Cloud API, Expo push service for app notifications. Other providers plug in behind `IChannelProvider`.
