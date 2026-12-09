using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.Identity.Validation;
using Etamid.Domain.Identity;
using Etamid.Domain.Identity.ValueObjects;
using Etamid.SharedKernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.Identity.Commands;

public sealed record AddressDto(
    long Id, string? Label, string RecipientName, string RecipientPhone, string City, string? District, string? Street,
    string? BuildingNo, string? PostalCode, string? AdditionalNo, string? Floor, string FullText, decimal? Latitude, decimal? Longitude, bool IsDefault);

internal static class AddressMapper
{
    public const int MaxPerUser = 10;

    public static AddressDto ToDto(Address a)
    {
        var phone = PhoneNumber.TryParse(a.RecipientPhone, out var p) ? p!.Local : a.RecipientPhone;
        return new AddressDto(a.Id, a.Label, a.RecipientName, phone, a.City, a.District, a.Street, a.BuildingNo,
            a.PostalCode, a.AdditionalNo, a.Floor, a.FullText, a.Latitude, a.Longitude, a.IsDefault);
    }

    public static string FullText(string city, string? district, string? street, string? buildingNo, string? postalCode)
    {
        var line = string.Join(" ", new[] { buildingNo, street }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var parts = new[] { line, district, city, postalCode }.Where(s => !string.IsNullOrWhiteSpace(s));
        return string.Join("، ", parts!.Select(s => s!.Trim()));
    }

    public static void Fill(Address a, string? Label, string RecipientName, string RecipientPhone, string City, string? District, string? Street, string? BuildingNo, string? PostalCode, string? AdditionalNo, string? Floor, decimal? Latitude, decimal? Longitude)
    {
        a.Label = Clean(Label);
        a.RecipientName = RecipientName.Trim();
        a.RecipientPhone = PhoneNumber.TryParse(RecipientPhone, out var phone) ? phone!.E164 : RecipientPhone;
        a.City = City.Trim();
        a.District = Clean(District);
        a.Street = Clean(Street);
        a.BuildingNo = Clean(BuildingNo);
        a.PostalCode = Clean(PostalCode);
        a.AdditionalNo = Clean(AdditionalNo);
        a.Floor = Clean(Floor);
        a.Latitude = Latitude;
        a.Longitude = Longitude;
        a.FullText = FullText(a.City, a.District, a.Street, a.BuildingNo, a.PostalCode);
    }

    /// <summary>
    /// The app's address form sends no recipient or city: the server fills them
    /// from the profile (name + phone) and leaves the city empty. Explicit values
    /// always win; the profile is only read when something is missing.
    /// </summary>
    public static async Task<(string RecipientName, string RecipientPhone, string City)> ResolveRecipientAsync(
        IApplicationDbContext db, long userId, string? recipientName, string? recipientPhone, string? city, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(recipientName) && !string.IsNullOrWhiteSpace(recipientPhone) && !string.IsNullOrWhiteSpace(city))
            return (recipientName!, recipientPhone!, city!);
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.Name, u.PhoneNormalized }).FirstOrDefaultAsync(ct);
        return (
            string.IsNullOrWhiteSpace(recipientName) ? user?.Name ?? string.Empty : recipientName,
            string.IsNullOrWhiteSpace(recipientPhone) ? user?.PhoneNormalized ?? string.Empty : recipientPhone,
            string.IsNullOrWhiteSpace(city) ? string.Empty : city);
    }

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

// ---------- List
public sealed record ListMyAddressesQuery : IRequest<Result<IReadOnlyList<AddressDto>>>;

public sealed class ListMyAddressesHandler(IApplicationDbContext db, ICurrentUser currentUser)
    : IRequestHandler<ListMyAddressesQuery, Result<IReadOnlyList<AddressDto>>>
{
    public async Task<Result<IReadOnlyList<AddressDto>>> Handle(ListMyAddressesQuery request, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var items = await db.Addresses.AsNoTracking()
            .Where(a => a.UserId == userId)
            .OrderByDescending(a => a.IsDefault).ThenByDescending(a => a.Id)
            .ToListAsync(ct);

        IReadOnlyList<AddressDto> result = items.Select(AddressMapper.ToDto).ToList();
        return Result.Success(result);
    }
}

// ---------- Default (single)
public sealed record GetDefaultAddressQuery : IRequest<Result<AddressDto?>>;

public sealed class GetDefaultAddressHandler(IApplicationDbContext db, ICurrentUser currentUser)
    : IRequestHandler<GetDefaultAddressQuery, Result<AddressDto?>>
{
    public async Task<Result<AddressDto?>> Handle(GetDefaultAddressQuery request, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var address = await db.Addresses.AsNoTracking()
            .Where(a => a.UserId == userId && a.IsDefault)
            .OrderByDescending(a => a.Id)
            .FirstOrDefaultAsync(ct);

        return Result.Success(address is null ? null : AddressMapper.ToDto(address));
    }
}

