using Etamid.Application.Deals;
using Etamid.Application.Deals.Commands;
using Etamid.Application.Deals.Queries;
using Etamid.Application.Disputes;
using Etamid.Application.Files;
using Etamid.SharedKernel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Etamid.Api.Controllers;

/// <summary>
/// Deal and escrow cycle. Money-moving calls take an <c>X-Idempotency-Key</c> header so a retry
/// never charges or releases twice. /fund still requires a caller-supplied key; /release and
/// /fund-from-wallet generate one key per deal when the header is missing.
/// </summary>
[Authorize]
public sealed class DealsController : BaseApiController
{
    private string IdempotencyKey
        => Request.Headers.TryGetValue("X-Idempotency-Key", out var key) && !string.IsNullOrWhiteSpace(key.ToString())
            ? key.ToString().Trim()
            : Request.Headers.TryGetValue("Idempotency-Key", out var alt) ? alt.ToString().Trim() : string.Empty;

    [HttpPost]
    [Consumes("application/json")]
    public async Task<IActionResult> Create(CreateDealCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command, ct), "DEAL_CREATED", StatusCodes.Status201Created);

    /// <summary>
    /// Create a deal with the product photo attached in the same request:
    /// multipart/form-data with the deal fields plus an optional "image" file.
    /// The JSON endpoint above stays as-is — this is an additive alternative,
    /// not a replacement. The file goes through the same upload rules as
    /// POST /uploads (jpg/png/webp, up to 10MB, real type sniffed from the
    /// first bytes); a bad file fails the whole create, nothing is created.
    /// Hidden from Swagger: an OpenAPI path holds one operation per method,
    /// so two POSTs on /api/v1/deals break doc generation. Postman/Flutter
    /// use this endpoint directly; Swagger documents the JSON one.
    /// </summary>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [RequestSizeLimit(FileUploadService.MaxBytes + 1_048_576)]
    public async Task<IActionResult> CreateFromForm([FromForm] CreateDealForm form, CancellationToken ct)
    {
        var imagePublicId = form.ImagePublicId;
        if (form.Image is not null && form.Image.Length > 0)
        {
            await using var stream = form.Image.OpenReadStream();
            var uploaded = await Sender.Send(new UploadFileCommand(stream, form.Image.FileName, "deal_image"), ct);
            if (uploaded.IsFailure) return Respond<DealDetailDto>(uploaded.Error);
            imagePublicId = uploaded.Value.FileId;
        }

        var command = new CreateDealCommand(
            form.Title ?? string.Empty, form.BuyerPhoneOrCode ?? string.Empty,
            form.Description ?? string.Empty, form.Amount, form.DurationValue,
            form.DurationUnit ?? string.Empty, form.NeedShipping, form.ShippingCompanyId,
            imagePublicId, form.DealDetails);
        return Respond(await Sender.Send(command, ct), "DEAL_CREATED", StatusCodes.Status201Created);
    }

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? role, [FromQuery] string? tab, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => RespondPaged(await Sender.Send(new GetMyDealsQuery(role, tab, page, pageSize), ct));

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
        => Respond(await Sender.Send(new GetDealQuery(id), ct));

    // Accept takes an optional body: the payment method the buyer picked
    // (apple_pay / mada / wallet / card) plus the delivery address the buyer
    // picked on the accept page. The address is required when the deal needs
    // shipping. An old client that sends no body is fine for a deal without
    // shipping — the method stays unknown until funding.
    [HttpPost("{id:long}/accept")]
    public async Task<IActionResult> Accept(long id, AcceptDealCommand? command, CancellationToken ct)
        => Respond(await Sender.Send((command ?? new AcceptDealCommand(id)) with { DealId = id }, ct), "DEAL_ACCEPTED");

    [HttpPost("{id:long}/reject")]
    public async Task<IActionResult> Reject(long id, RejectDealCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { DealId = id }, ct), "DEAL_REJECTED");

    [HttpPost("{id:long}/cancel")]
    public async Task<IActionResult> Cancel(long id, CancellationToken ct)
        => Respond(await Sender.Send(new CancelDealCommand(id), ct), "DEAL_CANCELLED");

    [HttpPost("{id:long}/edits")]
    public async Task<IActionResult> ProposeEdit(long id, ProposeDealEditCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { DealId = id }, ct), "DEAL_EDIT_PROPOSED", StatusCodes.Status201Created);

    [HttpPost("{id:long}/edits/{editId:long}/approve")]
    public async Task<IActionResult> ApproveEdit(long id, long editId, CancellationToken ct)
        => Respond(await Sender.Send(new RespondDealEditCommand(id, editId, Approve: true), ct), "DEAL_EDIT_APPROVED");

    [HttpPost("{id:long}/edits/{editId:long}/reject")]
    public async Task<IActionResult> RejectEdit(long id, long editId, CancellationToken ct)
        => Respond(await Sender.Send(new RespondDealEditCommand(id, editId, Approve: false), ct), "DEAL_EDIT_REJECTED");

    [HttpPost("{id:long}/edits/{editId:long}/cancel")]
    public async Task<IActionResult> CancelEdit(long id, long editId, CancellationToken ct)
        => Respond(await Sender.Send(new CancelDealEditCommand(id, editId), ct), "DEAL_EDIT_CANCELLED");

    [HttpPost("{id:long}/fund")]
    public async Task<IActionResult> Fund(long id, FundDealRequest? request, CancellationToken ct)
        => Respond(await Sender.Send(new FundDealCommand(id, IdempotencyKey, request?.ShippingAddressId), ct), "DEAL_FUNDING_STARTED");

    /// <summary>
    /// Fund a deal from the buyer's own wallet balance (the container, not
    /// a bank account). Paying accepts a pending deal (same rules as the
    /// accept endpoint, including the delivery address when the deal needs
    /// shipping) instead of demanding a separate accept call.
    /// The X-Idempotency-Key header is optional here: when it is missing
    /// the server generates one key per deal, so a retry returns the same
    /// answer and never charges twice. A caller-supplied key still works
    /// exactly as on /fund.
    /// </summary>
    [HttpPost("{id:long}/fund-from-wallet")]
    public async Task<IActionResult> FundFromWallet(long id, FundDealRequest? request, CancellationToken ct)
        => Respond(await Sender.Send(new FundDealFromWalletCommand(id, WalletFundingKey(id), request?.ShippingAddressId), ct), "DEAL_FUNDED_FROM_WALLET");

    /// <summary>
    /// The key the wallet-funding call uses: the caller's header when it is
    /// present, otherwise one server-generated key per deal. The generated
    /// key is well under the 64-character limit, and because it is fixed
    /// per deal a header-less retry replays the stored answer instead of
    /// charging twice. /release is optional the same way; /fund still
    /// requires a caller-supplied key.
    /// </summary>
    private string WalletFundingKey(long dealId)
    {
        var key = IdempotencyKey;
        return string.IsNullOrEmpty(key) ? $"auto:fund-from-wallet:{dealId}" : key;
    }

    /// <summary>
    /// The key the release call uses: the caller's header when it is
    /// present, otherwise one server-generated key per deal, mirroring
    /// <see cref="WalletFundingKey"/>. A header-less retry replays the
    /// stored answer instead of releasing twice.
    /// </summary>
    private string ReleaseKey(long dealId)
    {
        var key = IdempotencyKey;
        return string.IsNullOrEmpty(key) ? $"auto:release:{dealId}" : key;
    }

    [HttpPost("{id:long}/release")]
    public async Task<IActionResult> Release(long id, CancellationToken ct)
        => Respond(await Sender.Send(new ReleaseEscrowCommand(id, ReleaseKey(id)), ct), "DEAL_RELEASED");

    [HttpPost("{id:long}/dispute")]
    [Consumes("application/json")]
    public async Task<IActionResult> Dispute(long id, OpenDisputeCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { DealId = id }, ct), "DEAL_DISPUTE_OPENED", StatusCodes.Status201Created);

    /// <summary>
    /// Open a dispute with the files attached in the same request:
    /// multipart/form-data with reasonId, details and up to 5 "files".
    /// The JSON endpoint above stays as-is — this is an additive alternative,
    /// not a replacement. Each file goes through the same upload rules as
    /// POST /uploads (jpg/png/webp/pdf, up to 10MB, real type sniffed from
    /// the first bytes); a bad file fails the whole open, nothing is opened.
    /// Hidden from Swagger: an OpenAPI path holds one operation per method.
    /// </summary>
    [HttpPost("{id:long}/dispute")]
    [Consumes("multipart/form-data")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [RequestSizeLimit(5 * FileUploadService.MaxBytes + 1_048_576)]
    public async Task<IActionResult> DisputeFromForm(long id, [FromForm] OpenDisputeForm form, CancellationToken ct)
    {
        var attached = form.Files?.Count(f => f is not null && f.Length > 0) ?? 0;
        if ((form.FilePublicIds?.Count ?? 0) + attached > 5)
            return Respond<DisputeDto>(Error.Validation("INVALID_VALUE", "files"));

        var filePublicIds = new List<string>(form.FilePublicIds ?? []);
        foreach (var file in form.Files ?? [])
        {
            if (file is null || file.Length == 0) continue;
            await using var stream = file.OpenReadStream();
            var uploaded = await Sender.Send(new UploadFileCommand(stream, file.FileName, "dispute"), ct);
            if (uploaded.IsFailure) return Respond<DisputeDto>(uploaded.Error);
            filePublicIds.Add(uploaded.Value.FileId);
        }

        var command = new OpenDisputeCommand(id, form.ReasonId, form.Details ?? string.Empty, filePublicIds);
        return Respond(await Sender.Send(command, ct), "DEAL_DISPUTE_OPENED", StatusCodes.Status201Created);
    }

    [HttpGet("{id:long}/dispute")]
    public async Task<IActionResult> GetDispute(long id, CancellationToken ct)
        => Respond(await Sender.Send(new GetDisputeQuery(id), ct));

    // The parties agreed between themselves: the buyer closes the dispute and
    // the deal continues as it was (13 Dec 2026). No body.
    [HttpPost("{id:long}/dispute/close")]
    public async Task<IActionResult> CloseDispute(long id, CancellationToken ct)
        => Respond(await Sender.Send(new CloseDisputeCommand(id), ct), "DISPUTE_CLOSED");

    [HttpPost("{id:long}/dispute/messages")]
    [Consumes("application/json")]
    public async Task<IActionResult> PostDisputeMessage(long id, PostDisputeMessageCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { DealId = id }, ct), "DISPUTE_MESSAGE_SENT", StatusCodes.Status201Created);

    /// <summary>
    /// Post a dispute message with a file attached in the same request:
    /// multipart/form-data with message, isInternalNote and an optional "file".
    /// The JSON endpoint above stays as-is. The file goes through the same
    /// upload rules as POST /uploads (jpg/png/webp/pdf, up to 10MB).
    /// Hidden from Swagger: an OpenAPI path holds one operation per method.
    /// </summary>
    [HttpPost("{id:long}/dispute/messages")]
    [Consumes("multipart/form-data")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [RequestSizeLimit(FileUploadService.MaxBytes + 1_048_576)]
    public async Task<IActionResult> PostDisputeMessageFromForm(long id, [FromForm] DisputeMessageForm form, CancellationToken ct)
    {
        var filePublicId = form.FilePublicId;
        if (form.File is not null && form.File.Length > 0)
        {
            await using var stream = form.File.OpenReadStream();
            var uploaded = await Sender.Send(new UploadFileCommand(stream, form.File.FileName, "dispute"), ct);
            if (uploaded.IsFailure) return Respond<DisputeMessageDto>(uploaded.Error);
            filePublicId = uploaded.Value.FileId;
        }

        var command = new PostDisputeMessageCommand(id, form.Message, filePublicId, form.IsInternalNote);
        return Respond(await Sender.Send(command, ct), "DISPUTE_MESSAGE_SENT", StatusCodes.Status201Created);
    }

    [HttpPost("{id:long}/dispute/attachments")]
    [Consumes("application/json")]
    public async Task<IActionResult> AddDisputeAttachment(long id, AddDisputeAttachmentCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { DealId = id }, ct), "DISPUTE_ATTACHMENT_ADDED", StatusCodes.Status201Created);

    /// <summary>
    /// Add a dispute attachment with the file in the same request:
    /// multipart/form-data with a "file" (and an optional messageId).
    /// The JSON endpoint above stays as-is. The file goes through the same
    /// upload rules as POST /uploads (jpg/png/webp/pdf, up to 10MB).
    /// Hidden from Swagger: an OpenAPI path holds one operation per method.
    /// </summary>
    [HttpPost("{id:long}/dispute/attachments")]
    [Consumes("multipart/form-data")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [RequestSizeLimit(FileUploadService.MaxBytes + 1_048_576)]
    public async Task<IActionResult> AddDisputeAttachmentFromForm(long id, [FromForm] DisputeAttachmentForm form, CancellationToken ct)
    {
        var filePublicId = form.FilePublicId;
        if (form.File is not null && form.File.Length > 0)
        {
            await using var stream = form.File.OpenReadStream();
            var uploaded = await Sender.Send(new UploadFileCommand(stream, form.File.FileName, "dispute"), ct);
            if (uploaded.IsFailure) return Respond<DisputeAttachmentDto>(uploaded.Error);
            filePublicId = uploaded.Value.FileId;
        }
        if (string.IsNullOrWhiteSpace(filePublicId)) return Respond<DisputeAttachmentDto>(FileErrors.Required);

        var command = new AddDisputeAttachmentCommand(id, filePublicId, form.MessageId);
        return Respond(await Sender.Send(command, ct), "DISPUTE_ATTACHMENT_ADDED", StatusCodes.Status201Created);
    }

    [HttpPost("{id:long}/rating")]
    public async Task<IActionResult> Rate(long id, RateDealCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { DealId = id }, ct), "RATING_CREATED", StatusCodes.Status201Created);
}

/// <summary>
/// Optional body of /fund and /fund-from-wallet. The deal id comes from the route and the idempotency key from
/// the header, so only the address is left. Leave it out and the buyer's default saved address is used.
/// </summary>
public sealed record FundDealRequest(long? ShippingAddressId = null);
