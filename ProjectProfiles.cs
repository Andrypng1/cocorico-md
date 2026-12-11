using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace Cocorico
{
    sealed partial class App
    {
        bool profileCodex = true, profileClaude = true, updateAtStartup = true;

        sealed class SkillProfile
        {
            public SkillProfile() { }
            public string Name { get; set; }
            public List<string> Skills { get; set; }
        }

        static T ReadJson<T>(string path) where T : new()
        {
            if (!File.Exists(path)) return new T();
            return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(path));
        }

        static void SaveJson<T>(string path, T value)
        {
            Library.Save(path, new JavaScriptSerializer().Serialize(value));
        }

        void AddSettingsToggles(StackPanel panel)
        {
            var options = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            panel.Children.Add(options);
            AddSettingToggle(options, "Codex en perfiles", profileCodex, enabled => profileCodex = enabled);
            AddSettingToggle(options, "Claude Code en perfiles", profileClaude, enabled => profileClaude = enabled);
            AddSettingToggle(options, "Buscar actualizaciones al iniciar", updateAtStartup, enabled => updateAtStartup = enabled);
        }

        void AddSettingToggle(WrapPanel row, string text, bool value, Action<bool> change)
        {
            var box = new CheckBox { Content = text, IsChecked = value, Foreground = Ink, Margin = new Thickness(0, 3, 12, 3) };
            box.Click += (s, e) => Run(() => { change(box.IsChecked == true); SaveSettings(); });
            row.Children.Add(box);
        }

        string ProfilePath { get { return Path.Combine(library.Data, "profiles.json"); } }

        void ProjectProfiles()
        {
            var profiles = ReadJson<List<SkillProfile>>(ProfilePath) ?? new List<SkillProfile>();
            var dialog = Panel("Perfiles", 640, 450);
            var area = new StackPanel { Margin = new Thickness(20) };
            dialog.Content = area;
            area.Children.Add(Label("Perfiles del proyecto"));
            var selector = new ComboBox { Margin = new Thickness(0, 6, 0, 12) };
            var caption = new FrameworkElementFactory(typeof(TextBlock));
            caption.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Name"));
            selector.ItemTemplate = new DataTemplate { VisualTree = caption };
            area.Children.Add(selector);
            Action options = () => { selector.ItemsSource = profiles.ToArray(); selector.SelectedIndex = profiles.Count == 0 ? -1 : 0; };
            var info = Label("");
            area.Children.Add(info);
            var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 15) };
            area.Children.Add(actions);
            var apply = ProfileButton(actions, "Aplicar al proyecto");
            var remove = ProfileButton(actions, "Eliminar perfil");
            SkillProfile selected = null;
            apply.Click += (s, e) => { selected = selector.SelectedItem as SkillProfile; dialog.DialogResult = true; };
            remove.Click += (s, e) => Run(() =>
            {
                var profile = selector.SelectedItem as SkillProfile;
                if (profile == null || MessageBox.Show(dialog, "¿Eliminar el perfil " + profile.Name + "?",
                    "Eliminar perfil", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                var updated = profiles.Where(item => item != profile).ToList();
                SaveJson(ProfilePath, updated);
                profiles = updated;
                options();
            });
            Action refresh = () =>
            {
                var current = selector.SelectedItem as SkillProfile;
                info.Text = current == null ? "Todavía no hay perfiles." : current.Skills.Count + " skills · " + String.Join(", ", current.Skills.Take(10));
                apply.IsEnabled = library.Project.Length != 0 && current != null && (profileCodex || profileClaude);
                apply.ToolTip = library.Project.Length == 0 ? "Abre un proyecto para aplicar el perfil." :
                    !profileCodex && !profileClaude ? "Habilita un agente para perfiles en Ajustes." : null;
                ToolTipService.SetShowOnDisabled(apply, true);
                remove.IsEnabled = current != null;
            };
            selector.SelectionChanged += (s, e) => refresh();
            options();
            refresh();
            area.Children.Add(Label("Nombre del nuevo perfil"));
            var name = new TextBox { MaxLength = 80, Margin = new Thickness(0, 6, 0, 9) };
            area.Children.Add(name);
            var create = new WrapPanel();
            area.Children.Add(create);
            var fromFavorites = ProfileButton(create, "Crear desde favoritas");
            var fromProject = ProfileButton(create, "Crear desde proyecto");
            fromProject.IsEnabled = library.Project.Length != 0;
            fromProject.ToolTip = fromProject.IsEnabled ? null : "Abre un proyecto para usar sus skills.";
            ToolTipService.SetShowOnDisabled(fromProject, true);
            Action<IEnumerable<string>> add = skills =>
            {
                string title = name.Text.Trim();
                if (title.Length == 0 || profiles.Any(profile => Same(profile.Name, title)))
                    throw new IOException("Escribe un nombre de perfil nuevo.");
                var keys = skills.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(key => key).ToList();
                if (keys.Count == 0) throw new IOException("No hay skills para guardar en este perfil.");
                var updated = profiles.Concat(new[] { new SkillProfile { Name = title, Skills = keys } }).ToList();
                SaveJson(ProfilePath, updated);
                profiles = updated;
                options();
                selector.SelectedIndex = profiles.Count - 1;
                name.Clear();
            };
            fromFavorites.Click += (s, e) => Run(() => add(favorites));
            fromProject.Click += (s, e) => Run(() => add(All.Where(copy => copy.Root != null && copy.Root.Scope == "Proyecto").Select(copy => copy.Key)));
            if (ShowPanel(dialog) && selected != null) ApplyProfile(selected);
        }

        static Button ProfileButton(Panel parent, string text)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 4) };
            parent.Children.Add(button);
            return button;
        }

        void ApplyProfile(SkillProfile profile)
        {
            if (library.Project.Length == 0) return;
            var roots = library.Roots().Where(root => root.Scope == "Proyecto" &&
                (root.Agent == "Codex" && profileCodex || root.Agent == "Claude Code" && profileClaude)).ToList();
            var sources = All.ToArray();
            PackageJob("Preparando perfil…", () => PlanProfile(profile, roots, sources), null);
        }

        PackageReview PlanProfile(SkillProfile profile, List<SkillRoot> roots, IEnumerable<Copy> available)
        {
            int existing = 0;
            var missing = new List<string>();
            var files = new List<string>();
            var destinations = new List<string>();
            var jobs = new List<Action>();
            foreach (string key in profile.Skills.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Copy source = available.Where(copy => Same(copy.Key, key) && CatalogWarning(copy).Length == 0)
                    .OrderByDescending(copy => copy.Modified).FirstOrDefault();
                if (source == null) { missing.Add(key); continue; }
                foreach (SkillRoot root in roots)
                {
                    string name = Manifest.Read(source.Text).Name;
                    string target = Library.Destination(root, name);
                    if (Directory.Exists(target) || File.Exists(target)) { existing++; continue; }
                    Copy captured = source;
                    SkillRoot targetRoot = root;
                    var review = PlanPackage(captured.File, new string[0], target, false, "Aplicar");
                    destinations.Add(target);
                    files.AddRange(review.Files.Select(file => name + "/" + file));
                    jobs.Add(() =>
                    {
                        EnsureCurrent(captured.File, captured.Text);
                        review.CheckSource();
                        Library.Install(captured.File, captured.Text, targetRoot, name, null, null, LogPackageError);
                    });
                }
            }
            string summary = profile.Name + "\nSe instalarán " + jobs.Count + " · Ya existen " + existing;
            if (missing.Count > 0) summary += "\nNo disponibles: " + String.Join(", ", missing);
            if (destinations.Count > 0) summary += "\n\n" + String.Join("\n", destinations);
            return new PackageReview { Destinations = summary, Action = "Aplicar perfil", Files = files.Distinct().ToArray(),
                Commit = () =>
                {
                    int completed = 0;
                    try { foreach (Action job in jobs) { job(); completed++; } }
                    catch (Exception error) { throw new IOException("Instalaciones completadas: " + completed + ". " + error.Message, error); }
                    return "Perfil aplicado · " + completed + " instaladas · " + existing + " existentes";
                } };
        }
    }
}

