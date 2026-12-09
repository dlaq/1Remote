using System.ComponentModel;
using System.Windows.Media;

namespace _1RM.View.Host.Overlay
{
    public interface IOverlayTabItem : INotifyPropertyChanged
    {
        string SessionKey { get; }
        string DisplayName { get; }
        ImageSource? IconImg { get; }
        bool IsConnecting { get; }
        bool CanReconnect { get; }
        bool CanRefitResolution { get; }
        bool CanSendCtrlAltDel { get; }
        bool CanMinimizeSingle { get; }
    }
}
