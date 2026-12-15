using FishNet.Object;
using FishNet.Object.Synchronizing;
using FishNet.Connection;
using CatCooks.Food;
using CatCooks.SiteTools;
using UnityEngine;

/// <summary>
/// Ввод взаимодействия на клиенте-владельце. Делает raycast из камеры, читает
/// клавиши и шлёт действия на сервер (вся логика — на сервере).
///
///   F   — взять предмет / взаимодействовать (сесть в технику)
///   G   — бросить предмет
///   ЛКМ — основное применение предмета в руке
///   ПКМ — второе применение предмета в руке
///
/// Живёт на префабе игрока рядом с PlayerHand и FirstPersonController.
///
/// ─────────────────────────────────────────────────────────────────────────
/// ИЗМЕНЕНО ПОД UI:
///
/// 1. Пока открыто модальное окно (UiModal.AnyOpen), ввод не читается. Без
///    этого клик по кнопке «Выход из игры» в меню одновременно уходил бы
///    в CmdUse и бил кувалдой по миру за спиной.
///
/// 2. Появились публичные AimOrigin / Reach / InteractMask. Прицел-лапка
///    берёт параметры луча отсюда, а не держит свою копию в инспекторе.
///    Раньше при изменении _reach в одном месте прицел начинал врать:
///    подсвечивал объект, до которого F уже не дотягивается.
///
/// 3. Отладочные Debug.Log при каждом нажатии F убраны под галку
///    _debugRaycast. В сетевой игре они засоряли консоль так, что реальные
///    предупреждения FishNet в ней терялись.
/// ─────────────────────────────────────────────────────────────────────────
/// </summary>
/// <summary>
/// v23.67: предмету важно, КУДА именно смотрят при F (противень: диск в кольце — достать скорлупку,
/// борт — взять противень). Сервер получает точку попадания луча.
/// </summary>
public interface IAimedInteract
{
    void ServerInteractAt(PlayerInteractor interactor, Vector3 hitPoint);
}

public class PlayerInteractor : NetworkBehaviour
{
    // CatCooks filo 247
    private float _nextFilo247;
    [FishNet.Object.ServerRpc]
    private void CmdLayers247(UnityEngine.Vector3 from,UnityEngine.Vector3 aim,bool placing)
    {
        CatCooks.Food.FiloLayers.Act(this,from,aim,true,placing);
    }
    private bool ReadLayers247()
    {
        bool placing=_hand.HeldItem is CatCooks.Food.FiloLift;
        if(_hand.HasItem && !placing)return false;
        bool use=placing ? Input.GetMouseButtonDown(0) : Input.GetKeyDown(KeyCode.F);
        if(!use && Time.unscaledTime<_nextFilo247)return false;
        _nextFilo247=Time.unscaledTime+.085f;
        var origin247=AimOrigin;
        if(!CatCooks.Food.FiloLayers.Act(this,origin247.position,origin247.forward,false,placing))return false;
        if(use)CmdLayers247(origin247.position,origin247.forward,placing);
        return use;
    }

    [Header("Прицел")]
    [Tooltip("Откуда целимся — обычно камера (CameraRoot/Main Camera)")]
    [SerializeField] private Transform _aimOrigin;
    [SerializeField] private float _reach = 3f;
    [Tooltip("Слои, по которым ищем предметы")]
    [SerializeField] private LayerMask _interactMask = ~0;

    [Header("Заряженный бросок (ЛКМ зажат)")]
    [Tooltip("Сколько секунд удержания ЛКМ даёт максимальную силу броска")]
    [SerializeField] private float _maxChargeSeconds = 3f;

    [Header("Отладка")]
    [Tooltip("Писать в консоль, во что попал луч при нажатии F")]
    [SerializeField] private bool _debugRaycast;

    private PlayerHand _hand;
    public PlayerHand Hand => _hand;

    // ───────── параметры луча наружу ─────────
    // Прицел-лапка читает их, чтобы гарантированно целиться туда же, куда F.

    /// <summary>Точка и направление прицеливания. Никогда не null.</summary>
    public Transform AimOrigin => _aimOrigin != null ? _aimOrigin : transform;

    /// <summary>Дальность взаимодействия.</summary>
    public float Reach => _reach;

    /// <summary>Слои, по которым ищем предметы.</summary>
    public LayerMask InteractMask => _interactMask;

