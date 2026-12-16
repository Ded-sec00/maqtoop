using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    async Task ReloadTradeAsync()
    {
        var state=trade;
        if(state.Loading || liveGuard?.IsActive!=true) return;
        state.Loading=true;
        state.LoadFailed=false;
        Navigate(current,false);
        try { await RefreshMerchantLiveAsync(); }
        finally
        {
            state.Loading=false;
            if(state==trade && liveGuard?.IsActive==true && (IsTradePage(current) || IsMerchantRegister(current))) Navigate(current,false);
        }
    }

    FrameworkElement? LivePageState(int page)
    {
        var spec=TradeScenarios[page];
        Border Message(string icon,string message,params UIElement[] controls)
        {
            var caption=TradeText(message,13,true,Ink);
            caption.TextAlignment=TextAlignment.Center;
            var actions=TradeActions(controls);
            actions.HorizontalAlignment=HorizontalAlignment.Center;
            var panel=TradeStack(DashboardIcon(icon,Muted,26),caption,actions);
            panel.VerticalAlignment=VerticalAlignment.Center;
            var card=MerchantWorkspaceCard(panel);
            card.Height=325;
            return card;
        }
        if(liveSelectedBranch==null || !liveBranches.Any(b=>b.Id==liveSelectedBranch.Id))
            return Message("i-lock",spec.Denied,TradeLink("تغيير الفرع","M16",true));
        if(trade.Loading)
        {
            var loading=TradeStack(TradeText("جارٍ التحميل…",12,true));
            for(int i=0;i<5;i++)
                loading.Children.Add(Equal(Enumerable.Range(0,5).Select(j=>(UIElement)new Border { Background=ColorBrush("#EEF0F4"),
                    Height=13,Margin=new Thickness(8,12,9+(j*13+i*9)%43,12),CornerRadius=new CornerRadius(5) }).ToArray()));
            return MerchantWorkspaceCard(loading);
        }
        bool failed=page switch {
            43=>!dashboardOrdersLoaded,
            44 or 45 or 46 or 55=>!dashboardPosLoaded,
            49 or 50 or 52=>!dashboardBatchesLoaded,
            57=>!dashboardPosLoaded || !dashboardBatchesLoaded,
            _=>false
        };
        if(failed || trade.LoadFailed)
            return Message("i-alert",spec.Error,TradeRefresh("إعادة المحاولة"));
        if(page==43 && !BranchRows(liveMerchantOrders).Any())
            return Message("i-box","لا توجد حصص مسجلة لهذا الفرع",TradeRefresh());
        if(page is 45 or 46 && SelectedSale()==null)
            return Message("i-file",trade.InvoiceId==null?"اختر الفاتورة من كشف الفرع":spec.Empty,TradeLink("كشف الفواتير","M44",true));
        if(page is 50 or 52 && !BranchRows(liveMerchantBatches).Any())
            return Message("i-box",spec.Empty,TradeRefresh(),TradeLink("فاتورة شراء جديدة","M51"));
        if(page==53 && inventory==null && !dashboardPosLoaded)
            return Message("i-box",spec.Empty,TradeRefresh());
        return null;
    }
}
