using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FlowDocument = System.Windows.Documents.FlowDocument;
using Paragraph = System.Windows.Documents.Paragraph;
using RunText = System.Windows.Documents.Run;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ellipse = System.Windows.Shapes.Ellipse;
using System.Xml.Linq;
using Forms = System.Windows.Forms;

namespace Cocorico
{
    sealed partial class App
    {
        string SettingsPath { get { return Path.Combine(library.Data, "settings.xml"); } }

        void LoadSettings()
        {
            if (!File.Exists(SettingsPath)) return;
            try
            {
                XElement settings = XElement.Load(SettingsPath);
                string project = (string)settings.Attribute("project") ?? "";
                if (Directory.Exists(project)) library.Project = project;
                double width = (double?)settings.Attribute("sidebarWidth") ?? 274;
                var sidebar = (ColumnDefinition)window.FindName("SidebarColumn");
                if (width >= sidebar.MinWidth && width <= sidebar.MaxWidth) sidebar.Width = new GridLength(width);
                updateAtStartup = (bool?)settings.Attribute("updateAtStartup") ?? true;
                profileCodex = (bool?)settings.Attribute("profileCodex") ?? true;
                profileClaude = (bool?)settings.Attribute("profileClaude") ?? true;
                filter.Tag = (string)settings.Attribute("filter");
                int order = (int?)settings.Attribute("sort") ?? 0;
                if (order >= 0 && order < sort.Items.Count) sort.SelectedIndex = order;
                foreach (var item in settings.Elements("agent"))
                {
                    string name = (string)item.Attribute("name"), folder = (string)item.Attribute("folder");
                    if (!String.IsNullOrWhiteSpace(name) && !String.IsNullOrWhiteSpace(folder))
                        library.Custom.Add(new SkillRoot(name, "Personalizada", folder));
                }
            }
            catch (Exception error)
            {
                LogError(library.Data, error);
                Status("Preferencias no disponibles · Registro: " + LogPath(library.Data));
            }
        }

        void SaveSettings()
        {
            var settings = new XElement("settings", new XAttribute("project", library.Project),
                new XAttribute("updateAtStartup", updateAtStartup), new XAttribute("profileCodex", profileCodex),
                new XAttribute("profileClaude", profileClaude),
                new XAttribute("sidebarWidth", ((ColumnDefinition)window.FindName("SidebarColumn")).Width.Value),
                new XAttribute("filter", filter.SelectedItem ?? "Todos"), new XAttribute("sort", sort.SelectedIndex),
                library.Custom.Select(r => new XElement("agent", new XAttribute("name", r.Agent), new XAttribute("folder", r.Folder))));
            Library.Save(SettingsPath, settings.ToString());
        }

        sealed class FolderOwner : Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            public FolderOwner(Window window) { Handle = new WindowInteropHelper(window).Handle; }
        }

        string PickFolder(Window owner, string description, string start)
        {
            using (var dialog = new Forms.FolderBrowserDialog { Description = description, SelectedPath = start })
                return dialog.ShowDialog(new FolderOwner(owner)) == Forms.DialogResult.OK ? dialog.SelectedPath : null;
        }

        void ProjectMenu()
        {
            var menu = Menu("Project");
            Option(menu, "Abrir carpeta de proyecto…", () =>
            {
                string folder = PickFolder(window, "Selecciona la carpeta raíz del proyecto", library.Project);
                if (folder != null) SetProject(folder);
            });
            if (library.Project.Length != 0) Option(menu, "Cerrar proyecto", () => SetProject(""));
            Option(menu, "Perfiles…", ProjectProfiles);
            menu.IsOpen = true;
        }

        void SetProject(string folder)
        {
            if (!CanLeave()) return;
            Show(null);
            library.Project = folder;
            SaveSettings();
            Refresh();
        }

