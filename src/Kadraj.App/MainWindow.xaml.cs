using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.Camera;
using Kadraj.Effects;
using Kadraj.Server;
using Kadraj.Video;
using QRCoder;

namespace Kadraj;

public partial class MainWindow : Window
{
    readonly PhoneServer _server = new();
    readonly FramePump _pump;
    readonly Compositor _compositor;
    readonly Segmenter _segmenter = new();
    readonly VirtualCamera _camera = new();
    readonly SharedFrameWriter _cameraOutput = new();
    readonly DispatcherTimer _statsTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _cameraTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    WriteableBitmap? _bitmap;
    int? _shownSeconds;
    PhoneInfo? _phone;
    volatile byte[]? _lastJpeg; // for the tiles
    int _fps;
    string _pairingKey = "";
    bool _cameraRunning;
    EffectSettings _effects;
    bool _loadingEffects;
    LanAddress? _shownAddress;
    Hotkeys? _hotkeys;
    string _backgroundBeforeBlur = "none";
    readonly DispatcherTimer _confirmReset = new() { Interval = TimeSpan.FromSeconds(4) };

    public MainWindow()
    {
        InitializeComponent();
        ApplyText();

        _effects = EffectSettings.Load();
        _compositor = new Compositor(_effects, _segmenter);
        _segmenter.StatusChanged += () => Dispatcher.BeginInvoke(UpdateBackgroundStatus);
        BuildEffectsPanel();
        if (NeedsModel(_effects)) _ = _segmenter.EnsureStartedAsync();

        _pump = new FramePump(Dispatcher, _compositor, _cameraOutput, ShowFrame);
        ShowCurtainState();
        _server.FrameReceived += _pump.Submit;
        _server.FrameReceived += jpeg => _lastJpeg = jpeg;
        _server.PhoneChanged += phone => Dispatcher.BeginInvoke(() => ShowPhone(phone));
        _statsTimer.Tick += (_, _) => UpdateStats();
        _confirmReset.Tick += (_, _) =>
        {
            _confirmReset.Stop();
            ResetPairingButton.Content = L.T("Reset pairing", "Eşleşmeyi sıfırla");
        };
        _cameraTimer.Tick += (_, _) => UpdateCameraUsage();
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            _effects.Save();
        };

