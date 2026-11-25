using UnityEngine;
using Cookware = CatCooks.Food.Cookware;

public enum CCMiniTool
{
    Bucket, Clamp, Grapple, Trencher, Mulcher, Forks, Hammer, Mixer,
    Saw     // v28.5: дисковая пила (клавиша 9)
}

public sealed class CCMiniExcavatorAttachment : MonoBehaviour
{
    public Transform tip;
    public Transform drivePart;
    public Transform leftJaw;
    public Transform rightJaw;
    [Tooltip("v28.7: дисковая пила — узел, который поворачивается гориз./верт. (диск, кожух, кончик)")]
    public Transform orientPart;
    [HideInInspector] public bool vertical;     // ставит машина (у всех одинаково)
    public CCMiniTool kind;
    [Min(.05f)] public float reach = .35f;
    public Cookware bucketContainer;
    public Collider[] bucketColliders;
    public Renderer[] bucketRenderers;

    private float _phase, _grip, _drive;
    private Quaternion _leftRest, _rightRest, _driveRest, _orientRest;
    private float _vert;
    private Vector3 _strokeRest;

    private void Awake()
    {
        if (leftJaw != null) _leftRest = leftJaw.localRotation;
        if (rightJaw != null) _rightRest = rightJaw.localRotation;
        if (orientPart != null) _orientRest = orientPart.localRotation;
        if (drivePart == null) return;
        _driveRest = drivePart.localRotation;
        _strokeRest = drivePart.localPosition;
    }

    public void Show(bool visible)
    {
        if (kind != CCMiniTool.Bucket)
        {
            if (gameObject.activeSelf != visible) gameObject.SetActive(visible);
            return;
        }

        // The bucket's Cookware stays initialized on the parent NetworkObject.
        if (bucketContainer != null) bucketContainer.enabled = visible;
        foreach (var collider in bucketColliders)
            if (collider != null) collider.enabled = visible;
        foreach (var renderer in bucketRenderers)
            if (renderer != null) renderer.enabled = visible;
    }

    public void Animate(bool power, bool closed, float dt)
    {
        _grip = Mathf.MoveTowards(_grip, closed ? 1f : 0f, dt * 4.2f);
        if (leftJaw != null)
            leftJaw.localRotation = _leftRest * Quaternion.Euler(0, 0, 38f * _grip);
        if (rightJaw != null)
            rightJaw.localRotation = _rightRest * Quaternion.Euler(0, 0, -38f * _grip);
        if (orientPart != null)
        {
            // v28.7: пила поворачивается вокруг оси «вперёд»: гориз. (0°) ↔ верт. (90°), плавно
            _vert = Mathf.MoveTowards(_vert, vertical ? 1f : 0f, dt * 3f);
            orientPart.localRotation = _orientRest * Quaternion.Euler(0f, 0f, 90f * Mathf.SmoothStep(0f, 1f, _vert));
        }
        if (drivePart == null) return;

        _drive = Mathf.MoveTowards(_drive, power ? 1f : 0f, 4f * dt);
        _phase = Mathf.Repeat(_phase + dt * _drive * (kind == CCMiniTool.Hammer ? 1440f : kind == CCMiniTool.Saw ? 1600f : 500f), 360f);
        if (kind == CCMiniTool.Hammer)
        {
            float stroke = (.5f - .5f * Mathf.Cos(_phase * Mathf.Deg2Rad)) * .14f * _drive;
            drivePart.localPosition = _strokeRest + Vector3.down * stroke;
        }
        else
        {
            Vector3 axis = kind == CCMiniTool.Mixer || kind == CCMiniTool.Saw ? Vector3.up : Vector3.right;   // v28.6: диск пилы — горизонтально
            drivePart.localRotation = _driveRest * Quaternion.AngleAxis(_phase, axis);
        }
    }
}
