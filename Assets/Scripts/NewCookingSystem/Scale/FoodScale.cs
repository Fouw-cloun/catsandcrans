using System.Collections.Generic;
using CatCooks.Food.Tools;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v29.6: БОЛЬШИЕ ВЕСЫ. Платформа, на неё — бочку-корыто (или куски прямо на платформу).
    /// Показывают, сколько ЕДЫ лежит, в «лапках» (= порции; кусок мяса — сколько фарша из него выйдет).
    /// Физическая масса из движка не считается: она условная. Единица игровая — ни кг, ни фунтов.
    ///
    ///   ОБНУЛИТЬ (F по жёлтой кнопке) — запомнить, сколько насыпали с прошлого обнуления: на циферблате остаётся
    ///     бледная стрелка-память, стрелка падает в ноль. Сыплешь следующий продукт до той же отметки — равные части.
    ///     Для «в 2 раза больше / меньше» у последней отметки — риски ½ и ×2.
    ///   СБРОС (F по серой) — всё с нуля.
    /// Сервер взвешивает 4 раза в секунду, у всех — одна и та же стрелка.
    /// </summary>
    public sealed class FoodScale : NetworkBehaviour
    {
        [Header("Зона взвешивания")]
        [Tooltip("Платформа (Box Collider). Взвешивается всё, что над ней на высоту Zone Height")]
        [SerializeField] private BoxCollider _platform;
        [Tooltip("Высота зоны над платформой, м (бочка с содержимым должна влезть)")]
        [SerializeField] private float _zoneHeight = 4f;
        [Header("Циферблат")]
        [SerializeField] private Transform _needle;
        [Tooltip("Цифры: «37 лап.»")]
        [SerializeField] private TextMesh _readout;
        [Tooltip("Подпись предела шкалы")]
        [SerializeField] private TextMesh _rangeLabel;
        [Tooltip("Единица на табло")]
        [SerializeField] private string _unit = "лап.";
        [Tooltip("Угол шкалы от нуля до предела, °")]
        [SerializeField] private float _sweep = 270f;
        [SerializeField] private Color _ghostColor = new Color(0.55f, 0.6f, 0.7f);
        [SerializeField] private bool _log = true;

        private readonly SyncVar<float> _weight = new SyncVar<float>(0f);
        private readonly SyncVar<float> _tare = new SyncVar<float>(0f);
        private readonly SyncList<float> _marks = new SyncList<float>();
        private const int MaxMarks = 4;

        public float Gross => _weight.Value;
        public float Net => Mathf.Max(0f, _weight.Value - _tare.Value);

        private float _nextWeigh, _shown, _range = 20f;
        private readonly List<Transform> _ghosts = new List<Transform>();
        private Transform _tickHalf, _tickDouble;
        private readonly Collider[] _hits = new Collider[256];
        private readonly HashSet<FoodPiece> _seenPieces = new HashSet<FoodPiece>();
        private readonly HashSet<Cookware> _seenCw = new HashSet<Cookware>();

        private void Awake()
        {
            if (_needle == null) return;
            // бледные стрелки-памяти и риски ½ / ×2 — копии стрелки
            for (int i = 0; i < MaxMarks; i++) _ghosts.Add(MakeGhost($"Memory{i}", 0.92f, 0.5f));
            _tickHalf = MakeGhost("TickHalf", 0.2f, 1.8f);
            _tickDouble = MakeGhost("TickDouble", 0.2f, 1.8f);
        }

        private Transform MakeGhost(string name, float lengthK, float widthK)
        {
            Transform g = Instantiate(_needle.gameObject, _needle.parent).transform;
            g.name = name;
            foreach (Collider c in g.GetComponentsInChildren<Collider>()) Destroy(c);
            foreach (Renderer r in g.GetComponentsInChildren<Renderer>())
            {
                var m = new Material(r.sharedMaterial);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", _ghostColor);
                m.color = _ghostColor;
                r.sharedMaterial = m;
            }
            g.localPosition = _needle.localPosition + new Vector3(0f, 0f, 0.002f);
            Vector3 s = g.localScale; s.x *= widthK; s.y *= lengthK; g.localScale = s;
            if (lengthK < 0.5f)
            {
                // короткая риска у края: сдвинуть к ободу
                foreach (Transform c in g) c.localPosition *= 1.8f / Mathf.Max(0.05f, lengthK);   // центр риски — у обода (0.9 длины)
            }
            g.gameObject.SetActive(false);
            return g;
        }

        // ───────────────────────── сервер ─────────────────────────

        private void FixedUpdate()
        {
            if (!base.IsServerInitialized || _platform == null || Time.time < _nextWeigh) return;
            _nextWeigh = Time.time + 0.25f;
            float w = Weigh();
            if (Mathf.Abs(w - _weight.Value) > 0.01f) _weight.Value = w;
        }

        private float Weigh()
        {
            Transform p = _platform.transform;
            Vector3 half = Vector3.Scale(_platform.size * 0.5f, Abs(p.lossyScale));
            Vector3 c = p.TransformPoint(_platform.center) + p.up * (half.y + _zoneHeight * 0.5f);
            Vector3 ext = new Vector3(half.x, _zoneHeight * 0.5f, half.z);
            int n = Physics.OverlapBoxNonAlloc(c, ext, _hits, p.rotation, ~0, QueryTriggerInteraction.Collide);
            _seenPieces.Clear(); _seenCw.Clear();
            float sum = 0f;
            for (int i = 0; i < n; i++)
            {
                Collider col = _hits[i];
                if (col == null || col.transform.IsChildOf(transform)) continue;
                FoodPiece fp = col.GetComponentInParent<FoodPiece>();
                if (fp != null)
                {
                    if (col.isTrigger || fp.IsHeld || fp.IsConsumed || !_seenPieces.Add(fp)) continue;
                    sum += WeightOf(fp);
                    continue;
                }
                Cookware cw = col.GetComponentInParent<Cookware>();
                if (cw != null && _seenCw.Add(cw) && cw.Bag != null) sum += cw.Bag.TotalCount;
            }
            return sum;
        }

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        /// <summary>«Лапки» одного куска: мясо, кость, сало — по объёму (как мясорубка), остальное — порции куска.</summary>
        public static float WeightOf(FoodPiece p)
        {
            if (p == null) return 0f;
            string t = p.Def != null && p.Def.Title != null ? p.Def.Title.ToLowerInvariant() : "";
            bool chunk = ShredderStation.MinceOf(p, out _, out _, out _) || t.Contains("кост") || t.Contains("сало") || t.Contains("туш");
            return chunk ? ShredderStation.MeatAmount(p) : Mathf.Max(1, p.Count);
        }

        [Server]
        public void ServerTare()
        {
            float net = Net;
            if (net >= 0.5f)
            {
                if (_marks.Count >= MaxMarks) _marks.RemoveAt(0);
                _marks.Add(net);
            }
            _tare.Value = _weight.Value;
            if (_log) Debug.Log($"[Весы] обнулили: насыпано {net:0} {_unit} — отметка на циферблате", this);
        }

        [Server]
        public void ServerReset()
        {
            _marks.Clear();
            _tare.Value = 0f;
            if (_log) Debug.Log("[Весы] сброс", this);
        }

        // ───────────────────────── циферблат (у всех) ─────────────────────────

        private void Update()
        {
            if (_needle == null || Application.isBatchMode) return;
            float net = Net, maxMark = 0f;
            for (int i = 0; i < _marks.Count; i++) maxMark = Mathf.Max(maxMark, _marks[i]);
            float want = NiceRange(Mathf.Max(net, maxMark * 2.05f) * 1.15f);
            if (want > _range || (want < _range * 0.3f && net < _range * 0.2f)) _range = want;
            _shown = Mathf.Lerp(_shown, net, 1f - Mathf.Exp(-Time.deltaTime * 6f));   // стрелка не прыгает
            _needle.localRotation = Rot(_shown);
            for (int i = 0; i < _ghosts.Count; i++)
            {
                bool on = i < _marks.Count;
                if (_ghosts[i].gameObject.activeSelf != on) _ghosts[i].gameObject.SetActive(on);
                if (on) _ghosts[i].localRotation = Rot(_marks[i]);
            }
            float last = _marks.Count > 0 ? _marks[_marks.Count - 1] : 0f;
            SetTick(_tickHalf, last > 0f, last * 0.5f);
            SetTick(_tickDouble, last > 0f && last * 2f <= _range, last * 2f);
            if (_readout != null)
            {
                string s = $"{Mathf.RoundToInt(net)} {_unit}";
                if (_readout.text != s) _readout.text = s;
            }
            if (_rangeLabel != null)
            {
                string r = Mathf.RoundToInt(_range).ToString();
                if (_rangeLabel.text != r) _rangeLabel.text = r;
            }
        }

        private void SetTick(Transform t, bool on, float v)
        {
            if (t == null) return;
            if (t.gameObject.activeSelf != on) t.gameObject.SetActive(on);
            if (on) t.localRotation = Rot(v);
        }

        /// <summary>Поворот стрелки: ноль — внизу слева, по часовой до предела — внизу справа.</summary>
        private Quaternion Rot(float v)
        {
            float a = Mathf.Lerp(-_sweep * 0.5f, _sweep * 0.5f, Mathf.Clamp01(v / Mathf.Max(1f, _range)));
            return Quaternion.AngleAxis(-a, Vector3.forward);
        }

        private static float NiceRange(float v)
        {
            float[] steps = { 20f, 50f, 100f, 200f, 400f, 800f, 1600f, 3200f };
            foreach (float s in steps) if (v <= s) return s;
            return 6400f;
        }
    }
}
