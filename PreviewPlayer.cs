using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml;
using System.Xml.Linq;

namespace Cocorico
{
    sealed class PreviewPlayer : StackPanel
    {
        internal const int MaxBytes = 65536, MaxDuration = 15000;
        static readonly Brush Ink = App.ThemeBrush("Ink"), Muted = App.ThemeBrush("Muted"), Accent = App.ThemeBrush("Accent");
        static readonly Brush Surface = App.WorkspaceSurface, PanelFill = Color("#2D2B33");
        readonly PreviewPlan plan;
        readonly Stopwatch clock = new Stopwatch();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        readonly Border stage;
        readonly ProgressBar progress;
        readonly TextBlock heading, note;
        readonly Action<Exception> log;
        readonly Func<PreviewPlan> fallback;
        int sceneIndex = -1;
        Action<int> drawFrame;

        internal sealed class Item
        {
            public string Kind, Text, Position;
            public int At, Size;
            public Brush Ink, Background;
        }

        internal sealed class Scene
        {
            public string Type, Image;
            public Func<string> ImagePath;
            public int Duration;
            public List<Item> Items;
            public Brush Ink, Background;
            public string Position;
            public int Size;
        }

        internal sealed class PreviewPlan
        {
            public string Title, Note;
            public bool Vertical;
            public readonly List<Scene> Scenes = new List<Scene>();
            public int Duration { get { return Scenes.Sum(scene => scene.Duration); } }
        }

        internal static XDocument ReadXml(Stream input, long limit)
        {
            using (var buffer = new MemoryStream())
            {
                byte[] chunk = new byte[4096];
                int read;
                while ((read = input.Read(chunk, 0, chunk.Length)) != 0)
                {
                    if (buffer.Length + read > limit) throw new IOException("La demo supera el tamaño permitido.");
                    buffer.Write(chunk, 0, read);
                }
                buffer.Position = 0;
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                    MaxCharactersInDocument = limit };
                using (XmlReader reader = XmlReader.Create(buffer, settings)) return XDocument.Load(reader);
            }
        }

        internal static PreviewPlan Parse(XDocument document, Func<string, string> imagePath = null)
        {
            XElement root = document.Root;
            if (root == null || root.Name != "preview" || root.Descendants().Take(41).Count() > 40)
                throw new IOException("Formato de demo inválido o más de 40 elementos.");
            var plan = new PreviewPlan { Title = Cut((string)root.Attribute("title") ?? "Demo de la skill"),
                Note = Cut((string)root.Attribute("note") ?? "Ejemplo visual"), Vertical = (string)root.Attribute("aspect") == "vertical" };
            int remaining = MaxDuration;
            foreach (XElement node in root.Elements("scene"))
            {
                string type = (string)node.Attribute("type");
                string[] roles;
                switch (type)
                {
                    case "chat": roles = new[] { "user", "step", "result" }; break;
                    case "beforeafter": roles = new[] { "before", "after" }; break;
                    case "text": roles = new[] { "word" }; break;
                    case "steps": roles = new[] { "step" }; break;
                    case "code": roles = new[] { "line" }; break;
                    case "image": roles = new string[0]; break;
                    default: continue;
                }
                if (remaining < 1) break;
                int duration = Math.Min(remaining, Number(node, "duration", 3000, 1, MaxDuration));
                var scene = new Scene { Type = type, Duration = duration, Items = new List<Item>(),
                    Ink = ReadColor(node, "color", Ink), Background = ReadColor(node, "background", Surface),
                    Position = (string)node.Attribute("position") ?? "center", Size = Number(node, "size", 33, 12, 80) };
                if (type == "image")
                {
                    string source = (string)node.Attribute("src");
                    if (String.IsNullOrWhiteSpace(source) || imagePath == null) throw new IOException("La escena de imagen requiere un archivo dentro de assets/.");
                    scene.Image = imagePath(source);
                    scene.ImagePath = () => imagePath(source);
                }
                int order = 0;
                foreach (XElement element in node.Elements().Where(child => child.Name.NamespaceName.Length == 0 &&
                    roles.Contains(child.Name.LocalName)))
                {
                    int defaultAt = element.Name == "after" ? duration / 2 : element.Name == "before" ? 0 :
                        Math.Min(duration - 1, order * 320);
                    scene.Items.Add(new Item { Kind = element.Name.LocalName, Text = Cut(element.Value),
                        At = Number(element, "at", defaultAt, 0, duration - 1),
                        Size = Number(element, "size", scene.Size, 12, 80),
                        Position = (string)element.Attribute("position") ?? scene.Position,
                        Ink = ReadColor(element, "color", scene.Ink), Background = ReadColor(element, "background", PanelFill) });
                    order++;
                }
                if (scene.Items.Count == 0 && scene.Image == null) continue;
                if (type == "text") scene.Items = scene.Items.OrderBy(item => item.At).ToList();
                plan.Scenes.Add(scene);
                remaining -= duration;
            }
            if (plan.Scenes.Count == 0) throw new IOException("La demo no contiene escenas compatibles.");
            return plan;
        }

