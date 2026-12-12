using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v55. Ловит приземление СВОЕГО кота (скорость падения из FirstPersonController) и, если лапы в рюмке-давильне
    /// (CookwareStomp), сообщает ей. Плюс надпись «В РИТМ / В УНИСОН» и красные капли на экране, если брызнуло рядом.
    /// Создаётся сам при старте сцены, на игрока ничего вешать не надо.
    /// </summary>
    public sealed class MorsStompWatcher : MonoBehaviour
    {
        private const float FallSpeed = 3f;        // быстрее этого падал — это приземление, а не шаг
        private static MorsStompWatcher _inst;

        private FirstPersonController _me;
        private CharacterController _cc;
        private float _findAt, _fallPeak, _prevVv;
        private bool _airborne, _rose;
        private string _text;
        private float _textUntil, _dropsUntil;
        private GUIStyle _style;
        private Texture2D _drop;
        private Vector4[] _drops;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (_inst != null) return;
            var go = new GameObject("MorsStompWatcher (auto)");
            DontDestroyOnLoad(go);
            _inst = go.AddComponent<MorsStompWatcher>();
        }

        private void LateUpdate()
        {
            if (_me == null || !_me.IsOwner)
            {
                _me = null;
                if (Time.time < _findAt) return;
                _findAt = Time.time + 1f;
                foreach (FirstPersonController f in FindObjectsByType<FirstPersonController>(FindObjectsSortMode.None))
                    if (f != null && f.IsOwner) { _me = f; _cc = f.GetComponent<CharacterController>(); break; }
                if (_me == null) return;
                _prevVv = 0f;
                _fallPeak = 0f;
                _airborne = _rose = false;
            }
            float vv = _me.VerticalVelocity;
            if (_cc == null)
            {
                if (_prevVv < -FallSpeed && vv > -2.5f) NotifyLanding(_me.transform.position, -_prevVv, false);
                _prevVv = vv;
                return;
            }

            if (!_cc.isGrounded)
            {
                _airborne = true;
                _rose |= vv > 1f;
                _fallPeak = Mathf.Max(_fallPeak, -vv);
                return;
            }
            if (!_airborne) return;

            float impact = Mathf.Max(_fallPeak, -vv);
            bool rose = _rose;
            _airborne = _rose = false;
            _fallPeak = 0f;
            if (impact < FallSpeed && (!rose || impact < CookwareStomp.PomegranateImpactSpeed)) return;
            Bounds bounds = _cc.bounds;
            NotifyLanding(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z), impact, rose);
        }

        private static void NotifyLanding(Vector3 feet, float impact, bool rose)
        {
            CookwareStomp press = null, intake = null, other = null;
            float nearest = float.PositiveInfinity;
            float nearestIntake = float.PositiveInfinity;
            foreach (CookwareStomp stomp in CookwareStomp.All)
            {
                if (stomp == null || !stomp.IsSpawned) continue;
                PomegranateFruit fruit = stomp.FruitUnderfoot(feet);
                if (fruit != null && (rose || impact >= FallSpeed))
                {
                    float distance = (fruit.PressCenter - feet).sqrMagnitude;
                    if (distance < nearest) { nearest = distance; press = stomp; }
                }
                else if ((rose || impact >= FallSpeed) && stomp.CanLandInPress(feet))
                {
                    float distance = (stomp.Cookware.MouthPoint - feet).sqrMagnitude;
                    if (distance < nearestIntake) { nearestIntake = distance; intake = stomp; }
                }
                if (other == null && impact >= FallSpeed && stomp.Contains(feet)) other = stomp;
            }
            if (press == null)
            {
                PomegranateFruit nearby = PomegranateFruit.NearLoaded(feet, .92f);
                if (nearby != null)
                {
                    nearby.CmdFootPress(feet);
                    return;
                }
            }
            // Локальный список плодов может отставать от сервера в момент приземления.
            (press != null ? press : intake != null ? intake : other)?.LocalLanded(feet, impact);
        }

        /// <summary>Брызги (у всех): рядом со своим котом — капли на экран; надпись за ритм/унисон.</summary>
        public static void OnSplash(Vector3 at, byte power, byte combo)
        {
            if (_inst == null) return;
            Camera cam = Camera.main;
            bool near = cam != null && (cam.transform.position - at).sqrMagnitude < 3.5f * 3.5f;
            if (near && power >= 2) _inst.Drops(power);
            if (combo == 99) _inst.Say("В УНИСОН! +1");
            else if (combo >= 3 && near) _inst.Say($"В РИТМ ×{combo}");
        }

        private void Say(string t) { _text = t; _textUntil = Time.time + 0.9f; }

        private void Drops(int power)
        {
            int n = 3 + power * 2;
            _drops = new Vector4[n];
            for (int i = 0; i < n; i++)
                _drops[i] = new Vector4(Random.Range(0.05f, 0.95f), Random.Range(0.05f, 0.9f), Random.Range(30f, 90f), Random.Range(0f, 0.6f));
            _dropsUntil = Time.time + 2.2f;
        }

        private void OnGUI()
        {
            if (_drops != null && Time.time < _dropsUntil)
            {
                if (_drop == null) _drop = MakeDrop();
                float k = Mathf.Clamp01((_dropsUntil - Time.time) / 2.2f);
                Color was = GUI.color;
                foreach (Vector4 d in _drops)
                {
                    float slide = (1f - k) * 40f * (0.4f + d.w);
                    GUI.color = new Color(0.75f, 0.04f, 0.12f, 0.75f * k);
                    float s = d.z * (Screen.height / 1080f);
                    GUI.DrawTexture(new Rect(d.x * Screen.width - s * 0.5f, d.y * Screen.height + slide, s, s * 1.25f), _drop);
                }
                GUI.color = was;
            }
            if (_text != null && Time.time < _textUntil)
            {
                if (_style == null) _style = new GUIStyle(GUI.skin.label) { fontSize = 34, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                _style.normal.textColor = new Color(0.95f, 0.15f, 0.25f, Mathf.Clamp01((_textUntil - Time.time) * 2f));
                GUI.Label(new Rect(0, Screen.height * 0.28f, Screen.width, 60), _text, _style);
            }
        }

        private static Texture2D MakeDrop()
        {
            const int N = 48;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float dx = (x - N * 0.5f) / (N * 0.5f), dy = (y - N * 0.42f) / (N * 0.5f);
                    float r = Mathf.Sqrt(dx * dx + dy * dy * (dy > 0 ? 0.55f : 1f));
                    float a = Mathf.Clamp01((1f - r) * 6f);
                    t.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            t.Apply();
            return t;
        }
    }
}
