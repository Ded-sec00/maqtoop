using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    sealed record DesktopSheet(string[] Columns, List<string[]> Rows);

    DesktopSheet CurrentDesktopSheet()
    {
#if ADMIN
        if(liveMode && deskSheet!=null)return deskSheet;
#endif
        if(activeTables.FirstOrDefault() is { } table)
            return new DesktopSheet(table.Columns,table.Visible.Select(r=>r.Cells.ToArray()).ToList());
        var values=DesktopValues();
        return new DesktopSheet(["الحقل","القيمة"],values.Select(p=>new[]{p.Key,p.Value}).ToList());
    }

    void ExportDesktopPage(string title)
    {
        var excel=title.Contains("Excel");
        var dialog=new Microsoft.Win32.SaveFileDialog
        {
            Title=title,FileName=$"maqtoop-{role}-{current}"+(excel?".xlsx":".csv"),
            Filter=excel?"Excel|*.xlsx":"CSV UTF-8|*.csv|Excel|*.xlsx|JSON|*.json"
        };
        if(dialog.ShowDialog(this)!=true)return;
        SaveDesktopSheet(dialog.FileName,CurrentDesktopSheet());
    }

    bool SaveDesktopSheet(string file,DesktopSheet sheet)
    {
        try {WriteDesktopSheet(file,sheet);return true;}
        catch(Exception error) when(error is IOException or UnauthorizedAccessException)
        {DesktopDetails("حفظ الملف","تعذر حفظ الملف. تحقق من صلاحية المجلد وإغلاق الملف المفتوح.");return false;}
    }

    static void WriteDesktopSheet(string file,DesktopSheet sheet)
    {
        switch(Path.GetExtension(file).ToLowerInvariant())
        {
            case ".xlsx": WriteDesktopXlsx(file,sheet);break;
            case ".json":
                File.WriteAllText(file,System.Text.Json.JsonSerializer.Serialize(sheet));break;
            default:
                // Prefix formula-like cells so opening a CSV cannot execute spreadsheet formulas.
                static string Cell(string value)
                {
                    if(value.TrimStart().StartsWith('=')||value.TrimStart().StartsWith('+')||
                       value.TrimStart().StartsWith('-')||value.TrimStart().StartsWith('@'))value="'"+value;
                    return "\"" + value.Replace("\"", "\"\"") + "\"";
                }
                File.WriteAllLines(file,new[]{sheet.Columns}.Concat(sheet.Rows)
                    .Select(row=>string.Join(",",row.Select(Cell))),new UTF8Encoding(true));break;
        }
    }

    static void WriteDesktopXlsx(string file,DesktopSheet sheet)
    {
        XNamespace main="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace package="http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        using var output=File.Create(file);
        using var zip=new ZipArchive(output,ZipArchiveMode.Create);
        void Entry(string name,XElement xml)
        {
            using var stream=zip.CreateEntry(name).Open();
            new XDocument(xml).Save(stream);
        }
        XNamespace ct="http://schemas.openxmlformats.org/package/2006/content-types";
        Entry("[Content_Types].xml",new XElement(ct+"Types",
            new XElement(ct+"Default",new XAttribute("Extension","rels"),new XAttribute("ContentType","application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(ct+"Default",new XAttribute("Extension","xml"),new XAttribute("ContentType","application/xml")),
            new XElement(ct+"Override",new XAttribute("PartName","/xl/workbook.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
            new XElement(ct+"Override",new XAttribute("PartName","/xl/worksheets/sheet1.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"))));
        Entry("_rels/.rels",new XElement(package+"Relationships",new XElement(package+"Relationship",
            new XAttribute("Id","rId1"),new XAttribute("Type",rel.NamespaceName+"/officeDocument"),new XAttribute("Target","xl/workbook.xml"))));
        Entry("xl/workbook.xml",new XElement(main+"workbook",new XElement(main+"sheets",
            new XElement(main+"sheet",new XAttribute("name","مقطوب"),new XAttribute("sheetId",1),new XAttribute(rel+"id","rId1")))));
        Entry("xl/_rels/workbook.xml.rels",new XElement(package+"Relationships",new XElement(package+"Relationship",
            new XAttribute("Id","rId1"),new XAttribute("Type",rel.NamespaceName+"/worksheet"),new XAttribute("Target","worksheets/sheet1.xml"))));
        var rows=new[]{sheet.Columns}.Concat(sheet.Rows).Select((row,index)=>new XElement(main+"row",
            new XAttribute("r",index+1),row.Select((value,column)=>new XElement(main+"c",
                new XAttribute("r",ExcelColumn(column)+(index+1)),new XAttribute("t","inlineStr"),
                new XElement(main+"is",new XElement(main+"t",value))))));
        Entry("xl/worksheets/sheet1.xml",new XElement(main+"worksheet",
            new XElement(main+"sheetViews",new XElement(main+"sheetView",new XAttribute("workbookViewId",0),new XAttribute("rightToLeft",1))),
            new XElement(main+"sheetData",rows)));
    }

    static string ExcelColumn(int index)
    {
        var value=index+1;var result="";
        while(value>0){value--;result=(char)('A'+value%26)+result;value/=26;}
        return result;
    }

    static DesktopSheet ReadDesktopXlsx(string file,int width=4)
    {
        if(new FileInfo(file).Length>10*1024*1024)throw new InvalidDataException("حجم الملف يتجاوز 10 ميغابايت.");
        using var zip=ZipFile.OpenRead(file);
        if(zip.Entries.Count>2000||zip.Entries.Sum(e=>e.Length)>40*1024*1024)
            throw new InvalidDataException("ملف Excel أكبر من حدود المعاينة.");
        XNamespace ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XElement Xml(string path)
        {
            var entry=zip.GetEntry(path)??throw new InvalidDataException("استخدم ملف Excel مبنيًا على النموذج.");
            using var stream=entry.Open();
            using var reader=XmlReader.Create(stream,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=20*1024*1024});
            return XElement.Load(reader);
        }
        var strings=zip.GetEntry("xl/sharedStrings.xml")==null?[]:
            Xml("xl/sharedStrings.xml").Elements(ns+"si").Select(s=>string.Concat(s.Descendants(ns+"t").Select(t=>t.Value))).ToArray();
        var data=new List<string[]>();
        foreach(var row in Xml("xl/worksheets/sheet1.xml").Descendants(ns+"row"))
        {
            if(data.Count>=5001)throw new InvalidDataException("الحد الأقصى 5000 منتج.");
            var cells=new string[width];
            foreach(var cell in row.Elements(ns+"c"))
            {
                var address=(string?)cell.Attribute("r")??"";
                var column=0;
                foreach(var c in address.TakeWhile(char.IsLetter))column=column*26+char.ToUpperInvariant(c)-'A'+1;
                column--;
                if(column<0||column>=width)
                {
                    if(width>4 && (cell.HasElements || !string.IsNullOrWhiteSpace(cell.Value)))throw new InvalidDataException("عمود غير متوقع خارج القالب.");
                    continue;
                }
                if(cell.Element(ns+"f")!=null)throw new InvalidDataException("استبدل المعادلات بقيم ثابتة قبل الاستيراد.");
                var type=(string?)cell.Attribute("t");
                var value=type=="inlineStr"?string.Concat(cell.Descendants(ns+"t").Select(t=>t.Value)):cell.Element(ns+"v")?.Value??"";
                if(type=="s")
                {
                    if(!int.TryParse(value,out var index)||index<0||index>=strings.Length)throw new InvalidDataException("فهرس نص غير صحيح.");
                    value=strings[index];
                }
                if(value.Length>4000)throw new InvalidDataException("قيمة خلية طويلة جدًا.");
                cells[column]=value;
            }
            data.Add(cells.Select(v=>v??"").ToArray());
        }
        if(data.Count<2)throw new InvalidDataException("الملف لا يحتوي صفوف بيانات.");
        return new DesktopSheet(data[0],data.Skip(1).ToList());
    }

    void PrintDesktopPage()
    {
        var sheet=CurrentDesktopSheet();
        var document=new FlowDocument {FontFamily=arabic,FontSize=12,FlowDirection=FlowDirection.RightToLeft,PagePadding=new Thickness(35)};
        var heading =
#if ADMIN
            liveMode && DeskTitles.TryGetValue(current,out var deskTitle) ? deskTitle :
#endif
            Text(screens.Single(s=>Text(s,"id")==current),"title");
        document.Blocks.Add(new Paragraph(new Run("مقطوب · "+heading))
            {FontSize=20,FontWeight=FontWeights.Bold});
        document.Blocks.Add(new Paragraph(new Run("بيانات الجلسة المحلية")));
        foreach(var row in sheet.Rows)
            document.Blocks.Add(new Paragraph(new Run(string.Join("\n",sheet.Columns.Zip(row,(name,value)=>name+" · "+value)))));
        var print=new PrintDialog();
        if(print.ShowDialog()!=true)return;
        document.PageWidth=print.PrintableAreaWidth;document.PageHeight=print.PrintableAreaHeight;
        print.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator,"مقطوب");
    }
}
