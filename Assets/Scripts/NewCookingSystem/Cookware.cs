// CatCooks 243.4 FiloTray
using System;
using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// Одна позиция содержимого. СЕРВЕРНАЯ правда, по сети не ходит целиком.
    /// У каждой свой таймер — картошка за 20 секунд не сбрасывает мясо на 60.
    /// </summary>
    [Serializable]
    public struct BagEntry
    {
        public ushort Product;
        public FoodState State;
        public int Count;
        [Tooltip("Прожарка 0..100 — точность попадания в окно")]
        public byte Cook;
        [Tooltip("Свой таймер у каждой позиции")]
        public CookTimer Timer;
    }

    /// <summary>
    /// То, что видят клиенты: без таймеров, только результат.
    /// Обновляется, когда что-то реально поменялось, а не каждый кадр.
    /// </summary>
    public struct BagView : IEquatable<BagView>
    {
        public ushort Product;
        public FoodState State;
        public ushort Count;
        public byte Cook;
        /// <summary>Прогресс до готовности 0..255 — для будильника над тарой.</summary>
        public byte Progress;
        /// <summary>Позиция в окне: 0 = вне окна, 1..255 = от нижней границы до верхней.</summary>
        public byte Window;

        public bool Equals(BagView o) =>
            Product == o.Product && State == o.State && Count == o.Count &&
            Cook == o.Cook && Progress == o.Progress && Window == o.Window;
    }

    /// <summary>
    /// СОДЕРЖИМОЕ ТАРЫ. Логика без сети — чтобы её можно было гонять в тестах.
    /// </summary>
    [Serializable]
    public class ContentBag
    {
        public List<BagEntry> Entries = new List<BagEntry>();

        public int TotalCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Entries.Count; i++) n += Entries[i].Count;
                return n;
            }
        }

        public bool IsEmpty => Entries.Count == 0;

        /// <summary>Добавить. Складываются только одинаковые И не начавшие
        /// готовиться: иначе сырая картошка унаследовала бы таймер варёной.</summary>
        public void Add(ushort product, FoodState state, int count, byte cook)
        {
            if (count <= 0) return;
            for (int i = 0; i < Entries.Count; i++)
            {
                BagEntry e = Entries[i];
                if (e.Product == product && e.State == state && !e.Timer.IsRunning)
                {
                    e.Cook = WeightedCook(e.Cook, e.Count, cook, count);
                    e.Count += count;
                    Entries[i] = e;
                    return;
                }
            }
            Entries.Add(new BagEntry { Product = product, State = state, Count = count, Cook = cook });
        }

        /// <summary>Прогнать содержимое через процесс. Каждая позиция по своему
        /// таймеру. Возвращает true, если хоть одна сменила состояние.</summary>
        public bool Tick(FoodProcess proc, float dt, FoodTransitionTable table)
        {
            bool changed = false;
            for (int i = 0; i < Entries.Count; i++)
            {
                BagEntry e = Entries[i];
                FoodState s = e.State;

                // Процесс к позиции неприменим — её таймер НЕ трогаем:
                // соль в супе не варится, но и не должна терять ничего.
                if (!e.Timer.IsRunning && !table.TryGet(e.Product, s, proc, out _)) continue;
                if (e.Timer.IsRunning && e.Timer.Process != proc) continue;

                CookEvent ev = CookTimer.Tick(ref e.Timer, ref s, e.Product, proc, dt, table, out float acc);
                if (e.Timer.InWindow || ev == CookEvent.Ready)
                    e.Cook = (byte)Mathf.RoundToInt(Mathf.Clamp01(acc) * 100f);
                if (ev == CookEvent.Spoiled) e.Cook = 0;

                if (s != e.State) { e.State = s; changed = true; }
                Entries[i] = e;
            }
            if (changed) Merge();
            return changed;
        }

        /// <summary>
        /// Схлопнуть одинаковые позиции. Только если таймеры совместимы:
        /// обе стоят, или обе идут одним процессом из одного исходного состояния.
        /// Иначе слияние подменило бы кому-то время готовки.
        /// </summary>
        internal void Merge()
        {
            for (int i = 0; i < Entries.Count; i++)
                for (int j = Entries.Count - 1; j > i; j--)
                {
                    BagEntry a = Entries[i], b = Entries[j];
                    if (a.Product != b.Product || a.State != b.State) continue;
                    if (a.Timer.IsRunning != b.Timer.IsRunning) continue;
                    if (a.Timer.IsRunning &&
                        (a.Timer.Process != b.Timer.Process || a.Timer.Origin != b.Timer.Origin ||
                         a.Timer.InWindow != b.Timer.InWindow)) continue;

                    a.Cook = WeightedCook(a.Cook, a.Count, b.Cook, b.Count);
                    a.Count += b.Count;
                    if (b.Timer.Spent > a.Timer.Spent) a.Timer.Spent = b.Timer.Spent;
                    Entries[i] = a;
                    Entries.RemoveAt(j);
                }
        }

        /// <summary>Убрать порции с конца списка — утечка, выливание.</summary>
        public int Remove(int portions)
        {
            int left = portions;
            for (int i = Entries.Count - 1; i >= 0 && left > 0; i--)
            {
                BagEntry e = Entries[i];
                int take = Mathf.Min(e.Count, left);
                e.Count -= take;
                left -= take;
                if (e.Count <= 0) Entries.RemoveAt(i);
                else Entries[i] = e;
            }
            return portions - left;
        }

        public Color BlendColor(FoodTransitionTable table)
        {
            float r = 0f, g = 0f, b = 0f, total = 0f;
            for (int i = 0; i < Entries.Count; i++)
            {
                ProductDef d = table.GetProduct(Entries[i].Product);
                if (d == null) continue;
                float w = Entries[i].Count;
                Color c = FoodStateInfo.IsSpoiled(Entries[i].State) ? d.BurntColor : d.BaseColor;
                r += c.r * w; g += c.g * w; b += c.b * w; total += w;
            }
            if (total <= 0.001f) return Color.gray;
            return new Color(r / total, g / total, b / total);
        }

        public void Clear() => Entries.Clear();

        /// <summary>Хватает ли содержимого на рецепт. State = None в требовании
        /// значит «в любом состоянии».</summary>
        public bool Satisfies(FoodRecipeDef r)
        {
            if (r == null || r.Needs == null || r.Needs.Count == 0) return false;
            for (int n = 0; n < r.Needs.Count; n++)
            {
                FoodNeed need = r.Needs[n];
                if (need.Product == null) return false;
                if (CountOf(need.Product.Id, need.State) < Mathf.Max(1, need.Count)) return false;
            }
            return true;
        }

        public int CountOf(ushort product, FoodState state)
        {
            int c = 0;
            for (int i = 0; i < Entries.Count; i++)
            {
                BagEntry e = Entries[i];
                if (e.Product == product && (state == FoodState.None || e.State == state)) c += e.Count;
            }
            return c;
        }

        /// <summary>Списать требования рецепта. Средняя прожарка списанного
        /// возвращается — пригодится для оценки блюда.</summary>
        public byte Consume(FoodRecipeDef r)
        {
            int cookSum = 0, taken = 0;
            for (int n = 0; n < r.Needs.Count; n++)
            {
                FoodNeed need = r.Needs[n];
                int left = Mathf.Max(1, need.Count);
                for (int i = Entries.Count - 1; i >= 0 && left > 0; i--)
                {
                    BagEntry e = Entries[i];
                    if (e.Product != need.Product.Id) continue;
                    if (need.State != FoodState.None && e.State != need.State) continue;
                    int take = Mathf.Min(left, e.Count);
                    cookSum += e.Cook * take;
                    taken += take;
                    e.Count -= take;
                    left -= take;
                    if (e.Count <= 0) Entries.RemoveAt(i); else Entries[i] = e;
                }
            }
            return taken > 0 ? (byte)(cookSum / taken) : (byte)0;
        }

        private static byte WeightedCook(byte a, int na, byte b, int nb)
        {
            int n = na + nb;
            return n <= 0 ? (byte)0 : (byte)Mathf.RoundToInt((a * na + b * nb) / (float)n);
        }
    }

    /// <summary>
    /// ТАРА В СЦЕНЕ — СЕТЕВАЯ ВЕРСИЯ.
    ///
    /// Сервер держит ContentBag с таймерами и шлёт клиентам компактный снимок
    /// (BagView) несколько раз в секунду, и только изменившиеся строки.
    ///
    /// ═══ ДВА РЕЖИМА ═══
    ///
    /// Absorbs = да (котёл, казан): продукт исчезает как объект (деспавн) и
    ///   становится строкой в Bag. Греется всё содержимое.
    /// Absorbs = нет (сковорода, духовка, вертел): куски лежат физически,
    ///   тара только греет тех, кто внутри триггера.
    ///
    /// ═══ НАГРЕВ ═══
    ///
    /// Если на объекте есть ITemperatureSource (PotThermal после переноса) —
    /// тара варит, пока температура не ниже порога. Иначе — флаг HeatOn,
    /// который ставит плита/костёр (или галка в инспекторе для проверки).
    ///
    /// Требует: NetworkObject. Коллайдер-триггер приёма продуктов и отдельный
    /// коллайдер полости (Inside Volume) для проверки погружения инструментов.
    /// </summary>
    public sealed class Cookware : NetworkBehaviour, IVesselContents
    {
        [Header("Описание")]
        public CookwareDef Def;

        [Header("Нагрев")]
        [Tooltip("Включён ли нагрев, если источника температуры нет. Ставит сервер.")]
        [SerializeField] private bool _heatOn;

        [Tooltip("С какой температуры тара начинает готовить (если есть ITemperatureSource). " +
                 "Для кастрюли ~95, для сковороды ~160.")]
        [SerializeField] private float _activeFromC = 95f;

        [Header("Горловина")]
        [Tooltip("Центр отверстия сверху — сюда сыплют станки и отсюда растёт горка. " +
                 "Пусто — центр полости (Inside Volume) или сам объект.")]
        [SerializeField] private Transform _mouth;

        public enum UpAxis : byte
        {
            [InspectorName("Угадать (ось, ближайшая к верху сейчас)")] Auto = 0,
            [InspectorName("+Y (зелёная)")] PlusY = 1,
            [InspectorName("+Z (синяя) — частый случай у моделей из Blender")] PlusZ = 2,
            [InspectorName("−Z")] MinusZ = 3,
            [InspectorName("+X (красная)")] PlusX = 4,
            [InspectorName("−X")] MinusX = 5,
            [InspectorName("−Y")] MinusY = 6,
        }

        [Tooltip("Какая ось МОДЕЛИ тары смотрит вверх, когда тара стоит правильно. " +
                 "Магнит у станка ставит тару этой осью вверх — даже если она упала набок. " +
                 "Включи режим Local у стрелок и посмотри, какая стрелка торчит из горловины.")]
        [SerializeField] private UpAxis _upAxis = UpAxis.Auto;

        [Header("Переполнение")]
        [Tooltip("С какой заполненности тара больше не принимает, доля от вместимости. " +
                 "1 — до краёв, 0.8 — на 80%. Всё сверх этого осыпается через борт.")]
        [Range(0.2f, 1f)][SerializeField] private float _overflowAt = 1f;
        [Tooltip("Префаб кучки (тот же FoodHeap, что у измельчителя) — в неё на полу " +
                 "собирается то, что осыпалось. Пусто — лишнее просто пропадает.")]
        [SerializeField] private FoodHeap _spillHeapPrefab;
        /// <summary>Префаб кучки этой тары — запасной для лопаты, если у неё свой не задан.</summary>
        /// <summary>v18.1: свой → общий (таблица веществ, Spawnable Prefabs) — лопата и мастерок тоже его берут.</summary>
        public FoodHeap SpillHeapPrefab => _spillHeapPrefab != null ? _spillHeapPrefab : (_defaultHeap != null ? _defaultHeap : FindHeapPrefab());

        // v17.5: у тары нет своего префаба кучки (ковш экскаватора) — берём любой из сцены,
        // иначе высыпанное просто пропадало
        private static FoodHeap _defaultHeap;
        private static bool _heapWarned;
        [Tooltip("Слой кучек — чтобы досыпать в уже лежащую у тары")]
        [SerializeField] private LayerMask _spillHeapMask = ~0;
        [Tooltip("Сколько кусочков срывается через борт при каждом переполнении (визуал)")]
        [Range(0, 8)][SerializeField] private int _spillDrops = 3;

        [Header("Поза для стыковки (надёжно)")]
        [Tooltip("Носик / острый край тары: пустой дочерний объект у носика. Магнит повернёт тару " +
                 "носиком только туда, куда разрешено на точке стыковки (например, не в станок).")]
        [SerializeField] private Transform _nose;
        [SerializeField, HideInInspector] private Quaternion _uprightRot = Quaternion.identity;
        [SerializeField, HideInInspector] private bool _hasUpright;

        /// <summary>Запомнена ли правильная поза («дном вниз»). Если да — магнит ставит
        /// тару ровно в неё и только поворачивает вокруг вертикали. Up Axis тогда не нужен.</summary>
        public bool HasUprightPose => _hasUpright;
        public Quaternion UprightRotation => _uprightRot;

        /// <summary>Направление на носик в осях модели (от опоры). Нет носика — вперёд модели.</summary>
        public Vector3 NoseLocal
        {
            get
            {
                if (_nose == null) return Vector3.forward;
                Vector3 d = transform.InverseTransformPoint(_nose.position);
                return d.sqrMagnitude > 1e-8f ? d : Vector3.forward;
            }
        }

        /// <summary>Позы нет — запомнить текущую (так тару поставили в сцене). Для духовки и другой большой тары.</summary>
        public void EnsureUprightPose()
        {
            if (_hasUpright) return;
            _uprightRot = transform.rotation;
            _hasUpright = true;
        }

        [ContextMenu("Запомнить: так тара стоит правильно (дном вниз)")]
        private void CaptureUpright()
        {
            // Поворот вокруг вертикали не важен — магнит его всё равно выберет сам.
            _uprightRot = transform.rotation;
            _hasUpright = true;
            Debug.Log($"[Тара] «{name}»: поза запомнена. Магнит будет ставить тару только так, " +
                      "поворачивая вокруг вертикали.", this);
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        [ContextMenu("Забыть позу")]
        private void ForgetUpright()
        {
            _hasUpright = false;
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        [Header("Внутренний объём")]
        [Tooltip("Коллайдер ПОЛОСТИ, а не стенок. Пусто — любой коллайдер на объекте.")]
        [SerializeField] private Collider _insideVolume;
        [SerializeField] private float _insideMargin = 0.03f;

        [Header("Приём")]
        [Tooltip("Что мгновенно происходит с продуктом при попадании в глотающую тару.\n" +
                 "Бутылку молока бросили в кастрюлю — оно «Налито», мешок муки — «Зачерпнуто». " +
                 "Без этого рецепт, которому нужно налитое молоко, не увидел бы бутылку.")]
        [SerializeField] private FoodProcess[] _applyOnEnter = { FoodProcess.Pour, FoodProcess.Scoop };

        [Header("Рецепты")]
        [Tooltip("Искать ли рецепты в этой таре. Тарелке и холодильнику не нужно.")]
        [SerializeField] private bool _cooksRecipes = true;

        [Header("Сеть")]
        [Tooltip("Сколько раз в секунду рассылать снимок содержимого")]
        [Range(1f, 20f)][SerializeField] private float _publishRate = 4f;

        [Header("Отладка")]
        [SerializeField] private bool _log = true;

        // ───────── сервер ─────────
        [SerializeField] private ContentBag _bag = new ContentBag();
        private readonly HashSet<FoodPiece> _loose = new HashSet<FoodPiece>();
        private readonly SyncVar<int> _rawFries = new(0);
        internal int RawFries => _rawFries.Value;

        internal int CookedFriesCount
        {
            get
            {
                var fries = FriesAssets.Get?.Product;
                return fries != null ? CountOf(fries.Id) : 0;
            }
        }

        internal bool HasCookedFries => CookedFriesCount > 0;

        private void PublishRawFries()
        {
            if (!IsServerInitialized) return;
            int sticks = 0;
            foreach (FoodPiece piece in _loose)
                if (PotatoChipPiece.IsRawStick(piece)) sticks++;
            if (_rawFries.Value != sticks) _rawFries.Value = sticks;
        }

        internal bool ServerTakeFries(out ushort product, out FoodState state, out byte cook)
        {
            product = 0;
            state = FoodState.None;
            cook = 0;
            var fries = FriesAssets.Get?.Product;
            if (!IsServerInitialized || fries == null ||
                (TryGetComponent(out PotLidSocket lid) && lid.HasLid)) return false;
            for (int i = _bag.Entries.Count - 1; i >= 0; i--)
            {
                BagEntry entry = _bag.Entries[i];
                if (entry.Product != fries.Id || entry.Count < FriesRecipe.SticksPerShovel) continue;
                product = entry.Product;
                state = entry.State;
                cook = entry.Cook;
                entry.Count -= FriesRecipe.SticksPerShovel;
                if (entry.Count == 0) _bag.Entries.RemoveAt(i);
                else _bag.Entries[i] = entry;
                Publish(true);
                return true;
            }
            return false;
        }
        // v184: поданные куски остаются сетевыми предметами и едут с тарелкой.
        internal readonly SyncList<ShashlikServingPiece> ServedShashlik = new SyncList<ShashlikServingPiece>();
        /// <summary>v161 (FPS): куски, которые не влезли: сколько было внутри и до какого времени не пробовать снова.</summary>
        private readonly Dictionary<FoodPiece, KeyValuePair<int, float>> _noRoom = new Dictionary<FoodPiece, KeyValuePair<int, float>>();
        private readonly Dictionary<FoodPiece, float> _noRoomLog = new Dictionary<FoodPiece, float>();
        private const float NoRoomRetry = 0.5f;
        /// <summary>v164: нарезанное («Кусочки») лежит в таре своими кусками, в содержимое — только измельчённое. false — как раньше (глотать).</summary>
        public static bool KeepCutWhole = true;

        /// <summary>v164: шаг рецепта забрал кусок, лежавший в таре собой. Сервер.</summary>
        public bool ServerConsumeLoose(FoodPiece p)
        {
            if (p == null || p.IsConsumed) return false;
            if (_loose.Remove(p) && (_rawFries.Value > 0 || PotatoChipPiece.IsRawStick(p)))
                PublishRawFries();
            if (!p.ServerTryConsume()) return false;
            p.ServerStopWork();
            if (p.NetworkObject != null && p.NetworkObject.IsSpawned) p.NetworkObject.Despawn();
            return true;
        }

        /// <summary>v164: сколько порций продукта лежит в таре НАРЕЗАННЫМИ кусками (не в содержимом).</summary>
        public int LooseCutCount(ushort product)
        {
            int n = 0;
            foreach (FoodPiece p in _loose)
                if (p != null && !p.IsConsumed && !p.IsHeld && p.ProductId == product && p.State == FoodState.Pieces) n += Mathf.Max(1, p.Count);
            return n;
        }
        private CookwareSoupFloat _soupFloat;
        private CookwareKeepWhole _keepWhole;       // v29.5: мясо лежит куском (бочка-корыто)
        /// <summary>v29.7: тара от стольких порций — «большая»: целые овощи и куски мяса в ней лежат штуками.</summary>
        public const int BigCapacity = 60;

        /// <summary>Куски, которые лежат/плавают в таре собой (не проглочены): сковорода, кастрюля-суп. Сервер.</summary>
        public IEnumerable<FoodPiece> Loose => IsServerInitialized ? _loose : ClientLoose();

        private IEnumerable<FoodPiece> ClientLoose()
        {
            foreach (FoodPiece piece in _loose) yield return piece;
            foreach (PomegranateFruit fruit in PomegranateFruit.SpawnedFruit)
                if (fruit != null && fruit.LoadedIn == this && !_loose.Contains(fruit)) yield return fruit;
        }
        internal bool HasLoosePieces => _loose.Count != 0;
        internal bool HasLooseOtherThanFries
        {
            get
            {
                foreach (FoodPiece piece in _loose)
                    if (piece != null && !piece.IsConsumed && !piece.IsHeld && !PotatoChipPiece.IsRawStick(piece))
                        return true;
                return false;
            }
        }

        /// <summary>Кусок лежит/плавает в таре — взять в «куски» (кастрюля-суп находит их сама, триггер не нужен). Сервер.</summary>
        public void ServerAdoptLoose(FoodPiece p)
        {
            if (p == null || p.IsConsumed || p.IsHeld || _loose.Contains(p)) return;
            _loose.Add(p);
            if (PotatoChipPiece.IsRawStick(p)) PublishRawFries();
            if (_log) Debug.Log($"[{Def?.Title}] «{p.Def?.Title}» в кастрюле куском — плавает, варится, в рецепте считается", this);
        }

        /// <summary>Убрать кусок (вынесли из кастрюли). Сервер.</summary>
        public void ServerDropLoose(FoodPiece p)
        {
            if (p == null || !_loose.Remove(p)) return;
            if (_rawFries.Value > 0) PublishRawFries();
            p.ServerStopWork();
        }

        /// <summary>
        /// Сколько порций продукта (или Alt) лежит в таре КУСКАМИ (не проглочено): для рецептов кастрюли-супа.
        /// need — только в этом состоянии (None — любое); dirty — грязные/испорченные (не в счёт, если cleanOnly).
        /// </summary>
        public int LooseCount(ushort product, ushort alt, FoodState need, bool cleanOnly, out int dirty)
        {
            dirty = 0;
            int have = 0;
            foreach (FoodPiece p in _loose)
            {
                if (p == null || p.IsConsumed || p.IsHeld) continue;
                ushort id = p.ProductId;
                if (id != product && (alt == 0 || id != alt)) continue;
                FoodState s = p.State;
                if (need != FoodState.None && id == product && s != need) continue;
                if (cleanOnly && (s == FoodState.Dirty || FoodStateInfo.IsSpoiled(s))) { dirty += p.Count; continue; }
                have += p.Count;
            }
            return have;
        }
        private readonly List<FoodPiece> _looseTmp = new List<FoodPiece>();
        private ITemperatureSource _temp;
        private float _publishTimer;

        // ───────── сеть ─────────
        private readonly SyncList<BagView> _view = new SyncList<BagView>();
        private readonly SyncVar<bool> _heatingNet = new SyncVar<bool>(false);
        /// <summary>Насколько содержимое сейчас взбалтывают 0..255 (вибратор, миксер) —
        /// для пены и пузырей у всех игроков. Сам затухает.</summary>
        private readonly SyncVar<byte> _agitationNet = new SyncVar<byte>(0);
        private float _agitation;

        /// <summary>Взбалтывание 0..1 (видят все) — пена, пузыри, дрожь поверхности.</summary>
        public float Agitation01 => _agitationNet.Value / 255f;

        /// <summary>Сколько порций продукта внутри (любое состояние). Работает везде.</summary>
        public int CountOf(ushort product)
        {
            if (base.IsServerInitialized) return _bag.CountOf(product, FoodState.None);
            int n = 0;
            for (int i = 0; i < _view.Count; i++) if (_view[i].Product == product) n += _view[i].Count;
            return n;
        }

        /// <summary>Взбалтывают: strength 0..1. Сервер.</summary>
        [Server]
        public void ServerAgitate(float strength)
        {
            _agitation = Mathf.Max(_agitation, Mathf.Clamp01(strength));
        }

        /// <summary>Забрать count порций КОНКРЕТНОГО продукта (любое состояние). Возвращает,
        /// сколько взято. Для взбивания: молоко → сливки → масло.</summary>
        [Server]
        /// <summary>
        /// v50: отбойник по таре — варёная картошка, лежащая ЦЕЛИКОМ (штуками), разминается в содержимое «Пюре» (6 порций на штуку).
        /// Сервер. Сколько порций размяли.
        /// </summary>
        public int ServerMashLooseBoiled()
        {
            if (_loose.Count == 0) return 0;
            var tmp = new List<FoodPiece>(_loose);
            int n = 0;
            foreach (FoodPiece p in tmp)
            {
                if (p == null || p.IsConsumed || p.IsHeld || p.Def == null || p.Def.Title == null) continue;
                if (!p.Def.Title.ToLowerInvariant().StartsWith("картоф")) continue;
                if (p.State != FoodState.Boiled && p.State != FoodState.Overcooked) continue;
                int count = Mathf.Max(1, p.Count);
                ushort id = p.ProductId; byte cook = p.Cook;
                if (!p.ServerTryConsume()) continue;
                _loose.Remove(p);
                ServerAddContent(id, FoodState.Puree, count, cook, false);
                if (p.NetworkObject != null && p.NetworkObject.IsSpawned) p.NetworkObject.Despawn();
                n += count;
            }
            return n;
        }

        /// <summary>v50: сменить состояние продукта в таре (картофель «Переготовлено» → «Варёное»). Сервер. Сколько порций сменили.</summary>
        public int ServerRestate(ushort product, FoodState from, FoodState to)
        {
            int n = 0;
            for (int i = 0; i < _bag.Entries.Count; i++)
            {
                BagEntry e = _bag.Entries[i];
                if (e.Product != product || e.State != from) continue;
                e.State = to; e.Timer = default;
                _bag.Entries[i] = e;
                n += e.Count;
            }
            if (n > 0) Publish(true);
            return n;
        }

        public int ServerTake(ushort product, int count)
        {
            int left = count;
            for (int i = _bag.Entries.Count - 1; i >= 0 && left > 0; i--)
            {
                BagEntry e = _bag.Entries[i];
                if (e.Product != product) continue;
                int take = Mathf.Min(left, e.Count);
                e.Count -= take;
                left -= take;
                if (e.Count <= 0) _bag.Entries.RemoveAt(i); else _bag.Entries[i] = e;
            }
            int taken = count - left;
            if (taken > 0)
            {
                TraceKazanEmpty(nameof(ServerTake), taken);
                Publish(true);
            }
            return taken;
        }

        // ───────────────────────── v23.27: сыпучее, растворённое в жидкости ─────────────────────────

        /// <summary>v23.27: сыпучее (сахар, мука, соль, какао, специи) в жидкости растворяется: мастерком не достать, кучкой не высыпается.</summary>
        public static bool DissolvesIn(ProductDef d, FoodState s)
            => d != null && s != FoodState.Frozen && FoodHeapLook.IsPowderName(d) && !FoodHeapLook.IsLiquid(d, s);

        /// <summary>v23.27: льётся (растворитель для сыпучего): молоко, вода, сливки, белок, жидкое тесто…</summary>
        public static bool IsSolvent(ProductDef d, FoodState s)
            => d != null && s != FoodState.Frozen && FoodHeapLook.IsLiquid(d, s);

        private float _dissolveAcc;

        /// <summary>v23.27: в таре есть жидкость, в которой растворяется сыпучее. Сервер (по содержимому).</summary>
        [Server]
        public bool ServerHasSolvent()
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return false;
            foreach (BagEntry e in _bag.Entries)
                if (e.Count > 0 && IsSolvent(db.Get(e.Product), e.State)) return true;
            return false;
        }

        /// <summary>v23.27: этот продукт сейчас растворён в жидкости этой тары (мастерком не взять, кучкой не высыпать). Сервер.</summary>
        [Server]
        public bool ServerIsDissolved(ushort product, FoodState state)
        {
            FoodDatabase db = FoodDatabase.Instance;
            return db != null && DissolvesIn(db.Get(product), state) && ServerHasSolvent();
        }

        /// <summary>
        /// v23.27: вылить/зачерпнуть count порций ЖИДКОСТИ product — растворённое сыпучее уходит вместе с ней
        /// (поровну с долей жидкости; последняя порция жидкости уносит всё). Унесённое — в carried (можно null). Сервер.
        /// </summary>
        [Server]
        public int ServerTakeLiquid(ushort product, int count, List<BagEntry> carried)
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return ServerTake(product, count);
            int solvBefore = 0, dis = 0;
            foreach (BagEntry e in _bag.Entries)
            {
                if (e.Count <= 0) continue;
                ProductDef d = db.Get(e.Product);
                if (IsSolvent(d, e.State)) solvBefore += e.Count;
                else if (DissolvesIn(d, e.State)) dis += e.Count;
            }
            int took = ServerTake(product, count);
            if (took <= 0 || dis <= 0 || solvBefore <= 0) return took;
            int share;
            if (solvBefore - took <= 0) { share = dis; _dissolveAcc = 0f; }
            else
            {
                _dissolveAcc += dis * (took / (float)solvBefore);
                share = Mathf.Min(dis, Mathf.FloorToInt(_dissolveAcc));
                _dissolveAcc -= share;
            }
            if (share <= 0) return took;
            int left = share;
            for (int i = _bag.Entries.Count - 1; i >= 0 && left > 0; i--)
            {
                BagEntry e = _bag.Entries[i];
                if (e.Count <= 0 || !DissolvesIn(db.Get(e.Product), e.State)) continue;
                int t = Mathf.Min(left, e.Count);
                e.Count -= t;
                left -= t;
                if (carried != null) carried.Add(new BagEntry { Product = e.Product, State = e.State, Count = t, Cook = e.Cook });
                if (e.Count <= 0) _bag.Entries.RemoveAt(i); else _bag.Entries[i] = e;
            }
            if (left < share)
            {
                TraceKazanEmpty(nameof(ServerTakeLiquid), took + share - left);
                Publish(true);
            }
            return took;
        }

        /// <summary>Какой рецепт идёт: индекс в FoodDatabase.Recipes, −1 — никакой.</summary>
        private readonly SyncVar<short> _recipeNet = new SyncVar<short>(-1);
        /// <summary>Прогресс рецепта 0..255.</summary>
        private readonly SyncVar<byte> _recipeProgressNet = new SyncVar<byte>(0);

        // сервер: идущий рецепт
        private FoodRecipeDef _recipe;
        private float _recipeSpent;
        private float _recipeIdle;

        /// <summary>Содержимое сменилось (для визуала жидкости и HUD).</summary>
        public event Action ContentsChanged;
        readonly SyncVar<int> _chashu=new SyncVar<int>(0);
        internal readonly SyncVar<bool> ChashuBoiling=new(false);
        Transform pastaPile;
        int pastaShown;
        void DrawPastaPile()
        {
            if(!IsClientInitialized || !RamenPrep.Tray(this))return;
            var a=PastaProfile.Ramen;
            if(!a || !a.DirectPress || !a.Ribbon)return;
            int wide=CountOf(a.Ribbon.Id);
            int n=Mathf.Min(a.Portions,wide>0?wide:CountOf(a.Raw.Id));
            int stamp=wide>0?-n:n;
            if(stamp==pastaShown)return;
            if(pastaPile && (stamp<0)!=(pastaShown<0)){Destroy(pastaPile.gameObject);pastaPile=null;}
            pastaShown=stamp;
            if(!pastaPile && n>0)
            {
                pastaPile=new GameObject("Свежая лапша").transform;
                pastaPile.SetParent(transform,false);
                var b=InsideVolume?InsideVolume.bounds:new Bounds(MouthPoint,Vector3.one);
                var up=InsideVolume?InsideVolume.transform.up:Vector3.up;
                var forward=Vector3.ProjectOnPlane(InsideVolume?InsideVolume.transform.forward:transform.forward,up);
                if(forward.sqrMagnitude<.01f)forward=Vector3.ProjectOnPlane(transform.right,up);
                pastaPile.rotation=Quaternion.LookRotation(forward,up);
                float depth=InsideVolume is BoxCollider cavity?cavity.size.y*Mathf.Abs(cavity.transform.lossyScale.y)*.5f:b.extents.y;
                pastaPile.position=b.center-up*Mathf.Max(0,depth-.095f);
                var part=wide>0?a.WideNest:a.Nest;
                for(int i=0;i<a.Portions;i++)
                {
                    var g=new GameObject("Порция "+i);
                    g.transform.SetParent(pastaPile,false);
                    float radius=.39f*Mathf.Min(.99f,Mathf.Min(b.extents.x,b.extents.z))*(i%3==0?.42f:1f);
                    float angle=i*2.4f;
                    g.transform.position=pastaPile.position+pastaPile.rotation*
                        new Vector3(Mathf.Cos(angle)*radius,.031f*i,Mathf.Sin(angle)*radius);
                    g.transform.localRotation=Quaternion.Euler(7*Mathf.Sin(angle),i*137,7*Mathf.Cos(angle));
                    var s=g.transform.lossyScale;
                    g.transform.localScale=new Vector3(1.46f/Mathf.Max(.001f,Mathf.Abs(s.x)),.72f/Mathf.Max(.001f,Mathf.Abs(s.y)),1.24f/Mathf.Max(.001f,Mathf.Abs(s.z)));
                    g.AddComponent<MeshFilter>().sharedMesh=part.GetComponent<MeshFilter>().sharedMesh;
                    g.AddComponent<MeshRenderer>().sharedMaterials=part.GetComponent<MeshRenderer>().sharedMaterials;
                }
            }
            if(pastaPile)for(int i=0;i<pastaPile.childCount;i++)pastaPile.GetChild(i).gameObject.SetActive(i<n);
        }
        Transform pastaClumps;
        void PastaVisual()
        {
            if(!IsClientInitialized || (!pastaClumps && PastaStep.Value==0))return;
            var a=PastaProfile.Ramen;
            if(!a || !RamenPrep.Tray(this) || PastaStep.Value<=0 || CountOf(a.Soda.Id)==0)
            {
                if(pastaClumps)pastaClumps.gameObject.SetActive(false);
                return;
            }
            if(!pastaClumps)
            {
                pastaClumps=new GameObject("Noodle dough preview").transform;
                pastaClumps.SetParent(transform,false);
                for(int i=0;i<9;i++)
                {
                    var g=new GameObject("Dough");
                    g.transform.SetParent(pastaClumps,false);
                    g.AddComponent<MeshFilter>().sharedMesh=a.Steps[0];
                    g.AddComponent<MeshRenderer>().sharedMaterial=a.Dough;
                }
            }
            pastaClumps.gameObject.SetActive(true);
            float f=Mathf.Clamp01(PastaStep.Value/(10f*a.MixTime));
            var bounds=InsideVolume?InsideVolume.bounds:new Bounds(MouthPoint,Vector3.one);
            pastaClumps.position=bounds.center-Vector3.up*bounds.extents.y*.48f;
            pastaClumps.rotation=Quaternion.identity;
            for(int i=0;i<9;i++)
            {
                var clump=pastaClumps.GetChild(i);
                float r=i==0?0:Mathf.Min(bounds.extents.x,bounds.extents.z)*.61f*(1-f);
                clump.position=pastaClumps.position+Quaternion.Euler(0,i*45,0)*Vector3.right*r;
                float size=i==0?Mathf.Lerp(.2f,1,f):Mathf.Lerp(.24f,.44f,f)*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.6f,1,f)));
                var scale=pastaClumps.lossyScale;
                clump.localScale=new Vector3(size/Mathf.Max(.001f,Mathf.Abs(scale.x)),size/Mathf.Max(.001f,Mathf.Abs(scale.y)),size/Mathf.Max(.001f,Mathf.Abs(scale.z)));
            }
        }
        internal readonly SyncVar<int> TareStatus=new(0);
        internal float TareScan;
        internal float TareGrinding,PastaTime,PastaStirUntil;
        internal void SpawnPasta(GameObject go)=>Spawn(go);
        // Individual boil clocks. The oldest portion comes out first.
        readonly Queue<float> ramenStarts=new();
        readonly SyncVar<int> ramenCount=new(),ramenTicks=new();
        readonly SyncVar<bool> boilingEggs=new(),ramenHot=new();
        float ramenClock;
        internal bool HasRamenBatch=>ramenCount.Value>0;
        internal bool RamenWater=>RamenPrep.Active && TryGetComponent<CookwareSoupFloat>(out _) &&
            TryGetComponent<CookwareHeat>(out _) && CountOf(Tonkotsu.Get.Water.Id)>=10 &&
            CountOf(Tonkotsu.Get.Water.Id)==TotalCount;
        internal bool StartRamenPortion(bool egg)
        {
            if(!IsServerInitialized || !RamenWater || !RamenServing.Get || ramenStarts.Count>=12 ||
               (HasRamenBatch && boilingEggs.Value!=egg))return false;
            boilingEggs.Value=egg;
            ramenStarts.Enqueue(ramenClock);
            ramenCount.Value=ramenStarts.Count;
            UpdateRamenTime();
            return true;
        }
        internal bool DropNest(FoodPiece p,PlayerHand hand=null)
        {
            var a=PastaProfile.Ramen;
            if(!a || !p || p.IsConsumed || !p.Def || (p.Def!=a.Raw && p.Def!=a.Ribbon))return false;
            if(!HasRamenBatch && !RamenWater)return false;
            var part=p.StackCount>0?p.TopStackPiece:p;
            if(!part || part.IsConsumed || part.Def!=p.Def || p.IsStacked || part.Count!=1 ||
                (part!=p && !hand) || !StartRamenPortion(false))return true;
            if(hand && part==p)hand.ServerDrop(Vector3.zero);
            if((part!=p && !p.ServerReleaseStackPiece(part)) || !ServerConsumeLoose(part))
            {
                // All entries are equivalent here except their insertion time.
                int n=ramenStarts.Count-1;
                for(int i=0;i<n;i++)ramenStarts.Enqueue(ramenStarts.Dequeue());
                ramenStarts.Dequeue();ramenCount.Value=n;UpdateRamenTime();
            }
            return true;
        }
        void UpdateRamenTime()
        {
            ramenTicks.Value=ramenStarts.Count==0?0:Mathf.Min(410,Mathf.FloorToInt((ramenClock-ramenStarts.Peek())*10));
        }
        void BoilRamen()
        {
            if(!HasRamenBatch)return;
            var heat=GetComponent<CookwareHeat>();
            ramenHot.Value=heat && RamenWater && heat.FireC>0 && heat.TemperatureC>=heat.BoilPointC-.6f;
            if(!ramenHot.Value)return;
            ramenClock+=Time.deltaTime;
            UpdateRamenTime();
        }
        internal string RamenTimer()
        {
            float t=ramenTicks.Value*.1f;
            bool egg=boilingEggs.Value;
            string stage=egg?(t<22?"до 22 с":t<=28?"мягкий желток":"вкрутую"):
                t<17?"до 17 с":t<=25?"идеальная":t<=40?"мягкая":"разваренная";
            string action=t>=(egg?22:17)?"ЛКМ лопатой · 1 шт.":ramenHot.Value?"Варится":"Нужна кипящая чистая вода";
            return $"{(egg?"Яйца":"Лапша")} · {ramenCount.Value}/12 · первая порция {t:0.0} с · {stage}\n{action}";
        }
        internal ProductDef ScoopRamen(out bool firm)
        {
            firm=false;
            if(!IsServerInitialized || ramenStarts.Count==0)return null;
            var pasta=PastaProfile.Ramen;
            int t=ramenTicks.Value;
            bool egg=boilingEggs.Value;
            if(t<(egg?220:170))return null;
            var product=egg?RamenServing.Get.Egg:t<=250?pasta.Done:t<=400?pasta.Soft:pasta.Ruined;
            if(!product)return null;
            firm=egg && t>280;
            ramenStarts.Dequeue();ramenCount.Value=ramenStarts.Count;
            if(!HasRamenBatch)ramenClock=0;
            UpdateRamenTime();return product;
        }
        readonly List<GameObject> ramenFloaters=new();
        CookwareLiquidVisual ramenWaterView;
        bool shownEggs;
        void DrawRamenBatch()
        {
            if(!IsClientInitialized || (!HasRamenBatch && ramenFloaters.Count==0))return;
            int n=ramenCount.Value;
            bool egg=boilingEggs.Value;
            if(egg!=shownEggs || n==0)
            {
                foreach(var obj in ramenFloaters)if(obj)Destroy(obj);
                ramenFloaters.Clear();shownEggs=egg;
            }
            if(n==0 || !RamenServing.Get || !PastaProfile.Ramen)return;
            if(!ramenWaterView)ramenWaterView=GetComponentInChildren<CookwareLiquidVisual>();
            Vector3 center=MouthPoint;
            float radius=.65f;
            if(ramenWaterView)
            {
                radius=ramenWaterView.RadiusAtRimWorld*.62f;
                if(ramenWaterView.TryGetSurfaceY(center,out float level))center.y=level;
                else center.y-=.25f;
            }
            var model=egg?RamenServing.Get.Boiled:PastaProfile.Ramen.Nest;
            if(!model)return;
            while(ramenFloaters.Count<n)
            {
                var obj=new GameObject("Ramen portion");
                obj.transform.SetParent(transform,false);
                obj.AddComponent<MeshFilter>().sharedMesh=model.GetComponent<MeshFilter>().sharedMesh;
                obj.AddComponent<MeshRenderer>().sharedMaterials=model.GetComponent<MeshRenderer>().sharedMaterials;
                ramenFloaters.Add(obj);
            }
            Vector3 s=transform.lossyScale;
            float size=egg?Mathf.Min(.93f,radius*1.9f/Mathf.Sqrt(n)):1f;
            Vector3 scale=Vector3.Scale(model.transform.localScale,new Vector3(size/Mathf.Max(.001f,Mathf.Abs(s.x)),
                size/Mathf.Max(.001f,Mathf.Abs(s.y)),size/Mathf.Max(.001f,Mathf.Abs(s.z))));
            for(int i=0;i<ramenFloaters.Count;i++)
            {
                var obj=ramenFloaters[i];obj.SetActive(i<n);
                if(i>=n)continue;
                float t=Time.time+i*1.7f;
                var r=Quaternion.Euler(0,137.5f*i+Time.time*4f,0);
                obj.transform.localScale=scale;
                var pos=center+r*Vector3.right*(radius*Mathf.Sqrt((i+.15f)/n));
                pos.y+=.013f*Mathf.Sin(t*2)-(egg?.13f*size:0);
                obj.transform.SetPositionAndRotation(pos,r*Quaternion.Euler(egg?75:0,0,6*Mathf.Sin(t)));
            }
        }
        RamenBowl ramenView;
        internal RamenBowl Dish(bool pouring=false)
        {
            if(!TryGetComponent<BorschBowl>(out _) || !RamenServing.Get || !PastaProfile.Ramen)return null;
            if(!pouring && CountOf(PastaProfile.Ramen.Tare.Id)==0 && !(ramenView && ramenView.InUse))return null;
            if(!ramenView)
            {
                var layout=RamenServing.Get.Bowl;
                if(!layout || layout.GetComponent<NetworkObject>())return null;
                ramenView=Instantiate(layout,transform,false).GetComponent<RamenBowl>();
                ramenView.transform.localScale=Vector3.one*1.14f;
            }
            return ramenView;
        }
        internal readonly SyncVar<int> BedState=new(100020020);
        internal readonly SyncVar<int> CreamTime=new(0);
        float creamSeconds;
        int creamFrame=-1;
        internal bool WhipCustard(float dt)
        {
            if(!IsServerInitialized || !CoffeePrep.A || !CoffeePrep.A.Custard)return false;
            var a=CoffeePrep.A;
            if(CountOf(a.Custard.Id)>0)return true;
            if(!CoffeePrep.Ingredients(this))return false;
            if(creamFrame==Time.frameCount)return true;
            creamFrame=Time.frameCount;
            creamSeconds+=Mathf.Clamp(dt,0,.25f);
            int tenth=Mathf.FloorToInt(creamSeconds*10);
            if(CreamTime.Value!=tenth)CreamTime.Value=tenth;
            if(creamSeconds>=6)
            {
                foreach(var d in new[]{a.Cream,a.Yolk,a.Sugar})ServerTake(d.Id,CountOf(d.Id));
                ServerAddPinch(a.Custard.Id,FoodState.Poured,12,100,false);
            }
            return true;
        }
        internal readonly SyncVar<int> CoffeeTick=new(0);
        CoffeePrep.Batch coffeeBatch;
        internal bool CoffeeWork(int tool,float dt)
        {
            if(!IsServerInitialized)return false;
            if(!CoffeePrep.Owns(this))
            {
                if(coffeeBatch!=null){coffeeBatch=null;CoffeeTick.Value=0;}
                return false;
            }
            return (coffeeBatch??=new CoffeePrep.Batch()).Work(this,tool,dt);
        }
        internal readonly SyncVar<int> AsianStage=new(0);
        internal bool AsianInUse;
        AsianPrep.Batch asianBatch;
        internal bool AsianWork(int tool,float dt)
        {
            if(!IsServerInitialized)return false;
            if(!AsianPrep.Owns(this))
            {
                if(asianBatch!=null){asianBatch=null;AsianStage.Value=0;}
                return false;
            }
            (asianBatch??=new AsianPrep.Batch()).Work(this,tool,dt);
            return true;
        }
        internal readonly SyncVar<int> PastaCloud=new(0);
        internal int PastaMode,PastaTotal;
        internal readonly SyncVar<int> PastaStep=new(0);
        internal readonly SyncVar<int> ChashuGarlic=new(0);
        internal int ChashuStatus {get=>_chashu.Value;set{if(_chashu.Value!=value)_chashu.Value=value;}}
        internal float GarlicWork;
        readonly SyncVar<int> _ramen = new SyncVar<int>(0);
        internal int Ramen { get=>_ramen.Value; set { if(_ramen.Value!=value)_ramen.Value=value; } }

        // ───────── чтение ─────────
        /// <summary>Сколько строк в снимке содержимого. Работает с любой стороны.</summary>
        public int ViewCount => _view.Count;

        /// <summary>Строка снимка: что, в каком состоянии, сколько, прогресс.</summary>
        public BagView GetView(int index) => _view[index];
        /// <summary>Серверная правда. На клиенте пусто.</summary>
        public ContentBag Bag => _bag;
        /// <summary>Идёт ли готовка прямо сейчас (видят все).</summary>
        public bool IsHeating => _heatingNet.Value;

        public bool HeatOn => _heatOn;

        /// <summary>Какой рецепт сейчас готовится (видят все). null — никакой.</summary>
        public FoodRecipeDef ActiveRecipe
        {
            get { FoodDatabase db = FoodDatabase.Instance; return db != null ? db.RecipeAt(_recipeNet.Value) : null; }
        }

        /// <summary>Прогресс рецепта 0..1 (видят все).</summary>
        // v88: шаг отбойника из CookRecipeBook; этот байт читает только визуал.
        private readonly SyncVar<byte> _potatoVisualPhase = new SyncVar<byte>(0);
        internal byte PotatoVisualPhase => _potatoVisualPhase.Value < 64 ? _potatoVisualPhase.Value : (byte)0;
        // Disjoint ranges let clients see a change in recipe even at the same mixing progress.
        internal const int MixStart = 64, BadMixStart = 96;
        internal int CutletMixStep => _potatoVisualPhase.Value >= MixStart ? _potatoVisualPhase.Value - MixStart : -1;
        private readonly SyncVar<byte> _tatinMixProgress = new(0);
        private readonly SyncVar<uint> _tatinMixLoose = new(0);
        private float _tatinMixUntil;
        internal byte TatinMixProgress => _tatinMixProgress.Value;
        internal uint TatinMixLoose => _tatinMixLoose.Value;

        internal void PublishTatinMixProgress(int percent)
        {
            if (!IsServerInitialized) return;
            _tatinMixUntil = Time.time + TatinRules.MixIdle;
            byte value = (byte)percent;
            if (_tatinMixProgress.Value != value) _tatinMixProgress.Value = value;
        }

        internal void PublishPotatoVisualPhase(byte phase)
        {
            if (IsServerInitialized && _potatoVisualPhase.Value != phase) _potatoVisualPhase.Value = phase;
        }

        public float RecipeProgress01 => _recipeProgressNet.Value / 255f;

        /// <summary>Рецепт завершён. Сервер. Аргументы: рецепт, средняя прожарка
        /// списанного. Сюда подпишутся звук, оценка блюда, FloorMess.</summary>
        public event Action<FoodRecipeDef, byte> ServerRecipeDone;

        // ───────── IVesselContents ─────────
        /// <summary>Сколько реально принимает: вместимость × порог переполнения.</summary>
        public int Capacity => Def != null ? Mathf.Max(1, Mathf.FloorToInt(Def.Capacity * _overflowAt)) : 0;
        public int TotalCount
        {
            get
            {
                if (base.IsServerInitialized) return _bag.TotalCount;
                int n = 0;
                for (int i = 0; i < _view.Count; i++) n += _view[i].Count;
                return n;
            }
        }
        public bool IsEmpty => TotalCount == 0;
        public int FreeSpace => Mathf.Max(0, Capacity - TotalCount);
        public float Fill01 => Capacity > 0 ? Mathf.Clamp01(TotalCount / (float)Capacity) : 0f;
        public bool IsFull => Capacity > 0 && TotalCount >= Capacity;

        /// <summary>Вся тара в сцене — станкам не нужно искать физикой: у тары
        /// в руках коллайдеры выключены, и OverlapSphere её бы не увидел.</summary>
        public static readonly System.Collections.Generic.List<Cookware> All =
            new System.Collections.Generic.List<Cookware>();

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        /// <summary>Ось модели, которая должна смотреть вверх. Vector3.zero — угадывать.</summary>
        public Vector3 LocalUp
        {
            get
            {
                switch (_upAxis)
                {
                    case UpAxis.PlusY: return Vector3.up;
                    case UpAxis.PlusZ: return Vector3.forward;
                    case UpAxis.MinusZ: return Vector3.back;
                    case UpAxis.PlusX: return Vector3.right;
                    case UpAxis.MinusX: return Vector3.left;
                    case UpAxis.MinusY: return Vector3.down;
                    default: return Vector3.zero;
                }
            }
        }

        /// <summary>Триггер полости (Receive). Может быть null.</summary>
        public Collider InsideVolume => _insideVolume;

        /// <summary>Центр горловины в мире.</summary>
        public Vector3 MouthPoint
        {
            get
            {
                if (_mouth != null) return _mouth.position;
                if (_insideVolume != null)
                {
                    Bounds b = _insideVolume.bounds;
                    return new Vector3(b.center.x, b.max.y, b.center.z);
                }
                return transform.position;
            }
        }

        internal bool IsBankaTray => name == "banka1" || name.StartsWith("banka1 (", System.StringComparison.Ordinal)
            || name == "banka1(Clone)" || (Def != null && Def.name == "Cookware_Tray");

        private static CookwareDef _trayDefault;

        private void RestoreTraySettings()
        {
            if (!IsBankaTray) return;
            if (_insideVolume == null) _insideVolume = transform.Find("Receive")?.GetComponent<Collider>();
            if (Def != null) return;
            // Параметры Cookware_Tray из исходной сцены. Только для экземпляра со сломанной ссылкой.
            if (_trayDefault == null)
            {
                _trayDefault = ScriptableObject.CreateInstance<CookwareDef>();
                _trayDefault.name = "Cookware_Tray";
                _trayDefault.hideFlags = HideFlags.HideAndDontSave;
                _trayDefault.Title = "Корыто";
                _trayDefault.Kind = CookwareKind.Storage;
                _trayDefault.Capacity = 160;
                _trayDefault.HeatProcess = FoodProcess.None;
                _trayDefault.NeedsHeatSource = false;
                _trayDefault.Absorbs = true;
                _trayDefault.BlendsColor = true;
            }
            Def = _trayDefault;
        }

        private void Awake()
        {
            RestoreTraySettings();
            if(AsianPrep.Tray(this) && !TryGetComponent<TapiocaCut>(out _))gameObject.AddComponent<TapiocaCut>();
            if (!Application.isBatchMode && (IsBankaTray || Def?.Title == "Корыто") &&
                !TryGetComponent<RyumkaGate>(out _) && !TryGetComponent<SherbetTrayView>(out _))
                gameObject.AddComponent<SherbetTrayView>();
            if (_spillHeapPrefab != null && _defaultHeap == null) _defaultHeap = _spillHeapPrefab;
            _temp = GetComponent<ITemperatureSource>();
            _soupFloat = GetComponent<CookwareSoupFloat>();
            _keepWhole = GetComponent<CookwareKeepWhole>();
            if (SherbetAssets.Get != null && TryGetComponent<RyumkaGate>(out _) &&
                !TryGetComponent<SherbetPress>(out _)) gameObject.AddComponent<SherbetPress>();
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _view.OnChange += OnViewChanged;
        }

        public override void OnStopNetwork()
        {
            base.OnStopNetwork();
            _view.OnChange -= OnViewChanged;
        }

        public override void OnStopServer()
        {
            for (int i = ServedShashlik.Count - 1; i >= 0; i--)
            {
                NetworkObject piece = ServedShashlik[i].Piece;
                if (piece != null && piece.IsSpawned) piece.Despawn();
            }
            ServedShashlik.Clear();
            CookRecipeBook.ClearSpoilage(this);
            base.OnStopServer();
        }

        private void OnViewChanged(SyncListOperation op, int index, BagView oldItem, BagView newItem, bool asServer)
        {
            if (asServer && base.IsClientInitialized) return;
            _contentsDirty = true;                    // v23.1 (FPS): одно событие на кадр, а не на каждую строку списка
        }

        private bool _contentsDirty;
        private PlovPlateLook _plovPlateLook;
        private SherbetGlassLook _sherbetGlassLook;

        public override void OnStartClient()
        {
            base.OnStartClient();
            _contentsDirty = true;
        }

        private void LateUpdate()
        {
            if (!_contentsDirty) return;
            _contentsDirty = false;
            ContentsChanged?.Invoke();
            if (base.IsClientInitialized && !Application.isBatchMode)
            {
                bool platedPlov = PlovKitchenAssets.OnPlate(this) >= PlovKitchenAssets.PlatePortions;
                if (platedPlov && _plovPlateLook == null) _plovPlateLook = gameObject.AddComponent<PlovPlateLook>();
                if (_plovPlateLook != null) _plovPlateLook.Draw(this, platedPlov);
                bool hasSherbet = SherbetAssets.Get?.Drink is ProductDef sherbet && CountOf(sherbet.Id) > 0;
                if (hasSherbet && _sherbetGlassLook == null && SherbetGlassLook.IsGlass(this))
                    _sherbetGlassLook = gameObject.AddComponent<SherbetGlassLook>();
                if (_sherbetGlassLook != null) _sherbetGlassLook.Refresh(hasSherbet);
            }
        }

        // ───────────────────────── ПОГРУЖЕНИЕ ─────────────────────────

        /// <summary>Точка внутри полости, с отступом от стенок? Считается
        /// одинаково везде — геометрия общая.</summary>
        public bool IsInside(Vector3 worldPoint)
        {
            Collider c = _insideVolume != null ? _insideVolume : GetComponent<Collider>();
            if (c == null) return false;

            Vector3 closest = c.ClosestPoint(worldPoint);
            if ((closest - worldPoint).sqrMagnitude > 0.0000001f) return false;

            if (_insideMargin <= 0f) return true;
            Bounds b = c.bounds;
            b.Expand(-_insideMargin * 2f);
            return b.Contains(worldPoint);
        }

        // ───────────────────────── СЕРВЕР ─────────────────────────

        /// <summary>Включить/выключить огонь. Зовёт плита, костёр, отладка.
        /// Выключение НЕ сбрасывает таймеры: вернёшь на огонь — доварится.</summary>
        [Server]
        public void ServerSetHeat(bool on) => _heatOn = on;

        /// <summary>Снять с огня. Позиции помнят своё время.</summary>
        [Server]
        public void ServerTakeOff() => _heatOn = false;

        /// <summary>v29.8: фильтр приёма кусков (ковш техники: целое не берёт — только клещи / грейфер).</summary>
        public System.Predicate<FoodPiece> PutFilter;
        private float _carcassLogAt;

        /// <summary>Положить продукт из мира.</summary>
        [Server]
        public bool ServerPut(FoodPiece item)
        {
            if(CoffeePrep.VegPlate(this) || CoffeePrep.Served(this) || CoffeeBrew.Locked(this))return false;
            if (Def == null || item == null || item.IsHeld || item.IsConsumed) return false;
            if(AsianFinish.Serving(this)!=0 || AsianInUse)return false;
            if(AsianPrep.Get && item.Def==AsianPrep.Get.Dough)
                return AsianPrep.Get.Pearls && AsianPrep.Tray(this) && IsEmpty && !HasLoosePieces &&
                    item.Count==1 && ServerAbsorbPiece(item,1);
            if(Dish() is RamenBowl ramenBowl)return ramenBowl.Add(item);
            if(DropNest(item))return true;
            if (PutFilter != null && !PutFilter(item)) return false;
            if (TryGetComponent(out TatinPan tart) && tart.ServerCatchApple(item, out bool acceptedApple)) return acceptedApple;
            if (Def.Absorbs && CookRecipeBook.Kvass.TryRuskPortions(this, item, out ProductDef rusks, out int ruskCount))
                return ServerAbsorbPiece(item, ruskCount, rusks);
            // v29.8: целую тушу (ещё не распилена на куски) в тару не кладут — она остаётся тушей
            FoodCarcass carcass = item.GetComponent<FoodCarcass>();
            if (carcass != null && carcass.PartsLeft > 3)
            {
                if (_log && Time.time >= _carcassLogAt) { _carcassLogAt = Time.time + 3f; Debug.Log($"[{Def.Title}] туша целиком в тару не лезет — сначала распили на куски (осталось {carcass.PartsLeft})", this); }
                return false;
            }
            if (TryGetComponent(out PlovPot kazan) && kazan.isActiveAndEnabled &&
                PlovKitchenAssets.Get is PlovKitchenAssets plov)
            {
                ProductDef ingredient = plov.IsOnion(item.Def) ? plov.Onion :
                    item is MeatCut cut && cut.Species == MeatSpecies.Beef && cut.IsSlab ? plov.Beef : null;
                if (ingredient != null || plov.IsIngredientPiece(item.ProductId))
                {
                    if (kazan.Closed) return false;
                    return ServerAbsorbPiece(item, item.Count, ingredient);
                }
            }
            // v32: остаток туши (1–3 куска: окорок, пара окороков) — лежит в таре целым, мульчер перемелет; в кубики не рассыпается
            if (carcass != null && Def.Absorbs)
            {
                if (_loose.Add(item) && _log) Debug.Log($"[{Def.Title}] кусок туши лежит целым — перемели мульчером", this);
                return true;
            }

            // Продукт сам решает, как ему попасть в тару (какао-зёрна: сырые лежат
            // куском и жарятся, обжаренные уходят в тару порциями).
            IFoodPutHandler putHandler = item.GetComponent<IFoodPutHandler>();
            if (putHandler != null && putHandler.ServerHandlePut(this, out bool handledPut)) return handledPut;

            if (!Def.Absorbs)
            {
                _loose.Add(item);
                return true;
            }
            if (item.TryGetComponent<CinnamonStick>(out _))
            {
                _loose.Add(item);
                return true;
            }
            // v164: НАРЕЗАННОЕ (кольца лука, ломти мяса, дольки лимона — «Кусочки») лежит в таре САМО, своими кусками.
            // Тара глотает в содержимое только измельчённое: фарш, тёртое, пюре, жидкое, сыпучее. Рецепт считает такие куски
            // (как плавающие в супе), а шаг рецепта (перемешать) забирает их в свой продукт.
            if (KeepCutWhole && item.State == FoodState.Pieces)
            {
                if (_loose.Add(item) && _log) Debug.Log($"[{Def.Title}] «{item.Def?.Title}» нарезан — лежит кусками (в содержимое уходит только измельчённое)", this);
                return true;
            }
            // v55: клюква горстями лежит ягодами (в любой таре), пока её не раздавят — ногами в рюмке или отбойником
            if (CookwareKeepWhole.IsWholeBerry(item))
            {
                if (_loose.Add(item) && _log) Debug.Log($"[{Def.Title}] клюква лежит ягодами — дави ногами (прыжками) или отбойником", this);
                return true;
            }
            // v30: мякиш батоном лежит целым — впитывает молоко из тары, набухает и сам расползается (CutletsDirector)
            if (CookwareKeepWhole.IsWholeCrumb(item) || (CookwareKeepWhole.IsSwollenCrumb(item) && _agitation < SwollenMixAgitation))
            {
                if (_loose.Add(item) && _log) Debug.Log($"[{Def.Title}] мякиш лежит батоном — залей молоком, впитает и разбухнет", this);
                return true;
            }
            // v29.5: тара держит куски мяса целыми (их потом мелют мульчером прямо в ней)
            if (_keepWhole == null) _keepWhole = GetComponent<CookwareKeepWhole>();      // мог появиться позже (ковш экскаватора)
            if ((_keepWhole != null && _keepWhole.Keeps(item)) ||
                (_keepWhole == null && Def.Capacity >= BigCapacity && CookwareKeepWhole.DefaultKeeps(item)))
            {
                if (_loose.Add(item) && _log) Debug.Log($"[{Def.Title}] «{item.Def?.Title}» лежит куском — смели мульчером", this);
                return true;
            }
            // Кастрюля-суп (Cookware Soup Float): целые куски не глотаем — плавают собой, варятся, их можно достать.
            if (_soupFloat != null && _soupFloat.KeepsWhole(item))
            {
                _loose.Add(item);
                if (_log) Debug.Log($"[{Def.Title}] «{item.Def?.Title}» плавает куском (суп) — варится, можно достать", this);
                return true;
            }

            return ServerAbsorbPiece(item, item.Count);
        }

        private bool ServerAbsorbPiece(FoodPiece item, int count, ProductDef asProduct = null)
        {
            int over = _bag.TotalCount + count - Capacity;
            if (over > 0 && !ServerDisplaceLiquid(over))
            {
                // v161 (FPS): не влезло — запомнить: OnTriggerStay звал это КАЖДЫЙ шаг физики, и лог «не влезло» сыпался каждый кадр
                _noRoom[item] = new KeyValuePair<int, float>(_bag.TotalCount, Time.time + NoRoomRetry);
                if (_log && (!_noRoomLog.TryGetValue(item, out float at) || Time.time >= at))
                {
                    _noRoomLog[item] = Time.time + 3f;
                    Debug.Log($"[{Def.Title}] не влезло: {item} (внутри {_bag.TotalCount} из {Capacity})", this);
                }
                return false;
            }

            if (!item.ServerTryConsume()) return false;

            // Продукт мог быть под инструментом — фиксируем, что успело выйти.
            item.ServerStopWork();
            ushort id = asProduct != null ? asProduct.Id : item.ProductId;
            _bag.Add(id, EnterState(id, item.State), count, item.Cook);
            if (_log)
            {
                Vector3 ip = item.transform.position;
                string where = _insideVolume != null
                    ? $" · коллайдер «{_putVia}», {Vector3.Distance(ip, _insideVolume.bounds.center):0.00} м от центра полости «{_insideVolume.name}»"
                    : "";
                string placed = asProduct != null ? $"{asProduct.Title} ×{count}" : item.ToString();
                Debug.Log($"[{Def.Title}] положили {placed} · внутри {_bag.TotalCount}{where}", this);
            }
            _putVia = null;

            // Сетевой объект уничтожается ТОЛЬКО деспавном. Destroy на
            // клиентах оставил бы «призраков», а на сервере сломал бы спавн.
            item.NetworkObject.Despawn();
            Publish(true);
            return true;
        }

        /// <summary>
        /// Вытеснение: кинули в полную кастрюлю морковку — столько же воды выплёскивается
        /// через край (брызги, лужа). Только жидкость; если жидкости не хватает — false, ничего не трогаем.
        /// </summary>
        [Server]
        private bool ServerDisplaceLiquid(int portions)
        {
            if (portions <= 0) return true;
            FoodDatabase db = FoodDatabase.Instance;
            int liquid = 0;
            foreach (BagEntry e in _bag.Entries)
                if (IsLiquidHere(e.Product, db != null ? db.Get(e.Product) : null, e.State)) liquid += e.Count;
            if (liquid < portions) return false;

            int left = portions;
            for (int i = _bag.Entries.Count - 1; i >= 0 && left > 0; i--)
            {
                BagEntry e = _bag.Entries[i];
                if (!IsLiquidHere(e.Product, db != null ? db.Get(e.Product) : null, e.State)) continue;
                int take = Mathf.Min(left, e.Count);
                e.Count -= take;
                left -= take;
                if (e.Count <= 0) _bag.Entries.RemoveAt(i); else _bag.Entries[i] = e;
                ServerSpillOver(e.Product, e.State, take, e.Cook);
            }
            if (_log) Debug.Log($"[{Def?.Title}] вытеснено через край: {portions} порц. жидкости", this);
            return true;
        }

        /// <summary>
        /// Положить содержимое без предмета: кучка упала в тару, лопата
        /// высыпала, измельчитель выдал.
        ///
        /// spillOverflow = true (обычно): что не влезло — осыпается через борт
        /// (кусочки летят с края, на полу рядом растёт кучка). Возвращает ВСЁ
        /// количество — тара «забрала» его: часть внутрь, часть на пол.
        /// spillOverflow = false: возвращает, сколько влезло, остальное — у того, кто сыпал.
        /// </summary>
        [Server]
        public int ServerAddContent(ushort product, FoodState state, int count, byte cook, bool spillOverflow = true)
        {
            if (Def == null || count <= 0) return 0;
            if(CoffeeBrew.Drink(product))return CoffeeBrew.Serve(this,product,count,cook);
            if(CoffeePrep.VegPlate(this) || CoffeePrep.Served(this) || CoffeeBrew.Locked(this))return 0;
            int asianPut=AsianFinish.Put(this,product,state,count,cook);
            if(asianPut>=0)return asianPut;
            if(Dish(PastaProfile.IsTare(product) && TotalCount==0) is RamenBowl ramenBowl)return ramenBowl.Pour(product,count);
            if (FiloFinish.IsSyrup(product) && TryGetComponent<BakeTray>(out var glazePan))
                return FiloFinish.Pour(glazePan,count,Vector2.zero);
            if (TryGetComponent(out TatinPan tart) && tart.ServerCatchApples(product, state, count, out int apples)) return apples;
            // Добавки (сахар, мука, соль, закваска, яйца) места не занимают — влезают и в полную тару.
            FoodDatabase adb = FoodDatabase.Instance;
            ProductDef added = adb != null ? adb.Get(product) : null;
            if (SherbetAssets.Get?.Drink is ProductDef sherbet && SherbetAssets.IsIce(added) &&
                SherbetGlassLook.IsGlass(this) && CountOf(sherbet.Id) > 0)
            {
                foreach (BagEntry entry in _bag.Entries)
                    if (SherbetAssets.IsIce(adb.Get(entry.Product))) return 0;
                return ServerAddPinch(product, state, 1, cook, false);
            }
            if (FoodUnits.IsAdditive(added, state))
                return ServerAddPinch(product, state, count, cook);
            int free = Capacity - _bag.TotalCount;
            int add = Mathf.Clamp(free, 0, count);
            if (add > 0)
            {
                _bag.Add(product, EnterState(product, state), add, cook);
                if (_log) Debug.Log($"[{Def.Title}] +{add} · внутри {_bag.TotalCount}/{Capacity}", this);
                Publish(true);
            }
            int rest = count - add;
            if (rest <= 0 || !spillOverflow) return add;

            ServerSpillOver(product, state, rest, cook);
            return count;
        }

        /// <summary>
        /// ЩЕПОТКА: закваска, соль, специи — места в таре не занимает, поэтому
        /// сыпется и в полное ведро. Ещё — замена 1:1 (сливки → сметана), когда
        /// тара полная и обычное добавление не влезло бы.
        /// </summary>
        [Server]
        public int ServerAddPinch(ushort product, FoodState state, int count, byte cook = 0, bool log = true)
        {
            if (Def == null || count <= 0) return 0;
            _bag.Add(product, EnterState(product, state), count, cook);
            if (_log && log) Debug.Log($"[{Def.Title}] +{count} (щепотка/замена) · внутри {_bag.TotalCount}/{Capacity}", this);
            Publish(true);
            return count;
        }

        /// <summary>
        /// Переполнено: лишнее осыпается через борт. Все видят, как кусочки
        /// срываются с края; на полу у тары растёт (или досыпается) кучка.
        /// </summary>
        [Server]
        public void ServerSpillOver(ushort product, FoodState state, int count, byte cook)
        {
            if (count <= 0) return;
            if (_log) Debug.Log($"[{Def?.Title}] переполнено — {count} порц. через борт", this);

            // Сторона, через которую сыплется: случайная по горизонтали.
            float a = UnityEngine.Random.value * Mathf.PI * 2f;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            float half = HalfSizeAlong(dir);
            Vector3 mouth = MouthPoint;
            Vector3 rim = mouth + dir * (half * 0.9f);

            if (TatinDough.IsDough(product) &&
                TatinDough.SpillChunk(this, product, count, cook, FloorBeside(mouth + dir * (half + .15f)))) return;

            // Замешанное большое тесто (пельменное) — вываливается КОМОМ теста (катать катком), а не кучкой.
            if (DoughSheetDump.ServerTryDump(this, product, state, count, rim, dir)) return;

            // Жидкость через край — лужа и брызги, а не кучка.
            FoodDatabase ldb = FoodDatabase.Instance;
            ProductDef pdef = ldb != null ? ldb.Get(product) : null;
            if (IsLiquidHere(product, pdef, state))
            {
                RpcLiquidSpillFx(rim, dir, Mathf.Min(4 + count * 2, 14));
                CookwareSpill spill = GetComponent<CookwareSpill>();
                LiquidPuddle puddle = spill != null ? spill.PuddlePrefab : null;
                if (puddle != null) LiquidPuddle.ServerAddAt(puddle, product, FloorBeside(mouth + dir * (half + 0.15f)), count);
                return;
            }

            if (_spillDrops > 0) RpcSpillFx(rim, dir, Mathf.Min(_spillDrops + count / 3, 8));

            DropHeap(product, state, count, cook, FloorBeside(mouth + dir * (half + 0.15f)));
        }

        /// <summary>
        /// v17.5: высыпали (наклон/переворот тары — CookwareSpill): кучка ложится туда, куда долетело,
        /// а всем — струйка пыли и комков цвета продукта от края до земли.
        /// </summary>
        [Server]
        public void ServerSpillOverAt(ushort product, FoodState state, int count, byte cook, Vector3 rim, Vector3 outward, Vector3 land)
        {
            if (count <= 0) return;
            if (TatinDough.IsDough(product) &&
                TatinDough.SpillChunk(this, product, count, cook, FloorBeside(land))) return;
            FoodDatabase ldb = FoodDatabase.Instance;
            ProductDef pdef = ldb != null ? ldb.Get(product) : null;
            if (pdef != null && pdef.Title == "Тесто фило" && DoughSheetDump.IsSheetDough(product,state,out _))
            {
                if (!DoughSheetDump.ServerTryDump(this,product,state,count,rim,outward))
                    ServerAddPinch(product,state,count,cook,false);
                return;
            }
            if (IsLiquidHere(product, pdef, state) || DoughSheetDump.ServerTryDump(this, product, state, count, rim, outward))
            {
                ServerSpillOver(product, state, count, cook);
                return;
            }
            Color c = pdef != null ? FoodColors.Of(pdef, state) : new Color(0.45f, 0.28f, 0.18f);
            CookwareLiquidVisual lv = GetComponentInChildren<CookwareLiquidVisual>();
            if (lv != null && lv.TryGetRole(product, out CookwareLiquidVisual.Role role)
                && (role == CookwareLiquidVisual.Role.Paste || role == CookwareLiquidVisual.Role.Floating)) c = lv.SurfaceColor;
            RpcDumpFx(rim, outward, land, c);
            DropHeap(product, state, count, cook, FloorBeside(land));
        }

        private void DropHeap(ushort product, FoodState state, int count, byte cook, Vector3 floor)
        {
            FoodHeap prefab = SpillHeapPrefab;
            if (prefab == null) prefab = FindHeapPrefab();
            if (prefab == null)
            {
                if (!_heapWarned) { _heapWarned = true; Debug.LogWarning($"[{Def?.Title}] высыпанное некуда положить: нет префаба кучки (FoodHeap) ни у тары, ни в Spawnable Prefabs — назначь Spill Heap Prefab", this); }
                return;
            }
            FoodHeap h = FoodHeap.ServerDropOnFloor(prefab, product, state, count, cook, 50, floor, 0.45f, _spillHeapMask);   // v18.1: вливается в большую рядом
            if (_log && h != null && Time.time >= _heapLogAt)
            {
                _heapLogAt = Time.time + 1f;
                Debug.Log($"[{Def?.Title}] высыпано на пол: кучка «{h.name}» в {floor} (префаб «{prefab.name}»)", this);
            }
            else if (h == null && !_heapWarned) { _heapWarned = true; Debug.LogWarning($"[{Def?.Title}] кучка на полу не создалась (точка {floor})", this); }
        }

        private static float _heapLogAt;

        /// <summary>v17.6: префаб кучки из Spawnable Prefabs FishNet (если ни у одной тары не назначен).</summary>
        private static FoodHeap FindHeapPrefab()
        {
            if (_defaultHeap != null) return _defaultHeap;
            FoodSubstanceTable tab = FoodSubstanceTable.Instance;            // v18: общий префаб кучки из таблицы веществ
            if (tab != null && tab.FloorHeapPrefab != null) { _defaultHeap = tab.FloorHeapPrefab; return _defaultHeap; }
            FishNet.Managing.NetworkManager nm = FishNet.InstanceFinder.NetworkManager;
            if (nm == null || nm.SpawnablePrefabs == null) return null;
            int n = nm.SpawnablePrefabs.GetObjectCount();
            for (int i = 0; i < n; i++)
            {
                FishNet.Object.NetworkObject nob = nm.SpawnablePrefabs.GetObject(true, i);
                FoodHeap fh = nob != null ? nob.GetComponent<FoodHeap>() : null;
                if (fh != null) { _defaultHeap = fh; Debug.Log($"[Тара] префаб кучки взят из Spawnable Prefabs: «{fh.name}»"); return fh; }
            }
            return null;
        }

        [ObserversRpc]
        private void RpcDumpFx(Vector3 rim, Vector3 outward, Vector3 land, Color c)
        {
            CookwareLiquidVisual lv = GetComponentInChildren<CookwareLiquidVisual>();
            float size = lv != null ? Mathf.Clamp(lv.RadiusAtRimWorld, 0.1f, 0.8f) : 0.3f;
            CCPowderFx.Fall(rim, outward, land, c, size);
        }

        /// <summary>Жидкость тут: LiquidAnchor тары считает продукт жидкостью, или это «налитое».</summary>
        private bool IsLiquidHere(ushort product, ProductDef def, FoodState state)
        {
            if (TatinDough.IsDough(product)) return false;
            CookwareLiquidVisual lv = GetComponentInChildren<CookwareLiquidVisual>();
            if (lv != null && lv.TryGetRole(product, out CookwareLiquidVisual.Role role))
                return role != CookwareLiquidVisual.Role.Paste && role != CookwareLiquidVisual.Role.Floating;
            return FoodHeapLook.IsLiquid(def, state);
        }

        /// <summary>Перелив жидкости: брызги и капли с края (у всех).</summary>
        [ObserversRpc]
        private void RpcLiquidSpillFx(Vector3 rim, Vector3 dir, int drops)
        {
            CookwareLiquidVisual lv = GetComponentInChildren<CookwareLiquidVisual>();
            Color c = lv != null ? lv.LiquidColor : Color.white;
            LiquidFx.Splash(rim, (dir + Vector3.up * 0.6f).normalized, c, drops, 0.02f, 1.2f);
            if (lv != null) lv.Ripple(rim - dir * 0.05f);
        }

        [ObserversRpc]
        private void RpcSpillFx(Vector3 rim, Vector3 dir, int drops)
        {
            CookwareHeapVisual v = GetComponentInChildren<CookwareHeapVisual>();
            if (v != null) v.SpillFx(rim, dir, drops);
        }

        /// <summary>Полуразмер тары по горизонтали в сторону dir (по габаритам мешей).</summary>
        private float HalfSizeAlong(Vector3 dir)
        {
            Bounds b = default(Bounds);
            bool any = false;
            foreach (Renderer r in GetComponentsInChildren<Renderer>())
            {
                if ((r.gameObject.hideFlags & HideFlags.DontSave) != 0) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (!any) return 0.3f;
            Vector3 e = b.extents;
            return Mathf.Abs(dir.x) * e.x + Mathf.Abs(dir.z) * e.z;
        }

        /// <summary>Пол рядом с тарой (луч вниз мимо самой тары).</summary>
        private Vector3 FloorBeside(Vector3 from)
        {
            RaycastHit[] hits = Physics.RaycastAll(from + Vector3.up * 0.5f, Vector3.down, 6f, ~0,
                                                   QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Vector3 p = from;
            foreach (RaycastHit h in hits)
            {
                if (h.transform.IsChildOf(transform)) continue;
                if (h.collider.GetComponentInParent<FoodHeap>() != null) continue;
                if (h.distance < best) { best = h.distance; p = h.point; }
            }
            return p;
        }

        /// <summary>
        /// Зачерпнуть сверху: лопата, мастерок, половник. Берёт из ОДНОЙ
        /// позиции (верхней — последней добавленной), чтобы в лопате не
        /// смешалось сырое с тёртым. Возвращает, сколько взято.
        /// </summary>
        [Server]
        public int ServerTakeTop(int max, out ushort product, out FoodState state, out byte cook)
        {
            product = 0; state = FoodState.None; cook = 0;
            if (max <= 0 || _bag.IsEmpty) return 0;

            int i = _bag.Entries.Count - 1;
            // v23.27: сахар/мука, растворённые в жидкости, «сверху» не лежат — сверху жидкость (мастерком сахар из молока не достать)
            FoodDatabase tdb = FoodDatabase.Instance;
            if (tdb != null && ServerHasSolvent())
            {
                int k = i;
                while (k >= 0 && DissolvesIn(tdb.Get(_bag.Entries[k].Product), _bag.Entries[k].State)) k--;
                if (k >= 0) i = k;
            }
            BagEntry e = _bag.Entries[i];
            int take = Mathf.Min(max, e.Count);
            product = e.Product;
            state = e.State;
            cook = e.Cook;

            e.Count -= take;
            if (e.Count <= 0) _bag.Entries.RemoveAt(i);
            else _bag.Entries[i] = e;

            if (_log) Debug.Log($"[{Def?.Title}] зачерпнули {take} · осталось {_bag.TotalCount}", this);
            TraceKazanEmpty(nameof(ServerTakeTop), take);
            Publish(true);
            return take;
        }

        /// <summary>v29.9: крыса в таре — портит n порций сверху (становятся «Испортилось»). Сервер.</summary>
        [Server]
        public int ServerSpoilPortions(int n)
        {
            if (n <= 0 || _bag.IsEmpty) return 0;
            int left = n;
            for (int i = _bag.Entries.Count - 1; i >= 0 && left > 0; i--)
            {
                BagEntry e = _bag.Entries[i];
                if (FoodStateInfo.IsSpoiled(e.State)) continue;
                int take = Mathf.Min(left, e.Count);
                e.Count -= take; left -= take;
                if (e.Count <= 0) _bag.Entries.RemoveAt(i); else _bag.Entries[i] = e;
                _bag.Add(e.Product, FoodState.Spoiled, take, 0);
            }
            foreach (FoodPiece p in _loose) if (p != null && !p.IsConsumed) p.ServerDirty(0.3f);
            int done = n - left;
            if (done > 0) { if (_log) Debug.Log($"[{Def?.Title}] крыса испортила {done} порц.", this); Publish(true); }
            return done;
        }

        /// <summary>Прогнать содержимое процессом снаружи — миксер в ведре,
        /// отбойник в тазике. Зовёт FoodTool на сервере.</summary>
        [Server]
        public bool ServerTick(FoodProcess proc, float dt)
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null || _bag.IsEmpty) return false;
            // Рецепт важнее переходов: пока миксер взбивает сливки в масло,
            // сами сливки не должны успеть превратиться во что-то своё.
            if (TickRecipe(proc, dt, db)) return true;
            bool changed = _bag.Tick(proc, dt, db.Table);
            if (changed && _log) Debug.Log($"[{Def?.Title}] {Describe()}", this);
            if (changed) Publish(true);
            return changed;
        }

        public void ServerClear()
        {
            if (!base.IsServerInitialized) return;
            int removed = _bag.TotalCount;
            _bag.Clear();
            TraceKazanEmpty(nameof(ServerClear), removed);
            Publish(true);
        }

        internal bool ServerReplaceContents(ProductDef product, FoodState state, int count, byte cook = 0)
        {
            if (!base.IsServerInitialized || Def == null || product == null || product.Id == 0 ||
                count <= 0 || _bag.IsEmpty) return false;
            FoodState entered = EnterState(product.Id, state);
            _bag.Entries[0] = new BagEntry { Product = product.Id, State = entered, Count = count, Cook = cook };
            if (_bag.Entries.Count > 1) _bag.Entries.RemoveRange(1, _bag.Entries.Count - 1);
            _dissolveAcc = 0f;
            Publish(true);
            return true;
        }

        public int ServerSpill(float fraction01)
        {
            if (!base.IsServerInitialized || _bag.IsEmpty) return 0;
            int n = Mathf.CeilToInt(_bag.TotalCount * Mathf.Clamp01(fraction01));
            int removed = _bag.Remove(n);
            if (removed > 0)
            {
                TraceKazanEmpty(nameof(ServerSpill), removed);
                Publish(true);
            }
            return removed;
        }

        private void TraceKazanEmpty(string action, int removed)
        {
            if (removed <= 0 || !_bag.IsEmpty || !TryGetComponent(out PlovPot kazan) ||
                !kazan.isActiveAndEnabled || !kazan.IsCookingBatch) return;
            CookwareLiquidVisual liquid = GetComponentInChildren<CookwareLiquidVisual>();
            Vector3 localUp = LocalUp;
            Vector3 up = liquid != null ? liquid.transform.up :
                localUp == Vector3.zero ? transform.up : transform.rotation * localUp;
            float tilt = Vector3.Angle(up, Vector3.up);
            Debug.LogWarning($"[Плов] Казан «{name}» опустел · {action} · {removed} порц. · этап {kazan.Current} · наклон {tilt:0}°.", this);
        }

        Transform bruleeView,vegView;
        private void Update()
        {
            if(IsClientInitialized && CoffeePrep.VegPlate(this))
            {
                if(!vegView)vegView=CoffeePrep.VegLook(this);
            }
            else if(vegView){Destroy(vegView.gameObject);vegView=null;}
            if(IsClientInitialized && CoffeePrep.Served(this))
            {
                if(!bruleeView)bruleeView=CoffeePrep.PlateLook(this);
            }
            else if(bruleeView){Destroy(bruleeView.gameObject);bruleeView=null;}
            if(IsClientInitialized && CoffeeBrew.Locked(this) && !TryGetComponent<CoffeeFoamView>(out _))gameObject.AddComponent<CoffeeFoamView>();
            DrawRamenBatch();
            if(IsClientInitialized && (CoffeePrep.Pan(this) || CoffeePrep.Tray(this)) && !TryGetComponent<CoffeeBeanView>(out _))
                gameObject.AddComponent<CoffeeBeanView>();
            if(IsClientInitialized && AsianStage.Value>0 && !TryGetComponent<AsianPrepView>(out _))
                gameObject.AddComponent<AsianPrepView>();
            DrawPastaPile();
            PastaVisual();
            if (!base.IsServerInitialized || Def == null) return;

            BoilRamen();
            if (_tatinMixProgress.Value != 0 && Time.time >= _tatinMixUntil) _tatinMixProgress.Value = 0;

            // Взбалтывание затухает само за ~полсекунды без подпитки.
            if (_agitation > 0f) _agitation = Mathf.Max(0f, _agitation - Time.deltaTime * 2f);
            byte ag = (byte)Mathf.RoundToInt(_agitation * 255f);
            if (Mathf.Abs(ag - _agitationNet.Value) > 12 || (ag == 0 && _agitationNet.Value != 0)) _agitationNet.Value = ag;

            bool heating = IsHeatActive();
            if (_heatingNet.Value != heating) _heatingNet.Value = heating;
            PruneLoose();
            RecheckLoose();

            if(Time.time>=TareScan)
            {
                TareScan=Time.time+.15f;
                RamenPrep.Scan(this);
            }
            RamenPrep.ResetIfChanged(this);
            if(CoffeeWork(0,Time.deltaTime) || AsianWork(0,Time.deltaTime))heating=false;
            if (RamenPrep.Sauce(this) || ChashuStatus!=0 || Ramen!=0 || (ViewCount==1 && Tonkotsu.Liquid(GetView(0).Product))) heating=false;
            if (heating && Def.HeatProcess != FoodProcess.None)
            {
                float dt = Time.deltaTime;
                FoodDatabase db = FoodDatabase.Instance;
                if (db != null && !_bag.IsEmpty && TickRecipe(Def.HeatProcess, dt, db)) { }
                else if (db != null && !_bag.IsEmpty && _bag.Tick(Def.HeatProcess, dt, db.Table))
                {
                    if (_log) Debug.Log($"[{Def.Title}] {Describe()}", this);
                    Publish(true);
                }
                TickLoose(dt);
            }
            else if (_loose.Count > 0 && _wasHeatingLoose)
            {
                // Огонь погас под сковородой — куски снимаем с процесса,
                // иначе они «доварились» бы, когда снова включат.
                // v29.9: ОДИН раз при погасании. Раньше звалось каждый кадр холодной тары и
                // сбрасывало любую работу над кусками в ней — мойку, чистку миксером и шлифмашинкой.
                StopLoose();
            }
            _wasHeatingLoose = heating && Def.HeatProcess != FoodProcess.None;

            // Рецепт, который перестали «делать» (выключили миксер, сняли с огня),
            // через секунду бросается. Время НЕ копится втихую.
            if (_recipe != null)
            {
                _recipeIdle += Time.deltaTime;
                if (_recipeIdle > 1f) StopRecipe();
            }

            _publishTimer -= Time.deltaTime;
            if (_publishTimer <= 0f)
            {
                _publishTimer = 1f / Mathf.Max(1f, _publishRate);
                Publish(false);
            }
        }

        private bool IsHeatActive()
        {
            if (!Def.NeedsHeatSource) return true;
            // Своя температура (PotThermal у кастрюли) — главнее: её греют костёр/плита.
            if (_temp != null) return _temp.TemperatureC >= _activeFromC;
            // Иначе костёр присылает температуру напрямую (затухает за полсекунды без неё).
            if (Time.time < _externalUntil) return _externalC >= _activeFromC;
            return _heatOn;
        }

        private float _externalC;
        private float _externalUntil;

        /// <summary>Температура тары от внешнего источника (костёр), °C. Для HUD и оценки.</summary>
        public float ExternalTemperatureC => Time.time < _externalUntil ? _externalC : 0f;

        /// <summary>Костёр греет тару: присылать каждый кадр/тик, пока тара стоит над огнём. Сервер.</summary>
        [Server]
        public void ServerSetExternalTemperature(float celsius)
        {
            _externalC = celsius;
            _externalUntil = Time.time + 0.5f;
        }

        private bool _wasHeatingLoose;
        /// <summary>v30: набухший мякиш уходит в общую массу только когда тару МЕШАЮТ (миксер 0.85, мульчер 0.9, кувалда 0.8),
        /// а не когда в неё льют молоко (0.4–0.6).</summary>
        private const float SwollenMixAgitation = 0.75f;
        private float _recheckLooseAt;
        private readonly List<FoodPiece> _recheckTmp = new List<FoodPiece>();

        /// <summary>v29.9: кусок лежал целым (батон с коркой, нечищеный лук), а теперь правило его не держит
        /// (корку сняли → «Мякиш») — тара глотает его в содержимое.</summary>
        // v165: КУСОК ВЫНУЛИ — ОН БОЛЬШЕ НЕ В ТАРЕ. Взятый в руку предмет гасит свои коллайдеры, и «вышел из триггера»
        // Unity не присылает: кусок оставался в списке тары. Бросил его на пол — тара считала его своим: рецепт его видел,
        // «спокойная физика» (CookwareLooseCalm) замораживала его на месте относительно тары и возила за ней («телепорт в тару»),
        // а старая тара ещё и глотала его в содержимое прямо с пола. Теперь: в руке — сразу вон из списка; лежит не у полости — вон.
        private float _pruneAt;
        private readonly List<FoodPiece> _pruneTmp = new List<FoodPiece>();

        private void PruneLoose()
        {
            if (_loose.Count == 0) return;
            bool full = Time.time >= _pruneAt;
            if (full) _pruneAt = Time.time + 0.25f;
            _pruneTmp.Clear();
            foreach (FoodPiece p in _loose)
            {
                if (p == null || p.IsConsumed || p.IsHeld) { _pruneTmp.Add(p); continue; }
                if (full && !NearMe(p)) _pruneTmp.Add(p);
            }
            foreach (FoodPiece p in _pruneTmp)
            {
                _loose.Remove(p);
                if (p != null && !p.IsConsumed) p.ServerStopWork();
            }
            if (_pruneTmp.Count > 0 && _rawFries.Value > 0) PublishRawFries();
        }

        /// <summary>Кусок у полости тары (касается её с запасом) — или плавает в супе.</summary>
        private bool NearMe(FoodPiece p)
        {
            if (_soupFloat != null && _soupFloat.Inside(p)) return true;
            Collider vol = _insideVolume != null ? _insideVolume : GetComponent<Collider>();
            // тару несут — её коллайдеры погашены, границ нет: куски едут вместе с тарой, их не выкидываем
            if (vol != null && (!vol.enabled || !vol.gameObject.activeInHierarchy)) return true;
            if (p is PomegranateFruit fruit) return fruit.IsInVessel(this);
            Bounds zone = vol != null ? vol.bounds : new Bounds(transform.position, Vector3.one * 2f);
            zone.Expand(0.4f);
            Collider pc = p.GetComponentInChildren<Collider>();
            return pc != null ? zone.Intersects(pc.bounds) : zone.Contains(p.transform.position);
        }

        private void RecheckLoose()
        {
            if (_loose.Count == 0 || !Def.Absorbs || Time.time < _recheckLooseAt) return;
            _recheckLooseAt = Time.time + 0.5f;
            if (_keepWhole == null) _keepWhole = GetComponent<CookwareKeepWhole>();
            PlovKitchenAssets plov = TryGetComponent(out PlovPot kazan) && kazan.isActiveAndEnabled && !kazan.Closed
                ? PlovKitchenAssets.Get : null;
            _recheckTmp.Clear();
            foreach (FoodPiece p in _loose)
            {
                if (p == null || p.IsConsumed || p.IsHeld) continue;
                if (plov != null && plov.IsOnion(p.Def))
                {
                    if (NearMe(p)) _recheckTmp.Add(p);
                    continue;
                }
                bool keep = p.TryGetComponent<WellingtonBeef>(out _) || p.TryGetComponent<ChashuPiece>(out _) || p is PomegranateFruit || p.TryGetComponent<CinnamonStick>(out _) ||
                            (KeepCutWhole && p.State == FoodState.Pieces) || p.GetComponent<FoodCarcass>() != null || CookwareKeepWhole.IsWholeBerry(p) || CookwareKeepWhole.IsWholeCrumb(p) || (CookwareKeepWhole.IsSwollenCrumb(p) && _agitation < SwollenMixAgitation) ||
                            (_keepWhole != null ? _keepWhole.Keeps(p) : (Def.Capacity >= BigCapacity && CookwareKeepWhole.DefaultKeeps(p)));
                if (!keep && (_soupFloat == null || !_soupFloat.KeepsWhole(p))) _recheckTmp.Add(p);
            }
            foreach (FoodPiece p in _recheckTmp)
            {
                _loose.Remove(p);
                if (!ServerPut(p)) _loose.Add(p);
            }
        }

        private void TickLoose(float dt)
        {
            if (_loose.Count == 0) return;
            _looseTmp.Clear();
            _looseTmp.AddRange(_loose);
            bool fryPan = TryGetComponent(out CodOilPan oilPan) && oilPan.isActiveAndEnabled;
            foreach (FoodPiece p in _looseTmp)
            {
                if (p == null || p.IsConsumed || p.IsHeld) { _loose.Remove(p); continue; }
                if (p.TryGetComponent<WellingtonBeef>(out _) || (fryPan && PotatoChipPiece.IsRawStick(p))) continue;
                p.ServerAddWork(Def.HeatProcess, dt);
            }
        }

        private void StopLoose()
        {
            foreach (FoodPiece p in _loose)
                if (p != null) p.ServerStopWork();
        }

        /// <summary>Состояние продукта сразу после попадания в тару.</summary>
        private FoodState EnterState(ushort product, FoodState state)
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null || _applyOnEnter == null) return state;
            for (int i = 0; i < _applyOnEnter.Length; i++)
                if (db.Table.TryGet(product, state, _applyOnEnter[i], out FoodTransition t))
                    return t.To;
            return state;
        }

        /// <summary>
        /// Шаг рецепта. true — рецепт идёт и забрал этот процесс себе.
        ///
        /// Рецепт стартует, когда содержимого хватает и процесс совпал.
        /// Докинули лишнего — не мешает. Вынули нужное — рецепт сброшен.
        /// </summary>
        private bool TickRecipe(FoodProcess proc, float dt, FoodDatabase db)
        {
            if (!_cooksRecipes || proc == FoodProcess.None) return false;

            if (_recipe != null && (_recipe.Process != proc || !_bag.Satisfies(_recipe)))
                StopRecipe();

            if (_recipe == null)
            {
                IReadOnlyList<FoodRecipeDef> all = db.Recipes;
                for (int i = 0; i < all.Count; i++)
                {
                    FoodRecipeDef r = all[i];
                    if (r == null || r.Process != proc || !_bag.Satisfies(r)) continue;
                    // Есть такой же рецепт в новой книге (CookRecipeBook) — варит она, старый молчит.
                    if (CookRecipeBook.HasBookRecipe(r.Title)) continue;
                    _recipe = r;
                    _recipeSpent = 0f;
                    _recipeNet.Value = (short)i;
                    if (_log) Debug.Log($"[{Def?.Title}] начат рецепт «{r.Title}» ({r.Seconds:0} с)", this);
                    break;
                }
                if (_recipe == null) return false;
            }

            _recipeIdle = 0f;
            _recipeSpent += dt;
            float p = _recipe.Seconds > 0.01f ? Mathf.Clamp01(_recipeSpent / _recipe.Seconds) : 1f;
            byte pb = (byte)Mathf.RoundToInt(p * 255f);
            if (Mathf.Abs(pb - _recipeProgressNet.Value) >= 3 || pb == 255) _recipeProgressNet.Value = pb;

            if (p < 1f) return true;

            FoodRecipeDef done = _recipe;
            byte cook = _bag.Consume(done);
            if (done.ResultProduct != null)
                _bag.Add(done.ResultProduct.Id, done.ResultProduct.StartState, Mathf.Max(1, done.ResultCount), cook);

            if (_log) Debug.Log($"[{Def?.Title}] ГОТОВО «{done.Title}» · внутри: {DescribeServer(db)}", this);
            StopRecipe();
            ServerRecipeDone?.Invoke(done, cook);
            Publish(true);
            return true;
        }

        private void StopRecipe()
        {
            _recipe = null;
            _recipeSpent = 0f;
            _recipeIdle = 0f;
            if (_recipeNet.Value != -1) _recipeNet.Value = -1;
            if (_recipeProgressNet.Value != 0) _recipeProgressNet.Value = 0;
        }

        private string DescribeServer(FoodDatabase db)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (BagEntry e in _bag.Entries)
            {
                ProductDef d = db.Get(e.Product);
                if (sb.Length > 0) sb.Append(", ");
                sb.Append($"{(d != null ? d.Title : "?")} ({FoodStateInfo.NameOf(e.State)}) ×{e.Count}");
            }
            return sb.Length > 0 ? sb.ToString() : "пусто";
        }

        /// <summary>Разослать снимок. force — содержимое точно поменялось,
        /// шлём сразу, не дожидаясь таймера.</summary>
        private void Publish(bool force)
        {
            if (!base.IsServerInitialized) return;
            if(creamSeconds>0 && !CoffeePrep.Ingredients(this)){creamSeconds=0;CreamTime.Value=0;}
            FoodDatabase db = FoodDatabase.Instance;
            if (force && _bag.IsEmpty && !HasLoosePieces)
            {
                if(coffeeBatch!=null){coffeeBatch=null;CoffeeTick.Value=0;}
                if(asianBatch!=null){asianBatch=null;AsianStage.Value=0;}
                _dissolveAcc = 0f;
                CookRecipeBook.ClearSpoilage(this);
            }
            if (force && SherbetAssets.Get?.BindCinnamon(_bag, db) == true) _bag.Merge();
            FoodTransitionTable table = db != null ? db.Table : null;

            int n = _bag.Entries.Count;
            bool mixChanged = _view.Count != n;
            for (int i = 0; i < n; i++)
            {
                BagEntry e = _bag.Entries[i];
                float wp = CookTimer.WindowPosition(e.Timer, e.Product, table);
                BagView v = new BagView
                {
                    Product = e.Product,
                    State = e.State,
                    Count = (ushort)Mathf.Clamp(e.Count, 0, ushort.MaxValue),
                    Cook = e.Cook,
                    Progress = (byte)Mathf.RoundToInt(CookTimer.Progress01(e.Timer, e.Product, table) * 255f),
                    Window = float.IsNaN(wp) ? (byte)0 : (byte)Mathf.Clamp(Mathf.RoundToInt((wp + 1f) * 127f) + 1, 1, 255),
                };

                if (i < _view.Count)
                {
                    // Прогресс и окно шлём по таймеру, структуру — сразу.
                    bool shapeChanged = !SameShape(_view[i], v);
                    mixChanged |= shapeChanged;
                    if (!_view[i].Equals(v) && (force || shapeChanged || ProgressMoved(_view[i], v)))
                        _view[i] = v;
                }
                else _view.Add(v);
            }
            while (_view.Count > n) _view.RemoveAt(_view.Count - 1);
            if (_loose.Count > 0 || _tatinMixLoose.Value != 0)
            {
                uint loose = TatinRules.LooseForMix(this);
                if (_tatinMixLoose.Value != loose)
                {
                    _tatinMixLoose.Value = loose;
                    mixChanged = true;
                }
            }
            if (_loose.Count > 0 || _rawFries.Value > 0) PublishRawFries();
            if (mixChanged && _tatinMixProgress.Value != 0) _tatinMixProgress.Value = 0;
        }

        private static bool SameShape(BagView a, BagView b) =>
            a.Product == b.Product && a.State == b.State && a.Count == b.Count;

        private static bool ProgressMoved(BagView a, BagView b) =>
            Mathf.Abs(a.Progress - b.Progress) >= 3 || Mathf.Abs(a.Window - b.Window) >= 3 || a.Cook != b.Cook;

        public string Describe()
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null || TotalCount == 0) return "пусто";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < _view.Count; i++)
            {
                BagView e = _view[i];
                ProductDef d = db.Get(e.Product);
                if (sb.Length > 0) sb.Append(", ");
                sb.Append($"{(d != null ? d.Title : "?")} ({FoodStateInfo.NameOf(e.State)}) ×{e.Count}");
            }
            return sb.ToString();
        }

        // ───────────────────────── ПРИЁМ ─────────────────────────

        // Триггер приёма может сидеть под чужим Rigidbody (ковш — часть экскаватора):
        // тогда Unity шлёт события не сюда, а корню машины. CookwareTriggerRelay на Receive
        // пересылает их через эти три метода.
        public void RelayTriggerEnter(Collider other) => OnTriggerEnter(other);
        public void RelayTriggerStay(Collider other) => OnTriggerStay(other);
        public void RelayTriggerExit(Collider other) => OnTriggerExit(other);

        /// <summary>
        /// Продукт действительно у полости? Unity шлёт события ВСЕХ триггеров объекта (и его Rigidbody):
        /// у бетономешалки/машины есть и другие триггеры — без проверки тара «засасывала» всё,
        /// что лежит рядом. Пропускаем только то, что касается полости (Inside Volume).
        /// </summary>
        private bool NearCavity(Collider other)
        {
            if (_insideVolume == null || other == null) return true;
            if (!_insideVolume.enabled || !_insideVolume.gameObject.activeInHierarchy) return false;
            if (!_insideVolume.bounds.Intersects(other.bounds)) return false;
            // точно: продукт пересекается с полостью (а не просто рядом с её габаритами)
            Transform a = _insideVolume.transform, o = other.transform;
            if (Physics.ComputePenetration(_insideVolume, a.position, a.rotation, other, o.position, o.rotation, out _, out _)) return true;
            return IsInside(other.bounds.center);
        }

        /// <summary>Откуда пришёл продукт — для лога «положили».</summary>
        private string _putVia;

        private void OnTriggerEnter(Collider other)
        {
            if (!base.IsServerInitialized || !NearCavity(other)) return;
            FoodPiece item = other.GetComponentInParent<FoodPiece>();
            if (item == null) return;
            _putVia = other.name;
            ServerPut(item);
        }

        private void OnTriggerStay(Collider other)
        {
            // Продукт вошёл в триггер, пока был в руке, и его бросили уже
            // внутри — OnTriggerEnter второй раз не придёт. Для глотающей
            // тары подбираем такие на Stay.
            if (!base.IsServerInitialized || Def == null || (!Def.Absorbs && !AsianPrep.Tray(this))) return;
            FoodPiece item = other.GetComponentInParent<FoodPiece>();
            if(!Def.Absorbs && (!item || !AsianPrep.Get || item.Def!=AsianPrep.Get.Dough))return;
            if (item == null || item.IsHeld || item.IsConsumed) return;
            // v161 (FPS): уже решено — лежит куском (мясо в большой таре, батон, ягоды): не перепроверять каждый шаг физики.
            // Раньше каждый шаг шёл полный разбор (для свинины — поиск «свиного фарша» по 4096 продуктам и объём меша),
            // по разу на каждый коллайдер куска. Передумать (корку сняли и т.п.) — RecheckLoose, раз в 0,5 с.
            if (_loose.Contains(item)) return;
            if (_noRoom.Count > 256) { _noRoom.Clear(); _noRoomLog.Clear(); }
            // v161 (FPS): только что не влезло и в таре не стало свободнее — подождать
            if (_noRoom.TryGetValue(item, out KeyValuePair<int, float> nr))
            {
                if (Time.time < nr.Value && _bag.TotalCount >= nr.Key) return;
                _noRoom.Remove(item);
            }
            if (!NearCavity(other)) return;
            _putVia = other.name;
            ServerPut(item);
        }

        private void OnTriggerExit(Collider other)
        {
            if (!base.IsServerInitialized) return;
            FoodPiece item = other.GetComponentInParent<FoodPiece>();
            if (item == null) return;
            _noRoom.Remove(item); _noRoomLog.Remove(item);                  // v161
            if (_soupFloat != null && _soupFloat.Inside(item)) return;      // кастрюля-суп: всплыл выше триггера — всё ещё в кастрюле
            if (item is PomegranateFruit fruit && fruit.IsInVessel(this)) return;
            if (PotatoChipPiece.IsRawStick(item) && IsInside(item.transform.position)) return;
            if (!_loose.Remove(item)) return;
            if (_rawFries.Value > 0) PublishRawFries();
            item.ServerStopWork();
        }
    }
}
