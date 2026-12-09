using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using _1RM.Utils;

namespace _1RM.View.Host.Overlay
{
    internal sealed class TabWindowOverlayAdapter : IOverlayTabBarAdapter, IDisposable
    {
        private readonly TabWindowView _owner;
        private readonly TabWindowViewModel _vm;
        private bool _disposed;

        public event PropertyChangedEventHandler? PropertyChanged;

        public ObservableCollection<IOverlayTabItem> Items { get; } = new();

        public TabWindowOverlayAdapter(TabWindowView owner)
        {
            _owner = owner;
            _vm = owner.GetViewModel();

            foreach (var item in _vm.Items)
                Items.Add(item);

            _vm.Items.CollectionChanged += VmItemsOnCollectionChanged;
            _vm.PropertyChanged += VmOnPropertyChanged;
            _vm.SettingsPage.GeneralSettingViewModel.PropertyChanged += GeneralSettingOnPropertyChanged;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _vm.Items.CollectionChanged -= VmItemsOnCollectionChanged;
            _vm.PropertyChanged -= VmOnPropertyChanged;
            _vm.SettingsPage.GeneralSettingViewModel.PropertyChanged -= GeneralSettingOnPropertyChanged;
        }

        private void VmItemsOnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add when e.NewItems != null:
                    for (int i = 0; i < e.NewItems.Count; i++)
                    {
                        if (e.NewItems[i] is IOverlayTabItem item)
                            Items.Insert(Math.Clamp(e.NewStartingIndex + i, 0, Items.Count), item);
                    }
                    break;
                case NotifyCollectionChangedAction.Remove when e.OldItems != null:
                    for (int i = 0; i < e.OldItems.Count; i++)
                    {
                        if (e.OldStartingIndex >= 0 && e.OldStartingIndex < Items.Count)
                            Items.RemoveAt(e.OldStartingIndex);
                    }
                    break;
                case NotifyCollectionChangedAction.Move when e.OldStartingIndex >= 0 && e.NewStartingIndex >= 0:
                    if (e.OldStartingIndex < Items.Count && e.NewStartingIndex < Items.Count)
                        Items.Move(e.OldStartingIndex, e.NewStartingIndex);
                    break;
                default:
                    Items.Clear();
                    foreach (var item in _vm.Items)
                        Items.Add(item);
                    break;
            }
        }

        private void VmOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(TabWindowViewModel.SelectedItem))
                OnPropertyChanged(nameof(SelectedItem));
            else if (e.PropertyName == nameof(TabWindowViewModel.IsTabBarOverlayPinned))
                OnPropertyChanged(nameof(IsTabBarOverlayPinned));
            else if (e.PropertyName == nameof(TabWindowViewModel.BtnCloseAllVisibility))
                OnPropertyChanged(nameof(BtnCloseAllVisibility));
            else if (e.PropertyName == nameof(TabWindowViewModel.WindowResizeMode))
            {
                OnPropertyChanged(nameof(BtnHostFullScreenVisibility));
                OnPropertyChanged(nameof(BtnMaximizeVisibility));
            }
        }

        private void GeneralSettingOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(_1RM.View.Settings.General.GeneralSettingViewModel.TabWindowAutoHideTabBar))
                OnPropertyChanged(nameof(IsAutoHideSettingChecked));
        }

        public IOverlayTabItem? SelectedItem
        {
            get => _vm.SelectedItem;
            set
            {
                if (value is TabItemViewModel tabItem)
                    _vm.SelectedItem = tabItem;
            }
        }

        public bool IsTabBarOverlayPinned
        {
            get => _vm.IsTabBarOverlayPinned;
            set => _vm.IsTabBarOverlayPinned = value;
        }

        public bool IsAutoHideSettingChecked
        {
            get => _vm.SettingsPage.GeneralSettingViewModel.TabWindowAutoHideTabBar;
            set => _vm.SettingsPage.GeneralSettingViewModel.TabWindowAutoHideTabBar = value;
        }

        public Visibility AutoHideOptionVisibility => Visibility.Visible;
        public Visibility BtnCloseAllVisibility => _vm.BtnCloseAllVisibility;

        public Visibility BtnHostFullScreenVisibility
            => _vm.WindowResizeMode == ResizeMode.NoResize ? Visibility.Collapsed : Visibility.Visible;

        public Visibility BtnRefitResolutionVisibility => Visibility.Visible;

        public Visibility BtnMaximizeVisibility
            => _vm.WindowResizeMode == ResizeMode.NoResize ? Visibility.Collapsed : Visibility.Visible;

        public string MinimizeButtonToolTip => IoC.Translate("Minimize");

        public ICommand CmdHostGoFullScreen => _vm.CmdHostGoFullScreen;
        public ICommand CmdCloseAll => _vm.CmdCloseAll;
        public ICommand CmdRefitResolution => _vm.CmdRefitResolution;
        public ICommand CmdGoMinimize => _vm.CmdGoMinimize;
        public ICommand CmdGoMaximize => _vm.CmdGoMaximize;
        public ICommand CmdClose => _vm.CmdClose;

        public bool MoveTab(int oldIndex, int newIndex) => _vm.MoveTab(oldIndex, newIndex);

        public void ActivateItem(IOverlayTabItem item)
        {
            if (item is TabItemViewModel tabItem && !ReferenceEquals(_vm.SelectedItem, tabItem))
                _vm.SelectedItem = tabItem;
        }

        public void ReconnectItem(IOverlayTabItem item)
        {
            if (item is TabItemViewModel tabItem)
                tabItem.Content.ReConn();
        }

        public void RefitItemResolution(IOverlayTabItem item)
        {
            ActivateItem(item);
            if (_vm.CmdRefitResolution.CanExecute(null))
                _vm.CmdRefitResolution.Execute(null);
        }

        public void SendCtrlAltDel(IOverlayTabItem item)
        {
            if (item is not TabItemViewModel tabItem)
                return;

            foreach (var entry in tabItem.Content.MenuItems)
            {
                if (entry is MenuItem existing && existing.Header?.ToString() == "Ctrl + Alt + Del" && existing.Command != null)
                {
                    if (existing.Command.CanExecute(existing.CommandParameter))
                        existing.Command.Execute(existing.CommandParameter);
                    break;
                }
            }
        }

        public void MinimizeSingleItem(IOverlayTabItem? item)
        {
            if (_vm.CmdGoMinimize.CanExecute(null))
                _vm.CmdGoMinimize.Execute(null);
        }

        public void EnterFullScreenCovering()
        {
            if (_vm.CmdEnterFullScreenCovering.CanExecute(null))
                _vm.CmdEnterFullScreenCovering.Execute(null);
        }

        public void FocusContentAfterOverlayInteraction()
        {
            _owner.FocusTabContentFromOverlay();
        }

        public IntPtr GetMonitorReferenceHwnd() => new WindowInteropHelper(_owner).Handle;

        public Visual? GetDpiReferenceVisual() => _owner;

        public ContextMenu BuildSavedConnectionsMenu(
            UIElement placementTarget,
            PlacementMode placement,
            Action? onOpened,
            Action? onClosed,
            Action? onSelectedExisting)
        {
            return _owner.BuildSavedConnectionsContextMenu(placementTarget, placement, onOpened, onClosed, onSelectedExisting);
        }

        private void OnPropertyChanged(string propertyName)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
