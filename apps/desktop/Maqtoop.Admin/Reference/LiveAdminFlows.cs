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
                .Select(row => $"{row["id"]} · {row["title"]} · {(row["branchName"] ?? row["branchId"])} · {row["total"]} ر.ي · {(row["cashier"] ?? "—")}");
            ShowLiveMessage("فواتير البيع الحضوري", string.Join("\n", invoices.DefaultIfEmpty("لا توجد فواتير مسجلة.")));
        }
        catch (Exception ex)
        {
            if (liveGuard.IsCurrent(stamp) && !liveGuard.HandleDenied(ex, stamp))
                ShowLiveMessage("تعذر فتح الفواتير", Maqtoop.Desktop.Core.OperatorMessage.For(ex));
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
            var merchantsPage = await liveApi.GetMerchantsAsync(token);
            if (!liveGuard.IsCurrent(stamp)) return;
            var allMerchants = merchantsPage.Items.ToList();
            var merchantCursors = new HashSet<string>();
            while (merchantsPage.HasMore && merchantsPage.NextCursor is { } mCursor && merchantCursors.Add(mCursor))
            {
                merchantsPage = await liveApi.GetMerchantsAsync(token, cursor: mCursor);
                if (!liveGuard.IsCurrent(stamp)) return;
                allMerchants.AddRange(merchantsPage.Items);
            }
            liveMerchants.Clear(); liveMerchants.AddRange(allMerchants.DistinctBy(m => m.Id));

            var drafts = await liveApi.ListDraftsAsync(token, "admin", new DraftFilter(State: "all", Limit: 50));
            if (!liveGuard.IsCurrent(stamp)) return;
            var allDrafts = drafts.Items.ToList();
            var draftCursors = new HashSet<string>();
            while (drafts.HasMore && drafts.NextCursor is { } dCursor && draftCursors.Add(dCursor))
            {
                drafts = await liveApi.ListDraftsAsync(token, "admin", new DraftFilter(State: "all", Limit: 50), dCursor);
                if (!liveGuard.IsCurrent(stamp)) return;
                allDrafts.AddRange(drafts.Items);
            }
            liveAdminDrafts.Clear(); liveAdminDrafts.AddRange(allDrafts.DistinctBy(d => d.Id));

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

            await RefreshAdminPreferencesAsync(stamp);
            if (!liveGuard.IsCurrent(stamp)) return;

            deskRefreshFailed = false;
            if (DeskTitles.ContainsKey(current) && current is "A11" or "A08" or "A46" or "A02" or "A03" or "A06" or "A07" or "A09" or "A28" or "A32" or "A48" or "A59" or "A74") Navigate(current, false);
        }
        catch (Exception ex)
        {
            if (!liveGuard.IsCurrent(stamp) || liveGuard.HandleDenied(ex, stamp)) return;
            deskRefreshFailed = true;
            if (DeskTitles.ContainsKey(current)) MountDesk();
            activity.Text = Maqtoop.Desktop.Core.OperatorMessage.For(ex);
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
                ShowLiveMessage("مراجعة المنتج", "افتح الكتالوج واختر مسودة المنتج أولًا.");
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
                catch (Exception ex) { ShowLiveMessage("تعذر الإسناد", Maqtoop.Desktop.Core.OperatorMessage.For(ex)); }
            });
        });
    }

    OptionItem? reviewBranch;
    int reviewOpenAttempt;
    async Task OpenAdminDraftLiveAsync(string draftId)
    {
        if (liveGuard == null || liveApi == null) return;
        var stamp = liveGuard.Capture();
        if (stamp == null) return;
        var attempt=++reviewOpenAttempt;
        var originalScreen=current;
        try
        {
            var fresh = await liveApi.GetDraftAsync(stamp.Session.Token, "admin", draftId);
            if (!liveGuard.IsCurrent(stamp) || attempt!=reviewOpenAttempt || current!=originalScreen) return;
            var images=new List<System.Windows.Media.Imaging.BitmapSource>();
            foreach (var assetId in fresh.MediaIds)
            {
                var bytes = await liveApi.GetImageAsync(stamp.Session.Token, "admin", assetId);
                if (!liveGuard.IsCurrent(stamp) || attempt!=reviewOpenAttempt || current!=originalScreen) return;
                images.Add(ImageUtil.FromBytes(bytes));
            }
            var reviewed=WithReviewedSupplier(fresh);
            if(reviewed.MerchantId==null || reviewed.MerchantName==null)
            {
                await RefreshAdminLiveAsync();
                if (!liveGuard.IsCurrent(stamp) || attempt!=reviewOpenAttempt || current!=originalScreen) return;
                reviewed=WithReviewedSupplier(fresh);
            }
            OptionItem? branch=null;
            if(reviewed.MerchantId is {} merchantId)
            {
                try
                {
                    string? cursor=null;
                    do
                    {
                        var page=await liveApi.GetAdminBranchesAsync(stamp.Session.Token,merchantId,cursor:cursor);
                        if (!liveGuard.IsCurrent(stamp) || attempt!=reviewOpenAttempt || current!=originalScreen) return;
                        branch=page.Items.FirstOrDefault(item=>item.Id==fresh.BranchId);
                        cursor=page.HasMore && page.NextCursor!=cursor ? page.NextCursor : null;
                    } while(branch==null && cursor!=null);
                }
                catch(ApiException ex) when(ex.Status==403) { /* Catalog access can exclude account management. */ }
            }
            if (!liveGuard.IsCurrent(stamp) || attempt!=reviewOpenAttempt || current!=originalScreen) return;
            reviewBranch=branch;
            liveAdminImages.Clear();
            liveAdminImages.AddRange(images);
            liveSelectedAdminDraft = reviewed;
            Navigate("A09", true);
        }
        catch (Exception ex)
        {
            if (liveGuard.HandleDenied(ex, stamp)) return;
            ShowLiveMessage("تعذر تحميل المسودة", Maqtoop.Desktop.Core.OperatorMessage.For(ex));
        }
    }

    async Task ShowAdminRevisionsDialogAsync(Draft draft)
    {
        if (liveGuard == null || liveApi == null) return;
        var stamp = liveGuard.Capture();
        if (stamp == null) return;
        var revisions = new List<RevisionRecord>();
        string? nextCursor = null;
        var hasMore = false;
        var root = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        var status = new TextBlock { Text = "جارٍ تحميل سجل النسخ…", TextWrapping = TextWrapping.Wrap, Foreground = ColorBrush("#535761"), Margin = new Thickness(0, 0, 0, 8) };
        var revPicker = new ComboBox { DisplayMemberPath = "Revision", Margin = new Thickness(0, 4, 0, 6) };
        var fromPicker = new ComboBox { DisplayMemberPath = "Revision", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var toPicker = new ComboBox { DisplayMemberPath = "Revision", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var loadMoreBtn = new Button { Content = "تحميل نسخ إضافية", Padding = new Thickness(10, 5, 10, 5), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
        var openRevBtn = new Button { Content = "عرض النسخة", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 8, 0) };
        var compareBtn = new Button { Content = "مقارنة النسختين", Padding = new Thickness(10, 5, 10, 5), Background = ColorBrush("#e60022"), Foreground = Brushes.White };
        var detailPanel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var imagesWrap = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };

        root.Children.Add(new TextBlock { Text = $"{draft.Title} · v{draft.Version}/r{draft.Revision}", FontWeight = FontWeights.Bold, FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        root.Children.Add(status);
        root.Children.Add(new TextBlock { Text = "اختيار نسخة للعرض:" });
        root.Children.Add(revPicker);
        var revActions = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        revActions.Children.Add(openRevBtn);
        revActions.Children.Add(loadMoreBtn);
        root.Children.Add(revActions);
        root.Children.Add(new TextBlock { Text = "مقارنة بين نسختين:", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 6, 0, 4) });
        var cmpRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        cmpRow.Children.Add(new TextBlock { Text = "من:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        cmpRow.Children.Add(fromPicker);
        cmpRow.Children.Add(new TextBlock { Text = "إلى:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        cmpRow.Children.Add(toPicker);
        cmpRow.Children.Add(compareBtn);
        root.Children.Add(cmpRow);
        root.Children.Add(detailPanel);
        root.Children.Add(imagesWrap);

        var scroll = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var dialog = new Window
        {
            Owner = this, Title = "سجل النسخ ومقارنة التغييرات", Content = scroll,
            Width = 620, Height = 640, FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        void BindPickers()
        {
            var items = revisions.ToArray();
            revPicker.ItemsSource = items;
            fromPicker.ItemsSource = items;
            toPicker.ItemsSource = items;
            if (items.Length > 0)
            {
                if (revPicker.SelectedIndex < 0) revPicker.SelectedIndex = 0;
                if (toPicker.SelectedIndex < 0) toPicker.SelectedIndex = 0;
                if (fromPicker.SelectedIndex < 0) fromPicker.SelectedIndex = Math.Min(1, items.Length - 1);
            }
            loadMoreBtn.Visibility = hasMore ? Visibility.Visible : Visibility.Collapsed;
        }

        async Task LoadPageAsync(bool more)
        {
            if (!liveGuard.IsCurrent(stamp)) return;
            try
            {
                var p = await liveApi.GetRevisionsAsync(stamp.Session.Token, "admin", draft.Id, more ? nextCursor : null);
                if (!liveGuard.IsCurrent(stamp)) return;
                if (!more) revisions.Clear();
                foreach (var item in p.Items)
                    if (!revisions.Any(x => x.Revision == item.Revision)) revisions.Add(item);
                hasMore = p.HasMore;
                nextCursor = p.NextCursor;
                BindPickers();
                status.Foreground = ColorBrush("#535761");
                status.Text = revisions.Count == 0 ? "لا توجد نسخ محفوظة." : $"تم تحميل {revisions.Count} نسخة.";
            }
            catch (Exception ex)
            {
                if (!liveGuard.IsCurrent(stamp) || liveGuard.HandleDenied(ex, stamp)) return;
                status.Foreground = ColorBrush("#ab142a");
                status.Text = Maqtoop.Desktop.Core.OperatorMessage.For(ex);
            }
        }

        openRevBtn.Click += async (_, _) => await RunLiveActionAsync(async () =>
        {
            if (!liveGuard.IsCurrent(stamp) || revPicker.SelectedItem is not RevisionRecord sel) return;
            detailPanel.Children.Clear(); imagesWrap.Children.Clear();
            try
            {
                var full = await liveApi.GetRevisionAsync(stamp.Session.Token, "admin", draft.Id, sel.Revision);
                if (!liveGuard.IsCurrent(stamp)) return;
                detailPanel.Children.Add(new TextBlock { Text = $"النسخة {full.Revision} · {full.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm}", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) });
                if (full.Content != null)
                {
                    foreach (var kv in full.Content)
                        detailPanel.Children.Add(new TextBlock { Text = $"{kv.Key}: {kv.Value}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
                }
                foreach (var mid in full.MediaIds)
                {
                    var bytes = await liveApi.GetImageAsync(stamp.Session.Token, "admin", mid);
                    if (!liveGuard.IsCurrent(stamp)) return;
                    imagesWrap.Children.Add(new Image { Source = ImageUtil.FromBytes(bytes), Width = 140, Height = 110, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 8, 8) });
                }
            }
            catch (Exception ex)
            {
                if (!liveGuard.IsCurrent(stamp) || liveGuard.HandleDenied(ex, stamp)) return;
                status.Foreground = ColorBrush("#ab142a");
                status.Text = Maqtoop.Desktop.Core.OperatorMessage.For(ex);
            }
        });

        compareBtn.Click += async (_, _) => await RunLiveActionAsync(async () =>
        {
            if (!liveGuard.IsCurrent(stamp) || fromPicker.SelectedItem is not RevisionRecord fromRev || toPicker.SelectedItem is not RevisionRecord toRev) return;
            detailPanel.Children.Clear(); imagesWrap.Children.Clear();
            try
            {
                var cmp = await liveApi.CompareAsync(stamp.Session.Token, "admin", draft.Id, fromRev.Revision, toRev.Revision);
                if (!liveGuard.IsCurrent(stamp)) return;
                detailPanel.Children.Add(new TextBlock { Text = $"المقارنة من النسخة {fromRev.Revision} إلى {toRev.Revision}", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) });
                var changes = cmp["changes"] as JsonArray;
                if (changes == null || changes.Count == 0)
                {
                    detailPanel.Children.Add(new TextBlock { Text = "لا توجد تغييرات بين النسختين.", Foreground = ColorBrush("#535761") });
                }
                else
                {
                    foreach (var ch in changes.OfType<JsonObject>())
                    {
                        var field = ch["field"]?.ToString() ?? "";
                        var before = ch["fromPresent"]?.GetValue<bool>() == false ? "غير موجود" : ch["from"]?.ToString() ?? "فارغ";
                        var after = ch["toPresent"]?.GetValue<bool>() == false ? "غير موجود" : ch["to"]?.ToString() ?? "فارغ";
                        detailPanel.Children.Add(new TextBlock { Text = $"• {field}: «{before}» ← «{after}»", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3) });
                    }
                }
            }
            catch (Exception ex)
            {
                if (!liveGuard.IsCurrent(stamp) || liveGuard.HandleDenied(ex, stamp)) return;
                status.Foreground = ColorBrush("#ab142a");
                status.Text = Maqtoop.Desktop.Core.OperatorMessage.For(ex);
            }
        });

        loadMoreBtn.Click += async (_, _) => await RunLiveActionAsync(() => LoadPageAsync(true));
        dialog.Loaded += async (_, _) => await LoadPageAsync(false);
        ShowReferenceDialog(dialog);
    }

    sealed record AccountBranchAccessRow(string BranchId, string DisplayName, bool Active, int Version)
    {
        public string Label => $"{DisplayName} · {(Active ? "مخوّل" : "غير مخوّل")}";
    }

    void ShowAdminOnboardingDialog(string defaultRole = "merchant", string? preselectedMerchantId = null)
    {
        if (liveGuard == null || liveApi == null) return;
        var root = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = ColorBrush("#ab142a"), Margin = new Thickness(0, 0, 0, 10) };

        // 1. Create Merchant
        root.Children.Add(new TextBlock { Text = "1) إنشاء تاجر جديد", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) });
        var merchantName = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6), ToolTip = "اسم التاجر / الشركة" };
        var createMerchantBtn = new Button { Content = "إنشاء التاجر", Padding = new Thickness(10, 6, 10, 6), HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(new TextBlock {Text="اسم المنشأة الجديدة"}); root.Children.Add(merchantName);
        TextBox ContactField(string title,int maximum)
        {
            var field=new TextBox { Padding=new Thickness(6),Margin=new Thickness(0,0,0,6),MaxLength=maximum };
            System.Windows.Automation.AutomationProperties.SetName(field,title);
            root.Children.Add(new TextBlock {Text=title});
            root.Children.Add(field);
            return field;
        }
        var merchantPhone=ContactField("هاتف المنشأة",24);
        merchantPhone.FlowDirection=FlowDirection.LeftToRight;
        const string phoneError="أدخل هاتفًا من 7 إلى 15 رقمًا أو اتركه فارغًا.";
        merchantPhone.TextChanged+=(_,_)=>{if(status.Text==phoneError)status.Text="";};
        merchantPhone.LostKeyboardFocus+=(_,_)=>merchantPhone.Text=NormalizePhone(merchantPhone.Text);
        static string NormalizePhone(string text)=>string.Concat(text.Trim().Where(c=>!char.IsWhiteSpace(c) && c!='-')
            .Select(c=>c is >= '٠' and <= '٩' ? (char)('0'+c-'٠') : c));
        var merchantCity=ContactField("مدينة المنشأة",100);
        var agreementState=new ComboBox {ItemsSource=new[]{"غير محددة","قيد المراجعة","موقعة"},SelectedIndex=0,
            Margin=new Thickness(0,0,0,6),Padding=new Thickness(6)};
        System.Windows.Automation.AutomationProperties.SetName(agreementState,"حالة الاتفاقية");
        root.Children.Add(new TextBlock{Text="حالة الاتفاقية حسب المستندات المتاحة"});
        root.Children.Add(agreementState);
        root.Children.Add(createMerchantBtn);

        // 2. Create Branch
        root.Children.Add(new TextBlock { Text = "2) فتح فرع للتاجر", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 4) });
        var merchantCombo = new ComboBox { ItemsSource = liveMerchants.ToArray(), DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 0, 6) };
        if (liveMerchants.Count > 0)
        {
            var idx = preselectedMerchantId != null ? liveMerchants.FindIndex(x => x.Id == preselectedMerchantId) : 0;
            merchantCombo.SelectedIndex = idx >= 0 ? idx : 0;
        }
        var branchName = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6), ToolTip = "اسم الفرع" };
        var restaurantCheck = new CheckBox { Content = "مطعم يتيح الدفع عند الاستلام ضمن نطاق التوصيل", Margin = new Thickness(0, 0, 0, 6) };
        var createBranchBtn = new Button { Content = "إنشاء الفرع", Padding = new Thickness(10, 6, 10, 6), HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(new TextBlock {Text="اختر التاجر المسجل أو أكمل إعداد التاجر الجديد"}); root.Children.Add(merchantCombo); root.Children.Add(new TextBlock {Text="اسم الفرع الجديد"}); root.Children.Add(branchName);
        var branchCity=ContactField("مدينة الفرع",100);
        branchCity.Text=(merchantCombo.SelectedItem as OptionItem)?.City ?? "صنعاء";
        merchantCombo.SelectionChanged+=(_,_)=>branchCity.Text=(merchantCombo.SelectedItem as OptionItem)?.City ?? "صنعاء";
        root.Children.Add(restaurantCheck); root.Children.Add(createBranchBtn);

        var merchantSteps=root.Children.Cast<UIElement>().ToList();
        // 3. Create Account + Grant Branch
        var accountHeading=new TextBlock { FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 4) };
        root.Children.Add(accountHeading);
        var rolesList = new[] { "merchant", "courier", "customer", "admin" };
        var actorCombo = new ComboBox { ItemsSource = new[] { "تاجر", "مندوب", "عميل", "مدير" }, SelectedIndex = Math.Max(0, Array.IndexOf(rolesList, defaultRole)), Margin = new Thickness(0, 0, 0, 6) };
        var displayName = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6), ToolTip = "الاسم الظاهر للمستخدم" };
        var loginBox = new TextBox { Padding = new Thickness(6), FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 0, 0, 6), ToolTip = "اسم الدخول (a-z0-9._+@-)" };
        var passBox = new PasswordBox { Padding = new Thickness(6), FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 0, 0, 6), ToolTip = "كلمة المرور (12 حرفًا فأكثر)" };
        var branchCombo = new ComboBox { DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 0, 6) };
        var createAccBtn = new Button { Content = "إنشاء الحساب وتفويض الفرع", Padding = new Thickness(12, 6, 12, 6), Background = ColorBrush("#e60022"), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };

        root.Children.Add(new TextBlock { Text = "نوع الحساب", FontSize = 11, Foreground = ColorBrush("#626774") });
        root.Children.Add(actorCombo);
        root.Children.Add(new TextBlock { Text = "الاسم الكامل:", FontSize = 11, Foreground = ColorBrush("#626774") });
        root.Children.Add(displayName);
        root.Children.Add(new TextBlock { Text = "اسم الدخول بحروف إنجليزية وأرقام", FontSize = 11, Foreground = ColorBrush("#626774") });
        root.Children.Add(loginBox);
        root.Children.Add(new TextBlock { Text = "كلمة المرور (12 حرفًا على الأقل)", FontSize = 11, Foreground = ColorBrush("#626774") });
        root.Children.Add(passBox);
        var branchHeading=new TextBlock { Text = "الفرع المخول للتاجر", FontSize = 11, Foreground = ColorBrush("#626774") };
        root.Children.Add(branchHeading);
        root.Children.Add(branchCombo);
        root.Children.Add(createAccBtn);

        var accessStart=root.Children.Count;
        // 4. Grant or Revoke Branch Access for Existing Merchant Account
        root.Children.Add(new TextBlock { Text = "إدارة صلاحيات حساب موجود", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 4) });
        var merchantAccounts = liveAccounts.Where(a => a.Role == "merchant").ToArray();
        var existingAccCombo = new ComboBox { ItemsSource = merchantAccounts, DisplayMemberPath = "LoginName", Margin = new Thickness(0, 0, 0, 6) };
        if (merchantAccounts.Length > 0) existingAccCombo.SelectedIndex = 0;
        var accessBranchCombo = new ComboBox { DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 0, 6) };
        var grantReasonBox = new TextBox { Text = "تفويض فرع من لوحة الإدارة", Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6) };
        var accessBtns = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        var grantExistingBtn = new Button { Content = "منح صلاحية الفرع للحساب", Padding = new Thickness(10, 6, 10, 6), Background = ColorBrush("#e60022"), Foreground = Brushes.White, Margin = new Thickness(0, 0, 8, 0) };
        var revokeExistingBtn = new Button { Content = "سحب صلاحية الفرع", Padding = new Thickness(10, 6, 10, 6) };
        accessBtns.Children.Add(grantExistingBtn);
        accessBtns.Children.Add(revokeExistingBtn);
        root.Children.Add(new TextBlock { Text = "حساب التاجر القائم:", FontSize = 11, Foreground = ColorBrush("#626774") });
        root.Children.Add(existingAccCombo);
        root.Children.Add(new TextBlock { Text = "الفرع وحالة التفويض:", FontSize = 11, Foreground = ColorBrush("#626774") });
        root.Children.Add(accessBranchCombo);
        root.Children.Add(new TextBlock { Text = "سبب التعديل (مطلوب):", FontSize = 11, Foreground = ColorBrush("#626774") });
        root.Children.Add(grantReasonBox);
        root.Children.Add(accessBtns);

        void Identify(FrameworkElement control, string label) =>
            System.Windows.Automation.AutomationProperties.SetName(control, label);
        Identify(merchantName,"اسم المنشأة"); Identify(branchName,"اسم الفرع");
        Identify(merchantCombo,"التاجر المسجل"); Identify(branchCombo,"الفرع المخول");
        Identify(displayName,"الاسم الكامل"); Identify(loginBox,"اسم دخول الحساب"); Identify(passBox,"كلمة مرور الحساب");
        merchantSteps.AddRange(root.Children.Cast<UIElement>().Skip(accessStart));
        merchantSteps.Add(branchHeading);
        merchantSteps.Add(branchCombo);
        Identify(actorCombo,"نوع الحساب");
        void UpdateRole()
        {
            var merchant = actorCombo.SelectedIndex == 0;
            foreach(var part in merchantSteps)part.Visibility=merchant ? Visibility.Visible : Visibility.Collapsed;
            accountHeading.Text=merchant ? "3) إنشاء حساب دخول وتفويض فرع" : $"إنشاء حساب {actorCombo.SelectedItem}";
            status.Text=merchant ? "اختر تاجرًا مسجلًا أو ابدأ بإنشاء تاجر جديد. للحساب الموجود انتقل إلى إدارة الصلاحيات." : "راجع نوع الحساب ثم أدخل بيانات الدخول.";
            branchCombo.IsEnabled = merchant;
            createAccBtn.Content = merchant ? "إنشاء الحساب وتفويض الفرع" : "إنشاء الحساب";
        }
        actorCombo.SelectionChanged += (_,_) => UpdateRole();
        UpdateRole();
        status.Margin = new Thickness(16,10,16,10);
        status.Foreground = ColorBrush("#475569");

        var scroll = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var layout = new DockPanel();
        DockPanel.SetDock(status,Dock.Bottom);
        layout.Children.Add(status);
        layout.Children.Add(scroll);
        var dialog = new Window
        {
            Owner = this, Title = "فتح حساب وفرع وتفويض صلاحية", Content = layout, Width = 590, Height = Math.Min(800, SystemParameters.WorkArea.Height - 38), FlowDirection=FlowDirection.RightToLeft,
            FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        int branchRequest=0, accessRequest=0;
        async Task ReloadBranchesForSelectedMerchant(string? preferred = null)
        {
            var request=++branchRequest; branchCombo.ItemsSource=null;
            var stamp = liveGuard.Capture();
            if (stamp == null || merchantCombo.SelectedItem is not OptionItem m) return;
            var items = new List<OptionItem>();
            var cursors = new HashSet<string>();
            string? cursor=null;
            do
            {
                var page=await liveApi.GetAdminBranchesAsync(stamp.Session.Token,m.Id,cursor:cursor);
                if (!liveGuard.IsCurrent(stamp) || request!=branchRequest || !Equals(merchantCombo.SelectedItem,m)) return;
                items.AddRange(page.Items);
                cursor=page.HasMore?page.NextCursor:null;
            } while(cursor!=null && cursors.Add(cursor));
            branchCombo.ItemsSource=items;
            branchCombo.SelectedItem=preferred==null ? (items.Count==1?items[0]:null) : items.Find(b=>b.Id==preferred);
        }
        async Task ReloadAccountAccessAsync()
        {
            var request=++accessRequest; accessBranchCombo.ItemsSource=null;
            var stamp = liveGuard.Capture();
            if (stamp == null || existingAccCombo.SelectedItem is not AdminAccountItem acc)
            {
                accessBranchCombo.ItemsSource = Array.Empty<AccountBranchAccessRow>();
                return;
            }
            var accessRes = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "admin", "accounts", acc.Id, "branches"]);
            if (!liveGuard.IsCurrent(stamp)) return;
            var names = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(acc.MerchantId))
            {
                var brPage = await liveApi.GetAdminBranchesAsync(stamp.Session.Token, acc.MerchantId);
                if (!liveGuard.IsCurrent(stamp)) return;
                foreach (var b in brPage.Items) names[b.Id] = b.Label;
            }
            var rows = (accessRes["items"] as JsonArray)?.OfType<JsonObject>().Select(item =>
            {
                var bid = item["branchId"]!.GetValue<string>();
                return new AccountBranchAccessRow(
                    bid,
                    names.GetValueOrDefault(bid, $"الفرع {bid}"),
                    item["active"]?.GetValue<bool>() ?? false,
                    item["version"]?.GetValue<int>() ?? 0);
            }).ToArray() ?? [];
            if(request!=accessRequest || !Equals(existingAccCombo.SelectedItem,acc))return;
            accessBranchCombo.ItemsSource = rows;
            if (rows.Length > 0) accessBranchCombo.SelectedIndex = 0;
        }
        void Error(string message) {status.Foreground=ColorBrush("#ab142a"); status.Text=message;}
        async Task LoadOptions(bool merchant)
        {
            try { if(merchant) await ReloadBranchesForSelectedMerchant(); else await ReloadAccountAccessAsync(); }
            catch { Error("تعذر تحميل الفروع. تحقق من الاتصال وأعد اختيار الحساب أو التاجر."); }
        }
        merchantCombo.SelectionChanged += (_, _) => { branchName.Clear(); _=LoadOptions(true); };
        existingAccCombo.SelectionChanged += (_, _) => _=LoadOptions(false);
        _=LoadOptions(true);
        _=LoadOptions(false);

        async Task ApplyBranchAccessAsync(bool grant)
        {
            var stamp = liveGuard.Capture();
            if (stamp == null || existingAccCombo.SelectedItem is not AdminAccountItem acc || accessBranchCombo.SelectedItem is not AccountBranchAccessRow br)
            {
                status.Foreground = ColorBrush("#ab142a");
                status.Text = "اختر حساب تاجر وفرعًا أولًا.";
                return;
            }
            var reason = grantReasonBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(reason))
            {
                status.Foreground = ColorBrush("#ab142a");
                status.Text = "أدخل سبب التعديل.";
                return;
            }
            root.IsEnabled=false;
            try
            {
                var intent = grant
                    ? CatalogIntents.GrantBranch(acc.Id, br.BranchId, br.Version, reason)
                    : WriteIntent.New("POST", ["v1", "admin", "accounts", acc.Id, "branches", br.BranchId, "revoke"],
                        new() { ["expectedVersion"] = br.Version, ["reason"] = reason });
                await liveApi.SendJsonAsync(stamp.Session.Token, intent);
                await ReloadAccountAccessAsync();
                status.Foreground = ColorBrush("#137333");
                status.Text = grant
                    ? $"تم منح صلاحية {br.DisplayName} للحساب {acc.LoginName}."
                    : $"تم سحب صلاحية {br.DisplayName} من الحساب {acc.LoginName}.";
            }
            catch { Error("تعذر تأكيد العملية. حدّث القائمة وتحقق من النتيجة قبل إعادة المحاولة."); }
            finally {root.IsEnabled=true;}
        }
        grantExistingBtn.Click += async (_, _) => await ApplyBranchAccessAsync(true);
        revokeExistingBtn.Click += async (_, _) => await ApplyBranchAccessAsync(false);

        createMerchantBtn.Click += async (_, _) =>
        {
            var stamp = liveGuard.Capture();
            if (stamp == null || string.IsNullOrWhiteSpace(merchantName.Text)) { status.Text = "أدخل اسم التاجر."; return; }
            bool persisted=false;
            root.IsEnabled=false;
            try
            {
                var phone=NormalizePhone(merchantPhone.Text);
                if(phone.Length>0 && !System.Text.RegularExpressions.Regex.IsMatch(phone,@"^[+]?[0-9]{7,15}$"))
                {Error(phoneError);merchantPhone.BringIntoView();return;}
                var agreement=agreementState.SelectedIndex switch {1=>"pending",2=>"signed",_=>"unspecified"};
                var created = await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.CreateMerchant(
                    merchantName.Text,phone,merchantCity.Text,agreement));
                var createdId = created["merchantId"]!.GetValue<string>();
                persisted=true;
                if(!liveGuard.IsCurrent(stamp))return;
                merchantName.Clear();merchantPhone.Clear();merchantCity.Clear();agreementState.SelectedIndex=0;
                await RefreshAdminLiveAsync();
                if(!liveGuard.IsCurrent(stamp))return;
                var list = liveMerchants.ToArray();
                merchantCombo.ItemsSource = list;
                var idx = createdId != null ? Array.FindIndex(list, x => x.Id == createdId) : -1;
                merchantCombo.SelectedIndex = idx;
                if(idx<0){Error("تم إنشاء التاجر. حدّث القائمة قبل المتابعة."); return;}
                await ReloadBranchesForSelectedMerchant();
                status.Foreground = ColorBrush("#137333");
                status.Text = "تم حفظ التاجر. أدخل اسم الفرع ثم اختر إنشاء الفرع.";
                branchName.Focus(); branchName.BringIntoView();
            }
            catch { Error(persisted ? "حُفظت البيانات وتعذّر تحديث القائمة. أعد فتح الإعداد واختر السجل الموجود لإكماله." :
                "تعذر تأكيد العملية. حدّث القائمة وتحقق من النتيجة قبل إعادة المحاولة."); }
            finally {root.IsEnabled=true;}
        };

        createBranchBtn.Click += async (_, _) =>
        {
            var stamp = liveGuard.Capture();
            if (stamp == null || merchantCombo.SelectedItem is not OptionItem m || string.IsNullOrWhiteSpace(branchName.Text))
            { status.Text = "اختر تاجرًا وأدخل اسم الفرع."; return; }
            bool persisted=false;
            root.IsEnabled=false;
            try
            {
                var isRest = restaurantCheck.IsChecked == true;
                var city=branchCity.Text.Trim();
                if(city.Length==0){Error("أدخل مدينة الفرع.");return;}
                if(city is "صنعاء" or "Sanaa")city="Sanaa";
                if(isRest && city!="Sanaa"){Error("الدفع عند الاستلام متاح داخل صنعاء فقط. ألغِ الخيار لإنشاء الفرع.");return;}
                var createdBranch = await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.CreateBranch(
                    m.Id, branchName.Text, isRestaurant: isRest,
                    deliveryMode: isRest ? "self" : "maqtoop", codEnabled: isRest, codMaxRoadKm: "5.00",city:city));
                persisted=true;
                if(!liveGuard.IsCurrent(stamp))return;
                branchName.Clear();
                var savedId=createdBranch["branchId"]!.GetValue<string>();
                await ReloadBranchesForSelectedMerchant(savedId);
                if(!liveGuard.IsCurrent(stamp))return;
                if(branchCombo.SelectedItem is not OptionItem selected || selected.Id!=savedId)
                { Error("أُنشئ الفرع. أعد اختيار التاجر وحدّد الفرع قبل تفويض الحساب."); return; }
                status.Foreground = ColorBrush("#137333");
                status.Text = $"تم حفظ الفرع للتاجر {m.Label}. أكمل بيانات الدخول أو فوّض حسابًا موجودًا.";
                displayName.BringIntoView();
            }
            catch { Error(persisted ? "حُفظت البيانات وتعذّر تحديث القائمة. أعد فتح الإعداد واختر السجل الموجود لإكماله." :
                "تعذر تأكيد العملية. حدّث القائمة وتحقق من النتيجة قبل إعادة المحاولة."); }
            finally {root.IsEnabled=true;}
        };

        createAccBtn.Click += async (_, _) =>
        {
            var stamp = liveGuard.Capture();
            if(stamp==null || actorCombo.SelectedIndex<0)return;
            var roleName=rolesList[actorCombo.SelectedIndex];
            var selected=branchCombo.SelectedItem as OptionItem;
            var merchantId=roleName=="merchant"?(merchantCombo.SelectedItem as OptionItem)?.Id:null;
            if(roleName=="merchant" && (merchantId==null || selected==null))
            {
                Error("اختر التاجر والفرع قبل إنشاء الحساب. إذا لم يكن له فرع فأنشئه في الخطوة الثانية.");
                branchCombo.BringIntoView();
                return;
            }
            var login=loginBox.Text.Trim();
            var pass=passBox.Password;
            if(string.IsNullOrWhiteSpace(displayName.Text) || login.Length==0 || pass.Length<12)
            { Error("أكمل الاسم واسم الدخول وكلمة المرور (12 حرفًا فأكثر)."); return; }
            if(liveAccounts.Any(a=>string.Equals(a.LoginName,login,StringComparison.OrdinalIgnoreCase)))
            { Error("اسم الدخول مستخدم. اختر الحساب الموجود لإدارة صلاحياته أو استخدم اسمًا آخر."); return; }
            passBox.Clear();
            root.IsEnabled=false;
            string? accountId=null;
            try
            {
                var ident=await liveApi.SendJsonAsync(stamp.Session.Token,CatalogIntents.CreateIdentity(roleName,displayName.Text.Trim(),merchantId));
                if(!liveGuard.IsCurrent(stamp))return;
                var acc=await liveApi.SendJsonAsync(stamp.Session.Token,CatalogIntents.CreateAccount(ident["identityId"]!.GetValue<string>(),login,pass));
                accountId=acc["id"]!.GetValue<string>();
                if(!liveGuard.IsCurrent(stamp))return;
                if(roleName=="merchant")
                {
                    await liveApi.SendJsonAsync(stamp.Session.Token,CatalogIntents.GrantBranch(accountId,selected!.Id,0,"تفويض عند إنشاء الحساب"));
                    var access=await liveApi.GetJsonAsync(stamp.Session.Token,["v1","admin","accounts",accountId,"branches"]);
                    if(access["items"] is not JsonArray grants || !grants.OfType<JsonObject>().Any(row=>
                        row["branchId"]?.ToString()==selected.Id && row["active"]?.GetValue<bool>()==true))
                        throw new InvalidOperationException();
                }
                if(!liveGuard.IsCurrent(stamp))return;
                await RefreshAdminLiveAsync();
                var updated=liveAccounts.Where(a=>a.Role=="merchant").ToArray();
                existingAccCombo.ItemsSource=updated;
                existingAccCombo.SelectedItem=updated.FirstOrDefault(a=>a.Id==accountId);
                status.Foreground=ColorBrush("#137333");
                status.Text=roleName=="merchant" ? $"تم تفويض {login} على {selected!.Label}. افتح التاجر وسجّل الدخول ثم اختر المنتجات لإضافة صنف." : $"تم إنشاء حساب {login}.";
                loginBox.Clear();displayName.Clear();
            }
            catch
            {
                Error(accountId==null ? "تعذّر تأكيد إنشاء الحساب. راجع الحسابات وبيانات الدخول قبل المحاولة مجددًا." :
                    $"أُنشئ حساب {login}. تعذر تأكيد اكتمال الإعداد. أعد فتح إدارة الصلاحيات وتحقق من الحساب قبل أي محاولة جديدة.");
            }
            finally {root.IsEnabled=true;}
        };

        ShowReferenceDialog(dialog);
    }

    Draft WithReviewedSupplier(Draft detail)
    {
        // Only the admin review list carries the supplier. Never infer it from the selected row.
        var listed = liveAdminDrafts.FirstOrDefault(item => item.Id == detail.Id &&
            item.BranchId == detail.BranchId && item.Revision == detail.Revision);
        if (listed?.MerchantId == null || (detail.MerchantId != null && detail.MerchantId != listed.MerchantId))
            return detail;
        return detail with { MerchantId = listed.MerchantId, MerchantName = listed.MerchantName };
    }

    void ShowAdminWarrantyAndReviewDialog(Draft draft,bool changesOnly=false)
    {
        if (liveGuard == null || liveApi == null) return;
        var currentDraft = WithReviewedSupplier(draft);
        string ReviewTitle()
        {
            var state = currentDraft.Published ? "مفعّل" : currentDraft.State switch
            {
                "pending_review" => "بانتظار المراجعة", "changes_requested" => "مطلوب تعديل",
                "approved" => "معتمد", "draft" => "مسودة", "withdrawn" => "مسحوب",
                "rejected" => "مرفوض", _ => "راجع حالة الصنف"
            };
            return $"{currentDraft.Title} · {currentDraft.MerchantName ?? "التاجر غير محدد"} · {(reviewBranch?.Id==currentDraft.BranchId ? reviewBranch.Label : "فرع رقم "+currentDraft.BranchId)} · {state}";
        }
        var root = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        var header = new TextBlock
        {
            Text = ReviewTitle(),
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
        root.Children.Add(new TextBlock { Text = "نسبة العمولة كعدد عشري، مثال 0.08 لعمولة 8٪" }); root.Children.Add(rateBox);
        var registered = new DatePicker { SelectedDate = DateTime.Today, Margin = new Thickness(0, 0, 0, 6) };
        var orders = new TextBox { Text = "0", Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6) };
        var reliability = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6) };
        var courierKm = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6) };
        System.Windows.Automation.AutomationProperties.SetName(rateBox,"نسبة العمولة");
        System.Windows.Automation.AutomationProperties.SetName(orders,"عدد الطلبات المكتملة");
        System.Windows.Automation.AutomationProperties.SetName(reliability,"نسبة الجاهزية");
        System.Windows.Automation.AutomationProperties.SetName(courierKm,"مسافة الطريق");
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

        // In the correction path keep the decision separate from pricing and publication.
        if(changesOnly)
        {
            root.Children.Clear();
            root.Children.Add(header);
        }
        root.Children.Add(new TextBlock { Text = changesOnly ? "ما الذي يحتاج إلى تعديل؟" : "ثالثًا: طلب تعديل أو رفض", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 4) });
        var issues=new WrapPanel();
        foreach(var caption in new[]{"الصور","المواصفات","السعر","الضمان","الوصف"})
            issues.Children.Add(new CheckBox{Content=caption,Margin=new Thickness(4,6,8,10)});
        root.Children.Add(issues);
        root.Children.Add(new TextBlock{Text="اكتب سبب القرار ليظهر للتاجر",Margin=new Thickness(0,4,0,6)});
        var reasonBox = new TextBox { MinHeight = 80, MaxLength=2000, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        System.Windows.Automation.AutomationProperties.SetName(reasonBox, "سبب قرار المراجعة");
        var decisionRow = new WrapPanel();
        var reqChangesBtn = new Button { Content = changesOnly ? "إرسال الطلب" : "طلب تعديل", Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 8, 0) };
        var rejectBtn = new Button { Content = "رفض المسودة", Padding = new Thickness(10, 6, 10, 6) };
        decisionRow.Children.Add(reqChangesBtn); decisionRow.Children.Add(rejectBtn);
        root.Children.Add(reasonBox); root.Children.Add(decisionRow);

        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        root.Children.Add(status);

        var dialog = new Window
        {
            Owner = this, Title = changesOnly ? "طلب تعديل المنتج" : "مراجعة الصنف وخيارات الضمان والالتزام", Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            Width = 600, Height = 720, FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        if(changesOnly)
        {
            dialog.Height=432;
            rejectBtn.Visibility=Visibility.Collapsed;
            var cancel=new Button{Content="إلغاء",IsCancel=true,Padding=new Thickness(14,6,14,6)};
            cancel.Click+=(_,_)=>dialog.Close();
            decisionRow.Children.Add(cancel);
        }
        void RefreshHeader(int? preserveOptionIndex = null)
        {
            header.Text = ReviewTitle();
            var targetIdx = preserveOptionIndex ?? (optionCombo.SelectedItem as Maqtoop.Admin.WarrantyReviewOption)?.Index;
            options = Maqtoop.Admin.WarrantyReviewOption.ReadOptions(currentDraft.Content["warrantyOptions"], currentDraft.WarrantyApprovals);
            optionCombo.ItemsSource = options;
            if (options.Count > 0)
            {
                var matched = targetIdx.HasValue ? options.ToList().FindIndex(o => o.Index == targetIdx.Value) : -1;
                optionCombo.SelectedIndex = matched >= 0 ? matched : 0;
            }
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
                currentDraft = WithReviewedSupplier(await liveApi.SendDraftAsync(stamp.Session.Token, intent));
                if (!liveGuard.IsCurrent(stamp)) return;
                liveSelectedAdminDraft = currentDraft;
                RefreshHeader(opt.Index);
                await RefreshAdminLiveAsync();
                status.Foreground = ColorBrush("#137333");
                status.Text = "تم اعتماد الضمان. أكمل ربط الصنف وتأكيد التزام المورد لتفعيل العرض.";
            }
            catch (Exception ex) { status.Foreground = ColorBrush("#ab142a"); status.Text = Maqtoop.Desktop.Core.OperatorMessage.For(ex); }
        });

        commitBtn.Click += async (_, _) => await RunLiveActionAsync(async () =>
        {
            var stamp = liveGuard.Capture();
            if (stamp == null || optionCombo.SelectedItem is not Maqtoop.Admin.WarrantyReviewOption opt || opt.Approval == null)
            { status.Foreground = ColorBrush("#ab142a"); status.Text = "اعتمد خيار الضمان أولًا قبل تسجيل التزام المورد."; return; }
            if (!TryParsePositiveAmount(rateBox.Text, out var rate) || string.IsNullOrWhiteSpace(skuNameBox.Text))
            { status.Foreground = ColorBrush("#ab142a"); status.Text = "أدخل اسم الصنف ونسبة العمولة."; return; }
            void ValidationError(string reason)
            {
                status.Foreground = ColorBrush("#ab142a");
                status.Text = reason;
                status.BringIntoView();
            }
            if (!TryParsePositiveAmount(currentDraft.Content["supplyAmount"]?.ToString() ?? "", out var supply))
            { ValidationError("تأكد من سعر التوريد. اطلب من التاجر إدخال سعر موجب قبل الربط."); return; }
            if (!int.TryParse(NormalizeDecimalInput(currentDraft.Content["initialQuantity"]?.ToString() ?? ""), out var qty) || qty < 1)
            { ValidationError("تأكد من الكمية. اطلب من التاجر إدخال عدد صحيح من القطع قبل الربط."); return; }
            if (string.IsNullOrWhiteSpace(currentDraft.MerchantId))
            { ValidationError("تأكد من ارتباط الفرع بالتاجر ثم أعد فتح الصنف."); return; }
            var completedOrders = 0;
            decimal? reliabilityPct = null;
            decimal? courierRoadKm = null;
            if (localDemoMode)
            {
                if (!int.TryParse(NormalizeDecimalInput(orders.Text), out completedOrders) || completedOrders < 0)
                { status.Foreground = ColorBrush("#ab142a"); status.Text = "أدخل عدد طلبات مكتملة صحيحًا (0 فأكثر)."; return; }
                if (!string.IsNullOrWhiteSpace(reliability.Text))
                {
                    if (!decimal.TryParse(NormalizeDecimalInput(reliability.Text), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var rel) || rel is < 0 or > 100)
                    { status.Foreground = ColorBrush("#ab142a"); status.Text = "أدخل نسبة جاهزية صالحة بين 0 و 100."; return; }
                    reliabilityPct = rel;
                }
                if (!string.IsNullOrWhiteSpace(courierKm.Text))
                {
                    if (!decimal.TryParse(NormalizeDecimalInput(courierKm.Text), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var cKm) || cKm < 0)
                    { status.Foreground = ColorBrush("#ab142a"); status.Text = "أدخل مسافة طريق صالحة بالكيلومتر."; return; }
                    courierRoadKm = cKm;
                }
            }
            if (!ShowReferencePrompt(dialog, "معاينة توثيق التزام المورد",
                $"المورد: {currentDraft.MerchantName ?? currentDraft.MerchantId}\nالعرض: {supply} YER × كمية {qty}\nالعمولة: {rate}\nمرجع الاتفاق: {opt.Approval.AgreementRef}", "تأكيد") || !liveGuard.IsCurrent(stamp)) return;
            var draftMutated = false;
            try
            {
                var skuId = currentDraft.ProductSkuId;
                if (string.IsNullOrWhiteSpace(skuId))
                {
                    var skuRes = await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.CreateSku(skuNameBox.Text));
                    if (!liveGuard.IsCurrent(stamp)) return;
                    skuId = skuRes["skuId"]!.GetValue<string>();
                    currentDraft = WithReviewedSupplier(await liveApi.SendDraftAsync(stamp.Session.Token, CatalogIntents.LinkProduct(currentDraft.Id, currentDraft.Version, currentDraft.Revision, skuId)));
                    draftMutated = true;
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
                        ["completedOrders"] = completedOrders,
                        ["evidenceRef"] = opt.Approval.AgreementRef
                    };
                    if (reliabilityPct.HasValue) evidence["reliabilityPercent"] = reliabilityPct.Value;
                    if (courierRoadKm.HasValue) evidence["courierRoadKm"] = courierRoadKm.Value;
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
                currentDraft = WithReviewedSupplier(await liveApi.SendDraftAsync(stamp.Session.Token, CatalogIntents.CommitWarranty(
                    currentDraft.Id, currentDraft.Version, currentDraft.Revision, opt.Index, offerId,
                    currentDraft.MerchantId!, opt.Approval.AgreementRef)));
                draftMutated = false;
                if (!liveGuard.IsCurrent(stamp)) return;
                liveSelectedAdminDraft = currentDraft;
                RefreshHeader(opt.Index);
                await RefreshAdminLiveAsync();
                status.Foreground = ColorBrush("#137333");
                status.Text = "تم ربط الصنف وتوثيق التزام المورد بنجاح (النشر لا يزال ينتظر خطوة التفعيل).";
            }
            catch (Exception ex)
            {
                if (draftMutated && liveGuard.IsCurrent(stamp))
                {
                    liveSelectedAdminDraft = currentDraft;
                    RefreshHeader(opt.Index);
                    _ = RefreshAdminLiveAsync();
                }
                status.Foreground = ColorBrush("#ab142a"); status.Text = Maqtoop.Desktop.Core.OperatorMessage.For(ex);
            }
        });

        publishBtn.Click += async (_, _) => await RunLiveActionAsync(async () =>
        {
            var stamp = liveGuard.Capture();
            if (stamp == null) return;
            var committed=options.Where(o=>o.Approval!=null && currentDraft.WarrantyCommitments.Any(c=>
                c.OptionIndex==o.Index && c.AgreementRef==o.Approval.AgreementRef && c.MerchantId==currentDraft.MerchantId)).ToList();
            if(currentDraft.Published || committed.Count==0)
            {
                status.Text=currentDraft.Published ? "تم تفعيل هذا العرض بالفعل." : "اعتمد الضمان ووثّق التزام المورد أولًا.";
                return;
            }
            var terms=string.Join("\n",committed.Select(o=>$"✓ {o.Title} · {o.Approval!.SaleAmount} ر.ي · {o.GuarantorName}"));
            var photoStatus=currentDraft.MediaIds.Count==0 ? "لا توجد صور مرفقة" : $"✓ الصور المرفقة {currentDraft.MediaIds.Count}";
            var message=$"{currentDraft.Title}\n{currentDraft.MerchantName}\n{terms}\n{photoStatus}\n\nبعد التأكيد سيظهر العرض للعميل في النسخة التجريبية.";
            if (!ShowReferencePrompt(dialog,"المراجعة النهائية قبل التفعيل",message,"تأكيد") || !liveGuard.IsCurrent(stamp)) return;
            try
            {
                currentDraft = WithReviewedSupplier(await liveApi.SendDraftAsync(stamp.Session.Token, CatalogIntents.PublishSubmission(
                    currentDraft.Id, currentDraft.Version, currentDraft.Revision)));
                if (!liveGuard.IsCurrent(stamp)) return;
                liveSelectedAdminDraft = currentDraft;
                RefreshHeader();
                await RefreshAdminLiveAsync();
                status.Foreground = ColorBrush("#137333");
                status.Text = "تم تفعيل الصنف في كتالوج الديمو.";
            }
            catch (Exception ex) { status.Foreground = ColorBrush("#ab142a"); status.Text = Maqtoop.Desktop.Core.OperatorMessage.For(ex); }
        });

        async Task SendDecisionAsync(string decision)
        {
            var stamp = liveGuard.Capture();
            if (stamp == null) return;
            var reasonText = reasonBox.Text.Trim();
            var selections=issues.Children.OfType<CheckBox>().Where(x=>x.IsChecked==true).Select(x=>x.Content.ToString()).ToArray();
            if(reasonText.Length>0 && selections.Length>0) reasonText=string.Join("، ",selections)+" — "+reasonText;
            var decisionName=decision=="reject"?"رفض المسودة":"طلب تعديل";
            if (string.IsNullOrWhiteSpace(reasonText) || reasonText.EnumerateRunes().Count() > 2000)
            {
                status.Foreground = ColorBrush("#ab142a");
                status.Text = "أدخل سببًا من 1 إلى 2000 حرف قبل متابعة القرار.";
                return;
            }
            try
            {
                var intent = CatalogIntents.DecideDraft(currentDraft.Id, decision, reasonText, currentDraft.Version, currentDraft.Revision);
                if (!ShowReferencePrompt(dialog, "معاينة القرار",
                $"القرار: {decisionName}\nالسبب: {reasonText}", "تأكيد") || !liveGuard.IsCurrent(stamp)) return;
                currentDraft = WithReviewedSupplier(await liveApi.SendDraftAsync(stamp.Session.Token, intent));
                if (!liveGuard.IsCurrent(stamp)) return;
                liveSelectedAdminDraft = currentDraft;
                RefreshHeader();
                await RefreshAdminLiveAsync();
                status.Foreground = ColorBrush("#137333");
                reqChangesBtn.IsEnabled=rejectBtn.IsEnabled=reasonBox.IsEnabled=issues.IsEnabled=false;
                status.Text = "تم حفظ قرار المراجعة.";
            }
            catch (Exception ex) { status.Foreground = ColorBrush("#ab142a"); status.Text = Maqtoop.Desktop.Core.OperatorMessage.For(ex); }
        }
        reqChangesBtn.Click += async (_, _) => await RunLiveActionAsync(() => SendDecisionAsync("request_changes"));
        rejectBtn.Click += async (_, _) => await RunLiveActionAsync(() => SendDecisionAsync("reject"));

        ShowReferenceDialog(dialog);
    }

    sealed class DeliveryPolicyBranchOption(string id, string label, string deliveryMode, bool codEnabled, string codMaxRoadKm, int version)
    {
        public string Id { get; } = id;
        public string Label { get; } = label;
        public string DeliveryMode { get; set; } = deliveryMode;
        public bool CodEnabled { get; set; } = codEnabled;
        public string CodMaxRoadKm { get; set; } = codMaxRoadKm;
        public int Version { get; set; } = version;
    }

    void ShowDeliveryPolicyDialog()
    {
        if (liveGuard == null || liveApi == null) return;
        var root = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        var mCombo = new ComboBox { ItemsSource = liveMerchants.ToArray(), DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 0, 8) };
        if (liveMerchants.Count > 0) mCombo.SelectedIndex = 0;
        var bCombo = new ComboBox { DisplayMemberPath = nameof(DeliveryPolicyBranchOption.Label), Margin = new Thickness(0, 0, 0, 8) };
        var modeCombo = new ComboBox { ItemsSource = new[] { "maqtoop", "self" }, SelectedIndex = 0, Margin = new Thickness(0, 0, 0, 8) };
        var codCheck = new CheckBox { Content = "السماح بالدفع عند الاستلام داخل صنعاء", Margin = new Thickness(0, 0, 0, 8) };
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
            Owner = this, Title = "سياسة التوصيل وحد الدفع عند الاستلام",
            Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            Width = 460, Height = 520, FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        void SyncPolicyInputs()
        {
            if (bCombo.SelectedItem is not DeliveryPolicyBranchOption br) return;
            modeCombo.SelectedItem = br.DeliveryMode is "self" or "maqtoop" ? br.DeliveryMode : "maqtoop";
            codCheck.IsChecked = br.CodEnabled;
            kmBox.Text = br.CodMaxRoadKm;
        }
        async Task LoadPolicyBranchesAsync(string merchantId)
        {
            var stamp = liveGuard.Capture();
            if (stamp == null) return;
            try
            {
                var res = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "admin", "catalog", "merchants", merchantId, "branches"]);
                if (!liveGuard.IsCurrent(stamp)) return;
                var list = (res["items"] as JsonArray)?.OfType<JsonObject>().Select(x => new DeliveryPolicyBranchOption(
                    x["branchId"]!.GetValue<string>(),
                    x["displayName"]!.GetValue<string>(),
                    x["deliveryMode"]?.GetValue<string>() ?? "maqtoop",
                    x["codEnabled"]?.GetValue<bool>() ?? false,
                    x["codMaxRoadKm"]?.GetValue<string>() ?? "5.00",
                    x["version"]?.GetValue<int>() ?? 1)).ToArray() ?? [];
                bCombo.ItemsSource = list;
                if (list.Length > 0) bCombo.SelectedIndex = 0;
                SyncPolicyInputs();
            }
            catch (Exception ex) { status.Foreground = ColorBrush("#ab142a"); status.Text = Maqtoop.Desktop.Core.OperatorMessage.For(ex); }
        }
        bCombo.SelectionChanged += (_, _) => SyncPolicyInputs();
        mCombo.SelectionChanged += async (_, _) =>
        {
            if (mCombo.SelectedItem is OptionItem m) await LoadPolicyBranchesAsync(m.Id);
        };
        if (mCombo.SelectedItem is OptionItem initM)
        {
            _ = Dispatcher.InvokeAsync(() => LoadPolicyBranchesAsync(initM.Id));
        }

        saveBtn.Click += async (_, _) =>
        {
            var stamp = liveGuard.Capture();
            if (stamp == null || bCombo.SelectedItem is not DeliveryPolicyBranchOption br) { status.Text = "اختر فرعًا."; return; }
            if (!TryParsePositiveAmount(kmBox.Text, out var km)) { status.Foreground = ColorBrush("#ab142a"); status.Text = "أدخل مسافة صالحة."; return; }
            try
            {
                var mode = modeCombo.SelectedItem?.ToString() ?? "maqtoop";
                var cod = codCheck.IsChecked == true;
                var res = await liveApi.SendJsonAsync(stamp.Session.Token, CatalogIntents.SetDeliveryPolicy(
                    br.Id, br.Version, mode, cod, km, opsCheck.IsChecked == true, noteBox.Text.Trim()));
                if (!liveGuard.IsCurrent(stamp)) return;
                br.Version = res["version"]?.GetValue<int>() ?? br.Version + 1;
                br.DeliveryMode = res["deliveryMode"]?.GetValue<string>() ?? mode;
                br.CodEnabled = res["codEnabled"]?.GetValue<bool>() ?? cod;
                br.CodMaxRoadKm = res["codMaxRoadKm"]?.GetValue<string>() ?? km;
                status.Foreground = ColorBrush("#137333");
                status.Text = $"تم حفظ السياسة للفرع {br.Label} (v{br.Version}).";
            }
            catch (Exception ex) { status.Foreground = ColorBrush("#ab142a"); status.Text = Maqtoop.Desktop.Core.OperatorMessage.For(ex); }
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
        catch (Exception ex) { ShowLiveMessage("سجل التدقيق", Maqtoop.Desktop.Core.OperatorMessage.For(ex)); }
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
            catch (Exception ex) { ShowLiveMessage("تعذر تنفيذ العملية", Maqtoop.Desktop.Core.OperatorMessage.For(ex)); }
        });
    }
#endif
}
