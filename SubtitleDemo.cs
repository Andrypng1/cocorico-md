using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Cocorico
{
    sealed class SubtitleDemo : StackPanel
    {
        public const string SkillName = "subtitulos-uno-a-uno";
        static readonly int[] Starts = { 180, 690, 1250 };
        static readonly string[] Words = { "Hoy", "empieza", "todo" };
        internal const int DurationMs = 2250;
        const int ZoomMs = 100;
        readonly Stopwatch clock = new Stopwatch();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        readonly TextBlock word;
        readonly ScaleTransform scale = new ScaleTransform(1, 1);
        readonly ProgressBar progress;

        public SubtitleDemo()
        {
            Margin = new Thickness(0, 0, 0, 10);
            var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            var replay = new Button { Content = "Repetir", MinWidth = 75, ToolTip = "Repetir demostración de subtítulos" };
            replay.Click += (sender, args) => Play();
            DockPanel.SetDock(replay, Dock.Right);
            toolbar.Children.Add(replay);
            toolbar.Children.Add(new TextBlock { Text = "Ejemplo simulado · palabra por palabra", FontSize = 14,
                FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            Children.Add(toolbar);

            var scene = new Canvas { Width = 180, Height = 320 };
            var stage = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true,
                BorderBrush = new SolidColorBrush(Color.FromRgb(76, 57, 93)), BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.FromRgb(24, 19, 34)),
                Child = new Viewbox { Child = scene, Height = 244, StretchDirection = StretchDirection.DownOnly } };
            scene.Background = new LinearGradientBrush(Color.FromRgb(65, 50, 45), Color.FromRgb(37, 29, 39), 65);
            AutomationProperties.SetName(stage, "Demostración vertical de subtítulos: Hoy empieza todo");
            Children.Add(stage);

            word = new TextBlock { Width = 160, Height = 32, TextAlignment = TextAlignment.Center,
                FontFamily = new FontFamily("Arial"), FontWeight = FontWeights.Bold, FontSize = 23,
                Foreground = Brushes.White, RenderTransform = scale, RenderTransformOrigin = new Point(.5, .5),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Opacity = .55 }
            };
            Canvas.SetLeft(word, 10);
            Canvas.SetTop(word, 35);
            scene.Children.Add(word);
            progress = new ProgressBar { Maximum = DurationMs, Height = 3, Margin = new Thickness(0, 5, 0, 4),
                Foreground = new SolidColorBrush(Color.FromRgb(199, 150, 255)),
                Background = new SolidColorBrush(Color.FromRgb(61, 45, 78)) };
            AutomationProperties.SetName(progress, "Progreso de la demostración");
            Children.Add(progress);
            Children.Add(new TextBlock { Text = "Ejemplo visual sin audio", FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(197, 184, 210)) });

            timer.Tick += (sender, args) =>
            {
                long elapsed = clock.ElapsedMilliseconds;
                RenderAt(elapsed);
                if (elapsed >= DurationMs) Stop();
            };
        }

        internal static int WordIndex(long elapsed)
        {
            int current = -1;
            while (current + 1 < Starts.Length && elapsed >= Starts[current + 1]) current++;
            return current;
        }

        internal static double EntryScale(long elapsed)
        {
            int index = WordIndex(elapsed);
            if (index < 0) return 1;
            double amount = Math.Min(1, (elapsed - Starts[index]) / (double)ZoomMs);
            return 1 - .04 * Math.Pow(1 - amount, 3);
        }

        void RenderAt(long elapsed)
        {
            int index = WordIndex(elapsed);
            word.Text = index < 0 ? "" : Words[index];
            scale.ScaleX = scale.ScaleY = SystemParameters.ClientAreaAnimation ? EntryScale(elapsed) : 1;
            progress.Value = Math.Min(DurationMs, elapsed);
        }

        public void Play()
        {
            clock.Restart();
            RenderAt(0);
            timer.Start();
        }

        public void Stop()
        {
            timer.Stop();
            clock.Stop();
        }
    }
}
