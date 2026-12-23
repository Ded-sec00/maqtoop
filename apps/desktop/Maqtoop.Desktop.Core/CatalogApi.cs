using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace Maqtoop.Desktop.Core;

public sealed class CatalogApi : ICatalogApi
{
    private readonly HttpClient client;
    public Uri BaseUri { get; }
    public static bool IsSupportedBaseUri(Uri? address) =>
        address is { IsAbsoluteUri: true } && address.Host.Length != 0 && address.UserInfo.Length == 0 &&
        address.Query.Length == 0 && address.Fragment.Length == 0 &&
        (address.Scheme == "https" || (address.Scheme == "http" && address.IsLoopback));

    public CatalogApi(Uri baseUri, bool useProxy = true)
    {
        if (!IsSupportedBaseUri(baseUri))
            throw new ArgumentException("استخدم عنوان HTTPS صالحًا أو خادمًا محليًا.");
        BaseUri = baseUri;
        client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(15), UseCookies = false, UseProxy = useProxy })
        { Timeout = Timeout.InfiniteTimeSpan };
    }
    private Uri Address(IEnumerable<string> path, Dictionary<string, string?>? query)
    {
        var prefix = BaseUri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        var suffix = string.Join('/', path.Select(Uri.EscapeDataString));
        var pairs = query?.Where(p => p.Value is not null).Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value!)}").ToArray();
        return new Uri($"{prefix}/{suffix}{(pairs is { Length: > 0 } ? "?" + string.Join('&', pairs) : "")}");
    }
    private async Task<byte[]> Request(string method, IEnumerable<string> path, string? token = null,
        Dictionary<string,string?>? query = null, string? body = null, string? key = null, bool image = false, UploadIntent? upload = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), Address(path, query));
            request.Headers.Accept.ParseAdd(image ? "image/png,image/jpeg" : "application/json");
            if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (key is not null) request.Headers.Add("Idempotency-Key", key);
            if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            if (upload is not null)
            {
                request.Content = new ReadOnlyMemoryContent(upload.Bytes);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue(upload.ContentType);
                request.Headers.Add("X-Catalog-Branch-Id", upload.BranchId);
            }
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                var code = status switch { 401 => "INVALID_SESSION", 403 => "ACCESS_DENIED", _ => "HTTP_ERROR" };
                if (status == 409)
                {
                    try
                    {
                        var error = JsonNode.Parse(await ReadBounded(response, 16384, timeout.Token))?["code"]?.GetValue<string>();
                        if (error is "CATALOG_VERSION_CONFLICT" or "CATALOG_STATE_CONFLICT" or "IDEMPOTENCY_KEY_REUSED" or "CATALOG_POLICY_NOT_CONFIGURED"
                            or "STOCK_CHANGED" or "DUPLICATE_INVOICE" or "COUNT_PENDING" or "OUT_OF_STOCK" or "SERIAL_EXISTS"
                            or "SHIFT_CHANGED" or "EXPLAIN_DIFFERENCE" or "CASE_PENDING" or "DUPLICATE_RECORD"
                            or "INSUFFICIENT_FUNDS" or "OFFER_OVERLAP"
                            or "DUPLICATE_DOCUMENT" or "STALE_DOCUMENT" or "STALE_DRAFT" or "INSUFFICIENT_CASH"
                            or "MISSING_CONTROL" or "REVISION_CHANGED"
                            or "SELF_LOCKOUT" or "FEATURE_LOCKED" or "TARGET_NOT_ADMIN" or "ACCOUNT_INACTIVE") code = error;
                    }
                    catch (Exception e) when (e is not OperationCanceledException) { /* Untrusted error bodies never reach UI. */ }
                }
                throw new ApiException(status, code, status switch {
                    401 => "بيانات الدخول غير صحيحة أو انتهت الجلسة.", 403 => "لا تملك صلاحية الوصول. سجل الدخول مجددًا.",
                    404 => "لم يعد العنصر متاحًا.", 429 => "محاولات كثيرة. انتظر قليلًا ثم أعد المحاولة.", _ => "تعذر إتمام الطلب. حاول مرة أخرى." });
            }
            if (image && response.Content.Headers.ContentType?.MediaType is not ("image/png" or "image/jpeg"))
                throw new ApiException(null, "INVALID_IMAGE", "صيغة الصورة غير مدعومة.");
            return await ReadBounded(response, image ? 5242880 : 1048576, timeout.Token);
        }
        catch (ApiException) { throw; }
        catch (OperationCanceledException) { throw new ApiException(null, "TIMEOUT", "انتهت مهلة الاتصال. حاول مرة أخرى."); }
        catch (Exception e) when (e is HttpRequestException or IOException)
        { throw new ApiException(null, "CONNECTION_FAILED", "تعذر الاتصال بالخادم. تحقق من العنوان والاتصال."); }
    }
    private static async Task<byte[]> ReadBounded(HttpResponseMessage response, int cap, CancellationToken token)
    {
        if (response.Content.Headers.ContentLength > cap) throw new ApiException(null, "RESPONSE_TOO_LARGE", "حجم الاستجابة أكبر من المسموح.");
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var output = new MemoryStream(); var buffer = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(buffer, token)) > 0)
        {
            if (output.Length + read > cap) throw new ApiException(null, "RESPONSE_TOO_LARGE", "حجم الاستجابة أكبر من المسموح.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }
    private async Task<JsonObject> Json(string method, IEnumerable<string> path, string? token = null,
        Dictionary<string,string?>? query = null, JsonObject? body = null, WriteIntent? intent = null, UploadIntent? upload = null)
    {
        var bytes = await Request(method, path, token, query, intent?.Body ?? body?.ToJsonString(), intent?.Key ?? upload?.Key, upload: upload);
        try { return JsonNode.Parse(bytes)!.AsObject(); }
        catch { throw InvalidResponse(); }
    }
    private static ApiException InvalidResponse() => new(null, "INVALID_RESPONSE", "استجابة الخادم غير صالحة.");
    private static T Parse<T>(JsonObject data, Func<JsonObject,T> parse)
    { try { return parse(data); } catch (ApiException) { throw; } catch { throw InvalidResponse(); } }
    private static string Str(JsonObject data, string key) => data[key]!.GetValue<string>();
    private static string[] Route(string role, params string[] rest)
    {
        if (role is not ("merchant" or "admin")) throw new ArgumentException("Invalid catalog role.");
        return ["v1", role, "catalog", ..rest];
    }
    private static Draft DraftFrom(JsonObject d, bool admin) => new(Str(d,"id"), Str(d,"branchId"), Str(d,"state"), d["version"]!.GetValue<int>(), d["revision"]!.GetValue<int>(),
        d["content"]!.AsObject(), d["reviews"]?.AsArray().Select(x=>x!.AsObject()).ToArray() ?? [], d["merchantId"]?.GetValue<string>(), d["merchantName"]?.GetValue<string>(),
        d["createdAt"] is null ? null : DateTimeOffset.Parse(Str(d,"createdAt")))
    {
        WarrantyApprovals = admin && d["warrantyApprovals"] is JsonArray approvals
            ? approvals.Select(item => { var a = item!.AsObject(); return new WarrantyApproval(a["optionIndex"]!.GetValue<int>(), Str(a,"saleAmount"), Str(a,"agreementRef")); }).ToArray()
            : [],
        WarrantyCommitments = admin && d["warrantyCommitments"] is JsonArray commitments
            ? commitments.Select(item => { var c = item!.AsObject(); return new WarrantyCommitment(c["optionIndex"]!.GetValue<int>(), Str(c,"offerId"), Str(c,"merchantId"), Str(c,"agreementRef")); }).ToArray()
            : [],
        ProductSkuId = admin ? d["productSkuId"]?.GetValue<string>() : null,
        Published = admin && (d["published"]?.GetValue<bool>() ?? false)
    };
    private static RevisionRecord RevisionFrom(JsonObject d) => new(d["revision"]!.GetValue<int>(), DateTimeOffset.Parse(Str(d,"createdAt")), d["review"]?.AsObject(), d["content"]?.AsObject());
    private static Page<T> PageFrom<T>(JsonObject d, Func<JsonObject,T> parse) => new(d["items"]!.AsArray().Select(x=>parse(x!.AsObject())).ToArray(), d["hasMore"]!.GetValue<bool>(), d["nextCursor"]?.GetValue<string>());
    public async Task<Session> LoginAsync(string name, string password) => Parse<Session>(await Json("POST", ["v1","auth","login"], body: new(){["loginName"]=name,["password"]=password}), d =>
    { var user=d["user"]!.AsObject(); return new(Str(d,"accessToken"),DateTimeOffset.Parse(Str(d,"expiresAt")),Str(user,"loginName"),Str(user,"role"),Str(user,"accountId")); });
    public async Task<Identity> MeAsync(string token) => Parse(await Json("GET",["v1","auth","me"],token), d => new Identity(Str(d,"accountId"),Str(d,"loginName"),Str(d,"role")));
    public async Task LogoutAsync(string token) => _ = await Json("POST",["v1","auth","logout"],token,body:new());
    public async Task<Page<OptionItem>> GetMerchantBranchesAsync(string token,string q="",string? cursor=null) => Parse(await Json("GET",Route("merchant","branches"),token,Options(q,cursor)),d=>PageFrom(d,x=>new OptionItem(Str(x,"branchId"),Str(x,"displayName"))));
    public async Task<Page<OptionItem>> GetMerchantsAsync(string token,string q="",string? cursor=null) => Parse(await Json("GET",Route("admin","merchants"),token,Options(q,cursor)),d=>PageFrom(d,x=>new OptionItem(Str(x,"merchantId"),Str(x,"merchantName"))
        {
            Phone=x["phone"]?.GetValue<string>(), City=x["city"]?.GetValue<string>(),
            AgreementStatus=x["agreementStatus"]?.GetValue<string>()
        }));
    public async Task<Page<OptionItem>> GetAdminBranchesAsync(string token,string merchantId,string q="",string? cursor=null) => Parse(await Json("GET",Route("admin","merchants",merchantId,"branches"),token,Options(q,cursor)),d=>PageFrom(d,x=>new OptionItem(Str(x,"branchId"),Str(x,"displayName"))));
    private static Dictionary<string,string?> Options(string q,string? cursor) => new(){["limit"]="20",["q"]=q.Length>0?q:null,["cursor"]=cursor};
    public async Task<Page<Draft>> ListDraftsAsync(string token,string role,DraftFilter filter,string? cursor=null)
    {
        var query=Options(filter.Query,cursor); query["limit"]=filter.Limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
        query["merchantId"]=filter.MerchantId; query["branchId"]=filter.BranchId;query["state"]=filter.State;
        return Parse(await Json("GET",Route(role,"submissions"),token,query),d=>PageFrom(d,x=>DraftFrom(x,role=="admin")));
    }
    public async Task<Draft> GetDraftAsync(string token,string role,string id) => Parse(await Json("GET",Route(role,"submissions",id),token),d=>DraftFrom(d,role=="admin"));
    public Task<byte[]> GetImageAsync(string token,string role,string assetId) => Request("GET",Route(role,"media",assetId),token,image:true);
    public async Task<Page<RevisionRecord>> GetRevisionsAsync(string token,string role,string id,string? cursor=null) => Parse(await Json("GET",Route(role,"submissions",id,"revisions"),token,Options("",cursor)),d=>PageFrom(d,RevisionFrom));
    public async Task<RevisionRecord> GetRevisionAsync(string token,string role,string id,int revision) => Parse(await Json("GET",Route(role,"submissions",id,"revisions",revision.ToString(System.Globalization.CultureInfo.InvariantCulture)),token),d=>RevisionFrom(d["revision"]!.AsObject()));
    public Task<JsonObject> CompareAsync(string token,string role,string id,int from,int to) => Json("GET",Route(role,"submissions",id,"compare"),token,new(){["from"]=from.ToString(System.Globalization.CultureInfo.InvariantCulture),["to"]=to.ToString(System.Globalization.CultureInfo.InvariantCulture)});
    public async Task<Draft> SendDraftAsync(string token,WriteIntent intent) => Parse(await Json(intent.Method,intent.Segments,token,intent:intent),d=>DraftFrom(d,intent.Segments is [_, "admin", ..]));
    public async Task<string> UploadImageAsync(string token,UploadIntent intent) => Parse(await Json("POST",Route("merchant","media"),token,upload:intent),d=>Str(d,"assetId"));
    public async Task<JsonObject> SendJsonAsync(string token,WriteIntent intent) => await Json(intent.Method,intent.Segments,token,intent:intent);
    public async Task<JsonObject> GetJsonAsync(string token,string[] segments) => await Json("GET",segments,token);
    public async Task<JsonObject> GetJsonAsync(string token,string[] segments,Dictionary<string,string?>? query) => await Json("GET",segments,token,query);
    public Task<JsonObject> GetMerchantNoticesAsync(string token, bool unread = false, string? before = null) =>
        Json("GET", ["v1", "merchant", "notifications"], token, new()
        {
            ["unread"] = unread ? "1" : null,
            ["before"] = before
        });
    public async Task<JsonArray> GetJsonArrayAsync(string token,string[] segments)
    {
        var bytes = await Request("GET", segments, token);
        try { return JsonNode.Parse(bytes)!.AsArray(); } catch { throw InvalidResponse(); }
    }
    public async Task<bool> ReadyAsync()
    {
        try
        {
            var data = await Json("GET", ["readyz"]);
            return data["ready"]?.GetValue<bool>() ?? false;
        }
        catch { return false; }
    }
    public void Dispose() => client.Dispose();
}
