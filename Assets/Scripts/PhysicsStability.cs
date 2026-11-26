using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;

/// <summary>
/// v86. СТАБИЛЬНОСТЬ ФИЗИКИ ПРЕДМЕТОВ — общие правила для всего, что берут в руки, бросают и роняют.
///
///  1. Настройки физики при старте: больше итераций решателя (стопки не дрожат), мягкое выталкивание
///     (предмет, оказавшийся в другом, не «взрывается», а мягко вылезает).
///  2. ServerPlaceSafely — отпустил предмет: он не появляется внутри стены/пола/стола. От глаз игрока к предмету
///     ведётся сфера; упёрлась — предмет ставится перед преградой.
///  3. ThrowVelocity — бросок летит ТУДА, КУДА СМОТРИШЬ: точка под прицелом, скорость по заряду, баллистика
///     с учётом гравитации (не мимо, не под прицел). Далеко — до наибольшей дальности.
///  Сторож каждого предмета — ItemBodyGuard.
/// </summary>
public static class PhysicsStability
{
    /// <summary>Наибольшая скорость выталкивания предмета из другого тела, м/с (было 10 — «взрывы»).</summary>
    public const float ItemDepenetration = 2f;
    public const float WorldDepenetration = 5f;

    private static readonly RaycastHit[] _hits = new RaycastHit[24];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Boot()
    {
        if (Physics.defaultSolverIterations < 8) Physics.defaultSolverIterations = 8;
        if (Physics.defaultSolverVelocityIterations < 4) Physics.defaultSolverVelocityIterations = 4;
        if (Physics.defaultMaxDepenetrationVelocity > WorldDepenetration) Physics.defaultMaxDepenetrationVelocity = WorldDepenetration;
    }

    /// <summary>Радиус предмета (по мешам — коллайдеры в руке выключены): половина самой ТОНКОЙ стороны и половина наибольшей.</summary>
    public static void MeasureItem(Component item, out float thin, out float big, out Vector3 center)
    {
        bool has = false;
        Bounds b = new Bounds(item.transform.position, Vector3.zero);
        foreach (Renderer r in item.GetComponentsInChildren<Renderer>())
        {
            if (r == null || !r.enabled || r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
            if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
        }
        if (!has) { thin = 0.05f; big = 0.1f; center = item.transform.position; return; }
        Vector3 e = b.extents;
        thin = Mathf.Clamp(Mathf.Min(e.x, Mathf.Min(e.y, e.z)), 0.02f, 0.4f);
        big = Mathf.Clamp(Mathf.Max(e.x, Mathf.Max(e.y, e.z)), 0.03f, 3f);
        center = b.center;
    }

    /// <summary>Глаза игрока на сервере (по телу: позиция камеры не синхронизируется, высота — по коллайдеру).</summary>
    public static Vector3 EyeOf(PlayerHand hand)
    {
        if (hand == null) return Vector3.zero;
        if (hand.HandAnchor != null && hand.HandAnchor.parent != null) return hand.HandAnchor.parent.position;
        Collider body = hand.OwnerCollider;
        if (body != null) { Bounds b = body.bounds; return new Vector3(b.center.x, b.max.y - 0.15f, b.center.z); }
        return hand.transform.position + Vector3.up * 1.5f;
    }

    private static bool IsOwnPart(Collider c, Transform item, PlayerHand hand)
    {
        if (c == null) return true;
        if (c.transform.IsChildOf(item)) return true;
        if (hand != null && c.transform.IsChildOf(hand.transform.root)) return true;
        return false;
    }

    /// <summary>
    /// Сервер, В МОМЕНТ «отпустил» (до включения коллайдеров): если между глазами игрока и предметом — стена, пол, стол,
    /// предмет переставляется перед ней. Так он не рождается внутри геометрии (не застревает и не выстреливает).
    /// </summary>
    public static void ServerPlaceSafely(InteractableItem item, PlayerHand hand)
    {
        if (item == null || hand == null) return;
        Vector3 eye = EyeOf(hand);
        if (eye == Vector3.zero) return;
        MeasureItem(item, out float thin, out float big, out Vector3 center);
        Vector3 pivotToCenter = center - item.transform.position;
        Vector3 d = center - eye;
        float dist = d.magnitude;
        if (dist < 1e-3f) return;
        Vector3 dir = d / dist;
        float r = Mathf.Max(0.02f, thin * 0.9f);
        int n = Physics.SphereCastNonAlloc(eye, r, dir, _hits, dist + r, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            if (IsOwnPart(_hits[i].collider, item.transform, hand)) continue;
            if (_hits[i].distance <= 0f && _hits[i].point == Vector3.zero) continue;   // сфера уже внутри у глаз — не трогаем
            if (_hits[i].distance < best) best = _hits[i].distance;
        }
        if (best == float.MaxValue || best >= dist) return;
        Vector3 c2 = eye + dir * Mathf.Max(0f, best - 0.02f);
        Vector3 p = c2 - pivotToCenter;
        item.transform.position = p;
        Rigidbody rb = item.GetComponent<Rigidbody>();
        if (rb != null) rb.position = p;
        Physics.SyncTransforms();
    }

    /// <summary>
    /// Скорость броска в точку под прицелом. speed — сила броска (по заряду). Цель — первое, во что смотрит прицел
    /// (тара — в том числе её триггер приёма). Не долетает при этой силе — скорость растёт до ×1.6, потом — под 45°.
    /// </summary>
    public static Vector3 ThrowVelocity(InteractableItem item, PlayerHand hand, Vector3 fallbackDir, float speed)
    {
        if (hand == null || !hand.ServerAimFresh) return fallbackDir.normalized * speed;
        Vector3 o = hand.ServerAimOrigin, f = hand.ServerAimDir.normalized;
        Vector3 target = o + f * 40f;
        int n = Physics.RaycastNonAlloc(o, f, _hits, 60f, ~0, QueryTriggerInteraction.Collide);
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            Collider c = _hits[i].collider;
            if (IsOwnPart(c, item.transform, hand)) continue;
            if (c.isTrigger && c.GetComponentInParent<CatCooks.Food.Cookware>() == null) continue;   // чужие триггеры — мимо
            if (_hits[i].distance < best) { best = _hits[i].distance; target = _hits[i].point; }
        }
        Vector3 from = item.transform.position;
        Rigidbody rb = item.GetComponent<Rigidbody>();
        if (rb != null) from = rb.worldCenterOfMass;
        if (best == float.MaxValue) return f * speed;                                     // в небо — прямо по прицелу
        for (float k = 1f; k <= 1.61f; k += 0.15f)
            if (Ballistic(from, target, speed * k, out Vector3 v)) return v;
        // далеко — под 45° в сторону цели
        Vector3 flat = Vector3.ProjectOnPlane(target - from, Vector3.up);
        if (flat.sqrMagnitude < 1e-4f) return f * speed;
        return (flat.normalized + Vector3.up).normalized * speed * 1.6f;
    }

