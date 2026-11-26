using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v87. КАРТИНКИ ДЛЯ ОБЛАЧКОВ.
    /// Сначала ищется картинка художника:
    ///   Assets/Resources/RecipeIcons/Продукты/&lt;Название продукта&gt;.png   (например «Сахар.png», «Яичный белок.png»)
    ///   Assets/Resources/RecipeIcons/Действия/&lt;Действие&gt;.png           (например «Взбить.png», «Нагреть.png»)
    /// Нет картинки — рисуется ВРЕМЕННАЯ: продукт — цветная капля его цвета (плюс подпись в облачке),
    /// действие — простой значок (венчик, огонь, снежинка, лапа, отбойник…).
    /// Значки «+», «−», «✖» — всегда процедурные.
    /// </summary>
    public static class BubbleIconArt
    {
        public const string ProductsFolder = "RecipeIcons/Продукты/";
        public const string ActionsFolder = "RecipeIcons/Действия/";

        /// <summary>Все действия, для которых нужны картинки (имя файла = ключ).</summary>
        public static readonly string[] Actions =
        {
            "Взбить", "Перемешать", "Измельчить", "Топтать", "Нагреть", "Обжарить", "Растопить", "Жарить",
            "Заморозить", "Подождать", "Отбить", "Снять с огня", "Мешать на огне", "Помыть"
        };

        private const int S = 128;
        private static readonly Dictionary<string, Texture2D> _cache = new Dictionary<string, Texture2D>();
        private static readonly Dictionary<string, bool> _isArt = new Dictionary<string, bool>();

        /// <summary>Картинка продукта. isArt — нарисована художником (тогда подпись не нужна).</summary>
        public static Texture2D Product(ProductDef p, out bool isArt)
        {
            isArt = false;
            if (p == null) return Badge('?');
            string key = "p:" + p.Title;
            if (_cache.TryGetValue(key, out Texture2D t) && t != null) { isArt = _isArt[key]; return t; }
            t = Resources.Load<Texture2D>(ProductsFolder + p.Title);
            isArt = t != null;
            if (t == null) t = DrawProduct(p.BaseColor, p.Solid);
            _cache[key] = t; _isArt[key] = isArt;
            return t;
        }

        public static Texture2D Action(string action, out bool isArt)
        {
            string key = "a:" + action;
            if (_cache.TryGetValue(key, out Texture2D t) && t != null) { isArt = _isArt[key]; return t; }
            t = Resources.Load<Texture2D>(ActionsFolder + action);
            isArt = t != null;
            if (t == null) t = DrawAction(action);
            _cache[key] = t; _isArt[key] = isArt;
            return t;
        }

        /// <summary>'+' — добавь, '-' — много, 'x' — лишнее, '?' — неизвестно.</summary>
        public static Texture2D Badge(char kind)
        {
            string key = "b:" + kind;
            if (_cache.TryGetValue(key, out Texture2D t) && t != null) return t;
            var c = new Canvas(64);
            Color bg = kind == '+' ? new Color(0.35f, 0.78f, 0.36f) : kind == '-' ? new Color(1f, 0.62f, 0.2f) : kind == 'x' ? new Color(0.92f, 0.3f, 0.28f) : new Color(0.5f, 0.6f, 0.8f);
            c.Disc(32, 32, 30, new Color(0.15f, 0.15f, 0.18f));
            c.Disc(32, 32, 26, bg);
            Color w = Color.white;
            if (kind == '+') { c.Line(32, 16, 32, 48, 5, w); c.Line(16, 32, 48, 32, 5, w); }
            else if (kind == '-') c.Line(16, 32, 48, 32, 5, w);
            else if (kind == 'x') { c.Line(20, 20, 44, 44, 5, w); c.Line(20, 44, 44, 20, 5, w); }
            else { c.Ring(32, 38, 9, 4, w); c.Disc(32, 18, 4, w); }
            t = c.Bake("Bubble Badge " + kind);
            _cache[key] = t;
            return t;
        }

        // ───────────────────────── временные картинки ─────────────────────────

        private static Texture2D DrawProduct(Color baseColor, bool solid)
        {
            var c = new Canvas(S);
            Color col = baseColor; col.a = 1f;
            Color dark = Color.Lerp(col, Color.black, 0.45f);
            if (solid)
            {
                c.RoundRect(64, 60, 40, 34, 14, dark);
                c.RoundRect(64, 62, 36, 30, 12, col);
                c.Disc(50, 76, 8, Color.Lerp(col, Color.white, 0.55f));
            }
            else
            {
                // капля-кучка: круглая горка с бликом
                c.Ellipse(64, 54, 44, 34, dark);
                c.Ellipse(64, 56, 40, 30, col);
                c.Disc(64, 82, 22, dark);
                c.Disc(64, 82, 19, col);
                c.Disc(52, 88, 7, Color.Lerp(col, Color.white, 0.6f));
            }
            return c.Bake("Bubble Product");
        }

        private static Texture2D DrawAction(string a)
        {
            var c = new Canvas(S);
            Color ink = new Color(0.22f, 0.24f, 0.3f);
            Color metal = new Color(0.68f, 0.72f, 0.78f);
            Color fire = new Color(1f, 0.52f, 0.12f), fire2 = new Color(1f, 0.85f, 0.3f);
            switch (a)
            {
                case "Взбить":                        // венчик
                    c.Line(64, 10, 64, 52, 9, ink);
                    for (int i = -1; i <= 1; i++) c.EllipseRing(64 + i * 2, 82, 14 + Mathf.Abs(i) * 10, 32, 4, metal);
                    c.Line(64, 50, 64, 114, 4, metal);
                    break;
                case "Перемешать":                    // лопатка
                case "Мешать на огне":
                    c.Line(40, 18, 76, 82, 8, new Color(0.62f, 0.42f, 0.24f));
                    c.Ellipse(86, 98, 16, 22, new Color(0.7f, 0.5f, 0.3f));
                    c.EllipseRing(64, 40, 40, 16, 4, ink);
                    if (a == "Мешать на огне") Flame(c, 28, 26, 0.45f, fire, fire2);
                    break;
                case "Измельчить":                    // отбойник
                    c.RoundRect(64, 92, 26, 18, 6, new Color(0.95f, 0.75f, 0.15f));
                    c.Line(40, 104, 88, 104, 7, ink);
                    c.Line(64, 74, 64, 30, 7, metal);
                    c.Line(64, 30, 64, 18, 4, ink);
                    Spark(c, 40, 20); Spark(c, 88, 24); Spark(c, 30, 40);
                    break;
                case "Топтать":                       // лапа
                    Color paw = new Color(0.96f, 0.55f, 0.65f);
                    c.Ellipse(64, 50, 28, 24, ink); c.Ellipse(64, 50, 24, 20, paw);
                    c.Disc(34, 82, 11, ink); c.Disc(34, 82, 8, paw);
                    c.Disc(54, 98, 11, ink); c.Disc(54, 98, 8, paw);
                    c.Disc(76, 98, 11, ink); c.Disc(76, 98, 8, paw);
                    c.Disc(94, 82, 11, ink); c.Disc(94, 82, 8, paw);
                    break;
                case "Нагреть":
                case "Обжарить":
                case "Растопить":
                    Flame(c, 64, 20, 1f, fire, fire2);
                    break;
                case "Жарить":                        // сковорода
                    c.Disc(54, 60, 34, ink); c.Disc(54, 60, 29, metal);
                    c.Line(86, 66, 120, 80, 8, ink);
                    c.Ellipse(50, 60, 14, 10, new Color(0.72f, 0.42f, 0.25f));
                    Flame(c, 54, 6, 0.35f, fire, fire2);
                    break;
                case "Заморозить":                    // снежинка
                    Color ice = new Color(0.45f, 0.78f, 1f);
                    for (int i = 0; i < 3; i++)
                    {
                        float ang = i * 60f * Mathf.Deg2Rad;
                        float dx = Mathf.Cos(ang) * 46f, dy = Mathf.Sin(ang) * 46f;
                        c.Line(64 - dx, 64 - dy, 64 + dx, 64 + dy, 7, ice);
                    }
                    c.Disc(64, 64, 10, Color.white);
                    break;
                case "Подождать":                     // часы
                    c.Disc(64, 64, 46, ink); c.Disc(64, 64, 40, Color.white);
                    c.Line(64, 64, 64, 94, 6, ink); c.Line(64, 64, 86, 56, 6, ink);
                    break;
                case "Отбить":                        // кувалда
                    c.RoundRect(70, 88, 34, 16, 4, metal);
                    c.Line(70, 74, 40, 16, 8, new Color(0.62f, 0.42f, 0.24f));
                    break;
                case "Снять с огня":
                    Flame(c, 64, 20, 0.9f, fire, fire2);
                    c.Line(24, 24, 104, 104, 9, new Color(0.9f, 0.2f, 0.2f));
                    break;
                case "Помыть":
                    c.Drop(64, 26, 34, new Color(0.35f, 0.65f, 1f));
                    c.Disc(98, 98, 10, new Color(0.75f, 0.9f, 1f)); c.Disc(28, 96, 7, new Color(0.75f, 0.9f, 1f));
                    break;
                default:
                    c.Disc(64, 64, 40, new Color(0.6f, 0.7f, 0.9f));
                    break;
            }
            return c.Bake("Bubble Action " + a);
        }

        private static void Flame(Canvas c, float x, float y, float k, Color outer, Color inner)
        {
            c.Drop(x, y, 46f * k, outer);
            c.Drop(x, y + 4f * k, 26f * k, inner);
        }

        private static void Spark(Canvas c, float x, float y)
        {
            Color s = new Color(1f, 0.8f, 0.2f);
            c.Line(x - 6, y, x + 6, y, 3, s); c.Line(x, y - 6, x, y + 6, 3, s);
        }

        /// <summary>Мини-холст: сглаженные фигуры по расстоянию (y — вверх).</summary>
        private sealed class Canvas
        {
            private readonly int _n;
            private readonly Color[] _px;
            public Canvas(int n) { _n = n; _px = new Color[n * n]; for (int i = 0; i < _px.Length; i++) _px[i] = new Color(1, 1, 1, 0); }

            private void Blend(int x, int y, Color c, float cov)
            {
                if (x < 0 || y < 0 || x >= _n || y >= _n || cov <= 0f) return;
                int i = y * _n + x;
                Color d = _px[i];
                float a = cov * c.a;
                float outA = a + d.a * (1f - a);
                if (outA < 1e-4f) return;
                Color o = (c * a + d * d.a * (1f - a)) / outA;
                o.a = outA;
                _px[i] = o;
            }

            private void Shape(float minX, float minY, float maxX, float maxY, System.Func<float, float, float> sd, Color c)
            {
                int x0 = Mathf.Max(0, Mathf.FloorToInt(minX) - 2), x1 = Mathf.Min(_n - 1, Mathf.CeilToInt(maxX) + 2);
                int y0 = Mathf.Max(0, Mathf.FloorToInt(minY) - 2), y1 = Mathf.Min(_n - 1, Mathf.CeilToInt(maxY) + 2);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float d = sd(x + 0.5f, y + 0.5f);
                        Blend(x, y, c, Mathf.Clamp01(0.5f - d));
                    }
            }

            public void Disc(float cx, float cy, float r, Color c) =>
                Shape(cx - r, cy - r, cx + r, cy + r, (x, y) => Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r, c);

            public void Ring(float cx, float cy, float r, float w, Color c) =>
                Shape(cx - r - w, cy - r - w, cx + r + w, cy + r + w, (x, y) => Mathf.Abs(Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r) - w * 0.5f, c);

            public void Ellipse(float cx, float cy, float rx, float ry, Color c) =>
                Shape(cx - rx, cy - ry, cx + rx, cy + ry, (x, y) =>
                {
                    float nx = (x - cx) / rx, ny = (y - cy) / ry;
                    return (Mathf.Sqrt(nx * nx + ny * ny) - 1f) * Mathf.Min(rx, ry);
                }, c);

            public void EllipseRing(float cx, float cy, float rx, float ry, float w, Color c) =>
                Shape(cx - rx - w, cy - ry - w, cx + rx + w, cy + ry + w, (x, y) =>
                {
                    float nx = (x - cx) / rx, ny = (y - cy) / ry;
                    return Mathf.Abs((Mathf.Sqrt(nx * nx + ny * ny) - 1f) * Mathf.Min(rx, ry)) - w * 0.5f;
                }, c);

            public void Line(float ax, float ay, float bx, float by, float w, Color c) =>
                Shape(Mathf.Min(ax, bx) - w, Mathf.Min(ay, by) - w, Mathf.Max(ax, bx) + w, Mathf.Max(ay, by) + w, (x, y) =>
                {
                    Vector2 p = new Vector2(x - ax, y - ay), ba = new Vector2(bx - ax, by - ay);
                    float h = Mathf.Clamp01(Vector2.Dot(p, ba) / Mathf.Max(1e-4f, ba.sqrMagnitude));
                    return (p - ba * h).magnitude - w * 0.5f;
                }, c);

            public void RoundRect(float cx, float cy, float hx, float hy, float r, Color c) =>
                Shape(cx - hx, cy - hy, cx + hx, cy + hy, (x, y) =>
                {
                    float qx = Mathf.Abs(x - cx) - (hx - r), qy = Mathf.Abs(y - cy) - (hy - r);
                    return new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
                }, c);

            /// <summary>Капля/язык пламени: круг внизу, острый кончик вверху. (x, y) — низ, h — высота.</summary>
            public void Drop(float x, float y, float h, Color c)
            {
                float r = h * 0.38f;
                float cy = y + r;
                float tipY = y + h * 1.6f;
                Shape(x - r, y, x + r, tipY, (px, py) =>
                {
                    float dc = Mathf.Sqrt((px - x) * (px - x) + (py - cy) * (py - cy)) - r;
                    if (py <= cy) return dc;
                    float t = Mathf.Clamp01((py - cy) / (tipY - cy));
                    float half = r * (1f - t) * (1f - t * 0.3f);
                    return Mathf.Max(Mathf.Abs(px - x) - half, py - tipY);
                }, c);
            }

            public Texture2D Bake(string name)
            {
                var t = new Texture2D(_n, _n, TextureFormat.RGBA32, true) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                t.SetPixels(_px);
                t.Apply(true, false);
                return t;
            }
        }
    }
}
