using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// v178. АДЕКВАТНАЯ АВТОМОБИЛЬНАЯ КИНЕМАТИКА (модель Аккермана / велосипедная модель) ДЛЯ ТЕХНИКИ КОТОВ.
    /// Никаких «танковых разворотов на месте вокруг своей оси»!
    ///  • Машина поворачивает ТОЛЬКО при движении вперёд или назад по реальному радиусу поворота:
    ///    yawRate = (signedSpeed / wheelbase) * tan(steerAngle).
    ///  • Плавный поворот передних колёс (SteerDeg), плавный разгон и торможение.
    ///  • Автоматический 3-точечный разворот (K-turn: руль в упор → сдача задом → руль в другую сторону → вперёд),
    ///    если цель находится резко сбоку или сзади внутри радиуса разворота!
    /// </summary>
    public static class CCVehicleAckermann
    {
        public struct Config
        {
            public float Wheelbase;          // база между передней и задней осью, м (~4.7 м для грузовика)
            public float MaxSteerDeg;        // макс. угол поворота передних колёс, ° (~32°)
            public float SteerRateDeg;       // скорость вращения руля, °/с (~90°/с)
            public float MaxForwardSpeed;    // м/с
            public float MaxReverseSpeed;    // м/с
            public float Accel;              // м/с²
            public float BrakeDecel;         // м/с²
            public float CabForwardSign;     // +1 если кабина смотрит по +Z (автокран/бетоновоз), -1 если по -Z (бетононасос)

            public static Config Truck(float cabSign = 1f) => new Config
            {
                Wheelbase = 4.65f,
                MaxSteerDeg = 33f,
                SteerRateDeg = 95f,
                MaxForwardSpeed = 3.6f,
                MaxReverseSpeed = 2.0f,
                Accel = 1.9f,
                BrakeDecel = 3.8f,
                CabForwardSign = cabSign
            };
        }

        public struct State
        {
            public float SignedSpeed;        // >0 едем передом (в сторону кабины), <0 сдаём задом
            public float SteerDeg;           // текущий угол поворота передних колёс (-Max..+Max)
            public bool ReversingKTurn;      // сейчас выполняем задний ход в 3-точечном развороте
            public float ReverseUntil;
            public float LastSwitchAt;

            public void Reset()
            {
                SignedSpeed = 0f;
                SteerDeg = 0f;
                ReversingKTurn = false;
                ReverseUntil = 0f;
                LastSwitchAt = 0f;
            }
        }

        /// <summary>
        /// Один шаг реального автомобильного движения к точке targetPos (в XZ).
        /// Возвращает true, если машина доехала (dist <= arriveRadius) и остановилась.
        /// </summary>
        public static bool StepTo(Transform tr, Vector3 targetPos, float arriveRadius, bool preferReverse,
            in Config cfg, float dt, ref State st, out Vector3 travelDirWorld)
        {
            float cdt = Mathf.Min(dt, 0.05f);
            Vector3 cur = tr.position;
            Vector3 toTgt = new Vector3(targetPos.x - cur.x, 0f, targetPos.z - cur.z);
            float dist = toTgt.magnitude;
            Vector3 cabFwd = tr.forward * cfg.CabForwardSign;
            cabFwd.y = 0f;
            if (cabFwd.sqrMagnitude < 1e-4f) cabFwd = Vector3.forward;
            cabFwd.Normalize();
            Vector3 cabRight = new Vector3(cabFwd.z, 0f, -cabFwd.x);

            if (dist <= arriveRadius)
            {
                st.ReversingKTurn = false;
                st.SignedSpeed = Mathf.MoveTowards(st.SignedSpeed, 0f, cfg.BrakeDecel * cdt);
                st.SteerDeg = Mathf.MoveTowards(st.SteerDeg, 0f, cfg.SteerRateDeg * cdt);
                ApplyKinematics(tr, cabFwd, cfg, cdt, ref st);
                travelDirWorld = st.SignedSpeed >= 0f ? cabFwd : -cabFwd;
                return Mathf.Abs(st.SignedSpeed) < 0.08f;
            }

            Vector3 dir = toTgt / dist;
            float fwdDot = Vector3.Dot(dir, cabFwd);
            float rightDot = Vector3.Dot(dir, cabRight);
            float angleToTarget = Vector3.SignedAngle(cabFwd, dir, Vector3.up); // >0 цель справа, <0 цель слева
            float now = Time.time;

            // Решаем: ехать передом или сдавать задом (честный 3-точечный разворот, если цель сзади или в мёртвой зоне радиуса!)
            float minTurnR = cfg.Wheelbase / Mathf.Tan(cfg.MaxSteerDeg * Mathf.Deg2Rad);
            bool insideTurnDeadZone = Mathf.Abs(angleToTarget) > 65f && dist < minTurnR * 1.15f;
            bool behind = fwdDot < -0.15f;

            bool wantReverse;
            if (preferReverse && fwdDot < 0.35f && dist < 11f)
            {
                wantReverse = true;
                st.ReversingKTurn = false;
            }
            else if (st.ReversingKTurn)
            {
                // держим задний ход до выхода из мёртвой зоны или истечения таймера, чтобы не дёргаться
                if (now >= st.ReverseUntil || (Mathf.Abs(angleToTarget) < 38f && fwdDot > 0.65f))
                {
                    st.ReversingKTurn = false;
                    st.LastSwitchAt = now;
                    wantReverse = false;
                }
                else
                {
                    wantReverse = true;
                }
            }
            else if ((behind || insideTurnDeadZone) && now - st.LastSwitchAt > 1.2f)
            {
                st.ReversingKTurn = true;
                st.ReverseUntil = now + (behind ? 2.6f : 1.9f);
                st.LastSwitchAt = now;
                wantReverse = true;
            }
            else
            {
                wantReverse = false;
            }

            float wantSteer;
            float wantSpeed;
            if (wantReverse)
            {
                if (st.ReversingKTurn)
                {
                    // при K-развороте выворачиваем руль в ПРОТИВОПОЛОЖНУЮ от цели сторону, чтобы нос машины развернулся к цели!
                    float turnSign = rightDot >= 0f ? -1f : 1f;
                    wantSteer = turnSign * cfg.MaxSteerDeg;
                    wantSpeed = -cfg.MaxReverseSpeed * 0.82f;
                }
                else
                {
                    // аккуратная подача задом прямо к цели (например, к бункеру/площадке)
                    float revAngle = Vector3.SignedAngle(-cabFwd, dir, Vector3.up);
                    // при езде задом положительный SteerDeg поворачивает корму ВЛЕВО (отрицательный yawRate), поэтому инвертируем знак!
                    wantSteer = Mathf.Clamp(-revAngle * 1.4f, -cfg.MaxSteerDeg, cfg.MaxSteerDeg);
                    float slow = dist < 3.0f ? Mathf.Clamp(dist / 3.0f, 0.30f, 1f) : 1f;
                    wantSpeed = -cfg.MaxReverseSpeed * slow;
                }
            }
            else
            {
                // обычная езда передом по плавной дуге к цели
                wantSteer = Mathf.Clamp(angleToTarget * 1.35f, -cfg.MaxSteerDeg, cfg.MaxSteerDeg);
                float turnSlow = Mathf.Lerp(1f, 0.55f, Mathf.Abs(wantSteer) / Mathf.Max(1f, cfg.MaxSteerDeg));
                float distSlow = dist < 3.5f ? Mathf.Clamp(dist / 3.5f, 0.32f, 1f) : 1f;
                wantSpeed = cfg.MaxForwardSpeed * turnSlow * distSlow;
            }

            // Плавный поворот руля и плавный разгон/торможение (если нужно сменить направление — сначала плавно тормозим до 0!)
            st.SteerDeg = Mathf.MoveTowards(st.SteerDeg, wantSteer, cfg.SteerRateDeg * cdt);
            bool switchingGear = (wantSpeed > 0.05f && st.SignedSpeed < -0.05f) || (wantSpeed < -0.05f && st.SignedSpeed > 0.05f);
            float rate = switchingGear || Mathf.Abs(wantSpeed) < Mathf.Abs(st.SignedSpeed) ? cfg.BrakeDecel : cfg.Accel;
            // Пока руль сильно не докручен при старте с места — начинаем трогаться мягче
            if (Mathf.Abs(st.SignedSpeed) < 0.25f && Mathf.Abs(wantSteer - st.SteerDeg) > 18f)
                wantSpeed *= 0.25f;
            st.SignedSpeed = Mathf.MoveTowards(st.SignedSpeed, wantSpeed, rate * cdt);

            ApplyKinematics(tr, cabFwd, cfg, cdt, ref st);
            travelDirWorld = st.SignedSpeed >= 0f ? cabFwd : -cabFwd;
            return false;
        }

        private static void ApplyKinematics(Transform tr, Vector3 cabFwd, in Config cfg, float dt, ref State st)
        {
            if (Mathf.Abs(st.SignedSpeed) < 1e-4f) return;
            float ds = st.SignedSpeed * dt;
            // Велосипедная формула Аккермана: поворот курса СТРОГО пропорционален пройденному пути и тангенсу угла руля!
            float yawRad = (ds / Mathf.Max(1.5f, cfg.Wheelbase)) * Mathf.Tan(st.SteerDeg * Mathf.Deg2Rad);
            Vector3 nextPos = tr.position + cabFwd * ds;
            tr.position = nextPos;
            tr.Rotate(0f, yawRad * Mathf.Rad2Deg, 0f, Space.World);
        }
    }
}
