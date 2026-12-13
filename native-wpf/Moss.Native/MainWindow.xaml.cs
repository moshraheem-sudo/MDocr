using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Documents;
using System.IO.Compression;
using System.Xml.Linq;
using System.Windows.Shapes;
using Forms = System.Windows.Forms;
using WpfPoint = System.Windows.Point;
using WpfRectangle = System.Windows.Shapes.Rectangle;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using Path = System.IO.Path;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FlowDirection = System.Windows.FlowDirection;
using Cursors = System.Windows.Input.Cursors;
using Clipboard = System.Windows.Clipboard;
using DataFormats = System.Windows.DataFormats;
using Application = System.Windows.Application;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using MessageBox = System.Windows.MessageBox;
using TextBox = System.Windows.Controls.TextBox;

namespace Moss.Native;

public sealed class PageThumb : INotifyPropertyChanged
{
    public int Index { get; init; }
    public string Label { get; init; } = "";
    BitmapSource? _thumbnail;
    public BitmapSource? Thumbnail { get => _thumbnail; set { _thumbnail = value; PropertyChanged?.Invoke(this, new(nameof(Thumbnail))); } }
    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow : Window
{
    string? _pdf;
    BitmapSource? _currentImage;
    BitmapSource? _selectedRegion;
    int _page, _pages, _rotation;
    Process? _worker;
    WpfPoint _start;
    WpfRectangle? _selection;
    readonly HashSet<PageThumb> _thumbnailInFlight = [];
    readonly Queue<PageThumb> _thumbCache = new();
    readonly SemaphoreSlim _thumbGate = new(1);
    readonly SemaphoreSlim _workerGate = new(1, 1);
    CancellationTokenSource? _extractCts;
    bool _fitWidth = true, _fitPage, _suppressOutputChange;
    string _originalText = "";
    string _lastEngine = "";
    public sealed class PageExtraction
    {
        public int Number { get; init; }
        public string Original { get; set; } = "";
        public string Formatted { get; set; } = "";
        public string Engine { get; set; } = "";
        public string Status { get; set; } = "complete";
        public double Seconds { get; set; }
        public string? Error { get; set; }
    }
    List<PageExtraction> _pageSections = [];
    List<PageExtraction> _pendingSections = [];
    readonly Dictionary<int, PageExtraction> _livePages = [];
    // Pages already appended to the RichEditor FlowDocument during this run
    // (progressive page-by-page display; cleared on each new extraction and
    // reseeded whenever LoadRichDocument rebuilds the document).
    readonly HashSet<int> _richAppendedPages = [];
    readonly List<int> _failedPages = [];
    bool _extractRunning, _userEditedDuringExtraction, _expandedEditor, _hasEdits;
    string _editedText = "";
    int _nextAppendPage = -1, _completedPages, _totalPagesForProgress;
    Stopwatch? _extractTimer;
    EngineKind _lastFailedEngine = EngineKind.Auto; int _lastFailedDpi = 300;
    string? _formattedText;
    bool _modelReady, _downloadRunning, _paddleReady, _tessFastReady, _tessBestReady;
    // EasyOCR (index 9, appended): lazy isolated Python worker, CPU-only.
    bool _easyReady, _englishReady, _standardReady;
    bool _padEnReady, _sqTinyReady, _sqSmallReady, _sqMediumReady;
    Process? _easyOcr;
    NuqtaWorker? _nuqtaWorker;
    bool _nuqta08Ready, _nuqta4bReady;
    readonly SemaphoreSlim _easyGate = new(1);
    readonly object _easyStderrLock = new();
    readonly Queue<string> _easyStderr = new();
    Forms.NotifyIcon? _snipTrayIcon;
    Window? _floatingSnipWindow;
    bool _allowApplicationExit, _snipInProgress;
    EngineKind? _immediateEngineOverride;
    // Selection-guard state: readiness is only enforced after the startup
    // probes finish, so restoring a saved engine never triggers a revert.
    bool _readinessKnown;
    bool _suppressEngineGuard;
    int _lastEngineIndex;
    bool _editorFontLoaded;
    double _pagesWidth = 125, _resultsWidth = 390;

    void TogglePages_Click(object sender, RoutedEventArgs e)
    {
        if (Pages.Visibility == Visibility.Visible)
        {
            _pagesWidth = Math.Max(125, PagesColumn.ActualWidth);
            Pages.Visibility = Visibility.Collapsed;
            PagesColumn.Width = new GridLength(30);
        }
        else
        {
            PagesColumn.Width = new GridLength(_pagesWidth);
            Pages.Visibility = Visibility.Visible;
        }
    }

    void ToggleResults_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsBody.Visibility == Visibility.Visible)
        {
            _resultsWidth = Math.Max(280, ResultsColumn.ActualWidth);
            ResultsBody.Visibility = Visibility.Collapsed;
            ResultsHeading.Visibility = Visibility.Collapsed;
            MaximizeEditorButton.Visibility = Visibility.Collapsed;
            ResultsPane.Padding = new Thickness(0);
            ResultsColumn.Width = new GridLength(30);
        }
        else
        {
            ResultsColumn.Width = new GridLength(_resultsWidth);
            ResultsBody.Visibility = Visibility.Visible;
            ResultsHeading.Visibility = Visibility.Visible;
            MaximizeEditorButton.Visibility = Visibility.Visible;
            ResultsPane.Padding = new Thickness(6);
        }
    }

    void CopyMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button button && button.ContextMenu is not null)
        {
            button.ContextMenu.PlacementTarget = button;
            button.ContextMenu.IsOpen = true;
        }
    }

    void ExportMenu_Click(object sender, RoutedEventArgs e) => CopyMenu_Click(sender, e);

    public MainWindow()
    {
        InitializeComponent();
        Loaded += Window_Loaded;
        Closing += Window_Closing;
        SystemEvents.SessionEnding += SystemSessionEnding;
        Closed += (_, _) =>
        {
            SystemEvents.SessionEnding -= SystemSessionEnding;
            ResetSurface(false); _pdf = null;
            try { _worker?.Kill(true); } catch { }
            StopEasyOcr();
            try { _nuqtaWorker?.StopAsync().GetAwaiter().GetResult(); } catch { }
            if (_snipTrayIcon is not null) { _snipTrayIcon.Visible = false; _snipTrayIcon.Dispose(); _snipTrayIcon = null; }
        };
        InitializeSnipTray();
    }

    void SystemSessionEnding(object? sender, SessionEndingEventArgs e) => _allowApplicationExit = true;

    void About_Click(object sender, RoutedEventArgs e)
    {
        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        MessageBox.Show(this, $"MDocr v1.0\nVersion {version?.ToString(3) ?? "1.0.0"}\nDocument OCR for Arabic and English.",
            "About MDocr", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    void InitializeSnipTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Show MDocr v1.0", null, (_, _) => Dispatcher.BeginInvoke(new Action(ShowMainWindow)));
        menu.Items.Add("Smart Snip", null, (_, _) => Dispatcher.BeginInvoke(new Action(() => _ = RunSmartSnipAsync())));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit MDocr v1.0", null, (_, _) => Dispatcher.BeginInvoke(new Action(ExitApplication)));
        _snipTrayIcon = new Forms.NotifyIcon
        {
            Text = "MDocr v1.0 · Smart Snip",
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application,
            ContextMenuStrip = menu
        };
        _snipTrayIcon.DoubleClick += (_, _) => Dispatcher.BeginInvoke(new Action(ShowMainWindow));
    }

    void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowApplicationExit) return;
        e.Cancel = true;
        Hide();
        _snipTrayIcon!.Visible = true;
        EnsureFloatingSnipWindow().Show();
    }

    Window EnsureFloatingSnipWindow()
    {
        if (_floatingSnipWindow is not null) return _floatingSnipWindow;
        var button = new System.Windows.Controls.Button
        {
            Content = "✂",
            Width = 54,
            Height = 54,
            FontSize = 27,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(45, 105, 220)),
            BorderThickness = new Thickness(0),
            ToolTip = "Ready for Smart Snip: open the target window, then click and drag here"
        };
        button.Click += (_, _) => _ = RunSmartSnipAsync();
        var screen = Forms.Screen.PrimaryScreen?.WorkingArea ?? Forms.SystemInformation.WorkingArea;
        _floatingSnipWindow = new Window
        {
            Title = "MDocr Smart Snip",
            Icon = this.Icon,
            Width = 62,
            Height = 62,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = screen.Right - 78,
            Top = screen.Top + (screen.Height - 62) / 2,
            Content = button
        };
        _floatingSnipWindow.Closing += (_, args) =>
        {
            if (!_allowApplicationExit) { args.Cancel = true; _floatingSnipWindow.Hide(); }
        };
        return _floatingSnipWindow;
    }

    void ShowMainWindow()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    void ExitApplication()
    {
        _allowApplicationExit = true;
        _floatingSnipWindow?.Close();
        Close();
    }

    async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Maximized;
        RestoreUiSettings();
        OcrEngineChoice.SelectionChanged += OcrEngineChoice_Changed;
        await CheckModel();
        await CheckPaddle();
        await CheckPaddleProfiles();
        await CheckTesseract();
        CheckEasy();
        CheckNuqtaProfiles();
        _readinessKnown = true;
        _lastEngineIndex = OcrEngineChoice.SelectedIndex;
        UpdateSelectedModelLabels(SelectedEngine());
        UpdateImageView();
    }

    static IEnumerable<string> AppDirectories()
    {
        var starts = new[] { AppContext.BaseDirectory, Path.GetDirectoryName(Environment.ProcessPath) }
            .Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>();
        return starts.SelectMany(start =>
        {
            var dirs = new List<string>();
            for (var d = new DirectoryInfo(start); d is not null; d = d.Parent) dirs.Add(d.FullName);
            return dirs;
        }).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    static string ResolveWorkerPath()
    {
        var directories = AppDirectories().ToArray();
        var adjacent = directories.Select(d => Path.Combine(d, "moss-ocr-studio.exe"));
        var projectRelease = directories.Select(d => Path.Combine(d, "src-tauri", "target", "release", "moss-ocr-studio.exe"));
        var candidate = adjacent.Concat(projectRelease).FirstOrDefault(File.Exists);
        if (candidate is null) throw new FileNotFoundException("Local OCR/PDF worker was not found beside the application or in its project Release output.");
        return Path.GetFullPath(candidate);
    }

    static readonly Lazy<string> ActiveStorage = new(LocateDataDirectory);
    internal static string ResolveDataDirectory() => ActiveStorage.Value;
    internal static string StorageConfigPath => File.Exists(Path.Combine(AppContext.BaseDirectory,"no-models.flag"))
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MOSS OCR Studio","storage.txt")
        : Path.Combine(AppContext.BaseDirectory,"storage.txt");
    static string LocateDataDirectory()
    {
        var config = StorageConfigPath;
        if (File.Exists(config)) return Path.GetFullPath(File.ReadAllText(config).Trim());
        if (File.Exists(Path.Combine(AppContext.BaseDirectory,"no-models.flag")))
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MOSS OCR Studio","data");
        var configured = Environment.GetEnvironmentVariable("MOSS_DATA_DIR");
        if (string.IsNullOrWhiteSpace(configured))
        {
            foreach (var dir in AppDirectories())
            {
                var settings = Path.Combine(dir, "data", "settings.json");
                try
                {
                    if (File.Exists(settings))
                    {
                        using var json = JsonDocument.Parse(File.ReadAllText(settings));
                        configured = json.RootElement.GetProperty("model_storage_path").GetString();
                        if (!string.IsNullOrWhiteSpace(configured)) break;
                    }
                }
                catch (Exception ex) { Debug.WriteLine($"Ignoring unreadable model storage settings: {ex.Message}"); }
            }
        }
        if (!string.IsNullOrWhiteSpace(configured)) return Path.GetFullPath(configured);
        foreach (var dir in AppDirectories())
        {
            var data = Path.Combine(dir, "data");
            if (File.Exists(Path.Combine(data, "models", "ocria-nano", "manifest.json"))) return data;
        }
        return string.IsNullOrWhiteSpace(configured) ? Path.Combine(AppContext.BaseDirectory, "data") : Path.GetFullPath(configured);
    }

    Process Worker()
    {
        if (_worker is { HasExited: false }) return _worker;
        var exe = ResolveWorkerPath();
        _worker = new Process
        {
            StartInfo = new ProcessStartInfo(exe, "--worker")
            {
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true, CreateNoWindow = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            }
        };
        var configuredData = ResolveDataDirectory();
        _worker.StartInfo.Environment["MOSS_TESSERACT_EXE"] = ModelRegistry.TesseractExe;
        _worker.StartInfo.Environment["MOSS_DATA_DIR"] = configuredData;
        _worker.StartInfo.Environment["LITEPARSE_MODEL_DIR"] = Path.Combine(configuredData, "models");
        _worker.StartInfo.Environment["ORT_DISABLE_TELEMETRY"] = "1";
        _worker.Start();
        _worker.BeginErrorReadLine();
        return _worker;
    }

    async Task<JsonElement> Call(object request, CancellationToken waitToken = default)
    {
        await _workerGate.WaitAsync(waitToken);
        try
        {
            var proc = Worker();
            var json = await Task.Run(() => JsonSerializer.Serialize(request),waitToken).ConfigureAwait(false);
            await proc.StandardInput.WriteLineAsync(json).ConfigureAwait(false);
            var line = await proc.StandardOutput.ReadLineAsync().ConfigureAwait(false);
            waitToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line)) throw new InvalidOperationException("The local OCR worker closed its response stream");
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (!root.GetProperty("ok").GetBoolean()) throw new InvalidOperationException(root.GetProperty("error").GetString());
            return root.GetProperty("result").Clone();
        }
        finally { _workerGate.Release(); }
    }

    async Task CheckModel()
    {
        ModelStatusIcon.Text = "◌"; ModelStatusIcon.Foreground = Brushes.DarkOrange; ModelStatus.Text = "OCRia 1.5 Loading…"; _modelReady = false;
        ToolbarModelStatus.Text = "OCRia 1.5 · Checking";
        try
        {
            var response = await Call(new { cmd = "status" });
            var model = response.GetProperty("model"); var state = model.GetProperty("state").GetString();
            if (state == "missing")
            {
                ModelStatusIcon.Text = "○"; ModelStatusIcon.Foreground = Brushes.Gray; ModelStatus.Text = "OCRia 1.5 Not Installed"; ToolbarModelStatus.Text = "OCRia 1.5 · Not Installed"; return;
            }
            if (state != "installed" || !model.GetProperty("verified").GetBoolean())
            {
                ModelStatusIcon.Text = "!"; ModelStatusIcon.Foreground = Brushes.OrangeRed; ModelStatus.Text = "OCRia 1.5 Corrupted";
                ToolbarModelStatus.Text = "OCRia 1.5 · Corrupted";
                StatusText.Content = model.TryGetProperty("error", out var error) ? error.GetString() : "Model integrity verification failed"; return;
            }
            ModelStatusIcon.Text = "✓"; ModelStatusIcon.Foreground = (Brush)FindResource("AccentBrush"); ModelStatus.Text = "OCRia 1.5 Installed · Loading";
            await Call(new { cmd = "prepare_model" });
            _modelReady = true; ModelStatusIcon.Foreground = (Brush)FindResource("SuccessBrush"); ModelStatus.Text = "OCRia 1.5 Installed · Ready";
            ToolbarModelStatus.Text = "OCRia 1.5 · Ready";
            StatusText.Content = "Model integrity verified; local OCR engine ready";
        }
        catch (Exception ex)
        {
            ModelStatusIcon.Text = "!"; ModelStatusIcon.Foreground = Brushes.OrangeRed;
            ModelStatus.Text = "OCRia 1.5 Load Failed"; _modelReady = false; StatusText.Content = ex.Message;
            ToolbarModelStatus.Text = "OCRia 1.5 · Failed";
        }
    }

    async void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Supported files|*.pdf;*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp;*.webp|PDF files|*.pdf|Images|*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp;*.webp|All files|*.*",
            CheckFileExists = true, Multiselect = false
        };
        if (dialog.ShowDialog(this) == true) await OpenDocument(dialog.FileName);
    }

    async Task OpenDocument(string path)
    {
        if (string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase)) await OpenPdf(path);
        else await OpenImageFile(path);
    }

    async Task OpenPdf(string path)
    {
        var id = ++_opening;
        var candidate = Path.GetFullPath(path);
        try
        {
            StatusText.Content = $"Opening {Path.GetFileName(candidate)}…";
            var result = await Call(new { cmd = "page_count", path = candidate });
            var count = result.GetProperty("pages").GetInt32();
            if (count <= 0) throw new InvalidDataException("PDF has no pages");
            if (id != _opening || !ConfirmReplaceDocument("Open document")) return;
            _session++;
            _extractCts?.Cancel();
            _extractRunning = _hasEdits = _richDirty = false;
            ResetSurface(true);
            _pdf = candidate; _currentImage = _selectedRegion = null; _rotation = _page = 0; _pages = count;
            ResetResults();
            _tops = new double[count + 1];
            // Unknown page dimensions remain metadata-only until a page enters
            // the viewport or the user jumps to it.
            _aspect = new double[count];
            ExtractionMode.SelectedIndex = 4;
            PdfPage.Source = null; Pages.Items.Clear(); ViewerHint.Visibility = Visibility.Collapsed;
            for (var i = 0; i < _pages; i++) Pages.Items.Add(new PageThumb { Index = i, Label = $"Page {i + 1}" });
            Pages.SelectedIndex = 0; PageLabel.Text = $"1 / {_pages}"; StatusText.Content = Path.GetFileName(path);
            await RenderPdfPage();
        }
        catch (Exception ex) { if (id != _opening) return; StatusText.Content = ex.Message; MessageBox.Show(this, ex.Message, "PDF open failed", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    async Task OpenImageFile(string path)
    {
        var id = ++_opening;
        var candidate = Path.GetFullPath(path);
        try
        {
            StatusText.Content = $"Opening {Path.GetFileName(candidate)}…";
            BitmapSource bitmap;
            try { bitmap = await Task.Run(() => LoadWpfBitmap(candidate)); }
            catch
            {
                var decoded = await Call(new { cmd = "load_image", path = candidate });
                var bytes = Convert.FromBase64String(decoded.GetProperty("data").GetString()!);
                bitmap = await Task.Run(() => PixelsToBitmap(bytes, decoded.GetProperty("width").GetInt32(), decoded.GetProperty("height").GetInt32()));
            }
            if (id != _opening || !ConfirmReplaceDocument("Open document")) return;
            _session++; _extractCts?.Cancel();
            _extractRunning = _hasEdits = _richDirty = false;
            ResetResults();
            ShowImage(bitmap, Path.GetFileName(candidate)); StatusText.Content = Path.GetFileName(candidate);
        }
        catch (Exception ex) { StatusText.Content = $"Image open failed: {ex.Message}"; }
    }

    static BitmapSource LoadWpfBitmap(string path)
    {
        var bitmap = new BitmapImage(); bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.CreateOptions = BitmapCreateOptions.PreservePixelFormat; bitmap.UriSource = new Uri(path, UriKind.Absolute);
        bitmap.EndInit(); bitmap.Freeze(); return bitmap;
    }

    void ShowImage(BitmapSource bitmap, string label)
    {
        ResetSurface(false); _pdf = null; _currentImage = bitmap; _selectedRegion = null; _rotation = 0; _page = 0; _pages = 1;
        _livePages.Clear();
        _failedPages.Clear(); _pendingSections = _pageSections = []; _richAppendedPages.Clear();
        ExtractionMode.SelectedIndex = 0;
        ViewerHint.Visibility = Visibility.Collapsed; Pages.Items.Clear(); _thumbnailInFlight.Clear();
        Pages.Items.Add(new PageThumb { Index = 0, Label = label, Thumbnail = CreateThumbnail(bitmap) });
        Pages.SelectedIndex = 0; PageLabel.Text = "Image"; UpdateImageView();
    }

    bool ConfirmReplaceDocument(string caption)
    {
        if (_extractRunning && MessageBox.Show(this,"Cancel the current extraction and replace this document?",caption,
            MessageBoxButton.YesNo,MessageBoxImage.Warning) != MessageBoxResult.Yes) return false;
        if ((_hasEdits || _richDirty) && MessageBox.Show(this,"Discard unsaved OCR edits?",caption,
            MessageBoxButton.YesNo,MessageBoxImage.Warning) != MessageBoxResult.Yes) return false;
        return true;
    }

    static BitmapSource CreateThumbnail(BitmapSource source)
    {
        var factor = Math.Min(150d / Math.Max(1, source.PixelWidth), 120d / Math.Max(1, source.PixelHeight));
        var transformed = new TransformedBitmap(source, new ScaleTransform(factor, factor)); transformed.Freeze(); return transformed;
    }

    readonly Dictionary<int, System.Windows.Controls.Image> _tiles = new();
    readonly HashSet<int> _failedTiles = new();
    readonly Dictionary<(int Page,int Rotation,int Width),BitmapSource> _renderCache = new();
    readonly Queue<(int Page,int Rotation,int Width)> _renderCacheOrder = new();
    double[] _tops = [], _aspect = [];
    bool _syncPages, _painting;
    int _documentId;
    double _viewWidth;
    System.Windows.Controls.Image? _dragPage;
        int _regionWidth, _regionPage;

    void ResetSurface(bool pdf)
    {
        _documentId++;
        _thumbCache.Clear();
        _renderCache.Clear(); _renderCacheOrder.Clear();
        _pages = 0; _page = 0; _rotation = 0;
        _tops = _aspect = [];
        ClearTiles();
        Paper.Visibility = pdf ? Visibility.Visible : Visibility.Collapsed;
        ImageSurface.Visibility = pdf ? Visibility.Collapsed : Visibility.Visible;
        DocumentScroll.ScrollToHome();
    }

    void ClearTiles()
    {
        ClearSelection();
        _dragPage?.ReleaseMouseCapture();
        _dragPage = null;
        _selection = null;
        SelectionCanvas.Children.Clear();
        Paper.Children.Clear();
        _tiles.Clear();
        _failedTiles.Clear();
        Paper.Cursor = PdfPage.Cursor = Cursors.Arrow;
    }

    double PageWidth(int i) => _fitPage
        ? Math.Min(_viewWidth, Math.Max(1, Viewer.ActualHeight - 34) * (_aspect[i] > 0 ? _aspect[i] : .707))
        : _viewWidth;

    double PageScrollFraction(int page)
    {
        if (page < 0 || page >= _pages || _tops.Length != _pages + 1) return 0;
        var top = _tops[page];
        var bottom = _tops[page + 1];
        var span = bottom - top;
        if (!double.IsFinite(top) || !double.IsFinite(span) || span <= 0) return 0;
        var fraction = (DocumentScroll.VerticalOffset - top) / span;
        return double.IsFinite(fraction) ? Math.Clamp(fraction, 0, 1) : 0;
    }

    void ScrollToDocumentOffset(double offset) =>
        DocumentScroll.ScrollToVerticalOffset(double.IsFinite(offset) ? Math.Max(0, offset) : 0);

    void LayoutPages(int anchor, double fraction)
    {
        if (anchor < 0 || anchor >= _pages || _tops.Length != _pages + 1) return;
        if (!double.IsFinite(_viewWidth) || _viewWidth <= 0) _viewWidth = 120;
        if (!double.IsFinite(fraction)) fraction = 0;
        fraction = Math.Clamp(fraction, 0, 1);
        // Recompute the inexpensive page-offset index from the beginning: a newly
        // measured page can change offsets for every later page.
        _tops[0] = 0;
        for (int i = 0; i < _pages; i++)
            _tops[i+1] = _tops[i] + _viewWidth / (_aspect[i] > 0 ? _aspect[i] : .707) + 14;
        Paper.Height = _tops[_pages];
        Paper.Width = _viewWidth;
        foreach (var (i, image) in _tiles)
        {
            image.Width = PageWidth(i);
            image.Height = image.Width / (_aspect[i] > 0 ? _aspect[i] : .707);
            Canvas.SetTop(image, _tops[i]);
            Canvas.SetLeft(image, (_viewWidth - image.Width) / 2);
        }
        if (_tiles.Count > 0) Paper.Height = _tops[_pages];
        var offset = _tops[anchor] + fraction * (_tops[anchor+1] - _tops[anchor]);
        ScrollToDocumentOffset(offset);
        ShowViewport(double.IsFinite(offset) ? Math.Max(0, offset) : 0);
    }

    Task RenderPdfPage()
    {
        if (_pdf == null || _pages == 0) return Task.CompletedTask;
        var compatibleLayout = _tops.Length == _pages + 1 && _aspect.Length == _pages;
        var fraction = !compatibleLayout ? 0 : PageScrollFraction(_page);
        ClearTiles();
        _viewWidth = Math.Max(120, Viewer.ActualWidth - 36) * (_fitWidth || _fitPage ? 1 : ZoomSlider.Value);
        if (!compatibleLayout)
        {
            _aspect = Enumerable.Repeat(0d,_pages).ToArray();
            _tops = new double[_pages+1];
        }
        _tops[0] = 0;
        for (int i = 0; i < _page; i++)
            _tops[i+1] = _tops[i] + _viewWidth / (_aspect[i] > 0 ? _aspect[i] : .707) + 14;
        LayoutPages(_page, fraction);
        return Task.CompletedTask;
    }

    int PageAt(double y)
    {
        if (_pages == 0 || _tops.Length != _pages + 1) return 0;
        int i = Array.BinarySearch(_tops, y);
        return Math.Clamp(i >= 0 ? i : ~i - 1, 0, _pages - 1);
    }

    void SetCurrent(int i)
    {
        if (i < 0 || i >= _pages || Pages.Items.Count == 0) return;
        _page = i;
        PageLabel.Text = $"{i+1} / {_pages}";
        if (Pages.SelectedIndex == i) return;
        _syncPages = true;
        try { Pages.SelectedIndex = i; Pages.ScrollIntoView(Pages.Items[i]); }
        finally { _syncPages = false; }
    }

    async void GoTo(int i)
    {
        if (i < 0 || i >= _pages || _tops.Length != _pages + 1) return;
        SetCurrent(i);
        // Page dimensions are tiny metadata responses; fetch only the range needed
        // for this jump. Page images remain lazily rendered around the viewport.
        var path = _pdf;
        try
        {
            for (int page = 0; page <= i && path == _pdf; page++)
            {
                if (_aspect[page] > 0) continue;
                var size = await Call(new { cmd = "page_size", path, page });
                if (path != _pdf) return;
                var ratio = size.GetProperty("width_points").GetDouble() / size.GetProperty("height_points").GetDouble();
                if (_rotation % 180 != 0) ratio = 1 / ratio;
                if (ratio >= .001 && ratio <= 1000) _aspect[page] = ratio;
            }
            var anchor = _page;
            var fraction = PageScrollFraction(anchor);
            LayoutPages(anchor, fraction);
            ScrollToDocumentOffset(_tops[i]);
            ShowViewport(_tops[i]);
        }
        catch (Exception ex) { StatusText.Content = $"Page {i+1}: {ex.Message}"; }
    }

    void ThumbClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: PageThumb t } && t.Index == Pages.SelectedIndex)
            GoTo(t.Index);
    }

    void ViewportChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_tops.Length > 0 && DocumentScroll.IsVisible) ShowViewport(DocumentScroll.VerticalOffset);
    }

    void ShowViewport(double y)
    {
        if (_dragPage != null || _tops.Length != _pages + 1 || _pages == 0) return;
        var height = DocumentScroll.ViewportHeight;
        int first = PageAt(y), last = PageAt(y + height);
        int active = PageAt(y + Math.Min(height * .35, (_tops[first+1] - _tops[first]) * .45));
        if (y > 0 && y + height >= Paper.Height - 1 && last == _pages - 1) active = _pages - 1;
        SetCurrent(active);
        foreach (int i in _tiles.Keys.ToArray())
            if (i < first-1 || i > last+1)
            {
                Paper.Children.Remove(_tiles[i]);
                _tiles.Remove(i);
                _failedTiles.Remove(i);
            }
        for (int i = Math.Max(0, first-1); i <= Math.Min(last+1, _pages-1); i++)
        {
            if (_tiles.ContainsKey(i)) continue;
            var image = new System.Windows.Controls.Image { Tag = i, Stretch = Stretch.Fill,
                Width = PageWidth(i), Height = PageWidth(i) / (_aspect[i] > 0 ? _aspect[i] : .707) };
            var cachedWidth = Math.Clamp((int)Math.Ceiling(image.Width),1,(int)Math.Min(3200,Math.Sqrt(4000000*(_aspect[i] > 0 ? _aspect[i] : .707))));
            if (_renderCache.TryGetValue((i,_rotation,cachedWidth),out var cached)) image.Source=cached;
            Canvas.SetTop(image, _tops[i]);
            Canvas.SetLeft(image, (_viewWidth-image.Width)/2);
            image.MouseLeftButtonDown += Pdf_MouseDown;
            image.MouseMove += Pdf_MouseMove;
            image.MouseLeftButtonUp += Pdf_MouseUp;
            Paper.Children.Add(image);
            _tiles.Add(i, image);
        }
        if (!_painting) _ = PaintPages();
    }

    async Task PaintPages()
    {
        _painting = true;
        try
        {
            while (_pdf is string path)
            {
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                if (_pdf != path) continue;
                var image = _tiles.Values.Where(v => v.Source == null && !_failedTiles.Contains((int)v.Tag))
                    .OrderBy(v => Math.Abs((int)v.Tag - _page)).FirstOrDefault();
                if (image == null) break;
                int page = (int)image.Tag;
                bool Current() => _tiles.GetValueOrDefault(page) == image;
                try
                {
                    var size = await Call(new { cmd = "page_size", path, page });
                    if (!Current()) continue;
                    double ratio = size.GetProperty("width_points").GetDouble() / size.GetProperty("height_points").GetDouble();
                    if (_rotation % 180 != 0) ratio = 1 / ratio;
                    if (!(ratio >= .001 && ratio <= 1000)) throw new InvalidDataException("Unsupported page dimensions");
                    if (Math.Abs(_aspect[page] - ratio) > 0.0001)
                    {
                        var anchor = _page;
                        var fraction = PageScrollFraction(anchor);
                        _aspect[page] = ratio;
                        LayoutPages(anchor, fraction);
                        if (!Current()) continue;
                    }
                    int width = Math.Clamp((int)Math.Ceiling(image.Width), 1, (int)Math.Min(3200, Math.Sqrt(4000000 * ratio)));
                    var result = await Call(new { cmd = "render", path, page, width, rotation = _rotation });
                    if (!Current()) continue;
                    var bitmap = await Task.Run(() => PixelsToBitmap(Convert.FromBase64String(result.GetProperty("data").GetString()!),
                        result.GetProperty("width").GetInt32(), result.GetProperty("height").GetInt32()));
                    if (Current())
                    {
                        var key=(page,_rotation,width);
                        if (!_renderCache.ContainsKey(key)) { _renderCache[key]=bitmap; _renderCacheOrder.Enqueue(key); }
                        while (_renderCache.Count > 8 && _renderCacheOrder.TryDequeue(out var oldest)) _renderCache.Remove(oldest);
                        image.Source = _renderCache.GetValueOrDefault(key) ?? bitmap;
                        var anchor = _page;
                        var fraction = PageScrollFraction(anchor);
                        LayoutPages(anchor,fraction);
                    }
                }
                catch (Exception ex)
                {
                    if (Current()) { _failedTiles.Add(page); StatusText.Content = $"Page {page+1}: {ex.Message}"; }
                }
            }
        }
        finally { _painting = false; }
    }

    void UpdateImageView()
    {
        if (_currentImage is null) { PdfPage.Source = null; ViewerHint.Visibility = Visibility.Visible; return; }
        try
        {
            BitmapSource display = _currentImage;
            if (_rotation != 0) { var rotated = new TransformedBitmap(_currentImage, new RotateTransform(_rotation)); rotated.Freeze(); display = rotated; }
            var aw = Math.Max(220, Viewer.ActualWidth - 36); var ah = Math.Max(180, Viewer.ActualHeight - 36);
            var sx = aw / Math.Max(1, display.PixelWidth); var sy = ah / Math.Max(1, display.PixelHeight);
            var scale = _fitPage ? Math.Min(sx, sy) : _fitWidth ? sx : ZoomSlider.Value;
            PdfPage.Source = display; PdfPage.Width = Math.Max(1, display.PixelWidth * scale); PdfPage.Height = Math.Max(1, display.PixelHeight * scale);
            SelectionCanvas.Width = PdfPage.Width; SelectionCanvas.Height = PdfPage.Height; ViewerHint.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) { StatusText.Content = $"Image display failed: {ex.Message}"; }
    }

    void Pages_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Pages.SelectedIndex < 0) return;
        if (_pdf is not null) { if (!_syncPages) GoTo(Pages.SelectedIndex); }
        else if (_currentImage is not null) { _page = 0; UpdateImageView(); }
    }

    void ThumbGone(object sender, RoutedEventArgs e)
    {
        if (_pdf != null && sender is ListBoxItem { DataContext: PageThumb t }) t.Thumbnail = null;
    }

    async void PageThumb_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ListBoxItem item || item.DataContext is not PageThumb thumb || thumb.Thumbnail is not null || _pdf is null || !_thumbnailInFlight.Add(thumb)) return;
        try
        {
            await _thumbGate.WaitAsync();
            if (!item.IsLoaded || item.DataContext != thumb) return;
            await Task.Delay(20);
            if (!item.IsLoaded || item.DataContext != thumb || _pdf == null) return;
            var path = _pdf; var page = thumb.Index;
            var size = await Call(new { cmd = "page_size", path, page });
            if (path != _pdf || !item.IsLoaded || item.DataContext != thumb) return;
            var ratio = size.GetProperty("width_points").GetDouble() / size.GetProperty("height_points").GetDouble();
            if (!(ratio >= .001 && ratio <= 1000)) return;
            int width = Math.Clamp((int)(180 * ratio), 1, 140);
            var result = await Call(new { cmd = "render", path, page, width, rotation = 0 });
            if (path != _pdf || !item.IsLoaded || item.DataContext != thumb) return;
            var bytes = Convert.FromBase64String(result.GetProperty("data").GetString()!);
            var thumbnail = await Task.Run(() => PixelsToBitmap(bytes, result.GetProperty("width").GetInt32(), result.GetProperty("height").GetInt32()));
            if (!item.IsLoaded || item.DataContext != thumb || path != _pdf) return;
            thumb.Thumbnail = thumbnail;
            _thumbCache.Enqueue(thumb);
            while (_thumbCache.Count > 48)
            {
                var old = _thumbCache.Dequeue();
                if (!_thumbCache.Contains(old)) old.Thumbnail = null;
            }
        }
        catch (Exception ex) { StatusText.Content = $"Thumbnail: {ex.Message}"; }
        finally { _thumbnailInFlight.Remove(thumb); _thumbGate.Release(); }
    }

    void Previous_Click(object sender, RoutedEventArgs e) { if (_page > 0) GoTo(_page - 1); }
    void Next_Click(object sender, RoutedEventArgs e) { if (_page + 1 < _pages) GoTo(_page + 1); }

    void ZoomChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return; _fitWidth = false; _fitPage = false;
        if (_pdf is not null) _ = RenderPdfPage(); else UpdateImageView();
    }

    async void Rotate_Click(object sender, RoutedEventArgs e)
    {
        _rotation = (_rotation + 90) % 360;
        _selectedRegion = null;
        if (_pdf is not null)
        {
            for (int i = 0; i < _aspect.Length; i++) if (_aspect[i] > 0) _aspect[i] = 1 / _aspect[i];
            if (_tops.Length > 0) _tops[0] = 0;
        }
        if (_pdf is not null) await RenderPdfPage(); else UpdateImageView();
    }

    async void Fit_Click(object sender, RoutedEventArgs e)
    {
        var tag = (sender as FrameworkElement)?.Tag as string;
        _fitWidth = sender == FitWidthButton || tag == "width"; _fitPage = sender == FitPageButton || tag == "page";
        if (_pdf is not null) await RenderPdfPage(); else UpdateImageView();
    }

    async void Viewer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsLoaded || (!_fitWidth && !_fitPage)) return;
        if (_pdf is not null) await RenderPdfPage(); else UpdateImageView();
    }

    static BitmapSource PixelsToBitmap(byte[] rgba, int width, int height)
    {
        if (width <= 0 || height <= 0 || rgba.Length != checked(width * height * 4)) throw new InvalidDataException("Image worker returned an invalid RGBA buffer");
        var bgra = new byte[rgba.Length];
        for (var i = 0; i < rgba.Length; i += 4) { bgra[i] = rgba[i + 2]; bgra[i + 1] = rgba[i + 1]; bgra[i + 2] = rgba[i]; bgra[i + 3] = rgba[i + 3]; }
        var image = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        image.WritePixels(new Int32Rect(0, 0, width, height), bgra, width * 4, 0); image.Freeze(); return image;
    }

    Canvas Overlay => _pdf == null ? SelectionCanvas : Paper;
    void ClearSelection() { if (_selection != null) Overlay.Children.Remove(_selection); }

    void SelectRegion_Click(object sender, RoutedEventArgs e)
    {
        if (_pdf != null)
        {
            Paper.Cursor = Cursors.Cross; _selectedRegion = null;
            if (_tiles.Count == 0) ShowViewport(DocumentScroll.VerticalOffset);
            StatusText.Content = "Drag across a rendered page; OCR will use that page's captured coordinates";
            return;
        }
        if (_currentImage is null || PdfPage.Source is null) { StatusText.Content = "Open an image or PDF before selecting a region"; return; }
        _selectedRegion = null; PdfPage.Cursor = Cursors.Cross; StatusText.Content = "Drag a rectangle over the displayed page or image";
    }

    void Pdf_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not System.Windows.Controls.Image target || target.Source == null ||
            (_pdf == null ? PdfPage.Cursor : Paper.Cursor) != Cursors.Cross) return;
        _dragPage = target;
        _regionPage = target.Tag is int n ? n : 0;
        if (target.Tag is int index) SetCurrent(index);
        _start = e.GetPosition(_dragPage); ClearSelection();
        var c = _dragPage!.TranslatePoint(_start, Overlay);
        _selection = new WpfRectangle { Stroke = (Brush)FindResource("AccentBrush"), StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(45, 120, 190, 120)) };
        Canvas.SetLeft(_selection, c.X); Canvas.SetTop(_selection, c.Y); Overlay.Children.Add(_selection); _dragPage.CaptureMouse(); e.Handled = true;
    }

    void Pdf_MouseMove(object sender, System.Windows.Input.MouseEventArgs e) { if (_selection is not null && _dragPage?.IsMouseCaptured == true) UpdateSelectionVisual(e.GetPosition(_dragPage)); }

    void UpdateSelectionVisual(WpfPoint end)
    {
        if (_selection is null) return;
        var a = _dragPage!.TranslatePoint(_start, Overlay); var b = _dragPage!.TranslatePoint(end, Overlay);
        Canvas.SetLeft(_selection, Math.Min(a.X, b.X)); Canvas.SetTop(_selection, Math.Min(a.Y, b.Y));
        _selection.Width = Math.Abs(b.X - a.X); _selection.Height = Math.Abs(b.Y - a.Y);
    }

    void Pdf_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_selection is null || _dragPage?.Source is not BitmapSource source) return;
        var end = e.GetPosition(_dragPage); UpdateSelectionVisual(end); _dragPage.ReleaseMouseCapture(); Paper.Cursor = PdfPage.Cursor = Cursors.Arrow;
        var cropReady = false;
        try
        {
            var sx = source.PixelWidth / Math.Max(1, _dragPage.ActualWidth); var sy = source.PixelHeight / Math.Max(1, _dragPage.ActualHeight);
            var x0 = Math.Clamp((int)Math.Floor(Math.Min(_start.X, end.X) * sx), 0, source.PixelWidth - 1);
            var y0 = Math.Clamp((int)Math.Floor(Math.Min(_start.Y, end.Y) * sy), 0, source.PixelHeight - 1);
            var x1 = Math.Clamp((int)Math.Ceiling(Math.Max(_start.X, end.X) * sx), x0 + 1, source.PixelWidth);
            var y1 = Math.Clamp((int)Math.Ceiling(Math.Max(_start.Y, end.Y) * sy), y0 + 1, source.PixelHeight);
            var crop = new CroppedBitmap(source, new Int32Rect(x0, y0, x1 - x0, y1 - y0)); crop.Freeze(); _selectedRegion = crop; _regionWidth = source.PixelWidth;
            ExtractionMode.SelectedIndex = 2;
            StatusText.Content = $"Region selected ({crop.PixelWidth} × {crop.PixelHeight}px); extracting…";
            cropReady = true;
        }
        catch (Exception ex) { StatusText.Content = $"Region selection failed: {ex.Message}"; }
        ClearSelection(); _selection = null; _dragPage = null;
        if (_pdf != null)
        {
            ShowViewport(DocumentScroll.VerticalOffset);
            if (_tiles.ContainsKey(_regionPage)) SetCurrent(_regionPage);
            ExtractionMode.SelectedIndex = 2;
        }
        if (cropReady && _selectedRegion is not null) _ = RecognizeImmediate(_selectedRegion);
        e.Handled = true;
    }

    void ExtractionMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PageRangeBox is not null) PageRangeBox.Visibility = ExtractionMode.SelectedIndex == 3 ? Visibility.Visible : Visibility.Collapsed;
    }

    int SelectedDpi() => int.TryParse(OcrDpi.Text.Split(' ')[0], out var dpi) ? Math.Clamp(dpi, 72, 600) : 300;

    // Tesseract indices 7/8 and EasyOCR index 9 are appended AFTER Compare so
    // previously saved default_engine values (0-6) keep their meaning.
    // No silent remapping and no silent engine substitution, ever.
    enum EngineKind { Auto, Ocria, Paddle, WindowsArabic, WindowsEnglish, NativePdf, Compare, TesseractFast, TesseractBest, EasyOcr, Standard, Mixed, English, PaddleEn, SqTiny, SqSmall, SqMedium, Nuqta08, Nuqta4B }

    EngineKind SelectedEngine() => (EngineKind)Math.Clamp(OcrEngineChoice.SelectedIndex, 0, 18);

    static string? PaddleProfileOf(EngineKind engine) => engine switch
    {
        EngineKind.PaddleEn => "en",
        EngineKind.SqTiny => "sq-tiny",
        EngineKind.SqSmall => "sq-small",
        EngineKind.SqMedium => "sq-medium",
        _ => null
    };

    static string EngineDisplayName(EngineKind engine) => engine switch
    {
        EngineKind.Auto => "Auto (hybrid)",
        EngineKind.Ocria => "OCRia-nano 1.5",
        EngineKind.Paddle => "PaddleOCR PP-OCRv5 Arabic",
        EngineKind.WindowsArabic => "Windows OCR Arabic",
        EngineKind.WindowsEnglish => "Windows OCR English",
        EngineKind.NativePdf => "Native PDF text",
        EngineKind.Compare => "Compare engines",
        EngineKind.TesseractFast => "Tesseract Arabic Fast",
        EngineKind.TesseractBest => "Tesseract Arabic Best",
        EngineKind.Standard => "Tesseract Standard",
        EngineKind.Mixed => "EasyOCR Arabic + English",
        EngineKind.English => "EasyOCR English",
        EngineKind.EasyOcr => "EasyOCR Arabic",
        EngineKind.PaddleEn => "PaddleOCR PP-OCRv5 English",
        EngineKind.SqTiny => "Squiddle PP-OCRv6 Tiny",
        EngineKind.SqSmall => "Squiddle PP-OCRv6 Small",
        EngineKind.SqMedium => "Squiddle PP-OCRv6 Medium",
        EngineKind.Nuqta08 => "Nuqta Arabic OCR 0.8B Q4_K_M",
        EngineKind.Nuqta4B => "Nuqta Arabic OCR 4B Q4_K_M",
        _ => "Auto (hybrid)"
    };

    /// <summary>Whether an engine may be selected for extraction right now.
    /// System engines are always present; file-based engines require their
    /// verified runtime flags; nothing becomes selectable from files alone
    /// where a load test exists (OCRia/Paddle flags come from the worker).</summary>
    bool EngineSelectable(EngineKind engine) => engine switch
    {
        EngineKind.Auto or EngineKind.WindowsArabic or EngineKind.WindowsEnglish
            or EngineKind.NativePdf => true,
        EngineKind.Compare => _modelReady || _paddleReady || _tessFastReady || _tessBestReady || _easyReady || _padEnReady || _sqTinyReady || _sqSmallReady || _sqMediumReady,
        EngineKind.Ocria => _modelReady,
        EngineKind.Paddle => _paddleReady,
        EngineKind.PaddleEn => _padEnReady,
        EngineKind.SqTiny => _sqTinyReady,
        EngineKind.SqSmall => _sqSmallReady,
        EngineKind.SqMedium => _sqMediumReady,
        EngineKind.Nuqta08 => _nuqta08Ready,
        EngineKind.Nuqta4B => _nuqta4bReady,
        EngineKind.TesseractFast => _tessFastReady,
        EngineKind.TesseractBest => _tessBestReady,
        EngineKind.Standard => _standardReady,
        EngineKind.English => _englishReady,
        EngineKind.EasyOcr => _easyReady,
        EngineKind.Mixed => _easyReady && ModelRegistry.EasyOcrProbe().EnglishPresent,
        _ => false
    };

    void UpdateSelectedModelLabels(EngineKind engine)
    {
        var name = EngineDisplayName(engine);
        if (ToolbarModelStatus is not null) ToolbarModelStatus.Text = name;
        if (SelectedEngineStatus is not null) SelectedEngineStatus.Content = $"Model: {name}";
    }

    void OcrEngineChoice_Changed(object sender, SelectionChangedEventArgs e)
    {
        var index = OcrEngineChoice.SelectedIndex;
        if (index < 0) return;
        // EasyOCR prerequisites may have been installed while the app was open;
        // re-probe the filesystem exactly as the Model Manager does.
        if ((EngineKind)Math.Clamp(index, 0, 18) is EngineKind.EasyOcr or EngineKind.Mixed or EngineKind.English && !_easyReady) CheckEasy();
        if (!_suppressEngineGuard && _readinessKnown && !EngineSelectable((EngineKind)Math.Clamp(index, 0, 18)))
        {
            var rejected = EngineDisplayName((EngineKind)Math.Clamp(index, 0, 18));
            StatusText.Content = $"{rejected} is not ready; selection kept at {EngineDisplayName((EngineKind)_lastEngineIndex)}. Open Model Manager to install or verify it — no substitution was made.";
            _suppressEngineGuard = true;
            try { OcrEngineChoice.SelectedIndex = _lastEngineIndex; }
            finally { _suppressEngineGuard = false; }
            return;
        }
        _lastEngineIndex = index;
        UpdateSelectedModelLabels(SelectedEngine());
        SaveUiSetting("default_engine", index);
    }

    /// <summary>EasyOCR prerequisite probe (filesystem only at startup: Python,
    /// torch, easyocr package, detector + Arabic weights). The Reader itself
    /// loads lazily inside the isolated worker on first use.</summary>
    void CheckEasy()
    {
        try
        {
            var probe = ModelRegistry.EasyOcrProbe();
            _englishReady = probe.RuntimePresent && probe.DetectorPresent && probe.EnglishPresent;
            _easyReady = probe.RuntimePresent && probe.WeightsPresent;
            if (!_easyReady) Debug.WriteLine($"EasyOCR not ready: {probe.Summary}");
        }
        catch (Exception ex) { _englishReady = _easyReady = false; Debug.WriteLine($"EasyOCR probe unavailable: {ex.Message}"); }
    }

    void CheckNuqtaProfiles()
    {
        // Validate a receipt from prior real inference without loading a model.
        _nuqta08Ready = ModelRegistry.NuqtaBenchmarkValid(17);
        _nuqta4bReady = ModelRegistry.NuqtaBenchmarkValid(18);
    }

    /// <summary>PaddleOCR status through the worker: integrity-verified files on disk.
    /// Session loading is proven by Model Manager Verify, or by the first explicit
    /// PaddleOCR run (whose worker error is shown, never substituted silently).</summary>
    internal async Task<(bool Installed, long Bytes, string Dir, string? Error)> PaddleStatus(string profile = "ar")
    {
        try
        {
            var status = await Call(new { cmd = "paddle_status", profile });
            return (status.GetProperty("installed").GetBoolean(), status.GetProperty("bytes").GetInt64(),
                status.GetProperty("dir").GetString() ?? "", status.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String ? error.GetString() : null);
        }
        catch (Exception ex) { return (false, 0, "", ex.Message); }
    }

    async Task CheckPaddle()
    {
        var status = await PaddleStatus();
        _paddleReady = status.Installed;
        if (!status.Installed) Debug.WriteLine($"PaddleOCR PP-OCRv5 not installed: {status.Error}");
    }

    /// <summary>Inference verification through the worker: both ONNX sessions
    /// (shared detector + profile recognizer) must load in the paddle child.
    /// Files alone never make a profile selectable.</summary>
    async Task<bool> PaddleVerified(string profile)
    {
        try
        {
            var result = await Call(new { cmd = "paddle_verify", profile });
            return result.TryGetProperty("ready", out var ready) && ready.ValueKind == JsonValueKind.True;
        }
        catch (Exception ex) { Debug.WriteLine($"PaddleOCR profile '{profile}' verification unavailable: {ex.Message}"); return false; }
    }

    /// <summary>Recognizer-profile readiness: installed files AND successful
    /// worker inference verification. The verify call is skipped (cheap) when
    /// the profile is not installed.</summary>
    async Task CheckPaddleProfiles()
    {
        _padEnReady = (await PaddleStatus("en")).Installed && await PaddleVerified("en");
        _sqTinyReady = (await PaddleStatus("sq-tiny")).Installed && await PaddleVerified("sq-tiny");
        _sqSmallReady = (await PaddleStatus("sq-small")).Installed && await PaddleVerified("sq-small");
        _sqMediumReady = (await PaddleStatus("sq-medium")).Installed && await PaddleVerified("sq-medium");
    }

    /// <summary>Tesseract Fast/Best presence through the worker (files on disk only;
    /// inference verification happens in the controlled test ladder, not at startup).</summary>
    async Task CheckTesseract()
    {
        try
        {
            var status = await Call(new { cmd = "tesseract_status" });
            _standardReady = status.TryGetProperty("standard",out var standard) && standard.GetProperty("installed").GetBoolean();
            _tessFastReady = status.GetProperty("fast").GetProperty("installed").GetBoolean() &&
                File.Exists(Path.Combine(ModelRegistry.TesseractToolsDirectory, "tessdata_fast", "eng.traineddata"));
            _tessBestReady = status.GetProperty("best").GetProperty("installed").GetBoolean() &&
                File.Exists(Path.Combine(ModelRegistry.TesseractToolsDirectory, "tessdata_best", "eng.traineddata"));
        }
        catch (Exception ex) { _standardReady = _tessFastReady = _tessBestReady = false; Debug.WriteLine($"Tesseract status unavailable: {ex.Message}"); }
    }

    (bool Ready, string Variant, string Name) TesseractFor(EngineKind engine) => engine switch
    {
        EngineKind.Standard => (_standardReady,"standard","Tesseract Standard"),
        EngineKind.TesseractFast => (_tessFastReady, "fast", "Tesseract Arabic Fast"),
        EngineKind.TesseractBest => (_tessBestReady, "best", "Tesseract Arabic Best"),
        _ => (false, "", "")
    };

    string _phaseDetail = "";
    static void LogTiming(string line)
    {
        Debug.WriteLine(line);
        try
        {
            var folder = Path.Combine(ResolveDataDirectory(),"logs");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder,"page-timings.log");
            if (ModelRegistry.FileSize(path) > 1048576) File.Move(path,path+".old",true);
            File.AppendAllText(path,line+Environment.NewLine);
        }
        catch (Exception ex) { Debug.WriteLine(ex.Message); }
    }
    long _session, _opening;
    bool _writingRich, _richDirty;
    bool ResetResults()
    {
        if (_extractRunning && MessageBox.Show(this,"Cancel and clear the current extraction?", "Cancel and Clear",
            MessageBoxButton.YesNo,MessageBoxImage.Warning) != MessageBoxResult.Yes) return false;
        if ((_hasEdits || _richDirty) && MessageBox.Show(this,"Discard unsaved text edits?", "Clear results",
            MessageBoxButton.YesNo,MessageBoxImage.Warning) != MessageBoxResult.Yes) return false;
        _session++;
        _extractCts?.Cancel();
        _extractRunning = _hasEdits = _richDirty = _userEditedDuringExtraction = false;
        _originalText = _editedText = _lastEngine = ResultEngine.Text = ProgressLabel.Text = "";
        _formattedText = null;
        _pendingSections = _pageSections = [];
        _failedPages.Clear(); _livePages.Clear(); _richAppendedPages.Clear();
        _completedPages = _totalPagesForProgress = 0;
        _extractTimer = null;
        CancelExtractionButton.Content = "Cancel";
        _phaseDetail = "";
        SetOutput("");
        OcrOutput.IsUndoEnabled = false; OcrOutput.IsUndoEnabled = true;
        _writingRich = true;
        RichEditor.Document = new FlowDocument();
        RichEditor.Document.SetResourceReference(TextElement.ForegroundProperty,"EditorForeground");
        _writingRich = false;
        UpdateRichCounts();
        SearchCount.Text = "";
        ProcessingStatus.Content = "Idle";
        StatusText.Content = "Ready";
        ExtractionProgress.IsIndeterminate = false;
        ExtractionProgress.Value = 0;
        ExtractionProgress.Visibility = RetryFailedButton.Visibility = CancelExtractionButton.Visibility = Visibility.Collapsed;
        ClearResults.Content = "Clear Text";
        return true;
    }

    void ClearText_Click(object sender, RoutedEventArgs e) => ResetResults();

    async void Extract_Click(object sender, RoutedEventArgs e)
    {
        if (!ResetResults()) return;
        var session = _session;
        ClearResults.Content = "Cancel and Clear";
        _extractCts?.Cancel(); _extractCts?.Dispose(); _extractCts = new CancellationTokenSource();
        var token = _extractCts.Token; var timer = Stopwatch.StartNew(); _extractTimer = timer;
        CancelExtractionButton.Visibility = Visibility.Visible; ExtractionProgress.Visibility = Visibility.Visible;
        ExtractionProgress.IsIndeterminate = false; ExtractionProgress.Value = 0; ProgressLabel.Text = "";
        _pendingSections = []; _livePages.Clear(); _failedPages.Clear(); _completedPages = 0; _richAppendedPages.Clear();
        _nextAppendPage = -1; _userEditedDuringExtraction = false; _extractRunning = true;
        RetryFailedButton.Visibility = Visibility.Collapsed;
        _totalPagesForProgress = ExtractionMode.SelectedIndex >= 3 ? _pages : 1;
        var engine = _immediateEngineOverride ?? SelectedEngine();
        _immediateEngineOverride = null;
        var scope = ExtractionMode.SelectedIndex;
        try
        {
            if (engine is EngineKind.Nuqta08 or EngineKind.Nuqta4B)
            {
                StopEasyOcr();
                await ReleaseRustWorkerForNuqta(token);
            }
            else
            {
                if (engine is not (EngineKind.EasyOcr or EngineKind.Mixed or EngineKind.English)) StopEasyOcr();
                if (_nuqtaWorker is not null) await _nuqtaWorker.StopAsync();
            }
            string text; string label;
            switch (scope)
            {
                case 0:
                    if (_currentImage is null) throw new InvalidOperationException("Open or paste an image, or choose Current PDF page");
                    (text, label) = await ExtractImage(_currentImage, null, engine, timer, token);
                    ExtractionProgress.Value = 100; break;
                case 1:
                    if (_pdf is null) throw new InvalidOperationException("Current PDF page requires an open PDF");
                    var currentPage = _page;
                    (text,label) = await ExtractPdfPages([currentPage],engine,SelectedDpi(),timer,token);
                    ExtractionProgress.Value = 100; break;
                case 2:
                    if (_selectedRegion is null) throw new InvalidOperationException("Select a rectangular region first");
                    var targetWidth = _pdf is null ? (int?)null : await RegionTargetWidth(SelectedDpi(), token);
                    (text, label) = await ExtractImage(_selectedRegion, targetWidth, engine, timer, token);
                    ExtractionProgress.Value = 100; break;
                case 3:
                    if (_pdf is null) throw new InvalidOperationException("Page range requires an open PDF");
                    (text, label) = await ExtractPdfPages(ParsePageRange(PageRangeBox.Text, _pages), engine, SelectedDpi(), timer, token); break;
                case 4:
                    if (_pdf is null) throw new InvalidOperationException("Entire document requires an open PDF");
                    (text, label) = await ExtractPdfPages(Enumerable.Range(0, _pages).ToList(), engine, SelectedDpi(), timer, token); break;
                default: throw new InvalidOperationException("Choose an extraction scope");
            }
            timer.Stop();
            token.ThrowIfCancellationRequested();
            if (session != _session) return;
            if (scope < 3 && _pendingSections.Count == 0)
            {
                SetOcrResult(text,label);
                if (_expandedEditor) { _writingRich = true; try { LoadRichDocument(); } finally { _writingRich = false; } }
            }
            var seconds = Math.Max(0.001, timer.Elapsed.TotalSeconds);
            var pageCount = scope >= 3 ? _pendingSections.Count : 1;
            StatusText.Content = string.IsNullOrWhiteSpace(text)
                ? $"OCR found no text · {label}"
                : $"Extraction complete · {label} · {pageCount} page(s) in {seconds:F2} s ({pageCount / seconds:F2} pages/s)";
        }
        catch (OperationCanceledException) { if (session == _session) StatusText.Content = $"Extraction cancelled · {_completedPages} completed page(s) preserved in the results"; }
        catch (Exception ex) { if (session == _session) StatusText.Content = $"Extraction failed: {ex.Message}"; }
        finally
        {
            if (session == _session)
            {
            ClearResults.Content = "Clear Text";
            RetryFailedButton.Visibility = _failedPages.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _extractRunning = false;
            timer.Stop(); CancelExtractionButton.Visibility = Visibility.Collapsed;
            ExtractionProgress.Visibility = Visibility.Collapsed; ExtractionProgress.IsIndeterminate = false;
            ProcessingStatus.Content = $"Elapsed {timer.Elapsed:mm\\:ss}";
            ResultEngine.Text = _lastEngine;
            }
        }
    }

    async Task<(string Text, string Label)> ExtractImage(BitmapSource bitmap, int? targetWidth, EngineKind engine, Stopwatch timer, CancellationToken token, int pageNumber = -1)
    {
        var where = pageNumber >= 0 ? $"page {pageNumber + 1}" : "image";
        switch (engine)
        {
            case EngineKind.NativePdf:
                throw new InvalidOperationException("Native PDF text needs an open PDF document");
            case EngineKind.Auto:
            {
                var fallback = ResolveAutoEngine();
                if (fallback == EngineKind.WindowsArabic)
                    return (await WindowsOcrBitmap(bitmap,targetWidth,WindowsOcr.Arabic,token,autoLanguage:true),"Windows OCR ar-SA/en-US (Auto fallback)");
                return await ExtractImage(bitmap,targetWidth,fallback,timer,token,pageNumber);
            }
            case EngineKind.WindowsArabic:
            case EngineKind.WindowsEnglish:
            {
                var language = engine == EngineKind.WindowsEnglish ? WindowsOcr.English : WindowsOcr.Arabic;
                ProcessingStatus.Content = $"Windows OCR ({language}) on {where}…";
                return (await WindowsOcrBitmap(bitmap, targetWidth, language, token), $"Windows OCR {language}");
            }
            case EngineKind.Compare:
                return (await CompareEngines(bitmap, targetWidth, token), "Engine comparison");
            case EngineKind.Standard:
            case EngineKind.TesseractFast:
            case EngineKind.TesseractBest:
            {
                var (ready, variant, name) = TesseractFor(engine);
                if (!ready) throw new InvalidOperationException($"{name} is not installed (data/tools/tesseract). No other engine was substituted; open Model Manager.");
                ProcessingStatus.Content = $"{name} (ara+eng) on {where}…";
                return (await OcrTesseractBitmap(bitmap, targetWidth, variant, token), $"{name} (ara+eng)");
            }
            case EngineKind.Paddle:
                if (!_paddleReady) throw new InvalidOperationException("PaddleOCR PP-OCRv5 Arabic is not installed; open Model Manager to download it. No other engine was used.");
                ProcessingStatus.Content = $"PaddleOCR PP-OCRv5 Arabic on {where}…";
                return (await OcrPaddleBitmap(bitmap, targetWidth, token), "PaddleOCR PP-OCRv5 Arabic");
            case EngineKind.PaddleEn:
            case EngineKind.SqTiny:
            case EngineKind.SqSmall:
            case EngineKind.SqMedium:
                if (!EngineSelectable(engine)) throw new InvalidOperationException($"{EngineDisplayName(engine)} is not installed; open Model Manager to download and verify it. No other engine was used.");
                ProcessingStatus.Content = $"{EngineDisplayName(engine)} on {where}…";
                return (await OcrPaddleBitmap(bitmap, targetWidth, token, PaddleProfileOf(engine)!), EngineDisplayName(engine));
            case EngineKind.Mixed:
            case EngineKind.English:
            case EngineKind.EasyOcr:
                if (!EngineSelectable(engine)) throw new InvalidOperationException("Check EasyOCR runtime and weights.");
                return (await OcrEasyBitmap(bitmap,targetWidth,token,Profile((int)engine)),EngineDisplayName(engine));
            case EngineKind.Nuqta08:
            case EngineKind.Nuqta4B:
                if (!EngineSelectable(engine)) throw new InvalidOperationException($"{EngineDisplayName(engine)} requires installed model + mmproj and a successful Arabic/English/mixed benchmark in Model Manager. No other engine was substituted.");
                ProcessingStatus.Content = $"{EngineDisplayName(engine)} · llama.cpp CPU · {where}…";
                return (await OcrNuqtaBitmap(bitmap,targetWidth,(int)engine,token),EngineDisplayName(engine));
            case EngineKind.Ocria:
                if (!_modelReady) throw new InvalidOperationException("OCRia 1.5 is not ready; use Model Manager");
                ProcessingStatus.Content = $"OCRia-nano 1.5 on {where}…";
                return (await OcrBitmap(bitmap, targetWidth, token), "OCRia-nano 1.5");
            default:
                if (_modelReady)
                {
                    ProcessingStatus.Content = $"OCRia-nano 1.5 on {where}…";
                    return (await OcrBitmap(bitmap, targetWidth, token), "OCRia-nano 1.5");
                }
                ProcessingStatus.Content = $"Windows OCR on {where}…";
                return (await WindowsOcrBitmap(bitmap, targetWidth, WindowsOcr.Arabic, token, autoLanguage: true),
                        "Windows OCR ar-SA/en-US (OCRia not ready)");
        }
    }

    async Task ReleaseRustWorkerForNuqta(CancellationToken token)
    {
        await _workerGate.WaitAsync(token);
        try
        {
            var old = _worker; _worker = null;
            if (old is null) return;
            try { if (!old.HasExited) old.Kill(true); } catch { }
            old.Dispose();
        }
        finally { _workerGate.Release(); }
    }

    async Task<string> OcrNuqtaBitmap(BitmapSource source, int? targetWidth, int profile, CancellationToken token)
    {
        if (!EngineSelectable((EngineKind)profile)) throw new InvalidOperationException("Nuqta is not verified. Run Model Manager > Verify first.");
        BitmapSource image = source;
        if (targetWidth is > 0 && targetWidth.Value != source.PixelWidth)
        {
            var scale = targetWidth.Value / (double)Math.Max(1, source.PixelWidth);
            var resized = new TransformedBitmap(source,new ScaleTransform(scale,scale)); resized.Freeze(); image = resized;
        }
        _nuqtaWorker ??= new NuqtaWorker();
        _nuqtaWorker.StatusChanged -= NuqtaStatusChanged;
        _nuqtaWorker.StatusChanged += NuqtaStatusChanged;
        try { return await _nuqtaWorker.RecognizeAsync(image,profile,token); }
        catch
        {
            if (!_nuqtaWorker.IsRunning)
            {
                if (profile == 18) _nuqta4bReady = false; else _nuqta08Ready = false;
            }
            throw;
        }
    }

    void NuqtaStatusChanged(string text) => Dispatcher.BeginInvoke(new Action(() =>
    {
        StatusText.Content = text;
        ProcessingStatus.Content = text;
    }));

    sealed record NuqtaBenchmarkPage(string language, double seconds, double cer, double wer, bool ok);

    async Task<string> RunNuqtaBenchmarkAsync(int profile, string corpusDirectory, CancellationToken token)
    {
        var id = profile == 18 ? "nuqta-4b" : "nuqta-0.8b";
        var modelPath = NuqtaWorker.ModelPath(profile); var projectorPath = NuqtaWorker.ProjectorPath(profile);
        foreach (var path in new[] { modelPath, projectorPath })
            if (!File.Exists(path)) throw new FileNotFoundException("Nuqta model and mmproj must both be installed and hash-verified.",path);
        var truthPath = Path.Combine(corpusDirectory,"ground_truth.json");
        if (!File.Exists(truthPath)) throw new FileNotFoundException("Benchmark ground_truth.json is missing.",truthPath);
        using var truth = JsonDocument.Parse(await File.ReadAllTextAsync(truthPath,token));
        await ReleaseRustWorkerForNuqta(token);
        token.ThrowIfCancellationRequested();
        StopEasyOcr();
        _nuqtaWorker ??= new NuqtaWorker();
        _nuqtaWorker.StatusChanged -= NuqtaStatusChanged;
        _nuqtaWorker.StatusChanged += NuqtaStatusChanged;
        await _nuqtaWorker.StopAsync();
        var records = new List<NuqtaBenchmarkPage>();
        long peak = 0;
        double coldSeconds = 0;
        foreach (var language in new[] { "ar", "en", "mixed" })
        {
            token.ThrowIfCancellationRequested();
            var pdf = Path.Combine(corpusDirectory,language+"-scan.pdf");
            if (!File.Exists(pdf)) throw new FileNotFoundException($"Benchmark page for '{language}' is missing.",pdf);
            if (!truth.RootElement.TryGetProperty(language,out var languageTruth) || languageTruth.GetArrayLength() == 0)
                throw new InvalidDataException($"Ground truth has no '{language}' reference page.");
            var reference = string.Join("\n",languageTruth[0].EnumerateArray().Select(line => line.GetString() ?? ""));
            var size = await Call(new { cmd = "page_size", path = pdf, page = 0 });
            var points = size.GetProperty("width_points").GetDouble();
            var width = Math.Clamp((int)Math.Round(points * 200d / 72d),500,6000);
            var rendered = await Call(new { cmd = "render", path = pdf, page = 0, width, rotation = 0 });
            var image = DecodeWorkerRgba(rendered);
            var watch = Stopwatch.StartNew();
            var actual = await _nuqtaWorker.RecognizeAsync(image,profile,token);
            watch.Stop();
            if (language == "ar") coldSeconds = _nuqtaWorker.LastStartupSeconds;
            peak = Math.Max(peak,_nuqtaWorker.PeakWorkingSetBytes);
            var cer = TextErrorRate(reference,actual,false); var wer = TextErrorRate(reference,actual,true);
            var ok = !string.IsNullOrWhiteSpace(actual) && _nuqtaWorker.IsRunning;
            records.Add(new NuqtaBenchmarkPage(language,watch.Elapsed.TotalSeconds,cer,wer,ok));
            if (!ok) throw new InvalidOperationException($"Nuqta returned empty text or its worker stopped on the {language} sample; it was not marked Ready.");
            StatusText.Content = $"Nuqta benchmark {language} complete · {watch.Elapsed.TotalSeconds:F1}s · CER {cer:P1} · WER {wer:P1}";
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        }
        var fileRecords = new[] { modelPath, projectorPath }.Select(path =>
        {
            var info = new FileInfo(path);
            var hash = profile == 18
                ? Path.GetFileName(path).Contains("mmproj",StringComparison.Ordinal) ? ModelRegistry.Nuqta4bProjectorSha256 : ModelRegistry.Nuqta4bModelSha256
                : Path.GetFileName(path).Contains("mmproj",StringComparison.Ordinal) ? ModelRegistry.Nuqta08ProjectorSha256 : ModelRegistry.Nuqta08ModelSha256;
            return new { name = info.Name, length = info.Length, lastWriteTicks = info.LastWriteTimeUtc.Ticks, sha256 = hash };
        }).ToArray();
        var receipt = new
        {
            profile = id, runtime = "b13159", stable = _nuqtaWorker.IsRunning,
            verifiedUtc = DateTime.UtcNow, coldStartupSeconds = coldSeconds,
            peakWorkingSetBytes = peak, pages = records, files = fileRecords
        };
        var pathReceipt = Path.Combine(NuqtaWorker.ProfileDirectory(profile),"moss-benchmark.json");
        token.ThrowIfCancellationRequested();
        await File.WriteAllTextAsync(pathReceipt,JsonSerializer.Serialize(receipt,new JsonSerializerOptions { WriteIndented = true }),token);
        CheckNuqtaProfiles();
        var totalSeconds = records.Sum(row => row.seconds);
        var avgCer = records.Average(row => row.cer);
        var avgWer = records.Average(row => row.wer);
        return $"{id} passed real Arabic/English/mixed inference and MOSS benchmark. Cold load {coldSeconds:F1}s; total 3-page time {totalSeconds:F1}s; mean CER {avgCer:P1}; mean WER {avgWer:P1}; peak worker RAM {peak/1048576d:F0} MiB. Metrics saved without source text to {pathReceipt}.";
    }

    static BitmapSource DecodeWorkerRgba(JsonElement rendered)
    {
        var width = rendered.GetProperty("width").GetInt32(); var height = rendered.GetProperty("height").GetInt32();
        var rgba = Convert.FromBase64String(rendered.GetProperty("data").GetString() ?? "");
        if (width <= 0 || height <= 0 || rgba.Length != checked(width*height*4)) throw new InvalidDataException("PDF worker returned invalid RGBA dimensions.");
        for (var i=0;i<rgba.Length;i+=4) (rgba[i],rgba[i+2])=(rgba[i+2],rgba[i]);
        var bitmap = BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,rgba,width*4); bitmap.Freeze(); return bitmap;
    }

    static double TextErrorRate(string reference, string actual, bool words)
    {
        static string Normalize(string value) => string.Join(" ",value.Normalize(NormalizationForm.FormC).Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        var left = Normalize(reference); var right = Normalize(actual);
        var a = words ? left.Split(' ') : left.Select(c => c.ToString()).ToArray();
        var b = words ? right.Split(' ') : right.Select(c => c.ToString()).ToArray();
        if (left.Length == 0) return right.Length == 0 ? 0 : 1;
        var previous = Enumerable.Range(0,b.Length+1).ToArray();
        for (var i=1;i<=a.Length;i++)
        {
            var current = new int[b.Length+1]; current[0]=i;
            for (var j=1;j<=b.Length;j++) current[j]=Math.Min(Math.Min(previous[j]+1,current[j-1]+1),previous[j-1]+(a[i-1]==b[j-1]?0:1));
            previous=current;
        }
        return (double)previous[b.Length]/Math.Max(1,a.Length);
    }

    async Task<(string Text, string Label)> ExtractPdfPages(IReadOnlyList<int> pages, EngineKind engine, int dpi,
        Stopwatch timer, CancellationToken token, bool retry = false)
    {
        if (pages.Count == 0 || engine == EngineKind.Compare)
            throw new InvalidOperationException("Select pages and a single engine.");
        var path = _pdf ?? throw new InvalidOperationException("Open a PDF first");
        var document = _documentId;
        var session = _session;
        void Guard()
        {
            token.ThrowIfCancellationRequested();
            if (document != _documentId || session != _session) throw new OperationCanceledException();
        }
        if (!retry) { _lastFailedDpi = dpi; _lastFailedEngine = engine; }
        if (!retry) _totalPagesForProgress = pages.Count;
        foreach (int number in pages.Order())
        {
            Guard();
            var watch = Stopwatch.StartNew();
            var page = new PageExtraction { Number = number, Engine = EngineDisplayName(engine) };
            _phaseDetail = "";
            double render = 0, recognition = 0, format = 0;
            try
            {
                if (engine is EngineKind.Auto or EngineKind.NativePdf)
                {
                    var native = await Call(new { cmd = "text", path, page = number }, token);
                    Guard();
                    page.Original = native.GetProperty("text").GetString() ?? "";
                    page.Engine = "Native PDF text";
                }
                if (engine != EngineKind.NativePdf && (engine != EngineKind.Auto || string.IsNullOrWhiteSpace(page.Original) || TextTools.IsGarbledArabic(page.Original)))
                {
                    var actual = engine == EngineKind.Auto ? ResolveAutoEngine() : engine;
                    page.Engine = EngineDisplayName(actual);
                    ResultEngine.Text = page.Engine;
                    var start = watch.Elapsed.TotalMilliseconds;
                    var bitmap = await RenderPageBitmap(number,dpi,token);
                    Guard();
                    render = watch.Elapsed.TotalMilliseconds-start;
                    (page.Original,page.Engine) = await ExtractImage(bitmap,null,actual,timer,token,number);
                    Guard();
                    if (string.IsNullOrWhiteSpace(page.Original))
                        throw new InvalidDataException(IsBlankBitmap(bitmap)
                            ? $"Page {number+1} rendered blank: the rendered page image is uniform (no visible content), so no text could be recognized. The PDF page may be blank, or its page image data could not be decoded by the renderer."
                            : $"Page {number+1}: {page.Engine} returned no text even though the rendered page has visible content. This is a recognition failure, not an empty success.");
                    recognition = watch.Elapsed.TotalMilliseconds-start-render;
                }
                var before = watch.Elapsed.TotalMilliseconds;
                page.Formatted = await Task.Run(() => FormatOcrPage(page.Original,page.Engine),token);
                format = watch.Elapsed.TotalMilliseconds-before;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Guard();
                page.Status = "failed";
                page.Error = ex.Message;
                StatusText.Content = $"Page {number+1}: {ex.Message}";
            }
            Guard();
            _failedPages.Remove(number);
            if (page.Status == "failed") _failedPages.Add(number);
            page.Seconds = watch.Elapsed.TotalSeconds;
            var insert = watch.Elapsed.TotalMilliseconds;
            PageArrived(page,retry);
            LogTiming($"Page {number+1} {page.Engine} {dpi} DPI {_phaseDetail} ms render={render:F1} OCR={recognition:F1} format={format:F1} UI={watch.Elapsed.TotalMilliseconds-insert:F1}");
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        }
        Guard();
        return (_originalText,_lastEngine);
    }

    EngineKind ResolveAutoEngine() => _paddleReady ? EngineKind.Paddle : _modelReady ? EngineKind.Ocria
        : _tessFastReady ? EngineKind.TesseractFast : EngineKind.WindowsArabic;

    void PageArrived(PageExtraction page, bool replacement)
    {
        _livePages[page.Number] = page;
        if (replacement) _pendingSections = _livePages.Values.OrderBy(p => p.Number).ToList();
        else _pendingSections.Add(page);
        _pageSections = _pendingSections;
        _completedPages = _pendingSections.Count(p => p.Status == "complete");
        _originalText = string.Join("\n\n", _pendingSections.OrderBy(p => p.Number).Where(p => p.Status == "complete").Select(p => p.Original));
        _formattedText = null;
        ResultEngine.Text = _lastEngine = page.Engine;
        UpdateDetailedProgress(_pendingSections.Count,_totalPagesForProgress,page.Number+1,page.Engine,page.Status,_extractTimer!);
        _writingRich = true;
        try { AppendRichPage(page,replacement); }
        finally { _writingRich = false; }
        if (!_hasEdits || !_userEditedDuringExtraction) SetOutput(CurrentDisplayText());
        else if (ResultMode.SelectedIndex == 0) _editedText = OcrOutput.Text;
        if (_expandedEditor && !_richDirty) LoadRichDocument();
        if (AutoScrollLatest.IsChecked == true) OcrOutput.ScrollToEnd();
    }

    void SetOutputAppend(string text)
    {
        _suppressOutputChange = true;
        var caret = OcrOutput.CaretIndex;
        var offset = OcrOutput.VerticalOffset;
        try
        {
            OcrOutput.AppendText(text); OcrOutput.CaretIndex = caret;
            if (AutoScrollLatest.IsChecked != true) OcrOutput.ScrollToVerticalOffset(offset);
        }
        finally { _suppressOutputChange = false; }
    }

    static string PageHeaderText(PageExtraction s) =>
        $"----- Page {s.Number + 1} \u00b7 {s.Engine}{(s.Seconds > 0.05 ? $" \u00b7 {s.Seconds:F1} s" : "")} -----";

    string CurrentDisplayText()
    {
        if (ResultMode.SelectedIndex == 2) return JoinStructured(_pendingSections, true);
        var formatted = ResultMode.SelectedIndex == 1;
        var sb = new StringBuilder();
        foreach (var s in _pendingSections.OrderBy(s => s.Number))
        {
            if (sb.Length > 0) sb.Append("\n\n");
            sb.Append(PageHeaderText(s)).Append('\n').Append(formatted ? s.Formatted : s.Original);
        }
        return sb.ToString();
    }

    /// <summary>Appends one COMPLETE page to the RichEditor FlowDocument as a
    /// justified, direction-aware block (never line-by-line, never replacing
    /// existing blocks or user edits). Replacement re-OCRs are skipped here;
    /// they enter the rich document via LoadRichDocument from final sections.</summary>
    void AppendRichPage(PageExtraction page, bool replacement)
    {
        if (RichEditor is null || page.Status != "complete") return;
        if (_richAppendedPages.Contains(page.Number) && !replacement) return;
        try
        {
            var header = new Paragraph(new Run($"PAGE {page.Number + 1:D3}  \u00b7  {page.Engine}"))
                { TextAlignment = TextAlignment.Center, Tag = $"PAGE:{page.Number}", Margin = new Thickness(0, 14, 0, 6) };
            if (header.Inlines.FirstInline is Run hr) { hr.FontWeight = FontWeights.Bold; hr.Foreground = Brushes.Gray; }
            var blocks = RichEditor.Document.Blocks;
            if (replacement)
            {
                foreach (var block in blocks.ToArray())
                    if (block is Paragraph para && para.Tag is string tag &&
                        (tag == $"PAGE:{page.Number}" || tag == $"TEXT:{page.Number}")) blocks.Remove(block);
            }
            var next = blocks.OfType<Paragraph>().FirstOrDefault(p => p.Tag is string t && t.StartsWith("PAGE:") && int.TryParse(t[5..],out var n) && n > page.Number);
            void Insert(Block b) { if (next == null) blocks.Add(b); else blocks.InsertBefore(next,b); }
            _richAppendedPages.Add(page.Number);
            Insert(header);
            foreach (var paraText in page.Formatted.Split(new[] { "\n\n" }, StringSplitOptions.None))
            {
                var t = paraText.Trim();
                if (t.Length == 0) continue;
                var para = new Paragraph(new Run(t.Replace("\r", "")))
                    { TextAlignment = TextAlignment.Justify, Tag = $"TEXT:{page.Number}", Margin = new Thickness(0, 0, 0, 4) };
                para.FlowDirection = ParagraphIsArabic(t) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                Insert(para);
            }
            if (_expandedEditor) UpdateRichCounts();
            if (AutoScrollLatest?.IsChecked == true) { try { RichEditor.ScrollToEnd(); } catch { } }
        }
        catch { }
    }

    void UpdateDetailedProgress(int done, int total, int currentPage, string engine, string stage, Stopwatch timer)
    {
        var pct = total <= 0 ? 0 : Math.Clamp(done * 100d / total, 0, 100);
        ExtractionProgress.Visibility = Visibility.Visible; ExtractionProgress.IsIndeterminate = false; ExtractionProgress.Value = pct;
        CancelExtractionButton.Content = $"Cancel ({pct:F0}%)";
        var elapsed = timer.Elapsed.TotalSeconds; var speed = elapsed > 0.001 ? done / elapsed : 0;
        var eta = done > 0 && total > done ? TimeSpan.FromSeconds(elapsed / Math.Max(1, done) * (total - done)).ToString(@"mm\:ss") : "--:--";
        var failed = _failedPages.Distinct().Count();
        ProgressLabel.Text = $"{pct:F0}% \u00b7 {done}/{total} pages \u00b7 page {currentPage} \u00b7 {engine} \u00b7 {stage} \u00b7 {speed:F2} pages/s \u00b7 elapsed {timer.Elapsed:mm\\:ss} \u00b7 ETA {eta} \u00b7 failed {failed}";
    }

    void UpdatePageProgress(int done, int total, Stopwatch timer, int currentPage = 0, string engine = "")
    {
        UpdateDetailedProgress(done, total, currentPage, engine, "extracting", timer);
        var seconds = Math.Max(0.001, timer.Elapsed.TotalSeconds);
        ProcessingStatus.Content = $"{done}/{total} · {done / seconds:F2} pages/s · {timer.Elapsed:mm\\:ss}";
    }

    /// <summary>True when a rendered bitmap is visually uniform (no content):
    /// every sampled pixel has (nearly) the same luminance. A text or photo
    /// page always has a wide luminance range; a blank/failed render does not.
    /// Used only to explain an empty OCR result, never to skip OCR.</summary>
    static bool IsBlankBitmap(BitmapSource bitmap)
    {
        try
        {
            double scale = Math.Min(1.0, 96d / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight));
            var small = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
            var converted = new FormatConvertedBitmap(small, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            int w = Math.Max(1, converted.PixelWidth), h = Math.Max(1, converted.PixelHeight);
            var pixels = new byte[w * h * 4];
            converted.CopyPixels(pixels, w * 4, 0);
            int min = int.MaxValue, max = int.MinValue;
            for (int i = 0; i + 2 < pixels.Length; i += 4)
            {
                int lum = pixels[i] + pixels[i + 1] + pixels[i + 2];
                if (lum < min) min = lum;
                if (lum > max) max = lum;
            }
            return max - min <= 12;
        }
        catch { return false; }
    }

    async Task<BitmapSource> RenderPageBitmap(int page, int dpi, CancellationToken token)
    {
        var path = _pdf ?? throw new InvalidOperationException("No PDF is open");
        ProcessingStatus.Content = $"Rendering page {page + 1} at {dpi} DPI…";
        var size = await Call(new { cmd = "page_size", path, page }, token);
        var widthPoints = size.GetProperty("width_points").GetDouble(); var heightPoints = size.GetProperty("height_points").GetDouble();
        var rotation = _rotation;
        var widthInPoints = rotation % 180 == 0 ? widthPoints : heightPoints;
        var width = Math.Clamp((int)Math.Round(widthInPoints * dpi / 72d), 500, 6000);
        var rendered = await Call(new { cmd = "render", path, page, width, rotation }, token);
        return await Task.Run(() => PixelsToBitmap(Convert.FromBase64String(rendered.GetProperty("data").GetString()!), rendered.GetProperty("width").GetInt32(), rendered.GetProperty("height").GetInt32()), token);
    }

    async Task<string> WindowsOcrBitmap(BitmapSource bitmap, int? targetWidth, string language, CancellationToken token, bool autoLanguage = false)
    {
        var png = await Task.Run(() => SavePng(bitmap, targetWidth), token);
        try
        {
            var first = await WindowsOcr.RecognizeAsync([new WindowsOcr.Item { Id = "0", Path = png, Language = language }], token);
            var page = first.FirstOrDefault() ?? throw new InvalidOperationException("Windows OCR returned no result");
            if (!page.Ok) throw new InvalidOperationException(page.Error);
            if (!autoLanguage || language != WindowsOcr.Arabic) return page.Text;

            var arabic = page.Text.Count(c => c >= '\u0600' && c <= '\u06FF');
            var latin = page.Text.Count(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'));
            if (latin <= 40 || arabic > 2) return page.Text;
            var english = await WindowsOcr.RecognizeAsync([new WindowsOcr.Item { Id = "0", Path = png, Language = WindowsOcr.English }], token);
            var candidate = english.FirstOrDefault();
            return candidate is { Ok: true } && candidate.Text.Length > page.Text.Length ? candidate.Text : page.Text;
        }
        finally { try { File.Delete(png); } catch { } }
    }

    async Task<string> CompareEngines(BitmapSource bitmap, int? targetWidth, CancellationToken token)
    {
        var report = new StringBuilder();
        var runs = new List<(string Name, Func<Task<string>> Run)>();
        if (_modelReady) runs.Add(("OCRia-nano 1.5", () => OcrBitmap(bitmap, targetWidth, token)));
        else report.AppendLine("=== OCRia-nano 1.5 · not ready (skipped; no substitution) ===\n");
        if (_paddleReady) runs.Add(("PaddleOCR PP-OCRv5 Arabic", () => OcrPaddleBitmap(bitmap, targetWidth, token)));
        else report.AppendLine("=== PaddleOCR PP-OCRv5 Arabic · not installed (skipped; no substitution) ===\n");
        if (_padEnReady) runs.Add(("PaddleOCR PP-OCRv5 English", () => OcrPaddleBitmap(bitmap, targetWidth, token, "en")));
        if (_sqTinyReady) runs.Add(("Squiddle PP-OCRv6 Tiny", () => OcrPaddleBitmap(bitmap, targetWidth, token, "sq-tiny")));
        if (_sqSmallReady) runs.Add(("Squiddle PP-OCRv6 Small", () => OcrPaddleBitmap(bitmap, targetWidth, token, "sq-small")));
        if (_sqMediumReady) runs.Add(("Squiddle PP-OCRv6 Medium", () => OcrPaddleBitmap(bitmap, targetWidth, token, "sq-medium")));
        if (_tessFastReady) runs.Add(("Tesseract Arabic Fast (ara+eng)", () => OcrTesseractBitmap(bitmap, targetWidth, "fast", token)));
        else report.AppendLine("=== Tesseract Arabic Fast · not installed (skipped; no substitution) ===\n");
        if (_tessBestReady) runs.Add(("Tesseract Arabic Best (ara+eng)", () => OcrTesseractBitmap(bitmap, targetWidth, "best", token)));
        else report.AppendLine("=== Tesseract Arabic Best · not installed (skipped; no substitution) ===\n");
        if (_easyReady) runs.Add(("EasyOCR Arabic (CPU)", () => OcrEasyBitmap(bitmap, targetWidth, token)));
        else report.AppendLine("=== EasyOCR Arabic (CPU) · not ready (skipped; no substitution) ===\n");
        runs.Add(($"Windows OCR {WindowsOcr.Arabic}", () => WindowsOcrBitmap(bitmap, targetWidth, WindowsOcr.Arabic, token)));
        runs.Add(($"Windows OCR {WindowsOcr.English}", () => WindowsOcrBitmap(bitmap, targetWidth, WindowsOcr.English, token)));
        foreach (var (name, run) in runs)
        {
            token.ThrowIfCancellationRequested();
            var watch = Stopwatch.StartNew();
            try
            {
                var text = await run(); watch.Stop();
                report.AppendLine($"=== {name} · {watch.Elapsed.TotalSeconds:F2} s · {text.Length} chars ===");
                report.AppendLine(text);
            }
            catch (Exception ex) { report.AppendLine($"=== {name} · failed after {watch.Elapsed.TotalSeconds:F2} s: {ex.Message} ==="); }
            report.AppendLine();
        }
        return report.ToString().TrimEnd();
    }

    static string SavePng(BitmapSource bitmap, int? targetWidth)
    {
        BitmapSource source = bitmap;
        if (targetWidth is > 0 && targetWidth.Value != bitmap.PixelWidth)
        {
            var scale = targetWidth.Value / (double)bitmap.PixelWidth;
            var resized = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale)); resized.Freeze(); source = resized;
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        var path = Path.Combine(Path.GetTempPath(), $"moss-ocr-{Guid.NewGuid():N}.png");
        using var stream = File.Create(path); encoder.Save(stream);
        return path;
    }

    static string JoinPages(IDictionary<int, string> pages) =>
        string.Join("\n\n", pages.OrderBy(item => item.Key).Select(item => item.Value));

    static List<PageExtraction> SectionList(IDictionary<int, string> pages, string engine = "") =>
        pages.OrderBy(item => item.Key).Select(item => new PageExtraction { Number = item.Key, Original = item.Value, Formatted = FormatParagraphs(item.Value), Engine = engine, Status = "complete" }).ToList();

    static string JoinStructured(IEnumerable<PageExtraction> sections, bool includeNumbers) =>
        string.Join("\n\n", sections.OrderBy(s => s.Number).Select(s => includeNumbers ? $"PAGE {s.Number + 1:D3}\n{s.Formatted}" : s.Formatted));

    async Task<int> RegionTargetWidth(int dpi, CancellationToken token)
    {
        if (_pdf is null || _selectedRegion is null || _regionWidth == 0) return 0;
        var size = await Call(new { cmd = "page_size", path = _pdf, page = _regionPage }, token);
        var widthPoints = size.GetProperty("width_points").GetDouble(); var heightPoints = size.GetProperty("height_points").GetDouble();
        if (_rotation % 180 != 0) widthPoints = heightPoints;
        var fraction = _selectedRegion.PixelWidth / (double)Math.Max(1, _regionWidth);
        return Math.Clamp((int)Math.Round(widthPoints * fraction * dpi / 72d), _selectedRegion.PixelWidth, 6000);
    }

    async Task<string> OcrBitmap(BitmapSource bitmap, int? targetWidth, CancellationToken token = default)
    {
        ProcessingStatus.Content = "Preparing image…";
        var payload = await Task.Run(() =>
        {
            BitmapSource source = bitmap;
            if (targetWidth is > 0 && targetWidth.Value != bitmap.PixelWidth)
            {
                var scale = targetWidth.Value / (double)bitmap.PixelWidth;
                var resized = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale)); resized.Freeze(); source = resized;
            }
            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0); converted.Freeze();
            var bgra = new byte[checked(converted.PixelWidth * converted.PixelHeight * 4)]; converted.CopyPixels(bgra, converted.PixelWidth * 4, 0);
            for (var i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            return new { Data = Convert.ToBase64String(bgra), Width = converted.PixelWidth, Height = converted.PixelHeight };
        }, token);
        var result = await Call(new { cmd = "ocr_image", data = payload.Data, width = payload.Width, height = payload.Height }, token);
        return result.GetProperty("text").GetString() ?? "";
    }

    /// <summary>Starts (once) the isolated EasyOCR Python worker. CPU-only and
    /// download-disabled inside the worker; weights come only from the local
    /// easyocr_models folder. Killed on window close / Model Manager stop.</summary>
    Process EasyWorker()
    {
        if (_easyOcr is { HasExited: false }) return _easyOcr;
        try { _easyOcr?.Dispose(); } catch { }
        var python = ModelRegistry.FindPython() ?? throw new InvalidOperationException("Python runtime for EasyOCR was not found (set EASYOCR_PYTHON or install Python under %LOCALAPPDATA%\\Programs\\Python). Open Model Manager > EasyOCR for details.");
        var script = ModelRegistry.EasyWorkerScript() ?? throw new InvalidOperationException("easyocr_worker.py was not found beside the app or under work/. Open Model Manager > EasyOCR for details.");
        var psi = new ProcessStartInfo(python, $"\"{script}\"")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        _easyOcr = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start the EasyOCR CPU worker process");
        lock (_easyStderrLock) _easyStderr.Clear();
        _easyOcr.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            lock (_easyStderrLock)
            {
                while (_easyStderr.Count >= 12) _easyStderr.Dequeue();
                _easyStderr.Enqueue(e.Data);
            }
        };
        _easyOcr.BeginErrorReadLine();
        return _easyOcr;
    }

    void StopEasyOcr()
    {
        try { _easyOcr?.Kill(true); } catch { }
        try { _easyOcr?.Dispose(); } catch { }
        _easyOcr = null;
    }

    static string Profile(int index) => index switch { 11 => "mixed", 12 => "en", _ => "ar" };
    async Task<JsonElement> EasyRequest(string imagePath, CancellationToken token, string profile)
    {
        await _easyGate.WaitAsync(token);
        try
        {
            var proc = EasyWorker();
            await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { profile, verify = imagePath.Length == 0, image = imagePath, model_dir = ModelRegistry.EasyOcrDirectory }));
            var line = await proc.StandardOutput.ReadLineAsync(token);
            if (string.IsNullOrWhiteSpace(line))
            {
                string stderr;
                lock (_easyStderrLock) stderr = string.Join(" | ", _easyStderr);
                var exit = proc.HasExited ? $"exit code {proc.ExitCode}" : "stdout closed while process remained active";
                if (stderr.Length > 1200) stderr = stderr[^1200..];
                throw new InvalidOperationException($"EasyOCR CPU worker closed its response stream ({exit})." +
                    (stderr.Length == 0 ? " No Python stderr was recorded." : $" Python stderr: {stderr}"));
            }
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (!root.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
                throw new InvalidOperationException(root.TryGetProperty("error", out var error) ? error.GetString() : "EasyOCR worker failed");
            return root.Clone();
        }
        catch (OperationCanceledException) { StopEasyOcr(); throw; }
        finally { _easyGate.Release(); }
    }

    /// <summary>EasyOCR Arabic through the isolated CPU worker; boxes are
    /// grouped with the same RTL line grouping as PaddleOCR. Errors are
    /// shown, never substituted with another engine.</summary>
    async Task<string> OcrEasyBitmap(BitmapSource bitmap, int? targetWidth, CancellationToken token = default, string profile = "ar")
    {
        ProcessingStatus.Content = "EasyOCR CPU · first page loads the model and scans the full image; higher DPI takes longer…";
        var png = await Task.Run(() => SavePng(bitmap, targetWidth), token);
        try
        {
            var result = await EasyRequest(png, token, profile);
            if (result.TryGetProperty("timings",out var timings)) _phaseDetail = "worker_seconds="+timings.GetRawText();
            if (profile == "en") return result.GetProperty("text").GetString() ?? "";
            if (result.TryGetProperty("lines", out var lines) && lines.ValueKind == JsonValueKind.Array && lines.GetArrayLength() > 0)
            {
                var grouped = TextTools.GroupBoxesToLines(lines);
                if (!string.IsNullOrWhiteSpace(grouped)) return grouped;
            }
            return result.TryGetProperty("text", out var text) ? text.GetString() ?? "" : "";
        }
        finally { try { File.Delete(png); } catch { } }
    }

    internal async Task<string> OcrEasyVerifyAsync(int index)
    {
        await EasyRequest("", CancellationToken.None, Profile(index));
        return "Reader verified";
    }

    /// <summary>PaddleOCR PP-OCRv5 Arabic through the worker; the sessions stay loaded there.</summary>
    async Task<string> OcrPaddleBitmap(BitmapSource bitmap, int? targetWidth, CancellationToken token = default, string profile = "ar")
    {
        ProcessingStatus.Content = "Preparing image for PaddleOCR…";
        var prep = Stopwatch.StartNew();
        var payload = await Task.Run(() =>
        {
            BitmapSource source = bitmap;
            if (targetWidth is > 0 && targetWidth.Value != bitmap.PixelWidth)
            {
                var scale = targetWidth.Value / (double)bitmap.PixelWidth;
                var resized = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale)); resized.Freeze(); source = resized;
            }
            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0); converted.Freeze();
            var bgra = new byte[checked(converted.PixelWidth * converted.PixelHeight * 4)]; converted.CopyPixels(bgra, converted.PixelWidth * 4, 0);
            for (var i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            return new { Data = Convert.ToBase64String(bgra), Width = converted.PixelWidth, Height = converted.PixelHeight };
        }, token);
        prep.Stop();
        var result = await Call(new { cmd = "ocr_paddle", profile, data = payload.Data, width = payload.Width, height = payload.Height }, token);
        _phaseDetail = $"prep_ms={prep.Elapsed.TotalMilliseconds:F1} " + string.Join(" ",new[]{"init_ms","det_ms","rec_ms"}.Select(k => result.TryGetProperty(k,out var val) ? k+"="+val.GetRawText() : ""));
        // Prefer the configurable centre-y grouping over the worker's raw line order
        // when boxes are available; fall back to the worker text otherwise.
        if (result.TryGetProperty("lines", out var lines) && lines.ValueKind == JsonValueKind.Array && lines.GetArrayLength() > 0)
        {
            var grouped = TextTools.GroupBoxesToLines(lines);
            if (grouped.Length > 0) return grouped;
        }
        return result.GetProperty("text").GetString() ?? "";
    }

    /// <summary>Tesseract Arabic Fast/Best through the worker (isolated child process,
    /// one page at a time, persistent worker session, logical UTF-8 preserved).</summary>
    async Task<string> OcrTesseractBitmap(BitmapSource bitmap, int? targetWidth, string variant, CancellationToken token = default)
    {
        var v = variant;
        var name = "Tesseract " + variant;
        ProcessingStatus.Content = $"Preparing image for {name}…";
        var payload = await Task.Run(() =>
        {
            BitmapSource source = bitmap;
            if (targetWidth is > 0 && targetWidth.Value != bitmap.PixelWidth)
            {
                var scale = targetWidth.Value / (double)bitmap.PixelWidth;
                var resized = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale)); resized.Freeze(); source = resized;
            }
            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0); converted.Freeze();
            var bgra = new byte[checked(converted.PixelWidth * converted.PixelHeight * 4)]; converted.CopyPixels(bgra, converted.PixelWidth * 4, 0);
            for (var i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            return new { Data = Convert.ToBase64String(bgra), Width = converted.PixelWidth, Height = converted.PixelHeight };
        }, token);
        var result = await Call(new { cmd = "ocr_tesseract", data = payload.Data, width = payload.Width, height = payload.Height, variant = v }, token);
        return result.GetProperty("text").GetString() ?? "";
    }

    static IReadOnlyList<int> ParsePageRange(string input, int pageCount)
    {
        var pages = new SortedSet<int>();
        foreach (var part in input.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('-', StringSplitOptions.TrimEntries);
            if (pair.Length == 1 && int.TryParse(pair[0], out var one)) pages.Add(one - 1);
            else if (pair.Length == 2 && int.TryParse(pair[0], out var start) && int.TryParse(pair[1], out var end) && end >= start)
                for (var number = start; number <= end; number++) pages.Add(number - 1);
            else throw new InvalidOperationException($"Invalid page range: {part}");
        }
        if (pages.Count == 0 || pages.Any(page => page < 0 || page >= pageCount)) throw new InvalidOperationException($"Enter pages from 1 to {pageCount}");
        return pages.ToList();
    }

    void SetOcrResult(string text, string engine = "", List<PageExtraction>? sections = null)
    {
        _originalText = text; _editedText = text; _hasEdits = false; _formattedText = null; _pageSections = sections ?? [];
        _pendingSections = _pageSections;
        _lastEngine = engine; ResultEngine.Text = engine;
        ResultMode.SelectedIndex = 0; SetOutput(text); ApplyTextDirection();
    }
    void SetOutput(string text) { _suppressOutputChange = true; OcrOutput.Text = text; OcrOutput.CaretIndex = 0; _suppressOutputChange = false; }

    void FormatText_Click(object sender, RoutedEventArgs e)
    {
        if (_formattedText is null) _formattedText = FormatOcrPage(_originalText,_lastEngine);
        ResultMode.SelectedIndex = 1;
        SetOutput(_pageSections.Count > 0 ? CurrentDisplayText() : _formattedText);
        StatusText.Content = "Formatted view created; original OCR output remains preserved";
    }

    // Paragraph reconstruction ported from the reference application. It only joins
    // wrapped lines; characters, punctuation and diacritics stay exactly as OCR returned them.
    static string FormatParagraphs(string text) => TextTools.FormatNeatParagraphs(text);

    static string FormatOcrPage(string text,string engine)
    {
        if (!engine.StartsWith("Nuqta",StringComparison.OrdinalIgnoreCase)) return FormatParagraphs(text);
        var blocks = new List<string>();
        var paragraph = new List<string>();
        var table = new List<string>();
        void FlushParagraph()
        {
            if (paragraph.Count == 0) return;
            var formatted = FormatParagraphs(string.Join("\n",paragraph));
            if (formatted.Length > 0) blocks.Add(formatted);
            paragraph.Clear();
        }
        void FlushTable()
        {
            if (table.Count == 0) return;
            blocks.Add(string.Join("\n",table));
            table.Clear();
        }
        foreach (var line in text.Replace("\r\n","\n").Replace('\r','\n').Split('\n'))
        {
            var trimmed = line.Trim();
            var isTable = (trimmed.StartsWith('|') && trimmed.EndsWith('|')) ||
                System.Text.RegularExpressions.Regex.IsMatch(trimmed,@"</?(?:table|thead|tbody|tr|td|th)\b",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (isTable)
            {
                FlushParagraph();
                table.Add(line);
            }
            else
            {
                FlushTable();
                paragraph.Add(line);
            }
        }
        FlushTable(); FlushParagraph();
        return string.Join("\n\n",blocks);
    }

    void ResultMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (OcrOutput is null) return;
        if (_hasEdits && ResultMode.SelectedIndex == 0) { SetOutput(_editedText); return; }
        if (_pageSections.Count > 0) { SetOutput(CurrentDisplayText()); ApplyTextDirection(); return; }
        switch (ResultMode.SelectedIndex)
        {
            case 0: SetOutput(_originalText); break;
            case 1: _formattedText ??= FormatOcrPage(_originalText,_lastEngine); SetOutput(_formattedText); break;
            case 2:
                SetOutput(_pageSections.Count > 0
                    ? JoinStructured(_pageSections, true)
                    : TextTools.FormatNeatParagraphs(_originalText));
                break;
        }
        ApplyTextDirection();
    }

    void DisplayMode_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyTextDirection();

    void ApplyTextDirection()
    {
        if (OcrOutput is null || DisplayMode.SelectedItem is not ComboBoxItem item) return;
        var mode = item.Content?.ToString(); var containsArabic = OcrOutput.Text.Any(c => c >= '\u0600' && c <= '\u08FF');
        OcrOutput.FlowDirection = mode switch
        {
            "Arabic RTL" => FlowDirection.RightToLeft, "English LTR" => FlowDirection.LeftToRight,
            "Mixed" or "Auto" => containsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            _ => FlowDirection.LeftToRight
        };
    }

    void Results_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressOutputChange) return;
        if (_extractRunning) _userEditedDuringExtraction = true;
        _hasEdits = true; _editedText = OcrOutput.Text;
        if (!_expandedEditor) _richDirty = false;
        ApplyTextDirection();
    }

    List<int> SearchOccurrences(string query)
    {
        var hits = new List<int>(); if (string.IsNullOrEmpty(query)) return hits;
        var text = _expandedEditor ? RichPlainText() : OcrOutput.Text;
        var at = 0;
        while (at <= text.Length - query.Length)
        {
            var i = text.IndexOf(query, at, StringComparison.CurrentCultureIgnoreCase);
            if (i < 0) break; hits.Add(i); at = i + Math.Max(1, query.Length);
        }
        return hits;
    }

    void UpdateSearchCount(int currentIndex = -1)
    {
        var hits = SearchOccurrences(SearchBox.Text);
        SearchCount.Text = string.IsNullOrWhiteSpace(SearchBox.Text) ? "" : currentIndex >= 0 && hits.Count > 0 ? $"{currentIndex + 1}/{hits.Count}" : $"{hits.Count} match(es)";
    }

    void SearchBox_TextChanged(object sender, TextChangedEventArgs e) { if (SearchCount is not null) UpdateSearchCount(); }

    void SearchBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; SearchNext_Click(sender, e); }
    }

    void GoToHit(int hit, int ordinal)
    {
        var query = SearchBox.Text;
        if (_expandedEditor)
        {
            var doc = RichEditor.Document;
            var start = doc.ContentStart.GetPositionAtOffset(hit);
            var end = doc.ContentStart.GetPositionAtOffset(hit + query.Length);
            RichEditor.Selection.Select(start, end); RichEditor.Focus();
        }
        else { OcrOutput.Select(hit, query.Length); OcrOutput.Focus(); }
        UpdateSearchCount(ordinal);
    }

    void SearchNext_Click(object sender, RoutedEventArgs e)
    {
        var hits = SearchOccurrences(SearchBox.Text);
        if (hits.Count == 0) { StatusText.Content = "Search text not found"; UpdateSearchCount(); return; }
        var caret = _expandedEditor ? RichPlainText().Length : OcrOutput.SelectionStart + OcrOutput.SelectionLength;
        var idx = hits.FindIndex(h => h >= caret); if (idx < 0) idx = 0;
        GoToHit(hits[idx], idx);
    }

    void SearchPrev_Click(object sender, RoutedEventArgs e)
    {
        var hits = SearchOccurrences(SearchBox.Text);
        if (hits.Count == 0) { StatusText.Content = "Search text not found"; UpdateSearchCount(); return; }
        var caret = _expandedEditor ? 0 : OcrOutput.SelectionStart;
        var idx = -1; for (var i = 0; i < hits.Count; i++) if (hits[i] < caret) idx = i;
        if (idx < 0) idx = hits.Count - 1;
        GoToHit(hits[idx], idx);
    }

    void EditorFontSize_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (OcrOutput is not null && EditorFontSize.SelectedItem is ComboBoxItem item && double.TryParse(item.Content?.ToString(), out var size))
        {
            // A WPF TextBox has no LineHeight property; its line spacing follows the font
            // metrics, which is about 1.3 x the font size for Segoe UI.
            OcrOutput.FontSize = size;
            if (_editorFontLoaded)
            {
                try
                {
                    SaveUiSetting("editor_font_size", size);
                }
                catch (Exception ex) { StatusText.Content = $"Could not save editor font size: {ex.Message}"; }
            }
        }
    }

    void SaveUiSetting(string key, object value)
    {
        try
        {
            var path = Path.Combine(ResolveDataDirectory(), "ui-settings.json");
            var settings = new Dictionary<string, object>();
            if (File.Exists(path))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                foreach (var property in document.RootElement.EnumerateObject())
                    settings[property.Name] = property.Value.ValueKind == JsonValueKind.Number
                        ? property.Value.GetDouble() : property.Value.GetString() ?? "";
            }
            settings[key] = value;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(settings), new UTF8Encoding(false));
        }
        catch (Exception ex) { StatusText.Content = $"Could not save the setting: {ex.Message}"; }
    }

    void RestoreUiSettings()
    {
        try
        {
            var path = Path.Combine(ResolveDataDirectory(), "ui-settings.json");
            if (File.Exists(path))
            {
                using var settings = JsonDocument.Parse(File.ReadAllText(path));
                var root = settings.RootElement;
                if (root.TryGetProperty("editor_font_size", out var fontSize) && fontSize.TryGetDouble(out var size))
                {
                    var match = EditorFontSize.Items.OfType<ComboBoxItem>()
                        .FirstOrDefault(item => item.Content?.ToString() == size.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    if (match is not null) EditorFontSize.SelectedItem = match;
                }
                if (root.TryGetProperty("default_engine", out var engine) && engine.TryGetInt32(out var index) && index is >= 0 and <= 16)
                    OcrEngineChoice.SelectedIndex = index;
            }
        }
        catch (Exception ex) { Debug.WriteLine($"Ignoring invalid UI preferences: {ex.Message}"); }
        _editorFontLoaded = true;
    }

    void MaximizeEditor_Click(object sender, RoutedEventArgs e)
    {
        if (_expandedEditor) { BackToPdf_Click(sender, e); return; }
        _expandedEditor = true;
        DocumentScroll.Visibility = Visibility.Collapsed; ViewerHint.Visibility = Visibility.Collapsed;
        ExpandedEditor.Visibility = Visibility.Visible;
        MaximizeEditorButton.Content = "⛶";
        if (!_richDirty && (_richAppendedPages.Count == 0 || _hasEdits)) { _writingRich = true; try { LoadRichDocument(); } finally { _writingRich = false; } }
        UpdateRichCounts();
        RichEditor.Focus();
    }

    void BackToPdf_Click(object sender, RoutedEventArgs e)
    {
        if (!_expandedEditor) return;
        if (_richDirty) SyncRichToCompact();
        _expandedEditor = false;
        ExpandedEditor.Visibility = Visibility.Collapsed;
        DocumentScroll.Visibility = Visibility.Visible;
        if (_pdf is null && _currentImage is null) ViewerHint.Visibility = Visibility.Visible;
    }

    string RichPlainText() => new TextRange(RichEditor.Document.ContentStart, RichEditor.Document.ContentEnd).Text;

    void SyncRichToCompactSilent() { /* compact text is synced on Back to PDF */ }

    void SyncRichToCompact()
    {
        var text = RichPlainText().TrimEnd('\r', '\n');
        _editedText = text; _hasEdits = true;
        // _originalText is deliberately untouched: it stays the untouched OCR output.
        if (OcrOutput.Text != text) SetOutput(text);
        ApplyTextDirection();
        StatusText.Content = "Edits kept in the results panel; Original OCR output is preserved separately";
    }

    static bool ParagraphIsArabic(string text) => text.Any(c => c >= '\u0600' && c <= '\u08FF');

    void LoadRichDocument()
    {
        var doc = new FlowDocument();
        // Keep only the document's default foreground theme-bound. Runs with
        // explicit user colors (and export formatting) retain their own brush.
        doc.SetResourceReference(TextElement.ForegroundProperty, "EditorForeground");
        var fontSize = EditorFontSize.SelectedItem is ComboBoxItem fi && double.TryParse(fi.Content?.ToString(), out var fs) ? fs : 12;
        doc.FontSize = fontSize;
        // While extraction runs, the live sections are the source of truth so
        // pages completed so far are never lost by rebuilding this document.
        var sections = _extractRunning && _pendingSections.Count > 0 ? _pendingSections : _pageSections;
        _richAppendedPages.Clear();
        if (!_hasEdits && (sections.Count > 1 || (_extractRunning && sections.Count == 1)))
        {
            foreach (var section in sections.OrderBy(s => s.Number))
            {
                var header = new Paragraph(new Run($"PAGE {section.Number + 1:D3}  \u00b7  {section.Engine}"))
                    { TextAlignment = TextAlignment.Center, Tag = $"PAGE:{section.Number}", Margin = new Thickness(0, 14, 0, 6) };
                header.Inlines.FirstInline.FontWeight = FontWeights.Bold;
                if (header.Inlines.FirstInline is Run hr) hr.Foreground = Brushes.Gray;
                doc.Blocks.Add(header);
                // Formatted text is already paragraph-joined (blank-line
                // separated): one justified Paragraph per reconstructed
                // paragraph, not one per OCR line. No artificial spaces or
                // tatweel are inserted; WPF justification handles spacing.
                foreach (var paraText in section.Formatted.Split(new[] { "\n\n" }, StringSplitOptions.None))
                {
                    var t = paraText.Trim();
                    if (t.Length == 0) continue;
                    var para = new Paragraph(new Run(t.Replace("\r", "")))
                        { TextAlignment = TextAlignment.Justify, Tag = $"TEXT:{section.Number}", Margin = new Thickness(0, 0, 0, 4) };
                    para.FlowDirection = ParagraphIsArabic(t) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                    doc.Blocks.Add(para);
                }
                _richAppendedPages.Add(section.Number);
            }
        }
        else
        {
            var source = _hasEdits ? _editedText : string.IsNullOrWhiteSpace(OcrOutput.Text) ? _originalText : OcrOutput.Text;
            foreach (var paraText in FormatParagraphs(source).Split(new[] { "\n\n" }, StringSplitOptions.None))
            {
                var t = paraText.Trim();
                if (t.Length == 0) { doc.Blocks.Add(new Paragraph()); continue; }
                var para = new Paragraph(new Run(t.Replace("\r", "")))
                    { TextAlignment = TextAlignment.Justify, Margin = new Thickness(0, 0, 0, 4) };
                para.FlowDirection = ParagraphIsArabic(t) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                doc.Blocks.Add(para);
            }
        }
        RichEditor.Document = doc;
        if (RichFontFamily.SelectedItem is ComboBoxItem fam && fam.Content?.ToString() is { } famName)
            RichEditor.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, new System.Windows.Media.FontFamily(famName));
        UpdateRichCounts();
    }

    void UpdateRichCounts()
    {
        if (RichCounts is null) return;
        var text = RichPlainText();
        var words = text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
        RichCounts.Text = $"{words} words \u00b7 {text.Length} characters";
    }

    void RichEditor_TextChanged(object sender, TextChangedEventArgs e) { if (_writingRich) return; if (_expandedEditor) _richDirty = true; UpdateRichCounts(); }
    void RichEditor_SelectionChanged(object sender, RoutedEventArgs e) { }

    IEnumerable<Paragraph> SelectedParagraphs()
    {
        var startPara = RichEditor.Selection.Start.Paragraph;
        var endPara = RichEditor.Selection.End.Paragraph;
        var current = startPara;
        while (current is not null)
        {
            yield return current;
            if (current == endPara) yield break;
            current = current.NextBlock as Paragraph;
        }
    }

    void RichFont_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (RichEditor is null || !IsLoaded) return;
        RichEditor.Focus();
        if (sender == RichFontFamily && RichFontFamily.SelectedItem is ComboBoxItem fam)
            RichEditor.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, new System.Windows.Media.FontFamily(fam.Content?.ToString() ?? "Segoe UI"));
        if (sender == RichFontSize && RichFontSize.SelectedItem is ComboBoxItem sz && double.TryParse(sz.Content?.ToString(), out var size))
            RichEditor.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, size);
    }

    void RichBold_Click(object sender, RoutedEventArgs e) { RichEditor.Focus(); EditingCommands.ToggleBold.Execute(null, RichEditor); }
    void RichItalic_Click(object sender, RoutedEventArgs e) { RichEditor.Focus(); EditingCommands.ToggleItalic.Execute(null, RichEditor); }
    void RichUnderline_Click(object sender, RoutedEventArgs e) { RichEditor.Focus(); EditingCommands.ToggleUnderline.Execute(null, RichEditor); }
    void RichUndo_Click(object sender, RoutedEventArgs e) { if (RichEditor.CanUndo) RichEditor.Undo(); }
    void RichRedo_Click(object sender, RoutedEventArgs e) { if (RichEditor.CanRedo) RichEditor.Redo(); }
    void RichAlignLeft_Click(object sender, RoutedEventArgs e) { RichEditor.Focus(); EditingCommands.AlignLeft.Execute(null, RichEditor); }
    void RichAlignCenter_Click(object sender, RoutedEventArgs e) { RichEditor.Focus(); EditingCommands.AlignCenter.Execute(null, RichEditor); }
    void RichAlignRight_Click(object sender, RoutedEventArgs e) { RichEditor.Focus(); EditingCommands.AlignRight.Execute(null, RichEditor); }
    void RichAlignJustify_Click(object sender, RoutedEventArgs e) { RichEditor.Focus(); EditingCommands.AlignJustify.Execute(null, RichEditor); }

    void RichColor_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (RichEditor is null || RichTextColor?.SelectedItem is not ComboBoxItem item) return;
        var name = item.Content?.ToString() ?? "Black";
        // ConvertFromString may return null for an unrecognized value; fall back
        // explicitly to Black instead of casting null to non-nullable Brush.
        var brush = new BrushConverter().ConvertFromString(name) as Brush ?? Brushes.Black;
        RichEditor.Focus(); RichEditor.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, brush);
    }

    void RichRtl_Click(object sender, RoutedEventArgs e) { foreach (var para in SelectedParagraphs()) para.FlowDirection = FlowDirection.RightToLeft; }
    void RichLtr_Click(object sender, RoutedEventArgs e) { foreach (var para in SelectedParagraphs()) para.FlowDirection = FlowDirection.LeftToRight; }
    void RichBullets_Click(object sender, RoutedEventArgs e) { foreach (var para in SelectedParagraphs()) SetListPrefix(para, "\u2022 "); }
    void RichNumbering_Click(object sender, RoutedEventArgs e) { var n = 1; foreach (var para in SelectedParagraphs()) SetListPrefix(para, $"{n++}. "); }

    static void SetListPrefix(Paragraph para, string prefix)
    {
        var tag = para.Tag as string ?? "";
        var kind = prefix.StartsWith("\u2022") ? "|B" : "|N";
        if (tag.Contains(kind)) return;
        tag = tag.Replace("|B", "").Replace("|N", "") + kind;
        para.Tag = tag;
        var run = para.Inlines.FirstInline as Run;
        if (run is not null && !run.Text.StartsWith(prefix)) run.Text = prefix + run.Text.TrimStart('\u2022', ' ');
    }
    void RichIndentIn_Click(object sender, RoutedEventArgs e) { foreach (var para in SelectedParagraphs()) para.Margin = new Thickness(Math.Min(160, para.Margin.Left + 24), para.Margin.Top, Math.Min(160, para.Margin.Right + 24), para.Margin.Bottom); }
    void RichIndentOut_Click(object sender, RoutedEventArgs e) { foreach (var para in SelectedParagraphs()) para.Margin = new Thickness(Math.Max(0, para.Margin.Left - 24), para.Margin.Top, Math.Max(0, para.Margin.Right - 24), para.Margin.Bottom); }

    void RichZoom_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RichEditor is not null) RichEditor.LayoutTransform = new ScaleTransform(e.NewValue, e.NewValue);
    }

    bool RichFindAt(int fromIndex, out int hit)
    {
        var query = RichFindBox.Text; hit = -1;
        if (string.IsNullOrEmpty(query)) return false;
        var text = RichPlainText();
        hit = text.IndexOf(query, Math.Min(fromIndex, text.Length), StringComparison.CurrentCultureIgnoreCase);
        if (hit < 0) hit = text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase);
        return hit >= 0;
    }

    void RichSelectHit(int hit)
    {
        var doc = RichEditor.Document;
        var start = doc.ContentStart.GetPositionAtOffset(hit);
        var end = doc.ContentStart.GetPositionAtOffset(hit + RichFindBox.Text.Length);
        RichEditor.Selection.Select(start, end); RichEditor.Focus();
        try { RichEditor.ScrollToEnd(); } catch { }
    }

    void RichFindBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; RichFindNext_Click(sender, e); } }
    void RichFindNext_Click(object sender, RoutedEventArgs e)
    {
        var caret = RichEditor.Selection.Start.GetOffsetToPosition(RichEditor.Document.ContentStart) + RichEditor.Selection.Text.Length;
        if (RichFindAt(caret, out var hit)) RichSelectHit(hit);
        else StatusText.Content = "Text not found in document";
    }
    void RichReplace_Click(object sender, RoutedEventArgs e)
    {
        if (RichEditor.Selection.Text.Equals(RichFindBox.Text, StringComparison.CurrentCultureIgnoreCase))
            RichEditor.Selection.Text = RichReplaceBox.Text;
        else RichFindNext_Click(sender, e);
    }
    void RichReplaceAll_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(RichFindBox.Text)) return;
        var text = RichPlainText();
        var replaced = Regex.Replace(text, Regex.Escape(RichFindBox.Text), RichReplaceBox.Text.Replace("$", "$$"), RegexOptions.IgnoreCase);
        var replacedText = replaced;
        // Rebuild paragraphs from plain text (formatting of replaced runs is lost, words are kept).
        var doc = new FlowDocument { FontSize = RichEditor.FontSize };
        foreach (var line in replacedText.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var para = new Paragraph(new Run(line.TrimEnd('\r')));
            para.FlowDirection = ParagraphIsArabic(line) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            doc.Blocks.Add(para);
        }
        RichEditor.Document = doc; UpdateRichCounts();
    }

    async void ExtractPdfText_Click(object sender, RoutedEventArgs e)
    {
        if (_pdf is null) { StatusText.Content = "Native PDF text extraction requires an open PDF"; return; }
        if (!ResetResults()) return;
        var session = _session;
        var timer = Stopwatch.StartNew(); ProcessingStatus.Content = "Extracting native PDF text…";
        try
        {
            var result = await Call(new { cmd = "text", path = _pdf, page = _page });
            if (session != _session) return;
            SetOcrResult(result.GetProperty("text").GetString() ?? "", "Native PDF text (PDFium)"); StatusText.Content = "Native PDF text extracted (no AI OCR)";
        }
        catch (Exception ex) { StatusText.Content = ex.Message; }
        finally { timer.Stop(); if (session == _session) ProcessingStatus.Content = $"Elapsed {timer.Elapsed:mm\\:ss}"; }
    }

    void Undo_Click(object sender, RoutedEventArgs e) { if (OcrOutput.CanUndo) OcrOutput.Undo(); }
    void Redo_Click(object sender, RoutedEventArgs e) { if (OcrOutput.CanRedo) OcrOutput.Redo(); }
    void CopySelected_Click(object sender, RoutedEventArgs e) { if (!string.IsNullOrEmpty(OcrOutput.SelectedText)) { Clipboard.SetText(OcrOutput.SelectedText); StatusText.Content = "Selected text copied"; } }
    void CopyAll_Click(object sender, RoutedEventArgs e)
    {
        var text = CopyWithNumbers?.IsChecked == true && _pageSections.Count > 0 ? JoinStructured(_pageSections, true) : OcrOutput.Text ?? "";
        Clipboard.SetText(text); StatusText.Content = "All result text copied";
    }

    int CurrentSectionNumber()
    {
        if (_pageSections.Count == 0) return _page;
        var caret = OcrOutput.CaretIndex; var pos = 0;
        foreach (var section in _pageSections.OrderBy(s => s.Number))
        {
            var len = section.Original.Length + 2;
            if (caret < pos + len) return section.Number;
            pos += len;
        }
        return _pageSections.OrderBy(s => s.Number).Last().Number;
    }

    void CopyCurrentPage_Click(object sender, RoutedEventArgs e)
    {
        if (_pageSections.Count == 0) { CopyAll_Click(sender, e); return; }
        var number = CurrentSectionNumber();
        var section = _pageSections.FirstOrDefault(s => s.Number == number);
        if (section is null) { StatusText.Content = "No page at the caret"; return; }
        var text = CopyWithNumbers?.IsChecked == true ? $"PAGE {number + 1:D3}\n{section.Formatted}" : section.Original;
        Clipboard.SetText(text); StatusText.Content = $"Page {number + 1:D3} copied";
    }

    void JumpToPage_Click(object sender, RoutedEventArgs e)
    {
        var box = new TextBox { Width = 120, Height = 28, Padding = new Thickness(8, 2, 8, 2), FontSize = 12, VerticalContentAlignment = VerticalAlignment.Center };
        var ok = new System.Windows.Controls.Button { Content = "Go", Width = 64, Height = 28, Margin = new Thickness(8, 0, 0, 0), IsDefault = true };
        var panel = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock { Text = "Page number:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        panel.Children.Add(box); panel.Children.Add(ok);
        var window = new Window { Owner = this, Title = "Jump to Page", Content = panel, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize };
        window.SetResourceReference(Window.BackgroundProperty, "WindowBackground");
        ok.Click += (_, _) => window.Close();
        box.KeyDown += (_, args) => { if (args.Key == Key.Enter) window.Close(); };
        window.ShowDialog();
        if (!int.TryParse(box.Text, out var page)) return;
        page = Math.Clamp(page, 1, Math.Max(1, _pageSections.Count > 0 ? _pageSections.Max(s => s.Number) + 1 : _pages));
        if (_pageSections.Count > 0)
        {
            ResultMode.SelectedIndex = 2;
            var header = $"PAGE {page:D3}";
            var at = OcrOutput.Text.IndexOf(header, StringComparison.Ordinal);
            if (at >= 0) { OcrOutput.Select(at, header.Length); OcrOutput.Focus(); OcrOutput.ScrollToVerticalOffset(OcrOutput.GetLineIndexFromCharacterIndex(at)); }
            if (_pdf is not null && page - 1 < _pages && page - 1 >= 0) { _page = page - 1; Pages.SelectedIndex = _page; }
            StatusText.Content = $"Page {page:D3}";
        }
        else if (_pdf is not null) { _page = page - 1; Pages.SelectedIndex = _page; }
    }

    async void RetryFailed_Click(object sender, RoutedEventArgs e)
    {
        if (_failedPages.Count == 0 || _pdf is null) return;
        var failed = _failedPages.Distinct().OrderBy(x => x).ToList();
        if (_extractRunning) return;
        var engine = _lastFailedEngine;
        var session = ++_session;
        ClearResults.Content = "Cancel and Clear";
        RetryFailedButton.Visibility = Visibility.Collapsed;
        _extractCts?.Cancel(); _extractCts?.Dispose(); _extractCts = new CancellationTokenSource();
        var token = _extractCts.Token; var timer = Stopwatch.StartNew(); _extractTimer = timer;
        _extractRunning = true; _totalPagesForProgress = _livePages.Count;
        CancelExtractionButton.Visibility = Visibility.Visible; ExtractionProgress.Visibility = Visibility.Visible;
        try
        {
            await ExtractPdfPages(failed, engine, _lastFailedDpi, timer, token, true);
            _pageSections = _pendingSections;
            StatusText.Content = _failedPages.Count > 0 ? $"Retry finished with {_failedPages.Count} failed page(s)" : "Failed pages retried successfully";
        }
        catch (OperationCanceledException) { StatusText.Content = "Retry cancelled; completed pages preserved"; }
        catch (Exception ex) { StatusText.Content = $"Retry failed: {ex.Message}"; }
        finally
        {
            if (session == _session) {
            ClearResults.Content = "Clear Text"; ExtractionProgress.Visibility = Visibility.Collapsed;
            _extractRunning = false; CancelExtractionButton.Visibility = Visibility.Collapsed;
            if (_failedPages.Count > 0) RetryFailedButton.Visibility = Visibility.Visible;
            }
        }
    }
    async void SaveTxt_Click(object sender, RoutedEventArgs e) => await SaveText("Text files|*.txt", "ocr-results.txt");
    void SaveWord_Click(object sender, RoutedEventArgs e)
    {
        var text = _expandedEditor ? RichPlainText() : OcrOutput.Text ?? "";
        if (string.IsNullOrWhiteSpace(text)) { StatusText.Content = "Nothing to export"; return; }
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Word / RTF (*.rtf)|*.rtf", FileName = "ocr-results.rtf" };
        if (dlg.ShowDialog() != true) return;
        var doc = _expandedEditor ? RichEditor.Document : new System.Windows.Documents.FlowDocument(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(text)) { FlowDirection = ParagraphIsArabic(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight });
        var range = new System.Windows.Documents.TextRange(doc.ContentStart, doc.ContentEnd);
        using var fs = File.Create(dlg.FileName);
        range.Save(fs, System.Windows.DataFormats.Rtf);
        StatusText.Content = $"Saved Word/RTF to {dlg.FileName}";
    }
    async void SaveMarkdown_Click(object sender, RoutedEventArgs e) => await SaveText("Markdown files|*.md", "ocr-results.md");

    async Task SaveText(string filter, string name)
    {
        var dialog = new SaveFileDialog { Filter = filter, FileName = name, DefaultExt = Path.GetExtension(name) };
        if (dialog.ShowDialog(this) == true) await File.WriteAllTextAsync(dialog.FileName, _expandedEditor ? RichPlainText() : OcrOutput.Text ?? "", new UTF8Encoding(false));
    }

    async void PasteImage_Click(object sender, RoutedEventArgs e) => await PasteClipboardImage();

    async Task PasteClipboardImage()
    {
        if (!Clipboard.ContainsImage()) { StatusText.Content = "The clipboard does not contain an image"; return; }
        var image = Clipboard.GetImage(); if (image is null) return; if (image.CanFreeze) image.Freeze();
        if (!ConfirmReplaceDocument("Paste image")) return;
        _session++; _extractCts?.Cancel(); _extractRunning = _hasEdits = _richDirty = false; ResetResults();
        ShowImage(image, "Clipboard image"); StatusText.Content = "Clipboard image pasted; running OCR…";
        await RecognizeImmediate(image);
    }

    Task RecognizeImmediate(BitmapSource image, EngineKind? engineOverride = null)
    {
        _immediateEngineOverride = engineOverride;
        Extract_Click(this,new RoutedEventArgs());
        _immediateEngineOverride = null;
        return Task.CompletedTask;
    }

    void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) != 0 && Clipboard.ContainsImage()) { e.Handled = true; _ = PasteClipboardImage(); }
        else if (e.Key == Key.O && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { e.Handled = true; Open_Click(this, new RoutedEventArgs()); }
    }

    void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        ZoomSlider.Value = Math.Clamp(ZoomSlider.Value + (e.Delta > 0 ? 0.1 : -0.1), ZoomSlider.Minimum, ZoomSlider.Maximum);
        e.Handled = true;
    }

    void Snip_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _snipTrayIcon!.Visible = true;
        EnsureFloatingSnipWindow().Show();
        _snipTrayIcon.ShowBalloonTip(1800, "Smart Snip is ready", "Open the window to capture, then click the scissors button and drag a rectangle.", Forms.ToolTipIcon.Info);
    }

    async Task RunSmartSnipAsync()
    {
        if (_snipInProgress) return;
        _snipInProgress = true;
        WindowState = WindowState.Minimized; await Task.Delay(250);
        try
        {
            var bounds = Forms.SystemInformation.VirtualScreen;
            using var full = new System.Drawing.Bitmap(bounds.Width, bounds.Height);
            await Task.Run(() => { using var graphics = System.Drawing.Graphics.FromImage(full); graphics.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size); });
            using var overlay = new Forms.Form
            {
                FormBorderStyle = Forms.FormBorderStyle.None, StartPosition = Forms.FormStartPosition.Manual,
                Bounds = bounds, TopMost = true, ShowInTaskbar = false, KeyPreview = true,
                Cursor = Forms.Cursors.Cross, BackgroundImage = full, BackgroundImageLayout = Forms.ImageLayout.Stretch,
                BackColor = System.Drawing.Color.Black
            };
            System.Drawing.Point? start = null; System.Drawing.Point? finish = null;
            overlay.Paint += (_, args) =>
            {
                using var shade = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(105, 0, 0, 0));
                args.Graphics.FillRectangle(shade, overlay.ClientRectangle);
                if (start is not { } first || finish is not { } last) return;
                var rect = RectangleFromPoints(first, last);
                using var fill = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(24, 0, 0, 0));
                using var edge = new System.Drawing.Pen(System.Drawing.Color.FromArgb(255, 40, 150, 255), 3);
                using var inner = new System.Drawing.Pen(System.Drawing.Color.White, 1) { DashPattern = new float[] { 4, 3 } };
                args.Graphics.FillRectangle(fill, rect);
                args.Graphics.DrawRectangle(edge, rect);
                var inset = System.Drawing.Rectangle.Inflate(rect, -2, -2);
                if (inset.Width > 0 && inset.Height > 0) args.Graphics.DrawRectangle(inner, inset);
                args.Graphics.DrawString($"{rect.Width} × {rect.Height}", System.Drawing.SystemFonts.MessageBoxFont ?? System.Drawing.SystemFonts.DefaultFont, System.Drawing.Brushes.White, rect.Left + 5, rect.Top + 5);
            };
            overlay.MouseDown += (_, args) => { if (args.Button == Forms.MouseButtons.Left) { start = finish = args.Location; overlay.Invalidate(); } };
            overlay.MouseMove += (_, args) => { if (start is not null && args.Button == Forms.MouseButtons.Left) { finish = args.Location; overlay.Invalidate(); } };
            overlay.MouseUp += (_, args) => { if (start is not null && args.Button == Forms.MouseButtons.Left) { finish = args.Location; overlay.Close(); } };
            overlay.KeyDown += (_, args) => { if (args.KeyCode == Forms.Keys.Escape) { start = finish = null; overlay.Close(); } };
            overlay.ShowDialog();
            if (start is null || finish is null) return;
            var selected = RectangleFromPoints(start.Value, finish.Value);
            if (selected.Width < 4 || selected.Height < 4) return;
            var x = Math.Clamp(selected.X, 0, bounds.Width - 1);
            var y = Math.Clamp(selected.Y, 0, bounds.Height - 1);
            var width = Math.Clamp(selected.Width, 1, bounds.Width - x);
            var height = Math.Clamp(selected.Height, 1, bounds.Height - y);
            using var crop = full.Clone(new System.Drawing.Rectangle(x, y, width, height), full.PixelFormat);
            using var stream = new MemoryStream(); crop.Save(stream, System.Drawing.Imaging.ImageFormat.Png); stream.Position = 0;
            var bitmap = new BitmapImage(); bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.StreamSource = stream; bitmap.EndInit(); bitmap.Freeze();
            if (!ConfirmReplaceDocument("Screen capture")) return;
            _session++; _extractCts?.Cancel(); _extractRunning = _hasEdits = _richDirty = false; ResetResults();
            ShowImage(bitmap, "Screen capture");
            UpdateLayout();
            if (PdfPage.Source is not BitmapSource preview || preview.PixelWidth == 0) throw new InvalidOperationException("Captured image preview could not be rendered");
            StatusText.Content = $"Screen capture displayed ({preview.PixelWidth} × {preview.PixelHeight}px)";
            await RecognizeImmediate(bitmap, ResolveAutoEngine());
        }
        catch (Exception ex) { StatusText.Content = $"Screen capture failed: {ex.Message}"; }
        finally { _snipInProgress = false; ShowMainWindow(); }
    }

    static System.Drawing.Rectangle RectangleFromPoints(System.Drawing.Point first, System.Drawing.Point second) => new(
        Math.Min(first.X, second.X), Math.Min(first.Y, second.Y),
        Math.Abs(first.X - second.X), Math.Abs(first.Y - second.Y));

    async void ModelManager_Click(object sender, RoutedEventArgs e)
    {
        if (_extractRunning || _downloadRunning) { StatusText.Content = "Finish extraction or download first."; return; }
        var manager = new ModelManagerWindow(
            async () => { await CheckModel(); UpdateSelectedModelLabels(SelectedEngine()); return _modelReady; },
            async () => { await StartModelDownload(); return _modelReady; },
            () => _modelReady,
            () => { _modelReady = false; try { _worker?.Kill(true); _worker?.Dispose(); } catch { } _worker = null; StopEasyOcr(); try { _nuqtaWorker?.StopAsync().GetAwaiter().GetResult(); } catch { } },
            request => Call(request),
            async index =>
            {
                await CheckPaddle();
                await CheckPaddleProfiles();
                await CheckTesseract();
                CheckEasy();
                CheckNuqtaProfiles();
                if (!EngineSelectable((EngineKind)index)) throw new InvalidOperationException("Verify this engine first.");
                OcrEngineChoice.SelectedIndex = index;
                SaveUiSetting("default_engine", index);
            },
            OcrEngineChoice.SelectedIndex,
            OcrEasyVerifyAsync,
            RunNuqtaBenchmarkAsync,
            () => _nuqtaWorker?.StopAsync() ?? Task.CompletedTask) { Owner = this };
        manager.ProgressSource = () => ProgressLabel.Text;
        manager.Show();
        if (!_modelReady) await CheckModel();
        // Installs/removals inside the manager change what is actually present;
        // refresh readiness now instead of trusting the startup probe.
        await CheckPaddle();
        await CheckPaddleProfiles();
        await CheckTesseract();
        CheckEasy();
        CheckNuqtaProfiles();
        _lastEngineIndex = OcrEngineChoice.SelectedIndex;
        UpdateSelectedModelLabels(SelectedEngine());
    }

    async Task StartModelDownload()
    {
        if (_downloadRunning) return;
        _downloadRunning = true; CancelDownloadButton.Visibility = Visibility.Visible; ExtractionProgress.Visibility = Visibility.Visible;
        ExtractionProgress.IsIndeterminate = true; ProgressLabel.Text = "Preparing verified model files…";
        try
        {
            await Call(new { cmd = "install_model" });
            ModelStatusIcon.Text = "↓"; ModelStatusIcon.Foreground = Brushes.DarkOrange; ModelStatus.Text = "OCRia 1.5 Downloading";
            long previous = 0; var sampleAt = Stopwatch.GetTimestamp();
            while (true)
            {
                var data = await Call(new { cmd = "download_status" });
                var running = data.GetProperty("running").GetBoolean(); var bytes = data.GetProperty("bytes").GetInt64();
                var total = data.GetProperty("total").GetInt64(); var stage = data.GetProperty("stage").GetString() ?? "";
                var now = Stopwatch.GetTimestamp(); var seconds = Math.Max(.01, Stopwatch.GetElapsedTime(sampleAt, now).TotalSeconds);
                var speed = Math.Max(0, bytes - previous) / seconds; previous = bytes; sampleAt = now;
                var eta = speed > 0 && total > bytes ? TimeSpan.FromSeconds((total - bytes) / speed).ToString(@"hh\:mm\:ss") : "estimating";
                ExtractionProgress.IsIndeterminate = total <= 0 || stage.Contains("Installing", StringComparison.OrdinalIgnoreCase);
                if (total > 0) ExtractionProgress.Value = Math.Clamp(bytes * 100d / total, 0, 100);
                ProgressLabel.Text = $"{stage} · {bytes / 1_000_000d:F1} / {total / 1_000_000d:F1} MB · {(total > 0 ? bytes * 100d / total : 0):F1}% · {speed / 1_000_000d:F2} MB/s · ETA {eta}";
                if (!running)
                {
                    var error = data.GetProperty("error");
                    if (error.ValueKind == JsonValueKind.String) throw new InvalidOperationException(error.GetString());
                    break;
                }
                await Task.Delay(600);
            }
            await CheckModel();
        }
        catch (Exception ex) { StatusText.Content = ex.Message; await CheckModel(); }
        finally
        {
            _downloadRunning = false; CancelDownloadButton.Visibility = Visibility.Collapsed;
            ExtractionProgress.IsIndeterminate = false; ExtractionProgress.Visibility = Visibility.Collapsed;
        }
    }

    async void CancelModel_Click(object sender, RoutedEventArgs e)
    {
        try { await Call(new { cmd = "cancel_model" }); ProgressLabel.Text = "Cancellation requested; verified files and partial data remain on D:"; }
        catch (Exception ex) { StatusText.Content = ex.Message; }
    }
    void CancelExtraction_Click(object sender, RoutedEventArgs e) => _extractCts?.Cancel();

    async void Window_Drop(object sender, WpfDragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) await OpenDocument(files[0]);
    }


    // ---- DOCX export ----

    async void SaveDocxEdited_Click(object sender, RoutedEventArgs e) => await SaveDocx(edited: true);
    async void SaveDocxOriginal_Click(object sender, RoutedEventArgs e) => await SaveDocx(edited: false);

    async Task SaveDocx(bool edited)
    {
        var dialog = new SaveFileDialog { Filter = "Word document|*.docx", FileName = edited ? "ocr-edited.docx" : "ocr-original.docx", DefaultExt = ".docx" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            FlowDocument doc;
            if (edited)
            {
                if (_expandedEditor) SyncRichToCompact();
                if (_expandedEditor)
                {
                    using var buffer = new MemoryStream();
                    new TextRange(RichEditor.Document.ContentStart, RichEditor.Document.ContentEnd).Save(buffer, DataFormats.XamlPackage);
                    buffer.Position = 0;
                    doc = new FlowDocument();
                    new TextRange(doc.ContentStart, doc.ContentEnd).Load(buffer, DataFormats.XamlPackage);
                }
                else doc = BuildFlowFromText(_editedText.Length > 0 && _hasEdits ? _editedText : OcrOutput.Text,
                    _hasEdits ? new List<PageExtraction>() : _pageSections, formatted: false);
            }
            else doc = BuildFlowFromText(_originalText, _pageSections, formatted: false);
            // ExportDocx reads FlowDocument DependencyObjects (thread-affine); it must run on the UI thread.
            ExportDocx(doc, dialog.FileName, pageBreaks: _pageSections.Count > 1 && !edited);
            StatusText.Content = $"DOCX saved ({(edited ? "edited" : "original OCR")})";
        }
        catch (Exception ex) { StatusText.Content = $"DOCX export failed: {ex.Message}"; }
    }

    static FlowDocument BuildFlowFromText(string text, List<PageExtraction> sections, bool formatted)
    {
        var doc = new FlowDocument { FontSize = 12 };
        if (sections.Count > 1)
        {
            foreach (var section in sections.OrderBy(s => s.Number))
            {
                var header = new Paragraph(new Run($"PAGE {section.Number + 1:D3}")) { TextAlignment = TextAlignment.Center, Tag = $"PAGE:{section.Number}" };
                header.Inlines.FirstInline.FontWeight = FontWeights.Bold;
                doc.Blocks.Add(header);
                var bodyText = formatted ? section.Formatted : section.Original;
                var chunks = formatted
                    ? bodyText.Split(new[] { "\n\n" }, StringSplitOptions.None)
                    : bodyText.Split('\n');
                foreach (var chunk in chunks)
                {
                    var t = chunk.Trim();
                    if (t.Length == 0) continue;
                    var para = new Paragraph(new Run(t.Replace("\r", "")))
                        { Tag = $"TEXT:{section.Number}", TextAlignment = TextAlignment.Justify };
                    para.FlowDirection = ParagraphIsArabic(t) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                    doc.Blocks.Add(para);
                }
            }
        }
        else
        {
            foreach (var line in text.Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var para = new Paragraph(new Run(line.TrimEnd('\r'))) { TextAlignment = TextAlignment.Justify };
                para.FlowDirection = ParagraphIsArabic(line) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                doc.Blocks.Add(para);
            }
            if (doc.Blocks.FirstBlock is null) doc.Blocks.Add(new Paragraph(new Run("")));
        }
        return doc;
    }

    static string Esc(string s) => System.Security.SecurityElement.Escape(s) ?? "";

    static string RunXml(Run run)
    {
        var sb = new StringBuilder();
        sb.Append("<w:r><w:rPr>");
        try { if (TextElement.GetFontWeight(run) >= FontWeights.Bold) sb.Append("<w:b/>"); } catch { }
        try { if (TextElement.GetFontStyle(run) == FontStyles.Italic) sb.Append("<w:i/>"); } catch { }
        try { if (run.TextDecorations.Any(d => d.Location == TextDecorationLocation.Underline)) sb.Append("<w:u w:val=\"single\"/>"); } catch { }
        var family = "Segoe UI";
        try { family = TextElement.GetFontFamily(run)?.ToString().Split(',')[0].Trim() ?? family; } catch { }
        var size = 24;
        try { size = Math.Max(2, (int)Math.Round(TextElement.GetFontSize(run) * 2)); } catch { }
        sb.Append($"<w:rFonts w:ascii=\"{Esc(family)}\" w:hAnsi=\"{Esc(family)}\" w:cs=\"{Esc(family)}\"/>");
        sb.Append($"<w:sz w:val=\"{size}\"/><w:szCs w:val=\"{size}\"/>");
        try
        {
            if (run.Foreground is SolidColorBrush brush)
                sb.Append($"<w:color w:val=\"{brush.Color.R:X2}{brush.Color.G:X2}{brush.Color.B:X2}\"/>");
        }
        catch { }
        sb.Append("</w:rPr>");
        foreach (var seg in run.Text.Split('\n'))
        {
            if (seg.Length > 0) sb.Append($"<w:t xml:space=\"preserve\">{Esc(seg)}</w:t>");
            sb.Append("<w:br/>");
        }
        sb.Append("</w:r>");
        return sb.ToString();
    }

    static void ExportDocx(FlowDocument doc, string path, bool pageBreaks)
    {
        var body = new StringBuilder();
        foreach (var para in doc.Blocks.OfType<Paragraph>())
        {
            var text = new TextRange(para.ContentStart, para.ContentEnd).Text.Trim('\r', '\n');
            var tag = para.Tag as string;
            if (tag is not null && tag.StartsWith("PAGE:", StringComparison.Ordinal))
            {
                if (pageBreaks)
                {
                    body.Append("<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>");
                    continue;
                }
                body.Append($"<w:p><w:pPr><w:jc w:val=\"center\"/><w:rPr><w:b/></w:rPr></w:pPr><w:r><w:rPr><w:b/></w:rPr><w:t>{Esc(text)}</w:t></w:r></w:p>");
                continue;
            }
            var rtl = para.FlowDirection == FlowDirection.RightToLeft || ParagraphIsArabic(text);
            var align = para.TextAlignment switch
            {
                TextAlignment.Center => "center",
                TextAlignment.Right => "right",
                TextAlignment.Justify => "both",
                _ => rtl ? "right" : "left"
            };
            body.Append("<w:p><w:pPr>");
            if (rtl) body.Append("<w:bidi/><w:rtl/>");
            body.Append($"<w:jc w:val=\"{align}\"/>");
            if (tag is not null && tag.Contains("|B")) body.Append("<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr>");
            else if (tag is not null && tag.Contains("|N")) body.Append("<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"2\"/></w:numPr>");
            body.Append("</w:pPr>");
            foreach (var run in para.Inlines.OfType<Run>())
            {
                var cloneText = run.Text;
                if (tag is not null && (tag.Contains("|B") || tag.Contains("|N")))
                {
                    var trimmed = cloneText.TrimStart();
                    if (trimmed.StartsWith("\u2022")) cloneText = trimmed.Substring(1).TrimStart();
                    else { var dot = trimmed.IndexOf(". "); if (dot > 0 && dot < 5) cloneText = trimmed.Substring(dot + 1).TrimStart(); }
                }
                var clone = new Run(cloneText) { FontWeight = run.FontWeight, FontStyle = run.FontStyle, Foreground = run.Foreground };
                clone.SetValue(TextElement.FontSizeProperty, TextElement.GetFontSize(run));
                clone.SetValue(TextElement.FontFamilyProperty, TextElement.GetFontFamily(run));
                if (run.TextDecorations.Any(d => d.Location == TextDecorationLocation.Underline)) clone.TextDecorations = TextDecorations.Underline;
                body.Append(RunXml(clone));
            }
            if (!para.Inlines.OfType<Run>().Any()) body.Append($"<w:r><w:t xml:space=\"preserve\">{Esc(text)}</w:t></w:r>");
            body.Append("</w:p>");
        }
        var documentXml = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" + body +
            "<w:sectPr><w:footerReference w:type=\"default\" r:id=\"rId1\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"/><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\"/></w:sectPr></w:body></w:document>";
        var footerXml = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<w:ftr xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:p><w:pPr><w:jc w:val=\"center\"/></w:pPr><w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> PAGE </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r></w:p></w:ftr>";
        var numberingXml = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<w:numbering xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
            "<w:abstractNum w:abstractNumId=\"0\"><w:multiLevelType w:val=\"singleLevel\"/><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"bullet\"/><w:lvlText w:val=\"\u2022\"/><w:lvlJc w:val=\"left\"/><w:pPr><w:ind w:left=\"720\" w:hanging=\"360\"/></w:pPr></w:lvl></w:abstractNum>" +
            "<w:abstractNum w:abstractNumId=\"1\"><w:multiLevelType w:val=\"singleLevel\"/><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"decimal\"/><w:lvlText w:val=\"%1.\"/><w:lvlJc w:val=\"left\"/><w:pPr><w:ind w:left=\"720\" w:hanging=\"360\"/></w:pPr></w:lvl></w:abstractNum>" +
            "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num><w:num w:numId=\"2\"><w:abstractNumId w:val=\"1\"/></w:num></w:numbering>";
        var contentTypes = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
            "<Override PartName=\"/word/numbering.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml\"/>" +
            "<Override PartName=\"/word/footer1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.footer+xml\"/></Types>";
        var rels = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>";
        var docRels = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/footer\" Target=\"footer1.xml\"/>" +
            "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering\" Target=\"numbering.xml\"/></Relationships>";
        using var stream = File.Create(path);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        void Add(string name, string xml)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(xml);
        }
        Add("[Content_Types].xml", contentTypes);
        Add("_rels/.rels", rels);
        Add("word/document.xml", documentXml);
        Add("word/footer1.xml", footerXml);
        Add("word/numbering.xml", numberingXml);
        Add("word/_rels/document.xml.rels", docRels);
    }

    void SetTheme(string theme)
    {
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        dictionaries.Clear(); dictionaries.Add(new ResourceDictionary { Source = new Uri($"Themes/{theme}.xaml", UriKind.Relative) });
    }
    void DarkTheme_Click(object sender, RoutedEventArgs e) => SetTheme("Dark");
    void LightTheme_Click(object sender, RoutedEventArgs e) => SetTheme("Light");
    void Exit_Click(object sender, RoutedEventArgs e) => Close();
}

