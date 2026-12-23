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
            RowHeight=double.NaN,MinRowHeight=48,ColumnHeaderHeight=54,FontFamily=arabic,FontSize=14,MaxHeight=460,MinHeight=110,
            GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,HorizontalGridLinesBrush=Paint(Line)};
        ScrollViewer.SetHorizontalScrollBarVisibility(grid,ScrollBarVisibility.Auto);
        var cellText=new Style(typeof(TextBlock));
        cellText.Setters.Add(new Setter(TextBlock.TextWrappingProperty,TextWrapping.Wrap));
        cellText.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(6,5,6,5)));
        cellText.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center));
        foreach(var (caption,prop,width) in new[]{("اسم الصنف","Title",2.0),("التاجر","Merchant",1.4),("سعر التوريد (ر.ي)","Price",1.2),
            ("حالة المراجعة","Status",1.3),("النشر","Published",1.0)})
            grid.Columns.Add(new DataGridTextColumn {Header=caption,Binding=new Binding(prop),ElementStyle=cellText,MinWidth=prop=="Title"?212:prop=="Merchant"?170:prop=="Price"?146:110,Width=new DataGridLength(width,DataGridLengthUnitType.Star)});
        grid.SizeChanged+=(_,args)=>{
            if(!args.WidthChanged)return;
            var available=Math.Floor(args.NewSize.Width-SystemParameters.VerticalScrollBarWidth-4);
            double[] shares=[0.32,0.23,0.17,0.15,0.13];
            for(int index=0;index<grid.Columns.Count;index++)
            {
                var column=grid.Columns[index];
                column.Width=new DataGridLength(Math.Max(column.MinWidth,Math.Floor(available*shares[index])));
            }
        };
        void Open(){if(grid.SelectedItem is DeskProduct row)_=OpenAdminDraftLiveAsync(row.Draft.Id);}
        AutomationProperties.SetName(grid,"منتجات الكتالوج");
        var open=DeskButton("فتح ملف المنتج",Open,true,"eye");
        var selected=Caption("",14,Ink,true);
        selected.TextWrapping=TextWrapping.Wrap;
        selected.Margin=new Thickness(0,8,0,8);
        AutomationProperties.SetName(selected,"موجز المنتج المحدد");
        var review=new DockPanel{Margin=new Thickness(0,8,0,0)};
        DockTo(review,open,Dock.Left);
        review.Children.Add(selected);
        void ShowSelection()
        {
            var row=grid.SelectedItem as DeskProduct;
            open.IsEnabled=row!=null;
            review.Visibility=row==null ? Visibility.Collapsed : Visibility.Visible;
            selected.Text=row==null ? "" : $"{row.Title}   ·   {row.Merchant}   ·   {row.Price} ر.ي   ·   {row.Status}";
        }
        grid.SelectionChanged+=(_,_)=>ShowSelection();
        grid.MouseDoubleClick+=(_,e)=>{if(ItemsControl.ContainerFromElement(grid,e.OriginalSource as DependencyObject) is DataGridRow)Open();};
        var query=DeskInput("بحث باسم الصنف أو التاجر",deskQueries.GetValueOrDefault("A08",""));
        var state=new ComboBox {ItemsSource=new[]{"كل الحالات","بانتظار المراجعة","معتمدة","مطلوب تعديل","مرفوضة","مسحوبة","مسودة"},
            SelectedIndex=deskFilters.GetValueOrDefault("A08"),MinWidth=144,Margin=new Thickness(8,0,8,0)};
        AutomationProperties.SetName(state,"حالة مراجعة المنتج");
        DockTo(controls,state,Dock.Left);controls.Children.Add(query);
        var summary=Caption("",13,Muted);summary.Margin=new Thickness(0,12,0,0);
        AutomationProperties.SetName(summary,"عدد نتائج القائمة");
        void Filter()
        {
            deskQueries["A08"]=query.Text;deskFilters["A08"]=state.SelectedIndex;
            var found=rows.Where(r=>(state.SelectedIndex==0||r.Status==state.SelectedItem?.ToString()) &&
                (r.Title+" "+r.Merchant).Contains(query.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToList();
            grid.ItemsSource=found;
            grid.SelectedItem=found.FirstOrDefault(x=>x.Draft.Id==liveSelectedAdminDraft?.Id);
            ShowSelection();
            deskCount=found.Count;
            summary.Text=found.Count==0?"لا توجد نتائج مطابقة":$"1–{found.Count} من {found.Count} سجلًا";
        }
        query.TextChanged+=(_,_)=>Filter();state.SelectionChanged+=(_,_)=>Filter();Filter();
        block.Children.Add(controls);block.Children.Add(grid);block.Children.Add(summary);block.Children.Add(review);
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
        if(draft.State=="pending_review")
            DockTo(strip,DeskButton("طلب تعديل",()=>ShowAdminWarrantyAndReviewDialog(draft,true)),Dock.Left);
        strip.Children.Add(Caption(draft.Title,19,Ink,true));
        body.Children.Add(strip);
        var split=new Grid();
        split.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(3,GridUnitType.Star)});
        split.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(2,GridUnitType.Star)});
        var info=new StackPanel();
        info.Children.Add(Caption("بيانات العرض",17,Ink,true));
        foreach(var (label,value) in new[]{("التاجر",draft.MerchantName??draft.MerchantId??"—"),("الفرع",reviewBranch?.Id==draft.BranchId ? reviewBranch.Label : $"فرع رقم {draft.BranchId}"),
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