using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace Cocorico
{
    sealed class AgentRunner
    {
        internal const string Codex = "Codex", Claude = "Claude Code";
        static readonly Encoding Utf8 = new UTF8Encoding(false);

        internal sealed class Match
        {
            public Copy Copy;
            public int Score;
            public string Evidence, Agents;
        }

        static readonly HashSet<string> CommonWords = new HashSet<string>(
            ("a al ayuda con como cual cuando de del el en es esta hacer hay la las lo los me mi para por puedo quiero que se si su un una uno usar " +
             "y ya necesito tengo puede podrías podrias puedes haz video videos proyecto skill habilidades todo").Split(' '), StringComparer.Ordinal);

        static string Normalize(string value)
        {
            string plain = new string((value ?? "").Normalize(NormalizationForm.FormD)
                .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray());
            return plain.Normalize(NormalizationForm.FormC).ToLowerInvariant();
        }

        static readonly string[][] Synonyms = {
            new[] { "ui", "interfaz", "interface" }, new[] { "qa", "calidad", "pruebas", "testing" },
            new[] { "pr", "pull request", "revision de cambios" }, new[] { "subtitulos", "captions", "subtitles" },
            new[] { "recorte", "corte", "montaje" }, new[] { "color", "etalonaje" }
        };

        static string[] Words(string value)
        {
            return Regex.Matches(Normalize(value), @"[\p{L}\d]+").Cast<System.Text.RegularExpressions.Match>()
                .Select(match => match.Value).Where(word => (word.Length >= 3 || Synonyms.Any(group => group[0] == word)) && !CommonWords.Contains(word))
                .Distinct().Take(30).ToArray();
        }

        static bool Matches(string query, string[] terms)
        {
            int prefix = query.Length >= 7 ? query.Length - 3 : query.Length >= 5 ? query.Length - 2 : query.Length;
            return terms.Any(term => term == query || (prefix >= 4 && term.Length >= prefix + 1 &&
                term.StartsWith(query.Substring(0, prefix), StringComparison.Ordinal)));
        }

        static bool Related(string word, string[] terms, string text)
        {
            return Matches(word, terms) || Synonyms.Any(group => group.Any(alias => alias == word ||
                (alias.Contains(" ") && alias.Split(' ').Contains(word))) && group.Any(alias =>
                    alias.Contains(" ") ? text.Contains(alias) : Matches(alias, terms)));
        }

        internal static List<Match> Recommend(string task, IEnumerable<Copy> collection)
        {
            string[] wanted = Words(task);
            string normalized = Normalize(task).Trim().TrimStart('$');
            var results = new List<Match>();
            foreach (var group in collection.GroupBy(copy => copy.Key, StringComparer.OrdinalIgnoreCase))
            {
                Match best = null;
                foreach (Copy copy in group)
                {
                    string[] name = Words(copy.Key), description = Words(copy.Description);
                    string title = Normalize(copy.Key).Replace('-', ' '), summary = Normalize(copy.Description);
                    string[] matched = wanted.Where(word => Related(word, name, title) || Related(word, description, summary)).ToArray();
                    int score = (Normalize(copy.Key) == normalized ? 1000 : 0) +
                        matched.Sum(word => Matches(word, name) ? 5 : Matches(word, description) ? 3 : 2);
                    if (score == 0 || (best != null && best.Score >= score)) continue;
                    string[] agents = group.Where(item => item.Root != null && item.Root.Agent != Library.Local)
                        .Select(item => item.Root.Agent).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    best = new Match { Copy = copy, Score = score,
                        Evidence = matched.Length == 0 ? "Coincide con el nombre de la skill." :
                            "Coincide con: " + String.Join(", ", matched.Select(word => Matches(word, name) || Matches(word, description)
                                ? word : word + " (término relacionado)")) + ".",
                        Agents = agents.Length == 0 ? "Sin instalar" : String.Join(" · ", agents) };
                }
                if (best != null) results.Add(best);
            }
            return results.OrderByDescending(match => match.Score).ThenBy(match => match.Copy.Key).Take(8).ToList();
        }

        internal static string FindExecutable(string agent)
        {
            string filename = agent == Codex ? "codex.exe" : "claude.exe";
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] extra = { Path.Combine(profile, ".local", "bin"), Path.Combine(profile, ".codex", "bin") };
            foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Concat(extra))
            {
                string clean = folder.Trim().Trim('"');
                if (clean.Length == 0 || !Path.IsPathRooted(clean)) continue;
                try { string path = Path.Combine(clean, filename); if (File.Exists(path)) return path; }
                catch (ArgumentException) { }
            }
            return agent == Codex ? FindPackagedCodex() : null;
        }

        static string FindPackagedCodex()
        {
            const string packages = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
            try
            {
                using (var repository = Registry.CurrentUser.OpenSubKey(packages))
                {
                    if (repository == null) return null;
                    string best = null;
                    Version bestVersion = new Version();
                    foreach (string name in repository.GetSubKeyNames())
                    {
                        var match = Regex.Match(name, @"^OpenAI\.Codex_([0-9.]+)_(x64|arm64)__2p2nqsd0c76g0$", RegexOptions.IgnoreCase);
                        Version version;
                        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out version) || version <= bestVersion) continue;
                        using (var package = repository.OpenSubKey(name))
                        {
                            string root = package == null ? null : package.GetValue("PackageRootFolder") as string;
                            if (String.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root)) continue;
                            string path = Path.Combine(root, "app", "resources", "codex.exe");
                            if (!File.Exists(path)) continue;
                            best = path;
                            bestVersion = version;
                        }
                    }
                    return best;
                }
            }
            catch (SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (IOException) { return null; }
            catch (ArgumentException) { return null; }
        }

        internal static string AcceptDraft(string answer, string existingName)
        {
            string text = (answer ?? "").Trim().TrimStart('\uFEFF');
            if (text.StartsWith("```", StringComparison.Ordinal))
            {
                int first = text.IndexOf('\n'), last = text.LastIndexOf("```", StringComparison.Ordinal);
                if (first >= 0 && last > first) text = text.Substring(first + 1, last - first - 1).Trim();
            }
            Manifest manifest = Manifest.Read(text);
            string issue = manifest.RequiredProblem();
            if (issue.Length != 0) throw new IOException("El agente no devolvió un SKILL.md válido. " + issue);
            if (String.IsNullOrWhiteSpace(manifest.Body)) throw new IOException("El agente devolvió una skill vacía.");
            if (existingName != null && !String.Equals(existingName, manifest.Name, StringComparison.Ordinal))
                throw new IOException("La propuesta cambió el nombre de la skill. Vuelve a intentarlo conservando " + existingName + ".");
            return text + "\n";
        }

        internal static string AuthorPrompt(string task, Copy original)
        {
            return "Prepara en español un SKILL.md reutilizable para un agente. Devuelve solo el archivo en Markdown sin cercas " +
                "externas: frontmatter YAML con name en minúsculas y guiones y description breve; incluye pasos, criterios de verificación " +
                "y una sección ## Ejemplo con entrada y resultado ilustrativo. Trabaja únicamente con el contexto incluido y no escribas archivos.\n\n" +
                "Solicitud:\n" + task + (original == null ? "" : "\n\nEdita esta skill conservando el name " + original.Key +
                ". Preserva las instrucciones y referencias que la solicitud no cambie.\n\nSkill actual:\n" + original.Text);
        }

        internal static string TestPrompt(string task, Copy skill)
        {
            return "Prueba de una Agent Skill. Usa las instrucciones adjuntas para atender el caso del usuario en el proyecto actual. " +
                "Trabaja en solo lectura y devuelve un resultado concreto en español: lo que pudiste comprobar, el resultado o propuesta y los límites de la ejecución. " +
                "Si la tarea requiere editar, renderizar o instalar algo, muestra la propuesta y aclara qué no se ejecutó. No cambies archivos, no publiques, " +
                "no instales y no accedas a credenciales. Si algún dato falta, indícalo. " +
                "Puedes leer referencias de la skill si son necesarias y el entorno lo permite.\n\n" +
                "Caso de prueba:\n" + task + "\n\nCarpeta de la skill: " + Path.GetDirectoryName(skill.File) +
                "\nSkill $" + skill.Key + ":\n" + skill.Text;
        }

        static string Quote(string argument)
        {
            return "\"" + Regex.Replace(argument, "(\\\\*)(\"|$)", match =>
                new string('\\', match.Groups[1].Length * 2 + (match.Groups[2].Length == 0 ? 0 : 1)) + match.Groups[2].Value) + "\"";
        }

        internal static string Arguments(string agent, string outputFile, string mcpFile, bool testing)
        {
            if (agent == Codex)
                return "-a never exec --ignore-user-config --ephemeral --sandbox read-only --skip-git-repo-check --output-last-message " +
                    Quote(outputFile) + " -";
            return "--print --safe-mode --no-session-persistence --permission-mode plan --permission-prompts none --strict-mcp-config " +
                "--mcp-config " + Quote(mcpFile) + " --tools " + (testing ? "Read,Glob,Grep" : "\"\"") + " --max-turns 8 --output-format text";
        }

        internal static string Execute(string agent, string executable, string data, string project, string prompt, CancellationToken cancellation = default(CancellationToken))
        {
            if (String.IsNullOrEmpty(executable) || !File.Exists(executable))
                throw new IOException("No se encontró el ejecutable de " + agent + ".");
            if (prompt.Length > 90000) throw new IOException("La solicitud y el SKILL.md superan el tamaño de esta prueba.");
            cancellation.ThrowIfCancellationRequested();
            string scratch = Path.Combine(data, ".agent-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            string answer = Path.Combine(scratch, "respuesta.md"), mcp = Path.Combine(scratch, "mcp.json");
            try
            {
                if (agent == Claude) Library.Save(mcp, "{\"mcpServers\":{}}");
                return ExecuteProcess(agent, executable, project ?? scratch, prompt, answer, mcp, project != null, cancellation);
            }
            finally
            {
                foreach (string file in new[] { answer, mcp })
                    try { if (File.Exists(file)) File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                try { if (Directory.Exists(scratch)) Directory.Delete(scratch); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        static string ExecuteProcess(string agent, string executable, string cwd, string prompt, string answer, string mcp, bool testing, CancellationToken cancellation)
        {
            var info = new ProcessStartInfo(executable, Arguments(agent, answer, mcp, testing)) {
                WorkingDirectory = cwd, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Utf8, StandardErrorEncoding = Utf8
            };
            using (var job = AgentJob.Create())
            using (var process = new Process { StartInfo = info })
            {
                var output = new StringBuilder();
                var errors = new StringBuilder();
                int outputClosed = 0, errorsClosed = 0;
                process.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null) Interlocked.Exchange(ref outputClosed, 1);
                    else Append(output, e.Data);
                };
                process.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null) Interlocked.Exchange(ref errorsClosed, 1);
                    else Append(errors, e.Data);
                };
                cancellation.ThrowIfCancellationRequested();
                process.Start();
                job.Attach(process);
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                int expired = 0;
                using (cancellation.Register(job.Dispose))
                using (var timer = new Timer(state =>
                {
                    try
                    {
                        if (!process.HasExited) { Interlocked.Exchange(ref expired, 1); job.Dispose(); }
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }, null, 120000, Timeout.Infinite))
                {
                    try
                    {
                        byte[] bytes = Utf8.GetBytes(prompt);
                        process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                    }
                    catch (IOException) { }
                    finally { try { process.StandardInput.Close(); } catch (IOException) { } }
                    bool exited = process.WaitForExit(123000);
                    cancellation.ThrowIfCancellationRequested();
                    if (!exited || Volatile.Read(ref expired) != 0)
                        throw new IOException(agent + " tardó más de dos minutos.");
                    if (!SpinWait.SpinUntil(() => Volatile.Read(ref outputClosed) != 0 && Volatile.Read(ref errorsClosed) != 0, 2500))
                        throw new IOException("El agente cerró la sesión sin completar la salida.");
                }
                cancellation.ThrowIfCancellationRequested();
                if (process.ExitCode != 0)
                {
                    string diagnostic = errors.ToString();
                    if (Regex.IsMatch(diagnostic, @"login|sign.in|unauthori[sz]ed|not authenticated|401", RegexOptions.IgnoreCase))
                        throw new IOException("Inicia sesión en el CLI de " + agent + " y vuelve a probar.");
                    throw new IOException(agent + " terminó con código " + process.ExitCode + ". Revisa que el CLI esté actualizado y funcione en la terminal.");
                }
                if (agent == Codex && (!File.Exists(answer) || new FileInfo(answer).Length > 600000))
                    throw new IOException("Codex no devolvió una respuesta utilizable.");
                string result = agent == Codex ? File.ReadAllText(answer, Utf8) : output.ToString();
                if (String.IsNullOrWhiteSpace(result)) throw new IOException(agent + " no devolvió una respuesta.");
                return result.Length <= 60000 ? result.Trim() : result.Substring(0, 60000) + "\n\n… Respuesta recortada.";
            }
        }

        static void Append(StringBuilder target, string line)
        {
            if (line == null || target.Length >= 60000) return;
            target.Append(line, 0, Math.Min(line.Length, 60000 - target.Length));
            if (target.Length < 60000) target.Append('\n');
        }
    }
}

