using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// ЯЩИК С ИНСТРУМЕНТАМИ (v110) — общие инструменты бригад. Стоит у складов и бытовок, вид — у всех одинаковый (обычный объект сцены).
    /// Кот, которому нужен большой инструмент (кувалда, сварка, гвоздезабивной пистолет, дрель, лом), идёт к ближайшему ящику,
    /// оставляет свой большой и берёт нужный. Малые (молоток, ключ, рулетка, мастерок) — у каждого на поясе.
    /// Tools пусто — в ящике всё.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CCToolBox : MonoBehaviour
    {
        [Tooltip("Что есть в ящике (пусто — всё)")]
        public List<CCTool> Tools = new List<CCTool>();
        [Tooltip("Показать на ящике пару инструментов")]
        public bool ShowTools = true;

        public static readonly List<CCToolBox> All = new List<CCToolBox>();
        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        public bool Has(CCTool t) => t != CCTool.None && (Tools == null || Tools.Count == 0 || Tools.Contains(t));

        /// <summary>Куда встаёт кот, чтобы взять инструмент.</summary>
        public Vector3 ApproachPoint(Vector3 from)
        {
            Vector3 d = Vector3.ProjectOnPlane(from - transform.position, Vector3.up);
            if (d.sqrMagnitude < 0.01f) d = transform.forward;
            return transform.position + d.normalized * 0.9f;
        }

        public static CCToolBox Nearest(CCTool t, Vector3 p, float maxDist = 80f)
        {
            CCToolBox best = null; float bd = maxDist * maxDist;
            foreach (CCToolBox b in All)
            {
                if (b == null || !b.Has(t)) continue;
                float d = (b.transform.position - p).sqrMagnitude;
                if (d < bd) { bd = d; best = b; }
            }
            return best;
        }

        private void Start()
        {
            // вид: ящик с крышкой (если своей модели нет) и пара инструментов сверху
            if (GetComponentInChildren<Renderer>() == null)
            {
                Color red = new Color(0.8f, 0.12f, 0.08f), dark = new Color(0.15f, 0.15f, 0.17f);
                CCToolKit.Block(transform, PrimitiveType.Cube, new Vector3(0f, 0.2f, 0f), new Vector3(0.9f, 0.4f, 0.45f), red);
                CCToolKit.Block(transform, PrimitiveType.Cube, new Vector3(0f, 0.42f, 0f), new Vector3(0.92f, 0.05f, 0.47f), dark);
                CCToolKit.Block(transform, PrimitiveType.Cube, new Vector3(0f, 0.48f, 0f), new Vector3(0.3f, 0.06f, 0.04f), dark);
            }
            if (!ShowTools) return;
            CCTool[] show = { CCTool.Sledge, CCTool.Welder, CCTool.NailGun, CCTool.Drill };
            for (int i = 0; i < show.Length; i++)
            {
                if (!Has(show[i])) continue;
                GameObject g = CCToolKit.Make(show[i], transform, out _, out _);
                if (g == null) continue;
                g.transform.localPosition = new Vector3(-0.3f + i * 0.2f, 0.46f, 0f);
                g.transform.localRotation = Quaternion.Euler(90f, 90f, 0f);
            }
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.9f, 0.2f, 0.1f, 0.8f);
            Gizmos.DrawWireCube(transform.position + Vector3.up * 0.25f, new Vector3(0.9f, 0.5f, 0.45f));
        }
    }
}
