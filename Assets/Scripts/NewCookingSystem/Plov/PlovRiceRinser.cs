using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Cookware), typeof(RyumkaGate))]
    public sealed class PlovRiceRinser : NetworkBehaviour
    {
        private const int Passes = 3;
        private const float StrokePerWash = 1.65f;
        private readonly SyncVar<byte> _washes = new();
        private readonly SyncVar<byte> _dirt = new();
        private Cookware _vessel;
        private RyumkaGate _gate;
        private float _scrub, _drainBudget;
        private int _rawLast;
        private bool _qualified, _draining;
        private static byte ReadyDirt(byte washes) => (byte)(washes == 0 ? 255 : washes == 1 ? 135 : 46);

        internal bool HasRice => Raw > 0 || Clean > 0;
        internal float Cloud => _dirt.Value / 255f;
        private int Raw => PlovKitchenAssets.Count(_vessel, PlovKitchenAssets.Get?.Rice);
        private int Clean => PlovKitchenAssets.Count(_vessel, PlovKitchenAssets.Get?.CleanRice);
        internal int Water => PlovKitchenAssets.Count(_vessel, PlovKitchenAssets.Get?.Water);
        internal bool CleanVessel => _vessel.TotalCount == Raw + Clean + Water && !_vessel.HasLoosePieces;
        private int Bath => Mathf.Min(Mathf.Max(4, Raw), Mathf.Max(0, _vessel.Capacity - Raw - Clean));
        internal bool CanStir => Raw > 0 && Water > 0 && _gate.State == RyumkaGate.GateState.Closed;
        internal bool BlocksScooping => HasRice && Water > 0;
        private ProductDef DrainProduct => Cloud > .035f ? PlovKitchenAssets.Get?.DirtyWater : PlovKitchenAssets.Get?.Water;

        private void Awake()
        {
            _vessel = GetComponent<Cookware>();
            _gate = GetComponent<RyumkaGate>();
        }

        private void Update()
        {
            if (!IsServerInitialized) return;
            int raw = Raw;
            if (raw != _rawLast || (!HasRice && _washes.Value > 0))
            {
                _rawLast = raw;
                ResetBath();
                _washes.Value = 0;
            }
            else if (Water == 0 && !_draining) ResetBath();
        }

        internal void ServerStir(float distance)
        {
            if (!IsServerInitialized || !CanStir || !CleanVessel || Water < Bath || _qualified) return;
            _scrub = Mathf.Min(StrokePerWash, _scrub + Mathf.Max(0f, distance));
            _qualified = _scrub >= StrokePerWash;
            byte ready = ReadyDirt(_washes.Value);
            _dirt.Value = _qualified ? ready : (byte)Mathf.Min(ready - 1, Mathf.FloorToInt(_scrub / StrokePerWash * ready));
            _vessel.ServerAgitate(.42f);
        }

        // The reused gate only takes water from this vessel. Rice stays in its bag throughout the drain.
        internal int ServerDrain(float dt, float rate, out ProductDef product)
        {
            product = null;
            PlovKitchenAssets a = PlovKitchenAssets.Get;
            if (!IsServerInitialized || a == null || !HasRice || Water == 0 || !CleanVessel) return 0;
            if (_gate.State == RyumkaGate.GateState.Closed || a.Water == null || a.CleanRice == null ||
                a.CleanRice.Id == 0 || _vessel.Def == null) return 0;
            _draining = true;
            _drainBudget += dt * rate;
            int quota = Mathf.FloorToInt(_drainBudget);
            if (quota == 0) return 0;
            _drainBudget -= quota;
            product = DrainProduct ?? a.Water;
            int removed = _vessel.ServerTake(a.Water.Id, quota);
            if (Water == 0)
            {
                if (_qualified && Raw > 0)
                {
                    _washes.Value = (byte)(_washes.Value + 1);
                    if (_washes.Value >= Passes)
                    {
                        int washed = _vessel.ServerTake(a.Rice.Id, Raw);
                        _vessel.ServerAddPinch(a.CleanRice.Id, FoodState.Washed, washed, 0, false);
                        _rawLast = 0;
                    }
                }
                ResetBath();
            }
            return removed;
        }

        internal void OnGateClosed()
        {
            _draining = false;
            _drainBudget = 0f;
        }

        private void ResetBath()
        {
            _scrub = 0f;
            _qualified = _draining = false;
            _drainBudget = 0f;
            _dirt.Value = 0;
        }

        internal string Hint()
        {
            PlovKitchenAssets a = PlovKitchenAssets.Get;
            if (a == null || (!HasRice && !_vessel.IsEmpty)) return null;
            if (!HasRice) return "Промывка риса · засыпь рис в рюмку.";
            string title = $"Промывка риса · {_washes.Value}/{Passes} · рис {Raw + Clean} порц.";
            if (!CleanVessel) return title + "\nВ рюмке примесь. Убери её перед промывкой.";
            if (_gate.State != RyumkaGate.GateState.Closed)
                return title + (Water > 0 ? "\nВода уходит через затвор. Рис остаётся." : Raw == 0
                    ? "\nРис промыт · ЛКМ пустой лопатой · набрать." : "\nЗакрой затвор через F и налей свежую воду.");
            if (Raw == 0) return title + (Water > 0 ? "\nF по рычагу · слить воду." : "\nРис промыт · ЛКМ пустой лопатой · набрать.");
            if (Bath == 0) return title + "\nРюмка переполнена. Убери часть риса.";
            if (Water < Bath) return title + $"\nЗалей чистую воду · {Water}/{Bath} порц.";
            if (_dirt.Value >= ReadyDirt(_washes.Value))
                return title + "\nF по нижнему рычагу · слить и сменить воду.";
            return title + "\nЗажми ЛКМ пустой лопатой и води по рюмке.";
        }
    }
}
