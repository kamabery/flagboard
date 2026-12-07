#:sdk Aspire.AppHost.Sdk@13.5.1
// The flag store on Azurite, behind Flags:Store (below). Needed unconditionally, as the Service Bus
// package is for Events:Transport: both branches are live code.
#:package Aspire.Hosting.Azure.Storage@13.5.1
#:package Aspire.Hosting.JavaScript@13.5.1
#:package Aspire.Hosting.Keycloak@13.5.1-preview.1.26420.4
// <<addon-packages>> - scaffolding inserts add-on #:package directives above this line.
#:property AspireUseCliBundle=true

// AddCSharpApp rather than AddProject<T>. A file-based AppHost has no .csproj to hang
// ProjectReference items off, so there is no generated Projects namespace to bind to - and for the
// MAUI host that is the feature, not the limitation. An AppHost that referenced it would have to be
// reference-compatible with net10.0-windows10.0.19041.0 and would pull the MAUI workload into every
// `aspire run`. AddCSharpApp takes a path and needs no reference at all. It still returns a
// ProjectResource, so WithReference / WithHttpHealthCheck / PublishAsStaticWebsite all behave.
#pragma warning disable ASPIRECSHARPAPPS001

var builder = DistributedApplication.CreateBuilder(args);

// Paths are relative to this file's directory, not the repository root.

// The forecast lives in a store rather than in the API's memory. Every provider is wired here, and
// the same Database:Provider value is forwarded to the API below as Database__Provider, so the
// store that starts and the EF provider that talks to it cannot disagree. The dbProvider
// scaffolding parameter collapses this to whichever single branch was asked for.
//
// WithDataVolume on the container branches: rows survive `aspire stop`, which is why AppSeeder
// checks staleness rather than emptiness. Drop the volume to start clean.
var databaseProvider = builder.Configuration["Database:Provider"] ?? "none";

// One nullable slot, filled in by whichever provider branch is live. sqlite leaves it null on
// purpose: it is a local file, not a service, so there is no container to declare and nothing to
// wait for - which is what lets `aspire run` come up on a machine with no Docker at all.
//
// Each branch carries both a runtime guard and a scaffolding conditional. In this workspace all of
// them are present and Database:Provider picks between them at run time; in a scaffold only the
// provider that was asked for survives, and the guard it keeps is simply always true.
IResourceBuilder<IResourceWithConnectionString>? appdb = null;




if (databaseProvider.Equals("none", StringComparison.OrdinalIgnoreCase))
{
    // No SQL database (App Service F1 hosting): the Apps live in an Azure Table, on Azurite here. The API reads
    // the emulator's connection string as ConnectionStrings:appdb, the same key the SQL branches fill, and creates
    // and seeds the table at startup. "datastorage" is the name aspire-addon infra check maps to database.tf.
    appdb = builder.AddAzureStorage("datastorage")
                   .RunAsEmulator()
                   .AddTables("appdb");
}

// The API picks up the OTEL_* environment variables the AppHost injects and wires them up in
// AddServiceDefaults() (see flagboard.servicedefaults).
//
// The "http" profile is pinned rather than left to Aspire's default, for two reasons. Both Blazor
// hosts read a hard-coded ApiBaseAddress (wwwroot/appsettings.json for WASM, the embedded
// appsettings.json for MAUI), so the API's port has to be deterministic. And serving the WASM page
// over https while that address stays http is a mixed-content block in the browser.
var api = builder.AddCSharpApp("api", "../src/flagboard.api/flagboard.api.csproj",
                               options => options.LaunchProfileName = "http")
    .WithEnvironment("Database__Provider", databaseProvider)
    // HttpProtobuf rather than the default gRPC, for the browser's sake rather than the API's. The
    // Blazor WebAssembly host cannot read this AppHost's environment and cannot commit the
    // dashboard's per-run API key, so it asks the API for the OTLP settings instead
    // (/client-telemetry/config, Development only). A browser cannot speak gRPC, so the endpoint the
    // API hands out has to be one it can post to - and the simplest way to guarantee that is for the
    // API to be using it itself.
    .WithOtlpExporter(OtlpProtocol.HttpProtobuf)
    .WithHttpHealthCheck("/health")
    .WithExternalHttpEndpoints()
    // Point the dashboard's link for this resource at the Swagger UI page rather than the API
    // root, which 404s - nothing is routed at "/". WithUrlForEndpoint rewrites the endpoint's
    // existing URL instead of adding a second one, and the relative path is resolved against the
    // endpoint, so this survives a port change even though the http profile is pinned above.
    // Resource URLs are a run-mode affordance; Aspire ignores them on publish.
    .WithUrlForEndpoint("http", url =>
    {
        url.DisplayText = "API docs";
        url.Url = "/api-docs";
    });

