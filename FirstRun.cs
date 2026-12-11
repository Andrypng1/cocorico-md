using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Cocorico
{
    sealed partial class App
    {
        string FirstRunMarker { get { return Path.Combine(library.Data, "bienvenida-completada"); } }

        void InitializeFirstRun()
        {
            if (checkingStartup) return;
            checkingStartup = true;
            bool hasRecovery = File.Exists(RecoveryPath);
            if (hasRecovery) { Run(OfferDraftRecovery); return; }
            if (!File.Exists(FirstRunMarker)) Run(ShowFirstRun);
        }

        void ShowFirstRun()
        {
            var dialog = Panel("Primeros pasos", 610, 390);
            var layout = new StackPanel { Margin = new Thickness(22) };
            dialog.Content = layout;
            var count = Label("");
            count.Foreground = Muted;
            layout.Children.Add(count);
            var heading = Label("");
            heading.FontSize = 27;
            heading.FontWeight = FontWeights.SemiBold;
            heading.Margin = new Thickness(0, 6, 0, 12);
            layout.Children.Add(heading);
            var message = Label("");
            message.MinHeight = 64;
            layout.Children.Add(message);
            var choices = new WrapPanel();
            layout.Children.Add(choices);
            var available = new ComboBox { Width = 270, DisplayMemberPath = "AssistantLabel", Margin = new Thickness(0, 0, 8, 6) };
            Accessible(available, "Skill para la primera prueba");
            choices.Children.Add(available);
            var import = AssistantButton(choices, "Elegir archivo o ZIP…");
            var folder = AssistantButton(choices, "Elegir carpeta…");
            var actions = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
            layout.Children.Add(actions);
            var advance = AssistantButton(actions, "Continuar", true);
            var skip = AssistantButton(actions, "Omitir guía");
            int step = 0;
            bool importing = false;
            Copy imported = null, trial = null;
            Action render = () =>
            {
                count.Text = "Paso " + (step + 1) + " de 3";
                heading.Text = new[] { "Detectar agentes", "Importar una skill", "Probar una skill" }[step];
                import.Visibility = folder.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
                available.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
                advance.Content = step == 2 ? (available.Items.Count > 0 ? "Abrir prueba" : "Terminar") : "Continuar";
                if (step == 0)
                    message.Text = String.Join("\n", new[] { AgentRunner.Codex, AgentRunner.Claude }.Select(agent => agent +
                        (AgentRunner.FindExecutable(agent) == null ? " · Ejecutable sin detectar" : " · Detectado")));
                if (step == 1) message.Text = imported == null ? "Elige una carpeta, un ZIP o un SKILL.md para añadirlo a tu biblioteca." :
                    "Importada · " + imported.Key + ".";
                if (step == 2) message.Text = available.Items.Count == 0 ? "Cuando tengas una skill, abre su ficha y pulsa Probar." :
                    "Elige una skill y abre su pantalla de prueba.";
            };
            Action<string> add = path =>
            {
                if (path == null || importing) return;
                importing = true;
                advance.IsEnabled = import.IsEnabled = folder.IsEnabled = false;
                message.Text = "Importando…";
                Work(() => ImportPackage(path, library.Data, library.Drafts), copy =>
                {
                    imported = copy;
                    importing = false;
                    advance.IsEnabled = import.IsEnabled = folder.IsEnabled = true;
                    Refresh();
                    if (dialog.IsVisible) render();
                }, error =>
                {
                    importing = false;
                    advance.IsEnabled = import.IsEnabled = folder.IsEnabled = true;
                    LogError(library.Data, error);
                    if (dialog.IsVisible) message.Text = error.Message;
                });
            };
            import.Click += (s, e) => Run(() =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Filter = "Paquetes ZIP y archivos SKILL.md|*.zip;SKILL.md", CheckFileExists = true };
                if (picker.ShowDialog(dialog) == true) add(picker.FileName);
            });
            folder.Click += (s, e) => Run(() => add(ExplorerFolderPicker.Choose(dialog, "Elige la carpeta que contiene SKILL.md")));
            advance.Click += (s, e) =>
            {
                if (step == 2) { trial = available.SelectedItem as Copy; dialog.DialogResult = true; return; }
                if (++step == 2)
                {
                    available.ItemsSource = DistinctCopies((imported == null ? All : new[] { imported }.Concat(All))
                        .GroupBy(copy => copy.Key, StringComparer.OrdinalIgnoreCase).Select(group => group.First()));
                    available.SelectedIndex = available.Items.Count == 0 ? -1 : 0;
                }
                render();
            };
            skip.Click += (s, e) => dialog.DialogResult = false;
            render();
            ShowPanel(dialog);
            Library.Save(FirstRunMarker, "1");
            if (trial != null)
            {
                string agent = AgentRunner.FindExecutable(AgentRunner.Codex) == null &&
                    AgentRunner.FindExecutable(AgentRunner.Claude) != null ? AgentRunner.Claude : AgentRunner.Codex;
                OpenTestPage(trial, "", agent);
            }
        }
    }
}

