using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v55. РЮМКА-ДАВИЛЬНЯ: коты запрыгивают в рюмку и прыгают — каждое приземление давит ягоды под лапами.
    ///   • обычный прыжок — 1 порция из ближайшей горсти;
    ///   • В РИТМ (3+ прыжка подряд с ровным шагом 0.3–1.2 с, неважно кто прыгает) — +1;
    ///   • В УНИСОН (двое приземлились почти разом) — каждому +1.
    /// Брызги клюквы — у всех. Вешается на тару (рядом с Cookware): меню CatCooks → Морс → 2.
    /// Приземление ловит у своего игрока MorsStompWatcher и шлёт сюда.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CookwareStomp : NetworkBehaviour
    {
        public static readonly List<CookwareStomp> All = new List<CookwareStomp>();
        internal const float PomegranateImpactSpeed = 1.65f;

        [Tooltip("Насколько шире полости засчитывать лапы (м) — кот стоит на ягодах выше дна")]
        [SerializeField] private float _margin = 0.35f;
        [Tooltip("Ровный ритм: шаг между прыжками, с")]
        [SerializeField] private Vector2 _rhythmStep = new Vector2(0.3f, 1.2f);
        [Tooltip("Ритм ровный, если шаг отличается от прошлого не больше чем на эту долю")]
        [SerializeField] private float _rhythmSlack = 0.3f;
        [Tooltip("Унисон: двое приземлились не дальше этого, с")]
        [SerializeField] private float _unison = 0.18f;
        [SerializeField] private Color _splash = new Color(0.72f, 0.03f, 0.12f);
        [SerializeField] private bool _log = true;

        private Cookware _cw;
        private float _lastAt = -10f, _lastStep;
        private int _combo;
        private int _lastConn = -1;

        public Cookware Cookware => _cw != null ? _cw : (_cw = GetComponent<Cookware>());

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }

        private float _adoptAt;
        private static readonly Collider[] _overlap = new Collider[64];

        /// <summary>v70: горсти в чаше всегда «в таре» (даже лежащие стопкой у самого дна, вне приёма) — давятся ногами и отбойником.</summary>
        private void Update()
        {
            if (!IsServerInitialized || Time.time < _adoptAt) return;
            _adoptAt = Time.time + 0.4f;
            Cookware cw = Cookware;
            if (cw == null) return;
            Bounds b = Area;
            int n = Physics.OverlapBoxNonAlloc(b.center, b.extents, _overlap, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                FoodPiece p = _overlap[i] != null ? _overlap[i].GetComponentInParent<FoodPiece>() : null;
                if (p == null || p.IsHeld || p.IsConsumed || !CookwareKeepWhole.IsWholeBerry(p)) continue;
                cw.ServerAdoptLoose(p);
            }
        }
        private void OnDisable() { All.Remove(this); }

        /// <summary>Границы, внутри которых лапы «в рюмке».</summary>
        public Bounds Area
        {
            get
            {
                Cookware cw = Cookware;
                Bounds b;
                if (cw != null && cw.InsideVolume != null) b = cw.InsideVolume.bounds;
                else
                {
                    Renderer r = GetComponentInChildren<Renderer>();
                    b = r != null ? r.bounds : new Bounds(transform.position, Vector3.one);
                }
                b.Expand(_margin * 2f);
                return b;
            }
        }

        public bool Contains(Vector3 feet)
        {
            if (FruitUnderfoot(feet) != null) return true;
            Bounds b = Area;
            return feet.x >= b.min.x && feet.x <= b.max.x && feet.z >= b.min.z && feet.z <= b.max.z && feet.y >= b.min.y - 0.2f && feet.y <= b.max.y + 0.3f;
        }

        internal PomegranateFruit FruitUnderfoot(Vector3 feet)
        {
            Cookware cw = Cookware;
            if (cw == null) return null;
            PomegranateFruit fruit = PomegranateFruit.NearestIn(cw, feet);
            if (fruit == null) return null;
            if (fruit.WithinReach(feet, .92f)) return fruit;
            return cw.TryGetComponent(out SherbetPress press) && press.ContainsWorkPoint(feet) ? fruit : null;
        }

        internal bool CanLandInPress(Vector3 feet) => Cookware != null &&
            Cookware.TryGetComponent(out SherbetPress press) && press.ContainsWorkPoint(feet);

        /// <summary>Свой игрок приземлился в рюмке (зовёт MorsStompWatcher).</summary>
        public void LocalLanded(Vector3 feet, float speed) => CmdStomp(feet, speed);

        [ServerRpc(RequireOwnership = false)]
        private void CmdStomp(Vector3 feet, float speed, NetworkConnection conn = null)
        {
            Cookware cw = Cookware;
            if (cw == null || speed < PomegranateImpactSpeed) return;
            PomegranateFruit fruit = FruitUnderfoot(feet);
            if (fruit == null && (speed < 2f || !Contains(feet))) return;
            float now = Time.time;
            int who = conn != null ? conn.ClientId : -1;
            float step = now - _lastAt;
            bool unison = step <= _unison && who != _lastConn;
            if (!unison)
            {
                bool even = step >= _rhythmStep.x && step <= _rhythmStep.y &&
                            (_lastStep <= 0f || Mathf.Abs(step - _lastStep) <= _lastStep * _rhythmSlack);
                _combo = even ? _combo + 1 : 1;
                _lastStep = step <= _rhythmStep.y ? step : 0f;
                _lastAt = now;
            }
            _lastConn = who;
            int portions = 1 + (_combo >= 3 ? 1 : 0) + (unison ? 1 : 0);

            FoodPiece p = fruit != null ? fruit : MorsCrush.Nearest(cw, feet);
            // Приземление внутри тары уже проверено выше. Как у клюквы, давим ближайший кусок.
            Vector3 at = fruit != null ? fruit.PressCenter : p != null ? p.transform.position : feet;
            int done = p != null ? MorsCrush.ServerCrushPiece(cw, p, portions) : 0;
            bool groundBerry = p == null && cw.TotalCount > 0 && CookRecipeBook.ServerProcess(cw, CookStepKind.Grind, 0.5f * portions);
            if (done > 0 || groundBerry)
                ServerSplash(at, (byte)Mathf.Clamp(portions, 1, 3), (byte)Mathf.Clamp(unison ? 99 : _combo, 0, 255));
            if (_log)
            {
                string result = fruit != null ? $"гранат, засчитано ударов {done}" : $"раздавлено {done} порц.";
                Debug.Log($"[Рюмка] прыжок ({speed:0.0} м/с){(unison ? " В УНИСОН" : _combo >= 3 ? $" В РИТМ ×{_combo}" : "")} — {result}", this);
            }
        }

        /// <summary>Брызги клюквы у всех. Сервер.</summary>
        public void ServerSplash(Vector3 at, byte power, byte combo)
        {
            if (!IsServerInitialized) return;
            RpcSplash(at, power, combo);
        }

        [ObserversRpc]
        private void RpcSplash(Vector3 at, byte power, byte combo)
        {
            LiquidFx.Splash(at + Vector3.up * 0.1f, Vector3.up, _splash, 10 + power * 8, 0.035f + power * 0.01f, 1.8f + power * 0.6f);
            MorsStompWatcher.OnSplash(at, power, combo);
        }
    }
}
