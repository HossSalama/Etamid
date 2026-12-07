namespace Etamid.Api.Controllers;

/// <summary>
/// multipart/form-data body for opening a dispute with the files attached in
/// the same request: the dispute fields plus up to 5 "files" (jpg/png/webp/pdf,
/// up to 10MB each). "filePublicIds" is still accepted for files uploaded
/// earlier via POST /uploads with purpose "dispute"; attached files are added
/// to them. The JSON endpoint stays as-is — this is an additive alternative.
/// </summary>
public sealed class OpenDisputeForm
{
    public long ReasonId { get; set; }
    public string? Details { get; set; }
    public List<string>? FilePublicIds { get; set; }
    public List<IFormFile>? Files { get; set; }
}