    // Состояние заряда ЛКМ (только для предметов с ChargedPrimaryUse).
    private bool _charging;
    private float _chargeStartTime;

    /// <summary>0..1 — текущий заряд, для UI (полоска силы броска).</summary>
    public float ChargeFraction01 => _charging
        ? Mathf.Clamp01((Time.time - _chargeStartTime) / _maxChargeSeconds)
        : 0f;

    private void Awake()
    {
        _hand = GetComponent<PlayerHand>();
    }

    private void Update()
    {
        if (IsServerInitialized) TickPipeValve();
        if (!base.IsOwner) return;
        if (ReadPipeValve()){_charging=false;return;}

        // Открыто меню — мир не трогаем. Иначе клик по кнопке в интерфейсе
        // уходит ещё и в применение предмета.
        if (UiModal.AnyOpen)
        {
            // Заряд сбрасываем: игрок отпустит ЛКМ уже над кнопкой меню, и
            // без сброса при закрытии меню улетел бы бросок на полную силу.
            _charging = false;
            return;
        }

        if (Input.GetKeyDown(KeyCode.R) && TryBurstPipe()) return;
        if(Input.GetKeyDown(KeyCode.F) && !_hand.HasItem && TryPressPickup(AimOrigin.position,AimOrigin.forward,false))
        {
            CmdPressPickup(AimOrigin.position,AimOrigin.forward);
            return;
        }
        if(ReadLayers247())return;
        if (Input.GetKeyDown(KeyCode.F)) TryInteract();
        if (Input.GetKeyDown(KeyCode.G)) TryDrop();
        if(ReadCoffee()){_charging=false;return;}

        // v36: предмет сам читает мышь (лепка котлеты в лапах) — не бросать и не применять
        if (_hand.HasItem && _hand.HeldItem.CapturesMouse) { _charging = false; return; }

        HandleChargedPrimary();

        if (Input.GetMouseButtonDown(1)) TryUse(false, 1f);
    }

    // ───────── ЛКМ: мгновенно (инструмент) или заряд-отпускание (ингредиент) ─────────

    private void HandleChargedPrimary()
    {
        bool itemWantsCharge = _hand.HasItem && _hand.HeldItem.ChargedPrimaryUse;

        if (Input.GetMouseButtonDown(0))
        {
            if (itemWantsCharge) { _charging = true; _chargeStartTime = Time.time; }
            else TryUse(true, 1f); // мгновенное применение (инструмент)
        }

        // Если предмет сменился/выброшен/потерян, пока заряжали — сбросить.
        if (_charging && !itemWantsCharge) _charging = false;

        if (_charging && Input.GetMouseButtonUp(0))
        {
            float charge = ChargeFraction01;
            _charging = false;
            TryUse(true, charge); // бросок с накопленной силой
        }
    }

    // ───────── F: взять / взаимодействовать ─────────

    [FishNet.Object.ServerRpc]
    private void CmdFilo246(FishNet.Object.NetworkObject tray, UnityEngine.Vector3 from, UnityEngine.Vector3 aim)
    {
        CatCooks.Food.FiloHand.Give(this,tray,from,aim);
    }

    [ServerRpc]
    private void CmdPressPickup(Vector3 origin,Vector3 direction)
    {
        if(!_hand || _hand.HasItem || (origin-transform.position).sqrMagnitude>16f)return;
        TryPressPickup(origin,direction,true);
    }

    // Use the same solid hit as the dough prompt, ignoring the tray receive trigger.
    private bool TryPressPickup(Vector3 origin,Vector3 direction,bool server)
    {
        if(!CodAssets.Aim(new Ray(origin,direction),transform,Mathf.Max(Reach,6f),out var hit))return false;
        var dough=hit.collider.GetComponentInParent<PastaSheet>();
        if(dough && dough.Profile && dough.Profile.DirectPress && !dough.Scraps)
        {
            if(server && dough.IsSpawned && !dough.ServerHolder && !dough.IsHeldNet && dough.CanPickup)
                _hand.ServerTryHold(dough);
            return true;
        }
        var press=hit.collider.GetComponentInParent<PastaPress>();
        if(!press || !press.CanReturn)return false;
        if(server)press.ReturnBall(_hand);
        return true;
    }

