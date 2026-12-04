using System.Collections.Generic;
using FishNet;
using UnityEngine;
using SH = CatCooks.Food.CookRecipeBook.Shashlik;

namespace CatCooks.Food
{
    /// <summary>
    /// v170: МАРИНАД НА КУСКАХ — только вид, у каждого игрока свой, по сети ничего.
    ///
    /// Куски мяса и кольца лука после перемешивания остаются собой (CookRecipeBook.Shashlik) и меняют продукт.
    /// Этот вид поверх их обычного материала дорисовывает маринад: влажный глянец, крапинки чёрного перца,
    /// крупинки соли. Мясо в маринаде — свежий блестящий маринад и много соли; маринованное — темнее, соль
    /// растворилась; перемаринованное — бледное и сухое; лук — светлый маринад с перцем.
    ///
    /// Ставить ничего не надо: раз в полсекунды находит куски с этими продуктами и вешает на них слой
    /// (лишний материал на рендерер — шейдер CatCooks/Shashlik Marinade Coat из папки Resources рядом).
    /// Крапинки «приклеены» к куску (в его координатах): кусок крутится — перец на месте.
    /// </summary>
    public static class ShashlikMarinadeLook
    {
        public enum Coat : byte { None = 0, MeatIn = 1, MeatMarinated = 2, MeatOver = 3, Onion = 4 }

        public const string ShaderName = "CatCooks/Shashlik Marinade Coat";
        public const string ShaderResource = "ShashlikMarinadeCoat";

        private static Shader _shader;
        private static bool _shaderTried;
        private static readonly Material[] _mats = new Material[5];

        private static ProductDef _inMar, _mar, _over, _onionMar;
        private static float _resolveAt;

        public static Shader CoatShader
        {
            get
            {
                if (_shader != null || _shaderTried) return _shader;
                _shaderTried = true;
                _shader = Resources.Load<Shader>(ShaderResource);
                if (_shader == null) _shader = Shader.Find(ShaderName);
                if (_shader == null) Debug.LogWarning($"[Шашлык] нет шейдера «{ShaderName}» (Resources/{ShaderResource}.shader) — маринад на кусках не виден");
                return _shader;
            }
        }

        public static bool IsCoat(Material m) => m != null && _shader != null && m.shader == _shader;

        /// <summary>Материал слоя маринада. null — без слоя (нет шейдера или Coat.None).</summary>
        public static Material MaterialOf(Coat c)
        {
            if (c == Coat.None) return null;
            Material m = _mats[(int)c];
            if (m != null) return m;
            Shader sh = CoatShader;
            if (sh == null) return null;
            m = new Material(sh) { name = "Маринад " + c, hideFlags = HideFlags.DontSave };
            switch (c)
            {
                case Coat.MeatIn:                    // только перемешали: свежий жидкий маринад, соль ещё крупинками
                    Set(m, new Color(0.62f, 0.30f, 0.12f, 0.22f), 0.65f, 0.50f, 0.45f, 1f);
                    break;
                case Coat.MeatMarinated:             // промариновался: темнее, пропитался, соль растворилась
                    Set(m, new Color(0.46f, 0.20f, 0.09f, 0.36f), 0.45f, 0.55f, 0.18f, 1f);
                    break;
                case Coat.MeatOver:                  // перемаринован: бледный, кислый, без блеска
                    Set(m, new Color(0.78f, 0.68f, 0.56f, 0.42f), 0.12f, 0.45f, 0.08f, 1f);
                    break;
                case Coat.Onion:                     // кольца: светлый маринад, перец налип
                    Set(m, new Color(0.80f, 0.48f, 0.30f, 0.16f), 0.75f, 0.40f, 0.22f, 1f);
                    break;
            }
            _mats[(int)c] = m;
            return m;
        }

        private static void Set(Material m, Color glaze, float shine, float pepper, float salt, float amount)
        {
            m.SetColor("_Glaze", glaze);
            m.SetFloat("_Shine", shine);
            m.SetFloat("_PepperChance", pepper);
            m.SetFloat("_SaltChance", salt);
            m.SetFloat("_Amount", amount);
        }

        private static void Resolve()
        {
            if (_inMar != null && _mar != null && _over != null && _onionMar != null) return;
            if (Time.unscaledTime < _resolveAt) return;
            _resolveAt = Time.unscaledTime + 3f;
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return;
            if (_inMar == null) _inMar = MacaronTitles.Find(db, SH.InMarinade);
            if (_mar == null) _mar = MacaronTitles.Find(db, SH.Marinated);
            if (_over == null) _over = MacaronTitles.Find(db, SH.Over);
            if (_onionMar == null) _onionMar = MacaronTitles.Find(db, SH.OnionMarinated);
        }

        /// <summary>Какой слой у продукта (по Id).</summary>
        public static Coat CoatOf(ushort product)
        {
            Resolve();
            if (product == 0) return Coat.None;
            if (_inMar != null && product == _inMar.Id) return Coat.MeatIn;
            if (_mar != null && product == _mar.Id) return Coat.MeatMarinated;
            if (_over != null && product == _over.Id) return Coat.MeatOver;
            if (_onionMar != null && product == _onionMar.Id) return Coat.Onion;
            return Coat.None;
        }

        public static bool AnyProduct { get { Resolve(); return _inMar != null || _mar != null || _over != null || _onionMar != null; } }

