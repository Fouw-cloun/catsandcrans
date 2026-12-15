using CatCooks.Food;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

/// <summary>
/// ОТБОЙНИК В ТАРЕ — шаг рецепта «Измельчить» (острый соус: воду, чили, чеснок,
/// соль и уксус пробивают отбойником в однородную острую смесь).
///
/// Вешается на КОРЕНЬ отбойника рядом с JackhammerItem. Ничего больше не требует.
///
/// КАК ЗАСЧИТЫВАЕТСЯ
///   Зажал ЛКМ (молоток работает) и:
///     • носик (Probe Point молотка или Tip) внутри тары / у горловины — долбишь в таре;
///     • или (Aim Too) просто смотришь на тару ближе Aim Range — тоже долбишь.
///   Каждую секунду работы — секунда шага рецепта «Измельчить». Если сейчас в таре
///   не рецепт (или не этот шаг) — содержимое просто толчётся (процесс «Толочь»),
///   как и раньше.
///
/// ВИД (у всех): брызги цветом содержимого, круги и бурление поверхности.
///
/// СЕТЬ: владелец находит тару и шлёт секунды работы 10 раз в секунду, сервер
/// проверяет расстояние и сам двигает рецепт.
/// </summary>
public class JackhammerGrinder : NetworkBehaviour
{
    [Header("Носик")]
    [Tooltip("Кончик носика. Пусто — Probe Point у Jackhammer Item, а нет и его — корень")]
    [SerializeField] private Transform _tip;
    [Tooltip("Насколько носик может быть выше горловины и всё равно «в таре», м (умножается на размер тары)")]
    [SerializeField] private float _tipReach = 0.25f;

    [Header("Прицел (запасной способ)")]
    [Tooltip("Засчитывать, если просто смотришь на тару (не надо попадать носиком внутрь)")]
    [SerializeField] private bool _aimToo = true;
    [Tooltip("Дальность прицела от камеры, м")]
    [SerializeField] private float _aimRange = 3.5f;
    [SerializeField] private LayerMask _cookwareMask = ~0;

    [Header("Работа")]
    [Tooltip("Не шаг рецепта — толочь содержимое процессом «Толочь» (картошка → пюре), как раньше")]
    [SerializeField] private bool _mashContents = true;
    [Tooltip("Множитель скорости: 1 — секунда работы = секунда шага")]
    [Range(0.2f, 5f)][SerializeField] private float _speed = 1f;
    [Tooltip("Бурление поверхности при работе, 0..1")]
    [Range(0f, 1f)][SerializeField] private float _agitation = 0.9f;

    [Header("v84: водить отбойником (моторика)")]
    [Tooltip("Вкл — толчёт, только пока ВОДИШЬ носиком по таре (кругами — быстрее). Держишь на месте — долбит вхолостую. Выкл — по времени")]
    [SerializeField] private bool _motor = true;
    [Tooltip("Скорость движения носика, долей радиуса тары в секунду, — полная скорость")]
    [SerializeField] private float _moveFull = 1.4f;
    [Tooltip("Поворот направления, градусов в секунду, — полный бонус «кругами»")]
    [SerializeField] private float _turnFull = 220f;
    [Range(0.1f, 1f)][SerializeField] private float _straightShare = 0.5f;
    [Range(1f, 2.5f)][SerializeField] private float _maxMotor = 1.6f;
    [SerializeField] private bool _motorHud = true;

    [Header("Вид")]
    [Tooltip("Брызг в секунду")]
    [SerializeField] private float _splashPerSecond = 14f;
    [Tooltip("Размер брызг (умножается на размер тары)")]
    [SerializeField] private float _splashSize = 0.03f;

    [Header("Отладка")]
    [SerializeField] private bool _debugHud = true;
    [SerializeField] private bool _log = true;

    private readonly SyncVar<NetworkObject> _target = new SyncVar<NetworkObject>();

    private JackhammerItem _jack;
    private float _acc, _nextSend, _splashAcc, _serverIdle, _logAt;
    private Cookware _ownerCw;
    private Cookware _pasteVessel;
    private float _pasteWork, _lastPaste;
    private int _pasteWalnuts, _pastePistachios, _pasteButter;
    private readonly SyncVar<byte> _pastePercent = new SyncVar<byte>(0);
    private string _status = "—";
    private readonly RaycastHit[] _hits = new RaycastHit[32];
    private readonly CatCooks.Food.ToolStirMeter _meter = new CatCooks.Food.ToolStirMeter();
    private float _power;
    internal bool PressingFruit { get; private set; }

