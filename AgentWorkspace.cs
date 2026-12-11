using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Cocorico
{
    sealed partial class App
    {
        readonly Dictionary<string, string> assistantExecutables = new Dictionary<string, string>(StringComparer.Ordinal);
        enum AssistantAction { None, Preview, Create, Improve, Test }

        static void Accessible(FrameworkElement control, string name)
        {
            AutomationProperties.SetName(control, name);
        }

        Button AssistantButton(Panel parent, string name, bool primary = false)
        {
            var button = new Button { Content = name, Margin = new Thickness(0, 0, 8, 6),
                Style = (Style)window.Resources[primary ? "Primary" : "Chip"] };
            Accessible(button, name);
            parent.Children.Add(button);
            return button;
        }

        void OpenAssistant(string initial, AssistantAction focusAction = AssistantAction.None, Copy context = null)
        {
            if (scanning || copying) return;
            bool focused = focusAction == AssistantAction.Create || focusAction == AssistantAction.Improve;
            var dialog = Panel(focusAction == AssistantAction.Create ? "Crear borrador" :
                focusAction == AssistantAction.Improve ? "Mejorar skill" : "Asistente de skills", focused ? 670 : 870, focused ? 460 : 720);
            dialog.MinWidth = 650;
            var root = new DockPanel { Margin = new Thickness(22) };
            dialog.Content = root;
            var bottom = new DockPanel();
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);
            var close = new Button { Content = "Cerrar", IsCancel = true, Margin = new Thickness(0, 9, 0, 0) };
            DockPanel.SetDock(close, Dock.Right);
            bottom.Children.Add(close);
            var state = Label("");
            state.Foreground = Muted;
            state.VerticalAlignment = VerticalAlignment.Center;
            bottom.Children.Add(state);
            Accessible(state, "Estado del asistente");

            var content = new StackPanel();
            root.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var title = Label("¿Qué quieres hacer?");
            title.FontSize = 26;
            title.FontWeight = FontWeights.SemiBold;
            content.Children.Add(title);
            content.Children.Add(new TextBlock { Text = "Ejemplo: limpiar los falsos arranques de una entrevista.",
                Foreground = Muted, Margin = new Thickness(0, 5, 0, 8), TextWrapping = TextWrapping.Wrap });
            var query = new TextBox { Text = initial, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 62, MaxHeight = 100,
                MaxLength = 3000, Margin = new Thickness(0, 0, 0, 10), FontSize = 15 };
            Accessible(query, "Describe el trabajo");
            content.Children.Add(query);
            var navigation = new WrapPanel();
            content.Children.Add(navigation);
            var find = AssistantButton(navigation, "Encontrar skills", true);
            var create = AssistantButton(navigation, "Crear borrador");
            var improve = AssistantButton(navigation, "Mejorar skill");
            var test = AssistantButton(navigation, "Probar con agente");

            var list = new ListBox { Background = WorkspaceSurface, Foreground = Ink, BorderBrush = ThemeLine,
                MinHeight = 105, Height = 165, Margin = new Thickness(0, 6, 0, 9) };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            Accessible(list, "Skills recomendadas");
            content.Children.Add(list);

            var selectedRow = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            content.Children.Add(selectedRow);
            var available = DistinctCopies(All).OrderBy(copy => copy.Key).ThenBy(copy => copy.Label).ToList();
            var previewSkill = new Button { Content = "Ver demo", Margin = new Thickness(8, 0, 0, 0) };
            Accessible(previewSkill, "Ver demo de la skill seleccionada");
            DockPanel.SetDock(previewSkill, Dock.Right);
            selectedRow.Children.Add(previewSkill);
            var current = CopySelector("Skill que se usará", available);
            var currentLabel = Label("Skill");
            currentLabel.VerticalAlignment = VerticalAlignment.Center;
            currentLabel.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(currentLabel, Dock.Left);
            selectedRow.Children.Add(currentLabel);
            selectedRow.Children.Add(current);
            var itemTemplate = new FrameworkElementFactory(typeof(TextBlock));
            itemTemplate.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("AssistantLabel"));
            current.ItemTemplate = new DataTemplate { VisualTree = itemTemplate };
            Copy startingCopy = context ?? active;
            if (startingCopy != null) current.SelectedItem = available.FirstOrDefault(copy => Same(copy.File, startingCopy.File));

            var agents = new WrapPanel { Margin = new Thickness(0, 1, 0, 3) };
            content.Children.Add(agents);
            var provider = new ComboBox { Width = 148, ItemsSource = new[] { AgentRunner.Codex, AgentRunner.Claude },
                SelectedIndex = 0, Margin = new Thickness(0, 0, 8, 6) };
            Accessible(provider, "Agente para crear, mejorar o probar");
            agents.Children.Add(provider);
            var locate = AssistantButton(agents, "Elegir ejecutable…");
            var projectButton = AssistantButton(agents, "Proyecto de prueba…");
            var info = Label("");
            info.Foreground = Muted;
            info.Margin = new Thickness(0, 0, 0, 5);
            content.Children.Add(info);
            var privacy = Label("La búsqueda es local. Crear, mejorar y probar envían la solicitud al agente elegido. La prueba accede al proyecto en modo de solo lectura.");
            privacy.Foreground = Muted;
            privacy.FontSize = 12;
            content.Children.Add(privacy);

            string project = Directory.Exists(library.Project) ? library.Project : null;
            string executable = null;
            string agent = AgentRunner.Codex;
            AssistantAction action = AssistantAction.None;
            Copy chosen = null;

            Action showProvider = () =>
            {
                agent = (string)provider.SelectedItem;
                if (!assistantExecutables.TryGetValue(agent, out executable)) executable = AgentRunner.FindExecutable(agent);
                info.Text = agent + (executable == null ? " · Ejecutable sin configurar" : " · Ejecutable disponible") +
                    (focused ? "" : project == null ? "\nElige un proyecto para probar la skill." : "\nProyecto · " + project);
                info.ToolTip = executable;
            };
            provider.SelectionChanged += (s, e) => showProvider();
            projectButton.Click += (s, e) => Run(() =>
            {
                string folder = ExplorerFolderPicker.Choose(dialog, "Elige el proyecto para la prueba", "Elegir proyecto");
                if (folder != null) project = folder;
                showProvider();
            });
            locate.Click += (s, e) => Run(() =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Title = "Elegir el ejecutable de " + agent,
                    CheckFileExists = true, Filter = "Ejecutable del agente|*.exe" };
                if (picker.ShowDialog(dialog) == true)
                {
                    string name = Path.GetFileName(picker.FileName);
                    string expected = agent == AgentRunner.Codex ? "codex.exe" : "claude.exe";
                    if (!Same(name, expected)) { state.Text = "Selecciona " + expected + "."; return; }
                    assistantExecutables[agent] = picker.FileName;
                }
                showProvider();
            });

            current.SelectionChanged += (s, e) =>
            {
                previewSkill.IsEnabled = current.SelectedItem != null;
                var selected = current.SelectedItem as Copy;
                current.ToolTip = selected == null ? null : selected.File;
            };
            previewSkill.IsEnabled = current.SelectedItem != null;
            list.SelectionChanged += (s, e) =>
            {
                var row = list.SelectedItem as ListBoxItem;
                if (row != null) current.SelectedItem = available.FirstOrDefault(copy => Same(copy.File, ((Copy)row.Tag).File));
            };
            Action findSkills = () =>
            {
                list.Items.Clear();
                string task = query.Text.Trim();
                if (task.Length == 0) { state.Text = "Describe primero lo que quieres hacer."; return; }
                var matches = AgentRunner.Recommend(task, All);
                foreach (var match in matches)
                {
                    var row = new StackPanel();
                    row.Children.Add(new TextBlock { Text = match.Copy.Key, FontWeight = FontWeights.SemiBold });
                    row.Children.Add(new TextBlock { Text = match.Evidence + "  ·  " + match.Agents,
                        Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap });
                    list.Items.Add(new ListBoxItem { Content = row, Tag = match.Copy,
                        ToolTip = match.Copy.Description });
                }
                if (matches.Count > 0) list.SelectedIndex = 0;
                state.Text = matches.Count == 0 ? "Sin coincidencias. Puedes crear un borrador." :
                    matches.Count + (matches.Count == 1 ? " coincidencia" : " coincidencias");
            };
            find.Click += (s, e) => Run(findSkills);
            Action<AssistantAction> request = requested =>
            {
                chosen = current.SelectedItem as Copy;
                if (requested != AssistantAction.Create && chosen == null)
                { state.Text = "Elige una skill en la lista o en el selector."; return; }
                if (requested != AssistantAction.Preview)
                {
                    if (query.Text.Trim().Length == 0) { state.Text = "Describe primero lo que quieres hacer."; return; }
                    if (executable == null) { state.Text = "Instala el CLI o elige su archivo .exe."; return; }
                    if (requested == AssistantAction.Test && project == null) { state.Text = "Elige un proyecto de prueba."; return; }
                    if (requested == AssistantAction.Improve && Dirty && active != null && Same(active.File, chosen.File))
                    { state.Text = "Guarda los cambios de esa skill antes de pedir una mejora."; return; }
                }
                action = requested;
                dialog.DialogResult = true;
            };
            previewSkill.Click += (s, e) => request(AssistantAction.Preview);
            list.MouseDoubleClick += (s, e) => { if (list.SelectedItem != null) request(AssistantAction.Preview); };
            create.Click += (s, e) => request(AssistantAction.Create);
            improve.Click += (s, e) => request(AssistantAction.Improve);
            test.Click += (s, e) => request(AssistantAction.Test);
            showProvider();
            if (focused)
            {
                title.Text = focusAction == AssistantAction.Create ? "Describe la skill que quieres crear" : "¿Qué quieres mejorar?";
                find.Visibility = test.Visibility = list.Visibility = projectButton.Visibility = Visibility.Collapsed;
                if (focusAction == AssistantAction.Create) improve.Visibility = selectedRow.Visibility = Visibility.Collapsed;
                else create.Visibility = previewSkill.Visibility = Visibility.Collapsed;
            }
            else if (initial.Trim().Length != 0) findSkills();
            dialog.Loaded += (s, e) => { query.Focus(); query.CaretIndex = query.Text.Length; };
            if (!ShowPanel(dialog)) return;
            if (action == AssistantAction.Preview) { OpenLibraryPreview(chosen.Key, chosen.File); return; }
            RunAssistant(action, agent, executable, project, query.Text.Trim(), chosen);
        }

        void RunAssistant(AssistantAction action, string agent, string executable, string project, string task, Copy chosen)
        {
            if (copying) return;
            bool testing = action == AssistantAction.Test;
            var origin = testOutcome;
            RunAgentRequest(testing ? "Prueba con " + agent : "Propuesta con " + agent, cancellation =>
            {
                Copy source = action == AssistantAction.Create ? null : Library.Read(chosen.File, chosen.Root);
                string request = testing ? AgentRunner.TestPrompt(task, source) : AgentRunner.AuthorPrompt(task, source);
                string answer = AgentRunner.Execute(agent, executable, library.Data, testing ? project : null, request, cancellation);
                if (!testing) answer = AgentRunner.AcceptDraft(answer, source == null ? null : Manifest.Read(source.Text).Name);
                return Tuple.Create(source, answer);
            }, result =>
            {
                Status("Respuesta de " + agent + " recibida.");
                if (testing)
                {
                    WriteTestHistory(result.Item1.Key, task, agent, project, result.Item2);
                    Action open = () => ShowAgentResult(agent, project, result.Item1, result.Item2);
                    if (hubPage == HubPage.Test && ReferenceEquals(origin, testOutcome) && hubSkill != null && Same(hubSkill.File, result.Item1.File)) open();
                    else OfferAgentResult(open);
                    return;
                }
                OfferAgentResult(() => {
                if (result.Item1 == null)
                {
                    if (CanLeave()) { Show(null, result.Item2); RenderList(); Status("Borrador listo · Revísalo y pulsa Guardar cuando esté listo."); }
                    return;
                }
                ApplyAgentProposal(result.Item1, result.Item2);
                });
            }, error =>
            {
                Status("El agente no completó la solicitud. " + error.Message);
                if (testing) WriteTestHistory(chosen.Key, task, agent, project, "Error: " + error.Message);
                if (testing && hubPage == HubPage.Test && ReferenceEquals(testOutcome, origin) && testOutcome != null)
                    testOutcome.Content = Label("La prueba no se completó. " + error.Message);
                LogError(library.Data, error);
            }, () => { if (testing && origin != null) origin.Content = Label("Prueba cancelada."); });
        }

        void ApplyAgentProposal(Copy original, string answer)
        {
            if (original.Text == answer) { Status("La propuesta coincide con la skill actual."); return; }
            var proposal = new Copy { Key = original.Key, File = Path.Combine(library.Data, "Propuesta del asistente", "SKILL.md"),
                Text = answer, Root = new SkillRoot("Asistente", "Propuesta", library.Data) };
            if (ShowComparison(new List<Copy> { original, proposal }, original, proposal, "Usar propuesta en el editor") == null) return;
            EnsureCurrent(original.File, original.Text);
            if (!EditPickerCopy(original)) return;
            EnsureCurrent(original.File, original.Text);
            DisplayPreview(false);
            editor.Text = answer;
            editor.Focus();
            Status("Propuesta en el editor · Pulsa Guardar para aplicarla.");
        }

        void ShowAgentResult(string agent, string project, Copy skill, string reply)
        {
            RenderAgentOutcome(agent, project, skill, reply);
        }
    }
}
