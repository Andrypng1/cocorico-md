using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Cocorico
{
    public sealed class TestHistoryEntry
    {
        public string Skill { get; set; }
        public string Case { get; set; }
        public string Agent { get; set; }
        public string Project { get; set; }
        public string Date { get; set; }
        public string Result { get; set; }
    }

    sealed partial class App
    {
        string TestHistoryPath { get { return Path.Combine(library.Data, "historial-pruebas.json"); } }

        List<TestHistoryEntry> ReadTestHistory()
        {
            return File.Exists(TestHistoryPath) ? LocalJson().Deserialize<List<TestHistoryEntry>>(
                File.ReadAllText(TestHistoryPath)) ?? new List<TestHistoryEntry>() : new List<TestHistoryEntry>();
        }

        void WriteTestHistory(string skill, string task, string agent, string project, string result)
        {
            try
            {
                var entries = ReadTestHistory();
                entries.Insert(0, new TestHistoryEntry { Skill = skill, Case = task, Agent = agent, Project = project,
                    Date = DateTimeOffset.Now.ToString("o"), Result = result });
                Library.Save(TestHistoryPath, LocalJson().Serialize(entries.Take(100).ToList()));
            }
            catch (Exception error)
            {
                LogError(library.Data, error);
                Status("No se pudo guardar el historial de pruebas.");
            }
        }

        void ClearTestHistory()
        {
            if (File.Exists(TestHistoryPath)) File.Delete(TestHistoryPath);
        }

        void ShowTestHistory()
        {
            var dialog = Panel("Historial de pruebas", 755, 520);
            var view = new DockPanel { Margin = new Thickness(18) };
            var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            var clear = AssistantButton(tools, "Borrar historial…");
            DockPanel.SetDock(tools, Dock.Top);
            view.Children.Add(tools);
            var entries = new ListBox { Width = 225, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(entries, Dock.Left);
            view.Children.Add(entries);
            var details = new FlowDocumentScrollViewer { IsToolBarVisible = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = EditorSurface };
            view.Children.Add(details);
            entries.SelectionChanged += (s, e) =>
            {
                var item = entries.SelectedItem as ListBoxItem;
                var entry = item == null ? null : item.Tag as TestHistoryEntry;
                details.Document = Markdown.Render(entry == null ? "No hay pruebas guardadas." :
                    "## " + entry.Skill + "\n\n" + entry.Agent + " · " + FormatHistoryDate(entry.Date) +
                    "\n\nProyecto: " + (entry.Project ?? "Sin proyecto") + "\n\n## Caso\n\n" + entry.Case +
                    "\n\n## Resultado\n\n" + entry.Result);
            };
            Action refresh = () =>
            {
                entries.Items.Clear();
                foreach (var entry in ReadTestHistory())
                    entries.Items.Add(new ListBoxItem { Content = Label(entry.Skill + "\n" + FormatHistoryDate(entry.Date)), Tag = entry });
                entries.SelectedIndex = entries.Items.Count == 0 ? -1 : 0;
                clear.IsEnabled = entries.Items.Count != 0;
                if (!clear.IsEnabled) details.Document = Markdown.Render("No hay pruebas guardadas.");
            };
            clear.Click += (s, e) => Run(() =>
            {
                if (MessageBox.Show(dialog, "¿Borrar el historial local de pruebas?", "Historial de pruebas",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                ClearTestHistory();
                refresh();
            });
            refresh();
            dialog.Content = view;
            ShowPanel(dialog);
        }

        static string FormatHistoryDate(string value)
        {
            DateTimeOffset date;
            return DateTimeOffset.TryParse(value, out date) ? date.LocalDateTime.ToString("g") : value;
        }
    }
}