    private Transform Tip
    {
        get
        {
            if (_tip != null) return _tip;
            if (_jack != null && _jack.ProbePoint != null) return _jack.ProbePoint;
            return transform;
        }
    }

    private void Awake()
    {
        _jack = GetComponent<JackhammerItem>();
        if (_jack == null) _jack = GetComponentInParent<JackhammerItem>();
        if (_jack == null) Debug.LogError($"[Отбойник-тара] «{name}»: нет JackhammerItem рядом — повесь на корень отбойника", this);
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (base.IsOwner) OwnerTick(dt);
        if (base.IsServerInitialized) ServerTick(dt);
        UpdateFx(dt);
    }

    // ───────────────────────── ВЛАДЕЛЕЦ ─────────────────────────

    private void OwnerTick(float dt)
    {
        PressingFruit = false;
        if (_jack == null || !_jack.IsRunning) { _acc = 0f; _ownerCw = null; _status = "зажми ЛКМ"; _meter.Reset(); _power = 0f; return; }

        PomegranateFruit aimed = PomegranateFruit.AtToolTip(Tip.position, .42f, out Cookware cw);
        if (cw == null) cw = FindByTip();
        string how = "носик в таре";
        if (_aimToo)
        {
            Cookware aimCw = FindByAim(out PomegranateFruit rayFruit);
            if (aimCw != null && (cw == null || rayFruit != null))
            {
                aimed = rayFruit;
                cw = aimCw;
                how = aimed != null ? "прицел на гранат" : "прицел на тару";
            }
        }
        if (_ownerCw != cw) _acc = 0f;
        _ownerCw = cw;
        if (cw == null) { _acc = 0f; _status = "поднеси носик к таре (или наведись на неё)"; _meter.Reset(); _power = 0f; return; }

        int raw = CatCooks.Food.FoodRoastable.UnroastedPercentIn(cw);
        PomegranateFruit fruit = aimed != null ? aimed : PomegranateFruit.NearestIn(cw, Tip.position);
        RyumkaGate gate = cw.GetComponent<RyumkaGate>();
        bool pressLoaded = gate != null && gate.State == RyumkaGate.GateState.Closed && gate.PomegranateLoad > 0;
        bool pressingFruit = fruit != null || pressLoaded;
        PressingFruit = pressingFruit;
        _status = pressingFruit && (SherbetAssets.Get == null || SherbetAssets.Get.Juice == null || SherbetAssets.Get.Pomace == null)
                ? "гранат в таре — в SherbetAssets не задан сок или жмых"
                : pressingFruit ? (pressLoaded || cw.TryGetComponent<SherbetPress>(out _) || cw.FreeSpace >= fruit.SpaceForNextHit
                    ? $"гранат в «{Title(cw)}»: осталось ударов {(fruit != null ? fruit.Count : gate.PomegranateHits)} ({how})"
                    : $"«{Title(cw)}» полная — освободи место для сока и корок")
                : CatCooks.Food.FoodRoastable.AnyRoastedIn(cw) ? $"толчёт какао-зёрна в «{Title(cw)}» ({how})"
                : raw >= 0 ? $"гроздь обжарена на {raw}% — дожарь (горелкой или ковш ≥120 °C), потом толки"
                : cw.IsEmpty ? $"«{Title(cw)}» пустая" : $"долбит «{Title(cw)}» ({how})";
        var nuts = new FiloLayers.Nuts();
        if (!pressingFruit && cw.IsBankaTray && nuts.Read(cw))
            _status = nuts.Batches>0 ? $"Ореховая паста · води отбойником · {_pastePercent.Value}%" :
                nuts.m>0 ? $"Паста готова · доз {nuts.m}" : "На дозу нужно по 3 ядра обоих видов и 1 порция масла";
        float k = 1f;
        if (_motor)
        {
            _meter.MoveFull = _moveFull; _meter.TurnFull = _turnFull; _meter.StraightShare = _straightShare; _meter.Max = _maxMotor;
            k = _meter.Tick(Tip.position, cw, dt);
            if (pressingFruit) k = Mathf.Max(.75f, k);
            _power = k;
            if (k < 0.02f) _status = $"води носиком по «{Title(cw)}» — на месте не толчёт";
        }
        _acc += dt * _speed * k;
        if (Time.time < _nextSend) return;
        _nextSend = Time.time + 0.1f;
        if (_acc > 0.0005f) CmdGrind(cw.NetworkObject, aimed != null ? aimed.NetworkObject : null, Mathf.Min(_acc, 0.5f));
        _acc = 0f;
    }

