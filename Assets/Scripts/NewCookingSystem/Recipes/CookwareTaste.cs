using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v35. ВКУС того, что лежит в таре: соль и перец относительно нормы рецепта (1 = как надо).
    /// Пишет книга рецептов, когда рецепт с солью/перцем готов (фарш для котлет, плохой фарш); при следующих шагах
    /// (отбить) вкус переходит на новый продукт. Пока только запоминается и пишется в лог — потом его прочтут
    /// котлеты и коты-едоки: пересол → сушняк (хотят пить), много перца → живот урчит, бегут в туалет.
    /// Только сервер, не сетевой (клиентам не нужен).
    /// </summary>
    public sealed class CookwareTaste : MonoBehaviour
    {
        /// <summary>Соль выше нормы во столько раз — пересолено; ниже — пресно.</summary>
        public const float SaltyFrom = 1.6f, VerySaltyFrom = 3f, BlandBelow = 0.4f;
        /// <summary>Перец выше нормы во столько раз — переперчено (живот).</summary>
        public const float PepperyFrom = 1.6f, VeryPepperyFrom = 3f;

        private struct Entry { public ushort Product; public float Salt, Pepper; }
        private readonly List<Entry> _entries = new List<Entry>();
        private Cookware _cw;

        public static bool IsSalt(ProductDef p) => p != null && p.Title != null && p.Title.ToLowerInvariant() == "соль";
        public static bool IsPepper(ProductDef p) => p != null && p.Title != null && p.Title.ToLowerInvariant().StartsWith("перец");

        /// <summary>Запомнить вкус продукта в таре. salt/pepper — доля от нормы (−1 — не задано, оставить как было).</summary>
        public static void Mark(Cookware cw, ushort product, float salt, float pepper)
        {
            if (cw == null) return;
            CookwareTaste t = cw.GetComponent<CookwareTaste>();
            if (t == null) { t = cw.gameObject.AddComponent<CookwareTaste>(); t._cw = cw; }
            int i = t.IndexOf(product);
            Entry e = i >= 0 ? t._entries[i] : new Entry { Product = product, Salt = 1f, Pepper = 1f };
            if (salt >= 0f) e.Salt = salt;
            if (pepper >= 0f) e.Pepper = pepper;
            if (i >= 0) t._entries[i] = e; else t._entries.Add(e);
            if (CookRecipeBook.Log) Debug.Log($"[Вкус] «{cw.name}»: {Name(product)} —{Describe(e.Salt, e.Pepper)}", cw);
        }

        /// <summary>Вкус продукта from переходит на into (фарш → отбитый фарш).</summary>
        public static void Carry(Cookware cw, ushort from, ushort into)
        {
            if (cw == null || from == into) return;
            CookwareTaste t = cw.GetComponent<CookwareTaste>();
            if (t == null) return;
            int i = t.IndexOf(from);
            if (i < 0) return;
            Entry e = t._entries[i];
            t._entries.RemoveAt(i);
            Mark(cw, into, e.Salt, e.Pepper);
        }

        /// <summary>Вкус продукта в таре. false — не записан (значит обычный).</summary>
        public static bool TryGet(Cookware cw, ushort product, out float salt, out float pepper)
        {
            salt = pepper = 1f;
            if (cw == null) return false;
            CookwareTaste t = cw.GetComponent<CookwareTaste>();
            if (t == null) return false;
            int i = t.IndexOf(product);
            if (i < 0) return false;
            if (cw.CountOf(product) <= 0) { t._entries.RemoveAt(i); return false; }   // продукта уже нет — забыть
            salt = t._entries[i].Salt; pepper = t._entries[i].Pepper;
            return true;
        }

        public static bool IsSalty(float salt) => salt >= SaltyFrom;
        public static bool IsBland(float salt) => salt < BlandBelow;
        public static bool IsPeppery(float pepper) => pepper >= PepperyFrom;

        /// <summary>Коротко для лога/подсказки: « пересолено ×2.1 (сушняк)» и т.п. Пусто — вкус нормальный или не записан.</summary>
        public static string Note(Cookware cw, ushort product)
        {
            if (!TryGet(cw, product, out float s, out float p)) return "";
            return Describe(s, p);
        }

        /// <summary>Описание вкуса по долям соли и перца от нормы.</summary>
        public static string Describe(float s, float p)
        {
            string r = "";
            if (s >= VerySaltyFrom) r += $" СОЛЬ ×{s:0.#} — солёное как море (коты: сильный сушняк)";
            else if (IsSalty(s)) r += $" пересолено ×{s:0.#} (коты: сушняк, хотят пить)";
            else if (IsBland(s)) r += s <= 0.001f ? " без соли — пресно" : $" недосолено ×{s:0.#} — пресно";
            if (p >= VeryPepperyFrom) r += $" ПЕРЕЦ ×{p:0.#} — огонь (коты: живот, бегом в туалет)";
            else if (IsPeppery(p)) r += $" переперчено ×{p:0.#} (коты: урчит живот)";
            else if (p <= 0.001f) r += " без перца";
            return r.Length == 0 ? " вкус в норме" : r;
        }

        private int IndexOf(ushort product)
        {
            for (int i = 0; i < _entries.Count; i++) if (_entries[i].Product == product) return i;
            return -1;
        }

        private static string Name(ushort id)
        {
            FoodDatabase db = FoodDatabase.Instance;
            ProductDef d = db != null ? db.Get(id) : null;
            return d != null ? $"«{d.Title}»" : $"#{id}";
        }
    }
}
