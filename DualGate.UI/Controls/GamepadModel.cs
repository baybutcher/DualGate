using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DualGate.Controls;

/// <summary>
/// Объёмный геймпад: контуры — как у <see cref="GamepadPicture"/>, но с толщиной. Форма собирается один раз,
/// при повороте меняется только картинка. Оси: X вправо, Y вверх из лицевой стороны, Z к игроку.
/// </summary>
internal sealed class GamepadModel
{
    private const float CameraDistance = 11, Zoom = 84, FullWidth = 356, FullHeight = 250, CameraTilt = 0.75f, Top = 0.2f;
    /// <summary>Вокруг этой точки модель поворачивается: середина толщины корпуса.</summary>
    private static readonly Vector3 pivot = new(0, -0.05f, 0);
    private static readonly Vector3 light = Vector3.Normalize(new Vector3(-0.35f, 0.8f, 0.5f));

    private readonly record struct Vertex(Vector3 Point, Vector3 Normal, float Tone);

    /// <summary>
    /// Ребро между точками с этими номерами. Без нормалей — линия на поверхности. С нормалями — край на просвет:
    /// одна грань к нам, другая от нас; обводится цветом самой поверхности, то есть только сглаживается.
    /// </summary>
    private readonly record struct Edge(int A, int B, Vector3 One, Vector3 Other);

    private readonly List<Vertex> vertices = [];
    private readonly List<int> triangles = [];
    private readonly List<Edge> edges = [];

    private Matrix4x4 shown;
    private DepthPainter painter;
    private Vector3[] projected;
    private float[] grays;
    private readonly Image image = new() { Stretch = Stretch.Fill };

    public Grid Root { get; }

