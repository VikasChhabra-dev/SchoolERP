# SchoolERP mobile apps (Phases 5–13)

One Expo Router codebase for **students, parents and teachers**. It builds as a single combined app (sign in with any of these roles) or as three store apps. Stack: Expo SDK 58 · React Native 0.88 · TypeScript · NativeWind · TanStack Query · React Hook Form + Zod · expo-secure-store · expo-notifications (FCM/APNs).

The apps show only data from the API. Modules from later phases appear as clearly labelled "coming in Phase N" screens. They never show sample numbers.

## Run in development
```bash
cd mobile
cp .env.example .env         # set EXPO_PUBLIC_API_URL
npm install
npx expo start               # press a (Android), i (iOS) or w (web)
```
The API must be running (`backend/`, Development) and reachable from the phone:
* **Android emulator:** `http://10.0.2.2:5080`
* **iOS simulator / web:** `http://localhost:5080`
* **Real phone:** `http://<your-LAN-IP>:5080`. Start the API with `--urls http://0.0.0.0:5080`.

For the web preview, the API must allow the origin. `appsettings.Development.json` already allows `http://localhost:8081` and `:19006`.

Demo logins (school code `DEMO`, password `Demo@2026`):

| Role | Sign in with | Notes |
|---|---|---|
| Parent | `parent@demo-school.in` or mobile `9000000006` | Two children (Aarav, Class 6 A; Diya, Class 2 A) |
| Student | admission no. `2026/0028` or `student@demo-school.in` | Aarav |
| Teacher | `teacher@demo-school.in` or mobile `9000000005` | Maths in 6 A / 6 B, class teacher of 6 A |

OTP sign-in also works: in Development the code is printed in the API log.

> If `npx expo install` fails behind a proxy that blocks `api.expo.dev`, prefix it with `EXPO_OFFLINE=1`.

