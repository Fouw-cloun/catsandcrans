using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    public sealed partial class FoodHeapRenderer
    {
        // v88: один меш на кучку, четыре общих материала. Маски добавок лежат в цвете вершин.
        private PotatoSurface _potato;
        private readonly List<Vector2> _potatoUV = new List<Vector2>();
        private readonly Vector4[] _pats = new Vector4[4];       // x,z в долях короткой полуоси, радиус, поворот
        private readonly int[] _units = new int[4];
        private readonly float[] _birth = new float[4];
        private readonly Vector2[] _drop = new Vector2[4];
        private readonly bool[] _hasDrop = new bool[4];
        private readonly Vector3[] _cubeFeet = new Vector3[12];
        private int _cursor, _potatoSeed;
        private float _rx, _rz, _h, _short, _work, _rough, _knots, _edge, _displayWork, _animateUntil;
        private bool _rect, _settlePending, _sourceChecked;
        private Cookware _stirSource;
        private BarrelTroughInterior _potatoBarrel;
        private bool _barrelChecked, _bladePortion, _barrelFrameApplied;

        private float PotatoRadius2(float u, float v) => _bladePortion ? u*u + v*v : RectR2(u,v);

        internal void AlignPotatoServing(Transform meshFrame, Vector3 axis)
        {
            meshFrame.localRotation = Quaternion.FromToRotation(Vector3.up, axis);
            meshFrame.localScale = Vector3.one;
            // Imported tools can scale blade thickness and length very differently.
            Vector3 scale = meshFrame.lossyScale;
            meshFrame.localScale = new Vector3(Safe(scale.x), Safe(scale.y), Safe(scale.z));
        }

        private bool ApplyBarrelFrame()
        {
            Transform surface = _mf.transform;
            bool morsFrame = _sub != null && !_spoiled && MorsArt.IsHeap(MorsArt.Identify(_sub.Title));
            if (_potatoBarrel == null || !CutletPrepArt.Owns(_sub) && (_potato.Stage == PotatoStage.None && !morsFrame))
            {
                if (_barrelFrameApplied) surface.localPosition = Vector3.zero;
                _barrelFrameApplied = false;
                return false;
            }
            surface.SetPositionAndRotation(_potatoBarrel.Bottom, _potatoBarrel.Rotation);
            surface.localScale = Vector3.one;
            Vector3 scale = surface.lossyScale;
            surface.localScale = new Vector3(Safe(scale.x), Safe(scale.y), Safe(scale.z));
            _barrelFrameApplied = true;
            return true;
        }

        private float _stirTime, _stirStrength;
        private static Mesh _butterCube;
        private static readonly int PatArray = Shader.PropertyToID("_Pats");
        private static readonly int MeltVector = Shader.PropertyToID("_Melt");
        private static readonly int WorkValue = Shader.PropertyToID("_Work");
        private MaterialPropertyBlock _potatoProps;
        private static readonly Material[] PotatoMaterials = new Material[5];
        private static readonly string[] PotatoTiles = { "", "Crushed", "Mixing", "Lumpy", "Smooth" };
        private const string PotatoPath = "PotatoSurface/";

        private static Material PotatoMaterial(PotatoStage stage)
        {
            int index = (int)stage;
            if (PotatoMaterials[index] != null) return PotatoMaterials[index];
            Shader shader = Resources.Load<Shader>(PotatoPath + "PotatoSurface");
            if (shader == null || !shader.isSupported) return null;
            Texture2D tile = Resources.Load<Texture2D>(PotatoPath + PotatoTiles[index]);
            if (tile == null) return null;
            var mat = new Material(shader) { name = "Картофель • " + PotatoTiles[index], hideFlags = HideFlags.HideAndDontSave };
            mat.SetTexture("_FoodTex", tile);
            string next = stage == PotatoStage.Mixing ? "Lumpy" : stage == PotatoStage.Lumpy ? "Smooth" : PotatoTiles[index];
            mat.SetTexture("_NextTex", Resources.Load<Texture2D>(PotatoPath + next));
            PotatoMaterials[index] = mat;
            return mat;
        }

        internal bool HasPotatoSurface => _potato.Stage != PotatoStage.None;

        internal bool UsePotato(PotatoSurface view)
        {
            if (!Application.isPlaying) return false;
            if (view.Stage != PotatoStage.None && PotatoMaterial(view.Stage) == null) view = default;
            if (_potato.Same(view)) return view.Stage != PotatoStage.None;
            TrackButter(view.ButterCount);
            if (view.Stage != _potato.Stage) _displayWork = 0f;
            _potato = view;
            _settlePending = view.Stage == PotatoStage.Mixing;
            _animateUntil = Mathf.Max(_animateUntil, Time.time + 0.65f);
            _shownPortions = -1f;
            _refFull = false;
            _builtFor = -1f;
            if (view.Stage == PotatoStage.None)
            {
                if (_mr != null)
                {
                    _mr.sharedMaterial = _material != null ? _material : AutoMaterial;
                    _mr.SetPropertyBlock(null);
                }
                return false;
            }
            SetLook(HeapPreset.Puree, true);
            SetSubstance(null);
            SetSpoiled(false);
            return true;
        }

        // v89: запоминаем добавления, а не долю масла — долив сливок не запускает плавление заново.
        private void TrackButter(int count)
        {
            if (count == 0)
            {
                System.Array.Clear(_units, 0, _units.Length);
                _cursor = 0;
                return;
            }
            int delta = count - _potato.ButterCount;
            if (delta < 0)
            {
                for (int i = 0; i < 4 && delta < 0; i++)
                {
                    int slot = (_cursor + 3 - i) % 4;
                    int take = Mathf.Min(_units[slot], -delta);
                    _units[slot] -= take;
                    delta += take;
                }
                return;
            }
            if (delta == 0) return;
            int last = (_cursor + 3) % 4;
            bool samePour = _units[last] > 0 && Time.time - _birth[last] < 0.55f;
            int index = samePour ? last : _cursor;
            if (!samePour)
            {
                // Пятая подача оставляет старое растаявшее масло в соседнем пятне.
                if (_units[index] > 0) _units[(index + 1) % 4] += _units[index];
                _units[index] = 0;
                _birth[index] = Time.time;
                _cursor = (index + 1) % 4;
                _hasDrop[index] = false;
                if (_mf != null && Time.time < _pourUntil && _rx > 0f && _rz > 0f)
                {
                    Vector3 local = _mf.transform.InverseTransformPoint(_pourWorld);
                    _drop[index] = Vector2.ClampMagnitude(new Vector2(local.x / _rx, local.z / _rz), 0.68f);
                    _hasDrop[index] = true;
                }
            }
            _units[index] += delta;
            _animateUntil = Mathf.Max(_animateUntil, Time.time + 6f);
        }

        private static float ChipHash(int x, int z, int seed)
        {
            unchecked
            {
                uint k = (uint)x*0x8da6b343u ^ (uint)z*0xd8163841u ^ (uint)seed*0xcb1ab31fu;
                k ^= k >> 16;
                k *= 0x7feb352du;
                k ^= k >> 15;
                return (k & 65535u)/65535f;
            }
        }

        // Два ближайших излома: широкая грань, мягкий край и глубокая короткая щель между ними.
        private void Flakes(float x, float z, out float chip, out float face)
        {
            float px = x*3.4f + 0.31f*z, pz = z*3.9f - 0.24f*x;
            int ix = Mathf.FloorToInt(px), iz = Mathf.FloorToInt(pz);
            float best = 9f, second = 9f, tilt = 0, size = 0;
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    int cx = ix+i, cz = iz+j;
                    float sx = ChipHash(cx,cz,_potatoSeed);
                    float sz = ChipHash(cx,cz,_potatoSeed+37);
                    float dx = px-(cx+0.18f+0.64f*sx), dz = pz-(cz+0.18f+0.64f*sz);
                    float dist = dx*dx + dz*dz;
                    if (dist < best)
                    {
                        second = best; best = dist;
                        tilt = 0.35f*dx - 0.16f*dz;
                        size = 0.47f+0.62f*sx;
                    }
                    else if (dist < second) second = dist;
                }
            face = Mathf.SmoothStep(0,1,Mathf.Clamp01((second-best)*3.6f));
            chip = face * (size+tilt) - 0.20f;
        }

        private Vector3 TopPoint(float u, float v, out Color tint)
        {
            float radial = Mathf.Sqrt(Mathf.Max(0f, PotatoRadius2(u,v)));
            float inside = Mathf.Clamp01(1f-radial*radial);
            float x = u*_rx/_short, z = v*_rz/_short;
            Flakes(x,z,out float chip,out float face);
            float arc = Mathf.Sqrt((x+0.47f)*(x+0.47f) + (z-0.14f)*(z-0.14f)*1.25f);
            float fold = 0.5f+0.5f*Mathf.Cos(arc*13.4f+1.6f*z+0.48f*Mathf.Sin(3*x));
            fold = fold*fold*(0.78f+0.22f*Mathf.Cos(z*2.8f));
            float low = Mathf.Sin(4.2f*x+1.6f*z)*Mathf.Cos(z*5.3f-x) + 0.47f*Mathf.Cos(z*8+x*4.8f);
            float knob = Mathf.SmoothStep(0f,1f,Mathf.Clamp01((low-0.12f)*1.05f));
            float profile = _edge+(1f-_edge)*Mathf.Pow(inside,0.86f)*(1f+0.10f*u-0.06f*v);
            if (_bladePortion)
            {
                // The back of the portion carries the curled lip left by the scoop.
                float lip = v - (0.22f + 0.40f*u*u - 0.26f*u);
                float ridge = Mathf.Exp(-lip*lip*24f);
                profile = Mathf.Pow(inside, 0.65f)*(0.79f + 0.22f*v + 0.29f*ridge);
            }
            float relief = Mathf.Min(_short*0.39f,_h*0.84f);
            float detail = _rough*(chip*0.92f+low*0.31f) +
                (1f-_rough)*(_knots*knob*1.08f+(fold-0.36f)*(0.86f-0.35f*_knots));
            float y = Mathf.Max(0.002f*_h,_h*profile+relief*Mathf.Sqrt(inside)*detail);
            float flare = _shape == Shape.Fill ? Mathf.Lerp(1f,_flareTop,Mathf.Clamp01(y/Mathf.Max(0.001f,_maxHeight))) : 1f;
            tint = new Color(0f, Mathf.Lerp(1f,face,_rough), 0f, 0.80f+0.20f*inside);
            if (_potatoBarrel != null)
            {
                y = Mathf.Min(y, _potatoBarrel.Depth);
                return new Vector3(u*_rx, y, v*_potatoBarrel.WidthAt(y));
            }
            if (_bladePortion) return new Vector3(u*_rx*(0.94f+0.09f*v),y,v*_rz);
            return new Vector3(u*_rx*flare,y,v*_rz*flare);
        }

        private void BuildPotato(float rx, float rz, float h, int seed)
        {
            _mr.sharedMaterial = PotatoMaterial(_potato.Stage);
            _mr.enabled = true;
            _strandField?.Clear();
            if (_wormMr != null) _wormMr.enabled = false;
            _bladePortion = OnTool && (_shape == Shape.Fill || GetComponentInParent<CatCooks.Food.Tools.ScoopItem>() != null);
            if (!_barrelChecked)
            {
                _barrelChecked = true;
                if (_shape == Shape.Fill && !OnTool)
                    _potatoBarrel = BarrelTroughInterior.Find(GetComponentInParent<Cookware>());
            }
            if (_bladePortion)
            {
                float size = Mathf.Lerp(0.60f, 0.95f, 1f - Mathf.Exp(-0.42f*_shownPortions));
                rx = Mathf.Max(0.003f,_footprint.x*size*0.87f);
                rz = Mathf.Max(0.003f,_footprint.y*size);
                h = Mathf.Min(Mathf.Min(rx,rz)*0.80f, Mathf.Max(0.012f,_maxHeight));
            }
            else if (_potatoBarrel != null)
            {
                int capacity = Mathf.Max(1, _fillCapacity > 0 ? _fillCapacity : GetComponentInParent<Cookware>().Capacity);
                h = _potatoBarrel.Level(_shownPortions/capacity);
                rx = _potatoBarrel.HalfLength;
                rz = _potatoBarrel.WidthAt(h);
                ApplyBarrelFrame();
            }
            _rx = rx; _rz = rz; _h = h; _short = Mathf.Max(0.0001f,Mathf.Min(rx,rz));
            _rect = !_bladePortion && _shape == Shape.Fill && _fillRect;
            _edge = _shape == Shape.Fill ? Mathf.Clamp(_fillBase,0.04f,0.94f) : 0.024f;
            if (_potatoBarrel != null) _edge = 0.91f;
            if (_bladePortion) _edge = 0.025f;
            _potatoSeed = seed;
            _work = Mathf.SmoothStep(0f,1f,_potato.Work);
            _rough = _potato.Stage == PotatoStage.Crushed ? 1f : _potato.Stage == PotatoStage.Mixing ? 1f-_work : 0f;
            _knots = _potato.Stage == PotatoStage.Smooth ? 0f : _potato.Stage == PotatoStage.Lumpy ? 1f-_work : 1f;
            int nx = Mathf.Clamp(Mathf.CeilToInt(34*rx/_short),34,132);
            int nz = Mathf.Clamp(Mathf.CeilToInt(34*rz/_short),34,132);
            _potatoUV.Clear();

            // Шаг сетки учитывает пропорции корыта: комки и кубики сохраняют размер по обеим осям.
            for (int j=0; j<=nz; j++)
                for (int i=0; i<=nx; i++)
                {
                    float a = 2f*i/nx-1f, b = 2f*j/nz-1f;
                    float sq = Mathf.Max(Mathf.Abs(a),Mathf.Abs(b));
                    float k = sq > 0f ? sq / Mathf.Sqrt(Mathf.Max(0.000001f,PotatoRadius2(a,b))) : 1f;
                    float angle = Mathf.Atan2(b,a);
                    float rim = _rect ? 0.976f : 0.95f+0.022f*Mathf.Cos(angle*3f)+0.015f*Mathf.Sin(angle*5f);
                    float u = a*k*rim, v = b*k*rim;
                    _v.Add(TopPoint(u,v,out Color tint)); _c.Add(tint);
                    _potatoUV.Add(new Vector2(u*rx/_short,v*rz/_short));
                    if (i == nx || j == nz) continue;
                    int p = j*(nx+1)+i, q=p+nx+1;
                    Triangle(p,q,p+1); Triangle(p+1,q,q+1);
                }
            int stride = nx+1, topCount = _v.Count;
            int boundary = 2*(nx+nz);
            int Lip(int i)
            {
                if (i < nx) return i;
                i -= nx;
                if (i < nz) return nx+i*stride;
                i -= nz;
                if (i < nx) return nz*stride+nx-i;
                return (nz-(i-nx))*stride;
            }
            for (int i=0;i<boundary;i++)
            {
                int a=Lip(i), b=Lip((i+1)%boundary);
                Vector3 foot=_v[a];
                if (_potatoBarrel != null)
                    foot.z *= _potatoBarrel.WidthAt(0f) / _potatoBarrel.WidthAt(foot.y);
                foot.y=0;
                _v.Add(foot); _c.Add(new Color(0,1,0,0.68f)); _potatoUV.Add(_potatoUV[a]);
                int lo=topCount+i, next=topCount+(i+1)%boundary;
                Triangle(a,b,lo); Triangle(b,next,lo);
            }
            int bottom = _v.Count;
            _v.Add(Vector3.zero); _c.Add(new Color(0,1,0,0.68f)); _potatoUV.Add(Vector2.zero);
            for (int i=0;i<boundary;i++) Triangle(bottom,topCount+i,topCount+(i+1)%boundary);
            _mesh.Clear(); _mesh.SetVertices(_v); _mesh.SetColors(_c); _mesh.SetUVs(0,_potatoUV);
            _mesh.SetTriangles(_t,0); _mesh.RecalculateNormals(); _mesh.RecalculateBounds();
            Height = _mesh.bounds.max.y;
            Radius = Mathf.Max(_mesh.bounds.extents.x,_mesh.bounds.extents.z);
            PreparePats();
            if (_potatoProps == null) _potatoProps = new MaterialPropertyBlock();
            if (!_sourceChecked)
            {
                _stirSource = GetComponentInParent<Cookware>();
                _sourceChecked = true;
            }
            _potatoProps.SetVectorArray(PatArray,_pats);
            _potatoProps.SetVector("_Dish",new Vector4(rx/_short,rz/_short,_potato.Cream,_potato.Salt));
            _potatoProps.SetFloat("_Finished",_potato.Stage == PotatoStage.Smooth || _potato.Stage == PotatoStage.Lumpy ? 1f : 0f);
            _potatoProps.SetFloat("_Blend",_work);
            _potatoProps.SetFloat("_Moist",_potato.Stage==PotatoStage.Smooth ? 0.75f : 0.12f+0.42f*(1f-_rough));
            UpdateMelt(false);
        }

        private void Triangle(int a, int b, int c) { _t.Add(a); _t.Add(b); _t.Add(c); }

        private void PreparePats()
        {
            for (int g=0;g<4;g++)
            {
                _pats[g]=Vector4.zero;
                if (_units[g]==0 || _potato.ButterCount==0) continue;
                float angle = g*2.39996f + ChipHash(1,0,_potatoSeed)*6.283f;
                Vector2 uv = _hasDrop[g] ? _drop[g] : new Vector2(Mathf.Cos(angle)*0.43f,Mathf.Sin(angle)*0.40f);
                float share = _potato.Butter*_units[g]/_potato.ButterCount;
                float size = Mathf.Min(0.36f,0.083f+0.65f*Mathf.Sqrt(share));
                _pats[g]=new Vector4(uv.x*_rx/_short,uv.y*_rz/_short,size,angle);
                for (int n=0;n<3;n++)
                {
                    float a=angle+2.25f*n;
                    float off=n==2 ? 0.14f : 0.49f;
                    _cubeFeet[3*g+n]=TopPoint(uv.x+Mathf.Cos(a)*size*off*_short/_rx,
                        uv.y+Mathf.Sin(a)*size*off*_short/_rz,out _);
                }
            }
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || _potato.Stage!=PotatoStage.Mixing || _mr==null || !_mr.enabled ||
                _mesh==null || _mesh.vertexCount==0) return;
            float agitation = _stirSource != null ? _stirSource.Agitation01 : 0f;
            if (!_settlePending && agitation<=0f && _stirStrength<=0f) return;
            _stirStrength = Mathf.MoveTowards(_stirStrength,agitation,Time.deltaTime*3f);
            _stirTime = Mathf.Repeat(_stirTime+Time.deltaTime*_stirStrength*4.6f,Mathf.PI*2f);
            if (Time.time>=_animateUntil)
            {
                _displayWork=_work;
                _settlePending=false;
            }
            UpdateMelt(true);
        }

        private void UpdateMelt(bool draw)
        {
            if (_potatoProps==null) return;
            _displayWork = Mathf.MoveTowards(_displayWork,_work,Time.deltaTime*2.4f);
            Vector4 melts = Vector4.zero;
            for (int g=0;g<4;g++)
            {
                if (_units[g]==0) continue;
                float age=Time.time-_birth[g];
                float melt=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(0.8f,5.3f,age));
                melts[g]=melt;
                if (draw && melt<0.995f && _displayWork<0.99f) DrawPats(g,age,melt);
            }
            _potatoProps.SetVector(MeltVector,melts);
            float wobble = _potato.Stage==PotatoStage.Mixing ? _stirStrength : 0f;
            _potatoProps.SetVector("_Stir",new Vector4(Mathf.Sin(_stirTime)*wobble,Mathf.Cos(_stirTime)*wobble,0,0));
            _potatoProps.SetFloat(WorkValue,_potato.Stage==PotatoStage.Mixing ? _displayWork : _work);
            _mr.SetPropertyBlock(_potatoProps);
        }

        private void DrawPats(int g, float age, float melt)
        {
            if (_butterCube==null) _butterCube=ButterMesh();
            var rp=new RenderParams(_mr.sharedMaterial) { layer=gameObject.layer, receiveShadows=true,
                shadowCastingMode=_mr.shadowCastingMode };
            Bounds visibleArea=_mr.bounds;
            visibleArea.Expand(Mathf.Max(0.02f,visibleArea.size.magnitude*0.65f));
            rp.worldBounds=visibleArea;
            Matrix4x4 frame=_mf.transform.localToWorldMatrix;
            Vector4 pat=_pats[g];
            float solid=(1f-melt)*(1f-_displayWork);
            int pieces=Mathf.Clamp(_units[g],1,3);
            for (int i=0;i<pieces;i++)
            {
                float size=_short*pat.z*(i==2 ? 0.62f : 0.90f);
                float halfY=Mathf.Min(size*0.41f,_h*0.37f);
                float press=1f-Mathf.SmoothStep(0f,1f,Mathf.Clamp01(age/0.32f));
                Vector3 basePos=_cubeFeet[3*g+i];
                basePos.y+=halfY*(solid*(i==2 ? 1.35f : 0.76f)+1.15f*press);
                Vector3 scale=new Vector3(size*(0.1f+0.9f*solid),2f*halfY*solid,size*(0.09f+0.76f*solid));
                Quaternion rotation=Quaternion.Euler(5f*(1f-melt),pat.w*Mathf.Rad2Deg+i*49f,(-6f+4f*i)*(1f-melt));
                Graphics.RenderMesh(rp,_butterCube,0,frame*Matrix4x4.TRS(basePos,rotation,scale));
            }
        }

        // Скруглённый брусок. Плоские грани и фаски ловят отдельные рисованные блики.
        private static Mesh ButterMesh()
        {
            var points=new List<Vector3>(); var colors=new List<Color32>(); var tris=new List<int>();
            var outline=new Vector2[] { new Vector2(-0.68f,-1), new Vector2(0.68f,-1), new Vector2(1,-0.68f),
                new Vector2(1,0.68f),new Vector2(0.68f,1),new Vector2(-0.68f,1),new Vector2(-1,0.68f),new Vector2(-1,-0.68f) };
            Vector3 Corner(int ring,int i)
            {
                float s=ring==0 || ring==3 ? 0.43f : 0.50f;
                float y=ring==0 ? -0.5f : ring==1 ? -0.37f : ring==2 ? 0.37f : 0.5f;
                return new Vector3(outline[i].x*s,y,outline[i].y*s);
            }
            void Face(Vector3 a,Vector3 b,Vector3 c)
            {
                int start=points.Count;
                points.Add(a);points.Add(b);points.Add(c);
                for(int j=0;j<3;j++) {colors.Add(new Color32(255,255,0,255));tris.Add(start+j);}
            }
            for(int i=0;i<8;i++)
            {
                int j=(i+1)%8;
                for(int ring=0;ring<3;ring++)
                {
                    Vector3 a=Corner(ring,i),b=Corner(ring,j),c=Corner(ring+1,i),e=Corner(ring+1,j);
                    Face(a,c,b);Face(b,c,e);
                }
                Face(Vector3.up*0.5f,Corner(3,j),Corner(3,i));
                Face(Vector3.down*0.5f,Corner(0,i),Corner(0,j));
            }
            var m=new Mesh {name="Масло • фаски", hideFlags=HideFlags.HideAndDontSave};
            m.SetVertices(points);m.SetColors(colors);m.SetTriangles(tris,0);m.RecalculateNormals();m.RecalculateBounds();
            return m;
        }
    }
}
