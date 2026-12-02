namespace Etamid.Api.Controllers;

/// <summary>
/// multipart/form-data body for creating a deal with the product photo
/// attached in the same request: the deal fields plus an optional "image"
/// file (jpg/png/webp, up to 10MB). "imagePublicId" is still accepted for
/// a photo uploaded earlier via POST /uploads; when both are sent, the
/// uploaded file wins.
/// </summary>
public sealed class CreateDealForm
{
    public string? Title { get; set; }
    public string? BuyerPhoneOrCode { get; set; }
    public string? Description { get; set; }
    public decimal Amount { get; set; }
    public int DurationValue { get; set; }
    public string? DurationUnit { get; set; }
    public bool NeedShipping { get; set; }
    public long? ShippingCompanyId { get; set; }
    public string? ImagePublicId { get; set; }
    public string? DealDetails { get; set; }
    public IFormFile? Image { get; set; }
}
