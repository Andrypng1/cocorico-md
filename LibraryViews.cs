using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace Cocorico
{
    public sealed class LibraryTableRow
    {
        public string Name { get; set; }
        public string Agents { get; set; }
        public LibraryAgentBadge[] AgentBadges { get; set; }
        public int Warnings { get; set; }
        public DateTime Modified { get; set; }
        public int Size { get; set; }
    }

    public sealed class LibraryAgentBadge
    {
        public string Name { get; set; }
        public string Icon { get; set; }
        public Brush Color { get; set; }
        public Geometry Mark { get; set; }
        public Visibility MarkVisibility { get { return Mark == null ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility TextVisibility { get { return Mark == null ? Visibility.Visible : Visibility.Collapsed; } }
    }

    sealed partial class App
    {
        static readonly Geometry ChatGptMark = MakeChatGptMark();

        static Geometry MakeChatGptMark()
        {
            var mark = new GeometryGroup();
            for (int arm = 0; arm < 6; arm++)
            {
                var ribbon = Geometry.Parse("M 12,3 C 8,1 4,4 4,8 L 4,13 11,17").Clone();
                ribbon.Transform = new RotateTransform(60 * arm, 12, 12);
                mark.Children.Add(ribbon);
            }
            mark.Freeze();
            return mark;
        }

        static LibraryAgentBadge AgentBadge(string agent)
        {
            if (Regex.IsMatch(agent, @"chat[\s-]*gpt", RegexOptions.IgnoreCase))
                return new LibraryAgentBadge { Name = agent, Mark = ChatGptMark, Color = Paint("#6EDFC0") };
            if (agent.IndexOf("claude", StringComparison.OrdinalIgnoreCase) >= 0)
                return new LibraryAgentBadge { Name = agent, Icon = "✳", Color = Paint("#F2A489") };
            if (agent.IndexOf("codex", StringComparison.OrdinalIgnoreCase) >= 0)
                return new LibraryAgentBadge { Name = agent, Mark = ChatGptMark, Color = Accent };
            return new LibraryAgentBadge { Name = agent, Icon = agent.Substring(0, 1).ToUpperInvariant(), Color = Muted };
        }

        void InitializeLibraryTable()
        {
            var table = Get<DataGrid>("LibraryTable");
            table.SizeChanged += (s, e) =>
            {
                double fixedWidth = table.Columns.Skip(1).Sum(column => column.Width.Value);
                table.Columns[0].Width = Math.Max(105, table.ActualWidth - fixedWidth - 16);
            };
            Action open = () =>
            {
                var row = table.SelectedItem as LibraryTableRow;
                if (row != null) Run(() => OpenLibraryPreview(row.Name));
            };
            table.MouseDoubleClick += (s, e) =>
            {
                if (ItemsControl.ContainerFromElement(table, e.OriginalSource as DependencyObject) is DataGridRow) open();
            };
            table.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter || !(e.OriginalSource is DependencyObject) ||
                    !(ItemsControl.ContainerFromElement(table, (DependencyObject)e.OriginalSource) is DataGridRow)) return;
                e.Handled = true;
                open();
            };
        }

        void UpdateLibraryTable(List<LibraryTableRow> rows, string selected)
        {
            var table = Get<DataGrid>("LibraryTable");
            var previous = table.ItemsSource == null ? null : CollectionViewSource.GetDefaultView(table.ItemsSource);
            var sorting = previous == null ? null : previous.SortDescriptions.ToArray();
            table.ItemsSource = rows;
            if (sorting != null)
            {
                var view = CollectionViewSource.GetDefaultView(rows);
                using (view.DeferRefresh())
                    foreach (var sortBy in sorting) view.SortDescriptions.Add(sortBy);
                foreach (var column in table.Columns)
                    foreach (var sortBy in sorting)
                        if (column.SortMemberPath == sortBy.PropertyName) column.SortDirection = sortBy.Direction;
            }
            bool empty = rows.Count == 0;
            bool hasSkills = All.Any();
            table.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            Get<StackPanel>("LibraryEmpty").Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("LibraryEmptyText").Text = hasSkills ? "Ninguna skill coincide con la búsqueda y los filtros."
                : "Importa una skill para empezar tu biblioteca.";
            Get<Button>("LibraryEmptyAction").Content = hasSkills ? "Limpiar búsqueda y filtros" : "Importar";
            table.SelectedItem = rows.FirstOrDefault(row => Same(row.Name, selected));
        }

        static string SkillSection(string body, string heading)
        {
            var match = Regex.Match(body ?? "", @"(?im)^ {0,3}#{1,6}\s+(?:" + heading + @")\s*#*\s*$");
            if (!match.Success) return "";
            string remainder = body.Substring(match.Index + match.Length).TrimStart('\r', '\n');
            var next = Regex.Match(remainder, @"(?m)^ {0,3}#{1,6}\s+");
            return (next.Success ? remainder.Substring(0, next.Index) : remainder).Trim();
        }

        void AddSkillDetails(Panel panel, Copy selected, List<Copy> copies, string[] agents)
        {
            var body = Manifest.Read(selected.Text).Body;
            AddDetail(panel, "Cuándo usarla", SkillSection(body, "uso|cu[aá]ndo usar(?:la| esta skill)?|casos de uso|when to use"));
            AddDetail(panel, "Ejemplo", SkillSection(body, "ejemplos?|examples?"));
            AddDetail(panel, "Estado por agente", String.Join("\n", agents.Select(agent =>
            {
                var scopes = copies.Where(c => Installed(c) && Same(c.Root.Agent, agent))
                    .Select(c => c.Root.Scope).Distinct().ToArray();
                return agent + " · " + (scopes.Length == 0 ? "Sin instalar" : String.Join(", ", scopes));
            })));
            try
            {
                string[] files = Library.PackageFiles(selected.File, new string[0]);
                var names = Label(String.Join("\n", files));
                var scroll = new ScrollViewer { Content = names, MaxHeight = 160, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                var expander = new Expander { Header = "Archivos · " + files.Length, Foreground = Ink, Content = scroll,
                    Margin = new Thickness(0, 4, 0, 14) };
                panel.Children.Add(expander);
            }
            catch (IOException) { AddDetail(panel, "Archivos", "No se pudo leer la carpeta de esta copia."); }
            catch (UnauthorizedAccessException) { AddDetail(panel, "Archivos", "Windows denegó el acceso a esta carpeta."); }
        }

        static void AddDetail(Panel panel, string title, string content)
        {
            if (String.IsNullOrWhiteSpace(content)) return;
            var heading = Label(title);
            heading.FontWeight = FontWeights.SemiBold;
            panel.Children.Add(heading);
            var text = Label(content);
            text.Foreground = Muted;
            text.Margin = new Thickness(0, 4, 0, 12);
            panel.Children.Add(text);
        }
    }
}



