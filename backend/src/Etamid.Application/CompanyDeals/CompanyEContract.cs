using System.Globalization;
using System.Reflection;
using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.Domain.CompanyDeals;
using Etamid.SharedKernel;
using MediatR;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Etamid.Application.CompanyDeals;

/// <summary>
/// The electronic contract (العقد الإلكتروني) is not the file the creator
/// uploaded — it is a document generated from the deal itself: the same data
/// as the deal-details page, downloadable by either party as a real PDF.
/// Generated with QuestPDF 2024.12.0 (the last MIT version). It requires
/// the free Community license to be selected in code
/// (QuestPDF.Settings.License = LicenseType.Community, no key) — free for
/// individuals and companies under $1M annual revenue. Arabic is rendered
/// with the Amiri font (OFL), embedded as a resource so rendering never
/// depends on server-installed fonts.
/// </summary>
public sealed record GetCompanyDealEContractQuery(long Id) : IRequest<Result<CompanyEContractDto>>;

public sealed record CompanyEContractDto(string FileName, byte[] Pdf);

public sealed class GetCompanyDealEContractHandler(IApplicationDbContext db, ICurrentUser currentUser)
    : IRequestHandler<GetCompanyDealEContractQuery, Result<CompanyEContractDto>>
{
    public async Task<Result<CompanyEContractDto>> Handle(GetCompanyDealEContractQuery r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;
        var deal = await db.CompanyDeals.FirstOrDefaultAsync(d => d.Id == r.Id, ct);
        if (deal is null || (deal.CreatorUserId != userId && deal.CounterpartyUserId != userId)
            || (deal.CounterpartyUserId == userId && deal.CreatorUserId != userId && deal.Status == CompanyDealStatus.Draft))
            return CompanyDealErrors.NotFound;
        var detail = await CompanyDealMapper.DetailAsync(db, deal, userId, ct);
        return new CompanyEContractDto($"e-contract-{detail.Number}.pdf", CompanyEContractDocument.Build(detail));
    }
}

public static class CompanyEContractDocument
{
    // Amiri streams are kept alive for the process lifetime: QuestPDF/Skia
    // typefaces may keep reading the stream while documents are generated.
    private static readonly object FontLock = new();
    private static bool _fontsRegistered;
    private static MemoryStream? _regularFontStream;
    private static MemoryStream? _boldFontStream;

    private static void EnsureFontsRegistered()
    {
        if (_fontsRegistered) return;
        lock (FontLock)
        {
            if (_fontsRegistered) return;
            // QuestPDF 2024.12 requires a license setting even for the free
            // Community license (free for individuals and companies under
            // $1M annual revenue — see questpdf.com/license). No key needed.
            QuestPDF.Settings.License = LicenseType.Community;
            var assembly = typeof(CompanyEContractDocument).Assembly;
            _regularFontStream = new MemoryStream(ReadEmbeddedFont(assembly,
                "Etamid.Application.CompanyDeals.Fonts.Amiri-Regular.ttf"));
            _boldFontStream = new MemoryStream(ReadEmbeddedFont(assembly,
                "Etamid.Application.CompanyDeals.Fonts.Amiri-Bold.ttf"));
            FontManager.RegisterFont(_regularFontStream);
            FontManager.RegisterFont(_boldFontStream);
            _fontsRegistered = true;
        }
    }

