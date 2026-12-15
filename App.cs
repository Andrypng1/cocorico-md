using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

using System.Xml.Linq;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("Cocorico MD")]
[assembly: AssemblyProduct("Cocorico MD")]

namespace Cocorico
{
    sealed partial class App
    {
        static readonly Assembly Assets = Assembly.GetExecutingAssembly();
        static readonly Lazy<XDocument> ThemeMarkup = new Lazy<XDocument>(() =>
        {
            using (var stream = Assets.GetManifestResourceStream("Main.xaml")) return XDocument.Load(stream);
        });
        static readonly Brush Ink = ThemeBrush("Ink"), Muted = ThemeBrush("Muted"), Accent = ThemeBrush("Accent"),
            Soft = ThemeBrush("SelectedSurface"), ControlFill = ThemeBrush("ControlSurface");

        internal static readonly Brush WindowSurface = ThemeBrush("WindowSurface"), WorkspaceSurface = ThemeBrush("WorkspaceSurface"),
            EditorSurface = ThemeBrush("EditorSurface"), ThemeLine = ThemeBrush("Line");
        internal static readonly FontFamily InterfaceFont = new FontFamily(ThemeToken("InterfaceFont").Value),
            CodeFont = new FontFamily(ThemeToken("CodeFont").Value);

        internal static Brush ThemeBrush(string key)
        {
            var brush = Paint((string)ThemeToken(key).Attribute("Color"));
            brush.Freeze();
            return brush;
        }

        static XElement ThemeToken(string key)
        {
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
            return ThemeMarkup.Value.Descendants().First(node => (string)node.Attribute(xaml + "Key") == key);
        }
        readonly Library library;
        readonly Window window;
        readonly ListBox list;
        readonly ComboBox filter, sort, versions;
        readonly TextBox editor, search;
        readonly FlowDocumentScrollViewer preview;
        readonly List<Copy> external = new List<Copy>();
        readonly Dictionary<string, string> attachments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<Copy> found = new List<Copy>();
        Copy active;
        string baseline = "";
        bool draft, busy, previewing;
        bool scanning, scanQueued, copying, closing, showingPackageDialog;
        readonly DispatcherTimer changes = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        readonly Dictionary<string, FileSystemWatcher> watchers = new Dictionary<string, FileSystemWatcher>(StringComparer.OrdinalIgnoreCase);
        static readonly object LogLock = new object();

