using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;

/// <summary>
/// v189: ГНЕЗДО ВОРОНЫ-КЛЕПТОМАНКИ (+50% масштаб) — появляется в случайной точке
/// строго на РЕАЛЬНОЙ действующей колонне или построенной балке стройки.
///
///  • После старта сервера (с небольшой задержкой 0.45 с, когда строительные менеджеры уже скрыли
///    непостроенные чертежи) перепроверяет каждую точку-кандидат живым Physics.Raycast вниз
///    и проверяет, что под гнездом реально активный видимый коллайдер+MeshRenderer!
///  • Никогда не зависает в воздухе. Внутри гнезда сделана физичная чаша (~1.85 м),
///    чтобы украденные предметы лежали внутри до прихода игрока.
/// </summary>
public sealed class CCCrowNest : NetworkBehaviour
{
    public static readonly List<CCCrowNest> All = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        All.Clear();
    }

    [Header("Случайный спавн на действующих колоннах и балках")]
    [Tooltip("true = на старте сервера гнездо случайно выбирает одну из живых точек candidateSpots")]
    public bool pickRandomOnServerStart = true;

    [Tooltip("Список точек на колоннах и балках (авто-заполняется из CCCrowSetup)")]
    public Vector3[] candidateSpots;

    [Tooltip("Лог выбранной точки гнезда в консоль")]
    public bool log = true;

    /// <summary>Индекс выбранной опоры (-1 если резервный поиск).</summary>
    public int SelectedSpotIndex { get; private set; } = -1;

    /// <summary>Имя реальной колонны/балки, на которую встало гнездо.</summary>
    public string SupportName { get; private set; } = "";

    /// <summary>true после того, как сервер окончательно проверил опору Raycast-ом и поставил гнездо.</summary>
    public bool SpotFinalized { get; private set; }

    /// <summary>Точка сброса украденного предмета прямо в чашу гнезда (под масштаб 1.5x).</summary>
    public Vector3 DropPoint => transform.position + Vector3.up * 0.64f;

    /// <summary>Точка насеста вороны на краю гнезда (под масштаб 1.5x).</summary>
    public Vector3 PerchPoint => transform.position + transform.forward * 0.82f + Vector3.up * 0.42f;

    private float _placeAt;
    private bool _pendingPlace;

    private void OnEnable()
    {
        if (!All.Contains(this)) All.Add(this);
    }

    private void OnDisable()
    {
        All.Remove(this);
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        SpotFinalized = false;
        // Ждём 0.45 с после старта сцены, чтобы все строительные менеджеры (CCCrewBoss и др.)
        // успели скрыть непостроенные детали, и только потом выбираем РЕАЛЬНО стоящую опору!
        _placeAt = Time.time + 0.45f;
        _pendingPlace = true;
    }

    private void Update()
    {
        if (!IsServerInitialized || !_pendingPlace) return;
        if (Time.time < _placeAt) return;
        _pendingPlace = false;
        ServerPickVerifiedSupport();
    }

    private void ServerPickVerifiedSupport()
    {
        var valid = new List<(int idx, Vector3 pt, string sup)>();

        if (pickRandomOnServerStart && candidateSpots != null)
        {
            for (int i = 0; i < candidateSpots.Length; i++)
            {
                if (TryValidateSpot(candidateSpots[i], out Vector3 exact, out string sup))
                    valid.Add((i, exact, sup));
            }
        }

        // Если вдруг на карте сдвинулись конструкции — делаем живой резервный скан всех стоящих колонн/балок
        if (valid.Count == 0)
        {
            var bf = Object.FindFirstObjectByType<CatCooks.Food.Tools.BonfirePit>();
            Vector3 center = bf != null ? bf.transform.position : transform.position;
            Collider[] cols = FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < cols.Length; i++)
            {
                Collider col = cols[i];
                if (col == null || col.isTrigger || col.attachedRigidbody != null) continue;
                string nm = col.gameObject.name.ToLowerInvariant();
                if (!nm.Contains("bulk") && !nm.Contains("beam") && !nm.Contains("col")) continue;
                Bounds b = col.bounds;
                if (b.max.y < 171f || b.max.y > 180f) continue;
                Vector3 d = b.center - center; d.y = 0f;
                if (d.magnitude < 5f || d.magnitude > 42f) continue;
                Vector3 cand = new Vector3(b.center.x, b.max.y, b.center.z);
                if (TryValidateSpot(cand, out Vector3 exact, out string sup))
                    valid.Add((-1, exact, sup));
            }
        }

        if (valid.Count > 0)
        {
            var pick = valid[Random.Range(0, valid.Count)];
            SelectedSpotIndex = pick.idx;
            SupportName = pick.sup;
            transform.SetPositionAndRotation(pick.pt, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            if (log)
                Debug.Log($"[Ворона] ✔ гнездо поставлено на действующую опору «{pick.sup}» в {pick.pt:F1} (проверено {valid.Count} живых опор)", this);
        }
        else if (log)
        {
            Debug.LogWarning($"[Ворона] ⚠ не нашлось живых опор — гнездо осталось в {transform.position:F1}", this);
        }

        SpotFinalized = true;
    }

    private readonly Collider[] _clearBuf = new Collider[24];

    private bool TryValidateSpot(Vector3 cand, out Vector3 exactPoint, out string supportName)
    {
        exactPoint = cand;
        supportName = "";

        if (!Physics.Raycast(cand + Vector3.up * 0.45f, Vector3.down, out RaycastHit hit, 1.35f, ~0, QueryTriggerInteraction.Ignore))
            return false;
        if (hit.collider == null || hit.collider.isTrigger || hit.collider.attachedRigidbody != null) return false;
        if (hit.collider.transform.IsChildOf(transform)) return false;
        if (hit.normal.y < 0.80f) return false;

        // Опора обязана быть РЕАЛЬНО видимой в кадре (не скрытый чертёж!)
        MeshRenderer mr = hit.collider.GetComponent<MeshRenderer>();
        if (mr == null) mr = hit.collider.GetComponentInChildren<MeshRenderer>();
        if (mr == null || !mr.enabled || !mr.gameObject.activeInHierarchy) return false;

        // Сверху и в радиусе 1.05 м вокруг чаши гнезда не должно быть плит/стен выше уровня опоры!
        if (Physics.Raycast(hit.point + Vector3.up * 0.16f, Vector3.up, 1.6f, ~0, QueryTriggerInteraction.Ignore))
            return false;

        int n = Physics.OverlapCapsuleNonAlloc(
            hit.point + Vector3.up * 0.14f,
            hit.point + Vector3.up * 1.10f,
            1.05f, _clearBuf, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider other = _clearBuf[i];
            if (other == null || other == hit.collider || other.transform.IsChildOf(transform)) continue;
            if (other.bounds.max.y > hit.point.y + 0.06f)
                return false; // рядом торчит бетонная плита/стена — гнездо бы врезалось в неё!
        }

        exactPoint = hit.point + Vector3.up * 0.02f;
        string p = hit.collider.transform.parent != null && hit.collider.transform.parent.parent != null
            ? hit.collider.transform.parent.parent.name + "/" + hit.collider.gameObject.name
            : hit.collider.gameObject.name;
        supportName = p;
        return true;
    }

    /// <summary>Лежит ли точка внутри/рядом с гнездом (под масштаб 1.5x).</summary>
    public bool ContainsPosition(Vector3 worldPos, float radius = 1.75f)
    {
        Vector3 d = worldPos - transform.position;
        if (Mathf.Abs(d.y) > 1.8f) return false;
        d.y = 0f;
        return d.sqrMagnitude <= radius * radius;
    }

    /// <summary>Считает, сколько бесхозных подбираемых предметов сейчас лежит в гнезде.</summary>
    public int CountStashedItems()
    {
        int count = 0;
        InteractableItem[] all = FindObjectsByType<InteractableItem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            InteractableItem it = all[i];
            if (it == null || !it.CanPickup || it.IsHeldNet) continue;
            if (ContainsPosition(it.transform.position, 1.65f)) count++;
        }
        return count;
    }
}
