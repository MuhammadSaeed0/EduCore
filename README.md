# EduCore

Multi-tenant management platform for educational centres (ASP.NET Core 10, EF Core, SQL Server, Angular 22).

## Structure

```text
src/EduCore.Domain/          entities (no dependencies)
src/EduCore.Infrastructure/  EF Core DbContext, configurations, migrations
src/EduCore.Api/             Web API; also serves the Angular build from wwwroot
client/                      Angular app (built into src/EduCore.Api/wwwroot)
```

## Prerequisites

- .NET SDK 10.0.403 (pinned in `global.json`)
- Node.js 24 (see `.nvmrc`)
- SQL Server LocalDB

## First-time setup

```bash
sqllocaldb create EduCore -s     # dedicated LocalDB instance for this project
dotnet tool restore              # installs dotnet-ef from dotnet-tools.json
dotnet ef database update --project src/EduCore.Infrastructure --startup-project src/EduCore.Api
cd client && npm ci
```

## Run

```bash
cd client && npx ng build        # builds into src/EduCore.Api/wwwroot
dotnet run --project src/EduCore.Api --launch-profile http
```

Each centre is identified by the request host name (`CentreDomains` table). In Development an empty
database is seeded with fictional centres, so open one of:

| URL | Result |
| --- | --- |
| <http://alnoor.localhost:5080> | Alnoor centre (primary domain) |
| <http://alnoor-eg.localhost:5080> | Same Alnoor centre (secondary domain) |
| <http://mostakbal.localhost:5080> | Mostakbal centre |
| <http://suspended.localhost:5080> | Suspended centre: API returns 403 |
| <http://localhost:5080> | Unregistered host: 404 |
| <http://admin.localhost:5080> | Platform host (`Platform:Hosts`): platform administration (`/api/auth`, `/api/platform`) |

`GET /api/health` works on any host and returns no tenant data.

### Development accounts

An empty `Users` table is seeded with fictional accounts. They all use the password
`EduCore-dev-2026`, which exists only in the local development database. Sign in with either the
e-mail or the phone number (`+20 100 000 0001` and Arabic digits also work).

