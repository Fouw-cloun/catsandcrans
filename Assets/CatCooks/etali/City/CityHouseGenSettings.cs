using System;
using UnityEngine;

namespace CatCooks.Level
{
    /// <summary>
    /// Режим стройки и настройки рандома (v99). Хранятся в самом доме (CityModuleHouse.Gen), генерация — в редакторе
    /// (инспектор дома → «Режим стройки»). Один и тот же Seed — один и тот же результат.
    ///   Ручной — дом как расставлен, призраки ставишь сам (тест).
    ///   Рандом — над основой (полностью готовый этаж) — «арена»: массив надстройки по краям (~70 % целых модулей,
    ///            остальное — каркасы, торчащие колонны), центр свободный и удобный для стройки; трубы (1–2 узла: выход
    ///            вверх + разводка 2–3 клетки), одна шахта лифта; призраки — что достроят коты.
    /// </summary>
    [Serializable]
    public class CityHouseGenSettings
    {
        public enum GenMode
        {
            [InspectorName("Ручной — как расставлено, строю сам")] Manual = 0,
            [InspectorName("Рандом — надстройка и стройка случайно")] Random = 1
        }

        public GenMode Mode = GenMode.Manual;
        [Tooltip("Номер варианта: тот же номер — тот же результат")]
        public int Seed = 1;

        [Header("Основа (всегда полностью готовый этаж)")]
        [Tooltip("Этаж-основа. Он и всё ниже не меняются (если этаж пустой — создаётся прямоугольник SizeX×SizeZ комнат)")]
        public int BaseFloor = 0;
        [Range(2, 30)] public int SizeX = 10;
        [Range(2, 30)] public int SizeZ = 10;

        [Header("Надстройка по краям")]
        [Tooltip("Сколько этажей над основой может быть")]
        [Range(1, 8)] public int Floors = 4;
        [Tooltip("Глубина полосы у края, где растёт надстройка (клеток). Глубже — центр, он остаётся свободным")]
        [Range(1, 4)] public int Ring = 2;
        [Tooltip("Какая доля края занята надстройкой")]
        [Range(0.1f, 1f)] public float EdgeFill = 0.55f;
        [Tooltip("Доля целых модулей (комнаты, каркас+плита). Остальное — каркасы, торчащие колонны")]
        [Range(0f, 1f)] public float Whole = 0.7f;
        [Tooltip("Насколько надстройка ниже к концам кусков (0 — ровные блоки)")]
        [Range(0f, 1f)] public float Taper = 0.5f;
        [Tooltip("Отдельно торчащие колонны у краёв")]
        [Range(0f, 0.5f)] public float LoneColumns = 0.12f;

        [Header("Фасад комнат")]
        [Range(0f, 1f)] public float Glass = 0.55f;
        [Range(0f, 1f)] public float Blank = 0.25f;

        [Header("Инженерия")]
        [Tooltip("Узлы труб (выход вверх + разводка по этажу), по разным краям")]
        [Range(1, 2)] public int PipeNodes = 2;
        [Tooltip("Разводка от узла по этажу, клеток")]
        public Vector2Int BranchLength = new Vector2Int(2, 3);
        [Tooltip("Одна шахта лифта у края")]
        public bool Lift = true;

        [Header("Стройка (призраки — что достроят коты)")]
        [Tooltip("Доля недостроенных модулей (каркасы, колонны), которые коты достраивают до целых")]
        [Range(0f, 1f)] public float Complete = 0.6f;
        [Tooltip("Новые модули-призраки на верхушках надстройки")]
        [Range(0f, 1f)] public float GrowUp = 0.25f;
        [Tooltip("Площадка в центре: модули-призраки (x — ширина, y — глубина; 0 — без площадки)")]
        public Vector2Int CenterPlot = new Vector2Int(2, 2);
        [Range(1, 3)] public int CenterPlotFloors = 1;
        [Tooltip("Часть труб — призраком (коты прокладывают)")]
        [Range(0f, 1f)] public float GhostPipes = 0.4f;

        [Header("«Стройка на этом доме» (ручной режим)")]
        [Tooltip("Какая доля верхних клеток уходит в чертёж")]
        [Range(0f, 1f)] public float GhostShare = 0.3f;
        [Tooltip("Рваный край чертежа")]
        [Range(0f, 1f)] public float Ragged = 0.45f;

        [Tooltip("Замороженные клетки (Ctrl+ЛКМ) генератор не трогает")]
        public bool KeepLocked = true;
    }
}
