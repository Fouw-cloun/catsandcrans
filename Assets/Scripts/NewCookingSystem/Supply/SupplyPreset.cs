using System.Collections.Generic;
using System.Reflection;
using System.Text;
using CatCooks.Food.Tools;
using FishNet.Object;
using UnityEngine;

namespace CatCooks.Food.Supply
{
    /// <summary>v24.3: место блюда в ужине — на подносе у кота по одному каждого.</summary>
    public enum SupplyCourse : byte
    {
        [InspectorName("Горячее")] Hot = 0,
        [InspectorName("Десерт")] Dessert = 1,
        [InspectorName("Напиток")] Drink = 2,
    }

    /// <summary>В чём записано количество строки пресета.</summary>
    public enum SupplyUnit : byte
    {
        [InspectorName("Штуки (предметы)")] Pieces = 0,
        [InspectorName("Порции (дозы)")] Portions = 1,
        [InspectorName("Мастерки (×2 порции)")] Trowels = 2,
        [InspectorName("Лопаты (×4 порции)")] Shovels = 3,
        [InspectorName("Вёдра (×20 порций)")] Buckets = 4,
    }

    /// <summary>
    /// v24.2: ПРЕСЕТ ПОСТАВКИ ДЛЯ БЛЮДА.
    ///
    /// Сырьё записано «на Base Servings порций» (как в рецепте: на 24 макаруна — 8 яиц, 13 мастерков сахара…).
    /// Ставишь Portions — сколько порций блюда надо приготовить (30 макарун) — и пресет сам считает:
    ///   нужно = количество × Portions / Base Servings × (1 + запас), округление вверх;
    ///   дальше каталог решает, ЧЕМ это приедет:
    ///     • штучное (яйца, картошка, мясо) — столько штук (кусок на N порций — делится на N);
    ///     • источник (мешок, банка, солонка, бидон, пучок) — столько штук, сколько надо по ёмкости,
    ///       и в каждом РОВНО посчитанный запас (не бесконечный, если Limited Stock);
    ///     • нет префаба — вёдра с продуктом (по 20 порций, последнее — сколько осталось).
    ///   Потом всё делится на ящики по типам (мясо, молочка, бакалея…), крупное — на площадку,
    ///   ящики маркируются: тип + «для чего» (Макарон ×30).
    ///
    /// Инспектор пресета показывает расчёт сразу: что, сколько, чем, в какой ящик. В игре (хост) —
    /// кнопка «Привезти сейчас» или End (тестовый пресет в Supply Delivery).
    /// Создать: ПКМ → Create → CatCooks → Доставка → Пресет блюда, или CatCooks → Доставка → 4 (макарон ×30).
    /// </summary>
    [CreateAssetMenu(menuName = "CatCooks/Доставка/Пресет блюда", fileName = "SupplyPreset")]
    public sealed class SupplyPreset : ScriptableObject
    {
        [System.Serializable]
        public class Line
        {
            public ProductDef Product;
            [Tooltip("Количество на Base Servings порций блюда")]
            [Min(0f)] public float Amount = 1f;
            public SupplyUnit Unit = SupplyUnit.Portions;
            [Tooltip("Заметка: на что идёт (меренга, ганаш…)")]
            public string Note = "";
        }

        [Header("Блюдо")]
        public string Title = "Блюдо";
        [Tooltip("Место в ужине: горячее, десерт или напиток")]
        public SupplyCourse Course = SupplyCourse.Hot;
        [HideInInspector] public bool IsDessert;                                   // v24.2, оставлено для старых ассетов
        [Tooltip("Участвует в случайном ужине (по курсу)")]
        public bool InMenu = true;

