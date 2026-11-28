using System;
using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>Правило для одного вида детали: чем её строят, сколько котов, как и откуда работают.</summary>
    [Serializable]
    public sealed class CCPartRule
    {
        public CCPartKind Part;
        [Tooltip("Груз со склада. None — как обычно (металл / плиты / кирпич / стекло / трубы)")]
        public CCCargo Cargo = CCCargo.None;
        [Tooltip("Сколько ходок за грузом на одну деталь")]
        [Min(1)] public int Trips = 1;
        [Tooltip("Секунд работы: x — от, y — до (на уровне выпадает число в этом промежутке)")]
        public Vector2 Seconds = new Vector2(5f, 7f);
        [Tooltip("Один кот или вдвоём (вдвоём и несут, и работают)")]
        public CCCrewSize Crew = CCCrewSize.Pair;
        [Tooltip("Чем работает главный кот — по очереди, время делится поровну")]
        public CCWorkMove[] Moves = { CCWorkMove.Hammer };
        [Tooltip("Чем занят напарник. None — то же, что главный")]
        public CCWorkMove HelperMove = CCWorkMove.HoldUp;
        [Tooltip("Где стоят, пока работают")]
        public CCWorkSpot Spot = CCWorkSpot.AtPart;
        [Tooltip("Иногда (на некоторых уровнях) — другое место")]
        public CCWorkSpot AltSpot = CCWorkSpot.AtPart;
        [Range(0f, 1f)] public float AltChance = 0f;
        [Tooltip("На какой высоте работают, м над полом клетки (леса, стремянка): x — от, y — до. Выпадает на уровень")]
        public Vector2 Lift = Vector2.zero;

        public CCPartRule Copy()
        {
            var r = (CCPartRule)MemberwiseClone();
            r.Moves = Moves != null ? (CCWorkMove[])Moves.Clone() : new[] { CCWorkMove.Hammer };
            return r;
        }
    }

    /// <summary>
    /// ХАРАКТЕР СТРОЙКИ (v98): настройки по видам деталей — колонны, балки, пол, плита, стены кирпич/стекло, трубы.
    /// Создать: Project → ПКМ → Create → CatCooks → Бригады → Характер стройки, и перетащить в CCHouseBuild.Style.
    /// Пусто — встроенные правила (те же, что в новом ассете).
    ///
    /// Чтобы уровни отличались: стройка на старте бросает кубик (Seed) — выпадают темп, порядок,
    /// вдвоём/в одиночку (где «как выпадет»), место работы (основное/другое), высота лесов. Итог пишется в консоль.
    /// </summary>
    [CreateAssetMenu(menuName = "CatCooks/Бригады/Характер стройки", fileName = "Характер стройки")]
    public sealed class CCBuildStyle : ScriptableObject
    {
        public enum Order
        {
            [InspectorName("Как выпадет")] Auto = 0,
            [InspectorName("Клетка за клеткой")] ByCell = 1,
            [InspectorName("Волной по этажу (все колонны, потом все балки…)")] FloorWave = 2,
            [InspectorName("Вразнобой")] Scatter = 3
        }

        [Tooltip("Порядок деталей на этаже")]
        public Order BuildOrder = Order.Auto;
        [Tooltip("Множитель времени работы на уровне: x — от, y — до")]
        public Vector2 Tempo = new Vector2(0.85f, 1.2f);
        public List<CCPartRule> Rules = Defaults();

        public CCPartRule Rule(CCPartKind k)
        {
            if (Rules != null) foreach (CCPartRule r in Rules) if (r != null && r.Part == k) return r;
            return Default(k);
        }

        private void Reset() { Rules = Defaults(); }

        /// <summary>v110: правила по умолчанию с новыми инструментами (кувалда, дрель, гвоздепистолет). ⋮ у ассета → «Сбросить правила (v112)».</summary>
        [ContextMenu("Сбросить правила (v112)")]
        public void ResetRules()
        {
#if UNITY_EDITOR
            UnityEditor.Undo.RecordObject(this, "Сбросить правила");
#endif
            Rules = Defaults();
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        public static List<CCPartRule> Defaults()
        {
            var l = new List<CCPartRule>();
            foreach (CCPartKind k in Enum.GetValues(typeof(CCPartKind))) l.Add(Default(k));
            return l;
        }

        public static CCPartRule Default(CCPartKind k)
        {
            switch (k)
            {
                case CCPartKind.Columns:
                    return new CCPartRule { Part = k, Cargo = CCCargo.Steel, Seconds = new Vector2(6f, 8f), Crew = CCCrewSize.Pair,
                        Moves = new[] { CCWorkMove.Sledge, CCWorkMove.Weld, CCWorkMove.Grind }, HelperMove = CCWorkMove.HoldUp, Spot = CCWorkSpot.AtPart };
                case CCPartKind.Beams:
                    return new CCPartRule { Part = k, Cargo = CCCargo.Steel, Seconds = new Vector2(6f, 8f), Crew = CCCrewSize.Pair,
                        Moves = new[] { CCWorkMove.Drill, CCWorkMove.Bolt, CCWorkMove.Weld }, HelperMove = CCWorkMove.Bolt, Spot = CCWorkSpot.Inside,
                        Lift = new Vector2(0f, 1.6f) };
                case CCPartKind.Floor:
                    return new CCPartRule { Part = k, Cargo = CCCargo.Slab, Seconds = new Vector2(5f, 7f), Crew = CCCrewSize.Pair,
                        Moves = new[] { CCWorkMove.Kneel, CCWorkMove.NailGun }, HelperMove = CCWorkMove.Kneel, Spot = CCWorkSpot.Inside };
                case CCPartKind.Slab:
                    return new CCPartRule { Part = k, Cargo = CCCargo.Slab, Seconds = new Vector2(7f, 9f), Crew = CCCrewSize.Pair,
                        Moves = new[] { CCWorkMove.Weld, CCWorkMove.Mortar }, HelperMove = CCWorkMove.Mortar, Spot = CCWorkSpot.Inside,
                        AltSpot = CCWorkSpot.OnTop, AltChance = 0.4f };
                case CCPartKind.WallBrick:
                    return new CCPartRule { Part = k, Cargo = CCCargo.Brick, Trips = 2, Seconds = new Vector2(6f, 8f), Crew = CCCrewSize.Solo,
                        Moves = new[] { CCWorkMove.Mortar, CCWorkMove.Hammer, CCWorkMove.Measure }, HelperMove = CCWorkMove.None, Spot = CCWorkSpot.AtPart,
                        AltSpot = CCWorkSpot.Outside, AltChance = 0.3f };
                case CCPartKind.WallGlass:
                    return new CCPartRule { Part = k, Cargo = CCCargo.Glass, Seconds = new Vector2(5f, 7f), Crew = CCCrewSize.Pair,
                        Moves = new[] { CCWorkMove.Glaze, CCWorkMove.Drill, CCWorkMove.Measure }, HelperMove = CCWorkMove.HoldUp, Spot = CCWorkSpot.AtPart };
                default:
                    return new CCPartRule { Part = CCPartKind.Services, Cargo = CCCargo.Pipes, Seconds = new Vector2(4f, 6f), Crew = CCCrewSize.Random,
                        Moves = new[] { CCWorkMove.Wrench, CCWorkMove.Weld }, HelperMove = CCWorkMove.HoldUp, Spot = CCWorkSpot.Inside,
                        Lift = new Vector2(0f, 1.2f) };
            }
        }
    }
}
