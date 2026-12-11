using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Cocorico
{
    sealed partial class App
    {
        sealed class LabCue
        {
            public double Start, End;
            public string Text;
        }

        sealed class LabCues
        {
            public readonly List<LabCue> Items = new List<LabCue>();
            public string Position = "center", Color = "#FFFFFF";
            public double Size = 0.12, Scale = 1;
        }

        static bool LabNumber(string text, double min, double max, out double value)
        {
            return Double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
                && value >= min && value <= max;
        }

        static LabCues ReadLabCues(ref string reply)
        {
            var cues = new LabCues();
            var block = Regex.Match(reply, @"(?m)^COCORICO_CUES[ \t]*\r?\n([\s\S]*?)^END_CUES[ \t]*\r?$");
            if (!block.Success) return cues;
            reply = reply.Remove(block.Index, block.Length).Trim();
            foreach (string line in block.Groups[1].Value.Split('\n'))
            {
                string[] parts = line.Trim().Split('|');
                double first, second;
                if (parts.Length == 5 && parts[0] == "style" &&
                    (parts[1] == "top" || parts[1] == "center" || parts[1] == "bottom") &&
                    Regex.IsMatch(parts[2], @"^#[a-fA-F0-9]{6}$") &&
                    LabNumber(parts[3], .04, .20, out first) && LabNumber(parts[4], .90, 1, out second))
                {
                    cues.Position = parts[1];
                    cues.Color = parts[2];
                    cues.Size = first;
                    cues.Scale = second;
                }
                if (parts.Length != 3 || cues.Items.Count == 250 || !LabNumber(parts[0], 0, 600, out first) ||
                    !LabNumber(parts[1], 0, 600, out second) || second <= first || parts[2].Length > 150 ||
                    String.IsNullOrWhiteSpace(parts[2])) continue;
                cues.Items.Add(new LabCue { Start = first, End = second, Text = parts[2].Trim() });
            }
            return cues;
        }

        sealed class LabPlayer
        {
            public MediaElement Media;
            public TextBlock Caption;
            public ScaleTransform Scale;
            public LabCues Cues;
        }

        readonly List<LabPlayer> labPlayers = new List<LabPlayer>();
        DispatcherTimer labTimer;

        FrameworkElement CreateLabVideo(string file, LabCues cues)
        {
            var frame = new Grid { Height = 200, Background = Brushes.Black, ClipToBounds = true };
            var player = new LabPlayer { Cues = cues, Scale = new ScaleTransform(1, 1),
                Media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual,
                    Stretch = Stretch.Uniform, IsMuted = labPlayers.Count > 0 },
                Caption = new TextBlock { Foreground = Paint(cues.Color), FontWeight = FontWeights.Bold,
                    TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8),
                    VerticalAlignment = cues.Position == "top" ? VerticalAlignment.Top
                        : cues.Position == "bottom" ? VerticalAlignment.Bottom : VerticalAlignment.Center,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Opacity = .95 } } };
            player.Caption.RenderTransform = player.Scale;
            player.Caption.RenderTransformOrigin = new Point(.5, .5);
            var error = Label("No se pudo reproducir este clip.");
            error.Margin = new Thickness(8);
            error.Visibility = Visibility.Collapsed;
            player.Media.MediaFailed += (s, e) => error.Visibility = Visibility.Visible;
            Action sizeCaption = () =>
            {
                double videoHeight = frame.ActualHeight;
                if (player.Media.NaturalVideoWidth > 0)
                    videoHeight = Math.Min(videoHeight, frame.ActualWidth * player.Media.NaturalVideoHeight / player.Media.NaturalVideoWidth);
                player.Caption.FontSize = Math.Max(10, videoHeight * cues.Size);
                player.Caption.Margin = new Thickness(8, (frame.ActualHeight - videoHeight) / 2 + 8, 8,
                    (frame.ActualHeight - videoHeight) / 2 + 8);
            };
            frame.SizeChanged += (s, e) => sizeCaption();
            player.Media.MediaOpened += (s, e) => sizeCaption();
            player.Media.Source = new Uri(file, UriKind.Absolute);
            frame.Children.Add(player.Media);
            frame.Children.Add(player.Caption);
            frame.Children.Add(error);
            labPlayers.Add(player);
            return frame;
        }

        void AddLabPlayback(StackPanel layout)
        {
            if (labPlayers.Count == 0) return;
            var controls = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            layout.Children.Insert(1, controls);
            var play = AssistantButton(controls, "Reproducir clip");
            var pause = AssistantButton(controls, "Pausar");
            labTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            int remaining = 0;
            foreach (var player in labPlayers)
            {
                player.Media.MediaEnded += (s, e) =>
                {
                    player.Caption.Text = "";
                    if (--remaining == 0 && labTimer != null) labTimer.Stop();
                };
                player.Media.MediaFailed += (s, e) =>
                {
                    if (--remaining == 0 && labTimer != null) labTimer.Stop();
                };
            }
            labTimer.Tick += (s, e) =>
            {
                foreach (var player in labPlayers)
                {
                    double time = player.Media.Position.TotalSeconds;
                    var cue = player.Cues.Items.FirstOrDefault(item => time >= item.Start && time < item.End);
                    player.Caption.Text = cue == null ? "" : cue.Text;
                    double scale = cue == null || !SystemParameters.ClientAreaAnimation ? 1
                        : player.Cues.Scale + (1 - player.Cues.Scale) * Math.Min(1, (time - cue.Start) / .12);
                    player.Scale.ScaleX = player.Scale.ScaleY = scale;
                }
            };
            play.Click += (s, e) => Run(() =>
            {
                remaining = labPlayers.Count;
                foreach (var player in labPlayers) { player.Media.Position = TimeSpan.Zero; player.Media.Play(); }
                labTimer.Start();
            });
            pause.Click += (s, e) => Run(() =>
            {
                foreach (var player in labPlayers) player.Media.Pause();
                labTimer.Stop();
            });
        }

        void StopLabPlayback()
        {
            if (labTimer != null) { labTimer.Stop(); labTimer = null; }
            foreach (var player in labPlayers) player.Media.Close();
            labPlayers.Clear();
        }
    }
}

