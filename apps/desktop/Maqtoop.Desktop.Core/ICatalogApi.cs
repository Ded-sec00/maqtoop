using System.Text.Json.Nodes;
namespace Maqtoop.Desktop.Core;
public interface ICatalogApi : IDisposable
{
    Uri BaseUri { get; }
    Task<Session> LoginAsync(string name, string password);
    Task<Identity> MeAsync(string token);
    Task LogoutAsync(string token);
    Task<Page<OptionItem>> GetMerchantBranchesAsync(string token, string q = "", string? cursor = null);
    Task<Page<OptionItem>> GetMerchantsAsync(string token, string q = "", string? cursor = null);
    Task<Page<OptionItem>> GetAdminBranchesAsync(string token, string merchantId, string q = "", string? cursor = null);
    Task<Page<Draft>> ListDraftsAsync(string token, string role, DraftFilter filter, string? cursor = null);
    Task<Draft> GetDraftAsync(string token, string role, string id);
    Task<byte[]> GetImageAsync(string token, string role, string assetId);
    Task<Page<RevisionRecord>> GetRevisionsAsync(string token, string role, string id, string? cursor = null);
    Task<RevisionRecord> GetRevisionAsync(string token, string role, string id, int revision);
    Task<JsonObject> CompareAsync(string token, string role, string id, int from, int to);
    Task<Draft> SendDraftAsync(string token, WriteIntent intent);
    Task<string> UploadImageAsync(string token, UploadIntent intent);
    Task<JsonObject> SendJsonAsync(string token, WriteIntent intent) => throw new NotImplementedException();
    Task<JsonObject> GetJsonAsync(string token, string[] segments) => throw new NotImplementedException();
    Task<JsonArray> GetJsonArrayAsync(string token, string[] segments) => throw new NotImplementedException();
    Task<bool> ReadyAsync() => Task.FromResult(false);
}
