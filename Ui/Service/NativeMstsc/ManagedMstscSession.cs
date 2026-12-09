using System;
using System.Diagnostics;
using System.Windows.Media;
using _1RM.Model.Protocol;
using _1RM.View.Host.Overlay;
using Shawn.Utils;

namespace _1RM.Service.NativeMstsc
{
    public sealed class ManagedMstscSession : NotifyPropertyChangedBase, IOverlayTabItem
    {
        private string _displayName = "";
        private ImageSource? _iconImg;
        private bool _isConnecting;
        private IntPtr _hwnd;

        public string SessionKey { get; }
        public bool IsExternal { get; }
        public int Pid { get; internal set; }
        public Process? Process { get; internal set; }
        public RDP? RdpSnapshot { get; internal set; }
        public string? ServerId { get; internal set; }
        public string? DataSourceName { get; internal set; }
        public string? TempRdpFilePath { get; internal set; }
        public DateTime LaunchedAt { get; } = DateTime.Now;

        public ManagedMstscSession(string sessionKey, string displayName, bool isExternal)
        {
            SessionKey = sessionKey;
            _displayName = displayName;
            IsExternal = isExternal;
        }

        public IntPtr Hwnd
        {
            get => _hwnd;
            internal set
            {
                if (_hwnd != value)
                {
                    _hwnd = value;
                    RaisePropertyChanged();
                    RaisePropertyChanged(nameof(CanSendCtrlAltDel));
                    RaisePropertyChanged(nameof(CanMinimizeSingle));
                }
            }
        }

        public string DisplayName
        {
            get => _displayName;
            internal set => SetAndNotifyIfChanged(ref _displayName, value);
        }

        public ImageSource? IconImg
        {
            get => _iconImg;
            internal set => SetAndNotifyIfChanged(ref _iconImg, value);
        }

        public bool IsConnecting
        {
            get => _isConnecting;
            internal set => SetAndNotifyIfChanged(ref _isConnecting, value);
        }

        public bool CanReconnect => !IsExternal && RdpSnapshot != null;
        public bool CanRefitResolution => false;
        public bool CanSendCtrlAltDel => Hwnd != IntPtr.Zero;
        public bool CanMinimizeSingle => Hwnd != IntPtr.Zero;
    }
}
