namespace Etamid.Api.Controllers;

/// <summary>
/// multipart/form-data body for saving the store with the banner attached in
/// the same request: the store fields plus an optional "banner" (jpg/png/webp,
/// up to 10MB). "bannerFileId" is still accepted for a banner uploaded earlier
/// via POST /uploads with purpose "store_banner"; when both are sent, the
/// uploaded file wins. The JSON endpoint stays as-is.
/// </summary>
public sealed class StoreForm
{
    public string? StoreName { get; set; }
    public long? CategoryId { get; set; }
    public string? BannerFileId { get; set; }
    public IFormFile? Banner { get; set; }
}
