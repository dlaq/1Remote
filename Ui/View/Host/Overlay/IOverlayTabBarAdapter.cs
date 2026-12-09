using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace _1RM.View.Host.Overlay
{
    public interface IOverlayTabBarAdapter : INotifyPropertyChanged
    {
        ObservableCollection<IOverlayTabItem> Items { get; }
        IOverlayTabItem? SelectedItem { get; set; }

        bool IsTabBarOverlayPinned { get; set; }
        bool IsAutoHideSettingChecked { get; set; }

        Visibility AutoHideOptionVisibility { get; }
        Visibility BtnCloseAllVisibility { get; }
        Visibility BtnHostFullScreenVisibility { get; }
        Visibility BtnRefitResolutionVisibility { get; }
        Visibility BtnMaximizeVisibility { get; }

        string MinimizeButtonToolTip { get; }

        ICommand CmdHostGoFullScreen { get; }
        ICommand CmdCloseAll { get; }
        ICommand CmdRefitResolution { get; }
        ICommand CmdGoMinimize { get; }
        ICommand CmdGoMaximize { get; }
        ICommand CmdClose { get; }

        bool MoveTab(int oldIndex, int newIndex);
        void ActivateItem(IOverlayTabItem item);
        void ReconnectItem(IOverlayTabItem item);
        void RefitItemResolution(IOverlayTabItem item);
        void SendCtrlAltDel(IOverlayTabItem item);
        void MinimizeSingleItem(IOverlayTabItem? item);
        void EnterFullScreenCovering();
        void FocusContentAfterOverlayInteraction();

        IntPtr GetMonitorReferenceHwnd();
        Visual? GetDpiReferenceVisual();

        ContextMenu BuildSavedConnectionsMenu(
            UIElement placementTarget,
            PlacementMode placement,
            Action? onOpened,
            Action? onClosed,
            Action? onSelectedExisting);
    }
}
