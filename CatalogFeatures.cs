using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Cocorico
{
    sealed partial class App
    {
        HashSet<string> favorites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<string> recent = new List<string>();
        static readonly Brush CatalogAlert = Paint("#FFAD99");

        static int Tokens(string text) { return (int)Math.Ceiling((text ?? "").Length / 4.0); }

        static void ShowTokens(TextBlock label, string description, string text)
        {
            int shortCount = Tokens(description), fullCount = Tokens(text);
            label.Text = "Descripción ~" + shortCount + " tokens · SKILL.md ~" + fullCount + " tokens";
            var warnings = new List<string>();
            if (shortCount > 100) warnings.Add("La descripción supera los 100 tokens estimados.");
            if (fullCount > 5000) warnings.Add("El SKILL.md supera los 5000 tokens estimados.");
            label.Foreground = warnings.Count == 0 ? Muted : CatalogAlert;
            label.ToolTip = warnings.Count == 0 ? null : String.Join("\n", warnings);
        }

        static string CatalogWarning(Copy copy)
        {
            if (copy.CatalogIssue != null) return copy.CatalogIssue;
            Manifest metadata = Manifest.Read(copy.Text);
            string issue = metadata.RequiredProblem();
            if (!String.IsNullOrEmpty(metadata.Name) &&
                !String.Equals(Path.GetFileName(Path.GetDirectoryName(copy.File)), metadata.Name, StringComparison.Ordinal))
                issue += (issue.Length == 0 ? "" : " ") + "El nombre no coincide con el de su carpeta.";
            return copy.CatalogIssue = issue;
        }

        static int DuplicateKind(IEnumerable<Copy> source)
        {
            List<Copy> copies = DistinctCopies(source);
            return copies.Count < 2 ? 0 : copies.Select(copy => copy.Text).Distinct(StringComparer.Ordinal).Skip(1).Any() ? 2 : 1;
        }

        static string DifferenceHint(IEnumerable<Copy> group)
        {
            List<Copy> copies = DistinctCopies(group);
            int kind = DuplicateKind(copies);
            if (kind == 0) return "";
            if (kind == 1) return "\nCopias idénticas en distintas carpetas.";
            int number = 0;
            return "\nVersiones distintas:\n" + String.Join("\n", copies.GroupBy(copy => copy.Text, StringComparer.Ordinal)
                .Select(version => "Versión " + (++number) + " · " + String.Join(", ", version.Select(copy => copy.File))));
        }

        static List<string> ReadSkillNames(string path)
        {
            if (!File.Exists(path)) return new List<string>();
            return File.ReadAllLines(path).Select(line => line.Trim()).Where(line => line.Length != 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        static void WriteSkillNames(string path, IEnumerable<string> names)
        {
            Library.Save(path, String.Join("\n", names));
        }

        void LoadCatalog()
        {
            try
            {
                favorites = new HashSet<string>(ReadSkillNames(Path.Combine(library.Data, "favorites.json")), StringComparer.OrdinalIgnoreCase);
                recent = ReadSkillNames(Path.Combine(library.Data, "recent.json")).Take(8).ToList();
            }
            catch (Exception error) { LogError(library.Data, error); }
        }

        void RememberSkill(string name)
        {
            if (recent.Count > 0 && Same(recent[0], name)) return;
            var updated = new[] { name }.Concat(recent.Where(item => !Same(item, name))).Take(8).ToList();
            try { WriteSkillNames(Path.Combine(library.Data, "recent.json"), updated); recent = updated; RenderRecent(); }
            catch (Exception error) { LogError(library.Data, error); }
        }

        void RenderRecent()
        {
            var panel = Get<WrapPanel>("RecentSkills");
            panel.Children.Clear();
            foreach (string name in recent.Where(key => Versions(key).Any()).Take(5))
            {
                var button = new Button { Content = name, Style = (Style)window.Resources["Chip"],
                    Margin = new Thickness(3), ToolTip = "Abrir " + name };
                button.Click += (s, e) => Run(() => OpenLibraryPreview(name));
                panel.Children.Add(button);
            }
            panel.Visibility = panel.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            Get<StackPanel>("NoRecentSkills").Visibility = panel.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        static bool IsFavoriteControl(DependencyObject node)
        {
            while (node != null)
            {
                var button = node as Button;
                if (button != null && Equals(button.Tag, "favorite")) return true;
                if (node is ListBoxItem) return false;
                node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
            }
            return false;
        }

        void AddCatalogMarks(DockPanel row, string name, IEnumerable<Copy> copies)
        {
            var marks = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(marks, Dock.Right);
            row.Children.Add(marks);
            bool isFavorite = favorites.Contains(name);
            var star = new Button { Tag = "favorite", Content = isFavorite ? "★" : "☆", FontSize = 15, MinHeight = 24,
                Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(3, 0, 0, 0),
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Foreground = isFavorite ? Accent : Muted,
                ToolTip = isFavorite ? "Quitar de favoritas" : "Añadir a favoritas" };
            AutomationProperties.SetName(star, (string)star.ToolTip);
            if (copies.Any(copy => CatalogWarning(copy).Length != 0))
                marks.Children.Add(new TextBlock { Text = "⚠", Foreground = CatalogAlert, VerticalAlignment = VerticalAlignment.Center });
            if (DuplicateKind(copies) == 2)
                marks.Children.Add(new TextBlock { Text = "≠", Foreground = Accent, Margin = new Thickness(4, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center });
            marks.Children.Add(star);
            star.Click += (s, e) => Run(() =>
            {
                var updated = new HashSet<string>(favorites, StringComparer.OrdinalIgnoreCase);
                if (!updated.Add(name)) updated.Remove(name);
                WriteSkillNames(Path.Combine(library.Data, "favorites.json"), updated.OrderBy(key => key));
                favorites = updated;
                var selected = list.SelectedItem as ListBoxItem;
                RenderList(selected == null ? "" : (string)selected.Tag);
            });
        }

        void SyncNewest()
        {
            if (Dirty) throw new IOException("Guarda los cambios del editor antes de sincronizar.");
            var copies = DistinctCopies(Versions(active.Key)).OrderByDescending(copy => copy.Modified)
                .ThenBy(copy => copy.File, StringComparer.OrdinalIgnoreCase).ToList();
            Copy newest = copies.First();
            var targets = copies.Skip(1).Where(copy => copy.Text != newest.Text).ToList();
            if (targets.Count != 0) PackageJob("Sincronizando…", () => PlanSync(newest, targets), null);
        }
    }
}

