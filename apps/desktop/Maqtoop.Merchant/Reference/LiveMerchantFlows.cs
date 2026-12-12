using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Maqtoop.Desktop.Core;
using Maqtoop.Desktop.UI;
using Microsoft.Win32;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
#if !ADMIN
    static readonly string[] ProductColors = ["أسود", "أبيض", "رمادي", "فضي", "أزرق", "أخضر", "ذهبي"];
    static readonly string[] ProductBrands = ["أبل (Apple)", "سامسونج (Samsung)", "شاومي (Xiaomi)", "هواوي (Huawei)", "أوبو (OPPO)", "هونر (HONOR)"];

    async Task RefreshMerchantLiveAsync()
    {
        if (!liveMode || liveGuard == null || liveApi == null) return;
        var stamp = liveGuard.Capture();
        if (stamp == null) return;
        try
        {
            var page = await liveApi.GetMerchantBranchesAsync(stamp.Session.Token);
            if (!liveGuard.IsCurrent(stamp)) return;
            liveBranches.Clear(); liveBranches.AddRange(page.Items);
            if (liveSelectedBranch != null && !liveBranches.Any(b => b.Id == liveSelectedBranch.Id))
                liveSelectedBranch = null;
            if (liveSelectedBranch == null && liveBranches.Count > 0)
                liveSelectedBranch = liveBranches[0];
            if (liveSelectedBranch != null)
            {
                var drafts = await liveApi.ListDraftsAsync(stamp.Session.Token, "merchant",
                    new DraftFilter(BranchId: liveSelectedBranch.Id, Limit: 50));
                if (!liveGuard.IsCurrent(stamp)) return;
                liveMerchantDrafts.Clear(); liveMerchantDrafts.AddRange(drafts.Items);
            }
            else
            {
                liveMerchantDrafts.Clear();
            }
            async Task LoadAsync(string endpoint, List<JsonObject> rows, Action<bool> setLoaded)
            {
                if (!liveGuard.IsCurrent(stamp)) return;
                setLoaded(false);
                try
                {
                    var response = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "merchant", endpoint]);
                    if (!liveGuard.IsCurrent(stamp) || response["items"] is not JsonArray items) return;
                    rows.Clear();
                    rows.AddRange(items.OfType<JsonObject>());
                    setLoaded(true);
                }
                catch (Exception ex) { liveGuard.HandleDenied(ex, stamp); }
            }
            await LoadAsync("orders", liveMerchantOrders, loaded => dashboardOrdersLoaded = loaded);
            await LoadAsync("pos", liveMerchantPos, loaded => dashboardPosLoaded = loaded);
            await LoadAsync("batches", liveMerchantBatches, loaded => dashboardBatchesLoaded = loaded);
            if (!liveGuard.IsCurrent(stamp)) return;
            if (current is "M16" or "M20" or "M31" or "M17" or "M26" or "M18" or "M24" or "M39" or "M37") Navigate(current, false);
        }
        catch (Exception ex)
        {
            if (liveGuard.HandleDenied(ex, stamp)) return;
            activity.Text = ex.Message;
        }
    }

    bool HandleLiveMerchantAction(JsonElement node, string label)
    {
        if (current == "M16")
        {
            if (label is "فرع حدة" or "فرع السبعين" or "فتح الفرع" or "كل الفروع" or "تغيير الفرع")
            {
                if (liveBranches.Count == 0)
                {
                    ShowLiveMessage("الفروع المخولة", "لا توجد فروع مخوّلة لهذا الحساب بعد. راجع الإدارة لمنح التفويض.");
                    return true;
                }
                if (label != "تغيير الفرع" && (liveBranches.Count == 1 || label == "فتح الفرع"))
                {
                    liveSelectedBranch ??= liveBranches[0];
                    _ = RefreshMerchantLiveAndOpenM20Async();
                    return true;
                }
                OpenMerchantBranchPicker(openProducts: label != "تغيير الفرع");
                return true;
            }
        }
        if (current == "M20")
        {
            if (label == "منتج جديد")
            {
                StartNewMerchantDraft();
                return true;
            }
            if (label == "حالة النشر")
            {
                DesktopPick("حالة المسودة", ["الكل", "مسودة", "قيد المراجعة", "مطلوب تعديل", "مرفوضة", "مسحوبة"], choice =>
                {
                    if (choice == "الكل") desktopFilters.Remove("M20");
                    else desktopFilters["M20"] = (4, choice);
                    desktopPages["M20"] = 0;
                    ApplyDesktopFilters();
                });
                return true;
            }
            if (label == "تصدير") return false;
            if (selectedReferenceRow != null && activeTables.FirstOrDefault() is { } tbl)
            {
                var idx = tbl.All.IndexOf(selectedReferenceRow);
                if (idx >= 0 && idx < liveMerchantDrafts.Count && label is "ربط نظامي" or "تعديل" or "فتح")
                {
                    _ = OpenMerchantDraftLiveAsync(liveMerchantDrafts[idx].Id);
                    return true;
                }
            }
        }
        if (localDemoMode && current == "M17" && label == "كشف الفواتير")
        {
            _ = RunLiveActionAsync(ShowLocalSaleHistoryAsync);
            return true;
        }
        if (current == "M17" && (label == "أضف إلى الفاتورة" || label.Contains("بيع") || label.Contains("حفظ") || label.Contains("إضافة")))
        {
            if (localDemoMode) _ = RunLiveActionAsync(ShowLocalCashSaleAsync);
            else ShowQuickPosOrBatchDialog(isBatch: false);
            return true;
        }
        if (current == "M26" && (label.Contains("شراء") || label.Contains("دفعة") || label.Contains("إضافة")))
        {
            ShowQuickPosOrBatchDialog(isBatch: true);
            return true;
        }
        if (current == "M37")
        {
            if (label is "البيانات الأساسية" or "الصور والوصف" or "المراجعة")
            {
                if (label == "البيانات الأساسية") FocusMerchantControl("الاسم");
                else if (label == "الصور والوصف") ShowMerchantPhotosAndDescription();
                else
                {
                    ReadM37FieldsIntoLiveDraft();
                    var title = liveDraftContent["suggestedTitle"]?.ToString();
                    var images = (liveDraftContent["mediaAssetIds"] as JsonArray)?.Count ?? 0;
                    var options = (liveDraftContent["warrantyOptions"] as JsonArray)?.Count ?? 0;
                    var status = liveEditingDraft is { } saved
                        ? $"المسودة {saved.Id}\nالنسخة {saved.Version}"
                        : "احفظ المسودة قبل الإرسال للمراجعة.";
                    ShowProductNotice("معاينة المسودة", string.IsNullOrWhiteSpace(title) ? "مسودة جديدة" : title,
                        $"الفرع: {liveSelectedBranch?.Label}\nالصور: {images}\nخيارات الضمان: {options}\n{status}",
                        "i-send", "info");
                }
                return true;
            }
            if (label == "أرفق الأصل") { _ = RunLiveActionAsync(PickAndUploadLiveImageAsync); return true; }
            if (label is "إضافة متغير" or "ولّد خيارًا" or "المتغيرات والدفعات")
            {
                ShowMerchantSpecsAndWarrantyDialog();
                return true;
            }
            if (label == "حفظ مسودة") { _ = RunLiveActionAsync(SaveMerchantLiveDraftAsync); return true; }
            if (label == "إرسال للمراجعة") { _ = RunLiveActionAsync(SubmitMerchantLiveDraftAsync); return true; }
            if (label == "اقتراح وصف")
            {
                ShowProductNotice("مساعد المحتوى", "رسالة إرشادية · التوليد التلقائي غير مربوط حاليًا",
                    "أدخل المواصفات والضمان يدويًا أو استعمل تحرير المواصفات وخيارات الضمان.", "i-spark", "info",
                    "يمكنك متابعة التحرير اليدوي أو فتح محرر المواصفات من الشاشة الرئيسية.");
                return true;
            }
        }
        return false;
    }

    void RenderMerchantSettings()
    {
        if (liveGuard?.Current is not { } session || liveApi is not { } api) return;
        var content = new StackPanel { FlowDirection = FlowDirection.RightToLeft };
        content.Children.Add(DashboardText("الإعدادات", 23, bold: true));

        var connection = new StackPanel();
        connection.Children.Add(DashboardText("اتصال مقطوب", 16, bold: true));
        connection.Children.Add(DashboardText($"الحساب · {session.LoginName}", 13));
        var result = DashboardText("", 13);
        result.TextWrapping = TextWrapping.Wrap;
        var test = ProductAction("فحص الاتصال", true);
        test.HorizontalAlignment = HorizontalAlignment.Left;
        test.Margin = new Thickness(0, 10, 0, 10);
        test.Click += async (_, _) =>
        {
            if (liveGuard?.Capture() is not { } stamp || !ReferenceEquals(stamp.Session, session)) return;
            test.IsEnabled = false;
            result.Text = "جارٍ فحص الاتصال…";
            try
            {
                var page = await api.GetMerchantBranchesAsync(stamp.Session.Token);
                if (liveGuard.IsCurrent(stamp))
                    result.Text = page.Items.Count == 0
                        ? "الاتصال ناجح. لا توجد فروع مخولة لهذا الحساب."
                        : $"الاتصال ناجح. الفروع المخولة: {string.Join("، ", page.Items.Select(branch => branch.Label))}";
            }
            catch (Exception ex)
            {
                if (!liveGuard.HandleDenied(ex, stamp) && liveGuard.IsCurrent(stamp))
                    result.Text = "تعذر الاتصال بخادم مقطوب. أعد المحاولة.";
            }
            finally { test.IsEnabled = true; }
        };
        connection.Children.Add(test);
        connection.Children.Add(result);
        content.Children.Add(new Border
        {
            Background = Brushes.White, BorderBrush = ColorBrush("#E5E7EB"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18), Margin = new Thickness(0, 12, 0, 0), Child = connection
        });

        var account = ProductAction("إدارة الجلسة", false);
        account.HorizontalAlignment = HorizontalAlignment.Left;
        account.Margin = new Thickness(0, 12, 0, 0);
        account.Click += (_, _) =>
        {
            if (liveGuard?.Capture() is { } stamp && ReferenceEquals(stamp.Session, session)) ShowMerchantAccount(stamp);
        };
        content.Children.Add(account);
        content.Width = 900;
        Canvas.SetLeft(content, 18);
        Canvas.SetTop(content, 82);
        canvas.Children.Add(content);
    }

    void OpenMerchantBranchPicker(bool openProducts = false)
    {
        if (liveBranches.Count == 0)
        {
            ShowLiveMessage("الفروع المخولة", "لا توجد فروع مخوّلة لهذا الحساب بعد. راجع الإدارة لمنح التفويض.");
            return;
        }
        var stamp = liveGuard?.Capture();
        if (stamp == null) return;
        OptionItem? confirmed = null;
        var picker = new MerchantBranchPicker(
            liveBranches.ToArray(), liveSelectedBranch?.Id,
            ReferenceIcon("i-store", ColorBrush("#58677D")),
            ReferenceIcon("i-store", ColorBrush("#C90025")),
            ReferenceIcon("i-check", Brushes.White));
        var dialog = new Window
        {
            Owner = this, Title = "اختر الفرع المخول", Content = picker, Width = 586, Height = 482,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        picker.Confirmed += branch => { confirmed = branch; dialog.Close(); };
        picker.Cancelled += () => dialog.Close();
        ShowReferenceDialog(dialog, "يرجى تحديد الفرع المطلوب للعمل وإدارة المبيعات");
        if (confirmed == null || liveGuard?.IsCurrent(stamp) != true ||
            liveBranches.FirstOrDefault(branch => branch.Id == confirmed.Id) is not { } authorized) return;
        liveSelectedBranch = authorized;
        if (openProducts) _ = RefreshMerchantLiveAndOpenM20Async();
        else _ = RefreshMerchantLiveAsync();
    }

    async Task RefreshMerchantLiveAndOpenM20Async()
    {
        await RefreshMerchantLiveAsync();
        Navigate("M20", true);
    }

    void StartNewMerchantDraft()
    {
        if (liveSelectedBranch == null)
        {
            ShowLiveMessage("الفرع", "اختر فرعًا مخولًا من الشاشة M16 أولًا.");
            return;
        }
        liveEditingDraft = null;
        livePendingMerchantWrite = null;
        liveMerchantConflictMessage = null;
        liveDraftImages.Clear();
        merchantImage = null;
        liveDraftContent = new JsonObject
        {
            ["category"] = "phone",
            ["condition"] = "new",
            ["currency"] = "YER",
            ["brand"] = "",
            ["model"] = "",
            ["storageGb"] = 128,
            ["ramGb"] = 8,
            ["color"] = "",
            ["suggestedTitle"] = "",
            ["description"] = "",
            ["supplyAmount"] = "",
            ["initialQuantity"] = 1,
            ["proposedWarranty"] = "",
            ["mediaAssetIds"] = new JsonArray(),
            ["warrantyOptions"] = new JsonArray()
        };
        SyncM37FieldsFromLiveDraft();
        Navigate("M37", true);
    }

    async Task OpenMerchantDraftLiveAsync(string draftId)
    {
        if (liveGuard == null || liveApi == null) return;
        var stamp = liveGuard.Capture();
        if (stamp == null) return;
        try
        {
            var fresh = await liveApi.GetDraftAsync(stamp.Session.Token, "merchant", draftId);
            if (!liveGuard.IsCurrent(stamp)) return;
            liveEditingDraft = fresh;
            liveDraftContent = (JsonObject)fresh.Content.DeepClone();
            livePendingMerchantWrite = null;
            liveMerchantConflictMessage = null;
            liveDraftImages.Clear();
            merchantImage = null;
            foreach (var assetId in fresh.MediaIds)
            {
                var bytes = await liveApi.GetImageAsync(stamp.Session.Token, "merchant", assetId);
                if (!liveGuard.IsCurrent(stamp)) return;
                liveDraftImages[assetId] = ImageUtil.FromBytes(bytes);
                merchantImage ??= LoadFrozenBitmapImage(bytes);
            }
            SyncM37FieldsFromLiveDraft();
            Navigate("M37", true);
        }
        catch (Exception ex)
        {
            if (liveGuard.HandleDenied(ex, stamp)) return;
            ShowLiveMessage("تعذر فتح المسودة", ex.Message);
        }
    }

    static BitmapSource LoadFrozenBitmapImage(byte[] bytes) => ImageUtil.FromBytes(bytes);

    void SyncM37FieldsFromLiveDraft()
    {
        var screen = MerchantScreen("M37");
        foreach (var node in screen.GetProperty("layers").EnumerateArray().Where(n => Text(n, "kind") == "field"))
        {
            var lbl = Text(node, "fieldLabel");
            var key = $"M37:{Number(node, "id")}";
            edits[key] = lbl switch
            {
                "الاسم" => liveDraftContent["suggestedTitle"]?.ToString() ?? "",
                "القسم" => "جوال جديد",
                "عملة البيع" => "ريال يمني",
                "سعر التاجر" => liveDraftContent["supplyAmount"]?.ToString() ?? "",
                "لون المتغير" => liveDraftContent["color"]?.ToString() ?? "",
                "الفرع" => liveSelectedBranch?.Label ?? "",
                "الوصف" => liveDraftContent["description"]?.ToString() ?? "",
                _ => edits.GetValueOrDefault(key, "")
            };
        }
    }

    void ReadM37FieldsIntoLiveDraft()
    {
        if (current != "M37") return;
        var screen = MerchantScreen("M37");
        foreach (var node in screen.GetProperty("layers").EnumerateArray().Where(n => Text(n, "kind") == "field"))
        {
            var lbl = Text(node, "fieldLabel");
            var key = $"M37:{Number(node, "id")}";
            if (!edits.TryGetValue(key, out var val)) continue;
            if (lbl == "الاسم") liveDraftContent["suggestedTitle"] = val.Trim();
            else if (lbl == "سعر التاجر" && TryParsePositiveAmount(val, out var amt)) liveDraftContent["supplyAmount"] = amt;
            else if (lbl == "لون المتغير") liveDraftContent["color"] = val.Trim();
            else if (lbl == "الوصف") liveDraftContent["description"] = val.Trim();
        }
    }

    async Task PickAndUploadLiveImageAsync()
    {
        if (liveGuard == null || liveApi == null || liveSelectedBranch == null) return;
        if (!await liveGuard.RevalidateAsync() && !liveGuard.IsActive) return;
        var picker = new OpenFileDialog { Title = "اختيار صورة المنتج الخاصة", Filter = "صور PNG وJPEG|*.png;*.jpg;*.jpeg" };
        if (picker.ShowDialog(this) != true) return;
        await UploadLiveProductImageAsync(picker.FileName);
    }

    async Task UploadLiveProductImageAsync(string path)
    {
        if (liveGuard == null || liveApi == null || liveSelectedBranch == null) return;
        var stamp = liveGuard.Capture();
        if (stamp == null || !await liveGuard.RevalidateAsync())
        { ShowProductNotice("انتهت الصلاحية", "صلاحية الجلسة", "تعذر التحقق من الجلسة.", "i-lock", "error"); return; }
        try
        {
            const int limit = 5 * 1024 * 1024;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
            if (stream.Length > limit)
            { ShowProductNotice("صيغة غير مدعومة", "نوع الملف أو حجمه", "اختر صورة PNG أو JPEG بحجم 5 MiB أو أقل.", "i-alert", "warning"); return; }
            var bytes = new byte[(int)stream.Length];
            await stream.ReadExactlyAsync(bytes);
            var ct = bytes.Length >= 8 && bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71 ? "image/png"
                : bytes.Length >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255 ? "image/jpeg" : "";
            if (ct == "")
            { ShowProductNotice("صيغة غير مدعومة", "نوع الملف أو حجمه", "اختر صورة PNG أو JPEG بحجم 5 MiB أو أقل.", "i-alert", "warning"); return; }
            if (!liveGuard.IsCurrent(stamp)) return;
            var intent = new UploadIntent(bytes, ct, liveSelectedBranch.Id);
            var assetId = await liveApi.UploadImageAsync(stamp.Session.Token, intent);
            if (!liveGuard.IsCurrent(stamp)) return;
            var ids = liveDraftContent["mediaAssetIds"] as JsonArray ?? new JsonArray();
            ids.Add(assetId);
            liveDraftContent["mediaAssetIds"] = ids;
            liveDraftImages[assetId] = ImageUtil.FromBytes(bytes);
            merchantImage = LoadFrozenBitmapImage(bytes);
            Navigate("M37", false);
            ShowProductNotice("تم رفع الصورة", "صورة المنتج", "تم رفع الصورة الخاصة إلى الخادم. احفظ المسودة لربطها بها.", "i-check", "success");
        }
        catch (Exception ex)
        {
            if (liveGuard.IsCurrent(stamp) && !liveGuard.HandleDenied(ex, stamp))
                ShowProductNotice("تعذر رفع الصورة", "صورة المنتج", ex.Message, "i-alert", "error");
        }
    }

    void ShowMerchantPhotosAndDescription()
    {
        ReadM37FieldsIntoLiveDraft();
        var panel = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        var description = new TextBox
        {
            Text = liveDraftContent["description"]?.ToString() ?? "", TextAlignment = TextAlignment.Left,
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 110, MaxLength = 4000,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 12)
        };
        System.Windows.Automation.AutomationProperties.SetName(description, "وصف المنتج");
        panel.Children.Add(new TextBlock { Text = "وصف المنتج" });
        panel.Children.Add(description);
        var apply = ProductAction("اعتماد الوصف في المسودة", true);
        var upload = ProductAction("اعتماد الوصف وإرفاق صورة", false);
        panel.Children.Add(apply);
        panel.Children.Add(upload);
        var dialog = new Window
        {
            Owner = this, Title = "الصور والوصف", Content = panel, Width = 500,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        void Apply()
        {
            if (liveGuard?.IsActive != true) return;
            liveDraftContent["description"] = description.Text.Trim();
            SyncM37FieldsFromLiveDraft();
            Navigate("M37", false);
        }
        var attach = false;
        apply.Click += (_, _) => { Apply(); dialog.Close(); };
        upload.Click += (_, _) => { Apply(); attach = true; dialog.Close(); };
        ShowReferenceDialog(dialog);
        if (attach && liveGuard?.IsActive == true)
            _ = RunLiveActionAsync(PickAndUploadLiveImageAsync);
    }

    void ShowMerchantSpecsAndWarrantyDialog()
    {
        ReadM37FieldsIntoLiveDraft();
        var root = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        root.Children.Add(new TextBlock { Text = "بيانات الجوال", FontWeight = FontWeights.Bold, FontSize = 15, Margin = new Thickness(0, 0, 0, 8) });

        TextBox AddInput(string label, string value, bool multiline = false, bool ltr = false)
        {
            var tb = new TextBox
            {
                Text = value, FontSize = 11, Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(0, 2, 0, 7),
                Background = Brushes.White, BorderBrush = ColorBrush("#DEDFE6"), BorderThickness = new Thickness(1),
                TextAlignment = ltr ? TextAlignment.Right : TextAlignment.Left, VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
                VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden,
                AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                Height = multiline ? 47 : 27, FlowDirection = ltr ? FlowDirection.LeftToRight : FlowDirection.RightToLeft
            };
            AddField(label, tb);
            return tb;
        }

        void AddField(string label, Control input)
        {
            var field = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };
            var caption = new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.SemiBold,
                Foreground = ColorBrush("#394558"), LineHeight = 17, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
            System.Windows.Automation.AutomationProperties.SetLabeledBy(input, caption);
            field.Children.Add(caption);
            field.Children.Add(input);
            root.Children.Add(field);
        }

        void Group(params Control[] inputs)
        {
            var fields = inputs.Select(input => (StackPanel)input.Parent).ToArray();
            var at = root.Children.IndexOf(fields[0]);
            var row = new System.Windows.Controls.Primitives.UniformGrid { Columns = fields.Length };
            foreach (var field in fields)
            {
                root.Children.Remove(field);
                row.Children.Add(field);
            }
            root.Children.Insert(at, row);
        }

        var titleBox = AddInput("عنوان المنتج المقترح:", liveDraftContent["suggestedTitle"]?.ToString() ?? "");
        ComboBox EditableChoice(string caption, string? value, string[] options)
        {
            var input = new ComboBox { ItemsSource = options, IsEditable = true, IsTextSearchEnabled = false,
                FontSize = 11, Height = 27, Margin = new Thickness(0, 2, 0, 7), Text = value ?? "" };
            AddField(caption, input);
            return input;
        }
        var brandBox = EditableChoice("الماركة:", liveDraftContent["brand"]?.ToString(), ProductBrands);
        var modelBox = AddInput("الموديل:", liveDraftContent["model"]?.ToString() ?? "");
        var storageBox = AddInput("السعة (GB):", liveDraftContent["storageGb"]?.ToString() ?? "128", ltr: true);
        var ramBox = AddInput("الذاكرة (GB):", liveDraftContent["ramGb"]?.ToString() ?? "8", ltr: true);
        var colorBox = EditableChoice("اللون:", liveDraftContent["color"]?.ToString(), ProductColors);
        var supplyBox = AddInput("سعر التوريد المقترح (YER):", liveDraftContent["supplyAmount"]?.ToString() ?? "", ltr: true);
        var qtyBox = AddInput("الكمية المقترحة:", liveDraftContent["initialQuantity"]?.ToString() ?? "1", ltr: true);
        var descBox = AddInput("الوصف:", liveDraftContent["description"]?.ToString() ?? "", multiline: true);
        var freeWarrantyBox = AddInput("ملاحظة الضمان النصية (اختياري):", liveDraftContent["proposedWarranty"]?.ToString() ?? "", multiline: true);
        Group(brandBox, modelBox);
        Group(storageBox, ramBox, colorBox);
        Group(supplyBox, qtyBox);

        root.Children.Add(new TextBlock { Text = "خيار الضمان المهيكل (حتى 12 خيارًا):", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 10, 0, 6) });
        var wOpts = liveDraftContent["warrantyOptions"] as JsonArray ?? new JsonArray();
        var w0 = wOpts.Count > 0 && wOpts[0] is JsonObject jo ? jo : new JsonObject();
        var wDuration = AddInput("مدة الضمان (عدد صحيح 1..9999):", w0["duration"]?.ToString() ?? "12", ltr: true);
        ComboBox WarrantyChoice(string selected, params (string Key, string Label)[] options) => new()
        {
            ItemsSource = options.Select(option => new KeyValuePair<string, string>(option.Key, option.Label)),
            DisplayMemberPath = "Value", SelectedValuePath = "Key", SelectedValue = selected,
            Margin = new Thickness(0, 2, 0, 7), Height = 27, FontSize = 11
        };
        var wUnit = WarrantyChoice(w0["unit"]?.ToString() ?? "month", ("month", "شهر"), ("year", "سنة"), ("day", "يوم"));
        AddField("وحدة المدة:", wUnit);
        var wKind = WarrantyChoice(w0["guarantorKind"]?.ToString() ?? "supplier",
            ("supplier", "مورد"), ("agent", "وكيل"), ("manufacturer", "مصنّع"), ("other", "أخرى"));
        AddField("صفة الضامن:", wKind);
        var wName = AddInput("اسم الضامن الفعلي (خاص بالمراجعة):", w0["guarantorName"]?.ToString() ?? "");
        var wCov = AddInput("ما يشمله الضمان:", w0["coverage"]?.ToString() ?? "", multiline: true);
        var wExc = AddInput("الاستثناءات (أو تصريح بعدم وجود استثناءات):", w0["exclusions"]?.ToString() ?? "", multiline: true);
        var wClaim = AddInput("إجراءات المطالبة والأدلة عبر مقطوب:", w0["claimProcedure"]?.ToString() ?? "", multiline: true);
        var wStart = AddInput("متى تبدأ مدة الضمان:", w0["startTerms"]?.ToString() ?? "");
        var wRepl = AddInput("شروط الجهاز البديل:", w0["replacementTerms"]?.ToString() ?? "");
        Group(wDuration, wUnit);
        Group(wKind, wName);

        var err = new TextBlock { Foreground = ColorBrush("#ab142a"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
        var applyBtn = ProductAction("اعتماد الحقول في المسودة", true);
        root.Children.Add(err);

        var layout = new DockPanel();
        var dialog = new Window
        {
            Owner = this, Title = "بيانات الجوال وخيارات الضمان", Content = layout,
            Width = 680, Height = 680, FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        layout.Children.Add(ProductFooter(applyBtn, dialog));
        layout.Children.Add(new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        applyBtn.Click += (_, _) =>
        {
            if (!int.TryParse(NormalizeDecimalInput(storageBox.Text), out var st) || st < 1 ||
                !int.TryParse(NormalizeDecimalInput(ramBox.Text), out var rm) || rm < 1 ||
                !int.TryParse(NormalizeDecimalInput(qtyBox.Text), out var qt) || qt < 1 ||
                !TryParsePositiveAmount(supplyBox.Text, out var sup))
            { err.Text = "تحقق من القيم الرقمية (السعة والذاكرة والكمية وسعر التوريد)."; return; }

            liveDraftContent["suggestedTitle"] = titleBox.Text.Trim();
            liveDraftContent["brand"] = brandBox.Text.Trim();
            liveDraftContent["model"] = modelBox.Text.Trim();
            liveDraftContent["storageGb"] = st;
            liveDraftContent["ramGb"] = rm;
            liveDraftContent["initialQuantity"] = qt;
            liveDraftContent["color"] = colorBox.Text.Trim();
            liveDraftContent["supplyAmount"] = sup;
            liveDraftContent["description"] = descBox.Text.Trim();
            liveDraftContent["proposedWarranty"] = freeWarrantyBox.Text.Trim();

            var option = new JsonObject();
            if (int.TryParse(NormalizeDecimalInput(wDuration.Text), out var dur) && dur is >= 1 and <= 9999)
                option["duration"] = dur;
            if (wUnit.SelectedValue is string unitStr) option["unit"] = unitStr;
            if (wKind.SelectedValue is string gkStr) option["guarantorKind"] = gkStr;
            void SetOpt(string k, string v) { if (!string.IsNullOrWhiteSpace(v)) option[k] = v.Trim(); }
            SetOpt("guarantorName", wName.Text);
            SetOpt("coverage", wCov.Text);
            SetOpt("exclusions", wExc.Text);
            SetOpt("claimProcedure", wClaim.Text);
            SetOpt("startTerms", wStart.Text);
            SetOpt("replacementTerms", wRepl.Text);

            if (option.Count > 0)
            {
                if (wOpts.Count == 0) wOpts.Add(option);
                else wOpts[0] = option;
                liveDraftContent["warrantyOptions"] = wOpts;
            }

            SyncM37FieldsFromLiveDraft();
            Navigate("M37", false);
            dialog.Close();
        };
        ShowReferenceDialog(dialog, "تحرير المواصفات وخيار الضمان", dimOwner: true);
    }

    async Task SaveMerchantLiveDraftAsync()
    {
        if (liveGuard == null || liveApi == null || liveSelectedBranch == null)
        { ShowProductNotice("حفظ المسودة", "الفرع مطلوب", "اختر فرعًا مخولًا أولًا.", "i-alert", "warning"); return; }
        ReadM37FieldsIntoLiveDraft();
        if (string.IsNullOrWhiteSpace(liveDraftContent["brand"]?.ToString()) ||
            string.IsNullOrWhiteSpace(liveDraftContent["model"]?.ToString()) ||
            string.IsNullOrWhiteSpace(liveDraftContent["suggestedTitle"]?.ToString()) ||
            string.IsNullOrWhiteSpace(liveDraftContent["supplyAmount"]?.ToString()) ||
            string.IsNullOrWhiteSpace(liveDraftContent["description"]?.ToString()))
        {
            ShowMerchantSpecsAndWarrantyDialog();
            return;
        }
        var stamp = liveGuard.Capture();
        if (stamp == null) return;
        try
        {
            var payload = (JsonObject)liveDraftContent.DeepClone();
            payload["category"] = "phone";
            payload["condition"] = "new";
            payload["currency"] = "YER";
            var intent = livePendingMerchantWrite ?? (liveEditingDraft == null
                ? CatalogIntents.CreateDraft(liveSelectedBranch.Id, payload)
                : CatalogIntents.UpdateDraft(liveEditingDraft.Id, liveEditingDraft.Version, payload));
            livePendingMerchantWrite = intent;
            var saved = await liveApi.SendDraftAsync(stamp.Session.Token, intent);
            if (!liveGuard.IsCurrent(stamp)) return;
            livePendingMerchantWrite = null;
            liveEditingDraft = saved;
            liveDraftContent = (JsonObject)saved.Content.DeepClone();
            await RefreshMerchantLiveAsync();
            if (!liveGuard.IsCurrent(stamp)) return;
            ShowProductNotice("تم الحفظ", "تم حفظ التعديلات بنجاح",
                $"تم حفظ المسودة «{saved.Title}» (الإصدار v{saved.Version} / المراجعة r{saved.Revision}).", "i-check", "success");
        }
        catch (ApiException ex) when (ex.Status == 409)
        {
            if (!liveGuard.IsCurrent(stamp)) return;
            livePendingMerchantWrite = null;
            liveMerchantConflictMessage = ex.Message;
            var reload = ShowProductNotice("تعارض النسخة", "تنبيه · اختلاف نسخة التزامن",
                "تغيّرت نسخة المسودة على جهاز آخر. هل تريد إعادة تحميل أحدث نسخة؟", "i-alert", "warning", acceptLabel: "إعادة التحميل");
            if (reload && liveGuard.IsCurrent(stamp) && liveEditingDraft != null)
                await OpenMerchantDraftLiveAsync(liveEditingDraft.Id);
        }
        catch (Exception ex)
        {
            if (!liveGuard.IsCurrent(stamp)) return;
            if (liveGuard.HandleDenied(ex, stamp)) return;
            ShowProductNotice("تعذر الحفظ", "حفظ المسودة", ex.Message, "i-alert", "error",
                livePendingMerchantWrite != null ? "تم الاحتفاظ بمفتاح المحاولة لإعادة الإرسال بأمان." : null);
        }
    }

    async Task SubmitMerchantLiveDraftAsync()
    {
        if (liveGuard == null || liveApi == null || liveEditingDraft == null)
        { ShowProductNotice("إرسال للمراجعة", "حفظ المسودة مطلوب", "احفظ المسودة أولًا قبل إرسالها.", "i-alert", "warning"); return; }
        var stamp = liveGuard.Capture();
        if (stamp == null) return;
        try
        {
            var intent = CatalogIntents.SubmitDraft(liveEditingDraft.Id, liveEditingDraft.Version);
            var submitted = await liveApi.SendDraftAsync(stamp.Session.Token, intent);
            if (!liveGuard.IsCurrent(stamp)) return;
            liveEditingDraft = submitted;
            await RefreshMerchantLiveAsync();
            if (!liveGuard.IsCurrent(stamp)) return;
            ShowProductNotice("تم الإرسال", "إرسال المسودة للمراجعة الداخلية",
                "أُرسلت المسودة للمراجعة الداخلية.", "i-send", "success",
                submitted.State == "pending_review" ? "بانتظار المراجعة" : null);
        }
        catch (Exception ex)
        {
            if (!liveGuard.IsCurrent(stamp)) return;
            if (liveGuard.HandleDenied(ex, stamp)) return;
            ShowProductNotice("تعذر الإرسال", "إرسال المسودة للمراجعة الداخلية", ex.Message, "i-alert", "error");
        }
    }

    sealed record CashProduct(string SubmissionId, int OptionIndex, string Title, string UnitAmount, int Available, string Duration, string Unit)
    {
        public string Label => $"{Title} · ضمان {Duration} {(Unit switch { "year" => "سنة", "day" => "يوم", _ => "شهر" })} · {UnitAmount} ر.ي · المتاح {Available}";
    }

    async Task ShowLocalCashSaleAsync()
    {
        if (liveApi == null || liveGuard?.Capture() is not { } stamp || liveSelectedBranch is not { } branch)
        {
            ShowLiveMessage("الفرع", "اختر فرعًا مخولًا أولًا.");
            return;
        }
        JsonObject result;
        try
        {
            result = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "merchant", "pos", "products"]);
        }
        catch (Exception ex)
        {
            if (liveGuard.IsCurrent(stamp) && !liveGuard.HandleDenied(ex, stamp))
                ShowLiveMessage("تعذر فتح نقطة البيع", ex.Message);
            return;
        }
        if (!liveGuard.IsCurrent(stamp)) return;
        var products = result["items"]!.AsArray().OfType<JsonObject>()
            .Where(item => item["branchId"]?.ToString() == branch.Id)
            .Select(item => new CashProduct(item["submissionId"]!.ToString(), item["optionIndex"]!.GetValue<int>(),
                item["title"]!.ToString(), item["unitAmount"]!.ToString(), item["available"]!.GetValue<int>(),
                item["duration"]!.ToString(), item["unit"]!.ToString())).ToList();
        if (products.Count == 0)
        {
            ShowLiveMessage("نقطة البيع", "لا توجد بضاعة معتمدة ومتاحة لهذا الفرع.");
            return;
        }

        var panel = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        var picker = new ComboBox { ItemsSource = products, DisplayMemberPath = nameof(CashProduct.Label), SelectedIndex = 0, Margin = new Thickness(0, 4, 0, 12) };
        var quantity = new TextBox { Text = "1", Padding = new Thickness(8), Margin = new Thickness(0, 4, 0, 12) };
        var commit = new Button { Content = "إتمام البيع النقدي", Background = ColorBrush("#e60022"), Foreground = Brushes.White, Padding = new Thickness(14, 8, 14, 8) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(picker, "الصنف وخيار الضمان");
        System.Windows.Automation.AutomationProperties.SetName(quantity, "الكمية");
        panel.Children.Add(new TextBlock { Text = "الصنف وخيار الضمان" });
        panel.Children.Add(picker);
        panel.Children.Add(new TextBlock { Text = "الكمية" });
        panel.Children.Add(quantity);
        panel.Children.Add(commit);
        panel.Children.Add(status);
        var dialog = new Window
        {
            Owner = this, Title = "إتمام البيع النقدي", Content = panel, Width = 470,
            SizeToContent = SizeToContent.Height, FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        WriteIntent? intent = null;
        commit.Click += async (_, _) =>
        {
            if (!liveGuard.IsCurrent(stamp) || !commit.IsEnabled) return;
            if (intent == null)
            {
                if (picker.SelectedItem is not CashProduct product || !int.TryParse(quantity.Text, out var units) ||
                    units < 1 || units > product.Available)
                {
                    status.Text = "أدخل كمية ضمن المتاح.";
                    return;
                }
                intent = WriteIntent.New("POST", ["v1", "merchant", "pos"], new()
                {
                    ["branchId"] = branch.Id, ["submissionId"] = product.SubmissionId,
                    ["optionIndex"] = product.OptionIndex, ["quantity"] = units
                });
            }
            commit.IsEnabled = picker.IsEnabled = quantity.IsEnabled = false;
            JsonObject invoice;
            try
            {
                invoice = await liveApi.SendJsonAsync(stamp.Session.Token, intent);
            }
            catch (Exception ex)
            {
                if (!liveGuard.IsCurrent(stamp) || liveGuard.HandleDenied(ex, stamp)) return;
                status.Text = ex.Message;
                if (ex is ApiException { Status: >= 400 and < 500 })
                {
                    intent = null;
                    picker.IsEnabled = quantity.IsEnabled = true;
                }
                commit.IsEnabled = true;
                return;
            }
            if (!liveGuard.IsCurrent(stamp)) return;
            dialog.Close();
            await RefreshMerchantLiveAsync();
            if (liveGuard.IsCurrent(stamp)) ShowLocalInvoice(invoice);
        };
        ShowReferenceDialog(dialog);
    }

    async Task ShowLocalSaleHistoryAsync()
    {
        if (liveApi == null || liveGuard?.Capture() is not { } stamp) return;
        try
        {
            var result = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "merchant", "pos"]);
            if (!liveGuard.IsCurrent(stamp)) return;
            var invoices = result["items"]!.AsArray().OfType<JsonObject>().ToArray();
            if (invoices.Length == 0)
            {
                ShowLiveMessage("كشف الفواتير", "لا توجد فواتير بيع لهذا الحساب.");
                return;
            }
            var labels = invoices.ToDictionary(row => $"{row["id"]} · {row["title"]} · {row["total"]} ر.ي");
            DesktopPick("كشف الفواتير", labels.Keys, choice =>
            {
                if (liveGuard.IsCurrent(stamp)) ShowLocalInvoice(labels[choice]);
            });
        }
        catch (Exception ex)
        {
            if (liveGuard.IsCurrent(stamp) && !liveGuard.HandleDenied(ex, stamp))
                ShowLiveMessage("تعذر فتح الفواتير", ex.Message);
        }
    }

    void ShowLocalInvoice(JsonObject invoice)
    {
        var lines = $"فاتورة بيع نقدي\n{invoice["id"]}\n{invoice["createdAt"]}\n" +
            $"الفرع {invoice["branchId"]}\n\n{invoice["title"]}\n" +
            $"الكمية {invoice["quantity"]} × {invoice["unitAmount"]} ر.ي\n" +
            $"الإجمالي {invoice["total"]} ر.ي";
        var panel = new StackPanel { Margin = new Thickness(24), FlowDirection = FlowDirection.RightToLeft };
        panel.Children.Add(new TextBlock { Text = lines, TextWrapping = TextWrapping.Wrap, LineHeight = 24 });
        var print = new Button { Content = "طباعة الفاتورة", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 16, 0, 0) };
        panel.Children.Add(print);
        print.Click += (_, _) =>
        {
            var printer = new PrintDialog();
            if (printer.ShowDialog() != true) return;
            var page = new TextBlock
            {
                FontFamily = arabic, FlowDirection = FlowDirection.RightToLeft, Text = lines,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24), FontSize = 14
            };
            var size = new Size(printer.PrintableAreaWidth, printer.PrintableAreaHeight);
            page.Measure(size);
            page.Arrange(new Rect(size));
            printer.PrintVisual(page, "فاتورة مقطوب");
        };
        ShowReferenceDialog(new Window
        {
            Owner = this, Title = "فاتورة البيع", Content = panel, Width = 420,
            SizeToContent = SizeToContent.Height, FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner
        });
    }

    void ShowQuickPosOrBatchDialog(bool isBatch)
    {
        if (liveGuard == null || liveApi == null || liveSelectedBranch == null)
        { ShowLiveMessage("الفرع", "اختر فرعًا مخولًا أولًا."); return; }
        var root = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        var f1 = new TextBox { Margin = new Thickness(0, 4, 0, 10), Padding = new Thickness(8, 6, 8, 6) };
        var f2 = new TextBox { Margin = new Thickness(0, 4, 0, 10), Padding = new Thickness(8, 6, 8, 6), Text = isBatch ? "INV-01" : "1" };
        var f3 = new TextBox { Margin = new Thickness(0, 4, 0, 10), Padding = new Thickness(8, 6, 8, 6), Text = isBatch ? "10" : "5000" };
        var f4 = new TextBox { Margin = new Thickness(0, 4, 0, 10), Padding = new Thickness(8, 6, 8, 6), Text = isBatch ? "45000" : "" };
        root.Children.Add(new TextBlock { Text = isBatch ? "اسم المورد" : "اسم الصنف" });
        root.Children.Add(f1);
        root.Children.Add(new TextBlock { Text = isBatch ? "رقم الفاتورة" : "الكمية" });
        root.Children.Add(f2);
        root.Children.Add(new TextBlock { Text = isBatch ? "الكمية" : "سعر الوحدة (ر.ي)" });
        root.Children.Add(f3);
        if (isBatch) { root.Children.Add(new TextBlock { Text = "تكلفة الوحدة (ر.ي)" }); root.Children.Add(f4); }
        var saveBtn = new Button { Content = "حفظ فعلي", Background = ColorBrush("#e60022"), Foreground = Brushes.White, Padding = new Thickness(14, 8, 14, 8) };
        root.Children.Add(saveBtn);
        var dlg = new Window
        {
            Owner = this, Title = isBatch ? "تسجيل دفعة شراء" : "تسجيل عملية بيع POS",
            Content = root, Width = 400, SizeToContent = SizeToContent.Height, FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        saveBtn.Click += async (_, _) =>
        {
            var stamp = liveGuard.Capture();
            if (stamp == null) return;
            try
            {
                var intent = isBatch
                    ? CatalogIntents.CreateMerchantBatch(liveSelectedBranch.Id, f1.Text, f2.Text, int.Parse(f3.Text.Trim()), f4.Text.Trim())
                    : CatalogIntents.CreateMerchantPos(liveSelectedBranch.Id, f1.Text, int.Parse(f2.Text.Trim()), f3.Text.Trim());
                await liveApi.SendJsonAsync(stamp.Session.Token, intent);
                await RefreshMerchantLiveAsync();
                dlg.Close();
            }
            catch (Exception ex) { ShowLiveMessage("تعذر الحفظ", ex.Message); }
        };
        ShowReferenceDialog(dlg);
    }
#endif
}
