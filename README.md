# CrewHop Business Portal

Blazor WebAssembly prototype for venue operators in Aarhus. Sign in with the demo account, review venues, create promotions and ad campaigns, and browse sample performance stats.

This is a **frontend-only prototype**: data loads from `wwwroot/data/seed.json` and is saved in the browser (`localStorage`). There is no real authentication backend and no live mobile-app integration.

## Requirements

- [.NET 8 SDK](https://dotnet.microsoft.com/download)

## Run locally

```bash
dotnet restore
dotnet run --urls http://127.0.0.1:3847
```

Open [http://127.0.0.1:3847](http://127.0.0.1:3847).

### Demo login

| Field | Value |
| --- | --- |
| Email | `demo@crewhop.com` |
| Password | `demo` |
| Display name | `Demo User` |

After sign-out, protected routes cannot be opened via the browser back button or a direct URL without signing in again.

## What’s included

- Single demo login (client-side gate)
- Dashboard with active vs seasonal venue counts
- Venues overview with cover photos (uploadable)
- Promotions: create, pause/stop, remove only when unused
- Ad campaigns with student-focused audiences and **DKK** budgets
- Automatic Running / Scheduled / Ended status from start/end dates
- Mobile navigation drawer
- Discreet **Prototype environment** banner (portal-wide)

## Project layout

| Path | Purpose |
| --- | --- |
| `Pages/` | Login, dashboard, venues, promotions, campaigns |
| `Services/PortalStore.cs` | Seed load, localStorage persistence, status rules |
| `Services/OperatorProfile.cs` | Demo session in the browser |
| `wwwroot/data/seed.json` | Aarhus sample venues / offers / campaigns |
| `wwwroot/css/app.css` | Portal styles |
| `hosted/` | Prebuilt static site for GitHub Pages |

## GitHub Pages (optional)

1. Repo **Settings → Pages → Source**: **GitHub Actions**
2. Ensure `.github/workflows/pages.yml` deploys the `hosted/` folder
3. Run the **Deploy GitHub Pages** workflow

Refresh the static `hosted/` build after UI changes:

```bash
dotnet publish -c Release -o /tmp/crewhop-publish
rm -rf hosted && mkdir -p hosted
cp -a /tmp/crewhop-publish/wwwroot/. hosted/
rm -f hosted/_framework/*.pdb*
# For project-site URL https://<user>.github.io/crewhop/
sed -i 's|<base href="/" />|<base href="/crewhop/" />|' hosted/index.html
cp hosted/index.html hosted/200.html
cp hosted/index.html hosted/404.html
```

For a root-domain Pages site, leave `<base href="/" />`.

## Notes for reviewers

- Currency is **DKK** throughout.
- Venue deletion is intentionally disabled.
- Figures (views, impressions, bookings) are sample prototype data, not live metrics.

## Live preview

Public test site (not the school repo): https://rokle24.github.io/crewhop-preview/
