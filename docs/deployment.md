# Deployment & Development Guide

## Architecture Overview

```
┌─────────────────────────────────────────────────────────────────────────────┐
│                              YOUR SETUP                                      │
└─────────────────────────────────────────────────────────────────────────────┘

    ┌──────────────┐         ┌──────────────┐         ┌──────────────────┐
    │   FRONTEND   │         │   BACKEND    │         │    DATABASE      │
    │   (Next.js)  │ ──────► │  (.NET API)  │ ──────► │  (MongoDB Atlas) │
    │              │         │              │         │                  │
    │   Vercel     │         │   Fly.io     │         │   Cloud Cluster  │
    └──────────────┘         └──────────────┘         └──────────────────┘
                                    ▲
                                    │
                             ┌──────────────┐
                             │   SCRAPER    │
                             │   (.NET)     │
                             │              │
                             │GitHub Actions│
                             │ (every 6hrs) │
                             └──────────────┘
```

---

## URLs

### Production
| Service | URL |
|---------|-----|
| **Live Site** | https://lukesguitarshop.com |
| **API** | https://guitar-price-api.fly.dev/api |
| **API Docs** | https://guitar-price-api.fly.dev/swagger |
| **Database** | GuitarDb (MongoDB Atlas) |

### Development
| Service | URL |
|---------|-----|
| **Frontend** | https://lgs-dev.vercel.app |
| **API** | https://guitar-price-api-dev.fly.dev/api |
| **Database** | GuitarDb_Dev (MongoDB Atlas - same cluster) |

### Other
| Service | URL |
|---------|-----|
| **GitHub Repo** | https://github.com/lukesguitarshop/guitar-price-database |
| **MongoDB Atlas** | https://cloud.mongodb.com |

---

## Environments

| Component | Production | Development |
|-----------|------------|-------------|
| **Frontend** | lukesguitarshop.com | lgs-dev.vercel.app |
| **API** | guitar-price-api.fly.dev | guitar-price-api-dev.fly.dev |
| **Database** | GuitarDb | GuitarDb_Dev |
| **Fly.io Config** | `fly.toml` | `fly.dev.toml` |

---

## Project Structure

```
guitar-price-db/
│
├── frontend/                    # Next.js frontend
│   ├── app/                     # Pages & components
│   ├── .env.production          # Production API URL
│   ├── .env.development         # Development API URL
│   └── package.json
│
├── backend/
│   ├── GuitarDb.API/            # .NET Web API
│   │   ├── Dockerfile           # For Fly.io deployment
│   │   ├── fly.toml             # Fly.io config (production)
│   │   ├── fly.dev.toml         # Fly.io config (development)
│   │   └── appsettings.json     # Config (no secrets!)
│   │
│   └── GuitarDb.Scraper/        # .NET Scraper
│       └── appsettings.json     # Local config
│
├── scripts/
│   └── mirror-prod-to-dev.js   # Copies prod data to dev database
│
└── .github/
    └── workflows/
        └── scraper.yml          # Auto-runs every 6 hours
```

---

## Local Development

```bash
# 1. Start backend (in one terminal)
cd backend/GuitarDb.API
dotnet run

# 2. Start frontend (in another terminal)
cd frontend
npm run dev

# 3. Open browser
http://localhost:3000        # Frontend
http://localhost:5000/swagger # API docs
```

---

## Deployment Workflow

```
  LOCAL CHANGES
       │
       ▼
  ┌─────────┐      git add . && git commit && git push
  │   Git   │ ─────────────────────────────────────────►  GitHub
  └─────────┘
                                                            │
                   ┌────────────────────────────────────────┼────────────────┐
                   │                                        │                │
                   ▼                                        ▼                ▼
            ┌─────────────┐                          ┌───────────┐    ┌───────────┐
            │   Vercel    │  (auto-deploys frontend) │  Fly.io   │    │  Actions  │
            │             │                          │  (manual) │    │  (auto)   │
            └─────────────┘                          └───────────┘    └───────────┘
```

### Git Branch → Frontend Auto-Deploy

| Branch | Frontend Deployment | URL |
|--------|---------------------|-----|
| `master` | Production (auto) | lukesguitarshop.com |
| `dev` | Development (auto) | lgs-dev.vercel.app |

- **Push to `master`** → auto-deploys production frontend via Vercel
- **Push to `dev`** → auto-deploys development frontend via Vercel

### Deploy Commands

| What | Environment | Command |
|------|-------------|---------|
| **Frontend** | Production | `git push origin master` (auto-deploys via Vercel) |
| **Frontend** | Development | `git push origin master:dev` (auto-deploys via Vercel) |
| **Backend** | Production | `git push origin master` (GitHub Actions runs `fly deploy` when `backend/GuitarDb.API/` changes), or by hand: `cd backend/GuitarDb.API && fly deploy` |
| **Backend** | Development | `cd backend/GuitarDb.API && fly deploy --app guitar-price-api-dev` |
| **Scraper** | Production | Runs automatically every 6 hours (GitHub Actions) |

### Full Deployment (Frontend + Backend)

```bash
# Deploy to PRODUCTION
git push origin master
cd backend/GuitarDb.API && fly deploy

# Deploy to DEVELOPMENT
git push origin master:dev
cd backend/GuitarDb.API && fly deploy --app guitar-price-api-dev
```

---

## Step-by-Step: Making Changes

### Frontend Changes
```bash
# 1. Make your changes in frontend/

# 2. Test locally
cd frontend && npm run dev

# 3. Commit & push (auto-deploys to Vercel)
git add . && git commit -m "Your message"
git push origin master        # Production
git push origin master:dev    # Development
```

