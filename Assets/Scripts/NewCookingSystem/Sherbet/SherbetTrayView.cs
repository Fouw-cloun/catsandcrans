using UnityEngine;

namespace CatCooks.Food
{
    [DefaultExecutionOrder(900)]
    [DisallowMultipleComponent]
    public sealed class SherbetTrayView : MonoBehaviour
    {
        private Cookware _tray;
        private BoxCollider _box;
        private Transform _anchor;
        private FoodHeapRenderer _heap;
        private CookwareHeapVisual _heapView;
        private MeshRenderer _native, _pool;
        private Mesh _mesh;
        private Material _fallback;
        private readonly PomegranatePeels _pieces = new();
        private bool _anchorHidden, _hidden, _wasOff, _wasHeap, _wasView;
        private int _lastN = -1, _lastP = -1;

        private void Start()
        {
            _tray = GetComponent<Cookware>();
            _box = transform.Find("Receive")?.GetComponent<BoxCollider>();
            _anchor = transform.Find("LiquidAnchor") ?? transform.Find("HeapAnchor");
            _heap = GetComponentInChildren<FoodHeapRenderer>(true);
            _heapView = GetComponentInChildren<CookwareHeapVisual>(true);
            _native = GetComponentInChildren<CookwareLiquidVisual>(true)?.transform
                .Find("LiquidSurface (auto)")?.GetComponent<MeshRenderer>();
            Debug.Log($"[Гранат 242.14] {name} вход={_box != null}, дно={_anchor != null}, куча={_heap != null}", this);
        }

        private void HideHeap(bool hide)
        {
            if (_hidden == hide) return;
            _hidden = hide;
            if (hide)
            {
                _wasView = _heapView != null && _heapView.enabled;
                _wasHeap = _heap != null && _heap.enabled;
                if (_wasView) _heapView.enabled = false;
                if (_wasHeap) { _heap.Clear(); _heap.enabled = false; }
                if (_heap != null && _heap.transform.parent == transform && _heap.name == "HeapAnchor" && _heap.gameObject.activeSelf)
                { _anchorHidden = true; _heap.gameObject.SetActive(false); }
            }
            else
            {
                if (_anchorHidden && _heap != null) _heap.gameObject.SetActive(true);
                _anchorHidden = false;
                if (_wasHeap && _heap != null) _heap.enabled = true;
                if (_wasView && _heapView != null) _heapView.enabled = true;
            }
        }

        private void ResetView()
        {
            HideHeap(false);
            _pieces.Hide();
            if (_pool != null) _pool.enabled = false;
            if (_lastN > 0 && _native != null) _native.forceRenderingOff = _wasOff;
            _lastN = _lastP = -1;
        }

        private void OnDisable() { EndFilo(); ResetView(); }
        private void OnDestroy()
        {
            ClearFilo();
            if (_butterPaint != null) Destroy(_butterPaint);
            if (_pasteRoot != null) Destroy(_pasteRoot.gameObject);
            if (_bun246 != null) Destroy(_bun246);
            if (_mesh != null) Destroy(_mesh);
            if (_fallback != null) Destroy(_fallback);
            if (_pool != null) Destroy(_pool.gameObject);
        }

