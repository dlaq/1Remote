using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using _1RM.Model;
using _1RM.Model.Protocol.Base;
using _1RM.Utils;
using _1RM.View.Host.Overlay;
using Shawn.Utils;
using Shawn.Utils.Wpf;

namespace _1RM.Service.NativeMstsc
{
    internal sealed class NativeMstscOverlayAdapter : NotifyPropertyChangedBase, IOverlayTabBarAdapter, IDisposable
    {
        private readonly NativeMstscSessionService _sessionService;
        private readonly NativeMstscOverlayController _controller;
        private readonly ConfigurationService _configurationService;
        private ManagedMstscSession? _pendingSwitchSession;
        private bool _disposed;

        public ObservableCollection<IOverlayTabItem> Items { get; } = new();

        public NativeMstscOverlayAdapter(
            NativeMstscSessionService sessionService,
            NativeMstscOverlayController controller,
            ConfigurationService configurationService)
        {
            _sessionService = sessionService;
            _controller = controller;
            _configurationService = configurationService;

            foreach (var s in _sessionService.Sessions)
                Items.Add(s);

            _sessionService.Sessions.CollectionChanged += SessionsOnCollectionChanged;
            _sessionService.ActiveSessionChanged += SessionServiceOnActiveSessionChanged;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _sessionService.Sessions.CollectionChanged -= SessionsOnCollectionChanged;
            _sessionService.ActiveSessionChanged -= SessionServiceOnActiveSessionChanged;
        }

        private void SessionsOnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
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
                    foreach (var s in _sessionService.Sessions)
                        Items.Add(s);
                    break;
            }
            RaisePropertyChanged(nameof(BtnCloseAllVisibility));
        }

        private void SessionServiceOnActiveSessionChanged(ManagedMstscSession? session)
        {
            RaisePropertyChanged(nameof(SelectedItem));
        }

        public IOverlayTabItem? SelectedItem
        {
            get => _sessionService.ActiveSession;
            set
            {
                if (value is ManagedMstscSession session)
                    _controller.SwitchToSession(session);
            }
        }

        public bool IsTabBarOverlayPinned
        {
            get => _configurationService.General.TabBarOverlayPinned;
            set
            {
                if (_configurationService.General.TabBarOverlayPinned == value)
                    return;
                _configurationService.General.TabBarOverlayPinned = value;
                _configurationService.Save();
                RaisePropertyChanged();
                _controller.OnPinnedChanged(value);
            }
        }

        public bool IsAutoHideSettingChecked
        {
            get => _configurationService.General.TabWindowAutoHideTabBar;
            set { }
        }

        public Visibility AutoHideOptionVisibility => Visibility.Collapsed;
        public Visibility BtnCloseAllVisibility => Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility BtnHostFullScreenVisibility => Visibility.Collapsed;
        public Visibility BtnRefitResolutionVisibility => Visibility.Collapsed;
        public Visibility BtnMaximizeVisibility => Visibility.Collapsed;

        public string MinimizeButtonToolTip
            => IoC.Translate("Minimize all full-screen sessions to desktop (Right-click: current only)");

        private ICommand? _cmdNoOp;
        private ICommand NoOpCommand => _cmdNoOp ??= new RelayCommand(_ => { }, _ => false);

        public ICommand CmdHostGoFullScreen => NoOpCommand;
        public ICommand CmdRefitResolution => NoOpCommand;
        public ICommand CmdGoMaximize => NoOpCommand;

        private ICommand? _cmdGoMinimize;
        public ICommand CmdGoMinimize => _cmdGoMinimize ??= new RelayCommand(_ =>
        {
            _controller.MinimizeAllAndHideBar();
        });

        private ICommand? _cmdClose;
        public ICommand CmdClose => _cmdClose ??= new RelayCommand(o =>
        {
            ManagedMstscSession? target = o is string key
                ? _sessionService.Sessions.FirstOrDefault(s => s.SessionKey == key)
                : _sessionService.ActiveSession;
            if (target == null)
                return;

            if (App.ExitingFlag == false)
            {
                var msg = string.Format(IoC.Translate("Are you sure you want to disconnect '{0}'?"), target.DisplayName);
                if (!_controller.ConfirmOverFullScreen(msg))
                    return;
            }
            _sessionService.CloseSession(target);
        });

        private ICommand? _cmdCloseAll;
        public ICommand CmdCloseAll => _cmdCloseAll ??= new RelayCommand(_ =>
        {
            if (_sessionService.Sessions.Count == 0)
                return;

            if (App.ExitingFlag == false)
            {
                var msg = string.Format(IoC.Translate("Are you sure you want to disconnect all {0} sessions?"), _sessionService.Sessions.Count);
                if (!_controller.ConfirmOverFullScreen(msg))
                    return;
            }
            _sessionService.CloseAllSessions();
        });

        public bool MoveTab(int oldIndex, int newIndex) => _sessionService.MoveSession(oldIndex, newIndex);

        public void ActivateItem(IOverlayTabItem item)
        {
            if (item is ManagedMstscSession session)
            {
                // Defer cross-process SetForegroundWindow until MouseUp so TabStrip.CaptureMouse() is preserved for drag-reorder.
                _pendingSwitchSession = session;
                _sessionService.SetActiveSessionHint(session);
            }
        }

        public void ReconnectItem(IOverlayTabItem item)
        {
            if (item is ManagedMstscSession session)
                _sessionService.ReconnectSession(session);
        }

        public void RefitItemResolution(IOverlayTabItem item)
        {
            // Native mstsc handles full-screen resolution directly
        }

        public void SendCtrlAltDel(IOverlayTabItem item)
        {
            if (item is ManagedMstscSession session)
                _sessionService.SendCtrlAltDel(session);
        }

        public void MinimizeSingleItem(IOverlayTabItem? item)
        {
            if (item is ManagedMstscSession session)
                _controller.MinimizeSingleSession(session);
        }

        public void EnterFullScreenCovering()
        {
            // Already in native full-screen
        }

        public void FocusContentAfterOverlayInteraction()
        {
            var pending = _pendingSwitchSession;
            _pendingSwitchSession = null;
            if (pending != null)
            {
                _controller.SwitchToSession(pending);
                return;
            }
            _controller.RefocusActiveSession();
        }

        public IntPtr GetMonitorReferenceHwnd() => _controller.GetActiveMonitorReferenceHwnd();

        public Visual? GetDpiReferenceVisual() => null;

        public ContextMenu BuildSavedConnectionsMenu(
            UIElement placementTarget,
            PlacementMode placement,
            Action? onOpened,
            Action? onClosed,
            Action? onSelectedExisting)
        {
            return SavedConnectionsMenuBuilder.Build(
                isAlreadyOpen: server => _sessionService.IsServerOpen(server),
                onServerClicked: server =>
                {
                    var open = _sessionService.Sessions.FirstOrDefault(s =>
                        string.Equals(s.ServerId, server.Id, StringComparison.Ordinal)
                        && string.Equals(s.DataSourceName ?? "", server.DataSource?.DataSourceName ?? "", StringComparison.Ordinal));
                    if (open != null)
                    {
                        _controller.SwitchToSession(open);
                        onSelectedExisting?.Invoke();
                        return;
                    }
                    GlobalEventHelper.OnRequestServerConnect?.Invoke(server, fromView: "NativeMstscOverlay");
                },
                placementTarget: placementTarget,
                placement: placement,
                onOpenedAction: onOpened,
                onClosedAction: onClosed);
        }
    }
}
