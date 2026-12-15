using Etamid.Application.Deals.Services;
using Etamid.Application.Support;

namespace Etamid.Application.Deals;

public sealed record DealSummaryDto(
    long Id, long Number, string Title, decimal Amount, string Currency, string Status,
    string Role, string CounterpartyName, string CounterpartyCode, DateTime CreatedAt,
    IReadOnlyList<string> AvailableActions, string? ImageUrl = null,
    bool NeedShipping = false, string? ShippingCompanyNameAr = null, string? ShippingCompanyNameEn = null,
    string? ShippingAddressText = null, decimal? ShippingLatitude = null, decimal? ShippingLongitude = null,
    long? CounterpartyId = null, DealBadgeDto? Badge = null, string? CounterpartyStoreName = null,
    string? Description = null,
    // Detail screen fields, also on list/home items so the cards show them
    // without a second call: the counterparty's avatar + phone (WhatsApp),
    // the agreement text, the execution duration, one localized carrier name,
    // and the payment method the buyer picked (null until chosen).
    string? CounterpartyAvatarUrl = null, string? CounterpartyWhatsapp = null,
    string? DealDetails = null, int? DurationValue = null, string? DurationUnit = null,
    string? ShippingCompanyName = null, string? PaymentMethod = null,
    // When the deal completed (release time); null until released — same
    // value the detail screen already returns, now also on list/home cards.
    // Support WhatsApp is the platform number from the settings table
    // (same source as GET /lookups/ticket-subjects), so the cards show the
    // contact number without a second call.
    DateTime? CompletedAt = null, string? SupportWhatsapp = null,
    // True once a dispute was opened on the deal (it stays true after the
    // dispute closes — one dispute per deal). The card shows the disputed
    // state from this flag, not from Status: an open dispute no longer
    // moves the deal out of Inspection/Released.
    bool IsDisputed = false)
{
    /// <summary>True when the viewer can open a dispute on this deal right now — the list/home card shows the open-dispute button exactly then. Derived from AvailableActions, so it can never disagree with it.</summary>
    public bool CanOpenDispute => AvailableActions.Contains("dispute");
}

public sealed record DealTimelineItemDto(string? From, string To, string ActorType, DateTime At, string? Note);

/// <summary>A single pending edit proposal. New* is null when that field was not proposed to change.</summary>
public sealed record DealEditDto(
    long Id, long DealId, string ProposedBy, string Status,
    decimal PrevAmount, int PrevDurationValue, string PrevDurationUnit, string PrevDescription,
    decimal? NewAmount, int? NewDurationValue, string? NewDurationUnit, string? NewDescription,
    DateTime CreatedAt, DateTime? RespondedAt);

/// <summary>
/// Seller preview for GET /users/lookup. Deliberately minimal: no phone and no
/// email — the caller already typed the phone/code, and only needs to confirm
/// who they are about to deal with. The seller id IS included, so the preview
/// can link to the seller's store: the caller is authenticated, supplied the
/// exact phone/code, and deal cards already expose counterparty ids.
/// Verified means the email address is verified.
/// </summary>
public sealed record CounterpartyDto(
    string Name, string Code, string? StoreName, string? AvatarUrl,
    bool EmailVerified, bool NafathVerified, decimal Rating, int SuccessfulDeals,
    long SellerId = 0);

public sealed record DealDetailDto(
    long Id, long Number, string Title, string Description, decimal Amount, string Currency, string Status,
    string Role, string CounterpartyName, string CounterpartyCode,
    string? CounterpartyAvatarUrl, string CounterpartyWhatsapp, long PartyId,
    int DurationValue, string DurationUnit, bool NeedShipping, long? ShippingCompanyId, long? ShippingAddressId,
    decimal? FeeAmount, decimal? SellerNetAmount, bool IsDisputed, bool IsRated,
    DateTime CreatedAt, DateTime RespondDeadlineAt, DateTime? AcceptedAt, DateTime? FundedAt, DateTime? DeliveredAt,
    DateTime? InspectionEndsAt, DateTime? CompletedAt, DateTime? ExpiresAt,
    string? ContractHash, DealEditDto? PendingEdit,
    IReadOnlyList<string> AvailableActions, IReadOnlyList<DealTimelineItemDto> Timeline,
    string? ImageUrl = null, string? DealAvatar = null,
    string? ShippingCompanyNameAr = null, string? ShippingCompanyNameEn = null,
    string? ShippingAddressText = null, decimal? ShippingLatitude = null, decimal? ShippingLongitude = null,
    DealBadgeDto? Badge = null, string? DealDetails = null, decimal WalletAvailableBalance = 0m,
    string? RejectReason = null, string? RejectNote = null,
    // One localized carrier name (Accept-Language) next to the Ar/En pair,
    // and the payment method the buyer picked (null until chosen).
    string? ShippingCompanyName = null, string? PaymentMethod = null,
    // Support WhatsApp from the settings table (same source as
    // GET /lookups/ticket-subjects).
    string? SupportWhatsapp = null,
    // True once any dispute has ever existed on this deal (open, decided or
    // closed). One dispute per deal, ever (13 Dec 2026): clients route
    // contact-support to the existing thread instead of the open form.
    bool HasDispute = false)
{
    /// <summary>True when the viewer can open a dispute on this deal right now — the detail screen shows the open-dispute button exactly then. Derived from AvailableActions, so it can never disagree with it.</summary>
    public bool CanOpenDispute => AvailableActions.Contains("dispute");
}

public sealed record FundSessionDto(
    Guid PaymentId, long DealId, string Status, decimal Amount, string Currency,
    string Provider, string ProviderPaymentId, string RedirectUrl);

public sealed record ReleaseResultDto(
    long DealId, string Status, decimal Amount, decimal FeeAmount, decimal SellerNetAmount);

public sealed record DisputeDto(
    long Id, string Number, long DealId, string Status, string StatusText, DateTime CreatedAt,
    string? ReasonNameAr, string? ReasonNameEn, IReadOnlyList<DisputeFileDto> Files);

public sealed record RatingDto(long Id, long DealId, long SellerId, int Stars, string? Comment, DateTime CreatedAt);

public sealed record WebhookResultDto(string Outcome);

public static class DealCategory
{
    public const string New = "new";
    public const string InProgress = "in_progress";
    public const string Completed = "completed";
}
