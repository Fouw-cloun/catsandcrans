using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Power
{
    /// <summary>
    /// v180. ФИЗИЧНЫЙ СИЛОВОЙ КАБЕЛЬ НА ПОЛУ (Verlet-цепь + объёмный 3D-меш трубки с тенью + спотыкание + обрыв при перенатяжении).
    ///  • Реально лежит на плитах пола (Physics.RaycastNonAlloc), не проваливается и не «бесится» (гашение трением на полу);
    ///  • При переносе катушки, прожектора, генератора или протяжке в лапе кота — плавно волочится и перекладывается;
    ///  • Когда по кабелю наступают коты (или игрок в будущем) — кабель получает живой физический толчок в ближайшие узлы,
    ///    а бегущий может споткнуться (TryTripWalker);
    ///  • Если растянуть кабель сверх MaxLength * 1.38 — вилка выдёргивается с искрами (разрывая цепь питания!).
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCGroundCable : NetworkBehaviour
    {
        private const int Segs = 24;
        private const int Sides = 6;

        [Header("Концы кабеля (сеть + физика)")]
        public CCPowerNode NodeA;
        public int SocketIndexA;
        public CCPowerNode NodeB;
        public int SocketIndexB;

        [Header("Параметры кабеля")]
        public float MaxLength = 18.0f;
        public float CableRadius = 0.036f;
        public Color CableColor = new Color(0.14f, 0.15f, 0.18f);
        public bool OrangeJacket;

        private readonly SyncVar<bool> _connectedA = new SyncVar<bool>(false);
        private readonly SyncVar<bool> _connectedB = new SyncVar<bool>(false);
        private readonly SyncVar<Vector3> _freeEndWorld = new SyncVar<Vector3>(Vector3.zero);
        private readonly SyncVar<bool> _draggingB = new SyncVar<bool>(false);

        private Transform _dragCarrier;
        private Vector3 _dragLocalOffset;
        private float _lastDragDist;

        // Verlet-узлы и 3D-меш трубки (0 GC в Update!)
        private Vector3[] _pts, _prev, _verts, _norms;
        private Mesh _mesh;
        private MeshRenderer _mr;
        private MaterialPropertyBlock _mpb;
        private Transform _plugA, _plugB;
        private bool _initialized;
        private readonly RaycastHit[] _hits = new RaycastHit[10];

        private static readonly List<CCGroundCable> s_all = new List<CCGroundCable>();
        private static Material s_cableMat, s_plugMat;

        public static IReadOnlyList<CCGroundCable> All => s_all;
        public bool IsConnectedBothEnds => _connectedA.Value && _connectedB.Value && NodeA != null && NodeB != null;
        public bool IsDragging => _draggingB.Value;
        public float Tension { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_all.Clear();
            s_cableMat = s_plugMat = null;
        }

        private void OnEnable() { if (!s_all.Contains(this)) s_all.Add(this); }
        private void OnDisable() { s_all.Remove(this); }

        private void Awake()
        {
            BuildMesh();
            BuildPlugs();
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _connectedA.OnChange += (_, __, ___) => SyncLinks();
            _connectedB.OnChange += (_, __, ___) => SyncLinks();
            SyncLinks();
        }

        // ───────── Серверный API подключения / протяжки / обрыва ─────────

        public void ServerStartPull(CCPowerNode fromNode, int fromSocket, Transform carrier, Vector3 localCarryOff)
        {
            if (!IsServerInitialized || fromNode == null) return;
            NodeA = fromNode;
            SocketIndexA = fromSocket;
            _connectedA.Value = true;
            _connectedB.Value = false;
            _dragCarrier = carrier;
            _dragLocalOffset = localCarryOff;
            _draggingB.Value = true;
            Vector3 pA = fromNode.GetSocketWorldPos(fromSocket);
            _freeEndWorld.Value = carrier != null ? carrier.TransformPoint(localCarryOff) : pA;
            _lastDragDist = Vector3.Distance(pA, _freeEndWorld.Value);
            ResetChain(pA, _freeEndWorld.Value);
            fromNode.RegisterLink(this);
        }

        public void ServerConnectEndB(CCPowerNode toNode, int toSocket)
        {
            if (!IsServerInitialized || toNode == null) return;
            NodeB = toNode;
            SocketIndexB = toSocket;
            _dragCarrier = null;
            _draggingB.Value = false;
            _connectedB.Value = true;
            toNode.RegisterLink(this);
            if (NodeA != null) NodeA.RegisterLink(this);
            CCPowerNode.RecomputeNetwork();
        }

        public void ServerDisconnectEndB()
        {
            if (!IsServerInitialized) return;
            if (NodeB != null) NodeB.UnregisterLink(this);
            _connectedB.Value = false;
            _draggingB.Value = false;
            _dragCarrier = null;
            if (NodeB != null)
            {
                Vector3 drop = NodeB.GetSocketWorldPos(SocketIndexB) + NodeB.GetSocketOutDir(SocketIndexB) * 0.45f;
                if (TryFloorY(drop, 2.5f, out float fy)) drop.y = fy + CableRadius;
                _freeEndWorld.Value = drop;
            }
            CCPowerNode.RecomputeNetwork();
        }

        private void SyncLinks()
        {
            if (NodeA != null) { if (_connectedA.Value) NodeA.RegisterLink(this); else NodeA.UnregisterLink(this); }
            if (NodeB != null) { if (_connectedB.Value) NodeB.RegisterLink(this); else NodeB.UnregisterLink(this); }
        }

        // ───────── Живой Verlet-шаг + укладка на пол + вращение катушки + перенатяжение ─────────

        private void LateUpdate()
        {
            bool visible = _connectedA.Value && (_connectedB.Value || _draggingB.Value || _freeEndWorld.Value.sqrMagnitude > 1f);
            if (_mr != null) _mr.enabled = visible;
            if (_plugA != null) _plugA.gameObject.SetActive(visible);
            if (_plugB != null) _plugB.gameObject.SetActive(visible);
            if (!visible || NodeA == null) return;

            Vector3 endA = NodeA.GetSocketWorldPos(SocketIndexA);
            Vector3 endB;

            if (IsServerInitialized && _draggingB.Value && _dragCarrier != null)
            {
                endB = _dragCarrier.TransformPoint(_dragLocalOffset);
                _freeEndWorld.Value = endB;
                // при разматывании кабеля от катушки — вращаем барабан катушки!
                float d = Vector3.Distance(endA, endB);
                float dd = d - _lastDragDist;
                _lastDragDist = d;
                if (NodeA.Kind == CCPowerNode.NodeKind.Spool && Mathf.Abs(dd) > 0.002f)
                    NodeA.SpinDrumVisual((dd / Mathf.Max(0.01f, Time.deltaTime)) * 110f);
            }
            else if (_connectedB.Value && NodeB != null)
            {
                endB = NodeB.GetSocketWorldPos(SocketIndexB);
                // проверка перенатяжения на сервере: если утащить прожектор/тройник слишком далеко — вилка выдернется!
                if (IsServerInitialized && Vector3.Distance(endA, endB) > MaxLength * 1.38f)
                {
                    ServerDisconnectEndB();
                    endB = _freeEndWorld.Value;
                }
            }
            else
            {
                endB = _freeEndWorld.Value;
            }

            if (!_initialized)
            {
                ResetChain(endA, endB);
                _initialized = true;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.033f);
            float directDist = Vector3.Distance(endA, endB);
            float wireLen = Mathf.Clamp(Mathf.Max(directDist * 1.07f, 2.2f), 2.2f, MaxLength);
            Tension = MaxLength > 0.1f ? directDist / MaxLength : 0f;
            float segLen = wireLen / Segs;

            // 1) Verlet-интеграция с сильным горизонтальным трением на полу (кабель лежит тяжело и НЕ дрожит!)
            for (int i = 1; i < Segs; i++)
            {
                Vector3 cur = _pts[i];
                Vector3 vel = cur - _prev[i];
                bool grounded = TryFloorY(cur, 0.35f, out float fy) && cur.y <= fy + CableRadius + 0.05f;
                float damp = grounded ? 0.62f : 0.92f; // на полу сразу гасим лишние колебания
                vel *= damp;
                if (vel.sqrMagnitude > 0.25f * 0.25f) vel = vel.normalized * 0.25f;
                _prev[i] = cur;
                cur += vel + Vector3.down * (14.0f * dt * dt);
                _pts[i] = cur;
            }

            // 2) Ограничения длины сегментов + жёсткая укладка на реальную поверхность пола
            for (int iter = 0; iter < 6; iter++)
            {
                _pts[0] = endA;
                _pts[Segs] = endB;

                for (int i = 0; i < Segs; i++)
                {
                    Vector3 d = _pts[i + 1] - _pts[i];
                    float len = d.magnitude;
                    if (len < 1e-5f) continue;
                    float diff = (len - segLen) / len;
                    Vector3 corr = d * diff;
                    if (i == 0) _pts[i + 1] -= corr;
                    else if (i + 1 == Segs) _pts[i] += corr;
                    else { _pts[i] += corr * 0.5f; _pts[i + 1] -= corr * 0.5f; }
                }

                // Не даём ни одному узлу провалиться сквозь плиту пола ИЛИ в проём между плитами!
                if (iter == 2 || iter == 5)
                {
                    float safetyY = Mathf.Min(endA.y, endB.y) - 0.38f;
                    for (int i = 1; i < Segs; i++)
                    {
                        float floorLim = TryFloorY(_pts[i], 1.4f, out float fy) ? Mathf.Max(fy, safetyY) : safetyY;
                        if (_pts[i].y < floorLim + CableRadius)
                            _pts[i].y = floorLim + CableRadius;
                    }
                }
            }

            _pts[0] = endA;
            _pts[Segs] = endB;

            // Обновляем вилки и 3D-меш
            if (_plugA != null)
            {
                _plugA.position = endA;
                Vector3 dirA = _pts[1] - endA;
                if (dirA.sqrMagnitude > 1e-4f) _plugA.rotation = Quaternion.LookRotation(dirA);
            }
            if (_plugB != null)
            {
                _plugB.position = endB;
                Vector3 dirB = _pts[Segs - 1] - endB;
                if (dirB.sqrMagnitude > 1e-4f) _plugB.rotation = Quaternion.LookRotation(dirB);
            }

            UpdateTubeMesh();

            // Визуальный оттенок: оранжевый строительный удлинитель или чёрный силовой кабель (+ лёгкое покраснение при сильном натяжении!)
            Color baseCol = OrangeJacket ? new Color(0.95f, 0.44f, 0.10f) : CableColor;
            if (Tension > 0.92f)
                baseCol = Color.Lerp(baseCol, new Color(0.98f, 0.16f, 0.12f), Mathf.InverseLerp(0.92f, 1.32f, Tension));
            _mpb.SetColor("_BaseColor", baseCol);
            _mpb.SetColor("_Color", baseCol);
            _mr.SetPropertyBlock(_mpb);
        }

        // ───────── Спотыкание котов и игроков о лежащий на полу кабель! ─────────

        /// <summary>Проверяет, наступил ли кот/игрок на лежащий на полу кабель; толкает узлы кабеля от ноги и возвращает true при спотыкании.</summary>
        public static bool TryTripWalker(Vector3 footPos, Vector3 moveDir, float footRadius, out Vector3 cableHitPos)
        {
            cableHitPos = footPos;
            moveDir.y = 0f;
            if (moveDir.sqrMagnitude < 0.01f) return false;
            moveDir.Normalize();
            float rSq = (footRadius + 0.12f) * (footRadius + 0.12f);

            for (int c = 0; c < s_all.Count; c++)
            {
                CCGroundCable cab = s_all[c];
                if (cab == null || !cab._initialized || cab._pts == null || !cab._connectedA.Value) continue;
                for (int i = 3; i < Segs - 2; i += 2)
                {
                    Vector3 p = cab._pts[i];
                    if (Mathf.Abs(p.y - footPos.y) > 0.28f) continue;
                    float dx = p.x - footPos.x, dz = p.z - footPos.z;
                    if (dx * dx + dz * dz > rSq) continue;

                    // Живая реакция кабеля на ногу: толкаем 3 ближайших узла вперёд и чуть вверх!
                    Vector3 kick = moveDir * 0.18f + Vector3.up * 0.08f;
                    cab._pts[i] += kick;
                    if (i > 1) cab._pts[i - 1] += kick * 0.55f;
                    if (i < Segs - 1) cab._pts[i + 1] += kick * 0.55f;
                    cableHitPos = p;
                    return true;
                }
            }
            return false;
        }

        private void ResetChain(Vector3 a, Vector3 b)
        {
            for (int i = 0; i <= Segs; i++)
            {
                float t = i / (float)Segs;
                Vector3 p = Vector3.Lerp(a, b, t);
                if (i > 0 && i < Segs && TryFloorY(p, 2.5f, out float fy))
                    p.y = fy + CableRadius;
                _pts[i] = p;
                _prev[i] = p;
            }
        }

        private bool TryFloorY(Vector3 p, float down, out float y)
        {
            y = p.y;
            int n = Physics.RaycastNonAlloc(new Vector3(p.x, p.y + 0.45f, p.z), Vector3.down, _hits, down + 0.45f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            bool ok = false;
            for (int i = 0; i < n; i++)
            {
                Collider col = _hits[i].collider;
                if (col == null) continue;
                Transform t = col.transform;
                if (NodeA != null && t.IsChildOf(NodeA.transform)) continue;
                if (NodeB != null && t.IsChildOf(NodeB.transform)) continue;
                if (t.GetComponentInParent<CatCooks.Crews.CCCrewCat>() != null) continue;
                if (_hits[i].normal.y < 0.55f) continue;
                if (_hits[i].distance < best) { best = _hits[i].distance; y = _hits[i].point.y; ok = true; }
            }
            return ok;
        }

        // ───────── 3D-меш трубки с тенью (0 GC) ─────────

        private void BuildMesh()
        {
            EnsureMaterials();
            _pts = new Vector3[Segs + 1];
            _prev = new Vector3[Segs + 1];
            int vc = (Segs + 1) * Sides;
            _verts = new Vector3[vc];
            _norms = new Vector3[vc];
            var tris = new int[Segs * Sides * 6];
            int ti = 0;
            for (int s = 0; s < Segs; s++)
            {
                for (int k = 0; k < Sides; k++)
                {
                    int a = s * Sides + k;
                    int b = s * Sides + (k + 1) % Sides;
                    int c = a + Sides;
                    int d = b + Sides;
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = c;
                    tris[ti++] = b; tris[ti++] = d; tris[ti++] = c;
                }
            }
            _mesh = new Mesh { name = "CCGroundCableMesh" };
            _mesh.MarkDynamic();
            _mesh.vertices = _verts;
            _mesh.normals = _norms;
            _mesh.triangles = tris;
            var mf = gameObject.GetComponent<MeshFilter>();
            if (mf == null) mf = gameObject.AddComponent<MeshFilter>();
            mf.sharedMesh = _mesh;
            _mr = gameObject.GetComponent<MeshRenderer>();
            if (_mr == null) _mr = gameObject.AddComponent<MeshRenderer>();
            _mr.sharedMaterial = s_cableMat;
            _mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            _mpb = new MaterialPropertyBlock();
        }

        private void BuildPlugs()
        {
            EnsureMaterials();
            _plugA = CreatePlug("PlugA");
            _plugB = CreatePlug("PlugB");
        }

        private Transform CreatePlug(string n)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            g.name = n;
            Collider c = g.GetComponent<Collider>();
            if (c != null) Destroy(c);
            g.transform.SetParent(transform, false);
            g.transform.localScale = new Vector3(0.085f, 0.08f, 0.085f);
            Renderer r = g.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = s_plugMat;
            g.SetActive(false);
            return g.transform;
        }

        private void UpdateTubeMesh()
        {
            Transform tr = transform;
            Vector3 prevN = Vector3.up;
            for (int s = 0; s <= Segs; s++)
            {
                Vector3 tan = s == 0 ? _pts[1] - _pts[0] : (s == Segs ? _pts[Segs] - _pts[Segs - 1] : _pts[s + 1] - _pts[s - 1]);
                if (tan.sqrMagnitude < 1e-6f) tan = Vector3.forward;
                tan.Normalize();
                Vector3 nrm = prevN - tan * Vector3.Dot(prevN, tan);
                if (nrm.sqrMagnitude < 1e-4f) nrm = Vector3.Cross(tan, Mathf.Abs(tan.y) < 0.9f ? Vector3.up : Vector3.right);
                nrm.Normalize();
                prevN = nrm;
                Vector3 bin = Vector3.Cross(tan, nrm);
                Vector3 centerLocal = tr.InverseTransformPoint(_pts[s]);

                for (int k = 0; k < Sides; k++)
                {
                    float ang = k * (Mathf.PI * 2f / Sides);
                    Vector3 worldOff = nrm * Mathf.Cos(ang) + bin * Mathf.Sin(ang);
                    Vector3 localOff = tr.InverseTransformDirection(worldOff);
                    int idx = s * Sides + k;
                    _verts[idx] = centerLocal + localOff * CableRadius;
                    _norms[idx] = localOff;
                }
            }
            _mesh.vertices = _verts;
            _mesh.normals = _norms;
            _mesh.RecalculateBounds();
        }

        private static void EnsureMaterials()
        {
            if (s_cableMat != null) return;
            Shader sh = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            s_cableMat = new Material(sh) { color = new Color(0.15f, 0.16f, 0.19f) };
            s_plugMat = new Material(sh) { color = new Color(0.95f, 0.72f, 0.10f) };
        }
    }
}
