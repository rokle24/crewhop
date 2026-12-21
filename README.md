# CrewHop Business Portal

[Open the portal](https://rokle24.github.io/crewhop/) · [Dashboard](https://rokle24.github.io/crewhop/dashboard)

CrewHop is a university prototype for venue operators in Aarhus. The portal demonstrates how a business could plan student offers and advertising campaigns. The mobile app is a separate prototype. The figures are illustrative and the portal does not publish offers to the app, process redemptions or charge businesses.

## Run locally

Install Git and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). Use a current browser with site storage enabled. The first restore needs NuGet access. The project uses C#, Blazor WebAssembly, CSS and JavaScript. No database, server account or API key is required.

```sh
git clone https://github.com/rokle24/crewhop.git CrewHop_WebPortal
cd CrewHop_WebPortal
dotnet restore
dotnet run --urls http://127.0.0.1:3847
```

Open [the local portal](http://127.0.0.1:3847/). Sign in with **demo@crewhop.com** and password **demo**. Use Ctrl+C to stop the development server.

## Using the portal

- **Dashboard** separates active and seasonal venues. The promotion and booking cards count only currently running offers and ads. The weekly visitor count covers all venues.
- **Venues** lets you replace a cover photo, pause a venue, reactivate it or start an offer for that location. Venue deletion is disabled. Choose images up to 8 MB. The browser resizes each cover to at most 1,200 pixels on its longest side and saves it as a JPEG.
- **Promotions** lets you create and edit a title, description, offer label, venue and dates. The dashboard shortcut opens the form directly.
- **Ad campaigns** supports editing the venue, name, objective, audience, DKK budget and dates. Audiences include students nearby, university students, international students, newcomers to the city and student groups.
- **Performance** totals on the management pages include historical activity. Only offers and campaigns without recorded activity can be removed, after confirmation.

Both dates are inclusive and use the browser's local calendar. Future entries are scheduled, and an entry runs on its scheduled days. Pause holds it until resumed or expired. Stop keeps it ended through edits and reloads. Restart explicitly clears a stop. Extend expired dates before restarting. Status is checked on load, navigation and once a minute while the portal is open. The sample dates are fixed, so the dashboard totals change over time.

## Project structure

- `Program.cs` registers the shared services. `App.razor` and `Layout/MainLayout.razor` handle routes, session checks and navigation.
- `Pages/` contains the sign-in screen, dashboard, venues, promotions and campaigns. `Components/` contains the shared form, status actions, badges and removal dialog.
- `Models/` defines stored records and edit drafts. `Services/` contains the session and business data logic.
- `wwwroot/` contains the entry page, CSS, images, sample data and JavaScript helpers for storage, keyboard focus and photos.
- `Tests/` contains the xUnit regression suite. `Publish-Pages.ps1` builds the static site for GitHub Pages.

## Where data lives

`Services/PortalStore.cs` loads `wwwroot/data/seed.json` on first use. Later visits use the browser's `crewhop.portal.data.v3` entry. The upgrade separates duplicate IDs and extends four unchanged sample offers through 31 January 2027. It skips edited, paused and manually stopped offers. It cannot recover information overwritten by an earlier version.

A save takes effect after the browser accepts it. If another tab has changed the data, copy any unsaved text, reload and try again. Browsers with Web Locks reject a save while another tab holds the write lock. Other browsers still compare the last snapshot before saving. Close older versions of the portal before editing.

The sign-in flag is separate from business records. Signing out closes the demo session across tabs on the same origin. Each browser profile and site origin has its own data, so localhost and GitHub Pages do not share records. Clearing site data removes saved changes. Use a separate browser profile for a fresh demo.

The public demo credentials provide a client-side navigation check only. Do not store sensitive information.

## Build and test

Run these commands from the repository root. The test project uses xUnit and a small stand-in for browser storage.

```sh
dotnet restore Tests
dotnet build -c Debug
dotnet build -c Release
dotnet test Tests -c Release
dotnet publish CrewHop.Portal.csproj -c Release
```

The tests cover dates, manual stops, edits, data migration, storage failures, removal rules and budget validation. For a browser check, create an offer from a venue, edit it, refresh, then sign out with another tab open. Both tabs should return to sign-in. The offer should still be there after signing back in.

With Playwright and Chrome installed, run `node Tests/Startup.cjs http://127.0.0.1:3847/` against the local portal. For a locally served Pages build, use its URL ending in `/crewhop/`. The check holds the external font stylesheet open while signing in and checks that the dashboard reuses the smaller login logo.

## Publish to GitHub Pages

Use PowerShell 7 for the Pages build. Run `pwsh -File ./Publish-Pages.ps1 -UpdateHosted` to regenerate the checked-in `hosted/` snapshot from source. Review the generated changes alongside the source. Avoid hand-editing published files.

The [Pages workflow](.github/workflows/pages.yml) runs tests on a push to `main` or a manual workflow run. It publishes the checked-out source and uploads `obj/pages/wwwroot` to GitHub Pages. The repository's Pages source must be **GitHub Actions**. No separate publishing branch is needed.

The script gives the published app the base path `/crewhop/` and generates an index for each portal route plus fallback pages. Local development keeps its own root path. After deployment, open the home and dashboard links above, refresh an internal page, and verify that signing out returns other open tabs to login.
