using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace Maqtoop.Desktop;

internal partial class SignInView
{
    static Color Tint(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    static SolidColorBrush Paint(string hex) => new(Tint(hex));
    static LinearGradientBrush Blend(string from, string to, double angle = 90) =>
        new(Tint(from), Tint(to), angle);
    static DropShadowEffect Shadow(double blur, double depth, double opacity, string color = "#302E29") =>
        new() { BlurRadius = blur, ShadowDepth = depth, Opacity = opacity, Direction = 300, Color = Tint(color) };

    // Stagger two rows, wrapping the second at the tile boundary. No live 3D scene while typing.
    static ImageBrush LogoPattern()
    {
        // Bake the cast shadow into the repeating tile once, alongside the lit relief.
        var tile = new DrawingVisual
        {
            Effect = new DropShadowEffect { Color = Colors.Black, Direction = 305, ShadowDepth = 9, BlurRadius = 8, Opacity = .95 }
        };
        using (var dc = tile.RenderOpen())
        {
            var stamp = LoginLogo3D.RaisedMark;
            dc.DrawImage(stamp, new Rect(24, 16, 320, 154));
            dc.DrawImage(stamp, new Rect(-160, 202, 320, 154));
            dc.DrawImage(stamp, new Rect(208, 202, 320, 154));
        }
        var texture = new RenderTargetBitmap(368, 372, 96, 96, PixelFormats.Pbgra32);
        texture.Render(tile);
        texture.Freeze();
        var brush = new ImageBrush(texture)
        {
            TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, 86, 87), Stretch = Stretch.Fill,
            Transform = new RotateTransform(-15)
        };
        brush.Freeze();
        return brush;
    }

    readonly Grid markHost = new() { FlowDirection = FlowDirection.LeftToRight };
    readonly Image mascot = new()
    {
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        FlowDirection = FlowDirection.LeftToRight, IsHitTestVisible = false, Stretch = Stretch.Uniform
    };

    // Limit software rendering to the login window while this screen is shown.
    System.Windows.Interop.RenderMode? previousMode;
    void SetLoginRenderer()
    {
        if (PresentationSource.FromVisual(this) is not System.Windows.Interop.HwndSource { CompositionTarget: { } target }) return;
        if (IsVisible)
        {
            previousMode ??= target.RenderMode;
            target.RenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        }
        else if (previousMode is { } mode)
        {
            target.RenderMode = mode;
            previousMode = null;
        }
    }

