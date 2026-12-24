# Run FleetSync on your computer with your own Supabase database

This guide is for anyone new to the project. By the end, the FleetSync API and web app run on your computer, using a
free Supabase database that only **you** use.

**Why your own database?** You can create test orders, trips and reports, and apply migrations from your feature
branch, without changing anything for the rest of the team. The team's **shared** Supabase database is different: it
gets migrations only from `main`, applied by Thamod, Senuth or Prasad
([supabase-database.md](supabase-database.md)). Never point this guide's steps at the shared database.

It takes about 30 minutes the first time.

---

## What you will set up

```
Browser ──► Web app (React, http://localhost:5173)
               │  calls /api/… (Vite forwards it)
               ▼
            API (.NET, http://localhost:5215)
               │  connection string kept in User Secrets
               ▼
            Your Supabase project (PostgreSQL in the cloud)
```

- **Supabase** is used only as a PostgreSQL database. FleetSync does its own sign-in.
- **User Secrets** is a file on your computer (outside the repo) where .NET keeps passwords, so they never get
  committed by mistake.
- **Migrations** are the scripts that create the tables. Each FleetSync module has its own set.

---

## Step 1 — Install the tools

Install these once. After installing, **close and reopen** your terminal so it finds them.

| Tool | Version | Check it with |
|---|---|---|
| [Git](https://git-scm.com/downloads) | any recent | `git --version` |
| [.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) | 10.0 | `dotnet --version` → `10.0.…` |
| [Node.js](https://nodejs.org/) | 24.x | `node --version` → `v24.…` |
| EF Core tools | 10.x | `dotnet ef --version` |

Install the EF Core tools (used to apply migrations) with:

```powershell
dotnet tool install --global dotnet-ef
```

If it says the tool is already installed, run `dotnet tool update --global dotnet-ef` instead.

> **Which terminal?** The commands below are for **PowerShell** (Windows). Where Git Bash (or macOS/Linux) differs,
> it is shown separately. Run every command from the **repository root folder** (the `fleetsync` folder that has
> `package.json` in it) unless a step says otherwise.

---

## Step 2 — Get the code and install packages

```powershell
git clone https://github.com/devSync22/fleetsync.git
cd fleetsync
npm install
dotnet restore apps/api/FleetSync.slnx
```

`npm install` downloads the web app's packages; `dotnet restore` downloads the API's. Both take a few minutes the first
time.

---

## Step 3 — Create your Supabase project

1. Go to [supabase.com](https://supabase.com) and sign in (a GitHub account works).
2. Click **New project**.
3. Fill in:
   - **Name**: e.g. `fleetsync-yourname`
   - **Database password**: click **Generate a password**, then **copy it somewhere safe now**. You need it in
     Step 4, and Supabase won't show it again (you can only reset it).
   - **Region**: the closest one, e.g. *Southeast Asia (Singapore)* or *South Asia (Mumbai)*.
4. Click **Create new project** and wait 1–2 minutes until it is ready.

### Copy the connection details

1. In your project, click **Connect** (top of the page).
2. Choose the **Session pooler** tab. (Not "Direct connection": it needs IPv6, which most home networks don't have.
   Not "Transaction pooler": it breaks migrations.)
3. Note these values from the connection string it shows:

| Setting | Looks like |
|---|---|
| Host | `aws-0-ap-southeast-1.pooler.supabase.com` |
| Port | `5432` |
| Database | `postgres` |
| User | `postgres.abcdefghijklmnop` (with your project ref after the dot) |
| Password | the database password you saved |

### Turn off the Data API (recommended)

FleetSync never uses Supabase's public REST API. Under **Project Settings → Data API**, turn it off so nobody can
read your tables with the public key.

---

## Step 4 — Save your secrets in User Secrets

Build your connection string by putting your values into this template (one line, no spaces around `=`):

```
Host=<host>;Port=5432;Database=postgres;Username=<user>;Password=<password>;SSL Mode=Require;Maximum Pool Size=10
```

Example (made-up values):

```
Host=aws-0-ap-southeast-1.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.abcdefghijklmnop;Password=Xy7#kq2Lm9;SSL Mode=Require;Maximum Pool Size=10
```

> If your password contains `;` or `=`, wrap it in single quotes: `Password='p;ss=word'`.

Now save three secrets. Keep the double quotes.

```powershell
# 1. Your database (paste your own connection string)
dotnet user-secrets set "ConnectionStrings:FleetSyncDatabase" "<your connection string>" --project apps/api/src/FleetSync.Api

# 2. The key the API signs sign-in tokens with (any random text of 32+ characters; the API won't start without it)
dotnet user-secrets set "Auth:Jwt:SigningKey" "<a long random string, at least 32 characters>" --project apps/api/src/FleetSync.Api

# 3. A password for the six test accounts the API creates for you (choose your own strong password)
dotnet user-secrets set "Auth:DevTestAccounts:Password" "<a password you will remember>" --project apps/api/src/FleetSync.Api
```

To make a random signing key in PowerShell:

```powershell
[Convert]::ToBase64String((1..48 | ForEach-Object { Get-Random -Maximum 256 }))
```

(Git Bash: `openssl rand -base64 48`.)

Check that all three are saved (this prints your password, so don't share your screen while running it):

```powershell
dotnet user-secrets list --project apps/api/src/FleetSync.Api
```

> **Never** put the connection string or these passwords in `appsettings.json`, a `.http` file, a commit, a PR or a
> chat message. User Secrets lives outside the repository, so it can't be committed by accident.

---

## Step 5 — Create the tables (apply the migrations)

The migration tool can't read User Secrets, so you give it the connection string for **this terminal window only**.

### PowerShell

```powershell
# Paste the same connection string as in Step 4
$env:ConnectionStrings__FleetSyncDatabase = "<your connection string>"

$api = "apps/api/src/FleetSync.Api"
$migrations = @(
  @{ Project = "apps/api/src/FleetSync.Infrastructure";                       Context = "FleetSyncDbContext" },
  @{ Project = "apps/api/src/Modules/Auth/FleetSync.Modules.Auth";            Context = "AuthDbContext" },
  @{ Project = "apps/api/src/Modules/Notifications/FleetSync.Modules.Notifications"; Context = "NotificationsDbContext" },
  @{ Project = "apps/api/src/Modules/Chat/FleetSync.Modules.Chat";            Context = "ChatDbContext" },
  @{ Project = "apps/api/src/Modules/Orders/FleetSync.Modules.Orders";        Context = "OrdersDbContext" },
  @{ Project = "apps/api/src/Modules/Fleet/FleetSync.Modules.Fleet";          Context = "FleetDbContext" },
  @{ Project = "apps/api/src/Modules/Trips/FleetSync.Modules.Trips";          Context = "TripsDbContext" },
  @{ Project = "apps/api/src/Modules/Reports/FleetSync.Modules.Reports";      Context = "ReportsDbContext" },
  @{ Project = "apps/api/src/Modules/Payments/FleetSync.Modules.Payments";    Context = "PaymentsDbContext" },
  @{ Project = "apps/api/src/Modules/Email/FleetSync.Modules.Email";          Context = "EmailDbContext" }
)
foreach ($m in $migrations) {
  Write-Host "== $($m.Context)"
  dotnet ef database update --project $m.Project --startup-project $api --context $m.Context
}

# Forget the connection string again
Remove-Item Env:ConnectionStrings__FleetSyncDatabase
```

### Git Bash / macOS / Linux

```bash
export ConnectionStrings__FleetSyncDatabase="<your connection string>"

api=apps/api/src/FleetSync.Api
for pair in \
  "apps/api/src/FleetSync.Infrastructure FleetSyncDbContext" \
  "apps/api/src/Modules/Auth/FleetSync.Modules.Auth AuthDbContext" \
  "apps/api/src/Modules/Notifications/FleetSync.Modules.Notifications NotificationsDbContext" \
  "apps/api/src/Modules/Chat/FleetSync.Modules.Chat ChatDbContext" \
  "apps/api/src/Modules/Orders/FleetSync.Modules.Orders OrdersDbContext" \
  "apps/api/src/Modules/Fleet/FleetSync.Modules.Fleet FleetDbContext" \
  "apps/api/src/Modules/Trips/FleetSync.Modules.Trips TripsDbContext" \
  "apps/api/src/Modules/Reports/FleetSync.Modules.Reports ReportsDbContext" \
  "apps/api/src/Modules/Payments/FleetSync.Modules.Payments PaymentsDbContext" \
  "apps/api/src/Modules/Email/FleetSync.Modules.Email EmailDbContext"; do
  set -- $pair
  echo "== $2"
  dotnet ef database update --project "$1" --startup-project "$api" --context "$2"
done

unset ConnectionStrings__FleetSyncDatabase
```

Each module prints `Applying migration '…'` lines and ends with `Done.`. The first run builds the API, so it takes a
few minutes.

> **Your branch has a module this list doesn't?** If `git pull` brings a new module, the API's log or this step will
> fail with a "context not found" or "relation does not exist" error. Look in
> [database-migrations.md](database-migrations.md) for the current list of modules and their contexts.

---

## Step 6 — Start the API

Open a terminal in the repository root and run:

```powershell
npm run dev:api
```

This is a shortcut for `dotnet run --project apps/api/src/FleetSync.Api --launch-profile http`.

**Testing the mobile app on your phone too?** Run `npm run dev:api:lan` instead. It does the same, but also listens on
your Wi-Fi address so the phone can reach the API (see `apps/mobile/.env.example`). If Windows asks, allow `dotnet`
on **Private networks**.

Leave this window open: the API runs as long as it is open. Wait until you see `Now listening on: http://localhost:5215`.

The first start also fills your database with **development data**: sample vehicles, orders and trips, plus the six
test accounts (Step 8).

**Check it works:** open <http://localhost:5215/health/ready> in your browser. It should say **Healthy**.

The interactive API reference is at <http://localhost:5215/scalar> (Development only).

---

## Step 7 — Start the web app

Open a **second** terminal in the repository root and run:

```powershell
npm run dev:web
```

Wait for `Local: http://localhost:5173/`, then open <http://localhost:5173>.

The web app sends every `/api/…` request to the API on port 5215 for you, so there's nothing to configure.

---

## Step 8 — Sign in

The API created one account per role, all with the password you chose in Step 4 (secret 3):

| Role | Email | Use it on |
|---|---|---|
| Operational Coordinator | `coordinator@fleetsync.local` | Web |
| Customer | `customer@fleetsync.local` | Web |
| Fleet Administrator | `admin@fleetsync.local` | Web |
| Fleet Owner | `owner@fleetsync.local` | Web |
| Driver | `driver@fleetsync.local` | Mobile app |
| Mechanic | `mechanic@fleetsync.local` | Mobile app |

Five wrong passwords lock an account for 15 minutes.

Emails (verify, reset password, activation) aren't really sent in Development. They are saved as files in
`apps/api/src/FleetSync.Api/App_Data/dev-emails/`. Open the newest one to copy a link.

---

## Every day after this

You only do Steps 1–5 once. On a normal day:

1. `git pull` (or switch to your branch).
2. If the pull brought new migrations, repeat **Step 5** (it only applies the new ones).
3. Terminal 1: `npm run dev:api` (or `npm run dev:api:lan` when you also test on your phone)
4. Terminal 2: `npm run dev:web`
5. Open <http://localhost:5173>.

To stop either one, click its terminal and press **Ctrl + C**.

> If `git pull` changed `package.json` or `package-lock.json`, run `npm install` again first.

---

## When something goes wrong

| What you see | What it means / what to do |
|---|---|
| `Database connection string is missing` when the API starts | Secret 1 isn't saved. Repeat Step 4 and check with `dotnet user-secrets list`. |
| API stops at start with a JWT / signing key error | Secret 2 is missing or shorter than 32 characters. |
| `/health/ready` says **Unhealthy**, or `password authentication failed` | Wrong host, user (`postgres.<project-ref>`, with the dot part) or password. Copy them again from **Connect → Session pooler**. Forgot the password? Reset it in **Project Settings → Database** and update secret 1. |
| `Failed to connect to 127.0.0.1:5432` during Step 5 | The tool didn't get your connection string. Set `$env:ConnectionStrings__FleetSyncDatabase` in the **same** window, then run the commands again. |
| `No such host is known` / timeout | You used the "Direct connection" host. Use the **Session pooler** host. |
| `relation "…" does not exist` in the API log or on a page | A migration is missing. Repeat Step 5. |
| `dotnet ef` is not recognised | Run `dotnet tool install --global dotnet-ef`, then close and reopen the terminal. |
| The web page shows "Couldn't load…" everywhere | The API isn't running, or stopped with an error. Look at terminal 1. |
| `Port 5173 is in use` or `address already in use` (5215) | An old copy is still running. Close the other terminal, or end the `dotnet` / `node` process in Task Manager. |
| Build error `file is locked by FleetSync.Api` | The API is running while you build or migrate. Stop it with Ctrl + C first. |
| Sign-in says the account is locked | Wait 15 minutes, or use another test account. |
| Supabase project shows **Paused** | Free projects pause after a week without use. Open the project in Supabase and click **Restore**. |

---

## Safety rules (please read)

- This database is **yours**. Don't share its password, and don't commit it anywhere.
- **Never** run Step 5 against the team's shared Supabase database. Only Thamod, Senuth or Prasad apply migrations
  there, and only from `main`.
- Don't run the integration tests against Supabase. They refuse to (the database must be named `fleetsync_test`); use
  the local Docker database in [database-testing.md](database-testing.md).
- Supabase is only for development. Production uses Azure Database for PostgreSQL.

## Related guides

- [supabase-database.md](supabase-database.md) — the team's shared Supabase database
- [database-migrations.md](database-migrations.md) — modules, contexts and creating migrations
- [auth-module.md](auth-module.md) — sign-in, tokens and the development accounts
- [local-database.md](local-database.md) — PostgreSQL on your own computer instead of Supabase
