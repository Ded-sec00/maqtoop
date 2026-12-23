using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Maqtoop.Admin;
using Maqtoop.Desktop.Core;
using Maqtoop.Merchant;
using static Maqtoop.Desktop.Tests.Program;

namespace Maqtoop.Desktop.Tests;

internal static class HandoverCycleTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr FindWindow(string cls,string title);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
    static void ChooseImage(string? file)
    {
        var trace=Path.Combine(S(Config(),"captureDir"),"picker.log");
        File.AppendAllText(trace,"start\n");
        for(int i=0;i<200;i++)
        {
            Thread.Sleep(100);
            var handle=FindWindow("#32770","اختيار صورة المنتج الخاصة");
            if(handle==IntPtr.Zero) continue;
            GetWindowThreadProcessId(handle,out var pid);
            if(pid!=Environment.ProcessId) continue;
            var dialog=AutomationElement.FromHandle(handle);
            if(i%10==0) File.AppendAllText(trace,"dialog found\n");
            AutomationElement? Find(string id)=>dialog.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,id));
            if(file==null)
            {
                var cancel=Find("2");
                if(cancel==null) continue;
                ((InvokePattern)cancel.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                return;
            }
            var edit=dialog.FindFirst(TreeScope.Descendants,new AndCondition(
                new PropertyCondition(AutomationElement.ClassNameProperty,"Edit"),
                new OrCondition(new PropertyCondition(AutomationElement.AutomationIdProperty,"1148"),
                    new PropertyCondition(AutomationElement.AutomationIdProperty,"1001"))));
            var open=Find("1");
            if(edit==null || open==null) continue;
            File.AppendAllText(trace,"edit and open found\n");
            ((ValuePattern)edit.GetCurrentPattern(ValuePattern.Pattern)).SetValue(file);
            Thread.Sleep(250);
            if(((ValuePattern)edit.GetCurrentPattern(ValuePattern.Pattern)).Current.Value != file) throw new InvalidOperationException("Selected path mismatch");
            Check(PostMessage(handle,0x111,1,0));
            return;
        }
        throw new TimeoutException("Native image selector unavailable");
    }

    static void VerifyPreview(Window editor,string file)
    {
        var source=(BitmapSource)Named<Image>(editor,"معاينة صورة المنتج").Source;
        using var input=File.OpenRead(file);
        var expected=BitmapFrame.Create(input,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        static byte[] Pixels(BitmapSource image)
        {
            var bitmap=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);
            var stride=bitmap.PixelWidth*4;
            var data=new byte[stride*bitmap.PixelHeight];
            bitmap.CopyPixels(data,stride,0);
            return data;
        }
        Check(source.PixelWidth==expected.PixelWidth && Pixels(source).SequenceEqual(Pixels(expected)));
    }

    static JsonObject Config()
    {
        var path = Environment.GetEnvironmentVariable("MAQTOOP_HANDOVER_CONFIG")
            ?? throw new InvalidOperationException("Missing MAQTOOP_HANDOVER_CONFIG");
        return JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    }

    static string S(JsonObject cfg, string key) => cfg[key]!.GetValue<string>();

    internal static async Task RunLocalDemoBootstrap()
    {
        var cfg = Config();
        await Test("local-demo-creates-first-admin-from-native-window", "http", async () =>
        {
            var assembly = typeof(Maqtoop.Admin.App).Assembly;
            var runtimeType = assembly.GetType("Maqtoop.Desktop.LocalDemoRuntime", throwOnError: true)!;
            var runtime = Activator.CreateInstance(runtimeType,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                null, [S(cfg, "runtimeDirectory")], null)!;
            const System.Reflection.BindingFlags methods = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var prepare = runtimeType.GetMethod("EnsureRunningAsync", methods)!
                .CreateDelegate<Func<CancellationToken, Task<bool>>>(runtime);
            var create = runtimeType.GetMethod("CreateAdminAsync", methods)!
                .CreateDelegate<Func<string, string, Task<string?>>>(runtime);
            var setupType = assembly.GetType("Maqtoop.Desktop.LocalDemoSetupWindow", throwOnError: true)!;
            var dialog = (Window)Activator.CreateInstance(setupType, new FontFamily("Segoe UI"), prepare, create)!;
            Exception? failure = null;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(55));
            using var registration = deadline.Token.Register(() => dialog.Dispatcher.InvokeAsync(() =>
            {
                if (dialog.IsVisible) dialog.Close();
            }));
            _ = dialog.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    var account = (TextBox)dialog.FindName("Account");
                    while (!account.IsVisible) await Task.Delay(40, deadline.Token);
                    CaptureDpis(dialog, S(cfg, "captureDir"), "local-demo-first-admin", 96);
                    account.Text = S(cfg, "adminLogin");
                    ((PasswordBox)dialog.FindName("Password")).Password = S(cfg, "adminPassword");
                    ((PasswordBox)dialog.FindName("Confirmation")).Password = S(cfg, "adminPassword");
                    ((Button)dialog.FindName("Submit")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch (Exception error)
                {
                    failure = error;
                    if (dialog.IsVisible) dialog.Close();
                }
            });
            var accepted = dialog.ShowDialog();
            if (failure != null) throw failure;
            Check(accepted == true);
            using var api = new CatalogApi(new Uri(S(cfg, "apiUrl")), useProxy: false);
            var session = await api.LoginAsync(S(cfg, "adminLogin"), S(cfg, "adminPassword"));
            Check(session.Role == "admin");
        });
    }

    // Record accessible control names and availability, never input values or credentials.
    static void RecordControls(Window window,string folder,string snapshot)
    {
        var entries=new List<object>();
        foreach(var control in Descendants(window).OfType<Control>())
        {
            if(!control.IsVisible || control is not (Button or CheckBox or ComboBox or TextBox or PasswordBox or DatePicker))continue;
            var label=AutomationProperties.GetName(control);
            var source="automation";
            if(string.IsNullOrWhiteSpace(label))
            {
                label=(control as ContentControl)?.Content as string;
                source="content";
            }
            if(string.IsNullOrWhiteSpace(label))
            {
                label=control.ToolTip as string;
                source="tooltip";
            }
            if(string.IsNullOrWhiteSpace(label) && control is Button button)
            {
                label=Descendants(button).OfType<TextBlock>().Select(t=>t.Text).FirstOrDefault(t=>!string.IsNullOrWhiteSpace(t));
                source="visual";
            }
            if(string.IsNullOrWhiteSpace(label)){label="";source="unnamed";}
            entries.Add(new { type=control.GetType().Name,label,source,enabled=control.IsEnabled,
                readOnly=control is TextBox tb && tb.IsReadOnly, options=control is ComboBox cb ? (int?)cb.Items.Count : null });
        }
        var directory=Path.Combine(folder,"controls");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory,snapshot+".json"),JsonSerializer.Serialize(entries));
    }

    internal static void CaptureDpis(Window window, string captureDir, string baseName, params int[] dpis)
    {
        window.UpdateLayout();
        if(baseName.StartsWith("screen-") || baseName.StartsWith("preview-"))
            RecordControls(window,captureDir,baseName);
        var w = Math.Max(1.0, window.ActualWidth);
        var h = Math.Max(1.0, window.ActualHeight);
        foreach (var dpi in dpis)
        {
            var scale = dpi / 96.0;
            var pw = Math.Max(1, (int)Math.Round(w * scale));
            var ph = Math.Max(1, (int)Math.Round(h * scale));
            var bmp = new RenderTargetBitmap(pw, ph, dpi, dpi, PixelFormats.Pbgra32);
            bmp.Render(window);
            var file = Path.Combine(captureDir, $"{baseName}-{dpi}.png");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(file);
            enc.Save(fs);
        }
    }

    static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var c = VisualTreeHelper.GetChild(node, i);
            yield return c;
            foreach (var d in Descendants(c)) yield return d;
        }
    }

    static async Task WaitForWorkspace(Window window)
    {
        // Wait for normal activation and session validation before interacting with protected controls.
        await WaitFor(()=>!Descendants(window).OfType<Button>().Any(b=>b.IsVisible && b.Content as string=="إعادة التحقق من الجلسة"));
    }

    static async Task UiLogin(Window window, string loginField, string loginName, string password, Func<bool> done)
    {
        var nodes = Descendants(window).ToArray();
        var login = nodes.OfType<TextBox>().Single(t => t.IsVisible && AutomationProperties.GetName(t) == loginField);
        var pw = nodes.OfType<PasswordBox>().Single(p => p.IsVisible);
        var btn = nodes.OfType<Button>().Single(b => b.IsVisible && ((b.Content as string) == "دخول" || AutomationProperties.GetName(b) == "دخول"));
        login.Text = loginName;
        pw.Password = password;
        btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!done() || !btn.IsEnabled) await Task.Delay(50, cts.Token);
    }

    static string Sha256Hex(byte[] data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    static T Named<T>(Window window, string label) where T : FrameworkElement =>
        Descendants(window).OfType<T>().Single(control => control.IsVisible &&
            AutomationProperties.GetName(control) == label);

    static void Click(Window window, string label)
    {
        var button = Descendants(window).OfType<Button>().Single(b => b.IsVisible &&
            ((b.Content as string) == label || AutomationProperties.GetName(b) == label));
        Check(button.IsEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    internal static async Task RunPostingUi()
    {
        var cfg=Config();
        var apiUri=new Uri(S(cfg,"apiUrl"));
        Check(apiUri.IsLoopback && cfg.ContainsKey("runtimeDirectory") &&
            Path.GetFileName(Path.GetDirectoryName(S(cfg,"statePath")))!.StartsWith("maqtoop-local-demo-verify-"));
        using var probe=new AdminInterfaceProbe(apiUri,true);
        var window=probe.Window;
        window.Show();
        window.UpdateLayout();
        await UiLogin(window,"حساب الموظف",S(cfg,"adminLogin"),S(cfg,"adminPassword"),()=>probe.ScreenId=="A02");
        async Task<string> Post(string id,string form,params (string label,string value)[] fields)
        {
            var receipt="";
            await Test("ui-post-"+id,"http",async ()=>{
                Step=id+"-entry";
                probe.Navigate(id);
                await window.Dispatcher.InvokeAsync(window.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
                Click(window,"استرجاع المسودة");
                await WaitFor(()=>Descendants(window).OfType<TextBlock>().Any(t=>t.Text.StartsWith("تم استرجاع") || t.Text.StartsWith("استُرجعت")));
                if(id is "A23" or "A70")
                {
                    Step=id+"-account-selection";
                    Click(window,"اختيار الحسابات والأرصدة");
                    var first=id=="A23" ? "من حساب UIBANK" : "الحساب المدين UIBANK";
                    await WaitFor(()=>Descendants(window).OfType<Button>().Any(b=>b.IsEnabled && AutomationProperties.GetName(b)==first));
                    Click(window,first);
                    Click(window,id=="A23" ? "إلى حساب CASH" : "الحساب الدائن EQ");
                    Check(Named<ComboBox>(window,"العملة").SelectedValue?.ToString()=="YER");
                }
                if(id is "A54" or "A55")
                {
                    Step=id+"-stock-selection";
                    Click(window,"اختيار دفعة من المخزون");
                    Button? lotButton=null;
                    await WaitFor(()=>(lotButton=Descendants(window).OfType<Button>().FirstOrDefault(b=>
                        b.IsEnabled && (AutomationProperties.GetName(b).Contains("UI-SKU") && AutomationProperties.GetName(b).Contains("U1"))))!=null);
                    lotButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(Named<TextBlock>(window,"الدفعة المختارة").Text.Contains("U1"));
                }
                foreach(var (label,value) in fields)
                {
                    if(label is "نوع السند" or "عملة المصدر" or "عملة الهدف" or "العملة")
                        Named<ComboBox>(window,label).SelectedValue=value;
                    else Named<TextBox>(window,label).Text=value;
                }
                if(id=="A54")
                {
                    var actual=Named<TextBox>(window,"الكمية الفعلية");
                    actual.Text="٥";
                    Click(window,"معاينة");
                    Check(Descendants(window).OfType<TextBlock>().Any(x=>x.Text=="فرق الجرد: -2"));
                    actual.Text="6";
                }
                Step=id+"-save";
                Click(window,"حفظ مسودة");
                await WaitFor(()=>Descendants(window).OfType<TextBlock>().Any(t=>t.Text.StartsWith("حُفظت المسودة الخاصة")));
                Step=id+"-preview";
                Click(window,"معاينة");
                window.UpdateLayout();
                Step=id+"-commit";
                var start=window.Dispatcher.InvokeAsync(()=>Click(window,"تأكيد التنفيذ"));
                var dialog=await WaitForDialog(window,"تأكيد "+form);
                CaptureDpis(dialog,S(cfg,"captureDir"),"posting-"+id,96);
                Click(dialog,"تنفيذ");
                await start.Task;
                Step=id+"-receipt";
                TextBlock? result=null;
                await WaitFor(()=>(result=Descendants(window).OfType<TextBlock>().FirstOrDefault(t=>t.Text.StartsWith("تم تسجيل العملية رقم ")))!=null);
                receipt=result!.Text.Split(' ').Last();
                Check(long.TryParse(receipt,out _));
            });
            return receipt;
        }
        await Post("A69","حساب فرعي",("الحساب الأب","-"),("رمز الحساب","UIBANK"),("اسم الحساب","حساب المراجعة"),("النوع","أصل"),("العملة","YER"));
        await Post("A70","قيد محاسبي",("مدين","200"),("دائن","200"),("العملة","YER"),("البيان","رصيد افتتاحي"));
        await Post("A23","تفاصيل السند",("نوع السند","تحويل"),("المبلغ","100"),("العملة","YER"),("المرجع","UI-TX"),("البيان","تحويل محلي"));
        await Post("A61","بطاقة المورد",("اسم المورد","مورد الواجهة"),("الهاتف","777123456"),("العنوان","صنعاء"),("العملة","YER"),("مرجع الاتفاق","UI-SUP"));
        await Post("A75","فاتورة شراء",("المورد","UI-SUP"),("رقم الفاتورة","UI-1"),("المخزن","U1"),("الصنف","UI-SKU"),("الكمية","10"),("تكلفة الوحدة","10"),("المدفوع","50"),("العملة","YER"));
        await Post("A55","تحويل مخزني",("مخزن الوجهة","U2"),("الكمية المرسلة","3"),("الكمية المستلمة","3"),("سبب الفرق","مطابق"));
        await Post("A54","إعادة عد بند",("الكمية الفعلية","6"),("سبب الفرق","تلف"),("المسؤول","مراجع"));
        await Post("A10","إضافة قسم",("اسم القسم","شواحن"),("القسم الأب","-"),("ترتيب العرض","2"),("خصائص الصنف","القدرة"),("وحدة القياس","قطعة"));
        await Post("A24","مراجعة سعر الصرف",("عملة المصدر","SAR"),("عملة الهدف","YER"),("سعر الصرف","140"),("تاريخ السريان","2026-02-01"),("المصدر","اختبار"));
        await Post("A78","ملف الموظف",("اسم الموظف","موظف الواجهة"),("الوظيفة","محاسب"),("الفرع","الرئيسي"),("أساس الأجر","شهري"),("الأجر","700"),("تاريخ السريان","2026-01-01"));
        await Post("A79","طلب إجازة",("اسم الموظف","موظف الواجهة"),("نوع الإجازة","سنوية"),("تاريخ البداية","2026-07-01"),("تاريخ النهاية","2026-07-03"),("السبب","اختبار"));
    }

    internal static async Task RunHostCycle()
    {
        var cfg=Config();
        var home=Environment.GetEnvironmentVariable("MAQTOOP_LOCAL_DEMO_HOME")??throw new InvalidOperationException();
        var sandbox=Path.GetDirectoryName(S(cfg,"statePath"))!;
        Check(cfg["installedSuite"]?.GetValue<bool>()==true &&
            Path.GetFileName(sandbox).StartsWith("maqtoop-local-demo-verify-") &&
            new[]{"restored","data"}.Any(n=>Path.GetFullPath(home)==Path.Combine(sandbox,n)));
        var host=new Maqtoop.LocalHost.LocalHostCoordinator(Path.GetFullPath(Path.Combine(S(cfg,"runtimeDirectory"),"..","..","Host")));
        var initial=await host.ProbeAsync();
        Check(initial.State==Maqtoop.LocalHost.HostState.Stopped && initial.CanStart);
        await Test("installed-host-missing-runtime","http",async ()=>{
            var missing=new Maqtoop.LocalHost.LocalHostCoordinator(Path.Combine(sandbox,"empty-suite","Host"));
            var status=await missing.ProbeAsync();
            Check(status.State==Maqtoop.LocalHost.HostState.MissingRuntime && !status.CanOpenAdmin && !status.CanOpenMerchant);
        });
        await Test("installed-host-port-conflict","http",async ()=>{
            using var busy=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,host.ApiPort);
            busy.Start();
            var status=await host.ProbeAsync();
            Check(status.State==Maqtoop.LocalHost.HostState.PortOccupied && !status.CanStart && !status.CanOpenMerchant);
        });
        async Task VerifyData()
        {
            using var api=new CatalogApi(new Uri(S(cfg,"apiUrl")));
            var user=await api.LoginAsync(S(cfg,"merchantLogin"),S(cfg,"merchantPassword"));
            try
            {
                var branches=await api.GetMerchantBranchesAsync(user.Token);
                Check(branches.Items.Count==2);
                var units=new List<int>();
                foreach(var branch in branches.Items)
                {
                    var data=await api.GetJsonAsync(user.Token,["v1","merchant","inventory",branch.Id]);
                    units.Add(data["lots"]!.AsArray().Single(x=>x!["invoice"]!.ToString()=="QA-LOT-01")!["quantity"]!.GetValue<int>());
                }
                Check(units.Order().SequenceEqual(new[]{2,5}));
            }
            finally {await api.LogoutAsync(user.Token);}
        }
        try
        {
            await Test("installed-host-start","http",async ()=>{
                var started=await host.StartAndWaitAsync();
                Step="start-"+started.State;
                Check(started.State==Maqtoop.LocalHost.HostState.Ready && started.CanOpenAdmin && started.CanOpenMerchant);
                Step="repeat-start";
                Check((await host.StartAndWaitAsync()).State==Maqtoop.LocalHost.HostState.Ready);
                await VerifyData();
            });
            if((await host.ProbeAsync()).State!=Maqtoop.LocalHost.HostState.Ready)return;
            await Test("installed-host-restart","http",async ()=>{
                var restarted=await host.RestartAsync();
                Step="restart-"+restarted.State;
                Check(restarted.State==Maqtoop.LocalHost.HostState.Ready);
                await VerifyData();
            });
        }
        finally
        {
            await Test("installed-host-safe-stop","http",async ()=>{
                var stopped=await host.StopAsync();
                Step="stop-"+stopped.State;
                Check(stopped.State==Maqtoop.LocalHost.HostState.Stopped && !stopped.CanOpenMerchant);
            });
        }
    }

    static async Task CheckInstalledLaunchers(JsonObject cfg)
    {
        if(cfg["installedSuite"]?.GetValue<bool>()!=true)return;
        Step="installed-host-ready";
        var suite=Path.GetFullPath(Path.Combine(S(cfg,"runtimeDirectory"),"..",".."));
        var host=new Maqtoop.LocalHost.LocalHostCoordinator(Path.Combine(suite,"Host"));
        Check((await host.ProbeAsync()).State==Maqtoop.LocalHost.HostState.Ready);
        var launched=new List<System.Diagnostics.Process>();
        try
        {
            foreach(var role in new[]{"Admin","Merchant"})
            {
                Step="installed-launch-"+role;
                var dir=Path.Combine(suite,role);
                var start=new System.Diagnostics.ProcessStartInfo(Path.Combine(dir,"Maqtoop."+role+".exe"))
                {WorkingDirectory=dir,UseShellExecute=false};
                start.ArgumentList.Add("--local-demo");
                var child=System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException();
                launched.Add(child);
                await WaitFor(()=>{
                    child.Refresh();
                    if(child.HasExited)throw new InvalidOperationException();
                    return child.MainWindowHandle!=IntPtr.Zero && child.MainWindowTitle.Contains("مقطوب") && child.Responding;
                });
            }
            Step="installed-both-open";
            await Task.Delay(900);
            var snapshot=await host.ProbeAsync();
            Check(snapshot.AdminWindowOpen && snapshot.MerchantWindowOpen && snapshot.State==Maqtoop.LocalHost.HostState.Ready);
        }
        finally
        {
            async Task CloseProbeAsync(System.Diagnostics.Process child)
            {
                using(child)
                {
                    for(var attempt=0;attempt<20;attempt++)
                    {
                        child.Refresh();
                        if(child.HasExited)return;
                        if(child.MainWindowHandle!=IntPtr.Zero && child.MainWindowTitle.Contains("مقطوب"))
                            child.CloseMainWindow();
                        if(child.WaitForExit(150))return;
                        await Task.Delay(500);
                    }
                    throw new TimeoutException("Installed test application did not exit after closing its main window.");
                }
            }
            await Task.WhenAll(launched.Select(CloseProbeAsync));
        }
    }

    static async Task WaitFor(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!condition()) await Task.Delay(40, timeout.Token);
    }

    static async Task<Window> WaitForDialog(Window owner, string title)
    {
        Window? dialog = null;
        await WaitFor(() => (dialog = owner.OwnedWindows.OfType<Window>()
            .FirstOrDefault(w => w.IsVisible && w.Title == title)) != null);
        return dialog!;
    }

    static string Sample(string field)=>field switch {"عملة المصدر"=>"YER","نوع السند"=>"قبض",_=>"12"};
    static readonly Dictionary<string,string> DraftKeys = new()
    {
        ["A05"] = "اسم العميل",
        ["A07"] = "باركود الطرد",
        ["A10"] = "اسم القسم",
        ["A13"] = "اسم التاجر",
        ["A16"] = "مرجع الشحنة",
        ["A17"] = "المحافظة",
        ["A18"] = "رقم الطلب",
        ["A19"] = "رقم البلاغ",
        ["A23"] = "نوع السند",
        ["A24"] = "عملة المصدر",
        ["A25"] = "اسم الجهة",
        ["A26"] = "اسم الحملة",
        ["A27"] = "عنوان الرسالة",
        ["A30"] = "اسم الموظف",
        ["A32"] = "حجم النص",
        ["A33"] = "رقم الطلب",
        ["A35"] = "المرجع",
        ["A38"] = "اسم المجموعة",
        ["A45"] = "مرجع الجهة",
        ["A47"] = "القيمة",
        ["A49"] = "موضوع الاستعلام",
        ["A50"] = "مرجع النسخة",
        ["A51"] = "رقم الطلب",
        ["A52"] = "رقم الطلب",
        ["A54"] = "الكمية الفعلية",
        ["A55"] = "مخزن المصدر",
        ["A56"] = "رقم الطلب",
        ["A58"] = "نوع الجهاز",
        ["A59"] = "اسم الفرع",
        ["A61"] = "اسم المورد",
        ["A64"] = "اسم المطعم",
        ["A65"] = "رقم التذكرة",
        ["A66"] = "رقم القرار",
        ["A67"] = "مرجع السلة",
        ["A68"] = "رمز الكوبون",
        ["A69"] = "الحساب الأب",
        ["A70"] = "الحساب المدين",
        ["A71"] = "الفترة",
        ["A72"] = "صندوق المصدر",
        ["A73"] = "مرجع الحساب",
        ["A74"] = "اسم التاجر",
        ["A75"] = "المورد",
        ["A76"] = "رقم الطلب",
        ["A77"] = "نوع التقرير",
        ["A78"] = "اسم الموظف",
        ["A79"] = "اسم الموظف",
        ["A80"] = "اسم الموظف",
        ["A81"] = "اسم الموظف",
        ["A82"] = "الدور",
        ["A83"] = "الفرع",
        ["A84"] = "اسم المزود",
        ["A85"] = "مرجع البطاقة",
        ["A86"] = "مرجع النسخة",
    };

    static async Task MerchantAction(Window window, string button, string success)
    {
        Click(window, button);
        Window notice;
        try {notice=await WaitForDialog(window,success);}
        catch(TaskCanceledException)
        {
            var unexpected=window.OwnedWindows.OfType<Window>().FirstOrDefault(w=>w.IsVisible);
            Step+=unexpected is null?"-no-notice":"-unexpected-notice";
            CaptureDpis(unexpected??window,S(Config(),"captureDir"),"merchant-notice-timeout",96);
            throw;
        }
        Click(notice, "حسنًا");
        await WaitFor(() => !notice.IsVisible);
    }

    static async Task ReviewAction(Window owner, string button, string confirmation, string status, Action<Window> fill)
    {
        owner.UpdateLayout();
        var open = owner.Dispatcher.InvokeAsync(() => Click(owner, button=="إرسال الطلب"?"طلب تعديل":"اعتماد ونشر"));
        Window? review = null;
        Window? prompt = null;
        try
        {
            review = await WaitForDialog(owner, button=="إرسال الطلب"?"طلب تعديل المنتج":"مراجعة الصنف وخيارات الضمان والالتزام");
            fill(review);
            var request = review.Dispatcher.InvokeAsync(() => Click(review, button));
            try { prompt = await WaitForDialog(review, confirmation); }
            catch {
                if(request.Task.IsFaulted) await request.Task;
                var validation=Descendants(review).OfType<TextBlock>().LastOrDefault(t=>string.Equals(t.Foreground?.ToString(),"#FFAB142A",StringComparison.OrdinalIgnoreCase));
                if(validation!=null && (validation.Text.StartsWith("أدخل") || validation.Text.StartsWith("تأكد") || validation.Text.StartsWith("اعتمد")))
                    Step+=" "+validation.Text;
                throw;
            }
            if(confirmation=="المراجعة النهائية قبل التفعيل")
            {
                var text=string.Join(" ",Descendants(prompt).OfType<TextBlock>().Select(t=>t.Text));
                Check(text.Contains("59500.50") && text.Contains("الصور المرفقة 2") && text.Contains("الخيار"));
                CaptureDpis(prompt,S(Config(),"captureDir"),"case-A09-03",96);
            }
            Click(prompt, "تأكيد");
            await request.Task;
            await WaitFor(() => Descendants(review).OfType<TextBlock>().Any(t => t.Text == status));
        }
        finally
        {
            if (prompt?.IsVisible == true) prompt.Close();
            if (review?.IsVisible == true) review.Close();
            await open.Task;
        }
    }

    static void AssertReviewPrices(Window window, string customerPrice)
    {
        Check(Named<TextBlock>(window, "سعر التاجر").Text == "54000.25 ر.ي");
        Check(Named<TextBlock>(window, "سعر العرض للعميل").Text == customerPrice);
    }

    internal static async Task RunPhase1()
    {
        var cfg = Config();
        var apiUri = new Uri(S(cfg, "apiUrl"));
        var captureDir = S(cfg, "captureDir");
        Directory.CreateDirectory(captureDir);

        using var api = new CatalogApi(apiUri);
        using var adminProbe = new AdminInterfaceProbe(apiUri, cfg.ContainsKey("runtimeDirectory"));
        adminProbe.Window.ShowActivated = false;
        adminProbe.Window.Show();
        adminProbe.Window.UpdateLayout();

        await Test("handover-empty-admin-login-and-zero-leaks", "http", async () =>
        {
            Check(adminProbe.ScreenId == "A01");
            var loginTexts = Descendants(adminProbe.Window).OfType<TextBlock>().Select(t => t.Text).ToArray();
            Check(!loginTexts.Any(t => t.Contains("operations@maqtoob")));
            CaptureDpis(adminProbe.Window, captureDir, "admin-a01-login", 96, 120, 144);

            await UiLogin(adminProbe.Window, "حساب الموظف", S(cfg, "adminLogin"), S(cfg, "adminPassword"), () => adminProbe.ScreenId == "A02");
            adminProbe.Window.UpdateLayout();
            var dashTexts = Descendants(adminProbe.Window).OfType<TextBlock>().Select(t => t.Text).ToArray();
            Check(!dashTexts.Any(t => t.Contains("هشام") || t.Contains("PAY-8407") || t.Contains("مصباح محمول")));
            Check(dashTexts.Count(t => t == "0") >= 4);
            CaptureDpis(adminProbe.Window, captureDir, "admin-a02-empty", 96, 120, 144);

            adminProbe.Navigate("A15");
            adminProbe.Window.UpdateLayout();
            Check(adminProbe.TableRows == 0);
            var emptyBanner = Descendants(adminProbe.Window).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains("لا توجد بيانات مسجلة بعد"));
            Check(emptyBanner);
            CaptureDpis(adminProbe.Window, captureDir, "admin-a15-empty", 96);
            foreach (var (id, sample) in new[] { ("A05", "حساب موثق"), ("A23", "WD-120"), ("A35", "حساب التاجر المؤكد") })
            {
                adminProbe.Navigate(id);
                adminProbe.Window.UpdateLayout();
                Check(adminProbe.TableRows == 0);
                Check(!Descendants(adminProbe.Window).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains(sample)));
                Check(!Descendants(adminProbe.Window).OfType<TextBox>().Any(t => t.IsVisible && t.Text.Contains(sample)));
                CaptureDpis(adminProbe.Window, captureDir, $"admin-{id.ToLowerInvariant()}-empty", 96);
            }
        });

        string merchantId = "", branchId = "", merchantLogin = S(cfg, "merchantLogin"), merchantPass = S(cfg, "merchantPassword");
        string otherLogin = S(cfg, "otherLogin"), otherPass = S(cfg, "otherPassword");
        string secondAsset="", secondSha="", draftId = "", assetId = "", imgSha = "", skuId = "", offerId = "";

        await Test("handover-admin-creates-merchant-branch-account", "http", async () =>
        {
            var token = adminProbe.Token ?? throw new InvalidOperationException();
            Step="A11-open-setup";
            adminProbe.Navigate("A11");
            adminProbe.Window.UpdateLayout();
            var openSetup=adminProbe.Window.Dispatcher.InvokeAsync(()=>Click(adminProbe.Window,"إضافة تاجر وتفويض فرع"));
            var setup=await WaitForDialog(adminProbe.Window,"فتح حساب وفرع وتفويض صلاحية");
            try
            {
                bool Message(string prefix)=>Descendants(setup).OfType<TextBlock>().Any(t=>t.Text.StartsWith(prefix));
                Step="A11-create-merchant";
                Named<TextBox>(setup,"اسم المنشأة").Text="شركة المراجعة الحديثة";
                Named<TextBox>(setup,"هاتف المنشأة").Text="123";
                Click(setup,"إنشاء التاجر");
                await WaitFor(()=>Message("أدخل هاتفًا"));
                Named<TextBox>(setup,"هاتف المنشأة").Text="٧٧٧ ١٢٣ ٤٥٦";
                Named<TextBox>(setup,"مدينة المنشأة").Text="تعز";
                Named<ComboBox>(setup,"حالة الاتفاقية").SelectedIndex=1;
                Check(!Message("أدخل هاتفًا"));
                CaptureDpis(setup,captureDir,"case-A11-02",96);
                Click(setup,"إنشاء التاجر");
                try { await WaitFor(()=>Message("تم حفظ التاجر")); }
                catch { if (setup.IsVisible) CaptureDpis(setup,captureDir,"merchant-setup-error",96); throw; }
                merchantId=((OptionItem)Named<ComboBox>(setup,"التاجر المسجل").SelectedItem).Id;
                Step="A11-no-branch-no-grant";
                Click(setup,"إنشاء الحساب وتفويض الفرع");
                Check(Message("اختر التاجر والفرع"));
                Step="A11-create-branch";
                Named<TextBox>(setup,"اسم الفرع").Text="فرع حدة الرئيسي";
                Check(Named<TextBox>(setup,"مدينة الفرع").Text=="تعز");
                Named<TextBox>(setup,"مدينة الفرع").Text="صنعاء";
                Click(setup,"إنشاء الفرع");
                await WaitFor(()=>Message("تم حفظ الفرع"));
                var selected=(OptionItem)Named<ComboBox>(setup,"الفرع المخول").SelectedItem;
                Check(selected.Label=="فرع حدة الرئيسي");
                branchId=selected.Id;
                Step="A11-create-and-check-merchant-access";
                Named<TextBox>(setup,"الاسم الكامل").Text="أحمد المورد";
                Named<TextBox>(setup,"اسم دخول الحساب").Text=merchantLogin;
                Named<PasswordBox>(setup,"كلمة مرور الحساب").Password=merchantPass;
                Click(setup,"إنشاء الحساب وتفويض الفرع");
                await WaitFor(()=>Message("تم تفويض "+merchantLogin));
                CaptureDpis(setup,captureDir,"admin-merchant-access-confirmed",96);
            }
            finally {setup.Close();}
            await openSetup.Task;
            Step="A11-contact-and-filter";
            await adminProbe.RefreshAsync();
            adminProbe.Navigate("A11");
            adminProbe.Window.UpdateLayout();
            CaptureDpis(adminProbe.Window,captureDir,"case-A11-01",96);
            Click(adminProbe.Window,"قيد المراجعة");
            adminProbe.Window.UpdateLayout();
            var contacts=Descendants(adminProbe.Window).OfType<TextBlock>().Where(x=>x.IsVisible).Select(x=>x.Text).ToArray();
            Check(contacts.Contains("777123456") && contacts.Contains("تعز"));
            CaptureDpis(adminProbe.Window,captureDir,"case-A11-03",96);
            Click(adminProbe.Window,"الكل");

            var om = await api.SendJsonAsync(token, CatalogIntents.CreateMerchant("متجر معزول آخر"));
            var omId = om["merchantId"]!.GetValue<string>();
            var obr = await api.SendJsonAsync(token, CatalogIntents.CreateBranch(omId, "فرع معزول"));
            var oid = await api.SendJsonAsync(token, CatalogIntents.CreateIdentity("merchant", "مورد آخر", omId));
            var oacc = await api.SendJsonAsync(token, CatalogIntents.CreateAccount(oid["identityId"]!.GetValue<string>(), otherLogin, otherPass));
            await api.SendJsonAsync(token, CatalogIntents.GrantBranch(oacc["id"]!.GetValue<string>(), obr["branchId"]!.GetValue<string>(), 0, "تفويض معزول"));

            await adminProbe.RefreshAsync();
            adminProbe.Navigate("A11");
            adminProbe.Window.UpdateLayout();
            Step=$"check-merchants-{adminProbe.ScreenId}-{adminProbe.TableRows}";
            Check(adminProbe.TableRows == 2);
            CaptureDpis(adminProbe.Window, captureDir, "admin-a11-merchants", 96);
            adminProbe.Navigate("A46");
            adminProbe.Window.UpdateLayout();
            Check(adminProbe.TableRows >= 3);
        });

        using var merchantProbe = new MerchantInterfaceProbe(apiUri, cfg.ContainsKey("runtimeDirectory"));
        merchantProbe.Window.ShowActivated = false;
        merchantProbe.Window.Show();
        merchantProbe.Window.UpdateLayout();

        await Test("handover-merchant-creates-draft-and-image", "http", async () =>
        {
            Check(merchantProbe.ScreenId == "M16");
            CaptureDpis(merchantProbe.Window, captureDir, "merchant-m16-login", 96, 120, 144);
            await UiLogin(merchantProbe.Window, "اسم الحساب", merchantLogin, merchantPass,
                () => !Descendants(merchantProbe.Window).OfType<PasswordBox>().Any(p => p.IsVisible));
            Step = "wait-for-merchant-branches";
            await WaitFor(() => merchantProbe.BranchCount == 1);
            merchantProbe.Window.UpdateLayout();
            Check(merchantProbe.BranchCount == 1);
            CaptureDpis(merchantProbe.Window, captureDir, "merchant-m16-dashboard", 96);

            merchantProbe.Navigate("M20");
            merchantProbe.Window.UpdateLayout();
            var emptyPage = Descendants(merchantProbe.Window).OfType<TextBlock>()
                .SingleOrDefault(t => t.IsVisible && AutomationProperties.GetName(t) == "عدد نتائج القائمة");
            Step = $"empty-merchant-table-count-{merchantProbe.ScreenId}-rows{merchantProbe.TableRows}-label-{emptyPage?.Text}";
            Check(merchantProbe.TableRows == 0);
            Check(emptyPage?.Text == "0 سجل");
            merchantProbe.Navigate("M19");
            merchantProbe.Window.UpdateLayout();
            Check(!Descendants(merchantProbe.Window).OfType<TextBlock>().Any(t => t.IsVisible &&
                (t.Text.Contains("بن يمني محمّص") || t.Text.Contains("B-10"))));
            Check(!Descendants(merchantProbe.Window).OfType<TextBox>().Any(t => t.IsVisible && t.Text.Contains("B-10")));
            CaptureDpis(merchantProbe.Window, captureDir, "merchant-m19-empty", 96);
            Step = "empty-merchant-editor";
            merchantProbe.Navigate("M37");
            merchantProbe.Window.UpdateLayout();
            var m37Boxes = Descendants(merchantProbe.Window).OfType<TextBox>().Select(t => t.Text).ToArray();
            Check(!m37Boxes.Any(t => t.Contains("حقيبة") || t.Contains("مصباح")));

            var pngBytes = await File.ReadAllBytesAsync(S(cfg, "pngPath"));
            imgSha = Sha256Hex(pngBytes);
            var editor=merchantProbe.Window;
            Step="M20-new-product";
            merchantProbe.Navigate("M20");
            editor.UpdateLayout();
            Click(editor,"منتج جديد");
            await WaitFor(()=>merchantProbe.ScreenId=="M37");
            editor.UpdateLayout();
            Step="M37-edit-specs";
            var openSpecs=editor.Dispatcher.InvokeAsync(()=>Click(editor,"حفظ مسودة"));
            var specs=await WaitForDialog(editor,"بيانات الجوال وخيارات الضمان");
            try
            {
                void Set(string name,string value)=>Named<TextBox>(specs,name).Text=value;
                Set("عنوان المنتج المقترح","Samsung Galaxy A55 Handover");
                Named<ComboBox>(specs,"الماركة").Text="Samsung";
                Set("الموديل","Galaxy A55");
                Set("السعة (GB)","256");
                Named<ComboBox>(specs,"اللون").Text="أسود";
                Set("سعر التوريد المقترح (YER)","54000.25");
                Set("الكمية المقترحة","5");
                Set("الوصف","جهاز جديد بضمان موثق للتجربة الفعليّة");
                Set("ملاحظة الضمان النصية (اختياري)","ضمان الوكيل والمورد");
                Set("مدة الضمان (عدد صحيح 1..9999)","6");
                Set("اسم الضامن الفعلي (خاص بالمراجعة)","شركة المراجعة الحديثة");
                Set("ما يشمله الضمان","عيوب التصنيع والشاشة");
                Set("الاستثناءات (أو تصريح بعدم وجود استثناءات)","الكسر والسوائل");
                Set("إجراءات المطالبة والأدلة عبر مقطوب","تقديم طلب عبر تطبيق مقطوب");
                Set("متى تبدأ مدة الضمان","من تاريخ التسليم للعميل");
                Set("شروط الجهاز البديل","استبدال أو إصلاح خلال 48 ساعة");
                Click(specs,"اعتماد الحقول في المسودة");
                await WaitFor(()=>!specs.IsVisible);
            }
            finally {if(specs.IsVisible)specs.Close();}
            await openSpecs.Task;
            editor.UpdateLayout();
            Step="M37-attach-PNG";
            var firstPath=S(cfg,"pngPath");
            var secondPath=firstPath+" صورة ثانية.jpg";
            async Task Attach(string button,string file,int count)
            {
                var pick=Task.Run(()=>ChooseImage(file));
                var upload=editor.Dispatcher.InvokeAsync(()=>Click(editor,button));
                await pick;
                Window uploaded;
                try { uploaded=await WaitForDialog(editor,"تم رفع الصورة"); }
                catch
                {
                    var error=editor.OwnedWindows.OfType<Window>().FirstOrDefault(w=>w.IsVisible);
                    CaptureDpis(error??editor,captureDir,"picker-failure",96);
                    throw;
                }
                uploaded.Close();
                await WaitFor(()=>!uploaded.IsVisible);
                await upload.Task;
                await WaitFor(()=>Named<Button>(editor,"حفظ مسودة").IsEnabled);
                editor.UpdateLayout();
                Check(merchantProbe.ImageCount==count);
                VerifyPreview(editor,file);
            }
            await Attach("أرفق صورة المنتج",firstPath,1);
            Step="M37-cancel-picker";
            var cancelPick=Task.Run(()=>ChooseImage(null));
            Click(editor,"إضافة صورة");
            await cancelPick;
            await WaitFor(()=>editor.IsEnabled && Named<Button>(editor,"إضافة صورة").IsEnabled);
            Check(merchantProbe.ImageCount==1);
            VerifyPreview(editor,firstPath);
            Step="M37-invalid-PNG";
            var invalid=firstPath+".invalid.png";
            await File.WriteAllTextAsync(invalid,"not a PNG");
            async Task RejectImage(string badFile)
            {
                var badPick=Task.Run(()=>ChooseImage(badFile));
                Click(editor,"إضافة صورة");
                await badPick;
                var warning=await WaitForDialog(editor,"صيغة غير مدعومة");
                warning.Close();
                await WaitFor(()=>!warning.IsVisible && Named<Button>(editor,"إضافة صورة").IsEnabled);
                Check(merchantProbe.ImageCount==1);
                VerifyPreview(editor,firstPath);
            }
            await RejectImage(invalid);
            Step="M37-empty-PNG";
            await File.WriteAllBytesAsync(invalid,Array.Empty<byte>());
            await RejectImage(invalid);
            Step="M37-oversize-PNG";
            using(var oversized=File.Create(invalid))
            {
                oversized.Write(pngBytes);
                oversized.SetLength(5*1024*1024+1);
            }
            await RejectImage(invalid);
            Step="M37-attach-JPEG";
            await Attach("إضافة صورة",secondPath,2);
            CaptureDpis(editor,captureDir,"merchant-two-images",96);
            Step="M37-gallery";
            async Task EditGallery(bool cancel)
            {
                var opening=editor.Dispatcher.InvokeAsync(()=>Click(editor,"إدارة الصور"));
                var gallery=await WaitForDialog(editor,"الصور والوصف");
                gallery.UpdateLayout();
                Click(gallery,"تعيين رئيسية");
                gallery.UpdateLayout();
                if(cancel)
                {
                    var remove=Descendants(gallery).OfType<Button>().First(b=>b.Content as string=="حذف الصورة");
                    remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    gallery.Close();
                }
                else Click(gallery,"اعتماد الصور والوصف");
                await opening.Task;
                editor.UpdateLayout();
                Check(merchantProbe.ImageCount==2);
            }
            await EditGallery(true);
            VerifyPreview(editor,secondPath);
            await EditGallery(false);
            VerifyPreview(editor,secondPath);
            await EditGallery(false);
            VerifyPreview(editor,firstPath);
            Step="M37-save-product";
            var saveProduct=editor.Dispatcher.InvokeAsync(()=>Click(editor,"حفظ مسودة"));
            var savedNotice=await WaitForDialog(editor,"تم الحفظ");
            savedNotice.Close();
            await WaitFor(()=>!savedNotice.IsVisible);
            await saveProduct.Task;
            var created=merchantProbe.EditingDraft ?? throw new InvalidOperationException();
            draftId=created.Id;
            secondAsset=created.Content["mediaAssetIds"]![1]!.ToString();
            secondSha=Sha256Hex(File.ReadAllBytes(secondPath));
            Check(secondAsset!=created.Content["mediaAssetIds"]![0]!.ToString() && secondSha!=imgSha);
            assetId=created.Content["mediaAssetIds"]![0]!.ToString();
            Step = "open-merchant-draft-and-image";
            await merchantProbe.RefreshAsync();
            await merchantProbe.OpenDraftAsync(draftId);
            merchantProbe.Window.UpdateLayout();
            Check(merchantProbe.EditingDraft?.Id == draftId && merchantProbe.ImageCount == 2);
            VerifyPreview(editor,firstPath);
            var m37Banner = Descendants(merchantProbe.Window).OfType<TextBlock>().Any(t => t.Text.Contains(draftId[..8]));
            Check(m37Banner);
            foreach (var label in new[] { "حفظ مسودة", "إرسال للمراجعة" })
            {
                var button = Named<Button>(merchantProbe.Window, label);
                var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), merchantProbe.Window);
                var hit = merchantProbe.Window.InputHitTest(center) as DependencyObject;
                while (hit != null && hit != button) hit = VisualTreeHelper.GetParent(hit);
                Check(hit == button);
            }
            CaptureDpis(merchantProbe.Window, captureDir, "merchant-m37-draft", 96, 120, 144);

            Step = "merchant-scroll-after-refresh";
            var prevState = merchantProbe.Window.WindowState;
            var prevHeight = merchantProbe.Window.Height;
            merchantProbe.Window.WindowState = WindowState.Normal;
            var prevH = merchantProbe.Window.MinHeight;
            merchantProbe.Window.MinHeight = 360;
            merchantProbe.Window.Height = 420;
            merchantProbe.Window.UpdateLayout();
            merchantProbe.SetScrollOffset(32);
            merchantProbe.Window.UpdateLayout();
            var beforeScroll = merchantProbe.ScrollOffset;
            merchantProbe.Navigate("M37");
            merchantProbe.Window.UpdateLayout();
            var afterScroll = merchantProbe.ScrollOffset;
            Step = $"merchant-scroll-after-refresh-{beforeScroll:F0}-{afterScroll:F0}";
            Check(beforeScroll > 10 && Math.Abs(afterScroll - beforeScroll) < 2);
            merchantProbe.Window.Height = prevHeight;
            merchantProbe.Window.MinHeight = prevH;
            merchantProbe.Window.WindowState = prevState;
            merchantProbe.Window.UpdateLayout();

            Step = "merchant-submit-button";
            await MerchantAction(merchantProbe.Window, "إرسال للمراجعة", "تم الإرسال");
            var submitted = await api.GetDraftAsync(merchantProbe.Token!, "merchant", draftId);
            Check(submitted.State == "pending_review");
            await merchantProbe.RefreshAsync();
            merchantProbe.Navigate("M20");
            merchantProbe.Window.UpdateLayout();
            Check(merchantProbe.TableRows == 1);
            Step = "merchant-table-columns-and-count";
            Check(Named<TextBlock>(merchantProbe.Window, "عدد نتائج القائمة").Text == "1–1 من 1 سجلًا");
            var merchantGrid = Descendants(merchantProbe.Window).OfType<DataGrid>().First();
            Check((string)merchantGrid.Columns[2].Header == "الكمية" &&
                (string)merchantGrid.Columns[3].Header == "سعر التوريد (ر.ي)" &&
                (string)merchantGrid.Columns[4].Header == "الحالة");
            CaptureDpis(merchantProbe.Window, captureDir, "merchant-m20-list", 96);
        });

        await Test("handover-admin-review-changes-and-merchant-resubmit", "http", async () =>
        {
            await adminProbe.RefreshAsync();
            adminProbe.Navigate("A08");
            adminProbe.Window.UpdateLayout();
            Check(adminProbe.TableRows == 1);
            Step="A08-filter-and-open";
            var catalog=adminProbe.Window;
            CaptureDpis(catalog,captureDir,"case-A08-01",96);
            var filter=Named<ComboBox>(catalog,"حالة مراجعة المنتج");
            filter.SelectedItem="بانتظار المراجعة";
            catalog.UpdateLayout();
            var grid=Named<DataGrid>(catalog,"منتجات الكتالوج");
            Check(grid.Items.Count==1 && filter.SelectedIndex==1);
            CaptureDpis(catalog,captureDir,"case-A08-02",96);
            grid.SelectedIndex=0;
            catalog.UpdateLayout();
            Check(Named<TextBlock>(catalog,"موجز المنتج المحدد").Text.Contains("Samsung Galaxy A55 Handover"));
            CaptureDpis(catalog,captureDir,"case-A08-03",96);
            await WaitForWorkspace(catalog);
            Click(catalog,"فتح ملف المنتج");
            try { await WaitFor(()=>adminProbe.ScreenId=="A09"); }
            catch
            {
                var failed=catalog.OwnedWindows.OfType<Window>().FirstOrDefault(w=>w.IsVisible)??catalog;
                CaptureDpis(failed,captureDir,"catalog-open-error",96);
                throw;
            }
            catalog.UpdateLayout();
            CaptureDpis(catalog,captureDir,"case-A09-01",96);
            adminProbe.Window.UpdateLayout();
            Check(adminProbe.ScreenId == "A09" && adminProbe.SelectedDraft?.Id == draftId && adminProbe.ImageCount == 2);
            var a09Texts = Descendants(adminProbe.Window).OfType<TextBlock>().Select(t => t.Text).ToArray();
            if(cfg.ContainsKey("runtimeDirectory"))
            {
                Step="A09-supplier-and-branch";
                Check(a09Texts.Contains("شركة المراجعة الحديثة") && a09Texts.Contains("فرع حدة الرئيسي"));
            }
            Check(!a09Texts.Any(t => t.Contains("مصباح محمول")));
            Check(a09Texts.Any(t => t.Contains("Samsung Galaxy A55 Handover")));
            Step = "review-price-before-approval";
            AssertReviewPrices(adminProbe.Window, "بانتظار الاعتماد");
            CaptureDpis(adminProbe.Window, captureDir, "admin-a09-review", 96, 120, 144);

            Step = "admin-request-changes-button";
            await ReviewAction(adminProbe.Window, "إرسال الطلب", "معاينة القرار", "تم حفظ قرار المراجعة.",
                review => {
                    Named<TextBox>(review, "سبب قرار المراجعة").Text = "يرجى تحديث الموديل وتوضيح بند الكسر";
                    Descendants(review).OfType<CheckBox>().Single(x=>x.Content as string=="الضمان").IsChecked=true;
                    CaptureDpis(review,captureDir,"case-A09-02",96);
                });
            var reqChanges = await api.GetDraftAsync(adminProbe.Token!, "admin", draftId);
            Check(reqChanges.State == "changes_requested" && reqChanges.Version == 3);

            await merchantProbe.OpenDraftAsync(draftId);
            merchantProbe.Window.UpdateLayout();
            Check(Descendants(merchantProbe.Window).OfType<TextBlock>().Any(t => t.Text.Contains("الضمان — يرجى تحديث الموديل وتوضيح بند الكسر")));

            var revised = (JsonObject)merchantProbe.EditingDraft!.Content.DeepClone();
            revised["suggestedTitle"] = "Samsung Galaxy A55 Rev2 Handover";
            Step = "admin-private-drafts";
            Check(DraftKeys.Count == 53);
            foreach (var (screen, field) in DraftKeys)
            {
                string[] path = ["v1","admin","drafts",screen];
                Step="save-admin-"+screen;
                var initial = await api.GetJsonAsync(adminProbe.Token!,path);
                Check(initial["revision"]!.GetValue<int>()==0);
                var intent = WriteIntent.New("POST",path,new() { ["revision"]=0, ["fields"]=new JsonObject { [field]="12" } });
                if(screen!="A54")
                {
                    await WaitForWorkspace(adminProbe.Window);
                    adminProbe.Navigate(screen);
                    await adminProbe.Window.Dispatcher.InvokeAsync(adminProbe.Window.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
                    if(Sample(field)=="12")Named<TextBox>(adminProbe.Window,field).Text="12";
                    else Named<ComboBox>(adminProbe.Window,field).SelectedIndex=0;
                    if(screen=="A10")
                    {
                        Step="save-on-leaving-category";
                        adminProbe.Navigate("A02");
                        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(12));
                        while((await api.GetJsonAsync(adminProbe.Token!,path))["revision"]!.GetValue<int>()==0)
                            await Task.Delay(100,deadline.Token);
                        await WaitForWorkspace(adminProbe.Window);
                    adminProbe.Navigate(screen);
                        adminProbe.Window.UpdateLayout();
                        Check(Named<TextBox>(adminProbe.Window,field).Text=="12");
                    }
                    else if(screen=="A24")
                    {
                        Step="auto-save-currency";
                        try
                        {
                            Check(Named<ComboBox>(adminProbe.Window,field).SelectedValue?.ToString()=="YER");
                            await WaitFor(()=>Descendants(adminProbe.Window).OfType<TextBlock>().Any(t=>t.Text.StartsWith("حُفظت المسودة الخاصة")));
                        }
                        catch { CaptureDpis(adminProbe.Window,captureDir,"autosave-failure",96);throw; }
                    }
                    else Click(adminProbe.Window,"حفظ مسودة");
                    await WaitFor(()=>Descendants(adminProbe.Window).OfType<Button>().Any(t=>AutomationProperties.GetName(t)=="حفظ مسودة" && t.IsEnabled));
                    var labels=Descendants(adminProbe.Window).OfType<TextBlock>().Select(t=>t.Text).ToList();
                    if(labels.Any(t=>t.StartsWith("توجد نسخة أحدث")))Step+="-conflict";
                    if(labels.Any(t=>t.StartsWith("تعذر تأكيد الحفظ")))Step+="-server";
                    if(screen!="A10")Check(labels.Any(t=>t.StartsWith("حُفظت المسودة الخاصة")));
                }
                var saved = screen=="A54" ? await api.SendJsonAsync(adminProbe.Token!,intent)
                    : await api.GetJsonAsync(adminProbe.Token!,path);
                Check(saved["revision"]!.GetValue<int>()==1 && saved["fields"]![field]!.ToString()==Sample(field));
                if (screen!="A54") continue;
                Step = "draft-replay-and-authorization";
                Check((await api.SendJsonAsync(adminProbe.Token!,intent))["revision"]!.GetValue<int>()==1);
                async Task ExpectStatus(Func<Task<JsonObject>> request,int status)
                {
                    try { await request(); }
                    catch (ApiException ex) when (ex.Status==status) { return; }
                    throw new InvalidOperationException("Unexpected draft acceptance");
                }
                await ExpectStatus(()=>api.GetJsonAsync(merchantProbe.Token!,path),403);
                await ExpectStatus(()=>api.SendJsonAsync(merchantProbe.Token!,intent),403);
                await ExpectStatus(()=>api.SendJsonAsync(adminProbe.Token!,WriteIntent.New("POST",path,new()
                    { ["revision"]=0, ["fields"]=new JsonObject { [field]="13" } })),409);
                await ExpectStatus(()=>api.SendJsonAsync(adminProbe.Token!,WriteIntent.New("POST",path,new()
                    { ["revision"]=1, ["fields"]=new JsonObject { ["role"]="admin" } })),400);
                Step = "admin-private-drafts";
            }
            Step = "merchant-save-edited-title-button";
            Named<TextBox>(merchantProbe.Window, "الاسم").Text = revised["suggestedTitle"]!.ToString();
            await MerchantAction(merchantProbe.Window, "حفظ مسودة", "تم الحفظ");
            var updated = await api.GetDraftAsync(merchantProbe.Token!, "merchant", draftId);
            Check(updated.Version == 4 && updated.Revision == 2);

            bool conflictHit = false;
            try { await api.SendDraftAsync(merchantProbe.Token!, CatalogIntents.UpdateDraft(draftId, 3, revised)); }
            catch (ApiException ex) when (ex.Status == 409) { conflictHit = true; }
            Check(conflictHit);

            var otherSession = await api.LoginAsync(otherLogin, otherPass);
            bool deniedHit = false;
            try { await api.GetDraftAsync(otherSession.Token, "merchant", draftId); }
            catch (ApiException ex) when (ex.Status is 403 or 404) { deniedHit = true; }
            Check(deniedHit);
            Step="private-media-other-merchant";
            foreach(var id in new[]{assetId,secondAsset})
            {
                bool denied=false;
                try { await api.GetImageAsync(otherSession.Token,"merchant",id); }
                catch(ApiException ex) when(ex.Status is 403 or 404) { denied=true; }
                Check(denied);
            }
            await api.LogoutAsync(otherSession.Token);

            await MerchantAction(merchantProbe.Window, "إرسال للمراجعة", "تم الإرسال");
            var resubmitted = await api.GetDraftAsync(merchantProbe.Token!, "merchant", draftId);
            Check(resubmitted.State == "pending_review" && resubmitted.Version == 5 && resubmitted.Revision == 2);
        });

        await Test("handover-admin-approve-warranty-commit-no-publish", "http", async () =>
        {
            await adminProbe.OpenDraftAsync(draftId);
            Step = "admin-approve-warranty-button";
            await ReviewAction(adminProbe.Window, "معاينة وتأكيد اعتماد خيار الضمان", "معاينة اعتماد خيار الضمان",
                "تم اعتماد الضمان. أكمل ربط الصنف وتأكيد التزام المورد لتفعيل العرض.", review =>
                {
                    Named<TextBox>(review, "سعر العميل المعتمد").Text = "59500.50";
                    Named<TextBox>(review, "مرجع الاتفاق الخاص").Text = "AGR-HANDOVER-2026";
                });
            var approved = await api.GetDraftAsync(adminProbe.Token!, "admin", draftId);
            Check(approved.Version == 6 && approved.WarrantyApprovals.Count == 1);

            string? deliveredId=null;
            Draft committed;
            if (cfg.ContainsKey("runtimeDirectory"))
            {
                Step="A09-link-and-commit-supplier";
                await adminProbe.OpenDraftAsync(draftId);
                await ReviewAction(adminProbe.Window,"ربط الصنف وتأكيد التزام المورد","معاينة توثيق التزام المورد",
                    "تم ربط الصنف وتوثيق التزام المورد بنجاح (النشر لا يزال ينتظر خطوة التفعيل).",review=>{
                        Named<TextBox>(review,"نسبة العمولة").Text="0.08";
                        Named<TextBox>(review,"عدد الطلبات المكتملة").Text="10";
                        Named<TextBox>(review,"نسبة الجاهزية").Text="98";
                        Named<TextBox>(review,"مسافة الطريق").Text="2";
                    });
                committed=await api.GetDraftAsync(adminProbe.Token!,"admin",draftId);
                skuId=committed.ProductSkuId ?? throw new InvalidOperationException();
                offerId=committed.WarrantyCommitments.Single().OfferId;
                Check(!committed.Published);
            }
            else
            {
                var skuRes = await api.SendJsonAsync(adminProbe.Token!, CatalogIntents.CreateSku("Samsung Galaxy A55 Rev2 Handover"));
                skuId = skuRes["skuId"]!.GetValue<string>();
                var linked = await api.SendDraftAsync(adminProbe.Token!, CatalogIntents.LinkProduct(draftId, 6, 2, skuId));
                var offRes = await api.SendJsonAsync(adminProbe.Token!, CatalogIntents.CreateOffer(branchId, skuId, 5, "54000.25", "0.08"));
                offerId = offRes["offerId"]!.GetValue<string>();
                var commitIntent = CatalogIntents.CommitWarranty(draftId, linked.Version, linked.Revision, 0, offerId, merchantId, "AGR-HANDOVER-2026");
                committed = await api.SendDraftAsync(adminProbe.Token!, commitIntent);
                var committedAgain = await api.SendDraftAsync(adminProbe.Token!, commitIntent);
                Check(committedAgain.Version == committed.Version && committed.WarrantyCommitments.Count == 1 && !committed.Published);
            }

            if (cfg.ContainsKey("runtimeDirectory"))
            {
                await adminProbe.OpenDraftAsync(draftId);
                await ReviewAction(adminProbe.Window, "تفعيل العرض للعميل (بيئة الديمو)", "المراجعة النهائية قبل التفعيل",
                    "تم تفعيل الصنف في كتالوج الديمو.", _ => { });
                committed = await api.GetDraftAsync(adminProbe.Token!, "admin", draftId);
                Check(committed.Published);

                var products = await api.GetJsonAsync(merchantProbe.Token!, ["v1", "merchant", "pos", "products"]);
                var product = products["items"]!.AsArray().Single()!;
                Check(product["submissionId"]!.ToString() == draftId && product["available"]!.GetValue<int>() == 5);
                var sale = WriteIntent.New("POST", ["v1", "merchant", "pos"], new()
                {
                    ["branchId"] = branchId, ["submissionId"] = draftId, ["optionIndex"] = 0, ["quantity"] = 1
                });
                var responses = await Task.WhenAll(api.SendJsonAsync(merchantProbe.Token!, sale), api.SendJsonAsync(merchantProbe.Token!, sale));
                Check(responses[0]["id"]!.ToString() == responses[1]["id"]!.ToString());
                Check(responses[0]["total"]!.ToString() == "59500.50");
                await merchantProbe.RefreshAsync();
                merchantProbe.Navigate("M17");
                merchantProbe.Window.UpdateLayout();
                Check(merchantProbe.TableRows == 1);
                // Exercise the merchant's actual WPF cash button and printable receipt.
                var openCash = merchantProbe.Window.Dispatcher.InvokeAsync(() => Click(merchantProbe.Window, "إتمام البيع النقدي"));
                var cashDialog = await WaitForDialog(merchantProbe.Window, "إتمام البيع النقدي");
                Step = "cash-sale-preview-and-confirm";
                var requestSale = cashDialog.Dispatcher.InvokeAsync(() => Click(cashDialog, "إتمام البيع النقدي"));
                var confirmSale = await WaitForDialog(cashDialog, "معاينة وتأكيد البيع النقدي");
                confirmSale.UpdateLayout();
                Check(Descendants(confirmSale).OfType<TextBlock>().Any(t => t.Text.Contains("الإجمالي")));
                CaptureDpis(confirmSale, captureDir, "merchant-cash-confirm", 96);
                Click(confirmSale, "تأكيد البيع");
                await requestSale.Task;
                Step = "cash-invoice-print-preview";
                var invoiceDialog = await WaitForDialog(merchantProbe.Window, "معاينة الطباعة");
                Check(Descendants(invoiceDialog).OfType<TextBlock>().Any(t => t.Text.Trim() == $"الإجمالي   {59500.50m:#,##0.##} ر.ي"));
                Check(Descendants(invoiceDialog).OfType<Button>().Any(b => AutomationProperties.GetName(b) == "طباعة الفاتورة" || b.Content as string == "طباعة الفاتورة"));
                CaptureDpis(invoiceDialog, captureDir, "merchant-cash-invoice", 96);
                invoiceDialog.Close();
                await openCash.Task;
                await adminProbe.RefreshAsync();
                adminProbe.Navigate("A02");
                adminProbe.Window.UpdateLayout();
                Check(Descendants(adminProbe.Window).OfType<TextBlock>().Any(t => t.Text == "فواتير الكاشير: 2"));
                var offers = await api.GetJsonAsync(adminProbe.Token!, ["v1", "admin", "catalog", "offers"]);
                var soldOffer = offers["items"]!.AsArray().Single(n => n!["offerId"]!.ToString() == offerId)!;
                Check(soldOffer["onHand"]!.GetValue<int>() == 3);
                async Task CreateTrialAccount(string screen,string button,string login,string name,string secret)
                {
                    Step=screen+"-create-trial-account";
                    await WaitForWorkspace(adminProbe.Window);
                    adminProbe.Navigate(screen);
                    adminProbe.Window.UpdateLayout();
                    var opening=adminProbe.Window.Dispatcher.InvokeAsync(()=>Click(adminProbe.Window,button));
                    Window form;
                    try { form=await WaitForDialog(adminProbe.Window,"فتح حساب وفرع وتفويض صلاحية"); }
                    catch
                    {
                        CaptureDpis(adminProbe.Window,captureDir,"account-open-failed-"+screen,96);
                        if(opening.Task.IsFaulted)await opening.Task;
                        throw;
                    }
                    try
                    {
                        Named<TextBox>(form,"الاسم الكامل").Text=name;
                        Named<TextBox>(form,"اسم دخول الحساب").Text=login;
                        Named<PasswordBox>(form,"كلمة مرور الحساب").Password=secret;
                        Click(form,"إنشاء الحساب");
                        await WaitFor(()=>Descendants(form).OfType<TextBlock>().Any(t=>t.Text.StartsWith("تم إنشاء حساب "+login)));
                    }
                    finally {form.Close();}
                    await opening.Task;
                }
                string buyerPass=Guid.NewGuid().ToString("N"), driverPass=Guid.NewGuid().ToString("N");
                await CreateTrialAccount("A14","إضافة حساب عميل / مستخدم","qa-buyer","عميل اختبار الدورة",buyerPass);
                await CreateTrialAccount("A62","إضافة حساب مندوب","qa-driver","مندوب اختبار الدورة",driverPass);
                Step="A03-open-order";
                adminProbe.Navigate("A03");
                adminProbe.Window.UpdateLayout();
                var openingOrders=adminProbe.Window.Dispatcher.InvokeAsync(()=>Click(adminProbe.Window,"إنشاء طلب تجريبي"));
                var ordersWindow=await WaitForDialog(adminProbe.Window,"الطلبات التجريبية");
                try
                {
                    async Task OrderAction(string label,string success)
                    {
                        Step="A03-"+label;
                        var button=Descendants(ordersWindow).OfType<Button>().Single(b=>b.Content as string==label);
                        Click(ordersWindow,label);
                        await WaitFor(()=>button.IsEnabled);
                        if(!Descendants(ordersWindow).OfType<TextBlock>().Any(t=>t.Text.Contains(success)))
                        {
                            CaptureDpis(ordersWindow,captureDir,"order-failure",96);
                            throw new InvalidOperationException();
                        }
                    }
                    Named<TextBox>(ordersWindow,"اسم حساب العميل").Text="qa-buyer";
                    Named<PasswordBox>(ordersWindow,"كلمة مرور العميل").Password=buyerPass;
                    await OrderAction("فتح كتالوج العميل","اختر الصنف والضمان");
                    var paymentMethods=Named<ComboBox>(ordersWindow,"طريقة الدفع");
                    Check(paymentMethods.Items.Count==1 && paymentMethods.SelectedIndex==0);
                    Named<TextBox>(ordersWindow,"عنوان التجربة في صنعاء").Text="صنعاء شارع حدة";
                    await OrderAction("احسب السعر واحجز القطعة","حُجزت القطعة");
                    await OrderAction("ابدأ الدفع أو أكّد الدفع عند الاستلام","محاولة الدفع جاهزة");
                    await OrderAction("تأكيد نجاح الدفع التجريبي","أُضيف الطلب");
                    var merchantOrders=await api.GetJsonAsync(merchantProbe.Token!,["v1","merchant","orders"]);
                    var orderId=deliveredId=merchantOrders["items"]!.AsArray().Single()!["orderId"]!.ToString();
                    async Task CheckMerchantOrder(string state)
                    {
                        Step="M43-"+state;
                        await merchantProbe.RefreshAsync();
                        merchantProbe.Navigate("M43");
                        merchantProbe.Window.UpdateLayout();
                        CaptureDpis(merchantProbe.Window,captureDir,"merchant-order-"+state,96);
                        Check(Descendants(merchantProbe.Window).OfType<ComboBox>().Any(c=>c.SelectedItem?.ToString()==orderId));
                        Check(Descendants(merchantProbe.Window).OfType<TextBlock>().Any(t=>t.Text.Contains(state)));
                    }
                    await CheckMerchantOrder("بانتظار الاستلام");
                    Step="M43-confirm-preparation";
                    var checks=Descendants(merchantProbe.Window).OfType<CheckBox>()
                        .Where(c=>c.Content is "مطابقة الصنف" or "مراجعة الرقم التسلسلي" or "تغليف الطرد").ToArray();
                    Check(checks.Length==3 && checks.All(c=>c.IsEnabled));
                    foreach(var check in checks)check.IsChecked=true;
                    var prepare=merchantProbe.Window.Dispatcher.InvokeAsync(()=>Click(merchantProbe.Window,"مراجعة التجهيز"));
                    var readiness=await WaitForDialog(merchantProbe.Window,"تأكيد الجاهزية");
                    try
                    {
                        Click(readiness,"تأكيد العملية");
                        await WaitFor(()=>!readiness.IsVisible);
                    }
                    finally { if(readiness.IsVisible)readiness.Close(); }
                    await prepare.Task;
                    await merchantProbe.RefreshAsync();
                    merchantProbe.Navigate("M43");
                    merchantProbe.Window.UpdateLayout();
                    Check(Descendants(merchantProbe.Window).OfType<TextBlock>().Any(t=>t.Text=="تم تسجيل الجاهزية"));
                    CaptureDpis(merchantProbe.Window,captureDir,"merchant-order-ready",96);
                    Step="A03-merchant-ready";
                    var readyOrders=await api.GetJsonAsync(adminProbe.Token!,["v1","admin","orders"]);
                    Check(readyOrders["items"]!.AsArray().Single(row=>row!["orderId"]!.ToString()==orderId)!["merchantReady"]!.GetValue<bool>());
                    await adminProbe.RefreshAsync();
                    adminProbe.Navigate("A03");
                    adminProbe.Window.UpdateLayout();
                    Check(Descendants(adminProbe.Window).OfType<TextBlock>().Any(t=>t.Text=="جاهز للاستلام"));
                    Named<TextBox>(ordersWindow,"اسم حساب المندوب").Text="qa-driver";
                    Named<PasswordBox>(ordersWindow,"كلمة مرور المندوب").Password=driverPass;
                    await OrderAction("أسند الطلب للمندوب","أُسند الطلب");
                    await OrderAction("استلم الطلب من التاجر","بطاقات الضمان");
                    await CheckMerchantOrder("مع المندوب");
                    await OrderAction("سلّم الطلب للعميل","بطاقات الضمان");
                    await CheckMerchantOrder("استلمه العميل");
                    Named<TextBox>(ordersWindow,"تسلسل القطعة أو IMEI").Text="QA-UNIT-01";
                    await OrderAction("سجّل تسلسل القطعة وافتح بطاقة الضمان","بطاقة الضمان سارية");
                    CaptureDpis(ordersWindow,captureDir,"order-warranty",96);
                    var completed=await api.GetJsonAsync(adminProbe.Token!,["v1","admin","orders"]);
                    Check(completed["items"]!.AsArray().Any(row=>row!["orderId"]!.ToString()==orderId && row["delivered"]!.GetValue<bool>()));
                }
                finally {ordersWindow.Close();}
                await openingOrders.Task;

            }

            await adminProbe.OpenDraftAsync(draftId);
            adminProbe.Navigate("A08");
            adminProbe.Window.UpdateLayout();
            var savedFilter=Named<ComboBox>(adminProbe.Window,"حالة مراجعة المنتج");
            Check(savedFilter.SelectedIndex==1);
            savedFilter.SelectedIndex=0;
            adminProbe.Window.UpdateLayout();
            Check(Named<TextBlock>(adminProbe.Window, "عدد نتائج القائمة").Text == "1–1 من 1 سجلًا");
            var adminGrid = Descendants(adminProbe.Window).OfType<DataGrid>().First();
            Check((string)adminGrid.Columns[1].Header == "التاجر" && (string)adminGrid.Columns[2].Header == "سعر التوريد (ر.ي)");
            CaptureDpis(adminProbe.Window, captureDir, "admin-a08-committed", 96);
            adminProbe.Navigate("A09");
            adminProbe.Window.UpdateLayout();
            AssertReviewPrices(adminProbe.Window, "59500.50 ر.ي");
            CaptureDpis(adminProbe.Window, captureDir, "admin-a09-committed", 96);

            var state = new JsonObject
            {
                ["draftId"] = draftId,
                ["assetId"] = assetId,
                ["imageSha256"] = imgSha,
                ["secondAsset"] = secondAsset,
                ["secondSha"] = secondSha,
                ["deliveredOrderId"] = deliveredId,
                ["expectedVersion"] = committed.Version,
                ["expectedRevision"] = committed.Revision,
                ["expectedTitle"] = committed.Title,
                ["skuId"] = skuId,
                ["offerId"] = offerId
            };
            await File.WriteAllTextAsync(S(cfg, "statePath"), state.ToJsonString());
        });
    }

    internal static async Task RunPhase2()
    {
        var cfg = Config();
        var apiUri = new Uri(S(cfg, "apiUrl"));
        var captureDir = S(cfg, "captureDir");
        var state = JsonNode.Parse(await File.ReadAllTextAsync(S(cfg, "statePath")))!.AsObject();
        var draftId = S(state, "draftId");
        var assetId = S(state, "assetId");
        var expectedSha = S(state, "imageSha256");
        var expectedVer = state["expectedVersion"]!.GetValue<int>();
        var expectedRev = state["expectedRevision"]!.GetValue<int>();
        var expectedTitle = S(state, "expectedTitle");

        using var api = new CatalogApi(apiUri);
        using var adminProbe = new AdminInterfaceProbe(apiUri, cfg.ContainsKey("runtimeDirectory"));
        adminProbe.Window.ShowActivated = false;
        adminProbe.Window.Show();
        adminProbe.Window.UpdateLayout();

        await Test("handover-post-restart-admin-verifies-same-id-and-png", "http", async () =>
        {
            await CheckInstalledLaunchers(cfg);
            Step="admin-login-after-restart";
            await UiLogin(adminProbe.Window, "حساب الموظف", S(cfg, "adminLogin"), S(cfg, "adminPassword"), () => adminProbe.ScreenId == "A02");
            await adminProbe.OpenDraftAsync(draftId);
            adminProbe.Window.UpdateLayout();
            var d = adminProbe.SelectedDraft ?? throw new InvalidOperationException();
            Step = "read-53-drafts-after-restart";
            foreach (var (screen,field) in DraftKeys)
            {
                var restored=await api.GetJsonAsync(adminProbe.Token!,["v1","admin","drafts",screen]);
                Check(restored["revision"]!.GetValue<int>()==1 && restored["fields"]![field]!.ToString()==Sample(field));
            }
            var pages=Enumerable.Range(2,37).Concat(Enumerable.Range(45,42)).Select(n=>$"A{n:00}");
            foreach(var screen in pages)
            {
                Step="render-admin-"+screen;
                await WaitForWorkspace(adminProbe.Window);
                adminProbe.Navigate(screen);
                await adminProbe.Window.Dispatcher.InvokeAsync(adminProbe.Window.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
                if (adminProbe.ScreenId != screen) Step += "-actual-" + adminProbe.ScreenId;
                Check(adminProbe.ScreenId==screen);
                Check(!Descendants(adminProbe.Window).OfType<TextBlock>().Any(t=>t.Text.StartsWith("تعذّر تحميل بعض البيانات")||t.Text.StartsWith("تعذّر تحديث بيانات الإدارة")));
                CaptureDpis(adminProbe.Window,captureDir,"screen-"+screen,96);
            }
            foreach(var (screen,field) in DraftKeys)
            {
                Step="restore-admin-"+screen;
                await WaitForWorkspace(adminProbe.Window);
                adminProbe.Navigate(screen);
                await adminProbe.Window.Dispatcher.InvokeAsync(adminProbe.Window.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
                Click(adminProbe.Window,"استرجاع المسودة");
                await WaitFor(()=>Sample(field)=="12" ? Named<TextBox>(adminProbe.Window,field).Text=="12" :
                    Named<ComboBox>(adminProbe.Window,field).SelectedValue?.ToString()==Sample(field));
                foreach(var choice in Descendants(adminProbe.Window).OfType<ComboBox>().Where(c=>c.Tag as string=="desk-choice"))
                    choice.SelectedIndex=AutomationProperties.GetName(choice)=="عملة الهدف"?1:0;
                var inputs=Descendants(adminProbe.Window).OfType<TextBox>().Where(t=>t.MaxLength==1000).ToList();
                Check(inputs.Count>0);
                foreach(var box in inputs)box.Text="12";
                Click(adminProbe.Window,"معاينة");
                await adminProbe.Window.Dispatcher.InvokeAsync(adminProbe.Window.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
                var expectedReview=screen is "A54" or "A55" ? "اختر دفعة من المخزون قبل المعاينة." : "مراجعة المدخلات";
                Check(Descendants(adminProbe.Window).OfType<TextBlock>().Any(t=>t.Text==expectedReview));
                CaptureDpis(adminProbe.Window,captureDir,"preview-"+screen,96);
                if(screen=="A54")
                {
                    Named<TextBox>(adminProbe.Window,field).Text="13";
                    Click(adminProbe.Window,"حفظ مسودة");
                    await WaitFor(()=>Descendants(adminProbe.Window).OfType<TextBlock>().Any(t=>t.Text.StartsWith("حُفظت المسودة الخاصة")));
                    var latest=await api.GetJsonAsync(adminProbe.Token!,["v1","admin","drafts",screen]);
                    Check(latest["revision"]!.GetValue<int>()==2 && latest["fields"]![field]!.ToString()=="13");
                }
            }
            if(cfg.ContainsKey("runtimeDirectory"))
            {
                async Task ChangePermission(string verb,bool grant)
                {
                    Step="A82-"+verb;
                    var window=adminProbe.Window;
                    adminProbe.Navigate("A82");
                    await WaitFor(()=>Descendants(window).OfType<ComboBox>().Any(c=>AutomationProperties.GetName(c)=="شاشة الصلاحية المستهدفة"));
                    var permissions=await api.GetJsonAsync(adminProbe.Token!,["v1","admin","ops","permissions"]);
                    Check(Named<ComboBox>(window,"حساب الإدارة المستهدف").SelectedValue?.ToString()==permissions["currentAccountId"]!.ToString());
                    var screen=Named<ComboBox>(window,"شاشة الصلاحية المستهدفة");
                    screen.SelectedValue="A05";
                    Check(screen.SelectedValue?.ToString()=="A05");
                    Named<TextBox>(window,"سبب تعديل الصلاحية (مطلوب)").Text="اختبار صلاحية الطلب الداخلي";
                    var action=window.Dispatcher.InvokeAsync(()=>Click(window,verb+" الصلاحية"));
                    var confirm=await WaitForDialog(window,"تأكيد "+verb+" الصلاحية");
                    Click(confirm,verb);
                    await action.Task;
                    await WaitFor(()=>Descendants(window).OfType<TextBlock>().Any(t=>t.Text.StartsWith("تم "+verb+" صلاحية A05")));
                    adminProbe.Navigate("A05");
                    string expected=grant?"التنفيذ غير متاح":"صلاحية مقيّدة";
                    await WaitFor(()=>Descendants(window).OfType<TextBlock>().Any(t=>t.Text==expected));
                    CaptureDpis(window,captureDir,grant?"permission-granted":"permission-revoked",96);
                    try
                    {
                        var info=await api.GetJsonAsync(adminProbe.Token!,["v1","admin","ops","screens","A05"]);
                        Check(grant && info["executable"]!.GetValue<bool>()==false);
                    }
                    catch(ApiException ex) when(!grant && ex.Status==403) { }
                }
                await ChangePermission("منح",true);
                await ChangePermission("سحب",false);
            }
            await adminProbe.OpenDraftAsync(draftId);
            adminProbe.Window.UpdateLayout();
            Step = "verify-product-after-restart";
            Check(d.Id == draftId && d.Title == expectedTitle && d.Version == expectedVer && d.Revision == expectedRev);
            AssertReviewPrices(adminProbe.Window, "59500.50 ر.ي");
            Check(d.WarrantyApprovals.Count == 1 && d.WarrantyApprovals[0].SaleAmount == "59500.50");
            Check(d.WarrantyCommitments.Count == 1 && d.WarrantyCommitments[0].AgreementRef == "AGR-HANDOVER-2026");
            var localDemo = cfg.ContainsKey("runtimeDirectory");
            Check(d.Published == localDemo && adminProbe.ImageCount == 2);
            if (localDemo)
            {
                Step="A03-delivery-after-restart";
                var completed=await api.GetJsonAsync(adminProbe.Token!,["v1","admin","orders"]);
                Check(completed["items"]!.AsArray().Single(row=>row!["orderId"]!.ToString()==S(state,"deliveredOrderId"))!["delivered"]!.GetValue<bool>());
                Step="cash-sales-after-restart";
                var sales = await api.GetJsonAsync(adminProbe.Token!, ["v1", "admin", "pos"]);
                Check(sales["items"]!.AsArray().Count == 2);
                Check(sales["items"]![0]!["total"]!.ToString() == "59500.50");
            }
            var bytes = await api.GetImageAsync(adminProbe.Token!, "admin", assetId);
            Check(Sha256Hex(await api.GetImageAsync(adminProbe.Token!, "admin", S(state,"secondAsset"))) == S(state,"secondSha"));
            Check(Sha256Hex(bytes) == expectedSha);
            CaptureDpis(adminProbe.Window, captureDir, "admin-a09-post-restart", 96);
        });

        using var merchantProbe = new MerchantInterfaceProbe(apiUri, cfg.ContainsKey("runtimeDirectory"));
        merchantProbe.Window.ShowActivated = false;
        merchantProbe.Window.Show();
        merchantProbe.Window.UpdateLayout();

        await Test("handover-post-restart-merchant-verifies-same-id-and-png", "http", async () =>
        {
            await UiLogin(merchantProbe.Window, "اسم الحساب", S(cfg, "merchantLogin"), S(cfg, "merchantPassword"),
                () => !Descendants(merchantProbe.Window).OfType<PasswordBox>().Any(p => p.IsVisible));
            await merchantProbe.OpenDraftAsync(draftId);
            merchantProbe.Window.UpdateLayout();
            var d = merchantProbe.EditingDraft ?? throw new InvalidOperationException();
            Check(d.Id == draftId && d.Title == expectedTitle && d.Version == expectedVer && d.Revision == expectedRev);
            var bytes = await api.GetImageAsync(merchantProbe.Token!, "merchant", assetId);
            Check(Sha256Hex(await api.GetImageAsync(merchantProbe.Token!, "merchant", S(state,"secondAsset"))) == S(state,"secondSha"));
            Check(Sha256Hex(bytes) == expectedSha);
            merchantProbe.Window.UpdateLayout();
            VerifyPreview(merchantProbe.Window,S(cfg,"pngPath"));
            CaptureDpis(merchantProbe.Window, captureDir, "merchant-m37-post-restart", 96);
            if(cfg.ContainsKey("runtimeDirectory"))
            {
                Step="stock-after-two-sales-one-delivery";
                var products=await api.GetJsonAsync(merchantProbe.Token!,["v1","merchant","pos","products"]);
                Check(products["items"]!.AsArray().Single(p=>p!["submissionId"]!.ToString()==draftId)!["available"]!.GetValue<int>()==2);
                var pages=new[]{16,17,18,19,20,21,24,26,29,31,32,33,37,38,39}
                    .Concat(Enumerable.Range(43,17)).Select(n=>$"M{n:00}").Append("M-notifications");
                foreach(var page in pages)
                {
                    Step="render-merchant-"+page;
                    merchantProbe.Navigate(page);
                    await merchantProbe.Window.Dispatcher.InvokeAsync(merchantProbe.Window.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
                    var actual=merchantProbe.ScreenId;
                    CaptureDpis(merchantProbe.Window,captureDir,"screen-"+page,96);
                    if(actual!=page)Step+="-actual-"+actual;
                    Check(actual==page);
                    if(page=="M18")
                        Check(Descendants(merchantProbe.Window).OfType<TextBlock>().Count(t=>t.Text=="المتاح للبيع: 2")==1);
                }
                Step="M44-M45-reprint";
                var beforePrint=await api.GetJsonAsync(merchantProbe.Token!,["v1","merchant","pos"]);
                merchantProbe.Navigate("M44");
                merchantProbe.Window.UpdateLayout();
                Click(merchantProbe.Window,"فتح الفاتورة");
                merchantProbe.Window.UpdateLayout();
                Check(merchantProbe.ScreenId=="M45");
                var reprint=merchantProbe.Window.Dispatcher.InvokeAsync(()=>Click(merchantProbe.Window,"طباعة"));
                var print=await WaitForDialog(merchantProbe.Window,"معاينة الطباعة");
                try
                {
                    var size=Named<ComboBox>(print,"مقاس الورق");
                    var copies=Named<TextBox>(print,"عدد النسخ");
                    foreach(var index in new[]{0,1})
                    {
                        size.SelectedIndex=index;
                        print.UpdateLayout();
                        Check(Descendants(print).OfType<TextBlock>().Any(t=>t.Text.Trim()==$"الإجمالي   {59500.50m:#,##0.##} ر.ي"));
                        CaptureDpis(print,captureDir,index==0?"reprint-thermal":"reprint-a4",96);
                    }
                    copies.Text="0";
                    Click(print,"طباعة الفاتورة");
                    Check(Descendants(print).OfType<TextBlock>().Any(t=>t.Text=="أدخل عدد نسخ بين 1 و99"));
                    Click(print,"إلغاء");
                    await WaitFor(()=>!print.IsVisible);
                }
                finally {if(print.IsVisible)print.Close();}
                await reprint.Task;
                var afterPrint=await api.GetJsonAsync(merchantProbe.Token!,["v1","merchant","pos"]);
                Check(JsonNode.DeepEquals(beforePrint["items"],afterPrint["items"]));
                Step="M46-review-exchange";
                var salesWindow=merchantProbe.Window;
                Click(salesWindow,"بدء مرتجع");
                salesWindow.UpdateLayout();
                Check(merchantProbe.ScreenId=="M46");
                var units=Named<TextBox>(salesWindow,"الكمية الحالية");
                units.Text="999";
                Click(salesWindow,"متابعة");
                Check(Descendants(salesWindow).OfType<TextBlock>().Any(t=>t.Text=="أدخل كمية صحيحة ضمن الكمية المباعة"));
                units.Text="1";
                Named<TextBox>(salesWindow,"وصف المشكلة").Text="القطعة لا تعمل";
                Named<ComboBox>(salesWindow,"الإجراء المقترح").SelectedIndex=1;
                for(int round=0;round<2;round++)
                {
                    var opening=salesWindow.Dispatcher.InvokeAsync(()=>Click(salesWindow,"متابعة"));
                    var inspect=await WaitForDialog(salesWindow,"فحص القطعة");
                    try
                    {
                        var serial=Named<TextBox>(inspect,"الرقم التسلسلي");
                        var condition=Named<ComboBox>(inspect,"حالة القطعة");
                        if(round==0)
                        {
                            serial.Text="QA-RETURN-01";
                            condition.SelectedIndex=2;
                            inspect.Close();
                        }
                        else
                        {
                            Check(serial.Text=="QA-RETURN-01" && condition.SelectedIndex==2);
                            var reviewing=inspect.Dispatcher.InvokeAsync(()=>Click(inspect,"مراجعة الإجراء"));
                            var confirmation=await WaitForDialog(inspect,"تسجيل طلب فحص");
                            try
                            {
                                CaptureDpis(confirmation,captureDir,"exchange-review",96);
                                Click(confirmation,"تأكيد العملية");
                                await WaitFor(()=>!confirmation.IsVisible && !inspect.IsVisible);
                            }
                            finally { if(confirmation.IsVisible)confirmation.Close(); }
                            await reviewing.Task;
                        }
                    }
                    finally { if(inspect.IsVisible)inspect.Close(); }
                    await opening.Task;
                }
                var ops=await api.GetJsonAsync(merchantProbe.Token!,["v1","merchant","operations",d.BranchId]);
                var request=ops["records"]!.AsArray().Single(r=>r!["action"]?.ToString()=="exchange")!;
                Check(request["route"]!.ToString()=="replacement" && request["serial"]!.ToString()=="QA-RETURN-01");
                var afterExchange=await api.GetJsonAsync(merchantProbe.Token!,["v1","merchant","pos","products"]);
                Check(afterExchange["items"]!.AsArray().Single(p=>p!["submissionId"]!.ToString()==draftId)!["available"]!.GetValue<int>()==2);
                await InventoryCycle(api,adminProbe,merchantProbe,d.BranchId,captureDir);
            }
        });
    }

    static async Task InventoryCycle(CatalogApi api, AdminInterfaceProbe admin, MerchantInterfaceProbe merchant,
        string source, string captureDir)
    {
        var window=merchant.Window;
        string token=merchant.Token!;
        async Task<int> Units(string branch)
        {
            var data=await api.GetJsonAsync(token,["v1","merchant","inventory",branch]);
            return data["lots"]!.AsArray().OfType<JsonObject>()
                .Where(l=>l["invoice"]?.ToString()=="QA-LOT-01").Sum(l=>l["quantity"]!.GetValue<int>());
        }
        async Task Page(string id)
        {
            await merchant.RefreshAsync();
            merchant.Navigate(id);
            await window.Dispatcher.InvokeAsync(window.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
            Check(merchant.ScreenId==id);
        }
        async Task Confirm(string trigger,string title,string submit,Action<Window>? fill=null)
        {
            Step="inventory-"+title;
            var open=window.Dispatcher.InvokeAsync(()=>Click(window,trigger));
            var dialog=await WaitForDialog(window,title);
            try
            {
                fill?.Invoke(dialog);
                Click(dialog,submit);
                await WaitFor(()=>!dialog.IsVisible);
            }
            catch
            {
                if(dialog.IsVisible)CaptureDpis(dialog,captureDir,"inventory-failed",96);
                throw;
            }
            finally {if(dialog.IsVisible)dialog.Close();}
            await open.Task;
        }
        Step="M18-second-branch";
        var account=await api.MeAsync(token);
        var merchants=await api.GetMerchantsAsync(admin.Token!);
        var found=new List<string>();
        foreach(var seller in merchants.Items)
            if((await api.GetAdminBranchesAsync(admin.Token!,seller.Id)).Items.Any(b=>b.Id==source))
                found.Add(seller.Id);
        var target=(await api.SendJsonAsync(admin.Token!,CatalogIntents.CreateBranch(found.Single(),"فرع اختبار التحويل")))["branchId"]!.ToString();
        try
        {
            await Units(target);
            throw new InvalidOperationException("Unassigned branch returned inventory");
        }
        catch(ApiException e) when(e.Status is 403 or 404){}
        await api.SendJsonAsync(admin.Token!,CatalogIntents.GrantBranch(account.AccountId,target,0,"تفويض فرع اختبار التحويل"));
        await Page("M18");
        Check(merchant.BranchCount==2 && await Units(source)==0 && await Units(target)==0);
        await Confirm("تسجيل دفعة مختصرة","تسجيل دفعة شراء","تأكيد تسجيل الدفعة",dialog=>{
            Named<TextBox>(dialog,"اسم المورد").Text="مورد اختبار الجرد";
            Named<TextBox>(dialog,"صنف الدفعة").Text="شاحن تجربة";
            Named<TextBox>(dialog,"رقم الفاتورة").Text="QA-LOT-01";
            Named<TextBox>(dialog,"الكمية").Text="8";
            Named<TextBox>(dialog,"تكلفة الوحدة (ر.ي)").Text="1250.50";
        });
        Check(await Units(source)==8);
        await Page("M19");
        var destination=Named<ComboBox>(window,"الفرع المستلم");
        Check(destination.Items.Count==1 && destination.SelectedItem?.ToString()=="فرع اختبار التحويل");
        var qty=Named<TextBox>(window,"كمية التحويل");
        Named<TextBox>(window,"سبب التحويل").Text="تزويد الفرع الثاني";
        foreach(var invalid in new[]{"0","-1","1.5","9"})
        {
            qty.Text=invalid;
            Check(!Named<Button>(window,"معاينة التحويل").IsEnabled);
        }
        qty.Text="3";
        CaptureDpis(window,captureDir,"transfer-send",96);
        await Confirm("معاينة التحويل","تأكيد إرسال التحويل","تأكيد العملية");
        Check(await Units(source)==5 && await Units(target)==0);
        Step="M19-switch-branch";
        await Page("M18");
        var picker=Descendants(window).OfType<Button>().Single(b=>AutomationProperties.GetName(b).StartsWith("اختر الفرع ·"));
        await Confirm(AutomationProperties.GetName(picker),"اختر الفرع المخول","تأكيد الاختيار",dialog=>{
            var branches=Named<ListBox>(dialog,"الفروع المخولة");
            Check(branches.Items.Count==2 && branches.SelectedIndex>=0);
            branches.SelectedIndex=1-branches.SelectedIndex;
        });
        await Page("M19");
        CaptureDpis(window,captureDir,"transfer-incoming",96);
        await Confirm("تأكيد الاستلام","تأكيد الاستلام","تأكيد العملية",
            dialog=>Named<TextBox>(dialog,"ملاحظة القرار").Text="استلام ثلاث قطع");
        Check(await Units(source)==5 && await Units(target)==3);
        await Page("M38");
        Named<TextBox>(window,"العدد الفعلي").Text="2";
        Named<TextBox>(window,"سبب الجرد").Text="تلف قطعة";
        await Confirm("معاينة فرق الجرد","إرسال الجرد للمراجعة","تأكيد العملية");
        Check(await Units(target)==3);
        await Page("M38");
        await Confirm("اعتماد التسوية","اعتماد التسوية","تأكيد العملية",
            dialog=>Named<TextBox>(dialog,"ملاحظة القرار").Text="تأكيد فرق قطعة واحدة");
        Check(await Units(source)==5 && await Units(target)==2);
        await Page("M38");
        CaptureDpis(window,captureDir,"stock-count-approved",96);
        foreach(var (amount,label) in new[]{(1000,"مطابق"),(900,"عجز"),(1100,"زيادة")})
        {
            Step="M47-"+label;
            await Page("M47");
            Named<TextBox>(window,"رصيد الافتتاح").Text="1000";
            await Confirm("بدء وردية","فتح الوردية","تأكيد العملية");
            await Page("M48");
            Step="M48-"+label;
            var hundreds=Named<TextBox>(window,"عدد فئة 100");
            Check(hundreds.Text=="0");
            hundreds.Text="-1";
            Click(window,"مراجعة الإغلاق");
            Check(Descendants(window).OfType<TextBlock>().Any(t=>t.Text=="المطابقة غير متاحة"));
            hundreds.Text=(amount/100).ToString();
            Check(Descendants(window).OfType<TextBlock>().Any(t=>t.Text.StartsWith(label)));
            var note=Named<TextBox>(window,"تفسير الفرق");
            Check(note.IsEnabled==(amount!=1000));
            if(note.IsEnabled)
            {
                Click(window,"مراجعة الإغلاق");
                Check(Descendants(window).OfType<TextBlock>().Any(t=>t.Text=="تحقق من البيانات واشرح أي فرق"));
                note.Text="تدقيق فرق الوردية "+label;
                merchant.Navigate("M47");
                merchant.Navigate("M48");
                window.UpdateLayout();
                Check(Named<TextBox>(window,"تفسير الفرق").Text=="تدقيق فرق الوردية "+label);
                Check(Named<TextBox>(window,"عدد فئة 100").Text==(amount/100).ToString());
            }
            CaptureDpis(window,captureDir,"shift-"+amount,96);
            await Confirm("مراجعة الإغلاق","إغلاق الوردية","تأكيد العملية");
            var result=await api.GetJsonAsync(token,["v1","merchant","operations",target]);
            var closed=result["shifts"]!.AsArray()[0]!;
            Check(closed["closed"]!=null && closed["counted"]!.ToString()==amount.ToString()
                && closed["expected"]!.ToString()=="1000" && (amount==1000 || closed["note"]!.ToString().EndsWith(label)));
        }
    }
}
