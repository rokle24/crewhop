# CrewHop Business Portal

Blazor WebAssembly prototype for venue operators in Aarhus. Sign in with the demo account, review venues, create promotions and ad campaigns, and browse sample performance stats.

This is a **frontend-only prototype**: data loads from `wwwroot/data/seed.json` and is saved in the browser. There is no real authentication backend and no live mobile-app integration.



## Requirements

* [.NET 8 SDK](https://dotnet.microsoft.com/download)



## Run locally

```bash
dotnet restore
dotnet run --urls http://127.0.0.1:3847
```

Open [http://127.0.0.1:3847](http://127.0.0.1:3847).



### Demo login

|Field|Value|
|-|-|
|Email|`demo@crewhop.com`|
|Password|`demo`|



## What’s included

* Single demo login (client-side gate)
* Dashboard with active vs seasonal venue counts
* Venues overview with cover photos (uploadable)
* Promotions: create, pause/stop, remove only when unused
* Ad campaigns with student-focused audiences and budgets
* Automatic Running / Scheduled / Ended status from start/end dates
* Mobile navigation drawer
* **Prototype environment** banner 



## Project layout

|Path|Purpose|
|-|-|
|`Pages/`|Login, dashboard, venues, promotions, campaigns|
|`Services/PortalStore.cs`|Seed load, localStorage persistence, status rules|
|`Services/OperatorProfile.cs`|Demo session in the browser|
|`wwwroot/data/seed.json`|Aarhus sample venues / offers / campaigns|
|`wwwroot/css/app.css`|Portal styles|
|`hosted/`|Prebuilt static site for GitHub Pages|

## 

## Live preview

Public test site: https://rokle24.github.io/crewhop-preview/

