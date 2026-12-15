#if UNITY_EDITOR
using System;
using System.Text;
using CatCooks.Food.Tools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CatCooks.Food
{
    internal static partial class CatCooksPlovSupplySetup
    {
        private static PlovPot GetPlacementPot(GameObject selected) =>
            selected.GetComponentInParent<PlovPot>() ?? selected.GetComponentInChildren<PlovPot>(true);

        internal static bool RemoveKazanFromFire(GameObject selected, out string message)
        {
            PlovPot pot = selected != null ? GetPlacementPot(selected) : null;
            if (pot != null) return pot.TryRemoveFromFire(out message);
            message = "Выдели казан в сцене.";
            return false;
        }

        internal static bool IsKazanSelection(GameObject selected) =>
            selected != null && selected.scene.IsValid() && selected.scene.isLoaded &&
            (GetPlacementPot(selected) != null || FindKazanMesh(selected, "cauldron") != null);

        internal static CookwareDock SuggestKazanDock(GameObject selected)
        {
            if (!IsKazanSelection(selected)) return null;
            CookwareDock best = null;
            float distance = float.PositiveInfinity;
            foreach (BonfirePit pit in Object.FindObjectsByType<BonfirePit>(FindObjectsSortMode.None))
            {
                if (!pit.isActiveAndEnabled || pit.gameObject.scene != selected.scene) continue;
                CookwareDock dock = FireDock(pit);
                if (dock == null) continue;
                float next = (dock.transform.position - selected.transform.position).sqrMagnitude;
                if (next >= distance) continue;
                best = dock;
                distance = next;
            }
            if (best != null) return best;
            foreach (CookwareDock dock in Object.FindObjectsByType<CookwareDock>(FindObjectsSortMode.None))
            {
                if (!dock.isActiveAndEnabled || dock.gameObject.scene != selected.scene ||
                    !string.Equals(dock.name.Replace(" ", ""), "PotDock", StringComparison.OrdinalIgnoreCase)) continue;
                float next = (dock.transform.position - selected.transform.position).sqrMagnitude;
                if (next >= distance) continue;
                best = dock;
                distance = next;
            }
            return best;
        }

        internal static bool PlaceKazanAndLid(GameObject selected, CookwareDock dock, out string message, bool closeLid = true)
        {
            if (!IsKazanSelection(selected))
            {
                message = "Выдели в сцене казан или корень FBX с мешем cauldron.";
                return false;
            }
            if (dock == null || !dock.isActiveAndEnabled || dock.gameObject.scene != selected.scene)
            {
                message = "Выбери активную подставку Pot Dock из той же сцены.";
                return false;
            }
            PlovPot pot = GetPlacementPot(selected);
            if (EditorApplication.isPlaying)
            {
                if (pot != null) return pot.TryPlaceOnFire(dock, closeLid, out message);
                message = "Выйди из Play Mode и нажми кнопку, чтобы сначала настроить модель казана.";
                return false;
            }

            Undo.IncrementCurrentGroup();
            int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Поставить казан и крышку на костёр");
            try
            {
                var log = new StringBuilder("[Казан]\n");
                Cookware vessel = pot != null ? pot.GetComponent<Cookware>() : null;
                bool needsSetup = vessel == null || vessel.Def == null || vessel.InsideVolume == null ||
                    !vessel.TryGetComponent<CarriedContainer>(out _);
                if (needsSetup)
                {
                    vessel = SetupKazanHardware(selected, log);
                    pot = vessel.GetComponent<PlovPot>();
                }

                if (dock.transform.IsChildOf(vessel.transform))
                    throw new InvalidOperationException("Выбери точку костра, а не дочерний объект казана.");

                var socket = vessel.GetComponent<PotLidSocket>();
                if (socket == null || socket.Socket == vessel.transform)
                    throw new InvalidOperationException("У казана нет гнезда крышки. Запусти «2а. Настроить казан».");
                var socketFields = new SerializedObject(socket);
                PotLidItem lid = PlacementLid(socket, socketFields, log);
                SetDockCentre(vessel);
                SetPlacementUpright(vessel);
                AllowCookware(dock, vessel.Def);

                Physics.SyncTransforms();
                dock.GetPlacementPose(vessel, out Vector3 position, out Quaternion rotation);
                MovePlacementItem(vessel.transform, position, rotation, attached: false);

                socketFields.FindProperty("_assignedLid").objectReferenceValue = lid;
                socketFields.FindProperty("_attachOnStart").boolValue = true;
                socketFields.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(socket);
                var lidFields = new SerializedObject(lid);
                lidFields.FindProperty("_dynamicWhenDetached").boolValue = true;
                lidFields.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(lid);
                socket.GetLidPose(lid, out position, out rotation);
                MovePlacementItem(lid.transform, position, rotation, attached: true);

                var potFields = new SerializedObject(pot);
                potFields.FindProperty("_startingDock").objectReferenceValue = dock;
                potFields.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(pot);
                if (!needsSetup) EnsureKazanSceneObjects(vessel, lid, log);
                ConfigureKazanTest(vessel, log, dock);
                Physics.SyncTransforms();
                EditorSceneManager.MarkSceneDirty(vessel.gameObject.scene);
                if (needsSetup) AssetDatabase.SaveAssets();
                SceneView.RepaintAll();
                Undo.CollapseUndoOperations(undo);
                message = $"Казан и крышка стоят на «{dock.name}». Сохрани сцену.";
                Debug.Log(log.Append(message).ToString(), vessel);
                return true;
            }
            catch (Exception error)
            {
                Undo.RevertAllDownToGroup(undo);
                message = error.Message;
                Debug.LogException(error, selected);
                return false;
            }
        }

        private static PotLidItem PlacementLid(PotLidSocket socket, SerializedObject fields, StringBuilder log)
        {
            if (socket.AssignedLid != null) return socket.AssignedLid;
            if (fields.FindProperty("_startingLidPrefab").objectReferenceValue is GameObject prefab)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, socket.gameObject.scene);
                Undo.RegisterCreatedObjectUndo(instance, "Крышка казана");
                if (instance.TryGetComponent(out PotLidItem item)) return item;
                throw new InvalidOperationException("На префабе крышки нет Pot Lid Item.");
            }
            Cookware vessel = socket.GetComponent<Cookware>();
            FitLid(vessel, socket, FindKazanMesh(vessel.gameObject, "cap"), true, log);
            fields.Update();
            if (socket.AssignedLid != null) return socket.AssignedLid;
            throw new InvalidOperationException("Не удалось создать крышку казана.");
        }

        private static void SetDockCentre(Cookware vessel)
        {
            if (!vessel.TryGetComponent(out CookwareCavity cavity) || vessel.transform.Find("DockCenter") != null) return;
            var center = new GameObject("DockCenter");
            Undo.RegisterCreatedObjectUndo(center, "Центр чаши для стыковки");
            Undo.SetTransformParent(center.transform, vessel.transform, "Центр чаши для стыковки");
            Undo.RecordObject(center.transform, "Центр чаши для стыковки");
            center.transform.position = cavity.BottomWorld;
        }

        private static void SetPlacementUpright(Cookware vessel)
        {
            if (!vessel.TryGetComponent(out CookwareCavity cavity)) return;
            Quaternion rotation = Quaternion.FromToRotation(cavity.FrameWorld * Vector3.up, Vector3.up) * vessel.transform.rotation;
            var fields = new SerializedObject(vessel);
            fields.FindProperty("_uprightRot").quaternionValue = rotation;
            fields.FindProperty("_hasUpright").boolValue = true;
            fields.ApplyModifiedProperties();
            PrefabUtility.RecordPrefabInstancePropertyModifications(vessel);
        }

        private static void MovePlacementItem(Transform item, Vector3 position, Quaternion rotation, bool attached)
        {
            Undo.RecordObject(item, "Поза на костре");
            item.SetPositionAndRotation(position, rotation);
            PrefabUtility.RecordPrefabInstancePropertyModifications(item);
            if (item.TryGetComponent(out Rigidbody body))
            {
                Undo.RecordObject(body, "Зафиксировать на опоре");
                body.isKinematic = attached;
                body.useGravity = true;
                PrefabUtility.RecordPrefabInstancePropertyModifications(body);
            }
        }
    }

    internal sealed class PlovPlacementWindow : EditorWindow
    {
        private GameObject _kazan;
        private CookwareDock _dock;
        private string _message;
        private MessageType _messageType;

        [MenuItem("CatCooks/Блюда/Плов/2в. Поставить казан и крышку", false, 122)]
        private static void Open()
        {
            var window = GetWindow<PlovPlacementWindow>("Казан на костре");
            window.minSize = new Vector2(330f, 145f);
            window.OnSelectionChange();
        }

        private void OnSelectionChange()
        {
            if (CatCooksPlovSupplySetup.IsKazanSelection(Selection.activeGameObject))
            {
                if (_kazan == null || _kazan.scene != Selection.activeGameObject.scene) _dock = null;
                _kazan = Selection.activeGameObject;
            }
            Repaint();
        }

        private void OnGUI()
        {
            _kazan = (GameObject)EditorGUILayout.ObjectField("Казан", _kazan, typeof(GameObject), true);
            DrawPlacement(_kazan, ref _dock, ref _message, ref _messageType);
        }

        internal static void DrawPlacement(GameObject kazan, ref CookwareDock dock, ref string message, ref MessageType type)
        {
            CookwareDock activeDock = dock != null ? dock : CatCooksPlovSupplySetup.SuggestKazanDock(kazan);
            EditorGUI.BeginChangeCheck();
            var picked = (CookwareDock)EditorGUILayout.ObjectField("Подставка Pot Dock", activeDock, typeof(CookwareDock), true);
            if (EditorGUI.EndChangeCheck())
            {
                dock = picked;
                activeDock = picked;
                message = null;
            }
            if (GUILayout.Button("Поставить казан и крышку на костёр"))
            {
                bool ok = CatCooksPlovSupplySetup.PlaceKazanAndLid(kazan, activeDock, out message);
                type = ok ? MessageType.Info : MessageType.Error;
            }
            if (EditorApplication.isPlaying && GUILayout.Button("Снять казан с костра"))
            {
                bool ok = CatCooksPlovSupplySetup.RemoveKazanFromFire(kazan, out message);
                type = ok ? MessageType.Info : MessageType.Error;
            }
            if (EditorApplication.isPlaying && GUILayout.Button("Поставить казан на костёр"))
            {
                bool ok = CatCooksPlovSupplySetup.PlaceKazanAndLid(kazan, activeDock, out message, closeLid: false);
                type = ok ? MessageType.Info : MessageType.Error;
            }
            if (!EditorApplication.isPlaying && GUILayout.Button("Запустить тест кухни без Steam"))
                CatCooksKitchenPlay.StartLocal();
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, type);
        }
    }

    [CustomEditor(typeof(PlovPot))]
    internal sealed class PlovPotInspector : Editor
    {
        private CookwareDock _dock;
        private string _message;
        private MessageType _messageType;

        public override void OnInspectorGUI()
        {
            PlovPlacementWindow.DrawPlacement(((PlovPot)target).gameObject, ref _dock, ref _message, ref _messageType);
            DrawDefaultInspector();
        }
    }

    [CustomEditor(typeof(BonfireTestKeys))]
    internal sealed class BonfireTestKeysInspector : Editor
    {
        private string _status;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var configured = (KeyCode)serializedObject.FindProperty("_kazanSetupKey").intValue;
            KeyCode key = BonfireTestKeys.EffectiveKazanKey(configured);
            if (key != KeyCode.None) EditorGUILayout.LabelField("Поставить / снять казан", $"Ctrl+{key}");
            if (!EditorApplication.isPlaying) return;
            if (GUILayout.Button("Казан: поставить / снять"))
                _status = ((BonfireTestKeys)target).TestToggleKazan();
            if (!string.IsNullOrEmpty(_status))
                EditorGUILayout.HelpBox(_status, MessageType.Info);
        }
    }
}
#endif
