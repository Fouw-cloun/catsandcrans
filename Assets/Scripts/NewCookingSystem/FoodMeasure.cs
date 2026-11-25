using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v30: ЕДИНАЯ МЕРКА — «что видишь, то и получаешь». Одна порция = Portion Liters литров объёма НА ЭКРАНЕ
    /// (при масштабе мира 4). Мясо (мясорубка, мульчер, весы), мякиш из буханки — считаются по ней.
    /// Подобрано по овощам: луковица (≈150 л) = 6 долек, кочан (≈420 л) ≈ 10–12, свёкла ≈ 3–6 — как и было.
    /// Ведро = 20 порций ≈ 500 л, мастерок = 2 порции ≈ 50 л.
    /// </summary>
    public static class FoodMeasure
    {
        /// <summary>Литров на порцию при масштабе мира 4.</summary>
        public const float PortionLiters = 25f;

        /// <summary>Объём одной порции, м³ (с учётом масштаба мира).</summary>
        public static float PortionM3
        {
            get
            {
                float s = Mathf.Max(0.25f, MeatCutSettings.WorldScale) / 4f;
                return PortionLiters * 0.001f * s * s * s;
            }
        }

        /// <summary>Объём габаритов мешей (м³) — каждый меш в своих осях (поворот не влияет).</summary>
        public static float MeshVolume(Transform root, bool onlyEnabled = true)
        {
            float vol = 0f;
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Renderer r = mf.GetComponent<Renderer>();
                if (r == null || (onlyEnabled && (!r.enabled || !mf.gameObject.activeInHierarchy))) continue;
                Vector3 sz = mf.sharedMesh.bounds.size, ls = mf.transform.lossyScale;
                vol += Mathf.Abs(sz.x * ls.x * sz.y * ls.y * sz.z * ls.z);
            }
            return vol;
        }

        /// <summary>Порций в предмете: объём × fill (предмет не коробка — ~60% габарита) / порция.</summary>
        public static float Portions(Transform root, float fill = 0.6f) => MeshVolume(root) * fill / PortionM3;

        /// <summary>Порций в целом куске (овощ, хлеб) по мерке, чётно, не меньше его Count.</summary>
        /// <summary>v33e: целая луковица — ровно 4 порции (2 мастерка) при любом размере модели и любом способе (мульчер, измельчитель).</summary>
        public const int OnionPortions = 4;
        /// <summary>v33e: мякиш из буханки — ровно 8 порций (4 мастерка), из батона / багета — 6.</summary>
        public const int LoafCrumb = 8, BaguetteCrumb = 6;
        /// <summary>v46: целая картофелина — ровно 6 порций (3 мастерка) при любом размере модели (пюре: 2 картофелины = 1 лопата пюре).</summary>
        public const int PotatoPortions = 6;

        /// <summary>v46: целая картофелина (не долька, не кубик) — по объёму модели.</summary>
        public static bool IsWholePotato(FoodPiece p)
        {
            if (p == null || p.Def == null || p.Def.Title == null) return false;
            return p.Def.Title.ToLowerInvariant().StartsWith("картоф") && Portions(p.transform) >= 1.5f;
        }

        public static int PiecePortions(FoodPiece p)
        {
            if (p == null) return 0;
            string t = p.Def != null && p.Def.Title != null ? p.Def.Title.ToLowerInvariant() : "";
            if (t.StartsWith("лук") && p.Count <= 1 && Portions(p.transform) >= 1.5f) return OnionPortions;   // целая луковица (долька — 1)
            if (t.StartsWith("картоф") && Portions(p.transform) >= 1.5f) return PotatoPortions;            // v46: целая картофелина
            float v = Portions(p.transform);
            if (v < 1.5f) return Mathf.Max(1, p.Count);                       // долька, зубчик — как есть
            int even = Mathf.Max(2, Mathf.RoundToInt(v * 0.5f) * 2);
            return Mathf.Max(p.Count, even);
        }
    }
}
