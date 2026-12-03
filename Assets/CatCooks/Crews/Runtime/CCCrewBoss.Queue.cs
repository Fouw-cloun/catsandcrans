using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// v140. ОЧЕРЕДЬ КРАНА. Любая бригада заказывает у своего крана операцию — кран берёт заказы строго по очереди:
    ///  • «подай деталь» — монтажники заняли места у стыка → кран везёт деталь и ждёт «майна» (заказ закрыт, когда крюк отцепили);
    ///  • «привези груз» — каменщикам кирпич / раствор в кучу у стены (закрыт, когда кран выгрузил и вернулся).
    /// Пока бригада монтирует/кладёт, кран выполняет следующий заказ; новые заказы встают в конец.
    /// Видно на панели F9 (очередь каждого крана).
    /// </summary>
    public sealed partial class CCCrewBoss
    {
        private enum ReqKind : byte { Install, Deliver }

        private sealed class CraneReq
        {
            public ReqKind Kind;
            public CCWorkCrane Crane;
            public string Who;
            public Job Job;                                     // «подай деталь»
            public CCMaterialStock To; public int Units;        // «привези груз»
            public bool Running, Done, Failed;
            public float Queued, Started;
        }

        private readonly Dictionary<CCWorkCrane, List<CraneReq>> _cq = new Dictionary<CCWorkCrane, List<CraneReq>>();
        private readonly Dictionary<CCWorkCrane, CraneReq> _cRun = new Dictionary<CCWorkCrane, CraneReq>();

        private static bool Pending(CraneReq r) => r != null && !r.Done && !r.Failed;

        private List<CraneReq> QueueOf(CCWorkCrane cr)
        {
            if (!_cq.TryGetValue(cr, out List<CraneReq> l)) _cq[cr] = l = new List<CraneReq>();
            return l;
        }

        /// <summary>Поставить заказ в конец очереди крана.</summary>
        private CraneReq Enqueue(CCWorkCrane cr, CraneReq r)
        {
            if (cr == null || r == null) return null;
            r.Crane = cr; r.Queued = Time.time;
            QueueOf(cr).Add(r);
            if (Log) Debug.Log($"[Кран] «{cr.name}»: в очередь — {r.Who} (в очереди {QueueOf(cr).Count})", this);
            return r;
        }

        /// <summary>Снять заказ (задание отменено): из очереди — сразу; уже выполняемый доделает сам кран/отмена задания.</summary>
        private void CancelReq(CraneReq r)
        {
            if (r == null || r.Done || r.Failed) return;
            if (r.Crane != null && _cq.TryGetValue(r.Crane, out List<CraneReq> l)) l.Remove(r);
            if (!r.Running) r.Failed = true;
        }

        /// <summary>Раз в тик: закрыть выполненный заказ каждого крана и взять следующий из очереди.</summary>
        private void PumpCranes(float now)
        {
            foreach (CCWorkCrane cr in CCWorkCrane.All)
            {
                if (cr == null || !cr.IsServerInitialized) continue;
                if (_cRun.TryGetValue(cr, out CraneReq run))
                {
                    if (cr.Busy) continue;                                                       // ещё возит / ждёт отцепки
                    run.Running = false; run.Done = true;
                    _cRun.Remove(cr);
                }
                if (cr.Busy) continue;                                                           // кран занят чем-то вне очереди
                List<CraneReq> q = QueueOf(cr);
                while (q.Count > 0)
                {
                    CraneReq r = q[0];
                    q.RemoveAt(0);
                    if (StartReq(cr, r, now)) { _cRun[cr] = r; break; }
                }
            }
            SyncTickets();                                                                       // v150
        }

        private bool StartReq(CCWorkCrane cr, CraneReq r, float now)
        {
            if (r == null || r.Done || r.Failed) return false;
            if (r.Kind == ReqKind.Install)
            {
                Job j = r.Job;
                if (j == null || !_jobs.Contains(j) || j.Begun || j.Piece < 0 || j.Site == null) { r.Failed = true; return false; }
                if (!cr.ServerBeginInstall(j.Site, j.Piece)) { r.Failed = true; j.Req = null; j.ReqAt = now; return false; }   // задание закажет снова
                j.Begun = true;
            }
            else
            {
                if (r.To == null || !cr.ServerBeginDeliver(r.To, r.Units)) { r.Failed = true; return false; }
            }
            r.Running = true; r.Started = now;
            if (Log) Debug.Log($"[Кран] «{cr.name}»: выполняет — {r.Who} (ждал {now - r.Queued:0} с)", this);
            return true;
        }

        // ───────── v150: заказы крана от других бригад (сантехники, бетонщики…) ─────────

        /// <summary>Прораб сцены (один на сцену).</summary>
        public static CCCrewBoss Instance { get; private set; }

        /// <summary>Грузы, поддоны которых режим «только монтаж» не опустошает: их возит кран другим бригадам (например, трубы сантехникам).
        /// Бригада добавляет свой груз в Awake.</summary>
        public static readonly HashSet<CCCargo> KeepCargo = new HashSet<CCCargo>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetTeamStatics() { Instance = null; KeepCargo.Clear(); }

        /// <summary>Заказ крану от бригады вне прораба. Смотреть Done / Failed (обновляется очередью крана).</summary>
        public sealed class CraneTicket
        {
            public string Who;
            public CCWorkCrane Crane;
            public CCMaterialStock To;
            public bool Running, Done, Failed;
            public float Ordered;
            public bool Pending => !Done && !Failed;
        }

        private readonly List<KeyValuePair<CraneReq, CraneTicket>> _tickets = new List<KeyValuePair<CraneReq, CraneTicket>>();

        /// <summary>Есть ли кран, который довезёт этот груз в эту кучу (поддон такого груза у крана и куча в его вылете).</summary>
        public static CCWorkCrane CraneFor(CCCargo c, Vector3 at, CCWorkCrane prefer = null)
        {
            if (prefer != null && prefer.CanDeliver(c, at)) return prefer;
            foreach (CCWorkCrane x in CCWorkCrane.All) if (x != null && x.CanDeliver(c, at)) return x;
            return null;
        }

        /// <summary>v150: заказать крану привезти units единиц в кучу to (в общую очередь крана). null — некому везти.</summary>
        public CraneTicket OrderDelivery(CCMaterialStock to, int units, string who, CCWorkCrane prefer = null)
        {
            if (to == null || !Server || !to.IsServerInitialized) return null;
            CCWorkCrane cr = CraneFor(to.Cargo, to.transform.position, prefer);
            if (cr == null) return null;
            CraneReq r = Enqueue(cr, new CraneReq { Kind = ReqKind.Deliver, To = to, Units = Mathf.Max(1, units), Who = who });
            if (r == null) return null;
            var t = new CraneTicket { Who = who, Crane = cr, To = to, Ordered = Time.time };
            _tickets.Add(new KeyValuePair<CraneReq, CraneTicket>(r, t));
            return t;
        }

        /// <summary>v150: снять заказ (бригада передумала / сбросилась).</summary>
        public void CancelTicket(CraneTicket t)
        {
            if (t == null) return;
            for (int i = _tickets.Count - 1; i >= 0; i--)
            {
                if (_tickets[i].Value != t) continue;
                CancelReq(_tickets[i].Key);
                if (!_tickets[i].Key.Running) { t.Failed = true; _tickets.RemoveAt(i); }
            }
        }

        private void SyncTickets()
        {
            for (int i = _tickets.Count - 1; i >= 0; i--)
            {
                CraneReq r = _tickets[i].Key; CraneTicket t = _tickets[i].Value;
                t.Running = r.Running; t.Done = r.Done; t.Failed = r.Failed;
                if (r.Done || r.Failed) _tickets.RemoveAt(i);
            }
        }

        /// <summary>Строка для панели F9: что кран делает и кто в очереди.</summary>
        private string QueueText(CCWorkCrane cr)
        {
            var sb = new System.Text.StringBuilder();
            if (_cRun.TryGetValue(cr, out CraneReq run)) sb.Append("      ▶ сейчас: ").Append(run.Who).Append('\n');
            if (_cq.TryGetValue(cr, out List<CraneReq> l))
                for (int i = 0; i < l.Count && i < 5; i++) sb.Append("      ").Append(i + 1).Append(". ").Append(l[i].Who).Append('\n');
            return sb.ToString();
        }
    }
}