        Loaded += async (_, _) =>
        {
            SetUpCamera();
            await StartServerAsync();
        };
        Closed += (_, _) =>
        {
            _effects.Save();
            _hotkeys?.Dispose();
            _pump.Dispose();
            _segmenter.Dispose();
            _camera.Dispose();
            _cameraOutput.Dispose();
            _ = _server.StopAsync();
        };
    }

    // Effects ---------------------------------------------------------------

    void BuildEffectsPanel()
    {
        _loadingEffects = true;

        foreach (var (id, en, tr) in BackgroundReplacer.Modes)
            BackgroundChips.Children.Add(Tile("background", id, L.T(en, tr), _effects.Background == id,
                () => SetBackground(_effects with { Background = id })));

        var picture = Tile("background", "image", L.T("Your picture", "Kendi resmin"), _effects.Background == "image", null);
        picture.Click += (_, _) => PickBackgroundImage();
        BackgroundChips.Children.Add(picture);
        BlurSlider.Value = _effects.BlurStrength;
        BlurRow.Visibility = _effects.Background == "blur" ? Visibility.Visible : Visibility.Collapsed;

        foreach (var (id, en, tr) in ColorFilter.Presets)
            FilterChips.Children.Add(Tile("filter", id, L.T(en, tr), _effects.Filter == id,
                () => ApplyEffects(_effects with { Filter = id })));

        foreach (var (id, en, tr) in OverlayRenderer.Frames)
            FrameChips.Children.Add(Tile("frame", id, L.T(en, tr), _effects.Frame == id,
                () => ApplyEffects(_effects with { Frame = id })));

        var custom = Tile("frame", "custom", L.T("Your PNG", "Kendi PNG'n"), _effects.Frame == "custom", null);
        custom.ToolTip = L.T("A 16:9 PNG with a transparent middle, e.g. 1920 × 1080",
                             "Ortası saydam, 16:9 bir PNG, ör. 1920 × 1080");
        custom.Click += (_, _) => PickCustomFrame();
        FrameChips.Children.Add(custom);

        foreach (var hex in OverlayRenderer.Accents)
        {
            var swatch = new RadioButton
            {
                GroupName = "accent",
                Style = (Style)FindResource("Swatch"),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                IsChecked = string.Equals(_effects.Accent, hex, StringComparison.OrdinalIgnoreCase),
            };
            swatch.Checked += (_, _) =>
            {
                if (_loadingEffects) return;
                ApplyEffects(_effects with { Accent = hex });
                PaintFrames();
            };
            AccentSwatches.Children.Add(swatch);
        }

        BrightnessSlider.Value = _effects.Brightness;
        ContrastSlider.Value = _effects.Contrast;
        SaturationSlider.Value = _effects.Saturation;
        NameTagSwitch.IsChecked = _effects.ShowNameTag;
        NameTagFields.Visibility = _effects.ShowNameTag ? Visibility.Visible : Visibility.Collapsed;
        NameBox.Text = _effects.Name;
        TitleBox.Text = _effects.Title;
        LowLightSwitch.IsChecked = _effects.LowLight;
        MirrorSwitch.IsChecked = _effects.Mirror;
        FillSwitch.IsChecked = _effects.Fill;
        AutoFrameSwitch.IsChecked = _effects.AutoFrame;
        FillSwitch.IsEnabled = !_effects.AutoFrame;
        CurtainBox.Text = _effects.CurtainText;
        foreach (int minutes in new[] { 0, 5, 10, 15 })
        {
            var choice = new RadioButton
            {
                GroupName = "countdown",
                Style = (Style)FindResource("Choice"),
                Content = minutes == 0 ? L.T("Off", "Kapalı") : L.T($"{minutes} min", $"{minutes} dk"),
                IsChecked = _effects.CurtainMinutes == minutes,
            };
            choice.Checked += (_, _) =>
            {
                ApplyEffects(_effects with { CurtainMinutes = minutes });
                if (_pump.Curtain) _pump.CountDown(TimeSpan.FromMinutes(minutes)); // hidden right now: the clock starts over
            };
            CountdownChoices.Children.Add(choice);
        }
        HotkeysSwitch.IsChecked = _effects.Hotkeys;
        ShowLevels();

        _loadingEffects = false;
    }

    RadioButton Tile(string group, string id, string text, bool isChecked, Action? onChecked)
    {
        var tile = new RadioButton
        {
            GroupName = group,
            Content = text,
            Tag = id,
            IsChecked = isChecked,
            Style = (Style)FindResource("Tile"),
        };
        if (onChecked is not null)
            tile.Checked += (_, _) =>
            {
                if (!_loadingEffects) onChecked();
            };
        return tile;
    }

    // The pictures on the tiles are drawn when their tab is opened: with a phone connected they show
    // the user's own picture as it is at that moment.

    BitmapSource Subject() => (_phone is not null && _lastJpeg is { } jpeg ? Thumbnails.FromJpeg(jpeg) : null) ?? Thumbnails.Sample;

    static void Paint(Panel tiles, Func<string, BitmapSource?> picture)
    {
        foreach (var tile in tiles.Children.OfType<RadioButton>())
            if (picture((string)tile.Tag) is { } image)
                tile.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
    }

    void PaintBackgrounds() => Paint(BackgroundChips, id => Thumbnails.Background(_effects with { Background = id }));

    void PaintFilters()
    {
        var subject = Subject();
        Paint(FilterChips, id => Thumbnails.Filter(id, subject));
    }

    void PaintFrames()
    {
        var subject = Subject();
        Paint(FrameChips, id => id == "custom" && !File.Exists(_effects.CustomFramePath) ? null : Thumbnails.Frame(_effects with { Frame = id }, subject));
    }

    void ShowLevels()
    {
        static string Signed(double v) => Math.Round(v * 100) switch { > 0 and var n => $"+{n}", 0 => "0", var n => $"−{-n}" };
        BrightnessValue.Text = Signed(BrightnessSlider.Value);
        ContrastValue.Text = Signed(ContrastSlider.Value);
        SaturationValue.Text = Signed(SaturationSlider.Value);
        BlurValue.Text = $"{BlurSlider.Value * 100:0}";
    }

    /// <summary>Hands new settings to the pipeline (next frame uses them) and saves shortly after.</summary>
    void ApplyEffects(EffectSettings next)
    {
        _effects = next;
        _compositor.Settings = next;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    void PickCustomFrame()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Choose a frame", "Çerçeve seç"),
            Filter = L.T("PNG images", "PNG görselleri") + " (*.png)|*.png",
        };
        if (dialog.ShowDialog(this) == true)
        {
            try
            {
                // Keep our own copy so moving or deleting the original doesn't break the frame.
                File.Copy(dialog.FileName, EffectSettings.CustomFrameCopy, overwrite: true);
                ApplyEffects(_effects with { Frame = "custom", CustomFramePath = EffectSettings.CustomFrameCopy });
                PaintFrames();
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }

        // Cancelled or failed: put the selection back on the frame actually in use.
        SelectChip(FrameChips, _effects.Frame);
    }

    /// <summary>Moves the highlight without applying anything.</summary>
    void SelectChip(Panel chips, string id)
    {
        _loadingEffects = true;
        foreach (var chip in chips.Children.OfType<RadioButton>())
            chip.IsChecked = (string)chip.Tag == id;
        _loadingEffects = false;
    }

    void SetBackground(EffectSettings next)
    {
        ApplyEffects(next);
        BlurRow.Visibility = next.Background == "blur" ? Visibility.Visible : Visibility.Collapsed;
        if (NeedsModel(next)) _ = _segmenter.EnsureStartedAsync();
        UpdateBackgroundStatus();
    }

    static bool NeedsModel(EffectSettings s) => s.Background != "none" || s.AutoFrame;

    void AutoFrame_Changed(object sender, RoutedEventArgs e)
    {
        SetBackground(_effects with { AutoFrame = AutoFrameSwitch.IsChecked == true });
        FillSwitch.IsEnabled = !_effects.AutoFrame; // following always fills the picture
    }

    void PickBackgroundImage()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Choose a background", "Arka plan seç"),
            Filter = L.T("Pictures", "Resimler") + " (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png",
        };
        if (dialog.ShowDialog(this) == true)
        {
            try
            {
                var copy = EffectSettings.BackgroundCopy(Path.GetExtension(dialog.FileName));
                File.Copy(dialog.FileName, copy, overwrite: true);
                SetBackground(_effects with { Background = "image", BackgroundImagePath = copy });
                PaintBackgrounds();
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }

        SelectChip(BackgroundChips, _effects.Background);
    }

    void Blur_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingEffects || _compositor is null) return;
        ShowLevels();
        ApplyEffects(_effects with { BlurStrength = BlurSlider.Value });
    }

    void UpdateBackgroundStatus()
    {
        BackgroundStatus.ToolTip = null;
        if (!NeedsModel(_effects))
        {
            BackgroundStatus.Text = "";
            return;
        }

        switch (_segmenter.State)
        {
            case SegmenterState.Downloading:
                BackgroundStatus.Text = L.T($"Downloading model… {_segmenter.DownloadPercent}%", $"Model indiriliyor… %{_segmenter.DownloadPercent}");
                BackgroundStatus.ToolTip = L.T("One-time download, about 15 MB", "Bir kerelik indirme, yaklaşık 15 MB");
                break;
            case SegmenterState.Loading:
                BackgroundStatus.Text = L.T("Preparing…", "Hazırlanıyor…");
                break;
            case SegmenterState.Ready:
                BackgroundStatus.Text = $"{(_segmenter.OnGpu ? L.T("GPU", "Ekran kartı") : L.T("CPU", "İşlemci"))} · {_segmenter.InferenceMs:0} ms";
                break;
            case SegmenterState.Failed:
                BackgroundStatus.Text = L.T("Couldn't start", "Başlatılamadı");
                BackgroundStatus.ToolTip = _segmenter.Error;
                break;
            default:
                BackgroundStatus.Text = "";
                break;
        }
    }

    void Adjustment_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingEffects || _compositor is null) return;
        ShowLevels();
        ApplyEffects(_effects with
        {
            Brightness = BrightnessSlider.Value,
            Contrast = ContrastSlider.Value,
            Saturation = SaturationSlider.Value,
        });
    }

    void ResetAdjustments_Click(object sender, RoutedEventArgs e)
    {
        _loadingEffects = true;
        BrightnessSlider.Value = ContrastSlider.Value = SaturationSlider.Value = 0;
        _loadingEffects = false;
        ShowLevels();
        ApplyEffects(_effects with { Brightness = 0, Contrast = 0, Saturation = 0 });
    }

    void NameTag_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingEffects || _compositor is null) return;
        bool show = NameTagSwitch.IsChecked == true;
        if (show && NameTagFields.Visibility != Visibility.Visible) Motion.Enter(NameTagFields);
        NameTagFields.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ApplyEffects(_effects with
        {
            ShowNameTag = NameTagSwitch.IsChecked == true,
            Name = NameBox.Text,
            Title = TitleBox.Text,
        });
    }

    void Image_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingEffects || _compositor is null) return;
        ApplyEffects(_effects with
        {
            LowLight = LowLightSwitch.IsChecked == true,
            Mirror = MirrorSwitch.IsChecked == true,
            Fill = FillSwitch.IsChecked == true,
        });
    }

    // Privacy curtain and shortcuts -------------------------------------------

    void Curtain_Click(object sender, RoutedEventArgs e) => SetCurtain(CurtainButton.IsChecked == true);

    void SetCurtain(bool closed)
    {
        _pump.CountDown(TimeSpan.FromMinutes(closed ? _effects.CurtainMinutes : 0));
        _pump.Curtain = closed;
        CurtainButton.IsChecked = closed;
        ShowCurtainState();
        if (!closed && _phone is null) ClearPreview();
    }

    void ShowCurtainState()
    {
        bool closed = _pump.Curtain;
        CurtainButton.Content = closed ? L.T("Show me again", "Beni göster") : L.T("Hide me", "Beni gizle");
        CurtainButton.Tag = closed ? "\uE7B3" : "\uED1A"; // eye, crossed-out eye
        ShowLiveState();
    }

    /// <summary>The line under the preview: what is going out, from which phone, how smoothly.</summary>
    void ShowLiveState()
    {
        bool closed = _pump.Curtain, live = _bitmap is not null && _phone is not null;
        _shownSeconds = closed ? _pump.SecondsLeft : null;
        LiveText.Text = closed ? L.T("Hidden", "Gizli") + (_shownSeconds is { } left ? "  " + CurtainCard.Clock(left) : "")
            : live ? L.T("Live", "Canlı")
            : _phone is not null ? L.T("Connecting…", "Bağlanıyor…")
            : L.T("No phone connected", "Bağlı telefon yok");
        LiveDot.Fill = (Brush)FindResource(closed ? "Accent" : live ? "Live" : "Strong");
        LiveDetails.Text = string.Join("  ·  ", new[]
        {
            _phone?.Name,
            _bitmap is null ? null : $"{_bitmap.PixelWidth} × {_bitmap.PixelHeight}",
            live && !closed && _fps > 0 ? $"{_fps} FPS" : null,
        }.Where(part => !string.IsNullOrEmpty(part)));
        LiveDetails.ToolTip = _phone?.Address.ToString();
    }

    void CurtainText_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingEffects || _compositor is null) return;
        ApplyEffects(_effects with { CurtainText = CurtainBox.Text });
    }

    void Hotkeys_Changed(object sender, RoutedEventArgs e)
    {
        ApplyEffects(_effects with { Hotkeys = HotkeysSwitch.IsChecked == true });
        SetUpHotkeys();
    }

    void SetUpHotkeys()
    {
        _hotkeys?.Clear();
        (int Key, string Name, Action Run)[] shortcuts =
        [
            (9, L.T("hide me / show me", "beni gizle / göster"), () => SetCurtain(!_pump.Curtain)),
            (10, L.T("blurred background on / off", "arka plan bulanık / eski hâli"), ToggleBlur),
            (11, L.T("next filter", "sonraki filtre"), NextFilter),
        ];
        HotkeysList.Children.Clear();
        foreach (var (key, name, run) in shortcuts)
        {
            bool taken = _effects.Hotkeys && _hotkeys?.Add(key, run) == false;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var keys = new TextBlock { Text = $"Ctrl+Shift+F{key}", FontSize = 12, Width = 108, FontFamily = new FontFamily("Cascadia Mono, Consolas") };
            DockPanel.SetDock(keys, Dock.Left);
            row.Children.Add(keys);
            row.Children.Add(new TextBlock
            {
                Text = name + (taken ? L.T(" (used by another program)", " (başka bir program kullanıyor)") : ""),
                Style = (Style)FindResource("Label"),
                TextWrapping = TextWrapping.Wrap,
            });
            HotkeysList.Children.Add(row);
        }
        HotkeysList.Opacity = _effects.Hotkeys ? 1 : 0.5;
    }

    void ToggleBlur()
    {
        bool on = _effects.Background != "blur";
        if (on) _backgroundBeforeBlur = _effects.Background;
        SetBackground(_effects with { Background = on ? "blur" : _backgroundBeforeBlur });
        SelectChip(BackgroundChips, _effects.Background);
    }

    void NextFilter()
    {
        var ids = ColorFilter.Presets.Select(p => p.Id).ToList();
        ApplyEffects(_effects with { Filter = ids[(ids.IndexOf(_effects.Filter) + 1) % ids.Count] });
        SelectChip(FilterChips, _effects.Filter);
    }

    void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (ExtrasPanel is null) return; // fires during InitializeComponent
        (RadioButton Tab, FrameworkElement Panel, Action? Paint)[] tabs =
        [
            (ConnectTab, ConnectPanel, null),
            (BackgroundTab, BackgroundPanel, PaintBackgrounds),
            (LookTab, LookPanel, PaintFilters),
            (ExtrasTab, ExtrasPanel, PaintFrames),
        ];
        foreach (var (tab, panel, paint) in tabs)
        {
            bool open = tab.IsChecked == true;
            panel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (!open) continue;
            paint?.Invoke();
            Panels.ScrollToTop();
            Motion.Enter(panel);
        }
        Motion.Glide(TabShift, TabThumb.Width * SelectedTab());
    }

    int SelectedTab() => Tabs.Children.OfType<RadioButton>().TakeWhile(tab => tab.IsChecked != true).Count();

    void Tabs_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        TabThumb.Width = TabStrip.ActualWidth / Tabs.Children.Count;
        TabShift.BeginAnimation(TranslateTransform.XProperty, null);
        TabShift.X = TabThumb.Width * SelectedTab();
    }

    void Preview_SizeChanged(object sender, SizeChangedEventArgs e) =>
        PreviewArea.Clip = new RectangleGeometry(new Rect(e.NewSize), 12, 12);

    bool _updateFound;

    async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_updateFound)
        {
            try { Process.Start(new ProcessStartInfo(UpdateCheck.ReleasePage) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { UpdateButton.Content = L.T("No browser found", "Tarayıcı bulunamadı"); }
            return;
        }
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = L.T("Checking…", "Bakılıyor…");
        try
        {
            var newer = await UpdateCheck.FindAsync(System.Reflection.Assembly.GetExecutingAssembly().GetName().Version!);
            _updateFound = newer is not null;
            UpdateButton.Content = newer is null ? L.T("Up to date", "En yeni sürüm") : L.T($"Download v{newer}", $"v{newer} çıktı, indir");
            if (_updateFound) UpdateButton.SetResourceReference(ForegroundProperty, "Accent");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            UpdateButton.Content = L.T("No connection", "Bağlantı yok");
        }
        UpdateButton.IsEnabled = true;
    }

    void ApplyText()
    {
        WaitingTitle.Text = L.T("Use your phone as a webcam", "Telefonunu kamera olarak kullan");
        string[] steps =
        [
            L.T("Put the phone on the same Wi-Fi as this PC.", "Telefonu bu bilgisayarla aynı Wi-Fi'a bağla."),
            L.T("Scan the QR code on the right with the phone's camera.", "Sağdaki QR kodu telefonun kamerasıyla okut."),
            L.T("Tap Start on the page that opens.", "Açılan sayfada Başlat'a dokun."),
        ];
        for (int i = 0; i < steps.Length; i++) WaitingSteps.Children.Add(Step(i + 1, steps[i]));
        WaitingHint.Text = L.T(
            "If the browser shows a security warning, choose Advanced and Continue: the address is this PC. It asks only once.",
            "Tarayıcı güvenlik uyarısı verirse Gelişmiş, sonra Devam et de: adres bu bilgisayar. Bir kez sorar.");
        ConnectTitle.Text = L.T("Connect a phone", "Telefon bağla");
        ConnectHint.Text = L.T("Nothing to install on the phone, it opens in the browser.", "Telefona bir şey kurulmaz, tarayıcıda açılır.");
        OtherAddressesLabel.Text = L.T("Not connecting? Try another address:", "Bağlanmıyor mu? Başka adres dene:");
        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version is null ? "" : $"v{version.Major}.{version.Minor}.{version.Build}";
        UpdateButton.Content = L.T("New version?", "Yeni sürüm var mı?");
        UpdateButton.ToolTip = L.T("Asks GitHub for the latest version. Kadraj never checks by itself.",
                                   "GitHub'a son sürümü sorar. Kadraj kendiliğinden bakmaz.");
        ResetPairingButton.Content = L.T("Reset pairing", "Eşleşmeyi sıfırla");
        ResetPairingButton.ToolTip = L.T("Makes a new QR code. Phones paired before must scan it again.",
                                         "Yeni QR kod oluşturur. Daha önce bağlanan telefonlar yeniden okutmalı.");
        CameraTitle.Text = L.T("Virtual camera", "Sanal kamera");

        ConnectTab.Content = L.T("Connect", "Bağlan");
        BackgroundTab.Content = L.T("Backdrop", "Arka plan");
        LookTab.Content = L.T("Look", "Görüntü");
        ExtrasTab.Content = L.T("Extras", "Ekler");

        BackgroundTitle.Text = L.T("Behind you", "Arkanda ne görünsün?");
        BlurLabel.Text = L.T("Strength", "Şiddet");
        AutoFrameSwitch.Content = L.T("Keep me in the middle", "Beni ortada tut");
        AutoFrameSwitch.Tag = L.T("The picture follows you when you move.", "Hareket edince görüntü seni izler.");
        AutoFrameSwitch.ToolTip = L.T("Needs the same one-time download as the backgrounds, about 15 MB.",
                                      "Arka planlarla aynı bir kerelik indirmeyi kullanır, yaklaşık 15 MB.");

        FilterTitle.Text = L.T("Filter", "Filtre");
        AdjustTitle.Text = L.T("Adjust", "İnce ayar");
        ResetAdjustments.Content = L.T("Reset", "Sıfırla");
        BrightnessLabel.Text = L.T("Brightness", "Parlaklık");
        ContrastLabel.Text = L.T("Contrast", "Kontrast");
        SaturationLabel.Text = L.T("Saturation", "Doygunluk");
        LowLightSwitch.Content = L.T("Brighten dark rooms", "Karanlık odayı aydınlat");
        LowLightSwitch.Tag = L.T("Changes nothing in a bright room.", "Aydınlık odada hiçbir şeyi değiştirmez.");
        MirrorSwitch.Content = L.T("Mirror", "Ayna görüntü");
        FillSwitch.Content = L.T("Fill the frame", "Kadrajı doldur");
        FillSwitch.Tag = L.T("Crops the edges instead of adding black bars.", "Siyah şerit koymak yerine kenarları kırpar.");

        FrameTitle.Text = L.T("Frame", "Çerçeve");
        AccentLabel.Text = L.T("Colour", "Renk");
        NameTagSwitch.Content = L.T("Name tag", "İsim etiketi");
        NameTagSwitch.Tag = L.T("Your name in the corner of the picture.", "Görüntünün köşesinde adın yazar.");
        NameBox.Tag = L.T("Your name", "Ad Soyad");
        TitleBox.Tag = L.T("Title (optional)", "Unvan (isteğe bağlı)");
        CurtainTitle.Text = L.T("Privacy curtain", "Gizlilik perdesi");
        CurtainNote.Text = L.T("What the others read while you are hidden with “Hide me”.",
                               "“Beni gizle”ye bastığında karşı tarafın gördüğü yazı.");
        CurtainButton.ToolTip = L.T("The others see a card instead of your camera. The camera stays on and your microphone isn't affected.",
                                    "Karşı taraf kameran yerine bir yazı görür. Kamera açık kalır, mikrofonuna dokunmaz.");
        CurtainBox.Tag = L.T("Be right back", "Birazdan döneceğim");
        CountdownLabel.Text = L.T("Countdown under the text", "Yazının altında geri sayım");
        CountdownNote.Text = L.T("When the time is up only the text stays. The camera comes back when you press the button.",
                                 "Süre bitince yalnızca yazı kalır. Kamera sen düğmeye basınca geri gelir.");
        HotkeysSwitch.Content = L.T("Shortcuts", "Kısayollar");
        HotkeysSwitch.Tag = L.T("They work during a meeting too.", "Görüşme sırasında da çalışır.");
    }

    DockPanel Step(int number, string text)
    {
        var badge = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = (Brush)FindResource("Raised"),
            Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = number.ToString(), FontSize = 13, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        DockPanel.SetDock(badge, Dock.Left);
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        row.Children.Add(badge);
        row.Children.Add(new TextBlock { Text = text, FontSize = 15, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    void SetUpCamera()
    {
        CameraButton.Visibility = Visibility.Collapsed;
        CameraDot.Fill = (Brush)FindResource("Muted");

        switch (VirtualCamera.CheckSetup())
        {
            case CameraSetup.Installed:
                int hr = _camera.Start();
                if (hr < 0)
                {
                    CameraStatus.Text = L.T($"Could not start the camera (0x{hr:X8}).", $"Kamera başlatılamadı (0x{hr:X8}).");
                    return;
                }
                _cameraRunning = true;
                _cameraTimer.Start();
                UpdateCameraUsage();
                break;

            case CameraSetup.NotInstalled:
                CameraStatus.Text = L.T("One-time setup so Zoom, Teams and Discord can see Kadraj. Windows will ask for permission.",
                                        "Zoom, Teams ve Discord'un Kadraj'ı görmesi için bir kerelik kurulum. Windows izin isteyecek.");
                CameraButton.Content = L.T("Install camera", "Kamerayı kur");
                CameraButton.Visibility = Visibility.Visible;
                break;

            case CameraSetup.NeedsUpdate:
                CameraStatus.Text = L.T("A newer camera component is available.", "Kamera bileşeninin yeni sürümü var.");
                CameraButton.Content = L.T("Update camera", "Kamerayı güncelle");
                CameraButton.Visibility = Visibility.Visible;
                break;

            case CameraSetup.Unsupported:
                CameraStatus.Text = L.T("Needs Windows 11. The preview still works.", "Windows 11 gerekiyor. Önizleme yine çalışır.");
                break;

            case CameraSetup.Missing:
                CameraStatus.Text = L.T("Camera component not found. Build it with build.ps1.",
                                        "Kamera bileşeni bulunamadı. build.ps1 ile derle.");
                break;
        }
    }

    async void CameraButton_Click(object sender, RoutedEventArgs e)
    {
        CameraButton.IsEnabled = false;
        CameraStatus.Text = L.T("Installing…", "Kuruluyor…");

        _cameraTimer.Stop();
        _camera.Dispose();
        _cameraRunning = false;

        bool ok = await VirtualCamera.InstallElevatedAsync();
        CameraButton.IsEnabled = true;
        SetUpCamera();
        if (!ok && !_cameraRunning)
            CameraStatus.Text = L.T("Setup was cancelled or failed. Try again?", "Kurulum iptal edildi ya da başarısız oldu. Tekrar dene?");
    }

    void UpdateCameraUsage()
    {
        if (!_cameraRunning) return;
        if (_cameraOutput.RequestedSize is var (width, height))
        {
            CameraDot.Fill = (Brush)FindResource("Live");
            CameraStatus.Text = L.T($"In use · {width} × {height}", $"Kullanımda · {width} × {height}");
        }
        else
        {
            CameraDot.Fill = (Brush)FindResource("Muted");
            CameraStatus.Text = L.T("Ready. Pick “Kadraj” as the camera in Zoom, Teams or Discord.",
                                    "Hazır. Zoom, Teams veya Discord'da kamera olarak “Kadraj”ı seç.");
        }
    }

    async Task StartServerAsync()
    {
        var addresses = NetworkInfo.GetLanAddresses();
        if (addresses.Count == 0)
        {
            ShowProblem(L.T("No network connection", "Ağ bağlantısı yok"),
                        L.T("Connect this PC to Wi-Fi or Ethernet, then restart Kadraj.",
                            "Bilgisayarı Wi-Fi'a veya kabloya bağla, sonra Kadraj'ı yeniden aç."));
            return;
        }

        try
        {
            var (certificate, key) = await Task.Run(() => (
                Credentials.LoadOrCreateCertificate(addresses.Select(a => a.Address)),
                Credentials.LoadOrCreatePairingKey()));
            _pairingKey = key;
            await _server.StartAsync(certificate, key);
        }
        catch (IOException)
        {
            ShowProblem(L.T("Port already in use", "Port kullanımda"),
                        L.T($"Port {PhoneServer.HttpsPort} is taken. Is Kadraj already open?",
                            $"{PhoneServer.HttpsPort} portu dolu. Kadraj zaten açık olabilir mi?"));
            return;
        }

        ShowAddress(addresses[0]);

        if (addresses.Count > 1)
        {
            foreach (var address in addresses)
            {
                var button = new Button
                {
                    Content = address.Address.ToString(),
                    ToolTip = address.InterfaceName,
                    Style = (Style)FindResource("ChipButton"),
                };
                button.Click += (_, _) => ShowAddress(address);
                OtherAddressesList.Children.Add(button);
            }
            OtherAddressesPanel.Visibility = Visibility.Visible;
        }
    }

    void ShowAddress(LanAddress address)
    {
        _shownAddress = address;
        var baseUrl = $"https://{address.Address}:{PhoneServer.HttpsPort}";
        QrImage.Source = MakeQrCode($"{baseUrl}/?k={_pairingKey}");
        AddressText.Text = baseUrl;
    }

    /// <summary>
    /// New pairing key: phones that scanned the old QR code (or kept it in their browser history)
    /// can no longer connect. Asks for a second click first, since it drops a connected phone.
    /// </summary>
    void ResetPairing_Click(object sender, RoutedEventArgs e)
    {
        if (!_confirmReset.IsEnabled)
        {
            ResetPairingButton.Content = L.T("Sure? Click again to reset", "Emin misin? Sıfırlamak için tekrar tıkla");
            _confirmReset.Start();
            return;
        }

        _confirmReset.Stop();
        _pairingKey = Credentials.NewPairingKey();
        _server.SetPairingKey(_pairingKey);
        if (_shownAddress is not null) ShowAddress(_shownAddress);
        ResetPairingButton.Content = L.T("New QR code ready", "Yeni QR kod hazır");
    }

    // Dark title bar to match the window (Windows 10 20H1+ / 11)
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        int on = 1;
        DwmSetWindowAttribute(hwnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref on, sizeof(int));
        int caption = 0x0013100F; // COLORREF (BGR) of #0F1013, the window background
        DwmSetWindowAttribute(hwnd, 35 /* DWMWA_CAPTION_COLOR, Windows 11 */, ref caption, sizeof(int));

        _hotkeys = new Hotkeys(System.Windows.Interop.HwndSource.FromHwnd(hwnd));
        SetUpHotkeys();
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    void ShowProblem(string title, string hint)
    {
        WaitingSteps.Visibility = Visibility.Collapsed;
        WaitingTitle.Text = title;
        WaitingHint.Text = hint;
        WaitingPanel.Visibility = Visibility.Visible;
    }

    void ShowPhone(PhoneInfo? phone)
    {
        _phone = phone;
        _segmenter.ResetMask();
        if (phone is null)
        {
            _statsTimer.Stop();
            _fps = 0;
            _lastJpeg = null;
            ClearPreview();
            ShowProblem(L.T("Waiting for a phone", "Telefon bekleniyor"),
                        L.T("The phone disconnected. Tap Start on it again, or scan the QR code.",
                            "Telefonun bağlantısı koptu. Telefonda tekrar Başlat'a dokun ya da QR kodu okut."));
            return;
        }

        ShowProblem(L.T($"{phone.Name} connected", $"{phone.Name} bağlandı"),
                    L.T("Waiting for video…", "Görüntü bekleniyor…"));
        ShowLiveState();
        _statsTimer.Start();
    }

    void ClearPreview()
    {
        _bitmap = null;
        PreviewImage.Source = null;
        WaitingPanel.Visibility = Visibility.Visible;
        ShowLiveState();
    }

    void ShowFrame(VideoFrame frame)
    {
        if (_phone is null && !_pump.Curtain) return; // late frame after a disconnect
        if (_pump.Curtain && _shownSeconds != _pump.SecondsLeft) ShowLiveState();

        if (_bitmap is null || _bitmap.PixelWidth != frame.Width || _bitmap.PixelHeight != frame.Height)
        {
            _bitmap = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null);
            PreviewImage.Source = _bitmap;
            ShowLiveState();
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), frame.Pixels, frame.Stride, 0);
        WaitingPanel.Visibility = Visibility.Collapsed;
    }

    void UpdateStats()
    {
        var (_, sent) = _pump.TakeCounts();
        if (_segmenter.State == SegmenterState.Ready) UpdateBackgroundStatus(); // refresh the ms reading
        _fps = sent;
        ShowLiveState();
    }

    static BitmapImage MakeQrCode(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(png);
        image.EndInit();
        image.Freeze();
        return image;
    }
}
