using Etamid.Application.Common.Interfaces;
using Etamid.Application.Deals.Services;
using Etamid.Application.Identity.Dtos;
using Etamid.Application.Identity.Errors;
using Etamid.Application.Identity.Services;
using Etamid.Application.Identity.Validation;
using Etamid.Domain.Identity;
using Etamid.Domain.Identity.ValueObjects;
using Etamid.SharedKernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.Identity.Commands;

public sealed record LoginCommand(string Phone, string Password, string? FcmToken = null, string? Platform = null) : IRequest<Result<AuthResultDto>>;

public sealed class LoginValidator : AbstractValidator<LoginCommand>
{
    public LoginValidator()
    {
        RuleFor(x => x.Phone).NotEmpty().WithErrorCode("REQUIRED");
        RuleFor(x => x.Password).NotEmpty().WithErrorCode("REQUIRED");
        RuleFor(x => x.FcmToken).MaximumLength(500).WithErrorCode("TOO_LONG");
        RuleFor(x => x.Platform).Must(v => v is null || Enum.TryParse<DevicePlatform>(v, true, out _))
            .WithErrorCode("INVALID_VALUE");
    }
}

public sealed class LoginHandler(
    IApplicationDbContext db,
    IPasswordHasher hasher,
    IClock clock,
    SessionService sessions,
    UserProfileService profiles,
    AuthAuditService audit,
    EscrowLedgerService ledger) : IRequestHandler<LoginCommand, Result<AuthResultDto>>
{
    public async Task<Result<AuthResultDto>> Handle(LoginCommand r, CancellationToken ct)
    {
        // Login failures are specific on purpose (owner decision 2026-11-09):
        // an unregistered phone and a wrong password get different codes, so
        // phone registration is probeable by design. The dummy verify is
        // still done on the unknown-phone path so the timing does not leak
        // the answer any faster than the message does.
        if (!PhoneNumber.TryParse(r.Phone, out var phone))
        {
            hasher.VerifyDummy(r.Password);
            return IdentityErrors.InvalidPhone;
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.PhoneNormalized == phone.E164 && u.DeletedAt == null, ct);
        if (user is null)
        {
            hasher.VerifyDummy(r.Password);
            return IdentityErrors.PhoneNotRegistered;
        }

        var now = clock.UtcNow;

        if (user.IsLocked(now))
            return IdentityErrors.AccountLocked(user.RemainingLockSeconds(now));

        if (!hasher.Verify(user.PasswordHash, r.Password))
        {
            var locked = user.RecordFailedLogin(now);
            audit.Record(AuthEvent.LoginFailed, user.Id, user.PhoneNormalized);
            if (locked) audit.Record(AuthEvent.AccountLocked, user.Id, user.PhoneNormalized);
            await db.SaveChangesAsync(ct);

            return locked
                ? IdentityErrors.AccountLocked((int)User.LockoutDuration.TotalSeconds)
                : IdentityErrors.WrongPassword;
        }

        if (user.Status == AccountStatus.PendingVerification) return IdentityErrors.AccountNotVerified;
        if (user.Status != AccountStatus.Active) return IdentityErrors.AccountSuspended;

        user.RecordSuccessfulLogin(now);
        audit.Record(AuthEvent.LoginSuccess, user.Id, user.PhoneNormalized);

        // The wallet is active from the moment the user enters the account:
        // no separate activation step. Best-effort: a wallet failure must
        // never block signing in (the manual POST /me/wallet/activate stays
        // as the fallback).
        try
        {
            var wallet = await ledger.GetOrCreateWalletAsync(user.Id, ct);
            if (!wallet.Activated)
            {
                wallet.Activated = true;
                wallet.ActivatedAt = now;
            }
        }
        catch
        {
            // Activation stays pending; the manual endpoint remains available.
        }

        // The app sends its FCM token with the login, so the phone is
        // registered for push without a separate POST /devices call.
        // Optional: old clients that send no token log in as before.
        if (!string.IsNullOrWhiteSpace(r.FcmToken)
            && Enum.TryParse<DevicePlatform>(r.Platform ?? "ios", true, out var platform))
        {
            var token = r.FcmToken.Trim();
            var device = await db.Devices.FirstOrDefaultAsync(d => d.DeviceToken == token, ct);
            if (device is null)
            {
                db.Devices.Add(new Device
                {
                    UserId = user.Id, DeviceToken = token, Platform = platform,
                    LastSeenAt = now, IsActive = true
                });
            }
            else
            {
                // A phone that changes owner follows the newest signed-in user.
                device.UserId = user.Id;
                device.Platform = platform;
                device.LastSeenAt = now;
                device.IsActive = true;
            }
        }

        var pair = await sessions.StartSessionAsync(user, ct);   // saves everything above
        return await profiles.ToAuthResultAsync(pair, ct);
    }
}
