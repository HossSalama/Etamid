namespace Etamid.Api.Controllers;

/// <summary>
/// multipart/form-data body for creating/editing a company deal with the
/// contract attached in the same request: the deal fields plus an optional
/// "contractFile" (jpg/png/webp/pdf, up to 10MB). "contractFilePublicId" is
/// still accepted for a contract uploaded earlier via POST /uploads with
/// purpose "contract"; when both are sent, the uploaded file wins.
/// "installments" is a JSON array string, e.g.
/// [{"label":"الدفعة 1","amount":1000,"dueDate":"2026-12-01"}].
/// The JSON endpoints stay as-is — this is an additive alternative.
/// </summary>
public sealed class CompanyDealForm
{
    public string? CounterpartyPhoneOrCode { get; set; }
    public string? CounterpartyName { get; set; }
    public string? Title { get; set; }
    public string? Details { get; set; }
    public decimal TotalAmount { get; set; }
    public DateOnly StartDate { get; set; }
    public string? ContractFilePublicId { get; set; }
    public int? ApprovalSendDaysBefore { get; set; }
    public int? ApprovalResponseDays { get; set; }
    public string? ApprovalNotes { get; set; }
    public decimal? PenaltyPercent { get; set; }
    public int? PenaltyGraceDays { get; set; }
    public string? PenaltyClauses { get; set; }
    public byte WizardStep { get; set; }
    public string? Installments { get; set; }
    public IFormFile? ContractFile { get; set; }
}
