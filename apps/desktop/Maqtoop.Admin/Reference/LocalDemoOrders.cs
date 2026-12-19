using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    sealed record DemoCatalogChoice(string Submission, int Revision, string Sku, int Option, string Label, bool CashOnDelivery);
    sealed record DemoOrder(string Id, string Amount, bool CashOnDelivery);

    void ShowLocalDemoOrders()
    {
        if (liveApi == null || liveGuard?.Capture() is not { } admin) return;
        var api = liveApi;
        var guard = liveGuard;
        var root = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 12) };
        root.Children.Add(status);
        var dialog = new Window
        {
            Owner = this, Title = "الطلبات التجريبية", Width = 580, Height = 660, FontFamily = arabic,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
        };

        T Field<T>(string label, T field) where T : Control
        {
            root.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 4, 0, 2) });
            System.Windows.Automation.AutomationProperties.SetName(field, label);
            field.Margin = new Thickness(0, 0, 0, 6);
            field.Padding = new Thickness(6);
            root.Children.Add(field);
            return field;
        }

        var busy = false;
        void Action(string label, Func<Task> work)
        {
            var button = new Button { Content = label, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 2, 0, 8),
                HorizontalAlignment = HorizontalAlignment.Right, Background = ColorBrush("#e60022"), Foreground = Brushes.White };
            root.Children.Add(button);
            button.Click += async (_, _) =>
            {
                if (busy || !guard.IsCurrent(admin)) return;
                busy = true;
                button.IsEnabled = false;
                try { await work(); }
                catch (Exception ex) { if (guard.IsCurrent(admin)) status.Text = ex.Message; }
                finally { busy = false; button.IsEnabled = true; }
            };
        }

        Task<JsonObject> Send(Session actor, JsonObject values, params string[] path)
        {
            if (!guard.IsCurrent(admin)) throw new InvalidOperationException("انتهت جلسة الإدارة.");
            return api.SendJsonAsync(actor.Token, WriteIntent.New("POST", path, values));
        }
        Session? customer = null, courier = null;
        DemoOrder? order = null;
        JsonObject? assignment = null;
        string? attempt = null;
        var customerLogin = Field("اسم حساب العميل", new TextBox { FlowDirection = FlowDirection.LeftToRight });
        var customerPassword = Field("كلمة مرور العميل", new PasswordBox { FlowDirection = FlowDirection.LeftToRight });
        var items = new ComboBox { DisplayMemberPath = nameof(DemoCatalogChoice.Label) };
        Action("فتح كتالوج العميل", async () =>
        {
            if (order != null) throw new InvalidOperationException("أعد فتح الأدوات لاستخدام حساب عميل آخر.");
            try
            {
                if (customer != null) await api.LogoutAsync(customer.Token);
                customer = await api.LoginAsync(customerLogin.Text.Trim(), customerPassword.Password);
                if (customer.Role != "customer") throw new InvalidOperationException("أدخل بيانات حساب عميل.");
                var response = await api.GetJsonAsync(customer.Token, ["v1", "catalog", "handsets"]);
                items.ItemsSource = response["items"]!.AsArray().OfType<JsonObject>().SelectMany(item =>
                    item["warrantyOptions"]!.AsArray().OfType<JsonObject>().Select(option => new DemoCatalogChoice(
                        item["submissionId"]!.ToString(), item["publishedRevision"]!.GetValue<int>(), item["skuId"]!.ToString(),
                        option["optionIndex"]!.GetValue<int>(),
                        $"{item["title"]} · ضمان {option["duration"]} {(option["unit"]?.ToString() switch { "year" => "سنة", "day" => "يوم", _ => "شهر" })} · {option["saleAmount"]} ر.ي",
                        item["codEligible"]?.GetValue<bool>() == true))).ToList();
                items.SelectedIndex = 0;
                status.Text = items.Items.Count == 0 ? "فعّل عرضًا معتمدًا من الكتالوج أولًا." : "اختر الصنف والضمان.";
            }
            finally { customerPassword.Clear(); }
        });
        Field("الصنف وخيار الضمان", items);
        var address = Field("عنوان التجربة في صنعاء", new TextBox());
        var mode = Field("طريقة الدفع", new ComboBox { ItemsSource = new[] { "دفع مسبق تجريبي", "الدفع عند الاستلام للمطعم" }, SelectedIndex = 0 });
        var branch = Field("رقم فرع المطعم عند الاستلام", new TextBox { FlowDirection = FlowDirection.LeftToRight });
        var distance = Field("مسافة الطريق التجريبية إلى فرع المطعم بالكيلومتر", new TextBox { FlowDirection = FlowDirection.LeftToRight });
        Action("احسب السعر واحجز القطعة", async () =>
        {
            if (order != null) throw new InvalidOperationException("أغلق الأدوات وافتحها لطلب تجربة جديد.");
            if (customer?.Role != "customer" || items.SelectedItem is not DemoCatalogChoice choice)
                throw new InvalidOperationException("افتح الكتالوج واختر الصنف وخيار الضمان أولًا.");
            var cod = mode.SelectedIndex == 1;
            var km = 0m;
            if (cod && (!choice.CashOnDelivery || !long.TryParse(branch.Text.Trim(), out var branchId) || branchId < 1 ||
                !decimal.TryParse(NormalizeDecimalInput(distance.Text), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out km)))
                throw new InvalidOperationException("اختر صنف مطعم مؤهلًا وأدخل رقم الفرع ومسافة الطريق.");
            var dest = await Send(customer, new() { ["city"] = "Sanaa", ["label"] = address.Text.Trim() }, "v1", "customer", "addresses");
            var addressId = dest["addressId"]!.ToString();
            if (cod)
                await Send(admin.Session, new() { ["addressId"] = addressId, ["branchId"] = branch.Text.Trim(), ["roadKm"] = km,
                    ["evidenceRef"] = "مسافة تجربة محلية" }, "v1", "admin", "acceptance", "road-distance");
            var quoted = await Send(customer, new() { ["skuId"] = choice.Sku, ["submissionId"] = choice.Submission,
                ["publishedRevision"] = choice.Revision, ["optionIndex"] = choice.Option, ["quantity"] = 1,
                ["deliveryAddressId"] = addressId, ["paymentMethod"] = cod ? "cod" : "prepaid" }, "v1", "quotes");
            var id = quoted["quoteId"]!.ToString();
            await Send(customer, new(), "v1", "quotes", id, "checkout");
            order = new DemoOrder(id, quoted["amount"]!.ToString(), cod);
            status.Text = $"حُجزت القطعة للطلب {id} · {order.Amount} ر.ي";
        });
        Action("ابدأ الدفع أو أكّد الدفع عند الاستلام", async () =>
        {
            if (customer?.Role != "customer" || order == null) throw new InvalidOperationException("احجز قطعة أولًا.");
            if (order.CashOnDelivery)
            {
                await Send(customer, new(), "v1", "checkouts", order.Id, "confirm-cod");
                status.Text = $"تأكد الطلب {order.Id} والدفع عند الاستلام.";
            }
            else
            {
                if (attempt == null)
                {
                    var result = await Send(customer, new(), "v1", "checkouts", order.Id, "payment-attempts");
                    attempt = result["attemptId"]!.ToString();
                }
                status.Text = $"محاولة الدفع جاهزة للطلب {order.Id}. أرسل إشعار المزود التجريبي.";
            }
            await RefreshAdminLiveAsync();
        });
        Action("أرسل إشعار نجاح الدفع التجريبي", async () =>
        {
            if (attempt == null || order == null) throw new InvalidOperationException("ابدأ الدفع المسبق أولًا.");
            await Send(admin.Session, new(), "v1", "admin", "local-demo", "payment", attempt);
            var checkout = await api.GetJsonAsync(customer!.Token, ["v1", "checkouts", order.Id]);
            status.Text = checkout["orderId"] == null
                ? $"وصل المبلغ للطلب {order.Id} دون تخصيص. افتح خيار الاسترداد أدناه."
                : $"أُضيف الطلب {order.Id} إلى طلبات التاجر والإدارة.";
            await RefreshAdminLiveAsync();
        });
        Action("استرد الدفعة غير المخصصة", async () =>
        {
            if (customer?.Role != "customer" || order == null) throw new InvalidOperationException("اختر طلبًا أولًا.");
            var checkout = await api.GetJsonAsync(customer.Token, ["v1", "checkouts", order.Id]);
            var receipt = checkout["receipts"]?.AsArray().OfType<JsonObject>().FirstOrDefault(r => r["fulfilled"]?.GetValue<bool>() == false);
            var receiptId = receipt?["receiptId"]?.ToString();
            if (receiptId == null) throw new InvalidOperationException("لا توجد دفعة غير مخصصة لهذا الطلب.");
            var refund = await Send(customer, new(), "v1", "checkouts", order.Id, "receipts", receiptId, "refunds");
            await Send(admin.Session, new(), "v1", "admin", "local-demo", "refund", refund["refundId"]!.ToString());
            status.Text = $"ثُبّت استرداد الدفعة التجريبية للطلب {order.Id}.";
        });
        var courierLogin = Field("اسم حساب المندوب", new TextBox { FlowDirection = FlowDirection.LeftToRight });
        var courierPassword = Field("كلمة مرور المندوب", new PasswordBox { FlowDirection = FlowDirection.LeftToRight });
        Action("أسند الطلب للمندوب", async () =>
        {
            if (order == null) throw new InvalidOperationException("أنشئ طلبًا أولًا.");
            try
            {
                if (courier != null) await api.LogoutAsync(courier.Token);
                courier = await api.LoginAsync(courierLogin.Text.Trim(), courierPassword.Password);
            }
            finally { courierPassword.Clear(); }
            if (courier.Role != "courier") throw new InvalidOperationException("أدخل بيانات حساب مندوب.");
            assignment = await api.SendJsonAsync(admin.Session.Token, CatalogIntents.AssignCourier(order.Id, courier.LoginName));
            status.Text = $"أُسند الطلب {order.Id}. يمكن الآن تسجيل الاستلام ثم التسليم.";
            await RefreshAdminLiveAsync();
        });
        foreach (var (kind, label, proof) in new[] { ("pickup", "استلم الطلب من التاجر", "pickupCode"), ("delivered", "سلّم الطلب للعميل", "deliveryCode") })
            Action(label, async () =>
            {
                if (courier?.Role != "courier" || order == null || assignment == null)
                    throw new InvalidOperationException("أسند الطلب إلى حساب مندوب أولًا.");
                await Send(courier, new() { ["kind"] = kind, ["proofToken"] = assignment[proof]!.ToString() },
                    "v1", "courier", "orders", order.Id, "handoffs");
                var actual = await api.GetJsonAsync(customer!.Token, ["v1", "orders", order.Id]);
                var cards = actual["warrantyCards"]?.AsArray();
                status.Text = $"طلب {order.Id} · {label} · بطاقات الضمان {cards?.Count ?? 0}";
                await RefreshAdminLiveAsync();
            });
        var serial = Field("تسلسل القطعة أو IMEI", new TextBox { FlowDirection = FlowDirection.LeftToRight });
        Action("سجّل تسلسل القطعة وافتح بطاقة الضمان", async () =>
        {
            if (order == null || customer?.Role != "customer") throw new InvalidOperationException("اختر طلب العميل أولًا.");
            var actual = await api.GetJsonAsync(customer.Token, ["v1", "orders", order.Id]);
            if (actual["delivered"]?.GetValue<bool>() != true)
                throw new InvalidOperationException("سجّل التسليم أولًا.");
            var card = actual["warrantyCards"]?.AsArray().OfType<JsonObject>().SingleOrDefault();
            if (card == null) throw new InvalidOperationException("لا توجد بطاقة لهذا الطلب.");
            if (card["status"]?.ToString() == "issued")
            {
                var changed = await Send(admin.Session, new() { ["cardId"] = card["cardId"]!.ToString(),
                    ["serialNumber"] = serial.Text.Trim(), ["evidenceRef"] = $"تسليم تجريبي {order.Id}" },
                    "v1", "admin", "acceptance", "warranty-unit");
                status.Text = $"بطاقة ضمان الطلب {order.Id} · {changed["status"]}";
                return;
            }
            status.Text = $"بطاقة ضمان الطلب {order.Id} · {card["status"]} · {card["activatedAt"]} – {card["expiresAt"]}";
        });
        Action("أثبت توريد نقد الطلب", async () =>
        {
            if (order is not { CashOnDelivery: true }) throw new InvalidOperationException("اختر طلب دفع عند الاستلام.");
            var result = await Send(admin.Session, new(), "v1", "admin", "local-demo", "remit", order.Id);
            status.Text = $"أُثبت توريد {result["amount"]} ر.ي للطلب {order.Id}.";
            await RefreshAdminLiveAsync();
        });
        dialog.Closed += async (_, _) =>
        {
            customerPassword.Clear();
            courierPassword.Clear();
            foreach (var actor in new[] { customer, courier }.OfType<Session>())
            {
                try { await api.LogoutAsync(actor.Token); } catch (ApiException) { } catch (ObjectDisposedException) { }
            }
        };
        ShowReferenceDialog(dialog);
    }
}