        private void LateUpdate()
        {
            if (DrawNuts()) return;
            if (_nutView) { EndFilo(); _nutView = false; }
            if (DrawFilo()) return;
            EndFilo();
            if (_tray == null || _tray.ViewCount == 0 || SherbetAssets.Get is not SherbetAssets art)
            {
                if (_lastN >= 0) ResetView();
                return;
            }
            int juice = 0, drink = 0, pulp = 0, otherLiquid = 0;
            bool solids = false;
            var db = FoodDatabase.Instance;
            for (int i = 0; i < _tray.ViewCount; i++)
            {
                var v = _tray.GetView(i);
                if (v.Count <= 0) continue;
                var def = db != null ? db.Get(v.Product) : null;
                if (v.State == FoodState.Frozen || FoodStateInfo.IsSpoiled(v.State)) { solids = true; continue; }
                if (v.Product == art.Pomace?.Id || def?.Title == SherbetAssets.PomaceTitle) pulp += v.Count;
                else if (v.Product == art.Juice?.Id || def?.Title == SherbetAssets.JuiceTitle) juice += v.Count;
                else if (v.Product == art.Drink?.Id || def?.Title == SherbetAssets.DrinkTitle) drink += v.Count;
                else if (v.Product == art.Honey?.Id || v.State == FoodState.Poured ||
                         (def != null && FoodHeapLook.IsLiquid(def, v.State))) otherLiquid += v.Count;
                else solids = true;
            }
            if (juice + drink + pulp == 0) { if (_lastN >= 0) ResetView(); return; }
            int n = juice + drink > 0 ? juice + drink + otherLiquid : 0;
            Transform basis = _box != null ? _box.transform : _anchor != null ? _anchor : transform;
            Vector3 floor = basis.position;
            Vector2 half = new Vector2(.97f, 1.31f);
            float depth = .70f;
            if (_box != null)
            {
                Vector3 size = Vector3.Scale(_box.size, basis.lossyScale);
                half = new Vector2(Mathf.Abs(size.x), Mathf.Abs(size.z)) * .5f;
                depth = Mathf.Abs(size.y);
                floor = basis.TransformPoint(_box.center) - basis.up * (.5f * depth);
            }
            else if (_anchor == null) { ResetView(); return; }
            float fill = Mathf.Clamp01((float)n / Mathf.Max(1, _tray.Capacity));
            float height = depth * (n > 0 ? .09f + .88f * fill : .01f);
            Vector3 center = floor + basis.up * height;
            if (n > 0)
            {
                if (_pool == null) CreatePool();
                Material surface = drink > 0 ? art.DrinkSurface : art.JuiceSurface;
                if (surface == null || !surface.shader.isSupported)
                {
                    if (_fallback == null)
                    {
                        Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
                        if (shader == null) { ResetView(); return; }
                        _fallback = new Material(shader) { color = new Color(.47f,.018f,.06f) };
                    }
                    surface = _fallback;
                }
                _pool.sharedMaterial = surface;
                var t = _pool.transform;
                t.SetPositionAndRotation(center, basis.rotation);
                t.localScale = Vector3.one;
                Vector3 s = t.lossyScale;
                float inset = Mathf.Lerp(.91f, .99f, fill);
                t.localScale = new Vector3(half.x * inset / Mathf.Max(.00001f,Mathf.Abs(s.x)),
                    1f / Mathf.Max(.00001f,Mathf.Abs(s.y)), half.y * inset / Mathf.Max(.00001f,Mathf.Abs(s.z)));
                _pool.enabled = true;
                if (_native != null)
                {
                    if (_lastN <= 0) _wasOff = _native.forceRenderingOff;
                    _native.forceRenderingOff = true;
                }
            }
            else
            {
                if (_pool != null) _pool.enabled = false;
                if (_lastN > 0 && _native != null) _native.forceRenderingOff = _wasOff;
            }
            HideHeap(!solids);
            _pieces.Draw(transform, art, pulp, center, basis.rotation, half, n > 0);
            if (n != _lastN || pulp != _lastP)
                Debug.Log($"[Гранат 242.14] {name} жидкость={n}, корки={pulp}, высота={height:F3} м, куча скрыта={_hidden}", this);
            _lastN = n; _lastP = pulp;
        }

        private readonly System.Collections.Generic.List<Transform> _food245 = new();
        private readonly System.Collections.Generic.List<Renderer> _muted245 = new();
        private Material _white245, _gold245, _flour245, _dough245;
        private bool _using245;
        private Transform _liquid245;
        private int _drawn245;

