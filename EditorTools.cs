using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Cocorico
{
    sealed partial class App
    {
        bool splitEditor;
        MarkdownHighlight markdownHighlight;

        void SetEditorColumns(bool split)
        {
            ((ColumnDefinition)window.FindName("EditorPreviewColumn")).Width = new GridLength(split ? 1 : 0, split ? GridUnitType.Star : GridUnitType.Pixel);
            Grid.SetColumn(preview, split ? 1 : 0);
            Grid.SetColumnSpan(preview, split ? 1 : 2);
            Get<Button>("SplitTab").Background = split ? Soft : Brushes.Transparent;
            Get<Button>("SplitTab").Foreground = Ink;
        }

        void DisplaySplitEditor()
        {
            DisplayPreview(false);
            splitEditor = true;
            SetEditorColumns(true);
            Get<Button>("MarkdownTab").Background = Brushes.Transparent;
            Get<Button>("MarkdownTab").Foreground = Ink;
            Get<Button>("SplitTab").Foreground = Accent;
            preview.Visibility = Visibility.Visible;
            UpdateEditor();
        }

        void GoToValidation()
        {
            var manifest = Manifest.Read(editor.Text);
            string field = Manifest.ValidName(manifest.Name) ? "description" : "name";
            var match = Regex.Match(editor.Text, @"(?m)^\s*" + field + @"\s*:");
            int offset = match.Success ? match.Index + match.Value.IndexOf(field, StringComparison.Ordinal) : 0;
            DisplayPreview(false);
            editor.Focus();
            editor.Select(offset, match.Success ? field.Length : 0);
            int line = editor.GetLineIndexFromCharacterIndex(offset);
            if (line >= 0) editor.ScrollToLine(line);
        }

        void FindReplaceEditor()
        {
            if (editor.Visibility != Visibility.Visible) DisplayPreview(false);
            var dialog = Panel("Buscar y reemplazar", 495, 330);
            var content = new StackPanel { Margin = new Thickness(18) };
            content.Children.Add(Label("Buscar texto"));
            var find = new TextBox { Text = editor.SelectedText };
            Accessible(find, "Buscar texto en Markdown");
            content.Children.Add(find);
            content.Children.Add(Label("Reemplazar con"));
            var replacement = new TextBox();
            Accessible(replacement, "Texto de reemplazo");
            content.Children.Add(replacement);
            var feedback = Label("");
            content.Children.Add(feedback);
            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            content.Children.Add(row);
            var next = AssistantButton(row, "Buscar siguiente", true);
            next.IsDefault = true;
            var replace = AssistantButton(row, "Reemplazar");
            var all = AssistantButton(row, "Reemplazar todo");
            bool selectedMatch = false;
            Action findNext = () =>
            {
                string term = find.Text;
                if (term.Length == 0) { feedback.Text = "Escribe el texto que quieres buscar."; return; }
                int index = editor.Text.IndexOf(term, editor.SelectionStart + editor.SelectionLength, StringComparison.OrdinalIgnoreCase);
                if (index < 0) index = editor.Text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                selectedMatch = index >= 0;
                if (!selectedMatch) { feedback.Text = "Sin coincidencias."; return; }
                editor.Select(index, term.Length);
                int line = editor.GetLineIndexFromCharacterIndex(index);
                if (line >= 0) editor.ScrollToLine(line);
                feedback.Text = "Coincidencia en la línea " + (line + 1) + ".";
            };
            find.TextChanged += (s, e) => selectedMatch = false;
            next.Click += (s, e) => findNext();
            replace.Click += (s, e) =>
            {
                if (!selectedMatch || !String.Equals(editor.SelectedText, find.Text, StringComparison.OrdinalIgnoreCase))
                { findNext(); return; }
                editor.SelectedText = replacement.Text;
                selectedMatch = false;
                feedback.Text = "Coincidencia reemplazada.";
            };
            all.Click += (s, e) =>
            {
                if (find.Text.Length == 0) return;
                var pattern = new Regex(Regex.Escape(find.Text), RegexOptions.IgnoreCase);
                var matches = pattern.Matches(editor.Text);
                if (matches.Count == 0) { feedback.Text = "Sin coincidencias."; return; }
                using (editor.DeclareChangeBlock())
                {
                    for (int i = matches.Count - 1; i >= 0; i--)
                    {
                        editor.Select(matches[i].Index, matches[i].Length);
                        editor.SelectedText = replacement.Text;
                    }
                }
                selectedMatch = false;
                feedback.Text = "Coincidencias reemplazadas: " + matches.Count + ".";
            };
            content.Children.Add(new Button { Content = "Cerrar", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right });
            dialog.Content = content;
            dialog.Loaded += (s, e) => { find.Focus(); find.SelectAll(); };
            ShowPanel(dialog);
            editor.Focus();
        }

        void InitializeMarkdownHighlight()
        {
            if (markdownHighlight != null) return;
            var layer = AdornerLayer.GetAdornerLayer(editor);
            if (layer == null) return;
            markdownHighlight = new MarkdownHighlight(editor);
            layer.Add(markdownHighlight);
            editor.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => RefreshMarkdownHighlight()));
            editor.SizeChanged += (s, e) => RefreshMarkdownHighlight();
        }

        void RefreshMarkdownHighlight()
        {
            if (markdownHighlight != null) markdownHighlight.InvalidateVisual();
        }
    }

    sealed class MarkdownHighlight : Adorner
    {
        static readonly Regex Markup = new Regex(@"(?m)^(?: {0,3})(#{1,6}(?=\s)|---[ \t]*$|\x60{3,}|>\s?|[-*+](?=\s)|[a-zA-Z][\w-]*:(?=\s))|\x60[^\x60\r\n]+\x60|\*\*[^*\r\n]+\*\*");
        static readonly Brush Shade = new SolidColorBrush(Color.FromArgb(55, 203, 170, 255));
        readonly TextBox editor;

        internal MarkdownHighlight(TextBox editor) : base(editor)
        {
            this.editor = editor;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext drawing)
        {
            if (!editor.IsVisible || editor.LineCount == 0) return;
            int first = editor.GetFirstVisibleLineIndex(), last = editor.GetLastVisibleLineIndex();
            if (first < 0 || last < first) return;
            drawing.PushClip(new RectangleGeometry(new Rect(0, 0, editor.ActualWidth, editor.ActualHeight)));
            for (int line = first; line <= last; line++)
            {
                string text = editor.GetLineText(line);
                if (String.IsNullOrEmpty(text)) continue;
                int start = editor.GetCharacterIndexFromLineIndex(line);
                foreach (Match match in Markup.Matches(text))
                {
                    Rect a = editor.GetRectFromCharacterIndex(start + match.Index);
                    Rect b = editor.GetRectFromCharacterIndex(start + match.Index + match.Length - 1, true);
                    if (!a.IsEmpty && !b.IsEmpty && b.X > a.X)
                        drawing.DrawRoundedRectangle(Shade, null, new Rect(a.X, a.Y, b.X - a.X, a.Height), 3, 3);
                }
            }
            drawing.Pop();
        }
    }
}

