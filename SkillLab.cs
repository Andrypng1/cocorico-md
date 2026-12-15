using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Cocorico
{
    sealed partial class App
    {
        void OpenLabPage(Copy original, string initial, string agent, string project)
        {
            if (!LeaveEditor()) return;
            hubSkill = original;
            ShowHubPage(HubPage.Lab);
            var pane = Get<ScrollViewer>("LabPane");
            var page = WorkColumn();
            pane.Content = page;
            pane.ScrollToTop();

            var header = PageHeader(page, "Comparar versiones", "$" + original.Key + " · " + agent);
            var compare = AssistantButton(HeaderActions(header), "Comparar A y B", true);
            var backRow = new WrapPanel();
            page.Children.Add(backRow);
            var back = AssistantButton(backRow, "Volver a la prueba");
            back.ContentTemplate = (DataTemplate)window.Resources["BackLabel"];

            var options = new WrapPanel();
            page.Children.Add(options);
            var source = new ComboBox { Width = 230, Margin = new Thickness(0, 0, 8, 6),
                ItemsSource = DistinctCopies(Versions(original.Key)).Where(copy => copy.Text.Trim() != original.Text.Trim()).ToList(),
                DisplayMemberPath = "Label" };
            Accessible(source, "Elegir copia para la versión B");
            if (source.Items.Count > 0) options.Children.Add(source);
            var edit = AssistantButton(options, "Editar variante B…");
            var clip = AssistantButton(options, "Añadir clip…");
            var alternative = Label("A · " + original.Label + "     B · elige o edita una variante");
            alternative.Foreground = Muted;
            alternative.Margin = new Thickness(0, 2, 0, 13);
            page.Children.Add(alternative);

            page.Children.Add(Label("Caso de prueba"));
            var task = new TextBox { Text = initial ?? "", MinHeight = 100, MaxHeight = 185, MaxLength = 3000, AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 5, 0, 10) };
            Accessible(task, "Caso compartido por ambas versiones");
            page.Children.Add(task);
            var notice = Label("El mismo agente recibe el mismo caso para ambas versiones, en solo lectura.");
            notice.Foreground = Muted;
            notice.FontSize = (double)window.Resources["SupportSize"];
            page.Children.Add(notice);
            var outcome = new ContentControl { Margin = new Thickness(0, 16, 0, 0) };
            page.Children.Add(outcome);

            string clipFile = null;
            Copy variant = null;
            Action update = () => compare.IsEnabled = variant != null && !String.IsNullOrWhiteSpace(task.Text);
            Action reset = () => { StopLabPlayback(); outcome.Content = null; update(); };
            back.Click += (s, e) => Run(() => OpenTestPage(original, task.Text, agent, project));
            source.SelectionChanged += (s, e) =>
            {
                var copy = source.SelectedItem as Copy;
                if (copy == null) return;
                variant = copy;
                alternative.Text = "A · " + original.Label + "     B · " + copy.Label;
                reset();
            };
            edit.Click += (s, e) => Run(() =>
            {
                var edited = EditLabVariant(original, variant);
                if (edited == null) return;
                source.SelectedIndex = -1;
                variant = edited;
                alternative.Text = "A · " + original.Label + "     B · Variante editada";
                reset();
            });
            clip.Click += (s, e) => Run(() =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Title = "Selecciona un clip local",
                    Filter = "Vídeo MP4|*.mp4", CheckFileExists = true };
                if (picker.ShowDialog(window) != true) return;
                clipFile = picker.FileName;
                clip.Content = "Cambiar clip…";
                clip.ToolTip = clipFile;
                notice.Text = "Clip local · " + Path.GetFileName(clipFile) +
                    "\nIncluye la transcripción con tiempos en el caso para ver los subtítulos sobre el clip.";
                reset();
            });
            task.TextChanged += (s, e) => reset();
            compare.Click += (s, e) => Run(() =>
            {
                if (agentRequest != null) { Status("Ya hay una solicitud en curso."); return; }
                string executable;
                if (!assistantExecutables.TryGetValue(agent, out executable)) executable = AgentRunner.FindExecutable(agent);
                if (String.IsNullOrEmpty(executable) || !File.Exists(executable))
                    throw new IOException("Selecciona el ejecutable de " + agent + " en la pantalla de prueba.");
                var b = variant;
                var video = clipFile;
                var test = task.Text.Trim();
                string data = library.Data;
                StopLabPlayback();
                outcome.Content = Label("Ejecutando las dos pruebas con " + agent + "…");
                RunAgentRequest("Comparando versiones", cancellation => new[] {
                    RunLabCase(agent, executable, data, project, test, original, video != null, cancellation),
                    RunLabCase(agent, executable, data, project, test, b, video != null, cancellation)
                }, results =>
                {
                    Status("Comparación terminada.");
                    WriteTestHistory(original.Key, test, agent, project, "## Versión A\n\n" + (results[0].Error ?? results[0].Reply) +
                        "\n\n## Versión B\n\n" + (results[1].Error ?? results[1].Reply));
                    if (hubPage == HubPage.Lab && ReferenceEquals(pane.Content, page)) RenderLabResults(outcome, original, b, results, video);
                    else OfferAgentResult(() =>
                    {
                        if (!LeaveEditor()) return;
                        hubSkill = original;
                        ShowHubPage(HubPage.Lab);
                        pane.Content = page;
                        RenderList();
                        RenderLabResults(outcome, original, b, results, video);
                    });
                }, error =>
                {
                    Status("No se pudo completar la comparación. " + error.Message);
                    LogError(data, error);
                }, () => outcome.Content = Label("Comparación cancelada."));
            });
            update();
            RenderList();
        }

        Copy EditLabVariant(Copy original, Copy variant)
        {
            var dialog = Panel("Editar variante B", 720, 520);
            var body = new DockPanel { Margin = new Thickness(18) };
            var input = new TextBox { Text = variant == null ? original.Text : variant.Text, AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Accessible(input, "Contenido SKILL.md de la variante B");
            var note = Label("La variante se conserva para esta comparación. Puedes aplicarla al editor después.");
            note.Margin = new Thickness(0, 0, 0, 8);
            DockPanel.SetDock(note, Dock.Top);
            body.Children.Add(note);
            string content = null;
            var actions = PanelActions(dialog, () =>
            {
                try
                {
                    content = AgentRunner.AcceptDraft(input.Text, Manifest.Read(original.Text).Name);
                    if (content.Replace("\r\n", "\n").Trim() == original.Text.Replace("\r\n", "\n").Trim())
                        throw new IOException("Edita la versión B para que sea distinta de A.");
                    dialog.DialogResult = true;
                }
                catch (IOException error) { note.Text = error.Message; }
            }, "Usar como B");
            DockPanel.SetDock(actions, Dock.Bottom);
            body.Children.Add(actions);
            body.Children.Add(input);
            dialog.Content = body;
            if (!ShowPanel(dialog)) return null;
            return new Copy { Key = original.Key, File = original.File, Root = original.Root, Text = content };
        }

        static string LabPrompt(string test, Copy copy, bool video)
        {
            string prompt = AgentRunner.TestPrompt(test, copy);
            if (!video) return prompt;
            return prompt + "\n\nVista local de subtítulos: si el caso incluye transcripción y tiempos, añade al final un bloque sin cercas. " +
                "Primera línea COCORICO_CUES. Segunda línea: style|posición|color|tamaño|escala inicial, por ejemplo style|top|#FFFFFF|0.13|0.98. " +
                "Posición top, center o bottom; tamaño como fracción del alto de 0.04 a 0.20; escala inicial de 0.90 a 1.00. " +
                "Luego una línea por subtítulo: inicio|fin|texto. Usa segundos decimales con punto y tiempos sin solapes. Cierra con END_CUES. " +
                "Aplica las instrucciones de la skill a cada subtítulo. Si faltan tiempos, indícalo y omite el bloque.";
        }

        sealed class LabResult
        {
            public string Reply, Error;
        }

        static LabResult RunLabCase(string agent, string executable, string data, string project, string test, Copy copy, bool video, System.Threading.CancellationToken cancellation)
        {
            try { return new LabResult { Reply = AgentRunner.Execute(agent, executable, data, project, LabPrompt(test, copy, video), cancellation) }; }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { LogError(data, error); return new LabResult { Error = error.Message }; }
        }

        void RenderLabResults(ContentControl outcome, Copy original, Copy variant, LabResult[] results, string video)
        {
            var layout = new StackPanel();
            var heading = Label("Resultados");
            heading.FontSize = (double)window.Resources["SectionSize"];
            heading.FontWeight = FontWeights.SemiBold;
            layout.Children.Add(heading);
            var columns = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            layout.Children.Add(columns);

            for (int i = 0; i < results.Length; i++)
            {
                var result = results[i];
                var selected = i == 0 ? original : variant;
                var side = new StackPanel();
                Grid.SetColumn(side, i * 2);
                columns.Children.Add(side);
                string name = i == 0 ? "A" : "B";
                var title = Label("Versión " + name);
                title.FontWeight = FontWeights.SemiBold;
                title.Margin = new Thickness(0, 0, 0, 7);
                side.Children.Add(title);
                string reply = result.Reply ?? "";
                if (video != null && result.Error == null)
                {
                    var cues = ReadLabCues(ref reply);
                    if (cues.Items.Count != 0) side.Children.Add(CreateLabVideo(video, cues));
                    else side.Children.Add(Label("Sin subtítulos con tiempos para esta vista."));
                }
                var output = new FlowDocumentScrollViewer { Document = Markdown.Render(result.Error ?? reply),
                    IsToolBarVisible = false, Background = EditorSurface, MinHeight = 155, MaxHeight = 380,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 5, 0, 8) };
                Accessible(output, "Resultado de la versión " + name);
                side.Children.Add(output);
                var actions = new WrapPanel();
                side.Children.Add(actions);
                if (result.Error == null)
                {
                    var use = AssistantButton(actions, "Abrir " + name + " en el editor");
                    use.Click += (s, e) => Run(() =>
                    {
                        EnsureCurrent(original.File, original.Text);
                        if (!EditPickerCopy(original)) return;
                        if (selected.Text != original.Text) editor.Text = selected.Text;
                        Status("Versión " + name + " en el editor · puedes revisarla antes de guardar.");
                    });
                }
            }
            AddLabPlayback(layout);
            outcome.Content = layout;
            heading.BringIntoView();
        }
    }
}

