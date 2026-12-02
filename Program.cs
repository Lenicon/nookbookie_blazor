using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using nookbookie;
using nookbookie.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

// Supabase settings live in wwwroot/appsettings.json
var supabase = new SupabaseConfig(
    builder.Configuration["Supabase:Url"] ?? "",
    builder.Configuration["Supabase:AnonKey"] ?? "");

builder.Services.AddSingleton(supabase);
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<BookService>();

var host = builder.Build();

// Restore a saved login (if any) before the first page renders.
await host.Services.GetRequiredService<AuthService>().InitAsync();

await host.RunAsync();
