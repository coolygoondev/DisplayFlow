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
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace DisplayFlow.Views;

public partial class EditProfileWindow : Window
{
    private readonly AppConfig _config;
    private readonly DisplayService _displayService;
    private readonly AudioService _audioService;
    private readonly DesktopFolderService _desktopFolderService;

    private readonly ProfileItemViewModel _draftVm;
    private List<AudioDeviceOption> _outputOptions = [];
    private List<AudioDeviceOption> _inputOptions = [];
    private bool _suppressSelectionEvents;
    private bool _recordingHotkey;

    public DisplayProfile EditedProfile { get; }
    public bool ApplyImmediately => ApplyNowCheckBox.IsChecked == true;

    public EditProfileWindow(
        DisplayProfile sourceProfile,
        bool isCurrentlyActive,
        AppConfig config,
        DisplayService displayService,
        AudioService audioService,
        DesktopFolderService desktopFolderService)
    {
        InitializeComponent();

        _config = config;
        _displayService = displayService;
        _audioService = audioService;
        _desktopFolderService = desktopFolderService;

        EditedProfile = new DisplayProfile
        {
            Id = sourceProfile.Id,
            Name = sourceProfile.Name,
            Description = sourceProfile.Description,
            IsDefault = sourceProfile.IsDefault,
            DesktopFolderPath = sourceProfile.DesktopFolderPath,
            Hotkey = sourceProfile.Hotkey.Clone(),
            Monitors = sourceProfile.Monitors.Select(m => m.Clone()).ToList(),
            Audio = sourceProfile.Audio.Clone()
        };

        _draftVm = new ProfileItemViewModel(EditedProfile, isCurrentlyActive, onDirty: () => { });
        EditorContent.DataContext = _draftVm;
        TitleTextBlock.Text = $"Profil editieren — {sourceProfile.Name}";
        StatusHintText.Text = $"{EditedProfile.Monitors.Count} Display{(EditedProfile.Monitors.Count == 1 ? "" : "s")} geladen";

        // Default: apply live to Windows immediately if editing the currently active profile!
        ApplyNowCheckBox.IsChecked = isCurrentlyActive;

        _suppressSelectionEvents = true;
        HotkeyEnableCheckBox.IsChecked = !EditedProfile.Hotkey.IsEmpty;
        HotkeyBox.IsEnabled = !EditedProfile.Hotkey.IsEmpty;

        bool hasAudio = !string.IsNullOrWhiteSpace(EditedProfile.Audio.OutputDeviceId) ||
                        !string.IsNullOrWhiteSpace(EditedProfile.Audio.OutputDeviceName) ||
                        !string.IsNullOrWhiteSpace(EditedProfile.Audio.InputDeviceId) ||
                        !string.IsNullOrWhiteSpace(EditedProfile.Audio.InputDeviceName);
        AudioEnableCheckBox.IsChecked = hasAudio;
        AudioCardBorder.IsEnabled = hasAudio;
        AudioCardBorder.Opacity = hasAudio ? 1.0 : 0.55;
        _suppressSelectionEvents = false;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;

        LoadAudioDeviceLists();
        SyncAudioComboSelection();
        RefreshLiveMonitorCapabilities();
    }

