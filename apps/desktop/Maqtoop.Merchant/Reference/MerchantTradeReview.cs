using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    // Isolated design review. It never acquires a session or calls the server.
    int reviewPage, reviewStep;
    readonly Stack<(int Page,int Step)> reviewHistory = new();
    Grid? reviewSurface;
    StackPanel? reviewToolbar;
    FrameworkElement? reviewLayer;
    const string Ink = "#20212A", Muted = "#58677D", Wine = "#C90025", Green = "#087855";
    internal void OpenTradeReview()
    {
        if (liveMode) throw new InvalidOperationException();
        WindowState = WindowState.Maximized;
        Title = "مقطوب | مراجعة التصميم · بيانات تجريبية";
        reviewToolbar = TradeActions();
        reviewSurface = new Grid { Width=1104,Height=621,Background=ColorBrush("#F5F6F8"),FlowDirection=FlowDirection.LeftToRight };
        var shell = new DockPanel { Background=ColorBrush("#F5F6F8") };
        DockPanel.SetDock(reviewToolbar,Dock.Top);
        shell.Children.Add(reviewToolbar);
        shell.Children.Add(new Viewbox { Child=reviewSurface,Stretch=Stretch.Uniform,VerticalAlignment=VerticalAlignment.Top });
        Content=shell;
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==System.Windows.Input.Key.Escape) { ReviewBack(); e.Handled=true; }
            if(e.Key==System.Windows.Input.Key.PageDown) { AdvanceReview(1); e.Handled=true; }
            if(e.Key==System.Windows.Input.Key.PageUp) { AdvanceReview(-1); e.Handled=true; }
        };
        ShowTradeScenario(43,1);
    }

    void AdvanceReview(int direction)
    {
        var page=reviewPage;
        var step=reviewStep+direction;
        if(step<1) { page=page==43 ? 59 : page-1; step=TradeScenarios[page].Names.Length; }
        else if(step>TradeScenarios[page].Names.Length) { page=page==59 ? 43 : page+1; step=1; }
        ShowTradeScenario(page,step);
    }

    void ReviewBack()
    {
        if(reviewHistory.TryPop(out var last)) ShowTradeScenario(last.Page,last.Step,false);
        else ShowTradeScenario(reviewPage,1,false);
    }

    Button ReviewButton(string caption,Action action,bool primary=false)
    {
        var b=SettingsAction(caption,null,primary);
        b.Margin=new Thickness(3);
        b.FontSize=10;
        b.MinHeight=26;
        b.VerticalAlignment=VerticalAlignment.Center;
        b.Padding=new Thickness(10,2,10,2);
        if(primary) b.Background=ColorBrush(Wine);
        b.Click+=(_,_)=>action();
        return b;
    }

    Button Go(string caption,int step=1,bool primary=false,int page=0)
    {
        var b=ReviewButton(caption,()=>ShowTradeScenario(page==0?reviewPage:page,step),primary);
        b.IsEnabled=step>0;
        return b;
    }

    void ShowTradeScenario(int page,int step,bool remember=true)
    {
        if(liveMode || reviewSurface==null || reviewToolbar==null) return;
        if(remember && reviewPage>0 && (page,step)!=(reviewPage,reviewStep)) reviewHistory.Push((reviewPage,reviewStep));
        reviewPage=page; reviewStep=step; reviewLayer=null;
        var spec=TradeScenarios[page];
        var pages=TradePicker("الواجهة",TradeTitles.Select((s,i)=>$"M{i+43}  ·  {s}").ToArray());
        var steps=TradePicker("الحالة",spec.Names.Select((s,i)=>$"{i+1:00}  ·  {s}").ToArray());
        pages.SelectedIndex=page-43; steps.SelectedIndex=step-1;
        pages.Width=235;steps.Width=210;
        pages.SelectionChanged+=(_,_)=>{ if(pages.SelectedIndex>=0) ShowTradeScenario(43+pages.SelectedIndex,1); };
        steps.SelectionChanged+=(_,_)=>{ if(steps.SelectedIndex>=0) ShowTradeScenario(page,steps.SelectedIndex+1); };
        reviewToolbar.Children.Clear();
        foreach(var item in new UIElement[]{TradeText("  مراجعة التصميم · بيانات تجريبية دون حفظ   ",12,true,Wine),pages,steps,
            ReviewButton("السابق",()=>AdvanceReview(-1)),ReviewButton("التالي",()=>AdvanceReview(1),true),ReviewButton("رجوع",ReviewBack)})
            reviewToolbar.Children.Add(item);
        reviewSurface.Children.Clear();
        void Place(FrameworkElement item,double x,double y,double width,double height)
        {
            item.HorizontalAlignment=HorizontalAlignment.Left;
            item.VerticalAlignment=VerticalAlignment.Top;
            item.Width=width;item.Height=height;item.Margin=new Thickness(x,y,0,0);
            reviewSurface.Children.Add(item);
        }
        var rail=TradeStack(new Border { Background=Brushes.White, CornerRadius=new CornerRadius(6),Margin=new Thickness(12,10,12,9),
            Child=new Image { Source=new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Maqtoop.Desktop.UI;component/Assets/Logo.png")),Height=43,Stretch=Stretch.Uniform } });
        var caption=TradeText("مساحة التاجر",10,false,"#FFFFFF");
        caption.Margin=new Thickness(10,0,10,3);
        rail.Children.Add(caption);
        tradeScroller=CreateTradeScroller(TradeStack(),"M"+page,true);
        tradeScroller.Height=492;
        rail.Children.Add(tradeScroller);
        rail.Children.Add(TradeText("     ●   متصل     ·     فرع حدة",10,false,"#A9ECCF"));
        Place(new Border { Child=rail, Background=ColorBrush("#20212A") },952,0,152,621);
        Place(new Border { Background=Brushes.White,Padding=new Thickness(17,0,17,0),
            Child=TradeColumns(TradeActions(DashboardIcon("i-store",Ink,14),TradeText("   فرع حدة   ﹀",11,true)),
                TradeActions(DashboardIcon("i-search",Muted,14),TradeText("   ابحث برقم الطلب أو الاسم             ",10,false,Muted),
                    DashboardIcon("i-bell",Ink,15),TradeText("      "),DashboardIcon("i-user",Ink,15))) },0,0,952,42);
        var body=step>spec.Names.Length-4 ? ScenarioNotice(page,spec.Names.Length-step) : page switch {
            43=>ReviewOrder(step),44=>ReviewInvoices(step),45=>ReviewInvoice(step),46=>ReviewReturns(step),
            47=>ReviewShift(step),48=>ReviewCount(step),49 or 56=>ReviewContacts(page,step),50=>ReviewLedger(step),
            51=>ReviewPurchase(step),52=>ReviewSupplierReturn(step),53=>ReviewMovements(step),54=>ReviewSerials(step),
            55=>ReviewWarranty(step),57=>ReviewProfit(step),58=>ReviewOffers(step),59=>ReviewSync(step),
            _=>throw new ArgumentOutOfRangeException(nameof(page))
        };
        var view=new ScrollViewer {Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,FlowDirection=FlowDirection.RightToLeft };
        Place(view,18,48,916,568);
        if(reviewLayer!=null)
        {
            var shade=new Grid {Background=new SolidColorBrush(Color.FromArgb(94,18,22,34))};
            shade.Children.Add(reviewLayer);
            reviewSurface.Children.Add(shade);
            view.IsHitTestVisible=rail.IsHitTestVisible=false;
            System.Windows.Input.KeyboardNavigation.SetTabNavigation(view,System.Windows.Input.KeyboardNavigationMode.None);
            System.Windows.Input.KeyboardNavigation.SetTabNavigation(rail,System.Windows.Input.KeyboardNavigationMode.None);
        }
    }

    StackPanel ReviewHeading(string title,string subtitle,params UIElement[] buttons)
    {
        var left=TradeActions(buttons);
        left.HorizontalAlignment=HorizontalAlignment.Right;
        return TradeStack(TradeText("←   "+TradeLinks.First(l=>l.Page=="M"+reviewPage || l.More.Contains(reviewPage)).Name,10,false,Muted),
            TradeColumns(TradeStack(TradeText(title,17,true,Ink),subtitle=="" ? new Border() : TradeText(subtitle,10,false,Muted)),left,1));
    }

    void Overlay(string heading,double width,bool drawer,params UIElement[] contents)
    {
        var close=ReviewButton("×",ReviewBack);
        close.HorizontalAlignment=HorizontalAlignment.Right;
        var body=TradeStack(TradeColumns(TradeText(heading,14,true,Ink),close,6),new Separator());
        foreach(var item in contents) body.Children.Add(item);
        reviewLayer=new Border { Child=new ScrollViewer { Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled },Padding=new Thickness(15),Width=width,MaxHeight=590,
            Background=Brushes.White,CornerRadius=new CornerRadius(drawer?0:10),
            VerticalAlignment=drawer?VerticalAlignment.Stretch:VerticalAlignment.Center,
            HorizontalAlignment=drawer?HorizontalAlignment.Left:HorizontalAlignment.Center,
            Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=18,ShadowDepth=4,Opacity=.18} };
    }

    Border Ribbon(string text,string tone="ok")
    {
        var (bg,fg)=tone switch { "error"=>("#FFF1F2","#B01832"),"warn"=>("#FFF7DF","#935903"),
            "info"=>("#EDF4FF","#225BA5"),_=>("#EBFBF4",Green) };
        return new Border {Background=ColorBrush(bg),CornerRadius=new CornerRadius(5),Padding=new Thickness(10,4,10,4),
            Margin=new Thickness(0,6,0,3),Child=TradeText(text,10,true,fg) };
    }

    UniformGrid Equal(params UIElement[] children)
    {
        var root=new UniformGrid { Rows=1,FlowDirection=FlowDirection.RightToLeft };
        foreach(var item in children) root.Children.Add(new Border {Margin=new Thickness(3,1,3,1),Child=item});
        return root;
    }

    StackPanel FieldBox(string name,string value,bool pick=false)
    {
        FrameworkElement field = pick ? TradePicker(name,value) : TradeInput(name,value);
        if (value.Contains('•') || Guid.TryParse(value,out _)) field.FlowDirection=FlowDirection.LeftToRight;
        return TradeStack(TradeText(name,10,false,Muted),field);
    }

    Border Filters(params string[] names) => MerchantWorkspaceCard(Equal(names.Select((x,i)=>
        i==0 && x.StartsWith("بحث") ? (UIElement)TradeInput(x,x) : TradePicker(x,x)).ToArray()));

    StackPanel Sheet(string headers,params string[] lines)
    {
        var grid=TradeStack(TradeRow(true,headers.Split('|')));
        foreach(var line in lines)
        {
            var selected=line.StartsWith('*');
            var row=TradeRow(false,line.TrimStart('*').Split('|'));
            if(selected)
            {
                row.Background=ColorBrush("#FFF3F5");
                row.BorderBrush=ColorBrush(Wine);
                row.BorderThickness=new Thickness(0,0,2,0);
            }
            grid.Children.Add(row);
        }
        return grid;
    }

    StackPanel Pairs(params string[] lines)
    {
        var stack=TradeStack();
        foreach(var line in lines)
        {
            var values=line.Split('|');
            if(values.Length<2) stack.Children.Add(TradeText(line,10,false,Muted));
            else
            {
                var value=TradeText(values[1],10,true,Ink);
                value.TextAlignment=TextAlignment.Left;
                stack.Children.Add(TradeColumns(TradeText(values[0],10,false,Muted),value,1));
            }
        }
        return stack;
    }

    Border AmountPanel(string label,string amount,bool positive=false)
    {
        var tile=TradeCard(label,TradeText(amount,15,true,positive ? Green : Ink));
        if(positive) tile.Background=ColorBrush("#ECFAF4");
        return tile;
    }

    FrameworkElement ScenarioNotice(int page,int state)
    {
        var spec=TradeScenarios[page];
        var root=ReviewHeading(TradeTitles[page-43],"");
        if(state==2)
        {
            root.Children.Add(TradeText("جارٍ التحميل…"));
            var skeleton=TradeStack();
            for(int i=0;i<7;i++)
            {
                var row=new UniformGrid { Rows=1 };
                for(int j=0;j<5;j++) row.Children.Add(new Border { Background=ColorBrush("#EEF0F4"),Height=12,
                    Margin=new Thickness(9,11,9+(j*13+i*9)%43,11),CornerRadius=new CornerRadius(5) });
                skeleton.Children.Add(row);
            }
            var side=TradeStack();
            for(int i=0;i<6;i++) side.Children.Add(new Border { Background=ColorBrush("#EEF0F4"),Height=13,
                Margin=new Thickness(8,10,i%2==0?65:15,10),CornerRadius=new CornerRadius(5) });
            root.Children.Add(TradeColumns(MerchantWorkspaceCard(skeleton),MerchantWorkspaceCard(side)));
            return root;
        }
        if(page==44 && state==3) root.Children.Add(Filters("بحث برقم الفاتورة","فرع حدة","الكاشير · الكل","اليوم","الحالة · الكل"));
        var action=state switch {0=>"تغيير الفرع",1=>"إعادة المحاولة",_=>spec.Action};
        int target=state==3 ? page switch {45=>44,46=>45,_=>page} : page;
        var icon=DashboardIcon(state==0?"i-lock":state==1?"i-alert":"i-box",state==3?Muted:Wine,25);
        var message=TradeText(state==0?spec.Denied:state==1?spec.Error:spec.Empty,13,true,Ink);
        message.TextAlignment=TextAlignment.Center;
        var actions=TradeActions(Go(action,state==3 && page is 49 or 56 or 58?2:1,true,target));
        if(state!=3) actions.Children.Add(ReviewButton("رجوع",ReviewBack));
        actions.HorizontalAlignment=HorizontalAlignment.Center;
        var content=TradeStack(icon,message,actions);
        content.VerticalAlignment=VerticalAlignment.Center;
        var card=MerchantWorkspaceCard(content);
        card.Height=state==3?305:390;
        root.Children.Add(card);
        return root;
    }
}
