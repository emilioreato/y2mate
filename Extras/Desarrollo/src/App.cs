using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("Y2Mate - Descarga Local")]
[assembly: AssemblyDescription("Descargador de YouTube y conversor MP3, M4A, WAV, OGG y Opus para Windows")]
[assembly: AssemblyCompany("Descarga Local")]
[assembly: AssemblyProduct("Descarga Local")]
[assembly: AssemblyVersion("1.4.0.0")]
[assembly: AssemblyFileVersion("1.4.0.0")]

namespace DescargaLocal
{
    sealed class App
    {
        [STAThread]
        static void Main()
        {
            try
            {
                AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
                AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
                var location = AppDomain.CurrentDomain.BaseDirectory;
                string identity;
                using (var hash = SHA256.Create())
                    identity = Convert.ToBase64String(hash.ComputeHash(Encoding.Unicode.GetBytes(location.ToUpperInvariant())));
                bool firstInstance;
                using (var instance = new Mutex(true, "DescargaLocal-" + identity.Replace('/', '_'), out firstInstance))
                {
                    if (!firstInstance)
                    {
                        MessageBox.Show("Descarga Local ya está abierta desde esta carpeta.", "Descarga Local");
                        return;
                    }
                    var app = new Application();
                    var panel = new Panel(location);
                    panel.Window.ContentRendered += (sender, e) =>
                    {
                        var registration = new Thread(RegisterSearchShortcut) { IsBackground = true };
                        registration.SetApartmentState(ApartmentState.STA);
                        registration.Start();
                    };
                    app.Run(panel.Window);
                }
            }
            catch (Exception error)
            {
                MessageBox.Show("No se pudo abrir Descarga Local.\n\n" + error.Message, "Descarga Local", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        static void RegisterSearchShortcut()
        {
            object shell = null;
            object shortcut = null;
            try
            {
                var executable = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
                var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                if (string.IsNullOrWhiteSpace(executable) || string.IsNullOrWhiteSpace(programs)) return;

                Directory.CreateDirectory(programs);
                var shortcutPath = Path.Combine(programs, "Y2Mate - Descarga Local - YouTube - MP3.lnk");
                var legacyShortcutPath = Path.Combine(programs, "Descarga Local - Y2Mate - YouTube - MP3.lnk");
                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;

                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                    new object[] { shortcutPath });
                var shortcutType = shortcut.GetType();
                var workingDirectory = Path.GetDirectoryName(executable);
                var description = "Descarga vídeos de YouTube y convierte audio a MP3, M4A, WAV, OGG y Opus. También se busca como Y2Mate.";
                var currentShortcut = File.Exists(shortcutPath) &&
                    string.Equals(ShortcutProperty(shortcutType, shortcut, "TargetPath"), executable, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(ShortcutProperty(shortcutType, shortcut, "WorkingDirectory"), workingDirectory, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(ShortcutProperty(shortcutType, shortcut, "Description"), description, StringComparison.Ordinal);
                RemoveLegacySearchShortcut(shellType, shell, legacyShortcutPath, executable);
                if (currentShortcut) return;

                shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { executable });
                shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut,
                    new object[] { workingDirectory });
                shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut,
                    new object[] { description });
                shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut,
                    new object[] { executable + ",0" });
                shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            catch (Exception error)
            {
                Debug.WriteLine("No se pudo actualizar el acceso de búsqueda de Descarga Local: " + error.Message);
            }
            finally
            {
                ReleaseComObject(shortcut);
                ReleaseComObject(shell);
            }
        }

        static string ShortcutProperty(Type shortcutType, object shortcut, string property)
        {
            return shortcutType.InvokeMember(property, BindingFlags.GetProperty, null, shortcut, null) as string;
        }

        static void RemoveLegacySearchShortcut(Type shellType, object shell, string path, string executable)
        {
            object legacy = null;
            try
            {
                if (!File.Exists(path)) return;
                legacy = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                    new object[] { path });
                if (string.Equals(ShortcutProperty(legacy.GetType(), legacy, "TargetPath"), executable,
                    StringComparison.OrdinalIgnoreCase)) File.Delete(path);
            }
            catch (Exception error)
            {
                Debug.WriteLine("No se pudo actualizar el nombre del acceso de búsqueda: " + error.Message);
            }
            finally { ReleaseComObject(legacy); }
        }

        static void ReleaseComObject(object value)
        {
            try
            {
                if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
            }
            catch { }
        }

    }

    sealed class Panel
    {
        readonly string baseFolder, data, defaultFolder;
        readonly Toolchain tools;
        readonly SettingsStore store;
        readonly Settings settings;
        readonly TextBox link, playlistRange;
        readonly TextBlock title, subtitle, destinationName, percent;
        readonly Button download, open, settingsButton, inspect, update, folderButton, resetFolder, diagnostics;
        readonly StackPanel form, activity, summary, downloadCard;
        readonly Border options;
        readonly ProgressBar meter;
        readonly CheckBox playlist, metadata, automatic, keyFinder;
        readonly RadioButton original, mp4;
        readonly ComboBox formatPicker, videoQuality, videoCodec, playlistScope;
        readonly CheckBox playlistNumber, playlistFolder;
        readonly DispatcherTimer previewDelay;
        Preview currentPreview;
        CancellationTokenSource active, previewRequest;
        bool previewPending, previewHasTitle;
        int linkCount;
        long lastDownloadClick, lastFolderOpen;
        string diagnosticsText, resultDirectory;
        bool closing, changingFolder, singleLinkClick, flIconLoaded;
        public Window Window { get; private set; }

        T Control<T>(string name) where T : FrameworkElement { return (T)Window.FindName(name); }

