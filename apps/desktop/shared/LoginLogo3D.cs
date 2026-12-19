using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace Maqtoop.Desktop;

// Extrude the outlines of the original Maqtoop wordmark. The mesh exists only
// during the first render. There is no animation loop or GPU-specific API.
internal static class LoginLogo3D
{
    static readonly Lazy<BitmapSource> Frame = new(() => Render(false));
    static readonly Lazy<BitmapSource> Relief = new(() => Render(true));
    public static BitmapSource RaisedMark => Relief.Value;
    public static BitmapSource Source => Frame.Value;

    static BitmapSource Render(bool wallMark)
    {
        var uri = new Uri($"pack://application:,,,/{typeof(LoginLogo3D).Assembly.GetName().Name};component/Assets/LogoContours.json");
        using var stream = Application.GetResourceStream(uri).Stream;
        var outlines = JsonSerializer.Deserialize<Dictionary<string, int[][][]>>(stream)!;
        var scene = new Model3DGroup();
        if (wallMark)
        {
            scene.Children.Add(new AmbientLight(Color.FromRgb(23, 23, 29)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(222, 226, 238), new Vector3D(.48, -.86, -.46)));
        }
        else
        {
            scene.Children.Add(new AmbientLight(Color.FromRgb(113, 109, 118)));
            scene.Children.Add(new DirectionalLight(Colors.White, new Vector3D(.30, -.72, -1)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(107, 104, 119), new Vector3D(-.9, -.4, -.35)));
        }
        // Material groups trace 2-Logo.png, including the red M, graphite dots and registered mark.
        foreach (var (name, contours) in outlines)
        {
            bool red = name != "graphite";
            bool small = name == "registered";
            var loops = contours.Select(c => c.Select(p => new Point(p[0], -p[1])).ToArray()).ToArray();
            var face = new MeshGeometry3D();
            var sides = new MeshGeometry3D();
            var bevel = new MeshGeometry3D();
            // Project the lettering above the wall at z=0, with a rounded shoulder and vertical sides.
            double depth = wallMark ? (small ? 6 : 52) : 0;
            double lip = small ? .45 : wallMark ? 16 : 4.5;
            Cap(loops, face, depth);
            foreach (var loop in loops)
            {
                // Outer contours and counters have opposite winding.
                Vector Normal(int i)
                {
                    var d = loop[(i + 1) % loop.Length] - loop[i];
                    d.Normalize();
                    return new Vector(d.Y, -d.X);
                }
                var rim = new Point[loop.Length];
                for (int i = 0; i < loop.Length; i++)
                {
                    var n = Normal(i) + Normal((i + loop.Length - 1) % loop.Length);
                    rim[i] = loop[i] + n * (lip / Math.Max(.8, n * Normal(i)));
                }
                for (int i = 0; i < loop.Length; i++)
                {
                    int j = (i + 1) % loop.Length;
                    if (wallMark)
                    {
                        var shoulder = depth * .55;
                        Quad(bevel, loop[j], loop[i], rim[i], rim[j], depth, shoulder);
                        Quad(sides, rim[j], rim[i], rim[i], rim[j], shoulder, 0);
                        continue;
                    }
                    Quad(bevel, loop[j], loop[i], rim[i], rim[j], 0, -5);
                    Quad(sides, rim[j], rim[i], rim[i], rim[j], -5, small ? -10 : -71);
                }
            }
            var color = red ? Color.FromRgb(247, 25, 17) : Color.FromRgb(105, 104, 104);
            void Add(MeshGeometry3D mesh, Color pigment, byte highlight)
            {
                var material = new MaterialGroup();
                material.Children.Add(new DiffuseMaterial(new SolidColorBrush(pigment)));
                material.Children.Add(new SpecularMaterial(new SolidColorBrush(
                    Color.FromRgb(highlight, highlight, highlight)), 11));
                scene.Children.Add(new GeometryModel3D(mesh, material) { BackMaterial = material });
            }
            if (wallMark)
            {
                Add(face, Color.FromRgb(93, 95, 108), 14);
                Add(bevel, Color.FromRgb(159, 162, 176), 76);
                Add(sides, Color.FromRgb(34, 35, 43), 4);
                continue;
            }
            Add(face, color, red ? (byte)10 : (byte)55);
            Add(bevel, red ? color : Color.FromRgb(182, 181, 181), 240);
            Add(sides, red ? Color.FromRgb(147, 10, 6) : Color.FromRgb(51, 50, 52), 70);
        }
        scene.Freeze();
        int width = wallMark ? 384 : 960, height = wallMark ? 184 : 464;
        var view = new Viewport3D
        {
            Width = width, Height = height,
            Camera = wallMark
                ? new OrthographicCamera(new Point3D(1174, -856, 2000), new Vector3D(-.11, .20, -1), new Vector3D(0, 1, 0), 1632)
                : new OrthographicCamera(new Point3D(734, -858, 2000),
                new Vector3D(.11, .20, -1), new Vector3D(0, 1, 0), 1620)
        };
        view.Children.Add(new ModelVisual3D { Content = scene });
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
        var result = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        result.Render(view);
        result.Freeze();
        return result;
    }

    // Split at vertex heights. Even/odd pairs keep the holes in each glyph open.
    static void Cap(Point[][] loops, MeshGeometry3D mesh, double z)
    {
        var heights = loops.SelectMany(loop => loop).Select(p => p.Y).Distinct().Order().ToArray();
        for (int k = 1; k < heights.Length; k++)
        {
            var bottom = heights[k - 1];
            var top = heights[k];
            var edges = new List<(double low, double high)>();
            foreach (var loop in loops)
            for (int i = 0; i < loop.Length; i++)
            {
                var a = loop[i];
                var b = loop[(i + 1) % loop.Length];
                if (Math.Min(a.Y,b.Y) > bottom || Math.Max(a.Y,b.Y) < top) continue;
                double X(double y) => a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
                edges.Add((X(bottom), X(top)));
            }
            edges.Sort((a,b) => (a.low + a.high).CompareTo(b.low + b.high));
            for (int i = 0; i < edges.Count; i += 2)
            {
                var l = edges[i];
                var r = edges[i + 1];
                Quad(mesh, new(l.low,bottom), new(r.low,bottom), new(r.high,top), new(l.high,top), z, z);
            }
        }
    }

    static void Quad(MeshGeometry3D mesh, Point a, Point b, Point c, Point d, double z, double back)
    {
        var index = mesh.Positions.Count;
        mesh.Positions.Add(new(a.X, a.Y, z));
        mesh.Positions.Add(new(b.X, b.Y, z));
        mesh.Positions.Add(new(c.X, c.Y, back));
        mesh.Positions.Add(new(d.X, d.Y, back));
        foreach (int offset in (ReadOnlySpan<int>)[0, 1, 2, 0, 2, 3]) mesh.TriangleIndices.Add(index + offset);
    }
}