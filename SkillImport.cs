using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Controls;

namespace Cocorico
{
    sealed partial class App
    {
        ContextMenu ImportMenu(string anchor, bool includeOpen)
        {
            var menu = Menu(anchor);
            Option(menu, "Importar ZIP o SKILL.md…", () =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Title = "Importar una skill",
                    Filter = "Paquetes ZIP y archivos SKILL.md|*.zip;SKILL.md", CheckFileExists = true };
                if (picker.ShowDialog(window) == true) BeginImport(picker.FileName);
            });
            Option(menu, "Importar carpeta…", () =>
            {
                string folder = ExplorerFolderPicker.Choose(window, "Elige la carpeta que contiene SKILL.md");
                if (folder != null) BeginImport(folder);
            });
            if (includeOpen)
            {
                Option(menu, "Desde URL o GitHub…", ImportFromUrl);
                menu.Items.Add(new Separator());
                Option(menu, "Abrir SKILL.md…", Open, "Ctrl+O");
            }
            menu.IsOpen = true;
            return menu;
        }

        void OpenOrImport(string path)
        {
            if (Same(Path.GetExtension(path), ".zip") && !Directory.Exists(path)) BeginImport(path);
            else OpenPath(path);
        }

        void BeginImport(string path)
        {
            if (copying || !CanLeave()) return;
            SkillRoot destination = library.Drafts;
            copying = true;
            EnableActions();
            Status("Importando skill…");
            Work(() => ImportPackage(path, library.Data, destination), copy =>
            {
                try { Show(copy); importedHighlight = copy.Key; }
                finally { FinishPackage("Skill importada · Usa Instalar en… para elegir el agente.", true); }
            }, error =>
            {
                FinishPackage("No se pudo importar la skill · Registro: " + LogPath(library.Data), true);
                Report(error);
            });
        }

        static Copy ImportPackage(string input, string data, SkillRoot destination)
        {
            string path = Path.GetFullPath(input);
            if (Directory.Exists(path)) return ImportFolder(path, destination);
            if (Same(Path.GetFileName(path), "SKILL.md") && File.Exists(path))
                return ImportFolder(Path.GetDirectoryName(path), destination);
            if (!Same(Path.GetExtension(path), ".zip") || !File.Exists(path))
                throw new IOException("Elige un ZIP, un SKILL.md o la carpeta que lo contiene.");

            string stage = Path.Combine(data, ".import-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                ExtractSkillZip(path, stage);
                var candidates = Directory.GetDirectories(stage)
                    .Where(folder => File.Exists(Path.Combine(folder, "SKILL.md"))).ToList();
                if (File.Exists(Path.Combine(stage, "SKILL.md"))) candidates.Add(stage);
                if (candidates.Count != 1)
                    throw new IOException("El ZIP debe contener una sola skill, con SKILL.md en la raíz o en una carpeta principal.");
                return ImportFolder(candidates[0], destination);
            }
            finally { Directory.Delete(stage, true); }
        }

        static Copy ImportFolder(string folder, SkillRoot destination)
        {
            string source = Path.Combine(folder, "SKILL.md");
            if (!File.Exists(source)) throw new IOException("La carpeta elegida debe contener SKILL.md.");
            if (Library.IsLink(folder) || Library.IsLink(source)) throw new IOException("Elige la carpeta y el archivo originales.");
            string text = File.ReadAllText(source);
            var manifest = Manifest.Read(text);
            string issue = manifest.RequiredProblem();
            if (issue.Length != 0) throw new IOException(issue);
            string target = Library.Destination(destination, manifest.Name);
            if (Directory.Exists(target) || File.Exists(target))
                throw new IOException("Ya hay una copia local de " + manifest.Name + ". Puedes abrirla en la biblioteca.");
            Library.Install(source, text, destination, manifest.Name, null);
            return Library.Read(Path.Combine(target, "SKILL.md"), destination);
        }

        const long MaxImportBytes = 256L * 1024 * 1024;
        static readonly Regex ReservedZipName = new Regex(@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static void ExtractSkillZip(string zip, string stage, long limit = MaxImportBytes)
        {
            using (FileStream file = File.OpenRead(zip))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Read))
            {
                if (archive.Entries.Count > 2048) throw new IOException("El ZIP supera los 2048 archivos y carpetas permitidos.");
                long bytes = 0;
                var buffer = new byte[65536];
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 ||
                        (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                        throw new IOException("El ZIP incluye un enlace: " + entry.FullName);
                    string relative = entry.FullName.Replace('\\', '/');
                    bool directory = relative.EndsWith("/", StringComparison.Ordinal);
                    if (directory) relative = relative.Substring(0, relative.Length - 1);
                    string[] parts = relative.Split('/');
                    if (parts.Any(part => part.Length == 0 || part == "." || part == ".." ||
                        part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal) ||
                        part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || ReservedZipName.IsMatch(part)))
                        throw new IOException("El ZIP contiene una ruta no válida: " + entry.FullName);
                    string output = Path.GetFullPath(Path.Combine(stage, Path.Combine(parts)));
                    if (!output.StartsWith(stage + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !seen.Add(output))
                        throw new IOException("El ZIP contiene una ruta duplicada o fuera del paquete.");
                    if (directory) { Directory.CreateDirectory(output); continue; }
                    if (entry.Length > limit - bytes)
                        throw new IOException("El ZIP supera el límite de " + (limit / (1024 * 1024)) + " MB descomprimidos.");
                    Directory.CreateDirectory(Path.GetDirectoryName(output));
                    using (Stream input = entry.Open())
                    using (FileStream target = File.Open(output, FileMode.CreateNew))
                    {
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                        {
                            bytes += read;
                            if (bytes > limit) throw new IOException("El ZIP supera el límite de " + (limit / (1024 * 1024)) + " MB descomprimidos.");
                            target.Write(buffer, 0, read);
                        }
                    }
                }
            }
        }
    }
}

