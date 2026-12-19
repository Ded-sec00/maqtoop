using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    void ShowLocalInvoice(JsonObject invoice)
    {
        var stamp=liveGuard?.Capture();
        if(stamp==null || liveSelectedBranch==null) return;
        var branch=liveSelectedBranch;
        var size=TradePicker("مقاس الورق","حراري 80 مم","A4");
        var copies=TradeInput("عدد النسخ","1");
        var status=TradeText("اختر الطابعة ومقاس الورق المتوافق من نافذة النظام.",11,false,Muted);
        var preview=new Border { Background=ColorBrush("#EFF1F5"),Padding=new Thickness(14),Height=430 };
        var dialog=new Window {Owner=this,Title="معاينة الطباعة",Width=760,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            SizeToContent=SizeToContent.Height};
        Border Paper()
        {
            bool a4=size.SelectedIndex==1;
            var name=Cell(invoice,"title");
            var units=Cell(invoice,"quantity");
            var unitPrice=Cell(invoice,"unitAmount");
            var total=Money(SaleAmount(invoice));
            var cashier=Cell(invoice,"cashier");
            if(cashier=="") cashier=liveGuard?.Current?.LoginName ?? "—";
            var serial=Cell(invoice,"serial");
            var warranty=Cell(invoice,"warrantyTerms");
            if(warranty=="" && invoice["duration"]!=null)
            {
                var unit=Cell(invoice,"unit") switch { "year"=>"سنة", "day"=>"يوم", _=>"شهر" };
                warranty=$"ضمان {Cell(invoice,"duration")} {unit}";
            }
            var details=TradeStack(TradeText("مقطوب",19,true,Wine),TradeText(branch.Label,13,true),
                TradeText("فاتورة بيع نقدي",12,true),TradeText(Cell(invoice,"id"),11),
                TradeText(MovementTime(invoice)?.LocalDateTime.ToString("dd/MM/yyyy  HH:mm") ?? "—"),
                TradeText("الكاشير   ·   "+cashier,10),new Separator(),
                a4 ? TradeStack(TradeRow(true,"الصنف","الكمية","سعر الوحدة","الإجمالي"),
                    TradeRow(false,name,units,unitPrice,total)) :
                    TradeStack(TradeText(name,12,true),TradeText(units+" × "+unitPrice+" ر.ي"),TradeText("--------------------------------")),
                TradeText("الإجمالي   "+total,14,true),TradeText("طريقة الدفع   ·   نقدي"),
                serial!="" ? TradeText("الرقم التسلسلي   ·   "+serial,10) : new Border(),
                warranty!="" ? TradeText("الضمان   ·   "+warranty,10) : TradeText("تُقدّم خدمات الضمان عبر فروع مقطوب وفق شروط الصنف.",9,false,Muted),
                TradeText(a4?"صفحة 1 من 1":"شكرًا لزيارتكم",10));
            return new Border { Width=a4?600:80*96/25.4,MinHeight=a4?849:380,Padding=new Thickness(a4?32:14),
                Background=Brushes.White,Child=details,FlowDirection=FlowDirection.RightToLeft };
        }
        void Refresh()=>preview.Child=new Viewbox{Child=Paper(),Stretch=Stretch.Uniform};
        size.SelectionChanged+=(_,_)=>Refresh();
        Refresh();
        void Print()
        {
            if(!short.TryParse(NormalizeDecimalInput(copies.Text),out var count) || count is <1 or >99)
            {status.Text="أدخل عدد نسخ بين 1 و99";return;}
            if(liveGuard?.IsCurrent(stamp)!=true || liveSelectedBranch?.Id!=branch.Id) return;
            try
            {
                var printer=new PrintDialog();
                var ticket=printer.PrintTicket;
                if(ticket!=null)
                {
                    ticket.CopyCount=count;
                    ticket.PageOrientation=System.Printing.PageOrientation.Portrait;
                    ticket.PageMediaSize=size.SelectedIndex==1?
                        new System.Printing.PageMediaSize(System.Printing.PageMediaSizeName.ISOA4):
                        new System.Printing.PageMediaSize(80*96/25.4,150*96/25.4);
                    printer.PrintTicket=ticket;
                }
                if(printer.ShowDialog()!=true || !liveGuard.IsCurrent(stamp) || liveSelectedBranch?.Id!=branch.Id) return;
                var page=new Viewbox {Child=Paper(),Stretch=Stretch.Uniform,VerticalAlignment=VerticalAlignment.Top};
                var available=new Size(printer.PrintableAreaWidth,printer.PrintableAreaHeight);
                page.Measure(available);
                page.Arrange(new Rect(available));
                page.UpdateLayout();
                printer.PrintVisual(page,"فاتورة مقطوب");
                status.Text="أُرسلت الفاتورة إلى قائمة الطباعة";
            }
            catch(Exception ex) when(ex is System.Printing.PrintSystemException or InvalidOperationException or ArgumentException or System.IO.IOException or System.ComponentModel.Win32Exception)
            {
                status.Text="تعذّرت الطباعة. تحقق من الاتصال أو اختر طابعة أخرى.";
                status.Foreground=ColorBrush(Wine);
            }
        }
        var options=TradeStack(TradeText("الطابعة",12,true),TradeText("اختيار الطابعة من Windows"),TradeText("مقاس الورق"),size,
            TradeText("عدد النسخ"),copies,status,TradeActions(TradeButton("طباعة الفاتورة",Print,true),TradeButton("إلغاء",dialog.Close)));
        var body=TradeColumns(options,preview,1);
        body.Margin=new Thickness(16);
        dialog.Content=body;
        ShowReferenceDialog(dialog,dimOwner:true);
    }
}
