namespace Etamid.Api.Controllers;

/// <summary>
/// multipart/form-data body for adding a dispute attachment with the file in
/// the same request: an optional "file" (jpg/png/webp/pdf, up to 10MB).
/// "filePublicId" is still accepted for a file uploaded earlier via
/// POST /uploads with purpose "dispute"; when both are sent, the uploaded
/// file wins. One of the two is required. The JSON endpoint stays as-is.
/// </summary>
public sealed class DisputeAttachmentForm
{
    public IFormFile? File { get; set; }
    public string? FilePublicId { get; set; }
    public long? MessageId { get; set; }
}
