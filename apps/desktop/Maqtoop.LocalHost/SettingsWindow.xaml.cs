using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace Maqtoop.LocalHost;

public partial class SettingsWindow : Window
{
    const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunValueName = "MaqtoopLocalHost";

    public SettingsWindow()
    {
        InitializeComponent();
        FontFamily = App.ReferenceFont;
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(440, Math.Max(320, workArea.Width - 24));
        MaxHeight = Math.Max(320, workArea.Height - 24);
        AutoStartCheck.IsChecked = IsAutoStartEnabled();
        SaveButton.Click += (_, _) => Save();
        CloseButton.Click += (_, _) => Close();
    }

    internal static bool IsAutoStartEnabled() => IsAutoStartValueMatching(ReadRunValue(), Environment.ProcessPath);

    internal static bool IsAutoStartValueMatching(string? rawValue, string? currentProcessPath)
    {
        if (string.IsNullOrWhiteSpace(rawValue) || string.IsNullOrWhiteSpace(currentProcessPath))
            return false;
        var trimmed = rawValue.Trim();
        string registeredExe;
        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            if (endQuote <= 1) return false;
            registeredExe = trimmed[1..endQuote];
        }
        else
        {
            var space = trimmed.IndexOf(' ');
            registeredExe = space > 0 ? trimmed[..space] : trimmed;
        }
        try
        {
            return string.Equals(Path.GetFullPath(registeredExe), Path.GetFullPath(currentProcessPath), StringComparison.OrdinalIgnoreCase)
                && File.Exists(registeredExe);
        }
        catch
        {
            return false;
        }
    }

    static string? ReadRunValue()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(RunValueName) as string;
        }
        catch
        {
            return null;
        }
    }

    void Save()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (AutoStartCheck.IsChecked == true)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exe))
                {
                    ErrorText.Text = "تعذر تحديد مسار التطبيق لحفظ بدء التشغيل التلقائي.";
                    ErrorText.Visibility = Visibility.Visible;
                    return;
                }
                key.SetValue(RunValueName, $"\"{exe}\" --minimized", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
            DialogResult = true;
            Close();
        }
        catch
        {
            ErrorText.Text = "تعذر تحديث إعداد بدء التشغيل لهذا المستخدم.";
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}
