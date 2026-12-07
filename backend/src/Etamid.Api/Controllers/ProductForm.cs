namespace Etamid.Api.Controllers;

/// <summary>
/// multipart/form-data body for adding/updating a product with the photo
/// attached in the same request: the product fields plus an optional "image"
/// (jpg/png/webp, up to 10MB). "imagePublicId" is still accepted for a photo
/// uploaded earlier via POST /uploads with purpose "product_image"; when both
/// are sent, the uploaded file wins. The JSON endpoints stay as-is.
/// </summary>
public sealed class ProductForm
{
    public string? Name { get; set; }
    public string? Description { get; set; }
    public decimal Price { get; set; }
    public int Quantity { get; set; }
    public string? ImagePublicId { get; set; }
    public IFormFile? Image { get; set; }
}
