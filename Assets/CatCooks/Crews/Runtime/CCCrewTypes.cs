using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>Чем строят: груз, который коты носят со склада к детали.</summary>
    public enum CCCargo : byte { None = 0, Steel = 1, Slab = 2, Brick = 3, Glass = 4, Pipes = 5 }

    /// <summary>Стадия детали внутри клетки дома — порядок стройки.</summary>
    public enum CCPieceStage : byte { Columns = 0, Beams = 1, Floor = 2, Slab = 3, Walls = 4, Services = 5 }

    /// <summary>Чем бригада занята.</summary>
    public enum CCCrewRole : byte { Builders = 0, Haulers = 1 }

    /// <summary>
    /// Что кот делает прямо сейчас — по этому играет анимация (пока «формально»: ходьба + процедурные покачивания).
    /// Список нужных анимаций — в шапке CCCrewCat.
    /// </summary>
    public enum CCCrewActivity : byte
    {
        Idle = 0, Walk = 1, Carry = 2, CarryPair = 3, PickUp = 4, PutDown = 5,
        Hammer = 6, Climb = 7, ClimbDown = 8, WaitPartner = 9, Cheer = 10, Rest = 11, Lost = 12,
        // v98: работа по-разному для разных деталей (CCBuildStyle)
        Weld = 13, Bolt = 14, HoldUp = 15, Kneel = 16, Glaze = 17, Mortar = 18, Wrench = 19, Measure = 20,
        // v106: рефлексы (техника, препятствия) и работа с краном
        Flee = 21, Jump = 22, Knocked = 23, GetUp = 24, CraneHook = 25, CraneUnhook = 26, Signal = 27
    }

    /// <summary>Вид детали для настроек стройки (CCBuildStyle): у колонн, балок, плит, стен — свои правила.</summary>
    public enum CCPartKind : byte { Columns = 0, Beams = 1, Floor = 2, Slab = 3, WallBrick = 4, WallGlass = 5, Services = 6 }

    /// <summary>Чем кот работает над деталью (одна «поза» работы, их можно чередовать).</summary>
    public enum CCWorkMove : byte { None = 0, Hammer = 1, Weld = 2, Bolt = 3, HoldUp = 4, Kneel = 5, Glaze = 6, Mortar = 7, Wrench = 8, Measure = 9 }

    /// <summary>Где кот стоит, пока работает.</summary>
    public enum CCWorkSpot : byte
    {
        [InspectorName("Внутри клетки")] Inside = 0,
        [InspectorName("У самой детали")] AtPart = 1,
        [InspectorName("Снаружи (люлька/леса)")] Outside = 2,
        [InspectorName("Сверху (по балкам)")] OnTop = 3
    }

    /// <summary>Сколько котов на детали.</summary>
    public enum CCCrewSize : byte
    {
        [InspectorName("Один")] Solo = 0,
        [InspectorName("Вдвоём")] Pair = 1,
        [InspectorName("Как выпадет на уровне")] Random = 2
    }

    public static class CCCrew
    {
        /// <summary>Тяжёлое носят вдвоём.</summary>
        public static bool Heavy(CCCargo c) => c == CCCargo.Steel || c == CCCargo.Slab || c == CCCargo.Glass || (c == CCCargo.Brick && CCPartProps.Has(c));

        /// <summary>Расстояние между котами, несущими вдвоём: длинную деталь держат за концы.</summary>
        public static float PairGap(CCCargo c) => Mathf.Clamp(PropSize(c).z * 0.7f, 1.5f, 4.5f);

        public static string Name(CCCargo c)
        {
            switch (c)
            {
                case CCCargo.Steel: return "металл (балки, колонны)";
                case CCCargo.Slab: return "плиты";
                case CCCargo.Brick: return "кирпич";
                case CCCargo.Glass: return "стекло";
                case CCCargo.Pipes: return "трубы";
                default: return "—";
            }
        }

        public static Color Tint(CCCargo c)
        {
            switch (c)
            {
                case CCCargo.Steel: return new Color(0.92f, 0.36f, 0.16f);
                case CCCargo.Slab: return new Color(0.62f, 0.62f, 0.60f);
                case CCCargo.Brick: return new Color(0.72f, 0.28f, 0.20f);
                case CCCargo.Glass: return new Color(0.55f, 0.82f, 0.95f);
                case CCCargo.Pipes: return new Color(0.30f, 0.65f, 0.40f);
                default: return Color.white;
            }
        }

        /// <summary>Размер муляжа груза (в руках / на складе), м.</summary>
        public static Vector3 PropSize(CCCargo c)
        {
            if (CCPartProps.TrySize(c, out Vector3 full)) return full;              // v108: деталь в натуральную величину
            switch (c)
            {
                case CCCargo.Steel: return new Vector3(0.18f, 0.18f, 2.2f);
                case CCCargo.Slab: return new Vector3(1.2f, 0.12f, 1.6f);
                case CCCargo.Brick: return new Vector3(0.5f, 0.3f, 0.35f);
                case CCCargo.Glass: return new Vector3(1.1f, 0.9f, 0.05f);
                case CCCargo.Pipes: return new Vector3(0.25f, 0.25f, 1.4f);
                default: return Vector3.one * 0.3f;
            }
        }

        public static string StageName(CCPieceStage s)
        {
            switch (s)
            {
                case CCPieceStage.Columns: return "колонны";
                case CCPieceStage.Beams: return "балки";
                case CCPieceStage.Floor: return "пол";
                case CCPieceStage.Slab: return "плита";
                case CCPieceStage.Walls: return "стена";
                default: return "трубы";
            }
        }

        public static string ActivityName(CCCrewActivity a)
        {
            switch (a)
            {
                case CCCrewActivity.Walk: return "идёт";
                case CCCrewActivity.Carry: return "несёт";
                case CCCrewActivity.CarryPair: return "несут вдвоём";
                case CCCrewActivity.PickUp: return "берёт груз";
                case CCCrewActivity.PutDown: return "кладёт груз";
                case CCCrewActivity.Hammer: return "строит";
                case CCCrewActivity.Climb: return "лезет наверх";
                case CCCrewActivity.ClimbDown: return "слезает";
                case CCCrewActivity.WaitPartner: return "ждёт напарника";
                case CCCrewActivity.Cheer: return "радуется";
                case CCCrewActivity.Rest: return "отдыхает";
                case CCCrewActivity.Lost: return "не может пройти";
                case CCCrewActivity.Weld: return "варит";
                case CCCrewActivity.Bolt: return "крутит болты";
                case CCCrewActivity.HoldUp: return "держит";
                case CCCrewActivity.Kneel: return "укладывает";
                case CCCrewActivity.Glaze: return "вставляет стекло";
                case CCCrewActivity.Mortar: return "мажет раствор";
                case CCCrewActivity.Wrench: return "крутит ключом";
                case CCCrewActivity.Measure: return "меряет";
                case CCCrewActivity.Flee: return "убегает от техники";
                case CCCrewActivity.Jump: return "перепрыгивает";
                case CCCrewActivity.Knocked: return "летит!";
                case CCCrewActivity.GetUp: return "встаёт";
                case CCCrewActivity.CraneHook: return "цепляет груз на крюк";
                case CCCrewActivity.CraneUnhook: return "снимает груз с крюка";
                case CCCrewActivity.Signal: return "машет крановщику";
                default: return "стоит";
            }
        }

        public static CCCrewActivity Activity(CCWorkMove m)
        {
            switch (m)
            {
                case CCWorkMove.Weld: return CCCrewActivity.Weld;
                case CCWorkMove.Bolt: return CCCrewActivity.Bolt;
                case CCWorkMove.HoldUp: return CCCrewActivity.HoldUp;
                case CCWorkMove.Kneel: return CCCrewActivity.Kneel;
                case CCWorkMove.Glaze: return CCCrewActivity.Glaze;
                case CCWorkMove.Mortar: return CCCrewActivity.Mortar;
                case CCWorkMove.Wrench: return CCCrewActivity.Wrench;
                case CCWorkMove.Measure: return CCCrewActivity.Measure;
                default: return CCCrewActivity.Hammer;
            }
        }

        public static string PartName(CCPartKind k)
        {
            switch (k)
            {
                case CCPartKind.Columns: return "колонны";
                case CCPartKind.Beams: return "балки";
                case CCPartKind.Floor: return "пол";
                case CCPartKind.Slab: return "плита";
                case CCPartKind.WallBrick: return "стена (кирпич)";
                case CCPartKind.WallGlass: return "стена (стекло)";
                default: return "трубы";
            }
        }

        public static string SpotName(CCWorkSpot s)
        {
            switch (s)
            {
                case CCWorkSpot.Inside: return "изнутри";
                case CCWorkSpot.AtPart: return "у детали";
                case CCWorkSpot.Outside: return "снаружи";
                default: return "сверху по балкам";
            }
        }

        /// <summary>Простой «муляж» вместо модели: ящик нужного цвета (пока художник не нарисовал).</summary>
        public static GameObject MakeProp(CCCargo c, Transform parent, string name)
        {
            if (CCPartProps.TryMake(c, parent, name, out GameObject full)) return full;

            var go = GameObject.CreatePrimitive(c == CCCargo.Pipes ? PrimitiveType.Cylinder : PrimitiveType.Cube);
            go.name = name;
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            Vector3 s = PropSize(c);
            if (c == CCCargo.Pipes) { go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); s = new Vector3(s.x, s.z * 0.5f, s.y); }
            go.transform.localScale = s;
            var r = go.GetComponent<Renderer>();
            var m = new Material(r.sharedMaterial) { color = Tint(c) };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Tint(c));
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }
    }
}
