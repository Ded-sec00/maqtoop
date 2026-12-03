using System.Globalization;
using System.Text.Json.Nodes;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Admin;

public sealed record WarrantyReviewOption(
    int Index, int? Duration, string Unit, string Coverage, string Exclusions,
    string GuarantorKind, string GuarantorName, string ClaimProcedure, string StartTerms,
    string ReplacementTerms, WarrantyApproval? Approval)
{
    private string? UnitName => Unit switch { "day" => "يوم", "month" => "شهر", "year" => "سنة", _ => null };
    private string? GuarantorKindName => GuarantorKind switch
    {
        "manufacturer" => "الشركة المصنّعة", "agent" => "الوكيل", "supplier" => "المورد", "other" => "جهة أخرى", _ => null
    };
    public bool IsComplete => Duration is >= 1 and <= 9999 && UnitName != null && GuarantorKindName != null &&
        new[] { Coverage, Exclusions, GuarantorName, ClaimProcedure, StartTerms, ReplacementTerms }.All(x => !string.IsNullOrWhiteSpace(x));
    private static string Shown(string? value) => string.IsNullOrWhiteSpace(value) ? "غير محدد" : value;
    public string Title => $"الخيار {Index + 1} · {DurationText}" + (Approval == null ? "" : " · معتمد");
    private string DurationText => Duration != null && UnitName != null ? $"{Duration} {UnitName}" : "المدة غير مكتملة";
    public string TermsText => string.Join("\n",
        $"المدة — {DurationText}", $"التغطية — {Shown(Coverage)}", $"الاستثناءات — {Shown(Exclusions)}",
        $"الضامن الخاص — {Shown(GuarantorKindName)} · {Shown(GuarantorName)}", $"إجراءات المطالبة عبر مقطوب — {Shown(ClaimProcedure)}",
        $"بداية الضمان — {Shown(StartTerms)}", $"ضمان الجهاز البديل — {Shown(ReplacementTerms)}");
    public string ApprovalText => Approval is { } a
        ? $"معتمد لهذه النسخة · سعر العميل {a.SaleAmount} ر.ي.\nمرجع الاتفاق الخاص — {a.AgreementRef}"
        : IsComplete ? "بانتظار اعتماد الخيار" : "تحتاج شروط هذا الخيار إلى استكمال من التاجر قبل اعتماده.";

    internal static WarrantyReviewOption Read(JsonNode? item, int index, WarrantyApproval? approval = null)
    {
        var fields = item as JsonObject;
        string Text(string key) => fields?[key] is JsonValue field && field.TryGetValue<string>(out var text) ? text : "";
        int? duration = fields?["duration"] is JsonValue number && number.TryGetValue<int>(out var value) ? value : null;
        return new(index, duration, Text("unit"), Text("coverage"), Text("exclusions"), Text("guarantorKind"),
            Text("guarantorName"), Text("claimProcedure"), Text("startTerms"), Text("replacementTerms"), approval);
    }

    internal static IReadOnlyList<WarrantyReviewOption> ReadOptions(JsonNode? content, IReadOnlyList<WarrantyApproval>? approvals = null) =>
        content is JsonArray options
            ? options.Select((item, index) => Read(item, index, approvals?.FirstOrDefault(a => a.OptionIndex == index))).ToArray()
            : [];
}

public sealed record WarrantyApprovalPreview(
    string DraftId, string BranchId, string? MerchantId, int Version, int Revision,
    WarrantyReviewOption Option, string SaleAmount, string AgreementRef, WriteIntent Intent)
{
    public string Summary => $"{Option.Title} · نسخة المحتوى {Revision} · إصدار السجل {Version}\n{Option.TermsText}\n\nسعر العميل — {SaleAmount} ر.ي.\nمرجع الاتفاق الخاص — {AgreementRef}";

    private WarrantyReviewOption? CurrentOption(Draft draft)
    {
        if (draft.Id != DraftId || draft.BranchId != BranchId || draft.MerchantId != MerchantId || draft.Revision != Revision ||
            draft.Content["warrantyOptions"] is not JsonArray options || Option.Index >= options.Count) return null;
        return WarrantyReviewOption.Read(options[Option.Index], Option.Index, draft.WarrantyApprovals.FirstOrDefault(a => a.OptionIndex == Option.Index));
    }

    internal bool MatchesUnapproved(Draft draft) =>
        draft.State == "pending_review" && draft.Version == Version && CurrentOption(draft) == Option;

    internal bool HasRecordedApproval(Draft draft)
    {
        if (draft.Version <= Version || CurrentOption(draft) is not { Approval: { } approval } current ||
            current with { Approval = null } != Option || approval.AgreementRef != AgreementRef) return false;
        const NumberStyles style = NumberStyles.AllowDecimalPoint;
        return decimal.TryParse(approval.SaleAmount, style, CultureInfo.InvariantCulture, out var actual) &&
            decimal.TryParse(SaleAmount, style, CultureInfo.InvariantCulture, out var expected) && actual == expected;
    }
}