        private static Material Paint245(Shader shader, Color color, float gloss)
        {
            var m = new Material(shader){hideFlags=HideFlags.DontSave};
            m.color = color;
            if(m.HasProperty("_Smoothness"))m.SetFloat("_Smoothness",gloss);
            return m;
        }
        private void EndFilo()
        {
            if(_pasteRoot!=null)_pasteRoot.gameObject.SetActive(false);
            if(!_using245)return;
            _using245=false;
            HideHeap(false);
            if(_pool!=null)_pool.enabled=false;
            foreach(var t in _food245) if(t!=null)t.gameObject.SetActive(false);
            foreach(var r in _muted245)if(r!=null)r.forceRenderingOff=false;
            _muted245.Clear();
        }
        private void ClearFilo()
        {
            EndFilo();
            foreach(var t in _food245)if(t!=null)Destroy(t.gameObject);
            if(_white245!=null)Destroy(_white245);
            if(_gold245!=null)Destroy(_gold245);
            if(_flour245!=null)Destroy(_flour245);
            if(_dough245!=null)Destroy(_dough245);
        }
        private void Mute245(Renderer r)
        {
            if(r==null || r.forceRenderingOff)return;
            r.forceRenderingOff=true;
            _muted245.Add(r);
        }
        private void Place245(Transform t,Vector3 at,Vector3 dim,Quaternion rot)
        {
            t.SetPositionAndRotation(at,rot);
            t.localScale=Vector3.one;
            Vector3 s=t.lossyScale;
            t.localScale=new Vector3(dim.x/Mathf.Max(.00001f,Mathf.Abs(s.x)),dim.y/Mathf.Max(.00001f,Mathf.Abs(s.y)),dim.z/Mathf.Max(.00001f,Mathf.Abs(s.z)));
        }
        private Mesh _bun246,_round246;
        private void Lump245(Vector3 pos,Vector3 size,Quaternion rot,Material mat,Mesh shape=null)
        {
            if(_food245.Count<=_drawn245)
            {
                var go=GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name="Фило · содержимое";
                go.GetComponent<Collider>().enabled=false;
                Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(transform,false);
                go.layer=gameObject.layer;
                _food245.Add(go.transform);
            }
            var t=_food245[_drawn245++];
            var mf=t.GetComponent<MeshFilter>();
            if(_round246==null)_round246=mf.sharedMesh;
            mf.sharedMesh=shape!=null?shape:_round246;
            if(!t.gameObject.activeSelf)t.gameObject.SetActive(true);
            t.GetComponent<MeshRenderer>().sharedMaterial=mat;
            Place245(t,pos,size,rot);
        }
        private Transform _pasteRoot;
        private int _pasteSeen;
        private bool _nutView;
        private int _nutsSeen, _pistSeen, _butterSeen;
        private Material _butterPaint;

        // Use the same meshes as the delivered nuts. The transforms follow the tray,
        // so only a change of contents needs a new layout.
        private bool DrawNuts()
        {
            if (_tray == null || _box == null || _tray.ViewCount == 0) return false;
            var nuts = new FiloLayers.Nuts();
            if (!nuts.Read(_tray)) return false;
            var art = FiloProducts.Get;
            if (art == null || art.Walnut == null || art.Pistachio == null ||
                art.Walnut.KernelMesh == null || art.Pistachio.KernelMesh == null ||
                art.Walnut.KernelPaint == null || art.Pistachio.KernelPaint == null) return false;
            if (_nutView && nuts.m > _pasteSeen && _nutsSeen >= 3 && _pistSeen >= 3)
                CCPowderFx.Hit(_tray.MouthPoint, _box.transform.up, art.Pistachio.KernelPaint.color, .18f, .65f, .75f);
            if (!_nutView)
            {
                EndFilo();
                if (_lastN >= 0) ResetView();
            }
            if (_liquid245==null) _liquid245=transform.Find("LiquidAnchor");
            if (_liquid245!=null)
                for(int i=0;i<_liquid245.childCount;i++)
                    Mute245(_liquid245.GetChild(i).GetComponent<Renderer>());
            if (_nutView && _using245 && _pasteSeen==nuts.m && _nutsSeen == nuts.w && _pistSeen == nuts.p && _butterSeen == nuts.b) return true;
            _using245 = _nutView = true;
            _pasteSeen = nuts.m; _nutsSeen = nuts.w; _pistSeen = nuts.p; _butterSeen = nuts.b;
            HideHeap(true);
            Mute245(_native);
            var basis = _box.transform;
            var size = Vector3.Scale(_box.size,basis.lossyScale);
            float width = Mathf.Abs(size.x), depth = Mathf.Abs(size.z);
            var floor = basis.TransformPoint(_box.center) - basis.up * (.5f * Mathf.Abs(size.y));
            if (nuts.m>0)
            {
                if(_pasteRoot==null)
                {
                    _pasteRoot=new GameObject("Ореховая паста").transform;
                    _pasteRoot.SetParent(transform,false);
                }
                _pasteRoot.gameObject.SetActive(true);
                Place245(_pasteRoot,floor+basis.up*.006f,
                    new Vector3(width,Mathf.Abs(size.y),depth),basis.rotation);
                FiloPasteView.Spread(_pasteRoot,nuts.m);
            }
            else if(_pasteRoot!=null)_pasteRoot.gameObject.SetActive(false);
            int w = Mathf.Min(12,nuts.w), p = Mathf.Min(12,nuts.p), n = w+p+Mathf.Min(4,nuts.b);
            float d = Mathf.Min(width/7f,depth/5f)*.86f;
            _drawn245 = 0;
            for (int i=0; i<n; i++)
            {
                int slot = nuts.m>0 ? (i*5)%28 : (i*11)%28;
                var nut = i<w ? art.Walnut : i<w+p ? art.Pistachio : null;
                var at = floor + basis.rotation * new Vector3((slot%7-3)*d*1.08f,0,(slot/7-1.5f)*d*1.12f);
                var rotation = basis.rotation * Quaternion.Euler(0,i*137.5f,0);
                if (nut != null)
                {
                    var bounds = nut.KernelMesh.bounds;
                    float k = d * (i<w ? 1f : .81f) / Mathf.Max(.001f,bounds.size.x,bounds.size.y,bounds.size.z);
                    Lump245(at-basis.up*(bounds.min.y*k),Vector3.one*k,rotation,nut.KernelPaint,nut.KernelMesh);
                }
                else
                {
                    if (_butterPaint == null)
                        _butterPaint = Paint245(art.Walnut.KernelPaint.shader,new Color(1f,.88f,.49f),.35f);
                    Lump245(at+basis.up*(.26f*d),new Vector3(d,.52f*d,.77f*d),rotation,_butterPaint);
                }
            }
            for (int i=_drawn245; i<_food245.Count; i++) _food245[i].gameObject.SetActive(false);
            return true;
        }

