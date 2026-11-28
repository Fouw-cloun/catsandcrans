using System.Collections.Generic;
using CatCooks.Level;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// ПОЛНОРАЗМЕРНЫЕ ДЕТАЛИ (v108). Груз на складах, на крюке крана и в лапах котов — настоящие детали модулей дома
    /// в натуральную величину: металл — балка из модуля каркаса, плиты — плита перекрытия, стекло и кирпич — стеновые панели.
    /// Шаблоны берутся из модулей дома (Bulk / Glass / Brick Module у CityModuleHouse) с его масштабом — у всех игроков одинаково.
    /// Лежат «плашмя»: длинная сторона — вперёд (Z), тонкая — вверх (Y), центр — в нуле. Трубы — пока муляж.
    /// Нет дома или модулей — остаются цветные муляжи.
    /// </summary>
    public static class CCPartProps
    {
        private static readonly Dictionary<CCCargo, GameObject> _tpl = new Dictionary<CCCargo, GameObject>();
        private static readonly Dictionary<CCCargo, Vector3> _size = new Dictionary<CCCargo, Vector3>();
        private static bool _built;
        private static Transform _root;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { _tpl.Clear(); _size.Clear(); _built = false; _root = null; }

        public static bool TryMake(CCCargo c, Transform parent, string name, out GameObject g)
        {
            g = null;
            Ensure();
            if (!_tpl.TryGetValue(c, out GameObject t) || t == null) return false;
            g = Object.Instantiate(t, parent, false);
            g.name = name;
            g.transform.localPosition = Vector3.zero;
            g.transform.localRotation = Quaternion.identity;
            g.transform.localScale = Vector3.one;
            if (parent != null)                                                    // натуральная величина, как бы ни был масштабирован родитель
            {
                Vector3 ls = parent.lossyScale;
                g.transform.localScale = new Vector3(1f / Mathf.Max(1e-4f, ls.x), 1f / Mathf.Max(1e-4f, ls.y), 1f / Mathf.Max(1e-4f, ls.z));
            }
            return true;
        }

        public static bool TrySize(CCCargo c, out Vector3 size)
        {
            Ensure();
            return _size.TryGetValue(c, out size);
        }

        public static bool Has(CCCargo c) { Ensure(); return _tpl.ContainsKey(c) && _tpl[c] != null; }

        private static void Ensure()
        {
            if (_built && (_root != null || _tpl.Count == 0)) return;
            if (!Application.isPlaying) return;
            _built = true;
            _tpl.Clear(); _size.Clear();
            CityModuleHouse h = null;
            foreach (CCHouseBuild b in CCHouseBuild.All) if (b != null && b.House != null) { h = b.House; break; }
            if (h == null) h = Object.FindFirstObjectByType<CityModuleHouse>();
            if (h == null) return;

            _root = new GameObject("Детали в натуральную величину (шаблоны)").transform;
            _root.gameObject.SetActive(false);

            // 1) из чертежа: настоящие детали этого дома (одна балка, одна плита, одна стена стекло/кирпич)
            foreach (CCHouseBuild b in CCHouseBuild.All)
            {
                if (b == null || b.House != h) continue;
                foreach (CCHouseBuild.Piece p in b.PiecesNow)
                {
                    CCCargo c = p.Part == CCPartKind.Beams ? CCCargo.Steel : p.Part == CCPartKind.Slab ? CCCargo.Slab :
                                p.Part == CCPartKind.WallGlass ? CCCargo.Glass : CCCargo.None;          // кирпич — лёгкий, носят россыпью (v110)
                    if (c == CCCargo.None || _tpl.ContainsKey(c)) continue;
                    if (c == CCCargo.Steel && (p.Elem < 0 || p.Elem > 4)) continue;           // одна балка, не вся стадия
                    Renderer[] rs = CCHouseBuild.RenderersOf(p);
                    if (rs.Length == 0) continue;
                    var pivot = new GameObject("Детали").transform;
                    pivot.SetParent(_root, false);
                    for (int i = 0; i < rs.Length; i++)
                    {
                        Renderer r = rs[i];
                        var mf = r != null ? r.GetComponent<MeshFilter>() : null;
                        if (mf == null || mf.sharedMesh == null) continue;
                        var g = new GameObject(r.name, typeof(MeshFilter), typeof(MeshRenderer));
                        g.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                        g.transform.localScale = r.transform.lossyScale;
                        g.transform.SetParent(pivot, true);
                        g.GetComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                        Material[] mats = CCHouseBuild.MaterialsOf(p, i);
                        g.GetComponent<MeshRenderer>().sharedMaterials = mats != null && mats.Length > 0 ? mats : r.sharedMaterials;
                    }
                    if (pivot.childCount == 0) { Object.Destroy(pivot.gameObject); continue; }
                    Keep(c, c == CCCargo.Steel ? "Балка" : c == CCCargo.Slab ? "Плита" : c == CCCargo.Glass ? "Стеклянная панель" : "Кирпичная панель", pivot);
                }
            }
            // 2) нет в чертеже — металл и плита из модуля каркаса (стены из модулей не берём: там целая комната)
            if (h.BulkModule != null && (!_tpl.ContainsKey(CCCargo.Steel) || !_tpl.ContainsKey(CCCargo.Slab)))
            {
                float sc = h.ModuleScale * Mathf.Abs(h.transform.lossyScale.x);
                GameObject bulk = Spawn(h.BulkModule, sc);
                Renderer beam = Largest(bulk, "horizontal"), slab = Largest(bulk, "beton");
                if (beam != null && !_tpl.ContainsKey(CCCargo.Steel)) Keep(CCCargo.Steel, "Балка", beam.transform);
                if (slab != null && !_tpl.ContainsKey(CCCargo.Slab)) Keep(CCCargo.Slab, "Плита", slab.transform);
                Object.Destroy(bulk);
            }
        }

        /// <summary>
        /// Копия детали чертежа (меши и настоящие материалы) — для крюка крана: опорная точка — центр детали,
        /// повороты частей мировые (как будет стоять в доме). Без коллайдеров и скриптов.
        /// </summary>
        public static Transform ClonePiece(CCHouseBuild.Piece p, Transform parent)
        {
            var root = new GameObject("Деталь на крюке: " + p.Label).transform;
            root.SetParent(parent, false);
            root.position = p.Bounds.center;
            root.rotation = Quaternion.identity;
            Vector3 ls = root.lossyScale;
            root.localScale = new Vector3(root.localScale.x / Mathf.Max(1e-4f, ls.x), root.localScale.y / Mathf.Max(1e-4f, ls.y), root.localScale.z / Mathf.Max(1e-4f, ls.z));
            Renderer[] rs = CCHouseBuild.RenderersOf(p);
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i];
                var mf = r != null ? r.GetComponent<MeshFilter>() : null;
                if (mf == null || mf.sharedMesh == null) continue;
                var g = new GameObject(r.name, typeof(MeshFilter), typeof(MeshRenderer));
                g.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                g.transform.localScale = r.transform.lossyScale;
                g.transform.SetParent(root, true);
                g.GetComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                Material[] mats = CCHouseBuild.MaterialsOf(p, i);
                g.GetComponent<MeshRenderer>().sharedMaterials = mats != null && mats.Length > 0 ? mats : r.sharedMaterials;
            }
            return root;
        }

        private static GameObject Spawn(GameObject prefab, float scale)
        {
            GameObject g = Object.Instantiate(prefab, _root, false);
            g.transform.localPosition = Vector3.zero;
            g.transform.localRotation = Quaternion.identity;
            g.transform.localScale = Vector3.Scale(prefab.transform.localScale, Vector3.one * scale);
            return g;
        }

        private static Renderer Largest(GameObject g, string part)
        {
            Renderer best = null; float bv = -1f;
            foreach (Renderer r in g.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.gameObject.name.ToLowerInvariant().Contains(part)) continue;
                Vector3 s = BoundsOf(r.transform).size;
                float v = s.x * s.y + s.y * s.z + s.x * s.z;
                if (v > bv) { bv = v; best = r; }
            }
            return best;
        }

        /// <summary>Границы по мешам (шаблоны выключены — у выключенных рендеров bounds пустые).</summary>
        private static Bounds BoundsOf(Transform t)
        {
            bool any = false; Bounds b = new Bounds(t.position, Vector3.zero);
            foreach (MeshFilter mf in t.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds m = mf.sharedMesh.bounds;
                Matrix4x4 w = mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = m.center + Vector3.Scale(m.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 p = w.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            return b;
        }

        /// <summary>Сделать шаблон: деталь — в контейнер, положить плашмя (тонкая сторона вверх, длинная вперёд), центр в ноль, без физики и скриптов.</summary>
        private static void Keep(CCCargo c, string name, Transform part)
        {
            var box = new GameObject(name).transform;
            box.SetParent(_root, false);
            var pivot = new GameObject("Деталь").transform;
            pivot.SetParent(box, false);
            part.SetParent(pivot, true);

            Bounds b = BoundsOf(pivot);
            Vector3 s = b.size;
            // тонкая сторона → вверх
            if (s.x <= s.y && s.x <= s.z) pivot.localRotation = Quaternion.Euler(0f, 0f, 90f) * pivot.localRotation;
            else if (s.z <= s.y && s.z <= s.x) pivot.localRotation = Quaternion.Euler(90f, 0f, 0f) * pivot.localRotation;
            b = BoundsOf(pivot); s = b.size;
            // длинная → вперёд
            if (s.x > s.z) pivot.localRotation = Quaternion.Euler(0f, 90f, 0f) * pivot.localRotation;
            b = BoundsOf(pivot);
            pivot.position -= b.center;                                             // центр — в ноль контейнера
            b = BoundsOf(pivot);

            foreach (MonoBehaviour mb in box.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(mb);
            foreach (Collider col in box.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
            foreach (Rigidbody rb in box.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(rb);
            _tpl[c] = box.gameObject;
            _size[c] = b.size;
        }
    }
}