// ---------- Add
public sealed record AddAddressCommand(string? Label = null, string? RecipientName = null, string? RecipientPhone = null, string? City = null, string? District = null, string? Street = null, string? BuildingNo = null, string? PostalCode = null, string? AdditionalNo = null, string? Floor = null, decimal? Latitude = null, decimal? Longitude = null) : IRequest<Result<AddressDto>>;

public sealed class AddAddressValidator : AbstractValidator<AddAddressCommand>
{
    public AddAddressValidator()
    {
        RuleFor(x => x.Label!).MaximumLength(50).WithErrorCode("TOO_LONG").When(x => x.Label is not null);
        RuleFor(x => x.RecipientName!).MaximumLength(150).WithErrorCode("TOO_LONG").When(x => x.RecipientName is not null);
        RuleFor(x => x.RecipientPhone!).Must(p => PhoneNumber.TryParse(p, out _)).WithErrorCode("INVALID_PHONE").When(x => x.RecipientPhone is not null);
        RuleFor(x => x.City!).MaximumLength(80).WithErrorCode("TOO_LONG").When(x => x.City is not null);
        RuleFor(x => x.District!).MaximumLength(80).WithErrorCode("TOO_LONG").When(x => x.District is not null);
        RuleFor(x => x.Street!).MaximumLength(150).WithErrorCode("TOO_LONG").When(x => x.Street is not null);
        RuleFor(x => x.BuildingNo!).MaximumLength(20).WithErrorCode("TOO_LONG").When(x => x.BuildingNo is not null);
        RuleFor(x => x.PostalCode!).MaximumLength(10).WithErrorCode("TOO_LONG").When(x => x.PostalCode is not null);
        RuleFor(x => x.AdditionalNo!).MaximumLength(10).WithErrorCode("TOO_LONG").When(x => x.AdditionalNo is not null);
        RuleFor(x => x.Floor!).MaximumLength(10).WithErrorCode("TOO_LONG").When(x => x.Floor is not null);
        RuleFor(x => x.Latitude!.Value).InclusiveBetween(-90m, 90m).WithErrorCode("INVALID_VALUE").When(x => x.Latitude.HasValue);
        RuleFor(x => x.Longitude!.Value).InclusiveBetween(-180m, 180m).WithErrorCode("INVALID_VALUE").When(x => x.Longitude.HasValue);
    }
}

public sealed class AddAddressHandler(IApplicationDbContext db, ICurrentUser currentUser, IClock clock)
    : IRequestHandler<AddAddressCommand, Result<AddressDto>>
{
    public async Task<Result<AddressDto>> Handle(AddAddressCommand c, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var existing = await db.Addresses.Where(a => a.UserId == userId).CountAsync(ct);
        if (existing >= AddressMapper.MaxPerUser)
        {
            // Override: the list is full, so the oldest saved address that is
            // not the default is retired (the same soft delete as
            // DELETE /me/addresses/{id}) to make room for the new one. The
            // retirement never deletes the default address.
            var oldest = await db.Addresses.Where(a => a.UserId == userId && !a.IsDefault)
                .OrderBy(a => a.Id)
                .FirstOrDefaultAsync(ct);
            if (oldest is null) return Error.Validation("ADDRESS_LIMIT_REACHED");
            oldest.DeletedAt = clock.UtcNow;
        }

        // Every newly added address becomes the default: the previous default
        // loses the flag, so the newest address is always the one funding and
        // acceptance pick up on their own.
        var previousDefaults = await db.Addresses.Where(a => a.UserId == userId && a.IsDefault).ToListAsync(ct);
        foreach (var previous in previousDefaults) previous.IsDefault = false;

        var (recipientName, recipientPhone, city) = await AddressMapper.ResolveRecipientAsync(db, userId, c.RecipientName, c.RecipientPhone, c.City, ct);
        var address = new Address { UserId = userId, IsDefault = true };
        AddressMapper.Fill(address, c.Label, recipientName, recipientPhone, city, c.District, c.Street, c.BuildingNo, c.PostalCode, c.AdditionalNo, c.Floor, c.Latitude, c.Longitude);
        db.Addresses.Add(address);
        await db.SaveChangesAsync(ct);

        return AddressMapper.ToDto(address);
    }
}

// ---------- Update (Id comes from the route)
public sealed record UpdateAddressCommand(long Id, string? Label = null, string? RecipientName = null, string? RecipientPhone = null, string? City = null, string? District = null, string? Street = null, string? BuildingNo = null, string? PostalCode = null, string? AdditionalNo = null, string? Floor = null, decimal? Latitude = null, decimal? Longitude = null) : IRequest<Result<AddressDto>>;

