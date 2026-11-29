using System.Text.Json.Serialization;
using Etamid.Application.Common;
using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.SharedKernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.Identity.Queries;

/// <summary>One row of the Privacy screen: a permission, or verification + sessions.</summary>
public sealed record PrivacyScreenItemDto(
    string Code,
    string Title,
    string Description,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<SessionDto>? Sessions);

/// <summary>One login session: a refresh-token family.</summary>
public sealed record SessionDto(
    Guid SessionId,
    DateTime CreatedAt,
    DateTime LastActiveAt,
    string? UserAgent,
    bool IsCurrent);

// ---------- Privacy screen (one endpoint for the whole screen)
public sealed record GetPrivacyScreenQuery : IRequest<Result<IReadOnlyList<PrivacyScreenItemDto>>>;

public sealed class GetPrivacyScreenHandler(IApplicationDbContext db, ICurrentUser currentUser, IClock clock)
    : IRequestHandler<GetPrivacyScreenQuery, Result<IReadOnlyList<PrivacyScreenItemDto>>>
{
    // The location text is the client's wording; the photos/files texts and the
    // verification text are drafts in the same style — the client confirms the wording.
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

    private const string VerificationTitleAr = "التحقق والجلسات";
    private const string VerificationTitleEn = "Verification and Sessions";
    private const string VerificationDescriptionAr = "يعرض التطبيق هنا حالة التحقق من حسابك والجلسات النشطة لمساعدتك في الحفاظ على أمان حسابك. يمكنك مراجعة الأجهزة التي سجّلت الدخول إلى حسابك وتسجيل الخروج من أي جلسة لا تعرفها في أي وقت من هذه الشاشة.";
    private const string VerificationDescriptionEn = "The app shows your account verification status and active sessions here to help you keep your account secure. You can review the devices signed in to your account and sign out any session you don't recognize at any time from this screen.";

    public async Task<Result<IReadOnlyList<PrivacyScreenItemDto>>> Handle(GetPrivacyScreenQuery request, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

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

        // Each permission keeps its own title; the sessions live under the
        // verification row, the last row of the flat list.
        IReadOnlyList<PrivacyScreenItemDto> items = PermissionItems
            .Select(i => new PrivacyScreenItemDto(
                i.Code,
                LanguageHelper.Pick(i.TitleAr, i.TitleEn),
                LanguageHelper.Pick(i.DescriptionAr, i.DescriptionEn),
                null))
            .Append(new PrivacyScreenItemDto(
                "verification-sessions",
                LanguageHelper.Pick(VerificationTitleAr, VerificationTitleEn),
                LanguageHelper.Pick(VerificationDescriptionAr, VerificationDescriptionEn),
                sessions))
            .ToList();

        return Result.Success(items);
    }
}
