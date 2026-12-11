using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Paragraph = System.Windows.Documents.Paragraph;
using BlockUIContainer = System.Windows.Documents.BlockUIContainer;
using RunText = System.Windows.Documents.Run;
using System.Windows.Threading;

namespace Cocorico
{
    sealed partial class App
    {
        static string PickerQuery(string text)
        {
            return text.Trim().TrimStart('$').Trim();
        }

        static int PickerRank(string query, string name, IEnumerable<Copy> copies)
        {
            if (query.Length == 0) return 0;
            CompareInfo comparison = CultureInfo.CurrentCulture.CompareInfo;
            const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
            if (comparison.Compare(name, query, options) == 0) return 0;
            string[] words = query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (comparison.IsPrefix(name, query, options)) return 1;
            if (words.All(word => comparison.IndexOf(name, word, options) >= 0)) return 2;
            if (copies.Any(copy => words.All(word => comparison.IndexOf(name + " " + copy.Description, word, options) >= 0))) return 3;
            if (copies.Any(copy => words.All(word => comparison.IndexOf(name + " " + copy.Text, word, options) >= 0))) return 4;
            return -1;
        }

        static bool InCodex(Copy copy)
        {
            return copy.Root != null && Same(copy.Root.Agent, "Codex");
        }

        static string Invocation(Copy copy)
        {
            string name = Manifest.Read(copy.Text).Name;
            return Manifest.ValidName(name) ? "$" + name : "";
        }

        void OpenQuickPicker()
        {
            if (scanning || copying) return;
            QuickPicker(command => Clipboard.SetText(command));
        }

        const string PreviewFile = "preview.png";

        static string PreviewPath(Copy copy)
        {
            string folder = Path.GetDirectoryName(copy.File);
            string assets = Path.Combine(folder, "assets");
            if (Library.IsLink(folder) || (Directory.Exists(assets) && Library.IsLink(assets)))
                throw new IOException("Abre la carpeta original de la skill para usar su vista previa.");
            string file = Path.Combine(assets, PreviewFile);
            if (File.Exists(file) && Library.IsLink(file)) throw new IOException("La imagen de vista previa es un enlace.");
            return file;
        }

        internal static BitmapImage LoadPreviewImage(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 1000;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
        }

        static void SavePreviewImage(Copy copy, string source)
        {
            if (Library.IsLink(source)) throw new IOException("Selecciona la imagen original.");
            var image = LoadPreviewImage(source);
            string destination = PreviewPath(copy);
            string directory = Path.GetDirectoryName(destination);
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, ".cocorico-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using (var stream = File.Open(temporary, FileMode.CreateNew)) encoder.Save(stream);
                if (File.Exists(destination))
                {
                    PreviewPath(copy);
                    File.Replace(temporary, destination, null);
                }
                else File.Move(temporary, destination);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        void QuickPicker(Action<string> copyCommand, string initial = null, string preferredFile = null)
        {
            if (mainPlayer != null) mainPlayer.Stop();
            if (mainSubtitle != null) mainSubtitle.Stop();
            var groups = All.GroupBy(copy => copy.Key, StringComparer.OrdinalIgnoreCase).ToList();
            var dialog = Panel("Buscar skills", 940, 660);
            dialog.MinWidth = 680;
            var layout = new DockPanel { Margin = new Thickness(20) };
            dialog.Content = layout;

            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 15) };
            DockPanel.SetDock(heading, Dock.Top);
            layout.Children.Add(heading);
            heading.Children.Add(new TextBlock { Text = "Buscar skills", FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = Ink });
            heading.Children.Add(new TextBlock { Text = "Escribe un nombre con $ o describe lo que necesitas.",
                Foreground = Muted, Margin = new Thickness(0, 4, 0, 9) });
            var query = new TextBox { FontSize = 16, MinHeight = 38, VerticalContentAlignment = VerticalAlignment.Center,
                Style = (Style)window.Resources["SearchField"] };
            AutomationProperties.SetName(query, "Buscar por nombre, descripción o contenido");
            heading.Children.Add(query);

