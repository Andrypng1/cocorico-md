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
        enum HubPage { Home, Library, Skill, Editor, Test, Lab, Discover }
        HubPage hubPage;
        Copy hubSkill;
        string hubAgent, hubSignature;
        PreviewPlayer hubPlayer;
        SubtitleDemo hubSubtitle;

        void ShowHubPage(HubPage page)
        {
            bool changed = hubPage != page;
            if (changed) StopHubMedia();
            hubPage = page;
            if (changed && (page == HubPage.Library || Get<ContentControl>("TableControls").Content != null))
                PlaceLibraryControls(page == HubPage.Library);
            Get<ScrollViewer>("Start").Visibility = page == HubPage.Home ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("LibraryPane").Visibility = page == HubPage.Library ? Visibility.Visible : Visibility.Collapsed;
            Get<ScrollViewer>("SkillPane").Visibility = page == HubPage.Skill ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("EditorPane").Visibility = page == HubPage.Editor ? Visibility.Visible : Visibility.Collapsed;
            Get<ScrollViewer>("TestPane").Visibility = page == HubPage.Test ? Visibility.Visible : Visibility.Collapsed;
            Get<ScrollViewer>("LabPane").Visibility = page == HubPage.Lab ? Visibility.Visible : Visibility.Collapsed;
            Get<ScrollViewer>("DiscoverPane").Visibility = page == HubPage.Discover ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("DiscoverNav").Background = page == HubPage.Discover ? Soft : Brushes.Transparent;
            if (changed) Animate(Get<FrameworkElement>(page == HubPage.Home ? "Start" : page == HubPage.Library ? "LibraryPane" : page == HubPage.Skill ? "SkillPane" : page == HubPage.Editor ? "EditorPane" : page == HubPage.Test ? "TestPane" : page == HubPage.Discover ? "DiscoverPane" : "LabPane"), 4, .85);
            Get<Button>("HomeNav").Background = page == HubPage.Home ? Soft : Brushes.Transparent;
            Get<Button>("LibraryNav").Background = page == HubPage.Home || page == HubPage.Discover ? Brushes.Transparent : Soft;
        }

        void PlaceLibraryControls(bool inTable)
        {
            var sidebar = Get<ContentControl>("SidebarControls");
            var table = Get<ContentControl>("TableControls");
            var controls = Get<StackPanel>("LibraryControls");
            (inTable ? sidebar : table).Content = null;
            (inTable ? table : sidebar).Content = controls;
            Get<Border>("SidebarPane").Visibility = inTable ? Visibility.Collapsed : Visibility.Visible;
            Get<GridSplitter>("SidebarSplitter").Visibility = inTable ? Visibility.Collapsed : Visibility.Visible;
            var workspace = Get<Grid>("WorkspacePane");
            Grid.SetColumn(workspace, inTable ? 0 : 1);
            Grid.SetColumnSpan(workspace, inTable ? 2 : 1);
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
            return new StackPanel { Margin = (Thickness)window.Resources["PageInset"], MaxWidth = (double)window.Resources["PageWidth"] };
        }

        DockPanel PageHeader(Panel page, string heading, string subtitle = null)
        {
            var header = new DockPanel { Margin = (Thickness)window.Resources["SectionGap"], LastChildFill = false };
            var text = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            var title = Label(heading);
            title.FontSize = (double)window.Resources["TitleSize"];
            title.FontWeight = FontWeights.SemiBold;
            text.Children.Add(title);
            if (!String.IsNullOrEmpty(subtitle))
            {
                var detail = Label(subtitle);
                detail.Foreground = Muted;
                detail.FontSize = (double)window.Resources["SupportSize"];
                detail.Margin = new Thickness(0, 4, 0, 0);
                text.Children.Add(detail);
            }
            page.Children.Add(header);
            header.Children.Add(text);
            return header;
        }

        StackPanel HeaderActions(DockPanel header)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(actions, Dock.Right);
            header.Children.Insert(0, actions);
            header.LastChildFill = true;
            return actions;
        }

        void SetIcon(Button button, string glyph, string name)
        {
            button.Content = new TextBlock { Text = glyph, FontFamily = (FontFamily)window.Resources["IconFont"] };
            button.ToolTip = name;
            Accessible(button, name);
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
            var header = PageHeader(column, selected.Key, selected.Label);
            var headerActions = HeaderActions(header);
            var description = Label(String.IsNullOrWhiteSpace(selected.Description) ? "Esta skill todavía no tiene descripción." : selected.Description);
            description.Foreground = Muted;
            description.Margin = (Thickness)window.Resources["RowGap"];
            column.Children.Add(description);

            var installed = copies.Where(Installed).Select(copy => copy.Root.Agent).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var locations = Label(installed.Length == 0 ? "Sin instalar" : "Disponible en " + String.Join(" · ", installed));
            locations.Foreground = Accent;
            locations.Margin = (Thickness)window.Resources["RowGap"];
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
                Margin = new Thickness(0, 0, 8, 4) };
            Accessible(agentBox, "Agente para instalar o usar la skill");
            headerActions.Children.Add(agentBox);
            bool installedHere = copies.Any(copy => CanInvokeFromCard(copy, hubAgent));
            var primary = AssistantButton(headerActions, installedHere ? "Copiar comando" : "Instalar en…", true);
            primary.IsEnabled = installedHere || (Manifest.Read(selected.Text).RequiredProblem().Length == 0 && hubAgent != null);
            var edit = AssistantButton(actionRow, "Editar");
            var test = AssistantButton(actionRow, "Probar con agente");
            var more = AssistantButton(actionRow, "Más acciones");
            SetIcon(more, "\uE712", "Más acciones");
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
            test.Click += (s, e) => Run(() => OpenTestPage(selected, String.Empty));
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
                selector.Margin = (Thickness)window.Resources["RowGap"];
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

            AttachHubDemo(column, selected, true);
            AddSkillDetails(column, selected, copies, providers);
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
            Option(menu, "Mejorar con el asistente…", () => OpenAssistant(String.Empty, AssistantAction.Improve, skill));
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

