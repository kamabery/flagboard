using Microsoft.AspNetCore.StaticFiles;

namespace flagboard.api.Startup;

/// <summary>
/// Serves a built UI from wwwroot, so one App Service app carries the UI and the API on one origin (hosting
/// appservice-free). Off unless the deploy put an index.html there: under Aspire, Vite and the
/// Blazor hosts serve the UI and this API has no wwwroot.
/// </summary>
/// <remarks>
/// <para>On one origin the API is reached only under /api, as the UI already calls it. Its routes are not prefixed,
/// though, and the UI's client routes overlap them (/apps is also /Apps), so a browser navigation - a GET that
/// accepts text/html - outside /api is rewritten to index.html before routing. Swagger UI's /api-docs starts with
/// /api, so it stays the API's page. A fetch outside /api still reaches the controllers, as it does today.</para>
/// <para>Blazor WebAssembly's ICU data is a .dat file, which the default content types leave out, so the static
/// file server would 404 it.</para>
/// </remarks>
public static class SpaHostingConfigurator
{
    private const string IndexFile = "index.html";

    public static WebApplication UseSpaHosting(this WebApplication app)
    {
        if (!app.Environment.WebRootFileProvider.GetFileInfo(IndexFile).Exists)
        {
            return app;
        }

        app.Use((context, next) =>
        {
            var request = context.Request;
            if (HttpMethods.IsGet(request.Method)
                && !request.Path.StartsWithSegments("/api")
                && !request.Path.Value!.StartsWith("/api-", StringComparison.OrdinalIgnoreCase)
                && !Path.HasExtension(request.Path.Value)
                && request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
            {
                request.Path = "/" + IndexFile;
            }

            return next(context);
        });

        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".dat"] = "application/octet-stream";
        app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = types });

        return app;
    }
}
