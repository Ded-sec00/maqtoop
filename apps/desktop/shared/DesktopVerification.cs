using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    int VerifyDesktopFeatures(string output)
    {
        Directory.CreateDirectory(output);
        var sheet=new DesktopSheet(["اسم الصنف","SKU","سعر البيع","الكمية"],
            new(){new[]{"مصباح تجربة","SKU-TEST-DESKTOP","8500","2"}});
        var xlsx=Path.Combine(output,"import-roundtrip.xlsx");
        WriteDesktopSheet(xlsx,sheet);
        // Overwriting an explicitly chosen export must also work.
        WriteDesktopSheet(xlsx,sheet);
        using(var zip=System.IO.Compression.ZipFile.OpenRead(xlsx))
        {
            using var stream=zip.GetEntry("xl/_rels/workbook.xml.rels")!.Open();
            var relationships=System.Xml.Linq.XDocument.Load(stream);
            var value=relationships.Root!.Elements().Single().Attribute("Type")!.Value;
            if(value!="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet")
                throw new InvalidOperationException("Excel relationship URI is invalid");
        }
        var read=ReadDesktopXlsx(xlsx);
        if(!sheet.Columns.SequenceEqual(read.Columns)||read.Rows.Count!=1||!sheet.Rows[0].SequenceEqual(read.Rows[0]))
            throw new InvalidOperationException("Arabic Excel roundtrip failed");
        var csv=Path.Combine(output,"safe-export.csv");
        WriteDesktopSheet(csv,new DesktopSheet(["القيمة"],new(){new[]{"=1+1"},new[]{"@SUM(1)"}}));
        var content=File.ReadAllText(csv);
        if(!content.Contains("'=1+1")||!content.Contains("'@SUM"))throw new InvalidOperationException("CSV formula neutralization failed");
        if(!TryDesktopAmount("٨٬٥٠٠ ر.ي",out var money)||money!=8500||TryDesktopAmount("-10",out _)||TryDesktopAmount("abc123",out _))
            throw new InvalidOperationException("Money input normalization failed");
        Navigate(role=="admin"?"A03":"M20",false);
        var table=activeTables[0];
        var initial=table.All.Count;
        for(var index=0;index<12;index++)
            table.All.Add(new ReferenceRow {Cells=table.Columns.Select((_,column)=>column==0?$"PAGING-{index:00}":"تجربة").ToList()});
        desktopPages[current]=0;desktopQueries[current]="PAGING";
        ApplyDesktopFilters();
        if(table.Visible.Count!=8 || table.PageSummary != "1–8 من 12 سجلًا")throw new InvalidOperationException("First table page failed");
        desktopPages[current]=1;ApplyDesktopFilters();
        if(table.Visible.Count!=4 || table.PageSummary != "9–12 من 12 سجلًا")throw new InvalidOperationException("Second table page failed");
        desktopQueries[current]="NO-ROWS";ApplyDesktopFilters();
        if(table.Visible.Count!=0 || table.PageSummary != "0 سجل")throw new InvalidOperationException("Empty filter failed");
        table.All.RemoveRange(initial,12);
        desktopQueries.Remove(current);desktopPages.Remove(current);desktopTabs.Remove(current);ApplyDesktopFilters();
#if ADMIN
        Navigate("A03",false);
        var action=JsonSerializer.SerializeToElement(new{label="إجراءات بصلاحية خاصة",behavior="inspect"});
        if(!HandleAdminAction(action)||current!="A05")throw new InvalidOperationException("Internal-order entry action failed");
#else
        var phoneFile=Path.Combine(output,"merchant-import.xlsx");
        var row=new[]{"جهاز اختبار","ماركة","موديل","أبيض","١٢٨","٨","150.25","2","وصف الصنف"};
        WriteDesktopSheet(phoneFile,new DesktopSheet(ImportColumns,new(){row}));
        var phoneSheet=ReadDesktopXlsx(phoneFile,ImportColumns.Length);
        if(!phoneSheet.Columns.SequenceEqual(ImportColumns) || !phoneSheet.Rows.Single().SequenceEqual(row))
            throw new InvalidOperationException("Merchant phone import columns changed");
        var phone=ImportProduct(phoneSheet.Rows[0]);
        if(phone["storageGb"]!.GetValue<int>()!=128 || phone["initialQuantity"]!.GetValue<int>()!=2)
            throw new InvalidOperationException("Merchant import quantity or storage mismatch");
        row[7]="-1";
        try { ImportProduct(row);throw new InvalidOperationException("Invalid inventory quantity accepted"); }
        catch(InvalidDataException){}
        Navigate("M21",false);
        LoadMerchantImport(xlsx);
        if(activeTables[0].All.Count!=1||activeTables[0].All[0].Cells[4]!="جاهز")
            throw new InvalidOperationException("Excel preview was not loaded");
        var input=canvas.Children.OfType<Button>().SingleOrDefault(b=>
            System.Windows.Automation.AutomationProperties.GetName(b)=="اختيار ملف Excel");
        if(input==null)throw new InvalidOperationException("Original import surface is not interactive");
#endif
        VerifyReferencePrompt(output, accept: false);
        VerifyReferencePrompt(output, accept: true);
        return 11;
    }

    void VerifyReferencePrompt(string output, bool accept)
    {
        Exception? failure = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var dialog = OwnedWindows.OfType<Window>().SingleOrDefault(w => w.IsVisible);
            try
            {
                if (dialog?.Content is not Border { Child: DockPanel { FlowDirection: FlowDirection.RightToLeft } panel } surface ||
                    !Equals(dialog.FontFamily, arabic) || dialog.WindowStyle != WindowStyle.None)
                    throw new InvalidOperationException("Reference dialog styling was not applied");
                if (accept)
                {
                    var bitmap = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth),
                        (int)Math.Ceiling(surface.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(surface);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = File.Create(Path.Combine(output, "reference-confirmation.png"));
                    png.Save(stream);
                }
                var body = (DockPanel)panel.Children[1];
                var buttons = (StackPanel)body.Children[0];
                var target = buttons.Children.OfType<Button>().Single(b => (string)b.Content == (accept ? "تأكيد" : "إلغاء"));
                target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            catch (Exception ex)
            {
                failure = ex;
                dialog?.Close();
            }
        };
        timer.Start();
        var result = ShowReferencePrompt(this, "معاينة التعديل", "راجع بيانات الصنف قبل حفظ التغيير.", "تأكيد");
        if (failure != null) throw failure;
        if (result != accept) throw new InvalidOperationException("Reference dialog did not preserve the user's decision");
    }
}
