using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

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
        if(table.Visible.Count!=8)throw new InvalidOperationException("First table page failed");
        desktopPages[current]=1;ApplyDesktopFilters();
        if(table.Visible.Count!=4)throw new InvalidOperationException("Second table page failed");
        desktopQueries[current]="NO-ROWS";ApplyDesktopFilters();
        if(table.Visible.Count!=0)throw new InvalidOperationException("Empty filter failed");
        table.All.RemoveRange(initial,12);
        desktopQueries.Remove(current);desktopPages.Remove(current);desktopTabs.Remove(current);ApplyDesktopFilters();
#if ADMIN
        Navigate("A03",false);
        var action=JsonSerializer.SerializeToElement(new{label="إجراءات بصلاحية خاصة",behavior="inspect"});
        if(!HandleAdminAction(action)||current!="A05")throw new InvalidOperationException("Internal-order entry action failed");
#else
        Navigate("M21",false);
        LoadMerchantImport(xlsx);
        if(activeTables[0].All.Count!=1||activeTables[0].All[0].Cells[4]!="جاهز")
            throw new InvalidOperationException("Excel preview was not loaded");
        var input=canvas.Children.OfType<Button>().SingleOrDefault(b=>
            System.Windows.Automation.AutomationProperties.GetName(b)=="اختيار ملف Excel");
        if(input==null)throw new InvalidOperationException("Original import surface is not interactive");
#endif
        return 9;
    }
}
