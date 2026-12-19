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

    internal static void CaptureDpis(Window window, string captureDir, string baseName, params int[] dpis)
    {
        window.UpdateLayout();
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
        ["A54"] = "رمز الصنف",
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
        var notice = await WaitForDialog(window, success);
        Click(notice, "حسنًا");
        await WaitFor(() => !notice.IsVisible);
    }

    static async Task ReviewAction(Window owner, string button, string confirmation, string status, Action<Window> fill)
    {
        owner.UpdateLayout();
        var open = owner.Dispatcher.InvokeAsync(() => Click(owner, "اعتماد ونشر"));
        Window? review = null;
        Window? prompt = null;
        try
        {
            review = await WaitForDialog(owner, "مراجعة الصنف وخيارات الضمان والالتزام");
            fill(review);
            var request = review.Dispatcher.InvokeAsync(() => Click(review, button));
            prompt = await WaitForDialog(review, confirmation);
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
        string draftId = "", assetId = "", imgSha = "", skuId = "", offerId = "";

        await Test("handover-admin-creates-merchant-branch-account", "http", async () =>
        {
            var token = adminProbe.Token ?? throw new InvalidOperationException();
            var m = await api.SendJsonAsync(token, CatalogIntents.CreateMerchant("شركة المراجعة الحديثة"));
            merchantId = m["merchantId"]!.GetValue<string>();
            var br = await api.SendJsonAsync(token, CatalogIntents.CreateBranch(merchantId, "فرع حدة الرئيسي"));
            branchId = br["branchId"]!.GetValue<string>();
            Step = "A11-read-branches-before-grant";
            var availableBranches = await api.GetAdminBranchesAsync(token, merchantId);
            Check(availableBranches.Items.Any(branch => branch.Id == branchId && branch.Label == "فرع حدة الرئيسي"));
            Step = "A11-create-account-and-grant-branch";
            var id = await api.SendJsonAsync(token, CatalogIntents.CreateIdentity("merchant", "أحمد المورد", merchantId));
            var acc = await api.SendJsonAsync(token, CatalogIntents.CreateAccount(id["identityId"]!.GetValue<string>(), merchantLogin, merchantPass));
            await api.SendJsonAsync(token, CatalogIntents.GrantBranch(acc["id"]!.GetValue<string>(), branchId, 0, "تفويض بداية التشغيل"));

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
            assetId = await api.UploadImageAsync(merchantProbe.Token!, new UploadIntent(pngBytes, "image/png", branchId));
            var content = new JsonObject
            {
                ["category"] = "phone",
                ["condition"] = "new",
                ["currency"] = "YER",
                ["brand"] = "Samsung",
                ["model"] = "Galaxy A55",
                ["storageGb"] = 256,
                ["ramGb"] = 8,
                ["color"] = "أسود",
                ["suggestedTitle"] = "Samsung Galaxy A55 Handover",
                ["description"] = "جهاز جديد بضمان موثق للتجربة الفعليّة",
                ["supplyAmount"] = "54000.25",
                ["initialQuantity"] = 5,
                ["proposedWarranty"] = "ضمان الوكيل والمورد",
                ["mediaAssetIds"] = new JsonArray(assetId),
                ["warrantyOptions"] = new JsonArray(new JsonObject
                {
                    ["duration"] = 6,
                    ["unit"] = "month",
                    ["guarantorKind"] = "supplier",
                    ["guarantorName"] = "شركة المراجعة الحديثة",
                    ["coverage"] = "عيوب التصنيع والشاشة",
                    ["exclusions"] = "الكسر والسوائل",
                    ["claimProcedure"] = "تقديم طلب عبر تطبيق مقطوب",
                    ["startTerms"] = "من تاريخ التسليم للعميل",
                    ["replacementTerms"] = "استبدال أو إصلاح خلال 48 ساعة"
                })
            };
            var created = await api.SendDraftAsync(merchantProbe.Token!, CatalogIntents.CreateDraft(branchId, content));
            draftId = created.Id;
            Step = "open-merchant-draft-and-image";
            await merchantProbe.RefreshAsync();
            await merchantProbe.OpenDraftAsync(draftId);
            merchantProbe.Window.UpdateLayout();
            Check(merchantProbe.EditingDraft?.Id == draftId && merchantProbe.ImageCount >= 1);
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
            await adminProbe.OpenDraftAsync(draftId);
            adminProbe.Window.UpdateLayout();
            Check(adminProbe.ScreenId == "A09" && adminProbe.SelectedDraft?.Id == draftId && adminProbe.ImageCount == 1);
            var a09Texts = Descendants(adminProbe.Window).OfType<TextBlock>().Select(t => t.Text).ToArray();
            Check(!a09Texts.Any(t => t.Contains("مصباح محمول")));
            Check(a09Texts.Any(t => t.Contains("Samsung Galaxy A55 Handover")));
            Step = "review-price-before-approval";
            AssertReviewPrices(adminProbe.Window, "بانتظار الاعتماد");
            CaptureDpis(adminProbe.Window, captureDir, "admin-a09-review", 96, 120, 144);

            Step = "admin-request-changes-button";
            await ReviewAction(adminProbe.Window, "طلب تعديل", "معاينة القرار", "تم حفظ قرار المراجعة.",
                review => Named<TextBox>(review, "سبب قرار المراجعة").Text = "يرجى تحديث الموديل وتوضيح بند الكسر");
            var reqChanges = await api.GetDraftAsync(adminProbe.Token!, "admin", draftId);
            Check(reqChanges.State == "changes_requested" && reqChanges.Version == 3);

            await merchantProbe.OpenDraftAsync(draftId);
            merchantProbe.Window.UpdateLayout();
            Check(Descendants(merchantProbe.Window).OfType<TextBlock>().Any(t => t.Text.Contains("يرجى تحديث الموديل وتوضيح بند الكسر")));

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
                    adminProbe.Navigate(screen);
                    await adminProbe.Window.Dispatcher.InvokeAsync(adminProbe.Window.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
                    Named<TextBox>(adminProbe.Window,field).Text="12";
                    Click(adminProbe.Window,"حفظ مسودة");
                    await WaitFor(()=>Descendants(adminProbe.Window).OfType<Button>().Any(t=>AutomationProperties.GetName(t)=="حفظ مسودة" && t.IsEnabled));
                    var labels=Descendants(adminProbe.Window).OfType<TextBlock>().Select(t=>t.Text).ToList();
                    if(labels.Any(t=>t.StartsWith("توجد نسخة أحدث")))Step+="-conflict";
                    if(labels.Any(t=>t.StartsWith("تعذر تأكيد الحفظ")))Step+="-server";
                    Check(labels.Any(t=>t.StartsWith("حُفظت المسودة الخاصة")));
                }
                var saved = screen=="A54" ? await api.SendJsonAsync(adminProbe.Token!,intent)
                    : await api.GetJsonAsync(adminProbe.Token!,path);
                Check(saved["revision"]!.GetValue<int>()==1 && saved["fields"]![field]!.ToString()=="12");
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

            await MerchantAction(merchantProbe.Window, "إرسال للمراجعة", "تم الإرسال");
            var resubmitted = await api.GetDraftAsync(merchantProbe.Token!, "merchant", draftId);
            Check(resubmitted.State == "pending_review" && resubmitted.Version == 5 && resubmitted.Revision == 2);
        });

        await Test("handover-admin-approve-warranty-commit-no-publish", "http", async () =>
        {
            await adminProbe.OpenDraftAsync(draftId);
            Step = "admin-approve-warranty-button";
            await ReviewAction(adminProbe.Window, "معاينة وتأكيد اعتماد خيار الضمان", "معاينة اعتماد خيار الضمان",
                "تم اعتماد خيار الضمان وتسجيله في PostgreSQL.", review =>
                {
                    Named<TextBox>(review, "سعر العميل المعتمد").Text = "59500.50";
                    Named<TextBox>(review, "مرجع الاتفاق الخاص").Text = "AGR-HANDOVER-2026";
                });
            var approved = await api.GetDraftAsync(adminProbe.Token!, "admin", draftId);
            Check(approved.Version == 6 && approved.WarrantyApprovals.Count == 1);

            var skuRes = await api.SendJsonAsync(adminProbe.Token!, CatalogIntents.CreateSku("Samsung Galaxy A55 Rev2 Handover"));
            skuId = skuRes["skuId"]!.GetValue<string>();
            var linked = await api.SendDraftAsync(adminProbe.Token!, CatalogIntents.LinkProduct(draftId, 6, 2, skuId));
            var offRes = await api.SendJsonAsync(adminProbe.Token!, CatalogIntents.CreateOffer(branchId, skuId, 5, "54000.25", "0.08"));
            offerId = offRes["offerId"]!.GetValue<string>();
            var commitIntent = CatalogIntents.CommitWarranty(draftId, linked.Version, linked.Revision, 0, offerId, merchantId, "AGR-HANDOVER-2026");
            var committed = await api.SendDraftAsync(adminProbe.Token!, commitIntent);
            var committedAgain = await api.SendDraftAsync(adminProbe.Token!, commitIntent);
            Check(committedAgain.Version == committed.Version && committed.WarrantyCommitments.Count == 1 && !committed.Published);

            if (cfg.ContainsKey("runtimeDirectory"))
            {
                await adminProbe.OpenDraftAsync(draftId);
                await ReviewAction(adminProbe.Window, "تفعيل العرض للعميل (بيئة الديمو)", "تأكيد التفعيل في بيئة الديمو",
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
            }

            await adminProbe.OpenDraftAsync(draftId);
            adminProbe.Navigate("A08");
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
            await UiLogin(adminProbe.Window, "حساب الموظف", S(cfg, "adminLogin"), S(cfg, "adminPassword"), () => adminProbe.ScreenId == "A02");
            await adminProbe.OpenDraftAsync(draftId);
            adminProbe.Window.UpdateLayout();
            var d = adminProbe.SelectedDraft ?? throw new InvalidOperationException();
            Step = "read-53-drafts-after-restart";
            foreach (var (screen,field) in DraftKeys)
            {
                var restored=await api.GetJsonAsync(adminProbe.Token!,["v1","admin","drafts",screen]);
                Check(restored["revision"]!.GetValue<int>()==1 && restored["fields"]![field]!.ToString()=="12");
            }
            var pages=Enumerable.Range(2,37).Concat(Enumerable.Range(45,42)).Select(n=>$"A{n:00}");
            foreach(var screen in pages)
            {
                Step="render-admin-"+screen;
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
                adminProbe.Navigate(screen);
                await adminProbe.Window.Dispatcher.InvokeAsync(adminProbe.Window.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
                Click(adminProbe.Window,"استرجاع المسودة");
                await WaitFor(()=>Named<TextBox>(adminProbe.Window,field).Text=="12");
                var inputs=Descendants(adminProbe.Window).OfType<TextBox>().Where(t=>t.MaxLength==1000).ToList();
                Check(inputs.Count>0);
                foreach(var box in inputs)box.Text="12";
                Click(adminProbe.Window,"معاينة");
                await adminProbe.Window.Dispatcher.InvokeAsync(adminProbe.Window.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
                Check(Descendants(adminProbe.Window).OfType<TextBlock>().Any(t=>t.Text=="مراجعة المدخلات"));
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
            await adminProbe.OpenDraftAsync(draftId);
            adminProbe.Window.UpdateLayout();
            Step = "verify-product-after-restart";
            Check(d.Id == draftId && d.Title == expectedTitle && d.Version == expectedVer && d.Revision == expectedRev);
            AssertReviewPrices(adminProbe.Window, "59500.50 ر.ي");
            Check(d.WarrantyApprovals.Count == 1 && d.WarrantyApprovals[0].SaleAmount == "59500.50");
            Check(d.WarrantyCommitments.Count == 1 && d.WarrantyCommitments[0].AgreementRef == "AGR-HANDOVER-2026");
            var localDemo = cfg.ContainsKey("runtimeDirectory");
            Check(d.Published == localDemo && adminProbe.ImageCount == 1);
            if (localDemo)
            {
                var sales = await api.GetJsonAsync(adminProbe.Token!, ["v1", "admin", "pos"]);
                Check(sales["items"]!.AsArray().Count == 2);
                Check(sales["items"]![0]!["total"]!.ToString() == "59500.50");
            }
            var bytes = await api.GetImageAsync(adminProbe.Token!, "admin", assetId);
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
            Check(Sha256Hex(bytes) == expectedSha);
            CaptureDpis(merchantProbe.Window, captureDir, "merchant-m37-post-restart", 96);
        });
    }
}
