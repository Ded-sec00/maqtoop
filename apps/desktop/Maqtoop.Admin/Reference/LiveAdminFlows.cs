using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Maqtoop.Desktop.Core;
using Maqtoop.Desktop.UI;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
#if ADMIN
    int liveAdminCashSaleCount;

    async Task ShowLocalAdminInvoicesAsync()
    {
        if (liveApi == null || liveGuard?.Capture() is not { } stamp) return;
        try
        {
            var result = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "admin", "pos"]);
            if (!liveGuard.IsCurrent(stamp)) return;
            var invoices = result["items"]!.AsArray().OfType<JsonObject>()
                .Select(row => $"{row["id"]} · {row["title"]} · الفرع {row["branchId"]} · {row["total"]} ر.ي");
            ShowLiveMessage("فواتير البيع الحضوري", string.Join("\n", invoices.DefaultIfEmpty("لا توجد فواتير مسجلة.")));
        }
        catch (Exception ex)
        {
            if (liveGuard.IsCurrent(stamp) && !liveGuard.HandleDenied(ex, stamp))
                ShowLiveMessage("تعذر فتح الفواتير", ex.Message);
        }
    }

    async Task RefreshAdminLiveAsync()
    {
        if (!liveMode || liveGuard == null || liveApi == null) return;
        var stamp = liveGuard.Capture();
        if (stamp == null) return;
        try
        {
            var token = stamp.Session.Token;
            var merchants = await liveApi.GetMerchantsAsync(token);
            if (!liveGuard.IsCurrent(stamp)) return;
            liveMerchants.Clear(); liveMerchants.AddRange(merchants.Items);

            var drafts = await liveApi.ListDraftsAsync(token, "admin", new DraftFilter(State: "all", Limit: 50));
            if (!liveGuard.IsCurrent(stamp)) return;
            liveAdminDrafts.Clear(); liveAdminDrafts.AddRange(drafts.Items);

            try
            {
                var accs = await liveApi.GetJsonArrayAsync(token, ["v1", "accounts"]);
                if (!liveGuard.IsCurrent(stamp)) return;
                liveAccounts.Clear();
                foreach (var node in accs)
                {
                    var o = node!.AsObject();
                    liveAccounts.Add(new AdminAccountItem(
                        o["id"]!.GetValue<string>(), o["loginName"]!.GetValue<string>(),
                        o["identityId"]!.GetValue<string>(), o["role"]!.GetValue<string>(),
                        o["active"]!.GetValue<bool>(), o["merchantId"]?.GetValue<string>(),
                        o["customerId"]?.GetValue<string>(), o["displayName"]?.GetValue<string>() ?? ""));
                }
                deskAccountsFailed = false;
            }
            catch (Exception error)
            {
                if (!liveGuard.IsCurrent(stamp) || liveGuard.HandleDenied(error, stamp)) return;
                liveAccounts.Clear();
                deskAccountsFailed = true;
            }

            try
            {
                var skusJson = await liveApi.GetJsonAsync(token, ["v1", "admin", "catalog", "skus"]);
                if (!liveGuard.IsCurrent(stamp)) return;
                liveSkus.Clear();
                if (skusJson["items"] is JsonArray sa)
                    foreach (var n in sa) liveSkus.Add(new(n!["skuId"]!.GetValue<string>(), n["name"]!.GetValue<string>()));

                var offersJson = await liveApi.GetJsonAsync(token, ["v1", "admin", "catalog", "offers"]);
                if (!liveGuard.IsCurrent(stamp)) return;
                liveOffers.Clear();
                if (offersJson["items"] is JsonArray oa)
                {
                    foreach (var n in oa)
                    {
                        var o = n!.AsObject();
                        liveOffers.Add(new(
                            o["offerId"]!.GetValue<string>(), o["stockId"]!.GetValue<string>(),
                            o["branchId"]!.GetValue<string>(), o["merchantId"]!.GetValue<string>(),
                            o["merchantName"]!.GetValue<string>(), o["skuId"]!.GetValue<string>(),
                            o["onHand"]!.GetValue<int>(), o["supplyAmount"]!.GetValue<string>(),
                            o["commissionRate"]!.GetValue<string>(), o["eligible"]!.GetValue<bool>()));
                    }
                }
                deskStockFailed = false;
            }
            catch (Exception error)
            {
                if (!liveGuard.IsCurrent(stamp) || liveGuard.HandleDenied(error, stamp)) return;
                liveSkus.Clear(); liveOffers.Clear();
                deskStockFailed = true;
            }

            deskCommerceFailed = false;
            try
            {
                var ordJson = await liveApi.GetJsonAsync(token, ["v1", "admin", "orders"]);
                if (liveGuard.IsCurrent(stamp) && ordJson["items"] is JsonArray ordArr)
                {
                    liveAdminOrders.Clear();
                    foreach (var n in ordArr) if (n is JsonObject obj) liveAdminOrders.Add((JsonObject)obj.DeepClone());
                }
                var courJson = await liveApi.GetJsonAsync(token, ["v1", "admin", "couriers"]);
                if (liveGuard.IsCurrent(stamp) && courJson["items"] is JsonArray courArr)
                {
                    liveAdminCouriers.Clear();
                    foreach (var n in courArr) if (n is JsonObject obj) liveAdminCouriers.Add((JsonObject)obj.DeepClone());
                }
                var msgJson = await liveApi.GetJsonAsync(token, ["v1", "messages"]);
                if (liveGuard.IsCurrent(stamp) && msgJson["items"] is JsonArray msgArr)
                {
                    liveAdminMessages.Clear();
                    foreach (var n in msgArr) if (n is JsonObject obj) liveAdminMessages.Add((JsonObject)obj.DeepClone());
                }
            }
            catch (Exception error)
            {
                if (!liveGuard.IsCurrent(stamp) || liveGuard.HandleDenied(error, stamp)) return;
                liveAdminOrders.Clear();
                liveAdminMessages.Clear();
                liveAdminCouriers.Clear();
                deskCommerceFailed = true;
            }
            if (!liveGuard.IsCurrent(stamp)) return;

            if (localDemoMode)
            {
                var sales = await liveApi.GetJsonAsync(token, ["v1", "admin", "pos"]);
                if (!liveGuard.IsCurrent(stamp)) return;
                liveAdminCashSaleCount = sales["items"]?.AsArray().Count ?? 0;
            }

            deskRefreshFailed = false;
            if (current is "A11" or "A08" or "A46" or "A02" or "A03" or "A06" or "A07" or "A09" or "A48") Navigate(current, false);
        }
        catch (Exception ex)
        {
            if (!liveGuard.IsCurrent(stamp) || liveGuard.HandleDenied(ex, stamp)) return;
            deskRefreshFailed = true;
            if (DeskTitles.ContainsKey(current)) MountDesk();
            activity.Text = ex.Message;
        }
    }

    bool HandleLiveAdminAction(JsonElement node, string label)
    {
        if (localDemoMode && current == "A02" && label == "تحديث")
        {
            _ = RefreshAdminLiveAsync();
            return true;
        }
        if (current is "A11" or "A12" or "A13" && (label.Contains("إضافة") || label.Contains("حفظ حساب التاجر")))
        {
            ShowAdminOnboardingDialog();
            return true;
        }
        if (current == "A08" && (label is "مراجعة منتج" or "راجع"))
        {
            var idx = -1;
            if (activeTables.FirstOrDefault() is { } tbl && selectedReferenceRow != null)
                idx = tbl.All.IndexOf(selectedReferenceRow);
            if (idx < 0 && liveAdminDrafts.Count > 0) idx = 0;
            if (idx >= 0 && idx < liveAdminDrafts.Count)
                _ = OpenAdminDraftLiveAsync(liveAdminDrafts[idx].Id);
            else
                ShowLiveMessage("قائمة المراجعة", "لا توجد مسودات حاليًا. أنشئ مسودة من تطبيق التاجر أولًا.");
            return true;
        }
        if (current == "A09" && (label is "اعتماد ونشر" or "رفض بسبب" or "مراجعة" or "حفظ" or "أرسل السبب"))
        {
            if (liveSelectedAdminDraft != null)
                ShowAdminWarrantyAndReviewDialog(liveSelectedAdminDraft);
            else
                ShowLiveMessage("مراجعة المنتج", "اختر مسودة من شاشة الكتالوج A08 أولًا.");
            return true;
        }
        if (current == "A37" && label == "حفظ القاعدة")
        {
            ShowDeliveryPolicyDialog();
            return true;
        }
        if (localDemoMode && current == "A03" && label == "إجراءات بصلاحية خاصة")
        {
            DesktopPick("إجراءات الطلبات والفواتير", ["الطلبات التجريبية", "فواتير البيع الحضوري"], choice =>
            {
                if (choice == "الطلبات التجريبية") ShowLocalDemoOrders();
                else _ = RunLiveActionAsync(ShowLocalAdminInvoicesAsync);
            });
            return true;
        }
        if (current == "A03" && (label.Contains("إسناد") || label.Contains("مندوب") || label == "تعيين"))
        {
            AssignSelectedOrderCourier();
            return true;
        }
        if (current == "A46" && label == "مراجعة سجل التدقيق")
        {
            _ = ShowAuditDialogAsync();
            return true;
        }
        if (current == "A46" && label == "إنهاء الجلسة")
        {
            ToggleSelectedAdminAccount();
            return true;
        }
        return false;
    }

    void OnAdminRowActionLive(ReferenceRow row, string label)
    {
        if (!liveMode) return;
        if (current == "A08" && activeTables.FirstOrDefault() is { } t)
        {
            var idx = t.All.IndexOf(row);
            if (idx >= 0 && idx < liveAdminDrafts.Count)
                _ = OpenAdminDraftLiveAsync(liveAdminDrafts[idx].Id);
        }
        else if (current == "A11")
        {
            ShowAdminOnboardingDialog();
        }
        else if (current == "A03")
        {
            AssignSelectedOrderCourier();
        }
    }

    void AssignSelectedOrderCourier()
    {
        if (liveGuard == null || liveApi == null || activeTables.FirstOrDefault() is not { } tbl) return;
        var idx = selectedReferenceRow != null ? tbl.All.IndexOf(selectedReferenceRow) : 0;
        if (idx < 0 || idx >= liveAdminOrders.Count)
        { ShowLiveMessage("إسناد المندوب", "لا توجد طلبات محددة للإسناد."); return; }
        AssignDeskCourier(liveAdminOrders[idx]["orderId"]!.ToString());
    }

    void AssignDeskCourier(string orderId)
    {
        if (liveGuard == null || liveApi == null) return;
        if (liveAdminCouriers.Count == 0)
        { ShowLiveMessage("إسناد المندوب", "أنشئ حساب مندوب نشط من شاشة الموظفين أولًا."); return; }
        DesktopPick($"اختر مندوبًا للطلب #{orderId}", liveAdminCouriers.Select(c => $"{c["login"]} · {c["displayName"]}"), chosen =>
        {
            var login = chosen.Split('·')[0].Trim();
            _ = Dispatcher.InvokeAsync(async () =>
            {
                var stamp = liveGuard.Capture();
                if (stamp == null) return;
                try
                {
                    var res = await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.AssignCourier(orderId, login));
                    await RefreshAdminLiveAsync();
                    ShowLiveMessage("تم إسناد المندوب",
                        $"تم إسناد الطلب #{orderId} إلى {res["courierLogin"]}.\nرمز الاستلام للتاجر: {res["pickupCode"]}\nرمز التسليم للعميل: {res["deliveryCode"]}");
                }
                catch (Exception ex) { ShowLiveMessage("تعذر الإسناد", ex.Message); }
            });
        });
    }

    async Task OpenAdminDraftLiveAsync(string draftId)
    {
        if (liveGuard == null || liveApi == null) return;
        var stamp = liveGuard.Capture();
        if (stamp == null) return;
        try
        {
            var fresh = await liveApi.GetDraftAsync(stamp.Session.Token, "admin", draftId);
            if (!liveGuard.IsCurrent(stamp)) return;
            liveSelectedAdminDraft = fresh;
            liveAdminImages.Clear();
            foreach (var assetId in fresh.MediaIds)
            {
                var bytes = await liveApi.GetImageAsync(stamp.Session.Token, "admin", assetId);
                if (!liveGuard.IsCurrent(stamp)) return;
                liveAdminImages.Add(ImageUtil.FromBytes(bytes));
            }
            await RefreshAdminLiveAsync();
            if (!liveGuard.IsCurrent(stamp)) return;
            liveSelectedAdminDraft = fresh;
            Navigate("A09", true);
        }
        catch (Exception ex)
        {
            if (liveGuard.HandleDenied(ex, stamp)) return;
            ShowLiveMessage("تعذر تحميل المسودة", ex.Message);
        }
    }

    void ShowAdminOnboardingDialog()
    {
        if (liveGuard == null || liveApi == null) return;
        var root = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = ColorBrush("#ab142a"), Margin = new Thickness(0, 0, 0, 10) };

        // 1. Create Merchant
        root.Children.Add(new TextBlock { Text = "1) إنشاء تاجر جديد", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) });
        var merchantName = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6), ToolTip = "اسم التاجر / الشركة" };
        var createMerchantBtn = new Button { Content = "إنشاء التاجر في القاعدة", Padding = new Thickness(10, 6, 10, 6), HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(merchantName); root.Children.Add(createMerchantBtn);

        // 2. Create Branch
        root.Children.Add(new TextBlock { Text = "2) فتح فرع للتاجر", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 4) });
        var merchantCombo = new ComboBox { ItemsSource = liveMerchants.ToArray(), DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 0, 6) };
        if (liveMerchants.Count > 0) merchantCombo.SelectedIndex = 0;
        var branchName = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6), ToolTip = "اسم الفرع" };
        var restaurantCheck = new CheckBox { Content = "نشاط مطعم (يدعم سياسة COD ضمن المسافة)", Margin = new Thickness(0, 0, 0, 6) };
        var createBranchBtn = new Button { Content = "إنشاء الفرع", Padding = new Thickness(10, 6, 10, 6), HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(merchantCombo); root.Children.Add(branchName); root.Children.Add(restaurantCheck); root.Children.Add(createBranchBtn);

        // 3. Create Account + Grant Branch
        root.Children.Add(new TextBlock { Text = "3) إنشاء حساب دخول وتفويض فرع", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 4) });
        var actorCombo = new ComboBox { ItemsSource = new[] { "merchant", "courier", "customer", "admin" }, SelectedIndex = 0, Margin = new Thickness(0, 0, 0, 6) };
        var displayName = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6), ToolTip = "الاسم الظاهر للمستخدم" };
        var loginBox = new TextBox { Padding = new Thickness(6), FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 0, 0, 6), ToolTip = "اسم الدخول (a-z0-9._+@-)" };
        var passBox = new PasswordBox { Padding = new Thickness(6), FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 0, 0, 6), ToolTip = "كلمة المرور (12 حرفًا فأكثر)" };
        var branchCombo = new ComboBox { DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 0, 6) };
        var createAccBtn = new Button { Content = "إنشاء الحساب وتفويض الفرع", Padding = new Thickness(12, 6, 12, 6), Background = ColorBrush("#e60022"), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };

        root.Children.Add(new TextBlock { Text = "الدور (merchant/courier/customer/admin):", FontSize = 11, Foreground = ColorBrush("#626774") });
        root.Children.Add(actorCombo);
        root.Children.Add(new TextBlock { Text = "الاسم الكامل:", FontSize = 11, Foreground = ColorBrush("#626774") });
        root.Children.Add(displayName);
        root.Children.Add(new TextBlock { Text = "اسم الدخول:", FontSize = 11, Foreground = ColorBrush("#626774") });
        root.Children.Add(loginBox);
        root.Children.Add(new TextBlock { Text = "كلمة المرور (12+):", FontSize = 11, Foreground = ColorBrush("#626774") });
        root.Children.Add(passBox);
        root.Children.Add(new TextBlock { Text = "الفرع المخول (للتاجر):", FontSize = 11, Foreground = ColorBrush("#626774") });
        root.Children.Add(branchCombo);
        root.Children.Add(createAccBtn);
        root.Children.Add(status);

        var scroll = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var dialog = new Window
        {
            Owner = this, Title = "فتح حساب وفرع وتفويض صلاحية", Content = scroll, Width = 500, Height = 640,
            FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        async Task ReloadBranchesForSelectedMerchant()
        {
            var stamp = liveGuard.Capture();
            if (stamp == null || merchantCombo.SelectedItem is not OptionItem m) return;
            var p = await liveApi.GetAdminBranchesAsync(stamp.Session.Token, m.Id);
            branchCombo.ItemsSource = p.Items;
            if (p.Items.Count > 0) branchCombo.SelectedIndex = 0;
        }
        merchantCombo.SelectionChanged += async (_, _) => { try { await ReloadBranchesForSelectedMerchant(); } catch { } };
        _ = ReloadBranchesForSelectedMerchant();

        createMerchantBtn.Click += async (_, _) =>
        {
            var stamp = liveGuard.Capture();
            if (stamp == null || string.IsNullOrWhiteSpace(merchantName.Text)) { status.Text = "أدخل اسم التاجر."; return; }
            try
            {
                await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.CreateMerchant(merchantName.Text));
                await RefreshAdminLiveAsync();
                merchantCombo.ItemsSource = liveMerchants.ToArray();
                merchantCombo.SelectedIndex = liveMerchants.Count - 1;
                merchantName.Clear();
                status.Foreground = ColorBrush("#137333");
                status.Text = "تم إنشاء التاجر في PostgreSQL.";
            }
            catch (Exception ex) { status.Foreground = ColorBrush("#ab142a"); status.Text = ex.Message; }
        };

        createBranchBtn.Click += async (_, _) =>
        {
            var stamp = liveGuard.Capture();
            if (stamp == null || merchantCombo.SelectedItem is not OptionItem m || string.IsNullOrWhiteSpace(branchName.Text))
            { status.Text = "اختر تاجرًا وأدخل اسم الفرع."; return; }
            try
            {
                var isRest = restaurantCheck.IsChecked == true;
                await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.CreateBranch(
                    m.Id, branchName.Text, isRestaurant: isRest,
                    deliveryMode: isRest ? "self" : "maqtoop", codEnabled: isRest, codMaxRoadKm: "5.00"));
                branchName.Clear();
                await ReloadBranchesForSelectedMerchant();
                status.Foreground = ColorBrush("#137333");
                status.Text = $"تم فتح الفرع للتاجر {m.Label}.";
            }
            catch (Exception ex) { status.Foreground = ColorBrush("#ab142a"); status.Text = ex.Message; }
        };

        createAccBtn.Click += async (_, _) =>
        {
            var stamp = liveGuard.Capture();
            var actorRole = actorCombo.SelectedItem?.ToString() ?? "merchant";
            var pass = passBox.Password;
            passBox.Clear();
            if (stamp == null || string.IsNullOrWhiteSpace(displayName.Text) || string.IsNullOrWhiteSpace(loginBox.Text) || pass.Length < 12)
            { status.Foreground = ColorBrush("#ab142a"); status.Text = "أكمل الاسم واسم الدخول وكلمة المرور (12 حرفًا فأكثر)."; return; }
            var mid = (actorRole == "merchant" && merchantCombo.SelectedItem is OptionItem m) ? m.Id : null;
            if (actorRole == "merchant" && mid == null) { status.Text = "اختر التاجر أولًا."; return; }
            try
            {
                var ident = await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.CreateIdentity(actorRole, displayName.Text, mid));
                var identityId = ident["identityId"]!.GetValue<string>();
                var acc = await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.CreateAccount(identityId, loginBox.Text, pass));
                var accountId = acc["id"]!.GetValue<string>();
                if (actorRole == "merchant" && branchCombo.SelectedItem is OptionItem br)
                    await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.GrantBranch(accountId, br.Id, 0, "تفويض عند إنشاء الحساب"));
                await RefreshAdminLiveAsync();
                status.Foreground = ColorBrush("#137333");
                status.Text = $"تم إنشاء الحساب {loginBox.Text.Trim()} ({actorRole}) وتفويضه بنجاح.";
                loginBox.Clear(); displayName.Clear();
            }
            catch (Exception ex) { status.Foreground = ColorBrush("#ab142a"); status.Text = ex.Message; }
        };

        ShowReferenceDialog(dialog);
    }

    void ShowAdminWarrantyAndReviewDialog(Draft draft)
    {
        if (liveGuard == null || liveApi == null) return;
        var currentDraft = draft;
        var root = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        var header = new TextBlock
        {
            Text = $"{currentDraft.Title} · {currentDraft.MerchantName ?? currentDraft.MerchantId} · الفرع {currentDraft.BranchId} · {currentDraft.State} · v{currentDraft.Version}/r{currentDraft.Revision}" + (currentDraft.Published ? " · مفعّل" : ""),
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        root.Children.Add(header);
        root.Children.Add(new TextBlock
        {
            Text = $"الماركة: {currentDraft.Content["brand"]} · الموديل: {currentDraft.Content["model"]} · التوريد المقترح: {currentDraft.Content["supplyAmount"]} YER · الكمية: {currentDraft.Content["initialQuantity"]}\nالضمان الحر: {currentDraft.Content["proposedWarranty"]}",
            TextWrapping = TextWrapping.Wrap,
            Foreground = ColorBrush("#535761"),
            Margin = new Thickness(0, 0, 0, 8)
        });

        if (liveAdminImages.Count > 0)
        {
            var photoWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            foreach (var bmp in liveAdminImages)
            {
                var photo = new Image { Source = bmp, Width = 140, Height = 110, Margin = new Thickness(0, 0, 8, 8), Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(photo, BitmapScalingMode.HighQuality);
                photoWrap.Children.Add(photo);
            }
            root.Children.Add(photoWrap);
        }

        // Warranty Options Section
        root.Children.Add(new TextBlock { Text = "أولًا: مراجعة واعتماد خيار الضمان", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 4) });
        var options = Maqtoop.Admin.WarrantyReviewOption.ReadOptions(currentDraft.Content["warrantyOptions"], currentDraft.WarrantyApprovals);
        var optionCombo = new ComboBox { ItemsSource = options, DisplayMemberPath = "Title", Margin = new Thickness(0, 0, 0, 6) };
        if (options.Count > 0) optionCombo.SelectedIndex = 0;
        var termsBlock = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6), Foreground = ColorBrush("#24232b") };
        var approvalStatus = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
        optionCombo.SelectionChanged += (_, _) =>
        {
            if (optionCombo.SelectedItem is Maqtoop.Admin.WarrantyReviewOption opt)
            {
                termsBlock.Text = opt.TermsText;
                approvalStatus.Text = opt.ApprovalText;
            }
        };
        if (optionCombo.SelectedItem is Maqtoop.Admin.WarrantyReviewOption initOpt)
        { termsBlock.Text = initOpt.TermsText; approvalStatus.Text = initOpt.ApprovalText; }
        root.Children.Add(optionCombo); root.Children.Add(termsBlock); root.Children.Add(approvalStatus);

        var priceBox = new TextBox { FlowDirection = FlowDirection.LeftToRight, Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6), ToolTip = "سعر العميل بالريال اليمني" };
        var agreementBox = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6), ToolTip = "مرجع اتفاق المورد الخاص" };
        System.Windows.Automation.AutomationProperties.SetName(priceBox, "سعر العميل المعتمد");
        System.Windows.Automation.AutomationProperties.SetName(agreementBox, "مرجع الاتفاق الخاص");
        var approveWarrantyBtn = new Button { Content = "معاينة وتأكيد اعتماد خيار الضمان", Padding = new Thickness(12, 6, 12, 6), Background = ColorBrush("#e60022"), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(new TextBlock { Text = "سعر العميل المعتمد (YER):" }); root.Children.Add(priceBox);
        root.Children.Add(new TextBlock { Text = "مرجع الاتفاق الخاص:" }); root.Children.Add(agreementBox);
        root.Children.Add(approveWarrantyBtn);

        // Supplier Commitment & SKU Section
        root.Children.Add(new TextBlock { Text = "ثانيًا: ربط الصنف وتوثيق التزام المورد", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 4) });
        var skuNameBox = new TextBox { Text = currentDraft.Title, Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6) };
        var rateBox = new TextBox { FlowDirection = FlowDirection.LeftToRight, Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6), ToolTip = "نسبة العمولة المعتمدة" };
        var commitBtn = new Button { Content = "ربط الصنف وتأكيد التزام المورد", Padding = new Thickness(12, 6, 12, 6), HorizontalAlignment = HorizontalAlignment.Left };
        var publishBtn = new Button { Content = "تفعيل العرض للعميل (بيئة الديمو)", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(new TextBlock { Text = "اسم الصنف الموحد:" }); root.Children.Add(skuNameBox);
        root.Children.Add(new TextBlock { Text = "نسبة العمولة (0..1):" }); root.Children.Add(rateBox);
        var registered = new DatePicker { SelectedDate = DateTime.Today, Margin = new Thickness(0, 0, 0, 6) };
        var orders = new TextBox { Text = "0", Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6) };
        var reliability = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6) };
        var courierKm = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6) };
        var serialRequired = new CheckBox { Content = "تسجيل الرقم التسلسلي عند التسليم", IsChecked = true, Margin = new Thickness(0, 4, 0, 6) };
        if (localDemoMode)
        {
            root.Children.Add(new TextBlock { Text = "تاريخ تسجيل المورد في التجربة" }); root.Children.Add(registered);
            root.Children.Add(new TextBlock { Text = "الطلبات المكتملة في آخر 30 يومًا" }); root.Children.Add(orders);
            root.Children.Add(new TextBlock { Text = "نسبة الجاهزية في موعدها إن توفرت" }); root.Children.Add(reliability);
            root.Children.Add(new TextBlock { Text = "مسافة الطريق إلى المندوب إن توفرت" }); root.Children.Add(courierKm);
            root.Children.Add(serialRequired);
        }
        root.Children.Add(commitBtn);
        root.Children.Add(publishBtn);

        // Decision Section
        root.Children.Add(new TextBlock { Text = "ثالثًا: طلب تعديل أو رفض", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 4) });
        var reasonBox = new TextBox { MinHeight = 56, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        System.Windows.Automation.AutomationProperties.SetName(reasonBox, "سبب قرار المراجعة");
        var decisionRow = new WrapPanel();
        var reqChangesBtn = new Button { Content = "طلب تعديل", Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 8, 0) };
        var rejectBtn = new Button { Content = "رفض المسودة", Padding = new Thickness(10, 6, 10, 6) };
        decisionRow.Children.Add(reqChangesBtn); decisionRow.Children.Add(rejectBtn);
        root.Children.Add(reasonBox); root.Children.Add(decisionRow);

        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        root.Children.Add(status);

        var dialog = new Window
        {
            Owner = this, Title = "مراجعة الصنف وخيارات الضمان والالتزام", Content = new ScrollViewer { Content = root },
            Width = 600, Height = 720, FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        void RefreshHeader()
        {
            header.Text = $"{currentDraft.Title} · {currentDraft.MerchantName ?? currentDraft.MerchantId} · الفرع {currentDraft.BranchId} · {currentDraft.State} · v{currentDraft.Version}/r{currentDraft.Revision}" + (currentDraft.Published ? " · مفعّل" : "");
            options = Maqtoop.Admin.WarrantyReviewOption.ReadOptions(currentDraft.Content["warrantyOptions"], currentDraft.WarrantyApprovals);
            optionCombo.ItemsSource = options;
            if (options.Count > 0) optionCombo.SelectedIndex = 0;
        }

        approveWarrantyBtn.Click += async (_, _) => await RunLiveActionAsync(async () =>
        {
            var stamp = liveGuard.Capture();
            if (stamp == null || optionCombo.SelectedItem is not Maqtoop.Admin.WarrantyReviewOption opt)
            { status.Text = "اختر خيار ضمان."; return; }
            if (!TryParsePositiveAmount(priceBox.Text, out var saleAmount) || string.IsNullOrWhiteSpace(agreementBox.Text))
            { status.Foreground = ColorBrush("#ab142a"); status.Text = "أدخل سعر بيع موجبًا ومرجع الاتفاق."; return; }
            if (!ShowReferencePrompt(dialog, "معاينة اعتماد خيار الضمان",
                $"الخيار: {opt.Title}\nالسعر للعميل: {saleAmount} YER\nمرجع الاتفاق: {agreementBox.Text.Trim()}\nالنسخة: v{currentDraft.Version}/r{currentDraft.Revision}", "تأكيد") || !liveGuard.IsCurrent(stamp)) return;
            try
            {
                var intent = CatalogIntents.ApproveWarranty(currentDraft.Id, currentDraft.Version, currentDraft.Revision, opt.Index, saleAmount, agreementBox.Text.Trim());
                currentDraft = await liveApi.SendDraftAsync(stamp.Session.Token, intent);
                if (!liveGuard.IsCurrent(stamp)) return;
                liveSelectedAdminDraft = currentDraft;
                RefreshHeader();
                await RefreshAdminLiveAsync();
                status.Foreground = ColorBrush("#137333");
                status.Text = "تم اعتماد خيار الضمان وتسجيله في PostgreSQL.";
            }
            catch (Exception ex) { status.Foreground = ColorBrush("#ab142a"); status.Text = ex.Message; }
        });

        commitBtn.Click += async (_, _) => await RunLiveActionAsync(async () =>
        {
            var stamp = liveGuard.Capture();
            if (stamp == null || optionCombo.SelectedItem is not Maqtoop.Admin.WarrantyReviewOption opt || opt.Approval == null)
            { status.Foreground = ColorBrush("#ab142a"); status.Text = "اعتمد خيار الضمان أولًا قبل تسجيل التزام المورد."; return; }
            if (!TryParsePositiveAmount(rateBox.Text, out var rate) || string.IsNullOrWhiteSpace(skuNameBox.Text))
            { status.Foreground = ColorBrush("#ab142a"); status.Text = "أدخل اسم الصنف ونسبة العمولة."; return; }
            if (!TryParsePositiveAmount(currentDraft.Content["supplyAmount"]?.ToString() ?? "", out var supply) ||
                !int.TryParse(currentDraft.Content["initialQuantity"]?.ToString(), out var qty) ||
                qty < 1 || string.IsNullOrWhiteSpace(currentDraft.MerchantId))
            {
                status.Text = "تأكد من سعر التوريد والكمية وهوية التاجر في المسودة.";
                return;
            }
            if (!ShowReferencePrompt(dialog, "معاينة توثيق التزام المورد",
                $"المورد: {currentDraft.MerchantName ?? currentDraft.MerchantId}\nالعرض: {supply} YER × كمية {qty}\nالعمولة: {rate}\nمرجع الاتفاق: {opt.Approval.AgreementRef}", "تأكيد") || !liveGuard.IsCurrent(stamp)) return;
            try
            {
                var skuId = currentDraft.ProductSkuId;
                if (string.IsNullOrWhiteSpace(skuId))
                {
                    var skuRes = await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.CreateSku(skuNameBox.Text));
                    if (!liveGuard.IsCurrent(stamp)) return;
                    skuId = skuRes["skuId"]!.GetValue<string>();
                    currentDraft = await liveApi.SendDraftAsync(stamp.Session.Token, CatalogIntents.LinkProduct(currentDraft.Id, currentDraft.Version, currentDraft.Revision, skuId));
                    if (!liveGuard.IsCurrent(stamp)) return;
                }
                var offerId = currentDraft.WarrantyCommitments.FirstOrDefault()?.OfferId;
                if (offerId == null)
                {
                    var existing = liveOffers.FirstOrDefault(o => o.BranchId == currentDraft.BranchId && o.SkuId == skuId);
                    if (localDemoMode) offerId = existing?.OfferId;
                    if (offerId == null)
                    {
                        var offRes = await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.CreateOffer(currentDraft.BranchId, skuId, qty, supply, rate));
                        if (!liveGuard.IsCurrent(stamp)) return;
                        offerId = offRes["offerId"]!.GetValue<string>();
                        await RefreshAdminLiveAsync();
                        if (!liveGuard.IsCurrent(stamp)) return;
                    }
                }
                if (localDemoMode)
                {
                    var evidence = new JsonObject
                    {
                        ["offerId"] = offerId,
                        ["merchantRegisteredAt"] = new DateTimeOffset(registered.SelectedDate ?? DateTime.Today).ToUniversalTime().ToString("O"),
                        ["offerListedAt"] = DateTimeOffset.UtcNow.ToString("O"),
                        ["completedOrders"] = int.Parse(orders.Text),
                        ["evidenceRef"] = opt.Approval.AgreementRef
                    };
                    if (!string.IsNullOrWhiteSpace(reliability.Text)) evidence["reliabilityPercent"] = decimal.Parse(NormalizeDecimalInput(reliability.Text), System.Globalization.CultureInfo.InvariantCulture);
                    if (!string.IsNullOrWhiteSpace(courierKm.Text)) evidence["courierRoadKm"] = decimal.Parse(NormalizeDecimalInput(courierKm.Text), System.Globalization.CultureInfo.InvariantCulture);
                    if (currentDraft.WarrantyCommitments.Count == 0)
                    {
                        await liveApi.SendJsonAsync(stamp.Session.Token,
                            WriteIntent.New("POST", ["v1", "admin", "acceptance", "offer-evidence"], evidence));
                        if (!liveGuard.IsCurrent(stamp)) return;
                    }
                    await liveApi.SendJsonAsync(stamp.Session.Token,
                        WriteIntent.New("POST", ["v1", "admin", "acceptance", "warranty-policy"], new()
                        {
                            ["submissionId"] = currentDraft.Id, ["revision"] = currentDraft.Revision, ["optionIndex"] = opt.Index,
                            ["startEvent"] = "delivery", ["serialRequired"] = serialRequired.IsChecked == true
                        }));
                    if (!liveGuard.IsCurrent(stamp)) return;
                }
                currentDraft = await liveApi.SendDraftAsync(stamp.Session.Token, CatalogIntents.CommitWarranty(
                    currentDraft.Id, currentDraft.Version, currentDraft.Revision, opt.Index, offerId,
                    currentDraft.MerchantId!, opt.Approval.AgreementRef));
                if (!liveGuard.IsCurrent(stamp)) return;
                liveSelectedAdminDraft = currentDraft;
                RefreshHeader();
                await RefreshAdminLiveAsync();
                status.Foreground = ColorBrush("#137333");
                status.Text = "تم ربط الصنف وتوثيق التزام المورد بنجاح (النشر لا يزال ينتظر خطوة التفعيل).";
            }
            catch (Exception ex) { status.Foreground = ColorBrush("#ab142a"); status.Text = ex.Message; }
        });

        publishBtn.Click += async (_, _) => await RunLiveActionAsync(async () =>
        {
            var stamp = liveGuard.Capture();
            if (stamp == null) return;
            if (!ShowReferencePrompt(dialog, "تأكيد التفعيل في بيئة الديمو",
                $"تفعيل الصنف «{currentDraft.Title}» للعرض التجريبي بعد التحقق من الضمان والتزام المورد؟", "تأكيد") || !liveGuard.IsCurrent(stamp)) return;
            try
            {
                currentDraft = await liveApi.SendDraftAsync(stamp.Session.Token, CatalogIntents.PublishSubmission(
                    currentDraft.Id, currentDraft.Version, currentDraft.Revision));
                if (!liveGuard.IsCurrent(stamp)) return;
                liveSelectedAdminDraft = currentDraft;
                RefreshHeader();
                await RefreshAdminLiveAsync();
                status.Foreground = ColorBrush("#137333");
                status.Text = "تم تفعيل الصنف في كتالوج الديمو.";
            }
            catch (Exception ex) { status.Foreground = ColorBrush("#ab142a"); status.Text = ex.Message; }
        });

        async Task SendDecisionAsync(string decision)
        {
            var stamp = liveGuard.Capture();
            if (stamp == null) return;
            try
            {
                var intent = CatalogIntents.DecideDraft(currentDraft.Id, decision, reasonBox.Text.Trim(), currentDraft.Version, currentDraft.Revision);
                if (!ShowReferencePrompt(dialog, "معاينة القرار",
                $"القرار: {decision}\nالسبب: {reasonBox.Text.Trim()}", "تأكيد") || !liveGuard.IsCurrent(stamp)) return;
                currentDraft = await liveApi.SendDraftAsync(stamp.Session.Token, intent);
                if (!liveGuard.IsCurrent(stamp)) return;
                liveSelectedAdminDraft = currentDraft;
                RefreshHeader();
                await RefreshAdminLiveAsync();
                status.Foreground = ColorBrush("#137333");
                status.Text = "تم حفظ قرار المراجعة.";
            }
            catch (Exception ex) { status.Foreground = ColorBrush("#ab142a"); status.Text = ex.Message; }
        }
        reqChangesBtn.Click += async (_, _) => await RunLiveActionAsync(() => SendDecisionAsync("request_changes"));
        rejectBtn.Click += async (_, _) => await RunLiveActionAsync(() => SendDecisionAsync("reject"));

        ShowReferenceDialog(dialog);
    }

    void ShowDeliveryPolicyDialog()
    {
        if (liveGuard == null || liveApi == null) return;
        var root = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        var mCombo = new ComboBox { ItemsSource = liveMerchants.ToArray(), DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 0, 8) };
        if (liveMerchants.Count > 0) mCombo.SelectedIndex = 0;
        var bCombo = new ComboBox { DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 0, 8) };
        var modeCombo = new ComboBox { ItemsSource = new[] { "maqtoop", "self" }, SelectedIndex = 0, Margin = new Thickness(0, 0, 0, 8) };
        var codCheck = new CheckBox { Content = "السماح بالدفع عند الاستلام (COD) داخل صنعاء", Margin = new Thickness(0, 0, 0, 8) };
        var kmBox = new TextBox { Text = "5.00", FlowDirection = FlowDirection.LeftToRight, Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 8) };
        var opsCheck = new CheckBox { Content = "موافقة العمليات على رفع الحد حتى 8 كم", Margin = new Thickness(0, 0, 0, 8) };
        var noteBox = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 8), ToolTip = "ملاحظة الموافقة" };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        var saveBtn = new Button { Content = "حفظ سياسة التوصيل", Padding = new Thickness(12, 6, 12, 6), Background = ColorBrush("#e60022"), Foreground = Brushes.White };

        root.Children.Add(new TextBlock { Text = "التاجر / المطعم:" }); root.Children.Add(mCombo);
        root.Children.Add(new TextBlock { Text = "الفرع:" }); root.Children.Add(bCombo);
        root.Children.Add(new TextBlock { Text = "المسؤول عن التوصيل (self = الفرع / maqtoop = مقطوب):" }); root.Children.Add(modeCombo);
        root.Children.Add(codCheck);
        root.Children.Add(new TextBlock { Text = "حد مسافة الطريق بالكيلومتر (5 افتراضي، 8 بموافقة العمليات):" }); root.Children.Add(kmBox);
        root.Children.Add(opsCheck);
        root.Children.Add(new TextBlock { Text = "مرجع موافقة العمليات:" }); root.Children.Add(noteBox);
        root.Children.Add(saveBtn); root.Children.Add(status);

        var dialog = new Window
        {
            Owner = this, Title = "ضبط سياسة التوصيل وحد COD", Content = new ScrollViewer { Content = root },
            Width = 460, Height = 520, FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        mCombo.SelectionChanged += async (_, _) =>
        {
            var stamp = liveGuard.Capture();
            if (stamp == null || mCombo.SelectedItem is not OptionItem m) return;
            var p = await liveApi.GetAdminBranchesAsync(stamp.Session.Token, m.Id);
            bCombo.ItemsSource = p.Items;
            if (p.Items.Count > 0) bCombo.SelectedIndex = 0;
        };
        if (mCombo.SelectedItem is OptionItem initM)
        {
            _ = Dispatcher.InvokeAsync(async () =>
            {
                var stamp = liveGuard.Capture();
                if (stamp == null) return;
                var p = await liveApi.GetAdminBranchesAsync(stamp.Session.Token, initM.Id);
                bCombo.ItemsSource = p.Items;
                if (p.Items.Count > 0) bCombo.SelectedIndex = 0;
            });
        }

        saveBtn.Click += async (_, _) =>
        {
            var stamp = liveGuard.Capture();
            if (stamp == null || bCombo.SelectedItem is not OptionItem br) { status.Text = "اختر فرعًا."; return; }
            if (!TryParsePositiveAmount(kmBox.Text, out var km)) { status.Text = "أدخل مسافة صالحة."; return; }
            try
            {
                var res = await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.SetDeliveryPolicy(
                    br.Id, 1, modeCombo.SelectedItem?.ToString() ?? "maqtoop",
                    codCheck.IsChecked == true, km, opsCheck.IsChecked == true, noteBox.Text.Trim()));
                status.Foreground = ColorBrush("#137333");
                status.Text = $"تم حفظ السياسة للفرع {br.Label} (v{res["version"]}).";
            }
            catch (Exception ex) { status.Foreground = ColorBrush("#ab142a"); status.Text = ex.Message; }
        };
        ShowReferenceDialog(dialog);
    }

    async Task ShowAuditDialogAsync()
    {
        if (liveGuard == null || liveApi == null) return;
        var stamp = liveGuard.Capture();
        if (stamp == null) return;
        try
        {
            var audit = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "admin", "audit"]);
            var lines = (audit["items"] as JsonArray)?.Select(x =>
                $"{x!["recordedAt"]} · {x["actor"]} · {x["operation"]} · {x["resource"]} ({x["fromVersion"]}→{x["toVersion"]})") ?? [];
            ShowLiveMessage("سجل التدقيق", string.Join("\n", lines.DefaultIfEmpty("لا توجد أحداث تدقيق بعد.")));
        }
        catch (Exception ex) { ShowLiveMessage("سجل التدقيق", ex.Message); }
    }

    void ToggleSelectedAdminAccount()
    {
        if (liveGuard == null || liveApi == null || activeTables.FirstOrDefault() is not { } tbl || selectedReferenceRow == null)
        { ShowLiveMessage("إدارة الحسابات", "حدد حسابًا من الجدول أولًا."); return; }
        var idx = tbl.All.IndexOf(selectedReferenceRow);
        if (idx < 0 || idx >= liveAccounts.Count) return;
        ToggleDeskAccount(liveAccounts[idx]);
    }

    void ToggleDeskAccount(AdminAccountItem target)
    {
        if (liveGuard == null || liveApi == null) return;
        var enable = !target.Active;
        var stamp = liveGuard.Capture();
        if (stamp == null) return;
        var confirm = ShowReferencePrompt(this, "تأكيد", $"{(enable ? "تفعيل" : "تعطيل")} الحساب {target.LoginName}؟", "تأكيد");
        if (!confirm || !liveGuard.IsCurrent(stamp)) return;
        _ = Dispatcher.InvokeAsync(async () =>
        {
            if (!liveGuard.IsCurrent(stamp)) return;
            try
            {
                await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.ToggleAccount(target.Id, enable));
                await RefreshAdminLiveAsync();
            }
            catch (Exception ex) { ShowLiveMessage("تعذر تنفيذ العملية", ex.Message); }
        });
    }
#endif
}
