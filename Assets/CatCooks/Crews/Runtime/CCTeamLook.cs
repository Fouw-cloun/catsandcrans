using System;
using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>v150. Реквизит бригад (у всех игроков одинаково): что лежит / стоит на площадке и меняется по ходу работ.
    /// Состояние каждого предмета: P, Q (точки), Yaw, A, B (параметры), Cat (к какому коту бригады привязан конец шланга/провода).</summary>
    public enum CCTeamProp : byte
    {
        None = 0,
        [InspectorName("Куча песка")] SandPile = 1,           // A — сколько осталось 0..1
        [InspectorName("Ведро")] Bucket = 2,                   // B — 0 песок, 1 бетон, 2 вода
        [InspectorName("Бадья / бочка")] Tub = 3,              // A — заполнено 0..1, B — 0 бетон, 1 вода
        [InspectorName("Корыто для замеса")] Mixer = 4,        // A — замес 0..1, B — мешают (1)
        [InspectorName("Щит опалубки")] FormBoard = 5,         // A — длина, B — 0 лежит, 1 стоит
        [InspectorName("Плита бетона")] Slab = 6,              // Q — размер (X, толщина, Z), A — залито 0..1, B — 0 сырой, 1 застыл, 2 трещины
        [InspectorName("Обломки")] Rubble = 7,                 // A — размер
        [InspectorName("Рукав насоса")] Hose = 8,              // P — начало, конец — Q или лапа кота Cat; A — бетон идёт
        [InspectorName("Столб")] Pole = 9,                     // P — низ, Yaw — куда лежит, A — 0 лежит..1 стоит, B — фонарь: 0 нет, 1 выкл, 2 горит
        [InspectorName("Провод")] Wire = 10,                   // P — откуда, Q или кот Cat — куда, A — провис, м
        [InspectorName("Трансформатор")] Transformer = 11,     // A — включён
        [InspectorName("Катушка провода")] Spool = 12,         // A — осталось провода 0..1, B — крутится
        [InspectorName("Труба")] Pipe = 13,                    // P..Q, A — радиус, B — раздвинута 0..1
        [InspectorName("Опора трубы")] PipeSupport = 14,       // A — высота
        [InspectorName("Манометр")] Gauge = 15,                // A — давление 0..1
        [InspectorName("Леса (пролёт)")] ScaffoldBay = 16,     // Q — (длина, высота настила, ширина), A — рамы 0..1, B — 1 настил, 2 перила
        [InspectorName("Мешок мусора")] Bag = 17,
        [InspectorName("Контейнер")] Container = 18,           // A — заполнен 0..1
        [InspectorName("Конус")] Cone = 19,
        [InspectorName("Штабель")] Stack = 20,                 // A — сколько штук, B — 0 доски, 1 трубы, 2 рамы лесов, 3 столбы, 4 ящики
        [InspectorName("Грязь / мусор")] Dirt = 21,            // A — размер 0..1
        [InspectorName("Ящик")] Box = 22,
        [InspectorName("Стол с чертежами")] Table = 23,
        [InspectorName("Яма")] Hole = 24,                      // A — вырыта 0..1
        [InspectorName("Прожектор")] Lamp = 25                 // A — горит
    }

    /// <summary>Модель из проекта для реквизита (копия «только вид»).</summary>
    [Serializable]
    public sealed class CCTeamModel
    {
        public CCTeamProp Kind;
        public GameObject Prefab;
        [Tooltip("Доворот модели, градусы")] public Vector3 Euler;
        [Min(0.01f)] public float Scale = 1f;
    }

    /// <summary>Состояние предмета (сервер → все).</summary>
    public struct CCTeamPropState
    {
        public CCTeamProp Kind;
        public Vector3 P, Q;
        public float Yaw, A, B;
        public int Cat;
    }

    /// <summary>Вид предметов бригады: модель проекта (если задана) или блоки. Только визуал — без коллайдеров.</summary>
    public static class CCTeamLook
    {
        public sealed class View
        {
            public CCTeamProp Kind;
            public GameObject Go;
            public Transform Pivot, Part, Part2;
            public LineRenderer Line;
            public Light Light;
            public float A, B;
            public bool Model, First = true;
            public int Built = -1;
            public readonly List<Transform> Bits = new List<Transform>();
            public readonly List<Light> ModelLights = new List<Light>();
        }

        /// <summary>Свет предмета (свой и лампы внутри модели проекта).</summary>
        private static void SetLights(View v, bool on)
        {
            if (v.Light != null && v.Light.enabled != on) v.Light.enabled = on;
            foreach (Light l in v.ModelLights) if (l != null && l.enabled != on) l.enabled = on;
        }

        private static readonly Color Sand = new Color(0.86f, 0.74f, 0.48f), Wet = new Color(0.36f, 0.36f, 0.37f), Dry = new Color(0.68f, 0.68f, 0.66f),
            Steel = new Color(0.6f, 0.62f, 0.65f), Dark = new Color(0.13f, 0.13f, 0.15f), Wood = new Color(0.72f, 0.54f, 0.32f),
            Orange = new Color(1f, 0.5f, 0.1f), Yellow = new Color(1f, 0.78f, 0.1f), Green = new Color(0.3f, 0.62f, 0.4f),
            Water = new Color(0.25f, 0.55f, 0.9f), Soil = new Color(0.32f, 0.24f, 0.16f), Blue = new Color(0.25f, 0.45f, 0.85f);

        private static Material s_line;

        private static Material LineMat()
        {
            if (s_line != null) return s_line;
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            s_line = new Material(sh);
            Color dark = new Color(0.08f, 0.08f, 0.09f);                                          // шланг и провод — тёмные (URP Unlit не берёт цвет вершин)
            s_line.color = dark;
            if (s_line.HasProperty("_BaseColor")) s_line.SetColor("_BaseColor", dark);
            return s_line;
        }

        private static Transform B(Transform p, PrimitiveType t, Vector3 pos, Vector3 size, Color c, Vector3 euler = default) => CCToolKit.Block(p, t, pos, size, c, euler);

        private static GameObject FindModel(List<CCTeamModel> models, CCTeamProp k, out CCTeamModel m)
        {
            m = null;
            if (models == null) return null;
            foreach (CCTeamModel x in models) if (x != null && x.Kind == k && x.Prefab != null) { m = x; return x.Prefab; }
            return null;
        }

        /// <summary>Сделать вид предмета под родителем (мировые координаты задаёт Pose).</summary>
        public static View Make(CCTeamProp k, Transform parent, List<CCTeamModel> models, int seed)
        {
            var v = new View { Kind = k };
            v.Go = new GameObject("Реквизит: " + k);
            v.Go.transform.SetParent(parent, false);
            v.Pivot = new GameObject("Опора").transform;
            v.Pivot.SetParent(v.Go.transform, false);
            Transform r = v.Pivot;
            GameObject model = FindModel(models, k, out CCTeamModel mm);
            if (model != null && k != CCTeamProp.Slab && k != CCTeamProp.Hose && k != CCTeamProp.Wire && k != CCTeamProp.Pipe &&
                k != CCTeamProp.ScaffoldBay && k != CCTeamProp.Stack && k != CCTeamProp.Dirt && k != CCTeamProp.Hole && k != CCTeamProp.FormBoard)
            {
                GameObject g = UnityEngine.Object.Instantiate(model, r, false);
                foreach (Collider c in g.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.Destroy(c);
                foreach (Rigidbody rb in g.GetComponentsInChildren<Rigidbody>(true)) UnityEngine.Object.Destroy(rb);
                foreach (Light l in g.GetComponentsInChildren<Light>(true)) { l.enabled = false; v.ModelLights.Add(l); }   // свет модели — по состоянию
                g.transform.localPosition = Vector3.zero;
                g.transform.localRotation = Quaternion.Euler(mm.Euler);
                g.transform.localScale = Vector3.one * mm.Scale;
                v.Part = g.transform;
                v.Model = true;
                if (k == CCTeamProp.Pole)
                {
                    v.Part2 = new GameObject("Фонарь").transform;                                    // фонарь на модели столба — отдельно
                    v.Part2.SetParent(r, false);
                    v.Part2.localPosition = new Vector3(0f, 5.4f, 0.35f);
                    B(v.Part2, PrimitiveType.Cube, Vector3.zero, new Vector3(0.3f, 0.12f, 0.45f), Dark);
                    v.Part2.gameObject.SetActive(false);
                    v.Light = MakeLight(v.Part2, new Vector3(0f, -0.2f, 0.1f), 12f);
                }
                if (k == CCTeamProp.Lamp || k == CCTeamProp.Transformer) v.Light = MakeLight(r, new Vector3(0f, 2.5f, 0f), k == CCTeamProp.Lamp ? 14f : 4f);
                Shadows(v.Go);
                return v;
            }
            switch (k)
            {
                case CCTeamProp.SandPile:
                    v.Part = B(r, PrimitiveType.Sphere, Vector3.zero, new Vector3(2.4f, 1.1f, 2.1f), Sand);
                    break;
                case CCTeamProp.Bucket:
                    B(r, PrimitiveType.Cylinder, new Vector3(0f, 0.17f, 0f), new Vector3(0.32f, 0.17f, 0.32f), new Color(0.85f, 0.85f, 0.82f));
                    v.Part = B(r, PrimitiveType.Cylinder, new Vector3(0f, 0.3f, 0f), new Vector3(0.29f, 0.01f, 0.29f), Sand);
                    B(r, PrimitiveType.Cube, new Vector3(0f, 0.38f, 0f), new Vector3(0.3f, 0.015f, 0.015f), Dark);
                    break;
                case CCTeamProp.Tub:
                    B(r, PrimitiveType.Cube, new Vector3(0f, 0.3f, 0f), new Vector3(1.2f, 0.6f, 0.9f), Steel);
                    B(r, PrimitiveType.Cube, new Vector3(0f, 0.61f, 0f), new Vector3(1.24f, 0.03f, 0.94f), Dark);
                    v.Part = B(r, PrimitiveType.Cube, new Vector3(0f, 0.1f, 0f), new Vector3(1.12f, 0.02f, 0.82f), Wet);
                    break;
                case CCTeamProp.Mixer:
                    B(r, PrimitiveType.Cube, new Vector3(0f, 0.04f, 0f), new Vector3(1.7f, 0.08f, 0.95f), Steel);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        B(r, PrimitiveType.Cube, new Vector3(s * 0.83f, 0.24f, 0f), new Vector3(0.04f, 0.45f, 0.95f), Steel, new Vector3(0f, 0f, s * -8f));
                        B(r, PrimitiveType.Cube, new Vector3(0f, 0.24f, s * 0.46f), new Vector3(1.7f, 0.45f, 0.04f), Steel);
                    }
                    v.Part = B(r, PrimitiveType.Cube, new Vector3(0f, 0.1f, 0f), new Vector3(1.55f, 0.03f, 0.85f), Wet);
                    break;
                case CCTeamProp.FormBoard:
                    v.Part = B(r, PrimitiveType.Cube, Vector3.zero, new Vector3(1f, 0.3f, 0.05f), Wood);
                    v.Part2 = B(r, PrimitiveType.Cube, Vector3.zero, new Vector3(0.05f, 0.4f, 0.05f), new Color(0.55f, 0.4f, 0.22f));
                    break;
                case CCTeamProp.Slab:
                    v.Part = B(r, PrimitiveType.Cube, Vector3.zero, Vector3.one, Wet);
                    break;
                case CCTeamProp.Rubble:
                {
                    var rnd = new System.Random(seed * 7919 + 13);
                    for (int i = 0; i < 6; i++)
                    {
                        float s = 0.18f + (float)rnd.NextDouble() * 0.3f;
                        B(r, PrimitiveType.Cube, new Vector3(((float)rnd.NextDouble() - 0.5f) * 1.2f, s * 0.4f, ((float)rnd.NextDouble() - 0.5f) * 1.2f),
                          new Vector3(s, s * 0.7f, s * 1.2f), Dry, new Vector3(rnd.Next(0, 40), rnd.Next(0, 360), rnd.Next(0, 40)));
                    }
                    break;
                }
                case CCTeamProp.Hose:
                    v.Line = Line(v.Go, 0.1f, Dark, 18);
                    break;
                case CCTeamProp.Wire:
                    v.Line = Line(v.Go, 0.025f, Dark, 16);
                    break;
                case CCTeamProp.Pole:
                    B(r, PrimitiveType.Cylinder, new Vector3(0f, 3f, 0f), new Vector3(0.24f, 3f, 0.24f), new Color(0.45f, 0.33f, 0.2f));
                    B(r, PrimitiveType.Cube, new Vector3(0f, 5.6f, 0f), new Vector3(1.3f, 0.09f, 0.09f), new Color(0.45f, 0.33f, 0.2f));
                    for (int s = -1; s <= 1; s += 2) B(r, PrimitiveType.Cylinder, new Vector3(s * 0.55f, 5.72f, 0f), new Vector3(0.07f, 0.07f, 0.07f), new Color(0.75f, 0.85f, 0.9f));
                    B(r, PrimitiveType.Cylinder, new Vector3(0f, 5.72f, 0f), new Vector3(0.07f, 0.07f, 0.07f), new Color(0.75f, 0.85f, 0.9f));
                    v.Part2 = new GameObject("Фонарь").transform;
                    v.Part2.SetParent(r, false);
                    v.Part2.localPosition = new Vector3(0f, 5.2f, 0.35f);
                    B(v.Part2, PrimitiveType.Cube, Vector3.zero, new Vector3(0.05f, 0.05f, 0.5f), Dark);
                    v.Part = B(v.Part2, PrimitiveType.Cube, new Vector3(0f, -0.06f, 0.3f), new Vector3(0.3f, 0.1f, 0.4f), Dark);
                    v.Part2.gameObject.SetActive(false);
                    v.Light = MakeLight(v.Part2, new Vector3(0f, -0.25f, 0.3f), 12f);
                    break;
                case CCTeamProp.Transformer:
                    B(r, PrimitiveType.Cube, new Vector3(0f, 0.1f, 0f), new Vector3(1.4f, 0.2f, 1.0f), Dark);
                    B(r, PrimitiveType.Cube, new Vector3(0f, 0.9f, 0f), new Vector3(1.2f, 1.4f, 0.8f), new Color(0.45f, 0.55f, 0.5f));
                    for (int i = -1; i <= 1; i++) B(r, PrimitiveType.Cylinder, new Vector3(i * 0.35f, 1.75f, 0f), new Vector3(0.12f, 0.15f, 0.12f), new Color(0.75f, 0.85f, 0.9f));
                    B(r, PrimitiveType.Cube, new Vector3(0f, 1.1f, 0.41f), new Vector3(0.35f, 0.3f, 0.01f), Yellow);
                    v.Part = B(r, PrimitiveType.Cube, new Vector3(0.45f, 1.45f, 0.41f), new Vector3(0.1f, 0.1f, 0.02f), new Color(0.3f, 0.05f, 0.05f));
                    v.Light = MakeLight(r, new Vector3(0.45f, 1.45f, 0.6f), 3f);
                    break;
                case CCTeamProp.Spool:
                    v.Part = new GameObject("Барабан").transform;
                    v.Part.SetParent(r, false);
                    v.Part.localPosition = new Vector3(0f, 0.55f, 0f);
                    for (int s = -1; s <= 1; s += 2) B(v.Part, PrimitiveType.Cylinder, new Vector3(s * 0.28f, 0f, 0f), new Vector3(1.1f, 0.03f, 1.1f), Wood, new Vector3(0f, 0f, 90f));
                    v.Part2 = B(v.Part, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.9f, 0.26f, 0.9f), Dark, new Vector3(0f, 0f, 90f));
                    B(v.Part, PrimitiveType.Cube, new Vector3(0f, 0f, 0.3f), new Vector3(0.5f, 0.05f, 0.05f), Wood);
                    break;
                case CCTeamProp.Pipe:
                    v.Part = B(r, PrimitiveType.Cylinder, Vector3.zero, Vector3.one, Green);
                    v.Part2 = B(r, PrimitiveType.Cylinder, Vector3.zero, Vector3.one, new Color(0.24f, 0.5f, 0.32f));
                    v.Bits.Add(B(r, PrimitiveType.Cylinder, Vector3.zero, Vector3.one, Steel));
                    v.Bits.Add(B(r, PrimitiveType.Cylinder, Vector3.zero, Vector3.one, Steel));
                    break;
                case CCTeamProp.PipeSupport:
                    v.Part = new GameObject("Опора").transform;
                    v.Part.SetParent(r, false);
                    for (int s = -1; s <= 1; s += 2) B(v.Part, PrimitiveType.Cube, new Vector3(s * 0.3f, 0.5f, 0f), new Vector3(0.05f, 1f, 0.05f), Yellow);
                    B(v.Part, PrimitiveType.Cube, new Vector3(0f, 1f, 0f), new Vector3(0.7f, 0.05f, 0.08f), Yellow);
                    B(v.Part, PrimitiveType.Cube, new Vector3(0f, 0.02f, 0f), new Vector3(0.8f, 0.04f, 0.3f), Dark);
                    break;
                case CCTeamProp.Gauge:
                    B(r, PrimitiveType.Cylinder, new Vector3(0f, 0.45f, 0f), new Vector3(0.05f, 0.45f, 0.05f), Steel);
                    B(r, PrimitiveType.Cylinder, new Vector3(0f, 0.95f, 0f), new Vector3(0.28f, 0.03f, 0.28f), new Color(0.95f, 0.95f, 0.92f), new Vector3(90f, 0f, 0f));
                    v.Part = new GameObject("Стрелка").transform;
                    v.Part.SetParent(r, false);
                    v.Part.localPosition = new Vector3(0f, 0.95f, 0.035f);
                    B(v.Part, PrimitiveType.Cube, new Vector3(0f, 0.06f, 0f), new Vector3(0.015f, 0.12f, 0.01f), new Color(0.85f, 0.1f, 0.1f));
                    break;
                case CCTeamProp.ScaffoldBay:
                    break;                                                                            // строится в Pose (зависит от размера)
                case CCTeamProp.Bag:
                    B(r, PrimitiveType.Sphere, new Vector3(0f, 0.25f, 0f), new Vector3(0.48f, 0.5f, 0.42f), Dark);
                    B(r, PrimitiveType.Cube, new Vector3(0f, 0.52f, 0f), new Vector3(0.07f, 0.1f, 0.07f), Dark);
                    break;
                case CCTeamProp.Container:
                    B(r, PrimitiveType.Cube, new Vector3(0f, 0.05f, 0f), new Vector3(3f, 0.1f, 1.8f), Blue);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        B(r, PrimitiveType.Cube, new Vector3(s * 1.48f, 0.7f, 0f), new Vector3(0.06f, 1.3f, 1.8f), Blue);
                        B(r, PrimitiveType.Cube, new Vector3(0f, 0.7f, s * 0.88f), new Vector3(3f, 1.3f, 0.06f), Blue);
                    }
                    v.Part = B(r, PrimitiveType.Cube, new Vector3(0f, 0.15f, 0f), new Vector3(2.85f, 0.1f, 1.68f), new Color(0.3f, 0.28f, 0.25f));
                    break;
                case CCTeamProp.Cone:
                    B(r, PrimitiveType.Cube, new Vector3(0f, 0.02f, 0f), new Vector3(0.4f, 0.04f, 0.4f), Dark);
                    B(r, PrimitiveType.Cylinder, new Vector3(0f, 0.3f, 0f), new Vector3(0.22f, 0.28f, 0.22f), Orange);
                    B(r, PrimitiveType.Cylinder, new Vector3(0f, 0.38f, 0f), new Vector3(0.2f, 0.05f, 0.2f), Color.white);
                    break;
                case CCTeamProp.Stack:
                    break;                                                                            // строится в Pose (тип и число)
                case CCTeamProp.Dirt:
                {
                    v.Part = new GameObject("Грязь").transform;
                    v.Part.SetParent(r, false);
                    B(v.Part, PrimitiveType.Cylinder, new Vector3(0f, 0.01f, 0f), new Vector3(1.3f, 0.006f, 1.0f), new Color(0.3f, 0.26f, 0.2f));
                    var rnd = new System.Random(seed * 31 + 5);
                    for (int i = 0; i < 5; i++)
                        B(v.Part, PrimitiveType.Cube, new Vector3(((float)rnd.NextDouble() - 0.5f) * 1.0f, 0.03f, ((float)rnd.NextDouble() - 0.5f) * 0.8f),
                          new Vector3(0.12f, 0.05f, 0.08f), i % 2 == 0 ? Wood : Dry, new Vector3(0f, rnd.Next(0, 360), 0f));
                    break;
                }
                case CCTeamProp.Box:
                    B(r, PrimitiveType.Cube, new Vector3(0f, 0.2f, 0f), new Vector3(0.5f, 0.4f, 0.4f), new Color(0.7f, 0.52f, 0.3f));
                    B(r, PrimitiveType.Cube, new Vector3(0f, 0.405f, 0f), new Vector3(0.51f, 0.01f, 0.07f), new Color(0.85f, 0.2f, 0.15f));
                    break;
                case CCTeamProp.Table:
                    B(r, PrimitiveType.Cube, new Vector3(0f, 0.9f, 0f), new Vector3(1.8f, 0.05f, 0.9f), Wood);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        B(r, PrimitiveType.Cube, new Vector3(s * 0.75f, 0.45f, 0.3f), new Vector3(0.05f, 0.9f, 0.05f), Wood, new Vector3(-10f, 0f, 0f));
                        B(r, PrimitiveType.Cube, new Vector3(s * 0.75f, 0.45f, -0.3f), new Vector3(0.05f, 0.9f, 0.05f), Wood, new Vector3(10f, 0f, 0f));
                    }
                    B(r, PrimitiveType.Cube, new Vector3(-0.2f, 0.93f, 0f), new Vector3(1.0f, 0.01f, 0.7f), Blue, new Vector3(0f, 6f, 0f));
                    B(r, PrimitiveType.Cube, new Vector3(0.45f, 0.94f, 0.1f), new Vector3(0.6f, 0.01f, 0.45f), new Color(0.95f, 0.95f, 0.92f), new Vector3(0f, -14f, 0f));
                    B(r, PrimitiveType.Cylinder, new Vector3(0.6f, 0.96f, -0.3f), new Vector3(0.07f, 0.04f, 0.07f), new Color(0.9f, 0.9f, 0.9f));
                    break;
                case CCTeamProp.Hole:
                    v.Part = B(r, PrimitiveType.Cylinder, new Vector3(0f, 0.012f, 0f), new Vector3(0.8f, 0.006f, 0.8f), new Color(0.08f, 0.07f, 0.06f));
                    v.Part2 = B(r, PrimitiveType.Sphere, new Vector3(0.75f, 0f, 0f), new Vector3(0.7f, 0.35f, 0.6f), Soil);
                    break;
                case CCTeamProp.Lamp:
                    for (int i = 0; i < 3; i++)
                        B(r, PrimitiveType.Cube, Quaternion.Euler(0f, i * 120f, 0f) * new Vector3(0f, 0.9f, 0.35f), new Vector3(0.04f, 1.9f, 0.04f), Yellow,
                          new Vector3(-12f, i * 120f, 0f));
                    B(r, PrimitiveType.Cube, new Vector3(0f, 1.95f, 0f), new Vector3(0.5f, 0.35f, 0.2f), Dark);
                    v.Part = B(r, PrimitiveType.Cube, new Vector3(0f, 1.95f, 0.105f), new Vector3(0.42f, 0.28f, 0.01f), new Color(0.3f, 0.3f, 0.28f));
                    v.Light = MakeLight(r, new Vector3(0f, 1.95f, 0.4f), 14f);
                    break;
            }
            Shadows(v.Go);
            return v;
        }

        private static void Shadows(GameObject g)
        {
            foreach (Renderer rr in g.GetComponentsInChildren<Renderer>(true))
                if (rr is LineRenderer) rr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static Light MakeLight(Transform parent, Vector3 pos, float range)
        {
            var g = new GameObject("Свет");
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            var l = g.AddComponent<Light>();
            l.type = LightType.Point; l.range = range; l.intensity = 2.2f; l.color = new Color(1f, 0.9f, 0.7f);
            l.shadows = LightShadows.None;
            l.enabled = false;
            return l;
        }

        private static LineRenderer Line(GameObject g, float w, Color c, int n)
        {
            var lr = g.AddComponent<LineRenderer>();
            lr.sharedMaterial = LineMat();
            lr.widthMultiplier = w;
            lr.startColor = c; lr.endColor = c;
            lr.positionCount = n;
            lr.useWorldSpace = true;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return lr;
        }

        private static void Paint(Transform t, Color c)
        {
            var r = t != null ? t.GetComponent<Renderer>() : null;
            if (r != null && r.sharedMaterial != CCToolKit.Mat(c)) r.sharedMaterial = CCToolKit.Mat(c);
        }

        /// <summary>Точка «в лапе» кота (для конца шланга, провода).</summary>
        public static Vector3 Hand(CCCrewCat c) => c.transform.position + Vector3.up * 0.55f + c.transform.forward * 0.35f + c.transform.right * 0.15f;

        private static void Sag(LineRenderer lr, Vector3 a, Vector3 b, float sag, float wave)
        {
            int n = lr.positionCount;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)(n - 1);
                float s = 4f * t * (1f - t);
                lr.SetPosition(i, Vector3.Lerp(a, b, t) + Vector3.down * sag * s + Vector3.right * wave * s * Mathf.Sin(Time.time * 1.7f + t * 3f));
            }
        }

        /// <summary>Поставить вид по состоянию (каждый кадр у всех; плавно).</summary>
        public static void Pose(View v, CCTeamPropState s, IList<CCCrewCat> cats, float dt)
        {
            if (v == null || v.Go == null) return;
            float k = v.First ? 1f : 1f - Mathf.Exp(-6f * dt);
            v.A = Mathf.Lerp(v.A, s.A, k);
            v.B = Mathf.Lerp(v.B, s.B, k);
            bool first = v.First;
            v.First = false;
            Transform t = v.Go.transform;
            if (s.Kind != CCTeamProp.Hose && s.Kind != CCTeamProp.Wire && s.Kind != CCTeamProp.Pipe)
            {
                t.position = first ? s.P : Vector3.Lerp(t.position, s.P, 1f - Mathf.Exp(-12f * dt));
                t.rotation = Quaternion.Euler(0f, s.Yaw, 0f);
            }
            CCCrewCat cat = s.Cat >= 0 && cats != null && s.Cat < cats.Count ? cats[s.Cat] : null;
            switch (s.Kind)
            {
                case CCTeamProp.SandPile:
                    if (v.Model) v.Pivot.localScale = Vector3.one * Mathf.Lerp(0.3f, 1f, v.A);
                    else v.Part.localScale = new Vector3(Mathf.Lerp(1.2f, 2.4f, v.A), Mathf.Lerp(0.25f, 1.1f, v.A), Mathf.Lerp(1.0f, 2.1f, v.A));
                    break;
                case CCTeamProp.Bucket:
                    if (!v.Model) Paint(v.Part, s.B < 0.5f ? Sand : s.B < 1.5f ? Wet : Water);
                    break;
                case CCTeamProp.Tub:
                case CCTeamProp.Mixer:
                    if (v.Model || v.Part == null) break;
                    v.Part.gameObject.SetActive(v.A > 0.02f);
                    float top = s.Kind == CCTeamProp.Tub ? 0.58f : 0.44f;
                    v.Part.localPosition = new Vector3(0f, Mathf.Lerp(0.08f, top, v.A), 0f);
                    if (s.Kind == CCTeamProp.Tub) Paint(v.Part, s.B > 0.5f ? Water : Wet);
                    else v.Part.localRotation = s.B > 0.5f ? Quaternion.Euler(Mathf.Sin(Time.time * 6f) * 2f, 0f, Mathf.Cos(Time.time * 6f) * 2f) : Quaternion.identity;
                    break;
                case CCTeamProp.FormBoard:
                {
                    float len = Mathf.Max(0.5f, s.A);
                    float up = Mathf.Clamp01(v.B);
                    v.Part.localScale = new Vector3(len, 0.3f, 0.05f);
                    v.Part.localPosition = new Vector3(0f, Mathf.Lerp(0.03f, 0.15f, up), 0f);
                    v.Part.localRotation = Quaternion.Euler(Mathf.Lerp(90f, 0f, up), 0f, 0f);
                    v.Part2.gameObject.SetActive(up > 0.9f);
                    v.Part2.localPosition = new Vector3(len * 0.5f, 0.15f, -0.06f);
                    break;
                }
                case CCTeamProp.Slab:
                {
                    Vector3 size = new Vector3(Mathf.Max(0.5f, s.Q.x), Mathf.Max(0.05f, s.Q.y), Mathf.Max(0.5f, s.Q.z));
                    float f = Mathf.Clamp01(v.A);
                    v.Part.gameObject.SetActive(f > 0.01f);
                    v.Part.localScale = new Vector3(size.x, size.y, size.z * f);
                    v.Part.localPosition = new Vector3(0f, size.y * 0.5f, -size.z * 0.5f + size.z * f * 0.5f);
                    Paint(v.Part, s.B < 0.5f ? Wet : Dry);
                    if (s.B > 1.5f && v.Built != 2)
                    {
                        v.Built = 2;                                                                  // трещины
                        var rnd = new System.Random(Mathf.RoundToInt(s.P.x * 10f + s.P.z * 7f));
                        for (int i = 0; i < 6; i++)
                            v.Bits.Add(B(v.Pivot, PrimitiveType.Cube, new Vector3(((float)rnd.NextDouble() - 0.5f) * size.x * 0.8f, size.y + 0.005f, ((float)rnd.NextDouble() - 0.5f) * size.z * 0.8f),
                                new Vector3(0.03f, 0.01f, 0.6f + (float)rnd.NextDouble()), Dark, new Vector3(0f, rnd.Next(0, 180), 0f)));
                    }
                    else if (s.B < 1.5f && v.Built == 2)
                    {
                        v.Built = -1;
                        foreach (Transform b in v.Bits) if (b != null) UnityEngine.Object.Destroy(b.gameObject);
                        v.Bits.Clear();
                    }
                    break;
                }
                case CCTeamProp.Rubble:
                    v.Pivot.localScale = Vector3.one * Mathf.Max(0.2f, v.A);
                    break;
                case CCTeamProp.Hose:
                {
                    Vector3 end = cat != null ? Hand(cat) + cat.transform.forward * 0.2f : s.Q;
                    v.Line.widthMultiplier = 0.1f + (s.A > 0.5f ? Mathf.Abs(Mathf.Sin(Time.time * 9f)) * 0.015f : 0f);
                    float d = Vector3.Distance(s.P, end);
                    Sag(v.Line, s.P, end, Mathf.Min(0.4f + d * 0.05f, Mathf.Max(0.2f, s.P.y - end.y + 0.6f)), 0f);
                    break;
                }
                case CCTeamProp.Wire:
                {
                    Vector3 end = cat != null ? Hand(cat) : s.Q;
                    Sag(v.Line, s.P, end, s.A, 0.04f);
                    break;
                }
                case CCTeamProp.Pole:
                {
                    v.Pivot.localRotation = Quaternion.Euler(90f * (1f - Mathf.Clamp01(v.A)), 0f, 0f);
                    bool lamp = s.B > 0.5f;
                    if (v.Part2 != null && v.Part2.gameObject.activeSelf != lamp) v.Part2.gameObject.SetActive(lamp);
                    bool on = s.B > 1.5f;
                    SetLights(v, on && lamp);
                    if (v.Part != null && !v.Model) Paint(v.Part, on ? new Color(1f, 0.95f, 0.6f) : Dark);
                    break;
                }
                case CCTeamProp.Transformer:
                    SetLights(v, s.A > 0.5f);
                    if (!v.Model) Paint(v.Part, s.A > 0.5f ? new Color(0.2f, 1f, 0.3f) : new Color(0.3f, 0.05f, 0.05f));
                    break;
                case CCTeamProp.Spool:
                    if (v.Model) { v.Pivot.localRotation = Quaternion.Euler(Time.time * 90f * s.B, 0f, 0f); break; }
                    v.Part.localRotation = Quaternion.Euler(Time.time * 120f * s.B, 0f, 0f);
                    v.Part2.localScale = new Vector3(Mathf.Lerp(0.3f, 0.9f, v.A), 0.26f, Mathf.Lerp(0.3f, 0.9f, v.A));
                    break;
                case CCTeamProp.Pipe:
                {
                    Vector3 a = s.P, b = s.Q;
                    Vector3 d = b - a;
                    float L = d.magnitude;
                    if (L < 0.05f) { v.Go.SetActive(false); break; }
                    if (!v.Go.activeSelf) v.Go.SetActive(true);
                    float rad = Mathf.Max(0.04f, s.A);
                    t.position = a;
                    t.rotation = Quaternion.LookRotation(d / L);
                    v.Pivot.localRotation = Quaternion.identity;
                    float ext = Mathf.Clamp01(v.B);
                    float outer = L * 0.6f, innerLen = L * 0.5f, innerEnd = Mathf.Lerp(L * 0.6f, L, ext);
                    Cyl(v.Part, 0f, outer, rad);
                    Cyl(v.Part2, innerEnd - innerLen, innerEnd, rad * 0.82f);
                    Cyl(v.Bits[0], 0f, 0.08f, rad * 1.35f);
                    Cyl(v.Bits[1], outer - 0.08f, outer, rad * 1.3f);
                    break;
                }
                case CCTeamProp.PipeSupport:
                    if (!v.Model) v.Part.localScale = new Vector3(1f, Mathf.Max(0.2f, s.A), 1f);
                    break;
                case CCTeamProp.Gauge:
                    if (!v.Model) v.Part.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(120f, -120f, Mathf.Clamp01(v.A)) + (s.A > 0.95f ? Mathf.Sin(Time.time * 20f) * 2f : 0f));
                    break;
                case CCTeamProp.ScaffoldBay:
                    PoseScaffold(v, s);
                    break;
                case CCTeamProp.Container:
                    if (!v.Model) v.Part.localPosition = new Vector3(0f, Mathf.Lerp(0.15f, 1.2f, Mathf.Clamp01(v.A)), 0f);
                    break;
                case CCTeamProp.Stack:
                    PoseStack(v, s);
                    break;
                case CCTeamProp.Dirt:
                    v.Part.localScale = Vector3.one * Mathf.Max(0.05f, v.A);
                    break;
                case CCTeamProp.Hole:
                    v.Part.localScale = new Vector3(0.8f * Mathf.Max(0.1f, v.A), 0.006f, 0.8f * Mathf.Max(0.1f, v.A));
                    v.Part2.localScale = new Vector3(0.7f, 0.35f, 0.6f) * Mathf.Max(0.1f, v.A);
                    break;
                case CCTeamProp.Lamp:
                    SetLights(v, s.A > 0.5f);
                    if (!v.Model && v.Part != null) Paint(v.Part, s.A > 0.5f ? new Color(1f, 0.95f, 0.6f) : new Color(0.3f, 0.3f, 0.28f));
                    break;
            }
        }

        /// <summary>Цилиндр вдоль локальной Z от z0 до z1.</summary>
        private static void Cyl(Transform c, float z0, float z1, float rad)
        {
            if (c == null) return;
            float len = Mathf.Max(0.01f, z1 - z0);
            c.localPosition = new Vector3(0f, 0f, (z0 + z1) * 0.5f);
            c.localRotation = Quaternion.Euler(90f, 0f, 0f);
            c.localScale = new Vector3(rad * 2f, len * 0.5f, rad * 2f);
        }

        private static void Clear(View v)
        {
            foreach (Transform b in v.Bits) if (b != null) UnityEngine.Object.Destroy(b.gameObject);
            v.Bits.Clear();
        }

        /// <summary>Пролёт лесов: рамы по длине (вырастают по A), настил (B ≥ 1), перила (B ≥ 2), лесенка с торца.</summary>
        private static void PoseScaffold(View v, CCTeamPropState s)
        {
            float L = Mathf.Max(1f, s.Q.x), H = Mathf.Max(0.8f, s.Q.y), W = Mathf.Max(0.6f, s.Q.z);
            int n = Mathf.Max(2, Mathf.CeilToInt(L / 2f) + 1);
            int key = n * 1000 + Mathf.RoundToInt(H * 10f) * 10 + Mathf.RoundToInt(W * 10f);
            if (v.Built != key)
            {
                Clear(v);
                v.Built = key;
                Color post = new Color(0.78f, 0.8f, 0.83f), cross = Orange, deck = Wood;
                for (int i = 0; i < n; i++)
                {
                    float x = -L * 0.5f + L * i / (n - 1);
                    var fr = new GameObject("Рама " + i).transform;
                    fr.SetParent(v.Pivot, false);
                    fr.localPosition = new Vector3(x, 0f, 0f);
                    for (int z = -1; z <= 1; z += 2)
                    {
                        B(fr, PrimitiveType.Cube, new Vector3(0f, (H + 1f) * 0.5f, z * W * 0.5f), new Vector3(0.05f, H + 1f, 0.05f), post);
                        B(fr, PrimitiveType.Cube, new Vector3(0f, 0.02f, z * W * 0.5f), new Vector3(0.15f, 0.04f, 0.15f), Dark);
                    }
                    B(fr, PrimitiveType.Cube, new Vector3(0f, H * 0.5f, 0f), new Vector3(0.04f, 0.04f, W), cross);
                    B(fr, PrimitiveType.Cube, new Vector3(0f, H - 0.05f, 0f), new Vector3(0.04f, 0.04f, W), cross);
                    v.Bits.Add(fr);
                }
                var dk = new GameObject("Настил").transform;
                dk.SetParent(v.Pivot, false);
                B(dk, PrimitiveType.Cube, new Vector3(0f, H, 0f), new Vector3(L, 0.05f, W * 0.95f), deck);
                for (int i = 0; i < n - 1; i++)
                {
                    float x = -L * 0.5f + L * (i + 0.5f) / (n - 1);
                    float bay = L / (n - 1);
                    B(dk, PrimitiveType.Cube, new Vector3(x, H * 0.5f, W * 0.5f), new Vector3(Mathf.Sqrt(bay * bay + H * H), 0.03f, 0.03f), cross,
                      new Vector3(0f, 0f, (i % 2 == 0 ? 1f : -1f) * Mathf.Atan2(H, bay) * Mathf.Rad2Deg));
                }
                v.Bits.Add(dk);
                var rail = new GameObject("Перила").transform;
                rail.SetParent(v.Pivot, false);
                B(rail, PrimitiveType.Cube, new Vector3(0f, H + 1f, W * 0.5f), new Vector3(L, 0.04f, 0.04f), Yellow);
                B(rail, PrimitiveType.Cube, new Vector3(0f, H + 0.5f, W * 0.5f), new Vector3(L, 0.04f, 0.04f), Yellow);
                B(rail, PrimitiveType.Cube, new Vector3(0f, H + 0.12f, W * 0.5f), new Vector3(L, 0.2f, 0.02f), Yellow);
                v.Bits.Add(rail);
                var lad = new GameObject("Лесенка").transform;
                lad.SetParent(v.Pivot, false);
                lad.localPosition = new Vector3(-L * 0.5f - 0.25f, 0f, 0f);
                for (int z = -1; z <= 1; z += 2) B(lad, PrimitiveType.Cube, new Vector3(0f, H * 0.5f + 0.4f, z * 0.2f), new Vector3(0.04f, H + 0.8f, 0.04f), post);
                for (float y = 0.3f; y < H + 0.5f; y += 0.3f) B(lad, PrimitiveType.Cube, new Vector3(0f, y, 0f), new Vector3(0.03f, 0.03f, 0.4f), post);
                v.Bits.Add(lad);
            }
            float a = Mathf.Clamp01(v.A);
            for (int i = 0; i < n; i++)
            {
                Transform fr = v.Bits[i];
                if (fr == null) continue;
                float f = Mathf.Clamp01(a * n - i);                                                   // рамы встают по очереди
                fr.gameObject.SetActive(f > 0.02f);
                fr.localScale = new Vector3(1f, Mathf.Max(0.02f, f), 1f);
            }
            if (v.Bits.Count >= n + 3)
            {
                v.Bits[n].gameObject.SetActive(s.B > 0.5f);
                v.Bits[n + 1].gameObject.SetActive(s.B > 1.5f);
                v.Bits[n + 2].gameObject.SetActive(a > 0.99f);
            }
        }

        /// <summary>Штабель: доски, трубы, рамы, столбы, ящики — по числу A.</summary>
        private static void PoseStack(View v, CCTeamPropState s)
        {
            int n = Mathf.Clamp(Mathf.RoundToInt(s.A), 0, 16);
            int type = Mathf.Clamp(Mathf.RoundToInt(s.B), 0, 4);
            int key = 100 + type * 100 + n;
            if (v.Built == key) return;
            Clear(v);
            v.Built = key;
            B(v.Pivot, PrimitiveType.Cube, new Vector3(0f, 0.05f, 0.6f), new Vector3(0.12f, 0.1f, 0.12f), Wood);
            B(v.Pivot, PrimitiveType.Cube, new Vector3(0f, 0.05f, -0.6f), new Vector3(0.12f, 0.1f, 0.12f), Wood);
            for (int i = 0; i < n; i++)
            {
                switch (type)
                {
                    case 0:                                                                           // доски
                        v.Bits.Add(B(v.Pivot, PrimitiveType.Cube, new Vector3((i % 3 - 1) * 0.32f, 0.13f + (i / 3) * 0.06f, 0f), new Vector3(0.3f, 0.05f, 3f), Wood));
                        break;
                    case 1:                                                                           // трубы пирамидкой
                    {
                        int row = i < 5 ? 0 : i < 9 ? 1 : i < 12 ? 2 : 3;
                        int start = row == 0 ? 0 : row == 1 ? 5 : row == 2 ? 9 : 12, inRow = 5 - row;
                        float x = ((i - start) - (inRow - 1) * 0.5f) * 0.26f;
                        v.Bits.Add(B(v.Pivot, PrimitiveType.Cylinder, new Vector3(x, 0.22f + row * 0.22f, 0f), new Vector3(0.24f, 1.6f, 0.24f), Green, new Vector3(90f, 0f, 0f)));
                        break;
                    }
                    case 2:                                                                           // рамы лесов
                        v.Bits.Add(B(v.Pivot, PrimitiveType.Cube, new Vector3(0f, 0.13f + i * 0.07f, 0f), new Vector3(1f, 0.05f, 1.9f), i % 2 == 0 ? Orange : new Color(0.78f, 0.8f, 0.83f)));
                        break;
                    case 3:                                                                           // столбы
                        v.Bits.Add(B(v.Pivot, PrimitiveType.Cylinder, new Vector3((i % 3 - 1) * 0.3f, 0.22f + (i / 3) * 0.25f, 0f), new Vector3(0.24f, 2.8f, 0.24f),
                            new Color(0.45f, 0.33f, 0.2f), new Vector3(90f, 0f, 0f)));
                        break;
                    default:                                                                          // ящики
                        v.Bits.Add(B(v.Pivot, PrimitiveType.Cube, new Vector3((i % 2) * 0.55f - 0.27f, 0.3f + (i / 2) * 0.42f, 0f), new Vector3(0.5f, 0.4f, 0.4f), new Color(0.7f, 0.52f, 0.3f)));
                        break;
                }
            }
        }
    }
}
