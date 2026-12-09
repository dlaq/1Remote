using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using _1RM.Model;
using _1RM.Model.Protocol.Base;
using _1RM.Utils;
using Stylet;

namespace _1RM.View.Host.Overlay
{
    internal static class SavedConnectionsMenuBuilder
    {
        public static ContextMenu Build(
            Func<ProtocolBase, bool> isAlreadyOpen,
            Action<ProtocolBase> onServerClicked,
            UIElement placementTarget,
            PlacementMode placement,
            Action? onOpenedAction = null,
            Action? onClosedAction = null)
        {
            var menu = new ContextMenu
            {
                PlacementTarget = placementTarget,
                Placement = placement,
                StaysOpen = false,
                MaxHeight = 520,
            };

            var servers = IoC.Get<GlobalData>().VmItemList
                .OrderBy(x => x.CustomOrder)
                .ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (servers.Count == 0)
            {
                menu.Items.Add(new MenuItem
                {
                    Header = IoC.Translate("No saved connections"),
                    IsEnabled = false,
                });
            }
            else
            {
                var checkFill = Application.Current?.TryFindResource("PrimaryTextBrush") as Brush ?? Brushes.White;
                foreach (var vm in servers)
                {
                    var capturedServer = vm.Server;
                    var isOpen = isAlreadyOpen(capturedServer);

                    var headerPanel = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    if (capturedServer.IconImg != null)
                    {
                        headerPanel.Children.Add(new Image
                        {
                            Source = capturedServer.IconImg,
                            Width = 14,
                            Height = 14,
                            Margin = new Thickness(0, 0, 6, 0),
                            VerticalAlignment = VerticalAlignment.Center,
                        });
                    }
                    headerPanel.Children.Add(new TextBlock
                    {
                        Text = vm.DisplayName,
                        VerticalAlignment = VerticalAlignment.Center,
                        FontWeight = isOpen ? FontWeights.SemiBold : FontWeights.Normal,
                    });
                    if (!string.IsNullOrWhiteSpace(vm.SubTitle)
                        && !string.Equals(vm.SubTitle, vm.DisplayName, StringComparison.Ordinal))
                    {
                        headerPanel.Children.Add(new TextBlock
                        {
                            Text = $"  ({vm.SubTitle})",
                            VerticalAlignment = VerticalAlignment.Center,
                            Opacity = 0.6,
                        });
                    }

                    var menuItem = new MenuItem
                    {
                        Header = headerPanel,
                    };
                    if (isOpen)
                    {
                        menuItem.Icon = new System.Windows.Shapes.Path
                        {
                            Width = 11,
                            Height = 11,
                            Stretch = Stretch.Uniform,
                            Fill = checkFill,
                            Data = Geometry.Parse("M 1,5 L 4.5,8.5 L 11,1.5 L 9.8,0.3 L 4.5,6.1 L 2.2,3.8 Z"),
                        };
                    }

                    menuItem.Click += (_, _) => onServerClicked(capturedServer);
                    menu.Items.Add(menuItem);
                }
            }

            menu.Opened += (_, _) => onOpenedAction?.Invoke();
            menu.Closed += (_, _) => onClosedAction?.Invoke();
            return menu;
        }
    }
}
