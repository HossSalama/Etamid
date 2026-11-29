using Etamid.Application.Common;
using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.SharedKernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.Identity.Queries;

/// <summary>One row of the Privacy screen's permissions list: what the app accesses and why.</summary>
public sealed record PrivacyPermissionDto(string Code, string Title, string Description);

/// <summary>One login session: a refresh-token family.</summary>
public sealed record SessionDto(
    Guid SessionId,
    DateTime CreatedAt,
    DateTime LastActiveAt,
    string? UserAgent,
    bool IsCurrent);

/// <summary>The whole Privacy &amp; Security screen in one call: permissions + sessions, both flat lists.</summary>
public sealed record PrivacyScreenDto(
    IReadOnlyList<PrivacyPermissionDto> Permissions,
    IReadOnlyList<SessionDto> Sessions);

// ---------- Privacy screen (one endpoint for the whole screen)
public sealed record GetPrivacyScreenQuery : IRequest<Result<PrivacyScreenDto>>;

public sealed class GetPrivacyScreenHandler(IApplicationDbContext db, ICurrentUser currentUser, IClock clock)
    : IRequestHandler<GetPrivacyScreenQuery, Result<PrivacyScreenDto>>
{
    // The location text is the client's wording; the photos/files texts are
    // drafts in the same style — the client confirms the wording.
    private static readonly (string Code, string TitleAr, string TitleEn, string DescriptionAr, string DescriptionEn)[] PermissionItems =
    [
        (
            "location",
            "استخدام الموقع الجغرافي",
            "Location Access",
            "يطلب التطبيق الوصول إلى موقعك الجغرافي لتحديد مكانك الحالي وتسهيل اختيار عنوان التوصيل بدقة، مما يساعد على توصيل الطلبات إلى الموقع الصحيح. يمكنك السماح بالوصول إلى الموقع أثناء استخدام التطبيق فقط، كما يمكنك التحكم في صلاحية الوصول إلى الموقع أو إيقافها في أي وقت من إعدادات جهازك.",
            "The app requests access to your location to determine your current place and help you choose the delivery address accurately, so orders reach the correct location. You can allow location access only while using the app, and you can change or turn off this permission at any time from your device settings."
        ),
        (
            "photos",
            "الصور",
            "Photos",
            "يطلب التطبيق الوصول إلى صورك لاختيار صورة من معرض الصور، مثل الصورة الشخصية وصور المنتجات ومرفقات النزاعات والتذاكر. يمكنك السماح بالوصول إلى كل الصور أو إلى صور محددة فقط، كما يمكنك التحكم في صلاحية الوصول إلى الصور أو إيقافها في أي وقت من إعدادات جهازك.",
            "The app requests access to your photos so you can pick an image from your gallery, such as your profile picture, product photos, and dispute or ticket attachments. You can allow access to all photos or only selected ones, and you can change or turn off this permission at any time from your device settings."
        ),
        (
            "files",
            "الملفات",
            "Files",
            "يطلب التطبيق الوصول إلى ملفات جهازك لرفع المستندات، مثل إرفاق ملف في نزاع أو تذكرة دعم. يتم الوصول إلى الملف الذي تختاره فقط، ويمكنك التحكم في صلاحية الوصول إلى الملفات أو إيقافها في أي وقت من إعدادات جهازك.",
            "The app requests access to files on your device so you can upload documents, such as attaching a file to a dispute or a support ticket. Only the file you choose is accessed, and you can change or turn off this permission at any time from your device settings."
        ),
    ];

    public async Task<Result<PrivacyScreenDto>> Handle(GetPrivacyScreenQuery request, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        IReadOnlyList<PrivacyPermissionDto> permissions = PermissionItems
            .Select(i => new PrivacyPermissionDto(
                i.Code,
                LanguageHelper.Pick(i.TitleAr, i.TitleEn),
                LanguageHelper.Pick(i.DescriptionAr, i.DescriptionEn)))
            .ToList();

        // A session is a refresh-token family: one family per sign-in, rotated on
        // every refresh. Only families with a live token count as active.
        // (DeviceId is never set at sign-in, so device platform/version are not
        // reachable from a session — UserAgent is the only device hint stored.)
        var now = clock.UtcNow;
        var tokens = await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(ct);

        IReadOnlyList<SessionDto> sessions = tokens
            .GroupBy(t => t.FamilyId)
            .Select(g =>
            {
                var newest = g.First(); // ordered by CreatedAt desc
                return new SessionDto(
                    g.Key,
                    g.Min(t => t.CreatedAt),
                    newest.CreatedAt,
                    newest.UserAgent,
                    currentUser.SessionId == g.Key);
            })
            .OrderByDescending(s => s.IsCurrent)
            .ThenByDescending(s => s.LastActiveAt)
            .ToList();

        return Result.Success(new PrivacyScreenDto(permissions, sessions));
    }
}
