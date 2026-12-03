using System.Text.Json.Nodes;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Admin;

public sealed partial class AdminViewModel
{
    private WarrantyApprovalPreview? pendingWarranty;
    private string warrantySaleAmount = "", warrantyAgreementRef = "";
    public IReadOnlyList<WarrantyReviewOption> WarrantyOptions { get; private set; } = [];
    public WarrantyReviewOption? SelectedWarrantyOption { get; private set; }
    public WarrantyApprovalPreview? WarrantyPreview { get; private set; }
    public WriteIntent? PendingWarrantyApproval => pendingWarranty?.Intent;
    public bool CanEditWarranty => CanDecide && SelectedWarrantyOption is { IsComplete: true, Approval: null };
    public bool HasWarrantyPreview => WarrantyPreview != null;
    public bool CanConfirmWarranty => HasWarrantyPreview && CanEditWarranty;
    public bool ShowWarrantyRetry => Guard.IsActive && pendingWarranty != null && !decisionBusy;
    public bool CanRetryWarranty => ShowWarrantyRetry && !detailBusy;
    public string WarrantyCaption => Detail == null ? "اختر مسودة لعرض ضمانها."
        : WarrantyOptions.Count == 0 ? "لم يقدّم التاجر خيارات ضمان لهذه النسخة."
        : $"نسخة المحتوى {Detail.Revision} · الخيارات المعتمدة {WarrantyOptions.Count(o => o.Approval != null)} من {WarrantyOptions.Count}";

    public string WarrantySaleAmount
    {
        get => warrantySaleAmount;
        set { if (CanEditWarranty && warrantySaleAmount != value) { warrantySaleAmount = value; WarrantyInputChanged(); } }
    }
    public string WarrantyAgreementRef
    {
        get => warrantyAgreementRef;
        set { if (CanEditWarranty && warrantyAgreementRef != value) { warrantyAgreementRef = value; WarrantyInputChanged(); } }
    }
    private void WarrantyInputChanged()
    {
        WarrantyPreview = null;
        Error = Notice = null;
        Raise(nameof(WarrantySaleAmount), nameof(WarrantyAgreementRef), nameof(WarrantyPreview), nameof(HasWarrantyPreview),
            nameof(CanConfirmWarranty), nameof(Error), nameof(Notice), nameof(Status));
    }
    private void NotifyWarranty() => Raise(nameof(WarrantyOptions), nameof(SelectedWarrantyOption), nameof(WarrantyCaption),
        nameof(WarrantySaleAmount), nameof(WarrantyAgreementRef), nameof(WarrantyPreview), nameof(PendingWarrantyApproval),
        nameof(CanEditWarranty), nameof(HasWarrantyPreview), nameof(CanConfirmWarranty), nameof(ShowWarrantyRetry), nameof(CanRetryWarranty));

    private void ClearWarrantyInput()
    {
        warrantySaleAmount = warrantyAgreementRef = "";
        WarrantyPreview = null;
    }
    private void ClearWarrantyEditor()
    {
        WarrantyOptions = [];
        SelectedWarrantyOption = null;
        ClearWarrantyInput();
    }
    private void SetReviewDetail(Draft draft, int? selectedIndex = null)
    {
        Detail = draft;
        ClearWarrantyInput();
        WarrantyOptions = WarrantyReviewOption.ReadOptions(draft.Content["warrantyOptions"], draft.WarrantyApprovals);
        SelectedWarrantyOption = WarrantyOptions.FirstOrDefault(o => o.Index == selectedIndex);
    }
    public void SelectWarrantyOption(int index)
    {
        if (!dispatcher.CheckAccess()) { dispatcher.Invoke(() => SelectWarrantyOption(index)); return; }
        if (!CanNavigate || Detail == null || detailBusy) return;
        var option = WarrantyOptions.FirstOrDefault(o => o.Index == index);
        if (option == SelectedWarrantyOption) return;
        SelectedWarrantyOption = option;
        ClearWarrantyInput();
        Error = Notice = null;
        Notify();
    }
    public bool PrepareWarrantyApproval()
    {
        if (!dispatcher.CheckAccess()) return dispatcher.Invoke(PrepareWarrantyApproval);
        if (!CanEditWarranty || Detail == null || SelectedWarrantyOption == null) return false;
        var amount = warrantySaleAmount.Trim();
        var agreement = warrantyAgreementRef.Trim();
        try
        {
            var intent = CatalogIntents.ApproveWarranty(Detail.Id, Detail.Version, Detail.Revision, SelectedWarrantyOption.Index, amount, agreement);
            WarrantyPreview = new(Detail.Id, Detail.BranchId, Detail.MerchantId, Detail.Version, Detail.Revision, SelectedWarrantyOption, amount, agreement, intent);
            PreviewDecision = PreviewReason = null;
            Error = Notice = null;
        }
        catch (ApiException e) { WarrantyPreview = null; Error = e.Message; }
        Notify();
        return WarrantyPreview != null;
    }
    public void CancelWarrantyPreview()
    {
        if (!dispatcher.CheckAccess()) { dispatcher.Invoke(CancelWarrantyPreview); return; }
        WarrantyPreview = null;
        Notify();
    }
    public Task ConfirmWarrantyApprovalAsync() => Ui(async () =>
    {
        if (WarrantyPreview is not { } preview || !CanEditWarranty || Detail == null) return;
        WarrantyPreview = null;
        if (!preview.MatchesUnapproved(Detail))
        {
            Conflict = true;
            Error = "تغير خيار الضمان. أعد تحميل المسودة وراجع الشروط مجددًا.";
            Notify();
            return;
        }
        pendingWarranty = preview;
        pendingId = preview.DraftId;
        await SendReviewAsync(preview.Intent, preview);
    });
    public Task RetryWarrantyApprovalAsync() => Ui(async () =>
    {
        var session = Guard.Capture();
        var review = pendingWarranty;
        if (session == null || review == null || detailBusy || decisionBusy) return;
        var originalView = view;
        if (Detail == null) await ReadDetailAsync(review.DraftId);
        if (!Valid(session, originalView) || !ReferenceEquals(pendingWarranty, review) || Detail == null) return;
        ReconcilePendingWarranty(Detail);
        if (pendingWarranty == null) { Notify(); return; }
        await SendReviewAsync(review.Intent, review);
    });
    private void ReconcilePendingWarranty(Draft draft)
    {
        if (pendingWarranty is not { } review || review.MatchesUnapproved(draft)) return;
        pendingWarranty = null;
        pendingId = null;
        if (review.HasRecordedApproval(draft)) Notice = "خيار الضمان معتمد بالسعر ومرجع الاتفاق اللذين أكدتهما.";
        else
        {
            Conflict = true;
            Error = "تغيرت المسودة منذ تأكيد خيار الضمان. أعد تحميلها وراجع شروط النسخة الحالية.";
        }
    }
    private static string WarrantyHistoryText(JsonNode? value)
    {
        var options = WarrantyReviewOption.ReadOptions(value);
        return options.Count == 0 ? "لا توجد خيارات ضمان" : string.Join("\n\n", options.Select(o => $"{o.Title}\n{o.TermsText}"));
    }
}
