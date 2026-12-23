using System.Net.Http;
using System.IO;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Maqtoop.Admin;
using Maqtoop.Desktop.Core;
using Maqtoop.Merchant;
using static Maqtoop.Desktop.Tests.Program;

namespace Maqtoop.Desktop.Tests;

internal sealed class Fixture
{
    internal readonly JsonObject Data;
    internal Fixture(string name) {
        var file=Environment.GetEnvironmentVariable(name)??throw new InvalidOperationException();
        Data=JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        foreach(var key in new[]{"apiUrl","controlUrl"}) { var uri=new Uri(S(key));if(!uri.IsLoopback||uri.Scheme!="http")throw new InvalidOperationException(); }
    }
    internal string S(string key)=>Data[key]!.GetValue<string>();
    internal async Task<Session> Login(ICatalogApi api,string actor) => await api.LoginAsync(Data[actor]!["loginName"]!.GetValue<string>(),Data[actor]!["password"]!.GetValue<string>());
    internal Task Login(MerchantViewModel vm,string actor="merchant")=>vm.LoginAsync(Data[actor]!["loginName"]!.GetValue<string>(),Data[actor]!["password"]!.GetValue<string>());
    internal Task Login(AdminViewModel vm,string actor="admin")=>vm.LoginAsync(Data[actor]!["loginName"]!.GetValue<string>(),Data[actor]!["password"]!.GetValue<string>());
    internal CatalogApi Api()=>new(new Uri(S("apiUrl")));
    internal async Task<JsonObject> Control(string path,bool post=false) {
        using var http=new HttpClient();using var req=new HttpRequestMessage(post?HttpMethod.Post:HttpMethod.Get,S("controlUrl")+path);
        req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",S("controlToken"));using var res=await http.SendAsync(req);res.EnsureSuccessStatusCode();return JsonNode.Parse(await res.Content.ReadAsStringAsync())!.AsObject();
    }
    internal string Draft(int index)=>Data["draftIds"]![index]!.GetValue<string>();
}

