using Etamid.Application.Files;
using Etamid.Application.Identity.Commands;
using Microsoft.AspNetCore.Mvc;

namespace Etamid.Api.Controllers;

public sealed partial class MeController
{
    // ---------- Avatar
    [HttpPost("avatar")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(FileUploadService.MaxBytes + 1_048_576)]
    public async Task<IActionResult> UploadAvatar([FromForm] FileForm form, CancellationToken ct)
    {
        if (form.File is null || form.File.Length == 0)
            return Respond<AvatarDto>(FileErrors.Required);

        await using var stream = form.File.OpenReadStream();
        return Respond(await Sender.Send(new UploadAvatarCommand(stream, form.File.FileName), ct), "AVATAR_UPDATED");
    }

    // ---------- Bank account
    [HttpGet("bank-account")]
    public async Task<IActionResult> GetBankAccount(CancellationToken ct)
        => Respond(await Sender.Send(new GetMyBankAccountQuery(), ct));

    [HttpPut("bank-account")]
    public async Task<IActionResult> SaveBankAccount(SaveBankAccountCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command, ct), "BANK_ACCOUNT_SAVED");

    // ---------- Nafath
    [HttpPost("kyc/nafath/start")]
    public async Task<IActionResult> StartNafath(CancellationToken ct)
        => Respond(await Sender.Send(new StartNafathCommand(), ct), "NAFATH_STARTED");

    [HttpGet("kyc/nafath/status")]
    public async Task<IActionResult> NafathStatus([FromQuery] string requestId, CancellationToken ct)
        => Respond(await Sender.Send(new GetNafathStatusQuery(requestId), ct));

    // ---------- Store
    [HttpGet("store")]
    public async Task<IActionResult> GetStore(CancellationToken ct)
        => Respond(await Sender.Send(new GetMyStoreQuery(), ct));

    [HttpPut("store")]
    [Consumes("application/json")]
    public async Task<IActionResult> SaveStore(SaveMyStoreCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command, ct), "STORE_SAVED");

    /// <summary>
    /// Save the store with the banner attached in the same request:
    /// multipart/form-data with storeName, categoryId and an optional
    /// "banner". The JSON endpoint above stays as-is. The file goes through
    /// the same upload rules as POST /uploads (jpg/png/webp, up to 10MB).
    /// Hidden from Swagger: an OpenAPI path holds one operation per method.
    /// </summary>
    [HttpPut("store")]
    [Consumes("multipart/form-data")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [RequestSizeLimit(FileUploadService.MaxBytes + 1_048_576)]
    public async Task<IActionResult> SaveStoreFromForm([FromForm] StoreForm form, CancellationToken ct)
    {
        var bannerFileId = form.BannerFileId;
        if (form.Banner is not null && form.Banner.Length > 0)
        {
            await using var stream = form.Banner.OpenReadStream();
            var uploaded = await Sender.Send(new UploadFileCommand(stream, form.Banner.FileName, "store_banner"), ct);
            if (uploaded.IsFailure) return Respond<StoreDto?>(uploaded.Error);
            bannerFileId = uploaded.Value.FileId;
        }

        var command = new SaveMyStoreCommand(form.StoreName ?? string.Empty, form.CategoryId, bannerFileId);
        return Respond(await Sender.Send(command, ct), "STORE_SAVED");
    }

    // ---------- Products (the seller's own catalog, managed from the store editor)
    [HttpGet("products")]
    public async Task<IActionResult> ListMyProducts(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => RespondPaged(await Sender.Send(new ListMyProductsQuery(page, pageSize), ct));

    [HttpPost("products")]
    [Consumes("application/json")]
    public async Task<IActionResult> AddProduct(AddProductCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command, ct), "PRODUCT_SAVED", StatusCodes.Status201Created);

    /// <summary>
    /// Add a product with the photo attached in the same request:
    /// multipart/form-data with name, description, price, quantity and an
    /// optional "image". The JSON endpoint above stays as-is. The file goes
    /// through the same upload rules as POST /uploads (jpg/png/webp, up to
    /// 10MB). Hidden from Swagger: an OpenAPI path holds one operation per
    /// method.
    /// </summary>
    [HttpPost("products")]
    [Consumes("multipart/form-data")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [RequestSizeLimit(FileUploadService.MaxBytes + 1_048_576)]
    public async Task<IActionResult> AddProductFromForm([FromForm] ProductForm form, CancellationToken ct)
    {
        var imagePublicId = form.ImagePublicId;
        if (form.Image is not null && form.Image.Length > 0)
        {
            await using var stream = form.Image.OpenReadStream();
            var uploaded = await Sender.Send(new UploadFileCommand(stream, form.Image.FileName, "product_image"), ct);
            if (uploaded.IsFailure) return Respond<ProductDto>(uploaded.Error);
            imagePublicId = uploaded.Value.FileId;
        }

        var command = new AddProductCommand(
            form.Name ?? string.Empty, form.Description, form.Price, form.Quantity, imagePublicId);
        return Respond(await Sender.Send(command, ct), "PRODUCT_SAVED", StatusCodes.Status201Created);
    }

    [HttpPut("products/{id:long}")]
    [Consumes("application/json")]
    public async Task<IActionResult> UpdateProduct(long id, UpdateProductCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { Id = id }, ct), "PRODUCT_SAVED");

    /// <summary>
    /// Update a product with the photo attached in the same request:
    /// multipart/form-data, same fields as <see cref="AddProductFromForm"/>.
    /// The JSON endpoint above stays as-is. Hidden from Swagger.
    /// </summary>
    [HttpPut("products/{id:long}")]
    [Consumes("multipart/form-data")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [RequestSizeLimit(FileUploadService.MaxBytes + 1_048_576)]
    public async Task<IActionResult> UpdateProductFromForm(long id, [FromForm] ProductForm form, CancellationToken ct)
    {
        var imagePublicId = form.ImagePublicId;
        if (form.Image is not null && form.Image.Length > 0)
        {
            await using var stream = form.Image.OpenReadStream();
            var uploaded = await Sender.Send(new UploadFileCommand(stream, form.Image.FileName, "product_image"), ct);
            if (uploaded.IsFailure) return Respond<ProductDto>(uploaded.Error);
            imagePublicId = uploaded.Value.FileId;
        }

        var command = new UpdateProductCommand(
            id, form.Name ?? string.Empty, form.Description, form.Price, form.Quantity, imagePublicId);
        return Respond(await Sender.Send(command, ct), "PRODUCT_SAVED");
    }

    [HttpDelete("products/{id:long}")]
    public async Task<IActionResult> DeleteProduct(long id, CancellationToken ct)
        => Respond(await Sender.Send(new DeleteProductCommand(id), ct), "PRODUCT_DELETED");

    [HttpPost("products/import")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(FileUploadService.MaxBytes + 1_048_576)]
    public async Task<IActionResult> ImportProducts([FromForm] FileForm form, CancellationToken ct)
    {
        if (form.File is null) return Respond(SharedKernel.Result.Failure(FileErrors.Required));
        return Respond(await Sender.Send(
            new ImportProductsCommand(form.File.OpenReadStream(), form.File.FileName), ct), "PRODUCT_IMPORTED");
    }

    [HttpGet("products/template")]
    public IActionResult DownloadProductTemplate()
        => File(ProductTemplate.Build(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "etamid-products-template.xlsx");

    // ---------- Addresses
    [HttpGet("addresses")]
    public async Task<IActionResult> ListAddresses(CancellationToken ct)
        => Respond(await Sender.Send(new ListMyAddressesQuery(), ct));

    [HttpGet("addresses/default")]
    public async Task<IActionResult> GetDefaultAddress(CancellationToken ct)
        => Respond(await Sender.Send(new GetDefaultAddressQuery(), ct));

    [HttpPost("addresses")]
    public async Task<IActionResult> AddAddress(AddAddressCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command, ct), "ADDRESS_SAVED", StatusCodes.Status201Created);

    [HttpPut("addresses/{id:long}")]
    public async Task<IActionResult> UpdateAddress(long id, UpdateAddressCommand command, CancellationToken ct)
        => Respond(await Sender.Send(command with { Id = id }, ct), "ADDRESS_SAVED");

    [HttpPut("addresses/{id:long}/default")]
    public async Task<IActionResult> SetDefaultAddress(long id, CancellationToken ct)
        => Respond(await Sender.Send(new SetDefaultAddressCommand(id), ct), "ADDRESS_SAVED");

    [HttpDelete("addresses/{id:long}")]
    public async Task<IActionResult> DeleteAddress(long id, CancellationToken ct)
        => Respond(await Sender.Send(new DeleteAddressCommand(id), ct), "ADDRESS_DELETED");
}