    private Cookware FindByTip()
    {
        Vector3 p = Tip.position;
        Cookware best = null;
        float bestD = float.MaxValue;
        foreach (Cookware cw in Cookware.All)
        {
            if (cw == null || cw.transform.IsChildOf(transform)) continue;
            if (cw.IsInside(p)) return cw;
            // У горловины: по горизонтали внутри полости, по высоте — не выше горловины + запас.
            Vector3 m = cw.MouthPoint;
            float d = new Vector2(p.x - m.x, p.z - m.z).magnitude;
            if (d >= bestD) continue;
            if (cw.TryGetComponent(out SherbetPress press) && press.ContainsWorkPoint(p) &&
                (press.NearestFruit(p) != null || (cw.TryGetComponent(out RyumkaGate gate) && gate.PomegranateLoad > 0)))
            {
                bestD = d;
                best = cw;
                continue;
            }
            float size = SizeOf(cw);
            if (d > size * 0.6f) continue;
            if (p.y > m.y + _tipReach * Mathf.Max(1f, size)) continue;
            if (p.y < m.y - size * 1.5f) continue;
            bestD = d;
            best = cw;
        }
        return best;
    }

    private Cookware FindByAim(out PomegranateFruit aimed)
    {
        aimed = null;
        Camera cam = Camera.main;
        if (cam == null) return null;
        Ray ray = new(cam.transform.position, cam.transform.forward);
        int n = Physics.RaycastNonAlloc(ray, _hits, _aimRange, ~0, QueryTriggerInteraction.Collide);
        RaycastHit[] hits = _hits;
        if (n == hits.Length)
        {
            hits = Physics.RaycastAll(ray, _aimRange, ~0, QueryTriggerInteraction.Collide);
            n = hits.Length;
        }
        float best = float.MaxValue;
        float nearestSolid = float.MaxValue;
        PomegranateFruit frontFruit = null;
        Cookware res = null;
        for (int i = 0; i < n; i++)
        {
            RaycastHit hit = hits[i];
            Collider collider = hit.collider;
            if (collider == null || collider.transform.IsChildOf(transform) ||
                (_jack != null && collider.transform.IsChildOf(_jack.transform))) continue;
            if (!collider.isTrigger && hit.distance < nearestSolid)
            {
                nearestSolid = hit.distance;
                frontFruit = collider.GetComponentInParent<PomegranateFruit>();
            }
            if (hit.distance >= best || (_cookwareMask.value & (1 << collider.gameObject.layer)) == 0) continue;
            Cookware cw = collider.GetComponentInParent<Cookware>();
            if (cw == null) continue;
            best = hit.distance;
            res = cw;
        }
        if (frontFruit != null)
        {
            Cookware fruitVessel = frontFruit.LoadedIn != null ? frontFruit.LoadedIn : VesselFor(frontFruit);
            if (fruitVessel != null) { aimed = frontFruit; return fruitVessel; }
        }
        return res;
    }

    private static Cookware VesselFor(PomegranateFruit fruit, NetworkObject networkVessel = null)
    {
        Cookware result = null;
        float distance = float.PositiveInfinity;
        foreach (Cookware cw in Cookware.All)
        {
            if (cw == null || (networkVessel != null && cw.NetworkObject != networkVessel) || !fruit.IsInVessel(cw)) continue;
            float candidate = (cw.MouthPoint - fruit.PressCenter).sqrMagnitude;
            if (candidate >= distance) continue;
            result = cw;
            distance = candidate;
        }
        return result;
    }

    /// <summary>Характерный размер тары, м — по полости (Receive) или по мешам.</summary>
    private static float SizeOf(Cookware cw)
    {
        Collider c = cw.InsideVolume;
        if (c != null) { Vector3 s = c.bounds.size; return Mathf.Max(0.2f, Mathf.Max(s.x, s.z)); }
        Renderer r = cw.GetComponentInChildren<Renderer>();
        if (r != null) { Vector3 s = r.bounds.size; return Mathf.Max(0.2f, Mathf.Max(s.x, s.z)); }
        return 0.5f;
    }

    private static string Title(Cookware cw) => cw.Def != null ? cw.Def.Title : cw.name;

    // ───────────────────────── СЕРВЕР ─────────────────────────

