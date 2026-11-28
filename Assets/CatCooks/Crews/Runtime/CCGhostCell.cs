using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CatCooks.Crews
{
    /// <summary>
    /// ПРИЗРАК-КЛЕТКА (v98). Вешается сборщиком дома (CityModuleHouseEditor) на клетку «C_x_этаж_z», у которой в карте
    /// отмечены части-призраки (Cell.GhostParts). Эти части сразу выглядят чертежом (голубой призрак, без коллайдеров),
    /// а настоящие материалы запоминаются здесь — CCHouseBuild вернёт их, когда коты построят деталь.
    /// Без стройки (CCHouseBuild) в сцене призрак так и остаётся призраком.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CCGhostCell : MonoBehaviour
    {
        [Serializable]
        public sealed class Part
        {
            public Renderer Renderer;
            public CCPieceStage Stage;
            public int Side = -1;
            [Tooltip("Элемент: колонна-угол 5–8, балка 0–4, стена 9–12; −1 — вся стадия (плита, пол, трубы)")]
            public int Elem = -1;
            public Material[] Materials;
            public ShadowCastingMode Shadow;
            public bool Enabled = true;
        }

        [Serializable]
        public sealed class Col
        {
            public Collider Collider;
            public CCPieceStage Stage;
            public int Side = -1;
            public int Elem = -1;
            public bool Enabled = true;
        }

        [Tooltip("Какие стадии — призрак (биты как у Cell.GhostParts)")]
        public int Mask;
        [Tooltip("Какие отдельные элементы — призрак (биты как у Cell.GhostBits)")]
        public int Bits;
        public List<Part> Parts = new List<Part>();
        public List<Col> Colliders = new List<Col>();

        public bool Has(CCPieceStage st) => (Mask & (1 << (int)st)) != 0;

        /// <summary>В игре чертёж не виден (даже если стройки в сцене нет): синий призрак — только в редакторе.
        /// Стройка (CCHouseBuild) сама включит деталь, когда коты её построят.</summary>
        private void Awake()
        {
            if (!Application.isPlaying) return;
            foreach (Part p in Parts) if (p.Renderer != null) p.Renderer.enabled = false;
        }

        /// <summary>Сделать части клетки призраком (настоящие материалы запоминаются). Вызывать на свежесобранной клетке.</summary>
        public static CCGhostCell Apply(GameObject cell, int mask, int bits, float half, Material ghost)
        {
            if (cell == null || (mask == 0 && bits == 0)) return null;
            CCGhostCell g = cell.GetComponent<CCGhostCell>();
            if (g != null) g.Restore(); else g = cell.AddComponent<CCGhostCell>();
            g.Mask = mask; g.Bits = bits;
            CCBuildParts.Capture(cell.transform, mask, bits, half, g.Parts, g.Colliders);
            if (g.Parts.Count == 0) { DestroyImmediate(g); return null; }
            g.ShowGhost(ghost);
            return g;
        }

        public void ShowGhost(Material ghost)
        {
            foreach (Part p in Parts)
            {
                if (p.Renderer == null) continue;
                if (ghost != null)
                {
                    var arr = new Material[Mathf.Max(1, p.Materials != null ? p.Materials.Length : 1)];
                    for (int k = 0; k < arr.Length; k++) arr[k] = ghost;
                    p.Renderer.sharedMaterials = arr;
                    p.Renderer.shadowCastingMode = ShadowCastingMode.Off;
                    p.Renderer.enabled = p.Enabled;
                }
                else p.Renderer.enabled = false;
            }
            foreach (Col c in Colliders) if (c.Collider != null) c.Collider.enabled = false;
        }

        /// <summary>Вернуть всё настоящее (как будто построено).</summary>
        public void Restore()
        {
            foreach (Part p in Parts)
            {
                if (p.Renderer == null) continue;
                if (p.Materials != null && p.Materials.Length > 0) p.Renderer.sharedMaterials = p.Materials;
                p.Renderer.shadowCastingMode = p.Shadow;
                p.Renderer.enabled = p.Enabled;
            }
            foreach (Col c in Colliders) if (c.Collider != null) c.Collider.enabled = c.Enabled;
            Parts.Clear(); Colliders.Clear();
        }

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            if (Parts.Count == 0) return;
            bool any = false; Bounds b = default;
            foreach (Part p in Parts)
            {
                if (p.Renderer == null) continue;
                if (!any) { b = p.Renderer.bounds; any = true; } else b.Encapsulate(p.Renderer.bounds);
            }
            if (!any) return;
            Gizmos.color = new Color(0.35f, 0.75f, 1f, 0.55f);
            Gizmos.DrawWireCube(b.center, b.size * 0.98f);
        }
#endif
    }

    /// <summary>Как разобрать клетку дома на детали стройки (одинаково в редакторе и в игре).</summary>
    public static class CCBuildParts
    {
        /// <summary>0 — колонна (vertical), 1 — балка (horizontal), 2 — плита/пластины. Как у сборщика дома.</summary>
        public static int PartOf(Renderer r)
        {
            string n = r.gameObject.name.ToLowerInvariant();
            if (n.Contains("vertical")) return 0;
            if (n.Contains("horizontal")) return 1;
            if (n.Contains("beton") || n.Contains("profile") || n.Contains("floor") || n.Contains("connector") || n.Contains("plate")) return 2;
            Bounds b = r.bounds;
            if (b.size.y > Mathf.Max(b.size.x, b.size.z)) return 0;
            if (b.size.y < 0.05f * Mathf.Max(b.size.x, b.size.z)) return 2;
            return 1;
        }

        public static int SideOf(string wallName)
        {
            if (wallName.EndsWith("PX")) return 0;
            if (wallName.EndsWith("NX")) return 1;
            if (wallName.EndsWith("PZ")) return 2;
            return 3;
        }

        /// <summary>Верхний ребёнок клетки, в котором лежит t (Bulk / FloorUnder / Wall_* / трубы).</summary>
        private static Transform Top(Transform cell, Transform t)
        {
            while (t != null && t.parent != cell) t = t.parent;
            return t;
        }

        /// <summary>Бит угла колонны (как Cell.CornerBit): 5 +X+Z, 6 −X+Z, 7 +X−Z, 8 −X−Z.</summary>
        public static int CornerBit(int sx, int sz) => 5 + (sx > 0 ? 0 : 1) + (sz > 0 ? 0 : 2);

        /// <summary>Стадия, сторона и элемент для рендера/коллайдера внутри клетки. false — это сама клетка, не деталь.
        /// half — полшага клетки (Pitch/2) в осях клетки: по нему колонна → угол, балка → сторона/середина.</summary>
        public static bool Classify(Transform cell, Transform t, Renderer r, float half, out CCPieceStage stage, out int side, out int elem)
        {
            stage = CCPieceStage.Services; side = -1; elem = -1;
            Transform top = Top(cell, t);
            if (top == null) return false;
            string n = top.name;
            if (n == "Bulk")
            {
                if (r == null) r = t.GetComponent<Renderer>();
                int part = r != null ? PartOf(r) : 2;
                stage = part == 0 ? CCPieceStage.Columns : part == 1 ? CCPieceStage.Beams : CCPieceStage.Slab;
                if (part < 2 && half > 0.01f)
                {
                    Vector3 lc = cell.InverseTransformPoint(r != null ? r.bounds.center : t.position);
                    float nx = lc.x / half, nz = lc.z / half;
                    if (part == 0) elem = CornerBit(nx > 0f ? 1 : -1, nz > 0f ? 1 : -1);
                    else
                    {
                        bool ex = Mathf.Abs(nx) > 0.6f, ez = Mathf.Abs(nz) > 0.6f;
                        if (ex && ez) { if (Mathf.Abs(nx) >= Mathf.Abs(nz)) ez = false; else ex = false; }
                        elem = ex ? (nx > 0f ? 0 : 1) : ez ? (nz > 0f ? 2 : 3) : 4;
                    }
                }
                return true;
            }
            if (n == "FloorUnder") { stage = CCPieceStage.Floor; return true; }
            if (n.StartsWith("Wall_")) { stage = CCPieceStage.Walls; side = SideOf(n); elem = 9 + side; return true; }
            stage = CCPieceStage.Services;
            return true;
        }

        private static bool Wanted(int mask, int bits, CCPieceStage st, int elem) =>
            (mask & (1 << (int)st)) != 0 || (elem >= 0 && (bits & (1 << elem)) != 0);

        /// <summary>Запомнить настоящие материалы/коллайдеры частей клетки: стадии из маски + отдельные элементы из bits.</summary>
        public static void Capture(Transform cell, int mask, int bits, float half, List<CCGhostCell.Part> parts, List<CCGhostCell.Col> cols)
        {
            parts.Clear(); cols.Clear();
            foreach (Renderer r in cell.GetComponentsInChildren<Renderer>(true))
            {
                if (!Classify(cell, r.transform, r, half, out CCPieceStage st, out int side, out int elem)) continue;
                if (!Wanted(mask, bits, st, elem)) continue;
                parts.Add(new CCGhostCell.Part { Renderer = r, Stage = st, Side = side, Elem = elem, Materials = r.sharedMaterials, Shadow = r.shadowCastingMode, Enabled = r.enabled });
            }
            foreach (Collider c in cell.GetComponentsInChildren<Collider>(true))
            {
                if (!Classify(cell, c.transform, null, half, out CCPieceStage st, out int side, out int elem)) continue;
                if (!Wanted(mask, bits, st, elem)) continue;
                cols.Add(new CCGhostCell.Col { Collider = c, Stage = st, Side = side, Elem = elem, Enabled = c.enabled });
            }
        }
    }
}
