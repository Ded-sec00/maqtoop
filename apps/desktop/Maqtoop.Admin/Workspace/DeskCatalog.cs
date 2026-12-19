using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    sealed record DeskProduct(Draft Draft,string Title,string Merchant,string Price,string Status,string Published);

    void DeskCatalog(Panel body)
    {
        var rows=liveAdminDrafts.Select(d=>new DeskProduct(d,d.Title,d.MerchantName??d.MerchantId??"—",
            d.Content["supplyAmount"]?.ToString()??"—",d.State switch
            {
                "pending_review"=>"بانتظار المراجعة","approved"=>"معتمدة","changes_requested"=>"مطلوب تعديل",
                "rejected"=>"مرفوضة","withdrawn"=>"مسحوبة","draft"=>"مسودة",_=>d.State
            },d.Published?"منشور":"غير منشور")).ToList();
        var block=new StackPanel();
        var controls=new DockPanel {Margin=new Thickness(0,0,0,12)};
        var grid=new DataGrid {IsReadOnly=true,CanUserAddRows=false,CanUserDeleteRows=false,AutoGenerateColumns=false,
            SelectionMode=DataGridSelectionMode.Single,SelectionUnit=DataGridSelectionUnit.FullRow,HeadersVisibility=DataGridHeadersVisibility.Column,
            FlowDirection=FlowDirection.RightToLeft,Background=Brushes.White,BorderBrush=Paint(Line),BorderThickness=new Thickness(1),
            RowHeight=46,ColumnHeaderHeight=42,FontFamily=arabic,FontSize=14,MaxHeight=460,MinHeight=110,
            GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,HorizontalGridLinesBrush=Paint(Line)};
        foreach(var (caption,prop,width) in new[]{("اسم الصنف","Title",2.0),("التاجر","Merchant",1.4),("سعر التوريد (ر.ي)","Price",1.2),
            ("حالة المراجعة","Status",1.3),("النشر","Published",1.0)})
            grid.Columns.Add(new DataGridTextColumn {Header=caption,Binding=new Binding(prop),MinWidth=110,Width=new DataGridLength(width,DataGridLengthUnitType.Star)});
        void Open(){if(grid.SelectedItem is DeskProduct row)_=OpenAdminDraftLiveAsync(row.Draft.Id);}
        var open=DeskButton("مراجعة منتج",Open,true,"eye");
        grid.SelectionChanged+=(_,_)=>open.IsEnabled=grid.SelectedItem is DeskProduct;
        grid.MouseDoubleClick+=(_,e)=>{if(ItemsControl.ContainerFromElement(grid,e.OriginalSource as DependencyObject) is DataGridRow)Open();};
        var query=DeskInput("بحث باسم الصنف أو التاجر",deskQueries.GetValueOrDefault("A08",""));
        var state=new ComboBox {ItemsSource=new[]{"كل الحالات","بانتظار المراجعة","معتمدة","مطلوب تعديل","مرفوضة","مسحوبة","مسودة"},
            SelectedIndex=deskFilters.GetValueOrDefault("A08"),MinWidth=144,Margin=new Thickness(8,0,8,0)};
        DockTo(controls,open,Dock.Left);DockTo(controls,state,Dock.Left);controls.Children.Add(query);
        var summary=Caption("",13,Muted);summary.Margin=new Thickness(0,12,0,0);
        AutomationProperties.SetName(summary,"عدد نتائج القائمة");
        void Filter()
        {
            deskQueries["A08"]=query.Text;deskFilters["A08"]=state.SelectedIndex;
            var found=rows.Where(r=>(state.SelectedIndex==0||r.Status==state.SelectedItem?.ToString()) &&
                (r.Title+" "+r.Merchant).Contains(query.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToList();
            grid.ItemsSource=found;
            grid.SelectedItem=found.FirstOrDefault(x=>x.Draft.Id==liveSelectedAdminDraft?.Id);
            open.IsEnabled=grid.SelectedItem!=null;
            deskCount=found.Count;
            summary.Text=found.Count==0?"لا توجد نتائج مطابقة":$"1–{found.Count} من {found.Count} سجلًا";
        }
        query.TextChanged+=(_,_)=>Filter();state.SelectionChanged+=(_,_)=>Filter();Filter();
        block.Children.Add(controls);block.Children.Add(grid);block.Children.Add(summary);
        body.Children.Add(DeskCard(block));
    }

    void DeskReview(Panel body)
    {
        if(liveSelectedAdminDraft is not {} draft)
        {
            body.Children.Add(DeskCard(Caption("افتح مسودة من الكتالوج لمراجعة بيانات المنتج والضمان.")));
            body.Children.Add(DeskButton("اختيار منتج",()=>Navigate("A08"),true,"box"));
            return;
        }
        var strip=new DockPanel {Margin=new Thickness(0,0,0,14)};
        DockTo(strip,DeskButton("اعتماد ونشر",()=>ShowAdminWarrantyAndReviewDialog(draft),true,"shield"),Dock.Left);
        DockTo(strip,DeskButton("سجل النسخ والمقارنة",()=>_ = ShowAdminRevisionsDialogAsync(draft),false,"clock"),Dock.Left);
        strip.Children.Add(Caption(draft.Title,19,Ink,true));
        body.Children.Add(strip);
        var split=new Grid();
        split.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(3,GridUnitType.Star)});
        split.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(2,GridUnitType.Star)});
        var info=new StackPanel();
        info.Children.Add(Caption("بيانات العرض",17,Ink,true));
        foreach(var (label,value) in new[]{("التاجر",draft.MerchantName??draft.MerchantId??"—"),("الفرع",draft.BranchId),
            ("سعر التاجر",ReviewFieldValue("سعر التاجر")),("سعر العرض للعميل",CustomerPriceForReview(draft)),
            ("المتغير",ReviewFieldValue("المتغير")),("الوصف",ReviewFieldValue("الوصف")),("رقم النسخة",draft.Revision.ToString())})
        {
            var row=new DockPanel {Margin=new Thickness(0,8,0,6)};
            var name=Caption(label,13,Muted);name.Width=146;DockTo(row,name,Dock.Right);
            var val=Caption(value,14,Ink,true);AutomationProperties.SetName(val,label);row.Children.Add(val);info.Children.Add(row);
        }
        var photo=new StackPanel();
        photo.Children.Add(Caption("صور المنتج",17,Ink,true));
        if(liveAdminImages.Count==0)photo.Children.Add(Caption("لا توجد صور مرفقة",13,Muted));
        foreach(var bitmap in liveAdminImages)
            photo.Children.Add(new Image {Source=bitmap,Height=190,Stretch=Stretch.Uniform,Margin=new Thickness(0,8,0,0)});
        var panel=DeskCard(info);panel.Margin=new Thickness(0,0,12,14);split.Children.Add(panel);
        var pictures=DeskCard(photo);Grid.SetColumn(pictures,1);split.Children.Add(pictures);
        body.Children.Add(split);
        var reason=draft.Reviews.LastOrDefault()?["reason"]?.ToString();
        if(!string.IsNullOrWhiteSpace(reason))body.Children.Add(DeskCard(Caption("آخر ملاحظة   ·   "+reason)));
        body.Children.Add(Caption("يفتح زر الاعتماد خيارات المراجعة والضمان وطلب التعديل. يتطلب تنفيذ القرار تأكيدًا منفصلًا.",13,Muted));
    }
}