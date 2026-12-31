using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DisplayFlow.Models;
using DisplayFlow.Native;
using DisplayFlow.Services;
using DisplayFlow.ViewModels;

namespace DisplayFlow.Views;

public partial class SettingsWindow : Window
{
    private readonly AppConfig _config;
    private readonly ConfigService _configService;
    private readonly AutostartService _autostartService;
    private bool _suppressEvents;

    private sealed class ProfileSelectOption
    {
        public string? Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public override string ToString() => Name;
    }

    public SettingsWindow(
        AppConfig config,
        ConfigService configService,
        AutostartService autostartService)
    {
        InitializeComponent();

        _config = config;
        _configService = configService;
        _autostartService = autostartService;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;

        LoadValues();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        int dark = 1;
        HotkeyInterop.DwmSetWindowAttribute(hwnd, HotkeyInterop.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        int round = HotkeyInterop.DWMWCP_ROUND;
        HotkeyInterop.DwmSetWindowAttribute(hwnd, HotkeyInterop.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        RootGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.965, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.965, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
    }

    private void LoadValues()
    {
        _suppressEvents = true;
        try
        {
            var fitOptions = new List<WallpaperFitOption>
            {
                new() { Value = (int)DesktopWallpaperPosition.Fill, Label = "Ausfüllen (Empfohlen)" },
                new() { Value = (int)DesktopWallpaperPosition.Fit, Label = "Anpassen" },
                new() { Value = (int)DesktopWallpaperPosition.Stretch, Label = "Strecken" },
                new() { Value = (int)DesktopWallpaperPosition.Center, Label = "Zentrieren" },
                new() { Value = (int)DesktopWallpaperPosition.Tile, Label = "Kacheln" }
            };
            WallpaperFitComboBox.ItemsSource = fitOptions;
            WallpaperFitComboBox.SelectedItem = fitOptions.FirstOrDefault(i => i.Value == _config.WallpaperPosition) ?? fitOptions[0];

            ConfigPathTextBlock.Text = _configService.ConfigFilePath;

            bool autostart = _autostartService.IsEnabled();
            AutostartCheckBox.IsChecked = autostart;
            StartMinimizedCheckBox.IsChecked = _config.StartMinimized;
            StartMinimizedCheckBox.IsEnabled = autostart;

            ApplyOnStartupCheckBox.IsChecked = _config.ApplyLastProfileOnStartup;

            var profileOptions = new List<ProfileSelectOption>
            {
                new() { Id = null, Name = "Zuletzt aktives Profil" }
            };
            profileOptions.AddRange(_config.Profiles.Select(p => new ProfileSelectOption { Id = p.Id, Name = p.Name }));
            StartupProfileComboBox.ItemsSource = profileOptions;
            StartupProfileComboBox.SelectedItem =
                profileOptions.FirstOrDefault(o => string.Equals(o.Id, _config.StartupProfileId, StringComparison.OrdinalIgnoreCase))
                ?? profileOptions[0];
            StartupProfileComboBox.IsEnabled = _config.ApplyLastProfileOnStartup;

            CloseToTrayRadio.IsChecked = _config.MinimizeToTrayOnClose;
            ExitAppRadio.IsChecked = !_config.MinimizeToTrayOnClose;

            ShowNotificationsCheckBox.IsChecked = _config.ShowNotifications;
            RollbackOnFailureCheckBox.IsChecked = _config.RollbackOnFailure;

            var withHotkeys = _config.Profiles.Where(p => !p.Hotkey.IsEmpty).ToList();
            HotkeysSummaryTextBlock.Text = withHotkeys.Count == 0
                ? "Keine globalen Hotkeys konfiguriert."
                : string.Join("\n", withHotkeys.Select(p => $"{p.Name}:  {p.Hotkey.ToDisplayString()}"));
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void Save()
    {
        try
        {
            _configService.Save(_config);
        }
        catch
        {
            // Ignore transient save errors inside settings dialog
        }
    }

    private void AutostartCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        bool enable = AutostartCheckBox.IsChecked == true;
        _autostartService.SetEnabled(enable);
        StartMinimizedCheckBox.IsEnabled = enable;
    }

    private void ApplyOnStartupCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        bool enabled = ApplyOnStartupCheckBox.IsChecked == true;
        _config.ApplyLastProfileOnStartup = enabled;
        StartupProfileComboBox.IsEnabled = enabled;
        Save();
    }

    private void StartupProfileComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        if (StartupProfileComboBox.SelectedItem is ProfileSelectOption opt)
        {
            _config.StartupProfileId = opt.Id;
            Save();
        }
    }

    private void WallpaperFitComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        if (WallpaperFitComboBox.SelectedItem is WallpaperFitOption opt)
        {
            _config.WallpaperPosition = opt.Value;
            Save();
        }
    }

    private void CloseActionRadio_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        _config.MinimizeToTrayOnClose = CloseToTrayRadio.IsChecked == true;
        Save();
    }

    private void SettingsCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        _config.StartMinimized = StartMinimizedCheckBox.IsChecked == true;
        _config.ShowNotifications = ShowNotificationsCheckBox.IsChecked == true;
        _config.RollbackOnFailure = RollbackOnFailureCheckBox.IsChecked == true;
        Save();
    }

    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_configService.ConfigDirectory);
        Process.Start(new ProcessStartInfo
        {
            FileName = _configService.ConfigDirectory,
            UseShellExecute = true
        });
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
