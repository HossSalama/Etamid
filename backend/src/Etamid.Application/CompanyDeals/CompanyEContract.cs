using System.Globalization;
using System.Net;
using System.Text;
using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.Domain.CompanyDeals;
using Etamid.SharedKernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.CompanyDeals;

/// <summary>
/// The electronic contract (العقد الإلكتروني) is not the file the creator
/// uploaded — it is a document generated from the deal itself: the same data
/// as the deal-details page, downloadable by either party as a printable
/// Arabic RTL HTML file. No PDF library: plain HTML with inline styles.
/// </summary>
public sealed record GetCompanyDealEContractQuery(long Id) : IRequest<Result<CompanyEContractDto>>;

public sealed record CompanyEContractDto(string FileName, string Html);

public sealed class GetCompanyDealEContractHandler(IApplicationDbContext db, ICurrentUser currentUser)
    : IRequestHandler<GetCompanyDealEContractQuery, Result<CompanyEContractDto>>
{
    public async Task<Result<CompanyEContractDto>> Handle(GetCompanyDealEContractQuery r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;
        var deal = await db.CompanyDeals.FirstOrDefaultAsync(d => d.Id == r.Id, ct);
        if (deal is null || (deal.CreatorUserId != userId && deal.CounterpartyUserId != userId))
            return CompanyDealErrors.NotFound;
        var detail = await CompanyDealMapper.DetailAsync(db, deal, userId, ct);
        return new CompanyEContractDto($"e-contract-{detail.Number}.html", CompanyEContractDocument.Build(detail));
    }
}

public static class CompanyEContractDocument
{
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
    private static string Text(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : WebUtility.HtmlEncode(value);
    private static string Enc(string value) => WebUtility.HtmlEncode(value);

    public static string Build(CompanyDealDetailDto d)
    {
        var html = new StringBuilder();
        html.Append("""
            <!DOCTYPE html>
            <html lang="ar" dir="rtl">
            <head>
            <meta charset="utf-8">
            <title>العقد الإلكتروني — معاملة رقم 
            """);
        html.Append(d.Number);
        html.Append("""
            </title>
            <style>
            * { box-sizing: border-box; }
            body { font-family: "Segoe UI", Tahoma, Arial, sans-serif; color: #222; margin: 32px; line-height: 1.8; }
            h1 { font-size: 22px; margin: 0 0 4px; }
            h2 { font-size: 17px; margin: 28px 0 8px; border-bottom: 2px solid #c0392b; padding-bottom: 4px; }
            .muted { color: #666; font-size: 13px; }
            .status { display: inline-block; background: #fdecea; color: #c0392b; border-radius: 12px; padding: 2px 12px; font-size: 13px; }
            table { width: 100%; border-collapse: collapse; margin-top: 8px; }
            th, td { border: 1px solid #ccc; padding: 8px 10px; text-align: right; font-size: 14px; vertical-align: top; }
            th { background: #f5f5f5; }
            .footer { margin-top: 32px; font-size: 12px; color: #666; border-top: 1px solid #ddd; padding-top: 12px; }
            @media print { body { margin: 0; } }
            </style>
            </head>
            <body>
            <h1>العقد الإلكتروني</h1>
            <p class="muted">معاملة رقم
            """);
        html.Append(d.Number);
        html.Append(""" — <span class="status">""");
        html.Append(Enc(DealStatusAr(d.Status)));
        html.Append("</span></p>\n");

        // ---- Deal details ----
        html.Append("<h2>بيانات المعاملة</h2>\n<table>\n");
        Row(html, "عنوان المعاملة", Enc(d.Title));
        Row(html, "تفاصيل المعاملة", Text(d.Details));
        Row(html, "الطرف الأول (منشئ المعاملة)", Enc(d.CreatorName));
        Row(html, "الطرف الثاني (الشركة الأخرى)", Enc(d.CounterpartyName));
        Row(html, "هاتف الطرف الثاني", Text(d.CounterpartyPhone));
        Row(html, "كود الطرف الثاني", Text(d.CounterpartyCode));
        Row(html, "القيمة الإجمالية", Money(d.TotalAmount));
        Row(html, "تاريخ بدء المعاملة", Date(d.StartDate));
        Row(html, "تاريخ الإنشاء", DateTime(d.CreatedAt));
        Row(html, "تاريخ الإرسال", DateTime(d.SubmittedAt));
        Row(html, "تاريخ القبول", DateTime(d.AcceptedAt));
        html.Append("</table>\n");

        // ---- Installments ----
        html.Append("<h2>جدول الدفعات</h2>\n<table>\n<tr><th>#</th><th>الدفعة</th><th>المبلغ</th><th>تاريخ الاستحقاق</th><th>الحالة</th></tr>\n");
        var order = 0;
        foreach (var i in d.Installments)
        {
            order++;
            html.Append("<tr><td>").Append(order).Append("</td><td>")
                .Append(Text(i.Label)).Append("</td><td>")
                .Append(Money(i.Amount)).Append("</td><td>")
                .Append(Date(i.DueDate)).Append("</td><td>")
                .Append(Enc(InstallmentStatusAr(i.Status))).Append("</td></tr>\n");
        }
        html.Append("</table>\n");

        // ---- Approval settings ----
        html.Append("<h2>إعدادات اعتماد الدفعات</h2>\n<table>\n");
        Row(html, "إرسال طلب الاعتماد قبل الاستحقاق بـ", d.ApprovalSendDaysBefore is { } send ? $"{send} يوم" : "غير محدد (يدوي)");
        Row(html, "مهلة الرد على طلب الاعتماد", d.ApprovalResponseDays is { } resp ? $"{resp} يوم" : "7 أيام (الافتراضي)");
        Row(html, "ملاحظات الاعتماد", Text(d.ApprovalNotes));
        html.Append("</table>\n");

        // ---- Penalty clause ----
        html.Append("<h2>الشرط الجزائي</h2>\n<table>\n");
        Row(html, "نسبة الغرامة", d.PenaltyPercent is { } pct ? $"{pct.ToString("N2", CultureInfo.InvariantCulture)}% من القيمة الإجمالية" : "لا يوجد شرط جزائي");
        Row(html, "مهلة السماح بعد الاستحقاق", $"{d.PenaltyGraceDays} يوم");
        Row(html, "بنود الشرط الجزائي", Text(d.PenaltyClauses));
        html.Append("</table>\n");

        html.Append("<p class=\"footer\">تم إنشاء هذا العقد إلكترونياً من بيانات المعاملة رقم ");
        html.Append(d.Number);
        html.Append(" عبر منصة اعتمد، وهو يعكس البيانات المسجلة في النظام بتاريخ ");
        html.Append(Date(DateOnly.FromDateTime(System.DateTime.UtcNow)));
        html.Append(".</p>\n</body>\n</html>\n");
        return html.ToString();
    }

    private static void Row(StringBuilder html, string label, string value)
    {
        html.Append("<tr><th>").Append(Enc(label)).Append("</th><td>").Append(value).Append("</td></tr>\n");
    }
}
