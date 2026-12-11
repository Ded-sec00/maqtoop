using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Maqtoop.Desktop;

internal partial class SignInView : UserControl
{
    bool passwordVisible;

    public SignInView(string role, ImageSource eye, Func<string, string, Task<string?>> authenticate, Func<Task>? configure)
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
        {
            BrandPanel.Background = new SolidColorBrush(Color.FromRgb(23, 26, 32));
            RoleTitle.Foreground = Brushes.White;
        }
        SizeChanged += (_, _) => ArrangeColumns(admin);
        ArrangeColumns(admin);
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { ClearPassword(); Account.Clear(); SetMessage(""); }
            else Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) Account.Focus(); }));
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
            var secret = Password.Password;
            ClearPassword();
            Submit.IsEnabled = Connection.IsEnabled = Account.IsEnabled = Password.IsEnabled = Reveal.IsEnabled = false;
            Submit.Content = "جارٍ تسجيل الدخول…";
            SetMessage("");
            try { SetMessage(await authenticate(Account.Text.Trim(), secret) ?? ""); }
            finally
            {
                Submit.IsEnabled = Connection.IsEnabled = Account.IsEnabled = Password.IsEnabled = Reveal.IsEnabled = true;
                Submit.Content = "تسجيل الدخول";
                if (IsVisible) Password.Focus();
            }
        };
    }

    void ArrangeColumns(bool admin)
    {
        var wide = ActualWidth >= (admin ? 924 : 808);
        LayoutRoot.MaxWidth = wide ? admin ? 1040 : 960 : 460;
        FormColumn.Width = wide ? new GridLength(admin ? 430 : 460) : new GridLength(1, GridUnitType.Star);
        GapColumn.Width = new GridLength(wide ? admin ? 80 : 28 : 0);
        BrandColumn.Width = new GridLength(wide ? 1 : 0, GridUnitType.Star);
        Grid.SetColumn(BrandPanel, wide ? 2 : 0);
        Grid.SetRow(FormCard, !wide && admin ? 1 : 0);
        BrandPanel.Visibility = wide || admin ? Visibility.Visible : Visibility.Collapsed;
        BrandPanel.Padding = wide ? new Thickness(30) : new Thickness(16, 4, 16, 16);
        BrandContent.Orientation = wide ? Orientation.Vertical : Orientation.Horizontal;
        HeroMark.Width = wide ? 168 : 104;
        HeroMark.Height = wide ? 76 : 44;
        RoleTitle.Margin = wide ? new Thickness(0, 14, 0, 0) : new Thickness(10, 0, 0, 0);
        RoleTitle.VerticalAlignment = VerticalAlignment.Center;
        RoleTitle.FontSize = wide ? 28 : 20;
        FormCard.Padding = new Thickness(wide ? 28 : 22);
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