internal static class LiveTests
{
    static async Task Denied(Func<Task> call,params int[] statuses) { try { await call(); }catch(ApiException e) { Check(e.Status!=null&&statuses.Contains(e.Status.Value));return;}throw new InvalidOperationException(); }
    internal static async Task Run()
    {
        Fixture? m=null,a=null;
        await Test("real-fixtures-required", "http", () => {m=new("MAQTOOP_MERCHANT_RUNTIME");a=new("MAQTOOP_ADMIN_RUNTIME");Check(m.Data["fixtureType"]!.ToString().Contains("PostgreSQL")&&a.Data["fixtureType"]!.ToString().Contains("PostgreSQL"));});
        if(m==null||a==null)return;
        await m.Control("/reset",true);await a.Control("/reset",true);
        using var ma=m.Api();using var aa=a.Api();
        await Test("warranty-merchant-to-admin-real", "http", async () => {
            using var seller = new MerchantViewModel(new SessionGuard(a.Api(),"merchant"));
            using var reviewer = new AdminViewModel(new SessionGuard(a.Api(),"admin"));
            await a.Login(seller);
            await seller.SelectBranchAsync(seller.Branches.First(x => x.Id == a.S("branchId")));
            seller.NewDraft();
            StateTests.Fill(seller);
            seller.AddWarrantyOption();
            foreach (var field in new Dictionary<string,string> {
                ["duration"]="6", ["unit"]="month", ["coverage"]="عيوب التصنيع", ["exclusions"]="الكسر",
                ["guarantorKind"]="supplier", ["guarantorName"]="ضامن تجريبي خاص", ["claimProcedure"]="عبر مقطوب",
                ["startTerms"]="عند الاستلام", ["replacementTerms"]="يكمل المدة في هذا المثال"
            }) seller.SetWarrantyField(field.Key,field.Value);
            await seller.SaveAsync();
            await seller.SubmitAsync();
            Check(seller.Detail?.State == "pending_review");
            await a.Login(reviewer);
            var id = seller.Detail!.Id;
            var draft = await reviewer.Guard.Api.GetDraftAsync(reviewer.Guard.Current!.Token,"admin",id);
            await reviewer.OpenDraftAsync(draft);
            reviewer.SelectWarrantyOption(0);
            reviewer.WarrantySaleAmount = "54000.50";
            reviewer.WarrantyAgreementRef = "TEST-WPF-ONLY";
            Check(reviewer.PrepareWarrantyApproval());
            await reviewer.ConfirmWarrantyApprovalAsync();
            var saved = await reviewer.Guard.Api.GetDraftAsync(reviewer.Guard.Current.Token,"admin",id);
            Check(saved.State=="pending_review" && saved.WarrantyApprovals.Count==1 &&
                saved.WarrantyApprovals[0].SaleAmount=="54000.50" && saved.Version==draft.Version+1);
        });
        var merchant=await m.Login(ma,"merchant");var other=await m.Login(ma,"other");var admin=await a.Login(aa,"admin");var customer=await a.Login(aa,"customer");
        await Test("merchant-cannot-read-other-tenant", "http",()=>Denied(()=>ma.GetDraftAsync(merchant.Token,"merchant",m.S("foreignDraftId")),403,404));
        await Test("other-tenant-cannot-read-private-image", "http",()=>Denied(()=>ma.GetImageAsync(other.Token,"merchant",m.S("assetId")),403,404));
        await Test("customer-cannot-read-admin-queue", "http",()=>Denied(()=>aa.ListDraftsAsync(customer.Token,"admin",new()),403));
        await Test("merchant-cannot-read-admin-options", "http",()=>Denied(()=>ma.GetMerchantsAsync(merchant.Token),403));
        using var vm=new MerchantViewModel(new SessionGuard(ma,"merchant"));
        await Test("merchant-loads-authorized-branches", "http",async()=> {await m.Login(vm);Check(vm.Branches.Count==2&&!vm.Branches.Any(x=>x.Id==m.S("foreignBranchId")));await vm.SelectBranchAsync(vm.Branches.First(x=>x.Id==m.S("branchId")));});
        await Test("merchant-list-paginates-without-duplicates", "http",async()=> {Check(vm.HasMoreDrafts);await vm.LoadDraftsAsync(true);Check(vm.Drafts.Count>=26&&vm.Drafts.Select(x=>x.Id).Distinct().Count()==vm.Drafts.Count);});
        await Test("merchant-creates-draft-from-viewmodel", "http",async()=> {vm.NewDraft();StateTests.Fill(vm);await vm.SaveAsync();Check(vm.Detail?.Version==1&&!vm.Dirty&&!vm.HasPending&&vm.Detail.Content["supplyAmount"]!.ToString()=="54000.25");});
        await Test("merchant-uploads-private-image", "http",async()=> {await vm.UploadAsync(await File.ReadAllBytesAsync(m.S("pngPath")),"image/png");Check(vm.MediaIds.Count==1&&vm.Dirty&&vm.Images.Count==1);await vm.SaveAsync();Check(vm.Detail!.MediaIds.Count==1&&!vm.Dirty);});
        await Test("merchant-edits-content-and-revision", "http",async()=> {var before=vm.Detail!;vm.SetField("model","WPF revised");await vm.SaveAsync();Check(vm.Detail!.Version==before.Version+1&&vm.Detail.Revision==before.Revision+1);});
        await Test("merchant-submit-and-withdraw", "http",async()=> {await vm.SubmitAsync();Check(vm.Detail!.State=="pending_review"&&!vm.CanEdit);await vm.WithdrawAsync();Check(vm.Detail!.State=="withdrawn"&&vm.CanEdit);});
        await Test("same-create-intent-has-one-database-effect", "http",async()=> {var counts=await m.Control("/counts");var intent=CatalogIntents.CreateDraft(m.S("branchId"),vm.Detail!.Content);var one=await ma.SendDraftAsync(merchant.Token,intent);var two=await ma.SendDraftAsync(merchant.Token,intent);var after=await m.Control("/counts");Check(one.Id==two.Id&&after["submission"]!.GetValue<int>()==counts["submission"]!.GetValue<int>()+1);});
        await Test("two-devices-reject-stale-merchant-edit", "http",async()=> {var original=vm.Detail!;var content=(JsonObject)original.Content.DeepClone();content["model"]="Other device";await ma.SendDraftAsync(merchant.Token,CatalogIntents.UpdateDraft(original.Id,original.Version,content));vm.SetField("model","Stale device");await vm.SaveAsync();Check(vm.Conflict&&!vm.HasPending);await vm.ReloadAsync();Check(!vm.Conflict&&vm.Text("model")=="Other device");});
        await Test("merchant-history-and-comparison-real", "http",async()=> {var d=vm.Detail!;var history=await ma.GetRevisionsAsync(merchant.Token,"merchant",d.Id);var revision=await ma.GetRevisionAsync(merchant.Token,"merchant",d.Id,d.Revision);var comparison=await ma.CompareAsync(merchant.Token,"merchant",d.Id,1,d.Revision);Check(history.Items.Count>=2&&revision.Revision==d.Revision&&(comparison["changes"] as JsonArray)!.Count>0);});
        await Test("picker-rejects-revoked-branch-before-bytes", "http",async()=> {Check(vm.BeginFileDialog()&&!vm.ProtectedVisible);await m.Control("/revoke-branch",true);Check(!await vm.EndFileDialogAsync()&&!vm.EditorOpen&&vm.Images.Count==0);await m.Control("/grant-branch",true);});
        using var avm=new AdminViewModel(new SessionGuard(aa,"admin"));
        await Test("admin-queue-filters-and-paginates", "http",async()=> {await a.Login(avm);Check(avm.Drafts.Count==20&&avm.DraftCursor!=null);await avm.LoadDraftsAsync(true);Check(avm.Drafts.Count>=26&&avm.Drafts.Select(x=>x.Id).Distinct().Count()==avm.Drafts.Count);await avm.SearchDraftsAsync("Handset");Check(avm.Drafts.Count>0);});
        await Test("admin-private-details-history-images", "http",async()=> {var d=await aa.GetDraftAsync(admin.Token,"admin",a.S("ownDraftId"));await avm.OpenDraftAsync(d);Check(avm.Detail?.Id==d.Id&&avm.DetailImages.Count==1&&avm.Revisions.Count>0);await avm.OpenRevisionAsync(1);Check(avm.RevisionDetail?.Content!=null);await avm.CompareAsync(1,1);Check(avm.Comparison!=null);});
        await Test("admin-preview-does-not-write", "http",async()=> {var before=await a.Control("/counts?id="+avm.Detail!.Id);Check(!avm.PrepareDecision("approve","disallowed")&&!avm.PrepareDecision("reject"," "));Check(avm.PrepareDecision("request_changes","Synthetic clarification")&&avm.PendingDecision==null);var after=await a.Control("/counts?id="+avm.Detail.Id);Check(before.ToJsonString()==after.ToJsonString());});
        await Test("admin-confirm-writes-exactly-one-decision", "http",async()=> {var id=avm.Detail!.Id;var before=await a.Control("/counts?id="+id);await avm.ConfirmDecisionAsync();var after=await a.Control("/counts?id="+id);Check(avm.Detail!.State=="changes_requested"&&after["review_decision"]!.GetValue<int>()==before["review_decision"]!.GetValue<int>()+1&&!avm.HasPending);});
        foreach(var phase in new[]{"before","after"}) await Test("admin-lost-reply-"+phase+"-commit-retries-once", "http",async()=> {
            var id=a.Draft(phase=="before"?3:4);var d=await aa.GetDraftAsync(admin.Token,"admin",id);var intent=CatalogIntents.DecideDraft(id,"request_changes","Synthetic lost reply",d.Version,d.Revision);var counts=await a.Control("/counts?id="+id);
            await a.Control("/drop?phase="+phase+"&key="+Uri.EscapeDataString(intent.Key),true);
            try {await aa.SendDraftAsync(admin.Token,intent);throw new InvalidOperationException();}catch(ApiException e){Check(e.Status==null);}
            var retry=await aa.SendDraftAsync(admin.Token,intent);var again=await aa.SendDraftAsync(admin.Token,intent);var after=await a.Control("/counts?id="+id);
            Check(retry.Id==again.Id&&retry.Version==again.Version&&after["review_decision"]!.GetValue<int>()==counts["review_decision"]!.GetValue<int>()+1&&after["audit_event"]!.GetValue<int>()==counts["audit_event"]!.GetValue<int>()+1&&after["request_result"]!.GetValue<int>()==counts["request_result"]!.GetValue<int>()+1);
        });
        await Test("two-admin-devices-conflict-without-second-decision", "http",async()=> {var d=await aa.GetDraftAsync(admin.Token,"admin",a.Draft(5));await avm.OpenDraftAsync(d);Check(avm.PrepareDecision("reject","Stale choice"));await aa.SendDraftAsync(admin.Token,CatalogIntents.DecideDraft(d.Id,"request_changes","Other device",d.Version,d.Revision));await avm.ConfirmDecisionAsync();Check(avm.Conflict&&!avm.HasPending&&avm.Detail!.Version==d.Version);});
        await Test("locked-admin-request-rechecks-revoked-session", "http",async()=> {
            var id=a.Draft(6);var d=await aa.GetDraftAsync(admin.Token,"admin",id);var counts=await a.Control("/counts?id="+id);await a.Control("/lock?id="+id,true);var pending=aa.SendDraftAsync(admin.Token,CatalogIntents.DecideDraft(id,"reject","Revoked while waiting",d.Version,d.Revision));
            try {var waiting=false;for(var n=0;n<100;n++){if((await a.Control("/waiting"))["waiting"]!.GetValue<int>()>0){waiting=true;break;}await Task.Delay(50);}Check(waiting);await a.Control("/revoke-session?actor=admin",true);}finally{await a.Control("/unlock",true);}
            await Denied(()=>pending,401,403);var after=await a.Control("/counts?id="+id);Check(counts.ToJsonString()==after.ToJsonString());
        });
        await Test("admin-resume-revocation-purges-private-state", "http",async()=> {avm.Suspend();await avm.ResumeAsync();Check(avm.Guard.Current==null&&avm.Detail==null&&avm.Images.Count==0&&avm.Drafts.Count==0);});
        await RunNative();
        await Test("publication-and-stock-money-invariants", "http",async()=> {foreach(var f in new[]{m,a}){var e=await f.Control("/invariants");Check(e["publicationBlocked"]!.GetValue<bool>()&&e["stockMoneyUnchanged"]!.GetValue<bool>());}Evidence["publicationBlocked"]=true;Evidence["stockAndMoneyUnchanged"]=true;Evidence["realPostgreSqlHttp"]=true;});
    }
    internal static async Task RunNative() {
        var a=new Fixture("MAQTOOP_ADMIN_RUNTIME");
        await Test("merchant-window-real-controls-render", "wpf",async()=> {
            using var native=new MerchantViewModel(new SessionGuard(new FakeApi(),"merchant"));var window=new Maqtoop.Merchant.MainWindow(native);window.ShowActivated=false;window.Show();window.UpdateLayout();await native.LoginAsync("native","x");await native.SelectBranchAsync(native.Branches.Single());native.NewDraft();
            Render(window,"merchant",nodes=> {Step="locate-model";var field=nodes.OfType<TextBox>().Single(x=>AutomationProperties.GetAutomationId(x)=="merchant-field-model");Step="edit-model";field.Text="Native edited model";Check(native.Text("model")=="Native edited model");});
        });
        await Test("admin-window-real-controls-render", "wpf",async()=> {
            using var native=new AdminViewModel(new SessionGuard(a.Api(),"admin"));await a.Login(native,"admin2");await native.OpenDraftAsync(await native.Guard.Api.GetDraftAsync(native.Guard.Current!.Token,"admin",a.Draft(7)));
            Render(new Maqtoop.Admin.MainWindow(native),"admin",nodes=> {var reason=nodes.OfType<TextBox>().Single(x=>AutomationProperties.GetAutomationId(x)=="AdminReason");reason.Text="Native preview reason";var button=nodes.OfType<Button>().Single(x=>AutomationProperties.GetAutomationId(x)=="AdminPreviewChanges");button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(native.HasPreview&&native.PreviewReason=="Native preview reason"&&native.PendingDecision==null);});
        });
        await Test("unified-admin-reference-ui-live-auth-and-rows", "http", async () => {
            using var probe = new AdminInterfaceProbe(new Uri(a.S("apiUrl")));
            probe.Window.ShowActivated = false;
            probe.Window.Show();
            probe.Window.UpdateLayout();
            Check(probe.ScreenId == "A01");
            probe.Navigate("A08");
            Check(probe.ScreenId == "A01");
            await EnterCredentials(probe.Window, a.Data["admin"]!, "حساب الموظف", () => probe.ScreenId == "A02");
            Check(probe.ScreenId == "A02");
            await CheckAdminWorkspace(probe,a);
            probe.Navigate("A08");
            probe.Window.UpdateLayout();
            Check(probe.ScreenId == "A08" && probe.TableRows > 0);
            var bitmap = new RenderTargetBitmap(Math.Max(1, (int)probe.Window.ActualWidth), Math.Max(1, (int)probe.Window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(probe.Window);
            Check(bitmap.PixelWidth > 500 && bitmap.PixelHeight > 400);
        });
        await Test("unified-merchant-reference-ui-live-auth-and-rows", "http", async () => {
            var m = new Fixture("MAQTOOP_MERCHANT_RUNTIME");
            using var probe = new MerchantInterfaceProbe(new Uri(m.S("apiUrl")));
            probe.Window.ShowActivated = false;
            probe.Window.Show();
            probe.Window.UpdateLayout();
            Check(probe.ScreenId == "M16");
            probe.Navigate("M20");
            Check(probe.ScreenId == "M16");
            await EnterCredentials(probe.Window, m.Data["merchant"]!, "اسم الحساب",
                () => !Descendants(probe.Window).OfType<PasswordBox>().Any(p => p.IsVisible));
            Check(probe.ScreenId == "M16");
            probe.Navigate("M20");
            probe.Window.UpdateLayout();
            Check(probe.ScreenId == "M20" && probe.TableRows > 0);
            var bitmap = new RenderTargetBitmap(Math.Max(1, (int)probe.Window.ActualWidth), Math.Max(1, (int)probe.Window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(probe.Window);
            Check(bitmap.PixelWidth > 500 && bitmap.PixelHeight > 400);
        });
    }
    static async Task EnterCredentials(Window window, JsonNode actor, string loginField, Func<bool> accepted)
    {
        var controls = Descendants(window).ToArray();
        var login = controls.OfType<TextBox>().Single(t => t.IsVisible && AutomationProperties.GetName(t) == loginField);
        var password = controls.OfType<PasswordBox>().Single(p => p.IsVisible);
        var button = controls.OfType<Button>().Single(b => b.IsVisible &&
            ((b.Content as string) == "دخول" || AutomationProperties.GetName(b) == "دخول"));
        Check(login.Text.Length == 0 && password.Password.Length == 0);
        login.Text = actor["loginName"]!.GetValue<string>();
        password.Password = actor["password"]!.GetValue<string>();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!accepted()) await Task.Delay(50, deadline.Token);
        Check(password.Password.Length == 0);
    }
    static void Render(Window window,string role,Action<DependencyObject[]> interact) {
        try {Step="show-window";window.ShowActivated=false;window.Show();window.UpdateLayout();var nodes=Descendants(window).ToArray();Step="native-controls";Check(window.FlowDirection==FlowDirection.RightToLeft&&nodes.OfType<TextBox>().Any()&&nodes.OfType<PasswordBox>().Any()&&nodes.OfType<Button>().Count()>=3);interact(nodes);window.UpdateLayout();Step="render-window";var bitmap=new RenderTargetBitmap(Math.Max(1,(int)window.ActualWidth),Math.Max(1,(int)window.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap.Render(window);Check(bitmap.PixelWidth>500&&bitmap.PixelHeight>400);Step="save-screenshot";SaveScreenshot(bitmap,role);Evidence[role+"WpfRendered"]=true;}finally{window.Close();}
    }
    static async Task CheckAdminWorkspace(AdminInterfaceProbe probe, Fixture fixture)
    {
        var window = probe.Window;
        var ids = Enumerable.Range(2,37).Concat(Enumerable.Range(45,42)).Select(n => $"A{n:00}").ToArray();
        Check(ids.Length == 79);
        Button ButtonNamed(string name) => Descendants(window).OfType<Button>().First(x => x.IsVisible && AutomationProperties.GetName(x)==name);
        void Click(string name)
        {
            ButtonNamed(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
        }
        void Capture(string id)
        {
            var image = new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
            image.Render(window);
            SaveScreenshot(image,"desk-"+id);
        }
        window.UpdateLayout();
        Step="dashboard-rail";
        Click("المالية والتسويات");
        Click("دليل الحسابات");
        Check(probe.ScreenId=="A69");
        await window.Dispatcher.InvokeAsync(window.UpdateLayout, System.Windows.Threading.DispatcherPriority.ContextIdle);
        Capture("expanded");
        foreach (string id in ids)
        {
            Step="navigate-"+id;
            probe.Navigate(id);
            window.UpdateLayout();
            Check(probe.ScreenId == id);
            Check(Descendants(window).OfType<Button>().Any(x=>x.IsVisible && AutomationProperties.GetName(x)=="تسجيل الخروج"));
            Check(!Descendants(window).OfType<TextBlock>().Any(x=>x.IsVisible && x.Text.Contains("PAY-8407")));
            Capture(id);
            if(id=="A54")
            {
                Step="inventory-preview";
                Click("معاينة");
                Check(Descendants(window).OfType<TextBlock>().Any(x=>x.Text=="اختر دفعة من المخزون قبل المعاينة."));
                Check(!Descendants(window).OfType<TextBox>().Any(x=>AutomationProperties.GetName(x)=="رمز الصنف"));
                Check(Descendants(window).OfType<Button>().Any(x=>x.IsVisible && AutomationProperties.GetName(x)=="اختيار دفعة من المخزون"));
                Check(!Descendants(window).OfType<Button>().Any(x=>x.IsEnabled && AutomationProperties.GetName(x)=="تأكيد التنفيذ"));
            }
            if(id is "A08" or "A20" or "A54")await Task.Yield();
        }
        Step="privacy-lock-preserves-catalog";
        probe.Navigate("A08");
        window.UpdateLayout();
        var search=Descendants(window).OfType<TextBox>().Single(t=>AutomationProperties.GetName(t)=="بحث باسم الصنف أو التاجر");
        search.Text="اختبار حفظ البحث";
        var beforeLock=window.WindowState;
        window.WindowState=WindowState.Minimized;
        await Task.Yield();
        probe.Navigate("A03");
        Check(probe.ScreenId=="A08" && probe.Token!=null && !search.IsVisible);
        window.WindowState=beforeLock;
        window.UpdateLayout();
        var resume=Descendants(window).OfType<Button>().FirstOrDefault(b=>b.IsVisible && b.IsEnabled &&
            b.Content as string=="إعادة التحقق من الجلسة");
        resume?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        using(var wait=new CancellationTokenSource(TimeSpan.FromSeconds(15)))
            while(!search.IsVisible)await Task.Delay(50,wait.Token);
        Check(probe.ScreenId=="A08" && search.Text=="اختبار حفظ البحث");
        search.Clear();
        Step="desk-read-interruption";
        try
        {
            await fixture.Control("/interrupt-admin-read",true);
            await probe.RefreshAsync();
            foreach (string id in ids)
            {
                Step="load-error-"+id;
                probe.Navigate(id);
                window.UpdateLayout();
                Check(probe.ScreenId==id && ButtonNamed("إعادة المحاولة").IsEnabled);
                Check(Descendants(window).OfType<TextBlock>().Any(t=>t.Text.StartsWith("تعذّر تحديث بيانات الإدارة")));
                Check(!Descendants(window).OfType<Button>().Any(t=>AutomationProperties.GetName(t)=="حفظ مسودة"));
                Capture("error-"+id);
            }
        }
        finally { await fixture.Control("/resume-admin-read",true); }
        Step="desk-retry";
        var retryButton=ButtonNamed("إعادة المحاولة");
        Click("إعادة المحاولة");
        using(var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(25)))
        {
            do
            {
                await Task.Delay(50,deadline.Token);
                window.UpdateLayout();
                Step="desk-retry-"+probe.ScreenId;
                if(!retryButton.IsVisible && Descendants(window).OfType<Button>().Any(t=>t.IsVisible &&
                    AutomationProperties.GetName(t)=="إعادة المحاولة"))
                {
                    Capture("retry-failed");
                    throw new InvalidOperationException("The retry returned a second error");
                }
            } while(retryButton.IsVisible || !Descendants(window).OfType<Button>()
                .Any(t=>t.IsVisible && t.IsEnabled && AutomationProperties.GetName(t)=="حفظ مسودة"));
            await window.Dispatcher.InvokeAsync(window.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
            Capture("recovered");
        }
        Step="desk-retry-loaded";
        Check(probe.ScreenId=="A86" && ButtonNamed("حفظ مسودة").IsEnabled);
        Check(!Descendants(window).OfType<TextBlock>().Any(t=>t.IsVisible && t.Text.StartsWith("تعذّر تحديث بيانات الإدارة")));
        Step="desk-back";
        probe.Navigate("A06");
        window.UpdateLayout();
        Click("جرد المخزن وتسوية الفروقات");
        Check(probe.ScreenId=="A54");
        Click("رجوع");
        Check(probe.ScreenId=="A06");
    }

    static void SaveScreenshot(BitmapSource bitmap,string role) {
        var directory=Environment.GetEnvironmentVariable("MAQTOOP_DESKTOP_SCREENSHOTS");if(string.IsNullOrWhiteSpace(directory))return;
        var target=Path.GetFullPath(directory);var temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        if(!Path.IsPathFullyQualified(directory)||!target.StartsWith(temp,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Screenshot directory must be private temporary storage");
        Directory.CreateDirectory(target);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var output=File.Create(Path.Combine(target,role+"-wpf.png"));encoder.Save(output);
    }
    static IEnumerable<DependencyObject> Descendants(DependencyObject node) {for(var i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){var child=VisualTreeHelper.GetChild(node,i);yield return child;foreach(var d in Descendants(child))yield return d;}}
}
