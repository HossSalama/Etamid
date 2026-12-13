using Etamid.Application.Disputes;
using Etamid.Application.Files;
using Etamid.SharedKernel;
using Microsoft.AspNetCore.Mvc;

namespace Etamid.Api.Controllers;

public sealed partial class AdminController
{
    // ---------- Disputes (operator only, via the disputes.operators AppSetting) ----------

    [HttpGet("disputes")]
    public async Task<IActionResult> ListDisputes(
        [FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => RespondPaged(await Sender.Send(new ListDisputesQuery(status, page, pageSize), ct));

    [HttpGet("disputes/{disputeId:long}")]
    public async Task<IActionResult> GetDisputeDetail(long disputeId, CancellationToken ct = default)
        => Respond(await Sender.Send(new GetDisputeDetailQuery(disputeId), ct));

    [HttpPost("disputes/{disputeId:long}/request-info")]
    public async Task<IActionResult> RequestDisputeInfo(long disputeId, RequestDisputeInfoCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { DisputeId = disputeId }, ct), "DISPUTE_INFO_REQUESTED");

    // The admin decides the dispute (13 Dec 2026): "refunded" returns the full
    // amount to the buyer's wallet; "inspection" continues the deal as it was.
    [HttpPost("disputes/{disputeId:long}/decide")]
    public async Task<IActionResult> DecideDispute(long disputeId, DecideDisputeCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { DisputeId = disputeId }, ct), "DISPUTE_DECIDED");

    // The admin never decides a dispute (16 Nov 2026): this executes what the
    // buyer and the seller agreed between themselves, through the admin.
    [HttpPost("disputes/{disputeId:long}/execute-agreement")]
    public async Task<IActionResult> ExecuteAgreement(long disputeId, ExecuteAgreementCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { DisputeId = disputeId }, ct), "DISPUTE_AGREEMENT_EXECUTED");

    // The dispute could not be resolved: the admin sends its documents to the
    // buyer so the buyer can take the case to court. Moves no money.
    [HttpPost("disputes/{disputeId:long}/send-documents")]
    [Consumes("application/json")]
    public async Task<IActionResult> SendDisputeDocuments(long disputeId, SendDisputeDocumentsCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { DisputeId = disputeId }, ct), "DISPUTE_DOCUMENTS_SENT");

    /// <summary>
    /// Send dispute documents with the files attached in the same request:
    /// multipart/form-data with up to 5 "files". The JSON endpoint above
    /// stays as-is. The admin has no app-user id, so each file goes through
    /// the admin upload (purpose "dispute", jpg/png/webp/pdf, up to 10MB) —
    /// the same path as POST /api/v1/admin/uploads — never the user upload.
    /// Hidden from Swagger: an OpenAPI path holds one operation per method.
    /// </summary>
    [HttpPost("disputes/{disputeId:long}/send-documents")]
    [Consumes("multipart/form-data")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [RequestSizeLimit(5 * FileUploadService.MaxBytes + 1_048_576)]
    public async Task<IActionResult> SendDisputeDocumentsFromForm(long disputeId, [FromForm] SendDisputeDocumentsForm form, CancellationToken ct)
    {
        var attached = form.Files?.Count(f => f is not null && f.Length > 0) ?? 0;
        if ((form.FilePublicIds?.Count ?? 0) + attached > 5)
            return Respond<DisputeDetailDto>(Error.Validation("INVALID_VALUE", "files"));

        var filePublicIds = new List<string>(form.FilePublicIds ?? []);
        foreach (var file in form.Files ?? [])
        {
            if (file is null || file.Length == 0) continue;
            await using var stream = file.OpenReadStream();
            var uploaded = await Sender.Send(new UploadAdminFileCommand(stream, file.FileName), ct);
            if (uploaded.IsFailure) return Respond<DisputeDetailDto>(uploaded.Error);
            filePublicIds.Add(uploaded.Value.FileId);
        }

        var command = new SendDisputeDocumentsCommand(disputeId, filePublicIds);
        return Respond(await Sender.Send(command, ct), "DISPUTE_DOCUMENTS_SENT");
    }

    // The admin mediates in the thread: a message here is visible to both parties.
    [HttpPost("disputes/{disputeId:long}/messages")]
    public async Task<IActionResult> PostDisputeMessage(long disputeId, PostAdminDisputeMessageCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { DisputeId = disputeId }, ct), "DISPUTE_MESSAGE_SENT", StatusCodes.Status201Created);
}
