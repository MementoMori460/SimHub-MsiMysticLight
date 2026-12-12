using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SimHub.MsiMysticLight
{
    public sealed class ZoneOptionItem : INotifyPropertyChanged
    {
        private bool _isSelected;

        public string Key { get; set; }
        public string Label { get; set; }
        public bool IsAllSync { get; set; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    public partial class SettingsControl : UserControl
    {
        private readonly MsiMysticLightPlugin _plugin;
        private readonly ObservableCollection<ZoneOptionItem> _zoneItems = new ObservableCollection<ZoneOptionItem>();
        private DispatcherTimer _uiTimer;
        private string _lastZoneSignature = string.Empty;
        private bool _isSyncingIdleCombo;

        public SettingsControl()
        {
            InitializeComponent();
        }

        public SettingsControl(MsiMysticLightPlugin plugin) : this()
        {
            _plugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
            DataContext = _plugin.Settings;
            ZonesList.ItemsSource = _zoneItems;
            SyncIdleBehaviorCombo();
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            if (_plugin == null) return;

            SyncIdleBehaviorCombo();
            RefreshZonesListIfChanged(force: true);
            UpdateLiveIndicators();

            if (_uiTimer == null)
            {
                _uiTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(150)
                };
                _uiTimer.Tick += UiTimer_Tick;
            }
            _uiTimer.Start();
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            if (_uiTimer != null)
            {
                _uiTimer.Stop();
                _uiTimer.Tick -= UiTimer_Tick;
                _uiTimer = null;
            }

            if (_plugin?.Worker != null && _plugin.Worker.TestModeEnabled)
            {
                _plugin.Worker.SetTestMode(false, 0.0);
                ChkTestMode.IsChecked = false;
            }

            _plugin?.SaveSettingsNow();
        }

        private void UiTimer_Tick(object sender, EventArgs e)
        {
            if (_plugin?.Worker == null) return;

            if (ChkTestMode.IsChecked == true)
            {
                _plugin.Worker.SetTestMode(true, SliderTestRpm.Value);
            }

            RefreshZonesListIfChanged(force: false);
            UpdateLiveIndicators();
        }

        private void UpdateLiveIndicators()
        {
            var worker = _plugin?.Worker;
            if (worker == null) return;

            TxtStatus.Text = worker.StatusMessage ?? string.Empty;

            byte r = worker.CurrentR;
            byte g = worker.CurrentG;
            byte b = worker.CurrentB;
            ColorSwatch.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
            TxtLiveHex.Text = worker.CurrentColorHex;
            TxtLiveRpm.Text = $"Active RPM: {worker.ActiveRpmPercent:0}%";
        }

        private void RefreshZonesListIfChanged(bool force)
        {
            var worker = _plugin?.Worker;
            if (worker == null) return;

            var snapshot = worker.GetDiscoveredZonesSnapshot();
            string signature = string.Join("|", snapshot.Select(z => z.Key));
            if (!force && signature == _lastZoneSignature)
            {
                return;
            }

            _lastZoneSignature = signature;
            var selectedSet = new HashSet<string>(_plugin.Settings.SelectedZoneKeys ?? new List<string>(), StringComparer.OrdinalIgnoreCase);

            _zoneItems.Clear();
            foreach (var z in snapshot)
            {
                _zoneItems.Add(new ZoneOptionItem
                {
                    Key = z.Key,
                    Label = z.DisplayLabel,
                    IsAllSync = z.IsAllSync,
                    IsSelected = selectedSet.Contains(z.Key)
                });
            }

            TxtNoZones.Visibility = _zoneItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            _lastZoneSignature = string.Empty;
            _plugin?.Worker?.RequestRefresh();
            UpdateLiveIndicators();
        }

        private void TestMode_Changed(object sender, RoutedEventArgs e)
        {
            if (_plugin?.Worker == null) return;
            bool enabled = ChkTestMode.IsChecked == true;
            _plugin.Worker.SetTestMode(enabled, enabled ? SliderTestRpm.Value : 0.0);
        }

        private void ZoneCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox cb && cb.DataContext is ZoneOptionItem clicked)
            {
                if (clicked.IsAllSync && clicked.IsSelected)
                {
                    foreach (var item in _zoneItems)
                    {
                        if (!item.IsAllSync) item.IsSelected = false;
                    }
                }
                else if (!clicked.IsAllSync && clicked.IsSelected)
                {
                    foreach (var item in _zoneItems)
                    {
                        if (item.IsAllSync) item.IsSelected = false;
                    }
                }
            }
            PersistZoneSelections();
        }

        private void BtnSelectMotherboardOnly_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _zoneItems)
            {
                item.IsSelected = item.IsAllSync;
            }
            PersistZoneSelections();
        }

        private void BtnSelectAllZones_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _zoneItems)
            {
                item.IsSelected = !item.IsAllSync;
            }
            PersistZoneSelections();
        }

        private void PersistZoneSelections()
        {
            if (_plugin?.Settings == null) return;
            _plugin.Settings.HasUserZoneSelection = true;
            _plugin.Settings.SelectedZoneKeys = _zoneItems
                .Where(z => z.IsSelected)
                .Select(z => z.Key)
                .ToList();
            _plugin.SaveSettingsNow();
        }

        private void SyncIdleBehaviorCombo()
        {
            if (_plugin?.Settings == null || CmbIdleBehavior == null) return;
            _isSyncingIdleCombo = true;
            try
            {
                string targetTag = _plugin.Settings.IdleBehavior.ToString();
                foreach (ComboBoxItem item in CmbIdleBehavior.Items)
                {
                    if (string.Equals(item.Tag as string, targetTag, StringComparison.Ordinal))
                    {
                        CmbIdleBehavior.SelectedItem = item;
                        break;
                    }
                }
            }
            finally
            {
                _isSyncingIdleCombo = false;
            }
        }

        private void CmbIdleBehavior_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSyncingIdleCombo || _plugin?.Settings == null) return;
            if (CmbIdleBehavior.SelectedItem is ComboBoxItem item && item.Tag is string tag &&
                Enum.TryParse(tag, out IdleBehavior behavior))
            {
                _plugin.Settings.IdleBehavior = behavior;
                _plugin.SaveSettingsNow();
            }
        }
    }
}
