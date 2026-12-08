using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using flagboard.api.tests.Infrastructure;

namespace flagboard.api.tests.Spa;

/// <summary>
/// One App Service app serves the built UI and the API from one origin (hosting appservice-free): the UI from
/// wwwroot, the API under /api only. A client route such as /apps is also a controller route (/Apps), so a
/// browser navigation outside /api must get index.html, never the controller's JSON.
/// </summary>
[Trait(TestCategories.Category, TestCategories.Integration)]
public sealed class SpaHostingTests : IDisposable
{
    private const string Index = "<!doctype html><title>spa</title>";

    private readonly ApiFactory _factory = new();
    private readonly string _webRoot = Directory.CreateTempSubdirectory("spa-").FullName;

    public SpaHostingTests()
    {
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), Index);
        Directory.CreateDirectory(Path.Combine(_webRoot, "assets"));
        File.WriteAllText(Path.Combine(_webRoot, "assets", "app.js"), "console.log(1)");
        Directory.CreateDirectory(Path.Combine(_webRoot, "_framework"));
        File.WriteAllBytes(Path.Combine(_webRoot, "_framework", "icudt.dat"), [1, 2, 3]);
    }

    public void Dispose()
    {
        _factory.Dispose();
        Directory.Delete(_webRoot, recursive: true);
    }

    private HttpClient Spa() => _factory.WithWebHostBuilder(b => b.UseWebRoot(_webRoot)).CreateClient();

    private static async Task<HttpResponseMessage> NavigateAsync(HttpClient client, string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        return await client.SendAsync(request);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/apps")]
    [InlineData("/styleguide")]
    public async Task A_navigation_outside_api_gets_index_html(string url)
    {
        var response = await NavigateAsync(Spa(), url);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/html");
        (await response.Content.ReadAsStringAsync()).ShouldBe(Index);
    }

    [Fact]
    public async Task The_api_answers_under_api()
    {
        var response = await NavigateAsync(Spa(), "/api/Apps");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
    }

    [Fact]
    public async Task An_unknown_api_route_is_a_404_not_the_app()
    {
        var response = await NavigateAsync(Spa(), "/api/nothing-here");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/api-docs")]
    [InlineData("/api-docs/index.html")]
    public async Task Swagger_ui_is_still_the_api_docs_page(string url)
    {
        var body = await (await NavigateAsync(Spa(), url)).Content.ReadAsStringAsync();

        body.ShouldContain("swagger-ui");
    }

    [Fact]
    public async Task A_missing_file_is_a_404_not_the_app()
    {
        var response = await NavigateAsync(Spa(), "/missing.png");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/assets/app.js", "text/javascript")]
    [InlineData("/_framework/icudt.dat", "application/octet-stream")]
    public async Task Built_files_are_served_with_their_type(string url, string type)
    {
        var response = await Spa().GetAsync(url);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe(type);
    }

    [Fact]
    public async Task Without_a_built_ui_nothing_changes()
    {
        var client = _factory.CreateClient();

        (await NavigateAsync(client, "/")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await NavigateAsync(client, "/apps")).Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
    }
}
