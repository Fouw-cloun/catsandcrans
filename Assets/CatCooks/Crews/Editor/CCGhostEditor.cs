#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Crews.EditorTools
{
    /// <summary>Материал призрака для редактора (тот же, что в игре): Resources/CatCooksCrew/CrewGhost.mat, нет — создаётся.
    /// v99: старый (голубой, бледный) материал один раз перекрашивается в новый синий.</summary>
    public static class CCGhostEditor
    {
        public const string MatPath = "Assets/CatCooks/Crews/Resources/CatCooksCrew/CrewGhost.mat";
        private const string Version = "CrewGhost_v99";
        private static Material s_mat;

        public static Material GhostMaterial()
        {
            if (s_mat != null) return s_mat;
            s_mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            Shader sh = Shader.Find("CatCooks/Crew Ghost");
            if (s_mat == null)
            {
                if (sh == null) { Debug.LogWarning("[Призраки] нет шейдера «CatCooks/Crew Ghost» — призраки будут невидимы"); return null; }
                s_mat = new Material(sh) { name = Version };
                Directory.CreateDirectory(Path.GetDirectoryName(MatPath));
                AssetDatabase.CreateAsset(s_mat, MatPath);
            }
            if (!AssetDatabase.GetLabels(s_mat).Contains(Version))
            {
                if (sh != null) s_mat.shader = sh;
                s_mat.SetColor("_Color", new Color(0.18f, 0.45f, 1f, 1f));
                s_mat.SetColor("_Edge", new Color(0.55f, 0.85f, 1f, 1f));
                s_mat.SetFloat("_Alpha", 0.3f);
                s_mat.SetFloat("_Rim", 2.2f);
                s_mat.SetFloat("_Grid", 2f);
                s_mat.SetFloat("_Lines", 1.5f);
                s_mat.SetFloat("_Speed", 0.7f);
                s_mat.SetFloat("_Behind", 0.18f);
                AssetDatabase.SetLabels(s_mat, new[] { Version });
                EditorUtility.SetDirty(s_mat);
            }
            AssetDatabase.SaveAssets();
            return s_mat;
        }

        [MenuItem("CatCooks/Стройка/Бригады/Обновить синий материал призраков")]
        private static void Refresh()
        {
            s_mat = null;
            var m = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (m != null) AssetDatabase.SetLabels(m, new string[0]);
            Selection.activeObject = GhostMaterial();
        }
    }
}
#endif
