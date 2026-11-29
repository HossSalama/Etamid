using Etamid.Application.Identity.Queries;
using Microsoft.AspNetCore.Mvc;

namespace Etamid.Api.Controllers;

public sealed partial class MeController
{
    /// <summary>The whole Privacy &amp; Security screen in one call: permissions + sessions.</summary>
    [HttpGet("privacy")]
    public async Task<IActionResult> Privacy(CancellationToken ct)
        => Respond(await Sender.Send(new GetPrivacyScreenQuery(), ct));
}
