using System.Collections;
using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    public sealed partial class CodOilPan
    {
        private const int FriesSlots = 4;
        private const float GoldenAt = 12f;
        private const int ReadyWindowSeconds = 24;
        private const float BurntAt = GoldenAt + ReadyWindowSeconds;

        private struct FriesLot
        {
            internal bool InOil;
            internal bool Dirty;
            internal bool TooHot;
            internal float TimeInOil;
        }

        private readonly FriesLot[] _fries = new FriesLot[FriesSlots];
        private readonly MeshRenderer[] _friesVisuals = new MeshRenderer[FriesSlots * FriesRecipe.SticksPerShovel];
        private readonly SyncVar<ushort> _friesLook = new(0);
        private readonly SyncVar<uint> _friesProgress = new(0);
        private readonly List<FoodPiece> _friesIntake = new(FriesRecipe.SticksPerShovel);
        private float _nextLooseFriesCheck;

        private bool HasFries => _friesLook.Value != 0;
        internal bool CanScoopFries => HasFries && FriesAssets.Get?.Product != null;
        internal bool HasFriesInPan => HasFries || (_vessel != null && _vessel.RawFries > 0);
        private bool FriesPanFull
        {
            get
            {
                for (int i = 0; i < FriesSlots; i++)
                    if (((_friesLook.Value >> (i * 3)) & 7) == 0) return false;
                return true;
            }
        }
        private bool HasFish
        {
            get
            {
                if (IsServerInitialized) return _slots[0] != null || _slots[1] != null;
                foreach (CodFillet fish in CodFillet.All)
                    if (fish != null && fish.IsInOil(this)) return true;
                return false;
            }
        }

        private string FriesPourRestriction()
        {
            if (!isActiveAndEnabled || _vessel == null || _vessel.Def == null || FriesAssets.Get?.Product == null)
                return "Фри · включи этап 6 в редакторе.";
            if (Closed) return "Фри · сними крышку.";
            if (HasChurros) return "Фри · сначала вынь чуррос пустой лопатой.";
            if (HasFish) return "Фри · сначала вынь рыбу клещами.";
            if (TryGetUnmeltedButter(out _)) return "Фри · нагрей сковороду, чтобы растопить сливочное масло.";
            int oil = Oil;
            if (_vessel.TotalCount > oil || _vessel.HasLooseOtherThanFries) return "Фри · замени масло: в сковороде примесь.";
            if (oil < Minimum) return $"Фри · нужно масла {FoodUnits.Describe(Minimum, CookUnit.Bucket)}. {ButterHint}";
            return null;
        }

        internal bool ServerDropFries(Cookware source) =>
            IsServerInitialized && source != null && source.IsServerInitialized &&
            source != _vessel && FriesPourRestriction() == null && ServerLoadFries(source);

        private void ServerCollectFriesFromPan()
        {
            if (_vessel.RawFries < FriesRecipe.SticksPerShovel || FriesPanFull ||
                Time.time < _nextLooseFriesCheck) return;
            _nextLooseFriesCheck = Time.time + .15f;
            if (FriesPourRestriction() == null) ServerLoadFries(_vessel);
        }

        private bool ServerLoadFries(Cookware source)
        {
            int slot = System.Array.FindIndex(_fries, lot => !lot.InOil);
            if (slot < 0) return false;
            _friesIntake.Clear();
            foreach (FoodPiece piece in source.Loose)
            {
                if (!PotatoChipPiece.IsRawStick(piece)) continue;
                _friesIntake.Add(piece);
                if (_friesIntake.Count == FriesRecipe.SticksPerShovel) break;
            }
            if (_friesIntake.Count != FriesRecipe.SticksPerShovel)
            {
                _friesIntake.Clear();
                return false;
            }

            var batch = new FriesLot { InOil = true };
            foreach (FoodPiece piece in _friesIntake)
            {
                batch.Dirty |= piece.Clean < 70;
                source.ServerConsumeLoose(piece);
            }
            _friesIntake.Clear();
            _fries[slot] = batch;
            Vector3 at = FriesPoint(slot);
            if (source != _vessel) AnimateFriesPour(source.MouthPoint, at);
            PublishFries();
            Ripple(at);
            return true;
        }

        [ObserversRpc]
        private void AnimateFriesPour(Vector3 from, Vector3 to)
        {
            if (Application.isBatchMode || (from - to).sqrMagnitude > 64f) return;
            var assets = FriesAssets.Get;
            if (assets == null || assets.LotMesh == null) return;
            StartCoroutine(FlyFries(from, to, assets));
        }

        private IEnumerator FlyFries(Vector3 from, Vector3 to, FriesAssets assets)
        {
            var pile = new GameObject("Бруски из ведра");
            pile.transform.SetParent(transform, true);
            pile.AddComponent<MeshFilter>().sharedMesh = assets.LotMesh;
            pile.AddComponent<MeshRenderer>().sharedMaterial = assets.Raw;
            Destroy(pile, .45f);
            Vector3 positionOffset = Vector3.up * .32f;
            float elapsed = 0f;
            while (elapsed < .29f)
            {
                float t = elapsed / .29f;
                pile.transform.SetPositionAndRotation(Vector3.Lerp(from, to, t) + positionOffset * (4f * t * (1f - t)),
                    Quaternion.Euler(130f * t, 82f * t, 35f * t));
                yield return null;
                if (pile == null) yield break;
                elapsed += Time.deltaTime;
            }
            Destroy(pile);
        }

        internal bool ServerScoopFries(out ushort product, out FoodState state, out byte cook)
        {
            product = 0;
            state = FoodState.None;
            cook = 0;
            var def = FriesAssets.Get?.Product;
            if (!IsServerInitialized || Closed || def == null) return false;
            int slot = -1;
            float best = -1f;
            for (int i = 0; i < _fries.Length; i++)
            {
                FriesLot lot = _fries[i];
                if (!lot.InOil || lot.TimeInOil <= best) continue;
                best = lot.TimeInOil;
                slot = i;
            }
            if (slot < 0) return false;

            FriesLot batch = _fries[slot];
            int stars = Look(batch) switch
            {
                4 => 0,
                3 => batch.TooHot ? 3 : 5,
                2 => 2,
                _ => 1
            };
            if (batch.Dirty) stars = Mathf.Max(0, stars - 1);
            product = def.Id;
            state = Look(batch) == 4 ? FoodState.Burnt : FoodState.Fried;
            cook = (byte)(51 * stars);
            _fries[slot] = default;
            PublishFries();
            Ripple(FriesPoint(slot));
            return true;
        }

        internal bool TryAimFries(Ray ray, float reach, out float distance)
        {
            distance = 0f;
            if (!CanScoopFries || ray.direction.y >= -.025f) return false;
            Vector3 surface = CodAssets.Surface(_vessel, _liquid, Center, .14f);
            distance = (surface.y - ray.origin.y) / ray.direction.y;
            if (distance <= 0f || distance > reach) return false;
            Vector3 point = ray.GetPoint(distance);
            if (_liquid == null)
            {
                Collider inside = _vessel.InsideVolume;
                if (inside == null) return false;
                Bounds bounds = inside.bounds;
                point.y = bounds.center.y;
                return bounds.Contains(point);
            }
            Vector3 local = Quaternion.Inverse(FloatingRotation) * (point - Center);
            Vector2 half = _liquid.RimHalfSizeWorld;
            if (half.x <= 0f || half.y <= 0f) return false;
            return new Vector2(local.x / half.x, local.z / half.y).sqrMagnitude <= 1f;
        }

        private void ServerFryPotatoes(float temp, float dt)
        {
            if (!HasFries || !HasPureOil || Oil < Mathf.CeilToInt(Minimum * .76f) || temp < FriesRecipe.FryMin) return;
            for (int i = 0; i < _fries.Length; i++)
            {
                if (!_fries[i].InOil || _fries[i].TimeInOil >= BurntAt) continue;
                if (temp > FriesRecipe.IdealTo + 7f) _fries[i].TooHot = true;
                float elapsed = _fries[i].TimeInOil;
                if (elapsed < GoldenAt)
                {
                    float rate = temp >= 202f ? 1.65f : temp < 170f ? .70f : 1f;
                    _fries[i].TimeInOil = Mathf.Min(GoldenAt, elapsed + dt * rate);
                }
                else _fries[i].TimeInOil = Mathf.Min(BurntAt, elapsed + dt);
            }
            PublishFries();
        }

        private static int Look(FriesLot lot)
        {
            if (!lot.InOil) return 0;
            if (lot.TimeInOil >= BurntAt) return 4;
            if (lot.TimeInOil >= GoldenAt) return 3;
            return lot.TimeInOil >= GoldenAt * .45f ? 2 : 1;
        }

        private void PublishFries()
        {
            int mask = 0;
            uint progress = 0;
            for (int i = 0; i < _fries.Length; i++)
            {
                mask |= Look(_fries[i]) << (i * 3);
                if (!_fries[i].InOil) continue;
                float elapsed = _fries[i].TimeInOil;
                // Once golden, the same byte carries the remaining seconds after 100.
                int timing = elapsed < GoldenAt ? 5 * Mathf.FloorToInt(elapsed / GoldenAt * 20f) :
                    100 + Mathf.Clamp(Mathf.CeilToInt(BurntAt - elapsed), 0, ReadyWindowSeconds);
                progress |= (uint)timing << (i * 8);
            }
            if (_friesLook.Value != mask) _friesLook.Value = (ushort)mask;
            if (_friesProgress.Value != progress) _friesProgress.Value = progress;
        }

        private Vector3 FriesPoint(int slot)
        {
            Vector2 half = _liquid != null ? _liquid.RimHalfSizeWorld : new Vector2(.8f, .8f);
            Vector3 offset = new((slot < 2 ? -.33f : .33f) * half.x, 0f, (slot % 2 == 0 ? -.32f : .32f) * half.y);
            return CodAssets.Surface(_vessel, _liquid, Center + FloatingRotation * offset, .14f);
        }

        private void DrawFries()
        {
            if (!HasFries)
            {
                foreach (MeshRenderer visual in _friesVisuals)
                    if (visual != null) visual.enabled = false;
                return;
            }
            var assets = FriesAssets.Get;
            Mesh stick = assets != null ? assets.FloatingStick : null;
            if (stick == null) return;
            Vector2 half = _liquid != null ? _liquid.RimHalfSizeWorld : new Vector2(.8f, .8f);
            Quaternion facing = FloatingRotation;
            Vector3 center = Center;
            Vector3 parentScale = transform.lossyScale;
            float fit = Mathf.Clamp(Mathf.Min(half.x, half.y) * .95f, .48f, 1.12f);
            Vector3 scale = new(fit / Mathf.Max(.001f, Mathf.Abs(parentScale.x)),
                fit / Mathf.Max(.001f, Mathf.Abs(parentScale.y)), fit / Mathf.Max(.001f, Mathf.Abs(parentScale.z)));
            for (int i = 0; i < _friesVisuals.Length; i++)
            {
                int slot = i / FriesRecipe.SticksPerShovel;
                int look = (_friesLook.Value >> (3 * slot)) & 7;
                MeshRenderer renderer = _friesVisuals[i];
                if (look == 0)
                {
                    if (renderer != null) renderer.enabled = false;
                    continue;
                }
                if (renderer == null)
                {
                    var piece = new GameObject("Брусок в масле");
                    piece.transform.SetParent(transform, false);
                    piece.AddComponent<MeshFilter>().sharedMesh = stick;
                    renderer = piece.AddComponent<MeshRenderer>();
                    _friesVisuals[i] = renderer;
                }
                renderer.enabled = true;
                Material material = look == 4 ? assets.Burnt : look == 3 ? assets.Gold : look == 2 ? assets.Pale : assets.Raw;
                if (renderer.sharedMaterial != material) renderer.sharedMaterial = material;

                // Interleave the six pieces from a batch across both rings. Each has its own drift.
                int position = (i * 7) % _friesVisuals.Length;
                bool inner = position < 8;
                float angle = (inner ? position / 8f : (position - 8f) / 16f + .027f) * Mathf.PI * 2f;
                float radius = inner ? .31f : .66f;
                float t = Time.time + i * 1.37f;
                Vector3 local = new(
                    Mathf.Cos(angle) * half.x * radius + Mathf.Sin(t * .73f) * half.x * .034f,
                    0f,
                    Mathf.Sin(angle) * half.y * radius + Mathf.Cos(t * .89f) * half.y * .034f);
                Vector3 surface = CodAssets.Surface(_vessel, _liquid, center + facing * local, .14f);
                surface.y += fit * (.026f + Mathf.Sin(t * 2.5f) * .013f);
                Quaternion sway = Quaternion.Euler(Mathf.Sin(t * 1.6f) * 6f,
                    51f * i + Mathf.Sin(t * .93f) * 26f, Mathf.Cos(t * 1.41f) * 6f);
                renderer.transform.SetPositionAndRotation(surface, facing * sway);
                renderer.transform.localScale = scale;
            }
        }

        private string FriesHint()
        {
            int raw = 0, ready = 0, burnt = 0, nextPercent = 0;
            int firstBurnsIn = ReadyWindowSeconds + 1;
            for (int i = 0; i < FriesSlots; i++)
            {
                int look = (_friesLook.Value >> (i * 3)) & 7;
                int timing = (int)((_friesProgress.Value >> (i * 8)) & 255u);
                if (look == 4) burnt++;
                else if (look == 3)
                {
                    ready++;
                    if (timing > 100) firstBurnsIn = Mathf.Min(firstBurnsIn, timing - 100);
                }
                else if (look != 0)
                {
                    raw++;
                    nextPercent = Mathf.Max(nextPercent, timing);
                }
            }
            int total = raw + ready + burnt;
            if (total == 0) return null;
            string status = $"Фри · {total * FriesRecipe.SticksPerShovel} брусков · {total}/{FriesSlots} партий";
            string progress = $"Жарится {raw}" + (raw > 0 ? $" · ближайшая партия {Mathf.Min(95, nextPercent)}%" : "") +
                $" · готово {ready} · сгорело {burnt}";
            bool frying = HasPureOil && Oil >= Mathf.CeilToInt(Minimum * .76f) && _heat.TemperatureC >= FriesRecipe.FryMin;
            if (firstBurnsIn <= ReadyWindowSeconds && frying) progress += $" · до подгорания {firstBurnsIn} с";
            string action = $"ЛКМ пустой лопатой · выловить {FriesRecipe.SticksPerShovel} брусков.";
            if (Closed) action = "Сними крышку, чтобы выловить картофель.";
            else if (raw > 0 && (!HasPureOil || Oil < Mathf.CeilToInt(Minimum * .76f)))
                action = "Жарка приостановлена · проверь уровень и чистоту масла. Картофель можно выловить лопатой.";
            else if (raw > 0 && _heat.TemperatureC < FriesRecipe.FryMin)
                action = $"Жарка приостановлена · разогрей масло до {FriesRecipe.FryMin:0} °C. " +
                    (ready > 0 || burnt > 0 ? action : "");
            else if (ready == 0 && burnt == 0) action = "Дождись золотистой корочки · при раннем снятии картофель будет сырым.";
            return status + "\n" + progress + "\n" + action;
        }
    }
}
