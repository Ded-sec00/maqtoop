using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Maqtoop.Desktop;

/// <summary>WPF controls rendered from the owner's design geometry, never HTML.</summary>
public sealed partial class InterfaceWindow : Window
{
    readonly string role;
    readonly List<JsonElement> screens;
    readonly Canvas canvas = new() { Background = Brushes.White, FlowDirection = FlowDirection.LeftToRight };
    readonly Grid referenceViewport = new() {ClipToBounds=true,FlowDirection=FlowDirection.LeftToRight};
    const double SidebarStart = 939;
    const double ReferenceWidth = 1104;
    readonly Stack<string> history = new();
    readonly Dictionary<string, string> edits = new();
    readonly string assets = System.IO.Path.Combine(AppContext.BaseDirectory, "assets");
    readonly FontFamily arabic;
    readonly Dictionary<string, BitmapImage> imageCache = new();
    readonly Dictionary<string, List<Rect>> referenceFieldValues = new(StringComparer.Ordinal);
    string current = "";
    readonly List<TrialRecord> records = new();
    readonly TextBlock activity = new() { VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(10,0,10,0) };
    readonly ListBox savedRows = new() {MaxHeight=110,Visibility=Visibility.Collapsed,FlowDirection=FlowDirection.RightToLeft};
    sealed record TrialRecord(string Id,string Page,string Title,Dictionary<string,string> Values);

    public InterfaceWindow(string role) : this(role, startLive: false, apiUri: null)
    {
    }

    sealed record ScreenOption(string Id,string Name) { public string Title => $"{Id} · {Name}"; }

