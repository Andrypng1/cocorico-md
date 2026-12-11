using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Cocorico
{
    sealed partial class App
    {
        enum HubPage { Home, Library, Skill, Editor, Test, Lab }
        HubPage hubPage;
        Copy hubSkill;
        string hubAgent, hubSignature;
        PreviewPlayer hubPlayer;
        SubtitleDemo hubSubtitle;

        void ShowHubPage(HubPage page)
        {
            if (hubPage != page) StopHubMedia();
            hubPage = page;
            Get<ScrollViewer>("Start").Visibility = page == HubPage.Home ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("LibraryPane").Visibility = page == HubPage.Library ? Visibility.Visible : Visibility.Collapsed;
            Get<ScrollViewer>("SkillPane").Visibility = page == HubPage.Skill ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("EditorPane").Visibility = page == HubPage.Editor ? Visibility.Visible : Visibility.Collapsed;
            Get<ScrollViewer>("TestPane").Visibility = page == HubPage.Test ? Visibility.Visible : Visibility.Collapsed;
            Get<ScrollViewer>("LabPane").Visibility = page == HubPage.Lab ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("HomeNav").Background = page == HubPage.Home ? Soft : Brushes.Transparent;
            Get<Button>("LibraryNav").Background = page == HubPage.Home ? Brushes.Transparent : Soft;
        }

        void StopHubMedia()
        {
            StopLabPlayback();
            if (hubPlayer != null) { hubPlayer.Stop(); hubPlayer = null; }
            if (hubSubtitle != null) { hubSubtitle.Stop(); hubSubtitle = null; }
        }

        void NavigateHub(HubPage page)
        {
            if (copying || !LeaveEditor()) return;
            ShowHubPage(page);
            RenderList();
            if (page == HubPage.Library) search.Focus();
        }

        bool LeaveEditor()
        {
            if (hubPage != HubPage.Editor) return true;
            if (!CanLeave()) return false;
            if (Dirty) Show(null);
            StopMainDemo();
            return true;
        }

        void SetLibraryFilter(string name)
        {
            if (filter.Items.Contains(name)) filter.SelectedItem = name;
            if (hubPage == HubPage.Home) ShowHubPage(HubPage.Library);
        }

        void StyleLibraryFilters(string value)
        {
            Get<Button>("FilterAll").Background = value == "Todos" ? Soft : ControlFill;
            Get<Button>("FilterFavorites").Background = value == "Favoritas" ? Soft : ControlFill;
            Get<Button>("FilterRecent").Background = value == "Recientes" ? Soft : ControlFill;
        }

        void FindFromHome()
        {
            var query = Get<TextBox>("AssistantTask");
            string task = query.Text.Trim();
            var result = Get<ContentControl>("HomeResult");
            if (task.Length == 0)
            {
                result.Content = Label("Escribe una tarea para empezar.");
                query.Focus();
                return;
            }
            List<AgentRunner.Match> matches = AgentRunner.Recommend(task, All);
            var content = new StackPanel();
            var heading = Label(matches.Count == 0 ? "No encontramos una skill para esta tarea" : "Skills relacionadas");
            heading.FontWeight = FontWeights.SemiBold;
            heading.Margin = new Thickness(0, 0, 0, 8);
            content.Children.Add(heading);
            var actions = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
            if (matches.Count == 0)
            {
                var create = AssistantButton(actions, "Crear borrador", true);
                create.Click += (s, e) => Run(() => OpenAssistant(task, AssistantAction.Create));
            }
            else
            {
                foreach (var match in matches.Take(3))
                {
                    var row = new WrapPanel { Margin = new Thickness(0, 3, 0, 10) };
                    var name = Label(match.Copy.Key);
                    name.FontSize = 20;
                    name.FontWeight = FontWeights.SemiBold;
                    content.Children.Add(name);
                    var why = Label(match.Evidence + " · " + match.Agents);
                    why.Foreground = Muted;
                    why.Margin = new Thickness(0, 5, 0, 0);
                    content.Children.Add(why);
                    var open = AssistantButton(row, "Ver ficha");
                    open.Click += (s, e) => Run(() => OpenLibraryPreview(match.Copy.Key, match.Copy.File));
                    content.Children.Add(row);
                }
            }
            content.Children.Add(actions);
            result.Content = new Border { Background = Paint("#29282E"), BorderBrush = Paint("#3D3B45"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
                Padding = new Thickness(15), Child = content };
            Get<Button>("EmptySearch").Style = (Style)window.Resources["Chip"];
        }

        void OpenSkillCard(string key, string path)
        {
            if (!LeaveEditor()) { RenderList(); return; }
            List<Copy> copies = DistinctCopies(Versions(key));
            if (copies.Count == 0 && active != null && Same(active.Key, key)) copies.Add(active);
            if (copies.Count == 0) return;
            Copy selected = copies.FirstOrDefault(copy => Same(copy.File, path))
                ?? copies.FirstOrDefault(copy => Installed(copy) && Same(copy.Root.Agent, (string)filter.SelectedItem))
                ?? copies.FirstOrDefault(InCodex) ?? copies[0];
            if (hubSkill == null || !Same(hubSkill.Key, selected.Key))
                hubAgent = Installed(selected) ? selected.Root.Agent : AgentRunner.Codex;
            hubSkill = selected;
            RememberSkill(key);
            ShowHubPage(HubPage.Skill);
            RenderSkillCard(copies);
            RenderList();
        }

        void BackToSkill()
        {
            if (!CanLeave()) return;
            Copy target = active;
            if (Dirty) Show(null);
            if (target == null) { ShowHubPage(HubPage.Home); RenderList(); return; }
            ShowHubPage(HubPage.Skill);
            OpenSkillCard(target.Key, target.File);
        }

        static string CardSignature(IEnumerable<Copy> copies)
        {
            return String.Join("\n", copies.OrderBy(copy => copy.File)
                .Select(copy => copy.File + ":" + copy.Modified.Ticks + ":" + copy.Text.GetHashCode()));
        }

        void RefreshHubSkill()
        {
            if (hubPage != HubPage.Skill || hubSkill == null) return;
            var copies = DistinctCopies(Versions(hubSkill.Key));
            if (copies.Count == 0)
            {
                if (!File.Exists(hubSkill.File)) { NavigateHub(HubPage.Library); return; }
                copies.Add(hubSkill);
            }
            if (CardSignature(copies) == hubSignature) return;
            hubSkill = copies.FirstOrDefault(copy => Same(copy.File, hubSkill.File)) ?? copies[0];
            RenderSkillCard(copies);
        }

        static bool AvailableIn(Copy copy, string agent)
        {
            return Installed(copy) && Same(copy.Root.Agent, agent);
        }

        static bool CanInvokeFromCard(Copy copy, string agent)
        {
            return AvailableIn(copy, agent) && Invocation(copy).Length != 0 && CatalogWarning(copy).Length == 0;
        }

        static string CardCommand(Copy copy, string agent)
        {
            string invocation = Invocation(copy);
            return invocation.Length != 0 && Same(agent, AgentRunner.Claude) ? "/" + invocation.Substring(1) : invocation;
        }

        StackPanel WorkColumn()
        {
            return new StackPanel { Margin = (Thickness)window.Resources["PageInset"], MaxWidth = 780 };
        }

        void RenderSkillCard(List<Copy> copies)
        {
            StopHubMedia();
            var selected = hubSkill;
            hubSignature = CardSignature(copies);
            var pane = Get<ScrollViewer>("SkillPane");
            var column = WorkColumn();
            pane.Content = column;
            pane.ScrollToTop();
            var title = Label(selected.Key);
            title.FontSize = 32; title.FontWeight = FontWeights.SemiBold;
            column.Children.Add(title);
            var description = Label(String.IsNullOrWhiteSpace(selected.Description) ? "Esta skill todavía no tiene descripción." : selected.Description);
            description.Foreground = Muted;
            description.Margin = new Thickness(0, 7, 0, 10);
            column.Children.Add(description);

            var installed = copies.Where(Installed).Select(copy => copy.Root.Agent).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var locations = Label(installed.Length == 0 ? "Sin instalar" : "Disponible en " + String.Join(" · ", installed));
            locations.Foreground = Accent;
            locations.Margin = new Thickness(0, 0, 0, 11);
            column.Children.Add(locations);
            string issue = CatalogWarning(selected);
            if (issue.Length != 0)
            {
                var notice = Label(issue); notice.Foreground = CatalogAlert; notice.Margin = new Thickness(0, 0, 0, 8);
                column.Children.Add(notice);
            }

            var actionRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            column.Children.Add(actionRow);
            string[] providers = library.Roots().Where(root => root.Agent != Library.Local).Select(root => root.Agent)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (!providers.Any(agent => Same(agent, hubAgent))) hubAgent = providers.FirstOrDefault();
            var agentBox = new ComboBox { ItemsSource = providers, SelectedItem = hubAgent, Width = 125,
                Margin = new Thickness(0, 0, 8, 6) };
            Accessible(agentBox, "Agente para instalar o usar la skill");
            actionRow.Children.Add(agentBox);
            bool installedHere = copies.Any(copy => CanInvokeFromCard(copy, hubAgent));
            var primary = AssistantButton(actionRow, installedHere ? "Copiar comando" : "Instalar en…", true);
            primary.IsEnabled = installedHere || (Manifest.Read(selected.Text).RequiredProblem().Length == 0 && hubAgent != null);
            var edit = AssistantButton(actionRow, "Editar");
            var test = AssistantButton(actionRow, "Probar");
            var more = AssistantButton(actionRow, "Más acciones ▾");
            primary.Click += (s, e) => Run(() =>
            {
                Copy installedCopy = copies.FirstOrDefault(copy => CanInvokeFromCard(copy, hubAgent));
                if (installedCopy != null)
                {
                    string command = CardCommand(installedCopy, hubAgent);
                    Clipboard.SetText(command);
                    Status("Comando copiado · " + command);
                }
                else WithCardCopy(() => InstallMenu(primary, hubAgent));
            });
            edit.Click += (s, e) => Run(() => { if (EditPickerCopy(selected)) DisplayPreview(false); });
            test.Click += (s, e) => Run(() => OpenTestPage(selected, Get<TextBox>("AssistantTask").Text));
            more.Click += (s, e) => Run(() => CardActions(more));
            agentBox.SelectionChanged += (s, e) =>
            {
                if (agentBox.SelectedItem == null) return;
                hubAgent = (string)agentBox.SelectedItem;
                bool hasCommand = copies.Any(copy => CanInvokeFromCard(copy, hubAgent));
                primary.Content = hasCommand ? "Copiar comando" : "Instalar en…";
                Accessible(primary, (string)primary.Content);
                primary.IsEnabled = hasCommand || Manifest.Read(selected.Text).RequiredProblem().Length == 0;
            };

            if (copies.Count > 1)
            {
                var selector = CopySelector("Copia que se muestra en la ficha", copies);
                selector.SelectedItem = copies.First(copy => Same(copy.File, selected.File));
                selector.Margin = new Thickness(0, 0, 0, 10);
                selector.MaxWidth = 280;
                selector.HorizontalAlignment = HorizontalAlignment.Left;
                column.Children.Add(selector);
                selector.SelectionChanged += (s, e) =>
                {
                    var chosen = selector.SelectedItem as Copy;
                    if (chosen != null && !Same(chosen.File, hubSkill.File))
                    {
                        hubSkill = chosen;
                        if (Installed(chosen)) hubAgent = chosen.Root.Agent;
                        RenderSkillCard(copies);
                    }
                };
            }

            AddSkillDetails(column, selected, copies, providers);
            AttachHubDemo(column, selected, true);
            var estimate = new TextBlock { FontSize = 12, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
            ShowTokens(estimate, selected.Description, selected.Text);
            column.Children.Add(estimate);
        }

        void AttachHubDemo(Panel host, Copy copy, bool allowImage)
        {
            if (Same(copy.Key, SubtitleDemo.SkillName))
            {
                hubSubtitle = new SubtitleDemo();
                host.Children.Add(hubSubtitle);
                hubSubtitle.Play();
                return;
            }
            if (allowImage)
                try
                {
                    string path = PreviewPath(copy);
                    if (File.Exists(path))
                    {
                        host.Children.Add(Label("Resultado de ejemplo"));
                        var image = new Image { Source = LoadPreviewImage(path), MaxHeight = 255,
                            Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
                        Accessible(image, "Imagen de ejemplo de la skill");
                        host.Children.Add(image);
                        return;
                    }
                }
                catch (Exception error) { LogError(library.Data, error); }
            hubPlayer = CreatePlayer(copy);
            host.Children.Add(hubPlayer);
            hubPlayer.Play();
        }

        void WithCardCopy(Action action)
        {
            if (hubSkill == null || copying) return;
            Copy existing = Library.Read(hubSkill.File, hubSkill.Root);
            active = existing;
            draft = false;
            busy = true;
            editor.Text = baseline = existing.Text;
            busy = false;
            attachments.Clear();
            action();
        }

        void CardActions(Button anchor)
        {
            if (hubSkill == null) return;
            Copy skill = hubSkill;
            var menu = Menu(anchor);
            if (DuplicateKind(Versions(skill.Key)) == 2)
            {
                Option(menu, "Comparar copias…", () => WithCardCopy(CompareCopies));
                Option(menu, "Sincronizar copias…", () => WithCardCopy(SyncNewest));
            }
            Option(menu, "Exportar carpeta…", () => WithCardCopy(Export));
            Option(menu, "Exportar ZIP…", () => ExportCopiesZip(new[] { skill }, skill.Key));
            Option(menu, "Exportar con relacionadas…", () => ExportRelatedZip(skill));
            Option(menu, "Instalar otra copia…", () => WithCardCopy(() => InstallMenu(anchor, null)));
            Option(menu, "Añadir o cambiar imagen de ejemplo…", () =>
            {
                if (ChoosePreviewImage(skill, window)) OpenSkillCard(skill.Key, skill.File);
            });
            Option(menu, "Historial de versiones…", () => WithCardCopy(History));
            if (sourceRecords.ContainsKey(skill.Key))
                Option(menu, "Buscar actualizaciones de la skill…", () => WithCardCopy(CheckSourceUpdate));
            Option(menu, "Mejorar con el asistente…", () => OpenAssistant(Get<TextBox>("AssistantTask").Text, AssistantAction.Improve, skill));
            Option(menu, "Abrir carpeta", () => Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(skill.File) + "\""));
            menu.IsOpen = true;
        }

        void EditorActions()
        {
            var menu = Menu("EditorMore");
            Option(menu, "Instalar en…", () => InstallMenu("EditorMore"));
            Option(menu, "Exportar carpeta…", Export);
            Option(menu, "Exportar ZIP…", ExportEditorZip);
            Option(menu, "Adjuntos…", () => AttachmentMenu("EditorMore"));
            if (active != null)
            {
                if (DuplicateKind(Versions(active.Key)) == 2)
                {
                    Option(menu, "Comparar copias…", CompareCopies);
                    Option(menu, "Sincronizar copias…", SyncNewest);
                }
                Option(menu, "Historial de versiones…", History);
                if (sourceRecords.ContainsKey(active.Key)) Option(menu, "Buscar actualizaciones…", CheckSourceUpdate);
                Option(menu, "Abrir carpeta", () => Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(active.File) + "\""));
            }
            menu.IsOpen = true;
        }

        void SettingsActions()
        {
            var menu = Menu("Settings");
            Option(menu, "Carpetas de agentes…", Agents);
            Option(menu, "Perfiles de proyecto…", ProjectProfiles);
            Option(menu, "Primeros pasos…", () => { if (!Dirty) ShowFirstRun(); else Status("Guarda el borrador antes de abrir la guía."); });
            if (!Dirty && File.Exists(RecoveryPath)) Option(menu, "Recuperar borrador…", OfferDraftRecovery);
            Option(menu, "Abrir proyecto…", () =>
            {
                string folder = ExplorerFolderPicker.Choose(window, "Proyecto de Cocorico MD", "Abrir proyecto");
                if (folder != null) SetProject(folder);
            });
            if (!String.IsNullOrEmpty(library.Project))
                Option(menu, "Cerrar proyecto", () => SetProject(""), library.Project);
            menu.IsOpen = true;
        }
    }
}