    private void TryInteract()
    {
        if (Hand != null && !Hand.HasItem)
        {
            var filo246 = CatCooks.Food.FiloHand.Aim(this,AimOrigin.position,AimOrigin.forward);
            if (filo246 != null)
            {
                CmdFilo246(filo246.NetworkObject,AimOrigin.position,AimOrigin.forward);
                return;
            }
        }

        // F работает с пустой рукой: подобрать предмет / сесть в технику /
        // нажать часть техники (рычаг).
        //
        // Исключение — инструменты, которые работают в связке с оборудованием:
        // ключ на гидранте, кольцо шланга, дуло пылесоса. Раньше они были
        // перечислены здесь списком типов, и каждый новый приходилось дописывать
        // вручную, иначе он молча переставал жать кнопки. Теперь предмет
        // объявляет это сам через AllowInteractWhileHeld.
        if (_hand.HasItem && !_hand.HeldItem.AllowInteractWhileHeld) return;

        Transform origin = AimOrigin;
        if (!AimHit(origin.position, origin.forward, _reach, _interactMask, out RaycastHit hit))
        {
            if (_debugRaycast) Debug.Log("[F] Луч никуда не попал");
            return;
        }

        if (_debugRaycast)
        {
            Debug.Log($"[F] Попал в: {hit.collider.name}, слой: " +
                      LayerMask.LayerToName(hit.collider.gameObject.layer));
        }

        // ВАЖЕН ПОРЯДОК: часть техники (рычаг) проверяем ПЕРВОЙ. Рычаг —
        // дочерний объект крана, а кран сам является InteractableItem, поэтому
        // GetComponentInParent<InteractableItem> "перехватил" бы рычаг и пытался
        // усадить игрока в кран вместо срабатывания рычага. Часть техники
        // специфичнее — у неё приоритет.
        // 1) Часть техники без своего NetworkObject (рычаг и т.п.).
        IVehiclePart part = hit.collider.GetComponentInParent<IVehiclePart>();
        if (part != null && part.OwningNetworkObject != null)
        {
            CmdInteractPart(part.OwningNetworkObject, part.PartId);
            return;
        }

        // 2) Иначе — самостоятельный предмет/техника (свой NetworkObject).
        InteractableItem item = hit.collider.GetComponentInParent<InteractableItem>();
        if (item != null)
        {
            // Если на объекте несколько кабин (автокран: шасси + кран), выбираем
            // ту, чей коллайдер сиденья совпал с задетым — чтобы сесть именно в
            // ту кабину, на которую смотрим, а не в первую попавшуюся.
            NetworkVehicle chosen = ResolveSeatByCollider(item, hit.collider);
            InteractableItem target = chosen != null ? chosen : item;
            if (chosen == null && target is IAimedInteract)                      // v23.67: предмету нужна точка прицела
            {
                CmdInteractAt(target.NetworkObject, hit.point);
                return;
            }
            CmdInteract(target.NetworkObject, target is NetworkVehicle nv ? nv.SeatIndexOnObject : -1);
            return;
        }
    }

    // ───────── v94: ЛУЧ «ЧТО ПОД ПРИЦЕЛОМ» — один на F и на прицел-лапку ─────────

    private static readonly RaycastHit[] _aimHits = new RaycastHit[32];