        [Header("Сколько готовить")]
        [Tooltip("Сколько порций блюда привезти на уровень")]
        [Min(1)] public int Portions = 10;
        [Tooltip("При тестовой доставке через End считать число порций по числу игроков.")]
        public bool ScaleTestByPlayers;
        public bool WholeBatches;
        [Tooltip("Последний мешок содержит только остаток заказа")]
        public bool ExactBulkStock;
        [Tooltip("На сколько порций записаны строки ниже")]
        [Min(1)] public int BaseServings = 1;
        [Tooltip("Запас на ошибки повара, %")]
        [Range(0, 100)] public int ReservePercent = 10;
        [Tooltip("Мешки, банки, бидоны и пучки приезжают с ровно посчитанным запасом (иначе — бесконечные)")]
        public bool LimitedStock = true;

        [Header("Сырьё на Base Servings порций")]
        public List<Line> Lines = new List<Line>();

        [Header("Гарнир (v173)")]
        [Tooltip("Едут ВМЕСТЕ с этим блюдом на те же порции: гарнир, соус (шашлык → картошка-гармошка). " +
                 "Сами в случайное меню могут не входить (In Menu выкл.) — привозятся только с этим блюдом")]
        public List<SupplyPreset> Sides = new List<SupplyPreset>();

        /// <summary>Сколько порций в единице.</summary>
        public static float PortionsPer(SupplyUnit u)
        {
            switch (u)
            {
                case SupplyUnit.Trowels: return 2f;
                case SupplyUnit.Shovels: return 4f;
                case SupplyUnit.Buckets: return 20f;
                default: return 1f;
            }
        }
    }

    /// <summary>Строка расчёта: продукт, сколько нужно и чем приедет.</summary>
    public sealed class SupplyPlanLine
    {
        public ProductDef Product;
        public bool ExactBulkStock;
        public bool Pieces;                 // считаем штуками (иначе порциями)
        public float Need;                  // точно (с запасом)
        public int NeedRounded;             // округлено вверх
        public string Via = "";             // «мешок ×1 (24 порции)», «ведро ×2», «штук ×11»
        public int Items;                   // сколько предметов приедет
        public SupplyCategory Category;
        public bool Pallet;
        public string Notes = "";
        public readonly List<string> Dishes = new List<string>();   // для каких блюд (маркировка ящиков)
        public string Problem;              // не приедет
    }

    /// <summary>Расчёт поставки по пресетам: строки + предметы (уже с категорией, местом и запасом).</summary>
    public sealed class SupplyPlan
    {
        public readonly List<SupplyPlanLine> Lines = new List<SupplyPlanLine>();
        public readonly List<SupplyItem> Items = new List<SupplyItem>();
        public string Tag = "";             // маркировка ящиков: «Макарон ×30 · Борщ ×8»

        public string Report()
        {
            var sb = new StringBuilder();
            sb.Append($"для: {Tag}");
            foreach (SupplyPlanLine l in Lines)
            {
                if (l.Product == null) sb.Append($"\n  ✖ {l.Problem}");
                else sb.Append($"\n  {(l.Problem == null ? "✔" : "✖")} {l.Product.Title} — {l.NeedRounded} {(l.Pieces ? "шт." : "порц.")} → {(l.Problem ?? l.Via)}");
            }
            return sb.ToString();
        }
    }

