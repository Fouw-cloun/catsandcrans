using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>Чем строят: груз, который коты носят со склада к детали.</summary>
    public enum CCCargo : byte
    {
        None = 0, Steel = 1, Slab = 2, Brick = 3, Glass = 4, Pipes = 5, Mortar = 6,   // v140: раствор (банка/вёдра)
        // v150: новые бригады (бетонщики, электрики, сантехники, леса, начальство, подсобники, опалубщики)
        Sand = 7, Concrete = 8, Pole = 9, Spool = 10, Blueprint = 11, Bag = 12, Scaffold = 13, Board = 14, Water = 15, Box = 16, FormworkPanel = 17
    }

    /// <summary>Стадия детали внутри клетки дома — порядок стройки.</summary>
    public enum CCPieceStage : byte { Columns = 0, Beams = 1, Floor = 2, Slab = 3, Walls = 4, Services = 5 }

    /// <summary>Чем бригада занята.</summary>
    public enum CCCrewRole : byte { Builders = 0, Haulers = 1, Masons = 2 }   // v140: каменщики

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
        Flee = 21, Jump = 22, Knocked = 23, GetUp = 24, CraneHook = 25, CraneUnhook = 26, Signal = 27,
        // v110: инструменты, монтаж краном, стремянки и подъёмники
        Sledge = 28, NailGun = 29, Drill = 30, Guide = 31, Dock = 32, ToolDown = 33, ToolUp = 34,
        LadderCarry = 35, LiftDrive = 36, Inspect = 37,
        // v112: болгарка, сварочный аппарат (ставит/носит), перекур
        Grind = 38, BoxDown = 39, BoxUp = 40, Smoke = 41,
        // v113: идёт по балке (балансирует)
        BeamWalk = 42,
        // v115: альпинист — спуск и подъём по верёвке вдоль фасада
        Rappel = 43, RopeClimb = 44,
        // v150: новые бригады
        Shovel = 45, Sweep = 46, Point = 47, Pull = 48, Pour = 49, Stir = 50, Plan = 51, Vibrate = 52, Float = 53,
        Jackhammer = 54, Talk = 55, Push = 56
    }

    /// <summary>Инструмент кота (v110). Малые — «на поясе» у каждого, большие — берут в ящике с инструментами.</summary>
    public enum CCTool : byte
    {
        None = 0,
        [InspectorName("Молоток (пояс)")] Hammer = 1,
        [InspectorName("Ключ (пояс)")] Wrench = 2,
        [InspectorName("Рулетка/уровень (пояс)")] Tape = 3,
        [InspectorName("Мастерок (пояс)")] Trowel = 4,
        [InspectorName("Кувалда")] Sledge = 5,
        [InspectorName("Сварочный аппарат")] Welder = 6,
        [InspectorName("Гвоздезабивной пистолет")] NailGun = 7,
        [InspectorName("Дрель/шуруповёрт")] Drill = 8,
        [InspectorName("Лом/монтировка")] Crowbar = 9,
        [InspectorName("Болгарка")] Grinder = 10,
        // v150
        [InspectorName("Лопата")] Shovel = 11,
        [InspectorName("Метла")] Broom = 12,
        [InspectorName("Рукав бетононасоса")] Hose = 13,
        [InspectorName("Вибратор (глубинный)")] Vibrator = 14,
        [InspectorName("Гладилка (кельма)")] Float = 15,
        [InspectorName("Отбойный молоток")] Jackhammer = 16
    }

    /// <summary>Вид детали для настроек стройки (CCBuildStyle): у колонн, балок, плит, стен — свои правила.</summary>
    public enum CCPartKind : byte { Columns = 0, Beams = 1, Floor = 2, Slab = 3, WallBrick = 4, WallGlass = 5, Services = 6 }

    /// <summary>Чем кот работает над деталью (одна «поза» работы, их можно чередовать).</summary>
    public enum CCWorkMove : byte { None = 0, Hammer = 1, Weld = 2, Bolt = 3, HoldUp = 4, Kneel = 5, Glaze = 6, Mortar = 7, Wrench = 8, Measure = 9,
                                    Sledge = 10, NailGun = 11, Drill = 12, Pry = 13, Grind = 14 }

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
        public static bool Heavy(CCCargo c) => c == CCCargo.Steel || c == CCCargo.Slab || c == CCCargo.Glass;

        /// <summary>Лёгкое (v110): кирпич, трубы — носят по одному, лежит небольшими кучами у мест работы.</summary>
        public static bool Light(CCCargo c) => c == CCCargo.Brick || c == CCCargo.Pipes;

        /// <summary>Инструмент для движения работы (None — работают руками, обеими).</summary>
        public static CCTool ToolFor(CCWorkMove m)
        {
            switch (m)
            {
                case CCWorkMove.Hammer: return CCTool.Hammer;
                case CCWorkMove.Weld: return CCTool.Welder;
                case CCWorkMove.Bolt:
                case CCWorkMove.Wrench: return CCTool.Wrench;
                case CCWorkMove.Mortar: return CCTool.Trowel;
                case CCWorkMove.Measure: return CCTool.Tape;
                case CCWorkMove.Sledge: return CCTool.Sledge;
                case CCWorkMove.NailGun: return CCTool.NailGun;
                case CCWorkMove.Drill: return CCTool.Drill;
                case CCWorkMove.Pry: return CCTool.Crowbar;
                case CCWorkMove.Grind: return CCTool.Grinder;
                default: return CCTool.None;
            }
        }

        /// <summary>Малый инструмент — всегда при себе (на поясе), за ним не ходят.</summary>
        public static bool Belt(CCTool t) => t == CCTool.Hammer || t == CCTool.Wrench || t == CCTool.Tape || t == CCTool.Trowel;

        /// <summary>v112/v172: у инструмента есть «коробка/ведро» — сварка (аппарат), пистолет (коробка гвоздей), мастерок (ведро раствора).</summary>
        public static bool HasBox(CCTool t) => t == CCTool.Welder || t == CCTool.NailGun || t == CCTool.Trowel;

        public static string BoxName(CCTool t) => t == CCTool.Welder ? "сварочный аппарат" : t == CCTool.NailGun ? "коробку гвоздей" : t == CCTool.Trowel ? "ведро раствора" : "ящик";

        public static string ToolName(CCTool t)
        {
            switch (t)
            {
                case CCTool.Hammer: return "молоток";
                case CCTool.Wrench: return "ключ";
                case CCTool.Tape: return "рулетка";
                case CCTool.Trowel: return "мастерок";
                case CCTool.Sledge: return "кувалда";
                case CCTool.Welder: return "сварка";
                case CCTool.NailGun: return "гвоздезабивной пистолет";
                case CCTool.Drill: return "дрель";
                case CCTool.Crowbar: return "лом";
                case CCTool.Grinder: return "болгарка";
                case CCTool.Shovel: return "лопата";
                case CCTool.Broom: return "метла";
                case CCTool.Hose: return "рукав насоса";
                case CCTool.Vibrator: return "вибратор";
                case CCTool.Float: return "гладилка";
                case CCTool.Jackhammer: return "отбойник";
                default: return "руки";
            }
        }

        /// <summary>Расстояние между котами, несущими вдвоём: длинную деталь держат за концы.</summary>
        public static float PairGap(CCCargo c) => Mathf.Clamp(PropSize(c).z * 0.7f, 1.5f, 4.5f);

        /// <summary>v150: как кот держит груз один: над головой (поддон, рама), у груди (чертёж, ящик), сбоку в лапе (ведро, мешок).</summary>
        public enum HoldWay : byte { OverHead = 0, Chest = 1, Side = 2 }

        public static HoldWay Hold(CCCargo c)
        {
            switch (c)
            {
                case CCCargo.Sand:
                case CCCargo.Concrete:
                case CCCargo.Water:
                case CCCargo.Bag: return HoldWay.Side;
                case CCCargo.Blueprint:
                case CCCargo.Box:
                case CCCargo.Spool: return HoldWay.Chest;
                default: return HoldWay.OverHead;
            }
        }

        /// <summary>v150: ведро (цилиндр с ручкой).</summary>
        public static bool IsBucket(CCCargo c) => c == CCCargo.Mortar || c == CCCargo.Sand || c == CCCargo.Concrete || c == CCCargo.Water;

        public static string Name(CCCargo c)
        {
            switch (c)
            {
                case CCCargo.Steel: return "металл (балки, колонны)";
                case CCCargo.Slab: return "плиты";
                case CCCargo.Brick: return "кирпич";
                case CCCargo.Glass: return "стекло";
                case CCCargo.Pipes: return "трубы";
                case CCCargo.Mortar: return "раствор";
                case CCCargo.Sand: return "песок";
                case CCCargo.Concrete: return "бетон";
                case CCCargo.Pole: return "столб";
                case CCCargo.Spool: return "катушка провода";
                case CCCargo.Blueprint: return "чертёж";
                case CCCargo.Bag: return "мешок мусора";
                case CCCargo.Scaffold: return "рама лесов";
                case CCCargo.Board: return "доска опалубки";
                case CCCargo.Water: return "вода";
                case CCCargo.Box: return "ящик";
                case CCCargo.FormworkPanel: return "металлический щит опалубки";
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
                case CCCargo.Mortar: return new Color(0.55f, 0.55f, 0.52f);
                case CCCargo.Sand: return new Color(0.86f, 0.74f, 0.48f);
                case CCCargo.Concrete: return new Color(0.48f, 0.48f, 0.47f);
                case CCCargo.Pole: return new Color(0.45f, 0.33f, 0.2f);
                case CCCargo.Spool: return new Color(0.75f, 0.5f, 0.25f);
                case CCCargo.Blueprint: return new Color(0.25f, 0.45f, 0.85f);
                case CCCargo.Bag: return new Color(0.12f, 0.12f, 0.14f);
                case CCCargo.Scaffold: return new Color(0.9f, 0.55f, 0.12f);
                case CCCargo.Board: return new Color(0.78f, 0.6f, 0.36f);
                case CCCargo.Water: return new Color(0.25f, 0.55f, 0.9f);
                case CCCargo.Box: return new Color(0.7f, 0.52f, 0.3f);
                case CCCargo.FormworkPanel: return new Color(0.16f, 0.36f, 0.50f);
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
                case CCCargo.Mortar: return new Vector3(0.5f, 0.45f, 0.5f);                  // ведро/банка раствора
                case CCCargo.Sand:
                case CCCargo.Concrete:
                case CCCargo.Water: return new Vector3(0.32f, 0.34f, 0.32f);                 // v150: ведро
                case CCCargo.Pole: return new Vector3(0.22f, 0.22f, 5.5f);                    // столб: несут вдвоём на плечах
                case CCCargo.Spool: return new Vector3(0.7f, 0.7f, 0.45f);
                case CCCargo.Blueprint: return new Vector3(0.55f, 0.02f, 0.4f);               // развёрнутый лист — у груди
                case CCCargo.Bag: return new Vector3(0.45f, 0.55f, 0.4f);
                case CCCargo.Scaffold: return new Vector3(1.0f, 0.06f, 1.9f);                 // рама лесов — плашмя над головой
                case CCCargo.Board: return new Vector3(0.3f, 0.05f, 3.0f);
                case CCCargo.Box: return new Vector3(0.45f, 0.35f, 0.35f);
                case CCCargo.FormworkPanel: return new Vector3(0.78f, 0.08f, 1.55f);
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
                case CCCrewActivity.Sledge: return "бьёт кувалдой";
                case CCCrewActivity.NailGun: return "забивает гвозди пистолетом";
                case CCCrewActivity.Drill: return "сверлит";
                case CCCrewActivity.Guide: return "показывает крановщику";
                case CCCrewActivity.Dock: return "стыкует деталь";
                case CCCrewActivity.ToolDown: return "кладёт инструмент";
                case CCCrewActivity.ToolUp: return "берёт инструмент";
                case CCCrewActivity.LadderCarry: return "несёт стремянку";
                case CCCrewActivity.LiftDrive: return "ведёт подъёмник";
                case CCCrewActivity.Inspect: return "проверяет";
                case CCCrewActivity.Grind: return "зачищает болгаркой";
                case CCCrewActivity.BoxDown: return "ставит аппарат";
                case CCCrewActivity.BoxUp: return "берёт аппарат";
                case CCCrewActivity.Smoke: return "курит";
                case CCCrewActivity.BeamWalk: return "идёт по балке";
                case CCCrewActivity.Rappel: return "спускается на верёвке";
                case CCCrewActivity.RopeClimb: return "поднимается по верёвке";
                case CCCrewActivity.Shovel: return "работает лопатой";
                case CCCrewActivity.Sweep: return "метёт";
                case CCCrewActivity.Point: return "показывает пальцем";
                case CCCrewActivity.Pull: return "тянет";
                case CCCrewActivity.Pour: return "льёт";
                case CCCrewActivity.Stir: return "мешает";
                case CCCrewActivity.Plan: return "смотрит в чертёж";
                case CCCrewActivity.Vibrate: return "вибрирует бетон";
                case CCCrewActivity.Float: return "затирает бетон";
                case CCCrewActivity.Jackhammer: return "долбит отбойником";
                case CCCrewActivity.Talk: return "обсуждает";
                case CCCrewActivity.Push: return "толкает";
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
                case CCWorkMove.Sledge: return CCCrewActivity.Sledge;
                case CCWorkMove.NailGun: return CCCrewActivity.NailGun;
                case CCWorkMove.Drill: return CCCrewActivity.Drill;
                case CCWorkMove.Pry: return CCCrewActivity.Dock;
                case CCWorkMove.Grind: return CCCrewActivity.Grind;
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
            if (c >= CCCargo.Sand) return MakeProp150(c, parent, name);

            var go = GameObject.CreatePrimitive(c == CCCargo.Pipes || c == CCCargo.Mortar ? PrimitiveType.Cylinder : PrimitiveType.Cube);
            go.name = name;
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            Vector3 s = PropSize(c);
            if (c == CCCargo.Pipes) { go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); s = new Vector3(s.x, s.z * 0.5f, s.y); }
            else if (c == CCCargo.Mortar) s = new Vector3(s.x, s.y * 0.5f, s.z);          // цилиндр высотой 2 — половина
            go.transform.localScale = s;
            var r = go.GetComponent<Renderer>();
            var m = new Material(r.sharedMaterial) { color = Tint(c) };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Tint(c));
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        /// <summary>v150: муляжи грузов новых бригад (из блоков, материалы общие).</summary>
        private static GameObject MakeProp150(CCCargo c, Transform parent, string name)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            Color t = Tint(c), dark = new Color(0.15f, 0.15f, 0.17f), steel = new Color(0.6f, 0.62f, 0.65f), white = new Color(0.95f, 0.95f, 0.92f);
            Vector3 s = PropSize(c);
            switch (c)
            {
                case CCCargo.Sand:
                case CCCargo.Concrete:
                case CCCargo.Water:
                    CCToolKit.Block(root, PrimitiveType.Cylinder, Vector3.zero, new Vector3(s.x, s.y * 0.5f, s.z), new Color(0.85f, 0.85f, 0.82f));
                    CCToolKit.Block(root, PrimitiveType.Cylinder, new Vector3(0f, s.y * 0.42f, 0f), new Vector3(s.x * 0.9f, 0.01f, s.z * 0.9f), t);
                    CCToolKit.Block(root, PrimitiveType.Cube, new Vector3(0f, s.y * 0.62f, 0f), new Vector3(s.x * 0.95f, 0.015f, 0.015f), dark);
                    break;
                case CCCargo.Pole:
                    CCToolKit.Block(root, PrimitiveType.Cylinder, Vector3.zero, new Vector3(s.x, s.z * 0.5f, s.y), t, new Vector3(90f, 0f, 0f));
                    CCToolKit.Block(root, PrimitiveType.Cube, new Vector3(0f, 0f, s.z * 0.45f), new Vector3(0.9f, 0.06f, 0.06f), t);
                    break;
                case CCCargo.Spool:
                    CCToolKit.Block(root, PrimitiveType.Cylinder, Vector3.zero, new Vector3(s.x, s.z * 0.06f, s.y), t, new Vector3(0f, 0f, 90f));
                    CCToolKit.Block(root, PrimitiveType.Cylinder, new Vector3(-s.z * 0.45f, 0f, 0f), new Vector3(s.x * 1.1f, 0.02f, s.y * 1.1f), new Color(0.55f, 0.38f, 0.2f), new Vector3(0f, 0f, 90f));
                    CCToolKit.Block(root, PrimitiveType.Cylinder, new Vector3(s.z * 0.45f, 0f, 0f), new Vector3(s.x * 1.1f, 0.02f, s.y * 1.1f), new Color(0.55f, 0.38f, 0.2f), new Vector3(0f, 0f, 90f));
                    CCToolKit.Block(root, PrimitiveType.Cylinder, Vector3.zero, new Vector3(s.x * 0.85f, s.z * 0.42f, s.y * 0.85f), dark, new Vector3(0f, 0f, 90f));
                    break;
                case CCCargo.Blueprint:
                    CCToolKit.Block(root, PrimitiveType.Cube, Vector3.zero, new Vector3(s.x, 0.01f, s.z), t, new Vector3(-55f, 0f, 0f));
                    CCToolKit.Block(root, PrimitiveType.Cube, new Vector3(0f, 0.003f, 0f), new Vector3(s.x * 0.8f, 0.012f, 0.01f), white, new Vector3(-55f, 0f, 0f));
                    CCToolKit.Block(root, PrimitiveType.Cylinder, new Vector3(0f, s.z * 0.41f, s.z * 0.29f), new Vector3(0.04f, s.x * 0.5f, 0.04f), white, new Vector3(0f, 0f, 90f));
                    break;
                case CCCargo.Bag:
                    CCToolKit.Block(root, PrimitiveType.Sphere, Vector3.zero, new Vector3(s.x, s.y, s.z), t);
                    CCToolKit.Block(root, PrimitiveType.Cube, new Vector3(0f, s.y * 0.5f, 0f), new Vector3(0.06f, 0.1f, 0.06f), t);
                    break;
                case CCCargo.Scaffold:
                    for (int k = -1; k <= 1; k += 2)
                        CCToolKit.Block(root, PrimitiveType.Cube, new Vector3(k * s.x * 0.5f, 0f, 0f), new Vector3(0.05f, 0.05f, s.z), t);
                    for (int k = -1; k <= 1; k += 2)
                        CCToolKit.Block(root, PrimitiveType.Cube, new Vector3(0f, 0f, k * s.z * 0.45f), new Vector3(s.x, 0.04f, 0.04f), t);
                    CCToolKit.Block(root, PrimitiveType.Cube, Vector3.zero, new Vector3(0.03f, 0.03f, s.z * 1.02f), steel, new Vector3(0f, 28f, 0f));
                    break;
                case CCCargo.Board:
                    CCToolKit.Block(root, PrimitiveType.Cube, Vector3.zero, s, t);
                    CCToolKit.Block(root, PrimitiveType.Cube, new Vector3(0f, 0f, s.z * 0.3f), new Vector3(s.x * 1.02f, s.y * 1.1f, 0.05f), new Color(0.55f, 0.4f, 0.22f));
                    CCToolKit.Block(root, PrimitiveType.Cube, new Vector3(0f, 0f, -s.z * 0.3f), new Vector3(s.x * 1.02f, s.y * 1.1f, 0.05f), new Color(0.55f, 0.4f, 0.22f));
                    break;
                case CCCargo.FormworkPanel:
                {
                    // v175: наш фирменный металлический щит опалубки (синяя стальная палуба + жёлтая рама и 3 ребра жёсткости)
                    Color yellow = new Color(0.95f, 0.72f, 0.10f);
                    CCToolKit.Block(root, PrimitiveType.Cube, Vector3.zero, s, t);
                    // боковые жёлтые профили
                    CCToolKit.Block(root, PrimitiveType.Cube, new Vector3(-s.x * 0.48f, 0.02f, 0f), new Vector3(0.06f, 0.09f, s.z + 0.02f), yellow);
                    CCToolKit.Block(root, PrimitiveType.Cube, new Vector3(s.x * 0.48f, 0.02f, 0f), new Vector3(0.06f, 0.09f, s.z + 0.02f), yellow);
                    // 3 поперечных жёлтых ребра жёсткости
                    for (int ri = -1; ri <= 1; ri++)
                        CCToolKit.Block(root, PrimitiveType.Cube, new Vector3(0f, 0.03f, ri * s.z * 0.34f), new Vector3(s.x + 0.04f, 0.08f, 0.07f), yellow);
                    break;
                }
                default:                                                                        // ящик
                    CCToolKit.Block(root, PrimitiveType.Cube, Vector3.zero, s, t);
                    CCToolKit.Block(root, PrimitiveType.Cube, new Vector3(0f, s.y * 0.5f, 0f), new Vector3(s.x * 1.01f, 0.01f, 0.06f), new Color(0.85f, 0.2f, 0.15f));
                    break;
            }
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return root.gameObject;
        }
    }
}
