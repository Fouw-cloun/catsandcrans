using System.Collections.Generic;
using System.Text;
using CatCooks.Food;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// v93. МАССЫ ПРЕДМЕТОВ — чтобы ничего не летало как пушинка и не давило соседей как гиря.
///
/// Что было (скан репозитория 25.11): у 92 из 161 префаба и у большинства предметов сцены масса = 1 (значение Unity по умолчанию):
/// мешок муки, бидон, отбойник, лестница, поддон, газовый баллон, печь-бочка весили как картофелина.
/// Кастрюля Pot_new весила 18 ГРАММ — 20 картофелин по 1 кг в ней трясли и подбрасывали саму кастрюлю (решатель не терпит разницу ×1000).
/// Шампиньон весил 20 кг, лук со стрелкой — 5 кг.
///
/// Что трогаем (настроенные руками массы не трогаем):
///   • масса ровно 1 (по умолчанию) — ставим по таблице ниже;
///   • масса меньше 0.1 кг у крупного предмета — «пушинка»;
///   • явные ошибки (шампиньон 20, лук 5).
/// Не трогаем: технику, тачку, крюк крана, туши на кране, кучки еды, яйца (масса яйца считается в коде), всё тяжелее 150 кг.
///
/// Меню: CatCooks → Физика → 1. Массы: проверка (ничего не меняет) / 2. Массы: применить (все префабы + открытые сцены).
/// После «применить» — сохрани сцену. Отчёт — в консоли (что было → что стало и почему).
/// </summary>
public static class CatCooksMassSetup
{
    [MenuItem("CatCooks/Физика/1. Массы: проверка (ничего не меняет)", priority = 1)]
    public static void Check() => Run(false);

    [MenuItem("CatCooks/Физика/2. Массы: применить (префабы + открытые сцены)", priority = 2)]
    public static void Apply()
    {
        if (!EditorUtility.DisplayDialog("Массы предметов", "Проставить массы всем префабам и предметам открытых сцен?\nНастроенные руками (не 1) не трогаются.", "Применить", "Отмена")) return;
        Run(true);
    }

    // ───────────────────────── правила ─────────────────────────

    /// <summary>Не трогаем вообще (у них своя физика / масса считается в коде).</summary>
    private static readonly string[] SkipTypes =
    {
        "NetworkVehicle", "VehicleItem", "TrackedVehicle", "WheeledVehicle", "RoadRollerVehicle", "WaterproofRollItem",
        "PushCart", "CartRig", "CartBalance", "CraneHook", "CCMobileHookGuide", "FoodHeap", "CatThief", "MeatCut", "EggItem",
        "NozzleGunItem", "FoodCarcass", "CCCarcassSling", "ExcavatorVehicle", "PlayerController", "FirstPersonController",
        "RigidbodyPrediction", "MoveRandomlyPhysics"
    };

    /// <summary>По компоненту на предмете (тип → кг). Первое совпадение.</summary>
    private static readonly (string type, float kg)[] ByType =
    {
        ("JackhammerItem", 14f), ("SledgehammerItem", 6f), ("ChainsawItem", 6f), ("AngleGrinderItem", 2.5f), ("HandsawItem", 0.8f),
        ("WrenchItem", 0.8f), ("MixerItem", 2.5f), ("PliersItem", 0.5f), ("NailGunItem", 2.5f), ("NailBoxItem", 2f), ("NailProjectile", 0.1f),
        ("WeldingTorchItem", 0.8f), ("WeldingStation", 30f), ("CooperativeCarry", 30f), ("VacuumStation", 8f), ("VacuumNozzleSucker", 1.2f),
        ("HoseRingItem", 0.5f), ("FoldingLadderItem", 8f), ("BlowTorchItem", 0.4f), ("RoofingTorchItem", 1.5f), ("TorchGasCylinder", 8f),
        ("DoughSpatulaItem", 0.4f), ("FoilRollItem", 2f), ("PotLidItem", 0.8f), ("BreadMold", 1.5f), ("BreakablePallet", 15f), ("HeavyCarry", 15f),
        ("HydrantCapItem", 0.8f), ("PlankStackItem", 2f), ("BonfireFuel", 2f), ("BakeOven", 40f), ("HammerItem", 1f),
        ("MilkCanItem", 15f), ("BulkSack", 12f), ("SupplySackThrow", 12f), ("SupplyEggTray", 15f), ("HerbBunchItem", 0.2f),
        ("PowderShakerItem", 0.5f), ("LiquidDoseJarItem", 0.8f), ("SpongePiece", 1.6f),
    };