    public static class SupplyPlanner
    {
        /// <summary>
        /// Посчитать поставку для набора (пресет, порции). Одинаковые продукты разных пресетов складываются
        /// (порции к порциям, штуки к штукам) — и только потом переводятся в мешки, банки, вёдра.
        /// </summary>
        public static SupplyPlan Plan(IList<(SupplyPreset preset, int portions)> order, SupplyCatalog cat,
            SupplyPreset hotDish = null, int hotSideServings = 0)
        {
            var plan = new SupplyPlan();
            var acc = new List<SupplyPlanLine>();
            var limited = new Dictionary<ProductDef, bool>();
            var tag = new StringBuilder();
            ProductDef milk = null;
            bool missingMilk = false;
            foreach (var (preset, portions) in WithSides(order, hotDish, hotSideServings))
            {
                if (preset == null || portions <= 0) continue;
                if (tag.Length > 0) tag.Append(" · ");
                tag.Append($"{preset.Title} ×{portions}");
                float k = portions / (float)Mathf.Max(1, preset.BaseServings) * (1f + preset.ReservePercent / 100f);
                if(preset.WholeBatches) k=Mathf.Ceil(k);
                foreach (SupplyPreset.Line l in preset.Lines)
                {
                    if (l == null || l.Product == null || l.Amount <= 0f || SupplyIngredients.IsTapWater(l.Product)) continue;
                    ProductDef product = l.Product;
                    bool pcs = l.Unit == SupplyUnit.Pieces;
                    float need = l.Amount * (pcs ? 1f : SupplyPreset.PortionsPer(l.Unit)) * k;
                    int milkRatio = SupplyIngredients.MilkPerPortion(product);
                    if (milkRatio > 0)
                    {
                        if (milk == null && !missingMilk)
                        {
                            milk = SupplyIngredients.FindMilk(null, cat);
                            missingMilk = milk == null;
                        }
                        if (missingMilk) continue;
                        if (pcs) need *= PortionsInItem(product, cat);
                        need *= milkRatio;
                        product = milk;
                        pcs = false;
                    }
                    else if (pcs && SupplyIngredients.IsMilk(product))
                    {
                        need *= PortionsInItem(product, cat);
                        pcs = false;
                    }
                    SupplyPlanLine pl = acc.Find(x => x.Product == product && x.Pieces == pcs);
                    if (pl == null) { pl = new SupplyPlanLine { Product = product, Pieces = pcs }; acc.Add(pl); }
                    pl.ExactBulkStock |= preset.ExactBulkStock;
                    pl.Need += need;
                    string note = milkRatio > 0 ? $"Молоко для «{l.Product.Title}»." : l.Note;
                    if (!string.IsNullOrEmpty(note)) pl.Notes += (pl.Notes.Length > 0 ? ", " : "") + note;
                    if (!pl.Dishes.Contains(preset.Title)) pl.Dishes.Add(preset.Title);
                    limited[product] = (limited.TryGetValue(product, out bool was) && was) || preset.LimitedStock || SupplyIngredients.IsMilk(product);
                }
            }
            plan.Tag = tag.ToString();
            foreach (SupplyPlanLine pl in acc)
            {
                pl.NeedRounded = Mathf.Max(1, Mathf.CeilToInt(pl.Need - 0.01f));
                int from = plan.Items.Count;
                Convert(pl, cat, limited.TryGetValue(pl.Product, out bool lim) && lim, plan.Items);
                string dish = string.Join(" · ", pl.Dishes);
                for (int i = from; i < plan.Items.Count; i++) { SupplyItem it = plan.Items[i]; it.Dish = dish; plan.Items[i] = it; }
                plan.Lines.Add(pl);
            }
            if (missingMilk) plan.Lines.Add(new SupplyPlanLine { Problem = "для сливок и масла нужен продукт «Молоко»" });
            return plan;
        }

        internal static int PortionsInItem(ProductDef product, SupplyCatalog catalog)
        {
            List<SupplyCatalog.Entry> entries = catalog?.For(product);
            SupplyCatalog.Entry source = entries?.Find(entry => entry.Source);
            if (source != null) return Mathf.Max(1, CapacityOf(source.Prefab));
            SupplyCatalog.Entry piece = entries?.Find(entry => !entry.Source);
            if (piece != null) return piece.PortionsPerItem > 0 ? piece.PortionsPerItem : PiecePortions(piece.Prefab);
            NetworkObject prefab = SupplyCatalog.FindPiecePrefab(product);
            return prefab != null ? PiecePortions(prefab) : Mathf.Max(1, catalog != null ? catalog.BucketPortions : FoodUnits.Bucket);
        }

        internal static string AddMilk(ProductDef milk, int portions, SupplyCatalog catalog, List<SupplyItem> items)
        {
            if (milk == null) return "для сливок и масла нужен продукт «Молоко»";
            var line = new SupplyPlanLine { Product = milk, NeedRounded = portions };
            Convert(line, catalog, true, items);
            return line.Problem;
        }

