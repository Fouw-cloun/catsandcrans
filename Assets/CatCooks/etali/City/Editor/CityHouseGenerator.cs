using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Level
{
    /// <summary>
    /// РЕЖИМ СТРОЙКИ (v99). Рисуется в инспекторе дома.
    ///  • Ручной — дом как расставлен. Призраки ставишь сам (карта → «◇ Призрачный режим»), можно «раскидать случайно».
    ///  • Рандом — основа (этаж BaseFloor) всегда полностью готовая, над ней «арена»: массив надстройки по краям
    ///    (≈70 % целых модулей, остальное — каркасы и торчащие колонны), центр свободный, в центре — площадка под стройку;
    ///    трубы: 1–2 узла по разным краям (трубная комната + выход вверх + разводка 2–3 клетки), одна шахта лифта;
    ///    призраки: недостроенное коты достраивают, новые модули на верхушках и в центре.
    /// Всё через Undo. Замороженные клетки не трогаются (KeepLocked).
    /// </summary>
    public static class CityHouseGenerator
    {
        private static bool s_open = true;
        private static readonly int[] DX = { 1, -1, 0, 0 };
        private static readonly int[] DZ = { 0, 0, 1, -1 };
        private static readonly Vector2Int[] Dir = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };

        private static readonly string[] RandomFields =
        {
            "Seed", "BaseFloor", "SizeX", "SizeZ", "Floors", "Ring", "EdgeFill", "Whole", "Taper", "LoneColumns",
            "Glass", "Blank", "PipeNodes", "BranchLength", "Lift", "Complete", "GrowUp", "CenterPlot", "CenterPlotFloors", "GhostPipes", "KeepLocked"
        };
        private static readonly string[] ManualFields = { "Seed", "GhostShare", "Ragged", "KeepLocked" };

        public static void DrawGUI(CityModuleHouse h)
        {
            EditorGUILayout.Space();
            s_open = EditorGUILayout.Foldout(s_open, "Режим стройки: ручной / рандом", true, EditorStyles.foldoutHeader);
            if (!s_open) return;
            if (h.Gen == null) { h.Gen = new CityHouseGenSettings(); EditorUtility.SetDirty(h); }
            var so = new SerializedObject(h);
            so.Update();
            SerializedProperty mode = so.FindProperty("Gen.Mode");
            if (mode != null)
            {
                int m = GUILayout.Toolbar(mode.enumValueIndex, new[] { "Ручной (строю сам)", "Рандом (надстройка + стройка)" }, GUILayout.Height(24));
                if (m != mode.enumValueIndex) mode.enumValueIndex = m;
            }
            bool random = mode != null ? mode.enumValueIndex == 1 : h.Gen.Mode == CityHouseGenSettings.GenMode.Random;
            EditorGUI.indentLevel++;
            foreach (string f in random ? RandomFields : ManualFields)
            {
                SerializedProperty p = so.FindProperty("Gen." + f);
                if (p != null) EditorGUILayout.PropertyField(p, true);
            }
            EditorGUI.indentLevel--;
            so.ApplyModifiedProperties();

            CityHouseGenSettings s = h.Gen;
            if (random)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Сгенерировать надстройку", GUILayout.Height(26)) && Confirm(h)) GenerateRandom(h);
                    if (GUILayout.Button("Новый вариант (другой Seed)", GUILayout.Height(26)) && Confirm(h))
                    {
                        Undo.RecordObject(h, "Seed"); s.Seed = Random.Range(1, 99999); GenerateRandom(h);
                    }
                }
                EditorGUILayout.HelpBox("Основа — этаж " + s.BaseFloor + " и ниже — не меняется и становится полностью готовой (призраки с неё снимаются). " +
                                        "Всё выше основы заменяется случайной надстройкой. Ctrl+Z — отмена.", MessageType.None);
            }
            else
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Раскидать призраки случайно")) RollGhosts(h);
                    if (GUILayout.Button("Снять все призраки")) ClearGhosts(h);
                }
                EditorGUILayout.HelpBox("Ручной: дом как расставлен. Что строят коты — отмечаешь сам («◇ Призрачный режим» над картой): модули, " +
                                        "недостающие части и отдельные элементы. «Раскидать случайно» — верх дома (Ghost Share) в чертёж, рвано.", MessageType.None);
            }
        }

        private static bool Confirm(CityModuleHouse h)
        {
            if (h.Cells.Count == 0) return true;
            return EditorUtility.DisplayDialog("Рандом надстройки", "Заменить всё выше этажа " + h.Gen.BaseFloor + " в доме «" + h.name + "» случайной надстройкой? (Ctrl+Z вернёт)", "Да", "Отмена");
        }

        // ══════════════ РАНДОМ: АРЕНА С НАДСТРОЙКОЙ ПО КРАЯМ ══════════════

        public static void GenerateRandom(CityModuleHouse h)
        {
            CityHouseGenSettings s = h.Gen;
            var rnd = new System.Random(s.Seed);
            int B = s.BaseFloor, top = B + Mathf.Max(1, s.Floors);
            Undo.RecordObject(h, "Рандом надстройки");
            h.Reindex();

            // основа
            bool any = false;
            foreach (var c in h.Cells) if (c != null && c.Y == B) { any = true; break; }
            if (!any)
                for (int x = 0; x < s.SizeX; x++) for (int z = 0; z < s.SizeZ; z++) h.Add(x, B, z, CityModuleHouse.CellKind.Room);
            foreach (var c in h.Cells) if (c != null && c.Y <= B && !c.Locked) { c.GhostParts = 0; c.GhostBits = 0; }
            h.Cells.RemoveAll(c => c != null && c.Y > B && !(s.KeepLocked && c.Locked));
            h.Reindex();

            // пятно основы и расстояние до края
            var fp = new HashSet<Vector2Int>();
            foreach (var c in h.Cells) if (c != null && c.Y == B) fp.Add(new Vector2Int(c.X, c.Z));
            var dist = new Dictionary<Vector2Int, int>();
            var q = new Queue<Vector2Int>();
            foreach (var p in fp)
                for (int d = 0; d < 4; d++)
                    if (!fp.Contains(p + Dir[d])) { dist[p] = 0; q.Enqueue(p); break; }
            while (q.Count > 0)
            {
                var p = q.Dequeue();
                for (int d = 0; d < 4; d++)
                {
                    var n = p + Dir[d];
                    if (fp.Contains(n) && !dist.ContainsKey(n)) { dist[n] = dist[p] + 1; q.Enqueue(n); }
                }
            }
            int Dist(Vector2Int p) => dist.TryGetValue(p, out int v) ? v : 99;
            int ring = Mathf.Max(1, s.Ring);

            var edge = new List<Vector2Int>(); var corners = new List<Vector2Int>();
            foreach (var p in fp)
            {
                if (Dist(p) != 0) continue;
                edge.Add(p);
                int miss = 0; for (int d = 0; d < 4; d++) if (!fp.Contains(p + Dir[d])) miss++;
                if (miss >= 2) corners.Add(p);
            }
            Shuffle(edge, rnd); Shuffle(corners, rnd);

            // куски надстройки вдоль края: высота по клеткам
            var hgt = new Dictionary<Vector2Int, int>();
            int target = Mathf.RoundToInt(edge.Count * s.EdgeFill), covered = 0, ci = 0;
            for (int tries = 0; tries < 300 && covered < target && edge.Count > 0; tries++)
            {
                Vector2Int seed = ci < corners.Count && rnd.NextDouble() < 0.6 ? corners[ci++] : edge[rnd.Next(edge.Count)];
                if (hgt.ContainsKey(seed) && rnd.NextDouble() < 0.7) continue;
                int inward = -1, best = -1;
                for (int d = 0; d < 4; d++) { var n = seed + Dir[d]; if (fp.Contains(n) && Dist(n) > best) { best = Dist(n); inward = d; } }
                var along = new List<int>();
                for (int d = 0; d < 4; d++)
                {
                    if (inward >= 0 && (d / 2 == inward / 2)) continue;
                    if (fp.Contains(seed + Dir[d]) && Dist(seed + Dir[d]) == 0) along.Add(d);
                }
                int ad = along.Count > 0 ? along[rnd.Next(along.Count)] : rnd.Next(4);
                int len = rnd.Next(2, 6), depth = rnd.Next(1, ring + 1);
                int H = Mathf.Clamp(Mathf.RoundToInt(s.Floors * (0.35f + 0.65f * (float)rnd.NextDouble())), 1, s.Floors);
                for (int k = 0; k < len; k++)
                {
                    var p = seed + Dir[ad] * k;
                    if (!fp.Contains(p)) break;
                    int hk = H;
                    if ((k == 0 || k == len - 1) && rnd.NextDouble() < s.Taper) hk--;
                    if (rnd.NextDouble() < s.Taper * 0.3) hk--;
                    for (int dd = 0; dd < depth; dd++)
                    {
                        var pp = inward >= 0 ? p + Dir[inward] * dd : p;
                        if (!fp.Contains(pp) || Dist(pp) >= ring) break;
                        int hq = Mathf.Max(1, hk - (dd > 0 && rnd.NextDouble() < 0.5 ? 1 : 0));
                        if (!hgt.ContainsKey(pp) && Dist(pp) == 0) covered++;
                        hgt[pp] = Mathf.Max(hgt.TryGetValue(pp, out int was) ? was : 0, hq);
                    }
                }
            }

            // ставим модули надстройки
            var partial = new List<CityModuleHouse.Cell>();
            var tops = new List<CityModuleHouse.Cell>();
            foreach (var kv in hgt)
            {
                int H = kv.Value;
                for (int k = 1; k <= H; k++)
                {
                    bool isTop = k == H;
                    CityModuleHouse.CellKind kind;
                    if (rnd.NextDouble() < s.Whole) kind = rnd.NextDouble() < 0.6 ? CityModuleHouse.CellKind.Room : CityModuleHouse.CellKind.Deck;
                    else kind = isTop && rnd.NextDouble() < 0.5 ? CityModuleHouse.CellKind.Columns : CityModuleHouse.CellKind.Frame;
                    var c = Put(h, kv.Key.x, B + k, kv.Key.y, kind);
                    if (c == null) break;
                    if (kind == CityModuleHouse.CellKind.Frame || kind == CityModuleHouse.CellKind.Columns) partial.Add(c);
                    if (isTop) tops.Add(c);
                    if (kind == CityModuleHouse.CellKind.Columns) break;                      // на голых колоннах ничего не стоит
                }
            }
            // торчащие колонны
            foreach (var p in edge)
                if (!hgt.ContainsKey(p) && rnd.NextDouble() < s.LoneColumns)
                {
                    var c = Put(h, p.x, B + 1, p.y, CityModuleHouse.CellKind.Columns);
                    if (c != null) partial.Add(c);
                }

            // фасад комнат
            var facade = new Dictionary<int, CityModuleHouse.WallKind>();
            CityModuleHouse.WallKind Roll()
            {
                if (rnd.NextDouble() < s.Glass) return CityModuleHouse.WallKind.Glass;
                return rnd.NextDouble() < s.Blank ? CityModuleHouse.WallKind.BrickBlank : CityModuleHouse.WallKind.Brick;
            }
            foreach (var c in h.Cells)
            {
                if (c == null || c.Y <= B || c.Kind != CityModuleHouse.CellKind.Room || c.Locked) continue;
                for (int sd = 0; sd < 4; sd++)
                {
                    var n = h.Find(c.X + DX[sd], c.Y, c.Z + DZ[sd]);
                    if (n != null && n.Kind == CityModuleHouse.CellKind.Room) continue;
                    int key = c.Y * 8 + sd;
                    if (!facade.TryGetValue(key, out var w)) facade[key] = w = Roll();
                    if (rnd.NextDouble() < 0.25) w = Roll();
                    c.SetWall(sd, w);
                }
            }

            // СТРОЙКА: недостроенное — достроить
            foreach (var c in partial)
            {
                if (rnd.NextDouble() >= s.Complete) continue;
                bool hasAbove = h.Find(c.X, c.Y + 1, c.Z) != null;
                var to = hasAbove || rnd.NextDouble() < 0.6 ? CityModuleHouse.CellKind.Deck : CityModuleHouse.CellKind.Room;
                Ghost(h, c, to);
            }
            // новые модули на верхушках
            foreach (var c in tops)
            {
                if (c.Y >= top || c.Kind == CityModuleHouse.CellKind.Columns || rnd.NextDouble() >= s.GrowUp) continue;
                var n = Put(h, c.X, c.Y + 1, c.Z, rnd.NextDouble() < 0.5 ? CityModuleHouse.CellKind.Deck : CityModuleHouse.CellKind.Frame);
                if (n != null) n.GhostParts = CityModuleHouse.GhostAll;
            }
            // площадка в центре
            var inner = new List<Vector2Int>();
            foreach (var p in fp) if (Dist(p) >= ring) inner.Add(p);
            if (inner.Count > 0 && s.CenterPlot.x > 0 && s.CenterPlot.y > 0)
            {
                Vector2 mid = Vector2.zero; foreach (var p in inner) mid += p; mid /= inner.Count;
                int w = s.CenterPlot.x, d = s.CenterPlot.y;
                int sx = Mathf.RoundToInt(mid.x - (w - 1) * 0.5f) + rnd.Next(-1, 2), sz = Mathf.RoundToInt(mid.y - (d - 1) * 0.5f) + rnd.Next(-1, 2);
                for (int x = sx; x < sx + w; x++)
                    for (int z = sz; z < sz + d; z++)
                    {
                        if (!fp.Contains(new Vector2Int(x, z)) || Dist(new Vector2Int(x, z)) < ring) continue;
                        for (int k = 1; k <= s.CenterPlotFloors; k++)
                        {
                            var c = Put(h, x, B + k, z, k < s.CenterPlotFloors ? CityModuleHouse.CellKind.Deck : CityModuleHouse.CellKind.Frame);
                            if (c != null) c.GhostParts = CityModuleHouse.GhostAll;
                        }
                    }
            }

            // ИНЖЕНЕРИЯ: узлы труб по разным краям, лифт — на другом краю
            var sides = new List<int> { 0, 1, 2, 3 }; Shuffle(sides, rnd);
            int used = 0;
            for (int node = 0; node < Mathf.Clamp(s.PipeNodes, 1, 2) && used < sides.Count; node++, used++)
                PipeNode(h, s, rnd, fp, hgt, B, top, sides[used]);
            if (s.Lift && used < sides.Count) LiftAt(h, rnd, fp, B, sides[used]);

            h.Reindex();
            int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
            foreach (var p in fp) { minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minZ = Mathf.Min(minZ, p.y); maxZ = Mathf.Max(maxZ, p.y); }
            if (fp.Count > 0) { h.MapW = Mathf.Clamp(Mathf.Max(h.MapW, maxX + 1), 1, 40); h.MapD = Mathf.Clamp(Mathf.Max(h.MapD, maxZ + 1), 1, 40); }
            EditorUtility.SetDirty(h);
            CityModuleHouseEditor.RebuildAll(h);
            int ghosts = 0, above = 0;
            foreach (var c in h.Cells) if (c != null && c.Y > B) { above++; if (c.IsGhost) ghosts++; }
            Debug.Log($"[Рандом надстройки] «{h.name}» вариант {s.Seed}: основа — этаж {B}, надстройка {above} клеток, из них в чертеже стройки {ghosts}.", h);
        }

        private static CityModuleHouse.Cell Put(CityModuleHouse h, int x, int y, int z, CityModuleHouse.CellKind k)
        {
            var old = h.Find(x, y, z);
            if (old != null && old.Locked) return null;
            if (!h.CanPaint(x, y, z, k)) return null;
            return h.Add(x, y, z, k);
        }

        /// <summary>Достроить готовую клетку до типа to: призраком — только недостающее.</summary>
        private static void Ghost(CityModuleHouse h, CityModuleHouse.Cell c, CityModuleHouse.CellKind to)
        {
            var from = c.Kind;
            if (from == to || c.Locked) return;
            h.Add(c.X, c.Y, c.Z, to);
            int add = CityModuleHouse.AddedParts(from, to);
            c.GhostParts |= add != 0 ? add : CityModuleHouse.GhostAll;
        }

        /// <summary>Клетка у края основы со стороны side (наружу смотрит Dir[side]).</summary>
        private static List<Vector2Int> SideCells(HashSet<Vector2Int> fp, int side)
        {
            var l = new List<Vector2Int>();
            foreach (var p in fp) if (!fp.Contains(p + Dir[side])) l.Add(p);
            return l;
        }

        /// <summary>Узел труб: трубная комната (по высоте куска надстройки) + выход вверх + разводка по этажу 2–3 клетки вдоль края.</summary>
        private static void PipeNode(CityModuleHouse h, CityHouseGenSettings s, System.Random rnd, HashSet<Vector2Int> fp, Dictionary<Vector2Int, int> hgt, int B, int top, int side)
        {
            var cand = SideCells(fp, side);
            if (cand.Count == 0) return;
            cand.Sort((a, b) => (hgt.ContainsKey(b) ? 1 : 0).CompareTo(hgt.ContainsKey(a) ? 1 : 0));        // лучше — в надстройке
            int pick = rnd.Next(Mathf.Max(1, cand.Count / 2));
            Vector2Int p = cand[pick];
            int H = Mathf.Max(1, hgt.TryGetValue(p, out int v) ? v : 1);
            int y1 = B + H;
            for (int y = B + 1; y <= y1; y++)
            {
                var c = Put(h, p.x, y, p.y, CityModuleHouse.CellKind.Riser);
                if (c == null) { y1 = y - 1; break; }
                c.GhostParts = rnd.NextDouble() < s.GhostPipes ? 32 : 0; c.GhostBits = 0;
            }
            if (y1 < B + 1) return;
            // выход вверх
            var up = Put(h, p.x, y1 + 1, p.y, CityModuleHouse.CellKind.PipeRise);
            if (up != null && rnd.NextDouble() < s.GhostPipes) up.GhostParts |= 32;
            // разводка по этажу над основой — вдоль края
            int along = side < 2 ? (rnd.Next(2) == 0 ? 2 : 3) : rnd.Next(2);
            if (!fp.Contains(p + Dir[along])) along ^= 1;
            int len = rnd.Next(Mathf.Max(1, s.BranchLength.x), Mathf.Max(s.BranchLength.x, s.BranchLength.y) + 1);
            for (int i = 1; i <= len; i++)
            {
                var b = p + Dir[along] * i;
                if (!fp.Contains(b)) break;
                var c = Put(h, b.x, B + 1, b.y, CityModuleHouse.CellKind.PipeBranch);
                if (c == null) break;
                if (rnd.NextDouble() < s.GhostPipes) c.GhostParts |= 32;
            }
        }

        /// <summary>Одна шахта лифта у края: «Крытый лифт» на этаже над основой, клетка основы под ним — шахта.</summary>
        private static void LiftAt(CityModuleHouse h, System.Random rnd, HashSet<Vector2Int> fp, int B, int side)
        {
            var cand = SideCells(fp, side);
            Shuffle(cand, rnd);
            foreach (var p in cand)
            {
                var below = h.Find(p.x, B, p.y);
                if (below == null || below.Locked || below.HasPipes || CityModuleHouse.Utility(below.Kind)) continue;
                var here = h.Find(p.x, B + 1, p.y);
                if (here != null && (here.Locked || here.HasPipes)) continue;
                // над лифтом — ничего
                h.Cells.RemoveAll(c => c != null && c.X == p.x && c.Z == p.y && c.Y > B + 1 && !c.Locked);
                h.Reindex();
                var c2 = Put(h, p.x, B + 1, p.y, CityModuleHouse.CellKind.Lift);
                if (c2 != null) { c2.GhostParts = 0; c2.GhostBits = 0; return; }
            }
        }

        private static void Shuffle<T>(List<T> l, System.Random rnd)
        {
            for (int i = l.Count - 1; i > 0; i--) { int j = rnd.Next(i + 1); T t = l[i]; l[i] = l[j]; l[j] = t; }
        }

        // ══════════════ РУЧНОЙ: РАСКИДАТЬ ПРИЗРАКИ ПО ГОТОВОМУ ДОМУ ══════════════

        private static float Hash01(int a, int b, int c)
        {
            unchecked
            {
                uint h = (uint)(a * 73856093 ^ b * 19349663 ^ c * 83492791);
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        /// <summary>Верх дома (доля GhostShare) — в чертёж, рвано: по колонкам 2×2 своя высота, внизу недоделанные стены.</summary>
        public static void RollGhosts(CityModuleHouse h)
        {
            CityHouseGenSettings s = h.Gen;
            h.Reindex();
            h.FloorRange(out int lo, out int hi);
            var list = new List<CityModuleHouse.Cell>();
            foreach (var c in h.Cells) if (c != null && !c.Locked) list.Add(c);
            if (list.Count == 0) return;
            int seed = s.Seed;
            float Score(CityModuleHouse.Cell c)
            {
                float hgt = hi > lo ? (c.Y - lo) / (float)(hi - lo) : 0f;
                float block = Hash01(seed, c.X >> 1, c.Z >> 1), fine = Hash01(seed + 1, c.X, c.Z);
                return hgt + ((block * 0.65f + fine * 0.35f) - 0.5f) * (0.25f + s.Ragged * 0.6f);
            }
            list.Sort((a, b) => Score(b).CompareTo(Score(a)));
            int n = Mathf.RoundToInt(list.Count * Mathf.Clamp01(s.GhostShare));

            Undo.RecordObject(h, "Стройка на доме");
            foreach (var c in h.Cells) if (c != null && !c.Locked) { c.GhostParts = 0; c.GhostBits = 0; }
            for (int i = 0; i < n; i++) list[i].GhostParts = CityModuleHouse.GhostAll;
            for (int y = lo; y <= hi; y++)
                foreach (var c in h.Cells)
                {
                    if (c == null || c.Y != y || (c.GhostParts & 15) == 0) continue;
                    var up = h.Find(c.X, c.Y + 1, c.Z);
                    if (up != null && !up.Locked) up.GhostParts = CityModuleHouse.GhostAll;
                }
            var rnd = new System.Random(seed * 7 + 3);
            foreach (var c in h.Cells)
            {
                if (c == null || c.Locked) continue;
                var up = h.Find(c.X, c.Y + 1, c.Z);
                var down = h.Find(c.X, c.Y - 1, c.Z);
                if (c.GhostParts == 0 && up != null && up.IsGhost && CityModuleHouse.HasSlab(c.Kind) && rnd.NextDouble() < s.Ragged * 0.5)
                    c.GhostParts = 8 | 16 | 32;
                else if (c.GhostParts == CityModuleHouse.GhostAll && (down == null || !down.IsGhost) && rnd.NextDouble() < s.Ragged * 0.35)
                    c.GhostParts &= ~1;
            }
            EditorUtility.SetDirty(h);
            CityModuleHouseEditor.RebuildAll(h);
            int g = 0; foreach (var c in h.Cells) if (c != null && c.IsGhost) g++;
            Debug.Log($"[Стройка на доме] «{h.name}»: в чертеже {g} клеток из {h.Cells.Count} (вариант {seed}).", h);
        }

        public static void ClearGhosts(CityModuleHouse h)
        {
            Undo.RecordObject(h, "Снять призраки");
            int n = 0;
            foreach (var c in h.Cells) if (c != null && c.IsGhost && !c.Locked) { c.GhostParts = 0; c.GhostBits = 0; n++; }
            EditorUtility.SetDirty(h);
            if (n > 0) CityModuleHouseEditor.RebuildAll(h);
        }
    }
}
