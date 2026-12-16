using System.Text.Json.Nodes;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Maqtoop.Desktop.UI;
using Maqtoop.Desktop.Core;
using Maqtoop.Merchant;
using Maqtoop.Admin;
using static Maqtoop.Desktop.Tests.Program;

namespace Maqtoop.Desktop.Tests;

internal static class StateTests
{
    static TaskCompletionSource<T> Deferred<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal static async Task Run()
    {
        await Test("image-landscape-fits-without-stretching", "state", () => {var image=ImageUtil.FromBytes(Png(3200,800));Check(image.PixelWidth==1600&&image.PixelHeight==400&&image.IsFrozen);});
        await Test("image-portrait-fits-both-dimensions", "state", () => {var image=ImageUtil.FromBytes(Png(800,3200));Check(image.PixelWidth==400&&image.PixelHeight==1600&&image.IsFrozen);});
        await Test("image-small-source-is-not-upscaled", "state", () => {var image=ImageUtil.FromBytes(Png(32,48));Check(image.PixelWidth==32&&image.PixelHeight==48&&image.IsFrozen);});
        await Test("image-over-source-pixel-budget-is-rejected", "state", () => {try{ImageUtil.FromBytes(Png(4001,4000));}catch(ArgumentException){return;}throw new InvalidOperationException();});
        await Test("image-over-source-dimension-is-rejected", "state", () => {try{ImageUtil.FromBytes(Png(16385,1));}catch(ArgumentException){return;}throw new InvalidOperationException();});
        await Test("merchant-import-retries-by-branch-and-row", "state", () => {
            var row=new JsonObject {["suggestedTitle"]="صنف",["initialQuantity"]=2};
            var intent=CatalogIntents.ImportDraft("10",row);
            Check(intent.Key==CatalogIntents.ImportDraft("10",row).Key && intent.Key!=CatalogIntents.ImportDraft("20",row).Key);
            row["initialQuantity"]=4;
            Check(intent.Key!=CatalogIntents.ImportDraft("10",row).Key);
        });
        await Test("merchant-retry-preserves-key-and-rejects-wrong-branch", "state", () => {
            var sale=CatalogIntents.CreateMerchantPos("10","صنف",3,"100");
            var recovered=WriteIntent.ResumeMerchant("pos","10",sale.Body,sale.Key);
            Check(recovered.Key==sale.Key && recovered.Body==sale.Body && sale.Segments.SequenceEqual(recovered.Segments));
            try{ WriteIntent.ResumeMerchant("pos","11",sale.Body,sale.Key);throw new InvalidOperationException(); }
            catch(ArgumentException){}
        });
        await Test("intent-snapshots-json", "state", () => {
            var body=new JsonObject { ["model"]="before" }; var i=CatalogIntents.CreateDraft("1",body); body["model"]="after";
            Check(i.Body.Contains("before") && !i.Body.Contains("after") && i.Key.Length>10);
        });
        await Test("distinct-user-intents-use-distinct-keys", "state", () => Check(CatalogIntents.SubmitDraft("x",1).Key!=CatalogIntents.SubmitDraft("x",1).Key));
        await Test("upload-defensive-copy", "state", () => { byte[] b=[1,2,3]; var i=new UploadIntent(b,"image/png","1");b[0]=9;Check(i.Bytes.Span[0]==1); });
        await Test("wrong-role-login-is-denied", "state", async () => {
            using var api=new FakeApi { Login=(n,p)=>Task.FromResult(FakeApi.NewSession(n,"admin")) }; using var g=new SessionGuard(api,"merchant");
            Check(!await g.LoginAsync("x","x") && g.Current==null && !g.IsActive);
        });
        await Test("expired-login-is-denied", "state", async () => {
            using var api=new FakeApi { Login=(n,p)=>Task.FromResult(FakeApi.NewSession(n,expiry:DateTimeOffset.UtcNow.AddSeconds(-1))) };using var g=new SessionGuard(api,"merchant");
            Check(!await g.LoginAsync("x","x") && !g.IsActive);
        });
        await Test("local-expiry-clears-session-before-protected-request", "state", async () => {
            using var api=new FakeApi{Login=(n,p)=>Task.FromResult(FakeApi.NewSession(n,expiry:DateTimeOffset.UtcNow.AddMilliseconds(100)))};using var g=new SessionGuard(api,"merchant",TimeSpan.FromHours(1));await g.LoginAsync("x","x");Check(g.IsActive);await Task.Delay(150);Check(g.Capture()==null&&g.Current==null&&!g.IsActive);
        });
        await Test("older-login-does-not-clear-new-login-busy-state", "state", async () => {
            var old=Deferred<Session>();var fresh=Deferred<Session>();using var api=new FakeApi{Login=(n,p)=>n=="old"?old.Task:fresh.Task};using var g=new SessionGuard(api,"merchant");var first=g.LoginAsync("old","x");var second=g.LoginAsync("new","x");old.SetResult(FakeApi.NewSession("old"));Check(!await first&&g.IsBusy&&g.Current==null);fresh.SetResult(FakeApi.NewSession("new"));Check(await second&&g.Current!.LoginName=="new");
        });
        await Test("logout-cancels-deferred-login", "state", async () => {
            var d=Deferred<Session>();using var api=new FakeApi { Login=(n,p)=>d.Task };using var g=new SessionGuard(api,"merchant");
            var login=g.LoginAsync("x","x");await g.LogoutAsync();d.SetResult(FakeApi.NewSession("x"));await login;Check(g.Current==null&&!g.IsActive);
        });
        await Test("suspension-invalidates-request-stamp", "state", async () => {
            using var api=new FakeApi();using var g=new SessionGuard(api,"merchant");await g.LoginAsync("x","x");var s=g.Capture()!;g.Suspend();Check(!g.IsActive&&!g.IsCurrent(s)&&g.Current!=null);
        });
        await Test("resume-stays-covered-until-identity-response", "state", async () => {
            using var api=new FakeApi();using var g=new SessionGuard(api,"merchant");await g.LoginAsync("x","x");g.Suspend();var d=Deferred<Identity>();api.Me=t=>d.Task;
            var resume=g.ResumeAsync();Check(!g.IsActive);d.SetResult(new("x","x","merchant"));Check(await resume && g.IsActive);
        });
        await Test("resume-denies-changed-account", "state", async () => {
            using var api=new FakeApi();using var g=new SessionGuard(api,"merchant");await g.LoginAsync("x","x");g.Suspend();api.Me=t=>Task.FromResult(new Identity("other","other","merchant"));
            Check(!await g.ResumeAsync()&&g.Current==null);
        });
        await Test("stale-denial-does-not-clear-new-session", "state", async () => {
            using var api=new FakeApi();using var g=new SessionGuard(api,"merchant");await g.LoginAsync("old","x");var s=g.Capture()!;await g.LogoutAsync();await g.LoginAsync("new","x");
            g.HandleDenied(new ApiException(401,"SESSION_INVALID","denied"),s);Check(g.Current?.LoginName=="new"&&g.IsActive);
        });
        await Test("current-denial-purges-private-editor", "state", async () => {
            using var vm=new MerchantViewModel(new SessionGuard(new FakeApi(),"merchant"));await vm.LoginAsync("x","x");await vm.SelectBranchAsync(vm.Branches.Single());vm.NewDraft();vm.SetField("brand","private");
            vm.Guard.HandleDenied(new ApiException(401,"SESSION_INVALID","denied"),vm.Guard.Capture()!);Check(vm.Guard.Current==null&&vm.Content.Count==0&&vm.Branches.Count==0&&!vm.EditorOpen);
        });
        await Test("picker-is-covered-and-rechecks-authorization", "state", async () => {
            using var api=new FakeApi();using var vm=new MerchantViewModel(new SessionGuard(api,"merchant"));await vm.LoginAsync("x","x");await vm.SelectBranchAsync(vm.Branches.Single());vm.NewDraft();Check(vm.BeginFileDialog()&&!vm.ProtectedVisible);
            api.Me=t=>Task.FromException<Identity>(new ApiException(401,"SESSION_INVALID","denied"));Check(!await vm.EndFileDialogAsync()&&vm.Content.Count==0&&!vm.Guard.IsActive);
        });
        await Test("merchant-validation-keeps-decimal-as-text", "state", async () => {
            using var vm=new MerchantViewModel(new SessionGuard(new FakeApi(),"merchant"));await vm.LoginAsync("x","x");await vm.SelectBranchAsync(vm.Branches.Single());vm.NewDraft();Fill(vm);vm.SetField("supplyAmount","54000.12345678");Check(vm.Valid&&vm.Content["supplyAmount"]!.GetValue<string>()=="54000.12345678");vm.SetField("supplyAmount","1e3");Check(!vm.Valid);
        });
        await Test("deferred-private-detail-cannot-cross-login-owner", "state", async () => {
            var d=Deferred<Draft>();using var api=AdminFake();api.Detail=(t,r,i)=>d.Task;using var vm=new AdminViewModel(new SessionGuard(api,"admin"));await vm.LoginAsync("old","x");var read=vm.OpenDraftAsync(Specimen());await vm.LogoutAsync();await vm.LoginAsync("new","x");d.SetResult(Specimen());await read;Check(vm.Detail==null&&vm.Guard.Current!.LoginName=="new"&&vm.Images.Count==0);
        });
        await Test("admin-ambiguous-intent-survives-same-owner-resume", "state", async () => {
            using var api=AdminFake();var calls=new List<WriteIntent>();api.Write=(t,i)=>{calls.Add(i);return Task.FromException<Draft>(new ApiException(null,"CONNECTION_FAILED","offline"));};using var vm=new AdminViewModel(new SessionGuard(api,"admin"));await vm.LoginAsync("admin","x");await vm.OpenDraftAsync(Specimen());Check(!vm.PrepareDecision("reject",new string('x',2001)));Check(vm.PrepareDecision("reject","Synthetic reason")&&calls.Count==0);await vm.ConfirmDecisionAsync();var intent=vm.PendingDecision??throw new InvalidOperationException();vm.Suspend();await vm.ResumeAsync();await vm.RetryDecisionAsync();Check(calls.Count==2&&ReferenceEquals(calls[0],calls[1])&&calls[1].Body==intent.Body&&calls[1].Key==intent.Key);await vm.LogoutAsync();await vm.LoginAsync("otheradmin","x");Check(vm.PendingDecision==null);
        });
        await Test("merchant-ambiguous-write-retains-intent-and-locks-edits", "state", async () => {
            using var api=new FakeApi();var calls=new List<WriteIntent>();api.Write=(t,i)=>{calls.Add(i);return Task.FromException<Draft>(new ApiException(null,"TIMEOUT","timeout"));};using var vm=new MerchantViewModel(new SessionGuard(api,"merchant"));await vm.LoginAsync("merchant","x");await vm.SelectBranchAsync(vm.Branches.Single());vm.NewDraft();Fill(vm);await vm.SaveAsync();var intent=vm.PendingWrite!;Check(vm.HasPending&&!vm.CanEdit&&!vm.CanNavigate);vm.SetField("model","must not change");Check(!vm.Text("model").Contains("must not"));vm.Suspend();await vm.ResumeAsync();await vm.RetryAsync();Check(calls.Count==2&&ReferenceEquals(intent,calls[1]));await vm.LogoutAsync();Check(!vm.HasPending);
        });
        await Test("admin-retry-waits-for-resume-detail-load", "state", async () => {
            using var api=AdminFake();var writes=0;api.Write=(t,i)=>{writes++;return Task.FromException<Draft>(new ApiException(null,"TIMEOUT","timeout"));};using var vm=new AdminViewModel(new SessionGuard(api,"admin"));await vm.LoginAsync("admin","x");await vm.OpenDraftAsync(Specimen());Check(vm.PrepareDecision("reject","Synthetic resume race"));await vm.ConfirmDecisionAsync();Check(writes==1&&vm.HasPending);vm.Suspend();var d=Deferred<Draft>();api.Detail=(t,r,i)=>d.Task;var resume=vm.ResumeAsync();await vm.RetryDecisionAsync();Check(writes==1);d.SetResult(Specimen());await resume;await vm.RetryDecisionAsync();Check(writes==2);
        });
        await Test("late-logout-response-cannot-purge-new-owner-editor", "state", async () => {
            using var api=new FakeApi();using var vm=new MerchantViewModel(new SessionGuard(api,"merchant"));await vm.LoginAsync("old","x");var d=Deferred<bool>();api.Logout=t=>t=="old"?d.Task:Task.CompletedTask;var logout=vm.LogoutAsync();await vm.LoginAsync("new","x");await vm.SelectBranchAsync(vm.Branches.Single());vm.NewDraft();vm.SetField("model","new owner");d.SetResult(true);await logout;Check(vm.Guard.Current?.LoginName=="new"&&vm.EditorOpen&&vm.Text("model")=="new owner");
        });
        await Test("late-picker-validation-cannot-purge-new-owner-editor", "state", async () => {
            using var api=new FakeApi();using var vm=new MerchantViewModel(new SessionGuard(api,"merchant"));await vm.LoginAsync("old","x");await vm.SelectBranchAsync(vm.Branches.Single());vm.NewDraft();Check(vm.BeginFileDialog());var d=Deferred<Identity>();api.Me=t=>t=="old"?d.Task:Task.FromResult(new Identity(t,t,"merchant"));var end=vm.EndFileDialogAsync();await vm.LogoutAsync();await vm.LoginAsync("new","x");await vm.SelectBranchAsync(vm.Branches.Single());vm.NewDraft();vm.SetField("model","new owner");d.SetResult(new("old","old","merchant"));Check(!await end&&vm.Guard.Current?.LoginName=="new"&&vm.EditorOpen&&vm.Text("model")=="new owner"&&vm.Error==null);
        });
        await Test("late-branch-heartbeat-failure-cannot-change-new-owner", "state", async () => {
            using var api=new FakeApi();using var vm=new MerchantViewModel(new SessionGuard(api,"merchant"));await vm.LoginAsync("old","x");await vm.SelectBranchAsync(vm.Branches.Single());vm.NewDraft();var d=Deferred<Page<OptionItem>>();api.Branches=t=>t=="old"?d.Task:Task.FromResult(new Page<OptionItem>([new("1","Synthetic")],false,null));await vm.Guard.RevalidateAsync();await vm.LogoutAsync();await vm.LoginAsync("new","x");await vm.SelectBranchAsync(vm.Branches.Single());vm.NewDraft();vm.SetField("model","new owner");d.SetException(new ApiException(null,"TIMEOUT","Old branch failure"));await Dispatcher.Yield(DispatcherPriority.Background);Check(vm.Guard.Current?.LoginName=="new"&&vm.EditorOpen&&vm.Text("model")=="new owner"&&vm.Error==null);
        });
        await Test("pending-resume-transient-branch-failure-stays-covered", "state", async () => {
            using var api=new FakeApi();api.Write=(t,i)=>Task.FromException<Draft>(new ApiException(null,"TIMEOUT","timeout"));using var vm=new MerchantViewModel(new SessionGuard(api,"merchant"));await vm.LoginAsync("merchant","x");await vm.SelectBranchAsync(vm.Branches.Single());vm.NewDraft();Fill(vm);await vm.SaveAsync();var intent=vm.PendingWrite??throw new InvalidOperationException();vm.Suspend();api.Branches=t=>Task.FromException<Page<OptionItem>>(new ApiException(503,"UNAVAILABLE","unavailable"));await vm.ResumeAsync();Check(vm.HasPending&&ReferenceEquals(intent,vm.PendingWrite)&&vm.Guard.IsSuspended&&!vm.ProtectedVisible);api.Branches=t=>Task.FromResult(new Page<OptionItem>([new("1","Synthetic")],false,null));await vm.ResumeAsync();Check(vm.EditorOpen&&vm.RetryCommand.CanExecute(null));api.Write=(t,i)=>{Check(ReferenceEquals(intent,i));return Task.FromResult(new Draft("synthetic","1","draft",1,1,JsonNode.Parse(i.Body)!.AsObject(),[]));};await vm.RetryAsync();Check(!vm.HasPending&&vm.Detail?.Id=="synthetic");
        });
    }
    static byte[] Png(int width,int height){var bitmap=BitmapSource.Create(width,height,96,96,PixelFormats.Gray8,null,new byte[checked(width*height)],width);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var stream=new MemoryStream();encoder.Save(stream);return stream.ToArray();}
    static Draft Specimen()=>new("synthetic","1","pending_review",2,1,new JsonObject{["mediaAssetIds"]=new JsonArray()},[]);
    static FakeApi AdminFake()=>new(){Login=(n,p)=>Task.FromResult(FakeApi.NewSession(n,"admin")),Me=t=>Task.FromResult(new Identity(t,t,"admin")),Detail=(t,r,i)=>Task.FromResult(Specimen())};
    internal static void Fill(MerchantViewModel vm) { foreach(var (k,v) in new[]{("brand","Synthetic"),("model","WPF handset"),("color","black"),("suggestedTitle","Synthetic WPF handset"),("description","Synthetic acceptance specimen"),("storageGb","128"),("ramGb","8"),("initialQuantity","1"),("supplyAmount","54000.25")})vm.SetField(k,v); }
}
