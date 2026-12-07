namespace Etamid.Api.Controllers;

/// <summary>
/// multipart/form-data body for the admin sending dispute documents with the
/// files attached in the same request: up to 5 "files" (jpg/png/webp/pdf, up
/// to 10MB each). "filePublicIds" is still accepted for documents uploaded
/// earlier via POST /api/v1/admin/uploads; attached files are added to them.
/// The JSON endpoint stays as-is — this is an additive alternative.
/// </summary>
public sealed class SendDisputeDocumentsForm
{
    public List<string>? FilePublicIds { get; set; }
    public List<IFormFile>? Files { get; set; }
}
