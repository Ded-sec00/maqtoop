using System.Text.Json.Nodes;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Desktop.Tests;

internal sealed class FakeApi : ICatalogApi
{
    public Uri BaseUri => new("http://127.0.0.1:1");
    internal Func<string,string,Task<Session>> Login = (n,p) => Task.FromResult(NewSession(n));
    internal Func<string,Task<Identity>> Me = t => Task.FromResult(new Identity(t,t,"merchant"));
    internal Func<string,Task> Logout = t => Task.CompletedTask;
    internal Func<string,Task<Page<OptionItem>>> Branches = t => Task.FromResult(new Page<OptionItem>([new("1","Synthetic")],false,null));
    internal Func<string,WriteIntent,Task<Draft>> Write = (t,i) => throw new NotImplementedException();
    internal Func<string,string,string,Task<Draft>> Detail = (t,r,i) => throw new NotImplementedException();
    internal static Session NewSession(string name="merchant", string role="merchant", DateTimeOffset? expiry=null) => new(name,expiry??DateTimeOffset.UtcNow.AddHours(1),name,role,name);
    public Task<Session> LoginAsync(string name,string password) => Login(name,password);
    public Task<Identity> MeAsync(string token) => Me(token);
    public Task LogoutAsync(string token) => Logout(token);
    public Task<Page<OptionItem>> GetMerchantBranchesAsync(string token,string q="",string? cursor=null) => Branches(token);
    public Task<Page<OptionItem>> GetMerchantsAsync(string token,string q="",string? cursor=null) => Task.FromResult(new Page<OptionItem>([],false,null));
    public Task<Page<OptionItem>> GetAdminBranchesAsync(string token,string merchantId,string q="",string? cursor=null) => Task.FromResult(new Page<OptionItem>([],false,null));
    public Task<Page<Draft>> ListDraftsAsync(string token,string role,DraftFilter filter,string? cursor=null) => Task.FromResult(new Page<Draft>([],false,null));
    public Task<Draft> GetDraftAsync(string token,string role,string id) => Detail(token,role,id);
    public Task<byte[]> GetImageAsync(string token,string role,string id) => throw new NotImplementedException();
    public Task<Page<RevisionRecord>> GetRevisionsAsync(string token,string role,string id,string? cursor=null) => Task.FromResult(new Page<RevisionRecord>([],false,null));
    public Task<RevisionRecord> GetRevisionAsync(string token,string role,string id,int revision) => throw new NotImplementedException();
    public Task<JsonObject> CompareAsync(string token,string role,string id,int from,int to) => throw new NotImplementedException();
    public Task<Draft> SendDraftAsync(string token,WriteIntent intent) => Write(token,intent);
    public Task<string> UploadImageAsync(string token,UploadIntent intent) => throw new NotImplementedException();
    public void Dispose() { }
}