        void Agents()
        {
            var dialog = new Window { Owner = window, Title = "Carpetas de agentes", FontFamily = window.FontFamily,
                FontSize = 14, Foreground = Ink, Background = WindowSurface, Width = 650, Height = 455,
                MinWidth = 500, MinHeight = 390, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            DarkCaptions.Attach(dialog);
            foreach (System.Collections.DictionaryEntry resource in window.Resources) dialog.Resources.Add(resource.Key, resource.Value);
            var layout = new DockPanel { Margin = new Thickness(20) };
            dialog.Content = layout;
            var title = new TextBlock { Text = "Carpetas de agentes", FontSize = 22, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 13) };
            DockPanel.SetDock(title, Dock.Top);
            layout.Children.Add(title);
            var bottom = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            DockPanel.SetDock(bottom, Dock.Bottom);
            layout.Children.Add(bottom);
            AddSettingsToggles(bottom);
            bottom.Children.Add(new TextBlock { Text = "Nombre del agente adicional", Foreground = Muted, FontSize = 12 });
            var name = new TextBox { Margin = new Thickness(0, 4, 0, 9), Height = 31, MaxLength = 60, Padding = new Thickness(6, 4, 6, 4) };
            AutomationProperties.SetName(name, "Nombre del agente adicional");
            bottom.Children.Add(name);
            var buttons = new DockPanel();
            bottom.Children.Add(buttons);
            var close = new Button { Content = "Cerrar", IsCancel = true };
            DockPanel.SetDock(close, Dock.Right);
            buttons.Children.Add(close);
            var edits = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(edits);
            var add = new Button { Content = "Vincular carpeta…", IsEnabled = false };
            var remove = new Button { Content = "Desvincular", IsEnabled = false, Margin = new Thickness(7, 0, 0, 0) };
            edits.Children.Add(add);
            edits.Children.Add(remove);
            var list = new ListBox { Background = WorkspaceSurface, Foreground = Ink, BorderBrush = Paint("#504E59"), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(list, "Carpetas de agentes configuradas");
            layout.Children.Add(list);

            Action render = () =>
            {
                list.Items.Clear();
                foreach (SkillRoot root in library.Roots().Where(r => r.Agent != Library.Local))
                {
                    var row = new StackPanel { Margin = new Thickness(5) };
                    row.Children.Add(new TextBlock { Text = root.Label, FontWeight = FontWeights.SemiBold });
                    row.Children.Add(new TextBlock { Text = root.Folder, TextTrimming = TextTrimming.CharacterEllipsis,
                        Foreground = Muted, FontSize = 12 });
                    list.Items.Add(new ListBoxItem { Tag = root, Content = row, ToolTip = root.Folder });
                }
            };
            name.TextChanged += (s, e) => add.IsEnabled = name.Text.Trim().Length > 0;
            list.SelectionChanged += (s, e) =>
            {
                var item = list.SelectedItem as ListBoxItem;
                remove.IsEnabled = item != null && library.Custom.Contains((SkillRoot)item.Tag);
            };
            add.Click += (s, e) => Run(() =>
            {
                string agent = name.Text.Trim();
                if (Same(agent, Library.Local) || Same(agent, "Todos") || Same(agent, "Sin instalar") ||
                    Same(agent, "Favoritas") || Same(agent, "Con avisos") || Same(agent, "Recientes"))
                    throw new IOException("Escribe el nombre del agente.");
                string folder = PickFolder(dialog, "Selecciona la carpeta de skills del agente", library.Home);
                if (folder == null) return;
                var root = new SkillRoot(agent, "Personalizada", folder);
                if (library.Roots().Any(r => Same(r.Agent, root.Agent) && Same(r.Folder, root.Folder)))
                    throw new IOException("Esa carpeta ya está vinculada para este agente.");
                library.Custom.Add(root);
                SaveSettings();
                Refresh();
                name.Clear();
                render();
            });
            remove.Click += (s, e) => Run(() =>
            {
                library.Custom.Remove((SkillRoot)((ListBoxItem)list.SelectedItem).Tag);
                SaveSettings();
                Refresh();
                render();
            });
            render();
            dialog.ShowDialog();
        }

        sealed class PackageReview
        {
            public string Source, SourceHash, Destinations, Action;
            public string[] Files;
            public bool Replacing;
            public Func<string> Commit;

            public void CheckSource()
            {
                if (Source != null && Library.Fingerprint(Path.GetDirectoryName(Source)) != SourceHash)
                    throw new IOException("El paquete de origen cambió. Vuelve a abrirlo antes de continuar.");
            }
        }

        static PackageReview PlanPackage(string source, IEnumerable<string> attachments, string destinations,
            bool replacing, string action)
        {
            return new PackageReview { Source = source,
                SourceHash = source == null ? null : Library.Fingerprint(Path.GetDirectoryName(source)),
                Files = Library.PackageFiles(source, attachments), Destinations = destinations, Replacing = replacing,
                Action = action };
        }

        void LogPackageError(Exception error) { LogError(library.Data, error); }

        void PackageJob(string progress, Func<PackageReview> prepare, Action onSuccess, Action cleanup = null)
        {
            if (scanning || copying) { if (cleanup != null) cleanup(); return; }
            copying = true;
            EnableActions();
            Status(progress);
            Action<Exception> fail = error =>
            {
                if (cleanup != null) cleanup();
                FinishPackage("No se pudo completar la acción · Registro: " + LogPath(library.Data), true);
                Report(error);
            };
            Work(prepare, review =>
            {
                bool agreed;
                try { agreed = ConfirmPackage(review); }
                catch (Exception error) { fail(error); return; }
                if (!agreed) { if (cleanup != null) cleanup(); FinishPackage("Operación cancelada.", false); return; }
                Status(progress);
                Work(review.Commit, result =>
                {
                    try { if (onSuccess != null) onSuccess(); }
                    finally { if (cleanup != null) cleanup(); FinishPackage(result, true); }
                }, fail);
            }, fail);
        }

        string packageNotice;

        void FinishPackage(string notice, bool rescan)
        {
            copying = false;
            EnableActions();
            if (notice != null) Status(notice);
            if (rescan || scanQueued)
            {
                packageNotice = notice;
                Refresh();
            }
        }

        Window Panel(string title, double width, double height)
        {
            var dialog = new Window { Title = title, Owner = window, Width = width, Height = height,
                MinWidth = Math.Min(width, 480), MinHeight = 320, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                FontFamily = window.FontFamily, FontSize = 14, Background = WindowSurface, Foreground = Ink };
            DarkCaptions.Attach(dialog);
            foreach (System.Collections.DictionaryEntry resource in window.Resources)
                dialog.Resources.Add(resource.Key, resource.Value);
            return dialog;
        }

        bool ShowPanel(Window dialog)
        {
            showingPackageDialog = true;
            try { return dialog.ShowDialog() == true; }
            finally
            {
                showingPackageDialog = false;
                if (scanQueued)
                    window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (scanQueued && !copying && !closing) Run(Refresh);
                    }));
            }
        }

        static TextBlock Label(string text)
        {
            return new TextBlock { Text = text, Foreground = Ink, TextWrapping = TextWrapping.Wrap };
        }

        FrameworkElement PanelActions(Window dialog, Action confirm, string label)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(new Button { Content = "Cancelar", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
            var accept = new Button { Content = label, Style = (Style)window.Resources["Primary"] };
            accept.Click += (s, e) => confirm();
            buttons.Children.Add(accept);
            return buttons;
        }

        bool ConfirmPackage(PackageReview review)
        {
            Window dialog = Panel("Confirmar destino", 640, 580);
            var layout = new DockPanel { Margin = new Thickness(20) };
            dialog.Content = layout;
            FrameworkElement buttons = PanelActions(dialog, () => dialog.DialogResult = true, review.Action);
            DockPanel.SetDock(buttons, Dock.Bottom);
            layout.Children.Add(buttons);
            var area = new StackPanel();
            layout.Children.Add(new ScrollViewer { Content = area, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            area.Children.Add(new TextBlock { Text = "Destino", Foreground = Ink, FontSize = 21, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8) });
            area.Children.Add(Label(review.Destinations));
            if (review.Replacing) area.Children.Add(new TextBlock { Text = "Cada copia reemplazada se conservará como respaldo.",
                Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });

            if (review.Files.Any(Library.IsScript))
            {
                var warning = Label("Este paquete incluye scripts o ejecutables que el agente podría ejecutar. Revísalos antes de continuar.");
                warning.Foreground = Paint("#FFBA9E");
                warning.FontWeight = FontWeights.SemiBold;
                area.Children.Add(new Border { Background = Paint("#3B272D"), BorderBrush = Paint("#86574F"),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10),
                    Margin = new Thickness(0, 14, 0, 0), Child = warning });
            }
            area.Children.Add(new TextBlock { Text = "Archivos del paquete", FontWeight = FontWeights.SemiBold,
                Foreground = Ink, Margin = new Thickness(0, 15, 0, 5) });
            foreach (string file in review.Files.OrderByDescending(Library.IsScript).Take(15))
            {
                TextBlock entry = Label(file);
                entry.FontFamily = CodeFont;
                entry.FontSize = 13;
                if (Library.IsScript(file)) entry.Foreground = Paint("#FFBA9E");
                area.Children.Add(entry);
            }
            if (review.Files.Length > 15) area.Children.Add(Label("… y " + (review.Files.Length - 15) + " más"));
            return ShowPanel(dialog);
        }

        static List<Copy> DistinctCopies(IEnumerable<Copy> copies)
        {
            return copies.GroupBy(copy => copy.File, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToList();
        }

        void CompareCopies()
        {
            List<Copy> copies = DistinctCopies(Versions(active.Key));
            if (copies.Select(copy => copy.Text).Distinct().Count() < 2) return;
            Copy chosen = ShowComparison(copies, active, null);
            if (chosen == null) return;
            if (Dirty) throw new IOException("Guarda los cambios del editor antes de sincronizar las copias.");
            var targets = copies.Where(copy => !Same(copy.File, chosen.File) && copy.Text != chosen.Text).ToList();
            if (targets.Count == 0) { Status("Todas las copias ya coinciden."); return; }
            PackageJob("Sincronizando…", () => PlanSync(chosen, targets), null);
        }

        Copy ShowComparison(List<Copy> copies, Copy firstCopy, Copy downloaded, string compareAction = null, string firstTitle = "Copia A", string secondTitle = "Copia B")
        {
            var dialog = Panel("Comparar copias · " + firstCopy.Key, 1040, 650);
            var layout = new DockPanel { Margin = new Thickness(18) };
            dialog.Content = layout;
            var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            Copy chosen = null;
            ComboBox left = CopySelector("Copia A", copies), right = CopySelector("Copia B", copies);
            var source = new ComboBox { Width = 110, ItemsSource = new[] { "Copia A", "Copia B" }, SelectedIndex = 0,
                VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(source, "Versión para sincronizar");
            var buttons = PanelActions(dialog, () =>
            {
                chosen = downloaded ?? (Copy)(source.SelectedIndex == 0 ? left.SelectedItem : right.SelectedItem);
                if (chosen != null) dialog.DialogResult = true;
            }, compareAction ?? (downloaded == null ? "Usar esta versión en todas las copias" : "Revisar instalación de la descarga"));
            DockPanel.SetDock(buttons, Dock.Right);
            footer.Children.Add(buttons);
            if (downloaded == null)
                footer.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom,
                    Children = { source } });
            var pair = new Grid();
            pair.ColumnDefinitions.Add(new ColumnDefinition());
            pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            pair.ColumnDefinitions.Add(new ColumnDefinition());
            layout.Children.Add(pair);
            RichTextBox leftText = DiffBox(), rightText = DiffBox();
            AddDiffSide(pair, 0, firstTitle, left, leftText);
            AddDiffSide(pair, 2, secondTitle, right, rightText);
            Action display = () =>
            {
                var a = (Copy)left.SelectedItem;
                var b = (Copy)right.SelectedItem;
                if (a == null || b == null) return;
                left.ToolTip = a.File;
                right.ToolTip = b.File;
                string[] first = Lines(a.Text), second = Lines(b.Text);
                if (downloaded != null)
                {
                    first = LimitComparison(first);
                    second = LimitComparison(second);
                }
                var matchedA = new bool[first.Length];
                var matchedB = new bool[second.Length];
                MatchLines(first, 0, first.Length, second, 0, second.Length, matchedA, matchedB);
                leftText.Document = DiffDocument(first, matchedA);
                rightText.Document = DiffDocument(second, matchedB);
            };
            left.SelectedIndex = Math.Max(0, copies.FindIndex(copy => Same(copy.File, firstCopy.File)));
            right.SelectedIndex = downloaded == null ? copies.FindIndex(copy => copy.Text != ((Copy)left.SelectedItem).Text)
                : copies.IndexOf(downloaded);
            if (downloaded != null) { left.IsEnabled = false; right.IsEnabled = false; }
            left.SelectionChanged += (s, e) => Run(display);
            right.SelectionChanged += (s, e) => Run(display);
            display();
            return ShowPanel(dialog) ? chosen : null;
        }

        static string[] LimitComparison(string[] lines)
        {
            if (lines.Length <= 1000 && lines.All(line => line.Length <= 1000)) return lines;
            return lines.Take(1000).Select(line => line.Length <= 1000 ? line : line.Substring(0, 1000) + "…")
                .Concat(new[] { "… Vista previa recortada" }).ToArray();
        }

        PackageReview PlanSync(Copy source, List<Copy> targets)
        {
            EnsureCurrent(source.File, source.Text);
            var expected = targets.Select(copy =>
            {
                EnsureCurrent(copy.File, copy.Text);
                string fingerprint = Library.Fingerprint(Path.GetDirectoryName(copy.File));
                EnsureCurrent(copy.File, copy.Text);
                return fingerprint;
            }).ToArray();
            var review = PlanPackage(source.File, new string[0], String.Join("\n\n", targets.Select(copy =>
                copy.Label + "\n" + Path.GetDirectoryName(copy.File))), true, "Sincronizar");
            EnsureCurrent(source.File, source.Text);
            review.Commit = () =>
            {
                review.CheckSource();
                for (int i = 0; i < targets.Count; i++)
                    if (Library.Fingerprint(Path.GetDirectoryName(targets[i].File)) != expected[i])
                        throw new IOException("Un destino cambió. Actualiza la biblioteca y vuelve a comparar.");
                int done = 0;
                try
                {
                    for (; done < targets.Count; done++)
                    {
                        review.CheckSource();
                        Library.Install(source.File, source.Text, targets[done], expected[done], LogPackageError);
                    }
                }
                catch (Exception error)
                {
                    throw new IOException("Copias sincronizadas antes de detenerse: " + done + " de " + targets.Count +
                        ". " + error.Message, error);
                }
                return "Copias sincronizadas · " + done;
            };
            return review;
        }

        ComboBox CopySelector(string label, List<Copy> copies)
        {
            var selector = new ComboBox { ItemsSource = copies, Margin = new Thickness(0, 5, 0, 9) };
            var content = new FrameworkElementFactory(typeof(TextBlock));
            content.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Label"));
            content.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("File"));
            selector.ItemTemplate = new DataTemplate { VisualTree = content };
            AutomationProperties.SetName(selector, label);
            return selector;
        }

        static RichTextBox DiffBox()
        {
            return new RichTextBox { IsReadOnly = true, Background = WorkspaceSurface, Foreground = Ink,
                BorderBrush = Paint("#504E59"), FontFamily = CodeFont, FontSize = 13,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        static void AddDiffSide(Grid pair, int column, string label, ComboBox selector, RichTextBox text)
        {
            var side = new DockPanel();
            Grid.SetColumn(side, column);
            pair.Children.Add(side);
            var heading = Label(label);
            heading.FontWeight = FontWeights.SemiBold;
            DockPanel.SetDock(heading, Dock.Top);
            side.Children.Add(heading);
            DockPanel.SetDock(selector, Dock.Top);
            side.Children.Add(selector);
            AutomationProperties.SetName(text, label + " · líneas resaltadas con cambios");
            side.Children.Add(text);
        }

        static string[] Lines(string text) { return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'); }

        static int[] LcsScores(string[] a, int startA, int endA, string[] b, int startB, int endB, bool reverse)
        {
            int columns = endB - startB;
            var row = new int[columns + 1];
            for (int i = 0; i < endA - startA; i++)
            {
                int diagonal = 0;
                string current = a[reverse ? endA - 1 - i : startA + i];
                for (int j = 1; j <= columns; j++)
                {
                    int prior = row[j];
                    row[j] = current == b[reverse ? endB - j : startB + j - 1]
                        ? diagonal + 1 : Math.Max(row[j - 1], prior);
                    diagonal = prior;
                }
            }
            return row;
        }

        static void MatchLines(string[] a, int startA, int endA, string[] b, int startB, int endB,
            bool[] matchedA, bool[] matchedB)
        {
            while (startA < endA && startB < endB && a[startA] == b[startB])
            { matchedA[startA++] = true; matchedB[startB++] = true; }
            while (startA < endA && startB < endB && a[endA - 1] == b[endB - 1])
            { matchedA[--endA] = true; matchedB[--endB] = true; }
            if (startA == endA || startB == endB) return;
            if (endA - startA == 1)
            {
                for (int j = startB; j < endB; j++)
                    if (a[startA] == b[j]) { matchedA[startA] = matchedB[j] = true; break; }
                return;
            }
            // Divide el LCS en dos y conserva una fila de puntuaciones por mitad.
            int middle = startA + (endA - startA) / 2;
            int[] left = LcsScores(a, startA, middle, b, startB, endB, false);
            int[] right = LcsScores(a, middle, endA, b, startB, endB, true);
            int split = 0, best = -1;
            for (int j = 0; j < left.Length; j++)
            {
                int score = left[j] + right[right.Length - 1 - j];
                if (score > best) { split = j; best = score; }
            }
            if (best == 0) return;
            MatchLines(a, startA, middle, b, startB, startB + split, matchedA, matchedB);
            MatchLines(a, middle, endA, b, startB + split, endB, matchedA, matchedB);
        }

        static FlowDocument DiffDocument(string[] lines, bool[] matched)
        {
            var document = new FlowDocument { PagePadding = new Thickness(8), FontFamily = CodeFont,
                Foreground = Ink, FontSize = 13 };
            for (int index = 0; index < lines.Length; index++)
            {
                var row = new Paragraph { Margin = new Thickness(0) };
                row.Inlines.Add(new RunText((index + 1).ToString().PadLeft(4) + "  ") { Foreground = Muted });
                row.Inlines.Add(new RunText(lines[index]));
                if (!matched[index]) row.Background = Soft;
                document.Blocks.Add(row);
            }
            return document;
        }

        void History()
        {
            Copy destination = active;
            string folder = Path.GetDirectoryName(destination.File);
            Window dialog = Panel("Historial · " + destination.Key, 680, 435);
            var layout = new DockPanel { Margin = new Thickness(18) };
            dialog.Content = layout;
            var heading = Label(destination.Label + "\n" + folder);
            heading.Margin = new Thickness(0, 0, 0, 11);
            DockPanel.SetDock(heading, Dock.Top);
            layout.Children.Add(heading);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            layout.Children.Add(buttons);
            var backups = new ListBox { Background = WorkspaceSurface, Foreground = Ink, BorderBrush = Paint("#504E59") };
            AutomationProperties.SetName(backups, "Respaldos de la copia activa");
            var available = Library.Backups(folder);
            foreach (DirectoryInfo backup in available)
            {
                var row = new StackPanel();
                row.Children.Add(new TextBlock { Text = backup.CreationTime.ToString("g"), FontWeight = FontWeights.SemiBold });
                row.Children.Add(new TextBlock { Text = backup.Name, Foreground = Muted, FontSize = 12 });
                backups.Items.Add(new ListBoxItem { Content = row, Tag = backup, ToolTip = backup.FullName });
            }
            if (available.Count == 0) layout.Children.Add(Label("Todavía no hay respaldos para esta copia."));
            else layout.Children.Add(backups);
            var restore = new Button { Content = "Restaurar", Style = (Style)window.Resources["Primary"], IsEnabled = false };
            var open = new Button { Content = "Abrir carpeta", Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
            buttons.Children.Add(new Button { Content = "Cerrar", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
            buttons.Children.Add(open);
            buttons.Children.Add(restore);
            backups.SelectionChanged += (s, e) => open.IsEnabled = restore.IsEnabled = backups.SelectedItem != null;
            DirectoryInfo selected = null;
            open.Click += (s, e) => Run(() =>
            {
                var backup = (DirectoryInfo)((ListBoxItem)backups.SelectedItem).Tag;
                System.Diagnostics.Process.Start("explorer.exe", "\"" + backup.FullName + "\"");
            });
            restore.Click += (s, e) =>
            {
                selected = (DirectoryInfo)((ListBoxItem)backups.SelectedItem).Tag;
                dialog.DialogResult = true;
            };
            if (available.Count > 0) backups.SelectedIndex = 0;
            if (!ShowPanel(dialog) || selected == null) return;
            if (Dirty) throw new IOException("Guarda los cambios del editor antes de restaurar.");
            PackageJob("Restaurando…", () =>
            {
                EnsureCurrent(destination.File, destination.Text);
                string expected = Library.Fingerprint(folder);
                EnsureCurrent(destination.File, destination.Text);
                if (!Library.Backups(folder).Any(backup => Same(backup.FullName, selected.FullName)))
                    throw new IOException("Ese respaldo ya no está disponible.");
                var review = PlanPackage(Path.Combine(selected.FullName, "SKILL.md"), new string[0],
                    destination.Label + "\n" + folder, true, "Restaurar");
                review.Commit = () =>
                {
                    review.CheckSource();
                    Library.Restore(selected.FullName, destination, expected, LogPackageError);
                    return "Respaldo restaurado · " + folder;
                };
                return review;
            }, null);
        }


        static double Number(XElement element, string attribute)
        {
            return Double.Parse((string)element.Attribute(attribute), CultureInfo.InvariantCulture);
        }

        static Canvas Rooster()
        {
            var canvas = new Canvas { Width = 300, Height = 260 };
            XElement logo;
            using (Stream stream = Assets.GetManifestResourceStream("rooster.svg")) logo = XElement.Load(stream);
            foreach (XElement element in logo.Elements())
            {
                string fill = (string)element.Attribute("fill");
                if (element.Name.LocalName == "path")
                {
                    var path = new System.Windows.Shapes.Path { Data = Geometry.Parse((string)element.Attribute("d")) };
                    if (fill != "none") path.Fill = Paint(fill);
                    if (element.Attribute("stroke") != null)
                    {
                        path.Stroke = Paint((string)element.Attribute("stroke"));
                        path.StrokeThickness = Number(element, "stroke-width");
                        path.StrokeStartLineCap = path.StrokeEndLineCap = PenLineCap.Round;
                    }
                    canvas.Children.Add(path);
                }
                else
                {
                    bool circle = element.Name.LocalName == "circle";
                    double rx = Number(element, circle ? "r" : "rx"), ry = circle ? rx : Number(element, "ry");
                    var shape = new Ellipse { Width = rx * 2, Height = ry * 2, Fill = Paint(fill) };
                    Canvas.SetLeft(shape, Number(element, "cx") - rx);
                    Canvas.SetTop(shape, Number(element, "cy") - ry);
                    canvas.Children.Add(shape);
                }
            }
            return canvas;
        }

        static BitmapSource LogoBitmap(int size)
        {
            var logo = new Viewbox { Child = Rooster() };
            logo.Measure(new Size(size, size));
            logo.Arrange(new Rect(0, 0, size, size));
            logo.UpdateLayout();
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(logo);
            return bitmap;
        }

        [STAThread]
        static int Main(string[] args)
        {
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cocorico MD");
            var captions = new DarkCaptions();
            try
            {
#if VERIFY
                if (args.Length == 1 && args[0] == "--verify-agent-child") { System.Threading.Thread.Sleep(20000); return 0; }
                if (args.Length == 2 && args[0] == "--logo") { Png(LogoBitmap(256), args[1]); return 0; }
                if (args.Length > 0 && (args[0] == "-a" || args[0] == "--print"))
                    return VerifyAgentProcess(args);
#endif
                var wpf = new Application();
#if VERIFY
                if (args.Length == 2 && args[0] == "--verify")
                {
                    data = Path.Combine(args[1], "data");
                    Verify(args[1]);
                    return 0;
                }
#endif
                var app = new App(new Library(data, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
                if (args.Length == 1) app.window.Loaded += (s, e) => app.Run(() => app.OpenOrImport(args[0]));
                return wpf.Run(app.window);
            }
            catch (Exception error)
            {
                LogError(data, error);
#if VERIFY
                if (args.Length == 2 && args[0] == "--verify")
                    File.WriteAllText(Path.Combine(args[1], "failure.txt"), error.ToString());
                else if (args.Length == 2 && args[0] == "--logo")
                    File.WriteAllText(args[1] + ".error.txt", error.ToString());
                else
#endif
                    MessageBox.Show(error.Message + "\n\nRegistro: " + LogPath(data),
                        "Cocorico MD", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
            finally { captions.Dispose(); }
        }

    }
}

