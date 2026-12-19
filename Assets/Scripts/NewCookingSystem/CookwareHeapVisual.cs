using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// КУЧКА ВНУТРИ ТАРЫ. Читает снимок содержимого Cookware (он синхронизирован)
    /// и показывает воксельную горку на дне. Никакой сети сам не шлёт.
    ///
    /// ═══ КАК ВЕШАТЬ ═══
    /// Дочерний пустой объект тары → «HeapAnchor»:
    ///   • поставь его на ДНО внутри тары, по центру;
    ///   • синяя ось вверх не нужна — нужна зелёная (Y) вверх;
    ///   • на него: FoodHeapRenderer (Shape = Fill, Footprint = полуразмеры дна,
    ///     Max Height = глубина тары) и этот компонент.
    /// </summary>
    [RequireComponent(typeof(FoodHeapRenderer))]
    public sealed class CookwareHeapVisual : MonoBehaviour
    {
        [Tooltip("Тара. Пусто — найдётся в родителях.")]
        [SerializeField] private Cookware _cookware;
        [Tooltip("Эти продукты горкой НЕ рисуются. Жидкости из Cookware Liquid Visual той же тары " +
                 "пропускаются САМИ — сюда можно ничего не добавлять. Список — для особых случаев.")]
        [SerializeField] private ProductDef[] _ignore;
        [Tooltip("Кусочки лежат в жидкости (суп): горка ниже — осела на дно, жидкость поверх неё. 1 — как без жидкости")]
        [Range(0.2f, 1f)][SerializeField] private float _inLiquidScale = 0.6f;

        private CookwareLiquidVisual _liquid;
        private ChurrosDoughPot _churros;

        private FoodHeapRenderer _heap;
        private int _seed;

        private void Awake()
        {
            _heap = GetComponent<FoodHeapRenderer>();
            if (_cookware == null) _cookware = GetComponentInParent<Cookware>();
            // Жидкость в той же таре — её продукты горкой не рисуем.
            if (_cookware != null)
            {
                _liquid = _cookware.GetComponentInChildren<CookwareLiquidVisual>(true);
                _churros = _cookware.GetComponent<ChurrosDoughPot>();
            }
        }

        private void OnEnable()
        {
            if (_cookware != null) _cookware.ContentsChanged += Refresh;
        }

        private void OnDisable()
        {
            if (_cookware != null) _cookware.ContentsChanged -= Refresh;
            if (_liquid != null) _liquid.PotatoCover = false;
            _viewHash = int.MinValue;
            _phaseSeen = -1;
        }

        private void Start() => Refresh();

        /// <summary>Куда в таре сыплется (мир). Зовёт измельчитель через RPC:
        /// новые частицы упадут над этой точкой, а не в центр.</summary>
        public void SetPourPoint(Vector3 world)
        {
            if (_heap != null) _heap.SetPourPoint(world);
        }

        /// <summary>Переполнение: кусочки срываются с края через борт (визуал).</summary>
        public void SpillFx(Vector3 rim, Vector3 outward, int drops)
        {
            if (_heap != null) _heap.SpawnDrops(rim, outward + Vector3.up * 0.3f, drops);
        }

        private bool IsIgnored(ushort id)
        {
            if (_liquid != null && (_liquid.Handles(id) || _liquid.ShowsTopping(id))) return true;   // v19.1: добавку поверх рисует LiquidAnchor
            if (_ignore == null) return false;
            foreach (ProductDef d in _ignore) if (d != null && d.Id == id) return true;
            return false;
        }

        private int _viewHash = int.MinValue;

        // v88: состав постоянен внутри шага, меняется только синхронизированный прогресс.
        private int _phaseSeen = -1;
        private int _cutletSeen = -1;
        private bool _shortcrustShown;
        private bool _chouxShown;
        private bool _cutletFolding;
        private ProductDef _cutletResult, _badCutletResult;
        private void Update()
        {
            if (_cookware != null && (_phaseSeen != _cookware.PotatoVisualPhase || _cutletSeen != _cookware.CutletMixStep ||
                _shortcrustShown != (_liquid != null && _liquid.ShortcrustVisible) ||
                _chouxShown != ((_churros != null && _churros.CoversLiquid) || ChurrosServing.OwnPlateArt(_cookware) || CoffeePrep.Served(_cookware) || CoffeePrep.VegPlate(_cookware)))) Refresh();
        }

        private void Refresh()
        {
            if (_cookware == null) return;
            // v23.1 (FPS): пересобираем горку только если поменялся состав (а не таймер готовки)
            int h = CookwareLiquidVisual.ViewHash(_cookware);
            int phase = _cookware.PotatoVisualPhase;
            bool shortcrust = _liquid != null && _liquid.ShortcrustVisible;
            bool choux = (_churros != null && _churros.CoversLiquid) || ChurrosServing.OwnPlateArt(_cookware) || CoffeePrep.Served(_cookware) || CoffeePrep.VegPlate(_cookware);
            if (h == _viewHash && phase == _phaseSeen && _cutletSeen == _cookware.CutletMixStep &&
                shortcrust == _shortcrustShown && choux == _chouxShown) return;
            _shortcrustShown = shortcrust;
            _chouxShown = choux;
            _cutletSeen = _cookware.CutletMixStep;
            _phaseSeen = phase;
            _viewHash = h;
            FoodDatabase db = FoodDatabase.Instance;

            if (db == null) { _phaseSeen = -1; return; }
            if (shortcrust || choux)
            {
                if (_liquid != null) _liquid.PotatoCover = false;
                _heap.UsePotato(default);
                _heap.Show(0, Color.clear, _seed);
                return;
            }
            if (_cutletFolding && _cutletSeen < 0)
            {
                _heap.SetCutletFold(1f,0f,0f);
                _cutletFolding = false;
            }
            if (_cookware.ViewCount > 0 && (_cookware.ViewCount == 1 || _cutletSeen >= 0))
            {
                var entry = _cookware.GetView(0);
                var def = db.Get(entry.Product);
                var state = entry.State;
                int count = entry.Count;
                int beef = 0, pork = 0, bread = 0, onion = 0, salt = 0, pepper = 0;
                int badOffset = Cookware.BadMixStart - Cookware.MixStart;
                bool badMix = _cutletSeen >= badOffset;
                if (_cutletSeen >= 0)
                {
                    if (_cutletResult == null) _cutletResult = CCStyleStandSlot.FindByTitle(db,CookRecipeBook.Cutlets.Mince);
                    if (badMix && _badCutletResult == null) _badCutletResult = CCStyleStandSlot.FindByTitle(db,CookRecipeBook.Cutlets.Bad);
                    def = badMix ? _badCutletResult : _cutletResult;
                    state = FoodState.Minced;
                    count = 0;
                    for (int i=0;i<_cookware.ViewCount;i++)
                    {
                        var item = _cookware.GetView(i);
                        var kind = CutletPrepArt.Fresh(db.Get(item.Product),item.State);
                        if (kind == PrepLook.Onion) onion += item.Count;
                        if (kind == PrepLook.Salt) salt += item.Count;
                        if (kind == PrepLook.Pepper) pepper += item.Count;
                        if (kind == PrepLook.Pork) pork += item.Count;
                        if (kind == PrepLook.Beef) beef += item.Count;
                        if (kind == PrepLook.Bread || kind == PrepLook.Soaked) bread += item.Count;
                        count += item.Count;
                    }
                }
                var sub = FoodSubstance.Of(def,state);
                if (count > 0 && CutletPrepArt.Owns(sub))
                {
                    if (_liquid != null) _liquid.PotatoCover = true;
                    _heap.UsePotato(default);
                    _heap.SetFillCapacity(_cookware.Capacity);
                    _heap.FollowParentRotation(true);
                    FoodHeapLook.Apply(_heap,def,state);
                    _heap.Show(count,sub.ColorFor(Color.white),_seed);
                    if (_cutletSeen >= 0)
                    {
                        float progress = Mathf.Clamp01((_cutletSeen - (badMix ? badOffset : 0))/16f);
                        _heap.SetCutletFold(progress,(float)pork/Mathf.Max(1,pork+beef),
                            (float)bread/count,new Vector4((float)onion/count,(float)salt/count,(float)pepper/count,0));
                        _cutletFolding = true;
                    }
                    return;
                }
            }
            if (_cookware.ViewCount == 1)
            {
                BagView only = _cookware.GetView(0);
                ProductDef def = db.Get(only.Product);
                var kind = def != null ? MorsArt.Identify(def.Title) : MorsLook.None;
                if (MorsArt.IsHeap(kind) && only.Count > 0 && !FoodStateInfo.IsSpoiled(only.State) &&
                    only.State != FoodState.Melted && only.State != FoodState.Dissolved &&
                    FoodSubstance.Of(def,only.State) != null && MorsArt.Shape(kind) != null && MorsArt.Paint(kind) != null)
                {
                    if (_liquid != null) _liquid.PotatoCover = true;
                    _heap.UsePotato(default);
                    _heap.SetFillCapacity(_cookware.Capacity);
                    _heap.FollowParentRotation(true);
                    FoodHeapLook.Apply(_heap,def,only.State);
                    int seed = _cookware.NetworkObject != null && _cookware.IsSpawned ? _cookware.NetworkObject.ObjectId * 7919 + 13 : 12345;
                    _heap.Show(only.Count,FoodColors.Of(def,only.State),seed);
                    return;
                }
            }
            bool covered = PotatoSurface.FromContents(_cookware, db, _ignore, out PotatoSurface potato, out float portions);
            if (covered) covered = _heap.UsePotato(potato);
            if (_liquid != null) _liquid.PotatoCover = covered;
            if (covered)
            {
                _heap.SetFillCapacity(_cookware.Capacity);
                _heap.FollowParentRotation(true);
                int seed = _cookware.NetworkObject != null && _cookware.IsSpawned
                    ? _cookware.NetworkObject.ObjectId * 7919 + 13 : 12345;
                _heap.Show(portions, Color.white, seed);
                return;
            }
            _heap.UsePotato(default);
            int total = 0, most = 0, liquid = 0;
            ushort mainProduct = 0;
            FoodState mainState = FoodState.None;
            float r = 0f, g = 0f, b = 0f;
            // Cookware.DrawPastaPile already renders these portions as nests.
            int asianStage=AsianPrep.Kind(_cookware);
            var noodles=RamenPrep.Tray(_cookware)?PastaProfile.Ramen:null;
            bool wet = false;                                                    // v23.28: есть жидкость — сыпучее (ваниль, сахар) в ней растворено
            for (int i = 0; i < _cookware.ViewCount && !wet; i++)
            {
                BagView w = _cookware.GetView(i);
                if (w.Count > 0 && Cookware.IsSolvent(db != null ? db.Get(w.Product) : null, w.State)) wet = true;
            }
            for (int i = 0; i < _cookware.ViewCount; i++)
            {
                BagView v = _cookware.GetView(i);
                if(CoffeePrep.A && ((v.Product==CoffeePrep.A.Green.Id && CoffeePrep.Pan(_cookware)) || (v.Product==CoffeePrep.A.Pods.Id && CoffeePrep.Tray(_cookware))))continue;
                if(asianStage!=0 && (asianStage>=15 || AsianPrep.IsStageProduct(v.Product) || AsianPrep.IsAnko(v.Product) || AsianPrep.IsSyrup(v.Product) ||
                    v.Product==AsianPrep.Get.Beans.Id || v.Product==AsianPrep.Get.Starch.Id ||
                    v.Product==AsianPrep.Get.Brown.Id))continue;
                if(noodles && noodles.DirectPress && noodles.Ribbon && noodles.Raw &&
                   (v.Product==noodles.Raw.Id || v.Product==noodles.Ribbon.Id))continue;
                ProductDef itemDef = db.Get(v.Product);
                bool prepSolid = CutletPrepArt.Owns(FoodSubstance.Of(itemDef,v.State));
                if (prepSolid)
                {
                    if (_liquid != null && _liquid.ShowsTopping(v.Product)) continue;
                    if (_ignore != null && System.Array.IndexOf(_ignore,itemDef) >= 0) continue;
                }
                else if (IsIgnored(v.Product)) { liquid += v.Count; continue; }
                if (wet && Cookware.DissolvesIn(db != null ? db.Get(v.Product) : null, v.State)) { liquid += v.Count; continue; }
                // Жидкость горкой не рисуем никогда (даже если у тары нет LiquidAnchor).
                if (FoodHeapLook.IsLiquid(db != null ? db.Get(v.Product) : null, v.State)) { liquid += v.Count; continue; }
                total += v.Count;
                // чего больше всего — по тому и вид кучки (порошок, кубики, стружка...)
                if (v.Count > most) { most = v.Count; mainProduct = v.Product; mainState = v.State; }
                Color c = FoodColors.Of(db != null ? db.Get(v.Product) : null, v.State);
                r += c.r * v.Count; g += c.g * v.Count; b += c.b * v.Count;
            }

            Color col = total > 0 ? new Color(r / total, g / total, b / total) : Color.gray;
            // Seed от сетевого Id: одинаковая раскладка у всех игроков.
            _seed = _cookware.NetworkObject != null && _cookware.IsSpawned
                ? _cookware.NetworkObject.ObjectId * 7919 + 13
                : 12345;
            // Высота горки — от доли заполнения тары: полная тара = полный купол.
            _heap.SetFillCapacity(_cookware.Capacity);
            _heap.FollowParentRotation(true);        // наклонили ведро — горка наклоняется вместе с ним
            if (total > 0) FoodHeapLook.Apply(_heap, db != null ? db.Get(mainProduct) : null, mainState);
            // В жидкости (суп) — кусочки осели на дно, сверху жидкость их цвета и плавающие кусочки.
            float shown = liquid > 0 && _liquid != null ? total * _inLiquidScale : total;
            _heap.Show(shown, col, _seed);
        }
    }
}
