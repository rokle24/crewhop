using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using CrewHop.Portal;
using CrewHop.Portal.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// Resolve the seed file under the app's base path, including /crewhop/ on Pages.
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
// All pages in this WebAssembly tab share the session and the same in-memory records.
builder.Services.AddScoped<OperatorProfile>();
builder.Services.AddScoped<PortalStore>();

await builder.Build().RunAsync();
