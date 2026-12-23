using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    Viewbox? deskReference;
    ScrollViewer? deskBody;
    double deskMenuOffset;
    string? expandedDesk;
    bool deskCompact;
    bool deskRefreshFailed;
    bool deskCommerceFailed, deskStockFailed, deskAccountsFailed;
    int deskFontSize = 14;
    int deskPageSize = 10;
    int deskPrefsRevision;
    string? deskPrefsUpdatedAt;
    bool scaleDeskFont;
    string? deskOrder;
    string? deskAccount;
    string? deskMerchant;
    readonly Dictionary<string,string> deskQueries = new();
    readonly Dictionary<string,string> deskInputs = new();
    readonly Dictionary<string,double> deskOffsets = new();
    readonly Dictionary<string,int> deskFilters = new();
    const string Ink = "#171A20", Muted = "#626774", Red = "#E60022", Line = "#E7E8EC", Surface = "#F6F6F8";
    static Brush Paint(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    TextBlock Caption(string text, double size=14, string color=Ink, bool bold=false) => new()
    {
        Text=text, FontFamily=arabic, FontSize=scaleDeskFont ? Math.Clamp(size + (deskFontSize - 14), 10, 30) : size, Foreground=Paint(color),
        TextWrapping=TextWrapping.Wrap, VerticalAlignment=VerticalAlignment.Center,
        FontWeight=bold?FontWeights.Bold:FontWeights.Normal
    };
    static Border DeskCard(UIElement child, int pad=16) => new()
    {
        Background=Brushes.White, BorderBrush=Paint(Line), BorderThickness=new Thickness(1),
        CornerRadius=new CornerRadius(14), Padding=new Thickness(pad), Margin=new Thickness(0,0,0,14), Child=child
    };
    Image DeskIcon(string id, string color, double size=18) => new()
    {
        Width=size, Height=size, Source=ReferenceIcon("i-"+id,Paint(color)), VerticalAlignment=VerticalAlignment.Center
    };
    Button DeskButton(string label, Action run, bool primary=false, string? icon=null)
    {
        var color=primary?"#FFFFFF":Ink;
        var content=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        if(icon!=null)
        {
            var image=DeskIcon(icon,color,16);
            image.Margin=new Thickness(0,0,label.Length>0?8:0,0);
            content.Children.Add(image);
        }
        if(label.Length>0) content.Children.Add(Caption(label,13,color,true));
        var button=new Button { Content=content, Background=primary?Paint(Red):Brushes.White, BorderBrush=primary?Paint(Red):Paint(Line),
            Padding=new Thickness(12,6,12,6), MinHeight=36, Cursor=Cursors.Hand, Margin=new Thickness(0,0,7,5),
            HorizontalContentAlignment=HorizontalAlignment.Center };
        button.SetResourceReference(StyleProperty,"DeskAction");
        AutomationProperties.SetName(button,label);
        button.Click+=(_,_)=>{if(liveGuard?.IsActive==true)run();};
        return button;
    }
    TextBox DeskInput(string name,string text="")
    {
        var field=new TextBox { Text=text, FontFamily=arabic, FontSize=scaleDeskFont ? deskFontSize : 14, Background=Brushes.White, Foreground=Paint(Ink),
            BorderBrush=Paint("#D2D5DD"), BorderThickness=new Thickness(1), Padding=new Thickness(10,4,10,4), MinHeight=37, VerticalContentAlignment=VerticalAlignment.Center,
            ToolTip=name, MaxLength=500 };
        AutomationProperties.SetName(field,name);
        return field;
    }
    static void DockTo(DockPanel panel,UIElement element,Dock edge)
    {
        DockPanel.SetDock(element,edge switch {Dock.Left=>Dock.Right,Dock.Right=>Dock.Left,_=>edge});
        panel.Children.Add(element);
    }
    static DeskGroup GroupFor(string id)
    {
        var direct=DeskGroups.FirstOrDefault(g=>g.Pages.Contains(id));
        if(direct!=null)return direct;
        var parent=DeskLinks.First(l=>l.Value.Contains(id)).Key;
        return GroupFor(parent);
    }
    void ClearDesk()
    {
        deskOrder=deskMerchant=deskAccount=expandedDesk=null;
        deskMenuOffset=0;
        flushPendingDraft=null;
        deskRevisions.Clear();draftRetries.Clear();deskSavedSnapshots.Clear();
        deskOffsets.Clear();deskQueries.Clear();deskInputs.Clear();deskFilters.Clear();
        deskRefreshFailed=deskCommerceFailed=deskAccountsFailed=deskStockFailed=false;
        deskFontSize=14;deskPageSize=10;deskPrefsRevision=0;deskPrefsUpdatedAt=null;
        ClearDeskOps();
        pendingDeskMessage=null;deskCount=0;
        deskSheet=null;deskBody=null;
        if(deskReference!=null)
        {
            liveScrollViewer.Content=deskReference;
            liveScrollViewer.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            canvas.RenderTransform=new TranslateTransform(0,-30);
        }
    }
    DockPanel DeskRail(bool compact)
    {
        var rail=new DockPanel {Width=compact?64:Math.Clamp(ActualWidth*.153,212,264),Background=Paint("#20212A"),FlowDirection=FlowDirection.RightToLeft};
        var logo=new Image { Source=new BitmapImage(new Uri("pack://application:,,,/Maqtoop.Desktop.UI;component/Assets/Logo.png")),
            Width=compact?48:108, Height=compact?40:54, Stretch=Stretch.Uniform };
        var brand=new Border{Background=Brushes.White,CornerRadius=new CornerRadius(8),Margin=new Thickness(9,10,9,4),Padding=new Thickness(3),Child=logo};
        DockTo(rail,brand,Dock.Top);
        var toggle=DeskButton(compact?"":"مركز التشغيل",()=>{deskCompact=!deskCompact;MountDesk();},false);
        var strip=new DockPanel();
        DockTo(strip,DeskIcon("list","#FFFFFF"),Dock.Right);
        if(!compact)strip.Children.Add(new Border {Padding=new Thickness(10,0,0,0),Child=Caption("مركز التشغيل",14,"#FFFFFF",true)});
        toggle.Content=strip;toggle.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        toggle.Background=toggle.BorderBrush=Paint(Ink);
        toggle.ToolTip="توسيع أو طي القائمة";
        DockTo(rail,toggle,Dock.Top);
        var exit=DeskButton("",()=>_ = LiveLogoutAsync());
        exit.Background=exit.BorderBrush=Paint("#30313C");
        exit.Margin=new Thickness(7);
        var end=new DockPanel();
        DockTo(end,DeskIcon("logout","#FFFFFF"),Dock.Left);
        if(!compact)end.Children.Add(Caption(liveGuard!.Current!.LoginName+"  ·  خروج",13,"#FFFFFF"));
        exit.Content=end;exit.ToolTip="تسجيل الخروج";exit.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        AutomationProperties.SetName(exit,"تسجيل الخروج");
        DockTo(rail,exit,Dock.Bottom);
        var list=new StackPanel();
        var scroll=new ScrollViewer {VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=list,PanningMode=PanningMode.VerticalOnly};
        rail.Children.Add(scroll);
        var selected=GroupFor(current);
        Button? active=null;
        void Fill()
        {
            list.Children.Clear();active=null;
            foreach(var group in DeskGroups)
            {
                bool open=expandedDesk==group.Name && !compact;
                bool highlight=group==selected;
                var main=DeskButton("",()=>{
                    if(compact){deskCompact=false;expandedDesk=group.Name;MountDesk();return;}
                    expandedDesk=open?null:group.Name;Fill();
                });
                var row=new DockPanel();
                DockTo(row,DeskIcon(group.Icon[2..],"#FFFFFF"),Dock.Right);
                if(!compact)
                {
                    DockTo(row,DeskIcon(open?"down":"chev","#FFFFFF",13),Dock.Left);
                    row.Children.Add(new Border{Padding=new Thickness(9,0,0,0),Child=Caption(group.Name,14,"#FFFFFF",highlight)});
                }
                main.Content=row;main.ToolTip=group.Name;main.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                main.Background=main.BorderBrush=Paint(highlight?"#AB142A":open?"#353642":Ink);
                main.Margin=new Thickness(6,1,6,1);main.MinHeight=40;
                AutomationProperties.SetName(main,group.Name);
                list.Children.Add(main);
                if(highlight)active=main;
                if(!open)continue;
                foreach(string target in group.Pages)
                {
                    bool chosen=current==target;
                    var sub=DeskButton(DeskTitles[target],()=>Navigate(target));
                    sub.Content=Caption(DeskTitles[target],13,"#FFFFFF",chosen);
                    sub.Background=Paint(chosen?"#464653":"#2B2C36");
                    sub.BorderBrush=Paint(chosen?"#FA375B":"#2B2C36");sub.BorderThickness=new Thickness(3,0,0,0);
                    sub.HorizontalContentAlignment=HorizontalAlignment.Left;sub.Padding=new Thickness(22,4,5,4);
                    sub.Margin=new Thickness(8,0,8,0);sub.MinHeight=34;
                    list.Children.Add(sub);
                    if(chosen)active=sub;
                }
            }
        }
        Fill();
        scroll.ScrollChanged+=(_,_)=>{if(scroll.IsLoaded)deskMenuOffset=scroll.VerticalOffset;};
        scroll.Loaded+=(_,_)=>{scroll.ScrollToVerticalOffset(deskMenuOffset);active?.BringIntoView();};
        return rail;
    }

    FrameworkElement DeskHeader()
    {
        var head=new DockPanel { Margin=new Thickness(16,10,16,6) };
        if(current!="A02" && history.Count>0)
            DockTo(head,DeskButton("رجوع",()=>{if(history.TryPop(out var id))Navigate(id,false);},false,"back"),Dock.Right);
        DockTo(head,DeskButton("تحديث",()=>_ = RefreshDesk(),false,"sync"),Dock.Left);
        var bell=DeskButton("",()=>Navigate("A36"),false,"bell");
        bell.ToolTip="مركز العمليات والتنبيهات";AutomationProperties.SetName(bell,"التنبيهات");
        DockTo(head,bell,Dock.Left);
        if(ActualWidth>=980)
            DockTo(head,new Border {Padding=new Thickness(5,0,14,0),Child=Caption("إدارة مقطوب   ·   "+liveGuard!.Current!.LoginName,14,Ink,true)},Dock.Right);
        var find=new ComboBox { IsEditable=true, IsTextSearchEnabled=false, FontFamily=arabic,FontSize=14,
            HorizontalAlignment=HorizontalAlignment.Left, Width=ActualWidth<770?140:290, Height=37,Margin=new Thickness(4,0,8,5),Padding=new Thickness(8,3,8,3),
            ToolTip="ابحث عن شاشة أو طلب", ItemsSource=DeskTitles.Values.ToList() };
        AutomationProperties.SetName(find,"بحث في الواجهات والطلبات");
        var entries=DeskTitles.ToDictionary(k=>k.Value,k=>k.Key);
        foreach(var o in liveAdminOrders)if(o["orderId"] is {} id)entries["طلب "+id]="A04";
        bool changing=false;
        find.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,_)=>{
            if(changing||!find.IsKeyboardFocusWithin)return;
            changing=true;
            var query=find.Text.Trim();
            find.ItemsSource=entries.Keys.Where(k=>k.Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
            find.IsDropDownOpen=true;changing=false;
        }));
        void Jump()
        {
            if(!entries.TryGetValue(find.Text,out var id))return;
            if(id=="A04"&&find.Text.StartsWith("طلب "))deskOrder=find.Text[4..];
            Navigate(id);
        }
        find.DropDownClosed+=(_,_)=>{if(!changing&&find.IsLoaded)Jump();};
        find.KeyDown+=(_,e)=>{if(e.Key==Key.Enter&&!find.IsDropDownOpen)Jump();};
        find.Text="ابحث في الإدارة";find.GotKeyboardFocus+=(_,_)=>{if(find.Text=="ابحث في الإدارة")find.Text="";};
        head.Children.Add(find);
        return new Border{Background=Brushes.White,BorderBrush=Paint(Line),BorderThickness=new Thickness(0,0,0,1),Child=head};
    }

    async Task RefreshDesk()
    {
        if(liveGuard?.Capture() is not {} stamp)return;
        ResetDeskOpsCaches();
        await RefreshAdminLiveAsync();
        if(liveGuard.IsCurrent(stamp)&&DeskTitles.ContainsKey(current))MountDesk();
    }

    void MountDesk()
    {
        if(!liveMode || liveGuard?.IsActive!=true || !DeskTitles.ContainsKey(current))return;
        deskSheet=null;deskCount=0;
        deskReference??=(Viewbox)liveScrollViewer.Content;
        liveScrollViewer.Content=null;
        liveScrollViewer.VerticalScrollBarVisibility=ScrollBarVisibility.Disabled;
        var root=new DockPanel { Background=Paint(Surface),FlowDirection=FlowDirection.RightToLeft };
        root.Resources.MergedDictionaries.Add(new ResourceDictionary {Source=new Uri("/Maqtoop.Admin;component/Workspace/DeskTheme.xaml",UriKind.Relative)});
        DockTo(root,DeskRail(deskCompact||ActualWidth<900),Dock.Right);
        DockTo(root,DeskHeader(),Dock.Top);
        scaleDeskFont=true;
        try
        {
        var body=new StackPanel {Margin=new Thickness(20,14,20,18)};
        var scroll=new ScrollViewer {Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        deskBody=scroll;
        root.Children.Add(scroll);
        liveScrollViewer.Content=root;
        scroll.Loaded+=(_,_)=>scroll.ScrollToVerticalOffset(deskOffsets.GetValueOrDefault(current));
        var title=new DockPanel {Margin=new Thickness(0,0,0,14)};
        if(current!="A02")DockTo(title,Caption(GroupFor(current).Name+"  /  "+DeskTitles[current],12,Muted),Dock.Top);
        title.Children.Add(Caption(DeskTitles[current],24,Ink,true));body.Children.Add(title);
        if(deskRefreshFailed)
        {
            body.Children.Add(DeskCard(Caption("تعذّر تحديث بيانات الإدارة. أعد المحاولة قبل متابعة العمل.",15,Red,true)));
            body.Children.Add(DeskButton("إعادة المحاولة",()=>_ = RefreshDesk(),true));
            return;
        }
        if ((deskCommerceFailed && current is "A02" or "A03" or "A04" or "A15" or "A20" or "A21" or "A48" or "A62" or "A63" or "A74") ||
            (deskStockFailed && current is "A02" or "A06" or "A07" or "A53" or "A54" or "A57" or "A59") ||
            (deskAccountsFailed && current is "A11" or "A14" or "A29" or "A46" or "A60" or "A78"))
        {
            var warning=new WrapPanel();
            warning.Children.Add(Caption("تعذّر تحميل بعض البيانات من الخادم.",14,Red));
            warning.Children.Add(DeskButton("إعادة المحاولة",()=>_ = RefreshDesk(),false,"sync"));
            body.Children.Add(DeskCard(warning));
        }
        if(current!="A02" && DeskLinks.TryGetValue(current,out var targets))
        {
            var links=new WrapPanel{Margin=new Thickness(0,0,0,9)};
            foreach(var target in targets)
                links.Children.Add(DeskButton(DeskTitles[target],()=>Navigate(target),false,"chev"));
            body.Children.Add(links);
        }
        DeskContent(body);
        }
        finally { scaleDeskFont=false; }
    }
}
