using System.Text.Json;
using Etamid.Application.CompanyDeals;
using Etamid.Application.Files;
using Etamid.SharedKernel;
using Microsoft.AspNetCore.Mvc;

namespace Etamid.Api.Controllers;

/// <summary>
/// Company deals: a separate path from individual deals (wizard draft,
/// counterparty acceptance, per-installment escrow, penalties). Money-moving
/// calls (fund) need an <c>X-Idempotency-Key</c> header so a retry never
/// charges twice.
/// </summary>
[Route("api/v1/company-deals")]
public sealed class CompanyDealsController : BaseApiController
{
    private string IdempotencyKey
        => Request.Headers.TryGetValue("X-Idempotency-Key", out var key) && !string.IsNullOrWhiteSpace(key.ToString())
            ? key.ToString().Trim()
            : Request.Headers.TryGetValue("Idempotency-Key", out var alt) ? alt.ToString().Trim() : string.Empty;

    [HttpPost]
    [Consumes("application/json")]
    public async Task<IActionResult> Create(CreateCompanyDealCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command, ct), "COMPANY_DEAL_CREATED", StatusCodes.Status201Created);

    /// <summary>
    /// Create a company deal with the contract attached in the same request:
    /// multipart/form-data with the deal fields, an optional "contractFile"
    /// and "installments" as a JSON array string. The JSON endpoint above
    /// stays as-is — this is an additive alternative, not a replacement.
    /// The file goes through the same upload rules as POST /uploads
    /// (jpg/png/webp/pdf, up to 10MB, real type sniffed from the first
    /// bytes); a bad file or malformed installments JSON fails the whole
    /// create, nothing is created. Hidden from Swagger: an OpenAPI path
    /// holds one operation per method.
    /// </summary>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [RequestSizeLimit(FileUploadService.MaxBytes + 1_048_576)]
    public async Task<IActionResult> CreateFromForm([FromForm] CompanyDealForm form, CancellationToken ct)
    {
        var resolved = await ResolveContractAndInstallmentsAsync(form, ct);
        if (resolved.IsFailure) return Respond<CompanyDealDetailDto>(resolved.Error);
        var (contractFilePublicId, installments) = resolved.Value;

        var command = new CreateCompanyDealCommand(
            form.CounterpartyPhoneOrCode ?? string.Empty, form.CounterpartyName,
            form.Title ?? string.Empty, form.Details ?? string.Empty, form.TotalAmount,
            form.StartDate, contractFilePublicId,
            form.ApprovalSendDaysBefore, form.ApprovalResponseDays, form.ApprovalNotes,
            form.PenaltyPercent, form.PenaltyGraceDays, form.PenaltyClauses,
            form.WizardStep, installments);
        return Respond(await Sender.Send(command, ct), "COMPANY_DEAL_CREATED", StatusCodes.Status201Created);
    }

    /// <summary>
    /// Uploads an attached contract file (if any) and parses the installments
    /// JSON field. Shared by the create/edit form twins: a bad file or
    /// malformed JSON fails before any command runs.
    /// </summary>
    private async Task<Result<(string? ContractFilePublicId, List<CompanyInstallmentInput> Installments)>>
        ResolveContractAndInstallmentsAsync(CompanyDealForm form, CancellationToken ct)
    {
        var contractFilePublicId = form.ContractFilePublicId;
        if (form.ContractFile is not null && form.ContractFile.Length > 0)
        {
            await using var stream = form.ContractFile.OpenReadStream();
            var uploaded = await Sender.Send(new UploadFileCommand(stream, form.ContractFile.FileName, "contract"), ct);
            if (uploaded.IsFailure) return uploaded.Error;
            contractFilePublicId = uploaded.Value.FileId;
        }

        var installments = new List<CompanyInstallmentInput>();
        if (!string.IsNullOrWhiteSpace(form.Installments))
        {
            try
            {
                installments = JsonSerializer.Deserialize<List<CompanyInstallmentInput>>(form.Installments,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
            }
            catch (JsonException)
            {
                return Error.Validation("INVALID_VALUE", "installments");
            }
        }
        return (contractFilePublicId, installments);
    }

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? status, [FromQuery] string? tab, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => RespondPaged(await Sender.Send(new GetCompanyDealsQuery(status, page, pageSize, tab), ct));

    // "home" cannot match {id:long}, so this never collides with Detail.
    [HttpGet("home")]
    public async Task<IActionResult> Home(CancellationToken ct)
        => Respond(await Sender.Send(new GetCompanyDealsHomeQuery(), ct));

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Detail(long id, CancellationToken ct)
        => Respond(await Sender.Send(new GetCompanyDealQuery(id), ct));

    // A file download, not a JSON envelope: participants only (the handler
    // returns NotFound for anyone else, same as Detail).
    [HttpGet("{id:long}/e-contract")]
    public async Task<IActionResult> EContract(long id, CancellationToken ct)
    {
        var result = await Sender.Send(new GetCompanyDealEContractQuery(id), ct);
        if (result.IsFailure) return Respond(result);
        return File(result.Value.Pdf, "application/pdf", result.Value.FileName);
    }

    [HttpPut("{id:long}")]
    [Consumes("application/json")]
    public async Task<IActionResult> Edit(long id, EditCompanyDealCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { Id = id }, ct), "COMPANY_DEAL_UPDATED");

    /// <summary>
    /// Edit a company deal with the contract attached in the same request:
    /// multipart/form-data with the deal fields, an optional "contractFile"
    /// (replaces the stored contract) and "installments" as a JSON array
    /// string. The JSON endpoint above stays as-is. Same upload/JSON rules
    /// as <see cref="CreateFromForm"/>. Hidden from Swagger.
    /// </summary>
    [HttpPut("{id:long}")]
    [Consumes("multipart/form-data")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [RequestSizeLimit(FileUploadService.MaxBytes + 1_048_576)]
    public async Task<IActionResult> EditFromForm(long id, [FromForm] CompanyDealForm form, CancellationToken ct)
    {
        var resolved = await ResolveContractAndInstallmentsAsync(form, ct);
        if (resolved.IsFailure) return Respond<CompanyDealDetailDto>(resolved.Error);
        var (contractFilePublicId, installments) = resolved.Value;

        var command = new EditCompanyDealCommand(
            id, form.CounterpartyName,
            form.Title ?? string.Empty, form.Details ?? string.Empty, form.TotalAmount,
            form.StartDate, contractFilePublicId,
            form.ApprovalSendDaysBefore, form.ApprovalResponseDays, form.ApprovalNotes,
            form.PenaltyPercent, form.PenaltyGraceDays, form.PenaltyClauses,
            form.WizardStep, installments);
        return Respond(await Sender.Send(command, ct), "COMPANY_DEAL_UPDATED");
    }

    [HttpPost("{id:long}/submit")]
    public async Task<IActionResult> Submit(long id, CancellationToken ct)
        => Respond(await Sender.Send(new SubmitCompanyDealCommand(id), ct), "COMPANY_DEAL_SUBMITTED");

    [HttpPost("{id:long}/accept")]
    public async Task<IActionResult> Accept(long id, AcceptCompanyDealCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { Id = id }, ct), "COMPANY_DEAL_ACCEPTED");

    [HttpPost("{id:long}/reject")]
    public async Task<IActionResult> Reject(long id, RejectCompanyDealCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { Id = id }, ct), "COMPANY_DEAL_REJECTED");

    [HttpPost("{id:long}/cancel")]
    public async Task<IActionResult> Cancel(long id, CancellationToken ct)
        => Respond(await Sender.Send(new CancelCompanyDealCommand(id), ct), "COMPANY_DEAL_CANCELLED");

    [HttpPost("{id:long}/installments/{installmentId:long}/request-approval")]
    public async Task<IActionResult> RequestApproval(long id, long installmentId, CancellationToken ct)
        => Respond(await Sender.Send(new RequestInstallmentApprovalCommand(id, installmentId), ct),
            "COMPANY_INSTALLMENT_APPROVAL_REQUESTED");

    [HttpPost("{id:long}/installments/{installmentId:long}/approve")]
    public async Task<IActionResult> ApproveInstallment(long id, long installmentId, CancellationToken ct)
        => Respond(await Sender.Send(new ApproveInstallmentCommand(id, installmentId), ct),
            "COMPANY_INSTALLMENT_APPROVED");

    [HttpPost("{id:long}/installments/{installmentId:long}/reject")]
    public async Task<IActionResult> RejectInstallment(long id, long installmentId, RejectInstallmentCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { DealId = id, InstallmentId = installmentId }, ct),
            "COMPANY_INSTALLMENT_REJECTED");

    [HttpPost("{id:long}/installments/{installmentId:long}/fund")]
    public async Task<IActionResult> FundInstallment(long id, long installmentId, CancellationToken ct)
        => Respond(await Sender.Send(new FundInstallmentCommand(id, installmentId, IdempotencyKey), ct),
            "COMPANY_INSTALLMENT_FUNDING_STARTED");
}