if (appdb is not null)
{
    // WithReference here, unlike blazor-web below, because the API is a .NET process that reads
    // ConnectionStrings:appdb straight out of its configuration. WaitFor is not optional: the
    // API migrates and seeds at startup, so racing the container throws rather than retrying.
    api.WithReference(appdb).WaitFor(appdb);
}
else
{
    // The sqlite branch. Same configuration key the container branches populate via WithReference,
    // set by hand because there is no resource to reference. Relative to the API's working
    // directory, so the file lands beside the built API rather than anywhere absolute.
    api.WithEnvironment("ConnectionStrings__appdb", "Data Source=app.db");
}

// Feature flags (docs/FLAGS.md). The API reads the "dev" rows of its flag store, and with no store it
// serves flags.json's defaults. Flags:Store decides whether there is one: "manifest" (the default)
// starts nothing, so the sqlite branch still needs no Docker; "azurite" runs a flags table on the
// Azurite emulator and `flags register` against it before the API starts, so local runs read real
// rows that you can edit (Azure Storage Explorer) and see within the API's 30 s cache.
api.WithEnvironment("Flags__Environment", "dev");
var flagStore = builder.Configuration["Flags:Store"] ?? "manifest";
if (flagStore.Equals("azurite", StringComparison.OrdinalIgnoreCase))
{
    // "flags" is the connection name AddFeatureFlags and `flags register` read, and the table name.
    var flags = builder.AddAzureStorage("flagstorage")
        .RunAsEmulator()
        .AddTables("flags");

    // The same project, run as `flags register`: it adds flags.json's missing rows and exits. No
    // launch profile, so it binds no port and cannot collide with the API's pinned one.
    var register = builder.AddCSharpApp("flags-register", "../src/flagboard.api/flagboard.api.csproj",
                                        options => options.ExcludeLaunchProfile = true)
        .WithArgs("flags", "register")
        .WithReference(flags)
        .WaitFor(flags);

    api.WithReference(flags).WaitForCompletion(register);
}

// <<addon-resources>> - scaffolding inserts add-on resource declarations below this line.

// Keycloak, standing in for the Entra External ID tenant a deployed environment signs in with.
// The realm in ./keycloak has a public client "spa" (code + PKCE, any localhost redirect) whose
// access tokens carry aud "spa", and one user, qa / qa. The API only ever sees Auth:*, so it does
// not know which provider it has - see AuthConfigurator. Port 8080 is pinned because the issuer in
// a token is the URL the browser used, and the API must be told that same URL.
var keycloak = builder.AddKeycloak("keycloak", 8080)
    .WithRealmImport("./keycloak");

api.WithReference(keycloak)
    .WaitFor(keycloak)
    .WithEnvironment("Auth__Authority", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/app"))
    .WithEnvironment("Auth__Audience", "spa")
    .WithEnvironment("Auth__ClientId", "spa")
    .WithEnvironment("Auth__Scope", "openid profile email");

// React, on the Vite dev server.
//   WithReference(api)  -> API_HTTP / API_HTTPS, read by vite.config.ts for the /api proxy.
//   WithOtlpExporter    -> OTLP endpoint + api key for browser RUM. HttpProtobuf is required:
//                          browsers cannot speak the gRPC protocol the .NET services use.
var ui = builder.AddViteApp("ui", "../src/ui/react")
    .WithNpm()
    .WithReference(api)
    .WaitFor(api)
    .WithOtlpExporter(OtlpProtocol.HttpProtobuf)
    .WithExternalHttpEndpoints();

// <<addon-publish>> - scaffolding inserts add-on publish-time configuration below this line.

// On publish the React UI becomes a static site behind YARP, which also reverse-proxies /api to
// the API so the browser stays same-origin exactly as it does in dev.
#pragma warning disable ASPIREJAVASCRIPT001
ui.PublishAsStaticWebsite("/api", api);
#pragma warning restore ASPIREJAVASCRIPT001

builder.Build().Run();
