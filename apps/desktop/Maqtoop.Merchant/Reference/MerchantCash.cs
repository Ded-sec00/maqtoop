using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    FrameworkElement ShiftPage()
    {
        var shift=OpenShift;
        var opening=TradeInput("رصيد الافتتاح",shift==null?"0":Cell(shift,"opening"));
        opening.IsReadOnly=shift!=null;
        var status=TradeText("",11,true,Wine);
        var logs=TradeStack(TradeRow(true,"بداية الوردية","المتوقع","المعدود","الفرق","التفسير"));
        foreach(var row in OpsList("shifts").Where(r=>r["closed"]!=null))
            logs.Children.Add(TradeRow(false,DateTimeOffset.Parse(Cell(row,"opened")).LocalDateTime.ToString("g"),
                Money(TradeAmount(Cell(row,"expected"))),Money(TradeAmount(Cell(row,"counted"))),
                Money(TradeAmount(Cell(row,"counted"))-TradeAmount(Cell(row,"expected"))),Cell(row,"note")));
        if(logs.Children.Count==1)logs.Children.Add(TradeText("لا توجد ورديات مغلقة لهذا الحساب في الفرع"));
        return TradeStack(TradeColumns(TradeCard("وردية الكاشير",TradeText(liveSelectedBranch!.Label,14,true),
            TradeText(shift==null?"لا توجد وردية مفتوحة":"بدأت "+DateTimeOffset.Parse(Cell(shift,"opened")).LocalDateTime.ToString("g")),
            TradeText("رصيد الافتتاح النقدي (ر.ي)"),opening,status,
            shift!=null?TradeLink("مطابقة الصندوق","M48",true):TradeButton("بدء وردية",()=>{
                string text=NormalizeDecimalInput(opening.Text);
                if(!System.Text.RegularExpressions.Regex.IsMatch(text,@"^[0-9]{1,13}([.][0-9]{1,8})?$"))
                {status.Text="راجع رصيد الافتتاح";return;}
                ReviewRecord(new(){["action"]="open",["amount"]=text},"فتح الوردية","الرصيد الافتتاحي "+Money(TradeAmount(text)));
            },true)),TradeCard("نقدية حسابك",TradeText("تُحتسب مبيعات هذا الكاشير المسجلة خلال الوردية فقط."),
                TradeRow(true,"الفواتير","المبيعات","المتوقع"),TradeRow(false,Cell(shift,"invoices"),Cell(shift,"sales"),Cell(shift,"expected")),
                TradeLink("كشف الفواتير","M44"),TradeRefresh()),1),TradeCard("سجل الإغلاق",logs));
    }

    FrameworkElement CountPage()
    {
        var shift=OpenShift;
        if(shift==null)return TradeCard("لا توجد وردية مفتوحة",TradeLink("بدء الوردية","M47",true));
        var expected=TradeAmount(Cell(shift,"expected"));
        var fields = new Dictionary<int,(TextBox Input,TextBlock Total)>();
        var rows = TradeStack(TradeRow(true,"الفئة (ر.ي)","عدد الأوراق","القيمة"));
        var actual = TradeText("",18,true);
        var difference = TradeText("",14,true);
        var status=TradeText("");
        var note = TradeInput("تفسير الفرق",trade.ShiftNote);
        note.TextChanged+=(_,_)=>{trade.ShiftNote=note.Text;status.Text="";};
        var valid = false;
        void Calculate()
        {
            status.Text="";
            decimal sum = 0;
            valid = true;
            foreach(var (value,pair) in fields)
            {
                trade.CountInputs[value]=pair.Input.Text;
                if (!int.TryParse(NormalizeDecimalInput(pair.Input.Text),out var count) || count is <0 or >999999999)
                { valid=false; pair.Total.Text="عدد غير صالح"; continue; }
                trade.Counted[value]=count;
                sum += (decimal)value*count;
                pair.Total.Text=Money((decimal)value*count);
            }
            actual.Text=valid ? Money(sum) : "راجع الأعداد";
            var delta=sum-expected;
            difference.Text=!valid ? "المطابقة غير متاحة" :
                delta==0 ? "مطابق" : (delta<0 ? "عجز   " : "زيادة   ")+Money(Math.Abs(delta));
            note.IsEnabled=valid && delta!=0;
        }
        foreach(var value in new[]{1000,500,250,200,100,50,20,10})
        {
            var input=TradeInput("عدد فئة "+value,trade.CountInputs.GetValueOrDefault(value,"0"));
            var total=TradeText("");
            fields[value]=(input,total);
            input.TextChanged+=(_,_)=>Calculate();
            var line=new UniformGrid { Rows=1 };
            line.Children.Add(TradeText(value.ToString(),12,true));
            line.Children.Add(input);
            line.Children.Add(total);
            rows.Children.Add(line);
        }
        Calculate();
        return TradeColumns(TradeCard("عدّ النقد بالفئات",rows),
            TradeCard("ملخص المطابقة",TradeText("المتوقع من الافتتاح ومبيعات ورديتك"),
                TradeText(Money(expected),16,true),
                TradeText("النقد المعدود"),actual,difference,TradeText("تفسير الفرق"),note,status,
                TradeButton("مراجعة الإغلاق",()=>{
                    Calculate();
                    if(!valid || (note.IsEnabled && string.IsNullOrWhiteSpace(note.Text)))
                    {status.Text="تحقق من البيانات واشرح أي فرق";return;}
                    var counts=new JsonObject();
                    foreach(var pair in fields)counts[pair.Key.ToString()]=trade.Counted[pair.Key];
                    ReviewRecord(new(){["action"]="close",["shift"]=Cell(shift,"id"),["expected"]=Cell(shift,"expected"),
                        ["counts"]=counts,["note"]=note.IsEnabled?note.Text.Trim():""},"إغلاق الوردية",
                        $"المتوقع {Money(expected)} · المعدود {actual.Text} · {difference.Text}  {(note.IsEnabled?note.Text:"")}");
                },true),TradeRefresh()));
    }
}
