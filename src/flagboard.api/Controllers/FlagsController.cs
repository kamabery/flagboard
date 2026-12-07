using Microsoft.AspNetCore.Mvc;
using OpenFeature;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.Controllers;

/// <summary>
/// The UI's feature flags (docs/FLAGS.md): every flag in flags.json, evaluated here on the server for this caller and
/// environment, so the browser never touches the flag store. React's ApiFlagProvider and Blazor's IFlagClient read it.
/// </summary>
[ApiController]
[Route("[controller]")]
public class FlagsController(IFeatureClient flags, FlagManifest manifest) : ControllerBase
{
    [HttpGet(Name = "GetFlags")]
    [EndpointSummary("Every feature flag, evaluated for the caller")]
    [ProducesResponseType<Dictionary<string, bool>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<Dictionary<string, bool>>> Get(CancellationToken cancellationToken)
    {
        var context = FlagContext.For(User);
        var values = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var flag in manifest.Flags)
            values[flag.Key] = await flags.GetBooleanValueAsync(flag.Key, flag.Default, context, cancellationToken: cancellationToken);
        return Ok(values);
    }
}
