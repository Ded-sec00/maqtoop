using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    bool HandleMerchantDesktopAction(JsonElement node)
    {
        var label=Text(node,"label");
        if(Text(node,"behavior")=="route")return false;
        switch(current,label)
        {
            case ("M21","تحميل نموذج Excel"):
                var template=new DesktopSheet(["اسم الصنف","SKU","سعر البيع","الكمية"],new(){new[]{"منتج تجربة","SKU-DEMO","5400","1"}});
                var dialog=new Microsoft.Win32.SaveFileDialog {FileName="maqtoop-import-template.xlsx",Filter="Excel|*.xlsx"};
                if(dialog.ShowDialog(this)==true)SaveDesktopSheet(dialog.FileName,template);
                return true;
            case ("M26","فاتورة شراء"):
                DesktopEdit(label,new Dictionary<string,string>{{"المنتج",""},{"الدفعة",""},{"الكمية",""},{"تكلفة الوحدة",""},{"بيع الوحدة",""}},values=>
                {
                    TryDesktopAmount(values["بيع الوحدة"],out var price);TryDesktopAmount(values["تكلفة الوحدة"],out var cost);
                    InsertMerchantRow("M26",values["الدفعة"],values["المنتج"],Amount(cost),Amount(price),Amount(price-cost),values["الكمية"]);
                },values=>values["المنتج"]==""||values["الدفعة"]==""||!TryDesktopAmount(values["الكمية"],out var count)||count!=decimal.Truncate(count)||
                    !TryDesktopAmount(values["تكلفة الوحدة"],out _)||!TryDesktopAmount(values["بيع الوحدة"],out _)?"أكمل الصنف والدفعة والكمية الصحيحة والأسعار.":null);
                return true;
            case ("M26","تقرير الأرباح"):
                var data=CurrentDesktopSheet();
                DesktopDetails(label,string.Join("\n",data.Rows.Select(r=>r[1]+" · "+r[0]+" · ربح الوحدة "+r[4]+" · الكمية "+r[5])));
                return true;
            case ("M37","إضافة متغير"):
                DesktopEdit(label,new Dictionary<string,string>{{"لون المتغير",""},{"الفرع",""}},values=>
                {
                    foreach(var value in values)SetMerchantField("M37",value.Key,value.Value);
                    Navigate("M37",false);
                });
                return true;
            case ("M32","راجع التعارض"):
                DesktopDetails(label,"راجع كمية الدفعة والمرجع المحدد قبل إعادة المحاولة.\n"+SelectedDesktopRecord());
                return true;
            case ("M32","عرض"):
            case ("M32","السند"):
                DesktopDetails(label,SelectedDesktopRecord());return true;
            case ("M33","عرض سجل الأخطاء"):
                DesktopDetails(label,"لا توجد محاولات اتصال مسجلة في جلسة المعاينة.");return true;
            case ("M33","عرض"):
                DesktopDetails("الأرشيف",string.Join("\n",DesktopValues().Select(p=>p.Key+" · "+p.Value)));return true;
        }
        if(label.Contains("طباعة")||label.Contains("تصدير")||Text(node,"kind")=="tab"||label is "السابق" or "التالي")
            return HandleDesktopAction(node);
        return false;
    }

    string SelectedDesktopRecord()
    {
        if(selectedReferenceOrigin==current && selectedReferenceRow!=null)
            return string.Join("\n",selectedReferenceColumns.Zip(selectedReferenceRow.Cells,(key,value)=>key+" · "+value));
        return "حدد صفًا في الجدول لعرض تفاصيله.";
    }

    void MountMerchantImport()
    {
        if(current!="M21")return;
        var node=screens.Single(s=>Text(s,"id")==current).GetProperty("layers").EnumerateArray()
            .FirstOrDefault(n=>Text(n,"type")=="text" && (Text(n,"text").Contains("اسحب")||Text(n,"text").Contains("products-nov.xlsx")));
        if(node.ValueKind==JsonValueKind.Undefined)return;
        var bounds=DesktopUploadBounds(node);
        var button=new Button {Background=Brushes.Transparent,BorderThickness=new Thickness(0),
            Width=bounds.Width,Height=bounds.Height,ToolTip="اختيار ملف Excel",AllowDrop=true};
        System.Windows.Automation.AutomationProperties.SetName(button,"اختيار ملف Excel");
        button.Click+=(_,_)=>PickMerchantImport();
        button.Drop+=(_,e)=>{
            if(e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length==1)LoadMerchantImport(files[0]);
        };
        Canvas.SetLeft(button,bounds.X);Canvas.SetTop(button,bounds.Y);
        canvas.Children.Add(button);
    }

    void PickMerchantImport()
    {
        var picker=new Microsoft.Win32.OpenFileDialog {Filter="Excel|*.xlsx",Title="اختيار ملف المنتجات"};
        if(picker.ShowDialog(this)==true)LoadMerchantImport(picker.FileName);
        else activity.Text="تم إلغاء اختيار ملف الاستيراد.";
    }

    void LoadMerchantImport(string file)
    {
        try
        {
            if(!Path.GetExtension(file).Equals(".xlsx",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("اختر ملف xlsx.");
            var sheet=ReadDesktopXlsx(file);
            var required=new[]{"اسم الصنف","SKU","سعر البيع","الكمية"};
            if(!sheet.Columns.SequenceEqual(required))throw new InvalidDataException("استخدم عناوين نموذج الاستيراد المرفق.");
            var table=activeTables.First();
            var seen=new HashSet<string>(ReferenceRows("M20").Select(r=>r.Cells[1]),StringComparer.OrdinalIgnoreCase);
            var rows=sheet.Rows.Select((row,index)=>{
                var valid=TryDesktopAmount(row[2],out _) && TryDesktopAmount(row[3],out var quantity) && quantity==decimal.Truncate(quantity)
                    && !string.IsNullOrWhiteSpace(row[0]) && !string.IsNullOrWhiteSpace(row[1]) && seen.Add(row[1]);
                var item=new ReferenceRow {Cells=new(){(index+1).ToString(),row[0],row[2],row[3],valid?"جاهز":"بيانات غير صالحة أو SKU مكرر"}};
                return item;
            }).ToList();
            table.All.Clear();table.All.AddRange(rows);
            importPreviewApplied=false;
            importedSkus=sheet.Rows.Select(row=>row[1]).ToList();
            importedFileName=Path.GetFileName(file);
            Navigate("M21",false);
        }
        catch(Exception error) when(error is IOException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException)
        {DesktopDetails("استيراد المنتجات",error.Message is "اختر ملف xlsx." or "استخدم عناوين نموذج الاستيراد المرفق." ? error.Message : "تعذّرت قراءة الملف. تأكد من صلاحية الملف وتطابق الأعمدة مع نموذج الاستيراد.");}
    }
    List<string> importedSkus=new();
    string? importedFileName;
}