## What each role sees
* **Student:** home (today's attendance and percentage, class, roll number, class teacher, session progress, upcoming holidays and events), academics (subjects with teachers), ID card with signed QR, calendar, and profile.
* **Parent:** the same views per child, with a child switcher. Only children linked to the parent are returned by the API.
* **Teacher:** home (today's registers, leave requests waiting, sections taught, class-teacher section), my classes, section roster with search, pupil profile with a **Call parent** button, and calendar. The API limits the roster to the teacher's own sections in the current session.
* **Attendance (Phase 6):**
  * Students and parents: month calendar, month and session percentage, a warning below the school's threshold, leave requests (parents apply by picking dates and can cancel).
  * Teachers: mark today's registers (tap a pupil to cycle P → A → LT → HD → LV; period picker in period-wise schools; locked after the cut-off unless the office reopens), approve or reject their class's leave requests, check in and out (with location if the school limits check-in to the campus), see leave balance and apply for leave.
* **Homework (Phase 7):**
  * Students and parents: to do / overdue / submitted / checked lists, instructions and attachments, write an answer and attach photos (gallery or camera) or PDFs, submit and resubmit, see marks and the teacher's note. Study material on the Academics tab.
  * Teachers: set homework for their sections, see who has submitted, review work with image preview, give marks and feedback or return it, and tick a notebook check.
* **Exams (Phase 8):**
  * Students and parents: date sheet of upcoming papers, published results with percentage, grade, rank and pass, the weighted session result, and the report card with PDF download. Home shows the next papers and the latest result.
  * Teachers: marks entry (sheets by exam with status; theory/practical, absent, exempt, checked against the maximum; save draft and submit for approval). Home shows sheets due for papers already written.
* **Fees (Phase 9):**
  * Students and parents: home card with what is outstanding and overdue, the next installment and the last payment; fee screen with each installment (heads, concessions, late fees, paid, balance), payments with receipt PDFs, and concessions. 
  * Teachers: Profile → My payslips (each month's pay, PDF).
* **Timetable (Phase 11):**
  * Students and parents: Today's timetable on Home (current and next period, and who is covering if a teacher is away), opening the week with day tabs, breaks, free periods and short Saturdays. The calendar also shows the child's exam papers and fee due dates.
  * Teachers: Today's classes on Home, including any class they cover for a colleague, and their own week.
* **Library and transport (Phase 13):** a School bus card on home (stop, pickup and drop times, live bus status) and a transport screen with crew call buttons, all stops with the bus position and a refresh every 15 seconds; a library card and screen with books out (renew), reservations, fines, search and reserve, and history. Teachers see their own library books.
* **Communication (Phase 12):** a bell with unread count on every tab and an inbox; notices and circulars with attachments and acknowledgement; conversations with teachers (parents) or parents (teachers) with photos and PDFs; parent-teacher meetings (ask, confirm, suggest another time, decline, notes); a School updates card on home. Tapping a notification opens the right screen.
* **Online payments (Phase 10):**
  * Parents (with fee-payment rights for the child): Pay online on the fee screen — tick installments (amounts and late fees from the server), pay on the school's secure checkout page in the system browser, come back to the app (`schoolerp://payment`) and see the result with the receipt PDF; recent online payments are listed. The app holds no gateway keys.
* **Everyone:** English / हिन्दी, light / dark / system theme, change password, switching roles (for example, a teacher who is also a parent), and sign out.

## Security
* Tokens live in **expo-secure-store** (Keychain / Keystore). The access token lasts 15 minutes. Refresh is single-flight and rotates the refresh token. Reusing an old refresh token revokes the whole session family.
* No secret keys are kept in the app. Only `EXPO_PUBLIC_*` values are bundled, and those are not secret (the API URL and the variant).
* Every screen's data is scoped on the server (tenant + relationship). The app never decides on its own what a user may see.

## Build variants
`APP_VARIANT` sets the app name and bundle id. `EXPO_PUBLIC_APP_VARIANT` limits which roles may sign in.

| Variant | Name | Bundle id / package |
|---|---|---|
| `all` (default) | SchoolERP | `in.schoolerp.app` |
| `student` | SchoolERP Student | `in.schoolerp.app.student` |
| `parent` | SchoolERP Parent | `in.schoolerp.app.parent` |
| `teacher` | SchoolERP Teacher | `in.schoolerp.app.teacher` |

## Building APK / AAB / iOS (EAS)
```bash
npm i -g eas-cli && eas login
eas init                                   # links the project; writes projectId into app config
eas env:create --name EXPO_PUBLIC_API_URL --value https://api.yourschool.in --environment production
eas env:create --name GOOGLE_SERVICES_JSON --type file --value ./google-services.json --environment production

eas build -p android --profile preview              # installable APK for testing
eas build -p android --profile production           # AAB for Play Store (combined app)
eas build -p android --profile production-parent    # separate Parent app (also -student, -teacher)
eas build -p ios --profile production               # needs an Apple Developer account
eas submit -p android --profile production
```
Profiles are in `eas.json`. Change the bundle ids in `app.config.ts` to your own domain before your first store upload.

## Push notifications
On sign-in the app asks for permission and registers an **Expo push token** with `POST /api/v1/me/devices`; the server sends through Expo's push service, which delivers with FCM (Android) and APNs (iPhone). Set `EAS_PROJECT_ID` (your EAS project id, not a secret) at build time; without it the app skips push and the inbox still shows everything. On sign-out it removes the token. The language chosen in Profile is saved with `PUT /api/v1/me/preferences`, so notifications arrive in that language. Which notices go by push, SMS, email or WhatsApp is set per school on the website (Settings → Notifications).
* **Android:** create a Firebase project, add the Android app(s) with the package names above, download `google-services.json`, and give it to EAS as a file variable (`GOOGLE_SERVICES_JSON`). Never commit it.
* **iOS:** EAS creates the APNs key when you run your first iOS build.
* **Server:** optionally set `EXPO_ACCESS_TOKEN` (Expo → Access tokens, with enhanced push security on) on the API only. No push keys are in the app.

## Checks
```bash
npm run typecheck
npx expo lint
npm run export:web      # web build, also run in CI
```
