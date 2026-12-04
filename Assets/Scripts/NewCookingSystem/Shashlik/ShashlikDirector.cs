using System.Collections.Generic;
using CatCooks.Food.Tools;
using FishNet;
using UnityEngine;
using SH = CatCooks.Food.CookRecipeBook.Shashlik;

namespace CatCooks.Food
{
    /// <summary>
    /// ШАШЛЫК — общий «директор» набора (создаётся сам, один на игру, как CutletsDirector).
    ///
    /// Шаг 1: ломоть «Свиная шея» весит столько порций, сколько в нём мяса по объёму
    /// (та же мерка, что у весов и измельчителя: ShredderStation.MeatAmount): ломоть — от 2 до 12,
    /// целый кусок свиньи из доставки — сколько в нём мяса.
    /// Отпилил большой ломоть — в ведре он даст несколько порций, маленький — одну.
    /// Пилишь ломоть дальше — порции пересчитываются.
    ///
    /// Сеть: считает только сервер (Count куска и так синхронизирован).
    /// Дальше (шаги 2+): шампуры, рама над костром, жарка — тоже сюда.
    /// v155: пишет в лог настоящий размер куска шеи в игре и его ящик (раз на кусок) — сверить ящик с мясом.
    /// </summary>
    public sealed class ShashlikDirector : MonoBehaviour
    {
        private static ShashlikDirector _inst;
        public static bool Log = true;

        private const float ScanEvery = 0.5f;
        private float _scanAt;
        private ProductDef _neck;
        private float _neckLookAt;
        private readonly Dictionary<MeatCut, int> _logged = new Dictionary<MeatCut, int>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (_inst != null) return;
            var go = new GameObject("ShashlikDirector (auto)") { hideFlags = HideFlags.DontSave };
            DontDestroyOnLoad(go);
            _inst = go.AddComponent<ShashlikDirector>();
        }

        private void OnDestroy()
        {
            if (_inst == this) _inst = null;
        }

        private void Update()
        {
            if (!InstanceFinder.IsServerStarted) return;
            if (Time.time < _scanAt) return;
            _scanAt = Time.time + ScanEvery;
            ProductDef neck = Neck();
            if (neck == null) return;
            ServerNeckPortions(neck);
            LogNeckLogs(neck);
        }

        // v155: кусок шеи из доставки — какого он размера В ИГРЕ (по рендеру) и какой у него ящик. Раз на кусок — для сверки с ящиком.
        private readonly HashSet<int> _sized = new HashSet<int>();
        private void LogNeckLogs(ProductDef neck)
        {
            if (!Log) return;
            FoodWholeSlicer[] logs = FindObjectsByType<FoodWholeSlicer>(FindObjectsSortMode.None);
            for (int i = 0; i < logs.Length; i++)
            {
                FoodWholeSlicer w = logs[i];
                if (w == null || _sized.Contains(w.GetInstanceID())) continue;
                FoodPiece p = w.GetComponent<FoodPiece>();
                if (p == null || p.ProductId != neck.Id) continue;
                _sized.Add(w.GetInstanceID());
                Renderer r = w.GetComponentInChildren<Renderer>();
                Transform model = w.transform.Find("Model");
                Vector3 sz = r != null ? r.bounds.size : Vector3.zero;
                var own = w.GetComponent<Supply.SupplyOwnCrate>();
                string crate = own != null && own.Crate != null && own.Crate.GetComponent<Supply.SupplyCrate>() != null
                    ? $", ящик «{own.Crate.name}» внутри {own.Crate.GetComponent<Supply.SupplyCrate>().InnerSize.x:0.0} м в длину" : ", своего ящика нет";
                Debug.Log($"[Шашлык] кусок шеи в игре: {Mathf.Max(sz.x, sz.z):0.00} м в длину × {sz.y:0.00} м (Model → Scale {(model != null ? model.localScale.x : w.transform.localScale.x):0.##}, корень {w.transform.localScale.x:0.##}){crate}", w);
            }
            if (_sized.Count > 500) _sized.Clear();
        }

        /// <summary>Продукт «Свиная шея» (ищем раз в 3 с, пока его нет — меню Шашлык → 1).</summary>
        private ProductDef Neck()
        {
            if (_neck != null) return _neck;
            if (Time.time < _neckLookAt) return null;
            _neckLookAt = Time.time + 3f;
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return null;
            string want = SH.Neck.ToLowerInvariant();
            for (int id = 1; id < 4096; id++)
            {
                ProductDef p = db.Get((ushort)id);
                if (p != null && !string.IsNullOrEmpty(p.Title) && p.Title.Trim().ToLowerInvariant() == want) { _neck = p; break; }
            }
            return _neck;
        }

        private void ServerNeckPortions(ProductDef neck)
        {
            MeatCut[] cuts = FindObjectsByType<MeatCut>(FindObjectsSortMode.None);
            for (int i = 0; i < cuts.Length; i++)
            {
                MeatCut c = cuts[i];
                if (c == null || !c.IsServerInitialized || c.IsConsumed) continue;
                if (c.ProductId != neck.Id) continue;
                // ломоть — не больше 12 порций (пила нужна); целый кусок свиньи из доставки — сколько в нём есть
                int n = Mathf.Clamp(ShredderStation.MeatAmount(c), 1, c.IsSlab ? SH.MaxPortionsPerSlice : 255);
                if (c.Count == n) continue;
                c.ServerSetCount(n);
                if (Log && (!_logged.TryGetValue(c, out int was) || was != n))
                {
                    _logged[c] = n;
                    Debug.Log($"[Шашлык] «{c.name}»: свиная шея — {n} порц. по объёму", c);
                }
            }
            if (_logged.Count > 200) _logged.Clear();
        }
    }
}
