using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;
using System.Globalization;
using System.Windows.Threading;
using Microsoft.Win32;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Merchant;
public sealed class StateLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => MerchantViewModel.StateLabel(value?.ToString() ?? "");
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
public partial class MainWindow : Window
{
    MerchantViewModel vm;
    readonly bool supplied;
    bool updating, closing, confirmClose, confirmReload;
    readonly Dictionary<string, TextBox> fields = new();
    public MerchantViewModel ViewModel => vm;
    public MainWindow(MerchantViewModel? viewModel = null) {
        InitializeComponent(); supplied = viewModel != null;
        vm = viewModel ?? CreateDefault(); updating = true; DataContext = vm; updating = false; vm.PropertyChanged += Changed;
        ApiUrlBox.Text = vm.Guard.Api.BaseUri.ToString();
        foreach (var (key,label) in new[] { ("brand","الماركة"),("model","الموديل"),("storageGb","السعة GB"),("ramGb","الذاكرة GB"),("color","اللون"),("suggestedTitle","عنوان المنتج المقترح"),("supplyAmount","سعر التوريد المقترح YER"),("initialQuantity","الكمية المقترحة"),("description","وصف المنتج — مطلوب"),("proposedWarranty","وصف الضمان بالنص الحر (اختياري)") }) {
            var panel = new StackPanel { Margin = new Thickness(0,6,12,8) }; panel.Children.Add(new TextBlock { Text = label });
            var text = new TextBox { MinHeight = 35, Margin = new Thickness(0,5,0,0), Tag = key, TextWrapping = TextWrapping.Wrap };
            if (key is "description" or "proposedWarranty") { text.AcceptsReturn = true; text.MinHeight = 80; }
            AutomationProperties.SetAutomationId(text, "merchant-field-" + key); text.TextChanged += FieldChanged; fields.Add(key,text); panel.Children.Add(text);
            if (key is "description" or "proposedWarranty") LongFieldsPanel.Children.Add(panel); else FieldsPanel.Children.Add(panel);
        }
        Deactivated += (_,_) => { PasswordBox.Clear(); if (!closing) vm.Suspend(); };
        Activated += async (_,_) => { if (!closing && vm.Guard.IsSuspended) await vm.ResumeAsync(); };
        StateChanged += (_,_) => { if (WindowState == WindowState.Minimized) { PasswordBox.Clear(); vm.LockSession(); } };
        SystemEvents.SessionSwitch += SessionSwitch;
        Closing += (_,_) => { closing = true; SystemEvents.SessionSwitch -= SessionSwitch; vm.PropertyChanged -= Changed; PasswordBox.Clear(); vm.Dispose(); };
        Refresh();
    }
    void SessionSwitch(object sender, SessionSwitchEventArgs e) {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff)
            Dispatcher.Invoke(() => { PasswordBox.Clear(); vm.LockSession(); });
    }
    static MerchantViewModel CreateDefault() {
        var raw = Environment.GetEnvironmentVariable("MAQTOOP_API_URL") ?? "http://127.0.0.1:3000";
        var valid = ValidUri(raw,out var uri);
        var model = new MerchantViewModel(CreateGuard(valid ? uri! : new Uri("http://127.0.0.1:3000")));
        if (!valid) model.ShowError("عنوان الخادم المحدد في الإعداد غير صالح. أدخل عنوان HTTPS أو عنوانًا محليًا ثم طبّق عنوان الاتصال.");
        return model;
    }
    static SessionGuard CreateGuard(Uri uri) {
        if (SynchronizationContext.Current == null) SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        return new SessionGuard(new CatalogApi(uri), "merchant");
    }
    static bool ValidUri(string value, out Uri? uri) => Uri.TryCreate(value, UriKind.Absolute,out uri) && (uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback) && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);
    void Changed(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName is not (nameof(MerchantViewModel.Content) or nameof(MerchantViewModel.SelectedWarrantyIndex))) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(Refresh); return; }
        Refresh();
    }
    void Refresh() {
        updating = true;
        try {
            CoverPanel.Visibility = vm.ProtectedVisible ? Visibility.Collapsed : Visibility.Visible;
            LoginPanel.Visibility = vm.Guard.Current == null ? Visibility.Visible : Visibility.Collapsed;
            ResumeButton.Visibility = vm.Guard.Current != null && !vm.ProtectedVisible ? Visibility.Visible : Visibility.Collapsed;
            CoverText.Text = vm.Guard.Current == null ? "سجل الدخول بحساب التاجر" : "البيانات محجوبة حتى التحقق من الصلاحية";
            ListPanel.Visibility = vm.EditorOpen ? Visibility.Collapsed : Visibility.Visible;
            EditorPanel.Visibility = vm.EditorOpen ? Visibility.Visible : Visibility.Collapsed;
            PendingNotice.Text = vm.HasPending ? "نتيجة العملية غير مؤكدة. أعد المحاولة بنفس العملية قبل أي تعديل أو تنقل." : vm.Conflict ? "تغيرت نسخة المسودة. أعد تحميل النسخة المحفوظة لمتابعة العمل." : vm.Dirty ? "تعديلات غير محفوظة — احفظ المسودة قبل إرسالها." : "";
            if (!vm.Guard.IsActive) { QueryBox.Clear(); BranchSearch.Clear(); StateBox.SelectedIndex = 0; confirmClose = confirmReload = false; }
            foreach (var (key,text) in fields) { var value = vm.Text(key); if (text.Text != value) text.Text = value; }
            if (WarrantyPicker.Items.Count != vm.WarrantyOptionCount) {
                WarrantyPicker.Items.Clear();
                for (var i = 1; i <= vm.WarrantyOptionCount; i++) WarrantyPicker.Items.Add($"خيار الضمان {i}");
            }
            WarrantyPicker.SelectedIndex = vm.SelectedWarrantyIndex;
        } finally { updating = false; }
    }
    void FieldChanged(object sender, TextChangedEventArgs e) { if (!updating && sender is TextBox t && t.Tag is string key) vm.SetField(key,t.Text); }
    void WarrantySelected(object sender, SelectionChangedEventArgs e) { if (!updating) vm.SelectWarrantyOption(WarrantyPicker.SelectedIndex); }
    void AddWarrantyClick(object sender, RoutedEventArgs e) => vm.AddWarrantyOption();
    void RemoveWarrantyClick(object sender, RoutedEventArgs e) => vm.RemoveWarrantyOption();
    async void LoginClick(object sender,RoutedEventArgs e) { var pass = PasswordBox.Password; PasswordBox.Clear(); await vm.LoginAsync(NameBox.Text,pass); }
    async void LogoutClick(object sender,RoutedEventArgs e) { PasswordBox.Clear(); await vm.LogoutAsync(); }
    void ConnectClick(object sender,RoutedEventArgs e) {
        if (supplied || vm.Guard.Current != null) return;
        if (!ValidUri(ApiUrlBox.Text,out var uri)) { MessageBox.Show(this,"أدخل عنوان HTTPS أو عنوان HTTP محليًا دون معلومات دخول أو استعلام.","الاتصال"); return; }
        vm.PropertyChanged -= Changed; vm.Dispose(); vm = new(CreateGuard(uri!)); DataContext = vm; vm.PropertyChanged += Changed; Refresh();
    }
    async void BranchesClick(object sender,RoutedEventArgs e) => await vm.LoadBranchesAsync(query: BranchSearch.Text);
    async void BranchMoreClick(object sender,RoutedEventArgs e) => await vm.LoadBranchesAsync(true);
    async void BranchSelected(object sender, SelectionChangedEventArgs e) { if (!updating && BranchList.SelectedItem is OptionItem b && b.Id != vm.SelectedBranch?.Id) await vm.SelectBranchAsync(b); }
    async void SearchClick(object sender,RoutedEventArgs e) { vm.Query = QueryBox.Text; vm.FilterState = (StateBox.SelectedItem as ComboBoxItem)?.Tag as string; await vm.LoadDraftsAsync(); }
    async void DraftMoreClick(object sender,RoutedEventArgs e) => await vm.LoadDraftsAsync(true);
    async void OpenClick(object sender,RoutedEventArgs e) { if (DraftList.SelectedItem is Draft d) await vm.OpenDraftAsync(d.Id); }
    async void DraftDoubleClick(object sender,MouseButtonEventArgs e) { if (DraftList.SelectedItem is Draft d) await vm.OpenDraftAsync(d.Id); }
    void NewClick(object sender,RoutedEventArgs e) => vm.NewDraft();
    void CloseClick(object sender,RoutedEventArgs e) { if (vm.Dirty && !confirmClose) { confirmClose = true; vm.ShowError("توجد تعديلات غير محفوظة. اضغط العودة مرة أخرى لتجاهلها."); return; } confirmClose = false; vm.CloseEditor(); }
    async void SaveClick(object sender,RoutedEventArgs e) => await vm.SaveAsync();
    async void SubmitClick(object sender,RoutedEventArgs e) => await vm.SubmitAsync();
    async void WithdrawClick(object sender,RoutedEventArgs e) => await vm.WithdrawAsync();
    async void RetryClick(object sender,RoutedEventArgs e) => await vm.RetryAsync();
    async void ReloadClick(object sender,RoutedEventArgs e) { if (!confirmReload) { confirmReload = true; vm.ShowError("اضغط إعادة التحميل مرة أخرى لتجاهل التعديلات المحلية وتحميل النسخة المحفوظة."); return; } confirmReload = false; await vm.ReloadAsync(); }
    void RemoveImageClick(object sender,RoutedEventArgs e) { if (sender is Button b && b.Tag is string id) vm.RemoveImage(id); }
    async void ResumeClick(object sender,RoutedEventArgs e) => await vm.ResumeAsync();
    async void UploadClick(object sender,RoutedEventArgs e) {
        if (!vm.BeginFileDialog()) return;
        byte[]? bytes = null; string? type = null; bool failed = false;
        try {
            var dialog = new OpenFileDialog { Title = "اختيار صورة خاصة", Filter = "PNG / JPEG|*.png;*.jpg;*.jpeg", Multiselect = false, CheckFileExists = true };
            if (dialog.ShowDialog(this) == true) {
                using var file = new FileStream(dialog.FileName,FileMode.Open,FileAccess.Read,FileShare.Read);
                if (file.Length <= 0 || file.Length > 5*1024*1024) throw new InvalidDataException();
                using var output = new MemoryStream(); var buffer = new byte[81920]; int n;
                while ((n = await file.ReadAsync(buffer)) > 0) { if (output.Length+n > 5*1024*1024) throw new InvalidDataException(); output.Write(buffer,0,n); }
                bytes = output.ToArray(); type = MerchantViewModel.DetectImageType(bytes); if (type == null) throw new InvalidDataException();
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { failed = true; }
        var allowed = await vm.EndFileDialogAsync();
        if (!allowed) { if (bytes != null) Array.Clear(bytes); return; }
        if (failed) vm.ShowError("اختر صورة PNG أو JPEG حتى 5 MiB.");
        else if (bytes != null && type != null) await vm.UploadAsync(bytes,type);
        if (bytes != null) Array.Clear(bytes);
    }
}
