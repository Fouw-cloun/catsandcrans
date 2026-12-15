using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// КЛЕЩИ — горячее руками не взять, клещами можно.
    ///   ЛКМ по рёбрам — перевернуть (любые, и горячие).
    ///   ПКМ по рёбрам — взять (повиснут на клещах); ещё раз ПКМ — отпустить.
    ///   Взятые: ЛКМ — поставить ровно (смотришь на решётку духовки или на стол).
    /// ═══ НА КОРНЕ ═══ NetworkObject · NetworkTransform · Rigidbody · коллайдер · этот компонент.
    /// Tip — дочерняя точка между губками (меню ставит на дальний конец модели).
    /// Jaw A / Jaw B — по желанию: губки, сходятся, когда что-то держишь.
    /// </summary>
    public sealed class TongsItem : PickupItem
    {
        [SerializeField] private Transform _tip;
        [Tooltip("Губки (по желанию) — сходятся (поворот вокруг своей Y), когда держишь")]
        [SerializeField] private Transform _jawA, _jawB;
        [SerializeField] private float _jawClose = 5f;
        [SerializeField] private float _reach = 3f;
        [SerializeField] private bool _log = true;

        private readonly SyncVar<NetworkObject> _holding = new SyncVar<NetworkObject>(null);
        private Quaternion _jawARest, _jawBRest;
        private float _jaw;
        private readonly SyncVar<string> _fishNotice = new(string.Empty);
        private CodFillet HeldFish() => _holding.Value != null ? _holding.Value.GetComponent<CodFillet>() : null;
        internal string CodHint()
        {
            var fish = HeldFish();
            return fish != null ? fish.Hint() + (string.IsNullOrEmpty(_fishNotice.Value) ? "" : "\n" + _fishNotice.Value) : null;
        }

        public Transform Tip => _tip != null ? _tip : transform;
        public bool Holding => _holding.Value != null;
        internal bool HoldingCod => HeldFish() != null;
        internal float FishReach => ToolRay.Reach(_reach);

        protected override void Awake()
        {
            base.Awake();
            _canPickup = true;
            if (_tip == null) _tip = transform.Find("Tip");
            if (_jawA != null) _jawARest = _jawA.localRotation;
            if (_jawB != null) _jawBRest = _jawB.localRotation;
        }

        ChashuPiece Roll => _holding.Value ? _holding.Value.GetComponent<ChashuPiece>():null;
        readonly SyncVar<int> noodle=new();
        readonly SyncVar<bool> ribbon=new();
        Transform bundle;
        bool shownRibbon;
        float nextWind;
        [ServerRpc(RequireOwnership=true)]
        void CmdWindNest()
        {
            if(!ServerHolder || ServerHolder.HeldItem!=this || noodle.Value<1 || noodle.Value>=5 || Time.time<nextWind)return;
            nextWind=Time.time+.035f;noodle.Value++;
        }
        void ShowNest()
        {
            var a=PastaProfile.Ramen;
            if(noodle.Value==0 || !a)
            {
                if(bundle)bundle.gameObject.SetActive(false);
                return;
            }
            if(!bundle || shownRibbon!=ribbon.Value)
            {
                if(bundle)Destroy(bundle.gameObject);
                shownRibbon=ribbon.Value;
                var src=shownRibbon?a.WideNest:a.Nest;
                var g=new GameObject("Лапша на клещах");
                bundle=g.transform;bundle.SetParent(Tip,false);
                g.AddComponent<MeshFilter>().sharedMesh=src.GetComponent<MeshFilter>().sharedMesh;
                g.AddComponent<MeshRenderer>().sharedMaterials=src.GetComponent<MeshRenderer>().sharedMaterials;
            }
            bundle.gameObject.SetActive(true);
            float f=(noodle.Value-1)*.25f;
            bundle.position=Tip.position-Vector3.up*(.19f-.11f*f);
            bundle.rotation=Quaternion.Euler(0,180*f,0);
            var s=Tip.lossyScale;
            bundle.localScale=new Vector3((.46f+.54f*f)/Mathf.Max(.001f,Mathf.Abs(s.x)),(2.4f-1.4f*f)/Mathf.Max(.001f,Mathf.Abs(s.y)),(.46f+.54f*f)/Mathf.Max(.001f,Mathf.Abs(s.z)));
        }
        void OnGUI()
        {
            if(!IsOwner || !IsHeldNet || noodle.Value==0)return;
            GUI.Box(new Rect(Screen.width/2-210,Screen.height-184,420,26),noodle.Value==5?
                "Гнездо готово · ПКМ на свободную поверхность":$"Намотка · колесо мыши · {(noodle.Value-1)*25}%");
        }
        float pastaAt,mouseTurns;
        Vector2 priorMotion;
        [ServerRpc(RequireOwnership=true)]
        void CmdPasta(Vector3 o,Vector3 d,float turns)
        {
            if(!ServerHolder || ServerHolder.HeldItem!=this || Holding || (o-ServerHolder.transform.position).sqrMagnitude>16)return;
            if(!CodAssets.Aim(new Ray(o,d),transform,5,out var h))return;
            var pump=h.collider.GetComponentInParent<PastaStation>();
            if(!pump)return;
            if(h.transform==pump.Wheel)pump.Work(false,turns);
            else if(h.transform==pump.Outlet || h.transform.IsChildOf(pump.Outlet))pump.Work(true,turns);
        }
        float turnAt;
        void Update()
        {
            if(IsClientInitialized)ShowNest();
            if(!IsOwner || UiModal.AnyOpen)return;
            if(noodle.Value!=0)
            {
                if(IsHeldNet && Mathf.Abs(Input.mouseScrollDelta.y)>.01f)CmdWindNest();
                return;
            }
            if(!Holding && IsHeldNet && Input.GetMouseButton(0) && Camera.main)
            {
                var t=Camera.main.transform;
                if(CodAssets.Aim(new Ray(t.position,t.forward),transform,5,out var h) &&
                   h.collider.GetComponentInParent<PastaStation>())
                {
                    var v=new Vector2(Input.GetAxisRaw("Mouse X"),Input.GetAxisRaw("Mouse Y"));
                    if(v.sqrMagnitude>.0001f)
                    {
                        if(priorMotion.sqrMagnitude>0)mouseTurns+=Mathf.Min(65,Vector2.Angle(priorMotion,v))/360f;
                        priorMotion=v;
                    }
                    if(Time.time>=pastaAt && mouseTurns>.004f)
                    {pastaAt=Time.time+.05f;CmdPasta(t.position,t.forward,mouseTurns);mouseTurns=0;}
                    return;
                }
            }
            priorMotion=Vector2.zero;mouseTurns=0;
            if(!Roll)return;
            float scroll=Input.mouseScrollDelta.y;
            if(Mathf.Abs(scroll)>.01f)CmdTurn(scroll>0);
        }
        [ServerRpc(RequireOwnership=true)]
        void CmdTurn(bool positive)
        {
            if(!ServerHolder || !Roll || Time.time<turnAt)return;
            turnAt=Time.time+.09f;
            Roll.Rotate(positive ? 1:-1);
        }
        void DropRoll()
        {
            if(!Roll)return;
            Roll.Release();_holding.Value=null;
        }
        private RibsRack AimRack(UseContext ctx)
        {
            Vector3 dir = ctx.Direction.sqrMagnitude > 1e-6f ? ctx.Direction.normalized : transform.forward;
            RaycastHit[] hits = Physics.RaycastAll(ctx.Origin, dir, _reach, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; RibsRack res = null;
            foreach (RaycastHit h in hits)
            {
                if (h.collider == null || h.collider.transform.IsChildOf(transform) || h.distance >= best) continue;
                RibsRack r = h.collider.GetComponentInParent<RibsRack>();
                if (r == null) continue;
                best = h.distance; res = r;
            }
            return res;
        }

        /// <summary>ЛКМ: перевернуть рёбра / поставить взятые.</summary>
        public override void ServerPrimaryUse(UseContext ctx)
        {
            if(noodle.Value!=0)return;
            if(!Holding && ServerHolder && PastaProfile.Ramen && PastaProfile.Ramen.DirectPress &&
               (ctx.Origin-ServerHolder.transform.position).sqrMagnitude<16f)
            {
                var tray=FiloFinish.Aim(new Ray(ctx.Origin,ctx.Direction),FishReach,transform,ServerHolder.transform,out _);
                if(tray && RamenPrep.Tray(tray))
                {
                    var a=PastaProfile.Ramen;
                    bool wide=a.Ribbon && tray.CountOf(a.Ribbon.Id)>0;
                    var def=wide?a.Ribbon:a.Raw;
                    if(tray.CountOf(def.Id)>0 && tray.ServerTake(def.Id,1)==1)
                    {ribbon.Value=wide;noodle.Value=1;return;}
                }
            }
            if(Roll){Roll.Rotate(1);return;}
            if(!Holding && CodAssets.Aim(ctx,transform,FishReach,out var beefHit) &&
                beefHit.collider.GetComponentInParent<WellingtonBeef>() is WellingtonBeef beef)
            {beef.Turn();return;}
            if(!Holding && CodAssets.Aim(ctx,transform,5,out var stationHit) && stationHit.collider.GetComponentInParent<PastaStation>())return;
            if(!Holding && CodAssets.Aim(ctx,transform,FishReach,out var meatHit) &&
               meatHit.collider.GetComponentInParent<ChashuPiece>() is ChashuPiece m && m.Pork)
            {if(!m.TurnInPan() && m.Grab(this))_holding.Value=m.NetworkObject;return;}
            CodFillet fish = HeldFish();
            if (fish != null)
            {
                CodAssets.Aim(ctx, transform, FishReach, out RaycastHit target);
                Cookware plate = ctx.Hand != null && (ctx.Origin - ctx.Hand.transform.position).sqrMagnitude <= 16f &&
                    ctx.Direction.sqrMagnitude > .5f && fish.ReadyToPlate
                    ? FishServingPlate.Aim(new Ray(ctx.Origin, ctx.Direction.normalized), FishReach, transform, fish.transform)
                    : null;
                _fishNotice.Value = fish.ServerUseTongs(this, target, plate) ?? "";
                if (!fish.IsHeldBy(this)) _holding.Value = null;
                return;
            }
            RibsRack held = HeldRack();
            if (held != null)
            {
                if (GrillPlacement.Find(ctx, held.transform, _reach, out GrillPlacement.Spot spot))
                {
                    held.ServerRelease();
                    _holding.Value = null;
                    held.PlaceFlat(spot);
                    if (_log) Debug.Log($"[Клещи] поставил «{held.name}»" + (spot.Oven != null ? $" на решётку «{spot.Oven.name}»" : ""), this);
                }
                else if (_log) Debug.Log("[Клещи] некуда поставить — смотри на решётку духовки или на стол (ПКМ — просто отпустить)", this);
                return;
            }
            RibsRack r = AimRack(ctx);
            if (r == null) { if (_log) Debug.Log("[Клещи] ЛКМ по рёбрам — перевернуть, ПКМ — взять", this); return; }
            r.ServerFlip("клещами");
        }

        /// <summary>ПКМ: взять / отпустить.</summary>
        public override void ServerSecondaryUse(UseContext ctx)
        {
            if(noodle.Value!=0)
            {
                if(noodle.Value==5 && CodAssets.Aim(ctx,transform,FishReach,out var place) && place.normal.y>.5f)
                {
                    var prefab=ribbon.Value?PastaProfile.Ramen.WideNest:PastaProfile.Ramen.Nest;
                    if(!prefab)return;
                    noodle.Value=0;
                    Spawn(Instantiate(prefab,place.point+Vector3.up*.14f,Quaternion.identity));
                }
                return;
            }
            if(!Holding && CodAssets.Aim(ctx,transform,5,out var pad) &&
                pad.collider.GetComponentInParent<PastaPress>() is PastaPress press)
            {press.Exchange(0);return;}
            if(Roll){DropRoll();return;}
            if(!Holding && CodAssets.Aim(ctx,transform,5,out var nozzle) &&
                nozzle.collider.GetComponentInParent<PastaStation>() is PastaStation pump)
            {pump.ReleaseNest();return;}
            if(!Holding && CodAssets.Aim(ctx,transform,FishReach,out var meatHit) &&
               meatHit.collider.GetComponentInParent<ChashuPiece>() is ChashuPiece m && m.Pork)
            {if(m.Grab(this))_holding.Value=m.NetworkObject;return;}
            CodFillet fish = HeldFish();
            if (fish != null)
            {
                fish.ServerRelease();
                _holding.Value = null;
                _fishNotice.Value = "";
                return;
            }
            if (!Holding && CodAssets.Aim(ctx, transform, FishReach, out RaycastHit target))
            {
                CodFillet aimed = target.collider.GetComponentInParent<CodFillet>();
                if (aimed == null && target.collider.GetComponentInParent<CodOilPan>() is CodOilPan pan)
                    aimed = pan.ServerAimAtFillet(ctx, target, FishReach);
                if (aimed != null)
                {
                    if (aimed.ServerGrab(this))
                    {
                        _holding.Value = aimed.NetworkObject;
                        _fishNotice.Value = "";
                    }
                    return;
                }
            }
            RibsRack held = HeldRack();
            if (held != null)
            {
                held.ServerRelease();
                _holding.Value = null;
                if (_log) Debug.Log($"[Клещи] отпустил «{held.name}»", this);
                return;
            }
            RibsRack r = AimRack(ctx);
            if (r == null) { if (_log) Debug.Log("[Клещи] ПКМ по рёбрам — взять (горячие тоже)", this); return; }
            if (r.ServerGrab(base.NetworkObject)) _holding.Value = r.NetworkObject;
        }

        private RibsRack HeldRack()
        {
            NetworkObject h = _holding.Value;
            if (h == null) return null;
            RibsRack r = h.GetComponent<RibsRack>();
            if (r == null || r.GrabbedBy != base.NetworkObject) { _holding.Value = null; return null; }
            return r;
        }

        public override void ServerOnDrop(PlayerHand hand, Vector3 tossDirection, float force = 0f)
        {
            ReleaseFish();
            RibsRack held = HeldRack();
            if (held != null) { held.ServerRelease(); _holding.Value = null; }
            base.ServerOnDrop(hand, tossDirection, force);
        }

        public override void ServerReleaseOrphan()
        {
            ReleaseFish();
            base.ServerReleaseOrphan();
        }

        private void ReleaseFish()
        {
            DropRoll();
            if (!(HeldFish() is CodFillet fish)) return;
            fish.ServerRelease();
            _holding.Value = null;
            _fishNotice.Value = "";
        }

        private void LateUpdate()
        {
            _jaw = Mathf.MoveTowards(_jaw, Holding || noodle.Value>0 ? 1f : 0f, Time.deltaTime * 6f);
            if (_jawA != null) _jawA.localRotation = _jawARest * Quaternion.Euler(0f, _jawClose * _jaw, 0f);
            if (_jawB != null) _jawB.localRotation = _jawBRest * Quaternion.Euler(0f, -_jawClose * _jaw, 0f);
        }

#if UNITY_EDITOR
        public void EditorSetup(Transform tip) { _tip = tip; UnityEditor.EditorUtility.SetDirty(this); }
#endif
    }
}
