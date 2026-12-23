using System.Text.Json.Nodes;

namespace Maqtoop.Desktop.Core;

public sealed record Session(string Token, DateTimeOffset ExpiresAt, string LoginName, string Role, string AccountId)
{
    public override string ToString() => $"Session({Role})";
}
public sealed record Identity(string AccountId, string LoginName, string Role);
public sealed record OptionItem(string Id, string Label)
{
    public string? Phone {get; init;}
    public string? City {get; init;}
    public string? AgreementStatus {get; init;}
}
public sealed record Page<T>(IReadOnlyList<T> Items, bool HasMore, string? NextCursor = null);
public sealed record WarrantyApproval(int OptionIndex, string SaleAmount, string AgreementRef);
public sealed record WarrantyCommitment(int OptionIndex, string OfferId, string MerchantId, string AgreementRef);
public sealed record AdminAccountItem(string Id, string LoginName, string IdentityId, string Role, bool Active, string? MerchantId, string? CustomerId, string DisplayName);
public sealed record AdminSkuItem(string SkuId, string Name);
public sealed record AdminOfferItem(string OfferId, string StockId, string BranchId, string MerchantId, string MerchantName, string SkuId, int OnHand, string SupplyAmount, string CommissionRate, bool Eligible);
public sealed record AdminAuditItem(string Id, string Actor, string Operation, string Resource, int? FromVersion, int? ToVersion, DateTimeOffset RecordedAt);
public sealed record Draft(string Id, string BranchId, string State, int Version, int Revision,
    JsonObject Content, IReadOnlyList<JsonObject> Reviews, string? MerchantId = null,
    string? MerchantName = null, DateTimeOffset? CreatedAt = null)
{
    public IReadOnlyList<WarrantyApproval> WarrantyApprovals { get; init; } = [];
    public IReadOnlyList<WarrantyCommitment> WarrantyCommitments { get; init; } = [];
    public string? ProductSkuId { get; init; }
    public bool Published { get; init; }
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
    private WriteIntent(string method, string[] segments, string body,string? key=null)
    { Method = method; Segments = Array.AsReadOnly((string[])segments.Clone()); Body = body; Key = key ?? Guid.NewGuid().ToString(); }
    public string Method { get; }
    public IReadOnlyList<string> Segments { get; }
    public string Body { get; }
    public string Key { get; }
    public static WriteIntent ResumeMerchant(string resource,string branch,string body,string key)
    {
        if(!Guid.TryParseExact(key,"D",out _) || resource is not ("pos" or "inventory" or "operations")
            || !long.TryParse(branch,out var id) || id<=0 || JsonNode.Parse(body) is not JsonObject data ||
            (resource=="pos" && data["branchId"]?.ToString()!=branch))
            throw new ArgumentException("Invalid merchant intent");
        return new("POST",resource=="pos"?["v1","merchant","pos"]:["v1","merchant",resource,branch],body,key);
    }
    internal static WriteIntent Imported(string[] path,JsonObject data)
    {
        var json=data.ToJsonString();
        var digest=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json));
        return new("POST",path,json,"xlsx-"+Convert.ToHexString(digest));
    }
    public static WriteIntent New(string method, string[] segments, JsonObject body) => new(method, segments, body.ToJsonString());
}
public static class CatalogIntents
{
    private static string[] Path(params string[] rest) => ["v1", "merchant", "catalog", "submissions", ..rest];
    public static WriteIntent ImportDraft(string branchId,JsonObject content)
    {var body=(JsonObject)content.DeepClone();body["branchId"]=branchId;return WriteIntent.Imported(Path(),body);}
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
    public static WriteIntent CreateMerchant(string name,string phone="",string city="",string agreementStatus="unspecified")
    {
        var fields=new JsonObject { ["name"]=name.Trim() };
        if(phone.Trim().Length>0)fields["phone"]=phone.Trim();
        if(city.Trim().Length>0)fields["city"]=city.Trim();
        if(agreementStatus!="unspecified")fields["agreementStatus"]=agreementStatus;
        return WriteIntent.New("POST", ["v1", "admin", "merchants"], fields);
    }
    public static WriteIntent CreateBranch(string merchantId, string name, bool isRestaurant = false, string deliveryMode = "maqtoop", bool codEnabled = false, string codMaxRoadKm = "5.00", bool operationsApproved = false, string approvalNote = "", string city="Sanaa") =>
        WriteIntent.New("POST", ["v1", "admin", "merchants", merchantId, "branches"], new()
        {
            ["name"] = name.Trim(), ["city"] = city.Trim(), ["isRestaurant"] = isRestaurant,
            ["deliveryMode"] = deliveryMode, ["codEnabled"] = codEnabled,
            ["codMaxRoadKm"] = codMaxRoadKm, ["operationsApproved"] = operationsApproved, ["approvalNote"] = approvalNote
        });
    public static WriteIntent SetDeliveryPolicy(string branchId, int expectedVersion, string deliveryMode, bool codEnabled, string codMaxRoadKm, bool operationsApproved, string approvalNote) =>
        WriteIntent.New("POST", ["v1", "admin", "branches", branchId, "delivery-policy"], new()
        {
            ["expectedVersion"] = expectedVersion, ["deliveryMode"] = deliveryMode, ["codEnabled"] = codEnabled,
            ["codMaxRoadKm"] = codMaxRoadKm, ["operationsApproved"] = operationsApproved, ["approvalNote"] = approvalNote
        });
    public static WriteIntent CreateIdentity(string actor, string displayName, string? merchantId = null)
    {
        var body = new JsonObject { ["actor"] = actor, ["displayName"] = displayName.Trim() };
        if (!string.IsNullOrWhiteSpace(merchantId)) body["merchantId"] = merchantId;
        return WriteIntent.New("POST", ["v1", "admin", "identities"], body);
    }
    public static WriteIntent CreateAccount(string identityId, string loginName, string password) =>
        WriteIntent.New("POST", ["v1", "accounts"], new()
        {
            ["identityId"] = identityId, ["loginName"] = loginName.Trim(), ["password"] = password
        });
    public static WriteIntent ToggleAccount(string accountId, bool enable) =>
        WriteIntent.New("POST", ["v1", "accounts", accountId, enable ? "enable" : "disable"], new JsonObject());
    public static WriteIntent GrantBranch(string accountId, string branchId, int expectedVersion, string reason) =>
        WriteIntent.New("POST", ["v1", "admin", "accounts", accountId, "branches", branchId, "grant"], new()
        {
            ["expectedVersion"] = expectedVersion, ["reason"] = reason.Trim()
        });
    public static WriteIntent CreateSku(string name) =>
        WriteIntent.New("POST", ["v1", "admin", "catalog", "skus"], new() { ["name"] = name.Trim() });
    public static WriteIntent CreateOffer(string branchId, string skuId, int onHand, string supplyAmount, string commissionRate) =>
        WriteIntent.New("POST", ["v1", "admin", "catalog", "offers"], new()
        {
            ["branchId"] = branchId, ["skuId"] = skuId, ["onHand"] = onHand,
            ["supplyAmount"] = supplyAmount, ["commissionRate"] = commissionRate
        });
    public static WriteIntent LinkProduct(string id, int version, int revision, string skuId) =>
        WriteIntent.New("POST", ["v1", "admin", "catalog", "submissions", id, "product-link"], new()
        {
            ["expectedVersion"] = version, ["expectedRevision"] = revision, ["skuId"] = skuId
        });
    public static WriteIntent CommitWarranty(string id, int version, int revision, int optionIndex, string offerId, string merchantId, string agreementRef) =>
        WriteIntent.New("POST", ["v1", "admin", "catalog", "submissions", id, "warranty-commitments"], new()
        {
            ["expectedVersion"] = version, ["expectedRevision"] = revision, ["optionIndex"] = optionIndex,
            ["offerId"] = offerId, ["merchantId"] = merchantId, ["agreementRef"] = agreementRef.Trim()
        });
    public static WriteIntent PublishSubmission(string id, int version, int revision) =>
        WriteIntent.New("POST", ["v1", "admin", "catalog", "submissions", id, "publish"], new()
        {
            ["expectedVersion"] = version, ["expectedRevision"] = revision
        });
    public static WriteIntent AssignCourier(string orderId, string courierLogin) =>
        WriteIntent.New("POST", ["v1", "admin", "orders", orderId, "assign-courier"], new()
        {
            ["courierLogin"] = courierLogin.Trim()
        });
    public static WriteIntent CreateMerchantPos(string branchId, string title, int quantity, string unitAmount) =>
        WriteIntent.New("POST", ["v1", "merchant", "pos"], new()
        {
            ["branchId"] = branchId, ["title"] = title.Trim(), ["quantity"] = quantity, ["unitAmount"] = unitAmount
        });
    public static WriteIntent CreateMerchantBatch(string branchId, string supplierName, string invoiceRef, int quantity, string unitCost) =>
        WriteIntent.New("POST", ["v1", "merchant", "batches"], new()
        {
            ["branchId"] = branchId, ["supplierName"] = supplierName.Trim(), ["invoiceRef"] = invoiceRef.Trim(),
            ["quantity"] = quantity, ["unitCost"] = unitCost
        });
    public static WriteIntent SendMessage(string channel, string body) =>
        WriteIntent.New("POST", ["v1", "messages"], new()
        {
            ["channel"] = channel, ["body"] = body.Trim()
        });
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