        /// <summary>
        /// v173: заказ + гарниры каждого блюда (SupplyPreset.Sides) на те же порции. Гарнир, уже стоящий в заказе, второй раз не едет;
        /// гарнир гарнира — тоже (не глубже 3 уровней, без петель).
        /// </summary>
        public static List<(SupplyPreset preset, int portions)> WithSides(IList<(SupplyPreset preset, int portions)> order,
            SupplyPreset hotDish = null, int hotSideServings = 0)
        {
            var res = new List<(SupplyPreset preset, int portions)>();
            if (order == null) return res;
            foreach (var (preset, portions) in order)
            {
                int sides = preset == hotDish && hotSideServings > 0 ? hotSideServings : portions;
                AddWithSides(res, preset, portions, sides, 0);
            }
            return res;
        }

        static void AddWithSides(List<(SupplyPreset preset, int portions)> res, SupplyPreset p, int portions, int sideServings, int depth)
        {
            if (p == null || portions <= 0 || depth > 3) return;
            if (depth > 0 && res.Exists(x => x.preset == p)) return;
            res.Add((p, portions));
            if (p.Sides == null) return;
            foreach (SupplyPreset s in p.Sides)
                if (s != null && s != p) AddWithSides(res, s, sideServings, sideServings, depth + 1);
        }

