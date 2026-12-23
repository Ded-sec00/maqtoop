using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    JsonObject? merchantOps;
    JsonObject[] OpsList(string field) => merchantOps?["branchId"]?.ToString()==liveSelectedBranch?.Id &&
        merchantOps?[field] is JsonArray rows ? rows.OfType<JsonObject>().ToArray() : [];
    IEnumerable<JsonObject> Records(string type)=>OpsList("records").Where(x=>Cell(x,"action")==type);
    JsonObject? OpenShift=>OpsList("shifts").FirstOrDefault(x=>x["closed"]==null);
    JsonObject? Funds=>merchantOps?["branchId"]?.ToString()==liveSelectedBranch?.Id ? merchantOps?["funds"] as JsonObject:null;
    static string DecimalText(decimal n)=>n.ToString("0.############################",CultureInfo.InvariantCulture);
    static string DayText(DateTime day)=>day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);

    void LoadBranchRecords()
    {
        if(trade.Branch!=liveSelectedBranch?.Id)trade=new(){Branch=liveSelectedBranch?.Id};
        trade.Customers.Clear();trade.Suppliers.Clear();trade.SupplierInfo.Clear();trade.CustomerNotes.Clear();
        trade.Claims.Clear();trade.Offers.Clear();
        foreach(var r in OpsList("records"))
        {
            string Field(string name)=>Cell(r,name);
            string n=Field("name"),phone=Field("phone");
            if(phone=="")phone="—";
            switch(Field("action"))
            {
                case "customer": trade.Customers.Add((n,phone));trade.CustomerNotes[n]=Field("note");break;
                case "supplier": trade.Suppliers.Add((n,phone));trade.SupplierInfo[n]=(Field("contact"),Field("city"),Field("address"),Field("terms"),Field("note"));break;
                case "claim": trade.Claims.Add((Field("invoice"),Field("product"),SerialLabel(Field("serial")),Field("issue"),Field("route"),DateTime.Parse(Field("date"),CultureInfo.InvariantCulture)));break;
                case "offer": trade.Offers.Add((n,Field("product"),TradeAmount(Field("price")),DateTime.Parse(Field("start"),CultureInfo.InvariantCulture),
                    DateTime.Parse(Field("end"),CultureInfo.InvariantCulture),Field("channel"),Field("sponsor")));break;
            }
        }
        if(trade.ShiftId!=OpenShift?["id"]?.ToString())
        {
            trade.Counted.Clear();
            trade.CountInputs.Clear();
            trade.ShiftNote="";
        }
        trade.ShiftId=OpenShift?["id"]?.ToString();
    }

    void ReviewRecord(JsonObject data,string label,string summary,FrameworkElement? previous=null)
    {
        if(merchantOps==null){ShowLiveMessage("تعذّر الحفظ","حدّث بيانات الفرع أولًا.");return;}
        var child=previous==null?null:Window.GetWindow(previous);
        if(child==this)child=null;
        ConfirmStock(data,label,summary,operations:true,owner:child,onSuccess:()=>{
            if(Cell(data,"action")=="exchange" && Cell(data,"invoice")==trade.InvoiceId)
            {
                trade.ReturnReason=trade.ReturnRoute=trade.ReturnCondition=0;
                trade.ReturnSerial=trade.Issue="";
                trade.ReturnUnits="1";
            }
            if(child is {IsVisible:true})child.Close();
        });
    }

    FrameworkElement FundsPage()
    {
        var funds=Funds;
        if(funds==null)return TradeCard("تعذّر تحميل أرصدة الفرع",TradeRefresh("إعادة المحاولة"));
        string Balance(string key)=>Money(TradeAmount(Cell(funds,key)));
        var amount=TradeInput("المبلغ المطلوب");
        var person=TradeInput("مرجع المستفيد");
        var error=TradeText("",11,true,Wine);
        var history=TradeStack();
        foreach(var row in Records("withdraw"))
        {
            bool pending=Cell(row,"state")=="pending";
            history.Children.Add(TradeColumns(TradeRow(false,RegisterTime(row),Cell(row,"beneficiary"),Money(TradeAmount(Cell(row,"amount"))),
                pending?"قيد المراجعة":"ملغى"),pending?TradeButton("إلغاء الطلب",()=>ReviewRecord(new(){["action"]="cancel-withdraw",["request"]=Cell(row,"id")},
                    "إلغاء طلب السحب","تحرير المبلغ المحجوز للطلب "+Cell(row,"id"))):new Border(),3));
        }
        if(history.Children.Count==0) history.Children.Add(TradeText("لا توجد طلبات سحب"));
        return TradeStack(Equal(AmountPanel("المتاح للطلب",Balance("available"),true),AmountPanel("المعلق",Balance("pending")),
            AmountPanel("المحجوز للطلبات",Balance("reserved")),AmountPanel("المستحق المثبت",Balance("credited"))),
            TradeColumns(TradeCard("طلب سحب",TradeText("المبلغ الإجمالي شاملاً الرسوم (ر.ي)"),amount,
                TradeText("مرجع المستفيد دون بيانات بنكية أو أرقام سرية"),person,error,
                TradeButton("مراجعة الطلب",()=>{
                    if(!TryParsePositiveAmount(amount.Text,out var text)||TradeAmount(text)>TradeAmount(Cell(funds,"available")) || person.Text.Trim().Length<2)
                    {error.Text="راجع المستفيد والمبلغ المتاح";return;}
                    ReviewRecord(new(){["action"]="withdraw",["amount"]=text,["beneficiary"]=person.Text.Trim()},
                        "طلب سحب",person.Text.Trim()+" · "+Money(TradeAmount(text))+"\nسيُحجز المبلغ للمراجعة دون صرف خارجي.");
                },true)),TradeCard("مصدر الرصيد",TradeText("مستحقات الطلبات المدفوعة مسبقًا داخل صنعاء بعد تأكيد الاستلام ومطابقة قيد الاستحقاق. لا تدخل مبيعات الكاشير في هذا الصندوق."),
                TradeText("يُحجز الطلب حتى المراجعة أو الإلغاء. التنفيذ البنكي وتحديد الرسوم غير مفعّلين."),TradeLink("الحسابات والسندات","M24"),TradeRefresh()),1),
            TradeCard("طلبات الفرع",history));
    }
}