    /// <summary>По имени объекта / продукта / тары (слово → кг). Первое совпадение. Нижний регистр, латиница и кириллица.</summary>
    private static readonly (string word, float kg)[] ByName =
    {
        // еда (целые штуки) — первой: «potato» не должна попасть в «pot», «pampushka» — в «pan»
        ("капуст", 2f), ("kapust", 2f), ("cabbage", 2f), ("картоф", 0.6f), ("kartosh", 0.6f), ("potato", 0.6f),
        ("морков", 0.4f), ("morkov", 0.4f), ("carrot", 0.4f), ("свёкл", 0.6f), ("свекл", 0.6f), ("svekl", 0.6f),
        ("помидор", 0.4f), ("pomidor", 0.4f), ("tomato", 0.4f), ("шампин", 0.15f), ("shampin", 0.15f), ("champign", 0.15f),
        ("зубчик", 0.15f), ("чеснок", 0.3f), ("chesnok", 0.3f), ("garlic", 0.3f),
        ("slice", 0.15f), ("ломтик", 0.15f), ("luk_", 0.5f), ("лук", 0.5f), ("onion", 0.5f), ("look", 0.5f),
        ("pampushka", 0.3f), ("пампушк", 0.3f), ("pod_", 0.8f), ("какао", 0.8f), ("pulp", 0.3f), ("мякот", 0.3f),
        ("baguette", 0.6f), ("багет", 0.6f), ("loaf", 0.8f), ("буханк", 0.8f), ("хлеб", 0.8f), ("doughball", 0.8f), ("тесто", 0.8f),
        ("cube", 0.3f), ("кубик", 0.3f),
        // тара
        ("кружк", 0.4f), ("mug", 0.4f), ("тарелк", 0.6f), ("plate", 0.6f), ("bowl", 1f), ("миск", 1f),
        ("сковор", 2.5f), ("skillet", 2.5f), ("кастрюл", 4f), ("pot_", 4f), ("pot ", 4f), ("bucket", 3f), ("ведр", 3f),
        // инструменты без своего скрипта
        ("шлифмашин", 2.5f), ("sander", 2.5f), ("vibrator", 3f), ("вибратор", 3f), ("shovel", 2.5f), ("лопат", 2.5f), ("shelma", 0.6f), ("мастерок", 0.6f), ("trowel", 0.6f),
        ("sledge", 6f), ("кувалд", 6f), ("cylinder", 15f), ("баллон", 15f), ("valve", 0.5f), ("вентил", 0.5f), ("bellows", 3f),
    };

    /// <summary>Явные ошибки: имя → кг, даже если масса не 1.</summary>
    private static readonly (string word, float kg)[] Outliers =
    {
        ("champignon", 0.15f), ("shampinony", 0.15f), ("шампин", 0.15f), ("luk_so_strelkoy", 0.5f), ("лук со стрелкой", 0.5f),
    };

    // ───────────────────────── проход ─────────────────────────

    private struct Change { public string Where; public float From, To; public string Why; }

    private static void Run(bool apply)
    {
        var log = new StringBuilder(apply ? "ФИЗИКА → Массы: ПРИМЕНИТЬ\n" : "ФИЗИКА → Массы: проверка (ничего не меняется)\n");
        var changes = new List<Change>();
        int prefabs = 0, bodies = 0, skipped = 0;
        string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" });
        try
        {
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (path.Contains("/FishNet/") || path.Contains("/Demos/")) continue;
                GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset == null || asset.GetComponentInChildren<Rigidbody>(true) == null) continue;
                if (HasSkipType(asset)) continue;                                   // вор, техника… — и не грузим (у вора битый вложенный префаб)
                if (EditorUtility.DisplayCancelableProgressBar("Массы", path, i / (float)guids.Length)) break;
                prefabs++;
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    bool dirty = false;
                    foreach (Rigidbody rb in root.GetComponentsInChildren<Rigidbody>(true))
                    {
                        bodies++;
                        // тело из вложенного префаба правится в его собственном префабе (иначе — лишние оверрайды)
                        if (PrefabUtility.GetCorrespondingObjectFromSource(rb) != null) continue;
                        if (!Decide(rb, out float kg, out string why)) { skipped++; continue; }
                        changes.Add(new Change { Where = path + (rb.gameObject != root ? " → " + rb.name : ""), From = rb.mass, To = kg, Why = why });
                        if (apply) { rb.mass = kg; dirty = true; }
                    }
                    if (dirty) PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
        }
        finally { EditorUtility.ClearProgressBar(); }

