using System.Collections.Generic;
using UnityEditor;
using CatCooks.SiteTools;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace CatCooks.Level
{
    /// <summary>
    /// Редактор дома из модулей: рисование клеток мышкой в сцене, сборка клеток из модулей (балочный + стекло / кирпич),
    /// заливка прямоугольником, копирование и отражение этажей, фейк-этажи под домом.
    /// Пересобираются только тронутые клетки и их соседи — остальное не трогается. Всё через Undo (Ctrl+Z).
    /// </summary>
    [CustomEditor(typeof(CityModuleHouse))]
    public class CityModuleHouseEditor : Editor
    {
        private static readonly int[] DX = { 1, -1, 0, 0 };
        private static readonly int[] DZ = { 0, 0, 1, -1 };
        private static readonly string[] ToolNames = { "Кисть", "Ластик", "Стена", "Замок" };

        private static int s_fillW = 10, s_fillD = 10, s_fillX, s_fillZ;
        private static int s_copyFrom, s_copyTo0 = -1, s_copyTo1 = -1;
        private static bool s_mirX, s_mirZ;
        private static GUIStyle s_wrap;

        private int _lastX = int.MinValue, _lastZ = int.MinValue, _lastS = -1, _group = -1;
        private bool _hover; private int _hx, _hz, _hs;

        private Vector3Int? _orientationCell;

        private void OnEnable() { Undo.undoRedoPerformed += OnUndo; }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndo;
            Tools.hidden = false;
        }

        private void OnUndo()
        {
            CityModuleHouse h = target as CityModuleHouse;
            if (h != null) { h.Reindex(); SceneView.RepaintAll(); }
        }

        // ══════════════ ИНСПЕКТОР ══════════════
        public override void OnInspectorGUI()
        {
            CityModuleHouse h = (CityModuleHouse)target;
            h.Reindex();
            EditorGUILayout.HelpBox("Карта этажа — вид сверху (Z вверх, X вправо), клетка (0, 0) — левый нижний угол = позиция объекта.\n" +
                                    "Выбери модуль и щёлкай по квадратам (можно вести мышью), ПКМ — стереть. Полоски между квадратами — стены: " +
                                    "щёлкни — поставить выбранную стену, ПКМ — «Авто». Ctrl+ЛКМ по квадрату — заморозить (править руками).", MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Подставить модули и замерить")) { AutoAssign(h); h.Measure(); SceneView.RepaintAll(); }
                if (GUILayout.Button("Пересобрать всё")) RebuildAll(h);
            }

            DrawFloorBar(h);
            DrawPalette(h);
            DrawMap(h);
            CityHouseGenerator.DrawGUI(h);

            EditorGUILayout.Space();
            Color old = GUI.backgroundColor;
            GUI.backgroundColor = h.Painting ? new Color(0.5f, 1f, 0.6f) : old;
            if (GUILayout.Button(h.Painting ? "✎ Рисую в сцене (нажми, чтобы выйти)" : "✎ Рисовать мышкой в сцене (по желанию)"))
            {
                Undo.RecordObject(h, "Рисование");
                h.Painting = !h.Painting;
                if (h.Painting) { AutoAssign(h); if (h.Cells.Count == 0) h.Measure(); }
                Tools.hidden = h.Painting;
                SceneView.RepaintAll();
            }
            GUI.backgroundColor = old;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Залить прямоугольник на текущем этаже (" + h.ActiveFloor + ") типом «" + CityModuleHouse.KindName(h.Brush) + "»", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                s_fillW = Mathf.Max(1, EditorGUILayout.IntField("Ширина X", s_fillW));
                s_fillD = Mathf.Max(1, EditorGUILayout.IntField("Глубина Z", s_fillD));
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                s_fillX = EditorGUILayout.IntField("С клетки X", s_fillX);
                s_fillZ = EditorGUILayout.IntField("С клетки Z", s_fillZ);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Залить")) Fill(h, s_fillX, s_fillZ, s_fillW, s_fillD, false);
                if (GUILayout.Button("Стереть прямоугольник")) Fill(h, s_fillX, s_fillZ, s_fillW, s_fillD, true);
                if (GUILayout.Button("Очистить этаж")) ClearFloor(h, h.ActiveFloor);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Копировать этаж (нижние «зеркальные» этажи — настоящие модули)", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                s_copyFrom = EditorGUILayout.IntField("С этажа", s_copyFrom);
                s_copyTo0 = EditorGUILayout.IntField("На этажи от", s_copyTo0);
                s_copyTo1 = EditorGUILayout.IntField("до", s_copyTo1);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                s_mirX = EditorGUILayout.ToggleLeft("Отразить по X", s_mirX);
                s_mirZ = EditorGUILayout.ToggleLeft("Отразить по Z", s_mirZ);
                if (GUILayout.Button("Копировать")) CopyFloors(h, s_copyFrom, s_copyTo0, s_copyTo1, s_mirX, s_mirZ);
            }
            if (GUILayout.Button("Отразить текущий этаж на месте (X: " + (s_mirX ? "да" : "нет") + ", Z: " + (s_mirZ ? "да" : "нет") + ")"))
                CopyFloors(h, h.ActiveFloor, h.ActiveFloor, h.ActiveFloor, s_mirX, s_mirZ);

            EditorGUILayout.Space();
            if (GUILayout.Button("Фейк-этажи под домом: снять нижний этаж и вырастить вниз", GUILayout.Height(24))) MakeFakes(h);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Разобрать постройку (клетки остаются)")) DestroyBuilt(h);
                if (GUILayout.Button("Удалить все клетки") && EditorUtility.DisplayDialog("Дом из модулей", "Удалить все клетки и постройку?", "Удалить", "Отмена"))
                {
                    DestroyBuilt(h);
                    Undo.RecordObject(h, "Удалить клетки");
                    h.Cells.Clear(); h.Reindex();
                    EditorUtility.SetDirty(h);
                }
            }
            int lo, hi; h.FloorRange(out lo, out hi);
            EditorGUILayout.LabelField("Клеток: " + h.Cells.Count + (h.Cells.Count > 0 ? ", этажи " + lo + "…" + hi : "") + ". Клетка " + h.Pitch.ToString("0.##") + " м, этаж " + h.Height.ToString("0.##") + " м.", EditorStyles.miniLabel);

            EditorGUILayout.Space();
            EditorGUI.BeginChangeCheck();
            DrawDefaultInspector();
            if (EditorGUI.EndChangeCheck())
            {
                SceneView.RepaintAll();
                EditorGUILayout.HelpBox("Поменял размер/модули/стены по умолчанию — нажми «Пересобрать всё».", MessageType.None);
            }
        }

        // ══════════════ КАРТА ЭТАЖА В ИНСПЕКТОРЕ ══════════════
        private static readonly string[] KindShort = { "Комн", "Пол", "Карк", "Кол", "Плита", "Лифт", "ТК", "Тр", "↑" };
        private static GUIStyle s_cellLabel;
        private bool _mapDrag;
        private int _mapBtn, _mapGroup = -1;
        private string _mapLast;

        private static Color WallColor(CityModuleHouse.WallKind w)
        {
            switch (w)
            {
                case CityModuleHouse.WallKind.Auto: return new Color(0.62f, 0.62f, 0.62f);
                case CityModuleHouse.WallKind.None: return new Color(0.16f, 0.16f, 0.16f);
                case CityModuleHouse.WallKind.Glass: return new Color(0.55f, 0.88f, 1f);
                case CityModuleHouse.WallKind.Brick: return new Color(0.85f, 0.42f, 0.28f);
                case CityModuleHouse.WallKind.Masonry: return new Color(0.95f, 0.62f, 0.25f);   // v141: кладка
                default: return new Color(0.55f, 0.18f, 0.16f);
            }
        }

        private static bool ColorButton(string label, Color c, bool sel)
        {
            Color ob = GUI.backgroundColor;
            GUI.backgroundColor = sel ? c : Color.Lerp(c, new Color(0.4f, 0.4f, 0.4f), 0.65f);
            bool r = GUILayout.Button(sel ? "● " + label : label, sel ? EditorStyles.miniButtonMid : EditorStyles.miniButton, GUILayout.Height(22), GUILayout.MinWidth(30));
            GUI.backgroundColor = ob;
            return r;
        }

        private void DrawFloorBar(CityModuleHouse h)
        {
            EditorGUILayout.Space();
            int lo, hi; h.FloorRange(out lo, out hi);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Этаж", EditorStyles.boldLabel, GUILayout.Width(40));
                if (GUILayout.Button("−", GUILayout.Width(24))) SetFloor(h, h.ActiveFloor - 1);
                for (int f = Mathf.Min(lo, h.ActiveFloor); f <= Mathf.Max(hi, h.ActiveFloor); f++)
                {
                    bool sel = f == h.ActiveFloor;
                    Color ob = GUI.backgroundColor;
                    if (sel) GUI.backgroundColor = new Color(0.5f, 0.9f, 1f);
                    if (GUILayout.Button(f.ToString(), sel ? EditorStyles.miniButtonMid : EditorStyles.miniButton, GUILayout.Width(30), GUILayout.Height(20))) SetFloor(h, f);
                    GUI.backgroundColor = ob;
                }
                if (GUILayout.Button("+", GUILayout.Width(24))) SetFloor(h, h.ActiveFloor + 1);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Копия этажа ниже сюда", GUILayout.Width(160))) CopyFloors(h, h.ActiveFloor - 1, h.ActiveFloor, h.ActiveFloor, false, false);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Карта", GUILayout.Width(40));
                int w = EditorGUILayout.IntField(h.MapW, GUILayout.Width(36));
                GUILayout.Label("×", GUILayout.Width(12));
                int d = EditorGUILayout.IntField(h.MapD, GUILayout.Width(36));
                if (w != h.MapW || d != h.MapD) { Undo.RecordObject(h, "Карта"); h.MapW = Mathf.Clamp(w, 1, 40); h.MapD = Mathf.Clamp(d, 1, 40); }
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Залить этаж выбранным модулем", GUILayout.Width(220)))
                {
                    if (h.Tool == 1) ClearFloor(h, h.ActiveFloor); else Fill(h, 0, 0, h.MapW, h.MapD, false);
                }
            }
        }

        private void DrawPalette(CityModuleHouse h)
        {
            GUILayout.Label("Модуль — щелчок по квадрату", EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (ColorButton("Пусто", new Color(0.45f, 0.45f, 0.45f), h.Tool == 1)) { Undo.RecordObject(h, "Кисть"); h.Tool = 1; h.FittingBrush=false; }
                for (int k = 0; k < 5; k++)
                {
                    CityModuleHouse.CellKind ck = (CityModuleHouse.CellKind)k;
                    if (ColorButton(CityModuleHouse.KindName(ck), CityModuleHouse.KindColor(ck), h.Tool != 1 && h.Brush == ck)) { Undo.RecordObject(h, "Кисть"); h.Tool = 0; h.Brush = ck; h.FittingBrush=false; }
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                for(int k=5;k<=6;k++){
                    var kind=(CityModuleHouse.CellKind)k;
                    if(ColorButton(CityModuleHouse.KindName(kind),CityModuleHouse.KindColor(kind),h.Brush==kind && h.Tool==0)){
                        Undo.RecordObject(h,"Инженерная кисть");h.Brush=kind;h.Tool=0;h.EdgeMode=0;h.FittingBrush=false;
                    }
                }
            }
            using(new EditorGUILayout.HorizontalScope()){
                foreach(var k in new[]{CityModuleHouse.CellKind.PipeRise,CityModuleHouse.CellKind.PipeBranch}){
                    if(ColorButton("Продлить "+CityModuleHouse.KindName(k).ToLower(),CityModuleHouse.KindColor(k),h.Brush==k && h.Tool==0 && !h.FittingBrush)){
                        Undo.RecordObject(h,"Продление");h.Brush=k;h.Tool=0;h.EdgeMode=0;h.FittingBrush=false;
                    }
                }
                if(ColorButton("Арматура",Color.cyan,h.FittingBrush)){
                    Undo.RecordObject(h,"Арматура");h.Tool=0;h.EdgeMode=0;h.FittingBrush=true;h.Brush=CityModuleHouse.CellKind.PipeBranch;
                    if(h.BrushFitting==0)h.BrushFitting=1;
                }
            }
            if(h.Tool==0 && h.FittingBrush){
                int line=EditorGUILayout.Popup("Труба арматуры",h.BrushLine,new[]{"Холодная","Горячая","Слив"});
                bool rotate = GUILayout.Toolbar(h.RotateFitting ? 1 : 0, new[]{"Установка", "Поворот детали"}) == 1;
                if (rotate != h.RotateFitting){
                    Undo.RecordObject(h,"Режим арматуры");
                    h.RotateFitting=rotate;
                    _orientationCell=null;
                }
                int fitting=h.BrushFitting;
                if (!rotate)
                    fitting=EditorGUILayout.Popup("Арматура кисти",fitting,new[]{"Без арматуры","Вентиль","Штуцер шланга","Люк","Рычажный переключатель","Обратный клапан","Соединительная муфта"});
                if(line!=h.BrushLine || fitting!=h.BrushFitting){
                    Undo.RecordObject(h,"Выбор арматуры");h.BrushLine=line;h.BrushFitting=fitting;
                }
                if (rotate) DrawFittingAngles(h);
            }
            DrawGhostPanel(h);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Полоски на карте:", EditorStyles.miniBoldLabel, GUILayout.Width(110));
                if (ColorButton("Стены", new Color(0.85f, 0.42f, 0.28f), h.EdgeMode == 0)) { Undo.RecordObject(h, "Режим"); h.EdgeMode = 0; }
                if (ColorButton("Балки и колонны", new Color(0.9f, 0.3f, 0.22f), h.EdgeMode == 1)) { Undo.RecordObject(h, "Режим"); h.EdgeMode = 1; }
            }
            if (h.EdgeMode == 1)
            {
                EditorGUILayout.HelpBox("Балки: ЛКМ по полоске — убрать балку на этой стороне, ПКМ — вернуть. ЛКМ по квадрату — убрать/вернуть среднюю балку. " +
                                        "Оранжевые квадратики на перекрёстках — колонны: ЛКМ — убрать, ПКМ — вернуть. Красное/оранжевое — есть, тёмное — убрано. Модули в этом режиме не ставятся.", MessageType.None);
                return;
            }
            GUILayout.Label("Стена — щелчок по полоске между квадратами («Нет» — убрать стену)", EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                for (int w = 0; w < 6; w++)                                                   // v141: + «Кладка»
                {
                    CityModuleHouse.WallKind wk = (CityModuleHouse.WallKind)w;
                    if (ColorButton(CityModuleHouse.WallName(wk), WallColor(wk), h.WallBrush == wk)) { Undo.RecordObject(h, "Стена"); h.WallBrush = wk; }
                }
            }
        }

        // ══════════════ ПРИЗРАЧНЫЙ РЕЖИМ (v98): чертёж стройки котами ══════════════
        private static readonly Color GhostCol = new Color(0.3f, 0.6f, 1f);
        private static readonly string[] GhostShort = { "К", "Б", "П", "Пл", "С", "Т" };
        private static GUIStyle s_ghostLabel, s_ghostMini;

        private void DrawGhostPanel(CityModuleHouse h)
        {
            int all = 0, here = 0;
            foreach (CityModuleHouse.Cell c in h.Cells) if (c != null && c.IsGhost) { all++; if (c.Y == h.ActiveFloor) here++; }
            EditorGUILayout.Space(2);
            Color ob = GUI.backgroundColor;
            GUI.backgroundColor = h.GhostBrush ? GhostCol : ob;
            if (GUILayout.Button(h.GhostBrush ? "◇ ПРИЗРАЧНЫЙ РЕЖИМ ВКЛ — ставлю чертёж для котов (нажми, чтобы выйти)" : "◇ Призрачный режим — чертёж: что достроят коты", GUILayout.Height(24)))
            {
                Undo.RecordObject(h, "Призрачный режим");
                h.GhostBrush = !h.GhostBrush;
                if (h.GhostMask == 0) h.GhostMask = CityModuleHouse.GhostAll;
            }
            GUI.backgroundColor = ob;
            GUILayout.Label("Призраков: " + all + " клеток (на этаже " + h.ActiveFloor + ": " + here + ")", EditorStyles.miniLabel);
            if (!h.GhostBrush) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Строят коты:", EditorStyles.miniBoldLabel, GUILayout.Width(80));
                for (int i = 0; i < 6; i++)
                {
                    bool on = (h.GhostMask & (1 << i)) != 0;
                    if (ColorButton(CityModuleHouse.GhostPartNames[i], GhostCol, on))
                    {
                        Undo.RecordObject(h, "Части призрака");
                        h.GhostMask ^= 1 << i;
                        if (h.GhostMask == 0) h.GhostMask = 1 << i;
                    }
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Ставлю:", EditorStyles.miniBoldLabel, GUILayout.Width(80));
                string[] tools = { "Модули целиком", "Достроить недостающее", "Отдельные элементы" };
                for (int i = 0; i < 3; i++)
                    if (ColorButton(tools[i], GhostCol, h.GhostTool == i)) { Undo.RecordObject(h, "Призрак: что ставлю"); h.GhostTool = i; }
            }
            string help;
            if (h.GhostTool == 0)
                help = "МОДУЛИ ЦЕЛИКОМ: выбери модуль → ЛКМ по клетке (пустой или готовой) — модуль станет призраком. Призраком будут ровно те части, что выбраны в «Строят коты» " +
                       "(все — строят с нуля; только «Стены» — коробка готова, коты кладут стены). ПКМ — снять призрак, модуль остаётся готовым.";
            else if (h.GhostTool == 1)
                help = "ДОСТРОИТЬ: выбери модуль ПОЛНЕЕ, чем стоит, → ЛКМ по готовой клетке. Призраком станет только то, чего в ней не было (и что выбрано в «Строят коты»). " +
                       "Каркас → «Каркас+плита» = призрачная плита; Колонны → Комната = балки, пол, плита, стены. ПКМ — снять призрак.";
            else
                help = "ОТДЕЛЬНЫЕ ЭЛЕМЕНТЫ: по клеткам не ставится. «Полоски на карте: Балки и колонны» — ЛКМ по полоске = балка, по квадратику на перекрёстке = колонна, " +
                       "по центру клетки = средняя балка. «Полоски: Стены» — ЛКМ по полоске = стена. ПКМ — снять. Синее на карте = призрак.";
            EditorGUILayout.HelpBox(help + "\nКисть «Плита» всегда только достраивает: призрачная плита на каркас (в эту клетку или на каркас этажом ниже). " +
                                    "Обычная правка стен и балок по полоскам — в режимах «Модули»/«Достроить» или с выключенным призрачным режимом.", MessageType.None);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Этаж → призрак")) SetGhost(h, h.ActiveFloor, h.ActiveFloor, h.GhostMask);
                if (GUILayout.Button("Этаж и выше → призрак")) SetGhost(h, h.ActiveFloor, int.MaxValue, h.GhostMask);
                if (GUILayout.Button("Этаж → готов")) SetGhost(h, h.ActiveFloor, h.ActiveFloor, 0);
                if (GUILayout.Button("Всё → готово")) SetGhost(h, int.MinValue, int.MaxValue, 0);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Этаж: каркас уже стоит", "У призраков этого этажа колонны и балки — готовые (видны в игре), коты достраивают пол, плиту, стены, трубы")))
                    KeepFrame(h, h.ActiveFloor, h.ActiveFloor);
                if (GUILayout.Button(new GUIContent("Весь дом: каркас уже стоит", "То же для всех этажей")))
                    KeepFrame(h, int.MinValue, int.MaxValue);
            }
        }

        /// <summary>Каркас у призраков — готовый: снять призрак с колонн и балок (стадии и отдельные элементы).</summary>
        private static void KeepFrame(CityModuleHouse h, int y0, int y1)
        {
            Undo.IncrementCurrentGroup();
            int g = Undo.GetCurrentGroup();
            Undo.RecordObject(h, "Каркас стоит");
            int x0 = int.MaxValue, x1 = int.MinValue, z0 = int.MaxValue, z1 = int.MinValue, ya = int.MaxValue, yb = int.MinValue;
            foreach (CityModuleHouse.Cell c in h.Cells)
            {
                if (c == null || c.Locked || c.Y < y0 || c.Y > y1 || !c.IsGhost) continue;
                int parts = c.GhostParts & ~3, bits = c.GhostBits & ~0x1FF;
                if (parts == c.GhostParts && bits == c.GhostBits) continue;
                c.GhostParts = parts; c.GhostBits = bits;
                x0 = Mathf.Min(x0, c.X); x1 = Mathf.Max(x1, c.X); z0 = Mathf.Min(z0, c.Z); z1 = Mathf.Max(z1, c.Z);
                ya = Mathf.Min(ya, c.Y); yb = Mathf.Max(yb, c.Y);
            }
            if (x0 > x1) { Notice("Каркас и так готовый."); return; }
            EditorUtility.SetDirty(h);
            RebuildRegion(h, x0, x1, ya, yb, z0, z1);
            Undo.CollapseUndoOperations(g);
        }

        private static void SetGhost(CityModuleHouse h, int y0, int y1, int mask)
        {
            Undo.IncrementCurrentGroup();
            int g = Undo.GetCurrentGroup();
            Undo.RecordObject(h, mask != 0 ? "В призраки" : "Из призраков");
            int x0 = int.MaxValue, x1 = int.MinValue, z0 = int.MaxValue, z1 = int.MinValue, ya = int.MaxValue, yb = int.MinValue;
            foreach (CityModuleHouse.Cell c in h.Cells)
            {
                if (c == null || c.Locked || c.Y < y0 || c.Y > y1 || (c.GhostParts == mask && (mask != 0 || c.GhostBits == 0))) continue;
                c.GhostParts = mask;
                if (mask == 0) c.GhostBits = 0;
                x0 = Mathf.Min(x0, c.X); x1 = Mathf.Max(x1, c.X); z0 = Mathf.Min(z0, c.Z); z1 = Mathf.Max(z1, c.Z);
                ya = Mathf.Min(ya, c.Y); yb = Mathf.Max(yb, c.Y);
            }
            if (x0 > x1) return;
            EditorUtility.SetDirty(h);
            RebuildRegion(h, x0, x1, ya, yb, z0, z1);
            Undo.CollapseUndoOperations(g);
        }

        /// <summary>
        /// Поставить модуль кистью (вместо h.Add). v99:
        ///  • «Плита» на Каркас/Колонны — не заменяет каркас, а достраивает до «Каркас+плита»;
        ///    «Плита» на пустую клетку прямо над Каркасом/Колоннами — ложится на каркас снизу.
        ///  • Призрачный режим: новый модуль — призрак (выбранные части); готовый модуль другого типа — призраком только недостающее.
        /// </summary>
        private static CityModuleHouse.Cell PaintCell(CityModuleHouse h, int x, int y, int z)
        {
            CityModuleHouse.Cell c = h.Find(x, y, z);
            if (h.GhostBrush && h.GhostTool == 2) return c;                              // «Отдельные элементы» — клетки не трогаем
            CityModuleHouse.CellKind brush = h.Brush;
            if (brush == CityModuleHouse.CellKind.Slab)
            {
                if (c != null && (c.Kind == CityModuleHouse.CellKind.Frame || c.Kind == CityModuleHouse.CellKind.Columns)) brush = CityModuleHouse.CellKind.Deck;
                else if (c != null && CityModuleHouse.HasSlab(c.Kind) && CityModuleHouse.HasColumns(c.Kind)) return c;     // плита уже есть
                else if (c == null)
                {
                    CityModuleHouse.Cell b = h.Find(x, y - 1, z);
                    if (b != null && !b.Locked && (b.Kind == CityModuleHouse.CellKind.Frame || b.Kind == CityModuleHouse.CellKind.Columns))
                    {
                        Upgrade(h, b, CityModuleHouse.CellKind.Deck);
                        Notice("Плита легла на каркас этажом ниже (он стал «Каркас+плита»).");
                        return b;
                    }
                }
            }
            bool complete = h.GhostTool == 1 || h.Brush == CityModuleHouse.CellKind.Slab;          // плита — всегда «достроить»
            if (h.GhostBrush && complete && c != null && c.Kind == brush)
            {
                if (!c.Locked && RestoreRemoved(h, c) > 0) return c;                 // v111: тот же модуль — вернуть убранные балки/колонны призраком
                Notice("Достроить: выбери модуль полнее, чем стоит в клетке.");
                return c;
            }
            if (h.GhostBrush && complete && c != null && !CityModuleHouse.Utility(brush) && !CityModuleHouse.Utility(c.Kind))
            {
                // v111: «достроить» только ДОБАВЛЯЕТ — модуль беднее (Комната → Каркас) клетку не трогает (раньше срезал готовые стены и плиту)
                int add = CityModuleHouse.AddedParts(c.Kind, brush), lost = CityModuleHouse.AddedParts(brush, c.Kind) & ~32;
                if (add == 0 || lost != 0)
                {
                    Notice($"Достроить: «{CityModuleHouse.KindName(brush)}» не полнее, чем «{CityModuleHouse.KindName(c.Kind)}» — клетку не трогаю.\n" +
                           "Порядок: Колонны → Каркас → Каркас+плита → Комната.");
                    return c;
                }
            }
            if (c != null && c.Kind != brush && !CityModuleHouse.Utility(brush) && (!h.GhostBrush || complete)) { Upgrade(h, c, brush); return c; }
            c = h.Add(x, y, z, brush);
            if (h.GhostBrush && c != null && !c.Locked) c.GhostParts = GhostMaskOf(h);
            return c;
        }

        private static int GhostMaskOf(CityModuleHouse h) => h.GhostMask == 0 ? CityModuleHouse.GhostAll : h.GhostMask;

        /// <summary>Сменить тип готовой клетки; в призрачном режиме — призраком только то, чего не было.</summary>
        private static void Upgrade(CityModuleHouse h, CityModuleHouse.Cell c, CityModuleHouse.CellKind to)
        {
            CityModuleHouse.CellKind from = c.Kind;
            int oldGhost = c.GhostParts;
            h.Add(c.X, c.Y, c.Z, to);
            if (!h.GhostBrush || c.Locked) return;
            int add = CityModuleHouse.AddedParts(from, to);
            int m = add & GhostMaskOf(h);
            c.GhostParts = oldGhost | m;
            int back = RestoreRemoved(h, c);                                      // v111: убранные для вида балки/колонны — тоже достроить
            if (m == 0 && back == 0) Notice(add == 0 ? "Достраивать нечего: в новом модуле нет новых частей." : "Новые части не выбраны в «Строят коты» — поставлены готовыми.");
        }

        /// <summary>v111. «Достроить»: балки и колонны, убранные в обычном редакторе (для вида недостроя), вернуть — призраком,
        /// чтобы их поставили коты (если «Балки»/«Колонны» выбраны в «Строят коты»). Общие балки и колонны — и у соседей. Сколько вернул.</summary>
        private static int RestoreRemoved(CityModuleHouse h, CityModuleHouse.Cell c)
        {
            if (c == null || c.BeamOff == 0) return 0;
            int mask = GhostMaskOf(h), n = 0;
            if ((mask & 2) != 0 && CityModuleHouse.HasBeams(c.Kind))
            {
                int[] dx = { 1, -1, 0, 0 }, dz = { 0, 0, 1, -1 }, opp = { 1, 0, 3, 2 };
                for (int s = 0; s < 4; s++)
                {
                    if (!c.BeamRemoved(s)) continue;
                    c.SetBeam(s, false); c.SetGhostBit(s, true); n++;
                    CityModuleHouse.Cell nb = h.Find(c.X + dx[s], c.Y, c.Z + dz[s]);
                    if (nb != null && !nb.Locked && nb.BeamRemoved(opp[s])) { nb.SetBeam(opp[s], false); nb.SetGhostBit(opp[s], true); }
                }
                if (c.BeamRemoved(4)) { c.SetBeam(4, false); c.SetGhostBit(4, true); n++; }
            }
            if ((mask & 1) != 0 && CityModuleHouse.HasColumns(c.Kind))
                for (int b = 5; b <= 8; b++)
                {
                    if (!c.BeamRemoved(b)) continue;
                    int sx = ((b - 5) & 1) == 0 ? 1 : -1, sz = ((b - 5) & 2) == 0 ? 1 : -1;
                    int i = c.X + (sx > 0 ? 1 : 0), j = c.Z + (sz > 0 ? 1 : 0);
                    int[] gx = { i - 1, i, i - 1, i }, gz = { j - 1, j - 1, j, j }, gsx = { 1, -1, 1, -1 }, gsz = { 1, 1, -1, -1 };
                    for (int k = 0; k < 4; k++)
                    {
                        CityModuleHouse.Cell gc = h.Find(gx[k], c.Y, gz[k]);
                        if (gc == null || gc.Locked) continue;
                        int cb = CityModuleHouse.Cell.CornerBit(gsx[k], gsz[k]);
                        if (gc.BeamRemoved(cb)) gc.SetBeam(cb, false);
                    }
                    c.SetGhostBit(b, true); n++;
                }
            if (n > 0)
            {
                Notice($"Достроить: вернул призраком убранные элементы — {n} (балки/колонны поставят коты).");
                RebuildRegion(h, c.X - 1, c.X + 1, c.Y, c.Y, c.Z - 1, c.Z + 1);
            }
            return n;
        }

        /// <summary>Призрак отдельного элемента у двух соседних клеток (балка/стена — общая полоса, у каждой своя сторона).</summary>
        private static void GhostEdge(CityModuleHouse h, CityModuleHouse.Cell a, int bitA, CityModuleHouse.Cell b, int bitB, bool on)
        {
            Undo.RecordObject(h, on ? "Призрак элемента" : "Снять призрак элемента");
            // v141: стена-призрак там, где стены нет / другого вида — сразу выбранного вида («Кладка», «Стекло»…), коты её построят
            if (on && bitA >= CityModuleHouse.GhostWallBit)
            {
                CityModuleHouse.WallKind wb = h.WallBrush;
                bool visible = wb != CityModuleHouse.WallKind.None && wb != CityModuleHouse.WallKind.Auto;
                int sa = bitA - CityModuleHouse.GhostWallBit, sb = bitB - CityModuleHouse.GhostWallBit;
                if (visible)
                {
                    bool hasA = a != null && h.ResolveWall(a, sa) != CityModuleHouse.WallKind.None && h.ResolveWall(a, sa) != CityModuleHouse.WallKind.Auto;
                    bool hasB = b != null && h.ResolveWall(b, sb) != CityModuleHouse.WallKind.None && h.ResolveWall(b, sb) != CityModuleHouse.WallKind.Auto;
                    if (hasA && !a.Locked) a.SetWall(sa, wb);
                    else if (hasB && !b.Locked) b.SetWall(sb, wb);
                    else if (a != null && !a.Locked) { a.SetWall(sa, wb); if (b != null && !b.Locked) b.SetWall(sb, CityModuleHouse.WallKind.Auto); }
                    else if (b != null && !b.Locked) b.SetWall(sb, wb);
                }
            }
            if (a != null && !a.Locked) { a.SetGhostBit(bitA, on); if (on && bitA < 4) a.SetBeam(bitA, false); }
            if (b != null && !b.Locked) { b.SetGhostBit(bitB, on); if (on && bitB < 4) b.SetBeam(bitB, false); }
            EditorUtility.SetDirty(h);
        }

        /// <summary>Есть ли призрак на полосе между a (сторона sa) и b (сторона sb): балки (mode 1) или стены (mode 0).</summary>
        private static bool EdgeGhost(CityModuleHouse h, int mode, CityModuleHouse.Cell a, int sa, CityModuleHouse.Cell b, int sb)
        {
            if (mode == 1)
                return (a != null && CityModuleHouse.HasBeams(a.Kind) && (a.GhostBit(sa) || (a.GhostParts & 2) != 0)) ||
                       (b != null && CityModuleHouse.HasBeams(b.Kind) && (b.GhostBit(sb) || (b.GhostParts & 2) != 0));
            bool WallG(CityModuleHouse.Cell c, int sd)
            {
                if (c == null) return false;
                CityModuleHouse.WallKind w = h.ResolveWall(c, sd);
                if (w == CityModuleHouse.WallKind.None || w == CityModuleHouse.WallKind.Auto) return false;
                return c.GhostBit(CityModuleHouse.GhostWallBit + sd) || (c.GhostParts & 16) != 0;
            }
            return WallG(a, sa) || WallG(b, sb);
        }

        private static bool CornerGhost(CityModuleHouse h, int i, int j, int F)
        {
            int[] xs = { i - 1, i, i - 1, i }, zs = { j - 1, j - 1, j, j };
            int[] sxs = { 1, -1, 1, -1 }, szs = { 1, 1, -1, -1 };
            for (int k = 0; k < 4; k++)
            {
                CityModuleHouse.Cell c = h.Find(xs[k], F, zs[k]);
                if (c == null || !CityModuleHouse.HasColumns(c.Kind)) continue;
                if ((c.GhostParts & 1) != 0 || c.GhostBit(CityModuleHouse.Cell.CornerBit(sxs[k], szs[k]))) return true;
            }
            return false;
        }

        private static void DrawGhostCell(Rect r, CityModuleHouse.Cell c, string text, float cs)
        {
            if (s_ghostLabel == null)
            {
                s_ghostLabel = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, clipping = TextClipping.Clip };
                s_ghostLabel.normal.textColor = new Color(0.75f, 0.92f, 1f);
                s_ghostMini = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.LowerCenter, fontSize = 8, clipping = TextClipping.Clip };
                s_ghostMini.normal.textColor = new Color(0.6f, 0.85f, 1f);
            }
            EditorGUI.DrawRect(r, new Color(0.12f, 0.15f, 0.21f));
            Color kc = CityModuleHouse.KindColor(c.Kind); kc.a = 0.4f;
            EditorGUI.DrawRect(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4), kc);
            for (float yy = r.y + 3; yy < r.yMax - 2; yy += 5) EditorGUI.DrawRect(new Rect(r.x + 2, yy, r.width - 4, 1), new Color(0.55f, 0.85f, 1f, 0.35f));
            for (float xx = r.x; xx < r.xMax; xx += 6)                                     // пунктирная рамка
            {
                float w = Mathf.Min(3f, r.xMax - xx);
                EditorGUI.DrawRect(new Rect(xx, r.y, w, 1.5f), GhostCol); EditorGUI.DrawRect(new Rect(xx, r.yMax - 1.5f, w, 1.5f), GhostCol);
            }
            for (float yy = r.y; yy < r.yMax; yy += 6)
            {
                float hh = Mathf.Min(3f, r.yMax - yy);
                EditorGUI.DrawRect(new Rect(r.x, yy, 1.5f, hh), GhostCol); EditorGUI.DrawRect(new Rect(r.xMax - 1.5f, yy, 1.5f, hh), GhostCol);
            }
            GUI.Label(new Rect(r.x, r.y - (cs >= 30f ? 5f : 0f), r.width, r.height), "◇" + text, s_ghostLabel);
            if (cs >= 30f && c.GhostParts != CityModuleHouse.GhostAll)
            {
                string parts = "";
                for (int i = 0; i < 6; i++) if ((c.GhostParts & (1 << i)) != 0) parts += (parts.Length > 0 ? " " : "") + GhostShort[i];
                GUI.Label(new Rect(r.x, r.y, r.width, r.height - 1), parts, s_ghostMini);
            }
        }

        private void DrawMap(CityModuleHouse h)
        {
            int F = h.ActiveFloor;
            int x0 = 0, z0 = 0, x1 = h.MapW - 1, z1 = h.MapD - 1;
            foreach (CityModuleHouse.Cell c in h.Cells)
            {
                if (c == null) continue;
                x0 = Mathf.Min(x0, c.X); x1 = Mathf.Max(x1, c.X); z0 = Mathf.Min(z0, c.Z); z1 = Mathf.Max(z1, c.Z);
            }
            int W = x1 - x0 + 1, D = z1 - z0 + 1;
            const float g = 8f;
            float avail = EditorGUIUtility.currentViewWidth - 40f;
            float cs = Mathf.Clamp((avail - g) / W - g, 14f, 44f), st = cs + g;
            float totalW = W * st + g, totalH = D * st + g;
            Rect area = GUILayoutUtility.GetRect(totalW, totalH, GUILayout.ExpandWidth(true));
            float left = area.x + Mathf.Max(0f, (area.width - totalW) * 0.5f), top = area.y;
            if (s_cellLabel == null)
            {
                s_cellLabel = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, clipping = TextClipping.Clip };
                s_cellLabel.normal.textColor = new Color(0.08f, 0.08f, 0.1f);
            }

            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(new Rect(left, top, totalW, totalH), new Color(0.1f, 0.1f, 0.11f));
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        Rect r = new Rect(left + g + (x - x0) * st, top + g + (z1 - z) * st, cs, cs);
                        CityModuleHouse.Cell c = h.Find(x, F, z);
                        if (c == null)
                        {
                            EditorGUI.DrawRect(r, new Color(0.24f, 0.24f, 0.25f));
                            CityModuleHouse.Cell b = h.Find(x, F - 1, z);
                            if (b != null)
                            {
                                Color kb = CityModuleHouse.KindColor(b.Kind); kb.a = 0.3f;
                                EditorGUI.DrawRect(new Rect(r.x + 4, r.y + 4, r.width - 8, r.height - 8), kb);       // этаж ниже — тусклым
                            }
                            if(h.ReservedShaft(x,F,z)) GUI.Label(r,"Шах",s_cellLabel);
                            else if (x == 0 && z == 0) GUI.Label(r, "0,0", s_cellLabel);
                            continue;
                        }
                        if (c.Locked) EditorGUI.DrawRect(new Rect(r.x - 3, r.y - 3, r.width + 6, r.height + 6), new Color(0.75f, 0.5f, 1f));
                        if (c.GhostParts != 0)
                        {
                            DrawGhostCell(r, c, cs >= 26f ? KindShort[(int)c.Kind] : KindShort[(int)c.Kind].Substring(0, 1), cs);
                            if (h.EdgeMode == 1 && CityModuleHouse.HasBeams(c.Kind) && !c.BeamRemoved(4))      // v111: синяя — только если балку строят коты
                                EditorGUI.DrawRect(new Rect(r.x + 3, r.center.y - 2, r.width - 6, 4),
                                    (c.GhostParts & 2) != 0 || c.GhostBit(4) ? GhostCol : new Color(0.9f, 0.3f, 0.22f));
                            continue;
                        }
                        EditorGUI.DrawRect(r, CityModuleHouse.KindColor(c.Kind));
                        if (h.FittingBrush && h.RotateFitting && _orientationCell == new Vector3Int(x,F,z)){
                            EditorGUI.DrawRect(r, Color.cyan);
                            EditorGUI.DrawRect(new Rect(r.x+2,r.y+2,r.width-4,r.height-4),CityModuleHouse.KindColor(c.Kind));
                        }
                        if (h.EdgeMode == 1 && CityModuleHouse.HasBeams(c.Kind))
                        {
                            Color mb = c.BeamRemoved(4) ? new Color(0.2f, 0.2f, 0.2f, 0.5f) : c.GhostBit(4) ? GhostCol : new Color(0.9f, 0.3f, 0.22f);
                            EditorGUI.DrawRect(new Rect(r.x + 3, r.center.y - 2, r.width - 6, 4), mb);   // средняя балка
                        }
                        if (c.GhostBits != 0)                                              // есть отдельные призрачные элементы
                        {
                            EditorGUI.DrawRect(new Rect(r.xMax - 9, r.y + 1, 8, 8), new Color(0.05f, 0.08f, 0.2f));
                            EditorGUI.DrawRect(new Rect(r.xMax - 8, r.y + 2, 6, 6), GhostCol);
                        }
                        GUI.Label(r, h.ReservedShaft(x,F,z)?"Шах": c.PipeVerticalOverlay ? "Т↑" : c.PipeOverlay ? "Т+" : cs >= 26f ? KindShort[(int)c.Kind] : KindShort[(int)c.Kind].Substring(0, 1), s_cellLabel);
                    }
                // стены: вертикальные полоски (между x−1 и x) и горизонтальные (между z−1 и z)
                for (int z = z0; z <= z1; z++)
                    for (int i = x0; i <= x1 + 1; i++)
                    {
                        Color col;
                        CityModuleHouse.Cell ea = h.Find(i - 1, F, z), eb = h.Find(i, F, z);
                        if (!EdgeColor(h, h.EdgeMode, ea, 0, eb, 1, out col)) continue;
                        if (EdgeGhost(h, h.EdgeMode, ea, 0, eb, 1)) col = GhostCol;
                        EditorGUI.DrawRect(new Rect(left + (i - x0) * st + 1, top + g + (z1 - z) * st, g - 2, cs), col);
                    }
                for (int j = z0; j <= z1 + 1; j++)
                    for (int x = x0; x <= x1; x++)
                    {
                        Color col;
                        CityModuleHouse.Cell ea = h.Find(x, F, j - 1), eb = h.Find(x, F, j);
                        if (!EdgeColor(h, h.EdgeMode, ea, 2, eb, 3, out col)) continue;
                        if (EdgeGhost(h, h.EdgeMode, ea, 2, eb, 3)) col = GhostCol;
                        EditorGUI.DrawRect(new Rect(left + g + (x - x0) * st, top + (z1 + 1 - j) * st + 1, cs, g - 2), col);
                    }
                if (h.EdgeMode == 1)                                                    // колонны — квадратики на перекрёстках
                    for (int j = z0; j <= z1 + 1; j++)
                        for (int i = x0; i <= x1 + 1; i++)
                        {
                            int st2 = ColumnState(h, i, j, F);
                            if (st2 == 0) continue;
                            Rect cr = new Rect(left + (i - x0) * st - 2, top + (z1 + 1 - j) * st - 2, g + 4, g + 4);
                            EditorGUI.DrawRect(cr, new Color(0.05f, 0.05f, 0.05f));
                            EditorGUI.DrawRect(new Rect(cr.x + 1, cr.y + 1, cr.width - 2, cr.height - 2), st2 == 2 ? new Color(0.32f, 0.32f, 0.34f) : CornerGhost(h, i, j, F) ? GhostCol : new Color(1f, 0.55f, 0.2f));
                        }
            }
            GUILayout.Label("квадрат — модуль · полоска — стена (голубая стекло, рыжая кирпич, бордовая глухая) · тусклый квадрат — клетка этажа ниже · фиолетовая рамка — заморожена · синий пунктир со штриховкой ◇ — призрак (строят коты; буквы — какие части: К колонны, Б балки, П пол, Пл плита, С стены, Т трубы) · синяя полоска/квадратик/уголок — отдельный призрачный элемент", EditorStyles.wordWrappedMiniLabel);

            // мышь
            Event e = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive);
            Rect grid = new Rect(left, top, totalW, totalH);
            if (e.type == EventType.MouseDown && grid.Contains(e.mousePosition) && (e.button == 0 || e.button == 1))
            {
                GUIUtility.hotControl = id;
                Undo.IncrementCurrentGroup();
                _mapGroup = Undo.GetCurrentGroup();
                _mapDrag = true; _mapBtn = e.button; _mapLast = null;
                MapHit(h, e.mousePosition, left, top, st, g, x0, z1, W, D, e.control && e.button == 0);
                e.Use();
                Repaint();
            }
            else if (e.type == EventType.MouseDrag && _mapDrag && GUIUtility.hotControl == id)
            {
                if (grid.Contains(e.mousePosition)) MapHit(h, e.mousePosition, left, top, st, g, x0, z1, W, D, false);
                e.Use();
                Repaint();
            }
            else if (e.type == EventType.MouseUp && _mapDrag)
            {
                _mapDrag = false;
                if (GUIUtility.hotControl == id) GUIUtility.hotControl = 0;
                if (_mapGroup >= 0) Undo.CollapseUndoOperations(_mapGroup);
                _mapGroup = -1;
                e.Use();
            }
        }

        /// <summary>Цвет полоски-стены между клетками a (сторона sa) и b (сторона sb). false — рисовать нечего.</summary>
        private static bool EdgeColor(CityModuleHouse h, int mode, CityModuleHouse.Cell a, int sa, CityModuleHouse.Cell b, int sb, out Color col)
        {
            col = Color.clear;
            if (a == null && b == null) return false;
            if (mode == 1)
            {
                bool ha = a != null && CityModuleHouse.HasBeams(a.Kind), hb = b != null && CityModuleHouse.HasBeams(b.Kind);
                if (!ha && !hb) return false;
                bool on = (ha && !a.BeamRemoved(sa)) || (hb && !b.BeamRemoved(sb));
                col = on ? new Color(0.9f, 0.3f, 0.22f) : new Color(0.3f, 0.3f, 0.32f);
                return true;
            }
            CityModuleHouse.WallKind wa = a != null ? h.ResolveWall(a, sa) : CityModuleHouse.WallKind.None;
            CityModuleHouse.WallKind wb = b != null ? h.ResolveWall(b, sb) : CityModuleHouse.WallKind.None;
            CityModuleHouse.WallKind w = wa != CityModuleHouse.WallKind.None ? wa : wb;
            col = WallColor(w);
            if (w == CityModuleHouse.WallKind.None) col = new Color(0.3f, 0.3f, 0.32f);
            return true;
        }

        private void MapHit(CityModuleHouse h, Vector2 mp, float left, float top, float st, float g, int x0, int z1, int W, int D, bool lockToggle)
        {
            float lx = mp.x - left, ly = mp.y - top;
            int ix = Mathf.FloorToInt(lx / st), iy = Mathf.FloorToInt(ly / st);
            bool edgeX = lx - ix * st < g, edgeY = ly - iy * st < g;
            if(h.Tool==0 && CityModuleHouse.Utility(h.Brush) && h.EdgeMode==0 && (edgeX || edgeY))return;
            int F = h.ActiveFloor;
            string key;
            if (edgeX && edgeY)                                               // перекрёсток полосок = угловая колонна
            {
                if (h.EdgeMode != 1) return;
                int i = x0 + ix, j = z1 + 1 - iy;
                key = "k" + i + "_" + j;
                if (key == _mapLast) return;
                _mapLast = key;
                if (ColumnState(h, i, j, F) == 0) return;
                if (h.GhostBrush && h.GhostTool == 2)                            // призрачная колонна
                {
                    bool on = _mapBtn != 1;
                    Undo.RecordObject(h, on ? "Призрачная колонна" : "Снять призрак колонны");
                    int[] gx = { i - 1, i, i - 1, i }, gz = { j - 1, j - 1, j, j }, gsx = { 1, -1, 1, -1 }, gsz = { 1, 1, -1, -1 };
                    for (int k = 0; k < 4; k++)
                    {
                        CityModuleHouse.Cell gc = h.Find(gx[k], F, gz[k]);
                        if (gc == null || gc.Locked) continue;
                        int cb = CityModuleHouse.Cell.CornerBit(gsx[k], gsz[k]);
                        gc.SetGhostBit(cb, on);
                        if (on) gc.SetBeam(cb, false);                          // v111: убранная для вида колонна — вернуть призраком
                    }
                    EditorUtility.SetDirty(h);
                    RebuildRegion(h, i - 1, i, F, F, j - 1, j);
                    return;
                }
                bool rem = _mapBtn != 1;
                Undo.RecordObject(h, rem ? "Убрать колонну" : "Вернуть колонну");
                SetCorner(h.Find(i - 1, F, j - 1), 1, 1, rem);
                SetCorner(h.Find(i, F, j - 1), -1, 1, rem);
                SetCorner(h.Find(i - 1, F, j), 1, -1, rem);
                SetCorner(h.Find(i, F, j), -1, -1, rem);
                EditorUtility.SetDirty(h);
                RebuildRegion(h, i - 1, i, F, F, j - 1, j);
                return;
            }
            if (edgeX)
            {
                if (iy >= D) return;
                int i = x0 + ix, z = z1 - iy;
                key = "v" + i + "_" + z;
                if (key == _mapLast) return;
                _mapLast = key;
                if (h.GhostBrush && h.GhostTool == 2) GhostEdge(h, h.Find(i - 1, F, z), h.EdgeMode == 1 ? 0 : CityModuleHouse.GhostWallBit, h.Find(i, F, z), h.EdgeMode == 1 ? 1 : CityModuleHouse.GhostWallBit + 1, _mapBtn != 1);
                else if (h.EdgeMode == 1) SetBeamEdge(h, h.Find(i - 1, F, z), 0, h.Find(i, F, z), 1); else SetEdge(h, h.Find(i - 1, F, z), 0, h.Find(i, F, z), 1);
                RebuildRegion(h, i - 1, i, F, F, z, z);
                return;
            }
            if (edgeY)
            {
                if (ix >= W) return;
                int x = x0 + ix, j = z1 + 1 - iy;
                key = "h" + x + "_" + j;
                if (key == _mapLast) return;
                _mapLast = key;
                if (h.GhostBrush && h.GhostTool == 2) GhostEdge(h, h.Find(x, F, j - 1), h.EdgeMode == 1 ? 2 : CityModuleHouse.GhostWallBit + 2, h.Find(x, F, j), h.EdgeMode == 1 ? 3 : CityModuleHouse.GhostWallBit + 3, _mapBtn != 1);
                else if (h.EdgeMode == 1) SetBeamEdge(h, h.Find(x, F, j - 1), 2, h.Find(x, F, j), 3); else SetEdge(h, h.Find(x, F, j - 1), 2, h.Find(x, F, j), 3);
                RebuildRegion(h, x, x, F, F, j - 1, j);
                return;
            }
            if (ix >= W || iy >= D) return;
            int cx = x0 + ix, cz = z1 - iy;
            key = "c" + cx + "_" + cz;
            if (key == _mapLast) return;
            _mapLast = key;
            CityModuleHouse.Cell c = h.Find(cx, F, cz);
            if (lockToggle)
            {
                if (c == null) return;
                Undo.RecordObject(h, "Замок");
                c.Locked = !c.Locked;
                EditorUtility.SetDirty(h);
                return;
            }
            if (h.EdgeMode == 1)
            {
                if (c == null || !CityModuleHouse.HasBeams(c.Kind)) return;
                if (h.GhostBrush && h.GhostTool == 2)
                {
                    if (c.Locked) return;
                    Undo.RecordObject(h, "Призрак средней балки");
                    c.SetGhostBit(4, _mapBtn != 1);
                    if (_mapBtn != 1) c.SetBeam(4, false);                         // v111: убранная для вида — вернуть призраком
                    EditorUtility.SetDirty(h);
                    RebuildRegion(h, cx, cx, F, F, cz, cz);
                    return;
                }
                Undo.RecordObject(h, "Средняя балка");
                c.SetBeam(4, _mapBtn == 1 ? false : !c.BeamRemoved(4));
                EditorUtility.SetDirty(h);
                RebuildRegion(h, cx, cx, F, F, cz, cz);
                return;
            }
            if(h.FittingBrush && h.Tool==0){
                PaintFitting(h,c,_mapBtn==1);
                return;
            }
            if (h.GhostBrush && _mapBtn == 1 && h.Tool != 1)                      // призрачный режим: ПКМ — снять призрак
            {
                if (c == null || !c.IsGhost || c.Locked) return;
                Undo.RecordObject(h, "Из призраков");
                c.GhostParts = 0; c.GhostBits = 0;
                EditorUtility.SetDirty(h);
                RebuildRegion(h, cx, cx, F, F, cz, cz);
                return;
            }
            bool erase = _mapBtn == 1 || h.Tool == 1;
            if (h.GhostBrush && h.GhostTool == 2 && !erase) { Notice("«Отдельные элементы»: щёлкай по полоскам и перекрёсткам (Полоски на карте)."); return; }
            if (erase)
            {
                if (c == null) return;
                Undo.RecordObject(h, "Стереть клетку");
                if(!EraseBrush(h,c))return;
            }
            else
            {
                bool same = c != null && c.Kind==h.Brush && !c.HasPipes;
                if (!CanPlace(h,cx,F,cz) || (same && (!h.GhostBrush || (c.GhostParts == h.GhostMask && (c.BeamOff == 0 || h.GhostTool != 1))))) return;
                Undo.RecordObject(h, "Клетка");
                PaintCell(h, cx, F, cz);
            }
            EditorUtility.SetDirty(h);
            RebuildRegion(h, cx, cx, F, F, cz, cz);
        }

        private static void Notice(string message){
            var window=EditorWindow.mouseOverWindow;
            if(window!=null)window.ShowNotification(new GUIContent(message));
            else Debug.LogWarning(message);
        }
        private static bool CanPlace(CityModuleHouse h,int x,int y,int z){
            if(h.BulkModule==null)AutoAssign(h);
            if(h.BulkModule==null){Notice("У дома отсутствует Bulk Module. Назначь модель каркаса.");return false;}
            if(h.CanPaint(x,y,z,h.Brush))return true;
            var here=h.Find(x,y,z);
            var below=h.Find(x,y-1,z);
            string reason;
            if(h.ReservedShaft(x,y,z))reason="В этой клетке уже проходит шахта сверху.";
            else if(here?.Locked==true)reason="Клетка заморожена. Ctrl+ЛКМ по квадрату карты снимает замок.";
            else if(h.Brush==CityModuleHouse.CellKind.Lift && here?.HasPipes==true)reason="Клетка занята трубами.";
            else if(h.Brush==CityModuleHouse.CellKind.Lift && below?.Locked==true)reason="Клетка этажом ниже заморожена.";
            else if(h.Brush==CityModuleHouse.CellKind.Lift)reason="Шахта пересечётся с инженерным узлом этажом ниже.";
            else reason="Здесь уже установлен другой инженерный модуль.";
            Notice($"({x}, {y}, {z}) {reason}");
            return false;
        }
        private void DrawFittingAngles(CityModuleHouse h)
        {
            var key = _orientationCell;
            if (!key.HasValue || key.Value.y != h.ActiveFloor){
                EditorGUILayout.HelpBox("Щёлкни по клетке с установленной деталью.", MessageType.Info);
                return;
            }
            var pos = key.Value;
            var cell = h.Find(pos.x,pos.y,pos.z);
            if (cell == null || !cell.HasPipes || cell.Locked || cell.PartAt(h.BrushLine)==0){
                EditorGUILayout.HelpBox("На выбранной линии нет доступной детали.", MessageType.Info);
                return;
            }
            int line = h.BrushLine;
            EditorGUILayout.LabelField($"Клетка X {pos.x} / этаж {pos.y} / Z {pos.z}");
            var before = cell.AnglesAt(line);
            using (new EditorGUI.DisabledScope(Application.isPlaying)){
                var angles = CCPipeBuilder.AngleControls(before);
                if (before == angles) return;
                Undo.RecordObject(h,"Поворот арматуры");
                cell.SetAngles(line,angles);
                EditorUtility.SetDirty(h);
                PrefabUtility.RecordPrefabInstancePropertyModifications(h);
                var network = Root(h,false)?.Find(CellName(pos.x,pos.y,pos.z) + "/Трубная сеть");
                var device = CCGridUtilityBuilder.FindFitting(network,cell,line);
                if (device != null) CCPipeBuilder.OrientMount(device,line,angles,true);
                else RebuildRegion(h,pos.x,pos.x,pos.y,pos.y,pos.z,pos.z);
                SceneView.RepaintAll();
            }
        }

        private void PaintFitting(CityModuleHouse h,CityModuleHouse.Cell c,bool remove){
            if(c==null || !c.HasPipes || c.Locked){Notice("Выбери незамороженную клетку с трубами.");return;}
            if (h.RotateFitting){
                if (remove) return;
                _orientationCell=new Vector3Int(c.X,c.Y,c.Z);
                Repaint();
                return;
            }
            int part=remove?0:h.BrushFitting;
            if(c.PartAt(h.BrushLine)==part)return;
            Undo.RecordObject(h,"Сменить арматуру");c.SetPart(h.BrushLine,part);
            EditorUtility.SetDirty(h);RebuildRegion(h,c.X,c.X,c.Y,c.Y,c.Z,c.Z);
        }

        private static bool EraseBrush(CityModuleHouse h, CityModuleHouse.Cell c)
        {
            if(h.Tool==0 && CityModuleHouse.Utility(h.Brush)){
                if(c.Locked)return false;
                if(h.Brush==CityModuleHouse.CellKind.PipeRise && c.PipeVerticalOverlay){c.PipeVerticalOverlay=false;return true;}
                if(h.Brush==CityModuleHouse.CellKind.PipeBranch && c.PipeOverlay){c.PipeOverlay=false;return true;}
                if(c.Kind!=h.Brush)return false;
            }
            return h.Remove(c.X,c.Y,c.Z);
        }

        private static void SetCorner(CityModuleHouse.Cell c, int sx, int sz, bool removed)
        {
            if (c != null) c.SetBeam(CityModuleHouse.Cell.CornerBit(sx, sz), removed);
        }

        /// <summary>Колонна на перекрёстке (i, j) — угол между клетками i−1…i, j−1…j: 0 — нет клеток с колоннами, 1 — стоит, 2 — убрана.</summary>
        private static int ColumnState(CityModuleHouse h, int i, int j, int F)
        {
            bool any = false, removed = false;
            int[] xs = { i - 1, i, i - 1, i }, zs = { j - 1, j - 1, j, j };
            int[] sxs = { 1, -1, 1, -1 }, szs = { 1, 1, -1, -1 };
            for (int k = 0; k < 4; k++)
            {
                CityModuleHouse.Cell c = h.Find(xs[k], F, zs[k]);
                if (c == null || !CityModuleHouse.HasColumns(c.Kind)) continue;
                any = true;
                if (c.BeamRemoved(CityModuleHouse.Cell.CornerBit(sxs[k], szs[k]))) removed = true;
            }
            return !any ? 0 : removed ? 2 : 1;
        }

        /// <summary>Балка на общей стороне клеток a и b: ЛКМ — убрать, ПКМ — вернуть (у обеих — балка общая).</summary>
        private void SetBeamEdge(CityModuleHouse h, CityModuleHouse.Cell a, int sa, CityModuleHouse.Cell b, int sb)
        {
            if (a == null && b == null) return;
            bool removed = _mapBtn != 1;
            Undo.RecordObject(h, removed ? "Убрать балку" : "Вернуть балку");
            if (a != null) a.SetBeam(sa, removed);
            if (b != null) b.SetBeam(sb, removed);
            EditorUtility.SetDirty(h);
        }

        /// <summary>Стена между клетками a (сторона sa) и b (сторона sb): видимая — у одной, «Нет»/«Авто» — у обеих.</summary>
        private void SetEdge(CityModuleHouse h, CityModuleHouse.Cell a, int sa, CityModuleHouse.Cell b, int sb)
        {
            if (a == null && b == null) return;
            CityModuleHouse.WallKind w = _mapBtn == 1 ? CityModuleHouse.WallKind.Auto : h.WallBrush;
            Undo.RecordObject(h, "Стена");
            bool visible = w != CityModuleHouse.WallKind.None && w != CityModuleHouse.WallKind.Auto;
            if (visible)
            {
                if (a != null) { a.SetWall(sa, w); if (b != null) b.SetWall(sb, CityModuleHouse.WallKind.Auto); }
                else b.SetWall(sb, w);
            }
            else
            {
                if (a != null) a.SetWall(sa, w);
                if (b != null) b.SetWall(sb, w);
            }
            EditorUtility.SetDirty(h);
        }

        /// <summary>Инструменты и кисти (в инспекторе и в окошке в сцене).</summary>
        private static void DrawToolbar(CityModuleHouse h, bool compact)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Этаж", GUILayout.Width(36));
                if (GUILayout.Button("−", GUILayout.Width(24))) SetFloor(h, h.ActiveFloor - 1);
                GUILayout.Label(h.ActiveFloor.ToString(), EditorStyles.boldLabel, GUILayout.Width(26));
                if (GUILayout.Button("+", GUILayout.Width(24))) SetFloor(h, h.ActiveFloor + 1);
                bool so = GUILayout.Toggle(h.ShowOtherFloors, "другие этажи", GUILayout.Width(compact ? 96 : 110));
                if (so != h.ShowOtherFloors) { Undo.RecordObject(h, "Этажи"); h.ShowOtherFloors = so; SceneView.RepaintAll(); }
            }
            int t = GUILayout.Toolbar(h.Tool, ToolNames);
            if (t != h.Tool) { Undo.RecordObject(h, "Инструмент"); h.FittingBrush=false;h.Tool = t; }
            if (h.Tool == 0)
            {
                string[] kinds = { "Комната", "Каркас+плита", "Каркас", "Колонны", "Плита", "Крытый лифт", "Трубная комната", "В сторону", "Вверх" };
                int k = GUILayout.SelectionGrid(h.FittingBrush?-1:(int)h.Brush, kinds, compact ? 3 : 5);
                if (k>=0 && (h.FittingBrush || k != (int)h.Brush)) { Undo.RecordObject(h, "Кисть"); h.FittingBrush=false;h.EdgeMode=0;h.Brush = (CityModuleHouse.CellKind)k; }
            }
            else if (h.Tool == 2)
            {
                string[] walls = { "Авто", "Нет", "Стекло", "Кирпич", "Глухая", "Кладка" };
                int w = GUILayout.SelectionGrid((int)h.WallBrush, walls, compact ? 3 : 6);
                if (w != (int)h.WallBrush) { Undo.RecordObject(h, "Стена"); h.WallBrush = (CityModuleHouse.WallKind)w; }
            }
            if (!compact) EditorGUILayout.HelpBox(ToolHelp(h.Tool), MessageType.None);
        }

        private static string ToolHelp(int t)
        {
            switch (t)
            {
                case 0: return "Комната — каркас, плита сверху, стены снаружи (по умолчанию стекло). Каркас+плита — пол/терраса без стен. Каркас — колонны и балки. Колонны — только колонны. Плита — только перекрытие.";
                case 1: return "ЛКМ — стереть клетку (соседи сами достроят свои колонны и стены).";
                case 2: return "ЛКМ по краю клетки — поставить стену этого типа на ближнюю сторону. «Авто» — снаружи у комнат по умолчанию, «Нет» — открытая сторона. Shift+ЛКМ — вернуть «Авто». Стену можно поставить и внутри дома (перегородка).";
                default: return "ЛКМ — заморозить клетку: пересборка её больше не трогает, внутри можно удалять и двигать куски руками. Shift+ЛКМ — разморозить.";
            }
        }

        private static void SetFloor(CityModuleHouse h, int f)
        {
            Undo.RecordObject(h, "Этаж");
            h.ActiveFloor = f;
            SceneView.RepaintAll();
        }

        // ══════════════ СЦЕНА: РИСОВАНИЕ ══════════════
        private void OnSceneGUI()
        {
            CityModuleHouse h = (CityModuleHouse)target;
            if (h == null) return;
            h.Reindex();
            DrawFloorCells(h);
            if (!h.Painting) { if (Tools.hidden) Tools.hidden = false; return; }
            Tools.hidden = true;

            Event e = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive);
            Rect panel = new Rect(10, 10, 320, h.Tool == 0 || h.Tool == 2 ? 212 : 138);

            // окошко с инструментами
            Handles.BeginGUI();
            GUILayout.BeginArea(panel, EditorStyles.helpBox);
            GUILayout.Label("Дом из модулей — " + ToolNames[h.Tool] + (h.Tool == 0 ? ": " + CityModuleHouse.KindName(h.Brush) : h.Tool == 2 ? ": " + CityModuleHouse.WallName(h.WallBrush) : ""), EditorStyles.boldLabel);
            DrawToolbar(h, true);
            if (s_wrap == null) s_wrap = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
            GUILayout.Label(HoverInfo(h), s_wrap);
            GUILayout.EndArea();
            Handles.EndGUI();

            bool overPanel = panel.Contains(e.mousePosition);
            if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(id);

            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.PageUp) { SetFloor(h, h.ActiveFloor + 1); e.Use(); }
                else if (e.keyCode == KeyCode.PageDown) { SetFloor(h, h.ActiveFloor - 1); e.Use(); }
                else if (e.keyCode == KeyCode.Escape) { Undo.RecordObject(h, "Рисование"); h.Painting = false; Tools.hidden = false; Repaint(); e.Use(); return; }
            }

            int cx = 0, cz = 0, side = 0;
            _hover = !overPanel && Pick(h, e.mousePosition, out cx, out cz, out side);
            if (_hover) { _hx = cx; _hz = cz; _hs = side; DrawCursor(h, cx, cz, side, e.shift, e.control); }
            if (e.type == EventType.MouseMove) SceneView.RepaintAll();

            if (overPanel || e.alt) return;
            if (e.type == EventType.MouseDown && e.button == 0 && _hover)
            {
                GUIUtility.hotControl = id;
                Undo.IncrementCurrentGroup();
                _group = Undo.GetCurrentGroup();
                _lastX = int.MinValue; _lastZ = int.MinValue; _lastS = -1;
                Apply(h, cx, cz, side, e.shift, e.control);
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && GUIUtility.hotControl == id)
            {
                if (_hover && !e.control) Apply(h, cx, cz, side, e.shift, false);
                e.Use();
            }
            else if (e.type == EventType.MouseUp && GUIUtility.hotControl == id)
            {
                GUIUtility.hotControl = 0;
                if (_group >= 0) Undo.CollapseUndoOperations(_group);
                _group = -1;
                e.Use();
            }
        }

        private string HoverInfo(CityModuleHouse h)
        {
            if (!_hover) return "Наведи на сетку этажа " + h.ActiveFloor + ".";
            CityModuleHouse.Cell c = h.Find(_hx, h.ActiveFloor, _hz);
            string s = "Клетка " + _hx + ", " + _hz + ": ";
            if (c == null) return s + "пусто";
            return s + CityModuleHouse.KindName(c.Kind) + (c.Locked ? " (заморожена)" : "") + "; стены +X " + CityModuleHouse.WallName(c.PX) + ", −X " + CityModuleHouse.WallName(c.NX) +
                   ", +Z " + CityModuleHouse.WallName(c.PZ) + ", −Z " + CityModuleHouse.WallName(c.NZ);
        }

        /// <summary>Мышь → клетка на текущем этаже (+ ближняя сторона для стен).</summary>
        private static bool Pick(CityModuleHouse h, Vector2 mouse, out int cx, out int cz, out int side)
        {
            cx = 0; cz = 0; side = 0;
            Ray ray = HandleUtility.GUIPointToWorldRay(mouse);
            Transform t = h.transform;
            Plane pl = new Plane(t.up, t.TransformPoint(new Vector3(0f, h.ActiveFloor * h.Height, 0f)));
            float d;
            if (!pl.Raycast(ray, out d)) return false;
            Vector3 lp = t.InverseTransformPoint(ray.GetPoint(d));
            float P = Mathf.Max(0.01f, h.Pitch);
            cx = Mathf.RoundToInt(lp.x / P); cz = Mathf.RoundToInt(lp.z / P);
            float fx = lp.x / P - cx, fz = lp.z / P - cz;
            side = Mathf.Abs(fx) > Mathf.Abs(fz) ? (fx > 0f ? 0 : 1) : (fz > 0f ? 2 : 3);
            return true;
        }

        private static void DrawCursor(CityModuleHouse h, int cx, int cz, int side, bool shift, bool ctrl)
        {
            float P = h.Pitch, H = h.Height;
            Handles.matrix = h.transform.localToWorldMatrix;
            Vector3 c = h.LocalPos(cx, h.ActiveFloor, cz);
            Color col = h.Tool == 1 || shift ? new Color(1f, 0.3f, 0.3f) : ctrl ? Color.white : h.Tool == 0 ? CityModuleHouse.KindColor(h.Brush) : h.Tool == 3 ? new Color(0.8f, 0.6f, 1f) : Color.yellow;
            Handles.color = col;
            if (h.Tool == 2)
            {
                Vector3 n = new Vector3(DX[side], 0f, DZ[side]), r = new Vector3(-n.z, 0f, n.x);
                Vector3 e = c + n * P * 0.5f;
                Vector3 a = e - r * P * 0.5f, b = e + r * P * 0.5f;
                Handles.DrawAAPolyLine(6f, a, b, b + Vector3.up * H, a + Vector3.up * H, a);
                Handles.DrawWireCube(c + Vector3.up * 0.05f, new Vector3(P, 0.1f, P));
            }
            else
            {
                Handles.DrawWireCube(c + Vector3.up * H * 0.5f, new Vector3(P, H, P));
                Color f = col; f.a = 0.15f;
                Vector3[] q = { c + new Vector3(-P, 0, -P) * 0.5f, c + new Vector3(-P, 0, P) * 0.5f, c + new Vector3(P, 0, P) * 0.5f, c + new Vector3(P, 0, -P) * 0.5f };
                Handles.DrawSolidRectangleWithOutline(q, f, col);
            }
            // сетка вокруг курсора
            Handles.color = new Color(1f, 1f, 1f, 0.12f);
            int R = 6;
            for (int i = -R; i <= R + 1; i++)
            {
                float k = (i - 0.5f) * P;
                Handles.DrawLine(c + new Vector3(k, 0, -(R + 0.5f) * P), c + new Vector3(k, 0, (R + 0.5f) * P));
                Handles.DrawLine(c + new Vector3(-(R + 0.5f) * P, 0, k), c + new Vector3((R + 0.5f) * P, 0, k));
            }
            Handles.matrix = Matrix4x4.identity;
        }

        /// <summary>Клетки текущего этажа — заливкой на полу (видно, что где).</summary>
        private static void DrawFloorCells(CityModuleHouse h)
        {
            if (!h.Painting) return;
            float P = h.Pitch;
            Handles.matrix = h.transform.localToWorldMatrix;
            foreach (CityModuleHouse.Cell c in h.Cells)
            {
                if (c == null || c.Y != h.ActiveFloor) continue;
                Vector3 p = h.LocalPos(c.X, c.Y, c.Z) + Vector3.up * 0.03f;
                Color k = CityModuleHouse.KindColor(c.Kind);
                Color f = k; f.a = c.Locked ? 0.4f : 0.18f;
                float s = P * 0.47f;
                Vector3[] q = { p + new Vector3(-s, 0, -s), p + new Vector3(-s, 0, s), p + new Vector3(s, 0, s), p + new Vector3(s, 0, -s) };
                Handles.DrawSolidRectangleWithOutline(q, f, c.Locked ? new Color(0.8f, 0.6f, 1f) : k);
            }
            Handles.matrix = Matrix4x4.identity;
        }

        private void Apply(CityModuleHouse h, int x, int z, int side, bool shift, bool ctrl)
        {
            int y = h.ActiveFloor;
            if (x == _lastX && z == _lastZ && (h.Tool != 2 || side == _lastS)) return;
            _lastX = x; _lastZ = z; _lastS = side;
            CityModuleHouse.Cell c = h.Find(x, y, z);
            if (ctrl)
            {
                if (c != null) { Undo.RecordObject(h, "Взять тип"); h.Brush = c.Kind; h.Tool = 0; h.FittingBrush=false; Repaint(); }
                return;
            }
            if(h.FittingBrush && h.Tool==0){PaintFitting(h,c,shift);return;}
            switch (h.Tool)
            {
                case 0:
                    if (shift && h.GhostBrush) { if (c == null || !c.IsGhost || c.Locked) return; Undo.RecordObject(h, "Из призраков"); c.GhostParts = 0; c.GhostBits = 0; }
                    else if (shift) { if (c == null) return; Undo.RecordObject(h, "Стереть клетку"); if(!EraseBrush(h,c))return; }
                    else if (h.GhostBrush && h.GhostTool == 2) return;
                    else
                    {
                        bool same = c != null && c.Kind==h.Brush && !c.HasPipes;
                        if (!CanPlace(h,x,y,z) || (same && (!h.GhostBrush || c.GhostParts == h.GhostMask))) return;
                        Undo.RecordObject(h, "Клетка"); PaintCell(h, x, y, z);
                    }
                    break;
                case 1:
                    if (c == null) return;
                    Undo.RecordObject(h, "Стереть клетку"); h.Remove(x, y, z);
                    break;
                case 2:
                    {
                        if (c == null) return;
                        Undo.RecordObject(h, "Стена");
                        CityModuleHouse.WallKind w = shift ? CityModuleHouse.WallKind.Auto : h.WallBrush;
                        c.SetWall(side, w);
                        CityModuleHouse.Cell n = h.Find(x + DX[side], y, z + DZ[side]);
                        if (n != null && w != CityModuleHouse.WallKind.Auto && w != CityModuleHouse.WallKind.None) n.SetWall(CityModuleHouse.Opp(side), CityModuleHouse.WallKind.Auto);   // не дублировать
                        break;
                    }
                default:
                    if (c == null) return;
                    Undo.RecordObject(h, "Замок");
                    c.Locked = !shift;
                    EditorUtility.SetDirty(h);
                    return;                                      // заморозка ничего не пересобирает
            }
            EditorUtility.SetDirty(h);
            RebuildRegion(h, x, x, y, y, z, z);
        }

        // ══════════════ ОПЕРАЦИИ С КЛЕТКАМИ ══════════════
        private static void Fill(CityModuleHouse h, int x0, int z0, int w, int d, bool erase)
        {
            if(h.Tool==0 && h.FittingBrush && h.RotateFitting){Notice("Для поворота выбери одну клетку.");return;}
            Undo.IncrementCurrentGroup();
            int g = Undo.GetCurrentGroup();
            Undo.RecordObject(h, erase ? "Стереть прямоугольник" : "Залить");
            int y = h.ActiveFloor;
            for (int x = x0; x < x0 + w; x++)
                for (int z = z0; z < z0 + d; z++)
                {
                    if(!erase && h.FittingBrush && h.Tool==0){
                        var cell=h.Find(x,y,z);
                        if(cell!=null && cell.HasPipes && !cell.Locked)cell.SetPart(h.BrushLine,h.BrushFitting);
                    }else if (erase) h.Remove(x, y, z); else PaintCell(h, x, y, z);
                }
            EditorUtility.SetDirty(h);
            RebuildRegion(h, x0, x0 + w - 1, y, y, z0, z0 + d - 1);
            Undo.CollapseUndoOperations(g);
        }

        private static void ClearFloor(CityModuleHouse h, int y)
        {
            int x0, x1, z0, z1;
            if (!FloorBox(h, y, out x0, out x1, out z0, out z1)) return;
            Undo.IncrementCurrentGroup();
            int g = Undo.GetCurrentGroup();
            Undo.RecordObject(h, "Очистить этаж");
            h.Cells.RemoveAll(c => c != null && c.Y == y);
            h.Reindex();
            EditorUtility.SetDirty(h);
            RebuildRegion(h, x0, x1, y, y, z0, z1);
            Undo.CollapseUndoOperations(g);
        }

        private static bool FloorBox(CityModuleHouse h, int y, out int x0, out int x1, out int z0, out int z1)
        {
            x0 = int.MaxValue; x1 = int.MinValue; z0 = int.MaxValue; z1 = int.MinValue;
            foreach (CityModuleHouse.Cell c in h.Cells)
            {
                if (c == null || c.Y != y) continue;
                x0 = Mathf.Min(x0, c.X); x1 = Mathf.Max(x1, c.X); z0 = Mathf.Min(z0, c.Z); z1 = Mathf.Max(z1, c.Z);
            }
            return x0 <= x1;
        }

        /// <summary>Скопировать этаж src на этажи t0…t1 (с отражением по X/Z относительно габарита этажа).</summary>
        private static void CopyFloors(CityModuleHouse h, int src, int t0, int t1, bool mx, bool mz)
        {
            int x0, x1, z0, z1;
            if (!FloorBox(h, src, out x0, out x1, out z0, out z1)) { Debug.LogWarning("[Дом-модули] на этаже " + src + " нет клеток.", h); return; }
            if (t1 < t0) { int tt = t0; t0 = t1; t1 = tt; }
            List<CityModuleHouse.Cell> from = new List<CityModuleHouse.Cell>();
            foreach (CityModuleHouse.Cell c in h.Cells) if (c != null && c.Y == src) from.Add(c.Copy());
            var planned = new Dictionary<Vector3Int,CityModuleHouse.Cell>();
            foreach(var existing in h.Cells)
                if(existing!=null && (existing.Y<t0 || existing.Y>t1 || (existing.Y==src && !mx && !mz)))
                    planned[new Vector3Int(existing.X,existing.Y,existing.Z)]=existing;
            for(int level=t0;level<=t1;level++)
                foreach(var cell in from)
                    planned[new Vector3Int(mx?x0+x1-cell.X:cell.X,level,mz?z0+z1-cell.Z:cell.Z)]=cell;
            foreach(var pair in planned)
                if(pair.Value.Kind==CityModuleHouse.CellKind.Lift && planned.TryGetValue(pair.Key+Vector3Int.down,out var under) && (under.Locked || under.HasPipes || CityModuleHouse.Utility(under.Kind))){
                    Debug.LogWarning("Копирование перекроет шахту лифта замороженной клеткой или инженерным узлом.");return;
                }
            Undo.IncrementCurrentGroup();
            int g = Undo.GetCurrentGroup();
            Undo.RecordObject(h, "Копировать этаж");
            int bx0 = x0, bx1 = x1, bz0 = z0, bz1 = z1;
            for (int t = t0; t <= t1; t++)
            {
                if (t == src && !(mx || mz)) continue;
                int tx0, tx1, tz0, tz1;
                if (FloorBox(h, t, out tx0, out tx1, out tz0, out tz1)) { bx0 = Mathf.Min(bx0, tx0); bx1 = Mathf.Max(bx1, tx1); bz0 = Mathf.Min(bz0, tz0); bz1 = Mathf.Max(bz1, tz1); }
                int tl = t;
                h.Cells.RemoveAll(c => c != null && c.Y == tl);
                h.Reindex();
                foreach (CityModuleHouse.Cell f in from)
                {
                    CityModuleHouse.Cell n = f.Copy();
                    n.Y = t;
                    n.Locked = false;
                    if (h.GhostBrush) n.GhostParts = h.GhostMask;                       // призрачный режим: копия — чертёж
                    if (mx) { n.X = x0 + x1 - f.X; n.PX = f.NX; n.NX = f.PX; n.BeamOff = SwapBits(SwapBits(SwapBits(n.BeamOff, 0, 1), 5, 6), 7, 8); n.GhostBits = SwapBits(SwapBits(SwapBits(SwapBits(n.GhostBits, 0, 1), 5, 6), 7, 8), 9, 10); }
                    if (mz) { n.Z = z0 + z1 - f.Z; n.PZ = f.NZ; n.NZ = f.PZ; n.BeamOff = SwapBits(SwapBits(SwapBits(n.BeamOff, 2, 3), 5, 7), 6, 8); n.GhostBits = SwapBits(SwapBits(SwapBits(SwapBits(n.GhostBits, 2, 3), 5, 7), 6, 8), 11, 12); }
                    h.Cells.Add(n);
                }
                h.Reindex();
            }
            EditorUtility.SetDirty(h);
            RebuildRegion(h, bx0, bx1, Mathf.Min(t0, src), Mathf.Max(t1, src), bz0, bz1);
            Undo.CollapseUndoOperations(g);
            Debug.Log("[Дом-модули] этаж " + src + " → " + (t0 == t1 ? t0.ToString() : t0 + "…" + t1) + (mx ? ", отражён по X" : "") + (mz ? ", отражён по Z" : "") + ".", h);
        }

        private static int SwapBits(int v, int a, int b)
        {
            bool ba = (v & (1 << a)) != 0, bb = (v & (1 << b)) != 0;
            v &= ~((1 << a) | (1 << b));
            if (ba) v |= 1 << b;
            if (bb) v |= 1 << a;
            return v;
        }

        // ══════════════ СБОРКА ══════════════
        public static void AutoAssign(CityModuleHouse h)
        {
            if (h.BulkModule != null && h.GlassModule != null && h.BrickModule != null) return;
            Undo.RecordObject(h, "Модули");
            CityFloorGenerator gen = Object.FindFirstObjectByType<CityFloorGenerator>();
            if (h.BulkModule == null) h.BulkModule = gen != null && gen.BulkModule != null ? gen.BulkModule : ByGuid(CityFloorGenerator.GuidBulk);
            if (h.GlassModule == null) h.GlassModule = gen != null && gen.GlassModule != null ? gen.GlassModule : ByGuid(CityFloorGenerator.GuidGlass);
            if (h.BrickModule == null) h.BrickModule = gen != null && gen.BrickModule != null ? gen.BrickModule : ByGuid(CityFloorGenerator.GuidBrick);
            EditorUtility.SetDirty(h);
            if (h.BulkModule == null) Debug.LogWarning("[Дом-модули] не нашёл балочный модуль — укажи его в поле Bulk Module.", h);
        }

        private static GameObject ByGuid(string guid)
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            return string.IsNullOrEmpty(p) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(p);
        }

        private static Transform Root(CityModuleHouse h, bool create)
        {
            Transform r = h.transform.Find(CityModuleHouse.BuiltName);
            if (r != null || !create) return r;
            GameObject go = new GameObject(CityModuleHouse.BuiltName);
            go.transform.SetParent(h.transform, false);
            Undo.RegisterCreatedObjectUndo(go, "Дом");
            return go.transform;
        }

        private static string CellName(int x, int y, int z) { return "C_" + x + "_" + y + "_" + z; }

        public static void DestroyBuilt(CityModuleHouse h)
        {
            Transform r = Root(h, false);
            if (r != null) Undo.DestroyObjectImmediate(r.gameObject);
        }

        public static void RebuildAll(CityModuleHouse h)
        {
            AutoAssign(h);
            if (h.BulkModule == null) return;
            h.Measure();
            h.Reindex();
            Transform r = Root(h, true);
            // сироты и незамороженные — снести
            List<GameObject> kill = new List<GameObject>();
            foreach (Transform ch in r)
            {
                int x, y, z;
                CityModuleHouse.Cell c = ParseName(ch.name, out x, out y, out z) ? h.Find(x, y, z) : null;
                if (c == null || !c.Locked) kill.Add(ch.gameObject);
            }
            foreach (GameObject k in kill) Undo.DestroyObjectImmediate(k);
            if (h.ApplyMaterials) EnsureMaterials(h);
            int n = 0;
            foreach (CityModuleHouse.Cell c in h.Cells)
            {
                if (c == null) continue;
                if (c.Locked && r.Find(CellName(c.X, c.Y, c.Z)) != null) continue;
                GameObject go = BuildCell(h, c, r);
                if (go != null) { Undo.RegisterCreatedObjectUndo(go, "Дом"); n++; }
            }
            if (h.Log) Debug.Log("[Дом-модули] пересобрано клеток: " + n + " (всего " + h.Cells.Count + ").", h);
        }

        private static bool ParseName(string name, out int x, out int y, out int z)
        {
            x = y = z = 0;
            if (!name.StartsWith("C_")) return false;
            string[] p = name.Substring(2).Split('_');
            return p.Length == 3 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y) && int.TryParse(p[2], out z);
        }

        /// <summary>Пересобрать клетки в коробке + соседей (колонны, балки, стены) + этаж над ней (пол снизу).</summary>
        public static void RebuildRegion(CityModuleHouse h, int x0, int x1, int y0, int y1, int z0, int z1)
        {
            AutoAssign(h);
            if (h.BulkModule == null) return;
            h.Reindex();
            Transform r = Root(h, true);
            if (h.ApplyMaterials) EnsureMaterials(h);
            for (int y = y0-1; y <= y1 + 1; y++)
                for (int x = x0 - 1; x <= x1 + 1; x++)
                    for (int z = z0 - 1; z <= z1 + 1; z++)
                    {
                        CityModuleHouse.Cell c = h.Find(x, y, z);
                        Transform old = r.Find(CellName(x, y, z));
                        if (c != null && c.Locked && old != null) continue;
                        if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
                        if (c == null) continue;
                        GameObject go = BuildCell(h, c, r);
                        if (go != null) Undo.RegisterCreatedObjectUndo(go, "Дом");
                    }
        }

        private static int Hash(int x, int y, int z) { unchecked { return x * 73856093 ^ y * 19349663 ^ z * 83492791; } }

        private static GameObject BuildCell(CityModuleHouse h, CityModuleHouse.Cell c, Transform root)
        {
            GameObject cg = new GameObject(CellName(c.X, c.Y, c.Z));
            cg.transform.SetParent(root, false);
            cg.transform.localPosition = h.LocalPos(c.X, c.Y, c.Z);
            System.Random rnd = new System.Random(Hash(c.X, c.Y, c.Z));
            CityModuleHouse.CellKind k = c.Kind;

            if(k==CityModuleHouse.CellKind.PipeBranch || k==CityModuleHouse.CellKind.PipeRise){
                CatCooks.SiteTools.CCGridUtilityBuilder.Build(h,c,cg.transform);return Ghostify(h, c, cg);
            }
            bool shaft=h.ReservedShaft(c.X,c.Y,c.Z);
            // каркас: колонны / балки / плита сверху
            GameObject b = Spawn(h.BulkModule, cg.transform, 0, h.ModuleScale, "Bulk");
            KeepBulkParts(b, CityModuleHouse.HasColumns(k), CityModuleHouse.HasBeams(k) && !shaft, CityModuleHouse.HasSlab(k) && !shaft && !c.VerticalPipe);
            if (h.HideRoofPlates && h.Find(c.X, c.Y + 1, c.Z) == null) RemoveRoofPlates(h, cg.transform, b);
            Dedupe(h, cg.transform, b, c);
            if (h.ApplyMaterials) Paint(h, b, h.BulkMaterial, rnd);
            FinishSlabs(h, b);

            // пол снизу (если под клеткой нет плиты)
            if (h.FloorUnder && CityModuleHouse.WantsFloor(k) && !c.VerticalPipe)
            {
                CityModuleHouse.Cell below = h.Find(c.X, c.Y - 1, c.Z);
                if (below == null || !CityModuleHouse.HasSlab(below.Kind))
                {
                    GameObject f = Spawn(h.BulkModule, cg.transform, 0, h.ModuleScale, "FloorUnder");
                    f.transform.localPosition = Vector3.down * h.SlabTop;
                    OnlySlab(f);
                    FitSlab(h, cg.transform, f);
                    if (h.ApplyMaterials) Paint(h, f, h.BulkMaterial, rnd);
                    FinishSlabs(h, f);
                }
            }

            // стены
            for (int s = 0; s < 4; s++)
            {
                if((shaft || k==CityModuleHouse.CellKind.Lift) && s==2)continue;
                CityModuleHouse.WallKind w = h.ResolveWall(c, s);
                if (w == CityModuleHouse.WallKind.None || w == CityModuleHouse.WallKind.Auto) continue;
                if (w == CityModuleHouse.WallKind.Masonry) { CityMasonryWall.Build(h, cg.transform, s, "Wall_" + SideName(s)); continue; }   // v141: кладка — кодом, без модели
                bool glass = w == CityModuleHouse.WallKind.Glass;
                GameObject src = glass ? h.GlassModule : h.BrickModule;
                if (src == null) continue;
                GameObject wg = Spawn(src, cg.transform, rnd.Next(4), h.ModuleScale, "Wall_" + SideName(s));
                if (!glass) OrientBrick(h, cg.transform, wg, src, s, w != CityModuleHouse.WallKind.BrickBlank);
                int mask = 0;
                if (s < 2)
                {
                    if (h.ResolveWall(c, 3) != CityModuleHouse.WallKind.None) mask |= 1;   // угол со стороны −Z
                    if (h.ResolveWall(c, 2) != CityModuleHouse.WallKind.None) mask |= 2;   // угол со стороны +Z
                }
                KeepSide(h, cg.transform, wg, s, mask);
                if (h.ApplyMaterials) Paint(h, wg, glass ? h.GlassMaterial : h.BrickMaterial, rnd);
                if (h.AddColliders) AddBoxes(wg);
            }
            CatCooks.SiteTools.CCGridUtilityBuilder.Build(h,c,cg.transform);
            return Ghostify(h, c, cg);
        }

        /// <summary>Клетка-призрак: выбранные части — полупрозрачный чертёж, настоящие материалы — в CCGhostCell.</summary>
        private static GameObject Ghostify(CityModuleHouse h, CityModuleHouse.Cell c, GameObject cg)
        {
            if (c.GhostParts != 0 || c.GhostBits != 0)
                global::CatCooks.Crews.CCGhostCell.Apply(cg, c.GhostParts, c.GhostBits, h.Pitch * 0.5f, global::CatCooks.Crews.EditorTools.CCGhostEditor.GhostMaterial());
            return cg;
        }

        private static string SideName(int s) { return s == 0 ? "PX" : s == 1 ? "NX" : s == 2 ? "PZ" : "NZ"; }

        private static GameObject Spawn(GameObject src, Transform parent, int rot90, float scale, string name)
        {
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(src, parent);
            if (go == null) go = Object.Instantiate(src, parent);
            if (PrefabUtility.IsPartOfPrefabInstance(go)) PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.name = name;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.Euler(0f, rot90 * 90f, 0f) * src.transform.localRotation;
            go.transform.localScale = Vector3.Scale(src.transform.localScale, Vector3.one * scale);
            return go;
        }

        /// <summary>Центр рендерера в осях клетки (клетка — дочерний объект дома без поворота).</summary>
        private static Vector3 InCell(Transform cell, Renderer r) { return cell.InverseTransformPoint(r.bounds.center); }

        /// <summary>Габарит рендерера в осях клетки (по углам меша — точно и при повороте дома).</summary>
        private static Bounds LocalBounds(Transform cell, Renderer r)
        {
            MeshFilter mf = r.GetComponent<MeshFilter>();
            Bounds mb = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds : new Bounds(r.transform.InverseTransformPoint(r.bounds.center), Vector3.zero);
            Matrix4x4 m = cell.worldToLocalMatrix * r.transform.localToWorldMatrix;
            Bounds o = new Bounds(m.MultiplyPoint3x4(mb.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                Vector3 p = new Vector3((i & 1) == 0 ? mb.min.x : mb.max.x, (i & 2) == 0 ? mb.min.y : mb.max.y, (i & 4) == 0 ? mb.min.z : mb.max.z);
                o.Encapsulate(m.MultiplyPoint3x4(p));
            }
            return o;
        }

        /// <summary>0 — колонна, 1 — балка, 2 — плита/пластина, −1 — неизвестно.</summary>
        private static int PartOf(Renderer r)
        {
            string n = r.gameObject.name.ToLowerInvariant();
            if (n.Contains("vertical")) return 0;
            if (n.Contains("horizontal")) return 1;
            if (n.Contains("beton") || n.Contains("profile") || n.Contains("floor") || n.Contains("connector") || n.Contains("plate")) return 2;
            Bounds b = r.bounds;
            if (b.size.y > Mathf.Max(b.size.x, b.size.z)) return 0;
            if (b.size.y < 0.05f * Mathf.Max(b.size.x, b.size.z)) return 2;
            return 1;
        }

        private static void KeepBulkParts(GameObject mod, bool columns, bool beams, bool slab)
        {
            List<GameObject> kill = new List<GameObject>();
            foreach (Renderer r in mod.GetComponentsInChildren<Renderer>(true))
            {
                int p = PartOf(r);
                bool keep = p == 0 ? columns : p == 1 ? beams : slab;
                if (!keep) kill.Add(r.gameObject);
            }
            foreach (GameObject k in kill) if (k != null && k != mod) Object.DestroyImmediate(k);
        }

        /// <summary>Пластины-коннекторы наверху колонн (над крышей торчат «крестиками») — убрать.</summary>
        private static void RemoveRoofPlates(CityModuleHouse h, Transform cell, GameObject mod)
        {
            List<GameObject> kill = new List<GameObject>();
            foreach (Renderer r in mod.GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name.ToLowerInvariant();
                if (!n.Contains("connector") && !(n.Contains("plate") && !n.Contains("beton"))) continue;
                if (InCell(cell, r).y > h.Height * 0.6f) kill.Add(r.gameObject);
            }
            foreach (GameObject k in kill) if (k != null && k != mod) Object.DestroyImmediate(k);
        }

        private static void OnlySlab(GameObject mod)
        {
            List<GameObject> kill = new List<GameObject>();
            foreach (Renderer r in mod.GetComponentsInChildren<Renderer>(true))
                if (!r.gameObject.name.ToLowerInvariant().Contains("beton")) kill.Add(r.gameObject);
            foreach (GameObject k in kill) if (k != null && k != mod) Object.DestroyImmediate(k);
        }

        private static bool Occ(CityModuleHouse h, int x, int y, int z, int part)
        {
            CityModuleHouse.Cell c = h.Find(x, y, z);
            if (c == null || (part!=0 && h.ReservedShaft(x,y,z)) || (part==2 && c.VerticalPipe)) return false;
            return part == 0 ? CityModuleHouse.HasColumns(c.Kind) : part == 1 ? CityModuleHouse.HasBeams(c.Kind) : CityModuleHouse.HasSlab(c.Kind);
        }

        /// <summary>Общие колонны/балки/пластины — только у одной клетки (как у генератора этажа), с учётом типа соседей.</summary>
        private static void Dedupe(CityModuleHouse h, Transform cell, GameObject mod, CityModuleHouse.Cell c)
        {
            float half = h.Pitch * 0.5f;
            int x = c.X, y = c.Y, z = c.Z;
            List<GameObject> kill = new List<GameObject>();
            foreach (Renderer r in mod.GetComponentsInChildren<Renderer>(true))
            {
                if (r.gameObject.name.ToLowerInvariant().Contains("beton")) continue;
                int part = PartOf(r);
                Vector3 lc = InCell(cell, r);
                float nx = lc.x / half, nz = lc.z / half;
                bool ex = Mathf.Abs(nx) > 0.6f, ez = Mathf.Abs(nz) > 0.6f;
                int sx = nx > 0f ? 1 : -1, sz = nz > 0f ? 1 : -1;
                bool keep = true;
                if (ex && ez)
                {
                    int kx = x + (sx > 0 ? 1 : 0), kz = z + (sz > 0 ? 1 : 0);
                    int[] cxs = { kx - 1, kx, kx - 1, kx }, czs = { kz - 1, kz - 1, kz, kz };
                    int ox = int.MinValue, oz = int.MinValue;
                    for (int i = 0; i < 4; i++) if (Occ(h, cxs[i], y, czs[i], part)) { ox = cxs[i]; oz = czs[i]; break; }
                    keep = ox == x && oz == z;
                    if (keep && (part == 0 || part == 2) && c.BeamRemoved(CityModuleHouse.Cell.CornerBit(sx, sz))) keep = false;   // колонна убрана на карте (и пластина на ней)
                }
                else if (ex) keep = sx > 0 || !Occ(h, x - 1, y, z, part);
                else if (ez) keep = sz > 0 || !Occ(h, x, y, z - 1, part);
                if (keep && part == 1)                                               // балки, убранные на карте
                {
                    if (ex && !ez) keep = !c.BeamRemoved(sx > 0 ? 0 : 1);
                    else if (ez && !ex) keep = !c.BeamRemoved(sz > 0 ? 2 : 3);
                    else if (!ex && !ez) keep = !c.BeamRemoved(4) && !c.VerticalPipe;
                }
                if (!keep) kill.Add(r.gameObject);
            }
            foreach (GameObject k in kill) if (k != null && k != mod) Object.DestroyImmediate(k);
            FitSlab(h, cell, mod);
        }

        /// <summary>Плита — ровно в клетку (соседние плиты не налезают и не мерцают).</summary>
        private static void FitSlab(CityModuleHouse h, Transform cell, GameObject mod)
        {
            List<Renderer> slabs = new List<Renderer>();
            foreach (Renderer r in mod.GetComponentsInChildren<Renderer>(true))
                if (r.gameObject.name.ToLowerInvariant().Contains("beton")) slabs.Add(r);
            if (slabs.Count == 0) return;
            Bounds sb = LocalBounds(cell, slabs[0]);
            foreach (Renderer r in slabs) sb.Encapsulate(LocalBounds(cell, r));
            float P = h.Pitch;
            float fx = sb.size.x > P * 1.005f ? P / sb.size.x : 1f, fz = sb.size.z > P * 1.005f ? P / sb.size.z : 1f;
            if (fx >= 1f && fz >= 1f) return;
            GameObject fit = new GameObject("SlabFit");
            fit.transform.SetParent(mod.transform, false);
            fit.transform.position = cell.TransformPoint(new Vector3(0f, sb.center.y, 0f));
            fit.transform.rotation = cell.rotation;
            fit.transform.localScale = Vector3.one;
            Vector3 ls = fit.transform.lossyScale;
            foreach (Renderer r in slabs) r.transform.SetParent(fit.transform, true);
            // масштаб в осях клетки: делим на масштаб родителя, чтобы получить ровно fx / fz
            fit.transform.localScale = new Vector3(fx, 1f, fz);
            if (Mathf.Abs(ls.x - ls.z) > 0.001f) Debug.LogWarning("[Дом-модули] у модуля неравный масштаб по X/Z — плита может встать неточно.", mod);
        }

        private static void KeepSide(CityModuleHouse h, Transform cell, GameObject mod, int s, int cornerMask)
        {
            float half = h.Pitch * 0.5f;
            List<GameObject> kill = new List<GameObject>();
            foreach (Renderer r in mod.GetComponentsInChildren<Renderer>(true))
            {
                Vector3 lc = InCell(cell, r);
                float nx = lc.x / half, nz = lc.z / half;
                bool cx = Mathf.Abs(nx) > 0.85f, cz = Mathf.Abs(nz) > 0.85f;
                bool keep = false;
                if (cx && cz)
                {
                    bool ourX = (s == 0 && nx > 0f) || (s == 1 && nx < 0f);
                    if (s < 2 && ourX) keep = (nz < 0f && (cornerMask & 1) != 0) || (nz > 0f && (cornerMask & 2) != 0);
                }
                else if (cx && !cz) keep = (s == 0 && nx > 0f) || (s == 1 && nx < 0f);
                else if (cz && !cx) keep = (s == 2 && nz > 0f) || (s == 3 && nz < 0f);
                if (!keep) kill.Add(r.gameObject);
            }
            foreach (GameObject k in kill) if (k != null && k != mod) Object.DestroyImmediate(k);
        }

        private static void OrientBrick(CityModuleHouse h, Transform cell, GameObject mod, GameObject src, int s, bool wantWindow)
        {
            float half = h.Pitch * 0.5f;
            for (int k = 0; k < 4; k++)
            {
                mod.transform.localRotation = Quaternion.Euler(0f, k * 90f, 0f) * src.transform.localRotation;
                foreach (Renderer r in mod.GetComponentsInChildren<Renderer>(true))
                {
                    string n = r.gameObject.name.ToLowerInvariant();
                    if (!n.Contains("wall")) continue;
                    Vector3 lc = InCell(cell, r);
                    float nx = lc.x / half, nz = lc.z / half;
                    bool cx = Mathf.Abs(nx) > 0.85f, cz = Mathf.Abs(nz) > 0.85f;
                    bool onSide = (cx && !cz && ((s == 0 && nx > 0f) || (s == 1 && nx < 0f))) || (cz && !cx && ((s == 2 && nz > 0f) || (s == 3 && nz < 0f)));
                    if (!onSide) continue;
                    if (n.Contains("window") == wantWindow) return;
                }
            }
        }

        private static void FinishSlabs(CityModuleHouse h, GameObject mod)
        {
            foreach (Renderer r in mod.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.gameObject.name.ToLowerInvariant().Contains("beton")) continue;
                if (h.AddColliders && r.GetComponent<Collider>() == null) r.gameObject.AddComponent<BoxCollider>();
                if (h.MarkWet && r.GetComponent<CityWetSurface>() == null)
                {
                    CityWetSurface w = r.gameObject.AddComponent<CityWetSurface>();
                    w.IncludeChildren = false;
                }
            }
        }

        private static void AddBoxes(GameObject mod)
        {
            foreach (Renderer r in mod.GetComponentsInChildren<Renderer>(true))
            {
                if (r.GetComponent<Collider>() != null) continue;
                r.gameObject.AddComponent<BoxCollider>();
            }
        }

        // ══════════════ МАТЕРИАЛЫ (общие с генератором этажа) ══════════════
        private const string MatFolder = "Assets/Generated/City/Floor";

        private static void EnsureMaterials(CityModuleHouse h)
        {
            if (h.ClearGlassMaterial == null)
            {
                MakeFolder(MatFolder);
                string cp = MatFolder + "/CC_House_GlassClear.mat";
                Material cm = AssetDatabase.LoadAssetAtPath<Material>(cp);
                Shader cs = Shader.Find("CatCooks/City/Glass Clear");
                if (cm == null && cs != null) { cm = new Material(cs); AssetDatabase.CreateAsset(cm, cp); }
                if (cm == null) Debug.LogWarning("[Дом-модули] шейдер CatCooks/City/Glass Clear не найден — положи CityGlassClear.shader в Shaders города.", h);
                Undo.RecordObject(h, "Стекло");
                h.ClearGlassMaterial = cm;
                EditorUtility.SetDirty(h);
            }
            if (h.BulkMaterial != null && h.BrickMaterial != null && h.GlassMaterial != null && h.WindowMaterial != null) return;
            MakeFolder(MatFolder);
            Undo.RecordObject(h, "Материалы");
            CityFloorGenerator gen = Object.FindFirstObjectByType<CityFloorGenerator>();
            if (h.BulkMaterial == null) h.BulkMaterial = gen != null && gen.BulkMaterial != null ? gen.BulkMaterial : ToonMat("CC_Floor_Bulk", Tex(CityFloorGenerator.GuidTexBulk, "bulk_module_AlbedoTransparency"));
            if (h.BrickMaterial == null) h.BrickMaterial = gen != null && gen.BrickMaterial != null ? gen.BrickMaterial : ToonMat("CC_Floor_Brick", Tex(CityFloorGenerator.GuidTexBrick, "brick module_AlbedoTransparency"));
            if (h.GlassMaterial == null) h.GlassMaterial = gen != null && gen.GlassMaterial != null ? gen.GlassMaterial : ToonMat("CC_Floor_GlassFrame", Tex(CityFloorGenerator.GuidTexGlass, "glass_module_AlbedoTransparency"));
            if (h.WindowMaterial == null)
            {
                if (gen != null && gen.WindowMaterial != null) h.WindowMaterial = gen.WindowMaterial;
                else
                {
                    string path = MatFolder + "/CC_Floor_Window.mat";
                    Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
                    Shader sh = Shader.Find("CatCooks/City/Window Glass");
                    if (m == null && sh != null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
                    h.WindowMaterial = m;
                }
            }
            EditorUtility.SetDirty(h);
            AssetDatabase.SaveAssets();
        }

        private static Texture2D Tex(string guid, string search)
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            Texture2D t = string.IsNullOrEmpty(p) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(p);
            if (t != null) return t;
            foreach (string gd in AssetDatabase.FindAssets(search + " t:Texture2D"))
            {
                t = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(gd));
                if (t != null) return t;
            }
            return null;
        }

        private static Material ToonMat(string name, Texture2D tex)
        {
            string path = MatFolder + "/" + name + ".mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null && tex == null) return m;
            Shader sh = Shader.Find("CatCooks/City/Toon");
            if (sh == null) { Debug.LogError("[Дом-модули] шейдер CatCooks/City/Toon не найден"); return m; }
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            if (tex != null && m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>Стёкла окон: прозрачные (дом котов) или городские окна с фейковой комнатой.</summary>
        private static void Paint(CityModuleHouse h, GameObject mod, Material frame, System.Random rnd)
        {
            bool clear = h.Windows == CityModuleHouse.GlassMode.Clear;
            Paint(mod, frame, clear ? h.ClearGlassMaterial : h.WindowMaterial, rnd, !clear);
        }

        private static void Paint(GameObject mod, Material frame, Material window, System.Random rnd, bool cityWindow)
        {
            List<Renderer> wins = new List<Renderer>();
            foreach (Renderer r in mod.GetComponentsInChildren<Renderer>(true))
            {
                if (IsPane(r.gameObject.name)) { wins.Add(r); continue; }
                if (frame == null) continue;
                Material[] ms = new Material[Mathf.Max(1, r.sharedMaterials.Length)];
                for (int i = 0; i < ms.Length; i++) ms[i] = frame;
                r.sharedMaterials = ms;
            }
            if (window == null) return;
            foreach (Renderer r in wins)
            {
                Material[] ms = new Material[Mathf.Max(1, r.sharedMaterials.Length)];
                for (int i = 0; i < ms.Length; i++) ms[i] = window;
                r.sharedMaterials = ms;
                if (cityWindow) MarkPane(r.GetComponent<MeshFilter>(), rnd);
                else { r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; }
            }
        }

        private static void MarkPane(MeshFilter mf, System.Random rnd)
        {
            if (mf == null || mf.sharedMesh == null) return;
            Mesh src = mf.sharedMesh;
            Vector3[] v = src.vertices;
            if (v == null || v.Length == 0) return;
            Mesh m = Object.Instantiate(src);
            m.name = src.name + "_CCWindow";
            Bounds b = src.bounds;
            bool thinX = b.size.x <= b.size.z && b.size.x <= b.size.y;
            bool thinZ = !thinX && b.size.z <= b.size.y;
            float w = thinX ? b.size.z : b.size.x;
            float hh = thinX || thinZ ? b.size.y : b.size.z;
            Vector2[] u3 = new Vector2[v.Length];
            List<Vector4> u4 = new List<Vector4>(v.Length);
            float rr = (float)rnd.NextDouble();
            for (int i = 0; i < v.Length; i++)
            {
                float a = thinX ? (v[i].z - b.min.z) / Mathf.Max(w, 1e-5f) : (v[i].x - b.min.x) / Mathf.Max(w, 1e-5f);
                float c = (thinX || thinZ) ? (v[i].y - b.min.y) / Mathf.Max(hh, 1e-5f) : (v[i].z - b.min.z) / Mathf.Max(hh, 1e-5f);
                u3[i] = new Vector2(Mathf.Lerp(0.1f, 0.9f, a), c * 0.97f);
                u4.Add(new Vector4(rr, w, 3f, hh));
            }
            m.uv3 = u3;
            m.SetUVs(3, u4);
            mf.sharedMesh = m;
        }

        private static bool IsPane(string name)
        {
            string n = name.ToLowerInvariant();
            return n.Contains("window") && !n.Contains("wall");
        }

        private static void MakeFolder(string folder)
        {
            string[] parts = folder.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        // ══════════════ ФЕЙК-ЭТАЖИ ══════════════
        private static Vector3 SideN(int s) { return new Vector3(DX[s], 0f, DZ[s]); }

        private static int SideOf(Vector3 d)
        {
            for (int s = 0; s < 4; s++) if (Vector3.Dot(SideN(s), d) > 0.9f) return s;
            return 0;
        }

        /// <summary>Снять 4 фасада нижнего этажа дома и построить под ним стопку фейк-этажей (CityFakeFloors).</summary>
        public static void MakeFakes(CityModuleHouse h)
        {
            h.Reindex();
            int lo, hi; h.FloorRange(out lo, out hi);
            Transform root = Root(h, false);
            if (root == null || h.Cells.Count == 0) { Debug.LogWarning("[Дом-модули] сначала нарисуй и собери дом.", h); return; }
            List<Renderer> rs = new List<Renderer>();
            List<GameObject> objs = new List<GameObject>();
            foreach (Transform ch in root)
            {
                int x, y, z;
                if (!ParseName(ch.name, out x, out y, out z) || y != lo) continue;
                objs.Add(ch.gameObject);
                rs.AddRange(ch.GetComponentsInChildren<Renderer>());
            }
            if (rs.Count == 0) { Debug.LogWarning("[Дом-модули] на нижнем этаже " + lo + " нет собранных клеток — «Пересобрать всё».", h); return; }
            Transform ht = h.transform;
            Bounds bb = LocalBounds(ht, rs[0]);
            foreach (Renderer r in rs) bb.Encapsulate(LocalBounds(ht, r));
            float H = h.Height, P = h.Pitch, baseY = lo * H;
            int ppu = Mathf.Max(4, h.FakePixelsPerUnit);

            const int layer = 31;
            Dictionary<GameObject, int> old = new Dictionary<GameObject, int>();
            foreach (GameObject o in objs) foreach (Transform t in o.GetComponentsInChildren<Transform>(true)) { old[t.gameObject] = t.gameObject.layer; t.gameObject.layer = layer; }
            Texture2D[] sides = new Texture2D[4];
            float[] along = new float[4];
            try
            {
                for (int s = 0; s < 4; s++)
                {
                    along[s] = s < 2 ? bb.size.z : bb.size.x;
                    float depth = s < 2 ? bb.extents.x : bb.extents.z;
                    Vector3 cw = ht.TransformPoint(new Vector3(bb.center.x, baseY + H * 0.5f, bb.center.z));
                    sides[s] = Capture(h, cw, ht.TransformDirection(SideN(s)), ht.up, depth, along[s], H, ppu, layer);
                }
            }
            finally
            {
                foreach (KeyValuePair<GameObject, int> kv in old) if (kv.Key != null) kv.Key.layer = kv.Value;
            }

            int W = 1, rowH = sides[0].height + 4;
            int[] sw = new int[4];
            for (int s = 0; s < 4; s++) { sw[s] = sides[s].width; W = Mathf.Max(W, sw[s]); }
            int AH = rowH * 4;
            Texture2D atlas = new Texture2D(W, AH, TextureFormat.RGBA32, false);
            Color32[] fill = new Color32[W * AH];
            Color32 bg = h.FakeBackground;
            for (int i = 0; i < fill.Length; i++) fill[i] = bg;
            atlas.SetPixels32(fill);
            for (int s = 0; s < 4; s++)
            {
                atlas.SetPixels(0, s * rowH + 2, sides[s].width, sides[s].height, sides[s].GetPixels());
                Object.DestroyImmediate(sides[s]);
            }
            CityFakeTone.Apply(atlas, bg);
            atlas.Apply();
            MakeFolder(MatFolder);
            string tag = "House_" + System.Text.RegularExpressions.Regex.Replace(h.gameObject.name, "[^A-Za-z0-9_]", "") + "_" + CityFakeTone.UniqueId(h);
            string texPath = MatFolder + "/CC_FakeFacade_" + tag + ".png";
            System.IO.File.WriteAllBytes(texPath, atlas.EncodeToPNG());
            Object.DestroyImmediate(atlas);
            AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);
            TextureImporter ti = AssetImporter.GetAtPath(texPath) as TextureImporter;
            if (ti != null) { ti.wrapMode = TextureWrapMode.Clamp; ti.maxTextureSize = 4096; ti.sRGBTexture = true; ti.alphaSource = TextureImporterAlphaSource.None; ti.SaveAndReimport(); }
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            Material mat = ToonMat("CC_FakeFloors_" + tag, tex);
            if (mat != null && mat.HasProperty("_Unlit")) { mat.SetFloat("_Unlit", h.FakeUnlit); EditorUtility.SetDirty(mat); }

            Transform ft = h.transform.Find(CityModuleHouse.FakeName);
            if (ft == null)
            {
                GameObject go = new GameObject(CityModuleHouse.FakeName);
                Undo.RegisterCreatedObjectUndo(go, "Фейк-этажи");
                go.transform.SetParent(h.transform, false);
                ft = go.transform;
            }
            ft.localPosition = Vector3.zero; ft.localRotation = Quaternion.identity; ft.localScale = Vector3.one;
            CityFakeFloors ff = ft.GetComponent<CityFakeFloors>();
            if (ff == null) ff = Undo.AddComponent<CityFakeFloors>(ft.gameObject);
            Undo.RecordObject(ff, "Фейк-этажи");

            // кольцо стен по контуру нижнего этажа
            float[] gridFace = { -1e9f, -1e9f, -1e9f, -1e9f };
            foreach (CityModuleHouse.Cell c in h.Cells)
            {
                if (c == null || c.Y != lo) continue;
                for (int s = 0; s < 4; s++) gridFace[s] = Mathf.Max(gridFace[s], Vector3.Dot(h.LocalPos(c.X, 0, c.Z) + SideN(s) * P * 0.5f, SideN(s)));
            }
            float[] bbFace = { bb.max.x, -bb.min.x, bb.max.z, -bb.min.z };
            float[] wallOut = new float[4];
            for (int s = 0; s < 4; s++) wallOut[s] = Mathf.Max(0f, bbFace[s] - gridFace[s]);
            ff.Edges.Clear(); ff.EdgeUV.Clear(); ff.EdgeN.Clear();
            foreach (CityModuleHouse.Cell c in h.Cells)
            {
                if (c == null || c.Y != lo) continue;
                for (int s = 0; s < 4; s++)
                {
                    if (h.Find(c.X + DX[s], lo, c.Z + DZ[s]) != null) continue;
                    Vector3 n = SideN(s);
                    Vector3 r = Vector3.Cross(Vector3.up, -n).normalized;
                    Vector3 cc = h.LocalPos(c.X, 0, c.Z);
                    Vector3 ec = cc + n * (P * 0.5f + wallOut[s]);
                    Vector3 a = ec - r * P * 0.5f, b = ec + r * P * 0.5f;
                    int sl = SideOf(-r), sr = SideOf(r);
                    if (h.Find(c.X + DX[sl], lo, c.Z + DZ[sl]) == null) a -= r * wallOut[sl];
                    if (h.Find(c.X + DX[sr], lo, c.Z + DZ[sr]) == null) b += r * wallOut[sr];
                    float L = Mathf.Max(along[s], 1e-3f);
                    Vector3 bc = new Vector3(bb.center.x, 0f, bb.center.z);
                    float ua = Vector3.Dot(a - bc, r) / L + 0.5f, ub = Vector3.Dot(b - bc, r) / L + 0.5f;
                    float k = (float)sw[s] / W;
                    float v0 = (s * rowH + 2f + 0.5f) / AH, v1 = (s * rowH + 2f + (rowH - 4) - 0.5f) / AH;
                    ff.Edges.Add(new Vector4(a.x, a.z, b.x, b.z));
                    ff.EdgeUV.Add(new Vector4(Mathf.Clamp01(ua) * k, Mathf.Clamp01(ub) * k, v0, v1));
                    ff.EdgeN.Add(n);
                }
            }
            if (h.FakeFloors <= 0) { Undo.RecordObject(h, "Фейк-этажи"); h.FakeFloors = 6; }
            ff.TopY = baseY;
            ff.FloorH = H;
            ff.Floors = h.FakeFloors;
            ff.Material = mat;
            EditorUtility.SetDirty(ff);
            ff.Rebuild();
            Debug.Log("[Дом-модули] фейк-этажи: " + ff.Floors + " под этажом " + lo + ", стен в кольце " + ff.Edges.Count + " (" + texPath + "). Сколько этажей — поле Floors у объекта FakeFloors.", ff);
        }

        private static Texture2D Capture(CityModuleHouse h, Vector3 center, Vector3 n, Vector3 up, float depth, float along, float H, int ppu, int layer)
        {
            int w = Mathf.Clamp(Mathf.RoundToInt(along * ppu), 16, 4096), hh = Mathf.Clamp(Mathf.RoundToInt(H * ppu), 16, 2048);
            GameObject cg = new GameObject("CC_FacadeCam");
            cg.hideFlags = HideFlags.HideAndDontSave;
            Camera cam = cg.AddComponent<Camera>();
            cam.enabled = false;
            cam.orthographic = true;
            cam.orthographicSize = H * 0.5f;
            cam.aspect = along / H;
            cg.transform.position = center + n * (depth + 2f);
            cg.transform.rotation = Quaternion.LookRotation(-n, up);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = depth * 2f + 4f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = h.FakeBackground;
            cam.cullingMask = 1 << layer;
            UniversalAdditionalCameraData ad = cam.GetUniversalAdditionalCameraData();
            if (ad != null) ad.renderPostProcessing = false;
            RenderTexture rt = new RenderTexture(w, hh, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            Texture2D tex = new Texture2D(w, hh, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, hh), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(cg);
            return tex;
        }

        // ══════════════ МЕНЮ ══════════════
        [MenuItem("CatCooks/Мир/Застройка/Дом из модулей (кубиками): поставить", priority = 961)]
        public static void Place()
        {
            GameObject go = new GameObject("Cat House (Modules)");
            Undo.RegisterCreatedObjectUndo(go, "Дом из модулей");
            SceneView sv = SceneView.lastActiveSceneView;
            if (sv != null) go.transform.position = sv.pivot;
            CityModuleHouse h = go.AddComponent<CityModuleHouse>();
            AutoAssign(h);
            h.Measure();
            h.Painting = true;
            Selection.activeObject = go;
            Debug.Log("[Дом-модули] дом поставлен. В инспекторе «Залить» 10×10 или рисуй мышкой в сцене.", h);
        }
    }
}