        public Panel(string location)
        {
            baseFolder = location;
            var previousData = Path.Combine(location, "datos");
            var extraData = Path.Combine(location, "Extras", "datos");
            data = !Directory.Exists(extraData) && Directory.Exists(previousData) ? previousData : extraData;
            defaultFolder = Glass.DownloadsFolder();
            tools = new Toolchain(data);
            store = new SettingsStore(data);
            string settingsNotice;
            settings = store.Load(out settingsNotice);
            using (var xaml = typeof(Panel).Assembly.GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(xaml);
            using (var icon = typeof(Panel).Assembly.GetManifestResourceStream("DescargaLocal.ico"))
                if (icon != null) Window.Icon = BitmapFrameFromIcon(icon);

            link = Control<TextBox>("Link");
            title = Control<TextBlock>("StateTitle"); subtitle = Control<TextBlock>("StateText"); destinationName = Control<TextBlock>("DestinationName");
            percent = Control<TextBlock>("Percent");
            download = Control<Button>("DownloadButton"); open = Control<Button>("OpenButton"); resetFolder = Control<Button>("ResetFolderButton");
            settingsButton = Control<Button>("SettingsButton"); inspect = Control<Button>("InspectButton");
            update = Control<Button>("UpdateButton"); folderButton = Control<Button>("FolderButton");
            form = Control<StackPanel>("Form"); activity = Control<StackPanel>("Activity"); summary = Control<StackPanel>("Summary");
            options = Control<Border>("OptionsPanel"); downloadCard = Control<StackPanel>("DownloadCard"); meter = Control<ProgressBar>("Meter");
            diagnostics = Control<Button>("Diagnostics");
            playlist = Control<CheckBox>("Playlist"); metadata = Control<CheckBox>("Metadata"); automatic = Control<CheckBox>("AutoUpdate");
            original = Control<RadioButton>("Original"); mp4 = Control<RadioButton>("Mp4"); formatPicker = Control<ComboBox>("FormatPicker");
            keyFinder = Control<CheckBox>("KeyFinderOption");
            videoQuality = Control<ComboBox>("VideoQuality"); videoCodec = Control<ComboBox>("VideoCodec");
            playlistScope = Control<ComboBox>("PlaylistScope"); playlistRange = Control<TextBox>("PlaylistRange");
            playlistNumber = Control<CheckBox>("PlaylistNumber"); playlistFolder = Control<CheckBox>("PlaylistFolder");
            previewDelay = new DispatcherTimer(DispatcherPriority.Background, Window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(380) };
            previewDelay.Tick += async (sender, e) => { previewDelay.Stop(); await ReadPreview(); };

            videoQuality.SelectedIndex = ClampIndex(videoQuality, settings.Resolution);
            videoCodec.SelectedIndex = settings.Compatible ? 1 : 0;
            metadata.IsChecked = settings.Metadata;
            keyFinder.IsChecked = settings.KeyFinder;
            automatic.IsChecked = settings.Automatic;
            playlistNumber.IsChecked = settings.NumberPlaylist;
            playlistFolder.IsChecked = settings.PlaylistFolderExplicit && settings.PlaylistFolder;
            foreach (var choice in new[] { original, mp4 })
                choice.Checked += (sender, e) =>
                {
                    if (formatPicker.SelectedIndex >= 0) formatPicker.SelectedIndex = -1;
                    else DisplayFormat();
                };
            formatPicker.SelectionChanged += (sender, e) =>
            {
                if (formatPicker.SelectedIndex >= 0) { original.IsChecked = false; mp4.IsChecked = false; }
                DisplayFormat();
            };
            videoQuality.SelectionChanged += (sender, e) => { UpdateBitratePreview(); SaveFromControls(); };
            videoCodec.SelectionChanged += (sender, e) => { DisplayVideoCodec(); UpdateBitratePreview(); SaveFromControls(); };
            foreach (var choice in new[] { metadata, automatic, playlistNumber, keyFinder }) choice.Click += (sender, e) => SaveFromControls();
            playlistFolder.Click += (sender, e) => { settings.PlaylistFolderExplicit = true; SaveFromControls(); };
            playlistScope.SelectionChanged += (sender, e) => Control<Border>("RangeField").Visibility =
                playlistScope.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            playlistRange.TextChanged += (sender, e) =>
            {
                Control<TextBlock>("RangePlaceholder").Visibility =
                    playlistRange.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (active == null && title.Text == "Revisa las posiciones") ClearActivity();
            };
            playlist.Click += (sender, e) => { DisplayPlaylistOptions(); SchedulePreview(); };
            link.TextChanged += (sender, e) =>
            {
                Control<TextBlock>("Placeholder").Visibility = link.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                string[] links;
                try { links = Download.Parse(link.Text); }
                catch (ArgumentException) { links = new string[0]; }
                linkCount = links.Length;
                currentPreview = null;
                UpdateBitratePreview();
                var ready = linkCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                Control<StackPanel>("MediaChoices").Visibility = ready;
                Control<Grid>("DestinationRow").Visibility = ready;
                original.IsEnabled = formatPicker.IsEnabled = mp4.IsEnabled = true;
                formatPicker.SelectedIndex = 0;
                var direct = links.Any(Download.IsPlaylist);
                playlist.IsChecked = direct;
                playlist.Visibility = !direct && links.Any(Download.HasPlaylist) ? Visibility.Visible : Visibility.Collapsed;
                playlistScope.SelectedIndex = 0;
                playlistRange.Clear();
                DisplayPlaylistOptions();
                if (active == null) ClearActivity();
                SchedulePreview();
            };
            Window.Focusable = true;
            Window.PreviewMouseDown += (sender, e) =>
            {
                if (link.IsMouseOver || !link.IsKeyboardFocusWithin) return;
                link.Select(link.CaretIndex, 0);
                FocusManager.SetFocusedElement(Window, null);
                Keyboard.Focus(Window);
            };
            link.PreviewMouseLeftButtonDown += (sender, e) =>
                singleLinkClick = e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None;
            link.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler((sender, e) =>
            {
                if (singleLinkClick && link.SelectionLength == 0) link.SelectAll();
                singleLinkClick = false;
            }), true);
            DataObject.AddPastingHandler(link, (sender, e) =>
            {
                if (!e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText)) return;
                var input = e.SourceDataObject.GetData(DataFormats.UnicodeText) as string;
                if (input == null || !Regex.IsMatch(input, @"[\r\n]")) return;
                e.CancelCommand();
                link.SelectedText = OneLine(input);
            });
            Control<Button>("PasteButton").Click += (sender, e) => Paste();
            download.Click += async (sender, e) =>
            {
                var now = Stopwatch.GetTimestamp();
                if (active != null)
                {
                    if (now - lastDownloadClick >= Stopwatch.Frequency / 2) Cancel();
                    return;
                }
                lastDownloadClick = now;
                await Run(false, false);
            };
            inspect.Click += async (sender, e) => await Run(true, false);
            update.Click += async (sender, e) => await Run(false, true);
            open.Click += (sender, e) => ChooseFolder();
            Control<Button>("OpenResult").Click += (sender, e) => OpenFolder(resultDirectory);
            diagnostics.Click += (sender, e) =>
            {
                if (CopyText(diagnosticsText)) diagnostics.Content = "Diagnóstico copiado";
            };
            folderButton.Click += (sender, e) => ChooseFolder();
            resetFolder.Click += (sender, e) => SetFolder(null);
            settingsButton.Click += (sender, e) => ShowOptions(options.Visibility != Visibility.Visible);
            Window.SourceInitialized += (sender, e) =>
            {
                Window.MaxWidth = SystemParameters.WorkArea.Width;
                Glass.Apply(Window);
            };
            Window.Closing += OnClosing;
            Window.Loaded += (sender, e) =>
            {
                link.Focus();
                Window.Top -= 48;
                Glass.KeepOnScreen(Window);
                Window.SizeChanged += (changed, size) => Window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Loaded, new Action(() => Glass.KeepOnScreen(Window)));
            };
            Window.PreviewKeyDown += (sender, e) =>
            {
                if (e.Key == Key.Escape && active != null) { Cancel(); e.Handled = true; }
            };
            DisplayFormat();
            DisplayVideoCodec();
            DisplayFolder();
            if (settingsNotice != null) SetState(settingsNotice);
        }

        void DisplayPlaylistOptions()
        {
            Control<Border>("PlaylistOptions").Visibility =
                active == null && playlist.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            if (active == null) DisplayFormat();
        }

        void SchedulePreview()
        {
            CancelPreview();
            ResetThumbnail();
            previewHasTitle = false;
            original.IsEnabled = formatPicker.IsEnabled = mp4.IsEnabled = true;
            SetAudioFormatAvailability(null);
            UpdateFlCompatibility(SelectedFormat());
            if (active != null) return;
            if (linkCount == 0)
            {
                if (link.Text.Trim().Length > 0) previewDelay.Start();
                return;
            }
            DisplayPreview(playlist.IsChecked == true ? "Buscando el título de la lista…" : "Buscando el título…", null);
            previewDelay.Start();
        }

        void CancelPreview()
        {
            SetPreviewLoading(false);
            previewDelay.Stop();
            var old = previewRequest;
            previewRequest = null;
            if (old != null) old.Cancel();
            if (previewPending && !previewHasTitle) DisplayPreview("Enlace de YouTube", null);
            previewPending = false;
        }

        void DisplayPreview(string text, string context)
        {
            var heading = Control<TextBlock>("PreviewTitle");
            var detail = Control<TextBlock>("PreviewContext");
            heading.Text = text;
            heading.ToolTip = text;
            detail.Text = context;
            detail.Visibility = string.IsNullOrEmpty(context) ? Visibility.Collapsed : Visibility.Visible;

        }

        async Task ReadPreview()
        {
            if (active != null) return;
            string[] urls;
            try { urls = Download.Parse(link.Text); }
            catch (ArgumentException) { SetState("URL no encontrada"); return; }
            if (urls.Length > 1)
            {
                DisplayPreview(urls.Length + " enlaces", playlist.IsChecked == true ? "La selección se aplica a cada lista." : null);
                return;
            }
            bool isPlaylist = playlist.IsChecked == true;
            var request = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            previewRequest = request;
            previewPending = true;
            try
            {
                var result = await Task.Run(() => Preview.Read(urls[0], isPlaylist, tools, request.Token, early =>
                    Window.Dispatcher.BeginInvoke(new Action(() => { if (previewRequest == request) DisplayMedia(early, false); }))), request.Token);
                if (previewRequest == request) DisplayMedia(result, true);
            }
            catch (Exception error)
            {
                if (!(error is OperationCanceledException || error is IOException || error is System.Net.WebException ||
                      error is Win32Exception || error is InvalidOperationException || error is ArgumentException || error is UnauthorizedAccessException)) throw;
                if (previewRequest == request) DisplayMedia(null, true);
            }
            finally
            {
                if (previewRequest == request) { previewRequest = null; previewPending = false; }
                request.Dispose();
            }
        }

        void DisplayMedia(Preview result, bool finished)
        {
            SetPreviewLoading(!finished && result != null && linkCount == 1 && playlist.IsChecked != true);
            if (result != null) currentPreview = result;
            if (result != null)
            {
                previewHasTitle = true;
                DisplayPreview(result.Title, result.Context);
                if (result.Thumbnail != null) DisplayThumbnail(result.Thumbnail);
                original.IsEnabled = formatPicker.IsEnabled = result.AudioAvailable != false;
                mp4.IsEnabled = result.VideoAvailable != false;
                if (!original.IsEnabled && mp4.IsEnabled) mp4.IsChecked = true;
                else if (!mp4.IsEnabled && mp4.IsChecked == true && original.IsEnabled) formatPicker.SelectedIndex = 0;
            }
            SetAudioFormatAvailability(currentPreview == null ? (bool?)null : currentPreview.AudioAvailable);
            DisplayFormat();
            if (!finished) return;
            if (!previewHasTitle) DisplayPreview("Enlace de YouTube", null);
        }

        CancellationTokenSource thumbnailRequest;
        Uri thumbnailAddress;

        void SetPreviewLoading(bool loading)
        {
            var indicator = Control<StackPanel>("PreviewLoading");
            var visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            if (indicator.Visibility == visibility) return;
            indicator.Visibility = visibility;
            var dots = (System.Windows.Media.Animation.Storyboard)indicator.Resources["PreviewDots"];
            if (loading) dots.Begin(Window, true);
            else dots.Remove(Window);
        }

        void ResetThumbnail()
        {
            var previous = thumbnailRequest;
            thumbnailRequest = null;
            if (previous != null) previous.Cancel();
            thumbnailAddress = null;
            var frame = Control<Border>("ThumbnailFrame");
            ((ImageBrush)frame.Background).ImageSource = null;
            frame.Visibility = Visibility.Collapsed;
        }

        async void DisplayThumbnail(Uri address)
        {
            var frame = Control<Border>("ThumbnailFrame");
            if (thumbnailAddress == address || frame.Visibility == Visibility.Visible || thumbnailRequest != null) return;
            var request = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            thumbnailRequest = request;
            thumbnailAddress = address;
            try
            {
                var thumbnail = await Task.Run(() =>
                {
                    using (var stream = new MemoryStream(Toolchain.ReadThumbnail(address, request.Token)))
                    {
                        var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                        bitmap.BeginInit();
                        bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                        bitmap.DecodePixelWidth = 160;
                        bitmap.StreamSource = stream;
                        bitmap.EndInit();
                        bitmap.Freeze();
                        return bitmap;
                    }
                }, request.Token);
                if (thumbnailRequest != request) return;
                ((ImageBrush)frame.Background).ImageSource = thumbnail;
                frame.Visibility = Visibility.Visible;
            }
            catch (Exception error)
            {
                if (!(error is OperationCanceledException || error is IOException || error is System.Net.WebException ||
                      error is NotSupportedException || error is ArgumentException || error is FormatException ||
                      error is InvalidOperationException || error is System.Runtime.InteropServices.COMException)) throw;
            }
            finally
            {
                if (thumbnailRequest == request) thumbnailRequest = null;
                request.Dispose();
            }
        }

        void ShowOptions(bool show)
        {
            downloadCard.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            options.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            settingsButton.Content = show ? "Volver" : "Ajustes";
        }

        string Destination()
        {
            if (!string.IsNullOrWhiteSpace(settings.Folder))
            {
                try { return Path.GetFullPath(Path.Combine(baseFolder, settings.Folder)); }
                catch (Exception error)
                {
                    if (!(error is ArgumentException || error is NotSupportedException || error is PathTooLongException)) throw;
                }
            }
            return defaultFolder;
        }

        void SaveFromControls()
        {
            settings.Resolution = videoQuality.SelectedIndex;
            settings.Compatible = videoCodec.SelectedIndex == 1;
            settings.Metadata = metadata.IsChecked == true;
            settings.KeyFinder = keyFinder.IsChecked == true;
            settings.Automatic = automatic.IsChecked == true;
            settings.NumberPlaylist = playlistNumber.IsChecked == true;
            settings.PlaylistFolder = playlistFolder.IsChecked == true;
            try { store.Save(settings); }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException)) throw;
                ShowOptions(false);
                SetState("Ajustes de esta sesión", "Para conservarlos, mueve la aplicación a una carpeta donde puedas escribir.");
            }
        }

        static int ClampIndex(ComboBox box, int index) { return Math.Max(0, Math.Min(index, box.Items.Count - 1)); }
        static string OneLine(string value) { return Regex.Replace(value.Trim(), @"\s+", " "); }

        static ImageSource BitmapFrameFromIcon(Stream icon)
        {
            return System.Windows.Media.Imaging.BitmapFrame.Create(icon,
                System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern uint ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, uint count);

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr icon);

        void LoadFlIcon()
        {
            try
            {
                var location = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Image-Line");
                if (!Directory.Exists(location)) return;
                var exe = Directory.EnumerateDirectories(location, "FL Studio*").OrderByDescending(name => name)
                    .Select(name => Path.Combine(name, "FL64.exe")).FirstOrDefault(File.Exists);
                if (exe == null) return;
                var icons = new IntPtr[1];
                ExtractIconEx(exe, 0, icons, null, 1);
                if (icons[0] == IntPtr.Zero) return;
                try
                {
                    var source = Imaging.CreateBitmapSourceFromHIcon(icons[0], Int32Rect.Empty,
                        System.Windows.Media.Imaging.BitmapSizeOptions.FromWidthAndHeight(16, 16));
                    source.Freeze();
                    Control<Image>("FlFormatIcon").Source = source;
                }
                finally { DestroyIcon(icons[0]); }
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
                      error is Win32Exception || error is ExternalException)) throw;
            }
        }

        void Paste()
        {
            try
            {
                if (Clipboard.ContainsText()) { link.Text = OneLine(Clipboard.GetText()); link.CaretIndex = link.Text.Length; link.Focus(); }
                else
                {
                    ClearActivity();
                    SetState("El portapapeles está vacío", "Copia un enlace de YouTube y vuelve a pegarlo.");
                }
            }
            catch (ExternalException) { SetState("No se pudo leer el portapapeles", "Prueba a pegar con Ctrl+V."); }
        }

        Output SelectedFormat()
        {
            if (formatPicker.SelectedIndex == 0) return Output.Mp3;
            if (formatPicker.SelectedIndex == 1) return Output.M4a;
            if (formatPicker.SelectedIndex == 2) return Output.Wav;
            if (formatPicker.SelectedIndex == 3) return Output.Ogg;
            if (formatPicker.SelectedIndex == 4) return Output.Opus;
            return mp4.IsChecked == true ? Output.Mp4 : Output.Original;
        }

        void DisplayFormat()
        {
            var selected = SelectedFormat();
            SetAudioFormatAvailability(currentPreview == null ? (bool?)null : currentPreview.AudioAvailable);
            keyFinder.IsEnabled = selected != Output.Mp4;
            keyFinder.Visibility = keyFinder.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            UpdateFlCompatibility(selected);
            var chosen = formatPicker.SelectedItem as ComboBoxItem;
            formatPicker.ToolTip = chosen == null ? "Elige MP3, M4A, WAV, OGG u Opus." : chosen.ToolTip;
            if (active == null) download.Content = playlist.IsChecked == true ? "Descargar lista" :
                selected == Output.Mp4 ? "Descargar vídeo" : "Descargar audio";
            UpdateBitratePreview();
        }

        void SetAudioFormatAvailability(bool? available)
        {
            bool enabled = available != false;
            foreach (var item in formatPicker.Items.OfType<ComboBoxItem>()) item.IsEnabled = enabled;
        }

        void UpdateFlCompatibility(Output selected)
        {
            bool knownAudio = linkCount == 1 && playlist.IsChecked != true && currentPreview != null &&
                currentPreview.AudioAvailable == true;
            bool compatible = knownAudio && selected != Output.Mp4;
            if (compatible && !flIconLoaded)
            {
                flIconLoaded = true;
                LoadFlIcon();
            }
            Control<Border>("FlFormatBadge").Visibility = compatible && Control<Image>("FlFormatIcon").Source != null ? Visibility.Visible : Visibility.Collapsed;
        }

        void UpdateBitratePreview()
        {
            var display = Control<Border>("AudioFacts");
            if (currentPreview == null || linkCount != 1 || playlist.IsChecked == true ||
                Control<StackPanel>("PreviewLoading").Visibility == Visibility.Visible)
            {
                display.Visibility = Visibility.Collapsed;
                return;
            }

            var selected = SelectedFormat();
            double? videoBytes, videoHeight;
            var source = currentPreview.AudioFor(selected, ClampIndex(videoQuality, videoQuality.SelectedIndex),
                videoCodec.SelectedIndex == 1, out videoBytes, out videoHeight);
            var quality = AudioQuality(source);
            var sourceCell = Control<TextBlock>("SourceQuality");
            sourceCell.Text = quality ?? (source == null ? "Sin confirmar" : "Sin clasificar");
            sourceCell.Foreground = quality == null ? (Brush)Window.FindResource("Muted") : QualityBrush(quality);

            var sourceRate = Control<TextBlock>("SourceRate");
            sourceRate.Text = source == null ? "" : (AudioCodecName(source.Codec) ?? source.Codec) +
                (source.Bitrate.HasValue ? " · " + FormatKbps(source.Bitrate.Value) : "");
            var estimate = EstimateOutput(selected);
            var formatCell = Control<TextBlock>("OutputFormat");
            formatCell.Text = estimate.Name;
            formatCell.ToolTip = estimate.Description;

            var rate = Control<TextBlock>("OutputRate");
            rate.Text = selected == Output.Mp4 && videoHeight.HasValue
                ? videoHeight.Value.ToString("0") + "p" + (estimate.Rate.HasValue ? " · " + RateText(estimate.Rate, estimate.UpperRate) + " audio" : "")
                : RateText(estimate.Rate, estimate.UpperRate);
            rate.Visibility = estimate.Rate.HasValue || videoHeight.HasValue ? Visibility.Visible : Visibility.Collapsed;
            rate.ToolTip = estimate.Description;

            var duration = currentPreview.Duration;
            var size = Control<TextBlock>("OutputSize");
            var bytes = estimate.Bytes ?? (selected == Output.Mp4 ? null : (duration ?? 60) * estimate.Rate * 125);
            var upperBytes = (duration ?? 60) * estimate.UpperRate * 125;
            var unit = duration.HasValue || estimate.Bytes.HasValue ? "" : " / min";
            size.Text = bytes > 0 ? EstimatedSize(bytes.Value, upperBytes) + unit : "Sin estimación";
            size.ToolTip = duration.HasValue || estimate.Bytes.HasValue
                ? "El resumen muestra el tamaño real después de guardar."
                : "Con la duración desconocida, se indica el tamaño por minuto cuando hay una tasa de salida estimable.";
            Control<TextBlock>("PreviewNotice").Visibility = currentPreview.FormatsMayBeMissing
                ? Visibility.Visible : Visibility.Collapsed;
            display.Visibility = Visibility.Visible;
        }

        static string EstimatedSize(double bytes, double? upperBytes)
        {
            var units = new[] { "B", "KB", "MB", "GB", "TB" };
            int unit = 0;
            double scale = 1;
            var max = Math.Max(bytes, upperBytes ?? bytes);
            while (max / scale >= 999.5 && unit < units.Length - 1)
            {
                scale *= 1000;
                unit++;
            }
            var lower = Math.Round(bytes / scale, MidpointRounding.AwayFromZero);
            var upper = Math.Round(max / scale, MidpointRounding.AwayFromZero);
            if (lower == upper) return "≈ " + lower.ToString("0") + " " + units[unit];
            return "De " + lower.ToString("0") + " a " + upper.ToString("0") + " " + units[unit];
        }

        sealed class OutputEstimate
        {
            public string Name, Description;
            public double? Rate, UpperRate, Bytes;
        }

        OutputEstimate EstimateOutput(Output format)
        {
            double? videoBytes, videoHeight;
            var source = currentPreview.AudioFor(format, ClampIndex(videoQuality, videoQuality.SelectedIndex),
                videoCodec.SelectedIndex == 1, out videoBytes, out videoHeight);
            var duration = currentPreview.Duration;
            var estimate = new OutputEstimate { Name = format.ToString().ToUpperInvariant() };
            var sourceRate = source == null ? null : source.Bitrate ?? source.Bytes / duration / 125;
            var sourceBytes = source == null ? null : source.Bytes;
            switch (format)
            {
                case Output.Original:
                    if (source == null)
                    {
                        estimate.Name = "M4A o WAV";
                        estimate.Rate = 128;
                        estimate.UpperRate = 1536;
                        estimate.Description = "Rango orientativo para M4A habitual o WAV estéreo. La salida depende de la pista que ofrezca YouTube.";
                    }
                    else if (source.Extension == "m4a")
                    {
                        estimate.Name = "M4A";
                        estimate.Description = sourceRate.HasValue ? "Conserva la pista M4A que ofrece YouTube." :
                            "Conserva la pista M4A que ofrece YouTube. Al faltar su tasa, se usan 128 kbps como referencia.";
                        estimate.Rate = sourceRate ?? 128;
                        estimate.Bytes = sourceBytes;
                    }
                    else
                    {
                        estimate.Name = "WAV";
                        var channels = source.Channels ?? 2;
                        SetPcmRate(estimate, source.SampleRate, channels);
                        estimate.Description = "WAV PCM de 16 bits. Conserva los canales de la pista seleccionada. Si faltan metadatos, la cifra supone estéreo a 44,1–48 kHz.";
                    }
                    break;
                case Output.Mp3:
                    var nativeMp3 = source != null && source.Codec == "mp3";
                    estimate.Rate = nativeMp3 ? sourceRate : 220;
                    estimate.UpperRate = nativeMp3 ? null : (double?)260;
                    estimate.Bytes = nativeMp3 ? sourceBytes : null;
                    estimate.Description = nativeMp3 ? "Pista MP3 original de YouTube." : "Tasa orientativa del MP3 al guardar.";
                    break;
                case Output.M4a:
                    bool copy = source != null && IsAac(source.Codec);
                    estimate.Rate = copy ? sourceRate : Download.AacTargetKbps;
                    estimate.Bytes = copy ? sourceBytes : null;
                    estimate.Description = !copy ? "Convierte a AAC con un objetivo de " + FormatKbps(estimate.Rate.Value) + "." :
                        "Pista AAC original de YouTube.";
                    break;
                case Output.Wav:
                    if (source != null && source.Extension == "wav")
                    {
                        estimate.Rate = sourceRate;
                        estimate.Bytes = sourceBytes;
                        estimate.Description = "Pista WAV original de YouTube.";
                    }
                    else
                    {
                        SetPcmRate(estimate, source == null ? null : source.SampleRate, 2);
                        estimate.Description = "WAV PCM estéreo de 16 bits.";
                    }
                    break;
                case Output.Ogg:
                    bool native = source != null && source.Codec == "vorbis";
                    bool mono = source != null && source.Channels == 1;
                    estimate.Rate = native ? sourceRate : mono ? 150 : 300;
                    estimate.UpperRate = native ? null : mono ? (double?)250 : 500;
                    estimate.Bytes = native ? sourceBytes : null;
                    estimate.Description = "OGG con audio Vorbis. La tasa depende del contenido y los canales.";
                    break;
                case Output.Opus:
                    bool nativeOpus = source != null && source.Codec == "opus";
                    estimate.Rate = nativeOpus ? sourceRate : Download.OpusTargetKbps;
                    estimate.Bytes = nativeOpus ? sourceBytes : null;
                    estimate.Description = nativeOpus
                        ? "Conserva la mejor pista Opus disponible en YouTube sin volver a codificar."
                        : "Convierte la pista seleccionada a Opus con un objetivo de " + FormatKbps(estimate.Rate.Value) + ".";
                    break;
                case Output.Mp4:
                    estimate.Bytes = videoBytes;
                    estimate.Rate = sourceRate;
                    estimate.Description = "La tasa indicada corresponde al audio. El tamaño estimado incluye vídeo y audio.";
                    break;
            }
            return estimate;
        }

        static void SetPcmRate(OutputEstimate estimate, int? sampleRate, int channels, int bits = 16)
        {
            estimate.Rate = (sampleRate ?? 44100) * channels * bits / 1000.0;
            estimate.UpperRate = sampleRate.HasValue ? null : (double?)(48000 * channels * bits / 1000.0);
        }

        static string RateText(double? rate, double? upperRate)
        {
            if (!rate.HasValue) return "Sin dato";
            return upperRate.HasValue
                ? Math.Round(rate.Value).ToString("N0", CultureInfo.CurrentCulture) + "–" + FormatKbps(upperRate.Value)
                : "≈ " + FormatKbps(rate.Value);
        }

        static string FormatKbps(double value)
        {
            return Math.Round(value).ToString("N0", CultureInfo.CurrentCulture) + " kbps";
        }

        static bool IsAac(string codec)
        {
            return codec == "aac" || codec.StartsWith("mp4a.40", StringComparison.Ordinal);
        }

        static string AudioCodecName(string codec)
        {
            if (codec == "opus") return "Opus";
            if (codec == "mp4a.40.5" || codec == "mp4a.40.29") return "AAC-HE";
            if (codec == "mp4a.40.2") return "AAC-LC";
            if (IsAac(codec)) return "AAC";
            if (codec == "vorbis") return "Vorbis";
            if (codec == "mp3" || codec == "mp4a.69" || codec == "mp4a.6b") return "MP3";
            return null;
        }

        static string AudioQuality(AudioTrack track)
        {
            if (track == null) return null;
            if (track.QualityHint == "low") return "Baja";
            if (track.QualityHint == "medium") return "Estándar";
            if (track.QualityHint == "high") return "Alta";
            if (!track.Bitrate.HasValue) return null;

            // Without a YouTube label, these codec-specific bands are only an estimate.
            var name = AudioCodecName(track.Codec);
            var bitrate = track.Bitrate.Value;
            bool mono = track.Channels == 1;
            if (track.Channels > 2) return null;
            if (name == "Opus") return QualityBand(bitrate, mono ? 48 : 64, mono ? 96 : 160);
            if (name == "AAC-HE") return QualityBand(bitrate, mono ? 32 : 48, mono ? 64 : 96);
            if (name == "AAC" || name == "AAC-LC" || name == "Vorbis")
                return QualityBand(bitrate, mono ? 64 : 96, mono ? 128 : 192);
            if (name == "MP3") return QualityBand(bitrate, mono ? 64 : 128, mono ? 128 : 192);
            return null;
        }

        static string QualityBand(double bitrate, int standard, int high)
        {
            return bitrate < standard ? "Baja" : bitrate < high ? "Estándar" : "Alta";
        }

        Brush QualityBrush(string quality)
        {
            var key = quality == "Baja" ? "RatePoor" : quality == "Estándar" ? "RateMedium" : "RateGood";
            return (Brush)Window.FindResource(key);
        }

        void DisplayVideoCodec()
        {
            var chosen = videoCodec.SelectedItem as ComboBoxItem;
            videoCodec.ToolTip = chosen == null ? null : chosen.ToolTip;
        }

        void DisplayFolder()
        {
            var path = Destination();
            bool isDefault = string.Equals(path, defaultFolder, StringComparison.OrdinalIgnoreCase);
            var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
            destinationName.Text = isDefault ? "Guardar en Descargas" :
                "Guardar en " + (string.IsNullOrEmpty(name) ? path : name);
            open.ToolTip = "Cambiar carpeta · " + path;
            AutomationProperties.SetName(open, "Cambiar carpeta: " + path);
            var settingsFolder = Control<TextBlock>("SettingsFolder");
            settingsFolder.Text = "Destino: " + DisplayPath(path);
            settingsFolder.ToolTip = path;
            resetFolder.Visibility = isDefault ? Visibility.Collapsed : Visibility.Visible;
        }

        void SetFolder(string path)
        {
            settings.Folder = path;
            DisplayFolder();
            SaveFromControls();
        }

        void ChooseFolder()
        {
            if (changingFolder) return;
            changingFolder = true;
            try
            {
                var path = FolderPicker.Choose(new WindowInteropHelper(Window).Handle, Destination());
                if (path == null) return;
                if (string.Equals(defaultFolder, path, StringComparison.OrdinalIgnoreCase)) SetFolder(null);
                else if (string.Equals(baseFolder.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) SetFolder(".");
                else SetFolder(path.StartsWith(baseFolder, StringComparison.OrdinalIgnoreCase) ? path.Substring(baseFolder.Length) : path);
            }
            catch (COMException error)
            {
                SetState("No se pudo elegir la carpeta", error.Message);
            }
            finally { changingFolder = false; }
        }

        void OpenFolder(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            var now = Stopwatch.GetTimestamp();
            if (lastFolderOpen != 0 && now - lastFolderOpen < Stopwatch.Frequency / 2) return;
            lastFolderOpen = now;
            try
            {
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is Win32Exception)) throw;
                SetState("No se pudo abrir la carpeta", "Elige otra desde Ajustes. " + error.Message);
            }
        }

        async Task Run(bool listFormats, bool updateOnly)
        {
            if (active != null) return;
            ShowOptions(false);
            ClearActivity();
            var command = new Download {
                Format = SelectedFormat(), Resolution = ClampIndex(videoQuality, videoQuality.SelectedIndex), Compatible = videoCodec.SelectedIndex == 1,
                Folder = Destination(), Playlist = playlist.IsChecked == true, Metadata = metadata.IsChecked == true, Inspect = listFormats,
                NumberPlaylist = playlistNumber.IsChecked == true, PlaylistFolder = playlistFolder.IsChecked == true,
                AnalyzeAudio = SelectedFormat() != Output.Mp4 && keyFinder.IsChecked == true
            };
            if (!updateOnly)
            {
                try
                {
                    command.Urls = Download.Parse(link.Text);
                }
                catch (ArgumentException)
                {
                    SetState(string.IsNullOrWhiteSpace(link.Text) ? "Pega un enlace de YouTube" : "URL no encontrada");
                    link.Focus();
                    return;
                }
                if (listFormats && command.Urls.Any(Download.IsPlaylist))
                {
                    SetState("Pega el enlace de un vídeo para consultar sus formatos.");
                    link.Focus();
                    return;
                }
            }
            int requestedItems = 0;
            if (!updateOnly && !listFormats && command.Playlist && playlistScope.SelectedIndex == 1)
            {
                try { command.PlaylistItems = PlaylistSelection.Parse(playlistRange.Text, out requestedItems); }
                catch (ArgumentException error)
                {
                    SetState("Revisa las posiciones", error.Message);
                    playlistRange.Focus();
                    return;
                }
            }

            bool resumePreview = previewPending || previewDelay.IsEnabled;
            CancelPreview();
            var operation = new CancellationTokenSource();
            active = operation;
            var elapsed = Stopwatch.StartNew();
            var report = new DownloadReport();
            double? measuredAudioBitrate = null;
            SetBusy(true);
            SetState(updateOnly ? "Actualizando yt-dlp…" : listFormats ? "Consultando formatos…" :
                command.Playlist ? "Preparando la lista…" : "Preparando la descarga…");

            var refresh = new DispatcherTimer(DispatcherPriority.Background, Window.Dispatcher)
                { Interval = TimeSpan.FromMilliseconds(100) };
            refresh.Tick += (sender, e) =>
            {
                if (operation.IsCancellationRequested) return;
                string stage;
                TransferProgress progress;
                bool saving;
                report.TakeProgress(out stage, out progress, out saving);
                if (!updateOnly && !listFormats && !command.Playlist && command.Urls.Length == 1 &&
                    !previewHasTitle)
                {
                    var itemTitle = report.ItemTitle;
                    if (!string.IsNullOrEmpty(itemTitle)) { previewHasTitle = true; DisplayPreview(itemTitle, null); }
                }
                if (stage != null) SetDownloadStage(stage);
                else if (saving) SetDownloadStage("Guardando archivo…");
                else if (progress != null) ShowProgress(progress, command.Format == Output.Mp4, report.ItemTitle);
            };
            refresh.Start();

            try
            {
                int exit = await Task.Run(() =>
                {
                    Directory.CreateDirectory(data);
                    if (updateOnly) { tools.UpdateEngine(report.Stage, operation.Token); return 0; }
                    if (!listFormats) Directory.CreateDirectory(command.Folder);
                    tools.Prepare(command.NeedsFfmpeg, settings.Automatic, report.Stage, operation.Token);
                    report.Stage(listFormats ? "Consultando YouTube…" :
                        command.Playlist ? "Leyendo lista en YouTube…" : "Conectando con YouTube…");
                    return command.Execute(tools, report, operation.Token);
                }, operation.Token);
                if (!updateOnly && !listFormats && report.FirstFile != null)
                {
                    SetDownloadStage("Midiendo el bitrate de audio…");
                    measuredAudioBitrate = await Task.Run(() =>
                        tools.MeasureAudioBitrate(report.FirstFile, CancellationToken.None));
                }
                bool missingSelection = requestedItems > 0 && command.Urls.Length == 1 && report.ReportedEntries < requestedItems;
                if (exit != 0 || report.Error != null || missingSelection || (!updateOnly && !listFormats && report.FileCount == 0))
                {
                    SetState(report.FileCount > 0 ? "Descarga parcial" :
                        listFormats ? "No se pudieron leer los formatos" : "No se pudo descargar",
                        missingSelection && report.Error == null ?
                            "Se encontraron " + report.ReportedEntries + " de " + requestedItems + " posiciones. Revisa cuáles están disponibles en YouTube."
                            : Explain(report.Error, exit, command));
                    ShowDiagnostics(report.Diagnostics);
                }
                else if (updateOnly) SetState("yt-dlp está actualizado");
                else if (listFormats)
                {
                    if (CopyText(report.Diagnostics)) SetState("Formatos copiados", "Puedes pegarlos donde quieras consultarlos.");
                    else ShowDiagnostics(report.Diagnostics, "Copiar formatos");
                }
                else
                {
                    SetState(command.Playlist ? (command.PlaylistItems == null ? "Lista descargada" : "Selección descargada") :
                        "Descarga completada");
                }
            }
            catch (OperationCanceledException)
            {
                SetState("Descarga cancelada", report.FileCount > 0 ? "Los archivos terminados siguen en su carpeta." : null);
            }
            catch (Exception error)
            {
                var reason = error is UnauthorizedAccessException
                    ? "Elige una carpeta donde puedas escribir."
                    : error is System.Net.WebException
                        ? "Comprueba la conexión a Internet y vuelve a intentarlo."
                        : "Puedes copiar el diagnóstico para ver el motivo.";
                SetState("No se pudo completar la operación", reason);
                ShowDiagnostics(error.Message + Environment.NewLine + report.Diagnostics);
            }
            finally
            {
                refresh.Stop();
                active = null;
                operation.Dispose();
                SetBusy(false);
                if (report.FileCount > 0) ShowSummary(report, command, elapsed.Elapsed, measuredAudioBitrate);
                if (!closing && resumePreview && linkCount == 1) previewDelay.Start();
                if (closing) Window.Close();
            }
        }

        void ClearActivity()
        {
            activity.Visibility = Visibility.Collapsed;
            summary.Visibility = Visibility.Collapsed;
            diagnostics.Visibility = Visibility.Collapsed;
            diagnosticsText = null;
            resultDirectory = null;
            percent.Text = "";
        }

        void SetDownloadStage(string stage)
        {
            percent.Text = "";
            meter.IsIndeterminate = true;
            SetState(stage);
        }

        void ShowProgress(TransferProgress sample, bool video, string itemTitle)
        {
            bool known = sample.Total > 0 && sample.Received.HasValue;
            meter.IsIndeterminate = !known;
            if (known)
            {
                double value = Math.Min(sample.Estimated ? 99 : 100, 100 * sample.Received.Value / sample.Total.Value);
                meter.Value = value;
                percent.Text = Math.Floor(value).ToString("0", CultureInfo.CurrentCulture) + " %";
            }
            else percent.Text = "";

            var caption = sample.Index > 0 ? "Descargando elemento " + sample.Index.Value.ToString("0") +
                (sample.Count >= sample.Index ? " de " + sample.Count.Value.ToString("0") : "") : "Descargando";
            if (!string.IsNullOrWhiteSpace(itemTitle))
                caption += " · " + (itemTitle.Length > 62 ? itemTitle.Substring(0, 61) + "…" : itemTitle);
            string amount = sample.Received.HasValue ? TransferProgress.Size(sample.Received.Value) +
                (sample.Total > 0 ? " de " + (sample.Estimated ? "~" : "") + TransferProgress.Size(sample.Total.Value) : " recibidos") : "";
            if (video && amount.Length > 0) amount = "Pista actual: " + amount;
            string rate = sample.Speed > 0 ? TransferProgress.Size(sample.Speed.Value) + "/s" : "";
            bool enoughProgress = sample.Received >= 1000000 || (known && sample.Received >= sample.Total * 0.02);
            string eta = enoughProgress && sample.Eta > 0 && sample.Eta < 604800
                ? "≈ " + TransferProgress.Duration(TimeSpan.FromSeconds(sample.Eta.Value)) + " restantes" : "";
            SetState(caption, string.Join(" · ", new[] { amount, rate, eta }.Where(value => value.Length > 0)));
        }

        void ShowSummary(DownloadReport report, Download command, TimeSpan duration, double? measuredAudioBitrate)
        {
            resultDirectory = report.Folder ?? command.Folder;
            bool many = report.FileCount > 1 || command.Playlist;
            var name = Control<TextBlock>("ResultName");
            name.Text = many ? "" : Path.GetFileName(report.FirstFile);
            name.Visibility = many ? Visibility.Collapsed : Visibility.Visible;
            name.ToolTip = name.Text;
            Control<Button>("OpenResult").ToolTip = resultDirectory;
            Control<TextBlock>("ResultSize").Text = report.MeasuredFiles == 0 ? "Sin dato" :
                (report.MeasuredFiles < report.FileCount ? "Al menos " : "") + TransferProgress.Size(report.Bytes);
            Control<TextBlock>("ResultTime").Text = TransferProgress.Duration(duration);
            Control<TextBlock>("ResultKind").Text = many ? "Archivos" : "Formato";
            Control<TextBlock>("ResultCount").Text = many ? report.FileCount.ToString() : Path.GetExtension(report.FirstFile).TrimStart('.').ToUpperInvariant();
            Control<TextBlock>("ResultBitrateLabel").Text = many ? "Bitrate de audio · primer archivo" : "Bitrate de audio";
            var bitrate = Control<TextBlock>("ResultAudioBitrate");
            if (measuredAudioBitrate.HasValue)
            {
                bitrate.Text = FormatKbps(measuredAudioBitrate.Value) + " medidos";
                bitrate.Foreground = (Brush)Window.FindResource("Muted");
                Control<TextBlock>("ResultBitrateLabel").Visibility = Visibility.Visible;
                bitrate.Visibility = Visibility.Visible;
            }
            else
            {
                Control<TextBlock>("ResultBitrateLabel").Visibility = Visibility.Collapsed;
                bitrate.Visibility = Visibility.Collapsed;
            }
            bitrate.ToolTip = command.Format == Output.Mp4
                ? "Bitrate de la pista de audio del vídeo, según ffprobe."
                : "Promedio del archivo de audio guardado, incluidos los metadatos y la cabecera.";
            var analysis = Control<TextBlock>("AnalysisResult");
            analysis.Text = report.AnalysisMessage;
            analysis.Visibility = string.IsNullOrEmpty(analysis.Text) ? Visibility.Collapsed : Visibility.Visible;
            summary.Visibility = Visibility.Visible;
        }

        string DisplayPath(string path)
        {
            if (string.Equals(path, defaultFolder, StringComparison.OrdinalIgnoreCase)) return "Descargas";
            var prefix = defaultFolder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return "Descargas › " + path.Substring(prefix.Length).Replace("\\", " › ");
            return path;
        }

        void ShowDiagnostics(string value, string label = "Diagnóstico")
        {
            diagnosticsText = value;
            diagnostics.Content = label;
            diagnostics.Visibility = string.IsNullOrWhiteSpace(value) ? Visibility.Collapsed : Visibility.Visible;
        }

        bool CopyText(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                SetState("Sin resultados para copiar");
                return false;
            }
            try { Clipboard.SetText(value); return true; }
            catch (ExternalException)
            {
                SetState(title.Text, "El portapapeles está ocupado. Vuelve a intentarlo.");
                return false;
            }
        }
        static string Explain(string error, int exit, Download command)
        {
            if (error == null) return command.Inspect ? "Prueba con el enlace directo a un vídeo." : "La operación terminó sin guardar archivos.";
            var lower = error.ToLowerInvariant();
            if (lower.Contains("no space left") || lower.Contains("disk full") || lower.Contains("winerror 112"))
                return "Libera espacio o cambia la carpeta de descarga en Ajustes.";
            if (lower.Contains("permission denied") || lower.Contains("access is denied") || lower.Contains("winerror 5]") ||
                lower.Contains("unable to open for writing") || lower.Contains("unable to create directory"))
                return "Elige en Ajustes una carpeta donde puedas guardar archivos.";
            if (lower.Contains("requested format") || lower.Contains("no video formats"))
            {
                if (command.Format == Output.Original && lower.Contains("requested format"))
                    return "Prueba WAV o MP3 para extraer el audio si YouTube solo lo entrega junto con el vídeo.";
                if (command.Format == Output.Mp4)
                    return "Prueba otra resolución o códec de vídeo en Ajustes.";
                return "Revisa los formatos disponibles desde Ajustes o prueba con otro enlace.";
            }
            if (lower.Contains("sign in") || lower.Contains("private") || lower.Contains("unavailable"))
                return "Comprueba que el enlace funcione y que el vídeo esté disponible públicamente.";
            if (lower.Contains("download") || lower.Contains("http") || lower.Contains("timed out"))
                return "Comprueba la conexión o prueba «Actualizar yt-dlp» en Ajustes.";
            return "Puedes copiar el diagnóstico para ver el motivo (código " + exit + ").";
        }

        void SetBusy(bool busy)
        {
            form.IsEnabled = !busy;
            options.IsEnabled = !busy;
            settingsButton.IsEnabled = !busy;
            open.IsEnabled = !busy;
            download.IsDefault = !busy;
            download.IsEnabled = true;
            download.Style = (Style)Window.FindResource(busy ? (object)typeof(Button) : "Primary");
            if (busy) download.Content = "Cancelar";
            else DisplayFormat();
            meter.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            meter.IsIndeterminate = busy;
            meter.Value = 0;
            percent.Text = "";
            DisplayPlaylistOptions();
        }

        void SetState(string heading, string message = null)
        {
            activity.Visibility = Visibility.Visible;
            bool changed = title.Text != heading;
            title.Text = heading;
            subtitle.Text = message;
            subtitle.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
            var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(title);
            if (changed && peer != null) peer.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
        }

        void Cancel()
        {
            if (active == null || active.IsCancellationRequested) return;
            download.IsEnabled = false;
            SetDownloadStage("Cancelando…");
            active.Cancel();
        }

        void OnClosing(object sender, CancelEventArgs e)
        {
            CancelPreview();
            ResetThumbnail();
            if (active == null) return;
            if (!active.IsCancellationRequested)
            {
                var answer = MessageBox.Show(Window, "¿Cancelar la operación y cerrar Descarga Local?",
                    "Operación en curso", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes) { e.Cancel = true; return; }
                if (active == null) return;
            }
            e.Cancel = true;
            closing = true;
            Cancel();
        }

    }

    static class Glass
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Margins { public int Left, Right, Top, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct Bounds { public int Left, Top, Right, Bottom; }
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("dwmapi.dll")]
        static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);
        [DllImport("shell32.dll")]
        static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hwnd, out Bounds bounds);
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

        public static void Apply(Window window)
        {
            if (SystemParameters.HighContrast) return;
            var hwnd = new WindowInteropHelper(window).Handle;
            int rounded = 2, acrylic = 3;
            DwmSetWindowAttribute(hwnd, 33, ref rounded, sizeof(int));
            if (DwmSetWindowAttribute(hwnd, 38, ref acrylic, sizeof(int)) != 0) return;
            var margins = new Margins { Left = -1 };
            if (DwmExtendFrameIntoClientArea(hwnd, ref margins) != 0) return;
            HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
            window.Background = Brushes.Transparent;
        }

        public static void KeepOnScreen(Window window)
        {
            if (!window.IsVisible || window.WindowState != WindowState.Normal) return;
            var hwnd = new WindowInteropHelper(window).Handle;
            Bounds bounds;
            if (!GetWindowRect(hwnd, out bounds)) return;
            var work = Forms.Screen.FromHandle(hwnd).WorkingArea;
            int left = Math.Max(work.Left, Math.Min(bounds.Left, work.Right - (bounds.Right - bounds.Left)));
            int top = Math.Max(work.Top, Math.Min(bounds.Top, work.Bottom - (bounds.Bottom - bounds.Top)));
            if (left != bounds.Left || top != bounds.Top)
                SetWindowPos(hwnd, IntPtr.Zero, left, top, 0, 0, 0x0015); // Keep size, z-order and activation.
        }

        public static string DownloadsFolder()
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            IntPtr path;
            if (SHGetKnownFolderPath(ref id, 0x4000, IntPtr.Zero, out path) != 0)
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            try { return Marshal.PtrToStringUni(path); }
            finally { Marshal.FreeCoTaskMem(path); }
        }
    }
}