    void ConfigureLoginAppearance(ImageSource accountIcon, bool admin)
    {
        Background = Blend("#F8F8FC", "#DFDFE7", 33);
        FontSize = 16;
        MerchantFrame.Visibility = Visibility.Visible;
        MerchantFrame.Background = Blend("#FDFDFF", "#E0E1E8", 110);
        MerchantFrame.CornerRadius = new CornerRadius(24);
        MerchantFrame.BorderBrush = Blend("#FFFFFF", "#C9C9D2");
        MerchantFrame.BorderThickness = new Thickness(2);
        MerchantFrame.Effect = Shadow(40, 21, .43, "#282B37");
        LayoutRoot.Margin = new Thickness(2);
        LayoutRoot.SizeChanged += (_, _) => LayoutRoot.Clip =
            new RectangleGeometry(new Rect(LayoutRoot.RenderSize), 22, 22);
        BrandPanel.VerticalAlignment = VerticalAlignment.Stretch;
        BrandPanel.Background = new RadialGradientBrush(Tint("#343540"), Tint("#101016"))
        {
            Center = new Point(.72, .16), GradientOrigin = new Point(.72, .16), RadiusX = .96, RadiusY = .95
        };
        BrandPanel.Padding = new Thickness(0);
        BrandPattern.Visibility = Visibility.Visible;
        BrandPattern.FlowDirection = FlowDirection.LeftToRight;
        BrandPattern.Background = LogoPattern();
        RenderOptions.SetBitmapScalingMode(BrandPattern, BitmapScalingMode.HighQuality);
        BrandPattern.OpacityMask = new RadialGradientBrush
        {
            Center = new Point(.5, .48), GradientOrigin = new Point(.5, .48),
            RadiusX = .58, RadiusY = .48,
            GradientStops = new GradientStopCollection {
                new(Tint("#36FFFFFF"), 0), new(Tint("#65FFFFFF"), .48),
                new(Colors.White, .88) }
        };
        BrandContent.HorizontalAlignment = HorizontalAlignment.Center;
        HeroMark.HorizontalAlignment = HorizontalAlignment.Center;

        HeroMark.Source = LoginLogo3D.Source;
        BrandContent.Children.Remove(HeroMark);
        BrandContent.Children.Insert(0, markHost);
        markHost.Children.Add(new Image { Source = HeroMark.Source, Stretch = Stretch.Uniform,
            Effect = Shadow(11, 6, .94, "#030308"), IsHitTestVisible = false });
        markHost.Children.Add(HeroMark);
        HeroMark.Width = HeroMark.Height = double.NaN;
        HeroMark.HorizontalAlignment = HorizontalAlignment.Stretch;
        RenderOptions.SetBitmapScalingMode(HeroMark, BitmapScalingMode.HighQuality);
        var bird = new BitmapImage();
        bird.BeginInit();
        bird.DecodePixelHeight = 640;
        bird.UriSource = new Uri($"pack://application:,,,/{typeof(SignInView).Assembly.GetName().Name};component/Assets/Mascot.jpg");
        bird.CacheOption = BitmapCacheOption.OnLoad;
        bird.EndInit();
        bird.Freeze();
        mascot.Source = bird;
        mascot.Focusable = false;
        RenderOptions.SetBitmapScalingMode(mascot, BitmapScalingMode.HighQuality);
        // Keep the supplied JPEG untouched. Clip its black surround with the pose's outline in source pixels.
        var pathUri = new Uri($"pack://application:,,,/{typeof(SignInView).Assembly.GetName().Name};component/Assets/Mascot.path");
        using var reader = new System.IO.StreamReader(Application.GetResourceStream(pathUri).Stream);
        var silhouette = Geometry.Parse(reader.ReadToEnd());
        var scale = new ScaleTransform();
        mascot.Clip = new GeometryGroup { Children = { silhouette }, Transform = scale };
        if (admin)
        {
            mascot.SizeChanged += (_, _) => scale.ScaleX = scale.ScaleY = mascot.ActualHeight / 1280.0;
            ((Grid)BrandPanel.Child).Children.Add(mascot);
        }
        else
        {
            // Pose 11 grips the edge at y=1100 of 1150. Keep the fingertips outside the clipped panel.
            var grip = new TranslateTransform();
            mascot.SizeChanged += (_, _) =>
            {
                scale.ScaleX = scale.ScaleY = mascot.ActualHeight / 1150.0;
                grip.Y = mascot.ActualHeight * 50 / 1150.0 - 2;
            };
            mascot.RenderTransform = grip;
            mascot.HorizontalAlignment = HorizontalAlignment.Center;
            mascot.VerticalAlignment = VerticalAlignment.Bottom;
            var overlay = new Grid { IsHitTestVisible = false };
            overlay.ColumnDefinitions.Add(new ColumnDefinition());
            overlay.ColumnDefinitions.Add(new ColumnDefinition());
            var shadow = new Grid { Effect = Shadow(9, 3, .50, "#080910"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
            Grid.SetColumn(shadow, 1);
            shadow.Children.Add(mascot);
            overlay.Children.Add(shadow);
            CardHost.Children.Add(overlay);
        }
        Loaded += (_, _) => SetLoginRenderer();
        IsVisibleChanged += (_, _) => SetLoginRenderer();

        BrandContent.Children.Remove(RoleTitle);
        BrandContent.Children.Add(new Border {
            BorderBrush = Paint("#889599A2"), BorderThickness = new Thickness(0, 1, 0, 1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(14, 0, 14, 0), Child = RoleTitle
        });
        RoleTitle.TextAlignment = TextAlignment.Center;
        RoleTitle.Foreground = Brushes.White;
        FormCard.Background = Blend("#F9F9FD", "#E9E9F0", 120);
        FormCard.BorderBrush = Blend("#FFFFFF", "#DADAE2");
        FormCard.BorderThickness = new Thickness(2);
        // Keep the expensive shadow off the editable subtree.
        var cardShadow = new Border { CornerRadius = FormCard.CornerRadius, Background = Brushes.White,
            Effect = Shadow(15, 7, .45, "#30323D"), IsHitTestVisible = false };
        cardShadow.SetBinding(MarginProperty, new System.Windows.Data.Binding("Margin") { Source = FormCard });
        cardShadow.SetBinding(Grid.RowProperty, new System.Windows.Data.Binding { Source = FormCard, Path = new PropertyPath(Grid.RowProperty) });
        LayoutRoot.Children.Insert(LayoutRoot.Children.IndexOf(FormCard), cardShadow);
        var form = (StackPanel)FormCard.Child;
        var title = new Grid();
        var headingIndex = form.Children.IndexOf(Heading);
        form.Children.RemoveAt(headingIndex);
        form.Children.Insert(headingIndex, title);
        title.Children.Add(new TextBlock {
            Text = Heading.Text, FontSize = 29, FontWeight = FontWeights.Bold, Foreground = Paint("#4D171A20"),
            RenderTransform = new TranslateTransform(1, 2), IsHitTestVisible = false,
            Effect = new BlurEffect { Radius = 3 }
        });
        title.Children.Add(Heading);
        Workspace.Foreground = Foreground;
        Workspace.FontWeight = FontWeights.Normal;
        Workspace.Inlines.Clear();
        Workspace.Inlines.Add("مقطوب  ");
        var pen = new Image { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        pen.SetResourceReference(Image.SourceProperty, "Ref.i-edit");
        Workspace.Inlines.Add(new System.Windows.Documents.InlineUIContainer(new Border {
            Width = 16, Height = 16, Background = Paint("#DB2339"), OpacityMask = new VisualBrush(pen) { AutoLayoutContent = true }
        }) { BaselineAlignment = BaselineAlignment.Center });
        Workspace.Inlines.Add(admin ? "  الإدارة" : "  التاجر");
        Workspace.Margin = new Thickness(0, 0, 0, 3);
        Heading.FontSize = 29;
        Introduction.FontSize = 15;
        Introduction.Margin = new Thickness(0, -3, 0, 13);
        AccountLabel.FontWeight = PasswordLabel.FontWeight = FontWeights.Bold;
        AccountIcon.Source = accountIcon;
        AccountIcon.Visibility = AccountHint.Visibility = Visibility.Visible;
        if (admin) AccountHint.Text = AccountLabel.Text;
        Account.TextAlignment = RevealedPassword.TextAlignment = TextAlignment.Right;
        Account.TextChanged += (_, _) => AccountHint.Visibility =
            Account.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Password.FlowDirection = FlowDirection.LeftToRight;
        Password.HorizontalContentAlignment = HorizontalAlignment.Right;
        Reveal.Background = RevealedPassword.Background = Brushes.Transparent;
        foreach (var field in new[] { AccountFrame, PasswordFrame })
        {
            field.Background = new LinearGradientBrush
            {
                StartPoint = new Point(.5, 0), EndPoint = new Point(.5, 1),
                GradientStops = new GradientStopCollection {
                    new(Tint("#BABAC4"), 0), new(Tint("#DFDFE7"), .12),
                    new(Tint("#E7E7EE"), .48), new(Tint("#EFEFF6"), 1) }
            };
            field.BorderThickness = new Thickness(2);
            var rim = Blend("#C8C9D2", "#FFFFFF");
            field.BorderBrush = rim;
            field.IsKeyboardFocusWithinChanged += (_, _) =>
                field.BorderBrush = field.IsKeyboardFocusWithin ? Blend("#A6A8B6", "#FFFFFF") : rim;
        }
        PasswordFrame.Margin = new Thickness(0, 0, 0, 20);
        Submit.FontSize = 16;
        Submit.MinHeight = 46;
        Submit.Background = new LinearGradientBrush
        {
            StartPoint = new Point(.5, 0), EndPoint = new Point(.5, 1),
            GradientStops = new GradientStopCollection {
                new(Tint("#FF8B91"), 0), new(Tint("#F23340"), .08),
                new(Tint("#E61627"), .88), new(Tint("#C4111F"), 1) }
        };
        Submit.Effect = Shadow(11, 5, .45, "#6D2532");
        var pressStyle = new Style(typeof(Button), Submit.Style);
        var pressed = new Trigger { Property = Button.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(RenderTransformProperty, new TranslateTransform(0, 2)));
        pressStyle.Triggers.Add(pressed);
        Submit.Style = pressStyle;
        ConnectionDivider.Background = Paint("#CCCCD3");
        ConnectionDivider.Margin = new Thickness(0, 20, 0, 10);
        Connection.Background = Brushes.Transparent;
        Connection.Foreground = Paint("#42464E");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var gear = new Image { Width = 22, Height = 22, Margin = new Thickness(0, 0, 8, 0) };
        gear.SetResourceReference(Image.SourceProperty, "Ref.i-settings");
        row.Children.Add(gear);
        row.Children.Add(new TextBlock { Text = "إعداد الاتصال بالخادم", VerticalAlignment = VerticalAlignment.Center });
        Connection.Content = row;
        AutomationProperties.SetName(Connection, "إعداد الاتصال بالخادم");
        if (!admin)
        {
            MerchantOptions.Visibility = MerchantFooter.Visibility = Visibility.Visible;
            MerchantOptions.Margin = new Thickness(0, 0, 0, 10);
            MerchantFooter.FontSize = RememberAccount.FontSize = ForgotPassword.FontSize = 14;
            MerchantFooter.Margin = new Thickness(0, 8, 0, 0);
            ForgotPassword.Foreground = Paint("#AB142A");
            ConnectionDivider.Margin = new Thickness(0, 10, 0, 5);
            PasswordFrame.Margin = new Thickness(0, 0, 0, 6);
            AccountFrame.Margin = new Thickness(0, 0, 0, 9);
            Introduction.Margin = new Thickness(0, -3, 0, 9);
            AccountHint.FontSize = 14;
        }
    }

    void ArrangeLogin(bool admin)
    {
        var wide = ActualWidth >= 880;
        var compact = ActualHeight < 680 || ActualWidth < 1020;
        CardHost.MaxWidth = wide ? Math.Clamp(ActualWidth * .76, 940, 1180) : 490;
        CardHost.Margin = new Thickness(20, compact ? 14 : 32, 20, compact ? 22 : 32);
        FormColumn.Width = new GridLength(1, GridUnitType.Star);
        GapColumn.Width = new GridLength(0);
        BrandColumn.Width = new GridLength(wide ? 1 : 0, GridUnitType.Star);
        Grid.SetColumn(BrandPanel, wide ? 2 : 0);
        Grid.SetRow(FormCard, wide ? 0 : 1);
        FormCard.Margin = new Thickness(compact ? 14 : 26);
        FormCard.Padding = admin ? new Thickness(compact ? 18 : 28)
            : new Thickness(compact ? 18 : 28, compact ? 12 : 17, compact ? 18 : 28, compact ? 12 : 17);
        BrandContent.Orientation = wide ? Orientation.Vertical : Orientation.Horizontal;
        BrandContent.Margin = new Thickness(0, wide ? 13 : 14, 0, wide ? 0 : 14);
        markHost.Width = wide ? Math.Min(ActualWidth - 40, CardHost.MaxWidth) * .313 : 106;
        markHost.Height = markHost.Width * .48;
        RoleTitle.FontSize = wide ? 22 : 18;
        RoleTitle.VerticalAlignment = VerticalAlignment.Center;
        markHost.Margin = wide ? new Thickness(0, 0, 0, 7) : new Thickness(0, 0, 12, 0);
        RoleTitle.Margin = new Thickness(0);
        mascot.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        var panelWidth = Math.Min(ActualWidth - 40, CardHost.MaxWidth) / 2;
        mascot.Height = wide ? Math.Min(admin ? 298 : 182, panelWidth * (admin ? .62 : .36)) : 0;
        mascot.Margin = admin ? new Thickness(0, 48, 0, 0) : new Thickness(0);
        if (wide && !admin) BrandContent.Margin = new Thickness(0, 0, 0, Math.Max(64, markHost.Height - 70));
        BrandPattern.Opacity = wide ? .71 : .43;
    }
}
