using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace Cocorico
{
    sealed partial class App
    {
        const string GithubApi = "https://api.github.com/";
        const string Github = "https://github.com/";
        StackPanel discoverResults;

        bool discovering;
        string discoveryToken;

        public sealed class CatalogEntry
        {
            public string slug { get; set; }
            public string skillId { get; set; }
            public string name { get; set; }
            public string source { get; set; }
            public long installs { get; set; }
            public string CountLabel { get; set; }
        }

        public sealed class CatalogResponse
        {
            public CatalogEntry[] data { get; set; }
            public CatalogEntry[] skills { get; set; }
        }

        sealed class DiscoverySkill
        {
            public string Repository, FileUrl, FolderUrl, Name, Description, Example, Evidence;
            public int Score;
            public string Commit, DirectoryTree, FolderPath;
            public bool AtRoot;
        }

        void OpenDiscover()
        {
            if (copying || !LeaveEditor()) return;
            ShowHubPage(HubPage.Discover);
            if (discoverResults != null) return;
            var column = WorkColumn();
            Get<ScrollViewer>("DiscoverPane").Content = column;
            var header = PageHeader(column, "Descubrir", "Catálogo de skills.sh");
            var searchButton = AssistantButton(HeaderActions(header), "Buscar", true);
            column.Children.Add(Label("Busca por tarea o nombre de skill"));
            var form = new DockPanel { Margin = new Thickness(0, 8, 0, 16) };
            column.Children.Add(form);
            var query = new TextBox { MaxLength = 120, ToolTip = "Busca por nombre o describe una tarea" };
            Accessible(query, "Busca por tarea o nombre de skill");
            form.Children.Add(query);

            var connection = new WrapPanel();
            column.Children.Add(connection);
            AssistantButton(connection, "Configurar acceso a GitHub…").Click += (sender, args) => Run(ConfigureDiscoveryToken);

            discoverResults = new StackPanel();
            column.Children.Add(discoverResults);
            Action search = () => SearchDiscovery(query.Text.Trim(), searchButton);
            searchButton.Click += (s, e) => search();
            query.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                search();
            };
            SearchDiscovery("", searchButton);
        }

        void ConfigureDiscoveryToken()
        {
            if (discovering) return;
            var dialog = Panel("Acceso a GitHub", 570, 330);
            var body = new StackPanel { Margin = new Thickness(24) };
            dialog.Content = body;
            body.Children.Add(Label("Puedes buscar sin cuenta. Si GitHub limita las consultas, introduce un token de acceso de GitHub para ampliar el cupo."));
            var token = new PasswordBox { Password = discoveryToken ?? "", Margin = new Thickness(0, 12, 0, 12) };
            Accessible(token, "Token de acceso de GitHub");
            body.Children.Add(token);
            body.Children.Add(Label("El token se conserva solo mientras Cocorico está abierto. Déjalo vacío para volver al acceso anónimo."));
            body.Children.Add(PanelActions(dialog, () => dialog.DialogResult = true, "Aplicar"));
            dialog.Loaded += (sender, args) => token.Focus();
            if (ShowPanel(dialog)) discoveryToken = token.Password.Trim();
            token.Clear();
        }

        void SearchDiscovery(string query, Button searchButton)
        {
            RunDiscovery(() => LoadCatalog(query), entries => RenderCatalog(entries, query), searchButton);
        }

        static CatalogEntry[] LoadCatalog(string query)
        {
            string service = Environment.GetEnvironmentVariable("COCORICO_SKILLS_CATALOG_URL");
            Uri endpoint;
            var json = new JavaScriptSerializer { MaxJsonLength = (int)DownloadLimit };
            if (Uri.TryCreate(service, UriKind.Absolute, out endpoint) && endpoint.Scheme == "https")
            {
                var response = json.Deserialize<CatalogResponse>(DiscoveryDownload(
                    endpoint.AbsoluteUri.TrimEnd('/') + "?q=" + Uri.EscapeDataString(query), null));
                return response.data ?? response.skills ?? new CatalogEntry[0];
            }
            if (query.Length != 0)
            {
                string url = "https://skills.sh/api/search?limit=16&q=" + Uri.EscapeDataString(DiscoveryNormalize(query));
                var response = json.Deserialize<CatalogResponse>(DiscoveryDownload(url, null));
                return response.skills ?? response.data ?? new CatalogEntry[0];
            }
            return ParseTrending(DiscoveryDownload("https://www.skills.sh/trending", null));
        }

        static CatalogEntry[] ParseTrending(string html)
        {
            var items = new List<CatalogEntry>();
            foreach (Match match in Regex.Matches(html,
                @"(?is)<a\b[^>]*\bhref=[""']/(?<repo>[\w.-]+/[\w.-]+)/(?<slug>[\w.-]+)[""'][^>]*>(?<body>.*?)</a>"))
            {
                string body = Regex.Replace(match.Groups["body"].Value, "<[^>]+>", " ");
                var count = Regex.Match(body.Trim(), @"\b[\d,.]+[KMB]?$", RegexOptions.IgnoreCase);
                if (!count.Success) continue;
                items.Add(new CatalogEntry { source = match.Groups["repo"].Value, slug = match.Groups["slug"].Value,
                    name = match.Groups["slug"].Value, CountLabel = count.Value });
                if (items.Count == 32) break;
            }
            if (items.Count == 0) throw new IOException("No se pudo leer el ranking de skills.sh. Puedes buscar por nombre o tarea.");
            return items.ToArray();
        }

        void RunDiscovery<T>(Func<T> work, Action<T> completed, Button button = null)
        {
            if (discovering || copying) return;
            discovering = true;
            if (button != null) button.IsEnabled = false;
            discoverResults.Children.Clear();
            discoverResults.Children.Add(DiscoveryLoading());
            Action finish = () =>
            {
                discovering = false;
                if (button != null) button.IsEnabled = true;
                discoverResults.Children.Clear();
            };
            Work(work, result => { finish(); completed(result); }, error =>
            {
                finish();
                discoverResults.Children.Add(Label(error is IOException ? error.Message : DiscoveryFailure(error)));
                LogError(library.Data, error);
            });
        }

        static string DiscoveryFailure(Exception error)
        {
            var web = error as WebException;
            var response = web == null ? null : web.Response as HttpWebResponse;
            if (response != null)
            {
                int status = (int)response.StatusCode;
                if (status == 429 || (status == 403 && response.Headers["X-RateLimit-Remaining"] == "0"))
                    return "GitHub alcanzó su límite de consultas. Configura el acceso a GitHub o vuelve a intentarlo más tarde.";
                if (status == 401) return "GitHub rechazó el token. Revisa la configuración del acceso.";
                return "GitHub respondió con un error HTTP " + status + ".";
            }
            return "No se pudo completar la consulta. Comprueba la conexión e inténtalo de nuevo.";
        }

        void RenderCatalog(CatalogEntry[] entries, string query)
        {
            var valid = entries.Where(item => item != null &&
                Regex.IsMatch(item.source ?? "", @"\A[A-Za-z0-9-]+/[A-Za-z0-9_.-]+\z") &&
                Regex.IsMatch(item.slug ?? item.skillId ?? "", @"\A[A-Za-z0-9_-][A-Za-z0-9_.-]*\z"))
                .GroupBy(item => item.source + "/" + (item.slug ?? item.skillId), StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First()).Take(16).ToList();
            discoverResults.Children.Add(Label(valid.Count == 0 ? "No encontramos skills para esta búsqueda."
                : query.Length == 0 ? "En tendencia · skills.sh" : "Resultados de skills.sh"));
            foreach (var item in valid)
            {
                string slug = item.slug ?? item.skillId;
                var details = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
                discoverResults.Children.Add(details);
                details.Children.Add(Label(String.IsNullOrWhiteSpace(item.name) ? slug : item.name));
                details.Children.Add(Label(item.source + " · " +
                    (item.CountLabel ?? item.installs.ToString("N0")) + " instalaciones"));
                var actions = new WrapPanel();
                details.Children.Add(actions);
                AssistantButton(actions, "Ver skill").Click += (sender, args) =>
                {
                    string token = discoveryToken;
                    RunDiscovery(() => InspectDiscoveryRepository(item.source, DiscoveryWords(slug), token, slug), skills =>
                    {
                        var back = AssistantButton(discoverResults, "Volver a resultados");
                        back.HorizontalAlignment = HorizontalAlignment.Left;
                        back.Click += (s, e) => { discoverResults.Children.Clear(); RenderCatalog(entries, query); };
                        if (skills.Count == 0) discoverResults.Children.Add(Label("No se encontró el SKILL.md de esta skill en su repositorio."));
                        foreach (var skill in skills) discoverResults.Children.Add(DiscoveryCard(skill, false));
                    });
                };
            }
        }

        static FrameworkElement DiscoveryLoading()
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var scene = new Canvas { Width = 97, Height = 76 };
            panel.Children.Add(scene);
            var rooster = new Viewbox { Width = 60, Height = 54, Child = Rooster() };
            Canvas.SetLeft(rooster, 3);
            Canvas.SetTop(rooster, 3);
            scene.Children.Add(rooster);
            for (int index = 0; index < 3; index++)
            {
                var kernel = new Ellipse { Width = 5, Height = 3, Fill = Brushes.Gold };
                Canvas.SetLeft(kernel, 69 + index * 8);
                Canvas.SetTop(kernel, 54 + index % 2 * 4);
                scene.Children.Add(kernel);
            }
            var status = Label("Buscando skills en GitHub…");
            status.VerticalAlignment = VerticalAlignment.Center;
            System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
            panel.Children.Add(status);
            if (!SystemParameters.ClientAreaAnimation) return panel;
            var tilt = new RotateTransform(0, 35, 43);
            rooster.RenderTransform = tilt;
            var peck = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1250),
                RepeatBehavior = RepeatBehavior.Forever };
            foreach (var step in new[] { Tuple.Create(0, 0), Tuple.Create(170, 59), Tuple.Create(340, 0),
                Tuple.Create(510, 59), Tuple.Create(710, 0), Tuple.Create(1250, 0) })
                peck.KeyFrames.Add(new EasingDoubleKeyFrame(step.Item2, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(step.Item1)),
                    new SineEase { EasingMode = EasingMode.EaseInOut }));
            panel.Loaded += (s, e) => tilt.BeginAnimation(RotateTransform.AngleProperty, peck);
            panel.Unloaded += (s, e) => tilt.BeginAnimation(RotateTransform.AngleProperty, null);
            return panel;
        }

        static string DiscoveryDownload(string url, string token)
        {
            using (var stream = new MemoryStream())
            {
                Download(new Uri(url), stream, token);
                return Encoding.UTF8.GetString(stream.ToArray()).TrimStart('\uFEFF');
            }
        }

        static readonly Dictionary<string, string> DiscoveryAliases = new Dictionary<string, string> {
                { "subtitulos", "captions" }, { "subtitular", "captions" }, { "diseno", "design" },
                { "documentos", "documents" }, { "hojas", "spreadsheet" }, { "pruebas", "testing" },
                { "interfaz", "ui" }, { "palabra", "word" }, { "palabras", "word" }, { "words", "word" },
                { "subtitles", "captions" }, { "subtitle", "captions" }, { "caption", "captions" },
                { "edicion", "editing" }, { "editar", "editing" }, { "presentaciones", "slides" }
            };

        static string DiscoveryNormalize(string value)
        {
            string folded = Regex.Replace(value.ToLowerInvariant().Normalize(NormalizationForm.FormD), @"\p{Mn}", "");
            return Regex.Replace(folded, @"\b(?:short[ -]form|short videos?|videos? cortos?|youtube shorts?|instagram reels?|tiktok)\b", "reels");
        }

        static string[] DiscoveryWords(string value, int limit = 12)
        {
            return Regex.Matches(DiscoveryNormalize(value), @"[a-z0-9]{2,}")
                .Cast<Match>().Select(match => match.Value)
                .Where(word => !(" de la el en con por una un los las para que como quiero hacer ").Contains(" " + word + " "))
                .Select(word => DiscoveryAliases.ContainsKey(word) ? DiscoveryAliases[word] : word)
                .Distinct().Take(limit).ToArray();
        }

        static int DiscoveryScore(string value, string[] words)
        {
            var terms = new HashSet<string>(DiscoveryWords(value, Int32.MaxValue));
            return words.Count(terms.Contains);
        }

        static int DiscoveryMatch(Manifest manifest, string[] words, out string excerpt)
        {
            excerpt = null;
            if (words.Length == 0) return 0;
            int summaryScore = DiscoveryScore(manifest.Name + " " + manifest.Description, words);
            var evidence = Regex.Split(manifest.Body, @"(?m)\r?\n[^\S\r\n]*\r?\n|(?=^#{1,6}[ \t])")
                .Select(block => block.Trim())
                .Where(block => block.Length >= 24 && !Regex.IsMatch(block, @"\A#[^\r\n]+\z"))
                .Select(block => new { Text = block, Score = DiscoveryScore(block, words) })
                .OrderByDescending(block => block.Score).FirstOrDefault();
            if (words.Length == 1 && summaryScore == 0 &&
                DiscoveryScore(String.Join(" ", Regex.Matches(manifest.Body, @"(?m)^#{1,6}[ \t]+[^\r\n]+")
                    .Cast<Match>().Select(heading => heading.Value)), words) == 0) return 0;
            int bodyScore = evidence == null ? 0 : evidence.Score;
            int required = words.Length >= 2 ? Math.Max(2, (words.Length + 1) / 2) : 1;
            if (Math.Max(summaryScore, bodyScore) < required) return 0;
            if (bodyScore >= required)
                excerpt = new string(Regex.Replace(evidence.Text, @"\s+", " ").Take(260).ToArray());
            return 3 * summaryScore + 2 * bodyScore;
        }

        static string DiscoveryPath(string path)
        {
            return String.Join("/", path.Split('/').Select(Uri.EscapeDataString));
        }

        public sealed class DiscoveryCommit
        {
            public string sha { get; set; }
            public DiscoveryCommitDetails commit { get; set; }
        }

        public sealed class DiscoveryCommitDetails
        {
            public DiscoveryEntry tree { get; set; }
        }

        public sealed class DiscoveryEntry
        {
            public string path { get; set; }
            public string sha { get; set; }
            public string type { get; set; }
            public string mode { get; set; }
            public long size { get; set; }
        }

        public sealed class DiscoveryTree
        {
            public bool truncated { get; set; }
            public DiscoveryEntry[] tree { get; set; }
        }

        static DiscoveryTree ReadDiscoveryTree(string repo, string sha, string token)
        {
            if (!Regex.IsMatch(sha ?? "", @"\A[0-9a-f]{40}\z")) throw new IOException("GitHub devolvió una referencia inválida.");
            return new JavaScriptSerializer { MaxJsonLength = (int)DownloadLimit }.Deserialize<DiscoveryTree>(
                DiscoveryDownload(GithubApi + "repos/" + repo + "/git/trees/" + sha + "?recursive=1", token));
        }

        static bool DiscoveryManifest(string path)
        {
            return path == "SKILL.md" || path.EndsWith("/SKILL.md", StringComparison.Ordinal);
        }

        List<DiscoverySkill> InspectDiscoveryRepository(string repo, string[] words, string token, string slug)
        {
            var commit = new JavaScriptSerializer().Deserialize<DiscoveryCommit>(
                DiscoveryDownload(GithubApi + "repos/" + repo + "/commits/HEAD", token));
            if (commit == null || commit.commit == null || commit.commit.tree == null ||
                !Regex.IsMatch(commit.sha ?? "", @"\A[0-9a-f]{40}\z"))
                throw new IOException("No se pudo identificar la versión del repositorio.");
            var tree = ReadDiscoveryTree(repo, commit.commit.tree.sha, token);
            if (tree.truncated) throw new IOException("GitHub devolvió un listado incompleto para este repositorio.");
            var directories = tree.tree.Where(entry => entry.type == "tree").ToDictionary(entry => entry.path);
            var skills = new List<DiscoverySkill>();
            foreach (var entry in tree.tree.Where(item => item.type == "blob" && item.mode != "120000" &&
                item.size <= 256 * 1024 && DiscoveryManifest(item.path))
                .OrderByDescending(item => item.path.EndsWith("/" + slug + "/SKILL.md", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(item.path, slug + "/SKILL.md", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(item => DiscoveryScore(item.path, words)).Take(40))
            {
                string path = DiscoveryPath(entry.path);
                int slash = entry.path.LastIndexOf('/');
                string folder = slash < 0 ? "" : entry.path.Substring(0, slash);
                DiscoveryEntry directory;
                if (slash < 0) directory = commit.commit.tree;
                else if (!directories.TryGetValue(folder, out directory)) continue;
                string raw = DiscoveryDownload("https://raw.githubusercontent.com/" + repo + "/" + commit.sha + "/" + path, null);
                var manifest = Manifest.Read(raw);
                if (manifest.RequiredProblem().Length != 0 ||
                    !String.Equals(manifest.Name, slug, StringComparison.OrdinalIgnoreCase)) continue;
                string evidence;
                int score = DiscoveryMatch(manifest, words, out evidence);
                skills.Add(new DiscoverySkill { Repository = repo, Name = manifest.Name, Description = manifest.Description,
                    Score = score, Evidence = evidence, Example = "", Commit = commit.sha, DirectoryTree = directory.sha, FolderPath = folder, AtRoot = slash < 0,
                    FileUrl = Github + repo + "/blob/" + commit.sha + "/" + path,
                    FolderUrl = Github + repo + "/tree/" + commit.sha + "/" + DiscoveryPath(folder) });
                break;
            }
            return skills;
        }

        static string DiscoveryDestination(string stage, string path)
        {
            var segments = path.Split('/');
            if (segments.Any(segment => String.IsNullOrWhiteSpace(segment) || segment == "." || segment == ".." ||
                segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || segment.EndsWith(".") || segment.EndsWith(" ")))
                throw new IOException("La skill contiene una ruta incompatible con Windows.");
            return Path.Combine(stage, Path.Combine(segments));
        }

        static bool DiscoveryRootAsset(string path)
        {
            return DiscoveryManifest(path) && path.IndexOf('/') < 0 || path.StartsWith("assets/", StringComparison.Ordinal) ||
                path.StartsWith("references/", StringComparison.Ordinal) || path.StartsWith("scripts/", StringComparison.Ordinal) ||
                path.StartsWith("examples/", StringComparison.Ordinal) || path.StartsWith("templates/", StringComparison.Ordinal);
        }

        void ImportDiscoveryArchive(DiscoverySkill skill)
        {
            if (copying || !CanLeave()) return;
            string token = discoveryToken;
            StartRemoteWork("Importando skill…");
            Work(() =>
            {
                string stage = Path.Combine(library.Data, ".remote-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var tree = ReadDiscoveryTree(skill.Repository, skill.DirectoryTree, token);
                    if (tree.truncated) throw new IOException("El listado de archivos de la skill está incompleto.");
                    var files = tree.tree.Where(entry => entry.type == "blob" && entry.mode != "120000" &&
                        (!skill.AtRoot || DiscoveryRootAsset(entry.path))).ToList();
                    if (files.Count > 400 || files.Sum(entry => entry.size) > DownloadLimit)
                        throw new IOException("Los archivos de la skill seleccionada superan el límite de importación.");
                    string prefix = skill.AtRoot ? "" : DiscoveryPath(skill.FolderPath) + "/";
                    long total = 0;
                    foreach (var entry in files)
                    {
                        string destination = DiscoveryDestination(stage, entry.path);
                        Directory.CreateDirectory(Path.GetDirectoryName(destination));
                        string url = "https://raw.githubusercontent.com/" + skill.Repository + "/" + skill.Commit +
                            "/" + prefix + DiscoveryPath(entry.path);
                        using (var output = File.Open(destination, FileMode.CreateNew))
                        {
                            Download(new Uri(url), output);
                            total += output.Length;
                            if (total > DownloadLimit) throw new IOException("Los archivos de la skill superan los 10 MB.");
                        }
                    }
                    return ImportFolder(stage, library.Drafts);
                }
                finally { CleanRemote(stage); }
            }, copy =>
            {
                try { RecordSource(copy.Key, skill.FolderUrl); Show(copy); importedHighlight = copy.Key; RememberSkill(copy.Key); }
                finally { FinishPackage("Skill importada · Usa Instalar en… para elegir el agente.", true); }
            }, RemoteError);
        }

        Border DiscoveryCard(DiscoverySkill skill, bool recommendation)
        {
            var fields = new StackPanel();
            var cover = Label(skill.Name);
            cover.FontSize = (double)window.Resources["SectionSize"];
            cover.FontWeight = FontWeights.SemiBold;
            fields.Children.Add(new Border { Background = Soft, Padding = new Thickness(12), CornerRadius = (CornerRadius)window.Resources["ControlRadius"], Child = cover });
            var byline = Label(skill.Repository);
            byline.Foreground = Muted;
            byline.Margin = new Thickness(0, 8, 0, 4);
            fields.Children.Add(byline);
            fields.Children.Add(Label("Para qué usarla"));
            fields.Children.Add(Label(new string(skill.Description.Take(450).ToArray())));
            if (recommendation)
            {
                fields.Children.Add(Label("Por qué aparece"));
                fields.Children.Add(Label(skill.Evidence ?? "Su nombre o descripción coincide con la búsqueda."));
            }
            if (skill.Example.Length != 0) fields.Children.Add(new Expander { Header = "Ejemplo del autor", Content = Label(skill.Example) });
            var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            fields.Children.Add(actions);
            AssistantButton(actions, "Ver en GitHub").Click += (s, e) => Run(() => Process.Start(skill.FileUrl));
            AssistantButton(actions, "Importar a Biblioteca", true).Click += (s, e) => Run(() => ImportDiscoveryArchive(skill));
            return new Border { Child = fields, Background = ControlFill, Padding = new Thickness(12),
                Margin = new Thickness(0, 8, 0, 4), CornerRadius = (CornerRadius)window.Resources["PanelRadius"] };
        }
    }
}


