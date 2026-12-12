using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Cookware), typeof(CookwareHeat))]
    public sealed class ChurrosDoughPot : NetworkBehaviour
    {
        public const string DoughTitle = "Заварное тесто для чуррос";
        public const string LumpyTitle = "Заварное тесто с комками";
        public const float BaseTemperature = 88f;
        public const float MixTemperature = 75f;
        private const int MinimumWater = 3;
        private const float MixSeconds = 8f;
        private const float FlourWindow = 2.5f;

        public static int StandardWater => Mathf.Max(MinimumWater, FoodUnits.Shovel);
        public static int ButterFor(int water) => Mathf.Max(1, (water + 1) / 2);

        [SerializeField] private ProductDef _water, _butter, _flour, _salt, _dough, _lumpy;
        [SerializeField] private Material _doughMaterial;
        [SerializeField] private Material _lumpyMaterial;
        private readonly SyncVar<byte> _progress = new(0);
        private readonly SyncVar<byte> _lumps = new(0);
        private readonly SyncVar<bool> _baseReady = new(false);
        private readonly SyncVar<bool> _onHeat = new(false);
        private readonly SyncVar<bool> _stirring = new(false);
        private readonly SyncVar<int> _looseButter = new(0);
        private readonly SyncVar<bool> _looseExtra = new(false);
        private readonly List<FoodPiece> _butterPieces = new();

        private Cookware _pot;
        private CookwareHeat _heat;
        private CookwareLiquidVisual _liquid;
        private PotLidSocket _lid;
        private ChurrosDoughVisual _visual;
        private Batch _batch;
        private float _checkAt;
        private float _stirAt = -10f;
        private float _flourAt = -1f;
        private float _seconds;
        private float _lumpLoad;
        private bool _coldFlour;
        private bool _lateFlour;
        private int _visualFrame = -1;
        private int _visualPortions;
        private bool _visualFinished;
        private bool _visualRough;

        private struct Batch
        {
            public int Water, Butter, Flour, Salt, Good, Lumpy;
            public bool Extra;

            public int ButterTarget => ButterFor(Water);
            public int SaltTarget => FoodUnits.Dose;
            public int FlourMin => Water - Mathf.Max(1, Water / 4);
            public int FlourMax => Water + Mathf.Max(FoodUnits.Trowel, Water / 4);
            public int ButterMax => ButterTarget + Mathf.Max(1, Water / 4);
            public bool HasBase => Water >= MinimumWater && Butter >= Mathf.Max(1, ButterTarget - 1) &&
                Butter <= ButterMax && Salt >= SaltTarget && Salt <= SaltTarget + 1 && !Extra;
            public bool CanMix => HasBase && Flour >= FlourMin && Flour <= FlourMax;
            public bool Finished => Good > 0 || Lumpy > 0;

            public bool SameBase(Batch other) =>
                Water == other.Water && Butter == other.Butter && Salt == other.Salt;

            public bool SameIngredients(Batch other) => SameBase(other) && Flour == other.Flour && Extra == other.Extra;
        }

        private bool Configured => _pot != null && _heat != null && _water != null && _butter != null &&
            _flour != null && _salt != null && _dough != null && _lumpy != null;
        private bool Closed => _lid != null && _lid.HasLid;

        internal bool OwnsDough(ushort product) => _dough?.Id == product || _lumpy?.Id == product;
        internal bool CoversLiquid
        {
            get
            {
                if (!Configured || _liquid == null || _doughMaterial == null ||
                    !isActiveAndEnabled || !IsClientInitialized || Application.isBatchMode) return false;
                if (_visualFrame == Time.frameCount) return _visualPortions > 0;
                _visualFrame = Time.frameCount;

                int done = _pot.CountOf(_dough.Id);
                int lumpy = _pot.CountOf(_lumpy.Id);
                _visualPortions = done + lumpy;
                _visualFinished = _visualPortions > 0;
                _visualRough = lumpy > 0 || (!_visualFinished && _lumps.Value >= 8);
                if (!_visualFinished && _pot.CountOf(_water.Id) >= MinimumWater &&
                    _pot.CountOf(_butter.Id) + _looseButter.Value > 0)
                    _visualPortions = _pot.CountOf(_flour.Id);

                return _visualPortions > 0;
            }
        }

        internal bool ClaimsRecipe()
        {
            if (!Configured || !isActiveAndEnabled) return false;
            return _batch.Finished || _batch.HasBase ||
                (_batch.Water >= MinimumWater && _batch.Butter > 0 && _batch.Flour > 0 && !_batch.Extra);
        }

        internal bool WantsStir
        {
            get
            {
                if (!Configured || !isActiveAndEnabled) return false;
                Batch current = ReadBatch(_looseButter.Value, _looseExtra.Value);
                return current.CanMix && !current.Finished;
            }
        }

        private void Awake()
        {
            _pot = GetComponent<Cookware>();
            _heat = GetComponent<CookwareHeat>();
            _liquid = GetComponentInChildren<CookwareLiquidVisual>(true);
            _lid = GetComponent<PotLidSocket>();
        }

        private void Update()
        {
            if (!Configured || !IsServerInitialized) return;
            if (Time.time >= _checkAt)
            {
                _checkAt = Time.time + .10f;
                ReadServerBatch();
            }

            if (!_batch.CanMix || _batch.Finished) return;
            bool stirring = Time.time - _stirAt < .6f;
            if (_stirring.Value != stirring) _stirring.Value = stirring;
            if (_heat.FireC <= 0f || _heat.TemperatureC < MixTemperature) return;
            if (Time.time - Mathf.Max(_flourAt, _stirAt) > 2.5f)
            {
                _lumpLoad = Mathf.Min(1f, _lumpLoad + Mathf.Min(Time.deltaTime, .10f) * .15f);
                PublishMix();
            }
        }

        private Batch ReadBatch(int looseButter, bool looseExtra)
        {
            Batch sample = new()
            {
                Water = _pot.CountOf(_water.Id),
                Butter = _pot.CountOf(_butter.Id),
                Flour = _pot.CountOf(_flour.Id),
                Salt = _pot.CountOf(_salt.Id),
                Good = _pot.CountOf(_dough.Id),
                Lumpy = _pot.CountOf(_lumpy.Id)
            };
            sample.Extra = looseExtra ||
                _pot.TotalCount > sample.Water + sample.Butter + sample.Flour + sample.Salt + sample.Good + sample.Lumpy;
            sample.Butter += looseButter;
            return sample;
        }

        private void ReadServerBatch()
        {
            bool hot = _heat.FireC > 0f;
            if (_onHeat.Value != hot) _onHeat.Value = hot;
            int looseButter = 0;
            bool looseExtra = false;
            foreach (FoodPiece piece in _pot.Loose)
            {
                if (piece == null || piece.IsHeld || piece.IsConsumed) continue;
                if (piece.ProductId == _butter.Id) looseButter += piece.Count;
                else looseExtra = true;
            }
            if (_looseButter.Value != looseButter) _looseButter.Value = looseButter;
            if (_looseExtra.Value != looseExtra) _looseExtra.Value = looseExtra;

            Batch next = ReadBatch(looseButter, looseExtra);
            if (next.Finished || next.Flour == 0)
            {
                ResetMix();
                _baseReady.Value = !next.Finished && next.HasBase && !Closed && _heat.TemperatureC >= BaseTemperature;
            }
            else
            {
                if (_batch.Flour == 0)
                {
                    _flourAt = Time.time;
                    _coldFlour = !_baseReady.Value && _heat.TemperatureC < BaseTemperature;
                }
                else if (next.Flour > _batch.Flour && _flourAt >= 0f && Time.time - _flourAt > FlourWindow)
                    _lateFlour = true;

                if (!next.SameIngredients(_batch))
                {
                    _seconds = 0f;
                    if (!next.SameBase(_batch) && _batch.Flour > 0) _coldFlour = true;
                    PublishMix();
                }

                if (_baseReady.Value && (!next.SameBase(_batch) || !next.HasBase))
                    _baseReady.Value = false;
                if (!next.CanMix && _stirring.Value) _stirring.Value = false;
            }
            _batch = next;
        }

        private void ResetMix()
        {
            _seconds = 0f;
            _lumpLoad = 0f;
            _flourAt = -1f;
            _stirAt = -10f;
            _coldFlour = false;
            _lateFlour = false;
            if (_stirring.Value) _stirring.Value = false;
            PublishMix();
        }

        internal bool ServerStir(float seconds)
        {
            if (!IsServerInitialized || !ClaimsRecipe()) return false;
            if (!_batch.CanMix || _batch.Finished || Closed || _heat.FireC <= 0f ||
                _heat.TemperatureC < MixTemperature) return true;

            float work = Mathf.Clamp(seconds, 0f, .45f);
            if (work <= 0f) return true;
            _stirAt = Time.time;
            if (!_stirring.Value) _stirring.Value = true;
            _pot.ServerAgitate(.55f);
            _lumpLoad = Mathf.Max(0f, _lumpLoad - work * .18f);
            _seconds += work;
            if (_seconds >= MixSeconds) Finish();
            else PublishMix();
            return true;
        }

        private void Finish()
        {
            // Re-read before consumption in case a second player added or took something this frame.
            ReadServerBatch();
            if (!_batch.CanMix || _batch.Finished || _seconds < MixSeconds) return;

            _butterPieces.Clear();
            foreach (FoodPiece piece in _pot.Loose)
                if (piece != null && !piece.IsHeld && !piece.IsConsumed && piece.ProductId == _butter.Id)
                    _butterPieces.Add(piece);

            Batch prepared = _batch;
            bool clumpy = _coldFlour || _lateFlour || _lumpLoad >= .40f;
            byte grade = (byte)(clumpy ? 2 : prepared.Butter == prepared.ButterTarget && prepared.Flour == prepared.Water &&
                prepared.Salt == prepared.SaltTarget ? 5 : 4);

            _pot.ServerTake(_water.Id, prepared.Water);
            _pot.ServerTake(_flour.Id, prepared.Flour);
            _pot.ServerTake(_salt.Id, prepared.Salt);
            _pot.ServerTake(_butter.Id, _pot.CountOf(_butter.Id));
            foreach (FoodPiece piece in _butterPieces) _pot.ServerConsumeLoose(piece);
            _butterPieces.Clear();

            ProductDef result = clumpy ? _lumpy : _dough;
            _pot.ServerAddPinch(result.Id, FoodState.Kneaded, prepared.Flour, (byte)(grade * 51), false);
            ResetMix();
            ReadServerBatch();
        }

        private void PublishMix()
        {
            byte progress = (byte)Mathf.Clamp(Mathf.FloorToInt(_seconds / MixSeconds * 20f) * 5, 0, 100);
            byte lumps = (byte)Mathf.RoundToInt(Mathf.Max(_lumpLoad, _coldFlour || _lateFlour ? .7f : 0f) * 20f);
            if (_progress.Value != progress) _progress.Value = progress;
            if (_lumps.Value != lumps) _lumps.Value = lumps;
        }

        private void LateUpdate()
        {
            if (!CoversLiquid)
            {
                _visual?.Hide();
                return;
            }

            _visual ??= new ChurrosDoughVisual(_liquid);
            Material material = _visualRough && _lumpyMaterial != null ? _lumpyMaterial : _doughMaterial;
            _visual.Draw(_visualPortions / (float)Mathf.Max(1, _pot.Capacity),
                _visualFinished ? 1f : _progress.Value * .01f, !_visualFinished && _stirring.Value, material);
        }

        private void OnDisable()
        {
            _visualFrame = -1;
            _visual?.Hide();
        }

        private void OnDestroy()
        {
            _visual?.Dispose();
            _visual = null;
        }

        internal string Hint()
        {
            if (!Configured || !isActiveAndEnabled) return null;
            Batch b = ReadBatch(_looseButter.Value, _looseExtra.Value);
            if (b.Finished)
            {
                string name = b.Lumpy > 0 ? LumpyTitle : DoughTitle;
                string next = _onHeat.Value ? "F · сними кастрюлю с огня." : "Тесто можно отставить в кастрюле.";
                string fill = ChurrosAssets.Get == null ? "" : "\nДержи ЛКМ шприцем по тесту · набрать.";
                return $"{name} · {b.Good + b.Lumpy} порц.\nТесто загустело. {next}{fill}";
            }
            if (b.Butter == 0 && b.Flour == 0 && b.Extra) return null;

            int baseWater = b.Water >= MinimumWater ? b.Water : StandardWater;
            int baseButter = ButterFor(baseWater);
            string header = $"Чуррос · заварное тесто · {_heat.TemperatureC:0} °C\n" +
                $"Вода {b.Water}/{baseWater} порц. · сливочное масло {b.Butter}/{baseButter} порц.\n" +
                $"Соль {b.Salt}/{b.SaltTarget} доз. · пшеничная мука {b.Flour}/{baseWater} порц.";
            if (b.Extra) return header + "\nВынь посторонние продукты.";
            if (Closed) return header + "\nОткрой крышку.";
            if (b.Water < MinimumWater)
                return header + $"\nНалей {baseWater - b.Water} порц. воды. Затем добавь сливочное масло и соль.";
            if (b.Butter < Mathf.Max(1, baseButter - 1))
                return header + $"\nДобавь {baseButter - b.Butter} порц. сливочного масла. ПКМ мастерком или лопатой.";
            if (b.Butter > b.ButterMax)
                return header + $"\nУбери лишнее сливочное масло. Цель — {baseButter} порц.";
            if (b.Salt < b.SaltTarget)
                return header + $"\nДобавь {b.SaltTarget - b.Salt} доз. соли.";
            if (b.Salt > b.SaltTarget + 1)
                return header + $"\nОснова пересолена. Перелей её и собери заново с {b.SaltTarget} доз. соли.";
            if (b.Flour == 0)
                return header + (_baseReady.Value
                    ? $"\nОснова горячая. ПКМ с лопатой муки · всыпь {baseWater} порц. за раз."
                    : $"\nПоставь кастрюлю на огонь. При {BaseTemperature:0} °C всыпь муку разом.");
            if (!b.CanMix)
                return header + (b.Flour < b.Water
                    ? $"\nДобавь ещё {baseWater - b.Flour} порц. муки и сразу мешай."
                    : $"\nСлишком много муки. Цель — {baseWater} порц.");
            if (!_onHeat.Value || _heat.TemperatureC < MixTemperature)
                return header + $"\nПоставь на огонь и прогрей до {MixTemperature:0} °C · замес {_progress.Value}%.";
            string texture = _lumps.Value >= 8 ? " · появляются комки" : "";
            return header + $"\nЗамес {_progress.Value}%{texture}. Мешай, пока масса не загустеет.\n" +
                "Держи ЛКМ миксером или нажимай ЛКМ пустой лопатой.";
        }
    }
}