        App(Library library, bool runFirstUse = true)
        {
            this.library = library;
            using (Stream stream = Assets.GetManifestResourceStream("Main.xaml"))
                window = (Window)XamlReader.Load(stream);
            DarkCaptions.Attach(window);
            list = Get<ListBox>("Skills");
            filter = Get<ComboBox>("Filter");
            sort = Get<ComboBox>("Sort");
            versions = Get<ComboBox>("Copies");
            editor = Get<TextBox>("Editor");
            search = Get<TextBox>("Search");
            preview = Get<FlowDocumentScrollViewer>("Preview");
            Get<Viewbox>("Logo").Child = Rooster();
            Get<Viewbox>("ImportGuide").Child = Rooster();
            window.Icon = LogoBitmap(128);
            window.Title += " · " + Assets.GetName().Version;
            changes.Tick += (s, e) => { changes.Stop(); Run(Refresh); };
            sort.ItemsSource = new[] { "Nombre A–Z", "Nombre Z–A", "Más recientes", "Más antiguas", "Más pesadas" };
            sort.SelectedIndex = 0;
            LoadSettings();
            var splitter = Get<GridSplitter>("SidebarSplitter");
            splitter.DragCompleted += (s, e) => Run(SaveSettings);
            splitter.KeyUp += (s, e) => { if (e.Key == Key.Left || e.Key == Key.Right) Run(SaveSettings); };
            LoadCatalog();
            LoadSources();
            Click("NewSkill", New);
            Click("Import", () => ImportMenu("Import", true));
            Click("HomeNew", New);
            Click("HomeOpenLibrary", () => NavigateHub(HubPage.Library));
            Click("LibraryEmptyAction", () =>
            {
                if (All.Any())
                {
                    search.Clear();
                    filter.SelectedItem = "Todos";
                    search.Focus();
                }
                else ImportMenu("LibraryEmptyAction", true);
            });
            Click("HomeImport", () => ImportMenu("HomeImport", true));
            Click("Assistant", () => OpenAssistant(""));
            Click("HomeNav", () => NavigateHub(HubPage.Home));
            Click("LibraryNav", () => NavigateHub(HubPage.Library));
            Click("DiscoverNav", OpenDiscover);
            Click("FilterAll", () => SetLibraryFilter("Todos"));
            Click("FilterFavorites", () => SetLibraryFilter("Favoritas"));
            Click("FilterRecent", () => SetLibraryFilter("Recientes"));
            Click("BackToSkill", BackToSkill);
            Click("EditorMore", EditorActions);
            Click("QuickPicker", OpenQuickPicker);
            Click("CancelAgent", CancelAgentRequest);
            Click("OpenAgentResult", OpenDeferredAgentResult);
            Click("Project", ProjectMenu);
            Click("Settings", SettingsActions);
            Click("Save", Save);
            Click("Export", Export);
            Click("ExportLibraryZip", ExportLibraryZip);
            Click("Attach", () => AttachmentMenu());
            Click("Compare", CompareCopies);
            Click("History", History);
            Click("Install", () => InstallMenu());
            Click("Refresh", Refresh);
            Click("Reveal", () => Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(active.File) + "\""));
            Click("MarkdownTab", () => DisplayPreview(false));
            Click("PreviewTab", () => DisplayPreview(true));
            Click("SplitTab", DisplaySplitEditor);
            Click("FindEditor", FindReplaceEditor);
            Click("GoToValidation", GoToValidation);
            editor.Loaded += (s, e) => InitializeMarkdownHighlight();
            Click("DemoTab", DisplayDemo);
            Click("CreateDemo", CreateDemo);
            Click("CheckSource", CheckSourceUpdate);
            Click("AppUpdate", OpenAppUpdate);
            Get<TextBlock>("Status").SizeChanged += (s, e) => FitStatus((TextBlock)s);
            InitializeLibraryTable();
            list.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var row = ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) as ListBoxItem;
                if (row == null || IsFavoriteControl(e.OriginalSource as DependencyObject)) return;
                e.Handled = true;
                Run(() => OpenLibraryPreview((string)row.Tag));
            };
            list.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter || IsFavoriteControl(e.OriginalSource as DependencyObject)) return;
                var row = list.SelectedItem as ListBoxItem;
                if (row == null) return;
                e.Handled = true;
                Run(() => OpenLibraryPreview((string)row.Tag));
            };
            versions.SelectionChanged += (s, e) => { if (!busy) Run(SelectCopy); };
            sort.SelectionChanged += (s, e) => { if (!busy) Run(() => { RenderList(); SaveSettings(); }); };
            filter.SelectionChanged += (s, e) => { if (!busy) Run(() => { RenderList(); SaveSettings(); }); };
            search.TextChanged += (s, e) => RenderList();
            editor.TextChanged += (s, e) => { if (!busy) { UpdateEditor(); QueueDraft(); } };
            window.Closing += (s, e) => { e.Cancel = copying || showingPackageDialog || !CanLeave(); if (!e.Cancel) CancelAgentRequest(); };
            window.Closed += (s, e) =>
            {
                closing = true;
                changes.Stop();
                StopMainDemo();
                StopHubMedia();
                foreach (FileSystemWatcher watcher in watchers.Values) watcher.Dispose();
            };
            window.PreviewKeyDown += Keys;
            if (runFirstUse) window.ContentRendered += (s, e) => InitializeFirstRun();
            window.AllowDrop = true;
            window.DragOver += (s, e) =>
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            };
            window.Drop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (!scanning && !copying && files != null && files.Length == 1) Run(() => OpenOrImport(files[0]));
            };
            Refresh();
            ShowHubPage(HubPage.Home);
            CheckAppUpdate();
        }

        T Get<T>(string name) where T : FrameworkElement { return (T)window.FindName(name); }
        void Click(string button, Action action) { Get<Button>(button).Click += (s, e) => Run(action); }
        static Brush Paint(string color) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); }
        static bool Same(string x, string y) { return String.Equals(x, y, StringComparison.OrdinalIgnoreCase); }
        static bool Installed(Copy c) { return c.Root != null && c.Root.Agent != Library.Local; }
        bool Dirty { get { return (draft || active != null) && (editor.Text != baseline || attachments.Count != 0); } }
        IEnumerable<Copy> All { get { return found.Concat(external); } }
        IEnumerable<Copy> Versions(string key) { return All.Where(c => Same(c.Key, key)); }

        void Run(Action action)
        {
            try { action(); }
            catch (Exception error) { Report(error); }
        }

        static string LogPath(string data) { return Path.Combine(data, "cocorico.log"); }

        static void LogError(string data, Exception error)
        {
            try
            {
                lock (LogLock)
                {
                    Directory.CreateDirectory(data);
                    string log = LogPath(data);
                    string entry = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture) +
                        Environment.NewLine + error.ToString() + Environment.NewLine + Environment.NewLine;
                    if (File.Exists(log) && new FileInfo(log).Length +
                        System.Text.Encoding.UTF8.GetByteCount(entry) > 1024 * 1024)
                    {
                        string previous = log + ".old";
                        if (File.Exists(previous)) File.Replace(log, previous, null);
                        else File.Move(log, previous);
                    }
                    File.AppendAllText(log, entry);
                }
            }
            catch { /* El diagnóstico nunca debe ocultar el error original. */ }
        }

        void Report(Exception error)
        {
            LogError(library.Data, error);
            Status("No se pudo completar la acción · Registro: " + LogPath(library.Data));
            MessageBox.Show(window, error.Message, "Cocorico MD", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        readonly System.Windows.Threading.DispatcherTimer receiptTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };

        void HideReceipt(object sender, EventArgs e)
        {
            receiptTimer.Stop();
            Get<StackPanel>("TransferReceipt").Visibility = Visibility.Collapsed;
        }

        void ShowReceipt(IEnumerable<string> sources, string destination)
        {
            var names = sources.ToArray();
            var receipt = Get<StackPanel>("TransferReceipt");
            receipt.Children.Clear();
            receipt.ToolTip = String.Join(", ", names) + " → " + destination;
            receipt.Visibility = Visibility.Visible;
            foreach (var name in names.Take(2))
            {
                var label = new TextBlock { Text = name, Foreground = Ink, MaxWidth = 92,
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 4, 0) };
                receipt.Children.Add(label);
                Animate(label, -6 * receipt.Children.Count, .55);
            }
            if (names.Length > 2) receipt.Children.Add(new TextBlock { Text = "+" + (names.Length - 2), Foreground = Muted });
            var connector = new TextBlock { Text = " ─→ ", Foreground = Accent };
            receipt.Children.Add(connector);
            Animate(connector, -4, .4);
            receipt.Children.Add(new TextBlock { Text = destination + " ✓", Foreground = Accent,
                MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis });
            receiptTimer.Stop();
            receiptTimer.Tick -= HideReceipt;
            receiptTimer.Tick += HideReceipt;
            receiptTimer.Start();
        }

        void Status(string message)
        {
            var status = Get<TextBlock>("Status");
            status.ToolTip = message;
            FitStatus(status);
        }

        static void FitStatus(TextBlock status)
        {
            string full = status.ToolTip as string;
            if (full == null) return;
            double width = status.ActualWidth;
            var face = new Typeface(status.FontFamily, status.FontStyle, status.FontWeight, status.FontStretch);
            Func<string, double> measure = value => new FormattedText(value, CultureInfo.CurrentCulture,
                status.FlowDirection, face, status.FontSize, status.Foreground,
                VisualTreeHelper.GetDpi(status).PixelsPerDip).WidthIncludingTrailingWhitespace;
            var path = System.Text.RegularExpressions.Regex.Match(full, @"[A-Za-z]:[\\/]|\\\\");
            if (width <= 0 || !path.Success || measure(full) <= width) { status.Text = full; return; }
            string prefix = full.Substring(0, path.Index);
            string route = full.Substring(path.Index);
            if (measure(prefix + "…") > width / 2) prefix = "";
            int left = 0, right = route.Length - 1;
            string fitted = prefix + "…";
            while (left <= right)
            {
                int kept = left + (right - left) / 2;
                int head = (kept + 2) / 3;
                string candidate = prefix + route.Substring(0, head) + "…" + route.Substring(route.Length - (kept - head));
                if (measure(candidate) <= width) { fitted = candidate; left = kept + 1; }
                else right = kept - 1;
            }
            status.Text = fitted;
        }

        void Work<T>(Func<T> action, Action<T> completed, Action<Exception> failed)
        {
            Task.Factory.StartNew(action, System.Threading.CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default)
                .ContinueWith(task =>
                {
                    Exception error = task.IsFaulted ? task.Exception.GetBaseException() : null;
                    window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (closing) { if (error != null && !(error is OperationCanceledException)) LogError(library.Data, error); return; }
                        if (error == null) Run(() => completed(task.Result));
                        else failed(error);
                    }));
                }, TaskScheduler.Default);
        }

        void EnableActions()
        {
            bool enabled = !scanning && !copying;
            list.IsEnabled = filter.IsEnabled = sort.IsEnabled = versions.IsEnabled = enabled;
            foreach (string name in new[] { "Import", "HomeNew", "HomeImport", "LibraryEmptyAction", "Assistant", "QuickPicker", "NewSkill", "Project", "Settings", "Install", "Export", "ExportLibraryZip", "Attach", "Compare", "History", "CreateDemo" })
                Get<Button>(name).IsEnabled = enabled;
            foreach (string name in new[] { "HomeNav", "LibraryNav", "FilterAll", "FilterFavorites", "FilterRecent", "BackToSkill", "EditorMore", "SkillPane", "TestPane", "LabPane" })
                Get<FrameworkElement>(name).IsEnabled = enabled;
            Get<Button>("Save").IsEnabled = enabled && Dirty;
            UpdateSourceControl();
            editor.IsReadOnly = copying;
        }

        void Refresh()
        {
            if (scanning || copying || showingPackageDialog) { scanQueued = true; return; }
            scanQueued = false;
            var roots = library.Roots();
            var snapshot = external.ToArray();
            var errors = new List<Exception>();
            var updated = new List<Copy>();
            scanning = true;
            EnableActions();
            Status("Actualizando…");
            Work(() =>
            {
                List<Copy> result = Library.Scan(roots, errors);
                foreach (Copy file in snapshot)
                {
                    if (result.Any(copy => Same(copy.File, file.File)) || !File.Exists(file.File)) continue;
                    try { updated.Add(Library.Read(file.File, null)); }
                    catch (IOException error) { errors.Add(error); updated.Add(file); }
                    catch (UnauthorizedAccessException error) { errors.Add(error); updated.Add(file); }
                }
                foreach (Exception error in errors) LogError(library.Data, error);
                return result;
            }, result =>
            {
                scanning = false;
                EnableActions();
                try
                {
                    found = result;
                    external.RemoveAll(copy => snapshot.Contains(copy) || found.Any(file => Same(copy.File, file.File)));
                    external.AddRange(updated);
                    ApplyScan(roots, errors);
                    UpdateWatchers(roots);
                }
                finally { if (scanQueued) Refresh(); }
            }, error =>
            {
                scanning = false;
                EnableActions();
                foreach (Exception issue in errors) LogError(library.Data, issue);
                Report(error);
                if (scanQueued) Refresh();
            });
        }

        void ApplyScan(List<SkillRoot> roots, List<Exception> errors)
        {
            foreach (Copy copy in All) CatalogWarning(copy);
            string notice = packageNotice;
            packageNotice = null;
            if (active != null && !Dirty)
            {
                Copy latest = All.FirstOrDefault(c => Same(c.File, active.File));
                if (latest != null && latest.Text != baseline && hubPage == HubPage.Editor) Show(latest);
                else if (latest != null) active = latest;
                else if (!File.Exists(active.File) && hubPage == HubPage.Editor) Show(null);
            }
            busy = true;
            string selected = (string)filter.SelectedItem ?? (string)filter.Tag ?? "Todos";
            filter.ItemsSource = new[] { "Todos", "Sin instalar", "Con avisos", "Favoritas", "Recientes" }.Concat(roots
                .Where(r => r.Agent != Library.Local).Select(r => r.Agent).Distinct(StringComparer.OrdinalIgnoreCase)).ToList();
            filter.SelectedItem = filter.Items.Contains(selected) ? selected : "Todos";
            busy = false;
            RenderList();
            var guide = Get<Viewbox>("ImportGuide");
            bool empty = !All.Any() && errors.Count == 0;
            if (empty && guide.Visibility != Visibility.Visible)
            {
                guide.Visibility = Visibility.Visible;
                Animate(guide, 8, .55);
            }
            if (!empty) guide.Visibility = Visibility.Collapsed;
            RenderRecent();
            RefreshHubSkill();
            RenderVersions();
            if (active != null || draft) UpdateEditor();
            var project = Get<Button>("Project");
            project.Content = library.Project.Length == 0 ? "Proyecto…" : "Proyecto activo…";
            project.ToolTip = library.Project.Length == 0 ? "Elige la carpeta raíz de un proyecto" : library.Project;
            Status(errors.Count > 0 ? "Carpetas con errores de lectura · Registro: " + LogPath(library.Data) :
                notice ?? (library.Project.Length == 0 ? "Ámbito de usuario · Biblioteca actualizada" : "Proyecto · " + library.Project));
        }

        void UpdateWatchers(IEnumerable<SkillRoot> roots)
        {
            var folders = new HashSet<string>(roots.Select(root => root.Folder).Where(Directory.Exists), StringComparer.OrdinalIgnoreCase);
            foreach (string path in watchers.Keys.Where(path => !folders.Contains(path)).ToList())
            {
                watchers[path].Dispose();
                watchers.Remove(path);
            }
            foreach (string path in folders.Where(path => !watchers.ContainsKey(path)))
            {
                FileSystemWatcher watcher = null;
                try
                {
                    watcher = new FileSystemWatcher(path) { IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
                    watcher.Changed += (s, e) => WatchChange(path, e.FullPath);
                    watcher.Created += (s, e) => WatchChange(path, e.FullPath);
                    watcher.Deleted += (s, e) => WatchChange(path, e.FullPath);
                    watcher.Renamed += (s, e) => { WatchChange(path, e.OldFullPath); WatchChange(path, e.FullPath); };
                    watcher.Error += (s, e) => window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        LogError(library.Data, e.GetException());
                        if (closing) return;
                        FileSystemWatcher failed;
                        if (watchers.TryGetValue(path, out failed) && ReferenceEquals(failed, s))
                        {
                            watchers.Remove(path);
                            failed.Dispose();
                        }
                        WatchChange(path, path);
                    }));
                    watcher.EnableRaisingEvents = true;
                    watchers.Add(path, watcher);
                }
                catch (Exception error)
                {
                    if (watcher != null) watcher.Dispose();
                    LogError(library.Data, error);
                    Status("No se pudo vigilar una carpeta · Registro: " + LogPath(library.Data));
                }
            }
        }

        void WatchChange(string root, string path)
        {
            if (!Same(root, path) && path.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length + 1)
                .Split(Path.DirectorySeparatorChar).Any(part => part.StartsWith(".", StringComparison.Ordinal))) return;
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (closing) return;
                changes.Stop();
                changes.Start();
            }));
        }

        string importedHighlight;

        void RenderList(string preserveSelection = null)
        {
            string query = search.Text.Trim();
            string selected = preserveSelection ?? (hubPage == HubPage.Skill || hubPage == HubPage.Test || hubPage == HubPage.Lab
                ? (hubSkill == null ? "" : hubSkill.Key) : (active == null || hubPage != HubPage.Editor ? "" : active.Key));
            string agent = (string)filter.SelectedItem ?? "Todos";
            CompareInfo comparison = CultureInfo.CurrentCulture.CompareInfo;
            const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
            IEnumerable<IGrouping<string, Copy>> rows = All.GroupBy(c => c.Key, StringComparer.OrdinalIgnoreCase)
                .Where(g => agent == "Todos" || (agent == "Sin instalar" ? !g.Any(Installed) :
                    agent == "Con avisos" ? g.Any(c => CatalogWarning(c).Length != 0) :
                    agent == "Favoritas" ? favorites.Contains(g.Key) : agent == "Recientes" ? recent.Any(key => Same(key, g.Key)) :
                    g.Any(c => Installed(c) && Same(c.Root.Agent, agent))))
                .Where(g => query.Length == 0 || comparison.IndexOf(g.Key, query, options) >= 0 ||
                    g.Any(c => comparison.IndexOf(c.Description, query, options) >= 0 ||
                        comparison.IndexOf(c.Text, query, options) >= 0));

            switch (sort.SelectedIndex)
            {
                case 1: rows = rows.OrderByDescending(g => favorites.Contains(g.Key)).ThenByDescending(g => g.Key); break;
                case 2: rows = rows.OrderByDescending(g => g.Max(c => c.Modified)).ThenBy(g => g.Key); break;
                case 3: rows = rows.OrderBy(g => g.Max(c => c.Modified)).ThenBy(g => g.Key); break;
                case 4: rows = rows.OrderByDescending(g => g.Max(c => Tokens(c.Text))).ThenBy(g => g.Key); break;
                default: rows = rows.OrderByDescending(g => favorites.Contains(g.Key)).ThenBy(g => g.Key); break;
            }
            if (agent == "Recientes") rows = rows.OrderBy(group => recent.FindIndex(key => Same(key, group.Key)));
            StyleLibraryFilters(agent);

            busy = true;
            list.Items.Clear();
            var tableRows = new List<LibraryTableRow>();
            foreach (var group in rows)
            {
                var tile = new DockPanel();
                AddCatalogMarks(tile, group.Key, group);
                string[] agents = group.Where(Installed).Select(c => c.Root.Agent).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                tableRows.Add(new LibraryTableRow { Name = group.Key, Agents = agents.Length == 0 ? "—" : String.Join(", ", agents),
                    AgentBadges = agents.Select(AgentBadge).ToArray(),
                    Warnings = group.Count(c => CatalogWarning(c).Length != 0) + (DuplicateKind(group.ToList()) == 2 ? 1 : 0),
                    Modified = group.Max(c => c.Modified), Size = group.Max(c => System.Text.Encoding.UTF8.GetByteCount(c.Text)) });
                if (agents.Length != 0)
                {
                    var badges = new StackPanel { Orientation = Orientation.Horizontal, ToolTip = String.Join(", ", agents) };
                    foreach (var badge in agents.Take(3).Select(AgentBadge))
                    {
                        FrameworkElement icon = badge.Mark == null
                            ? (FrameworkElement)new TextBlock { Text = badge.Icon, Foreground = badge.Color }
                            : new System.Windows.Shapes.Path { Data = badge.Mark, Stroke = badge.Color, StrokeThickness = 1.5,
                                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                                StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.Uniform, Width = 15, Height = 15 };
                        icon.Margin = new Thickness(5, 0, 0, 0);
                        icon.VerticalAlignment = VerticalAlignment.Center;
                        icon.ToolTip = badge.Name;
                        badges.Children.Add(icon);
                    }
                    if (agents.Length > 3) badges.Children.Add(new TextBlock { Text = " +" + (agents.Length - 3), Foreground = Muted });
                    DockPanel.SetDock(badges, Dock.Right);
                    tile.Children.Add(badges);
                }
                tile.Children.Add(new TextBlock { Text = group.Key, FontSize = 14, FontWeight = FontWeights.SemiBold,
                    Foreground = Ink, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                var item = new ListBoxItem { Content = tile, Tag = group.Key, Style = (Style)window.Resources["LibraryRow"],
                    ToolTip = String.Join("\n", group.Select(c => c.Label + " · " + c.File +
                        (CatalogWarning(c).Length == 0 ? "" : " · " + CatalogWarning(c)))) + DifferenceHint(group) };
                AutomationProperties.SetName(item, group.Key + ", " + (agents.Length == 0 ? "sin instalar" : String.Join(", ", agents)));
                list.Items.Add(item);
                if (Same(group.Key, selected)) list.SelectedItem = item;
                if (Same(group.Key, importedHighlight))
                {
                    importedHighlight = null;
                    list.ScrollIntoView(item);
                    Animate(tile, -6, .55);
                }
            }
            UpdateLibraryTable(tableRows, selected);
            int count = list.Items.Count;
            Get<TextBlock>("Count").Text = count == 0 ? "No hay skills en esta vista" : count + (count == 1 ? " skill" : " skills");
            busy = false;
        }

        void OpenLibraryPreview(string key, string file = null)
        {
            if (!scanning && !copying) OpenSkillCard(key, file);
        }

        bool EditPickerCopy(Copy selected)
        {
            if (active != null && Same(active.File, selected.File) && hubPage == HubPage.Editor)
            { RememberSkill(selected.Key); return true; }
            if (!CanLeave()) return false;
            Show(Library.Read(selected.File, selected.Root));
            RememberSkill(selected.Key);
            RenderList();
            return true;
        }

        void SelectCopy()
        {
            var copy = versions.SelectedItem as Copy;
            if (copy == null || (active != null && Same(active.File, copy.File))) return;
            if (CanLeave()) Show(Library.Read(copy.File, copy.Root));
            else RenderVersions();
        }

        void RenderVersions()
        {
            busy = true;
            Get<TextBlock>("DraftLabel").Visibility = draft ? Visibility.Visible : Visibility.Collapsed;
            versions.Visibility = draft ? Visibility.Collapsed : Visibility.Visible;
            if (active == null) versions.ItemsSource = null;
            else
            {
                List<Copy> copies = Versions(active.Key).ToList();
                if (!copies.Any(c => Same(c.File, active.File))) copies.Add(active);
                versions.ItemsSource = copies;
                versions.SelectedItem = copies.First(c => Same(c.File, active.File));
                versions.ToolTip = String.Join("\n", copies.Select(c => c.Label + " · " + c.File));
            }
            busy = false;
        }

        bool checkingStartup;

        void Show(Copy copy, string newText = null)
        {
            bool showDemo = demoOpen && copy != null;
            StopMainDemo();
            attachments.Clear();
            active = copy;
            draft = newText != null;
            busy = true;
            editor.Text = newText ?? (copy == null ? "" : copy.Text);
            editor.CaretIndex = 0;
            baseline = draft ? "" : editor.Text;
            busy = false;
            bool open = copy != null || draft;
            ShowHubPage(open ? HubPage.Editor : HubPage.Home);
            RenderVersions();
            if (Dirty) SaveDraftSnapshot();
            if (open)
            {
                if (showDemo) DisplayDemo();
                else DisplayPreview(false);
                Animate(Get<Grid>("EditorPane"), 0, .68);
            }
        }

        void UpdateEditor()
        {
            var metadata = Manifest.Read(editor.Text);
            ShowTokens(Get<TextBlock>("TokenEstimate"), metadata.Description, editor.Text);
            UpdateSourceControl();
            string name = String.IsNullOrWhiteSpace(metadata.Name) ? "Nueva skill" : metadata.Name;
            var title = Get<TextBlock>("SkillTitle");
            title.Text = name + (Dirty ? " *" : "");
            title.ToolTip = title.Text;
            var path = Get<TextBlock>("PathLabel");
            path.Text = active == null ? "Borrador local · SKILL.md" : active.File;
            path.ToolTip = path.Text;
            Get<Button>("Reveal").IsEnabled = active != null;
            Get<Button>("Save").IsEnabled = Dirty && !scanning && !copying;
            Get<Button>("History").Visibility = active == null ? Visibility.Collapsed : Visibility.Visible;
            bool different = active != null && Versions(active.Key).Select(c => c.Text).Distinct().Count() > 1;
            Get<Button>("Compare").Visibility = different ? Visibility.Visible : Visibility.Collapsed;
            string problem = metadata.RequiredProblem();
            var status = Get<TextBlock>("Validation");
            status.Foreground = problem.Length == 0 ? Muted : Paint("#FFAD99");
            if (problem.Length == 0 && active != null)
            {
                if (!Same(Path.GetFileName(Path.GetDirectoryName(active.File)), metadata.Name))
                    problem = "La carpeta y el campo name son distintos. Instala una copia para usar el nombre nuevo.";
                else if (different)
                    problem = "Las copias de esta skill tienen diferencias en SKILL.md.";
            }
            status.Text = problem.Length == 0 ? "Metadatos requeridos completos" : problem;
            if (attachments.Count != 0) status.Text += " · " + attachments.Count + (attachments.Count == 1
                ? " adjunto pendiente" : " adjuntos pendientes");
            status.ToolTip = attachments.Count == 0 ? null : String.Join("\n", attachments.Keys.OrderBy(key => key));
            Get<Button>("GoToValidation").Visibility = metadata.RequiredProblem().Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            RefreshMarkdownHighlight();
            if (previewing || splitEditor) preview.Document = Markdown.Render(metadata.Body);
        }

        void DisplayPreview(bool show)
        {
            bool fromDemo = demoOpen;
            splitEditor = false;
            SetEditorColumns(false);
            StopMainDemo();
            Get<ScrollViewer>("DemoPane").Visibility = Visibility.Collapsed;
            Get<Button>("DemoTab").Background = Brushes.Transparent;
            Get<Button>("DemoTab").Foreground = Ink;
            bool changing = fromDemo || previewing != show;
            previewing = show;
            preview.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            editor.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            Get<Button>("MarkdownTab").Background = show ? Brushes.Transparent : Soft;
            Get<Button>("PreviewTab").Background = show ? Soft : Brushes.Transparent;
            Get<Button>("MarkdownTab").Foreground = show ? Ink : Accent;
            Get<Button>("PreviewTab").Foreground = show ? Accent : Ink;
            UpdateEditor();
            if (changing) Animate(show ? (FrameworkElement)preview : editor, show ? 6 : -6, .60);
        }

        static void Animate(FrameworkElement panel, double offset, double opacity)
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            var duration = new Duration(TimeSpan.FromMilliseconds(120));
            var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
            panel.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(opacity, 1, duration) { EasingFunction = easing, FillBehavior = FillBehavior.Stop });
            if (offset == 0) return;
            var translation = new TranslateTransform();
            panel.RenderTransform = translation;
            translation.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(offset, 0, duration) { EasingFunction = easing, FillBehavior = FillBehavior.Stop });
        }

        void New()
        {
            if (!CanLeave()) return;
            string name = "nueva-skill";
            for (int i = 2; Directory.Exists(Library.Destination(library.Drafts, name)); i++) name = "nueva-skill-" + i;
            Show(null, "---\nname: " + name + "\ndescription: \"Describe qué hace esta skill y cuándo usarla.\"\n---\n\n# Instrucciones\n\n");
            RenderList();
            editor.Focus();
            editor.Select(10, name.Length);
        }

        void Open()
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "Abrir skill",
                Filter = "Archivo de skill (SKILL.md)|SKILL.md", CheckFileExists = true };
            if (picker.ShowDialog(window) == true) OpenPath(picker.FileName);
        }

        void OpenPath(string path)
        {
            string file = Path.GetFullPath(Directory.Exists(path) ? Path.Combine(path, "SKILL.md") : path);
            if (!Same(Path.GetFileName(file), "SKILL.md") || !File.Exists(file))
                throw new IOException("Selecciona un SKILL.md o la carpeta que lo contiene.");
            if (!CanLeave()) return;
            Copy known = All.FirstOrDefault(c => Same(c.File, file));
            Copy copy = Library.Read(file, known == null ? null : known.Root);
            if (known == null) external.Add(copy);
            Show(copy);
            RememberSkill(copy.Key);
            RenderList();
            Status("Skill abierta · " + file);
        }

        bool CanLeave()
        {
            if (!Dirty) return true;
            var choice = MessageBox.Show(window, "¿Guardar los cambios antes de continuar?", "Cambios sin guardar",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (choice == MessageBoxResult.Yes) { Run(Save); return !Dirty; }
            if (choice != MessageBoxResult.No) return false;
            DiscardDraftSnapshot();
            return true;
        }

        void Save()
        {
            if (!Dirty) return;
            string text = editor.Text;
            SkillRoot root = active == null ? library.Drafts : active.Root;
            string file;
            if (active == null)
            {
                string name = Manifest.Read(text).Name;
                string target = Library.Destination(root, name);
                if (Directory.Exists(target)) throw new IOException("Ya existe un borrador con ese nombre. Elige otro name.");
                Library.Install(null, text, root, name, null, attachments);
                file = Path.Combine(target, "SKILL.md");
            }
            else
            {
                file = active.File;
                EnsureCurrent();
                if (attachments.Count == 0) Library.Save(file, text);
                else Library.SaveWithAttachments(file, text, attachments);
            }
            SetSaved(file, root, text);
            Refresh();
            Status("Guardada · " + file);
        }

        void EnsureCurrent()
        {
            EnsureCurrent(active.File, baseline);
        }

        static void EnsureCurrent(string file, string expectedText)
        {
            if (!File.Exists(file) || File.ReadAllText(file) != expectedText)
                throw new IOException("El archivo cambió en disco. Copia tus cambios antes de volver a abrirlo.");
        }

        void SetSaved(string file, SkillRoot root, string text)
        {
            active = Library.Read(file, root);
            baseline = text;
            draft = false;
            attachments.Clear();
            DiscardDraftSnapshot();
        }

        ContextMenu Menu(string id)
        {
            return Menu(Get<Button>(id));
        }

        ContextMenu Menu(FrameworkElement anchor)
        {
            var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
            menu.Style = (Style)window.Resources[typeof(ContextMenu)];
            return menu;
        }

        void Option(ContextMenu menu, string label, Action action, string hint = null)
        {
            var item = new MenuItem { Header = label, ToolTip = hint, Style = (Style)window.Resources[typeof(MenuItem)] };
            item.Click += (s, e) => Run(action);
            menu.Items.Add(item);
        }

        void AttachmentMenu(string anchor = "Attach")
        {
            var menu = Menu(anchor);
            Option(menu, "Crear demo…", CreateDemo);
            foreach (string folder in new[] { "references", "assets", "scripts" })
                Option(menu, "Añadir a " + folder + "/", () => PickAttachment(folder));
            if (attachments.Count > 0)
            {
                menu.Items.Add(new Separator());
                foreach (string path in attachments.Keys.OrderBy(key => key))
                    Option(menu, "Quitar adjunto pendiente · " + path, () =>
                    {
                        attachments.Remove(path);
                        QueueDraft();
                        UpdateEditor();
                        Status("Adjunto retirado · " + path);
                    });
            }
            menu.IsOpen = true;
        }

        void PickAttachment(string folder)
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "Añadir a " + folder + "/",
                Filter = "Todos los archivos|*.*", CheckFileExists = true };
            if (picker.ShowDialog(window) == true) AddAttachment(folder, picker.FileName);
        }

        void AddAttachment(string folder, string source)
        {
            string relative = Path.Combine(folder, Path.GetFileName(source));
            if (active != null)
            {
                string destination = Path.Combine(Path.GetDirectoryName(active.File), relative);
                if (File.Exists(destination) || Directory.Exists(destination))
                    throw new IOException("El paquete ya contiene " + relative + ".");
            }
            if (attachments.ContainsKey(relative)) throw new IOException("Ya añadiste " + relative + ".");
            if (!File.Exists(source) || Library.IsLink(source)) throw new IOException("Selecciona el archivo original.");
            attachments.Add(relative, source);
            QueueDraft();
            UpdateEditor();
            Status("Adjunto pendiente · " + relative + " · Se incluirá al guardar, exportar o instalar.");
        }

        void Export()
        {
            var metadata = Manifest.Read(editor.Text);
            string problem = metadata.RequiredProblem();
            if (problem.Length != 0) throw new IOException(problem);
            string initial = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            while (true)
            {
                string folder = PickFolder(window, "Elige dónde crear la carpeta " + metadata.Name, initial);
                if (folder == null) return;
                string target = Path.Combine(folder, metadata.Name);
                if (!Directory.Exists(target) && !File.Exists(target))
                {
                    string exported = ExportTo(folder, metadata.Name);
                    Status("Carpeta exportada · " + exported);
                    return;
                }
                if (MessageBox.Show(window, "Ya existe una carpeta o un archivo en:\n\n" + target +
                    "\n\n¿Elegir otra ubicación?", "Carpeta de destino", MessageBoxButton.OKCancel,
                    MessageBoxImage.Information) != MessageBoxResult.OK) return;
                initial = folder;
            }
        }

        string ExportTo(string folder, string name)
        {
            return Library.Export(active == null ? null : active.File, editor.Text, folder, name, attachments);
        }

        void InstallMenu(string anchor = "Install", string onlyAgent = null)
        {
            InstallMenu(Get<Button>(anchor), onlyAgent);
        }

        void InstallMenu(FrameworkElement anchor, string onlyAgent)
        {
            var menu = Menu(anchor);
            if (onlyAgent == null && active != null && DuplicateKind(Versions(active.Key)) == 2)
                Option(menu, "Sincronizar copias…", SyncNewest);
            foreach (SkillRoot root in library.Roots().Where(root => onlyAgent == null || Same(onlyAgent, root.Agent)))
                Option(menu, root.Agent == Library.Local ? "Guardar copia en la biblioteca" : "Instalar en " + root.Label,
                    () => Install(root), root.Folder);
            menu.IsOpen = true;
        }

        void Install(SkillRoot root)
        {
            string text = editor.Text;
            var metadata = Manifest.Read(text);
            string problem = metadata.RequiredProblem();
            if (problem.Length > 0) throw new IOException(problem);
            string target = Library.Destination(root, metadata.Name);
            string source = active == null ? null : active.File, original = baseline;
            bool selectTarget = draft || (source != null && Same(Path.GetDirectoryName(source), target));
            var pending = new Dictionary<string, string>(attachments, StringComparer.OrdinalIgnoreCase);
            PackageJob("Instalando…", () =>
            {
                if (source != null) EnsureCurrent(source, original);
                string expected = Directory.Exists(target) ? Library.Fingerprint(target) : null;
                var review = PlanPackage(source, pending.Keys, root.Label + "\n" + target,
                    expected != null, "Instalar");
                if (source != null) EnsureCurrent(source, original);
                review.Commit = () =>
                {
                    review.CheckSource();
                    string backup = Library.Install(source, text, root, metadata.Name, expected, pending, LogPackageError);
                    return backup.Length == 0 ? "Skill disponible · " + root.Label : "Skill actualizada · Respaldo: " + backup;
                };
                return review;
            }, () => { if (selectTarget) SetSaved(Path.Combine(target, "SKILL.md"), root, text); ShowReceipt(new[] { metadata.Name }, root.Agent); });
        }

        void Keys(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F5) { e.Handled = true; Run(Refresh); }
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key == Key.F && hubPage == HubPage.Editor) { e.Handled = true; Run(FindReplaceEditor); return; }
            if (e.Key == Key.K) { e.Handled = true; Run(OpenQuickPicker); return; }
            if ((scanning || copying) && (e.Key == Key.N || e.Key == Key.O || e.Key == Key.S))
            { e.Handled = true; return; }
            if (e.Key == Key.N) { e.Handled = true; Run(New); }
            if (e.Key == Key.O) { e.Handled = true; Run(Open); }
            if (e.Key == Key.S && hubPage == HubPage.Editor) { e.Handled = true; Run(Save); }
            if (e.Key == Key.F) { e.Handled = true; search.Focus(); search.SelectAll(); }
        }
    }
}


