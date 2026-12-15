#if VERIFY
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Cocorico
{
    sealed partial class App
    {
        static void Png(BitmapSource bitmap, string file)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (Stream output = File.Create(file)) encoder.Save(output);
        }

        static void Check(bool okay, string description)
        {
            if (!okay) throw new InvalidOperationException(description);
        }

        static void Await(Func<bool> ready, string description)
        {
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            while (!ready() && deadline.Elapsed < TimeSpan.FromSeconds(10))
            {
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
                timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                Dispatcher.PushFrame(frame);
            }
            Check(ready(), description);
        }

        static void ScanFinished(App app)
        {
            Await(() => !app.scanning && !app.scanQueued, "Finalización de escaneo");
        }

        static void CheckDialog(App app, Action open, string title, Action<Window> inspect)
        {
            Exception failure = null;
            bool inspected = false;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            timer.Tick += (s, e) =>
            {
                Window dialog = Application.Current.Windows.Cast<Window>().FirstOrDefault(window =>
                    window.Owner == app.window && window.IsVisible);
                if (dialog == null) return;
                timer.Stop();
                try
                {
                    Check(dialog.Title.StartsWith(title, StringComparison.Ordinal), "Título de ventana: " + title);
                    dialog.UpdateLayout();
                    inspect(dialog);
                    inspected = true;
                }
                catch (Exception error) { failure = error; }
                finally { if (dialog.IsVisible) dialog.Close(); }
            };
            timer.Start();
            try { open(); }
            finally { timer.Stop(); }
            if (failure != null) throw new InvalidOperationException("Inspección del diálogo " + title, failure);
            Check(inspected, "Se abrió la ventana: " + title);
        }

        static System.Collections.Generic.IEnumerable<T> VisualChildren<T>(DependencyObject node) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(node, i);
                var match = child as T;
                if (match != null) yield return match;
                foreach (T nested in VisualChildren<T>(child)) yield return nested;
            }
        }

        static void Verify(string folder)
        {
            Environment.SetEnvironmentVariable("CODEX_HOME", Path.Combine(folder, "codex-config"));
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", Path.Combine(folder, "claude-config"));
            var lib = new Library(Path.Combine(folder, "data"), Path.Combine(folder, "home"));
            lib.Project = Path.Combine(folder, "project");
            Directory.CreateDirectory(lib.Project);
            var app = new App(lib, false);
            app.window.ShowInTaskbar = false;
            app.window.ShowActivated = false;
            app.window.WindowStartupLocation = WindowStartupLocation.Manual;
            app.window.Left = -1500;
            app.window.Top = 0;
            app.window.Show();
            ScanFinished(app);
            app.New();
            string content = "---\nname: cortes-de-dialogo\ndescription: >-\n  Limpia entrevistas y conserva\n  las mejores tomas.\n---\n\n# Cortes de diálogo\n\nConserva el ritmo **natural** de la conversación.\n\n1. Lee el material.\n2. Revisa el montaje.\n\n## Archivos\n\nConsulta [la guía](references/guia.md).";
            Check(Manifest.Read(content).RequiredProblem() == "", "YAML plegado");
            app.editor.Text = content;
            string attachment = Path.Combine(folder, "plantilla.md");
            File.WriteAllText(attachment, "Plantilla de ejemplo.");
            app.AddAttachment("assets", attachment);
            string exportFolder = Path.Combine(folder, "export");
            Directory.CreateDirectory(exportFolder);
            string exportedDraft = app.ExportTo(exportFolder, "cortes-de-dialogo");
            Check(File.Exists(Path.Combine(exportedDraft, "assets", "plantilla.md")) && app.Dirty &&
                File.ReadAllText(Path.Combine(exportedDraft, "SKILL.md")) == content, "Exportar borrador con adjuntos pendientes");
            bool duplicate = false;
            try { app.ExportTo(exportFolder, "cortes-de-dialogo"); }
            catch (IOException) { duplicate = true; }
            Check(duplicate, "No sobrescribir exportaciones");
            app.Save();
            ScanFinished(app);
            string draft = app.active.File;
            Check(File.Exists(draft) && !app.Dirty &&
                File.Exists(Path.Combine(Path.GetDirectoryName(draft), "assets", "plantilla.md")), "Guardar borrador con adjuntos");
            string resources = Path.Combine(Path.GetDirectoryName(draft), "references");
            Directory.CreateDirectory(resources);
            File.WriteAllText(Path.Combine(resources, "guia.md"), "Guía de ejemplo.");
            Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(draft), "vacia"));
            app.editor.Text += "\nEdición pendiente.";
            app.AddAttachment("references", attachment);
            string editedExport = app.ExportTo(Path.Combine(folder, "edited-export"), "cortes-de-dialogo");
            Check(File.ReadAllText(Path.Combine(editedExport, "SKILL.md")).EndsWith("Edición pendiente.") &&
                File.Exists(Path.Combine(editedExport, "references", "guia.md")) &&
                File.Exists(Path.Combine(editedExport, "references", "plantilla.md")) &&
                !Directory.Exists(Path.Combine(editedExport, "vacia")), "Exportar edición, preservar rutas y omitir carpetas vacías");
            app.editor.Text = content;
            app.Save();
            ScanFinished(app);
            Check(!app.Dirty && File.Exists(Path.Combine(resources, "plantilla.md")), "Guardar adjunto en skill existente");
            var codex = lib.Roots().First(r => r.Agent == "Codex" && r.Scope == "Usuario");
            var claude = lib.Roots().First(r => r.Agent == "Claude Code" && r.Scope == "Proyecto");
            Library.Install(draft, content, codex, "cortes-de-dialogo", null);
            Library.Install(draft, content, claude, "cortes-de-dialogo", null);
            string target = Library.Destination(claude, "cortes-de-dialogo");
            Check(File.Exists(Path.Combine(target, "references", "guia.md")), "Copiar referencias");
            string before = Library.Fingerprint(target);
            string backup = Library.Install(draft, content + "\n\nCambio de proyecto.", claude, "cortes-de-dialogo", before);
            Check(Directory.Exists(backup) && Library.Fingerprint(backup) == before, "Respaldo");
            bool refused = false;
            try { Library.Install(draft, content, claude, "cortes-de-dialogo", before); }
            catch (IOException) { refused = true; }
            Check(refused, "Detección de cambios simultáneos");
            app.Refresh();
            ScanFinished(app);
            Check(app.Versions("cortes-de-dialogo").Count() == 3, "Detección en ambos agentes");
            var connected = new SkillRoot("Agente de prueba", "Personalizada", Path.Combine(folder, "custom"));
            lib.Custom.Add(connected);
            Library.Install(draft, content, connected, "cortes-de-dialogo", null);
            app.Refresh();
            ScanFinished(app);
            app.filter.SelectedItem = connected.Agent;
            Check(app.list.Items.Count == 1, "Agente con carpeta personalizada");
            app.SaveSettings();
            app.LoadSettings();
            Check(lib.Custom.Any(r => Same(r.Folder, connected.Folder)) && (string)app.filter.Tag == connected.Agent,
                "Preferencias guardadas");
            app.filter.SelectedItem = "Todos";
            app.New();
            app.editor.Text = "---\nname: preparar-exportacion\ndescription: Prepara la entrega.\n---\n\n# Exportación\nIncluye un diálogo.";
            app.Save();
            ScanFinished(app);
            app.filter.SelectedItem = "Sin instalar";
            Check(app.list.Items.Count == 1, "Filtro por instalación");
            app.filter.SelectedItem = "Todos";
            app.search.Text = "entrevistas";
            Check(app.list.Items.Count == 1, "Buscar por descripción");
            app.search.Text = "DIALOGO";
            Check(app.list.Items.Count == 2, "Búsqueda sin tildes en nombre y cuerpo");
            app.search.Clear();
            app.sort.SelectedIndex = 1;
            Check((string)((ListBoxItem)app.list.Items[0]).Tag == "preparar-exportacion", "Orden alfabético");
            app.sort.SelectedIndex = 0;
            app.list.SelectedIndex = 0;
            string beforePreview = app.active.File;
            app.OpenLibraryPreview("cortes-de-dialogo", draft);
            app.window.UpdateLayout();
            Check(app.hubPage == HubPage.Skill && Same(app.active.File, beforePreview) && Same(app.hubSkill.File, draft),
                "La ficha abre dentro de la ventana y conserva el editor");
            var card = app.Get<ScrollViewer>("SkillPane");
            Check(VisualChildren<Button>(card).Any(button => Equals(button.Content, "Copiar comando")),
                "Una skill disponible ofrece copiar su comando");
            Check(CardCommand(app.hubSkill, AgentRunner.Codex) == "$cortes-de-dialogo" &&
                CardCommand(app.hubSkill, AgentRunner.Claude) == "/cortes-de-dialogo", "Comando según el agente");
            VisualChildren<Button>(card).Single(button => Equals(button.Content, "Editar"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(app.hubPage == HubPage.Editor, "Editar abre su propio espacio");
            Check(Same(app.active.File, draft), "Abrir copia");
            app.DisplayPreview(true);
            app.preview.BeginAnimation(UIElement.OpacityProperty, null);
            app.preview.RenderTransform = Transform.Identity;
            app.Get<Grid>("EditorPane").BeginAnimation(UIElement.OpacityProperty, null);
            Check(app.preview.Document.Blocks.Count == 5, "Vista previa");
            Check(Markdown.Render("| Campo | Valor |\n| --- | --- |\n| name | prueba |").Blocks.FirstBlock
                is System.Windows.Documents.Table, "Tabla Markdown");
            VerifyQuickPicker(app, folder);
            VerifySubtitleDemo(app);
            string discoveryEvidence;
            var editing = Manifest.Read("---\nname: video-editing\ndescription: Edición de video y audio.\n---\n" +
                "## Captions\n\nSynchronize word-by-word captions to the audio using individual timestamps.");
            var task = DiscoveryWords("subtítulos palabra por palabra");
            Check(DiscoveryMatch(editing, task, out discoveryEvidence) > 0 && discoveryEvidence.Contains("timestamps"),
                "Descubrir encuentra una capacidad respaldada por el cuerpo de una skill general");
            editing.Body = "This workflow edits audio and mentions captions.";
            Check(DiscoveryMatch(editing, task, out discoveryEvidence) == 0,
                "Descubrir descarta menciones parciales");
            editing.Body = "## Short-form video\n\nUse this editing workflow for short-form videos and export in a vertical format.";
            Check(DiscoveryMatch(editing, DiscoveryWords("edición de reels"), out discoveryEvidence) > 0,
                "Descubrir relaciona edición de reels con short-form video");
            Check(DiscoveryWords("edición de vídeo").SequenceEqual(DiscoveryWords("edicion de video")),
                "Descubrir normaliza las tildes");
            editing.Body = "An unrelated architecture workflow happens to mention SQL.";
            Check(DiscoveryMatch(editing, DiscoveryWords("sql"), out discoveryEvidence) == 0,
                "Una mención de SQL en el cuerpo no basta");
            Check(AgentBadge("ChatGPT").Mark != null && AgentBadge("Codex").Mark != null && AgentBadge("Codex").Name == "Codex", "Las rutas de Codex muestran la marca de OpenAI y conservan el nombre del agente");

            VerifyImport(app, folder);
            VerifyCatalogFeatures(app, folder);
            VerifyPreviewDocuments(folder);
            VerifyAssistant(app, folder);
            VerifyWorkspaceNavigation(app, folder);
            VerifyRelease113(app, folder);
            VerifyZipExport(folder);
            VerifyCopies(app, folder, codex, claude, connected);
            VerifyWatcher(app, lib.Drafts);
            string log = LogPath(lib.Data);
            File.WriteAllText(log, new string('x', 1024 * 1024));
            LogError(lib.Data, new IOException("Error de verificación"));
            Check(File.Exists(log + ".old") && File.ReadAllText(log).Contains("System.IO.IOException: Error de verificación"),
                "Rotación de registro y excepción completa");
            app.window.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)app.window.ActualWidth, (int)app.window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(app.window);
            Png(bitmap, Path.Combine(folder, "ui.png"));
            File.WriteAllText(Path.Combine(folder, "passed.txt"),
                "Pruebas correctas: flujos anteriores, cancelación del agente y su hijo, respuesta tardía, recuperación con diferencias, búsqueda por siglas, historial, tabla, editor y guía inicial.");
            app.window.Close();
        }

        static void VerifyWorkspaceNavigation(App app, string folder)
        {
            app.NavigateHub(HubPage.Home);
            app.RememberSkill("preparar-exportacion");
            app.RenderRecent();
            app.window.UpdateLayout();
            Check(app.Get<Button>("HomeNew").IsVisible && app.Get<Button>("HomeImport").IsVisible &&
                app.Get<WrapPanel>("RecentSkills").Children.OfType<Button>().Any(button => Equals(button.Content, "preparar-exportacion")),
                "Inicio muestra los accesos y las skills recientes");
            SaveWorkspaceFrame(app, folder, "inicio.png");
            app.SetLibraryFilter("Recientes");
            Check(app.hubPage == HubPage.Library && (string)app.filter.SelectedItem == "Recientes", "Vista Biblioteca y filtro rápido");
            Check(ReferenceEquals(app.Get<ContentControl>("TableControls").Content, app.Get<StackPanel>("LibraryControls")) &&
                app.Get<Border>("SidebarPane").Visibility == Visibility.Collapsed &&
                app.Get<GridSplitter>("SidebarSplitter").Visibility == Visibility.Collapsed,
                "Biblioteca conserva los controles y oculta la barra lateral");
            var savedWidth = app.window.Width;
            app.window.Width = 840;
            app.window.UpdateLayout();
            var discover = app.Get<Button>("DiscoverNav");
            var picker = app.Get<Button>("QuickPicker");
            var assistant = app.Get<Button>("Assistant");
            Check(discover.TranslatePoint(new Point(discover.ActualWidth, 0), app.window).X <= picker.TranslatePoint(new Point(0, 0), app.window).X &&
                picker.TranslatePoint(new Point(picker.ActualWidth, 0), app.window).X <= assistant.TranslatePoint(new Point(0, 0), app.window).X &&
                picker.ActualWidth >= 96, "La navegación y la búsqueda caben a 840 px");
            app.window.Width = savedWidth;
            app.SetLibraryFilter("Todos");
            app.OpenLibraryPreview("preparar-exportacion");
            Check(ReferenceEquals(app.Get<ContentControl>("SidebarControls").Content, app.Get<StackPanel>("LibraryControls")) &&
                app.Get<Border>("SidebarPane").Visibility == Visibility.Visible, "La ficha recupera la barra lateral");

            app.window.UpdateLayout();
            var pane = app.Get<ScrollViewer>("SkillPane");
            Check(VisualChildren<Button>(pane).Any(button => Equals(button.Content, "Instalar en…")) &&
                VisualChildren<Button>(pane).Any(button => Equals(System.Windows.Automation.AutomationProperties.GetName(button), "Más acciones") && Equals(button.ToolTip, "Más acciones")),
                "Ficha sin instalar prioriza la instalación");
            SaveWorkspaceFrame(app, folder, "ficha.png");
            var skill = app.hubSkill;
            app.OpenTestPage(skill, "Revisar exportación", AgentRunner.Codex, folder);
            Check(app.hubPage == HubPage.Test, "Pantalla independiente de prueba");
            app.ShowAgentResult(AgentRunner.Codex, folder, skill, "Resultado simulado.");
            app.window.UpdateLayout();
            Check(VisualChildren<FlowDocumentScrollViewer>(app.Get<ScrollViewer>("TestPane")).Any(),
                "Respuesta real inline");
            var entry = VisualChildren<Button>(app.Get<ScrollViewer>("TestPane"))
                .First(button => Equals(button.Content, "Comparar versiones"));
            entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            app.window.UpdateLayout();
            var lab = app.Get<ScrollViewer>("LabPane");
            Check(app.hubPage == HubPage.Lab && VisualChildren<TextBox>(lab).Any(box => box.Text == "Revisar exportación"),
                "El laboratorio abre desde Prueba y conserva el caso");
            var variant = new Copy { Key = skill.Key, File = skill.File, Root = skill.Root, Text = skill.Text + "\nVariante B." };
            Check(LabPrompt("Mismo caso", variant, true) == LabPrompt("Mismo caso", skill, true)
                .Replace(skill.Text, variant.Text), "La comparación mantiene el caso y cambia el contenido de la skill");
            string reply = "Resultado\nCOCORICO_CUES\nstyle|top|#FFFFFF|0.13|0.98\n0|0.5|Hola\n0.5|1|mundo\n1|0.4|inválido\nNaN|2|inválido\nEND_CUES";
            var cues = ReadLabCues(ref reply);
            Check(reply == "Resultado" && cues.Items.Count == 2 && cues.Items[1].Text == "mundo" &&
                cues.Position == "top" && cues.Scale == .98, "La vista separa la respuesta y descarta subtítulos inválidos");
            var result = VisualChildren<ContentControl>(lab).First(control => control.GetType() == typeof(ContentControl));
            app.RenderLabResults(result, skill, variant, new[] { new LabResult { Reply = "A" }, new LabResult { Reply = "B" } }, null);
            app.window.UpdateLayout();
            string original = File.ReadAllText(skill.File);
            VisualChildren<Button>(lab).First(button => Equals(button.Content, "Abrir B en el editor"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(app.hubPage == HubPage.Editor && app.editor.Text == variant.Text &&
                File.ReadAllText(skill.File) == original, "Aplicar B abre el editor sin guardar en disco");
            app.editor.Text = original;
            app.NavigateHub(HubPage.Home);
            Check(app.hubPlayer == null && app.hubSubtitle == null, "La demo se detiene al cambiar de vista");
        }

        static void VerifyZipExport(string folder)
        {
            string asset = Path.Combine(folder, "recurso-zip.txt");
            File.WriteAllText(asset, "Recurso de prueba");
            string content = "---\nname: ejemplo-zip\ndescription: Skill de prueba.\n---\nTexto.";
            var one = new ZipSkill { Text = content, Attachments = new System.Collections.Generic.Dictionary<string, string>
                { { "assets/recurso.txt", asset } } };
            var two = new ZipSkill { Text = content.Replace("ejemplo-zip", "segunda-zip") };
            string target = Path.Combine(folder, "lote.zip");
            Check(WriteSkillsZip(new[] { one, two }, target, false) == 2, "Exporta dos skills en el mismo ZIP");
            using (var stream = File.OpenRead(target))
            using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read))
                Check(zip.GetEntry("ejemplo-zip/SKILL.md") != null && zip.GetEntry("ejemplo-zip/assets/recurso.txt") != null &&
                    zip.GetEntry("segunda-zip/SKILL.md") != null, "Conserva una carpeta y los adjuntos de cada skill");
            byte[] previous = File.ReadAllBytes(target);
            bool blocked = false;
            try { WriteSkillsZip(new[] { one, one }, target, true); }
            catch (IOException) { blocked = true; }
            Check(blocked && File.ReadAllBytes(target).SequenceEqual(previous), "No sustituye el ZIP si falla el lote");
            Check(WriteSkillsZip(new[] { two }, target, true) == 1, "Permite reemplazar el ZIP con una sola skill");
        }

        static void SaveWorkspaceFrame(App app, string folder, string file)
        {
            var frame = new RenderTargetBitmap((int)app.window.ActualWidth, (int)app.window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            frame.Render(app.window);
            Png(frame, Path.Combine(folder, file));
        }

        static int VerifyAgentProcess(string[] arguments)
        {
            string input;
            using (var stdin = new StreamReader(Console.OpenStandardInput(), new System.Text.UTF8Encoding(false)))
                input = stdin.ReadToEnd();
            if (!input.Contains("acción de prueba")) return 2;
            if (input.Contains("prueba cancelable"))
            {
                using (var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Assets.Location, "--verify-agent-child")
                    { UseShellExecute = false, CreateNoWindow = true }))
                {
                    File.WriteAllText(Path.Combine(Directory.GetCurrentDirectory(), "agente-hijo.txt"), child.Id.ToString());
                    child.WaitForExit();
                }
            }
            int output = Array.IndexOf(arguments, "--output-last-message");
            if (output >= 0)
                File.WriteAllText(arguments[output + 1], "Respuesta Codex · válida", new System.Text.UTF8Encoding(false));
            else
                using (var stdout = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)))
                    stdout.Write("Respuesta Claude · válida");
            return 0;
        }

        static void VerifyRelease113(App app, string folder)
        {
            string childMarker = Path.Combine(folder, "agente-hijo.txt");
            bool workerFinished = false, delivered = false, canceled = false;
            Check(app.RunAgentRequest("Agente simulado", token =>
            {
                try { return AgentRunner.Execute(AgentRunner.Codex, Assets.Location, app.library.Data, folder,
                    "acción de prueba cancelable", token); }
                catch (OperationCanceledException) { System.Threading.Volatile.Write(ref canceled, true); throw; }
                finally { System.Threading.Volatile.Write(ref workerFinished, true); }
            }, value => delivered = true, error => delivered = true), "Inicio de prueba cancelable");
            try
            {
                app.NavigateHub(HubPage.Library);
                Check(app.hubPage == HubPage.Library && app.Get<Button>("CancelAgent").IsVisible, "Navegación durante la prueba");
                int childId = 0;
                Await(() => File.Exists(childMarker) && Int32.TryParse(File.ReadAllText(childMarker), out childId), "Inició el proceso hijo simulado");
                app.CancelAgentRequest();
                Await(() => System.Threading.Volatile.Read(ref workerFinished), "El proceso del agente salió al cancelar");
                Await(() =>
                {
                    try { using (var process = System.Diagnostics.Process.GetProcessById(childId)) return process.HasExited; }
                    catch (ArgumentException) { return true; }
                }, "Se terminó también el proceso hijo");
                Check(canceled && !delivered && app.agentRequest == null, "Cancelar invalida el resultado y libera la interfaz");
            }
            finally { app.CancelAgentRequest(); }

            using (var gate = new System.Threading.ManualResetEventSlim(false))
            {
                bool lateFinished = false;
                app.RunAgentRequest("Respuesta tardía", token => { gate.Wait(3000); return "tardía"; },
                    value => delivered = true, error => delivered = true);
                app.CancelAgentRequest();
                gate.Set();
                app.RunAgentRequest("Respuesta siguiente", token => "vigente",
                    value => lateFinished = value == "vigente", error => delivered = true);
                Await(() => lateFinished && app.agentRequest == null, "Se acepta una solicitud nueva tras cancelar");
                Check(!delivered, "La respuesta tardía queda descartada");
            }

            string source = Path.Combine(folder, "recuperacion", "SKILL.md");
            const string baselineText = "---\nname: recuperacion\ndescription: Prueba.\n---\nOriginal";
            Library.Save(source, baselineText);
            app.Show(Library.Read(source, null));
            app.editor.AppendText("\nEdición local");
            Await(() => File.Exists(app.RecoveryPath), "Autoguarda por temporizador");
            var saved = app.ReadDraftSnapshot();
            Check(saved.Text.EndsWith("Edición local") && File.ReadAllText(source) == baselineText,
                "El autoguardado conserva el archivo original");
            string changed = baselineText + "\nCambio externo";
            Library.Save(source, changed);
            bool compared = false;
            Check(!app.RestoreDraftSnapshot(saved, (current, draft) =>
            {
                compared = current.Text == changed && draft.Text == saved.Text;
                return false;
            }) && compared, "Detecta cambios en disco y permite cancelar la recuperación");
            Check(app.RestoreDraftSnapshot(saved, (current, draft) => true) && app.editor.Text == saved.Text &&
                app.baseline == changed && File.ReadAllText(source) == changed, "Recuperar deja cambios sin guardar");
            app.DiscardDraftSnapshot();
            Check(!File.Exists(app.RecoveryPath), "Se puede descartar el autoguardado");
            app.Show(Library.Read(source, null));

            var fixtures = new[] {
                new Copy { Key = "revisar-interfaz", Description = "Usa la interfaz de la aplicación." },
                new Copy { Key = "pruebas-de-calidad", Description = "Comprueba la calidad de la entrega." },
                new Copy { Key = "revisar-cambios", Description = "Verifica un pull request." },
                new Copy { Key = "trabajar-ui", Description = "Monta una UI." }
            };
            Check(AgentRunner.Recommend("UI", fixtures).First().Copy.Key == "trabajar-ui" &&
                AgentRunner.Recommend("UI", fixtures).Any(item => item.Evidence.Contains("término relacionado")) &&
                AgentRunner.Recommend("QA", fixtures).First().Copy.Key == "pruebas-de-calidad" &&
                AgentRunner.Recommend("PR", fixtures).First().Copy.Key == "revisar-cambios",
                "Siglas, sinónimos y prioridad de coincidencia directa");

            app.RunAssistant(AssistantAction.Test, AgentRunner.Codex, Assets.Location, folder, "acción de prueba", app.active);
            Await(() => app.agentRequest == null && File.Exists(app.TestHistoryPath), "La prueba simulada se registra localmente");
            var entry = app.ReadTestHistory().Single();
            Check(entry.Skill == "recuperacion" && entry.Case == "acción de prueba" && entry.Agent == AgentRunner.Codex &&
                entry.Project == folder && DateTimeOffset.Parse(entry.Date).Year > 2000 && entry.Result.Contains("Respuesta Codex"),
                "El historial persiste caso, agente, proyecto, fecha y resultado");
            CheckDialog(app, app.ShowTestHistory, "Historial de pruebas", dialog =>
                Check(VisualChildren<ListBox>(dialog).Single().Items.Count == 1, "La vista presenta la prueba persistida"));
            app.ClearTestHistory();
            Check(app.ReadTestHistory().Count == 0, "El historial se puede borrar");

            app.DisplaySplitEditor();
            app.window.UpdateLayout();
            Check(app.editor.IsVisible && app.preview.IsVisible && Grid.GetColumn(app.preview) == 1 &&
                app.markdownHighlight != null, "Editor y vista previa simultáneos con resaltado");
            app.editor.Select(0, 3);
            app.editor.SelectedText = "####";
            app.editor.Undo();
            Check(app.editor.Text == changed, "Deshacer conserva el texto en la vista dividida");
            app.editor.Redo();
            Check(app.editor.Text.StartsWith("####"), "Rehacer restaura el cambio");
            app.editor.Undo();
            app.editor.Select(0, 0);
            CheckDialog(app, app.FindReplaceEditor, "Buscar y reemplazar", dialog =>
            {
                var fields = VisualChildren<TextBox>(dialog).ToArray();
                fields[0].Text = "Original";
                fields[1].Text = "Texto reemplazado";
                VisualChildren<Button>(dialog).First(button => Equals(button.Content, "Reemplazar todo"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(app.editor.Text.Contains("Texto reemplazado"), "El diálogo reemplaza el texto");
            });
            app.editor.Undo();
            Check(app.editor.Text == changed, "Reemplazar todo se deshace en una sola operación");
            app.editor.Select(0, 3);
            app.editor.SelectedText = "#####";
            app.GoToValidation();
            Check(app.editor.SelectionStart == app.editor.Text.IndexOf("name:", StringComparison.Ordinal),
                "Ir al error enfoca la línea del campo inválido");
            app.editor.Undo();
            app.DisplayPreview(false);
            app.NavigateHub(HubPage.Library);
            app.window.Width = app.window.MinWidth;
            app.window.Height = app.window.MinHeight;
            app.window.UpdateLayout();
            var table = app.Get<DataGrid>("LibraryTable");
            Check(table.IsVisible && table.Items.Count > 0 && table.Columns.Count == 5 && table.CanUserSortColumns &&
                table.Columns.Sum(column => column.ActualWidth) <= table.ActualWidth &&
                app.Get<Button>("QuickPicker").ActualWidth > 0, "Tabla y buscador visibles al tamaño mínimo");
            var sidebar = (ColumnDefinition)app.window.FindName("SidebarColumn");
            sidebar.Width = new GridLength(sidebar.MaxWidth);
            app.window.UpdateLayout();
            Check(table.Columns.Sum(column => column.ActualWidth) <= table.ActualWidth,
                "La tabla mantiene visibles las columnas al ensanchar la barra lateral");
            SaveWorkspaceFrame(app, folder, "biblioteca-minima.png");
            CheckDialog(app, app.ShowFirstRun, "Primeros pasos", dialog =>
            {
                for (int step = 1; step <= 3; step++)
                {
                    dialog.UpdateLayout();
                    Check(VisualChildren<TextBlock>(dialog).Any(block => block.Text == "Paso " + step + " de 3"),
                        "Guía inicial, paso " + step);
                    if (step < 3)
                        VisualChildren<Button>(dialog).First(button => Equals(button.Content, "Continuar"))
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                VisualChildren<Button>(dialog).First(button => Equals(button.Content, "Omitir guía"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            Check(File.Exists(app.FirstRunMarker), "Omitir guarda el estado de primera apertura");
            app.NavigateHub(HubPage.Home);
        }

        static void VerifyAssistant(App app, string folder)
        {
            Copy known = app.Versions("cortes-de-dialogo").First();
            var recommendations = AgentRunner.Recommend("Limpiar las pausas de una entrevista", app.All);
            Check(recommendations.Any(result => result.Copy.Key == known.Key && result.Evidence.Contains("entrevista")),
                "El asistente local explica qué skill coincide con una tarea");
            Check(AgentRunner.Recommend("$cortes-de-dialogo", app.All).First().Copy.Key == known.Key,
                "La coincidencia exacta de skill tiene prioridad");
            const string draft = "---\nname: propuesta\ndescription: Prepara una acción.\n---\n\n## Ejemplo\nComprueba el resultado.";
            Check(Manifest.Read(AgentRunner.AcceptDraft(draft, null)).Name == "propuesta", "Borrador válido del agente");
            bool changed = false;
            try { AgentRunner.AcceptDraft(draft, "original"); }
            catch (IOException) { changed = true; }
            Check(changed && AgentRunner.AuthorPrompt("Mejora el ejemplo", known).Contains(known.Text),
                "La mejora conserva el nombre y recibe el texto original");
            Check(AgentRunner.TestPrompt("Comprueba el montaje", known).Contains(known.Text) &&
                AgentRunner.Arguments(AgentRunner.Codex, "C:\\prueba a\\salida.md", "", true).Contains("--sandbox read-only") &&
                AgentRunner.Arguments(AgentRunner.Claude, "", "C:\\prueba\\mcp.json", true).Contains("--tools Read,Glob,Grep"),
                "El test incluye la skill y restringe la ejecución");
            Check(AgentRunner.Execute(AgentRunner.Codex, Assets.Location, app.library.Data, folder, "acción de prueba") ==
                "Respuesta Codex · válida", "Respuesta Codex de un proceso de prueba");
            Check(AgentRunner.Execute(AgentRunner.Claude, Assets.Location, app.library.Data, folder, "acción de prueba") ==
                "Respuesta Claude · válida", "Respuesta Claude de un proceso de prueba");
            CheckDialog(app, () => app.OpenAssistant("limpiar una entrevista"), "Asistente de skills", dialog =>
            {
                Check(VisualChildren<ListBox>(dialog).Single().Items.Count > 0 &&
                    VisualChildren<Button>(dialog).Any(button => Equals(button.Content, "Probar con agente")),
                    "Búsqueda visible y acciones del asistente");
                var selected = VisualChildren<ComboBox>(dialog).First(box => box.SelectedItem is Copy);
                Check(VisualChildren<TextBlock>(selected).Any(label => label.Text.Contains(((Copy)selected.SelectedItem).Key)),
                    "El selector muestra el nombre y origen de la copia recomendada");
                var frame = new RenderTargetBitmap((int)dialog.ActualWidth, (int)dialog.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                frame.Render(dialog);
                Png(frame, Path.Combine(folder, "assistant.png"));
            });
        }

        static void VerifyPreviewDocuments(string folder)
        {
            const string sample = "<preview title='Local'><scene type='chat'><user at='0'>Solicitud</user>" +
                "<unknown/><step at='900'>Paso</step><result at='1700'>Resultado</result></scene></preview>";
            var parsed = PreviewPlayer.Parse(System.Xml.Linq.XDocument.Parse(sample));
            Check(parsed.Duration == 3000 && parsed.Scenes[0].Items.Count == 3, "Parser admite escenas e ignora campos desconocidos");
            var variants = PreviewPlayer.Parse(System.Xml.Linq.XDocument.Parse("<preview aspect='vertical'>" +
                "<scene type='beforeafter' duration='1000'><before>A</before><after>B</after></scene>" +
                "<scene type='text' duration='1000'><word at='200'>dos</word><word at='0'>uno</word></scene>" +
                "<scene type='steps' duration='1000'><step>Uno</step></scene>" +
                "<scene type='code' duration='1000'><line>+alta</line><line>-baja</line></scene>" +
                "<scene type='image' duration='1000' src='foto.png'/>" +
                "<scene type='text' duration='15000'><word>fin</word></scene></preview>"), name => name);
            Check(variants.Vertical && variants.Duration == 15000 && variants.Scenes.Count == 6 &&
                variants.Scenes[1].Items[0].Text == "uno" && variants.Scenes[4].Image == "foto.png", "Tipos, orden temporal y duración máxima");

            var manifest = Manifest.Read("---\nname: cortador\ndescription: Recorta silencios.\n---\n## Uso\n" +
                "Quita las pausas de la entrevista.\n## Revisar\n- Verifica el corte.");
            var auto = PreviewPlayer.Parse(AutoPreview(manifest));
            Check(auto.Scenes[0].Items.First().Text == "$cortador Quita las pausas de la entrevista." &&
                auto.Scenes[0].Items.Any(item => item.Kind == "step" && item.Text == "Revisar") &&
                auto.Scenes[0].Items.Last().Text == "Recorta silencios.", "AutoPreview de uso, pasos y descripción");
            manifest.Body = "";
            Check(PreviewPlayer.Parse(AutoPreview(manifest)).Scenes[0].Items.Count == 2, "AutoPreview con cuerpo vacío");

            string root = Path.Combine(folder, "demo");
            Directory.CreateDirectory(root);
            var copy = new Copy { File = Path.Combine(root, "SKILL.md"), Key = "cortes-de-dialogo",
                Text = "---\nname: cortes-de-dialogo\ndescription: Recorta diálogos.\n---\n" };
            File.WriteAllText(copy.File, copy.Text);
            Action<Exception> unexpected = error => { throw new InvalidOperationException("Resolución válida", error); };
            var embedded = EmbeddedPreviews.Value;
            if (embedded != null)
            {
                Check(ResolvePreview(copy, unexpected).Scenes[0].Type == "beforeafter", "Resolución de la demo embebida");
                foreach (var entry in embedded.Root.Elements("preview"))
                {
                    string name = (string)entry.Attribute("skill");
                    Check(!String.IsNullOrEmpty(name) && Manifest.ValidName(name) &&
                        PreviewPlayer.Parse(new System.Xml.Linq.XDocument(new System.Xml.Linq.XElement(entry))).Scenes.Count == 1,
                        "Demo embebida válida");
                }
            }
            copy.Key = "una-skill-sin-demo";
            Check(ResolvePreview(copy, unexpected).Note.StartsWith("Vista automática", StringComparison.Ordinal), "Resolución automática");
            copy.Key = "cortes-de-dialogo";
            string xml = Path.Combine(root, "assets", PreviewXml);
            Library.Save(xml, sample);
            Check(ResolvePreview(copy, unexpected).Title == "Local", "El XML local precede al embebido");
            int errors = 0;
            Action<Exception> counted = error => errors++;
            Library.Save(xml, "<preview><scene type='desconocida'/></preview>");
            Check(ResolvePreview(copy, counted).Note.StartsWith("Vista automática", StringComparison.Ordinal) && errors == 1,
                "XML sin escenas compatibles cae a la automática");
            Library.Save(xml, sample + new string(' ', PreviewPlayer.MaxBytes));
            Check(ResolvePreview(copy, counted).Note.StartsWith("Vista automática", StringComparison.Ordinal) && errors == 2,
                "XML mayor de 64 KB cae a la automática");
            Library.Save(xml, "<preview><scene type='image' src='../foto.png'/></preview>");
            Check(ResolvePreview(copy, counted).Note.StartsWith("Vista automática", StringComparison.Ordinal) && errors == 3,
                "Se rechaza una ruta fuera de assets");
            bool rejected = false;
            try { SafePreviewAsset(copy, PreviewXml, path => Same(path, xml)); } catch (IOException) { rejected = true; }
            Check(rejected, "Se rechaza un enlace dentro de assets");
        }

        static void VerifyCatalogFeatures(App app, string folder)
        {
            Check(Tokens("") == 0 && Tokens("1234") == 1 && Tokens("12345") == 2, "Estimación de tokens");
            var label = new TextBlock();
            ShowTokens(label, new string('a', 401), new string('b', 20001));
            Check(label.ToolTip != null && label.Foreground == CatalogAlert, "Avisos de presupuesto de tokens");
            var malformed = new Copy { File = Path.Combine(folder, "otro", "SKILL.md"), Text = "---\nname: correcto\n---\n" };
            string issue = CatalogWarning(malformed);
            Check(issue.Contains("description") && issue.Contains("carpeta"), "Validación de manifest y nombre de carpeta");
            malformed.Text = "";
            Check(CatalogWarning(malformed) == issue, "Validación en caché por copia");
            var first = new Copy { File = Path.Combine(folder, "a", "SKILL.md"), Text = "A" };
            var second = new Copy { File = Path.Combine(folder, "b", "SKILL.md"), Text = "A" };
            Check(DuplicateKind(new[] { first, first }) == 0 && DuplicateKind(new[] { first, second }) == 1, "Copias idénticas");
            second.Text = "B";
            Check(DuplicateKind(new[] { first, second }) == 2 && DifferenceHint(new[] { first, second }).Contains(second.File),
                "Copias divergentes y ruta");

            string likes = Path.Combine(app.library.Data, "favorites.json");
            WriteSkillNames(likes, new[] { "skill-importada", "SKILL-IMPORTADA" });
            app.LoadCatalog();
            Check(app.favorites.Count == 1, "Persistencia de favoritas");
            app.filter.SelectedItem = "Favoritas";
            Check(app.list.Items.Count == 1, "Filtro de favoritas");
            app.filter.SelectedItem = "Con avisos";
            Check(app.list.Items.Count == 0, "Filtro de avisos");
            app.filter.SelectedItem = "Todos";
            for (int i = 0; i < 10; i++) app.RememberSkill("reciente-" + i);
            var recent = ReadSkillNames(Path.Combine(app.library.Data, "recent.json"));
            Check(recent.Count == 8 && recent[0] == "reciente-9", "Persistencia y tope de recientes");

            var profile = new SkillProfile { Name = "Edición", Skills = new System.Collections.Generic.List<string> { "skill-importada" } };
            SaveJson(app.ProfilePath, new System.Collections.Generic.List<SkillProfile> { profile });
            var restored = ReadJson<System.Collections.Generic.List<SkillProfile>>(app.ProfilePath).Single();
            Check(restored.Name == profile.Name && restored.Skills.SequenceEqual(profile.Skills), "Serialización de perfiles");
            var root = new SkillRoot("Codex", "Proyecto", Path.Combine(folder, "perfil"));
            var targets = new System.Collections.Generic.List<SkillRoot> { root };
            var review = app.PlanProfile(restored, targets, app.All);
            Check(review.Destinations.Contains("Se instalarán 1"), "Resumen de perfil");
            review.Commit();
            review = app.PlanProfile(restored, targets, app.All);
            Check(review.Destinations.Contains("Ya existen 1") && File.Exists(Path.Combine(root.Folder, "skill-importada", "SKILL.md")),
                "Aplicar perfil preserva copias existentes");

            Check(ResolveRemote("usuario/repo").Url.AbsoluteUri == "https://api.github.com/repos/usuario/repo/zipball", "ZIP de repositorio");
            Check(ResolveRemote("https://github.com/usuario/repo/tree/main/skills/editar").Folder.SequenceEqual(new[] { "skills", "editar" }),
                "Carpeta del ZIP de GitHub");
            Check(ResolveRemote("https://github.com/usuario/repo/blob/main/skills/editar/SKILL.md").Url.AbsoluteUri ==
                "https://raw.githubusercontent.com/usuario/repo/main/skills/editar/SKILL.md", "Enlace raw de GitHub");
            bool refused = false;
            try { ResolveRemote("http://localhost/SKILL.md"); } catch (IOException) { refused = true; }
            Check(refused, "Se rechaza HTTP");
            refused = false;
            using (var oversized = new MemoryStream(new byte[DownloadLimit + 1]))
            using (var output = new MemoryStream())
                try { ReadLimited(oversized, output, -1); } catch (IOException) { refused = true; }
            Check(refused, "Límite durante lectura sin Content-Length");
            app.RecordSource("skill-importada", "https://example.com/SKILL.md");
            app.LoadSources();
            Check(app.sourceRecords["skill-importada"].Url.EndsWith("/SKILL.md"), "Persistencia de origen remoto");
            Copy installed = app.All.First(copy => Same(copy.Key, "skill-importada"));
            string remoteFile = Path.Combine(folder, "descarga", "SKILL.md");
            string changed = installed.Text + "\nRevisión de prueba.";
            Library.Save(remoteFile, changed);
            var update = app.PlanSourceUpdate(installed, new DownloadedSkill { Raw = true, Copy = Library.Read(remoteFile, null) });
            update.Commit();
            string installedFolder = Path.GetDirectoryName(installed.File);
            Check(File.ReadAllText(installed.File) == changed && File.Exists(Path.Combine(installedFolder, "assets", "ejemplo.md")) &&
                Library.Backups(installedFolder).Count == 1, "Actualizar SKILL.md conserva adjuntos y crea respaldo");
            Check(NewerVersion("1.9.1.0", new Version("1.9.0.0")) && !NewerVersion("1.9.0.0", new Version("1.9.0.0")) &&
                !NewerVersion("inválida", new Version("1.9.0.0")), "Comparación de versiones");
            Check(!File.Exists(Path.Combine(app.library.Data, "app-update-check")), "Canal de actualizaciones de ejemplo desactivado");
        }

        static void VerifyImport(App app, string folder)
        {
            var fileMenu = app.ImportMenu("Import", true);
            try
            {
                fileMenu.ApplyTemplate();
                fileMenu.UpdateLayout();
                Check(fileMenu.IsOpen && fileMenu.Items.OfType<MenuItem>().Count() == 4 &&
                    fileMenu.Items.OfType<Separator>().Count() == 1, "Abrir y renderizar el menú Archivo");
            }
            finally { fileMenu.IsOpen = false; }
            Check(ExplorerFolderPicker.VerifyOptions(), "Selector nativo de carpetas del Explorador");
            string zip = Path.Combine(folder, "importar.zip");
            string text = "---\nname: skill-importada\ndescription: Prueba.\n---\nContenido del paquete.";
            using (var stream = File.Create(zip))
            using (var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("paquete/SKILL.md").Open())) writer.Write(text);
                using (var writer = new StreamWriter(archive.CreateEntry("paquete/assets/ejemplo.md").Open())) writer.Write("Adjunto");
            }
            app.BeginImport(zip);
            Await(() => !app.copying && !app.scanning && !app.scanQueued, "Importación en segundo plano");
            Copy imported = app.active;
            string root = Path.GetDirectoryName(imported.File);
            Check(imported.Key == "skill-importada" && imported.Text == text &&
                File.Exists(Path.Combine(root, "assets", "ejemplo.md")), "Importar ZIP y conservar archivos");
            bool duplicate = false;
            try { ImportPackage(zip, app.library.Data, app.library.Drafts); }
            catch (IOException) { duplicate = true; }
            Check(duplicate && File.ReadAllText(imported.File) == text, "Importar no sobrescribe la copia local");
            string raw = Path.Combine(folder, "carpeta");
            Directory.CreateDirectory(raw);
            File.WriteAllText(Path.Combine(raw, "SKILL.md"), text.Replace("skill-importada", "skill-de-carpeta"));
            Check(ImportPackage(raw, app.library.Data, app.library.Drafts).Key == "skill-de-carpeta", "Importar carpeta");
            string manifest = Path.Combine(raw, "SKILL.md");
            File.WriteAllText(manifest, text.Replace("skill-importada", "skill-de-archivo"));
            File.WriteAllText(Path.Combine(raw, "referencia.md"), "Referencia");
            Copy selectedManifest = ImportPackage(manifest, app.library.Data, app.library.Drafts);
            Check(selectedManifest.Key == "skill-de-archivo" &&
                File.Exists(Path.Combine(Path.GetDirectoryName(selectedManifest.File), "referencia.md")),
                "Importar SKILL.md incluye su carpeta");
            string blocked = Path.Combine(folder, "rutas.zip");
            using (var stream = File.Create(blocked))
            using (var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create))
                archive.CreateEntry("../fuera.txt");
            bool rejected = false;
            try { ImportPackage(blocked, app.library.Data, app.library.Drafts); }
            catch (IOException) { rejected = true; }
            Check(rejected && !File.Exists(Path.Combine(app.library.Data, "fuera.txt")), "Rechazar rutas fuera del ZIP");
        }

        static void VerifySubtitleDemo(App app)
        {
            Check(SubtitleDemo.WordIndex(0) == -1 && SubtitleDemo.WordIndex(200) == 0 &&
                SubtitleDemo.WordIndex(690) == 1 && SubtitleDemo.WordIndex(1250) == 2, "La palabra nueva reemplaza a la anterior");
            Check(Math.Abs(SubtitleDemo.EntryScale(690) - .96) < .0001 && SubtitleDemo.EntryScale(790) == 1,
                "Microzoom de entrada sin sobrepasar el tamaño final");
            CheckDialog(app, () => app.QuickPicker(command => { throw new InvalidOperationException(command); },
                SubtitleDemo.SkillName), "Buscar skills", dialog =>
            {
                var viewer = VisualChildren<FlowDocumentScrollViewer>(dialog).Single();
                var block = (System.Windows.Documents.BlockUIContainer)viewer.Document.Blocks.FirstBlock;
                var demo = (SubtitleDemo)block.Child;
                var progress = demo.Children.OfType<ProgressBar>().Single();
                Await(() => progress.Value >= 660, "Reproducción automática de la demo");
                var replay = VisualChildren<Button>(demo).Single(button => Equals(button.Content, "Repetir"));
                replay.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(progress.Value == 0, "Repetir reinicia la reproducción");
                Check(!VisualChildren<Button>(dialog).Single(button => Equals(button.Content, "Copiar comando")).IsEnabled,
                    "La demo sin skill instalada no ofrece copiar un comando");
            });
        }

        static void VerifyQuickPicker(App app, string folder)
        {
            Copy sample = app.Versions("cortes-de-dialogo").First(InCodex);
            string image = Path.Combine(folder, "ejemplo.png");
            Png(LogoBitmap(120), image);
            SavePreviewImage(sample, image);
            string exported = Library.Export(sample.File, sample.Text, Path.Combine(folder, "export-preview"),
                sample.Key, null);
            Check(File.Exists(Path.Combine(exported, "assets", PreviewFile)), "La imagen se conserva al exportar");
            string copied = null;
            CheckDialog(app, () => app.QuickPicker(command => copied = command), "Buscar skills", dialog =>
            {
                var input = VisualChildren<TextBox>(dialog).Single();
                var results = VisualChildren<ListBox>(dialog).Single();
                var preview = VisualChildren<FlowDocumentScrollViewer>(dialog).Single();
                input.Text = "z-no-existe";
                Check(results.Items.Count == 0, "Selector sin coincidencias");
                input.Text = "$DIALOGO";
                Check(results.Items.Count == 2 && results.SelectedIndex == 0, "Selector busca sin tildes y prioriza el nombre");
                results.SelectedIndex = 1;
                Check(preview.Document.Blocks.Count > 0, "Preview del segundo resultado");
                Check(VisualChildren<Button>(dialog).Any(item => Equals(item.Content, "Añadir vista previa…") &&
                    item.Visibility == Visibility.Visible), "Skill sin imagen ofrece añadirla");
                Check(VisualChildren<Button>(dialog).Any(item => Equals(item.Content, "Instalar en Codex…") &&
                    item.Visibility == Visibility.Visible), "Ofrece instalar una skill que falta en Codex");
                results.SelectedIndex = 0;
                var versions = VisualChildren<ComboBox>(dialog).Single();
                Check(((Copy)versions.SelectedItem).Root.Agent == "Codex", "La preview prioriza la copia de Codex");
                var media = preview.Document.Blocks.FirstBlock as System.Windows.Documents.BlockUIContainer;
                Check(media != null && ((StackPanel)media.Child).Children.OfType<Image>().Any(), "La imagen se muestra antes de la descripción");
                var button = VisualChildren<Button>(dialog).Single(item => Equals(item.Content, "Copiar comando"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            Check(copied == "$cortes-de-dialogo", "El selector copia el comando de la skill elegida");
        }

        static void VerifyCopies(App app, string folder, SkillRoot first, SkillRoot second, SkillRoot third)
        {
            const string name = "prueba-sincronizacion";
            const string header = "---\nname: prueba-sincronizacion\ndescription: Prueba de copias.\n---\n\n";
            const string original = header + "Inicio\nVersión A\nFinal";
            const string textB = header + "Inicio\nVersión B\nFinal";
            const string textC = header + "Inicio\nVersión C\nFinal";
            Library.Install(null, original, first, name, null);
            Library.Install(null, textB, second, name, null);
            Library.Install(null, textC, third, name, null);
            Copy a = Library.Read(Path.Combine(Library.Destination(first, name), "SKILL.md"), first);
            Copy b = Library.Read(Path.Combine(Library.Destination(second, name), "SKILL.md"), second);
            Copy c = Library.Read(Path.Combine(Library.Destination(third, name), "SKILL.md"), third);
            app.Refresh();
            ScanFinished(app);
            app.Show(a);
            Check(app.Get<Button>("Compare").Visibility == Visibility.Visible, "Botón comparar visible con diferencias");
            CheckDialog(app, app.CompareCopies, "Comparar copias", dialog =>
                Check(VisualChildren<RichTextBox>(dialog).Count() == 2 &&
                    VisualChildren<ComboBox>(dialog).Count() == 3, "Paneles y selectores de comparación"));
            var matchedA = new bool[3];
            var matchedB = new bool[4];
            MatchLines(new[] { "uno", "dos", "tres" }, 0, 3, new[] { "uno", "cambio", "tres", "extra" },
                0, 4, matchedA, matchedB);
            Check(matchedA.SequenceEqual(new[] { true, false, true }) &&
                matchedB.SequenceEqual(new[] { true, false, true, false }), "LCS de líneas distintas");
            var review = app.PlanSync(a, new System.Collections.Generic.List<Copy> { b, c });
            Library.Save(c.File, textC + " modificado");
            bool aborted = false;
            try { review.Commit(); }
            catch (IOException) { aborted = true; }
            Check(aborted && File.ReadAllText(b.File) == textB, "Prevalidación de todos los destinos");
            Library.Save(c.File, textC);
            review = app.PlanSync(a, new System.Collections.Generic.List<Copy> { b, c });
            review.Commit();
            Check(new[] { a, b, c }.All(copy => File.ReadAllText(copy.File) == original), "Tres copias sincronizadas");
            Check(Library.Backups(Path.GetDirectoryName(b.File)).Count == 1 &&
                Library.Backups(Path.GetDirectoryName(c.File)).Count == 1, "Dos respaldos al sincronizar");

            string target = Path.GetDirectoryName(a.File);
            for (int index = 0; index < 7; index++)
                Library.Install(null, original + "\n" + index, first, name, Library.Fingerprint(target));
            var history = Library.Backups(target);
            Check(history.Count == 5, "Retención de cinco copias");
            string restoredHash = Library.Fingerprint(history[2].FullName);
            Library.Restore(history[2].FullName, a, Library.Fingerprint(target));
            Check(Library.Fingerprint(target) == restoredHash && Library.Backups(target).Count == 5 &&
                Library.Backups(Path.GetDirectoryName(b.File)).Count == 1, "Restauración exacta y retención aislada");
            CheckDialog(app, app.History, "Historial", dialog =>
                Check(VisualChildren<ListBox>(dialog).Single().Items.Count == 5, "Historial lista cinco respaldos"));

            string[] plain = Library.PackageFiles(a.File, new[] { "references/guia.md" });
            Check(!plain.Any(Library.IsScript), "El Markdown no muestra aviso de scripts");
            var markdownReview = PlanPackage(a.File, new[] { "references/guia.md" }, target, false, "Instalar");
            CheckDialog(app, () => app.ConfirmPackage(markdownReview), "Confirmar destino", dialog =>
                Check(!VisualChildren<TextBlock>(dialog).Any(label => label.Text.Contains("podría ejecutar")),
                    "El diálogo Markdown omite la advertencia"));
            string scripts = Path.Combine(target, "scripts");
            Directory.CreateDirectory(scripts);
            File.WriteAllText(Path.Combine(scripts, "run.PS1"), "# Prueba");
            string[] package = Library.PackageFiles(a.File, new[] { "assets/helper.js" });
            Check(package.Count(Library.IsScript) == 2 &&
                package.Contains(Path.Combine("scripts", "run.PS1")), "Detección de scripts directos y pendientes");
            var scriptReview = PlanPackage(a.File, Enumerable.Range(0, 16).Select(index => "assets/plantilla-" + index + ".md"),
                target, false, "Instalar");
            CheckDialog(app, () => app.ConfirmPackage(scriptReview), "Confirmar destino", dialog =>
            {
                string[] text = VisualChildren<TextBlock>(dialog).Select(label => label.Text).ToArray();
                Check(text.Any(label => label.Contains("podría ejecutar")) &&
                    text.Contains(Path.Combine("scripts", "run.PS1")) && text.Contains("… y 3 más"),
                    "El diálogo muestra un aviso, prioriza scripts y limita la lista");
            });
        }

        static void VerifyWatcher(App app, SkillRoot root)
        {
            string file = null;
            for (int index = 0; index < 200; index++)
            {
                string name = "muestra-" + index;
                string path = Path.Combine(root.Folder, name, "SKILL.md");
                Library.Save(path, "---\nname: " + name + "\ndescription: Muestra.\n---\nTexto original.");
                if (index == 199) file = path;
            }
            app.Refresh();
            Check(app.scanning && !app.list.IsEnabled, "El escaneo en segundo plano bloquea solo acciones dependientes");
            bool responsive = false;
            app.window.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => responsive = app.scanning));
            app.Refresh();
            app.Refresh();
            Check(app.scanQueued, "Doble solicitud se encola");
            ScanFinished(app);
            Check(responsive && app.found.Count(copy => copy.Key.StartsWith("muestra-", StringComparison.Ordinal)) == 200,
                "Dispatcher responde durante el escaneo de 200 skills");
            Library.Save(file, File.ReadAllText(file).Replace("Texto original.", "Cambio externo vigilado."));
            Await(() => app.found.Any(copy => Same(copy.File, file) && copy.Text.Contains("Cambio externo vigilado.")),
                "Actualización automática con FileSystemWatcher");
            ScanFinished(app);
        }
    }
}
#endif