    [ServerRpc(RequireOwnership = true)]
    private void CmdGrind(NetworkObject nob, NetworkObject aimedFruit, float seconds)
    {
        if (nob == null || _jack == null || !_jack.IsRunning) return;
        PomegranateFruit aimed = aimedFruit != null ? aimedFruit.GetComponent<PomegranateFruit>() : null;
        if (aimed != null && (aimed.PressCenter - transform.position).sqrMagnitude > (_aimRange + 2f) * (_aimRange + 2f)) aimed = null;
        Cookware cw = aimed != null ? VesselFor(aimed, nob) : null;
        if (cw == null) cw = CookwareLookup.Of(nob, Tip.position);
        if (cw == null) { if (_log) Debug.LogWarning($"[Отбойник-тара] на «{nob.name}» нет Cookware", nob); return; }
        float size = SizeOf(cw);
        float maxD = _aimRange + size * 2f + 3f;
        if ((cw.MouthPoint - transform.position).sqrMagnitude > maxD * maxD) return;
        seconds = Mathf.Clamp(seconds, 0f, 0.5f);                       // v84: ×1.6 кругами за 0.1 с — до 0.16, запас
        if (seconds <= 0f) return;

        if (_target.Value != nob) _target.Value = nob;
        _serverIdle = 0f;

        if(_jack.ServerHolder && (cw.CoffeeWork(2,seconds) || cw.AsianWork(2,seconds)))return;
        if(_jack.ServerHolder && Chashu.Grind(cw,seconds,ref cw.GarlicWork))return;
        // Use the same movement-weighted seconds as the other grinder recipes.
        var nuts = new FiloLayers.Nuts();
        if (aimed == null && cw.IsBankaTray && nuts.Read(cw))
        {
            if (_jack.ServerHolder == null || !cw.IsServerInitialized) return;
            if (_pasteVessel != cw || Time.time-_lastPaste>1f ||
                nuts.w!=_pasteWalnuts || nuts.p!=_pastePistachios || nuts.b!=_pasteButter)
                _pasteWork=0f;
            _pasteVessel=cw;
            _lastPaste=Time.time;
            _pasteWalnuts=nuts.w; _pastePistachios=nuts.p; _pasteButter=nuts.b;
            if(nuts.Batches<=0) { _pasteWork=0f; _pastePercent.Value=0; return; }
            cw.ServerAgitate(_agitation);
            _pasteWork+=seconds;
            const float required=2.4f;
            if(_pasteWork>=required)
            {
                nuts.Crush(cw);
                _pasteWork=0f;
            }
            _pastePercent.Value=(byte)Mathf.FloorToInt(_pasteWork*100f/required);
            return;
        }
        _pasteVessel=null;
        if(_pastePercent.Value!=0)_pastePercent.Value=0;

        // Обжаренная гроздь какао лежит в таре куском — толчём её в какао-порошок («Тёртое какао»).
        if (CatCooks.Food.FoodRoastable.ServerGrindIn(cw, seconds))
        {
            cw.ServerAgitate(_agitation);
            if (_log && Time.time >= _logAt) { _logAt = Time.time + 2f; Debug.Log($"[Отбойник-тара] «{Title(cw)}»: толчём обжаренные какао-зёрна в порошок", cw); }
            return;
        }
        // Гранаты и клюква обрабатываются как отдельные плоды в таре.
        PomegranateFruit fruit = aimed != null && aimed.IsInVessel(cw) ? aimed : PomegranateFruit.NearestIn(cw, Tip.position);
        bool pressingPomegranate = fruit != null;
        if (CatCooks.Food.MorsCrush.ServerCrushIn(cw, seconds, Tip.position, fruit))
        {
            cw.ServerAgitate(_agitation);
            if (_log && Time.time >= _logAt)
            {
                _logAt = Time.time + 2f;
                Debug.Log($"[Отбойник-тара] «{Title(cw)}»: давим {(pressingPomegranate ? "гранат" : "клюкву")}", cw);
            }
            return;
        }
        // v50: варёная картошка штуками — сначала размять в пюре (иначе «пусто — толочь нечего»)
        int mashed = cw.ServerMashLooseBoiled();
        if (mashed > 0 && _log) Debug.Log($"[Отбойник-тара] «{Title(cw)}»: размял варёную картошку — {mashed} порц. пюре", cw);
        if (cw.IsEmpty)
        {
            int raw = CatCooks.Food.FoodRoastable.UnroastedPercentIn(cw);
            if (_log && Time.time >= _logAt)
            {
                _logAt = Time.time + 2f;
                Debug.Log(raw >= 0 ? $"[Отбойник-тара] «{Title(cw)}»: гроздь обжарена только на {raw}% — отбойник толчёт обжаренную (100%). Дожарь горелкой или на огне (ковш ≥120 °C)"
                                   : $"[Отбойник-тара] «{Title(cw)}»: пусто — толочь нечего", cw);
            }
            return;
        }

        cw.ServerAgitate(_agitation);
        bool step = CookRecipeBook.ServerProcess(cw, CookStepKind.Grind, seconds);
        // Не «измельчить» — может, «перемешать» (шоколадная паста: какао + сахар + масло).
        if (!step) step = CookRecipeBook.ServerProcess(cw, CookStepKind.Mix, seconds);
        if (!step && _mashContents) cw.ServerTick(FoodProcess.Mash, seconds);
        if (_log && Time.time >= _logAt)
        {
            _logAt = Time.time + 2f;
            CookwareJournal j = CookwareJournal.Peek(cw);
            string rec = j != null && j.Recipe != null ? $"рецепт {j.Recipe.Title}, шаг {j.StepIndex + 1}" :
                         (j != null && !string.IsNullOrEmpty(j.Hint) ? "не по рецепту: " + j.Hint : "рецепта нет — просто толчём");
            Debug.Log($"[Отбойник-тара] «{Title(cw)}»: {(step ? "ИЗМЕЛЬЧЕНИЕ по рецепту" : "толчём")} — {rec}", cw);
        }
    }

