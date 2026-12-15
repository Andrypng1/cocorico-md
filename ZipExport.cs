using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Cocorico
{
    sealed partial class App
    {
        sealed class ZipSkill
        {
            public string Source, Text;
            public IDictionary<string, string> Attachments;
        }

        void ExportEditorZip()
        {
            var manifest = Manifest.Read(editor.Text);
            string problem = manifest.RequiredProblem();
            if (problem.Length != 0) throw new IOException(problem);
            SaveSkillsZip(new[] { new ZipSkill { Source = active == null ? null : active.File, Text = editor.Text,
                Attachments = new Dictionary<string, string>(attachments) } }, manifest.Name);
        }

        void ExportCopiesZip(IEnumerable<Copy> copies, string label)
        {
            SaveSkillsZip(copies.Select(copy => new ZipSkill { Source = copy.File }).ToArray(), label);
        }

        void ExportLibraryZip()
        {
            var table = Get<DataGrid>("LibraryTable");
            var keys = table.Items.OfType<LibraryTableRow>().Select(row => row.Name).ToArray();
            var selected = table.SelectedItem as LibraryTableRow;
            PickSkillsZip(keys, selected == null ? "" : selected.Name, "Exportar skills en ZIP");
        }

        void ExportRelatedZip(Copy source)
        {
            var matches = AgentRunner.Recommend(source.Key + " " + source.Description,
                All.Where(copy => !Same(copy.Key, source.Key)));
            if (matches.Count == 0) { Status("No se encontraron skills relacionadas por nombre o descripción."); return; }
            var reasons = matches.ToDictionary(match => match.Copy.Key, match => match.Evidence, StringComparer.OrdinalIgnoreCase);
            PickSkillsZip(new[] { source.Key }.Concat(matches.Select(match => match.Copy.Key)), source.Key,
                "Exportar skills relacionadas", reasons, source);
        }

        void PickSkillsZip(IEnumerable<string> keys, string selected, string title,
            Dictionary<string, string> reasons = null, Copy original = null)
        {
            var dialog = Panel(title, 645, 575);
            var layout = new DockPanel { Margin = new Thickness(18) };
            var header = new StackPanel();
            DockPanel.SetDock(header, Dock.Top);
            layout.Children.Add(header);
            header.Children.Add(Label(reasons == null ?
                "Selecciona skills de la vista actual. Usa los filtros de Biblioteca para preparar el grupo." :
                "Selecciona las skills que quieres agrupar. Las sugerencias se basan en nombres y descripciones."));
            var bar = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
            header.Children.Add(bar);
            var all = AssistantButton(bar, "Seleccionar todas");
            var none = AssistantButton(bar, "Quitar selección");
            var count = Label("");
            header.Children.Add(count);
            var checks = new List<Tuple<CheckBox, ComboBox>>();
            Copy[] chosen = null;
            var actions = PanelActions(dialog, () =>
            {
                chosen = checks.Where(item => item.Item1.IsChecked == true)
                    .Select(item => (Copy)item.Item2.SelectedItem).ToArray();
                if (chosen.Length != 0) dialog.DialogResult = true;
            }, "Exportar ZIP");
            DockPanel.SetDock(actions, Dock.Bottom);
            layout.Children.Add(actions);
            var confirm = (Button)((StackPanel)actions).Children[1];
            Action update = () =>
            {
                int total = checks.Count(item => item.Item1.IsChecked == true);
                count.Text = total + " de " + checks.Count + " seleccionadas";
                confirm.IsEnabled = total != 0;
            };
            var list = new StackPanel { Margin = new Thickness(0, 6, 3, 0) };
            layout.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            foreach (string key in keys)
            {
                var copies = DistinctCopies(Versions(key));
                if (copies.Count == 0) continue;
                var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
                var source = CopySelector("Copia de " + key, copies);
                source.SelectedItem = original != null && Same(original.Key, key)
                    ? copies.FirstOrDefault(copy => Same(copy.File, original.File)) ?? copies[0] : copies[0];
                source.MaxWidth = 235;
                source.Margin = new Thickness(6, 0, 0, 0);
                DockPanel.SetDock(source, Dock.Right);
                row.Children.Add(source);
                string why;
                var label = Label(reasons != null && reasons.TryGetValue(key, out why) ? key + "\n" + why : key);
                var check = new CheckBox { Content = label, IsChecked = Same(selected, key), VerticalAlignment = VerticalAlignment.Center };
                Accessible(check, "Incluir " + key);
                row.Children.Add(check);
                list.Children.Add(row);
                checks.Add(Tuple.Create(check, source));
                check.Checked += (s, e) => update();
                check.Unchecked += (s, e) => update();
            }
            all.Click += (s, e) => { foreach (var item in checks) item.Item1.IsChecked = true; };
            none.Click += (s, e) => { foreach (var item in checks) item.Item1.IsChecked = false; };
            update();
            dialog.Content = layout;
            if (ShowPanel(dialog)) ExportCopiesZip(chosen, original == null ? "cocorico-skills" : original.Key + "-relacionadas");
        }

        void SaveSkillsZip(ZipSkill[] skills, string label)
        {
            if (copying || skills.Length == 0) return;
            var picker = new Microsoft.Win32.SaveFileDialog { Title = "Guardar skills en ZIP", FileName = label,
                Filter = "Archivo ZIP|*.zip", DefaultExt = ".zip", AddExtension = true, OverwritePrompt = true };
            if (picker.ShowDialog(window) != true) return;
            string target = picker.FileName;
            bool replace = File.Exists(target);
            StartRemoteWork("Exportando skills…");
            Work(() => WriteSkillsZip(skills, target, replace), count =>
            {
                var names = skills.Select(skill => skill.Text == null ? Path.GetFileName(Path.GetDirectoryName(skill.Source)) : Manifest.Read(skill.Text).Name);
                ShowReceipt(names, Path.GetFileName(target));
                FinishPackage("ZIP exportado · " + count + " " + (count == 1 ? "skill" : "skills") + " · " + target, false);
            }, error =>
                {
                    FinishPackage("No se pudo exportar el ZIP.", false);
                    Report(error);
                });
        }

        static int WriteSkillsZip(ZipSkill[] skills, string target, bool replace)
        {
            target = Path.GetFullPath(target);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var skill in skills)
            {
                if (skill.Source == null) continue;
                string source = Path.GetDirectoryName(Path.GetFullPath(skill.Source)) + Path.DirectorySeparatorChar;
                if (target.StartsWith(source, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Guarda el ZIP fuera de las carpetas de las skills seleccionadas.");
            }

            string scratch = Path.Combine(Path.GetTempPath(), "cocorico-zip-" + Guid.NewGuid().ToString("N").Substring(0, 16));
            string pending = Path.Combine(Path.GetDirectoryName(target), ".cocorico-zip-" + Guid.NewGuid().ToString("N") + ".tmp");
            Directory.CreateDirectory(scratch);
            try
            {
                using (var file = new FileStream(pending, FileMode.CreateNew))
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
                    foreach (var skill in skills)
                    {
                        string text = skill.Text ?? File.ReadAllText(skill.Source);
                        var manifest = Manifest.Read(text);
                        var problem = manifest.RequiredProblem();
                        if (problem.Length != 0) throw new IOException((skill.Source ?? "Borrador") + " · " + problem);
                        if (!names.Add(manifest.Name)) throw new IOException("Hay más de una skill con el nombre " + manifest.Name + ".");
                        string folder = Library.Export(skill.Source, text, scratch, manifest.Name, skill.Attachments);
                        foreach (string path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                        {
                            string entry = manifest.Name + "/" + path.Substring(folder.Length + 1).Replace(Path.DirectorySeparatorChar, '/');
                            using (var source = File.OpenRead(path))
                            using (var output = zip.CreateEntry(entry, CompressionLevel.Optimal).Open())
                                source.CopyTo(output);
                        }
                        Directory.Delete(folder, true);
                    }
                if (!replace) File.Move(pending, target);
                else
                {
                    if (Library.IsLink(target)) throw new IOException("El destino es un enlace. Elige otro archivo ZIP.");
                    File.Replace(pending, target, null);
                }
                return names.Count;
            }
            finally
            {
                if (File.Exists(pending)) File.Delete(pending);
                Directory.Delete(scratch, true);
            }
        }
    }
}

