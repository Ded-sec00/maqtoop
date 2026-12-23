using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    sealed class OrderInputError(string reason) : Exception(reason);
    sealed record DemoCatalogChoice(string Submission, int Revision, string Sku, int Option, string Label, bool CashOnDelivery);
    sealed record DemoOrder(string Id, string Amount, bool CashOnDelivery);

    void ShowLocalDemoOrders()
    {
        if (liveApi == null || liveGuard?.Capture() is not { } admin) return;
        var api = liveApi;
        var guard = liveGuard;
        var root = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 12) };
        status.Text="ابدأ بفتح الكتالوج بحساب عميل تجريبي. عمليات الدفع والتسليم هنا للتجربة فقط.";
        status.Margin=new Thickness(16,10,16,10);
        var layout=new DockPanel {FlowDirection=FlowDirection.RightToLeft};
        DockPanel.SetDock(status,Dock.Bottom);
        layout.Children.Add(status);
        layout.Children.Add(new ScrollViewer {Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        void Heading(string label)=>root.Children.Add(new TextBlock { Text=label, FontSize=16,FontWeight=FontWeights.Bold,Margin=new Thickness(0,12,0,8) });
        var dialog = new Window
        {
            Owner = this, Title = "الطلبات التجريبية", Width = 580, Height = 660, FontFamily = arabic,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = layout
        };

        T Field<T>(string label, T field) where T : Control
        {
            var caption=new TextBlock { Text = label, Margin = new Thickness(0, 4, 0, 2) };
            root.Children.Add(caption);
            caption.SetBinding(UIElement.VisibilityProperty,new System.Windows.Data.Binding("Visibility"){Source=field});
            System.Windows.Automation.AutomationProperties.SetName(field, label);
            field.Margin = new Thickness(0, 0, 0, 6);
            field.Padding = new Thickness(6);
            root.Children.Add(field);
            return field;
        }

        var busy = false;
        bool allocated=false, refundDue=false, pickedUp=false, delivered=false, remitted=false;
        var stages=new List<(Button Button,Func<bool> Available)>();
        System.Action? showFields=null;
        void UpdateSteps()
        {
            showFields?.Invoke();
            foreach(var (control,available) in stages)
                control.Visibility=available()?Visibility.Visible:Visibility.Collapsed;
        }
        dialog.Closing+=(_,e)=>{ if(busy && guard.IsCurrent(admin))e.Cancel=true; };
        void Action(string label, Func<bool> available, Func<Task> work)
        {
            var button = new Button { Content = label, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 2, 0, 8),
                HorizontalAlignment = HorizontalAlignment.Right, Background = ColorBrush("#e60022"), Foreground = Brushes.White };
            stages.Add((button,available));
            root.Children.Add(button);
            button.Click += async (_, _) =>
            {
                if (busy || !available() || !guard.IsCurrent(admin)) return;
                busy = true;
                status.Text = "جارٍ تنفيذ الخطوة…";
                root.IsEnabled=false;
                button.IsEnabled = false;
                try { await work(); }
                catch (Exception ex) { if (guard.IsCurrent(admin)) status.Text = ex is OrderInputError input ? input.Message : OperatorMessage.For(ex); }
                finally { busy = false; root.IsEnabled=true; button.IsEnabled = true; UpdateSteps();
                    if(button.Visibility==Visibility.Collapsed)
                    {
                        var next=stages.FirstOrDefault(stage=>stage.Available()).Button;
                        next?.BringIntoView();
                    } }
            };
        }

        Task<JsonObject> Send(Session actor, JsonObject values, params string[] path)
        {
            if (!guard.IsCurrent(admin)) throw new OrderInputError("انتهت جلسة الإدارة.");
            return api.SendJsonAsync(actor.Token, WriteIntent.New("POST", path, values));
        }
        Session? customer = null, courier = null;
        DemoOrder? order = null;
        JsonObject? assignment = null;
        string? attempt = null;
        Heading("١. حساب العميل");
        var customerLogin = Field("اسم حساب العميل", new TextBox { FlowDirection = FlowDirection.LeftToRight });
        var customerPassword = Field("كلمة مرور العميل", new PasswordBox { FlowDirection = FlowDirection.LeftToRight });
        var items = new ComboBox { DisplayMemberPath = nameof(DemoCatalogChoice.Label) };
        Action("فتح كتالوج العميل", ()=>order==null, async () =>
        {
            if (order != null) throw new OrderInputError("أعد فتح الأدوات لاستخدام حساب عميل آخر.");
            try
            {
                if (customer != null) await api.LogoutAsync(customer.Token);
                customer = await api.LoginAsync(customerLogin.Text.Trim(), customerPassword.Password);
                if (customer.Role != "customer") throw new OrderInputError("أدخل بيانات حساب عميل.");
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
        Heading("٢. اختيار المنتج والحجز");
        Field("الصنف وخيار الضمان", items);
        var address = Field("عنوان التجربة في صنعاء", new TextBox());
        var mode = Field("طريقة الدفع", new ComboBox());

        var distance = Field("مسافة الطريق التجريبية إلى فرع المطعم بالكيلومتر", new TextBox { FlowDirection = FlowDirection.LeftToRight });

        void UpdateDeliveryFields()
        {
            distance.Visibility=mode.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
        }
        mode.SelectionChanged+=(_,_)=>UpdateDeliveryFields();
        void UpdatePaymentMethods()
        {
            mode.ItemsSource=items.SelectedItem is DemoCatalogChoice { CashOnDelivery:true }
                ? new[] { "دفع مسبق تجريبي", "الدفع عند الاستلام للمطعم" }
                : new[] { "دفع مسبق تجريبي" };
            mode.SelectedIndex=0;
            mode.IsEnabled=items.SelectedItem is DemoCatalogChoice && order==null;
            distance.Clear();
            UpdateDeliveryFields();
        }
        items.SelectionChanged+=(_,_)=>UpdatePaymentMethods();
        UpdatePaymentMethods();
        Action("احسب السعر واحجز القطعة", ()=>order==null && items.SelectedItem!=null, async () =>
        {
            if(order!=null)throw new OrderInputError("لديك حجز قائم. أكمل الطلب الحالي قبل إنشاء طلب آخر.");
            if (customer?.Role != "customer" || items.SelectedItem is not DemoCatalogChoice choice)
                throw new OrderInputError("افتح الكتالوج واختر الصنف وخيار الضمان أولًا.");
            var cod = mode.SelectedIndex == 1;
            var km = 0m;
            if (string.IsNullOrWhiteSpace(address.Text)) throw new OrderInputError("أدخل عنوان التسليم أولًا.");
            string? branchId=null;
            if (cod)
            {
                if (!choice.CashOnDelivery || !decimal.TryParse(NormalizeDecimalInput(distance.Text), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out km) || km<0)
                    throw new OrderInputError("اختر صنف مطعم مؤهلًا وأدخل مسافة الطريق بالكيلومتر.");
                var published=await api.GetDraftAsync(admin.Session.Token,"admin",choice.Submission);
                if (!published.Published || published.Revision!=choice.Revision)
                    throw new OrderInputError("تغيّر العرض. افتح الكتالوج مجددًا واختر العرض الحالي.");
                branchId=published.BranchId;
            }
            var dest = await Send(customer, new() { ["city"] = "Sanaa", ["label"] = address.Text.Trim() }, "v1", "customer", "addresses");
            var addressId = dest["addressId"]!.ToString();
            if (cod)
                await Send(admin.Session, new() { ["addressId"] = addressId, ["branchId"] = branchId, ["roadKm"] = km,
                    ["evidenceRef"] = "مسافة تجربة محلية" }, "v1", "admin", "acceptance", "road-distance");
            var quoted = await Send(customer, new() { ["skuId"] = choice.Sku, ["submissionId"] = choice.Submission,
                ["publishedRevision"] = choice.Revision, ["optionIndex"] = choice.Option, ["quantity"] = 1,
                ["deliveryAddressId"] = addressId, ["paymentMethod"] = cod ? "cod" : "prepaid" }, "v1", "quotes");
            var id = quoted["quoteId"]!.ToString();
            await Send(customer, new(), "v1", "quotes", id, "checkout");
            order = new DemoOrder(id, quoted["amount"]!.ToString(), cod);
            items.IsEnabled=mode.IsEnabled=address.IsEnabled=distance.IsEnabled=false;
            status.Text = $"حُجزت القطعة للطلب {id} · {order.Amount} ر.ي";
        });
        Heading("٣. تأكيد الطلب والدفع التجريبي");
        Action("ابدأ الدفع أو أكّد الدفع عند الاستلام", ()=>order!=null && attempt==null && !allocated, async () =>
        {
            if (customer?.Role != "customer" || order == null) throw new OrderInputError("احجز قطعة أولًا.");
            if (order.CashOnDelivery)
            {
                await Send(customer, new(), "v1", "checkouts", order.Id, "confirm-cod");
                allocated=true;
                status.Text = $"تأكد الطلب {order.Id} والدفع عند الاستلام.";
            }
            else
            {
                if (attempt == null)
                {
                    var result = await Send(customer, new(), "v1", "checkouts", order.Id, "payment-attempts");
                    attempt = result["attemptId"]!.ToString();
                }
                status.Text = $"محاولة الدفع جاهزة للطلب {order.Id}. اختر تأكيد نجاح الدفع التجريبي.";
            }
            await RefreshAdminLiveAsync();
        });
        Action("تأكيد نجاح الدفع التجريبي", ()=>attempt!=null && !allocated && !refundDue, async () =>
        {
            if (attempt == null || order == null) throw new OrderInputError("ابدأ الدفع المسبق أولًا.");
            await Send(admin.Session, new(), "v1", "admin", "local-demo", "payment", attempt);
            var checkout = await api.GetJsonAsync(customer!.Token, ["v1", "checkouts", order.Id]);
            allocated=checkout["orderId"] != null;
            refundDue=!allocated;
            status.Text = checkout["orderId"] == null
                ? $"وصل المبلغ للطلب {order.Id} دون تخصيص. افتح خيار الاسترداد أدناه."
                : $"أُضيف الطلب {order.Id} إلى طلبات التاجر والإدارة.";
            await RefreshAdminLiveAsync();
        });
        Action("استرد الدفعة غير المخصصة", ()=>refundDue, async () =>
        {
            if (customer?.Role != "customer" || order == null) throw new OrderInputError("اختر طلبًا أولًا.");
            var checkout = await api.GetJsonAsync(customer.Token, ["v1", "checkouts", order.Id]);
            var receipt = checkout["receipts"]?.AsArray().OfType<JsonObject>().FirstOrDefault(r => r["fulfilled"]?.GetValue<bool>() == false);
            var receiptId = receipt?["receiptId"]?.ToString();
            if (receiptId == null) throw new OrderInputError("لا توجد دفعة غير مخصصة لهذا الطلب.");
            var refund = await Send(customer, new(), "v1", "checkouts", order.Id, "receipts", receiptId, "refunds");
            await Send(admin.Session, new(), "v1", "admin", "local-demo", "refund", refund["refundId"]!.ToString());
            refundDue=false;
            status.Text = $"ثُبّت استرداد الدفعة التجريبية للطلب {order.Id}.";
        });
        Heading("٤. الإسناد والاستلام والتسليم");
        var courierLogin = Field("اسم حساب المندوب", new TextBox { FlowDirection = FlowDirection.LeftToRight });
        var courierPassword = Field("كلمة مرور المندوب", new PasswordBox { FlowDirection = FlowDirection.LeftToRight });
        Action("أسند الطلب للمندوب", ()=>allocated && assignment==null, async () =>
        {
            if (order == null) throw new OrderInputError("أنشئ طلبًا أولًا.");
            try
            {
                if (courier != null) await api.LogoutAsync(courier.Token);
                courier = await api.LoginAsync(courierLogin.Text.Trim(), courierPassword.Password);
            }
            finally { courierPassword.Clear(); }
            if (courier.Role != "courier") throw new OrderInputError("أدخل بيانات حساب مندوب.");
            assignment = await api.SendJsonAsync(admin.Session.Token, CatalogIntents.AssignCourier(order.Id, courier.LoginName));
            status.Text = $"أُسند الطلب {order.Id}. يمكن الآن تسجيل الاستلام ثم التسليم.";
            await RefreshAdminLiveAsync();
        });
        foreach (var (kind, label, proof) in new[] { ("pickup", "استلم الطلب من التاجر", "pickupCode"), ("delivered", "سلّم الطلب للعميل", "deliveryCode") })
            Action(label, ()=>assignment!=null && !delivered && (kind=="pickup" ? !pickedUp : pickedUp), async () =>
            {
                if (courier?.Role != "courier" || order == null || assignment == null)
                    throw new OrderInputError("أسند الطلب إلى حساب مندوب أولًا.");
                await Send(courier, new() { ["kind"] = kind, ["proofToken"] = assignment[proof]!.ToString() },
                    "v1", "courier", "orders", order.Id, "handoffs");
                var actual = await api.GetJsonAsync(customer!.Token, ["v1", "orders", order.Id]);
                pickedUp=true;
                delivered=actual["delivered"]?.GetValue<bool>()==true;
                var cards = actual["warrantyCards"]?.AsArray();
                status.Text = $"طلب {order.Id} · {label} · بطاقات الضمان {cards?.Count ?? 0}";
                await RefreshAdminLiveAsync();
            });
        var serial = Field("تسلسل القطعة أو IMEI", new TextBox { FlowDirection = FlowDirection.LeftToRight });
        Action("سجّل تسلسل القطعة وافتح بطاقة الضمان", ()=>delivered, async () =>
        {
            if (order == null || customer?.Role != "customer") throw new OrderInputError("اختر طلب العميل أولًا.");
            var actual = await api.GetJsonAsync(customer.Token, ["v1", "orders", order.Id]);
            if (actual["delivered"]?.GetValue<bool>() != true)
                throw new OrderInputError("سجّل التسليم أولًا.");
            var card = actual["warrantyCards"]?.AsArray().OfType<JsonObject>().SingleOrDefault();
            if (card == null) throw new OrderInputError("لا توجد بطاقة لهذا الطلب.");
            if (card["status"]?.ToString() == "issued")
            {
                if(serial.Text.Trim().Length is <1 or >100)
                    throw new OrderInputError("أدخل الرقم التسلسلي للقطعة بحد أقصى 100 حرف.");
                var changed = await Send(admin.Session, new() { ["cardId"] = card["cardId"]!.ToString(),
                    ["serialNumber"] = serial.Text.Trim(), ["evidenceRef"] = $"تسليم تجريبي {order.Id}" },
                    "v1", "admin", "acceptance", "warranty-unit");
                var verified=await api.GetJsonAsync(customer.Token, ["v1", "orders", order.Id]);
                var saved=verified["warrantyCards"]?.AsArray().OfType<JsonObject>()
                    .SingleOrDefault(c=>c["cardId"]?.ToString()==card["cardId"]?.ToString());
                if(saved?["serialNumber"]?.ToString()!=serial.Text.Trim())
                    throw new OrderInputError("تعذر تأكيد الرقم التسلسلي. راجع البطاقة قبل المتابعة.");
                serial.IsReadOnly=true;
                status.Text=changed["status"]?.ToString()=="active" && saved["expiresAt"]!=null
                    ? $"بطاقة الضمان سارية للطلب {order.Id} بعد حفظ الرقم التسلسلي."
                    : "حُفظ الرقم التسلسلي. بانتظار استيفاء شروط بدء الضمان.";
                return;
            }
            status.Text = $"بطاقة ضمان الطلب {order.Id} · {(card["status"]?.ToString()=="active"?"سارية":"راجع حالة البطاقة")} · {card["activatedAt"]} – {card["expiresAt"]}";
        });
        Action("أثبت توريد نقد الطلب", ()=>delivered && order?.CashOnDelivery==true && !remitted, async () =>
        {
            if (order is not { CashOnDelivery: true }) throw new OrderInputError("اختر طلب دفع عند الاستلام.");
            var result = await Send(admin.Session, new(), "v1", "admin", "local-demo", "remit", order.Id);
            remitted=true;
            status.Text = $"أُثبت توريد {result["amount"]} ر.ي للطلب {order.Id}.";
            await RefreshAdminLiveAsync();
        });
        showFields=()=>{
            customerPassword.Visibility=order==null?Visibility.Visible:Visibility.Collapsed;
            customerLogin.IsReadOnly=order!=null;
            courierLogin.Visibility=courierPassword.Visibility=allocated && assignment==null?Visibility.Visible:Visibility.Collapsed;
            serial.Visibility=delivered?Visibility.Visible:Visibility.Collapsed;
        };
        UpdateSteps();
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
