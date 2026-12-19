using System;
using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// НАБОР ИНСТРУМЕНТОВ КОТОВ (v110). Ассет Resources/CatCooksCrew/CrewTools.asset — собирает меню
    /// «CatCooks/Бригады/9. Инструменты котов из папки»: берёт префабы инструментов из твоей папки, делает дубли «только вид»
    /// (без скриптов, коллайдеров, физики и сети) и угадывает по имени, что это (молоток, кувалда, сварка…).
    /// Нет ассета или нужного инструмента — кот держит простой муляж из блоков.
    /// Стремянку тоже можно положить моделью (Ladder) — иначе она из блоков.
    /// </summary>
    [CreateAssetMenu(menuName = "CatCooks/Бригады/Набор инструментов котов", fileName = "CrewTools")]
    public sealed class CCToolKit : ScriptableObject
    {
        [Serializable]
        public sealed class Entry
        {
            public CCTool Tool;
            [Tooltip("Модель инструмента (дубль «только вид»)")]
            public GameObject Prefab;
            [Tooltip("Где в лапе: сдвиг, м")]
            public Vector3 HoldPos = new Vector3(0f, 0f, 0.05f);
            [Tooltip("Поворот в лапе, градусы")]
            public Vector3 HoldEuler = Vector3.zero;
            [Tooltip("Размер в мире (1 — как модель)")]
            [Min(0.01f)] public float Scale = 1f;
            [Tooltip("v112: вторая часть — сварочный аппарат у сварки, коробка гвоздей у пистолета. Кот носит её в другой лапе, работая — ставит рядом")]
            public GameObject Box;
            [Tooltip("Где коробка в другой лапе: сдвиг, м")]
            public Vector3 BoxHoldPos = new Vector3(0f, -0.3f, 0f);
            [Tooltip("Поворот коробки в лапе, градусы")]
            public Vector3 BoxHoldEuler = Vector3.zero;
        }

        public List<Entry> Tools = new List<Entry>();
        [Tooltip("Модель стремянки (необязательно), стоящая: низ — в нуле, высота — по Y")]
        public GameObject Ladder;
        [Tooltip("v159: визуальная копия ножничного подъёмника (ScissorLift_Workshop, без скриптов и коллайдеров)")]
        public GameObject ScissorLift;

        private static CCToolKit s_kit;
        private static bool s_looked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { s_kit = null; s_looked = false; }

        public static CCToolKit Active
        {
            get
            {
                if (!s_looked) { s_looked = true; s_kit = Resources.Load<CCToolKit>("CatCooksCrew/CrewTools"); }
                return s_kit;
            }
        }

        /// <summary>Запись набора по инструменту (даже без модели — может быть только коробка).</summary>
        public Entry FindEntry(CCTool t)
        {
            foreach (Entry e in Tools) if (e != null && e.Tool == t) return e;
            return null;
        }

        public Entry Find(CCTool t)
        {
            foreach (Entry e in Tools) if (e != null && e.Tool == t && e.Prefab != null) return e;
            return null;
        }

        /// <summary>v112: коробка инструмента (сварочный аппарат, коробка гвоздей): модель из набора или муляж. null — коробки нет.</summary>
        public static GameObject MakeBox(CCTool t, Transform parent, out Vector3 holdPos, out Quaternion holdRot)
        {
            holdPos = new Vector3(0f, -0.3f, 0f); holdRot = Quaternion.identity;
            if (!CCCrew.HasBox(t)) return null;
            CCToolKit kit = Active;
            Entry e = kit != null ? kit.FindEntry(t) : null;
            GameObject g;
            if (e != null && e.Box != null)
            {
                g = UnityEngine.Object.Instantiate(e.Box, parent, false);
                foreach (Collider c in g.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.Destroy(c);
                foreach (Rigidbody rb in g.GetComponentsInChildren<Rigidbody>(true)) UnityEngine.Object.Destroy(rb);
                holdPos = e.BoxHoldPos; holdRot = Quaternion.Euler(e.BoxHoldEuler);
                WorldScale(g.transform, 1f);
            }
            else
            {
                var root = new GameObject("Коробка").transform;
                root.SetParent(parent, false);
                if (t == CCTool.Welder)
                {
                    Color body = new Color(0.25f, 0.27f, 0.3f), face = new Color(0.9f, 0.55f, 0.1f), dark = new Color(0.1f, 0.1f, 0.12f);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.13f, 0f), new Vector3(0.22f, 0.26f, 0.36f), body);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.15f, 0.182f), new Vector3(0.18f, 0.18f, 0.01f), face);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.29f, 0f), new Vector3(0.03f, 0.03f, 0.22f), dark);
                }
                else
                {
                    Color card = new Color(0.72f, 0.55f, 0.32f), tape = new Color(0.85f, 0.2f, 0.15f);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.06f, 0f), new Vector3(0.2f, 0.12f, 0.14f), card);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.121f, 0f), new Vector3(0.2f, 0.004f, 0.04f), tape);
                }
                g = root.gameObject;
                WorldScale(g.transform, 1f);
            }
            g.name = "Коробка: " + CCCrew.BoxName(t);
            return g;
        }

        /// <summary>Сделать инструмент (в лапу или на землю). Модель из набора или муляж из блоков.</summary>
        public static GameObject Make(CCTool t, Transform parent, out Vector3 holdPos, out Quaternion holdRot)
        {
            holdPos = new Vector3(0f, 0f, 0.05f); holdRot = Quaternion.identity;
            if (t == CCTool.None) return null;
            CCToolKit kit = Active;
            Entry e = kit != null ? kit.Find(t) : null;
            GameObject g;
            if (e != null)
            {
                g = UnityEngine.Object.Instantiate(e.Prefab, parent, false);
                foreach (Collider c in g.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.Destroy(c);
                foreach (Rigidbody rb in g.GetComponentsInChildren<Rigidbody>(true)) UnityEngine.Object.Destroy(rb);
                holdPos = e.HoldPos; holdRot = Quaternion.Euler(e.HoldEuler);
                WorldScale(g.transform, e.Scale);
            }
            else
            {
                g = Dummy(t, parent);
                WorldScale(g.transform, 1f);
            }
            g.name = "Инструмент: " + CCCrew.ToolName(t);
            return g;
        }

        private static void WorldScale(Transform t, float s)
        {
            Vector3 ps = t.parent != null ? t.parent.lossyScale : Vector3.one;
            Vector3 own = t.localScale;
            t.localScale = new Vector3(own.x * s / Mathf.Max(1e-4f, ps.x), own.y * s / Mathf.Max(1e-4f, ps.y), own.z * s / Mathf.Max(1e-4f, ps.z));
        }

        // ───────── муляжи из блоков ─────────

        private static readonly Dictionary<Color, Material> s_mats = new Dictionary<Color, Material>();

        internal static Material Mat(Color c)
        {
            if (s_mats.TryGetValue(c, out Material m) && m != null) return m;
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m = new Material(tmp.GetComponent<Renderer>().sharedMaterial) { color = c };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            UnityEngine.Object.Destroy(tmp);
            s_mats[c] = m;
            return m;
        }

        internal static Transform Block(Transform parent, PrimitiveType type, Vector3 pos, Vector3 size, Color c, Vector3 euler = default)
        {
            var g = GameObject.CreatePrimitive(type);
            UnityEngine.Object.Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localRotation = Quaternion.Euler(euler);
            g.transform.localScale = size;
            g.GetComponent<Renderer>().sharedMaterial = Mat(c);
            return g.transform;
        }

        private static GameObject Dummy(CCTool t, Transform parent)
        {
            var root = new GameObject("Инструмент").transform;
            root.SetParent(parent, false);
            Color wood = new Color(0.62f, 0.42f, 0.22f), steel = new Color(0.55f, 0.57f, 0.6f), dark = new Color(0.15f, 0.15f, 0.17f);
            Color yellow = new Color(1f, 0.75f, 0.1f), red = new Color(0.85f, 0.15f, 0.1f);
            switch (t)
            {
                case CCTool.Hammer:
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.12f, 0f), new Vector3(0.025f, 0.26f, 0.025f), wood);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.26f, 0f), new Vector3(0.05f, 0.05f, 0.12f), steel); break;
                case CCTool.Sledge:
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.3f, 0f), new Vector3(0.035f, 0.62f, 0.035f), wood);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.62f, 0f), new Vector3(0.1f, 0.1f, 0.22f), dark); break;
                case CCTool.Wrench:
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.11f, 0f), new Vector3(0.03f, 0.22f, 0.012f), steel);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.23f, 0f), new Vector3(0.07f, 0.04f, 0.014f), steel); break;
                case CCTool.Tape:
                    Block(root, PrimitiveType.Cube, Vector3.zero, new Vector3(0.07f, 0.07f, 0.035f), yellow);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, -0.02f, 0.09f), new Vector3(0.025f, 0.004f, 0.18f), yellow); break;
                case CCTool.Trowel:
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.06f, 0f), new Vector3(0.025f, 0.12f, 0.025f), wood);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.15f, 0.06f), new Vector3(0.1f, 0.008f, 0.16f), steel); break;
                case CCTool.Welder:                                                    // ручка-держак (аппарат — отдельной коробкой)
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.08f, 0f), new Vector3(0.035f, 0.16f, 0.035f), dark);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.17f, 0.05f), new Vector3(0.02f, 0.02f, 0.12f), steel); break;
                case CCTool.Grinder:
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.1f, 0f), new Vector3(0.05f, 0.05f, 0.22f), new Color(0.1f, 0.45f, 0.35f));
                    Block(root, PrimitiveType.Cylinder, new Vector3(0f, 0.07f, 0.11f), new Vector3(0.11f, 0.004f, 0.11f), steel); break;
                case CCTool.NailGun:
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.04f, 0f), new Vector3(0.04f, 0.12f, 0.05f), dark);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.12f, 0.06f), new Vector3(0.06f, 0.08f, 0.2f), red); break;
                case CCTool.Drill:
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.04f, 0f), new Vector3(0.04f, 0.11f, 0.05f), dark);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.12f, 0.04f), new Vector3(0.06f, 0.07f, 0.15f), yellow);
                    Block(root, PrimitiveType.Cylinder, new Vector3(0f, 0.12f, 0.16f), new Vector3(0.012f, 0.05f, 0.012f), steel, new Vector3(90f, 0f, 0f)); break;
                case CCTool.Crowbar:
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.25f, 0f), new Vector3(0.025f, 0.55f, 0.025f), red);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.52f, 0.04f), new Vector3(0.025f, 0.025f, 0.1f), red); break;
                // v150: новые бригады
                case CCTool.Shovel:
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.35f, 0f), new Vector3(0.03f, 0.8f, 0.03f), wood);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.76f, 0f), new Vector3(0.12f, 0.03f, 0.03f), dark);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, -0.13f, 0.02f), new Vector3(0.22f, 0.28f, 0.012f), steel, new Vector3(12f, 0f, 0f)); break;
                case CCTool.Broom:
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.4f, 0f), new Vector3(0.025f, 0.95f, 0.025f), wood);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, -0.1f, 0f), new Vector3(0.32f, 0.06f, 0.07f), new Color(0.2f, 0.45f, 0.85f));
                    Block(root, PrimitiveType.Cube, new Vector3(0f, -0.16f, 0f), new Vector3(0.3f, 0.08f, 0.05f), yellow); break;
                case CCTool.Hose:
                    Block(root, PrimitiveType.Cylinder, new Vector3(0f, 0.1f, 0.05f), new Vector3(0.11f, 0.22f, 0.11f), dark, new Vector3(70f, 0f, 0f));
                    Block(root, PrimitiveType.Cylinder, new Vector3(0f, 0.18f, 0.28f), new Vector3(0.09f, 0.05f, 0.09f), steel, new Vector3(70f, 0f, 0f)); break;
                case CCTool.Vibrator:
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.05f, 0f), new Vector3(0.12f, 0.1f, 0.16f), yellow);
                    Block(root, PrimitiveType.Cylinder, new Vector3(0f, -0.3f, 0.1f), new Vector3(0.04f, 0.32f, 0.04f), dark);
                    Block(root, PrimitiveType.Cylinder, new Vector3(0f, -0.65f, 0.1f), new Vector3(0.06f, 0.08f, 0.06f), steel); break;
                case CCTool.Float:
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.5f, 0f), new Vector3(0.025f, 1.2f, 0.025f), steel);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, -0.1f, 0.05f), new Vector3(0.5f, 0.015f, 0.14f), steel, new Vector3(10f, 0f, 0f)); break;
                case CCTool.Jackhammer:
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.2f, 0f), new Vector3(0.12f, 0.36f, 0.12f), red);
                    Block(root, PrimitiveType.Cube, new Vector3(0f, 0.42f, 0f), new Vector3(0.38f, 0.04f, 0.04f), dark);
                    Block(root, PrimitiveType.Cylinder, new Vector3(0f, -0.15f, 0f), new Vector3(0.03f, 0.2f, 0.03f), steel); break;
            }
            return root.gameObject;
        }
    }
}
