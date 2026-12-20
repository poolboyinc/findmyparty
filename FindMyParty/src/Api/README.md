# FindMyParty API

One service, one Postgres database. It replaces the Identity, Parties and Bookings
services, the YARP gateway, RabbitMQ and Redis. Routes are unchanged
(`/api/auth`, `/api/users`, `/api/hosts`, `/api/parties`, `/api/bookings`, `/health`),
so the mobile app talks to it as before.

## Run locally

    docker compose up --build        # API on :8080, Postgres on :5432

or, with your own Postgres:

    cd FindMyParty.Api && ASPNETCORE_ENVIRONMENT=Development dotnet run

## Test

    ./run-tests.sh                   # needs Docker; starts a throwaway Postgres

## Settings (environment variables)

| Variable | Needed | What it is |
|---|---|---|
| `ConnectionStrings__DefaultConnection` | yes | Postgres connection string |
| `Jwt__Key` | yes | Long random string (32+ characters). The service refuses to start without it, or with the development key outside development. |
| `Google__ClientId` | for Google sign-in | iOS OAuth client id |
| `Apple__BundleId` | for Apple sign-in | Defaults to `com.fmpglobalinc.findmyparty` |
| `Apple__TeamId`, `Apple__KeyId`, `Apple__PrivateKey`, `Apple__ClientId` | for Apple token revocation | A Sign in with Apple key from the Apple developer account: team id, key id and the `.p8` file's contents (PEM; `\n` for newlines is fine). `ClientId` defaults to the bundle id. With them the API exchanges the app's authorization code at sign-in and revokes it when the account is deleted, as Apple requires; without them both steps are skipped (logged). The kept refresh token is encrypted with a key derived from `Jwt__Key`. |
| `Sentry__Dsn` | no | Error reports go to Sentry when set (no personal data sent); nothing is sent without it. `Sentry__TracesSampleRate` (default 0) for performance traces. |
| `Legal__ContactEmail`, `Legal__OperatorName` | recommended | The address and operator name on `/privacy`, `/terms` and `/support` (defaults `support@findmyparty.app`, `FindMyParty`). |
| `Storage__ServiceUrl`, `Storage__AccessKey`, `Storage__SecretKey`, `Storage__Bucket`, `Storage__PublicBaseUrl` | for image uploads | Any S3-compatible bucket. Without them the API runs and image uploads answer 503. |
| `Bootstrap__AdminEmail` | once | Register in the app first, set this to that email (several: comma-separated), restart: the account becomes Admin at start-up. Also where new reports are mailed when mail is set up. |
| `RateLimits__AuthPerMinute`, `RateLimits__GeneralPerMinute` | no | Default 10 and 240. Sign-up, Google/Apple sign-in and reset mails: per address; login: per address and account; refresh and sign-out: only the general limit. |
| `Public__BaseUrl` | yes in Production | The API's public address, used in mails and share links (`/p`, `/v`, `/r`, `/g`, `/i`, `/reset`). Production refuses to start without it; elsewhere the request's own host is used. |
| `App__Scheme`, `Share__AppStoreUrl` | no | The app's URL scheme (default `findmypartymobileapp`) and an App Store link shown on share pages (hidden while empty). |
| `Email__ApiKey`, `Email__From`, `Email__BaseUrl` | for mail | A Resend-compatible API (password reset). Without a key, mails are only written to the log. |
| `Push__Enabled`, `Push__AccessToken` | no | Pushes go through Expo's push service (on by default; the access token only if Expo push security is switched on). |
| `Bookings__DefaultHoldMinutes`, `Door__OfflineWindowMinutes` | no | Default 90 and 15 |
| `Signs__FacadeWeekly`, `Signs__HologramWeekly`, `Signs__TonightSlot`, `Signs__TonightSlotsPerNight` | no | Sign prices in euros (40, 90, 15) and tonight slots per city (2) |
| `Seed__Demo`, `Seed__OwnerEmail`, `Seed__OwnerHistory`, `Seed__DoorPassword` | demo only | Demo city; the owner's account runs Monkey and gets nights, Glow, friends and a recap; a password for the two demo door logins (`monkey-door1`, `monkey-door2`). |
| `Database__ResetIfMismatched` | never in Production | A database with newer migrations than this build (a rollback) starts as it is, with a warning. One made by a replaced line of migrations stops the start; outside Production, this set to `true` drops every table and builds it again. Production refuses the reset. |

### Images on Cloudflare R2

    Storage__ServiceUrl    = https://<account-id>.r2.cloudflarestorage.com
    Storage__AccessKey     = <R2 API token access key id>
    Storage__SecretKey     = <R2 API token secret>
    Storage__Bucket        = findmyparty-images
    Storage__PublicBaseUrl = https://<your public bucket domain>      # r2.dev URL or a custom domain

## Deploy on Railway

1. Add a Postgres database to the project.
2. Create one service from this repo with root directory `FindMyParty/src/Api/FindMyParty.Api` (it has a Dockerfile).
3. Set the variables above. `ConnectionStrings__DefaultConnection` in Npgsql form:
   `Host=<host>;Port=<port>;Database=<db>;Username=<user>;Password=<password>`.
4. Give the service the public domain the app uses, then remove the old Identity, Parties,
   Bookings and gateway services, RabbitMQ and Redis.

The database schema is created on first start. Data from the old three databases is not migrated.

## Hosts: applications and party review

- `POST /api/host-applications` (signed in): apply to host one venue. `GET /api/host-applications/mine`: the latest one (204 when none).
  Admins get a `host_application_filed` push (and a mail to `Bootstrap__AdminEmail` when mail is set up).
- Admin: `GET /api/admin/host-applications?status=pending|approved|rejected`, `POST …/{id}/approve` (body `{ claimVenueId? }`:
  hand a demo venue over instead of making a new one) and `POST …/{id}/reject` (body `{ reason }`). Approving adds the Host role
  to the applicant's own account. A claimed demo venue loses its demo parties, signs, perk switches and door logins, and the
  demo refresh never touches it again.
- Admin: `GET /api/admin/users?q=` finds someone to onboard by hand with `POST /api/hosts/{userId}`.
- A new host's first two parties wait for review: publishing sets status `InReview` (seen by the host and admins only).
  Admin: `GET /api/admin/parties/review`, `POST /api/admin/parties/{id}/approve`, `POST /api/admin/parties/{id}/reject` (body `{ reason }`).
  Admins and demo hosts are never held; hosts who were live before this existed count as already approved (migration `HostApplications`).

## Pages

`/privacy`, `/terms` and `/support` are the legal pages App Store Connect links to (text in `Legal/LegalText.cs`, a draft to be reviewed with a lawyer).

## Database changes

    cd FindMyParty.Api
    ASPNETCORE_ENVIRONMENT=Development dotnet ef migrations add <Name> -o Data/Migrations