    /// <summary>
    /// v94. Куда смотрит игрок — для F и для прицела (CatPawCrosshair), чтобы подсвечивалось ровно то, что возьмётся.
    /// Баг был: F бил лучом С ТРИГГЕРАМИ и попадал в невидимую «полость» кастрюли (триггер приёма продуктов) —
    /// брал/дёргал кастрюлю, а картошку внутри достать было нельзя (прицел при этом подсвечивал картошку: он триггеры не видел).
    /// Теперь: 1) твёрдые коллайдеры, триггеры мимо; 2) первым попалась тара (край, стенка, дно), а за ней в пределах 0.8 м
    /// лежит продукт — берём продукт; 3) в таре промахнулся мимо мелкого куска — луч «потолще» (8 см) находит его.
    /// Ничего твёрдого — как раньше, с триггерами (вдруг у чего-то есть только триггер).
    /// </summary>
    public static bool AimHit(Vector3 origin, Vector3 dir, float reach, LayerMask mask, out RaycastHit hit)
    {
        int n = Physics.RaycastNonAlloc(origin, dir, _aimHits, reach, mask, QueryTriggerInteraction.Ignore);
        if (n == 0) return Physics.Raycast(origin, dir, out hit, reach, mask);
        int first = 0;
        for (int i = 1; i < n; i++) if (_aimHits[i].distance < _aimHits[first].distance) first = i;
        hit = _aimHits[first];
        CatCooks.Food.Cookware cw = hit.collider.GetComponentInParent<CatCooks.Food.Cookware>();
        if (cw == null || hit.collider.GetComponentInParent<CatCooks.Food.FoodPiece>() != null) return true;

        // первой попалась тара — ищем продукт за её краем / в ней
        float limit = hit.distance + 0.8f, best = float.MaxValue;
        RaycastHit pick = default;
        for (int i = 0; i < n; i++)
        {
            if (_aimHits[i].distance > limit || _aimHits[i].distance >= best) continue;
            CatCooks.Food.FoodPiece fp = _aimHits[i].collider.GetComponentInParent<CatCooks.Food.FoodPiece>();
            if (fp == null || fp.IsHeld) continue;
            best = _aimHits[i].distance; pick = _aimHits[i];
        }
        if (best == float.MaxValue)
        {
            int m = Physics.SphereCastNonAlloc(origin, 0.08f, dir, _aimHits, Mathf.Min(reach, limit), mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < m; i++)
            {
                if (_aimHits[i].distance <= 0f) continue;                 // уже внутри сферы у глаз
                CatCooks.Food.FoodPiece fp = _aimHits[i].collider.GetComponentInParent<CatCooks.Food.FoodPiece>();
                if (fp == null || fp.IsHeld || _aimHits[i].distance >= best) continue;
                best = _aimHits[i].distance; pick = _aimHits[i];
            }
        }
        if (best < float.MaxValue) hit = pick;
        return true;
    }

    /// <summary>Среди всех кабин объекта ищет ту, чей SeatCollider = задетый
    /// коллайдер (или задетый коллайдер — потомок SeatCollider в иерархии).
    /// Если совпадений нет — null (используется дефолт).</summary>
    private NetworkVehicle ResolveSeatByCollider(InteractableItem item, Collider hitCol)
    {
        NetworkVehicle[] all = item.NetworkObject.GetComponentsInChildren<NetworkVehicle>(true);

        // Сначала точное совпадение.
        foreach (NetworkVehicle v in all)
            if (v.SeatCollider != null && v.SeatCollider == hitCol)
                return v;

        // Затем — если задетый коллайдер лежит ВНУТРИ иерархии SeatCollider
        // (например меш кабины — дочерний объект коллайдера сиденья).
        foreach (NetworkVehicle v in all)
            if (v.SeatCollider != null && hitCol.transform.IsChildOf(v.SeatCollider.transform))
                return v;

        // И наоборот — если SeatCollider дочерний задетому (крупный коллайдер).
        foreach (NetworkVehicle v in all)
            if (v.SeatCollider != null && v.SeatCollider.transform.IsChildOf(hitCol.transform)
                && all.Length > 1)
                return v;

        return null;
    }

    [ServerRpc]
    private void CmdInteract(NetworkObject target, int seatIndex)
    {
        if (target == null) return;

        // Если указана конкретная кабина (seatIndex >= 0) — вызываем её.
        if (seatIndex >= 0)
        {
            NetworkVehicle[] seats = target.GetComponentsInChildren<NetworkVehicle>(true);
            foreach (NetworkVehicle v in seats)
            {
                if (v.SeatIndexOnObject != seatIndex) continue;
                if (Vector3.Distance(transform.position, target.transform.position) > _reach + 4f)
                    return;
                v.ServerInteract(this);
                return;
            }
        }

        // Иначе — обычная одиночная техника/предмет.
        InteractableItem item = target.GetComponent<InteractableItem>();
        if (item == null) return;

        float reach = _reach + 1.5f;
        if (Vector3.Distance(transform.position, target.transform.position) > reach &&
            (!item.TryGetComponent(out PlovPot kazan) || !kazan.CanReachBody(transform.position, reach)))
            return;

        item.ServerInteract(this);
    }

    /// <summary>v23.67: F по предмету, которому важна точка прицела (IAimedInteract).</summary>
    [ServerRpc]
    private void CmdInteractAt(NetworkObject target, Vector3 hitPoint)
    {
        if (target == null) return;
        InteractableItem item = target.GetComponent<InteractableItem>();
        if (item == null) return;
        if (Vector3.Distance(transform.position, target.transform.position) > _reach + 1.5f)
            return;
        if (Vector3.Distance(transform.position, hitPoint) > _reach + 2f) hitPoint = target.transform.position;   // точка — только рядом с игроком
        if (item is IAimedInteract aimed) aimed.ServerInteractAt(this, hitPoint);
        else item.ServerInteract(this);
    }