        /// <summary>Материалы рендерера = свои (без старого слоя) + слой маринада (или без него). Меняет, только если надо.</summary>
        public static void Apply(Renderer r, Material[] own, Material coat)
        {
            if (r == null || own == null) return;
            int n = own.Length + (coat != null ? 1 : 0);
            Material[] cur = r.sharedMaterials;
            bool same = cur.Length == n;
            for (int i = 0; same && i < own.Length; i++) same = cur[i] == own[i];
            if (same && coat != null) same = cur[n - 1] == coat;
            if (same) return;
            var mats = new Material[n];
            for (int i = 0; i < own.Length; i++) mats[i] = own[i];
            if (coat != null) mats[n - 1] = coat;
            r.sharedMaterials = mats;
        }

        /// <summary>Свои материалы рендерера — без слоя маринада.</summary>
        public static Material[] OwnOf(Material[] mats)
        {
            if (mats == null) return new Material[0];
            int k = 0;
            for (int i = 0; i < mats.Length; i++) if (!IsCoat(mats[i])) k++;
            if (k == mats.Length) return mats;
            var res = new Material[k];
            k = 0;
            for (int i = 0; i < mats.Length; i++) if (!IsCoat(mats[i])) res[k++] = mats[i];
            return res;
        }

        // ───────────────────────── сам вешается ─────────────────────────

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var go = new GameObject("Shashlik Marinade Coat (auto)") { hideFlags = HideFlags.HideAndDontSave };
            Object.DontDestroyOnLoad(go);
            go.AddComponent<Watcher>();
        }

        private sealed class Watcher : MonoBehaviour
        {
            private float _next;
            private readonly List<ShashlikMarinadeCoat> _coated = new List<ShashlikMarinadeCoat>();

            private void Update()
            {
                if (Time.unscaledTime < _next) return;
                _next = Time.unscaledTime + 0.5f;
                if (!InstanceFinder.IsClientStarted || !AnyProduct || CoatShader == null) return;

                // уже с маринадом: продукт сменился (пожарили, сняли в другое) — слой снимаем
                for (int i = _coated.Count - 1; i >= 0; i--)
                {
                    ShashlikMarinadeCoat c = _coated[i];
                    if (c == null) { _coated.RemoveAt(i); continue; }
                    c.Refresh();
                }
                FoodPiece[] all = FindObjectsByType<FoodPiece>(FindObjectsSortMode.None);
                for (int i = 0; i < all.Length; i++)
                {
                    FoodPiece p = all[i];
                    if (p == null || p is MeatCut) continue;
                    if (CoatOf(p.ProductId) == Coat.None) continue;
                    ShashlikMarinadeCoat c = p.GetComponent<ShashlikMarinadeCoat>();
                    if (c != null) continue;
                    c = p.gameObject.AddComponent<ShashlikMarinadeCoat>();
                    c.Refresh();
                    _coated.Add(c);
                }
            }
        }
    }

    /// <summary>v170: слой маринада на одном куске (вешает ShashlikMarinadeLook сам). Только вид.</summary>
    [DisallowMultipleComponent]
    public sealed class ShashlikMarinadeCoat : MonoBehaviour
    {
        private FoodPiece _piece;
        private Renderer[] _rs;
        private int[] _ownN;                                    // сколько своих материалов было (FoodStateVisual ставит «все слоты» — лишние срезаем)
        private ShashlikMarinadeLook.Coat _shown = (ShashlikMarinadeLook.Coat)255;
        private int _matsHash;

        public void Refresh()
        {
            if (_piece == null) _piece = GetComponent<FoodPiece>();
            if (_piece == null) return;
            if (_rs == null)
            {
                _rs = GetComponentsInChildren<MeshRenderer>(true);
                _ownN = new int[_rs.Length];
                for (int i = 0; i < _rs.Length; i++) _ownN[i] = _rs[i] != null ? ShashlikMarinadeLook.OwnOf(_rs[i].sharedMaterials).Length : 0;
            }
            ShashlikMarinadeLook.Coat c = ShashlikMarinadeLook.CoatOf(_piece.ProductId);
            int h = Hash();
            if (c == _shown && h == _matsHash) return;          // ничего не поменялось (FoodStateVisual мог переставить материалы — тогда h другой)
            Material coat = ShashlikMarinadeLook.MaterialOf(c);
            for (int i = 0; i < _rs.Length; i++)
            {
                Renderer r = _rs[i];
                if (r == null || (r.gameObject.hideFlags & HideFlags.DontSave) != 0) continue;
                Material[] own = ShashlikMarinadeLook.OwnOf(r.sharedMaterials);
                if (_ownN[i] > 0 && own.Length > _ownN[i]) System.Array.Resize(ref own, _ownN[i]);
                ShashlikMarinadeLook.Apply(r, own, coat);
            }
            _shown = c;
            _matsHash = Hash();
        }

        private int Hash()
        {
            int h = 17;
            if (_rs == null) return h;
            unchecked
            {
                foreach (Renderer r in _rs)
                {
                    if (r == null) continue;
                    Material[] m = r.sharedMaterials;
                    h = h * 31 + m.Length;
                    for (int i = 0; i < m.Length; i++) h = h * 31 + (m[i] != null ? m[i].GetInstanceID() : 0);
                }
            }
            return h;
        }

        private void OnDestroy()
        {
            if (_rs == null) return;
            foreach (Renderer r in _rs)
                if (r != null) ShashlikMarinadeLook.Apply(r, ShashlikMarinadeLook.OwnOf(r.sharedMaterials), null);
        }
    }
}
