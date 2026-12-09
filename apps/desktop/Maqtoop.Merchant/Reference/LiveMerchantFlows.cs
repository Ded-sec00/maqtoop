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
            try
            {
                var ordJson = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "merchant", "orders"]);
                if (liveGuard.IsCurrent(stamp) && ordJson["items"] is JsonArray ordArr)
                {
                    liveMerchantOrders.Clear();
                    foreach (var n in ordArr) if (n is JsonObject obj) liveMerchantOrders.Add((JsonObject)obj.DeepClone());
                }
                var posJson = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "merchant", "pos"]);
                if (liveGuard.IsCurrent(stamp) && posJson["items"] is JsonArray posArr)
                {
                    liveMerchantPos.Clear();
                    foreach (var n in posArr) if (n is JsonObject obj) liveMerchantPos.Add((JsonObject)obj.DeepClone());
                }
                var batJson = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "merchant", "batches"]);
                if (liveGuard.IsCurrent(stamp) && batJson["items"] is JsonArray batArr)
                {
                    liveMerchantBatches.Clear();
                    foreach (var n in batArr) if (n is JsonObject obj) liveMerchantBatches.Add((JsonObject)obj.DeepClone());
                }
            }
            catch { }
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
            if (label is "فرع حدة" or "فرع السبعين" or "فتح الفرع" or "كل الفروع")
            {
                if (liveBranches.Count == 0)
                {
                    ShowLiveMessage("الفروع المخولة", "لا توجد فروع مخوّلة لهذا الحساب بعد. راجع الإدارة لمنح التفويض.");
                    return true;
                }
                if (liveBranches.Count == 1 || label == "فتح الفرع")
                {
                    liveSelectedBranch ??= liveBranches[0];
                    _ = RefreshMerchantLiveAndOpenM20Async();
                    return true;
                }
                DesktopPick("اختر الفرع المخول", liveBranches.Select(b => b.Label), chosen =>
                {
                    liveSelectedBranch = liveBranches.FirstOrDefault(b => b.Label == chosen) ?? liveBranches[0];
                    _ = RefreshMerchantLiveAndOpenM20Async();
                });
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
        if (current == "M17" && (label.Contains("بيع") || label.Contains("حفظ") || label.Contains("إضافة")))
        {
            ShowQuickPosOrBatchDialog(isBatch: false);
            return true;
        }
        if (current == "M26" && (label.Contains("شراء") || label.Contains("دفعة") || label.Contains("إضافة")))
        {
            ShowQuickPosOrBatchDialog(isBatch: true);
            return true;
        }
        if (current == "M37")
        {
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
                ShowLiveMessage("مساعد المحتوى", "أدخل المواصفات والضمان يدويًا أو استعمل تحرير المواصفات وخيارات الضمان.");
                return true;
            }
        }
        return false;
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
        var stamp = liveGuard.Capture();
        if (stamp == null || !await liveGuard.RevalidateAsync()) { ShowLiveMessage("انتهت الصلاحية", "تعذر التحقق من الجلسة."); return; }
        try
        {
            var bytes = await File.ReadAllBytesAsync(picker.FileName);
            var ct = bytes.Length >= 8 && bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71 ? "image/png"
                : bytes.Length >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255 ? "image/jpeg" : "";
            if (ct == "" || bytes.Length > 5 * 1024 * 1024)
            { ShowLiveMessage("صيغة غير مدعومة", "اختر صورة PNG أو JPEG بحجم 5 MiB أو أقل."); return; }
            var intent = new UploadIntent(bytes, ct, liveSelectedBranch.Id);
            var assetId = await liveApi.UploadImageAsync(stamp.Session.Token, intent);
            var ids = liveDraftContent["mediaAssetIds"] as JsonArray ?? new JsonArray();
            ids.Add(assetId);
            liveDraftContent["mediaAssetIds"] = ids;
            liveDraftImages[assetId] = ImageUtil.FromBytes(bytes);
            merchantImage = LoadFrozenBitmapImage(bytes);
            Navigate("M37", false);
            ShowLiveMessage("تم رفع الصورة", "تم رفع الصورة الخاصة إلى الخادم. احفظ المسودة لربطها بها.");
        }
        catch (Exception ex) { ShowLiveMessage("تعذر رفع الصورة", ex.Message); }
    }

    void ShowMerchantSpecsAndWarrantyDialog()
    {
        ReadM37FieldsIntoLiveDraft();
        var root = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        root.Children.Add(new TextBlock { Text = "بيانات الجوال وخيارات الضمان", FontWeight = FontWeights.Bold, FontSize = 15, Margin = new Thickness(0, 0, 0, 8) });

        TextBox AddInput(string label, string value, bool multiline = false, bool ltr = false)
        {
            root.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = ColorBrush("#535761") });
            var tb = new TextBox
            {
                Text = value, Padding = new Thickness(6), Margin = new Thickness(0, 2, 0, 8),
                AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                MinHeight = multiline ? 54 : 28, FlowDirection = ltr ? FlowDirection.LeftToRight : FlowDirection.RightToLeft
            };
            root.Children.Add(tb);
            return tb;
        }

        var titleBox = AddInput("عنوان المنتج المقترح:", liveDraftContent["suggestedTitle"]?.ToString() ?? "");
        var brandBox = AddInput("الماركة:", liveDraftContent["brand"]?.ToString() ?? "");
        var modelBox = AddInput("الموديل:", liveDraftContent["model"]?.ToString() ?? "");
        var storageBox = AddInput("السعة (GB):", liveDraftContent["storageGb"]?.ToString() ?? "128", ltr: true);
        var ramBox = AddInput("الذاكرة (GB):", liveDraftContent["ramGb"]?.ToString() ?? "8", ltr: true);
        var colorBox = AddInput("اللون:", liveDraftContent["color"]?.ToString() ?? "");
        var supplyBox = AddInput("سعر التوريد المقترح (YER):", liveDraftContent["supplyAmount"]?.ToString() ?? "", ltr: true);
        var qtyBox = AddInput("الكمية المقترحة:", liveDraftContent["initialQuantity"]?.ToString() ?? "1", ltr: true);
        var descBox = AddInput("الوصف:", liveDraftContent["description"]?.ToString() ?? "", multiline: true);
        var freeWarrantyBox = AddInput("ملاحظة الضمان النصية (اختياري):", liveDraftContent["proposedWarranty"]?.ToString() ?? "", multiline: true);

        root.Children.Add(new TextBlock { Text = "خيار الضمان المهيكل (حتى 12 خيارًا):", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 10, 0, 6) });
        var wOpts = liveDraftContent["warrantyOptions"] as JsonArray ?? new JsonArray();
        var w0 = wOpts.Count > 0 && wOpts[0] is JsonObject jo ? jo : new JsonObject();
        var wDuration = AddInput("مدة الضمان (عدد صحيح 1..9999):", w0["duration"]?.ToString() ?? "12", ltr: true);
        var wUnit = new ComboBox { ItemsSource = new[] { "month", "year", "day" }, SelectedItem = w0["unit"]?.ToString() is { Length: > 0 } u ? u : "month", Margin = new Thickness(0, 2, 0, 8) };
        root.Children.Add(new TextBlock { Text = "وحدة المدة (day/month/year):", FontSize = 11 }); root.Children.Add(wUnit);
        var wKind = new ComboBox { ItemsSource = new[] { "supplier", "agent", "manufacturer", "other" }, SelectedItem = w0["guarantorKind"]?.ToString() is { Length: > 0 } gk ? gk : "supplier", Margin = new Thickness(0, 2, 0, 8) };
        root.Children.Add(new TextBlock { Text = "صفة الضامن:", FontSize = 11 }); root.Children.Add(wKind);
        var wName = AddInput("اسم الضامن الفعلي (خاص بالمراجعة):", w0["guarantorName"]?.ToString() ?? "");
        var wCov = AddInput("ما يشمله الضمان:", w0["coverage"]?.ToString() ?? "", multiline: true);
        var wExc = AddInput("الاستثناءات (أو تصريح بعدم وجود استثناءات):", w0["exclusions"]?.ToString() ?? "", multiline: true);
        var wClaim = AddInput("إجراءات المطالبة والأدلة عبر مقطوب:", w0["claimProcedure"]?.ToString() ?? "", multiline: true);
        var wStart = AddInput("متى تبدأ مدة الضمان:", w0["startTerms"]?.ToString() ?? "");
        var wRepl = AddInput("شروط الجهاز البديل:", w0["replacementTerms"]?.ToString() ?? "");

        var err = new TextBlock { Foreground = ColorBrush("#ab142a"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
        var applyBtn = new Button { Content = "اعتماد الحقول في المسودة", Padding = new Thickness(14, 8, 14, 8), Background = ColorBrush("#e60022"), Foreground = Brushes.White };
        root.Children.Add(err); root.Children.Add(applyBtn);

        var dialog = new Window
        {
            Owner = this, Title = "تحرير المواصفات وخيار الضمان", Content = new ScrollViewer { Content = root },
            Width = 540, Height = 700, FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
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
            if (wUnit.SelectedItem is string unitStr) option["unit"] = unitStr;
            if (wKind.SelectedItem is string gkStr) option["guarantorKind"] = gkStr;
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
        ShowReferenceDialog(dialog);
    }

    async Task SaveMerchantLiveDraftAsync()
    {
        if (liveGuard == null || liveApi == null || liveSelectedBranch == null)
        { ShowLiveMessage("حفظ المسودة", "اختر فرعًا مخولًا أولًا."); return; }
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
            ShowLiveMessage("تم الحفظ", $"تم حفظ المسودة «{saved.Title}» (الإصدار v{saved.Version} / المراجعة r{saved.Revision}).");
        }
        catch (ApiException ex) when (ex.Status == 409)
        {
            if (!liveGuard.IsCurrent(stamp)) return;
            livePendingMerchantWrite = null;
            liveMerchantConflictMessage = ex.Message;
            var reload = ShowReferencePrompt(this, "تعارض النسخة", "تغيّرت نسخة المسودة على جهاز آخر. هل تريد إعادة تحميل أحدث نسخة؟", "إعادة التحميل");
            if (reload && liveGuard.IsCurrent(stamp) && liveEditingDraft != null)
                await OpenMerchantDraftLiveAsync(liveEditingDraft.Id);
        }
        catch (Exception ex)
        {
            if (!liveGuard.IsCurrent(stamp)) return;
            if (liveGuard.HandleDenied(ex, stamp)) return;
            ShowLiveMessage("تعذر الحفظ", ex.Message + (livePendingMerchantWrite != null ? "\nتم الاحتفاظ بمفتاح المحاولة لإعادة الإرسال بأمان." : ""));
        }
    }

    async Task SubmitMerchantLiveDraftAsync()
    {
        if (liveGuard == null || liveApi == null || liveEditingDraft == null)
        { ShowLiveMessage("إرسال للمراجعة", "احفظ المسودة أولًا قبل إرسالها."); return; }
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
            ShowLiveMessage("تم الإرسال", $"أُرسلت المسودة للمراجعة الداخلية (الحالة: {submitted.State}).");
        }
        catch (Exception ex)
        {
            if (!liveGuard.IsCurrent(stamp)) return;
            if (liveGuard.HandleDenied(ex, stamp)) return;
            ShowLiveMessage("تعذر الإرسال", ex.Message);
        }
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
