using System.Windows.Automation;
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
            var branches=page.Items.ToList();
            var branchCursors=new HashSet<string>();
            while(page.HasMore)
            {
                if(page.NextCursor is not {} cursor || !branchCursors.Add(cursor))
                    throw new InvalidOperationException("تعذّر إكمال قائمة الفروع. حدّث البيانات وأعد المحاولة.");
                page=await liveApi.GetMerchantBranchesAsync(stamp.Session.Token,cursor:cursor);
                if(!liveGuard.IsCurrent(stamp))return;
                branches.AddRange(page.Items);
            }
            liveBranches.Clear();
            liveBranches.AddRange(branches.DistinctBy(b=>b.Id));
            if(liveSelectedBranch is {} activeBranch)
            {
                liveSelectedBranch=liveBranches.FirstOrDefault(b=>b.Id==activeBranch.Id);
                if(liveSelectedBranch==null)ClearMerchantBranchContext();
            }
            if (liveSelectedBranch == null && liveBranches.Count > 0)
                liveSelectedBranch = liveBranches[0];
            if (liveSelectedBranch != null)
            {
                var drafts = await liveApi.ListDraftsAsync(stamp.Session.Token, "merchant",
                    new DraftFilter(BranchId: liveSelectedBranch.Id, Limit: 50));
                if (!liveGuard.IsCurrent(stamp)) return;
                var allDrafts=drafts.Items.ToList();
                var cursors=new HashSet<string>();
                while(drafts.HasMore && drafts.NextCursor is { } cursor && cursors.Add(cursor))
                {
                    drafts=await liveApi.ListDraftsAsync(stamp.Session.Token,"merchant",new DraftFilter(BranchId:liveSelectedBranch.Id,Limit:50),cursor);
                    if(!liveGuard.IsCurrent(stamp))return;
                    allDrafts.AddRange(drafts.Items);
                }
                liveMerchantDrafts.Clear();liveMerchantDrafts.AddRange(allDrafts.DistinctBy(d=>d.Id));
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
            var inventoryBranch=liveSelectedBranch?.Id;
            saleAvailability=null;
            inventory=null;
            if(inventoryBranch!=null)
            {
                try
                {
                    var snapshot=await liveApi.GetJsonAsync(stamp.Session.Token,["v1","merchant","inventory",inventoryBranch]);
                    if(!liveGuard.IsCurrent(stamp) || liveSelectedBranch?.Id!=inventoryBranch)return;
                    inventory=snapshot;
                }
                catch(Exception ex){if(liveGuard.HandleDenied(ex,stamp) || !liveGuard.IsCurrent(stamp))return;}
            }
            if(localDemoMode && inventoryBranch!=null && inventory!=null)
            {
                try
                {
                    var response=await liveApi.GetJsonAsync(stamp.Session.Token,["v1","merchant","pos","products"]);
                    if(!liveGuard.IsCurrent(stamp) || liveSelectedBranch?.Id!=inventoryBranch)return;
                    var rows=response["items"]!.AsArray().OfType<JsonObject>()
                        .Where(row=>Cell(row,"branchId")==inventoryBranch).ToArray();
                    saleAvailability=(inventoryBranch,rows);
                }
                catch(Exception ex){if(liveGuard.HandleDenied(ex,stamp) || !liveGuard.IsCurrent(stamp))return;}
            }
            merchantOps=null;
            if(inventoryBranch!=null)
            {
                try
                {
                    var records=await liveApi.GetJsonAsync(stamp.Session.Token,["v1","merchant","operations",inventoryBranch]);
                    if(!liveGuard.IsCurrent(stamp) || liveSelectedBranch?.Id!=inventoryBranch)return;
                    merchantOps=records;
                }
                catch(Exception ex){if(liveGuard.HandleDenied(ex,stamp) || !liveGuard.IsCurrent(stamp))return;}
            }
            LoadBranchRecords();
            trade.LoadFailed=false;
            if (IsTradePage(current) || IsMerchantRegister(current) || current is "M16" or "M37" or "M29" or "M33") Navigate(current, false);
        }
        catch (Exception ex)
        {
            if (liveGuard.HandleDenied(ex, stamp)) return;
            if (liveGuard.IsCurrent(stamp) && (IsTradePage(current) || IsMerchantRegister(current)))
            {
                trade.LoadFailed=true;
                Navigate(current,false);
            }
            activity.Text = Maqtoop.Desktop.Core.OperatorMessage.For(ex);
        }
    }

    bool HandleLiveMerchantAction(JsonElement node, string label)
    {
        if (current == "M31" && label == "جاهز للاستلام") { Navigate("M43"); return true; }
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
        if (current == "M17" && label == "كشف الفواتير")
        {
            Navigate("M44");
            return true;
        }
        if (current == "M17" && (label == "أضف إلى الفاتورة" || label.Contains("بيع") || label.Contains("حفظ") || label.Contains("إضافة")))
        {
            if (localDemoMode) _ = RunLiveActionAsync(ShowLocalCashSaleAsync);
            else ShowQuickPosOrBatchDialog(isBatch: false);
            return true;
        }
        if (current == "M26" && label == "فاتورة شراء") { Navigate("M51"); return true; }
        if (current == "M26" && label == "تقرير الأرباح") { Navigate("M57"); return true; }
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
                ReadM37FieldsIntoLiveDraft();
                var name=liveDraftContent["suggestedTitle"]?.ToString()?.Trim();
                if(string.IsNullOrWhiteSpace(name))
                {
                    FocusMerchantControl("الاسم");
                    ShowProductNotice("أدخل اسم المنتج","اقتراح وصف","اكتب اسم المنتج أولًا لتكوين وصف من مواصفاته.","i-alert","warning");
                    return true;
                }
                var parts=new List<string>{name};
                foreach(var (key,caption) in new[]{("color","اللون"),("storageGb","التخزين بالجيجابايت"),("ramGb","الذاكرة بالجيجابايت"),("proposedWarranty","الضمان")})
                    if(liveDraftContent[key]?.ToString()?.Trim() is { Length: >0 } value) parts.Add($"{caption} {value}");
                var suggestion=string.Join("، ",parts)+"." ;
                if(ShowProductNotice("اقتراح وصف","راجع المعلومات قبل استبدال الوصف",suggestion,"i-spark","info",
                    "هذا الوصف مستمد من الحقول الحالية. تأكد من السعة والذاكرة قبل الاعتماد.","استخدام الوصف") && liveGuard?.IsActive==true)
                {
                    liveDraftContent["description"]=suggestion;
                    livePendingMerchantWrite=null;
                    SyncM37FieldsFromLiveDraft();
                    Navigate("M37",false);
                }
                return true;
            }
        }
        return false;
    }

    void RenderMerchantLiveEmptyPanels()
    {
        switch (current)
        {
            case "M17":
                AddPanel("ابدأ عملية بيع لإضافة أصناف إلى الفاتورة.", 21, 205, 350);
                break;
            case "M31":
                AddPanel(liveMerchantOrders.Count == 0 ? "لا توجد حصص مسجلة لهذا الفرع." : "اختر حصة من القائمة واضغط الإجراء المطلوب.", 400, 331, 515);
                AddPanel("تظهر أحداث التسليم عند توفر سجل تنفيذ مرتبط.", 21, 331, 350);
                break;
            case "M39":
                AddPanel("عرض الرصيد وطلبات السحب بانتظار ربط دفتر الحسابات.", 21, 210, 894);
                break;
        }

        void AddPanel(string message, double left, double top, double width)
        {
            var label = DashboardText(message, 12, false, "#58677D");
            label.FlowDirection = FlowDirection.RightToLeft;
            label.TextWrapping = TextWrapping.Wrap;
            var panel = MerchantWorkspaceCard(label);
            panel.Width = width;
            Canvas.SetLeft(panel, left);
            Canvas.SetTop(panel, top);
            canvas.Children.Add(panel);
        }
    }

    void RenderMerchantSettings()
    {
        if (liveGuard?.Current is not { } session || liveApi is not { } api) return;
        RenderDashboardHeader();
        var content = new StackPanel { FlowDirection = FlowDirection.RightToLeft };
        content.Children.Add(DashboardText("الإعدادات", 25, bold: true));
        content.Children.Add(DashboardText("إعداد التكامل وأرشيف التاجر", 12, false, "#58677D"));

        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        content.Children.Add(new Border
        {
            BorderBrush = ColorBrush("#E2E6EC"), BorderThickness = new Thickness(0, 0, 0, 1), Child = tabs
        });

        var connection = new DockPanel { LastChildFill = true, MinHeight = 66 };
        var connectionInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var result = DashboardText("بانتظار فحص الاتصال", 10, false, "#58677D");
        var identity = SettingsHeading("اتصال مقطوب", $"الحساب · {session.LoginName}", "i-store", true);
        connectionInfo.Children.Add(identity);
        var connectionState = new Border
        {
            Margin = new Thickness(46, 2, 0, 0), Padding = new Thickness(6, 0, 6, 0),
            CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left, Child = result
        };
        connectionInfo.Children.Add(connectionState);
        DockPanel.SetDock(connectionInfo, Dock.Left);
        connection.Children.Add(connectionInfo);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        connection.Children.Add(actions);
        var test = SettingsAction("فحص الاتصال", "i-sync", true);
        test.Click += async (_, _) =>
        {
            if (liveGuard?.Capture() is not { } stamp || !ReferenceEquals(stamp.Session, session)) return;
            test.IsEnabled = false;
            result.Foreground = ColorBrush("#58677D");
            connectionState.Background = Brushes.Transparent;
            result.Text = "جارٍ فحص الاتصال…";
            try
            {
                var page = await api.GetMerchantBranchesAsync(stamp.Session.Token);
                if (liveGuard.IsCurrent(stamp))
                {
                    result.Text = "● متصل بالخادم";
                    result.Foreground = ColorBrush("#087140");
                    connectionState.Background = ColorBrush("#DBF7E8");
                    result.ToolTip = string.Join("، ", page.Items.Select(branch => branch.Label));
                }
            }
            catch (Exception ex)
            {
                if (!liveGuard.HandleDenied(ex, stamp) && liveGuard.IsCurrent(stamp))
                    result.Text = "تعذر الاتصال بخادم مقطوب. أعد المحاولة.";
            }
            finally { test.IsEnabled = true; }
        };
        var account = SettingsAction("إدارة الجلسة", "i-user");
        void OpenAccount()
        {
            if (liveGuard?.Capture() is { } stamp && ReferenceEquals(stamp.Session, session)) ShowMerchantAccount(stamp);
        }
        account.Click += (_, _) => OpenAccount();
        var notices = SettingsAction("فتح مركز الإشعارات", "i-bell");
        notices.Click += (_, _) => Navigate(MerchantNoticesScreen);
        var employees = SettingsAction("الفروع والموظفون", "i-users");
        employees.Click += (_, _) => Navigate("M29");
        foreach (var button in new[] { employees, notices, account, test }) actions.Children.Add(button);

        content.Children.Add(MerchantWorkspaceCard(connection));
        var sections = new StackPanel();
        content.Children.Add(sections);
        var (settings, archive) = AddMerchantWorkspaceSections(sections);
        var integrationLabel = DashboardText("تكامل النظام والربط", 11, true);
        var archiveLabel = DashboardText("أرشيف التاجر", 11, true);
        Border integrationTab = null!, archiveTab = null!;
        void SelectSection(bool showArchive)
        {
            settings.Visibility = showArchive ? Visibility.Collapsed : Visibility.Visible;
            archive.Visibility = showArchive ? Visibility.Visible : Visibility.Collapsed;
            foreach (var (tab, text, active) in new[] { (integrationTab, integrationLabel, !showArchive), (archiveTab, archiveLabel, showArchive) })
            {
                tab.BorderBrush = active ? ColorBrush("#E60022") : Brushes.Transparent;
                tab.Background = active ? ColorBrush("#F2F3F6") : Brushes.Transparent;
                text.Foreground = ColorBrush(active ? "#C40024" : "#394558");
            }
        }
        integrationTab = AddTab(integrationLabel, () => SelectSection(false));
        AddTab(DashboardText("إدارة الجلسة", 11, true), OpenAccount);
        AddTab(DashboardText("الفروع والموظفون", 11, true), () => Navigate("M29"));
        AddTab(DashboardText("مركز الإشعارات", 11, true), () => Navigate(MerchantNoticesScreen));
        archiveTab = AddTab(archiveLabel, () => SelectSection(true));
        SelectSection(false);
        MountMerchantWorkspace(content);
        content.Loaded += (_, _) => test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Border AddTab(TextBlock text, Action activate)
        {
            var button = new Button
            {
                Content = text, Padding = new Thickness(13, 5, 13, 5),
                BorderThickness = new Thickness(0), Background = Brushes.Transparent, MinHeight = 28
            };
            AutomationProperties.SetName(button, text.Text);
            button.Click += (_, _) => activate();
            var tab = new Border { BorderThickness = new Thickness(0, 0, 0, 2), Child = button };
            tabs.Children.Add(tab);
            return tab;
        }
    }

    bool CanLeaveMerchantBranch()
    {
        if(livePendingMerchantWrite!=null)
        {
            ShowLiveMessage("تغيير الفرع","تحقق من نتيجة حفظ المسودة قبل تغيير الفرع.");
            return false;
        }
        if(trade.Serials.Count==0 && !trade.CountInputs.Values.Any(v=>v is not ("0" or ""))
            && trade.PurchaseName+trade.PurchaseRef+trade.Product+trade.Quantity+trade.Cost+trade.Issue+trade.ReturnSerial+trade.ShiftNote=="")return true;
        return ShowReferencePrompt(this,"تغيير الفرع","سيؤدي تغيير الفرع إلى مسح مسودات الجلسة غير المحفوظة. هل تريد المتابعة؟","تغيير الفرع");
    }

    void ClearMerchantBranchContext()
    {
        liveMerchantDrafts.Clear();
        desktopFilters.Clear();desktopQueries.Clear();desktopPages.Clear();desktopTabs.Clear();
        merchantFilters.Clear();
        edits.Clear();history.Clear();referenceTables.Clear();selectedReferenceRow=null;
        liveEditingDraft=null;liveDraftContent=new();liveDraftImages.Clear();merchantImage=null;
        liveMerchantConflictMessage=null;livePendingMerchantWrite=null;
        liveSavedMerchantPayloadJson=null;liveMerchantPriceError=null;
        merchantOps=null;saleAvailability=null;inventory=null;stockBatch=stockNotice="";
        trade=new();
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
        if(liveSelectedBranch?.Id!=authorized.Id)
        {
            if(!CanLeaveMerchantBranch()) return;
            ClearMerchantBranchContext();
            liveSelectedBranch=authorized;
            Navigate(current,false);
        }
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
            ShowLiveMessage("الفرع", "اختر فرعًا من لوحة التاجر أولًا. إن لم تجد فرعك اطلب من المسؤول تفويض حسابك عليه.");
            return;
        }
        liveEditingDraft = null;
        livePendingMerchantWrite = null;
        liveMerchantConflictMessage = null;
        liveMerchantPriceError = null;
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
        liveSavedMerchantPayloadJson = CanonicalDraftPayload(liveDraftContent);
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
            var source=current;
            var fresh = await liveApi.GetDraftAsync(stamp.Session.Token, "merchant", draftId);
            if (!liveGuard.IsCurrent(stamp) || source!=current || fresh.BranchId!=liveSelectedBranch?.Id) return;
            liveEditingDraft = fresh;
            liveDraftContent = (JsonObject)fresh.Content.DeepClone();
            livePendingMerchantWrite = null;
            liveMerchantConflictMessage = null;
            liveMerchantPriceError = null;
            liveDraftImages.Clear();
            merchantImage = null;
            foreach (var assetId in fresh.MediaIds)
            {
                var bytes = await liveApi.GetImageAsync(stamp.Session.Token, "merchant", assetId);
                if (!liveGuard.IsCurrent(stamp) || source!=current || fresh.BranchId!=liveSelectedBranch?.Id || liveEditingDraft?.Id!=fresh.Id) return;
                liveDraftImages[assetId] = ImageUtil.FromBytes(bytes);
                merchantImage ??= liveDraftImages[assetId];
            }
            liveSavedMerchantPayloadJson = CanonicalDraftPayload(liveDraftContent);
            SyncM37FieldsFromLiveDraft();
            Navigate("M37", true);
        }
        catch (Exception ex)
        {
            if (liveGuard.HandleDenied(ex, stamp)) return;
            ShowLiveMessage("تعذر فتح المسودة", Maqtoop.Desktop.Core.OperatorMessage.For(ex));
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

    static string CanonicalDraftPayload(JsonObject content)
    {
        var copy = (JsonObject)content.DeepClone();
        copy["category"] = "phone";
        copy["condition"] = "new";
        copy["currency"] = "YER";
        var sorted = new JsonObject();
        foreach (var kv in copy.OrderBy(k => k.Key, StringComparer.Ordinal))
            sorted[kv.Key] = kv.Value?.DeepClone();
        return sorted.ToJsonString();
    }

    void ReadM37FieldsIntoLiveDraft()
    {
        if (current != "M37") return;
        liveMerchantPriceError = null;
        var screen = MerchantScreen("M37");
        foreach (var node in screen.GetProperty("layers").EnumerateArray().Where(n => Text(n, "kind") == "field"))
        {
            var lbl = Text(node, "fieldLabel");
            var key = $"M37:{Number(node, "id")}";
            if (!edits.TryGetValue(key, out var val)) continue;
            if (lbl == "الاسم") liveDraftContent["suggestedTitle"] = val.Trim();
            else if (lbl == "سعر التاجر")
            {
                if (TryParsePositiveAmount(val, out var amt)) liveDraftContent["supplyAmount"] = amt;
                else
                {
                    liveDraftContent["supplyAmount"] = "";
                    if (!string.IsNullOrWhiteSpace(val))
                        liveMerchantPriceError = "أدخل سعر تاجر موجبًا وصالحًا بالريال اليمني دون رموز غير صالحة.";
                }
            }
            else if (lbl == "لون المتغير") liveDraftContent["color"] = val.Trim();
            else if (lbl == "الوصف") liveDraftContent["description"] = val.Trim();
        }
    }

    async Task PickAndUploadLiveImageAsync()
    {
        if (liveGuard == null || liveApi == null || liveSelectedBranch == null) return;
        if (!await liveGuard.RevalidateAsync() && !liveGuard.IsActive) return;
        var picker = new OpenFileDialog { Title = "اختيار صورة المنتج الخاصة", Filter = "صور PNG وJPEG|*.png;*.jpg;*.jpeg" };
        var path = picker.ShowDialog(this)==true ? picker.FileName : null;
        if (!string.IsNullOrWhiteSpace(path)) await UploadLiveProductImageAsync(path);
    }

    async Task UploadLiveProductImageAsync(string path)
    {
        if (liveGuard == null || liveApi == null || liveSelectedBranch == null) return;
        ReadM37FieldsIntoLiveDraft();
        var targetBranch = liveSelectedBranch.Id;
        var targetDraft = liveDraftContent;
        if (targetDraft["mediaAssetIds"] is JsonArray {Count: >=10})
        { ShowProductNotice("الحد الأقصى للصور", "صورة المنتج", "يمكن ربط عشر صور فقط. احذف صورة قبل إضافة أخرى.", "i-alert", "warning"); return; }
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
            BitmapSource preview;
            try { preview = ImageUtil.FromBytes(bytes); }
            catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException or System.IO.FileFormatException)
            {
                ShowProductNotice("صيغة غير مدعومة", "صورة المنتج", "تعذرت قراءة الصورة. اختر ملف PNG أو JPEG صالحًا بأبعاد أصغر.", "i-alert", "warning");
                return;
            }
            var intent = new UploadIntent(bytes, ct, targetBranch);
            var assetId = await liveApi.UploadImageAsync(stamp.Session.Token, intent);
            if (!liveGuard.IsCurrent(stamp)) return;
            if (targetBranch!=liveSelectedBranch?.Id || !ReferenceEquals(targetDraft,liveDraftContent) || current!="M37") return;
            var ids = liveDraftContent["mediaAssetIds"] as JsonArray ?? new JsonArray();
            if (ids.Count >= 10)
            { ShowProductNotice("الحد الأقصى للصور", "صورة المنتج", "يُسمح بحد أقصى 10 صور لكل مسودة.", "i-alert", "warning"); return; }
            ids.Add(assetId);
            liveDraftContent["mediaAssetIds"] = ids;
            liveDraftImages[assetId] = preview;
            merchantImage = liveDraftImages[assetId];
            livePendingMerchantWrite = null;
            Navigate("M37", false);
            ShowProductNotice("تم رفع الصورة", "صورة المنتج", "تعرض المعاينة آخر صورة أضفتها. تبقى الصورة الأولى هي الرئيسية. احفظ المسودة لتثبيت التغييرات.", "i-check", "success");
        }
        catch (Exception ex)
        {
            if (liveGuard.IsCurrent(stamp) && !liveGuard.HandleDenied(ex, stamp))
                ShowProductNotice("تعذر رفع الصورة", "صورة المنتج", "تحقق من إمكانية فتح الملف ومن الاتصال، ثم أعد المحاولة. لم تُضف الصورة.", "i-alert", "error");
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
        panel.Children.Add(new TextBlock { Text = "وصف المنتج", FontWeight = FontWeights.Bold });
        panel.Children.Add(description);

        var pendingIds=(liveDraftContent["mediaAssetIds"] as JsonArray)?.Select(x=>x?.ToString()??"").Where(x=>x.Length>0).ToList() ?? [];
        var galleryHeader = new TextBlock { Text = $"الصور الخاصة المرفقة ({pendingIds.Count}/10):", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 6) };
        var galleryWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        void RebuildGallery()
        {
            galleryHeader.Text = $"الصور الخاصة المرفقة ({pendingIds.Count}/10):";
            galleryWrap.Children.Clear();
            var ids = pendingIds.ToArray();
            if (ids.Length == 0)
            {
                galleryWrap.Children.Add(new TextBlock { Text = "لا توجد صور مرفقة حاليًا.", Foreground = ColorBrush("#58677D") });
                return;
            }
            foreach (var assetId in ids)
            {
                if (!liveDraftImages.TryGetValue(assetId, out var bmp)) continue;
                var card = new StackPanel { Width = 128, Margin = new Thickness(0, 0, 8, 8) };
                card.Children.Add(new Image { Source = bmp, Width = 120, Height = 90, Stretch = Stretch.Uniform });
                var main=ProductAction(ids[0]==assetId?"الرئيسية":"تعيين رئيسية",false);
                main.IsEnabled=ids[0]!=assetId;
                main.Click+=(_,_)=>{pendingIds.Remove(assetId);pendingIds.Insert(0,assetId);RebuildGallery();};
                card.Children.Add(main);
                var delBtn = ProductAction("حذف الصورة", false);
                delBtn.Margin = new Thickness(0, 4, 0, 0);
                delBtn.Click += (_, _) =>
                {
                    pendingIds.Remove(assetId);
                    RebuildGallery();
                };
                card.Children.Add(delBtn);
                galleryWrap.Children.Add(new Border
                {
                    BorderBrush = ColorBrush("#E7E8EC"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(6), Margin = new Thickness(0, 0, 8, 8), Child = card
                });
            }
        }
        RebuildGallery();
        panel.Children.Add(galleryHeader);
        panel.Children.Add(galleryWrap);

        var apply = ProductAction("اعتماد الصور والوصف", true);
        var upload = ProductAction("اعتماد وإضافة صورة", false);
        var actionsRow = new WrapPanel();
        actionsRow.Children.Add(apply);
        upload.Margin = new Thickness(8, 0, 0, 0);
        actionsRow.Children.Add(upload);
        panel.Children.Add(actionsRow);
        var dialog = new Window
        {
            Owner = this, Title = "الصور والوصف",
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            Width = 540, Height = 560, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        void Apply()
        {
            if (liveGuard?.IsActive != true) return;
            foreach(var id in liveDraftImages.Keys.Except(pendingIds).ToArray()) liveDraftImages.Remove(id);
            liveDraftContent["mediaAssetIds"]=new JsonArray(pendingIds.Select(x=>(JsonNode?)JsonValue.Create(x)).ToArray());
            merchantImage=pendingIds.Count>0 ? liveDraftImages.GetValueOrDefault(pendingIds[0]) : null;
            liveDraftContent["description"] = description.Text.Trim();
            livePendingMerchantWrite = null;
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
            AutomationProperties.SetName(input,label.TrimEnd(':'));
            AutomationProperties.SetLabeledBy(input, caption);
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

        var editableOptions = (liveDraftContent["warrantyOptions"] as JsonArray ?? new JsonArray())
            .OfType<JsonObject>()
            .Select(o => (JsonObject)o.DeepClone())
            .ToList();
        if (editableOptions.Count == 0)
            editableOptions.Add(new JsonObject { ["duration"] = 12, ["unit"] = "month", ["guarantorKind"] = "supplier" });

        root.Children.Add(new TextBlock { Text = "خيارات الضمان (حتى 12 خيارًا):", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 10, 0, 6) });
        var optSelector = new ComboBox { Margin = new Thickness(0, 2, 0, 6), Height = 27, FontSize = 11 };
        AutomationProperties.SetName(optSelector, "خيار الضمان المعروض");
        var addOptBtn = ProductAction("إضافة خيار ضمان", false);
        var removeOptBtn = ProductAction("حذف الخيار المحدد", false);
        removeOptBtn.Margin = new Thickness(8, 0, 0, 0);
        var optBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        optBar.Children.Add(addOptBtn);
        optBar.Children.Add(removeOptBtn);
        root.Children.Add(optSelector);
        root.Children.Add(optBar);

        var wDuration = AddInput("مدة الضمان (عدد صحيح 1..9999):", "", ltr: true);
        ComboBox WarrantyChoice(string? selected, params (string Key, string Label)[] options) => new()
        {
            ItemsSource = options.Select(option => new KeyValuePair<string, string>(option.Key, option.Label)),
            DisplayMemberPath = "Value", SelectedValuePath = "Key", SelectedValue = selected,
            Margin = new Thickness(0, 2, 0, 7), Height = 27, FontSize = 11
        };
        var wUnit = WarrantyChoice("month", ("", "غير محددة"), ("month", "شهر"), ("year", "سنة"), ("day", "يوم"));
        AddField("وحدة المدة:", wUnit);
        var wKind = WarrantyChoice("supplier", ("", "غير محددة"), ("supplier", "مورد"), ("agent", "وكيل"), ("manufacturer", "مصنّع"), ("other", "أخرى"));
        AddField("صفة الضامن:", wKind);
        var wName = AddInput("اسم الضامن الفعلي (خاص بالمراجعة):", "");
        var wCov = AddInput("ما يشمله الضمان:", "", multiline: true);
        var wExc = AddInput("الاستثناءات (أو تصريح بعدم وجود استثناءات):", "", multiline: true);
        var wClaim = AddInput("إجراءات المطالبة والأدلة عبر مقطوب:", "", multiline: true);
        var wStart = AddInput("متى تبدأ مدة الضمان:", "");
        var wRepl = AddInput("شروط الجهاز البديل:", "");
        Group(wDuration, wUnit);
        Group(wKind, wName);

        var activeOptionIndex = 0;
        var switchingOption = false;
        void SaveCurrentWarrantyInputs(int idx)
        {
            if (idx < 0 || idx >= editableOptions.Count) return;
            var option = new JsonObject();
            var rawDur = NormalizeDecimalInput(wDuration.Text);
            if (int.TryParse(rawDur, out var dur) && dur is >= 1 and <= 9999)
                option["duration"] = dur;
            else if (!string.IsNullOrWhiteSpace(rawDur))
                option["rawDuration"] = wDuration.Text.Trim();
            if (wUnit.SelectedValue is string unitStr && unitStr.Length > 0) option["unit"] = unitStr;
            if (wKind.SelectedValue is string gkStr && gkStr.Length > 0) option["guarantorKind"] = gkStr;
            void SetOpt(string k, string v) { if (!string.IsNullOrWhiteSpace(v)) option[k] = v.Trim(); }
            SetOpt("guarantorName", wName.Text);
            SetOpt("coverage", wCov.Text);
            SetOpt("exclusions", wExc.Text);
            SetOpt("claimProcedure", wClaim.Text);
            SetOpt("startTerms", wStart.Text);
            SetOpt("replacementTerms", wRepl.Text);
            editableOptions[idx] = option;
        }
        void LoadWarrantyInputs(int idx)
        {
            switchingOption = true;
            try
            {
                var cur = idx >= 0 && idx < editableOptions.Count ? editableOptions[idx] : null;
                wDuration.Text = cur?["rawDuration"]?.ToString() ?? cur?["duration"]?.ToString() ?? "";
                wUnit.SelectedValue = cur?["unit"]?.ToString() ?? "";
                wKind.SelectedValue = cur?["guarantorKind"]?.ToString() ?? "";
                wName.Text = cur?["guarantorName"]?.ToString() ?? "";
                wCov.Text = cur?["coverage"]?.ToString() ?? "";
                wExc.Text = cur?["exclusions"]?.ToString() ?? "";
                wClaim.Text = cur?["claimProcedure"]?.ToString() ?? "";
                wStart.Text = cur?["startTerms"]?.ToString() ?? "";
                wRepl.Text = cur?["replacementTerms"]?.ToString() ?? "";
            }
            finally { switchingOption = false; }
        }
        void RefreshOptionSelector(int targetIndex)
        {
            switchingOption = true;
            try
            {
                optSelector.ItemsSource = Enumerable.Range(0, editableOptions.Count)
                    .Select(i => $"خيار الضمان #{i + 1}").ToArray();
                activeOptionIndex = editableOptions.Count == 0 ? -1 : Math.Clamp(targetIndex, 0, editableOptions.Count - 1);
                optSelector.SelectedIndex = activeOptionIndex;
                addOptBtn.IsEnabled = editableOptions.Count < 12;
                removeOptBtn.IsEnabled = editableOptions.Count > 0;
                var hasOpt = activeOptionIndex >= 0;
                wDuration.IsEnabled = wUnit.IsEnabled = wKind.IsEnabled = wName.IsEnabled =
                    wCov.IsEnabled = wExc.IsEnabled = wClaim.IsEnabled = wStart.IsEnabled = wRepl.IsEnabled = hasOpt;
            }
            finally { switchingOption = false; }
            LoadWarrantyInputs(activeOptionIndex);
        }
        optSelector.SelectionChanged += (_, _) =>
        {
            if (switchingOption) return;
            SaveCurrentWarrantyInputs(activeOptionIndex);
            activeOptionIndex = optSelector.SelectedIndex;
            LoadWarrantyInputs(activeOptionIndex);
        };
        addOptBtn.Click += (_, _) =>
        {
            if (editableOptions.Count >= 12) return;
            SaveCurrentWarrantyInputs(activeOptionIndex);
            editableOptions.Add(new JsonObject { ["duration"] = 12, ["unit"] = "month", ["guarantorKind"] = "supplier" });
            RefreshOptionSelector(editableOptions.Count - 1);
        };
        removeOptBtn.Click += (_, _) =>
        {
            if (activeOptionIndex < 0 || activeOptionIndex >= editableOptions.Count) return;
            editableOptions.RemoveAt(activeOptionIndex);
            RefreshOptionSelector(Math.Min(activeOptionIndex, editableOptions.Count - 1));
        };
        RefreshOptionSelector(0);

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
        layout.Children.Add(new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        applyBtn.Click += (_, _) =>
        {
            SaveCurrentWarrantyInputs(activeOptionIndex);
            if (!int.TryParse(NormalizeDecimalInput(storageBox.Text), out var st) || st < 1 ||
                !int.TryParse(NormalizeDecimalInput(ramBox.Text), out var rm) || rm < 1 ||
                !int.TryParse(NormalizeDecimalInput(qtyBox.Text), out var qt) || qt < 1 ||
                !TryParsePositiveAmount(supplyBox.Text, out var sup))
            { err.Text = "تحقق من القيم الرقمية (السعة والذاكرة والكمية وسعر التوريد)."; return; }

            var finalOptions = new JsonArray();
            for (var i = 0; i < editableOptions.Count; i++)
            {
                var opt = editableOptions[i];
                if (opt.ContainsKey("rawDuration"))
                {
                    err.Text = $"راجع مدة الضمان في الخيار #{i + 1} (عدد صحيح من 1 إلى 9999).";
                    return;
                }
                var copy = (JsonObject)opt.DeepClone();
                if (copy.Count > 0) finalOptions.Add(copy);
            }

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
            liveDraftContent["warrantyOptions"] = finalOptions;

            liveMerchantPriceError = null;
            livePendingMerchantWrite = null;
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
        if (liveMerchantPriceError != null)
        {
            ShowProductNotice("سعر التاجر غير صالح", "تحقق من السعر", liveMerchantPriceError, "i-alert", "warning");
            return;
        }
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
            var freshIntent = liveEditingDraft == null
                ? CatalogIntents.CreateDraft(liveSelectedBranch.Id, payload)
                : CatalogIntents.UpdateDraft(liveEditingDraft.Id, liveEditingDraft.Version, payload);
            var intent = livePendingMerchantWrite != null &&
                livePendingMerchantWrite.Method == freshIntent.Method &&
                livePendingMerchantWrite.Segments.SequenceEqual(freshIntent.Segments) &&
                livePendingMerchantWrite.Body == freshIntent.Body
                ? livePendingMerchantWrite
                : freshIntent;
            livePendingMerchantWrite = intent;
            var saved = await liveApi.SendDraftAsync(stamp.Session.Token, intent);
            if (!liveGuard.IsCurrent(stamp) || saved.BranchId!=liveSelectedBranch?.Id) return;
            livePendingMerchantWrite = null;
            liveEditingDraft = saved;
            liveDraftContent = (JsonObject)saved.Content.DeepClone();
            liveSavedMerchantPayloadJson = CanonicalDraftPayload(liveDraftContent);
            await RefreshMerchantLiveAsync();
            if (!liveGuard.IsCurrent(stamp)) return;
            ShowProductNotice("تم الحفظ", "تم حفظ التعديلات بنجاح",
                $"حُفظت مسودة «{saved.Title}». راجع البيانات ثم اختر إرسال للمراجعة.", "i-check", "success");
        }
        catch (ApiException ex) when (ex.Status == 409)
        {
            if (!liveGuard.IsCurrent(stamp)) return;
            livePendingMerchantWrite = null;
            liveMerchantConflictMessage = Maqtoop.Desktop.Core.OperatorMessage.For(ex);
            var reload = ShowProductNotice("تعارض النسخة", "تنبيه · اختلاف نسخة التزامن",
                "تغيّرت نسخة المسودة على جهاز آخر. هل تريد إعادة تحميل أحدث نسخة؟", "i-alert", "warning", acceptLabel: "إعادة التحميل");
            if (reload && liveGuard.IsCurrent(stamp) && liveEditingDraft != null)
                await OpenMerchantDraftLiveAsync(liveEditingDraft.Id);
        }
        catch (Exception ex)
        {
            if (!liveGuard.IsCurrent(stamp)) return;
            if (liveGuard.HandleDenied(ex, stamp)) return;
            ShowProductNotice("تعذر الحفظ", "حفظ المسودة", Maqtoop.Desktop.Core.OperatorMessage.For(ex), "i-alert", "error",
                livePendingMerchantWrite != null ? "بقيت مدخلاتك في هذه النافذة. راجع المسودة قبل إعادة المحاولة." : null);
        }
    }

    async Task SubmitMerchantLiveDraftAsync()
    {
        if (liveGuard == null || liveApi == null || liveEditingDraft == null)
        { ShowProductNotice("إرسال للمراجعة", "حفظ المسودة مطلوب", "احفظ المسودة أولًا قبل إرسالها.", "i-alert", "warning"); return; }
        ReadM37FieldsIntoLiveDraft();
        if (liveMerchantPriceError != null)
        {
            ShowProductNotice("سعر التاجر غير صالح", "تحقق من السعر", liveMerchantPriceError, "i-alert", "warning");
            return;
        }
        if (liveSavedMerchantPayloadJson != null && CanonicalDraftPayload(liveDraftContent) != liveSavedMerchantPayloadJson)
        {
            ShowProductNotice("تعديلات غير محفوظة", "حفظ المسودة مطلوب",
                "عدّلت بيانات المسودة أو الصور أو الضمان بعد آخر حفظ. احفظ المسودة أولًا قبل إرسالها للمراجعة الداخلية.", "i-alert", "warning");
            return;
        }
        var stamp = liveGuard.Capture();
        if (stamp == null) return;
        try
        {
            var intent = CatalogIntents.SubmitDraft(liveEditingDraft.Id, liveEditingDraft.Version);
            var submitted = await liveApi.SendDraftAsync(stamp.Session.Token, intent);
            if (!liveGuard.IsCurrent(stamp)) return;
            liveEditingDraft = submitted;
            liveDraftContent = (JsonObject)submitted.Content.DeepClone();
            liveSavedMerchantPayloadJson = CanonicalDraftPayload(liveDraftContent);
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
            ShowProductNotice("تعذر الإرسال", "إرسال المسودة للمراجعة الداخلية", Maqtoop.Desktop.Core.OperatorMessage.For(ex), "i-alert", "error");
        }
    }

    async Task WithdrawMerchantLiveDraftAsync()
    {
        if (liveGuard == null || liveApi == null || liveEditingDraft == null) return;
        if (liveEditingDraft.State != "pending_review")
        {
            ShowProductNotice("سحب من المراجعة", "الحالة لا تسمح", "يمكن سحب المسودة فقط عندما تكون قيد المراجعة.", "i-alert", "warning");
            return;
        }
        var confirm = ShowProductNotice("سحب من المراجعة", "تأكيد سحب المسودة",
            $"سحب «{liveEditingDraft.Title}» من قائمة المراجعة الداخلية لإعادتها إلى التعديل؟", "i-alert", "warning", acceptLabel: "سحب المسودة");
        if (!confirm) return;
        var stamp = liveGuard.Capture();
        if (stamp == null) return;
        try
        {
            var withdrawn = await liveApi.SendDraftAsync(stamp.Session.Token, CatalogIntents.WithdrawDraft(liveEditingDraft.Id, liveEditingDraft.Version));
            if (!liveGuard.IsCurrent(stamp)) return;
            livePendingMerchantWrite = null;
            liveEditingDraft = withdrawn;
            liveDraftContent = (JsonObject)withdrawn.Content.DeepClone();
            liveSavedMerchantPayloadJson = CanonicalDraftPayload(liveDraftContent);
            SyncM37FieldsFromLiveDraft();
            await RefreshMerchantLiveAsync();
            if (!liveGuard.IsCurrent(stamp)) return;
            ShowProductNotice("تم السحب", "سحب المسودة من المراجعة",
                "أصبحت المسودة قابلة للتعديل والحفظ من جديد.", "i-check", "success");
        }
        catch (Exception ex)
        {
            if (!liveGuard.IsCurrent(stamp)) return;
            if (liveGuard.HandleDenied(ex, stamp)) return;
            ShowProductNotice("تعذر السحب", "سحب المسودة من المراجعة", Maqtoop.Desktop.Core.OperatorMessage.For(ex), "i-alert", "error");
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
                ShowLiveMessage("تعذر فتح نقطة البيع", Maqtoop.Desktop.Core.OperatorMessage.For(ex));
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
        var totalPreview = new TextBlock { FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, 0, 0, 12) };
        var commit = new Button { Content = "إتمام البيع النقدي", Background = ColorBrush("#e60022"), Foreground = Brushes.White, Padding = new Thickness(14, 8, 14, 8) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(picker, "الصنف وخيار الضمان");
        System.Windows.Automation.AutomationProperties.SetName(quantity, "الكمية");
        panel.Children.Add(new TextBlock { Text = "الصنف وخيار الضمان" });
        panel.Children.Add(picker);
        panel.Children.Add(new TextBlock { Text = "الكمية" });
        panel.Children.Add(quantity);
        panel.Children.Add(totalPreview);
        panel.Children.Add(commit);
        panel.Children.Add(status);
        var dialog = new Window
        {
            Owner = this, Title = "إتمام البيع النقدي", Content = panel, Width = 470,
            SizeToContent = SizeToContent.Height, FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        void UpdateCashTotal()
        {
            if (picker.SelectedItem is CashProduct prod &&
                int.TryParse(NormalizeDecimalInput(quantity.Text), out var q) && q >= 1 && q <= prod.Available)
            {
                totalPreview.Text = $"الإجمالي: {Money(q * TradeAmount(prod.UnitAmount))}";
                totalPreview.Foreground = ColorBrush("#171A20");
            }
            else
            {
                totalPreview.Text = "الإجمالي: —";
                totalPreview.Foreground = ColorBrush("#AB142A");
            }
        }
        picker.SelectionChanged += (_, _) => UpdateCashTotal();
        quantity.TextChanged += (_, _) => UpdateCashTotal();
        UpdateCashTotal();

        WriteIntent? intent = null;
        commit.Click += async (_, _) =>
        {
            if (!liveGuard.IsCurrent(stamp) || !commit.IsEnabled) return;
            if (picker.SelectedItem is not CashProduct product ||
                !int.TryParse(NormalizeDecimalInput(quantity.Text), out var units) ||
                units < 1 || units > product.Available)
            {
                status.Text = "أدخل كمية ضمن المتاح.";
                return;
            }
            if (intent == null)
            {
                var unitSuffix = product.Unit switch { "year" => "سنة", "day" => "يوم", _ => "شهر" };
                var confirmMsg = $"الصنف: {product.Title}\nالضمان: {product.Duration} {unitSuffix}\nالكمية: {units}\nالإجمالي: {Money(units * TradeAmount(product.UnitAmount))}";
                if (!ShowReferencePrompt(dialog, "معاينة وتأكيد البيع النقدي", confirmMsg, "تأكيد البيع") || !liveGuard.IsCurrent(stamp)) return;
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
                invoice = await SendRecorded(stamp, intent);
            }
            catch (Exception ex)
            {
                if (!liveGuard.IsCurrent(stamp) || liveGuard.HandleDenied(ex, stamp)) return;
                status.Text = ex is ApiException api ? api.Code switch
                {
                    "RETRY_PENDING" => "توجد عملية معلقة. افتح تفاصيل المزامنة للتحقق من النتيجة.",
                    "BUSY" => "انتظر انتهاء العملية السابقة.",
                    "STOCK_CHANGED" or "OUT_OF_STOCK" => "تغير الرصيد المتاح. حدّث نقطة البيع وأعد المحاولة.",
                    _ => api.Message
                } : "نتيجة البيع غير مؤكدة. اضغط تأكيد مجددًا أو افتح تفاصيل المزامنة.";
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

    void ShowQuickPosOrBatchDialog(bool isBatch,JsonObject? lot=null)
    {
        if (liveGuard == null || liveApi == null || liveSelectedBranch == null)
        { ShowLiveMessage("الفرع", "اختر فرعًا مخولًا أولًا."); return; }
        var branch=liveSelectedBranch;
        var stamp=liveGuard.Capture();
        if(stamp==null) return;
        bool fromPurchase=isBatch && current=="M51";
        var label=isBatch?"اسم المورد":"اسم الصنف";
        var first=TradeInput(label,lot!=null?Cell(lot,"product"):fromPurchase?trade.PurchaseName:"");
        first.IsReadOnly=lot!=null;
        var product=TradeInput("صنف الدفعة",fromPurchase?trade.Product:"");product.MaxLength=160;
        bool chooseLot=!isBatch && lot==null;
        var availableLots=StockRows("lots").Where(l=>Units(l)>0).ToArray();
        var source=TradePicker("مصدر البيع",new[]{"بيع دون دفعة مخزنية"}.Concat(availableLots.Select(LotName)).ToArray());
        var hint=TradeText(isBatch?"سيُضاف الوارد إلى المتاح في مخزون الفرع.":lot!=null?"المتاح من الدفعة: "+Units(lot):"بيع دون خصم مخزني. لخصم الكمية اختر دفعة.",10,false,Muted);
        source.SelectionChanged+=(_,_)=>{
            lot=source.SelectedIndex>0?availableLots[source.SelectedIndex-1]:null;
            first.IsReadOnly=lot!=null;
            first.Text=lot==null?"":Cell(lot,"product");
            hint.Text=lot==null?"بيع دون خصم مخزني. لخصم الكمية اختر دفعة.":"المتاح من الدفعة: "+Units(lot);
        };
        var reference=TradeInput("رقم الفاتورة",fromPurchase?trade.PurchaseRef:"");
        reference.FlowDirection=FlowDirection.LeftToRight;
        var quantity=TradeInput("الكمية",fromPurchase?trade.Quantity:"1");
        var priceLabel=isBatch?"تكلفة الوحدة (ر.ي)":"سعر الوحدة (ر.ي)";
        var price=TradeInput(priceLabel,fromPurchase?trade.Cost:"");
        var total=TradeText("",14,true);
        var error=TradeText("",11,true,Wine);
        var save=SettingsAction(isBatch?"تأكيد تسجيل الدفعة":"تأكيد البيع",null,true);
        var dlg=new Window {Owner=this,Title=isBatch?"تسجيل دفعة شراء":"إتمام البيع النقدي",Width=490,FontFamily=arabic,
            SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var root=TradeStack(TradeText(branch.Label,12,true),
            chooseLot?TradeStack(TradeText("مصدر البيع"),source):new Border(),TradeText(label),first,
            isBatch?TradeStack(TradeText("رقم الفاتورة"),reference,TradeText("اسم الصنف أو رمزه"),product):new Border(),
            Equal(TradeStack(TradeText("الكمية"),quantity),TradeStack(TradeText(priceLabel),price)),
            total,hint,
            error,TradeActions(save,TradeButton("إلغاء",dlg.Close)));
        root.Margin=new Thickness(18);
        dlg.Content=root;
        bool Validate(out int count,out string amount)
        {
            amount="";
            if(!int.TryParse(NormalizeDecimalInput(quantity.Text),out count) || count<1 || !TryParsePositiveAmount(price.Text,out amount)
                || ((isBatch || lot!=null) && !System.Text.RegularExpressions.Regex.IsMatch(amount,@"^[0-9]{1,13}([.][0-9]{1,2})?$")))
            {total.Text="الإجمالي   —";return false;}
            total.Text="الإجمالي   "+Money(count*TradeAmount(amount));
            return true;
        }
        quantity.TextChanged+=(_,_)=>Validate(out _,out _);
        price.TextChanged+=(_,_)=>Validate(out _,out _);
        Validate(out _,out _);
        WriteIntent? intent=null;
        save.Click+=async (_,_)=>{
            if(!save.IsEnabled || !liveGuard.IsCurrent(stamp) || liveSelectedBranch?.Id!=branch.Id)return;
            if(!Validate(out var count,out var amount) || first.Text.Trim()=="" || isBatch && (reference.Text.Trim()=="" || product.Text.Trim()==""))
            {error.Text="أكمل البيانات وأدخل كمية صحيحة وقيمة موجبة بحد أقصى منزلتين عشريتين للدفعة.";return;}
            if(isBatch && intent==null && BranchRows(liveMerchantBatches).Any(b=>Cell(b,"supplierName")==first.Text.Trim() && Cell(b,"invoiceRef")==reference.Text.Trim()))
            {error.Text="رقم الفاتورة مستخدم لدى هذا المورد";return;}
            if(lot!=null && count>Units(lot)){error.Text="الكمية أكبر من المتاح";return;}
            if(fromPurchase && trade.Serials.Count>0 && (trade.Serials.Count!=count || trade.Serials.Count>500))
            {error.Text="عدد التسلسلات يجب أن يطابق الكمية ولا يتجاوز 500.";return;}
            var purchaseData=new JsonObject{
                ["action"]="purchase",["product"]=product.Text.Trim(),["supplierName"]=first.Text.Trim(),["invoiceRef"]=reference.Text.Trim(),
                ["quantity"]=count,["unitCost"]=amount};
            if(fromPurchase && trade.Serials.Count>0)purchaseData["serials"]=System.Text.Json.JsonSerializer.SerializeToNode(trade.Serials);
            intent??=isBatch ? WriteIntent.New("POST",["v1","merchant","inventory",branch.Id],purchaseData)
                : lot!=null ? WriteIntent.New("POST",["v1","merchant","inventory",branch.Id],new(){
                    ["action"]="sell",["batch"]=Cell(lot,"batch"),["quantity"]=count,["version"]=Units(lot,"version"),["unitAmount"]=amount})
                             : CatalogIntents.CreateMerchantPos(branch.Id,first.Text,count,amount);
            save.IsEnabled=false;
            source.IsEnabled=false;
            product.IsReadOnly=first.IsReadOnly=quantity.IsReadOnly=reference.IsReadOnly=price.IsReadOnly=true;
            error.Text="جارٍ التسجيل…";
            JsonObject saved;
            try { saved=await SendRecorded(stamp,intent); }
            catch(Exception ex)
            {
                if(!liveGuard.IsCurrent(stamp) || liveGuard.HandleDenied(ex,stamp))return;
                if(ex is ApiException {Status:>=400 and <500})
                {
                    intent=null;
                    source.IsEnabled=true;first.IsReadOnly=lot!=null;product.IsReadOnly=quantity.IsReadOnly=reference.IsReadOnly=price.IsReadOnly=false;
                    error.Text=((ApiException)ex).Code switch {
                        "RETRY_PENDING"=>"توجد عملية معلقة. افتح تفاصيل المزامنة للتحقق من النتيجة.",
                        "BUSY"=>"انتظر انتهاء العملية السابقة.",
                        "SERIAL_EXISTS"=>"يوجد رقم تسلسلي مسجل مسبقًا.",
                        "DUPLICATE_INVOICE"=>"رقم الفاتورة مستخدم لدى هذا المورد.",
                        "STOCK_CHANGED" or "OUT_OF_STOCK"=>"تغير الرصيد. أغلق النافذة وحدّث المخزون.",
                        _=>"تعذّر التسجيل. راجع المدخلات والصلاحيات."};
                }
                else error.Text="نتيجة الحفظ غير مؤكدة. أعد المحاولة بنفس البيانات للتحقق.";
                save.IsEnabled=true;
                return;
            }
            if(!liveGuard.IsCurrent(stamp) || liveSelectedBranch?.Id!=branch.Id)return;
            if(dlg.IsVisible)dlg.Close();
            if(fromPurchase)
            {
                trade.PurchaseName=trade.PurchaseRef=trade.Product=trade.Quantity=trade.Cost="";
                trade.Serials.Clear();
            }
            await RefreshMerchantLiveAsync();
            if(!liveGuard.IsCurrent(stamp) || liveSelectedBranch?.Id!=branch.Id)return;
            if(isBatch) Navigate(current is "M18" or "M19" ? "M18" : "M26");
            else if(saved["id"]!=null && BranchRows(liveMerchantPos).Any(p=>Cell(p,"id")==Cell(saved,"id")))
            {SelectTradeSale(Cell(saved,"id"));Navigate("M45");}
            else ShowLiveMessage("بيع نقدي","تم التسجيل. راجع كشف الفواتير بعد التحديث.");
        };
        ShowReferenceDialog(dlg,dimOwner:true);
    }
#endif
}