        /// <summary>Нужное количество → предметы: штуки / источники с запасом / вёдра.</summary>
        static void Convert(SupplyPlanLine pl, SupplyCatalog cat, bool limited, List<SupplyItem> items)
        {
            ProductDef p = pl.Product;
            pl.Category = cat != null ? cat.CategoryOf(p) : SupplyCategories.Of(p);
            Vector3 inner = cat != null ? cat.CrateInner : SupplyCrate.DefaultInner;
            // v154: у продукта свой ящик (SupplyOwnCrate на префабе, шея) — «влезет ли» по нему
            bool Pal(SupplyCatalog.Entry en, Vector3 sz) => (en != null && en.OnPallet) || !SupplyCrate.FitsEmpty(sz, SupplyOwnCrate.InnerOr(en != null ? en.Prefab : null, inner));
            List<SupplyCatalog.Entry> es = cat != null ? cat.For(p) : new List<SupplyCatalog.Entry>();
            SupplyCatalog.Entry src = es.Find(e => e.Source), piece = es.Find(e => !e.Source);
            int need = pl.NeedRounded;

            // v24.9: штучное в «счётном» источнике (лоток яиц) — считаем как источник: лоток на N штук
            bool countSrc = src != null && IsCountSource(src.Prefab);
            // штуками — любой штучный префаб; источник тоже годится (одна банка = «одна штука»)
            if (pl.Pieces && !countSrc)
            {
                SupplyCatalog.Entry e = piece ?? src;
                NetworkObject pf = e != null ? e.Prefab : SupplyCatalog.FindPiecePrefab(p);
                if (pf == null) { pl.Problem = "нет префаба — штуками не привезти (поставь порции, приедет ведро)"; return; }
                Vector3 s = e != null ? e.Size : SupplyDelivery.MeasurePrefab(pf.gameObject);
                bool pal = Pal(e, s);
                for (int i = 0; i < need; i++) items.Add(new SupplyItem { Prefab = pf, Product = p, Size = s, Category = pl.Category, Pallet = pal, Stock = -1 });
                pl.Items = need; pl.Pallet = pal;
                pl.Via = $"{pf.name} ×{need}";
                return;
            }

            // порциями: источник с ёмкостью
            if (src != null)
            {
                int cap = Mathf.Max(1, CapacityOf(src.Prefab));
                int n = limited ? Mathf.CeilToInt(need / (float)cap) : 1;
                bool pal = Pal(src, src.Size);
                bool exactStock = SupplyIngredients.IsMilk(p) || (pl.ExactBulkStock && src.Prefab &&
                    (src.Prefab.GetComponent<BulkSack>() || src.Prefab.GetComponent<PowderShakerItem>()));
                int left = need;
                for (int i = 0; i < n; i++)
                {
                    int st = limited ? (exactStock ? Mathf.Min(cap, left) : cap) : -1;
                    left -= cap;
                    items.Add(new SupplyItem { Prefab = src.Prefab, Product = p, Size = src.Size, Category = pl.Category, Pallet = pal, Stock = st });
                }
                pl.Items = n; pl.Pallet = pal;
                pl.Via = !limited ? $"{KindName(src.Prefab)} ×1 (бесконечный)" :
                    exactStock ? $"{KindName(src.Prefab)} ×{n} · всего {need} порц." :
                    $"{KindName(src.Prefab)} ×{n} (полн{(n > 1 ? "ые" : "ый")}, по {cap} порц.; нужно {need})";
                return;
            }

            // порциями: куски (кусок на N порций)
            NetworkObject pp = piece != null ? piece.Prefab : SupplyCatalog.FindPiecePrefab(p);
            if (pp != null)
            {
                int per = Mathf.Max(1, piece != null && piece.PortionsPerItem > 0 ? piece.PortionsPerItem : PiecePortions(pp));   // v24.8
                int n = Mathf.CeilToInt(need / (float)per);
                Vector3 s = piece != null ? piece.Size : SupplyDelivery.MeasurePrefab(pp.gameObject);
                bool pal = Pal(piece, s);
                // v31: туша только на котлеты — едет частью (кусков ровно под фарш), а не целым бычком
                bool trim = pp.GetComponent<FoodCarcass>() != null && pl.Dishes.Count > 0 && pl.Dishes.TrueForAll(d => d != null && d.ToLowerInvariant().Contains("котлет"));
                for (int i = 0; i < n; i++)
                {
                    int tp = trim ? Mathf.Min(per, need - per * i) : 0;
                    items.Add(new SupplyItem { Prefab = pp, Product = p, Size = s, Category = pl.Category, Pallet = pal, Stock = -1, TrimPortions = tp > 0 && tp < per ? tp : 0 });
                }
                pl.Items = n; pl.Pallet = pal;
                pl.Via = per > 1 ? $"{pp.name} ×{n} (по {per} порц.{(trim ? ", частью — под фарш" : "")})" : $"{pp.name} ×{n}";
                return;
            }

            // вёдра
            if (cat != null && cat.BucketPrefab != null)
            {
                int per = Mathf.Max(1, cat.BucketPortions);
                int n = Mathf.CeilToInt(need / (float)per);
                Vector3 s = SupplyDelivery.MeasurePrefab(cat.BucketPrefab.gameObject);
                int left = need;
                for (int i = 0; i < n; i++)
                {
                    items.Add(new SupplyItem { Prefab = cat.BucketPrefab, Product = p, Bucket = true, Portions = Mathf.Min(per, left), Size = s, Category = pl.Category, Pallet = Pal(null, s), Stock = -1 });
                    left -= per;
                }
                pl.Items = n; pl.Pallet = Pal(null, s);
                pl.Via = $"⚠ ведро ×{n} (своего префаба нет)";
                return;
            }
            pl.Problem = "НЕ ПРИЕДЕТ: нет префаба и ведра в каталоге";
        }

        static float MaxSide(Vector3 s) => Mathf.Max(s.x, Mathf.Max(s.y, s.z));

        /// <summary>Источник, из которого берут ШТУКИ (лоток яиц): штучная строка меню едет в нём.</summary>
        public static bool IsCountSource(NetworkObject pf) => pf != null && pf.GetComponent<SupplyEggTray>() != null;

