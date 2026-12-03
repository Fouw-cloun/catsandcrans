using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Crews
{
    public enum CCStockRole : byte
    {
        /// <summary>Сюда «привозят» (пока — само пополняется раз в N секунд). Носильщики везут отсюда на стройку.</summary>
        Delivery = 0,
        /// <summary>Склад у дома: отсюда берут строители, сюда носят носильщики.</summary>
        Site = 1,
        /// <summary>Поддоны на земле у крана (пополняются сами, как доставка). Берёт только кран — коты-носильщики сюда не ходят.</summary>
        Ground = 2,
        /// <summary>v110: куча лёгкого материала у места работы (кирпич, трубы). Ставит прораб по мере нужды, носят подносчики.</summary>
        Pile = 3
    }

    /// <summary>
    /// ШТАБЕЛЬ МАТЕРИАЛА (шаг 1 бригад): поддон кирпича, пачка балок, стопка плит, ящик стекла, связка труб.
    /// Количество — на сервере, видно всем (муляжи ящиков по числу единиц). Модели потом заменит художник:
    /// положи свою модель единицы в Unit Model — муляж-ящик не нужен.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCMaterialStock : NetworkBehaviour
    {
        public CCCargo Cargo = CCCargo.Brick;
        public CCStockRole Role = CCStockRole.Site;
        [Min(1)] public int Max = 12;
        [Min(0)] public int StartCount = 6;
        [Tooltip("Склад доставки: +1 единица раз в столько секунд (0 — не пополняется)")]
        [Min(0)] public float RefillSeconds = 8f;
        [Tooltip("Модель одной единицы груза (необязательно). Пусто — цветной ящик-муляж")]
        public GameObject UnitModel;
        [Tooltip("Куда подходят коты (радиус вокруг штабеля), м")]
        [Min(0.5f)] public float ApproachRadius = 1.6f;

        private readonly SyncVar<int> _count = new SyncVar<int>(0);
        // v110: переносная куча (Role = Pile): прораб ставит её у места работы и меняет материал
        private readonly SyncVar<byte> _netCargo = new SyncVar<byte>(255);
        private readonly SyncVar<Vector3> _netPos = new SyncVar<Vector3>();
        /// <summary>Сервер: сколько хочет прораб держать в этой куче (носильщики подносят до этого).</summary>
        [System.NonSerialized] public int Want;
        /// <summary>Сервер: когда куча последний раз была нужна (пустую и ненужную — убрать).</summary>
        [System.NonSerialized] public float NeededAt;
        public bool Mobile => Role == CCStockRole.Pile;
        /// <summary>Куча стоит у места работы (иначе — «в запасе», пустая и невидимая).</summary>
        public bool Placed => !Mobile || _netCargo.Value != 255;
        private readonly List<GameObject> _props = new List<GameObject>();
        private float _refillAt;
        private bool _noRefill;
        private int _reservedOut, _reservedIn;

        public int Count => _count.Value;
        public int Free => Mathf.Max(0, Max - _count.Value);
        /// <summary>Можно забрать (за вычетом уже обещанного другим котам).</summary>
        public int Available => Mathf.Max(0, _count.Value - _reservedOut);
        /// <summary>Сколько ещё можно привезти (за вычетом уже несомого сюда).</summary>
        public int Room => Mathf.Max(0, Max - _count.Value - _reservedIn);

        public static readonly List<CCMaterialStock> All = new List<CCMaterialStock>();
        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _count.OnChange += (a, b, s) => ShowProps();
            _netCargo.OnChange += (a, b, s) => { if (b != 255 && (CCCargo)b != Cargo) { Cargo = (CCCargo)b; BuildProps(); } };
            _netPos.OnChange += (a, b, s) => { if (Mobile && _netCargo.Value != 255) transform.position = b; };
            if (Mobile && _netCargo.Value != 255) { Cargo = (CCCargo)_netCargo.Value; transform.position = _netPos.Value; }
            BuildProps();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _count.Value = Mobile ? 0 : Mathf.Clamp(StartCount, 0, Max);
            _reservedIn = _reservedOut = 0;
            _refillAt = Time.time + RefillSeconds;
        }

        public override void OnStartClient() { base.OnStartClient(); ShowProps(); }

        private void Update()
        {
            if (!IsServerInitialized || _noRefill || Role == CCStockRole.Site || Role == CCStockRole.Pile || RefillSeconds <= 0f) return;
            if (Time.time < _refillAt) return;
            _refillAt = Time.time + RefillSeconds;
            if (_count.Value < Max) _count.Value++;
        }

        // ───────── сервер: брони и перенос ─────────

        public bool ServerReserveTake() { if (!IsServerInitialized || Available <= 0) return false; _reservedOut++; return true; }

        /// <summary>Сервер: куча свободна (пустая, никто ничего не несёт и не берёт).</summary>
        public bool Idle => _count.Value == 0 && _reservedIn == 0 && _reservedOut == 0;
        /// <summary>Сервер: сколько уже несут сюда.</summary>
        public int Incoming => _reservedIn;

        /// <summary>Сервер (v112): опустошить и больше не пополнять (режим «только монтаж»: склады на этаже не нужны).</summary>
        public void ServerEmpty()
        {
            if (!IsServerInitialized) return;
            _noRefill = true; _reservedIn = _reservedOut = 0;
            _count.Value = 0;
        }

        /// <summary>v140: куча занята каменщиками — прораб «только монтаж» её не опустошает.</summary>
        [System.NonSerialized] public bool Keep;

        /// <summary>Сервер: поставить кучу у места работы (только пустую).</summary>
        public bool ServerPlace(Vector3 at, CCCargo c, int want)
        {
            if (!IsServerInitialized || !Mobile || !Idle) return false;
            transform.position = at;
            _netPos.Value = at;
            if (Cargo != c || _netCargo.Value == 255) { Cargo = c; _netCargo.Value = (byte)c; BuildProps(); }
            Want = Mathf.Clamp(want, 1, Max); NeededAt = Time.time;
            return true;
        }

        /// <summary>Сервер: убрать пустую кучу «в запас».</summary>
        public void ServerPark()
        {
            if (!IsServerInitialized || !Mobile || !Idle) return;
            _netCargo.Value = 255; Want = 0;
        }
        public void ServerCancelTake() { if (_reservedOut > 0) _reservedOut--; }
        /// <summary>Кот снял единицу со штабеля (бронь была).</summary>
        public bool ServerTake()
        {
            if (!IsServerInitialized || _count.Value <= 0) return false;
            if (_reservedOut > 0) _reservedOut--;
            _count.Value--; return true;
        }

        public bool ServerReservePut() { if (!IsServerInitialized || Room <= 0) return false; _reservedIn++; return true; }
        public void ServerCancelPut() { if (_reservedIn > 0) _reservedIn--; }
        public bool ServerPut()
        {
            if (!IsServerInitialized) return false;
            if (_reservedIn > 0) _reservedIn--;
            if (_count.Value >= Max) return false;
            _count.Value++; return true;
        }

        /// <summary>Точка, куда встаёт кот (по кругу вокруг штабеля, slot — чтобы двое не стояли в одной точке).</summary>
        public Vector3 ApproachPoint(Vector3 from, int slot)
        {
            Vector3 d = Vector3.ProjectOnPlane(from - transform.position, Vector3.up);
            if (d.sqrMagnitude < 0.01f) d = transform.forward;
            d = Quaternion.Euler(0f, slot * 50f, 0f) * d.normalized;
            float r = ApproachRadius;
            if (CCPartProps.Has(Cargo))                                              // большие детали — подходить к краю стопки
            {
                Vector3 sz = CCCrew.PropSize(Cargo);
                r = Mathf.Max(r, Mathf.Max(sz.x, sz.z) * 0.5f + 0.5f);
            }
            return transform.position + d * r;
        }

        // ───────── вид ─────────

        private void BuildProps()
        {
            foreach (GameObject g in _props) if (g != null) Destroy(g);
            _props.Clear();
            int n = Mathf.Min(Max, 40);
            Vector3 size = CCCrew.PropSize(Cargo);
            bool full = CCPartProps.Has(Cargo);                                    // v108: детали в натуральную величину — стопкой плашмя
            bool flat = Cargo == CCCargo.Slab || Cargo == CCCargo.Glass || (full && Cargo == CCCargo.Brick);
            int perRow = Cargo == CCCargo.Steel || Cargo == CCCargo.Pipes ? 4 : 2;
            for (int i = 0; i < n; i++)
            {
                GameObject g;
                if (UnitModel != null) { g = Instantiate(UnitModel, transform); foreach (Collider c in g.GetComponentsInChildren<Collider>()) Destroy(c); }
                else g = CCCrew.MakeProp(Cargo, transform, "Единица " + (i + 1));
                int layer = i / (flat ? 1 : perRow), inRow = flat ? 0 : i % perRow;
                float step = Cargo == CCCargo.Steel || Cargo == CCCargo.Pipes ? size.x * 1.3f : size.x * 1.05f;
                float h = Cargo == CCCargo.Glass && !full ? 0.06f : size.y * 1.02f;
                g.transform.localPosition = new Vector3((inRow - (perRow - 1) * 0.5f) * step * (flat ? 0f : 1f), h * 0.5f + layer * h, 0f);
                if (Cargo == CCCargo.Glass && !full) g.transform.localRotation = Quaternion.Euler(-80f, 0f, 0f) * g.transform.localRotation;
                _props.Add(g);
            }
            ShowProps();
        }

        private void ShowProps()
        {
            int c = _count.Value;
            for (int i = 0; i < _props.Count; i++) if (_props[i] != null) _props[i].SetActive(i < c);
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = CCCrew.Tint(Cargo);
            Gizmos.DrawWireCube(transform.position + Vector3.up * 0.4f, new Vector3(1.2f, 0.8f, 1.2f));
            Gizmos.color = new Color(1f, 1f, 1f, 0.3f);
            Gizmos.DrawWireSphere(transform.position, ApproachRadius);
        }
    }
}
