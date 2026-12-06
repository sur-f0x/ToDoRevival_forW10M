using System;
using System.Globalization;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private readonly string[] colorStarts = { "#7B62E7", "#EDB897", "#7751EC", "#A4DC59", "#4CCBE0" };
        private readonly string[] colorEnds = { "#179EFB", "#E95A63", "#964EB0", "#539F3D", "#5590ED" };

        private void Paper_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            DrawPaper();
        }

        private void DrawPaper()
        {
            RuledPaper.Children.Clear();
            for (double y = 52; y < RuledPaper.ActualHeight; y += 52)
            {
                var line = new Rectangle { Width = RuledPaper.ActualWidth, Height = 1, Fill = LineBrush };
                Canvas.SetTop(line, y);
                RuledPaper.Children.Add(line);
            }
        }

        private void DrawArtwork(Canvas canvas, int color, int picture)
        {
            canvas.Children.Clear();
            color = Math.Max(0, Math.Min(4, color));
            var gradient = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
            gradient.GradientStops.Add(new GradientStop { Color = ((SolidColorBrush)Brush(colorStarts[color])).Color, Offset = 0 });
            gradient.GradientStops.Add(new GradientStop { Color = ((SolidColorBrush)Brush(colorEnds[color])).Color, Offset = 1 });
            canvas.Background = gradient;
            if (picture == 0) return;
            if (picture == 1)
            {
                Polygon(canvas, "0,71 36,80 68,70 112,85 146,76 178,52 194,66 201,61 230,87 270,81 315,68 360,76 360,158 0,158", "#4760E8", 0.14);
                Polygon(canvas, "0,87 54,77 89,91 126,98 149,74 154,77 178,52 196,67 201,61 241,93 287,77 316,83 360,68 360,158 0,158", "#306EEA", 0.25);
                Polygon(canvas, "0,91 37,90 69,87 100,95 144,96 187,104 225,92 250,87 280,92 310,88 360,94 360,158 0,158", "#236FEB", 0.25);
                Tree(canvas, 103, 100, 0.6); Tree(canvas, 244, 77, 0.9); Tree(canvas, 262, 89, 0.6);
                Polygon(canvas, "0,119 38,117 74,118 104,119 137,124 171,128 215,126 250,121 288,124 325,125 349,123 360,119 360,158 0,158", "#236BEB", 0.22);
                return;
            }
            if (picture == 2)
            {
                Polygon(canvas, "153,158 163,98 148,95 148,90 178,84 183,57 187,57 191,84 221,90 221,95 205,98 215,158 198,158 186,106 174,158", "#365FD8", 0.32);
                Polygon(canvas, "184,57 184,40 186,40 186,57", "#365FD8", 0.32);
            }
            else if (picture == 3)
            {
                var body = new Rectangle { Width = 120, Height = 75, RadiusX = 22, RadiusY = 22, Fill = Brush("#2864DE"), Opacity = 0.32 };
                Canvas.SetLeft(body, 170); Canvas.SetTop(body, 76); canvas.Children.Add(body);
                Polygon(canvas, "180,84 280,84 276,113 183,113", "#96BDF9", 0.35);
                foreach (var x in new[] { 180, 264 })
                {
                    var wheel = new Ellipse { Width = 15, Height = 22, Fill = Brush("#305ACE"), Opacity = 0.4 };
                    Canvas.SetLeft(wheel, x); Canvas.SetTop(wheel, 140); canvas.Children.Add(wheel);
                }
            }
            else if (picture == 4)
                Polygon(canvas, "143,102 183,106 205,88 216,87 211,99 193,114 205,142 198,146 180,123 161,135 160,145 155,148 152,133 141,129 142,124 153,126 167,113 141,107", "#2B62DA", 0.38);
            else
            {
                Polygon(canvas, "153,158 153,111 140,111 193,76 248,110 235,110 235,158", "#3264DC", 0.3);
                Polygon(canvas, "187,158 187,128 203,128 203,158", "#A9B6F6", 0.35);
                Tree(canvas, 280, 67, 1); Tree(canvas, 128, 115, 0.5);
            }
        }

        private void Tree(Canvas canvas, double x, double y, double scale)
        {
            var tree = new Canvas { RenderTransform = new ScaleTransform { ScaleX = scale, ScaleY = scale } };
            Polygon(tree, "12,0 5,23 8,23 3,36 9,37 9,43 13,43 13,38 22,37 17,23 19,23", "#246BDE", 0.24);
            Canvas.SetLeft(tree, x); Canvas.SetTop(tree, y); canvas.Children.Add(tree);
        }

        private static void Polygon(Canvas canvas, string coordinates, string color, double opacity)
        {
            var polygon = new Polygon { Fill = Brush(color), Opacity = opacity };
            foreach (var pair in coordinates.Split(' '))
            {
                var xy = pair.Split(',');
                polygon.Points.Add(new Windows.Foundation.Point(double.Parse(xy[0], CultureInfo.InvariantCulture), double.Parse(xy[1], CultureInfo.InvariantCulture)));
            }
            canvas.Children.Add(polygon);
        }
    }
}