        static string KindName(NetworkObject pf)
        {
            if (pf == null) return "?";
            foreach (MonoBehaviour mb in pf.GetComponents<MonoBehaviour>())
            {
                if (mb == null) continue;
                switch (mb.GetType().Name)
                {
                    case "BulkSack": return "мешок";
                    case "LiquidDoseJarItem": return "банка";
                    case "PowderShakerItem": return "банка-солонка";
                    case "MilkCanItem": return "бидон";
                    case "HerbBunchItem": return "пучок";
                    case "SupplyEggTray": return "ящик яиц";
                }
            }
            return pf.name;
        }

        // ───────────── запас источников (приватные поля — через отражение) ─────────────

        const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        static FieldInfo Field(object o, string n)
        {
            for (System.Type t = o.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(n, F | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            return null;
        }

        static int GetInt(object o, string n, int def) { FieldInfo f = Field(o, n); return f != null && f.FieldType == typeof(int) ? (int)f.GetValue(o) : def; }
        static void Set(object o, string n, object v) { FieldInfo f = Field(o, n); if (f != null && f.FieldType == v.GetType()) f.SetValue(o, v); }

        /// <summary>Сколько порций в одном источнике (мешок, банка, бидон, пучок) по его настройкам.</summary>
        public static int CapacityOf(NetworkObject pf)
        {
            if (pf == null) return 1;
            foreach (MonoBehaviour mb in pf.GetComponents<MonoBehaviour>())
            {
                if (mb == null) continue;
                switch (mb.GetType().Name)
                {
                    case "BulkSack": return GetInt(mb, "_supply", 200);
                    case "LiquidDoseJarItem" when mb is LiquidDoseJarItem bottle && bottle.IsCookingOil:
                        return bottle.StockCapacity;
                    case "LiquidDoseJarItem":
                    case "PowderShakerItem": return GetInt(mb, "_capacity", 30) * Mathf.Max(1, GetInt(mb, "_portionsPerDose", 1));
                    case "MilkCanItem": return GetInt(mb, "_capacity", 40);
                    case "HerbBunchItem": return GetInt(mb, "_doses", 12) * Mathf.Max(1, GetInt(mb, "_portionsPerDose", 1));
                    case "SupplyEggTray": return GetInt(mb, "_capacity", 30);
                }
            }
            return 1;
        }

        /// <summary>Порций в одном куске (Food Piece → Count).</summary>
        public static int PiecePortions(NetworkObject pf)
        {
            FoodPiece fp = pf != null ? pf.GetComponent<FoodPiece>() : null;
            return fp != null ? Mathf.Max(1, GetInt(fp, "_count", 1)) : 1;
        }

        /// <summary>Сервер, ДО Spawn: источник получает ровно portions порций и становится не бесконечным.</summary>
        public static void ApplyStock(GameObject go, int portions)
        {
            if (go == null || portions <= 0) return;
            foreach (MonoBehaviour mb in go.GetComponents<MonoBehaviour>())
            {
                if (mb == null) continue;
                switch (mb.GetType().Name)
                {
                    case "BulkSack":
                        Set(mb, "_infinite", false); Set(mb, "_supply", portions); break;
                    case "LiquidDoseJarItem" when mb is LiquidDoseJarItem bottle && bottle.IsCookingOil:
                        bottle.ApplySupplyStock(portions); break;
                    case "LiquidDoseJarItem":
                    case "PowderShakerItem":
                        Set(mb, "_infinite", false);
                        Set(mb, "_capacity", Mathf.Max(1, Mathf.CeilToInt(portions / (float)Mathf.Max(1, GetInt(mb, "_portionsPerDose", 1))))); break;
                    case "MilkCanItem":
                        Set(mb, "_infinite", false); Set(mb, "_capacity", portions); break;
                    case "SupplyEggTray":
                        Set(mb, "_infinite", false); Set(mb, "_capacity", portions); break;
                    case "HerbBunchItem":
                        Set(mb, "_infinite", false);
                        Set(mb, "_doses", Mathf.Max(1, Mathf.CeilToInt(portions / (float)Mathf.Max(1, GetInt(mb, "_portionsPerDose", 1))))); break;
                }
            }
        }
    }
}
