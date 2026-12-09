using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Media;
using _1RM.Model.Protocol.Base;
using _1RM.View.Host.Overlay;
using _1RM.View.Host.ProtocolHosts;
using Shawn.Utils;
using Shawn.Utils.Interface;
using Shawn.Utils.Wpf;

namespace _1RM.View.Host
{
    public class TabItemViewModel : DisposableViewModel, IOverlayTabItem
    {
        public TabItemViewModel(HostBase hostBase, string displayName)
        {
            Content = hostBase;
            DisplayName = displayName;
            ColorHex = hostBase.ProtocolServer.ColorHex;
            IconImg = hostBase.ProtocolServer.IconImg;
            Content.ProtocolServer.PropertyChanged += ProtocolServerOnPropertyChanged;
        }

        private void ProtocolServerOnPropertyChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (_isDisposed) return;

            if (args.PropertyName == nameof(ProtocolBase.DisplayName))
            {
                DisplayName = Content.ProtocolServer.DisplayName;
            }
        }

        public override void Dispose()
        {
            if (!_isDisposed)
            {
                Content.ProtocolServer.PropertyChanged -= ProtocolServerOnPropertyChanged;
                _isDisposed = true;
            }
            base.Dispose();
        }


        public string SessionKey => Content.ConnectionId;
        ImageSource? IOverlayTabItem.IconImg => IconImg;
        public bool IsConnecting => Content.Status == ProtocolHostStatus.Connecting || Content.Status == ProtocolHostStatus.Initializing;
        public bool CanReconnect => true;
        public bool CanRefitResolution => true;
        public bool CanSendCtrlAltDel => Content.MenuItems.OfType<MenuItem>().Any(m => m.Header?.ToString() == "Ctrl + Alt + Del" && m.Command != null);
        public bool CanMinimizeSingle => false;

        public string DisplayName
        {
            get => _displayName;
            private set
            {
                _displayName = value;
                RaisePropertyChanged();
            }
        }

        public HostBase Content { get; }
        /// <summary>
        /// tab title mark color
        /// </summary>
        public string ColorHex { get; }
        public System.Windows.Media.Imaging.BitmapSource? IconImg { get; }



        private RelayCommand? _cmdReconnect;
        private string _displayName;

        public RelayCommand CmdReconnect
        {
            get
            {
                return _cmdReconnect ??= new RelayCommand((o) =>
                {
                    Content.ReConn();
                });
            }
        }
    }
}