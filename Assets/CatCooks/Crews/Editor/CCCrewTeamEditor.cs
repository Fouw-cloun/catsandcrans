#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace CatCooks.Crews.Editor
{
    /// <summary>
    /// v150. Редактор бригады в сцене: площадка (коробка), точки работ (оранжевые — щёлкни и двигай стрелками),
    /// места реквизита (поля «…At» — голубые: склад, бочка, трансформатор…). Кнопки: добавить / убрать точку, расставить по кругу.
    /// </summary>
    [CustomEditor(typeof(CCCrewTeam), true)]
    public sealed class CCCrewTeamEditor : UnityEditor.Editor
    {
        private int _sel = -1;
        private string _selField;

        public override void OnInspectorGUI()
        {
            var t = (CCCrewTeam)target;
            EditorGUILayout.HelpBox("Точки работ и места реквизита двигаются в сцене: щёлкни шарик — появятся стрелки.\n" +
                                    "Оранжевые — точки работ (по порядку), голубые — места (склад, бочка, трансформатор…).", MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("+ точка"))
                {
                    Undo.RecordObject(t, "Точка бригады");
                    Vector3 last = t.Points.Count > 0 ? t.Points[t.Points.Count - 1] : Vector3.zero;
                    t.Points.Add(last + new Vector3(3f, 0f, 0f));
                    _sel = t.Points.Count - 1; _selField = null;
                    EditorUtility.SetDirty(t);
                }
                GUI.enabled = t.Points.Count > 0;
                if (GUILayout.Button("− последняя"))
                {
                    Undo.RecordObject(t, "Точка бригады");
                    t.Points.RemoveAt(t.Points.Count - 1);
                    _sel = -1;
                    EditorUtility.SetDirty(t);
                }
                GUI.enabled = true;
                if (GUILayout.Button("по кругу"))
                {
                    Undo.RecordObject(t, "Точки бригады");
                    int n = Mathf.Max(3, t.Points.Count);
                    float r = Mathf.Min(t.ZoneSize.x, t.ZoneSize.z) * 0.32f;
                    t.Points.Clear();
                    for (int i = 0; i < n; i++)
                    {
                        float a = i * Mathf.PI * 2f / n;
                        t.Points.Add(new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
                    }
                    EditorUtility.SetDirty(t);
                }
                if (GUILayout.Button("в линию"))
                {
                    Undo.RecordObject(t, "Точки бригады");
                    int n = Mathf.Max(3, t.Points.Count);
                    float len = t.ZoneSize.x * 0.8f;
                    t.Points.Clear();
                    for (int i = 0; i < n; i++) t.Points.Add(new Vector3(-len * 0.5f + len * i / (n - 1), 0f, 0f));
                    EditorUtility.SetDirty(t);
                }
            }
            if (GUILayout.Button("Выделить котов бригады"))
            {
                var list = new System.Collections.Generic.List<Object>();
                foreach (CCCrewCat c in t.Cats) if (c != null) list.Add(c.gameObject);
                if (list.Count > 0) Selection.objects = list.ToArray();
            }
            EditorGUILayout.Space();
            DrawDefaultInspector();
        }

        private void OnSceneGUI()
        {
            var t = (CCCrewTeam)target;
            Transform tr = t.transform;
            // точки работ
            for (int i = 0; i < t.Points.Count; i++)
            {
                Vector3 w = tr.TransformPoint(t.Points[i]);
                float size = HandleUtility.GetHandleSize(w) * 0.12f;
                Handles.color = new Color(1f, 0.6f, 0.1f);
                if (Handles.Button(w, Quaternion.identity, size, size * 1.2f, Handles.SphereHandleCap)) { _sel = i; _selField = null; }
                Handles.Label(w + Vector3.up * 0.5f, (i + 1).ToString());
                if (i > 0) Handles.DrawDottedLine(tr.TransformPoint(t.Points[i - 1]), w, 4f);
                if (_sel == i && _selField == null)
                {
                    EditorGUI.BeginChangeCheck();
                    Vector3 nw = Handles.PositionHandle(w, Quaternion.identity);
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(t, "Точка бригады");
                        t.Points[i] = tr.InverseTransformPoint(nw);
                        EditorUtility.SetDirty(t);
                    }
                }
            }
            // места реквизита: поля Vector3 с именем «…At»
            serializedObject.Update();
            SerializedProperty it = serializedObject.GetIterator();
            bool enter = true;
            while (it.NextVisible(enter))
            {
                enter = false;
                if (it.propertyType != SerializedPropertyType.Vector3 || !it.name.EndsWith("At")) continue;
                Vector3 w = tr.TransformPoint(it.vector3Value);
                float size = HandleUtility.GetHandleSize(w) * 0.12f;
                Handles.color = new Color(0.3f, 0.85f, 1f);
                if (Handles.Button(w, Quaternion.identity, size, size * 1.2f, Handles.CubeHandleCap)) { _selField = it.name; _sel = -1; }
                Handles.Label(w + Vector3.up * 0.5f, it.displayName);
                if (_selField == it.name)
                {
                    EditorGUI.BeginChangeCheck();
                    Vector3 nw = Handles.PositionHandle(w, Quaternion.identity);
                    if (EditorGUI.EndChangeCheck()) it.vector3Value = tr.InverseTransformPoint(nw);
                }
            }
            serializedObject.ApplyModifiedProperties();
            Handles.color = new Color(0.3f, 0.9f, 1f, 0.5f);
            Handles.DrawWireCube(tr.position, t.ZoneSize);
        }
    }
}
#endif
