using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Maqtoop.Admin;
using Maqtoop.Merchant;

namespace Maqtoop.Desktop.Tests;

internal static class SignInWindowTests
{
    static IEnumerable<T> Visible<T>(DependencyObject parent) where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var item = VisualTreeHelper.GetChild(parent, i);
            if (item is T control && control.IsVisible) yield return control;
            foreach (var child in Visible<T>(item)) yield return child;
        }
    }

    internal static async Task Run()
    {
        foreach (var role in new[] { "admin", "merchant" })
        {
            await Program.Test(role + "-sign-in-layout-and-validation", "native", async () =>
            {
                var endpoint = new Uri("http://127.0.0.1:1");
                using var probe = role == "admin" ? (IDisposable)new AdminInterfaceProbe(endpoint) : new MerchantInterfaceProbe(endpoint);
                var window = probe is AdminInterfaceProbe admin ? admin.Window : ((MerchantInterfaceProbe)probe).Window;

                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Program.Check(window.WindowState == WindowState.Maximized);
                window.WindowState = WindowState.Normal;
                foreach (var width in new[] { 1050, 570 })
                {
                    window.Width = width;
                    window.Height = 540;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var submit = Visible<Button>(window).Single(b => AutomationProperties.GetName(b) == "دخول");
                    var account = Visible<TextBox>(window).Single();
                    var password = Visible<PasswordBox>(window).Single();
                    Program.Step = $"layout-{width}";
                    Program.Check(Visible<TextBlock>(window).Any(t => t.Name == "RoleTitle") == (width >= 760));
                    var bounds = submit.TransformToAncestor(window).TransformBounds(new Rect(submit.RenderSize));
                    Program.Step = $"bounds-{width}-{bounds}-{submit.ActualHeight}-{window.ActualHeight}";
                    Program.Check(bounds.Left >= 0 && bounds.Top >= 0 && bounds.Right <= window.ActualWidth && bounds.Bottom <= window.ActualHeight);
                    Program.Step = "account-required"; account.Clear();
                    submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Check(Visible<TextBlock>(window).Any(t => t.Text == "أدخل اسم الحساب."));
                    Program.Step = "password-required"; account.Text = "layout-check";
                    submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Check(Visible<TextBlock>(window).Any(t => t.Text == "أدخل كلمة المرور."));
                    Program.Check(password.Password.Length == 0);
                }
            });
        }
    }
}
