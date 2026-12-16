using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    FrameworkElement BuildProductImagePicker()
    {
        var grid = new Grid { Background = ColorBrush("#F7F8FA"), AllowDrop = true };
        grid.Children.Add(new System.Windows.Shapes.Rectangle
        {
            RadiusX = 8, RadiusY = 8, Stroke = ColorBrush("#BDC7D5"), StrokeThickness = 1.2,
            StrokeDashArray = new DoubleCollection { 3, 2 }, IsHitTestVisible = false
        });
        var content = new StackPanel { FlowDirection = FlowDirection.RightToLeft };
        content.Children.Add(new Image { Source = ReferenceIcon("i-image", ColorBrush("#697A91")), Width = 32, Height = 32, Margin = new Thickness(0, 0, 0, 5) });
        content.Children.Add(new TextBlock { Text = "أرفق صورة المنتج", FontWeight = FontWeights.Bold, FontSize = 14, TextAlignment = TextAlignment.Center });
        content.Children.Add(new TextBlock { Text = "اسحب الصورة هنا أو تصفح من جهازك", FontSize = 11, Foreground = ColorBrush("#59687E"), TextAlignment = TextAlignment.Center });
        var browse = new Button { Content = content, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand };
        System.Windows.Automation.AutomationProperties.SetName(browse, "أرفق صورة المنتج");
        browse.Click += async (_, _) => await RunLiveActionAsync(PickAndUploadLiveImageAsync);
        grid.Children.Add(browse);
        grid.PreviewDragOver += (_, args) =>
        {
            args.Effects = args.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } ? DragDropEffects.Copy : DragDropEffects.None;
            args.Handled = true;
        };
        grid.PreviewDrop += async (_, args) =>
        {
            args.Handled = true;
            if (args.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files)
                await RunLiveActionAsync(() => UploadLiveProductImageAsync(files[0]));
        };
        return grid;
    }

    bool ShowProductNotice(string title, string subtitle, string body, string icon, string tone,
        string? note = null, string? acceptLabel = null)
    {
        var (ink, tint) = tone switch
        {
            "success" => ("#147648", "#DAF5E6"),
            "warning" => ("#926000", "#FFF0C8"),
            "info" => ("#215BA9", "#EAF2FF"),
            _ => ("#BC1638", "#FCE2E8")
        };
        var badge = new Border
        {
            Width = 39, Height = 39, CornerRadius = new CornerRadius(10), Background = ColorBrush(tint),
            Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new Image { Width = 22, Height = 22, Source = ReferenceIcon(icon, ColorBrush(ink)) }
        };
        var panel = new DockPanel();
        var dialog = new Window
        {
            Owner = this, Title = title, Content = panel, Width = 474,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var accepted = false;
        var confirm = ProductAction(acceptLabel ?? "حسنًا", true);
        confirm.IsDefault = true;
        confirm.Click += (_, _) => { accepted = true; dialog.Close(); };
        panel.Children.Add(ProductFooter(confirm, dialog, acceptLabel != null));

        var message = new StackPanel { Margin = new Thickness(20, 13, 20, 13) };
        var copy = new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = ColorBrush("#172033") };
        if (icon == "i-spark")
        {
            message.Children.Add(new Border
            {
                Background = ColorBrush("#F5F7FA"), BorderBrush = ColorBrush("#E60022"),
                BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12), Child = copy
            });
        }
        else message.Children.Add(copy);
        if (note != null)
        {
            message.Children.Add(new Border
            {
                Background = ColorBrush(tone == "success" ? "#FFF3D2" : "#EDF4FF"),
                CornerRadius = new CornerRadius(7), Padding = new Thickness(9),
                Margin = new Thickness(0, 9, 0, 0),
                Child = new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = ColorBrush("#394D68") }
            });
        }
        panel.Children.Add(new ScrollViewer { Content = message, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        ShowReferenceDialog(dialog, subtitle, badge, dimOwner: true);
        return accepted;
    }

    Button ProductAction(string label, bool primary) => new()
    {
        Content = label, Padding = new Thickness(13, 4, 13, 4), MinHeight = 34,
        FontWeight = FontWeights.SemiBold, Cursor = System.Windows.Input.Cursors.Hand,
        Background = primary ? ColorBrush("#E60022") : Brushes.White,
        Foreground = primary ? Brushes.White : ColorBrush("#394558")
    };

    Border ProductFooter(Button primary, Window dialog, bool showCancel = true)
    {
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttons.Children.Add(primary);
        if (showCancel)
        {
            var cancel = ProductAction("إلغاء", false);
            cancel.Margin = new Thickness(9, 0, 0, 0);
            cancel.Click += (_, _) => dialog.Close();
            buttons.Children.Add(cancel);
        }
        var footer = new Border
        {
            BorderBrush = ColorBrush("#E2E6EC"), BorderThickness = new Thickness(0, 1, 0, 0),
            Background = ColorBrush("#FCFCFD"), Padding = new Thickness(18, 10, 18, 12), Child = buttons
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        return footer;
    }
}