    [ServerRpc]
    private void CmdInteractPart(NetworkObject owner, int partId)
    {
        if (owner == null) return;

        // Находим нужную часть среди частей машины по PartId и применяем.
        // v29.8: дистанция — до САМОЙ части (длинная труба: её корень может быть за 30 м, а выход — рядом).
        foreach (IVehiclePart part in owner.GetComponentsInChildren<IVehiclePart>(true))
        {
            if (part.PartId != partId) continue;
            Vector3 at = part is Component pc ? pc.transform.position : owner.transform.position;
            if (Vector3.Distance(transform.position, at) > _reach + 4f &&
                Vector3.Distance(transform.position, owner.transform.position) > _reach + 4f)
            {
                Debug.Log($"[F] часть {partId} у «{owner.name}» далеко — не дотянуться", this);
                return;
            }
            part.ServerUse(this);
            return;
        }
    }

    // ───────── G: бросить ─────────

    private void TryDrop()
    {
        if (!_hand.HasItem) return;
        CmdDrop(AimOrigin.position, AimOrigin.forward);
    }

    [ServerRpc]
    private void CmdDrop(Vector3 origin, Vector3 tossDirection)
    {
        _hand.ServerSetAim(origin, tossDirection);                       // v86: отпустить — с учётом, откуда смотрит
        if (TryPlaceBread()) return;
        _hand.ServerDrop(tossDirection);
    }

    // ───────── ЛКМ / ПКМ: применение ─────────

    private void TryUse(bool primary, float charge)
    {
        if (!_hand.HasItem)
        {
            if (primary) TryPaw();                                               // v29.9: пустая лапа — шлепок
            return;
        }
        Transform origin = AimOrigin;
        CmdUse(primary, origin.position, origin.forward, charge);
    }

    // ───────── v29.9: ШЛЕПОК ЛАПОЙ (ЛКМ с пустой рукой) — обезвредить крысу ─────────

    private float _pawLocalAt;

    private void TryPaw()
    {
        if (Time.time < _pawLocalAt) return;
        _pawLocalAt = Time.time + .35f;
        Transform origin = AimOrigin;
        CmdPaw(origin.position, origin.forward);
    }

    private float _pawServerAt;

    [ServerRpc]
    private void CmdPaw(Vector3 origin, Vector3 direction)
    {
        if (Time.time < _pawServerAt) return;
        _pawServerAt = Time.time + .3f;
        if ((origin - transform.position).sqrMagnitude > 9f) origin = transform.position + Vector3.up;   // защита от чужих координат
        direction = direction.sqrMagnitude > .001f ? direction.normalized : transform.forward;
        Vector3 flat = Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
        if (flat.sqrMagnitude < .01f) flat = transform.forward;

        if (CatCooks.Food.TatinDough.ServerPawUse(_hand, origin, direction, _reach)) return;

        // v36: котлеты — лапой взять комок фарша из тары / перевернуть котлету в лотке с сухарями
        if (CatCooks.Food.CutletPatty.ServerPawUse(this, origin, direction)) return;

        // крыса маленькая и у ног: берём ближайшую впереди (конус), а не точное попадание лучом
        CCRatMob best = null; float bestScore = float.MaxValue;
        foreach (CCRatMob rat in CCRatMob.All)
        {
            if (rat == null || !rat.IsServerInitialized) continue;
            Vector3 to = rat.transform.position + Vector3.up * .1f - origin;
            float dist = to.magnitude;
            if (dist > _reach + .3f) continue;
            Vector3 toFlat = Vector3.ProjectOnPlane(to, Vector3.up);
            float ang = toFlat.sqrMagnitude < .01f ? 0f : Vector3.Angle(flat, toFlat);
            if (ang > 55f) continue;
            float score = dist + ang * .02f;
            if (score < bestScore) { bestScore = score; best = rat; }
        }
        if (best != null && best.ServerKnock(flat, transform.position)) return;
        if (CCRatMob.All.Count > 0) Debug.Log("[Лапа] шлёп — мимо", this);
    }