    public GamepadModel()
    {
        Root = new Grid { FlowDirection = FlowDirection.LeftToRight, Children = { image } };
        BuildBody();
        foreach (int side in new[] { -1, 1 })
        {
            // Снизу вверх от L2 к лицевой стороне. L1 — низкий выпуклый, скруглён к лицу.
            Shoulder(side, 1.05f, (-0.06f, 0.225f, 0.065f, -0.1f), (-0.045f, 0.232f, 0.085f, -0.1f), (0.02f, 0.235f, 0.095f, -0.1f), (0.075f, 0.222f, 0.09f, -0.1f),
                (0.115f, 0.19f, 0.08f, -0.1f), (0.14f, 0.14f, 0.066f, -0.1f), (0.153f, 0.08f, 0.055f, -0.1f));
            // L2: ступенька у L1, прогиб и язычок, который выходит из-под корпуса и чуть загнут.
            Shoulder(side, 0.95f, (-0.07f, 0.225f, 0.05f, -0.12f), (-0.13f, 0.228f, 0.055f, -0.12f), (-0.15f, 0.226f, 0.082f, -0.12f), (-0.2f, 0.215f, 0.088f, -0.12f),
                (-0.27f, 0.2f, 0.074f, -0.12f), (-0.34f, 0.186f, 0.068f, -0.11f), (-0.4f, 0.17f, 0.078f, -0.07f), (-0.45f, 0.15f, 0.1f, -0.01f),
                (-0.49f, 0.122f, 0.122f, 0.04f), (-0.515f, 0.088f, 0.135f, 0.07f), (-0.53f, 0.045f, 0.14f, 0.085f));
        }

        Flat(1.12f, Rounded(212, 102, 176, 80, 10));
        Raise(1.2f, Rounded(192, 100, 12, 28, 6), (0, 0), (0.3f, 0.018f), (1.5f, 0.026f));
        Raise(1.2f, Rounded(396, 100, 12, 28, 6), (0, 0), (0.3f, 0.018f), (1.5f, 0.026f));
        for (int turn = 0; turn < 4; turn++)
        {
            var spin = Matrix3x2.CreateRotation(turn * MathF.PI / 2, new Vector2(148, 160));
            Vector2[] arrow = Soften([new(134, 114), new(162, 114), new(163, 137), new(148, 152), new(133, 137)], 5);
            Raise(1.2f, [.. arrow.Select(p => Vector2.Transform(p, spin))], (0, 0), (0.4f, 0.035f), (2.5f, 0.05f));
        }
        Raise(1.2f, Circle(300, 238, 13), (0, 0), (0.3f, 0.015f), (1.8f, 0.025f));
        foreach (int x in new[] { 222, 378 })
        {
            Flat(0.8f, Circle(x, 238, 38));
            Raise(1.1f, Circle(x, 238, 25), (7, 0), (8, 0.1f), (1, 0.13f), (0, 0.15f), (1, 0.17f));
            Flat(0.9f, Circle(x, 238, 17), 0.175f);
        }
        foreach (var (x, y) in new[] { (452, 127), (419, 160), (485, 160), (452, 193) }) Raise(1.2f, Circle(x, y, 16), (0, 0), (0.3f, 0.035f), (1.8f, 0.047f));
        // Все треугольники — в одну сторону: по этому узнаём те, что смотрят от нас.
        for (int i = 0; i < triangles.Count; i += 3)
        {
            Vertex a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
            if (Vector3.Dot(Vector3.Cross(b.Point - a.Point, c.Point - a.Point), a.Normal + b.Normal + c.Normal) < 0)
                (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
        }
        projected = new Vector3[vertices.Count];
        grays = new float[vertices.Count];
    }

    public void Show(Matrix4x4 rotation)
    {
        double scale = Root.XamlRoot?.RasterizationScale ?? 1;
        int width = (int)Math.Round(Root.ActualWidth * scale), height = (int)Math.Round(Root.ActualHeight * scale);
        if (width < 10 || height < 10) return;
        var view = rotation * Matrix4x4.CreateRotationX(CameraTilt);
        // Лежащий контроллер чуть шумит: ради долей градуса не перерисовываем.
        if (painter?.Width == width && painter.Height == height && Same(view, shown)) return;
        shown = view;
        if (painter?.Width != width || painter.Height != height) image.Source = (painter = new DepthPainter(width, height)).Bitmap;

        float unit = Math.Min(width / FullWidth, height / FullHeight), zoom = Zoom * unit;
        // Камера и свет в осях модели: точки поворачиваем только ради места на экране.
        var back = Matrix4x4.Transpose(view);
        var camera = Vector3.TransformNormal(new Vector3(0, 0, CameraDistance), back) + pivot;
        var lamp = Vector3.TransformNormal(light, back);

        painter.Clear();
        for (int i = 0; i < vertices.Count; i++)
        {
            var (point, normal, tone) = vertices[i];
            projected[i] = Project(point);
            // Мягкий свет: теневая сторона тоже не плоская и не сливается с фоном.
            float lit = Vector3.Dot(normal, lamp) * 0.5f + 0.5f;
            grays[i] = (24 + 44 * lit * lit) * tone;
        }
        for (int i = 0; i < triangles.Count; i += 3)
        {
            int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            // Грань повёрнута от нас.
            if ((projected[b].X - projected[a].X) * (projected[c].Y - projected[a].Y) >= (projected[b].Y - projected[a].Y) * (projected[c].X - projected[a].X)) continue;
            painter.Fill(projected[a], projected[b], projected[c], grays[a], grays[b], grays[c]);
        }
        // Линия — чуть темнее самой поверхности.
        const float line = 0.7f, bias = 0.015f / (CameraDistance * CameraDistance);
        foreach (var (a, b, one, other) in edges)
        {
            bool drawn = one == default;
            Vector3 toCamera = camera - vertices[a].Point;
            bool oneSeen = Vector3.Dot(one, toCamera) > 0, otherSeen = Vector3.Dot(other, toCamera) > 0;
            // Острый угол между видимыми гранями тоже сглаживаем.
            if (!drawn && oneSeen == otherSeen && (!oneSeen || Vector3.Dot(one, other) > 0.7f)) continue;
            painter.Line(projected[a], projected[b], drawn ? 1.2f * unit : 1, bias, drawn ? line * grays[a] : grays[a], drawn ? line * grays[b] : grays[b]);
        }
        painter.Present();

        Vector3 Project(Vector3 point)
        {
            var p = Vector3.Transform(point - pivot, view);
            float near = 1 / (CameraDistance - p.Z), size = zoom * CameraDistance * near;
            return new Vector3(width / 2f + p.X * size, height / 2f - p.Y * size, near);
        }
    }

    private static bool Same(Matrix4x4 a, Matrix4x4 b)
    {
        const float small = 0.0008f;
        var d = a - b;
        return MathF.Abs(d.M11) < small && MathF.Abs(d.M12) < small && MathF.Abs(d.M13) < small && MathF.Abs(d.M21) < small && MathF.Abs(d.M22) < small
            && MathF.Abs(d.M23) < small && MathF.Abs(d.M31) < small && MathF.Abs(d.M32) < small && MathF.Abs(d.M33) < small;
    }

    // ---- Форма ----

    /// <summary>Точка рисунка в пространстве. Рукоятки ниже кругов стиков опускаются и становятся тоньше.</summary>
    private static Vector3 At(Vector2 p, float height)
    {
        float down = Math.Max(0, p.Y - 278) / 100;
        height = Top - (Top - height) * (height < Top ? 1 - 0.25f * down : 1);
        return new Vector3((p.X - 300) / 145, height - down * down * 0.5f, (p.Y - 222) / 145);
    }

    private void BuildBody()
    {
        // Высоты сверху вниз и насколько контур на каждой сжат внутрь: кромки скруглены.
        (float Height, float Inset)[] levels = [(Top, 9), (0.188f, 5), (0.16f, 1.8f), (0.11f, 0.3f), (0.05f, 0), (-0.03f, 0.5f), (-0.1f, 2.5f), (-0.17f, 7), (-0.22f, 12), (-0.26f, 17), (-0.28f, 22)];
        var contour = Contour();
        var rings = levels.Select(l => Shrink(contour, l.Inset).Select(p => At(p, l.Height)).ToArray()).ToArray();
        Loft(rings, 1);
        Sheet(Shrink(contour, levels[0].Inset), levels[0].Height, Vector3.UnitY);
        Sheet(Shrink(contour, levels[^1].Inset), levels[^1].Height, -Vector3.UnitY);
    }

    /// <summary>Крышка или дно: полосами поперёк, чтобы повторять изгиб рукояток.</summary>
    private void Sheet(Vector2[] contour, float height, Vector3 normal)
    {
        const float step = 8, inside = 0.01f;
        float first = contour.Min(p => p.Y), last = contour.Max(p => p.Y);
        float[] lines = [.. contour.Select(p => p.Y).Concat(Enumerable.Range(0, (int)((last - first) / step)).Select(i => first + i * step)).Order()];
        for (int i = 0; i + 1 < lines.Length; i++)
        {
            float upper = lines[i], lower = lines[i + 1];
            if (lower - upper < inside * 3) continue;
            var high = Cuts(contour, upper + inside);
            var low = Cuts(contour, lower - inside);
            for (int k = 0; k + 1 < Math.Min(high.Count, low.Count); k += 2)
            {
                int start = vertices.Count;
                foreach (var p in new Vector2[] { new(high[k], upper), new(high[k + 1], upper), new(low[k + 1], lower), new(low[k], lower) })
                    vertices.Add(new Vertex(At(p, height), normal, 1));
                triangles.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
            }
        }
    }

    private static List<float> Cuts(Vector2[] contour, float y)
    {
        var result = new List<float>();
        var a = contour[^1];
        foreach (var b in contour)
        {
            if (a.Y <= y != b.Y <= y) result.Add(a.X + (y - a.Y) / (b.Y - a.Y) * (b.X - a.X));
            a = b;
        }
        result.Sort();
        return result;
    }

    /// <summary>L1 или L2: сечения снизу вверх. Высота, половина ширины и насколько верх и низ сечения выступают из корпуса назад.</summary>
    private void Shoulder(int side, float tone, params (float Height, float Half, float Out, float In)[] levels)
    {
        Vector3 inner = At(new Vector2(300 + side * 119, 85), 0), outer = At(new Vector2(300 + side * 185, 104), 0), middle = (inner + outer) / 2;
        var along = Vector3.Normalize(outer - inner);
        var outward = new Vector3(side * MathF.Abs(along.Z), 0, -MathF.Abs(along.X));
        Loft([.. levels.Select(l =>
        {
            // Высоты сняты с фото, корпус модели тоньше настоящего: низ поджимаем вместе с ним.
            // Верх чуть выпуклый, кромки скруглены.
            float deep = l.Out - l.In;
            (float Across, float Down)[] half = [(1, 1), (1, 0.45f), (0.97f, 0.2f), (0.9f, 0.08f), (0.75f, 0.02f), (0.4f, 0)];
            return half.Select(p => (p.Across, p.Down)).Concat(Enumerable.Reverse(half).Select(p => (-p.Across, p.Down)))
                .Select(p => middle + along * (p.Item1 * l.Half) + outward * (l.Out - p.Item2 * Math.Min(deep, 0.12f) - (p.Item2 == 1 ? Math.Max(0, deep - 0.12f) : 0)) + Vector3.UnitY * (l.Height < 0 ? l.Height * 0.76f : l.Height))
                .ToArray();
        })], tone, outward + Vector3.UnitY * MathF.Sign(levels[^1].Height));
    }

    /// <summary>Выступающая деталь: контур поднимается над лицевой стороной.</summary>
    /// <param name="levels">Снизу вверх: насколько контур сжат внутрь и высота.</param>
    private void Raise(float tone, Vector2[] contour, params (float Inset, float Height)[] levels)
    {
        int start = vertices.Count;
        Loft([.. levels.Select(l => Shrink(contour, l.Inset).Select(p => At(p, Top + l.Height)).ToArray())], tone);
        Outline(start, contour.Length);
    }

    /// <summary>Выпуклая плоская фигура на лицевой стороне.</summary>
    private void Flat(float tone, Vector2[] contour, float height = 0.004f)
    {
        Vector3[] points = [.. contour.Select(p => At(p, Top + height))];
        int start = vertices.Count;
        foreach (var p in points) vertices.Add(new Vertex(p, Vector3.UnitY, tone));
        for (int i = 2; i < points.Length; i++) triangles.AddRange([start, start + i - 1, start + i]);
        Outline(start, points.Length);
    }

    private void Outline(int start, int count)
    {
        for (int i = 0; i < count; i++) edges.Add(new Edge(start + i, start + (i + 1) % count, default, default));
    }

    /// <summary>Поверхность по кольцам с равным числом точек. Нормали усредняются — грани не видны.</summary>
    /// <param name="tip">Куда смотрит скруглённый конец. Без него торец плоский.</param>
    private void Loft(Vector3[][] rings, float tone, Vector3 tip = default)
    {
        int count = rings[0].Length, bands = rings.Length - 1;
        var normals = new Vector3[bands, count];
        float outside = 0;
        for (int r = 0; r < bands; r++)
        {
            var center = rings[r].Aggregate((a, b) => a + b) / count;
            for (int i = 0; i < count; i++)
            {
                int n = (i + 1) % count;
                normals[r, i] = Vector3.Cross(rings[r + 1][n] - rings[r][i], rings[r + 1][i] - rings[r][n]);
                outside += Vector3.Dot(normals[r, i], rings[r][i] - center);
            }
        }
        for (int r = 0; r < bands; r++)
            for (int i = 0; i < count; i++) normals[r, i] = Unit(normals[r, i] * MathF.Sign(outside));

        // У корпуса торцы — крышка и дно, они изогнуты и строятся отдельно, но свет должен перейти на них плавно.
        bool body = count > 40;
        Vector3 Middle(int ring) => rings[ring].Aggregate((a, b) => a + b) / count;
        Vector3 first = Unit(Middle(0) - Middle(1)), last = Unit(tip != default ? tip : Middle(bands) - Middle(bands - 1));
        int start = vertices.Count;
        for (int r = 0; r <= bands; r++)
        {
            for (int i = 0; i < count; i++)
            {
                int before = (i + count - 1) % count;
                Vector3 sum = default;
                if (r < bands) sum += normals[r, i] + normals[r, before];
                if (r > 0) sum += normals[r - 1, i] + normals[r - 1, before];
                if (r == 0) sum += first * (body ? 20 : 1);
                if (r == bands) sum += last * (body ? 20 : 1);
                vertices.Add(new Vertex(rings[r][i], Unit(sum), tone));
            }
        }
        for (int r = 0; r < bands; r++)
        {
            for (int i = 0; i < count; i++)
            {
                int n = (i + 1) % count, a = start + r * count + i, b = start + r * count + n;
                triangles.AddRange([a, b, b + count, a, b + count, a + count]);
                edges.Add(new Edge(a, a + count, normals[r, i], normals[r, (i + count - 1) % count]));
                if (r > 0) edges.Add(new Edge(a, b, normals[r, i], normals[r - 1, i]));
            }
        }
        Close(0, first, 0);
        Close(bands, last, bands - 1);

        // Торец: крайнее кольцо закрыто, его грань смотрит прочь от соседнего кольца.
        void Close(int ring, Vector3 normal, int band)
        {
            for (int i = 0; i < count; i++) edges.Add(new Edge(start + ring * count + i, start + ring * count + (i + 1) % count, normals[band, i], normal));
            if (body) return;
            int at = vertices.Count;
            vertices.Add(new Vertex(Middle(ring), normal, tone));
            for (int i = 0; i < count; i++) vertices.Add(new Vertex(rings[ring][i], tip != default ? vertices[start + ring * count + i].Normal : normal, tone));
            for (int i = 0; i < count; i++) triangles.AddRange([at, at + 1 + i, at + 1 + (i + 1) % count]);
        }
    }

    private static Vector3 Unit(Vector3 v) => v.LengthSquared() < 1e-12f ? Vector3.UnitY : Vector3.Normalize(v);

    /// <summary>Контур корпуса по часовой стрелке — те же кривые, что на плоском рисунке.</summary>
    private static Vector2[] Contour()
    {
        Vector2[] half =
        [
            new(384, 88), new(400, 85), new(428, 84), new(450, 92), new(490, 102), new(512, 130), new(524, 175), new(540, 235), new(556, 300), new(552, 338),
            new(548, 372), new(518, 382), new(499, 362), new(478, 340), new(462, 308), new(440, 293), new(425, 284), new(405, 283), new(390, 283),
        ];
        int[] steps = [4, 6, 6, 10, 8, 3];
        var right = new List<Vector2>();
        for (int s = 0; s < steps.Length; s++)
        {
            for (int i = 0; i < steps[s]; i++)
            {
                float t = (float)i / steps[s], u = 1 - t;
                right.Add(u * u * u * half[s * 3] + 3 * u * u * t * half[s * 3 + 1] + 3 * u * t * t * half[s * 3 + 2] + t * t * t * half[s * 3 + 3]);
            }
        }
        right.Add(half[^1]);
        return [.. right, .. Enumerable.Reverse(right).Select(p => new Vector2(600 - p.X, p.Y))];
    }

    private static Vector2[] Shrink(Vector2[] contour, float by)
    {
        int count = contour.Length;
        return [.. contour.Select((p, i) =>
        {
            var along = Vector2.Normalize(contour[(i + 1) % count] - contour[(i + count - 1) % count]);
            return p + new Vector2(-along.Y, along.X) * by;
        })];
    }

    /// <summary>Скругляет углы.</summary>
    private static Vector2[] Soften(Vector2[] corners, float radius)
    {
        int count = corners.Length;
        return [.. corners.SelectMany((corner, i) =>
        {
            var from = corner + Vector2.Normalize(corners[(i + count - 1) % count] - corner) * radius;
            var to = corner + Vector2.Normalize(corners[(i + 1) % count] - corner) * radius;
            return new[] { 0, 0.33f, 0.67f, 1 }.Select(t => Vector2.Lerp(Vector2.Lerp(from, corner, t), Vector2.Lerp(corner, to, t), t));
        })];
    }

    private static Vector2[] Circle(float x, float y, float radius) =>
        [.. Enumerable.Range(0, 28).Select(i => new Vector2(x + radius * MathF.Cos(i * MathF.Tau / 28), y + radius * MathF.Sin(i * MathF.Tau / 28)))];

    private static Vector2[] Rounded(float x, float y, float width, float height, float radius)
    {
        var points = new List<Vector2>();
        (float X, float Y)[] corners = [(x + width - radius, y + height - radius), (x + radius, y + height - radius), (x + radius, y + radius), (x + width - radius, y + radius)];
        for (int c = 0; c < 4; c++)
        {
            for (int i = 0; i <= 4; i++)
            {
                float angle = (c + i / 4f) * MathF.PI / 2;
                points.Add(new Vector2(corners[c].X + radius * MathF.Cos(angle), corners[c].Y + radius * MathF.Sin(angle)));
            }
        }
        return [.. points];
    }
}
