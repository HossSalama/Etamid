using Etamid.Application.Identity.Commands;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Etamid.Api.Controllers;

[Authorize]
public sealed class DevicesController : BaseApiController
{
    [HttpPost]
    public async Task<IActionResult> Register(RegisterDeviceCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command, ct), "DEVICE_REGISTERED");

    /// <summary>Sends a test push to the caller's own devices; the outcome says whether FCM is wired and the phone registered.</summary>
    [HttpPost("test-push")]
    public async Task<IActionResult> TestPush(CancellationToken ct)
        => Respond(await Sender.Send(new SendTestPushCommand(), ct), "TEST_PUSH_DONE");

    [HttpDelete("{deviceToken}")]
    public async Task<IActionResult> Unregister(string deviceToken, CancellationToken ct)
        => Respond(await Sender.Send(new UnregisterDeviceCommand(deviceToken), ct), "DEVICE_REMOVED");
}
