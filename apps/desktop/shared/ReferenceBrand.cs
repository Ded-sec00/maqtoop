using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    readonly Dictionary<string,DrawingImage> referenceVectors = new();

    ImageSource ReferenceIcon(string id,Brush brush)
    {
        var key=id+"|"+brush;
        if(referenceVectors.TryGetValue(key,out var cached))return cached;
        if(TryFindResource("Ref."+id) is not DrawingImage original)throw new InvalidOperationException("Missing original icon: "+id);
        var drawing=original.Drawing.CloneCurrentValue();
        Recolor(drawing,brush);var image=new DrawingImage(drawing);image.Freeze();referenceVectors[key]=image;return image;
    }

    static void Recolor(Drawing drawing,Brush brush)
    {
        if(drawing is DrawingGroup group){foreach(var child in group.Children)Recolor(child,brush);return;}
        if(drawing is GeometryDrawing geometry && geometry.Pen!=null)geometry.Pen.Brush=brush;
    }

    void OpenReferenceDirectory()
    {
        var root=new DockPanel {Margin=new Thickness(16),FlowDirection=FlowDirection.RightToLeft};
        var search=new TextBox {Margin=new Thickness(0,0,0,10),Padding=new Thickness(8),ToolTip="بحث في فهرس المراجعة"};DockPanel.SetDock(search,Dock.Top);root.Children.Add(search);
        var options=screens.Select(s=>new ScreenOption(Text(s,"id"),Text(s,"title"))).ToList();
#if ADMIN
        if(liveMode) options.AddRange(DeskTitles.Where(x=>!options.Any(o=>o.Id==x.Key)).Select(x=>new ScreenOption(x.Key,x.Value)));
#else
        if(liveMode)
        {
            options.Add(new ScreenOption(MerchantNoticesScreen,"الإشعارات"));
            options.AddRange(TradeTitles.Select((title,i)=>new ScreenOption($"M{i+43}",title)));
        }
#endif
        var list=new ListBox {DisplayMemberPath="Title",ItemsSource=options};root.Children.Add(list);
        search.TextChanged+=(_,_)=>list.ItemsSource=options.Where(item=>item.Title.Contains(search.Text,StringComparison.OrdinalIgnoreCase)).ToList();
        var dialog=new Window {Owner=this,Title=liveMode?"فهرس الواجهات":"فهرس المراجعة — بيانات محلية",Content=root,Width=540,Height=600,FontFamily=arabic,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        list.SelectionChanged+=(_,_)=>{if(list.SelectedItem is ScreenOption item){dialog.Close();Navigate(item.Id);}};
        ShowReferenceDialog(dialog);
    }

    int VerifyReferenceBrand()
    {
        using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(assets,"screens.json")));
        var brand=manifest.RootElement.GetProperty("referenceBrand");var count=0;
        foreach(var font in brand.GetProperty("fonts").EnumerateArray())
        {
            var file=System.IO.Path.Combine(assets,"fonts",Text(font,"file"));
            var hash=Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(file))).ToLowerInvariant();
            if(hash!=Text(font,"sha256"))throw new InvalidOperationException("Reference font hash mismatch");count++;
        }
        var source=screens.SelectMany(s=>s.GetProperty("layers").EnumerateArray()).Where(n=>n.TryGetProperty("vectorIcon",out _));
        foreach(var icon in source)ReferenceIcon(Text(icon,"vectorIcon"),ColorBrush(Text(icon,"color")));
        if(Content is not DockPanel panel||panel.Children.Count!=1)throw new InvalidOperationException("Unapproved bars remain outside the reference");
        if(!arabic.Source.Contains("Noto Sans Arabic"))throw new InvalidOperationException("Incorrect primary font");
        var visual=new DrawingVisual();
        using(var context=visual.RenderOpen())context.DrawText(new FormattedText("مقطوب",System.Globalization.CultureInfo.GetCultureInfo("ar"),FlowDirection.RightToLeft,new Typeface(arabic,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),16,Brushes.Black,1.0),new Point());
        var runs=GlyphRuns(VisualTreeHelper.GetDrawing(visual)).ToList();
        if(runs.Count==0||runs.Any(r=>!r.GlyphTypeface.FontUri.LocalPath.Contains("NotoSansArabic",StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("Arabic text is rendering with a substitute font");
        var bold=new DrawingVisual();using(var context=bold.RenderOpen())context.DrawText(new FormattedText("مقطوب",System.Globalization.CultureInfo.GetCultureInfo("ar"),FlowDirection.RightToLeft,new Typeface(arabic,FontStyles.Normal,FontWeights.Bold,FontStretches.Normal),16,Brushes.Black,1.0),new Point());
        var boldRuns=GlyphRuns(VisualTreeHelper.GetDrawing(bold)).ToList();
        if(boldRuns.Count==0||boldRuns.Any(r=>!r.GlyphTypeface.FontUri.LocalPath.Contains("NotoSansArabic-Bold",StringComparison.OrdinalIgnoreCase)||r.GlyphTypeface.StyleSimulations!=StyleSimulations.None))throw new InvalidOperationException("Bold Arabic font was substituted or synthesized");
        var latin=new DrawingVisual();using(var context=latin.RenderOpen())context.DrawText(new FormattedText("MQ-2041",System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface(arabic,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),16,Brushes.Black,1.0),new Point());
        var latinRuns=GlyphRuns(VisualTreeHelper.GetDrawing(latin)).ToList();if(latinRuns.Count==0||latinRuns.Any(r=>!r.GlyphTypeface.FontUri.LocalPath.Contains("NotoSans",StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("Latin text is using a substitute font");
        var modalChecks=VerifyModalLayers();
        System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(assets)!,"brand-checks.json"),JsonSerializer.Serialize(new{arabicGlyphFonts=runs.Concat(boldRuns).Select(r=>System.IO.Path.GetFileName(r.GlyphTypeface.FontUri.LocalPath)).Distinct(),latinGlyphFonts=latinRuns.Select(r=>System.IO.Path.GetFileName(r.GlyphTypeface.FontUri.LocalPath)).Distinct(),originalFontFiles=count,originalVectorSymbols=brand.GetProperty("vectorSymbols").GetInt32(),extraBars=0,modalChecks}));
        return count+5+modalChecks;
    }

    int VerifyModalLayers()
    {
        var ids=role=="admin"?new[]{"A05","A23","A35"}:new[]{"M19"};
        var checks=0;
        foreach(var id in ids)
        {
            Navigate(id,false);
            canvas.Measure(new Size(canvas.Width,canvas.Height));
            canvas.Arrange(new Rect(0,0,canvas.Width,canvas.Height));
            canvas.UpdateLayout();
            var inputs=canvas.Children.OfType<Control>().Where(c=>c is TextBox or ComboBox or DatePicker)
                .Where(c=>Canvas.GetTop(c)>200 && c.IsEnabled).ToList();
            if(inputs.Count==0)throw new InvalidOperationException("Modal inputs missing on "+id);
            foreach(var input in inputs)
            {
                var point=new Point(Canvas.GetLeft(input)+input.Width/2,Canvas.GetTop(input)+input.Height/2);
                DependencyObject? hit=canvas.InputHitTest(point) as DependencyObject;
                while(hit!=null && hit!=input)hit=VisualTreeHelper.GetParent(hit);
                if(hit!=input)throw new InvalidOperationException("Modal input covered on "+id);
                checks++;
            }
        }
        return checks;
    }

    static IEnumerable<GlyphRun> GlyphRuns(Drawing drawing)
    {
        if(drawing is GlyphRunDrawing run)yield return run.GlyphRun;
        if(drawing is DrawingGroup group)foreach(var child in group.Children)foreach(var glyph in GlyphRuns(child))yield return glyph;
    }
}
