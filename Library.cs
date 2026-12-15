using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Cocorico
{
    sealed class Manifest
    {
        public string Name = "";
        public string Description = "";
        public string Body;

        public static Manifest Read(string text)
        {
            var result = new Manifest { Body = text };
            string[] lines = text.TrimStart('\uFEFF').Replace("\r\n", "\n").Split('\n');
            if (lines.Length < 2 || lines[0].TrimEnd() != "---") return result;
            int end = Array.FindIndex(lines, 1, line => line.TrimEnd() == "---" || line.TrimEnd() == "...");
            if (end < 0) return result;

            for (int i = 1; i < end; i++)
            {
                Match field = Regex.Match(lines[i], @"^(name|description):[ \t]*(.*)$");
                if (!field.Success) continue;
                string value = field.Groups[2].Value.Trim();
                if (Regex.IsMatch(value, @"^[>|][-+]?[1-9]?(?:\s*#.*)?$") || value.Length == 0)
                {
                    var block = new List<string>();
                    while (i + 1 < end && (lines[i + 1].Length == 0 || Char.IsWhiteSpace(lines[i + 1][0])))
                        block.Add(lines[++i].Trim());
                    value = String.Join(" ", block).Trim();
                }
                else if (value.StartsWith("'") || value.StartsWith("\""))
                {
                    Match quoted = Regex.Match(value, @"^(?:'((?:''|[^'])*)'|""((?:\\.|[^""\\])*)"")(?:\s*#.*)?$");
                    if (quoted.Success)
                        value = quoted.Groups[1].Success ? quoted.Groups[1].Value.Replace("''", "'")
                            : Regex.Replace(quoted.Groups[2].Value, @"\\([""\\nt])", m =>
                              m.Groups[1].Value == "n" ? "\n" : m.Groups[1].Value == "t" ? "\t" : m.Groups[1].Value);
                }
                else
                {
                    value = Regex.Replace(value, @"\s+#.*$", "").Trim();
                    while (i + 1 < end && lines[i + 1].Length > 0 && Char.IsWhiteSpace(lines[i + 1][0]))
                        value += " " + lines[++i].Trim();
                }
                if (field.Groups[1].Value == "name") result.Name = value;
                else result.Description = value;
            }

            result.Body = String.Join("\n", lines.Skip(end + 1)).TrimStart('\n');
            return result;
        }

        public static bool ValidName(string name)
        {
            return name.Length <= 64 && Regex.IsMatch(name, @"^[a-z0-9]+(?:-[a-z0-9]+)*\z")
                && !Regex.IsMatch(name, @"^(con|prn|aux|nul|com[1-9]|lpt[1-9])$");
        }

        public string RequiredProblem()
        {
            if (!ValidName(Name)) return "El campo name debe tener de 1 a 64 caracteres: minúsculas, números y guiones simples.";
            if (String.IsNullOrWhiteSpace(Description) || Description.Length > 1024)
                return "El campo description debe tener entre 1 y 1024 caracteres.";
            return "";
        }

    }

    sealed class SkillRoot
    {
        public readonly string Agent;
        public readonly string Scope;
        public readonly string Folder;
        public SkillRoot(string agent, string scope, string folder)
        {
            Agent = agent;
            Scope = scope;
            string absolute = Path.GetFullPath(folder);
            Folder = absolute == Path.GetPathRoot(absolute) ? absolute :
                absolute.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        public string Label { get { return Agent + " · " + Scope; } }
    }

    sealed class Copy
    {
        public string File;
        public string Text;
        public DateTime Modified;
        public SkillRoot Root;
        public string Key;
        public string Description;
        public string CatalogIssue;
        public string Label { get { return Root == null ? "Archivo externo" : Root.Label; } }
        public string AssistantLabel { get { return Key + " · " + Label; } }
    }

    sealed class Library
    {
        public const string Local = "Biblioteca local";
        public readonly string Data;
        public readonly string Home;
        public string Project = "";
        public readonly List<SkillRoot> Custom = new List<SkillRoot>();

        public Library(string data, string home)
        {
            Data = data;
            Home = home;
        }

        public SkillRoot Drafts { get { return new SkillRoot(Local, "Borradores", Path.Combine(Data, "skills")); } }
        public List<SkillRoot> Roots()
        {
            string claude = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            if (String.IsNullOrWhiteSpace(claude)) claude = Path.Combine(Home, ".claude");
            var roots = new List<SkillRoot> { Drafts,
                new SkillRoot("Codex", "Usuario", Path.Combine(Home, ".agents", "skills")),
                new SkillRoot("Claude Code", "Usuario", Path.Combine(claude, "skills")) };

            string chatgpt = Path.Combine(Home, ".chatgpt", "skills");
            if (Directory.Exists(chatgpt)) roots.Add(new SkillRoot("ChatGPT", "Usuario", chatgpt));
            if (Project.Length != 0)
            {
                string projectChatgpt = Path.Combine(Project, ".chatgpt", "skills");
                if (Directory.Exists(projectChatgpt)) roots.Add(new SkillRoot("ChatGPT", "Proyecto", projectChatgpt));
            }

            string codex = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (String.IsNullOrWhiteSpace(codex)) codex = Path.Combine(Home, ".codex");
            var alternate = new SkillRoot("Codex", "Carpeta heredada", Path.Combine(codex, "skills"));
            if (Directory.Exists(alternate.Folder)) roots.Add(alternate);
            if (Project.Length != 0)
            {
                roots.Add(new SkillRoot("Codex", "Proyecto", Path.Combine(Project, ".agents", "skills")));
                roots.Add(new SkillRoot("Claude Code", "Proyecto", Path.Combine(Project, ".claude", "skills")));
                var inherited = new List<SkillRoot>();
                var current = new DirectoryInfo(Project);
                while (!Directory.Exists(Path.Combine(current.FullName, ".git"))
                    && !File.Exists(Path.Combine(current.FullName, ".git")) && current.Parent != null)
                {
                    current = current.Parent;
                    foreach (string agent in new[] { "Codex", "Claude Code" })
                    {
                        string folder = Path.Combine(current.FullName, agent == "Codex" ? ".agents" : ".claude", "skills");
                        if (Directory.Exists(folder)) inherited.Add(new SkillRoot(agent, "Proyecto · " + current.Name, folder));
                    }
                }
                if (Directory.Exists(Path.Combine(current.FullName, ".git")) ||
                    File.Exists(Path.Combine(current.FullName, ".git"))) roots.AddRange(inherited);
            }

            return roots.Concat(Custom).GroupBy(root => root.Agent + "|" + root.Folder, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First()).ToList();
        }

        public static List<Copy> Scan(IEnumerable<SkillRoot> roots, List<Exception> errors)
        {
            var found = new List<Copy>();
            foreach (SkillRoot root in roots)
            {
                if (!Directory.Exists(root.Folder)) continue;
                try { ScanFolder(root, root.Folder, found, errors, 0); }
                catch (Exception ex) { RecordIO(ex, errors, root.Folder); }
            }
            return found;
        }

        static void ScanFolder(SkillRoot root, string folder, List<Copy> found, List<Exception> errors, int depth)
        {
            foreach (string child in Directory.GetDirectories(folder))
            {
                if (Path.GetFileName(child).StartsWith(".", StringComparison.Ordinal)) continue;
                try
                {
                    string file = Path.Combine(child, "SKILL.md");
                    if (File.Exists(file)) found.Add(Read(file, root));
                    else if (depth < 12 && root.Agent == "Codex" && !IsLink(child))
                        ScanFolder(root, child, found, errors, depth + 1);
                }
                catch (Exception ex) { RecordIO(ex, errors, child); }
            }
        }

        static void RecordIO(Exception error, List<Exception> errors, string path)
        {
            if (!(error is IOException) && !(error is UnauthorizedAccessException)) throw error;
            errors.Add(new IOException(path + " — " + error.Message, error));
        }

        public static Copy Read(string file, SkillRoot root)
        {
            string text = File.ReadAllText(file);
            Manifest metadata = Manifest.Read(text);
            return new Copy { File = file, Root = root, Text = text,
                Key = Manifest.ValidName(metadata.Name) ? metadata.Name : Path.GetFileName(Path.GetDirectoryName(file)),
                Description = metadata.Description, Modified = File.GetLastWriteTime(file) };
        }

        public static bool IsLink(string path)
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }

        public static void Save(string path, string contents)
        {
            string folder = Path.GetDirectoryName(path);
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, ".cocorico-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temp, contents, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    if (IsLink(path)) throw new IOException("SKILL.md es un enlace. Abre su archivo de origen para guardarlo.");
                    File.Replace(temp, path, null);
                }
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        static IEnumerable<string> Entries(string folder)
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(folder))
            {
                if (Path.GetFileName(entry).Equals(".git", StringComparison.OrdinalIgnoreCase)) continue;
                if (IsLink(entry)) throw new IOException("El paquete contiene un enlace: " + entry);
                yield return entry;
                if (Directory.Exists(entry))
                    foreach (string child in Entries(entry)) yield return child;
            }
        }

        static readonly HashSet<string> ScriptExtensions = new HashSet<string>(
            new[] { ".ps1", ".bat", ".cmd", ".sh", ".exe", ".dll", ".vbs", ".js", ".py" }, StringComparer.OrdinalIgnoreCase);

        public static bool IsScript(string path) { return ScriptExtensions.Contains(Path.GetExtension(path)); }

        public static string[] PackageFiles(string source, IEnumerable<string> attachments)
        {
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "SKILL.md" };
            if (source != null)
            {
                string folder = Path.GetDirectoryName(source);
                if (IsLink(folder)) throw new IOException("Abre la carpeta original de la skill para copiar el paquete.");
                foreach (string file in Entries(folder).Where(File.Exists))
                    files.Add(file.Substring(folder.Length + 1));
            }
            files.UnionWith(attachments);
            return files.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public static string Fingerprint(string folder)
        {
            if (IsLink(folder)) throw new IOException("La carpeta es un enlace: " + folder);
            using (var sha = SHA256.Create())
            {
                var lines = new List<string>();
                foreach (string path in Entries(folder).OrderBy(entry => entry, StringComparer.Ordinal))
                {
                    string relative = path.Substring(folder.Length + 1);
                    if (Directory.Exists(path)) { lines.Add("D " + relative); continue; }
                    using (var stream = File.OpenRead(path))
                        lines.Add("F " + relative + " " + Convert.ToBase64String(sha.ComputeHash(stream)));
                }
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(String.Join("\n", lines))));
            }
        }

        public static string Destination(SkillRoot root, string name)
        {
            if (!Manifest.ValidName(name)) throw new IOException("El nombre de la skill no es válido.");
            if (root.Agent == "Claude Code" && (name == "synced" || name == "anthropic-skills"))
                throw new IOException("Claude Code reserva ese nombre. Cambia el campo name antes de instalar.");
            return Path.Combine(root.Folder, name);
        }

        public static string Install(string source, string text, SkillRoot root, string name, string expected,
            IDictionary<string, string> attachments = null, Action<Exception> log = null)
        {
            return WritePackage(source, text, Destination(root, name), expected, attachments, false, false, log);
        }

        public static string Install(string source, string text, Copy destination, string expected, Action<Exception> log = null)
        {
            return WritePackage(source, text, Path.GetDirectoryName(destination.File), expected, null, false, false, log);
        }

        public static string Restore(string backup, Copy destination, string expected, Action<Exception> log = null)
        {
            return WritePackage(Path.Combine(backup, "SKILL.md"), null, Path.GetDirectoryName(destination.File),
                expected, null, false, true, log);
        }

        public static string Export(string source, string text, string folder, string name, IDictionary<string, string> attachments)
        {
            var destination = new SkillRoot("Exportación", "Carpeta", folder);
            string target = Destination(destination, name);
            if (Directory.Exists(target) || File.Exists(target))
                throw new IOException("Ya existe " + target + ". Elige otra ubicación para exportar.");
            WritePackage(source, text, target, null, attachments, true, false, null);
            return target;
        }

        public static void SaveWithAttachments(string source, string text, IDictionary<string, string> attachments)
        {
            string folder = Path.GetDirectoryName(source);
            if (IsLink(folder)) throw new IOException("Abre la carpeta original para guardar los archivos.");
            var copied = new List<string>();
            try
            {
                foreach (var attachment in attachments)
                {
                    string file = Path.Combine(folder, attachment.Key);
                    string parent = Path.GetDirectoryName(file);
                    if (!String.Equals(Path.GetDirectoryName(parent), folder, StringComparison.OrdinalIgnoreCase) ||
                        (Directory.Exists(parent) && IsLink(parent)) || IsLink(attachment.Value))
                        throw new IOException("No se puede añadir el archivo: " + attachment.Key);
                    Directory.CreateDirectory(parent);
                    string temporary = Path.Combine(parent, ".cocorico-" + Guid.NewGuid().ToString("N"));
                    try
                    {
                        File.Copy(attachment.Value, temporary);
                        File.Move(temporary, file);
                        copied.Add(file);
                    }
                    finally { if (File.Exists(temporary)) File.Delete(temporary); }
                }
                Save(source, text);
            }
            catch
            {
                foreach (string file in copied) File.Delete(file);
                throw;
            }
        }

        static string WorkingParent(string target)
        {
            string parent = Path.GetDirectoryName(target);
            return IsLink(parent) ? parent : Path.GetDirectoryName(parent) ?? parent;
        }

        static string BackupPrefix(string target)
        {
            using (var sha = SHA256.Create())
            {
                string key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(target.ToUpperInvariant())))
                    .Replace("-", "").Substring(0, 16);
                return Path.GetFileName(target) + "-" + key + "-";
            }
        }

        public static List<DirectoryInfo> Backups(string target)
        {
            if (!Directory.Exists(Path.GetDirectoryName(target))) return new List<DirectoryInfo>();
            var parent = new DirectoryInfo(Path.Combine(WorkingParent(target), ".cocorico-respaldos"));
            if (!parent.Exists) return new List<DirectoryInfo>();
            if (IsLink(parent.FullName)) throw new IOException("La carpeta de respaldos es un enlace: " + parent.FullName);
            string prefix = BackupPrefix(target), legacy = Path.GetFileName(target) + "-";
            bool canAssignLegacy = !parent.Parent.EnumerateDirectories().Any(entry =>
                !entry.Name.StartsWith(".", StringComparison.Ordinal) &&
                !String.Equals(entry.FullName, Path.GetDirectoryName(target), StringComparison.OrdinalIgnoreCase) &&
                File.Exists(Path.Combine(entry.FullName, Path.GetFileName(target), "SKILL.md")));
            Guid id;
            return parent.EnumerateDirectories().Where(entry =>
                ((entry.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                    Guid.TryParseExact(entry.Name.Substring(prefix.Length), "N", out id)) ||
                 (canAssignLegacy && entry.Name.StartsWith(legacy, StringComparison.OrdinalIgnoreCase) &&
                    Guid.TryParseExact(entry.Name.Substring(legacy.Length), "N", out id))) &&
                !IsLink(entry.FullName) && File.Exists(Path.Combine(entry.FullName, "SKILL.md")))
                .OrderByDescending(entry => entry.CreationTimeUtc).ThenByDescending(entry => entry.Name).ToList();
        }

        static string WritePackage(string source, string text, string target, string expected,
            IDictionary<string, string> attachments, bool export, bool keepManifestBytes, Action<Exception> log)
        {
            string targetParent = Path.GetDirectoryName(target);
            string sourceRoot = source == null ? null : Path.GetDirectoryName(source);
            if (sourceRoot != null)
            {
                if (IsLink(sourceRoot)) throw new IOException("Abre la carpeta original de la skill para copiar el paquete.");
                if (target.StartsWith(sourceRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("El destino está dentro de la carpeta de origen. Elige otra carpeta.");
            }
            Directory.CreateDirectory(targetParent);

            string parent = export ? targetParent : WorkingParent(target);
            string stage = Path.Combine(parent, ".cocorico-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                if (sourceRoot != null)
                {
                    foreach (string entry in Entries(sourceRoot))
                    {
                        string relative = entry.Substring(sourceRoot.Length + 1);
                        if (relative.Equals("SKILL.md", StringComparison.OrdinalIgnoreCase)) continue;
                        string to = Path.Combine(stage, relative);
                        if (Directory.Exists(entry))
                        {
                            if (!export) Directory.CreateDirectory(to);
                        }
                        else
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(to));
                            File.Copy(entry, to);
                        }
                    }
                }
                if (attachments != null)
                {
                    foreach (var attachment in attachments)
                    {
                        string to = Path.GetFullPath(Path.Combine(stage, attachment.Key));
                        if (!to.StartsWith(stage + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                            File.Exists(to) || Directory.Exists(to) || IsLink(attachment.Value))
                            throw new IOException("No se puede añadir el archivo: " + attachment.Key);
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        File.Copy(attachment.Value, to);
                    }
                }
                if (keepManifestBytes) File.Copy(source, Path.Combine(stage, "SKILL.md"));
                else Save(Path.Combine(stage, "SKILL.md"), text);

                if (Directory.Exists(target))
                {
                    if (expected == null || Fingerprint(target) != expected)
                        throw new IOException("El destino cambió. Actualiza la biblioteca y vuelve a intentar.");
                    if (Fingerprint(stage) == expected) return "";
                    string backupFolder = Path.Combine(parent, ".cocorico-respaldos");
                    Directory.CreateDirectory(backupFolder);
                    if (IsLink(backupFolder)) throw new IOException("La carpeta de respaldos es un enlace: " + backupFolder);
                    string backup = Path.Combine(backupFolder, BackupPrefix(target) + Guid.NewGuid().ToString("N"));
                    Directory.Move(target, backup);
                    try
                    {
                        if (Fingerprint(backup) != expected)
                            throw new IOException("El destino cambió durante el reemplazo. Actualiza la biblioteca.");
                        Directory.Move(stage, target);
                    }
                    catch
                    {
                        if (!Directory.Exists(target) && !File.Exists(target)) Directory.Move(backup, target);
                        throw;
                    }
                    try
                    {
                        Directory.SetCreationTimeUtc(backup, DateTime.UtcNow);
                        foreach (DirectoryInfo outdated in Backups(target).Where(entry =>
                            !String.Equals(entry.FullName, backup, StringComparison.OrdinalIgnoreCase)).Skip(4))
                        {
                            string path = outdated.FullName;
                            if (!String.Equals(Path.GetDirectoryName(path), backupFolder, StringComparison.OrdinalIgnoreCase))
                                throw new IOException("El respaldo no está en la carpeta esperada.");
                            CheckBackupTree(path);
                            Directory.Delete(path, true);
                        }
                    }
                    catch (Exception error)
                    {
                        if (log != null) log(error);
                        else System.Diagnostics.Trace.TraceError(error.ToString());
                    }
                    return backup;
                }
                if (expected != null) throw new IOException("El destino desapareció. Vuelve a intentar.");
                Directory.Move(stage, target);
                return "";
            }
            finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
        }

        static void CheckBackupTree(string folder)
        {
            if (IsLink(folder)) throw new IOException("El respaldo contiene un enlace: " + folder);
            foreach (string child in Directory.EnumerateFileSystemEntries(folder))
            {
                if (IsLink(child)) throw new IOException("El respaldo contiene un enlace: " + child);
                if (Directory.Exists(child)) CheckBackupTree(child);
            }
        }
    }
}

