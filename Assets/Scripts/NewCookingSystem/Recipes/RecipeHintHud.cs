using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v85. ПОДСКАЗКА НАД ТАРОЙ — смотришь на тару (ближе Range): что в ней собирается и чего не хватает,
    /// БЕЗ ЧИСЕЛ, только направление:
    ///     Меренга   Яичный белок ●   Сахар ▲ ещё        — досыпь сахара
    ///     Меренга   Яичный белок ●   Сахар ▼ много      — перебор: добавь основы (белка) или вычерпай
    ///     Меренга   всё есть ✔ → взбить миксером
    /// ● — основа (сколько её — столько и блюда), ✔ — в норме, ▲ — мало, ▼ — много, ✖ — лишнее.
    /// Детали с чертежа (соль, перец, специи, отмеченные Secret) здесь НЕ показываются — их знает только чертёж:
    /// без них блюдо съедобное, с ними — идеальное.
    /// Один компонент в таре — список, что из него бывает. Работает у всех (считает по содержимому тары).
    /// Создаётся сам при старте игры.
    /// </summary>
    public sealed class RecipeHintHud : MonoBehaviour
    {
        public static bool Enabled = true;
        /// <summary>v87: игроку подсказывает облачко (RecipeBubbles); текстовая строка — отладка, видна, пока зажат левый Alt.</summary>
        public static bool OnlyWithAlt = true;
        private static bool Shown => Enabled && (!OnlyWithAlt || Input.GetKey(KeyCode.LeftAlt));
        public static float Range = 4.5f;

        private static RecipeHintHud _inst;
        private Cookware _cw;
        private string _text;
        private float _next;
        private GUIStyle _style;
        private readonly RaycastHit[] _hits = new RaycastHit[12];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (_inst != null) return;
            var go = new GameObject("RecipeHintHud (auto)") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            _inst = go.AddComponent<RecipeHintHud>();
        }

        private void Update()
        {
            if (!Shown) { _cw = null; return; }
            if (Time.time < _next) return;
            _next = Time.time + 0.25f;
            _cw = Aimed();
            _text = _cw != null ? Build(_cw) : null;
        }

        private Cookware Aimed()
        {
            Camera cam = Camera.main;
            if (cam == null) return null;
            int n = Physics.RaycastNonAlloc(cam.transform.position, cam.transform.forward, _hits, Range, ~0, QueryTriggerInteraction.Collide);
            float best = float.MaxValue;
            Cookware res = null;
            for (int i = 0; i < n; i++)
            {
                Collider c = _hits[i].collider;
                if (c == null || _hits[i].distance >= best) continue;
                if (c.GetComponentInParent<FirstPersonController>() != null) continue;
                Cookware cw = c.GetComponentInParent<Cookware>();
                if (cw == null) { if (!c.isTrigger) { best = _hits[i].distance; res = null; } continue; }
                best = _hits[i].distance; res = cw;
            }
            return res;
        }

        private static string Build(Cookware cw)
        {
            if (TatinRules.TryReadMix(cw, out var mix)) return TatinRules.MixHint(cw, mix);
            if (cw.IsEmpty)
            {
                bool loose = false;
                foreach (FoodPiece p in cw.Loose) if (p != null && !p.IsConsumed) { loose = true; break; }
                if (!loose) return null;                                       // пусто (картошка штуками — тоже в счёт)
            }
            CookwareJournal j = CookwareJournal.Of(cw);
            if (j == null) return null;
            j.Sync();
            List<CookRecipeBook.TipView> tips = CookRecipeBook.Analyze(cw, j, 1);
            if (tips.Count == 0) return Options(cw, j);
            CookRecipeBook.TipView t = tips[0];
            if (t.Recipe == null || CookRecipeBook.Kvass.IsMixRecipe(t.Recipe)) return null;
            var sb = new StringBuilder();
            sb.Append("<b>").Append(t.Recipe.Title).Append("</b>   ");
            if (t.Running)
            {
                sb.Append("<color=#8CFF8C>готовится");
                if (t.StepPct > 0f) sb.Append(' ').Append(Mathf.RoundToInt(t.StepPct * 100f)).Append('%');
                sb.Append("</color>");
                return sb.ToString();
            }
            bool any = false;
            foreach (CookRecipeBook.TipRow r in t.Rows)
            {
                if (r.Hidden) continue;
                any = true;
                sb.Append(r.Title).Append(' ');
                if (r.Pending > 0 && r.Status == -1) sb.Append("<color=#FFB060>кусками — измельчи</color>");
                else switch (r.Status)
                {
                    case 3: sb.Append(r.Have > 0 ? "<color=#9FD3FF>●</color>" : "<color=#FFB060>▲ нужно</color>"); break;
                    case -1: sb.Append(r.Have > 0 ? "<color=#FFB060>▲ ещё</color>" : "<color=#FFB060>▲ нужно</color>"); break;
                    case 1: sb.Append("<color=#FF7A7A>▼ много</color>"); break;
                    case 2: sb.Append("<color=#FFB060>помыть/почистить</color>"); break;
                    default: sb.Append("<color=#8CFF8C>✔</color>"); break;
                }
                sb.Append("   ");
            }
            foreach (string e in t.Extras) sb.Append("<color=#FF7A7A>✖ ").Append(e).Append("</color>   ");
            if (t.Ready && t.Steps > 0)
                sb.Append("\n<color=#8CFF8C>всё есть ✔ → ").Append(CookRecipeBook.StepTool(t.Recipe.Steps[0].Kind, t.Recipe.Driver)).Append("</color>");
            else if (!any) return null;
            return sb.ToString();
        }

        /// <summary>Один компонент — из чего что бывает (без чисел).</summary>
        private static string Options(Cookware cw, CookwareJournal j)
        {
            var names = new List<string>();
            foreach (CookRecipeDef r in CookRecipeBook.Recipes)
            {
                if (r == null || r.IsMistake || r.Base == null || r.Result == null || r.Driver != CookDriver.Book) continue;
                if (CookRecipeBook.Kvass.IsMixRecipe(r)) continue;
                if (j.CountOf(r.Base.Id) <= 0 && (r.BaseAlt == null || j.CountOf(r.BaseAlt.Id) <= 0)) continue;
                if (r.Ingredients.Count == 0) continue;
                if (!names.Contains(r.Title)) names.Add(r.Title);
                if (names.Count >= 4) break;
            }
            if (names.Count == 0) return null;
            return "<color=#9FD3FF>из этого: </color>" + string.Join(" · ", names);
        }

        private void OnGUI()
        {
            if (!Shown || _cw == null || string.IsNullOrEmpty(_text) || Event.current.type != EventType.Repaint) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 sp = cam.WorldToScreenPoint(_cw.MouthPoint + Vector3.up * 0.55f);
            if (sp.z <= 0f) return;
            if (_style == null) _style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontSize = 15, richText = true, wordWrap = false };
            GUIContent c = new GUIContent(_text);
            Vector2 size = _style.CalcSize(c);
            float x = Mathf.Clamp(sp.x - size.x * 0.5f, 4f, Screen.width - size.x - 12f);
            GUI.Box(new Rect(x, Screen.height - sp.y - size.y, size.x + 8f, size.y + 4f), c, _style);
        }
    }
}
