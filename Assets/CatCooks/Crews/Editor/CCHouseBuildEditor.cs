#if UNITY_EDITOR
using System.Collections.Generic;
using CatCooks.Level;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Crews.Editor
{
    /// <summary>
    /// Инспектор стройки (v98): чертёж теперь рисуется в карте самого дома («Призрачный режим»).
    /// Здесь — сводка по этажам, характер стройки и перенос старого списка клеток v97 в призраки дома.
    /// </summary>
    [CustomEditor(typeof(CCHouseBuild))]
    public sealed class CCHouseBuildEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var b = (CCHouseBuild)target;
            CityModuleHouse h = b.House;
            EditorGUILayout.Space();
            if (h == null) { EditorGUILayout.HelpBox("Назначь дом (House).", MessageType.Warning); return; }
            h.Reindex();

            EditorGUILayout.LabelField("ЧЕРТЁЖ (призраки в карте дома)", EditorStyles.boldLabel);
            var perFloor = new SortedDictionary<int, int[]>();
            int cells = 0;
            foreach (CityModuleHouse.Cell c in h.Cells)
            {
                if (c == null || !c.IsGhost) continue;
                cells++;
                if (!perFloor.TryGetValue(c.Y, out int[] a)) perFloor[c.Y] = a = new int[7];
                a[6]++;
                for (int i = 0; i < 6; i++) if ((c.GhostParts & (1 << i)) != 0) a[i]++;
            }
            if (cells == 0)
                EditorGUILayout.HelpBox("В доме нет призраков. Выдели дом → включи «◇ Призрачный режим» → щёлкай клетки на карте (или «Этаж и выше → призрак», " +
                                        "или генератор «Стройка на этом доме»).", MessageType.Warning);
            else
            {
                foreach (var kv in perFloor)
                {
                    int[] a = kv.Value;
                    var parts = new List<string>();
                    for (int i = 0; i < 6; i++) if (a[i] > 0) parts.Add(CityModuleHouse.GhostPartNames[i].ToLower() + " " + a[i]);
                    EditorGUILayout.LabelField($"этаж {kv.Key}: клеток {a[6]} — {string.Join(", ", parts)}", EditorStyles.miniLabel);
                }
                EditorGUILayout.HelpBox("Порядок: снизу вверх; в клетке — колонны → балки → пол → плита → стены → трубы. Как строят каждую часть — Style (CCBuildStyle). " +
                                        "Кубик уровня (Seed) решает темп, порядок, места работы — итог пишется в консоль при старте сервера.", MessageType.None);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Открыть дом (карта)")) Selection.activeObject = h.gameObject;
                if (b.Style == null && GUILayout.Button("Создать характер стройки"))
                {
                    var st = ScriptableObject.CreateInstance<CCBuildStyle>();
                    System.IO.Directory.CreateDirectory("Assets/CatCooks/Crews/Styles");
                    string path = AssetDatabase.GenerateUniqueAssetPath("Assets/CatCooks/Crews/Styles/Характер стройки.asset");
                    AssetDatabase.CreateAsset(st, path);
                    AssetDatabase.SaveAssets();
                    Undo.RecordObject(b, "Характер стройки");
                    b.Style = st;
                    EditorUtility.SetDirty(b);
                    EditorGUIUtility.PingObject(st);
                }
            }

            if (b.Planned != null && b.Planned.Count > 0)
            {
                EditorGUILayout.Space();
                EditorGUILayout.HelpBox($"Есть старый чертёж v97: {b.Planned.Count} клеток. Он ещё работает, но лучше перенести в призраки дома.", MessageType.Info);
                if (GUILayout.Button("Перенести старый чертёж в призраки дома"))
                {
                    Undo.RecordObject(h, "Чертёж → призраки");
                    Undo.RecordObject(b, "Чертёж → призраки");
                    int n = 0;
                    foreach (Vector3Int k in b.Planned)
                    {
                        CityModuleHouse.Cell c = h.Find(k.x, k.y, k.z);
                        if (c == null || c.Locked) continue;
                        c.GhostParts = CityModuleHouse.GhostAll; n++;
                    }
                    b.Planned.Clear();
                    EditorUtility.SetDirty(h); EditorUtility.SetDirty(b);
                    CityModuleHouseEditor.RebuildAll(h);
                    Debug.Log($"[Стройка] перенесено в призраки дома: {n} клеток", h);
                }
            }
        }
    }
}
#endif
