using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Threading;

namespace Cocorico
{
    public sealed class DraftSnapshot
    {
        public string File { get; set; }
        public string Text { get; set; }
        public string Baseline { get; set; }
        public Dictionary<string, string> Attachments { get; set; }
    }

    sealed partial class App
    {
        DispatcherTimer draftTimer;
        bool checkingRecovery;
        string RecoveryPath { get { return Path.Combine(library.Data, "borrador-recuperable.json"); } }

        static JavaScriptSerializer LocalJson()
        {
            return new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
        }

        void QueueDraft()
        {
            if (checkingRecovery) return;
            if (draftTimer == null)
            {
                draftTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                draftTimer.Tick += (s, e) =>
                {
                    draftTimer.Stop();
                    try { SaveDraftSnapshot(); }
                    catch (Exception error) { LogError(library.Data, error); Status("No se pudo autoguardar el borrador."); }
                };
            }
            draftTimer.Stop();
            draftTimer.Start();
        }

        void SaveDraftSnapshot()
        {
            if (checkingRecovery) return;
            if (!Dirty) { DiscardDraftSnapshot(); return; }
            var snapshot = new DraftSnapshot { File = active == null ? null : active.File, Text = editor.Text,
                Baseline = baseline, Attachments = new Dictionary<string, string>(attachments) };
            Library.Save(RecoveryPath, LocalJson().Serialize(snapshot));
        }

        void DiscardDraftSnapshot()
        {
            if (draftTimer != null) draftTimer.Stop();
            if (!checkingRecovery && File.Exists(RecoveryPath)) File.Delete(RecoveryPath);
        }

        DraftSnapshot ReadDraftSnapshot()
        {
            return File.Exists(RecoveryPath) ? LocalJson().Deserialize<DraftSnapshot>(File.ReadAllText(RecoveryPath)) : null;
        }

        void OfferDraftRecovery()
        {
            var saved = ReadDraftSnapshot();
            if (saved == null) return;
            var choice = MessageBox.Show(window, "Hay cambios autoguardados. ¿Quieres recuperarlos?",
                "Recuperar borrador", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (choice == MessageBoxResult.No) { DiscardDraftSnapshot(); return; }
            if (choice != MessageBoxResult.Yes) return;
            RestoreDraftSnapshot(saved, (current, recovered) =>
                ShowComparison(new List<Copy> { current, recovered }, current, recovered, "Recuperar en el editor",
                    "Original en disco", "Borrador autoguardado") != null);
        }

        bool RestoreDraftSnapshot(DraftSnapshot saved, Func<Copy, Copy, bool> confirm)
        {
            Copy current = null;
            if (saved.File != null && File.Exists(saved.File))
            {
                var known = All.FirstOrDefault(c => Same(c.File, saved.File));
                var root = known == null ? library.Roots().FirstOrDefault(r => saved.File.StartsWith(
                    r.Folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) : known.Root;
                current = Library.Read(saved.File, root);
            }
            if (saved.File != null && (current == null || current.Text != saved.Baseline))
            {
                var original = current ?? new Copy { File = saved.File, Key = "original ausente", Text = "" };
                var recovered = new Copy { File = RecoveryPath, Key = "borrador recuperado", Text = saved.Text };
                if (!confirm(original, recovered)) return false;
            }
            checkingRecovery = true;
            try
            {
                if (current == null) Show(null, saved.Text);
                else { Show(current); editor.Text = saved.Text; }
                if (saved.Attachments != null)
                    foreach (var item in saved.Attachments)
                        if (File.Exists(item.Value)) attachments[item.Key] = item.Value;
                UpdateEditor();
            }
            finally { checkingRecovery = false; }
            SaveDraftSnapshot();
            Status("Borrador recuperado en el editor.");
            return true;
        }
    }
}