            var footer = new DockPanel { Margin = new Thickness(0, 13, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(actions, Dock.Right);
            footer.Children.Add(actions);
            var install = new Button { Content = "Instalar en Codex…", Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };
            var copyButton = new Button { Content = "Copiar comando", Style = (Style)window.Resources["Primary"], ToolTip = "Enter" };
            var edit = new Button { Content = "Editar skill", Margin = new Thickness(0, 0, 8, 0) };
            actions.Children.Add(install);
            actions.Children.Add(edit);
            actions.Children.Add(copyButton);
            var shortcuts = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            foreach (string key in new[] { "↑ ↓", "Enter", "Esc" })
            {
                shortcuts.Children.Add(new Border { Background = Paint("#2D2B33"), BorderBrush = Paint("#4B4656"),
                    CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(6, 2, 6, 2),
                    Margin = new Thickness(0, 2, 5, 2), Child = new TextBlock { Text = key, Foreground = Muted, FontSize = 11 } });
                shortcuts.Children.Add(new TextBlock { Text = key == "Enter" ? "Copiar" : key == "Esc" ? "Cerrar" : "Navegar",
                    Foreground = Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 9, 0) });
            }
            footer.Children.Add(shortcuts);

            var columns = new Grid();
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 200 });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.65, GridUnitType.Star) });
            layout.Children.Add(columns);

            var results = new ListBox { Background = WorkspaceSurface, Padding = new Thickness(4),
                Foreground = Ink, BorderBrush = ThemeLine };
            ScrollViewer.SetHorizontalScrollBarVisibility(results, ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(results, "Resultados de skills");
            columns.Children.Add(results);

            var details = new DockPanel { Margin = new Thickness(13) };
            var card = new Border { Background = WorkspaceSurface, BorderBrush = ThemeLine,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = details };
            Grid.SetColumn(card, 2);
            columns.Children.Add(card);

            var summary = new StackPanel();
            DockPanel.SetDock(summary, Dock.Top);
            details.Children.Add(summary);
            var title = Label("");
            title.FontSize = 20;
            title.FontWeight = FontWeights.SemiBold;
            title.TextWrapping = TextWrapping.NoWrap;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            summary.Children.Add(title);
            var installed = Label("");
            installed.Foreground = Accent;
            installed.Margin = new Thickness(0, 5, 0, 8);
            summary.Children.Add(installed);
            var copies = CopySelector("Copia que se muestra en la vista previa", new List<Copy>());
            summary.Children.Add(copies);
            var addImage = new Button { Content = "Añadir vista previa…", HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 7) };
            summary.Children.Add(addImage);
            var commandLabel = Label("");
            commandLabel.Foreground = Accent;
            commandLabel.FontFamily = CodeFont;
            var commandRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 7) };
            commandRow.Children.Add(commandLabel);
            commandRow.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 4,4 L 11,4 11,12 4,12 Z M 2,10 L 1,10 1,1 8,1 8,2"),
                Stroke = Accent, StrokeThickness = 1.15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 0) });
            summary.Children.Add(commandRow);
            var tokenEstimate = new TextBlock { FontSize = 11, Margin = new Thickness(0, 0, 0, 6) };
            summary.Children.Add(tokenEstimate);
            var markdown = new FlowDocumentScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                IsToolBarVisible = false, Background = Brushes.Transparent };
            AutomationProperties.SetName(markdown, "Contenido de la vista previa");
            details.Children.Add(markdown);

            Copy toInstall = null;
            Copy toEdit = null;
            string copied = null;
            SubtitleDemo demo = null;
            PreviewPlayer player = null;
            Action renderPreview = () =>
            {
                if (demo != null) { demo.Stop(); demo = null; }
                if (player != null) { player.Stop(); player = null; }
                var row = results.SelectedItem as ListBoxItem;
                var selected = copies.SelectedItem as Copy;
                bool demoOnly = selected == null && Same(PickerQuery(query.Text), SubtitleDemo.SkillName);
                var available = row == null ? new List<Copy>() : (List<Copy>)row.Tag;
                bool codex = available.Any(InCodex);
                string invocation = selected == null ? "" : Invocation(selected);
                title.Text = demoOnly ? SubtitleDemo.SkillName : selected == null ?
                    (groups.Count == 0 ? "La biblioteca está vacía" : "Sin coincidencias") : selected.Key;
                var agents = available.Where(Installed).Select(item => item.Root.Agent)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                installed.Text = selected == null ? "" : agents.Length == 0 ? "Sin instalar" : String.Join(" · ", agents);
                if (demoOnly) installed.Text = "Skill no encontrada en la biblioteca";
                commandLabel.Text = invocation;
                commandLabel.ToolTip = invocation.Length == 0 ? null : invocation;
                commandRow.Visibility = invocation.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                tokenEstimate.Visibility = selected == null ? Visibility.Collapsed : Visibility.Visible;
                if (selected != null) ShowTokens(tokenEstimate, selected.Description, selected.Text);
                copies.ToolTip = selected == null ? null : selected.File;
                copies.Visibility = selected == null ? Visibility.Collapsed : Visibility.Visible;
                copyButton.IsEnabled = invocation.Length != 0;
                edit.IsEnabled = selected != null;
                addImage.Visibility = selected == null ? Visibility.Collapsed : Visibility.Visible;
                addImage.Content = "Añadir vista previa…";
                install.Visibility = invocation.Length != 0 && !codex ? Visibility.Visible : Visibility.Collapsed;
                if (selected == null && !demoOnly) { markdown.Document = null; return; }
                string body = selected == null ? "" : Manifest.Read(selected.Text).Body;
                bool truncated = body.Length > 4800;
                if (truncated)
                {
                    int end = body.LastIndexOf('\n', 4800);
                    body = body.Substring(0, end > 3600 ? end : 4800) + "\n\n…";
                }
                var document = Markdown.Render(body);
                document.PagePadding = new Thickness(1, 1, 7, 6);
                var description = new Paragraph(new RunText(selected == null ? "" : selected.Description))
                    { Foreground = Ink, Margin = new Thickness(0, 5, 0, 12) };
                if (document.Blocks.FirstBlock == null) document.Blocks.Add(description);
                else document.Blocks.InsertBefore(document.Blocks.FirstBlock, description);
                if (demoOnly || Same(selected.Key, SubtitleDemo.SkillName))
                {
                    demo = new SubtitleDemo();
                    document.Blocks.InsertBefore(description, new BlockUIContainer(demo));
                    demo.Play();
                }
                else
                {
                    bool staticImage = false;
                    try
                    {
                        string path = PreviewPath(selected);
                        if (File.Exists(path))
                        {
                            addImage.Content = "Cambiar vista previa…";
                            var example = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                            example.Children.Add(new TextBlock { Text = "Resultado de ejemplo", Foreground = Muted, FontSize = 13 });
                            var image = new Image { Source = LoadPreviewImage(path), Height = 255, Stretch = Stretch.Uniform,
                                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 5, 0, 0) };
                            AutomationProperties.SetName(image, "Imagen de ejemplo de la skill");
                            example.Children.Add(image);
                            document.Blocks.InsertBefore(description, new BlockUIContainer(example));
                            staticImage = true;
                        }
                    }
                    catch (Exception error) { LogError(library.Data, error); }
                    if (!staticImage)
                    {
                        player = CreatePlayer(selected);
                        document.Blocks.InsertBefore(description, new BlockUIContainer(player));
                    }
                }
                markdown.Document = document;
                if (player != null) player.Play();
            };

            results.SelectionChanged += (sender, args) =>
            {
                var row = results.SelectedItem as ListBoxItem;
                var available = row == null ? new List<Copy>() : (List<Copy>)row.Tag;
                copies.ItemsSource = available;
                copies.SelectedIndex = available.Count == 0 ? -1 : 0;
                if (available.Count == 0) renderPreview();
            };
            copies.SelectionChanged += (sender, args) => renderPreview();
            Action renderResults = () =>
            {
                string value = PickerQuery(query.Text);
                if (Same(value, SubtitleDemo.SkillName) && !groups.Any(group => Same(group.Key, SubtitleDemo.SkillName)))
                {
                    results.Items.Clear();
                    renderPreview();
                    return;
                }
                var ranked = groups.Select(group => new { Group = group, Rank = PickerRank(value, group.Key, group) })
                    .Where(item => item.Rank >= 0).OrderBy(item => item.Rank).ThenBy(item => item.Group.Key);
                results.Items.Clear();
                foreach (var item in ranked)
                {
                    var available = DistinctCopies(item.Group).OrderByDescending(copy => Same(copy.File, preferredFile))
                        .ThenByDescending(InCodex).ThenBy(copy => copy.Label)
                        .ThenBy(copy => copy.File).ToList();
                    var row = new ListBoxItem { Content = new TextBlock { Text = item.Group.Key,
                        FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                        ToolTip = item.Group.Key, Tag = available };
                    results.Items.Add(row);
                }
                results.SelectedIndex = results.Items.Count == 0 ? -1 : 0;
                if (results.SelectedIndex < 0) renderPreview();
            };
            query.TextChanged += (sender, args) => renderResults();

            Action copySelected = () =>
            {
                var selected = copies.SelectedItem as Copy;
                if (selected == null) return;
                string command = Invocation(selected);
                if (command.Length == 0) return;
                copyCommand(command);
                copied = command;
                dialog.DialogResult = true;
            };
            copyButton.Click += (sender, args) => Run(copySelected);
            edit.Click += (sender, args) => { toEdit = copies.SelectedItem as Copy; dialog.DialogResult = true; };
            addImage.Click += (sender, args) => Run(() =>
            {
                var selected = copies.SelectedItem as Copy;
                if (selected != null && ChoosePreviewImage(selected, dialog)) renderPreview();
            });
            install.Click += (sender, args) => { toInstall = copies.SelectedItem as Copy; dialog.DialogResult = true; };
            dialog.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key == Key.Escape) { args.Handled = true; dialog.Close(); }
                if (args.Key == Key.Enter && (query.IsKeyboardFocusWithin || results.IsKeyboardFocusWithin))
                { args.Handled = true; Run(copySelected); }
                if (query.IsKeyboardFocusWithin && (args.Key == Key.Down || args.Key == Key.Up) && results.Items.Count > 0)
                {
                    args.Handled = true;
                    int next = results.SelectedIndex + (args.Key == Key.Down ? 1 : -1);
                    results.SelectedIndex = Math.Max(0, Math.Min(next, results.Items.Count - 1));
                    results.ScrollIntoView(results.SelectedItem);
                }
            };

            query.Text = initial ?? "";
            if (query.Text.Length == 0) renderResults();
            dialog.Loaded += (sender, args) => dialog.Dispatcher.BeginInvoke(DispatcherPriority.Input,
                new Action(() => Keyboard.Focus(query)));
            var content = window.Content as UIElement;
            var layer = content == null ? null : System.Windows.Documents.AdornerLayer.GetAdornerLayer(content);
            var dim = layer == null ? null : new PickerShade(content);
            if (dim != null)
            {
                layer.Add(dim);
                Animate(dim, 0, .45);
            }
            try { ShowPanel(dialog); }
            finally
            {
                if (demo != null) demo.Stop();
                if (player != null) player.Stop();
                if (dim != null) layer.Remove(dim);
            }
            if (copied != null) { RememberSkill(copied.Substring(1)); Status("Comando copiado · " + copied); }
            if (toEdit != null) EditPickerCopy(toEdit);
            if (toInstall != null && EditPickerCopy(toInstall))
            {
                Install(library.Roots().First(root => root.Agent == "Codex" && root.Scope == "Usuario"));
            }
        }

        bool ChoosePreviewImage(Copy selected, Window owner)
        {
            if (active != null && Same(active.File, selected.File) && attachments.ContainsKey(Path.Combine("assets", PreviewFile)))
                throw new IOException("Guarda o quita el archivo de vista previa pendiente antes de cambiarlo.");
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "Elegir imagen de ejemplo",
                Filter = "Imágenes PNG o JPEG|*.png;*.jpg;*.jpeg", CheckFileExists = true };
            if (picker.ShowDialog(owner) != true) return false;
            string path = PreviewPath(selected);
            if (File.Exists(path) && MessageBox.Show(owner, "¿Reemplazar la imagen en esta copia de la skill?",
                "Cambiar vista previa", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return false;
            SavePreviewImage(selected, picker.FileName);
            return true;
        }

        sealed class PickerShade : System.Windows.Documents.Adorner
        {
            static readonly Brush Shade = Paint("#A509090D");
            public PickerShade(UIElement content) : base(content) { IsHitTestVisible = false; }
            protected override void OnRender(DrawingContext drawing)
            {
                drawing.DrawRectangle(Shade, null, new Rect(AdornedElement.RenderSize));
            }
        }
    }
}