    /// <summary>Низкая траектория из from в to со скоростью speed. false — не долетает.</summary>
    public static bool Ballistic(Vector3 from, Vector3 to, float speed, out Vector3 velocity)
    {
        velocity = Vector3.zero;
        Vector3 delta = to - from;
        Vector3 flat = new Vector3(delta.x, 0f, delta.z);
        float x = flat.magnitude, y = delta.y;
        float g = Mathf.Max(0.01f, -Physics.gravity.y);
        if (x < 0.05f) { velocity = delta.normalized * speed; return true; }
        float v2 = speed * speed;
        float disc = v2 * v2 - g * (g * x * x + 2f * y * v2);
        if (disc < 0f) return false;
        float tan = (v2 - Mathf.Sqrt(disc)) / (g * x);
        float ang = Mathf.Atan(tan);
        velocity = flat / x * (speed * Mathf.Cos(ang)) + Vector3.up * (speed * Mathf.Sin(ang));
        return true;
    }

    private static readonly Collider[] _wake = new Collider[48];

    /// <summary>
    /// Сервер: предмет забрали из-под других (взял нижнюю доску, ящик из стопки) — спящие тела вокруг БУДИМ,
    /// иначе они так и висят в воздухе, пока их не толкнут.
    /// </summary>
    public static void WakeAround(Component item)
    {
        if (item == null) return;
        MeasureItem(item, out float thin, out float big, out Vector3 center);
        Vector3 half = Vector3.one * (big + 0.15f);
        int n = Physics.OverlapBoxNonAlloc(center + Vector3.up * 0.1f, half, _wake, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Rigidbody rb = _wake[i] != null ? _wake[i].attachedRigidbody : null;
            if (rb == null || rb.isKinematic || rb.transform.IsChildOf(item.transform)) continue;
            rb.WakeUp();
        }
    }

    /// <summary>Все нетриггерные коллайдеры предмета.</summary>
    public static Collider[] SolidColliders(GameObject go)
    {
        var list = new List<Collider>();
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
            if (c != null && !c.isTrigger) list.Add(c);
        return list.ToArray();
    }
}
