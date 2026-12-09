using Microsoft.OpenApi;
using flagboard.api.Services;
using flagboard.api.Startup;

// `dotnet run --project src/flagboard.api -- flags register`: adds flags.json's new flags to the flag store and exits,
// without starting the API. The AppHost runs it when Flags:Store is azurite; a deploy runs it with its own identity.
// See FlagsCommand in servicedefaults.
if (flagboard.servicedefaults.Flags.FlagsCommand.Is(args))
{
    return await flagboard.servicedefaults.Flags.FlagsCommand.RunAsync(args, Console.Out, CancellationToken.None);
}

var builder = WebApplication.CreateBuilder(args);

// Service discovery, resilience, health checks and OpenTelemetry.
// Telemetry is exported over OTLP whenever the Aspire AppHost supplies
// OTEL_EXPORTER_OTLP_ENDPOINT; running the API standalone is unaffected.
builder.AddServiceDefaults();

// Feature flags on OpenFeature, declared in flags.json at the repo root: read from the app's own table when a flag
// store is configured, else flags.json's defaults. See FeatureFlagExtensions in servicedefaults and docs/FLAGS.md.
builder.AddFeatureFlags();

// The central flag store's account, so the flag grid can read any registered app's table. See FlagStoreConfigurator.
builder.ConfigureFlagStoreBuilder();

// Add services to the container.

// The filter puts entity.type and entity.id on every log of an action with an {id} - see
// EntityScopeFilter.cs in servicedefaults.
builder.Services.AddControllers(options => options.Filters.Add<EntityScopeFilter>());
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
// The transformer is not cosmetic - it is what makes the generated clients usable. The .NET
// generator describes an int32 as `"type": ["integer", "string"]`, which is legal JSON Schema
// (a number is allowed to arrive as a string) and which every downstream generator honours, so
// `App.Id` would reach TypeScript as `number | string`. Emitting 3.0 instead is worse, not
// better: the downgrade drops the union and leaves the property with no type at all.
// contracts/api.openapi.json is generated from this document, so this shapes both front ends.
builder.Services.AddOpenApi(options => options.AddSchemaTransformer(NumericUnionTransformer.Collapse));

// For the Blazor WebAssembly host only - see CorsConfigurator for why the other two clients
// need nothing.
builder.ConfigureCorsBuilder();

// OIDC, off until Auth:Authority is set - then writes need a signed-in user. See AuthConfigurator.
builder.ConfigureAuthBuilder();

// EF Core over whichever container the AppHost started - see PersistenceConfigurator for why both
// providers are wired and why the connection string arrives rather than being configured here.
builder.ConfigurePersistenceBuilder();

// The apps list (J-051): every table of the flag store account. See RegisteredAppsConfigurator.
builder.ConfigureRegisteredAppsBuilder();

// The browser telemetry relay at /api/otel and its rate limit - see OtlpRelayController.
builder.ConfigureOtlpRelayBuilder();

// Singleton on purpose: the point of an injected fault is that it persists across requests, so a
// developer can arm one and then trigger it from the UI.
builder.Services.AddSingleton<HarnessFaultInjector>();

var app = builder.Build();

// A built UI in wwwroot (hosting appservice-free) is served from here, on the API's own origin. Off otherwise.
// First, so a browser navigation gets the UI before /api is stripped. See SpaHostingConfigurator.
app.UseSpaHosting();

// React's Static Web App links this API as its backend and forwards /api/* with the prefix intact,
// where Vite's proxy and Aspire's YARP strip it. UsePathBase strips it when present and passes
// every other request through, so one pipeline serves all three. UseRouting has to follow it, or
// WebApplication routes before the prefix is removed.
app.UsePathBase("/api");
app.UseRouting();

// Configure the HTTP request pipeline.
// Not gated on Development, unlike /harness/*: the Swagger UI page below fetches this
// document from the browser, so gating it would leave the UI rendering an error everywhere else.
app.MapOpenApi();

// Swagger UI renders that document at /api-docs, with a working "Try it out" button. This package
// is UI only: it carries the swagger-ui bundle and no document generator, and has no dependencies
// of its own, so AddOpenApi() above remains the only thing producing the spec - SwaggerEndpoint
// just points it at that document. RoutePrefix has to be set: it defaults to "swagger", and
// /api-docs is the route the Aspire dashboard link, the README and the tests all expect. Every
// asset is an embedded resource on a relative path - no CDN, no webfonts - so the page is fully
// self-contained and works offline. Try it out issues its requests from this same origin, which
// is why CorsConfigurator needs no entry for it.
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/openapi/v1.json", "flagboard.api v1");
    options.RoutePrefix = "api-docs";
    options.DocumentTitle = "flagboard.api";
});

// No UseHttpsRedirection: redirecting would break the WebAssembly host's CORS preflight and the
// Android emulator's 10.0.2.2 loopback, both of which talk to this over plain HTTP in development.
app.WarnOnMissingCorsOrigins();
app.UseCors(CorsConfigurator.WasmClientPolicy);

// After routing, so the relay's [EnableRateLimiting] policy is found; after CORS, so a refused
// request still carries the headers the WebAssembly host needs to read it.
app.UseRateLimiter();

app.LogAuthMode();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// /health and /alive, used by the AppHost to gate dependent resources.
app.MapDefaultEndpoints();

// Applies migrations and seeds the sample rows, in Development only. Awaited before Run so the API
// never serves a request against a schema that is not there yet.
await app.InitializeDatabaseAsync();

app.Run();
return 0;
