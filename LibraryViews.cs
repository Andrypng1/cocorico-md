using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Cocorico
{
    public sealed class LibraryTableRow
    {
        public string Name { get; set; }
        public string Agents { get; set; }
        public int Warnings { get; set; }
        public DateTime Modified { get; set; }
        public int Size { get; set; }
    }

    sealed partial class App
    {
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