        private bool DrawFilo()
        {
            if(_tray==null || _tray.ViewCount==0 || _box==null || FoodDatabase.Instance==null)return false;
            int w=0,y=0,f=0,water=0,dough=0;
            for(int i=0;i<_tray.ViewCount;i++)
            {
                var v=_tray.GetView(i);
                if(v.Count<=0)continue;
                if(v.State==FoodState.Frozen || FoodStateInfo.IsSpoiled(v.State))return false;
                switch(FoodDatabase.Instance.Get(v.Product)?.Title)
                {
                    case "Яйцо": w+=v.Count;y+=v.Count;break;
                    case "Яичный белок":w+=v.Count;break;
                    case "Яичный желток":y+=v.Count;break;
                    case "Мука пшеничная":f+=v.Count;break;
                    case "Соль":break;
                    case "Вода":water+=v.Count;break;
                    case "Тесто фило":dough+=v.Count;break;
                    default:return false;
                }
            }
            if(w+y+f+dough==0)return false;
            if(_white245==null)
            {
                var shader=Shader.Find("Universal Render Pipeline/Lit");
                if(shader==null)return false;
                _white245=Paint245(shader,new Color(.92f,.86f,.62f),.86f);
                _gold245=Paint245(shader,new Color(1f,.54f,.045f),.78f);
                _flour245=Paint245(shader,new Color(1,.96f,.86f),.08f);
                _dough245=Paint245(shader,new Color(.97f,.86f,.67f),.23f);
                _liquid245=_tray.GetComponentInChildren<CookwareLiquidVisual>(true)?.transform;
            }
            if(!_using245)
            {
                if(_lastN>=0)ResetView();
                _using245=true;
                HideHeap(true);
            }
            Mute245(_native);
            if(_liquid245!=null)
                for(int i=0;i<_liquid245.childCount;i++)
                {
                    var child=_liquid245.GetChild(i);
                    if(child.name=="Yolk (auto)" || child.name=="LiquidSurface (auto)" || child.name.Contains("Topping"))
                        Mute245(child.GetComponent<Renderer>());
                }
            var basis=_box.transform;
            var rot=basis.rotation;
            Vector3 size=Vector3.Scale(_box.size,basis.lossyScale);
            float hx=Mathf.Abs(size.x)*.5f,hz=Mathf.Abs(size.z)*.5f,h=Mathf.Abs(size.y);
            var floor=basis.TransformPoint(_box.center)-basis.up*(h*.5f);
            float fill=Mathf.Clamp01((float)_tray.TotalCount/Mathf.Max(1,_tray.Capacity));
            var j=CookwareJournal.Peek(_tray);
            float mix=j!=null && j.Recipe?.Result?.Title=="Тесто фило"?Mathf.Clamp01(j.StepProgress/10f):0f;
            float radius=.70f+.23f*Mathf.Clamp01(fill*3);
            bool wet=water+w>0 && dough==0;
            var center=floor+basis.up*h*(wet? .085f+.78f*fill:.025f);
            _drawn245=0;
            if(wet)
            {
                if(_pool==null)CreatePool();
                _white245.color=Color.Lerp(w>0?new Color(.91f,.83f,.57f):new Color(.60f,.76f,.79f),_dough245.color,mix);
                _pool.sharedMaterial=_white245;
                Place245(_pool.transform,center,new Vector3(hx*radius,1,hz*radius),rot);
                _pool.enabled=true;
            }
            else if(_pool!=null)_pool.enabled=false;
            float span=Mathf.Min(hx,hz);
            int count=Mathf.Min(24,y);
            for(int i=0;i<count && mix<.94f;i++)
            {
                float angle=i*2.39996f+.38f+mix*5;
                float r=.46f*Mathf.Sqrt((i+.6f)/count);
                float diam=span*Mathf.Min(.31f,1.05f/Mathf.Sqrt(count))*(1f-.9f*mix);
                var pos=center+rot*new Vector3(Mathf.Cos(angle)*hx*r,diam*(wet? .07f:.27f),hz*(Mathf.Sin(angle)*r+(f>0? .19f:0)));
                Lump245(pos,new Vector3(diam,diam*.59f,diam*.96f),rot,_gold245);
            }
            if(dough>0)
            {
                if(_bun246==null)_bun246=FiloHand.Shape();
                float k=Mathf.Min(2.85f*span,2.7f*Mathf.Pow(dough/24f,1f/3f));
                float high=Mathf.Min(k*.78f,3.2f*h);
                Lump245(floor+basis.up*(.096f*high+.008f),new Vector3(k,high,k),rot,_dough245,_bun246);
            }
            else if(f>0)
            {
                float k=Mathf.Clamp(Mathf.Sqrt((f+dough)/16f),.28f,1.26f);
                bool formed=dough>0;
                var m=formed?_dough245:_flour245;
                _flour245.color=Color.Lerp(new Color(1,.96f,.86f),_dough245.color,mix);
                float thickness=h*(formed? .53f:.37f-.19f*mix)*k;
                var mid=center+rot*new Vector3(0,thickness*(wet? .09f:.48f),y>0?-.32f*hz*(1-mix):0);
                Lump245(mid,new Vector3(hx*k*1.03f,thickness,hz*k*.68f),rot,m);
                for(int i=0;i<5;i++)
                {
                    float a=i*1.256637f;
                    var at=mid+rot*new Vector3(.35f*hx*k*Mathf.Cos(a),-.09f*thickness,.21f*hz*k*Mathf.Sin(a));
                    Lump245(at,new Vector3(hx*k*.52f,thickness*.68f,hz*k*.39f),rot,m);
                }
            }
            for(int i=_drawn245;i<_food245.Count;i++)_food245[i].gameObject.SetActive(false);
            return true;
        }

        private void CreatePool()
        {
            const int count = 80;
            var vertices = new Vector3[count+1];
            var uv = new Vector2[count+1];
            var indices = new int[count*3];
            for (int i=0; i<count; i++)
            {
                float a = i * (2f*Mathf.PI/count);
                float x = Mathf.Cos(a), z = Mathf.Sin(a);
                float r = Mathf.Pow(Mathf.Pow(Mathf.Abs(x), 6f) + Mathf.Pow(Mathf.Abs(z), 6f), -1f/6f);
                vertices[i+1] = new Vector3(x*r,0,z*r);
                uv[i+1] = Vector2.right;
                indices[3*i+1] = (i+1)%count+1;
                indices[3*i+2] = i+1;
            }
            _mesh = new Mesh { name="Sherbet tray", vertices=vertices, uv=uv, triangles=indices };
            _mesh.RecalculateNormals();
            _mesh.RecalculateBounds();
            var go = new GameObject("Сок граната 242.14") { layer=gameObject.layer };
            go.transform.SetParent(transform,false);
            go.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _pool = go.AddComponent<MeshRenderer>();
            _pool.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }
}
