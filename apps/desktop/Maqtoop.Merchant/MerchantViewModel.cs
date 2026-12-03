using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Maqtoop.Desktop.Core;
using Maqtoop.Desktop.UI;

namespace Maqtoop.Merchant;
public sealed record PrivateImage(string Id, BitmapSource Source);
public sealed partial class MerchantViewModel : ObservableObject, IDisposable
{
    public SessionGuard Guard { get; }
    readonly Dispatcher dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
    Session? owner;
    JsonObject content = new();
    string baseline = "", pendingBranch = "";
    string? pendingUploadDraftId;
    long scope;
    int branchRequest, listRequest;
    bool busy, editorOpen, conflict, dialog, disposed, branchChecking;
    string? error, branchCursor, draftCursor;
    OptionItem? selectedBranch;
    Draft? detail;
    public ObservableCollection<OptionItem> Branches { get; } = new();
    public ObservableCollection<Draft> Drafts { get; } = new();
    public ObservableCollection<PrivateImage> Images { get; } = new();
    public RelayCommand NewDraftCommand { get; }
    public AsyncCommand SaveCommand { get; }
    public AsyncCommand SubmitCommand { get; }
    public AsyncCommand WithdrawCommand { get; }
    public AsyncCommand RetryCommand { get; }
    public AsyncCommand LogoutCommand { get; }
    public string LoginName { get; set; } = "";
    public string BranchQuery { get; set; } = "";
    public string Query { get; set; } = "";
    public string? FilterState { get; set; }
    public string? Error { get => error ?? Guard.Error; private set { error = value; Notify(); } }
    public OptionItem? SelectedBranch => selectedBranch;
    public Draft? Detail => detail;
    public JsonObject Content => (JsonObject)content.DeepClone();
    public bool EditorOpen => editorOpen;
    public bool IsBusy => busy || Guard.IsBusy;
    public bool ProtectedVisible => Guard.IsActive && !dialog;
    public bool HasPending => PendingWrite != null || PendingUpload != null;
    public WriteIntent? PendingWrite { get; private set; }
    public UploadIntent? PendingUpload { get; private set; }
    public bool Conflict => conflict;
    public bool Dirty => editorOpen && (detail == null || baseline != content.ToJsonString());
    public bool CanNavigate => !disposed && Guard.IsActive && !busy && !HasPending && !dialog && !branchChecking;
    public bool Writable => detail == null || detail.State is "draft" or "changes_requested" or "withdrawn";
    public bool CanEdit => CanNavigate && editorOpen && Writable && !conflict;
    public bool CanSubmit => CanEdit && Valid && !Dirty && detail?.State == "draft";
    public bool CanWithdraw => CanNavigate && !conflict && detail?.State == "pending_review";
    public bool HasMoreBranches => branchCursor != null;
    public bool HasMoreDrafts => draftCursor != null;
    public static string StateLabel(string state) => state switch { "draft" => "مسودة", "pending_review" => "قيد المراجعة", "changes_requested" => "طلب تعديل", "withdrawn" => "مسحوبة", "rejected" => "مرفوضة", _ => state };
    public string StatusText => detail == null ? "مسودة جديدة" : $"{StateLabel(detail.State)} • النسخة {detail.Version} • المراجعة {detail.Revision}";
    public string ReviewText => detail == null ? "" : string.Join("\n", detail.Reviews.Select(x => $"{(x["decision"]?.ToString() == "reject" ? "رفض" : "طلب تعديل")}: {x["reason"]}"));
    public bool Valid
    {
        get {
            foreach (var f in new[] { "brand", "model", "color", "suggestedTitle", "description" }) {
                var s = Text(f); if (string.IsNullOrWhiteSpace(s) || s.Length > (f == "description" ? 4000 : 200)) return false;
            }
            foreach (var f in new[] { "storageGb", "ramGb", "initialQuantity" }) if (!int.TryParse(Text(f), out var n) || n < 1 || n > 999999999) return false;
            var a = Text("supplyAmount");
            return Regex.IsMatch(a, @"^(0|[1-9][0-9]{0,17})(\.[0-9]{1,8})?$") && Regex.IsMatch(a, "[1-9]") && Text("proposedWarranty").Length <= 2000 && MediaIds.Count <= 10 && WarrantyValidationError() == null;
        }
    }
    public MerchantViewModel(SessionGuard guard) {
        Guard = guard; owner = guard.Current;
        NewDraftCommand = new(NewDraft, () => CanNavigate && SelectedBranch != null);
        SaveCommand = new(SaveAsync, () => CanEdit && Dirty);
        SubmitCommand = new(SubmitAsync, () => CanSubmit);
        WithdrawCommand = new(WithdrawAsync, () => CanWithdraw);
        RetryCommand = new(RetryAsync, () => Guard.IsActive && HasPending && !IsBusy && !dialog);
        LogoutCommand = new(LogoutAsync);
        Guard.Changed += GuardChanged;
    }
    public string Text(string key) => content[key]?.ToString() ?? "";
    public IReadOnlyList<string> MediaIds => (content["mediaAssetIds"] as JsonArray)?.Select(x => x!.GetValue<string>()).ToArray() ?? [];
    void Notify() {
        Raise(nameof(Error), nameof(Branches), nameof(Drafts), nameof(SelectedBranch), nameof(Detail), nameof(Content), nameof(Images), nameof(EditorOpen), nameof(IsBusy), nameof(ProtectedVisible), nameof(HasPending), nameof(PendingWrite), nameof(PendingUpload), nameof(Conflict), nameof(Dirty), nameof(Valid), nameof(CanEdit), nameof(CanSubmit), nameof(CanWithdraw), nameof(CanNavigate), nameof(HasMoreBranches), nameof(HasMoreDrafts), nameof(StatusText), nameof(ReviewText));
        Raise(nameof(WarrantyOptionCount), nameof(SelectedWarrantyIndex), nameof(HasSelectedWarrantyOption), nameof(CanAddWarrantyOption), System.Windows.Data.Binding.IndexerName);
        NewDraftCommand.Refresh(); SaveCommand.Refresh(); SubmitCommand.Refresh(); WithdrawCommand.Refresh(); RetryCommand.Refresh(); LogoutCommand.Refresh();
    }
    void GuardChanged(object? sender, EventArgs e) {
        if (!dispatcher.CheckAccess()) { dispatcher.Invoke(() => GuardChanged(sender, e)); return; }
        if (disposed) return;
        if (!ReferenceEquals(owner, Guard.Current)) { Purge(false); owner = Guard.Current; }
        else if (!Guard.IsActive && !dialog) Purge(true);
        Notify();
        if (Guard.IsActive && !Guard.IsBusy && !busy && !dialog && !branchChecking && selectedBranch != null) CheckSelectedBranch();
    }
    async void CheckSelectedBranch() {
        var generation = scope; var branch = selectedBranch?.Id;
        if (branch == null) return;
        branchChecking = true; Notify();
        try { await VerifyBranchAsync(branch); }
        finally { if (generation == scope) { branchChecking = false; Notify(); } }
    }
    void Purge(bool keepPending) {
        scope++; branchRequest++; listRequest++; Branches.Clear(); Drafts.Clear(); Images.Clear(); content = new(); selectedWarrantyIndex = -1; detail = null; selectedBranch = null;
        editorOpen = false; busy = false; dialog = false; branchChecking = false; conflict = false; baseline = ""; branchCursor = draftCursor = null;
        Query = BranchQuery = ""; FilterState = null; error = null;
        if (!keepPending || Guard.Current == null) { PendingWrite = null; PendingUpload = null; pendingBranch = ""; pendingUploadDraftId = null; }
    }
    bool Current(SessionStamp stamp, long generation) => !disposed && Guard.IsCurrent(stamp) && Guard.IsActive && generation == scope;
    void Failure(Exception ex, SessionStamp stamp) { if (disposed || !Guard.IsCurrent(stamp)) return; if (Guard.HandleDenied(ex, stamp)) return; error = ex is ApiException a ? a.Message : "تعذر إتمام الطلب. أعد المحاولة."; Notify(); }
    async Task LoginCoreAsync(string name, string password) { if (await Guard.LoginAsync(name, password)) { owner = Guard.Current; await LoadBranchesCoreAsync(); } Notify(); }
    async Task LogoutCoreAsync() { await Guard.LogoutAsync(); if (!disposed) Notify(); }
    public void Suspend() { if (!dispatcher.CheckAccess()) { dispatcher.Invoke(Suspend); return; } if (!dialog) Guard.Suspend(); }
    public void LockSession() { if (!dispatcher.CheckAccess()) { dispatcher.Invoke(LockSession); return; } dialog = false; Guard.Suspend(); }
    async Task ResumeCoreAsync() {
        if (dialog) return;
        if (await Guard.ResumeAsync()) {
            if (HasPending) {
                var captured = Guard.Current; var generation = scope; var branch = pendingBranch;
                if (await VerifyBranchAsync(branch) && !disposed && generation == scope && ReferenceEquals(captured, Guard.Current) && HasPending) {
                    selectedBranch = new OptionItem(branch, branch);
                    editorOpen = true;
                }
                else if (!disposed && generation == scope && ReferenceEquals(captured, Guard.Current) && Guard.IsActive && HasPending) {
                    // Failed authorization refresh keeps the pending operation covered and gives the user a resumable path.
                    Guard.Suspend();
                }
            }
            else await LoadBranchesCoreAsync();
        }
        Notify();
    }
    async Task LoadBranchesCoreAsync(bool more = false, string? query = null) {
        if (!CanNavigate || (more && branchCursor == null)) return;
        var stamp = Guard.Capture(); if (stamp == null) return;
        if (query != null) BranchQuery = query;
        var request = ++branchRequest; var gen = scope; var q = BranchQuery;
        if (!more) { Branches.Clear(); branchCursor = null; }
        busy = true; error = null; Notify();
        try { var p = await Guard.Api.GetMerchantBranchesAsync(stamp.Session.Token, q, more ? branchCursor : null);
            if (!Current(stamp, gen) || request != branchRequest) return;
            foreach (var x in p.Items) if (!Branches.Any(b => b.Id == x.Id)) Branches.Add(x);
            branchCursor = p.HasMore ? p.NextCursor : null;
        } catch (Exception ex) { if (Guard.IsCurrent(stamp)) Failure(ex, stamp); }
        finally { if (Current(stamp, gen) && request == branchRequest) { busy = false; Notify(); } }
    }
    async Task SelectBranchCoreAsync(OptionItem branch) {
        if (!CanNavigate || !Branches.Any(x => x.Id == branch.Id)) return;
        scope++; selectedBranch = branch; ClearEditor(); Drafts.Clear(); draftCursor = null; Notify(); await LoadDraftsCoreAsync();
    }
    async Task LoadDraftsCoreAsync(bool more = false) {
        if (!CanNavigate || selectedBranch == null || (more && draftCursor == null)) return;
        var stamp = Guard.Capture(); if (stamp == null) return;
        var gen = scope; var request = ++listRequest; var branch = selectedBranch.Id;
        ClearEditor(); if (!more) { Drafts.Clear(); draftCursor = null; } busy = true; error = null; Notify();
        try { var p = await Guard.Api.ListDraftsAsync(stamp.Session.Token, "merchant", new DraftFilter(Query, BranchId: branch, State: string.IsNullOrWhiteSpace(FilterState) ? null : FilterState), more ? draftCursor : null);
            if (!Current(stamp, gen) || request != listRequest) return;
            if (p.Items.Any(x => x.BranchId != branch)) throw ScopeDenied();
            foreach (var x in p.Items) if (!Drafts.Any(d => d.Id == x.Id)) Drafts.Add(x);
            draftCursor = p.HasMore ? p.NextCursor : null;
        } catch (Exception ex) { if (Guard.IsCurrent(stamp)) Failure(ex, stamp); }
        finally { if (Current(stamp, gen) && request == listRequest) { busy = false; Notify(); } }
    }
    static ApiException ScopeDenied() => new(403, "SCOPE_MISMATCH", "تعذر التحقق من صلاحية الفرع أو المسودة.");
    void ClearEditor() { detail = null; content = new(); selectedWarrantyIndex = -1; baseline = ""; Images.Clear(); editorOpen = false; conflict = false; }
    public void CloseEditor() { if (!dispatcher.CheckAccess()) { dispatcher.Invoke(CloseEditor); return; } if (!CanNavigate) return; scope++; ClearEditor(); Notify(); }
    public void NewDraft() { if (!dispatcher.CheckAccess()) { dispatcher.Invoke(NewDraft); return; }
        if (!CanNavigate || selectedBranch == null) return;
        scope++; ClearEditor(); editorOpen = true;
        content = new JsonObject { ["branchId"] = selectedBranch.Id, ["category"] = "phone", ["condition"] = "new", ["currency"] = "YER", ["description"] = "", ["proposedWarranty"] = "", ["mediaAssetIds"] = new JsonArray() }; Notify();
    }
    public void SetField(string key, string value) { if (!dispatcher.CheckAccess()) { dispatcher.Invoke(() => SetField(key,value)); return; }
        if (!CanEdit || !new[] { "brand", "model", "color", "suggestedTitle", "description", "proposedWarranty", "storageGb", "ramGb", "initialQuantity", "supplyAmount" }.Contains(key)) return;
        if (key is "storageGb" or "ramGb" or "initialQuantity" && int.TryParse(value, out var n)) content[key] = n; else content[key] = value;
        error = null; Notify();
    }
    void Accept(Draft value) {
        detail = value; content = (JsonObject)value.Content.DeepClone(); content["branchId"] = value.BranchId;
        selectedWarrantyIndex = WarrantyOptionCount == 0 ? -1 : Math.Clamp(selectedWarrantyIndex, 0, WarrantyOptionCount - 1);
        baseline = content.ToJsonString(); editorOpen = true; conflict = false;
    }
    async Task OpenDraftCoreAsync(string id) {
        if (!CanNavigate || selectedBranch == null || !Drafts.Any(x => x.Id == id)) return;
        await ReadDetailAsync(id);
    }
    async Task ReadDetailAsync(string id) {
        var stamp = Guard.Capture(); if (stamp == null) return;
        var gen = ++scope; var branch = selectedBranch?.Id; ClearEditor(); busy = true; Notify();
        try { var d = await Guard.Api.GetDraftAsync(stamp.Session.Token, "merchant", id);
            if (!Current(stamp, gen)) return; if (d.Id != id || d.BranchId != branch) throw ScopeDenied(); Accept(d); Notify(); await LoadImagesAsync(stamp, gen);
        } catch (Exception ex) { if (Guard.IsCurrent(stamp)) Failure(ex, stamp); }
        finally { if (Current(stamp, gen)) { busy = false; Notify(); } }
    }
    async Task LoadImagesAsync(SessionStamp stamp, long gen) {
        Images.Clear();
        foreach (var id in MediaIds.ToArray()) {
            var bytes = await Guard.Api.GetImageAsync(stamp.Session.Token, "merchant", id);
            if (!Current(stamp, gen) || !MediaIds.Contains(id)) return;
            Images.Add(new(id, ImageUtil.FromBytes(bytes))); Notify();
        }
    }
    async Task SaveCoreAsync() {
        if (!CanEdit || !Dirty) return;
        if (!Valid) { Error = WarrantyValidationError() ?? "أكمل الحقول المطلوبة وأدخل أعدادًا موجبة وسعر توريد عشريًا موجبًا دون فواصل."; return; }
        PendingWrite = detail == null ? CatalogIntents.CreateDraft(selectedBranch!.Id, content) : CatalogIntents.UpdateDraft(detail.Id, detail.Version, content);
        pendingBranch = selectedBranch!.Id; await ExecuteAsync();
    }
    async Task SubmitCoreAsync() { if (!CanSubmit) return; PendingWrite = CatalogIntents.SubmitDraft(detail!.Id, detail.Version); pendingBranch = selectedBranch!.Id; await ExecuteAsync(); }
    async Task WithdrawCoreAsync() { if (!CanWithdraw) return; PendingWrite = CatalogIntents.WithdrawDraft(detail!.Id, detail.Version); pendingBranch = selectedBranch!.Id; await ExecuteAsync(); }
    async Task UploadCoreAsync(byte[] bytes, string contentType) {
        if (!CanEdit || MediaIds.Count >= 10) return;
        if (bytes.Length == 0 || bytes.Length > 5 * 1024 * 1024 || DetectImageType(bytes) != contentType) { Error = "اختر صورة PNG أو JPEG حتى 5 MiB."; return; }
        PendingUpload = new UploadIntent(bytes, contentType, selectedBranch!.Id); pendingBranch = selectedBranch.Id; pendingUploadDraftId = detail?.Id; await ExecuteAsync();
    }
    public static string? DetectImageType(byte[] b) => b.Length >= 8 && b.AsSpan(0, 8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}) ? "image/png" : b.Length >= 3 && b[0] == 255 && b[1] == 216 && b[2] == 255 ? "image/jpeg" : null;
    public void RemoveImage(string id) { if (!dispatcher.CheckAccess()) { dispatcher.Invoke(() => RemoveImage(id)); return; } if (!CanEdit) return; content["mediaAssetIds"] = new JsonArray(MediaIds.Where(x => x != id).Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()); var image = Images.FirstOrDefault(x => x.Id == id); if (image != null) Images.Remove(image); Notify(); }
    async Task RetryCoreAsync() { if (!Guard.IsActive || busy || dialog || !HasPending || conflict) return; await ExecuteAsync(); }
    async Task ExecuteAsync() {
        var stamp = Guard.Capture(); if (stamp == null || !Guard.IsActive) return;
        var gen = scope; var intent = PendingWrite; var upload = PendingUpload; busy = true; error = null; Notify();
        try {
            if (upload != null) {
                var id = await Guard.Api.UploadImageAsync(stamp.Session.Token, upload);
                if (!Current(stamp, gen)) return;
                if (content.Count == 0) {
                    // The discarded editor is never restored from stale local fields. Re-read the saved draft.
                    if (pendingUploadDraftId != null) {
                        var current = await Guard.Api.GetDraftAsync(stamp.Session.Token, "merchant", pendingUploadDraftId);
                        if (!Current(stamp, gen)) return;
                        if (current.Id != pendingUploadDraftId || current.BranchId != pendingBranch) throw ScopeDenied();
                        selectedBranch = new OptionItem(pendingBranch, pendingBranch); Accept(current);
                    } else {
                        selectedBranch = new OptionItem(pendingBranch, pendingBranch);
                        content = new JsonObject { ["branchId"] = pendingBranch, ["category"] = "phone", ["condition"] = "new", ["currency"] = "YER", ["description"] = "", ["proposedWarranty"] = "", ["mediaAssetIds"] = new JsonArray() };
                        editorOpen = true;
                        error = "تم استرجاع نتيجة رفع الصورة. أكمل حقول المسودة التي مُسحت عند مغادرة التطبيق.";
                    }
                }
                content["mediaAssetIds"] = new JsonArray(MediaIds.Append(id).Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
                PendingUpload = null;
                try { Images.Add(new(id, ImageUtil.FromBytes(upload.Bytes.ToArray()))); }
                catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException or ArgumentException or InvalidOperationException) { error = "تم رفع الصورة، وتعذر عرض معاينتها."; }
            } else if (intent != null) {
                var result = await Guard.Api.SendDraftAsync(stamp.Session.Token, intent);
                if (!Current(stamp, gen)) return;
                if (result.BranchId != pendingBranch || (detail != null && result.Id != detail.Id)) throw ScopeDenied();
                selectedBranch ??= new OptionItem(pendingBranch, pendingBranch); Accept(result); Images.Clear();
            }
            PendingWrite = null; PendingUpload = null;
            if (intent != null) await LoadImagesAsync(stamp, gen);
        } catch (Exception ex) {
            if (!Guard.IsCurrent(stamp)) return;
            Failure(ex, stamp); if (!Guard.IsCurrent(stamp)) return;
            if (ex is ApiException a && a.Status is >= 400 and < 500) { PendingWrite = null; PendingUpload = null; conflict = a.Status == 409; }
        } finally { if (Current(stamp, gen)) { busy = false; Notify(); } }
    }
    async Task ReloadCoreAsync() { if (!CanNavigate || detail == null) return; await ReadDetailAsync(detail.Id); }
    public bool BeginFileDialog() { if (!dispatcher.CheckAccess()) return dispatcher.Invoke(BeginFileDialog); if (!CanEdit || MediaIds.Count >= 10) return false; dialog = true; Images.Clear(); Notify(); return true; }
    async Task<bool> EndFileDialogCoreAsync() {
        if (!dialog) return false;
        var captured = Guard.Current; var branch = selectedBranch?.Id; var generation = scope;
        bool verified = await Guard.RevalidateAsync();
        if (disposed || generation != scope || !ReferenceEquals(captured, Guard.Current)) return false;
        if (verified && captured != null && ReferenceEquals(captured, Guard.Current) && branch != null) verified = await VerifyBranchAsync(branch);
        if (disposed || generation != scope || !ReferenceEquals(captured, Guard.Current)) return false;
        dialog = false;
        var accepted = verified && Guard.IsActive && ReferenceEquals(captured, Guard.Current) && branch == selectedBranch?.Id;
        if (!accepted) { Purge(false); }
        else if (Guard.Capture() is { } stamp) {
            try { await LoadImagesAsync(stamp, scope); }
            catch (Exception ex) { Failure(ex, stamp); }
            accepted = Guard.IsCurrent(stamp) && Guard.IsActive;
        }
        Notify(); return accepted;
    }
    async Task<bool> VerifyBranchAsync(string branch) {
        var stamp = Guard.Capture(); if (stamp == null) return false;
        try { string? cursor = null; var seen = new HashSet<string>(); do {
            var p = await Guard.Api.GetMerchantBranchesAsync(stamp.Session.Token, "", cursor);
            if (!Guard.IsCurrent(stamp) || !Guard.IsActive) return false;
            if (p.Items.Any(x => x.Id == branch)) return true;
            cursor = p.HasMore ? p.NextCursor : null; if (cursor != null && !seen.Add(cursor)) throw new InvalidOperationException();
        } while (cursor != null); throw ScopeDenied();
        } catch (Exception ex) { Failure(ex, stamp); return false; }
    }
    Task Ui(Func<Task> action) {
        if (!dispatcher.CheckAccess()) return dispatcher.InvokeAsync(action).Task.Unwrap();
        var previous = SynchronizationContext.Current;
        if (previous == null) SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        try { return action(); } finally { if (previous == null) SynchronizationContext.SetSynchronizationContext(previous); }
    }
    Task<T> Ui<T>(Func<Task<T>> action) {
        if (!dispatcher.CheckAccess()) return dispatcher.InvokeAsync(action).Task.Unwrap();
        var previous = SynchronizationContext.Current;
        if (previous == null) SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        try { return action(); } finally { if (previous == null) SynchronizationContext.SetSynchronizationContext(previous); }
    }
    public Task LoginAsync(string name, string password) => Ui(() => LoginCoreAsync(name,password));
    public Task LogoutAsync() => Ui(LogoutCoreAsync);
    public Task ResumeAsync() => Ui(ResumeCoreAsync);
    public Task LoadBranchesAsync(bool more=false,string? query=null) => Ui(() => LoadBranchesCoreAsync(more,query));
    public Task SelectBranchAsync(OptionItem branch) => Ui(() => SelectBranchCoreAsync(branch));
    public Task LoadDraftsAsync(bool more=false) => Ui(() => LoadDraftsCoreAsync(more));
    public Task OpenDraftAsync(string id) => Ui(() => OpenDraftCoreAsync(id));
    public Task SaveAsync() => Ui(SaveCoreAsync);
    public Task SubmitAsync() => Ui(SubmitCoreAsync);
    public Task WithdrawAsync() => Ui(WithdrawCoreAsync);
    public Task UploadAsync(byte[] bytes,string contentType) { var snapshot=(byte[])bytes.Clone(); return Ui(() => UploadCoreAsync(snapshot,contentType)); }
    public Task RetryAsync() => Ui(RetryCoreAsync);
    public Task ReloadAsync() => Ui(ReloadCoreAsync);
    public Task<bool> EndFileDialogAsync() => Ui(EndFileDialogCoreAsync);
    public void ShowError(string message) { if (!dispatcher.CheckAccess()) { dispatcher.Invoke(() => ShowError(message)); return; } Error = message; }
    public void Dispose() { if (!dispatcher.CheckAccess()) { dispatcher.Invoke(Dispose); return; } disposed = true; Guard.Changed -= GuardChanged; Purge(false); Guard.Dispose(); }
}
