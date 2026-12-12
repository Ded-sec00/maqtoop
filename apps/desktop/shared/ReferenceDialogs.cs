using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    bool liveActionPending;
    readonly List<Window> sessionDialogs = new();

    void CloseSessionDialogs()
    {
        foreach (var dialog in sessionDialogs.ToArray().Reverse())
        {
            // Deactivated can arrive inside WPF's modal close operation.
            if (dialog.Content is UIElement content) content.Visibility = Visibility.Hidden;
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (sessionDialogs.Contains(dialog) && dialog.IsVisible) dialog.Close();
            });
        }
    }

    async Task RunLiveActionAsync(Func<Task> action)
    {
        if (liveActionPending) return;
        liveActionPending = true;
        try { await action(); }
        finally { liveActionPending = false; }
    }

    static void AnimateDialogEntrance(Border surface)
    {
        var duration = TimeSpan.FromMilliseconds(140);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var offset = new TranslateTransform();
        surface.RenderTransform = offset;
        offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, duration)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        });
        surface.BeginAnimation(OpacityProperty, new DoubleAnimation(0.82, 1, duration)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        });
    }

    void ShowReferenceDialog(Window dialog, string? subtitle = null, FrameworkElement? badge = null, bool dimOwner = false, bool accountChrome = false)
    {
        var protectedDialog = liveMode && liveGuard?.Current != null;
        if (protectedDialog && liveGuard?.IsActive != true) return;
        var content = (UIElement)dialog.Content;
        dialog.Content = null;
        dialog.WindowStyle = WindowStyle.None;
        dialog.AllowsTransparency = true;
        dialog.Background = Brushes.Transparent;
        dialog.ResizeMode = ResizeMode.NoResize;
        dialog.ShowInTaskbar = false;
        dialog.MaxHeight = SystemParameters.WorkArea.Height - 24;
        dialog.MaxWidth = SystemParameters.WorkArea.Width - 24;
        dialog.FlowDirection = FlowDirection.LeftToRight;
        dialog.FontFamily = arabic;
        dialog.UseLayoutRounding = true;
        dialog.Resources.MergedDictionaries.Add(Resources.MergedDictionaries[0]);
        RenderOptions.SetBitmapScalingMode(dialog, BitmapScalingMode.HighQuality);

        var heading = new DockPanel { Margin = subtitle == null ? new Thickness(14, 8, 14, 8) : new Thickness(26, 20, 26, 18), LastChildFill = true };
        var close = new Button
        {
            Content = "×", FontSize = 19, Width = 34, Height = 34, Padding = new Thickness(0)
        };
        if (accountChrome)
        {
            var round = new FrameworkElementFactory(typeof(Border));
            round.SetValue(Border.CornerRadiusProperty, new CornerRadius(17));
            round.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            var glyph = new FrameworkElementFactory(typeof(ContentPresenter));
            glyph.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            glyph.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            round.AppendChild(glyph);
            close.Template = new ControlTemplate(typeof(Button)) { VisualTree = round };
        }
        AutomationProperties.SetName(close, "إغلاق النافذة");
        DockPanel.SetDock(close, subtitle == null ? Dock.Right : Dock.Left);
        close.Click += (_, _) => dialog.Close();
        heading.Children.Add(close);
        var title = new TextBlock
        {
            Text = dialog.Title, FontWeight = FontWeights.Bold, FontSize = subtitle == null ? 17 : 24,
            Foreground = ColorBrush("#171a20"), VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 10, 0)
        };
        if (subtitle == null) heading.Children.Add(title);
        else
        {
            heading.FlowDirection = FlowDirection.LeftToRight;
            if (badge != null)
            {
                DockPanel.SetDock(badge, Dock.Right);
                heading.Children.Add(badge);
            }
            close.Background = ColorBrush("#F0F3F7");
            close.Foreground = ColorBrush("#47566A");
            close.VerticalAlignment = VerticalAlignment.Center;
            var titles = new StackPanel { FlowDirection = FlowDirection.RightToLeft };
            titles.Children.Add(title);
            titles.Children.Add(new TextBlock
            {
                Text = subtitle, FontSize = 14, Foreground = ColorBrush("#59687E"),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 10, 0)
            });
            heading.Children.Add(titles);
        }

        var panel = new DockPanel { LastChildFill = true, FlowDirection = FlowDirection.RightToLeft };
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        var header = new Border
        {
            Background = accountChrome ? Brushes.White : ColorBrush("#fcfcfd"), BorderBrush = ColorBrush(accountChrome ? "#F1F5F9" : "#e7e8ec"),
            BorderThickness = new Thickness(0, 0, 0, 1), Child = heading
        };
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        panel.Children.Add(content is StackPanel ? new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false
        } : content);
        var surface = new Border
        {
            Background = Brushes.White, BorderBrush = ColorBrush(accountChrome ? "#E5E7EB" : "#e7e8ec"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(accountChrome ? 16 : subtitle == null ? 12 : 18),
            FlowDirection = FlowDirection.LeftToRight, Child = panel
        };
        // Border draws rounded corners but does not clip its child. Keep the header
        // and any scrolling body within the inside edge, including after resize.
        panel.SizeChanged += (_, args) =>
        {
            var size = args.NewSize;
            var radius = Math.Min(surface.CornerRadius.TopLeft - surface.BorderThickness.Left,
                Math.Min(size.Width, size.Height) / 2);
            panel.Clip = new RectangleGeometry(new Rect(size), radius, radius);
        };
        if (accountChrome)
        {
            surface.Margin = new Thickness(12);
            surface.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Colors.Black, Opacity = .18, BlurRadius = 20, ShadowDepth = 3, Direction = 270
            };
        }
        dialog.Content = surface;
        var owner = dialog.Owner;
        var previousFocus = Keyboard.FocusedElement;
        bool closing = false;
        dialog.Loaded += (_, _) =>
        {
            if (SystemParameters.ClientAreaAnimation) AnimateDialogEntrance(surface);
            if (!content.IsKeyboardFocusWithin) content.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        };
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !e.Handled)
            {
                e.Handled = true;
                dialog.Close();
            }
        };
        // These dialogs return their result through callbacks, so close can animate without changing it.
        dialog.Closing += (_, e) =>
        {
            if (closing || liveClosing || surface.Visibility != Visibility.Visible ||
                (protectedDialog && liveGuard?.IsActive != true) ||
                !SystemParameters.ClientAreaAnimation) return;
            e.Cancel = true;
            closing = true;
            surface.IsEnabled = false;
            surface.BeginAnimation(OpacityProperty, null);
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(90));
            fade.Completed += (_, _) => { if (dialog.IsVisible) dialog.Close(); };
            surface.BeginAnimation(OpacityProperty, fade);
        };
        var host = dimOwner ? owner?.Content as Panel : null;
        var shade = new Border { Background = ColorBrush(accountChrome ? "#66000000" : "#660F1724"), IsHitTestVisible = false };
        host?.Children.Add(shade);
        if (protectedDialog) sessionDialogs.Add(dialog);
        try { dialog.ShowDialog(); }
        finally { sessionDialogs.Remove(dialog); host?.Children.Remove(shade); }
        if (owner?.IsActive == true && previousFocus is UIElement { IsVisible: true } target)
            Keyboard.Focus(target);
    }

    bool ShowReferencePrompt(Window owner, string title, string message, string? acceptLabel = null)
    {
        bool confirmed = false;
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 16, 0, 0)
        };
        var confirm = new Button
        {
            Content = acceptLabel ?? "حسنًا", MinWidth = 82,
            Background = ColorBrush("#e60022"), Foreground = Brushes.White
        };
        var body = new DockPanel { Margin = new Thickness(18), LastChildFill = true };
        DockPanel.SetDock(buttons, Dock.Bottom);
        body.Children.Add(buttons);
        body.Children.Add(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }
        });
        var dialog = new Window
        {
            Owner = owner, Title = title, Content = body, Width = 460,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        if (acceptLabel != null)
        {
            var cancel = new Button { Content = "إلغاء", MinWidth = 82, Margin = new Thickness(0, 0, 8, 0) };
            cancel.Click += (_, _) => dialog.Close();
            buttons.Children.Add(cancel);
        }
        confirm.Click += (_, _) =>
        {
            confirmed = true;
            dialog.Close();
        };
        buttons.Children.Add(confirm);
        ShowReferenceDialog(dialog);
        return confirmed;
    }
}
