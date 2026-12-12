#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using CatCooks.Food.Supply;
using FishNet.Object;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Food
{
    internal sealed class SherbetCinnamonStock
    {
        internal ProductDef Stick { get; private set; }
        internal ProductDef Ground { get; }
        internal NetworkObject Prefab { get; }
        internal int PowderPerStick { get; }
        internal bool PowderYieldKnown { get; }

        private SherbetCinnamonStock(ProductDef stick, ProductDef ground, NetworkObject prefab, int powder)
        {
            Stick = stick;
            Ground = ground;
            Prefab = prefab;
            PowderYieldKnown = powder > 0;
            PowderPerStick = Mathf.Max(1, powder);
        }

        internal static SherbetCinnamonStock Find(List<SupplyCatalog> catalogs)
        {
            SherbetCinnamonStock unbound = null;
            foreach (SupplyCatalog catalog in catalogs)
                foreach (SupplyCatalog.Entry entry in catalog.Entries)
                {
                    if (entry == null) continue;
                    SherbetCinnamonStock match = Read(entry.Prefab, entry.Product);
                    if (match?.Stick != null) return match;
                    unbound ??= match;
                }

            var candidates = new HashSet<string>(AssetDatabase.FindAssets("Cinnamon t:Prefab"));
            candidates.UnionWith(AssetDatabase.FindAssets("корица t:Prefab"));
            candidates.UnionWith(AssetDatabase.FindAssets("кориц t:Prefab"));
            foreach (string guid in candidates)
            {
                GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                SherbetCinnamonStock match = Read(asset != null ? asset.GetComponent<NetworkObject>() : null, null);
                if (match?.Stick != null) return match;
                unbound ??= match;
            }
            if (unbound != null)
                foreach (string guid in AssetDatabase.FindAssets("t:ProductDef"))
                {
                    ProductDef product = AssetDatabase.LoadAssetAtPath<ProductDef>(AssetDatabase.GUIDToAssetPath(guid));
                    if (IsWhole(product)) { unbound.Stick = product; break; }
                }
            return unbound;
        }

        internal void EnsureProduct(ProductDef product)
        {
            Stick = product;
            if (!Prefab.TryGetComponent(out FoodPiece piece)) return;
            SerializedProperty assigned = new SerializedObject(piece).FindProperty("_product");
            if (assigned == null || assigned.objectReferenceValue != null) return;
            string path = AssetDatabase.GetAssetPath(Prefab);
            if (string.IsNullOrEmpty(path)) return;
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var fields = new SerializedObject(root.GetComponent<FoodPiece>());
                SerializedProperty definition = fields.FindProperty("_product");
                if (definition == null || definition.objectReferenceValue != null) return;
                definition.objectReferenceValue = product;
                fields.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        private static SherbetCinnamonStock Read(NetworkObject prefab, ProductDef catalogProduct)
        {
            if (prefab == null) return null;
            MonoBehaviour handler = Array.Find(prefab.GetComponentsInChildren<MonoBehaviour>(true),
                component => component != null && component.GetType().Name == "CinnamonStick");
            if (handler == null) return null;

            ProductDef stick = IsWhole(catalogProduct) ? catalogProduct : null;
            if (stick == null && prefab.TryGetComponent(out FoodPiece piece))
            {
                var fields = new SerializedObject(piece);
                var product = fields.FindProperty("_product")?.objectReferenceValue as ProductDef;
                if (IsWhole(product)) stick = product;
            }

            ProductDef ground = null;
            int powder = 0;
            SerializedProperty field = new SerializedObject(handler).GetIterator();
            for (bool enter = true; field.NextVisible(enter); enter = false)
            {
                if (field.propertyType == SerializedPropertyType.ObjectReference &&
                    field.objectReferenceValue is ProductDef product)
                {
                    if (IsGround(product)) ground ??= product;
                    else if (IsWhole(product)) stick ??= product;
                }
                if (field.propertyType == SerializedPropertyType.Integer && field.intValue > 0 &&
                    IsPowderYieldField(field.name)) powder = field.intValue;
            }
            return new SherbetCinnamonStock(stick, ground, prefab, powder);
        }

        private static bool IsWhole(ProductDef product) =>
            product != null && product.Id != 0 && NameOf(product).Contains("кориц") && !IsGround(product);

        private static bool IsGround(ProductDef product)
        {
            string name = NameOf(product);
            return product.Id != 0 && name.Contains("кориц") &&
                (name.Contains("молот") || name.Contains("порош") || name.Contains("пыл") ||
                 name.Contains("дроб") || name.Contains("измельч") || name.Contains("терт") || name.Contains("тёрт"));
        }

        private static string NameOf(ProductDef product) => (product.Title ?? "").Trim().ToLowerInvariant();

        private static bool IsPowderYieldField(string field)
        {
            string name = field.TrimStart('_').ToLowerInvariant();
            return name == "powderportions" || name == "dustportions" || name == "groundportions" ||
                name == "crushportions" || name == "powderyield" || name == "powdercount" ||
                name == "dustcount" || name == "yieldportions" || name == "portionsperstick" ||
                name == "crushedportions" || name == "groundyield";
        }
    }
}
#endif
