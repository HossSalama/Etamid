namespace Etamid.Api.Controllers;

/// <summary>
/// multipart/form-data body for posting a dispute message with a file attached
/// in the same request: the message fields plus an optional "file"
/// (jpg/png/webp/pdf, up to 10MB). "filePublicId" is still accepted for a file
/// uploaded earlier via POST /uploads with purpose "dispute"; when both are
/// sent, the uploaded file wins. The JSON endpoint stays as-is.
/// </summary>
public sealed class DisputeMessageForm
{
    public string? Message { get; set; }
    public string? FilePublicId { get; set; }
    public bool IsInternalNote { get; set; }
    public IFormFile? File { get; set; }
}
