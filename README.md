# Spences API (.NET 10)

Implements `API-DOCUMENT.md`: OTP login, records (every form), items (vehicles, flats, family, children) and menus.

## Architecture

```
src/CoreAPI.Domain          entities only (User, OtpCode, RecordEntry, Item, MenuEntry)
src/CoreAPI.Application     use cases, no web or database-provider code
    Features/{Auth,Records,Items,Menus}   DTOs + service per feature
    Forms/                  catalog.json -> FormCatalog (key -> form) + FormValidator (one engine for all 70 forms)
    Common/                 Result<T>/Error (no exceptions for expected failures), RawJson, Patterns, Text, Mask
    Abstractions/           IAppDbContext, ICurrentUser, ISmsSender, ITokenService, ISecretHasher
src/CoreAPI.Infrastructure  EF Core (SQLite) + migrations, JWT, HMAC hasher, SMS sender, OTP cleanup job
src/CoreAPI.Api             controllers (thin), middleware, auth cookie, rate limiting, Serilog, Program.cs
tests/CoreAPI.Tests         validator + catalog tests
tools/generate-catalog.mjs  builds catalog.json from the React app's form definitions
```

Dependencies point inward: Api -> Infrastructure -> Application -> Domain.

## Run

```bash
cd src/CoreAPI.Api
dotnet user-secrets set Jwt:Key "<32+ random chars>"     # already set for this machine; prod: env var Jwt__Key
dotnet run --launch-profile http                         # http://127.0.0.1:5100, creates Data/app.db
```
Frontend: `FrontEnd/Home/.env.local` has `VITE_API_URL=http://127.0.0.1:5100`; `npm run dev` proxies `/api` to it (same origin, no CORS).
In Development the OTP is printed in the API log. Logs: console + `logs/api-YYYY-MM-DD.log` (14 days).

## Commands

```bash
dotnet test                                                    # unit tests
node tools/generate-catalog.mjs ../FrontEnd/Home               # after changing the app's forms
dotnet dotnet-ef migrations add <Name> -p src/CoreAPI.Infrastructure -s src/CoreAPI.Api -o Persistence/Migrations
```

## Email OTP (free)

The OTP is emailed through any SMTP server. With no `Smtp:Host` set, Development prints the code in the API log instead.
Set the server (Gmail needs 2-step verification and an *app password*; Brevo gives SMTP credentials in its dashboard):
```bash
cd src/CoreAPI.Api
dotnet user-secrets set "Smtp:Host" "smtp.gmail.com"          # or smtp-relay.brevo.com
dotnet user-secrets set "Smtp:From" "you@gmail.com"
dotnet user-secrets set "Smtp:Username" "you@gmail.com"
dotnet user-secrets set "Smtp:Password" "<app password / SMTP key>"
```
Restart the API. In production use the same settings as environment variables (`Smtp__Host`, ...).

## SQL Server script

`database/SpencesDb.sql` is a complete SQL Server schema: tables, indexes, functions, views and stored procedures. It can be run again safely.
Run it in SSMS / Azure Data Studio, or: `sqlcmd -S <server> -E -i database/SpencesDb.sql`.
The API currently stores data in SQLite through EF Core; the script is the SQL Server version of the same model (it is not used by the API until the data layer is pointed at SQL Server).

## Differences from API-DOCUMENT.md

- `PUT` / `DELETE /api/items/{id}` also need `?menu={menuId}` because ids such as `m-self` exist in two menus (medical and insurance).
- Items for the default vehicles, flats, family and children are created for each user at registration.
- `POST /api/menus` accepts an optional `id` (`custom-<digits>`) so the app can keep the id it already uses as the records key.
- Unknown form keys are rejected (400); fields the form does not define are dropped before saving.

## Before production

SMTP settings (or another `IOtpSender`), HTTPS reverse proxy serving app and `/api`, `Jwt__Key` from a vault, pictures in blob storage, a shared DB instead of SQLite if you run more than one instance.


cd /home/sandy/Project/Spences/CoreAPI/src/CoreAPI.Api



