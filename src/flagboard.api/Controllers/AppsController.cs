using Microsoft.AspNetCore.Mvc;
using OpenFeature;
using flagboard.data;
using flagboard.data.Repositories;
using flagboard.api.Services;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.Controllers;

/// <summary>
/// The sample resource's endpoints. This is the file a scaffolded project edits first.
/// </summary>
/// <remarks>
/// The attributes are not decoration: <c>[Route("[controller]")]</c> puts this at /Apps, the
/// <c>Name</c> on <see cref="Get"/> becomes the OpenAPI operationId, and
/// <c>[ProducesResponseType&lt;T&gt;]</c> is what puts a schema rather than a bare 200 in the
/// document. Both front ends' types are generated from that document, so an endpoint that skips
/// them produces a client with no types. See docs/ADDING-A-RESOURCE.md.
/// <c>[EntityType]</c> names what these actions log about: <see cref="EntityScopeFilter"/> puts it and
/// the route's <c>{id}</c> on every record, and the lines themselves are in <see cref="AppLog"/>.
/// </remarks>
[ApiController]
[Route("[controller]")]
[EntityType(typeof(App))]
public class AppsController(
    IRepository<App> apps,
    HarnessFaultInjector faults,
    IFeatureClient flags,
    ILogger<AppsController> logger) : ControllerBase
{
    [HttpGet(Name = "GetApps")]
    [EndpointSummary("List every app")]
    [ProducesResponseType<IEnumerable<App>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<IEnumerable<App>>> Get(
        CancellationToken cancellationToken,
        [FromQuery, System.ComponentModel.Description("Only low-stock apps. Behind the apps.low-stock-filter flag: ignored while it is off.")]
        bool lowStockOnly = false)
    {
        // The injected-fault check is how both front ends' error banners and spinners get
        // exercised without unplugging the network. Inert unless /harness/* has armed it. It runs
        // before the read on purpose: an armed fault should not depend on the database being up.
        if (await faults.ShouldFailAsync(cancellationToken))
        {
            logger.FaultInjected(Request.Path);

            return Problem(
                detail: "Injected failure from the test harness.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        // Read, not generate. The rows are seeded by AppSeeder at startup, so this returns the
        // same set every time until the seed goes stale.
        var all = await apps.GetAllAsync(cancellationToken);

        // The scaffold's sample feature flag (flags.json, docs/FLAGS.md): the filter ships dark. While the flag is off
        // the parameter is ignored, as if the feature did not exist; a human turns it on per environment.
        if (lowStockOnly && await flags.GetBooleanValueAsync("apps.low-stock-filter", false, FlagContext.For(User), cancellationToken: cancellationToken))
        {
            all = [.. all.Where(w => w.IsLowStock)];
        }

        // A list has no single id, so the scope names the type only.
        using (logger.ForEntity(nameof(App)))
        {
            logger.AppsListed(all.Count);
        }

        return Ok(all);
    }

    /// <remarks>
    /// The entity scope comes from the <c>{id}</c> in the route (see <see cref="EntityScopeFilter"/>),
    /// so a miss is logged under <c>entity.id</c> without naming it here. Found is a read, at Debug;
    /// not found is at Information, and it is what the factory's telemetry check asks for with id 0.
    /// </remarks>
    [HttpGet("{id:int}", Name = "GetApp")]
    [EndpointSummary("Get one app by its id")]
    [ProducesResponseType<App>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<App>> GetApp(int id, CancellationToken cancellationToken)
    {
        var app = await apps.GetByIdAsync(id, cancellationToken);

        if (app is null)
        {
            logger.AppNotFound();
            return Problem(detail: $"No app has id {id}.", statusCode: StatusCodes.Status404NotFound);
        }

        logger.AppFound();
        return Ok(app);
    }
}
