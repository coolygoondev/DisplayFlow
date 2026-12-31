using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DisplayFlow.Models;
using DisplayFlow.Native;
using DisplayFlow.Services;
using DisplayFlow.ViewModels;
using Button = System.Windows.Controls.Button;
using MessageBox = System.Windows.MessageBox;

namespace DisplayFlow.Views;

public partial class MainWindow : Window
{
    private readonly AppConfig _config;
    private readonly ConfigService _configService;
    private readonly DisplayService _displayService;
    private readonly AudioService _audioService;
    private readonly DesktopFolderService _desktopFolderService;
    private readonly ProfileOrchestrator _orchestrator;
    private readonly AutostartService _autostartService;
    private readonly HotkeyService _hotkeyService;
    private readonly TrayIconService _trayIconService;

    private readonly ObservableCollection<ProfileItemViewModel> _profiles = [];
    private bool _allowClose;

    public MainWindow(
        AppConfig config,
        ConfigService configService,
        DisplayService displayService,
        AudioService audioService,
        DesktopFolderService desktopFolderService,
        ProfileOrchestrator orchestrator,
        AutostartService autostartService,
        HotkeyService hotkeyService,
        TrayIconService trayIconService)
    {
        InitializeComponent();

        _config = config;
        _configService = configService;
        _displayService = displayService;
        _audioService = audioService;
        _desktopFolderService = desktopFolderService;
        _orchestrator = orchestrator;
        _autostartService = autostartService;
        _hotkeyService = hotkeyService;
        _trayIconService = trayIconService;

        _orchestrator.StatusChanged += msg => Dispatcher.Invoke(() => StatusTextBlock.Text = msg);
        _orchestrator.ProfileApplied += profileId => Dispatcher.Invoke(() =>
        {
            SetActiveProfileIndicator(profileId);
            if (_config.ShowNotifications)
            {
                var p = _config.Profiles.FirstOrDefault(x => string.Equals(x.Id, profileId, StringComparison.OrdinalIgnoreCase));
                if (p != null)
                    _trayIconService.ShowBalloon("DisplayFlow", $"Profil '{p.Name}' wurde angewendet.");
            }
        });

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;

        LoadProfilesIntoUi();
    }

    public void AllowExit() => _allowClose = true;

