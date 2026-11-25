using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v84. МОТОРИКА ИНСТРУМЕНТА В ТАРЕ (миксер, отбойник): работа идёт, только пока ВОДИШЬ инструментом внутри тары.
    /// Меряется движение рабочего конца (венчик, носик) по горизонтали относительно горловины, в долях радиуса тары:
    ///   • быстрее водишь — быстрее работа (до Full — полная);
    ///   • кругами / меняя направление — бонус до Max; по прямой туда-сюда — Straight Share;
    ///   • стоишь — 0, работа не идёт.
    /// Только у владельца (локально): сервер получает готовую силу 0..Max.
    /// </summary>
    public sealed class ToolStirMeter
    {
        public float MoveFull = 1.6f;          // долей радиуса в секунду — полная скорость
        public float TurnFull = 240f;          // градусов поворота направления в секунду — полный бонус
        public float StraightShare = 0.5f;
        public float Max = 1.6f;

        public float Power { get; private set; }

        private Vector2 _last, _lastDir;
        private bool _has;
        private float _turn;
        private Cookware _cw;

        public void Reset() { _has = false; Power = 0f; _turn = 0f; _cw = null; }

        /// <summary>Каждый кадр у владельца: tip — рабочий конец, cw — тара (null — не в таре).</summary>
        public float Tick(Vector3 tip, Cookware cw, float dt)
        {
            dt = Mathf.Max(1e-4f, dt);
            float target = 0f;
            if (cw != null)
            {
                if (cw != _cw) { _cw = cw; _has = false; }
                Vector3 m = cw.MouthPoint;
                float R = 0.3f;
                Collider iv = cw.InsideVolume;
                if (iv != null) { Vector3 e = iv.bounds.extents; R = Mathf.Max(0.05f, Mathf.Min(e.x, e.z)); }
                Vector2 v = new Vector2(tip.x - m.x, tip.z - m.z) / R;
                if (_has)
                {
                    Vector2 d = v - _last;
                    float speed = d.magnitude / dt;
                    if (d.sqrMagnitude > 1e-6f)
                    {
                        Vector2 dir = d.normalized;
                        if (_lastDir.sqrMagnitude > 0.5f) _turn = Mathf.Lerp(_turn, Vector2.Angle(_lastDir, dir) / dt, Mathf.Clamp01(dt * 5f));
                        _lastDir = dir;
                    }
                    else _turn = Mathf.Lerp(_turn, 0f, Mathf.Clamp01(dt * 3f));
                    float sp = Mathf.Clamp01(speed / Mathf.Max(0.05f, MoveFull));
                    float circ = Mathf.Clamp01(_turn / Mathf.Max(10f, TurnFull));
                    target = sp * Mathf.Lerp(StraightShare, Max, circ);
                }
                _last = v; _has = true;
            }
            else { _has = false; _cw = null; }
            // плавно, но быстро: перестал водить — за ~0.3 с встаёт
            Power = Mathf.MoveTowards(Power, target, dt * (target > Power ? 4f : 3f));
            return Power;
        }

        private static GUIStyle _style;

        /// <summary>Полоска силы у прицела (OnGUI владельца).</summary>
        public static void DrawHud(float power, float max, string verb = "Взбиваешь")
        {
            if (Event.current.type != EventType.Repaint) return;
            if (_style == null) _style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontSize = 14, richText = true };
            int bars = Mathf.Clamp(Mathf.RoundToInt(power / Mathf.Max(0.01f, max) * 10f), 0, 10);
            string t = (power < 0.05f ? "<color=#FFB060>Води инструментом по таре — кругами!</color>  "
                        : power > max * 0.75f ? "<color=#8CFF8C>Отлично!</color>  " : verb + "  ")
                       + new string('▓', bars) + new string('░', 10 - bars);
            Vector2 size = _style.CalcSize(new GUIContent(t));
            GUI.Box(new Rect(Screen.width * 0.5f - size.x * 0.5f, Screen.height * 0.5f + 60f, size.x + 8f, size.y + 4f), t, _style);
        }
    }
}
