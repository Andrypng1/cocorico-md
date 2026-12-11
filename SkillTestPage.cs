using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Cocorico
{
    sealed partial class App
    {
        ContentControl testOutcome;

        void OpenTestPage(Copy selected, string initial, string selectedAgent = null, string selectedProject = null)
        {
            if (!LeaveEditor()) return;
            hubSkill = selected;
            ShowHubPage(HubPage.Test);
            var pane = Get<ScrollViewer>("TestPane");
            var column = WorkColumn();
            pane.Content = column;
            pane.ScrollToTop();

            var back = new Button { Content = "‹  Volver a la ficha", Style = (Style)window.Resources["Chip"],
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
            back.Click += (s, e) => Run(() => OpenLibraryPreview(selected.Key, selected.File));
            column.Children.Add(back);
            var title = Label("Probar con un agente");
            title.FontSize = 30;
            title.FontWeight = FontWeights.SemiBold;
            column.Children.Add(title);
            var skill = Label(selected.Key + " · " + selected.Label);
            skill.Foreground = Accent;
            skill.Margin = new Thickness(0, 7, 0, 16);
            column.Children.Add(skill);

            var controls = new WrapPanel();
            column.Children.Add(controls);
            var provider = new ComboBox { Width = 160, ItemsSource = new[] { AgentRunner.Codex, AgentRunner.Claude },
                SelectedItem = selectedAgent ?? (Same(hubAgent, AgentRunner.Claude) ? AgentRunner.Claude : AgentRunner.Codex),
                Margin = new Thickness(0, 0, 8, 6) };
            Accessible(provider, "Agente de la prueba");
            controls.Children.Add(provider);
            var chooseProject = AssistantButton(controls, "Elegir proyecto…");
            var chooseExecutable = AssistantButton(controls, "Elegir ejecutable…");
            var context = Label("");
            context.Foreground = Muted;
            context.Margin = new Thickness(0, 0, 0, 11);
            column.Children.Add(context);
            var promptLabel = Label("Caso de prueba");
            promptLabel.FontWeight = FontWeights.SemiBold;
            column.Children.Add(promptLabel);
            var task = new TextBox { Text = initial ?? "", MinHeight = 95, MaxHeight = 185, MaxLength = 3000, AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 5, 0, 10) };
            Accessible(task, "Describe qué quieres probar con la skill");
            column.Children.Add(task);
            var runRow = new WrapPanel();
            column.Children.Add(runRow);
            var run = AssistantButton(runRow, "Ejecutar prueba", true);
            var compare = AssistantButton(runRow, "Comparar versiones");
            var history = AssistantButton(runRow, "Historial de pruebas");
            history.Click += (s, e) => Run(ShowTestHistory);
            var notice = Label("La prueba envía el caso al agente seleccionado y accede al proyecto en solo lectura.");
            notice.Foreground = Muted;
            notice.FontSize = 12;
            notice.Margin = new Thickness(0, 4, 0, 0);
            column.Children.Add(notice);
            testOutcome = new ContentControl { Margin = new Thickness(0, 19, 0, 0) };
            Accessible(testOutcome, "Resultado de la prueba");
            column.Children.Add(testOutcome);

            string project = selectedProject ?? (Directory.Exists(library.Project) ? library.Project : null);
            compare.Click += (s, e) => Run(() => OpenLabPage(selected, task.Text, (string)provider.SelectedItem, project));
            string executable = null;
            Action update = () =>
            {
                string agent = (string)provider.SelectedItem ?? AgentRunner.Codex;
                if (!assistantExecutables.TryGetValue(agent, out executable)) executable = AgentRunner.FindExecutable(agent);
                chooseExecutable.Visibility = executable == null ? Visibility.Visible : Visibility.Collapsed;
                context.Text = project == null ? "Elige la carpeta del proyecto de prueba." : "Proyecto · " + project;
                if (executable == null) context.Text += "\n" + agent + " no está disponible en la ruta habitual.";
                context.ToolTip = context.Text;
                run.IsEnabled = project != null && executable != null && !String.IsNullOrWhiteSpace(task.Text);
            };
            provider.SelectionChanged += (s, e) => update();
            task.TextChanged += (s, e) => update();
            chooseProject.Click += (s, e) => Run(() =>
            {
                string folder = ExplorerFolderPicker.Choose(window, "Proyecto de prueba", "Elegir proyecto");
                if (folder != null) project = folder;
                update();
            });
            chooseExecutable.Click += (s, e) => Run(() =>
            {
                string agent = (string)provider.SelectedItem ?? AgentRunner.Codex;
                string expected = agent == AgentRunner.Codex ? "codex.exe" : "claude.exe";
                var picker = new Microsoft.Win32.OpenFileDialog { Title = "Selecciona " + expected,
                    CheckFileExists = true, Filter = "Ejecutable del agente|" + expected };
                if (picker.ShowDialog(window) != true) return;
                if (!Same(Path.GetFileName(picker.FileName), expected)) throw new IOException("Selecciona " + expected + ".");
                assistantExecutables[agent] = picker.FileName;
                update();
            });
            run.Click += (s, e) => Run(() =>
            {
                if (agentRequest != null) { Status("Ya hay una solicitud en curso."); return; }
                testOutcome.Content = Label("Esperando la respuesta del agente…");
                RunAssistant(AssistantAction.Test, (string)provider.SelectedItem, executable, project, task.Text.Trim(), selected);
            });
            update();
            RenderList();
        }

        void RenderAgentOutcome(string agent, string project, Copy skill, string reply)
        {
            if (hubPage != HubPage.Test || hubSkill == null || !Same(hubSkill.File, skill.File) || testOutcome == null)
                OpenTestPage(skill, Get<TextBox>("AssistantTask").Text, agent, project);
            if (hubPage != HubPage.Test || testOutcome == null) return;
            StopHubMedia();
            var result = new StackPanel();
            var heading = Label("Resultado de " + agent);
            heading.FontSize = 21;
            heading.FontWeight = FontWeights.SemiBold;
            heading.Margin = new Thickness(0, 0, 0, 9);
            result.Children.Add(heading);
            var output = new FlowDocumentScrollViewer { Document = Markdown.Render(reply), IsToolBarVisible = false,
                Background = EditorSurface, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 240, MaxHeight = 500 };
            Accessible(output, "Respuesta real del agente");
            result.Children.Add(output);
            var actions = new WrapPanel { Margin = new Thickness(0, 9, 0, 0) };
            result.Children.Add(actions);
            var copy = AssistantButton(actions, "Copiar resultado");
            copy.Click += (s, e) => Run(() => Clipboard.SetText(reply));
            testOutcome.Content = result;
            heading.BringIntoView();
        }
    }
}