| Host | Sign in with | Role |
| --- | --- | --- |
| alnoor.localhost | `manager@alnoor.test` or `01000000001` | Manager |
| alnoor.localhost | `01000000002` | Employee |
| mostakbal.localhost | `manager@mostakbal.test` or `01000000001` | Manager |
| admin.localhost | `admin@educore.test` | PlatformAdmin, PlatformSuperAdmin (the platform's owner) |
| admin.localhost | `operator@educore.test` | PlatformAdmin (operator) |

Each centre also gets the default grades and subjects, and Alnoor and Mostakbal get a few fictional
teachers, groups and students.

Accounts belong to one centre: an Alnoor account cannot sign in on Mostakbal's domain, and a
sign-in cookie copied to another centre's domain is ignored. Platform admins sign in only on the
hosts listed in `Platform:Hosts`.

For frontend development with live reload, run the API as above and `npx ng serve` in `client/`
(requests to `/api` are proxied to port 5080).

## Configuration

The connection string is `ConnectionStrings:EduCore`. Development uses the LocalDB value in
`appsettings.Development.json`. Other environments must set the environment variable
`ConnectionStrings__EduCore`; never commit credentials.

| Setting | Purpose |
| --- | --- |
| `Platform:Hosts` | Host names of the platform admin site (empty by default: no platform sign-in) |
| `Security:LoginAttemptsPerMinute` | Sign-in attempts allowed per IP and host per minute (default 10) |
| `Security:SharedReportsPerMinute` | Openings of shared report links allowed per IP and host per minute (default 120; the page and its data count together) |
| `Alerts:CacheSeconds` | How long a centre's alerts are kept before they are worked out again (default 60, 0 for never) |
| `OfflineCopies:PublicKey:X`, `:Y` | Public key the offline copies trust (built in; set only to try the page with another key, see [Offline copy](#offline-copy)) |

Sign-in uses an HttpOnly cookie (`EduCore.Auth`). Unsafe requests need the `X-XSRF-TOKEN` header
matching the `XSRF-TOKEN` cookie issued by `GET /api/auth/session`. Data-protection keys are
stored in the database table `DataProtectionKeys`, so sessions survive restarts.

## Centre data isolation

Every table owned by a centre implements `ITenantEntity` and is protected three ways:

1. A named EF Core query filter (`EduCoreDbContext.TenantFilter`) limits every query to the centre
   resolved from the request host. Without a resolved centre it matches no rows.
2. On save, new rows take the current centre and rows of another centre cannot be changed.
3. Foreign keys between centre tables include `CentreId`, so the database rejects cross-centre links.

Exception: `Users` (staff accounts) is not an `ITenantEntity`, because platform admins have no
centre. It has no automatic filter; `UserAccountService` and `UsersController` filter by centre
explicitly.

Application code must not use `IgnoreQueryFilters`, `ExecuteSql*`, `FromSql*` or `SqlQuery`;
a test scans `src/` for them. Money is stored in piasters (integers).

Billing rules that the database itself enforces:

- A monthly charge cannot be paid beyond its net amount (`CK_MonthlyCharges_Paid`).
- A refund (`Refunds`) belongs to one payment and one of the charges it paid, and is above zero.
- `MonthlyCharges.Version` is a `rowversion`: two payments, voids or refunds that read the same charge
  cannot both save, so a lost update cannot overpay it. The losing request retries, then answers
  `409 busy`.
- Receipt numbers are unique per centre and taken under a per-centre lock, so payments made at
  the same moment queue for the next number instead of failing; payments are voided, never deleted, and the person who
  recorded or voided a payment comes from the signed-in session, never from the request.

## Plans and features

Each centre has a plan (`Plans`: `basic`, `standard`, `full`, each holding all of the one before). Feature keys are defined in code
(`FeatureKeys`); which plan includes which key is data (`PlanFeatures`). A centre manager may
switch a feature of the plan on or off (`CentreFeatures`, `PUT /api/features/{key}`). A feature
is on only when the centre is active, its plan includes the key, and the centre has not switched
it off. Each key says whether it starts on (`OnByDefault`): `exams`, `expenses`, `teacher_payroll`,
`advanced_branding` and `theme_switcher` start off, the rest on. Switching on a key outside the plan answers
`409 not_in_plan`.

| Key | Tier | Covers |
| --- | --- | --- |
| `attendance` | basic | attendance sheets |
| `billing` | basic | charges, payments, receipts, balances, overdue report |
| `monthly_report` | basic | the monthly report (also needs `billing`) |
| `exams`, `expenses` | standard | exams and results, expenses and profit |
| `teacher_accounts` | standard | teachers' own sign-in accounts: making them, and everything under `/api/teacher` |
| `report_link` | standard | the link to a student's report sent to the guardian; while it is off, links already sent answer 404 |
| `alerts` | standard | the bell and its settings |
| `trend` | standard | the six-month chart on the managers' home page |
| `waiting_list` | standard | waiting lists of full groups (the group's size limit is in every plan) |
| `centre_look` | standard | the centre's colours, fonts, shape and designs; the logo and receipt footer are in every plan |
| `theme_switcher` | standard | each user may pick, for their own browser, among the designs the platform allows (platform only, off by default) |
| `audit_log` | full | the centre's view of its audit trail (`/audit`); entries are recorded either way and the platform admin still sees them |
| `teacher_payroll` | full | teacher payroll |
| `advanced_branding` | full | top navigation layout and a sign-in picture |

Centres made before this split keep what they had: the migration `NewPlanSplit` marks every centre
of that day `Centres.IsEarlyCentre`, and for those the keys in `FeatureKeys.KeptByEarlyCentres` count
as part of any plan and the plans' caps (below) never apply. New centres are never marked. That list
is history, so a new feature is not added to it.

Only the platform administration switches `theme_switcher` (a manager
gets `409 platform_only`); it is switched from the ready-themes tab of the appearance editor on the
centre's page, so the features list leaves it out.

Controllers or actions marked `[RequireFeature(key)]` answer `403 feature_disabled` when the
feature is off. A test requires every endpoint to carry a feature or to be in the short list of
core controllers (sign-in, centre, students, groups, teachers, grades, subjects, users,
features). The client hides switched-off parts using `features` from `GET /api/centre` (menu
items, cards, the monthly tab, guarded routes) and managers switch them in Settings; that is
only for display. Plans are assigned to centres by the platform administration (below).

## Own password

`POST /api/auth/password` (`currentPassword`, `newPassword`) works for every signed-in user on
either site. A wrong current password answers `wrong_password`, a weak new one `weak_password`, and
the current one again `same_password`.
The security stamp changes, so the user's other sessions end at their next stamp check
(within 2 minutes); the current session is signed in again and stays open. The client page is
`/password`, linked from the account block under the menu.

### Temporary passwords

No e-mail or SMS is configured, so a forgotten password is reset by a person, never by the site:
"نسيت كلمة المرور؟" on the sign-in page only says whom to ask (the centre's manager, with the
centre's phone from its settings; on the platform site, the platform's owner).

- **Reset**: a `POST …/password` with no body, on a staff account, a teacher's account, a centre's
  manager or a platform account. The server makes the password (`TemporaryPassword.Generate`, 12
  random letters and digits that are not mistaken for each other), answers it once
  (`{ password }`, `no-store`) and keeps only its hash. A lockout is lifted, and the security stamp
  changes, so open sessions end within 2 minutes. The rules of who may change whom are those of the
  account's other changes. The audit entry names the person, never the password.
- **First sign-in**: a reset, and every account someone else makes, sets
  `ApplicationUser.MustChangePassword`. It travels in the sign-in cookie as a claim, and
  `MustChangePasswordMiddleware` answers `403 must_change_password` to every endpoint that needs a
  sign-in, those added later included, except `POST /api/auth/password`
  (`[AllowTemporaryPassword]`). Choosing another password clears it. Accounts from before the
  migration are not asked.
- **Client**: the guards lead to `/new-password`, a page without the menu; the temporary password
  is shown in `app-temporary-password` and dropped when it is closed or anything else is opened.

Nobody is above the platform's owner, so nobody resets the owner's password: the site has no way
back in for an owner who forgets it.

## Staff accounts

Managers manage their centre's accounts (`UsersController`, `StaffService`, managers only):

| Endpoint | Does |
| --- | --- |
| `GET /api/users` | the centre's accounts, active first, with `role` (`Manager` or `Employee`) |
| `POST /api/users` | a manager or an employee: name, e-mail and/or phone, role, temporary password |
| `PUT /api/users/{id}/role` | `{ role }` |
| `PUT /api/users/{id}/active` | `{ active }`: a deactivated account cannot sign in |
| `POST /api/users/{id}/password` | resets it: answers a [temporary password](#temporary-passwords) once |

A manager never changes their own account here (`409 self`; they use their own password page),
so a centre always keeps the active manager making the change. Accounts of other centres and
platform accounts answer 404. A role change, deactivation or password reset changes the security
stamp, so the person's open sessions end at the next stamp check (within 2 minutes). Every change
is in the audit trail (`settings.staff_*`; never the password). In the client: "الحسابات" (manager
menu).

Staff changes in a centre, adding an account included, run one at a time (the centre's `staff`
lock, below), and each first checks that the signed-in person is still an active manager (`409 not_manager` otherwise). So two
managers deactivating or demoting each other at the same moment cannot both succeed, even before
the loser's session is checked again.

## Platform administration

`/api/platform/*` (`PlatformController`) serves platform admins on platform hosts only. On any
other host it answers 404 before authentication (`TenantResolutionMiddleware`), and the
controller's `[PlatformOnly]` filter checks again. On a platform host, centre APIs answer
`404 platform_site`, which tells the client it is on the platform site.

| Endpoint | Does |
| --- | --- |
| `GET plans`, `GET centres`, `GET centres/{id}` | plans; centres with plan, status and primary domain; one centre with its domains and managers |
| `POST centres` | new centre with slug, name, first (primary) domain and plan; gets the default grades and subjects |
| `PUT centres/{id}` | name, phone, address (the slug never changes) |
| `PUT centres/{id}/status` | suspend (`2`) or reactivate (`1`) |
| `PUT centres/{id}/plan` | move to another plan; the centre's own feature choices are kept |
| `POST centres/{id}/domains`, `DELETE …/domains/{domainId}`, `PUT …/domains/{domainId}/primary` | add, remove (not the primary), make primary |
| `POST centres/{id}/managers`, `POST …/managers/{userId}/password` | a manager account with a temporary password; reset one (see [Temporary passwords](#temporary-passwords)) |
| `GET centres/{id}/features`, `PUT centres/{id}/features/{key}` | the centre's features, switched on or off for it within its plan (same rules as the manager's switch, recorded as a platform action) |
| `GET centres/{id}/limits`, `PUT centres/{id}/limits` | the centre's limits with current usage; set a value or unlimited per key (see [Centre limits](#centre-limits)) |
| `GET billing`, `GET centres/{id}/billing`, `POST/PUT/DELETE …/billing/periods`, `POST/DELETE …/billing/payments` | what the platform bills each centre: periods, payments, what is owed (see [Centre subscriptions](#centre-subscriptions)) |
| `GET centres/{id}/billing/payments/{paymentId}`, `POST centres/{id}/billing/reminder` | a payment's receipt; the WhatsApp renewal reminder |
| `GET billing/settings`, `PUT billing/settings` | the name on receipts and the reminder's wording (`PlatformSuperAdmin` only) |
| `GET branding`, `PUT branding`, `PUT/DELETE branding/{logo\|login-image}` | the platform site's own look (`PlatformSuperAdmin` only, see [Platform settings](#platform-settings)) |
| `GET branding/view`, `GET branding/{logo\|login-image}` | the platform's look as the site applies it; anonymous, platform hosts only |
| `GET accounts`, `POST accounts`, `PUT accounts/{id}`, `PUT accounts/{id}/active`, `POST accounts/{id}/password`, `DELETE accounts/{id}` | the platform's own accounts (`PlatformAccountsController`, full access only, see [Platform roles](#platform-roles)) |
| `GET offline`, `PUT/DELETE offline/key`, `GET/POST offline/codes`, `POST offline/codes/import`, `GET/PUT offline/package` | activation codes and the customer's file of the offline copy (`OfflineCopyController`, full access only, reads included, see [Offline copy](#offline-copy)) |

The Angular client serves both sites from the same build: when `/api/centre` answers
`platform_site`, only the platform routes match (`siteMatch`), with the centres list, a new-centre
form and a page per centre (details, plan, features, status, domains, managers, branding, audit).

Rules: a domain is a lower-case DNS name with at least two labels, belongs to one centre, and
cannot be a platform host (`reserved`). Every change that affects how a host resolves (status,
name, plan, domains) drops the cached resolution of the centre's hosts, so it applies on the
next request. Centres are never deleted; suspend them instead. Every platform action is
recorded in that centre's audit trail (`GET centres/{id}/audit`).

### Platform roles

Every platform account has `PlatformAdmin`. What else it has gives its level (`PlatformLevels`,
sent to the client as `platformLevel` by `/api/auth/me` and `/api/auth/session`):

| Level | Roles | May |
| --- | --- | --- |
| `owner` | `PlatformSuperAdmin`, and `ManagerLevel = Owner` with no centre | everything; the only one who gives or takes back full access |
| `full` | `PlatformSuperAdmin` | everything: centres, billing, the platform's settings (look, backup), its accounts and the offline copy |
| `centres` | none (an operator) | centres and billing; sees "إعدادات المنصة", "حسابات المنصة" and "النسخة الأوفلاين" in the menu disabled with the reason |
| `viewer` | `PlatformViewer` | sees what an operator sees and changes nothing |

The owner is the platform's first account: `PlatformAdminBootstrap` makes the first admin it
creates the owner, and the migration `PlatformAccounts` made the earliest super admin that existed
then the owner. The unique index on owners (`IX_Users_CentreId_Owner`) keeps it to one account with
no centre. The migration `PlatformBrandingAndSuperAdmin` had given `PlatformSuperAdmin` to every
platform admin that existed then.

**Accounts page** ("حسابات المنصة", `/accounts`, `PlatformAccountService`): an account with full
access adds a platform account with a name, an e-mail (platform accounts sign in with it) and a
temporary password, chooses its level, edits it, resets its password, deactivates or
reactivates it, and deletes one that recorded nothing (`409 has_records` otherwise: deactivate it).
Who may change whom: full accounts run the operators and the viewers; only the owner gives full
access (`409 not_owner`), takes it back and changes other full accounts; nobody changes the owner
(`409 is_owner`) or their own account there (`409 self`; they use their own password page).
Changes run one at a time for the whole platform (`CentreLocks.RunPlatformAsync`) and each first
checks the actor again (`409 not_full_admin` when they lost full access meanwhile). The platform's
trail records them (`platform.account_*`, no centre).

**View-only accounts** are held on the server by `ReadOnlyAccountMiddleware`, after the sign-in
guard: every request of a `PlatformViewer` that is not a read (GET, HEAD, OPTIONS) answers
`403 read_only`, whatever the endpoint, those added later included. Only signing in and out and
changing one's own password carry `[AllowReadOnlyAccounts]`. The client hides the buttons and
locks the forms for them too, but that is only for the eye.

Roles are read from the sign-in cookie. A new level, a deactivation or a new password changes the
account's security stamp, so its open sessions end at the next stamp check (two minutes) and it
signs in again with what it now has.

## Centre subscriptions

What each centre pays the platform (`PlatformBillingService`): subscription periods that never
overlap (`409 overlaps`), and payments. Payments are not tied to periods; what is owed is every period
started so far less every payment. Nothing here suspends a centre: a subscription that ends only
shows. Centres have no way to any of it, and their own trail leaves out the `platform.billing_*`
actions.

- **State** (`CoverOf`, one place): none, active, ending within 14 days, expired, or not started.
  The billing page, the subscription tab and the centres list (`subscription` in `GET centres`)
  all read it. The centres list shows a badge only for "ending" and "expired", linking to the
  centre's subscription tab.
- **Renewal** (`renewal` in `GET centres/{id}/billing`): the last period again, same plan, price
  and length, from the day after the last recorded period ends. A length of whole months stays
  whole months; any other length is repeated in days. "تجديد" in the billing list
  (`/centres/{id}?tab=billing&renew=1`) and on the tab puts it in the new-period form, where one
  click saves it or any value can be changed first. For a centre that expired long ago the start
  offered is therefore in the past.
- **Receipt** (`/centres/{id}/payments/{paymentId}`, one A4 page): the payment's id is its number.
  The periods it covers are worked out when it is opened, the centre's payments paying its periods
  oldest first; anything beyond them reads "paid ahead". So changing older periods or payments can
  change what a reprint says. It has the platform's logo and receipt footer, and the issuer's name
  from the settings ("إدارة المنصة" until one is written). The payment's notes are not printed.
- **Reminder**: opens WhatsApp with the message typed in, to the centre's active owner, or else
  another active manager with a mobile (`409 no_manager_mobile`), never to the centre's own number.
  `409 no_subscription` without a period. Recorded as `platform.billing_reminder_sent`; whether it
  was sent is up to the person.
- **Settings** (`PlatformBillingSettings`, one row, on `/platform-settings`): the issuer's name and
  the reminder's wording with its placeholders; a blank wording goes back to the default. Recorded
  as `platform.billing_settings_set`.

View-only platform accounts see the billing pages and the receipts, without the buttons. The
settings, reads included, are for `PlatformSuperAdmin` only.

## Centre limits

Each plan brings its own caps (`PlanLimits`, in code); every other limit is open:

| Plan | `students` | `staff` |
| --- | --- | --- |
| basic | 150 | 3 |
| standard | 400 | 6 |
| full | 800 | 10 |

The platform may set another number, or no cap, for one centre (`CentreLimits`, one row per centre
and key, tenant-filtered). That choice stays when the centre moves to another plan; setting the
plan's own number removes the row, so the centre follows its plan again. `PlanLimits.Effective` is
the one place that puts the two together. Centres from before the plans had caps have only what the
platform set for them. The keys and their Arabic names
live in code (`LimitKeys`), each with how its usage is counted:

| Key | Counts |
| --- | --- |
| `students`, `teachers`, `groups`, `grades`, `subjects` | active (not archived) |
| `staff` | active managers and employees (teachers' own accounts are not counted) |
| `enrollments` | current (not ended) |
| `exams`, `charges`, `attendance_sessions` | all |
| `expenses`, `payments`, `payouts` | not voided |

Each create path asks `LimitService.RefusalAsync(key, adding)` before it inserts. A refusal is
`409` with `code: "limit_reached"` and an Arabic `message` such as «وصلت للحد المسموح: ٢٠٠ طالب.»,
which the client shows as it is. Bulk requests (generating a month's charges) count as a whole:
if they do not all fit, nothing is added. Bringing back an archived student or a stopped
staff account counts as adding one, except in centres from before the split. Editing, deleting, archiving and voiding are never limited;
archiving or voiding frees a place. Lowering a limit under current usage is
allowed and deletes nothing; the platform page warns about it. Every change is recorded in the
centre's trail as `platform.limit_set` with the old and new value. Centres read their own limits
and usage at `GET /api/limits` (managers; settings tab "الحدود والاستخدام") and have no way to
change them. Platform admins adding a manager from the platform site are not limited.

The check and the insert are not one transaction, so two creates at the same instant can both
pass when one place is left; a centre can go over its limit by the few requests racing.

## Platform settings

The platform site has its own look (`PlatformBrandings`, one row, not a tenant entity; pictures
in `PlatformImages`), edited at `/platform-settings` ("إعدادات المنصة") with the same editor and
the same colour, contrast and surface rules as a centre's: primary colours, text and surface
colours, logo, fonts, corners and density, and the default design. `BrandingService.ForPlatform`
runs the centre branding code against these tables, with every choice available. No centre reads
them and the platform never reads a centre's look for itself, so a change on either side leaves
the other untouched. The site applies it from `GET /api/platform/branding/view`, the sign-in page
included.

## Offline copy

The offline copy is a separate product with its own repository (EduCore-Offline). Each copy opens
with an activation code signed with the seller's private key and checked on the customer's device
with the public key built into it. The page "النسخة الأوفلاين" (`/offline`, platform site, full
access only) makes those codes from any computer, without the seller tool.

**The private key never reaches the server in the open.** The first time, the seller chooses
`private-key.pem` and a passphrase of 12 characters or more. The browser checks that the key is the
one the copies trust, seals it (AES-GCM, with a key derived from the passphrase by PBKDF2-SHA256 in
600,000 rounds) and sends only the sealed bytes (`OfflineSigningKeys`, one row). To make codes the
seller opens it with the passphrase; it stays in that page's memory, not exportable, until the page
is left, reloaded or locked. Whoever takes the database or a backup gets the sealed key only, so the
passphrase must be long and not used anywhere else. Whoever controls the site itself could change
the page that asks for the passphrase, as with any web page.

- **Setting the key** takes a proof: the sealed bytes signed with the key inside them, so no other
  key can be stored in its place (`errors.key = ["wrong_key"]`). A forgotten passphrase cannot be
  recovered: remove the key and choose the file again. The file on the seller's computer stays the
  real backup.
- **Codes** (`OfflineCodes`) are signed in the browser. The server checks the signature and what the
  code says before it keeps it, and only then does the page show it. A code can be for one device
  (the number the customer sees on the first screen, with a check symbol) or any device, and can have
  a last day. A code that was given out cannot be cancelled: the copies never ask the internet.
- **Import**: codes made with the local tool (`Activation-Codes.cmd`) are in `issued.jsonl` next to
  the key. Uploading that file adds the ones the site does not have. The local tool still works;
  its codes appear on the site only after an import.
- **The customer's file** (`OfflinePackages`, the current one only): the ZIP that `npm run package`
  makes in the offline repository, up to 10 MB, uploaded and downloaded from the page. It is refused
  when it is not that ZIP (`invalid_package`) or holds a file with the extension of a key or of the
  log of codes (`unsafe_package`). There is no public link; the seller sends the file.

`OfflineCodeReader` (server) and `core/offline-licence.ts` (client) read and write the same format as
the offline repository's `scripts/`; a change to the format there must be made here too.

## Audit trail

`AuditLog.Record` adds an `AuditEntries` row to the same `SaveChanges` as the change it describes,
so an action and its entry are saved together or not at all (inside retry loops it is called on
every attempt, after `ChangeTracker.Clear`). Changes saved by Identity (password change, new
manager) are recorded in a second save right after. Entries are append-only: `SaveChanges`
throws on any update or delete of one.

| Area | Actions |
| --- | --- |
| `payments` | `created`, `voided`, `refunded` (receipt number, amount, reason; for a refund also its date, method and month) |
| `charges` | `generated` (month, how many), `discount_set` (charge, amount, reason), `sibling_discount_set` (the rule), `sibling_discount_student_set` (student, taken out or back in) |
| `alerts` | `settings_set` (absences in a row, day of the month) |
| `books` | `month_closed` (month), `month_reopened` (month, reason) |
| `students` | student and group archived / restored (only when the state changes), enrollment ended, `report_link_created` and `report_link_revoked` (month), `session_cancelled`, `session_make_up_added` and `session_change_undone` (group, date, times, reason), `waiting_added` and `waiting_removed` (student, group, note) |
| `settings` | `feature_set`, `password_changed`, branding, staff accounts (`staff_added`, `staff_role_set`, `staff_deactivated`, `staff_reactivated`, `staff_password_set`) |
| `platform` | centre created / updated, status, plan, domains, manager added, `manager_password_set`, `limit_set` (key, old, new); with no centre: `account_*` (`account_password_set` among them), `offline_key_set`, `offline_key_removed`, `offline_code_made` (customer, device, last day), `offline_codes_imported` (how many), `offline_package_set` (file name) |

Each entry keeps the centre, the user's id and name at the time, whether it came from the
platform site, the action, the entity reference and a small JSON of details (never passwords,
never IP addresses). The table is not tenant-filtered: reads always name the centre.
`GET /api/audit?area=&page=` (managers only) shows the request's own centre;
`GET /api/platform/centres/{id}/audit` shows any centre to platform admins. Entries are kept
forever. The client shows the trail at `/audit` (manager menu item "سجل العمليات") and on each
centre's page on the platform site.

## Centre branding

Each centre has its own look (`CentreBrandings`, one row per centre, tenant-filtered; pictures in
`CentreImages`). `GET /api/centre` returns the effective look under `branding`, for every visitor
of the centre's domains, including the sign-in page.

The look is saved in sections, each with its own save; `PUT` takes
`{ general?, colors?, textColors?, fonts?, shape?, themes? }` and replaces only the sections sent.
Every fine-tuning value is optional: empty means "the design's own value".

| Section | Choice | Rule |
| --- | --- | --- |
| `colors` | Primary colour | `#rrggbb`, at least 3:1 on the softest card `#fbfbfc` (`low_contrast`); empty for the design's. The server derives the text on it and a lighter variant for dark screens. |
| `colors` | Hover colour | needs a primary colour (`required`); the text on the button must keep 4.5:1 (`low_contrast`). Empty: the primary 15% darker. |
| `colors` | Accent | the current-page marker and the selected tab line; 3:1 on the card |
| `textColors` | Text, muted text, page, card, border | all five or none (`required`); page and card at most 97% luminance (`too_bright`, no glaring white); text and muted text 4.5:1 on both; the border 1.25:1 on the card and darker than the page |
| `fonts` | Font, base size, line height | IBM Plex Sans Arabic (`1`) or the device's font (`2`); 13–18 px; 1.30–1.90 (`out_of_range`) |
| `shape` | Radius, density, shadow | 0–16 px; comfortable (`1`) or compact (`2`); none, soft or medium shadow |
| `general` | Layout, sign-in page, receipt footer | top navigation (`2`) and a sign-in picture (`3`) need `advanced_branding`; footer up to 150 characters |
| `themes` | The design the centre opens in, and the allowed designs | a manager sends only `default` (`required`, `out_of_range`), one the platform allows (`not_allowed`); `allowed` is the platform's (`platform_only`): 1–5 known ids (`too_many`, `out_of_range`, `duplicate`) with the default among them. Nothing stored: all five allowed |
| — | Logo | PNG, JPEG or WebP up to 200 KB, recognised by its first bytes (`invalid_image`) |

While `centre_look` is off (the basic plan) the sections `colors`, `textColors`, `fonts`, `shape` and
`themes` are refused with `not_in_plan`, and what was stored before is kept but not applied.

`advanced_branding` is a full-plan feature, off until the centre switches it on. While it is off
the advanced choices are kept but not applied, and the sign-in picture is not served.

Endpoints: managers use `GET/PUT /api/branding`, `PUT/DELETE /api/branding/logo` and
`/api/branding/login-image` (multipart field `file`). Platform admins have the same under
`/api/platform/centres/{id}/branding`, run through a scope bound to that centre
(`PlatformCentreService.InCentreAsync`), so the same service, rules and audit apply. Pictures
are served from `GET /api/centre/logo?v=N` and `/api/centre/login-image?v=N` with their checked
type, `nosniff` and a sandboxing CSP; the version in the URL changes with every upload, so the
versioned URL is cached for a year. Every change is recorded in the audit trail (`settings`).

In the client, `applyBranding` (`core/branding.ts`) puts the colours into CSS variables on
`<html>` (`--brand-accent*`; `styles.css` falls back to the default colours without them), sets
`data-density` and uses the logo as the tab icon. The shell shows the logo and the top menu; the
sign-in page shows the colour band or picture. Without a logo, the shell shows the centre's
initial on its colour (`centreInitial`: the first letter of the first word that is not "سنتر",
"مركز" and the like, without "ال"). None of it applies on the platform site.

A picture's version is never used twice, not even by a new logo after a removed one.

Managers edit the look under Settings, tab "شكل السنتر"; platform admins use the same editor on the
centre's page. The editor (`shared/branding-editor.ts`) has one row of tabs (scrolling sideways on
a phone): ready themes (open first), primary colours, text and surface colours, logo, fonts, shape,
and layout and sign-in. Each tab saves only its own section; unsaved values stay
when switching tabs, the tab shows a dot, and leaving the page (or the Settings tab, or closing the
browser tab) asks first. Every control has a label and a "الافتراضي" reset to the design's value.
The live preview (`shared/branding-preview.ts`) is drawn with the real design stylesheet
(`data-theme`) plus the unsaved values as inline variables (`tokenVariables`), and shows a hovered
menu item, a hovered row and a selected row. A new logo is checked for type and size in the
browser, previewed on a light and a dark surface, and replaces the old one only on save; the
sign-in picture still saves as soon as it is uploaded.

The ready-themes tab shows the five designs as cards; clicking one redraws the preview at once and
saving makes it the centre's design. A manager can pick only the designs the platform allows (the
others are greyed out). On a centre's page the platform also ticks which designs the centre may use
(never the picked one; picking a design allows it) and switches `theme_switcher`; on the platform
site the tab picks the platform's own design. When the new design differs from the saved one and
the centre has its own colours, text colours, fonts or corners, a "keep" box decides: unticked
(the default), the same save clears those sections so the design shows as made; ticked, they stay.
After a manager saves a design on their own site, the browser drops its own pick
(`ThemeService.forgetChoice`) so the new design shows at once.

The screens share one set of tokens (see Themes below): the page surface (kept equal to
`BrandingColors.LightSurface`, since centre colours are checked against it), a
hairline border, 8 px controls, rounded cards on a light grey page, tabular figures, and quiet
secondary buttons so that the centre's colour marks the main action. Phone numbers, dates and
codes (`dir="ltr"`) line up on the right like the text around them. Text in the centre's colour
uses `--link`, the colour mixed toward the text colour, so a light colour such as yellow stays
readable; names in lists use the text colour, buttons repeated on every row are quiet, fields
get a focus halo in the centre's colour, and the sign-in card sits centred with the centre's mark.

Every site uses IBM Plex Sans Arabic, served from the app itself (`client/public/fonts`, SIL Open
Font License in `OFL.txt`) since the content security policy allows fonts only from `'self'`.
Only the Arabic and basic Latin parts in weights 400, 500 and 600 are included; the regular Arabic
file is preloaded, and the system font stands in until it arrives.

The shell is a full-height side menu with line icons (`shared/icon.ts`), the centre's mark and
name at the top and the signed-in user, password and sign-out at the bottom. The top-navigation
layout turns it into a bar across the top. On a phone the menu becomes a tab bar along the bottom
edge. Lists sit in cards; the students list adds group filter chips, two-line rows, status pills,
a "showing 1–50 of N" footer, and on a phone each student becomes a small labelled card.

### Themes

The app has five looks. The platform decides per centre which are allowed (all five until it
narrows the list), and the platform or the centre's manager picks the default among them
(`CentreBranding.AllowedThemes`/`DefaultTheme`, returned in `branding.themes`):

- `theme_switcher` off: the default design only, no picker.
- On with one allowed design: that design, no picker.
- On with two or more: a picker on the home page (section "التصميم") lists only the allowed designs.
  The choice applies at once and is kept per centre in this browser (`localStorage` key
  `educore.theme.<slug>`); a stored design that is no longer allowed falls back to the default.

`ThemeService.configure` applies these rules from `GET /api/centre`; the platform site keeps the
default design. Presentation only: no route or data change.

| Id | Name | Look |
| --- | --- | --- |
| `tabler` | منظم | Thin lines, small corners, dense tables (the default) |
| `brightleaf` | ورقة خضراء | Dark green side menu, orange current page, warm page |
| `urbix` | مربعات ملونة | Tinted number tiles with solid icon squares |
| `sneat` | ناعم | Round corners, soft shadows, violet |
| `shams` | شمس | Header band in the centre's colour with the menu on a second row (top navigation) |

Each theme is a plain CSS file in `client/src/themes` that defines every token of the contract
in `tokens.css` (surfaces, side menu, top bar, text, status colours with soft and text shades,
radii, shadows, row height and cell padding, card padding, type, stat tiles). `tokens.css` holds
the defaults (equal to Tabler); `styles.css` uses only `var(--token)` values, and
`ThemeService` (`core/theme.service.ts`) sets `data-theme` on `<html>`. A centre's own colour
replaces the theme's primary (`--primary: var(--brand-accent, …)`, hover from
`--brand-accent-hover`), and `shams` lays out the top navigation whatever the centre's layout. The
platform site always keeps the side menu. All themes are light and avoid large pure-white areas:
the page is a soft grey (`--surface-sunken`, e.g. `#F5F6F8`), cards are `#FBFBFC` (`#FBF9F4` in
Brightleaf) with a 1 px border darker than the page and a soft shadow (`--surface-raised`), and
inputs stay white for contrast. Table headers sit on a stronger line (`--border-strong`). Hover and
state colours come only from tokens (`--row-hover-bg`, `--row-selected-bg`, `--nav-hover-bg`,
`--nav-active-bg`, `--text-on-hover`, `--text-on-selected`, `--text-on-primary`, `--focus-ring`);
disabled controls use opacity. Each theme passes WCAG AA for body text, muted text, menu items,
buttons and their hover states.

### Installable app

Each site can be installed on a phone or computer under its own name and look. The addresses are
fixed and the answer follows the host (`AppManifest.cs`); all of it is public, like the sign-in page:

| Address | What it is |
|---|---|
| `/manifest.webmanifest` | name, short name (the first words, up to 12 characters), colours and icons; the platform site is "إدارة المنصة" |
| `/app-icons/192.png`, `/app-icons/512.png` | the logo on a white square, inside the part phones never cut |
| `/app-icons/letter.svg` | the centre's initial on its colour, while there is no logo icon |
| `/app-icons/180.png` | for iOS, which takes no SVG; without a logo icon, the neutral `client/public/icons/app-180.png` |

The server has no picture library, so the browser draws the logo's icons (`core/app-icons.ts`) and
sends them to `PUT /api/branding/app-icons?v={logoVersion}` (fields `icon180`, `icon192`, `icon512`;
same address under `/api/platform/centres/{id}/branding` and `/api/platform/branding`). The server
checks that each is a PNG of its size, up to 300 KB, and refuses them (409) when the logo has
changed since. They are drawn when a manager or platform admin opens the look editor or saves a
logo there, so a logo from before this feature gets its icons at the next opening. They are stored
in `CentreImages`/`PlatformImages` (kinds 3 to 5), removed with the logo, and not in the audit
trail. A phone may take a day or more to show a changed icon.

The Angular service worker (`client/ngsw-config.json`, production builds only) keeps the app's own
files on the device: scripts, styles, fonts and `index.html`. It never stores data: there are no
`dataGroups`, `workerBypassInterceptor` sends every `/api` request around it, and report links
(`/r/…`) neither register it nor offer an install. Nothing is queued: without a connection a save
fails and says so.

- Opened without a connection: "لا يوجد اتصال بالإنترنت" with a retry; it also retries by itself when
  the connection is back, and opens the page that was asked for.
- Connection lost while working: a bar above the page (`shared/app-notices.ts`), and the page stays.
- New version: a bar "يوجد تحديث" with a reload button once the new files are on the device
  (`core/update.service.ts`; an open page checks about once an hour). It never reloads by itself,
  so for a while after a deploy some pages still run the version before it: **keep the API
  compatible with the previous client.**

### Receipts

The printed receipt shows the centre's logo, address and phone, the amount in Arabic words for
EGP (`shared/amount-words.ts`, e.g. "فقط مائتان وخمسون جنيهًا لا غير") and the receipt footer. The
paper size, A5 or an 80 mm receipt printer, is chosen on the receipt page and remembered on that
device (`localStorage`), since each desk has its own printer.

### Siblings discount

`GET/PUT /api/charges/sibling-discount` (managers) holds the centre's rule: `kind` is `Percentage`
(`percentBasisPoints`, rounded down to the piaster), `Fixed` (`amountPiasters`, never more than the
fee) or null for none, and `allSiblings` gives it to the whole family instead of from the second
sibling on.

- Siblings are active students with the same guardian phone who are in an active group during the
  month. The one added to the centre first is the first; the whole family is ranked, so making a
  month again never moves anyone up.
- It is applied only when a month's charges are made, as an ordinary discount with its reason. A
  charge that exists, and a discount typed by hand, are never touched.
- `PUT /api/students/{id}/sibling-discount` (`excluded`, managers) takes a student out of the rule,
  for families sharing a phone: no discount, and not counted as anyone's sibling. The student's
  page shows who was matched (`siblingDiscount` in the balance).

### Refunds

`POST /api/payments/{id}/refunds` gives back part of what a payment put on one of its charges
(`chargeId`, `amountPiasters`, `reason`; `refundedOn` is today and `method` is cash unless sent).
Managers only: it is not one of the employees' permissions.

- The refunds of a payment's charge never pass what the payment put on it (`exceeds_paid`), a voided
  payment is not refunded (`already_voided`), and a refunded one is not voided (`has_refunds`). The
  date is not before the payment (`before_payment`), in the future or in a closed month.
- The payment keeps its amount; the charge's paid amount goes down, so it is owed again. With
  `discountRemainder` whatever is then left of the charge becomes a discount and nothing is owed
  for it; that is refused when the charge's own month is closed.
- The money goes out on the refund's date: the daily cash, the month's received money and the profit
  subtract it there, by its own method. A percentage paid to a teacher follows the charge's paid
  amount.
- Refunds are never edited or deleted. One made by mistake is put right with a new payment. They
  show and print under the receipt they came from.

## Daily cash

`GET /api/reports/daily?date=yyyy-MM-dd` (today by default; never a future day) is for closing the
drawer at the end of the day. It needs `billing` and is open to all staff. It lists the payments
dated that day (`paidOn`), the total of those not voided, the same total per person who recorded
them (largest first), and every receipt of the day in number order with the voided ones marked.
For managers it also subtracts the expenses and teacher payouts dated that day, each only when its
feature is on (`expensesPiasters` / `payoutsPiasters` are null otherwise, and so not subtracted).
The day's refunds are listed and subtracted for everyone, since they left the same drawer.
In the client: the "خزنة اليوم" tab under reports, with a print button.

## Possible duplicate students

Before a new student is saved, the client asks `GET /api/students/similar?fullName=&phone=`
(staff) for up to five students of the centre who may be the same person: the same name, with
spaces, tashkeel (ً to ْ and the dagger alef), tatweel (ـ), letter case and the spellings of alef
(أ إ آ ا), taa marbuta (ة ه) and yaa (ى ي) ignored, or the same own phone. The guardian's phone is not compared, since brothers and sisters share it. Active
students come first. The form lists them with a link to each and saves only when the user
presses save again with the same name and phone; it is a warning, never a block, and if the
check fails the student is saved anyway. Editing a student is not checked.

## Siblings

A student's account (`GET /api/students/{id}/balance`, billing feature, staff) also lists the
other students of the centre with the same guardian phone (`siblings`: up to 10, active ones
first, each with what they owe up to this month), whether more share the phone
(`moreSiblings`), and what the student and the listed siblings owe together
(`familyDuePiasters`). Phones are stored normalised, so the same number matches however it was
typed. In the client the student page shows them under the account, each linking to its own page.

`GET /api/students/{id}/family-statement` is the same family on paper: the student, then the
listed siblings, each with their unpaid charges up to this month (oldest first, then by group),
what each owes, and the family total. In the client, "كشف حساب للطباعة" on the student's account
prints it on A4 with the centre's logo, contact details and receipt footer, and the total in
Arabic words for EGP. When more siblings share the phone than are listed, the statement says so.

## Overdue and debt aging

`GET /api/reports/overdue?page&pageSize&minAge` lists students owing for this month or earlier,
largest debt first, with what they owe by age: this month, one month late, two months late and
older. `minAge` (0 to 3) keeps only students owing for a charge at least that many months old.
`GET /api/reports/overdue/aging` sums the same debt by age for the whole centre: students and
amount per age, and the totals. In the client: "المتأخرات" shows the summary above the list and a
filter by age.

## Closing months

A manager closes a month once it is over (`POST /api/books/{yyyy-MM}/close`, billing feature,
managers only). Closed months lock the money dated in them, by the date the money moved:

- payments by `paidOn`, refunds by `refundedOn`, expenses by `spentOn`, teacher payouts by `paidOn`: none can be recorded
  or voided in a closed month (`month_closed`);
- the month's charges can no longer be generated, and their discounts can no longer change.

Collecting a closed month's charge, or paying a teacher for a closed month, with a later date is
still allowed; so a closed month's "collected" and "remaining" figures and its payroll statement
keep moving as old debts are paid. Its cash, expenses and profit do not.

Months close in order. The first close may be any month that is over and locks everything before
it too; after that only the next month (`not_next`), never one already closed (`already_closed`).
Only the latest closed month can be reopened (`POST /api/books/{yyyy-MM}/reopen` with a reason;
`not_last` otherwise). `GET /api/books` gives the latest closed month, the next one that can be
closed and the closed months (latest 24). Both actions are in the audit trail (`books`). In the
client: the "إقفال الشهور" tab under reports (managers).

A group's pay rule cannot start in a closed month (below), so closed months keep their payroll
statement's rules.

Every money write above checks the closed months and saves in one transaction that holds the
centre's `books` lock shared; closing and reopening hold it exclusive. So a month cannot close
between a write's check and its save: a write in flight finishes first, and a write that starts
during a close waits for it and then sees the month closed. Writes do not wait for each other.

### Centre locks

`CentreLocks` runs a piece of work in a database transaction that holds a named lock of the
request's centre (a SQL Server application lock, `educore/{name}/{centreId}`, released with the
transaction). The centre always comes from the tenant context, so centres never wait on each other.
Locks in use: `books` (shared for money writes, exclusive to close or reopen a month) and `staff`
(exclusive for staff changes). A lock not granted within `Locks:TimeoutMilliseconds` (10 seconds
by default) answers `409 busy` without doing anything.

## Expenses and profit

Feature `expenses` of the standard and full plans, off until the centre switches it on; managers only (employees get
403 even with it on). `POST /api/expenses` records an expense: category (rent `1`, staff
salaries `2`, utilities `3`, supplies `4`, marketing `5`, maintenance `6`, other `99`), amount in
piasters (up to 1,000,000 EGP), date (today in Egypt by default, never in the future) and a
description. Each gets a sequential number per centre; the recorder is the signed-in manager.

Expenses are never edited or deleted. `POST /api/expenses/{id}/void` cancels one with a reason;
it stays listed (`includeVoided=false` hides it) and stops counting. Both actions are in the
audit trail (`expenses`). `GET /api/expenses?from&to&category` lists newest first with the total
of the counting ones over the whole filter.

`GET /api/reports/profit?month=yyyy-MM` is money in and out by date: payments (not voided) dated
in the month, minus refunds and expenses (not voided) dated in the month, with expenses per category. This
differs from the monthly report's "collected", which is about the month's charges whenever paid.
Teacher payouts (below) dated in the month are subtracted too, on their own line.
In the client: "المصروفات" (menu) and the "صافي الربح" tab under reports.

`GET /api/reports/trend` (managers only, no parameters) is the last six months, oldest first and
ending with the current one, for the chart at the foot of the managers' home page. Each month has
the profit report's figures (`collectedPiasters` is cash received less refunds) and the attendance
records (`present` out of `recorded`; excused counts as recorded). A month with nothing is zeros. A
figure whose feature is off is `null` and leaves the net, so the net of a centre that switched
payroll off after paying teachers differs from the profit report's. The chart is plain HTML and CSS;
the same numbers are in a table for screen readers.

## Teacher payroll

Full-plan feature `teacher_payroll`, off until the centre switches it on; managers only.

- **Rules** (`GET /api/payroll/rules?month=yyyy-MM`, `PUT /api/payroll/rules/{groupId}`): of
  kind percentage of collected `1` (`percentBasisPoints`, 7000 = 70%), amount per session `2` or
  fixed monthly amount `3` (`amountPiasters`); `kind: null` means no rule. Rules are dated: a
  rule applies from its month (`from`, the first day of a month; this month by default, at most
  next month, never a closed month: `month_closed`) until the group's next change, so earlier
  months keep the rule they had. Setting a rule for a month that already has one replaces it.
  The list gives each group's rule as of the month (this month by default), the month it started
  (`from`) and the next change set ahead, if any (`nextChange`). Rules set before rules were
  dated start in January 2020.
- **Statement** (`GET /api/payroll?month=yyyy-MM`): for each group active in the month (a
  session or a charge), what its teacher is due under the rule in effect that month. "Collected" means the same as in
  the monthly report: paid towards the month's charges, whenever paid. Pay goes to the group's
  current teacher. Active groups without a rule are listed separately and count nothing.
- **Payouts** (`POST /api/payroll/payouts`, `GET /api/payroll/payouts?month&teacherId`): what was
  actually paid to a teacher for a month, which can differ from what is due (an advance, a
  remainder). Sequentially numbered, never edited or deleted; `POST .../{id}/void` cancels one
  with a reason. The statement shows due, paid and remaining per teacher.

Rules and payouts are in the audit trail (`payroll`). In the client: "مرتبات المدرسين" (menu); the
rules table follows the month chosen on the page, and a change saved there applies from that
month. When the current month is shown, a change can be set to start next month instead; the
current month then keeps its rule and lists the coming change.

A change set ahead can be cancelled before its month starts
(`DELETE /api/payroll/rules/{groupId}/{yyyy-MM}`, the month of the change; `out_of_range` for this
month or earlier, which are history). The rule before it then carries on, and the cancellation is
in the audit trail. In the client: "إلغاء التغيير" next to the coming change.

## Cancelled and make-up sessions

A `SessionChanges` row says that a group does not meet on a day its weekly schedule has
(`Cancelled`, with a reason), or meets once at another time (`MakeUp`, optionally standing in for a
cancelled date). Attendance itself stays in `GroupSessions`.

- `POST /api/groups/{id}/session-changes/cancel` (`date`, `reason`), `POST .../make-up` (`date`,
  `startTime`, `endTime`, `replacesDate`, `note`, `allowClash`), `DELETE .../{changeId}` and
  `GET .../{changeId}/messages` need the groups permission. All staff read
  `GET /api/session-changes?from=&to=&groupId=`; a teacher reads their own groups' at
  `GET /api/teacher/session-changes`.
- A day has one attendance sheet, so a cancellation covers the group's whole day and a make-up needs
  a day the group is otherwise free (or cancelled on). Dates run from 90 days back to a year ahead.
- Nothing is recorded on a cancelled day, by sheet or by card (`session_cancelled`), and a day
  somebody's attendance is on cannot be cancelled (`has_attendance`). Saving attendance holds the
  `sessions-{groupId}` lock shared and changing the group's sessions holds it exclusive. So absence
  counts and runs, and pay per session, leave cancelled days out with no rule of their own.
- A make-up while the teacher has another session is not saved: the answer lists the `clashes`, and
  sending `allowClash` saves it anyway.
- Pay per session counts a make-up once its attendance is saved. The payroll lines give
  `cancelledSessions` and `makeUpSessions` for the month.
- The messages are one per family (one number), telling the cancellation and its make-up together;
  staff open and send them one by one in WhatsApp. Nothing is stored about which were opened.

## Group seats and waiting lists

`Groups.Capacity` is how many students a group takes (1 to 1000, null for no limit). It may be set
below the students already there: nobody is removed, and nobody joins until there is room.

- Seats taken are the enrolments with no leaving date. `POST /api/groups/{id}/enrollments` into a
  full group is refused with 409 `group_full`. Enrolling holds the group's `seats-{groupId}` lock,
  so two requests cannot both take the last seat.
- `GET /api/groups/{id}/waiting` (all staff) lists who waits, first come first, each with the
  WhatsApp message saying that a seat is free. `POST` (`studentId`, `note`) and
  `DELETE .../{entryId}` need the students permission. A student joins the list when the group is
  full or somebody is already waiting; otherwise the answer is `has_seats`.
- An entry goes when the student is enrolled in the group (in the same transaction), archived, or
  taken off by hand. The order is not enforced: staff may enrol somebody else into a free seat.
- In the client the group page offers "تسجيل" and "واتساب" for the first in line once a seat is
  free, and enrolling into a full group, there or on the student's page, offers the list instead.

## Alerts

The bell in the top bar tells the centre's staff what needs attention now. Nothing runs in the
background: `GET /api/alerts` works the alerts out when asked (one set per centre, kept in memory
for `Alerts:CacheSeconds`) and then leaves out what the person may not see or has dismissed.
Teachers and the platform site have no bell.

| Kind | Shown when | Who | Opens |
| --- | --- | --- | --- |
| `absences` | students missed N sessions in a row without an excuse this month (the absence report's own rule) | staff, `attendance` feature | `/reports/absences?consecutive=N` |
| `money_due` | after day X, something is left of this month's charges | staff, `billing` feature | `/reports/overdue` |
| `groups` | groups are full or have at most 2 seats left | staff | the group, or `/groups` |
| `limits` | students, groups or staff accounts reached 80%, 90% or 100% of the centre's limit | managers | `/settings?tab=limits` |

- N (2 to 10, default 3) and X (1 to 28, default 10) are `Centres.AlertAbsencesInARow` and
  `AlertDueAfterDay`, null for the default. Managers change them with `PUT /api/alerts/settings`
  (settings tab "التنبيهات").
- `POST /api/alerts/{kind}/dismiss` with the `version` the person saw hides it for that person only
  (`AlertDismissals`) until something new is in it: another student or a longer run, another group
  or one that filled up, a higher band of a limit. What is due is dismissed for the whole month.
  A version that has changed since is not dismissed. What went away is forgotten, so it is new if it
  comes back.

## Exams

Feature `exams` of the standard and full plans, off until the centre switches it on. Managers and employees set exams
and enter marks; only managers delete an exam.

- **Exams** (`GET /api/exams?groupId`, `POST /api/exams`, `PUT/DELETE /api/exams/{id}`): one per
  group and day, with a title and a full mark (up to 1000, two decimals at most). The group must
  be active and can't be changed later. An exam can be set up to a year ahead.
- **Marks sheet** (`GET /api/exams/{id}`, `PUT /api/exams/{id}/results`): one row per student who
  was in the group on the exam day, plus anyone already marked. Each student gets a mark (0 to the
  full mark) or an absence; saving replaces the sheet, so students left out lose their result.
  Marks wait until the exam day. The full mark can't go below a recorded mark.
  Two people saving the same sheet at the same moment don't fail: the later save is retried on
  top of the earlier one (as attendance sheets are), and after three collisions it answers
  `409 busy`.
- **Per student** (`GET /api/students/{id}/exams`): results newest first; shown on the student
  page.

The list shows how many sat it, how many were absent and the average of those who sat it. Exam
changes and saved sheets are in the audit trail (`exams`). In the client: "الامتحانات" (menu).

## Backups and data export

The hosting keeps no backups, so the application makes its own downloads. Nothing is kept on the
web server: each file is built in a temporary file that is deleted when the download ends.

- **Centre data export** (managers, *Settings → نسخة من البيانات*, `POST /api/export`): a ZIP with
  one CSV file per table the centre owns (students, teachers, groups, schedules, enrolments,
  sessions, attendance, charges, payments, expenses, payroll, exams and results, catalogue,
  branding) and its audit trail. UTF-8 with a BOM so Excel shows Arabic; text that a spreadsheet
  would run as a formula is prefixed with an apostrophe. Only the request's centre is read; what the
  platform bills the centre, its limits and features, image bytes and accounts are left out.
- **Platform backup** (platform super admins, *Platform settings*, `POST /api/platform/backup`):
  every table of the database, as JSON lines per table, plus `manifest.json` with the row counts,
  the app version and the migration the schema is at. Any platform admin sees when the last one was
  taken (`GET /api/platform/backup`); the centres list warns after 7 days without one.
- Both are recorded in the audit trail and limited to `Security:ExportsPerHour` (default 5) per user
  and host.


### List exports to Excel

Each list page has a **تصدير Excel** button (`POST <list endpoint>/export` with the list's own query
string): students, payments, charges, overdue, absences, expenses, payroll and the audit log. The
server runs the list's own query with every matching row (up to 50,000; more is refused with
`errors.rows = ["too_many"]`) and returns `<list>-<centre slug>-<yyyy-mm-dd>.csv`: UTF-8 with a BOM,
commas, money in pounds with two decimals, dates as dd/mm/yyyy, Arabic names for methods,
categories and actions, and phones written as `="0100…"` so Excel keeps the leading zero.
Money lists (payments, charges, overdue, expenses, payroll, audit) are for managers; each export
follows its page's feature, is recorded in the audit trail (list, filters, rows) and counts toward
`Security:ListExportsPerHour` (60 an hour per user).

### Monthly WhatsApp reminders

**التقارير ← التذكيرات** (`/reports/reminders`, managers and employees, while billing is on) is the
list to go through each month. `GET /api/reminders?month=yyyy-MM` returns everyone who owes money on
charges up to that month, largest amount first. A row is a family: students whose guardian (or, when
the guardian has no mobile, whose own phone) has the same WhatsApp number. Families without a mobile
are listed to be called.

- `POST /api/reminders?month=…` with `{ studentId, seenReminderId }` builds one message for the
  family from the centre's wording, with the total owed at that moment, and records it in
  `GuardianReminders` (month, number, amount, who, when, and the students). The system only opens
  WhatsApp, so the page says it was opened, not that the message was sent.
- `seenReminderId` is the latest reminder the page showed. When a colleague reminded the family
  since, the answer is `errors.reminder = ["already_reminded"]` and nothing is opened.
- `DELETE /api/reminders/{id}` takes a reminder back within a minute, by the person who opened it
  (`undo_closed` otherwise).
- The WhatsApp button on a student's page and on the overdue list is logged there too, under the
  current month, for that student only: a family stays on the list until every student who owes was
  named in a reminder (`students[].reminded`). The log is the record; only that button also writes
  to the audit trail.

### Report link for the guardian

**إرسال لولي الأمر** on a student's monthly report makes a link and opens WhatsApp with it typed in.
The guardian opens `/r/{token}` on the centre's own address, without an account, and sees that
student's report for that month only.

- `POST /api/students/{id}/report-links?month=yyyy-MM` (staff) answers with the message and the
  number; a student without a guardian's mobile is refused (`no_mobile`) and no link is made.
- `GET /api/students/{id}/report-links` and `DELETE …/{linkId}` (managers) list the open links and
  stop one, from the student's page.
- `GET /api/shared-reports/{token}` (anonymous) returns the report without any ids. An unknown,
  stopped, expired or other centre's token all answer the same 404.
- The token is 32 random bytes and works for 30 days (`ReportLinkService.DaysOpen`). The report is
  the live one, not a copy: a later payment shows in it. Every press makes a new link.
- The page and its data are `no-store`, `noindex` and `Referrer-Policy: no-referrer`, and rate
  limited by `Security:SharedReportsPerMinute`.

### Setup checklist

Managers see **ابدأ تجهيز السنتر** on the home page while a step is missing: grades, subjects, an
active teacher, an active group with a schedule, a current enrollment, a logo or colour, and (only
while billing is on) the WhatsApp reminder wording saved at least once, the default included.
`GET /api/setup` returns the steps of the current centre (managers only; active rows only), and
`POST /api/setup/hide` hides the card for the whole centre (`Centres.SetupChecklistHiddenAtUtc`)
once the grades, subjects, a teacher and a scheduled group exist; earlier it answers
`errors.steps = ["not_ready"]`. Each step links to where it is done; settings tabs open from the
address (`/settings?tab=catalog|branding|reminders`).

### Importing students

Managers add many students at once from **الطلاب ← استيراد من ملف** (`/students/import`):

1. `GET /api/students/import/template` gives the template: UTF-8 with a BOM, columns
   `الاسم, الصف, موبايل الطالب, اسم ولي الأمر, موبايل ولي الأمر, ملاحظات` (only the first two
   are required; the export's own headers are accepted too).
2. `POST /api/students/import/preview` (multipart `file`, at most 1 MB and 2,000 rows) reads the
   file on the server: UTF-8 with or without a BOM, UTF-16, or Windows-1256; comma, semicolon or
   tab; Arabic digits in phones; an Excel-dropped leading zero is restored. Every row is checked
   as one new student is (name, phones, an active grade matched by name within the centre), and
   flagged as a possible repeat of a student of the centre or of an earlier row (same own phone,
   or the same name spelled loosely). It returns the rows, the unknown grade names, the room left
   under the students limit and a `token` naming the exact file.
3. `POST /api/students/import` (multipart `file`, `token`, `rows` as comma-separated row numbers)
   saves the chosen rows in one transaction: refused whole when the file differs from the
   preview (`file: changed`), a chosen row has errors (`rows: has_errors`) or the limit would be
   passed (409 with the limit message). Each student is audited as `students.student_created`,
   plus one `students.students_imported` entry with the count and file name.

### Restoring a backup

Restore runs from a shell on a trusted machine, never over HTTP. Use the app version that took the
backup (`appVersion` in the manifest); the database must be new and empty:

```
dotnet run --project src/EduCore.Api -- restore-backup C:\backups\educore-backup-2026-12-24-0930.zip --connection "Server=(localdb)\EduCore;Database=EduCore_Restored;Trusted_Connection=True;TrustServerCertificate=True"
```

It migrates the database, checks that it is at the backup's migration and holds no centre or user,
then loads every table in one transaction (ids kept, links checked at the end) and compares the row
counts with the manifest. On any error nothing is changed. Without `--connection` it uses
`ConnectionStrings:EduCore`. To put a restored database live, publish it to the hosting with the
host's own database tools and point the connection string at it.

## Deployment

### Automatic deployment

`.github/workflows/deploy.yml` runs on every push to `main` (and by hand from the Actions tab,
which also redeploys an older commit to roll back). It runs the client and API tests against a
throw-away SQL Server, publishes with the commit as the version, then uploads over FTPS to the
platform admin site (it applies migrations at start-up) and then to the centre site. Each upload
puts `app_offline.htm` up first, never touches `appsettings.Production.json` or `logs/`, and waits
until `/api/health` answers `ok` with the pushed commit; if a site does not come back, the run
fails and the next site is left alone. Failing tests deploy nothing.

The build is published for `win-x86` (framework-dependent) and keeps `runtimes/`, where the SQL
Client's native Windows libraries live. On MonsterASP the FTP account opens one level above the
site: the site's document root is `wwwroot/`, so the app files go there and the Angular files end
up in `wwwroot/wwwroot/`. Old Angular files that are no longer in the build are deleted from
`wwwroot/wwwroot/` on each upload (centre logos and pictures are kept in the database, not there);
nothing else on the site is deleted.

Repository secrets (Settings > Secrets and variables > Actions); until they are all set, the
workflow only tests:

| Secret | Value |
| --- | --- |
| `ADMIN_FTP_HOST`, `ADMIN_FTP_USER`, `ADMIN_FTP_PASSWORD` | FTP account of the platform admin site |
| `CENTRE_FTP_HOST`, `CENTRE_FTP_USER`, `CENTRE_FTP_PASSWORD` | FTP account of the centre site |
| `ADMIN_SITE_URL`, `CENTRE_SITE_URL` | `https://...` address of each site |

`GET /api/health` reports `version` (`1.0.0+<commit>`), so the running build can be checked.

### Manual release

A release can also be built locally and copied to the host by hand.

```powershell
powershell -ExecutionPolicy Bypass -File scripts/publish.ps1
```

This builds the client, publishes the API in Release (`hostingModel="inprocess"` in the generated
`web.config`) and writes to `artifacts/` (ignored by git):

| Output | Use |
| --- | --- |
| `artifacts/publish/` | the site files, without `appsettings.Development.json` |
| `artifacts/educore-<commit>.zip` | the same, zipped for upload |
| `artifacts/educore-schema.sql` | idempotent schema script: safe to run on a new or an existing database |

Settings on the host (environment variables; never in a committed file):

| Variable | Value |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ConnectionStrings__EduCore` | the host's SQL Server connection string |
| `Platform__Hosts__0` | host name of the platform admin site |
| `Database__MigrateOnStartup` | `true` to apply migrations at start-up when the host has no shell; otherwise run `educore-schema.sql` |
| `Bootstrap__PlatformAdmin__Email`, `__Password`, `__FullName` | first platform admin only (below) |

First start of a new installation:

1. Create the database and apply the schema (the script, or `Database__MigrateOnStartup=true`).
2. Set the three `Bootstrap__PlatformAdmin__*` variables and start the site. If no platform admin
   exists yet, one is created and the log says so; the password is never logged. Once an admin
   exists the settings do nothing, so a value left behind cannot create a second one. If
   migrations are still pending, the bootstrap waits for the next start.
3. Remove the bootstrap variables, sign in on the platform host, change the password (`/password`),
   then create the first centre with its domain and manager.

Every response carries hardening headers (`Security/SecurityHeadersMiddleware.cs`): a Content
Security Policy that allows scripts only from the site itself and no framing, `nosniff`,
`X-Frame-Options: DENY`, `Referrer-Policy` and `Permissions-Policy`; outside Development also HSTS
and HTTPS redirection. The client build has no inline script (`inlineCritical` is off) so the
policy holds. Uploaded images are checked by their content (PNG, JPEG or WebP only), and the
database keeps everything, the data-protection keys included, so the site folder holds no state.

Backups: the database is the only state. On a host without automatic backups, export it
regularly from the host's control panel and before every upgrade.

## Tests

```bash
dotnet test                          # API + database tests
cd client && npx ng test --watch=false
```

The .NET integration tests create a temporary database `EduCore_Test_<guid>` on `(localdb)\EduCore`,
apply the migrations, and drop it afterwards. To use another server, set `EDUCORE_TEST_SQLSERVER`
to a connection string without a database name.
