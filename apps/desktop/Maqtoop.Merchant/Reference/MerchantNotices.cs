using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    const string MerchantNoticesScreen = "M-notifications";
    StackPanel? noticeList;
    Border? noticeBadge, noticeDot;
    TextBlock? noticeCount;
    int unreadNotices;
    int noticeLoadVersion;
    bool refreshingNoticeBadge;
    bool onlyUnreadNotices;
    static string MerchantLayoutId(string id) => id == MerchantNoticesScreen || IsTradePage(id) ? "M33" : id;

    void StartMerchantNoticeRefresh()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        timer.Tick += async (_, _) => await RefreshMerchantNoticeBadgeAsync();
        timer.Start();
        Closed += (_, _) => timer.Stop();
    }

    void ResetMerchantNotices()
    {
        unreadNotices = 0;
        onlyUnreadNotices = false;
        noticeList = null;
        UpdateNoticeCount(0);
    }

    void UpdateNoticeCount(int count)
    {
        unreadNotices = count;
        if (noticeBadge != null) noticeBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (noticeDot != null) noticeDot.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (noticeCount != null) noticeCount.Text = count > 99 ? "99+" : count.ToString();
    }

    async Task RefreshMerchantNoticeBadgeAsync()
    {
        if (refreshingNoticeBadge || current == MerchantNoticesScreen ||
            liveGuard?.Capture() is not { } scope || liveApi is not { } api) return;
        refreshingNoticeBadge = true;
        try
        {
            var result = await api.GetMerchantNoticesAsync(scope.Session.Token);
            if (liveGuard.IsCurrent(scope) && current != MerchantNoticesScreen)
                UpdateNoticeCount(result["unreadCount"]?.GetValue<int>() ?? 0);
        }
        catch (ApiException error) { liveGuard.HandleDenied(error, scope); }
        finally { refreshingNoticeBadge = false; }
    }

    void MountMerchantNoticesNavigation()
    {
        if (liveGuard?.IsActive != true) return;
        var selected = current == MerchantNoticesScreen;
        var contents = new Grid { Width = 126, FlowDirection = FlowDirection.RightToLeft };
        var icon = DashboardIcon("i-bell", "#FFFFFF", 15);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        contents.Children.Add(icon);
        var text = DashboardText("الإشعارات", 10, selected, "#FFFFFF");
        text.Margin = new Thickness(23, 0, 25, 0);
        contents.Children.Add(text);
        noticeCount = DashboardText("", 8, true, "#FFFFFF");
        noticeBadge = new Border
        {
            Background = ColorBrush("#A91531"), Padding = new Thickness(4, 1, 4, 1),
            CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Child = noticeCount
        };
        contents.Children.Add(noticeBadge);
        var button = new Button
        {
            Width = 144, Height = 30, Padding = new Thickness(0),
            Background = selected ? ColorBrush("#A91531") : ColorBrush("#20212A"),
            BorderThickness = new Thickness(0), Content = contents
        };
        AutomationProperties.SetName(button, "الإشعارات");
        button.Click += (_, _) => Navigate(MerchantNoticesScreen);
        tradeMenu?.Children.Add(button);
        noticeDot = new Border
        {
            Width = 7, Height = 7, CornerRadius = new CornerRadius(4),
            Background = ColorBrush("#E60022"), IsHitTestVisible = false
        };
        Canvas.SetLeft(noticeDot, 54); Canvas.SetTop(noticeDot, 41);
        canvas.Children.Add(noticeDot);
        UpdateNoticeCount(unreadNotices);
        _ = RefreshMerchantNoticeBadgeAsync();
    }

    void RenderMerchantNotices()
    {
        RenderDashboardHeader(allowBranchChange: false);
        var frame = new DockPanel { Width = 900, Height = 502, FlowDirection = FlowDirection.RightToLeft };
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(DashboardText("الإشعارات", 23, true));
        head.Children.Add(DashboardText("تحديثات مراجعة المنتجات والطلبات في الفروع المخوّلة", 12, false, "#58677D"));
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 9, 0, 0) };
        var all = ProductAction("الكل", !onlyUnreadNotices);
        var unread = ProductAction("غير المقروءة", onlyUnreadNotices);
        var refresh = ProductAction("تحديث", false);
        var markAll = ProductAction("تعليم الكل كمقروء", false);
        foreach (var control in new[] { all, unread, refresh, markAll })
        {
            control.Margin = new Thickness(0, 0, 7, 0);
            toolbar.Children.Add(control);
        }
        head.Children.Add(toolbar);
        DockPanel.SetDock(head, Dock.Top);
        frame.Children.Add(head);
        var list = new StackPanel();
        noticeList = list;
        frame.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Canvas.SetLeft(frame, 18); Canvas.SetTop(frame, 81); canvas.Children.Add(frame);
        all.Click += (_, _) => { onlyUnreadNotices = false; Navigate(MerchantNoticesScreen, false); };
        unread.Click += (_, _) => { onlyUnreadNotices = true; Navigate(MerchantNoticesScreen, false); };
        refresh.Click += async (_, _) => await LoadMerchantNoticesAsync(list, markAll);
        markAll.Click += async (_, _) => await MarkMerchantNoticeAsync(list, markAll, null);
        _ = LoadMerchantNoticesAsync(list, markAll);
    }

    async Task LoadMerchantNoticesAsync(StackPanel list, Button markAll, string? before = null)
    {
        if (liveGuard?.Capture() is not { } scope || liveApi is not { } api) return;
        var version = ++noticeLoadVersion;
        markAll.IsEnabled = false;
        if (before == null) list.Children.Clear();
        var status = DashboardText("جارٍ تحميل الإشعارات…", 13, false, "#58677D");
        list.Children.Add(status);
        try
        {
            var result = await api.GetMerchantNoticesAsync(scope.Session.Token, onlyUnreadNotices, before);
            if (!liveGuard.IsCurrent(scope) || noticeList != list || version != noticeLoadVersion) return;
            list.Children.Remove(status);
            UpdateNoticeCount(result["unreadCount"]?.GetValue<int>() ?? 0);
            markAll.IsEnabled = unreadNotices > 0;
            var notices = (result["items"] as JsonArray)?.OfType<JsonObject>().ToArray() ?? [];
            foreach (var row in notices) list.Children.Add(MerchantNoticeCard(list, markAll, row));
            if (notices.Length == 0 && before == null)
                list.Children.Add(DashboardEmpty(onlyUnreadNotices ? "لا توجد إشعارات غير مقروءة" : "لا توجد إشعارات حتى الآن", "i-bell", 90));
            if (notices.LastOrDefault()?["id"]?.ToString() is { } cursor && result["hasMore"]?.GetValue<bool>() == true)
            {
                var more = ProductAction("تحميل المزيد", false);
                more.Click += async (_, _) =>
                {
                    list.Children.Remove(more);
                    await LoadMerchantNoticesAsync(list, markAll, cursor);
                };
                list.Children.Add(more);
            }
        }
        catch (ApiException error)
        {
            if (liveGuard.HandleDenied(error, scope) || !liveGuard.IsCurrent(scope) || noticeList != list || version != noticeLoadVersion) return;
            status.Text = "تعذّر تحميل الإشعارات. اضغط «تحديث» للمحاولة مرة أخرى.";
        }
    }

    Border MerchantNoticeCard(StackPanel list, Button markAll, JsonObject row)
    {
        var id = row["id"]?.ToString() ?? "";
        var kind = row["kind"]?.ToString();
        var isDraft = kind is "request_changes" or "reject" or "published";
        var read = row["read"]?.GetValue<bool>() == true;
        var heading = kind switch
        {
            "request_changes" => "مطلوب تعديل المسودة",
            "reject" => "لم تُعتمد المسودة",
            "published" => "تم تفعيل العرض",
            "paid" => "طلب مدفوع",
            "cod" => "طلب جديد · الدفع عند الاستلام",
            "pickup" => "استلم المندوب الطلب",
            "delivered" => "تم تسليم الطلب",
            _ => "إشعار"
        };
        var content = new StackPanel();
        content.Children.Add(DashboardText(read ? heading : heading + "  ·  جديد", 15, true));
        var time = DateTimeOffset.TryParse(row["occurredAt"]?.ToString(), out var date)
            ? date.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : "";
        content.Children.Add(DashboardText($"{row["label"]}  ·  {row["branchName"]}  ·  {time}", 11, false, "#58677D"));
        if (row["detail"]?.ToString() is { Length: > 0 } detail)
            content.Children.Add(new TextBlock { Text = detail, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 0) };
        var open = ProductAction(isDraft ? "فتح المسودة" : $"فتح الطلب #{row["referenceId"]}", false);
        actions.Children.Add(open);
        open.Click += async (_, _) =>
        {
            if (liveGuard?.Capture() is not { } scope || liveApi is not { } api) return;
            if (!read && !await WriteMerchantNoticeAsync(scope, api, id)) return;
            if (liveGuard.IsCurrent(scope) && noticeList == list) await OpenMerchantNoticeAsync(scope, api, row, isDraft);
        };
        if (!read)
        {
            var mark = ProductAction("تعليم كمقروء", false);
            mark.Margin = new Thickness(8, 0, 0, 0);
            mark.Click += async (_, _) => await MarkMerchantNoticeAsync(list, markAll, id);
            actions.Children.Add(mark);
        }
        content.Children.Add(actions);
        return new Border
        {
            Background = read ? Brushes.White : ColorBrush("#FFF4F6"),
            BorderBrush = ColorBrush("#E2E4EA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 8), Child = content
        };
    }

    async Task<bool> WriteMerchantNoticeAsync(SessionStamp scope, CatalogApi api, string? id)
    {
        try
        {
            await api.SendJsonAsync(scope.Session.Token,
                WriteIntent.New("POST", ["v1", "merchant", "notifications", "read"], new() { ["id"] = id }));
            return liveGuard?.IsCurrent(scope) == true;
        }
        catch (ApiException error)
        {
            if (liveGuard?.HandleDenied(error, scope) != true && liveGuard?.IsCurrent(scope) == true)
                ShowLiveMessage("تعذر تحديث الإشعار", "حدّث القائمة ثم حاول مرة أخرى.");
            return false;
        }
    }

    async Task MarkMerchantNoticeAsync(StackPanel list, Button markAll, string? id)
    {
        if (liveGuard?.Capture() is not { } scope || liveApi is not { } api) return;
        if (await WriteMerchantNoticeAsync(scope, api, id) && noticeList == list)
            await LoadMerchantNoticesAsync(list, markAll);
    }

    async Task OpenMerchantNoticeAsync(SessionStamp scope, CatalogApi api, JsonObject row, bool isDraft)
    {
        var branchId = row["branchId"]?.ToString();
        var reference = row["referenceId"]?.ToString() ?? "";
        try
        {
            var page = await api.GetMerchantBranchesAsync(scope.Session.Token, row["branchName"]?.ToString() ?? "");
            if (liveGuard?.IsCurrent(scope) != true) return;
            var branch = page.Items.FirstOrDefault(item => item.Id == branchId);
            if (branch == null)
            {
                ShowLiveMessage("الفرع غير متاح", "الفَرع المرتبط بهذا الإشعار غير متاح في جلستك الحالية.");
                return;
            }
            if(liveSelectedBranch?.Id!=branch.Id)
            {
                if(!CanLeaveMerchantBranch())return;
                ClearMerchantBranchContext();
            }
            liveSelectedBranch = branch;
            if(isDraft) await RefreshMerchantLiveAsync();
            if(liveGuard?.IsCurrent(scope)!=true || liveSelectedBranch?.Id!=branch.Id) return;
            if (isDraft) await OpenMerchantDraftLiveAsync(reference);
            else
            {
                await RefreshMerchantLiveAsync();
                if (liveGuard?.IsCurrent(scope) != true) return;
                if (dashboardOrdersLoaded && BranchRows(liveMerchantOrders).Any(o=>Cell(o,"orderId")==reference))
                    OpenOrderShare(reference);
                else ShowLiveMessage("الطلب","تعذّر العثور على الطلب في الفرع المرتبط بالإشعار.");
            }
            await RefreshMerchantNoticeBadgeAsync();
        }
        catch (ApiException error)
        {
            if (liveGuard?.HandleDenied(error, scope) != true && liveGuard?.IsCurrent(scope) == true)
                ShowLiveMessage("تعذر فتح العملية", "تحقق من اتصال مقطوب ثم حاول مرة أخرى.");
        }
    }
}
