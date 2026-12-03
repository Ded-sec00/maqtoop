using System.Text.Json.Nodes;

namespace Maqtoop.Desktop.Core;

public sealed record Session(string Token, DateTimeOffset ExpiresAt, string LoginName, string Role, string AccountId)
{
    public override string ToString() => $"Session({Role})";
}
public sealed record Identity(string AccountId, string LoginName, string Role);
public sealed record OptionItem(string Id, string Label);
public sealed record Page<T>(IReadOnlyList<T> Items, bool HasMore, string? NextCursor = null);
public sealed record WarrantyApproval(int OptionIndex, string SaleAmount, string AgreementRef);
public sealed record Draft(string Id, string BranchId, string State, int Version, int Revision,
    JsonObject Content, IReadOnlyList<JsonObject> Reviews, string? MerchantId = null,
    string? MerchantName = null, DateTimeOffset? CreatedAt = null)
{
    public IReadOnlyList<WarrantyApproval> WarrantyApprovals { get; init; } = [];
    public string Title => (Content["suggestedTitle"]?.GetValue<string>() ?? $"{Content["brand"]} {Content["model"]}").Trim();
    public IReadOnlyList<string> MediaIds => ReadMedia(Content);
    internal static IReadOnlyList<string> ReadMedia(JsonObject? content) =>
        content?["mediaAssetIds"] is JsonArray items ? Array.AsReadOnly(items.Select(x => x!.GetValue<string>()).ToArray()) : Array.Empty<string>();
}
public sealed record RevisionRecord(int Revision, DateTimeOffset CreatedAt, JsonObject? Review = null, JsonObject? Content = null)
{
    public IReadOnlyList<string> MediaIds => Draft.ReadMedia(Content);
}
public sealed record DraftFilter(string Query = "", string? MerchantId = null, string? BranchId = null, string? State = null, int Limit = 20);
public sealed class ApiException(int? status, string code, string message) : Exception(message)
{
    public int? Status { get; } = status;
    public string Code { get; } = code;
    public override string ToString() => $"{Code}: {Message}";
}

public sealed class WriteIntent
{
    private WriteIntent(string method, string[] segments, string body)
    { Method = method; Segments = Array.AsReadOnly((string[])segments.Clone()); Body = body; Key = Guid.NewGuid().ToString(); }
    public string Method { get; }
    public IReadOnlyList<string> Segments { get; }
    public string Body { get; }
    public string Key { get; }
    public static WriteIntent New(string method, string[] segments, JsonObject body) => new(method, segments, body.ToJsonString());
}
public static class CatalogIntents
{
    private static string[] Path(params string[] rest) => ["v1", "merchant", "catalog", "submissions", ..rest];
    public static WriteIntent CreateDraft(string branchId, JsonObject content)
    { var body = (JsonObject)content.DeepClone(); body["branchId"] = branchId; return WriteIntent.New("POST", Path(), body); }
    public static WriteIntent UpdateDraft(string id, int version, JsonObject content)
    { var body = (JsonObject)content.DeepClone(); body["expectedVersion"] = version; return WriteIntent.New("PATCH", Path(id), body); }
    public static WriteIntent SubmitDraft(string id, int version) => WriteIntent.New("POST", Path(id, "submit"), new() { ["expectedVersion"] = version });
    public static WriteIntent WithdrawDraft(string id, int version) => WriteIntent.New("POST", Path(id, "withdraw"), new() { ["expectedVersion"] = version });
    public static WriteIntent DecideDraft(string id, string decision, string reason, int version, int revision)
    {
        if (decision is not ("request_changes" or "reject") || string.IsNullOrWhiteSpace(reason) || reason.EnumerateRunes().Count() > 2000)
            throw new ApiException(null, "INVALID_INPUT", "أدخل سببًا من 1 إلى 2000 حرف واختر طلب تعديل أو رفض.");
        return WriteIntent.New("POST", ["v1", "admin", "catalog", "submissions", id, "decision"],
            new() { ["decision"] = decision, ["reason"] = reason, ["expectedVersion"] = version, ["expectedRevision"] = revision });
    }
    public static WriteIntent ApproveWarranty(string id, int version, int revision, int optionIndex, string saleAmount, string agreementRef)
    {
        if (version < 1 || revision < 1 || optionIndex is < 0 or >= 12)
            throw new ApiException(null, "INVALID_INPUT", "اختر خيار ضمان من النسخة الحالية.");
        if (saleAmount.Length > 27 || !System.Text.RegularExpressions.Regex.IsMatch(saleAmount, @"\A(0|[1-9][0-9]{0,17})(\.[0-9]{1,8})?\z")
            || !saleAmount.Any(c => c is >= '1' and <= '9'))
            throw new ApiException(null, "INVALID_INPUT", "أدخل سعرًا موجبًا بالريال اليمني، حتى 18 رقمًا و8 منازل عشرية.");
        if (string.IsNullOrWhiteSpace(agreementRef) || agreementRef.EnumerateRunes().Count() > 200)
            throw new ApiException(null, "INVALID_INPUT", "أدخل مرجع الاتفاق الخاص في حدود 200 حرف.");
        return WriteIntent.New("POST", ["v1", "admin", "catalog", "submissions", id, "warranty-approvals"], new()
        {
            ["expectedVersion"] = version, ["expectedRevision"] = revision, ["optionIndex"] = optionIndex,
            ["saleAmount"] = saleAmount, ["agreementRef"] = agreementRef
        });
    }
}
public sealed class UploadIntent
{
    private readonly byte[] bytes;
    public UploadIntent(byte[] bytes, string contentType, string branchId)
    {
        if (bytes.Length is 0 or > 5242880 || contentType is not ("image/png" or "image/jpeg"))
            throw new ApiException(null, "INVALID_IMAGE", "اختر صورة PNG أو JPEG حتى 5MiB.");
        this.bytes = (byte[])bytes.Clone(); ContentType = contentType; BranchId = branchId;
    }
    public ReadOnlyMemory<byte> Bytes => bytes;
    public string ContentType { get; }
    public string BranchId { get; }
    public string Key { get; } = Guid.NewGuid().ToString();
}
