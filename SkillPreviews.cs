using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;

namespace Cocorico
{
    sealed partial class App
    {
        const string PreviewXml = "preview.xml";
        static readonly Lazy<XDocument> EmbeddedPreviews = new Lazy<XDocument>(() =>
        {
            using (Stream stream = Assets.GetManifestResourceStream("previews.xml"))
            {
                if (stream == null) return null;
                XDocument document = PreviewPlayer.ReadXml(stream, 1024 * 1024);
                if (document.Root == null || document.Root.Name != "previews")
                    throw new IOException("El catálogo de demos no tiene el formato esperado.");
                return document;
            }
        });

        bool demoOpen;
        PreviewPlayer mainPlayer;
        SubtitleDemo mainSubtitle;

        internal static XDocument AutoPreview(Manifest manifest)
        {
            string name = Manifest.ValidName(manifest.Name) ? manifest.Name : "skill";
            string[] lines = (manifest.Body ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            string[] headings = lines.Select(line => Regex.Match(line, @"^\s*#{2,3}\s+(.+?)\s*#*\s*$"))
                .Where(match => match.Success).Select(match => match.Groups[1].Value).Take(4).ToArray();
            string[] list = lines.Select(line => Regex.Match(line, @"^\s*(?:[-*+]|\d+[.)])\s+(.+)$"))
                .Where(match => match.Success).Select(match => match.Groups[1].Value).Take(4).ToArray();

            string example = "";
            for (int i = 0; i < lines.Length && example.Length == 0; i++)
            {
                if (!Regex.IsMatch(lines[i], @"^\s*#{1,6}\s+(?:Ejemplos?|Uso|Cu[aá]ndo usar|When to use|Examples?|Usage)\b",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) continue;
                for (int j = i + 1; j < lines.Length && !Regex.IsMatch(lines[j], @"^\s*#{1,6}\s"); j++)
                {
                    string line = Regex.Replace(lines[j].Trim(), @"^(?:[-*+>]\s+|\d+[.)]\s+)", "");
                    if (line.Length > 0 && !line.StartsWith("```", StringComparison.Ordinal))
                    { example = line; break; }
                }
            }
            if (example.Length == 0) example = manifest.Description;
            string command = "$" + name;
            if (!String.IsNullOrWhiteSpace(example)) command += " " + Excerpt(example, 80);
            var scene = new XElement("scene", new XAttribute("type", "chat"), new XAttribute("duration", 3750),
                new XElement("user", new XAttribute("at", 0), command));
            string[] steps = headings.Length > 0 ? headings : list;
            for (int i = 0; i < steps.Length; i++)
                scene.Add(new XElement("step", new XAttribute("at", 900 + i * 445), Excerpt(steps[i], 150)));
            scene.Add(new XElement("result", new XAttribute("at", 2880),
                String.IsNullOrWhiteSpace(manifest.Description) ? "Consulta las instrucciones de la skill." : Excerpt(manifest.Description, 160)));
            return new XDocument(new XElement("preview", new XAttribute("title", "Demo · " + name),
                new XAttribute("note", "Vista automática · añade assets/preview.xml para personalizarla"),
                new XAttribute("aspect", "horizontal"), scene));
        }

        static string Excerpt(string value, int limit)
        {
            string text = Regex.Replace(value ?? "", @"\s+", " ").Trim();
            return text.Length <= limit ? text : text.Substring(0, limit - 1).TrimEnd() + "…";
        }

        internal static string SafePreviewAsset(Copy copy, string relative, Func<string, bool> isLink = null)
        {
            if (isLink == null) isLink = PreviewIsLink;
            string root = Path.GetDirectoryName(Path.GetFullPath(copy.File));
            string[] parts = relative.Replace('\\', '/').Split('/');
            if (parts.Any(part => part.Length == 0 || part == "." || part == ".." ||
                part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal) ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || ReservedZipName.IsMatch(part)))
                throw new IOException("La ruta de la vista previa debe quedar dentro de assets/.");
            string assets = Path.Combine(root, "assets");
            string current = assets;
            if (isLink(root) || isLink(assets))
                throw new IOException("La carpeta de vista previa es un enlace.");
            foreach (string part in parts)
            {
                current = Path.Combine(current, part);
                if (isLink(current))
                    throw new IOException("La vista previa contiene un enlace.");
            }
            return current;
        }

        static bool PreviewIsLink(string path)
        {
            try { return Library.IsLink(path); }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        internal static PreviewPlayer.PreviewPlan ResolvePreview(Copy copy, Action<Exception> log = null)
        {
            Manifest manifest = Manifest.Read(copy.Text);
            if (log == null) log = error => LogError(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cocorico MD"), error);
            try
            {
                Func<string, string> image = relative =>
                {
                    string path = SafePreviewAsset(copy, relative);
                    var item = new FileInfo(path);
                    if (!item.Exists || item.Length > 8 * 1024 * 1024)
                        throw new IOException("La imagen de la demo no existe o supera 8 MB.");
                    return path;
                };
                if (!String.IsNullOrEmpty(copy.File))
                {
                    string local = SafePreviewAsset(copy, PreviewXml);
                    if (Directory.Exists(local)) throw new IOException("assets/preview.xml debe ser un archivo.");
                    if (File.Exists(local))
                        using (var stream = File.OpenRead(local)) return PreviewPlayer.Parse(PreviewPlayer.ReadXml(stream, PreviewPlayer.MaxBytes), image);
                }
                XDocument embedded = EmbeddedPreviews.Value;
                if (embedded != null)
                {
                    var match = embedded.Root.Elements("preview").FirstOrDefault(item => Same((string)item.Attribute("skill"), copy.Key));
                    if (match != null) return PreviewPlayer.Parse(new XDocument(new XElement(match)), image);
                }
            }
            catch (Exception error) { log(error); }
            return PreviewPlayer.Parse(AutoPreview(manifest));
        }

        PreviewPlayer CreatePlayer(Copy selected)
        {
            Action<Exception> log = error => LogError(library.Data, error);
            return new PreviewPlayer(ResolvePreview(selected, log), log, () => PreviewPlayer.Parse(AutoPreview(Manifest.Read(selected.Text))));
        }

        void StopMainDemo()
        {
            if (mainPlayer != null) { mainPlayer.Stop(); mainPlayer = null; }
            if (mainSubtitle != null) { mainSubtitle.Stop(); mainSubtitle = null; }
            if (demoOpen) Get<ContentControl>("DemoContent").Content = null;
            demoOpen = false;
        }

        void DisplayDemo()
        {
            StopMainDemo();
            demoOpen = true;
            previewing = false;
            splitEditor = false;
            SetEditorColumns(false);
            editor.Visibility = preview.Visibility = Visibility.Collapsed;
            ScrollViewer panel = Get<ScrollViewer>("DemoPane");
            panel.Visibility = Visibility.Visible;
            panel.ScrollToTop();
            foreach (string name in new[] { "MarkdownTab", "PreviewTab", "DemoTab" })
            {
                var tab = Get<Button>(name);
                tab.Foreground = name == "DemoTab" ? Accent : Ink;
                tab.Background = name == "DemoTab" ? Soft : System.Windows.Media.Brushes.Transparent;
            }
            var content = Get<ContentControl>("DemoContent");
            Manifest manifest = Manifest.Read(editor.Text);
            var selected = new Copy { Key = manifest.Name, File = active == null ? null : active.File, Text = editor.Text };
            if (Same(selected.Key, SubtitleDemo.SkillName))
            {
                mainSubtitle = new SubtitleDemo();
                content.Content = mainSubtitle;
                mainSubtitle.Play();
            }
            else
            {
                mainPlayer = CreatePlayer(selected);
                content.Content = mainPlayer;
                mainPlayer.Play();
            }
            Animate(panel, 6, .60);
        }

        void CreateDemo()
        {
            if (scanning || copying) return;
            Manifest manifest = Manifest.Read(editor.Text);
            string issue = manifest.RequiredProblem();
            if (issue.Length != 0) throw new IOException(issue);
            string relative = Path.Combine("assets", PreviewXml);
            if (attachments.ContainsKey(relative)) throw new IOException("Ya hay una demo entre los adjuntos pendientes.");
            if (active != null)
            {
                string target = SafePreviewAsset(active, PreviewXml);
                if (File.Exists(target) || Directory.Exists(target))
                    throw new IOException("La skill ya tiene assets/preview.xml. Ábrelo desde la carpeta de la skill para editarlo.");
            }
            string message = "¿Crear assets/preview.xml y abrir el editor de la demo?";
            if (Dirty) message += "\nSe guardarán también los cambios pendientes de la skill.";
            if (MessageBox.Show(window, message, "Crear demo", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

            string staged = Path.Combine(library.Data, ".demo-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(staged, PreviewXml);
            try
            {
                XDocument template = AutoPreview(manifest);
                template.Root.SetAttributeValue("note", "Ejemplo visual");
                Library.Save(file, template.ToString());
                AddAttachment("assets", file);
                Save();
                EditCreatedDemo(active);
                if (demoOpen) DisplayDemo();
            }
            finally
            {
                string pending;
                if (attachments.TryGetValue(relative, out pending) && Same(pending, file)) attachments.Remove(relative);
                try
                {
                    if (File.Exists(file)) File.Delete(file);
                    if (Directory.Exists(staged)) Directory.Delete(staged);
                }
                catch (Exception error) { LogError(library.Data, error); }
            }
        }

        void EditCreatedDemo(Copy copy)
        {
            string path = SafePreviewAsset(copy, PreviewXml);
            string original = File.ReadAllText(path);
            var dialog = Panel("Editar demo · " + copy.Key, 730, 510);
            var area = new DockPanel { Margin = new Thickness(18) };
            dialog.Content = area;
            var field = new TextBox { Text = original, AcceptsReturn = true, AcceptsTab = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap,
                FontFamily = CodeFont };
            System.Windows.Automation.AutomationProperties.SetName(field, "Código XML de la demostración");
            var error = Label("");
            error.Foreground = CatalogAlert;
            var footer = new StackPanel();
            DockPanel.SetDock(footer, Dock.Bottom);
            area.Children.Add(footer);
            footer.Children.Add(error);
            footer.Children.Add(PanelActions(dialog, () =>
            {
                try
                {
                    byte[] bytes = System.Text.Encoding.UTF8.GetBytes(field.Text);
                    using (var stream = new MemoryStream(bytes))
                        PreviewPlayer.Parse(PreviewPlayer.ReadXml(stream, PreviewPlayer.MaxBytes), name =>
                        {
                            string image = SafePreviewAsset(copy, name);
                            if (!File.Exists(image)) throw new IOException("La imagen de la demo no existe.");
                            return image;
                        });
                    EnsureCurrent(SafePreviewAsset(copy, PreviewXml), original);
                    Library.Save(path, field.Text);
                    dialog.DialogResult = true;
                }
                catch (Exception problem) { error.Text = problem.Message; LogError(library.Data, problem); }
            }, "Guardar demo"));
            area.Children.Add(field);
            ShowPanel(dialog);
        }
    }
}