### Backend Changes
```bash
# 1. Make your changes in backend/GuitarDb.API/

# 2. Test locally
cd backend/GuitarDb.API && dotnet run

# 3. Commit & push
git add . && git commit -m "Your message" && git push

# 4. Deploy to Fly.io
cd backend/GuitarDb.API
fly deploy                           # Production
fly deploy --app guitar-price-api-dev  # Development
```

---

## Secrets / Environment Variables

| Location | Secrets Stored |
|----------|---------------|
| **Fly.io** | `MongoDb__ConnectionString`, `Stripe__SecretKey`, `Stripe__WebhookSecret`, `FrontendUrl` (Stripe success/cancel redirects are built from this), `Push__PublicKey`, `Push__PrivateKey`, `Brief__Key`, `Brief__RunToken` (see `docs/daily-brief.md`) |
| **GitHub Actions** | `MONGODB_CONNECTION_STRING`, `REVERB_API_KEY` |
| **Vercel** | `NEXT_PUBLIC_API_BASE_URL` (in .env.production) |

### Manage Secrets
```bash
# View Fly.io secrets
flyctl secrets list

# Add/update Fly.io secret
flyctl secrets set KEY="value"

# GitHub secrets: https://github.com/lukesguitarshop/guitar-price-database/settings/secrets/actions
```

### Merch (Printful)

Merch is printed and shipped by Printful. The shopper pays the site through Stripe; the API then
sends the paid order to Printful. Nothing is sold until these are set and a product is switched on
in Admin → Tools → Merch.

| Fly.io secret | What it is |
|---------------|------------|
| `Printful__ApiToken` | A private token from Printful's developer portal. Required. |
| `Printful__StoreId` | Only if the token covers more than one Printful store. |
| `Printful__WebhookSecret` | Any long random string. Lets Printful report shipments to the API; then press "Connect shipping updates" in the Merch tab once. Optional: without it the API still checks every 30 minutes. |
| `Printful__AutoConfirm` | `false` leaves each order in Printful as a draft, which is not printed or charged until confirmed there. Use it to try the flow. Defaults to `true`. |

Merch ships free to US addresses, with the shop paying Printful's shipping out of the sale; other
countries are charged Printful's rate. `Merch__FreeShippingCountries` changes that: a
comma-separated list of country codes (`US,CA`), `*` for everywhere, or empty to charge everyone.

Setting up a product: design it in Printful, give every size a retail price, press
"Sync from Printful" in the Merch tab, then "Put on sale". Prices are changed in Printful and
synced again.

### Reverb orders

Admin → Reverb Orders reads the shop's sales live from Reverb. Every five minutes the API also
checks for new sales and settles them like website orders: the guitar comes off the shop, open
offers on it are declined, and its transaction is filled with the payout.

The transaction also gets the sale price, fees, buyer's state, tracking and, for a label bought
through Reverb, the shipping cost. Reverb's payout is after that label, so the label is added back
to the revenue. Labels bought elsewhere (Shippo, Pirate Ship) have to be entered by hand. Once the
order ships, a PDF of its figures joins the receipts; Reverb's API has no receipt of its own.

The `ReverbApi__ApiKey` token needs the `read_orders` scope, plus `write_orders` to add tracking
and `write_listings` to end the listing of a guitar that sold somewhere else (see `docs/daily-brief.md`).
`ReverbApi__SyncSales=false` makes it read-only; `fly.dev.toml` sets that for the dev site.

`ReverbApi__BackgroundChecks=false` stops the timed order and purchase checks, the ending of sold
guitars' listings and the deal finder's check on page open. Opening the Reverb Orders tab still settles the sales it shows, and tracking
still works. Set it under `[env]` in `fly.toml` to pause them; the deal finder timers have their own
`DealFinder__*__Enabled` settings.

---

## Useful Commands

```bash
# Check API logs on Fly.io
fly logs                              # Production
fly logs --app guitar-price-api-dev   # Development

# Check scraper status
gh run list --workflow=scraper.yml

# Manually trigger scraper
gh workflow run scraper.yml

# Deploy frontend (auto via git push)
git push origin master        # Production
git push origin master:dev    # Development

# Deploy backend
cd backend/GuitarDb.API
fly deploy                           # Production
fly deploy --app guitar-price-api-dev  # Development
```

---

## Development Environment

### Mirror Production Data to Dev

To copy all data from production database to development:

```bash
mongosh "mongodb+srv://lukeydude17:PASSWORD@lukesguitarshop.dode96j.mongodb.net" --file scripts/mirror-prod-to-dev.js
```

This copies all collections from `GuitarDb` to `GuitarDb_Dev`.

### Dev Environment Secrets

The dev Fly.io app (`guitar-price-api-dev`) has the same secrets as production but points to:
- `MongoDb__DatabaseName=GuitarDb_Dev`
- `FrontendUrl=https://lgs-dev.vercel.app` (or preview URLs)

To view/update dev secrets:
```bash
flyctl secrets list --app guitar-price-api-dev
flyctl secrets set --app guitar-price-api-dev KEY="value"
```

### Dev API Logs

```bash
flyctl logs --app guitar-price-api-dev
```

### Deploy Dev Frontend

After deploying a new preview, update the stable alias:

```bash
# Deploy and get new preview URL
vercel

# Re-alias to stable URL (replace <preview-url> with the URL from above)
vercel alias <preview-url> lgs-dev.vercel.app
```

---

## Costs

| Service | Cost |
|---------|------|
| Vercel | **Free** |
| Fly.io | **Free** (auto-sleeps when idle) - includes dev app |
| MongoDB Atlas | **Free** (512MB) - includes dev database |
| GitHub Actions | **Free** |
