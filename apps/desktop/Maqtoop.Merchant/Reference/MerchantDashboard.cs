using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    bool dashboardOrdersLoaded, dashboardPosLoaded, dashboardBatchesLoaded;
    Action? refreshDashboardSearch;

    void RenderMerchantDashboard()
    {
        var branchId = liveSelectedBranch?.Id;
        bool InBranch(JsonObject row) => branchId != null && row["branchId"]?.ToString() == branchId;
        var sales = dashboardPosLoaded ? liveMerchantPos.Where(InBranch).ToArray() : [];
        var orders = dashboardOrdersLoaded ? liveMerchantOrders.Where(InBranch).ToArray() : [];
        var batches = dashboardBatchesLoaded ? liveMerchantBatches.Where(InBranch).ToArray() : [];
        var hasSales = branchId != null && dashboardPosLoaded;
        var hasOrders = branchId != null && dashboardOrdersLoaded;
        var today = DateTime.Today;
        var days = Enumerable.Range(0, 7).Select(i => today.AddDays(i - 6)).ToArray();
        var dailySales = days.Select(day => sales.Where(s => MovementTime(s)?.LocalDateTime.Date == day).Sum(SaleAmount)).ToArray();

        RenderDashboardHeader();
        var dashboard = new StackPanel { Width = 910, FlowDirection = FlowDirection.RightToLeft };
        var headlines = new UniformGrid { Columns = 4, Height = 78 };
        headlines.Children.Add(DashboardCard("مبيعات نقدية", hasSales ? Money(sales.Sum(SaleAmount)) : "—", "إجمالي المبيعات المسجلة للفرع", "i-cash", "#DDF3ED", "#146957"));
        headlines.Children.Add(DashboardCard("طلبات مدفوعة", hasOrders ? orders.Where(o => o["paymentMethod"]?.ToString() == "prepaid").Select(o => o["orderId"]?.ToString()).Distinct().Count().ToString() : "—", "الطلبات المدفوعة مسبقًا", "i-clipboard", "#FFE6EB", "#A32142"));
        headlines.Children.Add(DashboardCard("الرصيد المتاح", "—", "غير متاح في هذه النسخة", "i-wallet", "#E1EDFF", "#224F91"));
        headlines.Children.Add(DashboardCard("تنبيهات مخزون", "—", "غير متاحة في هذه النسخة", "i-alert", "#FFF2D4", "#8B4B0B"));
        dashboard.Children.Add(headlines);

        var summary = new UniformGrid { Columns = 4, Height = 61, Margin = new Thickness(0, 10, 0, 0) };
        summary.Children.Add(DashboardCard("الفرع المخول الحالي", liveSelectedBranch?.Label ?? "لا يوجد فرع", null, "i-store"));
        summary.Children.Add(DashboardCard("مسودات ومنتجات الفرع", branchId == null ? "—" : liveMerchantDrafts.Count.ToString(), null, "i-tag"));
        summary.Children.Add(DashboardCard("الطلبات والمستحقات", hasOrders ? orders.Select(o => o["orderId"]?.ToString()).Distinct().Count().ToString() : "—", null, "i-receipt"));
        summary.Children.Add(DashboardCard("حركات نقطة البيع والمشتريات", hasSales && dashboardBatchesLoaded ? (sales.Length + batches.Length).ToString() : "—", null, "i-box"));
        dashboard.Children.Add(summary);

        var charts = new UniformGrid { Columns = 2, Height = 171, Margin = new Thickness(0, 10, 0, 0) };
        charts.Children.Add(DashboardPanel("مبيعات آخر ٧ أيام", BuildSalesChart(days, dailySales, hasSales)));
        var recent = new StackPanel();
        charts.Children.Add(DashboardPanel("آخر طلبات مقطوب", recent));
        dashboard.Children.Add(charts);

        var movements = sales.Select(s => new DashboardMovement("فاتورة " + s["id"], "بيع نقدي", Money(SaleAmount(s)), MovementTime(s)))
            .Concat(batches.Select(b => new DashboardMovement(b["invoiceRef"]?.ToString() ?? "دفعة مخزون", "شراء مخزون", $"{b["quantity"]} قطعة", MovementTime(b))))
            .OrderByDescending(m => m.Time).ToArray();
        var activityRows = new StackPanel();
        var activityPanel = new StackPanel();
        activityPanel.Children.Add(DashboardRow(["الحركة", "النوع", "المبلغ", "الوقت"], true));
        activityPanel.Children.Add(activityRows);
        var pager = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10, 2, 10, 0) };
        var previous = DashboardPagerButton("السابق", "i-back");
        var next = DashboardPagerButton("التالي", "i-chev");
        pager.Children.Add(previous);
        pager.Children.Add(next);
        activityPanel.Children.Add(pager);
        dashboard.Children.Add(new Border
        {
            Background = Brushes.White, BorderBrush = ColorBrush("#E2E4EA"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Margin = new Thickness(5, 10, 5, 0), Child = activityPanel
        });

        var page = 0;
        const int pageSize = 3;
        void RenderRows()
        {
            var query = desktopQueries.GetValueOrDefault("M16", "");
            bool Matches(string? value) => value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
            var latest = orders.Where(o => Matches(o["orderId"]?.ToString()) || Matches(o["skuName"]?.ToString())).Take(3).ToArray();
            recent.Children.Clear();
            if (latest.Length == 0)
                recent.Children.Add(DashboardEmpty(hasOrders ? "لا توجد طلبات لعرضها حاليًا" : "بيانات الطلبات غير متاحة", "i-clipboard", 92));
            foreach (var order in latest)
                recent.Children.Add(DashboardText($"#{order["orderId"]}  ·  {order["skuName"]}", 11));

            var filtered = movements.Where(m => Matches(m.Title) || Matches(m.Kind)).ToArray();
            activityRows.Children.Clear();
            if (filtered.Length == 0)
                activityRows.Children.Add(DashboardEmpty(hasSales && dashboardBatchesLoaded ? "لا توجد بيانات مسجلة بعد" : "بيانات الحركة غير متاحة", "i-receipt", 65));
            foreach (var row in filtered.Skip(page * pageSize).Take(pageSize))
                activityRows.Children.Add(DashboardRow([row.Title, row.Kind, row.Amount, row.Time?.ToLocalTime().ToString("dd/MM HH:mm") ?? "—"]));
            previous.IsEnabled = page > 0;
            next.IsEnabled = (page + 1) * pageSize < filtered.Length;
        }
        previous.Click += (_, _) => { page--; RenderRows(); };
        next.Click += (_, _) => { page++; RenderRows(); };
        refreshDashboardSearch = () => { page = 0; RenderRows(); };
        RenderRows();
        Canvas.SetLeft(dashboard, 15);
        Canvas.SetTop(dashboard, 132);
        canvas.Children.Add(dashboard);
    }

    void RenderDashboardHeader(bool allowBranchChange = true)
    {
        var logo = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Maqtoop.Desktop.UI;component/Assets/Logo.png")),
            Width = 98, Height = 44, Stretch = Stretch.Uniform, IsHitTestVisible = false
        };
        AutomationProperties.SetName(logo, "مقطوب");
        Canvas.SetLeft(logo, 972);
        Canvas.SetTop(logo, 40);
        canvas.Children.Add(logo);
        var name = liveSelectedBranch?.Label ?? "لا يوجد فرع مخول";
        var row = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.RightToLeft };
        row.Children.Add(DashboardIcon("i-store", "#313A4C", 15));
        var label = DashboardText(name, 11);
        label.MaxWidth = 126;
        label.Margin = new Thickness(7, 0, 7, 0);
        row.Children.Add(label);
        row.Children.Add(DashboardIcon("i-down", "#313A4C", 12));
        if (!allowBranchChange)
        {
            row.Children.RemoveAt(row.Children.Count - 1);
            row.Measure(new Size(185, 30));
            Canvas.SetLeft(row, 924 - row.DesiredSize.Width);
            Canvas.SetTop(row, 40);
            canvas.Children.Add(row);
            return;
        }
        var picker = new Button { Content = row, Background = Brushes.White, BorderThickness = new Thickness(0), Padding = new Thickness(3), ToolTip = name };
        AutomationProperties.SetName(picker, $"اختر الفرع · {name}");
        picker.Click += (_, _) => OpenMerchantBranchPicker();
        picker.Measure(new Size(185, 30));
        Canvas.SetLeft(picker, 926 - picker.DesiredSize.Width);
        Canvas.SetTop(picker, 38);
        canvas.Children.Add(picker);
    }

    static DateTimeOffset? MovementTime(JsonObject row) =>
        DateTimeOffset.TryParse(row["createdAt"]?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;

    static decimal SaleAmount(JsonObject row) =>
        decimal.TryParse(row["total"]?.ToString(), CultureInfo.InvariantCulture, out var amount) ? amount :
        decimal.TryParse(row["unitAmount"]?.ToString(), CultureInfo.InvariantCulture, out var unit) &&
        int.TryParse(row["quantity"]?.ToString(), out var quantity) ? unit * quantity : 0;

    static string Money(decimal amount) => $"{amount:#,##0.##} ر.ي";
    sealed record DashboardMovement(string Title, string Kind, string Amount, DateTimeOffset? Time);

    TextBlock DashboardText(string title, double size, bool bold = false, string color = "#151923") => new()
    {
        Text = title, FontFamily = arabic, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
        Foreground = ColorBrush(color), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        LineHeight = size * 1.45, LineStackingStrategy = LineStackingStrategy.BlockLineHeight
    };

    Image DashboardIcon(string id, string color, double size) => new()
    {
        Source = ReferenceIcon(id, ColorBrush(color)), Width = size, Height = size, IsHitTestVisible = false
    };

    Border DashboardSurface(UIElement child, Thickness padding) => new()
    {
        Background = Brushes.White, BorderBrush = ColorBrush("#E2E4EA"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8), Margin = new Thickness(5, 0, 5, 0), Padding = padding, Child = child
    };

    Border DashboardCard(string title, string value, string? detail, string icon, string tint = "#F2F4F8", string ink = "#4B5668")
    {
        var content = new DockPanel();
        var badge = new Border
        {
            Width = 30, Height = 30, Background = ColorBrush(tint), CornerRadius = new CornerRadius(7),
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 9, 0), Child = DashboardIcon(icon, ink, 17)
        };
        DockPanel.SetDock(badge, Dock.Left);
        content.Children.Add(badge);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(DashboardText(title, 11, false, "#465163"));
        text.Children.Add(DashboardText(value, detail == null ? 14 : 17, true));
        if (detail != null) text.Children.Add(DashboardText(detail, 9, false, "#5C6679"));
        content.Children.Add(text);
        return DashboardSurface(content, new Thickness(11, 5, 11, 5));
    }

    Border DashboardPanel(string title, UIElement body)
    {
        var panel = new StackPanel();
        panel.Children.Add(DashboardText(title, 15, true));
        panel.Children.Add(body);
        return DashboardSurface(panel, new Thickness(12, 7, 12, 4));
    }

    StackPanel DashboardEmpty(string text, string icon, double height)
    {
        var panel = new StackPanel { Height = height, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(new Border { Margin = new Thickness(0, height > 70 ? 24 : 6, 0, 4), Child = DashboardIcon(icon, "#687589", 23) });
        panel.Children.Add(DashboardText(text, 11, false, "#596477"));
        return panel;
    }

    Grid BuildSalesChart(DateTime[] days, decimal[] values, bool available)
    {
        const double width = 402, height = 65;
        var chart = new Grid { FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 2, 0, 0) };
        chart.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        chart.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        chart.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var total = DashboardText(available ? Money(values.Sum()) : "بيانات المبيعات غير متاحة", 12, true);
        total.HorizontalAlignment = HorizontalAlignment.Right;
        total.FlowDirection = FlowDirection.RightToLeft;
        chart.Children.Add(total);
        var plot = new Canvas { Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) };
        AutomationProperties.SetName(plot, "مخطط مبيعات آخر سبعة أيام");
        for (var i = 0; i <= 6; i++)
            plot.Children.Add(new Line { X1 = i * width / 6, X2 = i * width / 6, Y2 = height, Stroke = ColorBrush("#E4E7ED"), StrokeThickness = 1 });
        for (var i = 0; i <= 4; i++)
            plot.Children.Add(new Line { X2 = width, Y1 = i * height / 4, Y2 = i * height / 4, Stroke = ColorBrush("#E4E7ED"), StrokeThickness = 1 });
        if (available)
        {
            var peak = Math.Max(1, values.Max());
            var series = new Polyline { Stroke = ColorBrush("#E60022"), StrokeThickness = 1.5 };
            for (var i = 0; i < values.Length; i++)
                series.Points.Add(new Point(width - i * width / 6, height - (double)(values[i] / peak) * (height - 3)));
            plot.Children.Add(series);
        }
        Grid.SetRow(plot, 1);
        chart.Children.Add(plot);
        var labels = new UniformGrid { Columns = 7, FlowDirection = FlowDirection.RightToLeft };
        var arabicCulture = CultureInfo.GetCultureInfo("ar-YE");
        foreach (var day in days)
        {
            var label = DashboardText(arabicCulture.DateTimeFormat.GetDayName(day.DayOfWeek), 9, false, "#596477");
            label.TextAlignment = TextAlignment.Center;
            labels.Children.Add(label);
        }
        Grid.SetRow(labels, 2);
        chart.Children.Add(labels);
        return chart;
    }

    UniformGrid DashboardRow(string[] values, bool header = false)
    {
        var row = new UniformGrid { Columns = 4, Height = 24, Background = header ? ColorBrush("#F5F6F8") : Brushes.White };
        foreach (var value in values)
        {
            var cell = DashboardText(value, 11, header);
            cell.Margin = new Thickness(10, 0, 10, 0);
            row.Children.Add(cell);
        }
        return row;
    }

    Button DashboardPagerButton(string label, string icon)
    {
        var button = new Button { Content = DashboardIcon(icon, "#596477", 13), Background = Brushes.White, Width = 27, Height = 23, ToolTip = label };
        AutomationProperties.SetName(button, label);
        return button;
    }
}