    void Navigate(string id,bool remember=true)
    {
        if (liveMode && !CanLiveNavigate(id))
        {
            // A temporary privacy lock must not replace the current workspace or its pending edits.
            if(liveGuard is { Current: not null, IsSuspended: true })
            {
                UpdateLivePrivacyCover();
                return;
            }
            id = role == "admin" ? "A01" : "M16";
        }
#if ADMIN
        if (liveMode && DeskTitles.ContainsKey(id))
        {
            flushPendingDraft?.Invoke();
            flushPendingDraft=null;
            if (deskBody != null && DeskTitles.ContainsKey(current)) deskOffsets[current] = deskBody.VerticalOffset;
            if (current != id && DeskGroups.Any(g => g.Pages.Contains(id)) && GroupFor(id).Name != expandedDesk)
                expandedDesk = null;
            if (remember && current != id && DeskTitles.ContainsKey(current)) history.Push(current);
            current = id;
            activeTables = new();
            selectedReferenceRow = null;
            canvas.Children.Clear();
            activity.Text = DeskTitles[id];
            MountDesk();
            return;
        }
#endif
        var layoutId = id;
#if !ADMIN
        layoutId = MerchantLayoutId(id);
#endif
        var screen=screens.FirstOrDefault(s=>s.GetProperty("id").GetString()==layoutId);
        if(screen.ValueKind==JsonValueKind.Undefined)return;
        var sameScreen = current == id;
        var savedScroll = sameScreen ? liveScrollViewer.VerticalOffset : 0;
        var focusedName = sameScreen && Keyboard.FocusedElement is FrameworkElement fe
            ? System.Windows.Automation.AutomationProperties.GetName(fe) : null;
        var animate = IsLoaded && IsVisible && SystemParameters.ClientAreaAnimation &&
            current.Length != 0 && current != id &&
            (!liveMode || (liveGuard?.IsActive == true && current is not ("A01" or "M16")));
        if(remember && current!="" && current!=id)history.Push(current);
        canvas.Children.Clear();
#if !ADMIN
        DetachMerchantSidebar();
        refreshDashboardSearch = null;
        noticeList = null;
#endif
        current=id;
        activity.Text=$"{id} · {screen.GetProperty("title").GetString()} · السجلات المحلية: {records.Count}";
        canvas.Width=screen.GetProperty("width").GetDouble();canvas.Height=screen.GetProperty("height").GetDouble();
        referenceViewport.Width=canvas.Width;referenceViewport.Height=canvas.Height-30;
        referenceFieldValues.Clear();
        foreach (var field in screen.GetProperty("layers").EnumerateArray().Where(n => Text(n, "kind") == "field"))
        {
            var label = Text(field, "label");
            if (!referenceFieldValues.TryGetValue(label, out var boxes))
                referenceFieldValues[label] = boxes = new List<Rect>();
            boxes.Add(Bounds(field.GetProperty("box")));
        }
        BeginReferenceScreen(screen);
#if !ADMIN
        if (liveMode && IsMerchantRegister(id))
        {
            foreach (var node in screen.GetProperty("layers").EnumerateArray()) AddLayer(node);
            RenderMerchantRegister(id);
        }
        else if (liveMode && IsTradePage(id))
        {
            foreach (var node in screen.GetProperty("layers").EnumerateArray()) AddLayer(node);
            RenderTradePage();
        }
        else
#endif
        if (!liveMode || HasLiveWorkspace(id))
        {
            if (!(liveMode && role == "merchant" && id is "M29" or "M33" or "M-notifications")) MountReferenceTables(screen);
            ApplyLiveTableOverride(screen);
            foreach (var node in screen.GetProperty("layers").EnumerateArray()) AddLayer(node);
            RenderLiveScreenOverlay();
        }
        else
        {
            foreach (var node in screen.GetProperty("layers").EnumerateArray())
            {
                var bounds = Bounds(node.GetProperty("box"));
                if (bounds.Left >= 926 || bounds.Bottom <= 68 ||
                    (bounds.Top < 60 && Text(node, "type") == "rect") ||
                    (Text(node, "type") == "text" && Text(node, "text") == Text(screen, "title")) ||
                    (id == "A12" && Text(node, "type") == "action" && Text(node, "label") == "حفظ حساب التاجر"))
                    AddLayer(node);
            }
            RenderUnavailableWorkspace();
        }
#if ADMIN
        if (liveMode && current == "A01")
        {
            var loginHint = new TextBlock
            {
                Text = "اتصل بخادم مقطوب، ثم استخدم حساب الموظف المخوّل لتسجيل الدخول.",
                FontFamily = arabic, FontSize = 13, Foreground = ColorBrush("#53586a"),
                FlowDirection = FlowDirection.RightToLeft, TextWrapping = TextWrapping.Wrap, Width = 325
            };
            Canvas.SetLeft(loginHint, 35);
            Canvas.SetTop(loginHint, 145);
            canvas.Children.Add(loginHint);
        }
        if (!liveMode || HasLiveWorkspace(id))
        {
            if(current=="A48")MountInternalChat();
            else MountAdminSupplementActions();
            MountAdminUploads();
        }
#endif
#if !ADMIN
        if (!liveMode || !IsMerchantRegister(current)) RestoreMerchantFilters();
        if (!liveMode) MountMerchantImport();
        if (liveMode)
        {
            MountTradeMenu();
            MountMerchantNoticesNavigation();
            FitMerchantSidebar(screen.GetProperty("height").GetDouble() - 30);
        }
#else
        ApplyDesktopFilters();
#endif
        if (referenceTabSelections.TryGetValue(current, out var tabSelection))
            UpdateReferenceTabIndicator(tabSelection, false);

        if (sameScreen)
        {
            liveScrollViewer.ScrollToVerticalOffset(savedScroll);
            if (!string.IsNullOrEmpty(focusedName))
            {
                var target = canvas.Children.OfType<Control>()
                    .FirstOrDefault(c => System.Windows.Automation.AutomationProperties.GetName(c) == focusedName);
                target?.Focus();
            }
        }
        else
        {
            liveScrollViewer.ScrollToVerticalOffset(0);
        }
        if (animate)
        {
            var transition = new Rectangle
            {
                Width = Math.Min(SidebarStart, canvas.Width),
                Height = Math.Max(0, canvas.Height - 64),
                Fill = Brushes.White,
                IsHitTestVisible = false,
                Opacity = 0
            };
            Canvas.SetTop(transition, 64);
            canvas.Children.Add(transition);
            transition.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(
                0.12, 0, TimeSpan.FromMilliseconds(110))
            {
                FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop
            });
        }
    }

    public int VerifyAndCapture(string output)
    {
        Directory.CreateDirectory(output);
        var count=0;
        foreach(var screen in screens)
        {
            var id=screen.GetProperty("id").GetString()!;
            Navigate(id,false);
            referenceViewport.Measure(new Size(referenceViewport.Width,referenceViewport.Height));
            referenceViewport.Arrange(new Rect(0,0,referenceViewport.Width,referenceViewport.Height));referenceViewport.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling(referenceViewport.Width),(int)Math.Ceiling(referenceViewport.Height),96,96,PixelFormats.Pbgra32);
            bitmap.Render(referenceViewport);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var file=File.Create(System.IO.Path.Combine(output,id+".png")))encoder.Save(file);
            if(!canvas.Children.OfType<TextBlock>().Any())throw new InvalidOperationException(id+": no native text");
            count++;
        }
        File.WriteAllText(System.IO.Path.Combine(output,"verification.json"),JsonSerializer.Serialize(new {role,screens=count,renderer="WPF",networkOperations=0}));
        var expected=role=="admin"?44:15;
        if(count!=expected)throw new InvalidOperationException($"Expected {expected} screens; rendered {count}.");
        return count;
    }

    void VerifySidebarTail(string output)
    {
        var originalWidth = Width;
        var originalHeight = Height;
        try
        {
            Height = 640;
            foreach (var testWidth in new[] { 850, 846, 847, 848, 849, 851, 852, 853, 854 })
            {
                Width = testWidth;
                UpdateLayout();
                var content = (FrameworkElement)Content;
                var width = (int)content.ActualWidth;
                var height = (int)content.ActualHeight;
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(content);
                Directory.CreateDirectory(output);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                if (testWidth == 850)
                    using (var file = File.Create(System.IO.Path.Combine(output, "sidebar-tall-window.png")))
                        encoder.Save(file);

                var sampleX = (int)(width * 0.92);
                var start = (int)(width * referenceViewport.Height / referenceViewport.Width) - 3;
                var sampleHeight = height - start - 2;
                var pixels = new byte[4 * sampleHeight];
                bitmap.CopyPixels(new Int32Rect(sampleX, start, 1, sampleHeight), pixels, 4, 0);
                for (var i = 0; i < pixels.Length; i += 4)
                {
                    // The Viewbox can composite an edge at a fractional pixel.
                    if (Math.Abs(pixels[i] - 42) > 1 || Math.Abs(pixels[i + 1] - 33) > 1 ||
                        Math.Abs(pixels[i + 2] - 32) > 1 || pixels[i + 3] != 255)
                        throw new InvalidOperationException($"Sidebar seam at y={start + i / 4}: #{pixels[i + 2]:X2}{pixels[i + 1]:X2}{pixels[i]:X2}");
                }
            }
        }
        finally
        {
            Width = originalWidth;
            Height = originalHeight;
            UpdateLayout();
        }
    }

    public void VerifyInteractions(string output)
    {
        var checks=0;
        ShowActivated=false;Show();UpdateLayout();
        Navigate(role=="admin"?"A02":"M16",false);
        canvas.Measure(new Size(canvas.Width,canvas.Height));canvas.Arrange(new Rect(0,0,canvas.Width,canvas.Height));canvas.UpdateLayout();
        var menuLabel=role=="admin"?"الطلبات والفواتير":"طلبات مقطوب";
        var physicalButton=canvas.Children.OfType<Button>().Single(b=>AutomationProperties.GetName(b)==menuLabel);
        physicalButton.ApplyTemplate();
        DependencyObject? hit=canvas.InputHitTest(new Point(Canvas.GetLeft(physicalButton)+physicalButton.Width/2,Canvas.GetTop(physicalButton)+physicalButton.Height/2)) as DependencyObject;
        while(hit!=null && hit!=physicalButton)hit=VisualTreeHelper.GetParent(hit);
        if(hit!=physicalButton)throw new InvalidOperationException("Sidebar button is covered or cannot receive pointer input");checks++;
        VerifySidebarTail(output);
        checks++;
        foreach(var screen in screens)
        {
            var id=Text(screen,"id");
            foreach(var route in screen.GetProperty("layers").EnumerateArray().Where(n=>Text(n,"behavior")=="route" && (!n.TryGetProperty("disabled",out var d)||!d.GetBoolean())))
            {
                Navigate(id,false);
                var button=canvas.Children.OfType<Button>().SingleOrDefault(b=>b.Tag is JsonElement n && Number(n,"id")==Number(route,"id"));
                button ??= FindReferenceTableButton((int)Number(route,"id"));
                if(button==null)throw new InvalidOperationException("Missing native action on "+id+": "+Number(route,"id"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(current!=Text(route,"target"))throw new InvalidOperationException("Navigation failed: "+id);
                checks++;
            }
        }
        Navigate(role=="admin"?"A05":"M37",false);
        var input=canvas.Children.OfType<TextBox>().FirstOrDefault();
        if(input!=null){input.Text="بيان تجربة محفوظ";var snapshot=edits.Values.ToList();if(!snapshot.Contains(input.Text))throw new InvalidOperationException("Edit not retained");checks++;}
        SaveTrial(current,"اختبار حفظ محلي",new(){{"البيان","سجل مصطنع"}});
        if(records.Count!=1||savedRows.Items.Count!=1)throw new InvalidOperationException("Trial record missing from state or native list");checks++;
        Exception? formFailure=null;
        ShowForm("اختبار نموذج فعلي",dialog=>
        {
            try {
                var input=Descendants<TextBox>(dialog).First();input.Text="1250";
                var submit=Descendants<Button>(dialog).Single(b=>Equals(b.Content,"معاينة البيانات"));
                submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(!Equals(submit.Content,"تأكيد الحفظ في التجربة"))throw new InvalidOperationException("Preview did not open");
                submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            } catch(Exception error) {formFailure=error;dialog.Close();}
        });
        if(formFailure!=null)throw formFailure;
        if(records.Count!=2||savedRows.Items.Count!=2)throw new InvalidOperationException("Native form did not save after preview and confirmation");checks+=2;
#if ADMIN
        checks+=VerifyAdminDataFlow();
#else
        checks+=VerifyMerchantFlows();
#endif
        checks+=VerifyReferenceBrand();
        checks+=VerifyDesktopFeatures(output);
        Directory.CreateDirectory(output);
        File.WriteAllText(System.IO.Path.Combine(output,"interactions.json"),JsonSerializer.Serialize(new{role,checks,success=true,scope="Native button events, input edits and local state; no server transactions"}));
    }

    void AddLayer(JsonElement n)
    {
#if !ADMIN
        if (liveMode)
        {
            var bounds = Bounds(n.GetProperty("box"));
            if (bounds.Left >= SidebarStart && bounds.Top is >= 35 and < 455) return;
            if (IsMerchantRegister(current) && bounds.Left < SidebarStart && (bounds.Top >= 68 || bounds.Width>1000 && Text(n,"color").StartsWith("rgba("))) return;
            if (IsTradePage(current) && bounds.Left < SidebarStart && bounds.Top >= 68) return;
            if (bounds.Left < SidebarStart &&
                ((current == "M17" && bounds.Right <= 378 && bounds.Top >= 195 && bounds.Bottom <= 328) ||
                 (current == "M31" && bounds.Top >= 320) ||
                 (current == "M39" && bounds.Top >= 186)))
                return;
        }

        if (liveMode && current is "M29" or "M33" or "M-notifications")
        {
            var bounds = Bounds(n.GetProperty("box"));
            if (bounds.Left < SidebarStart && bounds.Top >= 68) return;
        }
        if (liveMode && Bounds(n.GetProperty("box")) is var bellDot && bellDot.Left == 54 &&
            bellDot.Top == 41 && bellDot.Width == 7 && Text(n, "type") == "rect") return;
        if (liveMode && (IsMerchantRegister(current) || IsTradePage(current) || current is "M16" or "M29" or "M33" or "M37" or MerchantNoticesScreen))
        {
            var bounds = Bounds(n.GetProperty("box"));
            if (current == "M16" && bounds.Left >= 14 && bounds.Right <= 926 && bounds.Top >= 128)
                return;
            if (bounds.Left >= 845 && bounds.Right <= 926 && bounds.Top >= 35 && bounds.Bottom <= 64)
                return;
            if (bounds.Left >= 949 && bounds.Top >= 41 && bounds.Bottom <= 86)
                return;
            if (current == "M37" && bounds.Top > 150 && Text(n, "vectorIcon") == "i-down")
                return;
        }
#endif
        if(PlaceReferenceTable(n))return;
        var b=n.GetProperty("box").EnumerateArray().Select(v=>v.GetDouble()).ToArray();
        if(b[2]<=0||b[3]<=0)return;
        var liveDashboard = liveMode && current == (role == "admin" ? "A02" : "M16");
        if (liveDashboard && b[0] >= 14 && b[0] + b[2] <= 926 && b[1] >= 225 && b[1] < 357)
            return;
#if ADMIN
        if (liveMode && current == "A01" && b[0] >= 14 && b[0] + b[2] <= 383 && b[1] >= 128 && b[1] < 313)
            return;
#endif
        FrameworkElement element;
        switch(n.GetProperty("type").GetString())
        {
            case "rect":
                // Keep the page background out of the rail. At fractional Viewbox scales
                // two separately antialiased bottom edges otherwise reveal a light seam.
                if (b[0] == 1 && b[1] == 31 && b[2] == ReferenceWidth - 2 &&
                    b[3] == canvas.Height - 32 && Text(n,"color") == "rgb(246, 246, 249)")
                    b[2] = SidebarStart - b[0];
                var fill = liveMode && role == "merchant" && current == "M16" && b[0] == 1 && b[1] == 31 ? "#F8F9FB" : Text(n,"color");
#if !ADMIN
                if (current == MerchantNoticesScreen && b[0] == 949 && b[1] is >= 423 and < 424)
                    fill = "#20212A";
#endif
                element = new Border { Background=ColorBrush(fill),BorderBrush=ColorBrush(Text(n,"border")),
                    Opacity=n.TryGetProperty("opacity",out var opacity)?opacity.GetDouble():1,
                    BorderThickness=new Thickness(Number(n,"borderWidth")), CornerRadius=new CornerRadius(Math.Min(Number(n,"radius"),Math.Min(b[2],b[3])/2)) };
                if (n.TryGetProperty("shadow", out var shadow) && ColorBrush(Text(shadow, "color")) is SolidColorBrush shadowBrush)
                {
                    var x = Number(shadow, "offsetX");
                    var y = Number(shadow, "offsetY");
                    var color = shadowBrush.Color;
                    element.Effect = new DropShadowEffect
                    {
                        Color = Color.FromRgb(color.R, color.G, color.B),
                        Opacity = color.A / 255d,
                        BlurRadius = Number(shadow, "blur"),
                        ShadowDepth = Math.Sqrt(x * x + y * y),
                        Direction = (360 - Math.Atan2(y, x) * 180 / Math.PI) % 360,
                    };
                }
                break;
            case "image":
                if(n.TryGetProperty("vectorIcon",out var vectorIcon)){
                    element=new Image {Source=ReferenceIcon(vectorIcon.GetString()!,ColorBrush(Text(n,"color"))),Stretch=Stretch.Uniform,IsHitTestVisible=false};break;
                }
#if ADMIN
                if (liveMode && current == "A09" && b[0] < 900 && b[1] > 80 && b[2] >= 70 && b[3] >= 70)
                {
                    if (liveAdminImages.Count > 0)
                    {
                        var liveImg = new Image { Source = liveAdminImages[0], Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
                        RenderOptions.SetBitmapScalingMode(liveImg, BitmapScalingMode.HighQuality);
                        element = liveImg;
                        break;
                    }
                    element = new Border
                    {
                        Background = ColorBrush("#f6f6f8"), CornerRadius = new CornerRadius(8),
                        Child = new TextBlock
                        {
                            Text = "لا توجد صورة مرفقة", Foreground = ColorBrush("#626774"), FontFamily = arabic, FontSize = 11,
                            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                        }
                    };
                    break;
                }
#endif
#if !ADMIN
                if(current=="M37" && b[0]<395 && b[2]>200 && b[1]>150)
                {
                    if(merchantImage!=null)
                    {
                        var img = new Image {Source=merchantImage,Stretch=Stretch.Uniform,IsHitTestVisible=false};
                        if (liveMode)
                        {
                            var box = new Grid();
                            box.Children.Add(img);
                            var manageBtn = new Button
                            {
                                Content = $"إدارة الصور ({liveDraftImages.Count})",
                                FontFamily = arabic,
                                FontSize = 10,
                                FontWeight = FontWeights.SemiBold,
                                Padding = new Thickness(8, 3, 8, 3),
                                Margin = new Thickness(6),
                                Background = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
                                Foreground = ColorBrush("#171A20"),
                                BorderBrush = ColorBrush("#E7E8EC"),
                                BorderThickness = new Thickness(1),
                                HorizontalAlignment = HorizontalAlignment.Left,
                                VerticalAlignment = VerticalAlignment.Bottom,
                                Cursor = Cursors.Hand
                            };
                            AutomationProperties.SetName(manageBtn, "إدارة الصور");
                            manageBtn.Click += (_, _) => ShowMerchantPhotosAndDescription();
                            box.Children.Add(manageBtn);
                            AutomationProperties.SetName(img,"معاينة صورة المنتج");
                            if (liveDraftImages.Count < 10)
                            {
                                var add = new Button { Content="إضافة صورة", FontFamily=arabic, FontSize=11,
                                    HorizontalAlignment=HorizontalAlignment.Right, VerticalAlignment=VerticalAlignment.Bottom,
                                    Padding=new Thickness(8,3,8,3), Margin=new Thickness(6), Cursor=Cursors.Hand };
                                AutomationProperties.SetName(add,"إضافة صورة");
                                add.Click += (_,_) => _ = RunLiveActionAsync(PickAndUploadLiveImageAsync);
                                box.Children.Add(add);
                            }
                            element = box;
                            break;
                        }
                        element = img;
                        break;
                    }
                    if (liveMode)
                    {
                        element = BuildProductImagePicker();
                        break;
                    }
                    if(merchantProductAsset!=null)
                    {
                        var pPath=System.IO.Path.Combine(assets,merchantProductAsset);
                        if(File.Exists(pPath))
                        {
                            if(!imageCache.TryGetValue(merchantProductAsset,out var pImg))
                            {
                                pImg=new BitmapImage();pImg.BeginInit();pImg.UriSource=new Uri(pPath);pImg.CacheOption=BitmapCacheOption.OnLoad;pImg.EndInit();pImg.Freeze();imageCache[merchantProductAsset]=pImg;
                            }
                            element=new Image {Source=pImg,Stretch=Stretch.UniformToFill,IsHitTestVisible=false};break;
                        }
                    }
                }
#endif
                var assetName=Text(n,"asset");
                if(!imageCache.TryGetValue(assetName,out var image)) {
                    image = new BitmapImage();
                    image.BeginInit();image.UriSource=new Uri(System.IO.Path.Combine(assets,assetName));image.CacheOption=BitmapCacheOption.OnLoad;image.EndInit();image.Freeze();imageCache[assetName]=image;
                }
                element=new Image { Source=image,Stretch=Text(n,"fit")=="cover"?Stretch.UniformToFill:Stretch.Fill,IsHitTestVisible=false };
                break;
            case "text":
                var displayText=Text(n,"text");
                var center = new Point(b[0] + b[2] / 2, b[1] + b[3] / 2);
                if (referenceFieldValues.TryGetValue(displayText, out var fields) && fields.Any(box => box.Contains(center)))
                    return;
                var livePageLabel = liveMode && (current is "A08" or "M20") &&
                    activeTables.Count > 0 && displayText.Contains("سجلًا") && displayText.Contains(" من ");
                if (liveMode)
                {
                    var scrubbed = LiveScrubText(n, displayText, b);
                    if (scrubbed == null) return;
                    displayText = scrubbed;
                }
                if (livePageLabel)
                {
                    displayText = activeTables[0].PageSummary;
                    b[0] -= 100;
                    b[2] += 100;
                }
#if ADMIN
                displayText=AdminDisplayText(displayText);
#else
                displayText=MerchantDisplayText(n,displayText);
#endif
#if !ADMIN
                if(current=="M17" && b[0]<100 && b[1]>243 && b[1]<289 && displayText!=Text(n,"text"))
                {
                    b[2]=Math.Max(110,b[2]);
                    var extendedClip=new Rect(0,0,b[2],b[3]);
                    var totalLabel=new TextBlock {Text=displayText,FontFamily=arabic,FontSize=Number(n,"size"),
                        FontWeight=FontWeights.Bold,FlowDirection=FlowDirection.RightToLeft,TextAlignment=TextAlignment.Left,
                        Width=b[2],Height=b[3],Clip=new RectangleGeometry(extendedClip),IsHitTestVisible=false};
                    Canvas.SetLeft(totalLabel,b[0]);Canvas.SetTop(totalLabel,b[1]);canvas.Children.Add(totalLabel);
                    return;
                }
#endif
                var noWrap=b[3] < Number(n,"lineHeight")*1.9;
                var isRtl=Text(n,"direction")!="ltr";
                var isCenter=Text(n,"align")=="center";
                element=new TextBlock { Text=displayText, FontFamily=arabic,FontSize=Number(n,"size"),
                    Foreground=ColorBrush(Text(n,"color")),FontWeight=Number(n,"weight")>=600?FontWeights.Bold:FontWeights.Normal,
                    FlowDirection=isRtl?FlowDirection.RightToLeft:FlowDirection.LeftToRight,
                    TextAlignment=isCenter?TextAlignment.Center:isRtl?TextAlignment.Right:TextAlignment.Left,
                    TextWrapping=noWrap ? TextWrapping.NoWrap : TextWrapping.Wrap,
                    LineHeight=noWrap ? b[3] : Math.Max(1,Number(n,"lineHeight")),LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
                    IsHitTestVisible=false };
                if (livePageLabel)
                {
                    activeTables[0].PageLabel = (TextBlock)element;
                    AutomationProperties.SetName(element, "عدد نتائج القائمة");
                }
                if(noWrap)
                {
                    if(isCenter){b[0]-=2;b[2]+=4;}
                    else if(isRtl){b[0]-=4;b[2]+=4;}
                    else{b[2]+=4;}
                }
                break;
            case "action":
                var node=n.Clone();
                if(Text(node,"kind")=="field")
                {
#if ADMIN
                    var fieldLabel = Text(node, "fieldLabel");
                    if (liveMode && current == "A09" && IsReviewDisplayField(fieldLabel))
                    {
                        var reviewValue = new TextBlock
                        {
                            Text = ReviewFieldValue(fieldLabel),
                            FontFamily = arabic, FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
                            FlowDirection = FlowDirection.RightToLeft, Padding = new Thickness(7, 0, 0, 0),
                            TextWrapping = TextWrapping.Wrap
                        };
                        AutomationProperties.SetName(reviewValue, fieldLabel);
                        element = reviewValue;
                        break;
                    }
                    if(CreateAdminSpecialInput(node) is FrameworkElement nativeInput){element=nativeInput;break;}
#else
                    if(CreateMerchantInput(node) is FrameworkElement nativeInput){element=nativeInput;break;}
#endif
                    var key=$"{current}:{Number(node,"id")}";
                    var placeholder=Text(node,"label");
                    var isSearch=IsSearchField(node);
#if !ADMIN
                    if (isSearch)
                    {
                        var fieldBounds = new Rect(b[0], b[1], b[2], b[3]);
                        var layers = MerchantScreen(current).GetProperty("layers");
                        // Match the icon within this field, including screens with a second search box.
                        var textRight = layers.EnumerateArray()
                            .Where(layer => Text(layer, "vectorIcon") == "i-search")
                            .Select(layer => Bounds(layer.GetProperty("box")))
                            .Where(icon => fieldBounds.Contains(icon) && icon.Left >= fieldBounds.Left + fieldBounds.Width / 2)
                            .Select(icon => icon.Left)
                            .DefaultIfEmpty(fieldBounds.Right)
                            .Min();
                        b[2] = textRight - fieldBounds.Left;
                    }
#endif
#if ADMIN
                    var boundAdmin = AdminDisplayText(placeholder);
                    var liveDefault = liveMode
                        ? (isSearch ? placeholder : (boundAdmin != placeholder ? boundAdmin : ""))
                        : (isSearch ? placeholder : boundAdmin);
                    var initialText=edits.GetValueOrDefault(key,liveDefault);
#else
                    var initialText=edits.GetValueOrDefault(key,(liveMode && !isSearch)?"":placeholder);
#endif
                    var input=new TextBox {Text=initialText,FontFamily=arabic,FontSize=isSearch ? 9 : 10,
                        Foreground=ColorBrush(isSearch ? "#6b7280" : "#171a20"),Padding=new Thickness(7,0,7,0),
                        BorderThickness=new Thickness(0),Background=Brushes.Transparent,FlowDirection=FlowDirection.RightToLeft,
                        ToolTip=placeholder,VerticalContentAlignment=VerticalAlignment.Center,
                        IsEnabled=(liveMode && current is "A01" or "M01") || !node.TryGetProperty("disabled",out var fieldDisabled) || !fieldDisabled.GetBoolean()};
                    input.MaxLength=4000;
                    AutomationProperties.SetName(input,Text(node,"fieldLabel"));
                    input.TextChanged+=(_,_)=>{
                        if(isSearch && input.Text==placeholder && !edits.ContainsKey(key))return;
                        if(isSearch && input.Text==placeholder)edits.Remove(key);
                        else edits[key]=input.Text;
#if ADMIN
                        if(isSearch){desktopQueries[current]=input.Text==placeholder?"":input.Text;desktopPages[current]=0;ApplyDesktopFilters();}
#else
                        if(liveMode && IsMerchantRegister(current))
                        {
                            desktopQueries[current]=input.Text==placeholder?"":input.Text.Trim();
                            desktopPages[current]=0;
                            ApplyDesktopFilters();
                        }
                        else
                        {
                            RestoreMerchantFilters();
                            if (!liveMode) MountMerchantImport();
                        }
#endif
                    };
                    input.GotKeyboardFocus+=(_,_)=>{if(input.Text==placeholder && (isSearch||role=="merchant"))input.Clear();};
                    if(isSearch)
                        input.LostKeyboardFocus+=(_,_)=>{if(string.IsNullOrWhiteSpace(input.Text)){edits.Remove(key);desktopQueries[current]="";desktopPages[current]=0;ApplyDesktopFilters();input.Text=placeholder;}};
                    element=input;break;
                }
                var button=new Button { Background=Brushes.Transparent,BorderThickness=new Thickness(0),Cursor=Cursors.Hand,
                    IsEnabled=!node.TryGetProperty("disabled",out var disabled)||!disabled.GetBoolean(),
                    ToolTip=Text(n,"label"), Padding=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Right };
                // Transparent native button retains keyboard focus and screen-reader label.
                var factory = new FrameworkElementFactory(typeof(Border));
                factory.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
                factory.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
                button.Template=new ControlTemplate(typeof(Button)){VisualTree=factory};
                AutomationProperties.SetName(button,Text(n,"label"));
                if(edits.TryGetValue($"{current}:{Number(n,"id")}",out var value)) {button.Content=value;button.Background=Brushes.White;}
                if(Text(node,"kind")=="tab" && !referenceTabSelections.ContainsKey(current) && desktopTabs.TryGetValue(current,out var selectedTab) && selectedTab==Text(node,"label"))
                {
                    button.Content=selectedTab;button.Background=ColorBrush("#fff0f2");button.Foreground=ColorBrush("#ab142a");
                    button.HorizontalContentAlignment=HorizontalAlignment.Center;
                }
                button.Tag=node;
                button.Click+=(_,_)=>Act(node);element=button;
                break;
            default:return;
        }
        if (element is Image { Source: BitmapSource })
            RenderOptions.SetBitmapScalingMode(element, BitmapScalingMode.HighQuality);
        element.Width=b[2];element.Height=b[3];
        Canvas.SetLeft(element,b[0]);Canvas.SetTop(element,b[1]);
        var clip=n.GetProperty("clip").EnumerateArray().Select(v=>v.GetDouble()).ToArray();
        if(n.GetProperty("type").GetString()=="text" && b[3] < Number(n,"lineHeight")*1.9)
        {
            clip[0]=Math.Min(clip[0],b[0]);
            clip[2]=Math.Max(clip[2],b[0]+b[2]-clip[0]);
        }
        var region=new Rect(clip[0]-b[0],clip[1]-b[1],Math.Max(0,clip[2]),Math.Max(0,clip[3]));
        if (element.Effect == null)
            region.Intersect(new Rect(0,0,b[2],b[3]));
        element.Clip=new RectangleGeometry(region);
        canvas.Children.Add(element);
    }

    static bool IsSearchField(JsonElement node)
    {
        var label=Text(node,"label");
        return node.GetProperty("box")[1].GetDouble()<80 ||
            label.Contains("ابحث") || label.Contains("البحث") ||
            label is "رقم الطلب أو اسم العميل" or "رقم الطرد أو الصنف" or
                "اسم التاجر أو المتجر" or "اسم، رقم حساب أو هاتف" or
                "اسم المنطقة أو الشركة" or "رقم تذكرة أو طلب" or
                "مرجع محاولة أو طلب" or "اسم بنك أو محفظة" or
                "اسم موظف أو رقم ملف" or "رقم الشحنة أو البلاغ" or
                "رقم فاتورة أو مورد" or "رقم الحركة أو الفاتورة";
    }

    readonly Dictionary<string, string> referenceTabSelections = new();

    bool UpdateReferenceTabIndicator(string? selection, bool animate)
    {
        var tabs = canvas.Children.OfType<Button>().Where(button =>
            button.Tag is JsonElement layer && Text(layer, "kind") == "tab").ToArray();
        if (tabs.Length < 2) return false;

        Rect Box(FrameworkElement element) => new(Canvas.GetLeft(element), Canvas.GetTop(element), element.Width, element.Height);
        var chosen = tabs.FirstOrDefault(button => AutomationProperties.GetName(button) == selection);
        var indicator = canvas.Children.OfType<Border>().FirstOrDefault(border =>
            border.Tag is string tag && tag == "ReferenceTabIndicator");
        if (indicator == null)
        {
            indicator = canvas.Children.OfType<Border>().FirstOrDefault(border =>
                border.Background is SolidColorBrush brush && brush.Color == Colors.White &&
                tabs.Any(tab => Box(tab) == Box(border)));
            if (indicator == null) return false;
            indicator.Tag = "ReferenceTabIndicator";
            indicator.IsHitTestVisible = false;
            indicator.Clip = null;
        }
        if (chosen == null) return false;
        var previous = Box(indicator);
        var target = Box(chosen);
        Canvas.SetLeft(indicator, target.Left);
        Canvas.SetTop(indicator, target.Top);
        indicator.Width = target.Width;
        indicator.Height = target.Height;
        foreach (var tab in tabs)
        {
            var bounds = Box(tab);
            foreach (var label in canvas.Children.OfType<TextBlock>().Where(text =>
                double.IsFinite(text.Width) && double.IsFinite(text.Height) &&
                double.IsFinite(Canvas.GetLeft(text)) && double.IsFinite(Canvas.GetTop(text)) &&
                bounds.Contains(Box(text))))
                label.Foreground = ColorBrush(tab == chosen ? "#AE102C" : "#5B5E6A");
        }

        void Move(DependencyProperty property, double from, double to)
        {
            indicator.BeginAnimation(property, animate && SystemParameters.ClientAreaAnimation && from != to
                ? new System.Windows.Media.Animation.DoubleAnimation(from, to, TimeSpan.FromMilliseconds(180))
                {
                    EasingFunction = new System.Windows.Media.Animation.CubicEase
                    {
                        EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut
                    },
                    FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop
                } : null);
        }
        Move(Canvas.LeftProperty, previous.Left, target.Left);
        Move(Canvas.TopProperty, previous.Top, target.Top);
        Move(WidthProperty, previous.Width, target.Width);
        Move(HeightProperty, previous.Height, target.Height);
        return true;
    }

    void Act(JsonElement node)
    {
        if (Text(node, "kind") == "tab" && UpdateReferenceTabIndicator(Text(node, "label"), true))
            referenceTabSelections[current] = Text(node, "label");
        if (HandleLiveAction(node)) return;
        if (liveMode)
        {
            var liveTarget = Text(node, "target");
            if (Text(node, "behavior") == "back" || Text(node, "label") == "رجوع")
                Navigate(history.Count > 0 ? history.Pop() : role == "admin" ? "A02" : "M16", false);
            else if (screens.Any(s => Text(s, "id") == liveTarget))
            {
                Navigate(liveTarget);
                if (localDemoMode && liveTarget is ("A02" or "A03" or "A08" or "M17" or "M20" or "M31"))
                    _ = RunLiveActionAsync(RefreshLocalWorkspaceAsync);
            }
            else if (activeTables.Count == 0 || !HandleDesktopAction(node))
                ShowLiveMessage("الإجراء غير متاح", "هذا الإجراء يحتاج إلى ربطه بخادم مقطوب.");
            return;
        }
#if ADMIN
        if (HandleAdminAction(node)) return;
#else
        if (HandleMerchantDesktopAction(node)) return;
        if (HandleMerchantAction(node)) return;
#endif
        if (HandleDesktopAction(node)) return;
        var label=Text(node,"label");
        var target=Text(node,"target");
        if(label=="رجوع" && history.Count>0){Navigate(history.Pop(),false);return;}
        if(screens.Any(s=>s.GetProperty("id").GetString()==target)){Navigate(target);return;}
        var behavior=Text(node,"behavior");
        if(behavior=="back") {if(history.Count>0)Navigate(history.Pop(),false);else Navigate(role=="admin"?"A02":"M16");return;}
        if(behavior=="form") {ShowForm(label);return;}
        if(behavior=="export") {ExportTrial();return;}
        if(behavior=="choice") {Choose(node);return;}
        if(Text(node,"kind")=="field")
        {
            var key=$"{current}:{Number(node,"id")}";
            var input=new TextBox { Text=edits.GetValueOrDefault(key,""),Margin=new Thickness(16),MinWidth=300,FontSize=15,Padding=new Thickness(8) };
            var panel=new StackPanel { FlowDirection=FlowDirection.RightToLeft };
            panel.Children.Add(new TextBlock {Text=label,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(16),FontFamily=arabic});
            panel.Children.Add(input);
            var apply=new Button { Content="تطبيق في المعاينة",Margin=new Thickness(16),Padding=new Thickness(12),Background=ColorBrush("#e60022"),Foreground=Brushes.White };
            panel.Children.Add(apply);
            var dialog=new Window { Owner=this,Title="مقطوب",Content=panel,SizeToContent=SizeToContent.WidthAndHeight,WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=arabic };
            apply.Click+=(_,_)=>{edits[key]=input.Text;dialog.Close();};
            ShowReferenceDialog(dialog);Navigate(current,false);return;
        }
        ShowForm(label==""?"تفاصيل السجل":label);
    }

    static IEnumerable<T> Descendants<T>(DependencyObject root) where T:DependencyObject
    {
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) {
            var child=VisualTreeHelper.GetChild(root,i);if(child is T match)yield return match;
            foreach(var nested in Descendants<T>(child))yield return nested;
        }
    }

    void ShowForm(string title,Action<Window>? automation=null)
    {
        var page=current;
        var screen=screens.First(s=>Text(s,"id")==page);
        var fields=screen.GetProperty("layers").EnumerateArray().Where(n=>Text(n,"kind")=="field" && n.GetProperty("box")[1].GetDouble()>=80).ToList();
        var body=new StackPanel {Margin=new Thickness(22),FlowDirection=FlowDirection.RightToLeft};
        body.Children.Add(new TextBlock {Text=title,FontWeight=FontWeights.Bold,FontSize=21,Margin=new Thickness(0,0,0,10)});
        body.Children.Add(new TextBlock {Text="تجربة محلية: يمكن تعديل البيانات ومعاينتها وحفظها في سجل هذه الجلسة. لا ترسل دفعة أو تنفذ إجراءً على الخادم.",TextWrapping=TextWrapping.Wrap,Foreground=ColorBrush("#626774"),Margin=new Thickness(0,0,0,12)});
#if ADMIN
        AppendAdminRecordContext(body);
#endif
        var inputs=new Dictionary<string,TextBox>();
        foreach(var field in fields)
        {
            var name=Text(field,"fieldLabel");if(name=="")name=Text(field,"label");
            if(IsSensitiveLabel(name) || Text(field,"label").Contains("ابحث"))continue;
            if(inputs.ContainsKey(name))continue;
            var value=edits.GetValueOrDefault($"{page}:{Number(field,"id")}",Text(field,"label"));
            var input=new TextBox {Text=value,MaxLength=4000,Padding=new Thickness(9),Margin=new Thickness(0,4,0,12),MinHeight=36};
            body.Children.Add(new TextBlock {Text=name,FontWeight=FontWeights.SemiBold});body.Children.Add(input);inputs[name]=input;
        }
        if(inputs.Count==0)
        {
            body.Children.Add(new TextBlock {Text="البيان / سبب الإجراء"});
            var input=new TextBox {MinHeight=80,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,12),Padding=new Thickness(8)};
            body.Children.Add(input);inputs["البيان"]=input;
        }
        var error=new TextBlock {Foreground=ColorBrush("#ab142a"),TextWrapping=TextWrapping.Wrap};body.Children.Add(error);
        var summary=new TextBlock {TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};body.Children.Add(summary);
        var confirm=new Button {Content="معاينة البيانات",Padding=new Thickness(16,10,16,10),Background=ColorBrush("#e60022"),Foreground=Brushes.White};
        var cancel=new Button {Content="إلغاء",Padding=new Thickness(16,10,16,10),Margin=new Thickness(8,0,0,0)};
        var actionsRow=new StackPanel {Orientation=Orientation.Horizontal};
        actionsRow.Children.Add(confirm);actionsRow.Children.Add(cancel);
        body.Children.Add(actionsRow);
        var dialog=new Window {Owner=this,Title=title,Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},Width=540,Height=650,FontFamily=arabic,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        cancel.Click+=(_,_)=>dialog.Close();
        var preview=false;
        foreach(var input in inputs.Values)input.TextChanged+=(_,_)=>{preview=false;confirm.Content="معاينة البيانات";summary.Text="";};
        confirm.Click+=(_,_)=>
        {
            if(!inputs.Values.Any(i=>!string.IsNullOrWhiteSpace(i.Text))){error.Text="أدخل بيانًا واحدًا على الأقل قبل المتابعة.";return;}
            foreach(var pair in inputs)
                if((pair.Key.Contains("مبلغ")||pair.Key.Contains("سعر")||pair.Key.Contains("قيمة"))&&pair.Value.Text.Trim()!="" && !TryDesktopAmount(pair.Value.Text,out _))
                {error.Text="القيمة المالية يجب أن تكون رقمًا موجبًا، مثل 1250.50.";return;}
            error.Text="";
            if(!preview){summary.Text="معاينة قبل الحفظ المحلي:\n"+string.Join("\n",inputs.Select(p=>$"{p.Key}: {p.Value.Text}"));preview=true;confirm.Content="تأكيد الحفظ في التجربة";return;}
            confirm.IsEnabled=false;
            SaveTrial(page,title,inputs.ToDictionary(p=>p.Key,p=>p.Value.Text));dialog.Close();
        };
        if(automation!=null)dialog.ContentRendered+=(_,_)=>automation(dialog);
        ShowReferenceDialog(dialog);
    }

    void SaveTrial(string page,string title,Dictionary<string,string> values)
    {
        records.Add(new TrialRecord(Guid.NewGuid().ToString("N"),page,title,values));
        var screen=screens.First(s=>Text(s,"id")==page);
        foreach(var field in screen.GetProperty("layers").EnumerateArray().Where(n=>Text(n,"kind")=="field"))
            if(values.TryGetValue(Text(field,"fieldLabel"),out var value))edits[$"{page}:{Number(field,"id")}"]=value;
        savedRows.Items.Add($"{records.Count}. {title} · "+string.Join(" | ",values.Select(p=>$"{p.Key}: {p.Value}")));
        savedRows.Visibility=Visibility.Visible;
        Navigate(page,false);
#if ADMIN
        OnAdminSaved(page,title,values);
#endif
        activity.Text=$"تم حفظ «{title}» في سجل التجربة المحلي · {records.Count} سجل. افتح سجل التجربة لمراجعته.";
    }

    void ShowJournal()
    {
        var panel=new DockPanel {Margin=new Thickness(16),FlowDirection=FlowDirection.RightToLeft};
        var hint=new TextBlock {Text="سجل الجلسة المحلية؛ لا يمثل قيودًا مالية أو عمليات خادم. يُمسح عند إغلاق التطبيق.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};
        DockPanel.SetDock(hint,Dock.Top);panel.Children.Add(hint);
        var list=new ListBox();
        foreach(var record in records)list.Items.Add(new ListBoxItem {Content=$"{record.Page} · {record.Title}\n"+string.Join(" | ",record.Values.Select(p=>$"{p.Key}: {p.Value}")),Tag=record,Padding=new Thickness(10)});
        if(records.Count==0)list.Items.Add("لا توجد سجلات بعد. افتح نموذجًا وأدخل البيانات ثم عاينها وأكد حفظها.");
        panel.Children.Add(list);
        var dialog=new Window {Owner=this,Title="سجل التجربة",Content=panel,Width=700,Height=500,FontFamily=arabic,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        list.MouseDoubleClick+=(_,_)=>{if(list.SelectedItem is ListBoxItem {Tag:TrialRecord record}){dialog.Close();Navigate(record.Page);ShowForm(record.Title);}};
        ShowReferenceDialog(dialog);
    }

    void ExportTrial()
    {
        if(activeTables.Count>0){ExportReferenceData();return;}
        var save=new Microsoft.Win32.SaveFileDialog {Title="تصدير سجل التجربة المحلي",FileName="maqtoop-trial.json",Filter="JSON|*.json"};
        if(save.ShowDialog(this)==true){File.WriteAllText(save.FileName,JsonSerializer.Serialize(records,new JsonSerializerOptions{WriteIndented=true}));activity.Text="تم تصدير سجلات التجربة إلى الملف المختار.";}
    }

    void Choose(JsonElement node)
    {
        var label=Text(node,"label");
        var options=label.Contains("عملة")?new[]{"YER — ريال يمني","USD — دولار","SAR — ريال سعودي"}:
            label.Contains("فرع")?new[]{"فرع حدة","فرع التحرير","كل الفروع"}:
            label.Contains("مخزن")?new[]{"المخزن الرئيسي","مخزن الفرع","كل المخازن"}:
            label.Contains("فترة")||label.Contains("اليوم")?new[]{"اليوم","آخر سبعة أيام","هذا الشهر","كل الفترات"}:
            new[]{"الكل","نشط","قيد المراجعة","مكتمل","مرفوض"};
        var choices=new ListBox {Margin=new Thickness(16),ItemsSource=options};
        choices.ItemsSource=ReferenceChoiceOptions(label)??options;
        var dialog=new Window {Owner=this,Title=Text(node,"label"),Content=choices,Width=320,Height=300,FontFamily=arabic,FlowDirection=FlowDirection.RightToLeft,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        choices.SelectionChanged+=(_,_)=>{
            var chosen=choices.SelectedItem?.ToString()??"";edits[$"{current}:{Number(node,"id")}"]=chosen;dialog.Close();Navigate(current,false);
#if ADMIN
            if(ReferenceChoiceOptions(label)!=null)FilterReferenceTables(chosen=="الكل"?"":chosen);
#endif
            activity.Text="تم تطبيق الاختيار على بيانات الجلسة المحلية.";
        };ShowReferenceDialog(dialog);
    }

    static string Text(JsonElement n,string key)=>n.TryGetProperty(key,out var value)?value.GetString()??"":"";
    static double Number(JsonElement n,string key)=>n.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.Number?value.GetDouble():0;
    static Brush ColorBrush(string text)
    {
        if(text.StartsWith("rgb"))
        {
            var values=System.Text.RegularExpressions.Regex.Matches(text,@"[\d.]+").Select(m=>double.Parse(m.Value,CultureInfo.InvariantCulture)).ToArray();
            return values.Length<3?Brushes.Transparent:new SolidColorBrush(Color.FromArgb((byte)(255*(values.Length>3?values[3]:1)),(byte)values[0],(byte)values[1],(byte)values[2]));
        }
        try{return (Brush)new BrushConverter().ConvertFromString(text)!;}catch{return Brushes.Transparent;}
    }
    public static bool TryRunCommandLine(string[] args, string role, Application app)
    {
        if (args.Length == 2 && args[0] == "--capture")
        {
            var window = new InterfaceWindow(role);
            window.VerifyAndCapture(args[1]);
            app.Shutdown(0);
            return true;
        }
        if (args.Length == 2 && args[0] == "--exercise")
        {
            var window = new InterfaceWindow(role);
            window.VerifyInteractions(args[1]);
            app.Shutdown(0);
            return true;
        }
        return false;
    }
}
