using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using KrioPC.Core.Localization;
using Application = System.Windows.Application;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Orientation = System.Windows.Controls.Orientation;
using Path = System.Windows.Shapes.Path;

namespace KrioPC.App.Views;

/// <summary>
/// Windows'un işletim sistemi diline bağlı kalan yerleşik MessageBox penceresi yerine,
/// KrioPC'nin seçili diline ve koyu temasına tam uyumlu uyarı/onay penceresi.
/// </summary>
public static class KrioDialog
{
    public static MessageBoxResult Show(
        string message,
        string title = "KrioPC",
        MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage icon = MessageBoxImage.Information)
    {
        var loc = LocalizationService.Instance;
        MessageBoxResult result = buttons switch
        {
            MessageBoxButton.YesNo => MessageBoxResult.No,
            MessageBoxButton.YesNoCancel or MessageBoxButton.OKCancel => MessageBoxResult.Cancel,
            _ => MessageBoxResult.OK
        };

        var app = Application.Current;
        Window? owner = app?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible)
                        ?? app?.MainWindow;
        if (owner is not null && !owner.IsVisible)
            owner = null;

        var win = new Window
        {
            Title = title,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = owner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = owner is null,
            Topmost = owner is null,
            Owner = owner,
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
            Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI")
        };

        (Color badgeColor, string glyph) = icon switch
        {
            MessageBoxImage.Error => (Color.FromRgb(220, 38, 38), "✕"),
            MessageBoxImage.Warning => (Color.FromRgb(245, 158, 11), "!"),
            MessageBoxImage.Question => (Color.FromRgb(2, 132, 199), "?"),
            _ => (Color.FromRgb(22, 163, 74), "i")
        };

        var outer = new Border
        {
            Margin = new Thickness(16),
            Padding = new Thickness(18),
            Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12)
        };

        var stack = new StackPanel();
        var bodyGrid = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var iconCircle = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(18),
            Background = new SolidColorBrush(badgeColor),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 14, 0),
            Child = new TextBlock
            {
                Text = glyph,
                Foreground = Brushes.White,
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetColumn(iconCircle, 0);
        bodyGrid.Children.Add(iconCircle);

        var msgText = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13.5,
            LineHeight = 20,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249))
        };
        Grid.SetColumn(msgText, 1);
        bodyGrid.Children.Add(msgText);
        stack.Children.Add(bodyGrid);

        var btnPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };

        Style? primaryStyle = app?.TryFindResource("PrimaryButton") as Style;
        Style? secondaryStyle = app?.TryFindResource("SecondaryButton") as Style;

        void AddBtn(string text, MessageBoxResult res, bool isPrimary, bool isCancel = false)
        {
            var b = new Button
            {
                Content = text,
                MinWidth = 88,
                Margin = new Thickness(8, 0, 0, 0),
                IsDefault = isPrimary,
                IsCancel = isCancel
            };
            if (isPrimary && primaryStyle is not null) b.Style = primaryStyle;
            else if (secondaryStyle is not null) b.Style = secondaryStyle;

            b.Click += (_, _) =>
            {
                result = res;
                win.Close();
            };
            btnPanel.Children.Add(b);
        }

        switch (buttons)
        {
            case MessageBoxButton.OK:
                AddBtn(loc["BtnOk"], MessageBoxResult.OK, true, true);
                break;
            case MessageBoxButton.OKCancel:
                AddBtn(loc["BtnCancel"], MessageBoxResult.Cancel, false, true);
                AddBtn(loc["BtnOk"], MessageBoxResult.OK, true);
                break;
            case MessageBoxButton.YesNo:
                AddBtn(loc["BtnNo"], MessageBoxResult.No, false, true);
                AddBtn(loc["BtnYes"], MessageBoxResult.Yes, true);
                break;
            case MessageBoxButton.YesNoCancel:
                AddBtn(loc["BtnCancel"], MessageBoxResult.Cancel, false, true);
                AddBtn(loc["BtnNo"], MessageBoxResult.No, false);
                AddBtn(loc["BtnYes"], MessageBoxResult.Yes, true);
                break;
        }

        stack.Children.Add(btnPanel);
        outer.Child = stack;
        win.Content = outer;
        win.ShowDialog();
        return result;
    }
}