    [ServerRpc]
    private void CmdUse(bool primary, Vector3 origin, Vector3 direction, float charge)
    {
        InteractableItem item = _hand.HeldItem;
        if (item == null) return;

        _hand.ServerSetAim(origin, direction);                           // v86: бросок — в точку под прицелом
        if (primary && TryPlaceBread()) return;
        UseContext ctx = new UseContext(base.Owner, origin, direction, charge, _hand);
        if (primary) item.ServerPrimaryUse(ctx);
        else item.ServerSecondaryUse(ctx);
    }

    private string _breadRackHint;
    private float _breadRackHintUntil;

    private bool TryPlaceBread()
    {
        if (!KvassBreadRack.TryPlaceHeld(_hand, _reach, out string hint)) return false;
        if (base.Owner != null && base.Owner.IsActive) TargetBreadRackHint(base.Owner, hint ?? string.Empty);
        return true;
    }

    [TargetRpc]
    private void TargetBreadRackHint(NetworkConnection player, string hint)
    {
        _breadRackHint = hint;
        _breadRackHintUntil = Time.unscaledTime + 2.5f;
    }

    // A focused player stays at the wheel and keeps the normal camera look.
    private readonly SyncVar<HydrantNut> _pipeNut = new(null);
    private CCColdPipeValve _serverValve;
    private FirstPersonController _pipeMovement;
    private bool _pipeWasSuspended, _pipeExiting;
    private int _pipeDirection, _lastPipeInput;
    private float _pipeHeartbeat, _pipeLease, _pipeInputUntil;

    public bool ServerFocusPipeValve(CCColdPipeValve valve)
    {
        if (!IsServerInitialized || _serverValve!=null || valve==null || !NearWheel(valve)) return false;
        _serverValve=valve;
        _pipeDirection=0;
        _pipeLease=Time.unscaledTime+2.5f;
        _pipeNut.Value=valve.nut;
        return true;
    }

    private bool NearWheel(CCColdPipeValve valve)
    {
        return Vector3.Distance(transform.position,valve.transform.position)<=Reach+1.25f;
    }

    private void TickPipeValve()
    {
        if (_serverValve==null){
            if (_pipeNut.Value!=null) EndPipeFocus();
            return;
        }
        if (!_serverValve.isActiveAndEnabled || !NearWheel(_serverValve) || Time.unscaledTime>_pipeLease){
            EndPipeFocus();
            return;
        }
        if (_pipeDirection!=0 && Time.unscaledTime<=_pipeInputUntil){
            var nut=_serverValve.nut;
            nut.ServerSetPipeOpening(nut.Open01 + _pipeDirection * Time.deltaTime / Mathf.Max(.5f,_serverValve.travelSeconds));
        }
    }

    private void EndPipeFocus()
    {
        if (_serverValve!=null) _serverValve.Release(this);
        _serverValve=null;
        _pipeDirection=0;
        _pipeNut.Value=null;
    }

    private bool ReadPipeValve()
    {
        var nut=_pipeNut.Value;
        if (nut==null){
            LeavePipeControls();
            return false;
        }
        if (_pipeMovement==null){
            _pipeMovement=GetComponent<FirstPersonController>();
            if (_pipeMovement!=null){
                _pipeWasSuspended=_pipeMovement.CraneSuspended;
                _pipeMovement.SetCraneSuspended(true,Vector3.zero);
            }
            _lastPipeInput=2;
        }
        if (_pipeExiting) return true;
        if (UiModal.AnyOpen || Input.GetKeyDown(KeyCode.F)){
            _pipeExiting=true;
            CmdLeavePipeValve(nut);
            return true;
        }
        int direction=(Input.GetKey(KeyCode.D)?1:0)-(Input.GetKey(KeyCode.A)?1:0);
        if (direction!=_lastPipeInput || Time.unscaledTime>=_pipeHeartbeat){
            _lastPipeInput=direction;
            _pipeHeartbeat=Time.unscaledTime+.15f;
            CmdTurnPipeValve(nut,direction);
        }
        return true;
    }

    [ServerRpc]
    private void CmdTurnPipeValve(HydrantNut expected,int direction)
    {
        if (_serverValve==null || expected!=_serverValve.nut || !NearWheel(_serverValve)) return;
        _pipeDirection=Mathf.Clamp(direction,-1,1);
        _pipeInputUntil=Time.unscaledTime+.45f;
        _pipeLease=Time.unscaledTime+2.5f;
    }

    [ServerRpc]
    private void CmdLeavePipeValve(HydrantNut expected)
    {
        if (_serverValve!=null && expected==_serverValve.nut) EndPipeFocus();
    }

