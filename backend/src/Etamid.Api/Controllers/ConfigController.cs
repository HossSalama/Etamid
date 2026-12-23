using Etamid.Application.Config;
using Etamid.Application.Files;
using Etamid.Application.Support;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Etamid.Api.Controllers;

[AllowAnonymous]
public sealed class ConfigController : BaseApiController
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
        => Respond(await Sender.Send(new GetAppConfigQuery(), ct));
}

[AllowAnonymous]
public sealed class LookupsController : BaseApiController
{
    /// <summary>reject-reasons | dispute-reasons | company-reject-reasons | installment-reject-reasons | duration-units | payment-methods | store-categories | banks | shipping-companies | ticket-subjects (object: supportWhatsapp + subjects)</summary>
    [HttpGet("{type}")]
    public async Task<IActionResult> Get(string type, CancellationToken ct)
    {
        // ticket-subjects carries the support WhatsApp number too, so the
        // contact page needs one call. Every other type returns a bare list.
        if (type.Equals("ticket-subjects", StringComparison.OrdinalIgnoreCase))
            return Respond(await Sender.Send(new GetTicketSubjectsQuery(), ct));
        return Respond(await Sender.Send(new GetLookupsQuery(type), ct));
    }
}

[Authorize]
public sealed class SupportController : BaseApiController
{
    // ?search= filters question + answer in both languages; empty = all FAQs.
    [AllowAnonymous]
    [HttpGet("faqs")]
    public async Task<IActionResult> Faqs([FromQuery] string? search, CancellationToken ct)
        => Respond(await Sender.Send(new GetFaqsQuery(search), ct));

    // The contact form creates a ticket: subject (dropdown) + message (max 200 chars).
    [HttpPost("contact")]
    public async Task<IActionResult> Contact(CreateContactMessageCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command, ct), "SUPPORT_CONTACT_SENT", StatusCodes.Status201Created);

    // The public website contact form: no login, stored as a guest message (not a ticket).
    [AllowAnonymous]
    [HttpPost("contact-public")]
    public async Task<IActionResult> ContactPublic(CreateGuestContactMessageCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command, ct), "SUPPORT_CONTACT_SENT", StatusCodes.Status201Created);

    [HttpPost("tickets")]
    public async Task<IActionResult> CreateTicket(CreateSupportTicketCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command, ct), "SUPPORT_TICKET_CREATED", StatusCodes.Status201Created);

    [HttpGet("tickets")]
    public async Task<IActionResult> GetMyTickets(
        [FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => RespondPaged(await Sender.Send(new GetMySupportTicketsQuery(status, page, pageSize), ct));

    [HttpGet("tickets/{ticketId:long}")]
    public async Task<IActionResult> GetTicket(long ticketId, CancellationToken ct = default)
        => Respond(await Sender.Send(new GetSupportTicketDetailQuery(ticketId), ct));

    [HttpPost("tickets/{ticketId:long}/messages")]
    [Consumes("application/json")]
    public async Task<IActionResult> PostTicketMessage(
        long ticketId, PostSupportTicketMessageCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { TicketId = ticketId }, ct),
            "SUPPORT_TICKET_MESSAGE_SENT", StatusCodes.Status201Created);

    /// <summary>
    /// Post a support-ticket message with a file attached in the same request:
    /// multipart/form-data with message and an optional "file". The JSON
    /// endpoint above stays as-is. The file goes through the same upload
    /// rules as POST /uploads (jpg/png/webp/pdf, up to 10MB). Hidden from
    /// Swagger: an OpenAPI path holds one operation per method.
    /// </summary>
    [HttpPost("tickets/{ticketId:long}/messages")]
    [Consumes("multipart/form-data")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [RequestSizeLimit(FileUploadService.MaxBytes + 1_048_576)]
    public async Task<IActionResult> PostTicketMessageFromForm(
        long ticketId, [FromForm] SupportTicketMessageForm form, CancellationToken ct)
    {
        var filePublicId = form.FilePublicId;
        if (form.File is not null && form.File.Length > 0)
        {
            await using var stream = form.File.OpenReadStream();
            var uploaded = await Sender.Send(new UploadFileCommand(stream, form.File.FileName, "support"), ct);
            if (uploaded.IsFailure) return Respond<SupportTicketMessageDto>(uploaded.Error);
            filePublicId = uploaded.Value.FileId;
        }

        var command = new PostSupportTicketMessageCommand(ticketId, form.Message, filePublicId);
        return Respond(await Sender.Send(command, ct),
            "SUPPORT_TICKET_MESSAGE_SENT", StatusCodes.Status201Created);
    }
}
