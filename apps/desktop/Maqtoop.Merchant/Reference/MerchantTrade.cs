using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    sealed class TradeState
    {
        public string? Branch, InvoiceId, OrderId, Supplier, Batch;
        public string Search = "";
        public int Period;
        public bool Loading, LoadFailed;
        public string Issue = "", ReturnUnits = "1";
        public int ReturnReason, ReturnRoute, ReturnCondition;
        public string ReturnSerial="";
        public string? ShiftId;
        public string ShiftNote = "";
        public readonly Dictionary<int,string> CountInputs = new();
        public readonly Dictionary<int,int> Counted = new();
        public readonly List<string> Serials = new();
        public string PurchaseName = "", PurchaseRef = "", Product = "", Quantity = "", Cost = "";
        public readonly List<(string Name,string Phone)> Customers = new(), Suppliers = new();
        public readonly List<(string Name,string Product,decimal Price,DateTime Start,DateTime End,string Channel,string Sponsor)> Offers = new();
        public readonly List<(string Invoice,string Product,string Serial,string Issue,string Route,DateTime Discovered)> Claims=new();
        public readonly Dictionary<string,(string Contact,string City,string Address,string Terms,string Note)> SupplierInfo=new();
        public readonly Dictionary<string,string> CustomerNotes=new();
    }

    TradeState trade = new();
    const string ReviewOnly = "معاينة في هذه الجلسة فقط · الحفظ على الخادم بانتظار الربط";
    static readonly string[] TradeTitles = [
        "تفاصيل حصة الطلب","فواتير البيع الحضوري","تفاصيل فاتورة البيع","مرتجعات المبيعات والاستبدال",
        "وردية الكاشير","مطابقة الصندوق","الموردون","كشف حساب المورد","فاتورة شراء جديدة",
        "مرتجع إلى المورد","سجل حركة الصنف","تتبّع القطع","الضمانات والمطالبات","عملاء المتجر",
        "الأرباح والخسائر","العروض والخصومات","تفاصيل المزامنة وحل التعارض"
    ];

    static bool IsTradePage(string id) => id.Length == 3 && id[0] == 'M' &&
        int.TryParse(id.AsSpan(1), out var number) && number is >= 43 and <= 59;

    string? expandedTradeSection;
    ScrollViewer? tradeScroller;
    StackPanel? tradeMenu;

    void MountTradeMenu()
    {
        if (liveGuard?.IsActive != true) return;
        if (trade.Branch != liveSelectedBranch?.Id) trade = new() { Branch = liveSelectedBranch?.Id };
        MountMerchantBrand();
        tradeMenu = TradeStack();
        tradeScroller = CreateTradeScroller(tradeMenu, current, false);
        tradeScroller.Width = 145;
        tradeScroller.Height = 445;
        Canvas.SetLeft(tradeScroller,949);
        Canvas.SetTop(tradeScroller,113);
        canvas.Children.Add(tradeScroller);
    }

    static readonly (string Name,string Icon,string Page,int[] More)[] TradeLinks = [
            ("نظرة عامة","i-home","M16",[]), ("نقطة البيع","i-wallet","M17",[44,45,46,47,48,59]),
            ("طلبات مقطوب","i-clipboard","M31",[43]), ("المنتجات","i-box","M20",[]),
            ("المخزون والفروع","i-warehouse","M18",[53,54]), ("المشتريات","i-store","M26",[49,50,51,52]),
            ("الأرصدة والسحب","i-wallet","M39",[]), ("الحسابات والسندات","i-file","M24",[]),
            ("العملاء","i-users","M56",[]), ("الضمانات","i-check","M55",[]),
            ("العروض","i-tag","M58",[]), ("الموظفون","i-users","M29",[]),
            ("التقارير","i-chart","M57",[]), ("الإعدادات","i-settings","M33",[])
        ];

    ScrollViewer CreateTradeScroller(StackPanel menu, string page, bool review)
    {
        var priorOffset = tradeScroller?.VerticalOffset ?? 0;
        var viewer = new ScrollViewer
        {
            Content=menu, Background=Brushes.Transparent, Focusable=false,
            VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            PanningMode=PanningMode.VerticalOnly, CanContentScroll=false
        };
        var sections = new List<(string Id,StackPanel Children,Image Chevron,Button Toggle)>();
        FrameworkElement? active=null;
        void Toggle(string id)
        {
            expandedTradeSection=expandedTradeSection==id ? null : id;
            foreach(var section in sections)
            {
                bool open=section.Id==expandedTradeSection;
                section.Children.Visibility=open ? Visibility.Visible : Visibility.Collapsed;
                section.Chevron.RenderTransform=new RotateTransform(open?180:0);
                AutomationProperties.SetHelpText(section.Toggle,open?"طي القسم":"توسيع القسم");
            }
            var target=sections.First(section=>section.Id==id);
            viewer.UpdateLayout();
            if(target.Children.IsVisible) target.Children.BringIntoView();
            target.Toggle.BringIntoView();
        }

        foreach(var link in TradeLinks)
        {
            var parent=page switch {"M19" or "M38"=>"M18","M21" or "M37"=>"M20","M32"=>"M17",_=>page};
            var selected=link.Page==parent || link.More.Any(n=>page==$"M{n}");
            var group=TradeStack();
            var row=new DockPanel {Height=review?32:28};
            var item=new Border { Child=row, Background=selected?ColorBrush("#A91632"):Brushes.Transparent,
                CornerRadius=new CornerRadius(7),Margin=review?new Thickness(6,1,6,1):new Thickness(0) };
            if(selected) active=item;
            menu.Children.Add(item);
            if(link.More.Length>0)
            {
                bool open=link.Page==expandedTradeSection;
                var icon=DashboardIcon("i-down","#FFFFFF",12);
                icon.RenderTransformOrigin=new Point(.5,.5);
                icon.RenderTransform=new RotateTransform(open?180:0);
                var arrow=new Button { Content=icon, Width=24, Background=Brushes.Transparent,
                    Padding=new Thickness(0), BorderThickness=new Thickness(0) };
                AutomationProperties.SetName(arrow,"خيارات "+link.Name);
                AutomationProperties.SetHelpText(arrow,open?"طي القسم":"توسيع القسم");
                arrow.Click+=(_,_)=>Toggle(link.Page);
                DockPanel.SetDock(arrow,Dock.Right);
                row.Children.Add(arrow);
                sections.Add((link.Page,group,icon,arrow));
                foreach(var number in !review && link.Page=="M18" ? new[]{19,38,53,54} : link.More)
                {
                    var subTitle=number switch {19=>"تحويلات المخزون",38=>"الجرد والتسوية",_=>TradeTitles[number-43]};
                    var chosen=page==$"M{number}";
                    var text=DashboardText(subTitle,9.6,chosen,chosen?"#FFFFFF":"#E6E7EC");
                    text.Width=review?99:104;
                    text.TextWrapping=TextWrapping.Wrap;
                    text.TextTrimming=TextTrimming.None;
                    var child=new Button { Content=text, MinHeight=25, Padding=new Thickness(0,4,0,4),
                        Background=Brushes.Transparent,BorderThickness=new Thickness(0),Margin=new Thickness(1,0,1,0) };
                    AutomationProperties.SetName(child,subTitle);
                    child.Click+=(_,_)=>{ if(review) ShowTradeScenario(number,1); else Navigate($"M{number}"); };
                    group.Children.Add(new Border { Child=child, BorderThickness=new Thickness(1.5,0,0,0),
                        BorderBrush=ColorBrush(chosen?"#EE3651":"#484B56"),Margin=new Thickness(review?20:15,0,0,0) });
                    if(chosen && open) active=child;
                }
                group.Visibility=open?Visibility.Visible:Visibility.Collapsed;
                menu.Children.Add(group);
            }
            else
            {
                var spacer=new Border { Width=24 };
                DockPanel.SetDock(spacer,Dock.Right);
                row.Children.Add(spacer);
            }
            var label=DashboardText(link.Name,10,selected,"#FFFFFF");
            label.Margin=new Thickness(6,0,0,0);
            var area=TradeActions(DashboardIcon(link.Icon,"#FFFFFF",14),label);
            area.Width=review?103:108;
            var button=new Button { Content=area,Padding=new Thickness(0),Background=Brushes.Transparent,BorderThickness=new Thickness(0) };
            AutomationProperties.SetName(button,link.Name);
            if(review && link.More.Length==0 && int.Parse(link.Page.AsSpan(1))<43)
                button.IsHitTestVisible=button.Focusable=false;
            else button.Click+=(_,_)=>{
                if(!review) Navigate(link.Page);
                else if(link.More.Length>0) Toggle(link.Page);
                else ShowTradeScenario(int.Parse(link.Page.AsSpan(1)),1);
            };
            row.Children.Add(button);
        }
        viewer.Loaded+=(_,_)=>{
            viewer.ScrollToVerticalOffset(priorOffset);
            if(active!=null) active.BringIntoView();
        };
        return viewer;
    }

    StackPanel TradeStack(params UIElement[] children)
    {
        var stack = new StackPanel { FlowDirection = FlowDirection.RightToLeft };
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    StackPanel TradeActions(params UIElement[] children)
    {
        var panel = TradeStack(children);
        panel.Orientation = Orientation.Horizontal;
        return panel;
    }

    Grid TradeColumns(UIElement main, UIElement side, int ratio = 2)
    {
        var grid = new Grid { FlowDirection = FlowDirection.RightToLeft };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio,GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1,GridUnitType.Star) });
        grid.Children.Add(main);
        Grid.SetColumn(side,2);
        grid.Children.Add(side);
        return grid;
    }

    TextBlock TradeText(string value, double size = 11, bool strong = false, string color = "#394558")
    {
        var label = DashboardText(value,size,strong,color);
        label.TextWrapping = TextWrapping.Wrap;
        label.Margin = new Thickness(0,4,0,4);
        return label;
    }

    Button TradeButton(string label, Action action, bool primary = false)
    {
        var button = SettingsAction(label,null,primary);
        button.Margin = new Thickness(0,4,6,4);
        button.VerticalAlignment = VerticalAlignment.Center;
        if (primary) button.Background = ColorBrush("#C90025");
        button.Click += (_,_) => { if (liveGuard?.IsActive == true) action(); };
        return button;
    }

    Button TradeLink(string label, string page, bool primary = false) =>
        TradeButton(label, () => Navigate(page),primary);

    TextBox TradeInput(string name, string value = "")
    {
        var input = new TextBox { Text = value, ToolTip = name, MinHeight = 27, Padding = new Thickness(7,1,7,1), BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center, FontFamily = arabic, FontSize = 11,
            Background = ColorBrush("#F9FAFC"), BorderBrush = ColorBrush("#DDE3ED"), Margin = new Thickness(0,2,0,5) };
        AutomationProperties.SetName(input,name);
        return input;
    }

    ComboBox TradePicker(string name, params string[] options)
    {
        var picker = new ComboBox { ItemsSource = options, SelectedIndex = 0, FontFamily = arabic,
            FontSize = 11, MinHeight = 29, Padding = new Thickness(6,4,6,4), ToolTip = name };
        AutomationProperties.SetName(picker,name);
        return picker;
    }

    Border TradeCard(string title, params UIElement[] children)
    {
        var panel = TradeStack(TradeText(title,13,true,"#171A20"));
        foreach (var child in children) panel.Children.Add(child);
        var card = MerchantWorkspaceCard(panel);
        card.VerticalAlignment = VerticalAlignment.Top;
        card.Padding = new Thickness(14,8,14,10);
        return card;
    }

    Border TradeRow(bool header, params string[] values)
    {
        var grid = new UniformGrid { Rows = 1, Columns = values.Length };
        foreach (var value in values)
        {
            var label = TradeText(value,10,header);
            if (Guid.TryParse(value,out _))
            {
                label.ToolTip = value;
                label.Text = value[..8] + "…" + value[^4..];
                label.FlowDirection = FlowDirection.LeftToRight;
            }
            label.Margin = new Thickness(5,6,5,6);
            if (value.Contains('•') || (value.Length>0 && value.All(c=>char.IsAsciiLetterOrDigit(c) || "-/ :,.".Contains(c))))
            {
                label.FlowDirection=FlowDirection.LeftToRight;
                label.TextAlignment=TextAlignment.Right;
            }
            var tone=value switch {
                "مكتملة" or "نشط" or "سارية" or "صالح" or "متاحة" or "مطابق" or "شراء" => ("#E4F9EF",Green),
                "مجدول" or "قيد الفحص" or "حجز" or "بانتظار التحقق" => ("#FFF3D4","#845700"),
                "منتهية" or "رقم مكرر" or "تعارض" => ("#FFECEF",Wine),
                "مباعة" or "بيع نقدي" => ("#ECF4FF","#225BA5"),
                _ => ("","")
            };
            if (!header && tone.Item1!="")
            {
                label.Foreground=ColorBrush(tone.Item2);
                label.FontSize=9;
                label.Margin=new Thickness(6,1,6,1);
                grid.Children.Add(new Border { Child=label,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,
                    CornerRadius=new CornerRadius(6),Margin=new Thickness(2),Background=ColorBrush(tone.Item1) });
            }
            else grid.Children.Add(label);
        }
        return new Border { Child = grid, Background = header ? ColorBrush("#F4F6F9") : Brushes.White,
            BorderBrush = ColorBrush("#EDF0F4"), BorderThickness = new Thickness(0,0,0,1) };
    }

    void TradeDialog(string title, FrameworkElement contents)
    {
        contents.Margin = new Thickness(20);
        contents.FlowDirection = FlowDirection.RightToLeft;
        ShowReferenceDialog(new Window { Owner = this, Title = title, Width = 550, Content = contents,
            FontFamily = arabic, WindowStartupLocation = WindowStartupLocation.CenterOwner, SizeToContent = SizeToContent.Height }, dimOwner:true);
    }

    IEnumerable<JsonObject> BranchRows(IEnumerable<JsonObject> rows) =>
        rows.Where(x => liveSelectedBranch != null && x["branchId"]?.ToString() == liveSelectedBranch.Id);

    static string Cell(JsonObject? row, string key) => row?[key]?.ToString() ?? "—";
    static decimal TradeAmount(string value) => decimal.TryParse(NormalizeDecimalInput(value),NumberStyles.Number,
        CultureInfo.InvariantCulture,out var amount) ? amount : 0;

    void RenderTradePage()
    {
        if (liveGuard?.IsActive != true) return;
        if (trade.Branch != liveSelectedBranch?.Id) trade = new() { Branch = liveSelectedBranch?.Id };
        RenderDashboardHeader();
        var number = int.Parse(current.AsSpan(1));
        var section=TradeLinks.First(x=>x.Page==current || x.More.Contains(number));
        var heading = TradeStack(TradeText("←   "+section.Name,10,false,Muted),TradeText(TradeTitles[number-43],17,true,Ink));
        var back = TradeButton("رجوع",()=> Navigate(history.TryPop(out var prior) ? prior : "M16",false));
        var content = TradeStack(TradeColumns(heading,back,8));
        MountMerchantWorkspace(content);
        var state = LivePageState(number);
        if (state!=null)
        {
            content.Children.Add(state);
            return;
        }
        if(merchantOps==null && number is 46 or 47 or 48 or 49 or 52 or 55 or 56 or 58)
        {
            content.Children.Add(TradeCard("تعذر تحميل سجلات الفرع",TradeRefresh("إعادة المحاولة")));
            return;
        }
        if(number==54)content.Children.Add(TradeText("تُحفظ الأرقام عند تأكيد فاتورة الشراء. السجل يثبت الشراء فقط.",10,false,"#92530C"));
        var page = number switch {
            43 => OrderSharePage(), 44 => SalesListPage(), 45 => SaleDetailsPage(), 46 => SaleReturnPage(),
            47 => ShiftPage(), 48 => CountPage(), 49 => ContactsPage(false), 50 => SupplierLedgerPage(),
            51 => PurchasePage(), 52 => PurchaseReturnPage(), 53 => MovementPage(), 54 => SerialPage(),
            55 => WarrantyPage(), 56 => ContactsPage(true), 57 => ProfitPage(), 58 => PromotionsPage(),
            59 => SyncPage(), _ => throw new ArgumentOutOfRangeException()
        };
        content.Children.Add(page);
    }
}