    CoffeeBrew heldLift;
    float nextLift;
    int coffeeDepth=2;
    bool CoffeeHit(Vector3 from,Vector3 dir,out RaycastHit hit)
    {
        hit=default;
        float nearest=Reach+.01f;
        var item=_hand.HeldItem;
        foreach(var h in Physics.RaycastAll(from,dir,Reach,~0,QueryTriggerInteraction.Collide))
        {
            var tr=h.collider.transform;
            if(h.distance>=nearest || tr.IsChildOf(transform) || (item && tr.IsChildOf(item.transform)))continue;
            if(h.collider.isTrigger && !tr.GetComponentInParent<Cookware>())continue;
            if(h.collider.isTrigger && tr.GetComponentInParent<CoffeeSandBed>())continue;
            nearest=h.distance;hit=h;
        }
        return hit.collider!=null;
    }
    [ServerRpc]
    void CmdPlateBrulee(Vector3 from,Vector3 dir)
    {
        if(!_hand || !_hand.HeldItem || !_hand.HeldItem.TryGetComponent<Cookware>(out var plate) ||
           !(Vector3.Distance(from,transform.position)<3f))return;
        if(KroshkaOvenNests.AimCup(new Ray(from,dir),Reach,transform,plate.transform,out var oven,
            out int row,out int cup,out _))oven.Plate(row,cup,plate);
    }

    float nextVegetableCut;
    [ServerRpc]
    void CmdVegetableAction(Vector3 from,Vector3 direction)
    {
        if(!_hand || !_hand.HeldItem || !(Vector3.Distance(from,transform.position)<3f))return;
        var held=_hand.HeldItem;
        if(KroshkaOvenNests.AimVeg(new Ray(from,direction),Reach,transform,held.transform,
            false,out var rack,out int slot))rack.VegAction(_hand,slot);
    }

    bool ReadCoffee()
    {
        if(!_hand)return false;
        bool left=Input.GetMouseButton(0),right=Input.GetMouseButtonDown(1);
        int wheel=System.Math.Sign(Input.mouseScrollDelta.y);
        var item=_hand.HeldItem;
        if(heldLift && (!left || item || !heldLift.Docked))
        {
            CmdLiftCoffee(heldLift.NetworkObject,false,0);heldLift=null;
        }
        if(item)
        {
            if(left && CoffeePrep.VegAvailable &&
               (item is ISawTool ||
                (item.TryGetComponent<Cookware>(out var serving) && AsianFinish.Dish(serving))) &&
               KroshkaOvenNests.AimVeg(new Ray(AimOrigin.position,AimOrigin.forward),Reach,transform,item.transform,
                   false,out _,out _))
            {
                if(item is ISawTool)
                {
                    if(Time.time>=nextVegetableCut){nextVegetableCut=Time.time+.1f;CmdVegetableAction(AimOrigin.position,AimOrigin.forward);}
                }
                else if(Input.GetMouseButtonDown(0))CmdVegetableAction(AimOrigin.position,AimOrigin.forward);
                return true;
            }
            if(left && item.TryGetComponent<Cookware>(out var dish) && AsianFinish.Dish(dish) &&
               KroshkaOvenNests.AimCup(new Ray(AimOrigin.position,AimOrigin.forward),Reach,transform,item.transform,
                   out _,out _,out _,out _))
            {
                if(Input.GetMouseButtonDown(0))CmdPlateBrulee(AimOrigin.position,AimOrigin.forward);
                return true;
            }
            if(!item.TryGetComponent<CoffeeBrew>(out _))return false;
            coffeeDepth=Mathf.Clamp(coffeeDepth+wheel,0,3);
            if(Input.GetMouseButtonDown(0) || right)
                CmdPlaceCoffee(AimOrigin.position,AimOrigin.forward,coffeeDepth,right);
            return true;
        }
        if(!left && wheel==0)return false;
        if(!heldLift)
        {
            if(!CoffeeHit(AimOrigin.position,AimOrigin.forward,out var contact))return false;
            var target=contact.collider.GetComponentInParent<CoffeeBrew>();
            if(!target || !target.Docked)return false;
            if(!left){CmdLiftCoffee(target.NetworkObject,false,wheel);return true;}
            heldLift=target;nextLift=0;
        }
        if(Time.time>=nextLift || wheel!=0)
        {
            nextLift=Time.time+.1f;
            CmdLiftCoffee(heldLift.NetworkObject,true,wheel);
        }
        return true;
    }