    public void ShowAndFocus()
    {
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
        AnimateMainEntrance();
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

    private void OnLoaded(object sender, RoutedEventArgs e) => AnimateMainEntrance();

    private void AnimateMainEntrance()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        MainRootGrid.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    private void AnimateDetailsTransition()
    {
        if (!IsLoaded) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        DetailsContent.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease });
        DetailsSlideTransform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease });
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose && _config.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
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

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(_config, _configService, _autostartService)
        {
            Owner = this
        };
        dialog.ShowDialog();
    }

    private void LoadProfilesIntoUi()
    {
        _profiles.Clear();
        foreach (var p in _config.Profiles)
        {
            bool isActive = string.Equals(p.Id, _config.LastActiveProfileId, StringComparison.OrdinalIgnoreCase);
            _profiles.Add(new ProfileItemViewModel(p, isActive, OnProfileDirty));
        }

        // Start cleanly with NO profile selected (matches Screenshot 1!)
        ProfileListBox.ItemsSource = _profiles;
        ProfileListBox.SelectedItem = null;
        UpdateSelectionUi(null);
        RefreshTrayAndHotkeys();
    }

    private void SetActiveProfileIndicator(string activeProfileId)
    {
        foreach (var p in _profiles)
            p.IsCurrentlyActive = string.Equals(p.Id, activeProfileId, StringComparison.OrdinalIgnoreCase);

        _trayIconService.UpdateMenu(_config.Profiles, activeProfileId);
    }

    private void OnProfileDirty()
    {
        SaveConfig();
        RefreshTrayAndHotkeys();
    }

    private void SaveConfig()
    {
        try
        {
            _configService.Save(_config);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"Speicherfehler: {ex.Message}";
        }
    }

    private void RefreshTrayAndHotkeys()
    {
        _trayIconService.UpdateMenu(_config.Profiles, _config.LastActiveProfileId);
        var conflicts = _hotkeyService.RegisterProfiles(_config.Profiles);
        if (conflicts.Count > 0)
        {
            StatusTextBlock.Text = $"Hotkey-Konflikt: {string.Join(", ", conflicts)}";
        }
    }

    private ProfileItemViewModel? SelectedProfile => ProfileListBox.SelectedItem as ProfileItemViewModel;

    private void UpdateSelectionUi(ProfileItemViewModel? selected)
    {
        bool hasSelection = selected != null;
        DetailsContent.DataContext = selected;

        DuplicateProfileButton.Visibility = hasSelection ? Visibility.Visible : Visibility.Collapsed;
        DetailsHeaderButtons.Visibility = hasSelection ? Visibility.Visible : Visibility.Collapsed;
        DetailsEmptyState.Visibility = hasSelection ? Visibility.Collapsed : Visibility.Visible;
        DetailsScrollViewer.Visibility = hasSelection ? Visibility.Visible : Visibility.Collapsed;
        DeleteProfileButton.IsEnabled = hasSelection && _profiles.Count > 1;
    }

    private void ProfileListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = SelectedProfile;
        UpdateSelectionUi(selected);
        if (selected != null)
            AnimateDetailsTransition();
    }

    private async void ProfileListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SelectedProfile is { } vm)
            await _orchestrator.ApplyProfileAsync(vm.Model);
    }

    private async void QuickApplyProfile_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: ProfileItemViewModel vm })
        {
            ProfileListBox.SelectedItem = vm;
            await _orchestrator.ApplyProfileAsync(vm.Model);
        }
    }

    private async void EditSelectedProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } vm)
            return;

        var dialog = new EditProfileWindow(
            vm.Model,
            vm.IsCurrentlyActive,
            _config,
            _displayService,
            _audioService,
            _desktopFolderService)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            var updated = dialog.EditedProfile;

            // Ensure only one profile is marked Default if user checked Default
            if (updated.IsDefault)
            {
                foreach (var p in _config.Profiles)
                    p.IsDefault = false;
            }

            vm.Model.Name = updated.Name;
            vm.Model.Description = updated.Description;
            vm.Model.IsDefault = updated.IsDefault;
            vm.Model.DesktopFolderPath = updated.DesktopFolderPath;
            vm.Model.Hotkey = updated.Hotkey;
            vm.Model.Monitors = updated.Monitors;
            vm.Model.Audio = updated.Audio;

            vm.RefreshAllBindings();
            SaveConfig();
            RefreshTrayAndHotkeys();
            AnimateDetailsTransition();

            if (dialog.ApplyImmediately)
            {
                await _orchestrator.ApplyProfileAsync(vm.Model);
            }
            else
            {
                StatusTextBlock.Text = $"Profil '{vm.Name}' gespeichert.";
            }
        }
    }

    private void CreateProfile_Click(object sender, RoutedEventArgs e)
    {
        var newProfile = new DisplayProfile
        {
            Name = $"Profil {_config.Profiles.Count + 1}",
            Description = string.Empty
        };

        try
        {
            newProfile.Monitors = _displayService.CaptureCurrentConfiguration(newProfile);
        }
        catch
        {
            newProfile.Monitors = [];
        }

        _config.Profiles.Add(newProfile);
        var vm = new ProfileItemViewModel(newProfile, isActive: false, OnProfileDirty);
        _profiles.Add(vm);
        ProfileListBox.SelectedItem = vm;
        SaveConfig();
        RefreshTrayAndHotkeys();
        StatusTextBlock.Text = $"Profil '{newProfile.Name}' erstellt.";

        EditSelectedProfile_Click(sender, e);
    }

    private void DuplicateProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } source)
            return;

        var clone = source.Model.Clone($"{source.Name} (Kopie)");
        _config.Profiles.Add(clone);
        var vm = new ProfileItemViewModel(clone, isActive: false, OnProfileDirty);
        _profiles.Add(vm);
        ProfileListBox.SelectedItem = vm;
        SaveConfig();
        RefreshTrayAndHotkeys();
        StatusTextBlock.Text = $"Profil '{clone.Name}' dupliziert.";
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } target || _profiles.Count <= 1)
            return;

        var answer = MessageBox.Show(
            $"Profil '{target.Name}' wirklich löschen?",
            "Profil löschen",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
            return;

        _config.Profiles.Remove(target.Model);
        _profiles.Remove(target);

        if (string.Equals(_config.LastActiveProfileId, target.Id, StringComparison.OrdinalIgnoreCase))
            _config.LastActiveProfileId = _profiles.FirstOrDefault()?.Id;

        ProfileListBox.SelectedItem = null;
        UpdateSelectionUi(null);
        SaveConfig();
        RefreshTrayAndHotkeys();
        StatusTextBlock.Text = $"Profil '{target.Name}' gelöscht.";
    }

    private void RefreshDevices_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var monitors = _displayService.GetConnectedMonitors();
            var outputs = _audioService.GetAudioDevices(capture: false);
            StatusTextBlock.Text = $"{monitors.Count} Monitor{(monitors.Count == 1 ? "" : "e")} und {outputs.Count} Audio-Ausgänge erkannt.";
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"Aktualisierung fehlgeschlagen: {ex.Message}";
        }
    }

    private void MinimizeToTray_Click(object sender, RoutedEventArgs e) => Hide();
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeRestore_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
