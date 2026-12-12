using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    public sealed partial class PipingBagItem
    {
        private const float ChurroMinPress = .30f;
        private const float ChurroFullPress = .90f;
        private const float ChurroGestureTravel = .12f;
        private const float ChurroStrokeTimeout = .70f;
        private readonly SyncVar<Vector3> _churroPreviewPoint = new(Vector3.zero);
        private readonly SyncVar<uint> _churroPreview = new(0);
        private readonly SyncVar<string> _churroNotice = new("");
        private CodOilPan _churroPan;
        private CodOilPan _aimChurroPan;
        private CodOilPan _localChurroPan;
        private Vector3 _localChurroPoint;
        private float _localChurroAimAt;
        private Transform _churroPreviewModel;
        private MeshFilter _churroPreviewFilter;
        private MeshRenderer _churroPreviewRenderer;
        private MaterialPropertyBlock _churroPreviewPaint;
        private bool _churroPreviewBlocked;
        private bool _churroPressed;
        private byte _churroDoughGrade;
        private float _churroPulse;
        private float _churroDuration;
        private Vector2 _churroFirst, _churroLast, _churroSample, _churroDirection;
        private float _churroTravel, _churroTurn, _churroBends, _churroJitter;
        private byte _churroRestShape, _churroShape, _churroCandidate, _churroCandidateFrames;
        private byte _lastChurroShape = ChurrosAssets.ShapeCount;
        private float _churroNoticeUntil;

        private bool ChouxLoaded => !IsEmpty && ChurrosAssets.IsDough(_product.Value);

        private void UpdateChurroPress(Ray ray, bool pressed)
        {
            if (!pressed)
            {
                _churroPressed = _lmbWas = false;
                _localChurroPan = null;
                _sendDt = 0f;
                CmdStop();
                return;
            }
            if (_localChurroPan == null) return;
            _aimChurroPan = _localChurroPan;
            if (_localChurroPan.TryAimChurros(ray, _reach + .8f, out float depth))
            {
                _localChurroAimAt = Time.time;
                _localChurroPoint = ray.GetPoint(depth);
            }
            else if (Time.time - _localChurroAimAt > .42f)
            {
                _aimChurroPan = _localChurroPan = null;
                CmdCancelChurro();
                return;
            }
            if (Time.time < _sendAt) return;
            _sendAt = Time.time + .09f;
            CmdPipeChurro(_localChurroPan.NetworkObject, _localChurroPoint);
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdCancelChurro() => ResetChurroStroke();

        [ServerRpc(RequireOwnership = true)]
        private void CmdPipeChurro(NetworkObject target, Vector3 world)
        {
            if (ServerHolder == null || target == null || !ChouxLoaded || Amount < 1f ||
                !((world - transform.position).sqrMagnitude <= (_reach + 1.4f) * (_reach + 1.4f))) return;
            if (!target.TryGetComponent(out CodOilPan pan)) return;
            if (_churroPan != null && _churroPan != pan) return;

            float now = Time.time;
            if (_churroPan != null && now - _churroPulse < .065f) return;
            string issue = pan.ChurrosIssue();
            if (issue != null)
            {
                _churroNotice.Value = issue;
                return;
            }

            Vector2 point = pan.ChurrosLocal(world);
            Vector3 surface = pan.ChurrosWorld(point);
            if (!(Mathf.Abs(surface.y - world.y) < .75f) || !pan.ChurrosContains(point))
            {
                _churroNotice.Value = "Наведи носик на масло внутри сковороды.";
                return;
            }

            if (_churroPan != pan)
            {
                ResetChurroStroke();
                _churroPan = pan;
                _churroFirst = _churroLast = _churroSample = point;
                _churroPulse = now - .08f;
                _churroJitter = Random.Range(-9f, 9f);
                int variants = ChurrosAssets.ShapeCount;
                if (_lastChurroShape < variants)
                {
                    int pick = Random.Range(0, variants - 1);
                    _churroRestShape = (byte)(pick >= _lastChurroShape ? pick + 1 : pick);
                }
                else _churroRestShape = (byte)Random.Range(0, variants);
                _churroShape = _churroCandidate = _churroRestShape;
                _churroCandidateFrames = 0;
            }

            _churroDuration = Mathf.Min(1.4f, _churroDuration + Mathf.Clamp(now - _churroPulse, 0f, .14f));
            _churroPulse = now;
            _churroSample = Vector2.Lerp(_churroSample, point, .68f);
            Vector2 delta = Vector2.ClampMagnitude(_churroSample - _churroLast, .36f);
            if (delta.sqrMagnitude >= .032f * .032f)
            {
                Vector2 direction = delta.normalized;
                if (_churroDirection.sqrMagnitude > 0f)
                {
                    float turn = Vector2.SignedAngle(_churroDirection, direction);
                    _churroTurn += turn;
                    _churroBends += Mathf.Abs(turn);
                }
                _churroDirection = direction;
                _churroTravel += delta.magnitude;
                _churroLast += delta;
            }

            Stroke(out Vector2 center, out float yaw, out byte candidate);
            if (candidate != _churroCandidate)
            {
                _churroCandidate = candidate;
                _churroCandidateFrames = 1;
            }
            else if (_churroCandidateFrames < 2) _churroCandidateFrames++;
            if (_churroCandidateFrames >= 2) _churroShape = candidate;
            uint degrees = (uint)Mathf.RoundToInt(Mathf.Repeat(yaw, 360f)) & 511u;
            byte length = ChurroLengthCode();
            string placement = pan.ChurroPlacementIssue(center, length);
            uint blocked = placement != null ? 1u << 20 : 0u;
            _churroPreview.Value = blocked | (1u << 19) | ((uint)_churroShape << 17) | ((uint)length << 9) | degrees;
            _churroPreviewPoint.Value = pan.ChurrosWorld(center);
            _churroNotice.Value = placement ?? "";
            _pipeAt.Value = surface + Vector3.up * .04f;
            _piping.Value = true;
        }

        private byte ChurroLengthCode() => (byte)Mathf.RoundToInt(
            Mathf.InverseLerp(ChurroMinPress, ChurroFullPress, _churroDuration) * 255f);

        private void Stroke(out Vector2 center, out float yaw, out byte shape)
        {
            Vector2 line = _churroLast - _churroFirst;
            Vector2 direction = line.sqrMagnitude > .01f ? line.normalized :
                _churroDirection.sqrMagnitude > 0f ? _churroDirection : Vector2.right;
            center = _churroPan.ClampChurrosCenter(_churroFirst + Vector2.ClampMagnitude(line * .5f, .52f));
            yaw = _churroPan.FloatingRotation.eulerAngles.y + Mathf.Atan2(-direction.y, direction.x) * Mathf.Rad2Deg + _churroJitter;
            float curved = Mathf.Abs(_churroTurn);
            if (_churroTravel < ChurroGestureTravel) shape = _churroRestShape;
            else if (curved > 110f && _churroTravel > .32f) shape = 3;
            else if (_churroBends >= 65f && curved < _churroBends * .60f) shape = 2;
            else if (curved > 30f) shape = 1;
            else shape = 0;
        }

        private void FinishChurro()
        {
            if (ServerHolder == null || !ChouxLoaded || Amount < 1f ||
                Time.time - _churroPulse > ChurroStrokeTimeout)
            {
                ResetChurroStroke();
                return;
            }
            if (_churroDuration < ChurroMinPress)
            {
                _churroNotice.Value = "Подержи ЛКМ чуть дольше, чтобы выдавить целую палочку.";
                ResetChurroStroke();
                return;
            }

            Stroke(out Vector2 center, out float worldYaw, out _);
            float panYaw = _churroPan.FloatingRotation.eulerAngles.y;
            byte length = ChurroLengthCode();
            Vector3 release = _churroPan.ChurrosWorld(center);
            string issue = (release - transform.position).sqrMagnitude <= (_reach + 1.6f) * (_reach + 1.6f)
                ? _churroPan.ServerDropChurro(center, worldYaw - panYaw, _churroShape, length, _churroDoughGrade)
                : "Подойди ближе к маслу.";
            _churroNotice.Value = issue ?? "";
            if (issue == null)
            {
                _lastChurroShape = _churroShape;
                ConsumeChurroDough(1);
            }
            ResetChurroStroke();
        }

        private void ConsumeChurroDough(int portions)
        {
            if (portions <= 0) return;
            _amount.Value = (ushort)Mathf.Max(0, _amount.Value - portions * 100);
            if (_amount.Value != 0) return;
            _product.Value = 0;
            _churroDoughGrade = 0;
        }

        private void ResetChurroStroke()
        {
            _churroPan = null;
            _churroDuration = _churroTravel = _churroTurn = _churroBends = 0f;
            _churroDirection = Vector2.zero;
            if (_churroPreview.Value != 0) _churroPreview.Value = 0;
            StopVisual();
        }

        public override void ServerReleaseOrphan()
        {
            ResetChurroStroke();
            base.ServerReleaseOrphan();
        }

        private void DrawChurrosPreview()
        {
            if (Application.isBatchMode) return;
            uint code = _churroPreview.Value;
            if (code == 0 || !ChouxLoaded)
            {
                if (_churroPreviewModel != null) _churroPreviewModel.gameObject.SetActive(false);
                return;
            }

            ChurrosAssets assets = ChurrosAssets.Get;
            if (assets == null) return;
            if (_churroPreviewModel == null)
            {
                var go = new GameObject("Чуррос из шприца (auto)") { hideFlags = HideFlags.DontSave, layer = gameObject.layer };
                _churroPreviewFilter = go.AddComponent<MeshFilter>();
                _churroPreviewRenderer = go.AddComponent<MeshRenderer>();
                _churroPreviewRenderer.sharedMaterial = assets.Raw;
                _churroPreviewRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _churroPreviewModel = go.transform;
                go.SetActive(false);
            }

            Transform model = _churroPreviewModel;
            bool visible = model.gameObject.activeSelf;
            model.gameObject.SetActive(true);
            byte shape = (byte)((code >> 17) & 3u);
            Mesh mesh = assets.MeshFor(shape);
            if (_churroPreviewFilter.sharedMesh != mesh) _churroPreviewFilter.sharedMesh = mesh;
            bool blocked = (code & (1u << 20)) != 0;
            if (!visible || blocked != _churroPreviewBlocked)
            {
                _churroPreviewPaint ??= new MaterialPropertyBlock();
                _churroPreviewPaint.SetColor("_BaseColor", blocked ? new Color(1f, .52f, .43f) : Color.white);
                _churroPreviewRenderer.SetPropertyBlock(_churroPreviewPaint);
                _churroPreviewBlocked = blocked;
            }
            float grow = ChurrosAssets.LengthScale((byte)((code >> 9) & 255u));
            float blend = visible ? 1f - Mathf.Exp(-Time.deltaTime * 28f) : 1f;
            model.localScale = Vector3.Lerp(model.localScale, new Vector3(grow, 1f, grow), blend);
            model.SetPositionAndRotation(
                Vector3.Lerp(model.position, _churroPreviewPoint.Value + Vector3.up * .043f, blend),
                Quaternion.Slerp(model.rotation, Quaternion.Euler(0f, code & 511u, 0f), blend));
        }

        private void DisposeChurrosPreview()
        {
            if (_churroPreviewModel != null) Destroy(_churroPreviewModel.gameObject);
            _churroPreviewModel = null;
            _churroPreviewFilter = null;
            _churroPreviewRenderer = null;
            _churroPan = _aimChurroPan = _localChurroPan = null;
            _churroPressed = false;
        }

        private void DrawChurrosHint()
        {
            string hint = "Наведи на масло. ПКМ по кастрюле · вернуть тесто.";
            if (_aimChurroPan != null)
            {
                string notice = Time.time < _churroNoticeUntil ? _churroNotice.Value : "";
                hint = _aimChurroPan.ChurrosIssue() ?? (string.IsNullOrEmpty(notice) ?
                    "Держи ЛКМ над маслом. Веди прямо или дугой. Отпусти, чтобы опустить в масло." : notice);
            }
            var rectangle = new Rect(Screen.width * .5f - 260f, Screen.height * .66f, 520f, 49f);
            GUI.Box(rectangle, $"Шприц · {Title(_product.Value)} · {Amount:0} порц.\n{hint}");
        }

        private void OnChurroNotice(string oldNotice, string notice, bool asServer)
        {
            if (!asServer) _churroNoticeUntil = Time.time + 2f;
        }
    }
}