    private void RefreshLiveMonitorCapabilities()
    {
        try
        {
            var connected = _displayService.GetConnectedMonitors();
            foreach (var monVm in _draftVm.Monitors)
            {
                var match = connected.FirstOrDefault(c =>
                    (!string.IsNullOrWhiteSpace(monVm.Model.MonitorDevicePath) &&
                     string.Equals(c.MonitorDevicePath, monVm.Model.MonitorDevicePath, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(monVm.Model.HardwareId) &&
                     string.Equals(c.HardwareId, monVm.Model.HardwareId, StringComparison.OrdinalIgnoreCase)) ||
                    string.Equals(c.FriendlyName, monVm.Model.FriendlyName, StringComparison.OrdinalIgnoreCase));

                if (match != null)
                {
                    monVm.UpdateCapabilities(
                        match.MaxRefreshRateHz,
                        match.SupportedRefreshRates,
                        match.MaxWidth,
                        match.MaxHeight,
                        match.SupportedResolutions,
                        match.SupportsHdr,
                        match.SupportsWcg);
                }
            }
        }
        catch
        {
            // Keep stored capabilities if live query fails
        }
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
        RootGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease });
        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.965, 1, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease });
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.965, 1, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease });
    }

    private void LoadAudioDeviceLists()
    {
        try
        {
            var outputs = _audioService.GetAudioDevices(capture: false);
            var inputs = _audioService.GetAudioDevices(capture: true);

            _outputOptions = [new AudioDeviceOption { Id = null, Name = "(Nicht ändern)" }];
            _outputOptions.AddRange(outputs.Select(d => new AudioDeviceOption { Id = d.Id, Name = d.Name }));

            _inputOptions = [new AudioDeviceOption { Id = null, Name = "(Nicht ändern)" }];
            _inputOptions.AddRange(inputs.Select(d => new AudioDeviceOption { Id = d.Id, Name = d.Name }));
        }
        catch
        {
            _outputOptions = [new AudioDeviceOption { Id = null, Name = "(Nicht ändern)" }];
            _inputOptions = [new AudioDeviceOption { Id = null, Name = "(Nicht ändern)" }];
        }

        _suppressSelectionEvents = true;
        OutputAudioComboBox.ItemsSource = _outputOptions;
        InputAudioComboBox.ItemsSource = _inputOptions;
        _suppressSelectionEvents = false;
    }

    private void SyncAudioComboSelection()
    {
        _suppressSelectionEvents = true;
        try
        {
            OutputAudioComboBox.SelectedItem = FindAudioOption(_outputOptions, EditedProfile.Audio.OutputDeviceId, EditedProfile.Audio.OutputDeviceName);
            InputAudioComboBox.SelectedItem = FindAudioOption(_inputOptions, EditedProfile.Audio.InputDeviceId, EditedProfile.Audio.InputDeviceName);
        }
        finally
        {
            _suppressSelectionEvents = false;
        }
    }

    private static AudioDeviceOption FindAudioOption(List<AudioDeviceOption> options, string? id, string? name)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            var byId = options.FirstOrDefault(o => string.Equals(o.Id, id, StringComparison.OrdinalIgnoreCase));
            if (byId != null) return byId;
        }
        if (!string.IsNullOrWhiteSpace(name))
        {
            var byName = options.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));
            if (byName != null) return byName;
        }
        return options[0];
    }

    private void IdentifyMonitors_Click(object sender, RoutedEventArgs e)
    {
        IdentifyService.ShowIdentifyOverlays();
        StatusHintText.Text = "Monitor-Nummern werden angezeigt.";
    }

    private void CaptureCurrentConfig_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var captured = _displayService.CaptureCurrentConfiguration(EditedProfile);
            _draftVm.ReplaceMonitors(captured);

            LoadAudioDeviceLists();
            var defaultOut = _audioService.GetDefaultDevice(capture: false);
            var defaultIn = _audioService.GetDefaultDevice(capture: true);
            if (defaultOut != null)
            {
                EditedProfile.Audio.OutputDeviceId = defaultOut.Id;
                EditedProfile.Audio.OutputDeviceName = defaultOut.Name;
            }
            if (defaultIn != null)
            {
                EditedProfile.Audio.InputDeviceId = defaultIn.Id;
                EditedProfile.Audio.InputDeviceName = defaultIn.Name;
            }
            SyncAudioComboSelection();

            int activeCount = captured.Count(m => m.IsActive);
            StatusHintText.Text = $"{activeCount}/{captured.Count} Displays aus Windows geladen.";
        }
        catch (Exception ex)
        {
            StatusHintText.Text = $"Fehler: {ex.Message}";
        }
    }

    private void CaptureCurrentAudio_Click(object sender, RoutedEventArgs e)
    {
        AudioEnableCheckBox.IsChecked = true;
        LoadAudioDeviceLists();
        var defaultOut = _audioService.GetDefaultDevice(capture: false);
        var defaultIn = _audioService.GetDefaultDevice(capture: true);

        EditedProfile.Audio.OutputDeviceId = defaultOut?.Id;
        EditedProfile.Audio.OutputDeviceName = defaultOut?.Name;
        EditedProfile.Audio.InputDeviceId = defaultIn?.Id;
        EditedProfile.Audio.InputDeviceName = defaultIn?.Name;
        SyncAudioComboSelection();
        StatusHintText.Text = "Aktuelle Audio-Standardgeräte übernommen.";
    }

    private void EditorPreview_LayoutChanged()
    {
        _draftVm.NotifyPositionsFromModel();
        ApplyNowCheckBox.IsChecked = true;
        StatusHintText.Text = "Anordnung geändert — wird beim Speichern übernommen.";
    }

    private void ChooseWallpaper_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: MonitorItemViewModel mon })
            return;

        var dialog = new OpenFileDialog
        {
            Title = $"Hintergrundbild für {mon.FriendlyName} wählen",
            Filter = "Bilder (*.jpg;*.jpeg;*.png;*.bmp;*.webp)|*.jpg;*.jpeg;*.png;*.bmp;*.webp|Alle Dateien (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) == true)
        {
            mon.WallpaperPath = dialog.FileName;
            StatusHintText.Text = $"Wallpaper für {mon.FriendlyName} gewählt.";
        }
    }

    private void ClearWallpaper_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: MonitorItemViewModel mon })
        {
            mon.WallpaperPath = null;
            StatusHintText.Text = $"Wallpaper für {mon.FriendlyName} entfernt.";
        }
    }

    private void ChooseDesktopFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = $"Desktop-Ordner für '{_draftVm.Name}' auswählen",
            UseDescriptionForTitle = true,
            InitialDirectory = !string.IsNullOrWhiteSpace(_draftVm.DesktopFolderPath) && Directory.Exists(_draftVm.DesktopFolderPath)
                ? _draftVm.DesktopFolderPath
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK &&
            !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            _draftVm.DesktopFolderPath = dialog.SelectedPath;
            StatusHintText.Text = "Desktop-Ordner ausgewählt.";
        }
    }

    private void CreateDesktopFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _desktopFolderService.EnsureDefaultDesktopFolder(_config);
            var folder = _desktopFolderService.CreateProfileDesktopFolder(_draftVm.Name);
            _draftVm.DesktopFolderPath = folder;
            StatusHintText.Text = $"Ordner erstellt: {folder}";
        }
        catch (Exception ex)
        {
            StatusHintText.Text = $"Ordner-Fehler: {ex.Message}";
        }
    }

    private void ClearDesktopFolder_Click(object sender, RoutedEventArgs e)
    {
        _draftVm.DesktopFolderPath = null;
        StatusHintText.Text = "Auf Standard-Desktop zurückgesetzt.";
    }

    private void OpenDesktopFolder_Click(object sender, RoutedEventArgs e)
    {
        var target = !string.IsNullOrWhiteSpace(_draftVm.DesktopFolderPath)
            ? _draftVm.DesktopFolderPath
            : _desktopFolderService.EnsureDefaultDesktopFolder(_config);

        if (!Directory.Exists(target))
            Directory.CreateDirectory(target);

        Process.Start(new ProcessStartInfo
        {
            FileName = target,
            UseShellExecute = true
        });
    }

    private void AudioEnableCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSelectionEvents) return;
        bool enabled = AudioEnableCheckBox.IsChecked == true;
        AudioCardBorder.IsEnabled = enabled;
        AudioCardBorder.Opacity = enabled ? 1.0 : 0.55;
        if (!enabled)
        {
            EditedProfile.Audio.OutputDeviceId = null;
            EditedProfile.Audio.OutputDeviceName = null;
            EditedProfile.Audio.InputDeviceId = null;
            EditedProfile.Audio.InputDeviceName = null;
            SyncAudioComboSelection();
        }
    }

    private void OutputAudioComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvents) return;
        var option = OutputAudioComboBox.SelectedItem as AudioDeviceOption;
        EditedProfile.Audio.OutputDeviceId = option?.Id;
        EditedProfile.Audio.OutputDeviceName = option?.Id == null ? null : option.Name;
    }

    private void InputAudioComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvents) return;
        var option = InputAudioComboBox.SelectedItem as AudioDeviceOption;
        EditedProfile.Audio.InputDeviceId = option?.Id;
        EditedProfile.Audio.InputDeviceName = option?.Id == null ? null : option.Name;
    }

    private void HotkeyEnableCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSelectionEvents) return;
        bool enabled = HotkeyEnableCheckBox.IsChecked == true;
        HotkeyBox.IsEnabled = enabled;
        if (!enabled)
        {
            _draftVm.ClearHotkey();
            HotkeyBox.Text = _draftVm.HotkeyDisplay;
        }
    }

    private void HotkeyBox_GotFocus(object sender, RoutedEventArgs e)
    {
        _recordingHotkey = true;
        HotkeyBox.Text = "Tasten drücken…";
    }

    private void HotkeyBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _recordingHotkey = false;
        HotkeyBox.Text = _draftVm.HotkeyDisplay;
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_recordingHotkey) return;

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            Keyboard.ClearFocus();
            return;
        }

        if (key is Key.Back or Key.Delete)
        {
            _draftVm.ClearHotkey();
            Keyboard.ClearFocus();
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        uint mods = 0;
        var pressed = Keyboard.Modifiers;
        if ((pressed & ModifierKeys.Control) != 0) mods |= HotkeyConfig.MOD_CONTROL;
        if ((pressed & ModifierKeys.Alt) != 0) mods |= HotkeyConfig.MOD_ALT;
        if ((pressed & ModifierKeys.Shift) != 0) mods |= HotkeyConfig.MOD_SHIFT;
        if ((pressed & ModifierKeys.Windows) != 0) mods |= HotkeyConfig.MOD_WIN;

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return;

        _draftVm.SetHotkey(mods, vk);
        HotkeyBox.Text = _draftVm.HotkeyDisplay;
        Keyboard.ClearFocus();
    }

    private void ClearHotkey_Click(object sender, RoutedEventArgs e)
    {
        _draftVm.ClearHotkey();
        HotkeyBox.Text = _draftVm.HotkeyDisplay;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(EditedProfile.Name))
            EditedProfile.Name = "Unbenanntes Profil";

        if (AudioEnableCheckBox.IsChecked != true)
        {
            EditedProfile.Audio.OutputDeviceId = null;
            EditedProfile.Audio.OutputDeviceName = null;
            EditedProfile.Audio.InputDeviceId = null;
            EditedProfile.Audio.InputDeviceName = null;
        }

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
