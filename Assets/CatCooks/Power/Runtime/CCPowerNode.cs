using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Power
{
    /// <summary>
    /// v180. УНИВЕРСАЛЬНЫЙ УЗЕЛ ИНЖЕНЕРНОЙ ЭЛЕКТРОСЕТИ СТРОЙКИ:
    ///  • Generator — дизель-генератор на колёсах (источник питания с рубильником и 2 силовыми розетками);
    ///  • Spool     — строительная кабельная катушка-удлинитель на раме (вращающийся барабан + 4 розетки);
    ///  • Splitter  — уличная влагозащищённая колодка-тройник / переходник на 3 розетки;
    ///  • Lamp      — переносной строительный прожектор на треноге (реальный Light + светящиеся линзы);
    ///  • Appliance — задел под любые электроприборы игрока и котов (сварка, болгарка, бетономешалка, плита).
    /// Живой граф питания пересчитывается через BFS по подключённым физичным кабелям CCGroundCable.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCPowerNode : NetworkBehaviour
    {
        public enum NodeKind : byte
        {
            Generator = 0,
            Spool = 1,
            Splitter = 2,
            Lamp = 3,
            Appliance = 4
        }

        [Header("Тип и розетки")]
        public NodeKind Kind = NodeKind.Splitter;
        public string DisplayName = "Тройник-удлинитель";
        public int MaxSockets = 3;
        public List<Transform> SocketPoints = new List<Transform>();

        [Header("Визуал состояния (опционально, автопоиск)")]
        public Transform SpoolDrum;
        public Transform SwitchLever;
        public Transform PanelDoor;
        public Renderer StatusLed;
        public Light[] LampLights;
        public Renderer[] LampLenses;

        private readonly SyncVar<bool> _switchOn = new SyncVar<bool>(false);
        private readonly SyncVar<bool> _isPowered = new SyncVar<bool>(false);
        private readonly SyncVar<bool> _doorOpen = new SyncVar<bool>(false);

        private readonly List<CCGroundCable> _links = new List<CCGroundCable>();
        private float _drumSpinSpeed;
        private Quaternion _leverRest, _doorRest;
        private bool _restSaved;

        private static readonly List<CCPowerNode> s_all = new List<CCPowerNode>();
        private static readonly HashSet<CCPowerNode> s_visited = new HashSet<CCPowerNode>();
        private static readonly Queue<CCPowerNode> s_queue = new Queue<CCPowerNode>();
        private static Material s_orangeMat, s_yellowMat, s_darkMat, s_metalMat, s_ledOnMat, s_ledOffMat, s_lampLitMat, s_lampDarkMat;

        public static IReadOnlyList<CCPowerNode> All => s_all;
        public bool SwitchOn => _switchOn.Value;
        public bool IsPowered => _isPowered.Value;
        public bool DoorOpen => _doorOpen.Value;
        public int UsedSockets => _links.Count;
        public bool HasFreeSocket => _links.Count < Mathf.Max(1, MaxSockets);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_all.Clear();
            s_visited.Clear();
            s_queue.Clear();
            s_orangeMat = s_yellowMat = s_darkMat = s_metalMat = s_ledOnMat = s_ledOffMat = s_lampLitMat = s_lampDarkMat = null;
        }

        private void OnEnable() { if (!s_all.Contains(this)) s_all.Add(this); }
        private void OnDisable() { s_all.Remove(this); }

        private void Awake()
        {
            EnsureMaterials();
            if (Kind == NodeKind.Spool || Kind == NodeKind.Splitter)
                BuildProceduralVisual(transform, Kind);
            AutoBindParts();
            if (SwitchLever != null) _leverRest = SwitchLever.localRotation;
            if (PanelDoor != null) _doorRest = PanelDoor.localRotation;
            _restSaved = true;
            RefreshPowerVisuals();
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _isPowered.OnChange += (_, __, ___) => RefreshPowerVisuals();
            _switchOn.OnChange += (_, __, ___) => RefreshPowerVisuals();
            RefreshPowerVisuals();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            if (Kind != NodeKind.Generator) _switchOn.Value = true;
            RecomputeNetwork();
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (_restSaved)
            {
                if (PanelDoor != null)
                {
                    Quaternion tgt = _doorRest * Quaternion.Euler(0f, _doorOpen.Value ? -105f : 0f, 0f);
                    PanelDoor.localRotation = Quaternion.RotateTowards(PanelDoor.localRotation, tgt, 220f * dt);
                }
                if (SwitchLever != null)
                {
                    Quaternion tgt = _leverRest * Quaternion.Euler(_switchOn.Value ? -26f : 26f, 0f, 0f);
                    SwitchLever.localRotation = Quaternion.RotateTowards(SwitchLever.localRotation, tgt, 200f * dt);
                }
            }
            if (SpoolDrum != null && Mathf.Abs(_drumSpinSpeed) > 0.5f)
            {
                SpoolDrum.Rotate(Vector3.forward, _drumSpinSpeed * dt, Space.Self);
                _drumSpinSpeed = Mathf.MoveTowards(_drumSpinSpeed, 0f, 380f * dt);
            }
        }

        /// <summary>Вызывается кабелем при разматывании/сматывании с катушки — барабан реально крутится!</summary>
        public void SpinDrumVisual(float degPerSec)
        {
            _drumSpinSpeed = Mathf.Clamp(degPerSec, -360f, 360f);
        }

        // ───────── Серверное управление питанием и графом ─────────

        public void ServerSetDoor(bool open)
        {
            if (!IsServerInitialized) return;
            _doorOpen.Value = open;
        }

        public void ServerSetSwitch(bool on)
        {
            if (!IsServerInitialized) return;
            if (_switchOn.Value == on) return;
            _switchOn.Value = on;
            RecomputeNetwork();
        }

        public void RegisterLink(CCGroundCable cable)
        {
            if (cable != null && !_links.Contains(cable)) _links.Add(cable);
            if (IsServerInitialized) RecomputeNetwork();
        }

        public void UnregisterLink(CCGroundCable cable)
        {
            _links.Remove(cable);
            if (IsServerInitialized) RecomputeNetwork();
        }

        public Vector3 GetSocketWorldPos(int slotIndex)
        {
            if (SocketPoints != null && SocketPoints.Count > 0)
            {
                Transform t = SocketPoints[Mathf.Abs(slotIndex) % SocketPoints.Count];
                if (t != null) return t.position;
            }
            float y = Kind == NodeKind.Generator ? 0.95f : (Kind == NodeKind.Spool ? 0.42f : (Kind == NodeKind.Lamp ? 0.72f : 0.14f));
            return transform.TransformPoint(new Vector3(0f, y, 0.22f));
        }

        public Vector3 GetSocketOutDir(int slotIndex)
        {
            if (SocketPoints != null && SocketPoints.Count > 0)
            {
                Transform t = SocketPoints[Mathf.Abs(slotIndex) % SocketPoints.Count];
                if (t != null) return t.forward;
            }
            return transform.forward;
        }

        /// <summary>Публичный API для будущих электроинструментов игрока и котов: есть ли рядом живая розетка под напряжением?</summary>
        public static CCPowerNode FindPoweredSocketNear(Vector3 pos, float maxDist, bool requireFreeSocket = true)
        {
            CCPowerNode best = null;
            float bestSq = maxDist * maxDist;
            for (int i = 0; i < s_all.Count; i++)
            {
                CCPowerNode n = s_all[i];
                if (n == null || !n.IsPowered) continue;
                if (n.Kind == NodeKind.Lamp || n.Kind == NodeKind.Appliance) continue;
                if (requireFreeSocket && !n.HasFreeSocket) continue;
                float sq = (n.transform.position - pos).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = n; }
            }
            return best;
        }

        public static void RecomputeNetwork()
        {
            s_visited.Clear();
            s_queue.Clear();

            for (int i = 0; i < s_all.Count; i++)
            {
                CCPowerNode n = s_all[i];
                if (n == null || !n.IsServerInitialized) continue;
                if (n.Kind == NodeKind.Generator && n._switchOn.Value)
                {
                    if (s_visited.Add(n)) s_queue.Enqueue(n);
                }
            }

            while (s_queue.Count > 0)
            {
                CCPowerNode cur = s_queue.Dequeue();
                for (int i = 0; i < cur._links.Count; i++)
                {
                    CCGroundCable link = cur._links[i];
                    if (link == null || !link.IsConnectedBothEnds) continue;
                    CCPowerNode other = link.NodeA == cur ? link.NodeB : link.NodeA;
                    if (other == null || !other.IsServerInitialized) continue;
                    if (other.Kind != NodeKind.Generator && !other._switchOn.Value) continue;
                    if (s_visited.Add(other)) s_queue.Enqueue(other);
                }
            }

            for (int i = 0; i < s_all.Count; i++)
            {
                CCPowerNode n = s_all[i];
                if (n == null || !n.IsServerInitialized) continue;
                bool lit = s_visited.Contains(n);
                if (n._isPowered.Value != lit) n._isPowered.Value = lit;
            }
        }

        // ───────── Визуал ламп, индикаторов и процедурных моделей катушки/тройника ─────────

        private void RefreshPowerVisuals()
        {
            bool on = _isPowered.Value;
            if (StatusLed != null)
                StatusLed.sharedMaterial = on ? s_ledOnMat : s_ledOffMat;
            if (LampLights != null)
                for (int i = 0; i < LampLights.Length; i++)
                    if (LampLights[i] != null) LampLights[i].enabled = on;
            if (LampLenses != null)
                for (int i = 0; i < LampLenses.Length; i++)
                    if (LampLenses[i] != null) LampLenses[i].sharedMaterial = on ? s_lampLitMat : s_lampDarkMat;
        }

        private void AutoBindParts()
        {
            if (LampLights == null || LampLights.Length == 0)
                LampLights = GetComponentsInChildren<Light>(true);

            if (Kind == NodeKind.Lamp && (LampLenses == null || LampLenses.Length == 0))
            {
                var found = new List<Renderer>();
                // используем линзы из CCPowerPort, если префаб был Power_TripodFlood / Power_TripodTwin!
                var oldPort = GetComponent<CatCooks.SiteTools.CCPowerPort>();
                if (oldPort != null)
                {
                    if (oldPort.lenses != null) found.AddRange(oldPort.lenses);
                    if ((LampLights == null || LampLights.Length == 0) && oldPort.beams != null) LampLights = oldPort.beams;
                    oldPort.enabled = false;
                }
                LampLenses = found.ToArray();
            }

            if (Kind == NodeKind.Generator)
            {
                var oldPanel = GetComponentInChildren<CatCooks.SiteTools.CCPowerPanel>(true);
                if (oldPanel != null)
                {
                    if (PanelDoor == null) PanelDoor = oldPanel.door;
                    if (SwitchLever == null && oldPanel.levers != null && oldPanel.levers.Length > 0) SwitchLever = oldPanel.levers[0];
                    oldPanel.enabled = false;
                }
                var oldPort = GetComponent<CatCooks.SiteTools.CCPowerPort>();
                if (oldPort != null) oldPort.enabled = false;
                if (StatusLed == null)
                {
                    Transform beacon = FindDeep(transform, "Аварийный маяк");
                    if (beacon != null) StatusLed = beacon.GetComponent<Renderer>();
                }
                if (SocketPoints.Count == 0)
                {
                    Transform s1 = EnsureSocketChild(transform, "Socket_Gen_1", new Vector3(-0.35f, 0.85f, 0.58f), Vector3.forward);
                    Transform s2 = EnsureSocketChild(transform, "Socket_Gen_2", new Vector3(0.35f, 0.85f, 0.58f), Vector3.forward);
                    SocketPoints.Add(s1);
                    SocketPoints.Add(s2);
                }
            }
            else if (Kind == NodeKind.Lamp && SocketPoints.Count == 0)
            {
                Transform s1 = EnsureSocketChild(transform, "Socket_Lamp_In", new Vector3(0f, 0.65f, 0.18f), Vector3.forward);
                SocketPoints.Add(s1);
            }
        }

        /// <summary>Построить мультяшную модель строительной кабельной катушки (Spool) или тройника-колодки (Splitter).</summary>
        public void BuildProceduralVisual(Transform host, NodeKind kind)
        {
            EnsureMaterials();
            if (host.Find("PowerVisualRoot") != null)
            {
                Transform vis = host.Find("PowerVisualRoot");
                SpoolDrum = FindDeep(vis, "SpoolDrum");
                Transform ledT = FindDeep(vis, "StatusLed");
                if (ledT != null) StatusLed = ledT.GetComponent<Renderer>();
                CollectSockets(vis);
                return;
            }

            var root = new GameObject("PowerVisualRoot").transform;
            root.SetParent(host, false);

            if (kind == NodeKind.Spool)
            {
                // Строительная кабельная катушка на металлической раме (высота ~0.82 м, хорошо читается в сцене!)
                Part(root, PrimitiveType.Cube, "FrameBaseL", new Vector3(-0.32f, 0.04f, 0f), new Vector3(0.08f, 0.08f, 0.58f), s_darkMat);
                Part(root, PrimitiveType.Cube, "FrameBaseR", new Vector3(0.32f, 0.04f, 0f), new Vector3(0.08f, 0.08f, 0.58f), s_darkMat);
                Part(root, PrimitiveType.Cube, "StandL", new Vector3(-0.30f, 0.36f, 0f), new Vector3(0.06f, 0.62f, 0.08f), s_darkMat);
                Part(root, PrimitiveType.Cube, "StandR", new Vector3(0.30f, 0.36f, 0f), new Vector3(0.06f, 0.62f, 0.08f), s_darkMat);
                Part(root, PrimitiveType.Cube, "TopHandle", new Vector3(0f, 0.80f, 0f), new Vector3(0.68f, 0.07f, 0.07f), s_yellowMat);

                var drum = new GameObject("SpoolDrum").transform;
                drum.SetParent(root, false);
                drum.localPosition = new Vector3(0f, 0.44f, 0f);
                // 2 оранжевых диска барабана + чёрная намотка кабеля посередине
                Part(drum, PrimitiveType.Cylinder, "FlangeF", new Vector3(0f, 0f, 0.16f), new Vector3(0.62f, 0.03f, 0.62f), s_orangeMat, Quaternion.Euler(90f, 0f, 0f));
                Part(drum, PrimitiveType.Cylinder, "FlangeB", new Vector3(0f, 0f, -0.16f), new Vector3(0.62f, 0.03f, 0.62f), s_orangeMat, Quaternion.Euler(90f, 0f, 0f));
                Part(drum, PrimitiveType.Cylinder, "CableWind", new Vector3(0f, 0f, 0f), new Vector3(0.46f, 0.14f, 0.46f), s_darkMat, Quaternion.Euler(90f, 0f, 0f));
                Part(drum, PrimitiveType.Cylinder, "CrankKnob", new Vector3(0.22f, 0.12f, 0.24f), new Vector3(0.06f, 0.06f, 0.06f), s_yellowMat, Quaternion.Euler(90f, 0f, 0f));
                SpoolDrum = drum;

                // 4 розетки на переднем щите барабана + индикатор тока
                Part(root, PrimitiveType.Cube, "SocketPlate", new Vector3(0f, 0.44f, 0.21f), new Vector3(0.28f, 0.28f, 0.05f), s_darkMat);
                Vector2[] offs = { new Vector2(-0.07f, 0.07f), new Vector2(0.07f, 0.07f), new Vector2(-0.07f, -0.07f), new Vector2(0.07f, -0.07f) };
                for (int i = 0; i < 4; i++)
                {
                    Part(root, PrimitiveType.Cylinder, "OutletCap_" + i, new Vector3(offs[i].x, 0.44f + offs[i].y, 0.245f), new Vector3(0.085f, 0.015f, 0.085f), s_yellowMat, Quaternion.Euler(90f, 0f, 0f));
                    EnsureSocketChild(root, "Socket_" + i, new Vector3(offs[i].x, 0.44f + offs[i].y, 0.26f), Vector3.forward);
                }
                GameObject led = Part(root, PrimitiveType.Sphere, "StatusLed", new Vector3(0f, 0.62f, 0.22f), new Vector3(0.08f, 0.08f, 0.08f), s_ledOffMat);
                StatusLed = led.GetComponent<Renderer>();

                NavMeshObstacle obs = host.GetComponent<NavMeshObstacle>();
                if (obs == null) obs = host.gameObject.AddComponent<NavMeshObstacle>();
                obs.shape = NavMeshObstacleShape.Box;
                obs.center = new Vector3(0f, 0.42f, 0f);
                obs.size = new Vector3(0.85f, 0.85f, 0.75f);
                obs.carving = true;
                obs.carveOnlyStationary = true;
            }
            else if (kind == NodeKind.Splitter)
            {
                // Уличная жёлто-чёрная колодка-тройник (переходник на 3 розетки) на полу
                Part(root, PrimitiveType.Cube, "Body", new Vector3(0f, 0.08f, 0f), new Vector3(0.56f, 0.14f, 0.28f), s_yellowMat);
                Part(root, PrimitiveType.Cube, "RubberRim", new Vector3(0f, 0.04f, 0f), new Vector3(0.62f, 0.07f, 0.34f), s_darkMat);
                for (int i = 0; i < 3; i++)
                {
                    float x = (i - 1) * 0.16f;
                    Part(root, PrimitiveType.Cylinder, "Sock_" + i, new Vector3(x, 0.155f, 0f), new Vector3(0.11f, 0.02f, 0.11f), s_darkMat);
                    EnsureSocketChild(root, "Socket_" + i, new Vector3(x, 0.175f, 0f), Vector3.up);
                }
                GameObject led = Part(root, PrimitiveType.Sphere, "StatusLed", new Vector3(0.24f, 0.16f, 0.09f), new Vector3(0.065f, 0.065f, 0.065f), s_ledOffMat);
                StatusLed = led.GetComponent<Renderer>();
            }
            CollectSockets(root);
        }

        private void CollectSockets(Transform root)
        {
            SocketPoints.Clear();
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("Socket_")) SocketPoints.Add(t);
        }

        private static Transform EnsureSocketChild(Transform parent, string name, Vector3 lp, Vector3 fwd)
        {
            Transform ex = parent.Find(name);
            if (ex != null) return ex;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = lp;
            go.transform.localRotation = Quaternion.LookRotation(fwd, Vector3.up);
            return go.transform;
        }

        private static GameObject Part(Transform parent, PrimitiveType pt, string name, Vector3 lp, Vector3 sc, Material mat, Quaternion? rot = null)
        {
            GameObject g = GameObject.CreatePrimitive(pt);
            g.name = name;
            Collider c = g.GetComponent<Collider>();
            if (c != null) { if (Application.isPlaying) Destroy(c); else DestroyImmediate(c); }
            g.transform.SetParent(parent, false);
            g.transform.localPosition = lp;
            g.transform.localRotation = rot ?? Quaternion.identity;
            g.transform.localScale = sc;
            Renderer r = g.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
            return g;
        }

        private static Transform FindDeep(Transform root, string exact)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == exact) return t;
            return null;
        }

        public static void EnsureMaterials()
        {
            if (s_orangeMat != null) return;
            Shader sh = Shader.Find("CatCooks/Toon Props");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");

            s_orangeMat = MakeMat(sh, new Color(0.96f, 0.44f, 0.10f));
            s_yellowMat = MakeMat(sh, new Color(0.98f, 0.78f, 0.12f));
            s_darkMat = MakeMat(sh, new Color(0.18f, 0.19f, 0.23f));
            s_metalMat = MakeMat(sh, new Color(0.72f, 0.76f, 0.80f));
            s_ledOnMat = MakeMat(sh, new Color(0.25f, 0.98f, 0.35f), new Color(0.4f, 1.9f, 0.5f));
            s_ledOffMat = MakeMat(sh, new Color(0.28f, 0.12f, 0.12f));
            s_lampLitMat = MakeMat(sh, new Color(1.0f, 0.94f, 0.65f), new Color(2.2f, 1.85f, 0.95f));
            s_lampDarkMat = MakeMat(sh, new Color(0.32f, 0.30f, 0.27f));
        }

        private static Material MakeMat(Shader sh, Color col, Color? emissive = null)
        {
            var m = new Material(sh);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
            if (m.HasProperty("_Color")) m.SetColor("_Color", col);
            if (m.HasProperty("_ShadowThreshold")) m.SetFloat("_ShadowThreshold", 0.45f);
            if (m.HasProperty("_OutlineWidth")) m.SetFloat("_OutlineWidth", 1.25f);
            if (emissive.HasValue && m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emissive.Value);
            return m;
        }
    }
}
