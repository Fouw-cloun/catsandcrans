using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// v140. КАМЕНЩИКИ: кирпичные стены из чертежа дома (стены-призраки «Кирпич» в карте дома).
    /// Бригада из 4: [0] и [1] — кладут (раствор мастерком → кирпич → осадить → иногда уровень), [2] — носит раствор вёдрами
    /// из банки, [3] — подаёт кирпичи с поддона по два. Кран по заказу (очередь крана) привозит поддоны кирпича и банки раствора
    /// в кучи прямо у стены (кучи ставятся у стены, пока пустые).
    /// Стена растёт по рядам у всех; выложили — деталь построена. Кладка — после каркаса этажа (и плиты своей клетки).
    /// </summary>
    public sealed partial class CCCrewBoss
    {
        [Header("v140: каменщики")]
        [Tooltip("Сколько кирпичей (циклов «раствор — кирпич — осадить») на одну стену")]
        [Min(4)] public int BricksPerWall = 36;
        [Tooltip("Кирпичей в одной единице кучи (поддон)")]
        [Min(1)] public int BricksPerPallet = 12;
        [Tooltip("Порций раствора в одной единице кучи (банка)")]
        [Min(1)] public int MortarPerTub = 8;
        [Tooltip("v150: сколько секунд каменщики ждут леса (бригада лесов, меню 15), потом кладут верх с пола")]
        [Min(10f)] public float ScaffoldWait = 150f;

        private bool HasMasons
        {
            get { foreach (CCBrigade b in Brigades) if (b != null && b.Role == CCCrewRole.Masons) return true; return false; }
        }

        private sealed class MasonWork
        {
            public CCHouseBuild Site; public int Piece = -1; public int Laid, LastLaid = -1;
            public Vector3 E, Dir, Along, LA, LB, Tub, Pal; public float Floor;
            public int PalLeft, TubLeft;                         // начатый поддон (кирпичей) и банка (порций)
            public readonly int[] Bricks = new int[2], Mortar = new int[2];
            public readonly int[] Carry = new int[4], Ph = new int[4], To = new int[4];
            public readonly Routine[] R = new Routine[4];
            public CraneReq ReqB, ReqM; public float NextOrder, NoWallLog;
            public bool Scaff, ScaffNeed, NoScaff; public float ScaffSince;       // v150: леса для верха стены
        }

        private readonly Dictionary<CCBrigade, MasonWork> _mw = new Dictionary<CCBrigade, MasonWork>();

        private void AssignMasons(CCBrigade b, float now)
        {
            CCHouseBuild site = b.Site;
            if (site == null || !site.IsServerInitialized || !site.Arena.Ok || b.Cats.Count < 4)
            { foreach (CCCrewCat c in b.Cats) if (c != null && c.IsServerInitialized) Smoke(b, c, now); return; }
            if (b.BrickPile != null) b.BrickPile.Keep = true;
            if (b.MortarPile != null) b.MortarPile.Keep = true;
            if (!_mw.TryGetValue(b, out MasonWork w)) _mw[b] = w = new MasonWork();
            if (w.Piece >= 0 && (w.Site != site || w.Piece >= site.Pieces.Count || site.Pieces[w.Piece].Built))
            {
                if (w.Scaff) { CCScaffoldCrew old = CCScaffoldCrew.Active; if (old != null) old.Release(w.Piece); }   // v150: леса той стены — разобрать
                w.Piece = -1; w.Scaff = false;
            }
            if (w.Piece < 0 && !PickWall(b, w, now))
            {
                foreach (CCCrewCat c in b.Cats) if (c != null && c.IsServerInitialized) { c.ServerSetRank(2); Smoke(b, c, now); }
                if (now >= w.NoWallLog) { w.NoWallLog = now + 60f; if (Log) Debug.Log($"[Каменщики] {b.Name}: кладки пока нет (нет кирпичных стен-призраков, готовых к кладке: нужен каркас этажа и плита клетки)", this); }
                return;
            }
            if (now >= w.NextOrder) { w.NextOrder = now + 2f; OrderMaterials(b, w, now); }
            for (int i = 0; i < 4; i++)
            {
                CCCrewCat c = b.Cats[i];
                if (c == null || !c.IsServerInitialized) continue;
                c.ServerSetRank(1);
                if (!RunRoutine(c, w.R[i], w.Floor, now)) continue;
                ApplyMasonPhase(b, w, i, c);
                w.R[i] = NextMasonRoutine(b, w, i, c);
            }
            if (w.Laid >= BricksPerWall) FinishWall(b, w);
            else if (w.Laid != w.LastLaid) { w.LastLaid = w.Laid; site.ServerWallProgress(w.Piece, w.Laid / (float)BricksPerWall); }
        }

        /// <summary>Кладка этого этажа разрешена: каркас этажа уже готов (или этаж ниже текущего этажа монтажа).</summary>
        private bool MasonLevelOk(CCHouseBuild site, CCHouseBuild.Piece p)
        {
            if (!_level.TryGetValue(site, out LevelInfo lv) || lv.Y == int.MaxValue) return true;
            return p.Cell.y < lv.Y || (p.Cell.y == lv.Y && lv.FrameDone);
        }

        private static Vector3 SnapStand(Vector3 p, float fl)
        {
            if (NavMesh.SamplePosition(new Vector3(p.x, fl + 0.1f, p.z), out NavMeshHit h, 1.5f, NavMesh.AllAreas) && Mathf.Abs(h.position.y - fl) < 0.6f) return h.position;
            return new Vector3(p.x, fl, p.z);
        }

        /// <summary>Взять ближайшую кирпичную стену, готовую к кладке (на полу котов), и поставить у неё кучи.</summary>
        private bool PickWall(CCBrigade b, MasonWork w, float now)
        {
            CCHouseBuild site = b.Site;
            int F = site.Arena.Floor;
            Vector3 from = b.MortarPile != null && b.MortarPile.Placed && !b.MortarPile.Idle ? b.MortarPile.transform.position
                         : b.RestPoint != null ? b.RestPoint.position : b.Cats[0].Position;
            int best = -1; float bd = float.MaxValue;
            for (int i = 0; i < site.Pieces.Count; i++)
            {
                CCHouseBuild.Piece p = site.Pieces[i];
                if (p.Built || p.Stage != CCPieceStage.Walls || p.Part != CCPartKind.WallBrick || p.Cell.y != F || p.Side < 0 || p.Side > 3) continue;
                if (!site.Ready(i) || site.Claimed(i) || !MasonLevelOk(site, p)) continue;
                Vector3 d = p.Bounds.center - from; d.y = 0f;
                if (d.sqrMagnitude < bd) { bd = d.sqrMagnitude; best = i; }
            }
            if (best < 0 || !site.ServerClaim(best, b)) return false;
            CCHouseBuild.Piece wp = site.Pieces[best];
            w.Site = site; w.Piece = best; w.Laid = 0; w.LastLaid = -1;
            float half = site.HalfPitch;
            w.Floor = StandFloor(site, wp.Cell);
            w.Dir = site.SideDir(wp.Side); w.Along = site.SideDir(wp.Side < 2 ? 2 : 0);
            Vector3 cc = site.CellFloor(wp.Cell);
            w.E = AtY(cc + w.Dir * half, w.Floor);
            w.LA = SnapStand(w.E - w.Dir * 0.85f + w.Along * half * 0.35f, w.Floor);
            w.LB = SnapStand(w.E - w.Dir * 0.85f - w.Along * half * 0.35f, w.Floor);
            w.Tub = SnapStand(w.E - w.Dir * 3.2f - w.Along * 1.4f, w.Floor);
            w.Pal = SnapStand(w.E - w.Dir * 3.2f + w.Along * 1.8f, w.Floor);
            // кучи — к этой стене (только пустые: с остатком стоят, где стоят — его докладывают)
            if (b.MortarPile != null && b.MortarPile.Idle) b.MortarPile.ServerPlace(w.Tub, CCCargo.Mortar, 2);
            if (b.BrickPile != null && b.BrickPile.Idle) b.BrickPile.ServerPlace(w.Pal, CCCargo.Brick, 3);
            if (b.MortarPile != null && b.MortarPile.Placed) w.Tub = b.MortarPile.transform.position;
            if (b.BrickPile != null && b.BrickPile.Placed) w.Pal = b.BrickPile.transform.position;
            // v150: леса для верхней половины — заявка бригаде лесов (если она есть)
            w.Scaff = false; w.ScaffNeed = false; w.NoScaff = false;
            CCScaffoldCrew sc = CCScaffoldCrew.Active;
            if (sc != null)
            {
                sc.Ask(best, AtY(w.E - w.Dir * 0.85f, w.Floor), -w.Dir, half * 2f - 0.6f, w.Floor);
                w.Scaff = true;
            }
            Debug.Log($"[Каменщики] {b.Name}: кладут {wp.Label} — заказывают крану кирпич и раствор к стене" + (w.Scaff ? ", лесам — леса" : ""), this);
            return true;
        }

        private CCWorkCrane MasonCrane(CCBrigade b, CCCargo c, Vector3 at)
        {
            if (b.Crane != null && b.Crane.CanDeliver(c, at)) return b.Crane;
            foreach (CCWorkCrane cr in CCWorkCrane.All) if (cr != null && cr.CanDeliver(c, at)) return cr;
            return null;
        }

        /// <summary>Заказать крану ровно столько, сколько не хватает на эту стену (с учётом того, что уже лежит, несут и едет).</summary>
        private void OrderMaterials(CCBrigade b, MasonWork w, float now)
        {
            int left = BricksPerWall - w.Laid;
            if (b.BrickPile != null && !Pending(w.ReqB))
            {
                int have = w.Bricks[0] + w.Bricks[1] + w.Carry[3] + w.PalLeft + (b.BrickPile.Count + b.BrickPile.Incoming) * BricksPerPallet;
                if (have < left)
                {
                    CCWorkCrane cr = MasonCrane(b, CCCargo.Brick, b.BrickPile.transform.position);
                    int units = Mathf.Clamp(Mathf.CeilToInt((left - have) / (float)BricksPerPallet), 1, 3);
                    if (cr != null) w.ReqB = Enqueue(cr, new CraneReq { Kind = ReqKind.Deliver, To = b.BrickPile, Units = units, Who = b.Name + ": кирпич ×" + units + " к стене" });
                    else if (Log) Debug.Log($"[Каменщики] {b.Name}: ни один кран не может привезти кирпич к стене (нет поддона кирпича или не достаёт)", this);
                }
            }
            if (b.MortarPile != null && !Pending(w.ReqM))
            {
                int have = w.Mortar[0] + w.Mortar[1] + w.Carry[2] + w.TubLeft + (b.MortarPile.Count + b.MortarPile.Incoming) * MortarPerTub;
                if (have < left)
                {
                    CCWorkCrane cr = MasonCrane(b, CCCargo.Mortar, b.MortarPile.transform.position);
                    int units = Mathf.Clamp(Mathf.CeilToInt((left - have) / (float)MortarPerTub), 1, 2);
                    if (cr != null) w.ReqM = Enqueue(cr, new CraneReq { Kind = ReqKind.Deliver, To = b.MortarPile, Units = units, Who = b.Name + ": раствор ×" + units + " к стене" });
                    else if (Log) Debug.Log($"[Каменщики] {b.Name}: ни один кран не может привезти раствор (нет поддона раствора — меню 13 — или не достаёт)", this);
                }
            }
        }

        /// <summary>Взять из кучи одну единицу (поддон кирпича / банку раствора).</summary>
        private static bool TakeUnit(CCMaterialStock s)
        {
            if (s == null || !s.IsServerInitialized || s.Available <= 0) return false;
            if (!s.ServerReserveTake()) return false;
            if (!s.ServerTake()) { s.ServerCancelTake(); return false; }
            return true;
        }

        /// <summary>Сценарий кота кончился — применить, что он сделал (уложил кирпич, набрал раствор, отдал вёдра…).</summary>
        private void ApplyMasonPhase(CCBrigade b, MasonWork w, int i, CCCrewCat c)
        {
            int ph = w.Ph[i]; w.Ph[i] = 0;
            if (ph == 0) return;
            if (i < 2)
            {
                if (ph == 1 && w.Bricks[i] > 0 && w.Mortar[i] > 0) { w.Bricks[i]--; w.Mortar[i]--; w.Laid++; }
                return;
            }
            bool mortar = i == 2;
            if (ph == 1)                                                                            // набрал у кучи
            {
                int per = mortar ? 4 : 2;
                if (mortar) { if (w.TubLeft <= 0 && TakeUnit(b.MortarPile)) w.TubLeft += MortarPerTub; int g = Mathf.Min(per, w.TubLeft); w.TubLeft -= g; w.Carry[i] = g; }
                else { if (w.PalLeft <= 0 && TakeUnit(b.BrickPile)) w.PalLeft += BricksPerPallet; int g = Mathf.Min(per, w.PalLeft); w.PalLeft -= g; w.Carry[i] = g; }
                if (w.Carry[i] > 0) c.ServerSetCargo(mortar ? CCCargo.Mortar : CCCargo.Brick, false);
            }
            else if (ph == 2)                                                                       // отдал каменщику
            {
                int to = Mathf.Clamp(w.To[i], 0, 1);
                if (mortar) w.Mortar[to] += w.Carry[i]; else w.Bricks[to] += w.Carry[i];
                w.Carry[i] = 0;
                c.ServerSetCargo(CCCargo.None, false);
            }
        }

        /// <summary>Следующий сценарий кота бригады каменщиков.</summary>
        private Routine NextMasonRoutine(CCBrigade b, MasonWork w, int i, CCCrewCat c)
        {
            float fl = w.Floor;
            var r = new Routine();
            if (i < 2)
            {
                // каменщик: ряд за рядом вдоль своей половины стены
                Vector3 home = i == 0 ? w.LA : w.LB;
                float k = w.Laid / (float)Mathf.Max(1, BricksPerWall);
                float shift = ((w.Laid / 2) % 5 - 2) * 0.35f * (i == 0 ? 1f : -1f);
                Vector3 at = home + w.Along * shift;
                Vector3 face = AtY(at + w.Dir * 0.85f, fl + Mathf.Lerp(0.2f, 1.3f, k));            // точка ряда на стене перед котом
                // v150: верх стены — с лесов (если бригада лесов есть и успела)
                bool scaff = w.Scaff && !w.NoScaff;
                float deckY = 0f;
                if (scaff)
                {
                    face = AtY(at + w.Dir * 0.85f, fl + Mathf.Lerp(0.2f, 1.4f, Mathf.Clamp01(k / 0.45f)));
                    CCScaffoldCrew sc = CCScaffoldCrew.Active;
                    if (k >= 0.45f)
                    {
                        if (sc == null) { w.NoScaff = true; scaff = false; }
                        else if (!sc.Ready(w.Piece, out deckY))
                        {
                            if (!w.ScaffNeed) { w.ScaffNeed = true; w.ScaffSince = Time.time; sc.Need(w.Piece); }
                            if (Time.time - w.ScaffSince > ScaffoldWait)
                            {
                                w.NoScaff = true; scaff = false;
                                Debug.Log($"[Каменщики] {b.Name}: леса не успели за {ScaffoldWait:0} с — кладут верх с пола", this);
                            }
                            else
                            {
                                w.Ph[i] = 0;
                                r.Go(home - w.Dir * 1.8f, "отошёл: ставят леса");
                                r.Act(i == 0 ? CCCrewActivity.Inspect : CCCrewActivity.Smoke, CCTool.None, 3f, AtY(home + w.Dir * 0.85f, fl + 1.5f), "ждёт леса");
                                return r;
                            }
                        }
                        else
                        {
                            // на лесах: залезть (если ещё внизу) / перейти по настилу; ряд — выше
                            Vector3 deckAt = new Vector3(at.x, deckY, at.z);
                            face = AtY(at + w.Dir * 0.85f, deckY + Mathf.Lerp(0.2f, 1.2f, Mathf.Clamp01((k - 0.45f) / 0.55f)));
                            if (w.Bricks[i] > 0 && w.Mortar[i] > 0)
                            {
                                w.Ph[i] = 1;
                                if (Mathf.Abs(c.Position.y - deckY) > 0.25f) r.Climb(deckAt, at, "лезет на леса");
                                else r.Beam(deckAt, "переходит по настилу");
                                r.Act(CCCrewActivity.Mortar, CCTool.Trowel, 1.6f, face, "набрасывает раствор (с лесов)");
                                r.Act(CCCrewActivity.PutDown, CCTool.None, 1.0f, face, "кладёт кирпич");
                                r.Act(CCCrewActivity.Hammer, CCTool.Hammer, 0.7f, face, "осаживает кирпич");
                                if ((w.Laid + i) % 6 == 0) r.Act(CCCrewActivity.Measure, CCTool.Tape, 1.2f, face, "проверяет ряд уровнем");
                            }
                            else
                            {
                                w.Ph[i] = 0;
                                if (Mathf.Abs(c.Position.y - deckY) > 0.25f) r.Climb(deckAt, at, "лезет на леса");
                                r.Act(CCCrewActivity.WaitPartner, CCTool.Trowel, 1.2f, face, w.Bricks[i] <= 0 ? "ждёт кирпич наверх" : "ждёт раствор наверх");
                            }
                            return r;
                        }
                    }
                }
                if (w.Bricks[i] > 0 && w.Mortar[i] > 0)
                {
                    w.Ph[i] = 1;
                    r.Go(at, "переходит вдоль ряда");
                    r.Act(CCCrewActivity.Mortar, CCTool.Trowel, 1.6f, face, "набрасывает раствор мастерком");
                    r.Act(CCCrewActivity.PutDown, CCTool.None, 1.0f, face, "кладёт кирпич");
                    r.Act(CCCrewActivity.Hammer, CCTool.Hammer, 0.7f, face, "осаживает кирпич");
                    if ((w.Laid + i) % 6 == 0) r.Act(CCCrewActivity.Measure, CCTool.Tape, 1.2f, face, "проверяет ряд уровнем");
                }
                else
                {
                    w.Ph[i] = 0;
                    r.Act(CCCrewActivity.WaitPartner, CCTool.Trowel, 1.2f, face, w.Bricks[i] <= 0 ? "ждёт кирпич" : "ждёт раствор");
                }
                return r;
            }
            bool mortar = i == 2;
            CCMaterialStock pile = mortar ? b.MortarPile : b.BrickPile;
            Vector3 pilePos = pile != null && pile.Placed ? pile.transform.position : (mortar ? w.Tub : w.Pal);
            CCWorkCrane cr = mortar ? (w.ReqM != null ? w.ReqM.Crane : null) : (w.ReqB != null ? w.ReqB.Crane : null);
            if (w.Carry[i] <= 0)
            {
                // кран опускает груз в нашу кучу — встретить, принять с крюка
                if (cr != null && cr.LowersTo(pile))
                {
                    w.Ph[i] = 0;
                    r.Go(pile.ApproachPoint(c.Position, mortar ? 2 : 1), "встречает груз с крана");
                    r.Act(CCCrewActivity.Guide, CCTool.None, 2.5f, pilePos + Vector3.up * 1.5f, "показывает крану: майна сюда");
                    r.Act(CCCrewActivity.CraneUnhook, CCTool.None, 1.5f, pilePos, "отцепляет стропы");
                    return r;
                }
                int need = w.Bricks[0] <= w.Bricks[1] ? 0 : 1;
                if (mortar) need = w.Mortar[0] <= w.Mortar[1] ? 0 : 1;
                int lowest = mortar ? Mathf.Min(w.Mortar[0], w.Mortar[1]) : Mathf.Min(w.Bricks[0], w.Bricks[1]);
                bool stock = mortar ? (w.TubLeft > 0 || (pile != null && pile.Available > 0)) : (w.PalLeft > 0 || (pile != null && pile.Available > 0));
                if (lowest >= (mortar ? 4 : 3) || !stock)
                {
                    w.Ph[i] = 0;
                    r.Go(pile != null ? pile.ApproachPoint(c.Position, mortar ? 2 : 1) : pilePos, mortar ? "у банки раствора" : "у поддона кирпича");
                    r.Act(mortar ? CCCrewActivity.Mortar : CCCrewActivity.WaitPartner, mortar ? CCTool.Trowel : CCTool.None, 1.8f, pilePos,
                          !stock ? (mortar ? "ждёт раствор с крана" : "ждёт кирпич с крана") : (mortar ? "перемешивает раствор" : "поправляет поддон"));
                    return r;
                }
                w.Ph[i] = 1; w.To[i] = need;
                r.Go(pile != null ? pile.ApproachPoint(c.Position, mortar ? 2 : 1) : pilePos, mortar ? "к банке раствора" : "к поддону кирпича");
                if (mortar) r.Act(CCCrewActivity.Mortar, CCTool.Trowel, 1.6f, pilePos, "набирает раствор в ведро");
                else r.Act(CCCrewActivity.PickUp, CCTool.None, 1.0f, pilePos, "берёт два кирпича");
                return r;
            }
            // несёт каменщику: встаёт за его спиной (не на его место), отдаёт
            int to = Mathf.Clamp(w.To[i], 0, 1);
            CCCrewCat layer = b.Cats[to];
            Vector3 lp = layer != null ? layer.Position : (to == 0 ? w.LA : w.LB);
            Vector3 give = SnapStand(lp - w.Dir * 1.1f + w.Along * (mortar ? 0.6f : -0.6f), fl);
            w.Ph[i] = 2;
            bool upTop = layer != null && layer.Position.y > fl + 1f;                            // v150: каменщик на лесах — подать наверх
            r.Go(give, mortar ? "несёт ведро раствора" : "несёт кирпичи");
            if (upTop) r.Act(CCCrewActivity.HoldUp, CCTool.None, 1.2f, lp, mortar ? "подаёт ведро на леса" : "подаёт кирпичи на леса");
            else if (mortar) r.Act(CCCrewActivity.PutDown, CCTool.None, 0.9f, lp, "ставит ведро у каменщика");
            else { r.Act(CCCrewActivity.Signal, CCTool.None, 0.5f, lp, "подаёт кирпич"); r.Act(CCCrewActivity.Signal, CCTool.None, 0.5f, lp, "подаёт второй"); }
            return r;
        }

        private void FinishWall(CCBrigade b, MasonWork w)
        {
            CCHouseBuild site = w.Site;
            if (site != null && w.Piece >= 0 && site.ServerComplete(w.Piece, b))
                Debug.Log($"[Каменщики] {b.Name}: стена выложена — {site.Pieces[w.Piece].Label}", this);
            if (w.Scaff && w.Piece >= 0) { CCScaffoldCrew sc = CCScaffoldCrew.Active; if (sc != null) sc.Release(w.Piece); }   // v150: леса — разобрать
            w.Scaff = false; w.ScaffNeed = false; w.NoScaff = false;
            w.Piece = -1;
            for (int i = 0; i < 4; i++)
            {
                CCCrewCat c = b.Cats[i];
                if (c == null) continue;
                var r = new Routine();
                r.Act(CCCrewActivity.Inspect, CCTool.None, 1.5f, w.E + Vector3.up, "осматривает кладку");
                w.R[i] = r; w.Ph[i] = 0;
            }
        }
    }
}
