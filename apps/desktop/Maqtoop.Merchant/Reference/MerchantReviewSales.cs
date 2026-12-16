using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    const string PhoneModel="هاتف S24 Ultra";
    StackPanel HistoryLines(params string[] entries)
    {
        var root=TradeStack();
        foreach(var entry in entries.Where(e=>e!=""))
        {
            var item=TradeText("●    "+entry,10,false,Muted);
            item.Margin=new Thickness(0,1,0,1);
            root.Children.Add(item);
        }
        return root;
    }

    FrameworkElement ReviewOrder(int s)
    {
        bool ready=s is 4 or 5 or 6 or 7 or 9 or 10;
        bool province=s==10;
        var action=s switch {1=>Go("بدء التجهيز",2,true),2 or 3 or 8=>Go("إدخال IMEI",3,true),
            9=>Go("التحقق من الحالة",5,true),5=>Go("عرض تعليمات التسليم",6,true),
            6 or 7 or 10=>Go("إثبات الاستلام",6),_=>Go("جاهز للاستلام",4,true)};
        string status=s switch {1=>"جديد",5=>"جاهز للاستلام",6=>"مع المندوب",7 or 10=>"مكتمل",_=>"قيد التجهيز"};
        string delivery=s switch {5=>"بانتظار المندوب",6=>"مع المندوب",7=>"استلمه العميل",10=>"قيد الشحن",_=>"بانتظار التجهيز"};
        var tasks=TradeStack();
        int index=0;
        foreach(var label in new[]{"مطابقة الصنف",ready?"تسجيل IMEI   ••••7316":"تسجيل IMEI","تغليف الطرد"})
            tasks.Children.Add(new CheckBox { Content=label,FontSize=10,IsChecked=ready || (s!=1 && index++==0),IsEnabled=s is 2 or 8,Margin=new Thickness(2,4,2,4) });
        if(s is 2 or 8) tasks.Children.Add(Go("جاهز للاستلام",0));
        if(s==3) Overlay("تسجيل رقم الجهاز",335,false,TradeText(PhoneModel),FieldBox("نوع المعرّف","IMEI",true),
            FieldBox("مسح أو إدخال","••••7316"),Ribbon("الرقم مسجّل لقطعة أخرى","error"),TradeActions(Go("حفظ الرقم",0,true),Go("إلغاء",2)));
        if(s==4) Overlay("تأكيد الجاهزية",345,false,Pairs("الحصة|MQ-2041-01","الفرع|حدة","عدد الطرود|1"),
            Ribbon("سيُبلّغ فريق التوصيل بجاهزية الحصة","info"),TradeActions(Go("تأكيد الجاهزية",5,true),Go("رجوع",2)));
        if(s==6) Overlay("إثبات الاستلام",280,true,Pairs("الطرد|PK-2041","المستلم|مندوب 17","الوقت|09:47","طريقة التحقق|مسح رمز الطرد"),Ribbon("تم التحقق"),Go("عرض التسليم",7,true));
        if(s==8) Overlay("مشكلة في التجهيز",375,false,FieldBox("السبب","تعذّر مطابقة الرقم التسلسلي",true),
            FieldBox("القطعة",PhoneModel),FieldBox("الوصف المطلوب",""),Go("إرفاق صورة",0),TradeActions(Go("إرسال البلاغ",2,true),Go("إلغاء",2)));
        return TradeStack(ReviewHeading("تفاصيل حصة الطلب",province?"MQ-2042-01   ·   إب":"طلب MQ-2041   ·   الحصة 01   ·   15 ديسمبر 2026، 09:15",
            Go("المزيد  ﹀",8),Go("عرض الفاتورة",1,false,45),action),
            s==9?Ribbon("تعذّر التحقق من نتيجة التأكيد","warn"):new Border(),
            Equal(DashboardCard("الدفع","مدفوع مسبقًا",null,"i-check","#E7FAF1",Green),
                DashboardCard("التجهيز",status,null,"i-box","#EBF4FF","#1760B1"),
                DashboardCard("التسليم",delivery,null,"i-clock","#FFF4D6","#946000"),
                DashboardCard("المستحق",s is 7 or 10?"متاح":"معلّق",null,"i-lock","#FFF4D6","#946000")),
            TradeColumns(TradeStack(TradeCard("منتجات الحصة    ·    قطعة واحدة",
                TradeActions(DashboardIcon("i-mobile",Muted,32),TradeText("   هاتف S24 Ultra    ·    256 GB    ·    رمادي           1   ×   229,000             229,000 ر.ي",11,true)),
                TradeActions(TradeText("ضمان المورد · 12 شهرًا"),Go("شروط الضمان",1,false,55))),
                TradeCard("تجهيز القطعة     "+(ready?"3 من 3":s==1?"0 من 3":"1 من 3"),tasks),
                TradeCard("سجل التنفيذ",HistoryLines("09:15 · استلام الطلب","09:16 · تأكيد الدفع",s!=1?"09:20 · بدأ أحمد التجهيز":"",
                    s is 5 or 6 or 7?"09:32 · جاهز للاستلام":"",s==7?"10:26 · تأكيد استلام العميل":"",s==7?"10:27 · إتاحة المستحق":""))),
                TradeStack(TradeCard("مسار التسليم",province?HistoryLines("التاجر","اعتمد مخزن مقطوب الاستلام","المندوب","شركة الشحن","العميل · قيد الشحن"):
                    Pairs("داخل صنعاء · حدة","الاستلام من الفرع بواسطة مندوب مقطوب",s>=6?"المندوب|مندوب 17":"المندوب|لم يُعيّن بعد",s==5?"رمز الاستلام|••••":"")),
                    TradeCard("ملخص المستحق",Pairs("قيمة الحصة|229,000 ر.ي","العمولة|11,450 ر.ي"),new Separator(),TradeText("صافي المستحق",10),TradeText("217,550 ر.ي",16,true),
                        TradeText(province?"اعتماد المخزن يحرر مستحق الطلب المدفوع مسبقًا خارج صنعاء":"يتاح المستحق عند تأكيد استلام العميل",10,false,Muted)))));
    }

    void ExportReview(string title,string scope,int back)
    {
        Overlay(title,350,false,TradeText(scope),Equal(new RadioButton{Content="PDF",IsChecked=true},new RadioButton{Content="Excel"}),
            TradeActions(Go("تصدير",back,true),Go("إلغاء",back)));
    }

    FrameworkElement ReviewInvoices(int s)
    {
        if(s==3) ExportReview("تصدير الكشف","فرع حدة   ·   15 ديسمبر 2026   ·   3 سجلات",1);
        var search=TradeInput("رقم الفاتورة أو الباركود",s==2?"POS-1084":"");
        search.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter) ShowTradeScenario(44,search.Text==""?1:search.Text=="POS-1084"?2:4);};
        string[] lines=["*POS-1084|15/12 10:30|أحمد|2|232,500|مكتملة|عرض","POS-1083|15/12 10:15|سارة|1|13,000|مكتملة|عرض","POS-1082|15/12 09:50|أحمد|1|3,500|مكتملة|عرض"];
        var table=Sheet("الفاتورة|التاريخ والوقت|الكاشير|القطع|المبلغ|الحالة|الإجراء",s==2?lines[..1]:lines);
        table.Children[1].MouseLeftButtonUp+=(_,_)=>ShowTradeScenario(45,1);
        return TradeStack(ReviewHeading("فواتير البيع الحضوري","",Go("تصدير الكشف",3),Go("بيع جديد",0,true)),
            MerchantWorkspaceCard(Equal(search,TradePicker("الفرع","حدة"),TradePicker("الكاشير","الكاشير · الكل","أحمد","سارة"),
                TradePicker("الفترة","اليوم · 15 ديسمبر 2026"),TradePicker("الحالة","الحالة · الكل","مكتملة"),Go("مسح الفلاتر"))),
            MerchantWorkspaceCard(TradeText(s==2?"فاتورة واحدة     ·     الإجمالي 232,500 ر.ي":"عدد الفواتير  3     ·     الإجمالي 249,000 ر.ي",12,true)),
            TradeColumns(MerchantWorkspaceCard(TradeStack(table,TradeText(s==2?"1 من 1":"1–3 من 3"))),
                TradeCard("ملخص الفاتورة",Ribbon("POS-1084    ·    مكتملة"),Pairs("الفرع|حدة","الكاشير|أحمد","عدد القطع|2","طريقة الدفع|نقدي"),
                    TradeText("232,500 ر.ي",16,true),Go("فتح الفاتورة",1,true,45))));
    }

    FrameworkElement ReviewInvoice(int s)
    {
        StackPanel Items()=>Sheet("الصنف|الكمية|سعر الوحدة|الخصم|الإجمالي","هاتف S24 Ultra|1|229,000|0|229,000","كابل شحن|1|3,500|0|3,500");
        StackPanel Payment()=>Pairs("الإجمالي|232,500 ر.ي","المستلم|235,000 ر.ي","الباقي للعميل|2,500 ر.ي");
        if(s>1)
        {
            bool a4=s==3;
            var paper=TradeStack(TradeText("مقطوب   ·   فرع حدة",13,true,Wine),TradeText("POS-1084    ·    15/12 10:30   ·   أحمد",10),
                a4?Items():TradeStack(TradeText(PhoneModel),TradeText("1 × 229,000    =    229,000"),TradeText("كابل شحن"),TradeText("1 × 3,500       =        3,500")),
                TradeText("ضمان المورد · 12 شهرًا"),TradeText("-------------------------------"),TradeText("طريقة الدفع · نقدي"),Payment(),
                TradeText(a4?"نسخة معاد طباعتها     ·     صفحة 1 من 1":"شكرًا لزيارتكم",9));
            var size=TradePicker("مقاس الورق","حراري 80 مم","A4");
            size.SelectedIndex=a4?1:0;
            size.SelectionChanged+=(_,_)=>ShowTradeScenario(45,size.SelectedIndex==1?3:2);
            Overlay("معاينة الطباعة",a4?685:555,false,TradeColumns(TradeStack(FieldBox("الطابعة",a4?"طابعة المكتب":"طابعة الإيصالات",true),
                s==4?Ribbon("الطابعة غير متصلة\nتحقق من الاتصال أو اختر طابعة أخرى","error"):new Border(),TradeText("مقاس الورق"),size,FieldBox("عدد النسخ","1"),
                s==4?Go("اختيار طابعة",3):new Border(),TradeActions(Go(s==4?"إعادة الطباعة":"طباعة",1,true),Go("إلغاء"))),
                new Border {Background=ColorBrush("#EEF0F3"),Padding=new Thickness(9),Child=new Border{Child=paper,Padding=new Thickness(9),
                    Background=Brushes.White,Width=a4?294:185,MinHeight=a4?409:369}},1));
        }
        return TradeStack(ReviewHeading("فاتورة POS-1084    ·    مكتملة","فرع حدة    ·    أحمد    ·    15 ديسمبر 2026، 10:30",Go("بدء مرتجع",1,false,46),Go("طباعة",2,true)),
            TradeColumns(TradeCard("بنود الفاتورة",Items(),TradeText("إجمالي البنود 2     ·     إجمالي القطع 2"),TradeActions(TradeText("ضمان المورد · 12 شهرًا"),Go("عرض الضمان",1,false,55))),
                TradeCard("ملخص الدفع",Pairs("العميل|مشتري نقدي","طريقة الدفع|نقدي"),new Separator(),TradeText("232,500 ر.ي",17,true),Payment())),
                Go("العودة إلى الفواتير",1,false,44));
    }

    FrameworkElement ReviewReturns(int s)
    {
        var head=ReviewHeading("مرتجعات المبيعات والاستبدال","POS-1084   ·   15 ديسمبر 2026   ·   فرع حدة   ·   مشتري نقدي   ·   232,500 ر.ي");
        if(s==5) return TradeStack(head,TradeCard("سُجّل طلب المعالجة RET-018",Ribbon("قيد المراجعة","warn"),
            TradeText("POS-1084   ·   هاتف S24 Ultra   ·   1   ·   الاستبدال بانتظار الاعتماد"),TradeActions(Go("متابعة الطلب",1,true,55),Go("العودة إلى الفاتورة",1,false,45))));
        var steps=Equal(Ribbon("١    تحديد البنود",s is 1 or 4?"error":"ok"),Ribbon("٢    فحص القطعة",s==2?"error":"info"),Ribbon("٣    مراجعة الإجراء",s==3?"error":"info"));
        if(s==2) Overlay("فحص القطعة",375,false,TradeText("هاتف S24 Ultra    ·    POS-1084",11,true),FieldBox("مسح أو إدخال IMEI","••••4821"),Ribbon("الرقم مطابق"),
            Pairs("حالة الجهاز|يحتاج إلى فحص فني","وجهة القطعة|مخزون الفحص"),TradeActions(DashboardIcon("i-image",Muted,22),TradeText("صورة منفذ الشحن"),Go("إضافة صورة",0)),
            TradeActions(Go("حفظ بيانات الفحص",3,true),Go("رجوع")));
        if(s==3) return TradeStack(head,steps,Equal(TradeCard("القطعة الأصلية",TradeText("هاتف S24 Ultra  ·  ••••4821"),TradeText("229,000 ر.ي"),Ribbon("الرقم مطابق")),
            TradeCard("البديل المقترح",TradeText("هاتف S24 Ultra · قطعة واحدة"),TradeText("يُحدّد رقم البديل بعد الاعتماد"))),
            TradeCard("مراجعة الإجراء",Ribbon("الفرق المالي   ·   بانتظار الاعتماد","warn"),Pairs("السبب|عيب في المنتج","المرفق|صورة منفذ الشحن","الوجهة|مخزون الفحص")),
            TradeActions(Go("إرسال للمراجعة",5,true),Go("رجوع للتعديل")));
        return TradeStack(head,steps,TradeColumns(TradeStack(TradeCard("بنود الفاتورة",
            Sheet("الصنف|المباع|السابق|المتاح|الكمية الحالية|القيمة","*☑ هاتف S24 Ultra|1|0|1|−   "+(s==4?"2":"1")+"   +|229,000","☐ كابل شحن|1|0|1|0|3,500"),
            s==4?Ribbon("الحد المتاح قطعة واحدة","error"):TradeText("قيمة البنود المحددة 229,000 ر.ي")),
            TradeCard("تفاصيل المعالجة",FieldBox("السبب","عيب في المنتج",true),FieldBox("الوصف","الجهاز لا يشحن عند توصيل الكابل"))),
            TradeCard("الإجراء المقترح",Ribbon("◉   طلب استبدال","info"),TradeText("○   إحالة لفحص الضمان"),TradeText("○   استرجاع المبلغ"),
                Ribbon("الاستبدال بانتظار الاعتماد","warn"),Go("متابعة",s==4?0:2,true),Go("إلغاء",1,false,45))));
    }
}
