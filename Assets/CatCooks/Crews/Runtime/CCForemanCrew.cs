using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// v183. ДВА БРИГАДИРА / ПРОРАБА С ЧЕРТЕЖАМИ (2 кота):
    ///  • Бесконечно обходят все рабочие зоны стройки (монтажники, растворщики, монолитчики, бетононасос, электрики, сантехники, уборщики),
    ///    держа в лапах развёрнутый синий чертёж (blueprint), сверяют углы рулеткой, кивают и показывают лапой на конструкции;
    ///  • Периодически сходятся вдвоём на совещание — поспорить над чертежами и сверить план, а затем снова расходятся по участкам!
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCForemanCrew : NetworkBehaviour
    {
        [System.Serializable]
        public sealed class InspectPoint
        {
            public string ZoneLabel;
            public Vector3 StandPos;
            public Vector3 LookAtPos;
        }

        [Header("Два бригадира с чертежами")]
        public CCCrewCat ForemanA;
        public CCCrewCat ForemanB;

        [Header("Точки обхода и сверки чертежей")]
        public List<InspectPoint> Points = new List<InspectPoint>();
        public Vector3 MeetingSpot = new Vector3(2574.0f, 165.89f, 2056.0f);

        private sealed class ForemanState
        {
            public CCCrewCat Cat;
            public int Step; // 0=pick, 1=walk, 2=checkPlan, 3=measureOrPoint
            public int PointIdx;
            public int StopsDone;
            public float Until, PhaseStart;
        }

        private readonly SyncVar<bool> _planOpenA = new SyncVar<bool>(true);
        private readonly SyncVar<bool> _planOpenB = new SyncVar<bool>(true);

        private readonly ForemanState[] _states = new ForemanState[2];
        private bool _meetingActive;
        private float _meetingUntil, _meetingStart;

        private Transform _blueprintVisA, _blueprintVisB;
        private static Material s_bluePaperMat, s_whiteLineMat, s_tubeMat;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_bluePaperMat = s_whiteLineMat = s_tubeMat = null;
        }

        private void Awake()
        {
            BuildBlueprintVisuals();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            SetupForeman(ForemanA);
            SetupForeman(ForemanB);
            _states[0] = new ForemanState { Cat = ForemanA, PointIdx = 0, Step = 0 };
            _states[1] = new ForemanState { Cat = ForemanB, PointIdx = Mathf.Max(0, Points.Count / 2), Step = 0 };
            _meetingActive = false;
        }

        private static void SetupForeman(CCCrewCat c)
        {
            if (c == null) return;
            c.ServerSetBrigade(0);
            c.ServerSetRank(3); // ранг прораба (белая каска / высокий приоритет уступки дороги!)
            c.BigTool = CCTool.Tape;
            c.Kit = (1 << (int)CCTool.Tape);
        }

        private void Update()
        {
            if (IsServerInitialized) ServerTick(Time.time);
            UpdateBlueprintPose(Time.time);
        }

        private void ServerTick(float now)
        {
            if (Points.Count == 0) return;

            // Раз в 4 остановки оба бригадира сходятся в центре площадки сверить чертежи вдвоём!
            if (!_meetingActive && _states[0].StopsDone >= 4 && _states[1].StopsDone >= 4)
            {
                _meetingActive = true;
                _meetingStart = now;
                _meetingUntil = 0f;
                Vector3 m = SnapNav(MeetingSpot);
                if (ForemanA != null) { ForemanA.GoTo(SnapNav(m + new Vector3(-0.95f, 0f, 0f))); ForemanA.ServerSetTool(CCTool.None); ForemanA.ServerSetActivity(CCCrewActivity.Walk); ForemanA.Status = "идёт на планёрку сверить чертежи с коллегой"; }
                if (ForemanB != null) { ForemanB.GoTo(SnapNav(m + new Vector3(0.95f, 0f, 0f))); ForemanB.ServerSetTool(CCTool.None); ForemanB.ServerSetActivity(CCCrewActivity.Walk); ForemanB.Status = "идёт на планёрку обсудить стройку"; }
            }

            if (_meetingActive)
            {
                StepMeeting(now);
                return;
            }

            StepOneForeman(_states[0], 0, now);
            StepOneForeman(_states[1], 1, now);
        }

        private void StepMeeting(float now)
        {
            if (_meetingUntil <= 0f)
            {
                bool aOk = ForemanA == null || ForemanA.Arrived || ForemanA.LostPath;
                bool bOk = ForemanB == null || ForemanB.Arrived || ForemanB.LostPath;
                if ((!aOk || !bOk) && now - _meetingStart < 18f) return;

                if (ForemanA != null)
                {
                    ForemanA.Stop();
                    if (ForemanB != null) ForemanA.FaceTo(ForemanB.Position);
                    ForemanA.ServerSetActivity(CCCrewActivity.Talk);
                    ForemanA.Status = "спорит с бригадиром: «По чертежу стена левее!»";
                }
                if (ForemanB != null)
                {
                    ForemanB.Stop();
                    if (ForemanA != null) ForemanB.FaceTo(ForemanA.Position);
                    ForemanB.ServerSetActivity(CCCrewActivity.Plan);
                    ForemanB.Status = "сверяет план: «Нет, по проекту всё ровно!»";
                }
                _planOpenA.Value = true;
                _planOpenB.Value = true;
                _meetingUntil = now + 7.5f;
                return;
            }

            if (now >= _meetingUntil)
            {
                _meetingActive = false;
                _states[0].StopsDone = 0; _states[0].Step = 0;
                _states[1].StopsDone = 0; _states[1].Step = 0;
            }
        }

        private void StepOneForeman(ForemanState st, int idx, float now)
        {
            CCCrewCat c = st.Cat;
            if (c == null || c.Busy) return;

            switch (st.Step)
            {
                case 0:
                {
                    int next = (st.PointIdx + 1 + Random.Range(0, 2)) % Points.Count;
                    if (_states[1 - idx] != null && next == _states[1 - idx].PointIdx)
                        next = (next + 1) % Points.Count;
                    st.PointIdx = next;
                    InspectPoint pt = Points[next];
                    c.ServerSetTool(CCTool.None);
                    c.GoTo(SnapNav(pt.StandPos));
                    c.ServerSetActivity(CCCrewActivity.Walk);
                    c.Status = $"идёт с чертежом проверить «{pt.ZoneLabel}»";
                    if (idx == 0) _planOpenA.Value = true; else _planOpenB.Value = true;
                    st.PhaseStart = now;
                    st.Step = 1;
                    break;
                }

                case 1:
                    if (!c.Arrived && !c.LostPath && now - st.PhaseStart < 22f) return;
                    c.Stop();
                    InspectPoint cur = Points[st.PointIdx];
                    c.FaceTo(cur.LookAtPos);
                    c.ServerSetTool(CCTool.None);
                    c.ServerSetActivity(CCCrewActivity.Plan);
                    c.Status = $"сверяет «{cur.ZoneLabel}» с чертежом";
                    if (idx == 0) _planOpenA.Value = true; else _planOpenB.Value = true;
                    st.Until = now + 4.8f;
                    st.Step = 2;
                    break;

                case 2:
                    if (now < st.Until) return;
                    InspectPoint p2 = Points[st.PointIdx];
                    c.FaceTo(p2.LookAtPos);
                    bool doMeasure = ((st.PointIdx + idx) % 2) == 0;
                    if (doMeasure)
                    {
                        c.ServerSetTool(CCTool.Tape);
                        c.ServerSetActivity(CCCrewActivity.Measure);
                        c.Status = $"промеряет рулеткой «{p2.ZoneLabel}»";
                    }
                    else
                    {
                        c.ServerSetTool(CCTool.None);
                        c.ServerSetActivity(CCCrewActivity.Point);
                        c.Status = $"показывает на чертёж: «{p2.ZoneLabel} — ровнее!»";
                    }
                    st.Until = now + 3.6f;
                    st.Step = 3;
                    break;

                case 3:
                    if (now < st.Until) return;
                    c.ServerSetTool(CCTool.None);
                    st.StopsDone++;
                    st.Step = 0;
                    break;
            }
        }

        // ───────── Наглядный развёрнутый синий чертёж в лапах бригадиров ─────────

        private void BuildBlueprintVisuals()
        {
            if (s_bluePaperMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                s_bluePaperMat = new Material(sh) { color = new Color(0.16f, 0.42f, 0.78f) };
                s_whiteLineMat = new Material(sh) { color = new Color(0.92f, 0.96f, 1.0f) };
                s_tubeMat = new Material(sh) { color = new Color(0.90f, 0.85f, 0.72f) };
            }
            _blueprintVisA = CreateBlueprintSheet("Blueprint_ForemanA");
            _blueprintVisB = CreateBlueprintSheet("Blueprint_ForemanB");
        }

        private Transform CreateBlueprintSheet(string name)
        {
            Transform root = new GameObject(name).transform;
            root.SetParent(transform, false);

            // Развёрнутый синий лист чертежа
            MakePart(root, "Sheet", PrimitiveType.Cube, Vector3.zero, new Vector3(0.68f, 0.018f, 0.48f), s_bluePaperMat);
            // Белые чертёжные линии плана на листе
            MakePart(root, "Line1", PrimitiveType.Cube, new Vector3(0f, 0.012f, 0.14f), new Vector3(0.54f, 0.006f, 0.025f), s_whiteLineMat);
            MakePart(root, "Line2", PrimitiveType.Cube, new Vector3(0f, 0.012f, -0.12f), new Vector3(0.54f, 0.006f, 0.025f), s_whiteLineMat);
            MakePart(root, "Line3", PrimitiveType.Cube, new Vector3(-0.18f, 0.012f, 0.01f), new Vector3(0.025f, 0.006f, 0.28f), s_whiteLineMat);
            MakePart(root, "Line4", PrimitiveType.Cube, new Vector3(0.16f, 0.012f, 0.01f), new Vector3(0.025f, 0.006f, 0.28f), s_whiteLineMat);
            // Боковые скрученные валики-края рулона
            Transform rL = MakePart(root, "RollL", PrimitiveType.Cylinder, new Vector3(-0.35f, 0f, 0f), new Vector3(0.07f, 0.25f, 0.07f), s_tubeMat);
            rL.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Transform rR = MakePart(root, "RollR", PrimitiveType.Cylinder, new Vector3(0.35f, 0f, 0f), new Vector3(0.07f, 0.25f, 0.07f), s_tubeMat);
            rR.localRotation = Quaternion.Euler(90f, 0f, 0f);

            return root;
        }

        private static Transform MakePart(Transform p, string n, PrimitiveType pt, Vector3 lp, Vector3 sc, Material m)
        {
            GameObject g = GameObject.CreatePrimitive(pt);
            g.name = n;
            Collider c = g.GetComponent<Collider>(); if (c != null) Destroy(c);
            g.transform.SetParent(p, false);
            g.transform.localPosition = lp;
            g.transform.localScale = sc;
            Renderer r = g.GetComponent<Renderer>(); if (r != null) r.sharedMaterial = m;
            return g.transform;
        }

        private void UpdateBlueprintPose(float now)
        {
            PoseSheet(_blueprintVisA, ForemanA, _planOpenA.Value, now);
            PoseSheet(_blueprintVisB, ForemanB, _planOpenB.Value, now + 1.7f);
        }

        private static void PoseSheet(Transform sheet, CCCrewCat cat, bool open, float now)
        {
            if (sheet == null) return;
            bool show = cat != null && open;
            sheet.gameObject.SetActive(show);
            if (!show) return;
            float bob = Mathf.Sin(now * 3.8f) * 0.03f;
            float tilt = cat.Moving ? 22f : 42f;
            sheet.position = cat.transform.TransformPoint(new Vector3(0f, 0.98f + bob, 0.48f));
            sheet.rotation = cat.transform.rotation * Quaternion.Euler(tilt, 0f, Mathf.Sin(now * 2.2f) * 4f);
        }

        private static Vector3 SnapNav(Vector3 p)
        {
            float fl = CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : p.y;
            if (NavMesh.SamplePosition(new Vector3(p.x, fl + 0.2f, p.z), out NavMeshHit nh, 2.5f, NavMesh.AllAreas) &&
                Mathf.Abs(nh.position.y - fl) <= 1.0f)
                return nh.position;
            return NavMesh.SamplePosition(p, out nh, 4.0f, NavMesh.AllAreas) ? nh.position : p;
        }
    }
}