    private static byte[] ReadEmbeddedFont(Assembly assembly, string resourceName)
    {
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded font missing: {resourceName}");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static string DealStatusAr(string status) => status switch
    {
        "draft" => "مسودة",
        "pending" => "بانتظار قبول الطرف الآخر",
        "active" => "نشطة",
        "completed" => "مكتملة",
        "rejected" => "مرفوضة",
        "cancelled" => "ملغاة",
        _ => status
    };

    private static string InstallmentStatusAr(string status) => status switch
    {
        "scheduled" => "مجدولة",
        "awaiting_approval" => "بانتظار الموافقة",
        "approved" => "معتمدة",
        "rejected" => "مرفوضة",
        "paid" => "مدفوعة",
        "overdue" => "متأخرة",
        "penalty_applied" => "مُطبَّق عليها غرامة",
        _ => status
    };

    private static string Money(decimal amount) => $"{amount.ToString("N2", CultureInfo.InvariantCulture)} ر.س";
    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string DateTime(DateTime? value) => value?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "—";
    private static string Text(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;

    public static byte[] Build(CompanyDealDetailDto d)
    {
        EnsureFontsRegistered();
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2, QuestPDF.Infrastructure.Unit.Centimetre);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontFamily("Amiri").FontSize(13).FontColor(Colors.Grey.Darken3));

                page.Content().ContentFromRightToLeft().Column(col =>
                {
                    col.Spacing(6);

                    col.Item().Text("العقد الإلكتروني").FontSize(24).Bold().FontColor(Colors.Black);
                    col.Item().Text(text =>
                    {
                        text.Span("معاملة رقم ").SemiBold();
                        text.Span(d.Number.ToString(CultureInfo.InvariantCulture)).SemiBold();
                        text.Span(" — ").SemiBold();
                        text.Span(DealStatusAr(d.Status)).SemiBold().FontColor(Colors.Red.Medium);
                    });

                    // ---- Deal details ----
                    SectionTitle(col, "بيانات المعاملة");
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(210);
                            columns.RelativeColumn();
                        });
                        DetailRow(table, "عنوان المعاملة", d.Title);
                        DetailRow(table, "تفاصيل المعاملة", Text(d.Details));
                        DetailRow(table, "الطرف الأول (منشئ المعاملة)", d.CreatorName);
                        DetailRow(table, "الطرف الثاني (الشركة الأخرى)", d.CounterpartyName);
                        DetailRow(table, "هاتف الطرف الثاني", Text(d.CounterpartyPhone));
                        DetailRow(table, "كود الطرف الثاني", Text(d.CounterpartyCode));
                        DetailRow(table, "القيمة الإجمالية", Money(d.TotalAmount));
                        DetailRow(table, "تاريخ بدء المعاملة", Date(d.StartDate));
                        DetailRow(table, "تاريخ الإنشاء", DateTime(d.CreatedAt));
                        DetailRow(table, "تاريخ الإرسال", DateTime(d.SubmittedAt));
                        DetailRow(table, "تاريخ القبول", DateTime(d.AcceptedAt));
                    });

                    // ---- Installments ----
                    SectionTitle(col, "جدول الدفعات");
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(28);
                            columns.RelativeColumn();
                            columns.ConstantColumn(120);
                            columns.ConstantColumn(105);
                            columns.ConstantColumn(120);
                        });
                        table.Header(header =>
                        {
                            HeaderCell(header, "#");
                            HeaderCell(header, "الدفعة");
                            HeaderCell(header, "المبلغ");
                            HeaderCell(header, "تاريخ الاستحقاق");
                            HeaderCell(header, "الحالة");
                        });
                        var order = 0;
                        foreach (var i in d.Installments)
                        {
                            order++;
                            BodyCell(table, order.ToString(CultureInfo.InvariantCulture));
                            BodyCell(table, Text(i.Label));
                            BodyCell(table, Money(i.Amount));
                            BodyCell(table, Date(i.DueDate));
                            BodyCell(table, InstallmentStatusAr(i.Status));
                        }
                    });

                    // ---- Approval settings ----
                    SectionTitle(col, "إعدادات اعتماد الدفعات");
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(210);
                            columns.RelativeColumn();
                        });
                        DetailRow(table, "إرسال طلب الاعتماد قبل الاستحقاق بـ",
                            d.ApprovalSendDaysBefore is { } send ? $"{send} يوم" : "7 أيام (الافتراضي)");
                        DetailRow(table, "مهلة الرد على طلب الاعتماد",
                            d.ApprovalResponseDays is { } resp ? $"{resp} يوم" : "7 أيام (الافتراضي)");
                        DetailRow(table, "ملاحظات الاعتماد", Text(d.ApprovalNotes));
                    });

                    // ---- Penalty clause ----
                    SectionTitle(col, "الشرط الجزائي");
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(210);
                            columns.RelativeColumn();
                        });
                        DetailRow(table, "نسبة الغرامة",
                            d.PenaltyPercent is { } pct
                                ? $"{pct.ToString("N2", CultureInfo.InvariantCulture)}% من القيمة الإجمالية"
                                : "لا يوجد شرط جزائي");
                        // Design-fixed grace: penalty applies 30 days after due date.
                        DetailRow(table, "مهلة السماح بعد الاستحقاق", "30 يوم");
                        DetailRow(table, "بنود الشرط الجزائي", Text(d.PenaltyClauses));
                    });

                    col.Item().PaddingTop(16).Text(text =>
                    {
                        text.Span("تم إنشاء هذا العقد إلكترونياً من بيانات المعاملة رقم ").FontSize(11).FontColor(Colors.Grey.Medium);
                        text.Span(d.Number.ToString(CultureInfo.InvariantCulture)).FontSize(11).FontColor(Colors.Grey.Medium);
                        text.Span(" عبر منصة اعتمد، وهو يعكس البيانات المسجلة في النظام بتاريخ ").FontSize(11).FontColor(Colors.Grey.Medium);
                        text.Span(Date(DateOnly.FromDateTime(System.DateTime.UtcNow))).FontSize(11).FontColor(Colors.Grey.Medium);
                        text.Span(".").FontSize(11).FontColor(Colors.Grey.Medium);
                    });
                });
            });
        }).GeneratePdf();
    }

    private static void SectionTitle(ColumnDescriptor col, string title)
        => col.Item().PaddingTop(14).PaddingBottom(2)
            .BorderBottom(2).BorderColor(Colors.Red.Medium)
            .Text(title).FontSize(17).Bold().FontColor(Colors.Black);

    private static void DetailRow(TableDescriptor table, string label, string value)
    {
        table.Cell().PaddingVertical(5).PaddingLeft(4).Text(label).FontColor(Colors.Grey.Medium);
        table.Cell().PaddingVertical(5).Text(value).SemiBold().FontColor(Colors.Black);
    }

    private static void HeaderCell(TableCellDescriptor header, string text)
        => header.Cell().Background(Colors.Grey.Lighten4).Padding(6)
            .Text(text).Bold().FontColor(Colors.Black);

    private static void BodyCell(TableDescriptor table, string text)
        => table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(6)
            .Text(text).FontColor(Colors.Black);
}