    [ServerRpc]
    void CmdLiftCoffee(NetworkObject target,bool lift,int wheel)
    {
        if(!target || !_hand || _hand.HasItem || !target.TryGetComponent<CoffeeBrew>(out var brew))return;
        if(Vector3.Distance(transform.position,brew.transform.position)>Reach+2.5f)return;
        brew.Control(_hand,lift,wheel);
    }

    [ServerRpc]
    void CmdPlaceCoffee(Vector3 from,Vector3 dir,int level,bool pour)
    {
        if(!_hand || !_hand.HeldItem || !_hand.HeldItem.TryGetComponent<CoffeeBrew>(out var brew) ||
           !(Vector3.Distance(from,transform.position)<3f) || !(Mathf.Abs(dir.sqrMagnitude-1)<.05f) ||
           !CoffeeHit(from,dir,out var h))return;
        var tr=h.collider.transform;
        if(pour){brew.Pour(_hand,tr.GetComponentInParent<Cookware>());return;}
        var sand=tr.GetComponentInParent<CoffeeSandBed>();
        if(!sand)
            foreach(var vessel in Cookware.All)
                if(vessel && vessel.TryGetComponent<CoffeeSandBed>(out var candidate) && candidate.Surface==tr)
                {sand=candidate;break;}
        if(sand && tr==sand.Surface && Vector3.Dot(h.normal,tr.up)>.7f)brew.Place(_hand,sand,h.point,level);
    }

    private void OnGUI()
    {
        if(IsOwner && !UiModal.AnyOpen)CatCooks.Food.FiloLayers.Gui();
        if (!IsOwner || UiModal.AnyOpen) return;
        if(heldLift && heldLift.Docked)
            GUI.Box(new Rect(Screen.width*.5f-270,Screen.height*.70f,540,48),heldLift.Status());
        if(_hand && _hand.HeldItem && _hand.HeldItem.TryGetComponent<CoffeeBrew>(out _))
            GUI.Box(new Rect(Screen.width*.5f-270,Screen.height*.72f,540,28),$"ЛКМ на песок · колесо — глубина {coffeeDepth}/3 · ПКМ в кружку");
        if (!string.IsNullOrEmpty(_breadRackHint) && Time.unscaledTime < _breadRackHintUntil)
            GUI.Box(new Rect(Screen.width * 0.5f - 215f, Screen.height * 0.78f, 430f, 26f), _breadRackHint);
        if (_pipeNut.Value==null) return;
        var rect=new Rect(Screen.width*.5f-215f,Screen.height*.73f,430f,28f);
        GUI.Box(rect,$"Вентиль   {Mathf.RoundToInt(_pipeNut.Value.Open01*100f)}%     A закрыть   ·   D открыть   ·   F отпустить");
    }

    private void LeavePipeControls()
    {
        if (_pipeMovement!=null) _pipeMovement.SetCraneSuspended(_pipeWasSuspended,Vector3.zero);
        _pipeMovement=null;
        _pipeExiting=false;
    }

    private bool TryBurstPipe()
    {
        var origin=AimOrigin;
        if (!Physics.Raycast(origin.position,origin.forward,out var hit,Reach,InteractMask)) return false;
        var hatch=hit.collider.GetComponentInParent<CCInspectionHatch>();
        if (hatch==null || !hatch.CanBurst) return false;
        CmdBurstPipe(hatch,origin.position,origin.forward);
        return true;
    }

    [ServerRpc]
    private void CmdBurstPipe(CCInspectionHatch hatch,Vector3 origin,Vector3 aim)
    {
        if (_serverValve!=null || hatch==null || !hatch.CanBurst || aim.sqrMagnitude<.9f) return;
        if ((origin-transform.position).sqrMagnitude>6.25f) return;
        if (Physics.Raycast(origin,aim.normalized,out var hit,Reach+.15f,InteractMask) &&
            hit.collider.GetComponentInParent<CCInspectionHatch>()==hatch) hatch.ServerBurst();
    }

    private void OnDisable()
    {
        if (IsServerInitialized && _serverValve!=null) EndPipeFocus();
        LeavePipeControls();
    }

    public override void OnStopClient()
    {
        LeavePipeControls();
        base.OnStopClient();
    }

    public override void OnStopServer()
    {
        if (_serverValve!=null) EndPipeFocus();
        base.OnStopServer();
    }
}
