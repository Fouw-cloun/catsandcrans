#if UNITY_EDITOR
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;

namespace CatCooks.Food
{
    /// <summary>v68. Кот-едок из модели: выдели модель кота в сцене → меню. Ставит сеть, коллайдер и CatEater.</summary>
    public static class CatCooksEaterSetup
    {
        private static readonly string[] Bones =
        {
            "DEF-spine.006", "DEF-spine.004", "DEF-spine.003", "DEF-ear.L", "DEF-ear.R",
            "DEF-upper_arm.L", "DEF-upper_arm.R", "DEF-forearm.L", "DEF-forearm.R", "DEF-tail", "gamerig"
        };

        [MenuItem("CatCooks/Игра/Персонажи/1. Сделать кота-едока (выдели модель кота в сцене)", priority = 400)]
        public static void MakeEater()
        {
            var log = new StringBuilder();
            GameObject sel = Selection.activeGameObject;
            if (sel == null) { EditorUtility.DisplayDialog("Кот-едок", "Перетащи модель кота в сцену, выдели её и нажми ещё раз.", "Ок"); return; }
            // корень модели — объект, у которого «gamerig» прямой ребёнок (выше не лезем); иначе — что выделено
            Transform root = sel.transform;
            for (Transform x = sel.transform; x != null; x = x.parent) if (x.Find("gamerig") != null) { root = x; break; }
            GameObject go = root.gameObject;
            Undo.RegisterFullObjectHierarchyUndo(go, "Кот-едок");
            log.AppendLine($"Кот: «{go.name}»");

            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
                if (GameObjectUtility.GetStaticEditorFlags(t.gameObject) != 0) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);

            log.AppendLine("\nКОСТИ:");
            int found = 0;
            foreach (string b in Bones) { bool ok = Find(root, b) != null; if (ok) found++; log.AppendLine($"  {(ok ? "✔" : "✖")} {b}"); }
            if (found < 4) log.AppendLine("⚠ костей мало — это точно модель кота с ригом (gamerig, DEF-*)? Импорт: Rig → Generic или None, Optimize Game Objects — выкл.");

            if (go.GetComponent<FishNet.Object.NetworkObject>() == null) { Undo.AddComponent<FishNet.Object.NetworkObject>(go); log.AppendLine("\n＋ Network Object"); }

            Bounds b2 = new Bounds(root.position, Vector3.zero); bool any = false;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true)) { if (!any) { b2 = r.bounds; any = true; } else b2.Encapsulate(r.bounds); }
            CapsuleCollider cap = go.GetComponent<CapsuleCollider>();
            if (cap == null) cap = Undo.AddComponent<CapsuleCollider>(go);
            Vector3 c = root.InverseTransformPoint(b2.center);
            float s = Mathf.Max(1e-4f, Mathf.Abs(root.lossyScale.y));
            cap.center = c; cap.direction = 1;
            cap.height = b2.size.y / s;
            cap.radius = Mathf.Min(b2.extents.x, b2.extents.z) * 0.6f / s;
            log.AppendLine($"✔ коллайдер-капсула: рост {b2.size.y:0.00} м");

            Animator an = go.GetComponentInChildren<Animator>();
            if (an != null && an.runtimeAnimatorController == null) { an.enabled = false; log.AppendLine("✔ Animator без клипов — выключен (кот двигается процедурно)"); }

            if (go.GetComponent<CatEater>() == null) { Undo.AddComponent<CatEater>(go); log.AppendLine("＋ Cat Eater"); }
            EditorUtility.SetDirty(go);
            EditorSceneManager.MarkSceneDirty(go.scene);

            log.AppendLine("\nКАК ИГРАЕТСЯ:");
            log.AppendLine("  • кот стоит, дышит, машет хвостом, смотрит на ближайшего повара;");
            log.AppendLine("  • поставь (G) или брось тарелку с едой ему в лапы — жёлтый круг перед котом (выдели кота — видно в сцене);");
            log.AppendLine("  • ест ~7 с (лапы держат тарелку), потом оценка ★ и реакция: радуется / морщится / просит пить / держится за живот;");
            log.AppendLine("  • пустую тарелку ставит перед собой. Счёт смены — справа вверху.");
            log.AppendLine("⚠ Если кот держит тарелку спиной — в Cat Eater галочка «Faces Back». Если лапы гнутся не туда — скажи, поменяю оси.");
            log.AppendLine("Сохрани сцену.");
            Debug.Log("[Кот-едок]\n" + log, go);
            DS.Done("Кот-едок", log);
            Selection.activeGameObject = go;
        }

        private static Transform Find(Transform t, string n)
        {
            foreach (Transform x in t.GetComponentsInChildren<Transform>(true)) if (x.name == n) return x;
            return null;
        }
    }
}
#endif
