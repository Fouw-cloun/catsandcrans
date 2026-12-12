using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(Cookware))]
    public sealed class CodBatterVat : NetworkBehaviour
    {
        public const int BaseFlour = 12;
        public const int FlourPerFillet = 1;
        private const int BatterPerFillet = 2;
        private const float MixSeconds = 4.5f;
        private const float OvermixSeconds = 2f;

        private readonly SyncVar<byte> _mix = new(0);
        private Cookware _vessel;
        private CookwareLiquidVisual _liquid;
        private Material _override;
        private float _seconds, _lastMix;
        private int _signature;

        private void Awake()
        {
            _vessel = GetComponent<Cookware>();
            _liquid = GetComponentInChildren<CookwareLiquidVisual>(true);
        }

        public bool ClaimsMix()
        {
            var a = CodAssets.Get;
            if (a == null || _vessel == null) return false;
            if (CodAssets.Count(_vessel, a.Batter) + CodAssets.Count(_vessel, a.ToughBatter) > 0) return true;
            return CodAssets.Count(_vessel, a.Flour) > 0 && OnlyIngredients(a);
        }

        private bool OnlyIngredients(CodAssets a)
        {
            if (_vessel.HasLoosePieces) return false;
            for (int i = 0; i < _vessel.ViewCount; i++)
            {
                BagView row = _vessel.GetView(i);
                if (row.Count > 0 && row.Product != a.Flour.Id && row.Product != a.Water.Id && row.Product != a.Salt.Id)
                    return false;
            }
            return true;
        }

        public static int WaterFor(int flour) => Mathf.RoundToInt(flour * 1.2f);
        public static int SaltFor(int flour) => Mathf.Max(1, Mathf.RoundToInt(2f * flour / BaseFlour));
        private static int WaterTolerance(int target) => Mathf.Max(1, Mathf.RoundToInt(target * .2f));

        public void ServerMix(float dt)
        {
            if (!IsServerInitialized || dt <= 0f) return;
            var a = CodAssets.Get;
            if (a == null) return;
            int flour = CodAssets.Count(_vessel, a.Flour), water = CodAssets.Count(_vessel, a.Water);
            int salt = CodAssets.Count(_vessel, a.Salt);
            int ready = CodAssets.Count(_vessel, a.Batter);
            bool overmix = ready > 0 && IsPure(ready);
            if (!overmix && (!OnlyIngredients(a) || MixIssue(flour, water, salt) != null))
            {
                _seconds = 0f;
                _mix.Value = 0;
                return;
            }
            int sig = System.HashCode.Combine(flour, water, salt, ready);
            if (sig != _signature || Time.time - _lastMix > .8f)
            {
                _seconds = 0f;
                _signature = sig;
            }
            _lastMix = Time.time;
            _seconds += dt;
            float needed = overmix ? OvermixSeconds : MixSeconds;
            _mix.Value = (byte)Mathf.Min(100, Mathf.FloorToInt(_seconds / needed * 100f));
            if (_seconds < needed) return;

            if (overmix)
            {
                _vessel.ServerTake(a.Batter.Id, ready);
                _vessel.ServerAddContent(a.ToughBatter.Id, FoodState.Poured, ready, 0, true);
            }
            else
            {
                _vessel.ServerTake(a.Flour.Id, flour);
                _vessel.ServerTake(a.Water.Id, water);
                if (salt > 0) _vessel.ServerTake(a.Salt.Id, salt);
                _vessel.ServerAddContent(a.Batter.Id, FoodState.Poured, flour + water, 0, false);
            }
            _seconds = 0f;
            _mix.Value = 0;
        }

        private string MixIssue(int flour, int water, int salt)
        {
            if (flour == 0) return "Добавь пшеничную муку.";
            int target = WaterFor(flour);
            int tolerance = WaterTolerance(target);
            // A thick batch must still yield two portions of batter per planned fillet.
            int min = Mathf.Max(flour, target - tolerance);
            int max = target + tolerance;
            if (water < min) return $"Добавь воды хотя бы {min - water} порц. · цель {target}.";
            if (water > max) return $"Воды на {water - max} порц. больше допуска · добавь муки или отлей воду.";
            if (salt > SaltFor(flour) + 1) return "Соли многовато · разбавь мукой и водой.";
            if (flour + water > _vessel.Capacity) return "Замес велик для этой тары · раздели на две партии до смешивания.";
            return null;
        }

        private bool IsPure(int amount) => amount > 0 && amount == _vessel.TotalCount && !_vessel.HasLoosePieces;

        private ProductDef DipProduct(CodAssets a, out int grade)
        {
            grade = 0;
            if (a == null) return null;
            int good = CodAssets.Count(_vessel, a.Batter), tough = CodAssets.Count(_vessel, a.ToughBatter);
            if (good >= BatterPerFillet && IsPure(good)) { grade = 5; return a.Batter; }
            if (tough >= BatterPerFillet && IsPure(tough)) { grade = 3; return a.ToughBatter; }
            return null;
        }

        internal string DipIssue()
        {
            var a = CodAssets.Get;
            if (DipProduct(a, out _) != null) return null;
            int ready = CodAssets.Count(_vessel, a?.Batter) + CodAssets.Count(_vessel, a?.ToughBatter);
            if (ready == 0) return "Сначала замеси кляр в этой таре.";
            if (IsPure(ready) && ready < BatterPerFillet) return "На филе нужно 2 порции кляра · в таре осталась одна.";
            return "Для обмакивания нужна чистая партия кляра · в таре есть примесь.";
        }

        internal int ServerDip()
        {
            if (!IsServerInitialized) return 0;
            ProductDef product = DipProduct(CodAssets.Get, out int grade);
            return product != null && _vessel.ServerTake(product.Id, BatterPerFillet) == BatterPerFillet ? grade : 0;
        }

        internal Vector3 DipPoint(Vector3 world)
        {
            Transform axes = _liquid != null ? _liquid.transform : transform;
            Vector3 center = _liquid != null ? axes.position : _vessel.MouthPoint;
            Vector2 half = _liquid != null ? _liquid.RimHalfSizeWorld : new Vector2(.5f, .5f);
            Vector3 right = Vector3.ProjectOnPlane(axes.right, Vector3.up).normalized;
            if (right.sqrMagnitude < .01f) right = Vector3.right;
            Vector3 forward = Vector3.Cross(right, Vector3.up);
            float width = Mathf.Max(.12f, half.x * .64f);
            float length = Mathf.Max(.12f, half.y * .64f);
            Vector3 offset = world - center;
            Vector2 point = Vector2.ClampMagnitude(new Vector2(Vector3.Dot(offset, right) / width,
                Vector3.Dot(offset, forward) / length), 1f);
            Vector3 at = center + right * (point.x * width) + forward * (point.y * length);
            return CodAssets.Surface(_vessel, _liquid, at, .13f) - Vector3.up * .09f;
        }

        private void LateUpdate()
        {
            if (_liquid == null || !IsClientInitialized) return;
            var a = CodAssets.Get;
            if (a == null) return;
            bool visible = CodAssets.Count(_vessel, a.Batter) + CodAssets.Count(_vessel, a.ToughBatter) > 0;
            if (visible && _liquid.SurfaceOverride == null)
                _liquid.SurfaceOverride = _override = a.BatterSurface;
            else if (!visible && _override != null && _liquid.SurfaceOverride == _override)
            {
                RestoreSurface();
            }
        }

        private void OnDisable() => RestoreSurface();

        private void RestoreSurface()
        {
            if (_liquid != null && _override != null && _liquid.SurfaceOverride == _override)
                _liquid.SurfaceOverride = null;
            _override = null;
        }

        internal string Hint()
        {
            var a = CodAssets.Get;
            if (a == null) return null;
            int good = CodAssets.Count(_vessel, a.Batter), tough = CodAssets.Count(_vessel, a.ToughBatter);
            if (good + tough > 0)
            {
                string issue = DipIssue();
                return issue != null ? "Кляр · " + issue :
                    $"Кляр · {(good > 0 ? "готов" : "тягучий")} · {good + tough} порц. · хватит на {(good + tough) / BatterPerFillet} филе\n" +
                    "ЛКМ клещами с обвалянным филе · поводи им в кляре · ЛКМ поднять";
            }
            if (!OnlyIngredients(a)) return null;
            int flour = CodAssets.Count(_vessel, a.Flour), water = CodAssets.Count(_vessel, a.Water), salt = CodAssets.Count(_vessel, a.Salt);
            if (flour == 0 && water == 0 && salt == 0)
                return $"Кляр · на {BaseFlour} порц. муки {WaterFor(BaseFlour)} порц. обычной воды и 1–2 дозы соли";
            int reference = flour > 0 ? flour : BaseFlour;
            return $"Кляр · мука {flour} порц. · вода {water}/{WaterFor(reference)} порц. · соль {salt}/{SaltFor(reference)} доз\n" +
                (MixIssue(flour, water, salt) ?? $"Замес {_mix.Value}% · останови, как только готово");
        }
    }
}
