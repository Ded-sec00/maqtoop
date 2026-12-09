using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    readonly Dictionary<SaleItem,int> suspendedSale = new();
    decimal trialWithdrawals;
    int localSequence;
    string MerchantId(string prefix) => $"{prefix}-LOCAL-{++localSequence:0000}";

    SaleItem SaleRow(ReferenceRow row) => new(row.Cells[0],row.Cells[1],
        (int)NumericDisplayValue(row.Cells[2]),NumericDisplayValue(row.Cells[3]));

    void InitializeCart()
    {
        if(cartInitialized || current!="M17")return;
        cartInitialized=true;
        cart[SaleRow(activeTables.First().All.First())]=1;
    }

    void AddSaleItem(ReferenceRow row)
    {
        var item=SaleRow(row);
        if(!TryAddItem(item))
        {MerchantNotice("الكمية المتاحة","الكمية المطلوبة تتجاوز رصيد هذه الدفعة في التجربة.");return;}
        Navigate("M17",false);
    }

    bool TryAddItem(SaleItem item)
    {
        var quantity=cart.GetValueOrDefault(item);
        if(quantity >= item.Available-sold.GetValueOrDefault(item))return false;
        cart[item]=quantity+1;
        return true;
    }

    void ChangeSaleQuantity(int delta)
    {
        if(cart.Count==0)return;
        var item=cart.Last().Key;
        if(delta>0)
        {
            if(!TryAddItem(item))MerchantNotice("الكمية المتاحة","بلغت الحد المتاح لهذه الدفعة.");
        }
        else if(cart[item]==1)cart.Remove(item);
        else cart[item]--;
        Navigate("M17",false);
    }

    decimal SaleTotal() => cart.Sum(line=>line.Key.Price*line.Value);
    string SaleSummary() => string.Join("\n",cart.Select(x=>$"{x.Key.Name} · {x.Key.Batch} · {x.Value} × {Amount(x.Key.Price)}"));

    string MerchantDisplayText(JsonElement node,string text)
    {
        if(current=="M21" && importedFileName!=null)
        {
            var rows=activeTables.First().All;
            if(text=="products-nov.xlsx")return importedFileName;
            if(text=="٤٢ صنفًا")return rows.Count(r=>r.Cells[4]=="جاهز")+" صنفًا";
            if(text=="٣ أصناف")return "٠ أصناف";
            if(text=="٢ صف")return rows.Count(r=>r.Cells[4]!="جاهز")+" صف";
            if(text=="٣ صفوف من المعاينة")return rows.Count+" صفوف من المعاينة";
        }
        if(current=="M39" && text=="١٤٢٬٧٥٠" && trialWithdrawals>0)return ArabicQuantity(142750-trialWithdrawals);
        if(current!="M17")return text;
        InitializeCart();
        var y=NumberFromBox(node,1);var x=NumberFromBox(node,0);
        if(x>=390)return text;
        if(y>=199 && y<208)return cart.Count==0?"الفاتورة فارغة":cart.Last().Key.Name;
        if(y>=216 && y<231)return cart.Count==0?"":$"{cart.Last().Key.Batch} · {cart.Count} صنف";
        if(y>=208 && y<216 && x<100)return cart.Count==0?"٠":ArabicQuantity(cart.Last().Value);
        if(y>=244 && y<288 && x<100)return $"{ArabicQuantity(SaleTotal())} ر.ي";
        if(text=="تعليق الفاتورة" && cart.Count==0 && suspendedSale.Count>0)return "استئناف الفاتورة";
        return text;
    }

    void FinishMerchantSale()
    {
        if(cart.Count==0){MerchantNotice("الفاتورة","أضف صنفًا إلى الفاتورة أولًا.");return;}
        if(!ConfirmMerchant("إتمام البيع النقدي",SaleSummary()+"\nالإجمالي "+Amount(SaleTotal())+" ر.ي"))return;
        CommitMerchantSale();
    }

    void CommitMerchantSale()
    {
        var total=SaleTotal();
        foreach(var line in cart)sold[line.Key]=sold.GetValueOrDefault(line.Key)+line.Value;
        cart.Clear();
        InsertMerchantRow("M24","الآن",MerchantId("PS"),"بيع نقدي محلي","ريال يمني",Amount(total),"—");
    }

    void SuspendSale()
    {
        if(cart.Count==0)
        {
            if(suspendedSale.Any(line=>line.Value>line.Key.Available-sold.GetValueOrDefault(line.Key)))
            {MerchantNotice("فاتورة معلّقة","تغيرت الكمية المتاحة للفاتورة المعلّقة.");return;}
            foreach(var line in suspendedSale)cart[line.Key]=line.Value;
            suspendedSale.Clear();
        }
        else if(suspendedSale.Count==0)
        {
            foreach(var line in cart)suspendedSale[line.Key]=line.Value;
            cart.Clear();
        }
        else {MerchantNotice("فاتورة معلّقة","أنهِ الفاتورة الحالية قبل استئناف الفاتورة المعلّقة.");return;}
        Navigate("M17",false);
    }

    void SaveMerchantProduct(bool review)
    {
        var fields=MerchantValues();
        var name=fields.GetValueOrDefault("الاسم","").Trim();var price=NumericDisplayValue(fields.GetValueOrDefault("سعر التاجر",""));
        if(name=="" || price<=0)
        {MerchantNotice("المنتج","أدخل اسم المنتج وسعرًا موجبًا.");return;}
        var status=review?"قيد المراجعة محليًا":"مسودة محلية";
        if(ConfirmMerchant(status,$"{name}\nالسعر {Amount(price)} · {fields.GetValueOrDefault("عملة البيع")}"))
            CommitMerchantProduct(name,price,fields.GetValueOrDefault("عملة البيع","ريال يمني"),status);
    }

    void CommitMerchantProduct(string name,decimal price,string currency,string status)
    {
        var value=$"{Amount(price)} {currency}";
        if(editingProduct is { } row)
        {
            row.Cells[0]=name;row.Cells[2]=value;row.Cells[3]="—";row.Cells[5]=status;
            row.Looks.Clear();
            editingProduct=null;Navigate("M20");return;
        }
        InsertMerchantRow("M20",name,MerchantId("SKU"),value,"—","٠",status);
    }

    void SaveMerchantBatch()
    {
        var f=MerchantValues();
        var item=f.GetValueOrDefault("الصنف","").Trim();
        var branch=f.GetValueOrDefault("الفرع والمخزن","").Trim();
        var batch=f.GetValueOrDefault("رقم الدفعة","").Trim();
        var units=NumericDisplayValue(f.GetValueOrDefault("عدد الوحدات",""));
        var cost=NumericDisplayValue(f.GetValueOrDefault("تكلفة الوحدة",""));
        if(item==""||branch==""||batch==""||units<=0||decimal.Truncate(units)!=units||cost<=0)
        {MerchantNotice("بيانات الدفعة","أدخل الصنف والمخزن والدفعة وعدد وحدات صحيحًا وتكلفة موجبة.");return;}
        var exists=ReferenceRows("M18").Any(r=>r.Cells[1].Contains(batch,StringComparison.OrdinalIgnoreCase));
        if(exists){MerchantNotice("بيانات الدفعة","رقم الدفعة مستخدم بالفعل في قائمة التجربة.");return;}
        if(ConfirmMerchant("حفظ الدفعة",$"{item} · {batch}\n{branch}\n{units} وحدة"))
            InsertMerchantRow("M18",item,branch+" · "+batch,Amount(cost),Amount(units),"٠","دفعة محلية");
    }

    IReadOnlyList<ReferenceRow> ReferenceRows(string page)
    {
        var previous=activeTables;
        var bounds=activeTableBounds.ToArray();
        BeginReferenceScreen(MerchantScreen(page));
        var rows=activeTables.First().All;
        activeTables=previous;
        activeTableBounds.Clear();activeTableBounds.AddRange(bounds);
        return rows;
    }

    void PreviewInventory(bool transfer)
    {
        var f=MerchantValues();
        var batch=f.GetValueOrDefault(transfer?"الدفعة":"دفعة التكلفة","");
        var count=NumericDisplayValue(f.GetValueOrDefault(transfer?"الكمية":"الكمية الفعلية",""));
        var raw=f.GetValueOrDefault(transfer?"الكمية":"الكمية الفعلية","");
        if(string.IsNullOrWhiteSpace(batch)||!raw.Any(char.IsDigit)||count<0||decimal.Truncate(count)!=count||transfer&&count==0)
        {MerchantNotice("الجرد والتحويل","تحقق من رقم الدفعة والكمية.");return;}
        var from=f.GetValueOrDefault("من مخزن","");var to=f.GetValueOrDefault("إلى مخزن","");
        if(transfer && (from==to || from=="" || to=="")){MerchantNotice("التحويل","اختر مخزن مصدر ومخزن وجهة مختلفين.");return;}
        var summary=transfer?$"دفعة {batch} · {count} وحدة\nمن {from} إلى {to}":$"دفعة {batch} · الكمية الفعلية {count}";
        if(ConfirmMerchant(transfer?"معاينة تحويل":"معاينة جرد",summary+"\nحفظ الطلب في سجل الجلسة للمراجعة"))
        {SaveTrial(current,transfer?"تحويل مقترح":"فرق جرد",f);MerchantNotice("سجل الجرد والتحويل","حُفظ طلب التجربة في سجل الجلسة.");}
    }

    void PreviewWithdrawal()
    {
        var f=MerchantValues();
        var value=NumericDisplayValue(f.GetValueOrDefault("المبلغ",""));
        const decimal fee=300;
        if(value<=0 || value+fee>142750-trialWithdrawals || string.IsNullOrWhiteSpace(f.GetValueOrDefault("رقم المستفيد")))
        {MerchantNotice("طلب السحب","تحقق من المستفيد والمبلغ والرصيد المحلي المتاح.");return;}
        if(!ConfirmMerchant("طلب سحب محلي",$"المبلغ {Amount(value)} ر.ي\nرسوم المثال {fee} ر.ي\nالإجمالي {Amount(value+fee)} ر.ي"))return;
        trialWithdrawals+=value+fee;
        InsertMerchantRow("M24","الآن",MerchantId("WD"),"طلب سحب محلي","ريال يمني","—",Amount(value+fee));
    }

    void PreviewSettings()
    {
        var values=MerchantValues();
        if(ConfirmMerchant("حفظ إعدادات المعاينة",string.Join("\n",values.Select(v=>v.Key+" · "+v.Value))))
        {SaveTrial("M33","إعدادات محلية",values);MerchantNotice("الإعدادات","حُفظت قيم العرض لهذه الجلسة.");}
    }

    bool importPreviewApplied;
    void PreviewImport()
    {
        if(importPreviewApplied){MerchantNotice("الاستيراد","تم اعتماد صفوف المثال في هذه الجلسة.");return;}
        var table=activeTables.First();
        var valid=table.All.Where(r=>r.Cells[4]=="جاهز").Select(r=>new {
            Row=r, Sku=importedSkus.ElementAtOrDefault(table.All.IndexOf(r))
        }).ToArray();
        if(valid.Length==0){MerchantNotice("الاستيراد","لا توجد صفوف صالحة في معاينة الجدول.");return;}
        if(!ConfirmMerchant("اعتماد صفوف المثال",$"إضافة {valid.Length} صف إلى مسودات المنتجات المحلية"))return;
        importPreviewApplied=true;
        foreach(var item in valid)InsertMerchantRow("M20",item.Row.Cells[1],item.Sku??MerchantId("SKU"),item.Row.Cells[2],"—",item.Row.Cells[3],"مسودة محلية");
    }

    readonly HashSet<string> merchantBranches = new(StringComparer.OrdinalIgnoreCase) {"حدة","السبعين"};
    void AddMerchantBranch()
    {
        AskMerchantValues("إضافة فرع",["اسم الفرع"],values=>
        {
            var branch=values[0].Trim();
            if(!merchantBranches.Add(branch))return "الفرع موجود بالفعل.";
            SetMerchantField("M29","الفرع",branch);Navigate("M29",false);
            return null;
        });
    }

    void AddMerchantEmployee()
    {
        AskMerchantValues("إضافة موظف",["اسم الموظف","الدور"],values=>
        {
            var branch=MerchantValues().GetValueOrDefault("الفرع","حدة");
            InsertMerchantRow("M29",values[0],branch,values[1],"—","تحتاج مراجعة","مسودة محلية");
            return null;
        });
    }

    void AskMerchantValues(string title,string[] labels,Func<string[],string?> apply)
    {
        var body=new StackPanel{Margin=new Thickness(18),FlowDirection=FlowDirection.RightToLeft};
        var inputs=labels.Select(label=>{
            body.Children.Add(new TextBlock {Text=label});
            var input=new TextBox {MaxLength=120,Margin=new Thickness(0,4,0,10)};
            body.Children.Add(input);return input;
        }).ToArray();
        var error=new TextBlock();body.Children.Add(error);
        var save=new Button {Content="حفظ في الجلسة",Padding=new Thickness(10)};body.Children.Add(save);
        var dialog=new Window{Owner=this,Title=title,Content=body,FontFamily=arabic,Width=380,
            SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        save.Click+=(_,_)=>{
            var values=inputs.Select(i=>i.Text.Trim()).ToArray();
            if(values.Any(string.IsNullOrWhiteSpace)){error.Text="أكمل الحقول المطلوبة.";return;}
            var failure=apply(values);
            if(failure==null)dialog.DialogResult=true;
            else error.Text=failure;
        };
        dialog.ShowDialog();
    }

    System.Windows.Media.Imaging.BitmapImage? merchantImage;
    void FocusMerchantControl(string label) =>
        canvas.Children.OfType<Control>().FirstOrDefault(c=>System.Windows.Automation.AutomationProperties.GetName(c)==label)?.Focus();

    void PickProductImage()
    {
        var picker=new Microsoft.Win32.OpenFileDialog {Title="اختيار صورة المنتج",Filter="صور PNG وJPEG|*.png;*.jpg;*.jpeg"};
        if(picker.ShowDialog(this)!=true)return;
        try
        {
            using var stream=System.IO.File.OpenRead(picker.FileName);
            if(stream.Length>10*1024*1024){MerchantNotice("صورة المنتج","اختر صورة بحجم 10 ميغابايت أو أقل.");return;}
            var image=new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();image.StreamSource=stream;image.DecodePixelWidth=700;
            image.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;image.EndInit();image.Freeze();
            merchantImage=image;Navigate("M37",false);
        }
        catch(Exception ex) when(ex is System.IO.IOException or NotSupportedException or System.IO.FileFormatException)
        {MerchantNotice("صورة المنتج","تعذرت قراءة الصورة المختارة.");}
    }

    int VerifyMerchantFlows()
    {
        Navigate("M20",false);
        var productTable=activeTables.First();
        var search=canvas.Children.OfType<TextBox>().Single(t=>t.Text.Contains("SKU"));
        search.Text="SKU-087";
        if(productTable.Grid!.Items.Count!=1)throw new InvalidOperationException("Product search did not filter the DataGrid");
        search.Text="unknown-sku";
        if(productTable.Grid.Items.Count!=0)throw new InvalidOperationException("Unknown product search did not show an empty grid");
        search.Text="";
        OpenProduct(productTable.All.Single(r=>r.Cells[1]=="SKU-031"));
        if(!canvas.Children.OfType<TextBox>().Any(t=>t.Text=="حقيبة يد سوداء"))throw new InvalidOperationException("Product editor did not load first product");
        OpenProduct(productTable.All.Single(r=>r.Cells[1]=="SKU-087"));
        if(!canvas.Children.OfType<TextBox>().Any(t=>t.Text=="مصباح قابل للحمل"))throw new InvalidOperationException("Product editor did not load selected product");
        CommitMerchantProduct("مصباح اختبار",8500,"ريال يمني","مسودة محلية");
        if(activeTables.First().All.Count(r=>r.Cells[1]=="SKU-087" && r.Cells[0]=="مصباح اختبار")!=1)throw new InvalidOperationException("Product change not visible");
        Navigate("M39",false);
        var withdrawAmt=canvas.Children.OfType<TextBox>().First(t=>System.Windows.Automation.AutomationProperties.GetName(t)=="المبلغ");
        withdrawAmt.Text="٢٥٬٠٠٠";
        var withdrawTotal=canvas.Children.OfType<TextBox>().First(t=>System.Windows.Automation.AutomationProperties.GetName(t)=="إجمالي الخصم");
        if(!withdrawTotal.Text.Contains("٢٥٬٣٠٠"))throw new InvalidOperationException("Withdrawal total did not update live");
        Navigate("M17",false);
        var item=SaleRow(activeTables.First().All.First());
        var add=activeTables.First().All.First().Actions.Single();
        FindReferenceTableButton(add.Id)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(cart.GetValueOrDefault(item)!=2)throw new InvalidOperationException("Native POS row button did not add an item");
        while(TryAddItem(item)){}
        if(cart[item]!=item.Available || TryAddItem(item))throw new InvalidOperationException("Sale exceeded available quantity");
        var total=SaleTotal();
        SuspendSale();SuspendSale();
        if(SaleTotal()!=total || suspendedSale.Count!=0)throw new InvalidOperationException("Suspended sale was not restored");
        CommitMerchantSale();
        if(cart.Count!=0 || current!="M24" || activeTables.First().All[0].Cells[4]!=Amount(total))throw new InvalidOperationException("Sale was not recorded in the local statement");
        Navigate("M17",false);
        if(TryAddItem(item))throw new InvalidOperationException("Sold stock was still available in this session");
        return 11;
    }
}
