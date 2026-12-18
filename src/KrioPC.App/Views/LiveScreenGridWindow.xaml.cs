using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KrioPC.Core.Localization;
using KrioPC.Core.Network;

namespace KrioPC.App.Views;

public sealed class LiveScreenTile : INotifyPropertyChanged
{
    private BitmapImage? _thumbnail;
    private string _statusText = "Görüntü bekleniyor...";

    public string MachineName { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public AgentStatusDto Agent { get; set; } = new();

    public BitmapImage? Thumbnail
    {
        get => _thumbnail;
        set
        {
            _thumbnail = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail)));
        }
    }

    public string StatusText
    {
        get => _statusText;
        set
        {
            _statusText = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusText)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class LiveScreenGridWindow : Window
{
    private readonly LanConsoleClient _client;
    private readonly string _secret;
    private readonly ObservableCollection<LiveScreenTile> _tiles = [];
    private readonly DispatcherTimer _timer;
    private bool _isRefreshing;
    private bool _isPaused;

    public LiveScreenGridWindow(LanConsoleClient client, string secret, IEnumerable<AgentStatusDto> targets)
    {
        InitializeComponent();
        _client = client;
        _secret = secret;

        foreach (AgentStatusDto t in targets)
        {
            _tiles.Add(new LiveScreenTile
            {
                MachineName = t.MachineName,
                Endpoint = t.Endpoint,
                Agent = t
            });
        }

        TilesItemsControl.ItemsSource = _tiles;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += async (_, _) => await RefreshAllAsync();

        Loaded += async (_, _) =>
        {
            await RefreshAllAsync();
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    private async Task RefreshAllAsync()
    {
        if (_isRefreshing || _isPaused || _tiles.Count == 0)
            return;

        _isRefreshing = true;
        try
        {
            Dictionary<string, RemoteCommandResponse> responses = await _client.SendBulkCommandAsync(
                _tiles.Select(t => t.Agent).ToList(),
                _secret,
                new RemoteCommandRequest { Action = "screenshot" });

            int okCount = 0;
            foreach (LiveScreenTile tile in _tiles)
            {
                if (responses.TryGetValue(tile.Endpoint, out RemoteCommandResponse? resp) &&
                    resp.Success &&
                    !string.IsNullOrWhiteSpace(resp.ScreenshotBase64))
                {
                    tile.Thumbnail = DecodeBase64Image(resp.ScreenshotBase64);
                    tile.StatusText = resp.Status?.OverallStatusText ?? $"Güncellendi ({DateTime.Now:HH:mm:ss})";
                    okCount++;
                }
                else
                {
                    tile.StatusText = resp?.Message ?? "Yanıt alınamadı";
                }
            }

            LiveStatusText.Text = LocalizationService.Instance.Format("LiveStatusUpdated", DateTime.Now.ToString("HH:mm:ss"), okCount, _tiles.Count);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private static BitmapImage? DecodeBase64Image(string base64)
    {
        try
        {
            byte[] bytes = Convert.FromBase64String(base64);
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private async void RefreshNowButton_Click(object sender, RoutedEventArgs e)
    {
        bool wasPaused = _isPaused;
        _isPaused = false;
        await RefreshAllAsync();
        _isPaused = wasPaused;
    }

    private void PauseToggleButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        _isPaused = !_isPaused;
        PauseToggleButton.Content = _isPaused ? loc["LiveBtnResume"] : loc["LiveBtnPause"];
        LiveStatusText.Text = _isPaused ? loc["LiveStatusPaused"] : loc["LiveStatusResumed"];
    }
}
