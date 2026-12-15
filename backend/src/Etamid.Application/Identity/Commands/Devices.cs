using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.Notifications;
using Etamid.Domain.Identity;
using Etamid.SharedKernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.Identity.Commands;

public sealed record RegisterDeviceCommand(string DeviceToken, string Platform) : IRequest<Result>;

public sealed class RegisterDeviceValidator : AbstractValidator<RegisterDeviceCommand>
{
    public RegisterDeviceValidator()
    {
        RuleFor(x => x.DeviceToken).NotEmpty().WithErrorCode("REQUIRED").MaximumLength(500).WithErrorCode("TOO_LONG");
        RuleFor(x => x.Platform).Must(v => Enum.TryParse<DevicePlatform>(v, true, out _)).WithErrorCode("INVALID_VALUE");
    }
}

public sealed class RegisterDeviceHandler(IApplicationDbContext db, ICurrentUser currentUser, IClock clock)
    : IRequestHandler<RegisterDeviceCommand, Result>
{
    public async Task<Result> Handle(RegisterDeviceCommand r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var platform = Enum.Parse<DevicePlatform>(r.Platform, true);
        var device = await db.Devices.FirstOrDefaultAsync(d => d.DeviceToken == r.DeviceToken, ct);

        if (device is null)
        {
            db.Devices.Add(new Device
            {
                UserId = userId,
                DeviceToken = r.DeviceToken,
                Platform = platform,
                LastSeenAt = clock.UtcNow,
                IsActive = true
            });
        }
        else
        {
            // A phone that changes owner follows the newest signed-in user.
            device.UserId = userId;
            device.Platform = platform;
            device.LastSeenAt = clock.UtcNow;
            device.IsActive = true;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

public sealed record UnregisterDeviceCommand(string DeviceToken) : IRequest<Result>;

public sealed class UnregisterDeviceHandler(IApplicationDbContext db, ICurrentUser currentUser)
    : IRequestHandler<UnregisterDeviceCommand, Result>
{
    public async Task<Result> Handle(UnregisterDeviceCommand r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var device = await db.Devices.FirstOrDefaultAsync(d => d.DeviceToken == r.DeviceToken && d.UserId == userId, ct);
        if (device is not null)
        {
            device.IsActive = false;
            await db.SaveChangesAsync(ct);
        }
        return Result.Success();
    }
}

/// <summary>
/// Self-test for push: sends a test notification to the caller's own active devices and reports the outcome,
/// so "is FCM wired?" and "is my phone registered?" can be answered without reading server logs.
/// Disabled = FCM is not switched on or the service-account file is missing; NoDevices = this user has no
/// active device (POST /devices was not called as this user, or the user logged out); Failed = FCM rejected
/// it (the reason is in the server log); Sent = at least one device accepted it.
/// </summary>
public sealed record SendTestPushCommand : IRequest<Result<TestPushResultDto>>;

public sealed record TestPushResultDto(string Outcome, int ActiveDevices);

public sealed class SendTestPushHandler(IApplicationDbContext db, ICurrentUser currentUser, IPushNotificationSender push)
    : IRequestHandler<SendTestPushCommand, Result<TestPushResultDto>>
{
    public async Task<Result<TestPushResultDto>> Handle(SendTestPushCommand r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var devices = await db.Devices.AsNoTracking().CountAsync(d => d.UserId == userId && d.IsActive, ct);
        var outcome = await push.SendAsync(userId, "اعتمد", "إشعار تجريبي",
            new Dictionary<string, string> { ["type"] = "test" }, ct);
        return new TestPushResultDto(outcome.ToString(), devices);
    }
}
