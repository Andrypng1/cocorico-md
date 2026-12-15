using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Cocorico
{
    sealed partial class App
    {
        const string UpdateUrl = "https://example.com/cocorico/version.json";
        const long DownloadLimit = 10 * 1024 * 1024;
        Uri appUpdateLink;
        Dictionary<string, SourceRecord> sourceRecords = new Dictionary<string, SourceRecord>(StringComparer.OrdinalIgnoreCase);

        sealed class SourceRecord
        {
            public SourceRecord() { }
            public string Url { get; set; }
            public string Date { get; set; }
        }

        sealed class ReleaseInfo
        {
            public ReleaseInfo() { }
            public string version { get; set; }
            public string url { get; set; }
            public string notes { get; set; }
        }

        sealed class RemoteLink
        {
            public Uri Url;
            public bool Raw, Repo;
            public string[] Folder;
        }

        sealed class DownloadedSkill
        {
            public string Stage;
            public Copy Copy;
            public bool Raw;
        }

        string SourcesPath { get { return Path.Combine(library.Data, "sources.json"); } }

        void LoadSources()
        {
            try
            {
                var data = ReadJson<Dictionary<string, SourceRecord>>(SourcesPath);
                if (data != null)
                    sourceRecords = new Dictionary<string, SourceRecord>(data, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception error) { LogError(library.Data, error); }
        }

        void RecordSource(string key, string url)
        {
            var updated = new Dictionary<string, SourceRecord>(sourceRecords, StringComparer.OrdinalIgnoreCase);
            updated[key] = new SourceRecord { Url = url, Date = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) };
            SaveJson(SourcesPath, updated);
            sourceRecords = updated;
        }

        void UpdateSourceControl()
        {
            SourceRecord source;
            var button = Get<Button>("CheckSource");
            bool known = active != null && sourceRecords.TryGetValue(active.Key, out source) && source != null;
            button.Visibility = known ? Visibility.Visible : Visibility.Collapsed;
            button.ToolTip = known ? sourceRecords[active.Key].Url : null;
            button.IsEnabled = known && !scanning && !copying;
        }

        static Uri SecureUrl(string value)
        {
            Uri uri;
            if (!Uri.TryCreate(value, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps ||
                uri.Host.Length == 0 || uri.UserInfo.Length != 0)
                throw new IOException("Usa una URL HTTPS sin credenciales.");
            return uri;
        }

        static RemoteLink ResolveRemote(string value)
        {
            value = value.Trim();
            if (System.Text.RegularExpressions.Regex.IsMatch(value, @"^[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9_.-]+$"))
                value = "https://github.com/" + value;
            Uri uri = SecureUrl(value);
            string[] parts = uri.AbsolutePath.Trim('/').Split('/').Select(Uri.UnescapeDataString).ToArray();
            string leaf = parts.Last();
            bool zip = leaf.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
            bool raw = Same(leaf, "SKILL.md");
            if (!Same(uri.Host, "github.com") || zip)
            {
                if (!zip && !raw) throw new IOException("El enlace directo debe apuntar a SKILL.md o a un ZIP.");
                return new RemoteLink { Url = uri, Raw = raw };
            }
            if (parts.Length < 2 || !System.Text.RegularExpressions.Regex.IsMatch(parts[0], @"^[A-Za-z0-9][A-Za-z0-9-]*$") ||
                !System.Text.RegularExpressions.Regex.IsMatch(parts[1], @"^[A-Za-z0-9_.-]+$") || parts[1] == "." || parts[1] == "..")
                throw new IOException("Indica un repositorio de GitHub válido.");
            string repo = parts[0] + "/" + parts[1];
            if (parts.Length == 2)
                return new RemoteLink { Url = new Uri("https://api.github.com/repos/" + repo + "/zipball"), Repo = true };
            if (parts.Length < 4 || !(parts[2] == "tree" || parts[2] == "blob" && raw))
                throw new IOException("Usa la URL del repositorio, de una carpeta o de un archivo SKILL.md.");
            string[] folder = parts.Skip(4).ToArray();
            if (parts[3].Length == 0 || folder.Any(segment => segment.Length == 0 || segment == "." || segment == ".." ||
                segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                throw new IOException("La ruta de la skill en GitHub no es válida.");
            if (parts[2] == "blob")
                return new RemoteLink { Url = new Uri("https://raw.githubusercontent.com/" + repo + "/" +
                    Uri.EscapeDataString(parts[3]) + "/" + String.Join("/", folder.Select(Uri.EscapeDataString))), Raw = true };
            return new RemoteLink { Url = new Uri("https://api.github.com/repos/" + repo + "/zipball/" + Uri.EscapeDataString(parts[3])),
                Repo = true, Folder = folder };
        }

        static void CheckDownloadSize(long bytes)
        {
            if (bytes > DownloadLimit) throw new IOException("La descarga supera el límite de 10 MB.");
        }

        static void ReadLimited(Stream input, Stream output, long contentLength)
        {
            CheckDownloadSize(contentLength);
            var buffer = new byte[65536];
            long total = 0;
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                CheckDownloadSize(total);
                output.Write(buffer, 0, read);
            }
        }

        static void Download(Uri url, Stream output, string githubToken = null)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            var clock = Stopwatch.StartNew();
            for (int redirect = 0; redirect <= 5; redirect++)
            {
                int remaining = 30000 - (int)clock.ElapsedMilliseconds;
                if (remaining <= 0) throw new IOException("La descarga superó los 30 segundos.");
                var request = (HttpWebRequest)WebRequest.Create(SecureUrl(url.AbsoluteUri));
                request.AllowAutoRedirect = false;
                request.Timeout = request.ReadWriteTimeout = remaining;
                request.UserAgent = "Cocorico-MD";
                if (!String.IsNullOrWhiteSpace(githubToken) && url.Host == "api.github.com")
                    request.Headers[HttpRequestHeader.Authorization] = "Bearer " + githubToken;
                using (var timeout = new Timer(state => request.Abort(), null, remaining, Timeout.Infinite))
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    int code = (int)response.StatusCode;
                    if (code >= 300 && code < 400)
                    {
                        string location = response.Headers[HttpResponseHeader.Location];
                        if (String.IsNullOrEmpty(location)) throw new IOException("Redirección sin destino.");
                        url = SecureUrl(new Uri(url, location).AbsoluteUri);
                        continue;
                    }
                    using (Stream input = response.GetResponseStream()) ReadLimited(input, output, response.ContentLength);
                    return;
                }
            }
            throw new IOException("Demasiadas redirecciones al descargar la skill.");
        }

        static string RemoteManifestFolder(string stage, RemoteLink link)
        {
            var directories = Directory.GetDirectories(stage);
            if (link.Repo)
            {
                if (directories.Length != 1) throw new IOException("El ZIP del repositorio tiene un formato inesperado.");
                string root = directories[0];
                if (link.Folder != null && link.Folder.Length > 0)
                    return Path.Combine(root, Path.Combine(link.Folder));
                if (File.Exists(Path.Combine(root, "SKILL.md"))) return root;
                string[] manifests = Directory.GetFiles(root, "SKILL.md", SearchOption.AllDirectories);
                if (manifests.Length == 1) return Path.GetDirectoryName(manifests[0]);
                throw new IOException("Indica la carpeta exacta de la skill en GitHub.");
            }
            var candidates = directories.Where(path => File.Exists(Path.Combine(path, "SKILL.md"))).ToList();
            if (File.Exists(Path.Combine(stage, "SKILL.md"))) candidates.Add(stage);
            if (candidates.Count != 1)
                throw new IOException("El ZIP debe contener una sola skill. En GitHub puedes indicar la carpeta exacta.");
            return candidates[0];
        }

        DownloadedSkill DownloadSkill(string input)
        {
            RemoteLink link = ResolveRemote(input);
            string stage = Path.Combine(library.Data, ".remote-" + Guid.NewGuid().ToString("N"));
            string package = Path.Combine(stage, "package");
            Directory.CreateDirectory(package);
            try
            {
                string file = link.Raw ? Path.Combine(package, "SKILL.md") : Path.Combine(stage, "package.zip");
                string temporary = file + ".tmp";
                using (var stream = File.Open(temporary, FileMode.CreateNew)) Download(link.Url, stream);
                File.Move(temporary, file);
                if (!link.Raw)
                {
                    ExtractSkillZip(file, package, DownloadLimit);
                    package = RemoteManifestFolder(package, link);
                }
                string manifest = Path.Combine(package, "SKILL.md");
                if (!File.Exists(manifest)) throw new IOException("La carpeta de origen no incluye SKILL.md.");
                var copy = Library.Read(manifest, new SkillRoot("Origen remoto", "Descarga", package));
                string issue = Manifest.Read(copy.Text).RequiredProblem();
                if (issue.Length != 0) throw new IOException(issue);
                return new DownloadedSkill { Stage = stage, Copy = copy, Raw = link.Raw };
            }
            catch { CleanRemote(stage); throw; }
        }

        void CleanRemote(string path)
        {
            try
            {
                if (Directory.Exists(path) && Same(Path.GetDirectoryName(path), Path.GetFullPath(library.Data)) &&
                    System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path), @"^\.remote-[a-f0-9]{32}$") && !Library.IsLink(path))
                    Directory.Delete(path, true);
            }
            catch (Exception error) { LogError(library.Data, error); }
        }

        void ImportFromUrl()
        {
            var dialog = Panel("Desde URL o GitHub", 605, 320);
            var area = new DockPanel { Margin = new Thickness(20) };
            dialog.Content = area;
            var input = new TextBox { MaxLength = 3300, Margin = new Thickness(0, 8, 0, 10) };
            var warning = Label("");
            warning.Foreground = CatalogAlert;
            var buttons = PanelActions(dialog, () =>
            {
                try { ResolveRemote(input.Text); dialog.DialogResult = true; }
                catch (Exception error) { warning.Text = error.Message; }
            }, "Importar");
            DockPanel.SetDock(buttons, Dock.Bottom);
            area.Children.Add(buttons);
            var fields = new StackPanel();
            area.Children.Add(fields);
            fields.Children.Add(Label("Enlace HTTPS o repositorio usuario/repo"));
            fields.Children.Add(input);
            fields.Children.Add(warning);
            dialog.Loaded += (s, e) => input.Focus();
            if (!ShowPanel(dialog)) return;
            ImportRemote(input.Text.Trim());
        }

        void ImportRemote(string url)
        {
            if (copying || !CanLeave()) return;
            StartRemoteWork("Descargando skill…");
            Work(() =>
            {
                var fetched = DownloadSkill(url);
                try { return ImportFolder(Path.GetDirectoryName(fetched.Copy.File), library.Drafts); }
                finally { CleanRemote(fetched.Stage); }
            }, copy =>
            {
                try { RecordSource(copy.Key, ResolveInputUrl(url)); Show(copy); importedHighlight = copy.Key; RememberSkill(copy.Key); }
                finally { FinishPackage("Skill importada · Usa Instalar en… para elegir el agente.", true); }
            }, RemoteError);
        }

        static string ResolveInputUrl(string value)
        {
            Uri uri;
            return Uri.TryCreate(value, UriKind.Absolute, out uri) ? SecureUrl(value).AbsoluteUri : "https://github.com/" + value;
        }

        void StartRemoteWork(string status)
        {
            copying = true;
            EnableActions();
            Status(status);
        }

        void RemoteError(Exception error)
        {
            FinishPackage("Error de descarga · Registro: " + LogPath(library.Data), false);
            Report(error);
        }

        void CheckSourceUpdate()
        {
            SourceRecord source;
            if (scanning || copying || active == null || !sourceRecords.TryGetValue(active.Key, out source) || source == null) return;
            if (Dirty) throw new IOException("Guarda los cambios del editor antes de buscar una actualización.");
            Copy local = active;
            StartRemoteWork("Buscando cambios en el origen…");
            Work(() =>
            {
                var downloaded = DownloadSkill(source.Url);
                try
                {
                    if (!Same(downloaded.Copy.Key, local.Key)) throw new IOException("El origen devolvió otra skill.");
                    EnsureCurrent(local.File, local.Text);
                    return downloaded;
                }
                catch { CleanRemote(downloaded.Stage); throw; }
            }, fetched =>
            {
                bool handedOff = false;
                try
                {
                    if (fetched.Raw && fetched.Copy.Text == local.Text)
                    { FinishPackage("La versión del origen coincide.", false); return; }
                    if (ShowComparison(new List<Copy> { local, fetched.Copy }, local, fetched.Copy) == null)
                    { FinishPackage("Actualización cancelada.", false); return; }
                    copying = false;
                    EnableActions();
                    handedOff = true;
                    PackageJob("Preparando actualización…", () => PlanSourceUpdate(local, fetched),
                        () => RecordSource(local.Key, source.Url), () => CleanRemote(fetched.Stage));
                }
                catch (Exception error) { RemoteError(error); }
                finally { if (!handedOff) CleanRemote(fetched.Stage); }
            }, RemoteError);
        }

        PackageReview PlanSourceUpdate(Copy local, DownloadedSkill fetched)
        {
            EnsureCurrent(local.File, local.Text);
            string hash = Library.Fingerprint(Path.GetDirectoryName(local.File));
            string source = fetched.Raw ? local.File : fetched.Copy.File;
            var review = PlanPackage(source, new string[0], Path.GetDirectoryName(local.File), true, "Actualizar skill");
            review.Commit = () =>
            {
                review.CheckSource();
                EnsureCurrent(local.File, local.Text);
                string backup = Library.Install(source, fetched.Copy.Text, local, hash, LogPackageError);
                return backup.Length == 0 ? "La versión del origen coincide." : "Skill actualizada con respaldo.";
            };
            return review;
        }

        static bool NewerVersion(string candidate, Version current)
        {
            Version remote;
            return Version.TryParse(candidate, out remote) && remote.CompareTo(current) > 0;
        }

        void CheckAppUpdate()
        {
            if (!updateAtStartup || Same(UpdateUrl, "https://example.com/cocorico/version.json")) return; // Activar al publicar un canal HTTPS real.
            string stamp = Path.Combine(library.Data, "app-update-check");
            Work(() =>
            {
                Uri channel = SecureUrl(UpdateUrl);
                DateTimeOffset last;
                if (File.Exists(stamp) && DateTimeOffset.TryParse(File.ReadAllText(stamp), CultureInfo.InvariantCulture, DateTimeStyles.None, out last) &&
                    DateTimeOffset.UtcNow - last < TimeSpan.FromHours(24)) return null;
                Library.Save(stamp, DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                using (var content = new MemoryStream())
                {
                    Download(channel, content);
                    var release = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<ReleaseInfo>(
                        System.Text.Encoding.UTF8.GetString(content.ToArray()).TrimStart('\uFEFF'));
                    if (release == null || !NewerVersion(release.version, Assets.GetName().Version)) return null;
                    SecureUrl(release.url);
                    return release;
                }
            }, release =>
            {
                if (release == null) return;
                appUpdateLink = SecureUrl(release.url);
                var button = Get<Button>("AppUpdate");
                button.Content = "Versión " + release.version;
                button.ToolTip = release.notes;
                button.Visibility = Visibility.Visible;
            }, error => LogError(library.Data, error));
        }

        void OpenAppUpdate()
        {
            if (appUpdateLink != null) Process.Start(appUpdateLink.AbsoluteUri);
        }
    }
}

