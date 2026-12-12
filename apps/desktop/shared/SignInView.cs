using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Maqtoop.Desktop;

internal partial class SignInView : UserControl
{
    bool passwordVisible;
    string rememberedAccount = "";

    public SignInView(string role, ImageSource eye, ImageSource accountIcon,
        Func<string, string, Task<string?>> authenticate, Func<Task>? configure)
    {
        InitializeComponent();
        var admin = role == "admin";
        Workspace.Text = admin ? "مقطوب  /  الإدارة" : "مقطوب  /  التاجر";
        RoleTitle.Text = admin ? "مساحة الإدارة" : "مساحة التاجر";
        Introduction.Text = admin ? "ادخل بحساب الموظف للوصول إلى لوحة الإدارة." : "ادخل بحساب التاجر لإدارة منتجاتك وطلبات فروعك.";
        AccountLabel.Text = admin ? "حساب الموظف" : "اسم الحساب";
        AutomationProperties.SetName(Account, AccountLabel.Text);
        RevealEye.Source = eye;
        if (!admin)
            ConfigureMerchantAppearance(accountIcon);
        SizeChanged += (_, _) => ArrangeColumns(admin);
        ArrangeColumns(admin);
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { ClearPassword(); Account.Text = rememberedAccount; SetMessage(""); }
            else if (admin) Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) Account.Focus(); }));
        };
        SetPasswordVisibility(false);
        Reveal.Click += (_, _) =>
        {
            SetPasswordVisibility(!passwordVisible);
            Password.Focus();
        };
        Password.PasswordChanged += (_, _) =>
        {
            if (passwordVisible) RevealedPassword.Text = Password.Password;
        };
        if (configure == null) Connection.Visibility = ConnectionDivider.Visibility = Visibility.Collapsed;
        else Connection.Click += async (_, _) =>
        {
            ClearPassword();
            await configure();
        };
        Submit.Click += async (_, _) =>
        {
            if (!Submit.IsEnabled) return;
            if (string.IsNullOrWhiteSpace(Account.Text)) { SetMessage("أدخل اسم الحساب."); Account.Focus(); return; }
            if (Password.Password.Length == 0) { SetMessage("أدخل كلمة المرور."); Password.Focus(); return; }
            var account = Account.Text.Trim();
            var secret = Password.Password;
            ClearPassword();
            Submit.IsEnabled = Connection.IsEnabled = Account.IsEnabled = Password.IsEnabled = Reveal.IsEnabled = false;
            Submit.Content = "جارٍ تسجيل الدخول…";
            SetMessage("");
            try
            {
                var error = await authenticate(account, secret);
                if (error == null && RememberAccount.IsChecked == true)
                    Account.Text = rememberedAccount = account;
                SetMessage(error ?? "");
            }
            finally
            {
                Submit.IsEnabled = Connection.IsEnabled = Account.IsEnabled = Password.IsEnabled = Reveal.IsEnabled = true;
                Submit.Content = "تسجيل الدخول";
                if (IsVisible) Password.Focus();
            }
        };
    }

    void ConfigureMerchantAppearance(ImageSource accountIcon)
    {
        MerchantFrame.Visibility = MerchantOptions.Visibility = MerchantFooter.Visibility = Visibility.Visible;
        BrandCaption.Visibility = BrandPattern.Visibility = AccountIcon.Visibility = Visibility.Visible;
        AccountIcon.Source = accountIcon;
        AccountHint.Visibility = Visibility.Visible;
        Account.TextChanged += (_, _) => AccountHint.Visibility =
            Account.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        RememberAccount.Unchecked += (_, _) => rememberedAccount = "";
        ForgotPassword.Click += (_, _) => SetMessage("تواصل مع إدارة مقطوب للمساعدة في استعادة الوصول إلى حسابك.");

        // The account stays in memory until this window is closed. Passwords and sessions are never remembered here.
        LayoutRoot.SizeChanged += (_, _) => LayoutRoot.Clip = new RectangleGeometry(
            new Rect(LayoutRoot.RenderSize), 18, 18);
        BrandPanel.Background = new RadialGradientBrush
        {
            Center = new Point(0.88, 0.12), GradientOrigin = new Point(0.88, 0.12),
            RadiusX = 0.67, RadiusY = 0.61,
            GradientStops = new GradientStopCollection
            {
                new(Color.FromRgb(53, 23, 31), 0),
                new(Color.FromRgb(21, 24, 31), 0.82),
                new(Color.FromRgb(18, 21, 28), 1)
            }
        };
        FormCard.Background = Brushes.White;
        FontSize = 14;
        FormCard.BorderThickness = new Thickness(0);
        FormCard.CornerRadius = new CornerRadius(0);
        RoleTitle.Foreground = Brushes.White;
        Workspace.Foreground = new SolidColorBrush(Color.FromRgb(204, 0, 32));
        Workspace.FontSize = 15;
        Workspace.Margin = new Thickness(0, 0, 0, 6);
        Heading.FontSize = 30;
        Introduction.Margin = new Thickness(0, 5, 0, 17);
        Account.TextAlignment = TextAlignment.Right;
        Password.FlowDirection = FlowDirection.RightToLeft;
        RevealedPassword.TextAlignment = TextAlignment.Right;
        Submit.FontSize = 18;
        Submit.MinHeight = 46;
    }

    void ArrangeColumns(bool admin)
    {
        var wide = ActualWidth >= (admin ? 924 : 808);
        CardHost.MaxWidth = wide ? admin ? 1040 : Math.Min(1080, ActualWidth * 0.72) : 460;
        FormColumn.Width = wide && admin ? new GridLength(430) : new GridLength(1, GridUnitType.Star);
        GapColumn.Width = new GridLength(wide && admin ? 80 : 0);
        BrandColumn.Width = new GridLength(wide ? 1 : 0, GridUnitType.Star);
        Grid.SetColumn(BrandPanel, wide ? 2 : 0);
        Grid.SetRow(FormCard, !wide && admin ? 1 : 0);
        BrandPanel.Visibility = wide || admin ? Visibility.Visible : Visibility.Collapsed;
        BrandPanel.Padding = !admin ? new Thickness(0) : wide ? new Thickness(30) : new Thickness(16, 4, 16, 16);
        BrandContent.Orientation = wide ? Orientation.Vertical : Orientation.Horizontal;
        HeroMark.Width = wide ? 168 : 104;
        HeroMark.Height = wide ? 76 : 44;
        RoleTitle.Margin = wide ? new Thickness(0, 14, 0, 0) : new Thickness(10, 0, 0, 0);
        RoleTitle.VerticalAlignment = VerticalAlignment.Center;
        RoleTitle.FontSize = wide ? 28 : 20;
        FormCard.Padding = new Thickness(wide ? admin ? 28 : 34 : 22);
        if (!admin)
        {
            FormCard.Padding = wide ? new Thickness(34, 24, 34, 24) : new Thickness(22);
            BrandPanel.VerticalAlignment = VerticalAlignment.Stretch;
            FormCard.VerticalAlignment = VerticalAlignment.Stretch;
            HeroMark.HorizontalAlignment = HorizontalAlignment.Center;
            HeroMark.Width = 162;
            HeroMark.Height = 76;
            RoleTitle.TextAlignment = TextAlignment.Center;
            RoleTitle.FontSize = 31;
            RoleTitle.Margin = new Thickness(0, 30, 0, 0);
        }
    }

    void SetPasswordVisibility(bool visible)
    {
        passwordVisible = visible;
        RevealedPassword.Text = visible ? Password.Password : "";
        RevealedPassword.Visibility = RevealSlash.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        // Keep a single editable credential control so keyboard input and submit are consistent.
        Password.Foreground = visible ? Brushes.Transparent : Foreground;
        var label = visible ? "إخفاء كلمة المرور" : "إظهار كلمة المرور";
        Reveal.ToolTip = label;
        AutomationProperties.SetName(Reveal, label);
    }

    internal void SetMessage(string text)
    {
        Message.Text = text;
        Message.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void ClearPassword()
    {
        SetPasswordVisibility(false);
        Password.Clear();
    }
}
