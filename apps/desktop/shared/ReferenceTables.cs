using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    public sealed class ReferenceRow
    {
        public List<string> Cells {get;set;} = new();
        public List<ReferenceCell> Looks {get;} = new();
        public List<ReferenceCell> DisplayCells => Cells.Select((text,index)=>index<Looks.Count?Looks[index] with {Text=CellOverrides.GetValueOrDefault(index,text)}:new ReferenceCell {Text=CellOverrides.GetValueOrDefault(index,text)}).ToList();
        public List<ReferenceRowAction> Actions {get;set;} = new();
        public Dictionary<int,string> CellOverrides {get;} = new();
    }
    public sealed record ReferenceCell
    {
        public string Text {get;init;}="";
        public Brush Foreground {get;init;}=Brushes.Black;
        public Brush Background {get;init;}=Brushes.Transparent;
        public double Size {get;init;}=10;
        public FontWeight Weight {get;init;}=FontWeights.Normal;
        public double LineHeight {get;init;}=double.NaN;
        public Thickness Padding {get;init;}=new(0);
        public CornerRadius Radius {get;init;}=new(0);
        public ImageSource? Icon {get;init;}
        public double IconWidth {get;init;}
        public Thickness IconMargin {get;init;}=new(0);
        public HorizontalAlignment Alignment {get;init;}=HorizontalAlignment.Left;
    }
    public sealed record ReferenceRowAction(int Id,string Label,ReferenceRow Row,ImageSource? Icon)
    {
        public string VisibleLabel {get;init;}="";
        public double ButtonWidth {get;init;}=36;
        public double ButtonHeight {get;init;}=24;
        public double IconWidth {get;init;}=12;
        public double IconHeight {get;init;}=12;
        public Thickness IconMargin {get;init;}=new(4,0,0,0);
        public double TextSize {get;init;}=10;
        public FontWeight TextWeight {get;init;}=FontWeights.Normal;
        public Brush Background {get;init;}=Brushes.White;
        public Brush Foreground {get;init;}=Brushes.Black;
        public Brush Border {get;init;}=Brushes.Transparent;
        public Thickness BorderSize {get;init;}=new(1);
        public CornerRadius Corner {get;init;}=new(8);
        public FlowDirection ContentFlow {get;init;}=FlowDirection.RightToLeft;
    }
    sealed class TableState
    {
        public required string[] Columns {get;init;}
        public required JsonElement Layout {get;init;}
        public List<ReferenceRow> All {get;} = new();
        public ObservableCollection<ReferenceRow> Visible {get;} = new();
        public DataGrid? Grid {get;set;}
        public Border? EmptyBanner {get;set;}
        public TextBlock? PageLabel {get;set;}
        public string PageSummary {get;set;} = "";
        public int FilteredCount {get;set;}
        public Action? AfterFilter {get;set;}
    }
    readonly Dictionary<string,List<TableState>> referenceTables = new();
    readonly List<Rect> activeTableBounds = new();
    List<TableState> activeTables = new();
    readonly HashSet<int> placedReferenceTables = new();
    ReferenceRow? selectedReferenceRow;
    string selectedReferenceOrigin="";
    string[] selectedReferenceColumns = Array.Empty<string>();


    ReferenceRowAction CreateOriginalRowAction(JsonElement action,ReferenceRow row)
    {
        var id=action.GetProperty("id").GetInt32();var name=Text(action,"label");
        var hasStyle=action.TryGetProperty("appearance",out var style);
        var color=hasStyle?ColorBrush(Text(style,"color")):ColorBrush("#171a20");
        var glyph=action.TryGetProperty("icon",out var icon)?ReferenceIcon(icon.GetString()!,color):null;
        if(!hasStyle)return new ReferenceRowAction(id,name,row,glyph){VisibleLabel=name};
        var visible=Text(style,"visibleLabel");
        var iconFirst=style.TryGetProperty("iconFirst",out var first)&&first.GetBoolean();var gap=Number(style,"gap");
        return new ReferenceRowAction(id,name,row,glyph){VisibleLabel=visible,ButtonWidth=Number(style,"width"),ButtonHeight=Number(style,"height"),IconWidth=Number(style,"iconWidth"),IconHeight=Number(style,"iconHeight"),IconMargin=visible==""||glyph==null?new Thickness(0):iconFirst?new Thickness(gap,0,0,0):new Thickness(0,0,gap,0),ContentFlow=iconFirst?FlowDirection.LeftToRight:FlowDirection.RightToLeft,TextSize=Number(style,"fontSize"),TextWeight=FontWeight.FromOpenTypeWeight((int)Number(style,"weight")),Background=ColorBrush(Text(style,"background")),Foreground=color,Border=ColorBrush(Text(style,"border")),BorderSize=new Thickness(Number(style,"borderWidth")),Corner=new CornerRadius(Number(style,"radius"))};
    }

    ReferenceCell OriginalCell(JsonElement style)
    {
        var chip=style.GetProperty("chip").GetBoolean();var icon=Text(style,"icon");var color=ColorBrush(Text(style,"color"));
        // The DataGrid inherits RTL, so a WPF Left alignment is the physical right edge.
        var alignment = Text(style, "align") == "left" ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        return new ReferenceCell {Foreground=color,Background=ColorBrush(Text(style,"background")),Size=Number(style,"fontSize"),Weight=FontWeight.FromOpenTypeWeight((int)Number(style,"weight")),LineHeight=Number(style,"lineHeight")>0?Number(style,"lineHeight"):double.NaN,Padding=chip?new Thickness(Number(style,"padX"),Number(style,"padY"),Number(style,"padX"),Number(style,"padY")):new Thickness(0),Radius=new CornerRadius(chip?99:0),Icon=icon!=""?ReferenceIcon(icon,color):null,IconWidth=Number(style,"iconWidth"),IconMargin=icon!=""?new Thickness(0,0,Number(style,"gap"),0):new Thickness(0),Alignment=alignment};
    }
    void BeginReferenceScreen(JsonElement screen)
    {
        activeTableBounds.Clear();activeTables=new();placedReferenceTables.Clear();
#if ADMIN
        if(selectedReferenceRow!=null && selectedReferenceOrigin!=current && !sectionGroups.Any(g=>g.Contains(selectedReferenceOrigin)&&g.Contains(current)))selectedReferenceRow=null;
#endif
        if(!screen.TryGetProperty(role+"Controls",out var controls))return;
        var key=Text(screen,"id");
#if ADMIN
        var selectedOrder=current=="A04"&&selectedReferenceOrigin=="A03"?selectedReferenceRow?.Cells.FirstOrDefault():null;
        if(selectedOrder!=null)key+=":"+selectedOrder;
#endif
        if(!referenceTables.TryGetValue(key,out var tables))
        {
            tables=new();
            foreach(var table in controls.GetProperty("tables").EnumerateArray())
            {
                var columns=table.GetProperty("columns").EnumerateArray().Select(v=>v.GetString()??"").ToArray();
                if(columns.Length==0)continue;
                if (liveMode && tables.Count == 0)
                {
                    columns = current switch
                    {
#if ADMIN
                        "A08" => ["الصنف", "التاجر", "سعر التوريد (ر.ي)", "حالة المراجعة", "الفرع والنسخة", "حالة النشر"],
#else
                        "M17" => ["الصنف","الكمية","سعر الوحدة","الإجمالي","التاريخ والوقت"],
                        "M18" or "M26" => ["المورد","رقم الفاتورة","الكمية الواردة","تكلفة الوحدة","إجمالي الدفعة","تاريخ التسجيل"],
                        "M24" => ["المرجع","الصنف","النوع","القيمة (ر.ي)","الحالة","التاريخ"],
                        "M31" => ["الطلب","المنتج","السعر","المستحق","الدفع","الحالة"],
                        "M20" => ["المنتج", "المسودة", "الكمية", "سعر التوريد (ر.ي)", "الحالة", "النسخة"],
#endif
                        _ => columns
                    };
                }
                var state=new TableState {Columns=columns,Layout=table.Clone()};
                var sampleRows = liveMode ? Enumerable.Empty<JsonElement>() : table.GetProperty("rows").EnumerateArray().ToArray();
                foreach(var source in sampleRows)
                {
                    var row=new ReferenceRow {Cells=source.GetProperty("cells").EnumerateArray().Select(v=>v.GetString()??"").ToList()};
                    if(source.TryGetProperty("styles",out var looks))row.Looks.AddRange(looks.EnumerateArray().Select(OriginalCell));
                    foreach(var action in source.GetProperty("actions").EnumerateArray())
                        if(action.TryGetProperty("id",out _))row.Actions.Add(CreateOriginalRowAction(action,row));
                    state.All.Add(row);state.Visible.Add(row);
                }
#if ADMIN
                if(current=="A04" && selectedOrder!=null && selectedOrder!="MQ-2041")
                {
                    state.All.Clear();state.Visible.Clear();
                    var row=new ReferenceRow {Cells=columns.Select(c=>c.Contains("الصنف")?"تفاصيل الصنف غير متاحة في المثال":c.Contains("حالة")?selectedReferenceRow!.Cells.ElementAtOrDefault(4)??"—":"—").ToList()};
                    state.All.Add(row);state.Visible.Add(row);
                }
#endif
                tables.Add(state);
            }
            referenceTables[key]=tables;
        }
        activeTables=tables;
        foreach(var table in tables)activeTableBounds.Add(Bounds(table.Layout.GetProperty("box")));
    }

    static Rect Bounds(JsonElement box)=>new(box[0].GetDouble(),box[1].GetDouble(),box[2].GetDouble(),box[3].GetDouble());
    bool PlaceReferenceTable(JsonElement node)
    {
        if(!node.TryGetProperty("nativeTableIndex",out var owner))return false;
        var index=owner.GetInt32();
        if(index<0 || index>=activeTables.Count)return false;
        if(placedReferenceTables.Add(index) && activeTables[index].Grid is { } grid)
        {
            canvas.Children.Remove(grid);
            canvas.Children.Add(grid);
            if(activeTables[index].EmptyBanner is { } empty)
            {
                canvas.Children.Remove(empty);
                canvas.Children.Add(empty);
            }
        }
        return true;
    }

    void MountReferenceTables(JsonElement screen)
    {
        foreach(var state in activeTables)
        {
            var bounds=Bounds(state.Layout.GetProperty("box"));
            var grid=new DataGrid {ItemsSource=state.Visible,AutoGenerateColumns=false,IsReadOnly=true,FontFamily=arabic,FontSize=10,
                FlowDirection=FlowDirection.RightToLeft,Width=bounds.Width,Height=bounds.Height,EnableRowVirtualization=true,
                AlternatingRowBackground=Brushes.White};
            ScrollViewer.SetHorizontalScrollBarVisibility(grid,ScrollBarVisibility.Disabled);
            if(state.Layout.TryGetProperty("headerHeight",out var headerHeight))grid.ColumnHeaderHeight=headerHeight.GetDouble();
            var originalRows=state.Layout.GetProperty("rows");
            ScrollViewer.SetVerticalScrollBarVisibility(grid,state.All.Count<=DesktopPageSize && originalRows.GetArrayLength()<=DesktopPageSize?ScrollBarVisibility.Hidden:ScrollBarVisibility.Auto);
            if(originalRows.GetArrayLength()>0&&originalRows[0].TryGetProperty("height",out var rowHeight))
            {
                grid.RowHeight=rowHeight.GetDouble();
            }
            var columnWidth=new DataGridLength(Math.Max(35,(bounds.Width-18)/state.Columns.Length));
            double[]? scaledWidths=null;
            if(state.Layout.TryGetProperty("columnWidths",out var rawWidths) && rawWidths.GetArrayLength()==state.Columns.Length)
            {
                scaledWidths=rawWidths.EnumerateArray().Select(w=>w.GetDouble()).ToArray();
            }
            DataGridLength ColumnWidth(int index) => scaledWidths!=null
                ? new DataGridLength(scaledWidths[index]) : columnWidth;
            for(var index=0;index<state.Columns.Length;index++)
            {
                if(index==state.Columns.Length-1 && state.All.Any(r=>r.Actions.Count>0))
                {
                    var actions=new FrameworkElementFactory(typeof(ItemsControl));actions.SetValue(FrameworkElement.MarginProperty,new Thickness(7,0,7,0));actions.SetBinding(ItemsControl.ItemsSourceProperty,new Binding(nameof(ReferenceRow.Actions)));
                    var actionPanel=new FrameworkElementFactory(typeof(StackPanel));actionPanel.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);actions.SetValue(ItemsControl.ItemsPanelProperty,new ItemsPanelTemplate(actionPanel));
                    var button=new FrameworkElementFactory(typeof(Button));
                    button.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty,new Binding(nameof(ReferenceRowAction.Label)));
                    button.SetBinding(ContentControl.ContentProperty,new Binding());
                    var content=new FrameworkElementFactory(typeof(StackPanel));content.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);content.SetBinding(FrameworkElement.FlowDirectionProperty,new Binding(nameof(ReferenceRowAction.ContentFlow)));
                    var label=new FrameworkElementFactory(typeof(TextBlock));label.SetValue(FrameworkElement.FlowDirectionProperty,FlowDirection.RightToLeft);label.SetBinding(TextBlock.TextProperty,new Binding(nameof(ReferenceRowAction.VisibleLabel)));content.AppendChild(label);
                    var glyph=new FrameworkElementFactory(typeof(Image));glyph.SetBinding(Image.SourceProperty,new Binding(nameof(ReferenceRowAction.Icon)));glyph.SetBinding(FrameworkElement.WidthProperty,new Binding(nameof(ReferenceRowAction.IconWidth)));glyph.SetBinding(FrameworkElement.HeightProperty,new Binding(nameof(ReferenceRowAction.IconHeight)));glyph.SetBinding(FrameworkElement.MarginProperty,new Binding(nameof(ReferenceRowAction.IconMargin)));content.AppendChild(glyph);
                    button.SetValue(ContentControl.ContentTemplateProperty,new DataTemplate {VisualTree=content});
                    button.SetBinding(FrameworkElement.TagProperty,new Binding(nameof(ReferenceRowAction.Id)));
                    button.SetValue(Control.PaddingProperty,new Thickness(0));button.SetBinding(Control.FontSizeProperty,new Binding(nameof(ReferenceRowAction.TextSize)));button.SetBinding(Control.FontWeightProperty,new Binding(nameof(ReferenceRowAction.TextWeight)));
                    button.SetBinding(FrameworkElement.WidthProperty,new Binding(nameof(ReferenceRowAction.ButtonWidth)));button.SetBinding(FrameworkElement.HeightProperty,new Binding(nameof(ReferenceRowAction.ButtonHeight)));
                    button.SetBinding(Control.ForegroundProperty,new Binding(nameof(ReferenceRowAction.Foreground)));
                    var outline=new FrameworkElementFactory(typeof(Border));outline.SetBinding(Border.BackgroundProperty,new Binding(nameof(ReferenceRowAction.Background)));outline.SetBinding(Border.BorderBrushProperty,new Binding(nameof(ReferenceRowAction.Border)));outline.SetBinding(Border.BorderThicknessProperty,new Binding(nameof(ReferenceRowAction.BorderSize)));outline.SetBinding(Border.CornerRadiusProperty,new Binding(nameof(ReferenceRowAction.Corner)));
                    var presenter=new FrameworkElementFactory(typeof(ContentPresenter));presenter.SetValue(ContentPresenter.ContentProperty,new TemplateBindingExtension(ContentControl.ContentProperty));presenter.SetValue(ContentPresenter.ContentTemplateProperty,new TemplateBindingExtension(ContentControl.ContentTemplateProperty));presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);outline.AppendChild(presenter);button.SetValue(Control.TemplateProperty,new ControlTemplate(typeof(Button)){VisualTree=outline});
                    button.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Left);
                    button.AddHandler(Button.ClickEvent,new RoutedEventHandler((sender,_)=>{
                        if(sender is Button {DataContext:ReferenceRowAction action}){
                            selectedReferenceRow=action.Row;selectedReferenceColumns=state.Columns;selectedReferenceOrigin=current;
                            var node=screen.GetProperty("layers").EnumerateArray().Single(n=>Text(n,"type")=="action" && Number(n,"id")==action.Id);
                            Act(node);
                        }
                    }));
                    actions.SetValue(ItemsControl.ItemTemplateProperty,new DataTemplate {VisualTree=button});
                    var actionCell=new FrameworkElementFactory(typeof(StackPanel));
                    actionCell.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);
                    actionCell.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
                    actionCell.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Right);
                    actionCell.AppendChild(actions);
                    var fallback=new FrameworkElementFactory(typeof(TextBlock));
                    fallback.SetBinding(TextBlock.TextProperty,new Binding($"Cells[{index}]"));
                    fallback.SetValue(FrameworkElement.MarginProperty,new Thickness(7,0,7,0));
                    var showFallback=new Style(typeof(TextBlock));
                    showFallback.Setters.Add(new Setter(UIElement.VisibilityProperty,Visibility.Collapsed));
                    var withoutActions=new DataTrigger {Binding=new Binding("Actions.Count"),Value=0};
                    withoutActions.Setters.Add(new Setter(UIElement.VisibilityProperty,Visibility.Visible));
                    showFallback.Triggers.Add(withoutActions);
                    fallback.SetValue(FrameworkElement.StyleProperty,showFallback);actionCell.AppendChild(fallback);
                    grid.Columns.Add(new DataGridTemplateColumn {Header=state.Columns[index],CellTemplate=new DataTemplate {VisualTree=actionCell},Width=ColumnWidth(index)});
                }
                else
                {
                    var host=new FrameworkElementFactory(typeof(ContentControl));host.SetBinding(ContentControl.ContentProperty,new Binding($"DisplayCells[{index}]"));host.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Stretch);
                    host.SetValue(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch);host.SetValue(Control.VerticalContentAlignmentProperty,VerticalAlignment.Center);
                    var border=new FrameworkElementFactory(typeof(Border));border.SetBinding(Border.BackgroundProperty,new Binding(nameof(ReferenceCell.Background)));border.SetBinding(Border.PaddingProperty,new Binding(nameof(ReferenceCell.Padding)));border.SetBinding(Border.CornerRadiusProperty,new Binding(nameof(ReferenceCell.Radius)));border.SetBinding(FrameworkElement.HorizontalAlignmentProperty,new Binding(nameof(ReferenceCell.Alignment)));border.SetValue(FrameworkElement.MarginProperty,new Thickness(7,0,7,0));border.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
                    var stack=new FrameworkElementFactory(typeof(StackPanel));stack.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);
                    var glyph=new FrameworkElementFactory(typeof(Image));glyph.SetBinding(Image.SourceProperty,new Binding(nameof(ReferenceCell.Icon)));glyph.SetBinding(FrameworkElement.WidthProperty,new Binding(nameof(ReferenceCell.IconWidth)));glyph.SetBinding(FrameworkElement.HeightProperty,new Binding(nameof(ReferenceCell.IconWidth)));glyph.SetBinding(FrameworkElement.MarginProperty,new Binding(nameof(ReferenceCell.IconMargin)));stack.AppendChild(glyph);
                    var text=new FrameworkElementFactory(typeof(TextBlock));text.SetBinding(TextBlock.TextProperty,new Binding(nameof(ReferenceCell.Text)));text.SetBinding(TextBlock.ForegroundProperty,new Binding(nameof(ReferenceCell.Foreground)));text.SetBinding(TextBlock.FontSizeProperty,new Binding(nameof(ReferenceCell.Size)));text.SetBinding(TextBlock.FontWeightProperty,new Binding(nameof(ReferenceCell.Weight)));text.SetBinding(TextBlock.LineHeightProperty,new Binding(nameof(ReferenceCell.LineHeight)));text.SetValue(TextBlock.LineStackingStrategyProperty,LineStackingStrategy.BlockLineHeight);text.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);stack.AppendChild(text);border.AppendChild(stack);
                    host.SetValue(ContentControl.ContentTemplateProperty,new DataTemplate {VisualTree=border});
                    grid.Columns.Add(new DataGridTemplateColumn {Header=state.Columns[index],CellTemplate=new DataTemplate{VisualTree=host},Width=ColumnWidth(index),CanUserSort=true,SortMemberPath=$"Cells[{index}]"});
                }
            }
            if (TryFindResource(typeof(DataGridColumnHeader)) is Style headerStyle)
            {
                var lastHeaderStyle = new Style(typeof(DataGridColumnHeader), headerStyle);
                lastHeaderStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Right));
                grid.Columns[^1].HeaderStyle = lastHeaderStyle;
            }
            grid.SelectionChanged+=(_,_)=>{
                if(grid.SelectedItem is ReferenceRow row)
                {
                    selectedReferenceRow=row;selectedReferenceColumns=state.Columns;selectedReferenceOrigin=current;
#if ADMIN
                    OnAdminRowSelected(row);
#endif
                }
            };
            grid.MouseDoubleClick+=(_,_)=>{
                if(!liveMode || grid.SelectedItem is not ReferenceRow row)return;
#if ADMIN
                OnAdminRowActionLive(row,"راجع");
#else
                if(current=="M20") OpenRegisterRow(state,row);
#endif
            };
            grid.Sorting+=(_,e)=>{
                e.Handled=true;var index=grid.Columns.IndexOf(e.Column);var desc=e.Column.SortDirection==ListSortDirection.Ascending;
                var header=state.Columns[index];var numeric=new[]{"إجمالي","مبلغ","رصيد","سعر","تكلفة","صافي","كمية","عدد"}.Any(header.Contains);
                var rows=numeric?state.Visible.OrderBy(r=>NumericDisplayValue(r.Cells.ElementAtOrDefault(index)??"")).ToList():state.Visible.OrderBy(r=>r.Cells.ElementAtOrDefault(index),StringComparer.CurrentCulture).ToList();if(desc)rows.Reverse();
                state.Visible.Clear();foreach(var row in rows)state.Visible.Add(row);e.Column.SortDirection=desc?ListSortDirection.Descending:ListSortDirection.Ascending;
            };
            grid.MouseDoubleClick+=(_,_)=>{
                if(grid.SelectedItem is not ReferenceRow row)return;selectedReferenceRow=row;selectedReferenceColumns=state.Columns;selectedReferenceOrigin=current;
                if(row.Actions.FirstOrDefault() is { } action){var node=screen.GetProperty("layers").EnumerateArray().Single(n=>Text(n,"type")=="action"&&Number(n,"id")==action.Id);Act(node);}
#if ADMIN
                else OpenReferenceRow(state,row);
#else
                else if (!liveMode || current!="M20") OpenMerchantRow(state,row);
#endif
            };
            Canvas.SetLeft(grid,bounds.X);Canvas.SetTop(grid,bounds.Y);canvas.Children.Add(grid);state.Grid=grid;
            var headerH=grid.ColumnHeaderHeight>0?grid.ColumnHeaderHeight:28;
            var empty=new Border
            {
                Width=Math.Max(80,bounds.Width-4),Height=Math.Max(26,bounds.Height-headerH-4),
                Background=Brushes.White,IsHitTestVisible=false,
                Visibility=state.Visible.Count==0?Visibility.Visible:Visibility.Collapsed,
                Child=new TextBlock
                {
                    Text=state.All.Count==0?"لا توجد بيانات مسجلة بعد.":"لا توجد نتائج مطابقة للبحث أو التصفية.",FontFamily=arabic,FontSize=11,
                    Foreground=ColorBrush("#626774"),HorizontalAlignment=HorizontalAlignment.Center,
                    VerticalAlignment=VerticalAlignment.Center,FlowDirection=FlowDirection.RightToLeft
                }
            };
            Canvas.SetLeft(empty,bounds.X+2);Canvas.SetTop(empty,bounds.Y+headerH+2);
            canvas.Children.Add(empty);state.EmptyBanner=empty;
        }
    }

    void UpdateEmptyBanners()
    {
        foreach(var state in activeTables)
            if(state.EmptyBanner is { } empty)
            {
                if(empty.Child is TextBlock tb)
                    tb.Text=state.All.Count==0?"لا توجد بيانات مسجلة بعد.":"لا توجد نتائج مطابقة للبحث أو التصفية.";
                empty.Visibility=state.Visible.Count==0?Visibility.Visible:Visibility.Collapsed;
            }
    }

    Button? FindReferenceTableButton(int id)
    {
        foreach(var state in activeTables)
        {
            var row=state.Visible.FirstOrDefault(r=>r.Actions.Any(a=>a.Id==id));
            if(row==null||state.Grid==null)continue;
            state.Grid.ScrollIntoView(row);state.Grid.ApplyTemplate();state.Grid.UpdateLayout();
            var found=Descendants<Button>(state.Grid).FirstOrDefault(b=>b.Tag is int value && value==id);
            if(found!=null)return found;
        }
        return null;
    }

    void FilterReferenceTables(string query)
    {
        foreach(var state in activeTables){state.Visible.Clear();foreach(var row in state.All.Where(r=>query.Trim()==""||r.Cells.Any(c=>c.Contains(query.Trim(),StringComparison.OrdinalIgnoreCase))))state.Visible.Add(row);}
        UpdateEmptyBanners();
    }

    static decimal NumericDisplayValue(string value)
    {
        var part=System.Text.RegularExpressions.Regex.Match(value,@"[-+]?[0-9٠-٩][0-9٠-٩.,٬٫ ]*").Value.Replace("٬","").Replace(",","").Replace("٫",".").Replace(" ","");
        part=string.Concat(part.Select(c=>c>='٠'&&c<='٩'?(char)('0'+c-'٠'):c));
        return decimal.TryParse(part,System.Globalization.NumberStyles.Number,System.Globalization.CultureInfo.InvariantCulture,out var number)?number:0;
    }

    static int ResolveFilterColumn(TableState state, string label)
    {
        var exact = Array.FindIndex(state.Columns, c => c == label || c.Contains(label) || label.Contains(c));
        if (exact >= 0) return exact;
        var aliases = label switch
        {
            "المحافظة" => new[] { "المنطقة", "الفرع", "المسار" },
            "الحالة" or "حالة المراجعة" or "حالة النشر" or "نتيجة الدفع" or "تصفية الحالة" => new[] { "حالة التنفيذ", "حالة النشر", "حالة التفعيل", "الحالة" },
            "نوع الجهة" => new[] { "النوع" },
            "طريقة الراتب" => new[] { "نوع الأجر" },
            "الأولوية" => new[] { "المهلة", "الحالة" },
            "السبب" => new[] { "المشكلة", "التفاصيل" },
            "الجهة" => new[] { "الجهة", "المورد" },
            "المخزن" or "كل المخازن" => new[] { "المخزن", "الفرع" },
            _ => Array.Empty<string>()
        };
        foreach (var alias in aliases)
        {
            var idx = Array.FindIndex(state.Columns, c => c == alias || c.Contains(alias));
            if (idx >= 0) return idx;
        }
        return -1;
    }

    string[]? ReferenceChoiceOptions(string label)
    {
        if(activeTables.Count==0)return null;
        var state=activeTables[0];
        var index=ResolveFilterColumn(state,label);
        if(index<0)return null;
        var values=state.All.Select(r=>r.Cells.ElementAtOrDefault(index)??"").Where(v=>v!="");
        if(label=="المحافظة")
            values=values.Select(v=>v.Split('·')[0].Trim());
        return new[]{"الكل"}.Concat(values).Distinct().ToArray();
    }

    void ExportReferenceData()
    {
        var save=new Microsoft.Win32.SaveFileDialog {Title="تصدير بيانات القائمة الحالية",FileName=$"maqtoop-{role}-{current}.json",Filter="JSON|*.json"};
        if(save.ShowDialog(this)==true){System.IO.File.WriteAllText(save.FileName,JsonSerializer.Serialize(activeTables.Select(t=>new{columns=t.Columns,rows=t.Visible.Select(r=>r.Cells)}),new JsonSerializerOptions{WriteIndented=true}));activity.Text="تم تصدير بيانات القائمة الحالية.";}
    }

}
