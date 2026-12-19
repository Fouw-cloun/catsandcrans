using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// v175. МНОГОРАЗОВАЯ МЕТАЛЛИЧЕСКАЯ ОПАЛУБКА КОЛОННЫ С ТЕЛЕСКОПИЧЕСКИМИ ОПОРАМИ (РАСКОСАМИ).
    /// Точно подогнана под наши стальные колонны (1.14 × 10.40 × 1.20 м):
    ///  • 4 металлических щита (PERI/DOKA стиль: стально-синий лист, жёлтые горизонтальные рёбра жёсткости, замки-стяжки, проушины);
    ///  • 4 регулируемых телескопических раскоса-опоры с напольными пятками и винтовыми муфтами;
    ///  • внутреннее монолитное бетонное ядро (для следующего этапа заливки бетононасосом / рюмкой и последующей распалубки!).
    /// Синхронизируется через FishNet (SyncVar маски щитов, опор и уровня бетона).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CCColumnFormwork : NetworkBehaviour
    {
        public enum FormState : byte
        {
            Empty = 0,
            Assembling = 1,
            ReadyForPour = 2,
            Pouring = 3,
            Curing = 4,
            Stripped = 5
        }

        // точные размеры под вертикальные колонны (1.14 × 10.40 × 1.20 м) в 2 яруса (0→5.05 м и 5.05→10.10 м!)
        public const float InnerW = 1.36f;
        public const float InnerD = 1.42f;
        public const float PanelThick = 0.08f;
        public const float PanelHeight = 5.05f;
        public const float TierHeight = 5.05f;
        public const float PropFootDist = 1.88f;
        public const float PropTopY = 3.25f;

        private readonly SyncVar<byte> _panelMask = new SyncVar<byte>(0);
        private readonly SyncVar<byte> _propMask = new SyncVar<byte>(0);
        private readonly SyncVar<byte> _state = new SyncVar<byte>((byte)FormState.Empty);
        private readonly SyncVar<byte> _tier = new SyncVar<byte>(0);         // 0 = ярус 1 (0..5.05 м), 1 = ярус 2 (5.05..10.1 м), 2 = вся колонна монолитна!
        private readonly SyncVar<float> _pourFill = new SyncVar<float>(0f);

        private Transform _visualRoot;
        private Transform _shellRoot;
        private readonly GameObject[] _panels = new GameObject[4];
        private readonly GameObject[] _props = new GameObject[4];
        private GameObject _clampsGroup;
        private GameObject _readyMarker;
        private Transform _lowerConcreteCore;
        private Transform _upperConcreteCore;
        private NavMeshObstacle _obstacle;

        private static Material s_steelSkinMat, s_ribYellowMat, s_clampDarkMat, s_propTubeMat, s_propCollarMat, s_concreteMat, s_curedConcreteMat, s_readyBeaconMat;
        private static Texture2D s_concreteTex;

        public static readonly List<CCColumnFormwork> All = new List<CCColumnFormwork>();

        public FormState State => (FormState)_state.Value;
        public byte PanelMask => _panelMask.Value;
        public byte PropMask => _propMask.Value;
        public int Tier => _tier.Value;
        public float PourFill => _pourFill.Value;
        public bool IsReadyForPour => State == FormState.ReadyForPour;
        public bool IsCompletedFull => _tier.Value >= 2;
        /// <summary>Мировая точка верха текущей опалубки — сюда наводится хобот бетононасоса или рюмка!</summary>
        public Vector3 PourMouthWorld => transform.TransformPoint(new Vector3(0f, (_tier.Value == 1 ? TierHeight : 0f) + PanelHeight + 0.15f, 0f));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            All.Clear();
            s_steelSkinMat = s_ribYellowMat = s_clampDarkMat = s_propTubeMat = s_propCollarMat = s_concreteMat = s_curedConcreteMat = s_readyBeaconMat = null;
            s_concreteTex = null;
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        private void Awake()
        {
            BuildGeometry(transform);
            RefreshVisuals();
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _panelMask.OnChange += (_, __, ___) => RefreshVisuals();
            _propMask.OnChange += (_, __, ___) => RefreshVisuals();
            _state.OnChange += (_, __, ___) => RefreshVisuals();
            _tier.OnChange += (_, __, ___) => RefreshVisuals();
            _pourFill.OnChange += (_, __, ___) => RefreshVisuals();
            RefreshVisuals();
        }

        // ───────── Серверный API (сборка, заливка, 2 яруса, распалубка) ─────────

        public void ServerResetEmpty()
        {
            if (!IsServerInitialized) return;
            _tier.Value = 0;
            _panelMask.Value = 0;
            _propMask.Value = 0;
            _pourFill.Value = 0f;
            _state.Value = (byte)FormState.Empty;
        }

        public void ServerSetPanel(int sideIdx, bool on)
        {
            if (!IsServerInitialized || sideIdx < 0 || sideIdx > 3) return;
            byte bit = (byte)(1 << sideIdx);
            _panelMask.Value = on ? (byte)(_panelMask.Value | bit) : (byte)(_panelMask.Value & ~bit);
            if (on && State == FormState.Empty) _state.Value = (byte)FormState.Assembling;
            CheckReadyTransition();
        }

        public void ServerSetProp(int sideIdx, bool on)
        {
            if (!IsServerInitialized || sideIdx < 0 || sideIdx > 3) return;
            byte bit = (byte)(1 << sideIdx);
            _propMask.Value = on ? (byte)(_propMask.Value | bit) : (byte)(_propMask.Value & ~bit);
            CheckReadyTransition();
        }

        public void ServerSetReadyForPour()
        {
            if (!IsServerInitialized) return;
            _panelMask.Value = 0x0F;
            _propMask.Value = (byte)(_tier.Value == 0 ? 0x0F : 0);
            _state.Value = (byte)FormState.ReadyForPour;
        }

        /// <summary>Хук для следующего этапа: заливка густого бетона внутрь собранной опалубки (0..1).</summary>
        public void ServerSetPourFill(float fill01)
        {
            if (!IsServerInitialized) return;
            _pourFill.Value = Mathf.Clamp01(fill01);
            if (_pourFill.Value >= 0.99f) _state.Value = (byte)FormState.Curing;
            else if (_pourFill.Value > 0.01f) _state.Value = (byte)FormState.Pouring;
        }

        /// <summary>Распалубка после схватывания: ярус 0 → переходим на ярус 1 (5.05..10.1 м), ярус 1 → колонна полностью монолитная!</summary>
        public void ServerStripReusableShell()
        {
            if (!IsServerInitialized) return;
            _panelMask.Value = 0;
            _propMask.Value = 0;
            _pourFill.Value = 0f;
            if (_tier.Value == 0)
            {
                _tier.Value = 1;
                _state.Value = (byte)FormState.Empty;
            }
            else
            {
                _tier.Value = 2;
                _state.Value = (byte)FormState.Stripped;
            }
        }

        private void CheckReadyTransition()
        {
            if (_panelMask.Value == 0x0F && (_tier.Value >= 1 || _propMask.Value == 0x0F) && State == FormState.Assembling)
                _state.Value = (byte)FormState.ReadyForPour;
        }

        /// <summary>Точка подхода кота с внешней стороны щита sideIdx (0:+Z, 1:-Z, 2:+X, 3:-X).</summary>
        public Vector3 SideApproachWorld(int sideIdx, float extraDist = 1.05f)
        {
            Vector3 localDir = SideNormal(sideIdx);
            float half = (sideIdx < 2 ? InnerD : InnerW) * 0.5f + PanelThick + extraDist;
            return transform.TransformPoint(localDir * half);
        }

        public Vector3 PropFootWorld(int sideIdx)
        {
            Vector3 localDir = SideNormal(sideIdx);
            return transform.TransformPoint(localDir * (PropFootDist + 0.55f));
        }

        public static Vector3 SideNormal(int sideIdx)
        {
            switch (sideIdx)
            {
                case 0: return Vector3.forward;
                case 1: return Vector3.back;
                case 2: return Vector3.right;
                default: return Vector3.left;
            }
        }

        // ───────── Визуал (многоразовая металлическая опалубка + раскосы) ─────────

        private void RefreshVisuals()
        {
            byte pm = _panelMask.Value;
            byte rm = _propMask.Value;
            int tier = _tier.Value;
            if (_shellRoot != null)
                _shellRoot.localPosition = new Vector3(0f, tier == 1 ? TierHeight : 0f, 0f);

            for (int i = 0; i < 4; i++)
            {
                if (_panels[i] != null) _panels[i].SetActive(tier < 2 && (pm & (1 << i)) != 0);
                if (_props[i] != null) _props[i].SetActive(tier == 0 && (rm & (1 << i)) != 0);
            }
            if (_clampsGroup != null) _clampsGroup.SetActive(tier < 2 && pm == 0x0F);
            if (_readyMarker != null) _readyMarker.SetActive(tier < 2 && State == FormState.ReadyForPour);

            float f = _pourFill.Value;
            if (_lowerConcreteCore != null)
            {
                bool curedLower = tier >= 1;
                float lf = curedLower ? 1f : (tier == 0 ? f : 0f);
                bool showL = lf > 0.01f;
                _lowerConcreteCore.gameObject.SetActive(showL);
                if (showL)
                {
                    float h = Mathf.Lerp(0.15f, TierHeight, lf);
                    _lowerConcreteCore.localPosition = new Vector3(0f, h * 0.5f, 0f);
                    _lowerConcreteCore.localScale = new Vector3(InnerW, h, InnerD);
                    Renderer r = _lowerConcreteCore.GetComponent<Renderer>();
                    if (r != null) r.sharedMaterial = curedLower ? s_curedConcreteMat : s_concreteMat;
                }
            }
            if (_upperConcreteCore != null)
            {
                bool curedUpper = tier >= 2;
                float uf = curedUpper ? 1f : (tier == 1 ? f : 0f);
                bool showU = uf > 0.01f;
                _upperConcreteCore.gameObject.SetActive(showU);
                if (showU)
                {
                    float h = Mathf.Lerp(0.15f, TierHeight, uf);
                    _upperConcreteCore.localPosition = new Vector3(0f, TierHeight + h * 0.5f, 0f);
                    _upperConcreteCore.localScale = new Vector3(InnerW, h, InnerD);
                    Renderer r = _upperConcreteCore.GetComponent<Renderer>();
                    if (r != null) r.sharedMaterial = curedUpper ? s_curedConcreteMat : s_concreteMat;
                }
            }

            if (_obstacle != null)
                _obstacle.enabled = pm != 0 || rm != 0 || tier >= 1;
        }

        /// <summary>Построить стилизованную модель многоразовой металлической опалубки с опорами (работает и в Editor для префаба, и в Runtime).</summary>
        public void BuildGeometry(Transform host)
        {
            EnsureMaterials();
            Transform existing = host.Find("FormworkVisualRoot");
            if (existing != null)
            {
                _visualRoot = existing;
                _shellRoot = existing.Find("ShellRoot");
                Transform s = _shellRoot != null ? _shellRoot : existing;
                for (int i = 0; i < 4; i++)
                {
                    Transform p = s.Find("SteelPanel_" + i);
                    if (p != null) _panels[i] = p.gameObject;
                    Transform r = s.Find("TelescopicProp_" + i);
                    if (r != null) _props[i] = r.gameObject;
                }
                Transform cl = s.Find("CornerClamps");
                if (cl != null) _clampsGroup = cl.gameObject;
                Transform rm = s.Find("ReadyPourRing");
                if (rm != null) _readyMarker = rm.gameObject;
                _lowerConcreteCore = existing.Find("LowerConcreteCore");
                _upperConcreteCore = existing.Find("UpperConcreteCore");
                if (_lowerConcreteCore == null) _lowerConcreteCore = existing.Find("ConcreteCore");
                if (_lowerConcreteCore == null) _lowerConcreteCore = CreateConcreteCore(existing, "LowerConcreteCore");
                if (_upperConcreteCore == null) _upperConcreteCore = CreateConcreteCore(existing, "UpperConcreteCore");
                SetupObstacle(host);
                return;
            }

            _visualRoot = new GameObject("FormworkVisualRoot").transform;
            _visualRoot.SetParent(host, false);
            _shellRoot = new GameObject("ShellRoot").transform;
            _shellRoot.SetParent(_visualRoot, false);

            // 1) 4 металлических щита
            for (int i = 0; i < 4; i++)
            {
                bool alongX = i < 2;
                float panelWidth = (alongX ? InnerW : InnerD) + PanelThick * 2f;
                float dist = (alongX ? InnerD : InnerW) * 0.5f + PanelThick * 0.5f;
                Vector3 nrm = SideNormal(i);
                Quaternion rot = Quaternion.LookRotation(nrm, Vector3.up);

                var pRoot = new GameObject("SteelPanel_" + i).transform;
                pRoot.SetParent(_shellRoot, false);
                pRoot.localPosition = nrm * dist;
                pRoot.localRotation = rot;

                Part(pRoot, "Skin", new Vector3(0f, PanelHeight * 0.5f, 0f), new Vector3(panelWidth, PanelHeight, PanelThick), s_steelSkinMat);

                float edgeX = panelWidth * 0.5f - 0.055f;
                Part(pRoot, "FrameL", new Vector3(-edgeX, PanelHeight * 0.5f, 0.045f), new Vector3(0.09f, PanelHeight, 0.07f), s_ribYellowMat);
                Part(pRoot, "FrameR", new Vector3(edgeX, PanelHeight * 0.5f, 0.045f), new Vector3(0.09f, PanelHeight, 0.07f), s_ribYellowMat);
                Part(pRoot, "FrameMid", new Vector3(0f, PanelHeight * 0.5f, 0.04f), new Vector3(0.06f, PanelHeight, 0.055f), s_ribYellowMat);

                for (int r = 0; r < 5; r++)
                {
                    float ry = Mathf.Lerp(0.32f, PanelHeight - 0.28f, r / 4f);
                    Part(pRoot, "Rib_" + r, new Vector3(0f, ry, 0.065f), new Vector3(panelWidth + 0.06f, 0.11f, 0.095f), s_ribYellowMat);
                }

                Part(pRoot, "LiftEyeL", new Vector3(-panelWidth * 0.32f, PanelHeight + 0.10f, 0.03f), new Vector3(0.11f, 0.20f, 0.04f), s_clampDarkMat);
                Part(pRoot, "LiftEyeR", new Vector3(panelWidth * 0.32f, PanelHeight + 0.10f, 0.03f), new Vector3(0.11f, 0.20f, 0.04f), s_clampDarkMat);

                _panels[i] = pRoot.gameObject;
            }

            // 2) Угловые винтовые замки-стяжки
            var clamps = new GameObject("CornerClamps").transform;
            clamps.SetParent(_shellRoot, false);
            float cx = InnerW * 0.5f + PanelThick + 0.08f;
            float cz = InnerD * 0.5f + PanelThick + 0.08f;
            for (int r = 0; r < 4; r++)
            {
                float cy = Mathf.Lerp(0.55f, PanelHeight - 0.45f, r / 3f);
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        Part(clamps, $"Clamp_{r}_{sx}_{sz}", new Vector3(sx * cx, cy, sz * cz), new Vector3(0.18f, 0.16f, 0.18f), s_clampDarkMat);
                        Part(clamps, $"Nut_{r}_{sx}_{sz}", new Vector3(sx * (cx + 0.08f), cy, sz * (cz + 0.08f)), new Vector3(0.12f, 0.07f, 0.12f), s_propCollarMat);
                    }
            }
            _clampsGroup = clamps.gameObject;

            // 3) 4 телескопических диагональных раскоса-опоры (на 1-м ярусе)
            for (int i = 0; i < 4; i++)
            {
                bool alongX = i < 2;
                Vector3 nrm = SideNormal(i);
                Quaternion rot = Quaternion.LookRotation(nrm, Vector3.up);
                float panelOut = (alongX ? InnerD : InnerW) * 0.5f + PanelThick + 0.09f;

                var propRoot = new GameObject("TelescopicProp_" + i).transform;
                propRoot.SetParent(_shellRoot, false);
                propRoot.localRotation = rot;

                Vector3 footPos = new Vector3(0f, 0.03f, PropFootDist);
                Part(propRoot, "BasePlate", footPos, new Vector3(0.36f, 0.06f, 0.42f), s_clampDarkMat);
                Part(propRoot, "AnchorBoltL", footPos + new Vector3(-0.12f, 0.045f, 0.10f), new Vector3(0.055f, 0.06f, 0.055f), s_ribYellowMat);
                Part(propRoot, "AnchorBoltR", footPos + new Vector3(0.12f, 0.045f, 0.10f), new Vector3(0.055f, 0.06f, 0.055f), s_ribYellowMat);

                Vector3 topAnchor = new Vector3(0f, PropTopY, panelOut);
                Part(propRoot, "TopBracket", topAnchor, new Vector3(0.24f, 0.22f, 0.16f), s_clampDarkMat);

                Vector3 lowAnchor = new Vector3(0f, 0.65f, panelOut);
                CreateStrutTube(propRoot, "LowerBrace", footPos + Vector3.up * 0.04f, lowAnchor, 0.055f, s_propTubeMat);

                Vector3 p0 = footPos + Vector3.up * 0.06f;
                Vector3 pMid = Vector3.Lerp(p0, topAnchor, 0.46f);
                CreateStrutTube(propRoot, "OuterTube", p0, pMid, 0.088f, s_propTubeMat);
                CreateStrutTube(propRoot, "InnerTube", pMid, topAnchor, 0.064f, s_ribYellowMat);
                CreateStrutTube(propRoot, "AdjustCollar", Vector3.Lerp(p0, topAnchor, 0.42f), Vector3.Lerp(p0, topAnchor, 0.50f), 0.125f, s_propCollarMat);

                _props[i] = propRoot.gameObject;
            }

            // 4) Индикатор готовности к заливке бетоном
            var ready = new GameObject("ReadyPourRing").transform;
            ready.SetParent(_shellRoot, false);
            float topY = PanelHeight + 0.05f;
            Part(ready, "LipN", new Vector3(0f, topY, InnerD * 0.5f + 0.05f), new Vector3(InnerW + 0.24f, 0.09f, 0.10f), s_readyBeaconMat);
            Part(ready, "LipS", new Vector3(0f, topY, -(InnerD * 0.5f + 0.05f)), new Vector3(InnerW + 0.24f, 0.09f, 0.10f), s_readyBeaconMat);
            Part(ready, "LipE", new Vector3(InnerW * 0.5f + 0.05f, topY, 0f), new Vector3(0.10f, 0.09f, InnerD + 0.24f), s_readyBeaconMat);
            Part(ready, "LipW", new Vector3(-(InnerW * 0.5f + 0.05f), topY, 0f), new Vector3(0.10f, 0.09f, InnerD + 0.24f), s_readyBeaconMat);
            _readyMarker = ready.gameObject;

            // 5) Двухъярусное монолитное бетонное ядро (0..5.05 м и 5.05..10.10 м)
            _lowerConcreteCore = CreateConcreteCore(_visualRoot, "LowerConcreteCore");
            _upperConcreteCore = CreateConcreteCore(_visualRoot, "UpperConcreteCore");

            SetupObstacle(host);
        }

        private static Transform CreateConcreteCore(Transform parent, string name)
        {
            GameObject core = GameObject.CreatePrimitive(PrimitiveType.Cube);
            core.name = name;
            Collider cCol = core.GetComponent<Collider>();
            if (cCol != null)
            {
                if (Application.isPlaying) Destroy(cCol);
                else DestroyImmediate(cCol);
            }
            core.transform.SetParent(parent, false);
            core.transform.localPosition = new Vector3(0f, 0.5f, 0f);
            core.transform.localScale = new Vector3(InnerW - 0.02f, 1f, InnerD - 0.02f);
            Renderer cr = core.GetComponent<Renderer>();
            if (cr != null) cr.sharedMaterial = s_concreteMat;
            core.SetActive(false);
            return core.transform;
        }

        private void SetupObstacle(Transform host)
        {
            _obstacle = host.GetComponent<NavMeshObstacle>();
            if (_obstacle == null) _obstacle = host.gameObject.AddComponent<NavMeshObstacle>();
            _obstacle.shape = NavMeshObstacleShape.Box;
            _obstacle.center = new Vector3(0f, 1.3f, 0f);
            _obstacle.size = new Vector3(InnerW + 0.55f, 2.6f, InnerD + 0.55f);
            _obstacle.carving = true;
            _obstacle.carveOnlyStationary = true;
        }

        private static GameObject Part(Transform parent, string name, Vector3 lp, Vector3 sc, Material mat)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            Collider col = g.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
            g.transform.SetParent(parent, false);
            g.transform.localPosition = lp;
            g.transform.localScale = sc;
            Renderer r = g.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
            return g;
        }

        private static void CreateStrutTube(Transform parent, string name, Vector3 a, Vector3 b, float diam, Material mat)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 0.01f) return;
            GameObject cyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cyl.name = name;
            Collider col = cyl.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
            cyl.transform.SetParent(parent, false);
            cyl.transform.localPosition = (a + b) * 0.5f;
            cyl.transform.localRotation = Quaternion.FromToRotation(Vector3.up, d / len);
            cyl.transform.localScale = new Vector3(diam, len * 0.5f, diam);
            Renderer r = cyl.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
        }

        public static void EnsureMaterials()
        {
            if (s_steelSkinMat != null) return;
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");

            s_steelSkinMat = new Material(sh) { color = new Color(0.16f, 0.36f, 0.50f) };
            if (s_steelSkinMat.HasProperty("_Metallic")) s_steelSkinMat.SetFloat("_Metallic", 0.35f);
            if (s_steelSkinMat.HasProperty("_Smoothness")) s_steelSkinMat.SetFloat("_Smoothness", 0.42f);

            s_ribYellowMat = new Material(sh) { color = new Color(0.95f, 0.72f, 0.10f) };
            if (s_ribYellowMat.HasProperty("_Smoothness")) s_ribYellowMat.SetFloat("_Smoothness", 0.35f);

            s_clampDarkMat = new Material(sh) { color = new Color(0.20f, 0.22f, 0.25f) };
            if (s_clampDarkMat.HasProperty("_Metallic")) s_clampDarkMat.SetFloat("_Metallic", 0.55f);

            s_propTubeMat = new Material(sh) { color = new Color(0.68f, 0.71f, 0.75f) };
            if (s_propTubeMat.HasProperty("_Metallic")) s_propTubeMat.SetFloat("_Metallic", 0.50f);

            s_propCollarMat = new Material(sh) { color = new Color(0.95f, 0.40f, 0.08f) };
            s_readyBeaconMat = new Material(sh) { color = new Color(0.98f, 0.58f, 0.08f) };

            if (s_concreteTex == null)
            {
                const int S = 128;
                var tex = new Texture2D(S, S, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat };
                var px = new Color32[S * S];
                for (int y = 0; y < S; y++)
                    for (int x = 0; x < S; x++)
                    {
                        float n = Mathf.PerlinNoise(x * 0.14f, y * 0.14f) * 0.14f + Mathf.PerlinNoise(x * 0.45f, y * 0.45f) * 0.07f;
                        byte v = (byte)Mathf.Clamp(Mathf.RoundToInt((0.52f + n) * 255f), 0, 255);
                        px[y * S + x] = new Color32(v, v, (byte)(v - 4), 255);
                    }
                tex.SetPixels32(px);
                tex.Apply(true);
                s_concreteTex = tex;
            }
            s_concreteMat = new Material(sh) { color = new Color(0.68f, 0.69f, 0.67f), mainTexture = s_concreteTex };
            if (s_concreteMat.HasProperty("_Smoothness")) s_concreteMat.SetFloat("_Smoothness", 0.38f);
            s_curedConcreteMat = new Material(sh) { color = new Color(0.84f, 0.83f, 0.80f), mainTexture = s_concreteTex };
            if (s_curedConcreteMat.HasProperty("_Smoothness")) s_curedConcreteMat.SetFloat("_Smoothness", 0.12f);
        }
    }
}