        // открытые сцены: предметы, которые не из префаба (префабные правятся в своих префабах выше)
        for (int s = 0; s < EditorSceneManager.sceneCount; s++)
        {
            var scene = EditorSceneManager.GetSceneAt(s);
            if (!scene.isLoaded) continue;
            bool sceneDirty = false;
            foreach (GameObject go in scene.GetRootGameObjects())
                foreach (Rigidbody rb in go.GetComponentsInChildren<Rigidbody>(true))
                {
                    bodies++;
                    if (PrefabUtility.IsPartOfPrefabInstance(rb) && !HasMassOverride(rb)) continue;
                    if (!Decide(rb, out float kg, out string why)) { skipped++; continue; }
                    changes.Add(new Change { Where = scene.name + ": " + PathOf(rb.transform), From = rb.mass, To = kg, Why = why });
                    if (apply) { Undo.RecordObject(rb, "Массы предметов"); rb.mass = kg; EditorUtility.SetDirty(rb); sceneDirty = true; }
                }
            if (sceneDirty) EditorSceneManager.MarkSceneDirty(scene);
        }
        if (apply) AssetDatabase.SaveAssets();

        log.AppendLine($"Префабов с телами: {prefabs}, тел всего: {bodies}, менять: {changes.Count}, оставлено как есть / не наше: {skipped}\n");
        changes.Sort((a, b) => string.CompareOrdinal(a.Where, b.Where));
        foreach (Change c in changes) log.AppendLine($"  {(apply ? "✔" : "→")} {c.Where}: {c.From:0.###} → {c.To:0.###} кг  ({c.Why})");
        if (apply) log.AppendLine("\nГотово. Сохрани сцену (Ctrl+S).");
        else log.AppendLine("\nЭто проверка. Применить — «CatCooks → Физика → 2».");
        Debug.Log(log.ToString());
    }

    private static bool HasSkipType(GameObject go)
    {
        foreach (MonoBehaviour mb in go.GetComponentsInChildren<MonoBehaviour>(true))
            if (mb != null && System.Array.IndexOf(SkipTypes, mb.GetType().Name) >= 0) return true;
        return false;
    }

    private static bool HasMassOverride(Rigidbody rb)
    {
        PropertyModification[] mods = PrefabUtility.GetPropertyModifications(rb);
        if (mods == null) return false;
        foreach (PropertyModification m in mods) if (m.target is Rigidbody && m.propertyPath == "m_Mass") return true;
        return false;
    }

    private static string PathOf(Transform t)
    {
        string p = t.name;
        for (Transform x = t.parent; x != null; x = x.parent) p = x.name + "/" + p;
        return p;
    }

    /// <summary>Нужно ли менять массу и на сколько.</summary>
    private static bool Decide(Rigidbody rb, out float kg, out string why)
    {
        kg = rb.mass; why = "";
        GameObject go = rb.gameObject;
        var types = new List<string>();
        foreach (MonoBehaviour mb in go.GetComponentsInParent<MonoBehaviour>(true)) if (mb != null) types.Add(mb.GetType().Name);
        foreach (MonoBehaviour mb in go.GetComponents<MonoBehaviour>()) if (mb != null && !types.Contains(mb.GetType().Name)) types.Add(mb.GetType().Name);
        foreach (string t in SkipTypes) if (types.Contains(t)) return false;
        if (rb.mass >= 150f) return false;                                     // техника, туши на кране, большие ящики — настроены
        bool item = types.Contains("PickupItem") || HasBase(go, "InteractableItem");
        if (rb.isKinematic && !item) return false;                              // платформы и прочая неподвижность

        string names = Names(go);
        foreach (var o in Outliers)
            if (names.Contains(o.word) && Mathf.Abs(rb.mass - o.kg) > 0.01f) { kg = o.kg; why = "явная ошибка: «" + o.word + "»"; return true; }

        bool isDefault = Mathf.Abs(rb.mass - 1f) < 1e-4f;
        bool feather = rb.mass < 0.1f && Size(go) > 0.12f;
        if (!isDefault && !feather) return false;                               // настроено руками — не трогаем

        float target = -1f;
        foreach (var r in ByType) if (types.Contains(r.type)) { target = r.kg; why = r.type; break; }
        if (target < 0f)
            foreach (var r in ByName) if (names.Contains(r.word)) { target = r.kg; why = "по имени «" + r.word + "»"; break; }
        if (target < 0f)
        {
            float vol = Volume(go);
            if (types.Contains("Cookware")) { target = Mathf.Clamp(vol * 150f, 0.4f, 60f); why = $"тара по размеру ({vol * 1000f:0.#} л)"; }
            else if (types.Contains("FoodPiece") || types.Contains("FoodItem")) { target = Mathf.Clamp(vol * 600f, 0.15f, 1.5f); why = $"еда по размеру ({vol * 1000f:0.##} л)"; }
            else if (item) { target = Mathf.Clamp(vol * 300f, 0.3f, 30f); why = $"предмет по размеру ({vol * 1000f:0.#} л)"; }
            else return false;
        }
        target = Mathf.Round(target * 100f) / 100f;
        if (Mathf.Abs(target - rb.mass) < 0.01f) return false;
        kg = target;
        if (feather) why = "пушинка " + rb.mass.ToString("0.###") + " кг; " + why;
        return true;
    }

    private static bool HasBase(GameObject go, string baseName)
    {
        foreach (MonoBehaviour mb in go.GetComponentsInParent<MonoBehaviour>(true))
            for (System.Type t = mb != null ? mb.GetType() : null; t != null; t = t.BaseType)
                if (t.Name == baseName) return true;
        return false;
    }

    /// <summary>Имя объекта и корня, название продукта (Food Piece) и тары (Cookware) — одной строкой в нижнем регистре.</summary>
    private static string Names(GameObject go)
    {
        var sb = new StringBuilder();
        sb.Append(go.name).Append(' ').Append(go.transform.root.name).Append(' ');
        // v93b: только СВОЙ продукт куска и своё название тары (раньше цеплялись чужие ссылки: целый чеснок → «зубчик», в который он делится)
        FoodPiece fp = go.GetComponentInParent<FoodPiece>();
        if (fp != null)
        {
            SerializedProperty p = new SerializedObject(fp).FindProperty("_product");
            if (p != null && p.objectReferenceValue is ProductDef pd && pd.Title != null) sb.Append(pd.Title).Append(' ');
        }
        Cookware cw = go.GetComponentInParent<Cookware>();
        if (cw != null && cw.Def != null && cw.Def.Title != null) sb.Append(cw.Def.Title).Append(' ');
        if (fp == null)
            foreach (MonoBehaviour mb in go.GetComponents<MonoBehaviour>())           // мешки, банки, бидоны: продукт в своём поле
            {
                if (mb == null || mb is Cookware) continue;
                var so = new SerializedObject(mb);
                foreach (string n in new[] { "_product", "_milk", "_content" })
                {
                    SerializedProperty sp = so.FindProperty(n);
                    if (sp != null && sp.propertyType == SerializedPropertyType.ObjectReference && sp.objectReferenceValue is ProductDef pd2 && pd2.Title != null) sb.Append(pd2.Title).Append(' ');
                }
            }
        return sb.ToString().ToLowerInvariant();
    }

    /// <summary>v93b: габарит по ТВЁРДЫМ коллайдерам (рендеры у тары тянут за собой струи, жидкость, эффекты — выходили «тысячи литров»).
    /// Нет коллайдеров — по рендерам. Свои вложенные Rigidbody (ручка, крышка на шарнире) не считаем.</summary>
    private static Bounds BoundsOf(GameObject go)
    {
        bool has = false; Bounds b = new Bounds(go.transform.position, Vector3.zero);
        Rigidbody own = go.GetComponent<Rigidbody>();
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
        {
            if (c.isTrigger || !c.enabled) continue;
            if (own != null && c.attachedRigidbody != null && c.attachedRigidbody != own) continue;
            if (!has) { b = c.bounds; has = true; } else b.Encapsulate(c.bounds);
        }
        if (!has)
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
            }
        // защита от битого габарита (огромный коллайдер-зона): больше 3 м по стороне — не верим
        if (b.size.x > 3f || b.size.y > 3f || b.size.z > 3f) b.size = Vector3.Min(b.size, Vector3.one * 0.6f);
        return b;
    }

    private static float Size(GameObject go) { Vector3 s = BoundsOf(go).size; return Mathf.Max(s.x, Mathf.Max(s.y, s.z)); }

    /// <summary>Объём по габаритам, м³ (у вытянутых и полых предметов — с поправкой на «пустоту» 0.5).</summary>
    private static float Volume(GameObject go) { Vector3 s = BoundsOf(go).size; return s.x * s.y * s.z * 0.5f; }
}
