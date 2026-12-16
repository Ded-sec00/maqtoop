using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    FrameworkElement ReviewPurchase(int s)
    {
        bool complete=s>=3;
        if(s==3) Overlay("مراجعة ترحيل فاتورة الشراء",365,false,Pairs("المورد|مورد صنعاء","الفاتورة|INV-B2-1","المخزن|الرئيسي","الأرقام|10 من 10"),
            Equal(Ribbon("زيادة المخزون\n10 قطع"),Ribbon("زيادة الالتزام\n2,050,000 ر.ي","warn")),TradeActions(Go("تأكيد الترحيل",4,true),Go("رجوع")));
        return TradeStack(ReviewHeading(s==4?"فاتورة الشراء PU-015":"فاتورة شراء جديدة","",s==4?Go("عرض الدفعة",1,false,53):Go("حفظ مسودة"),
            s==4?Go("طباعة",0,true):Go("مراجعة الفاتورة",s==2?0:2,true,54)),
            s==4?Ribbon("رُحّلت فاتورة الشراء PU-015"):new Border(),
            MerchantWorkspaceCard(TradeStack(Equal(FieldBox("المورد","مورد صنعاء",true),FieldBox("رقم فاتورة المورد","INV-B2-1"),FieldBox("التاريخ","14 ديسمبر 2026")),
                s==2?TradeActions(Ribbon("رقم الفاتورة مستخدم لدى هذا المورد","error"),Go("السجل السابق",4)):new Border(),
                Equal(FieldBox("الفرع","حدة",true),FieldBox("المخزن","الرئيسي",true),FieldBox("العملة","ر.ي",true)))),
            TradeColumns(TradeCard("بنود الفاتورة",s==4?new Border():TradeColumns(TradeInput("مسح باركود أو بحث","مسح باركود أو بحث"),Go("＋ إضافة بند",5)),
                Sheet("الصنف|الدفعة|الكمية|تكلفة الوحدة|الإجمالي|الأرقام التسلسلية","هاتف S24 Ultra|B-02|10|205,000|2,050,000|"+(complete?"10 من 10":"8 من 10")),
                complete?Ribbon("اكتمل تسجيل الأرقام"):Ribbon("يلزم تسجيل رقمين إضافيين قبل ترحيل الفاتورة","warn"),
                s==4?Go("إنشاء مرتجع",1,true,52):TradeActions(Go("استكمال الأرقام",2,false,54),Go("إزالة البند",5))),
                TradeCard("ملخص الفاتورة",Pairs("قبل الخصم|2,050,000 ر.ي","الخصم|0 ر.ي"),TradeText("المجموع   2,050,000 ر.ي",13,true),
                    FieldBox("نوع السداد","آجل",true),TradeText("مرفق فاتورة المورد    ·   INV-B2-1.pdf"),FieldBox("ملاحظة",""))));
    }

    FrameworkElement ReviewSupplierReturn(int s)
    {
        if(s==3) Overlay("تأكيد مرتجع إلى المورد",345,false,Pairs("فاتورة الشراء|PU-015","المورد|مورد صنعاء","القطعة|••••4823","السبب|عيب مصنعي"),
            Equal(Ribbon("نقص المخزون\nقطعة واحدة","warn"),Ribbon("تخفيض الالتزام\n205,000 ر.ي")),TradeActions(Go("اعتماد المرتجع",4,true),Go("رجوع")));
        var serial=TradePicker("اختيار القطعة","••••4823   ·   متاحة","••••4821   ·   محجوزة");
        serial.SelectedIndex=s==2?1:0;
        serial.SelectionChanged+=(_,_)=>ShowTradeScenario(52,serial.SelectedIndex+1);
        return TradeStack(ReviewHeading(s==4?"مرتجع المشتريات PR-015":"مرتجع إلى المورد",""),
            s==4?Ribbon("تم تسجيل PR-015"):new Border(),
            MerchantWorkspaceCard(TradeText("فاتورة الشراء   PU-015      ·      مورد صنعاء      ·      فرع حدة      ·      المخزن الرئيسي      ·      B-02      ·      15 ديسمبر 2026")),
            TradeColumns(TradeStack(TradeCard("اختيار الصنف والقطعة",Sheet("الصنف|المشترى|المتاح للإرجاع|الكمية المرتجعة|تكلفة الوحدة|قيمة المرتجع","هاتف S24 Ultra|10|8|1|205,000|205,000"),
                TradeText("الرقم التسلسلي"),serial,s==2?Ribbon("هذه القطعة مخصصة لطلب","error"):Ribbon("قطعة واحدة محددة")),
                TradeCard("تفاصيل الإرجاع",Equal(FieldBox("السبب","عيب مصنعي",true),FieldBox("مرجع المورد","SRN-2026-015")),FieldBox("الملاحظة","خدش في الشاشة"),TradeText("مرفق   ·   صورة العيب"))),
                TradeCard("ملخص الإرجاع",Pairs("المورد|مورد صنعاء","المرجع|PU-015","الدفعة|B-02","الكمية|1"),TradeText("قيمة المرتجع",10),TradeText("205,000 ر.ي",17,true),
                    s==4?Go("عرض حركة المخزون",1,true,53):Go("مراجعة الإرجاع",s==2?0:3,true),s==4?Go("كشف المورد",1,false,50):Go("إلغاء",4,false,51))));
    }

    FrameworkElement ReviewMovements(int s)
    {
        if(s==2) Overlay("تفاصيل الحجز",275,true,Pairs("المرجع|MQ-2041-01","الكمية|1","الدفعة|B-02","حالة الحجز|تم التسليم","الفرع|حدة","المخزن|الرئيسي"),
            HistoryLines("09:15  حجز القطعة","09:47  التسليم للمندوب"),Go("عرض الطلب",6,true,43));
        var table=Sheet("الوقت|المستند|نوع الحركة|الوارد|الصادر|الرصيد الفعلي|المحجوز|المتاح",
            "14/12 11:00|PU-015|شراء|10|—|10|0|10","*15/12 09:15|MQ-2041-01|حجز|—|—|10|1|9",
            "15/12 10:30|POS-1084|بيع نقدي|—|1|9|1|8","15/12 10:45|MQ-2041-01|تسليم|—|1|8|0|8");
        table.Children[2].MouseLeftButtonUp+=(_,_)=>ShowTradeScenario(53,2);
        return TradeStack(ReviewHeading("حركة هاتف S24 Ultra","SKU-024    ·    فرع حدة    ·    المخزن الرئيسي"),
            Equal(AmountPanel("الرصيد الفعلي","8"),AmountPanel("المحجوز","0"),AmountPanel("المتاح","8",true)),
            Filters("بحث بالمرجع","14–15 ديسمبر 2026","نوع الحركة · الكل",s==3?"الدفعة · B-02":"الدفعة · الكل","المخزن الرئيسي"),
            s==3?TradeActions(TradePicker("الدفعات","✓ B-02","كل الدفعات"),Go("إزالة الفلتر")):new Border(),
            TradeColumns(TradeCard("رصيد أول المدة    0",table,Go("فلتر الدفعة",3)),
                TradeCard("تفاصيل الحجز",Pairs("المستند|MQ-2041-01","الكمية|1","الدفعة|B-02","القطعة|••••7316"),Go("تفاصيل الحجز",2),Go("عرض المستند",6,true,43))));
    }

    FrameworkElement ReviewSerials(int s)
    {
        if(s>1)
        {
            int count=s==4?10:8;
            var rows=TradeStack();
            for(int i=1;i<=count+(s==3?1:0);i++)
            {
                var duplicate=i>count;
                var entry=TradeRow(false,i.ToString(),"••••"+(duplicate?4821:4820+i),duplicate?"رقم مكرر":"صالح","×");
                if(duplicate) entry.Background=ColorBrush("#FFE9EB");
                rows.Children.Add(entry);
            }
            var input=TradeInput("مسح أو إدخال يدوي");
            input.FlowDirection=FlowDirection.LeftToRight;
            input.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter) ShowTradeScenario(54,input.Text.EndsWith("4821")?3:4);};
            Overlay("تسجيل أرقام B-02",393,false,TradeText(PhoneModel+"   ·   "+count+" من 10",11,true),TradeText("مسح أو إدخال يدوي"),input,
                s==3?Ribbon("رقم مكرر · لم يتغير العدّاد","error"):s==4?Ribbon("اكتمل تسجيل 10 من 10"):new Border(),
                new ScrollViewer {Content=rows,MaxHeight=310,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},
                TradeActions(s==4?Go("اعتماد الأرقام",3,true,51):Go("إكمال الإدخال",4,true),Go("إلغاء")));
        }
        return TradeStack(ReviewHeading("تتبّع القطع","",Go("تسجيل أرقام",2,true)),
            Filters("بحث بالرقم أو مسح الباركود","هاتف S24 Ultra","الدفعة B-02","الحالة · الكل","مسح الفلاتر"),
            TradeColumns(TradeCard("قائمة القطع",Sheet("القطعة|النوع|الرقم المحجوب|الدفعة|الموقع|الحالة|الضمان",
                "*U-001|IMEI|••••4821|B-02|العميل|مباعة|ساري","U-002|IMEI|••••4822|B-02|الرئيسي|متاحة|لم يبدأ","U-003|IMEI|••••4823|B-02|الفحص|قيد الفحص|معلّق")),
                TradeCard("تفاصيل القطعة",Ribbon("مباعة","info"),Pairs("الصنف|هاتف S24 Ultra","الدفعة|B-02","تاريخ الشراء|14 ديسمبر","فاتورة البيع|POS-1084"),
                    HistoryLines("استلام الدفعة PU-015","بيع القطعة POS-1084","بدء الضمان"),Go("عرض الفاتورة",1,false,45),Go("بطاقة الضمان",1,false,55))));
    }

    FrameworkElement ReviewWarranty(int s)
    {
        if(s==2) Overlay("تسجيل مطالبة",380,false,FieldBox("اختيار القطعة","هاتف S24 Ultra   ·   ••••4821",true),
            FieldBox("وصف العيب","توقف منفذ الشحن عن العمل"),FieldBox("تاريخ اكتشاف العيب","12 ديسمبر 2027"),
            TradeActions(DashboardIcon("i-camera",Muted,25),TradeText("صور الإثبات   ·   منفذ الشحن")),TradeActions(Go("إرسال المطالبة",3,true),Go("إلغاء")));
        return TradeStack(ReviewHeading("الضمانات والمطالبات","",Go("تسجيل مطالبة",2,true)),
            TradeActions(Go("بطاقات الضمان"),Go("المطالبات",3)),Filters("بحث بالفاتورة أو القطعة","الحالة · الكل","مسح الفلاتر"),
            TradeColumns(TradeCard(s>=3?"المطالبات":"بطاقات الضمان",Sheet("البطاقة|الصنف|القطعة|بداية الضمان|النهاية|الحالة",
                "*WR-1084|هاتف S24 Ultra|••••4821|15 ديسمبر 2026|15 ديسمبر 2027|"+(s>=3?"منتهية":"سارية")),
                s==3?Ribbon("البطاقة منتهية   ·   المطالبة قيد الفحص","warn"):s==4?Ribbon("استبدال معتمد    ·    القرار DEC-018"):new Border()),
                TradeCard("تفاصيل بطاقة الضمان",TradeText("ضمان المورد · 12 شهرًا",12,true),Pairs("البداية|تسليم القطعة","التغطية|عيوب التصنيع","الاستثناءات|سوء الاستخدام"),
                    Go("فاتورة البيع POS-1084",1,false,45),s>=3?HistoryLines("12 ديسمبر 2027   تسجيل CLM-018","13 ديسمبر   قيد الفحص",
                        s==4?"16 ديسمبر   استبدال ••••4821 بقطعة ••••4932":""):new Border(),s==3?Go("عرض القرار",4):new Border())));
    }
}
