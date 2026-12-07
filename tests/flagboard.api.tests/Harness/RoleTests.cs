using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using flagboard.api.Startup;
using flagboard.api.tests.Infrastructure;

namespace flagboard.api.tests.Harness;

/// <summary>
/// Covers <see cref="RequireRoleAttribute"/>: with sign-in on, the access token's <c>roles</c> claim (what Entra External
/// ID and the local Keycloak realm both send) decides; with it off, the endpoint is open, as writes are.
/// </summary>
/// <remarks>
/// Unlike <see cref="AuthTests"/>, no test scheme stands in for JWT bearer: the tokens are real, signed with a key made
/// here and handed to JWT bearer in place of the provider's metadata, so the claim mapping under test is the real one.
/// </remarks>
[Trait(TestCategories.Category, TestCategories.Integration)]
public sealed class RoleTests : IAsyncLifetime
{
    private const string Issuer = "https://login.example.test/tenant/v2.0";
    private const string Audience = "shop-spa";

    private static readonly SymmetricSecurityKey Key = new(RandomNumberGenerator.GetBytes(32));

    private ApiFactory _factory = null!;

    public Task InitializeAsync()
    {
        _factory = new ApiFactory();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private HttpClient Client(bool withAuthority, out WebApplicationFactory<Program> host)
    {
        host = _factory.WithWebHostBuilder(builder =>
        {
            if (withAuthority)
            {
                builder.UseSetting("Auth:Authority", Issuer);
                builder.UseSetting("Auth:Audience", Audience);
            }

            builder.ConfigureTestServices(services =>
            {
                services.AddControllers().AddApplicationPart(typeof(ProbeAdminController).Assembly);
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                    configuration.SigningKeys.Add(Key);
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                });
            });
        });
        return host.CreateClient();
    }

    private static string Token(params string[] roles)
    {
        var claims = new Dictionary<string, object> { ["sub"] = "user-1" };
        if (roles.Length > 0) claims["roles"] = roles;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Claims = claims,
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256),
        });
    }

    private static async Task<HttpStatusCode> Get(HttpClient client, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/probe-admin");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task WithAnAuthority_ACallerHoldingTheRoleGetsThrough()
    {
        using var client = Client(withAuthority: true, out var host);
        await using var _ = host;

        (await Get(client, Token("Reader", "FlagAdmin"))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task WithAnAuthority_ASignedInCallerWithoutTheRoleIsForbidden()
    {
        using var client = Client(withAuthority: true, out var host);
        await using var _ = host;

        (await Get(client, Token("Reader"))).ShouldBe(HttpStatusCode.Forbidden);
        (await Get(client, Token())).ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task WithAnAuthority_AnAnonymousCallerIsUnauthorized()
    {
        using var client = Client(withAuthority: true, out var host);
        await using var _ = host;

        (await Get(client, null)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WithoutAnAuthority_ARoleEndpointIsOpen()
    {
        using var client = Client(withAuthority: false, out var host);
        await using var _ = host;

        (await Get(client, null)).ShouldBe(HttpStatusCode.OK);
    }
}

/// <summary>A read that only an admin may make; it exists only in this test assembly.</summary>
[ApiController]
[Route("probe-admin")]
public sealed class ProbeAdminController : ControllerBase
{
    [HttpGet]
    [RequireRole("FlagAdmin")]
    public IActionResult Read() => Ok();
}