        static int Number(XElement element, string name, int fallback, int min, int max)
        {
            int number;
            return Int32.TryParse((string)element.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)
                ? Math.Max(min, Math.Min(max, number)) : fallback;
        }

        static string Cut(string value) { return value.Length <= 400 ? value : value.Substring(0, 397) + "…"; }
        static Brush Color(string value) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)); }

        static Brush ReadColor(XElement element, string name, Brush fallback)
        {
            string value = (string)element.Attribute(name);
            if (value == null || !System.Text.RegularExpressions.Regex.IsMatch(value, @"^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$"))
                return fallback;
            return Color(value);
        }

        public PreviewPlayer(PreviewPlan plan, Action<Exception> log, Func<PreviewPlan> fallback)
        {
            this.plan = plan;
            this.log = log;
            this.fallback = fallback;
            var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            var repeat = new Button { Content = "Repetir", MinWidth = 75 };
            AutomationProperties.SetName(repeat, "Repetir demostración");
            repeat.Click += (s, e) => Play();
            DockPanel.SetDock(repeat, Dock.Right);
            toolbar.Children.Add(repeat);
            heading = Text(plan.Title, Ink);
            heading.FontWeight = FontWeights.SemiBold;
            heading.VerticalAlignment = VerticalAlignment.Center;
            heading.Margin = new Thickness(0, 0, 8, 0);
            toolbar.Children.Add(heading);
            Children.Add(toolbar);
            stage = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                BorderBrush = PanelFill, Background = Surface, Padding = new Thickness(12), ClipToBounds = true,
                MinHeight = plan.Vertical ? 295 : 185, MaxWidth = plan.Vertical ? 255 : 590 };
            AutomationProperties.SetName(stage, "Escenario de la demostración");
            Children.Add(stage);
            progress = new ProgressBar { Height = 3, Maximum = plan.Duration, Foreground = Accent,
                Background = PanelFill, Margin = new Thickness(0, 6, 0, 5) };
            AutomationProperties.SetName(progress, "Progreso de la demostración");
            Children.Add(progress);
            note = Text(plan.Note, Muted);
            note.FontSize = 12;
            Children.Add(note);
            timer.Tick += (s, e) =>
            {
                int elapsed = (int)Math.Min(clock.ElapsedMilliseconds, this.plan.Duration);
                RenderAt(elapsed);
                if (elapsed >= this.plan.Duration) Stop();
            };
            Unloaded += (s, e) => Stop();
        }

        public void Play()
        {
            Stop();
            sceneIndex = -1;
            SetLabels(plan);
            if (!SystemParameters.ClientAreaAnimation) { RenderAt(plan.Duration); return; }
            clock.Restart();
            timer.Start();
            RenderAt(0);
        }

        public void Stop() { timer.Stop(); clock.Stop(); }

        void RenderAt(int elapsed)
        {
            try { RenderPlan(plan, elapsed); }
            catch (Exception error)
            {
                Stop();
                if (log != null) log(error);
                if (fallback == null) { stage.Child = Text("No se pudo reproducir esta demo.", Muted); return; }
                sceneIndex = -1;
                PreviewPlan replacement = fallback();
                SetLabels(replacement);
                RenderPlan(replacement, replacement.Duration);
            }
        }

        void SetLabels(PreviewPlan selected)
        {
            heading.Text = selected.Title;
            AutomationProperties.SetName(heading, selected.Title);
            note.Text = selected.Note;
            AutomationProperties.SetName(note, selected.Note);
            progress.Maximum = selected.Duration;
        }

        void RenderPlan(PreviewPlan selected, int elapsed)
        {
            int index = 0, time = elapsed;
            while (index + 1 < selected.Scenes.Count && time >= selected.Scenes[index].Duration)
                time -= selected.Scenes[index++].Duration;
            if (index != sceneIndex)
            {
                drawFrame = BuildScene(selected.Scenes[index]);
                sceneIndex = index;
            }
            drawFrame(time);
            progress.Value = Math.Min(progress.Maximum, elapsed);
        }

        Action<int> BuildScene(Scene scene)
        {
            stage.Background = scene.Background;
            switch (scene.Type)
            {
                case "image":
                    var image = new Image { Source = App.LoadPreviewImage(scene.ImagePath()), Stretch = Stretch.Uniform, MaxHeight = 260 };
                    AutomationProperties.SetName(image, "Imagen de la demostración");
                    stage.Child = image;
                    return time => { };
                case "beforeafter": return BuildBeforeAfter(scene);
                case "text":
                    var word = Text("", scene.Ink);
                    word.TextAlignment = TextAlignment.Center;
                    word.FontWeight = FontWeights.Bold;
                    stage.Child = word;
                    int wordIndex = -2;
                    return time =>
                    {
                        int index = scene.Items.FindLastIndex(item => item.At <= time);
                        if (index == wordIndex) return;
                        wordIndex = index;
                        if (index < 0) { word.Text = ""; return; }
                        Item current = scene.Items[index];
                        word.Text = current.Text;
                        AutomationProperties.SetName(word, current.Text);
                        word.Foreground = current.Ink;
                        word.FontSize = current.Size;
                        word.VerticalAlignment = current.Position == "top" ? VerticalAlignment.Top :
                            current.Position == "bottom" ? VerticalAlignment.Bottom : VerticalAlignment.Center;
                    };
                default:
                    var stack = new StackPanel();
                    stage.Child = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 275,
                        Focusable = false };
                    var labels = new List<TextBlock>();
                    foreach (Item item in scene.Items)
                    {
                        string text = item.Kind == "step" ? "✓  " + item.Text : item.Text;
                        Brush color = item.Kind == "step" ? Accent : item.Ink;
                        if (scene.Type == "code")
                            color = text.StartsWith("+", StringComparison.Ordinal) ? Color("#A6E3AF") :
                                text.StartsWith("-", StringComparison.Ordinal) ? Color("#FFAAA9") : item.Ink;
                        TextBlock label = Text(text, color);
                        if (scene.Type == "code") label.FontFamily = App.CodeFont;
                        label.Margin = new Thickness(0, 0, 0, 5);
                        if (item.Kind == "user" || item.Kind == "result")
                        {
                            stack.Children.Add(new Border { Background = item.Background, CornerRadius = new CornerRadius(8),
                                Padding = new Thickness(7), Margin = new Thickness(0, 0, 0, 5), Child = label });
                        }
                        else stack.Children.Add(label);
                        labels.Add(label);
                    }
                    return time =>
                    {
                        for (int i = 0; i < labels.Count; i++)
                        {
                            Item item = scene.Items[i];
                            var label = labels[i];
                            var container = label.Parent as Border;
                            if (container != null) container.Visibility = time >= item.At ? Visibility.Visible : Visibility.Collapsed;
                            else label.Visibility = time >= item.At ? Visibility.Visible : Visibility.Collapsed;
                            if (item.Kind == "user" && time >= item.At)
                            {
                                int next = scene.Items.Where(other => other.At > item.At).Select(other => other.At).DefaultIfEmpty(scene.Duration).Min();
                                int duration = Math.Max(1, Math.Min(850, next - item.At));
                                int count = Math.Min(item.Text.Length, (time - item.At) * item.Text.Length / duration);
                                if (label.Text.Length != count) label.Text = item.Text.Substring(0, count);
                            }
                        }
                    };
            }
        }

        Action<int> BuildBeforeAfter(Scene scene)
        {
            var pair = new Grid();
            pair.ColumnDefinitions.Add(new ColumnDefinition());
            pair.ColumnDefinitions.Add(new ColumnDefinition());
            stage.Child = pair;
            var cards = new List<Tuple<Border, Item>>();
            foreach (string kind in new[] { "before", "after" })
            {
                Item item = scene.Items.FirstOrDefault(candidate => candidate.Kind == kind);
                if (item == null) continue;
                var stack = new StackPanel();
                var heading = Text(kind == "before" ? "Antes" : "Después", Accent);
                heading.FontWeight = FontWeights.SemiBold;
                heading.Margin = new Thickness(0, 0, 0, 7);
                stack.Children.Add(heading);
                stack.Children.Add(Text(item.Text, item.Ink));
                var card = new Border { Background = item.Background, CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(8), Margin = new Thickness(3), Child = stack };
                Grid.SetColumn(card, kind == "before" ? 0 : 1);
                pair.Children.Add(card);
                cards.Add(Tuple.Create(card, item));
            }
            return time =>
            {
                foreach (var entry in cards)
                {
                    entry.Item1.Visibility = time < entry.Item2.At ? Visibility.Hidden : Visibility.Visible;
                    entry.Item1.Opacity = entry.Item2.Kind == "after" && SystemParameters.ClientAreaAnimation
                        ? Math.Max(0, Math.Min(1, (time - entry.Item2.At) / (double)Math.Min(120, scene.Duration - entry.Item2.At))) : 1;
                }
            };
        }

        static TextBlock Text(string value, Brush foreground)
        {
            var label = new TextBlock { Text = value, Foreground = foreground, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetName(label, value);
            return label;
        }
    }
}