public sealed class UpdateAddressValidator : AbstractValidator<UpdateAddressCommand>
{
    public UpdateAddressValidator()
    {
        RuleFor(x => x.Label!).MaximumLength(50).WithErrorCode("TOO_LONG").When(x => x.Label is not null);
        RuleFor(x => x.RecipientName!).MaximumLength(150).WithErrorCode("TOO_LONG").When(x => x.RecipientName is not null);
        RuleFor(x => x.RecipientPhone!).Must(p => PhoneNumber.TryParse(p, out _)).WithErrorCode("INVALID_PHONE").When(x => x.RecipientPhone is not null);
        RuleFor(x => x.City!).MaximumLength(80).WithErrorCode("TOO_LONG").When(x => x.City is not null);
        RuleFor(x => x.District!).MaximumLength(80).WithErrorCode("TOO_LONG").When(x => x.District is not null);
        RuleFor(x => x.Street!).MaximumLength(150).WithErrorCode("TOO_LONG").When(x => x.Street is not null);
        RuleFor(x => x.BuildingNo!).MaximumLength(20).WithErrorCode("TOO_LONG").When(x => x.BuildingNo is not null);
        RuleFor(x => x.PostalCode!).MaximumLength(10).WithErrorCode("TOO_LONG").When(x => x.PostalCode is not null);
        RuleFor(x => x.AdditionalNo!).MaximumLength(10).WithErrorCode("TOO_LONG").When(x => x.AdditionalNo is not null);
        RuleFor(x => x.Floor!).MaximumLength(10).WithErrorCode("TOO_LONG").When(x => x.Floor is not null);
        RuleFor(x => x.Latitude!.Value).InclusiveBetween(-90m, 90m).WithErrorCode("INVALID_VALUE").When(x => x.Latitude.HasValue);
        RuleFor(x => x.Longitude!.Value).InclusiveBetween(-180m, 180m).WithErrorCode("INVALID_VALUE").When(x => x.Longitude.HasValue);
    }
}

public sealed class UpdateAddressHandler(IApplicationDbContext db, ICurrentUser currentUser)
    : IRequestHandler<UpdateAddressCommand, Result<AddressDto>>
{
    public async Task<Result<AddressDto>> Handle(UpdateAddressCommand c, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var address = await db.Addresses.FirstOrDefaultAsync(a => a.Id == c.Id && a.UserId == userId, ct);
        if (address is null) return Error.NotFound("ADDRESS_NOT_FOUND");

        var (recipientName, recipientPhone, city) = await AddressMapper.ResolveRecipientAsync(db, userId, c.RecipientName, c.RecipientPhone, c.City, ct);
        AddressMapper.Fill(address, c.Label, recipientName, recipientPhone, city, c.District, c.Street, c.BuildingNo, c.PostalCode, c.AdditionalNo, c.Floor, c.Latitude, c.Longitude);
        await db.SaveChangesAsync(ct);

        return AddressMapper.ToDto(address);
    }
}

// ---------- Set default
public sealed record SetDefaultAddressCommand(long Id) : IRequest<Result>;

public sealed class SetDefaultAddressHandler(IApplicationDbContext db, ICurrentUser currentUser)
    : IRequestHandler<SetDefaultAddressCommand, Result>
{
    public async Task<Result> Handle(SetDefaultAddressCommand c, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var all = await db.Addresses.Where(a => a.UserId == userId).ToListAsync(ct);
        var target = all.FirstOrDefault(a => a.Id == c.Id);
        if (target is null) return Error.NotFound("ADDRESS_NOT_FOUND");

        foreach (var a in all) a.IsDefault = a.Id == target.Id;
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------- Delete (soft)
public sealed record DeleteAddressCommand(long Id) : IRequest<Result>;

public sealed class DeleteAddressHandler(IApplicationDbContext db, ICurrentUser currentUser, IClock clock)
    : IRequestHandler<DeleteAddressCommand, Result>
{
    public async Task<Result> Handle(DeleteAddressCommand c, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var all = await db.Addresses.Where(a => a.UserId == userId).ToListAsync(ct);
        var target = all.FirstOrDefault(a => a.Id == c.Id);
        if (target is null) return Error.NotFound("ADDRESS_NOT_FOUND");

        target.DeletedAt = clock.UtcNow;
        if (target.IsDefault)
        {
            target.IsDefault = false;
            var next = all.Where(a => a.Id != target.Id).OrderByDescending(a => a.Id).FirstOrDefault();
            if (next is not null) next.IsDefault = true;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