    private void ServerTick(float dt)
    {
        if (_pasteVessel!=null && (Time.time-_lastPaste>1f || _jack==null || !_jack.IsRunning))
        {
            _pasteVessel=null; _pasteWork=0f; _pastePercent.Value=0;
        }
        if (_target.Value == null) return;
        _serverIdle += dt;
        if (_serverIdle > 0.4f || _jack == null || !_jack.IsRunning) _target.Value = null;
    }

    // ───────────────────────── ВИД ─────────────────────────

    private void UpdateFx(float dt)
    {
        NetworkObject nob = _target.Value;
        if (nob == null || _jack == null || !_jack.IsRunning) return;
        Cookware cw = CookwareLookup.Of(nob, Tip.position);
        if (cw == null || cw.IsEmpty) return;

        _splashAcc += dt * _splashPerSecond;
        if (_splashAcc < 1f) return;
        int n = Mathf.Min(4, Mathf.FloorToInt(_splashAcc));
        _splashAcc -= n;

        var nuts = new FiloLayers.Nuts();
        if (cw.IsBankaTray && nuts.Read(cw))
        {
            if(nuts.Batches>0 && !Application.isBatchMode)
                CCPowderFx.Crumb(Tip.position,Vector3.up*.45f+Random.insideUnitSphere*.28f,
                    new Color(.73f,.49f,.21f),.018f,true);
            return;
        }
        float size = SizeOf(cw);
        CookwareLiquidVisual lv = cw.GetComponentInChildren<CookwareLiquidVisual>();
        Vector3 tip = Tip.position;
        Vector3 at = new Vector3(tip.x, cw.MouthPoint.y, tip.z);
        Color c = new Color(0.8f, 0.3f, 0.15f);
        if (lv != null && lv.HasLiquid)
        {
            c = lv.LiquidColor;
            if (lv.TryGetSurfaceY(at, out float sy)) at.y = sy;
            lv.Ripple(at);
        }
        for (int i = 0; i < n; i++)
            LiquidFx.Splash(at + Random.insideUnitSphere * size * 0.08f, Vector3.up, c, 10,
                            _splashSize * Mathf.Max(1f, size / 0.5f), 2.2f);
    }

    private void OnGUI()
    {
        if (_motor && _motorHud && base.IsOwner && _ownerCw != null && _jack != null && _jack.IsRunning)
            CatCooks.Food.ToolStirMeter.DrawHud(_power, _maxMotor, "Толчёшь");
        if (!_debugHud || !base.IsOwner) return;
        var st = new GUIStyle(GUI.skin.box) { fontSize = 14, alignment = TextAnchor.MiddleLeft };
        st.normal.textColor = _ownerCw != null ? Color.green : Color.gray;
        GUI.Box(new Rect(12f, 316f, 660f, 26f), $"Отбойник в таре → {_status}", st);
    }

    private void OnDrawGizmosSelected()
    {
        Transform t = _tip != null ? _tip : transform;
        Gizmos.color = new Color(1f, 0.4f, 0.2f, 0.8f);
        Gizmos.DrawWireSphere(t.position, 0.05f);
    }
}
