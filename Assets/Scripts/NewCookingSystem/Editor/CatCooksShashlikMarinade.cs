using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;
using SH = CatCooks.Food.CookRecipeBook.Shashlik;

namespace CatCooks.Food
{
    /// <summary>
    /// v170: ШАШЛЫК → 6. Маринад кусками — продукт «Лук маринованный».
    ///
    /// После перемешивания маринада мясо и кольца лука остаются в таре кусками (не кучкой «кубиков»):
    /// шея → «Мясо в маринаде» → «Шашлык маринованный», кольца лука → «Лук маринованный».
    /// Этот пункт создаёт продукт для колец и пересобирает FoodDatabase. Нажать один раз и СОХРАНИТЬ СЦЕНУ.
    /// Без него всё работает, только кольца остаются «Луком репчатым» (на шампуре — «лук без маринада», без крапинок).
    /// </summary>
    public static class CatCooksShashlikMarinade
    {
        [MenuItem("CatCooks/Блюда/Гриль/Шашлык/6. Маринад кусками: продукт «Лук маринованный»", priority = 346)]
        public static void Make()
        {
            var log = new StringBuilder("ШАШЛЫК → 6 (маринад кусками)\n");
            ProductDef onion = DS.Find(SH.Onion);
            if (onion == null) { Debug.LogWarning("✖ нет продукта «Лук репчатый» — без него маринада нет"); return; }
            FoodGroupDef g = onion.Group;
            if (g == null) g = DS.GroupOf(SH.Onion);
            string dir = DS.ProductsDir();
            ushort next = (ushort)(DS.MaxId() + 1);
            ProductDef om = DS.Ensure(SH.OnionMarinated, g, new Color(0.93f, 0.80f, 0.74f), onion.Size, true, dir, ref next, log);
            if (om == null) { Debug.LogWarning(log.ToString()); return; }
            if (om.DebrisColor.a < 0.01f) om.DebrisColor = new Color(0.93f, 0.80f, 0.74f, 1f);
            if (om.Solid) om.Solid = false;
            if (om.BaseColor.a < 0.01f) om.BaseColor = new Color(0.93f, 0.80f, 0.74f, 1f);
            EditorUtility.SetDirty(om);
            AssetDatabase.SaveAssets();

            FoodDatabase db = Object.FindFirstObjectByType<FoodDatabase>();
            if (db != null)
            {
                db.CollectFromProject();
                EditorUtility.SetDirty(db);
                EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
                log.AppendLine("✔ FoodDatabase пересобран — СОХРАНИ СЦЕНУ");
            }
            else log.AppendLine("⚠ в сцене нет FoodDatabase — открой игровую сцену и повтори");

            Shader sh = Resources.Load<Shader>(ShashlikMarinadeLook.ShaderResource);
            log.AppendLine(sh != null ? "✔ шейдер маринада на кусках на месте (Resources/ShashlikMarinadeCoat)"
                                      : "✖ нет шейдера Resources/ShashlikMarinadeCoat.shader — крапинок перца/соли не будет");
            log.AppendLine("\nКАК ТЕПЕРЬ: в тару — куски шеи, кольца лука, соль, перец, лимон дольками → перемешать 3 с.");
            log.AppendLine("Куски остаются собой, на них маринад (блеск, перец, соль). Ждать 2 игровых часа → «Шашлык маринованный».");
            log.AppendLine("Шампур: ЛКМ по куску мяса / кольцу лука — нанизать его; ЛКМ по таре — само: мясо, лук, мясо, лук, мясо.");
            Debug.Log(log.ToString());
        }
    }
}
